-- Unit script for the Medium Artillery F2 "141" and the Light Artillery F2 "155" (experimental, 2026-12-23: blender-assets/
-- medium-artillery-141 and light-artillery-155). Copied to scripts/artileri_f2.lua by Tools/prepare_recoil_live.py. Tracks,
-- wheels and the barrel kick are driven by Unity (gamedata/<unit>-rig.lua).
-- No turret: the howitzer sits in a slot of the hull, so the stopped hull turns until it faces the target, the same rule
-- as artillery without a turret in unit_fraksi1.lua. On the 141 putar_meriam takes out the last 3 degrees; the 155 has no
-- such piece, its barrel only goes up and down (user 2026-12-23: "dia cuma bisa elevasi naik turun bukan bisa copot sama
-- badan"), so there the hull lines up to half a degree. elevasi_utama lifts the barrel to the angle the shell leaves at.
-- Fires only while standing still. The roof sight (optik) looks at the target.
-- Weapon 2 onwards (only with rig.mg, the 155): machine guns in balls on the hull front and sides. They are independent of the
-- howitzer and of each other, also fire while driving, and go for the enemy nearest their own muzzle (recoil_smg_terdekat.lua).
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local lontar = VFS.Include("gamedata/lontar.lua")
local mount = sp.GetUnitPieceMap(unitID).putar_meriam and piece("putar_meriam")
local gun, sight, muzzle = piece("elevasi_utama"), piece("optik"), piece("moncong")
local yawSpeed, pitchSpeed, sightSpeed = math.rad(40), math.rad(60), math.rad(120)
local yawMax, pitchRest = math.rad(mount and rig.samping or .5), math.rad(rig.diam)
local pitchMin, pitchMax = math.rad(rig.min), math.rad(rig.max)
local fullTurn = 65536
local turnPerFrame = math.max(1, math.floor(def.turnRate + .5))
local range = WeaponDefs[def.weapons[1].weaponDef].range
-- Weapon number -> machine gun. Signals: 1 and 2 belong to the howitzer, each gun has one for aiming and one for its rest.
local guns = {}
for i, g in ipairs(rig.mg or {}) do
    guns[i + 1] = {ball = piece(g[1]), muzzle = piece(g[2]), facing = math.rad(g[3]), aim = 4 ^ i, rest = 2 * 4 ^ i}
end
local gunSpeed, gunArc = math.rad(200), math.rad(rig.mg_busur or 0)
local gunMin, gunMax = math.rad(rig.mg_min or 0), math.rad(rig.mg_max or 0)

local function clamp(v, lo, hi) return math.max(lo, math.min(hi, v)) end

local function moving()
    local vx, _, vz = sp.GetUnitVelocity(unitID)
    return vx ~= nil and vx * vx + vz * vz > .02 ^ 2
end

-- Distance to the target and the direction the shell leaves in (lintasan_meriam.lua: lontar.sudut over the horizon),
-- as yaw and pitch relative to the hull as it stands on the slope. Nil without a target or inside the minimum range.
local function aim()
    local tx, _, tz = lontar.target(unitID, 1)
    if not tx then return end
    local x, _, z = sp.GetUnitPosition(unitID)
    local dx, dz = tx - x, tz - z
    local distance = math.sqrt(dx * dx + dz * dz)
    if distance < lontar.jarakMin then return end
    local pitch = lontar.sudut(distance)
    local level = math.cos(pitch) / distance
    local wx, wy, wz = dx * level, math.sin(pitch), dz * level
    local f, u = sp.GetUnitVectors(unitID)
    local side = wx * (u[2] * f[3] - u[3] * f[2]) + wy * (u[3] * f[1] - u[1] * f[3]) + wz * (u[1] * f[2] - u[2] * f[1])
    local ahead = wx * f[1] + wy * f[2] + wz * f[3]
    local lift = wx * u[1] + wy * u[2] + wz * u[3]
    return distance, math.atan2(side, ahead), math.asin(clamp(lift, -1, 1))
end

-- Turns the stopped hull until the gun's own traverse reaches the target. Only a plain move order forbids it: with a
-- turret this unit also fired while guarding, patrolling or waiting.
local function turnToTarget()
    local last
    while true do
        local distance, yaw = aim()
        if not distance then
            last = nil
            Sleep(165)
        else
            local heading = sp.GetUnitHeading(unitID)
            local cmd = sp.GetUnitCurrentCommand(unitID)
            if heading == last and distance <= range and math.abs(yaw) > yawMax and not moving()
                    and not sp.GetUnitIsStunned(unitID) and cmd ~= CMD.MOVE then
                local step = math.floor(clamp(yaw * fullTurn / (2 * math.pi), -turnPerFrame, turnPerFrame) + .5)
                heading = (heading + step + fullTurn / 2) % fullTurn - fullTurn / 2
                local _, up = sp.GetUnitVectors(unitID)
                sp.SetUnitHeadingAndUpDir(unitID, heading, up[1], up[2], up[3])
            end
            last = heading
            Sleep(33)
        end
    end
end

-- Built in a factory: the barrel stays level until the tank has driven out under the door (4.6 m high, the raised barrel
-- would go through the lintel), then goes up to rest. At most 6 s after completion.
local inFactory = false
local function leaveFactory()
    inFactory = true
    local x0, _, z0 = sp.GetUnitPosition(unitID)
    repeat Sleep(200) until not sp.GetUnitIsBeingBuilt(unitID)
    for _ = 1, 30 do
        Sleep(200)
        local x, _, z = sp.GetUnitPosition(unitID)
        if (x - x0) ^ 2 + (z - z0) ^ 2 > 64 ^ 2 then break end
    end
    inFactory = false
    Turn(gun, x_axis, -pitchRest, pitchSpeed)
end

-- Back to rest 2.5 s after the last aim order.
local function rest()
    Signal(2)
    SetSignalMask(2)
    Sleep(2500)
    if mount then Turn(mount, y_axis, 0, yawSpeed) end
    Turn(gun, x_axis, -pitchRest, pitchSpeed)
    Turn(sight, y_axis, 0, sightSpeed)
end

-- The side guns' barrels lie across the hull, so they are lifted around z instead of x.
local function turnGun(g, yaw, pitch)
    Turn(g.ball, y_axis, yaw, gunSpeed)
    Turn(g.ball, x_axis, -pitch * math.cos(g.facing), gunSpeed)
    Turn(g.ball, z_axis, pitch * math.sin(g.facing), gunSpeed)
end

local function restGun(g)
    Signal(g.rest)
    SetSignalMask(g.rest)
    Sleep(2500)
    turnGun(g, 0, 0)
end

local function aimGun(g, heading, pitch)
    Signal(g.aim)
    SetSignalMask(g.aim)
    local yaw = (heading - g.facing + math.pi) % (2 * math.pi) - math.pi
    if math.abs(yaw) > gunArc then return false end
    StartThread(restGun, g)
    turnGun(g, yaw, clamp(pitch, gunMin, gunMax))
    WaitForTurn(g.ball, y_axis)
    WaitForTurn(g.ball, x_axis)
    WaitForTurn(g.ball, z_axis)
    return true
end

function script.Create()
    if sp.GetUnitIsBeingBuilt(unitID) then StartThread(leaveFactory) else Turn(gun, x_axis, -pitchRest) end
    StartThread(turnToTarget)
end

function script.AimFromWeapon(n) return guns[n] and guns[n].ball or gun end
function script.QueryWeapon(n) return guns[n] and guns[n].muzzle or muzzle end

function script.AimWeapon(n, heading, toTarget)
    if guns[n] then return aimGun(guns[n], heading, toTarget) end
    Signal(1)
    SetSignalMask(1)
    if inFactory or moving() then return false end
    local distance, yaw, pitch = aim()
    if not distance then return false end
    StartThread(rest)
    Turn(sight, y_axis, yaw, sightSpeed)
    if mount then Turn(mount, y_axis, clamp(yaw, -yawMax, yawMax), yawSpeed) end
    Turn(gun, x_axis, -clamp(pitch, pitchMin, pitchMax), pitchSpeed)
    if math.abs(yaw) > yawMax then return false end
    if mount then WaitForTurn(mount, y_axis) end
    WaitForTurn(gun, x_axis)
    -- The hull or the target may have moved meanwhile: fire only when the barrel still points along the shell's path.
    distance, yaw = aim()
    if not distance or moving() then return false end
    local aimed = 0
    if mount then
        _, aimed = sp.UnitScript.GetPieceRotation(mount)
        aimed = (aimed + math.pi) % (2 * math.pi) - math.pi
    end
    return math.abs(yaw - aimed) <= math.rad(3)
end

function script.BlockShot(n) return not guns[n] and (moving() or not aim()) end
function script.Killed() return 1 end

VFS.Include("scripts/experimental_aim_gate.lua")(unitID, script)
