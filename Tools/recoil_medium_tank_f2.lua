-- Unit script for the Medium Tank F2 "138" (experimental, user model 2026-12-22: blender-assets/medium-tank-138).
-- Copied to scripts/medium_tank_f2.lua by Tools/prepare_recoil_live.py. Wheels, steering, barrel kick and the radar
-- dish are driven by Unity (gamedata/medium_tank_f2-rig.lua).
-- One weapon: turret yaws 360 degrees, both trunnions pitch together (-10..15), the barrels fire left, right, left.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local turret, aim = piece("turret"), piece("bidik")
local trunnions = {piece("elevasi_kiri"), piece("elevasi_kanan")}
local muzzles, barrel = {piece("moncong"), piece("moncong_2")}, 1
local turretSpeed = math.rad(tonumber(def.customParams.turret_speed) or 143)
local pitchSpeed = math.rad(60)
local pitchMin, pitchMax = math.rad(rig.min), math.rad(rig.max)

local function elevate(pitch)
    for _, p in ipairs(trunnions) do Turn(p, x_axis, -pitch, pitchSpeed) end
end

-- Same steady aim as the Heavy Tank F1 (Tools/recoil_heavy_tank_f1.lua): squads move their aim point between troopers,
-- so the turret follows the target unit's centre and ignores changes under HOLD.
local HOLD = math.rad(1.5)
local COB = 2 * math.pi / 65536
local held
local function steady(heading)
    local kind, _, target = sp.GetUnitWeaponTarget(unitID, 1)
    if kind == 1 and target then
        local bx, _, bz, _, _, _, ax, _, az = sp.GetUnitPosition(target, true, true)
        local ux, _, uz = sp.GetUnitPosition(unitID)
        if bx and ax and ux then
            local d = sp.GetHeadingFromVector(bx - ux, bz - uz) - sp.GetHeadingFromVector(ax - ux, az - uz)
            heading = heading + ((d + 32768) % 65536 - 32768) * COB
        end
    end
    if held and math.abs(((heading - held + math.pi) % (2 * math.pi)) - math.pi) < HOLD then return held end
    held = heading
    return heading
end

-- Back to rest after 2.5 s without a new aim order.
local function rest()
    Signal(2)
    SetSignalMask(2)
    Sleep(2500)
    held = nil
    Turn(turret, y_axis, 0, turretSpeed)
    elevate(0)
end

function script.Create() end
function script.AimFromWeapon() return aim end
function script.QueryWeapon() return muzzles[barrel] end

function script.AimWeapon(weapon, heading, pitch)
    StartThread(rest)
    Signal(1)
    SetSignalMask(1)
    Turn(turret, y_axis, steady(heading), turretSpeed)
    elevate(math.max(pitchMin, math.min(pitchMax, pitch)))
    WaitForTurn(turret, y_axis)
    WaitForTurn(trunnions[1], x_axis)
    return pitch >= math.rad(-25) and pitch <= math.rad(35)
end

function script.Shot() barrel = barrel % #muzzles + 1 end
function script.Killed() return 1 end

VFS.Include("scripts/experimental_aim_gate.lua")(unitID, script)
