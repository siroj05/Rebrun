-- Unit script for the Gatling Walker F1 (experimental, Tech 2). Model: blender-assets/fraksi-1/walker-mg-kembar
-- (GPT's Walker 07, packaged 1:1 by paket_walker_mg_f1.py). Legs are walked by Unity's RobotGait (gait clip).
-- One weapon, two rotary guns: the torso (badan) yaws to the target, both arms pitch at bidik_kiri / bidik_kanan,
-- the five-barrel rotors (laras_*) spin with each burst and run down in the pause, each round leaves the next barrel port
-- (port_kiri_1..5 / port_kanan_1..5), left and right in turn, and kicks that gun's recoil piece back 0.089 m
-- (PIVOT.md). Axes are Recoil piece space: y up, z forward.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local torso = piece("badan")
local sides = {}
for _, side in ipairs({"kiri", "kanan"}) do
    local s = {aim = piece("bidik_" .. side), rotor = piece("laras_" .. side), kick = piece("recoil_" .. side), ports = {}}
    for i = 1, 5 do s.ports[i] = piece("port_" .. side .. "_" .. i) end
    s.port = 1
    sides[#sides + 1] = s
end
local gun = 1
local torsoSpeed = math.rad(tonumber(def.customParams.turret_speed) or 90)
local pitchSpeed = math.rad(120)
local pitchMin, pitchMax = math.rad(rig.min or -10), math.rad(rig.max or 25)
local spin = math.rad(rig.putaran or 1440)        -- rotor speed while firing, degrees per second
local kickDistance = (rig.hentak or .089) * 8

local function clamp(v, lo, hi) return math.max(lo, math.min(hi, v)) end

local function spinUp()
    for _, s in ipairs(sides) do Spin(s.rotor, z_axis, spin, spin * 4) end
end

-- The rotors run down in the pause between bursts and spin up again with the next one.
local function spinDown()
    Signal(32)
    SetSignalMask(32)
    Sleep(250)
    for _, s in ipairs(sides) do StopSpin(s.rotor, z_axis, spin * 1.5) end
end

local function idle()
    Signal(4)
    SetSignalMask(4)
    Sleep(1500)
    for _, s in ipairs(sides) do StopSpin(s.rotor, z_axis, spin * .6) end
    Sleep(1000)
    Turn(torso, y_axis, 0, torsoSpeed)
    for _, s in ipairs(sides) do Turn(s.aim, x_axis, 0, pitchSpeed) end
end

function script.Create() end

function script.AimFromWeapon() return torso end

function script.QueryWeapon()
    local s = sides[gun]
    return s.ports[s.port]
end

function script.AimWeapon(_, heading, pitch)
    StartThread(idle)
    Signal(1)
    SetSignalMask(1)
    Turn(torso, y_axis, heading, torsoSpeed)
    for _, s in ipairs(sides) do Turn(s.aim, x_axis, -clamp(pitch, pitchMin, pitchMax), pitchSpeed) end
    WaitForTurn(torso, y_axis)
    for _, s in ipairs(sides) do WaitForTurn(s.aim, x_axis) end
    return pitch >= math.rad(-25) and pitch <= math.rad(35)
end

local function kick(part, signal)
    Signal(signal)
    SetSignalMask(signal)
    Move(part, z_axis, -kickDistance, kickDistance * 30)
    WaitForMove(part, z_axis)
    Move(part, z_axis, 0, kickDistance * 10)
end

function script.Shot()
    spinUp()
    StartThread(spinDown)
    local s = sides[gun]
    StartThread(kick, s.kick, gun == 1 and 8 or 16)
    s.port = s.port % #s.ports + 1
    gun = gun % #sides + 1
end

function script.Killed() return 1 end

VFS.Include("scripts/experimental_aim_gate.lua")(unitID, script)
