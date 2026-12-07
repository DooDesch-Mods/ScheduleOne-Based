"""Stage 5: proof renders (Cycles, 1024 px, dim warm key + cool fill, neutral grey background).

Run: blender.exe -b vance.blend --python vance_proof.py -- [only=name,name]
Writes into ./renders: front, side, face_closeup, front_ghost, kneel_f000_side, kneel_f045_side, standup_f036_side.
"""
import sys, os, math
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy
from mathutils import Vector, Matrix, Quaternion
from vance_common import *

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
only = None
for a in args:
    if a.startswith("only="):
        only = set(a[5:].split(","))
OUT = os.path.join(ART, "renders")
os.makedirs(OUT, exist_ok=True)
sc = bpy.context.scene
sc.render.engine = "CYCLES"
sc.cycles.device = "CPU"
sc.cycles.samples = 48
sc.cycles.use_denoising = True
sc.render.resolution_x = sc.render.resolution_y = 1024
sc.render.image_settings.file_format = "PNG"
sc.view_settings.view_transform = "Standard"
w = bpy.data.worlds.new("proof_world")
w.use_nodes = True
bg = w.node_tree.nodes["Background"]
bg.inputs["Color"].default_value = (0.20, 0.20, 0.21, 1)
bg.inputs["Strength"].default_value = 0.55
sc.world = w
arm = bpy.data.objects["Armature"]


def add_light(name, kind, loc, energy, color, size=0.6, target=(0, 0, 1.0)):
    ld = bpy.data.lights.new(name, kind)
    ld.energy = energy
    ld.color = color
    if kind == "AREA":
        ld.size = size
    ob = bpy.data.objects.new(name, ld)
    sc.collection.objects.link(ob)
    ob.location = loc
    ob.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
    return ob


lights = [
    add_light("key_warm", "AREA", (-1.6, -2.4, 2.4), 260, (1.0, 0.70, 0.42), 0.8),
    add_light("fill_cool", "AREA", (2.2, -1.8, 1.2), 70, (0.55, 0.68, 1.0), 1.2),
]
cd = bpy.data.cameras.new("proof_cam")
cam = bpy.data.objects.new("proof_cam", cd)
sc.collection.objects.link(cam)
sc.camera = cam


def point(cam_loc, target, ortho=None, lens=70):
    cam.location = cam_loc
    cam.rotation_euler = (Vector(target) - Vector(cam_loc)).to_track_quat("-Z", "Y").to_euler()
    if ortho:
        cd.type = "ORTHO"
        cd.ortho_scale = ortho
    else:
        cd.type = "PERSP"
        cd.lens = lens


def set_lights_for(target):
    for lt in lights:
        pass


def render(name):
    if only and name not in only:
        return
    sc.render.filepath = os.path.join(OUT, name + ".png")
    bpy.ops.render.render(write_still=True)
    log("rendered", sc.render.filepath)


def set_pose(action, frame):
    if action is None:
        arm.animation_data.action = None
        for pb in arm.pose.bones:
            pb.rotation_quaternion = Quaternion((1, 0, 0, 0))
            pb.location = Vector((0, 0, 0))
    else:
        arm.animation_data.action = bpy.data.actions[action]
    sc.frame_set(frame)


# floor and wall (for the kneel shots)
def plane(name, loc, size, rot, col):
    me = bpy.data.meshes.new(name)
    import bmesh
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bm.to_mesh(me)
    ob = bpy.data.objects.new(name, me)
    ob.location = loc
    ob.rotation_euler = rot
    ob.scale = size
    sc.collection.objects.link(ob)
    mt = bpy.data.materials.new(name)
    mt.use_nodes = True
    mt.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (*col, 1)
    mt.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.9
    me.materials.append(mt)
    return ob


floor = plane("proof_floor", (0, 0, -0.02), (3.0, 3.0, 0.04), (0, 0, 0), (0.28, 0.28, 0.29))
wall = plane("proof_wall", (0, -0.575, 1.0), (2.0, 0.04, 2.0), (0, 0, 0), (0.34, 0.33, 0.31))
wall.hide_render = True

# ---- rest pose ---------------------------------------------------------------------------------------
set_pose(None, 0)
floor.hide_render = False
point((0, -7, 0.95), (0, 0, 0.95), ortho=2.2)
render("front")
point((7, 0, 0.95), (0, 0, 0.95), ortho=2.2)
render("side")
point((0.0, -0.62, 1.745), (0, 0, 1.745), lens=50)
render("face_closeup")

# ---- ghost: the game's own body as a transparent overlay ----------------------------------------------
if (not only) or "front_ghost" in only:
    before = set(bpy.data.objects.keys())
    bpy.ops.import_scene.gltf(filepath=GLB)
    new = [bpy.data.objects[n] for n in bpy.data.objects.keys() if n not in before]
    gm = bpy.data.materials.new("ghost")
    gm.use_nodes = True
    nt = gm.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    mixn = nt.nodes.new("ShaderNodeMixShader")
    tr = nt.nodes.new("ShaderNodeBsdfTransparent")
    em = nt.nodes.new("ShaderNodeEmission")
    em.inputs["Color"].default_value = (0.2, 0.75, 1.0, 1)
    em.inputs["Strength"].default_value = 1.4
    mixn.inputs["Fac"].default_value = 0.35
    nt.links.new(tr.outputs[0], mixn.inputs[1])
    nt.links.new(em.outputs[0], mixn.inputs[2])
    nt.links.new(mixn.outputs[0], out.inputs["Surface"])
    ghost_objs = []
    for o in new:
        if o.type == "MESH" and o.name.startswith(("Body_LOD0", "Face")):
            o.data.materials.clear()
            o.data.materials.append(gm)
            ghost_objs.append(o)
            # drop the armature modifier so the ghost stays in its own rest pose
        else:
            o.hide_render = True
            o.hide_viewport = True
    point((0, -7, 0.95), (0, 0, 0.95), ortho=2.2)
    bpy.data.objects["vance_robe"].hide_render = True      # the robe would hide the ghost body
    render("front_ghost")
    bpy.data.objects["vance_robe"].hide_render = False
    for o in ghost_objs:
        o.hide_render = True
    for o in new:
        o.hide_render = True

# ---- animation frames, side view ----------------------------------------------------------------------
floor.hide_render = False
wall.hide_render = False
for lt, loc in zip(lights, ((2.0, -2.2, 2.4), (-2.0, -1.8, 1.2))):
    lt.location = loc
    lt.rotation_euler = (Vector((0, 0, 0.9)) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
set_pose("kneel_scratch", 0)
point((7, 0, 0.8), (0, 0, 0.8), ortho=2.3)
render("kneel_f000_side")
set_pose("kneel_scratch", 45)
render("kneel_f045_side")
set_pose("stand_up", 36)
wall.hide_render = False
render("standup_f036_side")
log("proof done")
