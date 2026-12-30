"""What stands on a map and stops shots or hides units: houses, wrecks, woods.

python -X utf8 Tools/map_solids.py cinderreach [picture]     (picture: draws Logs/penghalang-KEY.png)

The forked engine gets it at the start of a match (Spring.ExperimentalSolids, recoil-fork/patch/ExperimentalSolids.cpp)
from mapdata/solids.bin in the map archive, written by prepare_recoil_live.py. Three maps of heights above the ground:
  solids  half a metre per square, from the real models: a shot ends where the wall is, and flies on over a ruin
  sight   2 m, the same houses and the dense woods: units behind them are not seen
  radar   4 m, houses only
"""
import hashlib
import json
import math
import struct
import sys
from pathlib import Path

import numpy as np

PROJECT = Path(__file__).resolve().parents[1]
ASSETS = PROJECT / "Assets/Resources/PathTest"
KIT = PROJECT / "Assets/Resources/Battlefield/Kit.bytes"
FLORA = PROJECT / "Assets/Resources/MapKit/FloraKit.bytes"
CACHE = PROJECT / "Logs/Pathfinding/solids"

# Models that stop a shot; fences, low walls and trunks do not.
SOLID = {"cottage", "house", "brick", "town", "inn", "hall", "church", "barn", "shed", "factory", "depot", "chimney",
         "watertower", "tank", "truck", "wagon", "monument", "hay", "pipes"}
TREES = {"birch", "oak", "poplar", "willow", "fir", "dead", "burnt"}      # an orchard is too open to hide in

ELMOS = 8                   # per metre, and heights are stored in elmos
CELL = .5                   # m, squares of the solid map
FINE = .25                  # m, squares in which a model is measured
LOWEST = 1.7                # m: who stands behind something lower can be shot at
SIGHT_LOWEST = 2.2
SIGHT_EXTRA = 1.5           # m: the engine's eye is that much higher than a man's; a wall must hide him all the same
NEAR, NEIGHBOURS = 9., 4    # a tree with that many others so near stands in a wood
CROWN = 6.5                 # m, height at which a wood ends for the eye


# --------------------------------------------------------------------------------------------------------------- models
def read_kit(names):
    """Triangles (n, 3, 3) of the nearest level of these models: x, y up, z as in Unity."""
    data = KIT.read_bytes()
    assert data[:4] == b"KIT1", "Kit.bytes"
    at, models = 8, {}
    for _ in range(struct.unpack_from("<i", data, 4)[0]):
        length, = struct.unpack_from("<i", data, at)
        name = data[at + 4:at + 4 + length].decode()
        lods, = struct.unpack_from("<i", data, at + 4 + length + 28)
        at += 4 + length + 32
        models[name] = struct.unpack_from("<3i", data, at)     # start, count, first vertex
        at += 24 * lods
    vertices, indices = struct.unpack_from("<2i", data, at)
    at += 16
    corners = np.frombuffer(data, np.dtype([("p", "<f4", 3), ("rest", "V24")]), vertices, at)["p"]
    order = np.frombuffer(data, "<u4", indices, at + vertices * 36)
    return {n: corners[order[s:s + c].astype(np.int64) + b].reshape(-1, 3, 3) for n, (s, c, b) in models.items() if n in names and c}


def dots(triangles, gap=.16):
    """Points that cover the triangles without holes."""
    a, b, c = triangles[:, 0], triangles[:, 1], triangles[:, 2]
    longest = np.sqrt(np.max([((b - a) ** 2).sum(1), ((c - a) ** 2).sum(1), ((c - b) ** 2).sum(1)], 0))
    steps = np.maximum(1, np.ceil(longest / gap)).astype(int)
    out = []
    for n in np.unique(steps):
        i, j = np.meshgrid(np.arange(n + 1), np.arange(n + 1), indexing="ij")
        keep = i + j <= n
        u, v = (i[keep] / n)[:, None, None], (j[keep] / n)[:, None, None]
        pick = steps == n
        out.append((a[pick] + (b - a)[pick] * u + (c - a)[pick] * v).reshape(-1, 3))
    return np.concatenate(out)


def grow(mask, steps):
    for _ in range(steps):
        wide = mask.copy()
        wide[1:] |= mask[:-1]
        wide[:-1] |= mask[1:]
        wide[:, 1:] |= mask[:, :-1]
        wide[:, :-1] |= mask[:, 1:]
        mask = wide
    return mask


def outline(triangles):
    """Heights of a model seen from above, 0 where nobody could take cover: the walls, and what lies under the roof.
    Eaves do not count, and neither does the open floor of a ruin."""
    points = dots(triangles)
    half = int(math.ceil(np.abs(points[:, [0, 2]]).max() / FINE)) + 4
    top = np.zeros((2 * half, 2 * half), np.float32)
    wall = np.zeros_like(top, bool)
    column, row = (np.floor(points[:, k] / FINE).astype(int) + half for k in (0, 2))
    np.maximum.at(top, (row, column), points[:, 1])
    low = (points[:, 1] > .4) & (points[:, 1] < 2)
    wall[row[low], column[low]] = True
    roofed = ~grow(top < SIGHT_LOWEST, 2)
    return np.where((wall | roofed) & (top >= LOWEST), top, 0), half


# ----------------------------------------------------------------------------------------------------------------- maps
class Ground:
    def __init__(self, config):
        self.width, self.depth = config["width"], config["depth"]
        self.heights = np.array(config["heights"], np.float32).reshape(self.depth // 2 + 1, self.width // 2 + 1)

    def at(self, x, z):
        u = np.clip((np.asarray(x) + self.width / 2) / 2, 0, self.width / 2 - 1e-3)
        v = np.clip((np.asarray(z) + self.depth / 2) / 2, 0, self.depth / 2 - 1e-3)
        i, j = u.astype(int), v.astype(int)
        fu, fv, h = u - i, v - j, self.heights
        return (h[j, i] * (1 - fu) + h[j, i + 1] * fu) * (1 - fv) + (h[j + 1, i] * (1 - fu) + h[j + 1, i + 1] * fu) * fv


def read_scenery(path):
    """(name, x, z, lift, yaw, scale) of every item in Scenery.bytes (Tools/cinder_reach.py)."""
    data, at, names = path.read_bytes(), 8, []
    assert data[:4] == b"SCN1", "Scenery.bytes"
    for _ in range(struct.unpack_from("<i", data, 4)[0]):
        length, = struct.unpack_from("<i", data, at)
        names.append(data[at + 4:at + 4 + length].decode())
        at += 4 + length
    count, = struct.unpack_from("<i", data, at)
    return [(names[m], x, z, lift, yaw, scale) for m, _, x, z, lift, yaw, _, _, scale in struct.iter_unpack("<HH7f", data[at + 4:at + 4 + count * 32])]


def stamp(solid, ground, model, x, z, lift, yaw, scale):
    """Writes one house into the map of solids: height of its top above the ground of each square, in elmos."""
    top, half = model
    reach = half * FINE * scale * 1.42
    rows, columns = solid.shape
    c0, c1 = (int((x + s * reach + ground.width / 2) / CELL) for s in (-1, 1))
    r0, r1 = (int((z + s * reach + ground.depth / 2) / CELL) for s in (-1, 1))
    c0, c1, r0, r1 = max(0, c0), min(columns, c1 + 1), max(0, r0), min(rows, r1 + 1)
    if c0 >= c1 or r0 >= r1:
        return
    wx, wz = np.meshgrid((np.arange(c0, c1) + .5) * CELL - ground.width / 2, (np.arange(r0, r1) + .5) * CELL - ground.depth / 2)
    cos, sin = math.cos(yaw), math.sin(yaw)
    covered, highest = np.zeros(wx.shape, int), np.zeros(wx.shape, np.float32)
    for ox in (-CELL / 4, CELL / 4):
        for oz in (-CELL / 4, CELL / 4):
            dx, dz = wx + ox - x, wz + oz - z
            i = np.floor((dx * cos - dz * sin) / scale / FINE).astype(int) + half      # Unity turns clockwise
            j = np.floor((dx * sin + dz * cos) / scale / FINE).astype(int) + half
            inside = (i >= 0) & (j >= 0) & (i < 2 * half) & (j < 2 * half)
            height = np.where(inside, top[np.clip(j, 0, 2 * half - 1), np.clip(i, 0, 2 * half - 1)], 0) * scale
            covered += height > 0
            highest = np.maximum(highest, height)
    above = float(ground.at(x, z)) + lift + highest - ground.at(wx, wz)
    elmos = np.where((covered >= 2) & (above >= LOWEST), np.clip(np.rint(above * ELMOS), 1, 255), 0).astype(np.uint8)
    np.maximum(solid[r0:r1, c0:c1], elmos, out=solid[r0:r1, c0:c1])


def coarse(solid, factor, share, lowest, extra):
    """Bigger squares: blocked when enough of their small ones are, as high as most of those."""
    rows, columns = (n // factor for n in solid.shape)
    out = np.zeros((rows, columns), np.uint8)
    blocks = solid[:rows * factor, :columns * factor].reshape(rows, factor, columns, factor)
    tall = (blocks >= lowest * ELMOS)
    count = tall.sum((1, 3))
    for j, i in np.argwhere(count >= share * factor * factor):
        heights = blocks[j, :, i][tall[j, :, i]]
        out[j, i] = min(255, int(np.median(heights)) + round(extra * ELMOS))
    return out


def woods(trees, ground, sight):
    """Trees of a wood, one square each: one sees some way into it, but not through."""
    if not len(trees):
        return 0
    trees = np.asarray(trees, np.float32)
    column, row = np.floor(trees[:, 0] / NEAR).astype(int), np.floor(trees[:, 1] / NEAR).astype(int)
    cells = {}
    for k, key in enumerate(zip(column.tolist(), row.tolist())):
        cells.setdefault(key, []).append(k)
    dense = 0
    for k, (x, z) in enumerate(trees):
        near = [n for dc in (-1, 0, 1) for dr in (-1, 0, 1) for n in cells.get((column[k] + dc, row[k] + dr), ())]
        if (((trees[near] - trees[k]) ** 2).sum(1) < NEAR ** 2).sum() - 1 < NEIGHBOURS:
            continue
        i, j = int((x + ground.width / 2) // 2), int((z + ground.depth / 2) // 2)
        if 0 <= j < sight.shape[0] and 0 <= i < sight.shape[1]:
            sight[j, i] = max(sight[j, i], round(CROWN * ELMOS))
            dense += 1
    return dense


def layer(squares, elmos):
    """The sparse form the engine reads: runs of {first square, count, heights}."""
    flat = squares.ravel()
    blocked = np.flatnonzero(flat)
    runs = np.split(blocked, np.flatnonzero(np.diff(blocked) > 1) + 1) if len(blocked) else []
    body = bytearray()
    for run in runs:
        for at in range(0, len(run), 65535):
            part = run[at:at + 65535]
            body += struct.pack("<IH", int(part[0]), len(part)) + flat[part].tobytes()
    return struct.pack("<4HI", elmos, squares.shape[1], squares.shape[0], 0, len(body)) + bytes(body)


def layers(folder, config):
    """The three maps, as wide as the compiled map (test_recoil_paths.compiled_size), and how much stands on them."""
    ground = Ground(config)
    full = [-(-config[k] // 128) * 128 for k in ("depth", "width")]
    solid = np.zeros([int(n / CELL) for n in full], np.uint8)
    scenery = folder / "Scenery.bytes"
    items = read_scenery(scenery) if scenery.is_file() else []
    kind = lambda name: name.rsplit("_", 1)[0]
    # Small hay heaps are lower than a man; the haystack is hay_a.
    standing = [i for i in items if kind(i[0]) in SOLID and i[0] != "hay_b"]
    models = {n: outline(t) for n, t in read_kit({i[0] for i in standing}).items()} if standing else {}
    for name, x, z, lift, yaw, scale in standing:
        stamp(solid, ground, models[name], x, z, lift, yaw, scale)
    # No shot slips through the crack between two houses of a row.
    for one, other in ((solid[1:-1, :-2], solid[1:-1, 2:]), (solid[:-2, 1:-1], solid[2:, 1:-1])):
        between = np.minimum(one, other)
        middle = solid[1:-1, 1:-1]
        middle[:] = np.where(middle == 0, between, middle)
    sight = coarse(solid, 4, .25, SIGHT_LOWEST, SIGHT_EXTRA)
    radar = coarse(solid, 8, .4, SIGHT_LOWEST, 0)
    if items:
        trees = [(x, z) for name, x, z, *_ in items if kind(name) in TREES]
    else:
        # Maps of the editor: [x, z, radius]; the trees are those of one size, the rest are rocks.
        trees = [t[:2] for t in config.get("trees", []) if len(t) > 2 and abs(t[2] - 2.2) < 1e-3]
    dense = woods(trees, ground, sight)
    return solid, sight, radar, dict(houses=len(standing), trees=len(trees), dense=dense)


def build(folder, config):
    """mapdata/solids.bin of a map; kept in Logs/Pathfinding/solids until something it is made of changes."""
    sign = hashlib.sha1(Path(__file__).read_bytes() + json.dumps([config.get(k) for k in ("width", "depth", "heights", "trees")]).encode())
    for source in (folder / "Scenery.bytes", KIT):
        if source.is_file():
            sign.update(source.read_bytes())
    CACHE.mkdir(parents=True, exist_ok=True)
    kept = CACHE / f"{folder.name}-{sign.hexdigest()[:16]}.bin"
    if kept.is_file():
        return kept.read_bytes()
    solid, sight, radar, _ = layers(folder, config)
    data = b"SLD1" + layer(solid, int(CELL * ELMOS)) + layer(sight, 2 * ELMOS) + layer(radar, 4 * ELMOS)
    for old in CACHE.glob(f"{folder.name}-*.bin"):
        old.unlink()
    kept.write_bytes(data)
    return data


def main(key, picture=False):
    folder = ASSETS / key
    config = json.loads((folder / "Map.json").read_text(encoding="utf-8"))
    solid, sight, radar, facts = layers(folder, config)
    print(key, facts, "cells", int((solid > 0).sum()), "sight", int((sight > 0).sum()), "radar", int((radar > 0).sum()),
          f"{len(build(folder, config)) / 1e3:.0f} kB")
    if picture:
        from PIL import Image
        half = lambda a, n: np.repeat(np.repeat(a, n, 0), n, 1)[:solid.shape[0], :solid.shape[1]]
        image = np.stack([np.maximum(solid, 24), half(sight, 4) // 2 + 24, half(radar, 8) // 2 + 24], -1)
        Image.fromarray(image[::-1]).save(PROJECT / f"Logs/penghalang-{key}.png")


if __name__ == "__main__":
    main(sys.argv[1], "picture" in sys.argv[2:])
