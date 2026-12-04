"""Secret D cellar: hand-dug earth walls and trodden floor panels.

Run:  blender --background --factory-startup --python-exit-code 1 --python build_cellar.py

Rebuilds from scratch: both tileable texture sets (numpy, baked to PNG), the eight panel meshes,
cellar.blend, cellar.fbx, materials.json and a text report. Nothing depends on Blender shader nodes at runtime.

Panel convention (see the brief): width W along +X, height/depth H along +Z, origin bottom-left (0,0,0),
visible side faces -Y, relief only toward the viewer (Y in [-max_relief, 0]), all four border vertices at Y=0.
"""
import json
import math
import os
import struct
import sys
import time
import zlib

import bmesh
import bpy
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
ART_DIR = r"F:\Projects\Mods\Schedule1\_wt-Based-secretd\Art\SecretD\cellar"
UNITY_DIR = r"F:\Projects\Mods\Schedule1\_wt-Based-secretd\Unity\CursedShaders\Assets\SecretD\cellar"
GROUP = "cellar"

TILE = 1.5            # metres per texture tile
TEX = 2048
PX = TILE / TEX       # metres per texel
WALL_MAX_RELIEF = 0.06
FLOOR_MAX_RELIEF = 0.025
WALL_TRI_LIMIT = 12000
FLOOR_TRI_LIMIT = 6000

# panel name -> parameters
PANELS = {
    "wall_b": dict(kind="wall", W=5.68, H=2.82, seed=2317),
    "wall_e": dict(kind="wall", W=4.75, H=2.82, seed=5923),
    "wall_f": dict(kind="wall", W=3.95, H=2.82, seed=6781),
    "floor_b": dict(kind="floor", W=5.68, H=4.75, seed=8219),
}
TEXTURE_SEEDS = {"cellar_earth": 424242, "cellar_floor": 171717}

# Swatch regions reserved in the earth albedo for stone and root geometry (tile uv).
STONE_SWATCHES = [  # (u, v, tone); tones stay close to the earth so no stone reads as a pale disc
    (0.20, 0.62, 0.42),   # mid grey
    (0.55, 0.80, 0.50),   # weathered limestone
    (0.83, 0.58, 0.26),   # dark brown-grey
]
STONE_SWATCH_R = 0.042    # metres
ROOT_UV = dict(u0=0.408, u1=0.427, v0=0.312, v1=0.338)   # rectangle that holds root fibre albedo


def log(msg):
    print("[cellar] %s" % msg, flush=True)


# ----------------------------------------------------------------------------------------------
# generic numpy helpers
# ----------------------------------------------------------------------------------------------
def smooth(a, b, x):
    t = np.clip((x - a) / (b - a), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def lerp(a, b, t):
    return a + (b - a) * t


def pnoise(shape, rng, lo, hi, beta=1.5, aniso=(1.0, 1.0)):
    """Periodic band-limited noise, unit std. lo/hi: smallest/largest feature wavelength in px."""
    h, w = shape
    fy = np.fft.fftfreq(h)[:, None]
    fx = np.fft.rfftfreq(w)[None, :]
    k = np.sqrt((fx * aniso[0]) ** 2 + (fy * aniso[1]) ** 2) + 1e-9
    kmin, kmax = 1.0 / hi, 1.0 / lo
    amp = k ** (-beta) * np.exp(-((k / kmax) ** 4)) * (1.0 - np.exp(-((k / kmin) ** 2)))
    white = rng.standard_normal(shape).astype(np.float32)
    spec = np.fft.rfft2(white) * amp.astype(np.float32)
    out = np.fft.irfft2(spec, s=shape).astype(np.float32)
    out /= out.std() + 1e-9
    return out


def blur(a, sigma):
    h, w = a.shape
    fy = np.fft.fftfreq(h)[:, None]
    fx = np.fft.rfftfreq(w)[None, :]
    g = np.exp(-2.0 * (math.pi ** 2) * sigma ** 2 * (fx ** 2 + fy ** 2)).astype(np.float32)
    return np.fft.irfft2(np.fft.rfft2(a) * g, s=a.shape).astype(np.float32)


def write_png(path, arr):
    arr = np.ascontiguousarray(arr, dtype=np.uint8)
    h, w, c = arr.shape
    raw = np.concatenate([np.zeros((h, 1), np.uint8), arr.reshape(h, w * c)], axis=1).tobytes()

    def chunk(t, d):
        return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)

    ctype = 2 if c == 3 else 6
    png = (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, ctype, 0, 0, 0))
           + chunk(b"IDAT", zlib.compress(raw, 6)) + chunk(b"IEND", b""))
    with open(path, "wb") as f:
        f.write(png)


def rgb(r, g, b):
    return np.array([r, g, b], np.float32) / 255.0


# ----------------------------------------------------------------------------------------------
# spoon scoop stamping (shared by texture height maps and mesh height fields)
# ----------------------------------------------------------------------------------------------
def stamp(H, A, L, cx, cy, a, b, th, bend, depth, ridge, tint, with_crest=True):
    """Replace a disc-like patch of H by a scooped dish: deep tail, crisp rim, clay crest at the tail.
    H, L, A are 2D arrays; cx, cy, a, b are in array pixels, depth/ridge in the units of H."""
    hh, ww = H.shape
    R = int(max(a, b) * 1.5) + 3
    x0, y0 = int(math.floor(cx)), int(math.floor(cy))
    xr = np.arange(x0 - R, x0 + R + 1)
    yr = np.arange(y0 - R, y0 + R + 1)
    ix, iy = xr % ww, yr % hh
    dx = (xr - cx).astype(np.float32)[None, :]
    dy = (yr - cy).astype(np.float32)[:, None]
    c, s = math.cos(th), math.sin(th)
    u = dx * c + dy * s
    w = -dx * s + dy * c
    w = w - bend * (u * u) / a
    ua = u / a
    rho2 = ua * ua + (w / b) ** 2
    rho = np.sqrt(rho2)
    dish = np.clip(1.0 - rho2, 0.0, None) ** 0.65
    shape = -depth * dish * (0.5 + 0.5 * np.clip(ua, -1.0, 1.0) * 0.9 + 0.05)
    if with_crest:
        shape = shape + ridge * np.exp(-(((rho - 1.07) / 0.13) ** 2)) * smooth(-0.1, 0.6, ua)
    m = smooth(1.32, 1.0, rho)
    sl = np.ix_(iy, ix)
    cur = H[sl]
    H[sl] = cur + m * (L[sl] + shape - cur)
    if A is not None:
        mi = smooth(1.1, 0.9, rho)
        A[sl] = A[sl] + mi * (tint - A[sl])


# ----------------------------------------------------------------------------------------------
# tileable texture sets
# ----------------------------------------------------------------------------------------------
def to_normal(Hm, px, strength, px_v=None):
    """Height (metres) to OpenGL tangent-space normal map (+Y = up in the image = increasing v)."""
    dhdu = (np.roll(Hm, -1, axis=1) - np.roll(Hm, 1, axis=1)) / (2 * px)
    dhdv = (np.roll(Hm, 1, axis=0) - np.roll(Hm, -1, axis=0)) / (2 * (px_v or px))
    nx, ny = -dhdu * strength, -dhdv * strength
    nz = np.ones_like(nx)
    inv = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz)
    n = np.stack([nx * inv, ny * inv, nz * inv], axis=-1) * 0.5 + 0.5
    return (np.clip(n, 0, 1) * 255.0 + 0.5).astype(np.uint8)


def pebble(PM, PT, H, L, rng, cx, cy, r_px, tone, hgt, aspect=1.0, th=0.0, soft=False):
    """soft: the stone's colour fades into the earth over its outer 40 %, crusted with clay (used for the stone
    swatches that the wall stones map onto, so their rim blends into the wall)."""
    n = H.shape[0]
    R = int(r_px * max(1.0, aspect) * (1.9 if soft else 1.4)) + 3
    x0, y0 = int(cx), int(cy)
    xr, yr = np.arange(x0 - R, x0 + R + 1), np.arange(y0 - R, y0 + R + 1)
    ix, iy = xr % n, yr % n
    dx = (xr - cx).astype(np.float32)[None, :]
    dy = (yr - cy).astype(np.float32)[:, None]
    c, s = math.cos(th), math.sin(th)
    u, w = dx * c + dy * s, -dx * s + dy * c
    phi = np.arctan2(w, u)
    p1, p2 = rng.uniform(0, 6.28, 2)
    wob = 1.0 + 0.11 * np.sin(3 * phi + p1) + 0.07 * np.sin(5 * phi + p2)
    rho = np.sqrt((u / (r_px * aspect)) ** 2 + (w / r_px) ** 2) / wob
    mask = smooth(1.0, 0.86, rho)
    dome = np.sqrt(np.clip(1.0 - rho * rho, 0, None))
    sl = np.ix_(iy, ix)
    H[sl] = H[sl] + mask * (L[sl] + hgt * dome - H[sl])
    if soft:
        crust = 0.5 + 0.5 * np.sin(u * 0.9 + p1) * np.sin(w * 1.1 + p2)
        mask = smooth(1.35, 0.55, rho) * (0.78 + 0.22 * crust)
    PM[sl] = np.maximum(PM[sl], mask)
    PT[sl] = np.where(mask > 0.5, tone, PT[sl])






# ----------------------------------------------------------------------------------------------
# panel relief height fields (metres, positive = toward the viewer)
# ----------------------------------------------------------------------------------------------
RES_WALL = 0.006
RES_FLOOR = 0.01


def bilinear(field, res, x, z):
    """Sample field[iz, ix] (raster with spacing res, origin 0,0) at points x, z."""
    fx = np.clip(x / res, 0, field.shape[1] - 1.001)
    fz = np.clip(z / res, 0, field.shape[0] - 1.001)
    ix, iz = fx.astype(int), fz.astype(int)
    tx, tz = fx - ix, fz - iz
    return (field[iz, ix] * (1 - tx) * (1 - tz) + field[iz, ix + 1] * tx * (1 - tz)
            + field[iz + 1, ix] * (1 - tx) * tz + field[iz + 1, ix + 1] * tx * tz)




def floor_field(W, D, rng, puddles=()):
    res = RES_FLOOR
    nx, nz = int(W / res) + 2, int(D / res) + 2
    shape = (nz, nx)
    zc = (np.arange(nz, dtype=np.float32) * res)[:, None] * np.ones((1, nx), np.float32)
    xc = (np.arange(nx, dtype=np.float32) * res)[None, :] * np.ones((nz, 1), np.float32)
    m = lambda v: v / res
    base = 0.0115 + 0.0038 * pnoise(shape, rng, m(0.5), m(2.5), 1.5)
    base = base + 0.0022 * pnoise(shape, rng, m(0.12), m(0.5), 1.2)
    base = base.astype(np.float32)
    # trodden paths: worn down and flattened
    edge_n = pnoise(shape, rng, m(0.08), m(0.4), 1.0)
    p1 = 0.85 + 0.25 * np.sin(2 * np.pi * xc / rng.uniform(4.5, 6.5) + rng.uniform(0, 6.28)) + 0.10 * np.sin(xc * 3.1)
    d1 = np.abs(zc - p1)
    x2 = rng.uniform(1.8, 3.8)
    p2 = x2 + 0.35 * np.sin(2 * np.pi * zc / rng.uniform(3.5, 5.5) + rng.uniform(0, 6.28))
    d2 = np.abs(xc - p2)
    wd = 0.34
    path = np.maximum(smooth(wd, wd * 0.45, d1 + 0.06 * edge_n), 0.8 * smooth(wd * 0.8, wd * 0.35, d2 + 0.06 * edge_n))
    smoothed = blur(base, 8.0)
    Hh = base + path * (0.0095 + 0.0008 * pnoise(shape, rng, m(0.03), m(0.15), 1.0) - base) * 0.9
    Hh = Hh - 0.0015 * path
    # scattered spoon scrapes
    for _ in range(26):
        x, z = rng.uniform(0.2, W - 0.2), rng.uniform(0.2, D - 0.2)
        a = 0.11 * rng.uniform(0.8, 1.3) / res
        stamp(Hh, None, base, x / res, z / res, a, a * rng.uniform(0.55, 0.75), rng.uniform(0, 6.28),
              rng.choice([-1, 1]) * rng.uniform(0.1, 0.4), 0.0065 * rng.uniform(0.6, 1.2), 0.0022, 0.0)
    # shallow dips under the puddle patches
    for (x, z, rx, rz, phi) in puddles:
        a = max(rx, rz) * 1.1 / res
        stamp(Hh, None, base, x / res, z / res, a, a * min(rx, rz) / max(rx, rz), phi, 0.0, 0.0045, 0.0, 0.0,
              with_crest=False)
    Hh = blur(Hh, 1.2)
    return Hh, res


PUDDLE_SWATCH = (0.30, 0.62, 0.065)   # tile u, v, radius in metres: radial wet stain that the puddle patches reuse
TARGET_MEAN_WALL = 95.0 / 255.0
TARGET_MEAN_FLOOR = 90.0 / 255.0


def grade(tone, target):
    """Scale the albedo to a mean value; keeps hue, so the in-game light cannot blow it out to orange."""
    m = float(tone.mean())
    return np.clip(tone * (target / m), 0.11, 1.0)


TILE_V = 1.5   # the earth texture covers 1.5 x 1.5 m (square texels), the same repeat the game gives the concrete faces


def vdown(a):
    """Average two world-square texel rows into one texture row (the texture is stretched 2x vertically)."""
    h = a.shape[0]
    return a.reshape(h // 2, 2, *a.shape[1:]).mean(axis=1)


def spade(H, L, cx, cy, length, width, th, depth):
    """One spade cut into the height map: a flat facet `length` x `width` px, deepest along one long edge (a crisp
    wall) and feathering out at the other, no rim. Overlapping cuts keep the deeper surface, like real spade work."""
    n = H.shape[0]
    R = int(0.5 * max(length, width) + 4)
    xr = np.arange(int(cx) - R, int(cx) + R + 1)
    yr = np.arange(int(cy) - R, int(cy) + R + 1)
    X, Y = np.meshgrid(xr - cx, yr - cy)
    c, s_ = math.cos(th), math.sin(th)
    u = X * c + Y * s_
    v = -X * s_ + Y * c
    hu, hw = 0.5 * length, 0.5 * width
    t = (v + hw) / (2 * hw)
    end = smooth(hu, hu * 0.72, np.abs(u))
    edge = np.clip(t * width / 1.5, 0, 1) * (t <= 1.0)
    cut = depth * np.clip(1.0 - t, 0, 1) ** 1.3 * (1.0 - 0.3 * np.clip(u / hu, -1, 1) ** 2) * end * edge
    ix = np.ix_(yr % n, xr % n)
    H[ix] = np.minimum(H[ix], np.where(cut > 0, L[ix] - cut, H[ix]))


def grain(shape, rng, sigma):
    g = blur(rng.standard_normal(shape).astype(np.float32), sigma)
    return g / (g.std() + 1e-9)


def earth_tile(seed):
    rng = np.random.default_rng(seed)
    nw, nh = TEX, TEX
    shp = (nh, nw)
    P = lambda m: m / PX
    t0 = time.time()
    L = (0.0040 * pnoise(shp, rng, 120, 900, 1.6) + 0.0012 * pnoise(shp, rng, 40, 120, 1.4)).astype(np.float32)
    H = L.copy()
    A = np.full(shp, 0.5, np.float32)

    # spade work: flat facets 7-14 cm long, 2.5-5 cm wide, cut mostly downward, each with one crisp edge
    for _ in range(900):
        spade(H, L, rng.uniform(0, nw), rng.uniform(0, nh), P(rng.uniform(0.07, 0.14)), P(rng.uniform(0.025, 0.05)),
              math.pi / 2 + rng.normal(0, 0.45), rng.uniform(0.004, 0.009))
    log("earth spade marks done %.1fs" % (time.time() - t0))
    # fine grain (1-3 mm) and slight lumpiness, no streaks
    H += (0.00022 * grain(shp, rng, 0.8) + 0.00012 * pnoise(shp, rng, 3, 10, 0.8)
          + 0.0009 * pnoise(shp, rng, 12, 60, 1.1) + 0.0004 * pnoise(shp, rng, 20, 120, 1.2)).astype(np.float32)

    PM = np.zeros(shp, np.float32)
    PT = np.zeros(shp, np.float32)
    for _ in range(220):    # small stones, 1-3 cm across
        pebble(PM, PT, H, L, rng, rng.uniform(0, nw), rng.uniform(0, nh), P(rng.uniform(0.005, 0.015)),
               rng.uniform(0.15, 0.85), rng.uniform(0.0012, 0.0028), aspect=rng.uniform(1.0, 1.6), th=rng.uniform(0, 3.14))
    for _ in range(600):    # grit, 3-8 mm
        pebble(PM, PT, H, L, rng, rng.uniform(0, nw), rng.uniform(0, nh), P(rng.uniform(0.0015, 0.004)),
               rng.uniform(0.1, 0.9), rng.uniform(0.0004, 0.0009), aspect=rng.uniform(1.0, 1.5), th=rng.uniform(0, 3.14))
    for (u, v, tone) in STONE_SWATCHES:
        pebble(PM, PT, H, L, rng, u * nw, (1 - v) * nh, P(STONE_SWATCH_R), tone, 0.0035, soft=True)

    # root swatch in texture rows (before the vertical squash), fibres run along u
    ru0, ru1 = int(ROOT_UV["u0"] * nw) - 6, int(ROOT_UV["u1"] * nw) + 6
    rv0, rv1 = int((1 - ROOT_UV["v1"]) * nh) - 12, int((1 - ROOT_UV["v0"]) * nh) + 12
    root_mask = np.zeros(shp, np.float32)
    ys, xs = np.mgrid[rv0:rv1, ru0:ru1]
    fx = np.minimum(xs - ru0, ru1 - 1 - xs) / 6.0
    fy = np.minimum(ys - rv0, rv1 - 1 - ys) / 12.0
    root_mask[rv0:rv1, ru0:ru1] = np.clip(np.minimum(fx, fy), 0, 1)
    strand = np.zeros(shp, np.float32)
    rowv = rng.standard_normal(rv1 - rv0).astype(np.float32)
    rowv = np.convolve(rowv, np.ones(5) / 5, "same").astype(np.float32)
    slow = pnoise(shp, rng, 20, 80, 1.0)[rv0:rv1, ru0:ru1]
    strand[rv0:rv1, ru0:ru1] = rowv[:, None] * 1.2 + slow * 0.25
    cyl = np.zeros(shp, np.float32)
    cyl[rv0:rv1, ru0:ru1] = np.sin(np.pi * (np.arange(rv1 - rv0)[:, None] + 0.5) / (rv1 - rv0)) * np.ones((1, ru1 - ru0))
    H = H + root_mask * (L + 0.0007 * strand - H)

    # ---------------- albedo: brown-grey clay, low-frequency variation, scoops carry the pattern
    nA = pnoise(shp, rng, 150, 1000, 1.3)
    nA2 = pnoise(shp, rng, 40, 200, 1.2)
    C_dark, C_light = rgb(84, 72, 58), rgb(122, 104, 82)
    tone = lerp(C_dark, C_light, smooth(-2.6, 2.6, nA)[..., None])
    tone = tone * (1.0 + 0.04 * nA2[..., None])
    Hb = blur(H, 10.0)
    cav = H - Hb
    tone = tone * np.clip(1.0 + cav * 45.0, 0.65, 1.25)[..., None]
    # crumbs and fine colour grain: the dug face reads crisp up close
    tone = tone * (1.0 + 0.08 * grain(shp, rng, 0.7)[..., None])
    sp = rng.random(shp).astype(np.float32)
    tone = tone * (1.0 - 0.25 * (sp > 0.992)[..., None] + 0.18 * (sp < 0.004)[..., None])
    # damp band in the lowest 40 cm of the 3 m texture, irregular upper edge
    hm = (nh - (np.arange(nh, dtype=np.float32)[:, None] + 0.5)) * PX     # metres above the foot
    nE = pnoise(shp, rng, 80, 400, 1.2)
    nD = pnoise(shp, rng, 60, 420, 1.3)
    D0 = smooth(0.42, 0.06, hm + 0.06 * nE) * 0.0     # no damp band: the tile repeats every 1.5 m up the wall
    D = (D0 * (0.7 + 0.3 * smooth(-1.0, 0.6, nD)))[..., None]
    damp_col = rgb(58, 48, 38) * np.clip(1.0 + cav[..., None] * 40.0, 0.7, 1.3)
    tone = lerp(tone, damp_col, np.clip(D * 0.85, 0, 0.88))
    grey = lerp(rgb(72, 66, 60), rgb(128, 120, 108), PT[..., None]) * (0.92 + 0.16 * nA2[..., None])
    grey = grey * np.clip(1.0 + cav[..., None] * 40.0, 0.7, 1.25)
    tone = lerp(tone, grey, PM[..., None] * 0.97)
    rootc = lerp(rgb(56, 40, 28), rgb(120, 92, 66), np.clip(0.5 + 0.35 * strand, 0, 1)[..., None]) * (0.55 + 0.65 * cyl[..., None])
    tone = lerp(tone, rootc, root_mask[..., None])
    tone = tone * (1.0 + 0.015 * rng.standard_normal((nh, nw, 1)).astype(np.float32))
    Hd = H
    tone = grade(tone, TARGET_MEAN_WALL)
    albedo = (tone * 255.0 + 0.5).astype(np.uint8)
    normal = to_normal(Hd, PX, 1.8, px_v=PX)
    log("earth tile done %.1fs, mean sRGB %.1f" % (time.time() - t0, albedo.mean()))
    return albedo, normal


def floor_tile(seed):
    rng = np.random.default_rng(seed)
    n = TEX
    P = lambda m: m / PX
    t0 = time.time()
    L = (0.0030 * pnoise((n, n), rng, 100, 900, 1.6) + 0.0010 * pnoise((n, n), rng, 40, 100, 1.4)).astype(np.float32)
    H = L.copy()
    A = np.full((n, n), 0.5, np.float32)
    for _ in range(260):   # shallow scuffs and heel marks in the packed dirt
        spade(H, L, rng.uniform(0, n), rng.uniform(0, n), P(rng.uniform(0.06, 0.12)), P(rng.uniform(0.03, 0.06)),
              rng.uniform(0, 6.28), rng.uniform(0.0007, 0.0016))
    H += (0.00016 * grain((n, n), rng, 0.8) + 0.00012 * pnoise((n, n), rng, 3, 10, 0.8)
          + 0.0003 * pnoise((n, n), rng, 20, 120, 1.2)).astype(np.float32)
    PM = np.zeros((n, n), np.float32)
    PT = np.zeros((n, n), np.float32)
    for _ in range(160):   # small stones pressed into the packed dirt, 0.6-2 cm
        pebble(PM, PT, H, L, rng, rng.uniform(0, n), rng.uniform(0, n), P(rng.uniform(0.003, 0.010)),
               rng.uniform(0.1, 0.9), rng.uniform(0.0005, 0.0013), aspect=rng.uniform(1.0, 1.6), th=rng.uniform(0, 3.14))
    for _ in range(700):   # grit
        pebble(PM, PT, H, L, rng, rng.uniform(0, n), rng.uniform(0, n), P(rng.uniform(0.0012, 0.003)),
               rng.uniform(0.1, 0.9), rng.uniform(0.0002, 0.0005), aspect=rng.uniform(1.0, 1.5), th=rng.uniform(0, 3.14))
    nk = pnoise((n, n), rng, 60, 400, 1.2)
    gate = smooth(0.3, 1.1, pnoise((n, n), rng, 200, 900, 1.2))
    crack = (1.0 - smooth(0.0, 0.04, np.abs(nk))) * gate
    H = H - 0.0005 * crack

    # radial puddle stain swatch: dark wet centre, pale tide ring, blends into clay at the edge
    yy, xx = np.mgrid[0:n, 0:n].astype(np.float32)
    su, sv, sr = PUDDLE_SWATCH
    d = np.sqrt((xx - su * n) ** 2 + (yy - (1 - sv) * n) ** 2) / P(sr)
    stain = smooth(1.0, 0.25, d)        # wet mud: darkest in the middle, fading to the plain floor at the rim
    Hs = blur(H, 6.0)
    flat = smooth(1.0, 0.8, d)
    H = H + flat * (Hs - H)

    nA = pnoise((n, n), rng, 150, 1000, 1.3)
    nA2 = pnoise((n, n), rng, 40, 200, 1.2)
    # trodden, compacted earth: warm brown, darker and smoother where feet packed it down
    trod = smooth(-0.2, 1.4, pnoise((n, n), rng, 250, 1100, 1.4))
    H = H + trod * (blur(H, 4.0) - H) * 0.5
    tone = lerp(rgb(82, 68, 54), rgb(108, 91, 72), smooth(-2.8, 2.8, nA)[..., None])
    tone = tone * (1.0 + 0.03 * nA2[..., None])
    tone = tone * (1.0 - 0.05 * trod[..., None])
    tone = tone * (0.84 + 0.32 * A)[..., None]
    Hb = blur(H, 12.0)
    cav = H - Hb
    tone = tone * np.clip(1.0 + cav * 55.0, 0.6, 1.25)[..., None]
    tone = tone * (1.0 - 0.12 * crack[..., None])
    tone = tone * (1.0 + 0.07 * grain((n, n), rng, 0.7)[..., None])
    # fine grit: dark and pale grains in the dirt
    g = rng.random((n, n)).astype(np.float32)
    tone = tone * (1.0 - 0.22 * (g > 0.985)[..., None] + 0.12 * (g < 0.008)[..., None])
    grey = lerp(rgb(86, 72, 58), rgb(140, 120, 96), PT[..., None]) * (0.92 + 0.14 * nA2[..., None])
    grey = grey * np.clip(1.0 + cav[..., None] * 40.0, 0.7, 1.25)
    tone = lerp(tone, grey, PM[..., None] * 0.9)
    tone = lerp(tone, tone * np.array([0.66, 0.64, 0.62], np.float32), (stain * 0.9)[..., None])
    tone = tone * (1.0 + 0.015 * rng.standard_normal((n, n, 1)).astype(np.float32))
    tone = grade(tone, TARGET_MEAN_FLOOR)
    albedo = (tone * 255.0 + 0.5).astype(np.uint8)
    normal = to_normal(H, PX, 1.6)
    log("floor tile done %.1fs, mean sRGB %.1f" % (time.time() - t0, albedo.mean()))
    return albedo, normal


def wall_field(W, H, rng):
    res = RES_WALL
    nx, nz = int(W / res) + 2, int(H / res) + 2
    shape = (nz, nx)
    zc = (np.arange(nz, dtype=np.float32) * res)[:, None] * np.ones((1, nx), np.float32)
    xc = (np.arange(nx, dtype=np.float32) * res)[None, :] * np.ones((nz, 1), np.float32)
    m = lambda v: v / res
    gouge_w = np.minimum(1.0, 0.25 + 0.75 * np.minimum(smooth(0.15, 0.55, zc), smooth(2.6, 1.95, zc)) * 1.25)
    rough_w = smooth(1.9, 2.65, zc)
    base = 0.026 + 0.010 * pnoise(shape, rng, m(0.35), m(1.6), 1.5)
    base = base + (0.004 + 0.014 * rough_w) * pnoise(shape, rng, m(0.09), m(0.4), 1.2)
    base = base + 0.008 * rough_w * pnoise(shape, rng, m(0.03), m(0.12), 1.0)
    base = base + 0.008 * smooth(0.5, 0.0, zc) * (0.6 + 0.4 * pnoise(shape, rng, m(0.1), m(0.5), 1.2))
    base = base.astype(np.float32)
    Hh = base.copy()

    # slanted uneven rows, worked bottom to top: scoops 7-8 cm wide, 1.5-2 cm deep
    row_sp, col_sp = 0.052, 0.085
    z_start, z_end = -W * 0.35, H + 0.1
    nrows = int((z_end - z_start) / row_sp) + 1
    for j in range(nrows):
        psi = 0.20 + rng.normal(0, 0.09)
        slope = math.tan(psi)
        z0 = z_start + (j + rng.uniform(-0.2, 0.2)) * row_sp
        bsign = 1.0 if rng.random() < 0.8 else -1.0
        k = int(W / col_sp) + 1
        ph = rng.uniform(0, col_sp)
        wph = rng.uniform(0, 6.28)
        for i in range(k):
            x = ph + (i + rng.uniform(-0.3, 0.3)) * col_sp
            z = z0 + slope * x + rng.normal(0, 0.007) + 0.012 * math.sin(x * 3.1 + wph)
            if z < 0.0 or z > H:
                continue
            gw = float(bilinear(gouge_w, res, np.array(min(max(x, 0), W)), np.array(min(max(z, 0), H))))
            if rng.random() > gw ** 1.2:
                continue
            a = 0.058 * rng.uniform(0.8, 1.25) / res
            b = 0.040 * rng.uniform(0.8, 1.2) / res
            stamp(Hh, None, base, x / res, z / res, a, b, psi + rng.normal(0, 0.28), bsign * rng.uniform(0.15, 0.4),
                  0.020 * rng.uniform(0.7, 1.25) * (0.6 + 0.4 * gw), 0.007 * rng.uniform(0.5, 1.2), 0.0)
    for _ in range(int(W * 1.5 / 0.0035 * 0.12)):
        z = rng.uniform(0.5, 2.0)
        x = rng.uniform(0, W)
        a = 0.034 * rng.uniform(0.7, 1.3) / res
        stamp(Hh, None, base, x / res, z / res, a, a * rng.uniform(0.6, 0.8), rng.uniform(-0.3, 0.9),
              rng.choice([-1, 1]) * rng.uniform(0.1, 0.4), 0.012 * rng.uniform(0.6, 1.2), 0.004, 0.0)
    for _ in range(int(W * 14)):
        z = rng.uniform(2.1, H - 0.1)
        x = rng.uniform(0, W)
        a = 0.06 * rng.uniform(0.7, 1.4) / res
        stamp(Hh, None, base, x / res, z / res, a, a * rng.uniform(0.5, 0.9), rng.uniform(0, 6.28),
              rng.uniform(-0.4, 0.4), 0.014 * rng.uniform(0.5, 1.2), 0.008, 0.0)
    for _ in range(int(W * 1.3)):
        xr = rng.uniform(0.3, W - 0.3)
        ztop = rng.uniform(2.3, H - 0.15)
        length = rng.uniform(0.6, 1.5)
        sig = rng.uniform(0.022, 0.04)
        dep = rng.uniform(0.006, 0.011)
        ph = rng.uniform(0, 6.28)
        xs_ = xc - (xr + 0.02 * np.sin(zc * 5.0 + ph) + 0.03 * np.sin(zc * 1.7 + 2 * ph))
        fade = smooth(ztop - length, ztop - length * 0.5, zc) * smooth(ztop + 0.05, ztop - 0.1, zc)
        Hh = Hh - dep * np.exp(-((xs_ / sig) ** 2)) * fade
    Hh = blur(Hh, 1.5)
    return Hh, res


def tally_tex(seed):
    """About 1000 countable tally strokes (groups of five) around LANDLORD, which is gouged crudely on top. Strokes are
    5-7 mm wide, letters 9-13 mm: thinner scratches fall under a pixel from 2-3 m and drop out of the mip chain."""
    rng = np.random.default_rng(seed)
    n = TEX
    RW = TALLY_RECT["x1"] - TALLY_RECT["x0"]
    RH = TALLY_RECT["z1"] - TALLY_RECT["z0"]
    mx, mz = RW / n, RH / n
    cov = np.zeros((n, n), np.float32)
    inten = np.zeros((n, n), np.float32)

    def seg(x0, z0, x1, z1, width, iv):
        c0, r0 = x0 / mx, (RH - z0) / mz
        c1, r1 = x1 / mx, (RH - z1) / mz
        pad = width / min(mx, mz) * 0.5 + 3
        ca, cb = int(max(0, min(c0, c1) - pad)), int(min(n - 1, max(c0, c1) + pad))
        ra, rb = int(max(0, min(r0, r1) - pad)), int(min(n - 1, max(r0, r1) + pad))
        if cb <= ca or rb <= ra:
            return
        px_ = ((np.arange(ca, cb + 1, dtype=np.float32) + 0.5) * mx)[None, :]
        pz_ = RH - ((np.arange(ra, rb + 1, dtype=np.float32) + 0.5) * mz)[:, None]
        vx, vz = x1 - x0, z1 - z0
        L2 = vx * vx + vz * vz + 1e-12
        t = np.clip(((px_ - x0) * vx + (pz_ - z0) * vz) / L2, 0, 1)
        d = np.sqrt((px_ - (x0 + t * vx)) ** 2 + (pz_ - (z0 + t * vz)) ** 2)
        soft = 0.0012
        c = np.clip((width * 0.5 + soft - d) / soft, 0, 1)
        sl = (slice(ra, rb + 1), slice(ca, cb + 1))
        cov[sl] = np.maximum(cov[sl], c)
        inten[sl] = np.maximum(inten[sl], np.where(c > 0.3, iv, 0.0))

    def wobbly(p0, p1, width, iv, amp, step=0.012, taper=True):
        """A scratch: a wandering line that bows a little, starts thin, digs in and runs out thin; depth flickers."""
        L = math.hypot(p1[0] - p0[0], p1[1] - p0[1])
        steps = max(3, int(L / step))
        nx_, nz_ = (-(p1[1] - p0[1]) / (L + 1e-9), (p1[0] - p0[0]) / (L + 1e-9))
        bow = rng.normal(0, 0.06) * L
        walk = 0.0
        pts = []
        for s in range(steps + 1):
            t = s / steps
            walk = 0.6 * walk + (rng.normal(0, amp) if 0 < s < steps else 0.0)
            off = bow * math.sin(math.pi * t) + walk
            pts.append((p0[0] + (p1[0] - p0[0]) * t + nx_ * off, p0[1] + (p1[1] - p0[1]) * t + nz_ * off))
        for k, (a_, b_) in enumerate(zip(pts[:-1], pts[1:])):
            t = (k + 0.5) / steps
            w_k = width * ((0.45 + 0.55 * math.sin(math.pi * min(1.0, t * 1.15)) ** 0.6) if taper else 1.0) * rng.uniform(0.8, 1.15)
            seg(a_[0], a_[1], b_[0], b_[1], w_k, iv * rng.uniform(0.75, 1.0))

    # ---- LANDLORD: letters of different size, own baseline and tilt, gone over several times
    word = "LANDLORD"
    sizes = [(rng.uniform(0.24, 0.34), rng.uniform(0.12, 0.20)) for _ in word]
    gaps = [rng.uniform(0.02, 0.07) for _ in word]
    total = sum(w for _, w in sizes) + sum(gaps[:-1])
    scale = min(1.0, (RW - 0.18) / total)
    x = 0.09 + rng.uniform(0, 0.05)
    base_z = 1.30
    word_boxes = []
    for ch, (lh, lw), gap in zip(word, sizes, gaps):
        lh, lw = lh * scale, lw * scale
        oz = base_z + rng.normal(0, 0.028)
        tilt = rng.normal(0, 0.11)
        ct, st = math.cos(tilt), math.sin(tilt)
        passes = int(rng.integers(2, 4))
        for _pass in range(passes):
            jit = rng.uniform(0.004, 0.009)
            width = rng.uniform(0.009, 0.013)
            iv_pass = rng.uniform(0.55, 1.0)
            for poly in LETTERS[ch]:
                pts = []
                for (pu, pv) in poly:
                    lx, lz = pu * lw / 0.8, pv * lh
                    pts.append((x + lx * ct - lz * st + rng.normal(0, jit), oz + lx * st + lz * ct + rng.normal(0, jit)))
                # strokes start and overshoot like a hand scraping with a spoon handle
                for (a_, b_) in zip(pts[:-1], pts[1:]):
                    # overshoot past the corner like a hand dragging a spoon handle
                    ext = rng.uniform(0.0, 0.012)
                    dx_, dz_ = b_[0] - a_[0], b_[1] - a_[1]
                    ll = math.hypot(dx_, dz_) + 1e-9
                    wobbly(a_, (b_[0] + dx_ / ll * ext, b_[1] + dz_ / ll * ext), width, iv_pass, 0.0022, step=0.010)
        word_boxes.append((x - 0.04, oz - 0.05, x + lw + 0.04, oz + lh + 0.06))
        x += lw + gap * scale

    # ---- tally groups of five in uneven rows, kept clear of the word
    zr0, zr1 = min(b[1] for b in word_boxes), max(b[3] for b in word_boxes)
    rows, per_row = 16, max(8, int((RW - 0.12) / 0.105) + 1)
    groups = []
    for j in range(rows):
        zb = 0.05 + j * ((RH - 0.12) / (rows - 1)) + rng.normal(0, 0.006)
        slope = rng.normal(0, 0.03)
        for g in range(per_row):
            gx = 0.04 + g * ((RW - 0.12) / (per_row - 1)) + rng.normal(0, 0.008)
            gz = zb + slope * (gx / RW) + 0.006 * math.sin(gx * 7 + j)
            if zr0 - 0.06 < gz < zr1 and 0.02 < gx < RW - 0.02:
                continue
            groups.append((gx, gz))
    rng.shuffle(groups)
    groups = groups[:220]
    total_strokes = 0
    for gx, gz in groups:
        h = rng.uniform(0.062, 0.078)
        lean = rng.normal(0, 0.07)
        iv = 0.45 + 0.55 * rng.random() ** 1.3
        w = rng.uniform(0.0050, 0.0068)
        sp = rng.uniform(0.0170, 0.0195)
        for k in range(4):
            xk = gx + k * sp + rng.normal(0, 0.0005)
            hk = h * rng.uniform(0.94, 1.05)
            z_s = gz + rng.uniform(-0.003, 0.004)
            wobbly((xk, z_s), (xk + (lean + rng.normal(0, 0.05)) * hk, z_s + hk), w * rng.uniform(0.85, 1.2), iv, 0.0009, step=0.008)
            total_strokes += 1
        wobbly((gx - 0.010 + rng.normal(0, 0.003), gz + rng.uniform(0.1, 0.3) * h), (gx + 3 * sp + 0.010 + rng.normal(0, 0.003), gz + rng.uniform(0.7, 0.9) * h), w, iv, 0.0012, step=0.008)
        if rng.random() < 0.12:
            # a crossed-out group: one or two hard scrapes through it
            for _x in range(int(rng.integers(1, 3))):
                wobbly((gx - 0.018, gz + rng.uniform(0.3, 0.7) * h), (gx + 3 * sp + 0.020, gz + rng.uniform(0.3, 0.7) * h), w * 1.3, min(1.0, iv + 0.2), 0.0016, step=0.008)
        total_strokes += 1

    depth = 0.0025 + 0.0035 * inten
    Hm = -depth * cov + 0.30 * depth * blur(cov, 2.6)
    Hm = (Hm + 0.0003 * pnoise((n, n), rng, 2, 8, 0.6) * cov).astype(np.float32)
    noiseA = pnoise((n, n), rng, 6, 60, 1.0)
    fresh, old, dark = rgb(200, 174, 138), rgb(156, 134, 104), rgb(30, 22, 16)
    core = lerp(old, fresh, inten[..., None]) * (1.0 + 0.06 * noiseA[..., None])
    rim = smooth(0.70, 0.98, cov)[..., None]
    col = lerp(dark * (0.85 + 0.3 * inten[..., None]), core, rim)
    alpha = smooth(0.38, 0.56, cov)
    col = np.where(alpha[..., None] > 0, col, dark[None, None, :])
    rgba = np.concatenate([np.clip(col, 0, 1), alpha[..., None]], axis=-1)
    albedo = (rgba * 255.0 + 0.5).astype(np.uint8)
    normal = to_normal(Hm, 0.5 * (mx + mz), 2.4)
    log("tally: %d strokes in %d groups, coverage %.1f%%" % (total_strokes, len(groups), 100.0 * float((alpha > 0.5).mean())))
    return albedo, normal, total_strokes


PUDDLE_SEGS, PUDDLE_RINGS = 32, 4
PUDDLE_LIFT = 0.005          # each puddle disc stands this far above its flattened floor dip
PUDDLE_RAMP = 0.15           # the floor rises back to its relief over this distance past the flat zone


def puddle_outlines(puddles, rng):
    """Wavy outline per puddle: (cx, cz, rx, rz, phi, radial factor per segment)."""
    out = []
    ang = np.arange(PUDDLE_SEGS) * 2 * math.pi / PUDDLE_SEGS
    for (cx, cz, rx, rz, phi) in puddles:
        w1, w2, w3 = [rng.uniform(0, 6.28) for _ in range(3)]
        radial = 1.0 + 0.16 * np.sin(2 * ang + w1) + 0.10 * np.sin(3 * ang + w2) + 0.06 * np.sin(5 * ang + w3)
        out.append((cx, cz, rx, rz, phi, radial))
    return out


def puddle_distance(X, Z, o):
    """Distance estimate (metres, negative inside) from grid points to a puddle outline. Radial distance in the ellipse
    frame scaled by its short radius: never larger than the true distance, so a zone built on it is conservative."""
    cx, cz, rx, rz, phi, radial = o
    c, s_ = math.cos(phi), math.sin(phi)
    dx, dz = X - cx, Z - cz
    lx, lz = dx * c + dz * s_, -dx * s_ + dz * c
    a = np.mod(np.arctan2(lz / rz, lx / rx), 2 * math.pi)
    rho = np.hypot(lx / rx, lz / rz)
    k = a / (2 * math.pi) * PUDDLE_SEGS
    i0 = np.floor(k).astype(int) % PUDDLE_SEGS
    f = k - np.floor(k)
    rad = radial[i0] * (1 - f) + radial[(i0 + 1) % PUDDLE_SEGS] * f
    return (rho - rad) * min(rx, rz)


def flatten_for_puddles(X, Z, R, outlines, W, D, spacing):
    """Flattens the floor under every puddle (plus two grid cells round it) to the median relief of the floor round
    it, so the wet patch sits level with the floor instead of in a pit and no floor vertex rises through the disc; drops puddles that reach a panel edge, overlap another puddle's zone or
    would stand above the relief limit. Returns (R, kept [(outline, disc relief)], dropped count)."""
    margin = 2.0 * spacing
    taken = np.zeros(R.shape, bool)
    kept, dropped = [], 0
    d_edge = np.minimum(np.minimum(X, W - X), np.minimum(Z, D - Z))
    for o in outlines:
        dist = puddle_distance(X, Z, o)
        zone = dist <= margin
        reach = dist <= margin + PUDDLE_RAMP
        if not zone.any() or (d_edge[reach] < 0.12).any() or (taken & reach).any():
            dropped += 1
            continue
        r_flat = float(np.median(R[reach & ~zone])) if (reach & ~zone).any() else float(R[zone].mean())
        if r_flat + PUDDLE_LIFT > FLOOR_MAX_RELIEF - 0.0004:
            dropped += 1
            continue
        R = np.where(reach, r_flat + (R - r_flat) * smooth(margin, margin + PUDDLE_RAMP, dist), R)
        taken |= reach
        kept.append((o, r_flat + PUDDLE_LIFT))
    return R, kept, dropped


def build_floor_puddles(mb, kept):
    """One flat disc per kept puddle at its flat relief. UVs read the radial stain swatch in the floor texture."""
    su, sv, sr = PUDDLE_SWATCH
    uvr = (sr / TILE) * 0.97
    segs, rings = PUDDLE_SEGS, PUDDLE_RINGS
    ang = np.arange(segs) * 2 * math.pi / segs
    for (o, r_disc) in kept:
        cx, cz, rx, rz, phi, radial = o
        pts, uvp = [(0.0, 0.0)], [(0.0, 0.0)]
        for k in range(1, rings + 1):
            rho = k / rings
            for a_i in range(segs):
                pts.append((rho * radial[a_i] * math.cos(ang[a_i]), rho * radial[a_i] * math.sin(ang[a_i])))
                uvp.append((rho * math.cos(ang[a_i]), rho * math.sin(ang[a_i])))
        pts, uvp = np.array(pts), np.array(uvp)
        c, s_ = math.cos(phi), math.sin(phi)
        lx, lz = pts[:, 0] * rx, pts[:, 1] * rz
        x = cx + lx * c - lz * s_
        z = cz + lx * s_ + lz * c
        verts = np.stack([x, np.full(len(x), -r_disc), z], 1)
        uv = np.stack([su + uvp[:, 0] * uvr, sv + uvp[:, 1] * uvr], 1)
        base = mb.add(verts, uv)
        for a_i in range(segs):
            b_i = (a_i + 1) % segs
            mb.tri(base, base + 1 + a_i, base + 1 + b_i)
        for k in range(1, rings):
            for a_i in range(segs):
                b_i = (a_i + 1) % segs
                p0 = base + 1 + (k - 1) * segs + a_i
                p1 = base + 1 + (k - 1) * segs + b_i
                q0 = base + 1 + k * segs + a_i
                q1 = base + 1 + k * segs + b_i
                mb.tri(p0, q1, p1)
                mb.tri(p0, q0, q1)


# ----------------------------------------------------------------------------------------------
# mesh construction
# ----------------------------------------------------------------------------------------------
class MeshBuilder:
    def __init__(self):
        self.verts = []   # (x, y, z)
        self.uvs = []     # per vertex (u, v)
        self.tris = []
        self.mat = []

    def add(self, v, uv):
        base = len(self.verts)
        self.verts.extend(v.tolist())
        self.uvs.extend(uv.tolist())
        return base

    def tri(self, a, b, c, mat=0):
        self.tris.append((a, b, c))
        self.mat.append(mat)


def axis_steps(z0, z1, spacing):
    n = max(1, int(round((z1 - z0) / spacing)))
    return np.linspace(z0, z1, n + 1)


def wall_axes(W, H, s_eye):
    xs = np.linspace(0.0, W, max(2, int(round(W / s_eye))) + 1)
    segs = [axis_steps(0.0, 0.5, 2 * s_eye), axis_steps(0.5, 1.5, s_eye), axis_steps(1.5, 2.0, s_eye),
            axis_steps(2.0, H, 2 * s_eye)]
    zs = np.concatenate([segs[0]] + [sg[1:] for sg in segs[1:]])
    return xs, zs


def grid_tris(xs, zs):
    return 2 * (len(xs) - 1) * (len(zs) - 1)


def tri_v(z):
    """Mirrored world-scale v: damp bottom of the tile lies at the foot and again at the top of the wall."""
    t = z / TILE
    return np.where(t <= 1.0, t, 2.0 - t)


def sample_grid_surface(xs, zs, R, x, z):
    ix = np.clip(np.searchsorted(xs, x) - 1, 0, len(xs) - 2)
    iz = np.clip(np.searchsorted(zs, z) - 1, 0, len(zs) - 2)
    tx = (x - xs[ix]) / (xs[ix + 1] - xs[ix])
    tz = (z - zs[iz]) / (zs[iz + 1] - zs[iz])
    return (R[iz, ix] * (1 - tx) * (1 - tz) + R[iz, ix + 1] * tx * (1 - tz)
            + R[iz + 1, ix] * (1 - tx) * tz + R[iz + 1, ix + 1] * tx * tz)


def build_extras_wall(mb, xs, zs, R, W, H, rng, u_off):
    """Stones and roots as small patches resting on the grid surface (their rims sit 4 mm below it)."""
    max_r = WALL_MAX_RELIEF - 0.0035
    base_r = lambda x, z: np.maximum(sample_grid_surface(xs, zs, R, x, z) - 0.004, 0.0)

    # ---- stones
    n_stones = 8
    placed = []
    tries = 0
    while len(placed) < n_stones and tries < 400:
        tries += 1
        cx = rng.uniform(0.35, W - 0.35)
        cz = rng.uniform(0.35, H - 0.45)
        rx = rng.uniform(0.030, 0.07)
        rz = rx * rng.uniform(0.7, 1.15)
        if any(math.hypot(cx - p[0], cz - p[1]) < 0.5 for p in placed):
            continue
        placed.append((cx, cz, rx, rz))
    segs, rings = 12, 4
    for (cx, cz, rx, rz) in placed:
        phi = rng.uniform(0, 3.14)
        h = rng.uniform(0.018, 0.034)
        sw = STONE_SWATCHES[rng.integers(0, len(STONE_SWATCHES))]
        wob = [rng.uniform(0, 6.28) for _ in range(3)]
        cphi, sphi = math.cos(phi), math.sin(phi)
        idx = []
        ang = np.arange(segs) * 2 * math.pi / segs
        radial = 1.0 + 0.12 * np.sin(2 * ang + wob[0]) + 0.08 * np.sin(3 * ang + wob[1]) + 0.05 * np.sin(5 * ang + wob[2])
        pts = [(0.0, 0.0)]
        for k in range(1, rings + 1):
            rho = k / rings
            for a_i in range(segs):
                pts.append((rho * radial[a_i] * math.cos(ang[a_i]), rho * radial[a_i] * math.sin(ang[a_i])))
        pts = np.array(pts)
        lx, lz = pts[:, 0] * rx, pts[:, 1] * rz
        x = cx + lx * cphi - lz * sphi
        z = cz + lx * sphi + lz * cphi
        rr = np.sqrt(pts[:, 0] ** 2 + pts[:, 1] ** 2)
        rr_norm = np.clip(rr / np.maximum(np.concatenate([[1.0], np.tile(radial, rings)]), 1e-6), 0, 1)
        bump = h * np.clip(1.0 - rr_norm ** 2.2, 0, None) ** 0.55 * (1.0 + 0.15 * np.sin(4 * np.arctan2(pts[:, 1], pts[:, 0]) + wob[1]) * rr_norm)
        r = np.minimum(base_r(x, z) + bump, max_r)
        y = -r + 0.0
        su, sv, _ = sw
        # the rim ring maps past the swatch's soft edge onto plain earth, so the stone blends into the wall
        u = su + (pts[:, 0] * 1.25) * (STONE_SWATCH_R / TILE) * 1.0
        v = sv + (pts[:, 1] * 1.25) * (STONE_SWATCH_R / TILE_V)
        base = mb.add(np.stack([x, y, z], 1), np.stack([u, v], 1))
        for a_i in range(segs):
            b_i = (a_i + 1) % segs
            mb.tri(base, base + 1 + a_i, base + 1 + b_i)
        for k in range(1, rings):
            for a_i in range(segs):
                b_i = (a_i + 1) % segs
                p0 = base + 1 + (k - 1) * segs + a_i
                p1 = base + 1 + (k - 1) * segs + b_i
                q0 = base + 1 + k * segs + a_i
                q1 = base + 1 + k * segs + b_i
                mb.tri(p0, q1, p1)
                mb.tri(p0, q0, q1)

    # ---- roots
    def root(x0, z0, heading, length_m, rw0, hfac, wander):
        step = 0.025
        nseg = max(6, int(length_m / step))
        pts, widths = [], []
        x, z, th = x0, z0, heading
        for i in range(nseg + 1):
            pts.append((x, z))
            t = i / nseg
            widths.append(rw0 * (1.0 - 0.6 * t))
            th += rng.normal(0, wander)
            x += step * math.cos(th)
            z += step * math.sin(th)
        pts = np.array(pts)
        tang = np.gradient(pts, axis=0)
        tang /= np.linalg.norm(tang, axis=1, keepdims=True) + 1e-9
        nrm = np.stack([-tang[:, 1], tang[:, 0]], 1)
        across = 7
        base = len(mb.verts)
        for i in range(nseg + 1):
            t = i / nseg
            env = float(smooth(0.0, 0.1, t) * smooth(1.0, 0.82, t))
            for j in range(across):
                s = (j - (across - 1) / 2) / ((across - 1) / 2)
                px_ = pts[i, 0] + nrm[i, 0] * widths[i] * s
                pz_ = pts[i, 1] + nrm[i, 1] * widths[i] * s
                bump = widths[i] * hfac * max(0.0, 1.0 - s * s) ** 0.55 * env
                r = min(float(base_r(np.array(px_), np.array(pz_))) + bump, max_r)
                u = ROOT_UV["u0"] + (ROOT_UV["u1"] - ROOT_UV["u0"]) * t
                v = ROOT_UV["v0"] + (ROOT_UV["v1"] - ROOT_UV["v0"]) * (j / (across - 1))
                mb.verts.append((px_, -r + 0.0, pz_))
                mb.uvs.append((u, v))
        for i in range(nseg):
            for j in range(across - 1):
                a0 = base + i * across + j
                a1 = base + (i + 1) * across + j
                mb.tri(a0, a1, a1 + 1)
                mb.tri(a0, a1 + 1, a0 + 1)
        return pts, nseg

    n_roots = 3
    for _ in range(n_roots):
        x0 = rng.uniform(0.5, W - 0.5)
        z0 = rng.uniform(H - 0.55, H - 0.2)
        length = rng.uniform(0.55, 1.1)
        pts, nseg = root(x0, z0, -math.pi / 2 + rng.normal(0, 0.25), length, rng.uniform(0.014, 0.02), 0.8, 0.07)
        # side rootlet
        k = int(nseg * rng.uniform(0.25, 0.5))
        side = rng.choice([-1, 1])
        root(pts[k, 0], pts[k, 1], -math.pi / 2 + side * rng.uniform(0.5, 0.9), length * 0.4, 0.008, 0.8, 0.1)


def mesh_from_builder(name, mb):
    verts = np.array(mb.verts, np.float32)
    tris = np.array(mb.tris, np.int32)
    me = bpy.data.meshes.new(name)
    me.vertices.add(len(verts))
    me.vertices.foreach_set("co", verts.reshape(-1))
    me.loops.add(len(tris) * 3)
    me.polygons.add(len(tris))
    me.loops.foreach_set("vertex_index", tris.reshape(-1))
    me.polygons.foreach_set("loop_start", np.arange(len(tris), dtype=np.int32) * 3)
    me.polygons.foreach_set("loop_total", np.full(len(tris), 3, np.int32))
    me.update(calc_edges=True)
    uvs = np.array(mb.uvs, np.float32)
    layer = me.uv_layers.new(name="UVMap")
    layer.data.foreach_set("uv", uvs[tris.reshape(-1)].reshape(-1))
    me.polygons.foreach_set("use_smooth", np.ones(len(tris), bool))
    me.polygons.foreach_set("material_index", np.array(mb.mat, np.int32))
    me.validate(verbose=True)
    return me


def build_panel(name, p, mat):
    """Build a panel; for walls, grow the grid spacing until grid + stones + roots fit the triangle limit."""
    budget = 2300
    while True:
        ob, info = _build_panel(name, p, mat, budget)
        limit = WALL_TRI_LIMIT if p["kind"] == "wall" else FLOOR_TRI_LIMIT
        tris = len(ob.data.polygons)
        if tris <= limit:
            return ob, info
        log("%s: %d tris over limit %d, retrying with larger spacing" % (name, tris, limit))
        me = ob.data
        bpy.data.objects.remove(ob)
        bpy.data.meshes.remove(me)
        budget += tris - limit + 40


def _build_panel(name, p, mat, extras_budget):
    rng = np.random.default_rng(p["seed"])
    W, H = p["W"], p["H"]
    u_off = rng.uniform(0, 1)
    mb = MeshBuilder()
    if p["kind"] == "wall":
        field, res = wall_field(W, H, rng)
        # border window and relief clamp
        s = 0.025
        while True:
            xs, zs = wall_axes(W, H, s)
            if grid_tris(xs, zs) + extras_budget <= WALL_TRI_LIMIT:
                break
            s += 0.0005
        X, Z = np.meshgrid(xs, zs)
        R = bilinear(field, res, X, Z)
        d = np.minimum(np.minimum(X, W - X), np.minimum(Z, H - Z))
        R = R * smooth(0.0, 0.12, d)
        R = np.clip(R, 0.0, WALL_MAX_RELIEF - 0.004)
        R = np.where(d <= 1e-9, 0.0, np.maximum(R, 0.0015))
        uvu = X / TILE + u_off
        uvv = Z / TILE_V
        max_rel = WALL_MAX_RELIEF
    else:
        puddles = [(rng.uniform(0.9, W - 0.9), rng.uniform(0.9, H - 0.9), rng.uniform(0.35, 0.7), rng.uniform(0.28, 0.5),
                    rng.uniform(0, 3.14)) for _ in range(5)]
        field, res = floor_field(W, H, rng, puddles)
        puddle_tris = 5 * PUDDLE_SEGS * (2 * PUDDLE_RINGS - 1)
        s = 0.098
        while True:
            nxc = int(round(W / s))
            nzc = int(round(H / s))
            if 2 * nxc * nzc + puddle_tris <= FLOOR_TRI_LIMIT - 20:
                break
            s += 0.001
        xs = np.linspace(0.0, W, nxc + 1)
        zs = np.linspace(0.0, H, nzc + 1)
        X, Z = np.meshgrid(xs, zs)
        R = bilinear(field, res, X, Z)
        d = np.minimum(np.minimum(X, W - X), np.minimum(Z, H - Z))
        R = R * smooth(0.0, 0.10, d)
        R = np.clip(R, 0.0, FLOOR_MAX_RELIEF - 0.002)
        R = np.where(d <= 1e-9, 0.0, np.maximum(R, 0.001))
        v_off = rng.uniform(0, 1)
        R, puddles_kept, puddles_dropped = flatten_for_puddles(X, Z, R, puddle_outlines(puddles, rng), W, H, s)
        log("%s: %d puddles on flattened dips, %d dropped (edge, overlap or relief limit)" % (name, len(puddles_kept), puddles_dropped))
        uvu = X / TILE + u_off
        uvv = Z / TILE + v_off
        max_rel = FLOOR_MAX_RELIEF

    nz_, nx_ = X.shape
    verts = np.stack([X, -R + 0.0, Z], -1).reshape(-1, 3)
    uvs = np.stack([uvu, uvv], -1).reshape(-1, 2)
    mb.add(verts, uvs)
    idx = np.arange(nx_ * nz_).reshape(nz_, nx_)
    for iz in range(nz_ - 1):
        for ix in range(nx_ - 1):
            a, b, c, dd = idx[iz, ix], idx[iz, ix + 1], idx[iz + 1, ix + 1], idx[iz + 1, ix]
            if (ix + iz) % 2 == 0:
                mb.tri(a, b, c)
                mb.tri(a, c, dd)
            else:
                mb.tri(a, b, dd)
                mb.tri(b, c, dd)
    n_grid_verts = nx_ * nz_
    n_grid_tris = len(mb.tris)
    if p["kind"] == "wall":
        build_extras_wall(mb, xs, zs, R, W, H, rng, u_off)
    else:
        build_floor_puddles(mb, puddles_kept)
    me = mesh_from_builder(name, mb)
    ob = bpy.data.objects.new(name, me)
    ob.data.materials.append(mat)
    return ob, dict(grid_verts=n_grid_verts, grid_tris=n_grid_tris, spacing=float(s), cols=nx_ - 1, rows=nz_ - 1,
                    max_relief=max_rel)


# ----------------------------------------------------------------------------------------------
# wall_tally: scratched tally strokes and the word LANDLORD, a cut-out overlay on wall_a
# ----------------------------------------------------------------------------------------------
TALLY_RECT = dict(x0=1.05, x1=2.35, z0=0.20, z1=2.20)
TALLY_TRI_LIMIT = 4000
TALLY_OFFSET = 0.003
TALLY_SEED = 90210
LETTERS = {  # polylines in a 0..1 (width fraction 0.8) x 0..1 box
    "L": [[(0, 1), (0, 0), (0.8, 0)]],
    "A": [[(0, 0), (0.4, 1), (0.8, 0)], [(0.15, 0.4), (0.65, 0.4)]],
    "N": [[(0, 0), (0, 1), (0.8, 0), (0.8, 1)]],
    "D": [[(0, 0), (0, 1), (0.45, 1), (0.8, 0.72), (0.8, 0.28), (0.45, 0), (0, 0)]],
    "O": [[(0.4, 0), (0.06, 0.18), (0.0, 0.5), (0.06, 0.82), (0.4, 1), (0.74, 0.82), (0.8, 0.5), (0.74, 0.18), (0.4, 0)]],
    "R": [[(0, 0), (0, 1), (0.5, 1), (0.8, 0.86), (0.8, 0.62), (0.5, 0.46), (0, 0.46)], [(0.42, 0.46), (0.8, 0)]],
}




def build_tally(wall_obj, mat, origin_y=-1.0):
    """The tally overlay as a copy of the shell's own north-wall faces inside TALLY_RECT (cut exactly at the rect),
    each vertex pushed toward the room so it stands TALLY_OFFSET in front of the shell along the surface normal. It
    follows the dug relief face for face, so no shell triangle can rise through it between overlay vertices."""
    r = TALLY_RECT
    dg = bpy.context.evaluated_depsgraph_get()
    ev = wall_obj.evaluated_get(dg)
    bm = bmesh.new()
    bm.from_mesh(ev.to_mesh())
    ev.to_mesh_clear()
    bm.transform(wall_obj.matrix_world)
    bm.normal_update()
    # the north wall faces the room (-Y) and stands behind origin_y
    drop = [f for f in bm.faces if f.normal.y > -0.2 or f.calc_center_median().y < origin_y + 0.4
            or not (r["x0"] - 0.2 < f.calc_center_median().x < r["x1"] + 0.2)
            or not (r["z0"] - 0.2 < f.calc_center_median().z < r["z1"] + 0.2)]
    bmesh.ops.delete(bm, geom=drop, context="FACES")
    for co, no, outer in ((r["x0"], (1, 0, 0), "inner"), (r["x1"], (1, 0, 0), "outer"),
                          (r["z0"], (0, 0, 1), "inner"), (r["z1"], (0, 0, 1), "outer")):
        geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
        pt = (co, 0, 0) if no[0] else (0, 0, co)
        bmesh.ops.bisect_plane(bm, geom=geom, dist=1e-6, plane_co=pt, plane_no=no,
                               clear_inner=(outer == "inner"), clear_outer=(outer == "outer"))
    loose = [v for v in bm.verts if not v.link_faces]
    if loose:
        bmesh.ops.delete(bm, geom=loose, context="VERTS")
    bm.normal_update()
    if not bm.faces:
        raise RuntimeError("tally: no north-wall faces of %s inside the rect" % wall_obj.name)
    # push along -Y by offset / |n_y| (x and z stay put, so the cut edges stay on the rect)
    for v in bm.verts:
        n_y = abs(v.normal.y) if v.link_faces else 1.0
        v.co.y -= TALLY_OFFSET / max(0.6, n_y)
    verts = [tuple(v.co) for v in bm.verts]
    index = {v: i for i, v in enumerate(bm.verts)}
    mb = MeshBuilder()
    mb.verts = list(verts)
    mb.uvs = [((x - r["x0"]) / (r["x1"] - r["x0"]), (z - r["z0"]) / (r["z1"] - r["z0"])) for (x, y, z) in verts]
    bm.faces.ensure_lookup_table()
    tris = bmesh.ops.triangulate(bm, faces=bm.faces[:])["faces"]
    for f in tris:
        a, b, c = (index[v] for v in f.verts)
        mb.tri(a, b, c)
    bm.free()
    me = mesh_from_builder("wall_tally", mb)
    ob = bpy.data.objects.new("wall_tally", me)
    ob.data.materials.append(mat)
    log("wall_tally: %d tris copied from %s's north wall, %.1f mm out" % (len(me.polygons), wall_obj.name, TALLY_OFFSET * 1000))
    return ob


# ----------------------------------------------------------------------------------------------
# room_a: one hand-dug shell (rounded box, sagging ceiling), its hanging roots and a corner marker.
# Blender frame: X east, Y north, Z up, origin at the south-west floor corner of the concrete box.
# ----------------------------------------------------------------------------------------------
ROOM_W, ROOM_D, ROOM_H = 5.68, 4.74, 2.82
ROOM_MARGIN = 0.016          # every vertex stays at least this far inside the box
ROOM_R_VERT, ROOM_R_FLOOR, ROOM_R_CEIL = 0.30, 0.25, 0.30
ROOM_SEED = 4417
ROOM_TRI_LIMIT = 30000
ROOTS_TRI_LIMIT = 9000
ROOTS_WALL_CLEAR = 0.40      # every root vertex keeps this plan distance from the box walls
ROOTS_HEAD_CLEAR = 1.95      # and this height over the floor under it, so a 1.85 m player walks under
ROOTS_NW_CLEAR = (0.0, 2.40, 2.60, ROOM_D)   # x0, x1, y0, y1: Mr. Vance's north-west corner keeps a bare ceiling
ARCH = dict(x0=4.28, x1=5.48, zmax=2.30)
# keep-out boxes (x0, x1, y0, y1, z0, z1): wall bulge <= 3 cm, floor relief <= 6 mm inside them
KEEPOUTS = {
    "mattress": (0.03, 0.93, 2.24, 4.09, 0.0, 1.0),
    "west_behind_mattress": (-1.0, 0.40, 2.10, 4.20, 0.0, 1.6),
    "buckets": (0.08, 0.83, 4.29, 5.0, 0.0, 1.0),
    "vance": (0.88, 1.78, 3.84, 5.0, 0.0, 2.0),
    "shelf": (3.13, 4.63, 4.39, 5.0, 0.0, 1.5),
    "tv": (2.38, 2.88, 4.29, 5.0, 0.0, 1.4),
    "rats": (1.88, 3.08, 3.84, 4.24, 0.0, 0.5),
    "polaroids": (-1.0, 0.40, 1.24, 2.94, 0.6, 1.5),
    "arch_path": (4.18, 5.58, 0.0, 4.74, 0.0, 0.4),
}
WALL_ZONE_MAX = 0.03
FLOOR_ZONE_MAX = 0.006


def room_axes(s):
    m = ROOM_MARGIN
    xs_seg = [(m, ARCH["x0"]), (ARCH["x0"], ARCH["x1"]), (ARCH["x1"], ROOM_W - m)]
    xs = np.concatenate([axis_steps(a, b, s)[(0 if i == 0 else 1):] for i, (a, b) in enumerate(xs_seg)])
    ys = axis_steps(m, ROOM_D - m, s)
    z_seg = [(m, 0.5, 2 * s), (0.5, ARCH["zmax"], s), (ARCH["zmax"], ROOM_H - m, 2 * s)]
    zs = np.concatenate([axis_steps(a, b, sp)[(0 if i == 0 else 1):] for i, (a, b, sp) in enumerate(z_seg)])
    return xs, ys, zs


def smooth_noise3(rng, n_terms, wl_lo, wl_hi):
    dirs = rng.standard_normal((n_terms, 3))
    dirs /= np.linalg.norm(dirs, axis=1, keepdims=True)
    wl = rng.uniform(wl_lo, wl_hi, n_terms)
    ph = rng.uniform(0, 2 * math.pi, n_terms)
    amp = rng.uniform(0.6, 1.0, n_terms)

    def f(p):
        acc = np.zeros(len(p))
        for k in range(n_terms):
            acc += amp[k] * np.sin(2 * math.pi * (p @ dirs[k]) / wl[k] + ph[k])
        return acc / amp.sum()   # about -1..1
    return f


def box_dist(p, box):
    x0, x1, y0, y1, z0, z1 = box
    dx = np.maximum(np.maximum(x0 - p[:, 0], 0), p[:, 0] - x1)
    dy = np.maximum(np.maximum(y0 - p[:, 1], 0), p[:, 1] - y1)
    dz = np.maximum(np.maximum(z0 - p[:, 2], 0), p[:, 2] - z1)
    return np.sqrt(dx * dx + dy * dy + dz * dz)


def keep_weight(p):
    kw = np.zeros(len(p))
    for box in KEEPOUTS.values():
        kw = np.maximum(kw, smooth(0.25, 0.0, box_dist(p, box)))
    return kw


class RoomFields:
    """Per-face detail rasters plus the shared 3D low-frequency fields."""

    def __init__(self, rng):
        m = ROOM_MARGIN
        self.wall_ns = wall_field(ROOM_W - 2 * m, ROOM_H, rng)
        self.wall_ew = wall_field(ROOM_D - 2 * m, ROOM_H, rng)
        self.wall_ns2 = wall_field(ROOM_W - 2 * m, ROOM_H, rng)
        self.wall_ew2 = wall_field(ROOM_D - 2 * m, ROOM_H, rng)
        res = 0.01
        nx, ny = int((ROOM_W - 2 * m) / res) + 2, int((ROOM_D - 2 * m) / res) + 2
        fl = (0.007 + 0.002 * pnoise((ny, nx), rng, 30, 150, 1.4)).astype(np.float32)
        base = fl.copy()
        for _ in range(55):
            x, y = rng.uniform(0.2, ROOM_W - 0.2), rng.uniform(0.2, ROOM_D - 0.2)
            a = 0.075 * rng.uniform(0.8, 1.3) / res
            stamp(fl, None, base, x / res, y / res, a, a * rng.uniform(0.55, 0.75), rng.uniform(0, 6.28),
                  rng.choice([-1, 1]) * rng.uniform(0.1, 0.4), 0.0062 * rng.uniform(0.6, 1.2), 0.0025, 0.0)
        self.floor = (blur(fl, 1.0), res)
        cres = 0.02
        cx_, cy_ = int((ROOM_W - 2 * m) / cres) + 2, int((ROOM_D - 2 * m) / cres) + 2
        self.ceil = ((0.015 + 0.012 * pnoise((cy_, cx_), rng, 5, 25, 1.2) + 0.010 * pnoise((cy_, cx_), rng, 15, 60, 1.2)
                      ).astype(np.float32), cres)
        self.bulge = smooth_noise3(rng, 12, 0.9, 3.2)
        self.sag = smooth_noise3(rng, 8, 1.2, 3.5)
        self.path_pts = np.array([[4.88, 0.0], [4.35, 0.9], [3.15, 1.65], [2.05, 2.35], [1.05, 3.1]])
        t = np.linspace(0, 1, 200)
        seg_i = np.minimum((t * (len(self.path_pts) - 1)).astype(int), len(self.path_pts) - 2)
        fr = t * (len(self.path_pts) - 1) - seg_i
        pp = self.path_pts[seg_i] * (1 - fr)[:, None] + self.path_pts[seg_i + 1] * fr[:, None]
        pp = pp + np.stack([0.12 * np.sin(t * 17), 0.12 * np.cos(t * 13)], 1)
        self.path_dense = pp


def displace_room(P, nf, F):
    """Map base-box surface points to the rounded surface and push them inward. Returns positions, normals, D."""
    m = ROOM_MARGIN
    rad_lo = np.array([ROOM_R_VERT, ROOM_R_VERT, ROOM_R_FLOOR])
    rad_hi = np.array([ROOM_R_VERT, ROOM_R_VERT, ROOM_R_CEIL])
    lo = np.array([m, m, m]) + rad_lo
    hi = np.array([ROOM_W, ROOM_D, ROOM_H]) - m - rad_hi
    c = np.clip(P, lo, hi)
    d = P - c
    rad = np.where(d < 0, rad_lo, rad_hi)
    s = d / rad
    ns = np.linalg.norm(s, axis=1, keepdims=True)
    p_round = np.where(ns > 1e-9, c + rad * s / np.maximum(ns, 1e-9), P)
    n = s / rad
    n = n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)
    n = np.where(ns > 1e-9, n, nf)

    # arch threshold: the floor stays flat through the opening and fades back into the cove beside it
    dx_out = np.maximum(np.maximum(ARCH["x0"] - P[:, 0], 0), P[:, 0] - ARCH["x1"])
    w_x = smooth(0.25, 0.0, dx_out)
    t_c = smooth(0.40, 0.30, np.maximum(P[:, 1] - m, P[:, 2] - m))
    wt = (w_x * t_c)[:, None]
    p = p_round * (1 - wt) + P * wt
    # the displacement direction and weights must not depend on the face a seam vertex came from
    ceil_w = smooth(0.3, 0.8, n[:, 2])
    floor_w = smooth(0.3, 0.8, -n[:, 2])
    wall_w = np.clip(1.0 - ceil_w - floor_w, 0, 1) * (1 - wt[:, 0])

    # --- walls: low-frequency bulge, scoop relief from the face raster, arch lip
    B = np.clip(F.bulge(p) * 0.5 + 0.5, 0, 1) ** 1.3
    bulge = 0.20 * B
    det_w = np.zeros(len(P))
    horiz = wall_w > 0.02
    nxn, nyn = np.abs(n[:, 0]), np.abs(n[:, 1])
    for sel, field, u_idx in (
            (horiz & (nyn >= nxn) & (nf[:, 1] < 0), F.wall_ns, 0), (horiz & (nyn >= nxn) & (nf[:, 1] > 0), F.wall_ns2, 0),
            (horiz & (nyn < nxn) & (nf[:, 0] < 0), F.wall_ew, 1), (horiz & (nyn < nxn) & (nf[:, 0] > 0), F.wall_ew2, 1)):
        if not sel.any():
            continue
        fld, res = field
        u = P[sel, u_idx] - m
        raw = bilinear(fld, res, u, P[sel, 2])
        wface = (ROOM_W if u_idx == 0 else ROOM_D) - 2 * m
        d_e = np.minimum(np.minimum(u, wface - u), np.minimum(P[sel, 2] - m, ROOM_H - m - P[sel, 2]))
        det_w[sel] = np.clip(raw - 0.012, 0, 0.045) * smooth(0.25, 0.45, d_e)
    # lip rolled in around the arch rim
    dxr = np.maximum(np.maximum(ARCH["x0"] - P[:, 0], 0), P[:, 0] - ARCH["x1"])
    dzr = np.maximum(P[:, 2] - ARCH["zmax"], 0)
    lip = 0.07 * smooth(0.18, 0.0, np.sqrt(dxr ** 2 + dzr ** 2)) * smooth(0.4, 0.2, P[:, 1] - m)
    D_wall = bulge + det_w + lip
    kw = keep_weight(p)
    D_wall = D_wall * (1 - kw) + np.minimum(D_wall, WALL_ZONE_MAX) * kw

    # --- floor: scrapes, flattened trodden path, flat in the keep-outs
    fl, fres = F.floor
    det_f = np.clip(bilinear(fl, fres, np.clip(P[:, 0] - m, 0, None), np.clip(P[:, 1] - m, 0, None)), 0, 0.012)
    dd = np.min(np.linalg.norm(p[:, None, :2] - F.path_dense[None, ::4, :], axis=2), axis=1) if len(p) < 40000 else None
    path_mask = smooth(0.55, 0.25, dd)
    D_floor = det_f * (1 - 0.85 * path_mask)
    D_floor = D_floor * (1 - kw) + np.minimum(D_floor, FLOOR_ZONE_MAX) * kw
    # the threshold in the arch stays flat
    D_floor = D_floor * (1 - w_x * t_c)

    # --- ceiling: sag between z 2.80 and 2.45 plus dirt lumps
    dist_wall = np.minimum(np.minimum(p[:, 0], ROOM_W - p[:, 0]), np.minimum(p[:, 1], ROOM_D - p[:, 1]))
    bowl = smooth(0.0, 1.0, dist_wall)
    sagv = 0.30 * bowl * (0.72 + 0.28 * np.clip(F.sag(p) * 0.5 + 0.5, 0, 1))
    cv, cres = F.ceil
    det_c = np.clip(bilinear(cv, cres, np.clip(P[:, 0] - m, 0, None), np.clip(P[:, 1] - m, 0, None)), 0, 0.04) * bowl
    D_ceil = np.minimum(sagv + det_c, 0.35)

    D = wall_w * D_wall + floor_w * D_floor + ceil_w * D_ceil
    return p - n * D[:, None], n, D


def relax_uv(Q, UV0, tile, iters=400, arc_init=True):
    """Grid UVs whose edge lengths match the displaced surface at one repeat per tile metres in every direction.
    Q (na, nb, 3) surface points, UV0 (na, nb, 2) planar start. Springs along both grid axes and both diagonals,
    Jacobi steps; the mean UV stays where the planar start put it."""
    # start from arc length along each grid line, measured out from the middle row and column (exact along the
    # grid lines, so the springs only have to remove the shear)
    na, nb = Q.shape[:2]
    da = np.concatenate([np.zeros((1, nb)), np.cumsum(np.linalg.norm(np.diff(Q, axis=0), axis=-1), axis=0)], 0)
    db = np.concatenate([np.zeros((na, 1)), np.cumsum(np.linalg.norm(np.diff(Q, axis=1), axis=-1), axis=1)], 1)
    UV = np.zeros((na, nb, 2))
    if not arc_init:
        UV = UV0.astype(np.float64).copy()
    else:
        UV[..., 0] = (da - da[na // 2][None, :]) / tile * np.sign(UV0[-1, 0, 0] - UV0[0, 0, 0] + 1e-12) + UV0[na // 2, nb // 2, 0]
        UV[..., 1] = (db - db[:, nb // 2][:, None]) / tile * np.sign(UV0[0, -1, 1] - UV0[0, 0, 1] + 1e-12) + UV0[na // 2, nb // 2, 1]
    pairs = [((slice(None, -1), slice(None)), (slice(1, None), slice(None))),
             ((slice(None), slice(None, -1)), (slice(None), slice(1, None))),
             ((slice(None, -1), slice(None, -1)), (slice(1, None), slice(1, None))),
             ((slice(None, -1), slice(1, None)), (slice(1, None), slice(None, -1)))]
    targets = [np.linalg.norm(Q[b_] - Q[a_], axis=-1) / tile for a_, b_ in pairs]
    mean0 = UV.mean((0, 1))
    for _ in range(iters):
        acc = np.zeros_like(UV)
        cnt = np.zeros(UV.shape[:2])
        for (a_, b_), L in zip(pairs, targets):
            d = UV[b_] - UV[a_]
            cur = np.linalg.norm(d, axis=-1) + 1e-12
            corr = ((cur - L) / cur)[..., None] * d * 0.5
            acc[a_] += corr
            acc[b_] -= corr
            cnt[a_] += 1
            cnt[b_] += 1
        UV += 0.9 * acc / np.maximum(cnt, 1)[..., None]
    UV += mean0 - UV.mean((0, 1))
    return UV


def build_room(mat, s):
    """One closed shell from six grids that share their edge coordinates, welded after the displacement."""
    m = ROOM_MARGIN
    rng = np.random.default_rng(ROOM_SEED)
    F = build_room.fields if hasattr(build_room, "fields") else None
    if F is None:
        F = RoomFields(rng)
        build_room.fields = F
    xs, ys, zs = room_axes(s)
    faces = []   # (P grid (A,B,3), outward normal, uv function)
    def grid(fa, fb, make):
        A, B = np.meshgrid(fa, fb, indexing="ij")
        return make(A, B)
    uo = np.random.default_rng(ROOM_SEED + 1).uniform(0, 1, 6)
    specs = [
        ("south", xs, zs, lambda a, b: np.stack([a, np.full_like(a, m), b], -1), (0, -1, 0), lambda a, b, k: (a / TILE + uo[0], b / TILE_V)),
        ("north", xs, zs, lambda a, b: np.stack([a, np.full_like(a, ROOM_D - m), b], -1), (0, 1, 0), lambda a, b, k: (a / TILE + uo[1], b / TILE_V)),
        ("west", ys, zs, lambda a, b: np.stack([np.full_like(a, m), a, b], -1), (-1, 0, 0), lambda a, b, k: (a / TILE + uo[2], b / TILE_V)),
        ("east", ys, zs, lambda a, b: np.stack([np.full_like(a, ROOM_W - m), a, b], -1), (1, 0, 0), lambda a, b, k: (a / TILE + uo[3], b / TILE_V)),
        ("floor", xs, ys, lambda a, b: np.stack([a, b, np.full_like(a, m)], -1), (0, 0, -1), lambda a, b, k: (a / TILE + uo[4], b / TILE)),
        ("ceiling", xs, ys, lambda a, b: np.stack([a, b, np.full_like(a, ROOM_H - m)], -1), (0, 0, 1), lambda a, b, k: (a / TILE + uo[5], b / TILE_V)),
    ]
    mb = MeshBuilder()
    for name, fa, fb, make, nfv, uvf in specs:
        A, B = np.meshgrid(fa, fb, indexing="ij")
        P = make(A, B).reshape(-1, 3)
        nf = np.tile(np.array(nfv, float), (len(P), 1))
        pos, nrm, D = displace_room(P, nf, F)
        u, v = uvf(A.reshape(-1), B.reshape(-1), 0)
        na, nb = len(fa), len(fb)
        uv = relax_uv(pos.reshape(na, nb, 3), np.stack([u, v], 1).reshape(na, nb, 2), TILE).reshape(-1, 2)
        base = mb.add(pos, uv)
        idx = np.arange(na * nb).reshape(na, nb) + base
        # inward-facing winding: compare the grid axes against the inward normal
        ea = np.zeros(3); eb = np.zeros(3)
        ea[:] = (P[(nb) ] - P[0]) if na > 1 else 0   # step along the first axis
        eb[:] = P[1] - P[0]
        cross = np.cross(ea, eb)
        flip = float(np.dot(cross, -np.array(nfv, float))) < 0
        for i in range(na - 1):
            for j in range(nb - 1):
                a, b_, c_, d_ = idx[i, j], idx[i + 1, j], idx[i + 1, j + 1], idx[i, j + 1]
                tris = ((a, b_, c_), (a, c_, d_)) if (i + j) % 2 == 0 else ((a, b_, d_), (b_, c_, d_))
                for t in tris:
                    if name == "south":
                        cx = (P[t[0] - base, 0] + P[t[1] - base, 0] + P[t[2] - base, 0]) / 3
                        cz = (P[t[0] - base, 2] + P[t[1] - base, 2] + P[t[2] - base, 2]) / 3
                        if ARCH["x0"] < cx < ARCH["x1"] and cz < ARCH["zmax"]:
                            continue
                    mb.tri(*((t[0], t[2], t[1]) if flip else t), mat=(1 if name == "floor" else 0))
    me = mesh_from_builder("room_a", mb)
    import bmesh
    bm = bmesh.new()
    bm.from_mesh(me)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    bm.to_mesh(me)
    bm.free()
    me.polygons.foreach_set("use_smooth", np.ones(len(me.polygons), bool))
    me.update()
    return me


def build_room_roots(room_ob, mat, rng):
    """Tree roots hanging from the clay ceiling, all from their own random stream `rng`.

    Clumps come out of short cracks (emergence points strung along a curved line) or one spot (within a few
    centimetres); a few roots run along the ceiling half sunk into the clay before they peel off and drop, with fine
    roots falling from their run; single long hair roots hang free between the clumps. Most roots are 3-10 mm across,
    the main roots 12-18 mm; every one tapers to a hair-fine tip, hangs in a soft gravity curve with a slow two-axis
    sway (a loose twist), and carries short drooping rootlets along it and a few fibres at its tip.
    Limits: every vertex keeps ROOTS_WALL_CLEAR from the walls in plan, stays out of ROOTS_NW_CLEAR and stays
    ROOTS_HEAD_CLEAR above the highest floor point under the ceiling area.
    Bark UVs (cellar_root): u around the root, v along it, ROOT_UV_TILE metres per repeat."""
    from mathutils import Vector
    from mathutils.bvhtree import BVHTree
    import cellar_props as props
    dg = bpy.context.evaluated_depsgraph_get()
    bvh = BVHTree.FromObject(room_ob, dg)
    m = props.Mesh()
    lo_x, hi_x = ROOTS_WALL_CLEAR, ROOM_W - ROOTS_WALL_CLEAR
    lo_y, hi_y = ROOTS_WALL_CLEAR, ROOM_D - ROOTS_WALL_CLEAR
    nw = ROOTS_NW_CLEAR

    def ray_z(x, y, up):
        hit = bvh.ray_cast(Vector((x, y, 1.0)), Vector((0.0, 0.0, 1.0 if up else -1.0)))
        if hit[0] is None:
            raise RuntimeError("roots: %s ray missed room_a at %.3f %.3f" % ("ceiling" if up else "floor", x, y))
        return hit[0].z

    # one floor height for the whole root area: the highest floor point under it
    floor_top = max(ray_z(x, y, False) for x in np.arange(lo_x, hi_x + 1e-6, 0.05) for y in np.arange(lo_y, hi_y + 1e-6, 0.05))
    z_low = floor_top + ROOTS_HEAD_CLEAR + 0.01      # 1 cm spare under the stated clearance

    def in_plan(P, pad):
        P = np.atleast_2d(P)
        inside = (P[:, 0] >= lo_x + pad) & (P[:, 0] <= hi_x - pad) & (P[:, 1] >= lo_y + pad) & (P[:, 1] <= hi_y - pad)
        corner = (P[:, 0] >= nw[0] - pad) & (P[:, 0] <= nw[1] + pad) & (P[:, 1] >= nw[2] - pad) & (P[:, 1] <= nw[3] + pad)
        return bool(np.all(inside & ~corner))

    def unit(v):
        v = np.asarray(v, float)
        return v / (np.linalg.norm(v) + 1e-12)

    def arc(pts):
        return np.concatenate([[0.0], np.cumsum(np.linalg.norm(np.diff(pts, axis=0), axis=1))])

    def hang(p0, d0, length, step, droop, sway, settle=-0.25):
        """Soft hanging curve from p0 along d0: gravity turns it down at `droop` per metre, a slow sway on two
        horizontal axes a quarter phase apart (wavelength 0.2-0.6 m, `sway` per metre) bends it and twists it like a
        loose helix. After the first 6 cm it never climbs back toward the ceiling."""
        n = max(2, int(math.ceil(length / step)))
        ds = length / n
        d = unit(d0)
        a = rng.uniform(0, 2 * math.pi)
        e1 = np.array([math.cos(a), math.sin(a), 0.0])
        e2 = np.array([-e1[1], e1[0], 0.0])
        lam = rng.uniform(0.20, 0.55)
        lam2 = lam * rng.uniform(0.85, 1.35)
        ph = rng.uniform(0, 2 * math.pi)
        ph2 = ph + 0.5 * math.pi + rng.normal(0, 0.4)
        pts = [np.asarray(p0, float)]
        s = 0.0
        for _ in range(n):
            s += ds
            w = sway * (math.sin(2 * math.pi * s / lam + ph) * e1 + 0.8 * math.sin(2 * math.pi * s / lam2 + ph2) * e2)
            jit = rng.normal(0, 0.25 * sway, 3) * np.array([1.0, 1.0, 0.3])
            d = unit(d + (np.array([0.0, 0.0, -droop]) + w + jit) * ds)
            if s > 0.06 and d[2] > settle:
                d[2] = settle
                d = unit(d)
            pts.append(pts[-1] + d * ds)
        return np.array(pts)

    def cut_low(pts):
        """Shorten a path where it first sinks under the head-clearance height (the taper is laid on afterwards)."""
        below = np.flatnonzero(pts[:, 2] < z_low + 0.002)
        if len(below) == 0:
            return pts
        k = int(below[0])
        if k < 2:
            return None
        a, b = pts[k - 1], pts[k]
        f = (a[2] - (z_low + 0.002)) / max(a[2] - b[2], 1e-9)
        return np.vstack([pts[:k], a + (b - a) * f])

    def taper(pts, r0, r_tip, power, knots=0, flare=0.0, s_surface=0.0):
        s = arc(pts)
        t = s / max(s[-1], 1e-9)
        r = r_tip + (r0 - r_tip) * (1 - t) ** power
        for _ in range(knots):
            c, w = rng.uniform(0.10, 0.80), rng.uniform(0.03, 0.08)
            r = r * (1 + rng.choice([-1, 1]) * rng.uniform(0.08, 0.20) * np.exp(-((t - c) / w) ** 2))
        if flare:
            r = r * (1 + flare * np.exp(-np.maximum(s - s_surface, 0.0) / 0.025))
        return r

    stats = dict(main=0, runner=0, fine=0, hair=0, rootlet=0, fibre=0, skipped=0, over_budget=0)
    tris_by = dict(main=0, runner=0, fine=0, hair=0, rootlet=0, fibre=0)
    strands = []

    def strand(kind, pts, radii, sides, flat_top=0.0, twist=0.0):
        """Add one closed-tip tube when it keeps every limit; returns False when it was left out."""
        if pts is None or len(pts) < 2:
            stats["skipped"] += 1
            return False
        if not in_plan(pts, float(radii.max()) + 0.002) or float((pts[:, 2] - radii).min()) < z_low:
            stats["skipped"] += 1
            return False
        if len(m.tris) + 2 * sides * (len(pts) - 1) + sides > ROOTS_TRI_LIMIT:
            stats["over_budget"] += 1
            return False
        n = len(pts)
        t = np.linspace(0, 1, n)
        lumps = rng.uniform(-0.07, 0.07, (n, sides))
        ph = rng.uniform(0, 2 * math.pi)
        flat = 0.04 + flat_top * np.exp(-t / 0.15)    # pressed flat where it leaves the clay, rounder further down

        def jit(i, j):
            a = 2 * math.pi * j / sides
            return flat[i] * math.cos(2 * (a - twist * t[i]) + ph) + lumps[i, j]
        t0 = len(m.tris)
        props.tube(m, pts, radii, sides, mat=0, uv_tile=props.ROOT_UV_TILE, uv_off=tuple(rng.uniform(0, 1, 2)),
                   cap_start=False, cap_end=True, jitter=jit)
        m.orient_closed(t0)
        stats[kind] += 1
        tris_by[kind] += len(m.tris) - t0
        s_ = arc(pts)
        # thickness 5 cm along the root, past the flare where it leaves the clay
        strands.append(dict(kind=kind, d_top=2 * float(np.interp(min(0.05, 0.5 * s_[-1]), s_, radii)), length=float(s_[-1]),
                            drop=float(pts[0, 2] - pts[:, 2].min()), low=float((pts[:, 2] - radii).min())))
        return True

    def offshoots(pts, radii, n_lat, n_tip):
        """Short drooping rootlets along a root and a few fibres fanning out of its last centimetres."""
        s = arc(pts)
        L = s[-1]
        for _ in range(n_lat):
            k = int(np.searchsorted(s, rng.uniform(0.12, 0.85) * L))
            k = min(max(k, 1), len(pts) - 2)
            tan = unit(pts[k + 1] - pts[k - 1])
            out = unit(np.cross(tan, unit(rng.normal(0, 1, 3))))
            out[2] = -abs(out[2]) - rng.uniform(0.2, 0.7)
            r0 = float(np.clip(radii[k] * 0.42, 0.0005, 0.0014))
            lp = cut_low(hang(pts[k], out, rng.uniform(0.04, 0.14), 0.035, rng.uniform(10, 18), rng.uniform(2, 4)))
            if lp is not None:
                strand("rootlet", lp, taper(lp, r0, 0.00018, 1.3), 3)
        tip_d = unit(pts[-1] - pts[-2])
        for _ in range(n_tip):
            k = len(pts) - 1 - int(rng.integers(0, min(4, len(pts) - 1)))
            spread = unit(rng.normal(0, 1, 3) * np.array([1.0, 1.0, 0.3]))
            r0 = float(np.clip(radii[k] * 0.9, 0.0005, 0.0012))
            lp = cut_low(hang(pts[k], tip_d + spread * rng.uniform(0.4, 1.0), rng.uniform(0.04, 0.12), 0.035,
                              rng.uniform(8, 16), rng.uniform(2.5, 4.5)))
            if lp is not None:
                strand("fibre", lp, taper(lp, r0, 0.00015, 1.2), 3)

    # per kind: radius at the ceiling, tip radius, taper power, sides, path step, droop, sway, flare, length
    # (fraction of the drop available above the head-clearance height), rootlets along it, fibres at its tip
    KIND = {
        "main": dict(r0=(0.0060, 0.0090), tip=None, pw=(0.6, 1.0), sides=6, step=0.032, droop=(2.5, 4.5), sway=(2.5, 4.5),
                     flare=0.35, knots=(2, 4), flat=0.16, twist=(2, 5), length=(0.40, 0.65), lat=(2, 4), fib=(1, 3)),
        "fine": dict(r0=(0.0015, 0.0050), tip=0.0003, pw=(1.4, 2.2), sides=None, step=0.055, droop=(5, 10), sway=(2.0, 4.0),
                     flare=0.25, knots=(0, 2), flat=0.06, twist=(1, 3), length=(0.30, 0.85), lat=(0, 1), fib=(0, 1)),
        "hair": dict(r0=(0.0009, 0.0016), tip=0.0002, pw=(1.2, 1.8), sides=3, step=0.07, droop=(8, 14), sway=(2.5, 4.5),
                     flare=0.20, knots=(0, 1), flat=0.0, twist=(0, 1), length=(0.60, 1.00), lat=(0, 1), fib=(0, 1)),
    }

    def thin_sides(r0):
        return 3 if r0 < 0.0022 else (4 if r0 < 0.0035 else 5)

    def split(pts, radii):
        """A main root keeps its thickness most of the way and then divides into two or three finer roots."""
        K = KIND["fine"]
        tan = unit(pts[-1] - pts[-2])
        for _ in range(int(rng.integers(2, 4))):
            k = len(pts) - 1 - int(rng.integers(0, min(3, len(pts) - 1)))
            spread = unit(rng.normal(0, 1, 3) * np.array([1.0, 1.0, 0.2]))
            p0 = pts[k]
            avail = p0[2] - z_low
            if avail < 0.08:
                stats["skipped"] += 1
                continue
            lp = cut_low(hang(p0, tan + spread * rng.uniform(0.3, 0.8), min(rng.uniform(0.5, 1.0) * avail, 0.5), K["step"],
                              rng.uniform(*K["droop"]), rng.uniform(*K["sway"])))
            if lp is None:
                stats["skipped"] += 1
                continue
            r0 = max(float(radii[k]) * rng.uniform(0.5, 0.7), 0.0015)
            rr = taper(lp, r0, K["tip"], rng.uniform(*K["pw"]), 0, 0.0)
            if strand("fine", lp, rr, thin_sides(r0), 0.1, rng.uniform(0, 2)):
                offshoots(lp, rr, int(rng.integers(0, 2)), int(rng.integers(0, 2)))

    def drop_root(kind, x, y, d0, r_scale=1.0):
        """One root out of the ceiling at (x, y): its first 2 cm run inside the clay, then it hangs."""
        K = KIND[kind]
        cz = ray_z(x, y, True)
        p0 = np.array([x, y, min(cz + 0.02, ROOM_H - 0.02)])
        avail = p0[2] - z_low
        if avail < 0.12:
            stats["skipped"] += 1
            return
        d0 = unit(d0)
        length = min(rng.uniform(*K["length"]) * avail, 0.95)
        pts = cut_low(hang(p0, d0, length, K["step"], rng.uniform(*K["droop"]), rng.uniform(*K["sway"])))
        if pts is None:
            stats["skipped"] += 1
            return
        r0 = rng.uniform(*K["r0"]) * r_scale
        r_tip = K["tip"] if K["tip"] is not None else r0 * rng.uniform(0.40, 0.55)
        radii = taper(pts, r0, r_tip, rng.uniform(*K["pw"]), int(rng.integers(*K["knots"])), K["flare"],
                      0.02 / max(-d0[2], 0.3))
        sides = K["sides"] or thin_sides(r0)
        if strand(kind, pts, radii, sides, K["flat"], rng.uniform(*K["twist"])):
            offshoots(pts, radii, int(rng.integers(*K["lat"])), int(rng.integers(*K["fib"])))
            if kind == "main":
                split(pts, radii)

    def outward(dx, dy, tilt):
        h = unit((dx, dy, 0.0)) if math.hypot(dx, dy) > 1e-6 else unit((rng.normal(), rng.normal(), 0.0))
        h = unit(h + 0.4 * np.array([rng.normal(), rng.normal(), 0.0]))
        return h * tilt + np.array([0.0, 0.0, -1.0])

    def crack(x, y):
        """Roots strung along a short curved crack: one main root near its middle, fine roots and hairs along it."""
        th = rng.uniform(0, math.pi)
        Lc = rng.uniform(0.22, 0.45)
        bend = rng.uniform(-0.25, 0.25)
        t_dir = np.array([math.cos(th), math.sin(th)])
        n_dir = np.array([-t_dir[1], t_dir[0]])
        roots = ["main"] + ["fine"] * int(rng.integers(5, 9)) + ["hair"] * int(rng.integers(4, 8))
        for i, kind in enumerate(roots):
            u = rng.uniform(-0.12, 0.12) if i == 0 else rng.uniform(-0.5, 0.5)
            off = bend * (1 - (2 * u) ** 2) * Lc * 0.5 + rng.normal(0, 0.008)
            p = np.array([x, y]) + t_dir * u * Lc + n_dir * off
            side = rng.choice([-1, 1])
            drop_root(kind, p[0], p[1], outward(*(n_dir * side), rng.uniform(0.15, 0.6)))

    def spot(x, y):
        """A tuft out of one spot: maybe a main root in the middle, fine roots and hairs fanning out around it."""
        roots = (["main"] if rng.random() < 0.7 else []) + ["fine"] * int(rng.integers(4, 7)) + ["hair"] * int(rng.integers(3, 6))
        for i, kind in enumerate(roots):
            if kind == "main":
                dx = dy = 0.0
            else:
                a, r = rng.uniform(0, 2 * math.pi), rng.uniform(0.015, 0.065)
                dx, dy = r * math.cos(a), r * math.sin(a)
            drop_root(kind, x + dx, y + dy, outward(dx, dy, rng.uniform(0.2, 0.7)))

    def runner(x, y):
        """A root running along the ceiling, a third sunk into the clay, that peels off and drops; fine roots hang
        from its run."""
        step = 0.025
        run = rng.uniform(0.30, 0.75)
        n = int(run / step)
        # heads roughly toward the middle of the room, so the run stays inside the root area
        head = math.atan2(ROOM_D / 2 - y, ROOM_W / 2 - x) + rng.uniform(-1.1, 1.1)
        lam, ph, amp = rng.uniform(0.3, 0.7), rng.uniform(0, 2 * math.pi), rng.uniform(0.15, 0.45)
        r0 = rng.uniform(0.0045, 0.0070)
        xy = [np.array([x, y])]
        ang = head
        for i in range(n):
            ang = head + amp * math.sin(2 * math.pi * (i + 1) * step / lam + ph)
            xy.append(xy[-1] + step * np.array([math.cos(ang), math.sin(ang)]))
        xy = np.array(xy)
        if not in_plan(np.c_[xy, np.zeros(len(xy))], 0.03):
            stats["skipped"] += 1
            return False
        cz = np.array([ray_z(p[0], p[1], True) for p in xy])
        cz_s = np.convolve(np.pad(cz, 1, mode="edge"), np.ones(3) / 3, mode="valid")
        r_run = r0 * (1 - 0.3 * np.arange(n + 1) / n)
        zz = cz_s - 0.35 * r_run
        zz[0] = min(cz[0] + 0.015, ROOM_H - 0.02)      # comes out of the clay at its start
        run_pts = np.c_[xy, zz]
        d_end = unit((math.cos(ang), math.sin(ang), -rng.uniform(0.6, 1.2)))
        avail = run_pts[-1, 2] - z_low
        drop = hang(run_pts[-1], d_end, min(rng.uniform(0.55, 0.95) * avail, 0.9), 0.03, rng.uniform(4, 7), rng.uniform(1.5, 3))
        pts = cut_low(np.vstack([run_pts, drop[1:]]))
        if pts is None:
            stats["skipped"] += 1
            return False
        s = arc(pts)
        t_run = s[n] / s[-1]
        # thickness holds along the run, then tapers hard down the drop to a hair tip
        t = s / s[-1]
        radii = 0.00035 + (r0 - 0.00035) * np.where(t <= t_run, 1 - 0.3 * t / t_run, 0.7 * ((1 - t) / (1 - t_run)) ** 1.4)
        radii = radii * (1 + 0.3 * np.exp(-s / 0.02))
        if not strand("runner", pts, radii, 6, 0.20, rng.uniform(1, 3)):
            return False
        if len(pts) - n >= 3:
            offshoots(pts[n:], radii[n:], int(rng.integers(2, 4)), int(rng.integers(2, 4)))
        # fine roots and hairs falling from the underside of the run
        for k in sorted(rng.choice(np.arange(max(2, n // 6), n), size=min(int(rng.integers(2, 5)), n - 2), replace=False).tolist()):
            kind = "fine" if rng.random() < 0.6 else "hair"
            K = KIND[kind]
            p0 = run_pts[k] - np.array([0.0, 0.0, 0.5 * r_run[k]])
            dd = unit(np.array([math.cos(head), math.sin(head), 0.0]) * rng.uniform(-0.3, 0.5) + np.array([0, 0, -1.0]))
            avail_k = p0[2] - z_low
            lp = cut_low(hang(p0, dd, min(rng.uniform(*K["length"]) * avail_k, 0.9), K["step"], rng.uniform(*K["droop"]),
                              rng.uniform(*K["sway"])))
            if lp is None:
                stats["skipped"] += 1
                continue
            rr0 = min(rng.uniform(*K["r0"]), 0.6 * r_run[k])
            rr = taper(lp, rr0, K["tip"], rng.uniform(*K["pw"]), 0, 0.0)
            if strand(kind, lp, rr, K["sides"] or thin_sides(rr0), 0.1, rng.uniform(0, 2)):
                offshoots(lp, rr, int(rng.integers(0, 2)), int(rng.integers(0, 2)))
        return True

    # clump sites: spread over the open ceiling, apart from each other
    kinds = ["crack"] * 4 + ["spot"] * 4 + ["runner"] * 2
    kinds = [kinds[i] for i in rng.permutation(len(kinds))]
    sites = []
    tries = 0
    while len(sites) < len(kinds) and tries < 2000:
        tries += 1
        x, y = rng.uniform(lo_x, hi_x), rng.uniform(lo_y, hi_y)
        if not in_plan((x, y, 0.0), 0.22) or any(math.hypot(x - q[0], y - q[1]) < 0.80 for q in sites):
            continue
        sites.append((x, y))
    if len(sites) < len(kinds):
        raise RuntimeError("roots: only %d of %d clump sites fit" % (len(sites), len(kinds)))
    for (x, y), kind in zip(sites, kinds):
        if kind == "crack":
            crack(x, y)
        elif kind == "spot":
            spot(x, y)
        elif not runner(x, y):
            log("WARN roots: runner at %.2f %.2f left the root area; a tuft grows there instead" % (x, y))
            spot(x, y)
    # single hair and fine roots hanging free between the clumps
    singles = 0
    tries = 0
    while singles < 8 and tries < 2000:
        tries += 1
        x, y = rng.uniform(lo_x, hi_x), rng.uniform(lo_y, hi_y)
        if not in_plan((x, y, 0.0), 0.10) or any(math.hypot(x - q[0], y - q[1]) < 0.30 for q in sites):
            continue
        drop_root("hair" if rng.random() < 0.65 else "fine", x, y, outward(0.0, 0.0, rng.uniform(0.1, 0.5)))
        singles += 1

    me = m.to_mesh("room_a_roots", weld=False)
    log("room_a_roots: strands %s, tris per kind %s" % (stats, tris_by))
    if len(me.polygons) > ROOTS_TRI_LIMIT:
        raise RuntimeError("room_a_roots: %d tris over the limit %d" % (len(me.polygons), ROOTS_TRI_LIMIT))
    ob = bpy.data.objects.new("room_a_roots", me)
    ob.data.materials.append(mat)
    # measured limits: plan box, the corner, and each vertex's height over the floor right under it
    co = np.zeros(len(me.vertices) * 3, np.float32)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3).astype(np.float64)
    clear = np.array([p[2] - ray_z(p[0], p[1], False) for p in co])
    wall_gap = float(np.min(np.minimum(np.minimum(co[:, 0], ROOM_W - co[:, 0]), np.minimum(co[:, 1], ROOM_D - co[:, 1]))))
    in_nw = int(((co[:, 0] <= nw[1]) & (co[:, 1] >= nw[2])).sum())
    if clear.min() < ROOTS_HEAD_CLEAR or wall_gap < ROOTS_WALL_CLEAR or in_nw:
        raise RuntimeError("room_a_roots: limits broken (floor clearance %.3f, wall gap %.3f, %d verts in the NW corner)"
                           % (clear.min(), wall_gap, in_nw))
    d_top = np.array([s_["d_top"] for s_ in strands if s_["kind"] in ("main", "runner", "fine", "hair")])
    build_room_roots.info = dict(
        strands=stats, tris_per_kind=tris_by, sites=[dict(kind=k_, x=float(p_[0]), y=float(p_[1])) for p_, k_ in zip(sites, kinds)],
        tris=len(me.polygons), floor_top=floor_top, z_low_limit=z_low,
        lowest_z=float(co[:, 2].min()), min_floor_clearance=float(clear.min()), min_wall_gap=wall_gap, nw_verts=in_nw,
        top_diameter_mm=dict(p10=float(np.percentile(d_top, 10) * 1000), median=float(np.median(d_top) * 1000),
                             p90=float(np.percentile(d_top, 90) * 1000), max=float(d_top.max() * 1000)),
        longest_drop=float(max(s_["drop"] for s_ in strands)))
    log("room_a_roots: %s" % json.dumps(build_room_roots.info))
    return ob


def build_marker(mat):
    mb = MeshBuilder()
    h = 0.005
    c = (ROOM_W, ROOM_D, ROOM_H)
    v = [(c[0] + sx * h, c[1] + sy * h, c[2] + sz * h) for sx in (-1, 1) for sy in (-1, 1) for sz in (-1, 1)]
    mb.verts = v
    mb.uvs = [(0, 0)] * 8
    quads = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    for a, b, c_, d in quads:
        mb.tri(a, b, c_)
        mb.tri(a, c_, d)
    me = mesh_from_builder("room_a_marker_ne", mb)
    ob = bpy.data.objects.new("room_a_marker_ne", me)
    ob.data.materials.append(mat)
    return ob


# ----------------------------------------------------------------------------------------------
# materials
# ----------------------------------------------------------------------------------------------
def make_material(name, albedo_path, normal_path, smoothness, cutout=None):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Roughness"].default_value = 1.0 - smoothness
    bsdf.inputs["Metallic"].default_value = 0.0
    alb = nt.nodes.new("ShaderNodeTexImage")
    alb.image = bpy.data.images.load(albedo_path)
    alb.image.colorspace_settings.name = "sRGB"
    nrm_img = nt.nodes.new("ShaderNodeTexImage")
    nrm_img.image = bpy.data.images.load(normal_path)
    nrm_img.image.colorspace_settings.name = "Non-Color"
    nmap = nt.nodes.new("ShaderNodeNormalMap")
    nmap.space = "TANGENT"
    nmap.uv_map = "UVMap"
    nmap.inputs["Strength"].default_value = 1.0
    nt.links.new(alb.outputs["Color"], bsdf.inputs["Base Color"])
    if cutout is not None:
        alb.image.alpha_mode = "STRAIGHT"
        gt = nt.nodes.new("ShaderNodeMath")
        gt.operation = "GREATER_THAN"
        gt.inputs[1].default_value = cutout
        nt.links.new(alb.outputs["Alpha"], gt.inputs[0])
        nt.links.new(gt.outputs["Value"], bsdf.inputs["Alpha"])
    nt.links.new(nrm_img.outputs["Color"], nmap.inputs["Color"])
    nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    return mat


# ----------------------------------------------------------------------------------------------
# main
# ----------------------------------------------------------------------------------------------
def main():
    os.makedirs(ART_DIR, exist_ok=True)
    os.makedirs(UNITY_DIR, exist_ok=True)
    os.makedirs(os.path.join(ART_DIR, "renders"), exist_ok=True)
    t_start = time.time()
    log("Blender %s" % bpy.app.version_string)

    paths = {}
    for mat_name, fn in (("cellar_earth", earth_tile), ("cellar_floor", floor_tile)):
        albedo, normal = fn(TEXTURE_SEEDS[mat_name])
        pa = os.path.join(UNITY_DIR, "%s_albedo.png" % mat_name)
        pn = os.path.join(UNITY_DIR, "%s_normal.png" % mat_name)
        write_png(pa, albedo)
        write_png(pn, normal)
        paths[mat_name] = (pa, pn)
        log("%s: albedo mean %.1f min %d max %d" % (mat_name, albedo.mean(), albedo.min(), albedo.max()))
    t_albedo, t_normal, tally_strokes = tally_tex(TALLY_SEED)
    pa = os.path.join(UNITY_DIR, "cellar_tally_albedo.png")
    pn = os.path.join(UNITY_DIR, "cellar_tally_normal.png")
    write_png(pa, t_albedo)
    write_png(pn, t_normal)
    paths["cellar_tally"] = (pa, pn)

    import cellar_props as props
    props.init(sys.modules[__name__])
    prop_tex = {"cellar_timber": props.timber_tile(), "cellar_rust": props.rust_tile(), "cellar_rubber": props.rubber_tile(),
                "cellar_bulb": props.bulb_tile(), "cellar_root": props.root_tile()}
    conc_a, conc_n, conc_stats = props.concrete_tile()
    prop_tex["cellar_concrete_dirty"] = (conc_a, conc_n)
    log("cellar_concrete_dirty: %s" % conc_stats)
    for mat_name, (albedo, normal) in prop_tex.items():
        pa = os.path.join(UNITY_DIR, "%s_albedo.png" % mat_name)
        pn = os.path.join(UNITY_DIR, "%s_normal.png" % mat_name)
        write_png(pa, albedo)
        write_png(pn, normal)
        paths[mat_name] = (pa, pn)
        log("%s: %dx%d albedo mean %.1f" % (mat_name, albedo.shape[1], albedo.shape[0], albedo.mean()))

    materials_json = {
        "cellar_earth": {"smoothness": 0.12, "metallic": 0.0, "emission": [0, 0, 0]},
        "cellar_floor": {"smoothness": 0.07, "metallic": 0.0, "emission": [0, 0, 0]},
        "cellar_tally": {"smoothness": 0.08, "metallic": 0.0, "emission": [0, 0, 0], "cutout": 0.5},
        "cellar_timber": {"smoothness": 0.1, "metallic": 0.0, "emission": [0, 0, 0]},
        "cellar_rust": {"smoothness": 0.25, "metallic": 0.35, "emission": [0, 0, 0]},
        "cellar_rubber": {"smoothness": 0.3, "metallic": 0.0, "emission": [0, 0, 0]},
        "cellar_bulb": {"smoothness": 0.85, "metallic": 0.0, "emission": [0, 0, 0]},
        "cellar_concrete_dirty": {"smoothness": 0.1, "metallic": 0.0, "emission": [0, 0, 0]},
        "cellar_root": {"smoothness": 0.15, "metallic": 0.0, "emission": [0, 0, 0]},
    }
    with open(os.path.join(ART_DIR, "materials.json"), "w") as f:
        json.dump(materials_json, f, indent=2)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1.0
    coll = bpy.data.collections.new(GROUP)
    scene.collection.children.link(coll)
    mats = {
        "wall": make_material("cellar_earth", *paths["cellar_earth"], materials_json["cellar_earth"]["smoothness"]),
        "floor": make_material("cellar_floor", *paths["cellar_floor"], materials_json["cellar_floor"]["smoothness"]),
    }
    stats = {}
    for name, p in PANELS.items():
        t0 = time.time()
        ob, info = build_panel(name, p, mats[p["kind"]])
        coll.objects.link(ob)
        stats[name] = info
        log("%s built %.1fs" % (name, time.time() - t0))
    bpy.context.view_layer.update()
    # ---- room_a shell: pick the grid spacing that fits the triangle budget
    s = 0.075
    while True:
        xs_, ys_, zs_ = room_axes(s)
        nx_, ny_, nz_ = len(xs_) - 1, len(ys_) - 1, len(zs_) - 1
        est = 2 * (2 * nx_ * nz_ + 2 * ny_ * nz_ + 2 * nx_ * ny_)
        hole_x = sum(1 for a, b in zip(xs_[:-1], xs_[1:]) if a >= ARCH["x0"] - 1e-6 and b <= ARCH["x1"] + 1e-6)
        hole_z = sum(1 for a, b in zip(zs_[:-1], zs_[1:]) if b <= ARCH["zmax"] + 1e-6)
        if est - 2 * hole_x * hole_z <= ROOM_TRI_LIMIT - 200:
            break
        s += 0.0005
    room_me = None
    while True:
        room_me = build_room(mats["wall"], s)
        if len(room_me.polygons) <= ROOM_TRI_LIMIT:
            break
        bpy.data.meshes.remove(room_me)
        s += 0.001
    room_me.materials.append(mats["wall"])
    room_me.materials.append(mats["floor"])
    room_ob = bpy.data.objects.new("room_a", room_me)
    coll.objects.link(room_ob)
    bpy.context.view_layer.update()
    log("room_a spacing %.4f tris %d" % (s, len(room_me.polygons)))
    root_mat = make_material("cellar_root", *paths["cellar_root"], materials_json["cellar_root"]["smoothness"])
    roots_ob = build_room_roots(room_ob, root_mat, np.random.default_rng(ROOM_SEED + 7))
    coll.objects.link(roots_ob)
    coll.objects.link(build_marker(mats["wall"]))
    tally_mat = make_material("cellar_tally", *paths["cellar_tally"], materials_json["cellar_tally"]["smoothness"],
                              cutout=materials_json["cellar_tally"]["cutout"])
    tally_ob = build_tally(room_ob, tally_mat, origin_y=3.6)
    coll.objects.link(tally_ob)
    stats["wall_tally"] = dict(strokes=tally_strokes, rect=TALLY_RECT, offset=TALLY_OFFSET)

    # ---- props: arch frame, wall lamp, bulb, cable, and the concrete material that has no mesh
    pm = {name: make_material(name, *paths[name], materials_json[name]["smoothness"]) for name in prop_tex if name != "cellar_root"}
    pm["cellar_rust"].node_tree.nodes["Principled BSDF"].inputs["Metallic"].default_value = materials_json["cellar_rust"]["metallic"]
    pm["cellar_concrete_dirty"].use_fake_user = True
    from mathutils import Vector
    from mathutils.bvhtree import BVHTree
    room_bvh = BVHTree.FromObject(room_ob, bpy.context.evaluated_depsgraph_get())

    def room_surface(x, z):
        """Arch-frame y of room_a's south wall at arch-frame (x, z); None where the ray passes through the hole."""
        hit = room_bvh.ray_cast(Vector((x + props.ROOM_DX, 0.9, z)), Vector((0.0, -1.0, 0.0)), 1.0)
        return None if hit[0] is None else hit[0].y + props.ROOM_DY

    arch_me, arch_info = props.build_arch_frame(room_surface)
    arch_me.materials.append(mats["wall"])
    arch_me.materials.append(pm["cellar_timber"])
    arch_me.materials.append(mats["floor"])
    arch_ob = bpy.data.objects.new("arch_frame", arch_me)
    log("arch_frame: %s" % json.dumps(arch_info))
    corner_me, corner_info = props.build_cellar_corner()
    corner_me.materials.append(mats["wall"])
    coll.objects.link(bpy.data.objects.new("cellar_corner", corner_me))
    stats["cellar_corner"] = corner_info
    log("cellar_corner: %s" % json.dumps(corner_info))
    lamp_me = props.build_wall_lamp()
    lamp_me.materials.append(pm["cellar_rust"])
    bulb_me = props.build_bulb()
    bulb_me.materials.append(pm["cellar_bulb"])
    for ob in (arch_ob, bpy.data.objects.new("wall_lamp", lamp_me), bpy.data.objects.new("wall_lamp_bulb", bulb_me)):
        coll.objects.link(ob)
    stats["arch_frame"] = arch_info
    bpy.context.view_layer.update()

    blend_path = os.path.join(ART_DIR, "cellar.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend_path, relative_remap=True)
    for im in bpy.data.images:
        try:
            im.filepath = bpy.path.relpath(im.filepath_from_user(), start=ART_DIR)
        except ValueError:
            log("WARN: cannot make %s relative" % im.name)
    bpy.ops.wm.save_as_mainfile(filepath=blend_path, relative_remap=False)

    # ---- FBX
    for ob in bpy.data.objects:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = bpy.data.objects["wall_b"]
    fbx_path = os.path.join(UNITY_DIR, "%s.fbx" % GROUP)
    bpy.ops.export_scene.fbx(
        filepath=fbx_path, use_selection=True, global_scale=1.0, apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y", bake_space_transform=True,
        object_types={"MESH"}, use_mesh_modifiers=True, mesh_smooth_type="FACE", use_tspace=False,
        use_custom_props=False, bake_anim=False, path_mode="AUTO", embed_textures=False)
    log("fbx written %s" % fbx_path)

    # ---- report
    report = {}
    for name, p in PANELS.items():
        ob = bpy.data.objects[name]
        me = ob.data
        co = np.zeros(len(me.vertices) * 3, np.float32)
        me.vertices.foreach_get("co", co)
        co = co.reshape(-1, 3)
        W, H = p["W"], p["H"]
        on_border = (co[:, 0] <= 0) | (co[:, 0] >= W) | (co[:, 2] <= 0) | (co[:, 2] >= H)
        near_border = (co[:, 0] < 1e-6) | (co[:, 0] > W - 1e-6) | (co[:, 2] < 1e-6) | (co[:, 2] > H - 1e-6)
        eps_ok = bool(np.all(co[near_border, 1] == 0.0))
        lim = WALL_MAX_RELIEF if p["kind"] == "wall" else FLOOR_MAX_RELIEF
        me.calc_loop_triangles()
        nrm = np.zeros(len(me.polygons) * 3, np.float32)
        me.polygons.foreach_get("normal", nrm)
        back_facing = int((nrm.reshape(-1, 3)[:, 1] > 0.0).sum())
        report[name] = dict(
            faces_facing_away=back_facing,
            tris=len(me.polygons), verts=len(me.vertices),
            minY=float(co[:, 1].min()), maxY=float(co[:, 1].max()),
            x_range=[float(co[:, 0].min()), float(co[:, 0].max())], z_range=[float(co[:, 2].min()), float(co[:, 2].max())],
            border_verts=int(on_border.sum()), border_all_Y0=eps_ok,
            within_relief=bool(co[:, 1].min() >= -lim and co[:, 1].max() <= 0.0),
            max_allowed=lim, seed=p["seed"], material=ob.data.materials[0].name,
            origin=list(ob.location), grid=stats[name])
        log("%s tris=%d Y[%.4f, %.4f] border_ok=%s away_faces=%d" % (
            name, report[name]["tris"], report[name]["minY"], report[name]["maxY"], eps_ok, back_facing))
    for nm in ("room_a", "room_a_roots", "room_a_marker_ne", "wall_tally", "arch_frame", "cellar_corner", "wall_lamp",
               "wall_lamp_bulb"):
        me = bpy.data.objects[nm].data
        co = np.zeros(len(me.vertices) * 3, np.float32)
        me.vertices.foreach_get("co", co)
        co = co.reshape(-1, 3)
        entry = dict(tris=len(me.polygons), verts=len(me.vertices), bbox_min=co.min(0).tolist(), bbox_max=co.max(0).tolist(),
                     origin=list(bpy.data.objects[nm].location), material=[m_.name for m_ in me.materials])
        if nm == "room_a":
            insets = dict(west=float(co[:, 0].min()), east=float((ROOM_W - co[:, 0]).min()), south=float(co[:, 1].min()),
                          north=float((ROOM_D - co[:, 1]).min()), floor=float(co[:, 2].min()),
                          ceiling=float((ROOM_H - co[:, 2]).min()))
            entry["min_inset_per_face"] = insets
            entry["ceiling_z_range"] = [float(co[:, 2].max()), float(co[:, 2][co[:, 2] > 2.0].min())]
        if nm == "wall_tally":
            entry["strokes"] = tally_strokes
        if nm == "room_a_roots":
            entry["layout"] = build_room_roots.info
        if nm in ("arch_frame", "cellar_corner"):
            entry["grid"] = stats[nm]
        report[nm] = entry
        log("%s tris=%d %s" % (nm, entry["tris"], entry.get("min_inset_per_face", "")))
    with open(os.path.join(ART_DIR, "build_report.json"), "w") as f:
        json.dump(report, f, indent=2)
    log("total %.1fs" % (time.time() - t_start))


if __name__ == "__main__":
    main()
