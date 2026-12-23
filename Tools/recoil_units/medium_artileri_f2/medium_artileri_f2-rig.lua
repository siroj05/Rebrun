-- Rig Medium Artillery F2 "141" (experimental, user model 2026-12-23: blender-assets/medium-artillery-141, 1:1).
-- Numbers in elmos from geometri.json (paket_artileri_f2.py). Tracks: belt band (sabuk_*) static, the shoes in 4 phases a
-- quarter link apart, driven by Unity (TRACKRIG); wheels turn. Script: scripts/artileri_f2.lua (samping = traverse, diam =
-- barrel at rest, max = checked free of the hull up to 74 degrees; the shells leave at 25..55 degrees over the horizon).
-- ikut = parts that rock with the hull in Unity (HULLRIG): the gun sits in a slot of the hull.
return {
    track = {kiri = {fase = {"track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3"}, pitch = 2.43911, jarak = 10.92},
             kanan = {fase = {"track_kanan", "track_kanan_1", "track_kanan_2", "track_kanan_3"}, pitch = 2.43911, jarak = 10.92}},
    roda = {kiri = {{"roda_kiri_01", 3.776}, {"roda_kiri_02", 2.832}, {"roda_kiri_03", 2.832}, {"roda_kiri_04", 2.832}, {"roda_kiri_05", 2.832}, {"roda_kiri_06", 3.776}},
            kanan = {{"roda_kanan_01", 3.776}, {"roda_kanan_02", 2.832}, {"roda_kanan_03", 2.832}, {"roda_kanan_04", 2.832}, {"roda_kanan_05", 2.832}, {"roda_kanan_06", 3.776}}},
    samping = 3, min = 0, max = 68, diam = 22,
    recoil = {piece = "laras", jarak = 1.28, pulih = 3},
    ikut = {"putar_meriam", "elevasi_utama", "laras", "moncong", "palka", "optik"},
}
