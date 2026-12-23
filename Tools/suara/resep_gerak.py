"""Resep mesin kendaraan dan robot: dengung rendah yang bersih dan loop yang mulus.

User 2026-12-22: "suara mesin sangat noise, tolong kecilin banget, suara langkah gaperlu". Jadi hanya putaran mesinnya yang
diambil, dari rekaman yang paling jelas nadanya; desis pita, decit rantai, dan langkah tidak dipakai lagi."""
from olah import *
from resep_ledakan import F, T, fsd, ac
def loop_dari(kode, a, L, r=1.0, bawah=30, sambung=.6, derau=1.2):
    """Potongan L detik dari menit yang stabil, diubah nada, dibersihkan, lalu dilingkarkan."""
    p = fsd(kode) if kode.isdigit() else F(kode); n = (L + sambung) * r; x = ambil(p, a, a + n + .1, bawah); x = nada(x, r)
    while len(x) < det(L + sambung): x = np.concatenate([x[:-det(.25)], x[-det(.25):] * np.linspace(1, 0, det(.25)) + x[:det(.25)] * np.linspace(0, 1, det(.25)), x[det(.25):]])
    if derau: x = bersih(x, derau, -14)
    return puncak(lingkar(x[:det(L + sambung)], sambung))
def putar(f, x):
    """Jalankan filter pada loop tanpa merusak sambungan (dua putaran, ambil yang kedua)."""
    return f(np.concatenate([x, x]))[len(x):2 * len(x)]
def campur(*lapis): return sum(x / (rms(x) + 1e-9) * lin(g) * .1 for x, g in lapis)
def selesai(x, kr=-17, puncak_=.7):
    """Samakan kekerasan loop dari rata-rata 400 ms, bukan dari satu hentakan."""
    x = x * lin(kr - keras(x, 400)); return batas(np.concatenate([x, x]), puncak_)[len(x):]
def halus(x, ms=350, maks=5): return putar(lambda y: rata(y, ms, maks), x)
def redam(x, atas):
    """Hanya nada rendahnya: di atas `atas` Hz hilang cepat, jadi tidak ada desis."""
    return putar(lambda q: lp(lp(q, atas, 4), atas * 1.6, 4), x)
def putaran(kode, a, L, r, atas): return halus(redam(loop_dari(kode, a, L, r, 52, derau=0), atas), 500, 4)

def buat(bagian="."):
    import re
    m = lambda n: re.search(bagian, n); H = {}
    # (nama, detik, batas atas Hz, [(rekaman, mulai, nada, dB)]): diam lalu jalan, jalan = mesin yang sama dengan putaran lebih tinggi.
    for nama, L, atas, lapis in (("mesin_kecil_diam", 6, 520, [("119449", 5.5, 1.0, 0)]), ("mesin_kecil_jalan", 5, 700, [("119449", 5.0, 1.4, 0), ("379379", 9, 1.5, -5)]),
                                 ("mesin_sedang_diam", 7, 460, [("379379", 9, 1.0, 0)]), ("mesin_sedang_jalan", 6, 620, [("379379", 9, 1.3, 0), ("G14-07", 30, 1.15, -4)]),
                                 ("mesin_besar_diam", 7, 400, [("G14-07", 30, .85, 0)]), ("mesin_besar_jalan", 7, 520, [("G14-07", 30, 1.05, 0), ("379379", 9, .85, -4)])):
        if m(nama): H[nama] = selesai(campur(*[(putaran(k, a, L, r, atas), g) for k, a, r, g in lapis]), -20)
    return H
