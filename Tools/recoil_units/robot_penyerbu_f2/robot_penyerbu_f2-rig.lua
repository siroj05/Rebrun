-- Rig Heavy Robot F2 "064" (experimental, 2026-12-26: blender-assets/heavy-robot-64, packaged 1:1 by paket_heavy_f2.py).
-- Two legs, walked by Unity's RobotGait (gait clip robot-penyerbu-f2.json, the walk of the Blender demo: 2.8 m per cycle, 2.5 m/s).
-- Script: scripts/robot_heavy_f2.lua. Degrees and metres; the numbers are the demo's (gerak.py: bidik, hentak).
-- min/max = pitch of the forearms and serong = how far an arm turns inwards, both tested for collisions in Blender (cek/serong.py);
-- siaga = the forearms hang this far down while it stands and walks, right and left; condong = the body leans this far forward
-- while it aims; hentak = the barrel jumps back this far. dekat = a target nearer than this is shot at from the elbow, because the
-- muzzles reach 2 and 2.6 m ahead. tabung = how far each rocket tube points up; urutan = the order they fire in. The steep tubes
-- fire at targets from roket_tegak on, the others from roket_dari on: nearer, a rocket cannot turn down in time. recoil = false: the
-- script moves the barrels, not Unity.
return {recoil = false, min = -25, max = 35, serong = 14, siaga_kanan = 24, siaga_kiri = 38, condong = 2.6, hentak_mg = .051, hentak_gentel = .2,
    dekat = 4.5, roket_dari = 8, roket_tegak = 14, tabung = {10, 10, 10, 10, 70.25, 70.25, 70.25, 70.25}, urutan = {1, 5, 2, 6, 3, 7, 4, 8}}
