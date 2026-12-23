-- Unit script for the Sniper Mech F1 (experimental, Tech 2 skirmisher). Model: blender-assets/fraksi-1/mech-sniper
-- (sniper.blend, packaged 1:1 by paket_sniper_f1.py). Legs are walked by Unity's RobotGait (gait clip).
-- PIVOT.md: turret yaws (Blender Z = Recoil y), elevasi pitches (X), the barrel (laras, with ghillie_laras on it) kicks
-- back 0.134 m along its own axis, and the laser leaves moncong along the barrel. One hitscan BeamLaser; Unity draws
-- the beam (LaserBeams.cs). Axes are Recoil piece space: y up, z forward.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local turret, elevation, barrel, muzzle = piece("turret"), piece("elevasi"), piece("laras"), piece("moncong")
local turretSpeed = math.rad(tonumber(def.customParams.turret_speed) or 60)
local pitchSpeed = math.rad(45)
local pitchMin, pitchMax = math.rad(rig.min or -10), math.rad(rig.max or 20)
local kickDistance = (rig.hentak or .134) * 8

local function clamp(v, lo, hi) return math.max(lo, math.min(hi, v)) end

local function idle()
    Signal(4)
    SetSignalMask(4)
    Sleep(3000)
    Turn(turret, y_axis, 0, turretSpeed * .5)
    Turn(elevation, x_axis, 0, pitchSpeed * .5)
end

function script.Create() end

function script.AimFromWeapon() return turret end

function script.QueryWeapon() return muzzle end

function script.AimWeapon(_, heading, pitch)
    StartThread(idle)
    Signal(1)
    SetSignalMask(1)
    Turn(turret, y_axis, heading, turretSpeed)
    Turn(elevation, x_axis, -clamp(pitch, pitchMin, pitchMax), pitchSpeed)
    WaitForTurn(turret, y_axis)
    WaitForTurn(elevation, x_axis)
    return pitch >= math.rad(-15) and pitch <= math.rad(30)
end

-- Demo shot (frames 134-178): the barrel snaps back with the laser and slides home over about a second.
local function kick()
    Signal(8)
    SetSignalMask(8)
    Move(barrel, z_axis, -kickDistance, kickDistance * 20)
    WaitForMove(barrel, z_axis)
    Sleep(120)
    Move(barrel, z_axis, 0, kickDistance * 1.1)
end

function script.Shot()
    StartThread(kick)
end

function script.Killed() return 1 end

VFS.Include("scripts/experimental_aim_gate.lua")(unitID, script)
