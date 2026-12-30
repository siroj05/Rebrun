"""Checklist for putting one asset into the game. The list itself is docs/ceklis-aset.md, the state per asset docs/ceklis/KEY.md.

python -X utf8 Tools/ceklis/ceklis.py KEY                       run the automatic checks and show what is left
python -X utf8 Tools/ceklis/ceklis.py KEY ok ITEM "evidence"    tick an item checked by eye or in Unity
python -X utf8 Tools/ceklis/ceklis.py KEY lewati ITEM "reason"  the item does not apply to this asset
python -X utf8 Tools/ceklis/ceklis.py semua                     automatic checks of every new Faction 2 asset, a line each

The first run for a key copies the files git does not keep (model, textures, portrait) to Logs/Ceklis/cadangan. A tick falls
off by itself when a file it depends on has changed; the item then says which one."""
import datetime
import getpass
import hashlib
import json
import re
import shutil
import struct
import subprocess
import sys
import tempfile
from concurrent.futures import ProcessPoolExecutor
from functools import cached_property
from pathlib import Path

import numpy as np
from PIL import Image, ImageFont

ROOT = Path(__file__).resolve().parents[2]
TOOLS, RESOURCES, SCRIPTS = ROOT / "Tools", ROOT / "Assets/Resources", ROOT / "Assets/Scripts"
MODELS, WORK = RESOURCES / "Faction2/Models", ROOT / "Logs/Ceklis"
LIST, STATE = ROOT / "docs/ceklis-aset.md", ROOT / "docs/ceklis"
sys.path.insert(0, str(TOOLS))
Image.MAX_IMAGE_PIXELS = None

BUILDINGS = ("pabrik_", "inti_", "menara_", "gardu_", "gudang_", "konverter_", "tiang_", "ekstraktor", "pompa", "radar")
NEW_F2 = ("medium_tank_f2", "medium_tank_destroyer_f2", "pengintai_f2", "tank_insinyur_f2", "medium_artileri_f2",
          "artileri_ringan_f2", "tank_ringan_f2", "robot_riot_f2", "raider_f2", "robot_anti_swarm_f2", "robot_skirmisher_f2",
          "robot_infanteri_f2", "robot_roket_f2", "robot_mg_f2", "robot_penyerbu_f2", "robot_anti_armor_t2_f2", "heavy_tank_f2", "robot_elit_t2_f2",
          "inti_komando_f2", "pabrik_robot_f2", "pabrik_kendaraan_f2", "pabrik_t2_robot_f2", "pabrik_t2_kendaraan_f2")
# Metres free, width and height. The block of the Vehicle Factory slides apart, so nothing hangs over that gap.
DOORS = {"pabrik_kendaraan_f2": (7.5, 99), "pabrik_robot_f2": (5.3, 5.15), "inti_komando_f2": (5.4, 6.67)}
# Factories with a lift: what they build, and how far the walls of the shaft are from the middle of a unit on it, in eight
# directions clockwise from the front (m).
SHAFTS = {"pabrik_t2_robot_f2": (("robot_assault_t2_f2", "robot_anti_armor_t2_f2"), (5.0,) * 8),
          "pabrik_t2_kendaraan_f2": (("heavy_tank_f2", "tank_mbt_t2_f2", "artileri_roket_t2_f2"), (10.4, 10.89, 5.0, 7.78, 6.0, 7.78, 5.0, 10.89))}
STRIP = {"kendaraan": 40, "robot": 40, "regu": 14, "bangunan": 400}   # pixels from the player's camera, for a squad per trooper
ITEM = re.compile(r"^- \[ \] \*\*(\w+)\*\* (.+?) \*\((\w+)(?:, khusus ([^;)]+))?(?:; ulang kalau ([^)]+) berubah)?\)\*$")


def words(text):
    return tuple(re.findall(r"\w+", re.sub(r"\b(dan|atau)\b", " ", text or "")))


def items():
    """(section, id, text, way, kinds, depends on) for every line of the list."""
    section = ""
    for line in LIST.read_text(encoding="utf-8").splitlines():
        if line.startswith("### "):
            section = line[4:]
        elif line.startswith("- [ ]"):
            found = ITEM.match(line)
            assert found, "ceklis-aset.md, baris tidak terbaca: " + line
            yield section, found[1], found[2], found[3], words(found[4]), words(found[5])


def git(*arguments):
    return subprocess.run(["git", *arguments], cwd=ROOT, capture_output=True, text=True, encoding="utf-8", errors="replace").stdout


def commit():
    return git("rev-parse", "--short", "HEAD").strip()


def digest(*parts):
    code = hashlib.sha1()
    for part in parts:
        code.update(part.read_bytes() if isinstance(part, Path) else str(part).encode())
    return code.hexdigest()[:10]


class Asset:
    def __init__(self, key):
        import prepare_recoil_live as builder
        self.key, self.small_arms = key, builder.SMALL_ARMS
        self.squad = next((s for s in builder.SQUADS if s["key"] == key), None)
        self.kind = "regu" if self.squad else "bangunan" if key.startswith(BUILDINGS) else "robot" if key.startswith("robot_") else "kendaraan"
        names = dict.fromkeys(m["model"].replace("-", "_") for m in self.squad["members"]) if self.squad else [key]
        self.folders = [TOOLS / "recoil_units" / name for name in names]
        lost = [f.name for f in self.folders if not (f / "objects3d").is_dir()]
        if lost:
            sys.exit(f"Tools/recoil_units/{lost[0]} belum ada: kemas dulu modelnya (paket_*.py)")
        self.glbs = [f / "objects3d" / (f.name.replace("_", "-") + ".glb") for f in self.folders]
        self.models = [g.stem for g in self.glbs]
        parts = re.split(r"(?m)^(?=def |[A-Z_]{4,} = )", (TOOLS / "prepare_recoil_live.py").read_text(encoding="utf-8"))
        self.block = json.dumps(self.squad, sort_keys=True) if self.squad else "".join(
            p for p in parts if p.startswith("def prepare_") and re.search(rf"recoil_units/{key}\"", p))
        self.portrait = RESOURCES / f"RtsUi/Portraits/{key.replace('_', '-')}.png"

    def takes(self, kinds):
        """Does a line of the list that is only for these kinds apply? "lift": factories that lift their units out of the ground."""
        return not kinds or self.kind in kinds or "lift" in kinds and "customParams.lift" in self.block

    # ----- files -----
    def textures(self, i):
        return [self.folders[i] / f"unittextures/{self.models[i]}-tex{n}.png" for n in (1, 2)]

    @cached_property
    def rigs(self):
        return [f for f in (folder / f"{folder.name}-rig.lua" for folder in self.folders) if f.exists()]

    @cached_property
    def scripts(self):
        if self.squad:
            return [TOOLS / "recoil_regu.lua"]
        names = re.findall(r"Tools/(recoil_\w+\.lua)", self.block) + ["recoil_" + n for n in re.findall(r'script = "(\w+\.lua)"', self.block)]
        return [TOOLS / name for name in dict.fromkeys(names) if (TOOLS / name).exists()]

    @cached_property
    def clips(self):
        places = [RESOURCES / "Faction2" / ("Squads" if self.squad else "Gaits") / (m + ".json") for m in self.models]
        return [p for p in places if p.exists()]

    @cached_property
    def sounds(self):
        """Weapons of this asset, the entries of the sound table, and the clips behind them."""
        bank = json.loads((RESOURCES / "Audio/bank.json").read_text(encoding="utf-8"))
        named = lambda text: set(re.findall(r"\bweapons\.(rts_\w+)", text))
        gone = named("\n".join(re.findall(r"^.*= nil.*$", self.block, re.M)))   # the weapon of the unit it replaces
        guns = {f"rts_{self.key}_{i + 1}" for i in range(len({json.dumps(m["weapon"], sort_keys=True) for m in self.squad["members"]}))} if self.squad \
            else named(self.block) - set(re.findall(r"salin\(weapons\.(rts_\w+)", self.block)) - gone
        table = {w["weapon"]: w for w in bank["weapons"]}
        unit = next((u for u in bank["units"] if u["unit"] == self.key), None)
        by_key = {s["key"]: s for s in bank["sounds"]}
        used = {table[g][f] for g in guns & table.keys() for f in ("fire", "fire2")} | ({unit[f] for f in ("idle", "move", "work", "death")} if unit else set())
        used |= {by_key[u].get("tail") for u in used if u in by_key}
        used = {u for u in used if u}
        files = [RESOURCES / f"Audio/{c}.wav" for u in used if u in by_key for c in (*by_key[u]["near"], *by_key[u]["far"])]
        return guns, table, unit, {u for u in used if u not in by_key}, files

    def print_of(self, group):
        """Fingerprint of the files behind one word of the list ("ulang kalau model berubah")."""
        if group == "model":
            return digest(*self.glbs, *(g.with_suffix(".glb.lua") for g in self.glbs))
        if group == "tekstur":
            return digest(*(t for i in range(len(self.models)) for t in self.textures(i)))
        if group == "potret":
            return digest(self.portrait) if self.portrait.exists() else ""
        if group == "suara":
            guns, table, unit, _, files = self.sounds
            return digest(sorted(json.dumps(table.get(g), sort_keys=True) for g in guns), json.dumps(unit, sort_keys=True), *sorted(f for f in files if f.exists()))
        return digest(self.block) if group == "data" else digest(*{"rig": self.rigs, "skrip": self.scripts, "klip": self.clips}[group])

    # ----- geometry: per mesh its piece, corners in metres (x, front, up), texture places and triangles -----
    @cached_property
    def meshes(self):
        kinds, sizes = {5126: "<f4", 5125: "<u4", 5123: "<u2", 5121: "u1"}, {"SCALAR": 1, "VEC2": 2, "VEC3": 3}
        everything, self.pieces = [], []
        for path in self.glbs:
            data = path.read_bytes()
            size, = struct.unpack_from("<I", data, 12)
            head, blob = json.loads(data[20:20 + size]), memoryview(data)[28 + size:]
            nodes, parent = head["nodes"], {c: i for i, n in enumerate(head["nodes"]) for c in n.get("children", ())}

            def read(index):
                a = head["accessors"][index]
                view, kind, wide = head["bufferViews"][a["bufferView"]], np.dtype(kinds[a["componentType"]]), sizes[a["type"]]
                return np.array(np.ndarray((a["count"], wide), kind, buffer=blob, offset=view.get("byteOffset", 0) + a.get("byteOffset", 0),
                                           strides=(view.get("byteStride", wide * kind.itemsize), kind.itemsize)))

            def place(i):
                at = np.zeros(3)
                while i is not None:
                    at, i = at + nodes[i].get("translation", (0, 0, 0)), parent.get(i)
                return at
            self.pieces.append({n["name"] for n in nodes})
            everything.append([(n["name"], (read(p["attributes"]["POSITION"]) + place(i)) / 8, read(p["attributes"]["TEXCOORD_0"]), read(p["indices"]).reshape(-1, 3).astype(int))
                               for i, n in enumerate(nodes) if "mesh" in n for p in head["meshes"][n["mesh"]]["primitives"]
                               if not re.fullmatch(r"track_\w+_\d+", n["name"])])   # of the track phases only one shows at a time
        return everything

    def surface(self, i, step=.03):
        """Points spread evenly over the model, one per step x step metres: place, texture place."""
        dice, at, uv = np.random.default_rng(1), [], []
        for _, v, t, f in self.meshes[i]:
            a, b, c = v[f[:, 0]], v[f[:, 1]], v[f[:, 2]]
            n = np.maximum(1, np.ceil(np.linalg.norm(np.cross(b - a, c - a), axis=1) / 2 / step ** 2)).astype(int)
            which = np.repeat(np.arange(len(f)), n)
            r, s = np.sqrt(dice.random(len(which))), dice.random(len(which))
            share = np.stack([1 - r, r * (1 - s), r * s], 1)[..., None]
            at.append((v[f[which]] * share).sum(1)), uv.append((t[f[which]] * share).sum(1))
        return np.concatenate(at), np.concatenate(uv)


# ----- automatic checks: (passed, what was found). None = nothing to check on this asset -----
def nomor(n):
    return f"{n:,.0f}".replace(",", ".")


def cek_segitiga(a):
    counts = [sum(len(f) for *_, f in m) for m in a.meshes]
    return all(600 <= n <= 17000 for n in counts), " dan ".join(map(nomor, counts))


def cek_strip(a):
    """Team colour that shows from the player's camera (55 degrees down, 60 m, 1080 lines), the average of eight headings."""
    seen = []
    for i in range(len(a.models)):
        at, uv = a.surface(i, .06 if a.kind == "bangunan" else .03)
        mask = np.asarray(Image.open(a.textures(i)[0]).getchannel("A"))
        team = mask[(uv[:, 1] % 1 * mask.shape[0]).astype(int) % mask.shape[0], (uv[:, 0] % 1 * mask.shape[1]).astype(int) % mask.shape[1]] / 255
        pixel, tilt, total = 60 / 1080, np.radians(55), 0
        for turn in np.arange(8) * np.pi / 4:
            x, y = at[:, 0] * np.cos(turn) - at[:, 1] * np.sin(turn), at[:, 0] * np.sin(turn) + at[:, 1] * np.cos(turn)
            cell = np.round(x / pixel).astype(int) * 100003 + np.round((y * np.sin(tilt) + at[:, 2] * np.cos(tilt)) / pixel).astype(int)
            order = np.lexsort((y * np.cos(tilt) - at[:, 2] * np.sin(tilt), cell))
            total += team[order][np.r_[True, np.diff(cell[order]) != 0]].sum() / 4
        seen.append(total / 8)
    least = STRIP[a.kind]
    return min(seen) >= least, " dan ".join(f"{s:.0f}" for s in seen) + f" piksel (minimal {least})"


def cek_muat(a):
    door = next((d for d in DOORS if f"units.{d}.buildOptions" in a.block), "pabrik_robot_f2" if a.kind == "robot" else
                "inti_komando_f2" if a.key.startswith("tank_insinyur") else "pabrik_kendaraan_f2")
    at, _ = a.surface(0, .05)
    shaft = next((s for s, (makes, _) in SHAFTS.items() if a.key in makes or f"units.{s}.buildOptions" in a.block), None)
    if shaft:
        turn = np.arange(8) * np.pi / 4
        room = np.array(SHAFTS[shaft][1]) - (at[:, :2] @ np.array([np.sin(turn), np.cos(turn)])).max(axis=0)
        return room.min() > .15, f"{room.min():.2f} m dari dinding poros {shaft} ({['depan', 'serong depan', 'samping', 'serong belakang', 'belakang'][min(room.argmin(), 8 - room.argmin())]})"
    high = np.sort(at[:, 2])[-int(.15 / .05 ** 2)]   # an antenna has less than .15 m2 of surface and may pass
    wide = np.ptp(at[:, 0])
    free = DOORS[door]
    return wide < free[0] - .2 and high < free[1], f"{wide:.2f} x {high:.2f} m, bukaan {door} {free[0]} m" + (f" x {free[1]} m" if free[1] < 99 else "")


def cek_tekstur(a):
    """The files in Unity are what the packages give now, and Unity neither shrinks nor compresses them."""
    import import_faction2
    wrong, sizes = [], []
    with tempfile.TemporaryDirectory() as folder:
        import_faction2.OUTPUT = Path(folder)
        for glb, model in zip(a.glbs, a.models):
            import_faction2.model(glb, glb.parent.parent / "unittextures")
            for name in (model + ".bytes", model + "-t1.png", model + "-t2.png"):
                if not (MODELS / name).exists():
                    wrong.append(name + " belum ada di Unity")
                elif (MODELS / name).read_bytes() != (Path(folder) / name).read_bytes():
                    wrong.append(name + " beda dari kemasannya")
            for name in (model + "-t1.png", model + "-t2.png"):
                if not (MODELS / name).exists():
                    continue
                size = max(Image.open(MODELS / name).size)
                sizes.append(size)
                meta = MODELS / (name + ".meta")
                text = meta.read_text(encoding="utf-8") if meta.exists() else ""
                values = {k: {int(v) for v in re.findall(rf"\b{k}: (\d+)", text)} for k in ("textureCompression", "maxTextureSize", "streamingMipmaps")}
                if values["textureCompression"] != {0}:
                    wrong.append(name + " dikompres")
                if not values["maxTextureSize"] or min(values["maxTextureSize"]) < size:
                    wrong.append(name + " dikecilkan Unity")
                if values["streamingMipmaps"] != {1}:
                    wrong.append(name + " tanpa mipmap streaming")
    return not wrong, "; ".join(wrong[:3]) or "sama persis, " + "/".join(map(str, sizes))


def cek_kotak(a):
    v = np.concatenate([m[1] for m in a.meshes[0]])
    middle = (v.min(0) + v.max(0)) / 2
    off = max(abs(middle[:2]), default=0)
    if re.search(r"\bmins\s*=", a.glbs[0].with_suffix(".glb.lua").read_text(encoding="utf-8")):
        return True, "mins dan maxs ditulis"
    return off <= .35, f"tengah model {off:.2f} m dari titik nolnya" + ("" if off <= .35 else ": tulis mins/maxs sebatas badan di .glb.lua")


def cek_rig(a):
    a.meshes   # reads the pieces too
    have, asked = set().union(*a.pieces), set()
    text = "".join(re.sub(r"--.*", "", r.read_text(encoding="utf-8")) for r in a.rigs)
    asked |= {n for names in re.findall(r'"([a-z][a-z0-9_,]+)"', text) for n in names.split(",")}
    for script in (() if a.squad else a.scripts):
        code = re.sub(r"--.*", "", script.read_text(encoding="utf-8"))
        # scripts shared by several units ask first whether a piece is there: GetUnitPieceMap(unitID).NAME and piece("NAME"), or
        # if GetUnitPieceMap(unitID).NAME then a, b = piece("NAME"), piece("OTHER") end
        for line in code.splitlines():
            if set(re.findall(r"GetUnitPieceMap\(\w+\)\.(\w+)", line)) <= have:
                asked |= set(re.findall(r'\bpiece\(?\s*"(\w+)"(?!\s*\.\.)', line))
        # piece("lengan_" .. side): some piece starts like that
        asked |= {n for n in re.findall(r'\bpiece\(?\s*"(\w+)"\s*\.\.', code) if not any(h.startswith(n) for h in have)}
    lost = sorted(asked - have)
    if lost:
        return False, "tidak ada di model: " + ", ".join(lost[:5])
    slides = a.rigs and a.kind != "bangunan" and not re.search(r"recoil\s*=\s*false|langkah\s*=|lengan_bangun\s*=", text)
    piece = (re.search(r'recoil\s*=\s*\{[^}]*piece\s*=\s*"([\w,]+)"', text) or [0, "laras"])[1]
    if slides and not set(piece.split(",")) <= have:
        return False, f"tidak ada bagian \"{piece}\": tulis recoil = false di rig"
    return True, f"{len(asked)} bagian cocok"


def cek_klip(a):
    if a.squad:
        wrong = []
        for clip in a.clips:
            data = json.loads(clip.read_text(encoding="utf-8"))
            if not data.get("parents"):
                wrong.append(clip.stem + " tanpa parents")
        if len(a.clips) < len(a.models):
            wrong.append("klip regu belum ada")
        return not wrong, "; ".join(wrong) or f"{len(a.clips)} berkas dengan parents"
    if not a.clips:
        return None, "tidak memakai klip"
    data = json.loads(a.clips[0].read_text(encoding="utf-8"))
    return data["samples"] >= 120, f"{data['samples']} sampel per langkah (minimal 120)"


def cek_terdaftar(a):
    text = (SCRIPTS / "Faction2Match.cs").read_text(encoding="utf-8-sig")
    names = dict(re.findall(r'const string (\w+) = "(\w+)";', text))
    sets = {}
    for name, body in re.findall(r"HashSet<string> (\w+) = new\(\)\s*\{(.*?)\};", text, re.S):
        body = re.sub(r"//.*", "", body)
        sets[name] = set(re.findall(r'"(\w+)"', body)) | {names[n] for n in re.findall(r"\b([A-Z]\w+)\b", body) if n in names}
    wrong = [f"{f.name} belum di PbrModels" for f in a.folders if f.name not in sets["PbrModels"]]
    if a.kind != "bangunan" and a.key not in sets["MobileUnits"]:
        wrong.append("belum di MobileUnits")
    if a.kind == "robot" and a.clips and a.key not in sets["GaitClips"]:
        wrong.append("belum di GaitClips")
    return not wrong, "; ".join(wrong) or "lengkap"


def cek_nama(a):
    found = [a.squad["name"]] if a.squad else re.findall(r'\bdef\.name(?:, *def\.\w+)* *= *"([^"]+)"', a.block)
    if not found:
        return None, "memakai nama lama"
    if a.kind == "bangunan":   # the title of its production panel, 170 px up to the two buttons
        from PIL import ImageFont
        font = ImageFont.truetype(str(RESOURCES / "RtsUi/Fonts/BarlowCondensed-Bold.ttf"), 100)
        wide = font.getlength(found[0]) / font.getlength("Barracks T2") * 100   # those are 100 px in Logs/RtsUiCheck/barracks-t2-menu.png
        return wide <= 168, f"{found[0]} ({wide:.0f} dari 168 piksel)"
    return len(found[0]) <= 17, f"{found[0]} ({len(found[0])} huruf)"


def cek_senapan(a):
    guns = {m["weapon"]["name"] for m in a.squad["members"] if m["weapon"]["base"] in ("rts_robot_infanteri", "rts_robot_anti_swarm")}
    lost = guns - set(a.small_arms)
    return not lost, ", ".join(sorted(lost)) + " belum di SMALL_ARMS" if lost else ", ".join(sorted(guns)) or "tanpa senapan"


def cek_suara(a):
    guns, table, unit, lost, files = a.sounds
    wrong = [f"{g} belum punya suara" for g in sorted(guns - table.keys())] + [f"suara {s} tidak ada" for s in sorted(lost)]
    if unit is None:
        wrong.append("unitnya belum di tabel suara")
    # Assets/Editor/AudioImport.cs decides how a clip is imported, by its name; a clip imported before a rule was added keeps the old way.
    rule = (ROOT / "Assets/Editor/AudioImport.cs").read_text(encoding="utf-8-sig")
    bed, loop = (re.search(rf"bool {n} = (.*?);", rule, re.S)[1] for n in ("bed", "loop"))
    fits = lambda name, part: name.startswith(tuple(re.findall(r'StartsWith\("(\w+)"\)', part))) or name in re.findall(r'(?:is|or) "(\w+)"', part)
    for f in files:
        meta = f.with_name(f.name + ".meta")
        if not f.exists() or not meta.exists():
            wrong.append(f.name + (" tidak ada" if not f.exists() else " belum diimpor Unity"))
            continue
        want = ("2", "1") if fits(f.stem, bed) else ("0", "0") if fits(f.stem, loop) else ("1", "2")
        text = meta.read_text(encoding="utf-8")
        have = tuple(re.search(rf"defaultSettings:.*?\b{k}: (\d+)", text, re.S)[1] for k in ("loadType", "compressionFormat"))
        if have != want:
            wrong.append(f"{f.name} diimpor dengan setelan lama")
    return not wrong, "; ".join(wrong[:3]) or f"{len(guns)} senjata, {len(files)} klip"


def cek_potret(a):
    if not a.portrait.exists():
        return False, a.portrait.name + " belum ada"
    newest = max(t.stat().st_mtime for i in range(len(a.models)) for t in a.textures(i))
    late = newest - a.portrait.stat().st_mtime
    return late < 60, a.portrait.name if late < 60 else "lebih tua dari teksturnya, render ulang"


def cek_lambang(a):
    import build_badges
    sheet = RESOURCES / "Faction2/Badges.json"
    known = json.loads(sheet.read_text(encoding="utf-8")) if sheet.exists() else dict(units=[], prints=[])
    again = "jalankan python -X utf8 Tools/build_badges.py"
    if a.key not in known["units"]:
        return False, "belum ada, " + again
    same = known["prints"][known["units"].index(a.key)] == build_badges.fingerprint(a.key)
    return same, "Badges.png" if same else "modelnya sudah berubah, " + again


def cek_kredit(a):
    text = (SCRIPTS / "RtsInterface.cs").read_text(encoding="utf-8-sig")
    style = (RESOURCES / "RtsUi/Interface.uss").read_text(encoding="utf-8-sig")
    free = int(re.search(r"\.credits-card \{ width: (\d+)px", style)[1]) - 2 * int(re.search(r"\.main-card \{[^}]*padding: \d+px (\d+)px", style)[1])
    font = ImageFont.truetype(str(RESOURCES / "RtsUi/Fonts/Barlow-Medium.ttf"), int(re.search(r"\.credit-names \{ font-size: (\d+)px", style)[1]))
    lines = [line for body in re.findall(r'Credit\(card, "[^"]+", "((?:[^"\\]|\\.)*)"\)', text) for line in body.replace('\\"', '"').split("\\n")]
    broken = [line for line in lines if font.getlength(line) > free - 4]
    if broken:
        return False, "patah: " + broken[0][:60]
    longest = max(font.getlength(line) for line in lines)
    return True, f"baris terpanjang {longest:.0f} dari {free} px"


def cek_catatan(a):
    return a.key in (ROOT / "docs/kekurangan-aset.md").read_text(encoding="utf-8"), "docs/kekurangan-aset.md"


def cek_bersih(a):
    wrong = [str(p.relative_to(ROOT)) for p in (ROOT / "Logs/RtsUiCheck/editor-check-request.json", *TOOLS.glob("_*.py"), *TOOLS.glob("prepare_lama*.py")) if p.exists()]
    added = [line for line in git("diff", "HEAD", "-U0").splitlines() if line.startswith("+")]
    fresh = [ROOT / f for f in git("ls-files", "--others", "--exclude-standard").splitlines()]
    added += [line for f in fresh if f.stat().st_size < 3e6 for line in f.read_text(encoding="utf-8", errors="replace").splitlines()]
    private = [p for p in (getpass.getuser(), git("config", "user.email").strip()) if len(p) > 3]
    if any(p.lower() in line.lower() for p in private for line in added):
        wrong.append("nama atau email ada di baris baru")
    for row in git("diff", "HEAD", "--numstat").splitlines():
        more, less, name = row.split("\t")
        if more == "-":
            wrong.append(name + " berkas biner")
        elif int(more) > 60 and (ROOT / name).exists() and int(more) >= .9 * (ROOT / name).read_bytes().count(b"\n") and int(less) > .5 * int(more):
            wrong.append(name + " berubah semua barisnya (akhir baris?)")
    wrong += [f.relative_to(ROOT).as_posix() + " berkas biner" for f in fresh if b"\0" in f.read_bytes()[:4096]]
    return not wrong, "; ".join(wrong[:3]) or f"{len(git('status', '--short').splitlines())} berkas berubah"


def cek_dasar(a):
    return (WORK / f"data-{commit()}.txt").exists() or None, "sudah ada" if (WORK / f"data-{commit()}.txt").exists() else "jalankan: python -X utf8 Tools/ceklis/sim.py dasar"


# ----- state -----
def state_path(key):
    return STATE / f"{key}.md"


def load(key):
    path = state_path(key)
    found = re.search(r"<!-- status (.*) -->", path.read_text(encoding="utf-8")) if path.exists() else None
    return json.loads(found[1]) if found else {}


def tick(key, item, evidence, skipped=False, asset=None):
    """Also called by sim.py and unity.py when a check has passed."""
    asset = asset or Asset(key)
    row = next((r for r in items() if r[1] == item), None)
    assert row, f"tidak ada cek bernama {item}"
    state = load(key)
    state[item] = {"bukti": evidence, "tanggal": f"{datetime.date.today()}", **({"lewati": True} if skipped else {"jejak": {g: asset.print_of(g) for g in row[5]}})}
    write(asset, state)


def fallen(asset, row, done):
    return [g for g in row[5] if done.get("jejak", {}).get(g) != asset.print_of(g)] if done and not done.get("lewati") else []


def write(asset, state, found=None):
    """The list of one asset as Markdown, with the state in a comment at its end. Returns what is left to do."""
    found = found if found is not None else state.get("_otomatis", {})
    lines, left, section = [f"# Ceklis {asset.key}", "", "Ditulis oleh `Tools/ceklis/ceklis.py`. Penjelasannya di [ceklis-aset.md](../ceklis-aset.md).", ""], [], ""
    for row in items():
        if not asset.takes(row[4]):
            continue
        if row[0] != section:
            section = row[0]
            lines += ["", f"## {section}", ""] if lines[-1] else [f"## {section}", ""]
        name, done = row[1], state.get(row[1])
        if row[3] == "otomatis" and name in found and not (done and done.get("lewati")):
            good, text = found[name]
            good = good is not False
        elif done:
            old = fallen(asset, row, done)
            good, text = not old, ("tidak berlaku: " if done.get("lewati") else "") + f"{done['bukti']} ({done['tanggal']})"
            if old:
                text = f"ulang, {' dan '.join(old)} berubah sejak {done['tanggal']}"
        else:
            good, text = False, "belum"
        if not good:
            left.append((section[0], name, text))
        lines.append(f"- [{'x' if good else ' '}] **{name}** {row[2]} → {text}")
    state = dict(state, _otomatis=found)
    STATE.mkdir(parents=True, exist_ok=True)
    state_path(asset.key).write_text("\n".join(lines) + f"\n\n<!-- status {json.dumps(state, ensure_ascii=False, sort_keys=True)} -->\n", encoding="utf-8", newline="\n")
    return left


def automatic(asset):
    found = {}
    for _, name, _, way, kinds, _ in items():
        if way == "otomatis" and name != "cadangan" and asset.takes(kinds):
            good, text = globals()["cek_" + name](asset)
            found[name] = (None if good is None else bool(good), text)   # numpy has its own True and False
    return found


def keep_old(asset):
    """Copies what git does not keep. Only on the first run for a key: later the folder would hold the new files."""
    target = WORK / "cadangan" / f"{asset.key}-{commit()}"
    if not target.exists():
        for f in (*asset.folders, *(p for m in asset.models for p in MODELS.glob(m + "*")), asset.portrait, *asset.clips):
            if f.exists():
                to = target / f.relative_to(ROOT)
                to.parent.mkdir(parents=True, exist_ok=True)
                shutil.copytree(f, to) if f.is_dir() else shutil.copy2(f, to)
    return target.relative_to(ROOT).as_posix()


# Findings on old assets that were looked at and left as they are, so `semua` only shows what is new. potret: only the team
# mask changed after the picture was made, the picture is still right. kotak: written down in docs/kekurangan-aset.md.
SEEN = {"medium_tank_f2": ["potret"], "pengintai_f2": ["potret"], "tank_insinyur_f2": ["potret"],
        "medium_tank_destroyer_f2": ["potret", "kotak"], "medium_artileri_f2": ["kotak"]}


def line_of(key):
    asset = Asset(key)
    found, seen = automatic(asset), SEEN.get(key, [])
    bad = [f"{n}: {t}" for n, (good, t) in found.items() if good is False and n not in seen]
    return (f"{key:26} {asset.kind:10} {sum(g is True for g, _ in found.values())} lolos" + (f", temuan lama: {', '.join(seen)}" if seen else "")
            + "".join("\n    " + b for b in bad))


def main():
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    if sys.argv[1] == "semua":
        with ProcessPoolExecutor(6) as pool:
            print(*pool.map(line_of, NEW_F2), sep="\n")
        return
    key = sys.argv[1]
    asset = Asset(key)
    if len(sys.argv) > 2:
        assert sys.argv[2] in ("ok", "lewati") and len(sys.argv) == 5, __doc__
        tick(key, sys.argv[3], sys.argv[4], sys.argv[2] == "lewati", asset)
        print(f"[x] {sys.argv[3]}: {sys.argv[4]}")
        return
    state = load(key)
    if "cadangan" not in state:
        state["cadangan"] = {"bukti": keep_old(asset), "tanggal": f"{datetime.date.today()}", "jejak": {}}
    left = write(asset, state, automatic(asset))
    total = sum(1 for r in items() if asset.takes(r[4]))
    print(f"{key} ({asset.kind}): {total - len(left)} dari {total} beres, daftar di {state_path(key).relative_to(ROOT).as_posix()}")
    for section, name, text in left:
        print(f"[ ] {section} {name}: {text}")


if __name__ == "__main__":
    main()
