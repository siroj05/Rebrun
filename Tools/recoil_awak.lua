-- Weapon crews: a squad that serves one heavy gun together (Machine Gun Team F2, user 2026-12-26; the motion is the Blender demo
-- in blender-assets/regu-senapan-mesin-f2). Used by Tools/recoil_regu.lua, which keeps every trooper's health and hit box as in
-- any other squad. A crew's places, turning, aiming and firing are here instead of its wandering troopers with their own rifles.
--   * Two men carry the gun over their heads (front and gunner), the third walks beside them with the ammunition.
--   * Standing still they turn to the ordered facing or to an enemy, then set the gun up (2.8 s). Only then it fires, in bursts,
--     up to 8 degrees to either side. Further round, the whole squad turns about the gun, slowly and without firing.
--   * Before they walk again the gun is packed up (2.5 s): the unit is held until then.
--   * The third man takes the place of a fallen carrier (1.6 s). The last man drags the gun alone: slower and less steady.
-- Unity (Assets/Scripts/WeaponCrew.cs) draws men and gun from the rules param "regu_awak":
--   ox,oz,yaw,u,gunYaw,gunPitch,roles,hand,from,tuck    (elmos, degrees, seconds of setting up; see publish below)
-- Copied to LuaRules/experimental_awak.lua by Tools/prepare_recoil_live.py.
local M = {}
local sp = Spring
local E = 8                              -- elmos per metre
local pi, abs, max, min, sqrt, floor = math.pi, math.abs, math.max, math.min, math.sqrt, math.floor
local sin, cos, atan2, rad, deg = math.sin, math.cos, math.atan2, math.rad, math.deg

-- Metres in the squad's frame: x to the right, y ahead, origin on the ground under the gun's yoke. The unit's centre lies
-- between the two carriers, CARRY behind the yoke. The same numbers as gerak.py and sendiri.py of the demo.
local CARRY = 1.435 * E
local PLACES = {
    front = {0, -.62, 0, -.50}, gunner = {0, -2.25, 0, -2.48}, ammo = {2.00, -1.15, 1.90, -1.25}, alone = {0, -2.50, 0, -2.48},
}
local TUCKED = 1.28                      -- the third man's x where a wall leaves no room at his usual place
local ROLES = {"front", "gunner", "ammo"}
local FULL, FULL_ALONE = 84, 48          -- frames to set the gun up
local PACK = 1.12                        -- frames of it undone per frame when packing up
local HAND, HAND_BACK = 48, 66           -- frames for a man to take over another's place; the front man's way back is longer
local SETTLE = 16                        -- frames of standing still before the squad turns or sets up
local LINGER = 45                        -- an attack-move waits this long after its last enemy before the gun is packed
local HOME_AGAIN = 150                   -- so long without an enemy: back to the ordered facing
local ALONE_SPEED = .6                   -- share of the walking speed for the last man
local PIVOT = rad(75) / 30               -- turning on the spot with the gun on the shoulders
local WHEELING = rad(22) / 30            -- turning faster than this the third man closes up to the gun
local TURN, TURN_ALONE = rad(25) / 30, rad(16) / 30   -- turning about the gun while it is set up
local SWING, HOME = rad(20) / 30, rad(40) / 30        -- the gun on its yoke; back to the middle before packing
local EASE = .4 * 30                     -- frames to reach these speeds
local ARC = rad(8)                       -- the gun swings this far on its yoke
local LOW, HIGH, HIGH_ALONE = rad(-10), rad(12), rad(6)   -- elevation against the ground the squad stands on
local ON_TARGET, OFF_SIDE, OFF_HIGH = rad(1.5), .3 * E, .7 * E   -- aimed: so close to the point by angle, or so close by distance
local LEAN = rad(15)
local HEIGHT, HEIGHT_ALONE, BORE, MUZZLE = 1.70 * E, 1.03 * E, .165 * E, 1.02 * E
local RELAX = .8 * E / 30                -- the squad's frame slides back over the unit's centre at this speed
local NEARBY = 2.5 * E                   -- a move order this close to a set-up squad only turns it
local ASIDE = 14 * E / (pi / 2)          -- an enemy 90 degrees aside counts as 14 m further away than one ahead
local STILL = .3 * E / 30                -- elmos per frame: slower is standing
local HOLD = .01                         -- elmos per second: the unit is held in place
local ALONE_SPREAD = 1.5
local SEATED = .63 * E                   -- the man on the ground is so much lower: his hit box sinks with him

local api                                -- functions of recoil_regu.lua
function M.link(shared) api = shared end

-- customParams.regu_awak = the gun's model. Its weapon's burst, burst rate and reload time are the gun's bursts.
function M.kind(t, cp)
    if (cp.regu_awak or "") == "" then return end
    t.crew = true
    local wd = WeaponDefs[t.weapon[1]]
    t.rounds, t.gap = max(1, wd.salvoSize), max(1, floor(wd.salvoDelay * 30 + .5))
    t.pause = max(t.gap, floor(wd.reload * 30 + .5) - (t.rounds - 1) * t.gap)
end

function M.new(s)
    s.crew = {u = 0, gy = 0, gp = 0, vy = 0, vp = 0, spin = 0, ex = 0, ey = 0, tuck = 0, wheel = 0, front = 1, gunner = 2, ammo = 3, hand = 0,
        still = 0, seen = -1000, left = 0, next = 0, blocked = {}, alone = false}
end

local function diff(a, b) return (a - b + pi) % (2 * pi) - pi end
local function clamp(v, a, b) return v < a and a or v > b and b or v end
local function smooth(t) t = clamp(t, 0, 1); return t * t * (3 - 2 * t) end
local function mix(a, b, w) return a + (b - a) * w end

-- One frame of a turn that speeds up and brakes: x moves to `goal` at no more than `top`, v is its speed.
local function glide(x, v, goal, top)
    local d, acc = goal - x, top / EASE
    if abs(d) <= acc * 1.5 and abs(v) <= acc * 2 then return goal, 0 end
    local want = min(top, sqrt(2 * acc * abs(d)))
    v = v + clamp((d < 0 and -want or want) - v, -acc, acc)
    if (d > 0 and v > d) or (d < 0 and v < d) then return goal, 0 end
    return x + v, v
end

local function setHeading(unit, yaw)
    local _, up = sp.GetUnitVectors(unit)
    local h = floor(yaw * 32768 / pi + .5)
    sp.SetUnitHeadingAndUpDir(unit, (h + 32768) % 65536 - 32768, up[1], up[2], up[3])
end

local function limit(unit, c, speed)
    if c.limit == speed then return end
    c.limit = speed
    pcall(sp.MoveCtrl.SetGroundMoveTypeData, unit, {maxSpeed = speed, maxWantedSpeed = speed})
end

local function full(c) return c.alone and FULL_ALONE or FULL end

-- Where the man of a role stands now, metres in the squad's frame (before the gunner turns with his gun).
local function spot(c, role)
    local p = PLACES[role == "gunner" and c.alone and "alone" or role]
    local q = role == "front" and smooth((c.u - 30) / 27) or role == "gunner" and smooth((c.u - 4) / (c.alone and 32 or 20))
        or smooth((c.u - 14) / 46)
    local x, y = mix(p[1], p[3], q), mix(p[2], p[4], q)
    if role == "ammo" then return mix(x, TUCKED, c.tuck * (1 - q)), y end
    if role == "gunner" and c.gy ~= 0 then return y * sin(c.gy), y * cos(c.gy) end
    return x, y
end

-- A man on his way to another's place gets up, walks round the side of the gun and goes down into his stance there.
local function place(c, role)
    local x, y = spot(c, role)
    if c.hand > 0 and role == c.to and c.from then
        local q = clamp((1 - c.hand / c.handAll - .15) / .73, 0, 1)
        q = .5 * (q + smooth(q))
        local ax, ay = spot(c, c.from)
        local out = c.from == "front" and 1.05 or role == "gunner" and .35 or 0
        return mix(ax, x, q) + out * sin(pi * q), mix(ay, y, q)
    end
    return x, y
end

-- How far the hit box of a role's man has sunk: the front man sits down under the barrel, the last man behind the gun.
local function sunk(c, role)
    local low = (role == "front" or c.alone) and -SEATED * smooth(c.alone and (c.u - 6) / 36 or (c.u - 20) / 60) or 0
    if c.hand == 0 or role ~= c.to then return low end
    local t = 1 - c.hand / c.handAll
    return c.low * (1 - smooth(t / .3)) + low * smooth((t - .7) / .3)
end

local function world(c, x, y)            -- metres in the squad's frame -> elmos on the map
    return c.ox + (c.fx * y + c.fz * x) * E, c.oz + (c.fz * y - c.fx * x) * E
end

-- Who does what: the third man replaces a fallen carrier, the last man takes the gun alone, a man who comes back at the
-- Command Core fills the first empty place.
local function muster(unit, s, c)
    local lost, taken = false, {}
    for _, r in ipairs(ROLES) do
        local i = c[r]
        if i and s.hp[i] <= 0 then c[r], lost = nil, true elseif i then taken[i] = true end
    end
    local back
    for i, hp in ipairs(s.hp) do
        if hp > 0 and not taken[i] then
            local r = not c.gunner and "gunner" or not c.front and "front" or "ammo"
            if c[r] then break end
            c[r], back = i, r
        end
    end
    if not lost and not back then return end
    local from, to = back and "ammo", back
    if not c.gunner then
        from = c.ammo and "ammo" or "front"
        c.gunner, c[from], to = c[from], nil, "gunner"
    elseif not c.front and c.ammo then
        c.front, c.ammo, from, to = c.ammo, nil, "ammo", "front"
    end
    if not c.gunner then return end      -- nobody left
    local alone = not c.front
    if alone ~= c.alone then
        c.u, c.alone = c.u * (alone and FULL_ALONE / FULL or FULL / FULL_ALONE), alone
        from, to = from or "gunner", to or "gunner"
    end
    if to and to ~= "ammo" then
        c.handAll = from == "front" and HAND_BACK or HAND
        c.hand, c.from, c.to, c.left, c.low = c.handAll, from, to, 0, s.sunk and s.sunk[c[to]] or 0
        if c.target then c.next = max(c.next, sp.GetGameFrame() + c.handAll) end
    end
    api.log(1, "squad %d crew: front %s gunner %s ammo %s, %s", unit, tostring(c.front), tostring(c.gunner), tostring(c.ammo),
        c.alone and "alone" or to and (tostring(from) .. " -> " .. to) or "-")
end

-- The facing of a dragged move order (formation.face keeps them with their goals), and the travel order itself.
local function orders(unit, s, c, frame, x, z)
    local cmd, _, tag, gx, _, gz = sp.GetUnitCurrentCommand(unit)
    local travel = (cmd == CMD.MOVE or cmd == CMD.FIGHT or cmd == CMD.PATROL) and gx and gz and true or false
    if tag ~= c.tag then
        c.tag = tag
        if travel then c.face = nil end
    end
    local list = s.facings
    for k = list and #list or 0, 1, -1 do
        local f = list[k]
        if (travel and (f.x - gx) ^ 2 + (f.z - gz) ^ 2 < 1)
            or (not cmd and frame - f.frame <= 2 and (x - f.x) ^ 2 + (z - f.z) ^ 2 < 24 ^ 2) then
            c.face = f.yaw
            table.remove(list, k)
        elseif frame - f.frame > 1800 then table.remove(list, k) end
    end
    return cmd, tag, travel, gx, gz
end

-- The squad leans with the ground between its two men; the gun's elevation is measured from there.
local function slope(c)
    local back = 2.48 * E
    local rise = sp.GetGroundHeight(c.ox, c.oz) - sp.GetGroundHeight(c.ox - c.fx * back, c.oz - c.fz * back)
    return clamp(atan2(rise, back), -LEAN, LEAN)
end

local function axis(c)                   -- height of the gun's axis above the map
    local above = c.alone and HEIGHT_ALONE or HEIGHT + deg(c.gp - c.slope) * (c.gp > c.slope and .0070 or .0027) * E
    return sp.GetGroundHeight(c.ox, c.oz) + above
end

local function muzzle(c)
    local yaw, th = c.yaw + c.gy, c.gp
    local ahead, up = MUZZLE * cos(th) - BORE * sin(th), MUZZLE * sin(th) + BORE * cos(th)
    return c.ox + sin(yaw) * ahead, axis(c) + up, c.oz + cos(yaw) * ahead
end

-- The point the gun should be aimed at: the enemy (its nearest trooper), ahead of it by the bullet's time of flight.
local function point(c, target, slot, speed)
    local s, x, y, z, d = api.pick(target, c.ox, c.oz, slot)
    if not x then return end
    local vx, _, vz = sp.GetUnitVelocity(target)
    local t = d / speed
    return s, x + (vx or 0) * t, y, z + (vz or 0) * t, d
end

local function look(unit, s, c, frame, cmd)
    local weapon = s.t.weapon[1]
    local wd = WeaponDefs[weapon]
    local range, speed = wd.range, wd.projectilespeed
    c.ground = nil
    local forced
    if cmd == CMD.ATTACK then
        local _, _, _, a, b, d = sp.GetUnitCurrentCommand(unit)
        if a and b and d then c.ground = {a, b, d} elseif a and a ~= s.engagedTarget then forced = a end
    end
    if c.ground then c.target = nil; return end
    local ally = sp.GetUnitAllyTeam(unit)
    local function sees(t)
        if not t or not sp.ValidUnitID(t) or sp.GetUnitIsDead(t) or (c.blocked[t] or 0) > frame then return end
        local los = sp.GetUnitLosState(t, ally)
        return los and los.los
    end
    local function cost(t, slot)
        local i, x, y, z, d = point(c, t, slot, speed)
        if not x or d - (api.squad(t) and .5 * E or sp.GetUnitRadius(t) or 0) > range then return end
        return d + max(0, abs(diff(atan2(x - c.ox, z - c.oz), c.yaw)) - ARC) * ASIDE, i
    end
    if frame % 5 == 0 or not sees(c.target) then
        local old, list = c.target, api.candidates(unit, s, 1, 1, frame)
        local best, slot, bestCost
        if forced and sees(forced) then
            local v, i = cost(forced)
            if v then best, slot, bestCost = forced, i, 0 end
        end
        if not best then
            if sees(old) then
                local v, i = cost(old, c.slot)
                if v then best, slot, bestCost = old, i, v - 5 * E end   -- stays on its target unless another is 5 m better
            end
            for _, t in ipairs(list) do
                if t ~= old and sees(t) then
                    local v, i = cost(t)
                    if v and (not bestCost or v < bestCost) then best, slot, bestCost = t, i, v end
                end
            end
        end
        if best ~= old then api.log(2, "squad %d crew target %s -> %s", unit, tostring(old), tostring(best)) end
        c.target, c.slot = best, slot
    end
    if c.target then c.seen = frame end
end

-- Nearest enemy the squad can see a little beyond its range: where it looks before it sets up.
local function threat(unit, c)
    local best, bestD
    local ally, team = sp.GetUnitAllyTeam(unit), sp.GetUnitTeam(unit)
    local reach = WeaponDefs[api.squad(unit).t.weapon[1]].range * 1.3
    for _, id in ipairs(sp.GetUnitsInCylinder(c.ox, c.oz, reach)) do
        if not sp.AreTeamsAllied(team, sp.GetUnitTeam(id)) and not sp.GetUnitIsDead(id) then
            local los, def = sp.GetUnitLosState(id, ally), UnitDefs[sp.GetUnitDefID(id)]
            if los and los.los and def and not def.canFly then
                local x, _, z = sp.GetUnitPosition(id)
                local d = (x - c.ox) ^ 2 + (z - c.oz) ^ 2
                if not bestD or d < bestD then best, bestD = atan2(x - c.ox, z - c.oz), d end
            end
        end
    end
    return best
end

local function fire(unit, s, c, frame)
    local weapon = s.t.weapon[1]
    local wd = WeaponDefs[weapon]
    local sx, sy, sz = muzzle(c)
    local yaw, reach = c.yaw + c.gy, c.reach or wd.range * .7
    -- Along the barrel as Unity draws it, to the target's distance, scattered like every squad's rounds.
    local bx, by, bz = sx + sin(yaw) * cos(c.gp) * reach, sy + sin(c.gp) * reach, sz + cos(yaw) * cos(c.gp) * reach
    local spread = api.spread(weapon, reach) * (c.alone and ALONE_SPREAD or 1)
    local side, up = api.gauss() * spread * E, api.gauss() * spread * E
    bx, by, bz = bx + cos(yaw) * side, by + up, bz - sin(yaw) * side
    api.shoot(unit, s, 1, c.gunner, sx, sy, sz, bx, by, bz, c.target, c.slot, spread)
end

-- Aims, turns and fires the gun once it is set up.
local function serve(unit, s, c, frame)
    local wd = WeaponDefs[s.t.weapon[1]]
    local tx, ty, tz
    if c.ground then
        tx, ty, tz = c.ground[1], c.ground[2], c.ground[3]
        if (tx - c.ox) ^ 2 + (tz - c.oz) ^ 2 > wd.range ^ 2 then tx = nil else c.seen = frame end
    elseif c.target then
        local i
        i, tx, ty, tz = point(c, c.target, c.slot, wd.projectilespeed)
        c.slot = i
    end
    local rel, want, d = nil, c.slope, nil
    if tx then
        d = sqrt((tx - c.ox) ^ 2 + (tz - c.oz) ^ 2)
        rel, want = diff(atan2(tx - c.ox, tz - c.oz), c.yaw), atan2(ty - axis(c) - BORE, max(d, 8))
    elseif c.face and frame - c.seen > HOME_AGAIN and abs(diff(c.face, c.yaw)) > rad(1) then
        rel = diff(c.face, c.yaw)
        if abs(rel) <= ARC then c.turning = true end
    end
    local turn = c.alone and TURN_ALONE or TURN
    if rel and not c.turning and abs(rel) > ARC then c.turning = true end
    if c.turning and (not rel or (abs(rel) < rad(1) and abs(c.spin) < turn / 3)) then c.turning = false end
    if c.turning then                    -- the gun goes to the middle, then all three walk round it
        c.gy, c.vy = glide(c.gy, c.vy, 0, HOME)
        if abs(c.gy) < rad(1) then
            local _, v = glide(0, c.spin, rel, turn)
            c.spin = v
            c.yaw = (c.yaw + v) % (2 * pi)
        end
    else
        c.spin = 0
        c.gy, c.vy = glide(c.gy, c.vy, tx and clamp(rel, -ARC, ARC) or 0, SWING)
    end
    local high = c.alone and HIGH_ALONE or HIGH
    c.gp, c.vp = glide(c.gp, c.vp, clamp(want, c.slope + LOW, c.slope + high), SWING)
    -- Bursts. A round leaves only while the gun points at its target; after the target has fallen two more go the same way.
    -- Nearer than 5 m the barrel cannot point low enough for the middle of the enemy, but still hits its body.
    local aimed = tx and not c.turning and abs(rel - c.gy) < max(ON_TARGET, atan2(OFF_SIDE, d)) and abs(want - c.gp) < max(ON_TARGET, atan2(OFF_HIGH, d))
    if aimed then
        c.reach, c.lastAimed = d, frame
        if c.left == 0 and frame >= c.next then
            local sx, sy, sz = muzzle(c)
            local free = c.ground or sp.GetUnitWeaponHaveFreeLineOfFire(unit, 1, sx, sy, sz, tx, ty, tz)
            if free then c.left = s.t.rounds
            else
                c.blocked[c.target], c.target = frame + 45, nil
                api.log(2, "squad %d crew: line of fire blocked", unit)
            end
        end
    end
    if c.left > 0 and frame >= c.next then
        if aimed or (not tx and frame - (c.lastAimed or -100) <= 6) then
            fire(unit, s, c, frame)
            c.left = c.left - 1
            c.next = frame + (c.left > 0 and s.t.gap or s.t.pause)
        elseif not tx or c.turning then
            c.left, c.next = 0, frame + floor(s.t.pause / 2)
        end
    end
end

-- Hit boxes and the rules params for Unity.
local function publish(unit, s, c, x, z)
    local env = sp.UnitScript.GetScriptEnv(unit)
    if not env or not env.SetKenaOffset then return end
    local ux, _, uz = sp.GetUnitDirection(unit)
    local length = max(.001, sqrt(ux * ux + uz * uz))
    ux, uz = ux / length, uz / length
    if not s.origins[1] then
        for i, piece in ipairs(s.kena) do
            local px, _, pz = sp.GetUnitPiecePosDir(unit, piece)
            s.origins[i] = {x = uz * (px - x) - ux * (pz - z), z = ux * (px - x) + uz * (pz - z)}
        end
        local map = sp.GetUnitPieceMap(unit)
        if map.moncong then
            local px, py, pz = sp.GetUnitPiecePosDir(unit, map.moncong)
            local _, y = sp.GetUnitPosition(unit)
            c.bore = {uz * (px - x) - ux * (pz - z), py - y, ux * (px - x) + uz * (pz - z)}
        end
    end
    s.lastPos = s.lastPos or {}
    for _, r in ipairs(ROLES) do
        local i = c[r]
        if i then
            local wx, wz = world(c, place(c, r))
            s.lastPos[i] = {wx, wz}
            s.yaw[i] = c.yaw
            local ox, oz = wx - x, wz - z
            local mx, mz = uz * ox - ux * oz - s.origins[i].x, ux * ox + uz * oz - s.origins[i].z
            local m, my = s.members[i] or {}, sunk(c, r)
            if not m.mx or abs(mx - m.mx) + abs(mz - m.mz) + abs(my - (m.my or 0)) > .05 then
                sp.UnitScript.CallAsUnit(unit, env.SetKenaOffset, i - 1, mx, mz, my)
                m.mx, m.mz, m.my = mx, mz, my
                s.sunk = s.sunk or {}
                s.sunk[i] = my
            end
            m.x, m.z, m.tx, m.tz = wx, wz, wx, wz
            s.members[i] = m
        end
    end
    if c.bore and env.SetMuzzle then
        local px, py, pz = muzzle(c)
        local _, y = sp.GetUnitPosition(unit)
        local ox, oz = px - x, pz - z
        local a, b, d = uz * ox - ux * oz - c.bore[1], py - y - c.bore[2], ux * ox + uz * oz - c.bore[3]
        if not c.at or abs(a - c.at[1]) + abs(b - c.at[2]) + abs(d - c.at[3]) > .5 then
            sp.UnitScript.CallAsUnit(unit, env.SetMuzzle, a, b, d)
            c.at = {a, b, d}
        end
    end
    local parts = {}
    for i = 1, #s.hp do
        local p = s.lastPos[i] or {x, z}
        parts[i] = string.format("%.1f,%.1f", p[1], p[2])
    end
    local text = table.concat(parts, ";")
    if text ~= s.posText then
        s.posText = text
        sp.SetUnitRulesParam(unit, "regu_pos", text, {inlos = true})
    end
    local function who(r) return c[r] and tostring(c[r] - 1) or "-" end
    text = string.format("%.2f,%.2f,%.2f,%.3f,%.2f,%.2f,%s%s%s,%d,%s,%.2f", c.ox, c.oz, deg(c.yaw) % 360, c.u / 30, deg(c.gy), deg(c.gp),
        who("front"), who("gunner"), who("ammo"), c.hand, c.hand > 0 and c.from or "-", c.tuck)
    if text ~= c.text then
        c.text = text
        sp.SetUnitRulesParam(unit, "regu_awak", text, {inlos = true})
    end
end

function M.step(unit, s, frame)
    local c = s.crew
    if not s.kena[1] or s.alive == 0 or sp.GetUnitIsBeingBuilt(unit) then return end
    local x, _, z = sp.GetUnitPosition(unit)
    if not x then return end
    local vx, _, vz = sp.GetUnitVelocity(unit)
    local speed = sqrt(vx * vx + vz * vz)
    local heading = sp.GetUnitHeading(unit) * pi / 32768 % (2 * pi)
    if not c.yaw then
        c.yaw, c.still = heading, frame
        c.fx, c.fz = sin(heading), cos(heading)
        c.ox, c.oz = x + c.fx * CARRY, z + c.fz * CARRY
        c.slope = 0
    end
    s.moving = speed > STILL
    muster(unit, s, c)
    if not c.gunner then return end
    local cmd, tag, travel, gx, gz = orders(unit, s, c, frame, x, z)
    look(unit, s, c, frame, cmd)
    local move = sp.GetUnitMoveTypeData(unit)
    local go = move and move.progressState == "active" or false
    if c.u > 0 then
        if go and cmd == CMD.MOVE and gx then
            -- Already there: the squad keeps its gun up and only turns.
            local mx, mz = c.ox - c.fx * 1.2 * E, c.oz - c.fz * 1.2 * E
            if min((gx - mx) ^ 2 + (gz - mz) ^ 2, (gx - x) ^ 2 + (gz - z) ^ 2) < NEARBY ^ 2 then
                sp.GiveOrderToUnit(unit, CMD.REMOVE, {tag}, 0)
                go = false
            end
        elseif go and (cmd == CMD.FIGHT or cmd == CMD.PATROL) and frame - c.seen < LINGER then go = false end
        if c.ex * c.ex + c.ey * c.ey > (3.5 * E) ^ 2 then go = true end   -- shoved far away from its gun
    end
    local top = full(c)
    if c.hand > 0 then
        c.hand = c.hand - 1
        c.still = frame
        c.gp, c.vp = glide(c.gp, c.vp, c.slope, SWING)
    elseif go then
        c.still, c.left, c.turning, c.spin = frame, 0, false, 0
        if c.u > 0 then
            c.gy, c.vy = glide(c.gy, c.vy, 0, HOME)
            c.gp, c.vp = glide(c.gp, c.vp, c.slope, HOME)
            if abs(c.gy) < rad(.5) and abs(c.gp - c.slope) < rad(1) then c.u = max(0, c.u - PACK) end
        end
    else
        if speed > STILL then c.still = frame end
        if c.u == 0 then
            if frame - c.still >= SETTLE then
                if not c.look or frame % 15 == 0 then
                    local tx, tz
                    if c.target then tx, _, tz = sp.GetUnitPosition(c.target) elseif c.ground then tx, tz = c.ground[1], c.ground[3] end
                    c.look = tx and atan2(tx - c.ox, tz - c.oz) or c.face or threat(unit, c) or heading
                end
                local d = diff(c.look, heading)
                if abs(d) < rad(3) and abs(c.spin) < PIVOT / 2 then
                    c.u, c.spin, c.look = 1, 0, nil
                else
                    local _, v = glide(0, c.spin, d, PIVOT)
                    c.spin, heading = v, (heading + v) % (2 * pi)
                    setHeading(unit, heading)
                end
            else c.look, c.spin = nil, 0 end
        elseif c.u < top then c.u = min(top, c.u + 1)
        else serve(unit, s, c, frame) end
    end
    limit(unit, c, (c.u > 0 or c.hand > 0) and HOLD or s.t.baseSpeed * (c.alone and ALONE_SPEED or 1))
    local held = c.u > 0 or c.hand > 0 and speed <= STILL
    if held then
        if abs(diff(c.yaw, heading)) > rad(.02) then setHeading(unit, c.yaw) end
    else c.yaw = heading end
    c.fx, c.fz = sin(c.yaw), cos(c.yaw)
    if held then
        -- The gun stays where it stands. The unit's centre comes after it when the squad has turned about the gun.
        local wx, wz = c.ox - c.fx * CARRY, c.oz - c.fz * CARRY
        local dx, dz = wx - x, wz - z
        local d = sqrt(dx * dx + dz * dz)
        if d > 1 and not c.turning and frame % 3 == 0 and not go then
            local k = min(1, RELAX * 3 / d)
            local nx, nz = x + dx * k, z + dz * k
            local free = true
            for _, id in ipairs(sp.GetUnitsInCylinder(nx, nz, 3 * E)) do if id ~= unit then free = false; break end end
            if free then sp.SetUnitPosition(unit, nx, nz); x, z = nx, nz end
        end
        local ax, az = c.ox - x, c.oz - z
        c.ex, c.ey = c.fz * ax - c.fx * az, c.fx * ax + c.fz * az - CARRY
        if frame % 5 == 0 or not c.slope then c.slope = slope(c) end
    else
        local d = sqrt(c.ex * c.ex + c.ey * c.ey)
        if d > 0 then
            local k = max(0, 1 - RELAX / d)
            c.ex, c.ey = c.ex * k, c.ey * k
        end
        c.ox, c.oz = x + c.fx * (CARRY + c.ey) + c.fz * c.ex, z + c.fz * (CARRY + c.ey) - c.fx * c.ex
        c.slope = c.slope + clamp(slope(c) - c.slope, -rad(1), rad(1))
        c.gp, c.gy, c.vy, c.vp = c.slope, 0, 0, 0
    end
    -- The third man walks closer to the gun where a wall or a rock takes his place, and while they turn: out there he would have
    -- to run round the others.
    if frame % 6 == 0 and c.ammo and api.blocked then
        local sx, sz = world(c, PLACES.ammo[1], PLACES.ammo[2])
        c.tight = c.u == 0 and api.blocked(unit, x, z, sx, sz, frame)
    end
    c.wheel = c.wheel + (abs(diff(c.yaw, c.lastYaw or c.yaw)) - c.wheel) * .25
    c.lastYaw = c.yaw
    c.tuck = clamp(c.tuck + (c.tight and .06 or c.u == 0 and c.wheel > WHEELING and .05 or -.03), 0, 1)
    s.aim, s.aimSlot = {}, {}
    if c.target then s.aim[c.gunner], s.aimSlot[c.gunner] = c.target, c.slot end
    publish(unit, s, c, x, z)
end

-- What other squads' troopers walk round: the men and the length of the gun, elmos {x, z, half width}.
function M.bodies(s)
    local c, list = s.crew, {}
    if not c.yaw then return list end
    for _, r in ipairs(ROLES) do
        if c[r] then
            local wx, wz = world(c, place(c, r))
            list[#list + 1] = {wx, wz, 6}
        end
    end
    for _, y in ipairs(c.u > 0 and {.5, -1.5} or {-1.4}) do
        local wx, wz = world(c, 0, y)
        list[#list + 1] = {wx, wz, 5}
    end
    return list
end

return M
