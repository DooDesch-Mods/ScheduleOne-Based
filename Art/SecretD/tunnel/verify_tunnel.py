"""Checks every hard limit of BRIEF.md on tunnel.blend (and the object names/triangles of tunnel.fbx).

Run:  blender -b --factory-startup --python-exit-code 1 --python verify_tunnel.py
Prints one PASS or FAIL line per check; exits 1 when any check fails.
"""
import json
import math
import os
import sys
import traceback

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import tunnel_common as tc   # noqa: E402

import bpy   # noqa: E402
import numpy as np   # noqa: E402
from mathutils import Vector   # noqa: E402
from mathutils.bvhtree import BVHTree   # noqa: E402

RESULTS = []


def check(name, ok, detail=""):
    RESULTS.append((name, bool(ok)))
    print("%s  %s  %s" % ("PASS" if ok else "FAIL", name, detail), flush=True)


def info(name, detail):
    print("INFO  %s  %s" % (name, detail), flush=True)


def mesh_arrays(ob):
    me = ob.data
    co = np.zeros(len(me.vertices) * 3)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    tri = np.zeros(len(me.polygons) * 3, np.int64)
    me.polygons.foreach_get("vertices", tri)
    tri = tri.reshape(-1, 3)
    mi = np.zeros(len(me.polygons), np.int64)
    me.polygons.foreach_get("material_index", mi)
    return co, tri, mi


def face_normals(co, tri):
    n = np.cross(co[tri[:, 1]] - co[tri[:, 0]], co[tri[:, 2]] - co[tri[:, 0]])
    a = np.linalg.norm(n, axis=1)
    return n / np.maximum(a, 1e-15)[:, None], 0.5 * a


def bvh(co, tri):
    return BVHTree.FromPolygons([Vector(v) for v in co], [tuple(int(i) for i in t) for t in tri], all_triangles=True)


def boundary_loops(tri, faces_mask=None):
    t = tri if faces_mask is None else tri[faces_mask]
    e = np.sort(np.concatenate([t[:, [0, 1]], t[:, [1, 2]], t[:, [2, 0]]]), axis=1)
    u, cnt = np.unique(e, axis=0, return_counts=True)
    bnd = u[cnt == 1]
    nonman = int((cnt > 2).sum())
    adj = {}
    for a, b in bnd:
        adj.setdefault(a, []).append(b)
        adj.setdefault(b, []).append(a)
    seen, loops = set(), []
    for v in adj:
        if v in seen:
            continue
        stack, comp = [v], []
        while stack:
            x = stack.pop()
            if x in seen:
                continue
            seen.add(x)
            comp.append(x)
            stack.extend(adj[x])
        loops.append(comp)
    return loops, nonman


def components(tri, nv):
    parent = np.arange(nv)

    def find(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]
            x = parent[x]
        return x
    for a, b, c in tri:
        ra, rb, rc = find(a), find(b), find(c)
        parent[rb] = ra
        parent[find(rc)] = ra
    roots = np.array([find(t[0]) for t in tri])
    return roots


def is_lip(co):
    """Lip vertices: in front of the wall face and outside the 4 cm-inset hole box, or forward of the tube start."""
    inside_box = (np.abs(co[:, 1]) <= 0.76) & (co[:, 2] >= 0.04) & (co[:, 2] <= 2.16)
    return (co[:, 0] <= 1e-4) & ((co[:, 0] < -0.0205) | ~inside_box)


def fib_sphere(n):
    i = np.arange(n) + 0.5
    phi = np.arccos(1 - 2 * i / n)
    th = math.pi * (1 + 5 ** 0.5) * i
    return np.stack([np.cos(th) * np.sin(phi), np.sin(th) * np.sin(phi), np.cos(phi)], 1)


def ray_fan(co, tri, caps, samples, n_rays=2048):
    """Every ray from every sample must first hit the tube's front side or an end cap."""
    nrm, _ = face_normals(co, tri)
    allco = np.vstack([co] + [c[0] for c in caps])
    alltri = [tri]
    off = len(co)
    cap_face0 = len(tri)
    for cco, ctri in caps:
        alltri.append(ctri + off)
        off += len(cco)
    alltri = np.vstack(alltri)
    tree = bvh(allco, alltri)
    dirs = fib_sphere(n_rays)
    bad = []
    for p in samples:
        o = Vector(p)
        for d in dirs:
            loc, n, idx, dist = tree.ray_cast(o, Vector(d), 100.0)
            if idx is None:
                bad.append((tuple(np.round(p, 2)), "miss", tuple(np.round(d, 2))))
                continue
            if idx >= cap_face0:
                continue
            if float(np.dot(nrm[idx], d)) >= 0:
                bad.append((tuple(np.round(p, 2)), "back", tuple(np.round(d, 2))))
    return bad


def main():
    art = tc.ART_DIR
    bpy.ops.wm.open_mainfile(filepath=os.path.join(art, "tunnel.blend"))
    with open(os.path.join(art, "route.json")) as f:
        RJ = json.load(f)
    route = tc.Route()
    obs = {o.name: o for o in bpy.data.objects}
    expect = ["tunnel_alcove", "tunnel_gallery", "tunnel_end_brick", "tunnel_breach", "tunnel_timbers", "tunnel_cable",
              "tunnel_bulb_1", "tunnel_bulb_2", "tunnel_bulb_3", "tunnel_bulb_4", "tunnel_bulb_5", "tunnel_alcove_col",
              "tunnel_gallery_col", "tunnel_breach_col", "tunnel_marker_o", "tunnel_marker_f"]
    missing = [n for n in expect if n not in obs]
    extra = [n for n in obs if n not in expect]
    check("objects named exactly as in the brief", not missing and not extra, "missing %s extra %s" % (missing, extra))
    bad_tf = [n for n in expect if n in obs and (tuple(obs[n].location) != (0, 0, 0) or tuple(obs[n].rotation_euler) != (0, 0, 0)
                                                  or tuple(obs[n].scale) != (1, 1, 1))]
    check("all origins at O, transforms applied", not bad_tf, str(bad_tf))
    A = {n: mesh_arrays(obs[n]) for n in expect if n in obs}

    budgets = {"tunnel_alcove": 8000, "tunnel_gallery": 45000, "tunnel_end_brick": 4000, "tunnel_breach": 6000,
               "tunnel_timbers": 10000, "tunnel_cable": 3000, "tunnel_alcove_col": 4000, "tunnel_gallery_col": 4000,
               "tunnel_breach_col": 500}
    for i in range(1, 6):
        budgets["tunnel_bulb_%d" % i] = 200
    for n, lim in budgets.items():
        check("tris %s <= %d" % (n, lim), len(A[n][1]) <= lim, "%d" % len(A[n][1]))
    for n in ("tunnel_marker_o", "tunnel_marker_f"):
        co, tri, _ = A[n]
        c = (co.max(0) + co.min(0)) / 2
        want = np.array([0, 0, 0.0]) if n.endswith("_o") else np.array([tc.X_F, tc.Y_E, tc.Z_E])
        ok = len(tri) == 12 and np.allclose(co.max(0) - co.min(0), 0.04, atol=1e-5) and np.allclose(c, want, atol=1e-5)
        check("%s: 4 cm cube, 12 tris, centred on %s" % (n, want.tolist()), ok, "centre %s tris %d" % (np.round(c, 4).tolist(), len(tri)))
    mat_expect = {"tunnel_alcove": ["tunnel_earth", "tunnel_floor", "tunnel_metal"], "tunnel_gallery": ["tunnel_earth", "tunnel_floor"],
                  "tunnel_end_brick": ["tunnel_brick", "tunnel_earth"], "tunnel_breach": ["tunnel_brick", "tunnel_earth"],
                  "tunnel_timbers": ["tunnel_timber"], "tunnel_cable": ["tunnel_cable", "tunnel_metal"],
                  "tunnel_marker_o": ["tunnel_earth"], "tunnel_marker_f": ["tunnel_earth"]}
    for i in range(1, 6):
        mat_expect["tunnel_bulb_%d" % i] = ["tunnel_bulb"]
    bad_m = {n: [m.name for m in obs[n].data.materials] for n, w in mat_expect.items() if [m.name for m in obs[n].data.materials] != w}
    check("material names per object", not bad_m, str(bad_m))
    mj = json.load(open(os.path.join(art, "materials.json")))
    want7 = {"tunnel_earth", "tunnel_floor", "tunnel_timber", "tunnel_brick", "tunnel_metal", "tunnel_cable", "tunnel_bulb"}
    check("materials.json has the seven entries, bulb emission [1,0.78,0.5]x0.6", set(mj) == want7 and
          np.allclose(mj["tunnel_bulb"]["emission"], [0.6, 0.468, 0.3]), str(sorted(mj)))
    ud = tc.UNITY_DIR
    pngs = sorted(f for f in os.listdir(ud) if f.endswith(".png"))
    want_png = ["tunnel_brick_albedo.png", "tunnel_brick_normal.png", "tunnel_bulb_albedo.png", "tunnel_cable_albedo.png",
                "tunnel_cable_normal.png", "tunnel_metal_albedo.png", "tunnel_metal_normal.png"]
    check("exported textures: brick/metal/cable/bulb only, no earth/floor/timber", pngs == want_png, str(pngs))

    # ---- FBX content
    fbx = os.path.join(ud, "tunnel.fbx")
    bpy.ops.object.select_all(action="DESELECT")
    before = set(bpy.data.objects.keys())
    bpy.ops.import_scene.fbx(filepath=fbx)
    imported = [o for o in bpy.data.objects if o.name not in before]
    names = sorted(o.name for o in imported)
    tri_ok = all(len(o.data.polygons) == len(A[o.name.split(".")[0]][1]) for o in imported if o.type == "MESH")
    check("FBX holds the 16 objects with the same triangle counts", sorted(n.split(".")[0] for n in names) == sorted(expect) and tri_ok,
          "%d objects" % len(imported))
    for o in imported:
        bpy.data.objects.remove(o, do_unlink=True)

    # ---- tube extents
    tubes = ["tunnel_alcove", "tunnel_gallery"]
    inner_objs = tubes + ["tunnel_timbers", "tunnel_cable", "tunnel_end_brick"] + ["tunnel_bulb_%d" % i for i in range(1, 6)]
    xmin, xmax = 1e9, -1e9
    for n in inner_objs:
        co = A[n][0]
        sel = ~is_lip(co) if n in tubes else np.ones(len(co), bool)
        xmin, xmax = min(xmin, co[sel, 0].min()), max(xmax, co[sel, 0].max())
    check("everything but the lip within X -0.07..14.60", xmin >= -0.07 - 1e-6 and xmax <= 14.60 + 1e-6, "X %.4f..%.4f" % (xmin, xmax))
    zmax = -1e9
    for n in inner_objs:
        co = A[n][0]
        sel = (co[:, 0] >= 0) & (co[:, 0] <= 1.6)
        if n in tubes:
            sel &= ~is_lip(co)
        if sel.any():
            zmax = max(zmax, co[sel, 2].max())
    check("X 0..1.6: surface at or below Z 2.20", zmax <= 2.20 + 1e-6, "max Z %.4f" % zmax)

    co, tri, mi = A["tunnel_gallery"]
    gtree = bvh(co, tri)
    me = obs["tunnel_gallery"].data
    vn = np.zeros(len(me.vertices) * 3)
    me.vertices.foreach_get("normal", vn)
    vn = vn.reshape(-1, 3)
    ceil = (vn[:, 2] < -0.3) & (co[:, 0] > 1.6)
    worst = 0.0
    for v in co[ceil]:
        loc, n, idx, d = gtree.ray_cast(Vector((v[0], v[1], v[2] - 0.001)), Vector((0, 0, -1)), 5.0)
        if loc is not None:
            worst = max(worst, d + 0.001)
    check("X > 1.6: ceiling at most 2.25 above the floor beneath", worst <= 2.25, "max %.4f over %d ceiling vertices" % (worst, int(ceil.sum())))

    for n in tubes:
        co_, tri_, _ = A[n]
        sel = (co_[:, 0] >= -0.07) & (co_[:, 0] <= 0.30) & ~is_lip(co_)
        p = co_[sel]
        m = min(0.80 - np.abs(p[:, 1]).max(), p[:, 2].min() - 0.0, 2.20 - p[:, 2].max())
        check("%s: X -0.07..0.30 inner face >= 4 cm inside the hole" % n, m >= 0.04 - 1e-6, "min margin %.4f m" % m)
        lip = is_lip(co_)
        lp = co_[lip]
        check("%s: lip within X -0.07..0" % n, lp[:, 0].min() >= -0.07 - 1e-6 and lp[:, 0].max() <= 1e-4,
              "X %.4f..%.4f" % (lp[:, 0].min(), lp[:, 0].max()))
        loops, nonman = boundary_loops(tri_)
        outer = [l for l in loops if np.all(co_[l, 0] > -1e-4) and np.all(co_[l, 0] < 1e-4)]
        ok_cover = False
        detail = "no outer loop at X 0"
        if outer:
            ol = co_[outer[0]]
            dy = np.maximum(np.abs(ol[:, 1]) - 0.80, 0)
            dz = np.maximum(np.maximum(-ol[:, 2], ol[:, 2] - 2.20), 0)
            d = np.hypot(dy, dz)
            ok_cover = d.min() >= 0.05
            detail = "outer edge %.4f m beyond the hole outline (min), loop of %d vertices" % (d.min(), len(ol))
        check("%s: lip covers the hole edge all round by >= 5 cm" % n, ok_cover, detail)
        nrm, _ = face_normals(co_, tri_)
        lipf = lip[tri_].all(axis=1)
        check("%s: lip faces look into the cellar/tube (back faces the wall)" % n, (nrm[lipf, 0] < 0.5).all(),
              "max n.x %.3f" % nrm[lipf, 0].max())
    w0, w1 = RJ["info"]["tunnel_gallery"]["lip_width_min"], RJ["info"]["tunnel_gallery"]["lip_width_max"]
    # side widths: tube face 4.2 cm inside + 5.1 cm overlap; the four corners need more (see report)
    co_a = A["tunnel_gallery"][0]
    lipv = co_a[is_lip(co_a)]
    side = lipv[(np.abs(lipv[:, 2] - 1.1) < 0.6)]
    side_w = np.abs(side[:, 1]).max() - (0.80 - 0.042)
    check("lip 6..10 cm wide on its straight sides", 0.06 <= side_w <= 0.10, "side width %.4f m" % side_w)
    info("lip width", "radial width %.3f..%.3f m (the corners exceed 10 cm: 4 cm inset + 5 cm overlap at a square corner need >= 10.7 cm)" % (w0, w1))

    # ---- end at F
    endv = co[np.abs(co[:, 0] - 14.58) < 1e-4]
    check("gallery ends flush at X 14.58", abs(co[:, 0].max() - 14.58) < 1e-4 and len(endv) > 20, "max X %.5f, %d end vertices" % (co[:, 0].max(), len(endv)))
    ok = endv[:, 1].min() >= 5.55 and endv[:, 1].max() <= 7.35 and endv[:, 2].min() >= -5.10 - 1e-6 and endv[:, 2].max() <= -2.85
    check("section at F inside Y 5.55..7.35, Z -5.10..-2.85", ok, "Y %.3f..%.3f Z %.4f..%.4f" % (endv[:, 1].min(), endv[:, 1].max(), endv[:, 2].min(), endv[:, 2].max()))

    # ---- single surface, closed tube, normals
    for n, want_loops in (("tunnel_gallery", 2), ("tunnel_alcove", 1)):
        co_, tri_, _ = A[n]
        roots = components(tri_, len(co_))
        main_root = np.bincount(roots).argmax()
        loops, nonman = boundary_loops(tri_, roots == main_root)
        check("%s: shell is one surface, %d open edge loop(s), no non-manifold edges" % (n, want_loops),
              len(loops) == want_loops and nonman == 0, "loops %d non-manifold %d" % (len(loops), nonman))
    loops, _ = boundary_loops(tri)
    endloop = [l for l in loops if np.all(np.abs(co[l, 0] - 14.58) < 1e-4)][0]
    ring = co[endloop]
    order = np.argsort(np.arctan2(ring[:, 2] + 4.0, ring[:, 1] - 6.45))
    ring = ring[order]
    cen = ring.mean(0)
    cap_f = (np.vstack([ring, cen]), np.array([[i, (i + 1) % len(ring), len(ring)] for i in range(len(ring))]))
    big = 50.0
    cap_c = (np.array([[-0.0705, -big, -big], [-0.0705, big, -big], [-0.0705, big, big], [-0.0705, -big, big]]), np.array([[0, 1, 2], [0, 2, 3]]))
    s_samples = np.arange(0.0, route.s_F, 0.5)
    pts = []
    for s in s_samples:
        c = route.centre(np.array([s]))[0]
        x = float(route.x_of(np.array([s]))[0])
        pts.append([x if s > 0 else tc.X_A + 0.001, c[1], float(route.floor_z(np.array([s]), 0.0)[0]) + 1.6])
    pts = np.array(pts)
    bad = ray_fan(co, tri, [cap_f, cap_c], pts, 2048)
    check("gallery closed: 2048-ray fans every 0.5 m at eye height leave only through F or the cellar", not bad,
          "%d samples x 2048 rays, %d bad %s" % (len(pts), len(bad), bad[:3]))
    co_a, tri_a, _ = A["tunnel_alcove"]
    pts_a = pts[pts[:, 0] < 1.30]
    bad_a = ray_fan(co_a, tri_a, [cap_c], pts_a, 2048)
    check("alcove closed: ray fans leave only toward the cellar", not bad_a, "%d samples, %d bad %s" % (len(pts_a), len(bad_a), bad_a[:3]))

    # normals: the side a face's normal points to must be the inside. From 1 cm in front of every face a vertical ray
    # must meet the tube from its front side (inside a closed tube every vertical ray ends on a front face).
    def normals_inward(co_, tri_, xlo, xhi):
        nrm_, _ = face_normals(co_, tri_)
        fc_ = co_[tri_].mean(1)
        sel_ = np.where((fc_[:, 0] > xlo) & (fc_[:, 0] < xhi))[0]
        tree_ = bvh(co_, tri_)
        bad_ = []
        for fi in sel_:
            p = fc_[fi] + nrm_[fi] * 0.01
            ok_ = False
            for dz in (1.0, -1.0):
                loc, nn, idx, d = tree_.ray_cast(Vector(p), Vector((0, 0, dz)), 6.0)
                if idx is not None and nrm_[idx][2] * dz < 0:
                    ok_ = True
                    break
            if not ok_:
                bad_.append(np.round(fc_[fi], 3).tolist())
        return bad_, len(sel_)
    bad_n, n_sel = normals_inward(co, tri, 0.35, 14.5)
    check("gallery normals face into the tube", not bad_n, "%d of %d faces point out %s" % (len(bad_n), n_sel, bad_n[:4]))
    bad_n, n_sel = normals_inward(A["tunnel_alcove"][0], A["tunnel_alcove"][1], 0.35, 1.30)
    check("alcove normals face into the tube", not bad_n, "%d of %d faces point out %s" % (len(bad_n), n_sel, bad_n[:4]))
    for n in expect:
        co_, tri_, _ = A[n]
        key = np.sort(np.round(co_[tri_], 5).reshape(len(tri_), -1).reshape(len(tri_), 3, 3).tolist(), axis=1).reshape(len(tri_), -1)
        u = np.unique(key, axis=0)
        _, ar = face_normals(co_, tri_)
        if len(u) != len(tri_) or ar.min() < 1e-9:
            check("%s: no duplicate or degenerate faces" % n, False, "dupes %d min area %.2e" % (len(tri_) - len(u), ar.min()))
    check("no duplicate or degenerate faces in any object", all(r[1] for r in RESULTS if "duplicate" in r[0]), "")

    # ---- route and stair
    check("plan bends: radius >= 3 m", route.min_radius >= 3.0, "min radius %.3f m" % route.min_radius)
    info("route", "passes C at %.3f m and D at %.3f m (closest approach)" % (route.dist_C, route.dist_D))
    s_dense = np.linspace(0, route.s_F, 4000)
    check("path wander <= 5 cm", np.abs(route.wander(s_dense)).max() <= 0.05, "max %.4f m" % np.abs(route.wander(s_dense)).max())
    check("hand-dug relief <= 4 cm inward", RJ["info"]["tunnel_gallery"]["relief_max"] <= 0.04 + 1e-9 and RJ["info"]["tunnel_alcove"]["relief_max"] <= 0.04 + 1e-9,
          "gallery %.4f alcove %.4f" % (RJ["info"]["tunnel_gallery"]["relief_max"], RJ["info"]["tunnel_alcove"]["relief_max"]))
    r0 = np.array(RJ["riser_s0"])
    T = np.diff(r0)
    check("30 risers of 0.17 m between B and E, equal treads", len(r0) == 30 and np.ptp(T) < 1e-9 and abs(r0[0] - route.s_B) < 1e-9
          and abs(r0[-1] + tc.D_RISER - route.s_E) < 1e-6, "tread %.4f m along the path" % T.mean())
    levels, flat_bad, clear_min = [], [], 9.0
    for k in range(31):
        if k == 0:
            a, b = 0.95, route.s_B - 0.03
        elif k < 30:
            a, b = r0[k - 1] + tc.D_RISER + 0.02, r0[k] - 0.02
        else:
            a, b = route.s_E + 0.03, route.s_F - 0.05
        zs = []
        for s in np.linspace(a, b, 6):
            c = route.centre(np.array([s]))[0]
            lat = route.lateral(np.array([s]))[0]
            for w in np.linspace(-0.55, 0.55, 7):
                p = Vector((c[0] + w * lat[0], c[1] + w * lat[1], -tc.RISER * k + 0.5))
                loc, nn, idx, d = gtree.ray_cast(p, Vector((0, 0, -1)), 1.0)
                if loc is not None:
                    zs.append(loc.z)
        zs = np.array(zs)
        levels.append(float(np.median(zs)))
        if np.ptp(zs) > 0.01:
            flat_bad.append((k, round(float(np.ptp(zs)), 4)))
        # clear height above the tread's front edge (walk line) and above flat floor
        fronts = [b + 0.02] if 0 <= k < 30 else list(np.linspace(a, b, 5))
        if k == 0:
            fronts = list(np.linspace(0.05, route.s_B - 0.002, 8))
        for s in fronts:
            c = route.centre(np.array([s]))[0]
            fl = float(route.floor_z(np.array([s - 0.001]), 0.0, dips=False)[0])
            loc, nn, idx, d = gtree.ray_cast(Vector((c[0], c[1], fl + 0.05)), Vector((0, 0, 1)), 4.0)
            if loc is not None:
                clear_min = min(clear_min, loc.z - fl)
    steps = -np.diff(levels)
    check("31 floor levels 0.17 apart (30 risers)", np.allclose(steps, 0.17, atol=0.006), "steps %.4f..%.4f" % (steps.min(), steps.max()))
    check("every tread level within 1 cm", not flat_bad, "%s" % flat_bad[:5])
    check("clear height >= 2.10 above every tread front edge and flat floor", clear_min >= 2.10, "min %.4f m" % clear_min)

    # ---- brick faces
    co_b, tri_b, mi_b = A["tunnel_end_brick"]
    bv = co_b[np.unique(tri_b[mi_b == 0])]
    check("end brick: bricks with their front at X 14.55, mortar recessed", abs(bv[:, 0].min() - 14.55) < 0.0025 and bv[:, 0].max() <= 14.5625,
          "brick X %.4f..%.4f" % (bv[:, 0].min(), bv[:, 0].max()))
    ev = co_b[np.unique(tri_b[mi_b == 1])]
    check("end brick: earth crust starts >= 5 cm before the face (X <= 14.50)", ev[:, 0].min() <= 14.50 + 1e-6, "crust X %.4f..%.4f" % (ev[:, 0].min(), ev[:, 0].max()))
    co_r, tri_r, mi_r = A["tunnel_breach"]
    rtree = bvh(co_r, tri_r)
    hole = tc.BREACH_HOLE
    blocked = []
    for y in np.linspace(hole["y0"] + 0.035, hole["y1"] - 0.035, 12):
        for z in np.linspace(hole["z0"] + 0.03, hole["z1"] - 0.02, 14):
            loc, nn, idx, d = rtree.ray_cast(Vector((14.555, y, z)), Vector((1, 0, 0)), 0.17)
            if loc is not None:
                blocked.append((round(y, 2), round(z, 2)))
    check("breach: hole Y 5.75..7.15 Z -5.10..-3.20 open through the brick depth", not blocked, "%d blocked rays %s" % (len(blocked), blocked[:4]))
    slab = co_r[(co_r[:, 0] >= 14.575) & (co_r[:, 0] <= 14.705)]
    bvb = co_r[np.unique(tri_r[mi_r == 0])]
    bvb = bvb[(bvb[:, 0] > 14.5) & (bvb[:, 0] < 14.72)]
    check("breach: brick depth X 14.58..14.70", abs(bvb[:, 0].min() - 14.58) < 0.003 and abs(bvb[:, 0].max() - 14.70) < 1e-4,
          "brick X %.4f..%.4f" % (bvb[:, 0].min(), bvb[:, 0].max()))
    roots = components(tri_r, len(co_r))
    loose = []
    for rt in np.unique(roots):
        f = roots == rt
        v = co_r[np.unique(tri_r[f])]
        if v[:, 0].min() > 14.72:
            loose.append(v)
    ok = 8 <= len(loose) <= 12 and all(v[:, 0].min() >= 14.75 and v[:, 0].max() <= 15.7 and v[:, 1].min() >= 5.7 and v[:, 1].max() <= 7.1
                                       and abs(v[:, 2].min() - tc.Z_E) < 1e-4 for v in loose)
    check("breach: 8-12 loose bricks on the sewer floor in X 14.75..15.7, Y 5.7..7.1, resting on Z -5.10", ok, "%d bricks" % len(loose))
    pile = co_r[(co_r[:, 0] < 14.5) & (co_r[:, 2] < -4.8)]
    check("breach: rubble pile on the tunnel floor within X 13.9..14.58", pile[:, 0].min() >= 13.9 - 1e-6, "pile X from %.3f, top %.3f m" % (pile[:, 0].min(), RJ["info"]["tunnel_breach"]["pile_top"]))
    lad = tc.LADDER_KEEP
    hits = 0
    for n in expect:
        c_ = A[n][0]
        hits += int(((c_[:, 0] > lad["x0"]) & (c_[:, 0] < lad["x1"]) & (c_[:, 1] > lad["y0"]) & (c_[:, 1] < lad["y1"])).sum())
    check("ladder zone X 15.85..16.35, Y 7.15..7.85 empty", hits == 0, "%d vertices" % hits)
    co_c, tri_c, _ = A["tunnel_breach_col"]
    ctree = bvh(co_c, tri_c)
    loc, nn, idx, d = ctree.ray_cast(Vector((14.5, 6.45, -4.2)), Vector((1, 0, 0)), 1.0)
    loc2, nn2, idx2, d2 = ctree.ray_cast(Vector((14.5, 6.45, -3.0)), Vector((1, 0, 0)), 1.0)
    check("breach collision: hole open, wall above closed", loc is None and loc2 is not None, "")

    # ---- timbers
    st = np.array(RJ["stations"])
    sp = np.diff(st)
    check("timber sets every 1.8..2.2 m along B..F", (sp >= 1.8).all() and (sp <= 2.2).all() and st[0] > route.s_B and st[-1] < route.s_F,
          "spacing %s" % np.round(sp, 3).tolist())
    tinfo = RJ["info"]["tunnel_timbers"]
    feet, wall_d, inner_w, caps = [], [], [], []
    for ti in tinfo:
        s = ti["s"]
        c = route.centre(np.array([s]))[0]
        lat = route.lateral(np.array([s]))[0]
        for p in ti["posts"]:
            w = p["w"]
            wi = abs(w) - tc_half()
            inner_w.append(wi)
            pc = (c[0] + w * lat[0], c[1] + w * lat[1])
            loc, nn, idx, d = gtree.ray_cast(Vector((pc[0], pc[1], p["z_bot"] + 0.5)), Vector((0, 0, -1)), 1.0)
            feet.append((loc.z - p["z_bot"]) if loc is not None else -1)
            sg = 1 if w > 0 else -1
            for hh in (0.3, 1.0, 1.6):
                o = (c[0] + sg * wi * lat[0], c[1] + sg * wi * lat[1], ti["floor_walk"] + hh)
                loc, nn, idx, d = gtree.ray_cast(Vector(o), Vector((sg * lat[0], sg * lat[1], 0)), 1.0)
                wall_d.append(d if loc is not None else 9)
        for w in (-0.25, 0.0, 0.25):
            o = Vector((c[0] + w * lat[0], c[1] + w * lat[1], ti["cap_top"] - 0.15))
            loc, nn, idx, d = gtree.ray_cast(o, Vector((0, 0, 1)), 1.0)
            caps.append(ti["cap_top"] - loc.z if loc is not None else -1)
    check("posts set >= 1.5 cm into the floor", min(feet) >= 0.015, "min %.4f m" % min(feet))
    check("posts within 12 cm of the wall (inner face to wall)", max(wall_d) <= 0.12, "max %.4f m" % max(wall_d))
    check("posts off the walking line (inner face >= 0.55 m from the axis)", min(inner_w) >= 0.55, "min %.3f m" % min(inner_w))
    check("cap beams set >= 1.5 cm into the ceiling", min(caps) >= 0.015, "min %.4f m" % min(caps))
    info("cap underside", "min %.3f m above the walk-line floor" % min(ti["cap_bottom"] - ti["floor_walk"] for ti in tinfo))

    # ---- cable and bulbs inside the tube
    def signed_inside(pts_):
        out = []
        for p in pts_:
            loc, nn, idx, d = gtree.find_nearest(Vector(p))
            out.append(np.dot(np.array(p) - np.array(loc), np.array(nn)) if loc is not None else -1)
        return np.array(out)
    cp = np.array(RJ["cable_points"])
    sel = (cp[:, 0] > 0.05) & (np.linalg.norm(cp - cp[-1], axis=1) > 0.15)
    sd = signed_inside(cp[sel])
    check("cable inside the tube (>= 4 mm clear of the earth) from A to F", (sd >= 0.004 + tc_cable()).all(), "min centre clearance %.4f m at %s" % (sd.min(), np.round(cp[sel][np.argsort(sd)[:4]], 3).tolist()))
    bulbs_ok = True
    for i in range(1, 6):
        c_ = A["tunnel_bulb_%d" % i][0]
        sd = signed_inside(c_[::6])
        bulbs_ok &= bool((sd > 0.01).all())
    check("5 bulbs hang inside the tube", bulbs_ok, "")

    # ---- UVs in metres
    for n in ("tunnel_gallery", "tunnel_alcove", "tunnel_timbers"):
        me = obs[n].data
        uv = np.zeros(len(me.loops) * 2)
        me.uv_layers["UVMap"].data.foreach_get("uv", uv)
        uv = uv.reshape(-1, 3, 2)
        co_, tri_, mi_ = A[n]
        _, a3 = face_normals(co_, tri_)
        a2 = 0.5 * np.abs(np.cross(uv[:, 1] - uv[:, 0], uv[:, 2] - uv[:, 0]))
        m = (a3 > 1e-6) & (mi_ < 2)
        ratio = np.sqrt(a2[m] / a3[m])
        p5, p50, p95 = np.percentile(ratio, [5, 50, 95])
        check("%s: UVs in metres, no visible stretching (UV/3D scale 5-95%% in 0.8..1.25)" % n, 0.95 <= p50 <= 1.05 and p5 >= 0.8 and p95 <= 1.25,
              "scale p5 %.3f median %.3f p95 %.3f" % (p5, p50, p95))

    n_fail = sum(1 for r in RESULTS if not r[1])
    print("VERIFY %s: %d checks, %d failed" % ("PASS" if n_fail == 0 else "FAIL", len(RESULTS), n_fail), flush=True)
    return n_fail


def tc_half():
    return 0.055


def tc_cable():
    return 0.004


try:
    fails = main()
except Exception:
    traceback.print_exc()
    print("VERIFY FAIL: exception", flush=True)
    sys.exit(1)
sys.exit(1 if fails else 0)
