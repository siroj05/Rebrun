-- Unit script for the Tech 2 Super Heavy Tank F1 (experimental, user model 2026-12-19: blender-assets/fraksi-1/
-- super-heavy-f1-t2). Unit tank_mbt_t2_f1. Copied to scripts/super_heavy_f1.lua by Tools/prepare_recoil_live.py.
-- Tracks and wheels are driven by Unity (TRACKRIG from gamedata/tank_mbt_t2_f1-rig.lua); Unity also kicks back the
-- main barrel that fired (laras_kiri / laras_kanan), so the script does not.
-- Weapon 1: twin main gun: turret yaws, laras pitches; the two barrels (moncong, moncong_2) fire in turn.
-- Weapon 2 / 3: front right / left MG stations on the glacis (mg_kanan / mg_kiri yaw, mantel_* pitch), two barrels each
--           firing in turn. +-30 degrees of yaw (PIVOT.md: more would hit the hull).
-- Weapon 4: rear gun (belakang yaws, mantel_belakang pitches), barrel points backwards at rest; covers the rear arc.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local turret, gun = piece("turret"), piece("laras")
local mgR, mgRMantle, mgL, mgLMantle = piece("mg_kanan"), piece("mantel_mg_kanan"), piece("mg_kiri"), piece("mantel_mg_kiri")
local rear, rearMantle = piece("belakang"), piece("mantel_belakang")
local muzzle, muzzle2 = piece("moncong"), piece("moncong_2")
local mgR1, mgR2, mgL1, mgL2 = piece("moncong_mg_kanan"), piece("moncong_mg_kanan_2"), piece("moncong_mg_kiri"), piece("moncong_mg_kiri_2")
local rearMuzzle = piece("moncong_belakang")
local mounts = {gun, mgRMantle, mgLMantle, rearMantle}
local muzzles = {muzzle, mgR1, mgL1, rearMuzzle}
local pairs2 = {[1] = {muzzle, muzzle2}, [2] = {mgR1, mgR2}, [3] = {mgL1, mgL2}}
local stations = {[2] = {mgR, mgRMantle}, [3] = {mgL, mgLMantle}}
local aimSignals, restSignals = {1, 2, 4, 8}, {16, 32, 64, 128}
local turretSpeed = math.rad(tonumber(def.customParams.turret_speed) or 60)
local pitchSpeed = math.rad(40)
local pitchMin, pitchMax = math.rad(rig.min or -8), math.rad(rig.max or 15)
local mgSpeed, mgArc = math.rad(240), math.rad(32)
local rearSpeed, rearArc = math.rad(90), math.rad(135)   -- rear gun: 135 degrees either side of straight back

local function clamp(v, lo, hi) return math.max(lo, math.min(hi, v)) end

local function angleDiff(a)
    local d = a % (2 * math.pi)
    return d > math.pi and d - 2 * math.pi or d
end

-- Steady main gun (as the Heavy Tank F1, user 2026-12-18: "geter geter padahal masih membidik"): squads move their aim
-- point to a random trooper every 10 frames, so the turret aims at the target unit's centre and ignores changes under
-- HOLD.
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

-- Back to rest after 2.5 s without a new aim order for that weapon.
local function rest(weapon)
    Signal(restSignals[weapon])
    SetSignalMask(restSignals[weapon])
    Sleep(2500)
    if weapon == 1 then
        held = nil
        Turn(turret, y_axis, 0, turretSpeed)
        Turn(gun, x_axis, 0, pitchSpeed)
    elseif weapon == 4 then
        Turn(rear, y_axis, 0, rearSpeed)
        Turn(rearMantle, x_axis, 0, pitchSpeed)
    else
        Turn(stations[weapon][1], y_axis, 0, mgSpeed)
        Turn(stations[weapon][2], x_axis, 0, mgSpeed)
    end
end

function script.Create() end

function script.AimFromWeapon(weapon) return mounts[weapon] end

function script.QueryWeapon(weapon) return muzzles[weapon] end

-- Twin main gun and both twin MG stations: every shot leaves from the other barrel. Unity kicks back only the main gun
-- barrel that fired (from the FIRE muzzle number).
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
    if weapon == 4 then
        -- The barrel points backwards (-Z of the piece), so the yaw is the heading minus half a turn and raising the
        -- barrel is a positive turn about x.
        local yaw = angleDiff(heading - math.pi)
        if math.abs(yaw) > rearArc then return false end
        Turn(rear, y_axis, yaw, rearSpeed)
        Turn(rearMantle, x_axis, clamp(pitch, pitchMin, pitchMax), pitchSpeed)
        WaitForTurn(rear, y_axis)
        WaitForTurn(rearMantle, x_axis)
        return pitch >= math.rad(-25) and pitch <= math.rad(35)
    end
    heading = angleDiff(heading)
    if math.abs(heading) > mgArc or pitch < math.rad(-15) or pitch > math.rad(30) then return false end
    local yawPiece, pitchPiece = stations[weapon][1], stations[weapon][2]
    Turn(yawPiece, y_axis, heading, mgSpeed)
    Turn(pitchPiece, x_axis, -pitch, mgSpeed)
    WaitForTurn(yawPiece, y_axis)
    WaitForTurn(pitchPiece, x_axis)
    return true
end

function script.Killed() return 1 end

VFS.Include("scripts/experimental_aim_gate.lua")(unitID, script)
