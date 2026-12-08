"""Build the strategic unit icon atlas for Unity from the v3 icons (rts-pc-v3 is only read).

Every v3 icon (white silhouette, 64 px) goes into a 4x4 grid of 64 px cells, shrunk to 52 px and given a dark
outline so the team-coloured icon reads on grass and sand. Writes:
    Assets/Resources/Faction2/UnitIcons.png   atlas (white parts are tinted with the team colour in Unity)
    Assets/Resources/Faction2/UnitIcons.json  {"cells": [names in grid order], "sizes": {name: icontypes size}}
"""
import json
import re
from pathlib import Path

from PIL import Image, ImageFilter

PROJECT = Path(__file__).resolve().parents[1]
V3 = PROJECT.parent / "rts-pc-v3/game/RTSPC.sdd"
OUT = PROJECT / "Assets/Resources/Faction2"
CELL, ICON, GRID = 64, 52, 4


def main():
    types = (V3 / "gamedata/icontypes.lua").read_text(encoding="utf-8")
    sizes = {name: float(size) for name, size in
             re.findall(r'(\w+)\s*=\s*\{bitmap\s*=\s*"icons/\w+\.png",\s*size\s*=\s*([\d.]+)\}', types)}
    sizes.pop("default", None)
    names = sorted(sizes)
    assert len(names) <= GRID * GRID
    atlas = Image.new("RGBA", (CELL * GRID, CELL * GRID), (0, 0, 0, 0))
    for index, name in enumerate(names):
        icon = Image.open(V3 / "icons" / f"{name}.png").convert("RGBA").resize((ICON, ICON), Image.LANCZOS)
        cell = Image.new("RGBA", (CELL, CELL), (0, 0, 0, 0))
        cell.paste(icon, ((CELL - ICON) // 2,) * 2)
        # Outline: alpha grown by 3 px, drawn dark under the icon.
        alpha = cell.getchannel("A").filter(ImageFilter.MaxFilter(7))
        outline = Image.new("RGBA", (CELL, CELL), (8, 10, 12, 0))
        outline.putalpha(alpha.point(lambda a: int(a * .9)))
        outline.alpha_composite(cell)
        atlas.paste(outline, ((index % GRID) * CELL, (index // GRID) * CELL))
    OUT.mkdir(parents=True, exist_ok=True)
    atlas.save(OUT / "UnitIcons.png")
    (OUT / "UnitIcons.json").write_text(json.dumps({"grid": GRID, "cells": names,
                                                    "sizes": [sizes[n] for n in names]}), encoding="utf-8")
    print(len(names), "icons:", ", ".join(names))


if __name__ == "__main__":
    main()
