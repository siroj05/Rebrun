"""Turn a trooper model from Blender into a game squad (user 2026-12-12: squad system reusable, size per squad).

    python Tools/buat_regu.py <trooper.blend> <model key>       e.g. ../blender-assets/fraksi-1/infanteri-berat-f1/infanteri-berat-f1.blend infanteri_berat_f1
    (the model key is the trooper model, not the squad unit: SQUADS members name it as model="infanteri-berat-f1")

Model rules (what the Gemini prompt asks for):
- rigid mesh pieces parented under an Empty "akar" at the ground between the feet, front +Y, Z up, 1 unit = 1 m;
- the gun piece "laras" (or "senjata") with an Empty "moncong" at its muzzle; armour in the Faction kit materials,
  team colour in FX1_TEAM_COLOR, glow from the material's emission;
- one timeline marker per clip (idle, walk, run, aim, fire, walk_fire, hit, death_a, death_b) and one action per clip
  whose frame range gives the clip length. walk and run play in place (the script measures their speed).

Steps: Tools/paket_regu.py in headless Blender (bake, Recoil GLB, clips) into <blend folder>/paket, then tex1/tex2 and
the build picture (from a still*3q*.png next to the .blend if there is one), copies to Tools/recoil_units/<key> and
Assets/Resources/Faction2/Squads/<stem>.json, then Tools/import_faction2.py. Add the squad's stats to SQUADS in
Tools/prepare_recoil_live.py (troopers per squad = "size"), then package Recoil and build.
"""
import json
import shutil
import subprocess
import sys
from pathlib import Path

import numpy as np
from PIL import Image

PROJECT = Path(__file__).resolve().parents[1]
BLENDER = Path("C:/Program Files/Blender Foundation/Blender 5.2/blender.exe")


def textures(paket, stem, picture):
    """tex1: RGB base colour (AO in), A team mask. tex2: R emission, G reflection, A 255 (Recoil channel rules)."""
    maps = paket / "peta"

    def load(name, mode="RGB"):
        return np.asarray(Image.open(maps / f"{name}.png").convert(mode)).astype(np.float32) / 255

    base, ao = load("base-color"), load("ao", "L")
    team, emit, metal = load("mask-tim", "L"), load("emissive", "L"), load("metallic", "L")
    size = base.shape[0]
    tex1 = np.zeros((size, size, 4), np.uint8)
    tex1[..., :3] = np.clip(base * (.55 + .45 * ao)[..., None] * 255, 0, 255).round()
    tex1[..., 3] = (team > .5) * 255
    reflect = metal * 255 * .28
    reflect = np.where(reflect > 0, np.minimum(255, reflect * 2.2 + 7.65), 0)
    tex2 = np.zeros_like(tex1)
    tex2[..., 0] = (emit > .5) * 255
    tex2[..., 1] = reflect.round()
    tex2[..., 3] = 255
    out = paket / "unittextures"
    out.mkdir(exist_ok=True)
    for i, t in enumerate((tex1, tex2), 1):
        Image.fromarray(t).save(out / f"{stem}-tex{i}.png")
    pics = paket / "unitpics"
    pics.mkdir(exist_ok=True)
    if picture is not None:
        still = Image.open(picture).convert("RGBA")
        w, h = still.size
        side = min(w, h)
        still = still.crop(((w - side) // 2, (h - side) // 2, (w + side) // 2, (h + side) // 2))
    else:
        still = Image.new("RGBA", (256, 256), (60, 62, 58, 255))
    still.resize((256, 256), Image.LANCZOS).save(pics / f"{stem}.png")
    return {"piksel_tim": int((tex1[..., 3] > 128).sum()), "piksel_emisi": int((tex2[..., 0] > 128).sum())}


# Clips cut down to the part the squad needs: {stem: {clip: (first frame, frame count)}}, 0-based on the exported clip.
# Anti-Swarm F1 (GPT model, 2026-12-18): its fire clip is a whole demo burst (raise 15 frames, kicks every 3 frames,
# lower). SquadTroopers restarts the fire clip on every round, so keep one kick period of both guns: frames 15-18
# (frame 18 = frame 15, a seamless loop).
TRIM = {"infanteri-anti-swarm-f1": {"fire": (15, 4)}}


# Ground speed per clip where the model's own Blender record beats the foot-origin estimate: the Elite F1 troopers
# (user 2026-12-20) roll heel to toe on separate pieces, so the telapak origin under-reads; their roots carry
# run_speed_mps 6.875 and a 2.056 m walk cycle over 36 frames (PIVOT.md, audit max_slip_stance 2e-6 m).
SPEED = {stem: {"walk": 2.056 * 30 / 36, "walk_fire": 2.056 * 30 / 36, "run": 6.875}
         for stem in ("elite-smg-f1", "elite-gl-f1")}


def trim_clips(path, stem):
    speeds = SPEED.get(stem)
    if speeds:
        data = json.loads(path.read_text(encoding="utf-8"))
        for clip in data["clips"]:
            if clip["name"] in speeds:
                clip["speed"] = round(speeds[clip["name"]], 4)
                clip["stride"] = round(clip["speed"] * (clip["frames"] - 1) / clip["fps"], 4)
        path.write_text(json.dumps(data), encoding="utf-8")
    cuts = TRIM.get(stem)
    if not cuts:
        return
    data = json.loads(path.read_text(encoding="utf-8"))
    for clip in data["clips"]:
        if clip["name"] not in cuts:
            continue
        first, count = cuts[clip["name"]]
        assert first + count <= clip["frames"], f"{stem} {clip['name']}: cut past the clip"
        for piece in clip["pieces"]:
            for track in ("pos", "fwd", "up"):
                piece[track] = piece[track][first * 3:(first + count) * 3]
        clip["frames"], clip["loop"] = count, True
    path.write_text(json.dumps(data), encoding="utf-8")


def main():
    blend, key = Path(sys.argv[1]).resolve(), sys.argv[2]
    stem = key.replace("_", "-")
    paket = blend.parent / "paket"
    run = subprocess.run([str(BLENDER), "-b", str(blend), "--python", str(PROJECT / "Tools/paket_regu.py"),
                          "--", stem, str(paket)], capture_output=True, text=True)
    line = next((l for l in run.stdout.splitlines() if l.startswith("PAKET ")), None)
    if line is None:
        sys.exit("Blender step failed:\n" + "\n".join(run.stdout.splitlines()[-25:]) + run.stderr[-2000:])
    trim_clips(paket / "klip.json", stem)
    # Optional third argument: the build picture (otherwise a still*3q*.png next to the .blend).
    picture = Path(sys.argv[3]).resolve() if len(sys.argv) > 3 else \
        next(iter(sorted(blend.parent.glob("still*3q*.png"))), None)
    info = textures(paket, stem, picture)
    unit = PROJECT / "Tools/recoil_units" / key
    for folder in ("objects3d", "unittextures", "unitpics"):
        (unit / folder).mkdir(parents=True, exist_ok=True)
    shutil.copy2(paket / "objects3d" / f"{stem}.glb", unit / "objects3d")
    shutil.copy2(paket / "objects3d" / f"{stem}.glb.lua", unit / "objects3d")
    for i in (1, 2):
        shutil.copy2(paket / "unittextures" / f"{stem}-tex{i}.png", unit / "unittextures")
    shutil.copy2(paket / "unitpics" / f"{stem}.png", unit / "unitpics")
    clips = PROJECT / "Assets/Resources/Faction2/Squads"
    clips.mkdir(parents=True, exist_ok=True)
    shutil.copy2(paket / "klip.json", clips / f"{stem}.json")
    subprocess.run([sys.executable, str(PROJECT / "Tools/import_faction2.py")], check=True)
    print("REGU", key, line[6:], json.dumps(info))
    print(f"Next: add {key} to SQUADS in Tools/prepare_recoil_live.py, package Recoil, build.")


if __name__ == "__main__":
    main()
