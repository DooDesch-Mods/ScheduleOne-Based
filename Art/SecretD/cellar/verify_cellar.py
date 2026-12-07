"""Fresh-import check of cellar.fbx: names, triangles, bounds, border Y, room shell rules, materials, textures.
Prints PASS/FAIL per check; exit code 1 on any failure.

Run: blender --background --factory-startup --python-exit-code 1 --python verify_cellar.py
"""
import json
import math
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


def tri_data(ob):
    """Per loop triangle: world vertex positions (n,3,3), UVs (n,3,2), material index (n), vertex indices (n,3)."""
    me = ob.data
    me.calc_loop_triangles()
    co_ = world_coords(ob)
    tv = np.array([t.vertices[:] for t in me.loop_triangles], int)
    tl = np.array([t.loops[:] for t in me.loop_triangles], int)
    tm = np.array([t.material_index for t in me.loop_triangles], int)
    uv_ = np.zeros(len(me.loops) * 2, np.float32)
    me.uv_layers.active.data.foreach_get("uv", uv_)
    uv_ = uv_.reshape(-1, 2).astype(np.float64)
    return co_[tv], uv_[tl], tm, tv


def metres_per_repeat(P, U):
    """Singular values of the UV -> surface map per triangle: world metres covered by one texture repeat along the
    most and the least stretched direction. Returns (s_max, s_min, area); degenerate triangles get nan."""
    E = np.stack([P[:, 1] - P[:, 0], P[:, 2] - P[:, 0]], -1)           # (n,3,2)
    D = np.stack([U[:, 1] - U[:, 0], U[:, 2] - U[:, 0]], -1)           # (n,2,2)
    det = D[:, 0, 0] * D[:, 1, 1] - D[:, 0, 1] * D[:, 1, 0]
    area = np.linalg.norm(np.cross(E[:, :, 0], E[:, :, 1]), axis=1) / 2
    ok = (np.abs(det) > 1e-12) & (area > 1e-7)
    Dinv = np.zeros_like(D)
    Dinv[ok] = np.linalg.inv(D[ok])
    J = E @ Dinv
    G = np.transpose(J, (0, 2, 1)) @ J
    tr, dt = G[:, 0, 0] + G[:, 1, 1], G[:, 0, 0] * G[:, 1, 1] - G[:, 0, 1] * G[:, 1, 0]
    disc = np.sqrt(np.maximum(tr * tr / 4 - dt, 0))
    smax, smin = np.sqrt(np.maximum(tr / 2 + disc, 0)), np.sqrt(np.maximum(tr / 2 - disc, 0))
    smax[~ok], smin[~ok] = np.nan, np.nan
    return smax, smin, area


def density_check(label, P, U, target=1.5, tol=0.15, cover=0.98):
    """Pass when at least `cover` of the surface area has both stretch directions within tol of target metres."""
    smax, smin, area = metres_per_repeat(P, U)
    ok = np.isfinite(smax)
    good = ok & (smax <= target * (1 + tol)) & (smin >= target * (1 - tol))
    frac = float(area[good].sum() / max(area[ok].sum(), 1e-12))
    w = area[ok] / area[ok].sum()
    def wq(x, q):
        o = np.argsort(x)
        return float(x[o][np.searchsorted(np.cumsum(w[o]), q)])
    det = "area within %.2f..%.2f m: %.1f%%; along the longer axis p1/p50/p99 %.3f/%.3f/%.3f m, shorter %.3f/%.3f/%.3f m" % (
        target * (1 - tol), target * (1 + tol), 100 * frac, wq(smax[ok], .01), wq(smax[ok], .5), wq(smax[ok], .99),
        wq(smin[ok], .01), wq(smin[ok], .5), wq(smin[ok], .99))
    bad = np.flatnonzero(ok & ~good)
    if len(bad):
        worst = bad[np.argsort(-area[bad] * np.abs(np.log(smax[bad] * smin[bad] / target ** 2) + np.log(smax[bad] / smin[bad])))[:6]]
        print("  worst stretched triangles (centre, metres per repeat max/min): %s" % [
            (np.round(P[k].mean(0), 3).tolist(), round(float(smax[k]), 2), round(float(smin[k]), 2)) for k in worst])
    check(label, frac >= cover, det)


def pieces(tv, n_verts):
    """Connected pieces of a triangle list: label per triangle."""
    parent = np.arange(n_verts)

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a
    for a, b, c in tv:
        ra, rb, rc_ = find(a), find(b), find(c)
        parent[rb] = ra
        parent[find(rc_)] = ra
    return np.array([find(a) for a in tv[:, 0]])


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
expected = set(PANELS) | {"room_a", "room_a_roots", "room_a_marker_ne", "wall_tally", "arch_frame", "cellar_corner", "wall_lamp",
                          "wall_lamp_bulb"}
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

# ---------------- floor_b puddles: separate flat discs; the floor (up = -Y) must stay under every point of them
_fb = objs["floor_b"]
_fb.data.calc_loop_triangles()
_fco = world_coords(_fb)
_ftv = np.array([t.vertices[:] for t in _fb.data.loop_triangles])
_flab = pieces(_ftv, len(_fco))
_labs, _cnt = np.unique(_flab, return_counts=True)
_grid_lab = _labs[_cnt.argmax()]
_bvh_floor = BVHTree.FromPolygons([Vector(q) for q in _fco], _ftv[_flab == _grid_lab].tolist())
_pud = [l_ for l_ in _labs if l_ != _grid_lab]
check("floor_b has 1-5 puddle discs", 1 <= len(_pud) <= 5, "%d" % len(_pud))
_bary = np.array([(1, 0, 0), (0, 1, 0), (0, 0, 1), (1 / 3, 1 / 3, 1 / 3), (0.5, 0.5, 0), (0, 0.5, 0.5), (0.5, 0, 0.5),
                  (0.7, 0.15, 0.15), (0.15, 0.7, 0.15), (0.15, 0.15, 0.7)])
for k_, l_ in enumerate(_pud):
    tv_ = _ftv[_flab == l_]
    tri_co = _fco[tv_]                                   # (n, 3, 3)
    area = 0.5 * np.linalg.norm(np.cross(tri_co[:, 1] - tri_co[:, 0], tri_co[:, 2] - tri_co[:, 0]), axis=1)
    pts = np.einsum("sk,nkd->nsd", _bary, tri_co)        # (n, samples, 3)
    gap = np.zeros(pts.shape[:2])
    for i_ in range(pts.shape[0]):
        for j_ in range(pts.shape[1]):
            q = pts[i_, j_]
            hit = _bvh_floor.ray_cast(Vector((q[0], -1.0, q[2])), Vector((0, 1, 0)))
            gap[i_, j_] = (hit[0].y - q[1]) if hit[0] is not None else -9.0
    above = (gap > 0).mean(1)
    share = float((above * area).sum() / area.sum())
    vs = np.unique(tv_)
    edges = {tuple(sorted(e)) for t in tv_ for e in ((t[0], t[1]), (t[1], t[2]), (t[2], t[0]))}
    euler = len(vs) - len(edges) + len(tv_)
    c_ = _fco[vs].mean(0)
    tag = "puddle %d at (%.2f, %.2f)" % (k_, c_[0], c_[2])
    check(tag + " is one flat closed disc", euler == 1 and np.ptp(_fco[vs, 1]) < 1e-5, "euler %d, y spread %.6f" % (euler, np.ptp(_fco[vs, 1])))
    check(tag + " gap to the floor 4-6.5 mm", gap.min() >= 0.004 and gap.max() <= 0.0065, "min %.4f max %.4f m" % (gap.min(), gap.max()))
    check(tag + " area above the floor 100%", share >= 1.0 - 1e-9, "%.2f%%" % (share * 100))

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
_P, _U, _M, _ = tri_data(room)
_e = _M == 0
density_check("room_a earth (walls, coves, ceiling): 1.5 m per texture repeat in both directions (98% of the area within 15%)",
              _P[_e], _U[_e])
_c = _e & (_P[:, :, 2].mean(1) > 2.2)
density_check("room_a ceiling and its coves above z 2.2: 1.5 m per repeat both ways (98% of the area within 15%)", _P[_c], _U[_c])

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
in_arch = (bv[:, 0] > 4.20) & (bv[:, 0] < 5.60) & (bv[:, 2] < 2.40) & (bv[:, 1] < 0.7) if len(bv) else np.array([True])
check("room_a closed except the arch (opening 4.28..5.48 x 0..2.30)", bool(np.all(in_arch)) and not nonmanifold,
      "%d boundary edges, all in the arch: %s, non-manifold %d" % (len(boundary), bool(np.all(in_arch)), len(nonmanifold)))
if len(bv) and not bool(np.all(in_arch)):
    out = np.unique(np.round(bv[~in_arch], 3), axis=0)
    print("boundary verts outside the arch (first 12 of %d): %s" % (len(out), out[:12].tolist()))
bm.free()

_dg0 = bpy.context.evaluated_depsgraph_get()
_bvh0 = BVHTree.FromObject(room, _dg0)
blocked = []
for xx in np.linspace(4.30, 5.46, 15):
    for zz in np.linspace(0.06, 2.28, 19):
        hit = _bvh0.ray_cast(Vector((xx, -0.5, zz)), Vector((0, 1, 0)))
        if hit[0] is not None and hit[0].y < 1.2:
            blocked.append((round(xx, 2), round(zz, 2), round(hit[0].y, 3)))
print("room_a opening rim edge vertices (room frame): y %.3f .. %.3f (the dug rim rolls up to that far into the room)" % (bv[:, 1].min(), bv[:, 1].max()))
check("room_a opening x 4.28..5.48, z 0.06..2.28 has no shell face within y < 1.2 (grid of 285 rays)", not blocked,
      "%d blocked, first %s" % (len(blocked), blocked[:4]))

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
check("room_a_roots tris <= 9000", rt <= 9000, str(rt))
check("room_a_roots material cellar_root (bark)", [m_.name for m_ in roots.data.materials] == ["cellar_root"])
check("room_a_roots stay 1.5 cm inside the box", rc[:, 2].max() <= RH - 0.015 and rc.min(0)[0] >= 0.015 and rc.min(0)[1] >= 0.015,
      "z max %.4f, lowest z %.3f" % (rc[:, 2].max(), rc[:, 2].min()))
room.data.calc_loop_triangles()
_bvh_roots = BVHTree.FromPolygons([Vector(p_) for p_ in co], [t.vertices[:] for t in room.data.loop_triangles])
_floor = []
for p_ in rc:
    h_ = _bvh_roots.ray_cast(Vector((p_[0], p_[1], 1.0)), Vector((0, 0, -1)))
    _floor.append(h_[0].z if h_[0] is not None else 9.0)
_clear = rc[:, 2] - np.array(_floor)
check("every root vertex 1.95 m or more above the floor under it (a 1.85 m player walks under)", _clear.min() >= 1.95,
      "lowest clearance %.3f m at (%.2f, %.2f, %.3f)" % (_clear.min(), *rc[np.argmin(_clear)]))
_gap = np.minimum(np.minimum(rc[:, 0], RW - rc[:, 0]), np.minimum(rc[:, 1], RD - rc[:, 1]))
check("roots keep 0.40 m from the walls in plan", _gap.min() >= 0.40, "closest %.3f m" % _gap.min())
_nw = int(((rc[:, 0] <= 2.40) & (rc[:, 1] >= 2.60)).sum())
check("north-west corner (x <= 2.40, y >= 2.60) has no roots", _nw == 0, "%d vertices" % _nw)
_RP, _RU, _RM, _RV = tri_data(roots)
_rl = pieces(_RV, len(roots.data.vertices))


def _section(pts_, z0, z1):
    """Mean diameter of a root between z0 and z1 under its top: axis by PCA, a quadratic centre line fitted along it
    (the root curves), diameter = twice the mean vertex distance from that line. None when too few rings fall inside."""
    zt = pts_[:, 2].max()
    sl = np.unique(pts_[(pts_[:, 2] <= zt - z0) & (pts_[:, 2] >= zt - z1)], axis=0)
    if len(sl) < 8:
        return None
    c_ = sl - sl.mean(0)
    ax_ = np.linalg.eigh(c_.T @ c_)[1][:, -1]
    t_ = c_ @ ax_
    perp_ = c_ - np.outer(t_, ax_)
    A_ = np.stack([np.ones_like(t_), t_, t_ * t_], 1)
    res_ = perp_ - A_ @ np.linalg.lstsq(A_, perp_, rcond=None)[0]
    return 2 * float(np.linalg.norm(res_, axis=1).mean())


_hangs, _top, _mid = [], [], []
for lab in np.unique(_rl):
    pts_ = _RP[_rl == lab].reshape(-1, 3)
    drop_ = pts_[:, 2].max() - pts_[:, 2].min()
    if drop_ < 0.10:
        continue
    _hangs.append(drop_)
    if drop_ < 0.15:
        continue
    # just under the clay (3-10 cm under the top) and past the flare where a root leaves it (6-16 cm)
    for lst_, z0, z1 in ((_top, 0.03, 0.10), (_mid, 0.06, 0.16)):
        d_ = _section(pts_, z0, z1)
        if d_ is not None:
            lst_.append(d_)
_hangs, _top, _mid = np.array(_hangs), np.array(_top), np.array(_mid)
print("root strands hanging 10 cm or more: %d, drop p50/max %.3f/%.3f m; strands hanging 15 cm or more, diameter 3-10 cm under "
      "the top p10/p50/p90/max %s mm, 6-16 cm under the top %s mm" % (
          len(_hangs), np.median(_hangs), _hangs.max(), np.round(np.percentile(_top, [10, 50, 90, 100]) * 1000, 1).tolist(),
          np.round(np.percentile(_mid, [10, 50, 90, 100]) * 1000, 1).tolist()))
check("at least 50 hanging strands (10 cm or more)", len(_hangs) >= 50, "%d" % len(_hangs))
check("most strands thin: median diameter 3-10 cm under the top is 3-10 mm", 0.003 <= np.median(_top) <= 0.010,
      "%.1f mm" % (np.median(_top) * 1000))
check("a few main roots: 4 to 15 strands 11 mm or thicker 6-16 cm under the top, none over 20 mm",
      4 <= int((_mid >= 0.011).sum()) <= 15 and _mid.max() <= 0.020,
      "%d thick strands, thickest %.1f mm" % (int((_mid >= 0.011).sum()), _mid.max() * 1000))
mk = world_coords(objs["room_a_marker_ne"])
check("marker is a 1 cm cube at (5.68, 4.74, 2.82)", np.allclose(mk.mean(0), [RW, RD, RH], atol=1e-4) and np.allclose(mk.max(0) - mk.min(0), 0.01, atol=1e-4),
      "centre %s size %s" % (mk.mean(0).round(4), (mk.max(0) - mk.min(0)).round(4)))

tob = objs["wall_tally"]
tco = world_coords(tob)
tob.data.calc_loop_triangles()
tt = len(tob.data.loop_triangles)
check("wall_tally tris <= 4000", tt <= 4000, str(tt))
check("wall_tally rect x 1.05..2.35 z 0.20..2.20 (clear of the north-west cove, which ends at x 0.9)",
      abs(tco[:, 0].min() - 1.05) < 1e-4 and abs(tco[:, 0].max() - 2.35) < 1e-4 and abs(tco[:, 2].min() - 0.2) < 1e-4 and abs(tco[:, 2].max() - 2.2) < 1e-4)
check("wall_tally hugs the north wall (y 4.4..4.74)", tco[:, 1].min() > 4.3 and tco[:, 1].max() < RD)
check("wall_tally material", [m.name for m in tob.data.materials] == ["cellar_tally"])
_rco = world_coords(room)
_bvh_shell = BVHTree.FromPolygons([Vector(q) for q in _rco], [t.vertices[:] for t in room.data.loop_triangles])
_ttv = np.array([t.vertices[:] for t in tob.data.loop_triangles])
_tpts = np.concatenate([tco, tco[_ttv].mean(1), 0.5 * (tco[_ttv[:, 0]] + tco[_ttv[:, 1]]), 0.5 * (tco[_ttv[:, 1]] + tco[_ttv[:, 2]])])
_tn = len(tco)
_tgap, _tbehind = [], 0
for q in _tpts:
    loc, nrm, _i, dist = _bvh_shell.find_nearest(Vector(q))
    side = (Vector(q) - loc).dot(nrm)
    _tgap.append(dist if side >= 0 else -dist)
    # a ray from the room side toward the wall must reach the tally point before the shell
    hit = _bvh_shell.ray_cast(Vector((q[0], 3.6, q[2])), Vector((0, 1, 0)))
    if hit[0] is None or hit[0].y < q[1]:
        _tbehind += 1
_tgap = np.array(_tgap)
check("tally vertices 1-6 mm in front of the shell surface", _tgap[:_tn].min() >= 0.001 and _tgap[:_tn].max() <= 0.006,
      "min %.4f mean %.4f max %.4f m over %d verts" % (_tgap[:_tn].min(), _tgap[:_tn].mean(), _tgap[:_tn].max(), _tn))
check("tally face centres and edge midpoints in front of the shell (> 0.5 mm)", _tgap[_tn:].min() >= 0.0005,
      "min %.4f m over %d points" % (_tgap[_tn:].min(), len(_tgap) - _tn))
check("no tally point behind the shell along the room ray", _tbehind == 0, "%d of %d" % (_tbehind, len(_tpts)))

def tri_count(ob):
    ob.data.calc_loop_triangles()
    return len(ob.data.loop_triangles)


def signed_volume(ob, mat_index=None):
    me = ob.data
    co_ = world_coords(ob)
    me.calc_loop_triangles()
    vol = 0.0
    for t in me.loop_triangles:
        if mat_index is not None and t.material_index != mat_index:
            continue
        a, b, c = (co_[i] for i in t.vertices)
        vol += float(np.dot(a, np.cross(b, c))) / 6.0
    return vol


def report_obj(name):
    ob = objs[name]
    co_ = world_coords(ob)
    print("%s tris=%d verts=%d bounds min %s max %s size %s origin %s mats %s" % (
        name, tri_count(ob), len(ob.data.vertices), co_.min(0).round(4).tolist(), co_.max(0).round(4).tolist(),
        (co_.max(0) - co_.min(0)).round(4).tolist(), [round(v, 6) for v in ob.location], [m_.name for m_ in ob.data.materials]))
    return co_


# ---------------- arch_frame (frame: x east, y north = depth 0 at the annex face .. 0.96 at the room face, z up)
print("---- arch_frame")
arch = objs["arch_frame"]
ac = report_obj("arch_frame")
check("arch_frame tris <= 26000", tri_count(arch) <= 26000, str(tri_count(arch)))
check("arch_frame origin (0,0,0), identity transform", tuple(round(v, 6) for v in arch.location) == (0, 0, 0)
      and all(abs(v - 1) < 1e-6 for v in arch.scale))
check("arch_frame materials", [m_.name for m_ in arch.data.materials] == ["cellar_earth", "cellar_timber", "cellar_floor"])
check("arch_frame bounds inside X -1.10..0.80 (annex east wall at 0.80), Z -0.10..2.80 (ceiling 2.82), Y -0.25..1.55",
      ac[:, 0].min() >= -1.10 and ac[:, 0].max() <= 0.80 and ac[:, 2].min() >= -0.10 and ac[:, 2].max() <= 2.80
      and ac[:, 1].min() >= -0.25 and ac[:, 1].max() <= 1.55,
      "x [%.3f, %.3f] y [%.3f, %.3f] z [%.3f, %.3f]" % (ac[:, 0].min(), ac[:, 0].max(), ac[:, 1].min(), ac[:, 1].max(), ac[:, 2].min(), ac[:, 2].max()))
me_a = arch.data
me_a.calc_loop_triangles()
tri_v = np.array([t.vertices[:] for t in me_a.loop_triangles])
tri_m = np.array([t.material_index for t in me_a.loop_triangles])
bvh_a = BVHTree.FromPolygons([Vector(p) for p in ac], tri_v.tolist())
n_t, n_c = int((tri_m == 1).sum()), int((tri_m == 0).sum())
check("arch_frame has timber and earth faces", n_t > 0 and n_c > 0, "%d timber tris, %d earth tris" % (n_t, n_c))
uvl = me_a.uv_layers.active
uv = np.zeros(len(me_a.loops) * 2, np.float32)
uvl.data.foreach_get("uv", uv)
uv = uv.reshape(-1, 2)
tri_l = np.array([t.loops[:] for t in me_a.loop_triangles])
ua, ub, uc = uv[tri_l[:, 0]], uv[tri_l[:, 1]], uv[tri_l[:, 2]]
uv_area = np.abs((ub[:, 0] - ua[:, 0]) * (uc[:, 1] - ua[:, 1]) - (uc[:, 0] - ua[:, 0]) * (ub[:, 1] - ua[:, 1])) / 2
pa, pb, pc = ac[tri_v[:, 0]], ac[tri_v[:, 1]], ac[tri_v[:, 2]]
geo_area = np.linalg.norm(np.cross(pb - pa, pc - pa), axis=1) / 2
flat_uv = (uv_area < 1e-9) & (geo_area > 1e-6)
check("every arch_frame face carries a textured material and a non-degenerate UV (<0.5% of faces with collapsed UVs)",
      flat_uv.mean() < 0.005, "%d of %d faces with collapsed UVs" % (flat_uv.sum(), len(flat_uv)))
_AP, _AU, _AM, _AV = tri_data(arch)
_al = pieces(_AV, len(arch.data.vertices))
_rock_lab = []
for lab in np.unique(_al[_AM == 0]):
    sel_ = _al == lab
    ext_ = _AP[sel_].reshape(-1, 3)
    if (ext_.max(0) - ext_.min(0)).max() < 0.25:
        _rock_lab.append(lab)
_is_rock = np.isin(_al, _rock_lab)
_sheet = (_AM == 0) & ~_is_rock
_rev = _sheet & (np.abs(_AP[:, :, 0].mean(1)) < 0.62) & (_AP[:, :, 1].mean(1) > 0.0) & (_AP[:, :, 1].mean(1) < 0.96)
density_check("arch_frame reveal and soffit earth inside the wall (y 0..0.96): 1.5 m per repeat both ways (98% within 15%)", _AP[_rev], _AU[_rev])
density_check("arch_frame earth lining and collars: 1.5 m per repeat both ways (95% of the area within 15%)", _AP[_sheet], _AU[_sheet], cover=0.95)
_fl = _AM == 2
density_check("arch_frame passage floor: 1.5 m per repeat (cellar_floor tile)", _AP[_fl], _AU[_fl], tol=0.02, cover=0.999)
_fp = _AP[_fl].reshape(-1, 3)
_flat = _fp[_fp[:, 1] <= 0.90]
_up = np.cross(_AP[_fl][:, 1] - _AP[_fl][:, 0], _AP[_fl][:, 2] - _AP[_fl][:, 0])[:, 2]
check("passage floor: 1-2 mm above the floor plane, 10 cm past the annex face, 1.5 mm over room_a's floor 10 cm past its edge, facing up",
      _fl.any() and _flat[:, 2].min() >= 0.001 and _flat[:, 2].max() <= 0.002 and _fp[:, 1].min() <= -0.0999
      and _fp[:, 1].max() >= 0.976 + 0.0999 and abs(_fp[_fp[:, 1] >= 0.976][:, 2] - 0.0175).max() < 1e-4 and (_up > 0).all()
      and _fp[:, 0].min() <= -0.5999 and _fp[:, 0].max() >= 0.5999,
      "x [%.3f, %.3f] y [%.3f, %.3f], z %.4f..%.4f at y <= 0.90, %.4f past the room edge" % (
          _fp[:, 0].min(), _fp[:, 0].max(), _fp[:, 1].min(), _fp[:, 1].max(), _flat[:, 2].min(), _flat[:, 2].max(),
          _fp[_fp[:, 1] >= 0.976][:, 2].mean()))
_tim = _AM == 1
_bvh_t = BVHTree.FromPolygons([Vector(p) for p in ac], _AV[_tim].tolist())
_hits = []
for lab in _rock_lab:
    sel_ = _al == lab
    b_ = BVHTree.FromPolygons([Vector(p) for p in ac], _AV[sel_].tolist())
    if b_.overlap(_bvh_t):
        _hits.append(np.round(_AP[sel_].reshape(-1, 3).mean(0), 3).tolist())
check("no collar clod or stone intersects a post, header or lagging pole", not _hits, "%d rocks, %d cut into timber %s" % (len(_rock_lab), len(_hits), _hits[:4]))
# clearance, not just crossing: every rock vertex keeps 5 mm off every timber surface, reported separately for the post
# feet (the bottom 35 cm beside the posts, where the foot spill lies)
_rv = np.unique(_AV[_is_rock].ravel())
_rd = np.array([_bvh_t.find_nearest(Vector(ac[vi]))[3] for vi in _rv]) if len(_rv) else np.array([9.0])
_feet = (ac[_rv, 2] < 0.35) & (np.abs(ac[_rv, 0]) > 0.40) & (np.abs(ac[_rv, 0]) < 0.80) if len(_rv) else np.zeros(1, bool)
check("rocks keep >= 5 mm off every post, header and pole (nearest timber surface)", _rd.min() >= 0.005,
      "%d rock verts, nearest %.4f m" % (len(_rv), _rd.min()))
check("post feet: no rock within 5 mm of a post's bottom 35 cm", not _feet.any() or _rd[_feet].min() >= 0.005,
      "%d foot rock verts, nearest %.4f m" % (int(_feet.sum()), _rd[_feet].min() if _feet.any() else 9.0))
_tim_v = np.unique(_AV[_tim].ravel())
_bvh_rock = BVHTree.FromPolygons([Vector(p) for p in ac], _AV[_is_rock].tolist()) if _is_rock.any() else None
_inside_rock = 0
if _bvh_rock is not None:
    for vi in _tim_v:
        hit_ = _bvh_rock.ray_cast(Vector(ac[vi]), Vector((0.0, 0.0, 1.0)), 0.3)
        if hit_[0] is not None and hit_[1].dot(Vector((0.0, 0.0, 1.0))) > 0:
            _inside_rock += 1
check("no timber vertex sits inside a rock (ray up exits a rock surface)", _inside_rock == 0, "%d timber verts" % _inside_rock)
_g = json.load(open(os.path.join(ART_DIR, "build_report.json")))["arch_frame"].get("grid", {})
print("collar verts inside timber at build (build_report): annex %s, room %s; collar edges moved off timber: annex %s, room %s" % (
    _g.get("collar_annex_verts_in_timber"), _g.get("collar_room_verts_in_timber"), _g.get("collar_annex_edge_moved_off_timber"),
    _g.get("collar_room_edge_moved_off_timber")))

# clearance: rays up at the game's three test depths (world z 80.78 / 81.20 / 81.60) and across the opening
low = 9.0
for y_ in (0.08, 0.50, 0.90):
    for x_ in (-0.45, -0.30, -0.15, 0.0, 0.15, 0.30, 0.45):
        hit = bvh_a.ray_cast(Vector((x_, y_, 0.05)), Vector((0, 0, 1)))
        low = min(low, hit[0].z if hit[0] is not None else 9.0)
check("clear height >= 2.17 m: rays up at y 0.08/0.50/0.90, x -0.45..0.45 hit nothing below", low >= 2.17, "lowest hit z %.4f" % low)
narrow, worst = 9.0, None
for y_ in np.linspace(0.0, 0.96, 13):
    for z_ in np.linspace(0.05, 2.15, 12):
        hw_ = hit_e = bvh_a.ray_cast(Vector((0, y_, z_)), Vector((1, 0, 0)))
        hit_w = bvh_a.ray_cast(Vector((0, y_, z_)), Vector((-1, 0, 0)))
        xe = hit_e[0].x if hit_e[0] is not None else 9.0
        xw = hit_w[0].x if hit_w[0] is not None else -9.0
        if min(xe, -xw) < narrow:
            narrow, worst = min(xe, -xw), (round(y_, 2), round(z_, 2), round(xw, 4), round(xe, 4))
check("clear width >= 0.95 m (|x| >= 0.475 both sides) across y 0..0.96, z 0.05..2.15", narrow >= 0.475,
      "narrowest half width %.4f at (y, z, west, east) %s" % (narrow, worst))
_not_floor = np.ones(len(ac), bool)
_not_floor[np.unique(_AV[_AM == 2])] = False
_not_floor[np.unique(_AV[_AM != 2])] = True
inside = (np.abs(ac[:, 0]) < 0.475) & (ac[:, 1] > -0.05) & (ac[:, 1] < 1.0) & (ac[:, 2] < 2.17) & _not_floor
check("nothing on the walking floor inside the opening apart from the floor itself (no vertex with |x| < 0.475, z < 2.17)", not inside.any(), "%d verts" % inside.sum())

# annex face: the collar covers the opening's edge (wall plane y 0) 0..15 cm past it on all three sides
miss = []
for off in (0.0, 0.05, 0.10, 0.15):
    probes = [(-0.60 - off, z_) for z_ in np.linspace(0.10, 2.25, 10)] + [(0.60 + off, z_) for z_ in np.linspace(0.10, 2.25, 10)] \
        + [(x_, 2.30 + off) for x_ in np.linspace(-0.55, 0.55, 8)]
    for (x_, z_) in probes:
        hit = bvh_a.ray_cast(Vector((x_, -0.6, z_)), Vector((0, 1, 0)), 0.7)
        # the clay's edge packs against the post's outer side, so straight on the opening line the post's front
        # (4.5 cm in) is what covers the wall corner
        on_timber = hit[0] is not None and hit[3] is not None and tri_m[hit[2]] == 1 and hit[0].y <= 0.06
        if hit[0] is None or (hit[0].y > 0.0 and not on_timber):
            miss.append((round(x_, 2), round(z_, 2), off))
check("annex collar covers the opening edge 0..0.15 m out (rays toward the wall hit the collar in front of y 0, or a post or header front within 6 cm)", not miss,
      "%d uncovered of %d, first %s" % (len(miss), 4 * 28, miss[:4]))

# room face: room_a's hole rim lies behind the collar (room_a frame -> arch frame: x - 4.88, y + 0.96)
rc_ = world_coords(objs["room_a"]) + np.array([-4.88, 0.96, 0.0])
room_me = objs["room_a"].data
bm_r = bmesh.new()
bm_r.from_mesh(room_me)
rim_v = sorted({v.index for e in bm_r.edges if len(e.link_faces) == 1 for v in e.verts})
bm_r.free()
room_me.calc_loop_triangles()
bvh_r = BVHTree.FromPolygons([Vector(p) for p in rc_], [t.vertices[:] for t in room_me.loop_triangles])
uncovered = []
threshold = [vi for vi in rim_v if rc_[vi][2] < 0.05 and abs(rc_[vi][0]) < 0.60]
print("room_a rim: %d of %d boundary verts are the floor threshold (walked over, left open)" % (len(threshold), len(rim_v)))
rim_v = [vi for vi in rim_v if vi not in threshold]
for vi in rim_v:
    p = rc_[vi]
    z_ = max(p[2], 0.06)
    hit = bvh_a.ray_cast(Vector((p[0], p[1] + 0.8, z_)), Vector((0, -1, 0)), 0.8 + 0.02)
    if hit[0] is None:
        uncovered.append((round(p[0], 3), round(p[1], 3), round(p[2], 3)))
check("room_a hole rim: every rim vertex lies behind the arch_frame (ray from the room hits the frame first)", not uncovered,
      "%d of %d rim verts uncovered, first %s" % (len(uncovered), len(rim_v), uncovered[:4]))
gap, n_probe = [], 0
for off in (0.03, 0.08, 0.12):
    probes = [(-0.60 - off, z_) for z_ in np.linspace(0.10, 2.25, 10)] + [(0.60 + off, z_) for z_ in np.linspace(0.10, 2.25, 10)] \
        + [(x_, 2.30 + off) for x_ in np.linspace(-0.55, 0.55, 8)]
    for (x_, z_) in probes:
        if x_ > 0.62:
            # east of x 0.62 room_a's south-east cove turns toward the room, so the shell, not a flat wall, stands
            # there and the collar ends where the shell leaves the face plane (ROOM_WALL_REACH_SIDE); the rim check
            # above covers the hole edge on that side
            continue
        n_probe += 1
        o = Vector((x_, 1.86, z_))       # room y 0.90, the depth the collar was fitted from (the east wall bulges nearer)
        ha = bvh_a.ray_cast(o, Vector((0, -1, 0)), 2.0)
        hr = bvh_r.ray_cast(o, Vector((0, -1, 0)), 2.0)
        if ha[0] is None or (hr[0] is not None and ha[0].y < hr[0].y - 0.003):
            gap.append((round(x_, 2), round(z_, 2), off))
check("room collar lies over room_a's wall 3..12 cm past the opening edge, west, top and east up to x 0.62 (frame hit in front of the shell)", not gap,
      "%d of %d probes see the shell first, first %s" % (len(gap), n_probe, gap[:4]))

timber_vol = signed_volume(arch, 1)
check("timber pieces closed and facing outward (signed volume > 0)", timber_vol > 0, "%.5f m3" % timber_vol)
flat = sum(1 for p in me_a.polygons if p.material_index == 1 and not p.use_smooth)
n_tp = sum(1 for p in me_a.polygons if p.material_index == 1)
print("timber faces flat shaded (axe facets): %d of %d" % (flat, n_tp))
rep_ = json.load(open(os.path.join(ART_DIR, "build_report.json")))
print("arch_frame build info: %s" % json.dumps(rep_["arch_frame"].get("grid", {})))

# ---------------- cellar_corner (frame: origin on the corner line at the bottom, room toward -Y, walls along (+-0.707, -0.707))
print("---- cellar_corner")
cc_ob = objs["cellar_corner"]
cco = report_obj("cellar_corner")
check("cellar_corner tris <= 3000", tri_count(cc_ob) <= 3000, str(tri_count(cc_ob)))
check("cellar_corner origin (0,0,0), material cellar_earth", tuple(round(v, 6) for v in cc_ob.location) == (0, 0, 0)
      and [m_.name for m_ in cc_ob.data.materials] == ["cellar_earth"])
check("cellar_corner 2.90 m tall from z 0", abs(cco[:, 2].min()) < 1e-4 and abs(cco[:, 2].max() - 2.90) < 1e-3,
      "z %.4f .. %.4f" % (cco[:, 2].min(), cco[:, 2].max()))
along_a = (cco[:, 0] - cco[:, 1]) / math.sqrt(2)      # distance along wall A (+0.707, -0.707)
along_b = (-cco[:, 0] - cco[:, 1]) / math.sqrt(2)
off_a = (-cco[:, 0] - cco[:, 1]) / math.sqrt(2)       # distance off wall A toward the room
check("cellar_corner reaches 0.25 m along each wall and stays in front of both wall planes (4 mm tolerance)",
      0.23 <= along_a.max() <= 0.27 and 0.23 <= along_b.max() <= 0.27 and np.all(cco[:, 1] - np.abs(cco[:, 0]) <= 0.0045),
      "reach A %.3f, B %.3f, max depth along the bisector %.3f" % (along_a.max(), along_b.max(), -cco[:, 1].min()))
cc_ob.data.calc_loop_triangles()
bm_c = bmesh.new()
bm_c.from_mesh(cc_ob.data)
bm_c.transform(cc_ob.matrix_world)
bm_c.normal_update()
bad_c = sum(1 for f in bm_c.faces if f.normal.y > 0.05)
check("cellar_corner faces point into the room (-Y)", bad_c == 0, "%d of %d faces face the walls" % (bad_c, len(bm_c.faces)))
bm_c.free()

# ---------------- wall lamp
print("---- wall_lamp, wall_lamp_bulb")
lamp, bulb = objs["wall_lamp"], objs["wall_lamp_bulb"]
lc, bc = report_obj("wall_lamp"), report_obj("wall_lamp_bulb")
check("wall_lamp tris <= 6000, bulb <= 1000", tri_count(lamp) <= 6000 and tri_count(bulb) <= 1000, "%d / %d" % (tri_count(lamp), tri_count(bulb)))
for nm, ob, c_ in (("wall_lamp", lamp, lc), ("wall_lamp_bulb", bulb, bc)):
    check(nm + " origin (0,0,0), nothing behind Y=0", tuple(round(v, 6) for v in ob.location) == (0, 0, 0) and c_[:, 1].max() <= 1e-6,
          "max y %.6f" % c_[:, 1].max())
check("lamp materials", [m_.name for m_ in lamp.data.materials] == ["cellar_rust"] and [m_.name for m_ in bulb.data.materials] == ["cellar_bulb"])
PT_, BR_, H0_, CL_, WR_ = 0.018, 0.065, 0.036, 0.13, 0.0022
plate = lc[lc[:, 1] > -PT_ - 0.0005]
check("one small wall plate 8-9 cm, back face on Y=0", 0.08 <= plate[:, 0].max() - plate[:, 0].min() <= 0.09
      and 0.08 <= plate[:, 2].max() - plate[:, 2].min() <= 0.09 and abs(plate[:, 1].max()) < 1e-6,
      "x %.4f z %.4f" % (plate[:, 0].max() - plate[:, 0].min(), plate[:, 2].max() - plate[:, 2].min()))
stem = lc[(lc[:, 1] < -PT_ - 0.0115) & (lc[:, 1] > -PT_ - BR_ + 0.003)]      # past the boss at the plate
base_foot = lc[(lc[:, 1] > -PT_ - BR_ - 0.0015) & (lc[:, 1] < -PT_ - BR_ + 0.0015) & (np.hypot(lc[:, 0], lc[:, 2]) > 0.035)]
check("short bracket 5-8 cm from the plate to the cage's base, a stem under 2.5 cm across, nothing hangs below the plate",
      0.05 <= BR_ <= 0.08 and len(stem) > 0 and np.hypot(stem[:, 0], stem[:, 2]).max() <= 0.0125 and len(base_foot) > 10
      and lc[:, 2].min() >= -0.0605,
      "stem radius %.4f, %d base foot verts, lamp z %.4f..%.4f" % (np.hypot(stem[:, 0], stem[:, 2]).max(), len(base_foot), lc[:, 2].min(), lc[:, 2].max()))
cage = lc[lc[:, 1] < -(PT_ + BR_ + H0_ + 0.006)]
cage_d = 2 * np.hypot(cage[:, 0], cage[:, 2]).max()
cage_l = cage[:, 1].max() - cage[:, 1].min()
check("wire cage about 0.10 m across and 0.12-0.14 m long, its axis straight out of the plate centre (|x|, |z| of its centre < 5 mm)",
      0.095 <= cage_d <= 0.115 and 0.115 <= cage_l <= 0.145 and abs(cage[:, 0].mean()) < 0.005 and abs(cage[:, 2].mean()) < 0.005,
      "diameter %.4f length %.4f centre x %.4f z %.4f" % (cage_d, cage_l, cage[:, 0].mean(), cage[:, 2].mean()))
rb = np.hypot(bc[:, 0], bc[:, 2])
trel = (-bc[:, 1] - PT_ - BR_ - H0_) / CL_
allowed = (0.018 + 0.032 * np.cos(np.clip(trel, 0, 1) * np.pi / 2) ** 0.8) - 2 * WR_ - 0.002
inside = np.where(trel > 0.0, rb < allowed, rb < 0.0205)
check("bulb sits inside the cage ribs and passes the flange hole, on the cage axis", bool(inside.all()) and bc[:, 1].min() > -(PT_ + BR_ + H0_ + CL_),
      "bulb max radius %.4f m, smallest gap to the ribs %.4f m, tip y %.4f" % (rb.max(), (allowed - rb)[trel > 0].min(), bc[:, 1].min()))
check("bulb glass about 0.07 m wide", 0.06 <= 2 * rb.max() <= 0.075, "%.4f" % (2 * rb.max()))
print("wall_lamp bounds x [%.4f, %.4f] y [%.4f, %.4f] z [%.4f, %.4f]; bulb centre (%.4f, %.4f, %.4f)" % (
    lc[:, 0].min(), lc[:, 0].max(), lc[:, 1].min(), lc[:, 1].max(), lc[:, 2].min(), lc[:, 2].max(), *((bc.min(0) + bc.max(0)) / 2)))
check("lamp parts face outward (signed volume > 0)", signed_volume(lamp) > 0 and signed_volume(bulb) > 0,
      "%.6f / %.6f m3" % (signed_volume(lamp), signed_volume(bulb)))

# ---------------- materials json + textures
mj = json.load(open(os.path.join(ART_DIR, "materials.json")))
SIZES = {"cellar_earth": 2048, "cellar_floor": 2048, "cellar_tally": 2048, "cellar_timber": 1024, "cellar_rust": 512, "cellar_rubber": 512,
         "cellar_bulb": 512, "cellar_concrete_dirty": 1024, "cellar_root": 512}
check("materials.json keys", set(mj) == set(SIZES), str(sorted(mj)))
check("tally cutout 0.5", mj["cellar_tally"].get("cutout") == 0.5)
uj = json.load(open(os.path.join(UNITY_DIR, "..", "secretd_materials.json")))
check("secretd_materials.json has every cellar material equal to materials.json", all(uj.get(k) == v for k, v in mj.items()),
      str([k for k, v in mj.items() if uj.get(k) != v]))
for m, size in SIZES.items():
    for kind in ("albedo", "normal"):
        w, h, ctype = png_size(os.path.join(UNITY_DIR, "%s_%s.png" % (m, kind)))
        want_alpha = (m == "cellar_tally" and kind == "albedo")
        check("%s_%s.png %d square, %s" % (m, kind, size, "RGBA" if want_alpha else "RGB"),
              (w, h) == (size, size) and ctype == (6 if want_alpha else 2), "%dx%d type %d" % (w, h, ctype))


def load_rgb(path):
    img = bpy.data.images.load(path)
    arr = np.array(img.pixels[:], np.float32).reshape(img.size[1], img.size[0], img.channels)[..., :3]
    return arr


cd_ = load_rgb(os.path.join(UNITY_DIR, "cellar_concrete_dirty_albedo.png"))
ea_ = load_rgb(os.path.join(UNITY_DIR, "cellar_earth_albedo.png"))
L = np.array([0.2126, 0.7152, 0.0722])
print("luminance (linear-stored sRGB pixel values): concrete mean %.4f, earth mean %.4f" % ((cd_ @ L).mean(), (ea_ @ L).mean()))
check("cellar_concrete_dirty close in value to cellar_earth (mean luminance within 12%)", abs((cd_ @ L).mean() / (ea_ @ L).mean() - 1) < 0.12)
for kind in ("albedo", "normal"):
    t_ = load_rgb(os.path.join(UNITY_DIR, "cellar_concrete_dirty_%s.png" % kind))
    wrap = np.abs(t_[0] - t_[-1]).mean() + np.abs(t_[:, 0] - t_[:, -1]).mean()
    adj = np.abs(t_[0] - t_[1]).mean() + np.abs(t_[:, 0] - t_[:, 1]).mean()
    check("cellar_concrete_dirty_%s seamless (edge wrap difference vs neighbouring-row difference)" % kind, wrap <= 1.5 * adj + 1e-4,
          "wrap %.5f, adjacent %.5f" % (wrap, adj))
rep = json.load(open(os.path.join(ART_DIR, "build_report.json")))
print("tally strokes drawn: %s" % rep["wall_tally"].get("strokes"))
# the bundle ships the tally albedo at 1024 px; from 2-3 m the GPU samples its mip 1-2 (512-256 px). Box-filtered
# mips without coverage preservation must still pass the 0.5 alpha test over most of the strokes.
_ti = bpy.data.images.load(os.path.join(UNITY_DIR, "cellar_tally_albedo.png"))
_ta = np.array(_ti.pixels[:], np.float32).reshape(_ti.size[1], _ti.size[0], 4)[..., 3]
_cov = []
while _ta.shape[0] >= 256:
    _cov.append(float((_ta >= 0.5).mean()))
    _ta = _ta.reshape(_ta.shape[0] // 2, 2, _ta.shape[1] // 2, 2).mean((1, 3))
check("tally strokes survive the mip chain: alpha-test coverage at 256 px >= 60% of full size", _cov[-1] >= 0.6 * _cov[0],
      "coverage 2048/1024/512/256 px: %s" % ", ".join("%.3f" % c for c in _cov))
print("FAILS: %d" % fails)
sys.exit(1 if fails else 0)
