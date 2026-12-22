"""Shared, bpy-free geometry for the Secret D tunnel group: route, stair, cross-section, relief and small helpers.

Blender frame (see BRIEF.md): X east, Y north, Z up, metres, origin O = floor point in the middle of the cellar
wall hole on the wall's inner face. The path parameter s is the arc length of the plan route, s = 0 at A.
"""
import os

for _k in ("OMP_NUM_THREADS", "OPENBLAS_NUM_THREADS", "MKL_NUM_THREADS"):
    os.environ.setdefault(_k, "1")   # many-thread BLAS spins on the small solves below and runs 100x slower

import math
import struct
import zlib

import numpy as np

ART_DIR = os.path.dirname(os.path.abspath(__file__))
WT_ROOT = os.path.abspath(os.path.join(ART_DIR, "..", "..", ".."))
UNITY_DIR = os.path.join(WT_ROOT, "Unity", "CursedShaders", "Assets", "SecretD", "tunnel")
PLACEHOLDER_DIR = os.path.join(ART_DIR, "placeholder")
RENDER_DIR = os.path.join(ART_DIR, "renders")
GROUP = "tunnel"


def log(msg):
    print("[tunnel] %s" % msg, flush=True)


# ----------------------------------------------------------------------------------------------
# numpy helpers (adapted from cellar/build_cellar.py)
# ----------------------------------------------------------------------------------------------
def smooth(a, b, x):
    t = np.clip((np.asarray(x, dtype=float) - a) / (b - a), 0.0, 1.0)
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


def to_normal(Hm, px, strength=1.0):
    """Height (metres) to an OpenGL tangent-space normal map (+Y up in the image)."""
    dhdu = (np.roll(Hm, -1, axis=1) - np.roll(Hm, 1, axis=1)) / (2 * px)
    dhdv = (np.roll(Hm, 1, axis=0) - np.roll(Hm, -1, axis=0)) / (2 * px)
    nx, ny = -dhdu * strength, -dhdv * strength
    nz = np.ones_like(nx)
    inv = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz)
    n = np.stack([nx * inv, ny * inv, nz * inv], axis=-1) * 0.5 + 0.5
    return (np.clip(n, 0, 1) * 255.0 + 0.5).astype(np.uint8)


def stamp(H, A, L, cx, cy, a, b, th, bend, depth, ridge, tint, with_crest=True):
    """Spoon scoop: replace a disc-like patch of H by a scooped dish with a deep tail, crisp rim and a clay crest.
    Arrays wrap at their borders; cx, cy, a, b in pixels, depth/ridge in the units of H."""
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


def smooth_noise3(rng, n_terms, wl_lo, wl_hi):
    dirs = rng.standard_normal((n_terms, 3))
    dirs /= np.linalg.norm(dirs, axis=1, keepdims=True)
    wl = rng.uniform(wl_lo, wl_hi, n_terms)
    ph = rng.uniform(0, 2 * math.pi, n_terms)
    amp = rng.uniform(0.6, 1.0, n_terms)

    def f(p):
        acc = np.zeros(len(p))
        for k in range(n_terms):
            acc += amp[k] * np.sin(2 * math.pi * (p[:, 0] * dirs[k, 0] + p[:, 1] * dirs[k, 1] + p[:, 2] * dirs[k, 2]) / wl[k] + ph[k])
        return acc / amp.sum()
    return f


def relax_uv(Q, tile=1.0, iters=300):
    """Grid UVs (na, nb, 2) whose edge lengths match the surface Q (na, nb, 3) at 1 UV unit per `tile` metres.
    Starts from arc length along the grid lines measured from the middle row and column, then removes shear with
    Jacobi spring steps along both grid axes and both diagonals (from cellar/build_cellar.py relax_uv)."""
    na, nb = Q.shape[:2]
    da = np.concatenate([np.zeros((1, nb)), np.cumsum(np.linalg.norm(np.diff(Q, axis=0), axis=-1), axis=0)], 0)
    db = np.concatenate([np.zeros((na, 1)), np.cumsum(np.linalg.norm(np.diff(Q, axis=1), axis=-1), axis=1)], 1)
    UV = np.zeros((na, nb, 2))
    UV[..., 0] = (da - da[na // 2][None, :]) / tile
    UV[..., 1] = (db - db[:, nb // 2][:, None]) / tile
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


class MeshBuilder:
    """Triangle soup with per-vertex UVs and per-triangle material slots; vertices are welded later in Blender."""

    def __init__(self):
        self.verts = []
        self.uvs = []
        self.tris = []
        self.mat = []

    def add(self, v, uv):
        v = np.asarray(v, float).reshape(-1, 3)
        uv = np.asarray(uv, float).reshape(-1, 2)
        base = len(self.verts)
        self.verts.extend(v.tolist())
        self.uvs.extend(uv.tolist())
        return base

    def tri(self, a, b, c, mat=0):
        self.tris.append((int(a), int(b), int(c)))
        self.mat.append(mat)

    def grid(self, P, UV, mat, flip, mats=None, wrap=False):
        """Quads over a (na, nb) vertex grid. mats: optional (na-1, nb-1) material per quad."""
        na, nb = P.shape[:2]
        base = self.add(P.reshape(-1, 3), UV.reshape(-1, 2))
        idx = np.arange(na * nb).reshape(na, nb) + base
        for i in range(na - 1):
            for j in range(nb - 1):
                a, b_, c_, d_ = idx[i, j], idx[i + 1, j], idx[i + 1, j + 1], idx[i, j + 1]
                m = mat if mats is None else int(mats[i, j])
                tris = ((a, b_, c_), (a, c_, d_)) if (i + j) % 2 == 0 else ((a, b_, d_), (b_, c_, d_))
                for t in tris:
                    self.tri(*((t[0], t[2], t[1]) if flip else t), mat=m)
        return idx

    def box(self, corners, mat, uv_scale=1.0):
        """Closed box from 8 corners ordered (x-, y-, z-) bits: index = ix*4 + iy*2 + iz. Outward faces."""
        quads = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
        C = np.asarray(corners, float)
        for q in quads:
            P = C[list(q)]
            e1 = P[1] - P[0]
            e2 = P[3] - P[0]
            l1, l2 = np.linalg.norm(e1), np.linalg.norm(e2)
            uv = np.array([[0, 0], [l1, 0], [l1, l2], [0, l2]]) * uv_scale
            b = self.add(P, uv)
            n = np.cross(P[1] - P[0], P[2] - P[0])
            out = P.mean(0) - C.mean(0)
            if np.dot(n, out) >= 0:
                self.tri(b, b + 1, b + 2, mat); self.tri(b, b + 2, b + 3, mat)
            else:
                self.tri(b, b + 2, b + 1, mat); self.tri(b, b + 3, b + 2, mat)


# ----------------------------------------------------------------------------------------------
# route
# ----------------------------------------------------------------------------------------------
X_A, X_O, X_B, X_E, X_F = -0.07, 0.0, 1.50, 12.20, 14.58
Y_E = 6.45
Z_E = -5.10
POINT_C = (5.2, 1.5)
POINT_D = (9.7, 5.2)
N_RISERS = 30
RISER = 0.17
D_RISER = 0.10            # a dug riser leans: its drop runs over 10 cm of path
C_PITCH = 2.113           # ceiling above the nosing line on the stair
CROWN_HOLE_H = 2.116      # clear height through the concrete hole (top 4.2 cm under the lintel)
SILL = 0.042              # floor height through the hole (4.2 cm inside the hole's lower edge)
CROWN_FLAT = 2.195        # crown over the flat first stretch (floor 0)
CROWN_LANDING = 2.20      # crown height over the landing
WANDER = 0.045
HOLE = dict(y0=-0.80, y1=0.80, z0=0.0, z1=2.20, x0=0.0, x1=0.30)
LIP_OVER = 0.051          # lip outer edge beyond the hole outline
LIP_CORNER_R = 0.03


def gauss_solve(A, b):
    """Dense solve by Gaussian elimination with partial pivoting in plain numpy loops. The BLAS that numpy links on
    this machine spins its threads on small systems and turns a 200x200 solve into seconds."""
    A = np.array(A, float)
    b = np.array(b, float)
    n = len(b)
    for i in range(n):
        p = i + int(np.argmax(np.abs(A[i:, i])))
        if p != i:
            A[[i, p]] = A[[p, i]]
            b[[i, p]] = b[[p, i]]
        piv = A[i, i]
        if abs(piv) < 1e-14:
            raise ValueError("singular system at row %d" % i)
        f = A[i + 1:, i] / piv
        A[i + 1:, i:] -= f[:, None] * A[i, i:][None, :]
        b[i + 1:] -= f * b[i]
    x = np.zeros(n)
    for i in range(n - 1, -1, -1):
        x[i] = (b[i] - np.dot(A[i, i + 1:], x[i + 1:])) / A[i, i]
    return x


def _cubic_spline(xk, yk):
    """Natural cubic spline through (xk, yk); returns f(x), f'(x)."""
    n = len(xk)
    h = np.diff(xk)
    A = np.zeros((n, n)); r = np.zeros(n)
    A[0, 0] = A[-1, -1] = 1.0
    for i in range(1, n - 1):
        A[i, i - 1], A[i, i], A[i, i + 1] = h[i - 1], 2 * (h[i - 1] + h[i]), h[i]
        r[i] = 6 * ((yk[i + 1] - yk[i]) / h[i] - (yk[i] - yk[i - 1]) / h[i - 1])
    M = gauss_solve(A, r)

    def f(x, der=0):
        i = np.clip(np.searchsorted(xk, x) - 1, 0, n - 2)
        hi = h[i]; a = xk[i + 1] - x; b = x - xk[i]
        if der == 0:
            return (M[i] * a ** 3 / (6 * hi) + M[i + 1] * b ** 3 / (6 * hi) + (yk[i] / hi - M[i] * hi / 6) * a
                    + (yk[i + 1] / hi - M[i + 1] * hi / 6) * b)
        return (-M[i] * a ** 2 / (2 * hi) + M[i + 1] * b ** 2 / (2 * hi) - (yk[i] / hi - M[i] * hi / 6)
                + (yk[i + 1] / hi - M[i + 1] * hi / 6))
    return f


# Plan curve B..E as a heading function theta(u) = sum c_k sin(k pi u), u = arc / L: theta is 0 (due east) at B and E,
# the curve is tangent-continuous with both straights. Coefficients fitted (Nelder-Mead) so the curve ends exactly at
# E, keeps every radius >= 3.05 m and passes as close to C and D as that radius allows.
CURVE_L = 12.8894
CURVE_C = (0.7907, -0.2073, 0.1848, 0.1037)


def plan_curve(n=40001):
    u = np.linspace(0, 1, n)
    th = sum(c * np.sin((k + 1) * math.pi * u) for k, c in enumerate(CURVE_C))
    du = CURVE_L / (n - 1)
    x = X_B + np.concatenate([[0], np.cumsum(0.5 * (np.cos(th[1:]) + np.cos(th[:-1])) * du)])
    y = np.concatenate([[0], np.cumsum(0.5 * (np.sin(th[1:]) + np.sin(th[:-1])) * du)])
    # remove the sub-millimetre integration residue at E linearly along the curve
    x += (X_E - x[-1]) * u
    y += (Y_E - y[-1]) * u
    dth = np.gradient(th, du)
    return x, y, th, dth


class Route:
    """Plan route A..F, the stair and the ceiling line as functions of the path parameter s."""

    def __init__(self):
        cx, cy, cth, cdth = plan_curve()
        step = 0.0025
        x1 = np.arange(X_A, X_B, step)
        x3 = np.append(np.arange(X_E + step, X_F, step), X_F)
        X = np.concatenate([x1, cx, x3])
        Y = np.concatenate([np.zeros_like(x1), cy, np.full_like(x3, Y_E)])
        TH = np.concatenate([np.zeros_like(x1), cth, np.zeros_like(x3)])
        seg = np.hypot(np.diff(X), np.diff(Y))
        self.S = np.concatenate([[0.0], np.cumsum(seg)])
        self.X, self.Y = X, Y
        self.T = np.stack([np.cos(TH), np.sin(TH)], 1)
        self.s_B = float(np.interp(X_B, X, self.S))
        self.s_E = float(self.S[len(x1) + len(cx) - 1])
        self.s_F = float(self.S[-1])
        self.s_O = float(np.interp(X_O, X, self.S))
        self.tread = (self.s_E - D_RISER - self.s_B) / (N_RISERS - 1)
        self.riser_s0 = self.s_B + np.arange(N_RISERS) * self.tread
        rng = np.random.default_rng(7031)
        self.riser_wobble = rng.uniform(-0.008, 0.008, N_RISERS)
        self.wander_ph = rng.uniform(0, 2 * math.pi, 3)
        self.min_radius = float(1.0 / np.abs(cdth).max())
        self.min_radius_x = float(cx[np.abs(cdth).argmax()])
        P = np.stack([cx, cy], 1)
        self.dist_C = float(np.min(np.linalg.norm(P - np.array(POINT_C), axis=1)))
        self.dist_D = float(np.min(np.linalg.norm(P - np.array(POINT_D), axis=1)))
        self.stations = self._stations()

    # --- plan
    def plan(self, s):
        s = np.asarray(s, float)
        return np.stack([np.interp(s, self.S, self.X), np.interp(s, self.S, self.Y)], -1)

    def tangent(self, s):
        s = np.asarray(s, float)
        t = np.stack([np.interp(s, self.S, self.T[:, 0]), np.interp(s, self.S, self.T[:, 1])], -1)
        return t / np.linalg.norm(t, axis=-1, keepdims=True)

    def lateral(self, s):
        t = self.tangent(s)
        return np.stack([-t[..., 1], t[..., 0]], -1)   # left of travel = north at the start

    def wander(self, s):
        s = np.asarray(s, float)
        p = self.wander_ph
        v = 0.55 * np.sin(2 * math.pi * s / 3.4 + p[0]) + 0.30 * np.sin(2 * math.pi * s / 1.9 + p[1]) \
            + 0.15 * np.sin(2 * math.pi * s / 1.1 + p[2])
        env = smooth(0.40, 1.00, s) * smooth(self.s_F - 0.20, self.s_F - 0.80, s)
        return WANDER * v * env

    def centre(self, s):
        return self.plan(s) + self.wander(s)[..., None] * self.lateral(s)

    def x_of(self, s):
        return np.interp(np.asarray(s, float), self.S, self.X)

    def end_blend(self, s):
        """0 in the dug tube, 1 over the last 0.25 m before F (tight floor cove under the breach hole)."""
        return smooth(self.s_F - 0.9, self.s_F - 0.25, np.asarray(s, float))

    def hole_blend(self, s):
        """0 through the concrete hole (X <= 0.30), 1 from X 0.62 on."""
        return smooth(0.30, 0.62, self.x_of(s))

    # --- floor and ceiling
    def floor_z(self, s, w=0.0, dips=True):
        s = np.asarray(s, float)
        w = np.broadcast_to(np.asarray(w, float), s.shape) if np.ndim(w) else np.full(s.shape, float(w))
        z = SILL * (1.0 - self.hole_blend(s))
        wn = np.clip(np.abs(w) / 0.70, 0, 1) ** 2
        for k in range(N_RISERS):
            s0 = self.riser_s0[k] + self.riser_wobble[k] * wn
            z = z - RISER * smooth(0.0, 1.0, (s - s0) / D_RISER)
        if dips:
            # a shallow worn dip in the middle of every tread (not on the landing and not in front of B)
            for k in range(N_RISERS - 1):
                a = self.riser_s0[k] + D_RISER
                b = self.riser_s0[k + 1]
                u = np.clip((s - a) / (b - a), 0, 1)
                z = z - 0.006 * np.sin(math.pi * u) ** 2 * np.clip(1 - (w / 0.62) ** 2, 0, 1)
        return z

    def tread_level(self, s):
        """Exact level of the flat tread/floor under s (no wear): what the collision mesh uses."""
        s = np.asarray(s, float)
        n = np.zeros(s.shape)
        for k in range(N_RISERS):
            n = n + (s >= self.riser_s0[k] + 0.5 * D_RISER)
        return -RISER * n

    def pitch(self, s):
        return C_PITCH - RISER * (np.asarray(s, float) - self.s_B) / self.tread

    def crown_z(self, s):
        s = np.asarray(s, float)
        hb = self.hole_blend(s)
        flat = lerp(SILL + CROWN_HOLE_H, CROWN_FLAT, hb)
        p = self.pitch(s)
        k = 0.04
        hmin = np.clip(0.5 + 0.5 * (p - flat) / k, 0, 1)
        c = lerp(p, flat, hmin) - k * hmin * (1 - hmin)                 # smooth min(flat, pitch)
        land = Z_E + CROWN_LANDING
        hmax = np.clip(0.5 - 0.5 * (c - land) / k, 0, 1)
        c = lerp(c, land, hmax) + k * hmax * (1 - hmax)                 # smooth max(., landing)
        return c

    def _stations(self):
        """Timber sets on every 5th tread from the first, each a little further back on its tread so the spacing is
        5 treads minus 1.2 cm (inside 1.8..2.2 m), then one set on the landing 2.1 m on."""
        st = []
        T = self.tread
        for i, k in enumerate(range(0, N_RISERS - 1, 5)):
            st.append(self.riser_s0[k] + D_RISER + 0.5 * (T - D_RISER) + 0.03 - 0.012 * i)
        st.append(st[-1] + 2.10)
        return np.array(st)


# ----------------------------------------------------------------------------------------------
# cross-section: two profiles (through the concrete hole / in the dug tube) with matching vertex counts
# ----------------------------------------------------------------------------------------------
SEG_COUNTS = (7, 3, 18, 3, 7)    # floor, cove, wall, corner, ceiling (per half ring)


def _half_profile(floor_hw, cove_r, wall_top_hw, shoulder_h, H0, corner_r, arch_k):
    """Half section w >= 0 from the floor centre to the crown as five point lists (one per segment)."""
    segs = []
    n_f, n_c, n_w, n_k, n_ce = SEG_COUNTS
    # floor
    segs.append(np.stack([np.linspace(0, floor_hw - cove_r, n_f + 1)[:-1], np.zeros(n_f)], 1))
    # cove arc
    a = np.linspace(-math.pi / 2, 0, n_c + 1)[:-1]
    segs.append(np.stack([floor_hw - cove_r + cove_r * np.cos(a), cove_r + cove_r * np.sin(a)], 1))
    # wall: flare from floor_hw to wall_top_hw up to shoulder_h, then vertical to the corner
    ceil_at = lambda w: H0 - arch_k * w * w
    w_k = wall_top_hw - corner_r
    corner_cz = ceil_at(w_k) - corner_r
    t = np.linspace(0, 1, n_w + 1)[:-1]
    hs = cove_r + t * (corner_cz - cove_r)
    ws = np.where(hs < shoulder_h, floor_hw + (wall_top_hw - floor_hw) * (hs - cove_r) / max(shoulder_h - cove_r, 1e-6),
                  wall_top_hw)
    segs.append(np.stack([ws, hs], 1))
    # corner arc
    a = np.linspace(0, math.pi / 2, n_k + 1)[:-1]
    segs.append(np.stack([w_k + corner_r * np.cos(a), corner_cz + corner_r * np.sin(a)], 1))
    # ceiling from the corner end to the crown
    wc = np.linspace(w_k, 0, n_ce + 1)
    segs.append(np.stack([wc, ceil_at(wc)], 1))
    return segs


def full_ring(segs):
    """Full ring ordered: right floor-zone end, floor (w rising), left cove, left wall, crown, right wall, right cove.
    Returns (N, 2) points (w, h) and the column index range of the floor zone [0, 2f]."""
    half = np.concatenate(segs, 0)           # from floor centre (index 0) to crown (index M)
    M = len(half) - 1
    left = half                               # w >= 0 side, 0..M
    right = half[1:M][::-1] * np.array([-1, 1])   # descending the right side, M-1..1 mirrored
    ring = np.concatenate([left, right], 0)  # starts at floor centre
    f = SEG_COUNTS[0] + SEG_COUNTS[1]        # floor + cove points from the centre to the cove top
    ring = np.roll(ring, f, axis=0)          # index 0 = right cove top
    return ring, f


def section_profiles():
    """Reference rings: 'hole' (rounded rectangle through the wall) and 'tube' (dug arch)."""
    tube = _half_profile(floor_hw=0.70, cove_r=0.10, wall_top_hw=0.75, shoulder_h=1.45, H0=CROWN_LANDING,
                         corner_r=0.26, arch_k=0.07)
    hole_hw = HOLE["y1"] - 0.042
    hole = _half_profile(floor_hw=hole_hw, cove_r=0.05, wall_top_hw=hole_hw, shoulder_h=0.06, H0=CROWN_HOLE_H,
                         corner_r=0.08, arch_k=0.0)
    # last metres before F: a tight cove so the floor runs out to the full 1.40 m under the breach hole
    tube_end = _half_profile(floor_hw=0.70, cove_r=0.025, wall_top_hw=0.75, shoulder_h=1.45, H0=CROWN_LANDING,
                             corner_r=0.26, arch_k=0.07)
    rt, f = full_ring(tube)
    re_, _ = full_ring(tube_end)
    section_profiles.end = re_
    rh, f2 = full_ring(hole)
    assert f == f2 and len(rt) == len(rh)
    return rh, rt, f


def rounded_rect_sdf(p, c, half, r):
    q = np.abs(p - c) - (half - r)
    return np.linalg.norm(np.maximum(q, 0), axis=-1) + np.minimum(np.maximum(q[..., 0], q[..., 1]), 0) - r


def point_in_poly(pts, poly):
    """Even-odd test, pts (n,2), poly (m,2)."""
    x, y = pts[:, 0][:, None], pts[:, 1][:, None]
    x0, y0 = poly[:, 0][None, :], poly[:, 1][None, :]
    x1, y1 = np.roll(poly[:, 0], -1)[None, :], np.roll(poly[:, 1], -1)[None, :]
    cond = (y0 > y) != (y1 > y)
    xi = x0 + (y - y0) * (x1 - x0) / np.where(np.abs(y1 - y0) < 1e-12, 1e-12, y1 - y0)
    return (np.sum(cond & (x < xi), axis=1) % 2) == 1


# ----------------------------------------------------------------------------------------------
# bricks: one layout shared by the texture and both brick faces
# ----------------------------------------------------------------------------------------------
BRICK_L, BRICK_H, JOINT = 0.215, 0.065, 0.010
PITCH_L, PITCH_H = BRICK_L + JOINT, BRICK_H + JOINT
BRICK_TEX_Y0, BRICK_TEX_Z0, BRICK_TEX_SIZE = 5.25, -5.16, 2.40    # the brick texture covers this square once
BRICK_FRONT_END = 14.55      # tunnel_end_brick: brick fronts
BRICK_FRONT_BREACH = 14.58   # tunnel_breach: brick fronts (tunnel side)
BRICK_BACK_BREACH = 14.70    # tunnel_breach: sewer side
MORTAR_RECESS = 0.012
BREACH_HOLE = dict(y0=5.75, y1=7.15, z0=-5.10, z1=-3.20)
PANEL = dict(y0=5.62, y1=7.28, z0=-5.16, z1=-2.84)
LADDER_KEEP = dict(x0=15.85, x1=16.35, y0=7.15, y1=7.85)
LOOSE_BRICKS = dict(x0=14.75, x1=15.7, y0=5.7, y1=7.1)


# single bricks: a map of their own, one cell per variant with all sides of the brick
BRICK_W = 0.1025
LOOSE_TEX = 1024
LOOSE_TEX_SIZE = 0.66        # metres the map covers
LOOSE_COLS, LOOSE_ROWS = 2, 3
LOOSE_PAD = 0.004


def loose_cell(variant):
    """Lower left corner (metres) of a variant cell. In it: the stretcher (L x H) below the bed (L x W), and to the
    right the header (W x H) below the broken end (W x H)."""
    v = variant % (LOOSE_COLS * LOOSE_ROWS)
    return (v % LOOSE_COLS) * (LOOSE_TEX_SIZE / LOOSE_COLS) + LOOSE_PAD, (v // LOOSE_COLS) * (LOOSE_TEX_SIZE / LOOSE_ROWS) + LOOSE_PAD


def loose_areas(variant):
    """(u0, v0, width, height) in metres of the four areas of a variant."""
    u, v = loose_cell(variant)
    p = 2 * LOOSE_PAD
    return dict(stretcher=(u, v, BRICK_L, BRICK_H), bed=(u, v + BRICK_H + p, BRICK_L, BRICK_W),
                header=(u + BRICK_L + p, v, BRICK_W, BRICK_H), broken=(u + BRICK_L + p, v + BRICK_H + p, BRICK_W, BRICK_H))


def brick_uv(y, z):
    return np.stack([(np.asarray(y) - BRICK_TEX_Y0) / BRICK_TEX_SIZE, (np.asarray(z) - BRICK_TEX_Z0) / BRICK_TEX_SIZE], -1)


def brick_cells(y0, y1, z0, z1):
    """Running-bond cells (pitch rectangles centred on the bricks) overlapping the given YZ box.
    Yields (course, index, cy0, cy1, cz0, cz1) with cell edges on the joint centre lines."""
    k0 = int(math.floor((z0 - BRICK_TEX_Z0) / PITCH_H))
    k1 = int(math.ceil((z1 - BRICK_TEX_Z0) / PITCH_H))
    for k in range(k0, k1):
        cz0 = BRICK_TEX_Z0 + k * PITCH_H
        off = (k % 2) * PITCH_L * 0.5
        i0 = int(math.floor((y0 - BRICK_TEX_Y0 - off) / PITCH_L))
        i1 = int(math.ceil((y1 - BRICK_TEX_Y0 - off) / PITCH_L))
        for i in range(i0, i1):
            cy0 = BRICK_TEX_Y0 + off + i * PITCH_L
            yield k, i, cy0, cy0 + PITCH_L, cz0, cz0 + PITCH_H
