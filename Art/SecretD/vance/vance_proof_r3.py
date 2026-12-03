"""Round-3 proof renders with Backface Culling ON for every material (what Unity URP shows).

Run: blender.exe -b vance.blend --python vance_proof_r3.py
Writes into ./renders_r3: standing_front, standing_chest_close, standing_hips_close, kneel_34front, kneel_34front_hips.
The wall is hidden for the front views so the camera can look at the kneeling body from the room side.
"""
import sys, os, math
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy
from mathutils import Vector, Quaternion
from vance_common import *

OUT = os.path.join(ART, "renders_r3")
os.makedirs(OUT, exist_ok=True)
sc = bpy.context.scene
engine = "BLENDER_EEVEE"
for cand in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT"):
    try:
        sc.render.engine = cand
        engine = cand
        break
    except TypeError:
        continue
log("engine", sc.render.engine)
sc.render.resolution_x = sc.render.resolution_y = 1024
sc.render.image_settings.file_format = "PNG"
sc.view_settings.view_transform = "Standard"
for m in bpy.data.materials:
    m.use_backface_culling = True
    log("backface culling on", m.name)
w = bpy.data.worlds.new("proof_world")
w.use_nodes = True
bg = w.node_tree.nodes["Background"]
bg.inputs["Color"].default_value = (0.35, 0.35, 0.37, 1)
bg.inputs["Strength"].default_value = 0.6
sc.world = w
arm = bpy.data.objects["Armature"]

cd = bpy.data.cameras.new("proof_cam")
cam = bpy.data.objects.new("proof_cam", cd)
sc.collection.objects.link(cam)
sc.camera = cam


def add_light(name, kind, loc, energy, color, target):
    ld = bpy.data.lights.new(name, kind)
    ld.energy = energy
    ld.color = color
    if kind == "AREA":
        ld.size = 1.2
    ob = bpy.data.objects.new(name, ld)
    sc.collection.objects.link(ob)
    ob.location = loc
    ob.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
    return ob


key = add_light("key", "AREA", (-1.5, -2.5, 2.3), 300, (1.0, 0.82, 0.62), (0, 0, 1.0))
fill = add_light("fill", "AREA", (2.0, -2.0, 1.0), 90, (0.7, 0.8, 1.0), (0, 0, 1.0))


def point(cam_loc, target, lens=50):
    cam.location = cam_loc
    cam.rotation_euler = (Vector(target) - Vector(cam_loc)).to_track_quat("-Z", "Y").to_euler()
    cd.type = "PERSP"
    cd.lens = lens
    cd.sensor_width = 36


def render(name):
    sc.render.filepath = os.path.join(OUT, name + ".png")
    bpy.ops.render.render(write_still=True)
    log("rendered", sc.render.filepath)


def set_pose(action, frame):
    arm.animation_data.action = bpy.data.actions[action]
    sc.frame_set(frame)


import bmesh
me = bpy.data.meshes.new("floor")
bm = bmesh.new()
bmesh.ops.create_cube(bm, size=1.0)
bm.to_mesh(me)
floor = bpy.data.objects.new("proof_floor", me)
floor.location = (0, 0, -0.02)
floor.scale = (4, 4, 0.04)
sc.collection.objects.link(floor)
mt = bpy.data.materials.new("floor_m")
mt.use_nodes = True
mt.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.3, 0.3, 0.31, 1)
me.materials.append(mt)

# standing (stand_up last frame), front
set_pose("stand_up", 36)
point((0.0, -3.2, 1.0), (0, 0, 0.98), lens=50)
render("standing_front")
point((0.0, -1.1, 1.38), (0, 0, 1.38), lens=50)
render("standing_chest_close")
point((0.0, -1.2, 0.82), (0, 0, 0.82), lens=50)
render("standing_hips_close")

# kneeling frame 45, 3/4 front from the room side (wall not drawn)
set_pose("kneel_scratch", 45)
key.location = (-1.2, -2.4, 2.2)
key.rotation_euler = (Vector((0, -0.2, 0.9)) - key.location).to_track_quat("-Z", "Y").to_euler()
point((1.6, -2.3, 1.15), (0, -0.2, 0.8), lens=45)
render("kneel_34front")
point((0.7, -1.25, 0.85), (0, -0.2, 0.8), lens=45)
render("kneel_34front_hips")
log("proof r3 done")
