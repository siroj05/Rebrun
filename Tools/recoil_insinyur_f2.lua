-- Unit script for the Engineer F2 "73" (experimental, user model 2026-12-23: blender-assets/engineer-73/v2). Copied to
-- scripts/insinyur_f2.lua by Tools/prepare_recoil_live.py. Wheels and both laser arms are driven by Unity
-- (gamedata/tank_insinyur_f2-rig.lua); Recoil only needs the build stance.
function script.Create() Spring.SetUnitNanoPieces(unitID, {piece("nano"), piece("nano_kanan")}) end
function script.StartBuilding() SetUnitValue(COB.INBUILDSTANCE, 1) end
function script.StopBuilding() SetUnitValue(COB.INBUILDSTANCE, 0) end
function script.Killed() return 1 end
