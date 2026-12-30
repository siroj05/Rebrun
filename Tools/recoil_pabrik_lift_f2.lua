-- Unit script of the F2 factories sunk into the ground (experimental, 2026-12-26): Barracks T2 (blender-assets/barracks-t2-f2) and
-- Vehicle Factory T2 (blender-assets/pabrik-t2-kendaraan-f2-baru), both packaged 1:1. Copied to scripts/pabrik_lift_f2.lua by
-- Tools/prepare_recoil_live.py.
-- The user's idea: a lift. A unit is made 8 m below the hatch, on the lift, and the hatch stays shut until it is done ("kalau udah
-- beres baru kebuka bukan kebuka saat dibuat"). Then the two leaves open (2.0 s), the lift brings the unit up (2.67 s, it starts
-- when they are two thirds open), and up there it is handed over and leaves. When nobody stands over the hole any more the lift
-- goes down and the hatch closes.
-- The engine hands a unit over on the frame it is finished, so Tools/recoil_lift_f2.lua holds back the end of the work, as far as
-- MostDone() says. The way up takes 4 s; the building works 10 % faster for it (workerTime 33), so 45 s of work still take 45 s.
-- The next unit is started on the lift while the last one leaves. Unity does not draw a unit here before it is done
-- (Faction2Match.Unit.Veiled), and cuts the ground out under the hatch while that is open (Faction2Match.Hatch).
local sp = Spring
-- Metres: how far the lift goes up, and the hole as a box with round corners: its middle is this far ahead of the point where units
-- are made, half its width and length up to the corners, their radius. leave: after so many frames whatever was made is off the
-- hole, and others that keep the lift up are asked to step aside.
local HOLES = {
    pabrik_t2_robot_f2 = {rise = 8.05, ahead = 0, wide = 0, long = 0, corner = 5, leave = 180},
    pabrik_t2_kendaraan_f2 = {rise = 8.55, ahead = 2.2, wide = 3, long = 6.2, corner = 2, leave = 360},
}
local hole = HOLES[UnitDefs[unitDefID].name]
local AHEAD, WIDE, LONG, CORNER = hole.ahead * 8, hole.wide * 8, hole.long * 8, hole.corner * 8
local right, left, lift, spot = piece("pintu_kanan"), piece("pintu_kiri"), piece("lift"), piece("produksi")
local lamp, fan                                  -- only the barracks has them: a searchlight and a fan that turns while it works
if sp.GetUnitPieceMap(unitID).lampu then lamp, fan = piece("lampu"), piece("kipas") end
local SWING, RISE = math.rad(115), hole.rise * 8 -- the leaves turn this far, the lift goes up this far (elmos)
local DOOR, LIFT = 60, 80                        -- frames for the whole way, as in the Blender demo
local PASS = 2 / 3                               -- the lift starts when the leaves are open this far ...
local LOW = .18                                  -- ... and they start to close when it is almost down again
local DONE, WAIT = .9992, .99                    -- a unit is done (Unity takes .999 for finished), or waits for the hatch to shut
local REST, SWEEP, PERIOD = math.rad(-32), math.rad(30), 9   -- the searchlight looks at the hatch and sweeps over it in 9 s
local open, up = 0, 0                            -- leaves 0 closed .. 1 open, lift 0 down .. 1 up, both linear in time
local fresh = false                              -- the hatch has been shut since the unit on the lift was started

local function ease(t) return t * t * (3 - 2 * t) end

local function show()
    Turn(right, z_axis, SWING * ease(open))
    Turn(left, z_axis, -SWING * ease(open))
    Move(lift, y_axis, RISE * ease(up))
end

-- The middle of the hole, and the way to the front.
local function middle()
    local x, _, z = sp.GetUnitPiecePosDir(unitID, spot)
    local front = sp.GetUnitVectors(unitID)
    return x + front[1] * AHEAD, z + front[3] * AHEAD, front[1], front[3]
end

-- Does anyone but the unit being made stand over the hole? Of a squad every living man counts, not its middle: the Elite Squad
-- (2026-12-29) leaves in a loose file, and its last man still stood on the hatch when its middle was off it.
local function busy(made)
    local x, z, fx, fz = middle()
    local function over(ux, uz, half)
        local along = math.max(0, math.abs((ux - x) * fx + (uz - z) * fz) - LONG)
        local aside = math.max(0, math.abs((ux - x) * fz - (uz - z) * fx) - WIDE)
        return along * along + aside * aside < (CORNER + 4 + half) ^ 2
    end
    for _, id in ipairs(sp.GetUnitsInCylinder(x, z, LONG + CORNER + 120)) do
        if id ~= unitID and id ~= made and not sp.GetUnitIsBeingBuilt(id) then
            local men, health = sp.GetUnitRulesParam(id, "regu_pos"), sp.GetUnitRulesParam(id, "regu") or ""
            if men then
                local n = 0
                for ux, uz in men:gmatch("([%-%d%.]+),([%-%d%.]+)") do
                    n = n + 1
                    if health:sub(n, n) ~= "0" and over(tonumber(ux), tonumber(uz), 8) then return true end
                end
            else
                local ux, _, uz = sp.GetUnitPosition(id)
                local model = UnitDefs[sp.GetUnitDefID(id)].model
                local half = math.max(8, model and math.min(model.maxz, -model.minz) or 8)   -- of its body, without a long barrel
                if over(ux, uz, half) then return true end
            end
        end
    end
    return false
end

-- Whoever has no orders and stands in the way steps aside.
local function clear(made)
    local x, z = middle()
    sp.BuggerOff(x, sp.GetGroundHeight(x, z), z, LONG + CORNER + 56, sp.GetUnitTeam(unitID), false, true, made or unitID)
end

-- How far the unit on the lift may be made now (asked by recoil_lift_f2.lua before every step).
function MostDone() return fresh and DONE or WAIT end

local function work()
    local made, blocked = nil, 0         -- the unit on the lift; frames that someone on the hole has held up the hatch
    local time, aim, working = 0, REST, false
    while true do
        local now = sp.GetUnitIsBuilding(unitID)
        if now ~= made then made, blocked, fresh = now, 0, false end
        if open == 0 and up == 0 then fresh = true end
        local making, progress = false, 0
        if made then making, progress = sp.GetUnitIsBeingBuilt(made) end
        local before = open + up
        if made and fresh and progress > DONE - .0001 then
            if up == 1 and open == 1 then
                if making then sp.SetUnitHealth(made, {health = select(2, sp.GetUnitHealth(made)), build = 1}) end
            elseif open == 0 and blocked < 90 and busy(made) then     -- 3 s for whoever is parked on the hatch
                if blocked % 15 == 0 then clear(made) end
                blocked = blocked + 1
            else
                open = math.min(1, open + 1 / DOOR)
                if open >= PASS - .001 then up = math.min(1, up + 1 / LIFT) end
            end
        elseif before > 0 and busy(made) then
            blocked = blocked + 1                                     -- the last unit is still leaving; helpers are left alone
            if blocked > hole.leave and blocked % 15 == 0 then clear(made) end
        elseif before > 0 then
            local pace = progress > WAIT - .0001 and 2 or 1           -- the empty lift hurries when the next unit waits for it
            blocked = 0
            up = math.max(0, up - pace / LIFT)
            if up <= LOW then open = math.max(0, open - pace / DOOR) end
        end
        if open + up ~= before then show() end

        if made and not working then
            working = true
            if fan then Spin(fan, y_axis, math.rad(300), math.rad(5)) end
        elseif not made and working and open == 0 then
            working = false
            aim = REST
            if fan then
                StopSpin(fan, y_axis, math.rad(3))
                Turn(lamp, y_axis, REST, math.rad(35))
            end
        end
        if working then
            if lamp and time % 6 == 0 then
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
    if lamp then Turn(lamp, y_axis, REST) end
    SetUnitValue(COB.INBUILDSTANCE, 1)
    StartThread(work)
end

function script.QueryBuildInfo() return spot end
function script.Activate() SetUnitValue(COB.INBUILDSTANCE, 1) end
function script.Deactivate() SetUnitValue(COB.INBUILDSTANCE, 1) end

-- The shaft comes down on the unit in it.
function script.Killed()
    local made = sp.GetUnitIsBuilding(unitID)
    if made then sp.DestroyUnit(made, false, true) end
    return 1
end
