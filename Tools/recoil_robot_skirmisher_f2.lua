-- Unit script for the Railgun Skirmisher F2 (experimental, 2026-12-25: blender-assets/skirmisher-railgun-f2, packaged 1:1 by
-- paket_skirmisher_f2.py). Copied to scripts/robot_skirmisher_f2.lua by Tools/prepare_recoil_live.py.
-- The legs, and the sway of the upper body while it walks, are played by Unity's RobotGait (gait clip).
-- One railgun on the shoulder: the torso (badan) yaws and leans, the gun (senapan) pitches, the barrel (laras) jumps back. The
-- capacitors charge for 0.9 s before every shot, in the last part of the reload, so the shots stay one reload apart. The charge
-- is the turn of the empty piece daya (0 to 90 degrees); Unity lights the slots of the gun with it.
-- Piece space: y up, z forward. Turning left is negative, raising the gun is negative. The engine turns a piece about y, then x,
-- then z.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local lontar = VFS.Include("gamedata/lontar.lua")
local torso, gun, barrel, muzzle = piece("badan"), piece("senapan"), piece("laras"), piece("moncong")
-- bidik: on the barrel line under the gun's axis. tanda: tells RobotGait that the robot aims (steady gun, bent knees).
local eye, sign, power = piece("bidik"), piece("tanda"), piece("daya")
local arms = {{piece("lengan_kanan"), 1, rig.lengan_kanan}, {piece("lengan_kiri"), -1, rig.lengan_kiri}}
local rad, sin, cos, exp, max, min, abs = math.rad, math.sin, math.cos, math.exp, math.max, math.min, math.abs
local torsoSpeed, gunSpeed, leanSpeed = rad(tonumber(def.customParams.turret_speed) or 120), rad(60), rad(6)
local pitchMin, pitchMax, lean, leanMost = rad(rig.min), rad(rig.max), rad(rig.condong), rad(rig.condong_dekat)
local idle, carry, kick, near, full = rad(rig.siaga), rad(rig.jalan), rig.hentak * 8, rig.dekat * 8, rad(90)
-- The engine aims again every half second; every 3 frames keeps the gun on a moving target. track = how far the barrel may
-- point beside the target when the shot leaves. charge = frames from empty to full.
local aimFrames, track, charge, hold = 3, rad(2.5), math.ceil(rig.isi * 30), 75
local seen, busy, charging, running, close = -1000, false, false, false, false
local shotAt, up, forward = -1000, idle, 0                                 -- frame of the last shot, pitch and lean it aims with
local avoid = sp.GetUnitWeaponState(unitID, 1, "avoidFlags")

local function clamp(v, lo, hi) return max(lo, min(hi, v)) end

local function apart(a, b) return abs((a - b + math.pi) % (2 * math.pi) - math.pi) end

-- At once. A turn that is still under way would go on after a Turn without a speed, so it is ended first.
local function set(p, axis, to)
    Turn(p, axis, to, 1000)
    Turn(p, axis, to)
end

local function smooth(v) v = clamp(v, 0, 1); return v * v * (3 - 2 * v) end

local function smoother(v) v = clamp(v, 0, 1); return v * v * v * (v * (6 * v - 15) + 10) end

-- An arm swung forward by swing after it is spread to its side by out (degrees). speed nil = at once.
local function pose(arm, swing, out, speed)
    local s, c, o, q = sin(-rad(swing)), cos(rad(swing)), sin(arm[2] * rad(out)), cos(rad(out))
    local x, y, z = math.asin(q * s), math.atan2(o * s, c), math.atan2(o, q * c)
    local px, py, pz = sp.UnitScript.GetPieceRotation(arm[1])
    local time = speed and max(apart(x, px), apart(y, py), apart(z, pz)) / speed      -- all three arrive together
    for axis, to in ipairs({x, y, z}) do
        local from = axis == 1 and px or axis == 2 and py or pz
        if not time then set(arm[1], axis, to)
        elseif time > .01 and apart(to, from) > 1e-4 then Turn(arm[1], axis, to, apart(to, from) / time) end
    end
end

local function relax()
    up, forward = running and carry or idle, 0
    Turn(torso, y_axis, 0, torsoSpeed * .6)
    Turn(torso, x_axis, 0, leanSpeed)
    Turn(gun, x_axis, -up, gunSpeed * .5)
    for _, arm in ipairs(arms) do pose(arm, 0, 0, rad(50)) end
end

-- One thread while it fights. 2.5 s after the last aim order the charge runs down and it goes back to its walking stance.
local function rest()
    SetSignalMask(0)
    while sp.GetGameFrame() - seen < hold do Sleep(200) end
    busy, charging = false, false
    Turn(sign, x_axis, 0, rad(60))
    Turn(power, x_axis, 0, full)
    relax()
end

-- The kick of the demo: the barrel is back in a thirtieth of a second and slides home in 1.2 s, body and gun rock after it.
local function recoil()
    SetSignalMask(0)
    local at = shotAt
    while shotAt == at do
        local t = (sp.GetGameFrame() - at) / 30
        if t > 1.3 then break end
        local slide = smoother(t / .035) * (1 - smooth((t - .10) / 1.15))
        local rock = smoother(t / .060) * exp(-max(0, t - .06) * 4.2) * cos(max(0, t - .06) * 8.5)
        Move(barrel, z_axis, -kick * slide)
        set(torso, x_axis, forward - rad(4.2) * rock)
        set(gun, x_axis, -up - forward - rad(4) * rock)
        if busy then
            pose(arms[1], arms[1][3][1] - 9 * rock, arms[1][3][2])
            pose(arms[2], arms[2][3][1] - 11 * rock, arms[2][3][2])
        end
        Sleep(33)
    end
    if shotAt == at then
        shotAt = -1000
        Move(barrel, z_axis, 0)
    end
end

-- A target close by: the ground, which the engine finds in every steep short line, is left out of the line of fire.
local function closeBy(on)
    if close == on then return end
    close = on
    sp.SetUnitWeaponState(unitID, 1, "avoidFlags", avoid + (on and 64 or 0))
end

function script.Create()
    sp.SetUnitWeaponState(unitID, 1, "reaimTime", aimFrames)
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

function script.QueryWeapon() return muzzle end

function script.AimWeapon(_, heading, pitch)
    local frame = sp.GetGameFrame()
    seen = frame
    if not busy then
        busy = true
        StartThread(rest)
        Turn(sign, x_axis, rad(30), rad(100))
        for _, arm in ipairs(arms) do pose(arm, arm[3][1], arm[3][2], rad(65)) end
    end
    if not charging and sp.GetUnitWeaponState(unitID, 1, "reloadState") - frame <= charge + aimFrames then
        charging = true
        Turn(power, x_axis, full, full * 30 / charge)
    end
    local tx, _, tz = lontar.target(unitID, 1)
    if tx then
        local x, _, z = sp.GetUnitPosition(unitID)
        closeBy((tx - x) ^ 2 + (tz - z) ^ 2 < near * near)
    end
    -- lower than the gun can point, the body leans a little further
    forward = clamp(pitchMin - pitch, lean, leanMost)
    up = clamp(pitch, pitchMin - forward, pitchMax - forward)
    local _, y = sp.UnitScript.GetPieceRotation(torso)
    local x = sp.UnitScript.GetPieceRotation(gun)
    Turn(torso, y_axis, heading, torsoSpeed)
    if shotAt < 0 then                                                      -- or the kick moves them
        Turn(torso, x_axis, forward, leanSpeed)
        Turn(gun, x_axis, -up - forward, gunSpeed)
    end
    return charging and sp.UnitScript.GetPieceRotation(power) > full * .99 and apart(y, heading) < track
        and apart(x, -up - forward) < track and (close or abs(pitch - up) < track)
end

function script.Shot()
    charging, shotAt = false, sp.GetGameFrame()
    set(power, x_axis, 0)
    StartThread(recoil)
end

function script.Killed() return 1 end
