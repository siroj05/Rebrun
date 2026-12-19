"""Bake the Scout F1 Blender death into colour/alpha frames and local, textured 3D pieces.
blender -b ../blender-assets/efek/scout-f1-hit-hancur/scout-hit-hancur.blend -P Tools/bake_scout_fx.py
The baked camera never moves. Sparks, flash lights and scorch are world-space effects in Unity.
"""
import math
from pathlib import Path
import shutil
import struct
import subprocess
import tempfile

import bpy
from mathutils import Vector

OUT = Path(__file__).resolve().parents[1] / "Assets/Resources/CombatFx"
SCENE = bpy.context.scene
START = 72
TILE = 512
PACK = """
from pathlib import Path
from PIL import Image
import sys
src, dst = map(Path, sys.argv[1:3])
paths = sorted(src.glob('*.png'))
assert len(paths) == 64
with Image.open(paths[0]) as first:
    n = first.width
atlas = Image.new('RGBA', (n * 8, n * 8))
for i, path in enumerate(paths):
    with Image.open(path) as im:
        assert im.size == (n,n) and im.mode == 'RGBA'
        if i == 10: assert im.getchannel('A').getextrema()[1] > 180
        atlas.paste(im, (i % 8 * n, i // 8 * n))
atlas.save(dst)
"""


def export_pieces():
    # Blender X right, Y forward, Z up. The Y/Z swap converts to Unity's left-handed axes.
    fragments = [o for o in bpy.data.collections['09 | Pecahan pelat dan turret'].objects
                 if o.name.startswith(('Turret lepas', 'Senapan depan', 'Pelat samping',
                                       'Panel atas', 'Rol', 'Tapak terlepas'))]
    assert len(fragments) == 33
    samples = {o: [] for o in fragments}
    for f in range(START + 2, START + 94):
        SCENE.frame_set(f)
        for o in fragments:
            if o.hide_render: continue
            x,y,z = o.location
            w,i,j,k = o.rotation_quaternion
            samples[o].append((x,z,y,-i,-k,-j,w,o.scale.x))
    with (OUT/'scout-pecahan.bytes').open('wb') as out:
        out.write(struct.pack('<ii',1,len(fragments)))
        for o in fragments:
            me = o.data
            uv = me.uv_layers.active.data
            verts, indices = {}, []
            for tri in me.loop_triangles:
                for loop in tri.loops:
                    v = me.vertices[me.loops[loop].vertex_index]
                    x,y,z = v.co
                    a,b,c = tri.normal
                    # The inside of a torn plate uses the dark unpainted metal on the scout texture.
                    u,t = uv[loop].uv if not tri.material_index else (0.0, 0.0)
                    key = (x,z,y,a,c,b,u,t)
                    indices.append(verts.setdefault(key,len(verts)))
            out.write(struct.pack('<iii',len(samples[o]),len(verts),len(indices)))
            for sample in samples[o]: out.write(struct.pack('<8f',*sample))
            for v in verts: out.write(struct.pack('<8f',*v))
            out.write(struct.pack('<%dH'%len(indices),*indices))


def bake():
    export_pieces()
    # Separate the first contact and the fatal blast, so game events set their own timing.
    source = Path(bpy.data.filepath).with_name("suara_demo.py")
    with tempfile.TemporaryDirectory(prefix='scout-audio-') as tmp:
        subprocess.run([shutil.which('python'),str(shutil.copy(source,tmp))],check=True)
        for name,frame,duration in (("hit",12,.80),("boom",72,3.96)):
            subprocess.run(["ffmpeg","-loglevel","error","-y","-ss",str((frame-1)/24),"-t",str(duration),
                            "-i",str(Path(tmp)/'scout-sfx.wav'),"-ac","1","-ar","44100",
                            str(OUT/f'scout-{name}.wav')],check=True)
    s = SCENE
    for c in s.collection.children:
        if c.name.startswith('02 '):
            for o in c.objects:
                if o.type=='MESH': o.hide_render=True
        elif c.name.startswith('07 '):
            # Contact dust on individual landings follows the parts in Unity.
            for o in list(c.objects):
                if o.name.startswith('Debu kontak'): c.objects.unlink(o)
        elif not c.name.startswith('06 '):
            c.hide_render=True
    s.compositing_node_group=None
    cam=bpy.data.objects.new('RTS',bpy.data.cameras.new('RTS'))
    s.collection.objects.link(cam)
    s.camera=cam
    p=math.radians(55)
    direction=Vector((0,-math.cos(p),math.sin(p)))
    cam.location=direction*18 + Vector((0,0,2.4))
    cam.rotation_euler=(-direction).to_track_quat('-Z','Y').to_euler()
    cam.data.type='ORTHO'
    cam.data.ortho_scale=16.0
    s.render.film_transparent=True
    s.render.resolution_x=s.render.resolution_y=TILE
    s.render.resolution_percentage=100
    s.render.image_settings.color_mode='RGBA'
    with tempfile.TemporaryDirectory(prefix='scout-bake-') as temp:
        for i in range(64):
            s.frame_set(START + i + max(0,i-32))
            s.render.filepath=str(Path(temp)/('%02d.png'%i))
            bpy.ops.render.render(write_still=True)
        subprocess.run([shutil.which('python'),'-c',PACK,temp,str(OUT/'scout-hancur.png')],check=True)


if __name__=='__main__':
    bake()

