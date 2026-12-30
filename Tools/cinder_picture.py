"""The picture of Cinder Reach for the map menu and the minimap, from the photo that Unity took straight from above.

python -X utf8 Tools/ceklis/unity.py district::live, then the order "map" (docs/uji.md) writes Logs/RtsUiCheck/cinder-map.png;
python -X utf8 Tools/cinder_picture.py makes RtsUi/Maps/cinderreach.jpg of it. Run it after every run of cinder_reach.py, which puts its own sketch there."""
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter

ROOT = Path(__file__).resolve().parent.parent
photo = Image.open(ROOT / "Logs/RtsUiCheck/cinder-map.png").convert("RGB").resize((768, 640), Image.Resampling.LANCZOS)
a = np.asarray(photo).astype(np.float32) / 255
low, high = np.percentile(a, 1), np.percentile(a, 99.5)
a = np.clip((a - low * .7) / (high - low * .7), 0, 1) ** .86                       # small pictures need more light and colour than the field
grey = a.mean(axis=2, keepdims=True)
a = np.clip(grey + (a - grey) * 1.22, 0, 1)
out = Image.fromarray((a * 255 + .5).astype(np.uint8)).filter(ImageFilter.UnsharpMask(1.1, 55, 1))
out.save(ROOT / "Assets/Resources/RtsUi/Maps/cinderreach.jpg", quality=92)
print("RtsUi/Maps/cinderreach.jpg", out.size)
