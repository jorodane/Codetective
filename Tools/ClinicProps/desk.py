"""Desk objects. Dimensions in millimetres, measured at the original interaction pivots."""

from math import cos, pi, sin, sqrt

import geometry as geo
from geometry import (
    TAU,
    box,
    bridge,
    circle,
    disk,
    emit,
    lathe,
    plate,
    ring,
    rotated,
    rounded,
    tube,
)
from mathutils import Vector
from mathutils.geometry import interpolate_bezier


def coffee():
    # A hollow foot, wheel-thrown rounded lip and separate well on the plate.
    geo.group = "Saucer_"
    lathe(
        "Porcelain",
        [
            (29, 2.8),
            (31, 2.5),
            (31.4, 0.6),
            (32, 0),
            (34, 0),
            (34.8, 0.5),
            (35.3, 2.9),
            (43, 3.6),
            (52, 4.8),
            (62, 7.1),
            (69, 9.6),
            (73, 12.1),
            (73.7, 13.2),
            (73.6, 14.1),
            (73, 14.8),
            (71.6, 15.1),
            (69, 14.6),
            (61, 11.7),
            (54, 9.5),
            (44, 7.2),
            (37, 6.5),
            (34, 6.1),
            (32, 5.1),
            (30, 4.9),
        ],
        n=112,
    )
    ring("Pine", 0, 0, 13.99, 67, 0.78)
    ring("Brass", 0, 0, 12.78, 63.5, 0.31)
    ring("Pine", 0, 0, 6.22, 34, 0.38)
    ring("Pine", 0, 0, 2.72, 14, 0.42)
    geo.group = "Mug_"
    lathe(
        "Porcelain",
        [
            (20.5, 7.7),
            (22, 7.5),
            (22.6, 5.4),
            (23.3, 4.95),
            (25.4, 4.95),
            (26, 5.5),
            (26.8, 7.7),
            (30, 9),
            (32.5, 10.5),
            (34.5, 13.3),
            (35.7, 17),
            (36.2, 21),
            (39.6, 68),
            (40.2, 73.1),
            (40.1, 74.5),
            (39.5, 75.4),
            (38.7, 75.8),
            (37.7, 75.75),
            (36.8, 75.25),
            (36.4, 74.3),
            (36.3, 73),
            (32.3, 22),
            (31.7, 19),
            (30.5, 16.2),
            (28, 14.1),
            (24.5, 13.4),
            (21, 13.3),
        ],
        n=112,
    )
    lathe("Pine", [(39.12, 60), (39.47, 65), (38.9, 65), (38.8, 60)], loop=True, n=112)
    for z, r in [(57.6, 38.98), (67.45, 39.65), (72.9, 40.15)]:
        ring("Brass", 0, 0, z, r, 0.29)
    ring("Pine", 0, 0, 7.58, 11.9, 0.45)
    for i in range(3):
        x = i * 4 - 4
        box("Pine", x, 0, 7.56, 2.3, 9 - abs(x), 0.36, 0.65)
    # Two continuous cubic arcs, with swollen joins into the bowl.
    arc = [(36.5, 0, 57), (67, 0, 70), (68, 0, 43), (56, 0, 33), (51, 0, 28), (42, 0, 21), (34, 0, 22)]
    path = []
    for i in (0, 3):
        path += list(interpolate_bezier(*[Vector(p) for p in arc[i : i + 4]], 24))[int(i > 0) :]
    tube("Porcelain", path, 4.4, 16, axis=(0, 1, 0))
    for x, z in [(37.6, 57), (35.1, 22)]:
        lathe(
            "Porcelain", [(6, -3), (6.6, -1), (6.3, 0), (5.1, 2), (4, 4)], (x, 0, z), rotated("Y", pi / 2), 32
        )
    geo.group = "Tea_"
    lathe(
        "Coffee",
        [(34.4, 59), (35.82, 65), (35.5, 65.4), (35.0, 64.75), (34.5, 64.45), (33.8, 64.4)],
        n=112,
        uvscale=87.0,
    )
    geo.group = ""


def floppy5():
    # Cutouts go through the jacket. The recording surface is visible in both openings.
    profile = rounded(0, 0, 133, 133, 2.2, 6)
    profile.extend([(66.5, 15), (62.8, 15), (62.8, 22), (66.5, 22)])
    slot = rounded(0, -42.2, 12.3, 36.6, 6.1, 9)
    plate("Carbon", profile, 0, 2.62, [circle(0, 0, 19.0, 80), slot, circle(24, 9, 2.75)])
    lathe("Oxide", [(14.65, -0.14), (65, -0.14), (65, 0.14), (14.65, 0.14)], loop=True, n=96)
    lathe("Satin", [(14.55, -0.24), (18.9, -0.24), (18.9, 0.24), (14.55, 0.24)], loop=True, n=96)
    for side in (-1, 1):
        ring("Black", 0, 0, side * 1.32, 20, 0.23)
        ring("Steel", 0, 0, side * 0.23, 15.45, 0.13)
        for i in range(4):
            radius = 33 + 5 * i
            tube("Black", [(x, -sqrt(radius**2 - x**2), side * 0.15) for x in range(-6, 7)], 0.05, 5)
        for x in (-62, 62):
            box("Black", x, 0, side * 1.33, 0.36, 121, 0.14, 0.14)
    for x in (-1, 1):
        box("Carbon", x * 59, 0, -1.4, 5, 116, 0.18, 1)
        for i in range(-3, 4):
            disk("Black", x * 59, 15 * i, -1.51, 0.65, 0.08)
    box("Carbon", 0, 62, -1.4, 114, 6, 0.19, 1)
    box("Stock", 0, 45, 1.41, 114, 32, 0.18, 1.25)
    box("Vermilion", 0, 58.5, 1.53, 113, 3.8, 0.07, 0.25)
    for x in (-52, 50):
        box("Vermilion", x, 42, 1.53, 1.1, 23, 0.06, 0.24)
    for i in range(4):
        box("Page", 43 + i * 2.1, 58.5, 1.59, 1.05, 3.8, 0.03, 0.1, rotation=rotated("Z", -0.42))
    # Insertion triangle and two embossed registration notches.
    plate("Stock", [(-51, -52), (-47, -59), (-43, -52)], 1.38, 0.1)
    for x in (-30, 30):
        box("Black", x, -62, 1.35, 2.5, 7, 0.16, 0.4)


def floppy3():
    bevel = [(-43, -47), (43, -47), (45, -45), (45, 40), (38, 47), (-43, 47), (-45, 45), (-45, -45)]
    holes = [rounded(x, -38, 6.4, 8.4, 0.7) for x in (-39, 39)]
    for s in (-1, 1):
        cuts = holes + [rounded(12, 31, 11.5, 24, 2)]
        if s < 0:
            cuts = cuts + [circle(0, 0, 14, 64)]
        plate("Slate", bevel, s * 1.25, 1.48, cuts)
        for x in (-44, 44):
            box("Black", x, -3, s * 2, 0.29, 74, 0.08, 0.1)
        for i in range(6):
            box("Slate", -33.8, 19 + i * 1.9, s * 2.11, 13, 0.82, 0.24, 0.38, 0.1)
        for x in (-40, 40):
            for y in (4, -29):
                disk("Carbon", x, y, s * 2, 1.25, 0.15)
                disk("Slate", x, y, s * 2.1, 0.85, 0.13)
        # Rolled metal shutter, registration lip and stamped aperture.
        plate("Steel", rounded(0, 31, 47, 31.9, 1.5), s * 2.17, 0.34, [rounded(12, 31, 12, 25, 1)])
        box("Satin", 0, 16.1, 2.36 * s, 43, 0.5, 0.08, 0.2)
        for x in (-20, -18.5, -17):
            box("Satin", x, 20, 2.36 * s, 0.45, 4, 0.08, 0.18)
        box("Black", 0, 13.9, 2.05 * s, 56, 0.82, 0.12, 0.25)
    box("Steel", 0, 46.56, 0, 46.8, 0.87, 4.61, 0.25, 0.15)
    box("Carbon", -39, -36.7, 0, 6.1, 5.6, 4, 0.65)
    plate("Black", bevel, 0, 1.01, holes + [rounded(12, 31, 12, 25, 2), circle(0, 0, 14, 64)])
    disk("Oxide", 0, 0, 0, 43.7, 0.56)
    disk("Carbon", 0, 0, -0.68, 13.8, 0.55)
    plate(
        "Steel",
        circle(0, 0, 12.6, 64),
        -1.68,
        1.22,
        [rounded(0, 0, 4.5, 4.5, 0.45), rounded(0, 8.7, 4.4, 3.4, 0.32)],
    )
    ring("Satin", 0, 0, -2.3, 11.5, 0.09)
    for i in range(6):
        a = i * pi / 3
        disk("Satin", 6.5 * cos(a), 6.5 * sin(a), -2.3, 0.48, 0.11, n=12)
    box("Stock", 0, -16, 2.13, 68, 32, 0.28, 1.5, 0.11)
    box("Signal", 0, -2, 2.32, 67.5, 3.35, 0.1, 0.45)
    box("Stock", 0, -39.5, 2.1, 68, 14.6, 0.21, 0.65)
    for i in range(5):
        box("Signal", -26 + i * 3, -39.5, 2.26, 1.45, 9, 0.07, 0.12, rotation=rotated("Z", -0.41))
    for i in range(2):
        box("Edge", 9, -37 - i * 5, 2.26, 39, 0.32, 0.08, 0.12)
    box("Page", 0, -35, -2.08, 66, 23, 0.16, 1.4)
    for i in range(4):
        box("Edge", 0, -27 - i * 5, -2.2, 58, 0.35, 0.06, 0.08)
    plate("Stock", [(34, 34), (37, 39), (40, 34)], 2.12, 0.13)


def newspaper():
    # Nested leaves with a recessed fold. The interactive ink sits at z = 2.5 mm.
    for i in range(7):
        s = i / 6
        box(
            "Edge" if i in (1, 3, 5) else "Page",
            0,
            0,
            -1.61 + 0.49 * i,
            519.4 - 1.7 * s,
            349.6 - 1.9 * s,
            0.481,
            1.1,
            0.16,
            rotation=rotated("Z", 0.00065 * sin(7 * i)),
        )
    for s in (-1, 1):
        box("Stock", 130.8 * s, 0, 1.85, 257.9, 349, 0.29, 1.2, 0.1)
        box("Page", 1.4 * s, 0, 1.72, 1, 347, 0.42, 0.3, 0.15)
    ps = [(259, -174, -2), (-259, -174, -2), (-259, 174, -2), (259, 174, -2)]
    emit("News", ps, [(0, 1, 2, 3)], [(0, 0), (1, 0), (1, 1), (0, 1)])


def roll():
    # Spiral walls rather than capped cylinders. UVs stay parallel to the masthead.
    loops = 9.1
    steps = round(loops * 64)
    for side in (0, 1):
        ps = []
        fs = []
        uv = []
        for i in range(steps + 1):
            t = i / steps
            r = 8 + 17.45 * t - 0.15 * side
            a = (t - 1) * loops * TAU + 0.58
            for j in range(9):
                x = j / 8
                xx = (x - 0.5) * (278.5 + 1.1 * sin(44 * t))
                radius = r + 0.14 * sin(12 * x + 1.6 * t) + 0.25 * x * x
                ps.append((xx, radius * sin(a), radius * cos(a)))
                uv.append((x, 0.99 + (t - 1) * loops * 0.91))
            if i:
                fs += bridge(9, (i - 1) * 9, closed=False)
        emit("Stock" if side else "News", ps, fs if not side else [f[::-1] for f in fs], uv)
    for x in (-139.5, 139.5):
        # individual visible leaf edges, with gaps between turns
        path = []
        for i in range(steps + 1):
            t = i / steps
            a = (t - 1) * loops * TAU + 0.58
            r = 8 + 17.45 * t
            path.append((x / 139.5 * (139.25 + 0.55 * sin(44 * t)), r * sin(a), r * cos(a)))
        tube("Page", path, 0.21, 4, axis=(1, 0, 0))
    # Binding bands lie flush against the roll.
    for x in (-94, 94):
        lathe(
            "Band",
            [(25.35, -3), (25.92, -3), (25.92, 3), (25.35, 3)],
            (x, 0, 0),
            rotated("Y", pi / 2),
            72,
            loop=True,
        )
        for side in (-1, 1):
            lathe(
                "Vermilion",
                [(25.9, -0.22), (26, -0.22), (26, 0.22), (25.9, 0.22)],
                (x + side * 1.8, 0, 0),
                rotated("Y", pi / 2),
                72,
                loop=True,
            )
