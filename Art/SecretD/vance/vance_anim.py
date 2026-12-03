"""Stage 3: the two actions on the game's armature (rotations on bones, location only on mixamorig:Hips).

Run: blender.exe -b vance.blend --python vance_anim.py   (saves vance.blend)

The pose is solved in armature space (pure maths, bone rest matrices untouched), then written as local
rotation_quaternion values. Arms are two-bone IK to the wall / hang targets, solved per frame and baked to
rotations. Hips Z is solved so the lowest body vertex touches the floor (Z = 0, the feet's height at rest).
"""
import sys, os, math
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy
import numpy as np
from mathutils import Vector, Matrix, Quaternion
from vance_common import *

arm = bpy.data.objects["Armature"]
if arm.animation_data:
    arm.animation_data.action = None
for _a in list(bpy.data.actions):
    bpy.data.actions.remove(_a)
bones = arm.data.bones
rest = {b.name: b.matrix_local.copy() for b in bones}
parent = {b.name: (b.parent.name if b.parent else None) for b in bones}
order = []
seen = set()
def _visit(n):
    if n in seen:
        return
    if parent[n]:
        _visit(parent[n])
    seen.add(n)
    order.append(n)
for b in bones:
    _visit(b.name)

PRE = "mixamorig:"
body_obj = bpy.data.objects["vance_body"]
FPS = 30
Y_WALL = -0.555          # wall plane: 0.45 m in front of his chest surface (chest front at y = -0.105)


def Rx(d): return Matrix.Rotation(math.radians(d), 3, "X")
def Ry(d): return Matrix.Rotation(math.radians(d), 3, "Y")
def Rz(d): return Matrix.Rotation(math.radians(d), 3, "Z")


def aim(d, n):
    """Rotation whose Y axis is d and whose Z axis is as close to n as possible."""
    Yv = Vector(d).normalized()
    nn = Vector(n)
    Xv = Yv.cross(nn)
    if Xv.length < 1e-6:
        Xv = Yv.cross(Vector((0, 0, 1)))
    Xv.normalize()
    Zv = Xv.cross(Yv)
    m = Matrix(((Xv.x, Yv.x, Zv.x), (Xv.y, Yv.y, Zv.y), (Xv.z, Yv.z, Zv.z)))
    return m


def rest3(name):
    return rest[name].to_3x3()


def solve(spec, hips_off):
    """Return {bone: (quaternion, location)}, and armature-space pose matrices M."""
    M = {}
    out = {}
    for name in order:
        ri = rest[name]
        p = parent[name]
        if p is None:
            T = ri.copy()
            T.translation = ri.translation + hips_off
        else:
            T = M[p] @ (rest[p].inverted() @ ri)
        s = spec.get(name)
        if s is None:
            Mi = T.copy()
        elif s[0] == "abs":
            Mi = Matrix.Translation(T.translation) @ (s[1] @ rest3(name)).to_4x4() if s[2] else Matrix.Translation(T.translation) @ s[1].to_4x4()
        elif s[0] == "local":
            Mi = T @ s[1].to_matrix().to_4x4()
        elif s[0] == "func":
            R3 = s[1](T.translation)
            Mi = Matrix.Translation(T.translation) @ R3.to_4x4()
        M[name] = Mi
        B = (ri.inverted() @ Mi) if p is None else (T.inverted() @ Mi)
        out[name] = (B.to_quaternion().normalized(), B.to_translation())
    return out, M


def apply(out):
    for name, (q, loc) in out.items():
        pb = arm.pose.bones[name]
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = q
        pb.location = loc if parent[name] is None else Vector((0, 0, 0))
    bpy.context.view_layer.update()


def body_minz():
    dg = bpy.context.evaluated_depsgraph_get()
    ev = body_obj.evaluated_get(dg)
    me = ev.to_mesh()
    mz = min(v.co.z for v in me.vertices)
    ev.to_mesh_clear()
    return mz


def curl_sign(name):
    """+1/-1 so that a positive local-X rotation curls the bone toward the palm side (-Z in the T-pose)."""
    r = rest3(name)
    axis = r.col[0]
    d = r.col[1]
    return 1.0 if axis.cross(d).dot(Vector((0, 0, -1))) > 0 else -1.0


def curl(name, deg):
    return ("local", Quaternion((1, 0, 0), math.radians(deg * curl_sign(name))))


# ---------------------------------------------------------------------------------------------
# pose specs
# ---------------------------------------------------------------------------------------------
PH = {  # fixed random phases so the loop is reproducible
    "L": [0.7, 2.1, 4.0, 5.3, 1.1, 3.3, 5.9, 0.2, 2.8], "R": [3.9, 0.4, 2.6, 1.7, 4.8, 0.9, 3.1, 5.6, 2.2],
}


def wall_target(side, t, S):
    ph = PH[side]
    sx = 1 if side == "L" else -1
    tt = 2 * math.pi * t
    dz = 0.050 * math.sin(3 * tt + ph[0]) + 0.032 * math.sin(5 * tt + ph[1]) + 0.020 * math.sin(8 * tt + ph[2]) + 0.010 * math.sin(13 * tt + ph[3])
    dx = 0.030 * math.sin(2 * tt + ph[4]) + 0.022 * math.sin(4 * tt + ph[5]) + 0.012 * math.sin(7 * tt + ph[6]) + 0.006 * math.sin(11 * tt + ph[7])
    gap = 0.155 + 0.008 * math.sin(9 * tt + ph[8])
    zrel = 0.0 if side == "L" else 0.08
    return Vector((sx * 0.115 + dx, Y_WALL + gap, S.z + zrel + dz))


def hang_target(side, S):
    sx = 1 if side == "L" else -1
    return S + Vector((sx * 0.040, 0.025, -0.490))


def arm_specs(side, t, mix, spec):
    sx = 1 if side == "L" else -1
    sd = "Left" if side == "L" else "Right"
    nA, nF, nH = PRE + sd + "Arm", PRE + sd + "ForeArm", PRE + sd + "Hand"
    L1 = (rest[nF].translation - rest[nA].translation).length
    L2 = (rest[nH].translation - rest[nF].translation).length
    st = {}
    pole = Vector((sx * 0.35, 0.30, -1.0))
    tt = 2 * math.pi * t
    ph = PH[side]

    def fA(S):
        W = wall_target(side, t, S).lerp(hang_target(side, S), mix)
        v = W - S
        d = min(v.length, (L1 + L2) * 0.995)
        u = v.normalized()
        a = (L1 * L1 - L2 * L2 + d * d) / (2 * d)
        h = math.sqrt(max(L1 * L1 - a * a, 0))
        pp = pole - u * pole.dot(u)
        pp.normalize()
        E = S + u * a + pp * h
        st["W"] = W
        n1 = Vector((0, 0, -1)).lerp(Vector((-sx * 0.8, 0, -0.35)), mix)
        return aim(E - S, n1)

    def fF(E):
        d = st["W"] - E
        n2 = Vector((0, -0.6, -0.8)).lerp(Vector((-sx * 0.8, 0.2, -0.1)), mix)
        st["d2"] = d.normalized()
        return aim(d, n2)

    def fH(Wp):
        d3w = Vector((0.12 * sx + 0.12 * math.sin(6 * tt + ph[1]), -0.60, 0.79)).normalized()
        d3 = d3w.lerp(st["d2"], mix).normalized()
        n3 = Vector((0, -1, 0)).lerp(Vector((-sx, 0, 0)), mix)
        return aim(d3, n3)

    spec[nA] = ("func", fA)
    spec[nF] = ("func", fF)
    spec[nH] = ("func", fH)
    # fingers curl toward the palm: claws at the wall, relaxed when hanging
    c = (1 - mix) * 1.0 + mix * 0.30
    tw = lambda k, a, b: a * math.sin(k * tt + b)
    for i, base in ((1, 26), (2, 34), (3, 24), (4, 8)):
        n = PRE + sd + "HandIndex%d" % i
        spec[n] = curl(n, c * base + (1 - mix) * tw(7 + i, 8, ph[i % 9]) + 6 * mix)
    for i, base in ((1, 10), (2, 20), (3, 18), (4, 8)):
        n = PRE + sd + "HandThumb%d" % i
        spec[n] = curl(n, c * base + (1 - mix) * tw(5 + i, 6, ph[(i + 3) % 9]) + 4 * mix)


def leg_specs(side, f, k, foot, spec):
    sd = "Left" if side == "L" else "Right"
    spec[PRE + sd + "UpLeg"] = ("abs", Rx(-f), True)
    spec[PRE + sd + "Leg"] = ("abs", Rx(-f + k), True)
    spec[PRE + sd + "Foot"] = ("abs", Rx(foot), True)
    spec[PRE + sd + "ToeBase"] = ("abs", Rx(foot), True)


def make_spec(P, t):
    spec = {}
    lean = P["lean"]       # cumulative forward lean at Spine, Spine1, Spine2
    spec[PRE + "Hips"] = ("abs", Rx(P.get("hips_pitch", 0.0)), True)
    spec[PRE + "Spine"] = ("abs", Rx(lean[0] + P.get("rock", 0) * 0.4), True)
    spec[PRE + "Spine1"] = ("abs", Rx(lean[1] + P.get("rock", 0) * 0.8) @ Rz(P.get("twist", 0) * 0.5), True)
    spec[PRE + "Spine2"] = ("abs", Rx(lean[2] + P.get("rock", 0)) @ Rz(P.get("twist", 0)), True)
    hp, hr, hy = P["head"]
    spec[PRE + "Neck"] = ("abs", Rx(lean[2] + P.get("neck_pitch", 0)) @ Rz(P.get("twist", 0) + hy * 0.3) @ Ry(hr * 0.3), True)
    spec[PRE + "Head"] = ("abs", Rz(P.get("twist", 0) + hy) @ Ry(hr) @ Rx(hp), True)
    arm_specs("L", t, P["mix"], spec)
    arm_specs("R", t, P["mix"], spec)
    leg_specs("L", *P["legL"], spec)
    leg_specs("R", *P["legR"], spec)
    for sh, sx in (("Left", 1), ("Right", -1)):
        spec[PRE + sh + "Shoulder"] = ("abs", Rx(lean[2]) @ Rz(sx * P.get("shrug", 0)) @ Ry(-sx * P.get("shrug", 0) * 1.5), True)
    return spec


def pulse(t, t0, w):
    d = min(abs(t - t0), 1 - abs(t - t0))
    return math.exp(-(d / w) ** 2)


def kneel_params(t):
    tt = 2 * math.pi * t
    # sharp twitches: three pulses around the loop plus a continuous creep
    tw = pulse(t, 0.14, 0.012) - 0.8 * pulse(t, 0.47, 0.010) + 0.9 * pulse(t, 0.81, 0.012)
    return {
        "lean": (3.0, 6.0, 8.0), "rock": 1.8 * math.sin(4 * tt + 0.5) + 0.8 * math.sin(9 * tt),
        "twist": 2.5 * math.sin(2 * tt + 1.0) + 1.2 * math.sin(7 * tt),
        "head": (2.0 + 2.5 * math.sin(3 * tt + 0.3) + 7 * tw, 15.0 + 3 * math.sin(5 * tt) + 6 * pulse(t, 0.47, 0.012), 4 * math.sin(2 * tt + 2.0) + 12 * pulse(t, 0.14, 0.010) - 10 * pulse(t, 0.81, 0.012)),
        "mix": 0.0, "shrug": 3 + 2.5 * math.sin(3 * tt + 1.0),
        "legL": (0.0, 86.0, 152.0), "legR": (0.0, 86.0, 152.0),
    }


def solve_pose(P, t, label=""):
    """Solve a pose, then lower the hips so the lowest body vertex is at Z = 0."""
    hy = P.get("hips_y", 0.0)
    spec = make_spec(P, t)
    out, M = solve(spec, Vector((0, hy, 0)))
    apply(out)
    mz = body_minz()
    out, M = solve(spec, Vector((0, hy, -mz)))
    apply(out)
    return out, M, -mz


def key_all(out, frame, hips_only_loc=True):
    for name, (q, loc) in out.items():
        pb = arm.pose.bones[name]
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = q
        pb.keyframe_insert("rotation_quaternion", frame=frame, group=name)
        if parent[name] is None:
            pb.location = loc
            pb.keyframe_insert("location", frame=frame, group=name)


def fcurves_of(action):
    if hasattr(action, "fcurves"):
        try:
            return list(action.fcurves)
        except Exception:
            pass
    res = []
    for layer in action.layers:
        for strip in layer.strips:
            for cb in strip.channelbags:
                res.extend(cb.fcurves)
    return res


def fix_quat_continuity(action):
    fcs = fcurves_of(action)
    groups = {}
    for fc in fcs:
        if fc.data_path.endswith("rotation_quaternion"):
            groups.setdefault(fc.data_path, {})[fc.array_index] = fc
    for dp, d in groups.items():
        if len(d) < 4:
            continue
        n = len(d[0].keyframe_points)
        prev = None
        for i in range(n):
            q = Quaternion([d[k].keyframe_points[i].co[1] for k in range(4)])
            if prev is not None and q.dot(prev) < 0:
                q = Quaternion([-c for c in q])
                for k in range(4):
                    d[k].keyframe_points[i].co[1] = q[k]
                    d[k].keyframe_points[i].handle_left[1] = q[k]
                    d[k].keyframe_points[i].handle_right[1] = q[k]
            prev = q


def new_action(name):
    act = bpy.data.actions.new(name)
    act.use_fake_user = True
    if arm.animation_data is None:
        arm.animation_data_create()
    arm.animation_data.action = act
    return act


# ---------------------------------------------------------------------------------------------
# verify the solver against Blender's own evaluation, once
# ---------------------------------------------------------------------------------------------
for pb in arm.pose.bones:
    pb.rotation_mode = "QUATERNION"
    pb.rotation_quaternion = Quaternion((1, 0, 0, 0))
    pb.location = Vector((0, 0, 0))
P0 = kneel_params(0.0)
spec0 = make_spec(P0, 0.0)
out0, M0 = solve(spec0, Vector((0, 0, -0.3)))
apply(out0)
worst = 0.0
for name in order:
    got = arm.pose.bones[name].matrix
    worst = max(worst, max(abs(got[i][j] - M0[name][i][j]) for i in range(4) for j in range(4)))
log("solver vs blender pose matrices, max abs diff:", worst)
assert worst < 2e-4, "solver mismatch"
for sd in ("Left", "Right"):
    z = rest3(PRE + sd + "Arm").col[2]
    log(sd, "arm rest Z axis", tuple(round(c, 2) for c in z))

# ---------------------------------------------------------------------------------------------
# kneel_scratch: 3.0 s at 30 fps = frames 0..90, frame 90 equals frame 0
# ---------------------------------------------------------------------------------------------
act1 = new_action("kneel_scratch")
KN = 90
drop_ref = None
for f in range(KN + 1):
    t = (f % KN) / KN
    P = kneel_params(t)
    spec = make_spec(P, t)
    if drop_ref is None:
        out, M, drop_ref = solve_pose(P, t)
        log("kneel hips drop (m):", round(drop_ref, 4))
    else:
        out, M = solve(spec, Vector((0, 0, drop_ref)))
        apply(out)
    key_all(out, f)
for fc in fcurves_of(act1):
    for kp in fc.keyframe_points:
        kp.interpolation = "LINEAR"
fix_quat_continuity(act1)
act1.use_frame_range = True
act1.frame_start, act1.frame_end = 0, KN
if hasattr(act1, "use_cyclic"):
    act1.use_cyclic = True

# ---------------------------------------------------------------------------------------------
# stand_up: 1.2 s = frames 0..36, constant interpolation (jerky), starts at kneel frame 0
# ---------------------------------------------------------------------------------------------
act2 = new_action("stand_up")
for pb in arm.pose.bones:
    pb.rotation_quaternion = Quaternion((1, 0, 0, 0))
    pb.location = Vector((0, 0, 0))
STAND = [
    # frame, params
    (0, None),
    (5, {"lean": (1.0, 2.0, 3.0), "head": (-14.0, 24.0, 8.0), "mix": 0.35, "shrug": 7, "legL": (0, 86, 152), "legR": (0, 86, 152)}),
    (8, {"lean": (0.0, 1.0, 2.0), "head": (-4.0, -12.0, 26.0), "mix": 0.75, "shrug": 4, "legL": (0, 86, 152), "legR": (0, 86, 152)}),
    (12, {"lean": (4.0, 8.0, 13.0), "head": (6.0, 6.0, -10.0), "mix": 1.0, "shrug": 0, "hips_y": -0.03, "legL": (0, 86, 152), "legR": (52, 68, 8)}),
    (17, {"lean": (8.0, 15.0, 22.0), "head": (-6.0, 0.0, 6.0), "mix": 1.0, "shrug": 0, "hips_y": -0.06, "legL": (4, 90, 146), "legR": (60, 75, 4)}),
    (22, {"lean": (8.0, 15.0, 22.0), "head": (-12.0, 8.0, -8.0), "mix": 1.0, "shrug": 2, "hips_y": -0.10, "legL": (42, 56, 16), "legR": (44, 52, 4)}),
    (27, {"lean": (6.0, 10.0, 14.0), "head": (-4.0, 4.0, 0.0), "mix": 1.0, "shrug": 0, "hips_y": -0.07, "legL": (26, 30, 4), "legR": (28, 32, 4)}),
    (31, {"lean": (2.0, 3.0, 5.0), "head": (0.0, 2.0, 3.0), "mix": 1.0, "shrug": 0, "hips_y": -0.02, "legL": (8, 12, 4), "legR": (8, 12, 4)}),
    (36, {"lean": (0.0, 0.0, 0.0), "head": (0.0, 0.0, 0.0), "mix": 1.0, "shrug": 0, "hips_y": 0.0, "legL": (0, 0, 0), "legR": (0, 0, 0)}),
]
stand_info = []
for f, P in STAND:
    if P is None:
        P = kneel_params(0.0)
        t = 0.0
        out, M = solve(make_spec(P, t), Vector((0, 0, drop_ref)))
        apply(out)
        mz = drop_ref
    else:
        t = 0.0
        if f == 36:
            out, M = solve(make_spec(P, t), Vector((0, 0, 0)))
            apply(out)
            mz = 0.0
        else:
            out, M, mz = solve_pose(P, t)
    key_all(out, f)
    stand_info.append((f, round(mz, 3)))
for fc in fcurves_of(act2):
    for kp in fc.keyframe_points:
        kp.interpolation = "CONSTANT"
fix_quat_continuity(act2)
act2.use_frame_range = True
act2.frame_start, act2.frame_end = 0, 36
log("stand_up hips z per key:", stand_info)

# leave the armature in rest pose with kneel_scratch assigned
arm.animation_data.action = act1
for pb in arm.pose.bones:
    pb.rotation_quaternion = Quaternion((1, 0, 0, 0))
    pb.location = Vector((0, 0, 0))
bpy.context.scene.render.fps = FPS
bpy.context.scene.frame_start = 0
bpy.context.scene.frame_end = KN
bpy.ops.wm.save_as_mainfile(filepath=BLEND)
log("actions:", [(a.name, tuple(a.frame_range)) for a in bpy.data.actions])
