# Paints the textures of the rent mouth straight from its shape: every texel knows its point on the surface, so pores,
# cracks and veins keep their real size and the normal maps match the mesh. Usage: python mouth_tex.py <out folder> [size]
import os
import struct
import sys
import zlib

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import mouth_shape as M
from mouth_shape import TAU, bump, fbm, noise, ridged, smooth

OUT = sys.argv[1]
SIZE = int(sys.argv[2]) if len(sys.argv) > 2 else 2048


def save(name, rgb):
    """rgb: (rows from the bottom, columns, 3) in 0..1 sRGB."""
    a = (np.clip(rgb[::-1], 0, 1) * 255 + .5).astype(np.uint8)
    h, w, _ = a.shape
    raw = np.concatenate([np.zeros((h, 1), np.uint8), a.reshape(h, w * 3)], 1).tobytes()

    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xffffffff)

    with open(os.path.join(OUT, name), "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0))
                + chunk(b"IDAT", zlib.compress(raw, 6)) + chunk(b"IEND", b""))
    print("TEX", name, w, h, "mean", np.round(rgb.reshape(-1, 3).mean(0), 2))


def C(*rgb):
    return np.array(rgb, dtype=np.float64)


def mix(a, b, k):
    return a + (b - a) * k[..., None]


def normal_map(height, du, dv, strength=1.0):
    """height in metres, du and dv the texel's size in metres; rows run with v."""
    hx = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) / (2 * np.maximum(du, 1e-5))
    hy = np.gradient(height, axis=0) / np.maximum(dv, 1e-5)
    n = np.stack([-hx * strength, -hy * strength, np.ones_like(height)], -1)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    return n * .5 + .5


def surface(ring_from, ring_to, size):
    """Point, station and texel size for every texel between two rings (u = angle, v = ring)."""
    theta = (np.arange(size) + .5) / size * TAU
    ring = ring_from + (np.arange(size) + .5) / size * (ring_to - ring_from)
    s = M.station_of(ring)
    t, ss = np.meshgrid(theta, s)
    p = M.flesh_smooth(t, ss, M.REST)
    du = np.linalg.norm(np.roll(p, -1, 1) - np.roll(p, 1, 1), axis=-1) / 2
    dv = np.linalg.norm(np.gradient(p, axis=0), axis=-1)
    return t, ss, p, du, dv


def veins(p, freq, width, seed):
    """Thin branching lines: where a warped noise crosses zero."""
    warp = .35 / freq * np.stack([fbm(p, freq * .8, 3, seed=seed + 1), fbm(p, freq * .8, 3, seed=seed + 2), fbm(p, freq * .8, 2, seed=seed + 3)], -1)
    q = p + warp
    line = np.abs(noise(q[..., 0] * freq + seed, q[..., 1] * freq, q[..., 2] * freq - seed))
    return 1 - smooth(0, width, line)


# ---------------------------------------------------------------- the dry outside: rotten skin and painted lips

def skin():
    t, s, p, du, dv = surface(0, M.SPLIT_RING, SIZE)
    cx, cz = np.cos(t), np.sin(t)
    big, mid, fine = fbm(p, 4, 4, seed=1), fbm(p, 16, 4, seed=2), fbm(p, 95, 3, seed=3)
    pores = ridged(p, 170, 2, seed=4)
    grain = fbm(p, 420, 2, seed=6)
    boil, pus = M.boils(p)

    # Waxy, bloodless skin with bruises and burst vessels.
    col = mix(np.broadcast_to(C(.70, .53, .44), p.shape), C(.80, .66, .50), smooth(-.2, .5, big))
    col = mix(col, C(.62, .33, .30), smooth(.0, .6, mid) * .65)
    bruise = smooth(.10, .55, fbm(p, 6, 3, seed=11))
    col = mix(col, C(.36, .20, .30), bruise * .75)
    col = mix(col, C(.50, .47, .24), smooth(.12, .5, fbm(p, 7, 3, seed=14)) * .45)
    col = mix(col, C(.30, .27, .38), veins(p, 7, .055, 20) * .65)
    col = mix(col, C(.62, .10, .10), veins(p, 24, .07, 30) * smooth(-.1, .4, fbm(p, 5, 2, seed=31)) * .75)
    col = col * (1 - .20 * smooth(.62, .95, pores))[..., None] * (1 + .10 * fine)[..., None]
    # Torn edge at the wall: raw, black-red scabs.
    raw = 1 - smooth(.35, 1.35, s + .45 * mid + .25 * big)
    col = mix(col, C(.34, .045, .04), raw * .95)
    col = mix(col, C(.10, .025, .02), smooth(.05, .45, fbm(p, 26, 3, seed=40)) * raw)
    # Boils.
    ring = np.clip(boil / .012, 0, 1)
    col = mix(col, C(.66, .13, .11), ring * .75)
    col = mix(col, C(.88, .80, .42), pus * .95)

    # The lips: cracked flesh under cheap red lipstick that was put on by somebody in a hurry.
    crack_u = np.abs(noise(cx * 34, cz * 34, s * .55)) + .25 * np.abs(noise(cx * 80, cz * 80, s * 1.5))
    liparea = smooth(3.55, 4.05, s + .12 * mid)
    crack = (1 - smooth(0, .16, crack_u)) * liparea
    lipcol = mix(np.broadcast_to(C(.60, .24, .23), p.shape), C(.38, .10, .12), smooth(-.3, .4, mid))
    col = mix(col, lipcol, liparea)
    smear = .55 * fbm(np.stack([p[..., 0] * .35, p[..., 1], p[..., 2]], -1), 14, 3, seed=51) + .45 * noise(p[..., 0] * 3 + 5, p[..., 2] * 3, 1)
    painted = smooth(3.15, 3.95, s + 1.25 * smear + .75 * bump(p[..., 0], .30, .14) * (cz > 0))
    worn = smooth(-.20, .30, fbm(p, 30, 3, seed=55) + .25)
    painted = painted * (.55 + .45 * worn) * (1 - .85 * crack)
    lipstick = mix(np.broadcast_to(C(.47, .018, .045), p.shape), C(.25, .006, .03), smooth(-.2, .5, fine))
    col = mix(col, lipstick, painted * .93)
    col = mix(col, C(.17, .012, .012), crack * .95)
    flake = smooth(.28, .50, fbm(p, 62, 3, seed=60)) * liparea * (1 - crack)
    col = mix(col, C(.74, .50, .40), flake * .55)
    wet = smooth(5.2, 5.9, s)
    col = mix(col, C(.55, .06, .07), wet * .8)
    # Dark folds.
    fold = np.abs(noise(cx * 9, cz * 9, 4))
    col = col * (1 - .55 * bump(s, 3.0, .9) * (1 - smooth(0, .26, fold)))[..., None]
    col = col * (1 - .35 * bump(s, 3.35, .5))[..., None]

    h = .0022 * mid + .0011 * fine - .0007 * smooth(.6, .95, pores) + .00022 * grain
    h = h + .0030 * veins(p, 7, .11, 20) * (1 - liparea) + .0035 * raw * fbm(p, 26, 3, seed=40)
    h = h - .0050 * crack + .0016 * flake + .0009 * painted + .0012 * pus
    save("mouth_skin_albedo.png", col)
    save("mouth_skin_normal.png", normal_map(h, du, dv, .85))


# ---------------------------------------------------------------- the wet inside: gums, palate, throat

def wet():
    t, s, p, du, dv = surface(M.SPLIT_RING, M.RING_COUNT - 1, SIZE)
    cx, cz = np.cos(t), np.sin(t)
    big, mid, fine = fbm(p, 6, 4, seed=71), fbm(p, 22, 4, seed=72), fbm(p, 110, 3, seed=73)
    col = mix(np.broadcast_to(C(.56, .10, .10), p.shape), C(.72, .24, .21), smooth(-.2, .5, big))
    col = mix(col, C(.36, .03, .06), smooth(.0, .55, mid) * .7)
    vessels = veins(p, 15, .08, 80)
    small = veins(p, 42, .10, 90)
    col = mix(col, C(.30, .03, .13), vessels * .75)
    col = mix(col, C(.80, .05, .05), small * .45)
    # The gum: inflamed, eaten back to a black line at the teeth.
    gum = bump(s, 8.8, .9)
    col = mix(col, C(.70, .20, .20), gum * .55)
    col = mix(col, C(.80, .52, .46), gum * smooth(.1, .5, fbm(p, 20, 3, seed=76)) * .5)
    line = bump(s + .22 * mid, 9.15, .28)
    col = mix(col, C(.10, .055, .03), line * .85)
    col = mix(col, C(.62, .60, .26), line * smooth(.1, .4, fbm(p, 48, 2, seed=77)) * .8)
    # White ulcers with a red rim.
    sore = fbm(p, 13, 2, seed=85)
    col = mix(col, C(.62, .04, .04), smooth(.40, .47, sore) * .8)
    col = mix(col, C(.86, .78, .58), smooth(.50, .56, sore) * .9)
    # Down the throat: darker, slimed in green and black; the ring round the eye is raw again.
    deep = smooth(10.8, 13.4, s)
    col = col * (1 - .48 * deep)[..., None]
    col = mix(col, C(.26, .27, .08), deep * smooth(.05, .5, fbm(p, 17, 3, seed=88)) * .55)
    lid = smooth(13.4, 14.2, s)
    col = mix(col, C(.66, .13, .13), lid * .8)
    col = mix(col, C(.90, .42, .36), lid * small * .5)
    h = .0026 * mid + .0008 * fine + .0022 * veins(p, 15, .15, 80) + .0008 * small
    h = h - .0022 * line - .0018 * smooth(.40, .47, sore) + .0016 * smooth(.50, .56, sore)
    save("mouth_wet_albedo.png", col)
    save("mouth_wet_normal.png", normal_map(h, du, dv, .9))


# ---------------------------------------------------------------- sixteen rotten teeth in one sheet

def teeth():
    cell = SIZE // 4
    alb, nor = np.zeros((SIZE, SIZE, 3)), np.zeros((SIZE, SIZE, 3))
    r = np.random.default_rng(3)
    for k in range(16):
        u, v = np.meshgrid((np.arange(cell) + .5) / cell, (np.arange(cell) + .5) / cell)
        c, n = np.cos(u * TAU), np.sin(u * TAU)
        o = k * 13.7
        up = np.clip((v * 1.35 - .35), 0, 1)
        q = np.stack([c + o, n, v * 5], -1)
        mid, fine = fbm(q, 1.6, 4, seed=o), fbm(q, 9, 3, seed=o)
        rot = r.uniform(.15, .95)
        col = mix(np.broadcast_to(C(.86, .77, .52), q.shape), C(.76, .60, .30), smooth(-.4, .5, mid))
        col = mix(col, C(.50, .31, .12), (1 - smooth(.05, .55 + .3 * rot, up + .18 * mid)) * (.55 + .45 * rot))
        col = mix(col, C(.22, .12, .05), (1 - smooth(-.05, .16, up + .10 * mid)) * .85)
        streak = smooth(.15, .6, noise(c * 4 + o, n * 4, v * .8)) * (1 - up * .5)
        col = mix(col, C(.40, .24, .08), streak * .55)
        hole = fbm(np.stack([c * .9 + o, n * .9, v * 2.6], -1), 1.5, 2, seed=o + 40) + .32 * rot
        cavity = smooth(.40, .50, hole)
        col = mix(col, C(.30, .17, .06), smooth(.30, .42, hole) * .8)
        col = mix(col, C(.035, .022, .015), cavity)
        crack = (1 - smooth(0, .035, np.abs(noise(c * 1.6 + o, n * 1.6, v * 1.3 + 3)))) * smooth(.15, .4, up)
        col = mix(col, C(.20, .12, .05), crack * .8)
        plaque = smooth(.05, .4, fine) * (1 - smooth(.05, .35, up))
        col = mix(col, C(.55, .56, .22), plaque * .6)
        # Blood runs down from the gum.
        col = mix(col, C(.38, .02, .02), smooth(.32, .6, noise(c * 6 + o, n * 6, v * 1.1 + 8)) * (1 - smooth(.1, .75, up)) * .75)
        col = col * (1 + .06 * fine)[..., None]
        h = .0007 * mid + .00022 * fine - .0035 * cavity - .0010 * crack + .0009 * plaque + .0004 * noise(c * 14 + o, n * 14, v)
        x, y = (k % 4) * cell, (k // 4) * cell
        alb[y:y + cell, x:x + cell] = col
        nor[y:y + cell, x:x + cell] = normal_map(h, np.full_like(h, .17 / cell), np.full_like(h, .13 / cell), .9)
    save("mouth_tooth_albedo.png", alb)
    save("mouth_tooth_normal.png", nor)


# ---------------------------------------------------------------- tongue

def tongue():
    size = SIZE // 2
    u, v = np.meshgrid((np.arange(size) + .5) / size, (np.arange(size) + .5) / size)
    c, n = np.cos(u * TAU), np.sin(u * TAU)
    p = np.stack([c * .13, n * .05, v * .75], -1)
    mid, fine = fbm(p, 16, 4, seed=5), fbm(p, 90, 3, seed=7)
    top = smooth(-.1, .5, n)
    buds = smooth(.15, .55, noise(c * 26, n * 12, v * 130))
    fissure = 1 - smooth(0, .07, np.abs(noise(c * 3.2 + .8 * mid, n, v * 9 + mid)))
    groove = bump(c, 0, .06) * top
    col = mix(np.broadcast_to(C(.66, .20, .21), p.shape), C(.50, .09, .13), smooth(-.2, .5, mid))
    fur = top * smooth(-.25, .45, fbm(p, 11, 3, seed=9) + .30 - v * .35)
    col = mix(col, C(.74, .67, .40), fur * .72)
    col = mix(col, C(.30, .25, .12), fur * smooth(.1, .5, fine) * .55)
    col = mix(col, C(.86, .36, .34), buds * top * .38)
    col = mix(col, C(.24, .02, .04), np.maximum(fissure * top, groove) * .85)
    col = mix(col, C(.22, .08, .30), veins(p, 13, .11, 44) * (1 - top) * .8)
    h = .0016 * mid + .0010 * buds * top + .0004 * fine - .0036 * fissure * top - .004 * groove + .0024 * veins(p, 13, .2, 44) * (1 - top)
    save("mouth_tongue_albedo.png", col)
    save("mouth_tongue_normal.png", normal_map(h, np.full_like(h, .42 / size), np.full_like(h, .75 / size), .9))


# ---------------------------------------------------------------- the eye in the throat; the iris looks along the sphere's pole v = 1

def eye():
    size = SIZE // 2
    u, v = np.meshgrid((np.arange(size) + .5) / size, (np.arange(size) + .5) / size)
    polar = (1 - v) * np.pi
    c, n = np.cos(u * TAU), np.sin(u * TAU)
    p = np.stack([np.sin(polar) * c, np.sin(polar) * n, np.cos(polar)], -1)
    mid = fbm(p, 3, 4, seed=3)
    col = mix(np.broadcast_to(C(.86, .80, .58), p.shape), C(.80, .62, .36), smooth(-.2, .6, mid))
    front = smooth(.35, .75, polar) * (1 - smooth(1.6, 2.4, polar))
    ves = np.maximum(veins(p, 3.4, .06, 12), veins(p, 8, .07, 17) * .8)
    col = mix(col, C(.72, .04, .04), ves * front)
    col = mix(col, C(.80, .20, .14), smooth(.7, 1.5, polar) * .55)
    iris = 1 - smooth(.50, .54, polar)
    fibre = noise(c * 11, n * 11, polar * 3) * .5 + noise(c * 26, n * 26, polar * 5) * .5
    icol = mix(np.broadcast_to(C(.86, .62, .06), p.shape), C(.45, .18, .02), smooth(-.4, .5, fibre))
    icol = mix(icol, C(.98, .86, .30), (1 - smooth(.20, .36, polar)) * .7)
    icol = mix(icol, C(.10, .04, .01), smooth(.43, .52, polar))
    col = mix(col, icol, iris)
    # A pupil torn like a goat's: a wide slit.
    px, pz = np.sin(polar) * c, np.sin(polar) * n
    slit = np.maximum(np.abs(px) / .36, np.abs(pz) / .085) + .12 * noise(c * 5, n * 5, 2)
    col = mix(col, C(.005, .004, .004), (1 - smooth(.86, 1.0, slit)) * iris)
    h = .0010 * ves * front + .0006 * fibre * iris
    save("mouth_eye_albedo.png", col)
    save("mouth_eye_normal.png", normal_map(h, np.maximum(np.sin(polar), .05) * .68 / size, np.full_like(h, .34 / size), .8))


# ---------------------------------------------------------------- veins on the wall, back of the wallpaper, bill

def small():
    size = SIZE // 4
    u, v = np.meshgrid((np.arange(size) + .5) / size, (np.arange(size) + .5) / size)
    a, b = u * TAU, v * TAU
    # A torus in noise space tiles in both directions.
    p = np.stack([np.cos(a) * (2 + np.cos(b)), np.sin(a) * (2 + np.cos(b)), np.sin(b)], -1)
    mid, fine = fbm(p, 1.6, 4, seed=2), fbm(p, 9, 3, seed=3)
    col = mix(np.broadcast_to(C(.42, .10, .12), p.shape), C(.24, .06, .15), smooth(-.3, .4, mid))
    col = mix(col, C(.62, .30, .24), smooth(.1, .5, fine) * .5)
    save("mouth_vein_albedo.png", col)
    save("mouth_vein_normal.png", normal_map(.0012 * mid + .0006 * fine, np.full_like(mid, .25 / size), np.full_like(mid, .33 / size)))

    col = mix(np.broadcast_to(C(.72, .66, .52), p.shape), C(.52, .43, .29), smooth(-.2, .5, mid))
    col = mix(col, C(.33, .22, .13), smooth(.15, .5, fbm(p, 2.6, 4, seed=8)) * .8)
    col = mix(col, C(.36, .04, .03), smooth(.30, .5, fbm(p, 2.0, 3, seed=12)) * .85)
    col = col * (1 + .12 * fine)[..., None]
    save("mouth_paper_albedo.png", col)

    x, y = np.abs(u - .5) * 2, np.abs(v - .5) * 2
    q = np.stack([u * 2, v * 4, np.zeros_like(u)], -1)
    guilloche = np.sin(u * 150 + 8 * np.sin(v * 30)) * np.sin(v * 210 + 6 * np.sin(u * 24))
    col = mix(np.broadcast_to(C(.58, .66, .46), p.shape), C(.24, .38, .22), smooth(.1, .7, guilloche) * .6)
    frame = ((x > .80) & (x < .90)) | ((y > .90) & (y < .95))
    col = mix(col, C(.13, .24, .12), frame * .85)
    face = np.sqrt((x / .55) ** 2 + (y / .30) ** 2)
    col = mix(col, C(.70, .74, .56), (face < 1) * .8)
    col = mix(col, C(.14, .22, .12), ((face > .92) & (face < 1.06)) * .9 + (face < .8) * smooth(-.1, .3, noise(u * 13, v * 22, 4)) * .8)
    col = mix(col, C(.40, .25, .10), smooth(.0, .5, fbm(q, 2, 3, seed=5)) * .6)
    col = mix(col, C(.36, .02, .02), smooth(.25, .4, fbm(q, 1.7, 3, seed=22)) * .9)
    save("mouth_bill_albedo.png", col)

    flat = np.ones((64, 64, 3))
    save("mouth_gold_albedo.png", flat * C(.95, .66, .16))
    save("mouth_drool_albedo.png", flat * C(.58, .43, .22))


os.makedirs(OUT, exist_ok=True)
for part in (skin, wet, teeth, tongue, eye, small):
    part()
