# Builds the rent mouth of the first trip and exports it:
#   blender -b --python-exit-code 1 -P Art/SecretD/mouth/build_mouth.py -- [render]
# Needs the textures of mouth_tex.py in Unity/CursedShaders/Assets/SecretD/mouth.
# Objects: mouth (flesh, teeth, needles, drool, bills), mouth_tongue, mouth_eye (origin in its centre, the iris looks along
# -y), mouth_veins, mouth_strips. Shape keys: open, snarl, blink, chew, gulp, pulse, and tongue on mouth_tongue.
# Origin: the middle of the mouth on the wall's face; the front looks along -y.
import json
import os
import sys
import traceback

import bpy
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
UNITY = os.path.join(ROOT, "Unity", "CursedShaders", "Assets", "SecretD", "mouth")
sys.path.insert(0, HERE)
import mouth_shape as M
from mouth_shape import Pose

ARGS = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
AROUND = 256

# smoothness, metallic, emission
LOOK = {
    "mouth_skin": (.48, 0, [0, 0, 0]), "mouth_wet": (.86, 0, [0, 0, 0]), "mouth_tooth": (.72, 0, [0, 0, 0]),
    "mouth_tongue": (.84, 0, [0, 0, 0]), "mouth_eye": (.95, 0, [0, 0, 0]), "mouth_vein": (.62, 0, [0, 0, 0]),
    "mouth_paper": (.08, 0, [0, 0, 0]), "mouth_wall": (.10, 0, [0, 0, 0]), "mouth_bill": (.35, 0, [0, 0, 0]),
    "mouth_gold": (.85, .55, [.05, .03, 0]), "mouth_drool": (.96, 0, [0, 0, 0]),
}
KEYS = {
    "open": (Pose(), Pose(open=1)), "snarl": (Pose(), Pose(snarl=1)), "blink": (Pose(), Pose(blink=1)),
    "chew": (Pose(), Pose(chew=1)), "gulp": (Pose(), Pose(gulp=1)), "pulse": (Pose(), Pose(pulse=1)),
}


def material(name):
    found = bpy.data.materials.get(name)
    if found:
        return found
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nodes, links = mat.node_tree.nodes, mat.node_tree.links
    bsdf = nodes["Principled BSDF"]
    smoothness, metallic, _ = LOOK[name]
    bsdf.inputs["Roughness"].default_value = 1 - smoothness
    bsdf.inputs["Metallic"].default_value = metallic
    path = os.path.join(UNITY, name + "_albedo.png")
    if os.path.exists(path):
        tex = nodes.new("ShaderNodeTexImage")
        tex.image = bpy.data.images.load(path)
        links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    else:
        bsdf.inputs["Base Color"].default_value = (.42, .33, .06, 1)
    path = os.path.join(UNITY, name + "_normal.png")
    if os.path.exists(path):
        tex = nodes.new("ShaderNodeTexImage")
        tex.image = bpy.data.images.load(path)
        tex.image.colorspace_settings.name = "Non-Color"
        node = nodes.new("ShaderNodeNormalMap")
        links.new(tex.outputs["Color"], node.inputs["Color"])
        links.new(node.outputs["Normal"], bsdf.inputs["Normal"])
    return mat


class Part:
    """Grids of quads with one UV per corner, collected into one mesh; points come from a function of the pose."""

    def __init__(self, name):
        self.name, self.makers, self.faces, self.uvs, self.slots, self.names, self.count = name, [], [], [], [], [], 0

    def grid(self, make, shape, uv, mat, closed, flip=False, slot_of=None):
        """make(pose) -> (a, b, 3); closed: the first axis wraps. uv(i, j) -> (u, v), i may be the wrap index."""
        a, b = shape
        base = self.count
        for i in range(a if closed else a - 1):
            for j in range(b - 1):
                k = (i + 1) % a
                quad = [(i, j, i), (k, j, i + 1), (k, j + 1, i + 1), (i, j + 1, i)]
                if flip:
                    quad.reverse()
                self.faces.append([base + q[0] * b + q[1] for q in quad])
                name = slot_of(j) if slot_of else mat
                self.uvs.append([uv(q[2], q[1], name) for q in quad])
                if name not in self.names:
                    self.names.append(name)
                self.slots.append(self.names.index(name))
        self.makers.append(make)
        self.count += a * b

    def points(self, pose):
        return np.concatenate([m(pose).reshape(-1, 3) for m in self.makers])

    def build(self, keys, origin=None):
        origin = np.zeros(3) if origin is None else origin
        base = self.points(Pose()) - origin
        mesh = bpy.data.meshes.new(self.name)
        mesh.from_pydata(base.tolist(), [], self.faces)
        for name in self.names:
            mesh.materials.append(material(name))
        mesh.polygons.foreach_set("material_index", self.slots)
        mesh.polygons.foreach_set("use_smooth", [True] * len(self.faces))
        layer = mesh.uv_layers.new(name="UVMap")
        layer.data.foreach_set("uv", np.array(self.uvs, dtype=np.float32).reshape(-1))
        obj = bpy.data.objects.new(self.name, mesh)
        obj.location = origin
        bpy.context.scene.collection.objects.link(obj)
        if keys:
            obj.shape_key_add(name="Basis", from_mix=False)
            for name, (a, b) in keys.items():
                moved = base + self.points(b) - self.points(a)
                if np.abs(moved - base).max() < 1e-5:
                    continue
                key = obj.shape_key_add(name=name, from_mix=False)
                key.data.foreach_set("co", moved.astype(np.float32).reshape(-1))
        mesh.validate(clean_customdata=False)
        size = base.max(0) - base.min(0)
        print("PART", self.name, "verts", len(mesh.vertices), "tris", 2 * len(mesh.polygons), "size", np.round(size, 3), self.names,
              [k.name for k in mesh.shape_keys.key_blocks][1:] if mesh.shape_keys else [])
        return obj


def ribbon_uv(a, b):
    return lambda i, j, _: (i / a, j / (b - 1))


def build():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    parts = []
    mouth = Part("mouth")
    rings = np.arange(M.RING_COUNT, dtype=float)
    last = M.RING_COUNT - 1

    def flesh_uv(i, j, name):
        if name == "mouth_skin":
            return i / AROUND, j / M.SPLIT_RING
        return i / AROUND, (j - M.SPLIT_RING) / (last - M.SPLIT_RING)

    mouth.grid(lambda pose: M.flesh(AROUND, rings, pose), (AROUND, M.RING_COUNT), flesh_uv, None, True,
               slot_of=lambda j: "mouth_skin" if j < M.SPLIT_RING else "mouth_wet")
    for tooth in M.TEETH:
        local, uv = M.tooth_local(tooth)
        a, b = local.shape[:2]
        x, y = tooth.variant % 4, tooth.variant // 4
        mat = "mouth_gold" if tooth.gold else "mouth_tooth"
        mouth.grid(lambda pose, tooth=tooth, local=local: M.tooth_place(tooth, local, pose), (a, b),
                   lambda i, j, _, a=a, b=b, x=x, y=y: ((x + .004 + .992 * i / a) / 4, (y + .004 + .992 * j / (b - 1)) / 4), mat, True)
    for n in M.make_needles():
        a, b = M.needle(n, Pose())[0].shape[:2]
        x, y = n[4] % 4, n[4] // 4
        mouth.grid(lambda pose, n=n: M.needle(n, pose)[0], (a, b),
                   lambda i, j, _, a=a, b=b, x=x, y=y: ((x + .004 + .992 * i / a) / 4, (y + .004 + .992 * j / (b - 1)) / 4), "mouth_tooth", True)
    for d in M.make_drool():
        a, b = M.drool(d, Pose())[0].shape[:2]
        mouth.grid(lambda pose, d=d: M.drool(d, pose)[0], (a, b), ribbon_uv(a, b), "mouth_drool", True)
    for d in M.make_bills():
        a, b = M.bill(d, Pose())[0].shape[:2]
        for flip in (False, True):
            mouth.grid(lambda pose, d=d: M.bill(d, pose)[0], (a, b), lambda i, j, _, a=a, b=b: (i / (a - 1), j / (b - 1)), "mouth_bill", False, flip=flip)
    parts.append(mouth.build(KEYS))

    tongue = Part("mouth_tongue")
    a, b = M.tongue(Pose())[0].shape[:2]
    tongue.grid(lambda pose: M.tongue(pose)[0], (a, b), ribbon_uv(a, b), "mouth_tongue", True)
    parts.append(tongue.build({"open": KEYS["open"], "tongue": (Pose(open=1), Pose(open=1, tongue=1))}))

    eye = Part("mouth_eye")
    a, b = 40, 28

    def ball(_):
        u, v = np.meshgrid(np.arange(a) * M.TAU / a, np.linspace(0, 1, b), indexing="ij")
        polar = (1 - v) * np.pi
        # The cornea stands out a little.
        r = M.EYE_RADIUS * (1 + .055 * M.bump(polar, 0, .42))
        return np.stack([np.sin(polar) * np.cos(u) * r, -np.cos(polar) * r, np.sin(polar) * np.sin(u) * r], -1) + M.EYE_AT

    eye.grid(ball, (a, b), ribbon_uv(a, b), "mouth_eye", True)
    parts.append(eye.build(None, M.EYE_AT))

    veins = Part("mouth_veins")
    for v in M.make_veins():
        p, uv = M.vein(v, Pose())
        veins.grid(lambda pose, v=v: M.vein(v, pose)[0], p.shape[:2], lambda i, j, _, uv=uv: tuple(uv[i, j]), "mouth_vein", False)
    parts.append(veins.build({"pulse": KEYS["pulse"]}))

    strips = Part("mouth_strips")
    for s in M.make_strips():
        p, flat = M.strip(s)
        # The printed side carries its place on the wall in metres; the game lays the room's own wallpaper on it.
        strips.grid(lambda _, p=p: p, p.shape[:2], lambda i, j, _, f=flat: (f[i, j, 0], f[i, j, 2]), "mouth_wall", False, flip=True)
        back = p + np.array([0, .0008, 0])
        strips.grid(lambda _, p=back: p, p.shape[:2], lambda i, j, _: (i / 8, j / 14), "mouth_paper", False)
    parts.append(strips.build(None))
    # Normals: the flesh must face the viewer.
    n = np.array([0., 0, 0])
    for poly in parts[0].data.polygons[:AROUND * 12]:
        n += np.array(poly.normal)
    print("FACING flesh", np.round(n / np.linalg.norm(n), 2), "veins", round(sum(p.normal.y for p in parts[3].data.polygons), 1),
          "tooth", "checked in the render")
    return parts


def export(parts):
    bpy.ops.object.select_all(action="DESELECT")
    for o in parts:
        o.select_set(True)
    path = os.path.join(UNITY, "mouth.fbx")
    # No baked axis transform: it does not reach the shape keys.
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, global_scale=1.0, apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL",
                             axis_forward="-Z", axis_up="Y", bake_space_transform=False, object_types={"MESH"}, use_mesh_modifiers=False,
                             mesh_smooth_type="FACE", use_tspace=False, add_leaf_bones=False, bake_anim=False, use_custom_props=False,
                             path_mode="AUTO", embed_textures=False)
    print("EXPORTED", path, os.path.getsize(path))
    table = {k: {"smoothness": s, "metallic": m, "emission": e} for k, (s, m, e) in LOOK.items()}
    with open(os.path.join(HERE, "materials.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(table, f, indent=1)
        f.write("\n")


def render(parts, only):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 48
    scene.cycles.use_denoising = True
    # The graphics card belongs to the running game.
    scene.cycles.device = "CPU"
    scene.render.threads_mode = "FIXED"
    scene.render.threads = 8
    scene.render.resolution_x, scene.render.resolution_y = 1100, 900
    scene.view_settings.view_transform = "Standard"
    world = bpy.data.worlds.new("w")
    scene.world = world
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (.05, .045, .03, 1)

    def quad(points, mat):
        m = bpy.data.meshes.new("wall")
        m.from_pydata(points, [], [list(range(i, i + 4)) for i in range(0, len(points), 4)])
        o = bpy.data.objects.new("wall", m)
        m.materials.append(material(mat))
        scene.collection.objects.link(o)

    x, z, far, low, high = .42, .42, 1.6, -1.5, 1.6
    quad([(-far, 0, low), (-x, 0, low), (-x, 0, high), (-far, 0, high), (x, 0, low), (far, 0, low), (far, 0, high), (x, 0, high),
          (-x, 0, z), (x, 0, z), (x, 0, high), (-x, 0, high), (-x, 0, low), (x, 0, low), (x, 0, -z), (-x, 0, -z),
          (-far, -.03, low), (far, -.03, low), (far, -.03, -.45), (-far, -.03, -.45)], "mouth_wall")

    def light(at, power, colour, size):
        d = bpy.data.lights.new("l", "AREA")
        d.energy, d.color, d.size = power, colour, size
        o = bpy.data.objects.new("l", d)
        o.location = at
        import mathutils
        o.rotation_euler = (mathutils.Vector((0, 0, 0)) - o.location).to_track_quat("-Z", "Y").to_euler()
        scene.collection.objects.link(o)

    light((-1.5, -1.9, 1.5), 55, (1, .86, .62), .5)
    light((1.6, -1.3, -.2), 14, (.55, .75, 1), .6)
    light((0, -1.6, .1), 9, (1, .9, .8), .2)
    cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
    scene.collection.objects.link(cam)
    scene.camera = cam
    import mathutils
    shots = {
        "idle": (dict(open=.10, snarl=.7), (.0, -1.9, .08), 38),
        "open": (dict(open=.85, snarl=.4, tongue=0), (-.35, -1.7, .10), 38),
        "tongue": (dict(open=.95, snarl=.3, tongue=1, pulse=.6), (.75, -1.55, .15), 38),
        "close": (dict(open=.8, snarl=.5), (.12, -.85, .06), 42),
    }
    out = os.path.join(HERE, "renders")
    os.makedirs(out, exist_ok=True)
    for name, (keys, eye_at, fov) in shots.items():
        if only and name not in only:
            continue
        for o in parts:
            if o.data.shape_keys:
                for k in o.data.shape_keys.key_blocks:
                    k.value = keys.get(k.name, 0)
        cam.location = eye_at
        cam.data.angle = np.radians(fov)
        cam.rotation_euler = (mathutils.Vector((0, 0, -.02)) - cam.location).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = os.path.join(out, "mouth_" + name + ".png")
        bpy.ops.render.render(write_still=True)
        print("RENDERED", scene.render.filepath)
    for o in parts:
        if o.data.shape_keys:
            for k in o.data.shape_keys.key_blocks:
                k.value = 0


try:
    os.makedirs(UNITY, exist_ok=True)
    made = build()
    export(made)
    if "render" in ARGS:
        render(made, ARGS[ARGS.index("render") + 1:])
except Exception:
    traceback.print_exc()
    sys.exit(1)
