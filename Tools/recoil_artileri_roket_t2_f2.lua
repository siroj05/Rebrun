-- Unit script for the Rocket Artillery F2 "257" (experimental, 2026-12-30: blender-assets/rocket-artillery-257, packaged 1:1 by
-- paket_roket_f2.py). Copied to scripts/artileri_roket_t2_f2.lua by Tools/prepare_recoil_live.py. The battery of Faction I keeps
-- artileri_roket_t2.lua. The Blender demo plays this very file (rocket-artillery-257/jadwal.py), so both move alike.
-- It drives with the closed box on its deck. Standing, two arms (lengan) lift the box off, the turntable (meja) turns it to the
-- target, the doors open and the box (pod) tilts to the launch angle; the truck itself does not turn. 12 rockets leave one after
-- another, each takes the cap of its tube along, and the caps come out again one by one at the end of the reload. When it drives, or
-- 4 s after the last target, everything folds up in the opposite order, also while it is under way. Where the rockets land:
-- LuaRules/Gadgets/lintasan_meriam.lua. Wheels and the rocking hull are driven by Unity (gamedata/artileri_roket_t2_f2-rig.lua).
-- Piece space: y up, z forward; turning left is positive, raising the front of a piece is negative.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local lontar = VFS.Include("gamedata/lontar.lua")
local weapon = WeaponDefs[def.weapons[1].weaponDef]
local rad, sin, cos, sqrt, abs, max, min, pi = math.rad, math.sin, math.cos, math.sqrt, math.abs, math.max, math.min, math.pi
-- bidik: in the turntable's axis, so that what the engine measures from there does not move with the box.
local plate, arms, box, eye = piece("meja"), piece("lengan"), piece("pod"), piece("bidik")
local upper, lower = piece("pintu_atas"), piece("pintu_bawah")
local order, count = rig.urutan, #rig.urutan
local tubes, caps, loaded = {}, {}, {}
for i = 1, count do tubes[i], caps[i], loaded[i] = piece("moncong_roket_" .. i), piece("tutup_" .. i), true end
local FPS = 30
local launch, tiltMin, tiltMax = rad(tonumber(weapon.customParams.sudut_tetap)), rad(rig.dongak_min), rad(rig.dongak_max)
local swing, doorUp, doorDown, inside = rad(rig.ayun), rad(rig.pintu[1]), rad(rig.pintu[2]), rig.masuk * 8
local minRange = tonumber(weapon.customParams.jarak_min) or lontar.jarakMin
-- Per joint: highest speed per frame, how fast it gets there and brakes. The lift takes 2 s, the doors .8 s, half a turn 3 s.
local LIFT, TURN, DOOR, TILT = {.65 / FPS, 1.3 / FPS ^ 2}, {rad(75) / FPS, rad(160) / FPS ^ 2}, {1.9 / FPS, 8 / FPS ^ 2}, {rad(40) / FPS, rad(200) / FPS ^ 2}
-- clear: the arms, the pipe between them and the belly are out of the deck's recesses; below it the box stays straight over the
-- hull. doorsAt: from here the lower door has room to swing down.
local clear, doorsAt = .6, .75
-- The engine aims again every half second; every 3 frames keeps the box on a moving target. settle = frames it has to stand still
-- first, so a truck that is held up for a moment does not start to unfold. hold = frames it stays up without a target.
local aimFrames, settle, hold, close = 3, 10, 120, rad(2)
local SHAKE, DAMP, PUSH = (2 * pi * 3) ^ 2, 2 * .35 * 2 * pi * 3, rad(24)      -- the box on its arms: 3 Hz, dies out within a second
local GAP, SLIDE = 14, 10                                                       -- frames between two caps coming out, and for the way of one
local seen, drove, active, opened, filling = -1000, -1000, false, false, false
local lift, yaw, door, tilt, shake = 0, 0, 0, 0, 0
local vLift, vYaw, vDoor, vTilt, vShake = 0, 0, 0, 0, 0
local goalYaw, goalTilt, tube = 0, 0, order[1]

local function around(a) return (a + pi) % (2 * pi) - pi end

local function smooth(v) v = max(0, min(1, v)); return v * v * (3 - 2 * v) end

-- One frame of a move that starts and stops softly: what is left of the way, the speed so far, {highest speed, acceleration}. The
-- speed is the one from which it still stops right at the end, a step less every frame: v + (v - a) + (v - 2a) ... = left.
local function step(left, speed, how)
    local want = min(how[1], (sqrt(how[2] ^ 2 + 8 * how[2] * abs(left)) - how[2]) / 2)
    if left < 0 then want = -want end
    speed = speed + max(-how[2], min(how[2], want - speed))
    if abs(left) <= how[2] and abs(speed) <= 2 * how[2] then return left, 0 end
    return speed, speed
end

local function driving()
    local vx, _, vz = sp.GetUnitVelocity(unitID)
    return vx and vx * vx + vz * vz > .08 ^ 2       -- .3 m/s: pushed a little by a neighbour is not driving
end

-- Direction in which the rockets leave, as the hull sees it: turn of the plate and tilt of the box. They always leave at the launch
-- angle over the horizon, so on a slope the box makes up for the hull. nil: no target, or too close.
local function wanted()
    local tx, _, tz = lontar.target(unitID, 1)
    if not tx then return end
    local x, _, z = sp.GetUnitPosition(unitID)
    local dx, dz = tx - x, tz - z
    local far = sqrt(dx * dx + dz * dz)
    if far < minRange then return end
    local wx, wy, wz = dx / far * cos(launch), sin(launch), dz / far * cos(launch)
    local front, up, right = sp.GetUnitVectors(unitID)
    local function along(axis) return wx * axis[1] + wy * axis[2] + wz * axis[3] end
    return math.atan2(-along(right), along(front)), max(tiltMin, min(tiltMax, math.asin(max(-1, min(1, along(up))))))
end

local function pose()
    Turn(plate, y_axis, yaw)
    Turn(arms, x_axis, -swing * lift - .35 * shake)
    Turn(box, x_axis, swing * lift - tilt - shake)
    Turn(upper, x_axis, -doorUp * door)
    Turn(lower, x_axis, doorDown * door)
end

-- One thread from the first aim order until the box lies on the deck again.
local function work()
    SetSignalMask(0)
    while true do
        local frame, by = sp.GetGameFrame(), nil
        if driving() then drove = frame end
        -- While a salvo lasts the box stays up and on its target, even if the truck is told to go. The engine holds back the rockets
        -- that come due when their tubes point more than 7 degrees beside it (burstControlWhenOutOfArc); they stay in their tubes.
        local salvo = sp.GetUnitWeaponState(unitID, 1, "salvoLeft") > 0
        if salvo then
            local turn, up = wanted()
            if turn then goalYaw, goalTilt = turn, up end
        end
        local fight = salvo or frame - seen < hold and frame - drove >= settle
        local off = around((fight and goalYaw or 0) - yaw)
        if fight and lift < clear then off = 0 end
        opened = fight and (opened or lift >= doorsAt and abs(off) < rad(40))
        local down = not fight and abs(yaw) < close and door < .03 and tilt < close
        by, vLift = step((fight and 1 or down and 0 or clear + .02) - lift, vLift, LIFT)
        lift = lift + by
        by, vYaw = step(off, vYaw, TURN)
        yaw = around(yaw + by)
        by, vDoor = step((opened and 1 or 0) - door, vDoor, DOOR)
        door = max(0, min(1, door + by))
        by, vTilt = step((fight and goalTilt or 0) * smooth((lift - .35) / .65) - tilt, vTilt, TILT)
        tilt = tilt + by
        vShake = vShake - (SHAKE * shake + DAMP * vShake) / FPS
        shake = shake + vShake / FPS
        if abs(shake) + abs(vShake) < 1e-4 then shake, vShake = 0, 0 end
        pose()
        if not fight and lift == 0 and yaw == 0 and door == 0 and tilt == 0 and shake == 0 then break end
        Sleep(33)
    end
    active = false
end

-- The caps of the empty tubes come out one after another; the last one is in place when the reload ends. It waits for the end of the
-- salvo itself: the engine breaks one off when the order to fire at a place is replaced by another.
local function refill()
    SetSignalMask(0)
    repeat Sleep(100) until sp.GetUnitWeaponState(unitID, 1, "salvoLeft") == 0
    local empty = {}
    for _, i in ipairs(order) do if not loaded[i] then empty[#empty + 1] = i end end
    local first = sp.GetUnitWeaponState(unitID, 1, "reloadState") - (#empty - 1) * GAP - SLIDE
    while #empty > 0 do
        local frame, last = sp.GetGameFrame(), 0
        for n, i in ipairs(empty) do
            last = (frame - first - (n - 1) * GAP) / SLIDE
            if last > 0 and not loaded[i] then
                Move(caps[i], z_axis, -inside * (1 - smooth(last)))
                loaded[i] = last >= 1
            end
        end
        if last >= 1 then break end
        Sleep(max(33, (first - frame) * 33))
    end
    filling = false
end

function script.Create() sp.SetUnitWeaponState(unitID, 1, "reaimTime", aimFrames) end

function script.AimFromWeapon() return eye end

function script.QueryWeapon() return tubes[tube] end

function script.AimWeapon()
    local frame = sp.GetGameFrame()
    if driving() then drove = frame end
    if frame - drove < settle then return false end
    local turn, up = wanted()
    if not turn then return false end
    seen, goalYaw, goalTilt = frame, turn, up
    if not active then
        active = true
        StartThread(work)
    end
    return lift > .99 and door > .97 and abs(around(goalYaw - yaw)) < close and abs(goalTilt - tilt) < close
end

function script.Shot()
    for _, i in ipairs(order) do
        if loaded[i] then tube = i; break end
    end
    loaded[tube] = false
    Move(caps[tube], z_axis, -inside)
    vShake = vShake + PUSH
    if not filling then
        filling = true
        StartThread(refill)
    end
end

function script.Killed() return 1 end
