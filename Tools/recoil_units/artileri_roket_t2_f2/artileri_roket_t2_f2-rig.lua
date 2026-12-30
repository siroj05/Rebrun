-- Rig Rocket Artillery F2 "257" (experimental, 2026-12-30: blender-assets/rocket-artillery-257, 1:1). Numbers in elmos from
-- geometri.json (paket_roket_f2.py). Four wheels, the front pair steers up to 22 degrees; Unity rolls and steers them (TIRERIG).
-- radius = height of the wheel centre. celah = the hull rests on its tyres (they reach the arches), so where it rocks it only
-- comes up. ikut = parts that rock with the hull (HULLRIG); no part slides back when it fires, the script shakes the box itself.
-- Script: scripts/artileri_roket_t2_f2.lua. ayun = swing of the arms from the deck to the top, pintu = how far the upper and the
-- lower door open, dongak = tilt of the box over the hull on slopes, checked free of the deck in Blender (degrees); masuk = metres a cap
-- goes into its empty tube; urutan = the tubes in the order they fire, right and left in turn from the top row down.
return {
    track = {}, roda = {kiri = {}, kanan = {}},
    ban = {
        {roda = "roda_kanan_01", radius = 5.934, x = 13.76, z = 13.072, kemudi = "kemudi_kanan", batas = 22, celah = .01},
        {roda = "roda_kiri_01", radius = 5.934, x = -13.76, z = 13.072, kemudi = "kemudi_kiri", batas = 22, celah = .01},
        {roda = "roda_kanan_02", radius = 5.934, x = 13.76, z = -13.072, celah = .01},
        {roda = "roda_kiri_02", radius = 5.934, x = -13.76, z = -13.072, celah = .01},
    },
    ayun = 81.6374, pintu = {122, 126}, dongak_min = 8, dongak_max = 32, masuk = .86,
    urutan = {1, 4, 2, 3, 8, 5, 7, 6, 9, 12, 10, 11},
    ikut = {"meja", "lengan", "pod", "pintu_atas", "pintu_bawah", "tutup_1", "tutup_2", "tutup_3", "tutup_4", "tutup_5", "tutup_6",
            "tutup_7", "tutup_8", "tutup_9", "tutup_10", "tutup_11", "tutup_12", "moncong_roket_1", "moncong_roket_2",
            "moncong_roket_3", "moncong_roket_4", "moncong_roket_5", "moncong_roket_6", "moncong_roket_7", "moncong_roket_8",
            "moncong_roket_9", "moncong_roket_10", "moncong_roket_11", "moncong_roket_12", "buang", "bidik"},
    recoil = false,
}
