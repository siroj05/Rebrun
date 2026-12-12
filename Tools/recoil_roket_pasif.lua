-- Passive homing rockets (experimental, user 2026-12-11: "roketnya pelan dan mengincar, kalau target hancur roket
-- meledak sebelum sampai, roket itu pasif nya, main senjatanya di senapan mesinnya, jadi dia terus mendekat ke target
-- sampai range main senapannya masuk"). Weapons with customParams.roket_pasif (always the unit's weapon 2):
--   * each rocket remembers the unit it chases; when that unit dies, its rockets burst where they are;
--   * the rockets keep their full range and fire while the unit closes in. Recoil stops an attacking unit as soon as
--     any weapon can fire, which parked it at rocket range where the main weapon (weapon 1) never reached. So while
--     the main weapon cannot reach the attacked unit, a move to main-weapon range goes in front of the attack, with
--     the target locked so every weapon keeps shooting at it on the way; the move is taken out once the main weapon
--     reaches (or the target dies) and the attack carries on.
function gadget:GetInfo()
    return {name = "Experimental passive rockets", layer = 0, enabled = true}
end

if not gadgetHandler:IsSyncedCode() then return end

local sp = Spring
local CMD_ATTACK, CMD_MOVE, CMD_INSERT, CMD_REMOVE = CMD.ATTACK, CMD.MOVE, CMD.INSERT, CMD.REMOVE
local UNIT = string.byte("u")
local rocketWeapons = {}
local passiveDefs = {}   -- unitDefID -> weapon 1 range
local passiveUnits = {}  -- unitID -> weapon 1 range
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
            passiveDefs[id] = WeaponDefs[main.weaponDef].range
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

-- Point on the line from the unit to its target, at 80% of the main weapon's range from the target.
local function approach(unit, target, main)
    local ux, _, uz = sp.GetUnitPosition(unit)
    local tx, _, tz = sp.GetUnitPosition(target)
    local dx, dz = ux - tx, uz - tz
    local d = math.max(1, math.sqrt(dx * dx + dz * dz))
    local x, z = tx + dx / d * main * .8, tz + dz / d * main * .8
    return x, sp.GetGroundHeight(x, z), z, tx, tz
end

function gadget:GameFrame(frame)
    if frame % 6 ~= 0 then return end
    for unit, main in pairs(passiveUnits) do
        local cmd, _, tag, p1, p2 = sp.GetUnitCurrentCommand(unit)
        local c = closing[unit]
        if c and not (cmd == CMD_MOVE and tag == c.tag) then
            -- The move finished or the player gave a new order.
            closing[unit], c = nil, nil
        end
        if c then
            local done = not sp.ValidUnitID(c.target) or sp.GetUnitIsDead(c.target)
                or sp.GetUnitWeaponTestRange(unit, 1, c.target)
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
        elseif cmd == CMD_ATTACK and p1 and not p2 and sp.ValidUnitID(p1) and not sp.GetUnitIsDead(p1)
            and not sp.GetUnitWeaponTestRange(unit, 1, p1) then
            local x, y, z, tx, tz = approach(unit, p1, main)
            sp.GiveOrderToUnit(unit, CMD_INSERT, {0, CMD_MOVE, 0, x, y, z}, {"alt"})
            local _, _, moveTag = sp.GetUnitCurrentCommand(unit)
            closing[unit] = {tag = moveTag, target = p1, x = tx, z = tz}
            sp.SetUnitTarget(unit, p1, false, true)
        end
    end
end
