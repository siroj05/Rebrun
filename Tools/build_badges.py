"""Build the symbols of the battlefield badges (Assets/Scripts/BattleOverlay.cs) from the game's own models.

python -X utf8 Tools/build_badges.py              every unit and building in the game
python -X utf8 Tools/build_badges.py lihat FILE   the same, and a contact sheet to look at

A vehicle, robot or building is drawn whole, a squad as the gun that says what it is for. White with shading, so that the
plate behind it carries the team colour. Writes:
    Assets/Resources/Faction2/Badges.png    atlas: 8 cells of 128 x 64 px per row, digits and other glyphs in the last 128 px
    Assets/Resources/Faction2/Badges.json   where everything is, and a fingerprint of the model behind each symbol
Run it again when a model changes or a unit is added (docs/ceklis-aset.md, line "lambang")."""
import hashlib
import json
import struct
import sys
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont

sys.dont_write_bytecode = True
ROOT = Path(__file__).resolve().parents[1]
RESOURCES = ROOT / "Assets/Resources"
MODELS, CLIPS, OUT = RESOURCES / "Faction2/Models", RESOURCES / "Faction2/Squads", RESOURCES / "Faction2"
FONT = RESOURCES / "RtsUi/Hud/Fonts/BarlowCondensed-Bold.ttf"
SIZE, CELL_W, CELL_H, PAD, GLYPHS_AT = 1024, 128, 64, 4, 896
BIG = 640            # pixels of the longer side while drawing

# The trooper (or crew gun) whose weapon stands for the squad.
SQUADS = {
    "robot_infanteri": "infanteri-rifle-f1", "robot_roket": "infanteri-bazooka-f1", "robot_skirmisher": "infanteri-sniper-f1",
    "robot_anti_swarm": "infanteri-anti-swarm-f1", "elite_raider_f1": "elite-smg-f1", "elite_anti_tank_f1": "elite-gl-f1",
    "robot_infanteri_f2": "prajurit-f2", "robot_roket_f2": "bazooka-f2", "robot_mg_f2": "mg-f2", "robot_elit_t2_f2": "elit-f2",
}
GUNS = {   # pieces of the weapon
    "infanteri-rifle-f1": ["laras"], "infanteri-bazooka-f1": ["laras"], "infanteri-sniper-f1": ["laras"], "infanteri-anti-swarm-f1": ["laras"],
    "elite-gl-f1": ["senjata_badan", "drum", "laras"], "elite-smg-f1": ["senjata_badan", "laras"], "prajurit-f2": ["laras"], "elit-f2": ["laras"],
    "bazooka-f2": ["peluncur", "magasin", "roket_1", "roket_2", "roket_3", "roket_4"],
    "mg-f2": ["mg_badan", "mg_dudukan", "mg_gagang_kanan", "mg_gagang_kiri", "mg_gantungan", "mg_kaki_kanan", "mg_kaki_kiri", "mg_laras", "mg_tutup"],
}
# Robots are drawn from the front, except those with one long gun.
FROM_THE_SIDE = {"robot_skirmisher_f2", "robot_anti_swarm_f2", "robot_sniper_t2_f1"}


def model_of(key):
    return SQUADS.get(key, key.replace("_", "-"))


def fingerprint(key):
    return hashlib.sha1((MODELS / (model_of(key) + ".bytes")).read_bytes()).hexdigest()[:10]


def load(name):
    """Pieces of a model file as Faction2Match.LoadModel reads them: name, vertices in the model, triangles."""
    raw, at, pieces = (MODELS / (name + ".bytes")).read_bytes(), 4, []
    for _ in range(struct.unpack_from("<i", raw, 0)[0]):
        length, parent = struct.unpack_from("<ii", raw, at)
        pivot = np.array(struct.unpack_from("<3f", raw, at + 8))
        piece = raw[at + 20:at + 20 + length].decode()
        at += 20 + length
        count, indices = struct.unpack_from("<ii", raw, at)
        at += 8
        vertices, faces = np.zeros((0, 3)), np.zeros((0, 3), int)
        if indices:
            vertices = np.frombuffer(raw, "<f4", count * 8, at).reshape(count, 8)[:, :3].astype(float)
            faces = np.frombuffer(raw, "<i4", indices, at + count * 32).reshape(-1, 3)
            at += count * 32 + indices * 4
        pieces.append(dict(name=piece, parent=parent, pivot=pivot, local=vertices, faces=faces))
    for p in pieces:
        above, offset = p["parent"], p["pivot"]
        while above >= 0:
            offset, above = offset + pieces[above]["pivot"], pieces[above]["parent"]
        p["at"] = p["local"] + offset
    return [p for p in pieces if len(p["faces"])]


def gun(name):
    """The weapon as it is held in the last frame of the aim clip, its barrel laid flat."""
    pieces = [p for p in load(name) if p["name"] in GUNS[name]]
    if not (CLIPS / (name + ".json")).exists():
        return pieces                                    # a crew's gun: drawn as it stands
    clip = next(c for c in json.loads((CLIPS / (name + ".json")).read_text(encoding="utf-8"))["clips"] if c["name"] == "aim")
    pose, last = {p["name"]: p for p in clip["pieces"]}, clip["frames"] - 1
    for p in pieces:
        read = lambda field: np.array(pose[p["name"]][field][3 * last:3 * last + 3], float)
        ahead, up = read("fwd"), read("up")
        ahead /= np.linalg.norm(ahead)
        up -= ahead * np.dot(up, ahead)
        up /= np.linalg.norm(up)
        p["at"] = p["local"] @ np.stack([np.cross(up, ahead), up, ahead]) + read("pos")
    side = np.concatenate([p["at"] for p in pieces])[:, [2, 1]]
    middle = side.mean(0)
    long = np.linalg.svd(side - middle, full_matrices=False)[2][0]
    long = long if long[0] > 0 else -long
    for p in pieces:
        z, y = p["at"][:, 2] - middle[0], p["at"][:, 1] - middle[1]
        p["at"] = np.stack([p["at"][:, 0], -z * long[1] + y * long[0], z * long[0] + y * long[1]], 1)
    return pieces


def draw(pieces, side):
    """Depth and normals of the pieces. side: the nose points right; otherwise the front looks at us."""
    corners = np.concatenate([p["at"][p["faces"]] for p in pieces])
    corners = np.stack([corners[..., 2], corners[..., 1], -corners[..., 0]], -1) if side else corners
    low, high = corners.reshape(-1, 3).min(0), corners.reshape(-1, 3).max(0)
    scale = BIG / max(high[0] - low[0], high[1] - low[1])
    width, height = int((high[0] - low[0]) * scale) + 4, int((high[1] - low[1]) * scale) + 4
    normals = np.cross(corners[:, 1] - corners[:, 0], corners[:, 2] - corners[:, 0])
    length = np.linalg.norm(normals, axis=1)
    corners, normals = corners[length > 1e-12], normals[length > 1e-12] / length[length > 1e-12][:, None]
    normals[normals[:, 2] < 0] *= -1
    at = (corners - low) * scale + [2, 2, 0]
    at[:, :, 1] = height - at[:, :, 1]
    depth, facing = np.full((height, width), -1e9), np.zeros((height, width, 3))
    for (a, b, c), normal in zip(at, normals):
        x0, x1 = max(int(min(a[0], b[0], c[0])), 0), min(int(max(a[0], b[0], c[0])) + 2, width)
        y0, y1 = max(int(min(a[1], b[1], c[1])), 0), min(int(max(a[1], b[1], c[1])) + 2, height)
        area = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
        if x1 <= x0 or y1 <= y0 or abs(area) < 1e-9:
            continue
        x, y = np.arange(x0, x1) + .5 - c[0], (np.arange(y0, y1) + .5 - c[1])[:, None]
        u, v = ((b[1] - c[1]) * x + (c[0] - b[0]) * y) / area, ((c[1] - a[1]) * x + (a[0] - c[0]) * y) / area
        z = u * a[2] + v * b[2] + (1 - u - v) * c[2]
        window = depth[y0:y1, x0:x1]
        seen = (u >= -.001) & (v >= -.001) & (u + v <= 1.001) & (z > window)
        window[seen] = z[seen]
        facing[y0:y1, x0:x1][seen] = normal
    return depth, facing


def without_aerials(shape):
    """Drops what is thinner than 2 % of the picture sideways. Barrels lie sideways and stay."""
    k = max(3, int(BIG * .022)) | 1
    def run(m, pad):   # how many of the k pixels that start here are set
        total = np.cumsum(np.pad(m.astype(int), ((0, 0), (pad + 1, pad))), 1)
        return total[:, k:] - total[:, :-k]
    whole = run(shape, k - 1) == k                  # the window from x - (k - 1) to x lies inside
    return shape & (run(whole, k - 1)[:, k - 1:][:, :shape.shape[1]] > 0)


def symbol(key):
    name = model_of(key)
    pieces = gun(name) if key in SQUADS else load(name)
    if key not in SQUADS:   # a factory in the ground: only what stands above it
        for p in pieces:
            p["faces"] = p["faces"][p["at"][p["faces"]][..., 1].max(1) > .02]
            p["at"][:, 1] = np.maximum(p["at"][:, 1], 0)
    robot = key.startswith("robot_") and key not in FROM_THE_SIDE
    building = key.startswith(("inti_", "pabrik_", "radar", "menara_", "ekstraktor_", "pompa_", "konverter_"))
    depth, facing = draw([p for p in pieces if len(p["faces"])], key in SQUADS or not (robot or building))
    shape = depth > -1e8
    if key not in SQUADS and (not building or key == "ekstraktor_besi"):   # a gun has none, only a tripod
        shape = without_aerials(shape)
    # What an aerial held up at its end, or a loose foot: islands above and below a gap that are hardly anything.
    filled, count, start = shape.any(1), shape.sum(), 0
    for row in range(1, len(filled) + 1):
        if row == len(filled) or filled[row] != filled[row - 1]:
            if shape[start:row].sum() < .08 * count:
                shape[start:row] = False
            start = row
    rows, columns = np.where(shape.any(1))[0], np.where(shape.any(0))[0]
    crop = np.s_[rows[0]:rows[-1] + 1, columns[0]:columns[-1] + 1]
    shape, depth, facing = shape[crop], depth[crop], facing[crop]
    light = np.array([-.35, .75, .56])
    shade = np.clip((facing * (light / np.linalg.norm(light))).sum(2), 0, 1)
    # Steps in depth are drawn as darker lines.
    far, reach = np.where(shape, depth, np.nan), max(2, BIG // 160)
    step = np.zeros_like(far)
    step[:, reach:] = np.nan_to_num(np.abs(far[:, reach:] - far[:, :-reach]))
    step[reach:, :] = np.maximum(step[reach:, :], np.nan_to_num(np.abs(far[reach:, :] - far[:-reach, :])))
    line = np.clip((step - BIG * .018) / (BIG * .05), 0, 1)
    tone = np.where(shape, .60 + .40 * shade, 0) * (1 - .55 * line)
    picture = Image.merge("LA", [Image.fromarray((np.clip(x, 0, 1) * 255).astype("uint8")) for x in (tone, shape.astype(float))])
    fit = min((CELL_W - 2 * PAD) / picture.width, (CELL_H - 2 * PAD) / picture.height)
    size = max(1, round(picture.width * fit)), max(1, round(picture.height * fit))
    # Premultiplied while shrinking, or the edges turn grey.
    tone, alpha = np.asarray(picture.getchannel("L"), float), np.asarray(picture.getchannel("A"), float) / 255
    shrink = lambda x: np.asarray(Image.fromarray(x.astype("float32")).resize(size, Image.LANCZOS))
    alpha_small = np.clip(shrink(alpha), 0, 1)
    tone_small = np.clip(shrink(tone * alpha) / np.maximum(alpha_small, .02), 0, 255)
    return key, Image.merge("LA", [Image.fromarray(x.astype("uint8")) for x in (tone_small, alpha_small * 255)]), fingerprint(key)


def glyphs(atlas):
    """Digits, a few signs, an arrow, a soft spot and a white block, below the unit symbols."""
    draw_on, font, found, x = ImageDraw.Draw(atlas), ImageFont.truetype(str(FONT), 56), {}, PAD
    top = GLYPHS_AT + PAD
    base = font.getbbox("0")
    for sign in "0123456789×%":
        width = font.getlength(sign)
        draw_on.text((x, top - base[1]), sign, font=font, fill=(255, 255, 255, 255))
        found[sign] = [x - 1, top - 1, int(round(width)) + 2, base[3] - base[1] + 2]
        x += int(round(width)) + 2 * PAD
    big = Image.new("L", (256, 256))
    ImageDraw.Draw(big).polygon([(128, 24), (226, 206), (128, 160), (30, 206)], fill=255)   # points up
    mark = big.resize((64, 64), Image.LANCZOS)
    atlas.paste(Image.merge("RGBA", [Image.new("L", (64, 64), 255)] * 3 + [mark]), (x, top))
    found["arrow"] = [x, top, 64, 64]
    x += 64 + 2 * PAD
    far = np.hypot(*np.meshgrid(np.linspace(-1, 1, 64), np.linspace(-1, 1, 64)))
    soft = Image.fromarray((np.clip(1 - far, 0, 1) ** 1.6 * 255).astype("uint8"))
    atlas.paste(Image.merge("RGBA", [Image.new("L", (64, 64), 255)] * 3 + [soft]), (x, top))
    found["soft"] = [x, top, 64, 64]
    x += 64 + 2 * PAD
    draw_on.rectangle([x, top, x + 63, top + 63], fill=(255, 255, 255, 255))
    found["block"] = [x + 24, top + 24, 16, 16]          # its middle: no neighbour bleeds in at any mip level
    assert x + 64 < SIZE
    return found


def units():
    """Every unit and building that has a model and a portrait in the game."""
    listed = [p.stem.replace("-", "_") for p in sorted((RESOURCES / "RtsUi/Portraits").glob("*.png"))]
    return [key for key in listed if (MODELS / (model_of(key) + ".bytes")).exists()]


def main():
    keys = units()
    with ProcessPoolExecutor(6) as pool:
        symbols = list(pool.map(symbol, keys))
    atlas, places = Image.new("RGBA", (SIZE, SIZE), (255, 255, 255, 0)), []
    assert len(symbols) <= SIZE // CELL_W * (GLYPHS_AT // CELL_H), "the atlas is full"
    for i, (key, picture, _) in enumerate(symbols):
        x = i % (SIZE // CELL_W) * CELL_W + (CELL_W - picture.width) // 2
        y = i // (SIZE // CELL_W) * CELL_H + (CELL_H - picture.height) // 2
        atlas.paste(picture.convert("RGBA"), (x, y))
        places += [x, y, picture.width, picture.height]
    signs = glyphs(atlas)
    atlas.save(OUT / "Badges.png")
    (OUT / "Badges.json").write_text(json.dumps({
        "size": SIZE, "units": keys, "places": places, "prints": [s[2] for s in symbols],
        "signs": list(signs), "signPlaces": [n for place in signs.values() for n in place]}, ensure_ascii=False) + "\n",
        encoding="utf-8", newline="\n")
    print(len(symbols), "symbols,", len(signs), "signs")
    if sys.argv[1:2] == ["lihat"]:
        sheet = Image.new("RGB", (SIZE, SIZE), (32, 60, 88))
        sheet.paste(atlas, (0, 0), atlas)
        label = ImageDraw.Draw(sheet)
        for i, key in enumerate(keys):
            label.text((i % 8 * CELL_W + 2, i // 8 * CELL_H), key, fill=(255, 220, 120), font=ImageFont.truetype(str(FONT), 11))
        sheet.save(sys.argv[2])


if __name__ == "__main__":
    main()
