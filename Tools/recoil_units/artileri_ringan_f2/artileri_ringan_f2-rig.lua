-- Rig Light Artillery F2 "155" (experimental, 2026-12-23: blender-assets/light-artillery-155, 1:1).
-- Numbers in elmos from geometri.json (paket_artileri_ringan_f2.py). Tracks: belt band (sabuk_*) static, the 28 shoes in 4
-- phases a quarter link apart, driven by Unity (TRACKRIG); wheels turn. Script: scripts/artileri_f2.lua (no traverse of its
-- own: the barrel only goes up and down; diam = barrel at rest, max = checked free of the hull; the shells leave at 25..55
-- degrees over the horizon).
-- mg = the machine guns, weapon 2 onwards: ball, muzzle, heading of the barrel in the hull (degrees, -90 = the left the
-- player sees: Unity shows the simulation mirrored, pieces and rounds agree); mg_busur =
-- arc to each side, mg_min/mg_max = pitch, all checked free of the hull in Blender.
-- ikut = parts that rock with the hull in Unity (HULLRIG).
return {
    track = {kiri = {fase = {"track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3"}, pitch = 2.03876, jarak = 9.96},
             kanan = {fase = {"track_kanan", "track_kanan_1", "track_kanan_2", "track_kanan_3"}, pitch = 2.03876, jarak = 9.96}},
    roda = {kiri = {{"roda_kiri_01", 2.8}, {"roda_kiri_02", 2.8}, {"roda_kiri_03", 2.8}, {"roda_kiri_04", 1.28}, {"roda_kiri_05", 1.28}},
            kanan = {{"roda_kanan_01", 2.8}, {"roda_kanan_02", 2.8}, {"roda_kanan_03", 2.8}, {"roda_kanan_04", 1.28}, {"roda_kanan_05", 1.28}}},
    min = 0, max = 62, diam = 36,
    recoil = {piece = "laras", jarak = 2.2, pulih = 3},
    mg = {{"mg_depan", "moncong_mg_depan", 0}, {"mg_kiri", "moncong_mg_kiri", -90}, {"mg_kanan", "moncong_mg_kanan", 90}},
    mg_busur = 40, mg_min = -10, mg_max = 30,
    ikut = {"elevasi_utama", "laras", "moncong", "optik", "mg_depan", "moncong_mg_depan", "mg_kiri",
            "moncong_mg_kiri", "mg_kanan", "moncong_mg_kanan"},
}
