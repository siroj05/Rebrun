-- Right of way between allied ground units (user 2026-12-15: two tanks of a group, or of different groups sent to the
-- same point, drive side by side leaning apart "/ \" while they fight for the same path). When two moving allied
-- units are about to touch within ~1.5 s, exactly one of them gives way: it brakes (never steers) until the other
-- has passed. Who goes first, in order: the one further ahead along the shared travel direction, then the push-
-- resistant one, then the heavier one, then the lower unit ID. The order is antisymmetric, so two units never both
-- wait. A unit gives up waiting after 3 s (the other may have stopped in the way) and then ignores that unit for 2 s.
-- Only maxWantedSpeed is touched; on release it goes back to the unit's current maxSpeed, so the AI's own group
-- speed (LuaRules/ai/gerak_regu.lua sets maxSpeed) is kept. Squads, solo infantry, aircraft and the F2 Riot Tank
-- (Tools/recoil_unity_traffic.lua) are left alone.
function gadget:GetInfo()
    return {name = "Experimental right of way", desc = "Allied ground units give way instead of shoving", layer = 903, enabled = true}
end
if not gadgetHandler:IsSyncedCode() then return end
-- The forked engine has its own road rules for this (recoil-fork/patch/ExperimentalTraffic.inl, switched on in
-- gamedata/modrules.lua by prepare_recoil_live.py). This gadget is only for an engine without them.
if Spring.ExperimentalTraffic and Spring.ExperimentalTraffic() then return false end

local sp = Spring
local CHECK = 3            -- frames between checks
local AHEAD = 45           -- frames of look-ahead (1.5 s)
local SEARCH = 18 * 8      -- neighbour search radius, elmos
local MARGIN = 6           -- extra clearance between hulls, elmos
local GIVE_UP = 90         -- frames a unit waits for the same unit before ignoring it
local IGNORE = 60          -- frames it then ignores that unit
local SLOW = .45           -- speed share while giving way at a distance; 0 when contact is imminent

local tracked = {}         -- unit -> {normal, radius, mass, resist, limit, since, winner, clear}
local ignore = {}          -- "a:b" -> frame until which a ignores b
local stats = {started = 0, timeouts = 0}

local function eligible(def)
    local d = UnitDefs[def]
    if not d or not d.canMove or d.canFly or (d.speed or 0) <= 0 then return false end
    local cp = d.customParams or {}
    if cp.regu or cp.solo_infantry then return false end
    if UnitDefNames.riot_tank_f2 and def == UnitDefNames.riot_tank_f2.id then return false end
    return true
end

local function track(unit, def)
    if not eligible(def) then return end
    local d = UnitDefs[def]
    tracked[unit] = {normal = d.speed / Game.gameSpeed, radius = sp.GetUnitRadius(unit) or d.radius or 16,
        mass = d.mass or 0, resist = d.pushResistant and 1 or 0}
end

function gadget:Initialize()
    for _, unit in ipairs(sp.GetAllUnits()) do track(unit, sp.GetUnitDefID(unit)) end
end

function gadget:UnitCreated(unit, def) track(unit, def) end
function gadget:UnitDestroyed(unit) tracked[unit] = nil end

local function release(unit, t)
    if not t.limit then return end
    local data = sp.GetUnitMoveTypeData(unit)
    if data and data.maxSpeed then
        pcall(sp.MoveCtrl.SetGroundMoveTypeData, unit, {maxWantedSpeed = data.maxSpeed})
    end
    t.limit, t.since, t.winner = nil, nil, nil
end

local function brake(unit, t, share)
    local data = sp.GetUnitMoveTypeData(unit)
    if not data or not data.maxSpeed then return end
    local limit = data.maxSpeed * share
    if t.limit ~= limit or (data.maxWantedSpeed or 0) > limit + .01 then
        pcall(sp.MoveCtrl.SetGroundMoveTypeData, unit, {maxWantedSpeed = limit})
    end
    t.limit = limit
end

local function busy(unit)
    -- Not while fighting: a unit aiming at something keeps its own speed.
    local ok, kind = pcall(sp.GetUnitWeaponTarget, unit, 1)
    return ok and kind and kind ~= 0
end

local function heading(unit)
    local yaw = sp.GetUnitHeading(unit) * (2 * math.pi / 65536)
    return math.sin(yaw), math.cos(yaw)
end

-- True when b has the right of way over a. Antisymmetric: wins(a, b) == not wins(b, a) for a ~= b.
local function wins(b, a, tb, ta, px, pz, ax, az, bx, bz)
    if ax * bx + az * bz > -.3 then             -- not head-on: the one further along goes first
        local dx, dz = ax + bx, az + bz
        local n = math.sqrt(dx * dx + dz * dz)
        if n > 1e-3 then
            local s = (px * dx + pz * dz) / n     -- b's lead over a along the shared direction
            local edge = .35 * (ta.radius + tb.radius)
            if s > edge then return true end
            if s < -edge then return false end
        end
    end
    if tb.resist ~= ta.resist then return tb.resist > ta.resist end
    if math.abs(tb.mass - ta.mass) > 1 then return tb.mass > ta.mass end
    return b < a
end

function gadget:GameFrame(frame)
    if frame % CHECK ~= 0 then return end
    for unit, t in pairs(tracked) do
        local x, _, z = sp.GetUnitPosition(unit)
        local vx, _, vz = sp.GetUnitVelocity(unit)
        local moving = x and (vx * vx + vz * vz > .01 or (t.limit and sp.GetUnitCurrentCommand(unit)))
        local winner, share
        if moving and not busy(unit) then
            local ax, az = heading(unit)
            -- Own intended velocity: full speed along the hull, so a unit that is already braking still sees ahead.
            local ux, uz = ax * t.normal, az * t.normal
            local ally = sp.GetUnitAllyTeam(unit)
            for _, other in ipairs(sp.GetUnitsInCylinder(x, z, SEARCH)) do
                local to = tracked[other]
                if other ~= unit and to and sp.GetUnitAllyTeam(other) == ally
                    and not ((ignore[unit .. ":" .. other] or -1) > frame) then
                    local ox, _, oz = sp.GetUnitPosition(other)
                    local wx, _, wz = sp.GetUnitVelocity(other)
                    if wx * wx + wz * wz > .01 then         -- only between two moving units
                        local px, pz = ox - x, oz - z
                        local rx, rz = wx - ux, wz - uz
                        local rr = rx * rx + rz * rz
                        local tc = rr > 1e-6 and math.max(0, math.min(AHEAD, -(px * rx + pz * rz) / rr)) or 0
                        local cx, cz = px + rx * tc, pz + rz * tc
                        local reach = t.radius + to.radius + MARGIN
                        if cx * cx + cz * cz < reach * reach then
                            local bx, bz = heading(other)
                            if wins(other, unit, to, t, px, pz, ax, az, bx, bz) then
                                local close = tc < 20 and cx * cx + cz * cz < (.6 * reach) ^ 2
                                local s = close and 0 or SLOW
                                if not share or s < share then winner, share = other, s end
                            end
                        end
                    end
                end
            end
        end
        if winner then
            if t.winner ~= winner then
                if not t.limit then stats.started = stats.started + 1 end
                t.winner, t.since = winner, frame
            elseif frame - t.since > GIVE_UP then
                ignore[unit .. ":" .. winner] = frame + IGNORE
                stats.timeouts = stats.timeouts + 1
                winner = nil
            end
        end
        if winner then
            t.clear = 0
            brake(unit, t, share)
        elseif t.limit then
            t.clear = (t.clear or 0) + 1
            if t.clear >= 2 then release(unit, t) end
        end
    end
    if frame % 900 == 0 then
        local waiting = 0
        for _, t in pairs(tracked) do if t.limit then waiting = waiting + 1 end end
        sp.Echo(string.format("[mengalah] frame %d: waiting %d, started %d, timeouts %d", frame, waiting, stats.started, stats.timeouts))
        for key, until_ in pairs(ignore) do if until_ <= frame then ignore[key] = nil end end
    end
    sp.SetGameRulesParam("mengalah_mulai", stats.started)
    sp.SetGameRulesParam("mengalah_timeout", stats.timeouts)
end
