-- Rig Light Tank F1 (experimental). Model: blender-assets/fraksi-1/light-tank-f1 V3 (GPT, 2026-12-20), packaged by
-- paket_light_tank_f1.py, scaled x0.65 (user: "skalanya kegedean"). Numbers from paket/geometri.json.
-- Tracks: belt band (sabuk_*) static, the 44 shoes in 4 phases a quarter link apart, driven by Unity (TRACKRIG);
-- wheels turn. Script: scripts/scout_f1.lua (turret gun + hull MG, same layout as the Scout F1).
-- Replaces v3's entry in rig_fraksi1.lua (renamed there).
return {
    track = {kiri = {fase = {"track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3"}, pitch = 1.58608, jarak = 9.0272},
             kanan = {fase = {"track_kanan", "track_kanan_1", "track_kanan_2", "track_kanan_3"}, pitch = 1.58608, jarak = 9.0272}},
    roda = {kiri = {{"roda_kiri_01", 2.0332}, {"roda_kiri_02", 1.8720}, {"roda_kiri_03", 1.8720}, {"roda_kiri_04", 1.8720}, {"roda_kiri_05", 1.8720}, {"roda_kiri_06", 1.8720}, {"roda_kiri_07", 1.8720}, {"roda_kiri_08", 2.0176}, {"roda_kiri_09", 1.0764}, {"roda_kiri_10", 1.0764}, {"roda_kiri_11", 1.1024}},
            kanan = {{"roda_kanan_01", 2.0332}, {"roda_kanan_02", 1.8720}, {"roda_kanan_03", 1.8720}, {"roda_kanan_04", 1.8720}, {"roda_kanan_05", 1.8720}, {"roda_kanan_06", 1.8720}, {"roda_kanan_07", 1.8720}, {"roda_kanan_08", 2.0176}, {"roda_kanan_09", 1.0764}, {"roda_kanan_10", 1.0764}, {"roda_kanan_11", 1.1024}}},
    min = -5, max = 24, smg_busur = 17, smg_min = -8, smg_max = 15,
    recoil = {piece = "laras", jarak = 0.819, pulih = 14},
}
