-- Unit script for the Anti-Swarm Robot F2 "228" (experimental, 2026-12-25: blender-assets/anti-swarm-228, packaged 1:1 by
-- paket_anti_swarm_f2.py). Copied to scripts/robot_anti_swarm_f2.lua by Tools/prepare_recoil_live.py.
-- The legs, and the sway of torso and gun while it runs, are played by Unity's RobotGait (gait clip).
-- One weapon, a four-barrel machine gun that never pauses: the torso (badan) yaws, both arms and the gun are one piece
-- (senapan) that pitches at the shoulders, the barrels (laras) spin as long as it fires. In the neutral pose of the model the
-- gun points ahead and the box looks 10 degrees to its right; at ease the script turns the box straight, as in the demo.
-- Axes are Recoil piece space: y up, z forward. Turning left is negative.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local lontar = VFS.Include("gamedata/lontar.lua")
local torso, gun, barrels, muzzle = piece("badan"), piece("senapan"), piece("laras"), piece("moncong")
-- bidik: on the barrel line under the shoulders. moncong_dekat: on that line inside the body, for a target nearer than the
-- long barrel reaches. tanda: tells RobotGait that the robot aims (steady gun, bent knees).
local eye, nearMuzzle, sign = piece("bidik"), piece("moncong_dekat"), piece("tanda")
local torsoSpeed, gunSpeed = math.rad(tonumber(def.customParams.turret_speed) or 150), math.rad(90)
local pitchMin, pitchMax = math.rad(rig.min), math.rad(rig.max)
local ease, idle, carry = -math.rad(rig.badan), math.rad(rig.siaga), math.rad(rig.lari)     -- torso yaw, gun pitch standing and running
local spin, kick, near = math.rad(rig.putaran), rig.hentak * 8, rig.dekat * 8
local lean, leanRun = math.rad(rig.condong), math.rad(rig.condong_lari)     -- the body leans into the recoil while it aims
-- The engine aims again every half second; every 3 frames keeps the gun on a moving target. A correction smaller than track
-- does not interrupt the fire. ready = frames the barrels turn before the first round.
local aimFrames, track, ready = 3, math.rad(5), 10
local seen, spun, busy, turning, running, close = -1000, 0, false, false, false, false
local avoid = sp.GetUnitWeaponState(unitID, 1, "avoidFlags")

local function clamp(v, lo, hi) return math.max(lo, math.min(hi, v)) end

local function apart(a, b) return math.abs((a - b + math.pi) % (2 * math.pi) - math.pi) end

local function relax()
    Turn(torso, y_axis, ease, torsoSpeed * .7)
    Turn(torso, x_axis, 0, math.rad(6))
    Turn(gun, x_axis, -(running and carry or idle), gunSpeed * .5)
end

-- One thread while it fights: the barrels run down half a second after the last aim order, and it goes back to its walking
-- stance after 2.5 s.
local function rest()
    SetSignalMask(0)
    while sp.GetGameFrame() - seen < 75 do
        if turning and sp.GetGameFrame() - seen > 15 then
            turning = false
            StopSpin(barrels, z_axis, spin / 37)
        end
        Sleep(200)
    end
    busy = false
    Turn(sign, x_axis, 0, math.rad(60))
    relax()
end

-- A target close by: rounds start inside the body, and the ground (which the engine finds in every steep short line) is left
-- out of the line of fire.
local function closeBy(on)
    if close == on then return end
    close = on
    sp.SetUnitWeaponState(unitID, 1, "avoidFlags", avoid + (on and 64 or 0))
end

function script.Create()
    sp.SetUnitWeaponState(unitID, 1, "reaimTime", aimFrames)
    Turn(torso, y_axis, ease)
    Turn(gun, x_axis, -idle)
end

function script.StartMoving()
    running = true
    if not busy then relax() end
end

function script.StopMoving()
    running = false
    if not busy then relax() end
end

function script.AimFromWeapon() return eye end

function script.QueryWeapon() return close and nearMuzzle or muzzle end

function script.AimWeapon(_, heading, pitch)
    Signal(1)
    SetSignalMask(1)
    local frame = sp.GetGameFrame()
    seen = frame
    if not busy then
        busy = true
        StartThread(rest)
        Turn(sign, x_axis, math.rad(30), math.rad(100))
    end
    if not turning then
        turning, spun = true, frame
        Spin(barrels, z_axis, spin, spin / 15)
    end
    local tx, _, tz = lontar.target(unitID, 1)
    if tx then
        local x, _, z = sp.GetUnitPosition(unitID)
        closeBy((tx - x) ^ 2 + (tz - z) ^ 2 < near * near)
    end
    local up, forward = clamp(pitch, pitchMin, pitchMax), running and leanRun or lean
    local x = sp.UnitScript.GetPieceRotation(gun)
    local _, y = sp.UnitScript.GetPieceRotation(torso)
    Turn(torso, y_axis, heading, torsoSpeed)
    Turn(torso, x_axis, forward, math.rad(6))
    Turn(gun, x_axis, -up - forward, gunSpeed)
    if apart(y, heading) > track or apart(x, -up - forward) > track then
        WaitForTurn(torso, y_axis)
        WaitForTurn(gun, x_axis)
    end
    return frame - spun >= ready and math.abs(pitch - up) < math.rad(8)
end

function script.Shot()
    Move(barrels, z_axis, -kick)
    Move(barrels, z_axis, 0, kick * 20)
end

function script.Killed() return 1 end

VFS.Include("scripts/experimental_aim_gate.lua")(unitID, script)
