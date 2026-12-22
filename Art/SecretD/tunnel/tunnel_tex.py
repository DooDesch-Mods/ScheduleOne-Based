"""Procedural textures for the tunnel group (numpy, baked to PNG; nothing depends on Blender nodes at runtime).

Exported (Unity folder): tunnel_brick (1024, albedo + normal, one unique map over the 2.4 x 2.4 m brick panel square),
tunnel_metal, tunnel_cable (256, albedo + normal), tunnel_bulb (256, albedo).
Placeholders for the proof renders only (Art folder, not exported): tunnel_earth, tunnel_floor (1024 per 1.5 m),
tunnel_timber (512 per 1 m). The game swaps these three for the cellar's own earth, floor and timber.
"""
import math

import numpy as np

import tunnel_common as tc
from tunnel_common import smooth, pnoise, blur, stamp, to_normal


def u8(a):
    return (np.clip(a, 0, 1) * 255.0 + 0.5).astype(np.uint8)


def loose_brick_tex(seed=1994):
    """The map of the single bricks: burnt clay with grog, burn pits and fire flashes, worn arrises, and the mortar that
    stayed on the beds and heads."""
    rng = np.random.default_rng(seed)
    N, S = tc.LOOSE_TEX, tc.LOOSE_TEX_SIZE
    px = S / N
    c = (np.arange(N) + 0.5) * px
    U = c[None, :] * np.ones((N, 1))
    V = (S - c)[:, None] * np.ones((1, N))     # image row 0 is the top
    n_fine = pnoise((N, N), rng, 2, 7, 1.0)
    n_mid = pnoise((N, N), rng, 8, 46, 1.3)
    n_low = pnoise((N, N), rng, 60, 420, 1.6)
    grog = pnoise((N, N), rng, 3, 9, 0.6)
    drag = pnoise((N, N), rng, 3, 60, 1.2, (1.0, 6.0))
    lime = pnoise((N, N), rng, 14, 120, 1.5)
    palette = np.array([[134, 62, 42], [150, 77, 51], [112, 50, 35], [160, 93, 64], [98, 45, 33], [140, 68, 48]], np.float32) / 255.0
    alb = np.ones((N, N, 3), np.float32) * palette[0] * 0.8
    Hm = np.zeros((N, N), np.float32)
    grow = tc.LOOSE_PAD                        # paint past the area so that mips do not bleed
    for variant in range(tc.LOOSE_COLS * tc.LOOSE_ROWS):
        base = palette[variant % len(palette)]
        for area, (u0, v0, w, h) in tc.loose_areas(variant).items():
            m = (U > u0 - grow) & (U < u0 + w + grow) & (V > v0 - grow) & (V < v0 + h + grow)
            de = np.minimum(np.minimum(U - u0, u0 + w - U), np.minimum(V - v0, v0 + h - V))
            if area == "broken":
                # raw clay from the inside: lighter, coarser, full of grog
                col = base * 1.16 * (1.0 + 0.13 * n_mid + 0.12 * n_fine)[..., None]
                hh = 0.0011 * n_mid + 0.0005 * n_fine
                bits = smooth(0.9, 1.5, grog)
                col = col * (1 - bits)[..., None] + np.array([0.66, 0.50, 0.38]) * bits[..., None]
            else:
                fire = smooth(0.2, 1.7, n_low)
                col = base * (1.0 + 0.09 * n_fine + 0.10 * n_mid + 0.10 * drag)[..., None]
                col = col * (1.0 - 0.42 * fire)[..., None]
                bits = smooth(1.35, 1.9, grog)
                col = col * (1 - 0.7 * bits)[..., None] + 0.7 * np.array([0.60, 0.42, 0.31]) * bits[..., None]
                pits = smooth(1.3, 2.0, -grog)
                col = col * (1.0 - 0.62 * pits)[..., None]
                wear = smooth(0.006, 0.0, de + 0.0012 * n_mid)
                col = col * (1.0 + 0.20 * wear)[..., None]
                left = {"bed": 0.45, "header": 0.8, "stretcher": 1.45}[area]
                rim = 0.55 * smooth(0.010, 0.0, de) if area == "stretcher" else 0.0
                stuck = smooth(left, left + 0.45, lime + rim + 0.10 * n_mid)
                mortar = np.array([0.50, 0.44, 0.36]) * (0.86 + 0.12 * n_mid + 0.10 * n_fine)[..., None]
                col = col * (1 - 0.92 * stuck)[..., None] + mortar * 0.92 * stuck[..., None]
                hh = 0.00025 * n_mid + 0.00022 * n_fine + 0.0002 * drag - 0.0011 * pits + stuck * (0.0014 + 0.0004 * n_mid + 0.0004 * n_fine)
            alb[m] = col[m]
            Hm[m] = hh[m]
    return u8(alb), to_normal(blur(Hm, 0.7), px, 1.0)


def brick_tex(seed=5150, N=1024):
    rng = np.random.default_rng(seed)
    S = tc.BRICK_TEX_SIZE
    px = S / N
    c = (np.arange(N) + 0.5) * px
    Y = tc.BRICK_TEX_Y0 + c[None, :] * np.ones((N, 1))
    Z = tc.BRICK_TEX_Z0 + (S - c)[:, None] * np.ones((1, N))     # image row 0 is the top (high Z)
    k = np.floor((Z - tc.BRICK_TEX_Z0) / tc.PITCH_H).astype(int)
    off = (k % 2) * tc.PITCH_L * 0.5
    i = np.floor((Y - tc.BRICK_TEX_Y0 - off) / tc.PITCH_L).astype(int)
    ly = (Y - tc.BRICK_TEX_Y0 - off) - i * tc.PITCH_L
    lz = (Z - tc.BRICK_TEX_Z0) - k * tc.PITCH_H
    hj = tc.JOINT * 0.5
    de = np.minimum(np.minimum(ly - hj, tc.PITCH_L - hj - ly), np.minimum(lz - hj, tc.PITCH_H - hj - lz))
    # per-brick values from a hash of (course, index)
    hsh = ((k * 73856093) ^ (i * 19349663)) & 0xFFFFFF
    r1 = (hsh % 1000) / 1000.0
    r2 = ((hsh // 1000) % 1000) / 1000.0
    r3 = ((hsh // 7) % 997) / 997.0
    palette = np.array([[122, 56, 38], [138, 70, 47], [104, 47, 33], [150, 86, 60], [86, 40, 30], [128, 62, 44]],
                       np.float32) / 255.0
    pi = np.minimum((r1 * len(palette)).astype(int), len(palette) - 1)
    base = palette[pi] * (0.86 + 0.24 * r2)[..., None]
    n_fine = pnoise((N, N), rng, 2, 12, 1.0)
    n_mid = pnoise((N, N), rng, 10, 60, 1.3)
    n_low = pnoise((N, N), rng, 120, 900, 1.6)
    brick = base * (1.0 + 0.07 * n_fine + 0.06 * n_mid)[..., None]
    # burnt ends and darker edges, chipped corners
    edge = smooth(0.0, 0.010, de)
    brick = brick * (0.80 + 0.20 * edge)[..., None]
    brick = brick * (1.0 - 0.15 * (r3 > 0.85) * smooth(0.04, 0.0, np.minimum(ly, tc.PITCH_L - ly)))[..., None]
    mortar = np.array([150, 140, 124], np.float32) / 255.0 * (0.85 + 0.10 * n_mid + 0.05 * n_fine)[..., None]
    is_brick = smooth(-0.0008, 0.0008, de)
    alb = mortar * (1 - is_brick)[..., None] + brick * is_brick[..., None]
    # soot: stains that thicken toward the top, a few streaks running down
    zrel = (Z - tc.Z_E) / 2.3
    soot = np.clip(0.30 + 0.25 * n_low + 0.35 * smooth(0.3, 1.0, zrel) + 0.15 * n_mid, 0, 1)
    streaks = np.zeros((N, N), np.float32)
    for _ in range(26):
        y0 = rng.uniform(0, S)
        wdt = rng.uniform(0.01, 0.04)
        top = rng.uniform(0.6, 1.0)
        length = rng.uniform(0.3, 1.2)
        col = np.exp(-(((Y - tc.BRICK_TEX_Y0 - y0) / wdt) ** 2))
        streaks += col * smooth(top - length, top - 0.1 * length, zrel) * smooth(top + 0.02, top - 0.05, zrel) * rng.uniform(0.3, 0.7)
    soot = np.clip(soot * 0.55 + streaks, 0, 1)
    alb = alb * (1.0 - 0.45 * soot)[..., None]
    # damp at the foot: darker, a little green-grey, salt bloom along the tide line
    tide = 0.48 + 0.06 * pnoise((N, N), rng, 60, 400, 1.5)
    dz = Z - tc.Z_E
    damp = smooth(tide + 0.05, tide - 0.12, dz)
    alb = alb * (1.0 - 0.38 * damp)[..., None]
    alb = alb + damp[..., None] * np.array([-0.01, 0.012, 0.0], np.float32)
    bloom = np.exp(-(((dz - tide) / 0.035) ** 2)) * np.clip(pnoise((N, N), rng, 3, 20, 1.0) * 0.5 + 0.2, 0, 1)
    alb = alb + 0.22 * bloom[..., None] * np.array([0.9, 0.9, 0.85], np.float32)
    # height: brick faces up, rounded arrises, mortar recessed and grainy, pits in the brick
    Hm = np.where(de > 0, 0.004 * smooth(0.0, 0.007, de), -0.003 + 0.0006 * n_fine)
    pits = np.clip(pnoise((N, N), rng, 2, 6, 1.0) - 1.6, 0, None) * 0.0015
    Hm = Hm + (0.0005 * n_mid - pits) * (de > 0)
    Hm = blur(Hm.astype(np.float32), 0.8)
    return u8(alb), to_normal(Hm, px, 1.0)


def metal_tex(seed=616, N=256):
    rng = np.random.default_rng(seed)
    n1 = pnoise((N, N), rng, 4, 80, 1.3)
    alb = np.ones((N, N, 3), np.float32) * np.array([0.66, 0.66, 0.64], np.float32)
    alb = alb * (1.0 + 0.06 * n1)[..., None]
    H = np.zeros((N, N), np.float32)
    yy, xx = np.mgrid[0:N, 0:N].astype(np.float32)
    for _ in range(140):
        th = rng.uniform(-0.4, 0.4) if rng.random() < 0.7 else rng.uniform(0, math.pi)
        x0, y0 = rng.uniform(0, N), rng.uniform(0, N)
        d = np.abs(-(xx - x0) * math.sin(th) + (yy - y0) * math.cos(th))
        along = np.abs((xx - x0) * math.cos(th) + (yy - y0) * math.sin(th))
        m = np.exp(-(d / 0.7) ** 2) * (along < rng.uniform(10, 60))
        H -= 0.00004 * m
        alb += 0.05 * m[..., None]
    grime = np.clip(pnoise((N, N), rng, 20, 200, 1.5) * 0.5 - 0.1, 0, 1)
    alb = alb * (1.0 - 0.45 * grime)[..., None] + grime[..., None] * np.array([0.03, 0.02, 0.01], np.float32)
    return u8(alb), to_normal(blur(H, 0.6), 0.0004, 1.0)


def cable_tex(seed=717, N=256):
    rng = np.random.default_rng(seed)
    n1 = pnoise((N, N), rng, 3, 40, 1.2)
    dust = np.clip(pnoise((N, N), rng, 20, 160, 1.5) * 0.5, 0, 1)
    alb = np.ones((N, N, 3), np.float32) * np.array([0.12, 0.115, 0.11], np.float32)
    alb = alb * (1.0 + 0.10 * n1)[..., None] + dust[..., None] * np.array([0.10, 0.08, 0.06], np.float32)
    H = 0.00005 * n1
    return u8(alb), to_normal(H.astype(np.float32), 0.0002, 1.0)


def bulb_tex(N=256):
    v = np.linspace(0, 1, N)[:, None] * np.ones((1, N))
    alb = np.stack([np.full_like(v, 1.0), 0.90 - 0.05 * v, 0.72 - 0.08 * v], -1)
    return u8(alb)


def earth_placeholder(seed=424243, N=1024, tile=1.5):
    rng = np.random.default_rng(seed)
    res = tile / N
    base = pnoise((N, N), rng, 4, 400, 1.5)
    H = (0.004 * base).astype(np.float32)
    L = H.copy()
    A = np.zeros((N, N), np.float32)
    for _ in range(900):
        a = rng.uniform(0.045, 0.075) / res
        stamp(H, A, L, rng.uniform(0, N), rng.uniform(0, N), a, a * rng.uniform(0.55, 0.75), rng.uniform(-0.6, 0.6),
              rng.uniform(-0.3, 0.3), 0.010 * rng.uniform(0.6, 1.2), 0.004, rng.uniform(-0.6, 0.6))
    H = blur(H, 1.2)
    tone = 1.0 + 0.10 * pnoise((N, N), rng, 30, 500, 1.5) + 0.06 * pnoise((N, N), rng, 2, 12, 1.0) + 0.05 * A
    shade = 1.0 + 25.0 * (H - H.mean())
    alb = np.array([0.46, 0.35, 0.25], np.float32)[None, None, :] * (tone * shade)[..., None]
    stones = np.clip(pnoise((N, N), rng, 3, 10, 1.0) - 2.2, 0, 1)
    alb = alb + stones[..., None] * np.array([0.2, 0.2, 0.2], np.float32)
    return u8(alb), to_normal(H, res, 1.0)


def floor_placeholder(seed=171718, N=1024, tile=1.5):
    rng = np.random.default_rng(seed)
    res = tile / N
    H = (0.002 * pnoise((N, N), rng, 6, 300, 1.4)).astype(np.float32)
    L = H.copy()
    for _ in range(300):
        a = rng.uniform(0.04, 0.09) / res
        stamp(H, None, L, rng.uniform(0, N), rng.uniform(0, N), a, a * rng.uniform(0.5, 0.8), rng.uniform(0, 6.28),
              rng.uniform(-0.3, 0.3), 0.003, 0.0015, 0.0)
    H = blur(H, 1.0)
    tone = 1.0 + 0.08 * pnoise((N, N), rng, 40, 600, 1.5) + 0.05 * pnoise((N, N), rng, 2, 10, 1.0)
    alb = np.array([0.38, 0.29, 0.21], np.float32)[None, None, :] * tone[..., None]
    pebbles = np.clip(pnoise((N, N), rng, 3, 8, 1.0) - 2.0, 0, 1)
    alb = alb * (1 - 0.3 * pebbles)[..., None] + pebbles[..., None] * np.array([0.25, 0.24, 0.22], np.float32)
    return u8(alb), to_normal(H, res, 1.0)


def timber_placeholder(seed=8080, N=512):
    rng = np.random.default_rng(seed)
    grain = pnoise((N, N), rng, 2, 120, 1.2, aniso=(0.08, 1.0))
    knots = np.clip(pnoise((N, N), rng, 15, 60, 1.0) - 2.0, 0, 1)
    tone = 1.0 + 0.12 * grain - 0.35 * knots + 0.06 * pnoise((N, N), rng, 30, 300, 1.4)
    alb = np.array([0.47, 0.35, 0.24], np.float32)[None, None, :] * tone[..., None]
    alb = alb * 0.8 + 0.2 * alb.mean(-1, keepdims=True)    # weathered toward grey
    H = (0.0008 * grain - 0.002 * knots).astype(np.float32)
    return u8(alb), to_normal(H, 1.0 / N, 1.0)
