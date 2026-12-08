"""Copy Puncak Hijau into the map-editor format as a new map "puncakedit" (the original stays untouched).

Splat1/Splat2 come from the 25 cm land-cover masks (Bentang-4K, Bentang2-4K) in the same layer order as
PuncakTerrain.shader; flora instances come from Flora.bytes (export_puncak_flora.py), matched to the kit
prototypes by name. Run after kit_peta.py export:  python Tools/convert_puncak_editor.py
"""

import json
import re
import shutil
import struct
import uuid
from pathlib import Path

import numpy as np
from PIL import Image

PROJECT = Path(__file__).resolve().parents[1]
ASSETS = PROJECT / "Assets/Resources"
SOURCE = ASSETS / "PathTest/puncak"
KEY, TITLE = "puncakedit", "Green Peak"
DEST = ASSETS / "PathTest" / KEY
MASKS = PROJECT.parent / "blender-assets/peta/puncak-hijau/dataran"
KIT = json.loads((ASSETS / "MapKit/Layers.json").read_text(encoding="utf-8"))


def meta(path, template, size=None):
    target = Path(str(path) + ".meta")
    if target.exists():
        return
    text = (ASSETS / template).read_text(encoding="utf-8")
    text = re.sub(r"^guid: \w+", "guid: " + uuid.uuid4().hex, text, flags=re.M)
    if size:
        text = re.sub(r"maxTextureSize: \d+", f"maxTextureSize: {size}", text)
    target.write_text(text, encoding="utf-8")


def splats():
    first = np.asarray(Image.open(MASKS / "Bentang-4K.png").convert("RGBA"))
    second = np.asarray(Image.open(MASKS / "Bentang2-4K.png").convert("RGBA"))
    size = first.shape[0]
    out1 = np.empty((size, size, 4), np.uint8)
    out2 = np.empty((size, size, 4), np.uint8)
    for row in range(0, size, 512):
        a = first[row:row + 512].astype(np.float32) / 255
        b = second[row:row + 512].astype(np.float32) / 255
        sand, gravel, dry, road = a[..., 0], a[..., 1], a[..., 2], a[..., 3]
        rock, forest, wet = b[..., 0], b[..., 2], b[..., 3]
        w = np.zeros(a.shape[:2] + (8,), np.float32)
        w[..., 0] = 1
        # Same order as the lerps in PuncakTerrain.shader: each cover paints over the ones before it.
        for layer, f in ((1, wet), (2, dry), (7, forest), (5, gravel), (4, sand), (3, road), (6, rock)):
            w *= (1 - f)[..., None]
            w[..., layer] += f
        q = np.rint(w * 255).astype(np.int32)
        fix = 255 - q.sum(-1)
        top = q.argmax(-1)
        np.put_along_axis(q, top[..., None], np.take_along_axis(q, top[..., None], -1) + fix[..., None], -1)
        q = q.clip(0, 255).astype(np.uint8)
        out1[row:row + 512] = q[..., :4]
        out2[row:row + 512] = q[..., 4:]
    return out1, out2


def kit_name(prototype):
    group, _, part = prototype.partition(" | ")
    if group.startswith("Spruce Norwegia ") and part.startswith("Batang"):
        return "Spruce " + group.split()[-1]
    if group.startswith("Fab Black Alder ") and part.startswith("Batang"):
        return "Alder " + group.split()[-1]
    if group == "Batu" and part.startswith("Pecahan singkapan "):
        return "Batu " + part.split()[-1]
    return None


def read_flora_matrices():
    data = (SOURCE / "Flora.bytes").read_bytes()
    assert data[:4] == b"FLR1"
    offset = 4
    count, = struct.unpack_from("<I", data, offset)
    offset += 4

    def text():
        nonlocal offset
        n, = struct.unpack_from("<I", data, offset)
        value = data[offset + 4:offset + 4 + n].decode("utf-8")
        offset += 4 + n
        return value

    result = {}
    for _ in range(count):
        name = text()
        parts, = struct.unpack_from("<I", data, offset)
        offset += 4
        for _ in range(parts):
            text()
            _, _, _, _, _, _, vertices, indices = struct.unpack_from("<4fIf2I", data, offset)
            offset += 32 + vertices * 32 + indices * 4
        instances, = struct.unpack_from("<I", data, offset)
        offset += 4
        matrices = np.frombuffer(data, "<f4", instances * 12, offset).reshape(-1, 3, 4)
        offset += instances * 48
        result[name] = matrices
    return result


def quaternion(r):
    """Unity (x, y, z, w) from a 3x3 rotation matrix."""
    t = np.trace(r)
    if t > 0:
        s = np.sqrt(t + 1.0) * 2
        return ((r[2, 1] - r[1, 2]) / s, (r[0, 2] - r[2, 0]) / s, (r[1, 0] - r[0, 1]) / s, 0.25 * s)
    i = int(np.argmax(np.diag(r)))
    if i == 0:
        s = np.sqrt(1.0 + r[0, 0] - r[1, 1] - r[2, 2]) * 2
        return (0.25 * s, (r[0, 1] + r[1, 0]) / s, (r[0, 2] + r[2, 0]) / s, (r[2, 1] - r[1, 2]) / s)
    if i == 1:
        s = np.sqrt(1.0 + r[1, 1] - r[0, 0] - r[2, 2]) * 2
        return ((r[0, 1] + r[1, 0]) / s, 0.25 * s, (r[1, 2] + r[2, 1]) / s, (r[0, 2] - r[2, 0]) / s)
    s = np.sqrt(1.0 + r[2, 2] - r[0, 0] - r[1, 1]) * 2
    return ((r[0, 2] + r[2, 0]) / s, (r[1, 2] + r[2, 1]) / s, 0.25 * s, (r[1, 0] - r[0, 1]) / s)


def height_at(heights, width, depth, x, z):
    cols, rows = heights.shape[1], heights.shape[0]
    column = min(max((x + width / 2) / 2, 0), cols - 1)
    row = min(max((z + depth / 2) / 2, 0), rows - 1)
    c, r = min(int(column), cols - 2), min(int(row), rows - 2)
    u, v = column - c, row - r
    h = heights
    if u >= v:
        return (1 - u) * h[r, c] + (u - v) * h[r, c + 1] + v * h[r + 1, c + 1]
    return (1 - v) * h[r, c] + (v - u) * h[r + 1, c] + u * h[r + 1, c + 1]


def main():
    config = json.loads((SOURCE / "Map.json").read_text(encoding="utf-8"))
    width, depth = config["width"], config["depth"]
    heights = np.asarray(config["heights"], np.float32).reshape(depth // 2 + 1, width // 2 + 1)
    DEST.mkdir(parents=True, exist_ok=True)
    folder_meta = Path(str(DEST) + ".meta")
    if not folder_meta.exists():
        folder_meta.write_text(f"fileFormatVersion: 2\nguid: {uuid.uuid4().hex}\nfolderAsset: yes\nDefaultImporter:\n"
                               "  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n",
                               encoding="utf-8")

    s1, s2 = splats()
    per_meter = s1.shape[1] // width
    assert s1.shape[1] == width * per_meter and s1.shape[0] == depth * per_meter
    for name, image in (("Splat1.png", s1), ("Splat2.png", s2)):
        Image.fromarray(image, "RGBA").save(DEST / name)
        meta(DEST / name, "PathTest/wadi/SurfaceMask.png.meta", max(image.shape[:2]))
    weights = np.concatenate([s1, s2], -1).reshape(-1, 8).astype(np.float64)
    print("layer cover %:", " ".join(f"{l['name']} {100 * weights[:, i].sum() / weights.sum():.1f}"
                                     for i, l in enumerate(KIT["layers"])))

    kit = [f["name"] for f in KIT["flora"]]
    block = {f["name"]: f["block"] for f in KIT["flora"]}
    kind = {f["name"]: f["kind"] for f in KIT["flora"]}
    records, trees, counts = [], [], {}
    for prototype, matrices in read_flora_matrices().items():
        name = kit_name(prototype)
        if name is None:
            continue
        index = kit.index(name)
        for m in matrices:
            axes = m[:, :3]
            scale = np.linalg.norm(axes, axis=0)
            q = quaternion(axes / scale)
            x, y, z = (float(v) for v in m[:, 3])
            lift = y - height_at(heights, width, depth, x, z)
            s = float(scale[0])
            records.append(struct.pack("<I10f", index, x, z, lift, *q, *(float(v) for v in scale)))
            counts[name] = counts.get(name, 0) + 1
            if block[name] > 0:
                if kind[name] == "rock":   # footprint radius at scale 1, grows with the rock
                    radius = block[name] * max(float(scale[0]), float(scale[2]))
                else:
                    radius = block[name] if s >= 0.6 else block[name] * 0.73
                trees.append([round(x, 2), round(z, 2), round(radius, 3)])
    with (DEST / "Instances.bytes").open("wb") as stream:
        stream.write(b"FLI1" + struct.pack("<I", len(kit)))
        for name in kit:
            data = name.encode("utf-8")
            stream.write(struct.pack("<I", len(data)) + data)
        stream.write(struct.pack("<I", len(records)))
        stream.write(b"".join(records))
    meta(DEST / "Instances.bytes", "PathTest/puncak/Flora.bytes.meta")
    print("flora", len(records), counts)

    out = dict(config)
    out.update(title=TITLE, editor=True, splatPerMeter=per_meter, trees=sorted(trees), blockers=[])
    order = ["width", "depth", "grid", "seed", "hasGate", "scannedSurface", "editor", "splatPerMeter", "title",
             "starts", "awal", "iron", "blockers", "trees", "heights"]
    out = {k: out[k] for k in order if k in out}
    (DEST / "Map.json").write_text(json.dumps(out, separators=(",", ":")), encoding="utf-8")
    meta(DEST / "Map.json", "PathTest/puncak/Map.json.meta")
    shutil.copy2(SOURCE / "Ground.jpg", DEST / "Ground.jpg")
    meta(DEST / "Ground.jpg", "PathTest/puncak/Ground.jpg.meta")
    print("recoil trees", len(trees), "(original", len(config["trees"]), ")")

    previews = sorted((ASSETS / "RtsUi/Maps").glob("puncak.*"))
    preview = next(p for p in previews if p.suffix != ".meta")
    Image.open(preview).convert("RGB").save(ASSETS / "RtsUi/Maps" / (KEY + ".jpg"), quality=90)
    meta(ASSETS / "RtsUi/Maps" / (KEY + ".jpg"), "RtsUi/Maps/pasir.jpg.meta")

    catalog_path = ASSETS / "RtsUi/Maps.json"
    catalog = json.loads(catalog_path.read_text(encoding="utf-8-sig"))
    entry = dict(next(m for m in catalog["maps"] if m["key"] == "puncak"))
    entry.update(key=KEY, title=TITLE, editor=True)
    catalog["maps"] = [m for m in catalog["maps"] if m["key"] != KEY] + [entry]
    catalog_path.write_text(json.dumps(catalog, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print("catalog", KEY)


if __name__ == "__main__":
    main()
