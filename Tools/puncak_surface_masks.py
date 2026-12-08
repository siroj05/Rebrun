"""Paint the 25 cm land-cover maps and the tree positions of Puncak Hijau from puncak_layout.

Writes to blender-assets/peta/puncak-hijau/dataran:
  Bentang-4K.png   R sand, G gravel, B dry short grass, A road body
  Bentang2-4K.png  R bare rock, G wheel ruts, B forest floor, A lush damp grass
  pohon.json       tree positions, in rotation pairs (west tree, its east twin)
Run after make_puncak.py: python Tools/puncak_surface_masks.py
"""

import json
from pathlib import Path

import numpy as np
from PIL import Image

import puncak_layout as layout

PROJECT = Path(__file__).resolve().parents[1]
MAP = PROJECT / "Assets/Resources/PathTest/puncak"
DEST = PROJECT.parent / "blender-assets/peta/puncak-hijau/dataran"
SIZE = 4096
ROWS = 128


def ruts(cover):
    """Two wheel tracks 1.7 m either side of the centre line, plus a grassy crown on light tracks."""
    d = cover["road_d"]
    tracks = np.exp(-((d - 1.7) / 0.5) ** 2) + 0.6 * np.exp(-((d - 3.4) / 0.45) ** 2)
    return np.clip(tracks * cover["road"], 0, 1)


def main():
    DEST.mkdir(parents=True, exist_ok=True)
    data = json.loads((MAP / "Map.json").read_text(encoding="utf-8"))
    seed = data["seed"]
    heights = np.asarray(data["heights"], np.float32).reshape(513, 513)
    buildings = [dict(b, height=0.0) for b in layout.building_instances()]

    axis = (np.arange(SIZE, dtype=np.float32) + 0.5) * 1024 / SIZE - 512
    first = np.empty((SIZE, SIZE, 4), np.uint8)
    second = np.empty((SIZE, SIZE, 4), np.uint8)
    for row in range(0, SIZE, ROWS):
        # Image row 0 is the north edge (+z); Blender UV v = 1 there.
        x, z = np.meshgrid(axis, -axis[row:row + ROWS])
        c = layout.land_cover(x, z, heights, seed, buildings)
        first[row:row + ROWS] = np.rint(255 * np.stack([c["sand"], c["gravel"], c["dry"], c["road"]], -1))
        second[row:row + ROWS] = np.rint(255 * np.stack([c["rock"], ruts(c), c["forest"], c["wet"]], -1))
    Image.fromarray(first, "RGBA").save(DEST / "Bentang-4K.png")
    Image.fromarray(second, "RGBA").save(DEST / "Bentang2-4K.png")
    for i, label in enumerate(("sand", "gravel", "dry", "road")):
        print(label, f"{100 * np.mean(first[:, :, i] > 127):.2f}%")
    for i, label in enumerate(("rock", "ruts", "forest", "wet")):
        print(label, f"{100 * np.mean(second[:, :, i] > 127):.2f}%")

    trees = layout.tree_points(heights, seed, buildings, data["iron"])
    half = len(trees) // 2
    pairs = [[float(v) for v in trees[i]] for i in range(half)]
    pairs = [p for i in range(half) for p in (pairs[i], [-pairs[i][0], -pairs[i][1]])]
    (DEST / "pohon.json").write_text(json.dumps({"seed": seed, "pairs": pairs}), encoding="utf-8")
    print("trees", len(pairs))


if __name__ == "__main__":
    main()
