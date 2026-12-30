-- Rig Heavy Tank F2 "400" (experimental, 2026-12-27: blender-assets/heavy-tank-400, 1:1).
-- Numbers in elmos from geometri.json (paket_tank_berat_f2.py). Tracks: 24 shoes per side in 4 phases a quarter link apart,
-- driven by Unity (TRACKRIG); the belts (sabuk_*) do not move. Script: scripts/heavy_tank_f2.lua.
-- min/max = pitch of the railgun in its slot, checked free of the hull in Blender. selalu_hadap = the stopped hull turns to
-- its target under every order except a plain move (no turret). isi = seconds the capacitors charge before a shot.
-- dekat = metres to the target below which the slug leaves from the gun's axis: the muzzle is 6.7 m in front of the middle.
-- tapak_diam = the tracks and wheels stay on the ground while the hull rocks above them, as in the Blender demo.
-- recoil: jarak = the barrel slides back 17.5 cm, pulih = home again in .95 s. ikut = parts that rock with the hull (HULLRIG).
return {
    track = {kiri = {fase = {"track_kiri", "track_kiri_1", "track_kiri_2", "track_kiri_3"}, pitch = 3.84233, jarak = 11.7},
             kanan = {fase = {"track_kanan", "track_kanan_1", "track_kanan_2", "track_kanan_3"}, pitch = 3.84233, jarak = 11.7}},
    roda = {kiri = {{"roda_kiri_0", 5}, {"roda_kiri_1", 5}, {"roda_kiri_2", 5}},
            kanan = {{"roda_kanan_0", 5}, {"roda_kanan_1", 5}, {"roda_kanan_2", 5}}},
    tapak_diam = true,
    min = -12, max = 10, selalu_hadap = true, isi = 1.5, dekat = 9,
    recoil = {piece = "laras", jarak = 1.4, pulih = 1 / .95},
    ikut = {"senapan", "laras", "moncong", "daya", "buang"},
}
