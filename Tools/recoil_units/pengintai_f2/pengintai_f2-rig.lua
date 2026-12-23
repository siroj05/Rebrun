-- Rig Scout F2 "140" (experimental, user model 2026-12-23: blender-assets/scout-140, 1:1). Numbers in elmos from
-- geometri.json (paket_scout_f2.py). Tracks: belt band (sabuk_*) static, the shoes in 4 phases a quarter link apart,
-- driven by Unity (TRACKRIG); wheels turn. The model's own names put "kiri" at +X; Unity reads each belt's side from
-- its geometry. Script: scripts/scout_f2.lua.
return {
    track = {kiri = {fase = {"track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3"}, pitch = 1.61089, jarak = 7.6},
             kanan = {fase = {"track_kanan", "track_kanan_1", "track_kanan_2", "track_kanan_3"}, pitch = 1.61089, jarak = 7.6}},
    roda = {kiri = {{"roda_kiri_01", 2.48}, {"roda_kiri_02", 1.84}, {"roda_kiri_03", 1.84}, {"roda_kiri_04", 1.84}, {"roda_kiri_05", 1.84}, {"roda_kiri_06", 2.48}},
            kanan = {{"roda_kanan_01", 2.48}, {"roda_kanan_02", 1.84}, {"roda_kanan_03", 1.84}, {"roda_kanan_04", 1.84}, {"roda_kanan_05", 1.84}, {"roda_kanan_06", 2.48}}},
    min = -7, max = 32,
    recoil = {piece = "laras", jarak = .36, pulih = 9},
}
