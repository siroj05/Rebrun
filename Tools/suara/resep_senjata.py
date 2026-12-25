"""Resep senjata ringan: senapan, SMG, senapan mesin, runduk. Sumber: Free Firearm Library (CC0), FSD50K (CC0), USC (CC0)."""
from olah import *
S = "senjata/Prepared SFX Library/"
def fsd(i): return f"fsd50k/{i}.wav"

def tembakan(p, dekat=True, lama=1.2, jeda=.25, buang=()):
    """Semua tembakan tunggal di satu berkas."""
    x = hp(baca(p), 30); x = x / np.abs(x).max(); on = [i for i in onset(x, 12, .05)]; H = []; akhir = -SR
    for i in on:
        if i - akhir > det(jeda) and np.abs(x[i:i + det(.05)]).max() > .3: H.append(i); akhir = i
    r = []
    for n, i in enumerate(H):
        if n in buang: continue
        z = min(H[n + 1] - det(.02) if n + 1 < len(H) else len(x), i + det(lama)); r.append(awal(x[max(0, i - det(.02)):z]))
    return r

def senapan(dekat, badan, benih, rendah=(165, 72), berat=-7, gigit=-9, gelap=0.0, panjang=.95, dorong=1.7):
    """Satu letusan: rekaman dekat + rekaman jarak sedang (badan dan ekor lapangan) + pukulan rendah + gigitan."""
    r = acak(benih); a = puncak(dekat); b = puncak(badan)
    x = tumpuk((a, 0), (b, -7, .003), (dentum(rendah[0] * r.uniform(.94, 1.06), rendah[1], .022, .045), berat), (retak(.003, 1800, 14000, benih=benih), gigit))
    x = lonceng(rak(x, 150, 2.5), 420, -3.5, .9); x = rak(lonceng(x, 3200, 2.0, 1.0), 9000, -1.5 - gelap, rendah=False)
    x = jenuh(tajam(x, 4), dorong); x = gema(x, -19, 1.1, 1.2, 3)
    return ekor(setara(awal(x), -12.5), panjang, .55)
def senapan_jauh(mentah, benih=1, panjang=1.9, target=JAUH_SENAPAN, basah=1):
    """Tembakan dari jauh: rekaman jarak sedang, gaung lereng panjang, pita nada disamakan dengan rekaman jauh asli."""
    x = gema(jenuh(puncak(mentah), 1.2), basah, 2.1, 1.1, 11 + benih % 4); x = ujung(lp(x, 5200, 1), .003, .01)
    return ekor(setara(cocokkan(x, target), -15), panjang, 1.0)
def asli_jauh(p, n, pisah=.9, panjang=2.6, target=None, pita_awal=0):
    """Rekaman yang memang direkam dari jauh, dibersihkan."""
    r = []
    for y, t in takes(p, pisah, panjang, n):
        y = bersih(y, 1.8, -24, contoh=None); y = cocokkan(y, target, .5) if target else y; r.append(ekor(setara(awal(y, .002, .08), -15), min(panjang, len(y) / SR), min(1.2, .5 * len(y) / SR)))
    return r

def buat():
    H = {}
    mosin, mosin2 = tembakan(S + "Mosin Nagant/M_21P.wav"), tembakan(S + "Mosin Nagant/M_26P.wav")
    aris, aris2 = tembakan(S + "Arisaka/E_25P.wav"), tembakan(S + "Arisaka/E_18P.wav")
    sks, sks2 = tembakan(S + "SKS/U_14P.wav"), tembakan(S + "SKS/U_19P.wav")
    m17, m172 = tembakan(S + "1917/B_24P.wav"), tembakan(S + "1917/B_16P.wav")
    tik, tik2 = tembakan(S + "Tikka/W_29P.wav"), tembakan(S + "Tikka/W_24P.wav")
    ak, ak2 = tembakan(S + "AK-47/C_28P.wav"), tembakan(S + "AK-47/C_31P.wav")
    cg, cg2 = tembakan(S + "Carl Gustav M45/G_31P.wav"), tembakan(S + "Carl Gustav M45/G_20P.wav")
    pp, pp2 = tembakan(S + "PPSh/P_30P.wav"), tembakan(S + "PPSh/P_16P.wav")
    ac = lambda L, i: L[i % len(L)]
    # Senapan regu infanteri faksi 1: letusan tunggal, serak, ekor lapangan pendek.
    for i in range(6):
        a = ac([mosin[0], aris[0], sks[0], mosin[1 % len(mosin)], sks[1 % len(sks)], sks[2 % len(sks)]], i); b = ac([mosin2[0], aris2[0], sks2[0], m172[0]], i)
        x = senapan(nada(a, [1, .97, 1.04, .94, 1.01, .97][i]), b, 20 + i); H[f"senapan_{i+1}"] = x
    # Karabin otomatis pengawal regu roket: lebih kering.
    for i in range(4):
        x = senapan(nada(ac(ak + sks, i), [.98, 1.03, .95, 1.0][i]), ac(ak2, i), 40 + i, (180, 85), -9, -8, 1.0, .7); H[f"karabin_{i+1}"] = x; H[f"karabin_jauh_{i+1}"] = senapan_jauh(nada(ac(ak2, i), [1, .95, 1.05, .98][i]), i)
    # Senapan runduk: retakan supersonik, badan besar, gaung panjang.
    for i in range(4):
        a = ac([tik[0], m17[0], mosin[2 % len(mosin)], tik[-1]], i); b = ac([tik2[0], m172[0], mosin2[1 % len(mosin2)]], i)
        x = tumpuk((senapan(nada(a, [.9, .92, .88, .95][i]), nada(b, .9), 60 + i, (140, 52), -3, -7, 0, 1.6, 2.1), 0), (gema(ekor(puncak(nada(b, .82)), .8, .4), -2, 2.6, 1.5, 7), -13, .02))
        x = ekor(setara(x, -11.5), 2.4, 1.6); H[f"senapan_runduk_{i+1}"] = x; H[f"senapan_runduk_jauh_{i+1}"] = senapan_jauh(nada(b, .84), i, 2.8, (-9, 0, -1, -4, -15), 2)
    # Robot raider: senapan berat setengah otomatis.
    for i in range(5):
        x = senapan(nada(ac(ak + mosin, i), [.84, .87, .82, .8, .86][i]), nada(ac(ak2 + mosin2, i), .85), 80 + i, (150, 60), -4, -9, 1.5, .8, 2.0); H[f"senapan_berat_{i+1}"] = x; H[f"senapan_berat_jauh_{i+1}"] = senapan_jauh(nada(ac(ak2 + mosin2, i), .82), i, 1.7, (-8, 0, -2, -6, -18))
    import glob
    def cari(pola): return sorted(glob.glob(pola, recursive=True))[0].replace("\\", "/")
    J = asli_jauh(cari("usc-gold/**/G35-08-*.wav"), 4) + asli_jauh(cari("usc-red/**/R12-09-*.wav"), 3) + asli_jauh(cari("usc-gold/**/G35-18-*.wav"), 2)
    for i, x in enumerate(J[:8]): H[f"senapan_jauh_{i+1}"] = x
    otomatis(H, dict(ak=ak, ak2=ak2, aris=aris, cg=cg, cg2=cg2, pp=pp, pp2=pp2, sks=sks, mosin=mosin, m17=m17, mosin2=mosin2, m172=m172, mesin=ambil(cari("usc-red/**/R12-18-*.wav"), 0, 14)))
    return H

def rentetan(laju, isi, jeda, benih):
    """Waktu tembak: rentetan berisi `isi` tembakan dengan jeda di antaranya. Kembali: waktu, panjang loop, awal tiap rentetan."""
    r = acak(benih); t = 0.0; W, A = [], []
    for n, j in zip(isi, jeda):
        A.append(round(t, 3))
        for _ in range(n): W.append(t); t += 1 / laju * r.uniform(.97, 1.03)
        t += j
    return W, t, A
def rangkai(x, blok, jumlah, sela, turun=10, benih=9):
    """Loop dari rentetan asli: letusannya dipotong satu per satu, lalu ditaruh tepat tiap `sela` detik. blok = detik mulai letusan yang berurutan di rekamannya.
    turun = dB peluruhan tiap letusan sampai letusan berikutnya: makin besar makin tegas, makin kecil makin menderu."""
    r = acak(benih); s = det(.005); m = det(sela) + s; y = np.zeros(det(jumlah * sela)); k = np.sin(np.linspace(0, np.pi / 2, s)) ** 2; W = []; akhir = -1
    w = lin(-turun * np.clip((np.arange(m) - s - det(.012)) / det(sela - .012), 0, 1)); w[:s] *= k; w[-s:] *= k[::-1]
    while len(W) < jumlah:
        u = r.permutation(len(blok)).tolist(); u = u[1:] + u[:1] if u[0] == akhir else u; akhir = u[-1]; W += [t for j in u for t in blok[j]]
    for i, t in enumerate(W[:jumlah]):
        a = x[det(t) - s:det(t) - s + m] * w; np.add.at(y, (det(i * sela) - s + np.arange(m)) % len(y), a / rms(a) * lin(r.uniform(-.7, .7)))
    return y
# Detik mulai letusan di USC R12-18 (senapan mesin, 850 per menit). Hanya letusan yang jarak ke letusan berikutnya cukup panjang.
MESIN_ASLI = ((.4246, .5152, .5866), (.7662,), (1.8384, 1.911), (2.7877, 2.8627, 2.9284), (4.52, 4.5915, 4.6605), (8.1951, 8.2652, 8.3319), (8.838,), (8.9688,), (9.3551,), (9.5018,), (9.9198,), (11.9359, 12.0041, 12.0778), (12.9539, 13.0232))
MULAI = {}
def otomatis(H, T):
    def siap(L, r, rendah, berat, dorong, benih, panjang=.4): return [senapan(nada(x, r * (1 + .02 * (i - 1))), nada(L[(i + 1) % len(L)], r), benih + i, rendah, berat, -9, 1.0, panjang, dorong) for i, x in enumerate(L)]
    def jadi(nama, lapis, lama, awal_, jauh_target=JAUH_SENAPAN, keras_=-12.5, tail=None, tambahan=None, turun_jauh=0):
        x = np.sum([ganjil(l, det(lama)) for l in lapis], 0); y = signal.oaconvolve(np.concatenate([x, x]), ruang(.9, 1.2, 3))[det(lama):2 * det(lama)]; x = x + y * rms(x) / rms(y) * lin(-15)
        if tambahan is not None: x = x / keras_lin(x) + tambahan
        H[nama] = setara(jenuh(puncak(x), 1.5), keras_); MULAI[nama] = awal_
        j = signal.oaconvolve(np.concatenate([x, x, x]), ruang(2.0, 1.2, 12))[2 * det(lama) - 0:3 * det(lama)]; j = x / rms(x) * .8 + j / rms(j); j = cocokkan(lp(np.concatenate([j, j]), 5000, 1), jauh_target)[det(lama):2 * det(lama)]; H[nama + "_jauh"] = setara(j, -15.5); MULAI[nama + "_jauh"] = awal_
        if tail is not None:
            H[nama + "_ekor"] = ekor(setara(gema(ekor(tail, .5, .3), -9, 1.5, 1.1, 6), keras_), 1.3, .9)
            H[nama + "_ekor_jauh"] = ekor(setara(cocokkan(gema(ekor(tail, .5, .3), 2, 2.1, 1.1, 13), jauh_target), -16), 2.0, 1.2)
    keras_lin = lambda x: lin(keras(x)) * 3
    # Regu infanteri faksi 1 menembak bergantian: dua senapan otomatis.
    a = siap(T["ak"] + T["sks"][:2], 1.0, (175, 80), -12, 1.8, 100); W1, L, A = rentetan(9.2, [5, 7, 4, 8, 6], [.28, .36, .24, .42, .3], 1); W2, _, _ = rentetan(8.6, [4, 6, 7, 5, 6], [.35, .3, .38, .3, .3], 2)
    jadi("regu_otomatis", [beruntun(a, W1, L, 1), beruntun(a, W2, L, 2) * .55], L, A, tail=a[0])
    # Pelempar timah regu elite faksi 1 (9 mm) dan regu infanteri faksi 2 (PPSh).
    c = siap(T["cg"], 1.0, (190, 95), -13, 1.7, 120); W = [rentetan(9.4, [6, 8, 5, 7, 6], [.25, .3, .28, .34, .26], 3 + k) for k in range(3)]; L = W[0][1]
    jadi("smg_f1", [beruntun(c, w[0], L, 5 + k) * [1, .7, .5][k] for k, w in enumerate(W)], L, W[0][2], tail=c[0])
    c = siap(T["pp"], 1.0, (200, 100), -13, 1.8, 140); W = [rentetan(14.6, [9, 12, 8, 14, 10], [.24, .3, .26, .34, .28], 8 + k) for k in range(3)]; L = W[0][1]
    jadi("smg_f2", [beruntun(c, w[0], L, 9 + k, potong=.26) * [1, .7, .45][k] for k, w in enumerate(W)], L, W[0][2], tail=c[1])
    # Senapan mesin kendaraan: faksi 1 cepat merobek, faksi 2 lebih lambat dan berat.
    m = siap(T["mosin"] + T["ak"][:2] + T["m17"], 1.02, (160, 78), -11, 2.0, 160, .3); W1, L, A = rentetan(18.5, [16, 9, 21, 12], [.42, .34, .5, .4], 15)
    jadi("mg_f1", [beruntun(m, W1, L, 15, .0012, .2)], L, A, tail=m[0])
    m = siap(T["m17"] + T["mosin"][:2] + T["sks"][:2], .9, (145, 66), -9, 2.0, 180); W1, L, A = rentetan(8.8, [9, 6, 12, 7], [.38, .32, .44, .36], 16)
    jadi("mg_f2", [beruntun(m, W1, L, 16, .002, .3)], L, A, tail=m[0])
    # Senapan mesin berat 12,7 mm (robot anti-kerumunan faksi 2, penyerbu faksi 2).
    m = siap(T["m17"] + T["mosin"] + T["m172"], .74, (120, 52), -5, 2.4, 200, .5); W1, L, A = rentetan(9.6, [10, 14, 8, 12], [.3, .34, .28, .34], 17)
    jadi("mg_berat", [beruntun(m, W1, L, 17, .002, .36)], L, A, (-6, 0, -2, -5, -18), -12, tail=m[0])
    # Regu anti-kerumunan faksi 1: tiga laras sangat rapat, terdengar seperti kain robek.
    m = siap(T["mosin"] + T["cg"] + T["ak"][:2], 1.1, (170, 88), -13, 2.0, 220, .25); W1, L, A = rentetan(27, [24, 34, 18, 28], [.3, .36, .28, .34], 18)
    jadi("mg_robek", [beruntun(m, W1, L, 18, .001, .14)], L, A, tail=m[0])
    # MG34 (robot anti-kerumunan faksi 2): lajunya 900 per menit seperti aslinya. Badannya letusan dari rentetan senapan mesin asli, retaknya dari senapan militer sekelas pelurunya.
    # Hanya tembakannya (user 2026-12-25): tanpa pukulan rendah, dengung motor, selongsong, atau bunyi besi. Bunyi kecil sesudah letusan terakhir dibuang dari ekornya. Ekor wajib mulai dari nol: pemutarnya membaca sampel pertama lagi di ujung klip, jadi terdengar "tik".
    M = T["mosin"] + T["m17"] + T["aris"]; m = [senapan(nada(x, 1 + .015 * (i % 3 - 1)), M[(i + 1) % len(M)], 260 + i, (172, 90), -60, -9, .3, .3, 2.2) for i, x in enumerate(M)]; sela, n = 1 / 15, 60; satu = lambda x: x / rms(x[:det(.05)])
    a, b = rangkai(T["mesin"], MESIN_ASLI, n, sela), beruntun(m, [i * sela for i in range(n)], n * sela, 21, .0006, .12, 1.0); e = tumpuk((satu(m[1]), 3), (satu(ujung(satu_letupan(T["mesin"][det(4.6605):det(5.4605)], 1.3), .001, .3)), 0))
    jadi("mg34", [a / rms(a), b / rms(b) * lin(3)], n * sela, [0, 1, 2, 3], (-9, 0, -1, -4, -16), -12, tail=e); H["mg34_ekor"] = ekor(setara(gema(ekor(e, .8, .4), -13, 1.5, 1.1, 6), -12), 1.3, .9)
    # Gatling: sangat rapat tanpa jeda, di atas rekaman meriam rantai asli, plus dengung tipis motor laras.
    m = siap(T["mosin"] + T["ak"] + T["m17"], .95, (150, 66), -9, 2.1, 240, .4); W1, L, A = rentetan(22, [66], [0], 19); t = np.arange(det(L)) / SR; k = lambda f: np.round(f * L) / L
    d = sum(np.sin(2 * np.pi * k(f) * t + p) * g for f, g, p in ((143, .5, 0), (286, 1, 1), (572, .6, 2), (858, .35, .4), (1716, .22, 1.3), (2288, .12, .7))); d *= 1 + .25 * np.sin(2 * np.pi * k(22) * t)
    r = lingkar(ambil(fsd("67581"), .05, .05 + L + .3), .3); r = puncak(tajam(r, 3)); a = beruntun(m, W1, L, 19, .001, .22); jadi("gatling", [a / rms(a), ganjil(r, det(L)) / rms(r) * .7], L, [0, .7, 1.5, 2.2], tail=None, tambahan=d * .009)
    n = det(1.25); t = np.arange(n) / SR; f = np.exp(-t / .55); g = np.sin(2 * np.pi * np.cumsum(286 * f) / SR) + .6 * np.sin(2 * np.pi * np.cumsum(572 * f) / SR + 1) + .3 * np.sin(2 * np.pi * np.cumsum(1716 * f) / SR)
    q = tumpuk((ekor(gema(ekor(m[0], .5, .3), -9, 1.4, 1.1, 6), 1.3, .9), 0), (bp(g, 120, 6000) * np.exp(-t / .5), -29, .02)); H["gatling_ekor"] = ekor(setara(q, -12.5), 1.4, .8)
    H["gatling_ekor_jauh"] = ekor(setara(cocokkan(gema(ekor(m[0], .5, .3), 2, 2.1, 1.1, 13), (-6, 0, -2, -5, -18)), -16), 2.0, 1.2)
