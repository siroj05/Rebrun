"""Resep pangkalan: pompa, ekstraktor, konverter, radar, pabrik, inti komando, las, dan tanda mulai/selesai membangun.

Mesin bangunan = dengung bersih ditambah ketukan di atas keheningan, tanpa rekaman ruang mesin yang mendesis (user 2026-12-22)."""
from olah import *
from resep_ledakan import F, T, fsd, ac
from resep_roket import jadi, desing, nada_geser
from resep_gerak import putar, campur, selesai, putaran
def listrik(L, nada_, goyang=.1, benih=1):
    """Dengung listrik murni: tiap nada (Hz, kuat) dibulatkan ke putaran utuh supaya loop mulus."""
    q = acak(benih); t = np.arange(det(L)) / SR; w = lambda n: np.sin(2 * np.pi * n / L * t + q.uniform(0, 6.28)); return sum(a * w(round(f * L)) * (1 + goyang * w(k % 3 + 1)) for k, (f, a) in enumerate(nada_))

def buat(bagian="."):
    import re
    m = lambda n: re.search(bagian, n); H = {}
    def taruh(L, isi):
        z = np.zeros(det(L))
        for t, x, g in isi: np.add.at(z, (det(t) + np.arange(len(x))) % len(z), x * lin(g))
        return z
    besi = [lp(y, 3200, 2) for y in T("METLImpt_Metal hits against", pisah=.35, panjang=1.2, n=8) + T("386111", panjang=1.6) + T("386116", panjang=1.6)] if m("pabrik pabrik_t2 las_bangun ekstraktor pompa") else []
    logam = lambda k, r, lama, atas: lp(ekor(nada(ac(besi, k), r), lama, lama * .7), atas, 2)
    def mesin(nama, L, dengung, ketuk, kr, basah=-12):
        """Dengung pelan sebagai alas, ketukan (detik, suara, dB) sebagai isinya."""
        x = dengung / rms(dengung) * .1; y = taruh(L, ketuk); y = gema_loop(y, basah) * .1 if ketuk else 0; H[nama] = selesai(x + y, kr)
    if m("pompa"): mesin("pompa", 8, putaran("G14-07", 30, 8, .7, 300), [(t, x, g) for t in (.3, 2.3, 4.3, 6.3) for t, x, g in ((t, dentum(74, 44, .05, .13), 2), (t + .06, logam(1, .5, .5, 900), -7), (t + 1.05, dentum(58, 40, .06, .16), -3))], -22)
    if m("ekstraktor"): mesin("ekstraktor", 7, putaran("G14-07", 30, 7, .95, 360), [(t, x, g) for i, t in enumerate(np.arange(6) * 7 / 6 + .2) for t, x, g in ((t, dentum(96, 52, .04, .09), 1), (t + .02, logam(i, .62, .5, 1300), -4))], -22)
    if m("konverter"): mesin("konverter", 7, listrik(7, ((100, 1), (200, .5), (300, .24), (400, .12), (600, .04))), [], -23)
    if m("radar"):
        t = np.arange(det(1.9)) / SR; ping = nada_geser([880, 860], 1.9, (1, .12), 0) * np.exp(-t / .38) * (1 - np.exp(-t / .006)); mesin("radar", 8, listrik(8, ((60, 1), (120, .5), (180, .2))), [(.4, ping, -1), (.82, ping, -13), (1.24, ping, -21)], -24)
    if m("inti"): t = np.arange(det(8)) / SR; mesin("inti", 8, listrik(8, ((50, 1), (100, .55), (150, .3), (200, .16), (300, .06)), .14, 4) * (1 + .28 * np.sin(2 * np.pi * t / 4)), [], -23)
    if m("pabrik"): mesin("pabrik", 9, putaran("G14-07", 30, 9, 1.0, 420), [(t, logam(k, .8, 1.0, 2600), g) for k, (t, g) in enumerate(((.6, 3), (1.25, 0), (3.4, 2), (4.05, -1), (4.7, 1), (7.1, 2), (7.75, -1)))] + [(t, dentum(88, 46, .04, .1), g) for t, g in ((.6, 1), (3.4, 1), (7.1, 0))], -21, -9)
    if m("pabrik_t2"): mesin("pabrik_t2", 10, putaran("G14-07", 30, 10, .8, 380), [(t, logam(k + 2, .56, 1.5, 2000), g) for k, (t, g) in enumerate(((.5, 4), (2.9, 3), (4.1, 0), (6.4, 4), (8.6, 2)))] + [(t, dentum(72, 38, .05, .15), g) for t, g in ((.5, 3), (2.9, 2), (6.4, 3), (8.6, 1))], -20.5, -8)
    if m("las_bangun"):
        L = 7; las = [ambil(F("G32-12"), a, a + 7.6) for a in (54, 30)]; percik = hp(ambil(fsd("396240"), .2, 4.2), 1500); q = acak(31)
        a = lingkar(puncak(bersih(ganjil(las[0], det(L + .6)), 1.2, -14)), .6); p = np.zeros(det(L)); s = puncak(percik)
        for t, n in ((.2, 1.6), (2.3, 1.1), (3.9, 1.9), (6.1, .7)): w = ujung(s[det(q.uniform(0, 1.8)):][:det(n)], .05, .15); np.add.at(p, (det(t) + np.arange(len(w))) % len(p), w)
        pk = gema_loop(taruh(L, [(t, ekor(nada(ac(besi, k + 1), q.uniform(1.1, 1.35)), .6, .45), g) for k, (t, g) in enumerate(((1.75, 0), (2.05, -2), (3.6, 0), (3.88, -3), (5.6, -1), (5.86, 0), (6.9, -4)))])); H["las_bangun"] = selesai(putar(lambda q: lp(q, 4200, 2), campur((a, -4), (p, -2), (pk, 0))), -22, .6)
    U = lambda k, a, z: puncak(ambil(fsd(k) if k.isdigit() else F(k), a, z)); uap = [U("R17-35", 2, 4), U("R19-37", 1, 3)] if m("bangun|unit_keluar") else []
    if m("bangun_mulai"):
        pasir = T("R28-56", pisah=.4, panjang=1.0, n=6)[-4:]; sekop = T("DIRTMisc", pisah=.4, panjang=1.0)
        for i in range(3):
            x = tumpuk((nada(ac(pasir, i), .8), 0), (dentum(95, 42, .04, .1), -2), (ekor(nada(ac(besi_(), i), .7), 1.0, .8), -8, .05), (ekor(ac(sekop, i), .8, .5), -8, .34), (ekor(nada(ac(besi_(), i + 2), .9), .7, .5), -12, .52)); H[f"bangun_mulai_{i+1}"] = jadi(gema(jenuh(puncak(x), 1.4), -16, 1.2, 1.3, 3), -16, 1.6)
    if m("bangun_selesai"):
        pintu = [U("406197", .25, 2.4), U("R19-29", .55, 2.6), U("406197", .25, 2.4)]; nyala = [U("MOTRComb_Large", 1.0, 4), U("R29-07", 5.8, 9.2), U("MOTRComb_Large", 7, 10)]
        for i in range(3):
            t = np.arange(det(2.4)) / SR; naik = np.minimum(1, t / .9) * np.exp(-np.maximum(0, t - 1.3) / .5); x = tumpuk((ekor(nada(pintu[i], [.8, 1, .7][i]), 1.6, 1.2), 0), (dentum(88, 38, .05, .16), -6), (ganjil(nada(nyala[i], .9), len(t)) * naik, -3, .1), (nada_geser([70, 105, 140, 150], 2.0, (1, .5, .3, .2)) * naik[:det(2.0)], -14, .1), (lp(ekor(uap[i % 2], 1.2, 1.0), 2500, 2), -16, .45), (ekor(nada(ac(besi_(), i + 1), .8), .8, .6), -9, .0)); H[f"bangun_selesai_{i+1}"] = jadi(gema(jenuh(puncak(x), 1.4), -15, 1.4, 1.3, 4), -14.5, 2.8)
    if m("unit_keluar"):
        rel = [U("369924", .02, 2.0), U("406197", .25, 2.2), U("369924", 3.3, 5.2)]
        for i in range(3):
            x = tumpuk((ekor(nada(rel[i], [.85, 1.05, .8][i]), 1.4, 1.0), 0), (dentum(100, 46, .04, .1), -11), (lp(ekor(uap[i % 2], 1.1, .9), 2500, 2), -14, .12), (ekor(nada(ac(besi_(), i + 3), .85), .7, .5), -9, .3)); H[f"unit_keluar_{i+1}"] = jadi(gema(jenuh(puncak(x), 1.3), -15, 1.2, 1.3, 5), -15.5, 1.9)
    return H
_b = []
def besi_():
    if not _b: _b.extend(T("METLImpt_Metal hits against", pisah=.35, panjang=1.2, n=8) + T("METLCrsh_Heavy metal", pisah=.3, panjang=1.5, n=3))
    return _b
def gema_loop(x, basah=-10, lama=1.4):
    """Gema hall pada loop, ekornya melingkar."""
    y = signal.oaconvolve(np.concatenate([x, x]), ruang(lama, 1.4, 21))[len(x):2 * len(x)]; return (x + y * rms(x) / (rms(y) + 1e-9) * lin(basah)) / (rms(x) + 1e-9)
