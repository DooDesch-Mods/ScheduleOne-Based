# Builds the props of the motel trip's rooms and exports them:
#   blender -b --python-exit-code 1 -P Art/SecretD/motel/build_motel.py -- [render [sheet ...]]
# Needs the textures of motel_tex.py. Fronts look along -y, every origin is on the floor (or where the prop hangs) in its
# middle. Objects:
#   tub (long side along x, the head end at +x), tub_tap (stands at the tub's foot end, same origin), tub_broth (the
#   surface, same origin), curtain (hangs from y = 0, origin at its hem), mirror_frame (opening .9 x 1.3, origin in the
#   middle of the glass), party_table (1.5 x .8 x .74), cake (origin under the plate), plate, balloon, balloon_limp
#   (origin at the knot, the string hangs down), hat (origin at its rim), bunting (3.4 m between its ends), bag, finger,
#   grub.
import json
import math
import os
import sys
import traceback

import bpy
import numpy as np
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
ASSETS = os.path.abspath(os.path.join(HERE, "..", "..", "..", "Unity", "CursedShaders", "Assets", "SecretD"))
UNITY = os.path.join(ASSETS, "motel")
sys.path.insert(0, os.path.join(HERE, "..", "mouth"))
from mouth_shape import TAU, noise as noise3, smooth

ARGS = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []

# smoothness, metallic; the names without "motel_" are materials of the corner and the mouth.
LOOK = {
    "motel_tile": (.62, 0), "motel_enamel": (.72, 0), "motel_broth": (.93, 0), "motel_meat": (.74, 0), "motel_icing": (.6, 0),
    "motel_balloon": (.66, 0), "motel_paper": (.12, 0), "motel_cloth": (.06, 0), "motel_curtain": (.5, 0), "motel_flesh": (.42, 0),
    "motel_letters": (.1, 0),
}
# Metres one texture tile covers.
TILE = {"motel_enamel": 1.0, "motel_broth": 1.0, "motel_meat": .3, "motel_icing": .3, "motel_balloon": .5, "motel_paper": .4,
        "motel_cloth": 1.0, "motel_flesh": .15, "corner_steel": .5, "corner_rust": .5, "corner_tooth": .1, "corner_wood": 1.0, "corner_glass": .3}
WHERE = {"corner_steel": "corner", "corner_rust": "corner", "corner_tooth": "corner", "corner_wood": "corner", "corner_glass": "corner", "mouth_tooth": "mouth", "mouth_eye": "mouth"}


def material(name):
    found = bpy.data.materials.get(name)
    if found:
        return found
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nodes, links = mat.node_tree.nodes, mat.node_tree.links
    bsdf = nodes["Principled BSDF"]
    smoothness, metallic = LOOK.get(name, (.6, .8 if name in ("corner_steel", "corner_rust") else 0))
    bsdf.inputs["Roughness"].default_value = 1 - smoothness
    bsdf.inputs["Metallic"].default_value = metallic
    folder = os.path.join(ASSETS, WHERE.get(name, "motel"))
    path = os.path.join(folder, name + "_albedo.png")
    if os.path.exists(path):
        tex = nodes.new("ShaderNodeTexImage")
        tex.image = bpy.data.images.load(path)
        links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    path = os.path.join(folder, name + "_normal.png")
    if os.path.exists(path):
        tex = nodes.new("ShaderNodeTexImage")
        tex.image = bpy.data.images.load(path)
        tex.image.colorspace_settings.name = "Non-Color"
        node = nodes.new("ShaderNodeNormalMap")
        links.new(tex.outputs["Color"], node.inputs["Color"])
        links.new(node.outputs["Normal"], bsdf.inputs["Normal"])
    return mat


class Part:
    """Grids of quads with one UV per corner, collected into one mesh."""

    def __init__(self, name):
        self.name, self.points, self.faces, self.uvs, self.slots, self.names, self.count = name, [], [], [], [], [], 0

    def grid(self, p, mat, closed=False, uv=None, flip=False, double=False):
        """p: (a, b, 3); closed: the first axis wraps. Without uv the texture lies in metres along the grid's lines."""
        p = np.asarray(p, float)
        a, b = p.shape[:2]
        if uv is None:
            uv = self.metres(p, closed, TILE[mat])
        elif closed:
            uv = np.concatenate([uv, uv[:1] + [1, 0]], 0) if uv.shape[0] == a else uv
        if mat not in self.names:
            self.names.append(mat)
        for back in ((False, True) if double else (False,)):
            base = self.count
            self.points.append(p.reshape(-1, 3))
            self.count += a * b
            for i in range(a if closed else a - 1):
                k = (i + 1) % a
                for j in range(b - 1):
                    quad = [(i, j, i), (k, j, i + 1), (k, j + 1, i + 1), (i, j + 1, i)]
                    if flip != back:
                        quad.reverse()
                    self.faces.append([base + q[0] * b + q[1] for q in quad])
                    self.uvs.append([tuple(uv[q[2], q[1]]) for q in quad])
                    self.slots.append(self.names.index(mat))

    @staticmethod
    def metres(p, closed, tile):
        a, b = p.shape[:2]
        ring = np.concatenate([p, p[:1]], 0) if closed else p
        along = np.concatenate([np.zeros((ring.shape[0], 1)), np.cumsum(np.linalg.norm(np.diff(ring, axis=1), axis=-1), 1)], 1)
        around = np.concatenate([np.zeros((1, b)), np.cumsum(np.linalg.norm(np.diff(ring, axis=0), axis=-1), 0)], 0)
        # One width for the whole strip keeps the texture straight; a closed strip takes a whole number of tiles.
        width = around[-1].max()
        turns = max(1, round(width / tile)) if closed else width / tile
        u = np.linspace(0, 1, ring.shape[0])[:, None] * turns * np.ones((1, b))
        v = along.mean(0)[None, :] / tile * np.ones((ring.shape[0], 1))
        return np.stack([u, v], -1)

    def tube(self, path, radius, mat, around=12, caps=True, rough=0.0):
        """A round tube along the points of a path."""
        path = np.asarray(path, float)
        radius = np.broadcast_to(np.asarray(radius, float), len(path)).copy()
        if caps:
            path = np.concatenate([path[:1], path, path[-1:]])
            radius = np.concatenate([[1e-4], radius, [1e-4]])
        d = np.gradient(path, axis=0)
        if caps:
            d[0], d[1], d[-1], d[-2] = d[2], path[2] - path[1], d[-3], path[-2] - path[-3]
        d /= np.maximum(np.linalg.norm(d, axis=1, keepdims=True), 1e-9)
        side = np.cross(d[0], [0, 0, 1.0] if abs(d[0][2]) < .9 else [1.0, 0, 0])
        frames = []
        for t in d:
            side = side - t * side.dot(t)
            side /= np.linalg.norm(side)
            frames.append((side, np.cross(t, side)))
        th = np.arange(around) * TAU / around
        p = np.stack([path + np.cos(t) * radius[:, None] * np.array([f[0] for f in frames])
                      + np.sin(t) * radius[:, None] * np.array([f[1] for f in frames]) for t in th])
        if rough:
            p += rough * noise3(p[..., 0] * 90, p[..., 1] * 90, p[..., 2] * 90)[..., None] * (p - path[None])/ np.maximum(radius[None, :, None], 1e-3)
        self.grid(p, mat, True)

    def ball(self, at, size, mat, around=20, along=12, lump=0.0, freq=20.0, uv=None):
        th, ph = np.meshgrid(np.arange(around) * TAU / around, np.linspace(-math.pi / 2, math.pi / 2, along), indexing="ij")
        q = np.stack([np.cos(ph) * np.cos(th), np.cos(ph) * np.sin(th), np.sin(ph)], -1)
        at, size = np.asarray(at, float), np.asarray(size, float)
        k = 1 + lump * noise3(*(np.moveaxis(q * size * freq + at * 31, -1, 0)))
        self.grid(at + q * size * k[..., None], mat, True, uv)

    def lathe(self, profile, mat, around=48, warp=None):
        """Turns (radius, z) rows about z; warp(points) -> points."""
        r, z = np.asarray(profile, float).T
        th = np.arange(around)[:, None] * TAU / around
        p = np.stack([np.cos(th) * r, np.sin(th) * r, np.ones_like(th) * z], -1)
        self.grid(warp(p) if warp else p, mat, True)

    def build(self):
        mesh = bpy.data.meshes.new(self.name)
        mesh.from_pydata(np.concatenate(self.points).tolist(), [], self.faces)
        for name in self.names:
            mesh.materials.append(material(name))
        mesh.polygons.foreach_set("material_index", self.slots)
        mesh.polygons.foreach_set("use_smooth", [True] * len(self.faces))
        mesh.uv_layers.new(name="UVMap").data.foreach_set("uv", np.array(self.uvs, np.float32).reshape(-1))
        obj = bpy.data.objects.new(self.name, mesh)
        bpy.context.scene.collection.objects.link(obj)
        mesh.validate(clean_customdata=False)
        size = np.concatenate(self.points)
        print("PART", self.name, "tris", 2 * len(self.faces), "low", np.round(size.min(0), 3), "high", np.round(size.max(0), 3), self.names)
        return obj


def curve(rows, n):
    """A smooth line of n points through rows of values."""
    rows = np.asarray(rows, float)
    s = np.linspace(0, len(rows) - 1, n)
    i = np.clip(np.floor(s).astype(int), 0, len(rows) - 2)
    t = (s - i)[:, None]
    q = lambda k: rows[np.clip(k, 0, len(rows) - 1)]
    a, b, c, d = q(i - 1), q(i), q(i + 1), q(i + 2)
    return .5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t ** 2 + (3 * b - a - 3 * c + d) * t ** 3)


def noise_sum(p, freq, seed, octaves):
    total, amp = 0, 1.0
    for o in range(octaves):
        f = freq * 2 ** o
        total = total + amp * noise3(p[..., 0] * f + seed * 7.3, p[..., 1] * f + seed * 3.1, p[..., 2] * f + o * 11)
        amp *= .5
    return total


# ---------------------------------------------------------------- bathroom
TUB_L, TUB_W = 1.62, .74


def tub_ring(k, off, z, around=88):
    th = np.arange(around) * TAU / around
    c, s = np.cos(th), np.sin(th)
    x = np.sign(c) * np.abs(c) ** .72 * (TUB_L / 2 * k + off)
    y = np.sign(s) * np.abs(s) ** .72 * (TUB_W / 2 * k + off)
    # The head end leans back and stands higher.
    high = z / .63
    x = x + .10 * smooth(.2, .8, x) * high ** 2
    return np.stack([x, y, z + .10 * smooth(.25, .85, x) * high ** 3], -1)


def tub():
    part = Part("tub")
    rows = curve([(.02, 0, .15), (.45, 0, .152), (.74, 0, .185), (.88, 0, .29), (.95, 0, .43), (.985, 0, .55), (.99, .012, .578), (1, .038, .582),
                  (1, .056, .600), (1, .052, .622), (1, .030, .636), (1, .004, .632), (.985, -.012, .612), (.95, -.02, .52), (.87, -.02, .36),
                  (.72, -.02, .235), (.45, 0, .195), (.02, 0, .19)], 64)
    part.grid(np.stack([tub_ring(*r) for r in rows], 1), "motel_enamel", True)
    for sx in (-1, 1):
        for sy in (-1, 1):
            out = np.array([sx * .5, sy, 0]) / math.hypot(.5, 1)
            root = np.array([sx * .50, sy * .215, .22])
            leg = curve([root, root + out * .06 + [0, 0, -.03], root + out * .07 + [0, 0, -.10], root + out * .045 + [0, 0, -.15], root + out * .06 + [0, 0, -.18]], 16)
            part.tube(leg, np.interp(np.linspace(0, 1, 16), [0, .3, .7, 1], [.045, .034, .019, .024]), "corner_rust", 14)
            ball = root + out * .07
            part.ball([ball[0], ball[1], .032], [.032] * 3, "corner_rust", 18, 10)
            for turn in (-.75, 0, .75):
                c, s = math.cos(turn), math.sin(turn)
                way = np.array([out[0] * c - out[1] * s, out[0] * s + out[1] * c, 0])
                foot = np.array([ball[0], ball[1], .032])
                part.tube(curve([foot + way * .008 + [0, 0, .035], foot + way * .034 + [0, 0, .022], foot + way * .044 + [0, 0, -.004], foot + way * .034 + [0, 0, -.030]], 9),
                          [.012, .013, .013, .012, .011, .010, .008, .006, .003], "corner_rust", 8)
    # The chain over the rim, its plug lost in the broth.
    part.tube(curve([(-.80, .06, .67), (-.77, .06, .655), (-.74, .05, .60), (-.70, .06, .50)], 14), .004, "corner_steel", 6)
    return part.build()


def tap():
    part = Part("tub_tap")
    x = -TUB_L / 2 - .13
    for sy in (-1, 1):
        part.tube(curve([(x, sy * .085, 0), (x, sy * .085, .3), (x, sy * .085, .62), (x, sy * .085, .74)], 14), .0125, "corner_rust", 12)
        part.lathe([(.001, .012), (.034, .010), (.038, .002), (.038, 0)], "corner_rust", 20, lambda p, sy=sy: p + [x, sy * .085, 0])
        part.ball([x, sy * .085, .755], [.024, .024, .022], "corner_steel", 18, 10)
        part.tube([(x, sy * .085, .765), (x, sy * .085, .80)], .009, "corner_steel", 10)
        for a in (.4, .4 + math.pi / 2):
            d = np.array([math.cos(a), math.sin(a), 0]) * .036
            at = np.array([x, sy * .085, .803])
            part.tube([at - d, at - d * .4, at + d * .4, at + d], [.0075, .0055, .0055, .0075], "corner_steel", 8)
    part.tube([(x, -.085, .755), (x, 0, .755), (x, .085, .755)], .014, "corner_steel", 12)
    spout = curve([(x, 0, .755), (x + .01, 0, .82), (x + .06, 0, .865), (x + .13, 0, .85), (x + .165, 0, .79), (x + .168, 0, .76)], 26)
    part.tube(spout, np.interp(np.linspace(0, 1, 26), [0, .8, 1], [.015, .014, .019]), "corner_steel", 14)
    # What the tap lets out: a black rope down into the tub.
    part.tube(curve([(x + .168, 0, .765), (x + .169, .002, .70), (x + .171, -.002, .60), (x + .17, 0, .49)], 18),
              .0075 + .0025 * np.sin(np.arange(18) * 1.7), "motel_broth", 8, caps=False)
    return part.build()


def broth():
    part = Part("tub_broth")
    k = np.linspace(.015, .945, 30)
    p = np.stack([tub_ring(r, -.012, .50) for r in k], 1)
    p[..., 2] = .5 + .008 * noise_sum(p * [1, 1, 0], 5, 1, 3)
    r = np.random.default_rng(5)
    for _ in range(16):
        a, d, size = r.uniform(0, TAU), math.sqrt(r.uniform(0, .75)), r.uniform(.016, .04)
        cx, cy = math.cos(a) * d * TUB_L / 2, math.sin(a) * d * TUB_W / 2
        q = np.hypot(p[..., 0] - cx, p[..., 1] - cy) / size
        p[..., 2] += size * .75 * np.sqrt(np.clip(1 - q ** 2, 0, 1))
    part.grid(p, "motel_broth", True, np.concatenate([p, p[:1]])[..., :2] / TILE["motel_broth"])
    return part.build()


def curtain():
    part = Part("curtain")
    u, v = np.meshgrid(np.linspace(0, 1, 150), np.linspace(0, 1, 26), indexing="ij")
    deep = .035 * (1 - .35 * v)
    fold = np.sin(u * 21 * math.pi + 1.6 * noise3(u * 3, v * 1.4, 0)) + .4 * np.sin(u * 47)
    x = (u - .5) * (1.55 + .05 * np.sin(v * 3)) + .012 * np.cos(u * 42 * math.pi)
    torn = .05 * np.clip(noise3(u * 14, 0, 9), 0, 1) * (1 - v) ** 6
    part.grid(np.stack([x, deep * fold, 1.78 * v + torn], -1), "motel_curtain", uv=np.stack([u * 1.5, v], -1), double=True)
    for i in range(12):
        at = -.74 + i * 1.48 / 11
        th = np.linspace(0, TAU, 15)
        part.tube(np.stack([np.full(15, at) + .002, .02 * np.cos(th), 1.80 + .024 * np.sin(th)], -1), .0028, "corner_steel", 6, caps=False)
    part.tube([(-1.0, 0, 1.812), (-.5, 0, 1.808), (0, 0, 1.806), (.5, 0, 1.808), (1.0, 0, 1.812)], .011, "corner_rust", 12)
    return part.build()


def mirror_frame():
    part = Part("mirror_frame")
    # Mitred bars round the opening: the section runs from the glass outwards.
    section = [(-.002, -.004), (0, -.016), (.012, -.022), (.022, -.020), (.030, -.032), (.046, -.036), (.058, -.026), (.062, -.004), (.062, 0)]
    corners = []
    for sx, sz in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
        corners.append([(sx * (.45 + o), y, sz * (.65 + o)) for o, y in section])
    corners = np.array(corners)
    for i in range(4):
        a, b = corners[i], corners[(i + 1) % 4]
        t = np.linspace(0, 1, 24)[:, None, None]
        p = a[None] * (1 - t) + b[None] * t
        p = p + .0016 * noise_sum(p, 26, 3, 2)[..., None] * [1, 1, 1]
        part.grid(p, "corner_rust", flip=True)
    for sx in (-1, 1):
        for sz in (-1, 1):
            part.ball([sx * .481, -.036, sz * .681], [.011, .006, .011], "corner_steel", 12, 6)
    return part.build()


# ---------------------------------------------------------------- birthday
def party_table():
    part = Part("party_table")
    hx, hy, top = .75, .40, .74
    # The paper cloth: rings of a rounded rectangle, from the middle over the edge down to the hem.
    th = np.arange(240) * TAU / 240
    c, s = np.cos(th), np.sin(th)
    shape = np.stack([np.sign(c) * np.abs(c) ** .22, np.sign(s) * np.abs(s) ** .22], -1)
    hem = .30 + .03 * noise3(c * 3, s * 3, 1)
    rows = []
    for k in (.002, .3, .6, .85, .97, 1.0):
        rows.append(np.stack([shape[:, 0] * hx * k, shape[:, 1] * hy * k, np.full(240, top)], -1))
    for d in np.linspace(.04, 1, 14):
        wave = np.sin(th * 26 + 2 * noise3(c * 2, s * 2, 4)) * .024 * d ** .8 + .012 * noise3(c * 5, s * 5, 8) * d
        out = .008 + .018 * d + wave
        rows.append(np.stack([shape[:, 0] * hx + c * out, shape[:, 1] * hy + s * out, top - hem * d], -1))
    p = np.stack(rows, 1)
    p[..., 2] += .0012 * noise_sum(p, 9, 2, 2)
    flat = np.concatenate([p, p[:1]])
    run = np.concatenate([flat[:, :6, :2], flat[:, 6:, :2] + (flat[:, 6:, :2] - flat[:, 5:6, :2]) + np.stack([c, s], -1)[np.arange(241) % 240][:, None] * np.linspace(.02, .3, 14)[None, :, None]], 1)
    part.grid(p, "motel_cloth", True, run / TILE["motel_cloth"])
    part.grid(p * [.995, .99, 1] - [0, 0, .002], "motel_cloth", True, run / TILE["motel_cloth"], flip=True)
    for sx in (-1, 1):
        for sy in (-1, 1):
            part.tube([(sx * .68, sy * .33, 0), (sx * .67, sy * .325, .36), (sx * .66, sy * .32, .73)], .017, "corner_rust", 10)
    return part.build()


# Floor, top and radius of the cake's tiers.
TIERS = [(.018, .125, .205), (.122, .222, .150), (.219, .305, .098)]


def cake():
    part = Part("cake")
    part.lathe([(.001, .006), (.17, .005), (.20, .008), (.255, .020), (.268, .024), (.270, .021), (.258, .014), (.20, .001), (.001, 0)], "motel_enamel", 64)
    for n, (low, high, radius) in enumerate(TIERS):
        rows = curve([(.9, low), (.99, low + .012), (1.02, low + .4 * (high - low)), (1.0, high - .016), (.95, high - .003), (.80, high), (.4, high + .002), (.003, high + .003)], 40)

        def lumps(p, n=n):
            k = .010 * noise_sum(p, 17, n, 3) + .006 * np.abs(noise_sum(p, 46, n + 5, 1))
            flat = p * [1, 1, 0]
            out = flat / np.maximum(np.linalg.norm(flat, axis=-1, keepdims=True), 1e-4)
            side = smooth(.6, .95, np.linalg.norm(flat, axis=-1, keepdims=True) / TIERS[n][2])
            return p + out * k[..., None] * side + np.array([0, 0, 1]) * k[..., None] * (1 - side) * .8

        part.lathe([(r * radius, z) for r, z in rows], "motel_meat", 120, lumps)
        # Cream over the edge, running down in tongues.
        th = np.arange(160) * TAU / 160
        c, s = np.cos(th), np.sin(th)
        run = .016 + .058 * np.clip(noise3(c * 5.5 + n * 3, s * 5.5, 2) + .15, 0, 1) ** 1.2 * (high - low) / .1
        rows = []
        for t in np.linspace(0, 1, 9):
            r = radius * (.58 + .42 * t)
            rows.append(np.stack([c * r, s * r, high + .009 * smooth(0, .3, t) + .004 * noise3(c * r * 40, s * r * 40, n)], -1))
        for t in np.linspace(.1, 1, 14):
            fat = .012 * (1 - t ** 5) + .005 * np.sin(np.clip(t, 0, 1) * math.pi) * run / .05
            r = radius * 1.015 + fat + .006 * noise3(c * 5, s * 5, n)
            rows.append(np.stack([c * r, s * r, high + .006 - run * t], -1))
        part.grid(np.stack(rows, 1), "motel_icing", True)
        # Rosettes along the foot of the tier.
        count = int(radius * 95)
        for i in range(count):
            a = i / count * TAU
            r = radius * 1.05 + .012
            part.ball([math.cos(a) * r, math.sin(a) * r, low + .012], [.0145, .0145, .012], "motel_icing", 10, 7, .35, 90)
    r = np.random.default_rng(3)
    for i in range(5):
        n = i % 2
        low, high, radius = TIERS[n]
        a = r.uniform(0, TAU)
        finger_into(part, np.array([math.cos(a) * radius * .9, math.sin(a) * radius * .9, high - .012]), np.array([math.cos(a) * .5, math.sin(a) * .5, .85]), .052 + .012 * i / 5)
    return part.build()


def finger_into(part, root, way, length):
    """A finger that sticks out of something, the nail on its upper side."""
    way = way / np.linalg.norm(way)
    side = np.cross(way, [0, 0, 1.0])
    side /= np.linalg.norm(side)
    up = np.cross(side, way)
    t = np.linspace(0, 1, 22)
    bend = np.array([0, 0, -1.0]) * .22 * length
    path = root + way * (t * length)[:, None] + bend * (t ** 2.2)[:, None]
    thick = length * (.118 - .018 * t + .016 * np.exp(-((t - .12) / .07) ** 2) + .014 * np.exp(-((t - .56) / .06) ** 2)) * np.sqrt(np.clip(1 - np.clip((t - .82) / .19, 0, 1) ** 2, .02, 1))
    part.tube(path, thick, "motel_flesh", 16)
    # The nail: a small bent plate near the tip.
    a, b = np.meshgrid(np.linspace(-1, 1, 7), np.linspace(0, 1, 6), indexing="ij")
    at = np.array([np.interp(.72 + .24 * b, t, path[:, i]) for i in range(3)]).transpose(1, 2, 0)
    rad = np.interp(.72 + .24 * b, t, thick)
    half = .95 * np.sqrt(np.clip(1 - (2 * np.clip(b - .5, 0, 1) - .0) ** 4 * .4, 0, 1))
    p = at + side * (np.sin(a * half) * rad * 1.02)[..., None] + up * (np.cos(a * half) * rad * 1.06 + length * .008)[..., None]
    part.grid(p, "corner_tooth", uv=np.stack([a * .2 + .5, b * .4 + .3], -1), double=True)


def finger():
    part = Part("finger")
    finger_into(part, np.array([0, -.042, .0105]), np.array([0, 1.0, .10]), .084)
    part.ball([0, -.042, .0105], [.0105, .006, .0105], "motel_meat", 14, 8, .4, 200)
    part.ball([.001, -.047, .011], [.0042, .005, .0042], "corner_tooth", 10, 7, .2, 300)
    return part.build()


def grub():
    """A maggot as long as a hand, with a ring of teeth in front (-y)."""
    part = Part("grub")
    t = np.linspace(0, 1, 90)
    path = np.stack([.018 * np.sin(t * 5), -.065 + .13 * t, .021 + .012 * np.sin(t * 7) ** 2], -1)
    body = .024 * np.sqrt(np.clip(np.sin(np.clip(t * .93 + .06, 0, 1) * math.pi), .03, 1)) * (1 + .13 * np.abs(np.sin(t * 11 * math.pi)) - .06)
    path[:, 2] = np.maximum(path[:, 2], body)
    part.tube(path, body, "motel_flesh", 22)
    front = path[0]
    part.ball(front + [0, -.002, 0], [.011, .006, .011], "motel_meat", 16, 8, .2, 200)
    for i in range(9):
        a = i / 9 * TAU
        root = front + np.array([math.cos(a) * .0095, -.002, math.sin(a) * .0095])
        part.tube([root, root + [0, -.006, 0], front + np.array([math.cos(a) * .004, -.013, math.sin(a) * .004])], [.0026, .002, .0004], "corner_tooth", 7)
    return part.build()


def plate():
    part = Part("plate")
    part.lathe([(.001, .004), (.07, .004), (.082, .009), (.105, .016), (.108, .0145), (.084, .005), (.07, 0), (.001, 0)], "motel_paper", 40)

    # A slice of the cake: a wedge with its point to the front.
    def wedge(p):
        x, y = p[..., 0], p[..., 1]
        r = np.hypot(x, y)
        a = np.arctan2(y, x)
        spread = np.stack([np.sin(a) * r * (.30 + .5 * np.clip(y / .05 + .5, 0, 1)), y, p[..., 2]], -1)
        return spread + .004 * noise_sum(p, 60, 2, 2)[..., None]

    half = .055
    part.lathe([(half * .9, .006), (half, .012), (half, .05), (half * .93, .058), (.002, .058)], "motel_meat", 48, lambda p: wedge(p[..., [1, 0, 2]] * [1, 1, 1]))
    part.lathe([(half * 1.03, .046), (half * 1.05, .056), (half * .95, .065), (.002, .066)], "motel_icing", 48, lambda p: wedge(p[..., [1, 0, 2]]))
    return part.build()


def balloon_shape(part, size, wrinkle, seed, droop=0.0):
    th, t = np.meshgrid(np.arange(56) * TAU / 56, np.linspace(0, 1, 44), indexing="ij")
    # The profile of a balloon: a neck at the knot, wide above the middle.
    high = (1 - np.cos(math.pi * t)) / 2
    r = np.sin(math.pi * t) * (.42 + .58 * smooth(0, .62, high))
    r = np.maximum(r, .07 * (1 - smooth(.0, .16, t)) + .002)
    p = np.stack([np.cos(th) * r * .5, np.sin(th) * r * .5, high * 1.2], -1) * size
    out = np.stack([np.cos(th), np.sin(th), 0 * th], -1)
    ripple = wrinkle * (np.sin(th * 9 + 3 * noise3(np.cos(th) * 2, np.sin(th) * 2, t * 3 + seed)) * (1 - smooth(.1, .8, t)) + .8 * noise_sum(p, 9 / size * .3, seed, 2))
    p = p + out * (ripple * size * np.minimum(1, r * 2))[..., None]
    if droop:
        p[..., 0] += droop * size * smooth(.1, 1, t) ** 1.5
        p[..., 2] -= droop * .55 * size * t ** 2
    part.grid(p, "motel_balloon", True)
    part.ball([0, 0, -.006 * size / .3], np.array([.013, .013, .010]) * size / .3, "motel_balloon", 12, 7, .3, 90)
    part.lathe([(.002, -.010), (.010, -.016), (.017, -.024), (.018, -.026), (.008, -.018)], "motel_balloon", 16)


def balloons():
    full = Part("balloon")
    balloon_shape(full, .30, .008, 1)
    n = 60
    t = np.linspace(0, 1, n)
    full.tube(np.stack([.018 * np.sin(t * 13) * t, .016 * np.sin(t * 9 + 1) * t, -.02 - 1.05 * t], -1), .0016, "motel_cloth", 5, caps=False)
    limp = Part("balloon_limp")
    balloon_shape(limp, .22, .045, 4, .55)
    limp.tube(np.stack([.03 * np.sin(t * 11) * t, .02 * np.sin(t * 8 + 1) * t, -.02 - .62 * t], -1), .0016, "motel_cloth", 5, caps=False)
    return [full.build(), limp.build()]


def hat():
    part = Part("hat")
    u, v = np.meshgrid(np.linspace(0, 1, 57), np.linspace(0, 1, 16), indexing="ij")
    a = u * (TAU + .25)
    r = .078 * (1 - v) + .003 + .0008 * u
    dent = 1 - .10 * np.exp(-((v - .5) / .15) ** 2 - ((np.mod(a, TAU) - 2.2) / .5) ** 2)
    p = np.stack([np.cos(a) * r * dent, np.sin(a) * r * dent, .19 * v], -1)
    part.grid(p, "motel_paper", uv=np.stack([u * 1.2, v * .55], -1), double=True)
    part.ball([0, 0, .197], [.021, .021, .019], "motel_cloth", 18, 11, .5, 120)
    frill = np.linspace(0, TAU, 25)
    for a in frill[:-1]:
        part.ball([math.cos(a) * .081, math.sin(a) * .081, .004], [.0105, .0105, .008], "motel_cloth", 8, 6, .5, 150)
    return part.build()


def bunting():
    part = Part("bunting")
    span, sag, flags = 3.4, .34, 14
    line = lambda s: np.stack([(s - .5) * span, 0 * s, -sag * (1 - (2 * s - 1) ** 2)], -1)
    s = np.linspace(0, 1, 60)
    part.tube(line(s), .004, "motel_cloth", 6)
    r = np.random.default_rng(9)
    text = 0
    for i in range(flags):
        mid = (i + .5) / flags
        # The word's gap between HAPPY and BIRTHDAY is an empty flag; the last field of the picture has no letter.
        blank = i == 5
        field = 14 if blank else text
        text += 0 if blank else 1
        a, b = np.meshgrid(np.linspace(-1, 1, 9), np.linspace(0, 1, 8), indexing="ij")
        w, h = .093, .225
        top = line(mid + a * w / span)
        curl, lean = r.uniform(-.05, .05), r.uniform(-.10, .10)
        x = top[..., 0] * (1 - b) + (top[4, 0, 0] + a * w * (1 - .96 * b)) * b
        p = np.stack([np.where(b > 0, line(np.array(mid))[0] + a * w * (1 - .96 * b), x) + lean * b * h, curl * b ** 2 + .012 * np.sin(a * 2 + b * 3) * b, top[..., 2] - h * b], -1)
        u0, v0 = field % 8 / 8, .5 if field < 8 else 0.0
        uv = np.stack([u0 + (.5 + .48 * a * (1 - .96 * b)) / 8, v0 + .5 * (.985 - .97 * b)], -1)
        part.grid(p, "motel_letters", uv=uv, flip=True, double=True)
    return part.build()


# ---------------------------------------------------------------- Benji
def bag():
    """A zip bag standing on its lower edge, open space inside for what the game puts there."""
    part = Part("bag")
    for front in (False, True):
        u, v = np.meshgrid(np.linspace(-1, 1, 25), np.linspace(0, 1, 25), indexing="ij")
        full = np.clip(1 - u ** 4, 0, 1) * np.sqrt(np.clip(np.sin(np.clip(v / .84, 0, 1) * math.pi), 0, 1)) * (1.15 - .5 * v)
        y = .032 * full * (1 + .16 * noise3(u * 3, v * 4, 1.0 if front else 6.0))
        part.grid(np.stack([u * .068 * (1 - .05 * full), -y if front else y, v * .185], -1), "corner_glass", uv=np.stack([u * .5 + .5, v], -1), flip=not front)
    for z in (.158, .166):
        part.tube([(-.068, 0, z), (0, 0, z), (.068, 0, z)], .0022, "corner_steel", 6)
    return part.build()


def build():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    made = [tub(), tap(), broth(), curtain(), mirror_frame(), party_table(), cake(), plate(), *balloons(), hat(), bunting(), bag(), finger(), grub()]
    return {o.name: o for o in made}


def export(parts):
    bpy.ops.object.select_all(action="DESELECT")
    for o in parts.values():
        o.select_set(True)
    path = os.path.join(UNITY, "motel.fbx")
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, global_scale=1.0, apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL",
                             axis_forward="-Z", axis_up="Y", bake_space_transform=False, object_types={"MESH"}, use_mesh_modifiers=False,
                             mesh_smooth_type="FACE", use_tspace=False, add_leaf_bones=False, bake_anim=False, use_custom_props=False,
                             path_mode="AUTO", embed_textures=False)
    print("EXPORTED", path, os.path.getsize(path))
    table = {k: {"smoothness": s, "metallic": m, "emission": [0, 0, 0]} for k, (s, m) in LOOK.items()}
    with open(os.path.join(HERE, "materials.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(table, f, indent=1)
        f.write("\n")


def render(parts, only):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 40
    scene.cycles.use_denoising = True
    # The graphics card belongs to the running game.
    scene.cycles.device = "CPU"
    scene.render.threads_mode = "FIXED"
    scene.render.threads = 8
    scene.render.resolution_x, scene.render.resolution_y = 1200, 900
    scene.view_settings.view_transform = "Standard"
    world = bpy.data.worlds.new("w")
    scene.world = world
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (.10, .10, .09, 1)
    floor = bpy.data.meshes.new("floor")
    floor.from_pydata([(-9, -9, 0), (9, -9, 0), (9, 9, 0), (-9, 9, 0)], [], [(0, 1, 2, 3)])
    uv = floor.uv_layers.new(name="UVMap")
    uv.data.foreach_set("uv", np.array([(0, 0), (15, 0), (15, 15), (0, 15)], np.float32).reshape(-1))
    floor.materials.append(material("motel_tile"))
    ground = bpy.data.objects.new("floor", floor)
    scene.collection.objects.link(ground)

    def light(at, power, colour, size, to):
        d = bpy.data.lights.new("l", "AREA")
        d.energy, d.color, d.size = power, colour, size
        o = bpy.data.objects.new("l", d)
        o.location = at
        o.rotation_euler = (Vector(to) - o.location).to_track_quat("-Z", "Y").to_euler()
        scene.collection.objects.link(o)
        return o

    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    scene.collection.objects.link(cam)
    scene.camera = cam
    sheets = {
        "bath": ({"tub": (0, 0, 0), "tub_tap": (0, 0, 0), "tub_broth": (0, 0, 0), "curtain": (.1, .62, .25), "mirror_frame": (1.7, .6, 1.2)}, (-.9, -2.7, 1.75), (.35, .1, .6), 46, 1.0),
        "party": ({"party_table": (0, 0, 0), "cake": (0, 0, .74), "plate": (-.45, -.18, .74), "hat": (.5, -.15, .74), "balloon": (.95, .3, 1.35), "balloon_limp": (-.95, .2, 1.0), "bunting": (0, .7, 2.0)},
                  (.35, -2.5, 1.55), (0, 0, 1.0), 48, 1.0),
        "cake": ({"cake": (0, 0, 0), "plate": (-.36, -.12, 0)}, (.12, -.75, .42), (-.04, 0, .13), 42, .12),
        "small": ({"finger": (-.09, 0, 0), "grub": (.02, 0, 0), "bag": (.16, .03, 0)}, (.02, -.36, .2), (.03, 0, .05), 40, .03),
    }
    out = os.path.join(HERE, "renders")
    os.makedirs(out, exist_ok=True)
    for name, (where, eye, look, fov, reach) in sheets.items():
        if only and name not in only:
            continue
        for key, o in parts.items():
            o.hide_render = key not in where
            if key in where:
                o.location = where[key]
        s = math.sqrt(reach)
        rig = [light((look[0] - 1.9 * s, look[1] - 1.7 * s, look[2] + 1.9 * s), 130 * reach, (1, .92, .78), .6 * s, look),
               light((look[0] + 2.1 * s, look[1] - .9 * s, look[2] + .8 * s), 50 * reach, (.6, .85, .75), .8 * s, look)]
        cam.location = eye
        cam.data.angle = math.radians(fov)
        cam.rotation_euler = (Vector(look) - cam.location).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = os.path.join(out, "motel_" + name + ".png")
        bpy.ops.render.render(write_still=True)
        print("RENDERED", scene.render.filepath)
        for l in rig:
            bpy.data.objects.remove(l)


try:
    os.makedirs(UNITY, exist_ok=True)
    made = build()
    export(made)
    if "render" in ARGS:
        render(made, ARGS[ARGS.index("render") + 1:])
except Exception:
    traceback.print_exc()
    sys.exit(1)
