"""The marks the Vigil trips leave on walls, floors and doors, scratched by the hand that wrote LANDLORD on Mr. Vance's
cellar wall: the same letter shapes and the same wandering strokes as `tally_tex` in Art/SecretD/cellar/build_cellar.py,
only wider, because these are seen from up to 20 m.

Every mark comes twice: as scratched, and `_x` crossed out with hard scrapes (a place the player has been to).
White on transparent; the game colours them.

    python Art/vance-marks/build_marks.py        writes Assets/vance-quest/labels/mark-*.png
"""
import math
import os

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "..", "..", "Assets", "vance-quest", "labels")

LETTERS = {  # polylines in a 0..1 (width fraction 0.8) x 0..1 box
    "L": [[(0, 1), (0, 0), (0.8, 0)]],
    "A": [[(0, 0), (0.4, 1), (0.8, 0)], [(0.15, 0.4), (0.65, 0.4)]],
    "N": [[(0, 0), (0, 1), (0.8, 0), (0.8, 1)]],
    "D": [[(0, 0), (0, 1), (0.45, 1), (0.8, 0.72), (0.8, 0.28), (0.45, 0), (0, 0)]],
    "O": [[(0.4, 0), (0.06, 0.18), (0.0, 0.5), (0.06, 0.82), (0.4, 1), (0.74, 0.82), (0.8, 0.5), (0.74, 0.18), (0.4, 0)]],
    "R": [[(0, 0), (0, 1), (0.5, 1), (0.8, 0.86), (0.8, 0.62), (0.5, 0.46), (0, 0.46)], [(0.42, 0.46), (0.8, 0)]],
}


class Sheet:
    """A wall seen from the front, in metres, x to the right and y up."""

    def __init__(self, width, height, pixels, seed):
        self.w, self.h = width, height
        self.nx = pixels
        self.ny = int(round(pixels * height / width))
        self.m = width / self.nx
        self.cov = np.zeros((self.ny, self.nx), np.float32)
        self.rng = np.random.default_rng(seed)

    def seg(self, x0, y0, x1, y1, width):
        c0, r0, c1, r1 = x0 / self.m, (self.h - y0) / self.m, x1 / self.m, (self.h - y1) / self.m
        pad = width / self.m * .5 + 3
        ca, cb = int(max(0, min(c0, c1) - pad)), int(min(self.nx - 1, max(c0, c1) + pad))
        ra, rb = int(max(0, min(r0, r1) - pad)), int(min(self.ny - 1, max(r0, r1) + pad))
        if cb <= ca or rb <= ra:
            return
        px = ((np.arange(ca, cb + 1) + .5) * self.m)[None, :]
        py = self.h - ((np.arange(ra, rb + 1) + .5) * self.m)[:, None]
        vx, vy = x1 - x0, y1 - y0
        t = np.clip(((px - x0) * vx + (py - y0) * vy) / (vx * vx + vy * vy + 1e-12), 0, 1)
        d = np.hypot(px - (x0 + t * vx), py - (y0 + t * vy))
        soft = self.m * 1.5
        part = self.cov[ra:rb + 1, ca:cb + 1]
        np.maximum(part, np.clip((width * .5 + soft - d) / (2 * soft), 0, 1), out=part)

    def scratch(self, p0, p1, width, amp, step=.012):
        """A line that bows a little, starts thin, digs in and runs out thin."""
        rng = self.rng
        length = math.hypot(p1[0] - p0[0], p1[1] - p0[1]) + 1e-9
        steps = max(3, int(length / step))
        nx, ny = -(p1[1] - p0[1]) / length, (p1[0] - p0[0]) / length
        bow, walk, pts = rng.normal(0, .05) * length, 0., []
        for s in range(steps + 1):
            t = s / steps
            walk = .6 * walk + (rng.normal(0, amp) if 0 < s < steps else 0)
            off = bow * math.sin(math.pi * t) + walk
            pts.append((p0[0] + (p1[0] - p0[0]) * t + nx * off, p0[1] + (p1[1] - p0[1]) * t + ny * off))
        for k, (a, b) in enumerate(zip(pts[:-1], pts[1:])):
            t = (k + .5) / steps
            taper = .5 + .5 * math.sin(math.pi * min(1, t * 1.15)) ** .6
            self.seg(*a, *b, width * taper * rng.uniform(.8, 1.15))

    def polyline(self, points, width, jitter, passes):
        for _ in range(passes):
            pts = [(x + self.rng.normal(0, jitter), y + self.rng.normal(0, jitter)) for x, y in points]
            for a, b in zip(pts[:-1], pts[1:]):
                length = math.hypot(b[0] - a[0], b[1] - a[1]) + 1e-9
                over = self.rng.uniform(0, .015) / length
                self.scratch(a, (b[0] + (b[0] - a[0]) * over, b[1] + (b[1] - a[1]) * over), width * self.rng.uniform(.8, 1.15), .0025)

    def word(self, text, x0, x1, base, height, width):
        rng = self.rng
        sizes = [(rng.uniform(.80, 1.08), rng.uniform(.42, .62)) for _ in text]
        gaps = [rng.uniform(.10, .22) for _ in text]
        scale = (x1 - x0) / (height * (sum(w for _, w in sizes) + sum(gaps[:-1])))
        x = x0
        for ch, (lh, lw), gap in zip(text, sizes, gaps):
            lh, lw = lh * height, lw * height * scale
            y, tilt = base + rng.normal(0, .06) * height, rng.normal(0, .09)
            c, s = math.cos(tilt), math.sin(tilt)
            for poly in LETTERS[ch]:
                pts = [(x + u * lw / .8 * c - v * lh * s, y + u * lw / .8 * s + v * lh * c) for u, v in poly]
                self.polyline(pts, width, .02 * height, int(rng.integers(2, 4)))
            x += lw + gap * height * scale

    def tally(self, x, y, height, strokes, width):
        rng, space = self.rng, height * .25
        lean = rng.normal(0, .06)
        for k in range(min(4, strokes)):
            at = x + k * space + rng.normal(0, .02) * height
            h = height * rng.uniform(.92, 1.05)
            self.polyline([(at, y + rng.uniform(-.03, .03) * height), (at + lean * h, y + h)], width, .008 * height, 2)
        if strokes == 5:
            self.polyline([(x - .16 * height, y + .22 * height), (x + 3 * space + .16 * height, y + .80 * height)], width, .008 * height, 2)

    def cross(self, width):
        """Two hard scrapes from corner to corner and one through the middle: been there."""
        w, h, r = self.w, self.h, self.rng
        j = lambda: r.uniform(-.03, .03)
        for a, b in (((.05, .14), (.95, .88)), ((.05, .86), (.95, .12)), ((.03, .46), (.97, .55))):
            self.polyline([((a[0] + j()) * w, (a[1] + j()) * h), ((b[0] + j()) * w, (b[1] + j()) * h)], width, .012 * h, 2)

    def strike(self, width):
        """Two hard scrapes through an arrow's shaft: been there, and the head still says which way."""
        w, h = self.w, self.h
        for y in (.20, .36):
            self.polyline([(.16 * w, (y - .05) * h), (.84 * w, (y + .05) * h)], width * 1.2, .012 * h, 2)

    def save(self, name):
        rgba = np.full((self.ny, self.nx, 4), 255, np.uint8)
        rgba[..., 3] = np.clip(self.cov * 255 + .5, 0, 255)
        path = os.path.join(OUT, "mark-" + name + ".png")
        Image.fromarray(rgba).save(path, optimize=True)
        print("mark-" + name, rgba.shape[1], "x", rgba.shape[0], os.path.getsize(path), "bytes,", "%.1f%% covered" % (100 * (self.cov > .5).mean()))


def landlord(seed):
    s = Sheet(1.6, .4, 1024, seed)
    s.word("LANDLORD", .06, 1.54, .07, .25, .019)
    return s


def group(seed, strokes):
    s = Sheet(.4, .4, 256, seed)
    s.tally(.10 if strokes > 2 else .15, .07, .26, strokes, .017)
    return s


def block(seed):
    """Eight groups of five in two rows, for the wall at the entrance."""
    s = Sheet(1.6, .4, 1024, seed)
    for row in range(2):
        for i in range(6):
            s.tally(.09 + i * .255 + s.rng.normal(0, .01), .03 + row * .19 + s.rng.normal(0, .006), .145, 5, .012)
    return s


def arrow(seed):
    """Points up in the picture."""
    s = Sheet(.4, .4, 256, seed)
    s.polyline([(.20, .03), (.205, .37)], .020, .005, 3)
    s.polyline([(.07, .23), (.205, .375), (.33, .22)], .020, .005, 2)
    return s


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    marks = {"landlord": (lambda: landlord(1994), .017), "block": (lambda: block(94), .015), "arrow-a": (lambda: arrow(5), .018), "arrow-b": (lambda: arrow(12), .018)}
    for n in (3, 4, 5):
        marks["tally-%d" % n] = (lambda n=n: group(40 + n, n), .017)
    for key, (make, width) in marks.items():
        make().save(key)
        crossed = make()
        if key.startswith("arrow"):
            crossed.strike(width)
        else:
            crossed.cross(width)
        crossed.save(key + "-x")
