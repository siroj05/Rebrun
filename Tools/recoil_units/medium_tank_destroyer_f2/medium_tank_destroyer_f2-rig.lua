-- Rig Tank Destroyer F2 "139" (experimental, user model 2026-12-23: blender-assets/medium-destroyer-139/v2, 1:1).
-- Numbers in elmos from geometri.json (paket_destroyer_f2.py). Tracks: belt band (sabuk_*) static, the shoes in 4 phases
-- a quarter link apart, driven by Unity (TRACKRIG); wheels turn. Script: scripts/destroyer_f2.lua (samping = traverse).
return {
    track = {kiri = {fase = {"track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3"}, pitch = 2.43911, jarak = 10.92},
             kanan = {fase = {"track_kanan", "track_kanan_1", "track_kanan_2", "track_kanan_3"}, pitch = 2.43911, jarak = 10.92}},
    roda = {kiri = {{"roda_kiri_01", 3.776}, {"roda_kiri_02", 2.832}, {"roda_kiri_03", 2.832}, {"roda_kiri_04", 2.832}, {"roda_kiri_05", 2.832}, {"roda_kiri_06", 3.776}},
            kanan = {{"roda_kanan_01", 3.776}, {"roda_kanan_02", 2.832}, {"roda_kanan_03", 2.832}, {"roda_kanan_04", 2.832}, {"roda_kanan_05", 2.832}, {"roda_kanan_06", 3.776}}},
    samping = 12, min = -10, max = 16,
    recoil = {piece = "laras", jarak = 1.28, pulih = 7},
}
