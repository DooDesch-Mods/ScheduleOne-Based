"""Render proof images for the cellar group from cellar.blend (does not modify the saved .blend).

Run:  blender --background --factory-startup --python-exit-code 1 --python render_cellar.py -- [samples] [shot]

Shots (1024x1024, Cycles CPU, ONE warm point light, very dim cool ambient, grey background):
  room_a_from_arch.png   inside room_a from the arch toward the north-west corner, point light at 2 m
  tally_closeup.png      close-up of wall_tally on the north wall
  room_a_overview.png    room_a seen from above the south-east corner with the ceiling hidden by a cut
"""
import math
import os
import sys
import time

import bpy
from mathutils import Vector

ART_DIR = r"F:\Projects\Mods\Schedule1\_wt-Based-secretd\Art\SecretD\cellar"
OUT_DIR = os.path.join(ART_DIR, "renders")
RES = 1024
SAMPLES = 96
argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
if argv:
    SAMPLES = int(argv[0])
ONLY = argv[1] if len(argv) > 1 else None
WARM = (1.0, 0.70, 0.38)


def log(msg):
    print("[render] %s" % msg, flush=True)


def look_at(obj, target):
    d = Vector(target) - obj.location
    obj.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()


def setup_world(scene):
    w = bpy.data.worlds.new("cellar_world")
    w.use_nodes = True
    nt = w.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputWorld")
    mix = nt.nodes.new("ShaderNodeMixShader")
    lp = nt.nodes.new("ShaderNodeLightPath")
    grey = nt.nodes.new("ShaderNodeBackground")
    grey.inputs["Color"].default_value = (0.30, 0.30, 0.30, 1.0)
    amb = nt.nodes.new("ShaderNodeBackground")
    amb.inputs["Color"].default_value = (0.55, 0.68, 1.0, 1.0)
    amb.inputs["Strength"].default_value = 0.0
    nt.links.new(lp.outputs["Is Camera Ray"], mix.inputs["Fac"])
    nt.links.new(amb.outputs["Background"], mix.inputs[1])
    nt.links.new(grey.outputs["Background"], mix.inputs[2])
    nt.links.new(mix.outputs["Shader"], out.inputs["Surface"])
    scene.world = w


def main():
    bpy.ops.wm.open_mainfile(filepath=os.path.join(ART_DIR, "cellar.blend"))
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = SAMPLES
    scene.cycles.use_denoising = True
    try:
        scene.cycles.denoiser = "OPENIMAGEDENOISE"
    except TypeError as e:
        log("WARN denoiser unavailable: %s" % e)
    scene.cycles.max_bounces = 6
    scene.render.resolution_x = RES
    scene.render.resolution_y = RES
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.view_transform = "Standard"
    scene.display_settings.display_device = "sRGB"
    setup_world(scene)

    objs = {o.name: o for o in bpy.data.objects}
    cam_data = bpy.data.cameras.new("cam")
    cam = bpy.data.objects.new("cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam_data.clip_start = 0.05
    cam_data.clip_end = 60
    lamp_data = bpy.data.lights.new("bulb", "POINT")
    lamp = bpy.data.objects.new("bulb", lamp_data)
    scene.collection.objects.link(lamp)
    lamp_data.color = WARM
    lamp_data.shadow_soft_size = 0.06

    shots = [
        dict(name="room_a_from_arch", cam=(4.95, 0.55, 1.55), target=(0.4, 4.3, 1.25), lens=22,
             lamp=(3.0, 2.2, 2.0), power=260),
        dict(name="tally_closeup", cam=(1.43, 2.75, 1.25), target=(1.43, 4.7, 1.2), lens=35,
             lamp=(0.9, 3.3, 1.9), power=70),
        # head-lamp view: light beside the camera, 80 cm from the marks
        dict(name="tally_headlamp", cam=(1.25, 3.92, 1.45), target=(1.25, 4.72, 1.35), lens=40,
             lamp=(1.32, 3.95, 1.55), power=6),
    ]
    for shot in shots:
        if ONLY and ONLY != shot["name"]:
            continue
        for name in ("room_a", "room_a_roots", "wall_tally", "wall_b", "wall_e", "wall_f", "floor_b", "room_a_marker_ne"):
            show = name in ("room_a", "room_a_roots", "wall_tally")
            objs[name].hide_render = not show
            objs[name].hide_viewport = not show
        cam.location = shot["cam"]
        cam_data.lens = shot["lens"]
        look_at(cam, shot["target"])
        lamp.location = shot["lamp"]
        lamp_data.energy = shot["power"]
        scene.render.filepath = os.path.join(OUT_DIR, shot["name"] + ".png")
        t0 = time.time()
        bpy.ops.render.render(write_still=True)
        log("%s rendered in %.1fs -> %s" % (shot["name"], time.time() - t0, scene.render.filepath))


main()
