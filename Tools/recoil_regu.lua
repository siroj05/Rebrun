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

local LOG = tonumber((Spring.GetModOptions() or {}).regu_log) or 1
local SPACING = 3.6 * 8      -- elmos between troopers (SquadTroopers.cs Spacing)
local SPREAD = 10 * 8        -- elmos around the main target where the other shots look for enemies
-- Wider since 2026-12-13 (user: "terlalu sempit, deket-deketan banget"; was 2.6 x 2.1).
local SLOT_SPACING, ROW_DEPTH, MUZZLE_AHEAD = 3.6, 3.0, .8   -- metres, as SquadTroopers.cs
local BASELINE = false     -- true: leave every round as Recoil fired it (hit-rate comparison)
local spawning = false
GG.ReguSuppress = GG.ReguSuppress or {}
local RETARGET = 15          -- frames between target list refreshes
local BRACE_FRAMES = 6       -- frames after stopping before stationary weapons (Bazooka) fire from kuda-kuda
local COMBAT_ADVANCE_SPEED = 2.0 * 8   -- elmos/s: advance speed while firing on the move (walk_fire pace)
local COMBAT_MOVE_HOLD = 18            -- frames after mobile fire before returning to full sprint speed
local DISENGAGE_PAD = 3 * 8            -- elmos past range before FIGHT disengages a kiting target
local SWITCH_MARGIN = 5 * 8            -- elmos closer another threat must be before FIGHT switches off engaged target
-- Per-trooper target selection inside enemy squads (Option B, CoH-style nearest + soft anti-stack spread):
-- Each trooper picks the living enemy trooper closest to its own position, with a light penalty per squadmate
-- already aiming at that exact enemy trooper so 5v5 squads spread naturally across front-line targets instead of
-- converging on the empty squad centre or hive-minding one body.
local SLOT_SPREAD_PENALTY = 2.8 * 8    -- elmos added to score per squadmate already claiming that enemy trooper
local SLOT_SWITCH_MARGIN = 3.0 * 8     -- elmos hysteresis before switching off a locked living enemy trooper
-- Accuracy (user 2026-12-12): each round aims at a point scattered around the target, Gaussian, sideways and up/down.
-- Spread (metres, one standard deviation) grows linearly with distance: close shots mostly hit, long ones often miss.
local SPREAD_NEAR, SPREAD_FAR = .05, .32
-- Tank cannons vs squads (user 2026-12-18: "semua canon tank di nerf klo nembak squad sering miss"): a shell fired at a
-- squad leaves with a Gaussian error of TANK_SPREAD_SIDE sideways and TANK_SPREAD_RANGE along the line (metres, one
-- standard deviation, any distance), so it often lands beside the troopers. Every gun of a tracked/wheeled vehicle
-- (found by its track/wheel rig), not the artillery arc weapons that already scatter. Machine guns too (user: "semua mg
-- di tank di nerf hal yang sama"), with a tighter error since a bullet has no blast: MG_SPREAD_*.
local TANK_SPREAD_SIDE, TANK_SPREAD_RANGE = 2.5 * 8, 3.5 * 8
local MG_SPREAD_SIDE, MG_SPREAD_RANGE = 1.3 * 8, 1.3 * 8
local tankCannon = {}   -- weaponDefID -> {side, range} error in elmos
local function gauss()   -- Box-Muller, synced math.random
    local u = math.max(math.random(), 1e-9)
    return math.sqrt(-2 * math.log(u)) * math.cos(2 * math.pi * math.random())
end

local sp = Spring
-- Forked engine (D:/code/GAME DEV/recoil-fork): trooper movement (moveMembers and what it calls, formation.offset and
-- formation.adjust) runs in C++ (rts/Lua/LuaExperimentalSquad.cpp), operation for operation the same as the Lua below.
-- Modoption regu_native=0 keeps the Lua version (A/B tests). The official engine has no ExperimentalSquadStep.
-- Version 2 (2026-12-22): spots with their own walking speed (recoil_formation.lua); version 3 (2026-12-29): nobody aims at an
-- enemy behind a house. An older fork runs the Lua version.
local native = sp.ExperimentalSquadVersion ~= nil and sp.ExperimentalSquadVersion() == 3
    and (sp.GetModOptions() or {}).regu_native ~= "0"
local function syncHp(unit, s, i)
    if native then sp.ExperimentalSquadHp(unit, i, s.hp[i]) end
end
-- unitDefID -> {n = troopers, kind = weapon number per slot, design = HP per slot, total = sum of design HP,
-- weapon = WeaponDef id per weapon number, number = weapon number per WeaponDef id}
local types = {}
local crewKinds = {}         -- type -> its customParams, for crews.kind once that file is loaded
for id, def in pairs(UnitDefs) do
    local cp = def.customParams or {}
    local n = tonumber(cp.regu)
    if n and n > 0 then
        local t = {n = n, kind = {}, design = {}, total = 0, weapon = {}, number = {}, stationary = {},
            baseSpeed = def.speed or 0, wide = tonumber(cp.regu_lebar) or 1}   -- wide: formation scale
        for v in (cp.regu_jenis or ""):gmatch("%d+") do t.kind[#t.kind + 1] = tonumber(v) end
        for v in (cp.regu_hp or ""):gmatch("[%d.]+") do t.design[#t.design + 1] = tonumber(v) end
        local diam = {}
        for v in (cp.regu_diam or ""):gmatch("%d+") do diam[#diam + 1] = tonumber(v) == 1 end
        for i = 1, n do
            t.kind[i] = t.kind[i] or 1
            t.design[i] = t.design[i] or 1
            t.total = t.total + t.design[i]
        end
        for w, entry in ipairs(def.weapons or {}) do
            t.weapon[w], t.number[entry.weaponDef] = entry.weaponDef, w
            t.stationary[w] = diam[w] == true
            local wcp = WeaponDefs[entry.weaponDef].customParams or {}
            if wcp.regu_isi then
                t.magazine = t.magazine or {}
                t.magazine[w] = {size = tonumber(wcp.regu_isi), gap = math.floor(tonumber(wcp.regu_jeda) * 30 + .5),
                    reload = math.floor(tonumber(wcp.regu_muat) * 30 + .5)}
            end
        end
        crewKinds[t] = cp
        types[id] = t
    end
end
local zoneRadius = UnitDefNames.inti_komando and tonumber(UnitDefNames.inti_komando.customParams.radius_zona) or 0
local AIM_EVERY = 10         -- frames between enemy aim point moves
-- Facing (user 2026-12-12): each trooper turns at TURN per frame, toward its own target when standing, along the
-- squad's motion when moving (turning to a target only within MOVE_ARC of it), and fires only when its barrel is
-- within AIM_TOL of the target. Running away: the enemy is behind, nobody fires. Unity draws the same yaw (REGUYAW).
local TURN = math.rad(300) / 30
-- Magazines (weapon customParams regu_isi, regu_jeda, regu_muat; the four-tube launcher of Faction 2, user 2026-12-25:
-- "bazooka menembak 4 kali dengan jeda 2 detik, setelah 4 bazookanya menembak reload 5 detik"). Every trooper counts its
-- own rounds. The Recoil weapon fires single rounds and its script (scripts/regu_magasin.lua) asks GG.ReguSiap first, so
-- one only leaves when a trooper stands, has shouldered its launcher and points it at its target. Unity reads the rules
-- param "regu_isi": per slot "-" or the rounds left, "a" while it aims, "r<frame>" while it reloads (since that frame).
local SHOULDER = 15          -- frames from the first sight of a target to the first round (the aim clip, .5 s)
local LOWER = 45             -- frames without a target before the launcher comes down again
local TOP_UP = 90            -- frames without a target before a launcher with some rounds left is filled up
local APART = 27             -- frames between the rounds of two troopers of one squad (.9 s, as in the Blender demo)
local RELOAD_CLIP = 15       -- the reload clip starts this many frames after the last round (the kick comes first)
local AIM_TOL = math.rad(10)
local MOVE_ARC = math.rad(60)
local MOVING = .3 * 8 / 30     -- elmos per frame: above this the squad is moving
local function angleDiff(a, b)
    return (a - b + math.pi) % (2 * math.pi) - math.pi
end
local TROOPER_RADIUS = .5 * 8
local TROOPER_CENTRE = 1 * 8 -- hit box centre above its piece origin (box 2 m tall)

local formation = VFS.Include("LuaRules/experimental_formation.lua")
local crews = VFS.Include("LuaRules/experimental_awak.lua")   -- squads that serve one heavy gun (Tools/recoil_awak.lua)
local squads = {}            -- unitID -> state
local flying = {}            -- projectileID -> {squad, trooper, target, shot}
local tally = {}             -- squadID -> {shots, hits, damage, misses}

-- SquadTroopers.Slots: wedge rows of 1, 2, 3, ... (metres, x right, z forward), centred on z.
local slotCache = {}
local function slots(count, wide)
    wide = wide or 1
    local key = count .. ":" .. wide
    if slotCache[key] then return slotCache[key] end
    local list, index, row, mean = {}, 0, 0, 0
    while index < count do
        local inRow = math.min(row + 1, count - index)
        for k = 0, inRow - 1 do
            index = index + 1
            list[index] = {x = (k - (inRow - 1) * .5) * SLOT_SPACING * wide, z = -row * ROW_DEPTH * wide}
            mean = mean + list[index].z
        end
        row = row + 1
    end
    mean = mean / count
    for _, v in ipairs(list) do v.z = v.z - mean end
    slotCache[key] = list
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

-- The frame on which Recoil may ask for the next round of magazine weapon w.
local function scheduleRound(unit, s, w)
    local first = math.huge
    for _, m in ipairs(s.mag) do
        if m.w == w and s.hp[m.slot] > 0 then first = math.min(first, m.ready) end
    end
    if first == math.huge then return end
    sp.SetUnitWeaponState(unit, w, {reloadState = math.max(sp.GetGameFrame() + 1, s.nextRound[w] or 0, first)})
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
            if s.t.magazine and s.t.magazine[w] then
                scheduleRound(unit, s, w)
                log(1, "squad %d weapon %d (%s): %s -> %d troopers, magazines of %d", unit, w,
                    WeaponDefs[s.t.weapon[w]].name, tostring(before), count, s.t.magazine[w].size)
            elseif s.t.crew then
                log(1, "squad %d crew: %s -> %d men", unit, tostring(before), count)
            elseif count > 0 then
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

function gadget:UnitCreated(unit, def, _, builder)
    local t = types[def]
    if not t then return end
    local n = t.n
    local hp, maxHp = sp.GetUnitHealth(unit)
    hp = hp or 0
    local s = {unit = unit, t = t, hp = {}, shot = {}, salvo = 0, targets = {}, retarget = {}, aliveW = {}, yaw = {}, held = 0,
        aim = {}, aimSlot = {}, moving = false, stoppedAt = -100, lastMobileFire = -100, throttled = false, members = {}, origins = {}}
    -- A unit under construction starts near zero health; every trooper starts alive and grows with it.
    for i = 1, n do s.hp[i] = math.max(hp * t.design[i] / t.total, .01) end
    if t.magazine then
        s.mag, s.nextRound = {}, {}
        for i = 1, n do
            local box = t.magazine[t.kind[i]]
            if box then s.mag[#s.mag + 1] = {slot = i, w = t.kind[i], left = box.size, ready = 0, last = -1000, seen = -1000} end
        end
    end
    squads[unit] = s
    s.native = native
    -- Brought up on a lift (Barracks T2 F2): see liftBoxes. resting: they set off one after another, as from any standstill.
    if builder and UnitDefs[sp.GetUnitDefID(builder)].customParams.lift then s.lift, s.resting = builder, true end
    if t.crew then crews.new(s) end
    if native then
        sp.ExperimentalSquadAdd(unit, n)
        for i = 1, n do syncHp(unit, s, i) end
    end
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
    if native then sp.ExperimentalSquadKena(unit, s.kena) end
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
    s.members = {}
    if native then sp.ExperimentalSquadRemove(unit) end
    squads[unit] = nil
end

function gadget:UnitTaken(unit, def, oldTeam, newTeam)
    if squads[unit] then log(1, "squad %d changes team %d -> %d", unit, oldTeam, newTeam) end
end

-- Middle of a trooper's hit box above its piece. The box of a crew man on the ground sinks with him (Tools/recoil_awak.lua).
local function boxMiddle(s, i) return TROOPER_CENTRE + (s.sunk and s.sunk[i] or 0) * .5 end

-- World centre of trooper i's hit box (nil without kena pieces).
local function trooperCentre(unit, s, i)
    local piece = s.kena and s.kena[i]
    if not piece then return end
    local x, y, z = sp.GetUnitPiecePosDir(unit, piece)
    if x then return x, y + boxMiddle(s, i), z end
end

-- The middle of trooper i's hit box as the engine tests it. trooperCentre above is where Unity draws the trooper and where the
-- squads' guns aim, but GetUnitPiecePosDir reads the first corner of the box's mesh: the box itself stands .5 m to the side of
-- that point and .5 m behind it, and half the rockets aimed there went past it (found 2026-12-25). Only the rockets use this;
-- the duels behind the rifles' approved numbers were fought with the other point.
local function boxCentre(unit, s, i)
    local piece = s.kena and s.kena[i]
    if not piece then return end
    local px, py, pz = sp.GetUnitPiecePosition(unit, piece)
    local x, y, z = sp.GetUnitPosition(unit)
    local front, up, right = sp.GetUnitVectors(unit)
    if not (px and x and front) then return end
    return x + front[1] * pz + up[1] * py + right[1] * px, y + front[2] * pz + up[2] * py + right[2] * px + boxMiddle(s, i),
        z + front[3] * pz + up[3] * py + right[3] * px
end

-- Shots that go through several troopers (Tools/recoil_tembus.lua): the living ones on a line, tested against the same boxes as the
-- engine's: {slot, way to him, way through him}. nil for a unit that is no squad.
GG.ReguSepanjang = function(unit, x, y, z, dx, dy, dz, length)
    local s = squads[unit]
    if not (s and s.kena and s.kena[1]) then return end
    local list = {}
    local front, up, right = sp.GetUnitVectors(unit)
    for i, hp in ipairs(s.hp) do
        local cx, cy, cz
        if hp > 0 then cx, cy, cz = boxCentre(unit, s, i) end
        if cx then
            local size = {sp.GetUnitPieceCollisionVolumeData(unit, s.kena[i])}
            local enter, leave = 0, length
            for k, axis in ipairs({right, up, front}) do
                local from = (x - cx) * axis[1] + (y - cy) * axis[2] + (z - cz) * axis[3]
                local along, half = dx * axis[1] + dy * axis[2] + dz * axis[3], (size[k] or 0) / 2
                if math.abs(along) > 1e-6 then
                    local a, b = (-half - from) / along, (half - from) / along
                    enter, leave = math.max(enter, math.min(a, b)), math.min(leave, math.max(a, b))
                elseif math.abs(from) > half then
                    leave = -1
                end
            end
            if leave > enter then list[#list + 1] = {i, enter, leave - enter} end
        end
    end
    return list
end

-- Middle of the hit box of living trooper i, and how many troopers the squad started with (for a gun that picks its man itself).
GG.ReguTitik = function(unit, i)
    local s = squads[unit]
    if s and (s.hp[i] or 0) > 0 then return boxCentre(unit, s, i) end
end
GG.ReguIsi = function(unit) return squads[unit] and #squads[unit].hp end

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
    -- A shot that goes through everything in line: the engine's own hit counts for nothing, recoil_tembus.lua names each trooper.
    if wd and wd.customParams.tembus and projectile and projectile >= 0 then return 0, 0 end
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
            -- A blast of our own side hurts only the troopers it reaches. The engine measures to the volume round the whole
            -- squad: a rocket that burst on an enemy 7 m away killed a trooper of the squad that fired it.
            if attacker and sp.AreTeamsAllied(team, sp.GetUnitTeam(attacker) or -1) then
                damage = damage * base
                if damage <= 0 then return 0, 0 end
            end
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
    local named = GG.ReguKena
    if named then
        if (s.hp[named] or 0) <= 0 then return 0, 0 end
        victims, how = {{named, damage}}, "slug in line"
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
        syncHp(unit, s, i)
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
    local _, _, _, mx, my, mz, ax, ay, az = sp.GetUnitPosition(unit, true, true)
    return ax or mx, ay or my, az or mz
end

-- Exact world aim point for a target unit and optional living trooper slot inside an enemy squad.
local function targetPoint(target, slot)
    local ts = target and squads[target]
    if ts and slot and ts.hp[slot] and ts.hp[slot] > 0 then
        local x, y, z = trooperCentre(target, ts, slot)
        if x then return x, y, z end
    end
    return aimPoint(target)
end

-- Where a squad's rocket goes on a vehicle or building: its aim point (x, y, z), but at least `margin` inside its hit volume.
-- The volumes of most vehicles start at the middle of the model (their offsets were written from the ground, the engine counts
-- them from the middle), so the aim point lies on their lower edge and half the rockets would pass below. Units that are hit
-- on their pieces instead (Riot Robot F2) have no such volume: straight at the aim point.
local function insideVolume(unit, x, y, z, margin)
    if (UnitDefs[sp.GetUnitDefID(unit)].collisionVolume or {}).defaultToPieceTree then return x, y, z end
    local _, high, _, _, up, ahead = sp.GetUnitCollisionVolumeData(unit)
    local _, _, _, mx, my, mz = sp.GetUnitPosition(unit, true)
    local front, top = sp.GetUnitVectors(unit)
    if not (high and mx and front) then return x, y, z end
    local cx, cy, cz = mx + top[1] * up + front[1] * ahead, my + top[2] * up + front[2] * ahead, mz + top[3] * up + front[3] * ahead
    local reach = math.max(0, high / 2 - margin)
    local at = math.max(-reach, math.min(reach, (x - cx) * top[1] + (y - cy) * top[2] + (z - cz) * top[3]))
    return cx + top[1] * at, cy + top[2] * at, cz + top[3] * at
end

-- Does a house, a ruin or a wreck (Tools/recoil_penghalang.lua) stand between two points? The last metre at both ends does not
-- count, the same as for every other gun (ExperimentalSolids::Between in the fork).
local CHEST = .3 * 8        -- from the middle of a trooper's box up to a rifle at the shoulder
local solidRay = sp.ExperimentalSolidRay
local function walled(x0, y0, z0, x1, y1, z1)
    if not solidRay then return false end
    local dx, dy, dz = x1 - x0, y1 - y0, z1 - z0
    local length = math.sqrt(dx * dx + dy * dy + dz * dz)
    return length > 16 and solidRay(x0, y0, z0, dx / length, dy / length, dz / length, length - 8, 8) ~= nil
end

-- Pick the best living trooper inside enemy squad `target` for a shooter at (sx, sz) (Option B: nearest + soft spread).
-- For non-squad targets, returns (nil, x, y, z, dist). With the height of the shooter's rifle (sy) only what it can hit counts:
-- nothing comes back when a house stands in between.
local function pickTargetPoint(target, sx, sz, claimCounts, curSlot, sy, clearOnly)
    local ts = squads[target]
    if not ts then
        local tx, ty, tz = aimPoint(target)
        if not tx or sy and walled(sx, sy, sz, tx, ty, tz) then return end
        return nil, tx, ty, tz, math.sqrt((tx - sx) ^ 2 + (tz - sz) ^ 2)
    end
    local bestSlot, bestScore, bestD, bx, by, bz = nil, math.huge, math.huge, nil, nil, nil
    local curD, cx, cy, cz = nil, nil, nil, nil
    for j, hp in ipairs(ts.hp) do
        if hp > 0 then
            local x, y, z = trooperCentre(target, ts, j)
            if x and not (clearOnly and walled(sx, sy, sz, x, y, z)) then
                local d = math.sqrt((x - sx) ^ 2 + (z - sz) ^ 2)
                local claims = claimCounts and claimCounts[target .. ":" .. j] or 0
                local score = d + claims * SLOT_SPREAD_PENALTY
                if j == curSlot then curD, cx, cy, cz = d, x, y, z end
                if score < bestScore then
                    bestSlot, bestScore, bestD, bx, by, bz = j, score, d, x, y, z
                end
            end
        end
    end
    if not bestSlot then
        if clearOnly then return end
        local tx, ty, tz = aimPoint(target)
        if not tx or sy and walled(sx, sy, sz, tx, ty, tz) then return end
        return nil, tx, ty, tz, math.sqrt((tx - sx) ^ 2 + (tz - sz) ^ 2)
    end
    if curSlot and curD and bestSlot ~= curSlot then
        local curClaims = claimCounts and claimCounts[target .. ":" .. curSlot] or 0
        local curScore = curD + curClaims * SLOT_SPREAD_PENALTY
        if curScore <= bestScore + SLOT_SWITCH_MARGIN then
            bestSlot, bx, by, bz, bestD = curSlot, cx, cy, cz, curD
        end
    end
    if sy and not clearOnly and walled(sx, sy, sz, bx, by, bz) then   -- behind a house: is another one of them in the open?
        return pickTargetPoint(target, sx, sz, claimCounts, curSlot, sy, true)
    end
    return bestSlot, bx, by, bz, bestD
end

-- Does anybody who carries weapon w have a clear line to that unit?
local function clearLine(unit, s, w, other)
    if not solidRay then return true end
    for i, hp in ipairs(s.hp) do
        if hp > 0 and s.t.kind[i] == w then
            local x, y, z = trooperCentre(unit, s, i)
            if not x then return true end
            local _, tx = pickTargetPoint(other, x, z, nil, nil, y + CHEST)
            if tx then return true end
        end
    end
    return false
end

-- Main target first, then the enemies nearest to it that the squad can see and reach, up to one per living trooper. What stands
-- behind a house for all of them is left out.
local function salvoTargets(owner, s, weapon, w, shooters)
    local kind, _, main = sp.GetUnitWeaponTarget(owner, w)
    if kind ~= 1 or not main or not sp.ValidUnitID(main) then return {}, kind end
    local list = {clearLine(owner, s, w, main) and main or nil}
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
    local seen = {[main] = true}
    for _, e in ipairs(near) do
        if #list >= shooters then break end
        seen[e.unit] = true
        if clearLine(owner, s, w, e.unit) then list[#list + 1] = e.unit end
    end
    -- If fewer targets than shooters are clustered near `main`, also pick visible ground enemies within weapon range
    -- of the squad itself so a flanked squad can engage threats from multiple directions (CoH-style split fire).
    if #list < shooters then
        local flank = {}
        local _, oy, _ = sp.GetUnitPosition(owner)
        for _, other in ipairs(sp.GetUnitsInSphere(ox, oy, oz, range + 4 * 8)) do
            if not seen[other] and not sp.AreTeamsAllied(team, sp.GetUnitTeam(other)) and not sp.GetUnitIsDead(other) then
                local def = UnitDefs[sp.GetUnitDefID(other)]
                local los = sp.GetUnitLosState(other, ally)
                local x, _, z = sp.GetUnitPosition(other)
                local reach = math.sqrt((x - ox)^2 + (z - oz)^2) - (sp.GetUnitRadius(other) or 0)
                if def and not def.canFly and los and los.los and reach <= range then
                    flank[#flank + 1] = {unit = other, d = reach}
                end
            end
        end
        table.sort(flank, function(a, b) return a.d < b.d end)
        for _, e in ipairs(flank) do
            if #list >= shooters then break end
            if clearLine(owner, s, w, e.unit) then list[#list + 1] = e.unit end
        end
    end
    return list, kind
end

-- Which trooper may fire a round of magazine weapon w now: standing, launcher shouldered and on target, tube loaded; the
-- one that has waited longest.
local function magazineShooter(unit, s, w, frame)
    if frame < (s.nextRound[w] or 0) or s.moving or frame - (s.stoppedAt or -100) < BRACE_FRAMES
        or sp.GetUnitCurrentCommand(unit) == CMD.MOVE then return end
    local best
    for _, m in ipairs(s.mag) do
        if m.w == w and s.hp[m.slot] > 0 and m.left > 0 and m.ready <= frame and m.up and frame - m.up >= SHOULDER
            and (not best or m.ready < best.ready) then
            local target, yaw, aimed = s.aim[m.slot], s.yaw[m.slot], true
            if target then
                local sx, _, sz = trooperCentre(unit, s, m.slot)
                local tx, _, tz = targetPoint(target, s.aimSlot[m.slot])
                aimed = sx and tx and yaw and math.abs(angleDiff(math.atan2(tx - sx, tz - sz), yaw)) <= AIM_TOL
            end
            if aimed then best = m end
        end
    end
    return best
end

-- The unit script of a squad with magazines (scripts/regu_magasin.lua) asks this before every round.
function GG.ReguSiap(unit, w)
    local s = squads[unit]
    if not s or not s.mag or not s.t.magazine[w] then return true end
    return magazineShooter(unit, s, w, sp.GetGameFrame()) ~= nil
end

local function magazineFired(unit, s, m, frame)
    local box = s.t.magazine[m.w]
    m.left, m.last = m.left - 1, frame
    m.ready = frame + (m.left > 0 and box.gap or box.reload)
    if m.left == 0 then m.filling = frame end
    s.nextRound[m.w] = (s.aliveW[m.w] or 0) > 1 and frame + APART or 0
    scheduleRound(unit, s, m.w)
end

-- Per squad update: launchers go up and down with their targets, empty ones fill, half empty ones are topped up when
-- nobody is left to shoot at.
local function drill(unit, s, frame)
    local text, at = {}, 1
    for i = 1, #s.hp do
        local m = s.mag[at]
        if m and m.slot == i then
            at = at + 1
            local box = s.t.magazine[m.w]
            if m.filling and frame >= m.ready then m.left, m.filling = box.size, nil end
            local aims = false
            if s.hp[i] > 0 and not s.moving then
                aims = s.aim[i] ~= nil
                if not aims then aims = sp.GetUnitWeaponTarget(unit, m.w) == 2 end   -- ordered to shoot at the ground
            end
            if aims then m.seen, m.up = frame, m.up or frame
            elseif s.moving or frame - m.seen > LOWER then m.up = nil end
            if not m.filling and m.left < box.size and not aims and frame - math.max(m.seen, m.last) > TOP_UP then
                m.filling, m.ready = frame - RELOAD_CLIP, frame - RELOAD_CLIP + box.reload
                scheduleRound(unit, s, m.w)
            end
            text[i] = m.left .. (m.up and "a" or "") .. (m.filling and "r" .. m.filling or "")
        else
            text[i] = "-"
        end
    end
    text = table.concat(text, ",")
    if text ~= s.magText then
        s.magText = text
        sp.SetUnitRulesParam(unit, "regu_isi", text, {inlos = true})
    end
end

local function normalise(x, y, z)
    local l = math.sqrt(x*x + y*y + z*z)
    if l < 1e-6 then return end
    return x / l, y / l, z / l
end

-- Exact 3D launch velocity from (sx, sy, sz) to scattered point (bx, by, bz) at speed under gravity (elmos/frame^2).
-- Valid for ANY aim angle 0..180 deg (replaces the small-angle `v + n - o` shift which distorted wide flanking shots).
local function ballisticVel(sx, sy, sz, bx, by, bz, speed, gravity, komp)
    local dx, dy, dz = bx - sx, by - sy, bz - sz
    local dist = math.sqrt(dx * dx + dy * dy + dz * dz)
    if dist < 1e-6 or speed <= 1e-6 then return end
    if gravity >= -1e-6 then
        local nx, ny, nz = dx / dist, dy / dist, dz / dist
        return nx, ny, nz, nx * speed, ny * speed, nz * speed
    end
    local horiz = math.sqrt(dx * dx + dz * dz)
    if horiz < 1e-3 then
        local sySign = dy >= 0 and 1 or -1
        return 0, sySign, 0, 0, sySign * speed, 0
    end
    local t = dist / speed
    local vy, vh
    for _ = 1, 3 do
        vy = (dy - .5 * gravity * t * t) / math.max(t, 1e-3)
        local maxVy = speed * .95
        if vy > maxVy then vy = maxVy elseif vy < -maxVy then vy = -maxVy end
        vh = math.sqrt(math.max(1e-4, speed * speed - vy * vy))
        t = horiz / vh
    end
    local svx = dx / horiz * vh
    local svz = dz / horiz * vh
    local svy = vy
    -- Discrete Recoil tick integrates y(t) = y0 + t*vy0 + 0.5*g*t*(t+1). lintasan_meriam.lua (layer 0) subtracts 0.5*g
    -- when kompensasi_tick == "1", turning continuous svy into exact discrete velocity; otherwise compensate here.
    local spawnVy = komp and svy or (svy - .5 * gravity)
    return svx / speed, svy / speed, svz / speed, svx, spawnVy, svz
end

local function scatterTankShell(projectile, spread)
    local kind, target = sp.GetProjectileTarget(projectile)
    if kind ~= string.byte("u") or not squads[target] then return end
    local x, _, z = sp.GetProjectilePosition(projectile)
    local vx, vy, vz = sp.GetProjectileVelocity(projectile)
    local _, _, _, _, _, _, tx, _, tz = sp.GetUnitPosition(target, true, true)
    if not (x and vx and tx) then return end
    local d = math.sqrt((tx - x)^2 + (tz - z)^2)
    if d < 16 then return end
    local a = gauss() * spread[1] / d
    local k = math.max(.5, math.min(1.6, 1 + gauss() * spread[2] / d))
    local c, sn = math.cos(a), math.sin(a)
    sp.SetProjectileVelocity(projectile, (vx * c - vz * sn) * k, vy, (vx * sn + vz * c) * k)
end

function gadget:ProjectileCreated(projectile, owner, weapon)
    if spawning then return end
    local s = owner and squads[owner]
    if not s then
        if tankCannon[weapon] and owner then scatterTankShell(projectile, tankCannon[weapon]) end
        return
    end
    local w = s.t.number[weapon]
    if not w then return end
    if s.t.crew then   -- its gun is fired by Tools/recoil_awak.lua only
        GG.ReguSuppress[projectile] = true
        sp.DeleteProjectile(projectile)
        return
    end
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
    local magazine
    if s.t.magazine and s.t.magazine[w] then
        magazine = magazineShooter(owner, s, w, frame)
        if not magazine then
            GG.ReguSuppress[projectile] = true
            sp.DeleteProjectile(projectile)
            sp.SetUnitWeaponState(owner, w, {reloadState = frame + 3})
            log(1, "squad %d weapon %d fired with no launcher ready: round removed", owner, w)
            return
        end
        sp.SetUnitWeaponState(owner, w, {reloadState = frame + 3})   -- a round held back below: ask again soon
    end
    s.shot[w] = (s.shot[w] or 0) + 1
    local shot = s.shot[w]
    local k = (shot - 1) % #living + 1
    if magazine then for j, i in ipairs(living) do if i == magazine.slot then k = j end end end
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
    -- The trooper shoots the exact enemy (and enemy squad trooper slot) it faces in turnTroopers.
    local own = s.aim and s.aim[trooper]
    local targetSlot = nil
    if own and sp.ValidUnitID(own) and not sp.GetUnitIsDead(own) then
        target = own
        targetSlot = s.aimSlot and s.aimSlot[trooper]
        main = main or own
    end
    -- This trooper's slot (its hit box, or the wedge turned with the unit), needed before picking fallback enemy trooper.
    local ux, uy, uz = sp.GetUnitPosition(owner)
    local sx, _, sz = trooperCentre(owner, s, trooper)
    if not sx then
        local fx, _, fz = sp.GetUnitDirection(owner)
        local fl = math.sqrt(fx * fx + fz * fz)
        if fl < 1e-6 then fx, fz, fl = 0, 1, 1 end
        fx, fz = fx / fl, fz / fl
        local slot = slots(#s.hp, s.t.wide)[trooper]
        sx = ux + (fz * slot.x + fx * slot.z) * 8   -- matches Recoil kena_* world layout
        sz = uz + (-fx * slot.x + fz * slot.z) * 8
    end
    -- Where Recoil aimed (main target) and the exact point (living enemy trooper if squad) this trooper aims at.
    local ax, ay, az, bx, by, bz
    if main and target then
        ax, ay, az = aimPoint(main)
        local ts = squads[target]
        if ts then
            if targetSlot and ts.hp[targetSlot] and ts.hp[targetSlot] > 0 then
                bx, by, bz = targetPoint(target, targetSlot)
            else
                targetSlot, bx, by, bz = pickTargetPoint(target, sx, sz, nil, nil)
                if s.aimSlot then s.aimSlot[trooper] = targetSlot end
            end
        else
            bx, by, bz = aimPoint(target)
        end
    else
        ax, ay, az = px + vx * 20, py + vy * 20, pz + vz * 20   -- ground or no target: keep the aimed line
        bx, by, bz = ax, ay, az
    end
    -- Stationary weapons (e.g. Bazooka) must stop and brace in kuda-kuda before firing (never during CMD.MOVE).
    local curCmd = sp.GetUnitCurrentCommand and sp.GetUnitCurrentCommand(owner)
    if s.t.stationary[w] and (s.moving or curCmd == CMD.MOVE or frame - (s.stoppedAt or -100) < BRACE_FRAMES) then
        GG.ReguSuppress[projectile] = true
        sp.DeleteProjectile(projectile)
        s.held = s.held + 1
        log(2, "squad %d weapon %d shot %d: trooper %d HELD, stationary weapon moving/bracing", owner, w, shot, trooper - 1)
        return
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
    if main and walled(sx, sy, sz, bx, by, bz) then   -- the squad has a clear line, this trooper stands behind a house
        GG.ReguSuppress[projectile] = true
        sp.DeleteProjectile(projectile)
        s.held = s.held + 1
        log(2, "squad %d weapon %d shot %d: trooper %d HELD, a wall stands before its target %s", owner, w, shot, trooper - 1,
            tostring(target))
        return
    end
    local spread = 0
    if main then
        local dist = math.sqrt((bx - sx) ^ 2 + (by - sy) ^ 2 + (bz - sz) ^ 2)
        spread = SPREAD_NEAR + (SPREAD_FAR - SPREAD_NEAR) * math.min(1, dist / WeaponDefs[weapon].range)
        -- Per-weapon scatter (weapon customParams.regu_sebar, Tools/prepare_recoil_live.py SQUADS spread): the Anti-Swarm
        -- F1's two hand-held machine guns spray wide (user 2026-12-18: "aimnya agak menyebar nyebar").
        local wcp = WeaponDefs[weapon].customParams
        spread = spread * (tonumber(wcp and wcp.regu_sebar) or 1)
        if WeaponDefs[weapon].type == "MissileLauncher" and target then
            if not squads[target] then
                bx, by, bz = insideVolume(target, bx, by, bz, (2.5 * spread + .1) * 8)
            elseif targetSlot then
                local cx, cy, cz = boxCentre(target, squads[target], targetSlot)
                if cx then bx, by, bz = cx, cy, cz end
            end
        end
        local fx, fz = (bx - sx) / math.max(dist, 1e-6), (bz - sz) / math.max(dist, 1e-6)
        local fl = math.sqrt(fx * fx + fz * fz)
        local side, up = gauss() * spread * 8, gauss() * spread * 8
        if fl > 1e-6 then bx, bz = bx - fz / fl * side, bz + fx / fl * side end
        by = by + up
    end
    local wd0 = WeaponDefs[weapon]
    -- Lobbed grenades vs a squad come down on the ground and burst there, splashing the troopers around (user
    -- 2026-12-20: "kalau ke squad dia damage area, nyentuh permukaan, tapi kalau ke unit lain langsung kena").
    -- Against any other unit they aim at its body and hit it directly.
    if wd0 and wd0.customParams and wd0.customParams.regu_lontar == "1" and target and squads[target] then
        by = sp.GetGroundHeight(bx, bz)
    end
    local ox, oy, oz = normalise(ax - px, ay - py, az - pz)
    local nx, ny, nz = normalise(bx - sx, by - sy, bz - sz)
    if not ox or not nx then return end
    local gravity = sp.GetProjectileGravity(projectile) or 0
    local wd = WeaponDefs[weapon]
    -- A missile flies straight while its motor burns; the engine lets it fall only after that. Making up for a fall sent the
    -- rockets of both factions 2 m above the point they were aimed at, over the troopers' heads (2026-12-13 to 12-25).
    if wd and wd.type == "MissileLauncher" then gravity = 0 end
    local komp = wd and wd.customParams and wd.customParams.kompensasi_tick == "1"
    -- Lobbed squad rounds (customParams.regu_lontar, the Elite F1 grenade launchers, user 2026-12-20): the Cannon
    -- constructor writes its gravity after ProjectileCreated, so the round reads 0 here and the grenades flew straight
    -- past the target. Aim with the weapon's own gravity and give the new round that same gravity.
    local lob = wd and wd.customParams and wd.customParams.regu_lontar == "1"
    if lob then
        gravity = -((wd.myGravity or 0) > 0 and wd.myGravity or Game.gravity / 900)
        komp = false
    end
    local wx, wy, wz, svx, svy, svz = ballisticVel(sx, sy, sz, bx, by, bz, speed, gravity, komp)
    if not wx then return end
    -- Replace the round with one fired from the trooper's slot. Moving and turning a live round does not work:
    -- Recoil's unit collision keeps using the round's original line, so turned rounds flew through their targets
    -- (log 2026-12-12: 26 hits of 156). The replacement is a real Recoil projectile built on the new line.
    local ttl = sp.GetProjectileTimeToLive and sp.GetProjectileTimeToLive(projectile)
        or math.ceil(WeaponDefs[weapon].range / speed) + 2
    if lob then ttl = math.ceil(WeaponDefs[weapon].range / speed * 2) + 20 end
    local range2 = WeaponDefs[weapon].range * 2
    spawning = true
    GG.ReguShooter = trooper - 1
    GG.ReguTube = magazine and s.t.magazine[w].size - magazine.left + 1 or nil   -- which tube, for Unity's muzzle
    local new = sp.SpawnProjectile(weapon, {
        -- "end" lies on the round's own line: a missile steers toward its end point, so a point beside the line
        -- would bend it. Squad rounds are dumb: they fly the line they were fired on (user 2026-12-12).
        pos = {sx, sy, sz}, ["end"] = {sx + wx * range2, sy + wy * range2, sz + wz * range2},
        speed = {svx, svy, svz},
        owner = owner, team = sp.GetUnitTeam(owner), ttl = ttl, gravity = lob and gravity or nil,
    })
    GG.ReguShooter, GG.ReguTube = nil, nil
    spawning = false
    if not new then
        log(1, "squad %d weapon %d shot %d: SpawnProjectile failed, round %d left as fired", owner, w, shot, projectile)
        return
    end
    if magazine then
        magazineFired(owner, s, magazine, frame)
        log(2, "squad %d w%d trooper %d fired tube %d, %d left, next round from frame %d", owner, w, trooper - 1,
            s.t.magazine[w].size - magazine.left, magazine.left, magazine.ready)
    end
    if s.moving and not s.t.stationary[w] then s.lastMobileFire = frame end
    GG.ReguSuppress[projectile] = true   -- recoil_unity_faction2_fx.lua drops the old round's muzzle event
    sp.DeleteProjectile(projectile)
    -- No homing, even for rockets: a squad round never locks on (user 2026-12-12: "peluru ga auto aim").
    flying[new] = {squad = owner, trooper = trooper - 1, target = target, targetSlot = targetSlot, shot = shot, frame = frame, w = w,
        spread = spread, dist = main and math.sqrt((bx - sx) ^ 2 + (bz - sz) ^ 2) / 8 or 0, lob = lob}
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
-- A grenade's blast reaches units a few frames after the round is gone (Recoil delays explosion damage by distance),
-- so lobbed rounds stay in `flying` for LOB_SETTLE frames before a miss is counted.
local LOB_SETTLE = 15

local function roundEnded(projectile, f, x, y, z)
    if not f.hit then
        local t = tally[f.squad]
        if t then t.misses = t.misses + 1 end
        local miss = "?"
        if x and f.target and sp.ValidUnitID(f.target) then
            local tx, ty, tz = targetPoint(f.target, f.targetSlot)
            miss = string.format("%.1f m from target, ground %.1f m below", math.sqrt((x - tx)^2 + (y - ty)^2 + (z - tz)^2) / 8,
                (y - sp.GetGroundHeight(x, z)) / 8)
        end
        log(2, "squad %d shot %d (projectile %d) trooper %d MISSED, ended at (%.1f,%.1f,%.1f) m after %d frames, %s"
            .. " | dist %.1f m spread %.2f m", f.squad, f.shot, projectile, f.trooper, (x or 0) / 8, (y or 0) / 8,
            (z or 0) / 8, sp.GetGameFrame() - f.frame, miss, f.dist or 0, f.spread or 0)
    end
end

function gadget:ProjectileDestroyed(projectile)
    GG.ReguSuppress[projectile] = nil
    local f = flying[projectile]
    if not f or f.ended then return end
    local x, y, z = sp.GetProjectilePosition(projectile)
    if f.lob then
        f.ended, f.ex, f.ey, f.ez = sp.GetGameFrame(), x, y, z
        return
    end
    flying[projectile] = nil
    roundEnded(projectile, f, x, y, z)
end

function gadget:UnitDamaged(unit, def, team, damage, paralyzer, weapon, projectile)
    if squads[unit] then squads[unit].idle = nil end   -- a squad under fire is updated every frame again
    local f = projectile and flying[projectile]
    local wcp = weapon and WeaponDefs[weapon] and WeaponDefs[weapon].customParams
    if wcp and wcp.regu_lontar == "1" then
        log(2, "lobbed blast: %s takes %.1f (projectile %s, %s)", nameOf(unit), damage, tostring(projectile), f and "tracked" or "untracked")
    end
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
        if v > top then s.hp[i] = top; v = top; syncHp(unit, s, i) end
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
                syncHp(unit, s, i)
                sum, cap = sum + .01, cap + full(unit, s, i)
                switchBox(unit, s, i, true)
                for _, m in ipairs(s.mag or {}) do
                    if m.slot == i then m.left, m.ready, m.filling, m.up = s.t.magazine[m.w].size, 0, nil, nil end
                end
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
        local aims = {}
        for i = 1, #s.hp do
            if s.hp[i] > 0 and s.aim and s.aim[i] then
                aims[#aims + 1] = string.format("t%d->%d:%s", i - 1, s.aim[i], s.aimSlot and s.aimSlot[i] and ("t" .. (s.aimSlot[i] - 1)) or "unit")
            end
        end
        log(1, "squad %d rounds per trooper (last 5 s): %s | aims: %s", unit, table.concat(parts, " "), table.concat(aims, " "))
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
    if x then sp.SetUnitMidAndAimPos(unit, 0, 9, 0, x, y + boxMiddle(s, i), z, true) end
    s.aimAt = i - 1
end

-- Enemies a trooper of weapon w may pick: Recoil's own targets (main + its neighbours) or, when Recoil has none (AI
-- matches 2026-12-13: "target 0:nil" while enemies shot the squad), every visible ground enemy in range of the squad.
local NOBODY = {}
local function candidates(unit, s, w, living, frame)   -- living: how many troopers still carry weapon w
    if frame - (s.retarget[w] or -100) >= RETARGET then
        s.retarget[w] = frame
        local list = salvoTargets(unit, s, s.t.weapon[w], w, living)
        if #list == 0 then
            local ux, uy, uz = sp.GetUnitPosition(unit)
            local ally, team = sp.GetUnitAllyTeam(unit), sp.GetUnitTeam(unit)
            local range = WeaponDefs[s.t.weapon[w]].range
            local near = {}
            for _, other in ipairs(sp.GetUnitsInSphere(ux, uy, uz, range + 4 * 8)) do
                if not sp.AreTeamsAllied(team, sp.GetUnitTeam(other)) and not sp.GetUnitIsDead(other) then
                    local def = UnitDefs[sp.GetUnitDefID(other)]
                    local los = sp.GetUnitLosState(other, ally)
                    if def and not def.canFly and los and los.los then
                        local x, _, z = sp.GetUnitPosition(other)
                        near[#near + 1] = {unit = other, d = (x - ux) ^ 2 + (z - uz) ^ 2}
                    end
                end
            end
            table.sort(near, function(a, b) return a.d < b.d end)
            for _, e in ipairs(near) do
                if #list >= 8 then break end
                if clearLine(unit, s, w, e.unit) then list[#list + 1] = e.unit end
            end
        end
        s.targets[w] = list
    end
    local list = s.targets[w]
    if not list or not list[1] then return NOBODY end
    local valid = {}
    for _, t in ipairs(list) do if sp.ValidUnitID(t) and not sp.GetUnitIsDead(t) then valid[#valid + 1] = t end end
    return valid
end

-- Every frame: each living trooper keeps (or picks) its own target, turns toward it, and the yaws go to Unity. A
-- trooper keeps a target while it is alive, in range and (when moving) inside MOVE_ARC of the way the squad goes;
-- stationary weapons (Bazooka) face along the run while moving and only aim once stopped.
local function turnTroopers(unit, s, frame)
    local vx, _, vz = sp.GetUnitVelocity(unit)
    local moving = vx and math.sqrt(vx * vx + vz * vz) > MOVING or false
    local curCmd, _, _, orderTarget = sp.GetUnitCurrentCommand(unit)
    if s.moving and not moving then s.stoppedAt = frame end
    s.moving = moving
    -- Throttle to combat advance speed while firing on the move (walk_fire pace); sprint at full speed otherwise.
    if s.t.baseSpeed > COMBAT_ADVANCE_SPEED then
        local wantThrottle = moving and (frame - (s.lastMobileFire or -100) <= COMBAT_MOVE_HOLD)
        if wantThrottle ~= s.throttled then
            s.throttled = wantThrottle
            local lim = wantThrottle and COMBAT_ADVANCE_SPEED or s.t.baseSpeed
            pcall(sp.MoveCtrl.SetGroundMoveTypeData, unit, {maxSpeed = lim, maxWantedSpeed = lim})
        end
    end
    local moveYaw = moving and math.atan2(vx, vz)
    local dx, _, dz = sp.GetUnitDirection(unit)
    local rest = math.atan2(dx or 0, dz or 1)
    local ux, _, uz = sp.GetUnitPosition(unit)
    s.aim = s.aim or {}
    s.aimSlot = s.aimSlot or {}
    -- Respect an explicit player ATTACK order (focus fire on that unit, while still spreading across its troopers).
    local forcedTarget = nil
    if curCmd == CMD.ATTACK and orderTarget and orderTarget ~= s.engagedTarget and sp.ValidUnitID(orderTarget)
        and not sp.GetUnitIsDead(orderTarget) then
        forcedTarget = orderTarget
    end
    local byWeapon = s.byWeapon
    if not byWeapon then
        byWeapon = {}
        for w in ipairs(s.t.weapon) do byWeapon[w] = {range = WeaponDefs[s.t.weapon[w]].range, stationary = s.t.stationary[w]} end
        s.byWeapon = byWeapon
    end
    for w = 1, #byWeapon do
        local living = 0
        for i, hp in ipairs(s.hp) do if hp > 0 and s.t.kind[i] == w then living = living + 1 end end
        byWeapon[w].valid = living > 0 and candidates(unit, s, w, living, frame) or NOBODY
    end
    -- C++ (native): the trooper loop below, the same choices and yaws; it writes s.aim, s.aimSlot and s.yaw.
    if native then
        local text = sp.ExperimentalSquadTurn(unit, s, byWeapon, moving, curCmd == CMD.MOVE, moveYaw, rest, ux, uz,
            forcedTarget, sp.GetUnitAllyTeam(unit))
        if text and text ~= s.yawText then
            s.yawText = text
            sp.SetUnitRulesParam(unit, "regu_hadap", text, {inlos = true})
        end
        return
    end
    local claimCounts = {}   -- "targetUnit:slot" -> number of squadmates already aiming at this exact enemy trooper
    local parts = {}
    for i, hp in ipairs(s.hp) do
        local yaw = s.yaw[i] or rest
        if hp > 0 then
            local b = byWeapon[s.t.kind[i]]
            local sx, sy, sz = trooperCentre(unit, s, i)
            sx, sy, sz = sx or ux, (sy or select(5, sp.GetUnitPosition(unit, true))) + CHEST, sz or uz
            local function checkPoint(t, tx, tz, dist)
                if (moving or curCmd == CMD.MOVE) and b.stationary then return end
                if not tx then return end
                local bodyR = squads[t] and TROOPER_RADIUS or (sp.GetUnitRadius(t) or 0)
                if dist - bodyR > b.range + 4 * 8 then return end
                local bearing = math.atan2(tx - sx, tz - sz)
                if moving and math.abs(angleDiff(bearing, moveYaw)) > MOVE_ARC then return end
                return bearing
            end
            local curTarget = s.aim[i]
            local curSlot = s.aimSlot[i]
            local target, slot, bearing = nil, nil, nil
            -- 1. Explicit player focus-fire target takes priority if reachable.
            if forcedTarget then
                local pickSlot, tx, _, tz, d = pickTargetPoint(forcedTarget, sx, sz, claimCounts,
                    curTarget == forcedTarget and curSlot or nil, sy)
                local bb = checkPoint(forcedTarget, tx, tz, d)
                if bb then target, slot, bearing = forcedTarget, pickSlot, bb end
            end
            -- 2. Otherwise evaluate our locked target AND all visible candidates to pick the closest enemy trooper
            --    with soft anti-stack spread (Option B) + hysteresis to prevent frame-to-frame target jitter.
            if not bearing then
                local bestT, bestS, bestB, bestScore = nil, nil, nil, math.huge
                local keepT, keepS, keepB, keepScore = nil, nil, nil, nil
                local seen = {}
                local pool = {}
                local ally = sp.GetUnitAllyTeam(unit)
                if curTarget and sp.ValidUnitID(curTarget) and not sp.GetUnitIsDead(curTarget) then
                    local los = sp.GetUnitLosState(curTarget, ally)
                    if los and los.los then
                        pool[#pool + 1] = curTarget
                        seen[curTarget] = true
                    end
                end
                for _, t in ipairs(b.valid) do
                    if not seen[t] and sp.ValidUnitID(t) and not sp.GetUnitIsDead(t) then
                        pool[#pool + 1] = t
                        seen[t] = true
                    end
                end
                for _, t in ipairs(pool) do
                    local pickSlot, tx, _, tz, d = pickTargetPoint(t, sx, sz, claimCounts,
                        t == curTarget and curSlot or nil, sy)
                    local bb = checkPoint(t, tx, tz, d)
                    if bb then
                        local claims = (pickSlot and claimCounts[t .. ":" .. pickSlot]) or 0
                        local score = d + claims * SLOT_SPREAD_PENALTY
                        if t == curTarget and (not squads[t] or pickSlot == curSlot) then
                            keepT, keepS, keepB, keepScore = t, pickSlot, bb, score
                        end
                        if score < bestScore then
                            bestT, bestS, bestB, bestScore = t, pickSlot, bb, score
                        end
                    end
                end
                if keepT and keepScore <= bestScore + SLOT_SWITCH_MARGIN then
                    target, slot, bearing = keepT, keepS, keepB
                elseif bestT then
                    target, slot, bearing = bestT, bestS, bestB
                end
            end
            s.aim[i] = target
            s.aimSlot[i] = slot
            if target and slot then
                local key = target .. ":" .. slot
                claimCounts[key] = (claimCounts[key] or 0) + 1
            end
            -- Without a target a trooper faces its own walking direction, so on a turn the bodies turn one after
            -- another along the arc instead of all at once with the unit (user 2026-12-13).
            local mvx, mvz
            if native then
                local _
                _, _, _, _, _, _, mvx, mvz = sp.ExperimentalSquadMember(unit, i)
            else
                local m = s.members and s.members[i]
                if m then mvx, mvz = m.vx, m.vz end
            end
            local ownYaw = mvx and (mvx * mvx + mvz * mvz) > MOVING * MOVING and math.atan2(mvx, mvz)
            local want = (s.settled and s.dragYaw) or bearing or ownYaw or (s.still and s.still[i] and yaw) or s.finalYaw
                or moveYaw or rest
            local d = angleDiff(want, yaw)
            yaw = yaw + math.max(-TURN, math.min(TURN, d))
        else
            s.aim[i] = nil
            s.aimSlot[i] = nil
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

-- Recoil routes the centre. Each surviving member has its own world position and
-- follows a compacted formation, keeping its original piece and roster identity.
local GAP, MIN_GAP = 13, 10 -- column spacing and body clearance, in map units
local INERTIA = 12*8/(30*30)   -- change of walking velocity per frame, map units
local BOX_CELL = 32
-- Slope/water test per 4-elmo cell, shared by every squad. Experimental maps are notDeformable (no craters), so the
-- answers never change; cleared every 30 frames anyway in case a map ever allows craters (was per squad, 6 frames).
local terrainCache, terrainFrame = {}, -1

-- The building that has just brought squad s up on its lift, as that squad sees it (boxes: x, z, half width, half depth): the hole and
-- the way out in front of it are open, between two sides and a back. As one solid block it threw the Elite Squad together at its middle
-- on the frame it was handed over, 3 m in one go (film of 2026-12-29). To everybody else, and to this squad once it is clear of the
-- building, the whole block stands.
local LANE, BACK = 4.5*8, 3.9*8     -- half the way out, and from the middle to the back wall, both with room for a body
local function liftBoxes(s, id, x, z, bx, bz, w, d)
    if (x-bx)^2+(z-bz)^2 > (math.max(w,d)+48)^2 then
        s.lift = nil
        return {{bx,bz,w,d}}
    end
    local facing = sp.GetUnitBuildFacing(id) or 0
    local front = facing < 2 and 1 or -1
    if facing % 2 == 0 then
        return {{bx-(w+LANE)/2,bz,(w-LANE)/2,d},{bx+(w+LANE)/2,bz,(w-LANE)/2,d},{bx,bz-front*(d+BACK)/2,w,(d-BACK)/2}}
    end
    return {{bx,bz-(d+LANE)/2,w,(d-LANE)/2},{bx,bz+(d+LANE)/2,w,(d-LANE)/2},{bx-front*(w+BACK)/2,bz,(w-BACK)/2,d}}
end

local function obstacles(unit, x, z)
    local own = squads[unit]
    local frame = sp.GetGameFrame()
    if frame - terrainFrame >= 30 then terrainCache, terrainFrame = {}, frame end
    local boxes = {neighbours={}, terrain=terrainCache}
    for _, id in ipairs(sp.GetUnitsInCylinder(x, z, 160)) do
        local def = UnitDefs[sp.GetUnitDefID(id)]
        if id ~= unit and def and not sp.GetUnitIsDead(id) then
            if squads[id] and squads[id].t.crew then
                for _, b in ipairs(crews.bodies(squads[id])) do
                    boxes[#boxes+1] = {x=b[1],z=b[2],w=b[3],d=b[3],mobile=squads[id].moving}
                end
            elseif squads[id] then
                boxes.neighbours[#boxes.neighbours+1] = squads[id]
            elseif not def.canFly then
                local bx, _, bz = sp.GetUnitPosition(id)
                local sx, sz = def.xsize, def.zsize
                if (sp.GetUnitBuildFacing(id) or 0) % 2 == 1 then sx, sz = sz, sx end
                local mobile = def.speed > 0
                local w,d = sx*4+4,sz*4+4
                if mobile then
                    local vx,_,vz = sp.GetUnitVelocity(id)
                    bx,bz = bx+vx*3,bz+vz*3
                    w = math.min(w,(sp.GetUnitRadius(id) or w)+3)
                    d = math.min(d,w)
                end
                if id == own.lift then
                    for _, b in ipairs(liftBoxes(own,id,x,z,bx,bz,w,d)) do boxes[#boxes+1] = {x=b[1],z=b[2],w=b[3],d=b[4],mobile=false} end
                else
                    boxes[#boxes+1] = {x=bx,z=bz,w=w,d=d,mobile=mobile}
                end
            end
        end
    end
    for _, id in ipairs(sp.GetFeaturesInCylinder(x,z,120)) do
        if sp.GetFeatureBlocking(id) then
            local bx,_,bz = sp.GetFeaturePosition(id)
            local radius = math.min(32,sp.GetFeatureRadius(id) or 5)+4
            boxes[#boxes+1] = {x=bx,z=bz,w=radius,d=radius}
        end
    end
    -- Bucket the boxes by 32-elmo cell (every cell a box overlaps), so blocked() tests only the boxes of its own
    -- cell. Same answer as testing them all; blocked() runs ~50 times per squad per frame (4v4 profile 2026-12-21).
    local grid = {}
    for _, box in ipairs(boxes) do
        for cz = math.floor((box.z - box.d) / BOX_CELL), math.floor((box.z + box.d) / BOX_CELL) do
            for cx = math.floor((box.x - box.w) / BOX_CELL), math.floor((box.x + box.w) / BOX_CELL) do
                local key = cx + cz * 4096
                local list = grid[key]
                if not list then list = {} grid[key] = list end
                list[#list+1] = box
            end
        end
    end
    boxes.grid = grid
    return boxes
end

-- Slopes and water only shape where SLOTS go. A member's own steps are stopped by buildings, features and the map
-- edge only: whatever the Recoil unit itself walks through (a trench, user 2026-12-13 "melewati palung beberapa
-- prajurit ditinggal ... tidak bergerak") its troopers can walk through too. advanceMember clears this flag.
local terrainBlocks = true
-- blocked() and clearPath() are the squad gadget's hottest code (~3000 blocked calls per frame in a 4v4): math
-- functions and the map edges are locals, not table lookups per call.
local floor, ceil, abs, max = math.floor, math.ceil, math.abs, math.max
local EDGE_X, EDGE_Z = Game.mapSizeX - 4, Game.mapSizeZ - 4
local function blocked(boxes, x, z)
    if x < 4 or z < 4 or x > EDGE_X or z > EDGE_Z then return true end
    local grid = boxes.grid
    if grid then
        local cell = grid[floor(x / BOX_CELL) + floor(z / BOX_CELL) * 4096]
        if cell then
            for k = 1, #cell do
                local box = cell[k]
                if abs(x - box.x) < box.w and abs(z - box.z) < box.d then return true end
            end
        end
    else
        for _, box in ipairs(boxes) do
            if abs(x - box.x) < box.w and abs(z - box.z) < box.d then return true end
        end
    end
    if not terrainBlocks then return false end
    -- Match regu_* movement limits (shared cache, see terrainCache).
    local key = floor(x/4) + floor(z/4)*65536
    local terrain = boxes.terrain
    local result = terrain[key]
    if result == nil then
        local _, ny = sp.GetGroundNormal(x,z)
        result = ny < .88295 or sp.GetGroundHeight(x,z) < 0
        terrain[key] = result
    end
    return result
end

local function clearPath(boxes, x, z, dx, dz)
    local steps = ceil(max(abs(dx), abs(dz)) / 4)
    for k = 1, steps do
        if blocked(boxes, x + dx * k / steps, z + dz * k / steps) then return false end
    end
    return true
end

-- The last clear point on the way from (x, z) to (tx, tz), in steps of half a metre.
local function softened(boxes, x, z, tx, tz)
    local dx, dz = tx-x, tz-z
    local steps = ceil(max(abs(dx), abs(dz)) / 4)
    local bx, bz = x, z
    for k = 1, steps do
        local cx, cz = x + dx * k / steps, z + dz * k / steps
        if blocked(boxes, cx, cz) then break end
        bx, bz = cx, cz
    end
    return bx, bz
end

-- A bounded local A* serves two purposes: find a reachable slot from the leader's
-- path, and steer a displaced member to that slot. Return the closest node visited
-- when the ideal destination is inside an obstacle or beyond the search budget.
local directions = {{1,0},{0,1},{-1,0},{0,-1},{1,1},{1,-1},{-1,1},{-1,-1}}
local function search(boxes, x, z, tx, tz, limit)
    local start = {x=x, z=z, key=0, cost=0, score=0}
    local open, costs = {start}, {[0]=0}
    local best, nearest = start, (tx-x)^2+(tz-z)^2
    local validGoal = not blocked(boxes,tx,tz)
    for step = 1, limit do
        if #open == 0 then break end
        local first = 1
        for k = 2,#open do
            if open[k].score < open[first].score then first = k end
        end
        local node = open[first]
        open[first] = open[#open]
        open[#open] = nil
        if node.cost == costs[node.key] then
            if validGoal and clearPath(boxes,node.x,node.z,tx-node.x,tz-node.z) then
                return tx,tz,node.first or node
            end
            for k,dir in ipairs(directions) do
                local key = node.key + dir[1] + dir[2]*512
                local cost = node.cost + (k <= 4 and 6 or 6*math.sqrt(2))
                local dx,dz = dir[1]*6,dir[2]*6
                if (not costs[key] or cost < costs[key]) and clearPath(boxes,node.x,node.z,dx,dz) then
                    local nx,nz = node.x+dx,node.z+dz
                    local d = (tx-nx)^2+(tz-nz)^2
                    local point = {x=nx,z=nz,key=key,cost=cost,score=cost+math.sqrt(d)}
                    if node ~= start then point.first = node.first or node end
                    costs[key],open[#open+1] = cost,point
                    if d < nearest then best,nearest = point,d end
                end
            end
        end
    end
    return best.x,best.z,best.first or best
end

local function waypoint(boxes, member, tx, tz, frame)
    local x,z = member.x,member.z
    -- Standing inside a building's box (just out of the factory door): walk straight out, nothing to plan around.
    if blocked(boxes,x,z) then
        member.next = nil
        return tx,tz
    end
    if clearPath(boxes,x,z,tx-x,tz-z) then
        member.next = nil
        return tx,tz
    end
    local point = member.next
    if point and frame < member.replan and (member.lastX-tx)^2+(member.lastZ-tz)^2 < 16
        and clearPath(boxes,x,z,point.x-x,point.z-z)
        and (point.wait or (point.x-x)^2+(point.z-z)^2 > 4) then
        return point.x,point.z
    end
    local _,_,nextPoint = search(boxes,x,z,tx,tz,160)
    nextPoint.wait = nextPoint.x == x and nextPoint.z == z
    member.next,member.replan = nextPoint,frame+18
    member.lastX,member.lastZ = tx,tz
    return nextPoint.x,nextPoint.z
end

-- Goals keep a body's width apart. A member whose softened spot is taken waits beside or BEHIND it (queues at a
-- gap) rather than jumping ahead, and never across a wall from it.
local function reserveGoal(s, rank, hx, hz, tx, tz)
    -- Reservations belong to the destination formation only (Jurney). On the move a taken spot used to push the later
    -- member's goal a ring BEHIND and back again, so it stopped and turned round every few steps (user 2026-12-13:
    -- "setiap beberapa langkah regu berhenti sejenak"). Walking troopers keep apart by local separation instead.
    if not s.settled and not blocked(s.boxes, tx, tz) then return tx, tz end
    local function available(gx, gz)
        if blocked(s.boxes, gx, gz) then return false end
        for j = 1, rank-1 do
            local other = s.members[s.order[j]]
            if other and other.tx and (other.tx-gx)^2 + (other.tz-gz)^2 < (MIN_GAP+1)^2 then return false end
        end
        for _, neighbour in ipairs(s.boxes.neighbours) do
            for j, other in pairs(neighbour.members) do
                if neighbour.hp[j] > 0 and other.tx and (other.hold or (not s.settled and neighbour.unit < s.unit))
                    and (other.tx-gx)^2+(other.tz-gz)^2 < (MIN_GAP+1)^2 then return false end
            end
        end
        return true
    end
    if available(tx, tz) then return tx, tz end
    local best, bestX, bestZ = math.huge, tx, tz
    for ring = 1, 3 do
        for k = 0, 7 + ring*4 do
            local a = k / (8 + ring*4) * 2 * math.pi
            local ox, oz = math.sin(a) * ring * (MIN_GAP+2), math.cos(a) * ring * (MIN_GAP+2)
            local gx, gz = tx + ox, tz + oz
            local ahead = ox*hx + oz*hz
            local cost = ox*ox + oz*oz + math.max(0, ahead) * 12
            if cost < best and available(gx, gz) and clearPath(s.boxes, tx, tz, ox, oz) then
                best, bestX, bestZ = cost, gx, gz
            end
        end
        if best < math.huge then break end
    end
    return bestX, bestZ
end

-- Stuck watchdog (user 2026-12-13: troopers left behind for good). Nearest trail point to (mx, mz) and a point a
-- few steps further along the trail toward the centre: the trail is ground the Recoil unit actually walked.
local function nearestOn(trail, mx, mz)
    local best, bestD = 1, math.huge
    for k, q in ipairs(trail) do
        local d = (q.x-mx)^2 + (q.z-mz)^2
        if d < bestD then best, bestD = k, d end
    end
    return best, bestD
end

local function trailTarget(s, mx, mz)
    local trail = s.trail
    if not trail or #trail == 0 then return end
    local best, bestD = nearestOn(trail, mx, mz)
    if s.old and bestD > 24^2 then   -- lost before the squad set off another way (formation.trail)
        local k, d = nearestOn(s.old, mx, mz)
        if d < bestD and not (k == 1 and d < 16^2) then trail, best, bestD = s.old, k, d end
    end
    if bestD > 16^2 then return trail[best].x, trail[best].z end   -- off the trail: get onto it first
    local q = trail[math.max(1, best-3)]
    return q.x, q.z
end

local function advanceMember(s, i, m, fx, fz, frame)
    local boxes = s.boxes
    local ox, oz = m.x, m.z
    local gx, gz
    if m.rejoin then
        local rx, rz = trailTarget(s, m.x, m.z)
        if rx then gx, gz = waypoint(boxes, m, rx, rz, frame) end
    end
    if not gx then gx, gz = waypoint(boxes, m, m.tx, m.tz, frame) end
    local dx, dz = gx-m.x, gz-m.z
    for j = 1, #s.hp do
        local other = s.members[j]
        if other and j ~= i and s.hp[j] > 0 then
            local ax, az = m.x-other.x, m.z-other.z
            local distance = math.sqrt(ax*ax + az*az)
            if distance < GAP then
                local push = (GAP-distance) * .35 / math.max(1, distance)
                dx, dz = dx+ax*push, dz+az*push
                if distance < MIN_GAP then
                    local turn = (i < j and 1 or -1) * (MIN_GAP-distance)
                    dx, dz = dx + fz*turn, dz - fx*turn
                end
            end
        end
    end
    for _, neighbour in ipairs(boxes.neighbours) do
        for j = 1, #neighbour.hp do
            local other = neighbour.members[j]
            if other and neighbour.hp[j] > 0 then
                local ax,az = m.x-other.x,m.z-other.z
                local distance = math.sqrt(ax*ax+az*az)
                if distance < GAP then
                    if distance < .01 then ax, az = s.unit < neighbour.unit and -.01 or .01, 0 end
                    local strength = (GAP-distance)/math.max(.01,distance)
                    dx,dz = dx+ax*strength,dz+az*strength
                end
            end
        end
    end
    -- Adjust speed from longitudinal error, independently of lateral slot corrections.
    local distance = math.sqrt(dx*dx+dz*dz)
    local behind = (m.tx-m.x)*s.hx + (m.tz-m.z)*s.hz
    local cruise = s.t.baseSpeed/30
    local pace = m.pace or s.speed   -- the walking speed of its own spot (recoil_formation.lua)
    -- CoH speed modifier (Jurney): a member ahead of its spot along the squad's motion slows to .8x, one 2 m behind
    -- speeds up to 1.2x, without sprint-stop surges. Further behind (a detour round a building) it closes the gap at
    -- up to 1.4x. (Over 5 m until 2026-12-22, when the slots still jumped; the spots move smoothly.)
    local wanted
    if m.rejoin then
        wanted = math.max(s.speed, cruise) * 1.7   -- catching up after being stuck: a sprint
    elseif s.speed > MOVING or pace > MOVING then
        local catchUp = math.max(-1, math.min(1, behind/16))
        local far = math.max(0, math.min(1, (behind-16)/40))
        wanted = pace * (1 + .2*catchUp + .2*far)
        if distance > 18 and behind < 8 then wanted = math.max(wanted, pace) end   -- sideways: keep pace
    else
        -- Squad stopped: walk to the slot, slowing over the last metre.
        wanted = math.max(cruise*.45, cruise*math.min(1, distance/32))
    end
    wanted = math.min(distance, wanted, cruise*1.4)
    local accel = 8*8/(30*30)
    local speed = m.speed or 0
    m.speed = speed + math.max(-accel,math.min(accel,wanted-speed))
    local step = math.min(1,m.speed/math.max(.001,distance))
    local mx, mz = dx*step, dz*step
    -- A running body cannot change course at once (12 m/s^2, a sprint 24): without this a trooper dodging a comrade or
    -- an edge zigzagged from frame to frame.
    if m.sx and (m.rejoin or s.speed > MOVING or pace > MOVING) then
        local ax, az = mx-m.sx, mz-m.sz
        local change = math.sqrt(ax*ax+az*az)
        local most = m.rejoin and 2*INERTIA or INERTIA
        if change > most then mx, mz = m.sx+ax*most/change, m.sz+az*most/change end
    end
    local nx, nz = m.x+mx, m.z+mz
    -- Slide along neighbours instead of crossing through them during a turn.
    for pass = 1, 2 do
        local adjusted = false
        for k = 0, #boxes.neighbours do
            local group = k == 0 and s or boxes.neighbours[k]
            for j = 1, #group.hp do
                local other = group.members[j]
                if other and other ~= m and group.hp[j] > 0 then
                    local ax, az = nx-other.x, nz-other.z
                    local d2 = ax*ax + az*az
                    if d2 > .000001 and d2 < MIN_GAP^2 then
                        -- Head-on with a squadmate (user 2026-12-13: a trooper stood still for 8 s, its every step
                        -- projected straight back onto the gap circle): drop only the part of the step INTO the other
                        -- body and walk round it on the side its goal lies, instead of standing nose to nose.
                        local cx, cz = m.x-other.x, m.z-other.z
                        local c = math.sqrt(cx*cx + cz*cz)
                        if c > MIN_GAP*.9 then
                            local rx, rz = cx/c, cz/c
                            local sx, sz = nx-m.x, nz-m.z
                            local want = math.sqrt(sx*sx + sz*sz)
                            local dot = sx*rx + sz*rz
                            if dot < 0 then sx, sz = sx-dot*rx, sz-dot*rz end
                            if sx*sx + sz*sz < (want*.5)^2 then
                                local away = -((other.sx or 0)*rx + (other.sz or 0)*rz)
                                if away > want*.4 then
                                    -- Behind a comrade that walks on the same way: fall in at its pace. (Stepping round
                                    -- it at a run looked like a kick to the side.)
                                    sx, sz = sx - rx*away, sz - rz*away
                                else
                                    local side = (gx-m.x)*rz - (gz-m.z)*rx
                                    side = math.abs(side) > 1 and (side > 0 and 1 or -1) or (i < j and 1 or -1)
                                    sx, sz = sx + side*rz*want*.8, sz - side*rx*want*.8
                                end
                            end
                            nx, nz = m.x+sx, m.z+sz
                            ax, az = nx-other.x, nz-other.z
                            d2 = ax*ax + az*az
                        end
                    end
                    if d2 > .000001 and d2 < MIN_GAP^2 then
                        local scale = MIN_GAP/math.sqrt(d2)
                        nx, nz = other.x + ax*scale, other.z + az*scale
                        adjusted = true
                    end
                end
            end
        end
        if not adjusted then break end
    end
    if not blocked(boxes, nx, nz) or blocked(boxes, m.x, m.z) then
        m.x, m.z = nx, nz
    elseif not blocked(boxes, nx, m.z) then
        m.x = nx
    elseif not blocked(boxes, m.x, nz) then
        m.z = nz
    end
    -- Own walking velocity (map units per frame, smoothed): each body faces where IT walks (turnTroopers). A shove out of
    -- a comrade is not a step it ran: kept as one, a squad leaving the factory flew apart.
    m.sx, m.sz = m.x - ox, m.z - oz
    local ran = math.sqrt(m.sx*m.sx + m.sz*m.sz)
    if ran > m.speed then m.sx, m.sz = m.sx*m.speed/ran, m.sz*m.speed/ran end
    m.vx = (m.vx or 0) * .8 + m.sx * .2
    m.vz = (m.vz or 0) * .8 + m.sz * .2
end

-- Company of Heroes squad formations (Chris Jurney, "Company of Heroes Squad Formations Explained"): followers take
-- their offsets from points ON the leader's path, turned to the path heading there, not from the leader turned as one
-- rigid body. Members behind the centre use the trail the centre actually walked, so a turn runs back through the
-- squad like a wave (each man turns where the man ahead turned) instead of swinging the whole wedge like a vehicle
-- (user 2026-12-13: "saat belok udah kaya kendaraan kakunya"). Trail points are newest first, in map units.
local TRAIL_STEP, TRAIL_LENGTH, HEADING_SPAN = 4, 240, 10
local function recordTrail(s, x, z)
    local trail = s.trail
    local last = trail and trail[1]
    if not last or (x-last.x)^2 + (z-last.z)^2 > 160^2 then   -- new, or teleported
        s.trail = {{x = x, z = z}}
        return
    end
    if (x-last.x)^2 + (z-last.z)^2 < TRAIL_STEP^2 then return end
    table.insert(trail, 1, {x = x, z = z})
    local total = 0
    for k = 2, #trail do
        total = total + math.sqrt((trail[k].x-trail[k-1].x)^2 + (trail[k].z-trail[k-1].z)^2)
        if total > TRAIL_LENGTH then
            for r = #trail, k+1, -1 do trail[r] = nil end
            break
        end
    end
end

-- For recoil_formation.lua: a squad that sets off another way gets a straight trail behind it (12 m), or its troopers
-- would take places on the way it came. The way it really walked stays in s.old for a trooper that is lost.
local LAID = 96
function formation.trail(s, x, z, hx, hz, first)
    if native then sp.ExperimentalSquadLay(s.unit, x, z, hx, hz, first) return end
    if first then s.old = s.trail end
    s.trail = {{x = x, z = z}, {x = x - hx*LAID, z = z - hz*LAID}}
end

-- The point `back` map units behind the centre along the trail; past its end, straight on along the last heading.
local function trailPoint(s, x, z, fx, fz, back)
    local px, pz, hx, hz = x, z, fx, fz
    for _, q in ipairs(s.trail or {}) do
        local dx, dz = px-q.x, pz-q.z
        local len = math.sqrt(dx*dx + dz*dz)
        if len > .01 then
            if len >= back then
                local t = back/len
                return px - dx*t, pz - dz*t
            end
            back = back - len
            hx, hz = dx/len, dz/len
            px, pz = q.x, q.z
        end
    end
    return px - hx*back, pz - hz*back
end

-- Heading of the trail at `back`, measured over a short span so small steps do not jitter it.
local function trailHeading(s, x, z, fx, fz, back)
    local ax, az = trailPoint(s, x, z, fx, fz, math.max(0, back - HEADING_SPAN))
    local bx, bz = trailPoint(s, x, z, fx, fz, back + HEADING_SPAN)
    local dx, dz = ax-bx, az-bz
    local len = math.sqrt(dx*dx + dz*dz)
    if len < 2 then return fx, fz end
    return dx/len, dz/len
end

-- C++ version (native): the same obstacle list as obstacles(), handed to ExperimentalSquadBoxes (which builds the
-- grid and the shared terrain cache), and the trooper loop of moveMembers in ExperimentalSquadStep.
local function obstaclesNative(unit, x, z, frame)
    local flat, neighbours, own = {}, {}, squads[unit]
    for _, id in ipairs(sp.GetUnitsInCylinder(x, z, 160)) do
        local def = UnitDefs[sp.GetUnitDefID(id)]
        if id ~= unit and def and not sp.GetUnitIsDead(id) then
            if squads[id] and squads[id].t.crew then
                for _, b in ipairs(crews.bodies(squads[id])) do
                    local n = #flat
                    flat[n+1], flat[n+2], flat[n+3], flat[n+4], flat[n+5] = b[1], b[2], b[3], b[3], squads[id].moving and 1 or 0
                end
            elseif squads[id] then
                neighbours[#neighbours+1] = id
            elseif not def.canFly then
                local bx, _, bz = sp.GetUnitPosition(id)
                local sx, sz = def.xsize, def.zsize
                if (sp.GetUnitBuildFacing(id) or 0) % 2 == 1 then sx, sz = sz, sx end
                local mobile = def.speed > 0
                local w,d = sx*4+4,sz*4+4
                if mobile then
                    local vx,_,vz = sp.GetUnitVelocity(id)
                    bx,bz = bx+vx*3,bz+vz*3
                    w = math.min(w,(sp.GetUnitRadius(id) or w)+3)
                    d = math.min(d,w)
                end
                if id == own.lift then
                    for _, b in ipairs(liftBoxes(own,id,x,z,bx,bz,w,d)) do
                        local n = #flat
                        flat[n+1], flat[n+2], flat[n+3], flat[n+4], flat[n+5] = b[1], b[2], b[3], b[4], 0
                    end
                else
                    local n = #flat
                    flat[n+1], flat[n+2], flat[n+3], flat[n+4], flat[n+5] = bx, bz, w, d, mobile and 1 or 0
                end
            end
        end
    end
    for _, id in ipairs(sp.GetFeaturesInCylinder(x,z,120)) do
        if sp.GetFeatureBlocking(id) then
            local bx,_,bz = sp.GetFeaturePosition(id)
            local radius = math.min(32,sp.GetFeatureRadius(id) or 5)+4
            local n = #flat
            flat[n+1], flat[n+2], flat[n+3], flat[n+4], flat[n+5] = bx, bz, radius, radius, 0
        end
    end
    sp.ExperimentalSquadBoxes(unit, frame, flat, neighbours)
    return true
end

local blockUnit
local function blockedNative(_, x, z)
    return sp.ExperimentalSquadBlocked(blockUnit, x, z)
end

-- On the frame a lift hands a squad over it may have no orders yet: it goes on standing where it was made until it has.
local function onLift(unit, s, frame)
    if not s.lift or s.order then return false end
    s.up = s.up or frame
    return frame - s.up < 15 and not sp.GetUnitCurrentCommand(unit)
end

local function moveMembersNative(unit, s, frame)
    if not s.kena[1] or s.alive == 0 or sp.GetUnitIsBeingBuilt(unit) or onLift(unit, s, frame) then return end
    local env = sp.UnitScript.GetScriptEnv(unit)
    if not env or not env.SetKenaOffset then return end
    local x, _, z = sp.GetUnitPosition(unit)
    if not x then return end
    if not s.boxes or frame % 6 == 0 then s.boxes = obstaclesNative(unit, x, z, frame) end
    local fx, _, fz = sp.GetUnitDirection(unit)
    local length = math.max(.001, math.sqrt(fx*fx + fz*fz))
    fx, fz = fx/length, fz/length
    if not s.origins[1] then
        local flat = {}
        for i, piece in ipairs(s.kena) do
            local px, _, pz = sp.GetUnitPiecePosDir(unit, piece)
            s.origins[i] = {x = fz*(px-x) - fx*(pz-z), z = fx*(px-x) + fz*(pz-z)}
            flat[#flat+1], flat[#flat+2] = s.origins[i].x, s.origins[i].z
        end
        sp.ExperimentalSquadOrigins(unit, flat)
    end
    sp.ExperimentalSquadTrail(unit, x, z)
    blockUnit = unit
    local shape = formation.update(unit,s,slots,frame,x,z,fx,fz,blockedNative)
    -- Pause log (user 2026-12-13: "setiap beberapa langkah regu berhenti sejenak"): the Recoil unit itself slowing
    -- to a near stop while it still has a travel order, with what might have caused it.
    if LOG > 0 then
        local cmd, _, _, gx, _, gz = sp.GetUnitCurrentCommand(unit)
        local travel = (cmd == CMD.MOVE or cmd == CMD.FIGHT or cmd == CMD.PATROL) and gx
        local slow = s.speed < .25 * s.t.baseSpeed / 30
        if travel and slow and not s.paused and s.wasFast then
            s.paused, s.pauseFrame = true, frame
            local md = sp.GetUnitMoveTypeData(unit) or {}
            log(1, "squad %d PAUSE cmd %s %.1f m from goal, speed %.2f, maxSpeed %s wanted %s, throttled %s, " ..
                "leaps %d, near units %d", unit, tostring(cmd), math.sqrt((gx-x)^2 + (gz-z)^2)/8, s.speed*30/8,
                tostring(md.maxSpeed and md.maxSpeed*30/8), tostring(md.maxWantedSpeed and md.maxWantedSpeed*30/8),
                tostring(s.throttled), (function() local n = 0 for _ in pairs(s.leaps or {}) do n = n + 1 end return n end)(),
                #sp.GetUnitsInCylinder(x, z, 40))
        elseif s.paused and not slow then
            log(1, "squad %d RESUME after %.2f s", unit, (frame - s.pauseFrame)/30)
            s.paused = nil
        end
        if not travel then s.paused = nil end
        s.wasFast = s.speed > .6 * s.t.baseSpeed / 30
    end
    local offsets, text, logs = sp.ExperimentalSquadStep(unit, s, shape, frame, x, z, fx, fz, LOG, true)
    if logs then
        for _, line in ipairs(logs) do log(1, "%s", line) end
    end
    if offsets then
        for k = 1, #offsets, 3 do
            sp.UnitScript.CallAsUnit(unit, env.SetKenaOffset, offsets[k], offsets[k+1], offsets[k+2])
        end
    end
    if text then
        s.posText = text
        sp.SetUnitRulesParam(unit, "regu_pos", text, {inlos = true})
    end
end

local function moveMembers(unit, s, frame)
    if not s.kena[1] or s.alive == 0 or sp.GetUnitIsBeingBuilt(unit) or onLift(unit, s, frame) then return end
    local env = sp.UnitScript.GetScriptEnv(unit)
    if not env or not env.SetKenaOffset then return end
    local x, _, z = sp.GetUnitPosition(unit)
    if not x then return end
    if not s.boxes or frame % 6 == 0 then s.boxes = obstacles(unit, x, z) end
    local boxes = s.boxes
    local fx, _, fz = sp.GetUnitDirection(unit)
    local length = math.max(.001, math.sqrt(fx*fx + fz*fz))
    fx, fz = fx/length, fz/length
    -- Imported meshes may have an off-centre root. Measure each unshifted piece once.
    if not s.origins[1] then
        for i, piece in ipairs(s.kena) do
            local px, _, pz = sp.GetUnitPiecePosDir(unit, piece)
            s.origins[i] = {x = fz*(px-x) - fx*(pz-z), z = fx*(px-x) + fz*(pz-z)}
        end
    end
    recordTrail(s, x, z)
    local shape = formation.update(unit,s,slots,frame,x,z,fx,fz,blocked)
    -- Pause log (user 2026-12-13: "setiap beberapa langkah regu berhenti sejenak"): the Recoil unit itself slowing
    -- to a near stop while it still has a travel order, with what might have caused it.
    if LOG > 0 then
        local cmd, _, _, gx, _, gz = sp.GetUnitCurrentCommand(unit)
        local travel = (cmd == CMD.MOVE or cmd == CMD.FIGHT or cmd == CMD.PATROL) and gx
        local slow = s.speed < .25 * s.t.baseSpeed / 30
        if travel and slow and not s.paused and s.wasFast then
            s.paused, s.pauseFrame = true, frame
            local md = sp.GetUnitMoveTypeData(unit) or {}
            log(1, "squad %d PAUSE cmd %s %.1f m from goal, speed %.2f, maxSpeed %s wanted %s, throttled %s, " ..
                "leaps %d, near units %d", unit, tostring(cmd), math.sqrt((gx-x)^2 + (gz-z)^2)/8, s.speed*30/8,
                tostring(md.maxSpeed and md.maxSpeed*30/8), tostring(md.maxWantedSpeed and md.maxWantedSpeed*30/8),
                tostring(s.throttled), (function() local n = 0 for _ in pairs(s.leaps or {}) do n = n + 1 end return n end)(),
                #sp.GetUnitsInCylinder(x, z, 40))
        elseif s.paused and not slow then
            log(1, "squad %d RESUME after %.2f s", unit, (frame - s.pauseFrame)/30)
            s.paused = nil
        end
        if not travel then s.paused = nil end
        s.wasFast = s.speed > .6 * s.t.baseSpeed / 30
    end
    for i, hp in ipairs(s.hp) do
        if hp <= 0 then s.members[i] = nil end
    end
    for rank, i in ipairs(s.order) do
      -- s.order keeps a fallen member's rank (its spot stays empty) until the squad walks; skip it.
      if s.hp[i] > 0 then
        -- The trooper's own wandering spot (recoil_formation.lua): it is what keeps the squad from walking in rows.
        local side, forward = formation.offset(shape[rank])
        local m = s.members[i]
        local fresh = not m
        if fresh then
            m = {}
            s.members[i] = m
        end
        m.pace = shape[rank].v
        local px,pz,hx,hz = x,z,s.hx,s.hz
        if not s.finalYaw then
            local back = math.max(0,-forward)
            px,pz = trailPoint(s,x,z,fx,fz,back)
            hx,hz = trailHeading(s,x,z,fx,fz,back)
            -- The front anticipates bends. Rear members round the corner on the actual trail.
            -- (s.hx, s.hz is the smoothed heading toward the forecast, recoil_formation.lua: a path refresh no
            -- longer swings the front of the squad in one frame.)
            if forward >= 0 then px,pz = x+s.hx*forward,z+s.hz*forward end
            -- From 1.5 m behind the centre to 1.5 m ahead one heading passes into the other: a wandering spot crosses
            -- the middle often.
            if forward > -12 then
                local w = math.min(1,(forward+12)/24)
                hx,hz = hx+(s.hx-hx)*w,hz+(s.hz-hz)*w
                local len = math.max(.001,math.sqrt(hx*hx+hz*hz))
                hx,hz = hx/len,hz/len
            end
        else
            px,pz = x+hx*forward,z+hz*forward
        end
        -- Validate from the centre as well, even if a forward slot landed beyond a wall.
        -- Pull a slot base that a wall corner hides from the centre back along the line to its last clear point. Snapping
        -- it to the centre made the point man's goal jump 3 m back and forth at corners (user 2026-12-13 "berhenti
        -- sejenak").
        if not clearPath(boxes,x,z,px-x,pz-z) then
            local bx,bz = x,z
            for k = 1, 8 do
                local cx,cz = x+(px-x)*k/8, z+(pz-z)*k/8
                if blocked(boxes,cx,cz) then break end
                bx,bz = cx,cz
            end
            px,pz = bx,bz
        end
        local gx,gz = px+hz*side,pz-hx*side
        local tx,tz = formation.adjust(s,rank,frame,gx,gz,clearPath)
        if m.hold and s.settled and (m.anchorX-x)^2+(m.anchorZ-z)^2 < 4
            and not blocked(boxes,m.tx,m.tz) then
            tx,tz = m.tx,m.tz
        else
            local goal = m.goal
            if goal and frame < goal.expiry and math.abs(goal.speed-s.speed) < .1 and (goal.x-tx)^2+(goal.z-tz)^2 < 4
                and not blocked(boxes,goal.tx,goal.tz) then
                tx,tz = goal.tx,goal.tz
            elseif not clearPath(boxes,px,pz,tx-px,tz-pz) then
                if blocked(boxes,tx,tz) then
                    -- A spot inside a wall or a rock: draw it in toward the squad's way until it is clear (Jurney). The
                    -- nearest free point used to be the face of the wall, and the trooper ran into it before the gap.
                    m.goal = nil
                    tx,tz = softened(boxes,px,pz,tx,tz)
                else
                    local ax,az = search(boxes,px,pz,tx,tz,80)
                    m.goal = {x=tx,z=tz,tx=ax,tz=az,expiry=frame+15+i%8,speed=s.speed}
                    tx,tz = ax,az
                end
            else
                m.goal = nil
            end
            tx,tz = reserveGoal(s,rank,hx,hz,tx,tz)
            m.hold = s.settled
            m.anchorX,m.anchorZ = x,z
        end
        m.tx,m.tz = tx,tz
        if fresh then m.x,m.z = tx,tz end
        -- Stuck watchdog: more than 4 m from its slot, 6 m from the centre and not 1 m closer in 2 s, or 15 m from the
        -- centre: follow the
        -- centre's trail at a sprint until back within 3 m of the slot. 40 m away (trail too short): rejoin at once.
        local dGoal = math.sqrt((tx-m.x)^2 + (tz-m.z)^2)
        local dCentre = math.sqrt((x-m.x)^2 + (z-m.z)^2)
        if dGoal > 32 then
            if not m.bestD or dGoal < m.bestD - 8 then m.bestD, m.bestFrame = dGoal, frame end
            -- Only a trooper that is also away from the squad (6 m) is lost; one near the centre but short of its slot
            -- (the point man held up at a corner) just catches up normally.
            if not m.rejoin and ((frame - m.bestFrame > 60 and dCentre > 48) or dCentre > 120) then
                m.rejoin = true
                log(1, "squad %d trooper %d stuck %.1f m from its slot (%.1f m from the centre): following the trail",
                    unit, i-1, dGoal/8, dCentre/8)
            end
        else
            m.bestD = nil
        end
        -- Back with the squad: near its spot, or at the centre (it used to stand there for good when its spot was more
        -- than 3 m from the centre).
        if m.rejoin and (dGoal < 24 or dCentre < 24) then m.rejoin, m.bestD = nil, nil end
        if dCentre > 320 then
            log(1, "squad %d trooper %d %.0f m from the centre: rejoins at its slot", unit, i-1, dCentre/8)
            m.x, m.z, m.next, m.rejoin, m.bestD, m.speed = tx, tz, nil, nil, nil, s.speed
        end
        terrainBlocks = false
        advanceMember(s,i,m,fx,fz,frame)
        terrainBlocks = true
        local ox, oz = m.x-x, m.z-z
        local mx = fz*ox - fx*oz - s.origins[i].x
        local mz = fx*ox + fz*oz - s.origins[i].z
        if not m.mx or math.abs(mx-m.mx)+math.abs(mz-m.mz) > .01 then
            sp.UnitScript.CallAsUnit(unit, env.SetKenaOffset, i-1, mx, mz)
            m.mx, m.mz = mx, mz
        end
      end
    end
    -- Unity draws the troopers at THESE world positions (recoil_unity_faction2.lua squadOffsets). The kena pieces sit
    -- in the unit's frame and the unit still turns after this callin, so reading the pieces afterwards swung the whole
    -- squad by that turn every frame (user 2026-12-13: "bergoyang ... terbang kiri kanan").
    s.lastPos = s.lastPos or {}
    local parts = {}
    for i = 1, #s.hp do
        local m = s.members[i]
        if m then s.lastPos[i] = {m.x, m.z} end
        local p = s.lastPos[i] or {x, z}
        parts[i] = string.format("%.1f,%.1f", p[1], p[2])
    end
    local text = table.concat(parts, ";")
    if text ~= s.posText then
        s.posText = text
        sp.SetUnitRulesParam(unit, "regu_pos", text, {inlos = true})
    end
end

-- Attack-move like Company of Heroes (AI matches 2026-12-13: squads on FIGHT orders ran past enemies, troopers facing
-- the way they ran could not shoot back, 90% of held rounds were on the move). A squad on FIGHT or PATROL with an
-- enemy in reach stops for it: an internal ATTACK goes in front of the queue. If that enemy kites out of range, drops
-- out of LOS, gets behind a house, or a much closer threat appears, the temporary ATTACK is removed so FIGHT resumes without
-- chasing.
local CMD_FIGHT, CMD_PATROL, CMD_ATTACK, CMD_INSERT, CMD_REMOVE = CMD.FIGHT, CMD.PATROL, CMD.ATTACK, CMD.INSERT, CMD.REMOVE
local function engage(unit, s)
    local cmds = sp.GetUnitCommands(unit, 2)
    local first, second = cmds and cmds[1], cmds and cmds[2]
    if not first then s.engagedTarget = nil; return end
    local ux, _, uz = sp.GetUnitPosition(unit)
    local ally = sp.GetUnitAllyTeam(unit)
    local maxRange = 0
    local best, bestD
    for w in ipairs(s.t.weapon) do
        local range = WeaponDefs[s.t.weapon[w]].range
        if #livingOf(s, w) > 0 then
            if range > maxRange then maxRange = range end
            for _, t in ipairs(s.targets[w] or {}) do
                if sp.ValidUnitID(t) and not sp.GetUnitIsDead(t) then
                    local x, _, z = sp.GetUnitPosition(t)
                    local d = math.sqrt((x - ux) ^ 2 + (z - uz) ^ 2) - (sp.GetUnitRadius(t) or 0)
                    if d <= range and (not bestD or d < bestD) then best, bestD = t, d end
                end
            end
        end
    end
    -- Already on our temporary ATTACK ahead of FIGHT/PATROL: drop it if the target kites out of range or loses LOS.
    if first.id == CMD_ATTACK and second and (second.id == CMD_FIGHT or second.id == CMD_PATROL)
        and s.engagedTarget and first.params and first.params[1] == s.engagedTarget then
        local tgt = s.engagedTarget
        local keep = false
        if sp.ValidUnitID(tgt) and not sp.GetUnitIsDead(tgt) then
            local los = sp.GetUnitLosState(tgt, ally)
            if los and los.los then
                local tx, _, tz = sp.GetUnitPosition(tgt)
                local curD = math.sqrt((tx - ux) ^ 2 + (tz - uz) ^ 2) - (sp.GetUnitRadius(tgt) or 0)
                if curD <= maxRange + DISENGAGE_PAD and not (best and best ~= tgt and bestD + SWITCH_MARGIN < curD) then
                    for w in ipairs(s.t.weapon) do keep = keep or clearLine(unit, s, w, tgt) end
                end
            end
        end
        if not keep then
            sp.GiveOrderToUnit(unit, CMD_REMOVE, {first.tag}, 0)
            s.engagedTarget = nil
            log(1, "squad %d disengages from %d (out of range / behind a house / closer threat), resuming FIGHT", unit, tgt)
        end
        return
    end
    if first.id ~= CMD_FIGHT and first.id ~= CMD_PATROL then s.engagedTarget = nil; return end
    s.engagedTarget = nil
    if not best then return end
    sp.GiveOrderToUnit(unit, CMD_INSERT, {0, CMD_ATTACK, CMD.OPT_INTERNAL, best}, {"alt"})
    s.engagedTarget = best
    s.engaged = (s.engaged or 0) + 1
    log(1, "squad %d stops to fight %d %s (%.0f m) instead of running past", unit, best, nameOf(best), bestD / 8)
end

-- Idle squads (user 2026-12-21, 4v4 performance: "regu diam diperbarui tiap 2-3 frame ... boleh dicoba"): a squad
-- that stands settled, has no order, aims at nobody and has every trooper on its spot is updated every IDLE_EVERY
-- frames instead of every frame. Its troopers keep their last positions and yaws in between. An order, movement or
-- damage wakes it at once; a new enemy in range is seen at its next update (at most IDLE_EVERY - 1 frames later).
local IDLE_EVERY = 3
local function idleNow(unit, s)
    if not s.settled or s.moving or not s.alive or s.alive == 0 then return false end
    if sp.GetUnitCurrentCommand(unit) then return false end
    for i, hp in ipairs(s.hp) do
        if hp > 0 then
            local mx, mz, tx, tz, rejoin, speed
            if native then
                local _
                mx, mz, tx, tz, _, _, _, _, speed, rejoin = sp.ExperimentalSquadMember(unit, i)
            else
                local m = s.members[i]
                if m then mx, mz, tx, tz, speed, rejoin = m.x, m.z, m.tx, m.tz, m.speed, m.rejoin end
            end
            if s.aim[i] or not mx or not tx or rejoin or (speed or 0) > .05
                or (tx - mx)^2 + (tz - mz)^2 > 1 then return false end
        end
    end
    return true
end

local function awake(unit, s)
    if sp.GetUnitCurrentCommand(unit) then return true end
    local vx, _, vz = sp.GetUnitVelocity(unit)
    return vx and vx * vx + vz * vz > MOVING * MOVING
end

function gadget:GameFrame(frame)
    for projectile, f in pairs(flying) do
        if f.ended and frame - f.ended >= LOB_SETTLE then
            flying[projectile] = nil
            roundEnded(projectile, f, f.ex, f.ey, f.ez)
        end
    end
    for unit, s in pairs(squads) do
        if s.t.crew then
            crews.step(unit, s, frame)
        elseif not s.idle or (frame + unit) % IDLE_EVERY == 0 or awake(unit, s) then
            if native then moveMembersNative(unit, s, frame) else moveMembers(unit, s, frame) end
            turnTroopers(unit, s, frame)
            if s.mag then drill(unit, s, frame) end
            s.idle = idleNow(unit, s)
        end
    end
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
        if s.alive and s.alive > 0 then engage(unit, s) end
        if frame % 150 == 0 then status(unit, s) end
    end
end

-- What Tools/recoil_awak.lua needs from here.
crews.link{
    log = log, gauss = gauss, candidates = candidates,
    squad = function(unit) return squads[unit] end,
    pick = function(target, x, z, slot) return pickTargetPoint(target, x, z, nil, slot) end,
    spread = function(weapon, distance)   -- metres, one standard deviation, as in ProjectileCreated
        local wd = WeaponDefs[weapon]
        return (SPREAD_NEAR + (SPREAD_FAR - SPREAD_NEAR) * math.min(1, distance / wd.range)) * (tonumber(wd.customParams.regu_sebar) or 1)
    end,
    blocked = function(unit, x, z, px, pz, frame)
        if not native then return blocked(obstacles(unit, x, z), px, pz) end
        obstaclesNative(unit, x, z, frame)
        return sp.ExperimentalSquadBlocked(unit, px, pz)
    end,
    -- One round of weapon w from (sx, sy, sz) through (bx, by, bz), fired by a trooper of the squad.
    shoot = function(unit, s, w, trooper, sx, sy, sz, bx, by, bz, target, slot, spread)
        local weapon, frame = s.t.weapon[w], sp.GetGameFrame()
        local wd = WeaponDefs[weapon]
        local gravity = -((wd.myGravity or 0) > 0 and wd.myGravity or Game.gravity / 900)
        local wx, wy, wz, vx, vy, vz = ballisticVel(sx, sy, sz, bx, by, bz, wd.projectilespeed, gravity, false)
        if not wx then return end
        local far = wd.range * 2
        s.shot[w] = (s.shot[w] or 0) + 1
        spawning = true
        GG.ReguShooter = trooper - 1
        local new = sp.SpawnProjectile(weapon, {pos = {sx, sy, sz}, ["end"] = {sx + wx * far, sy + wy * far, sz + wz * far},
            speed = {vx, vy, vz}, owner = unit, team = sp.GetUnitTeam(unit), ttl = math.ceil(wd.range * 1.15 / wd.projectilespeed) + 2, gravity = gravity})
        GG.ReguShooter = nil
        spawning = false
        if not new then return end
        flying[new] = {squad = unit, trooper = trooper - 1, target = target, targetSlot = slot, shot = s.shot[w], frame = frame, w = w,
            spread = spread, dist = math.sqrt((bx - sx) ^ 2 + (bz - sz) ^ 2) / 8}
        tally[unit] = tally[unit] or {shots = 0, hits = 0, damage = 0, misses = 0}
        local t = tally[unit]
        t.shots, t.per = t.shots + 1, t.per or {}
        t.per[trooper] = (t.per[trooper] or 0) + 1
    end,
}

-- A trooper type with nobody left does not pick targets.
function gadget:AllowWeaponTarget(attacker, target, number, weapon, priority)
    priority = priority or 1   -- Recoil passes nil at times; the handler then fails on math.max (log 2026-12-12)
    local s = squads[attacker]
    if s and number and s.aliveW[number] == 0 then return false, priority end
    return true, priority
end

-- Sandbox test hook: "regu|KILL|<unit> <slot>".
function gadget:RecvLuaMsg(message, player)
    local id, yaw, gx, gz = message:match("^regu|FACE|(%d+) (%d+) ([%d.]+) ([%d.]+)$")
    if id then
        id, yaw, gx, gz = tonumber(id), tonumber(yaw), tonumber(gx), tonumber(gz)
        local _, active, spectator, team = sp.GetPlayerInfo(player)
        if active and not spectator and squads[id] and team == sp.GetUnitTeam(id) and gx and gz and yaw < 360 then
            formation.face(squads[id],math.rad(yaw),gx,gz,sp.GetGameFrame())
        end
        return
    end
    local unit, slot = message:match("^regu|KILL|(%d+) (%d+)$")
    if not unit or (sp.GetModOptions() or {}).sandbox ~= "1" then return end
    unit, slot = tonumber(unit), tonumber(slot) + 1
    local s = squads[unit]
    if not s or not s.hp[slot] or s.hp[slot] <= 0 then return end
    local hp = sp.GetUnitHealth(unit)
    local lost = s.hp[slot]
    s.hp[slot] = 0
    syncHp(unit, s, slot)
    switchBox(unit, s, slot, false)
    log(1, "squad %d trooper %d killed by the sandbox test hook", unit, slot - 1)
    if hp then sp.SetUnitHealth(unit, math.max(.01, hp - lost)) end
    publish(unit, s)
end

for t, cp in pairs(crewKinds) do crews.kind(t, cp) end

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
    local cannons = {}
    local rigsF1, rigsF2 = VFS.Include("gamedata/rig_fraksi1.lua"), VFS.Include("gamedata/rig_fraksi2.lua")
    local function vehicle(ud)
        if ud.speed <= 0 or types[ud.id] or ud.name:find("^robot_") then return false end   -- tanks only, not robots
        local rig = rigsF1[ud.name] or rigsF2[ud.name]
        if not rig and VFS.FileExists("gamedata/" .. ud.name .. "-rig.lua") then rig = VFS.Include("gamedata/" .. ud.name .. "-rig.lua") end
        if rig then return (rig.track or rig.roda or rig.ban) ~= nil end
        return VFS.FileExists("gamedata/" .. ud.name .. "_rig.lua")
    end
    for _, ud in pairs(UnitDefs) do
        if vehicle(ud) then
            for _, slot in ipairs(ud.weapons) do
                local wd = WeaponDefs[slot.weaponDef]
                if wd.type == "Cannon" and wd.customParams.lintasan_artileri ~= "1" and not tankCannon[wd.id] then
                    local shell = wd.damageAreaOfEffect >= 10
                    tankCannon[wd.id] = shell and {TANK_SPREAD_SIDE, TANK_SPREAD_RANGE} or {MG_SPREAD_SIDE, MG_SPREAD_RANGE}
                    cannons[#cannons + 1] = ud.name .. ":" .. wd.name .. (shell and "" or " (mg)")
                    Script.SetWatchProjectile(wd.id, true)
                end
            end
        end
    end
    log(1, "vehicle guns scattered vs squads (shells %.1f/%.1f m, mg %.1f/%.1f m side/range): %s", TANK_SPREAD_SIDE / 8,
        TANK_SPREAD_RANGE / 8, MG_SPREAD_SIDE / 8, MG_SPREAD_RANGE / 8, table.concat(cannons, ", "))
    for _, unit in ipairs(sp.GetAllUnits()) do gadget:UnitCreated(unit, sp.GetUnitDefID(unit)) end
end
