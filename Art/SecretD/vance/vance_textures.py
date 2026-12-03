"""Stage 2: bake position/normal maps by rasterising the UV layout, paint albedo + normal in numpy, write PNGs.

Run: blender.exe -b vance.blend --python vance_textures.py   (writes PNGs into the Unity group folder and
wires them into the Blender materials for the proof renders; saves vance.blend)

Everything is painted from the rest-pose 3D position of each texel (so features land where the geometry is),
and from the UV part rectangles (uv_layout.json) for which surface a texel belongs to.
"""
import sys, os, math, zlib, struct, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy
import numpy as np
from vance_common import *

LAY = json.load(open(LAYOUT_JSON))
rng = np.random.default_rng(1994)


def write_png(path, arr):
    """arr: (h, w, 3) float 0..1 in image row order bottom-first (v = 0 at the first row)."""
    a = (np.clip(arr, 0, 1) * 255 + 0.5).astype(np.uint8)[::-1]
    h, w, _ = a.shape
    raw = b"".join(b"\x00" + a[y].tobytes() for y in range(h))
    def chunk(t, d):
        c = struct.pack(">I", len(d)) + t + d
        return c + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)) + \
          chunk(b"IDAT", zlib.compress(raw, 6)) + chunk(b"IEND", b"")
    open(path, "wb").write(png)
    log("wrote", path, "%dx%d" % (w, h))


def raster(ob, size):
    me = ob.data
    me.calc_loop_triangles()
    n = len(me.loops)
    uv = np.zeros(n * 2, np.float32)
    me.uv_layers[0].data.foreach_get("uv", uv)
    uv = uv.reshape(-1, 2) * size
    co = np.zeros(len(me.vertices) * 3, np.float32)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    nm = np.zeros(len(me.vertices) * 3, np.float32)
    me.vertices.foreach_get("normal", nm)
    nm = nm.reshape(-1, 3)
    pos = np.zeros((size, size, 3), np.float32)
    nrm = np.zeros((size, size, 3), np.float32)
    mask = np.zeros((size, size), bool)
    for tri in me.loop_triangles:
        l = tri.loops
        v = tri.vertices
        a, b, c = uv[l[0]], uv[l[1]], uv[l[2]]
        area = (b[0] - a[0]) * (c[1] - a[1]) - (c[0] - a[0]) * (b[1] - a[1])
        if abs(area) < 1e-6:
            continue
        x0, x1 = int(max(0, math.floor(min(a[0], b[0], c[0])))), int(min(size - 1, math.ceil(max(a[0], b[0], c[0]))))
        y0, y1 = int(max(0, math.floor(min(a[1], b[1], c[1])))), int(min(size - 1, math.ceil(max(a[1], b[1], c[1]))))
        if x1 < x0 or y1 < y0:
            continue
        xs, ys = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
        w0 = ((b[0] - xs) * (c[1] - ys) - (c[0] - xs) * (b[1] - ys)) / area
        w1 = ((c[0] - xs) * (a[1] - ys) - (a[0] - xs) * (c[1] - ys)) / area
        w2 = 1 - w0 - w1
        ins = (w0 >= -0.02) & (w1 >= -0.02) & (w2 >= -0.02)
        if not ins.any():
            continue
        P = w0[..., None] * co[v[0]] + w1[..., None] * co[v[1]] + w2[..., None] * co[v[2]]
        N = w0[..., None] * nm[v[0]] + w1[..., None] * nm[v[1]] + w2[..., None] * nm[v[2]]
        sl = (slice(y0, y1 + 1), slice(x0, x1 + 1))
        pos[sl][ins] = P[ins]
        nrm[sl][ins] = N[ins]
        mask[sl] |= ins
    # dilate 8 px so mip/seam sampling stays inside the island
    for _ in range(8):
        grow = ~mask
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            sm = np.roll(mask, (dy, dx), (0, 1))
            sp = np.roll(pos, (dy, dx), (0, 1))
            sn = np.roll(nrm, (dy, dx), (0, 1))
            take = grow & sm
            pos[take] = sp[take]
            nrm[take] = sn[take]
            mask = mask | take
            grow = ~mask
    ln = np.linalg.norm(nrm, axis=2, keepdims=True)
    nrm = nrm / np.maximum(ln, 1e-6)
    return pos, nrm, mask


def partmap_for(oname, size):
    """Per-texel part name index from the UV rectangles."""
    rects = LAY[oname]["rects"]
    names = list(rects)
    pm = np.full((size, size), -1, np.int16)
    for i, nme in enumerate(names):
        u0, v0, u1, v1 = rects[nme]
        x0, x1 = int(u0 * size) - 3, int(math.ceil(u1 * size)) + 3
        y0, y1 = int(v0 * size) - 3, int(math.ceil(v1 * size)) + 3
        pm[max(0, y0):y1, max(0, x0):x1] = i
    return pm, names


def S(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def mix(a, b, t):
    return a + (b - a) * t[:, None]


def col(r, g, b):
    return np.array([r, g, b], np.float32)


def noise(P, f, o=3, seed=0):
    return fbm3(P.astype(np.float64), f, o, seed).astype(np.float32)


def ridge(n):
    return 1 - np.abs(n - 0.5) * 2


def scatter(size, mask, arr1d, ch=3):
    out = np.zeros((size, size, ch), np.float32)
    out[mask] = np.asarray(arr1d).reshape(-1, ch)
    return out


def height_to_normal(h2d, strength):
    gy, gx = np.gradient(h2d)
    nx, ny, nz = -gx * strength, -gy * strength, np.ones_like(h2d)
    ln = np.sqrt(nx * nx + ny * ny + nz * nz)
    n = np.stack([nx / ln, ny / ln, nz / ln], axis=2)
    return n * 0.5 + 0.5


# ---------------------------------------------------------------------------------------------
def sore(c, d, P, seed):
    """Irregular crusted wound: swollen halo, raw red with dark scabs and pus specks. d = scaled distance."""
    n = noise(P, 700, 3, seed + 100) - 0.5
    dd = d * (1 + 1.1 * (noise(P, 260, 3, seed) - 0.5)) + 0.55 * n
    halo = S(1.8, 1.05, dd)
    wound = S(1.0, 0.72, dd)
    c = mix(c, np.tile(col(0.52, 0.40, 0.44), (len(dd), 1)), halo * 0.30)
    scab = S(0.45, 0.62, noise(P, 450, 3, seed + 3))
    wc = mix(np.tile(col(0.50, 0.07, 0.08), (len(dd), 1)), col(0.21, 0.10, 0.05), scab * 0.9)
    wc = mix(wc, col(0.70, 0.60, 0.30), S(0.80, 0.92, noise(P, 900, 2, seed + 7)) * 0.5)
    wc = mix(wc, col(0.10, 0.015, 0.02), S(0.35, 0.1, dd) * 0.7)
    return mix(c, wc, wound)


def paint_skin(ob):
    size = LAY["vance_body"]["size"]
    pos, nrm, mask = raster(ob, size)
    pm, names = partmap_for("vance_body", size)
    idx = np.nonzero(mask)
    P = pos[idx].astype(np.float64)
    Nn = nrm[idx]
    part = pm[idx]
    pname = np.array(names)[np.clip(part, 0, None)]
    headlike = np.isin(pname, ["head", "earL", "earR", "teeth", "eyeL", "eyeR"])
    P[:, 2] -= HEAD_DZ * headlike      # the head sits HEAD_DZ higher in the mesh; features are placed in head coordinates
    isp = lambda *ns: np.isin(pname, ns)
    startswith = lambda s_: np.char.startswith(pname, s_)
    x, y, z = P[:, 0], P[:, 1], P[:, 2]
    ax = np.abs(x)
    n1 = noise(P, 14, 4, 1)
    n2 = noise(P, 55, 3, 2)
    n3 = noise(P, 220, 2, 3)
    # base: waxy grey-green with sickly mottling
    base = col(0.55, 0.60, 0.53)
    c = np.tile(base, (len(x), 1))
    c = mix(c, col(0.40, 0.49, 0.38), S(0.45, 0.75, n1) * 0.8)
    c = mix(c, col(0.74, 0.74, 0.58), S(0.55, 0.85, n2) * 0.22)
    c = mix(c, col(0.40, 0.48, 0.50), S(0.90, 0.985, ridge(noise(P, 40, 3, 5))) * 0.30)     # blue-grey veins
    c *= (0.92 + 0.16 * n3)[:, None]
    # head
    ishead = isp("head")
    for sx in (1, -1):
        # dark sunken rings round the eye sockets, bruised
        d = np.hypot((x - sx * 0.044) / 0.034, (z - 1.768) / 0.027)
        c = np.where(ishead[:, None], mix(c, col(0.26, 0.2, 0.26), S(1.15, 0.2, d) * 0.85), c)
        # cheek hollows greyer
        d = np.hypot((x - sx * 0.056) / 0.04, (z - 1.685) / 0.04)
        c = np.where(ishead[:, None], mix(c, col(0.40, 0.46, 0.40), S(1.0, 0.1, d) * 0.5), c)
        # nostrils
    for sx in (1, -1):
        # red, raw rims round the deep eyes
        dr = np.hypot(x - sx * 0.044, z - 1.768)
        rim = S(0.0215, 0.0155, dr) * S(0.0100, 0.0135, dr) * (0.25 + 0.75 * noise(P, 260, 3, 17)) * (0.45 + 0.55 * (z < 1.768))
        c = np.where(ishead[:, None], mix(c, np.tile(col(0.52, 0.09, 0.10), (len(x), 1)), rim * 0.75), c)
    d = np.hypot((ax - 0.011) / 0.0075, (z - 1.693) / 0.006)
    c = np.where(ishead[:, None], mix(c, col(0.06, 0.04, 0.04), S(1.0, 0.3, d)), c)
    dn = np.hypot(x / 0.014, (z - 1.703) / 0.012)
    c = np.where(ishead[:, None], mix(c, col(0.62, 0.45, 0.40), S(1.2, 0.2, dn) * 0.55), c)  # reddened nose tip
    # lips: pale cracked grey, then the black stained mouth
    dm = np.hypot(x / 0.040, (z - 1.652) / 0.020)
    c = np.where(ishead[:, None], mix(c, col(0.42, 0.40, 0.38), S(1.2, 0.5, dm) * 0.8), c)
    slit = np.hypot(x / 0.034, (z - 1.652) / 0.0105)
    stain = np.maximum(S(1.6, 0.6, np.hypot(x / 0.05, (z - 1.640) / 0.032) + 0.35 * (noise(P, 120, 3, 8) - 0.5)), 0)
    stain_drip = S(0.5, 0.0, np.abs(np.abs(x) - 0.030) / 0.008 + (z - 1.652) * 0 + np.where(z < 1.652, (1.652 - z) * 8 - 0.4, 9)) * (z < 1.652) * (z > 1.585) * (0.5 + noise(P, 90, 2, 9))
    mouth_black = np.maximum(stain * 0.85, stain_drip)
    c = np.where(ishead[:, None], mix(c, col(0.03, 0.022, 0.022), np.clip(mouth_black, 0, 1)), c)
    c = np.where(ishead[:, None], mix(c, col(0.015, 0.01, 0.01), S(1.0, 0.55, slit)), c)
    # bloody gums along both teeth rows
    gum = S(1.15, 0.8, slit) * (np.abs(z - 1.652) > 0.0075) * 0.9
    lipz = ishead * S(1.9, 1.35, slit) * S(0.95, 1.2, slit)
    crack = S(0.90, 0.985, ridge(noise(P * np.array([3.0, 0.6, 0.6]), 170, 3, 12)))
    c = mix(c, np.tile(col(0.46, 0.36, 0.38), (len(x), 1)), lipz * 0.75)             # thin grey-violet lips
    c = mix(c, np.tile(col(0.14, 0.05, 0.05), (len(x), 1)), lipz * crack * 0.9)      # cracks
    c = np.where(ishead[:, None], mix(c, col(0.52, 0.04, 0.05), gum * 0.95 * (0.6 + 0.4 * noise(P, 300, 2, 11))), c)
    # sores
    sores_head = [((0.062, 1.628), 0.0105), ((-0.052, 1.612), 0.0060), ((0.078, 1.78), 0.0055), ((-0.068, 1.70), 0.0095), ((0.022, 1.598), 0.0048), ((-0.03, 1.765), 0.0038)]
    for (sx_, sz_), sr in sores_head:
        d = np.hypot(x - sx_, z - sz_) / sr
        c = np.where(ishead[:, None], sore(c, d, P, 13 + int(sr * 1e4)), c)
    # arms: dirt up to the elbows, sores, bony shading
    isarm = startswith("arm") | startswith("palm") | startswith("finger") | startswith("thumb")
    dirt_edge = 0.37 + 0.06 * (noise(P, 22, 3, 21) - 0.5) * 2 + 0.022 * (noise(P, 120, 3, 22) - 0.5)
    dirt = S(dirt_edge - 0.004, dirt_edge + 0.010, ax) * isarm
    clods = noise(P, 180, 3, 23)
    dc = mix(np.tile(col(0.26, 0.17, 0.10), (len(x), 1)), col(0.46, 0.35, 0.23), S(0.45, 0.75, clods) * 0.9)
    dc = mix(dc, col(0.12, 0.08, 0.05), S(0.78, 0.95, ridge(noise(P, 260, 2, 24))) * 0.8)     # dark cracks
    c = mix(c, dc, np.clip(dirt * 0.96, 0, 1))
    # sores on the arms (axis-relative: along x, around the arm)
    arm_sores = [(0.22, 1.2, 0.021), (0.30, -0.4, 0.008), (0.27, 2.6, 0.013), (0.33, 3.9, 0.017), (0.19, 0.2, 0.006), (0.47, 1.8, 0.014), (0.55, 4.3, 0.007), (0.16, 3.1, 0.010)]
    for sx in (1, -1):
        for xs_, ang, sr in arm_sores:
            xs2 = xs_ * sx
            ay = 0.02 if True else 0
            ang_p = np.arctan2(z - 1.43 + (ax - 0.1) * 0.19, y - 0.022)
            arc = (np.abs(ang_p - ang + (math.pi if sx < 0 else 0)) % (2 * math.pi))
            arc = np.minimum(arc, 2 * math.pi - arc)
            d = np.hypot(x - xs2, arc * 0.024) / sr
            sel = (startswith("arm"))
            c = np.where(sel[:, None], sore(c, d, P, 14 + int(sr * 1e4)), c)
    # neck sores and tendons
    isneck = isp("neck")
    for (nx_, ny_, nz_, sr) in ((0.03, -0.045, 1.57, 0.011), (-0.035, -0.04, 1.545, 0.009), (0.0, 0.058, 1.55, 0.010)):
        d = np.sqrt((x - nx_) ** 2 + (y - ny_) ** 2 + (z - nz_) ** 2) / sr
        c = np.where(isneck[:, None], sore(c, d, P, 15 + int(sr * 1e4)), c)
    # fingernails: black, torn, on the dorsal side near the tips
    isfing = startswith("finger") | startswith("thumb")
    tipx = np.where(startswith("thumb"), 9, 0.0)
    fys = np.array([0.004, 0.0185, 0.033, 0.0465])
    ftips = np.array([0.847, 0.860, 0.845, 0.817])
    tipx = ftips[np.argmin(np.abs(y[:, None] - fys[None, :]), axis=1)]
    nail_zone = ((ax > tipx - 0.034 + 0.008 * (noise(P, 300, 2, 33) - 0.5)) & startswith("finger")) | (startswith("thumb") & (np.hypot(np.hypot(ax - 0.739, y + 0.0525), z - 1.328) < 0.0125))
    nail = nail_zone * ((Nn[:, 2] > -0.1) | (ax > tipx - 0.014)) * (1 - 0.5 * S(0.4, 0.9, noise(P, 500, 2, 31)))
    c = mix(c, col(0.03, 0.025, 0.025), np.clip(nail, 0, 1))
    c = mix(c, col(0.55, 0.5, 0.42), nail_zone * (1 - nail) * 0.5 * S(0.55, 0.7, noise(P, 600, 2, 32)))
    # legs: dirt at the shins, knees caked from kneeling, feet black
    isleg = startswith("leg")
    legdirt = S(0.55, 0.15, z) * isleg + isleg * S(0.60, 0.5, np.abs(z - 0.49)) * 0.0
    knee = isleg * S(0.12, 0.02, np.abs(z - 0.49)) * (Nn[:, 1] < 0.3)
    ldc = mix(np.tile(col(0.22, 0.15, 0.10), (len(x), 1)), col(0.40, 0.31, 0.22), S(0.5, 0.8, noise(P, 150, 3, 41)))
    c = mix(c, ldc, np.clip(np.maximum(legdirt * 0.8, knee * 0.9), 0, 1))
    isfoot = startswith("foot") | startswith("toe")
    fdirt = mix(np.tile(col(0.24, 0.17, 0.11), (len(x), 1)), col(0.42, 0.33, 0.23), S(0.45, 0.8, noise(P, 150, 3, 45)))
    c = mix(c, fdirt, np.clip(S(0.20, 0.10, z + 0.03 * (noise(P, 40, 3, 46) - 0.5)), 0, 1) * 0.85 * isfoot)    # dirt to the ankles
    fblack = mix(np.tile(col(0.03, 0.028, 0.025), (len(x), 1)), col(0.10, 0.08, 0.06), S(0.5, 0.9, noise(P, 200, 3, 42)))
    blk = np.clip(np.maximum(S(0.045, 0.02, z), (Nn[:, 2] < -0.35) * 1.0), 0, 1) * isfoot
    c = mix(c, fblack, blk)                                                                                  # black soles
    # toe nails and toe lines, yellowed
    toe = isfoot & (y < -0.09)
    c = mix(c, col(0.2, 0.16, 0.08), toe * 0.5 * S(0.55, 0.75, noise(P, 450, 2, 44)))
    # torso: ribs show as dark gaps between the ridges, pale chest
    ist = isp("torso")
    rib = np.where(ist & (Nn[:, 1] < -0.2) & (z > 1.2) & (z < 1.4), 0.5 + 0.5 * np.sin((z - 1.2) / 0.2 * 5 * np.pi * 2), 1.0)
    c = c * (0.78 + 0.22 * rib)[:, None]
    # teeth
    tt = isp("teeth")
    tc = mix(np.tile(col(0.78, 0.70, 0.46), (len(x), 1)), col(0.34, 0.24, 0.10), S(0.4, 0.75, noise(P, 700, 2, 51)) * 0.9)
    tc = mix(tc, col(0.05, 0.04, 0.03), S(0.78, 0.9, noise(P, 500, 2, 52)))
    c = np.where(tt[:, None], tc, c)
    # eyes
    for side, sgn in (("eyeL", 1), ("eyeR", -1)):
        ex, ey, ez, er = LAY["_eyes"]["L" if sgn > 0 else "R"]
        sel = isp(side)
        dv = (P - np.array([ex, ey, ez - HEAD_DZ])) / er
        alpha = np.arccos(np.clip(-dv[:, 1], -1, 1))
        ang = np.arctan2(dv[:, 2], dv[:, 0])
        vein = S(0.7, 0.95, ridge(noise(P * 1.0, 260, 3, 60)))
        if sgn > 0:
            # milky blind eye: cloudy white, ghost iris, dead pupil
            e = np.tile(col(0.80, 0.84, 0.82), (len(x), 1))
            e = mix(e, col(0.62, 0.70, 0.74), S(0.50, 0.42, alpha) * 0.7)
            e = mix(e, col(0.86, 0.88, 0.86), S(0.52, 0.3, alpha) * 0.5 * (0.5 + noise(P, 300, 2, 61)))
            e = mix(e, col(0.42, 0.45, 0.46), S(0.17, 0.10, alpha) * 0.8)
            e = mix(e, col(0.70, 0.25, 0.25), vein * S(0.5, 1.2, alpha) * 0.35)
        else:
            # huge black pupil in a bloodshot eye
            e = np.tile(col(0.86, 0.80, 0.66), (len(x), 1))
            e = mix(e, col(0.75, 0.22, 0.2), vein * S(0.45, 1.2, alpha) * 0.7)
            rag = 0.045 * np.sin(3 * ang + 1.0) + 0.035 * np.sin(5 * ang + 2.0) + 0.06 * (noise(P, 500, 2, 62) - 0.5)
            e = mix(e, col(0.30, 0.40, 0.30), S(0.95 + rag, 0.88 + rag, alpha))
            e = mix(e, col(0.012, 0.012, 0.012), S(0.80 + rag, 0.74 + rag, alpha))      # huge, ragged pupil
            e = mix(e, col(0.55, 0.10, 0.10), S(0.9, 1.25, alpha) * 0.6)
        c = np.where(sel[:, None], e, c)
    # strong value contrast for the dim light
    c = np.clip(c, 0, 1)
    albedo = scatter(size, mask, c)
    # height: pores, cracks, sores, dirt clods
    h = (0.5 * noise(P, 180, 3, 71) + 0.5 * noise(P, 600, 2, 72)) * 0.5
    h -= 0.55 * ridge(noise(P, 90, 3, 73)) ** 6 * np.where(ishead | isarm, 0.7, 0.4)
    h += dirt * (0.9 * clods + 0.4 * noise(P, 500, 2, 74)) * 0.8 - dirt * 0.9 * (S(0.78, 0.95, ridge(noise(P, 260, 2, 24))))
    h -= mouth_black * 0.15
    for (sx_, sz_), sr in sores_head:
        d = np.hypot(x - sx_, z - sz_) / sr
        h -= ishead * S(1.0, 0.3, d) * 0.9
    h2d = scatter(size, mask, h.astype(np.float32), 1)[..., 0]
    for _ in range(2):
        h2d = (h2d + np.roll(h2d, 1, 0) + np.roll(h2d, -1, 0) + np.roll(h2d, 1, 1) + np.roll(h2d, -1, 1)) / 5
    normal = height_to_normal(h2d, 3.5)
    normal[~mask] = (0.5, 0.5, 1.0)
    return albedo, normal


def paint_robe(ob):
    size = LAY["vance_robe"]["size"]
    pos, nrm, mask = raster(ob, size)
    pmr, rnames = partmap_for("vance_robe", size)
    idx = np.nonzero(mask)
    rname = np.array(rnames)[np.clip(pmr[idx], 0, None)]
    P = pos[idx].astype(np.float64)
    x, y, z = P[:, 0], P[:, 1], P[:, 2]
    n1 = noise(P, 8, 4, 101)
    n2 = noise(P, 30, 3, 102)
    base = np.tile(col(0.36, 0.34, 0.29), (len(x), 1))
    c = mix(base, col(0.22, 0.20, 0.17), S(0.4, 0.8, n1) * 0.8)
    c = mix(c, col(0.47, 0.45, 0.36), S(0.55, 0.85, n2) * 0.3)
    # greasy stains (dark patches) and old rust-brown blotches
    c = mix(c, col(0.09, 0.07, 0.05), S(0.55, 0.72, noise(P, 14, 3, 103)) * 0.9)
    c = mix(c, col(0.08, 0.06, 0.04), S(0.58, 0.78, noise(P * np.array([1.0, 1.0, 0.12]), 38, 3, 130)) * 0.75)      # long vertical drip stains
    c = mix(c, col(0.30, 0.05, 0.04), S(0.80, 0.88, noise(P, 55, 2, 131)) * 0.8)                                      # old blood spots
    c = mix(c, col(0.40, 0.2, 0.1), S(0.66, 0.8, noise(P, 10, 2, 104)) * 0.5)
    # mud and crust climbing from the hem; kneeling knees at the front
    hem = S(1.05, 0.45, z + 0.18 * (noise(P, 18, 3, 105) - 0.5))
    mud = mix(np.tile(col(0.14, 0.10, 0.07), (len(x), 1)), col(0.30, 0.23, 0.15), S(0.45, 0.8, noise(P, 90, 3, 106)))
    c = mix(c, mud, np.clip(hem * 0.92, 0, 1))
    # sleeves ends: dirt up to the cuff
    cuff = S(0.26, 0.37, np.abs(x)) * (np.abs(x) > 0.2) * (z > 1.1)
    c = mix(c, mud, cuff * 0.7 * (0.5 + noise(P, 60, 2, 107)))
    c = mix(c, col(0.08, 0.06, 0.05), S(0.70, 0.82, noise(P, 6, 3, 116)) * 0.8)
    c = mix(c, col(0.15, 0.11, 0.08), S(1.55, 1.62, z) * 0.6 * (0.5 + noise(P, 50, 2, 117)))        # greasy collar
    belt = np.isin(rname, ["belt", "beltend"])
    c = np.where(belt[:, None], mix(np.tile(col(0.30, 0.24, 0.17), (len(x), 1)), col(0.13, 0.10, 0.07), S(0.4, 0.8, noise(P, 40, 3, 115))), c)
    # terry weave
    weave = 0.5 + 0.5 * np.sin(x * 900 + 0.3) * np.sin(z * 900 + y * 900)
    c = c * (0.90 + 0.10 * weave)[:, None]
    c = np.clip(c, 0, 1)
    albedo = scatter(size, mask, c)
    h = 0.5 * noise(P, 500, 2, 111) + 0.5 * (0.5 + 0.5 * np.sin(x * 900) * np.sin(z * 900 + y * 900)) * 0.6
    h += hem * 0.4 * noise(P, 120, 3, 112)
    h2d = scatter(size, mask, h.astype(np.float32), 1)[..., 0]
    normal = height_to_normal(h2d, 5.0)
    normal[~mask] = (0.5, 0.5, 1.0)
    return albedo, normal


def paint_shirt(ob):
    size = LAY["vance_shirt"]["size"]
    pos, nrm, mask = raster(ob, size)
    pm, names = partmap_for("vance_shirt", size)
    idx = np.nonzero(mask)
    P = pos[idx].astype(np.float64)
    pname = np.array(names)[np.clip(pm[idx], 0, None)]
    x, y, z = P[:, 0], P[:, 1], P[:, 2]
    brief = np.isin(pname, ["briefs", "shortsL", "shortsR"])
    th = np.arctan2(y - 0.01, x)
    # shirt: yellowed off-white, sweat and grime
    c = np.tile(col(0.56, 0.54, 0.44), (len(x), 1))
    c = mix(c, col(0.55, 0.47, 0.28), S(0.45, 0.8, noise(P, 10, 4, 121)) * 0.8)
    c = mix(c, col(0.38, 0.28, 0.16), S(0.62, 0.8, noise(P, 25, 3, 122)) * 0.6)
    c = mix(c, col(0.50, 0.36, 0.12), S(1.5, 1.35, np.abs(z - 1.36) * 10 + 0.0) * 0.0)
    c = mix(c, col(0.52, 0.40, 0.14), S(0.18, 0.08, np.hypot(np.abs(x) - 0.095, z - 1.37)) * 0.7)   # underarm sweat
    c = mix(c, col(0.20, 0.14, 0.09), S(1.05, 0.93, z) * 0.55 * (0.4 + noise(P, 40, 2, 123)))        # grimy hem
    ribs = 0.5 + 0.5 * np.sin(th * 70)
    c = c * (0.82 + 0.18 * ribs)[:, None]
    # briefs: gone yellow
    bc = np.tile(col(0.52, 0.46, 0.24), (len(x), 1))
    bc = mix(bc, col(0.52, 0.36, 0.10), S(0.4, 0.8, noise(P, 18, 3, 124)) * 0.85)
    bc = mix(bc, col(0.3, 0.2, 0.06), S(0.66, 0.8, noise(P, 40, 2, 125)) * 0.7)
    c = np.where(brief[:, None], bc, c)
    c = np.clip(c, 0, 1)
    albedo = scatter(size, mask, c)
    h = 0.5 * (0.5 + 0.5 * np.sin(th * 70)) * np.where(brief, 0.0, 1.0) + 0.3 * noise(P, 300, 2, 126)
    h2d = scatter(size, mask, h.astype(np.float32), 1)[..., 0]
    normal = height_to_normal(h2d, 6.0)
    normal[~mask] = (0.5, 0.5, 1.0)
    return albedo, normal


def paint_hair(ob):
    size = LAY["vance_hair"]["size"]
    pos, nrm, mask = raster(ob, size)
    pm, names = partmap_for("vance_hair", size)
    ij = np.nonzero(mask)
    u = (ij[1] + 0.5) / size
    v = (ij[0] + 0.5) / size
    P2 = np.stack([u * 140, v * 5, np.zeros_like(u)], axis=1)
    s1 = noise(P2, 1.0, 3, 131)
    s2 = noise(np.stack([u * 400, v * 8, np.zeros_like(u)], axis=1), 1.0, 2, 132)
    c = mix(np.tile(col(0.055, 0.042, 0.032), (len(u), 1)), col(0.20, 0.15, 0.10), S(0.55, 0.9, s1) * 0.8)
    c = mix(c, col(0.02, 0.016, 0.012), S(0.5, 0.2, s2) * 0.6)
    c = mix(c, col(0.28, 0.24, 0.16), S(0.9, 0.97, s2) * 0.5)        # greasy sheen / dandruff-yellow specks
    albedo = scatter(size, mask, np.clip(c, 0, 1))
    h = s1 * 0.7 + s2 * 0.3
    h2d = scatter(size, mask, h.astype(np.float32), 1)[..., 0]
    normal = height_to_normal(h2d, 4.0)
    normal[~mask] = (0.5, 0.5, 1.0)
    return albedo, normal


def paint_lamp(ob):
    size = LAY["vance_lamp"]["size"]
    pos, nrm, mask = raster(ob, size)
    pm, names = partmap_for("vance_lamp", size)
    idx = np.nonzero(mask)
    P = pos[idx].astype(np.float64)
    pname = np.array(names)[np.clip(pm[idx], 0, None)]
    n1 = noise(P, 60, 3, 141)
    housing = mix(np.tile(col(0.30, 0.29, 0.26), (len(P), 1)), col(0.12, 0.11, 0.10), S(0.4, 0.8, n1))
    housing = mix(housing, col(0.45, 0.22, 0.08), S(0.62, 0.8, noise(P, 150, 3, 142)) * 0.8)       # rust
    strap = mix(np.tile(col(0.11, 0.10, 0.09), (len(P), 1)), col(0.22, 0.20, 0.16), S(0.5, 0.9, noise(P, 300, 2, 143)))
    stripes = 0.5 + 0.5 * np.sin((P[:, 0] * 500) + P[:, 2] * 500)
    strap = strap * (0.8 + 0.2 * stripes)[:, None]
    c = np.where((pname == "strap")[:, None], strap, housing)
    c = np.where((pname == "glass")[:, None], col(0.92, 0.74, 0.32), c)
    albedo = scatter(size, mask, np.clip(c, 0, 1))
    h = n1 + 0.5 * noise(P, 400, 2, 144)
    h2d = scatter(size, mask, h.astype(np.float32), 1)[..., 0]
    normal = height_to_normal(h2d, 5.0)
    normal[~mask] = (0.5, 0.5, 1.0)
    return albedo, normal


# ---------------------------------------------------------------------------------------------
JOBS = [("vance_body", "vance_skin", paint_skin, 0.45, 0.0), ("vance_robe", "vance_robe", paint_robe, 0.08, 0.0),
        ("vance_shirt", "vance_shirt", paint_shirt, 0.10, 0.0), ("vance_hair", "vance_hair", paint_hair, 0.30, 0.0),
        ("vance_lamp", "vance_lamp", paint_lamp, 0.35, 0.3)]
mats_json = {}
for oname, mname, fn, smooth, metal in JOBS:
    ob = bpy.data.objects[oname]
    albedo, normal = fn(ob)
    write_png(os.path.join(UNITY, mname + "_albedo.png"), albedo)
    write_png(os.path.join(UNITY, mname + "_normal.png"), normal)
    mats_json[mname] = {"smoothness": smooth, "metallic": metal, "emission": [0, 0, 0]}
# The game multiplies the albedo by "tint": the undershirt reads yellowed and grimy, not bright orange.
mats_json["vance_shirt"]["tint"] = [0.55, 0.5, 0.4]
# glass: flat warm lens, flat normal
gs = 256
write_png(os.path.join(UNITY, "vance_lamp_glass_albedo.png"), np.tile(np.array([0.92, 0.74, 0.32], np.float32), (gs, gs, 1)))
write_png(os.path.join(UNITY, "vance_lamp_glass_normal.png"), np.tile(np.array([0.5, 0.5, 1.0], np.float32), (gs, gs, 1)))
mats_json["vance_lamp_glass"] = {"smoothness": 0.9, "metallic": 0.0, "emission": [1.0, 0.85, 0.45]}
json.dump(mats_json, open(os.path.join(ART, "materials.json"), "w"), indent=2)
log("wrote materials.json")

# ---- wire the images into the Blender materials (proof renders) ----------------------------------
def wire(mname, smooth, metal, emission=None):
    mt = bpy.data.materials[mname]
    mt.use_nodes = True
    nt = mt.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    tex = nt.nodes.new("ShaderNodeTexImage")
    img = bpy.data.images.load(os.path.join(UNITY, mname + "_albedo.png"), check_existing=False)
    img.colorspace_settings.name = "sRGB"
    tex.image = img
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    nrm = nt.nodes.new("ShaderNodeNormalMap")
    ntex = nt.nodes.new("ShaderNodeTexImage")
    nimg = bpy.data.images.load(os.path.join(UNITY, mname + "_normal.png"), check_existing=False)
    nimg.colorspace_settings.name = "Non-Color"
    ntex.image = nimg
    nt.links.new(ntex.outputs["Color"], nrm.inputs["Color"])
    nt.links.new(nrm.outputs["Normal"], bsdf.inputs["Normal"])
    bsdf.inputs["Roughness"].default_value = 1.0 - smooth
    bsdf.inputs["Metallic"].default_value = metal
    if emission:
        bsdf.inputs["Emission Color"].default_value = (*emission, 1.0)
        bsdf.inputs["Emission Strength"].default_value = 0.8


for k, v in mats_json.items():
    wire(k, v["smoothness"], v["metallic"], v["emission"] if any(v["emission"]) else None)
bpy.ops.wm.save_as_mainfile(filepath=BLEND)
log("saved", BLEND)
