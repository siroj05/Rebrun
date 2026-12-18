-- Rig Medium Tank F1 (experimental). Model: blender-assets/fraksi-1/medium-tank-f1-t1 (user, 2026-12-17), numbers
-- from paket_medium_tank_f1.py (paket/geometri.json). Tracks and wheels are driven by Unity (TRACKRIG).
-- Script: scripts/medium_tank_f1.lua (Tools/recoil_medium_tank_f1.lua). Found before v3's flat medium_tank_rig.lua.
return {
    track = {kiri = {fase = {"track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3"}, pitch = 1.62238, jarak = 14.2240},
             kanan = {fase = {"track_kanan", "track_kanan_1", "track_kanan_2", "track_kanan_3"}, pitch = 1.62238, jarak = 14.2240}},
    roda = {kiri = {{"roda_kiri_0", 2.2442}, {"roda_kiri_1", 2.2442}, {"roda_kiri_2", 2.2442}, {"roda_kiri_3", 2.2442}, {"roda_kiri_4", 2.2442}, {"roda_kiri_5", 2.2442}, {"roda_kiri_6", 2.2442}, {"roda_kiri_7", 2.2442}, {"roda_kiri_8", 2.2442}, {"roda_kiri_9", 2.2442}, {"roda_kiri_10", 2.2442}, {"roda_kiri_11", 2.2442}, {"roda_kiri_12", 2.8713}},
            kanan = {{"roda_0", 2.2442}, {"roda_1", 2.2442}, {"roda_2", 2.2442}, {"roda_3", 2.2442}, {"roda_4", 2.2442}, {"roda_5", 2.2442}, {"roda_6", 2.2442}, {"roda_7", 2.2442}, {"roda_8", 2.2442}, {"roda_9", 2.2442}, {"roda_10", 2.2442}, {"roda_11", 2.2442}, {"roda_12", 2.8713}}},
    min = -8, max = 15,
    recoil = {piece = "laras", jarak = 3, pulih = 6},
}
