-- Rig Heavy Tank Destroyer F1 T2 (experimental). Model: blender-assets/fraksi-1/tank-destroyer-f1/heavy-v2 (user's
-- model, 2026-12-20), packaged 1:1 (16,612 tris, same as the source) by paket_td_t2_f1.py; numbers from
-- paket/geometri.json. Tracks: belt band (sabuk_*) static, the shoes in 4 phases a quarter link apart, driven by Unity
-- (TRACKRIG); wheels turn. Script: scripts/td_t2_f1.lua (casemate gun on the hull + hull MG).
return {
    track = {kiri = {fase = {"track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3"}, pitch = 2.46537, jarak = 15.5360},
             kanan = {fase = {"track_kanan", "track_kanan_1", "track_kanan_2", "track_kanan_3"}, pitch = 2.46537, jarak = 15.5360}},
    roda = {kiri = {{"roda_kiri_01", 2.8240}, {"roda_kiri_02", 2.7040}, {"roda_kiri_03", 2.7040}, {"roda_kiri_04", 2.7040}, {"roda_kiri_05", 2.7040}, {"roda_kiri_06", 2.7040}, {"roda_kiri_07", 2.7040}, {"roda_kiri_08", 2.7040}, {"roda_kiri_09", 2.7040}, {"roda_kiri_10", 3.0640}, {"roda_kiri_11", 2.5840}, {"roda_kiri_12", 2.0480}, {"roda_kiri_13", 2.0480}, {"roda_kiri_14", 2.5840}},
            kanan = {{"roda_kanan_01", 2.8240}, {"roda_kanan_02", 2.7040}, {"roda_kanan_03", 2.7040}, {"roda_kanan_04", 2.7040}, {"roda_kanan_05", 2.7040}, {"roda_kanan_06", 2.7040}, {"roda_kanan_07", 2.7040}, {"roda_kanan_08", 2.7040}, {"roda_kanan_09", 2.7040}, {"roda_kanan_10", 3.0640}, {"roda_kanan_11", 2.5840}, {"roda_kanan_12", 2.0480}, {"roda_kanan_13", 2.0480}, {"roda_kanan_14", 2.5840}}},
    min = -4, max = 16, smg_busur = 20, smg_min = -8, smg_max = 16,
    recoil = {piece = "laras", jarak = 1.912, pulih = 7},
}
