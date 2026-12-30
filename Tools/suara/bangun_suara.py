"""Bangun semua klip suara game ke Assets/Resources/Audio dan daftar bank.json.

  <venv>/python -I Tools/suara/bangun_suara.py <folder bahan> [--bank] [--modul=resep_x] [regex klip]

Folder bahan berisi rekaman mentah CC0 / domain publik (lihat docs/suara.md). --bank hanya menulis ulang bank.json dari campuran.py;
--modul membangun satu berkas resep saja.
"""
import sys, os, re, json, time, glob, wave
DI = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, DI)
KELUAR = os.path.normpath(os.path.join(DI, "..", "..", "Assets", "Resources", "Audio"))
KERJA = [("resep_senjata", ""), ("resep_rel", ""), ("resep_regu_mg", ""), ("resep_gentel", ""), ("resep_elit", ""), ("resep_ledakan", "meriam_(o|r|p)"), ("resep_ledakan", "meriam_(s|b)|artileri_(r|s)[a-z]+$|artileri_(r|s)"), ("resep_ledakan", "kena_(ringan|sedang|berat)_"), ("resep_ledakan", "kena_(super|artileri|granat)_"), ("resep_ledakan", "kena_roket"),
         ("resep_roket", "bazooka|granat|roket_(kecil|berat)$|laser_p|siul"), ("resep_roket", "kena"), ("resep_mati", "mati_(prajurit|ringan|sedang|berat|super|robot$)"), ("resep_mati", "mati_(robot_berat|energi|bangunan|inti)"), ("resep_gerak", "."), ("resep_kerja", "."), ("resep_suasana", ".")]

def satu(a):
    import importlib
    from olah import SR, tulis, keras, db, np, signal
    mod, pola, saring = a; M = importlib.import_module(mod); H = M.buat(pola) if pola else M.buat(); r = {}
    for n, x in H.items():
        if saring and not re.search(saring, n): continue
        # Versi jauh dan loop gelap tidak punya nada tinggi: setengah laju cukup.
        sr = SR // 2 if "_jauh" in n or n.startswith(("dentum_", "tembak_", "suasana_tinggi", "gemuruh")) else SR
        y = signal.resample_poly(x, 1, 2, axis=0) if sr != SR else x; y = y * min(1, .89 / (np.abs(y).max() + 1e-9)); tulis(os.path.join(KELUAR, n + ".wav"), y, sr); r[n] = (round(len(x) / SR, 2), round(keras(x), 1), round(float(db(np.abs(y).max())), 1))
    return r, getattr(M, "MULAI", {})

def bank(mulai):
    import campuran as C
    ada = {os.path.basename(p)[:-4] for p in glob.glob(KELUAR + "/*.wav")}
    def urut(pola): return sorted((n for n in ada if re.fullmatch(pola, n)), key=lambda n: [int(k) if k.isdigit() else k for k in re.split(r"(\d+)", n)])
    sounds, kosong = [], []
    def tambah(key, near, far, **k):
        if not near: kosong.append(key)
        sounds.append(dict(key=key, near=near, far=far, **k))
    for key, (bus, vol, penuh, habis, jeda, goyang, serentak, bobot) in C.SUARA.items():
        near = urut(re.escape(key) + r"(_\d+)?"); jauh = re.sub(r"^(kena_[a-z_]+?)_(tanah|baja|bangunan)$", r"\1", key)
        tambah(key, near, urut(re.escape(jauh) + r"_jauh(_\d+)?"), bus=bus, volume=vol, full=penuh, range=habis, gap=jeda, pitch=goyang, voices=serentak, weight=bobot)
    for key, (vol, penuh, habis, serentak, bobot, tahan, *goyang) in C.OTOMATIS.items():
        k = dict(bus="Weapon", volume=vol, full=penuh, range=habis, voices=serentak, weight=bobot)
        tambah(key, urut(key), urut(key + "_jauh"), loop=True, hold=tahan, gap=0, pitch=(goyang or [.03])[0], tail=key + "_ekor", starts=mulai.get(key, []), **k); tambah(key + "_ekor", urut(key + "_ekor"), urut(key + "_ekor_jauh"), gap=.05, pitch=(goyang or [.04])[0], **k)
    for key, (bus, vol, penuh, habis) in C.LOOP.items(): tambah(key, urut(re.escape(key) + r"(_\d+)?"), [], bus=bus, volume=vol, full=penuh, range=habis, loop=True, gap=0, pitch=0, voices=8, weight=1)
    U = ("idle", "move", "work", "death", "select", "size"); kunci = {s["key"] for s in sounds}
    data = dict(sounds=sounds, weapons=[dict(weapon="rts_" + n, fire=t, fire2=t2 or "", hit=k) for n, (t, t2, k) in C.SENJATA.items()], units=[dict(unit=n, **dict(zip(U, v))) for n, v in C.UNIT.items()], places=[dict(map=n, low=a, high=b, dry=c, dryFrom=d, dryTo=e, spots=f) for n, (a, b, c, d, e, f) in C.PETA.items()])
    salah = [f"{w['weapon']}:{k}" for w in data["weapons"] for k in (w["fire"], w["fire2"], f"kena_{w['hit']}_tanah") if k and k not in kunci] + [f"{u['unit']}:{u[k]}" for u in data["units"] for k in U[:5] if u[k] and u[k] not in kunci] + [k for p in data["places"] for k in (p["low"], p["high"], p["dry"], *p["spots"]) if k and k not in kunci]
    with open(os.path.join(KELUAR, "bank.json"), "w", encoding="utf-8", newline="\n") as f: json.dump(data, f, indent=1, ensure_ascii=False)
    pakai = {n for s in sounds for n in s["near"] + s["far"]}; print(f"bank: {len(sounds)} suara, {len(pakai)} klip, {len(data['weapons'])} senjata, {len(data['units'])} unit | tanpa klip: {kosong} | kunci salah: {salah} | klip tak terpakai: {sorted(ada - pakai)[:12]}")

if __name__ == "__main__":
    a = [x for x in sys.argv[1:] if not x.startswith("--")]; modul = [x[8:] for x in sys.argv if x.startswith("--modul=")]; os.makedirs(KELUAR, exist_ok=True); catatan = os.path.join(DI, "mulai.json"); mulai = json.load(open(catatan)) if os.path.exists(catatan) else {}
    if "--bank" not in sys.argv:
        from concurrent.futures import ProcessPoolExecutor
        os.chdir(a[0]); saring = a[1] if len(a) > 1 else None; t = time.time(); semua = {}
        with ProcessPoolExecutor(int(os.environ.get("PROSES", "6"))) as ex:
            for r, m in ex.map(satu, [(*k, saring) for k in KERJA if not modul or k[0] in modul]): semua.update(r); mulai.update(m)
        json.dump(mulai, open(catatan, "w"), indent=1); v = list(semua.values()); print(f"{len(semua)} klip, {sum(q[0] for q in v):.0f} detik audio, {time.time() - t:.0f} s, puncak tertinggi {max(q[2] for q in v)} dB, {sum(os.path.getsize(os.path.join(KELUAR, n + '.wav')) for n in semua) / 1048576:.0f} MB")
    bank(mulai)
