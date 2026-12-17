-- Rig Riot Tank F1 (experimental). Model: blender-assets/fraksi-1/anti-riot-tank-f1-t1 (user, 2026-12-17), numbers
-- from paket_riot_tank_f1.py (paket/geometri.json). Tracks and wheels are driven by Unity (TRACKRIG).
-- Script: scripts/riot_tank_f1.lua (Tools/recoil_riot_tank_f1.lua). Replaces v3's 4WS rig.
return {
    track = {kiri = {fase = {"track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3"}, pitch = 1.77354, jarak = 11.0616},
             kanan = {fase = {"track_kanan", "track_kanan_1", "track_kanan_2", "track_kanan_3"}, pitch = 1.77354, jarak = 11.0616}},
    roda = {kiri = {{"roda_kiri_0", 1.6457}, {"roda_kiri_1", 1.6457}, {"roda_kiri_2", 1.6457}, {"roda_kiri_3", 1.6457}, {"roda_kiri_4", 1.6457}, {"roda_kiri_5", 1.6457}, {"roda_kiri_6", 1.6457}, {"roda_kiri_7", 1.6457}, {"roda_kiri_8", 1.6457}, {"roda_kiri_9", 1.6457}, {"roda_kiri_10", 1.6457}, {"roda_kiri_11", 1.6457}, {"roda_kiri_12", 1.6457}},
            kanan = {{"roda_0", 1.6457}, {"roda_1", 1.6457}, {"roda_2", 1.6457}, {"roda_3", 1.6457}, {"roda_4", 1.6457}, {"roda_5", 1.6457}, {"roda_6", 1.6457}, {"roda_7", 1.6457}, {"roda_8", 1.6457}, {"roda_9", 1.6457}, {"roda_10", 1.6457}, {"roda_11", 1.6457}, {"roda_12", 1.6457}}},
    min = -8, max = 25, smg_busur = 35,
    recoil = {piece = "laras", jarak = .15, pulih = 20},
}
