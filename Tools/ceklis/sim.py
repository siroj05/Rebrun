"""Headless matches for the checklist (docs/ceklis-aset.md, part D). No Unity needed.

python -X utf8 Tools/ceklis/sim.py dasar                 list of all unit data at the last commit, before anything is changed
python -X utf8 Tools/ceklis/sim.py semua KEY             data, keluar, tembakan, duel and ai; ticks what passes in the
                                                         list that ceklis.py KEY has made
python -X utf8 Tools/ceklis/sim.py duel,ai KEY           only these
python -X utf8 Tools/ceklis/sim.py semua KEY boleh=a,b   other names that were changed on purpose
python -X utf8 Tools/ceklis/sim.py file.lua KEY 90       an own test with the same runner, for so many seconds (@UNIT@ = KEY)
python -X utf8 Tools/ceklis/sim.py file.lua KEY 600 ai   the same with three AI teams of the unit's faction, as in the ai test
peta=KEY plays on another map than Green Peak; EXPERIMENTAL_RECOIL_ENGINE=folder in the environment takes another engine.

At most two matches at once, 9 s between starts: one takes up to 7.8 GB while it loads. A match uses every processor core, so
none runs while the user has the game or Unity open: it stops, waits until that is closed, and starts again (their game stood still
for seconds on 2026-12-26). The copies of the game are deleted afterwards. Results stay in Logs/Ceklis; what belongs to a commit (data and duels of the old version) is made only once."""
import io
import os
import re
import shutil
import subprocess
import sys
import tarfile
import threading
import time
import zlib
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import ceklis
from ceklis import ROOT, TOOLS, WORK

ENGINE = Path(os.environ.get("EXPERIMENTAL_RECOIL_ENGINE") or ROOT.parent / "recoil-fork/engine")
MAP, PORT = next((x[5:] for x in sys.argv if x.startswith("peta=")), "puncakedit"), 9310
# test: match arguments, longest time in seconds, AI plays
TESTS = {"data": ("12", 150, False), "keluar": ("22", 240, False), "lift": ("12", 300, False), "tembakan": ("12", 180, False), "rumah": ("12", 180, False), "duel": ("12", 600, False), "ai": ("2222", 420, True)}
slots, gate, last_start = threading.Semaphore(2), threading.Lock(), [0.0]


def take_port():
    """A port, and with it a folder, that no other sim.py is using: two of them in one folder overwrite each other's game."""
    WORK.mkdir(parents=True, exist_ok=True)
    for port in range(PORT, PORT + 40):
        lock = WORK / f"port-{port}.lock"
        try:
            if lock.exists() and time.time() - lock.stat().st_mtime > 1800:   # left by a run that was stopped
                lock.unlink()
            lock.open("x").close()
            return port, lock
        except (FileExistsError, PermissionError):
            continue
    raise RuntimeError("tidak ada port kosong")


def user_plays():
    """The game itself (the .exe) or a Unity editor is open."""
    return bool(re.search(r"^(experimental|unity)\.exe", subprocess.run(["tasklist"], capture_output=True, text=True, errors="replace").stdout, re.M | re.I))


def memory_free():
    out = subprocess.run(["powershell", "-NoProfile", "-Command", "(Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory"], capture_output=True, text=True).stdout
    return int(out.strip() or 0) / 1048576


def old_builder(folder):
    """prepare_recoil_live.py in `folder`, which gets Tools as it was at the last commit: tracked files from git; models and textures, which
    are not in git, from what ceklis.py put aside before they were replaced, else the present ones (linked, not copied)."""
    shutil.rmtree(folder, ignore_errors=True)
    folder.mkdir(parents=True)
    archive = subprocess.run(["git", "archive", "HEAD", "Tools"], cwd=ROOT, capture_output=True, check=True).stdout
    with tarfile.open(fileobj=io.BytesIO(archive)) as tar:
        tar.extractall(folder, filter="data")
    aside = [x for x in WORK.glob(f"cadangan/*-{ceklis.commit()}") if x.is_dir()]
    now = ceklis.git("ls-files", "-o", "-i", "--exclude-standard", "Tools/recoil_units").splitlines()
    for root, names in [*((a, [f.relative_to(a).as_posix() for f in a.rglob("*") if f.is_file()]) for a in aside), (ROOT, now)]:
        for name in names:
            if name.startswith("Tools/") and "__pycache__" not in name and not (folder / name).exists():
                (folder / name).parent.mkdir(parents=True, exist_ok=True)
                os.link(root / name, folder / name)
    for name, was, becomes in (("test_recoil_paths.py", "PROJECT = Path(__file__).resolve().parents[1]", f"PROJECT = Path({str(ROOT)!r})"),
                               ("prepare_recoil_live.py", 'PROJECT / "Tools/', '__import__("pathlib").Path(__file__).resolve().parents[1] / "Tools/')):
        path = folder / "Tools" / name
        text = path.read_text(encoding="utf-8")
        assert was in text, f"{name}: {was}"
        path.write_text(text.replace(was, becomes), encoding="utf-8", newline="\n")
    return folder / "Tools/prepare_recoil_live.py"


def match(script, key, factions, limit, ai, old=False, land=MAP):
    """One headless match with `script` as an extra gadget. Returns its UJI lines and the errors of the game."""
    while True:
        if user_plays():
            print(f"{script.stem}: game atau Unity sedang dibuka, tes menunggu", flush=True)
            while user_plays():
                time.sleep(15)
        result = one_match(script, key, factions, limit, ai, old, land)
        if result:
            return result


def one_match(script, key, factions, limit, ai, old, land):
    """None when it was stopped because the user opened the game."""
    with slots:
        with gate:
            time.sleep(max(0, 9 - (time.time() - last_start[0])))
            while memory_free() < 9:
                time.sleep(5)
            last_start[0] = time.time()
            port, lock = take_port()
        builder = TOOLS / "prepare_recoil_live.py"
        folder = ROOT / f"Logs/Pathfinding/recoil-live-{port}"
        try:
            if old:
                builder = old_builder(WORK / f"lama-{port}")
            made = subprocess.run([sys.executable, str(builder), str(port), "0123456789abcdef" * 2, "--faction2", "--map", land, "--players", str(len(factions)), "--factions", factions],
                                  cwd=builder.parent, capture_output=True, text=True, encoding="utf-8", errors="replace")
            if made.returncode:
                return [], ["prepare_recoil_live.py gagal: " + made.stderr.strip()[-600:]]
            game = folder / "games/RTSPC.sdd"
            (game / "LuaUI/main.lua").write_text("-- test\n")
            (game / "LuaRules/Gadgets/zz_uji.lua").write_text(script.read_text(encoding="utf-8").replace("@UNIT@", key), encoding="utf-8")
            start = folder / "start.txt"
            text = start.read_text()
            text = text if ai else text.replace("lawanuji=1;", "lawanuji=0;")
            start.write_text(text.replace("GameStartDelay=0;", "GameStartDelay=0;MinSpeed=30;MaxSpeed=30;", 1))
            log = folder / "uji.log"
            with log.open("wb") as out:
                run = subprocess.Popen([str(ENGINE / "spring-headless.exe"), "--isolation", "--isolation-dir", str(folder), "--write-dir", str(folder), "--config", str(folder / "bridge.cfg"),
                                        "--only-local", "--nocolor", "--hidden", str(start)], stdout=out, stderr=subprocess.STDOUT,
                                       creationflags=subprocess.BELOW_NORMAL_PRIORITY_CLASS)
                end, asked, stopped = time.time() + limit, time.time(), False
                while time.time() < end and run.poll() is None and not re.search(rb"UJI END|Failed to load: zz_uji", log.read_bytes()[-4000:]):
                    time.sleep(.5)
                    if time.time() - asked > 3:
                        asked, stopped = time.time(), user_plays()
                        if stopped:
                            break
                run.kill()
                run.wait()
            if stopped:
                return None
            lines = [re.sub(r"^(\[.*?\])+ ", "", x) for x in log.read_text(encoding="utf-8", errors="replace").splitlines()]
        finally:
            shutil.rmtree(WORK / f"lama-{port}", ignore_errors=True)
            shutil.rmtree(folder, ignore_errors=True)
            lock.unlink(missing_ok=True)
    found = [x[x.index("UJI ") + 4:] for x in lines if "UJI " in x]
    # Lua errors only: the engine itself complains about textures it cannot load without a screen
    errors = list(dict.fromkeys(x[:300] for x in lines if re.search(r"LuaRules.*error|Failed to load|\[string .*\]:\d+:|attempt to |Error in ", x, re.I) and "UJI" not in x))
    if "END" not in found:
        errors.append(f"tidak selesai dalam {limit} detik")
    return found, errors


def base_data():
    """Unit data of the last commit, made once per commit."""
    path = WORK / f"data-{ceklis.commit()}.txt"
    if not path.exists():
        found, errors = match(HERE / "uji_data.lua", "", "12", 150, False, old=True)
        assert found and not errors, errors[:3]
        WORK.mkdir(parents=True, exist_ok=True)
        path.write_text("\n".join(x for x in found if x[:2] in ("U ", "W ", "M ", "E ")), encoding="utf-8")
    return path


def table(lines):
    return {" ".join(x.split(" ", 2)[:2]): x.split(" ", 2)[2] for x in lines if x[:2] in ("U ", "W ", "M ", "E ")}


def leaves(text):
    """path=value for every entry of a dumped table."""
    out, path, word = set(), [], ""
    for c in text:
        if c == "{":
            path.append(word.rstrip("=")); word = ""
        elif c in ",}":
            if word:
                out.add(".".join(path[1:] + [word]))
            word = ""
            if c == "}":
                path.pop()
        else:
            word += c
    return out


def check_data(key, allowed):
    old = table(base_data().read_text(encoding="utf-8").splitlines())
    found, errors = match(HERE / "uji_data.lua", key, *TESTS["data"])
    new = table(found)
    (WORK / f"data-{key}.txt").write_text("\n".join(x for x in found if x != "END"), encoding="utf-8")
    report, strange = [], []
    mine = {key, *re.findall(r"rts_\w+", new.get(f"E {key}", "").split("guns=")[-1].split(" ")[0])}
    mine |= {f"rts_{key}", f"regu_{key}"} | set(allowed)   # weapon, and the movement class of a squad
    for k in sorted(old.keys() | new.keys()):
        if old.get(k) == new.get(k):
            continue
        name = k.split(" ", 1)[1]
        what = "baru" if k not in old else "hilang" if k not in new else ""
        if not what:
            a, b = leaves(old[k]), leaves(new[k])
            what = " ".join(sorted(a - b))[:150] + " -> " + " ".join(sorted(b - a))[:150]
        report.append(f"{k}: {what}")
        # a factory that lists the unit now, or its counterpart, changes only in its build list
        only_list = k in old and k in new and all("buildOptions" in x for x in leaves(old[k]) ^ leaves(new[k]))
        if name not in mine and not name.startswith(key) and not only_list:
            strange.append(name)
    facts = [x[2:] for x in found if x.startswith("F ")]
    bad = errors + [x for x in found if x.startswith("GAGAL")]
    for burst in re.findall(r"tiap ([\d.]+) dtk", " ".join(facts)):
        if abs(float(burst) * 30 - round(float(burst) * 30)) > .02:
            bad.append(f"jeda beruntun {burst} dtk bukan frame utuh")
    if not any("dibuat di" in x for x in facts) and not key.startswith(ceklis.BUILDINGS):
        bad.append("tidak ada pabrik yang membuatnya")
    if strange:
        bad.append("berubah tanpa disengaja: " + ", ".join(dict.fromkeys(strange)))
    return bad, f"{len(report)} dari {len(new)} entri berubah, semuanya disengaja" if report else f"tidak ada yang berubah dari {len(new)} entri", report + facts


def last_pass(found):
    """Rows of the last pass through all opponents, and the number of passes. Results from before there were passes hold all four."""
    marks = [i for i, x in enumerate(found) if x.startswith("PUTARAN ")]
    return [x for x in found[marks[-1] if marks else 0:] if x.startswith("D ")], int(found[marks[-1]].split()[1]) if marks else 4


def out_of_time(found, errors):
    """Errors that remain when a duel that ran out of time counts from two passes on (40 duels with each opponent)."""
    return [e for e in errors if not (e.startswith("tidak selesai") and any(x.startswith("PUTARAN ") for x in found) and last_pass(found)[1] >= 2)]


def now_and_before(script, key, setup, path, wanted=True):
    """The same match with the present game and with the one of the last commit, side by side. The old result is kept in `path`, for this
    script only: after a change of the script (e.g. other opponents) the old game plays again."""
    path = path.with_name(f"{path.stem}-{zlib.crc32(Path(script).read_bytes()):08x}.txt")
    with ThreadPoolExecutor(2) as pool:
        now = pool.submit(match, script, key, *setup)
        before = pool.submit(match, script, key, *setup, old=True) if wanted and not path.exists() else None
        lines, errors = now.result()
        errors = out_of_time(lines, errors)
        if before:
            old = out_of_time(*before.result())
            if old:
                errors = errors + ["versi lama tidak jalan: " + old[0]]
            else:
                path.write_text("\n".join(before.result()[0]), encoding="utf-8")
    return lines, errors, path.read_text(encoding="utf-8").splitlines() if path.exists() else []


def check_duel(key):
    known = f"U {key}" in table(base_data().read_text(encoding="utf-8").splitlines())
    lines, errors, before = now_and_before(HERE / "uji_duel.lua", key, TESTS["duel"], WORK / f"duel-{key}-{ceklis.commit()}.txt", known)
    rows, passes = last_pass(lines)
    rate = lambda found: {x.split()[1]: int(re.search(r"menang\s+(\d+)%", x)[1]) for x in found}
    new, old = rate(rows), rate(last_pass(before)[0])
    if errors or not new:
        return errors or ["tidak ada hasil duel"], "", lines
    mean = sum(new.values()) / len(new)
    report = [x[2:] + (f"  (dulu {old[x.split()[1]]}%)" if x.split()[1] in old else "") for x in rows]
    if old:
        before = sum(old.values()) / len(old)
        text = f"menang {mean:.0f}% rata-rata, unit lama {before:.0f}%"
        return ([] if abs(mean - before) <= 10 else [text + ": selisihnya lebih dari 10, setel angkanya"]), text, report
    text = f"menang {mean:.0f}% rata-rata, tidak ada unit lama untuk dibandingkan"
    return ([] if 35 <= mean <= 65 else [text]), text, report


def check_ai(key):
    """Three AI teams (team 0 is the idle player), now and at the last commit: do they build KEY, and is the army as large as before."""
    factions = "2222" if key.endswith("_f2") else "1111"
    late = "_t2" in key or key.startswith("heavy_tank")   # Tech 2, as in uji_ai.lua
    lines, errors, before = now_and_before(HERE / "uji_ai.lua", key, (factions, TESTS["ai"][1] * (3 if late else 1), True),
                                           WORK / f"ai-{factions}{'-t2' if late else ''}-{ceklis.commit()}.txt")

    def read(found):
        rows = [x.split() for x in found if x.startswith("R ")]
        return [(int(r[1]), r[2], int(r[3]), int(r[4]), int(r[5]), int(r[6]), int(r[7]), r[8]) for r in rows if r[1] != "0"]
    new, old = read(lines), read(before)
    if errors or not new:
        return errors or ["tidak ada hasil laga"], "", lines
    army = lambda rows: sum(r[3] for r in rows if r[7] == "gerak")
    count = lambda rows, name: sum(r[2] for r in rows if r[1] == name)
    own = [r for r in new if r[1] == key]
    text = (f"{count(new, key)} dibuat 3 tim AI, pertama di detik {min(r[4] for r in own)}, damage {sum(r[5] for r in own)}, gugur {sum(r[6] for r in own)}; "
            if own else "") + f"besi pasukan {army(new)} (dulu {army(old)})"
    report = [f"{name}: {count(new, name)} (dulu {count(old, name)})" for name in sorted({r[1] for r in new + old if r[7] == "gerak"})]
    bad = [] if own else [f"{key} tidak pernah dibuat AI dalam {24 if late else 12} menit"]
    if old and army(new) < .7 * army(old):
        bad.append(f"besi pasukan AI turun dari {army(old)} jadi {army(new)}")
    return bad, text, report


def check(test, key, allowed):
    if test == "data":
        return check_data(key, allowed)
    if test == "duel":
        return check_duel(key)
    if test == "ai":
        return check_ai(key)
    if test == "rumah":   # Green Peak has no houses
        lines, errors = match(HERE / "uji_penghalang.lua", "medium_tank:" + key, *TESTS[test], land="cinderreach")
        if "F artileri" in lines and not errors and any(x.startswith("HASIL OK") for x in lines):   # its target there is too close for it
            lines, errors = match(HERE / "uji_lewat_atap.lua", key, *TESTS[test], land="cinderreach")
    else:
        lines, errors = match(HERE / f"uji_{test}.lua", key, *TESTS[test])
    result = next((x[6:] for x in lines if x.startswith("HASIL ")), "")
    bad = errors + [x for x in lines if x.startswith("GAGAL")] + ([] if result.startswith("OK") else [result or "tidak ada hasil"])
    return bad, result.removeprefix("OK "), [x[2:] for x in lines if x.startswith("F ")]


def main():
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    if sys.argv[1] == "dasar":
        return print("data dasar:", base_data().relative_to(ROOT).as_posix())
    if user_plays():
        sys.exit("Game atau Unity sedang terbuka: simulasi memakai semua inti prosesor dan bisa membuat permainannya macet")
    what, key = sys.argv[1], sys.argv[2]
    WORK.mkdir(parents=True, exist_ok=True)
    if what.endswith(".lua"):
        ai = "ai" in sys.argv[4:]
        factions = ("2222" if key.endswith("_f2") else "1111") if ai else "12"
        lines, errors = match(Path(what), key, factions, float(sys.argv[3]) if len(sys.argv) > 3 else 120, ai)
        return print(*lines, *("ERROR " + e for e in errors), sep="\n")
    asset = ceklis.Asset(key)
    applies = [r[1] for r in ceklis.items() if r[3] == "simulasi" and asset.takes(r[4])]
    tests = applies if what == "semua" else what.split(",")
    allowed = next((x[6:].split(",") for x in sys.argv if x.startswith("boleh=")), [])
    if "data" in tests or "duel" in tests:
        base_data()   # before the threads: both need it
    ticking = threading.Lock()

    def run(test):
        began = time.time()
        try:
            bad, text, report = check(test, key, allowed)
        except Exception as e:
            bad, text, report = [f"{type(e).__name__}: {e}"], "", []
        with ticking:
            (WORK / f"{test}-{key}-laporan.txt").write_text("\n".join([*report, *bad, text]), encoding="utf-8")
            print(f"[{' ' if bad else 'x'}] {test} ({time.time() - began:.0f} dtk): " + ("; ".join(bad)[:500] if bad else text))
            for line in report[:24]:
                print("      " + line[:230])
            sys.stdout.flush()
            if not bad and ceklis.state_path(key).exists():   # a test of an old unit does not start a list
                ceklis.tick(key, test, text, asset=asset)
    threads = [threading.Thread(target=run, args=(t,)) for t in tests]
    for t in threads:
        t.start()
    for t in threads:
        t.join()


if __name__ == "__main__":
    main()
