"""Senapan mesin regu faksi 2: 10 letusan per detik, hanya tembakannya (tanpa langkah, rantai, atau selongsong). Sama dengan suara di film demonya (`blender-assets/regu-senapan-mesin-f2/resep_suara.py`).

Badannya letusan senapan mesin besar asli (USC R12-01, CC0, 411 per menit) yang dipotong satu per satu. Gigitannya senapan militer kaliber besar (Free Firearm Library, CC0), nadanya diturunkan supaya lebih berat dari MG34.
Letusan M1917 yang direkam dari jauh (B_16P) jangan dipakai: retaknya datang 28 ms sebelum dentumannya, jadi terdengar dobel.
"""
from olah import *
from resep_senjata import S, tembakan, senapan, rangkai
# Detik mulai letusan yang awalnya paling jelas, tiap kurung berurutan di rekamannya. AKHIR = letusan terakhir yang masih keras, sesudahnya cuma gaung.
BESAR = ((2.742, 2.882, 3.038, 3.185), (4.946,), (6.791, 6.937), (8.806,), (10.859, 10.997), (11.29,), (13.681, 13.83, 13.976, 14.132), (14.424, 14.566, 14.713, 14.86), (15.294,), (17.082, 17.22, 17.377, 17.519), (21.071, 21.216)); AKHIR = 11.876
LAJU, JUMLAH, NADA, RETAK, JAUH = 10, 40, .86, .80, (-7, 0, -1, -5, -17)
MULAI = {"mg_regu": [0, 1, 2, 3], "mg_regu_jauh": [0, 1, 2, 3]}
def buat(pola=""):
    sela, n = 1 / LAJU, JUMLAH; lama = det(n * sela); satu = lambda x: x / rms(x[:det(.05)])
    x = nada(ambil("usc-red/Guns - Machine/R12-01-Large Machine Gun.wav", 0, 24), NADA); M = tembakan(S + "Mosin Nagant/M_21P.wav") + tembakan(S + "1917/B_24P.wav") + tembakan(S + "Arisaka/E_25P.wav")
    m = [senapan(nada(q, RETAK * (1 + .015 * (i % 3 - 1))), nada(M[(i + 1) % len(M)], RETAK), 300 + i, (150, 70), -60, -9, .3, .4, 2.3) for i, q in enumerate(M)]
    a = rangkai(x, tuple(tuple(t / NADA for t in b) for b in BESAR), n, sela, 13); b = beruntun(m, [i * sela for i in range(n)], n * sela, 23, .0008, .2, 1.0)
    y = rak(a / rms(a) + b / rms(b) * lin(2), 140, 0); g = signal.oaconvolve(np.concatenate([y, y]), ruang(.9, 1.2, 3))[len(y):2 * len(y)]; y = y + g * rms(y) / rms(g) * lin(-15); loop = setara(jenuh(puncak(y), 1.5), -12)
    # Ekornya berisi letusan terakhir: diputar tepat di peluru terakhir rentetan, menggantikan loopnya. Puncaknya disamakan dengan letusan di loop.
    z = x[det(AKHIR / NADA):][:det(1.0)]; e = tumpuk((satu(m[1]), 3), (satu(ujung(satu_letupan(z, 1.3), .001, .4)), 0)); mentah = e; e = gema(ekor(jenuh(puncak(rak(e, 140, 0)), 1.5), 1.0, .5), -13, 1.6, 1.15, 6)
    p = np.percentile([np.abs(loop[i:i + det(.05)]).max() for i in range(0, len(loop) - det(.05), det(sela))], 50)
    j = signal.oaconvolve(np.concatenate([y, y, y]), ruang(2.0, 1.2, 12))[2 * lama:3 * lama]; j = y / rms(y) * .8 + j / rms(j); j = cocokkan(lp(np.concatenate([j, j]), 5000, 1), JAUH)[lama:2 * lama]
    ej = ekor(setara(cocokkan(gema(ekor(mentah, .5, .3), 2, 2.1, 1.1, 13), JAUH), -16), 2.0, 1.2); ej[:det(.001)] *= np.linspace(0, 1, det(.001))   # klip sekali putar wajib mulai dari nol
    return {"mg_regu": loop, "mg_regu_ekor": ekor(puncak(e) * p, 1.4, 1.0), "mg_regu_jauh": setara(j, -15.5), "mg_regu_ekor_jauh": ej}
