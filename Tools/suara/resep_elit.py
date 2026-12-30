"""Senapan laras kembar regu elite faksi 2: empat orang, masing-masing 5 letusan per detik, hanya tembakannya (tanpa dengung, langkah, atau selongsong).

Letusannya senapan militer kaliber besar (Free Firearm Library, CC0), nadanya diturunkan sedikit. Lebih tegas dan lebih berat dari senapan regu infanteri (`smg_f2`), tapi masih lebih ringan dari senapan mesin regu (`mg_regu`).
Film demonya (`blender-assets/regu-elit-f2/suara.py`) memakai letusan yang sama satu per satu."""
from olah import *
from resep_senjata import S, tembakan, senapan, rentetan
MULAI = {}; JAUH = (-9, 0, -1, -4, -16)
def letusan():
    M = tembakan(S + "Mosin Nagant/M_21P.wav") + tembakan(S + "Arisaka/E_25P.wav") + tembakan(S + "1917/B_24P.wav") + tembakan(S + "SKS/U_14P.wav")[:2]
    return [senapan(nada(q, .95 * (1 + .015 * (i % 3 - 1))), nada(M[(i + 1) % len(M)], .88), 420 + i, (176, 84), -17, -7, 0, .5, 2.2) for i, q in enumerate(M)]
def buat(pola=""):
    m = letusan(); W = [rentetan(10.4, [9, 7, 11, 8], [.2, .25, .18, .26], 50 + k) for k in range(3)]; L, A = W[0][1], W[0][2]; H = {}
    x = np.sum([ganjil(beruntun(m, w[0], L, 55 + k, .0012, .46) * g, det(L)) for k, (w, g) in enumerate(zip(W, (1, .8, .6)))], 0)
    y = signal.oaconvolve(np.concatenate([x, x]), ruang(.9, 1.2, 3))[det(L):2 * det(L)]; x = x + y * rms(x) / rms(y) * lin(-11)
    H["senapan_elit"] = setara(jenuh(puncak(x), 1.5), -12.3)
    j = signal.oaconvolve(np.concatenate([x, x, x]), ruang(2.0, 1.2, 12))[2 * det(L):3 * det(L)]; j = x / rms(x) * .8 + j / rms(j)
    H["senapan_elit_jauh"] = setara(cocokkan(lp(np.concatenate([j, j]), 5000, 1), JAUH)[det(L):2 * det(L)], -15.5)
    H["senapan_elit_ekor"] = ekor(setara(gema(ekor(m[0], .5, .3), -9, 1.5, 1.1, 6), -12.3), 1.3, .9)
    e = ekor(setara(cocokkan(gema(ekor(m[0], .5, .3), 2, 2.1, 1.1, 13), JAUH), -16), 2.0, 1.2); e[:det(.001)] *= np.linspace(0, 1, det(.001)); H["senapan_elit_ekor_jauh"] = e
    MULAI["senapan_elit"] = MULAI["senapan_elit_jauh"] = A
    return H
