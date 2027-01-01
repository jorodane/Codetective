"""Render the exported game models. Blender -b -P studio.py -- OUTPUT [samples] [width] [shot ...]."""

import sys
from pathlib import Path

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
from math import cos, pi, radians, sin

import bpy
import geometry as geo
from geometry import BASE, surface
from mathutils import Vector
from verify import load

args = sys.argv[sys.argv.index("--") + 1 :]
folder = Path(args[0]).resolve()
folder.mkdir(parents=True, exist_ok=True)
samples = int(args[1]) if len(args) > 1 else 10
width = int(args[2]) if len(args) > 2 else 1650


def setup(frame, angle=53, ratio=1.6):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    geo.materials.clear()
    global scene, font
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = samples
    scene.cycles.use_denoising = False
    scene.cycles.max_bounces = 4
    scene.cycles.sample_clamp_indirect = 2.0
    scene.cycles.use_adaptive_sampling = True
    scene.cycles.adaptive_threshold = 0.038
    scene.render.resolution_x = width
    scene.render.resolution_y = round(width / ratio)
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.look = "AgX - Medium High Contrast"
    scene.world = bpy.data.worlds.new("Room")
    scene.world.color = (0.24, 0.27, 0.34)
    font = bpy.data.fonts.load(str(BASE / "Fonts/NanumGothicCoding-Regular.ttf"))

    def aim(o, p):
        o.location = p
        o.rotation_euler = (-Vector(p)).to_track_quat("-Z", "Y").to_euler()

    bpy.ops.object.camera_add()
    scene.camera = bpy.context.object
    aim(scene.camera, (0, -cos(radians(angle)), sin(radians(angle))))
    scene.camera.data.type = "ORTHO"
    scene.camera.data.ortho_scale = frame * 0.001
    for p, power, size, tint in [
        ((-0.33, -0.10, 0.48), 5, 0.34, (1, 0.83, 0.63)),
        ((0.18, 0.48, 0.35), 4, 0.36, (1, 0.93, 0.8)),
        ((0.48, -0.14, 0.15), 2, 0.27, (0.56, 0.75, 1)),
    ]:
        bpy.ops.object.light_add(type="AREA")
        lamp = bpy.context.object
        aim(lamp, p)
        lamp.data.energy = power
        lamp.data.size = size
        lamp.data.color = tint
    bpy.ops.mesh.primitive_plane_add(size=2)
    table = bpy.context.object
    mat = surface("Leather").copy()
    mat.name = "Studio desk"
    next(n for n in mat.node_tree.nodes if n.type == "MIX_RGB").inputs[1].default_value = (
        0.025,
        0.042,
        0.036,
        1,
    )
    table.data.materials.append(mat)
    for uv in table.data.uv_layers.active.data:
        uv.uv *= 60


def place(name, x, y, a=0, flip=False, ink=None):
    meshes = load(name)
    pivot = bpy.data.objects.new(name, None)
    bpy.context.collection.objects.link(pivot)
    pivot.empty_display_size = 0.01
    for obj in meshes:
        obj.parent = pivot
    if ink:
        for label, u, v, z, pt, color in ink:
            bpy.ops.object.text_add(location=(u * 0.001, v * 0.001, z * 0.001))
            text = bpy.context.object
            text.parent = pivot
            text.data.body = label
            text.data.size = pt * 0.001
            text.data.align_x = "CENTER"
            text.data.align_y = "CENTER"
            text.data.font = font
            text.data.materials.append(surface(color))
    pivot.rotation_euler = (0, pi if flip else 0, radians(a))
    bpy.context.view_layer.update()
    bottom = min((o.matrix_world @ Vector(c)).z for o in meshes for c in o.bound_box)
    pivot.location = (x * 0.001, y * 0.001, 0.00003 - bottom)
    return pivot


def save(name):
    if len(args) > 3 and name not in args[3:]:
        return
    bpy.ops.object.select_all(action="DESELECT")
    scene.render.filepath = str(folder / ("Codetective-" + name + ".png"))
    bpy.ops.render.render(write_still=True)


setup(475, 52)
place("NewspaperRoll", -76, 104, -5)
place("Coffee", 128, 40, -24)
place(
    "Floppy525",
    -128,
    -55,
    10,
    ink=[("A01   /   1.2 MB", 0, 49, 2, 6.9, "Ink"), ("Victor Hale", 0, 39, 2, 8.6, "Ink")],
)
place(
    "Floppy35",
    14,
    -86,
    -8,
    ink=[("B01  /  1.44 MB", 0, -12, 2.7, 5.7, "Ink"), ("ARCHIVE", 0, -23, 2.7, 7, "Ink")],
)
place("Floppy35", 135, -100, 9, True)
save("Desk")

setup(485, 56)
place("LunchBox", -112, 61, 6)
place("HandWarmer", 54, 77, -12)
place("CardSleeve", 119, -33, 9)
place("Notebook", -134, -85, -9, ink=[("MEMO", 0, 14, 6, 10, "Navy")])
place("StretchLaces", -4, -83, -18)
save("Gifts")

setup(407, 64)
place("BrassKey", -106, 87, 5, ink=[("A-17", -42, 0, 3.4, 6, "Ivory")])
place("SteelKey", -95, 28, -7, ink=[("B-02", -42, 0, 3.4, 6, "Ivory")])
place("Pass", -100, -64, -3, ink=[("NIGHT PASS", 18, 3, 2, 7, "Ink")])
place("FlatDriver", 80, 77, 4)
place("CrossDriver", 80, 22, 4)
place("DriverHandle", 45, -54, -8)
place("FlatBit", 138, -72, -8)
place("CrossBit", 138, -48, -8)
save("Field")

setup(296, 40)
place("Coffee", -49, -34, -22)
place("NewspaperRoll", 95, 82, 18)
save("Porcelain")

setup(618, 69, 1.48)
place("NewspaperOpen", 0, 2, -4, True)
save("Press")

setup(543, 59)
place("PaperBoat", -150, 77, 5)
place("Mitten", 0, 78, -7)
place("Tickets", 145, 83, -4, ink=[("ADMIT ONE", x, 20, 1.45, 6.85, "Ivory") for x in (-42, 42)])
place("Coaster", -108, -65, -7)
place("Recipe", 102, -58, 6)
save("Stationery")

setup(332, 34, 1.86)
place("NewspaperRoll", 88, 146, 50)
place("Notebook", -86, -30, -10, True)
place("Floppy35", 65, -59, 14, True)
save("Edges")
