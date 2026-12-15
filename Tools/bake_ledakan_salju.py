"""Bake V5 at the native Blender pixel density. Run blender -b Ledakan-Salju-v5.blend -P Tools/bake_ledakan_salju.py."""
from pathlib import Path
import shutil
import subprocess
import tempfile

import bpy
from mathutils import Vector

ROOT = Path(__file__).resolve().parents[1]
PACKER = """
from pathlib import Path
from PIL import Image
import sys
folder, target = map(Path, sys.argv[1:])
frames = sorted(folder.glob('*.png'))
assert len(frames) == 155
# Repeat the boundary frame so the GPU can interpolate across the page change.
for page in range(4):
    atlas = Image.new('RGBA', (5 * 1440, 8 * 810))
    for i, path in enumerate(frames[page*39:page*39+40]):
        with Image.open(path) as frame:
            assert frame.size == (1440, 810)
            atlas.paste(frame, (i % 5 * 1440, i // 5 * 810))
    atlas.save(target / f'ledakan-tanah-v5-{page}.png', compress_level=3)
"""


def main():
    scene = bpy.context.scene
    impact = bpy.data.collections["03  |  Depan"]
    studio = bpy.data.collections["Kamera dan cahaya"]
    for collection in scene.collection.children:
        collection.hide_render = collection not in (impact, studio)
    for obj in impact.objects:
        if obj.name.startswith("Tanah hangus"):
            obj.hide_render = True
    # Unity applies scene bloom and the live flash to its own terrain.
    scene.compositing_node_group = None
    camera = scene.camera
    light = next(o for o in impact.objects if o.type == 'LIGHT')
    origin = light.location - Vector((0, 0, 1.5 * 1.05))
    camera.location = origin + camera.rotation_euler.to_quaternion() @ Vector((0, 3.75, 48))
    scene.render.film_transparent = True
    scene.render.resolution_percentage = 100
    assert scene.render.resolution_x == 1440 and scene.render.resolution_y == 810
    assert camera.data.ortho_scale == 36 and scene.render.fps == 30
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGBA'
    target = ROOT / 'Assets/Resources/CombatFx'
    with tempfile.TemporaryDirectory(prefix='rts-bake-v5-') as folder:
        for frame in range(38, 193):
            scene.frame_set(frame)
            scene.render.filepath = str(Path(folder) / f'{frame:03}.png')
            bpy.ops.render.render(write_still=True)
        subprocess.run([shutil.which('python'), '-c', PACKER, folder, str(target)], check=True)


if __name__ == '__main__':
    main()
