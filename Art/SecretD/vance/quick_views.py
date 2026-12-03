"""Fast Workbench review renders of vance.blend (geometry only). Usage: blender -b vance.blend --python quick_views.py -- <outdir> [frame action]"""
import sys, os, math
import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
out = argv[0]
os.makedirs(out, exist_ok=True)
sc = bpy.context.scene
sc.render.engine = "BLENDER_WORKBENCH"
sc.render.resolution_x = sc.render.resolution_y = 900
sc.display.shading.light = "STUDIO"
sc.display.shading.color_type = "OBJECT"
sc.display.shading.show_cavity = False
sc.world = bpy.data.worlds.new("w")
sc.world.color = (0.2, 0.2, 0.22)
cols = {"vance_body": (0.62, 0.68, 0.55, 1), "vance_shirt": (0.8, 0.75, 0.55, 1), "vance_robe": (0.35, 0.4, 0.55, 1),
        "vance_hair": (0.1, 0.07, 0.05, 1), "vance_lamp": (0.7, 0.7, 0.2, 1)}
for n, c in cols.items():
    if n in bpy.data.objects:
        bpy.data.objects[n].color = c
hide = [h for h in argv[1:] if h.startswith("hide=")]
for h in hide:
    for n in h[5:].split(","):
        bpy.data.objects[n].hide_render = True
cd = bpy.data.cameras.new("c")
cd.type = "ORTHO"
cam = bpy.data.objects.new("c", cd)
sc.collection.objects.link(cam)
sc.camera = cam


def shot(name, loc, tgt, scale):
    cd.ortho_scale = scale
    cam.location = loc
    cam.rotation_euler = (Vector(tgt) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
    sc.render.filepath = os.path.join(out, name)
    bpy.ops.render.render(write_still=True)


shot("front.png", (0, -6, 0.95), (0, 0, 0.95), 2.2)
shot("side.png", (6, 0, 0.95), (0, 0, 0.95), 2.2)
shot("face.png", (0, -3, 1.74), (0, 0, 1.74), 0.42)
shot("face34.png", (2.0, -2.5, 1.74), (0, 0, 1.74), 0.42)
shot("hand.png", (0.72, -3, 1.36), (0.72, 0, 1.36), 0.28)
shot("handtop.png", (0.72, 0, 3), (0.72, 0, 1.36), 0.28)
shot("foot.png", (3, 0, 0.1), (0, 0, 0.1), 0.45)
shot("top.png", (0, 0, 5), (0, 0, 1), 2.0)
