"""Geometry of every corner prop. Each model_* returns a list of (object_name, bmesh, [material names]) in a
shared construction frame; build_corner.py normalises each asset (exact outer size, origin) afterwards."""
import math
import bmesh
import numpy as np
from mathutils import Vector
from corner_lib import (vert, add_face, lathe, tube, grid_box, uv_apply, box_uv, cyl_uv, log)
from corner_tex import body_imprint, diamond, TEAR, TOPW, FOIL_N, HOLE_UV, foil_height


def sstep(a, b, x):
    t = min(max((x - a) / (b - a + 1e-12), 0.0), 1.0)
    return t * t * (3 - 2 * t)


def added(bm, before):
    """Vertices created since `before = set(bm.verts)` (BMesh reuses freed slots, so indices cannot be used)."""
    return [v for v in bm.verts if v not in before]


def finish_rot(bm, fn):
    for v in bm.verts:
        v.co = fn(v.co)


# =============================================================== 1 mattress
def model_mattress():
    NX, NY = 16, 34
    HW, HL = 0.45 - 0.06, 0.925 - 0.06   # top grid half extents; the 6 cm edge roll adds the rest
    rng = np.random.default_rng(3)
    lump = [(rng.uniform(-0.4, 0.4), rng.uniform(-0.8, 0.8), rng.uniform(0.07, 0.15), rng.uniform(-0.007, 0.007))
            for _ in range(10)]
    tx, ty = TEAR
    bm = bmesh.new()

    def bow(x, y):  # the long sides bow outward
        return x * (1 + 0.03 * (1 - (y / 0.925) ** 2)), y

    def plan(a, b):
        t = 0.30
        x = (1 - t) * a + t * a * math.sqrt(max(0.0, 1 - b * b / 2))
        y = (1 - t) * b + t * b * math.sqrt(max(0.0, 1 - a * a / 2))
        return bow(x * HW, y * HL)

    def ztop(x, y):
        imp = float(body_imprint(np.array(x), np.array(y)))
        dish = max(0.0, 1 - ((x / 0.45) ** 2 + (y / 0.925) ** 2))
        edge = min(HW - abs(x), HL - abs(y))
        z = 0.158 - 0.080 * imp - 0.020 * dish
        z += 0.022 * sstep(0.16, 0.0, edge)
        # quilted tufts pulled down and stitch valleys; the rim stays puffy
        dist, seam = diamond(x, y)
        f = sstep(0.0, 0.12, edge)
        z -= f * (0.017 * math.exp(-(float(dist) / 0.05) ** 2) + 0.004 * math.exp(-(float(seam) / 0.08) ** 2))
        # slumped corner
        z -= 0.065 * math.exp(-(((x - tx) / 0.17) ** 2 + ((y - ty) / 0.17) ** 2))
        for cx, cy, r, a in lump:
            z += a * math.exp(-(((x - cx) ** 2 + (y - cy) ** 2) / r ** 2))
        return max(z, 0.11)

    vid = [[None] * (NY + 1) for _ in range(NX + 1)]
    pos = {}
    for i in range(NX + 1):
        for j in range(NY + 1):
            a, b = -1 + 2 * i / NX, -1 + 2 * j / NY
            x, y = plan(a, b)
            vid[i][j] = vert(bm, (x, y, ztop(x, y)))
            pos[(i, j)] = (x, y)
    for i in range(NX):
        for j in range(NY):
            add_face(bm, [vid[i][j], vid[i + 1][j], vid[i + 1][j + 1], vid[i][j + 1]], None, 0, True)
    loop = [(i, 0) for i in range(NX)] + [(NX, j) for j in range(NY)] + [(i, NY) for i in range(NX, 0, -1)] \
        + [(0, j) for j in range(NY, 0, -1)]
    # rounded 6 cm edge roll (quarter circle), piped side, rounded bottom rim: (outward d, kind, value)
    prof = [(0.030, "arc", 0.008), (0.052, "arc", 0.030), (0.060, "arc", 0.060),
            (0.063, "frac", 0.33), (0.058, "frac", 0.66), (0.044, "frac", 0.92), (0.030, "frac", 1.0)]
    rings = [[vid[i][j] for (i, j) in loop]]
    m = len(loop)
    for (d, kind, zv) in prof:
        ring = []
        for k, (i, j) in enumerate(loop):
            x, y = pos[(i, j)]
            nx_, ny_ = (1 if i == NX else -1 if i == 0 else 0), (1 if j == NY else -1 if j == 0 else 0)
            L_ = math.hypot(nx_, ny_) or 1
            zb = vid[i][j].co.z
            z_a = zb - 0.060
            z = zb - zv if kind == "arc" else z_a * (1 - zv)
            ring.append(vert(bm, (x + nx_ / L_ * d, y + ny_ / L_ * d, z)))
        rings.append(ring)
    for r0, r1 in zip(rings[:-1], rings[1:]):
        for k in range(m):
            k2 = (k + 1) % m
            add_face(bm, [r0[k], r1[k], r1[k2], r0[k2]], None, 0, True)
    # springs poking out of the torn corner
    for (sx, sy, lean, turns, hgt) in [(tx - 0.03, ty + 0.02, (0.012, -0.010), 3.0, 0.062),
                                        (tx + 0.035, ty - 0.02, (-0.014, 0.008), 2.5, 0.052)]:
        z0 = ztop(sx, sy) - 0.035
        steps = int(turns * 6)
        pts = []
        for s in range(steps + 1):
            t = s / steps
            ang = t * turns * 2 * math.pi
            R = 0.016 * (1 - 0.15 * t)
            pts.append((sx + lean[0] * t + R * math.cos(ang), sy + lean[1] * t + R * math.sin(ang), z0 + hgt * t + 0.026 * t + 0.02))
        tube(bm, pts, 0.0024, 3, mat=1, caps=(False, True), smooth=True)

    def uvf(f, co):
        n = f.normal
        if n.z > 0.5:
            return (TOPW * (co.x + 0.45) / 0.9, (co.y + 0.925) / 1.85)
        if n.z < -0.5:
            return (0.8 + 0.2 * (co.x + 0.45) / 0.9, (co.y + 0.925) / 1.85)
        zf = min(max(co.z / 0.18, 0), 1)
        if abs(n.x) >= abs(n.y):
            return ((0.5 if n.x > 0 else 0.6) + 0.1 * zf, (co.y + 0.925) / 1.85)
        vv = TOPW * (co.x + 0.45) / 0.9
        return (0.7 + 0.1 * zf, vv if n.y < 0 else 0.5 + vv)
    bm.normal_update()
    uv_apply(bm, uvf, mats={0})
    uv_apply(bm, box_uv(1 / 0.1, offs=((0.5, 0.5),) * 3), mats={1})
    return [("mattress", bm, ["corner_mattress", "corner_rust"])]


# =============================================================== 2/3 buckets
def _bucket_body(bm, open_, segs):
    def r(z):
        return 0.126 + 0.021 * z / 0.31
    prof = [(0.0, 0.0), (0.114, 0.0), (0.123, 0.011),
            (r(0.106), 0.106), (r(0.11) + 0.0035, 0.110), (r(0.114), 0.114),
            (r(0.206), 0.206), (r(0.21) + 0.0035, 0.210), (r(0.214), 0.214),
            (r(0.30), 0.30), (0.1512, 0.316), (0.1475, 0.320)]
    if open_:
        prof += [(0.1445, 0.312), (0.1435, 0.285), (0.142, 0.268), (0.0, 0.268)]
    # dents: smooth radial pushes
    dents = [(0.6, 0.17, 0.05, -0.006), (2.4, 0.08, 0.06, -0.007), (4.1, 0.24, 0.05, -0.005), (5.4, 0.13, 0.04, -0.008)]
    rings = lathe(bm, prof, segs, 0, smooth=True, z0=0.0, z1=0.32)
    for k, (rr, z) in enumerate(prof):
        if rr < 0.1 or k >= 12:
            continue
        for i in range(segs):
            ang = 2 * math.pi * i / segs
            push = 0.0
            for (da, dz, dw, amp) in dents:
                dang = math.atan2(math.sin(ang - da), math.cos(ang - da))
                push += amp * math.exp(-((dang * 0.15 / (dw * 0.5)) ** 2 + ((z - dz) / dw) ** 2))
            v = rings[k][i]
            v.co.x *= (rr + push) / rr
            v.co.y *= (rr + push) / rr
    return prof


def _bail(bm, apex_h, d=0.10, ear_z=0.30):
    pts = []
    for k in range(13):
        t = math.pi * k / 12
        pts.append((0.152 * math.cos(t), d * math.sin(t), ear_z + apex_h * math.sin(t)))
    tube(bm, pts, 0.0022, 3, mat=1, caps=(True, True))
    for sx in (-1, 1):
        grid_box(bm, (0.010, 0.014, 0.018), (sx * 0.1495, 0.0, ear_z - 0.001), (1, 1, 1), mat=1)


def model_bucket_open():
    bm = bmesh.new()
    _bucket_body(bm, True, 24)
    _bail(bm, 0.05)
    uv_apply(bm, cyl_uv(0.0, 0.32), mats={0})
    uv_apply(bm, box_uv(1 / 0.1, offs=((0.5, 0.5),) * 3), mats={1})
    # sludge disc, 2 cm under the rim, expressed in the bucket frame
    sl = bmesh.new()
    rng = np.random.default_rng(9)
    prof = [(0.0, 0.2955), (0.139, 0.2955), (0.140, 0.300), (0.134, 0.3045), (0.095, 0.3015), (0.048, 0.3020), (0.0, 0.3015)]
    rings = lathe(sl, prof, 24, 0, smooth=True, z0=0.2955, z1=0.3045)
    for k in (3, 4, 5):
        for v in rings[k]:
            if v.co.length > 1e-6:
                v.co.z += rng.uniform(-0.0022, 0.0022)
    sl.verts.ensure_lookup_table()
    for v in sl.verts:
        v.co.z -= 0.0040
    for v in sl.verts:
        if abs(v.co.x) < 1e-9 and abs(v.co.y) < 1e-9 and v.co.z > 0.295:
            v.co.z = 0.2965
    uv_apply(sl, lambda f, co: (co.x / 0.29 + 0.5, co.y / 0.29 + 0.5))
    return [("bucket_open", bm, ["corner_bucket", "corner_rust"]), ("bucket_sludge", sl, ["corner_sludge"])]


def model_bucket_lid():
    import mathutils
    bm = bmesh.new()
    _bucket_body(bm, False, 24)
    # lid sits on the rim, tilted a little and shifted so one side gaps
    lid = bmesh.new()
    lprof = [(0.1535, 0.298), (0.1535, 0.326), (0.1500, 0.3315), (0.128, 0.3315), (0.0, 0.3345)]
    lathe(lid, lprof, 24, 0, smooth=True, z0=0.298, z1=0.3345)
    rot = mathutils.Matrix.Rotation(math.radians(2.6), 4, "X")
    piv = Vector((0, -0.15, 0.298))
    for v in lid.verts:
        v.co = rot @ (v.co - piv) + piv + Vector((0.004, 0, 0))
    bmesh.ops.recalc_face_normals(lid, faces=lid.faces)
    # merge lid into body bmesh
    me_lid = [(v.co.copy(), None) for v in lid.verts]
    mp = {}
    for v in lid.verts:
        mp[v] = bm.verts.new(v.co)
    for f in lid.faces:
        nf = add_face(bm, [mp[v] for v in f.verts], None, 0, True)
        if nf:
            layer = bm.loops.layers.uv.verify()
            src = lid.loops.layers.uv.verify()
            for lp, ol in zip(nf.loops, f.loops):
                lp[layer].uv = ol[src].uv
    _bail(bm, 0.046)
    uv_apply(bm, box_uv(1 / 0.1, offs=((0.5, 0.5),) * 3), mats={1})
    # body uv from lathe, fix lid/body shared: lathe wrote uv already for mat 0
    return [("bucket_lid", bm, ["corner_bucket", "corner_rust"])]


# =============================================================== 4 shelf
POST_T = 0.035                  # side post thickness
POST_CX = 0.70 - POST_T / 2     # outer faces at +-0.70 (1.40 m wide), inner faces at +-0.665
POST_INNER = POST_CX - POST_T / 2


def model_shelf():
    rng = np.random.default_rng(12)
    bm = bmesh.new()
    boards = [(0.415, 0.70, 0.69), (0.865, 0.69, 0.70), (1.315, 0.675, 0.70)]
    for (top, xl, xr) in boards:
        for (y0, y1, th) in [(-0.15, -0.007, 0.026), (0.007, 0.15, 0.021)]:
            n0 = set(bm.verts)
            length = xl + xr
            grid_box(bm, (length, y1 - y0, th), ((xr - xl) / 2, (y0 + y1) / 2, top - th / 2), (12, 2, 1), mat=0)
            for v in added(bm, n0):
                # keep the top face flat; roughen bottom, ends and front/back edges
                if v.co.z < top - th * 0.9:
                    v.co.z -= rng.uniform(0.0, 0.0035)
                if abs(abs(v.co.x - (xr - xl) / 2) - length / 2) < 1e-4:
                    v.co.x += np.sign(v.co.x - (xr - xl) / 2) * rng.uniform(-0.008, 0.002)
                    v.co.y += rng.uniform(-0.003, 0.003)
                if v.co.z < top - 0.002 and (abs(v.co.y - y0) < 1e-5 or abs(v.co.y - y1) < 1e-5):
                    v.co.y += rng.uniform(-0.0025, 0.0025)
    n0 = set(bm.verts)
    post_faces_start = len(bm.faces)
    # side posts stand plumb: inner faces at x = +-POST_INNER over their whole height (the jars stand out to +-0.637)
    # two side boards of one profile, mirrored: the same sawn top and the same rough outer face on both sides
    for sx in (-1, 1):
        grid_box(bm, (POST_T, 0.26, 1.45), (sx * POST_CX, 0.0, 1.45 / 2), (1, 2, 8), mat=0)
    cut, rough = {}, {}
    for v in sorted(added(bm, n0), key=lambda v_: (round(v_.co.x, 5), round(v_.co.y, 5), round(v_.co.z, 5))):
        key = (round(abs(v.co.x), 4), round(v.co.y, 4), round(v.co.z, 4))
        if v.co.z > 1.42:
            # uneven sawn tops: height only, never sideways
            v.co.z -= cut.setdefault(key, rng.uniform(0.0, 0.008) + (0.012 if v.co.y > 0 else 0.0))
        if abs(v.co.x) > POST_CX and 0.02 < v.co.z < 1.40:
            v.co.x += np.sign(v.co.x) * rough.setdefault(key, rng.uniform(0.0, 0.0012))    # rough outer face only
    bm.faces.ensure_lookup_table()
    # nails
    for (sx, z) in [(-1, 0.40), (-1, 0.85), (-1, 1.30), (1, 0.40), (1, 0.85), (1, 1.30), (-1, 0.20), (1, 1.1)]:
        n1 = set(bm.verts)
        lathe(bm, [(0.0036, 0.0), (0.0036, 0.0016), (0.0, 0.0022)], 5, 1)
        ox, oy = sx * POST_CX + rng.uniform(-0.006, 0.006), -0.13
        for v in added(bm, n1):
            # nail axis toward -y: (x,y,z) -> (x, -z, y)
            v.co = Vector((ox + v.co.x, oy - v.co.z, z + v.co.y))
    for sx in ():  # no nails on the board tops, the jars stand there
        for (top, xl, xr) in boards:
            n1 = set(bm.verts)
            lathe(bm, [(0.0035, -0.001), (0.0035, 0.0004), (0.0, 0.0008)], 5, 1)
            ox, oy = sx * 0.57 + rng.uniform(-0.008, 0.008), rng.choice([-0.1, 0.09])
            for v in added(bm, n1):
                v.co = Vector((ox + v.co.x, oy + v.co.y, top + v.co.z))
    # one bent nail sticking out of the right post
    tube(bm, [(POST_CX, -0.13, 0.60), (POST_CX, -0.15, 0.605), (POST_CX + 0.005, -0.165, 0.62), (POST_CX + 0.012, -0.172, 0.645)],
         0.0017, 4, mat=1)
    bm.normal_update()
    # wood uv: boards have grain along x, posts along z
    sc = 1 / 1.5
    def uvf(f, co):
        n = f.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        if az >= ax and az >= ay:
            return (co.x * sc + 0.5, co.y * sc + 0.5)
        if ay >= ax:
            return (co.x * sc + 0.5, co.z * sc)
        return (co.y * sc + 0.5, co.z * sc)
    uv_apply(bm, uvf, mats={0})
    # posts: faces that are tall (vertical grain). detect by lengthwise extent of the island
    layer = bm.loops.layers.uv.verify()
    for f in bm.faces:
        if f.material_index != 0:
            continue
        zs = [v.co.z for v in f.verts]
        cx = abs(f.calc_center_median().x)
        if cx > 0.645 and cx < 0.705 and max(zs) - min(zs) > 0.05:
            n = f.normal
            for lp in f.loops:
                co = lp.vert.co
                if abs(n.y) >= abs(n.x):
                    lp[layer].uv = (co.z * sc, co.x * sc + 0.5)
                else:
                    lp[layer].uv = (co.z * sc, co.y * sc + 0.5)
    uv_apply(bm, box_uv(1 / 0.1, offs=((0.5, 0.5),) * 3), mats={1})
    return [("shelf", bm, ["corner_wood", "corner_rust"])]


# =============================================================== 5 jar, lid, label
def model_jar():
    jar = bmesh.new()
    prof = [(0.0, 0.0), (0.0235, 0.0), (0.0292, 0.004), (0.0300, 0.012), (0.0300, 0.060), (0.0285, 0.069),
            (0.0245, 0.076), (0.0243, 0.085), (0.0, 0.085)]
    lathe(jar, prof, 16, 0, smooth=True, z0=0.0, z1=0.085, rot=math.radians(11.25))
    lid = bmesh.new()
    lp = [(0.0278, 0.0735), (0.0278, 0.0925), (0.0262, 0.0975), (0.0, 0.0985)]
    lathe(lid, lp, 12, 0, smooth=True, z0=0.0735, z1=0.0985)
    # ridged lid edge: alternate radius on the skirt rings
    for v in lid.verts:
        if v.co.z < 0.095 and v.co.length > 0.01:
            a = math.atan2(v.co.y, v.co.x)
            f = 1.0 + 0.045 * (1 if int(round(a / (2 * math.pi) * 12)) % 2 == 0 else -1)
            v.co.x *= f
            v.co.y *= f
    # tilt the lid a hair (screwed on crooked)
    for v in lid.verts:
        v.co.z += 0.0007 * (v.co.x / 0.0278)
    label = bmesh.new()
    nseg = 10
    a0, a1 = math.radians(-90 - 58), math.radians(-90 + 58)
    z0, z1 = 0.020, 0.058
    rng = np.random.default_rng(4)
    bot, top = [], []
    for k in range(nseg + 1):
        a = a0 + (a1 - a0) * k / nseg
        bot.append(vert(label, (0.0305 * math.cos(a), 0.0305 * math.sin(a), z0 + rng.uniform(-0.0004, 0.0004))))
        top.append(vert(label, (0.0305 * math.cos(a), 0.0305 * math.sin(a), z1 + rng.uniform(-0.0008, 0.0004))))
    for k in range(nseg):
        add_face(label, [bot[k], bot[k + 1], top[k + 1], top[k]],
                 [(k / nseg, 0), ((k + 1) / nseg, 0), ((k + 1) / nseg, 1), (k / nseg, 1)], 0, True)
    uv_apply(jar, cyl_uv(0.0, 0.085), mats={0})
    return [("jar", jar, ["corner_glass"]), ("jar_lid", lid, ["corner_rust"]), ("jar_label", label, ["corner_jar_labels"])]


# =============================================================== 7 teeth
def _ring(bm, cx, cy, z, hw, hd, n=8, e=2.8):
    out = []
    for k in range(n):
        a = 2 * math.pi * k / n
        c, s = math.cos(a), math.sin(a)
        x = hw * math.copysign(abs(c) ** (2 / e), c)
        y = hd * math.copysign(abs(s) ** (2 / e), s)
        out.append(vert(bm, (cx + x, cy + y, z)))
    return out


def _loft_rings(bm, rings, mat=0):
    n = len(rings[0])
    for a, b in zip(rings[:-1], rings[1:]):
        for k in range(n):
            add_face(bm, [a[k], a[(k + 1) % n], b[(k + 1) % n], b[k]], None, mat, True)


def model_tooth_molar():
    bm = bmesh.new()
    A = _ring(bm, 0, 0, 0.0, 0.0042, 0.0036)
    B = _ring(bm, 0, 0, 0.0030, 0.0056, 0.0048)
    C = _ring(bm, 0, 0, 0.0058, 0.0050, 0.0043)
    D = _ring(bm, 0, 0, 0.0070, 0.0040, 0.0034)
    for k, v in enumerate(D):
        v.co.z += 0.0010 if k % 2 == 1 else -0.0002
    ctr = vert(bm, (0.0002, 0.0001, 0.0058))
    _loft_rings(bm, [A, B, C, D])
    for k in range(8):
        add_face(bm, [D[k], D[(k + 1) % 8], ctr], None, 0, True)
    add_face(bm, list(reversed(A)), None, 0, False)
    for sx, lean in ((-1, -0.0012), (1, 0.0012)):
        lathe(bm, [(0.0, -0.0105), (0.0014, -0.0075), (0.0017, -0.004), (0.0022, 0.0006)], 6, 0, smooth=True)
    # position the roots (lathe adds both at origin; shift the last 2 roots by vertex slices)
    verts = list(bm.verts)
    per_root = 1 + 6 * 3
    root_verts = [verts[-per_root * 2:-per_root], verts[-per_root:]]
    for sx, rv in zip((-1, 1), root_verts):
        for v in rv:
            t = max(0.0, -v.co.z / 0.0105)
            v.co.x += sx * 0.0023 + sx * 0.0014 * t * t
            v.co.y += 0.0003 * t
    uv_apply(bm, lambda f, co: (math.atan2(co.y, co.x) / (2 * math.pi) + 0.5, (co.z + 0.0105) / (0.0105 + 0.0080)))
    return [("tooth_molar", bm, ["corner_tooth"])]


def model_tooth_incisor():
    bm = bmesh.new()
    A = _ring(bm, 0, 0, 0.0, 0.0031, 0.0024)
    B = _ring(bm, 0, 0, 0.0035, 0.0040, 0.0028)
    C = _ring(bm, 0, 0, 0.0075, 0.0040, 0.0020)
    D = _ring(bm, 0, 0.0004, 0.0086, 0.0036, 0.0008)
    for k, v in enumerate(D):
        v.co.z += 0.0003 * math.sin(k * 2.3)
    ctr = vert(bm, (0, 0.0004, 0.0087))
    _loft_rings(bm, [A, B, C, D])
    for k in range(8):
        add_face(bm, [D[k], D[(k + 1) % 8], ctr], None, 0, True)
    add_face(bm, list(reversed(A)), None, 0, False)
    r = lathe(bm, [(0.0, -0.0118), (0.0007, -0.0097), (0.0016, -0.0050), (0.0027, 0.0006)], 8, 0, smooth=True)
    for rg in r:
        for v in rg:
            t = max(0.0, -v.co.z / 0.0118)
            v.co.x += 0.0013 * t * t
            v.co.y += 0.0005 * t
    uv_apply(bm, lambda f, co: (math.atan2(co.y, co.x) / (2 * math.pi) + 0.5, (co.z + 0.0118) / (0.0118 + 0.0087)))
    return [("tooth_incisor", bm, ["corner_tooth"])]


# =============================================================== 8 rat skeleton
def _rat_hide(bm, xs, Z0):
    """Dried skin with fur remnants (material 1) shrunk over the upper flank: one patch over the ribs and hips, one over
    the neck. Each is an oval with a smoothly torn outline (no stair steps), a thin closed slab so it reads from any side."""
    rng = np.random.default_rng(88)
    patches = [  # (centre y, centre across 0..1 from the spine to the belly, half length, half width, crest height)
        (0.026, 0.42, 0.040, 0.020, 0.0125),
        (0.086, 0.35, 0.017, 0.012, 0.0105),
    ]
    for pi, (yc, uc, ry, ru, crest) in enumerate(patches):
        nseg, nring = 22, 5
        ph = rng.uniform(0, 6.28, 4)
        outline = [1.0 + 0.16 * math.sin(3 * (2 * math.pi * k / nseg) + ph[0]) + 0.09 * math.sin(5 * (2 * math.pi * k / nseg) + ph[1])
                   + rng.uniform(-0.05, 0.05) for k in range(nseg)]
        top, bot = {}, {}

        def place(rho, k):
            a = 2 * math.pi * k / nseg
            y = yc + ry * rho * outline[k] * math.cos(a)
            u = uc + ru * rho * outline[k] * math.sin(a) / 0.04
            x = xs(y) - 0.010 + 0.040 * u
            bulge = math.sin(math.pi * min(max(u, 0.0), 1.0)) ** 0.7
            z = Z0 + 0.0045 + (crest - 0.0045) * bulge + 0.0007 * math.sin(7 * a + ph[2]) * rho
            return (x, y, z), (0.5 * pi + 0.25 + 0.2 * rho * math.cos(a), 0.5 + 0.2 * rho * math.sin(a))

        ctr_p, ctr_uv = place(0.0, 0)
        ct, cb = vert(bm, ctr_p), vert(bm, (ctr_p[0], ctr_p[1], ctr_p[2] - 0.0016))
        uvs = {}
        for r_i in range(1, nring + 1):
            for k in range(nseg):
                p, uv = place(r_i / nring, k)
                top[r_i, k] = vert(bm, p)
                bot[r_i, k] = vert(bm, (p[0], p[1], p[2] - 0.0016))
                uvs[r_i, k] = uv
        for k in range(nseg):
            k2 = (k + 1) % nseg
            add_face(bm, [ct, top[1, k], top[1, k2]], [ctr_uv, uvs[1, k], uvs[1, k2]], 1, True)
            add_face(bm, [cb, bot[1, k2], bot[1, k]], [ctr_uv, uvs[1, k2], uvs[1, k]], 1, True)
            for r_i in range(1, nring):
                q = [(r_i, k), (r_i + 1, k), (r_i + 1, k2), (r_i, k2)]
                add_face(bm, [top[c] for c in q], [uvs[c] for c in q], 1, True)
                add_face(bm, [bot[c] for c in reversed(q)], [uvs[c] for c in reversed(q)], 1, True)
            e = [(nring, k), (nring, k2)]
            add_face(bm, [top[e[0]], bot[e[0]], bot[e[1]], top[e[1]]], [uvs[e[0]], uvs[e[0]], uvs[e[1]], uvs[e[1]]], 1, True)


def model_rat():
    bm = bmesh.new()
    Z0 = 0.0095
    K_BONE, K_SKULL = 2.1, 1.3

    def tb(bm_, pts, radii, sides=4, mat=0, caps=(True, True), k=K_BONE):
        def sc(r):
            return (r[0] * k, r[1] * k) if isinstance(r, tuple) else r * k
        radii = [sc(r) for r in radii] if isinstance(radii, list) else sc(radii)
        return tube(bm_, pts, radii, max(sides, 4), mat, caps=caps)

    def xs(y):  # dorsal line of the spine, curled head
        return -0.010 + 2.0 * max(0.0, y - 0.045) ** 2

    # skull
    skull = [(0.0985, 0.0042, 0.0040, 0.0), (0.1020, 0.0070, 0.0062, 0.0), (0.1080, 0.0072, 0.0064, 0.0004),
             (0.1140, 0.0058, 0.0050, 0.0012), (0.1195, 0.0040, 0.0042, 0.0020), (0.1245, 0.0030, 0.0034, 0.0020),
             (0.1285, 0.0019, 0.0026, 0.0016), (0.1305, 0.0009, 0.0016, 0.0013)]
    xc0 = xs(0.1) + 0.001
    tb(bm, [(xc0 + dx, y, Z0 + 0.0) for (y, hw, hh, dx) in skull], [(hw, hh) for (y, hw, hh, dx) in skull], 8, 0,
         caps=(True, True), k=K_SKULL)
    # cheek arches
    for sz in (-1, 1):
        tb(bm, [(xc0 + 0.0030, 0.1130, Z0 + sz * 0.0055), (xc0 + 0.0042, 0.1100, Z0 + sz * 0.0079),
                  (xc0 + 0.0050, 0.1060, Z0 + sz * 0.0076)], 0.0007, 3, 0, caps=(False, False))
    # upper incisors
    for sz in (-1, 1):
        tb(bm, [(xc0 + 0.0013, 0.1290, Z0 + sz * 0.0006), (xc0 + 0.0030, 0.1325, Z0 + sz * 0.0006),
                  (xc0 + 0.0046, 0.1328, Z0 + sz * 0.0006)], [0.0007, 0.0006, 0.0002], 3, 0, caps=(False, False))
    # mandible: slim bar below the skull (ventral = +x), two rami
    for sz in (-1, 1):
        tb(bm, [(xc0 + 0.0078, 0.1015, Z0 + sz * 0.0040), (xc0 + 0.0083, 0.1090, Z0 + sz * 0.0034),
                  (xc0 + 0.0072, 0.1180, Z0 + sz * 0.0016), (xc0 + 0.0060, 0.1280, Z0 + sz * 0.0006)],
             [0.0009, 0.0010, 0.0008, 0.0005], 3, 0, caps=(False, False))
    # spine (26 vertebrae: 7 cervical, 13 thoracic, 6 lumbar) as barrels
    ys = [0.0975 - i * 0.0037 for i in range(27)]
    pts, rad = [], []
    for i in range(26):
        y_mid, y_end = ys[i] - 0.0017, ys[i + 1] if False else ys[i] - 0.0037
        r_big = 0.0017 if i < 7 else 0.0023
        for (yy, rr) in [(ys[i], 0.0011), (ys[i] - 0.00185, r_big)]:
            pts.append((xs(yy), yy, Z0))
            rad.append(rr)
    pts.append((xs(ys[26]), ys[26], Z0))
    rad.append(0.0011)
    tb(bm, pts, rad, 5, 0, caps=(True, True))
    # sacrum + pelvis
    for sz in (-1, 1):
        tb(bm, [(xs(0.0) + 0.0005, -0.003, Z0 + sz * 0.0030), (xs(0.0) + 0.0035, -0.010, Z0 + sz * 0.0070),
                  (xs(0.0) + 0.0105, -0.012, Z0 + sz * 0.0072)], 0.0013, 3, 0, caps=(False, True))
        tb(bm, [(xs(0.0) + 0.0105, -0.012, Z0 + sz * 0.0072), (xs(0.0) + 0.0140, -0.003, Z0 + sz * 0.0064),
                  (xs(0.0) + 0.0150, 0.004, Z0 + sz * 0.0052)], 0.0010, 3, 0, caps=(False, False))
    # tail
    tpts, trad = [], []
    for i in range(28):
        t0 = i / 28
        for (f, big) in [(0.0, 0.80), (0.5, 1.0)]:
            t = t0 + f / 28
            yy = -0.0125 - 0.118 * t
            xx = xs(-0.0125) + 0.010 * math.sin(t * 5.0) + 0.010 * t
            zz = 0.0042 + 0.0016 * (1 - t) + 0.0015
            tpts.append((xx, yy, zz))
            trad.append(0.0017 * (1 - 0.78 * t) * big)
    tpts.append((xs(-0.0125) + 0.010 * math.sin(5.0) + 0.010, -0.1305, 0.0045))
    trad.append(0.0002)
    tb(bm, tpts, trad, 4, 0, caps=(False, True), k=1.6)
    # ribs (13 pairs) and sternum
    stern = []
    for k in range(0, 13, 2):
        vi = 7 + k
        y0 = ys[vi]
        a = 0.0085 + 0.0072 * math.sin(math.pi * (k + 0.7) / 14.4)
        b = 0.62 * a
        x0 = xs(y0)
        for sz, segs, rr in ((1, 6, 0.0011), (-1, 4, 0.0011)):
            pr = []
            for s in range(segs + 1):
                t = s / segs
                phi = math.pi * t
                pr.append((x0 + a * (1 - math.cos(phi)), y0 - 0.007 * t - 0.001 * math.sin(phi),
                           Z0 + sz * b * math.sin(phi) * (1.0 if sz > 0 else 0.85)))
            tb(bm, pr, rr, 3, 0, caps=(False, False))
        if k < 9:
            stern.append((x0 + 2 * a, y0 - 0.007, Z0))
    tb(bm, stern, 0.0011, 4, 0, caps=(True, True))
    # limbs: [shoulder/hip, elbow/knee, wrist/ankle, toes...] on near (+z) and far (-z) side
    def limb(pts, zoff, rr=0.0011):
        for a, b in zip(pts[:-1], pts[1:]):
            mid = ((a[0] + b[0]) / 2 + 0.0008, (a[1] + b[1]) / 2, zoff + (a[2] + b[2]) / 2)
            tb(bm, [(a[0], a[1], zoff + a[2]), mid, (b[0], b[1], zoff + b[2])], rr, 3, 0, caps=(False, False))
    for sz, ph in ((1, 0.0), (-1, 0.004)):
        zc = Z0 + sz * 0.0082
        # forelimb
        limb([(xs(0.066) + 0.004, 0.066 + ph, 0), (xs(0.066) + 0.011, 0.050 + ph, 0.0004 * sz),
              (xs(0.066) + 0.018, 0.060 + ph, 0.0008 * sz)], zc)
        for ty, tx_ in ((0.070, 0.022), (0.073, 0.0205), (0.0705, 0.019)):
            tb(bm, [(xs(0.066) + 0.018, 0.060 + ph, zc), (xs(0.066) + tx_, ty + ph, zc)], 0.0006, 3, 0, caps=(False, False))
        # scapula
        scx, scy = xs(0.075) + 0.001, 0.075
        v0 = vert(bm, (scx, scy, zc - sz * 0.001))
        v1 = vert(bm, (scx + 0.009, scy - 0.002, zc))
        v2 = vert(bm, (scx + 0.002, scy - 0.016, zc - sz * 0.001))
        add_face(bm, [v0, v1, v2], None, 0, False)
        add_face(bm, [v0, v2, v1], None, 0, False)
        # hindlimb
        limb([(xs(-0.008) + 0.003, -0.008 + ph, 0), (xs(-0.008) + 0.016, 0.014 + ph, 0.0008 * sz),
              (xs(-0.008) + 0.009, -0.022 + ph, 0.0012 * sz)], zc)
        for tx_, ty in ((0.0130, 0.000), (0.0145, -0.006), (0.0130, -0.012), (0.0105, -0.016)):
            tb(bm, [(xs(-0.008) + 0.009, -0.022 + ph, zc + 0.0012 * sz), (xs(-0.008) + tx_, ty + ph, zc + 0.0012 * sz)],
                 0.0006, 3, 0, caps=(False, False))
    uv_apply(bm, box_uv(1 / 0.3, offs=((0.5, 0.5),) * 3))
    _rat_hide(bm, xs, Z0)
    return [("rat_skeleton", bm, ["corner_bone", "corner_hide"])]


# =============================================================== 9 polaroid
def model_polaroid():
    W, Hh = 0.088, 0.107
    cur = 0.0006

    def curl(x, z):
        return cur * (0.65 * (x / 0.044) ** 2 + 0.35 * max(0.0, -z / 0.0535 - 0.1) ** 2 * 1.2)

    bm = bmesh.new()
    NXc, NZc = 6, 8
    F = [[None] * (NZc + 1) for _ in range(NXc + 1)]
    B = [[None] * (NZc + 1) for _ in range(NXc + 1)]
    for i in range(NXc + 1):
        for j in range(NZc + 1):
            x = -W / 2 + W * i / NXc
            z = -Hh / 2 + Hh * j / NZc
            c = min(curl(x, z), cur)
            F[i][j] = vert(bm, (x, c - 0.0007, z))
            B[i][j] = vert(bm, (x, c + 0.0007, z))
    for i in range(NXc):
        for j in range(NZc):
            add_face(bm, [F[i][j], F[i + 1][j], F[i + 1][j + 1], F[i][j + 1]], None, 0, True)
            add_face(bm, [B[i][j + 1], B[i + 1][j + 1], B[i + 1][j], B[i][j]], None, 0, True)
    for i in range(NXc):
        add_face(bm, [F[i][0], B[i][0], B[i + 1][0], F[i + 1][0]], None, 0, False)
        add_face(bm, [F[i + 1][NZc], B[i + 1][NZc], B[i][NZc], F[i][NZc]], None, 0, False)
    for j in range(NZc):
        add_face(bm, [F[0][j + 1], B[0][j + 1], B[0][j], F[0][j]], None, 0, False)
        add_face(bm, [F[NXc][j], B[NXc][j], B[NXc][j + 1], F[NXc][j + 1]], None, 0, False)
    bm.normal_update()
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    uv_apply(bm, lambda f, co: (co.x / W + 0.5, co.z / Hh + 0.5), mats={0})
    # rusty pin through the top margin
    n1 = set(bm.verts)
    lathe(bm, [(0.0, -0.0030), (0.0026, -0.0030), (0.0026, -0.0020), (0.0007, -0.0020), (0.0007, 0.0070), (0.0, 0.0075)], 8, 1)
    for v in added(bm, n1):
        v.co = Vector((0.004 + v.co.x, v.co.z, 0.0485 + v.co.y))   # axis along y
    uv_apply(bm, box_uv(1 / 0.01, offs=((0.5, 0.5),) * 3), mats={1})
    # photo window: separate object, follows the curl, 0.2 mm in front of the frame surface
    ph = bmesh.new()
    PW, PN = 0.075, 6
    P = [[None] * (PN + 1) for _ in range(PN + 1)]
    for i in range(PN + 1):
        for j in range(PN + 1):
            x = -PW / 2 + PW * i / PN
            z = 0.007 - PW / 2 + PW * j / PN
            c = min(curl(x, z), cur)
            P[i][j] = vert(ph, (x, c - 0.0009, z))
    for i in range(PN):
        for j in range(PN):
            add_face(ph, [P[i][j], P[i + 1][j], P[i + 1][j + 1], P[i][j + 1]],
                     [(i / PN, j / PN), ((i + 1) / PN, j / PN), ((i + 1) / PN, (j + 1) / PN), (i / PN, (j + 1) / PN)], 0, True)
    return [("polaroid", bm, ["corner_polaroid", "corner_rust"]), ("polaroid_photo", ph, ["corner_photo"])]


# =============================================================== 10 CRT tv
def _rr_ring(x0, x1, z0, z1, rc, n=5):
    pts = []
    corners = [((x1 - rc, z1 - rc), 0), ((x0 + rc, z1 - rc), 90), ((x0 + rc, z0 + rc), 180), ((x1 - rc, z0 + rc), 270)]
    for (cx, cz), a0 in corners:
        for k in range(n):
            a = math.radians(a0 + 90 * k / (n - 1))
            pts.append((cx + rc * math.cos(a), cz + rc * math.sin(a)))
    return pts


def _lathe_y(bm, prof, segs, c, mat, flute=0.0):
    n1 = set(bm.verts)
    lathe(bm, prof, segs, mat, smooth=True)
    for v in added(bm, n1):
        if flute and v.co.z < prof[-2][1] and (v.co.x ** 2 + v.co.y ** 2) > 1e-8:
            a = math.atan2(v.co.y, v.co.x)
            k = int(round(a / (2 * math.pi) * segs))
            if k % 2 == 0:
                v.co.x *= 1 - flute
                v.co.y *= 1 - flute
        v.co = Vector((c[0] + v.co.x, c[1] - v.co.z, c[2] + v.co.y))


def model_crt():
    rng = np.random.default_rng(21)
    bm = bmesh.new()
    n = 5
    S = (-0.2, 0.11, 0.115, 0.355)  # screen opening x0,x1,z0,z1
    specs = [(-0.2000, -0.238, 0.238, 0.032, 0.438, 0.034),
             (-0.1955, -0.2455, 0.2455, 0.0255, 0.4445, 0.038),
             (-0.1885, -0.25, 0.25, 0.02, 0.45, 0.040),
             (-0.0700, -0.25, 0.25, 0.02, 0.45, 0.040),
             (-0.0350, -0.236, 0.236, 0.030, 0.438, 0.050),
             (0.0500, -0.195, 0.195, 0.065, 0.395, 0.055),
             (0.1400, -0.155, 0.155, 0.095, 0.345, 0.055),
             (0.2050, -0.125, 0.125, 0.115, 0.315, 0.050)]
    rings = []
    for (y, x0, x1, z0, z1, rc) in specs:
        rings.append([vert(bm, (x, y, z)) for (x, z) in _rr_ring(x0, x1, z0, z1, rc, n)])
    m = len(rings[0])
    # chipped top-left front corner (group 1 = top-left): pull the first rings inward
    for ri, depth in ((0, 0.032), (1, 0.028), (2, 0.020), (3, 0.0)):
        if depth == 0:
            continue
        for k in range(n, 2 * n):
            v = rings[ri][k]
            j = k - n
            f = depth * (0.55 + 0.45 * math.sin(j * 1.7 + ri))
            v.co.x += f * 0.9 + rng.uniform(0, 0.002)
            v.co.z -= f * 0.9 + rng.uniform(0, 0.002)
    for a, b in zip(rings[:-1], rings[1:]):
        for k in range(m):
            add_face(bm, [a[k], a[(k + 1) % m], b[(k + 1) % m], b[k]], None, 0, True)
    add_face(bm, list(rings[-1]), None, 0, False)
    # front face with the screen opening
    yf = -0.200
    C = [vert(bm, (S[1], yf, S[3])), vert(bm, (S[0], yf, S[3])), vert(bm, (S[0], yf, S[2])), vert(bm, (S[1], yf, S[2]))]
    R0 = rings[0]
    for g in range(4):
        grp = R0[g * n:(g + 1) * n]
        for a, b in zip(grp[:-1], grp[1:]):
            add_face(bm, [a, b, C[g]], None, 0, False)
        nxt = R0[((g + 1) % 4) * n]
        add_face(bm, [grp[-1], nxt, C[(g + 1) % 4], C[g]], None, 0, False)
    # recess walls and back plane
    yb = -0.160
    Cb = [vert(bm, (c.co.x, yb, c.co.z)) for c in C]
    for g in range(4):
        add_face(bm, [C[g], C[(g + 1) % 4], Cb[(g + 1) % 4], Cb[g]], None, 0, False)
    add_face(bm, list(Cb), None, 1, False)
    # speaker grille slots (dark bars) on the right of the bezel
    for k in range(6):
        grid_box(bm, (0.075, 0.0016, 0.0035), (0.185, -0.1997, 0.380 + 0.0105 * k - 0.026), (1, 1, 1), mat=1)
    # knobs and channel dial (axis toward -y)
    prof_k = [(0.0205, 0.0), (0.0205, 0.013), (0.0178, 0.0195), (0.0, 0.0215)]
    _lathe_y(bm, prof_k, 12, (0.185, -0.1995, 0.285), 1, flute=0.07)
    _lathe_y(bm, prof_k, 12, (0.185, -0.1995, 0.205), 1, flute=0.07)
    prof_d = [(0.037, 0.0), (0.037, 0.010), (0.0325, 0.0128), (0.0, 0.0128)]
    _lathe_y(bm, prof_d, 16, (0.185, -0.1995, 0.105), 1, flute=0.05)
    # pointer ridges on the knobs
    for z in (0.285, 0.205):
        grid_box(bm, (0.003, 0.003, 0.014), (0.185, -0.1995 - 0.0210, z + 0.007), (1, 1, 1), mat=0)
    grid_box(bm, (0.004, 0.003, 0.02), (0.185, -0.1995 - 0.0125, 0.105 + 0.0255), (1, 1, 1), mat=0)
    # rear vents on the sloped top of the tube housing
    ang = math.atan2(0.395 - 0.345, 0.14 - 0.05)
    for k in range(9):
        n1 = set(bm.verts)
        grid_box(bm, (0.020, 0.008, 0.004), (-0.088 + 0.022 * k, 0.0, 0.0), (1, 1, 1), mat=1)
        for v in added(bm, n1):
            y, z = v.co.y, v.co.z
            ca, sa = math.cos(ang), math.sin(ang)
            v.co = Vector((v.co.x, 0.095 + y * ca + z * sa, 0.3695 - y * sa + z * ca))
    # feet
    for sx in (-1, 1):
        for sy in (-1, 1):
            grid_box(bm, (0.045, 0.045, 0.021), (sx * 0.195, sy * 0.17, 0.0105), (1, 1, 1), mat=1)
    # cut power cable stub
    cp = [(0.06, 0.200, 0.165), (0.062, 0.2105, 0.160), (0.066, 0.219, 0.150), (0.068, 0.225, 0.139)]
    rg = tube(bm, cp, 0.0058, 6, mat=1, caps=(False, False))
    add_face(bm, list(rg[-1]), None, 2, False)
    # uv: tiles (1 m = 1 uv unit)
    def uvf(f, co):
        nrm = f.normal
        ax, ay, az = abs(nrm.x), abs(nrm.y), abs(nrm.z)
        if az >= ax and az >= ay:
            return (0.5 + co.x + 0.25, 0.5 + co.y + 0.225)
        if ay >= ax:
            return (co.x + 0.25, (0.0 if nrm.y < 0 else 0.5) + co.z)
        return (0.5 + co.y + 0.225, co.z)
    bm.normal_update()
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    uv_apply(bm, uvf)
    # screen: separate curved glass in the recess, uv 0..1
    sc = bmesh.new()
    NXs, NZs = 12, 9
    xc, zc = (S[0] + S[1]) / 2, (S[2] + S[3]) / 2
    G = [[None] * (NZs + 1) for _ in range(NXs + 1)]
    for i in range(NXs + 1):
        for j in range(NZs + 1):
            x = S[0] + (S[1] - S[0]) * i / NXs
            z = S[2] + (S[3] - S[2]) * j / NZs
            bulge = 0.012 * (1 - ((x - xc) / 0.155) ** 2) * (1 - ((z - zc) / 0.12) ** 2)
            G[i][j] = vert(sc, (x, -0.170 - bulge, z))
    for i in range(NXs):
        for j in range(NZs):
            add_face(sc, [G[i][j], G[i + 1][j], G[i + 1][j + 1], G[i][j + 1]],
                     [(i / NXs, j / NZs), ((i + 1) / NXs, j / NZs), ((i + 1) / NXs, (j + 1) / NZs), (i / NXs, (j + 1) / NZs)],
                     0, True)
    return [("crt_tv", bm, ["corner_tv_plastic", "corner_tv_dark", "corner_rust"]), ("crt_screen", sc, ["corner_screen"])]


# =============================================================== 11/12 spoons
def _spoon(bent):
    L = 0.20
    sk = [0, .06, .13, .22, .32, .43, .54, .62, .68, .76, .84, .92, 1.0]
    hwk = [(0, .0072), (.06, .0058), (.30, .0042), (.55, .0042), (.64, .0055), (.70, .0105), (.78, .0185), (.84, .0215),
           (.92, .0170), (.97, .0090), (1.0, .0020)]
    zlk = [(0, 0.0), (.15, .0035), (.35, .0075), (.55, .0125), (.66, .0120), (.74, .0060), (.82, 0.0), (.92, .0015), (1.0, .0055)]

    def interp(tab, s):
        xs_, ys_ = zip(*tab)
        return float(np.interp(s, xs_, ys_))

    # centre line
    fine = np.linspace(0, 1, 2001)
    theta = np.zeros_like(fine)
    if bent:
        theta = np.radians(40.0) * np.array([sstep(0.26, 0.34, s) for s in fine])
    dx = np.sin(theta) * L / 2000
    dy = np.cos(theta) * L / 2000
    cx = np.concatenate([[0], np.cumsum(dx[1:])])
    cy = np.concatenate([[0], np.cumsum(dy[1:])])
    th_at = lambda s: float(np.interp(s, fine, theta))
    cx_at = lambda s: float(np.interp(s, fine, cx))
    cy_at = lambda s: float(np.interp(s, fine, cy))
    bm = bmesh.new()
    NT = 6
    top, bot = {}, {}
    for i, s in enumerate(sk):
        for j in range(NT + 1):
            t = -1 + 2 * j / NT
            hw = interp(hwk, s)
            th = th_at(s)
            px = cx_at(s) + math.cos(th) * hw * t
            py = cy_at(s) - math.sin(th) * hw * t
            depth = 0.012 * (math.sin(math.pi * min(max((s - 0.66) / 0.34, 0), 1)) ** 0.7)
            zb = interp(zlk, s) + depth * t * t
            thick = 0.0011 * (1 - abs(t) ** 4) * sstep(0.0, 0.04, s) * sstep(1.0, 0.96, s)
            bot[(i, j)] = vert(bm, (px, py, zb))
            top[(i, j)] = vert(bm, (px, py, zb + thick))
    for i in range(len(sk) - 1):
        for j in range(NT):
            add_face(bm, [top[(i, j + 1)], top[(i + 1, j + 1)], top[(i + 1, j)], top[(i, j)]], None, 0, True)
            add_face(bm, [bot[(i, j)], bot[(i + 1, j)], bot[(i + 1, j + 1)], bot[(i, j + 1)]], None,
                     1 if (bent and sk[i] >= 0.60) else 0, True)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-7)
    bm.normal_update()
    uv_apply(bm, lambda f, co: (co.x / 0.25 + 0.4, co.y / 0.21))
    return bm


def model_spoon():
    return [("spoon", _spoon(False), ["corner_steel", "corner_steel_burnt"])]


def model_spoon_bent():
    return [("spoon_bent", _spoon(True), ["corner_steel", "corner_steel_burnt"])]


# =============================================================== 13 foil
def model_foil():
    NX, NY = 14, 10
    W, Hh = 0.14, 0.10
    from corner_lib import blur
    H = blur(foil_height(FOIL_N), 6.0)
    H = np.clip(0.5 + (H - H.mean()) / (H.std() * 5.0), 0, 1)
    rng = np.random.default_rng(31)
    low = [(rng.uniform(-0.06, 0.06), rng.uniform(-0.04, 0.04), rng.uniform(0.02, 0.05), rng.uniform(-0.004, 0.006)) for _ in range(6)]
    hx, hy = (HOLE_UV[0] - 0.5) * W, (HOLE_UV[1] - 0.5) * Hh

    def hs(x, y):
        u, v = x / W + 0.5, y / Hh + 0.5
        c, r = min(int(u * FOIL_N), FOIL_N - 1), min(int((1 - v) * FOIL_N), FOIL_N - 1)
        return float(H[r, c])

    removed = set()
    for i in range(NX):
        for j in range(NY):
            cx_ = -W / 2 + W * (i + 0.5) / NX
            cy_ = -Hh / 2 + Hh * (j + 0.5) / NY
            d = math.hypot((cx_ - hx) / 0.0165, (cy_ - hy) / 0.0125)
            if d < 1.0 + 0.35 * (rng.random() - 0.5):
                removed.add((i, j))
    rim = set()
    for (i, j) in removed:
        for a, b in ((0, 0), (1, 0), (0, 1), (1, 1)):
            rim.add((i + a, j + b))
    bm = bmesh.new()
    T, B = {}, {}
    for i in range(NX + 1):
        for j in range(NY + 1):
            x, y = -W / 2 + W * i / NX, -Hh / 2 + Hh * j / NY
            z = 0.0030 + 0.0085 * hs(x, y)
            z += 0.0035 * ((x / (W / 2)) ** 2 + (y / (Hh / 2)) ** 2) * 0.6
            for (lx, ly, lr, la) in low:
                z += la * math.exp(-((x - lx) ** 2 + (y - ly) ** 2) / lr ** 2)
            edge = i in (0, NX) or j in (0, NY) or (i, j) in rim
            T[(i, j)] = vert(bm, (x, y, z))
            B[(i, j)] = vert(bm, (x, y, z if edge else z - 0.0008))
    for i in range(NX):
        for j in range(NY):
            if (i, j) in removed:
                continue
            add_face(bm, [T[(i, j)], T[(i + 1, j)], T[(i + 1, j + 1)], T[(i, j + 1)]], None, 0, True)
            add_face(bm, [B[(i, j + 1)], B[(i + 1, j + 1)], B[(i + 1, j)], B[(i, j)]], None, 0, True)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-7)
    bm.normal_update()
    uv_apply(bm, lambda f, co: (co.x / W + 0.5, co.y / Hh + 0.5))
    return [("foil", bm, ["corner_foil"])]


# =============================================================== 14 fly
def model_fly():
    bm = bmesh.new()
    body = [(0.0048, (0.0009, 0.0010)), (0.0033, (0.0017, 0.0019)), (0.0010, (0.0021, 0.0020)),
            (-0.0020, (0.0020, 0.0021)), (-0.0048, (0.0003, 0.0003))]
    tube(bm, [(0, y, 0.0003 if y > 0 else 0) for y, r in body], [r for y, r in body], 5, 0, caps=(True, True))
    uv_apply(bm, lambda f, co: (0.25 + co.x * 50, 0.5 + co.y * 100))
    for sx in (-1, 1):
        q = [vert(bm, (sx * 0.0012, 0.0018, 0.0019)), vert(bm, (sx * 0.0012, -0.0002, 0.0019)),
             vert(bm, (sx * 0.0036, -0.0044, 0.0031)), vert(bm, (sx * 0.0032, -0.0020, 0.0031))]
        uvs = [(0.5, 0.2), (0.5, 0.8), (1.0, 0.8), (1.0, 0.2)]
        add_face(bm, q, uvs, 0, False)
        add_face(bm, list(reversed(q)), list(reversed(uvs)), 0, False)
    return [("fly", bm, ["corner_fly"])]
