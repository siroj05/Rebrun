-- Unit script of the Vehicle Factory F2 (experimental, 2026-12-24: blender-assets/pabrik-kendaraan-f2-baru, packaged 1:1 by
-- paket_pabrik_f2.py), in place of v3's Vehicle Factory F2. Copied to scripts/vehicle_factory_f2.lua by
-- Tools/prepare_recoil_live.py.
-- The block on the rails splits in two and vehicles are made in the gap. The halves slide apart with the ease of the Blender
-- demo in 62 frames (2.07 s), and work starts when they stand still: both as in the old factory, so production takes as long as
-- before. While a vehicle is made the two lasers sweep along it in 5 s, one to the front while the other goes to the back.
local sp = Spring
local right, left = piece("belah_kanan"), piece("belah_kiri")
local lasers = {piece("laser_kanan"), piece("laser_kiri")}
local bay, lens, lens2 = piece("produksi"), piece("nano"), piece("nano2")
local SLIDE, FRAMES = 3.75 * 8, 62
local WIDTH = 8.3 * 8         -- of the closed block; the box shells hit follows the halves
local REACH, PERIOD, STEP = 3 * 8, 5, .2      -- farthest sweep of a laser (elmos), seconds
local BLOCK, LASER = 1, 2     -- signals of the threads that move the halves and the lasers
local open = 0                -- 0 closed .. 1 open
local at = 0                  -- the right laser along its rail; the left one mirrors it

local function moveHalves(goal)
    Signal(BLOCK)
    SetSignalMask(BLOCK)
    local from, start = open, sp.GetGameFrame()
    local frames = math.max(1, FRAMES * math.abs(goal - from))
    local _, high, long, ox, oy, oz, kind, test, axis = sp.GetUnitCollisionVolumeData(unitID)
    while open ~= goal do
        local t = (sp.GetGameFrame() - start) / frames
        open = t >= 1 and goal or from + (goal - from) * t * t * (3 - 2 * t)
        Move(right, x_axis, -SLIDE * open)      -- Move counts x the other way round: this half goes to +x of the model
        Move(left, x_axis, SLIDE * open)
        sp.SetUnitCollisionVolumeData(unitID, WIDTH + 2 * SLIDE * open, high, long, ox, oy, oz, kind, test, axis)
        if open ~= goal then Sleep(1000 / Game.gameSpeed) end
    end
    SetUnitValue(COB.INBUILDSTANCE, goal)
end

local function slide(goal, speed)
    Move(lasers[1], z_axis, goal, speed)
    Move(lasers[2], z_axis, -goal, speed)
    at = goal
end

-- The engine moves the lasers between two points of the sine, 0.2 s apart. They reach to 80 % of the half length of the vehicle
-- that is being made, start from where they are, and wait in the middle when nothing is being made.
local function sweep()
    Signal(LASER)
    SetSignalMask(LASER)
    local made, reach, time
    while true do
        local now = sp.GetUnitIsBuilding(unitID)
        if now ~= made then
            made = now
            local model = made and UnitDefs[sp.GetUnitDefID(made)].model
            reach = model and math.max(8, math.min(REACH, (model.maxz - model.minz) * .4))
            time = reach and math.asin(math.max(-1, math.min(1, at / reach))) / (2 * math.pi) * PERIOD
        end
        if made then
            time = time + STEP
            local goal = reach * math.sin(2 * math.pi * time / PERIOD)
            slide(goal, math.abs(goal - at) / STEP)
        elseif at ~= 0 then
            slide(0, 16)
        end
        Sleep(STEP * 1000)
    end
end

function script.Create()
    sp.SetUnitNanoPieces(unitID, {lens, lens2})
end

function script.QueryBuildInfo() return bay end

-- The engine opens the yard before this, and closes it only when the way out is empty.
function script.Activate()
    StartThread(moveHalves, 1)
    StartThread(sweep)
end

function script.Deactivate()
    SetUnitValue(COB.INBUILDSTANCE, 0)
    StartThread(moveHalves, 0)
    Signal(LASER)
    slide(0, 16)
end

function script.Killed() return 1 end
