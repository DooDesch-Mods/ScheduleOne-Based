"""Proof renders for room_a_roots. Opens cellar.blend, never saves it. 1024x1024 Cycles CPU, warm key, cool fill,
grey background. Room frame: X east, Y north, Z up, origin at the south-west floor corner; the arch is in the south wall.

Env RR_BLEND, RR_LAYOUT (json of build_room_roots.info) and RR_OUT point it at a trial build instead.

Run: blender --background --factory-startup --python-exit-code 1 --python render_roots.py -- [samples] [shot,shot]
Shots: roots_overview, roots_player_view, roots_clump_close, roots_runner_close, roots_side_clearance, roots_plan
"""
import json
import math
import os
import sys
import time

import bpy
import numpy as np
from mathutils import Vector

ART_DIR = r"F:\Projects\Mods\Schedule1\_wt-Based-secretd\Art\SecretD\cellar"
OUT_DIR = os.environ.get("RR_OUT") or os.path.join(ART_DIR, "renders")
BLEND = os.environ.get("RR_BLEND") or os.path.join(ART_DIR, "cellar.blend")
RES = 1024
argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
SAMPLES = int(argv[0]) if argv else 64
ONLY = argv[1].split(",") if len(argv) > 1 else None
WARM = (1.0, 0.70, 0.38)
COOL = (0.55, 0.68, 1.0)
ROOM_W, ROOM_D, ROOM_H = 5.68, 4.74, 2.82
WALL_CLEAR, HEAD_CLEAR, PLAYER_H = 0.40, 1.95, 1.85
NW_CLEAR = (0.0, 2.40, 2.60, ROOM_D)


def log(msg):
    print("[render_roots] %s" % msg, flush=True)


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def flat_mat(name, rgb):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*rgb, 1.0)
    b.inputs["Roughness"].default_value = 0.8
    return m


def box(name, lo, hi, mat):
    x0, y0, z0 = lo
    x1, y1, z1 = hi
    v = [(x, y, z) for x in (x0, x1) for y in (y0, y1) for z in (z0, z1)]
    f = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    me = bpy.data.meshes.new(name)
    me.from_pydata(v, [], f)
    me.update()
    me.materials.append(mat)
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def outline(name, x0, x1, y0, y1, z, w, mat):
    """Four thin bars around a rectangle at height z."""
    return [box(name + "_s", (x0 - w, y0 - w, z), (x1 + w, y0 + w, z + w), mat),
            box(name + "_n", (x0 - w, y1 - w, z), (x1 + w, y1 + w, z + w), mat),
            box(name + "_w", (x0 - w, y0 - w, z), (x0 + w, y1 + w, z + w), mat),
            box(name + "_e", (x1 - w, y0 - w, z), (x1 + w, y1 + w, z + w), mat)]


def main():
    bpy.ops.wm.open_mainfile(filepath=BLEND)
    if os.environ.get("RR_LAYOUT"):
        with open(os.environ["RR_LAYOUT"]) as f:
            layout = json.load(f)
    else:
        with open(os.path.join(ART_DIR, "build_report.json")) as f:
            layout = json.load(f)["room_a_roots"]["layout"]
    log("blend %s, out %s" % (BLEND, OUT_DIR))
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = SAMPLES
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 6
    scene.render.resolution_x = scene.render.resolution_y = RES
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.view_transform = "Standard"
    w = bpy.data.worlds.new("w")
    w.use_nodes = True
    bg = w.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.30, 0.30, 0.30, 1.0)
    bg.inputs["Strength"].default_value = 1.0
    scene.world = w

    objs = {o.name: o for o in bpy.data.objects}
    for o in objs.values():
        o.hide_render = o.name not in ("room_a", "room_a_roots")
    cam_data = bpy.data.cameras.new("cam")
    cam = bpy.data.objects.new("cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam_data.clip_start = 0.02
    key_data = bpy.data.lights.new("key", "POINT")
    key_data.color = WARM
    key_data.shadow_soft_size = 0.05
    key = bpy.data.objects.new("key", key_data)
    fill_data = bpy.data.lights.new("fill", "POINT")
    fill_data.color = COOL
    fill_data.shadow_soft_size = 0.3
    fill = bpy.data.objects.new("fill", fill_data)
    sun_data = bpy.data.lights.new("sun", "SUN")
    sun_data.color = WARM
    sun = bpy.data.objects.new("sun", sun_data)
    for o in (key, fill, sun):
        scene.collection.objects.link(o)

    sites = layout["sites"]
    clump = next(s for s in sites if s["kind"] == "crack")
    runner = next((s for s in sites if s["kind"] == "runner"), clump)
    floor_top = layout["floor_top"]

    shots = []
    # player eye 1.65 m, in from the arch (south-east), looking across the ceiling toward the north-west corner
    shots.append(dict(name="roots_overview", cam=(4.75, 0.75, 1.65), target=(2.3, 3.0, 1.95), lens=18, ortho=None,
                      key=(3.6, 1.7, 2.0), power=140, fill=(1.8, 3.0, 1.0), fill_power=20, sun=0.0, extra=None))
    # standing in the middle of the room looking up and east
    shots.append(dict(name="roots_player_view", cam=(2.2, 1.5, 1.65), target=(3.9, 2.8, 2.1), lens=22, ortho=None,
                      key=(2.9, 1.6, 2.0), power=90, fill=(4.2, 3.4, 1.2), fill_power=14, sun=0.0, extra=None))
    cx, cy = clump["x"], clump["y"]
    shots.append(dict(name="roots_clump_close", cam=(cx - 0.55, cy - 0.75, 1.85), target=(cx, cy, 2.25), lens=35, ortho=None,
                      key=(cx - 0.45, cy - 0.35, 2.15), power=22, fill=(cx + 0.5, cy - 0.3, 1.7), fill_power=4, sun=0.0, extra=None))
    rx, ry = runner["x"], runner["y"]
    shots.append(dict(name="roots_runner_close", cam=(rx - 0.6, ry - 0.7, 1.75), target=(rx + 0.1, ry + 0.1, 2.4), lens=28,
                      ortho=None, key=(rx - 0.4, ry - 0.3, 2.2), power=30, fill=(rx + 0.6, ry - 0.2, 1.6), fill_power=5, sun=0.0,
                      extra=None))

    def side_extra():
        """Room shell hidden: floor slab, a 1.85 m player, a bar at the 1.95 m head clearance and the 0.4 m wall lines."""
        objs["room_a"].hide_render = True
        grey = flat_mat("ctx_grey", (0.35, 0.35, 0.35))
        red = flat_mat("ctx_red", (0.75, 0.08, 0.06))
        blue = flat_mat("ctx_blue", (0.15, 0.3, 0.8))
        ctx = [box("ctx_floor", (0.0, 0.0, floor_top - 0.04), (ROOM_W, ROOM_D, floor_top), grey),
               box("ctx_player", (2.6, 1.8, floor_top), (2.9, 2.0, floor_top + PLAYER_H), blue),
               box("ctx_head", (0.0, 0.0, floor_top + HEAD_CLEAR - 0.004), (ROOM_W, 0.01, floor_top + HEAD_CLEAR + 0.004), red),
               box("ctx_slab", (0.0, 0.0, ROOM_H), (ROOM_W, 0.01, ROOM_H + 0.01), grey)]
        for x in (WALL_CLEAR, ROOM_W - WALL_CLEAR):
            ctx.append(box("ctx_wall%.1f" % x, (x - 0.004, 0.0, floor_top), (x + 0.004, 0.01, ROOM_H), red))
        for x in (0.0, ROOM_W):
            ctx.append(box("ctx_box%.1f" % x, (x - 0.01, 0.0, floor_top), (x + 0.01, 0.01, ROOM_H + 0.01), grey))
        return ctx

    shots.append(dict(name="roots_side_clearance", cam=(ROOM_W / 2, -6.0, 1.45), target=(ROOM_W / 2, 0.0, 1.45), lens=None,
                      ortho=6.0, key=None, power=0, fill=None, fill_power=0, sun=4.0, extra=side_extra))

    def plan_extra():
        """Seen from above with the shell hidden: the box outline, the 0.4 m wall line and the north-west corner."""
        objs["room_a"].hide_render = True
        grey = flat_mat("ctx_grey", (0.12, 0.12, 0.12))
        red = flat_mat("ctx_red", (0.75, 0.08, 0.06))
        blue = flat_mat("ctx_blue", (0.15, 0.3, 0.8))
        ctx = outline("ctx_box", 0.0, ROOM_W, 0.0, ROOM_D, 2.9, 0.012, grey)
        ctx += outline("ctx_clear", WALL_CLEAR, ROOM_W - WALL_CLEAR, WALL_CLEAR, ROOM_D - WALL_CLEAR, 2.9, 0.008, red)
        ctx += outline("ctx_nw", NW_CLEAR[0], NW_CLEAR[1], NW_CLEAR[2], NW_CLEAR[3], 2.91, 0.008, blue)
        ctx.append(box("ctx_arch", (4.28, -0.05, 2.9), (5.48, 0.0, 2.92), grey))
        return ctx

    shots.append(dict(name="roots_plan", cam=(ROOM_W / 2, ROOM_D / 2, 6.0), target=(ROOM_W / 2, ROOM_D / 2 + 1e-4, 0.0),
                      lens=None, ortho=6.2, key=None, power=0, fill=None, fill_power=0, sun=4.0, extra=plan_extra))

    for shot in shots:
        if ONLY and shot["name"] not in ONLY:
            continue
        objs["room_a"].hide_render = False
        ctx = shot["extra"]() if shot["extra"] else []
        cam.location = shot["cam"]
        look_at(cam, shot["target"])
        if shot["ortho"]:
            cam_data.type = "ORTHO"
            cam_data.ortho_scale = shot["ortho"]
        else:
            cam_data.type = "PERSP"
            cam_data.lens = shot["lens"]
        key_data.energy = shot["power"]
        fill_data.energy = shot["fill_power"]
        if shot["key"]:
            key.location = shot["key"]
        if shot["fill"]:
            fill.location = shot["fill"]
        sun_data.energy = shot["sun"]
        sun.rotation_euler = (math.radians(35), math.radians(-20), math.radians(30))
        bg.inputs["Strength"].default_value = 1.0 if shot["sun"] else 0.0
        scene.render.filepath = os.path.join(OUT_DIR, shot["name"] + ".png")
        t0 = time.time()
        bpy.ops.render.render(write_still=True)
        log("%s rendered in %.1fs -> %s" % (shot["name"], time.time() - t0, scene.render.filepath))
        for o in ctx:
            bpy.data.objects.remove(o, do_unlink=True)


main()
