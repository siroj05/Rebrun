"""Build the Puncak Hijau landscape review from its previous Blender stage.

Generate the masks first with python Tools/puncak_surface_masks.py.
Then run blender -b --python-exit-code 1 --python Tools/review_puncak_dataran.py.
"""

import json
import math
import random
import sys
from pathlib import Path

import bmesh
import bpy
import numpy as np
from mathutils import Vector

sys.path.insert(0, str(Path(__file__).resolve().parent))
from review_puncak_hutan import LIBRARY, MAP, OUTPUT, SOURCES, TerrainNodes, surface_set
from view_puncak_blender import RESOURCES, collection, ground_height, load_image, make_camera, material


DEST = OUTPUT / "dataran"
CRAG = LIBRARY / "peta/lembah-karang/polyhaven"
MASK = DEST / "Bentang-4K.png"


MASK2 = DEST / "Bentang2-4K.png"


def detiled(t, files, scale, angle, row, ratio=2.7):
    """The same photo set at two scales and rotations, blended by world noise: no visible repeat."""
    a = surface_set(t, files, scale, angle, row)
    b = surface_set(t, files, scale * ratio, angle - 61, row - 230)
    blend = t.ramp(t.noise(.021, -1500, row - 120), .32, .68, -1250, row - 120)
    color = t.mix(blend, a[0], b[0], "Lapis anti-ulang", -250, row)
    normal = t.mix(blend, a[1], b[1], "Normal anti-ulang", -250, row - 60) if a[1] else None
    rough = t.mix(blend, a[2], b[2], "Kekasaran anti-ulang", -250, row - 120)
    return color, normal, rough


def surface(mat):
    t = TerrainNodes(mat)
    uv = t.coords.outputs["UV"]
    mask = t.image(MASK, uv, "R pasir, G kerikil, B rumput kering, A jalan", -1500, 1550, raw=True)
    mask.image.alpha_mode = "CHANNEL_PACKED"
    ch = t.node("ShaderNodeSeparateColor", "Bobot bentang alam", -1220, 1530)
    t.set(ch.inputs[0], mask.outputs[0])
    sand_w, gravel_w, dry_w = ch.outputs[:3]
    road_w = mask.outputs["Alpha"]
    mask2 = t.image(MASK2, uv, "R batu, G bekas roda, B lantai hutan, A rumput lembap", -1500, 1250, raw=True)
    mask2.image.alpha_mode = "CHANNEL_PACKED"
    ch2 = t.node("ShaderNodeSeparateColor", "Bobot batu, roda, hutan", -1220, 1230)
    t.set(ch2.inputs[0], mask2.outputs[0])
    rock_l, rut_w, wood_w = ch2.outputs[:3]
    wet_w = mask2.outputs["Alpha"]
    wadi = RESOURCES / "wadi"
    grass, ng, rg = detiled(t, (SOURCES / "grass_ground_diff_4k.jpg", SOURCES / "grass_ground_nor_gl_4k.jpg",
                                SOURCES / "grass_ground_rough_2k.jpg"), 3.6, 7, 500)
    meadow, nm, rm = detiled(t, tuple(SOURCES / f"leafy_grass_{ch}_2k.jpg" for ch in ("diff", "nor_gl", "rough")),
                             5.2, -39, 10)
    dry_soil, nd, rd = detiled(t, (wadi / "MudSurface.png", wadi / "MudNormal.png", wadi / "MudSurface.png"),
                               4.4, 18, -460)
    sand, ns, _ = detiled(t, (SOURCES / "coast_sand_02_diff_4k.jpg", SOURCES / "coast_sand_02_nor_gl_4k.jpg",
                              SOURCES / "coast_sand_02_diff_4k.jpg"), 4.0, -11, -930)
    stones, _, _ = detiled(t, (CRAG / "dry_ground_rocks_diff_2k.jpg", None, None), 4.6, 31, -2340)
    rocks, _, _ = surface_set(t, (SOURCES / "aerial_rocks_02_diff_4k.jpg", None, None), 12, -19, -1860, box=True)
    ledge, _, _ = surface_set(t, (CRAG / "rock_face_03_diff_2k.jpg", None, None), 7.5, 11, -2820, box=True)

    def tint(src, rgb, name, y):
        return t.mix(1, src, (*rgb, 1), name, -170, y, "MULTIPLY")

    # Grass: a mix of two grass photos so no single texture dominates, then three moisture tones
    # driven by the land-cover map (lush hollows, normal meadow, short dry grass on crests).
    # The two photos differ in brightness: keep 60% an even blend so the swap does not read as camo blotches.
    even = t.mix(.5, grass, meadow, "Rumput rata", -80, 640)
    swap = t.mix(t.ramp(t.noise(.033, -1500, 250), .36, .64, -1250, 250), grass, meadow, "Campuran dua rumput", -80, 520)
    sward = t.mix(.4, even, swap, "Variasi rumput lembut", 40, 520)
    normal_green = tint(sward, (.56, 1.02, .58), "Padang hijau tua", 520)
    lush = tint(sward, (.40, .86, .46), "Rumput lembap di cekungan", 380)
    short = tint(meadow, (.86, 1.10, .64), "Rumput pendek kering", 240)
    grassy = t.mix(wet_w, normal_green, lush, "Lembap", 260, 560)
    grassy = t.mix(dry_w, grassy, short, "Kering di punggung", 480, 560)
    # Very low-frequency brightness drift (a few percent), not blotches.
    drift = t.ramp(t.noise(.0045, -1500, -3600), .3, .7, -1250, -3600)
    grassy = t.mix(.55, grassy, t.mix(drift, (.93, .95, .93, 1), (1.06, 1.04, 1.0, 1), "Nada luas", 200, -3600),
                   "Variasi luas halus", 700, 560, "MULTIPLY")
    wood = tint(t.mix(.6, meadow, dry_soil, "Serasah dan tanah", -170, 100), (.45, .55, .40), "Lantai hutan", 0)
    ground = t.mix(wood_w, grassy, wood, "Lantai hutan", 900, 600)
    gravel = tint(stones, (.86, .92, .98), "Kerikil kelabu", -210)
    sandy = tint(sand, (1.55, 1.40, 1.18), "Pasir alur kering", -630)
    ground = t.mix(gravel_w, ground, gravel, "Kerikil tepi alur", 1100, 600)
    ground = t.mix(sand_w, ground, sandy, "Pasir dasar alur", 1300, 600)
    road = tint(t.mix(.22, dry_soil, stones, "Tanah padat dan grit", -170, -1000), (.88, .80, .70), "Jalan tanah", -1050)
    road = t.mix(rut_w, road, tint(road, (.62, .58, .54), "Tanah tertekan roda", -1150), "Bekas roda", 1300, -1000)
    ground = t.mix(road_w, ground, road, "Jalur kendaraan", 1500, 600)
    geo = t.node("ShaderNodeSeparateXYZ", "Arah lereng", -420, 1070)
    t.set(geo.inputs[0], t.geometry.outputs["Normal"])
    steep = t.ramp(geo.outputs["Z"], .93, .85, -170, 1060)
    rock_w = t.mix(1, rock_l, steep, "Batu: peta dan lereng", 1500, 1060, "LIGHTEN")
    rock = t.mix(t.ramp(t.noise(.05, -600, -3350), .3, .7, -345, -3350), rocks, ledge, "Batuan berlapis", 320, -1860)
    rock = tint(rock, (.86, .97, 1.04), "Batu berlumut", -2010)
    ground = t.mix(rock_w, ground, rock, "Singkapan", 1700, 600)

    normal = t.normal(t.mix(dry_w, ng, nm, "Relief padang", 80, -100), .6, 320, -100)
    normal = t.mix(sand_w, normal, t.normal(ns, .55, 320, -330), "Relief pasir", 550, -100)
    normal = t.mix(road_w, normal, t.normal(nd, .7, 320, -550), "Relief tanah", 775, -100)
    bump = t.node("ShaderNodeBump", "Kerikil, rekahan, bekas roda", 1020, -200)
    t.set(bump.inputs["Normal"], normal)
    height = t.mix(rock_w, stones, rock, "Pori batu", 775, -780)
    height = t.mix(rut_w, height, (0, 0, 0, 1), "Alur roda", 900, -780)
    t.set(bump.inputs["Height"], height)
    bump.inputs["Strength"].default_value = .5
    bump.inputs["Distance"].default_value = .15
    rough = t.mix(road_w, t.mix(dry_w, rg, rm, "Kekasaran rumput", 330, -1040), rd, "Kekasaran tanah", 550, -1040)
    rough = t.mix(sand_w, rough, (.9, .9, .9, 1), "Kekasaran pasir", 775, -1040)
    rough = t.mix(rut_w, rough, (.72, .72, .72, 1), "Tanah padat", 900, -1040)
    bsdf = t.node("ShaderNodeBsdfPrincipled", "Puncak Hijau | Lapisan PBR", 1900, 610)
    t.set(bsdf.inputs["Base Color"], ground)
    t.set(bsdf.inputs["Roughness"], rough)
    t.set(bsdf.inputs["Normal"], bump.outputs[0])
    out = t.node("ShaderNodeOutputMaterial", "Bentang alam", 2150, 610)
    t.set(out.inputs[0], bsdf.outputs[0])


def rock_prototype(rng, idx, stone):
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=2, radius=1)
    for v in bm.verts:
        x,y,z = v.co
        rough=rng.uniform(.88,1.14)
        # Wide split slabs, with a worn top plane and sharper footing.
        v.co=(x*rough+.19*z, y*rough, min(.64,z*rough) + .13*x - .07*y)
    mesh=bpy.data.meshes.new(f"Pecahan singkapan {idx}")
    bm.to_mesh(mesh)
    bm.free()
    mesh.materials.append(stone)
    return bpy.data.objects.new(mesh.name,mesh)


def tussock_prototype(rng, idx, paints):
    verts,faces,indices=[],[],[]
    for blade in range(33):
        a=rng.uniform(0,math.tau)
        radius=.45*math.sqrt(rng.random())
        x,y=math.cos(a)*radius,math.sin(a)*radius
        h=rng.uniform(.20,.54)
        lean=rng.uniform(.08,.28)
        dx,dy=math.cos(a)*lean,math.sin(a)*lean
        w=rng.uniform(.014,.032)
        sx,sy=-math.sin(a)*w,math.cos(a)*w
        i=len(verts)
        verts.extend(((x-sx,y-sy,0),(x+sx,y+sy,0),(x+dx*.3+sx,y+dy*.3+sy,h*.66),
                      (x+dx*.3-sx,y+dy*.3-sy,h*.66),(x+dx,y+dy,h)))
        faces.extend(((i,i+1,i+2,i+3),(i+3,i+2,i+4)))
        col=rng.choices(range(3),weights=(.48,.43,.09))[0]
        indices.extend((col,col))
    mesh=bpy.data.meshes.new(f"Rumpun rumput {idx}")
    mesh.from_pydata(verts,[],faces)
    for m in paints:
        mesh.materials.append(m)
    mesh.polygons.foreach_set("material_index",np.array(indices,np.int32))
    return bpy.data.objects.new(mesh.name,mesh)


def place_instances(parent, name, shapes, groups):
    # Each mesh carries positions, scale and yaw; all instances reuse prototype geometry.
    for prototype, placements in zip(shapes,groups):
        if not placements:
            continue
        mesh=bpy.data.meshes.new(name+" | posisi")
        mesh.from_pydata([p[0] for p in placements],[],[])
        for attr,key in (("ukuran",1),("sudut",2)):
            attribute=mesh.attributes.new(attr,"FLOAT_VECTOR","POINT")
            attribute.data.foreach_set("vector",np.asarray([p[key] for p in placements],np.float32).ravel())
        obj=bpy.data.objects.new(name+" | "+prototype.name,mesh)
        parent.objects.link(obj)
        mod=obj.modifiers.new("Sebaran","NODES")
        g=bpy.data.node_groups.new(obj.name,"GeometryNodeTree")
        mod.node_group=g
        for io in ("INPUT","OUTPUT"):
            g.interface.new_socket(name="Geometry",in_out=io,socket_type="NodeSocketGeometry")
        inp=g.nodes.new("NodeGroupInput")
        out=g.nodes.new("NodeGroupOutput")
        inst=g.nodes.new("GeometryNodeInstanceOnPoints")
        info=g.nodes.new("GeometryNodeObjectInfo")
        info.inputs["Object"].default_value=prototype
        g.links.new(info.outputs["Geometry"],inst.inputs["Instance"])
        g.links.new(inp.outputs[0],inst.inputs["Points"])
        for attr,socket in (("ukuran","Scale"),("sudut","Rotation")):
            named=g.nodes.new("GeometryNodeInputNamedAttribute")
            named.data_type="FLOAT_VECTOR"
            named.inputs["Name"].default_value=attr
            g.links.new(named.outputs["Attribute"],inst.inputs[socket])
        g.links.new(inst.outputs[0],out.inputs[0])


def populate(data,scene):
    rng=random.Random(data["seed"]+111)
    cover=load_image(MASK,True)
    size=cover.size[0]
    array=np.empty(size*size*4,np.float32)
    cover.pixels.foreach_get(array)
    land=array.reshape(size,size,4)[::4,::4].copy()
    del array
    def weights(x,y):
        return land[int(y+512),int(x+512)]
    def dz(x,y):
        return ((ground_height(data,x+2,y)-ground_height(data,x-2,y))/4,
                (ground_height(data,x,y+2)-ground_height(data,x,y-2))/4)
    def clear(x,y,margin):
        if max(abs(x),abs(y))>502:
            return False
        for px,py in data["iron"]:
            if (px-x)**2+(py-y)**2 < (12+margin)**2:
                return False
        for px,py in data["starts"]:
            if (px-x)**2+(py-y)**2 < (40+margin)**2:
                return False
        return all(abs(x-b["x"])>b["width"]*.5+margin or abs(y-b["y"])>b["depth"]*.5+margin
                   for b in data["blockers"])

    stone,bs=material("Batu berlapis dan lumut kerak",(.14,.16,.14),roughness=.86)
    nodes=TerrainNodes(stone)
    tex=nodes.image(CRAG/"rock_face_03_diff_2k.jpg",nodes.mapping(3.8,11,(.2,.1),-900,250),
                    "Roche feuilletÃ©e",-600,250,box=True)
    lich=nodes.ramp(nodes.noise(.70,-900,-250),.42,.72,-570,-250)
    col=nodes.mix(lich,tex.outputs[0],(.106,.132,.056,1),"Lichen",-300,240)
    bs=nodes.node("ShaderNodeBsdfPrincipled","Bongkah",-40,225)
    nodes.set(bs.inputs["Base Color"],col)
    bs.inputs["Roughness"].default_value=.88
    out=nodes.node("ShaderNodeOutputMaterial","Batu",265,225)
    nodes.set(out.inputs[0],bs.outputs[0])
    rocks=[rock_prototype(rng,i,stone) for i in range(5)]
    grass_paints=[material("Rumput | "+n,c,roughness=.9)[0] for n,c in
                  (("muda",(.122,.174,.037)),("lembap",(.052,.112,.023)),("bulir",(.32,.25,.101)))]
    grasses=[tussock_prototype(rng,i,grass_paints) for i in range(3)]

    rock_sites=[[] for _ in rocks]
    for _ in range(8500):
        x,y=rng.uniform(-496,496),rng.uniform(-496,496)
        sand,gravel,dry,road=weights(x,y)
        sx,sy=dz(x,y)
        slope=math.hypot(sx,sy)
        crag=slope>.26
        if not crag and (gravel<.34 or sand<.4 or rng.random()>.16):
            continue
        if not clear(x,y,7) or road>.18:
            continue
        # Follow contours; rock is exposed in steep banks and loose shingle in washes.
        azimuth=math.atan2(sy,sx)+math.pi*.5
        for i in range(rng.randint(4,10)):
            along=rng.gauss(0,5.5 if crag else 2.2)
            cross=rng.gauss(0,2.2)
            px=x+along*math.cos(azimuth)-cross*math.sin(azimuth)
            py=y+along*math.sin(azimuth)+cross*math.cos(azimuth)
            if not clear(px,py,4) or weights(px,py)[3]>.22:
                continue
            r=rng.uniform(.84,3.5) if crag else rng.uniform(.12,.55)
            dims=(r*rng.uniform(1.1,2.0),r*rng.uniform(.65,1.12),r*rng.uniform(.63,.91))
            z=ground_height(data,px,py)-.12*r
            rock_sites[rng.randrange(len(rocks))].append(((px,py,z),dims,(rng.uniform(-.15,.15),rng.uniform(-.13,.13),azimuth+rng.uniform(-.5,.5))))

    herbs=[[] for _ in grasses]
    for _ in range(3000):
        x,y=rng.uniform(-499,499),rng.uniform(-499,499)
        for _ in range(rng.randrange(10,27)):
            px,py=x+rng.gauss(0,3.5),y+rng.gauss(0,3.5)
            if max(abs(px),abs(py))>501:
                continue
            sand,gravel,dry,road=weights(px,py)
            if road>.30 or sand>.65 or gravel>.63 or not clear(px,py,.8):
                continue
            sc=rng.uniform(.56,1.25)
            herbs[rng.randrange(len(grasses))].append(((px,py,ground_height(data,px,py)-.025),
                          (sc,sc,sc),(0,0,rng.random()*math.tau)))
    shapes=collection(scene.collection,"Relief dan vegetasi kecil")
    # Keep prototype originals outside the render scene. Object Info holds the ID reference.
    place_instances(shapes,"Batu lereng",rocks,rock_sites)
    place_instances(shapes,"Rumpun rumput",grasses,herbs)

    trees=bpy.data.collections["Rumpun hutan | Spruce dan Black Alder"]
    existing=list(trees.objects)
    taken=set()
    def cell(x,y):
        return (math.floor(x/5),math.floor(y/5))
    for obj in existing:
        taken.add(cell(*obj.location.xy))
    extra=0
    for i in range(0,len(existing),2):
        src=existing[i]
        for _ in range(5):
            x=src.location.x+rng.gauss(0,18)
            y=src.location.y+rng.gauss(0,16)
            if not all(clear(k*x,k*y,9) and weights(k*x,k*y)[3]<.09 and weights(k*x,k*y)[0]<.42
                       and math.hypot(*dz(k*x,k*y))<.18 and cell(k*x,k*y) not in taken for k in (-1,1)):
                continue
            scale=rng.uniform(.34,.90)
            for k in (1,-1):
                obj=src.copy()
                obj.location=(k*x,k*y,ground_height(data,k*x,k*y)-.10)
                obj.scale=(scale,)*3
                obj.rotation_euler[2]+=rng.random()*math.tau
                trees.objects.link(obj)
                taken.add(cell(k*x,k*y))
                extra+=1
            break
    return {"pohon":len(existing)+extra,"bongkah_dan_kerikil":sum(map(len,rock_sites)),
            "rumpun_rumput_3d":sum(map(len,herbs))}


def main():
    bpy.ops.wm.open_mainfile(filepath=str(OUTPUT/"puncak-hijau-hutan.blend"))
    scene=bpy.context.scene
    surface(bpy.data.materials["Rumput, jalan tanah, dan batu | Puncak Hijau"])
    data=json.loads((MAP/"Map.json").read_text())
    stats=populate(data,scene)
    studio=bpy.data.collections["Kamera dan pencahayaan"]
    hero=make_camera(studio,"06 | Pendekatan barat",(-192,-65,5),192,52,-28)
    hill=make_camera(studio,"07 | Lereng dan jalur tengah",(-24,24,8),306,48,-31)
    detail=make_camera(studio,"08 | Ford tengah dan bekas roda",(-226,-60,3),44,38,-26)
    top=make_camera(studio,"09 | Seluruh peta dari atas",(0,0,4),1060,90)
    sun=bpy.data.objects["Matahari hangat"]
    sun.rotation_euler=Vector((.59,.56,-.66)).to_track_quat("-Z","Y").to_euler()
    sun.data.energy=3.05
    sun.data.angle=math.radians(2.4)
    scene.world.node_tree.nodes["Background"].inputs["Strength"].default_value=.52
    scene.view_settings.look="AgX - Medium High Contrast"
    scene.view_settings.exposure=.18
    scene.render.resolution_percentage=100
    scene.cycles.samples=24
    scene.cycles.use_denoising=True
    scene.camera=hero
    scene.render.resolution_x=2560
    scene.render.resolution_y=1440
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type=="VIEW_3D":
                view=area.spaces.active
                view.clip_end=4000
                view.region_3d.view_location=(-192,-65,5)
                view.region_3d.view_distance=185
                view.region_3d.view_rotation=hero.rotation_euler.to_quaternion()
                view.region_3d.view_perspective="CAMERA"
                view.region_3d.view_camera_zoom=12
    bpy.data.orphans_purge(do_recursive=True)
    bpy.ops.file.pack_all()
    scene.render.filepath="//puncak-hijau-rts.png"
    bpy.context.preferences.filepaths.save_version=0
    bpy.ops.wm.save_as_mainfile(filepath=str(DEST/"puncak-hijau-dataran.blend"))
    (DEST/"sebaran.json").write_text(json.dumps(stats,indent=2))
    print("Sebaran:",stats,flush=True)
    for cam,suffix,w,h in ((hero,"rts",2560,1440),(top,"atas",2160,2160),
                          (hill,"bukit",2560,1440),(detail,"permukaan",2560,1440)):
        scene.camera=cam
        scene.render.resolution_x,scene.render.resolution_y=w,h
        scene.render.filepath=str(DEST/f"puncak-hijau-{suffix}.png")
        bpy.ops.render.render(write_still=True)


if __name__=="__main__":
    main()

