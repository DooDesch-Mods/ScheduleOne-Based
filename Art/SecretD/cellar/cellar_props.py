"""Secret D cellar props: arch_frame, cellar_corner, wall_lamp (+ wall_lamp_bulb, wall_lamp_cable) and their texture sets.

Imported by build_cellar.py (which calls init() with its own module for the shared numpy helpers).

Frames: every object here sits at the Blender world origin with identity transform.
  arch_frame    : origin = centre of the opening at floor level on the SOUTH (annex) face; passage runs Y 0 .. +0.96,
                  the room face is Y 0.96; the clay lining runs on to room_a's dug rim (up to Y 1.33).
  cellar_corner : origin = bottom of an inside corner line; the room lies toward -Y, the walls run along (+-0.707, -0.707).
  wall_lamp*    : origin = centre of the backplate's back face (touches the wall at Y=0); lamp sticks out to -Y.
Texture sets: cellar_timber (1024), cellar_rust (512), cellar_rubber (512), cellar_bulb (512, flat),
cellar_concrete_dirty (1024, 1 m per repeat), cellar_root (512, bark, 0.35 m per repeat along a root).
"""
import math
import os

import bmesh
import bpy
import numpy as np

B = None   # build_cellar module (pnoise, smooth, to_normal, write_png, smooth_noise3, make_material)


def init(helpers):
    global B
    B = helpers


def log(msg):
    print("[props] %s" % msg, flush=True)


# ----------------------------------------------------------------------------------------------
# geometry builder (per-loop UVs, welded after construction)
# ----------------------------------------------------------------------------------------------
class Mesh:
    def __init__(self):
        self.v = []
        self.uv = []        # per vertex
        self.tris = []
        self.mat = []
        self.sm = []        # per triangle: smooth (True) or flat (False) shading

    def grid(self, P, UV, mat=0, flip=False, smooth=True):
        """P (na, nb, 3), UV (na, nb, 2). The winding gives a normal along t_a x t_b (flip reverses it)."""
        na, nb = P.shape[:2]
        base = len(self.v)
        self.v.extend(np.asarray(P, float).reshape(-1, 3).tolist())
        self.uv.extend(np.asarray(UV, float).reshape(-1, 2).tolist())
        idx = np.arange(na * nb).reshape(na, nb) + base
        a, b, c, d = idx[:-1, :-1].ravel(), idx[1:, :-1].ravel(), idx[1:, 1:].ravel(), idx[:-1, 1:].ravel()
        for q in range(len(a)):
            if flip:
                self.tris.append((a[q], c[q], b[q]))
                self.tris.append((a[q], d[q], c[q]))
            else:
                self.tris.append((a[q], b[q], c[q]))
                self.tris.append((a[q], c[q], d[q]))
            self.mat.extend([mat, mat])
            self.sm.extend([smooth, smooth])
        return idx

    def fan(self, centre, ring, uv_c, uv_r, mat=0, flip=False, smooth=True):
        """Triangle fan: centre point + ring points (closed implicitly). Normal follows ring order (CCW seen from +n)."""
        base = len(self.v)
        self.v.append(list(centre))
        self.uv.append(list(uv_c))
        self.v.extend(np.asarray(ring, float).tolist())
        self.uv.extend(np.asarray(uv_r, float).tolist())
        n = len(ring)
        for i in range(n):
            a, b = base + 1 + i, base + 1 + (i + 1) % n
            self.tris.append((base, b, a) if flip else (base, a, b))
            self.mat.append(mat)
            self.sm.append(smooth)

    def tri_normals(self, t0, t1=None):
        V = np.asarray(self.v, float)
        T = np.asarray(self.tris[t0:t1], int).reshape(-1, 3)
        return V, T, np.cross(V[T[:, 1]] - V[T[:, 0]], V[T[:, 2]] - V[T[:, 0]])

    def flip_range(self, t0, t1=None):
        t1 = len(self.tris) if t1 is None else t1
        for k in range(t0, t1):
            a, b, c = self.tris[k]
            self.tris[k] = (a, c, b)

    def orient_closed(self, t0):
        """Closed piece added since triangle t0: flip it when its signed volume is negative (faces pointing inward)."""
        V, T, _ = self.tri_normals(t0)
        if len(T) == 0:
            return 0.0
        c = V[T].reshape(-1, 3).mean(0)
        a, b, d = V[T[:, 0]] - c, V[T[:, 1]] - c, V[T[:, 2]] - c
        vol = float(np.einsum("ij,ij->i", a, np.cross(b, d)).sum() / 6.0)
        if vol < 0:
            self.flip_range(t0)
        return abs(vol)

    def orient_open(self, t0, want_fn):
        """Open sheet added since triangle t0: flip it when most face normals disagree with want_fn(centres) -> vectors.
        Returns the fraction of faces that agree afterwards."""
        V, T, N = self.tri_normals(t0)
        if len(T) == 0:
            return 1.0
        cen = V[T].mean(1)
        agree = np.einsum("ij,ij->i", N, want_fn(cen)) > 0
        if agree.mean() < 0.5:
            self.flip_range(t0)
            agree = ~agree
        return float(agree.mean())

    def to_mesh(self, name, weld=True):
        verts = np.array(self.v, np.float32)
        tris = np.array(self.tris, np.int32)
        me = bpy.data.meshes.new(name)
        me.vertices.add(len(verts))
        me.vertices.foreach_set("co", verts.reshape(-1))
        me.loops.add(len(tris) * 3)
        me.polygons.add(len(tris))
        me.loops.foreach_set("vertex_index", tris.reshape(-1))
        me.polygons.foreach_set("loop_start", np.arange(len(tris), dtype=np.int32) * 3)
        me.polygons.foreach_set("loop_total", np.full(len(tris), 3, np.int32))
        me.update(calc_edges=True)
        uvs = np.array(self.uv, np.float32)
        layer = me.uv_layers.new(name="UVMap")
        layer.data.foreach_set("uv", uvs[tris.reshape(-1)].reshape(-1))
        me.polygons.foreach_set("material_index", np.array(self.mat, np.int32))
        sm = np.array(self.sm, bool) if len(self.sm) == len(self.tris) else np.ones(len(self.tris), bool)
        me.polygons.foreach_set("use_smooth", sm)
        me.validate(verbose=True)
        if weld:
            bm = bmesh.new()
            bm.from_mesh(me)
            bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
            degenerate = [f for f in bm.faces if f.calc_area() < 1e-12]
            if degenerate:
                bmesh.ops.delete(bm, geom=degenerate, context="FACES")
            loose = [v for v in bm.verts if not v.link_faces]
            if loose:
                bmesh.ops.delete(bm, geom=loose, context="VERTS")
            bm.to_mesh(me)
            bm.free()
        me.update()
        return me


def smoothstep(a, b, x):
    return B.smooth(a, b, x)


def noise3(rng, n, lo, hi):
    return B.smooth_noise3(rng, n, lo, hi)


def basis_from_axis(axis):
    """Right-handed (e1, e2, e3) with e3 = axis."""
    e3 = np.asarray(axis, float)
    e3 = e3 / np.linalg.norm(e3)
    helper = np.array([0.0, 0.0, 1.0]) if abs(e3[2]) < 0.9 else np.array([1.0, 0.0, 0.0])
    e1 = np.cross(helper, e3)
    e1 /= np.linalg.norm(e1)
    e2 = np.cross(e3, e1)
    return e1, e2, e3


def lathe(m, centre, axis, profile, seg, mat=0, uv_tile=0.5, uv_off=(0.0, 0.0), twist=0.0, radius_jitter=None):
    """Solid of revolution. profile: list of (r, h), traversed with the exterior on the LEFT in the (r, h) plane
    (outer wall runs top to bottom). Winding gives outward normals by construction."""
    e1, e2, e3 = basis_from_axis(axis)
    centre = np.asarray(centre, float)
    phi = np.linspace(0, 2 * math.pi, seg + 1) + twist
    prof = np.asarray(profile, float)
    rows = len(prof)
    P = np.zeros((rows, seg + 1, 3))
    UV = np.zeros((rows, seg + 1, 2))
    arc = np.concatenate([[0.0], np.cumsum(np.hypot(np.diff(prof[:, 0]), np.diff(prof[:, 1])))])
    for i, (r, h) in enumerate(prof):
        rr = r
        for j, ph in enumerate(phi):
            rj = r * (1.0 + (radius_jitter(ph, h) if radius_jitter else 0.0))
            P[i, j] = centre + e3 * h + rj * (math.cos(ph) * e1 + math.sin(ph) * e2)
            UV[i, j] = (uv_off[0] + ph * max(r, 0.01) / uv_tile, uv_off[1] + arc[i] / uv_tile)
    m.grid(P, UV, mat)


def tube(m, pts, radii, sides, mat=0, uv_tile=0.5, uv_off=(0.0, 0.0), cap_start=False, cap_end=False, jitter=None):
    """Swept tube along a polyline. Rings are CCW seen along the path, so the winding is flipped to face outward."""
    pts = np.asarray(pts, float)
    n = len(pts)
    T = np.gradient(pts, axis=0)
    T /= np.linalg.norm(T, axis=1, keepdims=True)
    helper = np.array([0.0, 0.0, 1.0]) if abs(T[0][2]) < 0.9 else np.array([1.0, 0.0, 0.0])
    N0 = np.cross(helper, T[0])
    N0 /= np.linalg.norm(N0)
    Ns = [N0]
    for i in range(1, n):
        prev = Ns[-1]
        nn = prev - T[i] * np.dot(prev, T[i])
        nn /= np.linalg.norm(nn)
        Ns.append(nn)
    P = np.zeros((n, sides + 1, 3))
    UV = np.zeros((n, sides + 1, 2))
    s = np.concatenate([[0.0], np.cumsum(np.linalg.norm(np.diff(pts, axis=0), axis=1))])
    rr = np.broadcast_to(np.asarray(radii, float), (n,))
    for i in range(n):
        Nn = Ns[i]
        Bn = np.cross(T[i], Nn)   # N x B = T is right-handed with (Nn, Bn, T)
        for j in range(sides + 1):
            th = 2 * math.pi * j / sides
            r = rr[i] * (1.0 + (jitter(i, j % sides) if jitter else 0.0))
            P[i, j] = pts[i] + r * (math.cos(th) * Nn + math.sin(th) * Bn)
            UV[i, j] = (uv_off[0] + 2 * math.pi * rr[i] * j / sides / uv_tile, uv_off[1] + s[i] / uv_tile)
    m.grid(P, UV, mat, flip=True)
    for end, cond in ((0, cap_start), (n - 1, cap_end)):
        if cond:
            ring = P[end, :sides]
            # planar cap UVs (end grain), so no cap triangle collapses onto one UV line
            th_ = 2 * math.pi * np.arange(sides) / sides
            uvr = np.stack([uv_off[0] + rr[end] * np.cos(th_) / uv_tile, uv_off[1] + rr[end] * np.sin(th_) / uv_tile], 1)
            # outward cap normal: -T at the start, +T at the end; the ring runs CCW along +T
            m.fan(pts[end], ring, (uv_off[0], uv_off[1]), uvr, mat, flip=(end == 0))


def graded_axis(h, r, n_mid):
    """Coordinates over [-h, h], dense within r of both ends so a rounded edge is resolved."""
    edge = [0.0, 0.25 * r, 0.6 * r, r]
    mid = np.linspace(r, 2 * h - r, n_mid + 1)[1:-1] if n_mid > 0 else []
    pts = np.concatenate([edge, mid, [2 * h - e for e in edge[::-1]]])
    return np.unique(np.round(pts, 9)) - h


def rounded_box(m, centre, size, r, n_mid, mat=0, uv_tile=0.5, uv_off=(0.0, 0.0), dent=None):
    """Box with edge radius r. dent(p) -> 0..1 pushes the surface inward by that fraction of dent_amp (except +Y back)."""
    hx, hy, hz = (np.asarray(size, float) / 2)
    ax = graded_axis(hx, r, n_mid)
    ay = graded_axis(hy, r, max(1, n_mid // 4))
    az = graded_axis(hz, r, n_mid)
    lo = np.array([-hx + r, -hy + r, -hz + r])
    hi = np.array([hx - r, hy - r, hz - r])
    faces = [   # axis, sign, coordinate arrays
        (0, -1, ay, az), (0, 1, ay, az), (1, -1, ax, az), (1, 1, ax, az), (2, -1, ax, ay), (2, 1, ax, ay)]
    for k, sgn, ca, cb in faces:
        others = [i for i in range(3) if i != k]
        A, Bm = np.meshgrid(ca, cb, indexing="ij")
        P = np.zeros(A.shape + (3,))
        P[..., others[0]] = A
        P[..., others[1]] = Bm
        P[..., k] = sgn * (hx, hy, hz)[k]
        flat = P.reshape(-1, 3)
        c0 = np.clip(flat, lo, hi)
        d = flat - c0
        dn = np.linalg.norm(d, axis=1, keepdims=True)
        pr = np.where(dn > 1e-12, c0 + r * d / np.maximum(dn, 1e-12), flat)
        nrm = np.where(dn > 1e-12, d / np.maximum(dn, 1e-12), 0)
        if dent is not None:
            amp = dent(pr + np.asarray(centre))
            amp = np.where(nrm[:, 1] > 0.5, 0.0, amp)     # keep the back face flat against the wall
            pr = pr - nrm * amp[:, None]
        P = (pr + np.asarray(centre)).reshape(A.shape + (3,))
        UV = np.stack([P[..., others[0]], P[..., others[1]]], -1) / uv_tile + np.asarray(uv_off)
        # the grid's (a, b) cross product is +axis for axis order (0,1,2) cyclic: check against the face sign
        t_a = np.zeros(3); t_a[others[0]] = 1
        t_b = np.zeros(3); t_b[others[1]] = 1
        pos = np.cross(t_a, t_b)[k] > 0
        m.grid(P, UV, mat, flip=(pos != (sgn > 0)))


# ----------------------------------------------------------------------------------------------
# textures (all periodic, so they tile)
# ----------------------------------------------------------------------------------------------
def lum(a):
    return a @ np.array([0.2126, 0.7152, 0.0722], np.float32)


def to_u8(a):
    return (np.clip(a, 0, 1) * 255.0 + 0.5).astype(np.uint8)


def splat(n, cx, cy, a, b, th, wobble_rng=None, soft=0.55):
    """Periodic elliptical soft blob. Returns (index tuple, mask)."""
    R = int(max(a, b) * 1.5) + 3
    x0, y0 = int(math.floor(cx)), int(math.floor(cy))
    xr = np.arange(x0 - R, x0 + R + 1)
    yr = np.arange(y0 - R, y0 + R + 1)
    dx = (xr - cx).astype(np.float32)[None, :]
    dy = (yr - cy).astype(np.float32)[:, None]
    c, s = math.cos(th), math.sin(th)
    u, w = dx * c + dy * s, -dx * s + dy * c
    rho = np.sqrt((u / a) ** 2 + (w / b) ** 2)
    if wobble_rng is not None:
        p1, p2 = wobble_rng.uniform(0, 6.28, 2)
        phi = np.arctan2(w, u)
        rho = rho / (1.0 + 0.18 * np.sin(3 * phi + p1) + 0.10 * np.sin(5 * phi + p2))
    mask = smoothstep(1.0, soft, rho)
    return np.ix_(yr % n, xr % n), mask


def draw_crack(mask, rng, n, length, step=1.5, jitter=0.10):
    x, y = rng.uniform(0, n), rng.uniform(0, n)
    ang = rng.uniform(0, 2 * math.pi)
    for _ in range(int(length / step)):
        ang += rng.normal(0, jitter)
        x += math.cos(ang) * step
        y += math.sin(ang) * step
        mask[int(y) % n, int(x) % n] = 1.0


def concrete_tile(seed=20251, n=1024, target_lum=97.0):
    """Old poured cellar concrete, damp and stained; one repeat = 1 m. Returns (albedo u8, normal u8, stats)."""
    rng = np.random.default_rng(seed)
    shp = (n, n)
    px = 1.0 / n
    pn = lambda lo, hi, beta=1.3, an=(1.0, 1.0): B.pnoise(shp, rng, lo, hi, beta, an)
    sand = pn(1.5, 5, 0.6)
    mid = pn(14, 70, 1.2)
    low = pn(120, 520, 1.3)
    tone = 1.0 + 0.05 * sand + 0.07 * mid + 0.11 * low
    yy = np.arange(n)[:, None] * np.ones((1, n))
    # formwork boards: four per metre, a faint seam and a different base value per board, long horizontal grain
    board = (yy // (n // 4)).astype(int)
    tone = tone * (1.0 + rng.uniform(-0.05, 0.05, 4)[board])
    dseam = np.minimum(yy % (n // 4), (n // 4) - yy % (n // 4))
    seam = np.exp(-(dseam / 1.8) ** 2) * (0.55 + 0.45 * np.clip(pn(10, 120), -1, 1) * 0.5 + 0.225)
    tone = tone * (1.0 - 0.20 * seam)
    tone = tone + 0.018 * pn(60, 500, 1.0, (1.0, 0.12))
    # aggregate flecks and air pits
    H = 0.00045 * sand + 0.00045 * mid
    pit = np.zeros(shp, np.float32)
    fleck = np.zeros(shp, np.float32)
    for _ in range(950):
        cx, cy = rng.uniform(0, n, 2)
        r = rng.uniform(1.2, 3.6)
        sl, mk = splat(n, cx, cy, r, r * rng.uniform(0.6, 1.0), rng.uniform(0, 6.28), rng)
        pit[sl] = np.maximum(pit[sl], mk * rng.uniform(0.5, 1.0))
    for _ in range(520):
        cx, cy = rng.uniform(0, n, 2)
        r = rng.uniform(1.5, 4.5)
        sl, mk = splat(n, cx, cy, r, r * rng.uniform(0.6, 1.0), rng.uniform(0, 6.28), rng)
        fleck[sl] = np.maximum(fleck[sl], mk * rng.choice([-0.8, 1.0]))
    tone = tone * (1.0 - 0.34 * pit) * (1.0 + 0.13 * np.clip(fleck, 0, 1) - 0.10 * np.clip(-fleck, 0, 1))
    H = H - 0.0009 * pit + 0.0004 * fleck - 0.0007 * seam
    col = np.empty(shp + (3,), np.float32)
    col[...] = np.array([112, 103, 91], np.float32) / 255.0
    # damp patches: dark, cool, slightly green
    damp = 0.8 * smoothstep(0.0, 1.8, pn(40, 1024, 2.0)) + 0.35 * smoothstep(0.3, 1.5, pn(20, 160, 1.6))
    damp = np.clip(damp, 0, 1)
    tone = tone * (1.0 - 0.23 * damp)
    col = col * (1.0 - 0.40 * damp[..., None]) + np.array([95, 100, 88], np.float32) / 255.0 * 0.40 * damp[..., None]
    # vertical drip streaks: dark runs and pale salt runs
    st = pn(70, 1024, 1.8, (0.10, 1.0))
    dark = smoothstep(1.2, 2.4, st)
    pale = smoothstep(1.5, 2.6, -st)
    tone = tone * (1.0 - 0.28 * dark) * (1.0 + 0.12 * pale)
    col = col * (1.0 - 0.3 * pale[..., None]) + np.array([170, 165, 152], np.float32) / 255.0 * 0.3 * pale[..., None]
    # clay smears wiped over the surface
    clay = np.zeros(shp, np.float32)
    for _ in range(34):
        cx, cy = rng.uniform(0, n, 2)
        a = rng.uniform(55, 210)
        b = rng.uniform(7, 28)
        th = rng.choice([rng.uniform(-0.4, 0.4), rng.uniform(1.1, 2.0), rng.uniform(0.5, 1.0)])
        sl, mk = splat(n, cx, cy, a, b, th, rng, soft=0.35)
        clay[sl] = np.maximum(clay[sl], mk * rng.uniform(0.25, 0.6))
    clay = np.clip(clay * (0.6 + 0.4 * np.clip(pn(6, 60) * 0.5 + 0.7, 0, 1.4)), 0, 0.75)
    col = col * (1.0 - clay[..., None]) + np.array([142, 98, 60], np.float32) / 255.0 * clay[..., None]
    # hairline cracks
    crack = np.zeros(shp, np.float32)
    for _ in range(5):
        draw_crack(crack, rng, n, rng.uniform(160, 420))
    crack = np.clip(B.blur(crack, 0.8) * 2.2, 0, 1)
    tone = tone * (1.0 - 0.5 * crack)
    H = H - 0.0016 * crack
    alb = np.clip(tone, 0.2, 2.0)[..., None] * col
    scale = (target_lum / 255.0) / float(lum(alb).mean())
    alb = np.clip(alb * scale, 0.11, 1.0)
    nrm = B.to_normal(H.astype(np.float32), px, 1.4)
    l = lum(alb) * 255.0
    stats = dict(mean_rgb=(alb.mean((0, 1)) * 255).round(1).tolist(), lum_mean=float(l.mean()),
                 lum_p5_p50_p95=np.percentile(l, [5, 50, 95]).round(1).tolist())
    return to_u8(alb), nrm, stats


def timber_tile(seed=7712, n=1024):
    """Old damp dark wood; grain runs along the image's vertical axis; one repeat = 1 m."""
    rng = np.random.default_rng(seed)
    shp = (n, n)
    px = 1.0 / n
    pn = lambda lo, hi, beta=1.3, an=(1.0, 1.0): B.pnoise(shp, rng, lo, hi, beta, an)
    xx = np.arange(n)[None, :] * np.ones((n, 1))
    fibre = pn(30, 260, 1.1, (0.10, 1.0))
    warp = 0.35 * pn(80, 400, 1.2)
    rings = 0.5 + 0.5 * np.sin(2 * math.pi * (11 * xx / n + warp + 0.12 * fibre))
    fine = pn(8, 40, 1.0, (0.12, 1.0))
    t = 0.40 + 0.20 * rings + 0.10 * np.clip(fibre, -2.5, 2.5) + 0.05 * fine
    dark = np.array([34, 28, 24], np.float32) / 255.0
    mid = np.array([94, 76, 60], np.float32) / 255.0
    col = dark + (mid - dark) * np.clip(t, 0, 1)[..., None]
    damp = smoothstep(0.1, 1.2, pn(100, 500, 1.4))
    col = col * (1.0 - 0.28 * damp[..., None])
    col = col * np.array([0.92, 1.0, 0.96], np.float32) ** damp[..., None]
    # pale mildew freckles
    freck = smoothstep(1.7, 2.6, pn(4, 26, 0.8)) * (0.35 + 0.65 * smoothstep(0.2, 1.0, pn(60, 300, 1.2)))
    col = col * (1.0 - 0.55 * freck[..., None]) + np.array([138, 138, 118], np.float32) / 255.0 * 0.55 * freck[..., None]
    H = 0.00045 * np.clip(fibre, -2.5, 2.5) + 0.0004 * rings + 0.00015 * fine
    # splits and dark checks along the grain
    crack = np.zeros(shp, np.float32)
    for _ in range(16):
        x = rng.uniform(0, n)
        y = rng.uniform(0, n)
        for _s in range(int(rng.uniform(70, 330))):
            x += rng.normal(0, 0.45)
            y += 1.0
            crack[int(y) % n, int(x) % n] = 1.0
            if rng.random() < 0.25:
                crack[int(y) % n, int(x + 1) % n] = 0.6
    crack = np.clip(B.blur(crack, 0.9) * 2.4, 0, 1)
    col = col * (1.0 - 0.80 * crack[..., None]) + np.array([12, 8, 6], np.float32) / 255.0 * 0.0
    H = H - 0.0030 * crack
    alb = col
    scale = (76.0 / 255.0) / float(lum(alb).mean())
    alb = np.clip(alb * scale, 0.09, 1.0)
    nrm = B.to_normal(H.astype(np.float32), px, 1.5)
    return to_u8(alb), nrm


def rust_tile(seed=3319, n=512):
    """Grimy rusty steel; one repeat = 0.5 m."""
    rng = np.random.default_rng(seed)
    shp = (n, n)
    px = 0.5 / n
    pn = lambda lo, hi, beta=1.3, an=(1.0, 1.0): B.pnoise(shp, rng, lo, hi, beta, an)
    base = np.array([66, 58, 52], np.float32) / 255.0
    orange = np.array([176, 88, 36], np.float32) / 255.0
    deep = np.array([100, 46, 24], np.float32) / 255.0
    grime = np.array([34, 29, 27], np.float32) / 255.0
    rust_n = 0.65 * pn(28, 160, 1.3) + 0.35 * pn(5, 28, 1.0)
    rust = smoothstep(-0.65, 0.45, rust_n)
    tint = smoothstep(-1.0, 1.0, pn(10, 70, 1.0))
    rcol = deep[None, None, :] + (orange - deep)[None, None, :] * tint[..., None]
    col = base[None, None, :] + (rcol - base[None, None, :]) * rust[..., None]
    streak = pn(20, 240, 1.0, (0.06, 1.0))
    sdark = smoothstep(0.6, 1.8, streak)
    col = col * (1.0 - 0.45 * sdark[..., None]) + grime[None, None, :] * 0.45 * sdark[..., None]
    g = smoothstep(-0.4, 1.0, pn(40, 200, 1.4))
    col = col * (1.0 - 0.62 * g[..., None]) + grime[None, None, :] * 0.62 * g[..., None]
    # caked cellar dirt in specks and smears (clay brown, matte)
    dirt = smoothstep(0.7, 1.7, pn(3, 30, 0.9)) * 0.75
    col = col + (np.array([92, 74, 56], np.float32)[None, None, :] / 255.0 - col) * dirt[..., None]
    flake = smoothstep(1.8, 2.8, pn(2, 9, 0.7))
    col = col + np.array([60, 36, 16], np.float32)[None, None, :] / 255.0 * flake[..., None]
    pit = smoothstep(2.0, 3.0, pn(2, 8, 0.6))
    col = col * (1.0 - 0.5 * pit[..., None])
    H = 0.0007 * rust * (0.5 + 0.5 * pn(2, 10, 0.8)) + 0.0003 * pn(3, 20, 1.0) - 0.0008 * pit
    alb = np.clip(col, 0.0, 1.0)
    scale = (78.0 / 255.0) / float(lum(alb).mean())
    alb = np.clip(alb * scale, 0.08, 1.0)
    nrm = B.to_normal(H.astype(np.float32), px, 0.55)
    return to_u8(alb), nrm


def rubber_tile(seed=991, n=512):
    rng = np.random.default_rng(seed)
    shp = (n, n)
    base = np.array([44, 44, 47], np.float32) / 255.0
    v = 1.0 + 0.10 * B.pnoise(shp, rng, 3, 40, 1.0) + 0.05 * B.pnoise(shp, rng, 1.5, 4, 0.5)
    sheen = B.pnoise(shp, rng, 30, 200, 1.0, (0.1, 1.0))
    alb = np.clip(base[None, None, :] * v[..., None] * (1.0 + 0.10 * sheen[..., None]), 0.08, 1.0)
    H = 0.0003 * B.pnoise(shp, rng, 2, 10, 0.8)
    return to_u8(alb), B.to_normal(H.astype(np.float32), 0.5 / n, 0.4)


def bulb_tile(n=512):
    alb = np.empty((n, n, 3), np.float32)
    alb[...] = np.array([252, 234, 196], np.float32) / 255.0
    nrm = np.empty((n, n, 3), np.uint8)
    nrm[...] = (128, 128, 255)
    return to_u8(alb), nrm


# ----------------------------------------------------------------------------------------------
# arch_frame
# ----------------------------------------------------------------------------------------------
TIMBER_UV = 1.0
TIMBER_UV_V = 2.4      # along the grain: one run of the texture covers a whole post


def u_path(w, h, rc, ds):
    """Rounded U path of the opening (left reveal up, soffit across, right reveal down) resampled every ds.
    Returns points (n,2) in (x, z), inward normals (n,2), arc length s (n)."""
    hw = w / 2
    dense = []

    def line(p0, p1):
        k = max(2, int(np.hypot(*(np.subtract(p1, p0))) / 0.004))
        for i in range(k):
            dense.append((p0[0] + (p1[0] - p0[0]) * i / k, p0[1] + (p1[1] - p0[1]) * i / k))

    def arc(c, a0, a1):
        k = 40
        for i in range(k):
            a = a0 + (a1 - a0) * i / k
            dense.append((c[0] + rc * math.cos(a), c[1] + rc * math.sin(a)))
    line((-hw, 0.0), (-hw, h - rc))
    arc((-hw + rc, h - rc), math.pi, math.pi / 2)
    line((-hw + rc, h), (hw - rc, h))
    arc((hw - rc, h - rc), math.pi / 2, 0.0)
    line((hw, h - rc), (hw, 0.0))
    dense.append((hw, 0.0))
    dense = np.array(dense)
    seg = np.hypot(*np.diff(dense, axis=0).T)
    cum = np.concatenate([[0.0], np.cumsum(seg)])
    total = cum[-1]
    n = int(round(total / ds)) + 1
    s = np.linspace(0, total, n)
    pts = np.stack([np.interp(s, cum, dense[:, 0]), np.interp(s, cum, dense[:, 1])], 1)
    tang = np.gradient(pts, axis=0)
    tang /= np.linalg.norm(tang, axis=1, keepdims=True)
    nrm = np.stack([tang[:, 1], -tang[:, 0]], 1)
    return pts, nrm, s


def hewn_beam(m, rng, p0, axis, length, w, h, side_hint, mat=1, lean=(0.0, 0.0), bow=(0.0, 0.0), tilt0=(0.0, 0.0),
              tilt1=(0.0, 0.0)):
    """Hand-hewn timber: a four-sided section with sharp, uneven arrises (no bevel), axe facets along the length
    (a ridge at every stroke boundary, a shallow scoop between), lean/bow, and ends cut askew with chips.
    p0: centre of the start face; axis: length direction; side_hint: the section's first axis (w along it, h across).
    Flat shaded so the facets read. Returns the number of triangles added."""
    t_start = len(m.tris)
    e3 = np.asarray(axis, float)
    e3 = e3 / np.linalg.norm(e3)
    e1 = np.asarray(side_hint, float) - e3 * np.dot(side_hint, e3)
    e1 /= np.linalg.norm(e1)
    e2 = np.cross(e3, e1)
    hw, hh = w / 2, h / 2
    corners = np.array([(-hw, -hh), (hw, -hh), (hw, hh), (-hw, hh)]) + rng.uniform(-CORNER_JITTER, CORNER_JITTER, (4, 2))
    n_mid = 2
    ring = []          # (x, y, side or -1 for a corner, corner index)
    for i in range(4):
        c0, c1 = corners[i], corners[(i + 1) % 4]
        ring.append((c0[0], c0[1], -1, i))
        for k in range(1, n_mid + 1):
            f = k / (n_mid + 1) + rng.uniform(-0.06, 0.06)
            ring.append((c0[0] + (c1[0] - c0[0]) * f, c0[1] + (c1[1] - c0[1]) * f, i, k))
    nr = len(ring)
    side_n = [np.array([0.0, -1.0]), np.array([1.0, 0.0]), np.array([0.0, 1.0]), np.array([-1.0, 0.0])]
    # stroke rows: boundaries are ridges, the middle of each stroke a scoop; strokes 9..19 cm
    zs, kind = [0.0], [0]
    while zs[-1] < length - 1e-6:
        step = rng.uniform(0.09, 0.19)
        if zs[-1] + step > length - 0.05:
            step = length - zs[-1]
        zs.append(zs[-1] + step * rng.uniform(0.40, 0.60))
        kind.append(1)
        zs.append(zs[-2] + step)
        kind.append(0)
    zs[-1] = length
    zs = np.array(zs)
    nrow = len(zs)
    P = np.zeros((nrow, nr + 1, 3))
    UV = np.zeros((nrow, nr + 1, 2))
    perim = np.concatenate([[0.0], np.cumsum([math.hypot(ring[(k + 1) % nr][0] - ring[k][0], ring[(k + 1) % nr][1] - ring[k][1])
                                              for k in range(nr)])])
    uo = rng.uniform(0, 1, 2)
    scoop = rng.uniform(0.004, 0.011, (nrow, 4))
    ridge = rng.uniform(-0.0015, 0.0025, (nrow, 4))
    wane = rng.uniform(0.0, 0.005, (nrow, 4))
    for i, z in enumerate(zs):
        tz = z / length
        off = np.array([lean[0] * tz + bow[0] * math.sin(math.pi * tz), lean[1] * tz + bow[1] * math.sin(math.pi * tz)])
        for k in range(nr + 1):
            x, y, side, ci = ring[k % nr]
            p = np.array([x, y])
            if side >= 0:
                d = -scoop[i, side] * (1.0 if kind[i] == 1 else 0.0) + (ridge[i, side] if kind[i] == 0 else 0.0)
                d *= math.sin(math.pi * ci / (n_mid + 1)) ** 0.5
                p = p + side_n[side] * d
            else:
                bis = side_n[ci] + side_n[(ci - 1) % 4]
                p = p - bis / np.linalg.norm(bis) * wane[i, ci]
            zz = z
            if i == 0:
                zz = tilt0[0] * p[0] + tilt0[1] * p[1] + rng.uniform(-0.004, 0.004)
            elif i == nrow - 1:
                zz = length + tilt1[0] * p[0] + tilt1[1] * p[1] + rng.uniform(-0.005, 0.005)
            P[i, k] = np.asarray(p0, float) + e1 * (p[0] + off[0]) + e2 * (p[1] + off[1]) + e3 * zz
            UV[i, k] = (uo[0] + perim[k] / TIMBER_UV, uo[1] * 0.1 + z / TIMBER_UV_V)
    m.grid(P, UV, mat, flip=True, smooth=False)
    for end in (0, nrow - 1):
        rw = P[end, :nr]
        loc = np.stack([[r[0] for r in ring], [r[1] for r in ring]], 1)
        m.fan(rw.mean(0), rw, (uo[0], uo[1]), loc / TIMBER_UV + uo, mat, flip=(end == 0), smooth=False)
    m.orient_closed(t_start)
    return len(m.tris) - t_start


def pole(m, rng, pts, r0, r1, mat=1, sides=6):
    """Rough lagging pole along a polyline: tapering, knobbly, capped."""
    t0 = len(m.tris)
    pts = np.asarray(pts, float)
    n = len(pts)
    radii = np.linspace(r0, r1, n) * (1.0 + rng.uniform(-0.08, 0.08, n))
    bumps = rng.uniform(-0.12, 0.12, (n, sides))
    tube(m, pts, radii, sides, mat=mat, uv_tile=TIMBER_UV, uv_off=tuple(rng.uniform(0, 1, 2)), cap_start=True, cap_end=True,
         jitter=lambda i, j: bumps[i, j])
    m.orient_closed(t0)


def lump(m, rng, centre, radii, mat, uvfn, n_lat=5, n_lon=8, rough=0.22):
    """Broken clay lump or stone: a squashed, dented sphere. uvfn(points (k,3), unit dirs (k,3)) -> (k,2)."""
    t0 = len(m.tris)
    c = np.asarray(centre, float)
    R = np.asarray(radii, float)
    lat = np.linspace(-math.pi / 2, math.pi / 2, n_lat + 2)[1:-1]
    lon = np.linspace(0, 2 * math.pi, n_lon + 1)
    ph = rng.uniform(0, 6.28, 4)
    D = np.zeros((len(lat), n_lon + 1, 3))
    for i, a in enumerate(lat):
        for j, b in enumerate(lon):
            D[i, j] = (math.cos(a) * math.cos(b), math.cos(a) * math.sin(b), math.sin(a))
    noise = 1.0 + rough * (0.6 * np.sin(2 * D[..., 0] * 3 + ph[0]) * np.sin(3 * D[..., 1] * 2 + ph[1])
                           + 0.4 * np.sin(4 * D[..., 2] * 2 + ph[2]))
    noise[:, -1] = noise[:, 0]
    P = c + D * R * noise[..., None]
    UV = uvfn(P.reshape(-1, 3), D.reshape(-1, 3)).reshape(len(lat), n_lon + 1, 2)
    m.grid(P, UV, mat)
    for end, sgn in ((0, -1.0), (len(lat) - 1, 1.0)):
        pole_p = c + np.array([0, 0, sgn]) * R * (1.0 + rng.uniform(-0.1, 0.05))
        m.fan(pole_p, P[end, :-1], uvfn(pole_p[None], np.array([[0, 0, sgn]]))[0], UV[end, :-1], mat)
    m.orient_closed(t0)


# ----------------------------------------------------------------------------------------------
# arch_frame: a hand-dug, timber-propped passage through the double wall
# ----------------------------------------------------------------------------------------------
ARCH_W, ARCH_H, ARCH_D = 1.20, 2.30, 0.96
EARTH_TILE_U, EARTH_TILE_V = 1.5, 1.5      # cellar_earth covers 1.5 x 1.5 m, as on the walls and in the game
CLEAR_HALF_W = 0.475                        # 0.95 m walking width
CLEAR_H = 2.17
POST_X, POST_W, POST_D = 0.556, 0.098, 0.110
HEADER_Z0, HEADER_H, HEADER_D, HEADER_L = 2.20, 0.085, 0.120, 1.40
CORNER_JITTER = 0.012                       # hewn arris wander; posts and headers keep the clearance with it
ANNEX_X_EAST = 0.795                        # the annex's east wall (wall_e liner) stands at x 0.80
ROOM_X_EAST = 0.72                          # room_a's south-east corner cove starts curving out at x 0.48
ROOM_Y_MAX = 1.45                           # collar points never ride further into the room than this
FLOOR_LIFT = 0.0015                         # passage floor height over the cellar floor plane
ROOM_FLOOR_Z = 0.016                        # room_a's floor stands this high (its 1.6 cm shell margin)
ROOM_FLOOR_EDGE = 0.976                     # arch-frame y where room_a's floor ends in the opening
FLOOR_TILE = 1.5                            # cellar_floor repeat in metres
ROOM_WALL_REACH, ROOM_WALL_REACH_SIDE = 0.12, 0.20                      # the room collar ends where room_a's wall stands this far behind the rim
ANNEX_Z_TOP, ROOM_Z_TOP = 2.74, 2.60       # cellar ceilings at 2.82 (y 0.42 world)
ROOM_DX, ROOM_DY = 4.88, 0.96               # arch frame -> room_a frame: (x + 4.88, y - 0.96, z)


def arap_uv(Q, UV0, tile, iters=60):
    """As-rigid-as-possible UVs for a grid sheet: every triangle's UV shape is pulled toward its own 3D shape at one
    repeat per `tile` metres (local step: best rotation per triangle; global step: one fixed cotangent-weighted
    least-squares solve). Same triangles as MeshBuilder.grid. The result is turned and moved back onto UV0, so the
    texture keeps its orientation and placement; seams stay where the grid's edges are."""
    na, nb = Q.shape[:2]
    n = na * nb
    P = np.asarray(Q, float).reshape(-1, 3)
    U0 = np.asarray(UV0, float).reshape(-1, 2)
    idx = np.arange(n).reshape(na, nb)
    a, b, c, d = idx[:-1, :-1].ravel(), idx[1:, :-1].ravel(), idx[1:, 1:].ravel(), idx[:-1, 1:].ravel()
    T = np.concatenate([np.stack([a, b, c], 1), np.stack([a, c, d], 1)])
    p0, p1, p2 = P[T[:, 0]], P[T[:, 1]], P[T[:, 2]]
    e1, e2 = p1 - p0, p2 - p0
    l1 = np.linalg.norm(e1, axis=1)
    cr = np.linalg.norm(np.cross(e1, e2), axis=1)
    ok = (l1 > 1e-7) & (cr > 1e-10)
    T, e2, l1, cr, e1 = T[ok], e2[ok], l1[ok], cr[ok], e1[ok]
    X = np.zeros((len(T), 3, 2))
    X[:, 1, 0] = l1
    X[:, 2, 0] = (e1 * e2).sum(1) / l1
    X[:, 2, 1] = cr / l1
    X /= tile
    edges = [(0, 1, 2), (1, 2, 0), (2, 0, 1)]     # (i, j, opposite k)
    W = np.zeros((len(T), 3))
    for e_, (i, j, k) in enumerate(edges):
        u_, v_ = X[:, i] - X[:, k], X[:, j] - X[:, k]
        cot = (u_ * v_).sum(1) / np.maximum(np.abs(u_[:, 0] * v_[:, 1] - u_[:, 1] * v_[:, 0]), 1e-12)
        W[:, e_] = np.clip(0.5 * cot, 1e-3, 5.0)
    Lm = np.zeros((n, n))
    for e_, (i, j, _k) in enumerate(edges):
        vi, vj, w = T[:, i], T[:, j], W[:, e_]
        np.add.at(Lm, (vi, vi), w)
        np.add.at(Lm, (vj, vj), w)
        np.add.at(Lm, (vi, vj), -w)
        np.add.at(Lm, (vj, vi), -w)
    lam = 1e-7 * float(np.mean(np.diag(Lm)))
    Lm[np.diag_indices(n)] += lam
    Linv = np.linalg.inv(Lm)
    U = U0.copy()
    for _ in range(iters):
        S = np.zeros((len(T), 2, 2))
        for e_, (i, j, _k) in enumerate(edges):
            du = U[T[:, j]] - U[T[:, i]]
            dx = X[:, j] - X[:, i]
            S += W[:, e_, None, None] * du[:, :, None] * dx[:, None, :]
        Uu, _sv, Vt = np.linalg.svd(S)
        flip = np.linalg.det(Uu @ Vt) < 0
        Uu[flip, :, 1] *= -1
        R = Uu @ Vt
        rhs = lam * U0
        for e_, (i, j, _k) in enumerate(edges):
            r = W[:, e_, None] * np.einsum("tab,tb->ta", R, X[:, j] - X[:, i])
            np.add.at(rhs, T[:, j], r)
            np.add.at(rhs, T[:, i], -r)
        U = Linv @ rhs
    def band(Uk):
        D = np.stack([Uk[T[:, 1]] - Uk[T[:, 0]], Uk[T[:, 2]] - Uk[T[:, 0]]], 2)        # (t, 2, 2) uv edge columns
        E = np.stack([X[:, 1] - X[:, 0], X[:, 2] - X[:, 0]], 2) * tile                # metres in the triangle's plane
        det = np.linalg.det(D)
        okk = np.abs(det) > 1e-14
        J = np.einsum("tij,tjk->tik", E[okk], np.linalg.inv(D[okk]))
        sv = np.linalg.svd(J, compute_uv=False)
        ar = (cr[okk]) / 2
        good = (sv[:, 0] <= tile * 1.15) & (sv[:, 1] >= tile * 0.85) & (det[okk] * np.sign(np.median(det[okk])) > 0)
        return float(ar[good].sum() / ar.sum()), int((det[okk] * np.sign(np.median(det[okk])) <= 0).sum())
    log("arap_uv %dx%d: share within 15%% %.3f (flipped %d) -> %.3f (flipped %d)" % ((na, nb) + band(U0) + band(U)))
    mu, mu0 = U.mean(0), U0.mean(0)
    Hm = (U - mu).T @ (U0 - mu0)
    Wm, _s, Zt = np.linalg.svd(Hm)
    Rot = Wm @ Zt
    if np.linalg.det(Rot) < 0:
        Wm[:, 1] *= -1
        Rot = Wm @ Zt
    return ((U - mu) @ Rot + mu0).reshape(na, nb, 2)


def build_arch_frame(room_surface):
    """room_surface(x, z) -> arch-frame y of room_a's south wall surface at (x, z), or None inside the hole.
    Returns (mesh, info). Material 0 = cellar_earth, 1 = cellar_timber."""
    rng = np.random.default_rng(60114)
    m = Mesh()
    hw, H = ARCH_W / 2, ARCH_H
    info = {}

    # ---- the opening's edge path, from below the floor up the west reveal, across the soffit and down the east one
    pts, nin, s = u_path(ARCH_W, H + 0.03, 0.10, 0.04)
    pts[:, 1] -= 0.03
    ns = len(pts)
    nout = -nin

    # where room_a's dug rim stands along the edge (arch-frame y); the passage lining runs out to it
    rim = np.full(ns, ARCH_D)
    for i in range(ns):
        q = pts[i] + nout[i] * 0.03
        y_hit = room_surface(q[0], max(q[1], 0.05))
        if y_hit is not None:
            rim[i] = max(ARCH_D, y_hit)
    rim = np.convolve(np.pad(rim, 3, mode="edge"), np.ones(7) / 7, "valid")
    info["room_rim_y"] = [float(rim.min()), float(rim.max())]
    log("arch_frame: room_a rim along the edge at y %.3f .. %.3f" % (rim.min(), rim.max()))

    f_lin = noise3(rng, 10, 0.08, 0.45)
    f_lin2 = noise3(rng, 8, 0.03, 0.09)

    # ---- earth lining of the reveals and the soffit (packed clay between and behind the lagging), full depth
    nq = 18
    t_lin = len(m.tris)
    L = np.zeros((ns, nq + 1, 3))
    LUV = np.zeros((ns, nq + 1, 2))
    for i in range(ns):
        y0, y1 = -0.005, rim[i] + 0.01
        # past the room face the flared row ends where room_a's shell stands at its own x (the east reveal runs beside
        # the south-east cove, which curves back toward the room there)
        q_end = np.array([[pts[i, 0], y1, pts[i, 1]]])
        d_end = 0.007 + 0.019 * np.clip(0.5 + 0.5 * (0.7 * f_lin(q_end)[0] + 0.3 * f_lin2(q_end)[0]), 0, 1) - 0.07
        ys_ = room_surface(pts[i, 0] + nin[i, 0] * d_end, max(pts[i, 1] + nin[i, 1] * d_end, 0.05))
        if ys_ is not None:
            y1 = min(y1, max(ARCH_D + 0.03, ys_ - 0.008))
        for j in range(nq + 1):
            y = y0 + (y1 - y0) * j / nq
            pr = np.array([[pts[i, 0], y, pts[i, 1]]])
            d = 0.007 + 0.019 * np.clip(0.5 + 0.5 * (0.7 * f_lin(pr)[0] + 0.3 * f_lin2(pr)[0]), 0, 1)
            # past the room face the clay flares out behind room_a's dug rim, so no slit opens between the two
            d -= 0.07 * smoothstep(ARCH_D + 0.005, ARCH_D + 0.05, y)
            L[i, j] = (pts[i, 0] + nin[i, 0] * d, y, pts[i, 1] + nin[i, 1] * d)
    # UVs at world scale on the lining itself: u = arc length along each row through the wall (the flare behind the room
    # rim included), v = arc length along the opening's edge, one repeat per 1.5 m both ways
    du = np.concatenate([np.zeros((ns, 1)), np.cumsum(np.linalg.norm(np.diff(L, axis=1), axis=-1), axis=1)], 1)
    dv = np.concatenate([np.zeros((1, nq + 1)), np.cumsum(np.linalg.norm(np.diff(L, axis=0), axis=-1), axis=0)], 0)
    LUV[..., 0] = (du + L[:, :1, 1]) / EARTH_TILE_U
    LUV[..., 1] = dv / EARTH_TILE_V
    # an as-rigid-as-possible solve removes what the arc-length start leaves where the rows bend (corners, the flare)
    LUV = arap_uv(L, LUV, EARTH_TILE_U)
    m.grid(L, LUV, 0)
    ok = m.orient_open(t_lin, lambda c: np.stack([-c[:, 0], np.zeros(len(c)), 1.2 - c[:, 2]], 1))
    info["lining_tris"] = len(m.tris) - t_lin
    info["lining_facing"] = ok

    # ---- timber first (its own random stream), so the clay collars and the rocks can keep off it
    trng = np.random.default_rng(60115)
    t_tim = len(m.tris)
    timber = []       # (first tri, end tri) of every post, header and pole
    posts = {}        # (face, side) -> (first tri, end tri)
    y_room_front = float(np.median(rim[(pts[:, 1] > 0.3) & (pts[:, 1] < 2.0)])) + 0.015
    # the sets stand 4-5 cm inside each face
    sets = {"annex": 0.045 + POST_D / 2, "room": min(y_room_front, ARCH_D + 0.12) - 0.045 - POST_D / 2}
    info["post_set_y"] = {k: round(v, 4) for k, v in sets.items()}
    for face, yc in sets.items():
        for xs in (-1, 1):
            cx = xs * POST_X + trng.uniform(0.0, 0.004) * xs
            ph = HEADER_Z0 + 0.03
            tb0 = len(m.tris)
            hewn_beam(m, trng, (cx, yc + trng.uniform(-0.008, 0.008), -0.03), (0, 0, 1), ph, POST_W * trng.uniform(0.95, 1.05),
                      POST_D * trng.uniform(0.92, 1.08), (1, 0, 0),
                      lean=(xs * trng.uniform(0.004, 0.016), trng.uniform(-0.018, 0.018)), bow=(xs * trng.uniform(0.0, 0.008), trng.uniform(-0.012, 0.012)),
                      tilt1=(trng.uniform(-0.25, 0.25), trng.uniform(-0.2, 0.2)))
            timber.append((tb0, len(m.tris)))
            posts[(face, xs)] = (tb0, len(m.tris))
        z_c = HEADER_Z0 + HEADER_H / 2 + trng.uniform(0.0, 0.006)
        tb0 = len(m.tris)
        hewn_beam(m, trng, (-HEADER_L / 2 + trng.uniform(-0.05, 0.0), yc + trng.uniform(-0.010, 0.010), z_c), (1, 0, 0),
                  HEADER_L + trng.uniform(-0.04, 0.04), HEADER_D, HEADER_H, (0, 1, 0),
                  lean=(trng.uniform(-0.012, 0.012), trng.uniform(0.0, 0.010)), bow=(trng.uniform(-0.008, 0.008), 0.006),
                  tilt0=(trng.uniform(-0.6, 0.6), trng.uniform(-0.4, 0.4)), tilt1=(trng.uniform(-0.6, 0.6), trng.uniform(-0.4, 0.4)))
        timber.append((tb0, len(m.tris)))
    n_posts = len(m.tris) - t_tim
    # side lagging: spaced poles along the passage between the two sets, their ends buried in the posts (the poles
    # stand in the posts' line, so no end shows in front of a post or past it into room_a)
    t_lag = len(m.tris)
    y_lag0, y_lag1 = sets["annex"] - 0.025, sets["room"] + 0.025
    for xs in (-1, 1):
        z = trng.uniform(0.10, 0.16)
        while z < 2.08:
            r = trng.uniform(0.024, 0.032)
            cx = xs * (hw - 0.033)
            ys_ = np.linspace(y_lag0, y_lag1, 9)
            sag = trng.uniform(-0.012, 0.012)
            P = np.stack([np.full(9, cx) + xs * trng.uniform(-0.004, 0.003, 9) * 0.5,
                          ys_, z + sag * np.sin(np.linspace(0, math.pi, 9)) + trng.uniform(-0.004, 0.004, 9)], 1)
            tb0 = len(m.tris)
            pole(m, trng, P, r, r * trng.uniform(0.8, 0.95))
            timber.append((tb0, len(m.tris)))
            z += trng.uniform(0.19, 0.27)
    # soffit lagging: poles along the passage under the packed earth ceiling, from header to header
    x = -0.47 + trng.uniform(0.0, 0.03)
    while x < 0.48:
        r = trng.uniform(0.021, 0.027)
        ys_ = np.linspace(sets["annex"] - 0.035, sets["room"] + 0.035, 9)
        P = np.stack([x + trng.uniform(-0.006, 0.006, 9), ys_, np.full(9, H - r - 0.006) + trng.uniform(-0.003, 0.002, 9)
                      - trng.uniform(0.0, 0.008) * np.sin(np.linspace(0, math.pi, 9))], 1)
        tb0 = len(m.tris)
        pole(m, trng, P, r, r * trng.uniform(0.85, 0.97))
        timber.append((tb0, len(m.tris)))
        x += trng.uniform(0.12, 0.16)
    info["timber_tris"] = n_posts
    info["lagging_tris"] = len(m.tris) - t_lag

    # timber occupancy for the collars: posts in 2 cm height slices (they lean and bow), headers and poles as boxes
    Vt = np.asarray(m.v, float)
    tim_boxes = []     # (lo, hi) world boxes, 4 mm proud
    for (a_, b_) in timber:
        vi = np.unique(np.asarray(m.tris[a_:b_], int).ravel())
        Q = Vt[vi]
        if (Q[:, 2].max() - Q[:, 2].min()) > 1.0:
            for z0_ in np.arange(-0.04, 2.30, 0.02):
                sel = (Q[:, 2] >= z0_ - 0.02) & (Q[:, 2] <= z0_ + 0.04)
                if sel.any():
                    tim_boxes.append((Q[sel].min(0) - 0.004, Q[sel].max(0) + 0.004))
        else:
            tim_boxes.append((Q.min(0) - 0.004, Q.max(0) + 0.004))
    tim_lo = np.array([b_[0] for b_ in tim_boxes])
    tim_hi = np.array([b_[1] for b_ in tim_boxes])

    def in_timber(q):
        q = np.atleast_2d(q)
        return bool(np.any(np.all((q[:, None, :] >= tim_lo[None]) & (q[:, None, :] <= tim_hi[None]), axis=2)))

    # ---- collars: a broken clay rim around the opening on both faces
    rocks = []        # (first tri, end tri, centre, half extents) of every clod and stone, checked against the timber below

    def rock(centre, radii, mat, uvfn, **kw):
        if 0.38 < abs(centre[0]) < 0.86 and centre[2] < 2.45:
            # beside a post or a header end: a lump there bulges over the post's edge or pokes out at its foot
            return
        if centre[1] > ARCH_D - 0.05 and centre[0] > 0.56:
            # room face, east: room_a's south-east cove stands right beside the post there; a clod in that gap reads
            # as a jumble at the post's foot
            return
        t0, v0 = len(m.tris), len(m.v)
        lump(m, rng, centre, radii, mat, uvfn, **kw)
        ext = np.asarray(radii, float) * (1.0 + kw.get("rough", 0.22)) * 1.1
        c = np.asarray(centre, float)
        k = int(np.argmin(np.hypot(pts[:, 0] - c[0], pts[:, 1] - c[2])))
        push = np.array([nout[k, 0], 0.0, nout[k, 1]])      # away from the opening, over the wall
        rocks.append((t0, len(m.tris), v0, len(m.v), c, ext, push))

    def collar(face):
        sign = -1.0 if face == "annex" else 1.0            # direction from the wall into the room it faces
        x_east = ANNEX_X_EAST if face == "annex" else ROOM_X_EAST
        x_west = -1.05
        z_top = ANNEX_Z_TOP if face == "annex" else ROOM_Z_TOP
        f_w = noise3(rng, 6, 0.25, 1.2)
        f_p = noise3(rng, 6, 0.3, 1.4)
        f_b = noise3(rng, 10, 0.05, 0.22)
        width = 0.31 + 0.07 * np.clip(1.6 * f_w(np.stack([pts[:, 0], np.full(ns, sign), pts[:, 1]], 1)), -1, 1)
        for _ in range(9):     # bites and bulges in the outer edge
            sc = rng.uniform(0.0, s[-1])
            width += rng.choice([-1, 1]) * rng.uniform(0.03, 0.08) * np.exp(-((s - sc) / rng.uniform(0.06, 0.16)) ** 2)
        width = np.clip(width, 0.20, 0.42)
        reach_hit = np.zeros(ns, bool)
        for i in range(ns):      # stay off the side walls and the ceiling
            lim = 1e9
            if face == "room":
                # stay on the part of room_a's wall that stands near the face plane: where the shell turns into its
                # ceiling cove or the south-east corner cove it runs away from the frame, and a collar laid along it
                # becomes a plate under the ceiling
                for d_try in np.arange(0.04, 0.44, 0.01):
                    q = pts[i] + nout[i] * d_try
                    y_s = room_surface(q[0], max(q[1], 0.05))
                    reach = ROOM_WALL_REACH if nout[i, 1] > 0.5 else ROOM_WALL_REACH_SIDE
                    if y_s is None or y_s > rim[i] + reach:
                        lim = min(lim, d_try - 0.01)
                        reach_hit[i] = True
                        break
            if nout[i, 0] > 1e-3:
                lim = min(lim, (x_east - pts[i, 0]) / nout[i, 0])
            if nout[i, 0] < -1e-3:
                lim = min(lim, (pts[i, 0] - x_west) / -nout[i, 0])
            if nout[i, 1] > 1e-3:
                lim = min(lim, (z_top - pts[i, 1]) / nout[i, 1])
            width[i] = max(0.03, min(width[i], lim))
        if face == "room":
            # where the shell's turn cut the collar the edge would run as one straight line: bite it back unevenly
            jr = np.random.default_rng(31337)
            jag = np.zeros(ns)
            for _ in range(5):
                jag += jr.uniform(0.4, 1.0) * np.sin(2 * math.pi * s / jr.uniform(0.12, 0.45) + jr.uniform(0, 6.28))
            jag = 0.022 + 0.018 * np.clip(jag / 2.5, -1, 1)
            width = np.where(reach_hit, np.maximum(0.03, width - jag), width)
            info["collar_room_cut_by_shell"] = int(reach_hit.sum())
        proud = 0.075 + 0.025 * np.clip(1.5 * f_p(np.stack([pts[:, 0], np.full(ns, 2 * sign), pts[:, 1]], 1)), -1, 1)
        proud *= 0.55 + 0.45 * smoothstep(-0.03, 0.35, pts[:, 1])
        # along the jambs the clay stays low (2-4 cm), so it does not bulge over the posts' outer edges; full height
        # only over the header
        proud *= 0.45 + 0.55 * smoothstep(1.95, 2.25, pts[:, 1])
        if face == "room":
            # where the shell turns away the collar runs out low, so its crest casts no dark band onto the cove
            proud = np.where(np.convolve(reach_hit.astype(float), np.ones(5) / 5, "same") > 0, proud * 0.25, proud)
        # ragged inner edge: the clay rolls 3..10 cm into the opening, over the edges of the timber set
        f_in = noise3(rng, 8, 0.12, 0.6)
        roll = 0.065 + 0.035 * np.clip(1.6 * f_in(np.stack([pts[:, 0], np.full(ns, 3 * sign), pts[:, 1]], 1)), -1, 1)
        for _ in range(6):
            sc = rng.uniform(0.0, s[-1])
            roll += rng.uniform(0.015, 0.03) * np.exp(-((s - sc) / rng.uniform(0.05, 0.12)) ** 2)
        side = np.abs(pts[:, 0]) > hw - 0.02
        if face == "room":
            # room_a's rim follows its south-east corner cove and stands up to 7 cm inside the opening line on the
            # east reveal; the roll there reaches the clearance limit so it laps over that rim
            roll = np.where(side & (pts[:, 0] > 0), 0.103, roll)
        roll = np.where(side, np.minimum(roll, hw - 0.497), np.minimum(roll, H - 2.205))

        def surf(x, z, i):
            if face == "annex":
                return 0.0
            y = room_surface(x, max(z, 0.05))
            return rim[i] if y is None else min(y, ROOM_Y_MAX)

        # the clay's inner edge tucks 9 cm into the wall; where a post or header stands there, the tuck gets
        # shallower (down to 4.5 cm) and otherwise the edge steps out over the wall until it clears the timber, so
        # the clay packs against the timber's outer side instead of cutting through it
        # over the soffit the clay laps at most 3 cm down over the header's top, so the header still reads
        top = nout[:, 1] > 0.7
        roll = np.where(top, np.minimum(roll, 0.03), roll)
        e_in = -roll.copy()             # inner edge offset along nout (negative: into the opening)
        depth = np.full(ns, 0.09)
        n_step = 0

        def edge_clear(i, e, dp):
            fy = 0.0 if face == "annex" else rim[i]
            q = pts[i] + nout[i] * e
            ys_ = np.linspace(fy + sign * 0.01, fy - sign * dp, 6)
            return not in_timber(np.stack([np.full(6, q[0]), ys_, np.full(6, q[1])], 1))
        if face == "room":
            # on the side reveals the tuck reaches back to the room post's face, so its back edge is one straight line
            # beside the post however far room_a's rim stands back
            for i in range(ns):
                if abs(nout[i, 0]) < 0.7:
                    continue
                a_, b_ = posts[("room", 1 if pts[i, 0] > 0 else -1)]
                vi = np.unique(np.asarray(m.tris[a_:b_], int).ravel())
                Q = Vt[vi]
                near = np.abs(Q[:, 2] - pts[i, 1]) < 0.04
                y_back = (Q[near, 1].max() if near.any() else Q[:, 1].max()) + 0.009
                depth[i] = float(np.clip(rim[i] - y_back, 0.015, 0.12))
        def post_inner_e(i):
            """Edge offset at the inner face line of this face's post beside point i (side reveals only)."""
            a_, b_ = posts[(face, 1 if pts[i, 0] > 0 else -1)]
            vi = np.unique(np.asarray(m.tris[a_:b_], int).ravel())
            Q = Vt[vi]
            near = np.abs(Q[:, 2] - pts[i, 1]) < 0.04
            return float(np.abs(Q[near, 0] if near.any() else Q[:, 0]).min()) - 0.004 - abs(pts[i, 0])

        side_pt = np.abs(nout[:, 0]) > 0.7
        if face == "annex":
            # the annex clay never wraps round the post's inner face into the passage: wherever the clay edge would
            # stand in front of a post it starts its search at the post's inner face, so it ends on the outer side
            for i in range(ns):
                if side_pt[i] and pts[i, 1] < HEADER_Z0 + 0.05 and e_in[i] > post_inner_e(i) - 0.03:
                    e_in[i] = max(e_in[i], post_inner_e(i))
        for i in range(ns):
            if edge_clear(i, e_in[i], depth[i]):
                continue
            n_step += 1
            # annex: never shallower than the post's front (4.5 cm), or the clay would lie on the post's face; room: the
            # collar must cover room_a's rim, so there it may lap in front of the post's room face
            for dp in np.arange(0.084, 0.0449 if (face == "annex" and not top[i]) else 0.0149, -0.006):
                if edge_clear(i, e_in[i], dp):
                    depth[i] = dp
                    break
            else:
                e_from = max(e_in[i], post_inner_e(i)) if side_pt[i] else e_in[i]
                for e in np.arange(e_from + 0.003, 0.09, 0.003):
                    if edge_clear(i, e, 0.09):
                        e_in[i] = e
                        break
        # smooth the stepped edge along the opening so it does not zigzag (never back into the timber: max filter)
        e_s = np.convolve(np.pad(e_in, 4, mode="edge"), np.ones(9) / 9, "valid")
        e_in = np.maximum(e_in, e_s)
        info["collar_%s_edge_moved_off_timber" % face] = n_step
        o0 = np.maximum(0.015, e_in + 0.012)
        width = np.where((e_in > -roll + 1e-9) & ~reach_hit, np.maximum(width, o0 + 0.05), np.maximum(width, o0 + 0.01))
        # rows: (offset along the outward normal, profile) ; t >= 0 runs over the wall
        inner = [(1.0, "in"), (1.0, "face"), (0.45, "lip")]
        nt = 10
        outer = [(0.015 + (w_t ** 1.25) * 1.0, "out", w_t) for w_t in np.linspace(0.0, 1.0, nt)]
        nrows = len(inner) + len(outer)
        P = np.zeros((ns, nrows, 3))
        for i in range(ns):
            face_y = 0.0 if face == "annex" else rim[i]
            rr = 0
            for frac_in, kind in inner:
                if kind == "lip":
                    xz = pts[i] + nout[i] * (e_in[i] + 0.55 * (o0[i] - e_in[i]))
                else:
                    xz = pts[i] + nout[i] * e_in[i]
                if kind == "in":
                    y = face_y - sign * depth[i]
                elif kind == "face":
                    y = face_y + sign * 0.01
                else:
                    y = face_y + sign * proud[i] * 0.85
                P[i, rr] = (xz[0], y, xz[1])
                rr += 1
            for off, kind, t in outer:
                d_out = o0[i] + (width[i] - o0[i]) * (t ** 1.15)
                xz = pts[i] + nout[i] * d_out
                bump = 0.011 * f_b(np.array([[xz[0], sign, xz[1]]]))[0] * math.sin(math.pi * min(1.0, t * 1.1))
                hgt = proud[i] * (1.0 - smoothstep(0.05, 1.0, t)) ** 1.3 + bump - 0.007 * smoothstep(0.75, 1.0, t)
                if t >= 0.999:
                    hgt = -0.008
                if face == "room" and reach_hit[i] and t >= 0.85:
                    hgt = min(hgt, -0.006 - 0.10 * (t - 0.85))
                P[i, rr] = (xz[0], surf(xz[0], xz[1], i) + sign * hgt, xz[1])
                rr += 1
        info["collar_%s_verts_in_timber" % face] = int(sum(in_timber(P[i, r_]) for i in range(ns) for r_ in range(nrows)))
        # UVs: unroll each row strip onto the wall plane around the crest row
        UV = np.zeros((ns, nrows, 2))
        crest = len(inner)
        for i in range(ns):
            seg = np.linalg.norm(np.diff(P[i], axis=0), axis=1)
            arc = np.concatenate([[0.0], np.cumsum(seg)])
            arc = arc - arc[crest]
            base = pts[i] + nout[i] * o0[i]      # the first outer row (the crest) stands o0 out over the wall
            q = base[None, :] + nout[i][None, :] * arc[:, None]
            UV[i, :, 0] = q[:, 0] / EARTH_TILE_U + (0.37 if face == "room" else 0.0)
            UV[i, :, 1] = q[:, 1] / EARTH_TILE_V
        # the unroll is exact across the rim; along it the rows bend in and out with room_a's rim and the proud
        # crest. A strip folded round the U-shaped opening cannot lie flat in one piece, so the collar gets three UV
        # islands, each solved as rigidly as possible: the reveal strip (rows 0-1), the step up to the crest's front
        # lip (rows 1-2) and the crest with its outer band (rows 2-end). The seams run along the reveal's corner and
        # the lip, both creases in the clay.
        t_c = len(m.tris)
        for r0, r1 in ((0, 1), (1, 2), (2, nrows - 1)):
            m.grid(P[:, r0:r1 + 1], arap_uv(P[:, r0:r1 + 1], UV[:, r0:r1 + 1], EARTH_TILE_U), 0)
        frac = m.orient_open(t_c, lambda c: np.tile(np.array([0.0, sign, 0.0]), (len(c), 1)))
        info["collar_%s_tris" % face] = len(m.tris) - t_c
        info["collar_%s_width" % face] = [float(width.min()), float(width.max())]
        info["collar_%s_proud" % face] = [float(proud.min()), float(proud.max())]
        info["collar_%s_facing" % face] = frac

        # broken clay lumps on the outer band and at the foot, a few stones
        def earth_uv(Pk, Dk):
            return np.stack([Pk[:, 0] / EARTH_TILE_U + 0.21 * sign, (Pk[:, 2] + 0.5 * Pk[:, 1] * sign) / EARTH_TILE_V], 1)

        n_l = 0
        for _ in range(12):     # clods on the rolled edge, lapping over the timber
            i = int(rng.integers(0, ns))
            xz = pts[i] + nout[i] * rng.uniform(-0.03, 0.03)
            r = rng.uniform(0.03, 0.055)
            if (abs(xz[0]) - r < 0.50 and xz[1] < 2.2) or xz[1] - r < 2.20 and abs(xz[0]) < 0.50 or xz[1] < 0.15:
                continue
            y = (0.0 if face == "annex" else rim[i]) + sign * rng.uniform(0.0, 0.04)
            rock((xz[0], y, xz[1]), (r * rng.uniform(0.9, 1.4), r * 0.8, r * rng.uniform(0.8, 1.2)), 0, earth_uv)
            n_l += 1
        for _ in range(16):
            i = int(rng.integers(0, ns))
            t = rng.uniform(0.45, 0.95)
            xz = pts[i] + nout[i] * (0.015 + (width[i] - 0.015) * t)
            r = rng.uniform(0.025, 0.06)
            if (abs(xz[0]) < 0.66 and xz[1] < 2.36) or xz[0] + 1.6 * r > x_east or xz[1] + 1.2 * r > z_top:
                continue
            y = surf(xz[0], xz[1], i) + sign * r * 0.25
            rock((xz[0], y, xz[1]), (r * rng.uniform(1.0, 1.5), r * 0.7, r * rng.uniform(0.7, 1.1)), 0, earth_uv)
            n_l += 1
        for _ in range(7):     # spill at the foot, beside (never inside) the opening
            x = rng.choice([-1, 1]) * rng.uniform(0.66, 0.92 if face == "annex" else 0.72)
            r = rng.uniform(0.03, 0.065)
            x = min(x, x_east - 0.01 - 1.6 * 1.25 * r)     # x radius up to 1.6 r, dents add up to a quarter
            foot = 0.0 if face == "annex" else (room_surface(x, 0.12) or ARCH_D + 0.02)
            yf = foot + sign * rng.uniform(0.03, 0.16)
            zf = 0.01 if face == "annex" else 0.016
            rock((x, yf, zf + r * 0.25), (r * rng.uniform(1.0, 1.6), r * rng.uniform(0.9, 1.3), r * 0.75), 0, earth_uv)
            n_l += 1
        n_s = 0
        for _ in range(5):
            i = int(rng.integers(0, ns))
            t = rng.uniform(0.2, 0.7)
            xz = pts[i] + nout[i] * (0.015 + (width[i] - 0.015) * t)
            if abs(xz[0]) < 0.64 and xz[1] < 2.34:
                continue
            r = rng.uniform(0.022, 0.04)
            swatches = [(u, v, B.STONE_SWATCH_R) for (u, v, _) in B.STONE_SWATCHES]
            sw = swatches[int(rng.integers(0, len(swatches)))]
            y = surf(xz[0], xz[1], i) + sign * (proud[i] * 0.5)

            def stone_uv(Pk, Dk, sw=sw):
                return np.stack([sw[0] + Dk[:, 0] * 0.55 * (sw[2] / EARTH_TILE_U), sw[1] + Dk[:, 2] * 0.55 * (sw[2] / EARTH_TILE_V)], 1)
            rock((xz[0], y, xz[1]), (r * 1.2, r * 0.8, r), 0, stone_uv, rough=0.12)
            n_s += 1
        info["collar_%s_lumps" % face] = n_l
        info["collar_%s_stones" % face] = n_s

    collar("annex")
    collar("room")

    # ---- no clod or stone may cut into a timber piece: drop every rock whose box meets a post, header or pole box
    V = np.asarray(m.v, float)
    boxes = []
    for (a_, b_) in timber:
        vi = np.unique(np.asarray(m.tris[a_:b_], int).ravel())
        boxes.append((V[vi].min(0) - 0.012, V[vi].max(0) + 0.012))
    drop = np.zeros(len(m.tris), bool)
    n_drop = 0
    n_moved = 0

    def meets(c_, e_):
        return any(np.all(c_ - e_ <= bh) and np.all(c_ + e_ >= bl) for bl, bh in boxes)
    for (a_, b_, va, vb, c_, e_, push) in rocks:
        if not meets(c_, e_):
            continue
        # slide it out over the wall face, at most 8 cm; drop it when it still meets timber there
        for step in np.arange(0.01, 0.121, 0.01):
            if not meets(c_ + push * step, e_):
                for vk in range(va, vb):
                    m.v[vk] = (np.asarray(m.v[vk]) + push * step).tolist()
                n_moved += 1
                break
        else:
            drop[a_:b_] = True
            n_drop += 1
    keep = np.flatnonzero(~drop)
    m.tris = [m.tris[k] for k in keep]
    m.mat = [m.mat[k] for k in keep]
    m.sm = [m.sm[k] for k in keep]
    info["rocks"] = len(rocks)
    info["rocks_dropped_at_timber"] = n_drop
    info["rocks_moved_off_timber"] = n_moved
    log("arch_frame: %d clods and stones, %d slid off the timber, %d dropped" % (len(rocks), n_moved, n_drop))

    # ---- passage floor: cellar_floor at the cellar floor's repeat, 1.5 mm above the floor plane, 10 cm past the annex
    # face; on the room side it rises over 6 cm to 1.5 mm above room_a's floor (1.6 cm up) and runs 10 cm past its edge,
    # so both floor joints lie under it
    fx = np.linspace(-hw, hw, 13)
    fy = np.concatenate([np.linspace(-0.10, 0.90, 11), np.linspace(0.915, ROOM_FLOOR_EDGE, 5)[:-1],
                         np.linspace(ROOM_FLOOR_EDGE, ROOM_FLOOR_EDGE + 0.10, 4)])
    fz = FLOOR_LIFT + (ROOM_FLOOR_Z) * smoothstep(0.90, ROOM_FLOOR_EDGE - 0.005, fy)
    FP = np.zeros((len(fx), len(fy), 3))
    FP[..., 0] = fx[:, None]
    FP[..., 1] = fy[None, :]
    FP[..., 2] = fz[None, :]
    arc_y = np.concatenate([[0.0], np.cumsum(np.hypot(np.diff(fy), np.diff(fz)))]) + fy[0]
    FUV = np.stack([FP[..., 0] / FLOOR_TILE + 0.31, np.broadcast_to(arc_y[None, :], FP.shape[:2]) / FLOOR_TILE + 0.17], -1)
    t_f = len(m.tris)
    m.grid(FP, FUV, 2)
    info["floor_facing"] = m.orient_open(t_f, lambda c: np.tile(np.array([0.0, 0.0, 1.0]), (len(c), 1)))
    info["floor_tris"] = len(m.tris) - t_f

    me = m.to_mesh("arch_frame", weld=True)
    info["tris"] = len(me.polygons)
    return me, info


# ----------------------------------------------------------------------------------------------
# cellar_corner: an earth fillet that fills an inside corner between two liner panels
# ----------------------------------------------------------------------------------------------
CORNER_H = 2.90
CORNER_REACH = 0.25


def build_cellar_corner():
    """Frame: origin on the corner line at the bottom; the room lies toward -Y (bisector), the two walls run from the
    origin along (+0.707, -0.707, 0) and (-0.707, -0.707, 0); up +Z. The fillet meets each wall plane 0.25 m from
    the corner, tangent to it. Material 0 = cellar_earth."""
    rng = np.random.default_rng(73011)
    m = Mesh()
    c0 = CORNER_REACH / math.sqrt(2.0)
    e = 0.08
    corr = math.sqrt(c0 * c0 + e * e) - c0
    ncol, nrow = 18, 58
    cs = c0 * np.sin(np.linspace(-math.pi / 2, math.pi / 2, ncol + 1))      # denser near the walls
    zs = np.linspace(0.0, CORNER_H, nrow + 1)
    f_b = noise3(rng, 8, 0.35, 1.4)
    f_d = noise3(rng, 12, 0.05, 0.22)
    P = np.zeros((nrow + 1, ncol + 1, 3))
    for i, z in enumerate(zs):
        for j, c in enumerate(cs):
            q = (c / c0) ** 2
            B = 0.12 + 0.05 * f_b(np.array([[0.0, 0.0, z]]))[0]
            dd = math.sqrt(c * c + e * e) - corr + B * (1 - q) ** 2
            dd += 0.018 * f_d(np.array([[c, 0.0, z]]))[0] * (1 - q) ** 1.5
            if abs(j - ncol / 2) == ncol / 2:
                dd = abs(c) - 0.004       # 4 mm behind the wall plane, so the edge never shows
            P[i, j] = (c, -dd, z)
    UV = np.zeros((nrow + 1, ncol + 1, 2))
    for i in range(nrow + 1):
        arc = np.concatenate([[0.0], np.cumsum(np.linalg.norm(np.diff(P[i, :, :2], axis=0), axis=1))])
        UV[i, :, 0] = (arc - arc[-1] / 2) / EARTH_TILE_U + 0.43
        UV[i, :, 1] = zs[i] / EARTH_TILE_V
    m.grid(P, UV, 0)
    frac = m.orient_open(0, lambda c: np.tile(np.array([0.0, -1.0, 0.0]), (len(c), 1)))
    me = m.to_mesh("cellar_corner", weld=True)
    return me, dict(tris=len(me.polygons), facing=frac, reach=CORNER_REACH, height=CORNER_H)


# ----------------------------------------------------------------------------------------------
# cellar_root: bark for the hanging roots (512, one repeat = 0.35 m along the root)
# ----------------------------------------------------------------------------------------------
ROOT_UV_TILE = 0.35


def root_tile(seed=5150, n=512):
    rng = np.random.default_rng(seed)
    shp = (n, n)
    pn = lambda lo, hi, beta=1.2, an=(1.0, 1.0): B.pnoise(shp, rng, lo, hi, beta, an)
    fib = pn(4, 90, 1.0, (0.10, 1.0))
    fis = smoothstep(1.0, 2.1, pn(5, 120, 1.1, (0.07, 1.0)))
    fine = pn(1.5, 8, 0.6, (0.25, 1.0))
    knot = smoothstep(1.6, 2.6, pn(14, 60, 1.0))
    dark = np.array([58, 50, 42], np.float32) / 255.0
    mid = np.array([100, 87, 72], np.float32) / 255.0
    light = np.array([134, 118, 98], np.float32) / 255.0
    t = np.clip(0.48 + 0.20 * fib + 0.07 * fine, 0, 1)
    col = dark + (mid - dark) * t[..., None]
    col = col + (light - col) * (smoothstep(0.75, 1.0, t) * 0.7)[..., None]
    col = col * (1.0 - 0.40 * fis[..., None])
    col = col * (1.0 - 0.35 * knot[..., None])
    dirt = smoothstep(0.6, 1.8, pn(20, 200, 1.3)) * 0.7
    col = col + (np.array([92, 80, 66], np.float32) / 255.0 - col) * dirt[..., None]
    H = 0.0005 * fib + 0.00015 * fine - 0.0012 * fis + 0.0004 * knot
    alb = np.clip(col, 0.04, 1.0)
    scale = (86.0 / 255.0) / float(lum(alb).mean())     # earthy bark, close to the clay it grows out of
    alb = np.clip(alb * scale, 0.05, 1.0)
    nrm = B.to_normal(H.astype(np.float32), ROOT_UV_TILE / n, 1.6)
    return to_u8(alb), nrm


def orient_check(me, want_fn, label):
    """Count faces whose normal disagrees with want_fn(face centre) -> vector."""
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.normal_update()
    bad = 0
    for f in bm.faces:
        if np.dot(np.array(f.normal), want_fn(np.array(f.calc_center_median()), f)) < 0:
            bad += 1
    n = len(bm.faces)
    bm.free()
    return bad, n


# ----------------------------------------------------------------------------------------------
# wall_lamp, wall_lamp_bulb, wall_lamp_cable
# ----------------------------------------------------------------------------------------------
PLATE = 0.085      # one small cast wall plate
PLATE_T = 0.018
BRACKET = 0.065    # the cage's base sits on a short round bracket this far in front of the plate
CABLE_R = 0.0045
CABLE_Y = -0.005   # cable axis: its back touches the wall plane, its front stands 9.5 mm out
STUB_LEN = 0.22    # the cable runs this far up the wall from the plate's top edge into a junction box
JBOX = (0.068, 0.034, 0.072)   # junction box width (x), depth (y, back on the wall), height (z)
# bulkhead cage light: the cast base, the cage and the bulb stick straight out of the plate along -Y (out of the wall)
BASE_H = 0.034     # cast base depth in front of the plate
CAGE_H0 = 0.036    # cage flange, measured out from the plate's front face
CAGE_LEN = 0.13
WIRE_R = 0.0022


def cage_rib_r(t):
    """Cage rib radius at t = 0 (flange) .. 1 (end ring): a dome that closes onto a small end ring."""
    return 0.018 + 0.032 * math.cos(t * math.pi / 2) ** 0.8


def build_wall_lamp():
    """Caged wall light: a small cast plate screwed to the wall, a short round bracket straight out of it, the cast base
    and the wire cage on the bracket's end. Frame: back face on the wall plane y = 0, out of the wall toward -Y, plate
    centred on the origin. No cable: the feed runs inside the wall."""
    rng = np.random.default_rng(88123)
    m = Mesh()
    f_dent = noise3(rng, 8, 0.015, 0.07)
    f_big = noise3(rng, 6, 0.05, 0.2)
    uv_t = 0.5

    def off():
        return tuple(rng.uniform(0, 1, 2))

    # backplate: rounded cast plate, dented front, back flat on the wall (y = 0)
    cy = -PLATE_T / 2
    rounded_box(m, (0, cy, 0), (PLATE, PLATE_T, PLATE), 0.006, 9, 0, uv_t, off(),
                dent=lambda p: (0.0022 * np.clip(0.5 + 0.5 * f_dent(p) * 1.4, 0, 1) + 0.0015 * np.clip(f_big(p), 0, 1))
                * smoothstep(0.0, 0.012, np.minimum(PLATE / 2 - np.abs(p[:, 0]), PLATE / 2 - np.abs(p[:, 2]))))
    # four hex-head screws in the plate's corners
    for sx in (-1, 1):
        for sz in (-1, 1):
            lathe(m, (sx * 0.031, -PLATE_T, sz * 0.031), (0, -1, 0),
                  [(0.0, 0.0045), (0.0035, 0.0045), (0.0058, 0.0035), (0.0058, 0.0), (0.0, 0.0)], 6, 0, uv_t, off(),
                  twist=rng.uniform(0, 1))
    ax = (0, -1, 0)
    # bracket: a boss on the plate and a round stem out to the base, its ends sunk 1 mm into plate and base
    lathe(m, (0, -PLATE_T, 0), ax, [(0.0, BRACKET + 0.002), (0.0105, BRACKET + 0.002), (0.0105, 0.012), (0.0135, 0.008),
                                     (0.019, 0.004), (0.019, -0.001), (0.0, -0.001)], 14, 0, uv_t, off())
    y_front = -PLATE_T - BRACKET
    # cast base: a stepped round body on the plate's front, its foot sunk 1 mm into the plate
    base = [(0.0, BASE_H), (0.024, BASE_H), (0.029, BASE_H - 0.002), (0.031, BASE_H - 0.006), (0.031, 0.016),
            (0.036, 0.013), (0.041, 0.008), (0.043, 0.003), (0.043, -0.001), (0.0, -0.001)]
    lathe(m, (0, y_front, 0), ax, base, 22, 0, uv_t, off(), radius_jitter=lambda ph, hh: 0.02 * math.sin(3 * ph + hh * 60))
    # cage flange: a washer with a rim on the base's front, the bulb passes through its hole
    h0 = CAGE_H0 - 0.004
    flange = [(0.0205, h0 + 0.008), (0.052, h0 + 0.008), (0.052, h0), (0.0205, h0), (0.0205, h0 + 0.008)]
    lathe(m, (0, y_front, 0), ax, flange, 22, 0, uv_t, off(), radius_jitter=lambda ph, hh: 0.012 * math.sin(2 * ph))
    # two clamp screws through the flange rim
    for a in (0.3, math.pi + 0.3):
        lathe(m, (0.047 * math.cos(a), y_front - h0 - 0.008, 0.047 * math.sin(a)), ax,
              [(0.0, 0.004), (0.003, 0.004), (0.0045, 0.0025), (0.0045, 0.0), (0.0, 0.0)], 6, 0, uv_t, off())

    # wire cage: eight ribs from the flange out to a small end ring, a mid ring, a ring at the flange, an end cap
    def at(r, ph, h):
        return np.array([r * math.cos(ph), y_front - h, r * math.sin(ph)])

    nrib = 8
    h_end = CAGE_H0 + CAGE_LEN
    bent = rng.integers(0, nrib)
    for k in range(nrib):
        ph = 2 * math.pi * k / nrib + 0.2 + rng.normal(0, 0.03)
        pts = []
        for i in range(13):
            t = i / 12
            r = cage_rib_r(t) - WIRE_R
            if k == bent:
                r += 0.006 * math.sin(math.pi * t) ** 2     # one rib is sprung outward
            r += rng.normal(0, 0.0007)
            pts.append(at(r, ph, CAGE_H0 + CAGE_LEN * t))
        t0 = len(m.tris)
        tube(m, np.array(pts), WIRE_R, 5, 0, uv_t, off(), cap_start=True, cap_end=True)
        m.orient_closed(t0)

    def ring_wire(h, r, rw, nseg=26):
        P = np.zeros((nseg + 1, 7, 3))
        UV = np.zeros((nseg + 1, 7, 2))
        for i in range(nseg + 1):
            a = 2 * math.pi * i / nseg
            rad = np.array([math.cos(a), 0.0, math.sin(a)])
            ctr = np.array([0.0, y_front - h, 0.0]) + r * rad
            for j in range(7):
                th = 2 * math.pi * j / 6
                P[i, j] = ctr + rw * (math.cos(th) * rad + math.sin(th) * np.array([0, -1.0, 0]))
                UV[i, j] = (j / 6 * 0.03 / uv_t, i / nseg * 2 * math.pi * r / uv_t)
        t0 = len(m.tris)
        m.grid(P, UV, 0)
        m.orient_closed(t0)

    ring_wire(CAGE_H0 + 0.004, cage_rib_r(0.03) - 0.0005, WIRE_R * 1.1)
    ring_wire(CAGE_H0 + CAGE_LEN * 0.45, cage_rib_r(0.45) - 0.0005, WIRE_R * 1.1)
    ring_wire(h_end - 0.003, 0.018, WIRE_R * 1.15, 18)
    # dished end cap of the cage
    lathe(m, (0, y_front, 0), ax, [(0.0, h_end + 0.002), (0.017, h_end + 0.002), (0.019, h_end), (0.0, h_end)], 14, 0, uv_t,
          off())
    return m.to_mesh("wall_lamp", weld=True)


def build_bulb():
    """Pear bulb on the cage axis, its cap in the base's socket."""
    m = Mesh()
    z0 = -0.050
    prof = [(0.0, z0), (0.0125, z0), (0.0140, -0.058), (0.0145, -0.066), (0.0190, -0.076), (0.027, -0.088),
            (0.0325, -0.101), (0.0340, -0.114), (0.0320, -0.127), (0.0255, -0.141), (0.0160, -0.153), (0.0070, -0.162),
            (0.0, -0.1645)]
    # the profile runs along -h from its cap at z0: shift so the cap sits 2 mm inside the base's front face
    shift = BASE_H - 0.002
    prof = [(r, (z0 - h) + shift) for (r, h) in prof]
    prof = prof[::-1]     # exterior on the left: from the far tip (largest h) down to the cap
    t0 = len(m.tris)
    lathe(m, (0, -PLATE_T - BRACKET, 0), (0, -1, 0), prof, 28, 0, 0.3, (0, 0))
    m.orient_closed(t0)
    return m.to_mesh("wall_lamp_bulb", weld=True)


def build_cable():
    """1 cm black rubber cable on the wall from the backplate's top (z = PLATE/2) straight up STUB_LEN into a small
    junction box, one staple on the way. Material 0 cellar_rubber (cable), 1 cellar_rust (staple, box)."""
    rng = np.random.default_rng(4411)
    m = Mesh()
    z0 = PLATE / 2
    z_box = z0 + STUB_LEN
    cy = CABLE_Y
    zs = np.linspace(z0, z_box + 0.006, 7)
    pts = np.stack([np.zeros(7), np.full(7, cy), zs], 1)
    t0 = len(m.tris)
    tube(m, pts, CABLE_R, 8, 0, 0.5, (0.0, 0.0), cap_start=True, cap_end=True)
    m.orient_closed(t0)
    # staple: a bridge in front of the cable and two legs to the wall
    zc = z0 + 0.115
    for sx in (-1, 1):
        t0 = len(m.tris)
        tube(m, np.array([[sx * 0.0078, -0.0112 + k * 0.0098 / 3, zc] for k in range(4)]), 0.0014, 5, 1, 0.5,
             (0.2, 0.3), cap_start=True, cap_end=True)
        m.orient_closed(t0)
    t0 = len(m.tris)
    tube(m, np.array([[-0.0078 + k * 0.0156 / 4, -0.0112, zc] for k in range(5)]), 0.0016, 5, 1, 0.5, (0.2, 0.3),
         cap_start=True, cap_end=True)
    m.orient_closed(t0)
    # junction box: a dented cast box, back on the wall, the cable enters its bottom through a short gland
    bw, bd, bh = JBOX
    rq = bw / math.sqrt(2)
    v0 = len(m.v)
    lathe(m, (0.0, -bw / 2, z_box), (0, 0, 1),
          [(0.0, bh), (rq - 0.006, bh), (rq, bh - 0.004), (rq, 0.004), (rq - 0.006, 0.0), (0.0, 0.0)], 4, 1, 0.5, (0.4, 0.1),
          twist=math.pi / 4)
    for k in range(v0, len(m.v)):       # squash the square prism to the box depth, back face on the wall
        x_, y_, z_ = m.v[k]
        m.v[k] = [x_ * (1.0 + 0.02 * math.sin(z_ * 90.0)), -bd / 2 + (y_ + bw / 2) * (bd / bw), z_]
    lathe(m, (0.0, -0.0086, z_box - 0.008), (0, 0, 1),
          [(0.0, 0.0085), (0.0072, 0.0085), (0.0072, 0.002), (0.0085, 0.001), (0.0085, 0.0), (0.0, 0.0)], 10, 1, 0.5,
          (0.6, 0.2))
    # two lid screws in opposite front corners
    for sx, sz in ((-1, 1), (1, -1)):
        lathe(m, (sx * (bw / 2 - 0.010), -bd, z_box + bh / 2 + sz * (bh / 2 - 0.010)), (0, -1, 0),
              [(0.0, 0.0022), (0.0026, 0.0022), (0.0036, 0.0012), (0.0036, 0.0), (0.0, 0.0)], 6, 1, 0.5, (0.3, 0.7))
    return m.to_mesh("wall_lamp_cable", weld=True)
