-- Shots that go through everything in line (Heavy Tank F2, user 2026-12-27: "gua setuju usulannya"). Copied to
-- LuaRules/Gadgets/experimental_tembus.lua by Tools/prepare_recoil_live.py.
-- For every weapon with the customparam tembus: the share of its force that is left after each body. The engine only pulls the
-- trigger: its beam ends at the first thing it meets, so its hit is cancelled (here and in recoil_regu.lua) and the line is worked
-- out here, straight out of the barrel (piece moncong). It meets enemies only, every soldier of a squad by himself, and ends in the
-- ground, in a building, or after tembus_jauh times the weapon's range.
-- A body is what the player sees: from the ground up to the height of the hull. The hit volumes of most vehicles start at the middle
-- of the model (docs/kekurangan-aset.md); a slug that comes down from a high barrel would pass below them.
-- Unity (recoil_unity_faction2_fx.lua) gets one "rel" event per shot, the whole line, and one "tembus" event per body it left.
function gadget:GetInfo()
    return {name = "Experimental piercing shots", desc = "Railgun slugs go through every enemy in line", layer = -1, enabled = true}
end
if not gadgetHandler:IsSyncedCode() then return end
local sp = Spring
local lontar = VFS.Include("gamedata/lontar.lua")
local max, min, abs, sqrt = math.max, math.min, math.abs, math.sqrt
local AIM = .7                    -- aims at 70 % of the target's height: the higher, the further the slug goes on behind it
local TROOPER = 2.15 * 8          -- height of a trooper's hit box
local guns, heights = {}, {}
local held = {}                   -- unit with such a gun -> {squad it aims at, trooper}

function gadget:Initialize()
    for id, def in pairs(WeaponDefs) do
        local keep = tonumber(def.customParams.tembus)
        if keep then
            guns[id] = {keep = keep, length = def.range * (tonumber(def.customParams.tembus_jauh) or 1), damages = def.damages,
                look = def.customParams.tembus_rupa or ""}
            Script.SetWatchProjectile(id, true)
        end
    end
    if not next(guns) then gadgetHandler:RemoveGadget(self) end
end

-- Height of the hull above the ground, without antennas.
local function height(unit, id)
    if not heights[id] then
        local _, high = sp.GetUnitCollisionVolumeData(unit)
        heights[id] = min(high or 1e9, UnitDefs[id].model.maxy)
    end
    return heights[id]
end

-- The engine's aim jumps from trooper to trooper three times a second. A hull that has to follow would never come to rest, so the gun
-- keeps one man, the nearest to its barrel, until he falls. nil when the squad is out of sight: then only the engine's guess is left.
local function trooperPoint(unit, squad)
    local los = sp.GetUnitLosState(squad, sp.GetUnitAllyTeam(unit))
    if not (GG.ReguIsi and GG.ReguIsi(squad) and los and los.los) then return end
    local mine = held[unit]
    if mine and mine[1] == squad then
        local x, y, z = GG.ReguTitik(squad, mine[2])
        if x then return x, y, z end
    end
    local pieces = sp.GetUnitPieceMap(unit)
    local gx, _, gz, dx, _, dz = sp.GetUnitPiecePosDir(unit, pieces and pieces.moncong or 1)
    local best, bx, by, bz, most = nil, nil, nil, nil, -2
    for i = 1, GG.ReguIsi(squad) do
        local x, y, z = GG.ReguTitik(squad, i)
        if x then
            local facing = ((x - gx) * dx + (z - gz) * dz) / max(1, sqrt((x - gx) ^ 2 + (z - gz) ^ 2))
            if facing > most then best, bx, by, bz, most = i, x, y, z, facing end
        end
    end
    held[unit] = best and {squad, best}
    return bx, by, bz
end

-- Where a barrel of `unit` should point to hit the target of its weapon: x, y, z (as far as its team knows), or nil.
GG.TembusBidik = function(unit, weapon)
    local x, y, z = lontar.target(unit, weapon)
    if not x then return end
    local kind, _, target = sp.GetUnitWeaponTarget(unit, weapon)
    if kind ~= 1 then return x, y, z end
    local id = sp.GetUnitDefID(target)
    if UnitDefs[id].customParams.regu then                       -- both points are the middle of a trooper
        local tx, ty, tz = trooperPoint(unit, target)
        return tx or x, (ty or y) + (AIM - .5) * TROOPER, tz or z
    end
    if (UnitDefs[id].speed or 0) == 0 then return x, y, z end
    local _, base, _, _, _, _, _, aim = sp.GetUnitPosition(target, true, true)
    return x, y + AIM * height(target, id) - (aim - base), z
end

-- Way to and out of a unit's body along the line, or nil when it goes past.
local function through(unit, x, y, z, dx, dy, dz, length)
    local bx, by, bz, mx, my, mz = sp.GetUnitPosition(unit, true)
    local wide, _, long, ox, _, oz = sp.GetUnitCollisionVolumeData(unit)
    local front, up, right = sp.GetUnitVectors(unit)
    if not (mx and wide and front) then return end
    local high = height(unit, sp.GetUnitDefID(unit))
    local enter, leave = 0, length
    local function slab(axis, cx, cy, cz, low, top)
        local from = (x - cx) * axis[1] + (y - cy) * axis[2] + (z - cz) * axis[3]
        local along = dx * axis[1] + dy * axis[2] + dz * axis[3]
        if abs(along) > 1e-6 then
            local a, b = (low - from) / along, (top - from) / along
            enter, leave = max(enter, min(a, b)), min(leave, max(a, b))
        elseif from < low or from > top then
            leave = -1
        end
    end
    slab(up, bx, by, bz, 0, high)
    slab(right, mx, my, mz, ox - wide / 2, ox + wide / 2)
    slab(front, mx, my, mz, oz - long / 2, oz + long / 2)
    if leave > enter then return enter, leave end
end

-- Enemies on the line, nearest first: {way to it, way through it, unit, trooper or nil}
local function bodies(team, x, y, z, dx, dy, dz, length)
    local list = {}
    local ex, ez, edge = x + dx * length, z + dz * length, 120
    for _, unit in ipairs(sp.GetUnitsInRectangle(min(x, ex) - edge, min(z, ez) - edge, max(x, ex) + edge, max(z, ez) + edge)) do
        if not sp.GetUnitIsDead(unit) and not sp.AreTeamsAllied(team, sp.GetUnitTeam(unit)) then
            local troopers = GG.ReguSepanjang and GG.ReguSepanjang(unit, x, y, z, dx, dy, dz, length)
            if troopers then
                for _, one in ipairs(troopers) do list[#list + 1] = {one[2], one[3], unit, one[1]} end
            else
                local enter, leave = through(unit, x, y, z, dx, dy, dz, length)
                if enter then list[#list + 1] = {enter, leave - enter, unit} end
            end
        end
    end
    table.sort(list, function(a, b) return a[1] < b[1] or a[1] == b[1] and a[3] < b[3] end)
    return list
end

-- The line of a shot: out of the muzzle, straight along the barrel. A gun that cannot point at its target (too close, or lower than
-- it can go) sends the slug from the place the engine fired from, straight at it. The last value is the way it is still inside the gun.
local function aimed(id, owner, team, length)
    local x, y, z = sp.GetProjectilePosition(id)
    local dx, dy, dz = sp.GetProjectileDirection(id)
    if not (x and dx) then return end
    local pieces = sp.GetUnitPieceMap(owner)
    local mx, my, mz, ax, ay, az = sp.GetUnitPiecePosDir(owner, pieces and pieces.moncong or 1)
    if mx and (mx - x) ^ 2 + (my - y) ^ 2 + (mz - z) ^ 2 < 1 then
        local kind, _, target = sp.GetUnitWeaponTarget(owner, 1)
        for _, body in ipairs(bodies(team, x, y, z, ax, ay, az, length)) do
            if kind ~= 1 or body[3] == target then return x, y, z, ax, ay, az, 0 end
        end
    end
    local inside = mx and sqrt((mx - x) ^ 2 + (my - y) ^ 2 + (mz - z) ^ 2) or 0
    local tx, ty, tz = GG.TembusBidik(owner, 1)
    local far = tx and sqrt((tx - x) ^ 2 + (ty - y) ^ 2 + (tz - z) ^ 2) or 0
    if far > 1 then dx, dy, dz = (tx - x) / far, (ty - y) / far, (tz - z) / far end
    return x, y, z, dx, dy, dz, inside
end

local function short(v) return string.format("%.2f", v) end

function gadget:ProjectileCreated(id, owner, weapon)
    local gun = weapon and guns[weapon]
    if not gun or not owner then return end
    local frame, team, send = sp.GetGameFrame(), sp.GetUnitTeam(owner), GG.ExperimentalCombatEvent or function() end
    local x, y, z, dx, dy, dz, inside = aimed(id, owner, team, gun.length)
    if not x then return end
    local blast = GG.ExperimentalBlast and GG.ExperimentalBlast(weapon) or 30
    local ground = sp.TraceRayGroundInDirection(x, y, z, dx, dy, dz, gun.length, true)
    local length, met, force = ground or gun.length, ground and 2 or 0, 1
    -- a house stops it (Tools/recoil_penghalang.lua)
    local wall = sp.ExperimentalSolidRay and sp.ExperimentalSolidRay(x, y, z, dx, dy, dz, length, 8)
    if wall then length, met = wall, 3 end
    for i, body in ipairs(bodies(team, x, y, z, dx, dy, dz, length)) do
        local way, wide, unit, trooper = body[1], body[2], body[3], body[4]
        local def = UnitDefs[sp.GetUnitDefID(unit)]
        if i == 1 then inside = min(inside, max(0, way - 8)) end
        GG.ReguKena = trooper
        sp.AddUnitDamage(unit, gun.damages[def.armorType] * force, 0, owner, weapon)
        GG.ReguKena = nil
        if (def.speed or 0) == 0 then                                -- a building stops it
            length, met = way, 1
            break
        end
        send("tembus", owner, weapon, short(x + dx * way), short(y + dy * way), short(z + dz * way), string.format("%.4f", dx),
            string.format("%.4f", dy), string.format("%.4f", dz), short(wide), unit, trooper and trooper - 1 or -1, frame, blast)
        force = force * gun.keep
    end
    x, y, z, length = x + dx * inside, y + dy * inside, z + dz * inside, length - inside
    send("rel", owner, weapon, short(x), short(y), short(z), short(x + dx * length), short(y + dy * length), short(z + dz * length),
        frame, met, met > 0 and (force < 1 and max(10, blast - 10) or blast) or 0, gun.look)
end

function gadget:UnitDestroyed(unit) held[unit] = nil end

-- The engine's own hit (it has a projectile, the damage above has none).
function gadget:UnitPreDamaged(_, _, _, damage, _, weapon, projectile)
    if weapon and guns[weapon] and projectile and projectile >= 0 then return 0, 0 end
    return damage
end
