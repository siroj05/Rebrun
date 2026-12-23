"""Blok pengolah suara untuk bangun_suara.py: bersihkan derau, tambah pukulan rendah, gema lapangan, versi jauh, loop."""
import numpy as np
from scipy import fft, signal
from scipy.ndimage import label, maximum_filter, minimum_filter1d, uniform_filter, uniform_filter1d
from suara_lib import SR, baca, tulis, db, lin, rms, lp, hp, bp, rak, lonceng, selubung, onset, ujung

def acak(benih): return np.random.default_rng(benih)
def ganjil(x, n):
    return x[:n] if len(x) >= n else np.concatenate([x, np.zeros((n - len(x),) + x.shape[1:])])
def det(s): return int(round(s * SR))

def ambil(p, a=0.0, z=None, bawah=28, mono=True):
    """Potongan rekaman, detik a sampai z, tanpa DC dan gemuruh di bawah `bawah` Hz."""
    x = baca(p, mono=mono, mulai=max(0, a - .02), lama=None if z is None else z - max(0, a - .02))
    x = x - x.mean(0); x = hp(x, bawah) if bawah else x
    return x[det(min(a, .02)):]

def tumpuk(*lapis):
    """Lapis: (suara, dB, tunda s)."""
    L = [(l + (0,))[:3] for l in lapis if l is not None and l[0] is not None]
    n = max(len(x) + det(t) for x, _, t in L); y = np.zeros((n,) + L[0][0].shape[1:])
    for x, g, t in L: i = det(t); y[i:i + len(x)] += x * lin(g)
    return y

def puncak(x, d=0.0): return x * (lin(d) / (np.abs(x).max() + 1e-12))
def nada(x, r):
    """Ubah tinggi nada sekaligus tempo; r > 1 = lebih tinggi dan pendek."""
    if abs(r - 1) < 1e-3: return x
    return signal.resample_poly(x, 1000, int(round(1000 * r)), axis=0)

def bersih(x, kuat=1.6, lantai=-20, contoh=None, n=1024):
    """Kurangi derau pita rekaman lama: profil derau dari bagian paling senyap (atau dari `contoh`)."""
    f, t, X = signal.stft(x, SR, nperseg=n, noverlap=n * 3 // 4, axis=0); M = np.abs(X)
    c = M if contoh is None else np.abs(signal.stft(contoh, SR, nperseg=n, noverlap=n * 3 // 4, axis=0)[2])
    e = c.mean(0); diam = c[:, e <= np.percentile(e, 12 if contoh is None else 60)]; N = diam.mean(1, keepdims=True) * kuat
    g = np.sqrt(np.maximum(1 - (N / (M + 1e-12)) ** 2, 0)); g = uniform_filter1d(uniform_filter1d(g, 3, axis=0), 3, axis=1); g = np.maximum(g, lin(lantai))
    return signal.istft(X * g, SR, nperseg=n, noverlap=n * 3 // 4)[1][:len(x)]

def kicau(x, bawah=1300, atas=11000, ambang=11, n=1024):
    """Hanya suara hewannya: petak waktu-nada yang tidak menonjol di atas latarnya sendiri dihapus total, bintik kecil juga."""
    f, _, X = signal.stft(x, SR, nperseg=n, noverlap=n * 7 // 8); M = np.abs(X); N = uniform_filter1d(np.percentile(M, 35, axis=1), 7)[:, None]
    r = db(M / np.maximum(N, np.percentile(M, 99.8) * lin(-52))); jalur = np.clip((f - bawah * .8) / (bawah * .25), 0, 1) * np.clip((atas * 1.15 - f) / (atas * .15), 0, 1); k = (r > ambang) & (jalur[:, None] > .2)
    t, m = label(k, np.ones((3, 3))); luas = np.bincount(t.ravel()) if m else np.zeros(1); k &= (luas >= 40)[t]
    g = uniform_filter(maximum_filter(k.astype(float), (5, 9)), (3, 7)); return signal.istft(X * g * jalur[:, None], SR, nperseg=n, noverlap=n * 7 // 8)[1][:len(x)]

def segar(x, dari=6500, d=-4, benih=1):
    """Isi lagi nada tinggi yang hilang di rekaman film: derau di atas `dari` Hz yang mengikuti pita di bawahnya."""
    b = bp(x, dari * .45, dari * .95); e = selubung(b, 1.5); w = hp(acak(benih).standard_normal(len(x)), dari, 3); w = lp(w, 15500, 2)
    return x + w * e * lin(d)

def belah(x, batas):
    """Pisah ke beberapa pita nada yang kalau dijumlah persis x lagi."""
    n = fft.next_fast_len(len(x) + det(.05), True); X = fft.rfft(x, n); f = np.log2(np.maximum(fft.rfftfreq(n, 1 / SR), 1))
    k = [np.ones_like(f)] + [np.sin(np.clip((f - np.log2(b)) / .6 + .5, 0, 1) * np.pi / 2) ** 2 for b in batas] + [np.zeros_like(f)]
    return [fft.irfft(X * (a - z), n)[:len(x)] for a, z in zip(k, k[1:])]
def utama(x, cari=.5):
    """Mulai dari letupan terkerasnya: rekaman yang diawali letupan kecil dipotong tepat sebelum yang besar."""
    e = selubung(bp(x, 150, 5000), 10)[:det(cari)]; p = int(np.argmax(e)); d = e[max(0, p - det(.06)):p + 1]
    if p < det(.03) or db(e[:max(1, p - det(.03))].max() / e[p]) < -30: return x
    k = np.flatnonzero(d < e[p] * lin(-9)); return x[max(0, p - det(.06)) + (int(k[-1]) if len(k) else int(np.argmin(d))):]
def satu_letupan(x, lambat=1.0):
    """Hanya letupannya: sesudah puncaknya tiap pita nada cuma boleh turun, jadi serpihan, pantulan, dan letupan kedua hilang."""
    i = int(np.argmax(selubung(x, 4)[:det(.3)])); y = np.zeros(len(x))
    for b, ms, cari, laju in zip(belah(x, (180, 600, 1800, 5200)), (90, 60, 36, 24, 16), (.1, .07, .05, .03, .02), (10, 14, 22, 36, 52)):
        e = selubung(b, ms) + 1e-9; j = i + int(np.argmax(e[i:i + det(cari)])); naik = lin(laju / lambat * np.arange(len(x) - j) / SR); m = np.minimum.accumulate(e[j:] * naik) / naik
        z = b.copy(); z[j:] *= m / e[j:]; c = selubung(z, 3)[j:]; z[j:] *= uniform_filter1d(np.minimum(1, m * lin(4.5) / (c + 1e-12)), det(.002)); y += z
    return y

def dentum(f0, f1, geser, habis, lama=None, serang=.0015):
    """Pukulan rendah: nada turun cepat dari f0 ke f1."""
    t = np.arange(det(lama or habis * 6)) / SR; f = f1 + (f0 - f1) * np.exp(-t / geser)
    return np.sin(2 * np.pi * np.cumsum(f) / SR) * (1 - np.exp(-t / serang)) * np.exp(-t / habis)
def retak(habis=.004, a=1200, z=15000, lama=.06, benih=1):
    """Letupan derau sangat pendek: gigitan di awal tembakan."""
    t = np.arange(det(lama)) / SR; return puncak(bp(acak(benih).standard_normal(len(t)), a, z) * np.exp(-t / habis))
def jenuh(x, dorong=1.5):
    y = signal.resample_poly(x, 2, 1, axis=0) * dorong; y = np.tanh(y) / np.tanh(dorong)
    return signal.resample_poly(y, 1, 2, axis=0)[:len(x)]
def tajam(x, d=6, ms=1.2, lama=25):
    """Pertegas serangan: gain naik saat selubung cepat jauh di atas selubung lambat."""
    c = selubung(x, ms); l = signal.lfilter([1 - np.exp(-1 / (lama * SR / 1000))], [1, -np.exp(-1 / (lama * SR / 1000))], c)
    r = np.clip(c / (l + 1e-6) - 1, 0, 3) / 3; return x * lin(d * r)

def batas(x, atas=.89, ms=2.0):
    """Pembatas puncak dengan pandangan ke depan."""
    m = np.abs(x) if x.ndim == 1 else np.abs(x).max(1); n = det(ms / 1000) | 1
    g = np.minimum(1, atas / (m + 1e-9)); g = minimum_filter1d(g, 2 * n + 1); g = uniform_filter1d(g, n)
    return np.clip(x * (g if x.ndim == 1 else g[:, None]), -atas, atas)
def keras(x, ms=80):
    """Kekerasan terdengar (bobot K) pada 80 ms paling keras, dB."""
    m = x if x.ndim == 1 else x.mean(1); k = hp(rak(m, 1500, 4, rendah=False), 70, 2); n = min(len(k), det(ms / 1000))
    return float(db(np.sqrt(np.max(uniform_filter1d(k * k, n)) + 1e-18)))
def setara(x, target=-13.0, atas=.89, maks=14):
    """Samakan kekerasan: naikkan ke target lalu tahan puncaknya."""
    for _ in range(3): x = batas(x * lin(np.clip(target - keras(x), -40, maks)), atas); maks = 4
    return x

def ruang(lama=1.6, gelap=1.0, benih=5, rapat=36, awal=.045):
    """Tanggap ruang terbuka: pantulan jarang dari lereng dan bangunan, ekornya makin gelap. rapat = 0: ekor rata tanpa pantulan satuan."""
    r = acak(benih); n = det(lama); t = np.arange(n) / SR; h = np.zeros(n)
    for (a, z, u, g) in ((70, 420, 1.0, 1.0), (420, 1800, .62, .75), (1800, 7000, .26 / gelap, .5 / gelap)):
        w = bp(r.standard_normal(n), a, z); h += g * w / (rms(w) + 1e-9) * np.exp(-6.9 * t / (lama * u)) * (1 - np.exp(-t / (.09 if rapat else .03))) * .05
        for k in range(rapat):
            s = awal + (lama * u * .8 - awal) * r.random() ** 1.7; i = det(s); m = det(r.uniform(.004, .018) * (1 + 3 * s))
            if i + m < n: b = bp(r.standard_normal(m + 512), a, z)[512:]; h[i:i + m] += g * r.uniform(.3, 1) * np.exp(-4.2 * s / (lama * u)) * b * np.hanning(m) / (rms(b) + 1e-9) * .16
    return h / np.sqrt(np.sum(h * h))
_ruang = {}
def gema(x, basah=-14, lama=1.6, gelap=1.0, benih=5, rapat=36):
    k = (lama, gelap, benih, rapat)
    if k not in _ruang: _ruang[k] = ruang(*k)
    b = signal.oaconvolve(x, _ruang[k]); return tumpuk((x, 0), (b * (rms(x[:det(.5)]) + 1e-9) / (rms(b[:det(.5)]) + 1e-9), basah))
def jauh(x, potong=1400, lama=2.4, basah=-1, lembut=7, benih=9, bawah=48, rapat=36):
    """Versi dari kejauhan: nada tinggi habis di udara, awalnya lembut, gemanya panjang."""
    y = lp(lp(x, potong, 2), potong * 2.2, 2); n = det(lembut / 1000) | 1; y = signal.oaconvolve(y, np.hanning(n + 2)[1:-1] / np.hanning(n + 2).sum())
    y = gema(y, basah, lama, 1.8, benih, rapat); return hp(y, bawah)

def ekor(x, lama, pudar=.5):
    """Panjang pasti dengan ujung memudar halus."""
    x = ganjil(x, det(lama)); return ujung(x, 0, min(pudar, lama * .9))
def awal(x, pra=.001, ambang=.12):
    """Buang bagian sebelum letupan supaya bunyi mulai tepat waktu."""
    e = np.abs(x) if x.ndim == 1 else np.abs(x).max(1); i = int(np.argmax(e[:det(1.0)] > ambang * e[:det(1.0)].max()))
    return ujung(x[max(0, i - det(pra)):], pra * .8, .005)

def lingkar(x, sambung=.35):
    """Loop tanpa sambungan: ekor dilebur ke awal dengan daya tetap."""
    n = det(sambung); a = np.sin(np.linspace(0, np.pi / 2, n)); b = np.cos(np.linspace(0, np.pi / 2, n))
    if x.ndim == 2: a, b = a[:, None], b[:, None]
    y = x[:-n].copy(); y[:n] = x[:n] * a + x[-n:] * b; return y
def rata(x, ms=400, maks=9):
    """Ratakan naik-turun kekerasan supaya loop tidak terasa berulang."""
    e = selubung(x, ms); t = np.median(e); g = np.clip(t / (e + 1e-9), lin(-maks), lin(maks)); return x * (g if x.ndim == 1 else g[:, None])
def tenang(x, lama, langkah=.25):
    """Potongan sepanjang `lama` detik yang paling stabil."""
    n = det(lama); h = det(langkah)
    if len(x) <= n: return x
    f, t, S = signal.stft(x if x.ndim == 1 else x.mean(1), SR, nperseg=2048, noverlap=0); L = np.log(np.abs(S) + 1e-6); best = (1e9, 0)
    for i in range(0, len(x) - n, h):
        s = L[:, i // 2048:(i + n) // 2048]; v = float(s.std(1).mean() + 2 * abs(s[:, :len(s[0]) // 3].mean() - s[:, -len(s[0]) // 3:].mean())); best = min(best, (v, i))
    return x[best[1]:best[1] + n]

def beruntun(takes, waktu, lama, benih=3, goyang=.0025, potong=.32, turun=2.0):
    """Tembakan otomatis: taruh take acak pada tiap waktu; yang lewat akhir dilipat ke awal supaya loop mulus."""
    r = acak(benih); n = det(lama); y = np.zeros(n); akhir = -1
    for k, t in enumerate(waktu):
        j = int(r.integers(len(takes)))
        if j == akhir and len(takes) > 1: j = (j + 1) % len(takes)
        akhir = j; x = ekor(nada(takes[j], r.uniform(.975, 1.025)), potong, potong * .7) * lin(-r.uniform(0, turun)); i = det(max(0, t + r.uniform(-goyang, goyang)))
        idx = (i + np.arange(len(x))) % n; np.add.at(y, idx, x)
    return y

def takes(p, pisah=.6, panjang=6.0, n=12, snr=15, mulai=0.0, akhir=1e9):
    """Letupan satuan di dalam rekaman panjang, urut waktu: [(suara, detik)]."""
    x = baca(p); x = hp(x - x.mean(), 28); H = []; on = [i for i in onset(x, 11, .06) if mulai * SR <= i <= akhir * SR]
    for k, i in enumerate(on):
        j = next((m for m in on[k + 1:] if m - i > .02 * SR), len(x)); z = min(j - det(.012), i + det(panjang), len(x))
        if (j - i) / SR < pisah and j < len(x): continue
        s = x[max(0, i - det(.12)):max(1, i - det(.01))]; y = x[max(0, i - 48):z]
        if len(y) > det(.08) and db(rms(y[:det(.3)])) - db(rms(s) if len(s) else 1e-5) >= snr: H.append((y, i / SR, float(np.abs(y).max())))
    H.sort(key=lambda h: -h[2]); return [(y, t) for y, t, _ in sorted(H[:n], key=lambda h: h[1])]

PITA = ((40, 120), (120, 400), (400, 1200), (1200, 3500), (3500, 9000))
def pita(x):
    f, P = signal.welch(x if x.ndim == 1 else x.mean(1), SR, nperseg=2048); return np.array([10 * np.log10(P[(f >= a) & (f < b)].sum() + 1e-20) for a, b in PITA])
def cocokkan(x, target, kuat=1.0, maks=14):
    """Geser lima pita nada ke bentuk acuan (dB relatif) yang diukur dari rekaman nyata."""
    d = np.clip((np.array(target, float) - pita(x) + pita(x)[1] - target[1]) * kuat, -maks, maks); n = fft.next_fast_len(len(x) * 2, True); f = fft.rfftfreq(n, 1 / SR)
    g = np.interp(np.log(np.maximum(f, 20)), np.log([20, 70, 220, 700, 2050, 5600, 16000]), [d[0], d[0], d[1], d[2], d[3], d[4], d[4]]); X = fft.rfft(x, n, axis=0)
    return fft.irfft(X * (lin(g) if x.ndim == 1 else lin(g)[:, None]), n, axis=0)[:len(x)]
JAUH_SENAPAN = (-13, 0, -1, -3, -15); JAUH_MERIAM = (-3, 0, -7, -14, -28); JAUH_LEDAK = (-1, 0, -6, -13, -25)
