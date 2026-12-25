-- Unit script of the HQ F2 (experimental, 2026-12-24: blender-assets/hq-f2-baru, packaged 1:1 by paket_hq_f2.py). Copied to
-- scripts/inti_komando_f2.lua by Tools/prepare_recoil_live.py.
-- The engineer is built in the garage behind the gate and drives out. The gate opens like in the Blender demo: the upper leaf
-- slides up behind the wall and the lower one into the ground, 2 s with the same ease. The work starts with the order and does
-- not wait for the gate, so an engineer takes as long as in the old HQ. The dish turns once in 10 s, also like the demo.
local sp = Spring
local upper, lower, dish = piece("pintu_atas"), piece("pintu_bawah"), piece("radar")
local garage, emitter = piece("produksi"), piece("nano")
local UP, DOWN, FRAMES = 3.36 * 8, -3.31 * 8, 2 * Game.gameSpeed
local GATE = 1        -- signal of the thread that moves the gate
local open = 0        -- 0 closed .. 1 open

local function moveGate(goal)
    Signal(GATE)
    SetSignalMask(GATE)
    local from, start = open, sp.GetGameFrame()
    local frames = math.max(1, FRAMES * math.abs(goal - from))
    while open ~= goal do
        local t = (sp.GetGameFrame() - start) / frames
        open = t >= 1 and goal or from + (goal - from) * t * t * (3 - 2 * t)
        Move(upper, y_axis, UP * open)
        Move(lower, y_axis, DOWN * open)
        if open ~= goal then Sleep(1000 / Game.gameSpeed) end
    end
end

function script.Create()
    sp.SetUnitNanoPieces(unitID, {emitter})
    Spin(dish, y_axis, math.rad(36))
end

function script.QueryBuildInfo() return garage end

-- The engine opens the yard before this, and closes it only when the way through the gate is empty.
function script.Activate()
    SetUnitValue(COB.INBUILDSTANCE, 1)
    StartThread(moveGate, 1)
end

function script.Deactivate()
    SetUnitValue(COB.INBUILDSTANCE, 0)
    StartThread(moveGate, 0)
end

function script.Killed() return 1 end
