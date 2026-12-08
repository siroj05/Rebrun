"""Generate Hamparan Pasir: an open, nearly flat sand test map with no blockers.

Reuses the scanned Rippled Sand / Canyon Dry Mud surfaces from Wadi Merah (run make_desert.py
with the Fab ZIPs first). Writes Map.json, Terrain.bytes, Ground.jpg, SurfaceMask.png, the
terrain shader and the menu preview, so Unity and Recoil read the same heights. No Blender step.
"""
import array
import json
import shutil
import struct
import uuid

import numpy as np
from PIL import Image

from make_desert import value_noise
from test_recoil_paths import ASSETS, PROJECT, start_positions

KEY, TITLE = "pasir", "Hamparan Pasir"
WIDTH, DEPTH, GRID = 768, 640, 2
MESH_STEP = 8
SOURCE = ASSETS / "wadi"
SURFACES = ("SandSurface", "SandNormal", "MudSurface", "MudNormal")


def swell(x, z):
    """Low dunes only: about 2.4 m from trough to crest, slopes under 4 degrees."""
    xx, zz = x / 384, z / 320
    h = .55 * np.cos(xx * 3.1 + zz * 1.3) + .35 * np.cos(xx * 1.7 - zz * 2.6)
    dunes = np.cos(xx * 11 + zz * 7 + .6 * np.sin(xx * 4 - zz * 3))
    h += .32 * dunes + .12 * np.cos(xx * 23 - zz * 17)
    return h, dunes


def terrain(x, z):
    # Average with the 180-degree rotation so both starts see the same ground.
    a, da = swell(x, z)
    b, db = swell(-x, -z)
    return (a + b) / 2 + 1.2, (da + db) / 2


def surface_mask(x, z, h, dunes):
    broad = value_noise(x, z, 46, 611)
    packed = value_noise(x, z, 17, 223) * .7 + value_noise(x, z, 4.3, 874) * .3
    # Hard-packed sand only shows in a few troughs; the rest stays loose rippled sand.
    mud = np.clip((.30 - (h - 1.2) * .25 + .55 * (packed - .5) + .35 * (broad - .5)) * 1.6, 0, .42)
    tint = np.clip(.22 + .55 * broad + .18 * packed + .06 * dunes, 0, 1)
    deposits = .55 * value_noise(x * .51 + z * .22, z + x * .21, 6.4, 380)
    deposits += .30 * value_noise(x, z, 3.1, 707) + .15 * value_noise(x, z, 1.4, 834)
    return mud, tint, deposits


def atlas(mud, tint, deposits, h, dunes, x, z):
    sand_tile = Image.open(SOURCE / "SandSurface.png").convert("RGB")
    mud_tile = Image.open(SOURCE / "MudSurface.png").convert("RGB")

    def sample(image, scale, angle):
        tile = np.asarray(image.resize((48, 48), Image.Resampling.LANCZOS), np.float32)
        xx = (x * np.cos(angle) - z * np.sin(angle)) * (48 / scale)
        zz = (x * np.sin(angle) + z * np.cos(angle)) * (48 / scale)
        return tile[np.floor(zz).astype(np.int32) % 48, np.floor(xx).astype(np.int32) % 48]

    sand = sample(sand_tile, 5.1, .24) * np.array([1.78, 1.58, 1.20], np.float32)
    earth = sample(mud_tile, 6.2, -.31) * np.array([1.20, 1.02, .88], np.float32)
    color = sand + (earth - sand) * mud[..., None]
    # Dune slopes are gentle (gradients near 0.02), so the baked sun shading needs a large gain.
    dz, dx = np.gradient(h, DEPTH / (z.shape[0] - 1), WIDTH / (x.shape[1] - 1))
    relief = np.clip(-dx * 650 - dz * 520, -24, 24)
    streaks = value_noise(x * .25 + z * .97, z * .25 - x * .97, 2.2, 515) - .5
    shade = relief + (tint - .5) * 22 + (deposits - .5) * 22 + dunes * 7 + streaks * 10
    color += shade[..., None] * np.array([1.0, .9, .7], np.float32)
    return Image.fromarray(np.clip(color, 0, 255).astype(np.uint8))


def write_terrain(path, heights, step):
    rows, columns = heights.shape
    xs = np.arange(columns) * step - WIDTH / 2
    zs = np.arange(rows) * step - DEPTH / 2
    gz, gx = np.gradient(heights, step, step)
    normal = np.stack([-gx, np.ones_like(heights), -gz], -1)
    normal /= np.linalg.norm(normal, axis=-1, keepdims=True)
    X, Z = np.meshgrid(xs, zs)
    records = np.stack([X, heights, Z, normal[..., 0], normal[..., 1], normal[..., 2],
                        X / WIDTH + .5, Z / DEPTH + .5], -1).astype("<f4")
    a = (np.arange(rows - 1)[:, None] * columns + np.arange(columns - 1)).ravel()
    b = a + columns
    # Same winding as the Blender export (faces a,a+1,b+1 and a,b+1,b written as a,c,b).
    indices = np.stack([a, b + 1, a + 1, a, b, b + 1], -1).astype("<u4")
    label = "Medan Hamparan Pasir".encode("utf-8")
    with path.open("wb") as stream:
        stream.write(struct.pack("<II", 1, len(label)) + label)
        stream.write(struct.pack("<5f2I", 1, 1, 1, 0, .14, rows * columns, indices.size))
        stream.write(records.tobytes())
        stream.write(indices.tobytes())


def copy_asset(name, suffix, output):
    shutil.copy2(SOURCE / (name + suffix), output / (name + suffix))
    meta = output / (name + suffix + ".meta")
    if not meta.exists():
        text = (SOURCE / (name + suffix + ".meta")).read_text(encoding="utf-8")
        old = next(line for line in text.splitlines() if line.startswith("guid: "))
        meta.write_text(text.replace(old, "guid: " + uuid.uuid4().hex), encoding="utf-8")


def main():
    for name in SURFACES:
        if not (SOURCE / (name + ".png")).is_file():
            raise SystemExit(f"Missing {SOURCE / name}.png: run make_desert.py with the Fab ZIPs first.")
    output = ASSETS / KEY
    output.mkdir(exist_ok=True)

    x = np.arange(-WIDTH // 2, WIDTH // 2 + 1, GRID, dtype=np.float32)
    z = np.arange(-DEPTH // 2, DEPTH // 2 + 1, GRID, dtype=np.float32)[:, None]
    heights, _ = terrain(x, z)
    slope = np.degrees(np.arctan(np.hypot(*np.gradient(heights, GRID, GRID)))).max()
    config = {
        "width": WIDTH, "depth": DEPTH, "grid": GRID, "hasGate": False, "scannedSurface": True,
        "title": TITLE, "starts": [[-278, -24], [278, 24]], "heights": heights.ravel().round(4).tolist(),
        "spawns": [[px + 384, pz + 1280] for px, pz in start_positions()], "blockers": [], "trees": [],
    }
    (output / "Map.json").write_text(json.dumps(config, separators=(",", ":")), encoding="utf-8")
    # Experimental asset budget: 600-17,000 triangles. The 8 m mesh stays within 1 cm of the 2 m
    # heights in Map.json (which Recoil and Unity height lookups keep using): 15,360 triangles.
    write_terrain(output / "Terrain.bytes", heights[::MESH_STEP // GRID, ::MESH_STEP // GRID], MESH_STEP)

    for name in SURFACES:
        copy_asset(name, ".png", output)
    shader = (SOURCE / "WadiTerrain.shader").read_text(encoding="utf-8")
    # Unity loads <map>/WadiTerrain by file name; the shader name itself must stay unique.
    shader = shader.replace('Shader "RTS/Wadi Terrain"', 'Shader "RTS/Pasir Terrain"', 1)
    # Break up the 2.6 m ripple repeat with a second, rotated and larger sand sample.
    old_sand = "half4 sand = SAMPLE_TEXTURE2D(_SandSurface, sampler_SandSurface, sandUV);"
    new_sand = ("float2 sandUV2 = float2(world.x * .819 - world.y * .574, world.x * .574 + world.y * .819) / 3.7 + .43;\n"
                "                half breakup = smoothstep(.30, .70, mask.y * .6 + mask.z * .4);\n"
                "                half4 sand = lerp(SAMPLE_TEXTURE2D(_SandSurface, sampler_SandSurface, sandUV),\n"
                "                    SAMPLE_TEXTURE2D(_SandSurface, sampler_SandSurface, sandUV2), breakup);")
    old_normal = "half3 sandNormal = UnpackNormalScale(SAMPLE_TEXTURE2D(_SandNormal, sampler_SandNormal, sandUV), .72);"
    new_normal = ("half3 sandNormal = normalize(lerp(\n"
                  "                    UnpackNormalScale(SAMPLE_TEXTURE2D(_SandNormal, sampler_SandNormal, sandUV), .72),\n"
                  "                    UnpackNormalScale(SAMPLE_TEXTURE2D(_SandNormal, sampler_SandNormal, sandUV2), .72), breakup));")
    assert old_sand in shader and old_normal in shader and "Pasir Terrain" in shader
    (output / "WadiTerrain.shader").write_text(shader.replace(old_sand, new_sand).replace(old_normal, new_normal),
                                               encoding="utf-8")
    if not (output / "WadiTerrain.shader.meta").exists():
        meta = (SOURCE / "WadiTerrain.shader.meta").read_text(encoding="utf-8")
        old = next(line for line in meta.splitlines() if line.startswith("guid: "))
        (output / "WadiTerrain.shader.meta").write_text(meta.replace(old, "guid: " + uuid.uuid4().hex), encoding="utf-8")

    ax = np.linspace(-WIDTH / 2, WIDTH / 2, 4096, dtype=np.float32)[None, :]
    az = np.linspace(DEPTH / 2, -DEPTH / 2, 3414, dtype=np.float32)[:, None]
    ah, adunes = terrain(ax, az)
    mud, tint, deposits = surface_mask(ax, az, ah, adunes)
    mask = np.stack([mud, tint, deposits], -1)
    Image.fromarray(np.rint(mask * 255).astype(np.uint8)).resize((2048, 1707), Image.Resampling.LANCZOS) \
        .save(output / "SurfaceMask.png")
    if not (output / "SurfaceMask.png.meta").exists():
        meta = (SOURCE / "SurfaceMask.png.meta").read_text(encoding="utf-8")
        old = next(line for line in meta.splitlines() if line.startswith("guid: "))
        (output / "SurfaceMask.png.meta").write_text(meta.replace(old, "guid: " + uuid.uuid4().hex), encoding="utf-8")
    ground = atlas(mud, tint, deposits, ah, adunes, ax, az)
    ground.save(output / "Ground.jpg", quality=94, subsampling=0)
    ground.resize((1200, 1000), Image.Resampling.LANCZOS).save(
        PROJECT / f"Assets/Resources/RtsUi/Maps/{KEY}.jpg", quality=92)

    catalog_path = PROJECT / "Assets/Resources/RtsUi/Maps.json"
    catalog = json.loads(catalog_path.read_text(encoding="utf-8-sig"))
    entry = {"key": KEY, "title": TITLE, "aspect": WIDTH / DEPTH, "widthMeters": WIDTH, "heightMeters": DEPTH,
             "starts": [{"x": round((sx + WIDTH / 2) / WIDTH, 6), "y": round(.5 - sz / DEPTH, 6)}
                        for sx, sz in config["starts"]], "iron": []}
    catalog["maps"] = [m for m in catalog["maps"] if m["key"] != KEY] + [entry]
    catalog_path.write_text(json.dumps(catalog, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"{TITLE}: {WIDTH} x {DEPTH} m, height {heights.min():.2f}-{heights.max():.2f} m, "
          f"max slope {slope:.1f} deg, mesh {2 * (WIDTH // MESH_STEP) * (DEPTH // MESH_STEP)} triangles")


if __name__ == "__main__":
    main()
