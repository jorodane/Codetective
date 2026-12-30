"""Create a portable Blender collection from the game files, without game-specific label text."""

import sys
from pathlib import Path

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
from math import pi

import bpy
from build import MODELS_BY_NAME
from mathutils import Euler, Vector
from verify import load

out = Path(sys.argv[sys.argv.index("--") + 1]).resolve()
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.unit_settings.system = "METRIC"
scene.unit_settings.length_unit = "MILLIMETERS"
scene.view_settings.view_transform = "AgX"
scene.view_settings.look = "AgX - Medium High Contrast"
scene.world = bpy.data.worlds.new("Workspace")
scene.world.color = (0.3, 0.34, 0.39)

sets = {
    "01   Desk": [
        ("Coffee", -283, 194),
        ("NewspaperRoll", -37, 198),
        ("Floppy525", 211, 186),
        ("Floppy35", 353, 192),
    ],
    "02   Supplies": [
        ("LunchBox", -297, 25),
        ("Notebook", -124, 25),
        ("CardSleeve", 27, 25),
        ("StretchLaces", 163, 25),
        ("HandWarmer", 304, 25),
    ],
    "03   Field equipment": [
        ("BrassKey", -310, -77),
        ("SteelKey", -310, -137),
        ("Pass", -169, -112),
        ("FlatDriver", 12, -79),
        ("CrossDriver", 12, -146),
        ("DriverHandle", 186, -110),
        ("FlatBit", 310, -79),
        ("CrossBit", 310, -139),
    ],
    "04   Stationery": [
        ("PaperBoat", -316, -278),
        ("Mitten", -166, -281),
        ("Tickets", -9, -280),
        ("Coaster", 150, -280),
        ("Recipe", 319, -280),
    ],
    "05   Open daily, reverse": [("NewspaperOpen", 0, 480)],
}
assert sorted(MODELS_BY_NAME) == sorted(k for group in sets.values() for k, x, y in group)
for title, group in sets.items():
    collection = bpy.data.collections.new(title)
    scene.collection.children.link(collection)
    for name, x, y in group:
        parts = load(name)
        pivot = bpy.data.objects.new(name, None)
        collection.objects.link(pivot)
        pivot.empty_display_size = 0.015
        for obj in parts:
            for old in list(obj.users_collection):
                old.objects.unlink(obj)
            collection.objects.link(obj)
            obj.parent = pivot
        if name == "NewspaperOpen":
            pivot.rotation_euler = (0, pi, 0)
        bpy.context.view_layer.update()
        z = min((o.matrix_world @ Vector(c)).z for o in parts for c in o.bound_box)
        pivot.location = (x * 0.001, y * 0.001, -z)
bpy.ops.object.select_all(action="DESELECT")
for screen in bpy.data.screens:
    for area in screen.areas:
        if area.type != "VIEW_3D":
            continue
        space = area.spaces.active
        space.clip_start = 0.0005
        space.clip_end = 100
        space.overlay.show_overlays = False
        space.shading.type = "MATERIAL"
        space.shading.studiolight_rotate_z = 0.42
        space.shading.studiolight_background_alpha = 0
        region = space.region_3d
        region.view_rotation = Euler((0.35, 0, 0)).to_quaternion()
        region.view_location = (0, 0.13, 0.02)
        region.view_distance = 1.33
        region.view_perspective = "ORTHO"
for image in list(bpy.data.images):
    if image.users == 0:
        bpy.data.images.remove(image)
    elif image.source == "FILE":
        image.pack()
        image.filepath = "//Textures/" + Path(image.filepath).name
bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.save_as_mainfile(filepath=str(out), compress=True, relative_remap=False)
