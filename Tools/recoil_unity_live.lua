-- Runs inside the isolated native Recoil test started by the Unity editor.
local sp = Spring
local config = VFS.Include("LuaUI/unity_config.lua")
local formation = VFS.Include("LuaUI/formasi.lua")
local client, units, enemies, lastFrame
local targets = {}
local indexOf = {}
local active = {}
local inputTail = ""
local output = ""
local requestNumber = 0
local lastArrived = -1
local dispatch
local retries, orderAt, retryDistance = {}, {}, {}
local nextArrivalCheck = 0

-- Formation slot spacing, center to center, in elmos (8 per metre). The test tank hull is
-- 7.0 m long and 3.7 m wide (tested 2026-12-06 against 6x9 and 16x16).
-- Both values must stay above twice the tank's collision radius (30.3 elmos, so 60.6):
-- Recoil ends a MOVE early when a stopped friendly tank is that close to the goal,
-- which left the last tank 4-8 m short of a 7 m wide slot.
local SLOT_SIDE = 64   -- 8 m across the move direction
local SLOT_DEPTH = 80  -- 10 m along the move direction

local function publish(line)
    output = output .. line .. "\n"
end

local function alive(unit)
    return sp.ValidUnitID(unit) and not sp.GetUnitIsDead(unit)
end

-- A new order only replaces the orders of its own tanks. Tanks from the previous
-- order that were still waiting in the staggered release get their move now.
local function flushDispatch(replaced)
    if not dispatch then return end
    local skip, ids, orders = {}, {}, {}
    for _, unit in ipairs(replaced) do skip[unit] = true end
    for i = dispatch.cursor, #dispatch.ids do
        local unit = dispatch.ids[i]
        if not skip[unit] and alive(unit) then
            ids[#ids + 1], orders[#orders + 1] = unit, dispatch.orders[i]
            orderAt[unit] = sp.GetGameFrame()
        end
    end
    if #ids > 0 then sp.GiveOrderArrayToUnitArray(ids, orders, true) end
    dispatch = nil
end

-- list: comma-separated 1-based indices in the sorted unit order Unity receives in STATE.
local function requestMove(sequence, x, z, list, command)
    if x < 0 or z < 0 or x > Game.mapSizeX or z > config.playableZ then
        publish("ERROR Click inside the playable map.")
        return
    end
    local members = {}
    if list and list ~= "" then
        for token in list:gmatch("%d+") do
            local unit = units[tonumber(token)]
            if unit and alive(unit) then members[#members + 1] = unit end
        end
    else
        for _, unit in ipairs(units) do
            if alive(unit) then members[#members + 1] = unit end
        end
    end
    if #members == 0 then
        publish("ERROR Select at least one tank.")
        return
    end
    local height = sp.GetGroundHeight(x, z)
    local ordered, positions
    if #members == 1 then
        -- The v3 click planner needs two units; one tank goes straight to the click.
        ordered, positions = {{id = members[1]}}, {{x, height, z}}
    else
        ordered, positions = formation.PlanMove(members, {x, height, z}, false, SLOT_SIDE, SLOT_DEPTH)
    end
    if not positions then
        publish("ERROR No walkable formation near that point.")
        return
    end
    local orderedIds, orders, slots, seen, planned = {}, {}, {}, {}, {}
    for i, tank in ipairs(ordered) do
        local p = positions[i]
        local key = string.format("%.2f,%.2f", p[1], p[3])
        if seen[key] or p[3] >= config.playableZ or not sp.TestMoveOrder(sp.GetUnitDefID(tank.id), p[1], p[2], p[3], 0, 0, 0, true, false) then
            publish(#members == 1 and "ERROR The tank cannot reach that point."
                or "ERROR Not enough walkable space for all selected tanks here.")
            return
        end
        seen[key] = true
        orderedIds[i] = tank.id
        orders[i] = {command, p, 0}
        slots[i] = indexOf[tank.id] .. "," .. key
        planned[tank.id] = {command = command, position = p}
    end
    -- Plain moves release the front first at narrow passages. Attack Move
    -- issues the whole formation together, like the v3 command.
    flushDispatch(members)
    sp.GiveOrderToUnitArray(members, CMD.STOP, {}, 0)
    dispatch = {ids=orderedIds, orders=orders, cursor=1, at=sp.GetGameFrame(),
        batch=command == CMD.FIGHT and #orderedIds or 2}
    for _, unit in ipairs(members) do
        retries[unit], orderAt[unit], retryDistance[unit], targets[unit] = nil, nil, nil, planned[unit]
    end
    requestNumber, active, lastArrived = sequence, members, -1
    for _, unit in ipairs(members) do
        local p = planned[unit].position
        sp.Echo(string.format("UNITY_%s_SLOT %d %d %.3f %.3f", command == CMD.FIGHT and "FIGHT" or "MOVE",
            sequence, indexOf[unit], p[1], p[3]))
    end
    publish("PLAN " .. sequence .. ";" .. table.concat(slots, ";"))
end

local function dispatchMove(frame)
    if not dispatch or frame < dispatch.at then return end
    local ids, orders = {}, {}
    local last = math.min(dispatch.cursor + dispatch.batch - 1, #dispatch.ids)
    for i = dispatch.cursor, last do
        local unit = dispatch.ids[i]
        if alive(unit) then
            ids[#ids + 1], orders[#orders + 1] = unit, dispatch.orders[i]
            orderAt[unit] = frame
        end
    end
    if #ids > 0 and not sp.GiveOrderArrayToUnitArray(ids, orders, true) then
        publish("ERROR Recoil did not accept the move.")
        dispatch = nil
        return
    end
    dispatch.cursor, dispatch.at = last + 1, frame + 18
    if last == #dispatch.ids then dispatch = nil end
end

local function checkDelayedArrivals(frame)
    if frame < nextArrivalCheck then return end
    nextArrivalCheck = frame + Game.gameSpeed
    for _, unit in ipairs(units) do
        local target = targets[unit]
        -- Recoil owns FIGHT's temporary attack and return to its destination.
        -- Retrying it as a MOVE would cancel that attack.
        if target and target.command == CMD.MOVE and alive(unit) and orderAt[unit]
            and frame - orderAt[unit] >= 3 * Game.gameSpeed then
            local p = target.position
            local x, _, z = sp.GetUnitPosition(unit)
            local vx, _, vz = sp.GetUnitVelocity(unit)
            local distance = math.sqrt((x-p[1])^2 + (z-p[3])^2)
            -- A tank that got 4 m closer since its last retry was only slowed by traffic,
            -- so it keeps its full retry budget for the final approach.
            if retryDistance[unit] and distance < retryDistance[unit] - 32 then retries[unit] = nil end
            if distance > 32 and vx*vx + vz*vz < .12^2 and (retries[unit] or 0) < 3 then
                sp.GiveOrderToUnit(unit, CMD.MOVE, p, 0)
                orderAt[unit], retries[unit], retryDistance[unit] = frame, (retries[unit] or 0) + 1, distance
            end
        end
    end
end

local function publishPoses(label, army)
    local poses = {}
    for i, unit in ipairs(army) do
        local x, _, z = sp.GetUnitPosition(unit)
        local hp, maxHp = sp.GetUnitHealth(unit)
        -- An overkill hit can produce a non-positive HP sample before death is reported.
        poses[i] = x and hp and hp > 0 and alive(unit)
            and string.format("%.3f,%.3f,%d,%.2f,%.2f", x, z, sp.GetUnitHeading(unit), math.min(hp, maxHp), maxHp) or "-"
    end
    publish(label .. table.concat(poses, ";"))
end

local function publishUnitStats(unit)
    local def = UnitDefs[sp.GetUnitDefID(unit)]
    local weapon = WeaponDefs[def.weapons[1].weaponDef]
    local armor = Game.armorTypes
    local light = weapon.damages[armor.ringan] or weapon.damages[0]
    local heavy = weapon.damages[armor.berat] or light
    -- The Unity test uses eight Recoil elmos per metre.
    publish(string.format("UNIT_STATS %.3f,%.3f,%.3f,%.2f,%.2f", def.speed / 8,
        weapon.range / 8, weapon.reload, light, heavy))
end

function Update()
    if not client then
        if sp.GetGameFrame() < 1 then return end
        units = sp.GetTeamUnits(sp.GetMyTeamID())
        enemies = sp.GetTeamUnits(1)
        if #units ~= config.count or #enemies ~= config.count then return end
        table.sort(units)
        table.sort(enemies)
        for i, unit in ipairs(units) do indexOf[unit] = i end
        client = assert(socket.tcp())
        client:settimeout(.5)
        local ok, reason = client:connect("127.0.0.1", config.port)
        if not ok then
            sp.Echo("UNITY LIVE socket: " .. tostring(reason))
            sp.SendCommands("quitforce")
            return
        end
        client:settimeout(0)
        publish("READY " .. config.token)
        publishUnitStats(units[1])
    end

    local message, reason, partial = client:receive("*l", inputTail)
    inputTail = partial or ""
    if reason == "closed" or message == "QUIT" then
        client:close()
        sp.SendCommands("quitforce")
        return
    end
    if message then
        local verb, seq, x, z, list = message:match("^(%u+) (%d+) ([%d.]+) ([%d.]+) ?([%d,]*)$")
        if verb == "MOVE" or verb == "FIGHT" then
            requestMove(tonumber(seq), tonumber(x), tonumber(z), list, verb == "FIGHT" and CMD.FIGHT or CMD.MOVE)
        end
        if message == "PAUSE" then sp.SendCommands("pause 1") end
        if message == "RESUME" then sp.SendCommands("pause 0") end
    end

    local frame = sp.GetGameFrame()
    dispatchMove(frame)
    checkDelayedArrivals(frame)
    if frame % 3 == 0 and frame ~= lastFrame and #output < 8192 then
        lastFrame = frame
        -- Arrival counts only the tanks of the latest order.
        local arrived, survivors = 0, 0
        for _, unit in ipairs(active) do
            if alive(unit) then
                local x, _, z = sp.GetUnitPosition(unit)
                local target = targets[unit]
                local p = target and target.position
                if x and p and (x - p[1])^2 + (z - p[3])^2 <= 32^2 then arrived = arrived + 1 end
                survivors = survivors + 1
            end
        end
        local arrival = arrived .. "," .. survivors
        if #active > 0 and arrival ~= lastArrived then
            lastArrived = arrival
            publish("ARRIVED " .. requestNumber .. "," .. arrival)
        end
        publishPoses("STATE ", units)
        publishPoses("ENEMY ", enemies)
        publish("SHELLS " .. (sp.GetGameRulesParam("unity_shells") or ""))
    end
    if #output > 0 then
        local sent, _, count = client:send(output)
        output = output:sub((sent or count or 0) + 1)
    end
end
