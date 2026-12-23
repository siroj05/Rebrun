-- Rig Engineer F2 "73" (experimental, user model 2026-12-23: blender-assets/engineer-73/v2, lasers turned to the front).
-- Numbers in elmos from geometri.json (paket_insinyur_f2.py). Four fixed wheels (TIRERIG). The two laser arms are aimed by
-- Unity at the point each laser works on (ARMRIG, Assets/Scripts/BuilderArms.cs): turntable, hinge, head, barrel, tip.
-- kabin = outer edge of the cab ahead of the arm on that side: its laser passes outside it,
-- or over its roof (dalam = inner side x, atap = roof y, depan = front z). ikut = parts fixed to the hull.
return {
    track = {}, roda = {kiri = {}, kanan = {}},
    ban = {
        {roda = "roda_kiri_depan", radius = 7.1609, x = 11.48, z = 12.248},
        {roda = "roda_kiri_belakang", radius = 7.1609, x = 11.48, z = -12.248},
        {roda = "roda_kanan_depan", radius = 7.1609, x = -11.48, z = 12.248},
        {roda = "roda_kanan_belakang", radius = 7.1609, x = -11.48, z = -12.248},
    },
    lengan_bangun = {lengan = {{"putar_kiri", "engsel_kiri", "kepala_kiri", "laras_laser_kiri", "nano"},
                               {"putar_kanan", "engsel_kanan", "kepala_kanan", "laras_laser_kanan", "nano_kanan"}},
                     sudut = 32, kabin = {x = 11.4, z = 10.4, dalam = -1.2, atap = 44.2, depan = 20.9}, ikut = {"kabin"}},
}
