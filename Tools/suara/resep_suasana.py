"""Resep suasana peta (angin, hutan, burung, dentum jauh) dan bunyi antarmuka. Rekaman alam: National Park Service."""
from olah import *
from resep_ledakan import F, T, fsd, ac, jauh_asli
from resep_roket import jadi, nada_geser, desing
N = "nps/"; B = "fsd50k-burung/"
def st(p, a, L, bawah=70, r=1.0):
    x = ambil(p, a, a + L * r + .1, bawah, mono=False); return nada(x, r) if r != 1 else x
def lebar(x, ms=11):
    """Mono jadi stereo lebar: dua sisi memakai jeda dan saringan berbeda."""
    a = x + .5 * np.roll(bp(x, 300, 6000), det(ms / 1000)); b = x - .5 * np.roll(bp(x, 300, 6000), det(ms / 1000)); return np.stack([a, b], 1)
def hampar(*lapis):
    n = min(len(x) for x, _ in lapis); y = sum(x[:n] / (rms(x[:n]) + 1e-9) * lin(g) * .05 for x, g in lapis); return y
def loop2(x, sambung=3.0): return lingkar(x, sambung)
def setel(x, target): return batas(x * lin(target - db(rms(x))), .6)

def buat(bagian="."):
    import re
    m = lambda n: re.search(bagian, n); H = {}
    # Alas = angin pelan saja, tanpa nada tinggi (user 2026-12-22: "suara burung sangat noise"). Burungnya klip bersih yang disebar game.
    angin = lambda x, atas, ms=3500: rata(lp(lp(x, atas, 2), atas * 2, 4), ms, 4)
    TUNDRA, LAWN, GEM = N + "romo-TundraAmbientROMO6916MedicineBowTrailFinal1.mp3", N + "romo-ForestAmbientNearLawnLakeROMO52616Final1.mp3", N + "romo-WindAmbientGemLakeROMO52516Final1.mp3"
    if m("suasana_hutan"): H["suasana_hutan"] = setel(loop2(hampar((angin(st(LAWN, 26, 51, 60), 520), 0), (angin(st(TUNDRA, 14, 51, 60), 420), -4))), -31)
    if m("suasana_lembah"): H["suasana_lembah"] = setel(loop2(hampar((angin(st(TUNDRA, 20, 51, 60), 480), 0), (angin(st(LAWN, 30, 51, 60), 420), -6))), -31)
    if m("suasana_kering"): H["suasana_kering"] = setel(loop2(hampar((angin(st(TUNDRA, 30, 41, 60), 560), 0), (angin(lebar(ganjil(ambil(F("WIND_Whistling"), 1, 45, 90), det(41)), 17), 640), -6))), -30.5)
    if m("suasana_tinggi"): H["suasana_tinggi"] = setel(loop2(hampar((angin(st(TUNDRA, 14, 41, 50, .8), 420), 0), (angin(st(GEM, 22, 41, 60, .85), 380), -7))), -30)
    def panggil(nama, isi, bawah, atas, kr, basah):
        """isi: (rekaman, mulai, akhir). Hanya kicaunya yang diambil, lalu diberi gaung hutan."""
        for k, (p, a, z) in enumerate(isi): x = kicau(ambil(p, a, z, 60), bawah, atas); x = hp(x, bawah * .7); H[f"{nama}_{k+1}"] = ekor(setara(gema(ujung(puncak(x), .02, .15), basah, 2.0, 1.5, 16), kr, .4), z - a + 1.3, 1.3)
    if m("gagak"): panggil("gagak", ((N + "romo-sounds-commonraven-romo-CORAROMO6242015MoraineParkCampground.mp3", 3.8, 7.6), (N + "romo-sounds-commonraven-romo-CORAROMO5312016PineridgeCampsite1.mp3", 32.3, 36), (B + "346318.wav", 0, 2.7), (B + "67356.wav", 0, 4), (B + "250095.wav", 0, 4)), 450, 5000, -25, -11)
    if m("burung"): panggil("burung", ((B + "429156.wav", 0, 1.6), (B + "164489.wav", 0, 3.4), (B + "164483.wav", 0, 4.5), (B + "235175.wav", .8, 3.6), (B + "427040.wav", 6, 8.2), (B + "98447.wav", 0, 3.9), (B + "397061.wav", 5.8, 10.2), (B + "241333.wav", 20.5, 22.4), (B + "394851.wav", 5.8, 10), (B + "98450.wav", 2.5, 7), (F("R30-39"), 1.7, 6.5), (F("R04-34"), 6.2, 8.5)), 1400, 10000, -25, -13)
    if m("angin_hembus"):
        for i, (p, a) in enumerate(((TUNDRA, 34), (LAWN, 48), (GEM, 40), (TUNDRA, 60))):
            x = lp(lp(ambil(p, a, a + 6.5, 80), 520, 2), 1000, 4); t = np.linspace(0, 1, len(x)); H[f"angin_hembus_{i+1}"] = setara(x * np.sin(np.pi * t) ** 1.6, -26, .4)
    if m("dentum_jauh"):
        for i in range(7):
            x = lp(jauh_asli(i + 1, .8, i % 2 == 0), 700, 2); H[f"dentum_jauh_{i+1}"] = ekor(setara(gema(puncak(x), 0, 3.4, 2.2, 23, 0), -21, .5), 6.0, 4.0)
    if m("tembak_jauh"):
        for i, (k, a, z) in enumerate((("AMBWar_Distant pistol", 1, 6), ("R12-17", 6, 11), ("R22-08", 8, 14), ("AMBWar_Medium battle", 10, 16))):
            x = lp(ambil(F(k), a, z, 150), 1500, 2); H[f"tembak_jauh_{i+1}"] = ujung(ekor(setara(gema(puncak(x), 2, 2.8, 1.8, 24), -23, .5), z - a + 1.5, 2.2), .6, .1)
    if m("gemuruh_perang"):
        a = ganjil(ambil(F("AMBWar_Barrage with many cannons"), 0, 34, 35), det(34)); b = ganjil(ambil(F("R22-07"), 6, 40, 40), det(34)); c = ganjil(ambil(F("AMBWar_Battle background with heavy"), 4, 38, 40), det(34)); x = [lp(rata(y, 1500, 8), 520, 2) for y in (a, b, c)]
        g = lambda y, s: signal.oaconvolve(y, ruang(2.8, 2.4, s))[:len(y)]; y = [x[i] / rms(x[i]) for i in range(3)]; kiri = y[0] + .8 * y[1] + .5 * y[2]; kanan = np.roll(y[0], det(.021)) * .8 + y[1] * .6 + y[2]
        H["gemuruh_perang"] = setel(loop2(np.stack([kiri / rms(kiri) + g(kiri, 25) / rms(g(kiri, 25)), kanan / rms(kanan) + g(kanan, 26) / rms(g(kanan, 26))], 1)), -22)
    antarmuka(H, m); return H

def antarmuka(H, m):
    if not m("ui_|pilih_"): return
    U = lambda k, a, z: puncak(ambil(fsd(k) if k.isdigit() else F(k), a, z)); klik = T("MECHLock", pisah=.3, panjang=.5, n=10)[-6:]; kunci = T("R18-26", pisah=.3, panjang=.6, n=10); kokang = [U("R12-26", .76, 1.5), U("R12-26", 6.5, 7.4), U("R12-26", 12.3, 13.0), U("R12-24", 2.0, 2.7)]; besi = T("METLImpt_Metal hits against", pisah=.35, panjang=.8, n=6)
    k = lambda n, x, kr, L, pudar=.7: H.__setitem__(n, ujung(ekor(setara(awal(x), kr, .6), L, L * pudar), .001, .01)); d = lambda f, h, g: (dentum(f, f * .6, .012, h), g)
    for i in range(2): k(f"ui_klik_{i+1}", tumpuk((nada(ac(klik, i), 1.15), 0), d(320, .012, -8)), -22, .12)
    for i in range(3): k(f"ui_jalan_{i+1}", tumpuk((nada(ac(kunci, i + 1), 1.0), 0), (hp(desing(.09, 1200, 5000, .004, .03, i), 900), -12, .03), d(210, .02, -7)), -21, .22)
    for i in range(3): k(f"ui_serang_{i+1}", tumpuk((kokang[[0, 2, 3][i]], 0), d(150, .03, -6)), -20, .42)
    t = np.arange(det(.32)) / SR; g = sum(np.sin(2 * np.pi * f * t) / (n + 1) for n, f in enumerate((132, 264, 396, 528))) * ((t < .09) | ((t > .15) & (t < .25))); k("ui_gagal", tumpuk((lp(g, 1200) * .5, 0), (ac(klik, 3), -10)), -22, .34, .3)
    for i in range(2): k(f"ui_tempatkan_{i+1}", tumpuk((nada(ac(T("R28-56", pisah=.4, panjang=.8, n=6)[-4:], i), 1.0), 0), (ekor(nada(ac(besi, i), .9), .4, .3), -9), d(120, .05, -3)), -17, .5)
    # Radio: bunyi hubung pendek lalu dua nada peringatan.
    t = np.arange(det(.95)) / SR; s = lambda f, a, z: np.sin(2 * np.pi * f * t + .8 * np.sin(2 * np.pi * f * 2 * t)) * ((t > a) & (t < z)); n_ = bp(acak(5).standard_normal(len(t)), 500, 3500) * ((t < .1) | (t > .84)) * .25; k("ui_diserang", bp(s(740, .12, .3) + s(560, .34, .52) + s(740, .58, .74) + n_, 350, 3800), -19, .95, .15)
    for i in range(4): k(f"pilih_regu_{i+1}", tumpuk((nada(kokang[i], 1.05), -3), (ujung(U("R28-36", 7.2 + 1.3 * i, 7.75 + 1.3 * i), .03, .2), -2, .03), d(180, .025, -9)), -19.5, .55)
    mesin_ = lambda a, r, L: (lambda x, t: lp(x, 420, 4) * np.minimum(1, t / .05) * np.exp(-np.maximum(0, t - .2) / .14))(ganjil(nada(U("G14-07", a, a + L * r + .1), r), det(L)), np.arange(det(L)) / SR)
    for i, (a, r) in enumerate(((31, 1.2), (33, 1.4), (35, 1.0))): k(f"pilih_kendaraan_{i+1}", tumpuk((puncak(mesin_(a, r, .7)), -4), (nada(ac(kunci, i + 2), .85), -2), (lp(ekor(nada(ac(besi, i), .8), .35, .3), 3500), -8), (dentum(110, 66, .05, .035), -5)), -21, .7)
    for i in range(3): k(f"pilih_robot_{i+1}", tumpuk((nada(ac(kunci, i + 5), 1.1), -1), (lp(ekor(nada(ac(besi, i + 2), .75), .4, .3), 4000), -5, .06), (nada(ac(klik, i + 1), .9), -6, .13), (dentum(130, 78, .05, .03), -5)), -21, .45)
    for i in range(2): k(f"pilih_bangunan_{i+1}", tumpuk((nada(ac(kunci, i + 4), .7), 0), (ekor(nada(ac(besi, i + 1), .6), .5, .4), -7), d(95, .06, -3), (hp(desing(.25, 800, 5000, .02, .07, 9 + i), 700), -18, .05)), -18.5, .6)
    # Akhir laga, tanpa musik: menang = salvo jauh menggema, kalah = satu dentum besar yang meluruh lama.
    if m("ui_menang"): x = tumpuk(*[(jauh_asli(i, .9), -i * .5, t) for i, t in enumerate((0, .95, 1.9))]); H["ui_menang"] = ekor(setara(gema(puncak(x), -2, 3.2, 1.6, 27), -15), 6.5, 3.5)
    if m("ui_kalah"): x = tumpuk((jauh_asli(1, .62, True), 0), (dentum(60, 26, .3, .9), -3)); H["ui_kalah"] = ekor(setara(gema(puncak(x), -3, 3.4, 2.2, 28, 0), -15), 6.5, 4.0)
