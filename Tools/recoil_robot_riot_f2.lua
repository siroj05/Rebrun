-- Unit script for the Riot Robot F2 "370" (experimental, 2026-12-24: blender-assets/riot-robot-370, packaged 1:1 by
-- paket_robot_riot_f2.py). Copied to scripts/robot_riot_f2.lua by Tools/prepare_recoil_live.py.
-- The legs, and the sway of the body, arms and shield while it walks, are played by Unity's RobotGait (gait clip).
-- One weapon, the machine gun in the right arm: the body (badan) yaws, the whole arm (lengan_kanan) pitches the gun and
-- the barrel (laras) kicks back with every round. While it aims, the left arm holds the shield up like in the Blender demo.
-- Axes are Recoil piece space: y up, z forward.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local body, arm, barrel, muzzle = piece("badan"), piece("lengan_kanan"), piece("laras"), piece("moncong")
-- bidik: empty piece on the barrel line above the body axis. The gun sits 1.23 m beside that axis; aiming from here
-- instead of from the body makes the barrel itself, not the chest, point at the target.
local eye = piece("bidik")
local shieldArm, shield = piece("lengan_kiri"), piece("perisai")
local bodySpeed, armSpeed, shieldSpeed = math.rad(tonumber(def.customParams.turret_speed) or 115), math.rad(110), math.rad(60)
local pitchMin, pitchMax = math.rad(rig.min), math.rad(rig.max)
local shieldUp, shieldIn = math.rad(14), math.rad(3)      -- demo pose while shooting: left arm 14 degrees up, shield 3 inwards
local kick = rig.hentak * 8
-- The engine aims again every half second; every 3 frames keeps the gun on a moving target. A correction smaller than
-- track does not interrupt the fire.
local aimFrames, track = 3, math.rad(5)
local seen, busy = 0, false

local function clamp(v, lo, hi) return math.max(lo, math.min(hi, v)) end

local function apart(a, b) return math.abs((a - b + math.pi) % (2 * math.pi) - math.pi) end

-- One thread while it fights: back to the walking stance 2.5 s after the last aim order.
local function rest()
    SetSignalMask(0)
    while sp.GetGameFrame() - seen < 75 do Sleep(330) end
    busy = false
    Turn(body, y_axis, 0, bodySpeed)
    Turn(arm, x_axis, 0, armSpeed)
    Turn(shieldArm, x_axis, 0, shieldSpeed)
    Turn(shield, y_axis, 0, shieldSpeed)
end

function script.Create() sp.SetUnitWeaponState(unitID, 1, "reaimTime", aimFrames) end

function script.AimFromWeapon() return eye end

function script.QueryWeapon() return muzzle end

function script.AimWeapon(_, heading, pitch)
    Signal(1)
    SetSignalMask(1)
    seen = sp.GetGameFrame()
    if not busy then
        busy = true
        StartThread(rest)
        Turn(shieldArm, x_axis, shieldUp, shieldSpeed)
        Turn(shield, y_axis, shieldIn, shieldSpeed)
    end
    local up = clamp(pitch, pitchMin, pitchMax)
    local x = sp.UnitScript.GetPieceRotation(arm)
    local _, y = sp.UnitScript.GetPieceRotation(body)
    Turn(body, y_axis, heading, bodySpeed)
    Turn(arm, x_axis, -up, armSpeed)
    if apart(y, heading) > track or apart(x, -up) > track then
        WaitForTurn(body, y_axis)
        WaitForTurn(arm, x_axis)
    end
    return math.abs(pitch - up) < math.rad(8)
end

function script.Shot()
    Move(barrel, z_axis, -kick)
    Move(barrel, z_axis, 0, kick * 20)
end

function script.Killed() return 1 end

VFS.Include("scripts/experimental_aim_gate.lua")(unitID, script)
