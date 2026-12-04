"""Proof renders for the corner group: opens corner.blend, lays the objects out (in memory, nothing is saved),
renders 1024x1024 Cycles stills with a dim warm key + cool fill on a neutral grey ground into renders/.

Run: blender --background --factory-startup --python-exit-code 1 --python render_corner.py [-- name1 name2 ...]
"""
import sys
import os
import math
import traceback

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import bpy
from mathutils import Vector, Matrix
import corner_lib as L

FLIP = os.environ.get("CORNER_FLIP") == "1"
OUT = os.environ.get("CORNER_OUT") or f"{L.ART}/renders"
RES = 1024
SAMPLES = int(os.environ.get("CORNER_SAMPLES", 72))
KEY = 34
FILL = 9
only = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []

try:
    os.makedirs(OUT, exist_ok=True)
    bpy.ops.wm.open_mainfile(filepath=f"{L.ART}/corner.blend")
    sc = bpy.context.scene
    ob = bpy.data.objects

    # ---- engine
    sc.render.engine = "CYCLES"
    cy = sc.cycles
    cy.samples = SAMPLES
    cy.use_denoising = True
    cy.denoiser = "OPENIMAGEDENOISE"
    cy.device = "CPU"
    try:
        prefs = bpy.context.preferences.addons["cycles"].preferences
        for kind in ("OPTIX", "CUDA", "HIP", "ONEAPI"):
            try:
                prefs.compute_device_type = kind
                prefs.get_devices()
                devs = [d for d in prefs.devices if d.type == kind]
                if devs:
                    for d in prefs.devices:
                        d.use = d.type == kind
                    cy.device = "GPU"
                    L.log("render device", kind, [d.name for d in devs])
                    break
            except Exception as e:
                L.log("device", kind, "unavailable:", e)
    except Exception as e:
        L.log("WARNING gpu setup failed, CPU render:", e)
    sc.render.resolution_x = sc.render.resolution_y = RES
    sc.render.resolution_percentage = 100
    sc.render.image_settings.file_format = "PNG"
    sc.view_settings.view_transform = "AgX"
    sc.view_settings.look = "None"
    sc.view_settings.exposure = 0.3

    # ---- world: neutral grey
    w = bpy.data.worlds.new("grey")
    w.use_nodes = True
    nt = w.node_tree
    nt.nodes.clear()
    bg = nt.nodes.new("ShaderNodeBackground")
    wo = nt.nodes.new("ShaderNodeOutputWorld")
    nt.links.new(bg.outputs["Background"], wo.inputs["Surface"])
    bg.inputs["Color"].default_value = (0.30, 0.30, 0.30, 1)
    bg.inputs["Strength"].default_value = 0.5
    sc.world = w

    # ---- ground
    bpy.ops.mesh.primitive_plane_add(size=400, location=(0, 0, 0))
    ground = bpy.context.object
    ground.name = "_ground"
    gm = bpy.data.materials.new("_ground")
    gm.use_nodes = True
    gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.22, 0.22, 0.22, 1)
    gm.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.9
    ground.data.materials.append(gm)

    # ---- optional back-face check: any face seen from behind renders magenta
    if FLIP:
        for m in bpy.data.materials:
            if m.name.startswith("_") or not m.use_nodes:
                continue
            nt_ = m.node_tree
            outn = [n for n in nt_.nodes if n.type == "OUTPUT_MATERIAL"][0]
            src = outn.inputs["Surface"].links[0].from_node
            geo = nt_.nodes.new("ShaderNodeNewGeometry")
            em = nt_.nodes.new("ShaderNodeEmission")
            em.inputs["Color"].default_value = (1, 0, 1, 1)
            mixn = nt_.nodes.new("ShaderNodeMixShader")
            nt_.links.new(geo.outputs["Backfacing"], mixn.inputs["Fac"])
            nt_.links.new(src.outputs[0], mixn.inputs[1])
            nt_.links.new(em.outputs[0], mixn.inputs[2])
            nt_.links.new(mixn.outputs[0], outn.inputs["Surface"])

    # ---- camera and lights
    cam = bpy.data.objects.new("_cam", bpy.data.cameras.new("_cam"))
    sc.collection.objects.link(cam)
    sc.camera = cam
    cam.data.lens = 50
    key = bpy.data.objects.new("_key", bpy.data.lights.new("_key", "AREA"))
    fill = bpy.data.objects.new("_fill", bpy.data.lights.new("_fill", "AREA"))
    for l_ in (key, fill):
        sc.collection.objects.link(l_)
    key.data.color = (1.0, 0.70, 0.38)
    fill.data.color = (0.55, 0.70, 1.0)

    def look(obj, target):
        d = Vector(target) - obj.location
        obj.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()

    # ---- layout helpers (render only)
    GROUPS = {
        "mattress": ["mattress"], "bucket_open": ["bucket_open", "bucket_sludge"], "bucket_lid": ["bucket_lid"],
        "shelf": ["shelf"], "jar": ["jar", "jar_lid", "jar_label"], "tooth_molar": ["tooth_molar"],
        "tooth_incisor": ["tooth_incisor"], "rat_skeleton": ["rat_skeleton"], "polaroid": ["polaroid", "polaroid_photo"],
        "crt_tv": ["crt_tv", "crt_screen"], "spoon": ["spoon"], "spoon_bent": ["spoon_bent"], "foil": ["foil"], "fly": ["fly"],
    }
    ALL = [n for g in GROUPS.values() for n in g]

    def place(group, loc, rotz=0.0):
        for n in GROUPS[group]:
            ob[n].location = loc
            ob[n].rotation_euler = (0, 0, rotz)

    def uv_cell(label_obj, idx):
        r, c = divmod(idx, 6)
        me = label_obj.data
        for lp in me.loops:
            u, v = me.uv_layers.active.data[lp.index].uv
            me.uv_layers.active.data[lp.index].uv = ((c + u) / 6, 1 - (r + 1 - v) / 5)

    def set_label(year):
        # remap the label's 0..1 UVs to the atlas cell of `year`
        lab = ob["jar_label"]
        me = lab.data
        uvd = me.uv_layers.active.data
        if "_orig_uv" not in lab:
            lab["_orig_uv"] = [tuple(uvd[i].uv) for i in range(len(uvd))]
        orig = lab["_orig_uv"]
        idx = year - 1995
        r, c = divmod(idx, 6)
        for i in range(len(uvd)):
            u, v = orig[i]
            uvd[i].uv = ((c + u) / 6, 1 - (r + 1) / 5 + v / 5)

    def bounds(names):
        bpy.context.view_layer.update()
        lo = Vector((1e9,) * 3)
        hi = Vector((-1e9,) * 3)
        for n in names:
            o = ob[n]
            for corner in o.bound_box:
                p = o.matrix_world @ Vector(corner)
                for i in range(3):
                    lo[i] = min(lo[i], p[i])
                    hi[i] = max(hi[i], p[i])
        return lo, hi

    def render(path, names, az, el, margin=1.12, lens=50, target_shift=(0, 0, 0), dist_override=None, fill_on=True, ambient=None):
        for n in ALL:
            ob[n].hide_render = n not in names
        lo, hi = bounds(names)
        c = (lo + hi) / 2 + Vector(target_shift)
        r = (hi - lo).length / 2
        cam.data.lens = lens
        fov = 2 * math.atan(18.0 / lens)
        dist = dist_override or (r / math.sin(fov / 2) * margin)
        a, e = math.radians(az), math.radians(el)
        d = Vector((math.sin(a) * math.cos(e), -math.cos(a) * math.cos(e), math.sin(e)))  # from target to camera
        cam.location = c + d * dist
        look(cam, c)
        cam.data.clip_start = max(dist * 0.02, 0.0005)
        cam.data.clip_end = dist * 8 + 20
        right = Vector((math.cos(a), math.sin(a), 0))
        up = Vector((0, 0, 1))
        k = max(dist, r * 3)
        key.location = c + (d * 0.7 - right * 0.9 + up * 0.9) * k
        fill.location = c + (d * 0.6 + right * 1.0 + up * 0.25) * k
        look(key, c)
        look(fill, c)
        key.data.size = fill.data.size = k * 0.6
        key.data.energy = KEY * k * k
        fill.data.energy = FILL * k * k if fill_on else 0.0
        if ambient is not None:
            bg.inputs["Strength"].default_value = ambient
        sc.render.filepath = path
        bpy.ops.render.render(write_still=True)
        L.log("rendered", os.path.basename(path), "dist", round(dist, 3))

    # ---- scene layout for the overview (real scale, side by side)
    set_label(2003)
    place("mattress", (-2.55, 0.15, 0))
    place("shelf", (-0.85, 0.75, 0))
    place("crt_tv", (0.55, 0.45, 0))
    place("bucket_open", (1.35, 0.35, 0))
    place("bucket_lid", (1.95, 0.35, 0))
    place("rat_skeleton", (-2.0, -0.85, 0))
    place("spoon", (-1.65, -1.05, 0))
    place("spoon_bent", (-1.45, -1.05, 0))
    place("foil", (-1.0, -0.85, 0))
    place("jar", (-0.65, -0.85, 0))
    place("tooth_molar", (-0.45, -0.85, 0.0092))
    place("tooth_incisor", (-0.38, -0.85, 0.0103), 0)
    place("polaroid", (-0.15, -0.85, 0.0535))
    place("fly", (0.05, -0.85, 0.0024))
    ob["tooth_molar"].rotation_euler = (math.radians(90), 0, 0)
    ob["tooth_incisor"].rotation_euler = (math.radians(90), 0, math.radians(20))

    shots = {}
    shots["overview"] = lambda: render(f"{OUT}/overview.png", ALL, 8, 32, margin=0.95, lens=42,
                                       target_shift=(0.0, 0.0, 0.0), dist_override=7.6)
    small = ["rat_skeleton", "spoon", "spoon_bent", "foil", "jar", "jar_lid", "jar_label", "tooth_molar", "tooth_incisor",
             "polaroid", "polaroid_photo", "fly"]
    shots["overview_small"] = lambda: render(f"{OUT}/overview_small.png", small, 0, 55, margin=0.95, lens=50)

    def closeup(group, az=25, el=28, margin=1.12, lens=50, shift=(0, 0, 0)):
        return lambda: render(f"{OUT}/closeup_{group}.png", GROUPS[group], az, el, margin, lens, shift)

    shots["closeup_mattress"] = lambda: render(f"{OUT}/closeup_mattress.png", GROUPS["mattress"], 28, 38, 1.0, 22, dist_override=1.5, fill_on=False, ambient=0.12)
    shots["closeup_bucket_open"] = closeup("bucket_open", 20, 38, 1.05)
    shots["closeup_bucket_lid"] = closeup("bucket_lid", 20, 30, 1.05)
    shots["closeup_shelf"] = closeup("shelf", 18, 24, 1.0)
    shots["closeup_shelf_back34"] = lambda: render(f"{OUT}/closeup_shelf_back34.png", GROUPS["shelf"], -24, 20, 1.0, 50, (0, 0, 0))
    shots["closeup_tooth_molar"] = closeup("tooth_molar", 25, 30, 1.1)
    shots["closeup_tooth_incisor"] = closeup("tooth_incisor", 25, 30, 1.1)
    shots["closeup_rat_skeleton"] = closeup("rat_skeleton", 0, 62, 1.0)
    shots["closeup_polaroid"] = closeup("polaroid", 20, 24, 1.15)
    shots["closeup_crt_tv"] = closeup("crt_tv", 24, 24, 1.1)
    shots["closeup_crt_tv_back"] = lambda: render(f"{OUT}/closeup_crt_tv_back.png", GROUPS["crt_tv"], 205, 28, 1.1, 50)
    shots["closeup_spoon"] = closeup("spoon", 15, 55, 1.05)
    shots["closeup_spoon_bent"] = closeup("spoon_bent", 15, 55, 1.05)
    shots["closeup_foil"] = closeup("foil", 15, 50, 1.1)
    shots["closeup_fly"] = closeup("fly", 20, 40, 1.1)

    # jars: three jars with different labels, built in memory for the close-up
    def jar_shot():
        import bmesh
        names = ["jar", "jar_lid", "jar_label"]
        place("jar", (0, 0, 0))
        copies = []
        for k, (year, dx) in enumerate([(1995, -0.075), (2024, 0.075)]):
            for n in names:
                o2 = ob[n].copy()
                o2.data = ob[n].data.copy()
                sc.collection.objects.link(o2)
                o2.name = f"{n}.c{k}"
                o2.location = (dx, 0.0, 0)
                copies.append(o2)
        # remap copy labels
        for k, year in enumerate([1995, 2024]):
            lab = [o for o in copies if o.name == f"jar_label.c{k}"][0]
            uvd = lab.data.uv_layers.active.data
            orig = ob["jar_label"]["_orig_uv"]
            r, c = divmod(year - 1995, 6)
            for i in range(len(uvd)):
                u, v = orig[i]
                uvd[i].uv = ((c + u) / 6, 1 - (r + 1) / 5 + v / 5)
        for n in ALL:
            ob[n].hide_render = n not in names
        for o in copies:
            o.hide_render = False
        allnames = names
        lo, hi = bounds(names)
        lo2 = Vector((lo.x - 0.075, lo.y, lo.z))
        hi2 = Vector((hi.x + 0.075, hi.y, hi.z))
        c = (lo2 + hi2) / 2
        r = (hi2 - lo2).length / 2
        fov = 2 * math.atan(18.0 / 50)
        dist = r / math.sin(fov / 2) * 1.0
        a, e = math.radians(0), math.radians(24)
        d = Vector((math.sin(a) * math.cos(e), -math.cos(a) * math.cos(e), math.sin(e)))
        cam.location = c + d * dist
        look(cam, c)
        cam.data.clip_start = 0.005
        k_ = max(dist, r * 3)
        right = Vector((1, 0, 0))
        key.location = c + (d * 0.7 - right * 0.9 + Vector((0, 0, 0.9))) * k_
        fill.location = c + (d * 0.6 + right * 1.0 + Vector((0, 0, 0.25))) * k_
        look(key, c)
        look(fill, c)
        key.data.size = fill.data.size = k_ * 0.6
        key.data.energy = KEY * k_ * k_
        fill.data.energy = FILL * k_ * k_
        sc.render.filepath = f"{OUT}/closeup_jar.png"
        bpy.ops.render.render(write_still=True)
        L.log("rendered closeup_jar.png")
        for o in copies:
            bpy.data.objects.remove(o)
        place("jar", (-0.65, -0.85, 0))

    shots["closeup_jar"] = jar_shot

    # the rat as the player sees it: 2.5 m away, standing eye height
    shots["rat_skeleton_2m5"] = lambda: render(f"{OUT}/rat_skeleton_2m5.png", GROUPS["rat_skeleton"], 20, 38, lens=50,
                                               dist_override=2.5)

    # shelf with its 30 jars where the game puts them (x -0.6 .. +0.6 at 0.133 m, 8 cm toward the room side)
    def shelf_jars_shot():
        import random
        rnd = random.Random(5)
        names = ["jar", "jar_lid", "jar_label"]
        place("shelf", (0, 0, 0))
        copies = []
        for b, top in enumerate((0.415, 0.865, 1.315)):
            for j in range(10):
                x = -0.6 + j * 0.133 + rnd.uniform(-0.004, 0.004)
                for n in names:
                    o2 = ob[n].copy()
                    o2.data = ob[n].data
                    sc.collection.objects.link(o2)
                    o2.location = (x, 0.08 + rnd.uniform(-0.012, 0.012), top)
                    o2.rotation_euler = (0, 0, 0)
                    o2.hide_render = False
                    copies.append(o2)
        render(f"{OUT}/closeup_shelf_jars.png", ["shelf"], 0, 12, 1.0, 50)
        for o in copies:
            bpy.data.objects.remove(o)
        place("shelf", (-0.85, 0.75, 0))

    shots["closeup_shelf_jars"] = shelf_jars_shot

    for name, fn in shots.items():
        if only and name not in only:
            continue
        fn()
except Exception:
    traceback.print_exc()
    sys.exit(1)
