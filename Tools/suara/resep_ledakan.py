"""Resep meriam, artileri, dan benturan peluru. Lapisan: letupan nyata + badan rekaman film perang + pukulan rendah.

User 2026-12-22: "suara ledakan cukup suara ledakannya aja, gaperlu ada tambahan suara serpihan". Jadi satu letupan yang langsung
meluruh (`satu_letupan`), tanpa tanah, besi, atau batu yang jatuh, dan tanpa dentum kedua."""
import glob, functools, os, re
from olah import *
@functools.lru_cache(None)
def F(kode):
    """Berkas USC lewat kode atau potongan nama."""
    H = [p.replace("\\", "/") for d in ("usc-gold", "usc-red", "usc-sse") for p in glob.glob(d + "/**/*.wav", recursive=True) if kode in p]
    if not H: raise FileNotFoundError(kode)
    return sorted(H, key=len)[0]
def fsd(i): return f"fsd50k/{i}.wav"
@functools.lru_cache(None)
def T(p, pisah=1.2, panjang=6.0, n=12, snr=14):
    """Letupan satuan sebuah rekaman, disimpan di _cache folder bahan karena memisahnya lama."""
    p = fsd(p) if str(p).isdigit() else F(p); q = "_cache/" + re.sub(r"[^A-Za-z0-9]+", "_", f"{p}-{pisah}-{panjang}-{n}-{snr}-{os.path.getsize(p)}")[-150:] + ".npz"
    if os.path.exists(q):
        with np.load(q, allow_pickle=False) as z: return [z[f"a{i}"].astype(np.float64) for i in range(len(z.files))]
    r = [awal(puncak(y), .001, .1) for y, _ in takes(p, pisah, panjang, n, snr)] or [awal(puncak(ambil(p, 0, panjang)))]
    os.makedirs("_cache", exist_ok=True); t = f"{q}.{os.getpid()}.npz"; np.savez(t, **{f"a{i}": x.astype(np.float32) for i, x in enumerate(r)}); os.replace(t, q); return r
def ac(L, i): return L[i % len(L)]
def kumpul(*kode, **k): return [y for c in kode for y in T(c, **k)]

# ---- bahan ----
def bahan():
    b = {}
    b["tembak_ringan"] = [T("162258")[0]] + T("67505") + T("67510") + T("GUNArtl_squad firing 37mm", panjang=3.5)[:3]
    b["tembak_besar"] = T("67519") + T("67522") + T("67510") + T("67518") + T("186952") + T("187767")[:3]
    b["badan"] = T("GUNArtl_squad firing 37mm", panjang=4.0)[:4] + T("GUNCano_6 inch")[:2] + T("GUNCano_Bombardment with distant", panjang=3.0)[:3]
    b["badan_besar"] = T("G33-05")[:4] + T("GUNCano_8 inch")[:2] + T("GUNCano_6 inch")[:2] + T("239137")[:3] + T("67524")
    b["ledak"] = T("182429") + T("182431") + T("189778")[:4] + T("162265") + T("67474") + T("186929") + T("186930")
    b["ledak_badan"] = T("R30-06", pisah=1.5, panjang=4.5)[:7] + T("R30-07", pisah=1.5, panjang=5)[:6] + T("R28-38", pisah=1.5, panjang=5)[:6] + T("G33-18", panjang=5)[:3] + T("G33-21", panjang=5)[:2]
    b["ledak_raksasa"] = T("R09-52", panjang=8)[:2] + T("R09-53", panjang=7)[:1] + T("R11-53", panjang=6)[:1] + T("EXPLReal_Several large", panjang=8)[:3]
    return {k: [awal(puncak(utama(x)), .001, .1) for x in v] for k, v in b.items()}

def meriam(b, i, r, sub, berat, panjang, dorong=2.0, badan="badan", keras_=-11.5, tembak="tembak_ringan", gigit=-8):
    q = acak(500 + i * 7 + int(r * 100)); a = nada(ac(b[tembak], i), r * q.uniform(.96, 1.05)); c = nada(ac(b[badan], i * 2 + 1), r * q.uniform(.93, 1.04))
    a = ekor(tajam(a, 6), min(len(a) / SR, .9), .5); c = segar(bersih(c, 1.4, -20), 6000, -6, i)
    x = tumpuk((a, 0), (c, -4, .004), (dentum(sub[0], sub[1], .035, .11 / r), berat), (dentum(sub[1] * 1.2, sub[1] * .72, .2, .32 / r), berat - 5, .01), (retak(.004, 900, 13000, benih=i), gigit))
    x = lonceng(rak(x, 110, 2.5), 330, -3, .8); x = jenuh(x / (np.abs(x).max() + 1e-9), dorong)
    return ekor(setara(gema(satu_letupan(awal(x), 1 / r), -13, 1.9, 1.2, 3 + i % 3, 0), keras_), panjang, panjang * .65)
# Rekaman yang memang diambil dari jauh (kode, detik mulai, detik selesai): meriam lalu ledakan.
JAUH_TEMBAK = (("R12-31", 13.07, 19.0), ("R12-38", 1.24, 5.4), ("R12-14", 8.51, 11.8), ("R12-31", 29.4, 35.3), ("R12-38", 5.49, 9.4), ("239137", 0, 2.62), ("R12-14", 3.25, 8.25), ("239137", 3.08, 4.74), ("184275", 9.02, 10.27), ("G35-09", 4.06, 5.3), ("184275", 6.05, 7.0), ("G35-09", 1.39, 2.65))
JAUH_BOM = (("EXPLReal_Medium distant", .07, 5.9), ("G33-32", 61.41, 67.4), ("AMBWar_Bombardment; bombs only", 25.17, 28.6), ("G33-32", 47.83, 53.8), ("R12-14", 3.25, 8.25), ("AMBWar_Bombardment; bombs only", 67.23, 69.44), ("G33-32", 25.71, 31.7), ("AMBWar_Bombardment; sharp", 8.46, 10.35), ("AMBWar_Bombardment; bombs only", 65.12, 67.2))
@functools.lru_cache(None)
def jauh_asli(i, r=1.0, bom=False):
    k, a, z = (JAUH_BOM if bom else JAUH_TEMBAK)[i % (9 if bom else 12)]; x = ambil(fsd(k) if k.isdigit() else F(k), max(0, a - .01), z, 32); x = satu_letupan(awal(puncak(utama(lp(bersih(x, 1.4, -14), 4200, 1))), .002, .1), 2); return nada(ujung(x, .001, min(1.4, .45 * len(x) / SR)), r)
def dari_jauh(x, panjang, i=0, target=JAUH_MERIAM, keras_=-14, potong=2600, asli=None):
    """Versi jauh: rekaman jauh asli sebagai badan, suara dekatnya sendiri (sudah digelapkan) supaya tetap terdengar sebagai senjata yang sama."""
    y = cocokkan(jauh(x, potong, 2.8, 1, 5, 20 + i % 4, 42, 0), target, .85); y = setara(y, -14)
    if asli is not None: y = tumpuk((setara(cocokkan(asli, target, .5), -14), 0), (y, -5))
    return ekor(setara(y, keras_), panjang, panjang * .6)

def ledakan(b, i, r, sub, berat, panjang, badan="ledak_badan", keras_=-11, dorong=2.0, gelap=0, gigit=-9, isi=()):
    """Satu ledakan yang langsung meluruh. isi = lapisan tambahan (suara, dB) yang meledak bersamaan."""
    q = acak(900 + i * 13 + int(r * 100)); a = nada(ac(b["ledak"], i), r * q.uniform(.95, 1.06)); c = nada(ac(b[badan], i * 3 + 1), r * q.uniform(.93, 1.05)); c = segar(bersih(c, 1.3, -20), 6000, -5, i)
    x = tumpuk((tajam(a, 5), 0), (c, -2, .003), (dentum(sub[0], sub[1], .05, .16 / r), berat), (dentum(sub[1], sub[1] * .62, .3, .45 / r), berat - 4, .02), (retak(.006, 600, 11000, .08, benih=50 + i), gigit), *isi)
    x = lonceng(rak(x, 100, 2), 300, -2.5, .8); x = rak(x, 6000, -gelap, rendah=False); x = jenuh(x / (np.abs(x).max() + 1e-9), dorong)
    return ekor(setara(gema(satu_letupan(awal(x), 1 / r), -14, 1.7, 1.2, 4 + i % 3, 0), keras_), panjang, panjang * .6)

def buat(bagian="."):
    import re
    b = bahan(); H = {}; m = lambda n: re.search(bagian, n)
    # ---- meriam: makin besar makin rendah, panjang, dan berat ----
    for nama, r, sub, berat, pjg, dorong, badan, tembak, n, kr in (
        ("meriam_otomatis", 1.32, (150, 74), -7, .75, 1.9, "badan", "tembak_ringan", 5, -12.5),
        ("meriam_otomatis_berat", 1.12, (130, 62), -5, 1.0, 2.0, "badan", "tembak_ringan", 4, -12),
        ("meriam_ringan", 1.14, (135, 62), -4, 1.7, 2.0, "badan", "tembak_ringan", 5, -11.8), ("meriam_ringan_f2", 1.05, (125, 58), -4, 1.7, 2.2, "badan", "tembak_besar", 5, -11.8),
        ("meriam_sedang", .98, (118, 52), -3, 2.3, 2.2, "badan_besar", "tembak_besar", 5, -11.3), ("meriam_sedang_f2", .92, (112, 50), -3, 2.3, 2.4, "badan", "tembak_besar", 5, -11.3),
        ("meriam_berat", .88, (104, 44), -1, 3.0, 2.4, "badan_besar", "tembak_besar", 5, -10.8), ("meriam_berat_f2", .84, (100, 42), -1, 2.8, 2.6, "badan_besar", "tembak_besar", 5, -10.8),
        ("meriam_super", .76, (92, 36), 1, 3.8, 2.7, "badan_besar", "tembak_besar", 4, -10.2), ("meriam_super_f2", .72, (88, 35), 1, 3.8, 2.8, "badan_besar", "tembak_besar", 4, -10.2),
        ("artileri_ringan", .95, (108, 48), -2, 2.6, 2.0, "badan_besar", "tembak_besar", 4, -11.3), ("artileri_sedang", .82, (96, 40), 0, 3.4, 2.3, "badan_besar", "tembak_besar", 5, -10.8)):
        if not m(nama): continue
        for i in range(n):
            s = i + {"_f2": 3}.get(nama[-3:], 0) + (5 if nama.startswith("art") else 0); x = meriam(b, s, r, sub, berat, pjg, dorong, badan, kr, tembak); H[f"{nama}_{i+1}"] = x
            if i < 4: H[f"{nama}_jauh_{i+1}"] = dari_jauh(x, min(4.6, pjg + 1.5), i, asli=jauh_asli(i * 2 + s + (6 if r > 1.2 else 0), .78 + .3 * r))
    if m("meriam_pemusnah"):
        # Penghancur tank T2 faksi 1: meriam terbesar plus lecutan energi.
        for i in range(3):
            x = meriam(b, i + 2, .72, (96, 34), 2, 4.2, 3.0, "badan_besar", -9.8, "tembak_besar", -5); t = np.arange(det(1.1)) / SR; z = bp(acak(i).standard_normal(len(t)), 1800, 9000) * np.exp(-t / .16) * (1 + np.sign(np.sin(2 * np.pi * (95 + 20 * i) * t))) * .5
            x = ekor(setara(tumpuk((x, 0), (puncak(z), -19, .004), (dentum(1600, 180, .09, .14), -20)), -9.8), 4.2, 2.6); H[f"meriam_pemusnah_{i+1}"] = x; H[f"meriam_pemusnah_jauh_{i+1}"] = dari_jauh(x, 5.0, i, asli=jauh_asli(i, .9))
    # ---- benturan peluru meriam: tanah, baja, bangunan ----
    for nama, r, sub, berat, pjg, n, kr, bd in (("ringan", 1.22, (125, 58), -5, 1.6, 4, -12.5, "ledak_badan"), ("sedang", 1.05, (112, 50), -3, 2.2, 4, -11.8, "ledak_badan"), ("berat", .93, (100, 43), -1, 2.8, 4, -11.2, "ledak_badan"),
        ("super", .8, (90, 36), 1, 3.6, 4, -10.5, "ledak_raksasa"), ("artileri", .88, (96, 40), 1, 3.6, 5, -10.8, "ledak_badan"), ("granat", 1.3, (130, 62), -5, 1.6, 4, -12.3, "ledak_badan"),
        ("roket", 1.02, (110, 50), -3, 2.3, 4, -11.8, "ledak_badan"), ("roket_kecil", 1.25, (125, 60), -5, 1.5, 5, -12.5, "ledak_badan"), ("roket_berat", .84, (94, 38), 1, 3.6, 5, -10.8, "ledak_badan")):
        for j, muka in enumerate(("tanah", "baja", "bangunan")):
            k = f"kena_{nama}_{muka}"
            if not m(k): continue
            for i in range(n if muka == "tanah" else 3):
                # Tanah lebih redam, baja lebih tajam, bangunan lebih dalam: beda warnanya saja, bukan bunyi tambahan.
                s = i + 4 * j + int(r * 10); u, gelap, gigit = {"tanah": (1, 2.5, -9), "baja": (1.05, -1, -4), "bangunan": (.93, 1, -9)}[muka]
                H[f"{k}_{i+1}"] = ledakan(b, s, r * u, sub, berat, pjg, badan=bd, keras_=kr, gelap=gelap, gigit=gigit)
        if m(f"kena_{nama}_jauh"):
            for i in range(3 if r > 1 else 4): H[f"kena_{nama}_jauh_{i+1}"] = dari_jauh(ledakan(b, i + 2, r, sub, berat, pjg, badan=bd, keras_=kr), min(4.8, pjg + 1.6), i, JAUH_LEDAK, -14, 2200, jauh_asli(i + int(r * 10), .72 + .3 * r, True))
    return H
