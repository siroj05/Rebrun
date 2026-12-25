-- Rig Railgun Skirmisher F2 (experimental, 2026-12-25: blender-assets/skirmisher-railgun-f2, packaged 1:1 by paket_skirmisher_f2.py).
-- Two legs, walked by Unity's RobotGait (gait clip robot-skirmisher-f2.json, the walk of the Blender demo: 2.82 m per cycle, 3 m/s).
-- Script: scripts/robot_skirmisher_f2.lua. Degrees and metres; the numbers are the demo's (gerak.py: bidik, hentak).
-- min/max = pitch of the gun against the body, tested for collisions in Blender; siaga and jalan = pitch at ease, standing and
-- walking; condong = the body leans this far forward while it aims, condong_dekat = the most it can (more and the skirt meets the
-- thighs); isi = seconds to charge the capacitors before a shot; hentak = the barrel jumps back this far; dekat = a target nearer
-- than this lies below the lowest pitch and is shot at all the same. lengan = {swing forward, spread} of each arm while it aims.
return {min = -12, max = 20, siaga = .8, jalan = 3, condong = 2.3, condong_dekat = 4, isi = .9, hentak = .216, dekat = 12,
    lengan_kanan = {48, 9}, lengan_kiri = {8, 3}}
