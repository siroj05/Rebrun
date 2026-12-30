"""One Unity launch for every test stage an asset needs (docs/ceklis-aset.md, part E).

python -X utf8 Tools/ceklis/unity.py railf2 barracksf2::robot_skirmisher_f2 mainmenu
python -X utf8 Tools/ceklis/unity.py railf2:jalan,tembak          only these parts of a stage
python -X utf8 Tools/ceklis/unity.py                              only import and compile

A stage is NAME[:parts[:unit]]. Unity compiles while it opens; on a compile error it is closed at once and the errors are
printed. The stages then run one after another in the same Unity (MapEditorCheck.cs reads the queue). Reports go to
Logs/RtsUiCheck/laporan-NAME.txt, pictures and films next to them. Refuses to start while another Unity is open."""
import json
import os
import re
import shutil
import subprocess
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
FOLDER, UNITY = ROOT / "Logs/RtsUiCheck", "C:/Program Files/Unity/Hub/Editor/6000.6.7f1/Editor/Unity.exe"
REQUEST, QUEUE, REPORT = FOLDER / "editor-check-request.json", FOLDER / "editor-check-queue.txt", FOLDER / "editor-check-report.txt"
RESOURCES = ROOT / "Assets/Resources"
TRIAL = "PathTest/ujieditor", "PathTest/ujieditor.meta", "RtsUi/Maps/ujieditor.jpg", "RtsUi/Maps/ujieditor.jpg.meta"   # what the stage "editor" saves
QUIET = 600   # seconds without a new line in any report before Unity counts as stuck


def compile_errors(log):
    text = log.read_text(encoding="utf-8", errors="replace") if log.exists() else ""
    return list(dict.fromkeys(re.findall(r"^.*(?:error CS\d+|Shader error).*$", text, re.M)))


def main():
    running = subprocess.run(["tasklist"], capture_output=True, text=True, errors="replace").stdout
    if re.search(r"^unity\.exe", running, re.M | re.I):
        sys.exit("Unity sedang terbuka. Tutup dulu, atau kerjakan yang tidak butuh Unity.")
    if re.search(r"^experimental\.exe", running, re.M | re.I):
        sys.exit("Game-nya (.exe) sedang dimainkan. Tunggu sampai ditutup: tes Unity bisa membuat permainannya macet.")
    stages = []
    for word in sys.argv[1:]:
        name, parts, unit = (word.split(":") + ["", ""])[:3]
        stages.append(dict(stage=name, map=parts, unit=unit, quit=True))
    if len({s["stage"] for s in stages}) < len(stages):
        sys.exit("Tahap yang sama dua kali: laporannya satu berkas, jadi yang kedua tidak akan terbaca. Jalankan terpisah.")
    FOLDER.mkdir(parents=True, exist_ok=True)
    for old in (REQUEST, QUEUE, REPORT, ROOT / "Temp/UnityLockfile", *(FOLDER / f"laporan-{s['stage']}.txt" for s in stages)):
        old.unlink(missing_ok=True)
    log = FOLDER / "ceklis-unity.log"
    log.unlink(missing_ok=True)
    command = [UNITY, "-projectPath", str(ROOT), "-logFile", str(log)]
    if not stages:
        code = subprocess.run([*command, "-batchmode", "-quit"]).returncode
        errors = compile_errors(log)
        print(*errors[:20], f"kompilasi {'gagal' if errors or code else 'bersih'} (kode {code})", sep="\n")
        sys.exit(bool(errors or code))
    REQUEST.write_text(json.dumps(stages[0]), encoding="utf-8")
    QUEUE.write_text("\n".join(json.dumps(s) for s in stages[1:]), encoding="utf-8")
    saves = any(s["stage"] in ("editor", "all") for s in stages)
    menu, trial = (RESOURCES / "RtsUi/Maps.json").read_bytes(), [RESOURCES / p for p in TRIAL if not (RESOURCES / p).exists()]
    began = seen = time.time()
    unity = subprocess.Popen(command, env=dict(os.environ, EXPERIMENTAL_REGU_LOG="0"))
    finished, problem = 0, ""
    while unity.poll() is None and not problem:
        time.sleep(2)
        reports = [FOLDER / f"laporan-{s['stage']}.txt" for s in stages]
        times = [f.stat().st_mtime for f in (REPORT, *reports) if f.exists()]
        seen = max([seen, *times])
        done = sum(f.exists() for f in reports)
        if done > finished:
            finished = done
            print(f"{time.time() - began:4.0f} dtk: {done} dari {len(stages)} tahap selesai", flush=True)
        if not times and compile_errors(log):
            problem = "tidak bisa dikompilasi"
        elif finished == len(stages) and time.time() - seen > 45:
            problem = "macet waktu keluar"   # the reports are complete, only its own shutdown hangs
        elif time.time() - seen > QUIET:
            problem = f"tidak ada kabar selama {QUIET} detik"
    if problem:   # only the Unity started above
        subprocess.run(["taskkill", "/PID", str(unity.pid), "/T", "/F"], capture_output=True)
        print("Unity ditutup:", problem)
        time.sleep(2)
        backup = ROOT / "Temp/__Backupscenes"   # closed in Play Mode it leaves one of the test scene, and the next start waits for an answer
        if backup.exists() and all(f.stat().st_mtime > began for f in backup.iterdir()):
            shutil.rmtree(backup, ignore_errors=True)
    for left in (REQUEST, QUEUE):
        left.unlink(missing_ok=True)
    if saves:   # its test map must not stay in the project or in the menu
        for left in trial:
            shutil.rmtree(left) if left.is_dir() else left.unlink(missing_ok=True)
        (RESOURCES / "RtsUi/Maps.json").write_bytes(menu)
    print(*compile_errors(log)[:20], sep="\n")
    good, bad = True, []
    for s in stages:
        report = FOLDER / f"laporan-{s['stage']}.txt"
        lines = report.read_text(encoding="utf-8", errors="replace").splitlines() if report.exists() else ["ERROR tidak sempat jalan"]
        bad += [f"{s['stage']}: {x[:300]}" for x in lines if x.startswith("ERROR")]
        good &= lines[-1] == "DONE no errors"
        print(f"== {s['stage']}", *(x[:600] for x in lines if not x.startswith("SHOT")), sep="\n")
    good &= not bad
    print(*bad, sep="\n")   # once more at the end, so that they are seen without reading everything
    print(f"{time.time() - began:.0f} detik, {'semua tahap lolos' if good else 'ADA YANG GAGAL'}")
    sys.exit(not good)


if __name__ == "__main__":
    main()
