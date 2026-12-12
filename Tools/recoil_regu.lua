-- Squads with per-trooper stats (user 2026-12-12: "di company of heroes statnya per unit bukan regu").
-- Recoil still simulates a squad as ONE unit (customParams.regu = trooper count). This gadget keeps every trooper's
-- own health inside it:
--   * every trooper has its own hit box in Recoil (piece kena_<i>, added by Tools/prepare_recoil_live.py, with
--     usepiececollisionvolumes; the trooper model's own pieces are switched off here). A round hits the box it
--     reaches, so impacts show on a trooper and a round can pass between troopers (user 2026-12-12: "hit nya masih
--     1 object regu bukan per unit"); enemies aim at a living trooper, a different one every third of a second;
--   * damage goes to the trooper nearest the impact; a blast also hurts every other trooper within its radius,
--     less with distance (Recoil's own falloff); overkill on a trooper is wasted (CoH-style);
--   * the unit's health is always the sum of the troopers' health, so the health bar stays honest;
--   * a squad can mix trooper types (customParams regu_jenis = weapon number per slot, regu_hp = HP per slot; user
--     2026-12-12 "2 bazooka 3 pengawal"): each type is one Recoil weapon, fired only by troopers of that type; its
--     burst = that type still alive, and a type with nobody left stops firing;
--   * fire is a steady stream (user 2026-12-12: "senapan mesin menembak terus"): one shot per living trooper per
--     reload, evenly spaced (burstRate = reload * .9 / alive);
--   * every shot leaves from ITS trooper's formation slot (same wedge as SquadTroopers.Slots, the unit's heading),
--     so the line of fire is straight from that trooper's gun; Unity draws it from the trooper nearest that point;
--   * the shots spread over the enemies around the squad's target (user 2026-12-12: "peluru selalu menyasar pada
--     satu object"): trooper k shoots target k, the main target first, then the nearest enemies to it;
--   * repair heals living troopers only; at a Command Core (its repair zone) a squad whose survivors are whole gets
--     its fallen troopers back, each as the type it was (user 2026-12-12: "yang spawn adalah prajurit yang mati");
--     the newcomer starts nearly empty and heals like the rest.
-- Sandbox test hook: LuaRules message "regu|KILL|<unit> <slot>" kills one trooper (sandbox modoption only).
-- Unity reads the rules param "regu" (one digit per trooper: 0 dead, 1-9 health tenths, rounded up).
-- Log: "[regu]" lines in the Recoil infolog.txt (LOG = 0 off, 1 events, 2 also every shot and hit).
-- Copied to LuaRules/Gadgets/experimental_regu.lua by Tools/prepare_recoil_live.py.
function gadget:GetInfo()
    -- Layer .5: after the Cannon gravity fix (lintasan_meriam, 0) and before the combat effects (efek_tempur_v2, 1),
    -- so the muzzle event Unity gets already carries the redirected flight.
    return {name = "Squad Troopers", desc = "Per-trooper health and fire for squads", layer = .5, enabled = true}
end

if not gadgetHandler:IsSyncedCode() then return end

local LOG = 2
local SPACING = 2.6 * 8      -- elmos between troopers (SquadTroopers.cs Spacing)
local SPREAD = 10 * 8        -- elmos around the main target where the other shots look for enemies
local SLOT_SPACING, ROW_DEPTH, MUZZLE_AHEAD = 2.6, 2.1, .8   -- metres, as SquadTroopers.cs
local BASELINE = false     -- true: leave every round as Recoil fired it (hit-rate comparison)
local spawning = false
GG.ReguSuppress = GG.ReguSuppress or {}
local RETARGET = 15          -- frames between target list refreshes
-- Accuracy (user 2026-12-12): each round aims at a point scattered around the target, Gaussian, sideways and up/down.
-- Spread (metres, one standard deviation) grows linearly with distance: close shots mostly hit, long ones often miss.
local SPREAD_NEAR, SPREAD_FAR = .05, .32
local function gauss()   -- Box-Muller, synced math.random
    local u = math.max(math.random(), 1e-9)
    return math.sqrt(-2 * math.log(u)) * math.cos(2 * math.pi * math.random())
end

local sp = Spring
-- unitDefID -> {n = troopers, kind = weapon number per slot, design = HP per slot, total = sum of design HP,
-- weapon = WeaponDef id per weapon number, number = weapon number per WeaponDef id}
local types = {}
for id, def in pairs(UnitDefs) do
    local cp = def.customParams or {}
    local n = tonumber(cp.regu)
    if n and n > 0 then
        local t = {n = n, kind = {}, design = {}, total = 0, weapon = {}, number = {}}
        for v in (cp.regu_jenis or ""):gmatch("%d+") do t.kind[#t.kind + 1] = tonumber(v) end
        for v in (cp.regu_hp or ""):gmatch("[%d.]+") do t.design[#t.design + 1] = tonumber(v) end
        for i = 1, n do
            t.kind[i] = t.kind[i] or 1
            t.design[i] = t.design[i] or 1
            t.total = t.total + t.design[i]
        end
        for w, entry in ipairs(def.weapons or {}) do
            t.weapon[w], t.number[entry.weaponDef] = entry.weaponDef, w
        end
        types[id] = t
    end
end
local zoneRadius = UnitDefNames.inti_komando and tonumber(UnitDefNames.inti_komando.customParams.radius_zona) or 0
local AIM_EVERY = 10         -- frames between enemy aim point moves
-- Facing (user 2026-12-12): each trooper turns at TURN per frame, toward its own target when standing, along the
-- squad's motion when moving (turning to a target only within MOVE_ARC of it), and fires only when its barrel is
-- within AIM_TOL of the target. Running away: the enemy is behind, nobody fires. Unity draws the same yaw (REGUYAW).
local TURN = math.rad(300) / 30
local AIM_TOL = math.rad(10)
local MOVE_ARC = math.rad(60)
local MOVING = .3 * 8 / 30     -- elmos per frame: above this the squad is moving
local function angleDiff(a, b)
    return (a - b + math.pi) % (2 * math.pi) - math.pi
end
local TROOPER_RADIUS = .5 * 8
local TROOPER_CENTRE = 1 * 8 -- hit box centre above its piece origin (box 2 m tall)

local squads = {}            -- unitID -> state
local flying = {}            -- projectileID -> {squad, trooper, target, shot}
local tally = {}             -- squadID -> {shots, hits, damage, misses}

-- SquadTroopers.Slots: wedge rows of 1, 2, 3, ... (metres, x right, z forward), centred on z.
local slotCache = {}
local function slots(count)
    if slotCache[count] then return slotCache[count] end
    local list, index, row, mean = {}, 0, 0, 0
    while index < count do
        local inRow = math.min(row + 1, count - index)
        for k = 0, inRow - 1 do
            index = index + 1
            list[index] = {x = (k - (inRow - 1) * .5) * SLOT_SPACING, z = -row * ROW_DEPTH}
            mean = mean + list[index].z
        end
        row = row + 1
    end
    mean = mean / count
    for _, v in ipairs(list) do v.z = v.z - mean end
    slotCache[count] = list
    return list
end

local function log(level, text, ...)
    if LOG >= level then sp.Echo(string.format("[regu] f=%d " .. text, sp.GetGameFrame(), ...)) end
end

local function nameOf(unit)
    local def = unit and sp.ValidUnitID(unit) and UnitDefs[sp.GetUnitDefID(unit)]
    return def and def.name or "?"
end

local function hpText(s)
    local parts = {}
    for i, v in ipairs(s.hp) do parts[i] = string.format("%.0f", v) end
    return table.concat(parts, "/")
end

-- Full health of slot i now: its share of the unit's max health (max health can grow with experience).
local function full(unit, s, i)
    local _, maxHp = sp.GetUnitHealth(unit)
    return (maxHp or s.t.total) * s.t.design[i] / s.t.total
end

local function livingOf(s, w)
    local list = {}
    for i, hp in ipairs(s.hp) do if hp > 0 and (not w or s.t.kind[i] == w) then list[#list + 1] = i end end
    return list
end

local function publish(unit, s)
    local digits, alive = {}, 0
    for i, hp in ipairs(s.hp) do
        if hp > 0 then alive = alive + 1 end
        digits[i] = hp <= 0 and 0 or math.min(9, math.max(1, math.ceil(9 * hp / full(unit, s, i) - 1e-6)))
    end
    local text = table.concat(digits)
    if text ~= s.digits then
        log(1, "squad %d roster %s -> %s (hp %s)", unit, s.digits or "-", text, hpText(s))
        s.digits = text
        sp.SetUnitRulesParam(unit, "regu", text, {inlos = true})
    end
    s.alive = alive
    for w in ipairs(s.t.weapon) do
        local count = #livingOf(s, w)
        if count ~= s.aliveW[w] then
            local before = s.aliveW[w]
            s.aliveW[w] = count
            if count > 0 then
                local reload = sp.GetUnitWeaponState(unit, w, "reloadTime") or 1
                sp.SetUnitWeaponState(unit, w, {burst = count, burstRate = reload * .9 / count})
                log(1, "squad %d weapon %d (%s): %s -> %d troopers, burst %s every %s s, reload %s s", unit, w,
                    WeaponDefs[s.t.weapon[w]].name, tostring(before), count,
                    tostring(sp.GetUnitWeaponState(unit, w, "burst")), tostring(sp.GetUnitWeaponState(unit, w, "burstRate")),
                    tostring(reload))
            else
                log(1, "squad %d weapon %d (%s): nobody left to fire it", unit, w, WeaponDefs[s.t.weapon[w]].name)
            end
        end
    end
    if alive == 0 then log(1, "squad %d wiped out", unit) end
end

function gadget:UnitCreated(unit, def)
    local t = types[def]
    if not t then return end
    local n = t.n
    local hp, maxHp = sp.GetUnitHealth(unit)
    hp = hp or 0
    local s = {t = t, hp = {}, shot = {}, salvo = 0, targets = {}, retarget = {}, aliveW = {}, yaw = {}, held = 0}
    -- A unit under construction starts near zero health; every trooper starts alive and grows with it.
    for i = 1, n do s.hp[i] = math.max(hp * t.design[i] / t.total, .01) end
    squads[unit] = s
    -- Hit boxes: kena_<i> on, every other piece off.
    s.kena = {}
    local map = sp.GetUnitPieceMap(unit) or {}
    local off, boxes = {}, {}
    for name, piece in pairs(map) do
        local i = tonumber(name:match("^kena_(%d+)$"))
        if i then
            s.kena[i + 1] = piece
        else
            local data = {sp.GetUnitPieceCollisionVolumeData(unit, piece)}
            if data[1] then
                local ok = pcall(sp.SetUnitPieceCollisionVolumeData, unit, piece, false, data[1], data[2], data[3],
                    data[4], data[5], data[6], data[7], data[9])
                off[#off + 1] = name .. (ok and "" or "(FAILED)")
            end
        end
    end
    for i = 1, n do
        local piece = s.kena[i]
        if piece then
            local x, y, z = sp.GetUnitPiecePosDir(unit, piece)
            local v = {sp.GetUnitPieceCollisionVolumeData(unit, piece)}
            boxes[#boxes + 1] = string.format("kena_%d piece %d at (%.1f,%.1f,%.1f) m box %.1fx%.1fx%.1f m",
                i - 1, piece, (x or 0) / 8, (y or 0) / 8, (z or 0) / 8, (v[1] or 0) / 8, (v[2] or 0) / 8, (v[3] or 0) / 8)
        else
            boxes[#boxes + 1] = string.format("kena_%d MISSING (old model? hits fall back to random troopers)", i - 1)
        end
    end
    local kinds = {}
    for i = 1, n do kinds[i] = string.format("t%d:w%d/%.0fhp", i - 1, t.kind[i], t.design[i]) end
    log(1, "squad %d created: %s, %d troopers (%s), hp %.0f/%.0f, team %d", unit, UnitDefs[def].name, n,
        table.concat(kinds, " "), hp, maxHp or 0, sp.GetUnitTeam(unit))
    log(1, "squad %d hit boxes: %s; switched off: %s", unit, table.concat(boxes, "; "), table.concat(off, " "))
    publish(unit, s)
end

function gadget:UnitFinished(unit, def)
    local s = squads[unit]
    if s then log(1, "squad %d finished: hp %s", unit, hpText(s)) end
end

function gadget:UnitDestroyed(unit, def, team, attacker, attackerDef, weapon)
    local s = squads[unit]
    if not s then return end
    log(1, "squad %d destroyed by %s %s (weapon %s), troopers hp %s, %d rounds fired", unit, tostring(attacker),
        attackerDef and UnitDefs[attackerDef] and UnitDefs[attackerDef].name or "-",
        weapon and WeaponDefs[weapon] and WeaponDefs[weapon].name or tostring(weapon), hpText(s), s.salvo)
    squads[unit] = nil
end

function gadget:UnitTaken(unit, def, oldTeam, newTeam)
    if squads[unit] then log(1, "squad %d changes team %d -> %d", unit, oldTeam, newTeam) end
end

-- World centre of trooper i's hit box (nil without kena pieces).
local function trooperCentre(unit, s, i)
    local piece = s.kena and s.kena[i]
    if not piece then return end
    local x, y, z = sp.GetUnitPiecePosDir(unit, piece)
    if x then return x, y + TROOPER_CENTRE, z end
end

local function switchBox(unit, s, i, on)
    local piece = s.kena and s.kena[i]
    if not piece then return end
    local v = {sp.GetUnitPieceCollisionVolumeData(unit, piece)}
    if v[1] then
        pcall(sp.SetUnitPieceCollisionVolumeData, unit, piece, on, v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[9])
    end
end

function gadget:UnitPreDamaged(unit, def, team, damage, paralyzer, weapon, projectile, attacker, attackerDef)
    local s = squads[unit]
    if not s or paralyzer or damage <= 0 then return damage end
    local living = {}
    for i, hp in ipairs(s.hp) do if hp > 0 then living[#living + 1] = i end end
    if #living == 0 then return damage end
    -- Where it hit: the round's position (direct hit or blast centre).
    local ix, iy, iz
    if projectile and projectile >= 0 then ix, iy, iz = sp.GetProjectilePosition(projectile) end
    local wd = weapon and WeaponDefs[weapon]
    local radius = wd and wd.damageAreaOfEffect or 0
    local edge = wd and wd.edgeEffectiveness or 0
    local victims, how = {}, ""
    if ix and s.kena and s.kena[1] then
        local near, nearD = nil, math.huge
        local dist = {}
        for _, i in ipairs(living) do
            local x, y, z = trooperCentre(unit, s, i)
            if x then
                dist[i] = math.max(0, math.sqrt((x - ix)^2 + (y - iy)^2 + (z - iz)^2) - TROOPER_RADIUS)
                if dist[i] < nearD then near, nearD = i, dist[i] end
            end
        end
        if near then
            local function falloff(d)
                if radius <= 0 or d >= radius then return 0 end
                return (radius - d) / (radius - d * edge)
            end
            local base = falloff(nearD)
            victims[#victims + 1] = {near, damage}
            for _, i in ipairs(living) do
                if i ~= near and dist[i] and dist[i] < radius and base > 0 then
                    victims[#victims + 1] = {i, damage * math.min(1, falloff(dist[i]) / base)}
                end
            end
            how = string.format("impact (%.1f,%.1f,%.1f) m, nearest t%d %.2f m, blast radius %.1f m", ix / 8, iy / 8,
                iz / 8, near - 1, nearD / 8, radius / 8)
        end
    end
    if #victims == 0 then
        victims[1] = {living[math.random(#living)], damage}
        how = ix and "no hit boxes: random trooper" or "no impact point: random trooper"
    end
    local dealt, report = 0, {}
    for _, v in ipairs(victims) do
        local i, amount = v[1], v[2]
        local before = s.hp[i]
        local taken = math.min(amount, before)
        if before - taken < .01 then taken = before end
        s.hp[i] = before - taken
        dealt = dealt + taken
        report[#report + 1] = string.format("t%d %.0f->%.0f%s", i - 1, before, s.hp[i], s.hp[i] <= 0 and " DEAD" or "")
        if s.hp[i] <= 0 then switchBox(unit, s, i, false) end
    end
    local alive = false
    for _, hp in ipairs(s.hp) do if hp > 0 then alive = true end end
    if not alive then dealt = dealt + 1 end   -- the last trooper fell: make sure Recoil kills the unit
    log(2, "squad %d hit: %.1f dmg from %s %s (weapon %s), %s: %s; unit loses %.1f", unit, damage,
        tostring(attacker), attackerDef and UnitDefs[attackerDef] and UnitDefs[attackerDef].name or "-",
        wd and wd.name or tostring(weapon), how, table.concat(report, ", "), dealt)
    publish(unit, s)
    return dealt, 1
end

-- Fire spread ----------------------------------------------------------------------------------------------------

local function aimPoint(unit)
    local _, _, _, x, y, z = sp.GetUnitPosition(unit, true)
    return x, y, z
end

-- Main target first, then the enemies nearest to it that the squad can see and reach, up to one per living trooper.
local function salvoTargets(owner, s, weapon, w, shooters)
    local kind, _, main = sp.GetUnitWeaponTarget(owner, w)
    if kind ~= 1 or not main or not sp.ValidUnitID(main) then return {}, kind end
    local list = {main}
    local ally, team = sp.GetUnitAllyTeam(owner), sp.GetUnitTeam(owner)
    local ox, _, oz = sp.GetUnitPosition(owner)
    local tx, ty, tz = sp.GetUnitPosition(main)
    local range = WeaponDefs[weapon].range
    local near = {}
    for _, other in ipairs(sp.GetUnitsInSphere(tx, ty, tz, SPREAD)) do
        if other ~= main and not sp.AreTeamsAllied(team, sp.GetUnitTeam(other)) and not sp.GetUnitIsDead(other) then
            local def = UnitDefs[sp.GetUnitDefID(other)]
            local los = sp.GetUnitLosState(other, ally)
            local x, _, z = sp.GetUnitPosition(other)
            local reach = math.sqrt((x - ox)^2 + (z - oz)^2) - (sp.GetUnitRadius(other) or 0)
            if def and not def.canFly and los and los.los and reach <= range then
                near[#near + 1] = {unit = other, d = (x - tx)^2 + (z - tz)^2}
            end
        end
    end
    table.sort(near, function(a, b) return a.d < b.d end)
    for i = 1, math.min(#near, math.max(0, shooters - 1)) do list[#list + 1] = near[i].unit end
    return list, kind
end

local function normalise(x, y, z)
    local l = math.sqrt(x*x + y*y + z*z)
    if l < 1e-6 then return end
    return x / l, y / l, z / l
end

function gadget:ProjectileCreated(projectile, owner, weapon)
    if spawning then return end
    local s = owner and squads[owner]
    if not s then return end
    local w = s.t.number[weapon]
    if not w then return end
    local frame = sp.GetGameFrame()
    -- Living troopers of this weapon's type in index order; its shot n is fired by the ((n - 1) mod alive)-th.
    local living = livingOf(s, w)
    if #living == 0 then
        -- Nobody of this type is left (AllowWeaponTarget should have stopped it): the round never leaves.
        GG.ReguSuppress[projectile] = true
        sp.DeleteProjectile(projectile)
        log(1, "squad %d weapon %d fired with no trooper of its type: round removed", owner, w)
        return
    end
    s.shot[w] = (s.shot[w] or 0) + 1
    local shot = s.shot[w]
    local k = (shot - 1) % #living + 1
    if k == 1 then s.salvo = s.salvo + 1 end
    local trooper = living[k]
    s.targets[w] = s.targets[w] or {}
    if frame - (s.retarget[w] or -100) >= RETARGET or (k == 1 and not (s.targets[w][1] and sp.ValidUnitID(s.targets[w][1]))) then
        s.retarget[w] = frame
        local kind
        s.targets[w], kind = salvoTargets(owner, s, weapon, w, #living)
        local names = {}
        for i, t in ipairs(s.targets[w]) do names[i] = t .. ":" .. nameOf(t) end
        log(1, "squad %d weapon %d targets (shot %d): %d shooters, target kind %s, spread over %d: %s", owner, w, shot,
            #living, tostring(kind), #s.targets[w], table.concat(names, " "))
    end
    local px, py, pz = sp.GetProjectilePosition(projectile)
    local vx, vy, vz, speed = sp.GetProjectileVelocity(projectile)
    if not (px and speed and speed > 0) then return end
    if BASELINE then
        flying[projectile] = {squad = owner, trooper = trooper - 1, target = s.targets[w][1], shot = shot, frame = frame}
        tally[owner] = tally[owner] or {shots = 0, hits = 0, damage = 0, misses = 0}
        tally[owner].shots = tally[owner].shots + 1
        return
    end
    local valid = {}
    for _, t in ipairs(s.targets[w]) do if sp.ValidUnitID(t) and not sp.GetUnitIsDead(t) then valid[#valid + 1] = t end end
    local main, target = valid[1], valid[(k - 1) % math.max(1, #valid) + 1]
    -- Where Recoil aimed (main target) and where this trooper aims.
    local ax, ay, az, bx, by, bz
    if main then
        ax, ay, az = aimPoint(main)
        bx, by, bz = aimPoint(target)
    else
        ax, ay, az = px + vx * 20, py + vy * 20, pz + vz * 20   -- ground or no target: keep the aimed line
        bx, by, bz = ax, ay, az
    end
    -- This trooper's slot (its hit box, or the wedge turned with the unit), a little ahead toward the target.
    local ux, uy, uz = sp.GetUnitPosition(owner)
    local sx, _, sz = trooperCentre(owner, s, trooper)
    if not sx then
        local fx, _, fz = sp.GetUnitDirection(owner)
        local fl = math.sqrt(fx * fx + fz * fz)
        if fl < 1e-6 then fx, fz, fl = 0, 1, 1 end
        fx, fz = fx / fl, fz / fl
        local slot = slots(#s.hp)[trooper]
        sx = ux + (-fz * slot.x + fx * slot.z) * 8   -- x mirrored, like the kena_* boxes
        sz = uz + (fx * slot.x + fz * slot.z) * 8
    end
    local hx, hz = bx - sx, bz - sz
    local hl = math.sqrt(hx * hx + hz * hz)
    -- Not aimed yet (still turning, or facing the way it runs): this trooper holds its fire.
    local facing = s.yaw[trooper]
    if facing and hl > 1e-6 then
        local off = math.abs(angleDiff(math.atan2(hx, hz), facing))
        if off > AIM_TOL then
            GG.ReguSuppress[projectile] = true
            sp.DeleteProjectile(projectile)
            s.held = s.held + 1
            log(2, "squad %d weapon %d shot %d: trooper %d HELD, barrel %.0f deg off its target %s", owner, w, shot,
                trooper - 1, math.deg(off), tostring(target))
            return
        end
    end
    if hl > 1e-6 then sx, sz = sx + hx / hl * MUZZLE_AHEAD * 8, sz + hz / hl * MUZZLE_AHEAD * 8 end
    local sy = sp.GetGroundHeight(sx, sz) + (py - uy)
    local spread = 0
    if main then
        local dist = math.sqrt((bx - sx) ^ 2 + (by - sy) ^ 2 + (bz - sz) ^ 2)
        spread = SPREAD_NEAR + (SPREAD_FAR - SPREAD_NEAR) * math.min(1, dist / WeaponDefs[weapon].range)
        local fx, fz = (bx - sx) / math.max(dist, 1e-6), (bz - sz) / math.max(dist, 1e-6)
        local fl = math.sqrt(fx * fx + fz * fz)
        local side, up = gauss() * spread * 8, gauss() * spread * 8
        if fl > 1e-6 then bx, bz = bx - fz / fl * side, bz + fx / fl * side end
        by = by + up
    end
    local ox, oy, oz = normalise(ax - px, ay - py, az - pz)
    local nx, ny, nz = normalise(bx - sx, by - sy, bz - sz)
    if not ox or not nx then return end
    -- Keep the weapon's own spread and gravity lead: turn the flight by the turn from the old to the new aim.
    local wx, wy, wz = normalise(vx / speed + nx - ox, vy / speed + ny - oy, vz / speed + nz - oz)
    if not wx then return end
    -- Replace the round with one fired from the trooper's slot. Moving and turning a live round does not work:
    -- Recoil's unit collision keeps using the round's original line, so turned rounds flew through their targets
    -- (log 2026-12-12: 26 hits of 156). The replacement is a real Recoil projectile built on the new line.
    -- Cannon Trajectories (layer 0) already took half a tick of gravity off this round and will do it again for
    -- the new one: put it back first.
    local gravity = sp.GetProjectileGravity(projectile) or 0
    local ttl = sp.GetProjectileTimeToLive and sp.GetProjectileTimeToLive(projectile)
        or math.ceil(WeaponDefs[weapon].range / speed) + 2
    local range2 = WeaponDefs[weapon].range * 2
    spawning = true
    local new = sp.SpawnProjectile(weapon, {
        -- "end" lies on the round's own line: a missile steers toward its end point, so a point beside the line
        -- would bend it. Squad rounds are dumb: they fly the line they were fired on (user 2026-12-12).
        pos = {sx, sy, sz}, ["end"] = {sx + wx * range2, sy + wy * range2, sz + wz * range2},
        speed = {wx * speed, wy * speed + gravity * .5, wz * speed},
        owner = owner, team = sp.GetUnitTeam(owner), ttl = ttl,
    })
    spawning = false
    if not new then
        log(1, "squad %d weapon %d shot %d: SpawnProjectile failed, round %d left as fired", owner, w, shot, projectile)
        return
    end
    GG.ReguSuppress[projectile] = true   -- recoil_unity_faction2_fx.lua drops the old round's muzzle event
    sp.DeleteProjectile(projectile)
    -- No homing, even for rockets: a squad round never locks on (user 2026-12-12: "peluru ga auto aim").
    flying[new] = {squad = owner, trooper = trooper - 1, target = target, shot = shot, frame = frame, w = w,
        spread = spread, dist = main and math.sqrt((bx - sx) ^ 2 + (bz - sz) ^ 2) / 8 or 0}
    tally[owner] = tally[owner] or {shots = 0, hits = 0, damage = 0, misses = 0}
    tally[owner].shots = tally[owner].shots + 1
    -- Rounds per trooper since the last status line (compare with Unity's shots/kicks/tracers in regu.log).
    tally[owner].per = tally[owner].per or {}
    tally[owner].per[trooper] = (tally[owner].per[trooper] or 0) + 1
    local turn = math.deg(math.acos(math.max(-1, math.min(1, ox * nx + oy * ny + oz * nz))))
    -- How close the new straight line passes the target's aim point (no gravity), and the old line for comparison.
    local function pass(x0, y0, z0, dx, dy, dz)
        local rx, ry, rz = bx - x0, by - y0, bz - z0
        local along = rx * dx + ry * dy + rz * dz
        return math.sqrt(math.max(0, rx*rx + ry*ry + rz*rz - along * along)) / 8
    end
    local ovx, ovy, ovz = normalise(vx, vy, vz)
    log(2, "squad %d w%d shot %d aim check: new line passes %.2f m from target (old line from rig %.2f m), vy %.3f -> %.3f",
        owner, w, shot, pass(sx, sy, sz, wx, wy, wz), pass(px, py, pz, ovx, ovy, ovz), vy / speed, wy)
    log(2, "squad %d w%d shot %d (projectile %d -> %d) trooper %d from (%.1f,%.1f,%.1f) m -> %s %s, turned %.1f deg, %.0f m",
        owner, w, shot, projectile, new, trooper - 1, sx / 8, sy / 8, sz / 8, tostring(target), target and nameOf(target) or
        "aimed line", turn, math.sqrt((bx - sx)^2 + (bz - sz)^2) / 8)
end

-- Where each squad round ends, and what it hit (log level 2), plus a hit tally in the status line.
function gadget:ProjectileDestroyed(projectile)
    GG.ReguSuppress[projectile] = nil
    local f = flying[projectile]
    if not f then return end
    flying[projectile] = nil
    if not f.hit then
        local t = tally[f.squad]
        if t then t.misses = t.misses + 1 end
        local x, y, z = sp.GetProjectilePosition(projectile)
        local miss = "?"
        if x and f.target and sp.ValidUnitID(f.target) then
            local tx, ty, tz = aimPoint(f.target)
            miss = string.format("%.1f m from target, ground %.1f m below", math.sqrt((x - tx)^2 + (y - ty)^2 + (z - tz)^2) / 8,
                (y - sp.GetGroundHeight(x, z)) / 8)
        end
        log(2, "squad %d shot %d (projectile %d) trooper %d MISSED, ended at (%.1f,%.1f,%.1f) m after %d frames, %s"
            .. " | dist %.1f m spread %.2f m", f.squad, f.shot, projectile, f.trooper, (x or 0) / 8, (y or 0) / 8,
            (z or 0) / 8, sp.GetGameFrame() - f.frame, miss, f.dist or 0, f.spread or 0)
    end
end

function gadget:UnitDamaged(unit, def, team, damage, paralyzer, weapon, projectile)
    local f = projectile and flying[projectile]
    if not f then return end
    f.hit = true
    local t = tally[f.squad]
    if t then t.hits, t.damage = t.hits + 1, t.damage + damage end
    log(2, "squad %d shot %d (projectile %d) trooper %d HIT %d %s%s for %.1f | dist %.1f m spread %.2f m", f.squad,
        f.shot, projectile, f.trooper, unit, nameOf(unit),
        unit == f.target and "" or string.format(" (aimed at %s)", tostring(f.target)), damage, f.dist or 0, f.spread or 0)
end

-- Is the squad inside an allied, finished Command Core's repair zone (markas_rawat.lua)?
local function atCommandCore(unit)
    if zoneRadius <= 0 then return false end
    local x, _, z = sp.GetUnitPosition(unit)
    local ally = sp.GetUnitAllyTeam(unit)
    for _, other in ipairs(sp.GetUnitsInCylinder(x, z, zoneRadius)) do
        local def = UnitDefs[sp.GetUnitDefID(other)]
        if def and def.name:find("inti_komando", 1, true) and sp.GetUnitAllyTeam(other) == ally
            and not sp.GetUnitIsBeingBuilt(other) then
            return true
        end
    end
    return false
end

-- Keep the troopers in step with health changed outside combat (repair, build progress, max-health changes).
local function reconcile(unit, s)
    local hp, maxHp, _, _, build = sp.GetUnitHealth(unit)
    if not hp then return end
    local sum, cap = 0, 0
    for i, v in ipairs(s.hp) do
        local top = full(unit, s, i)
        if v > top then s.hp[i] = top; v = top end
        sum = sum + v
        if v > 0 then cap = cap + top end
    end
    -- Healing beyond what the survivors can hold: at a Command Core the fallen come back, front slots first, each
    -- as the type it was; elsewhere the extra is refused.
    if hp > cap + .01 and (build or 1) >= 1 and atCommandCore(unit) then
        for i, v in ipairs(s.hp) do
            if hp <= cap + .01 then break end
            if v <= 0 then
                s.hp[i] = .01
                sum, cap = sum + .01, cap + full(unit, s, i)
                switchBox(unit, s, i, true)
                log(1, "squad %d trooper %d back at the Command Core as %s (weapon %d)", unit, i - 1,
                    WeaponDefs[s.t.weapon[s.t.kind[i]]] and WeaponDefs[s.t.weapon[s.t.kind[i]]].name or "?", s.t.kind[i])
            end
        end
    end
    if hp > cap + .01 then
        log(2, "squad %d health %.1f above what the living troopers can hold (%.1f): capped", unit, hp, cap)
        sp.SetUnitHealth(unit, cap); hp = cap
    end
    local diff = hp - sum
    if diff > .01 then
        -- Healing: the most wounded living trooper (lowest share of its own full health) first.
        local start = diff
        while diff > .01 do
            local low, lowShare
            for i, v in ipairs(s.hp) do
                local top = full(unit, s, i)
                if v > 0 and v < top - .01 and (not low or v / top < lowShare) then low, lowShare = i, v / top end
            end
            if not low then break end
            local add = math.min(diff, full(unit, s, low) - s.hp[low])
            s.hp[low], diff = s.hp[low] + add, diff - add
        end
        if start > .5 then log(2, "squad %d healed %.1f -> hp %s", unit, start, hpText(s)) end
    elseif diff < -.01 then
        -- Damage that skipped UnitPreDamaged: take it from the most wounded first.
        log(1, "squad %d lost %.1f health outside a hit; taken from the most wounded", unit, -diff)
        while diff < -.01 do
            local low
            for i, v in ipairs(s.hp) do if v > 0 and (not low or v < s.hp[low]) then low = i end end
            if not low then break end
            local take = math.min(-diff, s.hp[low])
            s.hp[low], diff = s.hp[low] - take, diff + take
            if s.hp[low] <= 0 then switchBox(unit, s, low, false) end
        end
    end
    publish(unit, s)
end

local function status(unit, s)
    local hp, maxHp, _, _, build = sp.GetUnitHealth(unit)
    local x, _, z = sp.GetUnitPosition(unit)
    local vx, _, vz = sp.GetUnitVelocity(unit)
    local kind, _, target = sp.GetUnitWeaponTarget(unit, 1)
    local reload = sp.GetUnitWeaponState(unit, 1, "reloadFrame")
    local commands = sp.GetUnitCommandCount and sp.GetUnitCommandCount(unit) or -1
    local bursts = {}
    for w in ipairs(s.t.weapon) do
        bursts[w] = string.format("w%d:%d alive/burst %s", w, s.aliveW[w] or 0, tostring(sp.GetUnitWeaponState(unit, w, "burst")))
    end
    log(1, "squad %d status hp %.0f/%.0f build %.2f troopers %s alive %d [%s] at (%.0f,%.0f) m speed %.1f m/s " ..
        "target %s:%s reload %s (now %d) commands %d rounds %d enemies aim at t%s | fired %d hit %d missed %d damage dealt %.0f held %d", unit, hp or -1, maxHp or -1, build or -1, hpText(s),
        s.alive or 0, table.concat(bursts, " "), (x or 0) / 8, (z or 0) / 8,
        math.sqrt((vx or 0)^2 + (vz or 0)^2) * 30 / 8, tostring(kind), tostring(target), tostring(reload),
        sp.GetGameFrame(), commands, s.salvo, tostring(s.aimAt), tally[unit] and tally[unit].shots or 0, tally[unit] and tally[unit].hits or 0,
        tally[unit] and tally[unit].misses or 0, tally[unit] and tally[unit].damage or 0, s.held)
    local t = tally[unit]
    if t and t.per then
        local parts = {}
        for i = 1, #s.hp do parts[#parts + 1] = string.format("%d:%d", i - 1, t.per[i] or 0) end
        log(1, "squad %d rounds per trooper (last 5 s): %s", unit, table.concat(parts, " "))
        t.per = {}
    end
end

-- Enemies aim at one living trooper's hit box, a different one every AIM_EVERY frames.
local function moveAim(unit, s)
    local living = {}
    for i, hp in ipairs(s.hp) do if hp > 0 and s.kena and s.kena[i] then living[#living + 1] = i end end
    if #living == 0 then return end
    local i = living[math.random(#living)]
    local x, y, z = sp.GetUnitPiecePosition(unit, s.kena[i])
    if x then sp.SetUnitMidAndAimPos(unit, 0, 9, 0, x, y + TROOPER_CENTRE, z, true) end
    s.aimAt = i - 1
end

-- Every frame: turn each living trooper toward where it should face, and publish the yaws when they change.
local function turnTroopers(unit, s, frame)
    local vx, _, vz = sp.GetUnitVelocity(unit)
    local moving = vx and math.sqrt(vx * vx + vz * vz) > MOVING
    local moveYaw = moving and math.atan2(vx, vz)
    local dx, _, dz = sp.GetUnitDirection(unit)
    local rest = math.atan2(dx or 0, dz or 1)
    local ux, _, uz = sp.GetUnitPosition(unit)
    local byWeapon = {}
    for w in ipairs(s.t.weapon) do
        local living = livingOf(s, w)
        if #living > 0 and frame - (s.retarget[w] or -100) >= RETARGET then
            s.retarget[w] = frame
            s.targets[w] = salvoTargets(unit, s, s.t.weapon[w], w, #living)
        end
        local valid = {}
        for _, t in ipairs(s.targets[w] or {}) do if sp.ValidUnitID(t) and not sp.GetUnitIsDead(t) then valid[#valid + 1] = t end end
        byWeapon[w] = {living = living, valid = valid}
    end
    local parts, changed = {}, false
    for i, hp in ipairs(s.hp) do
        local yaw = s.yaw[i] or rest
        if hp > 0 then
            local b = byWeapon[s.t.kind[i]]
            local k = 1
            for n, j in ipairs(b.living) do if j == i then k = n end end
            local target = #b.valid > 0 and b.valid[(k - 1) % #b.valid + 1]
            local want = moveYaw or rest
            if target then
                local sx, _, sz = trooperCentre(unit, s, i)
                sx, sz = sx or ux, sz or uz
                local tx, _, tz = aimPoint(target)
                local bearing = math.atan2(tx - sx, tz - sz)
                if not moving or math.abs(angleDiff(bearing, moveYaw)) <= MOVE_ARC then want = bearing end
            end
            local d = angleDiff(want, yaw)
            yaw = yaw + math.max(-TURN, math.min(TURN, d))
        end
        s.yaw[i] = yaw
        parts[i] = tostring(math.floor(math.deg(yaw) % 360 / 3 + .5) % 120)   -- 3-degree steps
    end
    local text = table.concat(parts, ",")
    if text ~= s.yawText then
        s.yawText = text
        sp.SetUnitRulesParam(unit, "regu_hadap", text, {inlos = true})
    end
end

function gadget:GameFrame(frame)
    for unit, s in pairs(squads) do turnTroopers(unit, s, frame) end
    if frame % AIM_EVERY == 0 then
        for unit, s in pairs(squads) do moveAim(unit, s) end
    end
    -- First tick of each round: did the new start and flight stick?
    for projectile, f in pairs(flying) do
        if f.frame == frame - 1 and not f.checked then
            f.checked = true
            local x, y, z = sp.GetProjectilePosition(projectile)
            local vx, vy, vz = sp.GetProjectileVelocity(projectile)
            if x then
                log(2, "squad %d shot %d tick 1 at (%.1f,%.1f,%.1f) m vel (%.2f,%.2f,%.2f) elmo/frame", f.squad, f.shot,
                    x / 8, y / 8, z / 8, vx, vy, vz)
            end
        end
    end
    if frame % 15 ~= 0 then return end
    for unit, s in pairs(squads) do
        reconcile(unit, s)
        if frame % 150 == 0 then status(unit, s) end
    end
end

-- A trooper type with nobody left does not pick targets.
function gadget:AllowWeaponTarget(attacker, target, number, weapon, priority)
    priority = priority or 1   -- Recoil passes nil at times; the handler then fails on math.max (log 2026-12-12)
    local s = squads[attacker]
    if s and number and s.aliveW[number] == 0 then return false, priority end
    return true, priority
end

-- Sandbox test hook: "regu|KILL|<unit> <slot>".
function gadget:RecvLuaMsg(message)
    local unit, slot = message:match("^regu|KILL|(%d+) (%d+)$")
    if not unit or (sp.GetModOptions() or {}).sandbox ~= "1" then return end
    unit, slot = tonumber(unit), tonumber(slot) + 1
    local s = squads[unit]
    if not s or not s.hp[slot] or s.hp[slot] <= 0 then return end
    local hp = sp.GetUnitHealth(unit)
    local lost = s.hp[slot]
    s.hp[slot] = 0
    switchBox(unit, s, slot, false)
    log(1, "squad %d trooper %d killed by the sandbox test hook", unit, slot - 1)
    if hp then sp.SetUnitHealth(unit, math.max(.01, hp - lost)) end
    publish(unit, s)
end

function gadget:Initialize()
    for id, t in pairs(types) do
        local list = {}
        for w, wd in ipairs(t.weapon) do
            Script.SetWatchProjectile(wd, true)
            Script.SetWatchAllowTarget(wd, true)
            local count = 0
            for i = 1, t.n do if t.kind[i] == w then count = count + 1 end end
            list[w] = string.format("w%d %s x%d (burst %s, range %.0f m, blast radius %.1f m)", w, WeaponDefs[wd].name,
                count, tostring(WeaponDefs[wd].salvoSize), WeaponDefs[wd].range / 8, WeaponDefs[wd].damageAreaOfEffect / 8)
        end
        log(1, "squad type %s: %d troopers, %.0f hp, %s", UnitDefs[id].name, t.n, t.total, table.concat(list, "; "))
    end
    for _, unit in ipairs(sp.GetAllUnits()) do gadget:UnitCreated(unit, sp.GetUnitDefID(unit)) end
end
