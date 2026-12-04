"""Fresh-import check of corner.fbx: names, triangles, size, origin, materials, UV range and facing of the sheets.
Run: blender --background --factory-startup --python-exit-code 1 --python verify_fbx.py"""
import sys
import os
import json
import traceback
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import bpy
from mathutils import Vector
import corner_lib as L

EXPECT = ["mattress", "bucket_open", "bucket_sludge", "bucket_lid", "shelf", "jar", "jar_lid", "jar_label", "tooth_molar",
          "tooth_incisor", "rat_skeleton", "polaroid", "polaroid_photo", "crt_tv", "crt_screen", "spoon", "spoon_bent",
          "foil", "fly"]
BUDGET = {"mattress": 3000, "bucket_open": 800, "bucket_sludge": 800, "bucket_lid": 800, "shelf": 1500, "jar": 300,
          "jar_lid": 100, "jar_label": 50, "tooth_molar": 150, "tooth_incisor": 150, "rat_skeleton": 4000,
          "crt_tv": 2500, "spoon": 300, "spoon_bent": 300, "foil": 600, "fly": 60}
fails = 0
try:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=f"{L.UNITY}/corner.fbx", axis_forward="-Z", axis_up="Y")
    obs = {o.name.split(".")[0]: o for o in bpy.data.objects if o.type == "MESH"}
    for n in EXPECT:
        if n not in obs:
            print(f"FAIL missing object {n}")
            fails += 1
            continue
        o = obs[n]
        me = o.data
        tris = sum(len(p.vertices) - 2 for p in me.polygons)
        pts = [o.matrix_world @ v.co for v in me.vertices]
        lo = Vector((min(p[i] for p in pts) for i in range(3)))
        hi = Vector((max(p[i] for p in pts) for i in range(3)))
        size = [round(hi[i] - lo[i], 4) for i in range(3)]
        ok = tris <= BUDGET.get(n, 10 ** 9)
        fails += 0 if ok else 1
        print(f"{'PASS' if ok else 'FAIL'} {n:15s} tris={tris:5d} (max {BUDGET.get(n, '-')}) size={size} "
              f"origin={[round(c, 4) for c in o.matrix_world.translation]} mats={[m.name for m in me.materials]}")
    # world-space checks after import (the importer keeps a rotation on the object)
    def wn(o, p):
        return (o.matrix_world.to_3x3() @ p.normal).normalized()

    def wc(o, v):
        return o.matrix_world @ v
    shobj = obs["shelf"]
    sh = shobj.data
    tops = {}
    for p in sh.polygons:
        if wn(shobj, p).z > 0.99 and p.area > 0.004:
            tops.setdefault(round(wc(shobj, p.center).z, 3), []).append(p)
    for z, ps in sorted(tops.items()):
        pts_ = [wc(shobj, sh.vertices[i].co) for p in ps for i in p.vertices]
        print(f"shelf top z={z} x=[{min(q.x for q in pts_):.3f},{max(q.x for q in pts_):.3f}] y=[{min(q.y for q in pts_):.3f},{max(q.y for q in pts_):.3f}]")
    # side posts plumb, inner clear width covers the jars (x -0.6 .. +0.6 plus 3.7 cm radius and jitter) with margin
    post_v = [wc(shobj, v.co) for v in sh.vertices]
    for sgn, label in ((-1, "left"), (1, "right")):
        pv = [q for q in post_v if sgn * q.x > 0.655 and 0.02 < q.z < 1.40]
        inner = min(sgn * q.x for q in pv)
        lo_ = [sgn * q.x for q in pv if q.z < 0.3]
        hi_ = [sgn * q.x for q in pv if q.z > 1.1]
        drift = abs(min(hi_) - min(lo_))
        ok = inner >= 0.655 and drift <= 0.002
        fails += 0 if ok else 1
        print(f"{'PASS' if ok else 'FAIL'} shelf {label} post inner face |x| >= 0.655 and plumb: inner {inner:.4f}, bottom-to-top drift {drift:.4f} m")
    # both side boards: same profile (thickness, depth, height, sawn top), mirrored
    prof = {}
    for sgn in (-1, 1):
        pv = [q for q in post_v if sgn * q.x > 0.655 and -0.125 < q.y < 0.14]
        xs_ = [sgn * q.x for q in pv]
        top = sorted(round(q.z, 3) for q in pv if q.z > 1.40)
        prof[sgn] = (max(xs_) - min(xs_), max(q.y for q in pv) - min(q.y for q in pv), max(q.z for q in pv), top)
    same = all(abs(prof[-1][k] - prof[1][k]) <= 0.0015 for k in range(3)) and len(prof[-1][3]) == len(prof[1][3]) \
        and max(abs(a - b) for a, b in zip(prof[-1][3], prof[1][3])) <= 0.0015
    fails += 0 if same else 1
    print(f"{'PASS' if same else 'FAIL'} shelf has a side board on both sides with one profile: left (thick {prof[-1][0]:.4f}, deep {prof[-1][1]:.4f}, "
          f"top {prof[-1][2]:.4f}), right (thick {prof[1][0]:.4f}, deep {prof[1][1]:.4f}, top {prof[1][2]:.4f})")
    rat = obs["rat_skeleton"]
    rp = [wc(rat, v.co) for v in rat.data.vertices]
    rsize = [max(q[i] for q in rp) - min(q[i] for q in rp) for i in range(3)]
    ok = [m.name for m in rat.data.materials] == ["corner_bone", "corner_hide"] and 0.24 <= max(rsize) <= 0.28
    fails += 0 if ok else 1
    print(f"{'PASS' if ok else 'FAIL'} rat_skeleton materials bone+hide, length {max(rsize):.3f} m (0.26 incl. tail)")
    lab = obs["jar_label"].data
    uvs = [d.uv[:] for d in lab.uv_layers.active.data]
    print("jar_label uv u", min(u for u, v in uvs), max(u for u, v in uvs), "v", min(v for u, v in uvs), max(v for u, v in uvs))
    for n in ("crt_screen", "polaroid_photo"):
        o = obs[n]
        print(n, "sum(world normal.y*area) =", round(sum(wn(o, p).y * p.area for p in o.data.polygons), 6), "(negative = faces -Y)")
    o = obs["jar_label"]
    print("jar_label radial facing", round(sum(wn(o, p).dot(Vector((wc(o, p.center).x, wc(o, p.center).y, 0))) * p.area for p in o.data.polygons), 6), "(positive = outward)")
    o = obs["spoon"]
    wp = [wc(o, v.co) for v in o.data.vertices]
    print("spoon world y range", round(min(q.y for q in wp), 3), round(max(q.y for q in wp), 3))
    widest = max(wp, key=lambda q: abs(q.x))
    print("spoon widest at y =", round(widest.y, 3), "(bowl end is +Y if > 0.1)")
    o = obs["crt_screen"]
    wp = [wc(o, v.co) for v in o.data.vertices]
    print("crt_screen centre", [round(sum(q[i] for q in wp) / len(wp), 3) for i in range(3)], "bbox z", round(min(q.z for q in wp), 3), round(max(q.z for q in wp), 3))
except Exception:
    traceback.print_exc()
    sys.exit(1)
print("VERIFY FAILS:", fails)
sys.exit(1 if fails else 0)
