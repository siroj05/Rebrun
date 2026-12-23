"""Convert v3's Z-up Recoil GLBs to Unity mesh bundles, preserving pivots and UVs."""
import json
from pathlib import Path
import re
import shutil
import struct

import numpy as np
from PIL import Image

import kamuflase_abu_f1
import track_td_f1
from test_recoil_paths import PROJECT, V3

GAME = V3 / "game/RTSPC.sdd"
OUTPUT = PROJECT / "Assets/Resources/Faction2/Models"
SHARED = ("ekstraktor-besi", "pompa-minyak", "radar")
COMPONENTS = {5126: "<f4", 5125: "<u4", 5123: "<u2", 5121: "u1"}
DIMENSIONS = {"SCALAR": 1, "VEC2": 2, "VEC3": 3}


def model(source, texture_dir=GAME / "unittextures"):
    glb = source.read_bytes()
    size, = struct.unpack_from("<I", glb, 12)
    data = json.loads(glb[20:20+size])
    blob = memoryview(glb)[28+size:]

    def read(index):
        acc = data["accessors"][index]
        view = data["bufferViews"][acc["bufferView"]]
        dtype = np.dtype(COMPONENTS[acc["componentType"]])
        offset = view.get("byteOffset", 0) + acc.get("byteOffset", 0)
        dim = DIMENSIONS[acc["type"]]
        return np.ndarray((acc["count"], dim), dtype, buffer=blob, offset=offset,
                          strides=(view.get("byteStride", dim * dtype.itemsize), dtype.itemsize))

    meta = source.with_suffix(".glb.lua").read_text(encoding="utf-8")
    textures = re.findall(r'tex[12]\s*=\s*"([^"]+)"', meta)
    assert len(textures) == 2, source.name
    nodes = data["nodes"]
    parents = {child: parent for parent, node in enumerate(nodes) for child in node.get("children", ())}
    destination = OUTPUT / source.stem
    with destination.with_suffix(".bytes").open("wb") as out:
        out.write(struct.pack("<I", len(nodes)))
        for i, node in enumerate(nodes):
            name = node["name"].encode("utf-8")
            x, y, z = node.get("translation", (0, 0, 0))
            assert not {"rotation", "matrix", "scale"} & node.keys(), source.name
            out.write(struct.pack("<Ii3f", len(name), parents.get(i, -1), x/8, z/8, y/8))
            out.write(name)
            if "mesh" not in node:
                out.write(struct.pack("<II", 0, 0))
                continue
            records, indices, offset = [], [], 0
            for primitive in data["meshes"][node["mesh"]]["primitives"]:
                attrs = primitive["attributes"]
                p = read(attrs["POSITION"])[:, (0, 2, 1)] / 8
                n = read(attrs["NORMAL"])[:, (0, 2, 1)]
                uv = read(attrs["TEXCOORD_0"]).copy()
                uv[:, 1] = 1 - uv[:, 1]
                records.append(np.column_stack((p, n, uv)).astype("<f4"))
                faces = read(primitive["indices"]).reshape(-1, 3)[:, (0, 2, 1)]
                indices.append(faces.astype("<u4").ravel() + offset)
                offset += len(p)
            vertices, faces = np.concatenate(records), np.concatenate(indices)
            out.write(struct.pack("<II", len(vertices), len(faces)))
            vertices.tofile(out)
            faces.tofile(out)
    for i, texture in enumerate(textures, start=1):
        shutil.copyfile(texture_dir / texture, OUTPUT / f"{source.stem}-t{i}.png")
    # The experimental medium, heavy, Tech 2 tanks and the Scout F1 bake grey paint before its rust and panel lines.
    # Recolouring that finished atlas would misidentify oxide as brown camouflage.
    stem = source.stem.removesuffix("-bangkai")
    baked_grey = stem in ("medium-tank", "heavy-tank", "tank-mbt-t2-f1", "pengintai", "tank-ringan", "robot-mg-t2-f1", "robot-sniper-t2-f1") and texture_dir != GAME / "unittextures"
    if stem in kamuflase_abu_f1.STEMS and not baked_grey:
        t1, t2 = (np.asarray(Image.open(texture_dir / t).convert("RGBA")) for t in textures)
        Image.fromarray(kamuflase_abu_f1.recolor(t1, t2)[0]).save(OUTPUT / f"{source.stem}-t1.png")
    # F1 tanks except the Scout take the Heavy Tank Destroyer T2's track colour (user 2026-12-21). Wrecks keep theirs.
    if stem in track_td_f1.STEMS and not source.stem.endswith("-bangkai"):
        track_td_f1.apply(OUTPUT / f"{source.stem}-t1.png", OUTPUT / f"{source.stem}-t2.png",
                          track_td_f1.track_triangles(source))


def building_cycles():
    source = PROJECT.parent / "rts-pc/konten/fraksi-1/bangunan"
    basis = np.diag([1, 1, -1, 1])  # glTF -> imported Unity building space.
    for key in ("pompa_minyak", "ekstraktor_besi"):
        glb = (source / key / f"fx1_{key}.glb").read_bytes()
        size, = struct.unpack_from("<I", glb, 12)
        parts = []
        for node in json.loads(glb[20:20+size])["nodes"]:
            extras = node.get("extras", {})
            if "animasi_pose" not in extras:
                continue
            poses = json.loads(extras["animasi_pose"])["poses"]
            parts.append(dict(name=node["name"].removeprefix(f"fx1_{key}_"), duration=extras["siklus_detik"],
                frames=[dict(t=pose["t"], matrix=(basis @ np.array(pose["matrix"]).reshape((4, 4), order="F") @ basis)
                             .flatten(order="F").tolist()) for pose in poses]))
        assert parts, key
        path = OUTPUT / f"{key.replace('_', '-')}-cycle.json"
        path.write_text(json.dumps({"parts": parts}, separators=(",", ":")), encoding="utf-8")


if __name__ == "__main__":
    OUTPUT.mkdir(parents=True, exist_ok=True)
    folder = GAME / "objects3d"
    # Both factions: every unit and building GLB except effects, rocks and the test vehicle.
    sources = sorted(source for source in folder.glob("*.glb")
                     if not source.name.startswith(("fx-", "batu-", "kendaraan-uji")))
    for source in sources:
        if source.exists():
            model(source)
    # Units that exist only in experimental (prepare_recoil_live.py adds them to the Recoil copy).
    extra = sorted((PROJECT / "Tools/recoil_units").glob("*/objects3d/*.glb"))
    for source in extra:
        model(source, source.parent.parent / "unittextures")
    building_cycles()
    print(f"Imported {sum(source.exists() for source in sources) + len(extra)} models to {OUTPUT}")
