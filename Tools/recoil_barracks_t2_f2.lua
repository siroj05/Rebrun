-- Unit script of the Tech 2 Barracks F2 (experimental, 2026-12-26: blender-assets/barracks-t2-f2, packaged 1:1 by
-- paket_barracks_t2.py), in place of the open pad of the Advanced Robot Factory F2. Copied to scripts/barracks_t2_f2.lua by
-- Tools/prepare_recoil_live.py.
-- The user's idea: a lift, sunk into the ground. A robot is made 8 m below the hatch, on the lift, and the hatch stays shut
-- until it is done ("kalau udah beres baru kebuka bukan kebuka saat dibuat"). Then the two leaves open (2.0 s), the lift brings the
-- robot up (2.67 s, it starts when they are two thirds open), and up there it is handed over and walks away. When nobody stands
-- over the hole any more the lift goes down and the hatch closes.
-- The engine hands a robot over on the frame it is finished, so Tools/recoil_lift_f2.lua holds back the end of the work, as far
-- as MostDone() says. The way up takes 4 s; the building works 10 % faster for it (workerTime 33), so a robot still takes 45 s.
-- The next robot is started on the lift while the last one walks away. Unity does not draw a robot here before it is done
-- (Faction2Match.Unit.Veiled), and cuts the ground out under the hatch while that is open (Faction2Match.Hatch).
local sp = Spring
local right, left, lift = piece("pintu_kanan"), piece("pintu_kiri"), piece("lift")
local lamp, fan, spot = piece("lampu"), piece("kipas"), piece("produksi")
local SWING, RISE = math.rad(115), 8.05 * 8      -- the leaves turn this far, the lift goes up this far (elmos)
local DOOR, LIFT = 60, 80                        -- frames for the whole way, as in the Blender demo
local PASS = 2 / 3                               -- the lift starts when the leaves are open this far ...
local LOW = .18                                  -- ... and they start to close when it is almost down again
local DONE, WAIT = .9992, .99                    -- a robot is done (Unity takes .999 for finished), or waits for the hatch to shut
local HOLE = 5 * 8                               -- half the width of the hole
local REST, SWEEP, PERIOD = math.rad(-32), math.rad(30), 9   -- the searchlight looks at the hatch and sweeps over it in 9 s
local open, up = 0, 0                            -- leaves 0 closed .. 1 open, lift 0 down .. 1 up, both linear in time
local fresh = false                              -- the hatch has been shut since the robot on the lift was started

local function ease(t) return t * t * (3 - 2 * t) end

local function show()
    Turn(right, z_axis, SWING * ease(open))
    Turn(left, z_axis, -SWING * ease(open))
    Move(lift, y_axis, RISE * ease(up))
end

-- Does anyone but the robot being made stand over the hole?
local function busy(robot)
    local x, _, z = sp.GetUnitPiecePosDir(unitID, spot)
    for _, id in ipairs(sp.GetUnitsInCylinder(x, z, HOLE + 40)) do
        if id ~= unitID and id ~= robot and not sp.GetUnitIsBeingBuilt(id) then
            local ux, _, uz = sp.GetUnitPosition(id)
            local model = UnitDefs[sp.GetUnitDefID(id)].model
            local half = math.max(8, model and model.maxz or 8)
            if (ux - x) ^ 2 + (uz - z) ^ 2 < (HOLE + 4 + half) ^ 2 then return true end
        end
    end
    return false
end

-- Whoever has no orders and stands in the way steps aside.
local function clear(robot)
    local x, _, z = sp.GetUnitPiecePosDir(unitID, spot)
    sp.BuggerOff(x, sp.GetGroundHeight(x, z), z, HOLE + 56, sp.GetUnitTeam(unitID), false, true, robot or unitID)
end

-- How far the robot on the lift may be made now (asked by recoil_lift_f2.lua before every step).
function MostDone() return fresh and DONE or WAIT end

local function work()
    local robot, blocked = nil, 0        -- frames that someone on the hole has held up the hatch
    local time, aim, working = 0, REST, false
    while true do
        local now = sp.GetUnitIsBuilding(unitID)
        if now ~= robot then robot, blocked, fresh = now, 0, false end
        if open == 0 and up == 0 then fresh = true end
        local making, progress = false, 0
        if robot then making, progress = sp.GetUnitIsBeingBuilt(robot) end
        local before = open + up
        if robot and fresh and progress > DONE - .0001 then
            if up == 1 and open == 1 then
                if making then sp.SetUnitHealth(robot, {health = select(2, sp.GetUnitHealth(robot)), build = 1}) end
            elseif open == 0 and blocked < 90 and busy(robot) then    -- 3 s for whoever is parked on the hatch
                if blocked % 15 == 0 then clear(robot) end
                blocked = blocked + 1
            else
                open = math.min(1, open + 1 / DOOR)
                if open >= PASS - .001 then up = math.min(1, up + 1 / LIFT) end
            end
        elseif before > 0 and busy(robot) then
            blocked = blocked + 1                                     -- the last robot needs 4 s to walk off; helpers are left alone
            if blocked > 180 and blocked % 15 == 0 then clear(robot) end
        elseif before > 0 then
            local pace = progress > WAIT - .0001 and 2 or 1           -- the empty lift hurries when the next robot waits for it
            blocked = 0
            up = math.max(0, up - pace / LIFT)
            if up <= LOW then open = math.max(0, open - pace / DOOR) end
        end
        if open + up ~= before then show() end

        if robot and not working then
            working = true
            Spin(fan, y_axis, math.rad(300), math.rad(5))
        elseif not robot and working and open == 0 then
            working = false
            StopSpin(fan, y_axis, math.rad(3))
            aim = REST
            Turn(lamp, y_axis, REST, math.rad(35))
        end
        if working then
            if time % 6 == 0 then
                local goal = REST + SWEEP * math.sin(2 * math.pi * (time + 6) / 30 / PERIOD)
                Turn(lamp, y_axis, goal, math.abs(goal - aim) * 5)
                aim = goal
            end
            time = time + 1
        end
        if working or open > 0 or up > 0 then Sleep(33) else time = 0; Sleep(200) end
    end
end

function script.Create()
    sp.SetUnitNanoPieces(unitID, {piece("nano"), piece("nano2")})
    Turn(lamp, y_axis, REST)
    SetUnitValue(COB.INBUILDSTANCE, 1)
    StartThread(work)
end

function script.QueryBuildInfo() return spot end
function script.Activate() SetUnitValue(COB.INBUILDSTANCE, 1) end
function script.Deactivate() SetUnitValue(COB.INBUILDSTANCE, 1) end

-- The shaft comes down on the robot in it.
function script.Killed()
    local robot = sp.GetUnitIsBuilding(unitID)
    if robot then sp.DestroyUnit(robot, false, true) end
    return 1
end
