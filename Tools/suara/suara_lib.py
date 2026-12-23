"""Alat dasar olah suara: baca (ffmpeg), filter, onset, tulis, dan "telinga" CLAP (ONNX) untuk menilai isi klip."""
import json, os, subprocess
import numpy as np
from scipy import signal
SR = 48000
DI = os.path.dirname(os.path.abspath(__file__))

def baca(path, sr=SR, mono=True, mulai=0.0, lama=None):
    cmd = ["ffmpeg", "-v", "error"]
    if mulai: cmd += ["-ss", f"{mulai:.4f}"]
    if lama: cmd += ["-t", f"{lama:.4f}"]
    cmd += ["-i", path, "-vn", "-ac", "1" if mono else "2", "-ar", str(sr), "-f", "f32le", "-"]
    d = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE).stdout
    x = np.frombuffer(d, np.float32).astype(np.float64).copy()
    return x if mono else x.reshape(-1, 2)

def tulis(path, x, sr=SR):
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    x = np.asarray(x); ch = 1 if x.ndim == 1 else x.shape[1]
    d = (np.clip(x, -1, 1) * 32767 + (np.random.default_rng(1).random(x.shape) - .5)).round().clip(-32768, 32767).astype("<i2").tobytes()
    import wave
    with wave.open(path, "wb") as w:
        w.setnchannels(ch); w.setsampwidth(2); w.setframerate(sr); w.writeframes(d)

def db(v): return 20 * np.log10(np.maximum(v, 1e-9))
def lin(d): return 10 ** (d / 20)
def rms(x): return float(np.sqrt(np.mean(np.square(x)) + 1e-18))

def saring(x, jenis, f, orde=2, sr=SR, fasa0=False):
    sos = signal.butter(orde, f, jenis, fs=sr, output="sos")
    return signal.sosfiltfilt(sos, x, axis=0) if fasa0 else signal.sosfilt(sos, x, axis=0)
def lp(x, f, orde=2, **k): return saring(x, "lowpass", f, orde, **k)
def hp(x, f, orde=2, **k): return saring(x, "highpass", f, orde, **k)
def bp(x, a, b, orde=2, **k): return saring(x, "bandpass", [a, b], orde, **k)

def rak(x, f, gain_db, rendah=True, sr=SR):
    """Rak nada (RBJ shelf)."""
    A = 10 ** (gain_db / 40); w = 2 * np.pi * f / sr; c, s = np.cos(w), np.sin(w); al = s / 2 * np.sqrt(2); q = 2 * np.sqrt(A) * al
    if rendah:
        b = [A*((A+1)-(A-1)*c+q), 2*A*((A-1)-(A+1)*c), A*((A+1)-(A-1)*c-q)]; a = [(A+1)+(A-1)*c+q, -2*((A-1)+(A+1)*c), (A+1)+(A-1)*c-q]
    else:
        b = [A*((A+1)+(A-1)*c+q), -2*A*((A-1)+(A+1)*c), A*((A+1)+(A-1)*c-q)]; a = [(A+1)-(A-1)*c+q, 2*((A-1)-(A+1)*c), (A+1)-(A-1)*c-q]
    return signal.lfilter(np.array(b)/a[0], np.array(a)/a[0], x, axis=0)
def lonceng(x, f, gain_db, q=1.0, sr=SR):
    A = 10 ** (gain_db / 40); w = 2 * np.pi * f / sr; al = np.sin(w) / (2 * q)
    b = np.array([1 + al*A, -2*np.cos(w), 1 - al*A]); a = np.array([1 + al/A, -2*np.cos(w), 1 - al/A])
    return signal.lfilter(b/a[0], a/a[0], x, axis=0)

def selubung(x, ms=2.0, sr=SR):
    n = max(1, int(sr * ms / 1000)); m = np.abs(x) if x.ndim == 1 else np.abs(x).max(1)
    return np.sqrt(np.maximum(signal.oaconvolve(m * m, np.ones(n) / n, mode="same"), 0))

def onset(x, ambang_db=12, jeda=0.08, sr=SR):
    """Titik mulai letupan: tenaga 3 ms naik jauh di atas tenaga 60 ms sebelumnya."""
    h = sr // 1000; e = np.add.reduceat(x * x, np.arange(0, len(x) - h, h)) / h + 1e-12
    cepat = signal.lfilter(np.ones(3) / 3, 1, e); c = np.concatenate([[0], np.cumsum(e)])
    lama = np.array([(c[max(0, i - 4)] - c[max(0, i - 64)]) / max(1, max(0, i - 4) - max(0, i - 64)) for i in range(len(e))]) + 1e-10
    naik = 10 * np.log10(cepat / lama); puncak = 10 * np.log10(cepat); atas = puncak.max(); hasil = []
    for i in range(len(e)):
        if naik[i] > ambang_db and puncak[i] > atas - 26 and (not hasil or i - hasil[-1] > jeda * 1000): hasil.append(i)
    return [max(0, (i - 2) * h) for i in hasil]

def ujung(x, masuk=0.002, keluar=0.03, sr=SR):
    x = x.copy(); a, b = int(masuk * sr), int(keluar * sr)
    m = np.linspace(0, 1, a) if a else None; k = np.cos(np.linspace(0, np.pi / 2, b)) ** 2 if b else None
    if x.ndim == 2: m = m[:, None] if a else None; k = k[:, None] if b else None
    if a: x[:a] *= m
    if b: x[-b:] *= k
    return x

_mel = _sa = _st = _tok = None
def _bank():
    f_sp = 200 / 3; mls = 1000 / f_sp; ls = np.log(6.4) / 27
    ke = lambda f: np.where(f >= 1000, mls + np.log(np.maximum(f, 1e-9) / 1000) / ls, f / f_sp)
    ba = lambda m: np.where(m >= mls, 1000 * np.exp(ls * (m - mls)), f_sp * m)
    t = ba(np.linspace(ke(np.float64(50)), ke(np.float64(14000)), 66)); fr = np.linspace(0, SR / 2, 513)
    d = np.diff(t); r = t[:, None] - fr[None]
    b = np.maximum(0, np.minimum(-r[:-2] / d[:-1, None], r[2:] / d[1:, None]))
    return b * (2 / (t[2:] - t[:-2]))[:, None]
def fitur(x):
    global _mel
    if _mel is None: _mel = _bank()
    N = 480000; x = np.asarray(x, float)
    if len(x) > N: x = x[:N]
    elif len(x) < N: x = np.tile(x, max(1, N // max(1, len(x)))); x = np.pad(x, (0, N - len(x)))
    x = np.pad(x, 512, mode="reflect"); w = signal.get_window("hann", 1024, fftbins=True)
    fr = np.lib.stride_tricks.sliding_window_view(x, 1024)[::480]
    p = np.abs(np.fft.rfft(fr * w, axis=1)) ** 2
    return (10 * np.log10(np.maximum(p @ _mel.T, 1e-10))).astype(np.float32)[None, None]
def _sesi(n):
    import onnxruntime as ort
    o = ort.SessionOptions(); o.intra_op_num_threads = 3
    return ort.InferenceSession(os.path.join(DI, "model", n), o, providers=["CPUExecutionProvider"])
def clap_audio(x):
    global _sa
    if _sa is None: _sa = _sesi("audio_model.onnx")
    inp = {}
    for i in _sa.get_inputs(): inp[i.name] = fitur(x) if "feature" in i.name else np.zeros((1, 1), bool)
    v = _sa.run(None, inp)[0][0]; return v / np.linalg.norm(v)
def clap_teks(daftar):
    global _st, _tok
    if _st is None:
        from tokenizers import Tokenizer
        _st = _sesi("text_model_quantized.onnx"); _tok = Tokenizer.from_file(os.path.join(DI, "model", "tokenizer.json"))
    out = []
    for t in daftar:
        e = _tok.encode(t); ids = np.array([e.ids], np.int64); inp = {}
        for i in _st.get_inputs(): inp[i.name] = ids if "ids" in i.name else np.ones_like(ids)
        v = _st.run(None, inp)[0][0]; out.append(v / np.linalg.norm(v))
    return np.array(out)
