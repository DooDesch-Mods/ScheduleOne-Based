"""Stage 1: geometry, UVs and skin weights for Mr. Vance, on the game's own NPC armature.

Run: blender.exe -b --python-exit-code 1 --python build_vance.py
Writes vance.blend (armature untouched, five meshes), ref_bones.json (armature before) and uv_layout.json.

Method: the reference body (vanilla_avatar.glb) is only used as a guide. Every Vance surface is lofted from
ring tables measured on that body (see the tables in vance_common.py), made thinner for the gaunt look, and
skinned by nearest-surface weight transfer from the reference body (own implementation, barycentric on the
nearest reference polygon), smoothed, limited to 4 influences and normalised. Hands use analytic finger
weights on the Index/Thumb chains. The armature object and its bones are never touched.
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import random
from vance_common import *
import vance_common as vc
from mathutils.bvhtree import BVHTree
from mathutils import interpolate

rng = np.random.default_rng(1994)
random.seed(1994)

# ---------------------------------------------------------------------------------------------
# import reference, record the armature before anything else happens
# ---------------------------------------------------------------------------------------------
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=GLB)
arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
ref_body = bpy.data.objects["Body_LOD0"]
ref_face = bpy.data.objects["Face"]
bone_names = [b.name for b in arm.data.bones]
NB = len(bone_names)
BI = {n: i for i, n in enumerate(bone_names)}


def bone_record():
    rec = {}
    for b in arm.data.bones:
        axis = (b.tail_local - b.head_local).normalized()
        _, roll = bpy.types.Bone.AxisRollFromMatrix(b.matrix_local.to_3x3(), axis=axis)
        rec[b.name] = {"head": list(b.head_local), "tail": list(b.tail_local), "roll": roll,
                       "parent": b.parent.name if b.parent else None,
                       "matrix_local": [list(r) for r in b.matrix_local]}
    return rec


json.dump(bone_record(), open(REF_BONES_JSON, "w"), indent=1)
log("recorded", NB, "bones to", REF_BONES_JSON)

# reference weights + BVH
dg = bpy.context.evaluated_depsgraph_get()
ref_bvh = BVHTree.FromObject(ref_body, dg)
rme = ref_body.data
Wref = np.zeros((len(rme.vertices), NB))
gname = {vg.index: vg.name for vg in ref_body.vertex_groups}
for v in rme.vertices:
    for g in v.groups:
        Wref[v.index, BI[gname[g.group]]] = g.weight


def transfer(points):
    out = np.zeros((len(points), NB))
    for k, p in enumerate(points):
        loc, nrm, fi, dist = ref_bvh.find_nearest(p)
        poly = rme.polygons[fi]
        vs = [rme.vertices[i].co for i in poly.vertices]
        ws = interpolate.poly_3d_calc(vs, loc)
        for vi, w in zip(poly.vertices, ws):
            out[k] += w * Wref[vi]
    s = out.sum(axis=1, keepdims=True)
    s[s == 0] = 1
    return out / s


def smooth_weights(W, faces, iters, lam=0.5):
    n = W.shape[0]
    nb = [set() for _ in range(n)]
    for f in faces:
        for i in range(len(f)):
            a, b = f[i], f[(i + 1) % len(f)]
            nb[a].add(b)
            nb[b].add(a)
    for _ in range(iters):
        Wn = W.copy()
        for i in range(n):
            if nb[i]:
                m = np.mean([W[j] for j in nb[i]], axis=0)
                Wn[i] = (1 - lam) * W[i] + lam * m
        W = Wn
    return W


def limit4(W):
    out = np.zeros_like(W)
    for i in range(W.shape[0]):
        idx = np.argsort(W[i])[::-1][:4]
        vals = W[i][idx]
        vals = np.where(vals > 0.004, vals, 0)
        s = vals.sum()
        if s <= 0:
            vals = np.zeros(4)
            vals[0] = 1
            s = 1
        out[i, idx] = vals / s
    return out


# ---------------------------------------------------------------------------------------------
# head surface (gaunt face sculpt), used by body, hair and lamp
# ---------------------------------------------------------------------------------------------
HE = 2.0 / HEAD_EXP


def head_point(theta, z, off=0.0, sculpt=True):
    """Point on the head at angle theta (0 = front, + toward his left/+x) and height z."""
    a, cy, d = head_dims(z)
    # gaunt jaw: the lower face is narrower
    a *= skull_w(z)
    d *= skull_d(z)
    c, s = math.cos(theta), math.sin(theta)
    x = a * spow(s, HE)
    y = cy - d * spow(c, HE)
    disp = 0.0
    if sculpt and c > 0:
        disp = face_displacement(x, z) * smoothstep(0.0, 0.35, c)
    nx, ny = x / (a * a), (y - cy) / (d * d)
    nl = math.hypot(nx, ny) or 1.0
    nx, ny = nx / nl, ny / nl
    dz = off * smoothstep(1.84, 1.888, z)
    return Vector((x + nx * (disp + off), y + ny * (disp + off), z + dz))


def head_surface_y(x, z):
    """Front surface y at (x, z) including the sculpt (used to seat eyes and teeth)."""
    a, cy, d = head_dims(z)
    a *= skull_w(z)
    d *= skull_d(z)
    s = max(-1.0, min(1.0, spow(x / a, 1.0 / HE)))
    c = math.sqrt(max(0.0, 1 - s * s))
    return cy - d * (c ** HE) - face_displacement(x, z)


HEAD_THETAS = sorted(set(
    [math.radians(-180)] +
    [math.radians(-70 + 140 * k / 40) for k in range(41)] +
    [math.radians(70 + 220 * k / 14 - 360) if (70 + 220 * k / 14) >= 180 - 1e-9 else math.radians(70 + 220 * k / 14) for k in range(1, 14)]))
HEAD_THETAS = [t for t in HEAD_THETAS if abs(t - math.pi) > 1e-6]


def head_u(th):
    d = math.degrees(th)
    if -70 <= d <= 70:
        return 0.15 + 0.70 * (d + 70) / 140
    if d < -70:
        return 0.15 * (d + 180) / 110
    return 0.85 + 0.15 * (d - 70) / 110


HEAD_Z = ([1.598, 1.607, 1.616] + [round(1.622 + 0.006 * k, 4) for k in range(0, 39)] +
          [1.850, 1.862, 1.872, 1.880, 1.8855])
HEAD_Z = sorted(set(HEAD_Z))

# ---------------------------------------------------------------------------------------------
# BODY
# ---------------------------------------------------------------------------------------------
BB = Builder()
set_builder(BB)
Z, X, Y = Vector((0, 0, 1)), Vector((1, 0, 0)), Vector((0, 1, 0))


def tag_head(n):
    return "head"


# --- head
rings = [[head_point(th, z) for th in HEAD_THETAS] for z in HEAD_Z]
centers = [Vector((0, head_dims(z)[1], z)) for z in HEAD_Z]
head_grid = tube(BB, "head", centers, [0.1] * len(HEAD_Z), [0.1] * len(HEAD_Z), -Y, thetas=HEAD_THETAS,
                 cap0="flat", cap1=None, tag="head", rings=rings, u_map=head_u)
# top: close with a fan to the pole
top_ring = head_grid[-1]
pole = BB.vert(Vector((0, head_dims(HEAD_Z[-1])[1], HEAD_TOP_Z)), tag="head")
NH = len(HEAD_THETAS)
for j in range(NH):
    j2 = (j + 1) % NH
    u0 = head_u(HEAD_THETAS[j])
    u1 = head_u(HEAD_THETAS[j2]) if j2 != 0 else 1.0
    ids = [top_ring[j], top_ring[j2], pole]
    uvs = [(u0, 1.0), (u1, 1.0), ((u0 + u1) / 2, 1.0)]
    nrm = (BB.v[ids[1]] - BB.v[ids[0]]).cross(BB.v[ids[2]] - BB.v[ids[0]])
    if nrm.z < 0:
        ids.reverse(); uvs.reverse()
    BB.face(ids, uvs, "head")
BB.psize["head"] = (0.6, 0.3)

# --- neck
neck_z = [1.50, 1.54, 1.58, 1.62, 1.66, 1.70]
nc = [Vector((0, 0.002 + 0.01 * (1 - smoothstep(1.5, 1.66, z)) - 0.012 * smoothstep(1.6, 1.7, z), z)) for z in neck_z]
neck_grid = tube(BB, "neck", nc, [0.045, 0.039, 0.035, 0.033, 0.034, 0.036], [0.046, 0.040, 0.036, 0.034, 0.035, 0.037], Y,
                 thetas=[2 * math.pi * j / 16 for j in range(16)], cap0=None, cap1=None, tag="neck", n_exp=2.2)
for row in neck_grid:
    for vi in row:
        p = BB.v[vi]
        cyn = 0.002 + 0.01 * (1 - smoothstep(1.5, 1.66, p.z)) - 0.012 * smoothstep(1.6, 1.7, p.z)
        if p.y < cyn + 0.012:
            d = 0.0105 * math.exp(-((p.x / 0.009) ** 2 + ((p.z - 1.598) / 0.013) ** 2))           # Adam's apple
            xt = 0.012 + 0.020 * (p.z - 1.50) / 0.18
            for sg in (1, -1):
                d += 0.0065 * math.exp(-((p.x - sg * xt) / 0.0065) ** 2) * smoothstep(1.50, 1.54, p.z) * smoothstep(1.69, 1.64, p.z)
            d -= 0.004 * math.exp(-((p.x / 0.008) ** 2)) * smoothstep(1.52, 1.56, p.z) * smoothstep(1.60, 1.58, p.z) * 0   # keep notch simple
            n = Vector((p.x / 0.045 ** 2, p.y - cyn, 0)).normalized()
            BB.v[vi] = p + n * d
# ears
for sx_, sd_ in ((1, "L"), (-1, "R")):
    ex_ = [0.109, 0.119, 0.128, 0.135, 0.140]
    ey_ = head_dims(1.735)[1] + 0.008
    ec = [Vector((sx_ * x, ey_, 1.737)) for x in ex_]
    tube(BB, "ear" + sd_, ec, [0.011, 0.019, 0.017, 0.012, 0.006], [0.020, 0.032, 0.030, 0.022, 0.012], Z,
         thetas=[2 * math.pi * j / 10 for j in range(10)], cap0="flat", cap1="dome", tag="head", n_exp=2.4)

# --- torso
tz = [0.775, 0.80, 0.84, 0.88, 0.93, 1.00, 1.08, 1.16, 1.24, 1.32, 1.39, 1.44, 1.48, 1.51, 1.54, 1.565]
tc, ta, tb = [], [], []
for z in tz:
    hw, cy, hd = torso_profile(z)
    tc.append(Vector((0, cy, z)))
    ta.append(hw)
    tb.append(hd)
tube(BB, "torso", tc, ta, tb, Y, thetas=[2 * math.pi * j / 18 for j in range(18)], cap0="flat", cap1="flat",
     tag="torso", n_exp=2.4)
TORSO_GRID_RANGE = (0, len(tz))

# rib / collarbone / hip sculpt on the torso vertices (gaunt: ribs, collarbones, sternum notch)
torso_vids = [i for i, t in enumerate(BB.tag) if t == "torso"]


def torso_sculpt(p, strength=1.0):
    d = 0.0
    z, x, y = p.z, p.x, p.y
    front = y < torso_profile(z)[1]
    if front and 1.20 < z < 1.40:
        # five rib ridges, stronger on the sides, fading at the sternum
        ph = (z - 1.20) / 0.20 * 5 * math.pi * 2
        d += 0.0045 * (0.5 + 0.5 * math.sin(ph)) * smoothstep(0.015, 0.06, abs(x)) * smoothstep(0.125, 0.09, abs(x)) * 1.0
    if front and 1.475 < z < 1.53:
        # collarbones: two slanted ridges
        slope = 1.50 + 0.03 * (1 - abs(x) / 0.12)
        d += 0.006 * math.exp(-((z - (1.49 + 0.012 * (abs(x) / 0.12))) / 0.009) ** 2) * smoothstep(0.015, 0.04, abs(x)) * smoothstep(0.14, 0.10, abs(x))
    if front and 1.44 < z < 1.52 and abs(x) < 0.03:
        d -= 0.007 * math.exp(-((z - 1.50) / 0.013) ** 2) * math.exp(-(x / 0.014) ** 2)
    if front and 0.93 < z < 1.0:
        d += 0.006 * math.exp(-((z - 0.965) / 0.014) ** 2) * smoothstep(0.06, 0.1, abs(x))   # hip bones
    if front and 1.04 < z < 1.2:
        d -= 0.008 * math.exp(-((z - 1.12) / 0.05) ** 2) * math.exp(-(x / 0.06) ** 2)         # hollow belly
    return d * strength


for vi in torso_vids:
    p = BB.v[vi]
    hw, cy, hd = torso_profile(p.z)
    n = Vector(((p.x) / (hw * hw + 1e-9), (p.y - cy) / (hd * hd + 1e-9), 0)).normalized()
    p2 = p + n * torso_sculpt(p)
    BB.v[vi] = p2

# --- arms and hands (left built at sx=+1, right at sx=-1)
def build_arm(sx, side):
    xs = [0.10, 0.15, 0.19, 0.23, 0.27, 0.31, 0.35, 0.385, 0.425, 0.47, 0.51, 0.55, 0.585, 0.615, 0.655]
    cs, a, b = [], [], []
    for x in xs:
        c = arm_center(x)
        cs.append(Vector((sx * x, c.y, c.z)))
        ay, bz = interp_table(ARM_RAD, x)
        # bony elbow and wrist knobs
        ay *= 1 + 0.12 * math.exp(-((x - 0.385) / 0.03) ** 2) + 0.08 * math.exp(-((x - 0.62) / 0.02) ** 2)
        bz *= 1 + 0.12 * math.exp(-((x - 0.385) / 0.03) ** 2) + 0.08 * math.exp(-((x - 0.62) / 0.02) ** 2)
        a.append(ay * 0.88)
        b.append(bz * 0.90)
    tube(BB, "arm" + side, cs, a, b, Z, thetas=[2 * math.pi * j / 12 for j in range(12)], cap0="flat", cap1="flat",
         tag="arm" + side, n_exp=2.2)
    # palm
    px = [0.60, 0.64, 0.675, 0.705, 0.722]
    pc, pa, pb = [], [], []
    for x, aa, bb in zip(px, [0.0185, 0.0205, 0.028, 0.032, 0.030], [0.012, 0.0125, 0.0125, 0.0115, 0.010]):
        zc = 1.3632 + (1.3439 - 1.3632) * (x - 0.6417) / 0.1
        pc.append(Vector((sx * x, 0.0225 + 0.0045 * smoothstep(0.64, 0.72, x), zc)))
        pa.append(aa)
        pb.append(bb)
    tube(BB, "palm" + side, pc, pa, pb, Z, thetas=[2 * math.pi * j / 10 for j in range(10)], cap0="flat", cap1="flat",
         tag="palm" + side, n_exp=2.4)
    # four fingers on the Index chain (tags carry the chain and |x| for analytic weights)
    f_y = [0.004, 0.0185, 0.033, 0.0465]
    f_tip = [0.834, 0.847, 0.832, 0.806]
    f_r = [0.0058, 0.0060, 0.0055, 0.0046]
    for k in range(4):
        xs_f = [0.700, 0.718, 0.738, 0.756, 0.774, 0.794, f_tip[k] - 0.004, f_tip[k] + 0.010]
        rs = [1.0, 1.22, 0.84, 1.16, 0.80, 1.05, 0.70, 0.56]    # knuckle swellings, then the long nail
        fc, fa, fb, ft = [], [], [], []
        for x, rr in zip(xs_f, rs):
            zc = 1.3632 + (1.3439 - 1.3632) * (x - 0.6417) / 0.1 - 0.001
            fc.append(Vector((sx * x, f_y[k], zc)))
            fa.append(f_r[k] * rr)
            fb.append(f_r[k] * rr * (0.9 if rr > 0.6 else 0.40))
            ft.append(("finger", side, x))
        tube(BB, "finger%s%d" % (side, k), fc, fa, fb, Z, thetas=[2 * math.pi * j / 6 for j in range(6)],
             cap0=None, cap1="dome", tags=ft, n_exp=2.0, dome=0.8)
    # thumb through the thumb bone heads
    th_pts = [(0.668, 0.010, 1.3550), (0.6756, -0.0015, 1.3526), (0.7028, -0.0201, 1.3441), (0.7171, -0.0378, 1.3370),
              (0.7301, -0.0458, 1.3314), (0.7390, -0.0525, 1.3280)]
    th_r = [0.0100, 0.0092, 0.0078, 0.0068, 0.0060, 0.0048]
    tcn = [Vector((sx * p[0], p[1], p[2])) for p in th_pts]
    arcs = [0.0]
    for i in range(1, len(tcn)):
        arcs.append(arcs[-1] + (tcn[i] - tcn[i - 1]).length)
    tt = [("thumb", side, s) for s in arcs]
    tube(BB, "thumb" + side, tcn, th_r, [r * 0.9 for r in th_r], Z, thetas=[2 * math.pi * j / 6 for j in range(6)],
         cap0="flat", cap1="dome", tags=tt, n_exp=2.0, dome=0.8)
    return arcs


thumb_arcs = build_arm(1, "L")
build_arm(-1, "R")


# --- legs and feet
def build_leg(sx, side):
    zs = [0.93, 0.86, 0.80, 0.72, 0.64, 0.57, 0.52, 0.47, 0.42, 0.36, 0.30, 0.22, 0.15, 0.10, 0.07, 0.05]
    cs, a, b = [], [], []
    for z in zs:
        ax_, by_, cy_ = None, None, None
        _, ax0, by0, cy0 = (z,) + interp_table(LEG_REF, z)
        # gaunt: thinner, bony knee
        kn = 1 + 0.10 * math.exp(-((z - 0.49) / 0.04) ** 2)
        a.append(ax0 * 0.80 * kn)
        b.append(by0 * 0.78 * kn)
        cs.append(Vector((sx * leg_cx(z), cy0, z)))
    tube(BB, "leg" + side, cs, a, b, Y, thetas=[2 * math.pi * j / 12 for j in range(12)], cap0="flat", cap1="flat",
         tag="leg" + side, n_exp=2.2)
    # foot: rings in y-planes, flat sole
    ys = [0.072, 0.062, 0.045, 0.025, 0.005, -0.015, -0.035, -0.055, -0.075, -0.092]
    hh = [0.040, 0.062, 0.068, 0.068, 0.062, 0.052, 0.044, 0.036, 0.028, 0.020]
    ww = [0.020, 0.027, 0.029, 0.029, 0.028, 0.027, 0.028, 0.029, 0.030, 0.029]
    fc, fa, fb = [], [], []
    for y, h, w in zip(ys, hh, ww):
        cx = 0.1282 + (0.1199 - 0.1282) * smoothstep(0.03, -0.14, y)
        fc.append(Vector((sx * cx, y, 0.0015 + h / 2)))
        fa.append(w)
        fb.append(h / 2)
    tube(BB, "foot" + side, fc, fa, fb, Z, thetas=[2 * math.pi * j / 10 for j in range(10)], cap0="dome", cap1="flat",
         tag="foot" + side, n_exp=2.6, dome=0.5)
    # five toes, big toe on the inner side
    offs = [-0.0215, -0.0105, 0.0, 0.0095, 0.0175]
    trad = [0.0095, 0.0072, 0.0065, 0.0058, 0.0050]
    tend = [-0.152, -0.143, -0.136, -0.128, -0.117]
    for t_ in range(5):
        x_ = sx * (0.1215 + offs[t_])
        r_ = trad[t_]
        tcs = [Vector((x_, y_, 0.0015 + r_ * 0.8 + 0.004 * (1 - (-0.082 - y_) / 0.07))) for y_ in
               (-0.080, -0.080 + (tend[t_] + 0.080) * 0.45, -0.080 + (tend[t_] + 0.080) * 0.8, tend[t_])]
        tube(BB, "toe%s%d" % (side, t_), tcs, [r_, r_ * 1.05, r_ * 0.95, r_ * 0.78], [r_ * 0.80, r_ * 0.84, r_ * 0.76, r_ * 0.62], Z,
             thetas=[2 * math.pi * j / 6 for j in range(6)], cap0=None, cap1="dome", tag="foot" + side, n_exp=2.0, dome=0.7)


build_leg(1, "L")
build_leg(-1, "R")

# --- eyes (front hemisphere about the Y axis, planar UV) and teeth
EYE_PART = {}


def build_eye(side):
    sx = 1 if side == "L" else -1
    ex, ez = EYE_CENTER[0] * sx, EYE_CENTER[1]
    ys = head_surface_y(ex, ez)
    cy = ys + 0.0075                       # centre sits deep behind the socket surface, the cap shows through
    rr = EYE_R
    phis = [0, 25, 50, 70, 90]
    cols = 12
    ids_rows = []
    for k, ph in enumerate(phis):
        ph = math.radians(ph)
        ring = []
        if k == 0:
            ring = [BB.vert((ex, cy - rr, ez), tag="eye" + side)] * cols
        else:
            for j in range(cols):
                an = 2 * math.pi * j / cols
                ring.append(BB.vert((ex + rr * math.sin(ph) * math.cos(an), cy - rr * math.cos(ph),
                                     ez + rr * math.sin(ph) * math.sin(an)), tag="eye" + side))
        ids_rows.append(ring)

    def uvp(vid):
        p = BB.v[vid]
        return (0.5 + 0.45 * (p.x - ex) / rr, 0.5 + 0.45 * (p.z - ez) / rr)

    for k in range(len(phis) - 1):
        for j in range(cols):
            j2 = (j + 1) % cols
            a_, b_, c_, d_ = ids_rows[k][j], ids_rows[k][j2], ids_rows[k + 1][j2], ids_rows[k + 1][j]
            if k == 0:
                ids = [a_, c_, d_]
            else:
                ids = [a_, d_, c_, b_]
            # outward = toward -y at the pole: make the normal point away from the centre
            ctr = Vector((ex, cy, ez))
            fc_ = sum((BB.v[i] for i in ids), Vector()) / len(ids)
            nrm = (BB.v[ids[1]] - BB.v[ids[0]]).cross(BB.v[ids[2]] - BB.v[ids[0]])
            if nrm.dot(fc_ - ctr) < 0:
                ids.reverse()
            BB.face(ids, [uvp(i) for i in ids], "eye" + side)
    # back cap at the equator (hidden): zero-area UV
    ring = ids_rows[-1]
    top = BB.vert((ex, cy, ez), tag="eye" + side)
    for j in range(cols):
        j2 = (j + 1) % cols
        ids = [ring[j], ring[j2], top]
        BB.face(ids, [(0.01, 0.01)] * 3, "eye" + side)
    BB.psize["eye" + side] = (0.12, 0.12)
    EYE_PART[side] = (ex, cy, ez, rr)


build_eye("L")
build_eye("R")

# teeth: boxes without a back face, in the mouth recess; a few missing, uneven heights
mouth_z = 1.652
TEETH = []
up_x = [-0.024, -0.016, -0.006, 0.003, 0.012, 0.021]
up_skip = {1, 4}
lo_x = [-0.019, -0.010, 0.001, 0.011, 0.019]
lo_skip = {1, 3}
for row, xs_, skip in (("up", up_x, up_skip), ("lo", lo_x, lo_skip)):
    for i, x in enumerate(xs_):
        if i in skip:
            continue
        w = 0.0050 + 0.0020 * rng.random()
        h = (0.013 if row == "up" else 0.011) * (0.7 + 0.9 * rng.random())
        anchor = mouth_z + 0.0085 if row == "up" else mouth_z - 0.0085
        zc = anchor - h / 2 if row == "up" else anchor + h / 2
        tilt = (rng.random() - 0.5) * 0.9
        y_s = head_surface_y(x, zc) + 0.0030
        depth = 0.0050
        TEETH.append((x, y_s, zc, w, h, depth, tilt, row))
for ti, (x, ys_, zc, w, h, dep, tilt, row) in enumerate(TEETH):
    # 8 verts of a small box; front at ys_-dep*0.3, back at ys_+dep
    pts = []
    for dy in (-dep * 0.35, dep):
        for dz in (-h / 2, h / 2):
            for dx in (-w / 2, w / 2):
                tip_ = (dz < 0) if row == "up" else (dz > 0)
                px_ = x + dx * (0.45 if tip_ else 1.0) + tilt * dz
                pts.append(BB.vert((px_, ys_ + dy, zc + dz), tag="teeth"))
    # index = dy*4 + dz*2 + dx
    def q(a_, b_, c_, d_, u0, v0, u1, v1):
        BB.face([pts[a_], pts[b_], pts[c_], pts[d_]], [(u0, v0), (u1, v0), (u1, v1), (u0, v1)], "teeth", smooth=False)
    # front (dy=0): verts 0..3 ; -y facing: order (0,1,3,2) viewed from -y
    q(1, 0, 2, 3, 0.1, 0.1, 0.9, 0.9)
    q(4, 5, 7, 6, 0.1, 0.1, 0.9, 0.9)     # back (hidden)
    q(0, 4, 6, 2, 0.1, 0.1, 0.9, 0.9)     # left side
    q(5, 1, 3, 7, 0.1, 0.1, 0.9, 0.9)     # right side
    q(2, 6, 7, 3, 0.1, 0.1, 0.9, 0.9)     # top
    q(0, 1, 5, 4, 0.1, 0.1, 0.9, 0.9)     # bottom
BB.psize["teeth"] = (0.10, 0.05)
# fix winding of all teeth faces to point away from their own centre
for fi, p_ in enumerate(BB.part):
    if p_ != "teeth":
        continue
    ids = BB.f[fi]
    fc_ = sum((BB.v[i] for i in ids), Vector()) / len(ids)
    # tooth centre = mean of the 8 verts of that tooth (consecutive blocks of 8)
    base = (ids[0] // 1)
for ti in range(len(TEETH)):
    pass
# per-tooth winding fix
tooth_vids = [i for i, t in enumerate(BB.tag) if t == "teeth"]
tooth_groups = [tooth_vids[i:i + 8] for i in range(0, len(tooth_vids), 8)]
v2g = {}
for gi, g in enumerate(tooth_groups):
    for vi in g:
        v2g[vi] = gi
for fi, p_ in enumerate(BB.part):
    if p_ != "teeth":
        continue
    ids = BB.f[fi]
    g = tooth_groups[v2g[ids[0]]]
    cen = sum((BB.v[i] for i in g), Vector()) / 8
    fc_ = sum((BB.v[i] for i in ids), Vector()) / len(ids)
    nrm = (BB.v[ids[1]] - BB.v[ids[0]]).cross(BB.v[ids[2]] - BB.v[ids[0]])
    if nrm.dot(fc_ - cen) < 0:
        BB.f[fi] = tuple(reversed(ids))
        BB.uv[fi] = list(reversed(BB.uv[fi]))

log("body tris (before triangulation)", sum(len(f) - 2 for f in BB.f))

# ---------------------------------------------------------------------------------------------
# SHIRT: ribbed sleeveless undershirt and briefs
# ---------------------------------------------------------------------------------------------
SB = Builder()
set_builder(SB)
sz = [0.93, 0.98, 1.04, 1.10, 1.17, 1.24, 1.31, 1.38, 1.44, 1.49, 1.525, 1.552]
sc_, sa, sb_ = [], [], []
for z in sz:
    hw, cy, hd = torso_profile(z)
    sc_.append(Vector((0, cy, z)))
    sa.append(hw + 0.009)
    sb_.append(hd + 0.009)
# funnel closing round the neck: the rim is a smooth ring just under the Adam's apple (z 1.598)
for z_, a_, b_, cy_ in ((1.566, 0.071, 0.061, 0.0015), (1.576, 0.052, 0.050, 0.005), (1.584, 0.043, 0.043, 0.0075)):
    sc_.append(Vector((0, cy_, z_)))
    sa.append(a_)
    sb_.append(b_)
N_S = 24
s_thetas = [2 * math.pi * j / N_S for j in range(N_S)]
shirt_first = len(SB.f)
sgrid = tube(SB, "shirt", sc_, sa, sb_, Y, thetas=s_thetas, cap0=None, cap1=None, tag="shirt", n_exp=2.4)
# fit to ribs: half strength sculpt
for i, z in enumerate(sz):
    for j in range(N_S):
        vi = sgrid[i][j]
        p = SB.v[vi]
        hw, cy, hd = torso_profile(z)
        n = Vector((p.x / ((hw + 0.009) ** 2), (p.y - cy) / ((hd + 0.009) ** 2), 0)).normalized()
        SB.v[vi] = p + n * torso_sculpt(p, 0.45)
# cut the neck scoop and the armholes (delete faces)
keep = []
for fi, ids in enumerate(SB.f):
    if SB.part[fi] != "shirt":
        keep.append(True)
        continue
    c = sum((SB.v[i] for i in ids), Vector()) / len(ids)
    cyz = torso_profile(c.z)[1]
    drop = False
    if c.z > 1.385 and abs(c.x) > 0.100:
        drop = True                                   # armholes
    if False:
        drop = True                                   # front scoop
    if False:
        drop = True                                   # back neckline
    keep.append(not drop)
# briefs
bz = [0.995, 0.965, 0.93, 0.895, 0.86, 0.83, 0.805, 0.788, 0.774]
bc, ba, bb_ = [], [], []
for z in bz:
    hw, cy, hd = torso_profile(z)
    bc.append(Vector((0, cy, z)))
    ba.append(hw + 0.010)
    bb_.append(hd + 0.010)
n_before = len(SB.f)
bgrid = tube(SB, "briefs", bc, ba, bb_, Y, thetas=[2 * math.pi * j / 24 for j in range(24)], cap0=None, cap1="flat",
             tag="briefs", n_exp=2.4)
for fi in range(n_before, len(SB.f)):
    ids = SB.f[fi]
    c = sum((SB.v[i] for i in ids), Vector()) / len(ids)
    drop = False
    if c.z < 0.88:
        for sx in (1, -1):
            lx, ly = sx * leg_cx(c.z), interp_table(LEG_REF, max(c.z, 0.07))[2]
            lr = min(interp_table(LEG_REF, max(c.z, 0.07))[0] * 0.80, interp_table(LEG_REF, max(c.z, 0.07))[1] * 0.78) + 0.004
            if (c.x - lx) ** 2 + (c.y - ly) ** 2 < lr * lr and abs(c.x) > 0.02:
                drop = True
    keep.append(not drop)
# shorts legs down to mid-thigh so no thigh skin shows between the robe flaps
for sx_ in (1, -1):
    cs_, as_, bs_ = [], [], []
    for z_ in (0.90, 0.84, 0.78, 0.72, 0.66, 0.62):
        ax0, by0, cy0 = interp_table(LEG_REF, z_)
        as_.append(ax0 * 0.80 + 0.010)
        bs_.append(by0 * 0.78 + 0.010)
        cs_.append(Vector((sx_ * leg_cx(z_), cy0, z_)))
    n0_ = len(SB.f)
    tube(SB, "shorts" + ("L" if sx_ > 0 else "R"), cs_, as_, bs_, Y, thetas=[2 * math.pi * j / 12 for j in range(12)], cap0=None, cap1=None,
         tag="briefs", n_exp=2.2)
    keep.extend([True] * (len(SB.f) - n0_))
# apply deletion
nf, nu, np_, ns = [], [], [], []
for fi in range(len(SB.f)):
    if keep[fi]:
        nf.append(SB.f[fi]); nu.append(SB.uv[fi]); np_.append(SB.part[fi]); ns.append(SB.smooth[fi])
SB.f, SB.uv, SB.part, SB.smooth = nf, nu, np_, ns
SB.psize["shirt"] = SB.psize.get("shirt", (0.6, 0.6))

# ---------------------------------------------------------------------------------------------
# ROBE: stiff, filthy bathrobe, open in front, sleeves to the elbows. Solidified at the end.
# ---------------------------------------------------------------------------------------------
RB = Builder()
set_builder(RB)
ROBE = [  # z, half width, front y, back y   (shawl collar on top, loose skirt below)
    (1.585, 0.098, -0.100, 0.100), (1.560, 0.112, -0.108, 0.108), (1.530, 0.140, -0.110, 0.110),
    (1.505, 0.168, -0.112, 0.124), (1.44, 0.176, -0.122, 0.128), (1.34, 0.158, -0.128, 0.120),
    (1.20, 0.150, -0.126, 0.120), (1.05, 0.165, -0.126, 0.134), (0.90, 0.188, -0.137, 0.162),
    (0.72, 0.208, -0.133, 0.153), (0.58, 0.214, -0.132, 0.146),
]
rz = [1.585, 1.560, 1.53, 1.505, 1.44, 1.38, 1.30, 1.20, 1.10, 1.00, 0.90, 0.80, 0.70, 0.64, 0.60]
N_R = 28
r_thetas = [2 * math.pi * j / N_R for j in range(N_R)]
rc, ra, rb = [], [], []
for z in rz:
    hw, fy, by = interp_table(ROBE, z)
    rc.append(Vector((0, (fy + by) / 2, z)))
    ra.append(hw)
    rb.append((by - fy) / 2)
robe_grid = tube(RB, "robe", rc, ra, rb, Y, thetas=r_thetas, cap0=None, cap1=None, tag="robe", n_exp=2.3)
front_j = min(range(N_R), key=lambda j: abs(math.sin(r_thetas[j]) + 1))
back_j = (front_j + N_R // 2) % N_R
for i, z in enumerate(rz):
    for j, th in enumerate(r_thetas):
        vi = robe_grid[i][j]
        p = RB.v[vi]
        cy = rc[i].y
        r = Vector((p.x, p.y - cy, 0))
        if r.length < 1e-6:
            continue
        dj = min(abs(j - front_j), N_R - abs(j - front_j))
        fold = (0.012 + 0.032 * smoothstep(1.3, 0.5, z)) * (math.sin(6 * th + 1.1 * math.sin(z * 4.0)) * 0.5 + math.sin(10 * th + z * 6) * 0.35 + math.sin(4 * th - z * 5) * 0.3)
        fold += 0.011 * (rng.random() - 0.5) * smoothstep(1.3, 0.5, z)
        # rolled lapels along the front edges and a fat shawl collar
        fold += 0.020 * math.exp(-(dj / 2.0) ** 2) * smoothstep(1.58, 1.52, z) * smoothstep(0.95, 1.25, z) if z < 1.58 else 0.0
        fold += 0.014 * smoothstep(1.50, 1.58, z)
        RB.v[vi] = p + r.normalized() * fold
        if i == len(rz) - 1:
            RB.v[vi] = RB.v[vi] + Vector((0, 0, -0.045 * rng.random() * (1 if rng.random() < 0.65 else 0.2)))   # torn hem
DROP = set()
for fi in range((len(rz) - 1) * N_R):
    i, j = divmod(fi, N_R)
    dj = j - front_j
    if rz[i] < 1.60:
        if rz[i] < 1.56 and dj in (-2, 1):
            DROP.add(fi)
        if rz[i] < 0.95 and dj in (-2, -1, 0, 1):
            DROP.add(fi)           # wide split below the belt
        elif dj in (-1, 0):
            DROP.add(fi)
    if rz[i] < 0.85 and j == back_j:
        DROP.add(fi)               # back vent
    if i == len(rz) - 2 and rng.random() < 0.18:
        DROP.add(fi)               # bites out of the hem
RB.psize["robe"] = RB.psize.get("robe", (1.2, 1.2))
# sleeves to mid forearm, heavy and bell shaped, torn at the cuffs
for side, sx in (("L", 1), ("R", -1)):
    xs = [0.105, 0.14, 0.19, 0.24, 0.29, 0.335, 0.38, 0.43, 0.48, 0.52]
    cs, a, b = [], [], []
    for k, x in enumerate(xs):
        c = arm_center(x)
        t = k / (len(xs) - 1)
        cs.append(Vector((sx * x, c.y, c.z - 0.006 - 0.014 * t)))
        a.append(0.072 - 0.016 * t)
        b.append(0.066 - 0.014 * t)
    n0 = len(RB.f)
    tube(RB, "sleeve" + side, cs, a, b, Z, thetas=[2 * math.pi * j / 14 for j in range(14)], cap0=None, cap1=None,
         tag="sleeve" + side, n_exp=2.2)
    for j in range(14):
        if rng.random() < 0.2:
            DROP.add(n0 + (len(xs) - 2) * 14 + j)
for vi, t in enumerate(RB.tag):
    if isinstance(t, str) and t.startswith("sleeve"):
        p = RB.v[vi]
        RB.v[vi] = p + Vector((0, 0.004 * math.sin(vi * 1.7), 0.004 * math.cos(vi * 2.3)))
# belt: a band round the waist, open at the front, two loose ends hanging
zb = 1.03
hwb, fyb, byb = interp_table(ROBE, zb)
cyb = (fyb + byb) / 2
th_front = r_thetas[front_j]
b_steps = 26
b_thetas = [th_front + 0.30 + (2 * math.pi - 0.60) * k / (b_steps - 1) for k in range(b_steps)]
loops = []
for dz_, off in ((-0.022, 0.016), (0.022, 0.016), (0.022, 0.006), (-0.022, 0.006)):
    row = []
    for th in b_thetas:
        c_, s_ = superellipse(th, 2.3)
        row.append(RB.vert(Vector(((hwb + off) * c_, cyb + (byb - fyb) / 2 * 1.0 * s_ + (off * (1 if s_ > 0 else -1)), zb + dz_ + 0.01 * math.sin(th * 3))), tag="belt"))
    loops.append(row)
for li in range(4):
    l0, l1 = loops[li], loops[(li + 1) % 4]
    for k in range(b_steps - 1):
        ids = [l0[k], l0[k + 1], l1[k + 1], l1[k]]
        fc_ = sum((RB.v[i] for i in ids), Vector()) / 4
        nrm = (RB.v[ids[1]] - RB.v[ids[0]]).cross(RB.v[ids[3]] - RB.v[ids[0]])
        out_ = Vector((fc_.x, fc_.y - cyb, 0))
        want = [out_, Vector((0, 0, 1)), -out_, Vector((0, 0, -1))][li]
        if nrm.dot(want) < 0:
            ids.reverse()
        RB.face(ids, [(k / b_steps, li / 4), ((k + 1) / b_steps, li / 4), ((k + 1) / b_steps, (li + 1) / 4), (k / b_steps, (li + 1) / 4)], "belt", smooth=False)
RB.psize["belt"] = (1.2, 0.1)
# loose belt ends
for sgn, x0, length in ((1, 0.045, 0.40), (-1, -0.060, 0.40)):
    K = 9
    L_, R_ = [], []
    for k in range(K + 1):
        t = k / K
        z = zb - 0.02 - length * t
        x = x0 + sgn * 0.02 * math.sin(t * 4 + sgn) + sgn * 0.02 * t
        y = fyb - 0.014 - 0.006 * math.sin(t * 5)
        w = 0.026 * (1 - 0.15 * t)
        L_.append(RB.vert(Vector((x - w, y, z)), tag="beltend"))
        R_.append(RB.vert(Vector((x + w, y, z)), tag="beltend"))
    for k in range(K):
        ids = [L_[k], R_[k], R_[k + 1], L_[k + 1]]
        nrm = (RB.v[ids[1]] - RB.v[ids[0]]).cross(RB.v[ids[3]] - RB.v[ids[0]])
        if nrm.y > 0:
            ids.reverse()
        RB.face(ids, [(0, k / K), (1, k / K), (1, (k + 1) / K), (0, (k + 1) / K)], "beltend", smooth=False)
RB.psize["beltend"] = (0.06, 0.5)
# drop faces
nf, nu, np_, ns = [], [], [], []
for fi, ids in enumerate(RB.f):
    if fi in DROP:
        continue
    nf.append(ids); nu.append(RB.uv[fi]); np_.append(RB.part[fi]); ns.append(RB.smooth[fi])
RB.f, RB.uv, RB.part, RB.smooth = nf, nu, np_, ns

# ---------------------------------------------------------------------------------------------
# HAIR: balding scalp, a few long greasy strands stuck to the skull
# ---------------------------------------------------------------------------------------------
HB = Builder()
set_builder(HB)
NSTR = 54
for s in range(NSTR):
    fam = rng.random()
    if fam < 0.55:      # sides and back: long, down past the ear
        th0 = math.radians(rng.choice([-1, 1]) * rng.uniform(72, 178))
        z0 = rng.uniform(1.74, 1.87)
        length = rng.uniform(0.15, 0.26)
    elif fam < 0.85:    # a few combed over the crown from the back
        th0 = math.radians(rng.choice([-1, 1]) * rng.uniform(120, 178))
        z0 = rng.uniform(1.86, 1.885)
        length = rng.uniform(0.25, 0.34)
    else:               # thin wisps at the temples
        th0 = math.radians(rng.choice([-1, 1]) * rng.uniform(62, 85))
        z0 = rng.uniform(1.76, 1.82)
        length = rng.uniform(0.10, 0.16)
    K = 10
    lw = rng.uniform(0.007, 0.013)
    drift = rng.uniform(-0.3, 0.3)
    left, right = [], []
    for k in range(K + 1):
        t = k / K
        z = z0 - length * t
        th = th0 + drift * t + 0.07 * math.sin(t * 6 + s)
        w = lw * (1 - 0.75 * t ** 1.6)
        zc = max(z, 1.625)
        a_, cy_, d_ = head_dims(zc)
        dth = w / max(a_, 0.05)
        pl = head_point(th - dth, zc, 0.0055, sculpt=False)
        pr = head_point(th + dth, zc, 0.0055, sculpt=False)
        if z < 1.625:
            sink = 1.0 + 0.5 * (1.625 - z)
            pl = Vector((pl.x * sink, (pl.y - cy_) * sink + cy_, z))
            pr = Vector((pr.x * sink, (pr.y - cy_) * sink + cy_, z))
        left.append(HB.vert(pl, tag="hair"))
        right.append(HB.vert(pr, tag="hair"))
    for k in range(K):
        ids = [left[k], right[k], right[k + 1], left[k + 1]]
        nrm = (HB.v[ids[1]] - HB.v[ids[0]]).cross(HB.v[ids[3]] - HB.v[ids[0]])
        fc_ = sum((HB.v[i] for i in ids), Vector()) / 4
        out = Vector((fc_.x, fc_.y - head_dims(max(fc_.z, 1.625))[1], 0))
        if nrm.dot(out) < 0:
            ids.reverse()
        HB.face(ids, [(0, k / K), (1, k / K), (1, (k + 1) / K), (0, (k + 1) / K)] if ids[0] == left[k] else
                [(1, k / K), (0, k / K), (0, (k + 1) / K), (1, (k + 1) / K)], "hairstrand")
HB.psize["hairstrand"] = (0.02, 0.1)

# ---------------------------------------------------------------------------------------------
# LAMP: strap, crown strap, lamp body (vance_lamp) and glass front (vance_lamp_glass)
# ---------------------------------------------------------------------------------------------
LB = Builder()
set_builder(LB)
band_z0, band_z1 = 1.827, 1.842
NBND = 40
b_thetas = [math.radians(-180 + 360 * j / NBND) for j in range(NBND)]
loops = []
for (z, off) in ((band_z0, 0.0095), (band_z1, 0.0095), (band_z1, 0.0035), (band_z0, 0.0035)):
    loops.append([LB.vert(head_point(th, z, off, sculpt=False), tag="lamp") for th in b_thetas])
for li in range(4):
    l0, l1 = loops[li], loops[(li + 1) % 4]
    for j in range(NBND):
        j2 = (j + 1) % NBND
        ids = [l0[j], l0[j2], l1[j2], l1[j]]
        u0, u1 = j / NBND, (j + 1) / NBND
        v0, v1 = li / 4, (li + 1) / 4
        fc_ = sum((LB.v[i] for i in ids), Vector()) / 4
        nrm = (LB.v[ids[1]] - LB.v[ids[0]]).cross(LB.v[ids[3]] - LB.v[ids[0]])
        ctr = Vector((0, head_dims(fc_.z)[1], 1.835))
        # outward for the outer loop, inward for the inner loop; the top/bottom edges follow the band cross-section
        want_out = Vector((fc_.x, fc_.y - ctr.y, 0))
        sign = 1
        if li == 0:
            sign = 1
        elif li == 1:
            sign = Vector((0, 0, 1)).dot(Vector((0, 0, 1)))
        # simple rule: outer face (li 0) outward, top (li 1) up, inner (li 2) inward, bottom (li 3) down
        want = [want_out, Vector((0, 0, 1)), -want_out, Vector((0, 0, -1))][li]
        if nrm.dot(want) < 0:
            ids.reverse()
        LB.face(ids, [(u0, v0), (u1, v0), (u1, v1), (u0, v1)], "strap", smooth=False)
# crown strap over the top in the median plane
cs_z = [1.835, 1.85, 1.867, 1.88, 1.8885]
prof = []
for z in cs_z:
    a_, cy_, d_ = head_dims(z)
    prof.append(("f", z, cy_ - d_))
for z in reversed(cs_z[:-1]):
    a_, cy_, d_ = head_dims(z)
    prof.append(("b", z, cy_ + d_))
cross = []
for kind, z, y in prof:
    pos = Vector((0, y - 0.009 if kind == "f" else y + 0.009, z + (0.009 if z > 1.86 else 0.0)))
    cross.append(pos)
# ribbon: width 0.018 in x
wid = 0.0045
strip_l = [LB.vert(p + Vector((-wid, 0, 0)), tag="lamp") for p in cross]
strip_r = [LB.vert(p + Vector((wid, 0, 0)), tag="lamp") for p in cross]
for k in range(len(cross) - 1):
    ids = [strip_l[k], strip_r[k], strip_r[k + 1], strip_l[k + 1]]
    mid = (cross[k] + cross[k + 1]) / 2
    nrm = (LB.v[ids[1]] - LB.v[ids[0]]).cross(LB.v[ids[3]] - LB.v[ids[0]])
    out = Vector((0, mid.y - head_dims(mid.z)[1], max(mid.z - 1.84, 0) * 3))
    if nrm.dot(out) < 0:
        ids.reverse()
    LB.face(ids, [(0, k / 8), (1, k / 8), (1, (k + 1) / 8), (0, (k + 1) / 8)], "strap", smooth=False)
# lamp housing along -Y at the forehead centre
lamp_z = 1.836
y_surf = head_surface_y(0.0, lamp_z) - 0.0105
ys_ = [y_surf + 0.002, y_surf - 0.004, y_surf - 0.016, y_surf - 0.021]
rs_ = [0.011, 0.0145, 0.0165, 0.0165]
lc = [Vector((0, y, lamp_z)) for y in ys_]
lgrid = tube(LB, "lamphousing", lc, rs_, rs_, Z, thetas=[2 * math.pi * j / 20 for j in range(20)], cap0="flat", cap1=None,
             tag="lamp", n_exp=2.0)
# front lip and recessed glass
y_front = ys_[-1]
inner = [LB.vert(Vector((0.0135 * math.cos(2 * math.pi * j / 20), y_front + 0.0035, lamp_z + 0.0135 * math.sin(2 * math.pi * j / 20))), tag="lamp") for j in range(20)]
for j in range(20):
    j2 = (j + 1) % 20
    ids = [lgrid[-1][j], lgrid[-1][j2], inner[j2], inner[j]]
    nrm = (LB.v[ids[1]] - LB.v[ids[0]]).cross(LB.v[ids[3]] - LB.v[ids[0]])
    if nrm.dot(Vector((0, -1, 0))) < 0:
        ids.reverse()
    LB.face(ids, [(j / 20, 0.9), ((j + 1) / 20, 0.9), ((j + 1) / 20, 1.0), (j / 20, 1.0)], "lamphousing", smooth=False)
gl_ring = [LB.vert(LB.v[i].copy(), tag="lamp") for i in inner]
gl_c = LB.vert(Vector((0, y_front + 0.0035 - 0.003, lamp_z)), tag="lamp")
for j in range(20):
    j2 = (j + 1) % 20
    ids = [gl_ring[j], gl_ring[j2], gl_c]
    nrm = (LB.v[ids[1]] - LB.v[ids[0]]).cross(LB.v[ids[2]] - LB.v[ids[0]])
    if nrm.dot(Vector((0, -1, 0))) < 0:
        ids.reverse()
    LB.face(ids, [(0.5 + 0.5 * math.cos(2 * math.pi * jj / 20) * 0.9, 0.5 + 0.5 * math.sin(2 * math.pi * jj / 20) * 0.9)
                  for jj in [j, j2]] + [(0.5, 0.5)] if False else [(0.5, 0.5)] * 3, "glass")
for p_, sz_ in (("strap", (0.7, 0.1)), ("lamphousing", (0.25, 0.1)), ("glass", (0.05, 0.05))):
    LB.psize[p_] = sz_

# ---------------------------------------------------------------------------------------------
# materials, objects, weights
# ---------------------------------------------------------------------------------------------
MATS = ["vance_skin", "vance_robe", "vance_shirt", "vance_hair", "vance_lamp", "vance_lamp_glass"]
mats = {}
for m in MATS:
    mt = bpy.data.materials.new(m)
    mt.use_nodes = True
    mats[m] = mt

OBJ_DEF = {
    "vance_body": (BB, {"*": "vance_skin"}),
    "vance_shirt": (SB, {"*": "vance_shirt"}),
    "vance_robe": (RB, {"*": "vance_robe"}),
    "vance_hair": (HB, {"*": "vance_hair"}),
    "vance_lamp": (LB, {"*": "vance_lamp", "glass": "vance_lamp_glass"}),
}
body_collection = bpy.data.collections.new("vance")
bpy.context.scene.collection.children.link(body_collection)

# ---- lift head, ears, eyes, teeth, hair and lamp by HEAD_DZ (the neck is longer in the mesh) ----
for i, t in enumerate(BB.tag):
    if t in ("head", "teeth") or (isinstance(t, str) and t.startswith("eye")):
        BB.v[i] = BB.v[i] + Vector((0, 0, HEAD_DZ))
for Bd_ in (HB, LB):
    for i in range(len(Bd_.v)):
        Bd_.v[i] = Bd_.v[i] + Vector((0, 0, HEAD_DZ))
for k_, v_ in list(EYE_PART.items()):
    EYE_PART[k_] = (v_[0], v_[1], v_[2] + HEAD_DZ, v_[3])

# ---- UV atlas packing --------------------------------------------------------------------
TEX = {"vance_body": 2048, "vance_shirt": 1024, "vance_robe": 1024, "vance_hair": 1024, "vance_lamp": 512}


def shelf_pack(items, W, H, pad):
    """items: {name: (w_px, h_px)} -> {name: (x, y)} or None if it does not fit. Largest height first."""
    order = sorted(items, key=lambda k: -items[k][1])
    x = y = rowh = 0
    pos = {}
    for k in order:
        w, h = items[k]
        if x + w + pad > W:
            x = 0
            y += rowh + pad
            rowh = 0
        if y + h + pad > H:
            return None
        pos[k] = (x, y)
        x += w + pad
        rowh = max(rowh, h)
    return pos


def layout_parts(Bd, region, texsize, fixed=None):
    """Return {part: [u0, v0, u1, v1]} in 0..1 texture space. region = (x0, y0, x1, y1) in 0..1."""
    parts = sorted(set(Bd.part))
    rx0, ry0, rx1, ry1 = region
    W = (rx1 - rx0) * texsize
    H = (ry1 - ry0) * texsize
    pad = 10
    lo, hi = 1.0, 20000.0
    best = None
    for _ in range(30):
        mid = (lo + hi) / 2
        items = {p: (max(8, Bd.psize[p][0] * mid), max(8, Bd.psize[p][1] * mid)) for p in parts}
        pos = shelf_pack(items, W, H, pad)
        if pos is not None:
            best = (mid, items, pos)
            lo = mid
        else:
            hi = mid
    mid, items, pos = best
    out = {}
    for p in parts:
        w, h = items[p]
        x, y = pos[p]
        out[p] = [(rx0 * texsize + x + 3) / texsize, (ry0 * texsize + y + 3) / texsize,
                  (rx0 * texsize + x + w - 3) / texsize, (ry0 * texsize + y + h - 3) / texsize]
    return out, mid


LAYOUT = {}
for oname, (Bd, mm) in OBJ_DEF.items():
    ts = TEX[oname]
    if oname == "vance_body":
        parts_other = Bd
        # head island: the whole upper half; everything else packs into the lower half
        tmp = Builder()
        tmp.part = [p for p in Bd.part if p != "head"]
        tmp.psize = {k: v for k, v in Bd.psize.items() if k != "head"}
        lay, dens = layout_parts(tmp, (0.0, 0.0, 1.0, 0.5), ts)
        lay["head"] = [0.002, 0.5, 0.998, 0.998]
        LAYOUT[oname] = {"size": ts, "rects": lay, "density_px_per_m": dens}
    else:
        lay, dens = layout_parts(Bd, (0.0, 0.0, 1.0, 1.0), ts)
        LAYOUT[oname] = {"size": ts, "rects": lay, "density_px_per_m": dens}
    log(oname, "atlas density px/m (non-head):", round(dens, 1))

# ---- create mesh objects ------------------------------------------------------------------
OBJS = {}
WEIGHTS = {}
for oname, (Bd, mm) in OBJ_DEF.items():
    rects = LAYOUT[oname]["rects"]
    # remap UVs into the atlas
    for fi in range(len(Bd.f)):
        r = rects[Bd.part[fi]]
        Bd.uv[fi] = [(r[0] + u * (r[2] - r[0]), r[1] + v * (r[3] - r[1])) for (u, v) in Bd.uv[fi]]
    # strip unused vertices
    used = sorted({i for f in Bd.f for i in f})
    remap = {o: n for n, o in enumerate(used)}
    Bd.v = [Bd.v[i] for i in used]
    Bd.tag = [Bd.tag[i] for i in used]
    Bd.f = [tuple(remap[i] for i in f) for f in Bd.f]
    me = Bd.to_mesh(oname + "_mesh")
    # materials per face
    slot_names = []
    for k in mm.values():
        if k not in slot_names:
            slot_names.append(k)
    for sn in slot_names:
        me.materials.append(mats[sn])
    for fi, p in enumerate(Bd.part):
        mname = mm.get(p, mm["*"])
        me.polygons[fi].material_index = slot_names.index(mname)
    ob = bpy.data.objects.new(oname, me)
    body_collection.objects.link(ob)
    OBJS[oname] = ob

# ---- weights ------------------------------------------------------------------------------
def head_bone_vec():
    w = np.zeros(NB)
    w[BI["mixamorig:Head"]] = 1.0
    return w


def finger_weights(side, s, kind):
    """Analytic weights for a finger (chain Index1..4, s = |x|) or thumb (chain Thumb1..4, s = arc length)."""
    pre = "mixamorig:" + ("Left" if side == "L" else "Right")
    w = np.zeros(NB)
    if kind == "finger":
        joints = [0.7151, 0.7463, 0.7699, 0.785]
        names = [pre + "HandIndex%d" % k for k in (1, 2, 3, 4)]
        hand = pre + "Hand"
        # ramps of +-0.005 around each joint
        edges = [0.700] + joints          # hand -> index1 at the first joint
        bones = [hand] + names
        for k, bn in enumerate(bones):
            lo = edges[k] if k > 0 else -1
            hi = edges[k + 1] if k + 1 < len(edges) else 9
            val = 1.0
            if k > 0:
                val *= smoothstep(lo - 0.006, lo + 0.006, s)
            if k + 1 < len(edges):
                val *= 1 - smoothstep(hi - 0.006, hi + 0.006, s)
            w[BI[bn]] = val
    else:
        names = [pre + "HandThumb%d" % k for k in (1, 2, 3, 4)]
        hand = pre + "Hand"
        edges = [thumb_arcs[0] + 0.004, thumb_arcs[1], thumb_arcs[2], thumb_arcs[3]]
        edges = [thumb_arcs[1] - 0.004, thumb_arcs[2], thumb_arcs[3], thumb_arcs[4]]
        bones = [hand] + names
        edges = [thumb_arcs[1]] + [thumb_arcs[2], thumb_arcs[3], thumb_arcs[4]]
        edges = [thumb_arcs[1] - 0.002] + edges[0:0] + [thumb_arcs[1], thumb_arcs[2], thumb_arcs[3], thumb_arcs[4]][0:0]
        # joints at: Thumb1 head = arc[1], Thumb2 = arc[2], Thumb3 = arc[3], Thumb4 = arc[4]
        j = [thumb_arcs[1], thumb_arcs[2], thumb_arcs[3], thumb_arcs[4]]
        for k, bn in enumerate(bones):
            val = 1.0
            if k > 0:
                val *= smoothstep(j[k - 1] - 0.005, j[k - 1] + 0.005, s)
            if k + 1 < len(bones):
                val *= 1 - smoothstep(j[k] - 0.005, j[k] + 0.005, s)
            w[BI[bn]] = val
    sm = w.sum()
    return w / sm if sm > 0 else w


for oname, ob in OBJS.items():
    Bd = OBJ_DEF[oname][0]
    me = ob.data
    pts = [v.co.copy() for v in me.vertices]
    if oname in ("vance_hair", "vance_lamp"):
        W = np.zeros((len(pts), NB))
        W[:, BI["mixamorig:Head"]] = 1.0
    else:
        W = transfer(pts)
        iters = 3 if oname == "vance_body" else 6
        if oname == "vance_robe":
            iters = 10
        W = smooth_weights(W, Bd.f, iters, 0.5)
        if oname == "vance_robe":
            # the skirt follows the leg on its own side (centre blends), not the crotch of the reference body
            for vi, p in enumerate(pts):
                if p.z < 1.0:
                    s = smoothstep(-0.04, 0.04, p.x)
                    zq = max(p.z, 0.08)
                    cyq = interp_table(LEG_REF, zq)[2]
                    WL = transfer([Vector((leg_cx(zq), cyq, zq))])[0]
                    WR = transfer([Vector((-leg_cx(zq), cyq, zq))])[0]
                    k = smoothstep(1.0, 0.85, p.z)
                    W[vi] = (1 - k) * W[vi] + k * (WL * s + WR * (1 - s))
        for vi, t in enumerate(Bd.tag):
            if t in ("head", "teeth") or (isinstance(t, str) and t.startswith("eye")):
                W[vi] = head_bone_vec()
            elif isinstance(t, tuple):
                W[vi] = finger_weights(t[1], t[2], t[0])
        W = limit4(W)
    WEIGHTS[oname] = W
    # write vertex groups
    for bn in bone_names:
        ob.vertex_groups.new(name=bn)
    for vi in range(len(pts)):
        for bi in np.nonzero(W[vi])[0]:
            ob.vertex_groups[int(bi)].add([vi], float(W[vi][bi]), "REPLACE")
    ob.parent = arm
    md = ob.modifiers.new("Armature", "ARMATURE")
    md.object = arm
    ob.matrix_parent_inverse = Matrix.Identity(4)

# solidify the robe (thickness, so the inside of the open flaps renders from the front)
rob = OBJS["vance_robe"]
sd = rob.modifiers.new("Solidify", "SOLIDIFY")
sd.thickness = 0.007
sd.offset = 0.0
bpy.context.view_layer.objects.active = rob
for o in bpy.context.view_layer.objects:
    o.select_set(False)
rob.select_set(True)
# the armature modifier must come after solidify on the stack for correct weights: solidify keeps vertex groups
bpy.ops.object.modifier_move_to_index(modifier="Solidify", index=0)
bpy.ops.object.modifier_apply(modifier="Solidify")

# ---- remove the game's body, face and the importer's bone shape sphere ---------------------
for nm in ("Body_LOD0", "Face", "Icosphere"):
    o = bpy.data.objects.get(nm)
    if o:
        bpy.data.objects.remove(o, do_unlink=True)

# ---- save eye / layout info for the texture stage -------------------------------------------
LAYOUT["_eyes"] = {k: list(v) for k, v in EYE_PART.items()}
LAYOUT["_mouth"] = {"z": mouth_z}
json.dump(LAYOUT, open(LAYOUT_JSON, "w"), indent=1)

# ---- report --------------------------------------------------------------------------------
tot = 0
for oname, ob in OBJS.items():
    me = ob.data
    tris = sum(len(p.vertices) - 2 for p in me.polygons)
    tot += tris
    mx = max(len([g for g in v.groups if g.weight > 1e-6]) for v in me.vertices)
    log("OBJECT", oname, "verts", len(me.vertices), "polys", len(me.polygons), "tris", tris, "max influences", mx)
log("TOTAL tris", tot)
bpy.ops.wm.save_as_mainfile(filepath=BLEND)
log("saved", BLEND)
