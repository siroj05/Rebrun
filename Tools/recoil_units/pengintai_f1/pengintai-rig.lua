-- Rig Scout F1 (experimental). Model: blender-assets/fraksi-1/scout-f1 (user, 2026-12-19), numbers from paket_scout_f1.py
-- (paket/geometri.json). Tracks and wheels are driven by Unity (TRACKRIG). Script: scripts/scout_f1.lua
-- (Tools/recoil_scout_f1.lua). Replaces v3's halftrack entry in rig_fraksi1.lua (renamed there).
return {
    track = {kiri = {fase = {"track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3"}, pitch = 3.19296, jarak = 11.8800},
             kanan = {fase = {"track_kanan", "track_kanan_1", "track_kanan_2", "track_kanan_3"}, pitch = 3.19296, jarak = 11.8800}},
    roda = {kiri = {{"roda_kiri_0", 4.4800}, {"roda_kiri_1", 2.5360}, {"roda_kiri_2", 2.5360}, {"roda_kiri_3", 2.5360}, {"roda_kiri_4", 2.5360}, {"roda_kiri_5", 5.4560}},
            kanan = {{"roda_0", 4.4800}, {"roda_1", 2.5360}, {"roda_2", 2.5360}, {"roda_3", 2.5360}, {"roda_4", 2.5360}, {"roda_5", 5.4560}}},
    min = -6, max = 32, smg_busur = 20, smg_min = -8, smg_max = 15,
    recoil = {piece = "laras", jarak = 1, pulih = 14},
}
