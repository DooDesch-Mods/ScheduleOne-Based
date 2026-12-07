"""Procedural (numpy) painting of every corner texture. All textures are written as PNG by corner_lib;
Blender shader nodes are never involved. Row 0 of an array is the TOP of the image (v = 1)."""
import math
import numpy as np
from corner_lib import (noise, fbm, uvgrid, smoothstep, col, mix, blur, normal_from_height, reg_tex, rerank, log)

TOPW = 0.49  # mattress canvas: top surface occupies u in [0, TOPW]


# ------------------------------------------------------------------ mattress
def _gauss(X, Y, cx, cy, sx, sy):
    return np.exp(-(((X - cx) / sx) ** 2 + ((Y - cy) / sy) ** 2))


def body_imprint(X, Y):
    """0..1 depth of the side-lying body imprint in mattress plan coords (metres), head toward +Y."""
    s = (0.55 * _gauss(X, Y, -0.02, 0.70, 0.10, 0.11)      # head
         + 1.0 * _gauss(X, Y, 0.0, 0.30, 0.15, 0.27)       # shoulders and chest
         + 1.0 * _gauss(X, Y, 0.02, -0.14, 0.17, 0.16)     # hips
         + 0.75 * _gauss(X, Y, 0.16, -0.30, 0.10, 0.18)    # thighs pulled up
         + 0.5 * _gauss(X, Y, 0.08, -0.58, 0.08, 0.17)     # shins
         + 0.4 * _gauss(X, Y, -0.13, 0.40, 0.06, 0.15))    # arm
    return np.clip(s, 0, 1)


TEAR = (0.29, -0.74)  # tear / spring corner in plan coords


def diamond(X, Y, px=0.15, py=0.185):
    """Diamond-quilting lattice in plan metres: distance to the nearest tuft and distance to the nearest stitch
    line (in lattice units, 0 on a line). Shared by the mattress geometry and its texture."""
    X = np.asarray(X, np.float64)
    Y = np.asarray(Y, np.float64)
    u1 = X / px + Y / py
    u2 = X / px - Y / py
    a, b = np.round(u1), np.round(u2)
    cx = 0.5 * px * (a + b)
    cy = 0.5 * py * (a - b)
    dist = np.hypot(X - cx, Y - cy)
    seam = np.minimum(np.abs(u1 - a), np.abs(u2 - b))
    return dist, seam


def tex_mattress():
    n = 1024
    U, V = uvgrid(n)
    X = U / TOPW * 0.9 - 0.45
    Y = V * 1.85 - 0.925
    inside = (U < TOPW).astype(np.float32)
    Sm = U * n / 555.0
    Vm = V * n / 555.0
    # woven ticking: 2 cm stripes, faded blue-grey and off-white, plus a fine thread weave
    p = (Sm / 0.04) % 1.0
    stripe = smoothstep(0.47, 0.53, p) * (1 - smoothstep(0.97, 1.0, p))
    cream, blue = col(206, 200, 178), col(92, 110, 124)
    base = mix(cream, blue, stripe)
    thread = 0.5 + 0.5 * np.sin(2 * math.pi * Sm / 0.0105) * np.sin(2 * math.pi * Vm / 0.0105)
    base = base * (0.86 + 0.18 * thread[..., None])
    base = base * (0.9 + 0.2 * noise(n, 0.8, 0.8, 3)[..., None])
    # age: yellow-brown film and dirt, kept light enough that the stripes stay readable
    age = fbm(n, 90, 4, 11)
    dirt = fbm(n, 45, 5, 12)
    base = base * (0.62 + 0.38 * dirt)[..., None]
    base = mix(base, col(120, 98, 62), 0.32 * smoothstep(0.25, 0.9, fbm(n, 120, 3, 13)))
    # diamond quilting: stitched seams and tuft buttons on the top surface
    dist, seam = diamond(X, Y)
    stitch = (((Y * 40) % 1.0) < 0.6).astype(np.float32)
    seam_m = (1 - smoothstep(0.0, 0.035, seam)) * inside * (0.5 + 0.5 * stitch)
    base = mix(base, col(52, 42, 30), seam_m * 0.55)
    button = (1 - smoothstep(0.007, 0.011, dist)) * inside
    dimple = np.exp(-(dist / 0.05) ** 2) * inside
    base = mix(base, col(40, 30, 22), button * 0.9)
    base = base * (1 - 0.28 * dimple[..., None])
    # sweat-brown body print
    imp = body_imprint(X, Y) * inside
    stain = smoothstep(0.08, 0.7, imp)
    base = mix(base, col(70, 48, 26), stain * 0.9)
    base = base * (1 - 0.3 * smoothstep(0.4, 1.0, imp)[..., None])
    # water rings
    dn = (fbm(n, 40, 3, 21) - 0.5) * 0.06
    rings = np.zeros((n, n), np.float32)
    for (cx, cy, r, w) in [(-0.17, 0.52, 0.14, 0.007), (0.22, 0.12, 0.20, 0.008), (-0.2, -0.52, 0.11, 0.006),
                           (0.0, 0.0, 0.31, 0.009)]:
        d = np.sqrt((X - cx) ** 2 + (Y - cy) ** 2) + dn
        rings = np.maximum(rings, np.exp(-((d - r) / w) ** 2))
    base = mix(base, col(74, 48, 22), np.clip(rings * inside, 0, 1) * 0.5)
    # black mould creeping in from the edges: dark core, fuzzy olive fringe
    border = np.clip(np.minimum.reduce([X + 0.45, 0.45 - X, Y + 0.925, 0.925 - Y]) / 0.22, 0, 1)
    weight = np.where(inside > 0, 0.40 + 0.20 * imp + 1.05 * (1 - border) ** 1.4, 0.95)
    mf = fbm(n, 50, 5, 31) * weight
    fuzz = noise(n, 1.2, 1.2, 32)
    fr = smoothstep(0.46, 0.62, mf)
    core = smoothstep(0.62, 0.78, mf + 0.06 * (fuzz - 0.5))
    base = mix(base, col(66, 70, 46), fr * 0.7)
    base = mix(base, col(12, 16, 11), core * 0.97)
    spk = (fuzz > 0.93).astype(np.float32) * (fr > 0.15)
    base = mix(base, col(18, 22, 14), spk * 0.8)
    # side bands: same ticking; wet toward the bottom, piping seams near the top and bottom rim
    loc = ((U - 0.5) % 0.1) / 0.1
    side = ((U >= 0.5) & (U < 0.8)).astype(np.float32)
    wet = (1 - loc) ** 2 * side
    base = base * (1 - 0.4 * wet[..., None])
    for lv in (0.80, 0.07):
        pipe = np.exp(-((loc - lv) / 0.018) ** 2) * side
        base = mix(base, col(48, 40, 30), pipe * 0.8)
    # top piping seam around the rim
    bd = np.minimum.reduce([X + 0.45, 0.45 - X, Y + 0.925, 0.925 - Y])
    base = mix(base, col(48, 40, 30), np.exp(-((bd - 0.045) / 0.007) ** 2) * inside * 0.7)
    bot = (U >= 0.8).astype(np.float32)
    base = mix(base, col(60, 52, 38) * (0.7 + 0.5 * age[..., None]), bot)
    # torn corner (about 17 cm): yellow foam, dark cavity, frayed edge, rust halo
    tx, ty = TEAR
    tn = fbm(n, 12, 3, 61)
    td = np.sqrt(((X - tx) / 0.14) ** 2 + ((Y - ty) / 0.10) ** 2) + (tn - 0.5) * 0.7
    cav = (1 - smoothstep(0.58, 0.66, td)) * inside
    halo = (1 - smoothstep(0.9, 1.6, td)) * inside
    base = mix(base, col(120, 66, 30), halo * 0.55 * fbm(n, 20, 3, 62))
    fray = (1 - smoothstep(0.58, 0.9, td)) * smoothstep(0.58, 0.66, td) * inside
    base = mix(base, col(222, 210, 170), fray * 0.8)
    foam = mix(col(150, 118, 50), col(222, 190, 100), fbm(n, 5, 4, 64))
    pits = smoothstep(0.55, 0.7, noise(n, 3, 3, 65))
    foam = mix(foam, col(70, 48, 22), pits * 0.7)
    # irregular rust and grime stains around the tear and one on the far end: lobed blots with a darker tide edge,
    # broken up by noise so none forms a line or a loop
    blot = np.zeros((n, n), np.float32)
    bn = fbm(n, 18, 4, 66)
    for (bx, by, rx, ry, k) in [(0.20, -0.66, 0.11, 0.08, 1.0), (0.31, -0.55, 0.06, 0.05, 0.8), (0.12, -0.80, 0.07, 0.05, 0.7),
                                (-0.24, 0.78, 0.09, 0.07, 0.6)]:
        bd = np.sqrt(((X - bx) / rx) ** 2 + ((Y - by) / ry) ** 2) + (bn - 0.5) * 1.1
        blot = np.maximum(blot, k * (1 - smoothstep(0.55, 1.0, bd)))
    blot = blot * inside * (1 - cav)
    tide = np.clip(blot * (1 - blot) * 4.0, 0, 1) * smoothstep(0.05, 0.3, blot)
    base = mix(base, col(98, 56, 26) * (0.8 + 0.4 * bn[..., None]), blot * 0.55)
    base = mix(base, col(58, 36, 18), tide * 0.45)
    base = mix(base, foam, cav)
    base = mix(base, col(30, 22, 14), cav * smoothstep(0.35, 0.0, td) * 0.6)
    # height: weave, stripes, stitches, tuft dimples, mould fuzz, tear
    h = 0.6 * thread + 0.2 * noise(n, 1.0, 1.0, 71)
    h += 0.12 * stripe
    h -= 0.7 * seam_m + 1.0 * dimple * 0.5 + 0.6 * button
    h += 0.5 * core * 0.5 * (0.6 + 0.4 * fuzz) + 0.3 * fr * 0.3
    h -= 0.7 * cav
    h += 0.5 * fray
    reg_tex("corner_mattress", base * 0.9, normal_from_height(h, 5.0), smoothness=0.1)


# ------------------------------------------------------------------ bucket (cylindrical UV)
def tex_bucket():
    n = 512
    U, V = uvgrid(n)
    base = mix(col(206, 198, 168), col(184, 172, 140), noise(n, 40, 40, 1))
    # old paint drips running down from the rim (high v)
    dr = noise(n, 2.0, 38.0, 2)
    drip = smoothstep(0.62, 0.86, dr) * smoothstep(0.1, 0.95, V)
    base = mix(base, col(112, 74, 36), drip * 0.85)
    base = mix(base, col(70, 44, 22), smoothstep(0.82, 0.97, dr) * drip * 0.6)
    # rust brown water staining and grime toward the bottom
    g = fbm(n, 36, 5, 3)
    base = mix(base, col(140, 98, 54), smoothstep(0.4, 0.85, g) * 0.6)
    base = mix(base, col(58, 44, 30), (1 - smoothstep(0.0, 0.22, V)) * (0.5 + 0.5 * g))
    # dried paint splashes
    sp = smoothstep(0.88, 0.91, noise(n, 5, 5, 4))
    base = mix(base, col(96, 104, 80), sp * 0.4)
    base = mix(base, col(36, 30, 22), smoothstep(0.93, 0.96, noise(n, 2, 2, 5)) * 0.7)
    h = 0.4 * noise(n, 1.2, 1.2, 6) + 0.6 * drip + 0.3 * g
    reg_tex("corner_bucket", base, normal_from_height(h, 3.0), smoothness=0.25)


def tex_sludge():
    n = 512
    f = fbm(n, 30, 5, 7)
    base = mix(col(52, 46, 24), col(104, 98, 56), smoothstep(0.35, 0.9, f))
    base = mix(base, col(22, 20, 12), smoothstep(0.7, 0.9, fbm(n, 12, 3, 8)) * 0.8)
    bub = smoothstep(0.93, 0.97, noise(n, 2.5, 2.5, 9))
    base = mix(base, col(150, 142, 96), bub * 0.7)
    film = smoothstep(0.55, 0.62, fbm(n, 60, 3, 10))
    base = mix(base, col(98, 110, 80), film * 0.4)
    reg_tex("corner_sludge", base, normal_from_height(fbm(n, 14, 4, 12) + bub * 0.5, 4.0), smoothness=0.9)


# ------------------------------------------------------------------ wood (shelf)
def tex_wood():
    n = 1024
    U, V = uvgrid(n)
    plank = np.floor(V * 5).astype(int)
    lv = (V * 5) % 1.0
    tint = np.array([0.0, 0.5, -0.3, 0.3, -0.1], np.float32)[plank % 5]
    long = noise(n, 260, 1.6, 21)
    mid = noise(n, 90, 3.0, 22)
    grain = np.sin((V * 5 * 26 + (long - 0.5) * 9 + (mid - 0.5) * 4) * 2 * math.pi) * 0.5 + 0.5
    light, dark = col(176, 142, 100), col(104, 78, 52)
    base = mix(dark, light, 0.45 * grain + 0.35 * mid + 0.2 * tint + 0.1)
    # water tide lines and stains
    low = fbm(n, 150, 3, 23)
    tide = np.exp(-((np.abs(((low * 6) % 1.0) - 0.5) - 0.0) / 0.06) ** 2)
    wetz = smoothstep(0.55, 0.8, fbm(n, 110, 4, 24))
    base = mix(base, col(66, 48, 30), wetz * 0.7)
    base = mix(base, col(206, 178, 130), tide * 0.12 * wetz)
    # grey-green mould specks
    mo = smoothstep(0.78, 0.9, fbm(n, 25, 5, 25))
    base = mix(base, col(56, 62, 44), mo * 0.4)
    # seams between planks and splits
    seam = (np.minimum(lv, 1 - lv) < 0.006).astype(np.float32)
    base = mix(base, col(28, 20, 14), seam * 0.9)
    sp = (noise(n, 150, 0.8, 26) > 0.975).astype(np.float32)
    base = mix(base, col(40, 28, 18), sp * 0.8)
    # nail marks with rust streaks
    rng = np.random.default_rng(5)
    h = grain * 0.4 + mid * 0.3 + long * 0.3
    for _ in range(24):
        cx, cy = rng.random(), rng.random()
        d2 = ((U - cx) ** 2 + (V - cy) ** 2) / 0.006 ** 2
        base = mix(base, col(48, 40, 36), np.exp(-d2) * 0.9)
        streak = np.exp(-((U - cx) / 0.004) ** 2) * ((V < cy) & (V > cy - 0.09)) * np.exp(-(cy - V) / 0.05)
        base = mix(base, col(120, 60, 28), streak.astype(np.float32) * 0.6)
        h -= np.exp(-d2)
    h -= seam * 0.8
    reg_tex("corner_wood", base, normal_from_height(h, 4.0), smoothness=0.12)


# ------------------------------------------------------------------ glass jar (cylindrical UV, front at u=0.25)
def tex_glass():
    n = 512
    U, V = uvgrid(n)
    base = mix(col(86, 112, 100), col(128, 150, 128), noise(n, 50, 50, 31))
    # murky sediment toward the bottom
    sed = smoothstep(0.55, 0.0, V)
    base = mix(base, col(58, 60, 36), sed * (0.5 + 0.4 * fbm(n, 20, 3, 32)))
    # fake highlights: two long soft window reflections
    for cx, w, a in [(0.17, 0.018, 0.85), (0.34, 0.008, 0.55), (0.77, 0.02, 0.5)]:
        hl = np.exp(-((U - cx) / w) ** 2) * smoothstep(0.08, 0.2, V) * (1 - smoothstep(0.82, 0.92, V))
        base = mix(base, col(214, 232, 222), hl * a)
    g = fbm(n, 35, 5, 33)
    base = mix(base, col(112, 92, 52), smoothstep(0.5, 0.9, g) * 0.6)
    base = mix(base, col(40, 36, 26), smoothstep(0.88, 0.97, noise(n, 1.8, 1.8, 34)) * 0.7)
    # finger smears
    sm = noise(n, 5, 25, 35)
    base = mix(base, col(160, 168, 140), smoothstep(0.7, 0.85, sm) * 0.35)
    reg_tex("corner_glass", base, normal_from_height(fbm(n, 6, 3, 36), 1.2), smoothness=0.88)


def tex_rust():
    n = 512
    f = fbm(n, 24, 6, 41)
    base = mix(col(98, 48, 22), col(186, 104, 48), smoothstep(0.25, 0.85, f))
    base = mix(base, col(40, 24, 16), smoothstep(0.72, 0.9, fbm(n, 8, 4, 42)) * 0.85)
    base = mix(base, col(214, 150, 84), smoothstep(0.86, 0.95, noise(n, 3, 3, 43)) * 0.6)
    h = fbm(n, 5, 5, 44) + 0.6 * noise(n, 1, 1, 45)
    reg_tex("corner_rust", base, normal_from_height(h, 5.0), smoothness=0.2, metallic=0.3)


# ------------------------------------------------------------------ jar labels atlas
GLYPHS = {
    "0": [[(0.3, 1), (0.1, 0.85), (0.0, 0.5), (0.1, 0.15), (0.3, 0), (0.5, 0.15), (0.6, 0.5), (0.5, 0.85), (0.32, 1.0)]],
    "1": [[(0.08, 0.78), (0.3, 1.0), (0.3, 0.0)]],
    "2": [[(0.05, 0.8), (0.2, 0.98), (0.45, 0.95), (0.55, 0.75), (0.4, 0.5), (0.05, 0.02), (0.6, 0.02)]],
    "3": [[(0.05, 0.9), (0.3, 1.0), (0.55, 0.85), (0.45, 0.58), (0.25, 0.52), (0.5, 0.45), (0.6, 0.25), (0.45, 0.05),
           (0.2, 0.0), (0.0, 0.1)]],
    "4": [[(0.5, 1.0), (0.0, 0.3), (0.6, 0.3)], [(0.45, 0.55), (0.45, 0.0)]],
    "5": [[(0.55, 1.0), (0.1, 1.0), (0.05, 0.55), (0.35, 0.62), (0.55, 0.45), (0.5, 0.12), (0.3, 0.0), (0.0, 0.1)]],
    "6": [[(0.5, 0.95), (0.2, 0.8), (0.05, 0.4), (0.1, 0.1), (0.3, 0.0), (0.55, 0.15), (0.5, 0.45), (0.25, 0.5),
           (0.08, 0.35)]],
    "7": [[(0.0, 1.0), (0.6, 1.0), (0.25, 0.0)]],
    "8": [[(0.3, 0.5), (0.08, 0.75), (0.2, 0.98), (0.4, 0.98), (0.5, 0.75), (0.3, 0.5), (0.05, 0.25), (0.15, 0.02),
           (0.4, 0.02), (0.55, 0.25), (0.3, 0.5)]],
    "9": [[(0.5, 0.6), (0.3, 0.5), (0.08, 0.65), (0.15, 0.95), (0.4, 1.0), (0.55, 0.8), (0.5, 0.5), (0.4, 0.15),
           (0.1, 0.0)]],
}


def _chaikin(pts, it=2):
    for _ in range(it):
        out = [pts[0]]
        for a, b in zip(pts[:-1], pts[1:]):
            out.append((0.75 * a[0] + 0.25 * b[0], 0.75 * a[1] + 0.25 * b[1]))
            out.append((0.25 * a[0] + 0.75 * b[0], 0.25 * a[1] + 0.75 * b[1]))
        out.append(pts[-1])
        pts = out
    return pts


def _stroke(canvas, pts, width):
    """Rasterise a polyline into canvas (max of soft-edged distance coverage)."""
    H, W = canvas.shape
    for (x0, y0), (x1, y1) in zip(pts[:-1], pts[1:]):
        xa, xb = int(max(min(x0, x1) - width - 2, 0)), int(min(max(x0, x1) + width + 3, W))
        ya, yb = int(max(min(y0, y1) - width - 2, 0)), int(min(max(y0, y1) + width + 3, H))
        if xb <= xa or yb <= ya:
            continue
        X, Y = np.meshgrid(np.arange(xa, xb) + 0.5, np.arange(ya, yb) + 0.5)
        dx, dy = x1 - x0, y1 - y0
        L2 = dx * dx + dy * dy + 1e-9
        t = np.clip(((X - x0) * dx + (Y - y0) * dy) / L2, 0, 1)
        d = np.sqrt((X - (x0 + t * dx)) ** 2 + (Y - (y0 + t * dy)) ** 2)
        cov = 1 - smoothstep(width - 0.7, width + 0.7, d)
        canvas[ya:yb, xa:xb] = np.maximum(canvas[ya:yb, xa:xb], cov)


def _label(i, year, Wv=307, Hv=205):
    rng = np.random.default_rng(1000 + i)
    age = 1.0 - i / 29.0
    Y, X = np.mgrid[0:Hv, 0:Wv].astype(np.float32)
    seed = 100 + i
    fib = noise(Wv, 40, 0.7, seed)[:Hv, :Wv]
    mot = noise(Wv, 25, 25, seed + 1)[:Hv, :Wv]
    tape = mix(col(232, 212, 150), col(196, 160, 92), np.clip(0.35 + 0.5 * age + 0.4 * (mot - 0.5), 0, 1))
    tape = tape * (0.92 + 0.16 * fib[..., None])
    # darker borders and crinkles
    edge = np.minimum.reduce([X, Wv - X, Y, Hv - Y])
    tape = tape * (1 - 0.3 * (1 - smoothstep(0, 16, edge))[..., None])
    crease = np.exp(-((Y - (Hv * (0.3 + 0.4 * rng.random())) - 0.05 * (X - Wv / 2)) / 1.5) ** 2) * 0.18
    tape = tape * (1 - crease[..., None]) + crease[..., None] * 0.15
    ink = np.zeros((Hv, Wv), np.float32)
    gh = 66 * (0.92 + 0.16 * rng.random())
    adv = 0.62 * gh + 0.26 * gh
    x0 = Wv / 2 - (3 * adv + 0.6 * gh) / 2 + rng.normal(0, 4)
    y_base = Hv * 0.40 + gh / 2 + rng.normal(0, 3)
    rot = rng.normal(0, 0.05)
    for k, ch in enumerate(year):
        sc = gh * (0.92 + 0.16 * rng.random())
        ox = x0 + k * adv
        oy = y_base + rng.normal(0, 3.5) + (k - 1.5) * math.sin(rot) * adv
        for stroke in GLYPHS[ch]:
            pts = [(px + rng.normal(0, 0.025), py + rng.normal(0, 0.03)) for px, py in stroke]
            pts = _chaikin(pts, 2)
            pp = [(ox + px * sc, oy - py * sc) for px, py in pts]
            _stroke(ink, pp, 1.9)
    # second line of unreadable scribble
    sx = Wv * (0.2 + 0.1 * rng.random())
    sy = Hv * 0.80
    cur = sx
    for _ in range(rng.integers(3, 6)):
        ln = rng.uniform(18, 46)
        pts = []
        for t in np.linspace(0, 1, 10):
            pts.append((cur + t * ln, sy + math.sin(t * rng.uniform(6, 14)) * rng.uniform(2, 5) + rng.normal(0, 0.7)))
        _stroke(ink, pts, 1.5)
        cur += ln + rng.uniform(8, 14)
        if cur > Wv * 0.82:
            break
    # ballpoint density and smudging on some labels
    ink = ink * (0.78 + 0.22 * noise(Wv, 2, 2, seed + 5)[:Hv, :Wv])
    if i % 4 == 2:
        k = 22
        sm = np.zeros_like(ink)
        for s in range(k):
            sm += np.roll(ink, s - k // 2, 1)
        ink = np.maximum(ink * 0.45, sm / k * 1.4)
        thumb = np.exp(-(((X - rng.uniform(80, 230)) / 38) ** 2 + ((Y - rng.uniform(60, 140)) / 26) ** 2))
        tape = tape * (1 - 0.35 * thumb[..., None]) + col(110, 80, 40) * 0.35 * thumb[..., None]
    if i % 7 == 3:
        ink = ink * 0.6
    img = mix(tape, col(34, 40, 96), np.clip(ink, 0, 1) * 0.95)
    return img


def tex_labels():
    n = 1024
    atlas = np.zeros((n, n, 3), np.float32) + col(150, 120, 70)
    for i in range(30):
        r, c = divmod(i, 6)
        img = _label(i, str(1995 + i))
        x0, x1 = round(c * n / 6), round((c + 1) * n / 6)
        y0, y1 = round(r * n / 5), round((r + 1) * n / 5)
        w, h = x1 - x0, y1 - y0
        # area-average horizontally (virtual 1.5:1 label squeezed into the portrait cell), linear vertically
        Wv, Hv = img.shape[1], img.shape[0]
        xs = np.linspace(0, Wv, w + 1)
        cols = np.stack([img[:, int(xs[k]):max(int(xs[k + 1]), int(xs[k]) + 1)].mean(1) for k in range(w)], 1)
        ys = (np.arange(h) + 0.5) / h * Hv - 0.5
        y_lo = np.clip(np.floor(ys).astype(int), 0, Hv - 1)
        y_hi = np.clip(y_lo + 1, 0, Hv - 1)
        fr = (ys - np.floor(ys))[:, None, None]
        atlas[y0:y1, x0:x1] = cols[y_lo] * (1 - fr) + cols[y_hi] * fr
    h = noise(n, 0.8, 0.8, 99) * 0.3
    reg_tex("corner_jar_labels", atlas, None, smoothness=0.1,
            atlas={"cols": 6, "rows": 5, "first": 1995}, texture="jar_labels.png")


# ------------------------------------------------------------------ teeth, bone
def tex_tooth():
    n = 512
    U, V = uvgrid(n)
    rootf = 0.58
    crown = smoothstep(rootf - 0.02, rootf + 0.02, V)
    base = mix(col(196, 160, 104), col(226, 206, 146), crown)
    base = mix(base, col(160, 120, 70), fbm(n, 40, 4, 51) * 0.5)
    gum = np.exp(-((V - rootf) / 0.03) ** 2)
    base = mix(base, col(120, 82, 46), gum * 0.6)
    # decay: dark brown pits in the crown
    dec = np.zeros((n, n), np.float32)
    for cx, cy, r in [(0.15, 0.85, 0.07), (0.55, 0.92, 0.09), (0.82, 0.72, 0.05), (0.35, 0.68, 0.045)]:
        d = np.sqrt(((U - cx) / 1.0) ** 2 + ((V - cy) / 1.4) ** 2) + (fbm(n, 6, 3, 52) - 0.5) * 0.05
        dec = np.maximum(dec, 1 - smoothstep(r * 0.6, r, d))
    base = mix(base, col(82, 50, 22), dec * 0.9)
    base = mix(base, col(30, 20, 12), smoothstep(0.7, 1.0, dec) * 0.8)
    base = mix(base, col(130, 96, 50), smoothstep(0.6, 0.9, fbm(n, 30, 4, 53)) * 0.35)
    reg_tex("corner_tooth", base, normal_from_height(fbm(n, 5, 3, 54) + dec * -0.6, 2.0), smoothness=0.4)


def tex_bone():
    n = 512
    f = fbm(n, 30, 5, 61)
    base = mix(col(226, 216, 186), col(160, 140, 104), smoothstep(0.35, 0.95, f))
    base = mix(base, col(92, 76, 54), smoothstep(0.78, 0.95, fbm(n, 10, 4, 62)) * 0.8)
    base = mix(base, col(250, 244, 226), smoothstep(0.8, 0.95, noise(n, 3, 3, 63)) * 0.4)
    reg_tex("corner_bone", base, normal_from_height(fbm(n, 5, 4, 64), 2.0), smoothness=0.3)


def tex_hide():
    """Dried rat skin: leathery grey-brown with matted fur tufts and dark torn creases (u across the flank, v along it)."""
    n = 512
    leather = fbm(n, 18, 5, 71)
    base = mix(col(92, 70, 52), col(138, 112, 86), smoothstep(0.25, 0.9, leather))
    fur_mask = smoothstep(0.45, 0.7, fbm(n, 40, 4, 72))
    strands = noise(n, 0.8, 9.0, 73)                       # long thin streaks: the fur lies along the body
    fur = mix(col(70, 64, 58), col(150, 140, 126), smoothstep(0.3, 0.9, strands))
    base = mix(base, fur, fur_mask * 0.85)
    crease = smoothstep(0.80, 0.95, fbm(n, 6, 3, 74))
    base = mix(base, col(36, 26, 20), crease * 0.8)
    height = 0.5 * leather + 0.8 * fur_mask * strands - 0.9 * crease
    reg_tex("corner_hide", base, normal_from_height(height, 3.0), smoothness=0.15)


# ------------------------------------------------------------------ polaroid, screen
def tex_polaroid():
    n = 512
    U, V = uvgrid(n)
    base = mix(col(248, 245, 236), col(222, 212, 186), fbm(n, 60, 4, 71))
    fox = smoothstep(0.8, 0.88, fbm(n, 6, 3, 72))
    base = mix(base, col(196, 160, 110), fox * 0.3)
    edge = np.minimum.reduce([U, 1 - U, V, 1 - V])
    base = mix(base, col(170, 150, 110), (1 - smoothstep(0, 0.03, edge)) * 0.3)
    base = mix(base, col(90, 76, 52), np.exp(-((V - 0.08) / 0.02) ** 2) * 0.12)
    cr = np.exp(-((V - 0.5 - 0.25 * (U - 0.5)) / 0.006) ** 2) * 0.35
    base = base * (1 - cr[..., None] * 0.6)
    reg_tex("corner_polaroid", base, normal_from_height(fbm(n, 3, 3, 73) * 0.6 + cr * -1.0, 1.0), smoothness=0.35)


def tex_photo():
    n = 512
    reg_tex("corner_photo", np.ones((n, n, 3), np.float32), None, smoothness=0.4)


def tex_screen():
    n = 512
    U, V = uvgrid(n)
    base = mix(col(30, 38, 34), col(52, 60, 54), fbm(n, 60, 3, 81))
    d = np.sqrt((U - 0.5) ** 2 + (V - 0.5) ** 2)
    base = base * (1 - 0.4 * smoothstep(0.35, 0.7, d)[..., None])
    base = mix(base, col(120, 124, 110), smoothstep(0.85, 0.95, noise(n, 4, 22, 82)) * 0.1)
    reg_tex("corner_screen", base, None, smoothness=0.9)


# ------------------------------------------------------------------ TV plastic / dark parts
def _crack(canvas, x, y, ang, length, rng, width=1.4):
    pts = [(x, y)]
    for _ in range(int(length / 5)):
        ang += rng.normal(0, 0.35)
        x, y = x + math.cos(ang) * 5, y + math.sin(ang) * 5
        pts.append((x, y))
    _stroke(canvas, pts, width)


def tex_tv_plastic():
    n = 1024
    U, V = uvgrid(n)
    f = fbm(n, 70, 5, 91)
    base = mix(col(206, 198, 172), col(150, 141, 118), smoothstep(0.2, 0.95, f))
    base = base * (0.94 + 0.12 * noise(n, 0.8, 0.8, 92)[..., None])
    # nicotine stains and grime
    nic = smoothstep(0.55, 0.85, fbm(n, 120, 4, 93))
    base = mix(base, col(160, 134, 84), nic * 0.3)
    gr = smoothstep(0.6, 0.9, fbm(n, 30, 5, 94))
    base = mix(base, col(66, 54, 38), gr * 0.5)
    # dust and grease streaks
    # painted controls on the front tile (u,v ~ metres since 1 m = 1024 px): tick marks around knobs and dial
    ink = np.zeros((n, n), np.float32)
    for (cx, cz, r, cnt) in [(0.435, 0.285, 0.034, 9), (0.435, 0.205, 0.034, 9), (0.435, 0.105, 0.058, 12)]:
        for k in range(cnt):
            a = math.radians(-135 + 270 * k / (cnt - 1))
            x0, y0 = cx + math.cos(a + math.pi / 2) * r, cz + math.sin(a + math.pi / 2) * r
            x1, y1 = cx + math.cos(a + math.pi / 2) * (r + 0.009), cz + math.sin(a + math.pi / 2) * (r + 0.009)
            _stroke(ink, [(x0 * n, (1 - y0) * n), (x1 * n, (1 - y1) * n)], 1.6)
    base = mix(base, col(64, 52, 40), ink * 0.9)
    # cracks around the chipped top-left front corner (front tile and top tile)
    rng = np.random.default_rng(7)
    cr = np.zeros((n, n), np.float32)
    for k in range(5):
        _crack(cr, 22 + rng.uniform(-8, 8), (1 - 0.43) * n + rng.uniform(-8, 8), math.radians(-60 - 25 * k + rng.uniform(-10, 10)),
               rng.uniform(60, 120), rng)
    for k in range(3):
        _crack(cr, 0.505 * n + rng.uniform(0, 14), (1 - 0.53) * n + rng.uniform(0, 10),
               math.radians(rng.uniform(-110, -20)), rng.uniform(40, 90), rng)
    base = mix(base, col(44, 32, 22), cr * 0.95)
    base = mix(base, col(236, 226, 190), blur(cr, 3.0) * 1.2 * (1 - cr))
    h = 0.4 * noise(n, 0.9, 0.9, 96) + 0.2 * f - 1.2 * cr - 0.6 * ink
    reg_tex("corner_tv_plastic", base, normal_from_height(h, 3.0), smoothness=0.3)


def tex_tv_dark():
    n = 512
    f = fbm(n, 30, 5, 101)
    base = mix(col(60, 52, 44), col(110, 98, 80), smoothstep(0.3, 0.95, f))
    base = mix(base, col(150, 136, 110), smoothstep(0.85, 0.95, noise(n, 1.5, 1.5, 102)) * 0.6)
    base = base * (0.92 + 0.16 * noise(n, 0.8, 0.8, 103)[..., None])
    reg_tex("corner_tv_dark", base, normal_from_height(fbm(n, 4, 3, 104), 2.0), smoothness=0.25)


# ------------------------------------------------------------------ steel, foil, fly
def tex_steel():
    n = 512
    U, V = uvgrid(n)
    br = noise(n, 0.7, 90, 111)
    base = mix(col(150, 152, 154), col(214, 216, 218), br)
    sc = (noise(n, 0.6, 40, 112) > 0.96).astype(np.float32)
    base = mix(base, col(70, 72, 74), sc * 0.5)
    t = smoothstep(0.55, 0.85, fbm(n, 40, 4, 113))
    base = mix(base, col(112, 92, 66), t * 0.6)
    base = mix(base, col(60, 54, 44), smoothstep(0.82, 0.95, fbm(n, 12, 4, 114)) * 0.8)
    reg_tex("corner_steel", base, normal_from_height(br * 0.3 + sc * -0.5, 1.5), smoothness=0.7, metallic=0.9)


def tex_steel_burnt():
    n = 512
    f = fbm(n, 20, 5, 121)
    base = mix(col(30, 24, 20), col(96, 78, 62), smoothstep(0.35, 0.95, f))
    base = mix(base, col(160, 112, 52), smoothstep(0.85, 0.96, fbm(n, 8, 4, 122)) * 0.7)
    base = mix(base, col(70, 86, 110), smoothstep(0.9, 0.97, fbm(n, 14, 3, 123)) * 0.5)
    sp = noise(n, 1.2, 1.2, 124) > 0.95
    base = mix(base, col(200, 190, 180), sp.astype(np.float32) * 0.4)
    reg_tex("corner_steel_burnt", base, normal_from_height(fbm(n, 6, 4, 125), 2.5), smoothness=0.35, metallic=0.5)


FOIL_N = 512
HOLE_UV = (0.60, 0.52)


def foil_height(n=FOIL_N):
    a = fbm(n, 18, 3, 131)
    b = fbm(n, 6, 4, 132)
    return rerank(1 - np.abs(2 * a - 1)) * 0.6 + rerank(1 - np.abs(2 * b - 1)) * 0.4


def tex_foil():
    n = FOIL_N
    U, V = uvgrid(n)
    H = foil_height(n)
    base = mix(col(150, 154, 158), col(228, 230, 232), H)
    base = base * (0.9 + 0.2 * noise(n, 0.8, 0.8, 133)[..., None])
    hx, hy = HOLE_UV
    d = np.sqrt(((U - hx) * 1.4) ** 2 + (V - hy) ** 2)
    streak = smoothstep(0.55, 0.85, noise(n, 3, 40, 134)) * np.exp(-(np.abs(U - hx) / 0.16))
    burn = np.exp(-d / 0.09) * (0.5 + 0.5 * fbm(n, 10, 4, 135))
    brown = np.clip(burn * 1.3 + streak * 0.7 * smoothstep(0.7, 0.0, np.abs(V - hy)), 0, 1)
    base = mix(base, col(150, 96, 48), np.clip(brown * 1.0, 0, 1) * 0.8)
    base = mix(base, col(38, 26, 20), np.clip(burn * 1.5 - 0.35, 0, 1) * 0.95)
    base = mix(base, col(52, 38, 28), streak * 0.5 * (V > 0.2) * np.exp(-(np.abs(V - 0.45) / 0.2)))
    base = mix(base, col(90, 74, 60), smoothstep(0.85, 0.95, fbm(n, 15, 4, 136)) * 0.4)
    reg_tex("corner_foil", base, normal_from_height(H + 0.15 * noise(n, 0.8, 0.8, 137), 6.0), smoothness=0.6, metallic=0.9)


def tex_fly():
    n = 512
    U, V = uvgrid(n)
    left = mix(col(46, 44, 46), col(90, 86, 80), noise(n, 5, 5, 141))
    # bristles/gloss band and red-brown eyes at the head end (v high) of the body half
    left = mix(left, col(30, 28, 30), smoothstep(0.55, 0.0, np.abs(U - 0.25) * 4) * 0.2)
    eyes = (V > 0.7) & (V < 0.82) & (np.abs(U - 0.25) < 0.2) & (np.abs(U - 0.25) > 0.04)
    left = mix(left, col(150, 54, 40), eyes.astype(np.float32) * 0.85)
    ru, rv = (U - 0.5) * 2, V
    wing = mix(col(196, 200, 204), col(150, 154, 160), noise(n, 30, 30, 142))
    veins = np.maximum(np.exp(-((ru - 0.3) / 0.03) ** 2), np.exp(-((rv - 0.5 - 0.2 * (ru - 0.5)) / 0.03) ** 2))
    veins = np.maximum(veins, np.exp(-((ru - 0.7 + 0.3 * rv) / 0.03) ** 2))
    wing = mix(wing, col(60, 58, 56), veins * 0.7)
    base = np.where((U < 0.5)[..., None], left, wing)
    reg_tex("corner_fly", base, None, smoothness=0.5)


def build_all_textures():
    for f in (tex_mattress, tex_bucket, tex_sludge, tex_wood, tex_glass, tex_rust, tex_labels, tex_tooth, tex_bone, tex_hide,
              tex_polaroid, tex_photo, tex_screen, tex_tv_plastic, tex_tv_dark, tex_steel, tex_steel_burnt, tex_foil,
              tex_fly):
        log("paint", f.__name__)
        f()
