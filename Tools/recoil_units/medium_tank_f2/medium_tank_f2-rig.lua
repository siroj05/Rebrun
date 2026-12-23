-- Rig Medium Tank F2 "138" (experimental, user model 2026-12-22: blender-assets/medium-tank-138, 1:1).
-- Numbers in elmos from geometri.json (paket_medium_f2.py). Four wheels, the front pair steers 10 degrees; wheels,
-- steering, barrel kick and the turning radar dish are driven by Unity (TIRERIG, RECOILRIG, SPINRIG).
return {
    min = -10, max = 15, track = {}, roda = {kiri = {}, kanan = {}},
    ban = {
        {roda = "roda_kanan_01", radius = 8.3437, x = 14.04, z = 15.52, kemudi = "kemudi_kanan", batas = 10},
        {roda = "roda_kiri_01", radius = 8.3437, x = -14.04, z = 15.52, kemudi = "kemudi_kiri", batas = 10},
        {roda = "roda_kanan_02", radius = 8.3437, x = 14.04, z = -15.52},
        {roda = "roda_kiri_02", radius = 8.3437, x = -14.04, z = -15.52},
    },
    recoil = {piece = "laras_kiri,laras_kanan", jarak = .68, pulih = 7.5},
    putar_terus = {induk = "turret", bagian = {"radar_putar", "radar_elevasi"}, derajat = 40},
}
