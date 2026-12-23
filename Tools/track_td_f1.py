"""Track colour of the Heavy Tank Destroyer F1 T2 on every F1 tank except the Scout (user 2026-12-21: "texture dan
warna track tank destroyer t2 bisa di terapin ke semua tank ga? kecuali tank scout").

Each tank has its own UV layout, so the TD's track texels cannot be copied one to one. Instead the texels under the
track pieces (track_*, sabuk_*) of the finished tex1 are rank-matched to the TD's track texels: a texel at
brightness rank q gets the TD colour at rank q (mean of that rank bin). The tank keeps its own link pattern and AO,
and takes the TD's rusty brown palette and contrast. Tex2 reflection under the tracks takes the TD's track value.
Called by import_faction2.py on the Unity copies only; the Recoil textures and the Blender packages are untouched.

    python Tools/track_td_f1.py <unit.glb> <tex1.png> <out.png>     (preview)
"""
import json
from pathlib import Path
import re
import struct
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

PROJECT = Path(__file__).resolve().parent.parent
TD = PROJECT / "Tools/recoil_units/tank_destroyer_t2_f1"
STEMS = ("tank-ringan", "medium-tank", "medium-tank-destroyer", "heavy-tank", "riot-tank", "tank-mbt-t2-f1")
TRACK = re.compile(r"(track_|sabuk_)")
BINS = 64
LUMA = np.array((.213, .715, .072), np.float32)
COMPONENTS = {5126: "<f4", 5125: "<u4", 5123: "<u2", 5121: "u1"}
DIMENSIONS = {"SCALAR": 1, "VEC2": 2, "VEC3": 3}


def track_triangles(glb_path):
    """UV triangles (n, 3, 2) of the track pieces, glTF UVs (origin top left, as the texture file)."""
    glb = Path(glb_path).read_bytes()
    size, = struct.unpack_from("<I", glb, 12)
    data = json.loads(glb[20:20+size])
    blob = memoryview(glb)[28+size:]

    def read(index):
        acc = data["accessors"][index]
        view = data["bufferViews"][acc["bufferView"]]
        dtype = np.dtype(COMPONENTS[acc["componentType"]])
        dim = DIMENSIONS[acc["type"]]
        return np.ndarray((acc["count"], dim), dtype, buffer=blob, offset=view.get("byteOffset", 0) + acc.get("byteOffset", 0),
                          strides=(view.get("byteStride", dim * dtype.itemsize), dtype.itemsize)).copy()

    out = []
    for node in data["nodes"]:
        if "mesh" in node and TRACK.match(node["name"]):
            for primitive in data["meshes"][node["mesh"]]["primitives"]:
                uv = read(primitive["attributes"]["TEXCOORD_0"])
                out.append(uv[read(primitive["indices"]).reshape(-1, 3)])
    return np.concatenate(out) if out else np.zeros((0, 3, 2), np.float32)


def mask(triangles, size):
    image = Image.new("L", (size, size), 0)
    draw = ImageDraw.Draw(image)
    for t in triangles * size:
        draw.polygon([tuple(p) for p in t], fill=255)
    # 2 px grow: the bakes are padded past the island edge
    return np.asarray(image.filter(ImageFilter.MaxFilter(5))) > 0


def _reference():
    tex1 = np.asarray(Image.open(TD / "unittextures/tank-destroyer-t2-f1-tex1.png").convert("RGBA")).astype(np.float32)
    tex2 = np.asarray(Image.open(TD / "unittextures/tank-destroyer-t2-f1-tex2.png").convert("RGBA"))
    on = mask(track_triangles(TD / "objects3d/tank-destroyer-t2-f1.glb"), tex1.shape[0]) & (tex1[..., 3] < 128)
    rgb = tex1[on][:, :3]
    order = np.argsort(rgb @ LUMA, kind="stable")
    colours = np.array([chunk.mean(0) for chunk in np.array_split(rgb[order], BINS)], np.float32)
    return colours, float(np.median(tex2[on][:, 1]))


_cache = None


def apply(tex1_path, tex2_path, triangles):
    """Recolour the track texels of tex1 (and tex2 reflection) in place. Returns the number of texels changed."""
    global _cache
    if _cache is None:
        _cache = _reference()
    colours, reflect = _cache
    tex1 = np.array(Image.open(tex1_path).convert("RGBA"))
    tex2 = np.array(Image.open(tex2_path).convert("RGBA"))
    size2 = (tex2.shape[1], tex2.shape[0])
    if tex2.shape[:2] != tex1.shape[:2]:   # tex2 at another size: work at tex1's, save at its own
        tex2 = np.array(Image.fromarray(tex2).resize(tex1.shape[1::-1], Image.NEAREST))
    on = mask(triangles, tex1.shape[0]) & (tex1[..., 3] < 128) & (tex2[..., 0] < 128)
    if not on.any():
        return 0
    luma = tex1[on][:, :3].astype(np.float32) @ LUMA
    rank = np.empty(len(luma), np.float32)
    rank[np.argsort(luma, kind="stable")] = np.arange(len(luma)) / max(1, len(luma) - 1)
    position = rank * (BINS - 1)
    low = np.floor(position).astype(int)
    high = np.minimum(low + 1, BINS - 1)
    blend = (position - low)[:, None]
    new = colours[low] * (1 - blend) + colours[high] * blend
    tex1[..., :3][on] = np.clip(np.rint(new), 0, 255).astype(np.uint8)
    tex2[..., 1][on] = int(round(reflect))
    Image.fromarray(tex1).save(tex1_path)
    Image.fromarray(tex2).resize(size2, Image.NEAREST).save(tex2_path)
    return int(on.sum())


if __name__ == "__main__":
    glb, source, target = sys.argv[1:4]
    import shutil
    shutil.copyfile(source, target)
    two = Path(target).with_suffix(".tex2.png")
    shutil.copyfile(source.replace("tex1", "tex2"), two)
    print("changed", apply(target, two, track_triangles(glb)))
