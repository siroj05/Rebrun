-- Presentation bridge for the isolated, full v3 game.
local sp = Spring
local config = VFS.Include("LuaUI/unity_config.lua")
local team = config.spectator and 0 or sp.GetMyTeamID()
local myAlly = sp.GetMyAllyTeamID()
local client, last, tail, output = nil, -1, "", ""
local formation = VFS.Include("LuaUI/experimental_formation.lua")
local ironDef
local validSite = VFS.Include("gamedata/experimental_site.lua")
local unityMotion, latestFire = true, 0
local latestCombat = 0
local driveParts = {}
local rigs = VFS.Include("gamedata/rig_fraksi2.lua")
local rigsF1 = VFS.Include("gamedata/rig_fraksi1.lua")
local hudData = VFS.Include("LuaUI/experimental_hud.lua")
local hudSelection = {}
-- Shift held in Unity (SHIFT 1 ... SHIFT 0 around an order): the order is appended to the queue.
local queueOrders = false
local function opts() return queueOrders and {"shift"} or 0 end
local deposits = {}
local previousPieces = {}
local previousCycle = {}
local previousRoster = {}
local previousFacing = {}
local previousMagazine = {}
local previousCrew = {}
local previousLoad = {}      -- unit -> frame its slow gun is ready, as sent
local forgetPieces            -- defined next to pieces()
-- Units in sight at the previous snapshot. The trooper roster (in-LOS rules param) is resent whenever a squad comes
-- back into sight, so Unity never keeps troopers that fell in the fog (user 2026-12-20: squad "rontok semua").
local losBefore, losNow = {}, {}
-- Snapshot caches (user 2026-12-19, optimisation no. 1): the bridge was ~46 % of each sim frame at minute 25.
-- Unchanged values are compared raw and the old text reused instead of formatting it again every frame.
local previousUnit = {}      -- unit -> {fields..., line}
local sentWrecks = {}        -- feature -> true; WRECK goes out once, WRECKGONE when it is gone
local hiddenKey = {}         -- piece index -> "experimental_hidden_<index>"
local pieceNames = {}
local lastImpact, impactUntil

-- Lines wait in a table and are joined once per Update. Appending each line to `output` copied the whole buffer per
-- line; a 2 vs 2 snapshot (thousands of lines) made hundreds of MB of garbage per frame, and at 8x speed LuaUI ran
-- out of memory around minute 15 (bug user 2026-12-10: "suka berhenti di menit tertentu").
local pending = {}
local function send(line)
    pending[#pending + 1] = line
end
local function flush()
    if #pending == 0 then return end
    pending[#pending + 1] = ""
    output = output .. table.concat(pending, "\n")
    pending = {}
end

local function driveRig(id, def)
    if def.speed <= 0 then return end
    local rig = rigs[def.name] or rigsF1[def.name]
    if not rig then
        local path = "gamedata/" .. def.name .. "-rig.lua"
        if VFS.FileExists(path) then rig = VFS.Include(path) end
    end
    if not rig then
        -- Older rigs (medium_tank) use a flat file: fase/pitch/gauge plus one wheel list
        -- whose pieces get a "_kiri"/"_kanan" suffix. Same layout as scripts/medium_tank.lua.
        local path = "gamedata/" .. def.name .. "_rig.lua"
        local flat = VFS.FileExists(path) and VFS.Include(path)
        if flat and flat.fase and flat.pitch and flat.gauge and flat.roda then
            rig = {track = {}, roda = {}}
            for _, side in ipairs({"kiri", "kanan"}) do
                local phases = {"track_" .. side}
                for phase = 1, flat.fase - 1 do phases[#phases+1] = "track_" .. side .. "_" .. phase end
                local wheels = {}
                for i, wheel in ipairs(flat.roda) do wheels[i] = {wheel[1] .. "_" .. side, wheel[2]} end
                rig.track[side] = {fase = phases, pitch = flat.pitch, jarak = flat.gauge}
                rig.roda[side] = wheels
            end
        end
    end
    if not rig then return end
    local parts = {}
    for _, side in ipairs({"kiri", "kanan"}) do
        local track = rig.track and rig.track[side]
        if track and rig.roda and rig.roda[side] then
            local wheels = {}
            for _, wheel in ipairs(rig.roda[side]) do
                wheels[#wheels+1] = wheel[1] .. "," .. wheel[2]
                parts[wheel[1]] = true
            end
            for _, phase in ipairs(track.fase) do parts[phase] = true end
            send(table.concat({"TRACKRIG", id, track.pitch, track.jarak,
                table.concat(track.fase, ","), table.concat(wheels, ";"), rig.tapak_diam and 1 or 0}, "|"))
        end
    end
    for _, wheel in ipairs(rig.ban or {}) do
        parts[wheel.roda] = true
        if wheel.kemudi then parts[wheel.kemudi] = true end
        send(table.concat({"TIRERIG", id, wheel.roda, wheel.kemudi or "", wheel.radius, wheel.x, wheel.z, wheel.batas or 0, wheel.celah or 0}, "|"))
    end
    -- Parts Unity keeps turning on their carrier (radar dish of the Medium Tank F2): SPINRIG|unit|carrier|parts|deg/s.
    if rig.putar_terus then
        for _, name in ipairs(rig.putar_terus.bagian) do parts[name] = true end
        send(table.concat({"SPINRIG", id, rig.putar_terus.induk, table.concat(rig.putar_terus.bagian, ","), rig.putar_terus.derajat}, "|"))
    end
    -- Construction arms Unity aims at the work (Engineer F2): ARMRIG|unit|arm;arm (turntable,hinge,head,barrel,tip)|rest
    -- angle|cab edge x|z|parts fixed to the hull|cab inner x|roof y|front z.
    local arms = rig.lengan_bangun
    if arms then
        local list = {}
        for i, arm in ipairs(arms.lengan) do
            list[i] = table.concat(arm, ",")
            for _, name in ipairs(arm) do parts[name] = true end
        end
        for _, name in ipairs(arms.ikut) do parts[name] = true end
        send(table.concat({"ARMRIG", id, table.concat(list, ";"), arms.sudut, arms.kabin.x, arms.kabin.z, table.concat(arms.ikut, ","),
            arms.kabin.dalam, arms.kabin.atap, arms.kabin.depan}, "|"))
    end
    -- Parts that rock with the hull and keep their native aim (Medium Artillery F2, gun in a slot): HULLRIG|unit|parts.
    if rig.ikut then send(table.concat({"HULLRIG", id, table.concat(rig.ikut, ",")}, "|")) end
    if rig.langkah then
        for name, poses in pairs(rig.langkah.pose) do
            -- Anti-Swarm's hips also carry the torso and gun. Keep that shared
            -- anchor native while the leg chains use the same authored poses locally.
            if name:match("^kaki_") or name:match("^poros_") then
                local samples = {}
                -- These three rigs key pitch only on the leg joints.
                for _, pose in ipairs(poses) do samples[#samples+1] = pose[4] end
                send(table.concat({"WALKRIG", id, name, rig.langkah.langkah, table.concat(samples, ",")}, "|"))
                parts[name] = true
            end
        end
        if def.name == "robot_anti_swarm_f2" or def.name == "robot_anti_swarm" then
            for _, side in ipairs({"kiri", "kanan"}) do
                for _, part in ipairs({"paha", "betis", "telapak"}) do
                    local name = part .. "_" .. side
                    parts[name] = true
                    send(table.concat({"WALKRIG", id, name, rig.langkah.langkah, ""}, "|"))
                end
            end
        end
    end
    if next(parts) then
        driveParts[id] = parts
        if #def.weapons > 0 and not rig.langkah and rig.recoil ~= false then   -- false: no barrel that slides back
            local recoil = rig.recoil or {}
            local piece = recoil.piece or "laras"
            send(table.concat({"RECOILRIG", id, piece, recoil.jarak or 1.6, 1 / 17.5, 1 / (recoil.pulih or 7.5)}, "|"))
        end
    end
end

-- Weapon reach and artillery minimum range, same rule as the v3 HUD (LuaUI/hud.lua batasSenjata).
local minArtillery = VFS.FileExists("gamedata/lontar.lua") and VFS.Include("gamedata/lontar.lua").jarakMin or 0
local function reach(def)
    local lob = (def.customParams.dasar or def.name) == "artileri_ringan" or def.customParams.lontar == "1"
    -- A weapon's own jarak_min replaces the shared artillery minimum (Artillery Robot: 15 m).
    local range, minimum, own = 0, 0, false
    for _, slot in ipairs(def.weapons) do
        local weapon = WeaponDefs[slot.weaponDef]
        range = math.max(range, weapon.range)
        local min = tonumber(weapon.customParams.jarak_min)
        if min then minimum, own = math.max(minimum, min), true end
    end
    if lob and not own then minimum = minArtillery end
    return range, minimum
end

local function catalog()
    local known = {}
    local function add(id)
        if known[id] then return end
        known[id] = true
        local def = UnitDefs[id]
        local options = def.buildOptions or {}
        local title = def.humanName:gsub("[|\r\n]", " ")
        local range, minimum = reach(def)
        -- Distances in elmos (Unity divides by 8): weapon range, minimum range, sight, radar; then the v3 icon type and
        -- the squad size (customParams.regu: Unity draws that many troopers for one unit, 0 = not a squad), the
        -- trooper type per slot (regu_jenis, 1-based) and the model per type (regu_model), see Tools/recoil_regu.lua.
        -- Last the footprint in heightmap squares (1 m): Unity levels the ground under buildings (BuildingGround.cs).
        local cp = def.customParams or {}
        send(table.concat({"DEF", id, def.name, title, def.speed, def.metalCost, def.energyCost,
            table.concat(options, ","), range, minimum, def.sightDistance or 0, def.radarDistance or 0,
            def.iconType or "default", tonumber(cp.regu) or 0, cp.regu_jenis or "", cp.regu_model or "", cp.solo_infantry or "",
            cp.regu_lebar or "", def.radarDistanceJam or def.jammerRadius or 0, def.xsize or 0, def.zsize or 0,
            cp.regu_awak or ""}, "|"))   -- model of the gun that the whole squad serves (Tools/recoil_awak.lua)
        driveRig(id, def)
        send(hudData.Card(def))
        for _, option in ipairs(options) do add(option) end
    end
    for id, def in pairs(UnitDefs) do
        -- Squads too: a test squad is in no factory but the sandbox must be able to spawn it.
        if def.name == "inti_komando_f2" or def.name == "inti_komando" or def.customParams.fraksi == "2"
            or def.customParams.regu then add(id) end
        if def.name == "ekstraktor_besi" then ironDef = id end
    end
    -- Weapon names for the sound bank (Assets/Resources/Audio/bank.json): a shot only carries the weapon's number.
    for id, def in pairs(WeaponDefs) do
        local cp = def.customParams or {}
        send(string.format("WEAPON|%d|%s|%.3f|%d|%.3f|%.1f|%s", id, def.name, def.reload or 1, def.salvoSize or 1,
            def.salvoDelay or 0, def.damages and def.damages[0] or 0, cp.fx_unity or cp.fx_jejak or ""))
    end
end

local function owned(id)
    return sp.ValidUnitID(id) and not sp.GetUnitIsDead(id) and sp.GetUnitTeam(id) == team
end

-- Iron Extractor snap: the nearest free deposit within SNAP_IRON elmos of the cursor (12 m). An occupied deposit
-- in reach is returned second so the silhouette can show it red.
local SNAP_IRON = 96
local function ironSite(px, pz, quiet)
    local free, freeDistance, taken, takenDistance = nil, SNAP_IRON^2, nil, SNAP_IRON^2
    for _, site in ipairs(deposits) do
        local dx, dz = site[1] - px, site[3] - pz
        local candidate = dx * dx + dz * dz
        local occupied = false
        for _, unit in ipairs(sp.GetUnitsInCylinder(site[1], site[3], 8)) do
            if sp.GetUnitDefID(unit) == ironDef and not sp.GetUnitIsDead(unit) then occupied = true end
        end
        if occupied then
            if candidate <= takenDistance then taken, takenDistance = site, candidate end
        elseif candidate <= freeDistance then
            free, freeDistance = site, candidate
        end
    end
    if free then return free end
    if not quiet then
        send(taken and "NOTICE|This iron deposit is occupied." or "NOTICE|Place the Iron Extractor on an iron deposit.")
    end
    return nil, taken
end

local function apply(line)
    local verb, rest = line:match("^(%u+)%s*(.*)$")
    if verb == "POSEMODE" then
        if rest ~= "UNITY" and rest ~= "RECOIL" then return end
        unityMotion = rest == "UNITY"
        last = -1
        for id in pairs(previousPieces) do
            if driveParts[sp.GetUnitDefID(id)] then forgetPieces(id) end
        end
        send("POSEMODE|" .. rest)
        return
    end
    if verb == "PAUSE" then sp.SendCommands("pause 1"); return end
    if verb == "RESUME" then sp.SendCommands("pause 0"); return end
    if verb == "QUIT" then sp.SendCommands("quitforce"); return end
    -- Sandbox (experimental_sandbox.lua checks the modoption): spawn, remove, clear a team.
    if (verb == "SPAWN" or verb == "REMOVE" or verb == "KILL" or verb == "CLEAR") and not config.spectator then
        sp.SendLuaRulesMsg("sandbox|" .. verb .. "|" .. rest)
        return
    end
    -- Squad test hook (Tools/recoil_regu.lua, sandbox only): REGUKILL <unit> <slot>.
    if verb == "REGUKILL" and not config.spectator then
        sp.SendLuaRulesMsg("regu|KILL|" .. rest)
        return
    end
    if config.spectator then
        if verb == "SPEED" and (rest == "1" or rest == "4" or rest == "8") then
            sp.SendCommands("setspeed " .. rest)
        end
        return
    end
    if verb == "TARGET" or verb == "REPAIR" or verb == "RECLAIM" then
        local target, raw = rest:match("^(%d+) ([%d,]+)$")
        target = tonumber(target)
        local cmd = verb == "TARGET" and CMD.ATTACK or verb == "REPAIR" and CMD.REPAIR or CMD.RECLAIM
        local valid = target and (verb == "RECLAIM" and sp.GetFeatureDefID(target)
            or verb == "REPAIR" and owned(target)
            or verb == "TARGET" and sp.ValidUnitID(target) and not sp.AreTeamsAllied(sp.GetUnitTeam(target), team))
        if valid then
            if verb == "RECLAIM" then target = target + Game.maxUnits end
            for id in raw:gmatch("%d+") do
                id = tonumber(id)
                if owned(id) then sp.GiveOrderToUnit(id, cmd, {target}, opts()) end
            end
        end
        return
    end
    -- Group test hook (sandbox): the skirmish AI moves a group by giving every unit the same FIGHT point, no formation.
    if verb == "SAMA" then
        local x, z, raw = rest:match("^([%d.]+) ([%d.]+) ([%d,]+)$")
        x, z = tonumber(x), tonumber(z)
        if not x or not z then return end
        local target = {x, sp.GetGroundHeight(x, z), z}
        for id in raw:gmatch("%d+") do
            id = tonumber(id)
            if owned(id) then sp.GiveOrderToUnit(id, CMD.FIGHT, target, 0) end
        end
        return
    end
    local facing
    if verb == "ORIENT" then
        facing, rest = rest:match("^(%d+) (.+)$")
        if not facing or tonumber(facing) >= 360 then return end
        verb = "MOVE"
    end
    local x, z, raw = rest:match("^([%d.]+) ([%d.]+) ([%d,]+)$")
    if verb == "MOVE" or verb == "FIGHT" then
        x, z = tonumber(x), tonumber(z)
        if not x or not z or x > Game.mapSizeX or z > config.playableZ then return end
        local units, movable, statics = {}, {}, {}
        for id in raw:gmatch("%d+") do
            id = tonumber(id)
            if owned(id) then
                units[#units+1] = id
                local list = UnitDefs[sp.GetUnitDefID(id)].speed > 0 and movable or statics
                list[#list+1] = id
            end
        end
        if #units == 0 then return end
        local target = {x, sp.GetGroundHeight(x, z), z}
        local cmd = verb == "FIGHT" and CMD.FIGHT or CMD.MOVE
        local function setFacing(id, goal)
            if facing and UnitDefs[sp.GetUnitDefID(id)].customParams.regu then
                sp.SendLuaRulesMsg(string.format("regu|FACE|%d %s %.2f %.2f", id, facing, goal[1], goal[3]))
            end
        end
        local ordered, slots = formation.Plan(movable, target, false)
        if ordered and slots then
            local ids, orders = {}, {}
            for i, data in ipairs(ordered) do
                ids[i], orders[i] = data.id, {cmd, slots[i], opts()}
            end
            sp.GiveOrderArrayToUnitArray(ids, orders, true)
            for i, id in ipairs(ids) do setFacing(id, slots[i]) end
            if #statics > 0 and cmd == CMD.MOVE then sp.GiveOrderToUnitArray(statics, cmd, target, opts()) end
        else
            sp.GiveOrderToUnitArray(units, cmd, target, opts())
            for _, id in ipairs(movable) do setFacing(id, target) end
        end
        return
    end
    local builder, option, px, pz = rest:match("^(%d+) (%d+) ([%d.]+) ([%d.]+)$")
    builder, option, px, pz = tonumber(builder), tonumber(option), tonumber(px), tonumber(pz)
    if verb == "BUILD" and builder and owned(builder) then
        local def = UnitDefs[sp.GetUnitDefID(builder)]
        for _, allowed in ipairs(def.buildOptions or {}) do
            if allowed == option then
                if def.speed == 0 then
                    sp.GiveOrderToUnit(builder, -option, {}, 0)
                elseif px <= Game.mapSizeX and pz <= config.playableZ then
                    local bx, by, bz
                    if option == ironDef then
                        local site = ironSite(px, pz)
                        if not site then return end
                        bx, by, bz = site[1], site[2], site[3]
                    else
                        bx, by, bz = sp.Pos2BuildPos(option, px, sp.GetGroundHeight(px, pz), pz, 0)
                    end
                    if not validSite(option, bx, bz, 0) or sp.TestBuildOrder(option, bx, by, bz, 0) == 0 then
                        send("NOTICE|Cannot build at that location.")
                        return
                    end
                    sp.GiveOrderToUnit(builder, -option, {bx, by, bz, 0}, opts())
                end
                return
            end
        end
    end
    -- Placement silhouette: where the building would go (Recoil's snap, iron deposits for the extractor) and
    -- whether it can be built there. GHOST defId x z -> GHOST|defId|x|y|z|ok
    if verb == "GHOST" then
        local option, gx, gz = rest:match("^(%d+) ([%d.]+) ([%d.]+)$")
        option, gx, gz = tonumber(option), tonumber(gx), tonumber(gz)
        if not option or not UnitDefs[option] then return end
        local bx, by, bz, ok
        if option == ironDef then
            local site, taken = ironSite(gx, gz, true)
            site = site or taken
            if site then bx, by, bz, ok = site[1], site[2], site[3], taken == nil
            else bx, by, bz, ok = gx, sp.GetGroundHeight(gx, gz), gz, false end
        else
            bx, by, bz = sp.Pos2BuildPos(option, gx, sp.GetGroundHeight(gx, gz), gz, 0)
            ok = gz <= config.playableZ and validSite(option, bx, bz, 0) and sp.TestBuildOrder(option, bx, by, bz, 0) > 0
        end
        send(string.format("GHOST|%d|%.1f|%.1f|%.1f|%d", option, bx, by, bz, ok and 1 or 0))
        return
    end
    if verb == "SHIFT" then
        queueOrders = rest == "1"
        return
    end
    if verb == "SELECT" then
        hudSelection = {}
        for id in rest:gmatch("%d+") do hudSelection[#hudSelection + 1] = tonumber(id) end
        return
    end
    -- HUD command grid: instant orders and states (ORDER cmd param|-1 ids), a ground point (ORDERPOS cmd x z ids)
    -- or a unit (ORDERUNIT cmd target ids). The command must be one of the v3 grid's commands.
    local allowed = {}
    for _, item in ipairs(hudData.order) do allowed[item[1]] = true end
    local function ownedList(raw)
        local list = {}
        for id in raw:gmatch("%d+") do
            id = tonumber(id)
            if owned(id) then list[#list + 1] = id end
        end
        return list
    end
    if verb == "ORDER" then
        local cmd, param, raw = rest:match("^(%d+) (%-?%d+) ([%d,]+)$")
        cmd, param = tonumber(cmd), tonumber(param)
        if not cmd or not allowed[cmd] then return end
        sp.GiveOrderToUnitArray(ownedList(raw), cmd, param >= 0 and {param} or {}, 0)
        return
    end
    if verb == "ORDERPOS" then
        local cmd, ox, oz, raw = rest:match("^(%d+) ([%d.]+) ([%d.]+) ([%d,]+)$")
        cmd, ox, oz = tonumber(cmd), tonumber(ox), tonumber(oz)
        if not cmd or not allowed[cmd] or ox > Game.mapSizeX or oz > config.playableZ then return end
        sp.GiveOrderToUnitArray(ownedList(raw), cmd, {ox, sp.GetGroundHeight(ox, oz), oz}, opts())
        return
    end
    if verb == "ORDERUNIT" then
        local cmd, target, raw = rest:match("^(%d+) (%d+) ([%d,]+)$")
        cmd, target = tonumber(cmd), tonumber(target)
        if not cmd or not allowed[cmd] or not sp.ValidUnitID(target) then return end
        sp.GiveOrderToUnitArray(ownedList(raw), cmd, {target}, opts())
        return
    end
    -- Factory queue from the HUD grid: QUEUE factory defId count (negative count removes, like a right click).
    if verb == "QUEUE" then
        local factory, option, count = rest:match("^(%d+) (%d+) (%-?%d+)$")
        factory, option, count = tonumber(factory), tonumber(option), tonumber(count)
        if not factory or not owned(factory) then return end
        local def = UnitDefs[sp.GetUnitDefID(factory)]
        for _, buildable in ipairs(def.buildOptions or {}) do
            if buildable == option then
                for _ = 1, math.min(20, math.abs(count)) do
                    sp.GiveOrderToUnit(factory, -option, {}, count < 0 and {"right"} or 0)
                end
                return
            end
        end
        return
    end
    if verb == "STOP" or verb == "TOGGLE" then
        for id in rest:gmatch("%d+") do
            id = tonumber(id)
            if owned(id) then
                if verb == "STOP" then sp.GiveOrderToUnit(id, CMD.STOP, {}, 0)
                else sp.GiveOrderToUnit(id, CMD.ONOFF, {sp.GetUnitIsActive(id) and 0 or 1}, 0) end
            end
        end
    end
end

-- Forked engine (D:/code/GAME DEV/recoil-fork): the same PIECE lines built in C++, byte for byte.
-- comparePieces (diagnostic, set by Tools/prepare_recoil_live.py) runs both and counts differences.
local nativePieces = sp.ExperimentalUnitPieces
local comparePieces = false
local pieceChecks, pieceMismatch, piecePrinted = 0, 0, -1
local nativeHidden = {}
function forgetPieces(unit)
    previousPieces[unit] = nil
    if nativePieces then sp.ExperimentalForgetPieces(unit) end
end

local function luaPieces(unit, def, seen, emit)
    local previous = previousPieces[unit] or {}
    previousPieces[unit], seen[unit] = previous, true
    local names = pieceNames[def]
    if not names then
        names = sp.GetUnitPieceList(unit)
        if not names then return end
        pieceNames[def] = names
    end
    local hideDrive = unityMotion and driveParts[def]
    local raw = previous.raw
    if not raw then raw = {}; previous.raw = raw end
    for index, name in ipairs(names) do
        if name ~= "" and not (hideDrive and hideDrive[name]) then
            local a, b, c, _, d, e, f, _, g, h, i, _, x, y, z = sp.GetUnitPieceMatrix(unit, index)
            if a then
                local key = hiddenKey[index]
                if not key then key = "experimental_hidden_" .. index; hiddenKey[index] = key end
                local hidden = sp.GetUnitRulesParam(unit, key) or 0
                local r = raw[index]
                -- Most pieces do not move between frames: skip the formatting when the matrix is bit-identical.
                if not r or r[1] ~= x or r[2] ~= y or r[3] ~= z or r[4] ~= g or r[5] ~= h or r[6] ~= i
                        or r[7] ~= d or r[8] ~= e or r[9] ~= f or r[10] ~= hidden then
                    if r then r[1], r[2], r[3], r[4], r[5], r[6], r[7], r[8], r[9], r[10] = x, y, z, g, h, i, d, e, f, hidden
                    else raw[index] = {x, y, z, g, h, i, d, e, f, hidden} end
                    -- Native S3O matrices use the opposite model-space X basis.
                    local pose = string.format("%.3f|%.3f|%.3f|%.4f|%.4f|%.4f|%.4f|%.4f|%.4f|%d",
                        -x/8, y/8, z/8, -g, h, i, -d, e, f, hidden)
                    if previous[index] ~= pose then
                        previous[index] = pose
                        emit("PIECE|" .. unit .. "|" .. name .. "|" .. pose)
                    end
                end
            end
        end
    end
end

local function pieces(unit, def, seen)
    if not nativePieces then return luaPieces(unit, def, seen, send) end
    if not nativeHidden[def] then
        local names = {}
        for name in pairs(driveParts[def] or {}) do names[#names + 1] = name end
        sp.ExperimentalHidePieces(def, names)
        nativeHidden[def] = true
    end
    local lines = sp.ExperimentalUnitPieces(unit, unityMotion and true or false)
    if comparePieces then
        local expected = {}
        luaPieces(unit, def, seen, function(line) expected[#expected + 1] = line end)
        local want = table.concat(expected, "\n")
        pieceChecks = pieceChecks + 1
        if want ~= (lines or "") then
            pieceMismatch = pieceMismatch + 1
            if pieceMismatch <= 5 then
                Spring.Echo("DIAGPIECEDIFF unit=" .. unit .. "\nLUA: " .. want:sub(1, 300) .. "\nC++: " .. (lines or ""):sub(1, 300))
            end
        end
        if sp.GetGameFrame() % 900 == 0 and piecePrinted ~= sp.GetGameFrame() then
            piecePrinted = sp.GetGameFrame()
            Spring.Echo(string.format("DIAGPIECECMP f=%d checks=%d mismatch=%d", sp.GetGameFrame(), pieceChecks, pieceMismatch))
        end
        if #expected > 0 then send(want) end
        return
    end
    previousPieces[unit], seen[unit] = previousPieces[unit] or {}, true
    if lines then send(lines) end
end

-- Fog of war grid from Recoil's own LOS and radar (terrain-aware), every half second:
-- FOG|columns|rows|cell elmos|digits, row 0 = north edge (z = 0), 2 = in sight, 1 = radar, 0 = unseen.
-- The forked engine reads its maps itself: cells of 4 m instead of 16, so one can see what a house hides, three times a second, as
-- runs of letters (FogOfWar.cs).
local FOG_CELL, FINE_FOG = 128, sp.ExperimentalFog ~= nil
local nextFog = 0
local function sendFog()
    if FINE_FOG then
        local text, columns, rows, cell = sp.ExperimentalFog(myAlly, 2, config.playableZ)
        if text then return send(string.format("FOG|%d|%d|%d|%s|runs", columns, rows, cell, text)) end
    end
    local columns = math.ceil(Game.mapSizeX / FOG_CELL)
    local rows = math.ceil(math.min(Game.mapSizeZ, config.playableZ) / FOG_CELL)
    local cells = {}
    for r = 0, rows - 1 do
        local z = (r + .5) * FOG_CELL
        for c = 0, columns - 1 do
            local x = (c + .5) * FOG_CELL
            local y = sp.GetGroundHeight(x, z) + 20
            cells[#cells + 1] = sp.IsPosInLos(x, y, z, myAlly) and "2" or sp.IsPosInRadar(x, y, z, myAlly) and "1" or "0"
        end
    end
    send(string.format("FOG|%d|%d|%d|%s", columns, rows, FOG_CELL, table.concat(cells)))
end

-- What a builder is working on, for the Unity build lasers: B build, R repair, C reclaim (target is a feature).
local function workTarget(unit)
    local building = sp.GetUnitIsBuilding(unit)
    if building then return "B", building end
    if not sp.GetUnitWorkerTask then return end
    local command, target = sp.GetUnitWorkerTask(unit)
    if not command or not target then return end
    if command == CMD.REPAIR and sp.ValidUnitID(target) then return "R", target end
    if command == CMD.RECLAIM then
        if sp.ValidUnitID(target) then return "R", target end
        local feature = target >= Game.maxUnits and target - Game.maxUnits or target
        if sp.ValidFeatureID(feature) then return "C", feature end
    end
end

-- Read the actual simulation pieces in the same snapshot as the unit centre.
local squadPieces = {}
local squadCount = {}        -- def -> trooper count, false = not a squad
local nativeSquad = sp.ExperimentalSquadOffsets   -- forked engine: same text, built in C++
local squadChecks, squadMismatch, squadPrinted = 0, 0, -1
local function squadOffsets(unit, id, x, z)
    local count = squadCount[id]
    if count == nil then count = tonumber(UnitDefs[id].customParams.regu) or false; squadCount[id] = count end
    if not count then return "" end
    if nativeSquad then
        local text = nativeSquad(unit, count, x, z)
        if not comparePieces then
            if text then return text end
        else
            local placed, want = sp.GetUnitRulesParam(unit, "regu_pos"), nil
            if type(placed) == "string" and placed ~= "" then
                local out, n = {}, 0
                for a, b in placed:gmatch("([%-%d%.]+),([%-%d%.]+)") do
                    n = n + 1
                    out[n] = string.format("%.3f,%.3f", (tonumber(a) - x) / 8, (tonumber(b) - z) / 8)
                end
                if n == count then want = table.concat(out, ",") end
            end
            squadChecks = squadChecks + 1
            if want ~= text then
                squadMismatch = squadMismatch + 1
                if squadMismatch <= 5 then
                    Spring.Echo("DIAGSQUADDIFF unit=" .. unit .. "\nLUA: " .. tostring(want) .. "\nC++: " .. tostring(text))
                end
            end
            local f = sp.GetGameFrame()
            if f % 900 == 0 and squadPrinted ~= f then
                squadPrinted = f
                Spring.Echo(string.format("DIAGSQUADCMP f=%d checks=%d mismatch=%d", f, squadChecks, squadMismatch))
            end
            if want then return want end
        end
    end
    -- Trooper world positions from Tools/recoil_regu.lua (regu_pos): exact, unlike the pieces, which turn with the
    -- unit after the squad gadget placed them.
    local placed = sp.GetUnitRulesParam(unit, "regu_pos")
    if type(placed) == "string" and placed ~= "" then
        local out, n = {}, 0
        for a, b in placed:gmatch("([%-%d%.]+),([%-%d%.]+)") do
            n = n + 1
            out[n] = string.format("%.3f,%.3f", (tonumber(a) - x) / 8, (tonumber(b) - z) / 8)
        end
        if n == count then return table.concat(out, ",") end
    end
    local indices = squadPieces[id]
    if not indices then
        local map = sp.GetUnitPieceMap(unit)
        indices = {}
        for i = 1, count do
            indices[i] = map["kena_" .. (i - 1)]
            if not indices[i] then return "" end
        end
        squadPieces[id] = indices
    end
    local offsets = {}
    for i, piece in ipairs(indices) do
        local px, _, pz = sp.GetUnitPiecePosDir(unit, piece)
        if not px then return "" end
        offsets[i] = string.format("%.3f,%.3f", (px - x) / 8, (pz - z) / 8)
    end
    return table.concat(offsets, ",")
end

-- What our factories are making: PROD|factory~def~progress~units ordered;...  (tile over the factory, BattleOverlay.cs)
local function production()
    local lines = {}
    for _, unit in ipairs(sp.GetTeamUnits(team)) do
        local def = UnitDefs[sp.GetUnitDefID(unit)]
        local target = def and def.isFactory and sp.GetUnitIsBuilding(unit)
        if target then
            local ordered = 0
            for _, group in pairs(sp.GetFactoryCounts(unit) or {}) do
                if type(group) == "table" then
                    for _, count in pairs(group) do ordered = ordered + count end
                end
            end
            local _, _, _, _, progress = sp.GetUnitHealth(target)
            lines[#lines + 1] = string.format("%d~%d~%.3f~%d", unit, sp.GetUnitDefID(target), progress or 0, ordered)
        end
    end
    return "PROD|" .. table.concat(lines, ";")
end

-- The slowest gun of a unit, if it takes three seconds or more: {weapon, frames}. Squads count their own rounds.
local slowGuns = {}
local function slowGun(id)
    local gun = slowGuns[id]
    if gun == nil then
        gun = false
        if not UnitDefs[id].customParams.regu then
            for i, slot in ipairs(UnitDefs[id].weapons) do
                local frames = math.floor((WeaponDefs[slot.weaponDef].reload or 0) * 30 + .5)
                if frames >= 90 and (not gun or frames > gun[2]) then gun = {i, frames} end
            end
        end
        slowGuns[id] = gun
    end
    return gun
end

local function snapshot(frame)
    send("FRAME|" .. frame)
    local metal, _, _, mi, me = sp.GetTeamResources(team, "metal")
    local energy, _, _, ei, ee = sp.GetTeamResources(team, "energy")
    send(string.format("BANK|%.1f|%.1f|%.1f|%.1f", metal, energy, mi-me, ei-ee))
    local seen = {}
    losBefore, losNow = losNow, {}
    for _, unit in ipairs(sp.GetAllUnits()) do
        -- Fog of war: allied units always; enemies in sight (1) or as a radar blip only (0), else not sent.
        local sight = 1
        if not config.spectator and sp.GetUnitAllyTeam(unit) ~= myAlly then
            local state = sp.GetUnitLosState(unit, myAlly)
            sight = state and (state.los and 1 or state.radar and 0) or nil
        end
        local id, x, y, z = sp.GetUnitDefID(unit), sp.GetUnitPosition(unit)
        local hp, maxHp, _, _, build = sp.GetUnitHealth(unit)
        if sight and id and x and hp and hp > 0 and z <= config.playableZ and not sp.GetUnitIsDead(unit) then
            local unitTeam, heading, health = sp.GetUnitTeam(unit), sp.GetUnitHeading(unit) or 0, math.min(hp, maxHp)
            local squad = sight == 1 and squadOffsets(unit, id, x, z) or ""
            local aim = sight == 1 and UnitDefs[id].customParams.solo_infantry and (sp.GetUnitRulesParam(unit, "sniper_aim") or 0) or 0
            local c = previousUnit[unit]
            if not c or c[1] ~= id or c[2] ~= unitTeam or c[3] ~= x or c[4] ~= y or c[5] ~= z or c[6] ~= heading
                    or c[7] ~= health or c[8] ~= maxHp or c[9] ~= build or c[10] ~= sight or c[11] ~= squad or c[12] ~= aim then
                local line = string.format("UNIT|%d|%d|%d|%.3f|%.3f|%.3f|%d|%.1f|%.1f|%.3f|%d|%s|%d",
                    unit, id, unitTeam, x, y, z, heading, health, maxHp, build or 1, sight, squad, aim)
                if c then c[1], c[2], c[3], c[4], c[5], c[6], c[7], c[8], c[9], c[10], c[11], c[12], c[13] =
                    id, unitTeam, x, y, z, heading, health, maxHp, build, sight, squad, aim, line
                else c = {id, unitTeam, x, y, z, heading, health, maxHp, build, sight, squad, aim, line}; previousUnit[unit] = c end
            end
            c.frame = frame
            send(c[13])
            if sight == 1 then
                if not losBefore[unit] then previousRoster[unit], previousFacing[unit], previousMagazine[unit], previousCrew[unit] = nil, nil, nil, nil end
                losNow[unit] = true
                pieces(unit, id, seen)
                -- Squad troopers' health, one digit each (Tools/recoil_regu.lua): REGU|unit|digits.
                local roster = sp.GetUnitRulesParam(unit, "regu")
                if roster and previousRoster[unit] ~= roster then
                    previousRoster[unit] = roster
                    send("REGU|" .. unit .. "|" .. roster)
                end
                -- Trooper yaws in 3-degree steps (Tools/recoil_regu.lua): REGUYAW|unit|a,b,c...
                local facing = sp.GetUnitRulesParam(unit, "regu_hadap")
                if facing and previousFacing[unit] ~= facing then
                    previousFacing[unit] = facing
                    send("REGUYAW|" .. unit .. "|" .. facing)
                end
                -- Rounds left in each trooper's launcher (Tools/recoil_regu.lua, magazines): REGUISI|unit|-,-,4a,0r1234.
                local magazine = sp.GetUnitRulesParam(unit, "regu_isi")
                if magazine and previousMagazine[unit] ~= magazine then
                    previousMagazine[unit] = magazine
                    send("REGUISI|" .. unit .. "|" .. magazine)
                end
                -- A squad that serves one gun (Tools/recoil_awak.lua): where it stands, how far it is set up, who does what.
                local crew = sp.GetUnitRulesParam(unit, "regu_awak")
                if crew and previousCrew[unit] ~= crew then
                    previousCrew[unit] = crew
                    send("REGUAWAK|" .. unit .. "|" .. crew)
                end
                local kind, target = workTarget(unit)
                if kind then send("BEAM|" .. unit .. "|" .. kind .. "|" .. target) end
            end
            local key = UnitDefs[id].name
            if key == "pompa_minyak" or key == "ekstraktor_besi" then
                local active = build == 1 and not sp.GetUnitIsStunned(unit)
                    and (key == "pompa_minyak" or sp.GetUnitIsActive(unit))
                if previousCycle[unit] ~= active then
                    previousCycle[unit] = active
                    send("CYCLE|" .. unit .. "|" .. (active and "1" or "0"))
                end
            end
        end
    end
    for unit in pairs(previousPieces) do
        if not seen[unit] then forgetPieces(unit); previousCycle[unit], previousRoster[unit] = nil, nil; previousFacing[unit], previousMagazine[unit], previousCrew[unit] = nil, nil, nil end
    end
    for unit, c in pairs(previousUnit) do
        if c.frame ~= frame then previousUnit[unit], previousLoad[unit] = nil, nil end
    end
    local fire = sp.GetGameRulesParam("experimental_vehicle_fire")
    if fire then
        for entry in fire:gmatch("[^;]+") do
            local serial = tonumber(entry:match("^%d+"))
            if serial > latestFire then
                latestFire = serial
                if unityMotion then send("FIRE|" .. entry:gsub(",", "|")) end
            end
        end
    end
    -- Wrecks do not move: WRECK once when one appears, WRECKGONE when it is reclaimed or decays.
    local present = {}
    for _, id in ipairs(sp.GetAllFeatures()) do
        if sentWrecks[id] then
            present[id] = true
        else
            local def = FeatureDefs[sp.GetFeatureDefID(id)]
            if def and def.name:match("_bangkai$") then
                local x, y, z = sp.GetFeaturePosition(id)
                if x then
                    send(string.format("WRECK|%d|%s|%.3f|%.3f|%.3f|%d", id, def.name, x, y, z, sp.GetFeatureHeading(id) or 0))
                    sentWrecks[id], present[id] = true, true
                end
            end
        end
    end
    for id in pairs(sentWrecks) do
        if not present[id] then
            sentWrecks[id] = nil
            send("WRECKGONE|" .. id)
        end
    end
    if (sp.GetGameRulesParam("experimental_combat_serial") or 0) > latestCombat then
        for entry in (sp.GetGameRulesParam("experimental_combat_fx") or ""):gmatch("[^;]+") do
            local serial = tonumber(entry:match("^%d+"))
            if serial > latestCombat then
                latestCombat = serial
                send("COMBATFX|" .. entry:gsub(",", "|"))
            end
        end
    end
    for entry in (sp.GetGameRulesParam("experimental_shots") or ""):gmatch("[^;]+") do
        send("SHOT|" .. entry:gsub(",", "|"))
    end
    local hitFrame = sp.GetGameRulesParam("experimental_hit_frame")
    if hitFrame and hitFrame ~= lastImpact then
        lastImpact = hitFrame
        impactUntil = frame + 3
    end
    if impactUntil and frame < impactUntil then
        for entry in (sp.GetGameRulesParam("experimental_impacts") or ""):gmatch("[^;]+") do
            send("HIT|" .. entry:gsub(",", "|"))
        end
    end
    if not config.spectator and frame >= nextFog then
        nextFog = frame + (FINE_FOG and 10 or 15)
        sendFog()
    end
    if frame % 3 == 0 and not config.spectator then
        send(hudData.Line(team, hudSelection, frame))
        -- Queued buildings of the player's builders: drawn as silhouettes until construction starts.
        local sites = {}
        for _, unit in ipairs(sp.GetTeamUnits(team)) do
            local def = UnitDefs[sp.GetUnitDefID(unit)]
            if def and def.speed > 0 and def.buildOptions and #def.buildOptions > 0 then
                for _, command in ipairs(sp.GetUnitCommands(unit, 24) or {}) do
                    local p = command.params
                    if command.id < 0 and p and #p >= 3 then
                        sites[#sites + 1] = string.format("%d~%.1f~%.1f~%.1f", -command.id, p[1], p[2], p[3])
                    end
                end
            end
        end
        send("SITES|" .. table.concat(sites, ";"))
        -- Order queue of the selected units, for the waypoint lines: PATHS|unit~cmd~x~z;...
        -- The fifth field is the unit an order is about (its mark on the ground). LOAD|unit|ready frame|frames: slow guns.
        local paths = {}
        for _, unit in ipairs(hudSelection) do
            if owned(unit) then
                local gun = slowGun(sp.GetUnitDefID(unit))
                local ready = gun and sp.GetUnitWeaponState(unit, gun[1], "reloadState")
                if ready and ready ~= previousLoad[unit] then
                    previousLoad[unit] = ready
                    send(string.format("LOAD|%d|%d|%d", unit, ready, gun[2]))
                end
                for _, command in ipairs(sp.GetUnitCommands(unit, 16) or {}) do
                    local p, x, z, about = command.params, nil, nil, 0
                    if p and #p >= 3 then x, z = p[1], p[3]
                    elseif p and #p >= 1 then
                        local target = p[1]
                        if target >= Game.maxUnits and sp.ValidFeatureID(target - Game.maxUnits) then
                            local fx, _, fz = sp.GetFeaturePosition(target - Game.maxUnits)
                            x, z = fx, fz
                        elseif sp.ValidUnitID(target) then
                            local ux, _, uz = sp.GetUnitPosition(target)
                            x, z, about = ux, uz, target
                        end
                    end
                    if x and z then paths[#paths + 1] = string.format("%d~%d~%.1f~%.1f~%d", unit, command.id, x, z, about) end
                end
            end
        end
        send("PATHS|" .. table.concat(paths, ";"))
        send(production())
    end
    send("END")
end

function Update()
    local frame = sp.GetGameFrame()
    if not client then
        if frame < 1 then return end
        client = assert(socket.tcp())
        client:settimeout(.5)
        if not client:connect("127.0.0.1", config.port) then sp.SendCommands("quitforce"); return end
        client:settimeout(0)
        send("READY " .. config.token)
        catalog()
        send("POSEMODE|UNITY")
        send("FXMODE|V3")
        for i, point in ipairs(VFS.Include("gamedata/skenario.lua").ladang) do
            local x, y, z = sp.Pos2BuildPos(ironDef, point[1], sp.GetGroundHeight(point[1], point[2]), point[2], 0)
            deposits[i] = {x, y, z}
            send(string.format("DEPOSIT|%d|%.3f|%.3f|%.3f", i, x, y, z))
        end
    end
    for i = 1, 12 do
        local line, reason, partial = client:receive("*l", tail)
        tail = partial or ""
        if reason == "closed" then sp.SendCommands("quitforce"); return end
        if not line then break end
        apply(line)
    end
    flush()
    if frame ~= last and #output < 8192 then
        last = frame
        snapshot(frame)
    end
    flush()
    if #output > 0 then
        local sent, _, partial = client:send(output)
        output = output:sub((sent or partial or 0) + 1)
    end
end

function GameOver(winners)
    if client then
        if config.spectator then
            local winner = winners[1]
            send("NOTICE|" .. (winner == 0 and "Blue wins" or winner == 1 and "Red wins" or "Draw"))
        else
            send("NOTICE|" .. (winners[1] == sp.GetMyAllyTeamID() and "Victory" or "Defeat"))
        end
    end
end
