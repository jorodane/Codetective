"""Audit the Unity hand-off by reimporting the exported FBXs."""

import sys
from pathlib import Path

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
import bpy
import unity
from build import MODELS_BY_NAME
from geometry import MODELS, TEXTURES, surface
from mathutils import Vector
from surfaces import PALETTE


def check_meta(file):
    info = file.with_name(file.name + ".meta").read_text()
    assert "guid: " + unity.uid(file) + "\n" in info, file
    return info


def check_materials():
    for key, spec in PALETTE.items():
        mat = unity.MATERIALS / (key + ".mat")
        check_meta(mat)
        data = mat.read_text()
        for filename in spec[3:5]:
            path = TEXTURES / (filename + ".png")
            assert path.is_file() and unity.uid(path) in data, (key, filename)
            info = check_meta(path)
            if filename.endswith("N"):
                assert "_NORMALMAP" in data and "textureType: 1" in info and "sRGBTexture: 0" in info
        if key == "Vinyl":
            assert "_SURFACE_TYPE_TRANSPARENT" in data and "_ZWrite: 0" in data


def load(name):
    file = MODELS / (name + ".fbx")
    meta = check_meta(file)
    bpy.ops.object.select_all(action="DESELECT")
    bpy.ops.import_scene.fbx(filepath=str(file), use_anim=False, use_image_search=False)
    objects = list(bpy.context.selected_objects)
    up, back = [next(o for o in objects if o.name.startswith(k)) for k in ("PivotUp", "PivotBack")]
    assert (up.location - Vector((0, 0, 0.1))).length < 0.0001 and (
        back.location - Vector((0, 0.1, 0))
    ).length < 0.0001, (name, up.location, back.location)
    meshes = [o for o in objects if o.type == "MESH"]
    for obj in meshes:
        mesh = obj.data
        assert mesh.uv_layers.active and mesh.polygons and mesh.vertices
        assert not mesh.validate(verbose=False), obj.name
        assert len(mesh.materials) == 1
        key = mesh.materials[0].name.split(".")[0]
        assert key in PALETTE, key
        assert "name: " + key + "\n" in meta and unity.uid(unity.MATERIALS / (key + ".mat")) in meta
        imported = mesh.materials[0]
        imported.name = key + ".Imported"
        mesh.materials.clear()
        mesh.materials.append(surface(key))
        if not imported.users:
            bpy.data.materials.remove(imported)
    for obj in (up, back):
        bpy.data.objects.remove(obj, do_unlink=True)
    bounds = [o.matrix_world @ Vector(corner) for o in meshes for corner in o.bound_box]
    dims = [(max(axis) - min(axis)) * 1000 for axis in zip(*bounds)]
    print("Checked", name, " ".join("%.2f" % dim for dim in dims), "mm")
    assert 0.01 < min(dims) < 100 and 40 < max(dims) < 525
    return meshes


if __name__ == "__main__":
    bpy.ops.wm.read_factory_settings(use_empty=True)
    check_materials()
    for name in MODELS_BY_NAME:
        load(name)
