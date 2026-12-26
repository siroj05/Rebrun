-- Unit script for the Heavy Robot F2 "064" (experimental, 2026-12-26: blender-assets/heavy-robot-64, packaged 1:1 by
-- paket_heavy_f2.py). Copied to scripts/robot_heavy_f2.lua by Tools/prepare_recoil_live.py.
-- The legs, and the sway of the upper body while it walks, are played by Unity's RobotGait (gait clip).
-- Three weapons on one torso (badan), which yaws:
--   1 machine gun, right forearm. It picks the target and turns the torso.
--   2 rockets, tubes fixed to the torso: 1-4 almost level, 5-8 steep, those arc over. Passive: they wait until the torso faces
--     their target, and turn it themselves only while the machine gun has nothing in reach.
--   3 shotgun, left forearm. Slave of weapon 1: the same target, once it is near enough. Eight pellets per shot.
-- The barrels run 1.5 m beside the middle of the robot, so each arm turns inwards at its shoulder until the barrel points at the
-- target. Nearer than 6 m an arm cannot turn that far; there the torso helps one gun at a time.
-- Piece space: y up, z forward. Turning left is negative, raising a barrel is negative. A piece turns about y, then x, then z.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local lontar = VFS.Include("gamedata/lontar.lua")
local rad, sin, cos, asin, atan2, exp = math.rad, math.sin, math.cos, math.asin, math.atan2, math.exp
local max, min, abs, sqrt = math.max, math.min, math.abs, math.sqrt
local MG, ROCKETS, SHOTGUN = 1, 2, 3
-- bidik: on the torso's axis, as high as the barrels. tanda: tells RobotGait that the robot aims (steady guns, bent knees).
local torso, eye, sign = piece("badan"), piece("bidik"), piece("tanda")
local torsoSpeed, armSpeed, leanSpeed = rad(tonumber(def.customParams.turret_speed) or 70), rad(90), rad(6)
local pitchMin, pitchMax, inward, lean = rad(rig.min), rad(rig.max), rad(rig.serong), rad(rig.condong)
local near, steepFrom, rocketsFrom = rig.dekat * 8, rig.roket_tegak * 8, rig.roket_dari * 8
-- The engine aims again every half second; every 3 frames keeps the barrels on a moving target. track = how far a barrel may
-- point beside its target when it fires, facing = how far the torso may when a rocket leaves.
local aimFrames, track, facing, hold = 3, rad(4), rad(6), 75
local seen, busy, forward = -1000, false, 0                                -- last aim order, fighting, lean it aims with
local shotAt, rocketAt, shaking = -1000, -1000, false                      -- frames of the last shotgun shot and rocket
local leader, leads = MG, -1000                                            -- the gun the torso helps at close quarters, and since when

local function clamp(v, lo, hi) return max(lo, min(hi, v)) end

local function around(a) return (a + math.pi) % (2 * math.pi) - math.pi end

-- Piece x counts to the robot's right or left, depending on the model file. The machine gun is on its right.
local toRight = sp.GetUnitPiecePosition(unitID, piece("lengan_kanan")) > 0 and 1 or -1

local function newArm(name, side, hang, kick)
    local arm = {side = side, hang = rad(hang), kick = kick * 8, up = 0, seen = -1000, shoulder = piece("lengan_" .. name),
        fore = piece("senjata_" .. name), barrel = piece("laras_" .. name), muzzle = piece("moncong_" .. name),
        elbow = piece("dekat_" .. name)}
    -- shoulder joint beside the torso's axis and in front of it, and how much further out the barrel runs
    local x, _, z = sp.GetUnitPiecePosition(unitID, arm.shoulder)
    arm.x, arm.z = abs(x), z
    arm.out = abs((sp.GetUnitPiecePosition(unitID, arm.muzzle))) - arm.x
    return arm
end
local arms = {[MG] = newArm("kanan", 1, rig.siaga_kanan, rig.hentak_mg), [SHOTGUN] = newArm("kiri", -1, rig.siaga_kiri, rig.hentak_gentel)}
local guns = {MG, SHOTGUN}
for _, n in ipairs(guns) do arms[n].avoid = sp.GetUnitWeaponState(unitID, n, "avoidFlags") end

local tubes, order, turn = {}, rig.urutan, 1
for i in ipairs(rig.tabung) do tubes[i] = piece("roket_" .. i) end
local tube, far = order[1], true                                           -- far: the target is far enough for the steep tubes

-- At once. A turn that is still under way would go on after a Turn without a speed, so it is ended first.
local function set(p, axis, to)
    Turn(p, axis, to, 1000)
    Turn(p, axis, to)
end

local function smooth(v) v = clamp(v, 0, 1); return v * v * (3 - 2 * v) end

local function smoother(v) v = clamp(v, 0, 1); return v * v * v * (v * (6 * v - 15) + 10) end

-- Where the point that weapon n aims at lies, seen from the torso's axis: angle to the right of the robot's nose, and distance.
-- heading is the engine's: from the piece the weapon aims from, and ahead of a moving target.
local function place(n, from, heading)
    local tx, _, tz = lontar.target(unitID, n)
    if not tx then return end
    local wx, _, wz = sp.GetUnitPiecePosDir(unitID, from)
    local x, _, z = sp.GetUnitPiecePosition(unitID, from)
    local reach = sqrt((tx - wx) ^ 2 + (tz - wz) ^ 2)
    local right, front = toRight * x + reach * sin(heading), z + reach * cos(heading)
    return atan2(right, front), sqrt(right * right + front * front)
end

-- How far an arm turns inwards for a target at this distance, and how far the torso has to help it.
local function toeIn(arm, distance)
    local front = distance - arm.z
    local need = front > 0 and atan2(arm.x, front) + asin(min(1, arm.out / sqrt(arm.x ^ 2 + front ^ 2))) or math.pi / 2
    if need <= inward then return need, 0 end
    local beside = arm.x * cos(inward) + arm.z * sin(inward) + arm.out
    return inward, min(rad(45), asin(min(1, beside / distance)) - inward)
end

local function point(arm, distance)
    Turn(arm.shoulder, y_axis, -arm.side * toeIn(arm, distance), armSpeed)
    if not shaking then Turn(arm.fore, x_axis, -arm.up - forward, armSpeed) end
end

-- A target close by: the round starts at the elbow, because the muzzle may be behind the target already, and the ground, which the
-- engine finds in every steep short line, is left out of the line of fire.
local function closeBy(n, on)
    local arm = arms[n]
    if (arm.close or false) == on then return end
    arm.close = on
    sp.SetUnitWeaponState(unitID, n, "avoidFlags", arm.avoid + (on and 64 or 0))
end

-- Close quarters: a burst of the machine gun is not disturbed, the shotgun takes the pause behind it. Neither waits longer than
-- 1.3 s for the other one to shoot.
local function turnOf(frame)
    local soon, other = frame + 10, leader == MG and SHOTGUN or MG
    local function ready(n) return frame - arms[n].seen <= 10 and sp.GetUnitWeaponState(unitID, n, "reloadState") <= soon end
    if sp.GetUnitWeaponState(unitID, MG, "salvoLeft") > 0 and leader == MG or frame - shotAt < 8 then return leader end
    if ready(other) and (not ready(leader) or frame - leads > 40) then leader, leads = other, frame end
    return leader
end

local function relax()
    forward = 0
    Turn(torso, y_axis, 0, torsoSpeed * .6)
    Turn(torso, x_axis, 0, leanSpeed)
    for _, n in ipairs(guns) do
        local arm = arms[n]
        Turn(arm.shoulder, y_axis, 0, armSpeed * .5)
        Turn(arm.fore, x_axis, arm.hang, armSpeed * .5)
    end
end

-- One thread while it fights. The rockets take over the enemy the machine gun is busy with: the torso faces only that one.
-- 2.5 s after the last aim order it goes back to its walking stance.
local function fight()
    SetSignalMask(0)
    while sp.GetGameFrame() - seen < hold do
        local kind, _, enemy = sp.GetUnitWeaponTarget(unitID, MG)
        if kind == 1 then
            local other, _, chased = sp.GetUnitWeaponTarget(unitID, ROCKETS)
            if other ~= 1 or chased ~= enemy then sp.SetUnitTarget(unitID, enemy, false, false, ROCKETS) end
        end
        Sleep(200)
    end
    busy = false
    Turn(sign, x_axis, 0, rad(60))
    relax()
end

-- The kicks of the demo. Shotgun: the barrel is back in a twenty-fifth of a second and slides home in half a second, the torso
-- rears up and the left arm is thrown back. Rocket: the torso nods. The machine gun stays on its target meanwhile.
local function shake()
    SetSignalMask(0)
    local left, right = arms[SHOTGUN], arms[MG]
    while true do
        local frame = sp.GetGameFrame()
        local e, r = (frame - shotAt) / 30, (frame - rocketAt) / 30
        if e > 1 and r > .8 then break end
        local push = e <= 1 and smoother(e / .060) * exp(-max(0, e - .06) * 4.6) * cos(max(0, e - .06) * 8) or 0
        local nod = r <= .8 and rad(1.8) * smoother(r / .05) * exp(-max(0, r - .05) * 5) or 0
        local bow = nod - rad(3.2) * push
        Move(left.barrel, z_axis, e <= 1 and -left.kick * smoother(e / .040) * (1 - smooth((e - .13) / .42)) or 0)
        set(torso, x_axis, forward + bow)
        set(right.fore, x_axis, -right.up - forward - bow)
        set(left.shoulder, x_axis, rad(6.5) * push)
        set(left.fore, x_axis, -left.up - forward - nod - rad(9.45) * push)
        Sleep(33)
    end
    Move(left.barrel, z_axis, 0)
    set(left.shoulder, x_axis, 0)
    shaking = false
end

local function startShake()
    if shaking then return end
    shaking = true
    StartThread(shake)
end

function script.Create()
    for i, up in ipairs(rig.tabung) do Turn(tubes[i], x_axis, -rad(up)) end
    for n = 1, #def.weapons do sp.SetUnitWeaponState(unitID, n, "reaimTime", aimFrames) end
    for _, n in ipairs(guns) do Turn(arms[n].fore, x_axis, arms[n].hang) end
end

function script.AimFromWeapon(n) return n == ROCKETS and eye or arms[n].elbow end

function script.QueryWeapon(n)
    if n == ROCKETS then return tubes[tube] end
    return arms[n].short and arms[n].elbow or arms[n].muzzle
end

function script.AimWeapon(n, heading, pitch)
    local frame = sp.GetGameFrame()
    local angle, distance = place(n, n == ROCKETS and eye or arms[n].elbow, heading)
    if not angle then return false end
    seen = frame
    if not busy then
        busy, forward = true, lean
        StartThread(fight)
        Turn(sign, x_axis, rad(30), rad(100))
    end
    if not shaking then Turn(torso, x_axis, forward, leanSpeed) end
    local _, y = sp.UnitScript.GetPieceRotation(torso)
    if n == ROCKETS then
        far = distance >= steepFrom
        if frame - arms[MG].seen > 45 then
            Turn(torso, y_axis, angle, torsoSpeed)
            for _, gun in ipairs(guns) do
                arms[gun].up = 0
                point(arms[gun], distance)
            end
        end
        return distance >= rocketsFrom and abs(around(y - angle)) < facing
    end
    local arm = arms[n]
    arm.seen, arm.up, arm.short = frame, clamp(pitch, pitchMin, pitchMax), distance < near
    closeBy(n, distance < 2 * near)
    if n == MG then
        local gun = arms[turnOf(frame)]
        local _, help = toeIn(gun, distance)
        Turn(torso, y_axis, angle - gun.side * help, torsoSpeed)
        local left = arms[SHOTGUN]
        if frame - left.seen > 10 then
            left.up = arm.up
            point(left, distance)
        end
    end
    point(arm, distance)
    local tilt = sp.UnitScript.GetPieceRotation(torso) + sp.UnitScript.GetPieceRotation(arm.fore)
    local _, toe = sp.UnitScript.GetPieceRotation(arm.shoulder)
    return abs(around(y + toe - heading)) < track and (shaking or abs(around(tilt + arm.up)) < track) and abs(pitch - arm.up) < rad(8)
end

-- The target may have changed since the last aim order: look where the barrel points now.
function script.BlockShot(n)
    if n == ROCKETS then return false end
    local tx, _, tz = lontar.target(unitID, n)
    if not tx then return true end
    local x, _, z, dx, _, dz = sp.GetUnitPiecePosDir(unitID, arms[n].elbow)
    return abs(around(atan2(dx, dz) - atan2(tx - x, tz - z))) > 2.5 * track
end

-- Once per round. All pellets of the shotgun leave in the same frame.
function script.Shot(n)
    local frame = sp.GetGameFrame()
    if n == ROCKETS then
        for _ = 1, #order do
            turn = turn % #order + 1
            tube = order[turn]
            if far or rig.tabung[tube] < 45 then break end
        end
        rocketAt = frame
        startShake()
    elseif n == SHOTGUN then
        if shotAt == frame then return end
        shotAt = frame
        startShake()
    else
        local arm = arms[MG]
        Move(arm.barrel, z_axis, -arm.kick)
        Move(arm.barrel, z_axis, 0, arm.kick * 12)
        if not shaking then
            set(arm.fore, x_axis, -arm.up - forward - rad(.6))
            Turn(arm.fore, x_axis, -arm.up - forward, rad(9))
        end
    end
end

function script.Killed() return 1 end
