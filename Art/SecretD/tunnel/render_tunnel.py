"""Proof renders for the tunnel group from tunnel.blend (the saved .blend is not modified).

Run:  blender -b --factory-startup --python-exit-code 1 --python render_tunnel.py -- [samples] [shot]

Render-only context: the cellar's concrete wall with its hole and floor (V1 view), the sewer floor and wall round the
breach panel (V3 view). Cut-away shots make back faces transparent so the inside of the single-surface tube shows.
"""
import json
import math
import os
import sys
import time
import traceback

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import tunnel_common as tc   # noqa: E402

import bpy   # noqa: E402
from mathutils import Vector   # noqa: E402

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
SAMPLES = int(argv[0]) if argv else 48
ONLY = argv[1] if len(argv) > 1 else None
WARM = (1.0, 0.72, 0.42)
COOL = (0.55, 0.68, 1.0)
log = tc.log


def look_at(obj, target):
    d = Vector(target) - obj.location
    obj.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()


def setup_world(scene):
    w = bpy.data.worlds.new("tunnel_world")
    w.use_nodes = True
    nt = w.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputWorld")
    mix = nt.nodes.new("ShaderNodeMixShader")
    lp = nt.nodes.new("ShaderNodeLightPath")
    grey = nt.nodes.new("ShaderNodeBackground")
    grey.inputs["Color"].default_value = (0.30, 0.30, 0.30, 1.0)
    amb = nt.nodes.new("ShaderNodeBackground")
    amb.inputs["Color"].default_value = (*COOL, 1.0)
    amb.inputs["Strength"].default_value = 0.02
    nt.links.new(lp.outputs["Is Camera Ray"], mix.inputs["Fac"])
    nt.links.new(amb.outputs["Background"], mix.inputs[1])
    nt.links.new(grey.outputs["Background"], mix.inputs[2])
    nt.links.new(mix.outputs["Shader"], out.inputs["Surface"])
    scene.world = w


def add_cutaway(mat):
    """Back faces -> transparent, switched by the value node 'cut'."""
    nt = mat.node_tree
    out = [n for n in nt.nodes if n.type == "OUTPUT_MATERIAL"][0]
    src = out.inputs["Surface"].links[0].from_socket
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    val = nt.nodes.new("ShaderNodeValue")
    val.name = "cut"
    val.outputs[0].default_value = 0.0
    mul = nt.nodes.new("ShaderNodeMath")
    mul.operation = "MULTIPLY"
    tr = nt.nodes.new("ShaderNodeBsdfTransparent")
    mix = nt.nodes.new("ShaderNodeMixShader")
    nt.links.new(geo.outputs["Backfacing"], mul.inputs[0])
    nt.links.new(val.outputs[0], mul.inputs[1])
    nt.links.new(mul.outputs[0], mix.inputs["Fac"])
    nt.links.new(src, mix.inputs[1])
    nt.links.new(tr.outputs["BSDF"], mix.inputs[2])
    nt.links.new(mix.outputs["Shader"], out.inputs["Surface"])


def set_cut(on):
    for m in bpy.data.materials:
        if m.node_tree and "cut" in m.node_tree.nodes:
            m.node_tree.nodes["cut"].outputs[0].default_value = 1.0 if on else 0.0


def simple_mat(name, color, emission=None, strength=0.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    b.inputs["Base Color"].default_value = (*color, 1.0)
    b.inputs["Roughness"].default_value = 0.9
    if emission:
        b.inputs["Emission Color"].default_value = (*emission, 1.0)
        b.inputs["Emission Strength"].default_value = strength
    return m


def box_obj(name, x0, x1, y0, y1, z0, z1, mat):
    v = [(x, y, z) for x in (x0, x1) for y in (y0, y1) for z in (z0, z1)]
    f = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    me = bpy.data.meshes.new(name)
    me.from_pydata(v, [], f)
    me.materials.append(mat)
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def route_line(route, mat):
    s = [i * 0.1 for i in range(int(route.s_F / 0.1) + 1)]
    import numpy as np
    S = np.array(s)
    c = route.centre(S)
    z = route.floor_z(S, 0.0) + 0.03
    cu = bpy.data.curves.new("route", "CURVE")
    cu.dimensions = "3D"
    cu.bevel_depth = 0.025
    sp = cu.splines.new("POLY")
    sp.points.add(len(S) - 1)
    for i in range(len(S)):
        sp.points[i].co = (float(c[i, 0]), float(c[i, 1]), float(z[i]) + 2.6, 1.0)
    cu.materials.append(mat)
    ob = bpy.data.objects.new("route", cu)
    bpy.context.scene.collection.objects.link(ob)
    pts = []
    for lab, p in (("A", (tc.X_A, 0, 0)), ("B", (tc.X_B, 0, 0)), ("C", (*tc.POINT_C, -1.2)), ("D", (*tc.POINT_D, -3.8)),
                   ("E", (tc.X_E, tc.Y_E, tc.Z_E)), ("F", (tc.X_F, tc.Y_E, tc.Z_E))):
        me = bpy.data.meshes.new("pt_" + lab)
        import bmesh
        bm = bmesh.new()
        bmesh.ops.create_uvsphere(bm, u_segments=12, v_segments=8, radius=0.12)
        bm.to_mesh(me)
        bm.free()
        me.materials.append(mat)
        o = bpy.data.objects.new("pt_" + lab, me)
        o.location = (p[0], p[1], p[2] + 2.6)
        bpy.context.scene.collection.objects.link(o)
        pts.append(o)
    return [ob] + pts


def main():
    bpy.ops.wm.open_mainfile(filepath=os.path.join(tc.ART_DIR, "tunnel.blend"))
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = SAMPLES
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 6
    scene.render.resolution_x = scene.render.resolution_y = 1024
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.view_transform = "Standard"
    scene.render.film_transparent = False
    setup_world(scene)
    for m in list(bpy.data.materials):
        if m.node_tree:
            add_cutaway(m)
    # bulbs glow for the camera
    bm_ = bpy.data.materials["tunnel_bulb"].node_tree.nodes["Principled BSDF"]
    bm_.inputs["Emission Strength"].default_value = 6.0
    route = tc.Route()
    RJ = json.load(open(os.path.join(tc.ART_DIR, "route.json")))
    concrete = simple_mat("ctx_concrete", (0.42, 0.41, 0.39))
    sewer = simple_mat("ctx_sewer", (0.30, 0.28, 0.26))
    red = simple_mat("ctx_route", (0.9, 0.1, 0.05), (1.0, 0.1, 0.05), 3.0)
    for m in (concrete, sewer, red):
        add_cutaway(m)
    ctx_cellar = [box_obj("ctx_wall_s", 0, 0.30, -2.5, -0.80, -0.3, 2.8, concrete), box_obj("ctx_wall_n", 0, 0.30, 0.80, 2.5, -0.3, 2.8, concrete),
                  box_obj("ctx_wall_top", 0, 0.30, -0.80, 0.80, 2.20, 2.8, concrete), box_obj("ctx_cellar_floor", -3.0, 0.0, -2.5, 2.5, -0.1, 0.0, concrete)]
    p = tc.PANEL
    ctx_sewer = [box_obj("ctx_sewer_floor", 14.70, 18.0, 4.2, 8.8, -5.3, tc.Z_E, sewer),
                 box_obj("ctx_sewer_wall_s", 14.58, 14.70, 4.2, p["y0"], -5.3, -1.8, sewer),
                 box_obj("ctx_sewer_wall_n", 14.58, 14.70, p["y1"], 8.8, -5.3, -1.8, sewer),
                 box_obj("ctx_sewer_wall_top", 14.58, 14.70, p["y0"], p["y1"], p["z1"], -1.8, sewer)]
    ctx_route = route_line(route, red)
    objs = {o.name: o for o in bpy.data.objects}
    cam_data = bpy.data.cameras.new("cam")
    cam = bpy.data.objects.new("cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam_data.clip_start = 0.02
    cam_data.clip_end = 80
    bulb_lights = []
    for i, c in enumerate(RJ["info"]["bulb_centres"]):
        ld = bpy.data.lights.new("bulb_light_%d" % i, "POINT")
        ld.color = WARM
        ld.shadow_soft_size = 0.03
        lo = bpy.data.objects.new("bulb_light_%d" % i, ld)
        lo.location = (c[0], c[1], c[2] - 0.0)
        scene.collection.objects.link(lo)
        bulb_lights.append(lo)
    key_d = bpy.data.lights.new("key", "POINT"); key_d.color = WARM; key_d.shadow_soft_size = 0.1
    key = bpy.data.objects.new("key", key_d); scene.collection.objects.link(key)
    fill_d = bpy.data.lights.new("fill", "AREA"); fill_d.color = COOL; fill_d.size = 3.0
    fill = bpy.data.objects.new("fill", fill_d); scene.collection.objects.link(fill)

    V1 = ["tunnel_alcove"]
    V2 = ["tunnel_gallery", "tunnel_timbers", "tunnel_cable", "tunnel_end_brick"] + ["tunnel_bulb_%d" % i for i in range(1, 6)]
    V3 = ["tunnel_gallery", "tunnel_timbers", "tunnel_cable", "tunnel_breach"] + ["tunnel_bulb_%d" % i for i in range(1, 6)]
    sp = RJ["info"]["tunnel_alcove"]["spoon"]["tip"]
    shots = [
        dict(name="overview_top", show=V2 + ["tunnel_alcove"], ctx=ctx_route, cut=True, ortho=17.5, cam=(7.3, 3.2, 12.0), target=(7.3, 3.2, 0.0),
             bulbs=40, key=((7, 3, 6), 6000), fill=((7, 3, 9), 900)),
        dict(name="v1_from_cellar", show=V1, ctx=ctx_cellar, cam=(-1.7, 0.25, 1.45), target=(1.45, -0.05, 0.95), lens=26,
             bulbs=0, key=((-1.2, 0.6, 2.1), 120), fill=((-2.5, -0.8, 1.5), 25)),
        dict(name="v1_spoon_closeup", show=V1, ctx=ctx_cellar, cam=(1.08, -0.52, 1.52), target=(sp[0] + 0.07, sp[1], sp[2] + 0.01), lens=45,
             bulbs=0, key=((1.0, -0.35, 1.75), 6), fill=((0.9, 0.2, 1.3), 3)),
        dict(name="v2_down_stair", show=V2, ctx=[], cam=(1.2, -0.05, 1.62), target=(5.0, 1.3, -1.3), lens=20,
             bulbs=45, key=((0.9, 0.2, 1.9), 25), fill=((0.6, 0, 1.6), 10)),
        dict(name="v2_landing_brick", show=V2, ctx=[], cam=(12.45, 6.35, -3.48), target=(14.55, 6.45, -4.05), lens=24,
             bulbs=45, key=((12.9, 6.2, -3.3), 8), fill=((12.0, 6.4, -3.6), 4)),
        dict(name="v3_from_tunnel", show=V3, ctx=ctx_sewer, cam=(12.6, 6.3, -3.5), target=(15.2, 6.45, -4.6), lens=24,
             bulbs=45, key=((15.6, 6.6, -3.6), 60), fill=((16.5, 6.0, -3.2), 30)),
        dict(name="v3_from_sewer", show=V3, ctx=ctx_sewer, cam=(16.7, 6.2, -3.6), target=(14.2, 6.45, -4.3), lens=26,
             bulbs=45, key=((16.2, 5.6, -3.0), 90), fill=((17.0, 7.2, -3.4), 40)),
        dict(name="side_elevation", show=V2 + ["tunnel_alcove"], ctx=[], cut=True, ortho=17.5, cam=(7.3, -12.0, -1.4), target=(7.3, 3.2, -1.4),
             bulbs=60, key=((7, -4, 3), 9000), fill=((7, -6, -2), 4000)),
    ]
    all_names = [n for n in objs if n.startswith("tunnel_")]
    ctx_all = ctx_cellar + ctx_sewer + ctx_route
    for shot in shots:
        if ONLY and ONLY != shot["name"]:
            continue
        for n in all_names:
            objs[n].hide_render = n not in shot["show"]
        for o in ctx_all:
            o.hide_render = o not in shot["ctx"]
        set_cut(shot.get("cut", False))
        cam.location = shot["cam"]
        if shot.get("ortho"):
            cam_data.type = "ORTHO"
            cam_data.ortho_scale = shot["ortho"]
        else:
            cam_data.type = "PERSP"
            cam_data.lens = shot["lens"]
        look_at(cam, shot["target"])
        for lo in bulb_lights:
            lo.data.energy = shot["bulbs"]
            lo.hide_render = shot["bulbs"] == 0
        key.location, key.data.energy = shot["key"]
        fill.location, fill.data.energy = shot["fill"]
        look_at(fill, shot["target"])
        scene.render.filepath = os.path.join(tc.RENDER_DIR, shot["name"] + ".png")
        t0 = time.time()
        bpy.ops.render.render(write_still=True)
        log("%s rendered in %.1fs -> %s" % (shot["name"], time.time() - t0, scene.render.filepath))


try:
    os.makedirs(tc.RENDER_DIR, exist_ok=True)
    main()
except Exception:
    traceback.print_exc()
    log("ERROR: render failed")
    sys.exit(1)
