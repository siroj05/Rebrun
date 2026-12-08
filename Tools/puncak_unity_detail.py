"""Bring the Blender ground material of Puncak Hijau into Unity.

Copies the same photo sets (Poly Haven CC0 plus the local Wadi mud) and the 25 cm land-cover masks
into Assets/Resources/PathTest/puncak/Detail, with import settings, and installs PuncakTerrain.shader.
Run after puncak_surface_masks.py: python Tools/puncak_unity_detail.py
"""

import re
import uuid
from pathlib import Path

from PIL import Image

PROJECT = Path(__file__).resolve().parents[1]
LIBRARY = PROJECT.parent / "blender-assets"
SOURCES = LIBRARY / "peta/puncak-hijau/sumber-medan"
CRAG = LIBRARY / "peta/lembah-karang/polyhaven"
DATARAN = LIBRARY / "peta/puncak-hijau/dataran"
ASSETS = PROJECT / "Assets/Resources/PathTest"
DEST = ASSETS / "puncak/Detail"
TEMPLATES = {"color": "SandSurface.png.meta", "normal": "SandNormal.png.meta", "linear": "SurfaceMask.png.meta"}

# Shader property (without "_") -> source, longest side in Unity, import kind.
TEXTURES = {
    "GrassA": (SOURCES / "grass_ground_diff_4k.jpg", 2048, "color"),
    "GrassAN": (SOURCES / "grass_ground_nor_gl_4k.jpg", 2048, "normal"),
    "GrassAR": (SOURCES / "grass_ground_rough_2k.jpg", 1024, "linear"),
    "GrassB": (SOURCES / "leafy_grass_diff_2k.jpg", 2048, "color"),
    "GrassBN": (SOURCES / "leafy_grass_nor_gl_2k.jpg", 2048, "normal"),
    "GrassBR": (SOURCES / "leafy_grass_rough_2k.jpg", 1024, "linear"),
    "Soil": (ASSETS / "wadi/MudSurface.png", 2048, "color"),
    "SoilN": (ASSETS / "wadi/MudNormal.png", 2048, "normal"),
    "Sand": (SOURCES / "coast_sand_02_diff_4k.jpg", 2048, "color"),
    "SandN": (SOURCES / "coast_sand_02_nor_gl_4k.jpg", 2048, "normal"),
    "Stones": (CRAG / "dry_ground_rocks_diff_2k.jpg", 2048, "color"),
    "Rocks": (SOURCES / "aerial_rocks_02_diff_4k.jpg", 2048, "color"),
    "Ledge": (CRAG / "rock_face_03_diff_2k.jpg", 2048, "color"),
    "Mask1": (DATARAN / "Bentang-4K.png", 4096, "linear"),
    "Mask2": (DATARAN / "Bentang2-4K.png", 4096, "linear"),
}


def write_meta(target, kind, size):
    meta = Path(str(target) + ".meta")
    text = (ASSETS / "wadi" / TEMPLATES[kind]).read_text(encoding="utf-8")
    guid = None
    if meta.exists():
        guid = re.search(r"^guid: (\w+)", meta.read_text(encoding="utf-8"), re.M).group(1)
    text = re.sub(r"^guid: \w+", "guid: " + (guid or uuid.uuid4().hex), text, flags=re.M)
    text = re.sub(r"maxTextureSize: \d+", f"maxTextureSize: {size}", text)
    meta.write_text(text, encoding="utf-8")


def main():
    DEST.mkdir(parents=True, exist_ok=True)
    total = 0
    for name, (source, size, kind) in TEXTURES.items():
        image = Image.open(source)
        keep_alpha = image.mode in ("RGBA", "LA") and kind != "normal"
        image = image.convert("RGBA" if keep_alpha else "RGB")
        if max(image.size) > size:
            image = image.resize((size, size), Image.LANCZOS)
        suffix = ".png" if keep_alpha or kind != "color" else ".jpg"
        for stale in DEST.glob(name + ".*"):
            if stale.suffix != ".meta" and stale.suffix != suffix:
                stale.unlink()
                Path(str(stale) + ".meta").unlink(missing_ok=True)
        target = DEST / (name + suffix)
        if suffix == ".jpg":
            image.save(target, quality=93)
        else:
            image.save(target)
        write_meta(target, kind, size)
        total += target.stat().st_size
        print(f"{name:8s} {image.size[0]}x{image.size[1]} {image.mode} {kind}")
    shader = ASSETS / "puncak/PuncakTerrain.shader"
    shader.write_text((PROJECT / "Tools/PuncakTerrain.shader.txt").read_text(encoding="utf-8"), encoding="utf-8")
    meta = Path(str(shader) + ".meta")
    if not meta.exists():
        text = (ASSETS / "wadi/WadiTerrain.shader.meta").read_text(encoding="utf-8")
        meta.write_text(re.sub(r"^guid: \w+", "guid: " + uuid.uuid4().hex, text, flags=re.M), encoding="utf-8")
    print(f"detail textures {total / 1e6:.1f} MB on disk")


if __name__ == "__main__":
    main()
