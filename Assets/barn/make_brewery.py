"""Builds the brewery's models and icons: the brew kettle with its mill, the beer barrel, the wort and the bottle.

Writes next to itself:
  brewery.glb       kettle, mash (its liquid), crank, valve, knob, needle, paddle; barrel, cork, tap, taphandle, mallet,
                    airlock, crate; wort (the bucket), beer (a closed bottle), beer-open, stopper, recipe
  icon-<name>.png   512 px icons with a transparent background: wort, beer, brewkettle, beerbarrel, recipe
With --sheet <file.png> also a contact sheet of every model.

Positions are the game's (y up, z to the player who works at the station, metres); the file is mirrored on writing because
glTF is right-handed. Moving parts have their origin on their axis; C# places them (BrewModels.cs holds the same places).

    python -I Assets/barn/make_brewery.py [--sheet out.png]
"""
import argparse
import importlib.util
import io
import json
import math
import os
import random
import struct

import numpy as np
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("make_models", os.path.join(HERE, "make_models.py"))
mm = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(mm)

mm.COLOURS = {
    "oak": [(52, 33, 20), (88, 57, 33), (122, 82, 48), (158, 112, 68)],
    "dark": [(22, 15, 11), (36, 25, 18), (52, 37, 27), (72, 52, 38)],
    "copper": [(84, 40, 24), (138, 70, 42), (182, 98, 60), (224, 140, 92)],
    "brass": [(92, 66, 26), (142, 106, 44), (184, 144, 66), (222, 188, 104)],
    "brick": [(84, 38, 30), (118, 54, 42), (142, 70, 54), (164, 92, 72)],
    "stone": [(66, 62, 58), (94, 90, 84), (122, 117, 109), (152, 146, 136)],
    "iron": [(18, 18, 20), (34, 34, 37), (54, 53, 55), (84, 80, 76)],
    "bottle": [(20, 11, 7), (36, 19, 10), (58, 31, 14), (92, 52, 22)],
    "foam": [(120, 88, 56), (156, 120, 80), (192, 158, 112), (226, 200, 158)],
    "beer": [(9, 6, 7), (18, 11, 10), (32, 19, 14), (54, 32, 20)],
    "rope": [(92, 82, 64), (116, 104, 84), (140, 127, 104), (164, 150, 124)],
    "red": [(74, 16, 14), (120, 26, 22), (158, 38, 30), (196, 62, 48)],
    "white": [(150, 146, 136), (186, 182, 172), (214, 210, 200), (238, 236, 228)],
    "green": [(28, 64, 30), (44, 96, 44), (64, 128, 58), (96, 164, 84)],
    "paper": [(120, 96, 62), (156, 130, 88), (190, 164, 118), (216, 194, 150)],
    "cork": [(96, 66, 42), (128, 92, 60), (156, 118, 80), (184, 146, 106)],
}
mm.COLUMN = {name: i for i, name in enumerate(mm.COLOURS)}
# How each kind of surface shines: metallic, roughness.
SHINE = {"copper": (.52, .30), "brass": (.52, .30), "iron": (.45, .48), "bottle": (0, .10), "beer": (0, .12), "white": (0, .30)}
MATTE = (0, .82)
PICTURE = 99  # the column of a face that shows a piece of picture()

Model, unit, matrix, turn, tube, block = mm.Model, mm.unit, mm.matrix, mm.turn, mm.tube, mm.block
UP = np.array([0, 1.0, 0])


def lathe(m, profile, kind, rows, sides=28, at=(0, 0, 0), axis=None, jitter=None, start=0.0, arc=2 * math.pi):
    """Turns (radius, height) points round the axis; the profile runs so that outside is to its right, bottom to top."""
    base = np.eye(3) if axis is None else np.array(axis, float)
    at = np.array(at, float)
    steps = sides if arc >= 2 * math.pi - 1e-6 else sides + 1

    def spot(i, k):
        r, y = profile[i]
        a = start + arc * k / sides
        if jitter and r > 1e-6:
            r += jitter(i, k % sides)
        return at + base @ np.array([math.cos(a) * r, y, math.sin(a) * r])

    row = (lambda i, k: rows) if isinstance(rows, (int, float)) else rows
    for i in range(len(profile) - 1):
        for k in range(sides if steps == sides else steps - 1):
            a, b, c, d = spot(i, k), spot(i, k + 1), spot(i + 1, k + 1), spot(i + 1, k)
            if profile[i][0] < 1e-6:
                m.tri(a, d, c, kind, row(i, k))
            elif profile[i + 1][0] < 1e-6:
                m.tri(a, d, b, kind, row(i, k))
            else:
                m.quad(a, d, c, b, kind, row(i, k))


def axes(direction):
    """A frame whose upright axis points along direction."""
    d = unit(np.array(direction, float))
    u = unit(np.cross(d, [0, 0, 1] if abs(d[2]) < .9 else [1, 0, 0]))
    return np.column_stack([u, d, np.cross(u, d)])


def rod(m, a, b, radius, kind, row, sides=12):
    a, b = np.array(a, float), np.array(b, float)
    length = np.linalg.norm(b - a)
    lathe(m, [(0, 0), (radius, 0), (radius, length), (0, length)], kind, row, sides, a, axes(b - a))


def pipe(m, path, radius, kind, row, sides=12):
    """A bent pipe with closed ends."""
    path = [np.array(p, float) for p in path]
    full = [path[0]]
    for i in range(1, len(path) - 1):
        before, here, after = path[i - 1], path[i], path[i + 1]
        cut = min(.09, np.linalg.norm(here - before) * .45, np.linalg.norm(after - here) * .45)
        p, q = here + unit(before - here) * cut, here + unit(after - here) * cut
        full += [p * (1 - t) ** 2 + here * 2 * t * (1 - t) + q * t * t for t in np.linspace(0, 1, 6)]
    full.append(path[-1])
    side = None
    rings = []
    for i, p in enumerate(full):
        d = unit(full[min(i + 1, len(full) - 1)] - full[max(i - 1, 0)])
        if side is None:
            side = axes(d)[:, 0]
        side = unit(side - d * (side @ d))
        other = np.cross(d, side)
        rings.append([p + (side * math.cos(2 * math.pi * k / sides) + other * math.sin(2 * math.pi * k / sides)) * radius for k in range(sides)])
    for i in range(len(rings) - 1):
        for k in range(sides):
            n = (k + 1) % sides
            m.quad(rings[i][k], rings[i][n], rings[i + 1][n], rings[i + 1][k], kind, row)
    for ring, centre, flip in ((rings[0], full[0], True), (rings[-1], full[-1], False)):
        for k in range(sides):
            n = (k + 1) % sides
            m.tri(centre, ring[n], ring[k], kind, row) if flip else m.tri(centre, ring[k], ring[n], kind, row)


def slab(m, low, high, kind, row, bevel=.008, frame=None, at=(0, 0, 0)):
    """A box with cut edges; frame turns it about the origin before it moves to at."""
    lo, hi = np.minimum(low, high).astype(float), np.maximum(low, high).astype(float)
    b = min(bevel, *(.45 * (hi - lo)))
    frame = np.eye(3) if frame is None else np.array(frame, float)
    at = np.array(at, float)
    middle = (lo + hi) / 2

    def corner(sx, sy, sz, cut):
        p = np.array([hi[0] if sx > 0 else lo[0], hi[1] if sy > 0 else lo[1], hi[2] if sz > 0 else lo[2]])
        s = np.array([sx, sy, sz], float)
        s[cut] = 0
        return p - s * b

    def face(points, shade):
        points = [frame @ p + at for p in points]
        out = np.mean(points, axis=0) - (frame @ middle + at)
        if np.dot(np.cross(points[1] - points[0], points[2] - points[0]), out) < 0:
            points.reverse()
        for i in range(1, len(points) - 1):
            m.tri(points[0], points[i], points[i + 1], kind, row + shade)

    signs = (-1, 1)
    for cut in range(3):
        others = [a for a in range(3) if a != cut]
        for s in signs:
            ring = []
            for u, v in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
                sign = [0, 0, 0]
                sign[cut], sign[others[0]], sign[others[1]] = s, u, v
                ring.append(corner(*sign, cut))
            face(ring, (.07 if s > 0 else -.12) if cut == 1 else 0)
    for a in range(3):
        for b_ in range(a + 1, 3):
            c = 3 - a - b_
            for sa in signs:
                for sb in signs:
                    ring = []
                    for cut, sc in ((a, -1), (a, 1), (b_, 1), (b_, -1)):
                        sign = [0, 0, 0]
                        sign[a], sign[b_], sign[c] = sa, sb, sc
                        ring.append(corner(*sign, cut))
                    face(ring, .14)
    for sx in signs:
        for sy in signs:
            for sz in signs:
                face([corner(sx, sy, sz, cut) for cut in range(3)], .16)


def flat(m, corners, box):
    """A rectangle that shows a piece of the picture: corners from the lower left, against the clock; box = u0, v0, u1, v1
    from the picture's top left."""
    u0, v0, u1, v1 = box
    uv = [(u0, v1), (u1, v1), (u1, v0), (u0, v0)]
    p = [np.array(c, float) for c in corners]
    for tri in ((0, 1, 2), (0, 2, 3)):
        m.tris.append((np.array([p[i] for i in tri]), PICTURE, [uv[i] for i in tri]))


def rivet(m, at, out, size, kind, row):
    lathe(m, [(size, 0), (size * .8, size * .5), (0, size * .7)], kind, row, 7, at, axes(out))


# ----------------------------------------------------------------------------------------------------------------------
# The kettle
# ----------------------------------------------------------------------------------------------------------------------

KETTLE_Z = -.04
ARCH = .19  # half the width of the fire's opening


def bricks(m, r):
    """The hearth: bricks in their bond round a core of mortar, an arched mouth to the front, a stone rim on top."""
    x1, z0, z1, high = .47, -.50, .42, .44
    courses, tall, joint = 6, .0735, .008
    core = .010
    # The core stands a finger behind the bricks; the mouth is left open.
    for lo, hi in (((-x1 + core, 0, z0 + core), (-ARCH - .03, high, z1 - core)), ((ARCH + .03, 0, z0 + core), (x1 - core, high, z1 - core)),
                   ((-ARCH - .04, .36, z0 + core), (ARCH + .04, high, z1 - core)), ((-ARCH - .04, 0, z0 + core), (ARCH + .04, .37, z0 + .12))):
        block(m, lo, hi, "stone", .18)
    block(m, (-ARCH - .04, 0, z0 + .1), (ARCH + .04, .02, z1 - core), "dark", .10)

    def course(y, length, place, skip):
        s, i = -length / 2, 0
        first = .105 if int(round(y / tall)) % 2 else .21
        while s < length / 2 - .02:
            e = min(length / 2, s + (first if i == 0 else .21))
            if length / 2 - e < .05:
                e = length / 2
            if not skip((s + e) / 2, y):
                place(s + joint / 2, e - joint / 2, y)
            s, i = e, i + 1

    for c in range(courses):
        y = c * tall
        shade = lambda: .5 + r.uniform(-.38, .34)
        # Nothing where the arch's own stones lie.
        front = lambda s, y_: abs(s) < ARCH + .12 and y_ < .36
        course(y, 2 * x1, lambda a, b, y_: slab(m, (a, y_ + joint / 2, z1 - .10), (b, y_ + tall - joint / 2, z1 + r.uniform(-.003, .003)), "brick", shade(), .006), front)
        course(y, 2 * x1, lambda a, b, y_: slab(m, (a, y_ + joint / 2, z0 + r.uniform(-.003, .003)), (b, y_ + tall - joint / 2, z0 + .10), "brick", shade(), .006), lambda s, y_: False)
        for side in (-1, 1):
            course(y, z1 - z0 - .21, lambda a, b, y_: slab(m, (side * (x1 - .10), y_ + joint / 2, a + (z0 + z1) / 2), (side * (x1 + r.uniform(-.003, .003)), y_ + tall - joint / 2, b + (z0 + z1) / 2), "brick", shade(), .006), lambda s, y_: False)
        # The jambs left and right of the mouth.
        if y < .16:
            for side in (-1, 1):
                slab(m, (side * ARCH, y + joint / 2, z1 - .12), (side * (ARCH + .115), y + tall - joint / 2, z1 + .008), "brick", shade() - .15, .006)
    # The arch: eleven wedges, the middle one of stone.
    foot, inner, outer, wedges = 2 * tall + .01, ARCH, ARCH + .105, 11
    for k in range(wedges):
        a, b = math.pi * k / wedges + .015, math.pi * (k + 1) / wedges - .015
        key = k == wedges // 2
        out = outer + (.018 if key else 0)
        ring = [np.array([math.cos(t) * q, foot + math.sin(t) * q * .92, 0]) for t, q in ((a, inner), (a, out), (b, out), (b, inner))]
        near, far = [p + [0, 0, z1 + (.016 if key else .010)] for p in ring], [p + [0, 0, z1 - .12] for p in ring]
        kind, row = ("stone", .75) if key else ("brick", .45 + r.uniform(-.3, .3))
        m.quad(near[0], near[1], near[2], near[3], kind, row)
        for i in range(4):
            n = (i + 1) % 4
            m.quad(near[n], near[i], far[i], far[n], kind, row - (.25 if i == 3 else .05))
        m.quad(far[3], far[2], far[1], far[0], kind, .1)
    # The stone rim the kettle sits in: four slabs a side, their joints offset.
    for side in range(4):
        spin = turn(UP, 90 * side)
        half, wide, depth = (.49, .46, 0)[:2] + (0,) if side % 2 == 0 else (.46, .49, 0)
        for i in range(3):
            a = -.49 + i * .98 / 3
            slab(m, (a + .003, high - .006, .27), (a + .98 / 3 - .003, high + .050 + r.uniform(-.002, .002), .475 if side % 2 == 0 else .49), "stone", .62 + r.uniform(-.14, .14), .010, spin, (0, 0, -.04))
    # Soot over the mouth.
    # The burner: an iron ring on three feet with a pipe out to the side.
    ring = [np.array([math.cos(a) * .13, .13, math.sin(a) * .13 + .02]) for a in np.linspace(0, 2 * math.pi, 25)]
    tube(m, ring, [.016] * 25, "iron", [.45] * 25, 8)
    for a in (.5, 2.6, 4.7):
        rod(m, (math.cos(a) * .13, 0, math.sin(a) * .13 + .02), (math.cos(a) * .13, .13, math.sin(a) * .13 + .02), .009, "iron", .35, 6)
    pipe(m, [(.12, .13, .02), (.30, .13, .02), (.30, .30, .02), (.30, .30, .435)], .012, "brass", .35, 8)


def hammered(r, sides, rows, deep):
    dents = [[r.uniform(-deep, deep) for _ in range(sides)] for _ in range(rows)]
    return lambda i, k: dents[i][k]


def kettle():
    """The copper kettle on its brick hearth with the mill beside it and the water pipe behind it."""
    m = Model()
    r = random.Random(1971)
    bricks(m, r)
    c = np.array([0, 0, KETTLE_Z])
    sides = 40
    body = [(.0, .445), (.26, .455), (.335, .505), (.385, .585), (.408, .670), (.405, .760), (.385, .840), (.370, .890), (.374, .905)]
    lathe(m, body, "copper", lambda i, k: .30 + .07 * i + r.uniform(-.07, .07), sides, c, None, hammered(r, sides, len(body), .0022))
    rim = [(.374, .900), (.405, .906), (.428, .918), (.434, .934), (.426, .950), (.404, .956), (.384, .948), (.376, .930)]
    lathe(m, rim, "copper", lambda i, k: .72 + .05 * math.sin(k * 1.3 + i), sides, c)
    inside = [(.376, .932), (.366, .88), (.392, .76), (.394, .67), (.370, .59), (.31, .52), (0, .50)]
    lathe(m, inside, "copper", lambda i, k: .52 - .05 * i + r.uniform(-.05, .05), sides, c)
    # The seam's band with its rivets.
    lathe(m, [(.404, .688), (.416, .690), (.4165, .738), (.404, .740)], "copper", .22, sides, c)
    for k in range(26):
        a = 2 * math.pi * (k + .5) / 26
        out = np.array([math.cos(a), 0, math.sin(a)])
        if abs(a - math.pi / 2) > .16:
            rivet(m, c + out * .4155 + UP * .714, out, .010, "brass", .75)
    # Two ring handles.
    for a in (math.radians(38), math.radians(142)):
        out = np.array([math.cos(a), 0, math.sin(a)])
        side = np.cross(UP, out)
        for s in (-1, 1):
            rod(m, c + out * .37 + UP * .845 + side * s * .055, c + out * .425 + UP * .845 + side * s * .055, .011, "brass", .5, 8)
        hoop = [c + out * (.425 + .03 * math.sin(t)) + side * math.cos(t) * .055 + UP * (.845 - .052 * math.sin(t)) for t in np.linspace(0, math.pi, 11)]
        tube(m, hoop, [.0085] * 11, "brass", [.7] * 11, 8)
    # The thermometer on the front: C# turns its needle.
    face = c + np.array([0, .800, .405])
    look = axes([0, -.10, 1])
    lathe(m, [(.0, -.03), (.066, -.03), (.066, .012), (.060, .020), (.054, .014)], "brass", .72, 26, face, look)
    zones = 30
    for k in range(zones):
        a, b = math.pi * (1.25 - 1.5 * k / zones), math.pi * (1.25 - 1.5 * (k + 1) / zones)
        t = (k + .5) / zones
        kind, row = ("green", .75) if .62 < t < .80 else ("red", .7) if t >= .80 else ("white", .7)
        p = [face + look @ np.array([math.cos(q) * d * -1, .0142, math.sin(q) * d]) for q, d in ((a, .036), (a, .053), (b, .053), (b, .036))]
        upright(m, p, look @ UP, kind, row)
    lathe(m, [(.054, .0135), (0, .0135)], "white", .90, 26, face, look)
    # The outlet: a brass pipe out of the belly and its tap over the bucket's stool.
    pipe(m, [(-.36, .575, .07), (-.62, .575, .07), (-.62, .53, .07)], .019, "brass", .45)
    lathe(m, [(0, 0), (.030, 0), (.034, .012), (.034, .042), (.026, .055), (0, .055)], "brass", .62, 12, (-.50, .575, .10), axes([0, 0, 1]))
    rod(m, (-.50, .575, .10), (-.50, .575, .175), .008, "brass", .5, 8)
    slab(m, (-.535, .565, .165), (-.465, .585, .180), "red", .6, .005)
    stool(m, (-.66, .07), .285, r)
    mill(m, r)
    water(m, r)
    return m


def upright(m, points, out, kind, row):
    """A flat polygon that faces out."""
    points = [np.array(p, float) for p in points]
    if np.dot(np.cross(points[1] - points[0], points[2] - points[0]), out) < 0:
        points.reverse()
    for i in range(1, len(points) - 1):
        m.tri(points[0], points[i], points[i + 1], kind, row)


def stool(m, at, high, r):
    x, z = at
    for i in range(3):
        slab(m, (x - .17, high - .030, z - .15 + i * .10 + .002), (x + .17, high + r.uniform(-.002, .001), z - .05 + i * .10 - .002), "oak", .42 + r.uniform(-.15, .15), .005)
    for sx in (-1, 1):
        slab(m, (x + sx * .13 - .018, high - .075, z - .13), (x + sx * .13 + .018, high - .028, z + .13), "oak", .25, .004)
        for sz in (-1, 1):
            slab(m, (x + sx * .13 - .021, 0, z + sz * .11 - .021), (x + sx * .13 + .021, high - .028, z + sz * .11 + .021), "oak", .32 + r.uniform(-.1, .1), .004)


MILL = np.array([.72, 0, -.06])


def mill(m, r):
    """The grain mill: an oak frame, a hopper, two ribbed rollers behind an open front and a chute into the kettle."""
    x, _, z = MILL
    for sx in (-1, 1):
        for sz in (-1, 1):
            slab(m, (x + sx * .15 - .024, 0, z + sz * .15 - .024), (x + sx * .15 + .024, .97, z + sz * .15 + .024), "oak", .36 + r.uniform(-.1, .1), .005)
        slab(m, (x + sx * .15 - .014, .16, z - .14), (x + sx * .15 + .014, .22, z + .14), "oak", .26, .004)
    for sz in (-1, 1):
        slab(m, (x - .14, .17, z + sz * .15 - .014), (x + .14, .23, z + sz * .15 + .014), "oak", .28, .004)
    # A sack of grain waits on the lower board.
    slab(m, (x - .155, .225, z - .155), (x + .155, .245, z + .155), "oak", .48, .004)
    # The box round the rollers: open to the front above a rail.
    slab(m, (x - .19, .94, z - .19), (x + .19, .97, z + .19), "oak", .55, .006)
    slab(m, (x - .19, 1.20, z - .19), (x + .19, 1.225, z + .19), "oak", .60, .006)
    slab(m, (x - .19, .965, z - .19), (x + .19, 1.205, z - .165), "oak", .40, .004)
    for sx in (-1, 1):
        slab(m, (x + sx * .19, .965, z - .19), (x + sx * .165, 1.205, z + .19), "oak", .46 + sx * .06, .004)
    slab(m, (x - .17, .965, z + .165), (x + .17, 1.00, z + .19), "oak", .50, .004)
    slab(m, (x - .17, 1.165, z + .165), (x + .17, 1.205, z + .19), "oak", .52, .004)
    for sx in (-1, 1):
        teeth = 18
        profile = lambda i, k: .004 if k % 2 else -.004
        lathe(m, [(0, -.165), (.058, -.165), (.058, .172), (0, .172)], "iron", lambda i, k: .68 if k % 2 else .30, teeth * 2, (x + sx * .061, 1.085, z), axes([0, 0, 1]), profile)
    # The hopper: four boards that open upwards.
    low, high_, y0, y1, thick = .10, .215, 1.215, 1.42, .016
    for side in range(4):
        spin = turn(UP, 90 * side)
        inner = [(-low, y0, low), (low, y0, low), (high_, y1, high_), (-high_, y1, high_)]
        outer = [(-low - thick, y0, low + thick), (low + thick, y0, low + thick), (high_ + thick, y1, high_ + thick), (-high_ - thick, y1, high_ + thick)]
        put = lambda p: spin @ np.array(p, float) + np.array([x, 0, z])
        i4, o4 = [put(p) for p in inner], [put(p) for p in outer]
        shade = .55 + r.uniform(-.12, .12)
        m.quad(o4[0], o4[1], o4[2], o4[3], "oak", shade)
        m.quad(i4[3], i4[2], i4[1], i4[0], "oak", shade - .20)
        m.quad(o4[3], o4[2], i4[2], i4[3], "oak", .85)
        m.quad(i4[0], i4[1], o4[1], o4[0], "oak", .2)
        for q in (.10, .88):
            a, b = [o4[0] * (1 - q) + o4[3] * q, o4[1] * (1 - q) + o4[2] * q]
            for end in (a + (b - a) * .06, b - (b - a) * .06):
                rivet(m, end, spin @ np.array([0, -.3, 1.0]), .008, "iron", .7)
    # The crank's bearing on the front.
    lathe(m, [(0, 0), (.034, 0), (.034, .018), (.020, .026), (.020, .034), (0, .034)], "iron", .55, 14, (x + .061, 1.085, z + .188), axes([0, 0, 1]))
    # The chute down into the kettle.
    a, b = np.array([x - .13, .955, z]), np.array([.335, .945, z])
    slab(m, (.33, .925, z - .075), (x - .10, .940, z + .075), "oak", .62, .003, turn([0, 0, 1], 5), (0, -.045, 0))
    for s in (-1, 1):
        slab(m, (.33, .925, z + s * .075 - .006), (x - .10, .985, z + s * .075 + .006), "oak", .46, .003, turn([0, 0, 1], 5), (0, -.045, 0))


def water(m, r):
    """The water pipe: up from the floor behind the kettle and over its rim. The hand wheel is a part of its own."""
    x, z = -.66, -.40
    lathe(m, [(0, 0), (.065, 0), (.065, .012), (.034, .020), (.034, .03), (0, .03)], "iron", .5, 16, (x, 0, z))
    for a in range(4):
        q = math.pi / 4 + a * math.pi / 2
        rivet(m, (x + math.cos(q) * .05, .012, z + math.sin(q) * .05), UP, .008, "iron", .8)
    pipe(m, [(x, .01, z), (x, 1.36, z), (-.16, 1.36, -.16), (-.16, 1.27, -.16)], .021, "copper", .50, 14)
    lathe(m, [(.021, 0), (.029, 0), (.029, .035), (.021, .035)], "brass", .6, 14, (-.16, 1.262, -.16))
    for y in (.45, 1.24):
        lathe(m, [(.020, 0), (.029, 0), (.031, .010), (.031, .030), (.029, .040), (.020, .040)], "brass", .55, 14, (x, y, z))
    # The valve's body.
    lathe(m, [(0, -.045), (.034, -.045), (.040, -.03), (.040, .03), (.034, .045), (0, .045)], "brass", .5, 14, (x, .98, z))
    lathe(m, [(0, 0), (.026, 0), (.026, .040), (.016, .048), (.010, .075), (0, .075)], "brass", .62, 14, (x, .98, z + .028), axes([0, 0, 1]))
    # It leans on the hearth with a bracket.
    rod(m, (x, .47, z), (-.44, .47, z), .010, "iron", .45, 8)


def wheel(m, radius, thick, kind, row, spokes, hub, along=np.array([0, 0, 1.0])):
    """A wheel round the z axis."""
    ring = [np.array([math.cos(a) * radius, math.sin(a) * radius, 0]) for a in np.linspace(0, 2 * math.pi, 29)]
    tube(m, ring, [thick] * 29, kind, [row + .1 * math.sin(k * .9) for k in range(29)], 8)
    for k in range(spokes):
        a = 2 * math.pi * k / spokes + .4
        rod(m, (0, 0, 0), (math.cos(a) * radius, math.sin(a) * radius, 0), thick * .7, kind, row - .1, 7)
    lathe(m, [(0, -hub), (hub, -hub), (hub, hub), (0, hub)], kind, row, 12, (0, 0, 0), axes(along))


def crank():
    m = Model()
    wheel(m, .125, .011, "iron", .5, 4, .024)
    rod(m, (0, 0, -.05), (0, 0, .01), .012, "iron", .6, 10)
    lathe(m, [(0, 0), (.013, 0), (.018, .02), (.019, .06), (.014, .085), (0, .09)], "oak", .7, 12, (.125, 0, .008), axes([0, 0, 1]))
    return m


def valve():
    m = Model()
    wheel(m, .062, .0085, "red", .7, 5, .014)
    return m


def knob():
    """The gas tap: a brass rose and a lever that hangs down when it is shut."""
    m = Model()
    lathe(m, [(0, 0), (.032, 0), (.032, .010), (.022, .018), (.016, .040), (0, .042)], "brass", .6, 18, (0, 0, 0), axes([0, 0, 1]))
    slab(m, (-.010, -.075, .026), (.010, .012, .042), "red", .7, .005)
    return m


def needle():
    m = Model()
    m.quad([-.004, -.010, 0], [.004, -.010, 0], [.0008, .046, 0], [-.0008, .046, 0], "red", .35)
    lathe(m, [(0, -.001), (.008, -.001), (.008, .005), (0, .006)], "brass", .4, 12, (0, 0, 0), axes([0, 0, 1]))
    return m


def paddle():
    """The mash paddle: its blade at the origin, holes through it, the shaft upwards."""
    m = Model()
    wide, tall = .075, .24
    for x0, x1 in ((-wide, -.038), (-.018, .018), (.038, wide)):
        slab(m, (x0, 0, -.009), (x1, tall, .009), "oak", .66, .004)
    for y in (0, .072, .144, .212):
        slab(m, (-wide + .004, y, -.008), (wide - .004, y + .030, .008), "oak", .58, .004)
    rod(m, (0, tall - .03, 0), (0, 1.02, 0), .014, "oak", .72, 10)
    rod(m, (-.055, 1.02, 0), (.055, 1.02, 0), .013, "oak", .62, 10)
    return m


def mash():
    """The liquid's surface in the kettle, a round of 1 m across; C# scales, colours and turns it."""
    m = Model()
    r = random.Random(4)
    rings, around = 7, 30
    points = [[np.array([math.cos(2 * math.pi * k / around) * .5 * i / rings, r.uniform(-.006, .006) if 0 < i < rings else 0, math.sin(2 * math.pi * k / around) * .5 * i / rings]) for k in range(around)] for i in range(rings + 1)]
    for i in range(rings):
        for k in range(around):
            n = (k + 1) % around
            swirl = math.sin(i * 1.1 + k * 2 * math.pi / around * 2)
            foam = i == rings - 1 or swirl > .72
            kind, row = ("foam", .35 + r.uniform(-.2, .3)) if foam else ("beer", .55 + .3 * swirl + r.uniform(-.1, .1))
            if i == 0:
                m.tri(points[0][0], points[1][n], points[1][k], kind, row)
            else:
                m.quad(points[i][k], points[i][n], points[i + 1][n], points[i + 1][k], kind, row)
    return m


# ----------------------------------------------------------------------------------------------------------------------
# The barrel
# ----------------------------------------------------------------------------------------------------------------------

AXIS_Y, BACK, FRONT = .74, -.56, .38
STAVES = 22


def belly(t):
    """The barrel's radius along its length, 0 to 1."""
    return .300 + .066 * math.sin(math.pi * t) ** .85


def barrel():
    """An oak barrel lying on its cradle, its head to the player, with a shelf under the place of the tap."""
    m = Model()
    r = random.Random(13)
    ahead = axes([0, 0, 1])
    at = np.array([0, AXIS_Y, BACK])
    length = FRONT - BACK
    tone = [.5 + r.uniform(-.28, .28) for _ in range(STAVES)]
    per = 3
    parts = 14
    profile = [(belly(i / parts), length * i / parts) for i in range(parts + 1)]
    groove = lambda i, k: -.0045 if k % per == 0 else .0
    grain_ = lambda i, k: tone[k // per] + .05 * math.sin(i * 1.7 + k // per * 2.3) - (.22 if k % per == 0 else 0)
    lathe(m, profile, "oak", grain_, STAVES * per, at, ahead, groove)
    for end, inward in ((0, 1), (1, -1)):
        r0, y0 = belly(end), length * end
        inner = r0 - .026
        ring = [(inner, y0), (r0, y0)] if end == 0 else [(r0, y0), (inner, y0)]
        lathe(m, ring, "oak", lambda i, k: .75 + .1 * math.sin(k // per * 2.3), STAVES * per, at, ahead, lambda i, k: 0)
        wall = [(inner, y0 + inward * .035), (inner, y0)] if end == 0 else [(inner, y0), (inner, y0 + inward * .035)]
        lathe(m, wall, "oak", .30, STAVES * per, at, ahead)
        head(m, FRONT - .030 if end else BACK + .030, inner + .002, 1 if end else -1, r)
    for t, wide in ((.035, .040), (.150, .034), (.270, .034), (.730, .034), (.850, .034), (.965, .040)):
        a, b = max(0, t - wide / 2 / length), min(1, t + wide / 2 / length)
        hoop = [(belly(a) - .004, length * a), (belly(a) + .0065, length * a + .001), (belly(b) + .0065, length * b - .001), (belly(b) - .004, length * b)]
        lathe(m, hoop, "iron", lambda i, k: .52 + .09 * math.sin(k * .7 + t * 20), 44, at, ahead)
        spot = r.uniform(.3, 1.2)
        for q in (-1, 1):
            out = np.array([math.cos(spot + q * .035), math.sin(spot + q * .035), 0])
            rivet(m, np.array([0, AXIS_Y, BACK + length * (a + b) / 2]) + out * (belly((a + b) / 2) + .006), out, .007, "iron", .85)
    # The brand burnt into the front: the mirrored picture reads right for the player.
    s = .165
    z = FRONT - .0285
    flat(m, [(s, AXIS_Y + .08 - s, z), (-s, AXIS_Y + .08 - s, z), (-s, AXIS_Y + .08 + s, z), (s, AXIS_Y + .08 + s, z)], (.5, 0, 1, .5))
    cradle(m, r)
    return m


def head(m, z, radius, face, r):
    """A round barrel end of boards."""
    count = 6
    wide = 2 * radius / count
    half = lambda x: math.sqrt(max(0.0, radius * radius - x * x))
    for i in range(count):
        x0, x1 = -radius + i * wide + .0015, -radius + (i + 1) * wide - .0015
        row = .52 + r.uniform(-.20, .20)
        parts = 5
        for q in range(parts):
            a, b = x0 + (x1 - x0) * q / parts, x0 + (x1 - x0) * (q + 1) / parts
            ha, hb = half(a), half(b)
            upright(m, [(a, AXIS_Y - ha, z), (b, AXIS_Y - hb, z), (b, AXIS_Y + hb, z), (a, AXIS_Y + ha, z)], (0, 0, face), "oak", row)
    lathe(m, [(radius, 0), (0, 0)] if face > 0 else [(0, 0), (radius, 0)], "dark", .1, 30, (0, AXIS_Y, z - face * .004), axes([0, 0, 1]))


def cradle(m, r):
    for z in (-.36, .18):
        t = (z - BACK) / (FRONT - BACK)
        rad = belly(t)
        slab(m, (-.40, .285, z - .04), (.40, .365, z + .04), "oak", .30, .007)
        for sx in (-1, 1):
            slab(m, (sx * .36 - .038, 0, z - .038), (sx * .36 + .038, .55, z + .038), "oak", .38 + r.uniform(-.1, .1), .007)
            # The wedge that carries the barrel lies against its round.
            a = math.radians(-52)
            touch = np.array([sx * math.cos(a) * rad, AXIS_Y + math.sin(a) * rad, z])
            out = np.array([sx * math.cos(a), math.sin(a), 0])
            slab(m, (-.085, -.002, -.036), (.085, .075, .036), "oak", .46, .006, np.column_stack([np.cross(out, [0, 0, 1]), out, [0, 0, 1]]), touch)
    for sx in (-1, 1):
        slab(m, (sx * .36 - .030, .10, -.36), (sx * .36 + .030, .17, .50), "oak", .28, .006)
        slab(m, (sx * .19 - .022, .10, .16), (sx * .19 + .022, .160, .60), "oak", .32, .005)
    slab(m, (-.37, .10, .12), (.37, .165, .165), "oak", .26, .005)
    # The shelf for the bottle under the tap, with an iron grate.
    for i in range(3):
        slab(m, (-.24, .156, .375 + i * .085 + .0015), (.24, .180, .375 + (i + 1) * .085 - .0015), "oak", .50 + r.uniform(-.14, .14), .004)
    slab(m, (-.085, .178, .40), (.085, .190, .57), "iron", .30, .004)
    for i in range(6):
        rod(m, (-.075, .193, .417 + i * .027), (.075, .193, .417 + i * .027), .004, "iron", .75, 6)


TAP = np.array([0, .540, FRONT - .03])


def cork():
    """The plug in the hole where the tap goes; its front at z 0."""
    m = Model()
    lathe(m, [(0, -.04), (.020, -.04), (.024, .012), (.020, .016), (0, .016)], "cork", .6, 14, (0, 0, 0), axes([0, 0, 1]))
    lathe(m, [(.024, 0), (.040, 0), (.040, .006), (.024, .006)], "brass", .4, 18, (0, 0, 0), axes([0, 0, 1]))
    return m


def tap():
    """The brass tap, its thread at the origin, pointing to the player; the lever is a part of its own."""
    m = Model()
    z = axes([0, 0, 1])
    lathe(m, [(0, -.045), (.013, -.045), (.019, .0), (.028, .002), (.028, .014), (.017, .018), (.017, .055), (.024, .060), (.024, .098), (.017, .103), (.015, .125), (0, .128)], "brass", lambda i, k: .55 + .04 * i, 18, (0, 0, 0), z)
    lathe(m, [(0, -.058), (.010, -.058), (.013, -.03), (.015, 0), (0, 0)], "brass", .55, 14, (0, -.008, .108))
    lathe(m, [(0, 0), (.014, 0), (.014, .030), (.009, .034), (0, .034)], "brass", .7, 14, (0, .018, .079))
    return m


def taphandle():
    m = Model()
    rod(m, (0, 0, 0), (0, .030, 0), .006, "brass", .5, 10)
    lathe(m, [(0, -.050), (.007, -.050), (.011, -.036), (.008, 0), (.011, .036), (.007, .050), (0, .050)], "dark", .7, 12, (0, .034, 0), axes([1, 0, 0]))
    return m


def mallet():
    """The wooden hammer; its grip's end at the origin, the head up, its face to -z."""
    m = Model()
    rod(m, (0, 0, 0), (0, .36, 0), .013, "oak", .75, 10)
    lathe(m, [(0, -.075), (.044, -.075), (.050, -.066), (.052, 0), (.050, .066), (.044, .075), (0, .075)], "oak", lambda i, k: .38 + .06 * math.sin(k * 1.9), 18, (0, .33, 0), axes([0, 0, 1]))
    for z in (-.05, .05):
        lathe(m, [(.050, -.006), (.0545, -.006), (.0545, .006), (.050, .006)], "iron", .5, 18, (0, .33, z), axes([0, 0, 1]))
    return m


def airlock():
    """The bung and the curved glass on top of the barrel; the glass is a part of its own."""
    m = Model()
    lathe(m, [(0, -.03), (.024, -.03), (.030, .018), (.024, .024), (0, .024)], "cork", .6, 16)
    lathe(m, [(.030, -.004), (.046, -.004), (.044, .006), (.030, .008)], "brass", .45, 18)
    return m


def airlockglass():
    m = Model()
    path = [(0, .02, 0), (0, .10, 0)]
    path += [(.030 - .030 * math.cos(t), .10 + .030 * math.sin(t), 0) for t in np.linspace(.3, math.pi, 8)]
    path += [(.060, .075, 0)]
    path += [(.090 - .030 * math.cos(t), .070 - .030 * math.sin(t), 0) for t in np.linspace(.2, math.pi, 8)]
    path += [(.120, .125, 0)]
    path = [np.array(p, float) for p in path]
    tube(m, path, [.0065] * len(path), "white", [.9] * len(path), 9)
    for y, x in ((.085, .060), (.088, .120)):
        lathe(m, [(0, -.018), (.012, -.012), (.0145, 0), (.012, .012), (0, .018)], "white", .9, 12, (x, y, 0))
    return m


CRATE = np.array([.66, .40, .02])
SLOT = .092


def crate():
    """The crate for twelve bottles on its stand; the middle of its floor at CRATE."""
    m = Model()
    r = random.Random(8)
    x, y, z = CRATE
    hx, hz = 1.5 * SLOT + .014, 2 * SLOT + .014
    for sx in (-1, 1):
        for sz in (-1, 1):
            slab(m, (x + sx * (hx - .02) - .02, 0, z + sz * (hz - .02) - .02), (x + sx * (hx - .02) + .02, y - .02, z + sz * (hz - .02) + .02), "oak", .34 + r.uniform(-.1, .1), .005)
        slab(m, (x + sx * (hx - .02) - .012, .12, z - hz + .03), (x + sx * (hx - .02) + .012, .17, z + hz - .03), "oak", .26, .004)
    slab(m, (x - hx - .012, y - .035, z - hz - .012), (x + hx + .012, y - .004, z + hz + .012), "oak", .45, .006)
    slab(m, (x - hx, y - .010, z - hz), (x + hx, y, z + hz), "dark", .5, .002)
    for i, (low, high) in enumerate(((.004, .062), (.076, .134))):
        for sx in (-1, 1):
            slab(m, (x + sx * (hx - .012), y + low, z - hz), (x + sx * hx, y + high, z + hz), "oak", .60 + r.uniform(-.15, .15), .003)
        for sz in (-1, 1):
            slab(m, (x - hx, y + low, z + sz * (hz - .012)), (x + hx, y + high, z + sz * hz), "oak", .60 + r.uniform(-.15, .15), .003)
    for sx in (-1, 1):
        for sz in (-1, 1):
            slab(m, (x + sx * (hx - .013) - .010, y, z + sz * (hz - .013) - .010), (x + sx * (hx - .013) + .010, y + .142, z + sz * (hz - .013) + .010), "oak", .4, .003)
    for i in (-1, 0, 1):
        slab(m, (x - hx + .01, y, z + i * SLOT - .003), (x + hx - .01, y + .085, z + i * SLOT + .003), "dark", .7, .001)
    for i in (-.5, .5):
        slab(m, (x + i * SLOT - .003, y, z - hz + .01), (x + i * SLOT + .003, y + .085, z + hz - .01), "dark", .7, .001)
    return m


# ----------------------------------------------------------------------------------------------------------------------
# What is carried
# ----------------------------------------------------------------------------------------------------------------------

def wort():
    """A wooden bucket of black wort."""
    m = Model()
    r = random.Random(6)
    staves, per, high = 14, 2, .235
    tone = [.5 + r.uniform(-.25, .25) for _ in range(staves)]
    lathe(m, [(0, 0), (.096, 0), (.106, .08), (.118, .17), (.127, high), (.115, high), (.106, .17), (.106, .165)], "oak", lambda i, k: tone[k // per] + (.18 if i == 4 else 0) - (.2 if i > 4 else 0), staves * per, (0, 0, 0), None, lambda i, k: -.002 if k % per == 0 and 0 < i < 4 else 0)
    for y0, y1 in ((.030, .052), (.165, .187)):
        q = lambda y: .096 + (.127 - .096) * y / high
        lathe(m, [(q(y0), y0), (q(y0) + .005, y0), (q(y1) + .005, y1), (q(y1), y1)], "iron", .5, 28)
    liquid = Model()
    source = mash()
    liquid.add(source, matrix(np.diag([1.0, .5, 1.0]), (0, 0, 0), .222))
    m.add(liquid, matrix(at=(0, .188, 0)))
    for s in (-1, 1):
        slab(m, (s * .124 - .010, high - .055, -.016), (s * .124 + .012, high + .012, .016), "iron", .4, .004)
    hoop = [np.array([math.cos(t) * .126, high + math.sin(t) * .085, math.sin(t) * -.035]) for t in np.linspace(0, math.pi, 13)]
    tube(m, hoop, [.0075] * 13, "rope", [.4 + .25 * (k % 2) for k in range(13)], 7)
    return m


NECK = .213  # the height of the bottle's mouth


def glass(m):
    sides = 22
    profile = [(0, .004), (.026, 0), (.0325, .004), (.034, .014), (.034, .118), (.0325, .134), (.026, .152), (.018, .166), (.0145, .180), (.0140, .196), (.0170, .199), (.0172, .209), (.0145, NECK), (.0095, NECK), (.0095, .196), (0, .195)]
    lathe(m, profile, "bottle", lambda i, k: .42 + .20 * math.sin(k * 2 * math.pi / sides) + (.15 if 4 < i < 10 else 0), sides)
    # The painted label runs round the front half.
    parts, reach, high, low, radius = 9, math.radians(168), .108, .030, .0346
    for i in range(parts):
        a, b = math.pi / 2 + reach / 2 - reach * i / parts, math.pi / 2 + reach / 2 - reach * (i + 1) / parts
        p, q = (np.array([math.cos(t) * radius, 0, math.sin(t) * radius]) for t in (a, b))
        # From the front the bottle's left is at +x in the game.
        u0, u1 = .5 * (1 - i / parts), .5 * (1 - (i + 1) / parts)
        flat(m, [q + UP * low, p + UP * low, p + UP * high, q + UP * high], (u1, 0, u0, .5))


def topper(m, at, tilt):
    """The swing top: white china with a red rubber ring."""
    spin = turn([0, 0, 1], tilt)
    lathe(m, [(0, -.004), (.0095, -.004), (.0100, 0), (0, 0)], "red", .8, 14, at, spin)
    lathe(m, [(0, 0), (.0125, 0), (.0135, .006), (.0115, .014), (.006, .018), (0, .019)], "white", .8, 16, at, spin)


def wires(m, top, shut):
    for s in (-1, 1):
        low = np.array([s * .0165, .183, 0])
        high = np.array([s * .0145, NECK + .010, 0]) if shut else np.array(top, float) + turn([0, 0, 1], -118) @ np.array([0, .008, s * .014])
        tube(m, [low, (low + high) / 2 + np.array([s * .003 if shut else 0, 0, 0]), high], [.0013] * 3, "iron", [.9] * 3, 5)
    ring = [np.array([math.cos(a) * .0162, .183, math.sin(a) * .0162]) for a in np.linspace(0, 2 * math.pi, 15)]
    tube(m, ring, [.0014] * 15, "iron", [.85] * 15, 5)


def beer():
    m = Model()
    glass(m)
    topper(m, (0, NECK, 0), 0)
    wires(m, (0, NECK, 0), True)
    return m


def beeropen():
    m = Model()
    glass(m)
    at = (.030, .176, 0)
    topper(m, at, -118)
    wires(m, at, False)
    return m


def recipe():
    """The recipe's sheet, lying flat, its top to +z."""
    m = Model()
    nx, nz, w, h = 6, 8, .21, .29
    r = random.Random(2)
    lift = [[abs(math.sin(i * .9 + 1) * .004) + (i in (0, nx)) * (j in (0, nz)) * .012 + r.uniform(0, .0015) for i in range(nx + 1)] for j in range(nz + 1)]
    spot = lambda i, j: np.array([w * (i / nx - .5), .002 + lift[j][i], h * (j / nz - .5)])
    for i in range(nx):
        for j in range(nz):
            # Seen from above in the game, +x is to the right when +z is up.
            p = [spot(i, j), spot(i + 1, j), spot(i + 1, j + 1), spot(i, j + 1)]
            uv = [(i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1)]
            uv = [(.0 + .36 * a / nx, 1 - .5 * b / nz) for a, b in uv]
            for tri in ((0, 2, 1), (0, 3, 2)):
                m.tris.append((np.array([p[k] for k in tri]), PICTURE, [uv[k] for k in tri]))
    return m


# ----------------------------------------------------------------------------------------------------------------------
# The picture: the bottle's label (left top), the barrel's brand (right top), the recipe (left bottom)
# ----------------------------------------------------------------------------------------------------------------------

def shaky(draw, points, fill, width, r):
    """A line drawn by hand: short pieces that wander."""
    for a, b in zip(points, points[1:]):
        steps = max(2, int(math.hypot(b[0] - a[0], b[1] - a[1]) / 9))
        last = a
        for k in range(1, steps + 1):
            t = k / steps
            p = (a[0] + (b[0] - a[0]) * t + r.uniform(-1.4, 1.4), a[1] + (b[1] - a[1]) * t + r.uniform(-1.4, 1.4))
            w = width + r.uniform(-1.2, 1.2)
            draw.line([last, p], fill=fill, width=max(1, int(round(w))))
            draw.ellipse([p[0] - w / 2, p[1] - w / 2, p[0] + w / 2, p[1] + w / 2], fill=fill)
            last = p


def picture():
    size = 1024
    r = random.Random(71)
    image = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    half = size // 2
    label = mm.paper(half, half, 11).convert("RGBA")
    draw = ImageDraw.Draw(label)
    ink, blood = (30, 20, 17, 255), (112, 26, 20, 255)
    for inset, wide in ((14, 5), (26, 2)):
        shaky(draw, [(inset, inset), (half - inset, inset), (half - inset, half - inset), (inset, half - inset), (inset, inset)], ink, wide, r)
    draw.text((half / 2, 98), "LAST RITES", font=mm.font(74), fill=ink, anchor="mm")
    # An ear of rye that hangs like an inverted cross.
    x, y0, y1 = half / 2, 160, 392
    shaky(draw, [(x, y0), (x, y1)], blood, 11, r)
    shaky(draw, [(x - 62, y1 - 66), (x + 62, y1 - 66)], blood, 11, r)
    for k in range(6):
        y = y0 + 10 + k * 21
        for s in (-1, 1):
            shaky(draw, [(x, y + 14), (x + s * 27, y - 6)], blood, 8, r)
    for a in range(12):
        t = a / 12 * 2 * math.pi
        cx, cy = x + math.cos(t) * 150, 270 + math.sin(t) * 104
        shaky(draw, [(cx, cy), (cx + math.cos(t) * 26, cy + math.sin(t) * 20)], ink, 3, r)
    draw.text((half / 2, 446), "BREWED 1971", font=mm.font(44), fill=ink, anchor="mm")
    image.paste(label, (0, 0))
    brand = Image.new("RGBA", (half, half), (0, 0, 0, 0))
    draw = ImageDraw.Draw(brand)
    burnt = (24, 13, 8, 255)
    draw.ellipse((18, 18, half - 18, half - 18), outline=burnt, width=12)
    draw.ellipse((44, 44, half - 44, half - 44), outline=burnt, width=4)
    shaky(draw, [(half / 2, 96), (half / 2, 340)], burnt, 20, r)
    shaky(draw, [(half / 2 - 70, 276), (half / 2 + 70, 276)], burnt, 20, r)
    draw.text((half / 2 - 118, 196), "19", font=mm.font(96), fill=burnt, anchor="mm")
    draw.text((half / 2 + 118, 196), "71", font=mm.font(96), fill=burnt, anchor="mm")
    draw.text((half / 2, 398), "LAST RITES", font=mm.font(50), fill=burnt, anchor="mm")
    image.paste(brand, (half, 0))
    sheet = mm.paper(int(size * .36), half, 23).convert("RGBA")
    draw = ImageDraw.Draw(sheet)
    w = sheet.width
    draw.text((w / 2, 40), "Last Rites", font=mm.font(48), fill=ink, anchor="mm")
    shaky(draw, [(40, 72), (w - 40, 72)], blood, 3, r)
    lines = ("8 ears of the black", "grind. no lumps", "water to the rivets", "stir till it sings", "boil. NOT over!", "one day in the barrel", "hammer in the tap")
    for k, line in enumerate(lines):
        y = 106 + k * 43
        draw.text((62, y), line, font=mm.font(25), fill=ink, anchor="lm")
        shaky(draw, [(30, y - 6), (38, y + 6), (50, y - 10)], blood, 3, r)
    draw.text((w / 2, 432), "drink with bread.", font=mm.font(27), fill=blood, anchor="mm")
    draw.text((w / 2, 470), "never alone.  V.", font=mm.font(27), fill=blood, anchor="mm")
    for _ in range(3):
        a, b, q = r.randint(20, w - 60), r.randint(80, half - 60), r.randint(16, 34)
        ring = Image.new("RGBA", sheet.size, (0, 0, 0, 0))
        ImageDraw.Draw(ring).ellipse((a, b, a + q * 2, b + q * 2), outline=(74, 44, 20, 90), width=5)
        sheet = Image.alpha_composite(sheet, ring)
    image.paste(sheet, (0, half))
    return image


# ----------------------------------------------------------------------------------------------------------------------
# Writing
# ----------------------------------------------------------------------------------------------------------------------

NAME = {column: name for name, column in mm.COLUMN.items()}


def smooth(points, limit=38):
    """Normals per corner: the faces at a corner share one where they meet at less than limit degrees."""
    corners = points.reshape(-1, 3, 3)
    flat_ = np.cross(corners[:, 1] - corners[:, 0], corners[:, 2] - corners[:, 0])
    area = np.linalg.norm(flat_, axis=1, keepdims=True)
    face = flat_ / np.maximum(area, 1e-12)
    _, spot = np.unique(np.round(points, 5), axis=0, return_inverse=True)
    spot = spot.reshape(-1)
    groups = {}
    for i, s in enumerate(spot):
        groups.setdefault(s, []).append(i)
    out = np.zeros_like(points)
    near = math.cos(math.radians(limit))
    for members in groups.values():
        tris = np.array(members) // 3
        n, a = face[tris], area[tris]
        shared = (n @ n.T > near) @ (n * a)
        out[members] = shared / np.maximum(np.linalg.norm(shared, axis=1, keepdims=True), 1e-12)
    return out


def write_glb(path, models):
    blob = bytearray()
    views, accessors, meshes, nodes = [], [], [], []

    def store(data, target=None):
        while len(blob) % 4:
            blob.append(0)
        views.append({"buffer": 0, "byteOffset": len(blob), "byteLength": len(data), **({"target": target} if target else {})})
        blob.extend(data)
        return len(views) - 1

    looks = sorted(set(SHINE.values()) | {MATTE})
    materials = [{"name": "Based brewery %d" % i, "doubleSided": True, "pbrMetallicRoughness": {"baseColorTexture": {"index": 0}, "metallicFactor": look[0], "roughnessFactor": look[1]}} for i, look in enumerate(looks)]
    materials.append({"name": "Based brewery picture", "doubleSided": True, "alphaMode": "MASK", "alphaCutoff": .5, "pbrMetallicRoughness": {"baseColorTexture": {"index": 1}, "metallicFactor": 0, "roughnessFactor": .8}})
    for name, model in models.items():
        points = np.concatenate([t[0] for t in model.tris]).astype(float)
        normals = smooth(points)
        uv = []
        for _, column, row in model.tris:
            uv += [list(q) for q in row] if column == PICTURE else [[(column + .5) / mm.COLUMNS, row]] * 3
        uv = np.array(uv, float)
        # The game's space is left-handed: the depth turns over, and with it the way round every triangle.
        points, normals = points * [1, 1, -1], normals * [1, 1, -1]
        order = np.arange(len(points)).reshape(-1, 3)[:, ::-1]
        kind = np.array([len(looks) if c == PICTURE else looks.index(SHINE.get(NAME[c], MATTE)) for _, c, _ in model.tris])
        primitives = []
        for material in sorted(set(kind)):
            index = order[kind == material].reshape(-1)
            data = np.hstack([points[index], normals[index], uv[index]])
            _, first_of, new = np.unique(np.round(data, 5), axis=0, return_index=True, return_inverse=True)
            data, new = data[first_of].astype(np.float32), new.reshape(-1)
            first = len(accessors)
            for a, b, form in ((0, 3, "VEC3"), (3, 6, "VEC3"), (6, 8, "VEC2")):
                accessors.append({"bufferView": store(data[:, a:b].tobytes(), 34962), "componentType": 5126, "count": len(data), "type": form})
            accessors[first]["min"], accessors[first]["max"] = data[:, :3].min(0).tolist(), data[:, :3].max(0).tolist()
            small = len(data) < 65536
            accessors.append({"bufferView": store(new.astype(np.uint16 if small else np.uint32).tobytes(), 34963), "componentType": 5123 if small else 5125, "count": len(new), "type": "SCALAR"})
            primitives.append({"attributes": {"POSITION": first, "NORMAL": first + 1, "TEXCOORD_0": first + 2}, "indices": first + 3, "material": int(material)})
        meshes.append({"name": name, "primitives": primitives})
        nodes.append({"name": name, "mesh": len(meshes) - 1})
    images = []
    for name, shown in (("brewery colours", mm.table()), ("brewery picture", picture())):
        png = io.BytesIO()
        shown.save(png, "PNG")
        images.append({"bufferView": store(png.getvalue()), "mimeType": "image/png", "name": name})
    doc = {"asset": {"version": "2.0", "generator": "Based make_brewery.py"}, "scene": 0, "scenes": [{"nodes": list(range(len(nodes)))}], "nodes": nodes,
           "meshes": meshes, "accessors": accessors, "bufferViews": views, "buffers": [{"byteLength": len(blob) + (-len(blob) % 4)}],
           "images": images, "samplers": [{}], "textures": [{"sampler": 0, "source": 0}, {"sampler": 0, "source": 1}], "materials": materials}
    text = json.dumps(doc, separators=(",", ":")).encode()
    text += b" " * (-len(text) % 4)
    blob.extend(b"\0" * (-len(blob) % 4))
    with open(path, "wb") as f:
        f.write(struct.pack("<4sII", b"glTF", 2, 12 + 8 + len(text) + 8 + len(blob)))
        f.write(struct.pack("<I4s", len(text), b"JSON") + text)
        f.write(struct.pack("<I4s", len(blob), b"BIN\0") + bytes(blob))


def view(model, size, yaw, pitch, fill=.86):
    """Draws the model with a depth buffer, light from the upper left and the game's left and right."""
    over = 3
    n = size * over
    look = turn([1, 0, 0], pitch) @ turn([0, 1, 0], yaw)
    flip = np.array([-1, 1, 1])
    points = np.array([t[0] for t in model.tris]) @ look.T * flip
    normals = smooth(np.concatenate([t[0] for t in model.tris])).reshape(-1, 3, 3) @ look.T * flip
    lo, hi = points.reshape(-1, 3).min(0), points.reshape(-1, 3).max(0)
    scale = n * fill / max(hi[0] - lo[0], hi[1] - lo[1])
    middle = (lo + hi) / 2
    light, eye = unit(np.array([-.45, .75, .55])), np.array([0, 0, 1.0])
    bounce = unit(light + eye)
    table, shown = np.array(mm.table().convert("RGB"), float), np.array(picture(), float)
    colour, depth = np.zeros((n, n, 4)), np.full((n, n), -1e9)
    cell = mm.SIZE // mm.COLUMNS
    for i, (_, column, row) in enumerate(model.tris):
        p = points[i]
        x, y = n / 2 + (p[:, 0] - middle[0]) * scale, n / 2 - (p[:, 1] - middle[1]) * scale
        x0, x1, y0, y1 = max(int(x.min()), 0), min(int(x.max()) + 2, n), max(int(y.min()), 0), min(int(y.max()) + 2, n)
        area = (x[1] - x[0]) * (y[2] - y[0]) - (x[2] - x[0]) * (y[1] - y[0])
        if abs(area) < 1e-9 or x1 <= x0 or y1 <= y0:
            continue
        gx, gy = np.meshgrid(np.arange(x0, x1) + .5, np.arange(y0, y1) + .5)
        b1 = ((gx - x[0]) * (y[2] - y[0]) - (x[2] - x[0]) * (gy - y[0])) / area
        b2 = ((x[1] - x[0]) * (gy - y[0]) - (gx - x[0]) * (y[1] - y[0])) / area
        b0 = 1 - b1 - b2
        z = b0 * p[0, 2] + b1 * p[1, 2] + b2 * p[2, 2]
        hit = (b0 >= -1e-6) & (b1 >= -1e-6) & (b2 >= -1e-6) & (z > depth[y0:y1, x0:x1])
        if not hit.any():
            continue
        if column == PICTURE:
            uv = np.array(row, float)
            u, v = b0 * uv[0, 0] + b1 * uv[1, 0] + b2 * uv[2, 0], b0 * uv[0, 1] + b1 * uv[1, 1] + b2 * uv[2, 1]
            texel = shown[np.clip((v * 1024).astype(int), 0, 1023), np.clip((u * 1024).astype(int), 0, 1023)]
            hit &= texel[..., 3] > 128
            base = texel[..., :3]
            shine = MATTE
        else:
            base = np.broadcast_to(table[int(row * (mm.SIZE - 1)), column * cell + cell // 2], z.shape + (3,))
            shine = SHINE.get(NAME[column], MATTE)
        nn = b0[..., None] * normals[i, 0] + b1[..., None] * normals[i, 1] + b2[..., None] * normals[i, 2]
        nn = nn / np.maximum(np.linalg.norm(nn, axis=2, keepdims=True), 1e-9)
        nn = np.where(nn[..., 2:3] < 0, -nn, nn)
        lit = .46 + .74 * np.clip(nn @ light, 0, 1)
        gloss = np.clip(nn @ bounce, 0, 1) ** (6 + 90 * (1 - shine[1]) ** 2) * (1 - shine[1]) * 190
        rgb = np.clip(base * lit[..., None] * 1.2 + gloss[..., None], 0, 255)
        colour[y0:y1, x0:x1][hit] = np.dstack([rgb, np.full(z.shape, 255.0)])[hit]
        depth[y0:y1, x0:x1][hit] = z[hit]
    return Image.fromarray(colour.astype(np.uint8), "RGBA").resize((size, size), Image.LANCZOS)


# Where the moving parts are in the station; C# holds the same numbers (BrewModels.cs).
PLACES = {
    "kettle": [("crank", (MILL[0] + .061, 1.085, MILL[2] + .24), None), ("valve", (-.66, .98, -.40 + .105), None), ("knob", (.34, .30, .428), None),
               ("needle", (0, .8014, .372 + .009), None), ("paddle", (.16, .56, -.10), turn([0, 0, 1], -14) @ turn([1, 0, 0], -10)), ("mash", (0, .82, KETTLE_Z), np.diag([.76, 1, .76]))],
    "barrel": [("tap", TAP, None), ("taphandle", TAP + [0, .050, .079], None), ("airlock", (0, AXIS_Y + .366, -.09), None), ("airlockglass", (0, AXIS_Y + .366, -.09), None),
               ("mallet", (-.52, .0, .30), turn([0, 0, 1], 9)), ("crate", (0, 0, 0), None), ("beer-open", (0, .197, TAP[2] + .108), None)],
}


def whole(models, name):
    m = Model()
    m.add(models[name], np.eye(4))
    for part, at, spin in PLACES[name]:
        m.add(models[part], matrix(np.eye(3) if spin is None else spin, at))
    if name == "barrel":
        for i in range(3):
            for j in range(4):
                if i * 4 + j < 8:
                    m.add(models["beer"], matrix(at=CRATE + [(i - 1) * SLOT, .002, (j - 1.5) * SLOT]))
    else:
        m.add(models["wort"], matrix(at=(-.66, .287, .07)))
    return m


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--sheet")
    args = parser.parse_args()
    models = {"kettle": kettle(), "mash": mash(), "crank": crank(), "valve": valve(), "knob": knob(), "needle": needle(), "paddle": paddle(),
              "barrel": barrel(), "cork": cork(), "tap": tap(), "taphandle": taphandle(), "mallet": mallet(), "airlock": airlock(),
              "airlockglass": airlockglass(), "crate": crate(), "wort": wort(), "beer": beer(), "beer-open": beeropen(), "recipe": recipe()}
    wrong = {name: count for name, count in ((n, mm.inside_out(m)) for n, m in models.items()) if count}
    if wrong:
        raise SystemExit("inside out: %s" % wrong)
    write_glb(os.path.join(HERE, "brewery.glb"), models)
    for name, model in models.items():
        print("%-13s %5d triangles" % (name, len(model.tris)))
    full = {name: whole(models, name) for name in PLACES}
    view(models["wort"], 512, 20, 34).save(os.path.join(HERE, "icon-wort.png"))
    view(models["beer"], 512, 0, 8).save(os.path.join(HERE, "icon-beer.png"))
    view(models["recipe"], 512, 180, 82).save(os.path.join(HERE, "icon-recipe.png"))
    view(full["kettle"], 512, 24, 18).save(os.path.join(HERE, "icon-brewkettle.png"))
    view(full["barrel"], 512, 30, 16).save(os.path.join(HERE, "icon-beerbarrel.png"))
    if args.sheet:
        cell = 620
        shown = [("kettle", full["kettle"], 24, 18), ("kettle, from the player", full["kettle"], 0, 35), ("kettle, from behind", full["kettle"], 205, 18),
                 ("barrel", full["barrel"], 30, 16), ("barrel, from the player", full["barrel"], 0, 12), ("barrel, from behind", full["barrel"], 215, 20),
                 ("wort", models["wort"], 20, 34), ("beer", models["beer"], 0, 8), ("beer-open", models["beer-open"], 0, 8), ("recipe", models["recipe"], 180, 82), ("mallet", models["mallet"], 40, 10), ("tap", models["tap"], 60, 20)]
        sheet = Image.new("RGB", (cell * 3, (cell + 18) * 4), (150, 156, 160))
        draw = ImageDraw.Draw(sheet)
        for i, (name, model, yaw, pitch) in enumerate(shown):
            x, y = i % 3 * cell, i // 3 * (cell + 18)
            one = view(model, cell, yaw, pitch, .92)
            sheet.paste(one, (x, y + 18), one)
            draw.text((x + 6, y + 4), name, fill=(20, 20, 20))
        sheet.save(args.sheet)


if __name__ == "__main__":
    main()
