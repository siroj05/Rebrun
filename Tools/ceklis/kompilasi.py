"""Compile the game scripts in 6 seconds without opening Unity (docs/ceklis-aset.md, part E).

python -X utf8 Tools/ceklis/kompilasi.py

Uses the compiler and the argument file of Unity's own last build (Library/Bee), plus every new file in Assets/Scripts. It works
while Unity is closed or open and writes nothing into the project. Editor scripts, shaders and imports are still Unity's work."""
import os
import re
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
DATA = Path("C:/Program Files/Unity/Hub/Editor/6000.6.7f1/Editor/Data/DotNetSdk")


def main():
    files = sorted(ROOT.glob("Library/Bee/artifacts/*E.dag/Assembly-CSharp.rsp"), key=lambda f: f.stat().st_mtime)
    if not files:
        sys.exit("Belum ada hasil kompilasi Unity di Library/Bee. Buka Unity sekali dulu.")
    with tempfile.TemporaryDirectory() as folder:
        lines, known = [], set()
        for line in files[-1].read_text(encoding="utf-8").splitlines():
            source = re.match(r'"(Assets/.*\.cs)"$', line)
            if source:
                known.add(source[1])
                if not (ROOT / source[1]).exists():
                    continue
            if line.startswith("-out:"):
                line = f'-out:"{Path(folder).as_posix()}/game.dll"'
            elif line.startswith("-refout:"):
                continue
            lines.append(line)
        fresh = [f.relative_to(ROOT).as_posix() for f in (ROOT / "Assets/Scripts").rglob("*.cs") if f.relative_to(ROOT).as_posix() not in known]
        arguments = Path(folder) / "game.rsp"
        arguments.write_text("\n".join(lines + [f'"{f}"' for f in fresh]), encoding="utf-8")
        compiler = next(DATA.glob("sdk/*/Roslyn/bincore/csc.dll"))
        run = subprocess.run([str(DATA / "dotnet.exe"), str(compiler), "-nologo", "-noconfig", f"@{arguments}"], cwd=ROOT, capture_output=True,
                             text=True, encoding="utf-8", errors="replace", env=dict(os.environ, DOTNET_CLI_UI_LANGUAGE="en"))
        errors = list(dict.fromkeys(line for line in run.stdout.splitlines() if ": error " in line))
        print(*errors[:30], sep="\n", end="\n" if errors else "")
        print(f"kompilasi {'gagal: ' + str(len(errors)) + ' galat' if errors or run.returncode else 'bersih'}" + (f", berkas baru: {', '.join(Path(f).name for f in fresh)}" if fresh else ""))
        sys.exit(bool(errors or run.returncode))


if __name__ == "__main__":
    main()
