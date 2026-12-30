"""Tabel campuran: keras, jarak, dan siapa memakai suara apa. Diubah di sini, lalu jalankan bangun_suara.py (atau --bank saja).

Baris suara: kunci: (bus, volume, penuh m, habis m, jeda s, goyang nada, suara serentak, bobot)
penuh = jarak kamera dengan volume utuh, habis = jarak mulai senyap. Jarak 240 m ke atas terdengar samar dari dalam kabut perang.
"""
SUARA = {
    # senjata ringan
    "senapan": ("Weapon", .42, 24, 170, .035, .05, 6, .5), "karabin": ("Weapon", .42, 24, 170, .04, .05, 5, .5), "senapan_berat": ("Weapon", .5, 28, 200, .04, .05, 5, .6), "senapan_runduk": ("Weapon", .8, 40, 300, .08, .04, 3, 1.0),
    "gentel": ("Weapon", .72, 36, 270, .07, .05, 4, .9), "railgun": ("Weapon", .82, 42, 340, .08, .03, 4, 1.05), "railgun_isi": ("Weapon", .4, 24, 130, .1, .03, 3, .5), "railgun_berat": ("Weapon", .92, 50, 430, .08, .03, 4, 1.25), "railgun_berat_isi": ("Weapon", .46, 28, 150, .1, .03, 3, .55),
    # meriam, artileri, roket
    "meriam_otomatis": ("Weapon", .5, 32, 238, .05, .05, 5, .7), "meriam_otomatis_berat": ("Weapon", .58, 36, 260, .06, .05, 4, .8),
    "meriam_ringan": ("Weapon", .62, 38, 290, .05, .05, 5, .9), "meriam_ringan_f2": ("Weapon", .62, 38, 290, .05, .05, 5, .9), "meriam_sedang": ("Weapon", .74, 44, 350, .06, .05, 5, 1.0), "meriam_sedang_f2": ("Weapon", .74, 44, 350, .06, .05, 5, 1.0),
    "meriam_berat": ("Weapon", .85, 50, 410, .07, .04, 5, 1.15), "meriam_berat_f2": ("Weapon", .85, 50, 410, .07, .04, 5, 1.15), "meriam_super": ("Weapon", 1.0, 58, 500, .1, .04, 4, 1.35), "meriam_super_f2": ("Weapon", 1.0, 58, 500, .1, .04, 4, 1.35), "meriam_pemusnah": ("Weapon", 1.0, 60, 520, .12, .03, 3, 1.5),
    "artileri_ringan": ("Weapon", .74, 48, 420, .07, .05, 4, 1.0), "artileri_sedang": ("Weapon", .85, 52, 460, .07, .04, 5, 1.15),
    "granat": ("Weapon", .5, 30, 220, .05, .05, 5, .7), "bazooka": ("Weapon", .68, 38, 300, .06, .05, 5, .9), "roket_kecil": ("Weapon", .5, 34, 270, .05, .06, 6, .7), "roket_berat": ("Weapon", .74, 46, 430, .09, .05, 6, 1.0), "roket_berat_f2": ("Weapon", .74, 46, 430, .09, .05, 6, 1.0), "laser_penembak": ("Weapon", .85, 42, 340, .1, .03, 3, 1.1),
    "siul_peluru": ("Weapon", .4, 34, 200, .25, .06, 3, .6), "siul_roket": ("Weapon", .34, 34, 190, .3, .06, 3, .55),
    # hancur
    "mati_prajurit": ("Weapon", .4, 24, 170, .06, .07, 5, .5), "mati_ringan": ("Blast", .72, 42, 330, .08, .06, 4, 1.1), "mati_sedang": ("Blast", .8, 46, 380, .08, .05, 4, 1.2), "mati_berat": ("Blast", .9, 52, 440, .1, .05, 4, 1.35), "mati_super": ("Blast", 1.0, 60, 540, .15, .04, 3, 1.7),
    "mati_robot": ("Blast", .72, 42, 330, .08, .06, 4, 1.1), "mati_robot_berat": ("Blast", .88, 50, 420, .1, .05, 3, 1.3), "mati_energi": ("Blast", 1.0, 60, 540, .15, .04, 3, 1.7), "mati_bangunan": ("Blast", .9, 52, 440, .12, .05, 3, 1.35), "mati_bangunan_besar": ("Blast", 1.0, 60, 540, .15, .04, 3, 1.7), "mati_inti": ("Blast", 1.0, 90, 900, .5, .02, 2, 2.0),
    # pangkalan
    "bangun_mulai": ("Works", .45, 26, 180, .2, .05, 3, .5), "bangun_selesai": ("Works", .55, 30, 220, .2, .04, 3, .7), "unit_keluar": ("Works", .42, 26, 180, .15, .05, 3, .5),
    # selingan suasana
    "gagak": ("Ambience", .3, 30, 200, 9, .06, 1, .2), "burung": ("Ambience", .34, 30, 200, 6, .05, 1, .2), "angin_hembus": ("Ambience", .3, 30, 200, 8, .1, 1, .2), "dentum_jauh": ("Ambience", .42, 30, 200, 7, .08, 2, .3), "tembak_jauh": ("Ambience", .3, 30, 200, 16, .05, 1, .2),
    # antarmuka
    "ui_klik": ("Ui", .5, 30, 200, .03, .03, 2, 1), "ui_jalan": ("Ui", .5, 30, 200, .06, .04, 2, 1), "ui_serang": ("Ui", .55, 30, 200, .06, .04, 2, 1), "ui_gagal": ("Ui", .5, 30, 200, .15, 0, 1, 1), "ui_tempatkan": ("Ui", .6, 30, 200, .1, .03, 2, 1), "ui_diserang": ("Ui", .55, 30, 200, 2, 0, 1, 1), "ui_menang": ("Ui", .9, 30, 200, 5, 0, 1, 1), "ui_kalah": ("Ui", .9, 30, 200, 5, 0, 1, 1),
    "pilih_regu": ("Ui", .5, 30, 200, .09, .05, 2, 1), "pilih_kendaraan": ("Ui", .5, 30, 200, .09, .05, 2, 1), "pilih_robot": ("Ui", .5, 30, 200, .09, .05, 2, 1), "pilih_bangunan": ("Ui", .5, 30, 200, .09, .05, 2, 1),
}
# Benturan: tiap jenis punya versi tanah, baja, dan bangunan; versi jauhnya sama.
for _k, _v in {"peluru": ("Weapon", .32, 20, 130, .045, .1, 6, .25), "ringan": ("Blast", .55, 34, 260, .05, .07, 5, .8), "sedang": ("Blast", .68, 40, 320, .06, .06, 5, .95), "berat": ("Blast", .8, 46, 380, .07, .06, 5, 1.1), "super": ("Blast", .95, 54, 470, .1, .05, 4, 1.35), "artileri": ("Blast", .9, 50, 440, .07, .06, 6, 1.25),
               "granat": ("Blast", .58, 36, 270, .05, .07, 5, .8), "roket": ("Blast", .68, 40, 320, .06, .06, 5, .95), "roket_kecil": ("Blast", .52, 34, 260, .05, .08, 6, .75), "roket_berat": ("Blast", .85, 48, 420, .07, .06, 6, 1.2), "laser": ("Blast", .75, 40, 300, .1, .05, 3, 1.0)}.items():
    for _m in ("tanah", "baja", "bangunan"): SUARA[f"kena_{_k}_{_m}"] = _v

# Senjata otomatis: loop selama masih menembak, lalu ekornya. (volume, penuh, habis, serentak, bobot, tahan s, goyangan nada kalau bukan .03). Senapan mesin regu: goyangannya kecil, supaya letusan ke-14 tetap jatuh di kilat ke-14.
OTOMATIS = {"regu_otomatis": (.42, 24, 170, 3, .6, .42), "smg_f1": (.4, 23, 165, 3, .55, .36), "smg_f2": (.4, 23, 165, 3, .55, .36), "mg_f1": (.42, 25, 190, 4, .6, .45), "mg_f2": (.44, 25, 190, 4, .6, .45), "mg_berat": (.55, 30, 230, 3, .7, .34), "mg_robek": (.5, 28, 210, 2, .7, .3), "gatling": (.58, 32, 236, 3, .8, .24), "mg34": (.56, 31, 234, 3, .8, .2), "mg_regu": (.58, 32, 236, 3, .8, .18, .008), "senapan_elit": (.46, 26, 190, 3, .65, .36)}
# Loop lain: (bus, volume, penuh, habis)
LOOP = {"mesin_kecil_diam": ("Motion", .035, 10, 45), "mesin_kecil_jalan": ("Motion", .08, 16, 85), "mesin_sedang_diam": ("Motion", .04, 11, 50), "mesin_sedang_jalan": ("Motion", .09, 18, 95), "mesin_besar_diam": ("Motion", .045, 12, 55), "mesin_besar_jalan": ("Motion", .1, 20, 110),
        "pompa": ("Works", .16, 13, 70), "ekstraktor": ("Works", .16, 13, 70), "konverter": ("Works", .1, 12, 60), "radar": ("Works", .13, 12, 65), "inti": ("Works", .13, 14, 75), "pabrik": ("Works", .22, 16, 90), "pabrik_t2": ("Works", .24, 18, 100), "las_bangun": ("Works", .3, 15, 90),
        "suasana_hutan": ("Ambience", .5, 30, 200), "suasana_lembah": ("Ambience", .5, 30, 200), "suasana_kering": ("Ambience", .5, 30, 200), "suasana_tinggi": ("Ambience", .45, 30, 200), "gemuruh_perang": ("Ambience", .55, 30, 200)}

# Senjata Recoil -> (tembak, tembak faksi 2 bila beda, benturan)
S = lambda t, k, d=None: (t, d, k)
SENJATA = {"robot_infanteri_1": S("senapan", "peluru"), "robot_infanteri_2": S("regu_otomatis", "peluru"), "robot_infanteri_f2_1": S("smg_f2", "peluru"), "elite_raider_f1_1": S("smg_f1", "peluru"), "robot_roket_2": S("karabin", "peluru"), "robot_roket_f2_2": S("smg_f2", "peluru"),
           "robot_anti_swarm_1": S("mg_robek", "peluru"), "robot_anti_swarm_f2": S("mg34", "peluru"), "robot_mg_f2_1": S("mg_regu", "peluru"), "robot_elit_t2_f2_1": S("senapan_elit", "peluru"), "robot_penyerbu_f2_mg": S("mg_regu", "peluru"), "robot_penyerbu_f2_gentel": S("gentel", "peluru"), "robot_raider": S("senapan_berat", "peluru"), "robot_mg_t2_f1": S("gatling", "peluru"),
           "robot_skirmisher_1": S("senapan_runduk", "peluru"), "robot_skirmisher_f2": S("railgun", "ringan"), "robot_sniper_t2_f1": S("laser_penembak", "laser"), "elite_anti_tank_f1_1": S("granat", "granat"), "robot_roket_1": S("bazooka", "roket"), "robot_roket_f2_1": S("bazooka", "roket"),
           "riot_tank": S("meriam_otomatis", "ringan"), "robot_assault_t2_f2_meriam": S("meriam_otomatis_berat", "ringan"), "tank_ringan": S("meriam_ringan", "ringan", "meriam_ringan_f2"), "robot_riot_f2": S("mg_berat", "peluru"), "meriam_menara": S("meriam_ringan", "ringan", "meriam_ringan_f2"),
           "meriam_medium": S("meriam_sedang", "sedang", "meriam_sedang_f2"), "robot_assault_t2_f1": S("meriam_sedang", "sedang"), "tank_mbt_t2_f1_belakang": S("meriam_sedang", "sedang"), "medium_tank_f2_cannon": S("meriam_sedang_f2", "sedang"), "heavy_tank_f1_cannon": S("meriam_berat", "berat"), "heavy_tank_f2_rel": S("railgun_berat", "berat"), "robot_penyerbu": S("meriam_berat", "berat"), "medium_tank_destroyer": S("meriam_berat", "berat", "meriam_berat_f2"),
           "tank_mbt_t2_f1_meriam_kembar": S("meriam_super", "super"), "tank_mbt_t2_f2_meriam": S("meriam_super_f2", "super"), "tank_destroyer_t2_f1_meriam": S("meriam_pemusnah", "super"), "artileri_ringan": S("artileri_ringan", "artileri"), "robot_artileri": S("artileri_ringan", "artileri"), "medium_artileri": S("artileri_sedang", "artileri"), "medium_artileri_f2": S("artileri_sedang", "artileri"),
           "robot_penyerbu_f2_roket": S("roket_kecil", "roket_kecil"), "robot_assault_t2_f2_roket": S("roket_kecil", "roket_kecil"), "robot_anti_armor_t2_f2": S("bazooka", "roket"), "tank_mbt_t2_f2_roket": S("roket_kecil", "roket_kecil"), "artileri_roket_t2_f1": S("roket_berat", "roket_berat"), "artileri_roket_t2_f2": S("roket_berat_f2", "roket_berat")}
# Definisi lama yang masih terdaftar di Recoil tetapi tidak dipakai unit mana pun.
SENJATA |= {"meriam_berat": SENJATA["heavy_tank_f1_cannon"], "robot_anti_swarm": SENJATA["robot_anti_swarm_1"], "robot_infanteri": SENJATA["robot_infanteri_1"], "robot_roket": SENJATA["robot_roket_1"], "robot_roket_f2": SENJATA["robot_roket_f2_1"], "robot_skirmisher": SENJATA["robot_skirmisher_1"]}
for _k in ("heavy_tank_mg", "heavy_tank_smg", "medium_tank_mg", "medium_tank_smg", "pengintai", "pengintai_smg", "riot_tank_smg", "tank_ringan_mg", "tank_destroyer_t2_f1_mg", "tank_mbt_t2_f1_mg", "artileri_roket_t2_f1_smg", "artileri_ringan_f2_mg", "tank_ringan_f2_mg", "raider_f2"): SENJATA[_k] = S("mg_f1", "peluru", "mg_f2")

# Unit -> (diam, jalan, kerja, hancur, dipilih, ukuran). Tanpa langkah, regu berjalan senyap (user 2026-12-22).
_m = lambda n: (f"mesin_{n}_diam", f"mesin_{n}_jalan", ""); _k = lambda n, mati, uk: _m(n) + (mati, "pilih_kendaraan", uk); _r = lambda n, mati, uk: _m(n) + (mati, "pilih_robot", uk)
_g = ("", "", "", "mati_prajurit", "pilih_regu"); _b = lambda kerja, mati, uk: ("", "", kerja, mati, "pilih_bangunan", uk)
UNIT = {"pengintai": _k("kecil", "mati_ringan", .75), "pengintai_f2": _k("kecil", "mati_ringan", .8), "tank_ringan": _k("kecil", "mati_ringan", .85), "tank_ringan_f2": _k("kecil", "mati_ringan", .85), "riot_tank": _k("kecil", "mati_ringan", .9), "robot_riot_f2": _r("kecil", "mati_robot", .95), "artileri_ringan": _k("kecil", "mati_ringan", .85), "artileri_ringan_f2": _k("kecil", "mati_ringan", .85),
        "medium_tank": _k("sedang", "mati_sedang", 1.0), "medium_tank_f2": _k("sedang", "mati_sedang", 1.0), "medium_tank_destroyer": _k("sedang", "mati_sedang", 1.0), "medium_tank_destroyer_f2": _k("sedang", "mati_sedang", 1.0), "medium_artileri": _k("sedang", "mati_sedang", .95), "medium_artileri_f2": _k("sedang", "mati_sedang", .95), "heavy_tank": _k("besar", "mati_berat", 1.1), "heavy_tank_f2": _k("besar", "mati_berat", 1.1),
        "artileri_roket_t2_f1": _k("besar", "mati_berat", 1.1), "artileri_roket_t2_f2": _k("besar", "mati_berat", 1.1), "tank_destroyer_t2_f1": _k("besar", "mati_energi", 1.2), "tank_mbt_t2_f1": _k("besar", "mati_energi", 1.3), "tank_mbt_t2_f2": _k("besar", "mati_super", 1.3), "tank_insinyur_f2": _k("kecil", "mati_ringan", .8),
        "robot_insinyur": _r("kecil", "mati_robot", .7), "robot_raider": _r("kecil", "mati_robot", .85), "raider_f2": _k("kecil", "mati_ringan", .8), "robot_anti_swarm_f2": _r("kecil", "mati_robot", .9), "robot_artileri": _r("kecil", "mati_robot", .9), "robot_penyerbu": _r("besar", "mati_robot_berat", 1.0), "robot_penyerbu_f2": _r("besar", "mati_robot_berat", 1.0),
        "robot_mg_t2_f1": _r("besar", "mati_robot_berat", 1.0), "robot_sniper_t2_f1": _r("kecil", "mati_robot_berat", 1.0), "robot_assault_t2_f1": _r("besar", "mati_robot_berat", 1.2), "robot_assault_t2_f2": _r("besar", "mati_robot_berat", 1.2), "robot_anti_armor_t2_f2": _r("besar", "mati_robot_berat", 1.2),
        "robot_infanteri": _g + (1.0,), "robot_infanteri_f2": _g + (1.0,), "robot_roket": _g + (1.0,), "robot_roket_f2": _g + (1.0,), "robot_mg_f2": _g + (1.0,), "robot_elit_t2_f2": _g + (1.0,), "robot_anti_swarm": _g + (.95,), "elite_raider_f1": _g + (1.0,), "elite_anti_tank_f1": _g + (1.0,), "robot_skirmisher": _g + (.6,), "robot_skirmisher_f2": _r("kecil", "mati_robot", .95),
        "ekstraktor_besi": _b("ekstraktor", "mati_bangunan", .9), "pompa_minyak": _b("pompa", "mati_bangunan", .9), "konverter_besi": _b("konverter", "mati_bangunan", .9), "konverter_besi_f2": _b("konverter", "mati_bangunan", .9), "radar": _b("radar", "mati_bangunan", .8), "menara_pertahanan": _b("", "mati_bangunan", .9), "menara_pertahanan_f2": _b("", "mati_bangunan", .9), "inti_komando": _b("inti", "mati_inti", 1.2), "inti_komando_f2": _b("inti", "mati_inti", 1.2)}
for _n in ("pabrik_kendaraan", "pabrik_robot"):
    for _f in ("", "_f2"): UNIT[_n + _f] = _b("pabrik", "mati_bangunan_besar", 1.1)
for _n in ("pabrik_t2_kendaraan", "pabrik_t2_robot"):
    for _f in ("", "_f2"): UNIT[_n + _f] = _b("pabrik_t2", "mati_bangunan_besar", 1.2)

# Peta -> (dekat tanah, tinggi, bagian kering, z mulai kering, z kering penuh, selingan). Kunci kosong = peta lain.
PETA = {"": ("suasana_hutan", "suasana_tinggi", "", 0, 0, ["gagak", "burung", "angin_hembus", "dentum_jauh", "dentum_jauh", "tembak_jauh"]),
        "puncakedit": ("suasana_hutan", "suasana_tinggi", "", 0, 0, ["gagak", "burung", "burung", "burung", "angin_hembus", "dentum_jauh", "dentum_jauh", "tembak_jauh"]),
        "sunderingpass": ("suasana_lembah", "suasana_tinggi", "suasana_kering", 120, -160, ["gagak", "burung", "angin_hembus", "angin_hembus", "dentum_jauh", "dentum_jauh", "tembak_jauh"])}
