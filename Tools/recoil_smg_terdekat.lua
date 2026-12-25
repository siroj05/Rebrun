-- Guns that always shoot the enemy nearest to their own muzzle (experimental, user 2026-12-15, Rocket Artillery T2
-- F1: "2 smg itu punya kesibukan sendiri ... mereka bakal nembakin musuh yang paling deket ama dia dan yang
-- terjangkau sama sudut elevasinya"). Weapons with customParams.target_terdekat. Each weapon of a unit is asked
-- separately, so the left and right guns can pick different targets. The arc comes from the unit's weapon entry
-- (mainDir + maxAngleDif): Recoil only offers targets the gun can reach. A unit script that keeps the arcs of its guns itself
-- (Raider F2, 2026-12-25) has a function MayAim(weapon number, x, z), asked here instead.
function gadget:GetInfo()
    return {name = "Experimental nearest-target guns", layer = 0, enabled = true}
end

if not gadgetHandler:IsSyncedCode() then return end

local sp = Spring
local nearest = {}
-- Lower priority wins. The gadget handler keeps the largest value any gadget returns (the others hand back the
-- engine's own), so distance rides on a base far above it.
local BASE = 1e6

function gadget:Initialize()
    for id, weapon in pairs(WeaponDefs) do
        if weapon.customParams.target_terdekat then
            nearest[id] = true
            Script.SetWatchAllowTarget(id, true)
        end
    end
    if next(nearest) == nil then gadgetHandler:RemoveGadget(self) end
end

function gadget:AllowWeaponTarget(unit, target, number, weapon, priority)
    priority = priority or 1
    if not nearest[weapon] or not target or target < 0 then return true, priority end
    local x, y, z = sp.GetUnitWeaponVectors(unit, number)
    local _, _, _, mx, my, mz, ax, ay, az = sp.GetUnitPosition(target, true, true)
    local tx, ty, tz = ax or mx, ay or my, az or mz
    if not x or not tx then return true, priority end
    local script = sp.UnitScript.GetScriptEnv(unit)
    if script and script.MayAim and not script.MayAim(number, tx, tz) then return false, priority end
    local dx, dy, dz = tx - x, ty - y, tz - z
    return true, BASE + math.sqrt(dx * dx + dy * dy + dz * dz)
end
