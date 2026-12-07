"""Shared helpers for the Secret D "corner" props: paths, numpy texture painting, PNG writing,
bmesh construction helpers, material creation. Imported by build_corner.py."""
import bpy
import bmesh
import math
import os
import struct
import zlib
import numpy as np
from mathutils import Vector

ROOT = "F:/Projects/Mods/Schedule1/_wt-Based-secretd"
ART = ROOT + "/Art/SecretD/corner"
UNITY = ROOT + "/Unity/CursedShaders/Assets/SecretD/corner"
TEXDIR = ART + "/textures"


def log(*a):
    print("[corner]", *a, flush=True)


# ----------------------------------------------------------------------------- PNG / textures
def write_png(path, rgb):
    arr = np.ascontiguousarray(np.clip(rgb * 255.0 + 0.5, 0, 255).astype(np.uint8))
    h, w, c = arr.shape
    assert c == 3, "RGB only (no alpha in game textures)"
    raw = b"".join(b"\x00" + arr[y].tobytes() for y in range(h))

    def chunk(t, d):
        return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)

    png = (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0))
           + chunk(b"IDAT", zlib.compress(raw, 6)) + chunk(b"IEND", b""))
    with open(path, "wb") as f:
        f.write(png)


def rerank(a):
    flat = a.ravel()
    r = np.empty(flat.size, np.float32)
    r[np.argsort(flat, kind="stable")] = np.linspace(0, 1, flat.size, dtype=np.float32)
    return r.reshape(a.shape)


def noise(n, sx, sy=None, seed=0):
    """Periodic gaussian-filtered noise, rank-normalised to uniform [0,1]. sx/sy: sigma in px (cols/rows)."""
    sy = sx if sy is None else sy
    rng = np.random.default_rng(seed)
    w = rng.standard_normal((n, n)).astype(np.float32)
    F = np.fft.rfft2(w)
    fy = np.fft.fftfreq(n)[:, None]
    fx = np.fft.rfftfreq(n)[None, :]
    F *= np.exp(-2 * (np.pi ** 2) * ((sx * fx) ** 2 + (sy * fy) ** 2))
    return rerank(np.fft.irfft2(F, s=(n, n)).astype(np.float32))


def fbm(n, base, octaves=5, seed=0, aniso=1.0):
    acc = np.zeros((n, n), np.float32)
    amp, tot = 1.0, 0.0
    for o in range(octaves):
        s = max(base / (2 ** o), 0.6)
        acc += amp * noise(n, s * aniso, s, seed + 17 * o)
        tot += amp
        amp *= 0.55
    return rerank(acc / tot)


def uvgrid(n):
    u = (np.arange(n) + 0.5) / n
    v = 1.0 - (np.arange(n) + 0.5) / n
    return np.meshgrid(u, v)


def smoothstep(a, b, x):
    t = np.clip((x - a) / (b - a + 1e-9), 0, 1)
    return t * t * (3 - 2 * t)


def col(r, g, b):
    return np.array([r, g, b], np.float32) / 255.0


def mix(c0, c1, t):
    t = np.asarray(t, np.float32)[..., None]
    return c0 + (c1 - c0) * t


def blur(a, s):
    """Gaussian blur through the FFT (periodic)."""
    n = a.shape[0]
    F = np.fft.rfft2(a)
    fy = np.fft.fftfreq(n)[:, None]
    fx = np.fft.rfftfreq(n)[None, :]
    F *= np.exp(-2 * (np.pi ** 2) * (s ** 2) * (fx ** 2 + fy ** 2))
    return np.fft.irfft2(F, s=a.shape).astype(np.float32)


def normal_from_height(h, strength):
    """OpenGL (+Y up) tangent normal map from a height field; strength = height in px units."""
    hh = h * strength
    gx = (np.roll(hh, -1, 1) - np.roll(hh, 1, 1)) * 0.5
    gr = (np.roll(hh, -1, 0) - np.roll(hh, 1, 0)) * 0.5
    nx, ny, nz = -gx, gr, np.ones_like(hh)
    ln = np.sqrt(nx * nx + ny * ny + nz * nz)
    return np.stack([nx / ln * 0.5 + 0.5, ny / ln * 0.5 + 0.5, nz / ln * 0.5 + 0.5], -1)


TEX = {}      # material -> dict(albedo=array, normal=array|None, size=int)
MATINFO = {}  # material -> dict(smoothness, metallic, emission, extra)


def reg_tex(mat, albedo, normal=None, smoothness=0.2, metallic=0.0, emission=(0, 0, 0), **extra):
    TEX[mat] = dict(albedo=albedo.astype(np.float32), normal=None if normal is None else normal.astype(np.float32),
                    size=albedo.shape[0])
    MATINFO[mat] = dict(smoothness=smoothness, metallic=metallic, emission=list(emission), **extra)


def save_textures():
    os.makedirs(TEXDIR, exist_ok=True)
    os.makedirs(UNITY, exist_ok=True)
    for m, t in TEX.items():
        for kind in ("albedo", "normal"):
            if t[kind] is None:
                continue
            name = f"{m}_{kind}.png"
            write_png(f"{TEXDIR}/{name}", t[kind])
            write_png(f"{UNITY}/{name}", t[kind])
            log("texture", name, t["size"])


# ----------------------------------------------------------------------------- materials
def make_material(name):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    info = MATINFO[name]
    bsdf.inputs["Roughness"].default_value = 1.0 - info["smoothness"]
    bsdf.inputs["Metallic"].default_value = info["metallic"]
    t = TEX[name]
    img = bpy.data.images.load(f"{TEXDIR}/{name}_albedo.png")
    img.colorspace_settings.name = "sRGB"
    tn = nt.nodes.new("ShaderNodeTexImage")
    tn.image = img
    tn.location = (-500, 200)
    nt.links.new(tn.outputs["Color"], bsdf.inputs["Base Color"])
    if t["normal"] is not None:
        nimg = bpy.data.images.load(f"{TEXDIR}/{name}_normal.png")
        nimg.colorspace_settings.name = "Non-Color"
        nn = nt.nodes.new("ShaderNodeTexImage")
        nn.image = nimg
        nn.location = (-500, -100)
        nm = nt.nodes.new("ShaderNodeNormalMap")
        nm.location = (-200, -100)
        nt.links.new(nn.outputs["Color"], nm.inputs["Color"])
        nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    return m


# ----------------------------------------------------------------------------- mesh helpers
def vert(bm, p):
    return bm.verts.new(Vector(p))


def add_face(bm, verts, uvs=None, mat=0, smooth=True):
    """Create a face from distinct verts (consecutive duplicates collapsed); uvs aligned to verts."""
    vs, us = [], []
    for i, v in enumerate(verts):
        if vs and (vs[-1] is v):
            continue
        vs.append(v)
        if uvs is not None:
            us.append(uvs[i])
    if len(vs) > 1 and vs[0] is vs[-1]:
        vs.pop()
        if uvs is not None:
            us.pop()
    if len(set(id(v) for v in vs)) < 3:
        return None
    try:
        f = bm.faces.new(vs)
    except ValueError:
        return None  # duplicate face
    f.material_index = mat
    f.smooth = smooth
    if uvs is not None:
        layer = bm.loops.layers.uv.verify()
        for lp, uv in zip(f.loops, us):
            lp[layer].uv = uv
    return f


def lathe(bm, prof, segs, mat=0, uv=None, smooth=True, z0=None, z1=None, rot=0.0):
    """Revolve profile [(r,z),...] about Z. Profile direction decides face orientation (outward when it
    rises with r>0). Points with r~0 collapse to a pole. u = i/segs, v from z over [z0,z1]."""
    zs = [p[1] for p in prof]
    z0 = min(zs) if z0 is None else z0
    z1 = max(zs) if z1 is None else z1
    span = (z1 - z0) or 1.0
    rings = []
    for r, z in prof:
        if abs(r) < 1e-9:
            v = vert(bm, (0, 0, z))
            rings.append([v] * segs)
        else:
            rings.append([vert(bm, (r * math.cos(rot + 2 * math.pi * i / segs),
                                    r * math.sin(rot + 2 * math.pi * i / segs), z)) for i in range(segs)])
    for k in range(len(prof) - 1):
        for i in range(segs):
            j = (i + 1) % segs
            u0, u1 = i / segs, (i + 1) / segs
            va, vb = (prof[k][1] - z0) / span, (prof[k + 1][1] - z0) / span
            quad = [rings[k][i], rings[k][j], rings[k + 1][j], rings[k + 1][i]]
            uvs = [(u0, va), (u1, va), (u1, vb), (u0, vb)]
            if abs(prof[k][0]) < 1e-9:
                uvs[0] = uvs[1] = ((u0 + u1) / 2, va)
            if abs(prof[k + 1][0]) < 1e-9:
                uvs[2] = uvs[3] = ((u0 + u1) / 2, vb)
            add_face(bm, quad, uvs, mat, smooth)
    return rings


def tube(bm, pts, radii, sides=4, mat=0, caps=(True, True), smooth=True, uvscale=None, ovals=None):
    """Tube along a polyline using parallel transport. radii: float or list. Returns rings."""
    pts = [Vector(p) for p in pts]
    n = len(pts)
    rings, prev = [], None
    for i, p in enumerate(pts):
        t = (pts[min(i + 1, n - 1)] - pts[max(i - 1, 0)])
        t.normalize()
        if prev is None:
            a = Vector((0, 0, 1)) if abs(t.z) < 0.9 else Vector((1, 0, 0))
            nn = (a - t * a.dot(t)).normalized()
        else:
            nn = (prev - t * prev.dot(t)).normalized()
        prev = nn
        bn = t.cross(nn)
        r = radii[i] if isinstance(radii, list) else radii
        rn, rb = r if isinstance(r, tuple) else (r, r)
        ring = []
        for k in range(sides):
            a = 2 * math.pi * k / sides
            ring.append(vert(bm, p + nn * (math.cos(a) * rn) + bn * (math.sin(a) * rb)))
        rings.append(ring)
    for i in range(n - 1):
        for k in range(sides):
            k2 = (k + 1) % sides
            uvs = None
            if uvscale:
                uvs = [(k / sides, i / (n - 1)), ((k + 1) / sides, i / (n - 1)),
                       ((k + 1) / sides, (i + 1) / (n - 1)), (k / sides, (i + 1) / (n - 1))]
            add_face(bm, [rings[i][k], rings[i][k2], rings[i + 1][k2], rings[i + 1][k]], uvs, mat, smooth)
    if caps[0]:
        add_face(bm, list(reversed(rings[0])), None, mat, False)
    if caps[1]:
        add_face(bm, list(rings[-1]), None, mat, False)
    return rings


def grid_box(bm, size, center, div=(1, 1, 1), mat=0, smooth=False):
    """Axis-aligned box with subdivided faces, welded. size/center in metres, div cells per axis."""
    sx, sy, sz = size
    cx, cy, cz = center
    nx, ny, nz = div
    created = []

    def plane(axis, sign):
        # faces whose normal is sign*axis
        a, b = [(1, 2), (0, 2), (0, 1)][axis]
        na, nb = [nx, ny, nz][a], [nx, ny, nz][b]
        dims = [sx, sy, sz]
        cen = [cx, cy, cz]
        grid = []
        for i in range(na + 1):
            row = []
            for j in range(nb + 1):
                p = [0, 0, 0]
                p[axis] = cen[axis] + sign * dims[axis] / 2
                p[a] = cen[a] - dims[a] / 2 + dims[a] * i / na
                p[b] = cen[b] - dims[b] / 2 + dims[b] * j / nb
                row.append(vert(bm, p))
            grid.append(row)
        for i in range(na):
            for j in range(nb):
                q = [grid[i][j], grid[i + 1][j], grid[i + 1][j + 1], grid[i][j + 1]]
                # orientation: a x b = +axis for axis 0 (y,z) and 2 (x,y); axis 1 (x,z) gives -axis
                pos = (axis != 1)
                if (sign > 0) != pos:
                    q.reverse()
                created.append(q)

    for ax in range(3):
        for s in (-1, 1):
            plane(ax, s)
    for q in created:
        add_face(bm, q, None, mat, smooth)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-6)


def uv_apply(bm, fn, mats=None):
    layer = bm.loops.layers.uv.verify()
    bm.normal_update()
    for f in bm.faces:
        if mats is not None and f.material_index not in mats:
            continue
        for lp in f.loops:
            lp[layer].uv = fn(f, lp.vert.co)


def box_uv(scale, offs=((0, 0), (0, 0), (0, 0)), swap_axes=None):
    """Box projection. offs: per dominant axis (z,y,x). swap_axes: set of axis names whose (u,v) swap."""
    sw = swap_axes or set()

    def fn(f, co):
        n = f.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        if az >= ax and az >= ay:
            u, v, k, nm = co.x, co.y, 0, "z"
        elif ay >= ax:
            u, v, k, nm = co.x, co.z, 1, "y"
        else:
            u, v, k, nm = co.y, co.z, 2, "x"
        if nm in sw:
            u, v = v, u
        return (u * scale + offs[k][0], v * scale + offs[k][1])
    return fn


def cyl_uv(zmin, zmax):
    def fn(f, co):
        return (math.atan2(co.y, co.x) / (2 * math.pi) + 0.5, (co.z - zmin) / (zmax - zmin))
    return fn


def bm_bounds(bms):
    lo = Vector((1e9, 1e9, 1e9))
    hi = Vector((-1e9, -1e9, -1e9))
    for bm in bms:
        for v in bm.verts:
            for i in range(3):
                lo[i] = min(lo[i], v.co[i])
                hi[i] = max(hi[i], v.co[i])
    return lo, hi


def normalize_group(bms, parent, target, tol=0.08, mode="bottom"):
    """Scale every bm of a group so `parent` hits the target size (per axis only when within tol; else keep
    and log), then translate so xy bbox centre -> 0 and z min -> 0 (mode 'bottom') or bbox centre -> 0
    (mode 'center'). Returns the applied scale vector and the pre-translation offset."""
    lo, hi = bm_bounds([parent])
    size = hi - lo
    sc = Vector((1, 1, 1))
    for i in range(3):
        if target[i] is None:
            continue
        ratio = target[i] / size[i]
        if abs(ratio - 1) <= tol:
            sc[i] = ratio
        else:
            log(f"WARNING axis {i} of parent is {size[i]:.4f}, target {target[i]:.4f}: kept (ratio {ratio:.3f})")
    for bm in bms:
        for v in bm.verts:
            v.co = Vector((v.co.x * sc.x, v.co.y * sc.y, v.co.z * sc.z))
    lo, hi = bm_bounds([parent])
    if mode == "bottom":
        off = Vector(((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, lo.z))
    else:
        off = (lo + hi) / 2
    for bm in bms:
        for v in bm.verts:
            v.co = v.co - off
    return sc, off


def make_object(name, bm, mat_names, sharp_deg=45.0, collection=None, recalc=True):
    bm.normal_update()
    if recalc:
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    if sharp_deg is not None:
        lim = math.radians(sharp_deg)
        for e in bm.edges:
            if len(e.link_faces) == 2:
                try:
                    ang = e.calc_face_angle()
                except ValueError:
                    ang = 0
                e.smooth = ang < lim
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    for m in mat_names:
        me.materials.append(bpy.data.materials[m])
    ob = bpy.data.objects.new(name, me)
    (collection or bpy.context.scene.collection).objects.link(ob)
    return ob


def tri_count(ob):
    dg = bpy.context.evaluated_depsgraph_get()
    me = ob.evaluated_get(dg).to_mesh()
    n = sum(len(p.vertices) - 2 for p in me.polygons)
    ob.evaluated_get(dg).to_mesh_clear()
    return n
