"""Resep railgun (robot skirmisher dan Heavy Tank faksi 2). Sumber: tembakan railgun asli dari DVIDS 144231 (domain publik, Angkatan Laut AS) dan FSD 162260 (CC0), dengung kapasitor FSD 410559 dan percik listrik FSD 396240 (CC0).

Dua bunyi: `railgun_isi` (mengisi daya 0,9 detik, dengungnya naik) lalu `railgun` (satu letusan). Letusan aslinya dibiarkan alami, hanya diberi cambukan listrik dan pukulan rendah.
Railgun Heavy Tank (`railgun_berat_isi`, `railgun_berat`, 2026-12-27) memakai rekaman yang sama: nadanya seperlima lebih rendah, pukulan rendahnya lebih panjang, dan dayanya diisi 1,5 detik.
Jangan menambah nada jatuh ("pyew") di letusannya: langsung terdengar seperti pistol laser mainan.
"""
from olah import *
R = "rel/"; ISI = .9                                                          # sama dengan `windup` senjatanya di Recoil
NADA = ((0, 1406), (.25, 2191), (.5, 2367), (.75, 2625), (1.0, 2941), (1.25, 3316), (1.5, 3785), (1.75, 4406), (2.0, 5226), (2.25, 6316), (2.5, 7804))   # nada dengung kapasitor di rekamannya: detik, Hz

def putar(x, mulai, tuju):
    """Putar dengungnya dengan laju yang berubah terus sehingga nadanya mengikuti kurva `tuju` (Hz)."""
    k = 4; y = signal.resample_poly(x, k, 1); t, f = np.array(NADA, float).T; p = mulai; P = np.empty(len(tuju))
    for i in range(0, len(tuju), 32): q = p + np.cumsum(tuju[i:i + 32] / np.interp(p, t, f)) / SR; P[i:i + 32] = q; p = q[-1]
    P = np.clip(P * SR * k, 1, len(y) - 3); i = P.astype(int); u = P - i; a, b, c, d = (y[i + j] for j in (-1, 0, 1, 2))
    return b + .5 * u * (c - a + u * (2 * a - 5 * b + 4 * c - d + u * (3 * (b - c) + d - a)))
def isi(dengung, percik, benih, atas=1500, bawah=120, tahan=.05, lama=None):
    """Mengisi daya: dengung naik, geram tiga oktaf di bawahnya, percik listrik yang bergetar mengikuti lilitannya dan makin rapat."""
    lama = lama or ISI; n = det(lama + tahan); t = np.arange(n) / SR; u = np.minimum(1, t / lama); F = bawah * (atas / bawah) ** (u ** 1.15) * (1 + .004 * np.sin(2 * np.pi * 27 * t) * u); getar = .7 + .3 * np.sin(2 * np.pi * np.cumsum(50 + 70 * u) / SR)
    s = hp(ganjil(percik[det(acak(benih).uniform(.2, 1.6)):], n), 1600); x = tumpuk((puncak(putar(dengung, .3, F)) * u ** 1.5, -10), (puncak(jenuh(puncak(putar(dengung, .5, F / 8)), 2.5)) * u, -3), (puncak(jenuh(puncak(s), 3)) * u ** 2 * getar, -5))
    x = gema(lonceng(lp(x, 8000, 1), 3000, -3, .8), -20, .5, 1.0, 4, 0)[:n]; return setara(ujung(x, .02, tahan), -17)
def tembak(badan, dua, percik, benih):
    """Satu letusan: rekaman aslinya, rekaman kedua yang cepat habis, pukulan rendah, cambukan, dan percik listrik."""
    dua = puncak(satu_letupan(dua, .7)); t = np.arange(len(dua)) / SR; dua = dua * (.68 * np.exp(-t / .05) + .32)
    x = tumpuk((puncak(badan), 0), (puncak(dua), -9, .001), (dentum(150 * acak(benih).uniform(.95, 1.05), 44, .025, .08), -4), (retak(.0025, 1800, 15000, benih=benih), -7), (puncak(hp(percik, 1800)), -12))
    return ekor(setara(awal(jenuh(tajam(rak(x, 95, 1.5), 3), 1.15)), -11), 1.8, 1.1)
def tembak_berat(badan, dua, percik, benih):
    """Railgun Heavy Tank: letusan yang sama susunannya, tapi letupan kedua dan pukulan rendahnya lebih panjang."""
    dua = puncak(satu_letupan(dua, .8)); t = np.arange(len(dua)) / SR; dua = dua * (.70 * np.exp(-t / .06) + .30)
    x = tumpuk((puncak(badan), 0), (puncak(dua), -8, .001), (dentum(118 * acak(benih).uniform(.96, 1.04), 32, .038, .15), -1), (retak(.0028, 1600, 14000, benih=benih), -8), (puncak(hp(percik, 1800)), -13))
    return ekor(setara(awal(jenuh(tajam(rak(x, 85, 3.0), 2.5), 1.3)), -10), 2.6, 1.7)
def buat(pola=""):
    H = {}; q = ambil(R + "fsd/410559.wav", 0, 3.7); A = ambil(R + "fsd/162260.wav"); B = ambil(R + "dvids-144231.wav"); W = hp(ambil(R + "fsd/396240.wav"), 400); pot = lambda x, a, z: awal(x[det(a):det(z)], .001, .3)
    asli = [pot(B, 21.4, 23.4), satu_letupan(pot(B, 41.0, 43.4), 2.0)]; dua = [pot(A, 2.93, 4.9), pot(A, 0, 1.9)]; on = sorted(onset(W, 10, .05), key=lambda i: -np.abs(W[i:i + det(.03)]).max())[:4]; P = [ekor(W[max(0, i - 48):], .12, .1) for i in on]
    for i in range(4):
        k = (1.0, 1.0, .94, 1.05)[i]; H[f"railgun_{i+1}"] = tembak(nada(asli[i % 2], k), nada(dua[(i // 2 + i) % 2], k), P[i % len(P)], 301 + i)
        H[f"railgun_jauh_{i+1}"] = ekor(setara(cocokkan(gema(jenuh(puncak(nada(asli[i % 2], k * .9)), 1.2), 0, 2.2, 1.2, 12 + i, 0), JAUH_MERIAM), -14.5), 2.4, 1.6); H[f"railgun_jauh_{i+1}"][:det(.001)] *= np.linspace(0, 1, det(.001))
    for i in range(2): H[f"railgun_isi_{i+1}"] = isi(q, W, 310 + i, (1500, 1380)[i]); H[f"railgun_berat_isi_{i+1}"] = isi(q, W, 510 + i, (1080, 1000)[i], 74, lama=1.5)
    for i in range(4):                                                        # yang pertama dan kedua sama dengan suara film demonya
        k = .80 * (1, .97, .94, 1.04)[i]; j = .80 * (1, 1, .95, 1.05)[i]; H[f"railgun_berat_{i+1}"] = tembak_berat(nada(asli[i % 2], k), nada(dua[(i // 2 + i) % 2], j), P[i % len(P)], 501 + i)
        x = ekor(setara(cocokkan(gema(jenuh(puncak(nada(asli[i % 2], k * .9)), 1.2), 0, 2.4, 1.3, 32 + i, 0), JAUH_MERIAM), -13.5), 2.6, 1.8); x[:det(.001)] *= np.linspace(0, 1, det(.001)); H[f"railgun_berat_jauh_{i+1}"] = x
    return H
