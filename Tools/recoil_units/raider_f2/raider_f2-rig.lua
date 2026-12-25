-- Rig Raider F2 "28" (experimental, 2026-12-25: blender-assets/raider-28, 1:1). Numbers in elmos from geometri.json
-- (paket_raider_f2.py). Four wheels, the front pair steers up to 28 degrees; Unity rolls and steers them (TIRERIG). radius =
-- height of the wheel centre: the tyre is 3 mm larger, that much sinks into the ground. celah = how far the hull above a wheel
-- may come down in Unity, where it rocks on wheels that stay on the ground (3.1 cm free in front, 28 cm behind).
-- mg = the machine guns, weapon 1 and 2: drum gun, muzzle, middle of its arc in the hull (degrees, negative = the left the
-- player sees: Unity shows the simulation mirrored, pieces and rounds agree). At rest the barrels point forward. mg_busur =
-- arc to each side of that middle, 5.5 degrees past the nose and past straight back; the barrel meets the hull at 7
-- (raider-28/cek/serong.py). mg_longgar = degrees past the end of the arc where a gun still fires with its barrel at the
-- stop: both guns, 2.4 m apart, then reach an enemy dead ahead from 6 m on. Less than the 7 degrees at which the engine drops
-- rounds of a burst. mg_min/mg_max = pitch.
-- ikut = parts that rock with the hull in Unity (HULLRIG); tutup_jendela is the open window lid. Script: scripts/raider_f2.lua.
return {
    track = {}, roda = {kiri = {}, kanan = {}},
    ban = {
        {roda = "roda_kanan_01", radius = 4.14, x = 7.2192, z = 12.288, kemudi = "kemudi_kanan", batas = 28, celah = .04},
        {roda = "roda_kiri_01", radius = 4.14, x = -7.2192, z = 12.288, kemudi = "kemudi_kiri", batas = 28, celah = .04},
        {roda = "roda_kanan_02", radius = 4.14, x = 7.2192, z = -12.288, celah = 1.6},
        {roda = "roda_kiri_02", radius = 4.14, x = -7.2192, z = -12.288, celah = 1.6},
    },
    mg = {{"mg_kiri", "moncong", -90}, {"mg_kanan", "moncong_2", 90}},
    mg_busur = 95.5, mg_longgar = 6.5, mg_min = -10, mg_max = 30,
    ikut = {"tutup_jendela", "mg_kiri", "moncong", "mg_kanan", "moncong_2"},
    recoil = false,      -- the drum guns do not slide back, as in the demo
}
