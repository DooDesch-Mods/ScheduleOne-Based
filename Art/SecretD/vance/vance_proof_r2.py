"""Round-2 proof renders (Cycles, 1024 px, one warm light each).

Run: blender.exe -b vance.blend --python vance_proof_r2.py -- [only=name,name]
Writes into ./renders_r2: face_45cm, kneel_f045_3m_side, kneel_f045_3m_back34, standup_f036_front.
"""
import sys, os, math
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy, bmesh
from mathutils import Vector, Quaternion
from vance_common import *

args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
only = None
for a in args:
    if a.startswith("only="):
        only = set(a[5:].split(","))
OUT = os.path.join(ART, "renders_r2")
os.makedirs(OUT, exist_ok=True)
sc = bpy.context.scene
sc.render.engine = "CYCLES"
sc.cycles.device = "CPU"
sc.cycles.samples = 64
sc.cycles.use_denoising = True
sc.render.resolution_x = sc.render.resolution_y = 1024
sc.render.image_settings.file_format = "PNG"
sc.view_settings.view_transform = "Standard"
w = bpy.data.worlds.new("proof_world")
w.use_nodes = True
bg = w.node_tree.nodes["Background"]
bg.inputs["Color"].default_value = (0.20, 0.20, 0.21, 1)
bg.inputs["Strength"].default_value = 0.10
sc.world = w
arm = bpy.data.objects["Armature"]

cd = bpy.data.cameras.new("proof_cam")
cam = bpy.data.objects.new("proof_cam", cd)
sc.collection.objects.link(cam)
sc.camera = cam
light = None


def set_light(kind, loc, energy, color, size=0.8, target=None):
    global light
    if light is not None:
        bpy.data.objects.remove(light)
    ld = bpy.data.lights.new("warm", kind)
    ld.energy = energy
    ld.color = color
    if kind == "AREA":
        ld.size = size
    if kind == "POINT":
        ld.shadow_soft_size = 0.05
    light = bpy.data.objects.new("warm", ld)
    sc.collection.objects.link(light)
    light.location = loc
    if target is not None:
        light.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()


def point(cam_loc, target, lens=50, ortho=None):
    cam.location = cam_loc
    cam.rotation_euler = (Vector(target) - Vector(cam_loc)).to_track_quat("-Z", "Y").to_euler()
    if ortho:
        cd.type = "ORTHO"
        cd.ortho_scale = ortho
    else:
        cd.type = "PERSP"
        cd.lens = lens
        cd.sensor_width = 36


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


def slab(name, loc, size, col):
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bm.to_mesh(me)
    ob = bpy.data.objects.new(name, me)
    ob.location = loc
    ob.scale = size
    sc.collection.objects.link(ob)
    mt = bpy.data.materials.new(name)
    mt.use_nodes = True
    mt.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (*col, 1)
    mt.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.9
    me.materials.append(mt)
    return ob


floor = slab("proof_floor", (0, 0, -0.02), (4.0, 4.0, 0.04), (0.28, 0.28, 0.29))
wall = slab("proof_wall", (0, -0.575, 1.0), (3.0, 0.04, 2.4), (0.34, 0.33, 0.31))   # front face at y = -0.555
wall.hide_render = True

# ---- face at 45 cm, one warm point light below (the scare light) -------------------------------------
set_pose(None, 0)
floor.hide_render = True
face_y = -0.135                      # front surface of the face
set_light("POINT", (0.0, face_y - 0.30, 1.50), 11, (1.0, 0.62, 0.30), target=(0, face_y, 1.78))
point((0.0, face_y - 0.45, 1.775), (0, face_y, 1.775), lens=35)
render("face_45cm")
set_light("POINT", (0.18, face_y - 0.40, 1.95), 12, (1.0, 0.72, 0.45), target=(0, face_y, 1.78))
render("face_45cm_front_light")

# ---- kneel frame 45 from 3 m, one warm light ----------------------------------------------------------
floor.hide_render = False
wall.hide_render = False
set_pose("kneel_scratch", 45)
bg.inputs["Strength"].default_value = 0.25
set_light("AREA", (2.3, 0.4, 2.0), 200, (1.0, 0.66, 0.36), size=0.7, target=(0, -0.2, 0.9))
point((3.0, 0.0, 0.95), (0, -0.2, 0.85), lens=45)
render("kneel_f045_3m_side")
set_light("AREA", (1.6, 1.6, 2.0), 200, (1.0, 0.66, 0.36), size=0.7, target=(0, -0.2, 0.9))
point((1.4, 2.65, 1.15), (0, -0.2, 0.85), lens=40)
render("kneel_f045_3m_back34")

# ---- stand-up last frame, front ----------------------------------------------------------------------
wall.hide_render = True
set_pose("stand_up", 36)
set_light("AREA", (-1.2, -2.2, 2.4), 230, (1.0, 0.66, 0.36), size=0.8, target=(0, 0, 1.0))
point((0.0, -3.4, 1.0), (0, 0, 0.98), lens=50)
render("standup_f036_front")
log("proof r2 done")
