"""Workbench pose check: blender -b vance.blend --python pose_views.py -- <outdir> <action:frame> [<action:frame> ...]"""
import sys, os, math
import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:]
out = argv[0]
os.makedirs(out, exist_ok=True)
sc = bpy.context.scene
sc.render.engine = "BLENDER_WORKBENCH"
sc.render.resolution_x = sc.render.resolution_y = 800
sc.display.shading.light = "STUDIO"
sc.display.shading.color_type = "OBJECT"
sc.display.shading.show_cavity = False
sc.world = bpy.data.worlds.new("w")
sc.world.color = (0.2, 0.2, 0.22)
cols = {"vance_body": (0.62, 0.68, 0.55, 1), "vance_shirt": (0.8, 0.75, 0.55, 1), "vance_robe": (0.35, 0.4, 0.55, 1),
        "vance_hair": (0.1, 0.07, 0.05, 1), "vance_lamp": (0.7, 0.7, 0.2, 1)}
for n, c in cols.items():
    bpy.data.objects[n].color = c
# wall and floor
for nm, loc, dim, col in (("wall", (0, -0.555, 0.9), (2.0, 0.01, 1.8), (0.55, 0.5, 0.45, 1)),
                          ("floor", (0, 0, -0.01), (2.0, 1.6, 0.01), (0.3, 0.3, 0.3, 1))):
    me = bpy.data.meshes.new(nm)
    import bmesh
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bm.to_mesh(me)
    ob = bpy.data.objects.new(nm, me)
    ob.location = loc
    ob.scale = dim
    ob.color = col
    sc.collection.objects.link(ob)
arm = bpy.data.objects["Armature"]
cd = bpy.data.cameras.new("c")
cd.type = "ORTHO"
cam = bpy.data.objects.new("c", cd)
sc.collection.objects.link(cam)
sc.camera = cam
for item in argv[1:]:
    act, fr = item.split(":")
    arm.animation_data.action = bpy.data.actions[act]
    sc.frame_set(int(fr))
    for view, loc, tgt, scale in (("side", (6, 0, 0.8), (0, 0, 0.8), 2.1), ("front", (0, -6, 0.9), (0, 0, 0.9), 2.1)):
        cd.ortho_scale = scale
        cam.location = loc
        cam.rotation_euler = (Vector(tgt) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
        if view == "front":
            bpy.data.objects["wall"].hide_render = True
        else:
            bpy.data.objects["wall"].hide_render = False
        sc.render.filepath = os.path.join(out, "%s_%03d_%s.png" % (act, int(fr), view))
        bpy.ops.render.render(write_still=True)
print("done")
