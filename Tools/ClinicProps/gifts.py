"""The five gifts offered to visitors. Markings with story text stay on Unity canvases."""

from math import cos, pi, sin

from geometry import TAU, box, circle, disk, lathe, plate, ring, rotated, rounded, tube
from mathutils import Vector


def outline(mat, x, y, z, w, h, radius, gauge):
    tube(mat, [(a, b, z) for a, b in rounded(x, y, w, h, radius, 8)], gauge, 6, True)


def notebook():
    # A pair of inset hard covers, perforated endpapers and continuous wire loops.
    holes = [circle(-52, 11 * i, 1.95, 16) for i in range(-3, 4)]
    for s in (-1, 1):
        plate("Navy", rounded(0, 0, 121, 83, 4), 4.93 * s, 1.09, holes)
        outline("Navy", 0, 0, 4.95 * s, 120.2, 82.2, 3.6, 0.54)
        outline("Signal", 0, 0, 5.48 * s, 115, 77, 2.7, 0.16)
        box("Leather", -46, 0, 5.47 * s, 0.63, 80, 0.14, 0.18)
        for i in range(-3, 4):
            ring("Brass", -52, i * 11, s * 5.47, 2.02, 0.25)
    plate("Stock", rounded(1.4, 0, 115, 81, 2), 0, 8.8, holes)
    for i in range(8):
        z = i * 1.03 - 3.6
        outline("Page" if i % 3 else "Edge", 1.4, 0, z, 114.9, 81, 2, 0.16)
    path = []
    for i in range(7 * 36 + 1):
        a = TAU * i / 36
        path.append((-58 + 6.5 * cos(a), -33 + i * 11 / 36 - 1.4 * sin(a), 8 * sin(a)))
    # Return the end inside the last spine hole.
    tube("Steel", path[: 6 * 36 + 19], 0.83, 8, False, (0, 1, 0))
    box("Ochre", 0, 14, 5.64, 67, 22, 0.31, 1.5, 0.1)
    outline("Navy", 0, 14, 5.81, 64, 19, 1.2, 0.25)
    for z in (-5.7, 5.7):
        box("Cord", 47, 0, z, 6, 83.7, 0.65, 0.3, 0.2)
        for dx in (-2.3, 2.3):
            box("Linen", 47 + dx, 0, z * 1.06, 0.25, 83.7, 0.09, 0.08)
    for y in (-41.7, 41.7):
        box("Cord", 47, y, 0, 6, 11.6, 0.68, 0.28, 0.23, rotated("X", pi / 2))
    for i in range(3):
        box("Linen", i * 3 - 3, -31, -5.52, 1.5, 4 + 3 * (i == 1), 0.14, 0.5)


def sleeve():
    # A real window through both sides, with a thin separately shaded clear panel.
    outer = rounded(0, 0, 103, 69, 6.8, 9)
    window = rounded(0, 0, 88, 51, 4.2, 8)
    for s in (-1, 1):
        plate("Leather", outer, 0.9 * s, 1.34, [window])
        outline("Pine", 0, 0, 1.36 * s, 102.2, 68.2, 6.45, 0.52)
        outline("Pine", 0, 0, 1.56 * s, 88.9, 52, 4.5, 0.43)
        for y in (-31, 31):
            for i in range(-12, 13):
                box("Linen", i * 3.7, y, s * 1.58, 2.5, 0.42, 0.14, 0.15)
        for x in (-48, 48):
            for i in range(-7, 8):
                box("Linen", x, i * 3.7, s * 1.58, 0.42, 2.5, 0.14, 0.15)
        for x in (-46, 46):
            disk("Brass", x, -28, s * 1.64, 1.64, 0.38, 0.13, n=20)
            disk("Satin", x, -28, s * 1.85, 0.75, 0.1, n=14)
    plate("Pine", outer, 0, 0.5, [window])
    box("Vinyl", 0, 0, 0, 91, 54, 0.52, 4, 0.17)
    for i in range(3):
        box("Brass", -3 + i * 3, 28.1, 1.65, 1, 2.8, 0.15, 0.32, rotation=rotated("Z", -0.45))


def laces():
    for sign in (-1, 1):
        x = 28 * sign
        # Curved cord disappearing into the side of each spring clasp.
        path = []
        for i in range(99):
            a = pi * 0.5 + (i / 98 - 0.5) * 5.51
            path.append((x + 20 * cos(a) * (1 + 0.09 * sin(3 * a)), 38 * sin(a), 1.72 * cos(a * 3)))
        tube("Cord", path, 2.96, 12)
        # Intermittent woven-in flecks, following the local tangent on both sides.
        for i in range(2, 97, 3):
            u = Vector(path[i])
            tangent = (Vector(path[i + 1]) - Vector(path[i - 1])).normalized()
            side = tangent.cross(Vector((0, 0, 1))).normalized()
            for s in (1, -1):
                p = u + Vector((0, 0, s * 2.87))
                v = tangent * 0.75 + side * (0.64 * s)
                tube("Linen", [p - v, p, p + v], 0.25, 5)
        box("Carbon", x, -36, 0, 27, 17, 13, 6, 3.6)
        for dx in (-9, 9):
            for i in range(-1, 2):
                box("Satin", x + dx, -36 + 2 * i, 6.45, 4, 0.65, 0.53, 0.28, 0.21)
        disk("Black", x, -36, 6.35, 7.4, 1, 0.4, ry=0.78)
        disk("Ochre", x, -36, 7.5, 6.7, 2.5, 0.82, ry=0.71)
        for i in range(-2, 3):
            box("Brass", x + i * 1.9, -36, 8.69, 0.67, 6 - abs(i), 0.48, 0.27, 0.18)
        for dx in (-8, 8):
            disk("Satin", x + dx, -36, -6.38, 2, 0.58, 0.21, n=20)
            box("Black", x + dx, -36, -6.72, 2.5, 0.54, 0.11, 0.13)


def warmer():
    lathe(
        "EdgeAmber", [(48, -1.54), (53, -1.35), (54, -0.7), (54, 0.7), (53, 1.35), (48, 1.54)], ry=0.695, n=96
    )
    lathe(
        "Gel",
        [
            (23, -7),
            (35, -6.75),
            (41, -6),
            (46, -4.3),
            (49, -1.36),
            (49, 1.36),
            (46, 4.3),
            (41, 6),
            (35, 6.75),
            (23, 7),
        ],
        ry=0.68,
        n=96,
    )
    for side in (-1, 1):
        ring("Vermilion", 0, 0, 1.36 * side, 52, 0.27, 36)
        for i in range(56):
            a = i * TAU / 56
            box(
                "Ochre",
                50.5 * cos(a),
                34.7 * sin(a),
                1.46 * side,
                1.7,
                0.61,
                0.19,
                0.22,
                rotation=rotated("Z", a),
            )
        disk("Steel", 26, 0, side * 6.9, 11.97, 1.9, 0.66, n=48)
        ring("Satin", 26, 0, side * 7.86, 10.1, 0.24)
        for s in (-1, 1):
            box("Satin", 26, 2 * s, side * 7.84, 16, 0.83, 0.19, 0.35)
        for i in range(4):
            x = -9 + i * 3
            tube("Ivory", [(x + 0.88 * sin(j * 0.6), j * 0.65 - 21, side * 6.99) for j in range(15)], 0.48, 6)


def lunch():
    box("Ivory", 0, 0, -11, 176, 116, 46, 18, 7)
    for z in [-24, -18, 8]:
        box("Sea" if z == 8 else "Ivory", 0, 0, z, 177, 117, 2.25, 18.6, 1)
    box("Black", 0, 0, 12, 178, 118, 2.6, 18, 1)
    box("Sea", 0, 0, 15.48, 180, 120, 5.8, 18, 2.36)
    outline("Brass", 0, 0, 18.33, 167, 108, 13, 0.48)
    box("Ivory", 0, 0, 18.65, 86, 47, 0.73, 12, 0.32)
    outline("Ochre", 0, 0, 19, 82, 43, 10, 0.44)
    # Small sunrise crest sits clear of the live centre label.
    plate("Vermilion", [(8 * cos(i * pi / 24), -14 + 6 * sin(i * pi / 24)) for i in range(25)], 19.06, 0.08)
    for i in range(3):
        box("Sea", 0, -15 - 1.44 * i, 19.06, 28 - i * 7, 0.78, 0.12, 0.3)
    for x in (-1, 1):
        for y in (-39, 39):
            disk("Carbon", 68 * x, y, -34.1, 6, 2, 0.7)
        box("Steel", 88.8 * x, 0, 14, 8.3, 43, 7.6, 3.3, 2.75)
        box("Brass", 90.8 * x, 0, 4.4, 4.7, 33, 19, 2, 0.87)
        disk("Satin", 91 * x, 0, 12.35, 2.75, 39, 0.39, rotation=rotated("X", pi / 2))
        tube(
            "Steel",
            [
                (x * u, y, z)
                for u, y, z in [
                    (90, -18, 12),
                    (93.5, -18, -3),
                    (93.5, -16, -6),
                    (93.5, 16, -6),
                    (93.5, 18, -3),
                    (90, 18, 12),
                ]
            ],
            1.21,
            9,
        )
        for y in (-10, 10):
            disk("Satin", x * 93.1, y, 4.8, 1.76, 0.81, 0.34, n=16, rotation=rotated("Y", pi / 2))
    outline("Ochre", 0, 0, -34, 150, 91, 11, 0.47)


# Additional shapes exposed in the profile inspector. These don't add inventory or story items.
def boat():
    for s in (-1, 1):
        z = s * 0.85
        plate("Stock", [(-51, -5), (0, 44), (51, -5)], z, 0.32)
        plate("Page", [(0, 44), (51, -5), (0, -5)], s * 1.2, 0.34)
        plate("Band", [(-78, 4), (78, 4), (46, -30), (-46, -30)], s * 1.65, 0.56, [circle(-61, -3, 2.8, 20)])
        plate("Stock", [(-77, 4), (77, 4), (-46, -30)], s * 2.01, 0.24, [circle(-61, -3, 2.8, 20)])
        plate("Page", [(-46, -30), (77, 4), (46, -30)], s * 2.01, 0.24)
        plate("Vermilion", [(-53, -23), (53, -23), (50, -26), (-50, -26)], s * 2.18, 0.15)
        ring("Brass", -61, -3, s * 2.21, 3.4, 0.63)
    plate("Page", [(-78, 4), (78, 4), (46, -30), (-46, -30)], 0, 2.91, [circle(-61, -3, 2.8, 20)])
    lathe("Brass", [(2.5, -2.24), (3.18, -2.24), (3.18, 2.24), (2.5, 2.24)], (-61, -3, 0), n=32, loop=True)


def mitten():
    shape = [
        (-32, -41),
        (-32, -29),
        (-46, -6),
        (-50, 5),
        (-50, 12),
        (-47, 17),
        (-42, 19),
        (-37, 17),
        (-32, 11),
    ]
    shape.extend((x, y) for x, y in circle(0, 27, 33, 32)[16::-1])
    shape.extend([(33, -30), (31, -41)])
    plate("Cord", shape, 0, 2.3)
    tube("Cord", [(x, y, 0) for x, y in shape], 1.25, 8, True)
    for s in (-1, 1):
        for i in range(-2, 3):
            x = 11 * i
            tube("Linen", [(x - 3, -18, 1.24 * s), (x, -24, 1.24 * s), (x + 3, -18, 1.24 * s)], 0.8, 5)
        for i in range(-5, 6):
            y = 49 - 0.34 * i * i
            tube("Linen", [(5 * i - 1.6, y, 1.23 * s), (5 * i + 1.6, y - 0.16 * i, 1.23 * s)], 0.64, 5)
    box("Linen", 0, -41, 0, 69, 16, 4.6, 3, 1.7)
    for x in range(-31, 32, 4):
        box("Linen", x, -41, 0, 2, 15, 5.72, 0.97, 0.86)
    tube("Cord", [(18, -46, 0), (15, -52, 0), (15, -60, 0), (19, -72, 0), (18, -80, 0)], 1.56, 8)
    disk("Cord", 18, -80, 0, 4, 5, 1.8, n=24)


def tickets():
    for s in (-1, 1):
        x = s * 41.9
        prof = rounded(x, 0, 83.5, 72, 3)
        plate("Stock", prof, 0, 1.8, [circle(x + 32 * s, y, 1.1, 10) for y in range(-32, 33, 5)])
        for p in (-1, 1):
            box("Sea", x, 20, p * 0.94, 79, 20, 0.09, 0.8)
            box("Ochre", x, 7, p * 0.96, 79, 1.22, 0.11, 0.5)
            box("Vermilion", x, -23, p * 0.95, 79, 1.04, 0.12, 0.4)
            for i in range(33):
                box("Ink", x - 26 + i * 1.63, -29, p * 0.94, 1.3 if i % 3 == 0 else 0.67, 6.55, 0.11)
        for y in range(-32, 33, 4):
            box("Band", s * 0.25, y, 0, 0.65, 1.85, 1.63)


def coaster():
    box("Navy", 0, 0, 0, 101, 101, 5.6, 7, 2.52)
    for i in range(-5, 6):
        y = i * 9.36
        color = "Cord" if abs(i) == 4 else "Linen" if abs(i) == 3 else "Navy"
        box(color, 0, y, 0, 103, 9.26, 6.84, 4.45, 2.97)
        for s in (-1, 1):
            x = s * 50
            path = [
                (x + s * 4.6 * sin(j * pi / 12), y + 4.7 * cos(j * pi / 12), 0.88 * sin(j * pi / 6))
                for j in range(13)
            ]
            tube(color, path, 2.78, 7)
    for s in (-1, 1):
        for x in range(-42, 43, 7):
            for y in [-37.4, 37.4]:
                tube(
                    "Linen", [(x - 2.8, y, 3.48 * s), (x, y + 2.6, 3.48 * s), (x + 2.8, y, 3.48 * s)], 0.54, 6
                )
    tube("Linen", [(53, 27, 0), (61, 30, 0), (65, 27, 0), (63, 23, 0), (52, 22, 0)], 1.9, 7)
    tube("Cord", [(53, 23, -1), (56, 12, -2), (57, -5, -1), (59, -13, -1)], 1.38, 7)
    disk("Cord", 59, -13, -1, 3.75, 4.36, 1.86, n=20)


def recipe():
    for i in range(4):
        box(
            "Stock" if i % 2 else "Page",
            0,
            0,
            (i - 1.5) * 0.48,
            153 - i * 0.4,
            104 - i * 0.47,
            0.47,
            2,
            0.18,
            rotation=rotated("Z", 0.003 * sin(i * 3)),
        )
    for s in (-1, 1):
        outline("Band", 0, 0, s * 0.97, 146, 98, 2, 0.19)
        for y in (-45, 45):
            box("Vermilion", 0, y, s * 1, 146, 1.7, 0.1, 0.42)
            for x in range(-70, 71, 4):
                box("Band", x, y - 2.4, s * 1, 2.5, 0.6, 0.1, 0.27)
        box("Page", 0, 0, s * 1.06, 1.33, 102, 0.23, 0.38)
    disk("Band", 0, -16, 1.21, 21, 0.24, n=48, ry=0.58)
    disk("Stock", 0, -15, 1.34, 18, 0.13, n=48, ry=0.52)
    box("Ochre", -3, -14, 1.49, 12, 9, 0.21, 0.63, rotation=rotated("Z", 0.26))
    for x in (-14, 14):
        ring("Sea", x, -16, 1.46, 1.15, 0.46)
