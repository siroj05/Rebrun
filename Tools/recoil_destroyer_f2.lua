-- Unit script for the Tank Destroyer F2 "139" (experimental, user model 2026-12-23: blender-assets/
-- medium-destroyer-139/v2). Copied to scripts/destroyer_f2.lua by Tools/prepare_recoil_live.py.
-- Tracks, wheels and the barrel kick are driven by Unity (gamedata/medium_tank_destroyer_f2-rig.lua).
-- Casemate gun: piece putar_meriam traverses +-12 degrees, elevasi_utama pitches -10..16. Same rule as the other tank
-- destroyers: this script turns the stopped hull until it faces the target; the gun fires once the traverse reaches it.
-- The roof sight (optik) looks at the target.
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

local function turnToTarget()
    local last = sp.GetUnitHeading(unitID)
    while true do
        Sleep(33)
        local heading = sp.GetUnitHeading(unitID)
        local cmd = sp.GetUnitCurrentCommand(unitID)
        if heading == last and not moving() and not sp.GetUnitIsStunned(unitID)
                and (not cmd or cmd == CMD.ATTACK or cmd == CMD.FIGHT) then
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

function script.Create() StartThread(turnToTarget) end
function script.AimFromWeapon() return gun end
function script.QueryWeapon() return muzzle end

function script.AimWeapon(weapon, heading, pitch)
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
