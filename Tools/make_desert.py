"""Generate terrain inputs shared by the Blender source, Unity, and Recoil."""
import argparse
from io import BytesIO
import json
from pathlib import Path
from zipfile import ZipFile

import numpy as np
from PIL import Image

from test_recoil_paths import ASSETS, PROJECT, start_positions

KEY = "wadi"
WIDTH, DEPTH = 768, 640
GRID = 2
BLENDER = PROJECT.parent / "blender-assets/peta/wadi-merah"


def terrain(x, z):
    # Preserve 180-degree symmetry while retaining curved crests and drainages.
    xx, zz = x / 384, z / 320
    channel = zz - .17 * np.sin(xx * 3.2) - .055 * np.sin(xx * 8)
    wadi = np.abs(channel)
    bank = 1 - np.exp(-((wadi / .49) ** 3))
    hump = np.exp(-((xx - .45) / .43) ** 2 - ((zz - .71) / .24) ** 2)
    hump += np.exp(-((xx + .45) / .43) ** 2 - ((zz + .71) / .24) ** 2)
    ridges = np.cos(zz * 24 + xx * 8 + 1.25 * np.sin(xx * 5 - zz * 4) + .44 * np.sin(xx * 13 + zz * 11)) * .5 + .5
    ridges = ridges ** 2
    outcrops = np.exp(-((xx - .72) / .15) ** 2 - ((zz + .69) / .21) ** 2)
    outcrops += np.exp(-((xx + .72) / .15) ** 2 - ((zz - .69) / .21) ** 2)
    h = .8 + .45 * np.cos(xx * 5 - zz * 7)
    broad = .7 + .3 * np.cos(xx * 11 + zz * 4)
    h += bank * (hump * (11 + 8 * ridges) + 6 * ridges * broad + 12 * outcrops)
    wash = np.exp(-((channel + .04 * np.sin(xx * 18 + zz * 6)) / .045) ** 2)
    h -= .37 * wash
    return h, bank, ridges, outcrops, wash


def read_fab_surface(archive_path):
    with ZipFile(archive_path) as archive:
        images = {}
        for channel in ("BaseColor", "Normal", "Roughness"):
            entry = next((name for name in archive.namelist()
                          if Path(name).stem.lower().endswith("_" + channel.lower())
                          and Path(name).suffix.lower() in (".jpg", ".jpeg", ".png", ".tga")), None)
            if entry is None:
                raise ValueError(f"The Fab ZIP needs a {channel} image.")
            with Image.open(BytesIO(archive.read(entry))) as image:
                images[channel] = image.convert("RGB")
        return images


def value_noise(x, z, scale, seed):
    rng = np.random.default_rng(seed)
    field = rng.random((512, 512), dtype=np.float32)
    px, pz = x / scale, z / scale
    ix, iz = np.floor(px).astype(int), np.floor(pz).astype(int)
    fx, fz = px - ix, pz - iz
    fx, fz = fx * fx * (3 - 2 * fx), fz * fz * (3 - 2 * fz)
    ix, iz = ix % 512, iz % 512
    a = field[iz, ix] * (1 - fx) + field[iz, (ix + 1) % 512] * fx
    b = field[(iz + 1) % 512, ix] * (1 - fx) + field[(iz + 1) % 512, (ix + 1) % 512] * fx
    return (a * (1 - fz) + b * fz).astype(np.float32)


def texture(fab_sand, fab_mud):
    x = np.linspace(-384, 384, 4096, dtype=np.float32)[None, :]
    z = np.linspace(320, -320, 3414, dtype=np.float32)[:, None]
    h, bank, ridges, outcrops, wash = terrain(x, z)
    broad = value_noise(x, z, 38, 329)
    erosion = value_noise(x, z, 8, 112) * .7 + value_noise(x, z, 2.1, 951) * .3
    mud = np.clip((.48 - bank + .48 * (broad - .5) + .42 * (erosion - .5)
                   + .55 * wash + .65 * outcrops) * 2.5, 0, 1)
    tint = np.clip(.16 + .58 * broad + .20 * erosion - .17 * outcrops, 0, 1)
    deposits = .55 * value_noise(x * .51 + z * .22, z + x * .21, 5.8, 380)
    deposits += .30 * value_noise(x, z, 3.4, 707) + .15 * value_noise(x, z, 1.35, 834)
    # Blend masks are used at runtime. The atlas includes mild relief for map previews.
    mask = np.zeros(h.shape + (3,), np.uint8)
    mask[..., 0] = np.rint(mud * 255)
    mask[..., 1] = np.rint(tint * 255)
    mask[..., 2] = np.rint(deposits * 255)
    dz, dx = np.gradient(h, 640 / (z.shape[0] - 1), 768 / (x.shape[1] - 1))
    relief = np.clip(-dx * 34 - dz * 28, -20, 21)

    def sample_atlas(image, scale, angle):
        tile = np.asarray(image.resize((48, 48), Image.Resampling.LANCZOS), np.float32)
        xx = (x * np.cos(angle) - z * np.sin(angle)) * (48 / scale)
        zz = (x * np.sin(angle) + z * np.cos(angle)) * (48 / scale)
        return tile[np.floor(zz).astype(np.int32) % 48, np.floor(xx).astype(np.int32) % 48]

    if fab_sand and fab_mud:
        sand = sample_atlas(fab_sand, 5.1, .24) * np.array([1.58, 1.49, 1.25], np.float32)
        earth = sample_atlas(fab_mud, 6.2, -.31) * np.array([1.04, 1.04, 1.03], np.float32)
    else:
        sand, earth = np.array([195, 151, 104]), np.array([141, 115, 94])
    atlas = sand + (earth - sand) * mud[..., None]
    atlas += (relief + (tint - .5) * 25 + (deposits - .5) * 36 + (ridges - .5) * 4)[..., None]
    return Image.fromarray(np.clip(atlas, 0, 255).astype(np.uint8)), Image.fromarray(mask)


def write_surface(folder, name, maps):
    color = maps["BaseColor"].convert("RGBA")
    color.putalpha(maps["Roughness"].convert("L"))
    color.save(folder / f"{name}Surface.png")
    maps["Normal"].save(folder / f"{name}Normal.png")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--fab-zip", type=Path)
    parser.add_argument("--mud-zip", type=Path)
    args = parser.parse_args()
    BLENDER.mkdir(parents=True, exist_ok=True)
    output = ASSETS / KEY
    output.mkdir(exist_ok=True)
    x = np.arange(-384, 385, GRID)
    z = np.arange(-320, 321, GRID)[:, None]
    height, *_ = terrain(x, z)
    spawns = [[px + 384, pz + 1280] for px, pz in start_positions()]
    config = {
        "width": WIDTH, "depth": DEPTH, "grid": GRID, "hasGate": False,
        "scannedSurface": args.fab_zip is not None and args.mud_zip is not None,
        "starts": [[-278, -24], [278, 24]], "heights": height.ravel().tolist(),
        "spawns": spawns, "blockers": [], "trees": [],
    }
    (output / "Map.json").write_text(json.dumps(config, separators=(",", ":")), encoding="utf-8")
    sand = read_fab_surface(args.fab_zip) if args.fab_zip else {}
    mud = read_fab_surface(args.mud_zip) if args.mud_zip else {}
    albedo, material_mask = texture(sand.get("BaseColor"), mud.get("BaseColor"))
    if config["scannedSurface"]:
        write_surface(output, "Sand", sand)
        write_surface(output, "Mud", mud)
        material_mask.resize((2048, 1707), Image.Resampling.LANCZOS).save(output / "SurfaceMask.png")
    albedo.save(output / "Ground.jpg", quality=94, subsampling=0)
    albedo.resize((1200, 1000), Image.Resampling.LANCZOS).save(
        PROJECT / f"Assets/Resources/RtsUi/Maps/{KEY}.jpg", quality=92)
    source = "Fab / Quixel Megascans: Rippled Sand + Canyon Dry Mud" if config["scannedSurface"] else "Procedural sand"
    (BLENDER / "texture-source.txt").write_text(source + "\n", encoding="utf-8")
    print(f"{source}: {albedo.width} x {albedo.height}, {WIDTH} x {DEPTH} metres")


if __name__ == "__main__":
    main()
