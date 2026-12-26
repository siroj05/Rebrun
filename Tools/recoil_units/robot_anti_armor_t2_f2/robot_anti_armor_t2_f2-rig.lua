-- Rig Anti-Armour Mech F2 "140" (experimental, 2026-12-26: blender-assets/anti-armor-140, packaged 1:1 by paket_anti_armor_f2.py).
-- Two legs, walked by Unity's RobotGait (gait clip robot-anti-armor-t2-f2.json, the walk of the Blender demo: 2.97 m per cycle,
-- 2.8 m/s). Script: scripts/robot_anti_armor_f2.lua. Degrees, metres and seconds; the numbers are the demo's (gerak.py, jadwal.py).
-- min/max = pitch of the pods, tested for collisions in Blender; angkat = the ring under the torso lifts it this much once it is
-- turned by 23 degrees (from 3 on), so that its corners pass over the hip plates; hentak = a pod jumps back this far per rocket;
-- kunci = the lens holds a target this long before a salvo; urutan = the order the tubes fire in (1-4 right, 5-8 left); masuk = the
-- cap of an empty tube is this far inside. recoil = false: the script moves the pods, not Unity.
return {recoil = false, min = -10, max = 22, angkat = .204, hentak = .084, kunci = 1.5, urutan = {1, 5, 2, 6, 3, 7, 4, 8}, masuk = .24}
