"""Mesh builders for the tunnel group (numpy only). Each builder returns a MeshBuilder plus an info dict.

Material slots per object are listed in MATS; build_tunnel.py assigns the Blender materials in that order.
"""
import math

import numpy as np

import tunnel_common as tc
from tunnel_common import MeshBuilder, smooth, lerp, pnoise, blur, stamp, relax_uv, log

MATS = {
    "tunnel_alcove": ["tunnel_earth", "tunnel_floor", "tunnel_metal"],
    "tunnel_gallery": ["tunnel_earth", "tunnel_floor"],
    "tunnel_end_brick": ["tunnel_brick", "tunnel_earth"],
    "tunnel_breach": ["tunnel_brick", "tunnel_earth", "tunnel_loosebrick"],
    "tunnel_lastbrick": ["tunnel_loosebrick"],
    "tunnel_timbers": ["tunnel_timber"],
    "tunnel_cable": ["tunnel_cable", "tunnel_metal"],
    "tunnel_bulb": ["tunnel_bulb"],
    "tunnel_alcove_col": ["tunnel_earth"],
    "tunnel_gallery_col": ["tunnel_earth"],
    "tunnel_breach_col": ["tunnel_brick"],
    "tunnel_marker": ["tunnel_earth"],
}
ROW_FLAT = 0.07
LIP_PHI = np.linspace(0, math.pi, 7)          # rim roll: X -0.02 -> -0.07 -> -0.02
LIP_X0, LIP_A = -0.02, 0.05
DOME_S0_X = 1.38                               # alcove: the dug end face starts here and bulges to X 1.50
DOME_DEPTH = 0.12
CAP_HALF = 0.055                               # timber half thickness (11 cm hewn timber)
POST_OUTER_W = 0.712                           # post outer face: 1.2 cm into the wall at the floor
WALL_PRESS_W = 0.71                            # walls are pressed in to here beside a post
CABLE_W = 0.56
CABLE_R = 0.004


class Tube:
    """Rows of rings along the route with the relief applied; shared by the alcove and the gallery."""

    def __init__(self, route, seed=4417):
        self.r = route
        self.rh, self.rt, self.f = tc.section_profiles()
        self.re = tc.section_profiles.end
        self.N = len(self.rt)
        rt = self.rt
        seg = np.linalg.norm(np.roll(rt, -1, axis=0) - rt, axis=1)
        self.t_col = np.concatenate([[0], np.cumsum(seg)[:-1]])
        self.perim = float(seg.sum())
        self.rng = np.random.default_rng(seed)
        self._relief_raster()

    # ---------------------------------------------------------------- rows
    def rows_alcove(self):
        r = self.r
        s_d0 = DOME_S0_X - tc.X_A
        n = int(math.ceil((s_d0 - 0.05) / ROW_FLAT))
        return np.linspace(0.05, s_d0, n + 1)

    def rows_gallery(self):
        r = self.r
        s_d0 = DOME_S0_X - tc.X_A
        rows = list(self.rows_alcove())
        n = int(math.ceil((r.s_B - s_d0) / ROW_FLAT))
        rows += list(np.linspace(s_d0, r.s_B, n + 1)[1:])
        T, d = r.tread, tc.D_RISER
        for k in range(tc.N_RISERS):
            s0 = r.riser_s0[k]
            nxt = r.riser_s0[k + 1] if k + 1 < tc.N_RISERS else None
            if k > 0:
                rows.append(s0)
            rows += [s0 + d / 3, s0 + 2 * d / 3, s0 + d]
            if nxt is not None:
                rows += [s0 + d + (nxt - s0 - d) * i / 4 for i in (1, 2, 3)]
        n = int(math.ceil((r.s_F - r.s_E) / ROW_FLAT))
        rows += list(np.linspace(r.s_E, r.s_F, n + 1)[1:])
        rows = np.array(rows)
        assert np.all(np.diff(rows) > 1e-6), "rows must increase"
        return rows

    # ---------------------------------------------------------------- relief
    def _relief_raster(self):
        rng = self.rng
        res = 0.015
        self.res = res
        ns = int(math.ceil((self.r.s_F + 0.2) / res)) + 2
        nt = int(round(self.perim / res))
        self.t_scale = nt * res / self.perim     # raster is periodic in t: map perimeter onto nt pixels
        shape = (nt, ns)
        m = lambda v: v / res
        nb = pnoise(shape, rng, m(0.5), m(2.4), 1.5)
        self.bulge = (np.clip(0.5 + 0.38 * nb, 0, 1) ** 1.3 * 0.022).astype(np.float32)
        L = (0.016 + 0.005 * pnoise(shape, rng, m(0.15), m(0.8), 1.3)).astype(np.float32)
        H = L.copy()
        area = self.perim * self.r.s_F
        for _ in range(int(area / (0.11 * 0.075) * 0.55)):
            s = rng.uniform(0, ns)
            t = rng.uniform(0, nt)
            a = rng.uniform(0.075, 0.13) / res
            b = a * rng.uniform(0.55, 0.75)
            th = math.pi / 2 + 0.35 + rng.normal(0, 0.45)       # strokes slant across the wall, worked upward
            stamp(H, None, L, s, t, a, b, th, rng.choice([-1, 1]) * rng.uniform(0.1, 0.35),
                  0.016 * rng.uniform(0.7, 1.25), 0.006 * rng.uniform(0.5, 1.2), 0.0)
        self.det = np.clip(blur(H, 1.0), 0, 0.032).astype(np.float32)
        fl = 0.0018 + 0.0012 * pnoise(shape, rng, m(0.04), m(0.4), 1.2)
        self.floor_r = np.clip(blur(fl.astype(np.float32), 1.0), 0, 0.004).astype(np.float32)

    def sample(self, field, s, t):
        nt, ns = field.shape
        x = np.asarray(s) / self.res
        y = (np.asarray(t) * self.t_scale) / self.res
        x0 = np.clip(np.floor(x).astype(int), 0, ns - 2)
        tx = np.clip(x - x0, 0, 1)
        y0 = np.floor(y).astype(int)
        ty = y - y0
        y0m, y1m = y0 % nt, (y0 + 1) % nt
        return (field[y0m, x0] * (1 - tx) * (1 - ty) + field[y0m, x0 + 1] * tx * (1 - ty)
                + field[y1m, x0] * (1 - tx) * ty + field[y1m, x0 + 1] * tx * ty)

    # ---------------------------------------------------------------- rings
    def base_ring(self, s):
        """Ring at path parameter s without relief: (N,3) points, (N,3) inward normals, (N,) w_ref, h_ref."""
        r = self.r
        hb = float(r.hole_blend(np.array([s]))[0])
        he = float(r.end_blend(np.array([s]))[0])
        prof = lerp(lerp(self.rh, self.rt, hb), self.re, he)
        w_ref, h_ref = prof[:, 0], prof[:, 1]
        H0 = lerp(tc.CROWN_HOLE_H, tc.CROWN_LANDING, hb)
        ss = np.full(self.N, s)
        fl = r.floor_z(ss, w_ref)
        cz = float(r.crown_z(np.array([s]))[0])
        b = smooth(0.5, 1.6, h_ref)
        z = (1 - b) * (fl + h_ref) + b * (cz - H0 + h_ref)
        c = r.centre(np.array([s]))[0]
        lat = r.lateral(np.array([s]))[0]
        P = np.stack([c[0] + w_ref * lat[0], c[1] + w_ref * lat[1], z], 1)
        # in-plane inward normal from the (w, z) polyline
        q = np.stack([w_ref, z], 1)
        tg = np.roll(q, -1, axis=0) - np.roll(q, 1, axis=0)
        nrm = np.stack([-tg[:, 1], tg[:, 0]], 1)
        nrm /= np.linalg.norm(nrm, axis=1, keepdims=True) + 1e-12
        cen = q.mean(0)
        sgn = np.sign(np.sum((cen - q) * nrm, axis=1))
        sgn[sgn == 0] = 1
        nrm *= sgn[:, None]
        Nn = np.stack([nrm[:, 0] * lat[0], nrm[:, 0] * lat[1], nrm[:, 1]], 1)
        return P, Nn, w_ref, h_ref

    def relief(self, s, P, w_ref, h_ref):
        r = self.r
        t = self.t_col
        ss = np.full(self.N, s)
        bulge = self.sample(self.bulge, ss, t)
        det = self.sample(self.det, ss, t)
        D_wall = np.clip(0.6 * bulge + det, 0, 0.04)
        D_floor = self.sample(self.floor_r, ss, t)
        aw = np.abs(w_ref)
        # stair: keep the crown band over the walking line smooth so the 2.10 m clear height holds
        if r.s_B - 0.4 <= s <= r.s_E + 0.3:
            lim = lerp(0.008, 0.04, smooth(0.25, 0.45, aw))
            D_wall = np.where(h_ref > 1.5, np.minimum(D_wall, lim), D_wall)
        # timber sets: little relief round them, walls pressed against the posts, ceiling resting on the cap
        D_press = np.zeros(self.N)
        for s_st in r.stations:
            ds = abs(s - s_st)
            if ds > 0.3:
                continue
            D_wall = np.minimum(D_wall, lerp(0.01, 0.04, smooth(0.12, 0.25, ds)))
            D_floor = np.minimum(D_floor, lerp(0.002, 0.004, smooth(0.12, 0.25, ds)))
            ws = float(smooth(0.15, 0.07, ds))
            wall = (h_ref > 0.08) & (h_ref < 1.95)
            D_press = np.maximum(D_press, np.where(wall, np.clip(aw - WALL_PRESS_W, 0, 0.04) * ws, 0))
            cap_top = self.cap_top(s_st, s)
            wc = float(smooth(0.13, 0.075, ds))
            ceil = h_ref >= 1.95
            D_press = np.maximum(D_press, np.where(ceil, np.clip(P[:, 2] - (cap_top - 0.02), 0, 0.04) * wc, 0))
        wf = smooth(0.09, 0.03, h_ref)
        D = wf * D_floor + (1 - wf) * np.maximum(D_wall, D_press)
        x = float(r.x_of(np.array([s]))[0])
        fade = float(smooth(0.30, 0.55, x) * smooth(r.s_F - 0.02, r.s_F - 0.35, s))
        return D * fade

    def cap_top(self, s_st, s):
        r = self.r
        c0 = float(r.crown_z(np.array([s_st]))[0])
        sl = float((r.crown_z(np.array([s_st + 0.01]))[0] - r.crown_z(np.array([s_st - 0.01]))[0]) / 0.02)
        return c0 - 0.005 + sl * (s - s_st)

    def grid(self, rows):
        R = len(rows)
        P = np.zeros((R, self.N, 3)); NN = np.zeros((R, self.N, 3)); D = np.zeros((R, self.N))
        for i, s in enumerate(rows):
            p, n, w_ref, h_ref = self.base_ring(s)
            d = self.relief(s, p, w_ref, h_ref)
            P[i] = p + n * d[:, None]
            NN[i] = n
            D[i] = d
        return P, NN, D

    # ---------------------------------------------------------------- lip
    def lip_rows(self, ring0):
        """Rows of the dug collar in front of the wall, ordered from the outer edge (X 0) to the tube start ring."""
        yz = ring0[:, 1:3]
        # outward in-plane normals of the start ring
        tg = np.roll(yz, -1, axis=0) - np.roll(yz, 1, axis=0)
        n = np.stack([tg[:, 1], -tg[:, 0]], 1)
        n /= np.linalg.norm(n, axis=1, keepdims=True)
        cen = np.array([0.0, 1.1])
        sg = np.sign(np.sum((yz - cen) * n, axis=1)); sg[sg == 0] = 1
        n *= sg[:, None]
        c = np.array([(tc.HOLE["y0"] + tc.HOLE["y1"]) / 2, (tc.HOLE["z0"] + tc.HOLE["z1"]) / 2])
        half = np.array([(tc.HOLE["y1"] - tc.HOLE["y0"]) / 2 + tc.LIP_OVER, (tc.HOLE["z1"] - tc.HOLE["z0"]) / 2 + tc.LIP_OVER])
        # outer point: march along the normal to the rounded outer rectangle
        lo, hi = np.zeros(len(yz)), np.full(len(yz), 0.6)
        for _ in range(40):
            mid = 0.5 * (lo + hi)
            inside = tc.rounded_rect_sdf(yz + n * mid[:, None], c, half, tc.LIP_CORNER_R) < 0
            lo = np.where(inside, mid, lo); hi = np.where(inside, hi, mid)
        width = hi + 0.002
        rng = np.random.default_rng(991)
        jit = blur(rng.standard_normal((1, len(yz))).astype(np.float32).repeat(4, 0), 2.0)[0]
        jit = 0.008 * jit / (np.abs(jit).max() + 1e-9)
        rows = []
        prof = [(1.0, 0.0)]   # (radial fraction, X) of the outer edge on the wall face
        for ph in LIP_PHI[::-1]:
            prof.append(((1 - math.cos(ph)) / 2, LIP_X0 - LIP_A * math.sin(ph)))
        for frac, X in prof[:-1]:
            bump = (0.6 + 0.4 * math.sin(math.pi * frac)) * jit * (frac > 0.05)
            off = width * frac + np.maximum(bump, 0) * (frac >= 0.999) + bump * (frac < 0.999)
            pts = yz + n * off[:, None]
            rows.append(np.stack([np.full(len(yz), X), pts[:, 0], pts[:, 1]], 1))
        rows.append(ring0.copy())
        return np.array(rows), width

    # ---------------------------------------------------------------- assembly
    def build(self, kind):
        r = self.r
        rows = self.rows_alcove() if kind == "alcove" else self.rows_gallery()
        P, NN, D = self.grid(rows)
        mb = MeshBuilder()
        N, f = self.N, self.f
        # orientation from one quad in the middle of the tube: the quad normal must point into the tube
        i, j = len(rows) // 2, N // 3
        nq = np.cross(P[i + 1, j] - P[i, j], P[i + 1, j + 1] - P[i, j])
        flip = float(np.dot(nq, NN[i, j])) < 0
        # floor island: columns 0..2f; earth island: 2f..N-1 then 0 again (the ring closes through it)
        fcols = np.arange(0, 2 * f + 1)
        ecols = np.concatenate([np.arange(2 * f, N), [0]])
        uv_f = relax_uv(P[:, fcols], 1.0, 300)
        uv_e = relax_uv(P[:, ecols], 1.0, 300)
        mb.grid(P[:, fcols], uv_f, 1, flip)
        mb.grid(P[:, ecols], uv_e, 0, flip)
        # lip: planar (Y, Z) metres
        lip, width = self.lip_rows(P[0])
        allc = np.concatenate([np.arange(N), [0]])
        L = lip[:, allc]
        mb.grid(L, relax_uv(L, 1.0, 400), 0, flip)
        lip_vert_count = (len(lip) - 1) * len(allc)
        info = dict(rows=len(rows), ring=N, lip_width_min=float(width.min()), lip_width_max=float(width.max()),
                    relief_max=float(D.max()))
        self.last_grid = (rows, P, NN, D)
        if kind == "alcove":
            self._dome_and_props(mb, rows, P, NN, flip, info)
        return mb, info

    def _dome_and_props(self, mb, rows, P, NN, flip, info):
        r = self.r
        s_d0 = rows[-1]
        ring = P[-1]
        z_floor = float(r.floor_z(np.array([s_d0]), 0.0)[0])
        cen = np.array([ring[:, 0].mean(), r.centre(np.array([s_d0]))[0][1], z_floor + 1.05])
        K = 7
        phis = np.linspace(0, math.pi / 2, K + 1)[1:]
        rng = np.random.default_rng(3141)
        # end-face scoops: a small raster in (Y, Z)
        res = 0.01
        ny, nz = 180, 240
        Hh = np.full((nz, ny), 0.018, np.float32)
        Lb = Hh.copy()
        for _ in range(420):
            a = rng.uniform(0.04, 0.075) / res
            stamp(Hh, None, Lb, rng.uniform(0, ny), rng.uniform(0, nz), a, a * rng.uniform(0.55, 0.75),
                  rng.uniform(-0.5, 0.5), rng.uniform(-0.3, 0.3), 0.014 * rng.uniform(0.7, 1.2), 0.005, 0.0)
        Hh = np.clip(blur(Hh, 1.0), 0, 0.03)

        def dome_relief(y, z):
            iy = np.clip(((y + 0.9) / res).astype(int), 0, ny - 1)
            iz = np.clip(((z - z_floor + 0.1) / res).astype(int), 0, nz - 1)
            return Hh[iz, iy]
        drows = [ring]
        sig_list = []
        for ph in phis:
            sig = math.cos(ph) if ph < phis[-1] else 0.10
            sig_list.append(sig)
            q = cen + sig * (ring - cen)
            q[:, 0] = ring[:, 0] + DOME_DEPTH * math.sin(ph)
            fade = float(smooth(1.0, 0.75, sig))
            q[:, 0] -= dome_relief(q[:, 1], q[:, 2]) * fade
            drows.append(q)
        drows = np.array(drows)
        allc = np.concatenate([np.arange(self.N), [0]])
        Dg = drows[:, allc]
        mb.grid(Dg, np.stack([Dg[..., 1], Dg[..., 2]], -1), 0, flip)
        # centre fan
        last = drows[-1]
        apex = np.array([last[:, 0].mean() + 0.005, cen[1], cen[2]])
        for j in range(self.N):
            a, b = last[j], last[(j + 1) % self.N]
            base = mb.add(np.array([a, b, apex]), np.array([[a[1], a[2]], [b[1], b[2]], [apex[1], apex[2]]]))
            n = np.cross(b - a, apex - a)
            if n[0] < 0:
                mb.tri(base, base + 1, base + 2, 0)
            else:
                mb.tri(base, base + 2, base + 1, 0)
        info["end_face_x"] = float(apex[0])
        self.dome = (drows, apex)
        # loose earth heap against the end face, 25 cm high, rim buried 1.5 cm in the floor
        hx, hy = 1.27, float(cen[1]) + 0.04
        nr, na = 8, 24
        rr = np.linspace(0, 1, nr + 1)
        aa = np.linspace(0, 2 * math.pi, na + 1)
        R_, A_ = np.meshgrid(rr, aa, indexing="ij")
        ax, ay = 0.34, 0.50
        X = hx + ax * R_ * np.cos(A_)
        Y = hy + ay * R_ * np.sin(A_)
        lump = 0.025 * np.sin(5 * A_ + 1.3) * np.sin(math.pi * R_) + 0.012 * np.sin(11 * A_ + 0.4) * R_
        Z = z_floor - 0.015 + (0.25 + 0.015) * (1 - R_ ** 2) ** 0.85 + lump * (1 - R_ ** 2)
        Z[0, :] = z_floor + 0.25
        Hp = np.stack([X, Y, Z], -1)
        uvh = relax_uv(np.stack([X, Y, Z], -1), 1.0, 400)
        nq = np.cross(Hp[1, 0] - Hp[0, 0], Hp[1, 1] - Hp[0, 0])
        mb.grid(Hp, uvh, 0, nq[2] < 0)
        info["heap_top"] = float(Z.max() - z_floor)
        # table spoon stuck in the end face at shoulder height, handle out
        self._spoon(mb, s_d0, z_floor)

    def _spoon(self, mb, s_d0, z_floor):
        drows, apex = self.dome
        # face point: march along -X from inside to find where the dome surface is at (y, z)
        y_s, z_s = -0.24, z_floor + 1.40
        # nearest dome vertex in YZ gives the face X there
        allp = drows.reshape(-1, 3)
        d = np.hypot(allp[:, 1] - y_s, allp[:, 2] - z_s)
        x_face = float(allp[np.argsort(d)[:6], 0].mean())
        tilt = math.radians(14)
        ax = np.array([-math.cos(tilt), 0.12, -math.sin(tilt)]); ax /= np.linalg.norm(ax)
        side = np.cross(ax, [0, 0, 1.0]); side /= np.linalg.norm(side)
        up = np.cross(side, ax)
        origin = np.array([x_face, y_s, z_s])
        # handle: u from -0.035 (in the earth) to 0.135, flat section with width and thickness profile
        us = np.linspace(-0.035, 0.150, 12)
        wid = np.interp(us, [-0.035, 0.0, 0.05, 0.12, 0.150], [0.009, 0.010, 0.013, 0.024, 0.019])
        thk = 0.0024
        ring = []
        for u, wv in zip(us, wid):
            bend = 0.010 * (u / 0.150) ** 2
            c = origin + ax * u + up * bend
            ring.append([c + side * wv / 2 + up * thk / 2, c - side * wv / 2 + up * thk / 2,
                         c - side * wv / 2 - up * thk / 2, c + side * wv / 2 - up * thk / 2])
        ring.append(ring[-1])
        Rg = np.array(ring[:-1])
        cols = np.concatenate([np.arange(4), [0]])
        G = Rg[:, cols]
        uv = np.stack([np.repeat(us[:, None], 5, 1), np.tile(np.array([0, 0.01, 0.02, 0.03, 0.04]), (len(us), 1))], -1)
        nq = np.cross(G[1, 0] - G[0, 0], G[1, 1] - G[0, 0])
        outward = (G[0, 0] + G[0, 1]) / 2 - (G[0, 0] + G[0, 2]) / 2
        mb.grid(G, uv, 2, float(np.dot(nq, G[0, 0] - G[0].mean(0))) < 0)
        # end cap of the handle
        e = Rg[-1]
        b = mb.add(e, [[0, 0], [0.02, 0], [0.02, 0.003], [0, 0.003]])
        n = np.cross(e[1] - e[0], e[2] - e[0])
        if np.dot(n, ax) > 0:
            mb.tri(b, b + 1, b + 2, 2); mb.tri(b, b + 2, b + 3, 2)
        else:
            mb.tri(b, b + 2, b + 1, 2); mb.tri(b, b + 3, b + 2, 2)
        # bowl, buried in the face: shallow elliptical dish behind the neck
        nu, nv = 6, 10
        bu = np.linspace(0, 1, nu + 1)
        bv = np.linspace(0, 2 * math.pi, nv + 1)
        BU, BV = np.meshgrid(bu, bv, indexing="ij")
        a_, b_ = 0.034, 0.022
        cb = origin + ax * (-0.035 - a_)
        pts = (cb[None, None, :] + ax[None, None, :] * (a_ * BU * np.cos(BV))[..., None]
               + side[None, None, :] * (b_ * BU * np.sin(BV))[..., None]
               + up[None, None, :] * (0.008 * (1 - BU ** 2))[..., None] * -1)
        mb.grid(pts, np.stack([BU * 0.03, BV * 0.005], -1), 2, False)
        self.spoon_info = dict(face_x=x_face, tip=(origin + ax * 0.150).tolist(), axis=ax.tolist())


# ---------------------------------------------------------------------------------------------------- collision
def col_profile(tube):
    """Subset of the ring columns for the smooth collision tube."""
    N, f = tube.N, tube.f
    keep = [0, f, 2 * f]
    keep += list(range(2 * f + 3, N - 2, 3))
    return np.array(sorted(set(keep)))


def build_col(tube, kind):
    r = tube.r
    cols = col_profile(tube)
    rows = []   # (s, floor level)
    s_end = (DOME_S0_X - tc.X_A + DOME_DEPTH) if kind == "alcove" else r.s_F
    flat_end = min(r.s_B, s_end)
    for s in np.linspace(0.0, min(0.95, flat_end), 9):
        rows.append((s, None))
    for s in np.linspace(0.95, flat_end, max(2, int((flat_end - 0.95) / 0.3) + 1))[1:]:
        rows.append((s, None))
    if kind == "gallery":
        for k in range(tc.N_RISERS):
            sr = r.riser_s0[k] + 0.5 * tc.D_RISER
            rows.append((sr, -tc.RISER * k))
            rows.append((sr, -tc.RISER * (k + 1)))
        for s in np.linspace(r.riser_s0[-1] + 0.5 * tc.D_RISER, r.s_F, 9)[1:]:
            rows.append((s, None))
    mb = MeshBuilder()
    rings = []
    for s, lev in rows:
        hb = float(r.hole_blend(np.array([s]))[0])
        he = float(r.end_blend(np.array([s]))[0])
        prof = lerp(lerp(tube.rh, tube.rt, hb), tube.re, he)[cols]
        w_ref, h_ref = prof[:, 0], prof[:, 1]
        H0 = lerp(tc.CROWN_HOLE_H, tc.CROWN_LANDING, hb)
        if lev is None:
            fl = float(tc.SILL * (1 - hb) + r.tread_level(np.array([s]))[0])
        else:
            fl = lev
        cz = float(r.crown_z(np.array([s]))[0])
        b = smooth(0.5, 1.6, h_ref)
        z = (1 - b) * (fl + h_ref) + b * (cz - H0 + h_ref)
        c = r.centre(np.array([s]))[0]
        lat = r.lateral(np.array([s]))[0]
        x0 = tc.X_A if s == 0.0 else None
        P = np.stack([c[0] + w_ref * lat[0], c[1] + w_ref * lat[1], z], 1)
        if s == 0.0:
            P[:, 0] = tc.X_A
        rings.append(P)
    G = np.array(rings)
    allc = np.concatenate([np.arange(len(cols)), [0]])
    G2 = G[:, allc]
    mid = len(rings) // 2
    # orientation: normal toward the ring centroid
    cen = G[mid].mean(0)
    nq = np.cross(G2[mid + 1, 1] - G2[mid, 1], G2[mid + 1, 2] - G2[mid, 1])
    flip = float(np.dot(nq, cen - G2[mid, 1])) < 0
    mb.grid(G2, np.stack([G2[..., 0], G2[..., 2]], -1), 0, flip)
    if kind == "alcove":
        last = G[-1]
        apex = last.mean(0)
        for j in range(len(cols)):
            a, b_ = last[j], last[(j + 1) % len(cols)]
            base = mb.add(np.array([a, b_, apex]), np.zeros((3, 2)))
            n = np.cross(b_ - a, apex - a)
            if n[0] < 0:
                mb.tri(base, base + 1, base + 2, 0)
            else:
                mb.tri(base, base + 2, base + 1, 0)
    return mb


def build_breach_col():
    mb = MeshBuilder()
    h = tc.BREACH_HOLE
    p = tc.PANEL
    x0, x1 = tc.BRICK_FRONT_BREACH, tc.BRICK_BACK_BREACH
    z0 = tc.Z_E
    for (ya, yb, za, zb) in ((p["y0"], h["y0"], z0, p["z1"]), (h["y1"], p["y1"], z0, p["z1"]), (h["y0"], h["y1"], h["z1"], p["z1"])):
        C = [(x, y, z) for x in (x0, x1) for y in (ya, yb) for z in (za, zb)]
        mb.box(C, 0)
    return mb


# ---------------------------------------------------------------------------------------------------- timbers
def hewn(mb, p0, p1, e1, e2, h1, h2, rng, mat=0, ring_step=0.22, chamfer=0.014):
    """Hewn timber from p0 to p1, section 2*h1 x 2*h2 along e1/e2 with chamfered arrises and axe irregularity."""
    p0, p1 = np.asarray(p0, float), np.asarray(p1, float)
    L = np.linalg.norm(p1 - p0)
    ax = (p1 - p0) / L
    n_r = max(2, int(math.ceil(L / ring_step)))
    us = np.linspace(0, 1, n_r + 1)
    sec = np.array([[h1 - chamfer, h2], [-(h1 - chamfer), h2], [-h1, h2 - chamfer], [-h1, -(h2 - chamfer)],
                    [-(h1 - chamfer), -h2], [h1 - chamfer, -h2], [h1, -(h2 - chamfer)], [h1, h2 - chamfer]])
    rings = []
    for k, u in enumerate(us):
        j = rng.normal(0, 0.0025, (8, 2)) if 0 < k < n_r else rng.normal(0, 0.001, (8, 2))
        sc = sec + j
        c = p0 + ax * L * u
        rings.append(c[None, :] + sc[:, 0:1] * e1[None, :] + sc[:, 1:2] * e2[None, :])
    G = np.array(rings)
    cols = np.concatenate([np.arange(8), [0]])
    G2 = G[:, cols]
    per = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(np.concatenate([sec, sec[:1]]), axis=0), axis=1))])
    uv = np.stack([np.repeat((us * L)[:, None], 9, 1), np.tile(per, (len(us), 1))], -1)
    nq = np.cross(G2[1, 0] - G2[0, 0], G2[1, 1] - G2[0, 0])
    out = G2[0, 0] - G[0].mean(0)
    mb.grid(G2, uv, mat, float(np.dot(nq, out)) < 0)
    for ring, sign in ((G[0], -1), (G[-1], 1)):
        c = ring.mean(0)
        b = mb.add(np.vstack([ring, c]), np.vstack([sec, [0, 0]]))
        for q in range(8):
            a_, b_ = b + q, b + (q + 1) % 8
            n = np.cross(ring[(q + 1) % 8] - ring[q], c - ring[q])
            if np.dot(n, ax * sign) > 0:
                mb.tri(a_, b_, b + 8, mat)
            else:
                mb.tri(a_, b + 8, b_, mat)


def build_timbers(tube):
    r = tube.r
    mb = MeshBuilder()
    rng = np.random.default_rng(2718)
    info = []
    for s_st in r.stations:
        c = r.centre(np.array([s_st]))[0]
        t2 = r.tangent(np.array([s_st]))[0]
        lat2 = r.lateral(np.array([s_st]))[0]
        t3 = np.array([t2[0], t2[1], 0.0])
        lat = np.array([lat2[0], lat2[1], 0.0])
        up = np.array([0, 0, 1.0])
        top_c = tube.cap_top(s_st, s_st)
        sl = (tube.cap_top(s_st, s_st + 0.01) - top_c) / 0.01
        e2 = t3 + sl * up; e2 /= np.linalg.norm(e2)
        e3 = up - sl * t3; e3 /= np.linalg.norm(e3)
        cap_c = np.array([c[0], c[1], top_c]) - CAP_HALF * e3
        hw = 0.80
        hewn(mb, cap_c - lat * hw, cap_c + lat * hw, e2, e3, CAP_HALF, CAP_HALF, rng)
        z_bot_plane = top_c - 2 * CAP_HALF / e3[2]
        posts = []
        for side in (-1, 1):
            w_c = side * (POST_OUTER_W - CAP_HALF)
            base = np.array([c[0], c[1], 0]) + lat * w_c
            ss = np.array([s_st - CAP_HALF, s_st + CAP_HALF, s_st, s_st - CAP_HALF, s_st + CAP_HALF])
            ww = np.array([w_c - CAP_HALF, w_c - CAP_HALF, w_c, w_c + CAP_HALF, w_c + CAP_HALF])
            z_floor = float(r.floor_z(ss, ww).min())
            z_bot = z_floor - 0.02
            z_top = z_bot_plane + CAP_HALF * abs(sl) + 0.012
            hewn(mb, base + up * z_bot, base + up * z_top, t3, lat, CAP_HALF * 0.96, CAP_HALF * 0.96, rng)
            posts.append(dict(w=float(w_c), z_bot=float(z_bot), z_top=float(z_top), floor=z_floor))
        info.append(dict(s=float(s_st), cap_top=float(top_c), cap_bottom=float(z_bot_plane), posts=posts,
                         floor_walk=float(r.floor_z(np.array([s_st]), 0.0)[0])))
    return mb, info


# ---------------------------------------------------------------------------------------------------- cable and bulbs
def tube_mesh(mb, pts, radius, sides, mat, close_ends=False):
    pts = np.asarray(pts, float)
    tg = np.gradient(pts, axis=0)
    tg /= np.linalg.norm(tg, axis=1, keepdims=True)
    ref = np.array([0, 0, 1.0])
    rings = []
    for p, t in zip(pts, tg):
        a = np.cross(t, ref)
        if np.linalg.norm(a) < 1e-6:
            a = np.cross(t, [1, 0, 0])
        a /= np.linalg.norm(a)
        b = np.cross(t, a)
        ang = np.linspace(0, 2 * math.pi, sides + 1)[:-1]
        rings.append(p + radius * (np.cos(ang)[:, None] * a + np.sin(ang)[:, None] * b))
    G = np.array(rings)
    cols = np.concatenate([np.arange(sides), [0]])
    G2 = G[:, cols]
    arc = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(pts, axis=0), axis=1))])
    uv = np.stack([np.repeat(arc[:, None], sides + 1, 1), np.tile(np.linspace(0, 2 * math.pi * radius, sides + 1), (len(pts), 1))], -1)
    nq = np.cross(G2[1, 0] - G2[0, 0], G2[1, 1] - G2[0, 0])
    mb.grid(G2, uv, mat, float(np.dot(nq, G2[0, 0] - pts[0])) < 0)
    if close_ends:
        for ring, p, sign in ((G[0], pts[0], -1), (G[-1], pts[-1], 1)):
            b = mb.add(np.vstack([ring, p]), np.zeros((sides + 1, 2)))
            for q in range(sides):
                n = np.cross(ring[(q + 1) % sides] - ring[q], p - ring[q])
                d = tg[0] if sign < 0 else tg[-1]
                if np.dot(n, d * sign) > 0:
                    mb.tri(b + q, b + (q + 1) % sides, b + sides, mat)
                else:
                    mb.tri(b + q, b + sides, b + (q + 1) % sides, mat)


def build_cable(tube, timbers_info, ceil_fn):
    """ceil_fn(x, y, z) -> Z of the gallery surface straight above (x, y, z): the real, relief-carrying ceiling."""
    r = tube.r
    mb = MeshBuilder()
    rings_info = {}

    def at(s, w, z):
        c = r.centre(np.array([s]))[0]
        lat = r.lateral(np.array([s]))[0]
        return np.array([c[0] + w * lat[0], c[1] + w * lat[1], z])

    def ceil_base(s, w):
        p, n, w_ref, h_ref = tube.base_ring(s)
        sel = (h_ref > 1.5) & (w_ref > 0)
        return float(np.interp(w, w_ref[sel][::-1] if w_ref[sel][0] > w_ref[sel][-1] else w_ref[sel],
                               p[sel, 2][::-1] if w_ref[sel][0] > w_ref[sel][-1] else p[sel, 2]))
    supports = []   # (point, kind)
    # start: the cellar's feed comes through the hole just under its lintel
    supports.append((np.array([tc.X_A + 0.04, CABLE_W, tc.SILL + tc.CROWN_HOLE_H - 0.03]), "start"))
    nails = []
    for s in (0.62, 1.22):
        p0 = at(s, CABLE_W, 1.5)
        zc = ceil_fn(p0[0], p0[1], p0[2])
        head = at(s, CABLE_W, zc - 0.022)
        nails.append(("earth", head, np.array([0, 0, 1.0])))
        supports.append((head - np.array([0, 0, 0.002 + CABLE_R]), "nail"))
    for ti in timbers_info:
        s_st = ti["s"]
        t2 = r.tangent(np.array([s_st]))[0]
        t3 = np.array([t2[0], t2[1], 0.0])
        cap_mid = 0.5 * (ti["cap_top"] + ti["cap_bottom"])
        face = at(s_st, CABLE_W, cap_mid) - t3 * CAP_HALF
        tip = face - t3 * 0.022
        nails.append(("cap", tip, t3))
        supports.append((tip + t3 * 0.006 - np.array([0, 0, 0.002 + CABLE_R]), "nail"))
    s_end_nail = r.stations[-1] + 0.95
    p0 = at(s_end_nail, CABLE_W, -4.0)
    zc = ceil_fn(p0[0], p0[1], p0[2])
    head = at(s_end_nail, CABLE_W, zc - 0.022)
    nails.append(("earth", head, np.array([0, 0, 1.0])))
    supports.append((head - np.array([0, 0, 0.002 + CABLE_R]), "nail"))
    s_end = r.s_F - 0.30
    p0 = at(s_end - 0.08, CABLE_W, -4.0)
    zc0 = ceil_fn(p0[0], p0[1], p0[2])
    supports.append((at(s_end - 0.08, CABLE_W, zc0 - 0.03), "bend"))
    p0 = at(s_end, CABLE_W + 0.02, -4.0)
    zc = ceil_fn(p0[0], p0[1], p0[2])
    supports.append((at(s_end, CABLE_W + 0.02, zc + 0.02), "end"))
    def spans(sup):
        pts_, owner = [sup[0][0]], [0]
        for q_i, ((p0, k0), (p1, k1)) in enumerate(zip(sup[:-1], sup[1:])):
            L = np.linalg.norm(p1 - p0)
            n = max(3, int(math.ceil(L / 0.12)))
            sag = 0.0 if k1 in ("end", "bend") else 0.02 + 0.018 * L
            for i in range(1, n + 1):
                u = i / n
                q = p0 + (p1 - p0) * u
                q[2] -= 4 * sag * u * (1 - u)
                pts_.append(q)
                owner.append(q_i)
        return np.array(pts_), owner
    # where the ceiling bends (top of the stair, foot of the stair) a straight span would cut into the earth: add an
    # earth nail at the worst point until every point keeps 2 cm under the real ceiling
    for _ in range(12):
        pts, owner = spans(supports)
        worst, wi = 1.0, -1
        for i, q in enumerate(pts):
            if q[0] < 0.05 or i >= len(pts) - 4:
                continue
            gap = ceil_fn(q[0], q[1], q[2] - 0.3) - q[2]
            if gap < worst:
                worst, wi = gap, i
        if worst >= 0.015:
            break
        q = pts[wi]
        if min(np.linalg.norm(q[:2] - sp_[0][:2]) for sp_ in supports) < 0.05:
            log("WARN cable: point at X %.2f keeps only %.3f m under the ceiling next to a support; left as is" % (q[0], worst))
            break
        zc = ceil_fn(q[0], q[1], q[2] - 0.3)
        head = np.array([q[0], q[1], zc - 0.022])
        nails.append(("earth", head, np.array([0, 0, 1.0])))
        supports.insert(owner[wi] + 1, (head - np.array([0, 0, 0.002 + CABLE_R]), "nail"))
        log("cable: extra earth nail at X %.2f (gap was %.3f m)" % (q[0], worst))
    pts = np.array(pts)
    tube_mesh(mb, pts, CABLE_R, 6, 0, close_ends=True)
    # nails (metal)
    for kind, tip, d in nails:
        if kind == "earth":
            shank = [tip, tip + d * 0.06]
        else:
            shank = [tip, tip + d * 0.06]
        tube_mesh(mb, np.array(shank), 0.0018, 5, 1, close_ends=True)
        tube_mesh(mb, np.array([tip - d * 0.0015, tip + d * 0.0005]), 0.0042, 6, 1, close_ends=True)
    # bulb drops at even spacing along the cable
    arc = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(pts, axis=0), axis=1))])
    sup_arc = [float(arc[np.argmin(np.linalg.norm(pts - p, axis=1))]) for p, k in supports]
    bulbs = []
    for i in range(5):
        a = arc[-1] * (i + 0.5) / 5
        while min(abs(a - x) for x in sup_arc) < 0.22:
            a += 0.05
        p = np.array([np.interp(a, arc, pts[:, k]) for k in range(3)])
        top = p - np.array([0, 0, CABLE_R * 0.5])
        bottom = top - np.array([0, 0, 0.10])
        tube_mesh(mb, np.array([top + [0, 0, 0.004], bottom]), 0.0028, 6, 0, close_ends=True)
        sock_top, sock_bot = bottom + [0, 0, 0.003], bottom - np.array([0, 0, 0.045])
        tube_mesh(mb, np.array([sock_top, sock_bot]), 0.017, 8, 0, close_ends=True)
        bulbs.append(sock_bot.copy())
    return mb, dict(points=len(pts), length=float(arc[-1]), supports=len(supports)), bulbs, pts


def build_bulb(sock_bot):
    """Bare A-shape bulb hanging from the socket; centre (light position) 5 cm below the socket."""
    mb = MeshBuilder()
    prof = np.array([[0.0115, 0.0], [0.0125, -0.012], [0.017, -0.026], [0.026, -0.042], [0.030, -0.058],
                     [0.028, -0.072], [0.020, -0.086], [0.0, -0.094]])
    seg = 12
    ang = np.linspace(0, 2 * math.pi, seg + 1)
    rings = []
    for rr, zz in prof[:-1]:
        rings.append(np.stack([sock_bot[0] + rr * np.cos(ang), sock_bot[1] + rr * np.sin(ang), np.full(seg + 1, sock_bot[2] + zz + 0.002)], 1))
    G = np.array(rings)
    uv = np.stack([np.tile(ang / (2 * math.pi) * 0.19, (len(rings), 1)), np.repeat(-prof[:-1, 1:2], seg + 1, 1)], -1)
    nq = np.cross(G[1, 0] - G[0, 0], G[1, 1] - G[0, 0])
    out = np.array([1.0, 0, 0])
    mb.grid(G, uv, 0, float(np.dot(nq, G[1, 0] - np.array([sock_bot[0], sock_bot[1], G[1, 0, 2]]))) < 0)
    tipz = sock_bot[2] + prof[-1, 1] + 0.002
    last = G[-1]
    b = mb.add(np.vstack([last[:-1], [sock_bot[0], sock_bot[1], tipz]]), np.zeros((seg + 1, 2)))
    for q in range(seg):
        a_, c_ = last[q], last[(q + 1) % seg]
        n = np.cross(c_ - a_, np.array([sock_bot[0], sock_bot[1], tipz]) - a_)
        if n[2] < 0:
            mb.tri(b + q, b + (q + 1) % seg, b + seg, 0)
        else:
            mb.tri(b + q, b + seg, b + (q + 1) % seg, 0)
    first = G[0]
    topc = np.array([sock_bot[0], sock_bot[1], first[0, 2]])
    b = mb.add(np.vstack([first[:-1], topc]), np.zeros((seg + 1, 2)))
    for q in range(seg):
        a_, c_ = first[q], first[(q + 1) % seg]
        n = np.cross(c_ - a_, topc - a_)
        if n[2] > 0:
            mb.tri(b + q, b + (q + 1) % seg, b + seg, 0)
        else:
            mb.tri(b + q, b + seg, b + (q + 1) % seg, 0)
    centre = np.array([sock_bot[0], sock_bot[1], sock_bot[2] - 0.05])
    return mb, centre


def build_marker(c):
    mb = MeshBuilder()
    h = 0.02
    C = [(c[0] + sx * h, c[1] + sy * h, c[2] + sz * h) for sx in (-1, 1) for sy in (-1, 1) for sz in (-1, 1)]
    mb.box(C, 0)
    return mb


# ---------------------------------------------------------------------------------------------------- bricks
def section_at_F(tube):
    p, n, w_ref, h_ref = tube.base_ring(tube.r.s_F)
    return p[:, 1:3], n[:, 1:3]


def upsample_closed(poly, k):
    out = []
    for i in range(len(poly)):
        a, b = poly[i], poly[(i + 1) % len(poly)]
        for j in range(k):
            out.append(a + (b - a) * j / k)
    return np.array(out)


def poly_offset(poly, d):
    """Offset a closed polygon along its in-plane normals; d > 0 shrinks (inward)."""
    tg = np.roll(poly, -1, axis=0) - np.roll(poly, 1, axis=0)
    n = np.stack([-tg[:, 1], tg[:, 0]], 1)
    n /= np.linalg.norm(n, axis=1, keepdims=True)
    cen = poly.mean(0)
    sg = np.sign(np.sum((cen - poly) * n, axis=1)); sg[sg == 0] = 1
    return poly + n * (sg * d)[:, None], n * sg[:, None]


def brick_box(mb, y0, y1, z0, z1, x_front, x_back, mat, rng, sides=(True, True, True, True), jit=True):
    """Protruding brick: front quad at x_front (faces -X) and the four sides back to x_back."""
    dx = rng.uniform(0, 0.002) if jit else 0.0
    xf = x_front + dx
    F = np.array([[xf, y0, z0], [xf, y1, z0], [xf, y1, z1], [xf, y0, z1]])
    uvF = tc.brick_uv(F[:, 1], F[:, 2])
    b = mb.add(F, uvF)
    mb.tri(b, b + 2, b + 1, mat); mb.tri(b, b + 3, b + 2, mat)   # normal -X
    edges = [((0, 1), np.array([0, 0, -1.0])), ((1, 2), np.array([0, 1.0, 0])), ((2, 3), np.array([0, 0, 1.0])), ((3, 0), np.array([0, -1.0, 0]))]
    for on, ((i, j), nrm) in zip(sides, edges):
        if not on:
            continue
        a, c = F[i], F[j]
        Q = np.array([a, c, [x_back, c[1], c[2]], [x_back, a[1], a[2]]])
        inset = -nrm[1:] * 0.003
        uv = tc.brick_uv(Q[:, 1] + inset[0], Q[:, 2] + inset[1])
        bb = mb.add(Q, uv)
        n = np.cross(Q[1] - Q[0], Q[2] - Q[0])
        if np.dot(n, nrm) > 0:
            mb.tri(bb, bb + 1, bb + 2, mat); mb.tri(bb, bb + 2, bb + 3, mat)
        else:
            mb.tri(bb, bb + 2, bb + 1, mat); mb.tri(bb, bb + 3, bb + 2, mat)


def crust(mb, poly, X_face, mat, rng, col_weight=None, up=2):
    """Earth crust round the brick face: emerges from the tube wall 5-6 cm before the face and lies on the bricks."""
    P = upsample_closed(poly, up)
    _, n_in = poly_offset(P, 0.0)
    m = len(P)
    rag = blur(rng.standard_normal((1, m)).astype(np.float32).repeat(4, 0), 1.2)[0]
    rag = (rag - rag.min()) / (rag.max() - rag.min() + 1e-9)
    wc = 0.045 + 0.12 * rag ** 1.3
    lump = blur(rng.standard_normal((1, m)).astype(np.float32).repeat(4, 0), 1.0)[0]
    lump = 0.012 * np.clip(lump / (np.abs(lump).max() + 1e-9), -1, 1)
    tp = np.ones(m) if col_weight is None else col_weight(P)
    prof = [(-0.014, X_face - 0.060), (0.004, X_face - 0.035), (0.022, X_face - 0.015)]
    rows = []
    for rin, X in prof:
        rr = lerp(-0.014, rin, tp)
        q = P + n_in * rr[:, None]
        rows.append(np.stack([np.full(m, X), q[:, 0], q[:, 1]], 1))
    mid = 0.04 + 0.4 * (wc - 0.06)
    for rin, X in ((mid, X_face - 0.005 - np.abs(lump)), (wc, np.full(m, X_face - 0.0015))):
        rr = lerp(-0.014, rin, tp)
        q = P + n_in * rr[:, None]
        rows.append(np.stack([X, q[:, 0], q[:, 1]], 1))
    G = np.array(rows)
    cols = np.concatenate([np.arange(m), [0]])
    G2 = G[:, cols]
    per = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(G2[0, :, 1:], axis=0), axis=1))])
    prf = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(G2[:, 0], axis=0), axis=1))])
    uv = np.stack([np.tile(per, (len(rows), 1)), np.repeat(prf[:, None], len(cols), 1)], -1)
    # desired normal: toward -X and inward
    i, j = 3, m // 4
    nq = np.cross(G2[i + 1, j] - G2[i, j], G2[i, j + 1] - G2[i, j])
    flip = nq[0] > 0
    mb.grid(G2, uv, mat, flip)
    return float(wc.min()), float(wc.max())


def build_end_brick(tube):
    rng = np.random.default_rng(1871)
    mb = MeshBuilder()
    poly, _ = section_at_F(tube)
    inner, _ = poly_offset(poly, 0.04)
    p = tc.PANEL
    xm = tc.BRICK_FRONT_END + tc.MORTAR_RECESS
    Q = np.array([[xm, p["y0"], p["z0"]], [xm, p["y1"], p["z0"]], [xm, p["y1"], p["z1"]], [xm, p["y0"], p["z1"]]])
    b = mb.add(Q, tc.brick_uv(Q[:, 1], Q[:, 2]))
    mb.tri(b, b + 2, b + 1, 0); mb.tri(b, b + 3, b + 2, 0)
    hj = tc.JOINT / 2
    n_b = 0
    for k, i, y0, y1, z0, z1 in tc.brick_cells(p["y0"], p["y1"], p["z0"], p["z1"]):
        by0, by1, bz0, bz1 = max(y0 + hj, p["y0"]), min(y1 - hj, p["y1"]), max(z0 + hj, p["z0"]), min(z1 - hj, p["z1"])
        if by1 - by0 < 0.02 or bz1 - bz0 < 0.02:
            continue
        sp = np.array([[yy, zz] for yy in (by0, (by0 + by1) / 2, by1) for zz in (bz0, (bz0 + bz1) / 2, bz1)])
        if not tc.point_in_poly(sp, inner).any():
            continue
        brick_box(mb, by0, by1, bz0, bz1, tc.BRICK_FRONT_END, xm, 0, rng)
        n_b += 1
    wmin, wmax = crust(mb, poly, tc.BRICK_FRONT_END, 1, rng)
    return mb, dict(bricks=n_b, crust_width=(wmin, wmax))


def build_breach(tube):
    rng = np.random.default_rng(1872)
    mb = MeshBuilder()
    poly, _ = section_at_F(tube)
    inner_poly, _ = poly_offset(poly, 0.006)
    h = tc.BREACH_HOLE
    p = dict(tc.PANEL); p["z0"] = tc.Z_E
    xf, xb = tc.BRICK_FRONT_BREACH, tc.BRICK_BACK_BREACH
    xm = xf + tc.MORTAR_RECESS

    def poly_side(z, side):
        """Inner section edge (Y) at height z on the left (-1, south) or right (+1, north) side."""
        ys = []
        pts = inner_poly
        for a, b_ in zip(pts, np.roll(pts, -1, axis=0)):
            if (a[1] - z) * (b_[1] - z) <= 0 and abs(b_[1] - a[1]) > 1e-9:
                ys.append(a[0] + (z - a[1]) * (b_[0] - a[0]) / (b_[1] - a[1]))
        if not ys:
            return None
        return min(ys) if side < 0 else max(ys)
    # opening outline: jagged sides (inside the tunnel section), stepped top along brick courses
    zs = np.arange(h["z0"], h["z1"] + 1e-6, tc.PITCH_H / 2)
    zs[-1] = h["z1"]
    jag = blur(rng.standard_normal((4, len(zs) * 2)).astype(np.float32), 1.0)
    left, right = [], []
    for q, z in enumerate(zs):
        zz = max(z, h["z0"] + 0.004)
        pl, pr = poly_side(zz, -1), poly_side(zz, 1)
        jl = float(np.clip(0.02 * jag[0, q], -0.01, 0.03))
        jr = float(np.clip(0.02 * jag[1, q], -0.01, 0.03))
        yl = max(h["y0"] - jl, pl if pl is not None else h["y0"])
        yr = min(h["y1"] + jr, pr if pr is not None else h["y1"])
        left.append((yl, z)); right.append((yr, z))
    # top: per brick column the hole ends 0..2 courses above z1 (stepped, ragged), never closer than 4 cm to the crown
    cols_y = np.arange(right[-1][0], left[-1][0] - 1e-6, -tc.PITCH_L / 2)
    top = []
    kz = math.ceil((h["z1"] - tc.BRICK_TEX_Z0) / tc.PITCH_H)

    def poly_top(ya, yb):
        zs_ = []
        for yy in np.linspace(ya, yb, 5):
            hits = []
            for a, b_ in zip(inner_poly, np.roll(inner_poly, -1, axis=0)):
                if (a[0] - yy) * (b_[0] - yy) <= 0 and abs(b_[0] - a[0]) > 1e-9:
                    hits.append(a[1] + (yy - a[0]) * (b_[1] - a[1]) / (b_[0] - a[0]))
            zs_.append(max(hits))
        return min(zs_)
    for q, y in enumerate(cols_y):
        steps = int(rng.integers(0, 2)) if 0 < q < len(cols_y) - 1 else 0
        zt = tc.BRICK_TEX_Z0 + (kz + steps) * tc.PITCH_H
        y_next = cols_y[q + 1] if q + 1 < len(cols_y) else left[-1][0]
        zt = max(min(zt, poly_top(y_next, y) - 0.05), h["z1"])
        top.append((y, zt))
    outline = [(p["y0"], p["z0"]), (p["y0"], p["z1"]), (p["y1"], p["z1"]), (p["y1"], p["z0"])]
    open_path = [(right[0][0], p["z0"])] + right[1:]
    # stepped top: from the right edge to the left edge, each column a flat run then a vertical step
    open_path.append((right[-1][0], top[0][1]))
    for (y, zt), nxt in zip(top, top[1:] + [(left[-1][0], top[-1][1])]):
        open_path.append((nxt[0], zt))
        open_path.append((nxt[0], nxt[1]))
    open_path += left[::-1][:-1]
    open_path.append((left[0][0], p["z0"]))
    # clean consecutive duplicates
    op = [open_path[0]]
    for v in open_path[1:]:
        if np.hypot(v[0] - op[-1][0], v[1] - op[-1][1]) > 1e-5:
            op.append(v)
    opening = np.array(op)
    U = outline + [tuple(v) for v in opening]
    info = dict(opening_y=(float(opening[:, 0].min()), float(opening[:, 0].max())),
                opening_ztop=float(opening[:, 1].max()))
    return mb, info, U, opening, (xf, xm, xb), poly, rng


def finish_breach(mb, tris_front, U, opening, xs, poly, rng):
    """Faces of the breach slab from a triangulation `tris_front` (index triples into U) done with Blender."""
    xf, xm, xb = xs
    U = np.asarray(U, float)
    for t in tris_front:
        A = U[list(t)]
        for X, normal_x in ((xm, -1), (xb, 1)):
            Q = np.stack([np.full(3, X), A[:, 0], A[:, 1]], 1)
            b = mb.add(Q, tc.brick_uv(Q[:, 1], Q[:, 2]))
            n = np.cross(Q[1] - Q[0], Q[2] - Q[0])
            if n[0] * normal_x > 0:
                mb.tri(b, b + 1, b + 2, 0)
            else:
                mb.tri(b, b + 2, b + 1, 0)
    # reveal round the opening: front (xf) to back (xb), a jittered middle so the broken ends are not planar
    m = len(opening)
    cen = np.array([opening[:, 0].mean(), opening[:, 1].min() + 0.6])
    for q in range(m - 1):
        a, b_ = opening[q], opening[q + 1]
        if abs(a[1] - tc.Z_E) < 1e-6 and abs(b_[1] - tc.Z_E) < 1e-6:
            continue   # the bottom is the floor, no face
        e = b_ - a
        nrm = np.array([-e[1], e[0]]); nrm /= np.linalg.norm(nrm) + 1e-12
        if np.dot(cen - (a + b_) / 2, nrm) < 0:
            nrm = -nrm
        jm = rng.uniform(-0.012, 0.012)
        rows = []
        for X, jj in ((xf, 0.0), ((xf + xb) / 2, jm), (xb, 0.0)):
            rows.append([[X, a[0] - nrm[0] * jj, a[1] - nrm[1] * jj], [X, b_[0] - nrm[0] * jj, b_[1] - nrm[1] * jj]])
        G = np.array(rows)
        if abs(e[0]) > abs(e[1]):
            uv = tc.brick_uv(G[..., 1], G[..., 2] + (G[..., 0] - xf) * np.sign(-nrm[1]))
        else:
            uv = tc.brick_uv(G[..., 1] + (G[..., 0] - xf) * np.sign(-nrm[0]), G[..., 2])
        nq = np.cross(G[1, 0] - G[0, 0], G[0, 1] - G[0, 0])
        n3 = np.array([0, nrm[0], nrm[1]])
        mb.grid(G, uv, 0, float(np.dot(nq, n3)) < 0)
    # protruding bricks on the tunnel side, only whole bricks clear of the opening and inside the section
    inner, _ = poly_offset(poly, 0.03)
    hj = tc.JOINT / 2
    p = dict(tc.PANEL); p["z0"] = tc.Z_E
    oy0, oy1 = opening[:, 0].min(), opening[:, 0].max()
    n_b = 0
    for k, i, y0, y1, z0, z1 in tc.brick_cells(p["y0"], p["y1"], p["z0"], p["z1"]):
        by0, by1, bz0, bz1 = y0 + hj, y1 - hj, z0 + hj, z1 - hj
        if by0 < p["y0"] or by1 > p["y1"] or bz0 < p["z0"] or bz1 > p["z1"]:
            continue
        sp = np.array([[yy, zz] for yy in np.linspace(by0, by1, 5) for zz in (bz0, (bz0 + bz1) / 2, bz1)])
        if not tc.point_in_poly(sp, inner).any():
            continue
        if tc.point_in_poly(np.array([[yy, zz] for yy in np.linspace(by0 - 0.012, by1 + 0.012, 7) for zz in (bz0 - 0.012, bz1 + 0.012)]), opening).any():
            continue
        brick_box(mb, by0, by1, bz0, bz1, xf, xm, 0, rng)
        n_b += 1
    # crust only along the upper arc where bricks remain, tapering into the walls
    top_open = opening[:, 1].max()

    def weight(P):
        # the crust's inner edge (<= 15 cm in) must stay on bricks above the opening
        return np.clip((P[:, 1] - top_open - 0.025) / 0.15, 0, 1)
    wmin, wmax = crust(mb, poly, xf, 1, rng, col_weight=weight)
    return n_b, (wmin, wmax)


def build_rubble(mb, rng, tube):
    """Low earth pile on the tunnel floor at the hole, broken bricks in it, a crumb strip through the hole and
    loose bricks on the sewer floor."""
    r = tube.r
    xs = np.linspace(13.90, 14.58, 13)
    ys = np.linspace(5.80, 7.10, 15)
    X, Y = np.meshgrid(xs, ys, indexing="ij")
    u = (X - 13.90) / 0.68
    v = (Y - 6.45) / 0.65
    prof = smooth(0.0, 0.55, u) * smooth(1.0, 0.70, u) * smooth(1.0, 0.45, np.abs(v))
    lump = 0.012 * np.sin(17 * X + 3 * Y) * np.sin(13 * Y)
    Z = tc.Z_E - 0.012 + (0.135 + 0.012) * prof + lump * prof
    G = np.stack([X, Y, Z], -1)
    nq = np.cross(G[1, 0] - G[0, 0], G[0, 1] - G[0, 0])
    mb.grid(G, np.stack([X, Y], -1), 1, nq[2] < 0)
    pile_top = float(Z.max() - tc.Z_E)
    # broken bricks half sunk into the pile
    for _ in range(7):
        x, y = rng.uniform(14.05, 14.45), rng.uniform(6.0, 6.9)
        zi = float(np.interp(y, ys, np.array([np.interp(x, xs, Z[:, j]) for j in range(len(ys))])))
        L = rng.uniform(0.06, 0.12)
        brick_piece(mb, np.array([x, y, zi + 0.005]), L, 0.1025 * rng.uniform(0.6, 1.0), 0.065, rng.uniform(0, math.pi),
                    rng.uniform(-0.4, 0.4), rng.uniform(-0.3, 0.3), 2)
    # crumb strip across the hole, 3 mm over the floor
    Qs = np.array([[14.565, 5.75, tc.Z_E + 0.003], [14.76, 5.75, tc.Z_E + 0.003], [14.76, 7.15, tc.Z_E + 0.003], [14.565, 7.15, tc.Z_E + 0.003]])
    b = mb.add(Qs, Qs[:, :2])
    mb.tri(b, b + 1, b + 2, 1); mb.tri(b, b + 2, b + 3, 1)
    # loose bricks east of the hole, resting on the sewer floor
    lb = tc.LOOSE_BRICKS
    placed = []
    tries = 0
    while len(placed) < 10 and tries < 2000:
        tries += 1
        half = rng.random() < 0.3
        L = 0.215 * (0.5 if half else 1.0)
        W = 0.1025
        Hh = 0.065
        on_edge = rng.random() < 0.2
        if on_edge:
            W, Hh = Hh, W
        ang = rng.uniform(0, math.pi)
        x, y = rng.uniform(lb["x0"] + 0.12, lb["x1"] - 0.12), rng.uniform(lb["y0"] + 0.12, lb["y1"] - 0.12)
        corners = np.array([[sx * L / 2, sy * W / 2] for sx in (-1, 1) for sy in (-1, 1)])
        c, s_ = math.cos(ang), math.sin(ang)
        cw = corners @ np.array([[c, s_], [-s_, c]]) + [x, y] if False else np.stack([x + corners[:, 0] * c - corners[:, 1] * s_, y + corners[:, 0] * s_ + corners[:, 1] * c], 1)
        if cw[:, 0].min() < lb["x0"] + 0.005 or cw[:, 0].max() > lb["x1"] - 0.005 or cw[:, 1].min() < lb["y0"] + 0.005 or cw[:, 1].max() > lb["y1"] - 0.005:
            continue
        if any(np.hypot(x - px, y - py) < 0.5 * (L + pl) * 0.75 + 0.03 for px, py, pl in placed):
            continue
        placed.append((x, y, L))
        brick_piece(mb, np.array([x, y, tc.Z_E + Hh / 2]), L, W, Hh, ang, 0.0, 0.0, 2)
    return dict(pile_top=pile_top, loose_bricks=len(placed))


def loose_brick(mb, variant, rng, mat, half=False, size=(tc.BRICK_L, tc.BRICK_W, tc.BRICK_H), turn=None, at=(0.0, 0.0, 0.0)):
    """One brick round its own middle, long side on X: worn arrises, knocked-off corners, a ragged end when it is half."""
    L, W, H = size
    if half:
        L *= 0.5
    planes = []
    ex = np.eye(3)
    hs = np.array([L, W, H]) / 2
    for a in range(3):                                   # arrises
        for b in range(a + 1, 3):
            for sa in (-1, 1):
                for sb in (-1, 1):
                    n = (ex[a] * sa + ex[b] * sb) / math.sqrt(2)
                    planes.append((n, float(np.dot(np.abs(n), hs)) - rng.uniform(0.0012, 0.0032)))
    for _ in range(int(rng.integers(3, 6))):             # corners that broke off
        s = rng.choice([-1.0, 1.0], 3)
        n = s * np.array([rng.uniform(0.35, 1.0), rng.uniform(0.35, 1.0), rng.uniform(0.35, 1.0)])
        n /= np.linalg.norm(n)
        planes.append((n, float(np.dot(np.abs(n), hs)) - rng.uniform(0.006, 0.017)))
    waves = [(rng.standard_normal(2) * 55.0, rng.uniform(0, 6.28), rng.uniform(0.002, 0.005)) for _ in range(4)]
    R = np.eye(3) if turn is None else turn
    areas = tc.loose_areas(variant)

    def line(length, n):
        e = 0.0045
        return np.concatenate([[-length / 2], np.linspace(-length / 2 + e, length / 2 - e, n), [length / 2]])

    def shape(P):
        P = P.copy()
        for n, d in planes:
            over = np.clip(P @ n - d, 0, None)
            P -= over[..., None] * n
        if half:
            end = smooth(L / 2 - 0.035, L / 2, P[..., 0])
            P[..., 0] += end * sum(a * np.sin(P[..., 1] * k[0] + P[..., 2] * k[1] + f) for k, f, a in waves)
        return P

    lines = [line(L, 4 if half else 6), line(W, 4), line(H, 3)]
    for axis, (ia, ib) in ((2, (0, 1)), (1, (0, 2)), (0, (1, 2))):
        for side in (-1, 1):
            A_, B_ = np.meshgrid(lines[ia], lines[ib], indexing="ij")
            P = np.zeros(A_.shape + (3,))
            P[..., ia], P[..., ib], P[..., axis] = A_, B_, side * hs[axis]
            name = {2: "bed", 1: "stretcher", 0: "broken" if half and side > 0 else "header"}[axis]
            u0, v0, w, h = areas[name]
            uu, vv = A_ + hs[ia], B_ + hs[ib]
            if side < 0 and axis == 1 and not half:
                uu = 2 * hs[ia] - uu                     # the two long sides do not mirror each other
            uv = np.stack([(u0 + np.clip(uu, 0, w)) / tc.LOOSE_TEX_SIZE, (v0 + np.clip(vv, 0, h)) / tc.LOOSE_TEX_SIZE], -1)
            nq = np.cross(P[1, 0] - P[0, 0], P[0, 1] - P[0, 0])
            mb.grid(shape(P) @ R.T + np.asarray(at), uv, mat, nq[axis] * side < 0)


def brick_piece(mb, c, L, W, H, yaw, pitch, roll, mat):
    """A lying brick of the rubble in the same clay as the single bricks; on edge when it is higher than wide."""
    cy, sy = math.cos(yaw), math.sin(yaw)
    cp, sp = math.cos(pitch), math.sin(pitch)
    roll = roll + (math.pi / 2 if H > W else 0.0)
    cr, sr = math.cos(roll), math.sin(roll)
    Rz = np.array([[cy, -sy, 0], [sy, cy, 0], [0, 0, 1]])
    Ry = np.array([[cp, 0, sp], [0, 1, 0], [-sp, 0, cp]])
    Rx = np.array([[1, 0, 0], [0, cr, -sr], [0, sr, cr]])
    seed = int(abs(c[0] * 3700 + c[1] * 1100))
    half = L < 0.15
    size = (L * 2 if half else L, max(W, H), min(W, H))
    loose_brick(mb, seed % 6, np.random.default_rng(seed), mat, half, size, Rz @ Ry @ Rx, c)
