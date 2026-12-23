"""Builds the Daily Bread models and icons.

Writes next to itself:
  bread.glb         one node per model: rye-1 .. rye-12 (the growth stages), ear-00 .. ear-19 (the ears of the ripe plant,
                    each at its place in it, with the top of its stalk and its origin at its foot), sheaf (the harvested
                    item), kernel (one ear lying flat, for the oven's tray), loaf, loaf-raw (without its cross), cut-0 and
                    cut-1 (the two cuts alone), knife, chunk, sack (the seed sack), cross,
                    candlestand, podium and brazier (the church of 1971 and the decor it leaves)
  icon-<name>.png   512 px icons with a transparent background
  seed-label.png    the label of the seed's vial, laid out like the game's seed labels
With --sheet <file.png> also a contact sheet of every model, for looking at them.

One material and one small colour table; every face picks its colour by its texture coordinate: the column is the kind of
surface, the row how ripe or how light it is.

    python -I Assets/barn/make_models.py [--sheet out.png]
"""
import argparse
import io
import json
import math
import os
import random
import struct

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
STAGES = 12
STALKS = 20
HEIGHT = .60
COLUMN = {"leaf": 0, "stalk": 1, "grain": 2, "ergot": 3, "awn": 4, "crust": 5, "crumb": 6, "string": 7,
          "wood": 8, "iron": 9, "wax": 10, "coal": 11, "steel": 12}
COLUMNS = 16
# Row 0 (young, dark) to row 1 (ripe, light).
COLOURS = {
    "leaf": [(66, 104, 38), (92, 124, 50), (134, 132, 66), (148, 126, 74)],
    "stalk": [(88, 122, 52), (116, 136, 66), (158, 142, 86), (168, 146, 96)],
    "grain": [(92, 116, 60), (74, 70, 52), (52, 44, 42), (72, 60, 52)],
    "ergot": [(30, 20, 34), (38, 24, 44), (50, 32, 56), (66, 44, 70)],
    "awn": [(112, 134, 70), (104, 96, 66), (96, 80, 60), (120, 100, 74)],
    "crust": [(48, 32, 22), (70, 46, 30), (94, 63, 41), (122, 84, 55)],
    "crumb": [(92, 66, 44), (116, 86, 58), (150, 118, 82), (186, 160, 122)],
    "string": [(92, 82, 64), (116, 104, 84), (140, 127, 104), (164, 150, 124)],
    "wood": [(34, 23, 16), (54, 37, 25), (78, 55, 37), (104, 76, 52)],
    "iron": [(20, 20, 22), (34, 34, 37), (52, 51, 53), (78, 74, 70)],
    "wax": [(120, 98, 66), (164, 140, 98), (200, 180, 136), (226, 210, 172)],
    "steel": [(70, 72, 76), (112, 116, 122), (150, 155, 162), (196, 201, 208)],
    "coal": [(12, 10, 10), (40, 18, 12), (150, 48, 14), (255, 150, 40)],
}
SIZE = 256
CELL = SIZE // COLUMNS


def table():
    pixels = np.zeros((SIZE, SIZE, 3), np.uint8)
    for name, column in COLUMN.items():
        stops = np.array(COLOURS[name], float)
        for y in range(SIZE):
            f = y / (SIZE - 1) * (len(stops) - 1)
            k = min(int(f), len(stops) - 2)
            pixels[y, column * CELL:(column + 1) * CELL] = stops[k] + (stops[k + 1] - stops[k]) * (f - k)
    return Image.fromarray(pixels)


class Model:
    def __init__(self):
        self.tris = []  # (three points, column, row)

    def tri(self, a, b, c, kind, row):
        self.tris.append((np.array([a, b, c], float), COLUMN[kind], min(max(row, .02), .98)))

    def quad(self, a, b, c, d, kind, row):
        self.tri(a, b, c, kind, row)
        self.tri(a, c, d, kind, row)

    def add(self, other, matrix):
        for points, column, row in other.tris:
            self.tris.append((points @ matrix[:3, :3].T + matrix[:3, 3], column, row))


def unit(v):
    return v / max(np.linalg.norm(v), 1e-9)


def frame(direction):
    d = unit(np.array(direction, float))
    side = unit(np.cross(d, [0, 0, 1] if abs(d[2]) < .9 else [1, 0, 0]))
    return side, unit(np.cross(d, side)), d


def matrix(rotation=np.eye(3), at=(0, 0, 0), scale=1.0):
    m = np.eye(4)
    m[:3, :3] = np.array(rotation) * scale
    m[:3, 3] = at
    return m


def turn(axis, degrees):
    a = math.radians(degrees)
    c, s = math.cos(a), math.sin(a)
    x, y, z = unit(np.array(axis, float))
    return np.array([[c + x * x * (1 - c), x * y * (1 - c) - z * s, x * z * (1 - c) + y * s],
                     [y * x * (1 - c) + z * s, c + y * y * (1 - c), y * z * (1 - c) - x * s],
                     [z * x * (1 - c) - y * s, z * y * (1 - c) + x * s, c + z * z * (1 - c)]])


def tube(m, path, radii, kind, rows, sides=4):
    rings = []
    for i, p in enumerate(path):
        ahead = path[min(i + 1, len(path) - 1)] - path[max(i - 1, 0)]
        u, v, _ = frame(ahead)
        rings.append([p + (u * math.cos(2 * math.pi * k / sides) + v * math.sin(2 * math.pi * k / sides)) * radii[i] for k in range(sides)])
    for i in range(len(path) - 1):
        for k in range(sides):
            n = (k + 1) % sides
            m.quad(rings[i][k], rings[i][n], rings[i + 1][n], rings[i + 1][k], kind, rows[i])


def blade(m, foot, heading, length, width, droop, row, parts=6):
    """A leaf: a ribbon with a fold along its middle that rises, then hangs over."""
    out = np.array([math.cos(heading), 0, math.sin(heading)])
    side = np.array([-out[2], 0, out[0]])
    previous = None
    for i in range(parts + 1):
        t = i / parts
        p = foot + out * length * (t * .55 + t * t * droop * .4) + np.array([0, 1, 0]) * length * (t * .85 - t * t * droop)
        w = width * (min(1, t * 6 + .35) if t < .5 else (1 - (t - .5) * 2) ** .8)
        ring = (p + side * w * .5 + np.array([0, w * .25, 0]), p, p - side * w * .5 + np.array([0, w * .25, 0]))
        if previous:
            for a in range(2):
                m.quad(ring[a], ring[a + 1], previous[a + 1], previous[a], "leaf", row + t * .18)
        previous = ring


def grain(m, at, direction, length, width, kind, row):
    u, v, d = frame(direction)
    foot, tip, belly = at, at + d * length, at + d * length * .42
    ring = [belly + u * width, belly + v * width * .8, belly - u * width, belly - v * width * .8]
    for k in range(4):
        n = (k + 1) % 4
        m.tri(foot, ring[n], ring[k], kind, row + k * .06)
        m.tri(ring[k], ring[n], tip, kind, row + .1 + k * .06)


def ear(seed=0, stalk=.10, ripe=1.0, scale=1.0, spikes=8):
    """An ear on the top of its stalk, foot at the origin, growing up. Some grains are ergot: long black horns."""
    r = random.Random(1000 + seed)
    m = Model()
    lean = r.uniform(.10, .24)
    length = .085 * scale
    bend = lambda t: np.array([lean * .10 * t * t, stalk * min(t * 2, 1) + length * max(t * 2 - 1, 0), 0])
    path = [bend(t) for t in np.linspace(0, 1, 9)]
    tube(m, path, [.0024] * 5 + [.0020] * 4, "stalk", [.55 + .35 * ripe] * 9)
    horns = set(r.sample(range(spikes * 4), 4)) if ripe > .8 else set()
    for i in range(spikes):
        t = .5 + (i + .3) / spikes * .5
        p, ahead = bend(t), unit(bend(min(t + .03, 1.02)) - bend(t - .03))
        u, v, _ = frame(ahead)
        for k in range(4):
            a = math.pi / 2 * k + (i % 2) * math.pi / 4
            out = u * math.cos(a) + v * math.sin(a)
            size = scale * (1 - .35 * abs(i / (spikes - 1) - .4))
            if i * 4 + k in horns:
                knee = p + (out * .008 + ahead * .006) * scale
                tube(m, [p, knee, knee + (out * .005 + ahead * .010) * scale, knee + (out * .003 + ahead * .019) * scale],
                     [.0026 * scale, .0029 * scale, .0022 * scale, .0004], "ergot", [.25, .5, .7, .8], 5)
                continue
            grain(m, p + out * .0015, ahead + out * .55, .0165 * size, .0042 * size, "grain", .25 + .45 * ripe)
            tip = p + unit(ahead + out * .55) * .0155 * size
            end = tip + unit(ahead + out * .32) * r.uniform(.030, .046) * size
            w = frame(end - tip)[0] * .0009
            m.tri(tip - w, tip + w, end, "awn", .35 + .5 * ripe)
    return m


def spots():
    """Feet of the stalks in the pot, spread evenly, and how each one leans."""
    r = random.Random(7)
    out = []
    for i in range(STALKS):
        a, d = i * 2.39996, .115 * math.sqrt((i + .6) / STALKS)
        out.append((np.array([math.cos(a) * d, 0, math.sin(a) * d]), a + r.uniform(-.5, .5), r.uniform(.88, 1.06), r.uniform(.05, .13)))
    return out


def stalk_path(foot, heading, tall, lean, cut=1.0, parts=5):
    out = np.array([math.cos(heading), 0, math.sin(heading)])
    return [foot + np.array([0, tall * t, 0]) + out * lean * t * t for t in np.linspace(0, cut, parts)]


EAR_FROM = .74
# Different ears; the ripe plant repeats them.
EARS = 5


def sites():
    """Where each ear's foot sits in the ripe plant, and its heading in degrees round the upright axis."""
    places = []
    for foot, heading, tall, lean in spots():
        end = stalk_path(foot, heading, HEIGHT * tall, lean, EAR_FROM)[-1]
        places.append((end, -math.degrees(heading)))
    return places


def rye(stage):
    m = Model()
    r = random.Random(40)
    grown = stage / STAGES
    tall = HEIGHT * (1 - (1 - grown) ** 1.6)
    ripe = max(0, (grown - .62) / .38)
    for i, (foot, heading, size, lean) in enumerate(spots()):
        # Later shoots come up while the first ones grow.
        started = min(1, max(0, (grown - (i % 5) * .035) * 1.12)) if stage < STAGES else 1
        turns = [r.uniform(0, 6.28) for _ in range(4)]
        shades = [r.uniform(0, .14) for _ in range(5)]
        if started <= .02:
            continue
        height = tall * size * (started if stage < 5 else 1)
        if stage >= 3:
            path = stalk_path(foot, heading, height, lean * grown, EAR_FROM if stage >= 9 else .9)
            tube(m, path, [.0042, .0038, .0034, .0030, .0026], "stalk", [.08 + shades[0] + .75 * ripe + k * .03 for k in range(5)], 4)
        leaves = 3 if stage >= 6 else 2
        for k in range(leaves):
            at = 0 if stage < 3 else (.06, .30, .52)[k]
            spot = foot + np.array([0, height * at, 0]) + np.array([math.cos(heading), 0, math.sin(heading)]) * lean * grown * at * at
            long = (.05 + .24 * min(1, grown * 1.5)) * (1 - .18 * k) * (.8 + .4 * shades[k] / .14)
            blade(m, spot, turns[k], long, .006 + .007 * min(1, grown * 1.6), .30 + .55 * grown, .05 + shades[k + 1] + (.62 if k == 0 else .42) * ripe)
        # The ears show from stage nine and darken; in the last stage they are parts of their own, which can be picked.
        if 9 <= stage < STAGES:
            end = path[-1]
            m.add(ear(i, .10, (stage - 8) / 4 * .8, .55 + .13 * (stage - 8), 6), matrix(turn([0, 1, 0], -math.degrees(heading)), end))
    return m


def sheaf():
    """Three ears tied with a string, lying along z, resting on y 0."""
    m = Model()
    lay = turn([1, 0, 0], 90)
    for seed, (x, y, angle, spin) in enumerate([(-.010, .014, -7, 0), (.010, .014, 8, 120), (.001, .026, 1, 240)]):
        m.add(ear(seed + 30, .11), matrix(turn([0, 1, 0], angle) @ lay @ turn([0, 1, 0], spin), (x, y, -.10)))
    ring = [np.array([math.cos(a) * .017, .019 + math.sin(a) * .014, -.035]) for a in np.linspace(0, 2 * math.pi, 9)]
    for k in (0, .005, .010):
        tube(m, [p + np.array([0, 0, k]) for p in ring], [.0028] * 9, "string", [.3 + k * 40] * 9, 4)
    return m


def kernel():
    m = Model()
    m.add(ear(50, .025, 1, 1.0), matrix(turn([1, 0, 0], 90) @ turn([0, 1, 0], 40), (0, .012, -.055)))
    return m


def dome(x, z, radius, height):
    d = min(1, math.hypot(x, z) / radius)
    return height * (1 - d ** 2.6) ** .55


def loaf(crust=True, cuts=(0, 1)):
    """A round black loaf with a cross cut into its top; or only the crust, or only one of the cuts."""
    m = Model()
    radius, height, around, rings = .085, .062, 26, 9
    r = random.Random(3)
    dents = [r.uniform(.965, 1.03) for _ in range(around)]

    def point(ring, k):
        d = math.sin(ring / rings * math.pi / 2) * radius
        a = 2 * math.pi * k / around
        d *= 1 + (dents[k % around] - 1) * ring / rings
        x, z = math.cos(a) * d, math.sin(a) * d
        return np.array([x, .006 + dome(x, z, radius * 1.03, height) if ring < rings else .010, z])

    for ring in range(rings if crust else 0):
        for k in range(around):
            row = .75 - .55 * ring / rings + (hash((ring * 7 + k * 13) % 11) / 11 - .5) * .22
            m.quad(point(ring, k + 1), point(ring + 1, k + 1), point(ring + 1, k), point(ring, k), "crust", row)
    for k in range(around if crust else 0):
        a, b = point(rings, k), point(rings, k + 1)
        low = lambda p: np.array([p[0] * .90, 0, p[2] * .90])
        m.quad(b, low(b), low(a), a, "crust", .12)
        m.tri(low(b), np.zeros(3), low(a), "crust", .05)
    # The two cuts: a pale furrow between two burst edges, laid over the dome.
    for axis in cuts:
        reach, parts = (.052 if axis == 0 else .064), 12
        shift = 0 if axis else .010
        for lo, hi, lift, kind, row in ((-.0075, .0075, .0012, "crumb", .72), (-.0105, -.0070, .0030, "crust", .95), (.0070, .0105, .0030, "crust", .95)):
            line = []
            for i in range(parts + 1):
                s = -reach + 2 * reach * i / parts
                thin = math.sqrt(max(0, 1 - (s / reach) ** 4))
                pair = []
                for w in (lo * thin, hi * thin):
                    x, z = (s, w + shift) if axis == 0 else (w, s)
                    pair.append(np.array([x, .006 + dome(x, z, radius * 1.03, height) + lift + axis * .0006, z]))
                line.append(pair)
            for i in range(parts):
                near, far = line[i], line[i + 1]
                corners = (near[0], near[1], far[1], far[0]) if axis == 0 else (near[0], far[0], far[1], near[1])
                m.quad(*corners, kind, row + (i % 3 - 1) * .08)
    return m


def knife():
    """A bread knife: its tip at the origin, the blade along +y, the edge towards +x."""
    m = Model()
    steps = 9
    def section(i):
        y = .19 * i / steps
        wide = .006 + .020 * min(1, i / 3) ** .6
        return y, wide
    for i in range(steps):
        (y0, w0), (y1, w1) = section(i), section(i + 1)
        for z in (-1, 1):
            back0, back1 = np.array([-.010, y0, z * .0012]), np.array([-.010, y1, z * .0012])
            edge0, edge1 = np.array([-.010 + w0, y0, 0]), np.array([-.010 + w1, y1, 0])
            m.quad(*((back0, edge0, edge1, back1) if z > 0 else (back0, back1, edge1, edge0)), "steel", .92 if i % 2 else .78)
        m.quad(np.array([-.010, y0, .0012]), np.array([-.010, y1, .0012]), np.array([-.010, y1, -.0012]), np.array([-.010, y0, -.0012]), "steel", .45)
    block(m, (-.012, .186, -.006), (.014, .202, .006), "iron", .75)
    for i in range(3):
        block(m, (-.011, .200 + i * .035, -.008), (.011, .200 + (i + 1) * .035 + .001, .008), "wood", .62 + .12 * (i % 2), .002)
    return m


def chunk():
    """A torn piece of bread: crust on top, crumb at the torn sides."""
    m = Model()
    r = random.Random(12)
    top = [np.array([math.cos(a) * .026 * r.uniform(.8, 1.15), .024 + r.uniform(-.003, .003), math.sin(a) * .021 * r.uniform(.8, 1.15)]) for a in np.linspace(0, 2 * math.pi, 8)[:-1]]
    foot = [np.array([p[0] * r.uniform(.8, 1.1), 0, p[2] * r.uniform(.8, 1.1)]) for p in top]
    peak, base = np.array([0, .030, 0]), np.zeros(3)
    for k in range(7):
        n = (k + 1) % 7
        m.tri(peak, top[n], top[k], "crust", .35 + .06 * k)
        m.tri(base, foot[k], foot[n], "crust", .15)
        m.quad(top[k], top[n], foot[n], foot[k], "crumb", .25 + .09 * (k % 4))
    return m


def sack():
    """A small old sack of seed, its top rolled down, slumped against something behind it (-x is its front)."""
    m = Model()
    r = random.Random(71)
    around, levels = 22, 11
    top, wide, deep = .30, .150, .115

    def ring(level):
        t = level / levels
        belly = .86 + .22 * math.sin(math.pi * min(1, t * 1.15)) - .20 * t * t
        out = []
        for k in range(around):
            a = 2 * math.pi * k / around
            fold = 1 + .035 * math.sin(a * 5 + t * 4) + .02 * math.sin(a * 9 - t * 7)
            x, z = math.cos(a) * deep * belly * fold + .025 * t * t, math.sin(a) * wide * belly * fold
            out.append(np.array([x, top * t * (1 - .06 * math.cos(a)), z]))
        return out

    rings = [ring(k) for k in range(levels + 1)]
    for i in range(levels):
        for k in range(around):
            n = (k + 1) % around
            weave = .45 + .16 * math.sin(k * 2.4 + i) + r.uniform(-.10, .10) - (.18 if i == 0 else 0)
            m.quad(rings[i][k], rings[i + 1][k], rings[i + 1][n], rings[i][n], "string", weave)
    # The rolled rim, and the seed inside it as a low heap.
    middle = sum(rings[-1]) / around
    rim = [p + (p - middle) * .02 for p in rings[-1]] + [rings[-1][0] + (rings[-1][0] - middle) * .02]
    tube(m, rim, [.013 + .003 * math.sin(k * 1.7) for k in range(around + 1)], "string", [.62 + .1 * math.sin(k) for k in range(around + 1)], 6)
    heap = [[middle + (p - middle) * f + np.array([0, lift, 0]) for p in rings[-1]] for f, lift in ((.98, -.030), (.62, -.008), (.28, .006))]
    for low, high in zip(heap, heap[1:]):
        for k in range(around):
            m.quad(low[k], high[k], high[(k + 1) % around], low[(k + 1) % around], "ergot", r.uniform(.05, .30))
    for k in range(around):
        m.tri(heap[-1][k], middle + np.array([0, .009, 0]), heap[-1][(k + 1) % around], "ergot", r.uniform(.05, .30))
    for _ in range(170):
        a, d = r.uniform(0, 6.28), math.sqrt(r.random()) * .9
        spot = middle + np.array([math.cos(a) * deep * .80 * d, .008 - .034 * d * d, math.sin(a) * wide * .80 * d])
        grain(m, spot, [r.uniform(-1, 1), r.uniform(-.1, .35), r.uniform(-1, 1)], .011, .0024, "ergot" if r.random() < .6 else "grain", r.uniform(.3, .9))
    # A few lie before it.
    for _ in range(26):
        spot = np.array([-deep - r.uniform(-.005, .05), .0025, r.uniform(-.12, .12)])
        grain(m, spot, [r.uniform(-1, 1), 0, r.uniform(-1, 1)], .011, .0024, "ergot" if r.random() < .6 else "grain", r.uniform(.3, .9))
    return m


def block(m, low, high, kind, row, wear=0.0, rng=None, bevel=.0):
    """A box; wear moves its corners a little, bevel cuts its long edges."""
    x0, y0, z0 = low
    x1, y1, z1 = high
    corners = [np.array(p, float) for p in ((x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1), (x0, y1, z0), (x1, y1, z0), (x1, y1, z1), (x0, y1, z1))]
    if rng and wear:
        corners = [p + np.array([rng.uniform(-wear, wear) for _ in range(3)]) for p in corners]
    for face, shade in (((0, 1, 2, 3), -.10), ((4, 7, 6, 5), .12), ((0, 4, 5, 1), .0), ((1, 5, 6, 2), .05), ((2, 6, 7, 3), -.03), ((3, 7, 4, 0), .02)):
        m.quad(*[corners[i] for i in face], kind, row + shade)


def disc(m, y, radius, sides, kind, row, turned=0.0, up=True):
    ring = [np.array([math.cos(2 * math.pi * k / sides + turned) * radius, y, math.sin(2 * math.pi * k / sides + turned) * radius]) for k in range(sides)]
    centre = np.array([0, y, 0.0])
    for k in range(sides):
        a, b = ring[k], ring[(k + 1) % sides]
        m.tri(centre, b, a, kind, row + .05 * math.sin(k * 2.1)) if up else m.tri(centre, a, b, kind, row)
    return ring


def cross():
    """A cross of two hewn beams, 1.6 m tall, upright, its middle at half height; its back lies in the plane z = 0."""
    m = Model()
    r = random.Random(19)
    # Each beam in lengths, so the grain changes along it.
    for i in range(6):
        y = -.80 + i * 1.6 / 6
        block(m, (-.062, y, .0), (.062, y + 1.6 / 6 + .001, .075), "wood", .82 + r.uniform(-.14, .14), .003, r)
    for i in range(4):
        x = -.46 + i * .23
        block(m, (x, .24, .012), (x + .231, .36, .092), "wood", .90 + r.uniform(-.10, .10), .003, r)
    # Rope round the crossing and four nails.
    for a in (45, -45):
        side = turn([0, 0, 1], a)
        for k in range(3):
            path = [side @ np.array([(k - 1) * .022, v, 0]) + np.array([0, .30, z]) for v, z in ((-.10, .06), (-.085, .098), (.085, .098), (.10, .06))]
            tube(m, path, [.010] * 4, "string", [.35 + .1 * k] * 4, 5)
    for x, y in ((0, .72), (0, -.70), (-.40, .30), (.40, .30)):
        block(m, (x - .011, y - .011, .07), (x + .011, y + .011, .104 if y == .30 else .086), "iron", .7)
    return m


# Where the five candles of the stand end: x, y, z of each wick's foot. C# puts the flames there (BarnDecor.Tips).
TIPS = [(0, 1.46, 0), (.20, 1.33, 0), (-.20, 1.36, 0), (.36, 1.20, 0), (-.36, 1.16, 0)]


def candle(m, foot, top, radius, rng):
    foot = np.array(foot, float)
    tall = top - foot[1]
    tube(m, [foot, foot + [0, tall * .5, 0], foot + [0, tall * .94, 0], foot + [0, tall, 0]], [radius * 1.04, radius, radius * .97, radius * .72], "wax", [.45, .62, .80, .92], 9)
    crown = [foot + np.array([math.cos(a) * radius * .72, tall, math.sin(a) * radius * .72]) for a in np.linspace(0, 2 * math.pi, 9, endpoint=False)]
    for k in range(9):
        m.tri(foot + np.array([0, tall - radius * .25, 0]), crown[(k + 1) % 9], crown[k], "wax", .97)
    tube(m, [foot + [0, tall - radius * .3, 0], foot + [.002, tall + .014, .001]], [.0022, .0018], "coal", [.05, .10], 4)
    for _ in range(4):
        a, run = rng.uniform(0, 6.28), rng.uniform(.3, .85) * tall
        at = foot + np.array([math.cos(a) * radius, tall - .004, math.sin(a) * radius])
        tube(m, [at, at - [0, run * .5, 0], at - [0, run, 0], at - [0, run + .006, 0]], [radius * .16, radius * .20, radius * .30, .001], "wax", [.86, .78, .70, .66], 5)


def candlestand():
    """A wrought candle stand for five candles on three feet."""
    m = Model()
    r = random.Random(5)
    for k in range(3):
        a = 2 * math.pi * k / 3 + .5
        out = np.array([math.cos(a), 0, math.sin(a)])
        path = [np.array([0, .20, 0]) + out * .012, np.array([0, .17, 0]) + out * .09, np.array([0, .06, 0]) + out * .17, np.array([0, .014, 0]) + out * .215, np.array([0, .020, 0]) + out * .245]
        tube(m, path, [.012, .012, .011, .012, .008], "iron", [.45, .5, .42, .38, .4], 6)
    tube(m, [np.array([0, y, 0]) for y in (.16, .20, .24, .60, .64, .68, 1.10, 1.16, 1.24)], [.014, .026, .014, .012, .024, .012, .012, .022, .012], "iron", [.4, .6, .45, .42, .62, .45, .42, .6, .45], 8)
    for (x, top, z), length in zip(TIPS, (.20, .17, .20, .15, .11)):
        dish = top - length
        if x:
            s = math.copysign(1, x)
            path = [np.array([0, dish - .20 + abs(x) * .1, 0]), np.array([s * abs(x) * .45, dish - .20, 0]), np.array([x * .92, dish - .13, 0]), np.array([x, dish - .02, 0])]
            tube(m, path, [.009] * 4, "iron", [.42, .5, .45, .5], 6)
        tube(m, [np.array([x, dish - .022, z]), np.array([x, dish - .008, z]), np.array([x, dish, z])], [.010, .045, .047], "iron", [.4, .55, .7], 10)
        ring = [np.array([x + math.cos(a) * .047, dish, z + math.sin(a) * .047]) for a in np.linspace(0, 2 * math.pi, 10, endpoint=False)]
        for k in range(10):
            m.tri(np.array([x, dish - .003, z]), ring[(k + 1) % 10], ring[k], "wax", .35 + .1 * math.sin(k))
        candle(m, (x, dish - .003, z), top, .021, r)
    return m


def podium():
    """A round platform of two steps of planks, 4.2 m across and 36 cm high."""
    m = Model()
    r = random.Random(33)
    sides = 24
    for low, high, radius in ((.0, .18, 2.10), (.18, .36, 1.72)):
        for k in range(sides):
            a, b = 2 * math.pi * k / sides, 2 * math.pi * (k + 1) / sides
            p = [np.array([math.cos(t) * radius, y, math.sin(t) * radius]) for t, y in ((a, low), (b, low), (b, high), (a, high))]
            m.quad(p[0], p[3], p[2], p[1], "wood", .22 + r.uniform(-.08, .10))
        # The top in boards along x, each clipped to the round.
        wide, count = .19, int(math.ceil(2 * radius / .19))
        for i in range(count):
            z0, z1 = -radius + i * wide, min(radius, -radius + (i + 1) * wide)
            def half(z):
                return math.sqrt(max(0.0, radius * radius - z * z)) * .998
            row = .40 + r.uniform(-.14, .14)
            top = high - r.uniform(0, .004)
            gap = .003
            z0, z1 = z0 + gap, z1 - gap
            parts = 6
            for q in range(parts):
                za, zb = z0 + (z1 - z0) * q / parts, z0 + (z1 - z0) * (q + 1) / parts
                ha, hb = half(za), half(zb)
                m.quad(np.array([-ha, top, za]), np.array([-hb, top, zb]), np.array([hb, top, zb]), np.array([ha, top, za]), "wood", row)
        disc(m, high - .012, radius * .995, sides, "coal", .02)
    return m


def brazier():
    """An iron fire bowl on three legs, 95 cm high, full of glowing coal."""
    m = Model()
    r = random.Random(12)
    sides = 14
    profile = [(.05, .60), (.20, .63), (.31, .72), (.36, .86), (.375, .86), (.335, .90)]
    rings = [[np.array([math.cos(2 * math.pi * k / sides) * q, y, math.sin(2 * math.pi * k / sides) * q]) for k in range(sides)] for q, y in profile]
    for i in range(len(rings) - 1):
        for k in range(sides):
            n = (k + 1) % sides
            m.quad(rings[i][k], rings[i][n], rings[i + 1][n], rings[i + 1][k], "iron", .34 + .06 * i + r.uniform(-.06, .06))
    for k in range(3):
        a = 2 * math.pi * k / 3 + .3
        out = np.array([math.cos(a), 0, math.sin(a)])
        tube(m, [out * .34 + [0, .84, 0], out * .30 + [0, .55, 0], out * .27 + [0, .25, 0], out * .36 + [0, .0, 0]], [.016, .018, .016, .014], "iron", [.5, .42, .45, .38], 6)
    disc(m, .82, .345, sides, "coal", .45)
    for _ in range(46):
        a, d = r.uniform(0, 6.28), math.sqrt(r.random()) * .30
        s = r.uniform(.03, .065)
        at = np.array([math.cos(a) * d, .83 + r.uniform(0, .05) * (1 - d / .4), math.sin(a) * d])
        lump = [at + np.array([r.uniform(-1, 1), r.uniform(-.5, 1), r.uniform(-1, 1)]) * s for _ in range(6)]
        row = r.choice([.05, .12, .5, .72, .92])
        for q in range(0, 6):
            m.tri(lump[q], lump[(q + 1) % 6], lump[(q + 2) % 6], "coal", row)
    return m


def font(size):
    for name in ("georgiab.ttf", "timesbd.ttf", "DejaVuSerif-Bold.ttf"):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            continue
    raise SystemExit("no serif font found for the seed label")


def paper(width, height, seed):
    noise = np.random.default_rng(seed)
    blotch = Image.fromarray((noise.random((height // 24 + 2, width // 24 + 2)) * 255).astype(np.uint8)).resize((width, height), Image.BICUBIC)
    grain_ = noise.random((height, width))
    tone = np.array(blotch, float) / 255 * .30 + grain_ * .10 + .62
    return Image.fromarray(np.clip(np.array([214, 190, 142])[None, None] * tone[..., None] * 1.12, 0, 255).astype(np.uint8))


def label():
    """The vial shows the band from a quarter to half of the height; the text sits right, where the vial's front is."""
    size = 1024
    image = Image.new("RGB", (size, size), (120, 100, 70))
    image.paste(paper(size, 280, 5), (0, 242))
    draw = ImageDraw.Draw(image)
    ink = (38, 26, 20)
    draw.rectangle((0, 262, size, 268), fill=ink)
    draw.rectangle((0, 494, size, 500), fill=ink)
    draw.text((828, 352), "RYE", font=font(104), fill=ink, anchor="mm")
    draw.text((828, 442), "1971", font=font(62), fill=(96, 30, 24), anchor="mm")
    return image.resize((512, 512), Image.LANCZOS)


def seed_icon():
    size, over = 512, 3
    n = size * over
    image = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    draw = ImageDraw.Draw(image)

    def box(x0, y0, x1, y1, radius, fill):
        draw.rounded_rectangle([v * over for v in (x0, y0, x1, y1)], radius * over, fill=fill)

    box(188, 100, 324, 470, 66, (196, 200, 200, 150))
    box(198, 110, 314, 460, 58, (222, 226, 226, 120))
    r = random.Random(9)
    for _ in range(46):
        a, d = r.uniform(0, 6.28), math.sqrt(r.random())
        x, y = 256 + math.cos(a) * d * 44, 424 + math.sin(a) * d * 24
        dx, dy = math.cos(r.uniform(0, 3.14)) * 11, r.uniform(-5, 5)
        tone = r.choice([(40, 26, 44), (54, 36, 58), (62, 50, 40)])
        draw.line([(x - dx) * over, (y - dy) * over, (x + dx) * over, (y + dy) * over], fill=tone + (255,), width=9 * over)
    band = paper(140 * over, 116 * over, 8).convert("RGBA")
    image.paste(band, (186 * over, 122 * over))
    for y in (128, 228):
        box(186, y, 326, y + 4, 0, (38, 26, 20, 255))
    draw.text((256 * over, 168 * over), "RYE", font=font(52 * over), fill=(38, 26, 20, 255), anchor="mm")
    draw.text((256 * over, 210 * over), "1971", font=font(30 * over), fill=(96, 30, 24, 255), anchor="mm")
    box(182, 44, 330, 124, 14, (52, 38, 30, 255))
    box(182, 44, 330, 70, 14, (74, 56, 44, 255))
    # Light from the left, shade on the right.
    shade = Image.new("L", (n, n), 0)
    ImageDraw.Draw(shade).rectangle((286 * over, 0, n, n), fill=70)
    shade = shade.filter(ImageFilter.GaussianBlur(26 * over))
    dark = Image.composite(Image.new("RGBA", (n, n), (0, 0, 0, 255)), image, shade)
    dark.putalpha(image.getchannel("A"))
    return dark.resize((size, size), Image.LANCZOS)


def inside_out(model):
    """How many closed parts of the model face inwards. The game lights such a part from the wrong side: its top is black in
    the sun."""
    key = lambda p: tuple(np.round(p, 6))
    parent = {}

    def root(k):
        while parent.setdefault(k, k) != k:
            parent[k] = parent[parent[k]]
            k = parent[k]
        return k

    for points, _, _ in model.tris:
        a, b, c = (key(p) for p in points)
        parent[root(b)] = root(a)
        parent[root(c)] = root(a)
    parts = {}
    for points, _, _ in model.tris:
        parts.setdefault(root(key(points[0])), []).append(points)
    wrong = 0
    for tris in parts.values():
        edges = {}
        for points in tris:
            k = [key(p) for p in points]
            for i in range(3):
                edge = frozenset((k[i], k[(i + 1) % 3]))
                edges[edge] = edges.get(edge, 0) + (len(edge) == 2)
        if any(count == 1 for count in edges.values()):
            continue
        middle = np.mean([p.mean(0) for p in tris], axis=0)
        wrong += sum(np.dot(p[0] - middle, np.cross(p[1] - middle, p[2] - middle)) for p in tris) < 0
    return wrong


def write_glb(path, models, placed):
    """placed: further nodes as (name, model's name, position, degrees round the upright axis)."""
    blob = bytearray()
    views, accessors, meshes, nodes = [], [], [], []

    def store(data, target=None):
        while len(blob) % 4:
            blob.append(0)
        views.append({"buffer": 0, "byteOffset": len(blob), "byteLength": len(data), **({"target": target} if target else {})})
        blob.extend(data)
        return len(views) - 1

    for name, model in models.items():
        points = np.concatenate([t[0] for t in model.tris]).astype(np.float32)
        corners = points.reshape(-1, 3, 3)
        normals = np.cross(corners[:, 1] - corners[:, 0], corners[:, 2] - corners[:, 0])
        normals /= np.maximum(np.linalg.norm(normals, axis=1, keepdims=True), 1e-12)
        normals = np.repeat(normals, 3, axis=0).astype(np.float32)
        uv = np.repeat(np.array([[(c + .5) / COLUMNS, row] for _, c, row in model.tris], np.float32), 3, axis=0)
        # The two triangles of a flat quad share its corners.
        _, first_of, index = np.unique(np.round(np.hstack([points, normals, uv]), 5), axis=0, return_index=True, return_inverse=True)
        points, normals, uv, index = points[first_of], normals[first_of], uv[first_of], index.reshape(-1)
        small = len(points) < 65536
        first = len(accessors)
        for data, kind in ((points, "VEC3"), (normals, "VEC3"), (uv, "VEC2")):
            accessors.append({"bufferView": store(data.tobytes(), 34962), "componentType": 5126, "count": len(points), "type": kind})
        accessors[first]["min"], accessors[first]["max"] = points.min(0).tolist(), points.max(0).tolist()
        accessors.append({"bufferView": store(index.astype(np.uint16 if small else np.uint32).tobytes(), 34963), "componentType": 5123 if small else 5125, "count": len(index), "type": "SCALAR"})
        meshes.append({"name": name, "primitives": [{"attributes": {"POSITION": first, "NORMAL": first + 1, "TEXCOORD_0": first + 2}, "indices": first + 3, "material": 0}]})
        if not any(m == name for _, m, _, _ in placed):
            nodes.append({"name": name, "mesh": len(meshes) - 1})
    for name, model, at, degrees in placed:
        half = math.radians(degrees) / 2
        nodes.append({"name": name, "mesh": list(models).index(model), "translation": [round(float(v), 5) for v in at],
                      "rotation": [0, round(math.sin(half), 6), 0, round(math.cos(half), 6)]})
    png = io.BytesIO()
    table().save(png, "PNG")
    image = store(png.getvalue())
    doc = {"asset": {"version": "2.0", "generator": "Based make_models.py"}, "scene": 0, "scenes": [{"nodes": list(range(len(nodes)))}], "nodes": nodes,
           "meshes": meshes, "accessors": accessors, "bufferViews": views, "buffers": [{"byteLength": len(blob) + (-len(blob) % 4)}],
           "images": [{"bufferView": image, "mimeType": "image/png", "name": "bread colours"}], "samplers": [{}], "textures": [{"sampler": 0, "source": 0}],
           "materials": [{"name": "Based bread", "doubleSided": True, "pbrMetallicRoughness": {"baseColorTexture": {"index": 0}, "metallicFactor": 0, "roughnessFactor": .85}}]}
    text = json.dumps(doc, separators=(",", ":")).encode()
    text += b" " * (-len(text) % 4)
    blob.extend(b"\0" * (-len(blob) % 4))
    with open(path, "wb") as f:
        f.write(struct.pack("<4sII", b"glTF", 2, 12 + 8 + len(text) + 8 + len(blob)))
        f.write(struct.pack("<I4s", len(text), b"JSON") + text)
        f.write(struct.pack("<I4s", len(blob), b"BIN\0") + bytes(blob))


def picture(model, size, yaw, pitch, fill=.86, span=None, over=3):
    """Draws the model far to near with flat light from the upper left."""
    look = turn([1, 0, 0], pitch) @ turn([0, 1, 0], yaw)
    colours = np.array(table().convert("RGB"), float)
    points = np.array([t[0] for t in model.tris]) @ look.T
    lo, hi = points.reshape(-1, 3).min(0), points.reshape(-1, 3).max(0)
    scale = size * over * fill / (span or max(hi[0] - lo[0], hi[1] - lo[1]))
    middle = (lo + hi) / 2
    light = unit(np.array([-.45, .75, .55]))
    image = Image.new("RGBA", (size * over, size * over), (0, 0, 0, 0))
    draw = ImageDraw.Draw(image)
    # The loaf's cuts lie a millimetre over its crust, too close for sorting by depth alone.
    over_crust = np.array([.012 if t[1] == COLUMN["crumb"] and len(model.tris) > 100 else 0 for t in model.tris])
    for i in np.argsort(points[:, :, 2].mean(1) + over_crust):
        a, b, c = points[i]
        n = unit(np.cross(b - a, c - a))
        if n[2] < 0:
            n = -n
        lit = .50 + .75 * max(0, float(n @ light))
        _, column, row = model.tris[i]
        rgb = colours[int(row * (SIZE - 1)), column * CELL + CELL // 2] * lit * 1.25
        xy = [(size * over / 2 + (p[0] - middle[0]) * scale, size * over / 2 - (p[1] - middle[1]) * scale) for p in points[i]]
        draw.polygon(xy, fill=tuple(int(min(255, v)) for v in rgb) + (255,))
    return image.resize((size, size), Image.LANCZOS)


def ripe_plant(count):
    m = rye(STAGES)
    order = random.Random(5).sample(range(STALKS), count)
    for i in order:
        end, degrees = sites()[i]
        m.add(ear(i % EARS), matrix(turn([0, 1, 0], degrees), end))
    return m


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--sheet")
    args = parser.parse_args()
    models = {"rye-%d" % s: rye(s) for s in range(1, STAGES + 1)}
    models.update({"ear-model-%d" % k: ear(k) for k in range(EARS)})
    models.update({"sheaf": sheaf(), "kernel": kernel(), "loaf": loaf(), "loaf-raw": loaf(cuts=()), "cut-0": loaf(False, (0,)), "cut-1": loaf(False, (1,)),
                   "knife": knife(), "chunk": chunk(), "sack": sack(),
                   "cross": cross(), "candlestand": candlestand(), "podium": podium(), "brazier": brazier()})
    wrong = {name: count for name, count in ((n, inside_out(m)) for n, m in models.items() if not n.startswith("cut-")) if count}
    if wrong:
        raise SystemExit("inside out: %s" % wrong)
    placed = [("ear-%02d" % i, "ear-model-%d" % (i % EARS), at, degrees) for i, (at, degrees) in enumerate(sites())]
    write_glb(os.path.join(HERE, "bread.glb"), models, placed)
    for name, model in models.items():
        print("%-8s %5d triangles" % (name, len(model.tris)))
    picture(models["sheaf"], 512, 40, 62).save(os.path.join(HERE, "icon-rye.png"))
    picture(models["loaf"], 512, 28, 42).save(os.path.join(HERE, "icon-bread.png"))
    upside = Model()
    upside.add(models["cross"], matrix(turn([0, 0, 1], 180)))
    picture(upside, 512, 28, 8).save(os.path.join(HERE, "icon-cross.png"))
    picture(models["candlestand"], 512, 22, 10).save(os.path.join(HERE, "icon-candlestand.png"))
    label().save(os.path.join(HERE, "seed-label.png"))
    seed_icon().save(os.path.join(HERE, "icon-seed.png"))
    if args.sheet:
        cell = 330
        shown = [("rye-%d" % s, models["rye-%d" % s], .8) for s in (1, 2, 3, 5, 7, 9, 10, 11)]
        shown += [("ripe, 8 ears", ripe_plant(8), .8), ("ripe, 12 ears", ripe_plant(12), .8), ("ripe, 20 ears", ripe_plant(20), .8), ("ear", models["ear-model-0"], None),
                  ("sheaf", models["sheaf"], None), ("kernel", models["kernel"], None), ("loaf", models["loaf"], None), ("sack", models["sack"], None),
                  ("knife", models["knife"], None), ("loaf-raw", models["loaf-raw"], None), ("cut-0", models["cut-0"], None), ("cut-1", models["cut-1"], None),
                  ("cross", models["cross"], None), ("candlestand", models["candlestand"], None), ("podium", models["podium"], None), ("brazier", models["brazier"], None)]
        sheet = Image.new("RGB", (cell * 4, (cell + 18) * 6), (150, 156, 160))
        draw = ImageDraw.Draw(sheet)
        for i, (name, model, span) in enumerate(shown):
            x, y = i % 4 * cell, i // 4 * (cell + 18)
            view = picture(model, cell, 25 if name != "sack" else 65, 14 if span or name in ("cross", "candlestand") else 40, .95 if span else .8, span)
            sheet.paste(view, (x, y + 18), view)
            draw.text((x + 6, y + 4), name, fill=(20, 20, 20))
        sheet.save(args.sheet)


if __name__ == "__main__":
    main()
