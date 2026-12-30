-- Unit script for the Rocket Artillery T2 F1 (experimental, user 2026-12-15 / 2026-12-16). F2: recoil_artileri_roket_t2_f2.lua.
-- Model: blender-assets/fraksi-1/rocket-artillery-f1-t2 (paket_artileri_roket_t2_f1.py makes the pieces).
-- The launcher box (pod) is fixed to the hull, so the stopped hull turns to the target first. This is the same
-- rule as unit_fraksi1.lua uses for artillery without a turret. Then the pod rises to its launch angle and the two
-- rams (piston_kiri/_kanan, modelled at full stroke) swing up with it. The 15 tubes (moncong_roket_1..15) fire in
-- turn. The arc and the random landing spot come from LuaRules/Gadgets/lintasan_meriam.lua (customparams sebaran).
-- Tracks and wheels are driven by Unity from the same rig file (TRACKRIG).
-- Weapons 2 and 3 are the two front submachine guns (smg_kiri/_kanan), passive and independent of the rockets and of
-- each other (user 2026-12-15: "2 smg itu punya kesibukan sendiri"). Each traverses and elevates inside its own arc
-- (weapon maxAngleDif) and fires while the battery drives. Target choice: recoil_smg_terdekat.lua.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local lontar = VFS.Include("gamedata/lontar.lua")
local pod = piece("pod")
local rams = {piece("piston_kiri"), piece("piston_kanan")}
local tubes = {}
while sp.GetUnitPieceMap(unitID)["moncong_roket_" .. (#tubes + 1)] do
    tubes[#tubes + 1] = piece("moncong_roket_" .. (#tubes + 1))
end
local tube = 1
-- Weapon number -> gun piece, muzzle and aim signal. The gun kicks back 7.1 cm per shot (the user's Blender rig).
-- A battery without the two SMGs (F2 had one until 2026-12-30) keeps an empty list.
local guns = {}
if sp.GetUnitPieceMap(unitID).smg_kiri then
    guns[2] = {gun = piece("smg_kiri"), muzzle = piece("moncong_smg_kiri"), signal = 4}
    guns[3] = {gun = piece("smg_kanan"), muzzle = piece("moncong_smg_kanan"), signal = 8}
end
local gunTurn, gunKick = math.rad(300), .071
local raise = math.rad(rig.naik)
local ramRatio = rig.piston / rig.naik
local podSpeed = math.rad(rig.laju_naik or 18)
local weapon = WeaponDefs[def.weapons[1].weaponDef]
local minRange = tonumber(weapon.customParams.jarak_min) or lontar.jarakMin
local fullTurn = 65536
local straight = fullTurn * 3 / 360
local turnPerFrame = math.max(1, math.floor(def.turnRate + .5))

-- Negative x lifts the launcher's front (same sense as the rocket pods in recoil_penyerbu_f2.lua).
local function setPod(angle)
    Turn(pod, x_axis, -angle, podSpeed)
    for _, ram in ipairs(rams) do Turn(ram, x_axis, angle * ramRatio, podSpeed * ramRatio) end
end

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
    local distance = math.sqrt(dx * dx + dz * dz)
    if distance < minRange then return end
    local off = (sp.GetHeadingFromVector(dx, dz) - sp.GetUnitHeading(unitID) + fullTurn / 2) % fullTurn - fullTurn / 2
    return distance, off
end

-- Recoil stops turning a ground unit once the target is inside its 3D aim cone. Keep turning a stopped hull until
-- the launcher lines up.
local function turnToTarget()
    local last = sp.GetUnitHeading(unitID)
    while true do
        Sleep(33)
        local heading = sp.GetUnitHeading(unitID)
        local cmd = sp.GetUnitCurrentCommand(unitID)
        if heading == last and not moving() and not sp.GetUnitIsStunned(unitID)
                and (not cmd or cmd == CMD.ATTACK or cmd == CMD.FIGHT)
                -- Salvo lock (lintasan_meriam.lua): hold the hull until the salvo in the air is over.
                and (sp.GetUnitRulesParam(unitID, "kunci_salvo") or -1) < sp.GetGameFrame() then
            local distance, off = bearing()
            if distance and distance <= weapon.range and math.abs(off) > straight then
                local step = math.max(-turnPerFrame, math.min(turnPerFrame, off))
                heading = (heading + step + fullTurn / 2) % fullTurn - fullTurn / 2
                local _, up = sp.GetUnitVectors(unitID)
                sp.SetUnitHeadingAndUpDir(unitID, heading, up[1], up[2], up[3])
            end
        end
        last = heading
    end
end

local function lowerLater()
    Signal(2)
    SetSignalMask(2)
    Sleep(4000)
    setPod(0)
end

function script.Create() StartThread(turnToTarget) end

local function aimGun(g, heading, pitch)
    Signal(g.signal)
    SetSignalMask(g.signal)
    Turn(g.gun, y_axis, heading, gunTurn)
    Turn(g.gun, x_axis, -pitch, gunTurn)
    WaitForTurn(g.gun, y_axis)
    WaitForTurn(g.gun, x_axis)
    return true
end

function script.AimFromWeapon(n) return guns[n] and guns[n].gun or pod end

function script.QueryWeapon(n) return guns[n] and guns[n].muzzle or tubes[tube] end

function script.AimWeapon(n, heading, pitch)
    if guns[n] then return aimGun(guns[n], heading, pitch) end
    Signal(1)
    SetSignalMask(1)
    if moving() then return false end
    local distance, off = bearing()
    if not distance or math.abs(off) > straight then return false end
    StartThread(lowerLater)
    -- The rockets leave at the launch angle over the horizon, so the pod takes out the hull's own tilt on a slope.
    local front = sp.GetUnitVectors(unitID)
    setPod(math.max(math.rad(5), math.min(math.rad(45), raise - math.asin(front[2]))))
    WaitForTurn(pod, x_axis)
    return true
end

function script.Shot(n)
    local g = guns[n]
    if g then
        Move(g.gun, z_axis, -gunKick)
        Move(g.gun, z_axis, 0, gunKick * 12)
        return
    end
    tube = tube % #tubes + 1
end

function script.Killed() return 1 end
