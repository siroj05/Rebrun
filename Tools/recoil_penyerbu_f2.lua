-- Unit script for the Heavy Assault Robot F2 (experimental): two weapons on one torso.
-- Model: blender-assets/fraksi-2/robot-penyerbu-f2 (Gemini, 2026-12-10). Legs are walked by Unity's RobotGait.
-- Weapon 1: left shoulder machine gun (piece laras, muzzle moncong). It owns the torso (badan) yaw.
-- Weapon 2: right shoulder rocket pod (piece roket, muzzles moncong_roket_1..6, used in turn). It pitches its pod and
-- fires only along the torso heading; it may turn the torso itself only while the machine gun has no target.
-- Also used by the Tech 2 Assault Robot F2 (robot-assault-t2-f2): twin front guns (moncong, moncong_2, fired in turn)
-- and two shoulder pods as one piece (moncong_roket_1..8).
-- And by the Tech 2 Assault Robot F1 (robot-assault-t2-f1): one weapon, four cannons (moncong, moncong_2..4) on laras,
-- no rocket pod (no piece roket).
-- And by the Tech 2 Main Battle Tank F2 (tank-mbt-t2-f2): rig.putar = "turret" (the turret yaws instead of badan),
-- main gun laras + moncong, four corner pods as one piece roket (moncong_roket_1..24). Its tracks are driven by Unity
-- from the same rig file; Unity also recoils laras, so the rig sets hentak_laras = 0.
-- And by the Tech 2 Main Battle Tank F1 (tank-mbt-t2-f1): twin rotary cannons (moncong, moncong_2) and four roof
-- missiles; each missile piece rudal_N is hidden when it launches and all come back when the weapon has reloaded.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local torso, gun = piece(rig.putar or "badan"), piece("laras")
local pod = sp.GetUnitPieceMap(unitID).roket and piece("roket")
local gunMuzzles = {piece("moncong")}
while sp.GetUnitPieceMap(unitID)["moncong_" .. (#gunMuzzles + 1)] do
    gunMuzzles[#gunMuzzles + 1] = piece("moncong_" .. (#gunMuzzles + 1))
end
local barrel = 1
local tubes = {}
while sp.GetUnitPieceMap(unitID)["moncong_roket_" .. (#tubes + 1)] do
    tubes[#tubes + 1] = piece("moncong_roket_" .. (#tubes + 1))
end
local tube = 1
-- Visible missiles (rudal_1..N, one per tube): hidden at launch, shown again after the reload. The rules param lets
-- Unity hide the same piece.
local missiles = {}
while sp.GetUnitPieceMap(unitID)["rudal_" .. (#missiles + 1)] do missiles[#missiles + 1] = piece("rudal_" .. (#missiles + 1)) end
local function missile(index, hidden)
    if hidden then Hide(missiles[index]) else Show(missiles[index]) end
    sp.SetUnitRulesParam(unitID, "experimental_hidden_" .. missiles[index], hidden and 1 or 0, {inlos = true})
end
-- Reload counts from the first missile of the salvo; the thread restarts at each launch. New missiles appear halfway
-- through what is left of the reload.
local missileWeapon = #missiles > 0 and def.weapons[2] and WeaponDefs[def.weapons[2].weaponDef]
local missileWait = missileWeapon and (missileWeapon.reload - (missileWeapon.salvoSize - 1) * missileWeapon.salvoDelay) * 500 or 0
local function reloadMissiles()
    Signal(32)
    SetSignalMask(32)
    Sleep(math.max(300, missileWait))
    for i = 1, #missiles do missile(i, false) end
end
local torsoSpeed = math.rad(tonumber(def.customParams.turret_speed) or 70)
local pitchSpeed = math.rad(90)
local pitchMin, pitchMax = math.rad(rig.min or -10), math.rad(rig.max or 30)
local podMax = math.rad(rig.max_roket or 40)
local sameHeading = math.rad(6)
local torsoHeading = 0
local gunBusyUntil = 0

local function clamp(v, lo, hi) return math.max(lo, math.min(hi, v)) end

local function idle()
    Signal(4)
    SetSignalMask(4)
    Sleep(2500)
    Turn(torso, y_axis, 0, torsoSpeed)
    Turn(gun, x_axis, 0, pitchSpeed)
    if pod then Turn(pod, x_axis, 0, pitchSpeed) end
    torsoHeading = 0
end

local function angleDiff(a, b)
    local d = (a - b) % (2 * math.pi)
    return d > math.pi and d - 2 * math.pi or d
end

function script.Create() end

function script.AimFromWeapon(weapon) return weapon == 2 and pod or gun end

function script.QueryWeapon(weapon) return weapon == 2 and tubes[tube] or gunMuzzles[barrel] end

function script.AimWeapon(weapon, heading, pitch)
    StartThread(idle)
    if weapon == 1 then
        Signal(1)
        SetSignalMask(1)
        gunBusyUntil = sp.GetGameFrame() + 45
        torsoHeading = heading
        Turn(torso, y_axis, heading, torsoSpeed)
        Turn(gun, x_axis, -clamp(pitch, pitchMin, pitchMax), pitchSpeed)
        WaitForTurn(torso, y_axis)
        WaitForTurn(gun, x_axis)
        return pitch >= math.rad(-25) and pitch <= math.rad(35)
    end
    Signal(2)
    SetSignalMask(2)
    if sp.GetGameFrame() > gunBusyUntil then
        torsoHeading = heading
        Turn(torso, y_axis, heading, torsoSpeed)
        WaitForTurn(torso, y_axis)
    else
        if math.abs(angleDiff(heading, torsoHeading)) > sameHeading then
            return false
        end
        WaitForTurn(torso, y_axis)
        if math.abs(angleDiff(heading, torsoHeading)) > sameHeading then
            return false
        end
    end
    Turn(pod, x_axis, -clamp(pitch, pitchMin, podMax), pitchSpeed)
    WaitForTurn(pod, x_axis)
    return true
end

local function kick(part, distance, signal)
    if distance <= 0 then return end
    Signal(signal)
    SetSignalMask(signal)
    Move(part, z_axis, -distance, distance * 20)
    WaitForMove(part, z_axis)
    Move(part, z_axis, 0, distance * 6)
end

function script.Shot(weapon)
    if weapon == 2 then
        if missiles[tube] then
            missile(tube, true)
            StartThread(reloadMissiles)
        end
        tube = tube % #tubes + 1
        StartThread(kick, pod, rig.hentak_roket or 1.5, 16)
    else
        barrel = barrel % #gunMuzzles + 1
        StartThread(kick, gun, rig.hentak_laras or 1.0, 8)
    end
end

function script.Killed() return 1 end

VFS.Include("scripts/experimental_aim_gate.lua")(unitID, script)
