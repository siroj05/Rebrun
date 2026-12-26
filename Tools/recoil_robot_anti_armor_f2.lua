-- Unit script for the Anti-Armour Mech F2 "140" (experimental, 2026-12-26: blender-assets/anti-armor-140, packaged 1:1 by
-- paket_anti_armor_f2.py). Copied to scripts/robot_anti_armor_f2.lua by Tools/prepare_recoil_live.py.
-- The legs, and the sway of the upper body while it walks, are played by Unity's RobotGait (gait clip).
-- One weapon: eight homing rockets in two pods on a torso that yaws. The lens on its chest has to hold a target for rig.kunci
-- seconds before they leave, one after another. That counts during the last part of the reload too, so a robot that keeps its
-- target fires once per reload. Unity draws the lock from the empty piece kunci: it is carried to the target and turned, 0 to 90
-- degrees.
-- A rocket that leaves takes the cap of its tube with it (tutup_* goes far inside); the caps come out again at the end of the
-- reload. Rockets that were held back because the target died stay in their tubes: only the others have to be reloaded.
-- Piece space: y up, z forward. Turning left is negative, raising a pod is negative. A piece turns about y, then x, then z.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local lontar = VFS.Include("gamedata/lontar.lua")
local rad, sin, cos, exp, sqrt, max, min, abs = math.rad, math.sin, math.cos, math.exp, math.sqrt, math.max, math.min, math.abs
-- bidik: on the torso's axis, as high as the tubes. tanda: tells RobotGait that the robot aims (steady pods).
local torso, eye, sign, spot = piece("badan"), piece("bidik"), piece("tanda"), piece("kunci")
local pods = {piece("peluncur_kanan"), piece("peluncur_kiri")}
local tubes, caps, loaded, order, count = {}, {}, {}, rig.urutan, #rig.urutan
for i = 1, count do tubes[i], caps[i], loaded[i] = piece("roket_" .. i), piece("tutup_" .. i), true end
local FPS = 30
local pitchMin, pitchMax, lift, kick, inside = rad(rig.min), rad(rig.max), rig.angkat * 8, rig.hentak * 8, rig.masuk * 8
local torsoFast, podFast = rad(tonumber(def.customParams.turret_speed) or 60) / FPS, rad(40) / FPS      -- per frame
local torsoGain, podGain = rad(240) / FPS ^ 2, rad(200) / FPS ^ 2                                      -- soft start and stop
-- The engine aims again every half second; every 3 frames keeps the torso on a moving target. facing = how far it may be beside
-- the target when the lens holds it and a salvo starts.
local aimFrames, hold, facing = 3, 75, rad(6)
local need, reload = math.floor(rig.kunci * FPS + .5), WeaponDefs[def.weapons[1].weaponDef].reload * FPS
local GAP, SLIDE = 9, 14                                   -- frames between two caps coming out, and for the way of one
local seen, active, armed = -1000, false, false            -- last aim order, the thread runs, the robot aims
local yaw, turning, up, rising, goalYaw, goalUp = 0, 0, 0, 0, 0, 0
local held, shown, prey, preyX, preyZ = 0, 0, nil, 0, 0    -- frames the lens has held its target, how that shows (0..1), the target
local tube, began, shotAt = order[1], 0, {-1000, -1000}    -- next tube, frame the salvo started, last rocket of the right and left pod
local spotX, spotY, spotZ                                  -- where kunci rests

local function around(a) return (a + math.pi) % (2 * math.pi) - math.pi end

local function smooth(v) v = max(0, min(1, v)); return v * v * (3 - 2 * v) end

local function smoother(v) v = max(0, min(1, v)); return v * v * v * (v * (6 * v - 15) + 10) end

-- One frame of a turn that starts and stops softly: what is left of the way, the speed so far, the highest speed, the acceleration.
local function step(left, speed, most, gain)
    local want = min(most, sqrt(2 * gain * abs(left)))
    if left < 0 then want = -want end
    speed = speed + max(-gain, min(gain, want - speed))
    if abs(left) <= gain and abs(speed) <= 2 * gain then return left, 0 end
    return speed, speed
end

-- After a rocket: how far its pod is back (0..1), and how far the body is pushed (0..1), which rocks after it.
local function jolt(side, frame)
    local e = (frame - shotAt[side]) / FPS
    if e > 1.2 then return 0, 0 end
    return smoother(e / .035) * (1 - smooth((e - .05) / .26)), smoother(e / .055) * exp(-max(0, e - .055) * 5) * cos(max(0, e - .055) * 8.5)
end

local function pose(frame)
    local back, push = {}, {}
    for side = 1, 2 do back[side], push[side] = jolt(side, frame) end
    local both, apart = push[1] + push[2], push[2] - push[1]
    Turn(torso, y_axis, yaw - rad(1.1) * apart)
    Turn(torso, x_axis, -rad(1.8) * both)
    Turn(torso, z_axis, -rad(.9) * apart)
    Move(torso, y_axis, lift * smooth((abs(yaw) - rad(3)) / rad(20)))
    for side, pod in ipairs(pods) do
        local pitch = up + rad(.9) * push[side]
        Turn(pod, x_axis, -pitch)
        Move(pod, z_axis, -kick * back[side] * cos(pitch))
        Move(pod, y_axis, -kick * back[side] * sin(pitch))
    end
    return both == 0 and apart == 0
end

local function aligned() return abs(around(goalYaw - yaw)) < facing and abs(goalUp - up) < facing end

-- Is the weapon still at the target that the lens holds?
local function same()
    local kind, _, what = sp.GetUnitWeaponTarget(unitID, 1)
    if kind == 1 then return prey == what, what, 0, 0 end
    if kind == 2 and what then return prey == "ground" and abs(what[1] - preyX) + abs(what[3] - preyZ) < 8, "ground", what[1], what[3] end
    return false
end

local function lens(frame)
    local kept, what, x, z = same()
    if not kept then held, prey, preyX, preyZ = 0, what, x or 0, z or 0 end
    if sp.GetUnitWeaponState(unitID, 1, "salvoLeft") == 0 then
        local left = sp.GetUnitWeaponState(unitID, 1, "reloadState") - frame
        if prey and frame - seen <= 10 and left <= need and aligned() then held = min(need, held + 1)
        elseif left > need or not prey then held = 0 end
    end
    local was = shown
    shown = max(held / need, shown - .1)
    if shown == 0 and was == 0 then return end
    local tx, ty, tz = lontar.target(unitID, 1)
    if shown == 0 then
        for axis = 1, 3 do Move(spot, axis, 0) end
    elseif tx then
        local x0, y0, z0 = sp.GetUnitPosition(unitID)
        local front, top, right = sp.GetUnitVectors(unitID)
        local dx, dy, dz = tx - x0, ty - y0, tz - z0
        Move(spot, x_axis, spotX - (dx * right[1] + dy * right[2] + dz * right[3]))
        Move(spot, y_axis, dx * top[1] + dy * top[2] + dz * top[3] - spotY)
        Move(spot, z_axis, dx * front[1] + dy * front[2] + dz * front[3] - spotZ)
    end
    Turn(spot, x_axis, rad(90) * shown)
end

-- One thread from the first aim order until the robot stands at rest again, 2.5 s after the last one.
local function work()
    SetSignalMask(0)
    while true do
        local frame = sp.GetGameFrame()
        local fight = frame - seen < hold
        if fight ~= armed then
            armed = fight
            Turn(sign, x_axis, fight and rad(30) or 0, rad(fight and 100 or 60))
        end
        if not fight then goalYaw, goalUp = 0, 0 end
        local by
        by, turning = step(around(goalYaw - yaw), turning, torsoFast, torsoGain)
        yaw = around(yaw + by)
        by, rising = step(goalUp - up, rising, podFast, podGain)
        up = up + by
        local still = pose(frame)
        lens(frame)
        if still and not fight and yaw == 0 and up == 0 and shown == 0 then break end
        Sleep(33)
    end
    active = false
end

-- The caps of the empty tubes come out one after another; the last one is in place when the reload ends.
local function refill()
    SetSignalMask(0)
    local empty = {}
    for _, i in ipairs(order) do if not loaded[i] then empty[#empty + 1] = i end end
    local first = sp.GetUnitWeaponState(unitID, 1, "reloadState") - (#empty - 1) * GAP - SLIDE
    while #empty > 0 do
        local frame = sp.GetGameFrame()
        local last = 0
        for n, i in ipairs(empty) do
            last = (frame - first - (n - 1) * GAP) / SLIDE
            if last > 0 and not loaded[i] then
                Move(caps[i], z_axis, -inside * (1 - smoother(last)))
                loaded[i] = last >= 1
            end
        end
        if last >= 1 then break end
        Sleep(max(33, (first - frame) * 33))
    end
    tube = order[1]
end

function script.Create()
    spotX, spotY, spotZ = sp.GetUnitPiecePosition(unitID, spot)
    sp.SetUnitWeaponState(unitID, 1, "reaimTime", aimFrames)
end

-- It goes for big units first: the engine picks the enemy with the lowest value, and this multiplies it. Fast cars, buildings and
-- infantry are left to others as long as there is something heavy in reach.
local LEAVE = {berat = 1, kendaraan = 5, bangunan = 8}
function script.TargetWeight(_, enemy)
    return LEAVE[Game.armorTypes[UnitDefs[sp.GetUnitDefID(enemy)].armorType]] or 12
end

function script.AimFromWeapon() return eye end

function script.QueryWeapon() return tubes[tube] end

function script.AimWeapon(_, heading, pitch)
    seen, goalYaw, goalUp = sp.GetGameFrame(), around(heading), max(pitchMin, min(pitchMax, pitch))
    if not active then
        active = true
        StartThread(work)
    end
    return held >= need and aligned()
end

function script.BlockShot() return held < need or not same() end

function script.FireWeapon() began = sp.GetGameFrame() end

function script.Shot()
    for _, i in ipairs(order) do
        if loaded[i] then tube = i; break end
    end
    loaded[tube] = false
    Move(caps[tube], z_axis, -inside)
    shotAt[tube <= count / 2 and 1 or 2] = sp.GetGameFrame()
end

function script.EndBurst()
    local gone = 0
    for i = 1, count do if not loaded[i] then gone = gone + 1 end end
    held = 0
    if gone < count then sp.SetUnitWeaponState(unitID, 1, "reloadState", math.ceil(began + reload * gone / count)) end
    StartThread(refill)
end

function script.Killed() return 1 end
