"""Recompute a map-editor map's Recoil blockers (Map.json "trees") from its flora and the kit.

Same rule as MapDocument.Blockers in Unity: trees block kit "block" metres (saplings under scale 0.6 block
73 %), rocks block kit "block" times their own horizontal scale. Only the "trees" list is rewritten.

    python Tools/update_blockers.py puncakedit
"""
import json
import struct
import sys
from pathlib import Path

PROJECT = Path(__file__).resolve().parents[1]
KIT = PROJECT / "Assets/Resources/MapKit/Layers.json"


def read_instances(path):
    data = path.read_bytes()
    assert data[:4] == b"FLI1", path
    offset = 4
    (count,) = struct.unpack_from("<I", data, offset)
    offset += 4
    names = []
    for _ in range(count):
        (length,) = struct.unpack_from("<I", data, offset)
        offset += 4
        names.append(data[offset:offset + length].decode("utf-8"))
        offset += length
    (total,) = struct.unpack_from("<I", data, offset)
    offset += 4
    for _ in range(total):
        record = struct.unpack_from("<I10f", data, offset)
        offset += 44
        # type, x, z, lift, quaternion xyzw, scale xyz
        yield names[record[0]], record[1], record[2], record[8], record[10]


def blockers(folder):
    flora = {f["name"]: f for f in json.loads(KIT.read_text(encoding="utf-8"))["flora"]}
    result = []
    for name, x, z, scale_x, scale_z in read_instances(folder / "Instances.bytes"):
        kind = flora.get(name)
        if kind is None or kind["block"] <= 0:
            continue
        if kind["kind"] == "rock":
            radius = kind["block"] * max(scale_x, scale_z)
        else:
            radius = kind["block"] if scale_x >= 0.6 else kind["block"] * 0.73
        result.append([round(x, 2), round(z, 2), round(radius, 3)])
    return sorted(result)


def main(key):
    folder = PROJECT / "Assets/Resources/PathTest" / key
    path = folder / "Map.json"
    text = path.read_text(encoding="utf-8")
    trees = blockers(folder)
    listing = json.dumps(trees, separators=(",", ":"))
    # "trees" is written just before "heights" (MapDocument.Json, convert_puncak_editor.py): splice it in place
    # so the rest of the file stays byte-identical.
    start, end = text.find('"trees":['), text.find(',"heights":')
    assert 0 <= start < end, "unexpected Map.json layout"
    updated = text[:start] + '"trees":' + listing + text[end:]
    assert json.loads(updated)["trees"] == trees
    path.write_text(updated, encoding="utf-8")
    before = len(json.loads(text)["trees"])
    print(f"{key}: {before} -> {len(trees)} blockers")


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "puncakedit")
