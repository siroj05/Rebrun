-- Unit script for the Heavy Tank Destroyer F1 T2 (experimental, user model 2026-12-20: blender-assets/fraksi-1/
-- tank-destroyer-f1/heavy-v2). Copied to scripts/td_t2_f1.lua by Tools/prepare_recoil_live.py.
-- Tracks and wheels are driven by Unity (TRACKRIG from gamedata/tank_destroyer_t2_f1-rig.lua); Unity also recoils laras.
-- Weapon 1: casemate gun fixed in the hull. Only the barrel pitches (piece laras, -4..16 degrees), muzzle moncong.
--           Same rule as v3's Tank Destroyer (unit_fraksi1.lua "tetap"): Recoil stops turning once the target is in
--           the aim cone, so this script keeps turning the stopped hull and fires only when lined up within 3 degrees.
-- Weapon 2: hull MG (piece smg, muzzle moncong_smg), +-20 degrees of the hull front, pitch -8..16 degrees.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local lontar = VFS.Include("gamedata/lontar.lua")
local gun, smg = piece("laras"), piece("smg")
local muzzle, smgMuzzle = piece("moncong"), piece("moncong_smg")
local pitchSpeed = math.rad(30)
local pitchMin, pitchMax = math.rad(rig.min or -4), math.rad(rig.max or 16)
local smgArc = math.rad(rig.smg_busur or 20)
local smgMin, smgMax = math.rad(rig.smg_min or -8), math.rad(rig.smg_max or 16)
local smgSpeed = math.rad(200)
local fullTurn = 65536
local straight = fullTurn * 3 / 360
local turnPerFrame = math.max(1, math.floor(def.turnRate + .5))
local range = WeaponDefs[def.weapons[1].weaponDef].range

local function clamp(v, lo, hi) return math.max(lo, math.min(hi, v)) end

local function angleDiff(a)
    local d = a % (2 * math.pi)
    return d > math.pi and d - 2 * math.pi or d
end

local function moving()
    local vx, _, vz = sp.GetUnitVelocity(unitID)
    return vx and vx * vx + vz * vz > .02 ^ 2
end

-- Distance to the main gun's target and its bearing relative to the hull (COB heading units), or nil.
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
                local step = math.max(-turnPerFrame, math.min(turnPerFrame, off))
                heading = (heading + step + fullTurn / 2) % fullTurn - fullTurn / 2
                local _, up = sp.GetUnitVectors(unitID)
                sp.SetUnitHeadingAndUpDir(unitID, heading, up[1], up[2], up[3])
            end
        end
        last = heading
    end
end

-- Back to rest after 2.5 s without a new aim order for that weapon.
local function rest(weapon)
    Signal(weapon * 4)
    SetSignalMask(weapon * 4)
    Sleep(2500)
    if weapon == 1 then
        Turn(gun, x_axis, 0, pitchSpeed)
    else
        Turn(smg, y_axis, 0, smgSpeed)
        Turn(smg, x_axis, 0, smgSpeed)
    end
end

function script.Create() StartThread(turnToTarget) end

function script.AimFromWeapon(weapon) return weapon == 2 and smg or gun end

function script.QueryWeapon(weapon) return weapon == 2 and smgMuzzle or muzzle end

function script.AimWeapon(weapon, heading, pitch)
    StartThread(rest, weapon)
    if weapon == 1 then
        Signal(1)
        SetSignalMask(1)
        local distance, off = bearing()
        if not distance or math.abs(off) > straight then return false end
        Turn(gun, x_axis, -clamp(pitch, pitchMin, pitchMax), pitchSpeed)
        WaitForTurn(gun, x_axis)
        return pitch >= math.rad(-20) and pitch <= math.rad(30)
    end
    Signal(2)
    SetSignalMask(2)
    heading = angleDiff(heading)
    if math.abs(heading) > smgArc then return false end
    Turn(smg, y_axis, heading, smgSpeed)
    Turn(smg, x_axis, -clamp(pitch, smgMin, smgMax), smgSpeed)
    WaitForTurn(smg, y_axis)
    WaitForTurn(smg, x_axis)
    return true
end

function script.Killed() return 1 end

VFS.Include("scripts/experimental_aim_gate.lua")(unitID, script)
