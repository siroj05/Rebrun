-- Rig Anti-Swarm Robot F2 "228" (experimental, 2026-12-25: blender-assets/anti-swarm-228, packaged 1:1 by paket_anti_swarm_f2.py).
-- Two legs, run by Unity's RobotGait (gait clip robot-anti-swarm-f2.json, the run of the Blender demo: 3.22 m per cycle, 5.2 m/s).
-- Script: scripts/robot_anti_swarm_f2.lua. min/max = pitch of the gun tested for collisions in Blender (lower, it meets the
-- thighs when the torso is turned sideways). badan = the box straight ahead (degrees to the left of the neutral pose); siaga
-- and lari = pitch of the gun at ease, standing and running; putaran = degrees per second of the barrels; hentak = kick (m);
-- dekat = a target nearer than this (m) is shot from inside the body: the barrel ends 4.1 m in front of it. condong and
-- condong_lari = the body leans this far forward while it aims, standing and running (the gun stays on the target).
return {min = -8, max = 25, badan = 10, siaga = -1.5, lari = 9, putaran = 1080, hentak = .019, dekat = 5.5,
    condong = 2.8, condong_lari = 1.6}
