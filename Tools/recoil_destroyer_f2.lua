-- Unit script for the Tank Destroyer F2 "139" and the Light Tank F2 "01" (experimental, 2026-12-23: blender-assets/
-- medium-destroyer-139/v2 and light-tank-01). Copied to scripts/destroyer_f2.lua by Tools/prepare_recoil_live.py.
-- Tracks, wheels and the barrel kick are driven by Unity (gamedata/<unit>-rig.lua).
-- Casemate gun: piece putar_meriam traverses a few degrees (rig.samping), elevasi_utama pitches rig.min..rig.max. Same rule
-- as the other tank destroyers: this script turns the stopped hull until it faces the target; the gun fires once the
-- traverse reaches it, also on the move when the target is straight ahead. The roof sight (optik) looks at the target.
-- Weapon 2 onwards (only with rig.mg, the light tank): machine guns in drums on the rear corners, each covering its own side
-- from the nose to the back. Independent of the cannon and of each other; they go for the enemy nearest their own muzzle
-- (recoil_smg_terdekat.lua).
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local lontar = VFS.Include("gamedata/lontar.lua")
local mount, gun, sight, muzzle = piece("putar_meriam"), piece("elevasi_utama"), piece("optik"), piece("moncong")
local yawSpeed, pitchSpeed, sightSpeed = math.rad(40), math.rad(30), math.rad(120)
local yawMax, pitchMin, pitchMax = math.rad(rig.samping), math.rad(rig.min), math.rad(rig.max)
local fullTurn = 65536
local straight = fullTurn * 3 / 360
local turnPerFrame = math.max(1, math.floor(def.turnRate + .5))
local range = WeaponDefs[def.weapons[1].weaponDef].range
-- Weapon number -> machine gun. Signals: 1 and 2 belong to the cannon, each gun has its own for aiming.
local guns = {}
for i, g in ipairs(rig.mg or {}) do
    guns[i + 1] = {ball = piece(g[1]), muzzle = piece(g[2]), middle = math.rad(g[3]), aim = 4 ^ i, seen = 0}
end
local gunSpeed, gunArc, gunSlack = math.rad(270), math.rad(rig.mg_busur or 0), math.rad(rig.mg_longgar or 0)
local gunMin, gunMax = math.rad(rig.mg_min or 0), math.rad(rig.mg_max or 0)
-- The engine aims again every half second. This tank drives and turns so fast that a barrel would trail its target by 20
-- degrees; every 3 frames keeps it on. gunTrack = a correction this small does not interrupt the fire.
local gunFrames, gunTrack = 3, math.rad(8)

local function clamp(v, lo, hi) return math.max(lo, math.min(hi, v)) end

local function moving()
    local vx, _, vz = sp.GetUnitVelocity(unitID)
    return vx and vx * vx + vz * vz > .02 ^ 2
end

-- Distance to the target and its bearing relative to the hull (COB heading units), or nil.
local function bearing()
    local tx, _, tz = lontar.target(unitID, 1)
    if not tx then return end
    local x, _, z = sp.GetUnitPosition(unitID)
    local dx, dz = tx - x, tz - z
    local off = (sp.GetHeadingFromVector(dx, dz) - sp.GetUnitHeading(unitID) + fullTurn / 2) % fullTurn - fullTurn / 2
    return math.sqrt(dx * dx + dz * dz), off
end

-- Orders under which the stopped hull may turn by itself.
local function mayTurn(cmd)
    if rig.selalu_hadap then return cmd ~= CMD.MOVE end
    return not cmd or cmd == CMD.ATTACK or cmd == CMD.FIGHT
end

local function turnToTarget()
    local last = sp.GetUnitHeading(unitID)
    while true do
        Sleep(33)
        local heading = sp.GetUnitHeading(unitID)
        if heading == last and not moving() and not sp.GetUnitIsStunned(unitID)
                and mayTurn(sp.GetUnitCurrentCommand(unitID)) then
            local distance, off = bearing()
            if distance and distance <= range and math.abs(off) > straight then
                heading = (heading + clamp(off, -turnPerFrame, turnPerFrame) + fullTurn / 2) % fullTurn - fullTurn / 2
                local _, up = sp.GetUnitVectors(unitID)
                sp.SetUnitHeadingAndUpDir(unitID, heading, up[1], up[2], up[3])
            end
        end
        last = heading
    end
end

-- Back to rest after 2.5 s without a new aim order.
local function rest()
    Signal(2)
    SetSignalMask(2)
    Sleep(2500)
    Turn(mount, y_axis, 0, yawSpeed)
    Turn(gun, x_axis, 0, pitchSpeed)
    Turn(sight, y_axis, 0, sightSpeed)
end

local function turnGun(g, yaw, pitch)
    Turn(g.ball, y_axis, yaw, gunSpeed)
    Turn(g.ball, x_axis, -pitch, gunSpeed)
end

-- One thread per busy gun: forward again after 2.5 s without a target.
local function restGun(g)
    SetSignalMask(0)
    while sp.GetGameFrame() - g.seen < 75 do Sleep(330) end
    g.busy = false
    turnGun(g, 0, 0)
end

local function apart(a, b) return math.abs((a - b + math.pi) % (2 * math.pi) - math.pi) end

local function aimGun(g, heading, pitch)
    Signal(g.aim)
    SetSignalMask(g.aim)
    local off = (heading - g.middle + math.pi) % (2 * math.pi) - math.pi
    if math.abs(off) > gunArc + gunSlack then return false end
    g.seen = sp.GetGameFrame()
    if not g.busy then
        g.busy = true
        StartThread(restGun, g)
    end
    local yaw, up = g.middle + clamp(off, -gunArc, gunArc), clamp(pitch, gunMin, gunMax)
    local x, y = sp.UnitScript.GetPieceRotation(g.ball)
    turnGun(g, yaw, up)
    if apart(y, yaw) < gunTrack and apart(x, -up) < gunTrack then return true end
    WaitForTurn(g.ball, y_axis)
    WaitForTurn(g.ball, x_axis)
    return true
end

function script.Create()
    StartThread(turnToTarget)
    for n in pairs(guns) do sp.SetUnitWeaponState(unitID, n, "reaimTime", gunFrames) end
end
function script.AimFromWeapon(n) return guns[n] and guns[n].ball or gun end
function script.QueryWeapon(n) return guns[n] and guns[n].muzzle or muzzle end

function script.AimWeapon(weapon, heading, pitch)
    if guns[weapon] then return aimGun(guns[weapon], heading, pitch) end
    StartThread(rest)
    Signal(1)
    SetSignalMask(1)
    local distance, off = bearing()
    if not distance then return false end
    local yaw = off * 2 * math.pi / fullTurn
    Turn(sight, y_axis, yaw, sightSpeed)
    Turn(mount, y_axis, clamp(yaw, -yawMax, yawMax), yawSpeed)
    Turn(gun, x_axis, -clamp(pitch, pitchMin, pitchMax), pitchSpeed)
    if math.abs(yaw) > yawMax then return false end
    WaitForTurn(mount, y_axis)
    WaitForTurn(gun, x_axis)
    -- The hull may have turned meanwhile: fire only when the barrel really points at the target.
    distance, off = bearing()
    if not distance then return false end
    local _, aimed = sp.UnitScript.GetPieceRotation(mount)
    aimed = (aimed + math.pi) % (2 * math.pi) - math.pi
    return math.abs(off * 2 * math.pi / fullTurn - aimed) <= math.rad(3)
        and pitch >= math.rad(-25) and pitch <= math.rad(35)
end

function script.Killed() return 1 end

VFS.Include("scripts/experimental_aim_gate.lua")(unitID, script)
