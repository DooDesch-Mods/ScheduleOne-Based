"""Shared helpers for the Mr. Vance build: paths, mesh builder, ring lofting, profile tables, noise.

Coordinates are Blender world space of the game's NPC armature: +Z up, the character looks toward -Y,
his left side is +X (mixamorig:Left* bones have x > 0). All measurements come from the reference body in
vanilla_avatar.glb (see measure notes in build_vance.py).
"""
import bpy, math, os, json, sys
import numpy as np
from mathutils import Vector, Matrix

ART = r"F:\Projects\Mods\Schedule1\_wt-Based-secretd\Art\SecretD\vance"
UNITY = r"F:\Projects\Mods\Schedule1\_wt-Based-secretd\Unity\CursedShaders\Assets\SecretD\vance"
GLB = r"F:\Projects\Mods\Schedule1\_drafts\based-motelroom\vance-rig\vanilla_avatar.glb"
BLEND = os.path.join(ART, "vance.blend")
REF_BONES_JSON = os.path.join(ART, "ref_bones.json")
LAYOUT_JSON = os.path.join(ART, "uv_layout.json")

PARTS = ["vance_body", "vance_shirt", "vance_robe", "vance_hair", "vance_lamp"]


def log(*a):
    print("VANCE", *a, flush=True)


def lerp(a, b, t):
    return a + (b - a) * t


def smoothstep(e0, e1, x):
    t = min(1.0, max(0.0, (x - e0) / (e1 - e0)))
    return t * t * (3 - 2 * t)


def interp_table(tab, x):
    """tab: list of (x, v1, v2, ...) sorted by x ascending (or descending); piecewise linear, clamped."""
    if tab[0][0] > tab[-1][0]:
        tab = tab[::-1]
    if x <= tab[0][0]:
        return tab[0][1:]
    if x >= tab[-1][0]:
        return tab[-1][1:]
    for i in range(len(tab) - 1):
        if tab[i][0] <= x <= tab[i + 1][0]:
            t = (x - tab[i][0]) / (tab[i + 1][0] - tab[i][0])
            return tuple(lerp(a, b, t) for a, b in zip(tab[i][1:], tab[i + 1][1:]))


def spow(x, e):
    return math.copysign(abs(x) ** e, x)


def gauss2(x, z, cx, cz, sx, sz):
    return math.exp(-(((x - cx) / sx) ** 2 + ((z - cz) / sz) ** 2))


# ---------------------------------------------------------------------------------------------
# mesh builder
# ---------------------------------------------------------------------------------------------
class Builder:
    """Collects vertices, faces and per-corner part-local UVs. Face = (vertex ids, uvs, part)."""

    def __init__(self):
        self.v = []
        self.f = []          # list of tuples of vertex ids
        self.uv = []         # list of lists of (u, v) per corner
        self.part = []       # part name per face
        self.smooth = []     # bool per face
        self.tag = []        # per-vertex tag (free use)
        self.psize = {}      # part -> (width_m, height_m) physical size for atlas packing

    def vert(self, p, tag=None):
        self.v.append(Vector(p))
        self.tag.append(tag)
        return len(self.v) - 1

    def face(self, ids, uvs, part, smooth=True):
        self.f.append(tuple(ids))
        self.uv.append(list(uvs))
        self.part.append(part)
        self.smooth.append(smooth)

    def to_mesh(self, name):
        me = bpy.data.meshes.new(name)
        me.from_pydata([tuple(p) for p in self.v], [], [tuple(f) for f in self.f])
        me.update()
        uvl = me.uv_layers.new(name="UVMap")
        li = 0
        for fi, f in enumerate(self.f):
            for k in range(len(f)):
                uvl.data[li].uv = self.uv[fi][k]
                li += 1
            me.polygons[fi].use_smooth = self.smooth[fi]
        me.update()
        return me


def superellipse(phi, n):
    c, s = math.cos(phi), math.sin(phi)
    e = 2.0 / n
    return spow(c, e) * 1.0, spow(s, e) * 1.0


def ring_points(center, vdir, udir, a, b, thetas, n_exp=2.0):
    """Points of one ring: center + vdir*a*cos + udir*b*sin (superellipse exponent n_exp)."""
    pts = []
    for th in thetas:
        c, s = superellipse(th, n_exp)
        pts.append(center + vdir * (a * c) + udir * (b * s))
    return pts


def make_frames(centers, up_hint):
    """Per ring: tangent t, u (about the up hint), v = u x t, so rings are perpendicular to the path."""
    fr = []
    n = len(centers)
    up_hint = Vector(up_hint).normalized()
    for i in range(n):
        a = centers[max(i - 1, 0)]
        b = centers[min(i + 1, n - 1)]
        t = (b - a).normalized()
        u = up_hint - t * up_hint.dot(t)
        if u.length < 1e-6:
            u = Vector((0, 1, 0)) - t * t.y
        u.normalize()
        v = u.cross(t).normalized()
        fr.append((t, u, v))
    return fr


def tube(B, part, centers, a_list, b_list, up_hint, thetas=None, n_exp=2.0, cap0="flat", cap1="flat",
         tag=None, tags=None, dome=0.6, u_map=None, frames=None, rings=None):
    """Loft rings along centers. a_list/b_list: half sizes along v and u. Returns the ring vertex id grid.

    thetas: column angles (radians, one full turn without the closing duplicate). UV u follows u_map(theta)
    (default j/N), v = arc length fraction. cap0/cap1: None, "flat" or "dome".
    """
    R = len(centers)
    if thetas is None:
        N = 12
        thetas = [2 * math.pi * j / N for j in range(N)]
    N = len(thetas)
    if frames is None:
        frames = make_frames(centers, up_hint)
    grid = []
    for i in range(R):
        t, u, v = frames[i]
        if rings is not None:
            pts = rings[i]
        else:
            pts = ring_points(centers[i], v, u, a_list[i], b_list[i], thetas, n_exp)
        grid.append([B.vert(p, tag=(tags[i] if tags else tag)) for p in pts])
    lens = [0.0]
    for i in range(1, R):
        lens.append(lens[-1] + (centers[i] - centers[i - 1]).length)
    total = max(lens[-1], 1e-6)
    uvals = [(u_map(th) if u_map else j / N) for j, th in enumerate(thetas)]
    uend = 1.0

    def ucol(j):
        return uvals[j] if j < N else uend

    first = len(B.f)
    for i in range(R - 1):
        v0, v1 = lens[i] / total, lens[i + 1] / total
        for j in range(N):
            j2 = (j + 1) % N
            ids = (grid[i][j], grid[i][j2], grid[i + 1][j2], grid[i + 1][j])
            u0, u1 = ucol(j), ucol(j + 1)
            B.face(ids, [(u0, v0), (u1, v0), (u1, v1), (u0, v1)], part)
    # outward test on the first loft face
    f0 = B.f[first]
    c0 = sum((B.v[k] for k in f0), Vector()) / 4
    n0 = (B.v[f0[1]] - B.v[f0[0]]).cross(B.v[f0[3]] - B.v[f0[0]])
    ring_c = sum((B.v[k] for k in grid[0]), Vector()) / N
    if n0.dot(c0 - ring_c) < 0:
        for fi in range(first, len(B.f)):
            B.f[fi] = tuple(reversed(B.f[fi]))
            B.uv[fi] = list(reversed(B.uv[fi]))

    def add_cap(ring, at_end, kind):
        cen = sum((B.v[k] for k in ring), Vector()) / len(ring)
        tdir = frames[-1 if at_end else 0][0] * (1 if at_end else -1)
        rad = sum(((B.v[k] - cen).length for k in ring)) / len(ring)
        top = B.vert(cen + tdir * (rad * dome if kind == "dome" else 0.0), tag=B.tag[ring[0]])
        vend = 1.0 if at_end else 0.0
        for j in range(N):
            j2 = (j + 1) % N
            ids = [ring[j], ring[j2], top]
            nrm = (B.v[ids[1]] - B.v[ids[0]]).cross(B.v[ids[2]] - B.v[ids[0]])
            uvs = [(ucol(j), vend), (ucol(j + 1), vend), (0.5 * (ucol(j) + ucol(j + 1)), vend)]
            if nrm.dot(tdir) < 0:
                ids.reverse()
                uvs.reverse()
            B.face(ids, uvs, part)

    if cap0:
        add_cap(grid[0], False, cap0)
    if cap1:
        add_cap(grid[-1], True, cap1)
    circ = 2 * math.pi * sum(math.sqrt((a * a + b * b) / 2) for a, b in zip(a_list, b_list)) / R
    B.psize[part] = (max(circ, 0.01), total)
    return grid


B = None  # active builder, set by set_builder()


def set_builder(b):
    global B
    B = b


# ---------------------------------------------------------------------------------------------
# profile tables (measured from the reference body, see build_vance.py header)
# ---------------------------------------------------------------------------------------------
# z: half width x, front y (negative), back y
TORSO_REF = [
    (0.90, 0.148, -0.089, 0.125), (0.94, 0.144, -0.093, 0.123), (0.98, 0.139, -0.092, 0.117),
    (1.02, 0.132, -0.090, 0.108), (1.06, 0.126, -0.090, 0.100), (1.10, 0.122, -0.091, 0.096),
    (1.14, 0.118, -0.094, 0.095), (1.18, 0.116, -0.098, 0.094), (1.22, 0.114, -0.102, 0.097),
    (1.26, 0.115, -0.106, 0.100), (1.30, 0.115, -0.108, 0.104), (1.34, 0.118, -0.108, 0.107),
    (1.38, 0.124, -0.104, 0.111), (1.42, 0.140, -0.099, 0.112), (1.46, 0.150, -0.089, 0.109),
    (1.50, 0.130, -0.075, 0.094), (1.54, 0.085, -0.062, 0.073), (1.58, 0.058, -0.067, 0.063),
]


def torso_profile(z, gaunt=True):
    """Skin torso at height z -> (half width, centre y, half depth). Gaunt: narrower waist, flatter chest."""
    # extend downward: the pelvis tapers to the crotch between the legs
    if z < 0.90:
        base = {0.86: 0.138, 0.82: 0.108, 0.785: 0.070, 0.77: 0.05}
        hw = interp_table([(0.77, 0.05), (0.785, 0.070), (0.82, 0.108), (0.86, 0.138), (0.90, 0.136)], z)[0]
        _, cy, hd = torso_profile(0.90)
        return hw, cy, hd * (0.7 + 0.3 * smoothstep(0.77, 0.9, z))
    hw, fr, bk = interp_table(TORSO_REF, z)
    cy = (fr + bk) / 2
    hd = (bk - fr) / 2
    if gaunt:
        hw *= lerp(0.90, 0.80, smoothstep(0.95, 1.2, z)) if z < 1.38 else lerp(0.80, 0.9, smoothstep(1.38, 1.46, z))
        hd *= 0.80
    return hw, cy, hd


# legs: z, cx(bone path), cy, half x, half y  (reference, gaunt factor applied at use)
def leg_cx(z):
    if z > 0.4947:
        return 0.0809 + (0.1077 - 0.0809) * min(1.0, (0.9466 - z) / 0.4519)
    return 0.1077 + (0.1282 - 0.1077) * (0.4947 - z) / 0.4273


LEG_REF = [
    (0.07, 0.027, 0.0485, 0.0265), (0.11, 0.027, 0.042, 0.027), (0.16, 0.031, 0.042, 0.022),
    (0.26, 0.036, 0.0425, 0.0145), (0.36, 0.040, 0.0435, 0.0085), (0.41, 0.043, 0.0455, 0.0045),
    (0.46, 0.045, 0.049, -0.001), (0.51, 0.047, 0.0495, -0.003), (0.56, 0.049, 0.050, -0.002),
    (0.66, 0.053, 0.058, -0.003), (0.76, 0.062, 0.0715, 0.0015), (0.86, 0.066, 0.094, 0.011),
    (0.93, 0.066, 0.094, 0.011),
]

# arm (left, +x): x, centre y, centre z (from the bone line), half y, half z  (gaunt values)
ARM_X = [0.10, 0.15, 0.23, 0.31, 0.385, 0.47, 0.55, 0.615, 0.645]


def arm_center(x):
    """Centre line of the left arm from the bone heads."""
    pts = [(0.1435, 0.020, 1.4755), (0.3909, 0.0249, 1.4304), (0.6417, 0.0216, 1.3632), (0.7151, 0.0205, 1.3439)]
    if x < pts[0][0]:
        t = (x - pts[0][0])
        slope = ((pts[1][1] - pts[0][1]) / (pts[1][0] - pts[0][0]), (pts[1][2] - pts[0][2]) / (pts[1][0] - pts[0][0]))
        return Vector((x, pts[0][1] + slope[0] * t, pts[0][2] + slope[1] * t))
    for i in range(len(pts) - 1):
        if pts[i][0] <= x <= pts[i + 1][0]:
            t = (x - pts[i][0]) / (pts[i + 1][0] - pts[i][0])
            return Vector((x, lerp(pts[i][1], pts[i + 1][1], t), lerp(pts[i][2], pts[i + 1][2], t)))
    return Vector((x, pts[-1][1], pts[-1][2]))


# half y, half z along the arm (gaunt; elbow and wrist bones stay visible)
ARM_RAD = [
    (0.10, 0.050, 0.045), (0.15, 0.043, 0.040), (0.23, 0.031, 0.028), (0.31, 0.0245, 0.021),
    (0.385, 0.0295, 0.026), (0.47, 0.0225, 0.0185), (0.55, 0.0205, 0.0165), (0.615, 0.0235, 0.0145),
    (0.645, 0.0245, 0.0135),
]

# head slices: z, half width, front y, back y (reference)
HEAD_REF = [
    (1.586, 0.040, -0.080, 0.048), (1.600, 0.062, -0.095, 0.056), (1.616, 0.073, -0.107, 0.065),
    (1.628, 0.082, -0.115, 0.069), (1.640, 0.092, -0.121, 0.076), (1.652, 0.100, -0.126, 0.086),
    (1.664, 0.107, -0.129, 0.095), (1.676, 0.111, -0.132, 0.103), (1.688, 0.115, -0.133, 0.109),
    (1.700, 0.118, -0.134, 0.113), (1.712, 0.120, -0.135, 0.116), (1.724, 0.122, -0.135, 0.118),
    (1.736, 0.123, -0.135, 0.120), (1.748, 0.124, -0.135, 0.121), (1.760, 0.125, -0.134, 0.122),
    (1.772, 0.125, -0.134, 0.122), (1.784, 0.126, -0.133, 0.123), (1.796, 0.126, -0.131, 0.123),
    (1.808, 0.125, -0.129, 0.122), (1.820, 0.124, -0.127, 0.120), (1.832, 0.121, -0.124, 0.118),
    (1.844, 0.116, -0.119, 0.113), (1.856, 0.109, -0.112, 0.105), (1.868, 0.095, -0.102, 0.089),
    (1.880, 0.061, -0.081, 0.054), (1.887, 0.020, -0.040, 0.020),
]
HEAD_TOP_Z = 1.8885
HEAD_EXP = 2.2


def skull_w(z):
    """Width factor of the face below the cranium: narrow jaw, cheekbones at 1.72, full cranium above 1.80."""
    ks = [(1.598, 0.50), (1.64, 0.58), (1.69, 0.74), (1.72, 0.90), (1.76, 0.96), (1.80, 0.985), (1.85, 1.0)]
    if z <= ks[0][0]:
        return ks[0][1]
    for (z0, v0), (z1, v1) in zip(ks, ks[1:]):
        if z <= z1:
            t = (z - z0) / (z1 - z0)
            return v0 + (v1 - v0) * t * t * (3 - 2 * t)
    return 1.0


def skull_d(z):
    """Depth factor: the chin and mouth recede."""
    ks = [(1.598, 0.90), (1.64, 0.94), (1.69, 0.97), (1.72, 1.0), (1.76, 1.0)]
    if z <= ks[0][0]:
        return ks[0][1]
    for (z0, v0), (z1, v1) in zip(ks, ks[1:]):
        if z <= z1:
            t = (z - z0) / (z1 - z0)
            return v0 + (v1 - v0) * t * t * (3 - 2 * t)
    return 1.0


def head_dims(z):
    a, f, b = interp_table(HEAD_REF, z)
    return a, (f + b) / 2, (b - f) / 2


# facial sculpt: (kind, cx, cz, sx, sz, amp)  amp > 0 pushes outward. mirrored on x unless cx == 0
FACE_SCULPT = [
    ("eyesock", 0.044, 1.768, 0.024, 0.018, -0.036),
    ("browridge", 0.044, 1.803, 0.032, 0.008, 0.014),
    ("temple", 0.098, 1.790, 0.024, 0.036, -0.024),
    ("cheekhollow", 0.056, 1.676, 0.024, 0.030, -0.036),
    ("cheekbone", 0.068, 1.724, 0.022, 0.010, 0.017),
    ("nosebridge", 0.0, 1.735, 0.0065, 0.030, 0.016),
    ("nosetip", 0.0, 1.702, 0.011, 0.010, 0.014),
    ("nostril", 0.0105, 1.692, 0.0045, 0.004, -0.009),
    ("nosewing", 0.017, 1.698, 0.005, 0.006, 0.004),
    ("philtrum", 0.0, 1.676, 0.006, 0.006, -0.003),
    ("mouthslit", 0.0, 1.652, 0.032, 0.013, -0.026),
    ("upperlip", 0.0, 1.668, 0.026, 0.004, 0.0045),
    ("lowerlip", 0.0, 1.636, 0.022, 0.004, 0.004),
    ("underlip", 0.0, 1.626, 0.024, 0.007, -0.010),
    ("chin", 0.0, 1.612, 0.016, 0.012, 0.006),
    ("jawhollow", 0.075, 1.640, 0.022, 0.020, -0.020),
]
HEAD_DZ = 0.04    # head, hair and lamp sit this much higher: the neck is built about 1.3x longer into the mesh
EYE_CENTER = (0.044, 1.768)   # x (mirrored), z
EYE_R = 0.0225


def face_displacement(x, z):
    """Outward displacement in metres at face point (x, z)."""
    d = 0.0
    ax = abs(x)
    for kind, cx, cz, sx, sz, amp in FACE_SCULPT:
        if cx == 0.0:
            d += amp * gauss2(x, z, 0.0, cz, sx, sz)
        else:
            d += amp * gauss2(ax, z, cx, cz, sx, sz)
    return d


# ---------------------------------------------------------------------------------------------
# noise (numpy, for the texture stage and hair)
# ---------------------------------------------------------------------------------------------
def _hash3(ix, iy, iz, seed):
    h = (ix * 374761393 + iy * 668265263 + iz * 2147483647 + seed * 1274126177) & 0xFFFFFFFF
    h = (h ^ (h >> 13)) * 1274126177 & 0xFFFFFFFF
    h = h ^ (h >> 16)
    return (h & 0xFFFFFF) / float(0xFFFFFF)


def value_noise3(p, freq, seed=0):
    """Vectorised 3D value noise; p is (n,3) float array; returns (n,) in 0..1."""
    q = p * freq
    i = np.floor(q).astype(np.int64)
    f = q - i
    f = f * f * (3 - 2 * f)
    out = 0.0
    for dx in (0, 1):
        for dy in (0, 1):
            for dz in (0, 1):
                ix, iy, iz = i[:, 0] + dx, i[:, 1] + dy, i[:, 2] + dz
                h = (ix * 374761393 + iy * 668265263 + iz * 2147483647 + seed * 1274126177) & 0xFFFFFFFF
                h = ((h ^ (h >> 13)) * 1274126177) & 0xFFFFFFFF
                h = h ^ (h >> 16)
                val = (h & 0xFFFFFF) / float(0xFFFFFF)
                wx = f[:, 0] if dx else 1 - f[:, 0]
                wy = f[:, 1] if dy else 1 - f[:, 1]
                wz = f[:, 2] if dz else 1 - f[:, 2]
                out = out + val * wx * wy * wz
    return out


def fbm3(p, freq, octaves=4, seed=0):
    tot = 0.0
    amp = 0.5
    norm = 0.0
    for o in range(octaves):
        tot = tot + amp * value_noise3(p, freq * (2 ** o), seed + o * 17)
        norm += amp
        amp *= 0.5
    return tot / norm


def fix_log_handler():
    pass
