"""Build desk assets with Blender 4.3 in background mode."""

import sys
from pathlib import Path

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
from functools import partial

import bpy
import desk
import field
import gifts
import unity
from geometry import MODELS, finish

MODELS_BY_NAME = {
    "Coffee": desk.coffee,
    "Floppy525": desk.floppy5,
    "Floppy35": desk.floppy3,
    "NewspaperRoll": desk.roll,
    "NewspaperOpen": desk.newspaper,
    "PaperBoat": gifts.boat,
    "Mitten": gifts.mitten,
    "Tickets": gifts.tickets,
    "Coaster": gifts.coaster,
    "Recipe": gifts.recipe,
    "Notebook": gifts.notebook,
    "CardSleeve": gifts.sleeve,
    "StretchLaces": gifts.laces,
    "HandWarmer": gifts.warmer,
    "LunchBox": gifts.lunch,
    "Pass": field.badge,
    "BrassKey": partial(field.key, True),
    "SteelKey": partial(field.key, False),
    **{
        shape: partial(field.driver, shape)
        for shape in ("DriverHandle", "FlatBit", "CrossBit", "FlatDriver", "CrossDriver")
    },
}


def export(name, model):
    model()
    objects = finish()
    path = MODELS / (name + ".fbx")
    names = {obj.active_material.name for obj in objects}
    count = sum(len(o.data.loop_triangles) for o in objects)
    print(f"{name}  {count} triangles  {len(objects)} renderers")
    # A physical reference frame independent of the FBX importer's axis/unit settings.
    for marker, p in [("PivotUp", (0, 0, 0.1)), ("PivotBack", (0, 0.1, 0))]:
        obj = bpy.data.objects.new(marker, None)
        bpy.context.collection.objects.link(obj)
        obj.location = p
        objects.append(obj)
    for obj in objects:
        obj.select_set(True)
    bpy.context.view_layer.update()
    bpy.ops.export_scene.fbx(
        filepath=str(path),
        use_selection=True,
        object_types={"MESH", "EMPTY"},
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_UNITS",
        axis_forward="-Z",
        axis_up="Y",
        bake_space_transform=True,
        use_triangles=True,
        bake_anim=False,
        add_leaf_bones=False,
        path_mode="STRIP",
    )
    unity.importer(path, names)
    for obj in objects:
        mesh = obj.data
        bpy.data.objects.remove(obj, do_unlink=True)
        if mesh is not None:
            bpy.data.meshes.remove(mesh)


if __name__ == "__main__":
    bpy.ops.wm.read_factory_settings(use_empty=True)
    unity.setup()
    for name, model in MODELS_BY_NAME.items():
        export(name, model)
