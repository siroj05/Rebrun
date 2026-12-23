-- Rig Light Tank F2 "01" (experimental, 2026-12-23: blender-assets/light-tank-01, 1:1).
-- Numbers in elmos from geometri.json (paket_tank_ringan_f2.py). Tracks: two pods per side in one object each; the belt bands
-- (sabuk_*) are static, the 12 + 12 shoes come in 4 phases a quarter link apart, driven by Unity (TRACKRIG). The wheels are
-- behind the covers, so roda is empty. Script: scripts/destroyer_f2.lua (samping = the gun's own traverse, min/max = pitch).
-- selalu_hadap = the stopped hull turns to its target under every order except a plain move: the old model had a turret and
-- also fired while guarding, patrolling or waiting.
-- mg = the machine guns, weapon 2 onwards: drum gun, muzzle, middle of its arc in the hull (degrees, negative = the left the
-- player sees: Unity shows the simulation mirrored, pieces and rounds agree). At rest the barrels point forward. mg_busur =
-- arc to each side of that middle, from the nose to straight back; less than half a turn, so a gun never swings through the
-- hull. mg_min/mg_max = pitch. All checked free of the hull in Blender. mg_longgar = degrees past the end of the arc where a
-- gun still fires with its barrel at the stop, so an enemy dead ahead or right behind is in reach of both guns.
-- ikut = parts that rock with the hull in Unity (HULLRIG).
return {
    track = {kiri = {fase = {"track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3"}, pitch = 2.72405, jarak = 7.54},
             kanan = {fase = {"track_kanan", "track_kanan_1", "track_kanan_2", "track_kanan_3"}, pitch = 2.72405, jarak = 7.54}},
    roda = {kiri = {}, kanan = {}},
    samping = 6, min = -8, max = 16, selalu_hadap = true,
    recoil = {piece = "laras", jarak = 1.8, pulih = 4},
    mg = {{"mg_kiri", "moncong_mg_kiri", -89.5}, {"mg_kanan", "moncong_mg_kanan", 89.5}},
    mg_busur = 90.5, mg_longgar = 10, mg_min = -10, mg_max = 30,
    ikut = {"putar_meriam", "elevasi_utama", "laras", "moncong", "optik", "mg_kiri", "moncong_mg_kiri", "mg_kanan", "moncong_mg_kanan"},
}
