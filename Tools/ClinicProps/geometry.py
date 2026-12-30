"""Blender modelling primitives in mm. +X reads to the right, +Y is the top of a page."""

from math import cos, pi, sin
from pathlib import Path

import bpy
from mathutils import Matrix, Vector, geometry
from surfaces import PALETTE

BASE = Path(__file__).resolve().parents[2] / "Assets/1_Core"
TEXTURES = BASE / "Art/ClinicProps/Textures"
MODELS = BASE / "Resources/ClinicProps"
TAU = pi * 2
parts = {}
materials = {}
group = ""


def linear(color):
    return [((int(color[i : i + 2], 16) / 255 + 0.055) / 1.055) ** 2.4 for i in (0, 2, 4)]


def surface(name):
    if name in materials:
        return materials[name]
    spec = PALETTE[name]
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    link = mat.node_tree.links.new
    bsdf = nodes.get("Principled BSDF")

    def texture(file, normal=False):
        pic = nodes.new("ShaderNodeTexImage")
        pic.image = bpy.data.images.load(str(TEXTURES / (file + ".png")), check_existing=True)
        if normal:
            pic.image.colorspace_settings.name = "Non-Color"
        return pic.outputs[0]

    mat.diffuse_color = (*linear(spec[0]), 1)
    if name == "Vinyl":
        bsdf.inputs["Alpha"].default_value = 0.23
    mix = nodes.new("ShaderNodeMixRGB")
    mix.blend_type = "MULTIPLY"
    mix.inputs[0].default_value = 1
    mix.inputs[1].default_value = mat.diffuse_color
    link(texture(spec[3]), mix.inputs[2])
    link(mix.outputs[0], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 1 - spec[1]
    bsdf.inputs["Metallic"].default_value = spec[2]
    if len(spec) > 4:
        normal = nodes.new("ShaderNodeNormalMap")
        normal.inputs["Strength"].default_value = spec[5]
        link(texture(spec[4], True), normal.inputs["Color"])
        link(normal.outputs[0], bsdf.inputs["Normal"])
    materials[name] = mat
    return mat


def emit(mat, points, faces, uv=None, rotation=None, center=(0, 0, 0)):
    vs, fs, tex = parts.setdefault((group, mat), ([], [], []))
    offset = len(vs)
    ps = [(rotation @ Vector(p) if rotation else Vector(p)) + Vector(center) for p in points]
    vs.extend(ps)
    tile = {
        "Stock": 105,
        "Page": 150,
        "Edge": 92,
        "Navy": 49,
        "Cord": 14,
        "Walnut": 73,
        "Leather": 21,
        "Gel": 62,
    }.get(mat, 38)
    for face in faces:
        fs.append(tuple(offset + i for i in face))
        if uv is not None:
            tex.extend(uv[i] for i in face)
        else:
            # Orthogonal surface projection at consistent physical texel density.
            a, b, c = (ps[i] for i in face[:3])
            n = (b - a).cross(c - a)
            k = max(range(3), key=lambda i: abs(n[i]))
            u, v = [i for i in range(3) if i != k]
            tex.extend((ps[i][u] / tile, ps[i][v] / tile) for i in face)


def circle(x, y, r, n=32, ry=None):
    return [(x + r * cos(i * TAU / n), y + (ry or r) * sin(i * TAU / n)) for i in range(n)]


def rounded(x, y, w, h, r=0, n=5):
    if not r:
        return [(x - w / 2, y - h / 2), (x + w / 2, y - h / 2), (x + w / 2, y + h / 2), (x - w / 2, y + h / 2)]
    r = min(w / 2 - 0.0001, h / 2 - 0.0001, r)
    points = []
    for i, (dx, dy) in enumerate(((1, 1), (-1, 1), (-1, -1), (1, -1))):
        for j in range(n + 1):
            a = (i + j / n) * pi / 2
            points.append((x + (w / 2 - r) * dx + r * cos(a), y + (h / 2 - r) * dy + r * sin(a)))
    return points


def bridge(n, a=0, b=None, closed=True):
    if b is None:
        b = a + n
    return [(a + i, a + (i + 1) % n, b + (i + 1) % n, b + i) for i in range(n if closed else n - 1)]


def plate(mat, profile, z, h, holes=(), rotation=None, center=(0, 0, 0)):
    # Triangulate the two caps around real perforations. Side walls are joined at the rim.
    def oriented(ring, outer):
        area = sum(x * v - y * u for (x, y), (u, v) in zip(ring, ring[1:] + ring[:1]))
        return ring if (area > 0) == outer else ring[::-1]

    paths = [oriented(profile, True)] + [oriented(loop, False) for loop in holes]
    xy = [point for path in paths for point in path]
    n = len(xy)
    ps = [(x, y, height) for height in (z - h / 2, z + h / 2) for x, y in xy]
    fs = []
    if holes:
        caps = geometry.tessellate_polygon([[Vector((x, y, 0)) for x, y in ring] for ring in paths])
        for i, j, k in caps:
            (x, y), (a, b), (c, d) = xy[i], xy[j], xy[k]
            if (a - x) * (d - y) < (b - y) * (c - x):
                j, k = k, j
            fs.extend([(k, j, i), (i + n, j + n, k + n)])
    else:
        fs = [tuple(reversed(range(n))), tuple(range(n, n + n))]
    off = 0
    for ring in paths:
        fs += bridge(len(ring), off, off + n)
        off += len(ring)
    emit(mat, ps, fs, rotation=rotation, center=center)


def box(mat, x, y, z, w, d, h, r=0, bevel=0, rotation=None):
    r = min(r, w * 0.499, d * 0.499)
    b = min(bevel, h * 0.48, r * 0.92)
    if b <= 0:
        plate(
            mat,
            rounded(0, 0, w, d, r),
            z if not rotation else 0,
            h,
            rotation=rotation,
            center=(x, y, z if rotation else 0),
        )
        return
    ps = []
    fs = []
    for s in (-1, 1):
        for j in range(4):
            a = (j if s < 0 else 3 - j) * pi / 6
            inset = b * (1 - sin(a))
            loop = rounded(0, 0, w - inset * 2, d - inset * 2, r - inset)
            n = len(loop)
            if ps:
                fs.extend(bridge(n, len(ps) - n))
            ps.extend((u, v, s * (h / 2 - b + b * cos(a))) for u, v in loop)
    fs += [tuple(reversed(range(n))), tuple(range(len(ps) - n, len(ps)))]
    emit(mat, ps, fs, rotation=rotation, center=(x, y, z))


def lathe(mat, profile, center=(0, 0, 0), rotation=None, n=64, loop=False, uvscale=None, ry=1):
    # Profile runs from the underside outwards and up to the inside lip.
    ps = []
    fs = []
    for r, z in profile:
        ring = [(r * cos(i * TAU / n), r * ry * sin(i * TAU / n), z) for i in range(n)]
        if ps:
            fs += bridge(n, len(ps) - n)
        ps.extend(ring)
    if loop:
        fs += bridge(n, len(ps) - n, 0)
    else:
        fs += [tuple(reversed(range(n))), tuple(range(len(ps) - n, len(ps)))]
    uv = None if not uvscale else [(0.48 + x / uvscale, 0.505 + y / uvscale) for x, y, z in ps]
    emit(mat, ps, fs, uv, rotation, center)


def disk(mat, x, y, z, r, h, b=0, n=40, ry=1, rotation=None):
    b = min(b, h * 0.47, r * 0.46)
    p = (
        [(r, -h / 2), (r, h / 2)]
        if not b
        else [
            (r - b, -h / 2),
            (r - 0.28 * b, -h / 2 + 0.28 * b),
            (r, -h / 2 + b),
            (r, h / 2 - b),
            (r - 0.28 * b, h / 2 - 0.28 * b),
            (r - b, h / 2),
        ]
    )
    lathe(mat, p, (x, y, z), rotation, n, ry=ry)


def tube(mat, path, r, steps=10, closed=False, axis=None):
    path = [Vector(v) for v in path]
    ps = []
    fs = []
    uv = []
    up = Vector(axis or (0, 0, 1))
    distance = 0
    for i, p in enumerate(path):
        v = path[(i + 1) % len(path)] if closed or i + 1 < len(path) else p
        u = path[i - 1] if i or closed else p
        t = (v - u).normalized()
        if abs(t.dot(up)) > 0.999:
            up = t.orthogonal()
        left = t.cross(up).normalized()
        up = left.cross(t).normalized()
        if i:
            distance += (p - u).length
        if ps:
            fs.extend(bridge(steps, len(ps) - steps))
        for j in range(steps):
            a = j * TAU / steps
            ps.append(p + (up * cos(a) + left * sin(a)) * r)
            uv.append((distance / (TAU * r), j / steps))
    if closed:
        fs.extend(bridge(steps, len(ps) - steps, 0))
    else:
        fs += [tuple(reversed(range(steps))), tuple(range(len(ps) - steps, len(ps)))]
    emit(mat, ps, fs, uv)


def ring(mat, x, y, z, r, wire, ry=None):
    tube(mat, [(u, v, z) for u, v in circle(x, y, r, 48, ry)], wire, 8, True)


def rotated(axis, angle):
    return Matrix.Rotation(angle, 3, axis)


def finish():
    objects = []
    for (prefix, material), (points, faces, tex) in parts.items():
        mesh = bpy.data.meshes.new(prefix + material)
        mesh.from_pydata([p * 0.001 for p in points], [], faces)
        if mesh.validate(verbose=False):
            raise ValueError("Invalid mesh: " + mesh.name)
        mesh.materials.append(surface(material))
        for p in mesh.polygons:
            p.use_smooth = True
        mesh.set_sharp_from_angle(angle=0.79)
        layer = mesh.uv_layers.new(name="UVMap")
        assert len(layer.data) == len(tex)
        layer.data.foreach_set("uv", [c for pair in tex for c in pair])
        obj = bpy.data.objects.new(mesh.name, mesh)
        bpy.context.collection.objects.link(obj)
        objects.append(obj)
    parts.clear()
    return objects
