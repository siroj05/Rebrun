"""Senapan gentel laras besar (Heavy Robot faksi 2): satu letusan, tanpa bunyi pompa, selongsong, atau gema kedua.

Sumber: Mossberg, Benelli Nova, dan Winchester Model 12 (Free Firearm Library, CC0). Nadanya diturunkan supaya terdengar sebesar meriam kecil, bukan senapan berburu.
Rekaman dekatnya (N_26P, O_17P, K_17P) memantul 95-110 ms sesudah letusan (-6 sampai -13 dB) dan terdengar seperti dua tembakan, jadi pantulannya dibuang dengan `satu_letupan`.
"""
from olah import *
from resep_senjata import S, tembakan
def satu(a, badan, benih, r=.80):
    """a = rekaman yang bersih, badan = rekaman jarak sedang yang tebal."""
    k = acak(benih); a = puncak(satu_letupan(nada(a, r), 1.7)); b = puncak(satu_letupan(nada(badan, r * .94), 2.0))
    x = tumpuk((a, 0), (b, -2, .001), (dentum(190 * k.uniform(.95, 1.05), 74, .022, .050), -9), (retak(.004, 900, 11000, benih=benih), -8))
    x = lonceng(rak(x, 85, -4.0), 330, 2.0, .7); x = rak(lonceng(x, 1500, 2.0, .8), 9000, -2.0, rendah=False)
    x = gema(jenuh(tajam(x, 3), 2.2), -12.5, 1.5, 1.2, 4); return ekor(setara(awal(x), -11.5), 1.25, .8)
def buat(pola=""):
    A = tembakan(S + "Mossberg/N_30P.wav") + tembakan(S + "Nova/O_21P.wav") + tembakan(S + "Model 12/K_22P.wav"); B = tembakan(S + "Nova/O_17P.wav") + tembakan(S + "Mossberg/N_26P.wav"); H = {}
    for i in range(4):
        r = (.80, .77, .82, .79)[i]; H[f"gentel_{i+1}"] = satu(A[(0, 2, 4, 3)[i]], B[i % len(B)], 410 + i, r); j = gema(jenuh(puncak(satu_letupan(nada(B[(i + 1) % len(B)], r * .95), 1.3)), 1.2), 0, 2.1, 1.2, 12 + i, 0)
        H[f"gentel_jauh_{i+1}"] = ekor(setara(cocokkan(j, (-6, 0, -2, -6, -18)), -15), 2.0, 1.2); H[f"gentel_jauh_{i+1}"][:det(.001)] *= np.linspace(0, 1, det(.001))
    return H
