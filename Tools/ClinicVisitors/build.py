"""From project root run blender -b --factory-startup -P Tools/ClinicVisitors/build.py.

Dimensions in metres, relative to the common Head joint. Material names map
to existing URP materials through the FBX importers. Keep the .meta files.
"""
import math
from math import cos, sin, pi, tau
from pathlib import Path
from random import Random

import bpy

ROOT = Path("Assets/1_Core/Art/Visitors").resolve()
bpy.ops.wm.read_factory_settings(use_empty=True)


def paint(ob, name):
    ob.data.materials.append(bpy.data.materials.get(name) or bpy.data.materials.new(name))
    for face in ob.data.polygons:
        face.use_smooth = True


def oval(material, location, size, rotation=(0, 0, 0), detail=20):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=detail, ring_count=detail // 2, location=location)
    ob = bpy.context.object
    ob.rotation_euler = rotation
    ob.scale = size
    paint(ob, material)


def piping(material, points, width, loop=False):
    path = bpy.data.curves.new("Trim", "CURVE")
    path.dimensions = '3D'
    path.bevel_depth = width
    path.bevel_resolution = 1
    path.use_fill_caps = True
    spline = path.splines.new("POLY")
    spline.points.add(len(points) - 1)
    for p, pt in zip(spline.points, points):
        p.co = (*pt, 1)
    spline.use_cyclic_u = loop
    ob = bpy.data.objects.new(path.name, path)
    bpy.context.collection.objects.link(ob)
    bpy.context.view_layer.objects.active = ob
    ob.select_set(True)
    bpy.ops.object.convert(target="MESH")
    paint(ob, material)


def loop(fn, count=40):
    return [fn(tau * i / count) for i in range(count)]


def spectacles(style, color):
    power = .52 if style == 'square' else .88
    rim = .003 if style != 'round' else .00165

    def contour(v):
        return math.copysign(abs(v) ** power, v)

    for side in (-1, 1):
        def pt(t):
            x = .0345 + .0285 * contour(cos(t))
            z = .068 + (.019 if style == 'square' else .024) * contour(sin(t))
            if style == 'cat':
                z += (x - .0345) * .17 + .005 * max(0, sin(2*t))
            return (side*x, -.129 + 2*x*x, z)
        piping(color, loop(pt), rim, True)
        piping(color, [(side*.061, -.121, .075), (side*.072, -.118, .076),
                       (side*.088, -.023, .08), (side*.089, .018, .08),
                       (side*.084, .035, .06)], rim)
        oval('Gold', (side*.067, -.122, .075), (.0028, .002, .002), detail=10)
    piping(color, [(.009*cos(i*pi/16), -.13, .076+.007*sin(i*pi/16)) for i in range(17)], rim)


def hat(knit):
    wool = 'Slate' if knit else 'Terracotta'
    oval(wool, (0, .014, .147), (.104, .137, .104), detail=32)
    for i in range(8 if not knit else 36):
        a = tau*i/(8 if not knit else 36)
        piping(wool, [(.104*cos(a)*cos(t/10), .014+.137*sin(a)*cos(t/10), .147+.104*sin(t/10))
                      for t in range(-3, 16)], .0017)
    for i in range(6 if knit else 3):
        piping(wool, loop(lambda a: (.102*cos(a), .014+.142*sin(a), .114+.006*i+.014*sin(a))), .008 if knit else .006, True)
    if knit:
        for i in range(64):
            a = tau*i/64
            piping(wool, [(.109*cos(a), .014+.149*sin(a), z+.014*sin(a)) for z in (.114, .144)], .002)
        oval('Leather', (.062, -.111, .117), (.016, .004, .014), (0, 0, .68))
    else:
        oval(wool, (0, -.118, .1), (.093, .072, .006), (.095, 0, 0), 36)
        oval(wool, (0, .014, .25), (.01, .01, .006))
        oval('Oat', (0, -.122, .166), (.023, .004, .023), (-.2, 0, 0))
        piping(wool, [(-.011, -.126, .155), (0, -.127, .18), (.011, -.126, .155)], .003)


def band():
    for i in range(-2, 3):
        piping('Gold' if abs(i) == 2 else 'Peacock', [(.104*cos(t/16), -.022+i*.005, .096+.116*sin(t/16))
                                                     for t in range(-3, 55)], .0037, False)


def earrings():
    for side in (-1, 1):
        oval('Gold', (.09*side, -.007, .032), (.007, .006, .007))
        piping('Gold', loop(lambda t: (side*(.096+.014*cos(t)), -.009+.009*cos(t), .008+.023*sin(t))), .0023, True)


def bun():
    oval('Pewter', (0, .033, .148), (.101, .126, .084), detail=28)
    oval('Pewter', (0, .094, .102), (.091, .072, .095))
    oval('Pewter', (.015, .136, .19), (.065, .073, .061))
    for side in (-1, 1):
        oval('Pewter', (side*.08, .02, .123), (.021, .085, .062), (-.45, 0, 0))
        for i in range(6):
            oval('Silver' if i == 1 else 'Pewter',
                 (side*(.039 + .005*i), -.064+.012*i, .175-.003*i),
                 (.06, .054, .025), (.4, side*(.48+.078*i), side*.16))
        for i in range(4):
            oval('Pewter', (side*(.086-.002*i), -.03+.018*i, .097), (.01, .02, .039), (-.5, 0, 0))
        oval('Pearl', (.09*side, -.006, .03), (.008, .008, .008))


def curls():
    rng = Random(92)
    oval('Chestnut', (0, .027, .141), (.101, .13, .087))
    for i, count in enumerate((22, 19, 14, 9, 4)):
        for j in range(count):
            a = (j+i*.5)*tau/count
            r = cos(.32*i)
            s = rng.uniform(.017, .028)
            x, y = .092*r*cos(a), .024+.12*r*sin(a)
            z = .144+.077*sin(.32*i)+rng.uniform(-.013, .01)
            oval('Chestnut' if rng.random() < .78 else 'Umber', (x, y, z),
                 (s, s*1.21, s), (0, .3, a), 12)
            if i == 0 and y > -.04:
                oval('Chestnut', (x, y, .092), (s*.74, s, s), detail=12)


def export(name, build, *args):
    bpy.ops.object.select_all(action='SELECT')
    bpy.ops.object.delete()
    build(*args)
    bpy.ops.object.select_all(action='SELECT')
    bpy.ops.object.join()
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    model = bpy.context.object
    model.name = model.data.name = Path(name).name
    for key, xyz in [('PivotUp', (0, 0, .1)), ('PivotFront', (0, -.1, 0))]:
        bpy.ops.object.empty_add(location=xyz)
        bpy.context.object.name = key
    dest = ROOT / (name + ".fbx")
    dest.parent.mkdir(parents=True, exist_ok=True)
    print(name, len(model.data.loop_triangles), [m.name for m in model.data.materials])
    bpy.ops.export_scene.fbx(filepath=str(dest), object_types={'MESH', 'EMPTY'},
                             apply_scale_options='FBX_SCALE_UNITS', axis_forward='-Z', axis_up='Y',
                             bake_space_transform=True, use_triangles=True, bake_anim=False)


export("Eyewear/Wire", spectacles, 'round', 'Brass')
export("Eyewear/Readers", spectacles, 'square', 'Ebony')
export("Eyewear/CatEye", spectacles, 'cat', 'Bordeaux')
export("Headwear/HarborCap", hat, False)
export("Headwear/RibbedBeanie", hat, True)
export("Headwear/AliceBand", band)
export("Jewelry/Hoops", earrings)
export("Hair/Chignon", bun)
export("Hair/Curls", curls)
