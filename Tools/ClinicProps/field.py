"""Desk versions of field props. Geometry is shared between a loose bit and an assembled driver."""

from math import cos, pi, sin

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


def badge():
    slot = rounded(0, 26, 20, 4.8, 2.32)
    plate("Ivory", rounded(0, 0, 106, 66, 4.5), 0, 3, [slot])
    plate("Sea", rounded(0, 23, 105.9, 14, 1), 1.55, 0.11, [slot])
    box("Ochre", 0, 15, 1.56, 106, 1.6, 0.14)
    box("Slate", -32, -6, 1.56, 26, 32, 0.13, 2)
    disk("Ivory", -32, -2, 1.67, 5.82, 0.12, ry=1.19)
    plate("Ivory", [(-43, -19), (-41, -13), (-36, -10), (-28, -10), (-23, -13), (-21, -19)], 1.68, 0.11)
    for i in range(3):
        box("Sea", 18, -9 - i * 7, 1.58, 54, 0.75, 0.13)
    box("Black", 0, 14, -1.59, 106, 13, 0.19)
    box("Page", 0, -4, -1.56, 82, 9, 0.12, 1)
    for i in range(34):
        box("Ink", -39 + i * 1.18, -19, -1.59, 1.0 if i % 5 in (0, 1) else 0.37, 10, 0.12)
    for i in (-1, 1):
        box("Sea", 32, -19 + i * 2.94, -1.57, 10, 1.65, 0.13, rotation=rotated("Z", i * 0.72))


def key(brass):
    metal = "Brass" if brass else "Steel"
    color = "Sea" if brass else "Vermilion"
    bow = circle(1, 0, 16.3, 64) if brass else rounded(1, 0, 32, 33, 6)
    plate(metal, bow, 0, 4.85, [circle(-7.5, 0, 3.56)])
    for s in (-1, 1):
        if brass:
            ring("Brass", 1, 0, s * 2.42, 14.7, 0.46)
        else:
            tube("Steel", [(x, y, 2.42 * s) for x, y in rounded(1, 0, 28, 29, 5)], 0.48, 7, True)
        for i in range(3):
            box("Satin", 2 + i * 3.2, 0, 2.44 * s, 1.15, 14 - 4 * abs(i - 1), 0.15, 0.4)
    tip = 64 if brass else 54
    shape = [(13, -4.4), (18, -4.4), (18, -7), (21, -7), (21, -4.4)]
    for i, d in enumerate([4, 1, 3, 2] if brass else [1, 4, 2, 3]):
        x = tip - 30 + 7 * i
        shape.extend([(x, -6), (x + 2.5, d - 5), (x + 4, -6)])
    shape.extend([(tip, 0), (tip - 3.5, 5), (13, 5)])
    plate(metal, shape, 0, 3.56)
    for s in (-1, 1):
        box(metal, (tip + 13) / 2, 3, 2 * s, tip - 19, 2.81, 1.19, 0.63, 0.5)
        box("Satin", (tip + 13) / 2, 0.56, 1.79 * s, tip - 20, 0.61, 0.12, 0.3)
    tag = rounded(-40, 0, 43, 21, 4)
    plate(color, tag, 0, 5.65, [circle(-23, 0, 2.74)])
    for s in (-1, 1):
        ring("Brass", -23, 0, s * 2.83, 3.05, 0.43)
        tube(color, [(x, y, s * 2.81) for x, y in rounded(-40, 0, 40, 18, 3)], 0.46, 6, True)
    tube(
        "Steel",
        [(-15.25 + 8.2 * cos(i * 0.16), -0.8 + i * 0.042, 5.6 * sin(i * 0.16)) for i in range(48)],
        0.81,
        9,
        axis=(0, 1, 0),
    )


def driver(shape):
    bit = shape != "DriverHandle"
    grip = not shape.endswith("Bit")
    joint = 12 if grip and bit else 49 if grip else -41
    rotation = rotated("Y", pi / 2)

    def turn(mat, profile, n=48, loop=False):
        lathe(mat, profile, (joint, 0, 0), rotation, n, loop)

    if grip:
        turn(
            "Walnut",
            [
                (7, -98),
                (11, -97.6),
                (13, -96.7),
                (14.4, -95),
                (15.4, -92),
                (15.8, -87),
                (16, -69),
                (16, -45),
                (15.4, -39),
                (13, -34),
                (11.4, -30),
                (11, -27),
                (11.4, -24),
                (12.5, -22),
                (13, -20.6),
                (13, -18),
                (12, -16),
                (10, -14),
                (9, -11),
            ],
        )
        for x in (-83, -79, -75):
            turn("Ink", [(15.6, x - 0.83), (16.12, x - 0.53), (16.12, x + 0.53), (15.6, x + 0.83)], loop=True)
        for x, r in ((-88, 15.97), (-70, 16.12), (-27, 11.23)):
            turn("Brass", [(r - 0.4, x - 0.51), (r, x - 0.51), (r, x + 0.51), (r - 0.4, x + 0.51)], loop=True)
        turn(
            "Brass",
            [
                (8.5, -14),
                (10, -13.2),
                (10, -11.4),
                (9.8, -10),
                (9.8, -2),
                (9, -0.36),
                (8.6, 0),
                (5.2, 0),
                (5.2, -14),
            ],
            loop=True,
        )
        turn("Satin", [(4.32, -12), (5.46, -12), (5.46, 0.42), (4.32, 0.42)], n=6, loop=True)
        turn("Black", [(5, -11.4), (5, -11)], n=12)
        for i in range(20):
            a = i * TAU / 20
            tube("Brass", [(joint + x, 9.71 * sin(a), 9.71 * cos(a)) for x in (-10, -4)], 0.31, 6)
    if not bit:
        return
    turn("Steel", [(4, -0.2), (4.04, 13), (3.82, 14)], 6)
    turn("Steel", [(3.85, 13), (4, 14.5), (4, 64), (3.86, 67)], 40)
    turn("Satin", [(4, 15), (4.23, 15.45), (4.23, 17.84), (4, 18.2)], loop=True)
    # Tapered blades, not rectangular crossbars.
    cross = shape.startswith("Cross")
    for i in range(2 if cross else 1):
        ps = []
        fs = []
        for x, w, h in [(66, 6, 5), (70, 8, 2.9), (76, 8.8, 1.85), (81, 1.44 if cross else 8.4, 1.08)]:
            if ps:
                fs += bridge(4, len(ps) - 4)
            ps.extend((x + joint, y, z) for y, z in rounded(0, 0, w, h))
        fs.extend([(3, 2, 1, 0), (12, 13, 14, 15)])
        emit("Satin" if cross else "Steel", ps, fs, rotation=rotated("X", i * pi / 2))
