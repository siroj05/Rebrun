"""Ink lines on every remaining Faction 1 unit and building (user 2026-12-18: "sisa unit kasih ink lines, termasuk
bangunan"; F1 only). Wrecks get none.

Per model, the source is the experimental copy when Tools/recoil_units/<unit>/objects3d has it, else v3's game:
  * experimental units: the untouched tex1 is kept once in Tools/recoil_units/<unit>/tex-asli/ and the lines are
    drawn from that copy into unittextures/ (so running this again never stacks lines);
  * v3 models: GLB + .glb.lua + tex2 are copied into Tools/recoil_units/ink_f1/ and the inked tex1 written there
    (prepare_recoil_live.py: prepare_ink_lines copies it over v3's; Tools/import_faction2.py imports it).
tex1 keeps its size (tambah_ink_lines.ink keep_size). Unit and texture names come from each .glb.lua.

    python Tools/ink_semua_f1.py
"""
import re
import shutil
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from tambah_ink_lines import ink  # noqa: E402

PROJECT = Path(__file__).resolve().parents[1]
UNITS = PROJECT / "Tools/recoil_units"
V3 = PROJECT.parent / "rts-pc-v3/game/RTSPC.sdd"
OUT = UNITS / "ink_f1"
# heavy-tank left out (user 2026-12-18): the new Heavy Tank F1 (Tools/recoil_units/heavy_tank_f1) bakes its own ink lines.
# tank-mbt-t2-f1 left out (user 2026-12-19): the new Super Heavy F1 T2 model (Tools/recoil_units/tank_mbt_t2_f1) bakes its own.
STEMS = ("artileri-ringan", "artileri-roket-t2-f1", "ekstraktor-besi", "gardu", "gudang",
         "infanteri-anti-swarm-f1", "infanteri-bazooka-f1", "infanteri-berat-f1", "infanteri-rifle-f1", "infanteri-sniper-f1", "inti-komando",
         "konverter-besi", "menara-pertahanan", "pabrik-kendaraan", "pabrik-robot", "pabrik-t2-kendaraan",
         "pabrik-t2-robot", "pengintai", "pompa-minyak", "radar", "robot-anti-swarm", "robot-artileri",
         "robot-assault-t2-f1", "robot-infanteri", "robot-insinyur", "robot-penyerbu", "robot-raider", "robot-roket",
         "robot-skirmisher", "tank-ringan", "tiang-relay")


def textures(lua):
    text = lua.read_text(encoding="utf-8")
    return re.search(r'tex1 = "([^"]+)"', text)[1], re.search(r'tex2 = "([^"]+)"', text)[1]


def main(only=()):
    for stem in only or STEMS:
        own = [p for p in UNITS.glob(f"*/objects3d/{stem}.glb") if p.parent.parent != OUT]
        if own:
            unit = own[0].parent.parent
            glb = own[0]
            t1, t2 = textures(glb.with_suffix(".glb.lua"))
            original = unit / "tex-asli" / t1
            if not original.exists():
                original.parent.mkdir(exist_ok=True)
                shutil.copy2(unit / "unittextures" / t1, original)
            src2, target = unit / "unittextures" / t2, unit / "unittextures" / t1
        else:
            glb = V3 / "objects3d" / f"{stem}.glb"
            t1, t2 = textures(glb.with_suffix(".glb.lua"))
            for folder in ("objects3d", "unittextures"):
                (OUT / folder).mkdir(parents=True, exist_ok=True)
            shutil.copy2(glb, OUT / "objects3d" / glb.name)
            shutil.copy2(glb.with_suffix(".glb.lua"), OUT / "objects3d" / f"{stem}.glb.lua")
            shutil.copy2(V3 / "unittextures" / t2, OUT / "unittextures" / t2)
            original, src2, target = V3 / "unittextures" / t1, OUT / "unittextures" / t2, OUT / "unittextures" / t1
            glb = OUT / "objects3d" / glb.name
        image, cover = ink(glb, original, src2, keep_size=True)
        image.save(target)
        print(f"{stem:22s} {'experimental' if own else 'v3':12s} {image.size[0]}px  ink {cover * 100:.1f}%", flush=True)


if __name__ == "__main__":
    main(sys.argv[1:])
