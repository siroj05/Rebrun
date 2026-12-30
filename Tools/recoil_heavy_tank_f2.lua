-- Unit script for the Heavy Tank F2 "400" (experimental, 2026-12-27: blender-assets/heavy-tank-400, packaged 1:1 by
-- paket_tank_berat_f2.py). Copied to scripts/heavy_tank_f2.lua by Tools/prepare_recoil_live.py.
-- No turret: the stopped hull turns until the barrel's line goes through the target, the railgun (senapan) only pitches. The slug
-- leaves straight along the barrel. While it drives, the gun fires when the target happens to be straight ahead. Unity moves the tracks, slides the barrel back and
-- nods the hull (gamedata/heavy_tank_f2-rig.lua).
-- The capacitors charge for 1.5 s before every shot, in the last part of the reload, so the shots stay one reload apart. The
-- charge is the turn of the empty piece daya (0 to 90 degrees); Unity lights the coils of the gun with it. daya also stands on
-- the gun's axis: the engine reads the place of a piece with a mesh from the mesh's first corner. What the slug does on its way
-- is in recoil_tembus.lua.
-- Piece space: y up, z forward; raising the gun is negative.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local gun, muzzle, power = piece("senapan"), piece("moncong"), piece("daya")
local rad, max, min, abs, sqrt = math.rad, math.max, math.min, math.abs, math.sqrt
local gunSpeed, pitchMin, pitchMax, full = rad(30), rad(rig.min), rad(rig.max), rad(90)
local range, near = WeaponDefs[def.weapons[1].weaponDef].range, rig.dekat * 8
-- Headings: 65536 units to a full turn. The hull starts and stops turning softly (160 degrees/s2), so its last degree is slow.
local fullTurn, degree = 65536, 65536 / 360
local turnMax, turnAcc = def.turnRate, 160 * degree / 900
-- The engine aims again every half second; every 3 frames keeps the gun on a moving target. steady, track = how far the barrel
-- may point beside the target when the shot leaves, standing (the hull waits until it is there) and driving. slope = beyond the
-- gun's own pitch. swing = how fast the hull may still turn beside its target then (heading units per frame): Unity draws the hull a few
-- frames later, so a shot out of the turn would leave 3 degrees beside the drawn barrel.
-- charge = frames from empty to full, hold = frames it stays charged without an aim order.
local aimFrames, steady, track, slope, swing = 3, rad(.6), rad(2.5), rad(20), .12 * degree
local charge, hold = math.ceil(rig.isi * 30), 75
local seen, busy, charging, tucked, turning, calm = -1000, false, false, false, false, true

local function clamp(v, lo, hi) return max(lo, min(hi, v)) end

local function wrap(v) return (v + fullTurn / 2) % fullTurn - fullTurn / 2 end

-- At once. A turn that is still under way would go on after a Turn without a speed, so it is ended first.
local function set(p, axis, to)
    Turn(p, axis, to, 1000)
    Turn(p, axis, to)
end

local function moving()
    local vx, _, vz = sp.GetUnitVelocity(unitID)
    return vx and vx * vx + vz * vz > .02 ^ 2
end

-- Distance to the target; how far the hull has to turn (heading units) and the angle that is left (radians) until the target lies in the
-- upright plane of the gun, which only pitches; its pitch there. nil without a target. All in the hull's own frame: on a slope the
-- gun, 4.8 m up, leans a metre to the side. Turning moves the gun as well, the more the nearer the target: pace makes up for it.
local function wanted()
    local tx, ty, tz = GG.TembusBidik(unitID, 1)
    if not tx then return end
    local x, _, z = sp.GetUnitPosition(unitID)
    local gx, gy, gz = sp.GetUnitPiecePosDir(unitID, power)
    local front, up, right = sp.GetUnitVectors(unitID)
    local lx, ly, lz = tx - gx, ty - gy, tz - gz
    local function along(axis) return lx * axis[1] + ly * axis[2] + lz * axis[3] end
    local distance = sqrt((tx - x) ^ 2 + (tz - z) ^ 2)
    local left = math.atan2(-along(right), along(front))
    local pace = clamp(sqrt(lx * lx + lz * lz) / max(distance, 1), .2, 1)
    return distance, left * pace * fullTurn / (2 * math.pi), left, math.asin(clamp(along(up) / max(sqrt(lx * lx + ly * ly + lz * lz), 1), -1, 1))
end

local function turnToTarget()
    local last, speed, before = sp.GetUnitHeading(unitID), 0, nil
    while true do
        Sleep(33)
        local heading, off = sp.GetUnitHeading(unitID), nil
        turning = false
        if heading == last and not moving() and not sp.GetUnitIsStunned(unitID)
                and sp.GetUnitCurrentCommand(unitID) ~= CMD.MOVE then
            local distance, turn = wanted()
            if distance and distance <= range then off = turn end
        end
        local to = off and heading + off
        if off then
            turning = true
            -- as fast as it can still brake, plus the speed at which the target itself moves round the tank
            local drift = before and wrap(to - before) or 0
            if abs(drift) > turnMax then drift = 0 end                          -- another target
            local want = clamp(drift + (off < 0 and -1 or 1) * sqrt(1.6 * turnAcc * abs(off)), -turnMax, turnMax)
            speed = clamp(want, speed - turnAcc, speed + turnAcc)
            if abs(off) <= abs(drift) + turnAcc and abs(speed) <= abs(drift) + 2 * turnAcc then speed = clamp(off, -turnMax, turnMax) end
            calm = abs(speed - drift) < swing
            local step = math.floor(speed + .5)
            if step ~= 0 then
                heading = wrap(heading + step)
                local _, up = sp.GetUnitVectors(unitID)
                sp.SetUnitHeadingAndUpDir(unitID, heading, up[1], up[2], up[3])
            end
        else
            speed = 0
        end
        before, last = to, heading
    end
end

-- One thread while it fights. 2.5 s after the last aim order the charge runs down and the gun goes level.
local function rest()
    SetSignalMask(0)
    while sp.GetGameFrame() - seen < hold do Sleep(200) end
    busy, charging, tucked = false, false, false
    Turn(power, x_axis, 0, full)
    Turn(gun, x_axis, 0, gunSpeed * .5)
end

function script.Create()
    sp.SetUnitWeaponState(unitID, 1, "reaimTime", aimFrames)
    StartThread(turnToTarget)
end

function script.AimFromWeapon() return gun end

-- A target that the barrel cannot point at (nearer than the muzzle, or too low) gets the slug from the gun's axis: from there its
-- line stays closest to the barrel.
function script.QueryWeapon() return tucked and power or muzzle end

function script.AimWeapon()
    local frame = sp.GetGameFrame()
    seen = frame
    if not busy then
        busy = true
        StartThread(rest)
    end
    if not charging and sp.GetUnitWeaponState(unitID, 1, "reloadState") - frame <= charge + aimFrames then
        charging = true
        Turn(power, x_axis, full, full * 30 / charge)
    end
    local distance, _, left, pitch = wanted()
    if not distance then return false end
    local up = clamp(pitch, pitchMin, pitchMax)
    tucked = distance < near or abs(pitch - up) > track
    Turn(gun, x_axis, -up, gunSpeed)
    local at = -sp.UnitScript.GetPieceRotation(gun)
    at = (at + math.pi) % (2 * math.pi) - math.pi
    return charging and sp.UnitScript.GetPieceRotation(power) > full * .99
        and abs(left) < (turning and steady or track) and (calm or not turning) and abs(at - up) < track and (distance < near * 2 or abs(pitch - up) < slope)
end

function script.Shot()
    charging = false
    set(power, x_axis, 0)
end

function script.Killed() return 1 end
