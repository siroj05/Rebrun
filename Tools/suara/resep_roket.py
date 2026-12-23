"""Resep peluncur (bazoka, granat, roket), laser, siulan peluru jatuh, dan benturan peluru kecil."""
from olah import *
from resep_ledakan import F, T, fsd, ac, dari_jauh, JAUH_TEMBAK, jauh_asli
JAUH_ROKET = (-7, 0, -3, -9, -21)

def jadi(x, kr, panjang, pudar=.6): return ekor(setara(awal(x), kr), panjang, panjang * pudar)
def desing(lama, a, z, naik, habis, benih, bentuk=None):
    """Desir angin: derau pita yang naik lalu habis, tengah pita bisa bergeser."""
    n = det(lama); t = np.arange(n) / SR; w = acak(benih).standard_normal(n); x = bp(w, a, z); e = (1 - np.exp(-t / naik)) * np.exp(-np.maximum(0, t - naik * 2) / habis)
    if bentuk:
        g = np.interp(t / lama, np.linspace(0, 1, len(bentuk)), bentuk); y = np.zeros(n); m = 2048; j = np.hanning(m)
        for i in range(0, n - m, m // 2): f = g[i]; y[i:i + m] += bp(w[i:i + m], max(40, f * .55), min(20000, f * 1.6), 1) * j
        x = y
    return puncak(x * e)
def nada_geser(f, lama, harmoni=(1, .5, .3, .16), getar=0, laju=28, benih=1):
    """Nada bersiul: frekuensi mengikuti titik-titik f, harmoni, getar kasar seperti lubang nosel."""
    n = det(lama); t = np.arange(n) / SR; g = np.exp(np.interp(t / lama, np.linspace(0, 1, len(f)), np.log(f))); r = lp(acak(benih).standard_normal(n), 14, 1); g = g * (1 + .012 * r / rms(r)); p = 2 * np.pi * np.cumsum(g) / SR
    y = sum(a * np.sin(p * (k + 1) + k) for k, a in enumerate(harmoni)); return puncak(y * (1 - getar * .5 * (1 + np.sin(2 * np.pi * laju * t + 3 * np.sin(2 * np.pi * 3.1 * t)))))
def luncur(x, r0, r1):
    """Putar dengan kecepatan yang berubah dari r0 ke r1: nada meluncur."""
    r = np.linspace(r0, r1, int(len(x) / (.5 * (r0 + r1)))); return np.interp(np.cumsum(r) - r[0], np.arange(len(x)), lp(x, min(22000, 22000 / max(r0, r1, 1)), 2))

def buat(bagian="."):
    import re
    m = lambda n: re.search(bagian, n); H = {}
    if m("bazooka"):
        b = T("GUNArtl_Bazooka shooting", panjang=4.0) + T("G33-25", panjang=4.0) + T("GUNArtl_Bazooka shot", panjang=4.0); s = [puncak(ambil(F("FRWKComr_Fireworks rocket"), .1, 2.0)), puncak(ambil(fsd("151402"), 0, 3)), puncak(ambil(F("R28-35"), 1.0, 3.2))]
        for i in range(4):
            a = nada(b[[0, 4, 1, 8][i]], [1, 1.03, .96, 1.02][i]); c = nada(b[[5, 2, 6, 3][i]], .9); w = desing(1.6, 500, 6000, .03, .32, 30 + i, [2600, 1900, 1100, 700])
            x = tumpuk((tajam(segar(bersih(a, 1.3, -18), 6000, -6, i), 5), 0), (ekor(c, 1.6, 1.0), -7, .004), (ekor(ac(s, i), 1.2, .8), -9, .02), (w, -7, .015), (dentum(150, 58, .03, .1), -5), (retak(.003, 1500, 14000, benih=i), -9))
            x = jenuh(puncak(x), 1.9); H[f"bazooka_{i+1}"] = jadi(gema(x, -14, 1.8, 1.2, 3), -11.8, 2.6); H[f"bazooka_jauh_{i+1}"] = dari_jauh(x, 3.4, i, JAUH_ROKET, asli=jauh_asli(i + 6, 1.25), potong=3200)
    if m("granat"):
        g = [ambil(F("G33-29"), a, a + 1.0) for a in (3.6, 7.86, 12.11, 16.37, 20.62)] + [ambil(F("GUNArtl_Mortar fire"), a, a + 1.4) for a in (10.34, 1.01, 14.73)]
        for i in range(5):
            a = nada(awal(puncak(g[i])), [1, .95, 1.05, .98, 1.02][i]); x = tumpuk((tajam(a, 4), 0), (nada(awal(puncak(g[5 + i % 3])), 1.1), -6, .002), (dentum(230, 92, .02, .06), -2), (dentum(420, 190, .012, .03), -9), (desing(.5, 700, 5000, .01, .07, i), -13, .008), (retak(.002, 2500, 14000, benih=i), -13))
            x = satu_letupan(awal(jenuh(puncak(x), 1.7)), .8); H[f"granat_{i+1}"] = jadi(gema(x, -15, 1.3, 1.2, 4, 0), -13, 1.0)
            if i < 3: H[f"granat_jauh_{i+1}"] = dari_jauh(x, 2.2, i, (-5, 0, -4, -11, -24), -16, asli=jauh_asli(i + 8, 1.5))
    if m("roket_kecil"):
        s = [puncak(ambil(fsd(k), 0, 2.2)) for k in ("349785", "349788", "349786", "140715", "151402")] + [puncak(ambil(F("FRWKComr_Fireworks rocket"), .1, 2.0))]
        for i in range(5):
            w = desing(1.4, 700, 8000, .012, .24, 60 + i, [3800, 3000, 1700, 1000]); q = desing(1.1, 180, 900, .02, .2, 70 + i)
            x = tumpuk((awal(ac(s, i)), -3), (w, -2, .004), (q, -5, .006), (dentum(170, 74, .025, .07), -6), (retak(.003, 1200, 14000, benih=i), -6), (ekor(nada(T("GUNArtl_Bazooka shooting")[i % 3], 1.35), .8, .5), -7))
            x = jenuh(puncak(x), 1.8); H[f"roket_kecil_{i+1}"] = jadi(gema(x, -16, 1.4, 1.2, 5), -13, 1.7); 
            if i < 4: H[f"roket_kecil_jauh_{i+1}"] = dari_jauh(x, 2.6, i, JAUH_ROKET, -15.5, 3200)
    if m("roket_berat"):
        U = lambda k, a, z: puncak(ambil(fsd(k) if k.isdigit() else F(k), a, z)); api = [U("G43-13", 4, 7.4), U("AERORckt_V2", 8, 11.4), U("237974", .5, 3.9), U("AERORckt_Multiple", 2, 5.4)]; lepas = [U("GUNArtl_Bazooka shot", 0, 3), U("151402", 0, 3), U("GUNArtl_Bazooka shooting", 6.17, 9), U("G33-25", 10.43, 13), U("AERORckt_Small", 0, 1.8)]
        lewat = [U("R30-12", 1, 3.2), U("R18-04", 3.4, 5.8), U("FRWKComr_Many", 5, 8), U("R18-04", .2, 2.6), U("GUNArtl_Large shells", 2.6, 5.4)]; siul = [U("FRWKRec_Whistling", a, a + 2.4) for a in (.2, 3.2, 6.4, 9.0, 11.2)]
        for i in range(5):
            # Faksi 1: Nebelwerfer. Raungan sirene yang naik lalu turun, kasar dari lubang nosel, di atas semburan roket asli.
            u = [.94, 1.0, 1.07, .9, 1.03][i]; L = 2.5; h = nada_geser([300 * u, 560 * u, 760 * u, 700 * u, 520 * u, 380 * u], L, (1, .7, .5, .34, .22, .12), .55, 34 + i, i); h2 = nada_geser([330 * u, 610 * u, 840 * u, 760 * u, 560 * u, 400 * u], L, (1, .6, .4, .2), .4, 27 + i, 20 + i)
            t = np.arange(len(h)) / SR; e = (1 - np.exp(-t / .07)) * np.exp(-np.maximum(0, t - .4) / .6); k = lambda x, n=2.4: ekor(x, n, n * .75)
            x = tumpuk((k(nada(ac(lepas, i), u)), -1), (k(ac(api, i)), -5, .02), (k(nada(ac(lewat, i), .85)), -4, .06), (h * e, -9, .03), (h2 * e, -12, .04), (desing(L, 400, 7000, .03, .45, 80 + i, [3000, 2600, 1800, 1100, 700]), -7), (dentum(120, 46, .05, .16), -9)); x = lonceng(jenuh(puncak(x), 1.9), 2800, -2, .7)
            H[f"roket_berat_{i+1}"] = jadi(gema(x, -13, 1.9, 1.2, 6), -11.8, 2.9)
            # Faksi 2: Katyusha. Desis angin panjang dengan siulan tipis.
            u = [1, .93, 1.08, .97, 1.04][i]; y = tumpuk((k(nada(ac(lepas, i + 2), 1.1 * u)), -3), (k(nada(ac(lewat, i + 1), 1.05 * u)), 0, .03), (k(luncur(ac(siul, i), .75 * u, .5 * u)), -7, .03), (desing(2.3, 500, 9000, .05, .5, 90 + i, [2200, 4200, 3000, 1700, 900]), -4), (k(ac(api, i + 1)), -9, .02), (dentum(115, 46, .05, .14), -11)); y = jenuh(puncak(y), 1.8)
            H[f"roket_berat_f2_{i+1}"] = jadi(gema(y, -13, 1.9, 1.2, 7), -11.8, 2.7)
            if i < 4: H[f"roket_berat_jauh_{i+1}"] = dari_jauh(x, 3.8, i, (-7, 0, -1, -7, -20), -14, 3000); H[f"roket_berat_f2_jauh_{i+1}"] = dari_jauh(y, 3.6, i, (-9, 0, -1, -6, -18), -14, 3200)
    if m("laser_penembak"):
        z = [puncak(ambil(F("ELECZap_Machine"), a, a + 2.4)) for a in (.02, 6.9, 12.6)] + [puncak(ambil(F("G32-10"), 2.4, 5.0))]
        for i in range(3):
            t = np.arange(det(1.2)) / SR; s = nada_geser([5200, 2400, 900, 420, 260], 1.0, (1, .6, .35, .2), .3, 60, i) * np.exp(-np.arange(det(1.0)) / SR / .16)
            x = tumpuk((tajam(awal(ac(z, i)), 5), -2), (s, -9), (dentum(120, 42, .05, .2), -1), (retak(.005, 1500, 15000, benih=i), -3), (ekor(T("67519")[0], .9, .6), -5), (bp(acak(i).standard_normal(len(t)), 3000, 11000) * np.exp(-t / .22) * (.6 + .4 * np.sign(np.sin(2 * np.pi * 110 * t))) * .12, 0, .02))
            x = jenuh(puncak(x), 2.0); H[f"laser_penembak_{i+1}"] = jadi(gema(x, -12, 2.1, 1.0, 8), -11.2, 2.6); H[f"laser_penembak_jauh_{i+1}"] = dari_jauh(x, 3.4, i, (-6, 0, -2, -6, -16), -14, 3600)
    if m("siul_peluru"):
        # Siulan jatuh asli dari film perang; nadanya diluncurkan turun dan makin keras sampai detik benturan.
        U = lambda k, a, z: puncak(ambil(F(k), a, z)); r = [(U("R12-28", 2, 4.4), .62, .46), (U("G33-14", 3.6, 6.2), 1.2, .95), (U("R09-51", 7.2, 9.4), .85, .62), (U("EXPLDsgn_Bomb whine", 2, 5.6), 1.35, 1.0), (U("R12-28", 4.4, 6.8), .54, .38), (U("G33-14", 5.4, 7.45), 1.1, .85)]; udara = [U("R18-04", 3.4, 5.8), U("R18-04", .2, 2.6), U("GUNArtl_Large shells", 2.6, 5.4), U("R30-12", 1, 3.2)]
        for i, (x, r0, r1) in enumerate(r):
            L = 1.25; t = np.arange(det(L)) / SR; naik = .06 + .94 * (t / L) ** 1.8; x = tumpuk((ganjil(luncur(hp(x, 300), r0, r1), det(L)), 0), (ganjil(nada(ac(udara, i), 1.25), det(L)), -4)); H[f"siul_peluru_{i+1}"] = ujung(setara(x * naik, -15), .2, .06)
    if m("siul_roket"):
        U = lambda k, a, z: puncak(ambil(F(k), a, z)); r = [(U("FRWKComr_Many", 5, 8), 1.1, .85), (U("FRWKRec_Whistling", .2, 2.6), .7, .5), (U("FRWKComr_Many", .2, 3), 1.0, .8), (U("FRWKRec_Whistling", 6.4, 8.8), .62, .45)]; udara = [U("R30-12", 1, 3.2), U("AERORckt_Multiple", 2, 4.4), U("R18-04", .2, 2.6), U("R18-04", 3.4, 5.8)]
        for i, (x, r0, r1) in enumerate(r):
            L = 1.2; t = np.arange(det(L)) / SR; naik = .06 + .94 * (t / L) ** 1.6; x = tumpuk((ganjil(luncur(x, r0, r1), det(L)), -2), (ganjil(udara[i], det(L)), -1)); H[f"siul_roket_{i+1}"] = ujung(setara(x * naik, -15.5), .2, .06)
    if m("kena_peluru"): peluru(H)
    if m("kena_laser"): kena_laser(H)
    return H

def peluru(H):
    tanah = ambil(F("DIRTMvmt"), 0, 12); gali = T("DIRTMisc", pisah=.4, panjang=1.0); bata = T("G26-04", pisah=.3, panjang=1.0, n=8) + T("G26-06", pisah=.4, panjang=1.0, n=8); besi = T("BLLTImpt_Shooting gallery; hit", pisah=.4, panjang=1.4, n=14); riko = T("BLLTRico_Rifle", pisah=.5, panjang=2.2, n=6); batu = T("ROCKCrsh", pisah=.5, panjang=1.0, n=4)
    q = acak(77)
    for i in range(7):
        a = q.uniform(0, 10.5); butir = hp(tanah[det(a):det(a + .5)], 900); butir = puncak(butir) * np.exp(-np.arange(len(butir)) / SR / .12); t = np.arange(det(.2)) / SR; w = bp(q.standard_normal(len(t)), 260, 3200) * np.exp(-t / .016)
        x = tumpuk((puncak(w), 0), (dentum(190 * q.uniform(.9, 1.1), 88, .014, .03), -2), (butir, -9, .012), (ekor(nada(ac(gali, i), 1.3), .3, .25), -7), (retak(.0015, 2000, 9000, benih=i), -9)); H[f"kena_peluru_tanah_{i+1}"] = jadi(jenuh(puncak(x), 1.5), -16, .5)
    for i in range(7):
        a = ekor(nada(ac(besi, i * 2), q.uniform(.92, 1.12)), .42, .36); x = tumpuk((tajam(a, 5), 0), (ekor(nada(ac(besi, i * 2 + 1), 1.4), .2, .16), -7), (retak(.0012, 3000, 15000, benih=20 + i), -5), (dentum(260, 150, .01, .02), -7)); p = .5
        if i % 3 == 2:
            # Sesekali peluru memantul: desing nada turun sesudah letupnya dibuang.
            y = ac(riko, i // 3 * 2 + 1)[det(.13):det(1.0)]; y = hp(ujung(y, .05, .5), 900); x = tumpuk((x, 0), (puncak(y), -8, .03)); p = .95
        H[f"kena_peluru_baja_{i+1}"] = jadi(x, -15.5, p)
    for i in range(6):
        t = np.arange(det(.2)) / SR; w = bp(q.standard_normal(len(t)), 700, 7000) * np.exp(-t / .009); s = ekor(nada(ac(bata, i), 1.45), .5, .42)
        x = tumpuk((puncak(w), 0), (dentum(240, 120, .01, .022), -4), (s, -4, .015), (ekor(nada(ac(batu, i), 1.8), .25, .2), -5), (retak(.0015, 2500, 14000, benih=40 + i), -6)); H[f"kena_peluru_bangunan_{i+1}"] = jadi(jenuh(puncak(x), 1.4), -15.5, .6)

def kena_laser(H):
    from resep_ledakan import bahan, ledakan
    b = bahan(); desis = [puncak(ambil(F("ELECArc_Electrical arcing"), a, a + 1.6)) for a in (3.0, 9.5, 20.0)]
    for j, (muka, gelap) in enumerate((("tanah", 2), ("baja", -1), ("bangunan", 1))):
        for i in range(3):
            t = np.arange(det(.6)) / SR; isi = [(ac(desis, i + j)[:len(t)] * np.exp(-t / .09), -9), (bp(acak(i).standard_normal(len(t)), 4000, 13000) * np.exp(-t / .06) * .2, 0)]
            H[f"kena_laser_{muka}_{i+1}"] = ledakan(b, i + 3 * j, 1.1, (120, 54), -4, 1.9, keras_=-12, gelap=gelap, isi=isi)
