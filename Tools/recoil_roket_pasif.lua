-- Passive homing rockets (experimental, user 2026-12-11: "roketnya pelan dan mengincar, kalau target hancur roket
-- meledak sebelum sampai, roket itu pasif nya, main senjatanya di senapan mesinnya, jadi dia terus mendekat ke target
-- sampai range main senapannya masuk"). Weapons with customParams.roket_pasif (always the unit's weapon 2):
--   * each rocket remembers the unit it chases; when that unit dies, its rockets burst where they are;
--   * the rockets keep their full range and fire while the unit closes in. Recoil stops an attacking unit as soon as
--     any weapon can fire, which parked it at rocket range where the main weapon (weapon 1) never reached. So while
--     the main weapon cannot reach the attacked unit, a move to main-weapon range goes in front of the attack, with
--     the target locked so every weapon keeps shooting at it on the way; the move is taken out once the main weapon
--     reaches (or the target dies) and the attack carries on.
--   * customParams.senjata_dekat of the unit (Heavy Robot F2, 2026-12-26): the number of the weapon it closes in with, its
--     shotgun, while the others fire on the way. Against buildings weapon 1 is enough.
--   * the move stance does not matter: lawan_skenario.lua puts every combat unit on Hold when it is finished, the player's too,
--     so a rule for Hold would keep all of them from closing in (tried and measured 2026-12-26).
function gadget:GetInfo()
    return {name = "Experimental passive rockets", layer = 0, enabled = true}
end

if not gadgetHandler:IsSyncedCode() then return end

local sp = Spring
local CMD_ATTACK, CMD_MOVE, CMD_INSERT, CMD_REMOVE = CMD.ATTACK, CMD.MOVE, CMD.INSERT, CMD.REMOVE
local UNIT = string.byte("u")
local rocketWeapons = {}
local passiveDefs = {}   -- unitDefID -> range of weapon 1; number and range of the weapon it closes in with
local passiveUnits = {}  -- unitID -> the same
local chasing = {}       -- projectile ID -> target unit ID
local closing = {}       -- unitID -> {tag of the inserted move, target, x, z}

function gadget:Initialize()
    local watch = Script.SetWatchProjectile or Script.SetWatchWeapon
    for id, weapon in pairs(WeaponDefs) do
        if weapon.customParams.roket_pasif then
            rocketWeapons[id] = true
            watch(id, true)
        end
    end
    for id, def in pairs(UnitDefs) do
        local main, rockets = def.weapons[1], def.weapons[2]
        if main and rockets and rocketWeapons[rockets.weaponDef] then
            local near = tonumber(def.customParams.senjata_dekat) or 1
            passiveDefs[id] = {main = WeaponDefs[main.weaponDef].range, near = near, range = WeaponDefs[def.weapons[near].weaponDef].range}
        end
    end
    if not next(rocketWeapons) then gadgetHandler:RemoveGadget() return end
    for _, unit in ipairs(sp.GetAllUnits()) do gadget:UnitCreated(unit, sp.GetUnitDefID(unit)) end
end

function gadget:UnitCreated(unit, defID)
    passiveUnits[unit] = passiveDefs[defID]
end

function gadget:ProjectileCreated(projectile, owner, weaponDefID)
    if not rocketWeapons[weaponDefID] then return end
    local kind, target = sp.GetProjectileTarget(projectile)
    if kind == UNIT and target then chasing[projectile] = target end
end

function gadget:ProjectileDestroyed(projectile)
    chasing[projectile] = nil
end

function gadget:UnitDestroyed(unit)
    passiveUnits[unit], closing[unit] = nil, nil
    for projectile, target in pairs(chasing) do
        if target == unit then
            chasing[projectile] = nil
            sp.SetProjectileCollision(projectile)
        end
    end
end

-- Does a house (Tools/recoil_penghalang.lua) keep that weapon from its target? Seen from its muzzle, from that of weapon 1 (the
-- other arm of the Heavy Robot F2) and from the middle of the unit.
local function walled(unit, weapon, target)
    if not sp.ExperimentalSolidRay then return false end
    local _, _, _, mx, my, mz = sp.GetUnitPosition(unit, true)
    local x, y, z = sp.GetUnitWeaponVectors(unit, weapon)
    local ox, oy, oz = sp.GetUnitWeaponVectors(unit, 1)
    local _, _, _, tx, ty, tz = sp.GetUnitPosition(target, false, true)
    for _, from in ipairs{{mx, my, mz}, {x or mx, y or my, z or mz}, {ox or mx, oy or my, oz or mz}} do
        local dx, dy, dz = tx - from[1], ty - from[2], tz - from[3]
        local d = math.sqrt(dx * dx + dy * dy + dz * dz)
        if d > 16 and sp.ExperimentalSolidRay(from[1], from[2], from[3], dx / d, dy / d, dz / d, d - 8, 8) then return true end
    end
    return false
end

-- Point on the line from the unit to its target. For the main weapon at 80% of its range from the target. A move counts as finished
-- up to 4 m before its goal, which is too early for a weapon that reaches only 18 m: halfway for that one, and all the way when a
-- house stands between them. The unit stops anyway as soon as the weapon reaches.
local function approach(unit, target, range, weapon)
    local ux, _, uz = sp.GetUnitPosition(unit)
    local tx, _, tz = sp.GetUnitPosition(target)
    local dx, dz = ux - tx, uz - tz
    local d = math.max(1, math.sqrt(dx * dx + dz * dz))
    local away = weapon ~= 1 and walled(unit, weapon, target) and 32 or range * (weapon == 1 and .8 or .5)
    local x, z = tx + dx / d * away, tz + dz / d * away
    return x, sp.GetGroundHeight(x, z), z, tx, tz
end

-- May the unit stop closing in? Weapon 1: as soon as it reaches, the engine walks on by itself if the target gets away. Any other
-- weapon: with a metre to spare, because on the very edge of its range it would lose the target again and again, and with a clear
-- line (for weapon 1 the engine sees to that).
local function near(unit, weapon, target)
    if weapon == 1 then return sp.GetUnitWeaponTestRange(unit, 1, target) end
    if walled(unit, weapon, target) then return false end
    local ux, _, uz = sp.GetUnitPosition(unit)
    local _, _, _, tx, ty, tz = sp.GetUnitPosition(target, false, true)
    local dx, dz = tx - ux, tz - uz
    local d = math.max(1, math.sqrt(dx * dx + dz * dz))
    return sp.GetUnitWeaponTestRange(unit, weapon, tx + dx / d * 8, ty, tz + dz / d * 8)
end

function gadget:GameFrame(frame)
    if frame % 6 ~= 0 then return end
    for unit, own in pairs(passiveUnits) do
        local cmd, _, tag, p1, p2 = sp.GetUnitCurrentCommand(unit)
        local c = closing[unit]
        if c and not (cmd == CMD_MOVE and tag == c.tag) then
            -- The move finished or the player gave a new order.
            closing[unit], c = nil, nil
        end
        if c then
            local done = not sp.ValidUnitID(c.target) or sp.GetUnitIsDead(c.target)
                or near(unit, c.weapon, c.target)
            if not done then
                -- Separate call: `not done and GetUnitPosition()` would keep only its first result.
                local tx, _, tz = sp.GetUnitPosition(c.target)
                done = (tx - c.x)^2 + (tz - c.z)^2 > 32^2
            end
            if done then
                -- Main weapon in reach (or the target moved away): back to the attack; a moved target gets a new move.
                sp.GiveOrderToUnit(unit, CMD_REMOVE, {tag}, 0)
                closing[unit] = nil
            end
        elseif cmd == CMD_ATTACK and p1 and not p2 and sp.ValidUnitID(p1) and not sp.GetUnitIsDead(p1) then
            local weapon, range = own.near, own.range
            if weapon ~= 1 and UnitDefs[sp.GetUnitDefID(p1)].isImmobile then weapon, range = 1, own.main end
            if not sp.GetUnitWeaponTestRange(unit, weapon, p1) or weapon ~= 1 and walled(unit, weapon, p1) then
                local x, y, z, tx, tz = approach(unit, p1, range, weapon)
                sp.GiveOrderToUnit(unit, CMD_INSERT, {0, CMD_MOVE, 0, x, y, z}, {"alt"})
                local _, _, moveTag = sp.GetUnitCurrentCommand(unit)
                closing[unit] = {tag = moveTag, target = p1, x = tx, z = tz, weapon = weapon}
                sp.SetUnitTarget(unit, p1, false, true)
            end
        end
    end
end
