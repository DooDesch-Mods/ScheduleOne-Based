"""Proof renders for the cellar props (arch_frame, wall_lamp, concrete) and the room_a arch opening.
Opens cellar.blend, never saves it. 1024x1024 Cycles CPU, one warm point light, dim cool fill, grey background.

Run: blender --background --factory-startup --python-exit-code 1 --python render_props.py -- [samples] [shot]
Shots: arch_frame_south, arch_frame_inside, arch_frame_inside_south, wall_lamp_front, wall_lamp_34, concrete_vs_earth,
       room_a_arch_opening, room_a_arch_opening_framed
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
argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
SAMPLES = int(argv[0]) if argv else 96
ONLY = argv[1] if len(argv) > 1 else None
WARM = (1.0, 0.70, 0.38)
COOL = (0.55, 0.68, 1.0)
CELLAR_NAMES = ("room_a", "room_a_roots", "room_a_marker_ne", "wall_tally", "wall_b", "wall_e", "wall_f", "floor_b",
                "arch_frame", "cellar_corner", "wall_lamp", "wall_lamp_bulb")
ROOM_DX, ROOM_DY = 4.88, 0.96      # arch frame -> room_a frame offset


def log(msg):
    print("[render_props] %s" % msg, flush=True)


def look_at(obj, target):
    obj.rotation_euler = (Vector(target) - obj.location).to_track_quat("-Z", "Y").to_euler()


def setup(scene):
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
    w = bpy.data.worlds.new("w")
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
    amb.inputs["Strength"].default_value = 0.0
    nt.links.new(lp.outputs["Is Camera Ray"], mix.inputs["Fac"])
    nt.links.new(amb.outputs["Background"], mix.inputs[1])
    nt.links.new(grey.outputs["Background"], mix.inputs[2])
    nt.links.new(mix.outputs["Shader"], out.inputs["Surface"])
    scene.world = w
    return amb


def make_box(name, b, mat, tile=1.0):
    x0, x1, y0, y1, z0, z1 = b
    faces = [((x0, y0, z0), (x0, y0, z1), (x0, y1, z1), (x0, y1, z0), 0),    # -x
             ((x1, y0, z0), (x1, y1, z0), (x1, y1, z1), (x1, y0, z1), 0),    # +x
             ((x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1), 1),    # -y
             ((x0, y1, z0), (x0, y1, z1), (x1, y1, z1), (x1, y1, z0), 1),    # +y
             ((x0, y0, z0), (x0, y1, z0), (x1, y1, z0), (x1, y0, z0), 2),    # -z
             ((x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1), 2)]    # +z
    verts, polys, uvs = [], [], []
    for quad in faces:
        axis = quad[4]
        ua, va = [(1, 2), (0, 2), (0, 1)][axis]
        base = len(verts)
        for p in quad[:4]:
            verts.append(p)
            uvs.append((p[ua] / tile, p[va] / tile))
        polys.append((base, base + 1, base + 2, base + 3))
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], polys)
    layer = me.uv_layers.new(name="UVMap")
    flat = [uv for poly in polys for i in poly for uv in uvs[i]]
    layer.data.foreach_set("uv", flat)
    me.update()
    me.materials.append(mat)
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def make_quad(name, x0, x1, z0, z1, y, mat, uvf):
    verts = [(x0, y, z0), (x1, y, z0), (x1, y, z1), (x0, y, z1)]
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], [(0, 1, 2, 3)])
    layer = me.uv_layers.new(name="UVMap")
    flat = [c for v in verts for c in uvf(v[0], v[2])]
    layer.data.foreach_set("uv", flat)
    me.update()
    me.materials.append(mat)
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def main():
    bpy.ops.wm.open_mainfile(filepath=os.path.join(ART_DIR, "cellar.blend"))
    scene = bpy.context.scene
    amb = setup(scene)
    mats = bpy.data.materials
    objs = {o.name: o for o in bpy.data.objects}
    # glowing bulb for the proof renders only (the game makes it glow in code)
    bsdf = mats["cellar_bulb"].node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Emission Color"].default_value = (1.0, 0.82, 0.5, 1.0)
    bsdf.inputs["Emission Strength"].default_value = 6.0

    cam_data = bpy.data.cameras.new("cam")
    cam = bpy.data.objects.new("cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    cam_data.clip_start = 0.03
    cam_data.clip_end = 80
    key_data = bpy.data.lights.new("key", "POINT")
    key = bpy.data.objects.new("key", key_data)
    scene.collection.objects.link(key)
    key_data.color = WARM
    key_data.shadow_soft_size = 0.06
    fill_data = bpy.data.lights.new("fill", "POINT")
    fill = bpy.data.objects.new("fill", fill_data)
    scene.collection.objects.link(fill)
    fill_data.color = COOL
    fill_data.shadow_soft_size = 0.3

    def reset():
        for n in CELLAR_NAMES:
            objs[n].hide_render = True
            objs[n].hide_viewport = True
            objs[n].location = (0, 0, 0)
            objs[n].rotation_euler = (0, 0, 0)
        fill_data.energy = 0.0

    def vis(*names):
        for n in names:
            objs[n].hide_render = False
            objs[n].hide_viewport = False

    shots = []

    # ---- arch_frame in its real surroundings (arch frame coordinates): the concrete arch blocks (1.2 x 2.3 m opening,
    # 0.96 m deep), the annex cellar's flat north wall at y 0 re-textured with cellar_earth (1.5 x 1.5 m per tile, as
    # the game does), its east wall at x 0.80, the floor, and room_a north of y 0.96.
    def floor_quad(name, x0, x1, y0, y1, mat, tile=1.5, z=0.0):
        me = bpy.data.meshes.new(name)
        verts = [(x0, y0, z), (x1, y0, z), (x1, y1, z), (x0, y1, z)]
        me.from_pydata(verts, [], [(0, 1, 2, 3)])
        layer = me.uv_layers.new(name="UVMap")
        layer.data.foreach_set("uv", [c for v in verts for c in (v[0] / tile, v[1] / tile)])
        me.update()
        me.materials.append(mat)
        ob = bpy.data.objects.new(name, me)
        bpy.context.scene.collection.objects.link(ob)
        return ob

    def arch_context():
        conc = mats["cellar_concrete_dirty"]
        earth = mats["cellar_earth"]
        euv = lambda x, z: (x / 1.5, z / 1.5)
        ctx = [make_box("ctx_l", (-2.6, -0.6, 0.0, 0.96, 0.0, 2.82), conc), make_box("ctx_r", (0.6, 1.2, 0.0, 0.96, 0.0, 2.82), conc),
               make_box("ctx_t", (-0.6, 0.6, 0.0, 0.96, 2.3, 2.82), conc)]
        # annex north wall faces (normal -Y) around the opening
        ctx.append(make_quad("ctx_wall_w", -2.6, -0.6, 0.0, 2.82, -0.0005, earth, euv))
        ctx.append(make_quad("ctx_wall_e", 0.6, 0.8, 0.0, 2.82, -0.0005, earth, euv))
        ctx.append(make_quad("ctx_wall_t", -0.6, 0.6, 2.3, 2.82, -0.0005, earth, euv))
        # annex east wall at x 0.80 (wall_e liner), facing west
        me = bpy.data.meshes.new("ctx_east")
        verts = [(0.8, -3.0, 0.0), (0.8, 0.0, 0.0), (0.8, 0.0, 2.82), (0.8, -3.0, 2.82)]
        me.from_pydata(verts, [], [(0, 3, 2, 1)])
        layer = me.uv_layers.new(name="UVMap")
        layer.data.foreach_set("uv", [c for i in (0, 3, 2, 1) for c in (verts[i][1] / 1.5, verts[i][2] / 1.5)])
        me.update()
        me.materials.append(earth)
        ob = bpy.data.objects.new("ctx_east", me)
        bpy.context.scene.collection.objects.link(ob)
        ctx.append(ob)
        ctx.append(floor_quad("ctx_floor_annex", -2.6, 0.8, -3.2, 0.0, mats["cellar_floor"], z=0.0))
        ctx.append(floor_quad("ctx_floor_arch", -0.6, 0.6, 0.0, 0.97, conc, tile=1.0))
        return ctx

    def arch_shot(name, cam_loc, target, lens, key_loc, power, fill_loc=None, fill_power=0.0, roots=False):
        def f():
            ctx = arch_context()
            vis("arch_frame", "room_a")
            objs["room_a"].location = (-ROOM_DX, ROOM_DY, 0)
            if roots:
                objs["room_a_roots"].location = (-ROOM_DX, ROOM_DY, 0)
                vis("room_a_roots")
            return ctx
        shots.append(dict(name=name, cam=cam_loc, target=target, lens=lens, key=key_loc, power=power, setup=f,
                          fill=fill_loc, fill_power=fill_power))

    arch_shot("arch_frame_annex", (-0.75, -2.7, 1.45), (0.0, 0.3, 1.25), 24, (-0.7, -1.1, 2.3), 170, (0.6, -1.8, 0.6), 22)
    arch_shot("arch_frame_annex_close", (0.35, -1.15, 1.7), (-0.15, 0.4, 1.75), 22, (-0.4, -0.8, 2.4), 90, (0.5, -0.9, 0.8), 12)
    arch_shot("arch_frame_room", (-0.55, 3.7, 1.45), (0.0, 0.95, 1.2), 22, (-0.9, 2.5, 2.2), 170, (0.3, 3.2, 0.7), 22)
    arch_shot("arch_frame_below_annex", (0.05, -0.55, 0.75), (0.0, 0.55, 2.35), 15, (0.15, -0.3, 1.5), 45, (0.0, 0.5, 1.0), 10)
    arch_shot("arch_frame_below_room", (-0.05, 1.75, 0.75), (0.0, 0.45, 2.35), 15, (-0.15, 1.5, 1.5), 45, (0.0, 0.5, 1.0), 10)
    arch_shot("arch_frame_inside", (0.0, -0.3, 1.25), (0.0, 3.0, 1.2), 16, (0.15, 0.4, 1.7), 40, (0, 2.2, 1.5), 14)

    # ---- hanging roots in room_a (room frame), looking up at the ceiling
    def roots_ctx():
        vis("room_a", "room_a_roots")
        return []

    def ceil_ctx():
        vis("room_a")
        return []

    shots.append(dict(name="room_a_ceiling", cam=(2.84, 2.0, 1.2), target=(2.84, 2.5, 2.7), lens=16, key=(2.5, 2.1, 1.9),
                      power=160, setup=ceil_ctx, fill=(3.6, 3.0, 1.0), fill_power=25))
    shots.append(dict(name="room_a_roots", cam=(1.6, 1.0, 1.55), target=(2.9, 2.6, 2.3), lens=24, key=(2.3, 1.7, 1.9),
                      power=120, setup=roots_ctx, fill=(3.4, 3.2, 1.2), fill_power=15))

    def roots_close_setup():
        vis("room_a", "room_a_roots")
        me = objs["room_a_roots"].data
        import numpy as np
        co = np.zeros(len(me.vertices) * 3, np.float32)
        me.vertices.foreach_get("co", co)
        co = co.reshape(-1, 3)
        tip = co[np.argmin(co[:, 2])]
        near = co[np.linalg.norm(co[:, :2] - tip[:2], axis=1) < 0.25]
        c = near.mean(0)
        roots_close_setup.target = tuple(c)
        cam.location = (c[0] - 0.42, c[1] - 0.55, c[2] - 0.12)
        look_at(cam, c)
        key.location = (c[0] - 0.35, c[1] - 0.25, c[2] + 0.05)
        fill.location = (c[0] + 0.4, c[1] - 0.2, c[2] - 0.3)
        return []

    shots.append(dict(name="room_a_roots_close", cam=None, target=None, lens=50, key=None, power=14, setup=roots_close_setup,
                      fill=None, fill_power=2.0))

    # ---- cellar_corner in an inside corner between two liner panels (corner frame: room toward -Y)
    def corner_ctx(with_corner):
        def f():
            vis("wall_b", "wall_f")
            objs["wall_f"].rotation_euler = (0, 0, math.radians(-45))
            objs["wall_f"].location = (-0.015 * 0.7071, -0.015 * 0.7071, 0)
            wb = 5.68
            objs["wall_b"].rotation_euler = (0, 0, math.radians(45))
            objs["wall_b"].location = (-wb * 0.7071 + 0.015 * 0.7071, -wb * 0.7071 - 0.015 * 0.7071, 0)
            ctx = [floor_quad("ctx_floor_c", -3.0, 3.0, -3.0, 0.0, mats["cellar_floor"], z=0.012)]
            if with_corner:
                vis("cellar_corner")
                objs["cellar_corner"].location = (0, 0, -0.04)
            return ctx
        return f

    shots.append(dict(name="cellar_corner", cam=(0.35, -2.4, 1.5), target=(0.0, -0.1, 1.3), lens=26, key=(-0.9, -1.4, 2.2),
                      power=150, setup=corner_ctx(True), fill=(1.0, -1.6, 0.6), fill_power=18))
    shots.append(dict(name="cellar_corner_without", cam=(0.35, -2.4, 1.5), target=(0.0, -0.1, 1.3), lens=26, key=(-0.9, -1.4, 2.2),
                      power=150, setup=corner_ctx(False), fill=(1.0, -1.6, 0.6), fill_power=18))
    shots.append(dict(name="cellar_corner_close", cam=(0.25, -1.0, 1.0), target=(0.0, -0.12, 0.9), lens=28, key=(-0.6, -0.8, 1.6),
                      power=50, setup=corner_ctx(True), fill=(0.6, -0.7, 0.4), fill_power=8))

    # ---- lamp
    def lamp_ctx():
        conc = mats["cellar_concrete_dirty"]
        wall = make_quad("ctx_wall", -0.7, 0.7, -0.6, 1.5, 0.0, conc, lambda x, z: (x, z))
        # make_quad faces -Y? vertices run +x then +z at constant y: normal = x cross z = -y, faces the room
        vis("wall_lamp", "wall_lamp_bulb")
        return [wall]

    shots.append(dict(name="wall_lamp_front", cam=(0.0, -1.1, 0.10), target=(0.0, 0.0, 0.11), lens=60, key=(-0.35, -0.5, 0.35),
                      power=9, setup=lamp_ctx, fill=(0.4, -0.6, -0.2), fill_power=2.5))
    shots.append(dict(name="wall_lamp_34", cam=(0.66, -0.70, 0.30), target=(0.0, -0.07, 0.10), lens=60, key=(-0.4, -0.45, 0.4),
                      power=9, setup=lamp_ctx, fill=(0.5, -0.4, -0.3), fill_power=2.5))
    # side view along the wall: plate, base and cage straight out of it, the cable stub up to its junction box
    shots.append(dict(name="wall_lamp_side", cam=(0.85, -0.16, 0.10), target=(0.0, -0.08, 0.11), lens=45, key=(0.3, -0.5, 0.4),
                      power=9, setup=lamp_ctx, fill=(0.5, -0.2, -0.3), fill_power=2.5))

    # ---- concrete next to earth, 2 x 2 m each
    def swatch_ctx():
        c = make_quad("ctx_conc", -2.05, -0.05, 0.0, 2.0, 0.0, mats["cellar_concrete_dirty"], lambda x, z: (x, z))
        e = make_quad("ctx_earth", 0.05, 2.05, 0.0, 2.0, 0.0, mats["cellar_earth"], lambda x, z: (x / 1.5, z / 1.5))
        return [c, e]

    shots.append(dict(name="concrete_vs_earth", cam=(0.0, -4.8, 1.0), target=(0.0, 0.0, 1.0), lens=35, key=(0.0, -2.2, 1.7),
                      power=420, setup=swatch_ctx, fill=(0.0, -3.5, 0.5), fill_power=40))

    # ---- cellar_floor: 3 x 3 m of floor at its 1.5 m repeat, seen from standing height
    def floor_swatch_ctx():
        return [floor_quad("ctx_floor_swatch", -1.5, 1.5, -1.5, 1.5, mats["cellar_floor"], z=0.0)]

    shots.append(dict(name="cellar_floor_swatch", cam=(0.0, -1.9, 1.6), target=(0.0, 0.2, 0.0), lens=28, key=(-0.6, -0.4, 1.9),
                      power=160, setup=floor_swatch_ctx, fill=(0.8, -1.2, 0.8), fill_power=20))

    # ---- wall_tally on room_a's north wall (room_a frame): from Vance's corner, and grazing along the wall
    def tally_ctx():
        vis("room_a", "room_a_roots", "wall_tally")
        return []

    shots.append(dict(name="tally_from_vance", cam=(0.62, 4.02, 1.62), target=(1.55, 4.72, 1.15), lens=22, key=(0.75, 3.85, 1.95),
                      power=45, setup=tally_ctx, fill=(1.9, 3.7, 0.9), fill_power=6))
    shots.append(dict(name="tally_grazing", cam=(3.15, 4.43, 1.30), target=(1.30, 4.74, 1.20), lens=32, key=(2.9, 4.05, 1.9),
                      power=45, setup=tally_ctx, fill=(2.2, 3.9, 0.6), fill_power=5))

    # ---- floor_b laid flat (relief up): the whole panel, and a low view across one puddle
    def floor_puddle_ctx():
        vis("floor_b")
        objs["floor_b"].rotation_euler = (math.radians(-90), 0, 0)
        return []

    def puddle_centres():
        me = objs["floor_b"].data
        parent = list(range(len(me.vertices)))

        def find(a):
            while parent[a] != a:
                parent[a] = parent[parent[a]]
                a = parent[a]
            return a
        for poly in me.polygons:
            r0 = find(poly.vertices[0])
            for v in poly.vertices[1:]:
                parent[find(v)] = r0
        groups = {}
        for i in range(len(me.vertices)):
            groups.setdefault(find(i), []).append(i)
        parts = sorted(groups.values(), key=len)[:-1]
        # floor_b local (x, -R, z) -> laid flat (x, z, R)
        return [Vector((sum(me.vertices[i].co.x for i in g) / len(g), sum(me.vertices[i].co.z for i in g) / len(g),
                        -sum(me.vertices[i].co.y for i in g) / len(g))) for g in parts]

    def puddle_graze_setup():
        floor_puddle_ctx()
        c = puddle_centres()[0]
        cam.location = (c.x - 1.1, c.y - 0.9, 0.55)
        look_at(cam, c)
        key.location = (c.x - 0.5, c.y - 0.2, 1.4)
        fill.location = (c.x + 0.8, c.y - 0.6, 0.5)
        log("puddle centres: %s" % ", ".join("(%.2f, %.2f, %.4f)" % tuple(v) for v in puddle_centres()))
        return []

    shots.append(dict(name="floor_puddles", cam=(2.84, -1.3, 2.6), target=(2.84, 2.1, 0.0), lens=22, key=(2.2, 1.4, 2.4),
                      power=320, setup=floor_puddle_ctx, fill=(4.5, 0.2, 1.2), fill_power=30))
    shots.append(dict(name="floor_puddle_graze", cam=None, target=None, lens=30, key=None, power=60, setup=puddle_graze_setup,
                      fill=None, fill_power=8))

    for shot in shots:
        if ONLY and shot["name"] not in ONLY.split(","):
            continue
        reset()
        if shot["cam"] is not None:
            cam.location = shot["cam"]
            look_at(cam, shot["target"])
            key.location = shot["key"]
            if shot.get("fill"):
                fill.location = shot["fill"]
        ctx = shot["setup"]()
        cam_data.lens = shot["lens"]
        key_data.energy = shot["power"]
        fill_data.energy = shot.get("fill_power", 0.0)
        scene.render.filepath = os.path.join(OUT_DIR, shot["name"] + ".png")
        if os.environ.get("RP_DIAG"):
            # diagnostic: name the surface under listed pixels (x,y from the image's top-left) instead of rendering
            bpy.context.view_layer.update()
            dg = bpy.context.evaluated_depsgraph_get()
            fr = cam_data.view_frame(scene=scene)       # tr, br, bl, tl in camera space
            mw = cam.matrix_world
            for pix in os.environ["RP_DIAG"].split(";"):
                px_, py_ = (float(c) for c in pix.split(","))
                fx, fy = px_ / RES, py_ / RES
                tl, tr, bl = fr[3], fr[0], fr[2]
                pc = tl + (tr - tl) * fx + (bl - tl) * fy
                d = (mw.to_3x3() @ pc).normalized()
                hit, loc, nrm, fi, ob, _ = scene.ray_cast(dg, mw.translation, d)
                if not hit:
                    o_ = mw.translation
                    cross = ["z %.3f at (%.3f, %.3f)" % (zz, *(o_ + d * ((zz - o_.z) / d.z)).xy) for zz in (0.02, 0.0, -0.03)] if abs(d.z) > 1e-6 else []
                    log("DIAG %s pixel (%s) misses everything; the ray crosses %s" % (shot["name"], pix, "; ".join(cross)))
                log("DIAG %s pixel (%s) -> %s face %s at (%.3f, %.3f, %.3f) normal (%.2f, %.2f, %.2f)" % (
                    shot["name"], pix, ob.name if hit else None, fi, *(loc if hit else (0, 0, 0)), *(nrm if hit else (0, 0, 0))))
            for o in ctx:
                bpy.data.objects.remove(o, do_unlink=True)
            continue
        t0 = time.time()
        bpy.ops.render.render(write_still=True)
        log("%s rendered in %.1fs -> %s" % (shot["name"], time.time() - t0, scene.render.filepath))
        for o in ctx:
            bpy.data.objects.remove(o, do_unlink=True)


main()
