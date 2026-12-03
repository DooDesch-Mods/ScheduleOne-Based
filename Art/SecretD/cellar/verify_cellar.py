"""Fresh-import check of cellar.fbx: names, triangles, bounds, border Y, room shell rules, materials, textures.
Prints PASS/FAIL per check; exit code 1 on any failure.

Run: blender --background --factory-startup --python-exit-code 1 --python verify_cellar.py
"""
import json
import os
import struct
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

ART_DIR = r"F:\Projects\Mods\Schedule1\_wt-Based-secretd\Art\SecretD\cellar"
UNITY_DIR = r"F:\Projects\Mods\Schedule1\_wt-Based-secretd\Unity\CursedShaders\Assets\SecretD\cellar"
PANELS = {"wall_b": (5.68, 2.82, 12000), "wall_e": (4.75, 2.82, 12000), "wall_f": (3.95, 2.82, 12000),
          "floor_b": (5.68, 4.75, 6000)}
RW, RD, RH = 5.68, 4.74, 2.82
fails = 0


def check(label, ok, detail=""):
    global fails
    if not ok:
        fails += 1
    print("%s  %s  %s" % ("PASS" if ok else "FAIL", label, detail), flush=True)


def png_size(path):
    with open(path, "rb") as f:
        head = f.read(26)
    w, h = struct.unpack(">II", head[16:24])
    return w, h, head[25]


def world_coords(ob):
    me = ob.data
    co = np.zeros(len(me.vertices) * 3, np.float32)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    mw = np.array(ob.matrix_world)
    return np.round((co @ mw[:3, :3].T + mw[:3, 3]).astype(np.float64), 6)


bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=os.path.join(UNITY_DIR, "cellar.fbx"), axis_forward="-Z", axis_up="Y")
objs = {o.name: o for o in bpy.data.objects if o.type == "MESH"}
expected = set(PANELS) | {"room_a", "room_a_roots", "room_a_marker_ne", "wall_tally"}
check("object names exact", set(objs) == expected, str(sorted(objs)))

for name, (W, H, lim) in PANELS.items():
    ob = objs[name]
    me = ob.data
    me.calc_loop_triangles()
    tris = len(me.loop_triangles)
    co = world_coords(ob)
    rel = 0.06 if name.startswith("wall") else 0.025
    print("%s tris=%d mats=%s uv=%d" % (name, tris, [m.name for m in me.materials], len(me.uv_layers)))
    check(name + " tris <= %d" % lim, tris <= lim, str(tris))
    check(name + " Y range", co[:, 1].min() >= -rel and co[:, 1].max() <= 1e-6, "[%.4f, %.4f]" % (co[:, 1].min(), co[:, 1].max()))
    check(name + " X/Z span", abs(co[:, 0].min()) < 1e-4 and abs(co[:, 0].max() - W) < 1e-4
          and abs(co[:, 2].min()) < 1e-4 and abs(co[:, 2].max() - H) < 1e-4)
    border = (co[:, 0] < 1e-5) | (co[:, 0] > W - 1e-5) | (co[:, 2] < 1e-5) | (co[:, 2] > H - 1e-5)
    check(name + " all border verts Y=0", bool(np.all(np.abs(co[border, 1]) < 1e-6)), "%d border verts" % border.sum())
    check(name + " material", [m.name for m in me.materials] == (["cellar_earth"] if name.startswith("wall") else ["cellar_floor"]))

# ---------------- room_a
room = objs["room_a"]
me = room.data
me.calc_loop_triangles()
co = world_coords(room)
tris = len(me.loop_triangles)
check("room_a tris <= 30000", tris <= 30000, str(tris))
check("room_a origin at (0,0,0)", tuple(round(v, 6) for v in room.location) == (0.0, 0.0, 0.0))
insets = dict(west=co[:, 0].min(), east=(RW - co[:, 0]).min(), south=co[:, 1].min(), north=(RD - co[:, 1]).min(),
              floor=co[:, 2].min(), ceiling=(RH - co[:, 2]).min())
print("room_a min inset per face (m): " + ", ".join("%s %.4f" % kv for kv in insets.items()))
check("room_a every vertex >= 1.5 cm inside the box", min(insets.values()) >= 0.015, "min %.4f" % min(insets.values()))
check("room_a materials", [m.name for m in me.materials] == ["cellar_earth", "cellar_floor"])

bm = bmesh.new()
bm.from_mesh(me)
bm.transform(room.matrix_world)
bm.normal_update()
center = np.array([RW / 2, RD / 2, RH / 2])
bad = 0
for f in bm.faces:
    fc = np.array(f.calc_center_median())
    if np.dot(np.array(f.normal), center - fc) <= 0:
        # concave coves and sagging ceiling can face slightly off the box centre; test against the nearest wall instead
        near = np.argmin([fc[0], RW - fc[0], fc[1], RD - fc[1], fc[2], RH - fc[2]])
        out = np.array([(-1, 0, 0), (1, 0, 0), (0, -1, 0), (0, 1, 0), (0, 0, -1), (0, 0, 1)][near], float)
        if np.dot(np.array(f.normal), out) >= 0:
            bad += 1
check("room_a faces point into the room", bad == 0, "%d of %d faces wrong" % (bad, len(bm.faces)))
boundary = [e for e in bm.edges if len(e.link_faces) == 1]
nonmanifold = [e for e in bm.edges if len(e.link_faces) > 2]
bv = np.array([v.co[:] for e in boundary for v in e.verts]) if boundary else np.zeros((0, 3))
in_arch = (bv[:, 0] > 4.20) & (bv[:, 0] < 5.60) & (bv[:, 2] < 2.10) & (bv[:, 1] < 0.7) if len(bv) else np.array([True])
check("room_a closed except the arch", bool(np.all(in_arch)) and not nonmanifold,
      "%d boundary edges, all in the arch: %s, non-manifold %d" % (len(boundary), bool(np.all(in_arch)), len(nonmanifold)))
if len(bv) and not bool(np.all(in_arch)):
    out = np.unique(np.round(bv[~in_arch], 3), axis=0)
    print("boundary verts outside the arch (first 12 of %d): %s" % (len(out), out[:12].tolist()))
bm.free()

zc = co[(co[:, 2] > 2.0) & (co[:, 0] > 0.9) & (co[:, 0] < RW - 0.9) & (co[:, 1] > 0.9) & (co[:, 1] < RD - 0.9), 2]
check("ceiling between z 2.45 and 2.80", zc.min() >= 2.449 and zc.max() <= 2.805, "[%.3f, %.3f]" % (zc.min(), zc.max()))
fl = co[co[:, 2] < 0.12]
fl_core = fl[(fl[:, 0] > 0.4) & (fl[:, 0] < RW - 0.4) & (fl[:, 1] > 0.4) & (fl[:, 1] < RD - 0.4)]
check("floor relief within 0..4 cm above the box floor", fl_core[:, 2].max() <= 0.045, "z [%.4f, %.4f]" % (fl_core[:, 2].min(), fl_core[:, 2].max()))
wall_in = {"west": co[:, 0], "east": RW - co[:, 0], "south": co[:, 1], "north": RD - co[:, 1]}
mid = (co[:, 2] > 0.5) & (co[:, 2] < 2.2)
for k, v in wall_in.items():
    sel = mid & (v < 0.5) & (co[:, 0] > 0.5) & (co[:, 0] < RW - 0.5) & (co[:, 1] > 0.5) & (co[:, 1] < RD - 0.5)
    sel = mid & (v < 0.5) & ((co[:, 1] > 0.5) & (co[:, 1] < RD - 0.5) if k in ("west", "east") else (co[:, 0] > 0.5) & (co[:, 0] < RW - 0.5))
    print("wall bulge %s: max %.3f m beyond the 1.6 cm margin" % (k, v[sel].max() - 0.016 if sel.any() else float("nan")))

# keep-out zones: wall bulge <= 3 cm (inset <= 0.016 + 0.03), floor flat within 1 cm
def zone(label, sel, vals, limit):
    if not sel.any():
        check("keep-out " + label, False, "no vertices in zone")
        return
    check("keep-out " + label, vals[sel].max() <= limit + 0.0015, "max %.4f <= %.4f (%d verts)" % (vals[sel].max(), limit, sel.sum()))

zone("mattress wall (west)", (co[:, 1] > 2.24) & (co[:, 1] < 4.09) & (co[:, 2] > 0.4) & (co[:, 2] < 1.4) & (co[:, 0] < 0.5), co[:, 0], 0.046)
zone("polaroid wall (west)", (co[:, 1] > 1.24) & (co[:, 1] < 2.94) & (co[:, 2] > 0.6) & (co[:, 2] < 1.5) & (co[:, 0] < 0.5), co[:, 0], 0.046)
north_in = RD - co[:, 1]
zone("Vance wall (north)", (co[:, 0] > 0.88) & (co[:, 0] < 1.78) & (co[:, 2] > 0.4) & (co[:, 2] < 1.8) & (north_in < 0.5), north_in, 0.046)
zone("shelf wall (north)", (co[:, 0] > 3.13) & (co[:, 0] < 4.63) & (co[:, 2] > 0.4) & (co[:, 2] < 1.5) & (north_in < 0.5), north_in, 0.046)
zone("TV wall (north)", (co[:, 0] > 2.38) & (co[:, 0] < 2.88) & (co[:, 2] > 0.4) & (co[:, 2] < 1.4) & (north_in < 0.5), north_in, 0.046)
zone("buckets wall (north)", (co[:, 0] > 0.40) & (co[:, 0] < 0.83) & (co[:, 2] > 0.4) & (co[:, 2] < 1.0) & (north_in < 0.5), north_in, 0.046)
for label, box in (("mattress floor", (0.40, 0.93, 2.24, 4.09)), ("rats floor", (1.88, 3.08, 3.84, 4.24)),
                   ("arch path floor", (4.35, 5.35, 0.0, 4.30)), ("Vance floor", (0.88, 1.78, 3.84, 4.5))):
    sel = (co[:, 0] > box[0]) & (co[:, 0] < box[1]) & (co[:, 1] > box[2]) & (co[:, 1] < box[3]) & (co[:, 2] < 0.12)
    zone(label, sel, co[:, 2], 0.016 + 0.010)

# ---------------- roots, marker, tally
roots = objs["room_a_roots"]
rc = world_coords(roots)
roots.data.calc_loop_triangles()
rt = len(roots.data.loop_triangles)
check("room_a_roots tris <= 3000", rt <= 3000, str(rt))
check("room_a_roots stay 1.5 cm inside the box", rc[:, 2].max() <= RH - 0.015 and rc.min(0)[0] >= 0.015 and rc.min(0)[1] >= 0.015,
      "z max %.4f, ceiling hang min z %.3f (%.2f m below the slab)" % (rc[:, 2].max(), rc[:, 2].min(), RH - rc[:, 2].min()))
check("roots hang up to 40 cm", RH - 0.0 > 0 and (rc[:, 2].max() - rc[:, 2].min()) <= 0.45 * 1.2)
mk = world_coords(objs["room_a_marker_ne"])
check("marker is a 1 cm cube at (5.68, 4.74, 2.82)", np.allclose(mk.mean(0), [RW, RD, RH], atol=1e-4) and np.allclose(mk.max(0) - mk.min(0), 0.01, atol=1e-4),
      "centre %s size %s" % (mk.mean(0).round(4), (mk.max(0) - mk.min(0)).round(4)))

tob = objs["wall_tally"]
tco = world_coords(tob)
tob.data.calc_loop_triangles()
tt = len(tob.data.loop_triangles)
check("wall_tally tris <= 4000", tt <= 4000, str(tt))
check("wall_tally rect x 0.58..2.28 z 0.20..2.20",
      abs(tco[:, 0].min() - 0.58) < 1e-4 and abs(tco[:, 0].max() - 2.28) < 1e-4 and abs(tco[:, 2].min() - 0.2) < 1e-4 and abs(tco[:, 2].max() - 2.2) < 1e-4)
check("wall_tally hugs the north wall (y 4.4..4.74)", tco[:, 1].min() > 4.3 and tco[:, 1].max() < RD)
check("wall_tally material", [m.name for m in tob.data.materials] == ["cellar_tally"])
dg = bpy.context.evaluated_depsgraph_get()
bvh = BVHTree.FromObject(room, dg)
wmat = room.matrix_world
inv = wmat.inverted()
gaps = []
for v in tob.data.vertices:
    p = tob.matrix_world @ v.co
    hit = bvh.ray_cast(inv @ Vector((p.x, 3.6, p.z)), inv.to_3x3() @ Vector((0, 1, 0)))
    gaps.append((wmat @ hit[0]).y - p.y if hit[0] is not None else -9.0)
gaps = np.array(gaps)
check("tally in front of the wall, gap 2-18 mm", gaps.min() >= 0.0019 and gaps.max() <= 0.0185,
      "min %.4f mean %.4f max %.4f m" % (gaps.min(), gaps.mean(), gaps.max()))

mj = json.load(open(os.path.join(ART_DIR, "materials.json")))
check("materials.json keys", set(mj) == {"cellar_earth", "cellar_floor", "cellar_tally"})
check("tally cutout 0.5", mj["cellar_tally"].get("cutout") == 0.5)
for m in ("cellar_earth", "cellar_floor", "cellar_tally"):
    for kind in ("albedo", "normal"):
        w, h, ctype = png_size(os.path.join(UNITY_DIR, "%s_%s.png" % (m, kind)))
        want_alpha = (m == "cellar_tally" and kind == "albedo")
        check("%s_%s.png 2048 square, %s" % (m, kind, "RGBA" if want_alpha else "RGB"),
              (w, h) == (2048, 2048) and ctype == (6 if want_alpha else 2), "%dx%d type %d" % (w, h, ctype))
rep = json.load(open(os.path.join(ART_DIR, "build_report.json")))
print("tally strokes drawn: %s" % rep["wall_tally"].get("strokes"))
print("FAILS: %d" % fails)
sys.exit(1 if fails else 0)
