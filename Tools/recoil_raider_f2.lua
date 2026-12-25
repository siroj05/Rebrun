-- Unit script for the Raider F2 "28" (experimental, 2026-12-25: blender-assets/raider-28). Copied to scripts/raider_f2.lua by
-- Tools/prepare_recoil_live.py. Wheels, steering and the rocking hull are driven by Unity (gamedata/raider_f2-rig.lua).
-- Two machine guns in drums, weapon 1 on the left and 2 on the right (as the player sees it). Each covers its own side from
-- the nose to the back. On the move each shoots the enemy nearest its muzzle on its own (recoil_smg_terdekat.lua, which asks
-- MayAim below). A standing car has one target for both guns (the engine's own attack order for idle units, or the player's)
-- and turns its nose to it, where both guns reach. For the engine both guns reach all round: with the real arcs it would turn
-- the car broadside to its target, because weapon 1 looks sideways. So the arcs live here.
-- Angles of a gun ("off") are measured from the middle of its arc, straight out of its side.
local sp = Spring
local def = UnitDefs[sp.GetUnitDefID(unitID)]
local rig = VFS.Include("gamedata/" .. def.name .. "-rig.lua")
local lontar = VFS.Include("gamedata/lontar.lua")
local fullTurn = 65536
local toRad = 2 * math.pi / fullTurn
local turnPerFrame = math.max(1, math.floor(def.turnRate + .5))
local gun = WeaponDefs[def.weapons[1].weaponDef]
local arc, slack = math.rad(rig.mg_busur), math.rad(rig.mg_longgar)
local reach = arc + slack
local pitchMin, pitchMax = math.rad(rig.mg_min), math.rad(rig.mg_max)
local speed, restSpeed = math.rad(270), math.rad(120)
local straight = 2 * fullTurn / 360       -- the nose counts as pointing at the target
local near, touching = 7 * 8, 3 * 8       -- see wantedTurn and ignoreGround
-- The engine aims again every half second. This car drives and turns so fast that a barrel would trail its target by 20
-- degrees; every 3 frames keeps it on. track = a correction this small does not interrupt the fire.
local aimFrames, track = 3, math.rad(5)
-- The guns take turns: a burst starts at least half a reload after the other gun's last one.
local gap = math.floor(gun.reload * Game.gameSpeed / 2)
local guns = {}
for i, g in ipairs(rig.mg) do
    local ball = piece(g[1])
    local x, _, z = sp.GetUnitPiecePosition(unitID, ball)       -- the ball sits on the hull, so this never changes
    guns[i] = {ball = ball, muzzle = piece(g[2]), x = x, z = z, middle = math.rad(g[3]), aim = 4 ^ i,
        seen = -1000, burst = -1000, hull = 0, avoid = sp.GetUnitWeaponState(unitID, i, "avoidFlags")}
end

local function clamp(v, lo, hi) return math.max(lo, math.min(hi, v)) end

local function around(a) return (a + math.pi) % (2 * math.pi) - math.pi end

local function moving()
    local vx, _, vz = sp.GetUnitVelocity(unitID)
    return vx and vx * vx + vz * vz > .15 ^ 2       -- .5 m/s: pushed by a neighbour is not moving
end

-- Angle of a point on the arc of gun g, and the way there from the gun.
local function sight(g, tx, tz)
    local x, _, z = sp.GetUnitPosition(unitID)
    local front, _, right = sp.GetUnitVectors(unitID)
    local dx, dz = tx - x - right[1] * g.x - front[1] * g.z, tz - z - right[3] * g.x - front[3] * g.z
    return around((sp.GetHeadingFromVector(dx, dz) - sp.GetUnitHeading(unitID)) * toRad - g.middle), dx, dz
end

local function reaches(g, tx, tz) return math.abs((sight(g, tx, tz))) <= reach end

-- An enemy that touches the car stands steeply below its guns. The engine follows that line for at least 1.25 m, finds the ground
-- in it and drops the target. So close by the ground cannot be in the way: leave it out of the check (Collision::NOGROUND).
local function ignoreGround(n, on)
    local g = guns[n]
    if (g.noGround or false) == on then return end
    g.noGround = on
    sp.SetUnitWeaponState(unitID, n, "avoidFlags", g.avoid + (on and 64 or 0))
end

-- May gun n take a target at this point? recoil_smg_terdekat.lua asks when the gun looks for one. An enemy so close to the nose
-- that neither gun can cross over to it is fine for a standing car: it turns aside (wantedTurn).
function MayAim(n, tx, tz)
    local off, dx, dz = sight(guns[n], tx, tz)
    if dx * dx + dz * dz < touching * touching then ignoreGround(n, true) end
    if math.abs(off) <= reach then return true end
    local x, _, z = sp.GetUnitPosition(unitID)
    return (tx - x) ^ 2 + (tz - z) ^ 2 < near * near and not moving() and not reaches(guns[3 - n], tx, tz)
end

-- How far the standing car should turn (COB heading units), or nil: nose to the target of its guns. Two different targets: both
-- guns are busy and it stays as it is.
local function wantedTurn()
    local ax, _, az = lontar.target(unitID, 1)
    local bx, _, bz = lontar.target(unitID, 2)
    if ax and bx and (ax - bx) ^ 2 + (az - bz) ^ 2 > 1 then return end
    local tx, tz = ax or bx, az or bz
    if not tx then return end
    local x, _, z = sp.GetUnitPosition(unitID)
    local dx, dz = tx - x, tz - z
    local distance = math.sqrt(dx * dx + dz * dz)
    if distance > gun.range then return end
    local off = (sp.GetHeadingFromVector(dx, dz) - sp.GetUnitHeading(unitID) + fullTurn / 2) % fullTurn - fullTurn / 2
    if distance < near then
        -- So close by, the two guns cannot meet in front of the nose. One is enough: turn aside until it reaches.
        if reaches(guns[1], tx, tz) or reaches(guns[2], tx, tz) then return end
        if math.abs(off) < fullTurn / 4 then return off < 0 and turnPerFrame or -turnPerFrame end
    end
    return math.abs(off) > straight and off or nil
end

local function turnToTarget()
    local last = sp.GetUnitHeading(unitID)
    while true do
        Sleep(33)
        local heading = sp.GetUnitHeading(unitID)
        if heading == last and not moving() and not sp.GetUnitIsStunned(unitID) and sp.GetUnitCurrentCommand(unitID) ~= CMD.MOVE then
            local turn = wantedTurn()
            if turn then
                heading = (heading + clamp(turn, -turnPerFrame, turnPerFrame) + fullTurn / 2) % fullTurn - fullTurn / 2
                local _, up = sp.GetUnitVectors(unitID)
                sp.SetUnitHeadingAndUpDir(unitID, heading, up[1], up[2], up[3])
            end
        end
        last = heading
    end
end

-- Turns the gun so that it arrives just when the engine aims again: the barrel glides along with a passing target instead of
-- jumping after it. More than half a turn goes over the side, never through the hull. Returns where the gun is now.
local function swing(g, off, up, limit)
    local x, y = sp.UnitScript.GetPieceRotation(g.ball)
    local now, pitch = around(y - g.middle), -around(x)
    if math.abs(off - now) > math.rad(170) then off = 0 end
    Turn(g.ball, y_axis, g.middle + off, math.min(limit, math.abs(off - now) * Game.gameSpeed / aimFrames))
    Turn(g.ball, x_axis, -up, math.min(limit, math.abs(up - pitch) * Game.gameSpeed / aimFrames))
    return now, pitch
end

-- One thread per busy gun: forward again after 2.5 s without a target.
local function rest(g)
    SetSignalMask(0)
    while true do
        if sp.GetGameFrame() - g.seen >= 75 then
            local now, pitch = swing(g, -g.middle, 0, restSpeed)
            if math.abs(now + g.middle) + math.abs(pitch) < .001 then break end
        end
        Sleep(100)
    end
    g.busy = false
end

-- How far the target of gun n, dx dz away, moves along its arc until the engine aims again: both vehicles drive, and the hull
-- turns like it did since the last time.
local function drift(n, g, dx, dz)
    local frame, hull = sp.GetGameFrame(), sp.GetUnitHeading(unitID)
    local pause, turned = frame - g.seen, around((hull - g.hull) * toRad)
    g.seen, g.hull = frame, hull
    if pause < 1 or pause > 2 * aimFrames then return 0 end
    local kind, _, enemy = sp.GetUnitWeaponTarget(unitID, n)
    local vx, _, vz = sp.GetUnitVelocity(unitID)
    local ex, ez = 0, 0
    if kind == 1 then ex, _, ez = sp.GetUnitVelocity(enemy) end
    return (((ex - vx) * dz - (ez - vz) * dx) / math.max(1, dx * dx + dz * dz) - turned / pause) * aimFrames
end

function script.Create()
    StartThread(turnToTarget)
    for n in ipairs(guns) do sp.SetUnitWeaponState(unitID, n, "reaimTime", aimFrames) end
end

function script.AimFromWeapon(n) return guns[n].ball end

function script.QueryWeapon(n) return guns[n].muzzle end

function script.AimWeapon(n, heading, pitch)
    local g = guns[n]
    Signal(g.aim)
    SetSignalMask(g.aim)
    local tx, _, tz = lontar.target(unitID, n)
    if not tx then return false end
    local off = around(heading - g.middle)
    local exact, dx, dz = sight(g, tx, tz)
    local close = dx * dx + dz * dz < touching * touching
    ignoreGround(n, close)
    if close then
        -- The engine keeps a direction until the target has moved .25 m. That is up to 18 degrees here, and it then drops the
        -- rounds because the barrel is off.
        off = exact
        -- The other gun may have lost this enemy (ignoreGround). It gets it back.
        local _, ox, oz = sight(guns[3 - n], tx, tz)
        if ox * ox + oz * oz < touching * touching then ignoreGround(3 - n, true) end
    end
    if math.abs(off) > reach then return false end
    local ahead = drift(n, g, dx, dz)
    if not g.busy then
        g.busy = true
        StartThread(rest, g)
    end
    local up = clamp(pitch, pitchMin, pitchMax)
    local now, tilt = swing(g, clamp(off + ahead, -arc, arc), up, speed)
    if math.abs(clamp(off, -arc, arc) - now) > track or math.abs(up - tilt) > track then
        WaitForTurn(g.ball, y_axis)
        WaitForTurn(g.ball, x_axis)
    end
    return true
end

function script.BlockShot(n) return sp.GetGameFrame() - guns[3 - n].burst < gap end

function script.FireWeapon(n) guns[n].burst = sp.GetGameFrame() end

function script.Killed() return 1 end
