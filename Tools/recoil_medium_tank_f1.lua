-- Unit script for the Medium Tank F1 (experimental, user model 2026-12-17: blender-assets/fraksi-1/medium-tank-f1-t1).
-- Copied to scripts/medium_tank_f1.lua by Tools/prepare_recoil_live.py. Tracks and wheels are driven by Unity (TRACKRIG
-- from gamedata/medium_tank-rig.lua); Unity also recoils laras, so the script does not kick it.
-- Weapon 1: main gun on the turret: turret yaws, laras pitches (model limited to rig.min..rig.max like the old
--           Medium Tank's +-10 degrees; the shot itself may leave at -25..35 degrees, the engine aims the shell).
-- Weapon 2: roof machine gun in the open cupola (piece mg = the gun and the rifleman holding it, user 2026-12-17). It
--           sits on the turret, so its yaw is the target heading minus the turret's own; it turns all the way round.
-- Weapon 3: bow machine gun. Its mount is fixed to the hull, independent of turret yaw.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local turret, gun, mg = piece("turret"), piece("laras"), piece("mg")
local muzzle, mgMuzzle = piece("moncong"), piece("moncong_mg")
local smg, smgMuzzle = piece("smg"), piece("moncong_smg")
local mounts, muzzles = {gun, mg, smg}, {muzzle, mgMuzzle, smgMuzzle}
local smgSpeed, smgArc = math.rad(300), math.rad(60)  -- user 2026-12-18: wider and quicker (was 200, 35)
local aimSignals, restSignals = {1, 2, 4}, {8, 16, 32}
local turretSpeed = math.rad(tonumber(def.customParams.turret_speed) or 100)
local pitchSpeed = math.rad(45)
local pitchMin, pitchMax = math.rad(rig.min or -10), math.rad(rig.max or 10)
local mgSpeed = math.rad(360)  -- user 2026-12-18: keeps the barrel on the target (was 160)

local function clamp(v, lo, hi) return math.max(lo, math.min(hi, v)) end

local function angleDiff(a)
    local d = a % (2 * math.pi)
    return d > math.pi and d - 2 * math.pi or d
end

-- Back to rest after 2.5 s without a new aim order for that weapon.
local function rest(weapon)
    Signal(restSignals[weapon])
    SetSignalMask(restSignals[weapon])
    Sleep(2500)
    if weapon == 1 then
        Turn(turret, y_axis, 0, turretSpeed)
        Turn(gun, x_axis, 0, pitchSpeed)
    elseif weapon == 2 then
        Turn(mg, y_axis, 0, mgSpeed)
    else
        Turn(smg, y_axis, 0, smgSpeed)
        Turn(smg, x_axis, 0, smgSpeed)
    end
end

function script.Create() end

function script.AimFromWeapon(weapon) return mounts[weapon] end

function script.QueryWeapon(weapon) return muzzles[weapon] end

function script.AimWeapon(weapon, heading, pitch)
    StartThread(rest, weapon)
    Signal(aimSignals[weapon])
    SetSignalMask(aimSignals[weapon])
    if weapon == 1 then
        Turn(turret, y_axis, heading, turretSpeed)
        Turn(gun, x_axis, -clamp(pitch, pitchMin, pitchMax), pitchSpeed)
        WaitForTurn(turret, y_axis)
        WaitForTurn(gun, x_axis)
        return pitch >= math.rad(-25) and pitch <= math.rad(35)
    end
    if weapon == 3 then
        heading = angleDiff(heading)
        if math.abs(heading) > smgArc or pitch < math.rad(-15) or pitch > math.rad(30) then return false end
        Turn(smg, y_axis, heading, smgSpeed)
        Turn(smg, x_axis, -pitch, smgSpeed)
        WaitForTurn(smg, y_axis)
        WaitForTurn(smg, x_axis)
        return true
    end
    local _, turretYaw = sp.UnitScript.GetPieceRotation(turret)
    Turn(mg, y_axis, angleDiff(heading - (turretYaw or 0)), mgSpeed)
    WaitForTurn(mg, y_axis)
    return pitch >= math.rad(-30) and pitch <= math.rad(45)
end

function script.Killed() return 1 end

VFS.Include("scripts/experimental_aim_gate.lua")(unitID, script)
