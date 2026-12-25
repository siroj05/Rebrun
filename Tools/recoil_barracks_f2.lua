-- Unit script of the Barracks F2 (experimental, 2026-12-24: blender-assets/barracks-f2, packaged 1:1 by paket_barak_f2.py), in
-- place of v3's Robot Factory F2. Copied to scripts/barracks_f2.lua by Tools/prepare_recoil_live.py.
-- Squads and robots are made in the room behind the gate. The two doors slide apart with the ease of the Blender demo in 55
-- frames (1.83 s), and work starts when they are open: both as in the old factory, so production takes as long as before. The
-- searchlight on the roof sweeps 50 degrees to both sides in 9 s while the barracks works, and looks to the front when idle.
local sp = Spring
local right, left, lamp = piece("pintu_kanan"), piece("pintu_kiri"), piece("lampu")
local room, emitter = piece("produksi"), piece("nano")
local SLIDE, FRAMES = 2.72 * 8, 55
local SWING, PERIOD, STEP = math.rad(50), 9, .2
local GATE, LIGHT = 1, 2      -- signals of the threads that move the doors and the searchlight
local open = 0                -- 0 closed .. 1 open

local function moveDoors(goal)
    Signal(GATE)
    SetSignalMask(GATE)
    local from, start = open, sp.GetGameFrame()
    local frames = math.max(1, FRAMES * math.abs(goal - from))
    while open ~= goal do
        local t = (sp.GetGameFrame() - start) / frames
        open = t >= 1 and goal or from + (goal - from) * t * t * (3 - 2 * t)
        Move(right, x_axis, -SLIDE * open)      -- Move counts x the other way round: this door goes to +x of the model
        Move(left, x_axis, SLIDE * open)
        if open ~= goal then Sleep(1000 / Game.gameSpeed) end
    end
    SetUnitValue(COB.INBUILDSTANCE, goal)
end

-- The engine turns the light between two points of the sine, 0.2 s apart. It starts from where the light points now.
local function sweep()
    Signal(LIGHT)
    SetSignalMask(LIGHT)
    local _, at = sp.UnitScript.GetPieceRotation(lamp)
    at = (at + math.pi) % (2 * math.pi) - math.pi
    local time = math.asin(math.max(-1, math.min(1, at / SWING))) / (2 * math.pi) * PERIOD
    while true do
        time = time + STEP
        local goal = SWING * math.sin(2 * math.pi * time / PERIOD)
        Turn(lamp, y_axis, goal, math.abs(goal - at) / STEP)
        at = goal
        Sleep(STEP * 1000)
    end
end

function script.Create()
    sp.SetUnitNanoPieces(unitID, {emitter})
end

function script.QueryBuildInfo() return room end

-- The engine opens the yard before this, and closes it only when the way through the gate is empty.
function script.Activate()
    StartThread(moveDoors, 1)
    StartThread(sweep)
end

function script.Deactivate()
    SetUnitValue(COB.INBUILDSTANCE, 0)
    StartThread(moveDoors, 0)
    Signal(LIGHT)
    Turn(lamp, y_axis, 0, math.rad(35))
end

function script.Killed() return 1 end
