"""Resep unit dan bangunan hancur: satu ledakan, makin besar unitnya makin rendah dan panjang.

User 2026-12-22: tidak ada puing, runtuhan, ledakan susulan, atau bunyi lain sesudah ledakannya."""
from olah import *
from resep_ledakan import F, T, fsd, ac, bahan, ledakan, dari_jauh, jauh_asli, JAUH_LEDAK
from resep_roket import jadi

def buat(bagian="."):
    import re
    m = lambda n: re.search(bagian, n); H = {}; b = bahan(); api = [puncak(ambil(F(k), a, z)) for k, a, z in (("EXPLReal_Napalm bomb explosion", .4, 6), ("EXPLReal_Nitrate vault", .5, 6))]
    if m("mati_prajurit"):
        for i in range(6):
            q = acak(600 + i); a = nada(ac(b["ledak"], i + 1), 1.5 * q.uniform(.93, 1.08)); x = tumpuk((ekor(tajam(a, 4), .5, .42), 0), (dentum(170, 78, .02, .05), -4), (retak(.003, 1200, 12000, benih=i), -8))
            H[f"mati_prajurit_{i+1}"] = jadi(gema(satu_letupan(awal(jenuh(puncak(x), 1.5)), .6), -18, 1.1, 1.3, 3, 0), -14.5, 1.0)
    # (nama, nada, pukulan rendah, dB, detik, klip, keras, badan): badan kedua dan bola api meledak bersamaan dengan letupan utamanya.
    for nama, r, sub, berat, pjg, n, kr, badan in (("mati_ringan", 1.12, (115, 52), -3, 2.4, 4, -11.5, "ledak_badan"), ("mati_sedang", 1.0, (105, 46), -1, 3.0, 4, -11, "ledak_badan"), ("mati_berat", .88, (96, 40), 0, 3.6, 3, -10.5, "ledak_badan"), ("mati_super", .74, (84, 34), 2, 4.8, 3, -10, "ledak_raksasa"),
                                                    ("mati_robot", 1.06, (112, 50), -3, 2.5, 4, -11.5, "ledak_badan"), ("mati_robot_berat", .9, (98, 41), 0, 3.4, 3, -10.8, "ledak_badan"), ("mati_energi", .78, (88, 35), 2, 4.8, 3, -10, "ledak_raksasa"),
                                                    ("mati_bangunan", .95, (105, 45), 0, 3.6, 3, -11, "ledak_badan"), ("mati_bangunan_besar", .8, (90, 36), 2, 4.8, 3, -10.3, "ledak_raksasa"), ("mati_inti", .66, (76, 30), 3, 7.0, 2, -9.8, "ledak_raksasa")):
        if not m(nama): continue
        for i in range(n):
            s = i * 2 + int(r * 10) + len(nama); isi = [(nada(ac(b["ledak_badan"], s + 5), r * .9), -5, .004), (nada(ac(api, s), r), -10)]
            if nama == "mati_energi": t = np.arange(det(1.6)) / SR; isi.append((np.sin(2 * np.pi * np.cumsum(36 + 95 * np.exp(-t / .3)) / SR) * np.exp(-t / .5), -2))   # hentakan inti energinya
            x = ledakan(b, s, r, sub, berat, pjg, badan=badan, keras_=kr, gigit=-6, isi=isi); H[f"{nama}_{i+1}"] = x
            if i < 3: H[f"{nama}_jauh_{i+1}"] = dari_jauh(x, min(6.5, pjg + 1.2), i, JAUH_LEDAK, -13.5 if nama == "mati_inti" else -14, 2200, jauh_asli(i + int(r * 7), .7 + .3 * r, True))
    return H
