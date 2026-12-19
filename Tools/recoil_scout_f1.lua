-- Unit script for the Scout F1 (experimental, user model 2026-12-19: blender-assets/fraksi-1/scout-f1), laid out like
-- the Riot Tank F1 (Tools/recoil_riot_tank_f1.lua). Copied to scripts/scout_f1.lua by Tools/prepare_recoil_live.py.
-- Tracks and wheels are driven by Unity (TRACKRIG from gamedata/pengintai-rig.lua); Unity also recoils laras.
-- Weapon 1: Scout Autocannon on the 360 degree turret: turret yaws, laras pitches (-6..32 degrees), muzzle moncong.
-- Weapon 2: hull gun (piece smg, muzzle moncong_smg), +-20 degrees of the hull front, pitch -8..15 degrees; the
--           weapon's mainDir/maxAngleDif keep Recoil to the same arc.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local turret, gun, smg = piece("turret"), piece("laras"), piece("smg")
local map = sp.GetUnitPieceMap(unitID)
local muzzles = {piece("moncong")}
while map["moncong_" .. (#muzzles + 1)] do muzzles[#muzzles + 1] = piece("moncong_" .. (#muzzles + 1)) end
local smgMuzzle = piece("moncong_smg")
local barrel = 1
local turretSpeed = math.rad(tonumber(def.customParams.turret_speed) or 150)
local pitchSpeed = math.rad(90)
local pitchMin, pitchMax = math.rad(rig.min or -8), math.rad(rig.max or 25)
local smgArc = math.rad(rig.smg_busur or 35)
local smgMin, smgMax = math.rad(rig.smg_min or -12), math.rad(rig.smg_max or 20)
local smgSpeed = math.rad(200)

local function clamp(v, lo, hi) return math.max(lo, math.min(hi, v)) end

local function angleDiff(a)
    local d = a % (2 * math.pi)
    return d > math.pi and d - 2 * math.pi or d
end

-- Back to rest after 2.5 s without a new aim order for that weapon.
local function rest(weapon)
    Signal(weapon * 4)
    SetSignalMask(weapon * 4)
    Sleep(2500)
    if weapon == 1 then
        Turn(turret, y_axis, 0, turretSpeed)
        Turn(gun, x_axis, 0, pitchSpeed)
    else
        Turn(smg, y_axis, 0, smgSpeed)
        Turn(smg, x_axis, 0, smgSpeed)
    end
end

function script.Create() end

function script.AimFromWeapon(weapon) return weapon == 2 and smg or gun end

function script.QueryWeapon(weapon) return weapon == 2 and smgMuzzle or muzzles[barrel] end

function script.AimWeapon(weapon, heading, pitch)
    StartThread(rest, weapon)
    if weapon == 1 then
        Signal(1)
        SetSignalMask(1)
        Turn(turret, y_axis, heading, turretSpeed)
        Turn(gun, x_axis, -clamp(pitch, pitchMin, pitchMax), pitchSpeed)
        WaitForTurn(turret, y_axis)
        WaitForTurn(gun, x_axis)
        return pitch >= math.rad(-25) and pitch <= math.rad(35)
    end
    Signal(2)
    SetSignalMask(2)
    heading = angleDiff(heading)
    if math.abs(heading) > smgArc then return false end
    Turn(smg, y_axis, heading, smgSpeed)
    Turn(smg, x_axis, -clamp(pitch, smgMin, smgMax), smgSpeed)
    WaitForTurn(smg, y_axis)
    WaitForTurn(smg, x_axis)
    return true
end

function script.Shot(weapon)
    if weapon == 1 then barrel = barrel % #muzzles + 1 end
end

function script.Killed() return 1 end

VFS.Include("scripts/experimental_aim_gate.lua")(unitID, script)
