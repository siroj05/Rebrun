-- Unit script for the Heavy Tank F1 (experimental, user model 2026-12-18: blender-assets/fraksi-1/heavy-tank-f1).
-- Copied to scripts/heavy_tank_f1.lua by Tools/prepare_recoil_live.py. Same layout as the Medium Tank F1 script
-- (Tools/recoil_medium_tank_f1.lua). Tracks and wheels are driven by Unity (TRACKRIG from gamedata/heavy_tank-rig.lua);
-- Unity also recoils laras, so the script does not kick it.
-- Weapon 1: twin main gun on the turret: turret yaws, laras pitches; the two barrels (moncong, moncong_2) fire in turn.
-- Weapon 2: roof machine gun on its pintle (piece mg). It sits on the turret, so its yaw is the target heading minus
--           the turret's own; it turns all the way round.
-- Weapon 3: bow machine gun, two barrels firing in turn. Its mount is fixed to the hull, independent of turret yaw.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local turret, gun, mg = piece("turret"), piece("laras"), piece("mg")
local muzzle, muzzle2, mgMuzzle = piece("moncong"), piece("moncong_2"), piece("moncong_mg")
local smg, smgMuzzle, smgMuzzle2 = piece("smg"), piece("moncong_smg"), piece("moncong_smg_2")
local mounts, muzzles = {gun, mg, smg}, {muzzle, mgMuzzle, smgMuzzle}
local smgSpeed, smgArc = math.rad(300), math.rad(60)  -- user 2026-12-18: wider and quicker (was 200, 35)
local aimSignals, restSignals = {1, 2, 4}, {8, 16, 32}
local turretSpeed = math.rad(tonumber(def.customParams.turret_speed) or 100)
local pitchSpeed = math.rad(45)
local pitchMin, pitchMax = math.rad(rig.min or -10), math.rad(rig.max or 10)
local mgSpeed = math.rad(360)  -- user 2026-12-18: keeps the barrel on the target (was 160)

local function clamp(v, lo, hi) return math.max(lo, math.min(hi, v)) end

-- Steady main gun (user 2026-12-18: "main canonnya geter geter padahal masih membidik"). Squads move their aim point
-- to a random trooper every 10 frames (recoil_regu.lua moveAim), so the engine heading jumped about 7 degrees each
-- re-aim and the slow turret swung back and forth. The turret aims at the target unit's centre instead (the shell
-- still flies at the engine's target) and ignores changes under HOLD.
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
        held = nil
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

-- Twin main gun and twin bow gun: every shot leaves from the other barrel (left, right, left, ...). Unity kicks back
-- only the main gun barrel that fired (laras_kiri / laras_kanan, from the FIRE muzzle number).
local pairs2 = {[1] = {muzzle, muzzle2}, [3] = {smgMuzzle, smgMuzzle2}}
function script.Shot(weapon)
    local two = pairs2[weapon]
    if two then muzzles[weapon] = muzzles[weapon] == two[1] and two[2] or two[1] end
end

function script.AimWeapon(weapon, heading, pitch)
    StartThread(rest, weapon)
    Signal(aimSignals[weapon])
    SetSignalMask(aimSignals[weapon])
    if weapon == 1 then
        Turn(turret, y_axis, steady(heading), turretSpeed)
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
