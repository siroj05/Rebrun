-- Rig Heavy Tank F1 (experimental). Model: blender-assets/fraksi-1/heavy-tank-f1 (user, 2026-12-18), numbers from
-- paket_heavy_tank_f1.py (paket/geometri.json). Tracks and wheels are driven by Unity (TRACKRIG).
-- Script: scripts/heavy_tank_f1.lua (Tools/recoil_heavy_tank_f1.lua). Replaces v3's heavy_tank-rig.lua.
return {
    track = {kiri = {fase = {"track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3"}, pitch = 1.93725, jarak = 15.5760},
             kanan = {fase = {"track_kanan", "track_kanan_1", "track_kanan_2", "track_kanan_3"}, pitch = 1.93725, jarak = 15.5760}},
    roda = {kiri = {{"roda_kiri_0", 4.7600}, {"roda_kiri_1", 3.9840}, {"roda_kiri_2", 3.9840}, {"roda_kiri_3", 3.9840}, {"roda_kiri_4", 3.9840}, {"roda_kiri_5", 3.9840}, {"roda_kiri_6", 3.9840}, {"roda_kiri_7", 3.9840}, {"roda_kiri_8", 4.7600}},
            kanan = {{"roda_0", 4.7600}, {"roda_1", 3.9840}, {"roda_2", 3.9840}, {"roda_3", 3.9840}, {"roda_4", 3.9840}, {"roda_5", 3.9840}, {"roda_6", 3.9840}, {"roda_7", 3.9840}, {"roda_8", 4.7600}}},
    min = -8, max = 15,
    recoil = {piece = "laras_kiri,laras_kanan", jarak = 3, pulih = 6},  -- the barrel that fired kicks back
}
