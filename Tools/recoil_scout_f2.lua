-- Unit script for the Scout F2 "140" (experimental, user model 2026-12-23: blender-assets/scout-140). Copied to
-- scripts/scout_f2.lua by Tools/prepare_recoil_live.py. Tracks, wheels and the gun kick are driven by Unity
-- (gamedata/pengintai_f2-rig.lua). One weapon: the roof turret yaws 360 degrees, elevasi_mg pitches -7..32.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local turret, gun, muzzle = piece("turret"), piece("elevasi_mg"), piece("moncong")
local turretSpeed = math.rad(tonumber(def.customParams.turret_speed) or 150)
local pitchSpeed = math.rad(90)
local pitchMin, pitchMax = math.rad(rig.min), math.rad(rig.max)

-- Back to rest after 2.5 s without a new aim order.
local function rest()
    Signal(2)
    SetSignalMask(2)
    Sleep(2500)
    Turn(turret, y_axis, 0, turretSpeed)
    Turn(gun, x_axis, 0, pitchSpeed)
end

function script.Create() end
function script.AimFromWeapon() return turret end
function script.QueryWeapon() return muzzle end

function script.AimWeapon(weapon, heading, pitch)
    StartThread(rest)
    Signal(1)
    SetSignalMask(1)
    Turn(turret, y_axis, heading, turretSpeed)
    Turn(gun, x_axis, -math.max(pitchMin, math.min(pitchMax, pitch)), pitchSpeed)
    WaitForTurn(turret, y_axis)
    WaitForTurn(gun, x_axis)
    return pitch >= math.rad(-25) and pitch <= math.rad(35)
end

function script.Killed() return 1 end

VFS.Include("scripts/experimental_aim_gate.lua")(unitID, script)
