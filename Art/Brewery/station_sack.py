"""The open burlap sack of black rye in the shrine: cloth that Blender's cloth simulation lets sink onto a heap of grain.

The sack's origin is the middle of its foot; its front is -x, where the year is printed. Its cloth carries its own woven
coordinates (metres around, metres along) in "grain", so the threads follow every fold.
"""
import math
import random

import bmesh
import bpy
from mathutils import Vector

from kit import Model

DEEP, WIDE = .88, 1.12          # how the round sack is pressed: along x and along z
ROUND = .132                    # the radius its woven coordinates count with
AROUND, ALONG = 112, 72
# The print: its middle around the sack (turns) and along the cloth (metres from the middle of the foot), width, height.
PRINT = (.5, .232, .170, .113)
# The grain inside: radius and height from the foot to the top.
BODY = [(0, .004), (.104, .004), (.132, .014), (.147, .045), (.146, .085), (.134, .130), (.119, .170), (.108, .200), (.098, .218), (.060, .229), (0, .233)]
# The cloth before it falls: foot, belly, neck, the rim, and the cuff that is turned down outside.
CLOTH = [(0, .001), (.106, .001), (.137, .010), (.154, .045), (.154, .087), (.143, .133), (.128, .174), (.117, .205), (.113, .230), (.116, .252), (.124, .261), (.133, .256), (.138, .240), (.143, .222), (.148, .203)]
RIM = 10                        # the point of CLOTH that is the rim


def spread(profile, count):
    """The profile's points at even steps, each with its length along the cloth; and the step of the rim."""
    fine = []
    for i in range(len(profile) - 1):
        p = [Vector(profile[min(max(j, 0), len(profile) - 1)]) for j in (i - 1, i, i + 1, i + 2)]
        for k in range(12):
            t = k / 12
            q = .5 * ((2 * p[1]) + (p[2] - p[0]) * t + (2 * p[0] - 5 * p[1] + 4 * p[2] - p[3]) * t * t + (3 * p[1] - p[0] - 3 * p[2] + p[3]) * t ** 3)
            fine.append((max(q.x, 0), q.y))
    fine.append(profile[-1])
    length = [0]
    for a, b in zip(fine, fine[1:]):
        length.append(length[-1] + math.dist(a, b))
    out, j = [], 0
    for i in range(count + 1):
        want = length[-1] * i / count
        while j < len(fine) - 2 and length[j + 1] < want:
            j += 1
        t = (want - length[j]) / max(length[j + 1] - length[j], 1e-9)
        out.append((fine[j][0] + (fine[j + 1][0] - fine[j][0]) * t, fine[j][1] + (fine[j + 1][1] - fine[j][1]) * t, want))
    return out, round(length[RIM * 12] / length[-1] * count)


def bumps(r, waves):
    """A slow wander around the sack."""
    parts = [(r.uniform(0, 6.28), r.uniform(.5, 1) / math.sqrt(n), n) for n in waves]
    return lambda a: sum(math.sin(a * n + p) * s for p, s, n in parts)


def ears(a, y):
    """The two lower corners of the flat bag, pushed out by the grain."""
    near = min(abs(math.remainder(a - s * math.pi / 2, 2 * math.pi)) for s in (-1, 1))
    return .020 * math.exp(-(near / .26) ** 2) * max(0, 1 - y / .055)


def lathe(rings, closed_top):
    """Vertices in the game's space (x, y, z) and faces; the first ring is one point, and so is the last with closed_top."""
    verts, faces = [], []
    index = []
    for i, ring in enumerate(rings):
        if i == 0 or closed_top and i == len(rings) - 1:
            index.append([len(verts)] * AROUND)
            verts.append(ring[0])
        else:
            index.append(list(range(len(verts), len(verts) + AROUND)))
            verts += ring
    for low, high in zip(index, index[1:]):
        for k in range(AROUND):
            n = (k + 1) % AROUND
            faces.append([v for j, v in enumerate((low[k], high[k], high[n], low[n])) if v not in (low[k], high[k], high[n], low[n])[:j]])
    return verts, faces, index


def mesh_of(name, verts, faces):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata([(x, z, y) for x, y, z in verts], [], faces)
    mesh.update()
    ob = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def keep(m, ob, kind, tone, grain=None):
    """Makes a finished mesh one of the model's pieces."""
    mesh = ob.data
    if grain is None:
        shift = Vector((m.r.uniform(0, 9), m.r.uniform(0, 9), m.r.uniform(0, 9)))
        grain = [v.co + shift for v in mesh.vertices]
    if "grain" not in mesh.attributes:
        mesh.attributes.new("grain", "FLOAT_VECTOR", "POINT").data.foreach_set("vector", [c for g in grain for c in g])
    values = tone if isinstance(tone, list) else [tone] * len(mesh.vertices)
    mesh.attributes.new("tone", "FLOAT", "POINT").data.foreach_set("value", values)
    for p in mesh.polygons:
        p.use_smooth = True
    ob["kind"] = kind
    m.pieces.append(ob)


def collide(ob, thick):
    ob.modifiers.new("hit", "COLLISION")
    ob.collision.thickness_outer = thick
    ob.collision.cloth_friction = 14
    ob.collision.use_culling = False


def fallen(m):
    """The cloth after the fall: its object, the vertex of (step along, step around), and the rim's step."""
    r = random.Random(1971)
    sag, lean = bumps(r, (2, 3, 5)), bumps(r, (1, 2))
    rings = []
    for radius, y in BODY:
        rings.append([Vector((math.cos(a) * (radius + .0065 * sag(a + y * 9) + ears(a, y)) * DEEP + .10 * y * y, y * (1 + .02 * lean(a)), math.sin(a) * (radius + .0065 * sag(a + y * 9) + ears(a, y)) * WIDE)) if radius else Vector((.10 * y * y, y, 0))
                      for a in (2 * math.pi * k / AROUND for k in range(AROUND))])
    heap = mesh_of("grain body", *lathe(rings, True)[:2])
    collide(heap, .0015)
    floor = mesh_of("floor body", [(-1, 0, -1), (1, 0, -1), (1, 0, 1), (-1, 0, 1)], [(0, 1, 2, 3)])
    collide(floor, .0010)
    steps, rim = spread(CLOTH, ALONG)
    droop, pleat = bumps(r, (2, 3, 4, 7)), bumps(r, (9, 13, 17))
    rings, grain = [], []
    for i, (radius, y, along) in enumerate(steps):
        cuff = max(0, i - rim) / (ALONG - rim)
        high = min(1, max(0, (y - .15) / .10))
        ring = []
        for k in range(AROUND):
            a = 2 * math.pi * k / AROUND
            out = radius + (ears(a, y) + .0050 * sag(a + y * 9) + .0026 * pleat(a + y * 2) * (.35 + high) if radius else 0) + .004 * cuff * droop(a * 1.0 + 1)
            ring.append(Vector((math.cos(a) * out * DEEP + .10 * y * y, y + .0150 * high * droop(a) - .012 * cuff * droop(a + 2), math.sin(a) * out * WIDE)))
            if i or k == 0:
                grain.append((ROUND * a, along, 0))
        rings.append(ring)
    verts, faces, index = lathe(rings, False)
    cloth = mesh_of("sack cloth", verts, faces)
    cloth.data.attributes.new("grain", "FLOAT_VECTOR", "POINT").data.foreach_set("vector", [c for g in grain for c in g])
    pins = cloth.vertex_groups.new(name="pin")
    pins.add([v for i in (rim - 1, rim, rim + 1) for v in index[i]], 1.0, "REPLACE")
    pins.add([v for i in (rim - 3, rim - 2, rim + 2, rim + 3) for v in index[i]], .25, "REPLACE")
    s = cloth.modifiers.new("cloth", "CLOTH")
    c = s.settings
    c.quality, c.mass, c.air_damping = 14, .35, 2.0
    c.tension_stiffness = c.compression_stiffness = 22
    c.shear_stiffness, c.bending_stiffness = 6, .35
    c.vertex_group_mass, c.pin_stiffness = "pin", 1.0
    # More cloth than the grain needs: it falls into folds.
    c.shrink_min = -.050
    hit = s.collision_settings
    hit.collision_quality, hit.distance_min = 5, .0015
    hit.use_self_collision, hit.self_distance_min, hit.self_friction = True, .0022, 8
    scene = bpy.context.scene
    last = 70
    s.point_cache.frame_start, s.point_cache.frame_end = 1, last
    for frame in range(1, last + 1):
        scene.frame_set(frame)
    done = bpy.data.meshes.new_from_object(cloth.evaluated_get(bpy.context.evaluated_depsgraph_get()))
    scene.frame_set(1)
    for ob in (cloth, floor, heap):
        bpy.data.objects.remove(ob)
    ob = bpy.data.objects.new("sack cloth", done)
    scene.collection.objects.link(ob)
    # The sack sinks until its foot rests on a round of a hand's width; what would be under the floor lies on it.
    foot = sorted(done.vertices[index[12][k]].co.z for k in range(AROUND))
    low = foot[AROUND * 3 // 4]
    for v in done.vertices:
        v.co.z = max(0, v.co.z - low)
    print("[brewery] sack: foot sunk by %.4f, rim at %.3f to %.3f" % (low, min(done.vertices[v].co.z for v in index[rim]), max(done.vertices[v].co.z for v in index[rim])))
    # What the weight presses on the floor lies flat there.
    for _ in range(12):
        for i in range(1, 22):
            for k in range(AROUND):
                v, near = done.vertices[index[i][k]], [done.vertices[index[j][n % AROUND]].co for j, n in ((i - 1, k), (i + 1, k), (i, k - 1), (i, k + 1))]
                share = .5 * max(0, 1 - v.co.z / .030)
                if share:
                    v.co = v.co.lerp(sum(near, Vector()) / 4, share)
                    if v.co.z < .010:
                        v.co.z *= 1 - share * .6
    return ob, index, rim


def kernel(verts, faces, at, along, up, length, thick):
    """A grain: a spindle of five sides."""
    along = along.normalized()
    side = along.cross(up).normalized() if along.cross(up).length > 1e-3 else along.orthogonal().normalized()
    up = side.cross(along)
    start = len(verts)
    verts.append(at - along * length * .5)
    for t, w in ((-.30, .75), (.06, 1.0), (.33, .66)):
        for k in range(5):
            a = 2 * math.pi * k / 5
            verts.append(at + along * length * t + (side * math.cos(a) + up * math.sin(a)) * thick * w)
    verts.append(at + along * length * .5)
    for k in range(5):
        n = (k + 1) % 5
        faces.append((start, start + 1 + n, start + 1 + k))
        for ring in (0, 5):
            faces.append((start + 1 + ring + k, start + 1 + ring + n, start + 6 + ring + n, start + 6 + ring + k))
        faces.append((start + 11 + k, start + 11 + n, start + 16))


def rye(m, cloth, index, rim):
    """The seed: a heap that fills the neck to a finger under the rim, loose grains on it and before the sack."""
    r = m.r
    co = [Vector((v.co.x, v.co.z, v.co.y)) for v in cloth.data.vertices]
    mouth = [co[v] for v in index[rim - 9]]
    middle = sum(mouth, Vector()) / AROUND
    level = min(p.y for p in mouth) - .002
    print("[brewery] sack: seed level %.3f, middle %.3f %.3f, half width %.3f" % (level, middle.x, middle.z, max(p.z for p in mouth) - middle.z))
    height = lambda d, a: level + .016 * (1 - d * d) + .0028 * math.sin(a * 3 + d * 5) * d
    rings = []
    for d in (0, .14, .28, .42, .56, .70, .84, .95, 1.04):
        rings.append([Vector((middle.x + (p.x - middle.x) * d, height(d, 2 * math.pi * k / AROUND), middle.z + (p.z - middle.z) * d)) for k, p in enumerate(mouth)])
    heap = mesh_of("seed heap", *lathe(rings, False)[:2])
    bm = bmesh.new()
    bm.from_mesh(heap.data)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    if sum(f.normal.z for f in bm.faces) < 0:
        bmesh.ops.reverse_faces(bm, faces=bm.faces)
    bm.to_mesh(heap.data)
    bm.free()
    keep(m, heap, "ergot", .30)
    for kind, count, lying in (("ergot", 420, False), ("grain", 150, False), ("ergot", 22, True), ("grain", 16, True)):
        verts, faces, tones = [], [], []
        for _ in range(count):
            a = r.uniform(0, 2 * math.pi)
            if lying:
                a = math.pi + r.gauss(.25, .45)
                away = .160 + abs(r.gauss(0, .020))
                at, along = Vector((math.cos(a) * away * DEEP, .0022, math.sin(a) * away * WIDE)), Vector((r.uniform(-1, 1), 0, r.uniform(-1, 1)))
            else:
                d = math.sqrt(r.random()) * .96
                p = mouth[int(a / 2 / math.pi * AROUND) % AROUND]
                at = Vector((middle.x + (p.x - middle.x) * d, height(d, a) + .0012, middle.z + (p.z - middle.z) * d))
                along = Vector((r.uniform(-1, 1), r.uniform(-.25, .40), r.uniform(-1, 1)))
            before = len(verts)
            kernel(verts, faces, at, along, Vector((0, 1, 0)), r.uniform(.0085, .0115), r.uniform(.0019, .0025))
            tones += [r.uniform(.30, .95)] * (len(verts) - before)
        ob = mesh_of("seeds", verts, faces)
        keep(m, ob, kind, tones)


def patch(m, cloth, index, normals):
    """A piece of coarser cloth sewn over a hole, low on the front's side."""
    r = m.r
    co = [Vector((v.co.x, v.co.z, v.co.y)) for v in cloth.data.vertices]
    i0, i1, k0, k1 = 27, 39, 68, 80
    verts, faces, grain, tones = [], [], [], []
    wide = k1 - k0 + 1
    for i in range(i0, i1 + 1):
        for k in range(k0, k1 + 1):
            v = index[i][k % AROUND]
            rag = Vector((0, r.uniform(-.0012, .0012), 0)) if i in (i0, i1) or k in (k0, k1) else Vector()
            edge = i in (i0, i1) or k in (k0, k1)
            verts.append(co[v] + normals[v] * (.0024 if edge else .0050) + rag)
            grain.append(((i - i0) * .0052 + 5 + (k - k0) * .0011, (k - k0) * .0062 + 3, 0))
            tones.append(.30)
    for i in range(i1 - i0):
        for k in range(wide - 1):
            a = i * wide + k
            faces.append((a, a + 1, a + wide + 1, a + wide))
    ob = mesh_of("sack patch", verts, faces)
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.normal_update()
    bm.faces.ensure_lookup_table()
    middle = verts[len(verts) // 2]
    if bm.faces[0].normal.dot(Vector((middle.x, middle.z, 0))) < 0:
        bmesh.ops.reverse_faces(bm, faces=bm.faces)
    bm.to_mesh(ob.data)
    bm.free()
    keep(m, ob, "burlap", tones, grain)
    # The seam: a stitch of twine every centimetre, across the patch's edge.
    at = lambda i, k: (co[index[round(i)][round(k) % AROUND]], normals[index[round(i)][round(k) % AROUND]])
    def stitch(inside, outside):
        (p, n), (q, o) = at(*inside), at(*outside)
        slip = Vector((r.uniform(-.0015, .0015), r.uniform(-.0015, .0015), r.uniform(-.0015, .0015)))
        a, b = p + n * .0040 + slip, q + o * .0004 - slip
        m.tube([a - n * .003, a + n * .0016, (a + b) / 2 + (n + o) * .0017, b + o * .0012, b - o * .003], .00125, "rope", r.uniform(.15, .4), 6)
    for k in range(k0 + 1, k1, 2):
        stitch((i0 + 1.6, k), (i0 - 1.6, k + r.choice((0, 1))))
        stitch((i1 - 1.6, k), (i1 + 1.6, k + r.choice((0, 1))))
    for i in range(i0 + 1, i1, 2):
        stitch((i, k0 + 1), (i + r.choice((0, 1)), k0 - 1))
        stitch((i, k1 - 1), (i + r.choice((0, 1)), k1 + 1))


def fray(m, cloth, index):
    """Threads that hang out of the cuff's cut edge."""
    r = m.r
    co = [Vector((v.co.x, v.co.z, v.co.y)) for v in cloth.data.vertices]
    for k in range(AROUND):
        if r.random() > .62:
            continue
        end, before = co[index[-1][k]], co[index[-3][k]]
        down = (end - before).normalized()
        out = Vector((end.x, 0, end.z)).normalized()
        long = r.uniform(.006, .013) if r.random() < .85 else r.uniform(.018, .030)
        bend = out * r.uniform(.0, .30) + Vector((r.uniform(-.35, .35), 0, r.uniform(-.35, .35)))
        m.tube([end - down * .003 + out * .001, end + down * long * .5 + bend * long * .25 + out * .001, end + (down + Vector((0, -.6, 0))).normalized() * long + bend * long * .7 + out * .001], [.0010, .0009, .0005], "rope", r.uniform(.25, .7), 5)


def ryesack():
    m = Model("ryesack", 71)
    cloth, index, rim = fallen(m)
    bm = bmesh.new()
    bm.from_mesh(cloth.data)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.verts.ensure_lookup_table()
    belly = bm.verts[index[28][0]]
    if belly.normal.dot(Vector((belly.co.x, belly.co.y, 0))) < 0:
        bmesh.ops.reverse_faces(bm, faces=bm.faces)
    bm.to_mesh(cloth.data)
    bm.free()
    cloth.data.update()
    normals = [Vector((v.normal.x, v.normal.z, v.normal.y)) for v in cloth.data.vertices]
    rye(m, cloth, index, rim)
    patch(m, cloth, index, normals)
    fray(m, cloth, index)
    # The cloth's thickness, inwards; the cut edge of the cuff shows it.
    thick = cloth.modifiers.new("thick", "SOLIDIFY")
    thick.thickness, thick.offset = .0026, -1
    solid = bpy.data.meshes.new_from_object(cloth.evaluated_get(bpy.context.evaluated_depsgraph_get()))
    cloth.modifiers.clear()
    cloth.data = solid
    keep(m, cloth, "burlap", .55)
    return m
