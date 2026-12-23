"""Builds Assets/barn/brewery.glb and its icons in Blender: the models of the brewery with painted, baked surfaces.

    python Art/Brewery/pictures.py <work>/picture.png
    python Art/Brewery/pictures.py --carving <work>/carving.png
    python Art/Brewery/pictures.py --stencil <work>/stencil.png
    blender -b --factory-startup --python-exit-code 1 --python Art/Brewery/build_brewery.py -- --work <work> [options]

  --only a,b      just these atlases (kettle, small, barrel, shrine, sack), for looking at them; nothing is written to Assets
  --size N        the atlases' width (2048)
  --shots         renders the views of the hand steps into <work>
  --write         writes the glb and the icons to Assets/barn

Each atlas holds the base colour and the normals of its models; metal and roughness are plain values per material, because
the game's reader takes no texture for them.
"""
import argparse
import json
import math
import os
import struct
import sys
import time

import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.dont_write_bytecode = True
import kit
import station_barrel as sb
import station_kettle as sk
import station_sack as sy
import station_shrine as ss

ASSETS = os.path.join(HERE, "..", "..", "Assets", "barn")
ATLASES = {
    "kettle": [sk.kettle],
    "small": [sk.crank, sk.pinion, sk.valve, sk.knob, sk.needle, sk.paddle, sk.grain, sk.grist, sk.mash, sk.pool, sb.cork, sb.tap, sb.taphandle, sb.mallet, sb.airlock, sb.airlockglass, sb.wort, sb.bucket, sb.wortskin, sb.beer, sb.beeropen, sb.funnel, sb.recipe],
    "barrel": [sb.barrel, sb.crate],
    "shrine": [ss.shrine, ss.pew],
    "sack": [sy.ryesack],
}


def say(*words):
    print("[brewery]", *words, flush=True)


def gpu():
    p = bpy.context.preferences.addons["cycles"].preferences
    p.compute_device_type = "HIP"
    p.get_devices()
    for d in p.devices:
        d.use = d.type == "HIP" and "7900" in d.name
    s = bpy.context.scene
    s.render.engine = "CYCLES"
    s.cycles.device = "GPU" if any(d.use for d in p.devices) else "CPU"
    say("rendering on", s.cycles.device)


def only(*objects):
    bpy.ops.object.select_all(action="DESELECT")
    for ob in objects:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]


def drop_hidden(ob):
    """Takes away faces nobody can see: no ray from them gets out of the model."""
    from mathutils.bvhtree import BVHTree
    import bmesh
    import random
    r = random.Random(1)
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    tree = BVHTree.FromBMesh(bm)
    rays = []
    while len(rays) < 220:
        v = Vector([r.uniform(-1, 1) for _ in range(3)])
        if .2 < v.length < 1:
            rays.append(v.normalized())
    dead = []
    for f in bm.faces:
        middle = f.calc_center_median()
        spots = [middle] + [middle.lerp(v.co, .8) for v in f.verts]
        if f.calc_area() > .002:
            spots += [middle.lerp(v.co, .45) for v in f.verts]
        seen = False
        for p in spots:
            start = p + f.normal * .0006
            for ray in rays:
                if ray.dot(f.normal) < .05:
                    continue
                if tree.ray_cast(start, ray)[0] is None:
                    seen = True
                    break
            if seen:
                break
        if not seen:
            dead.append(f)
    count = len(bm.faces)
    bmesh.ops.delete(bm, geom=dead, context="FACES")
    bm.to_mesh(ob.data)
    bm.free()
    say(ob.name, "faces", count, "hidden", len(dead))


def join(model):
    """One object of a model's pieces; its pictures stay apart until after the bake."""
    solid = [o for o in model.pieces if o["kind"] != "picture"]
    flat = [o for o in model.pieces if o["kind"] == "picture"]
    for o in solid:
        kind = o["kind"]
        slot = bpy.data.materials.get("slot " + kind) or bpy.data.materials.new("slot " + kind)
        o.data.materials.append(slot)
    out = []
    for group, name in ((solid, model.name), (flat, model.name + " picture")):
        if not group:
            out.append(None)
            continue
        only(*group)
        if len(group) > 1:
            bpy.ops.object.join()
        ob = bpy.context.view_layer.objects.active
        ob.name = ob.data.name = name
        out.append(ob)
    return out


def unwrap(objects, size):
    for ob in objects:
        while ob.data.uv_layers:
            ob.data.uv_layers.remove(ob.data.uv_layers[0])
        ob.data.uv_layers.new(name="UVMap")
    only(*objects)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(60), island_margin=0, area_weight=.3, correct_aspect=False, scale_to_bounds=False)
    bpy.ops.uv.select_all(action="SELECT")
    bpy.ops.uv.average_islands_scale()
    bpy.ops.uv.pack_islands(rotate=True, scale=True, margin_method="FRACTION", margin=2.2 / size, shape_method="AABB")
    bpy.ops.object.mode_set(mode="OBJECT")


def bake(name, objects, size, work):
    colour = bpy.data.images.new("brewery " + name + " colour", size, size, alpha=False)
    normal = bpy.data.images.new("brewery " + name + " normal", size, size, alpha=False)
    normal.colorspace_settings.name = "Non-Color"
    kit.HEARTH = 1.0 if name == "kettle" else 0.0
    kit.BRAND = next(i for i in bpy.data.images if i.name.startswith("picture")) if name == "barrel" else None
    kit.CARVE = (bpy.data.images.load(os.path.join(work, "carving.png")), ss.SLAB) if name == "shrine" else None
    turns, up, wide, tall = sy.PRINT
    kit.STENCIL = (bpy.data.images.load(os.path.join(work, "stencil.png")), (turns * 2 * math.pi * sy.ROUND, up, wide, tall)) if name == "sack" else None
    paints = {}
    for ob in objects:
        for slot in ob.material_slots:
            kind = slot.material.name.replace("slot ", "").replace("paint ", "").split(".")[0]
            if kind not in paints:
                paints[kind] = kit.painted(kind, colour)
            slot.material = paints[kind]
    # Apart from each other, so that no model shades its neighbour.
    for i, ob in enumerate(objects):
        ob.location = (i * 6, 0, 0)
    # Nothing else may shade them: not the other atlases' models, not the pictures that lie a hair over their boards.
    for ob in bpy.data.objects:
        ob.hide_render = ob not in objects
    s = bpy.context.scene
    s.cycles.samples = 40
    s.render.bake.margin = 6
    s.render.bake.margin_type = "EXTEND"
    bpy.context.view_layer.update()
    for image, kind in ((colour, "EMIT"), (normal, "NORMAL")):
        for m in paints.values():
            nodes = m.node_tree.nodes
            nodes[m["target"]].image = image
            source = nodes[m["light" if kind == "EMIT" else "skin"]].outputs[0]
            m.node_tree.links.new(source, nodes[m["out"]].inputs["Surface"])
        start = time.time()
        for i, ob in enumerate(objects):
            only(ob)
            bpy.ops.object.bake(type=kind, use_clear=i == 0)
        say(name, kind, "%.0f s" % (time.time() - start))
        image.filepath_raw = os.path.join(work, "%s-%s.png" % (name, kind.lower()))
        image.file_format = "PNG"
        image.save()
    for ob in objects:
        ob.location = (0, 0, 0)
    return colour, normal


def finish(name, objects, colour, normal):
    """The game's materials: one per look, all with the atlas."""
    looks = {}
    for ob in objects:
        for slot in ob.material_slots:
            kind = slot.material.name.replace("paint ", "").split(".")[0]
            look = kit.SHINE.get(kind, kit.MATTE)
            if look not in looks:
                looks[look] = shown("Based brewery %s %d" % (name, len(looks)), colour, normal, *look)
            slot.material = looks[look]
        only(ob)
        # Slots with the same material become one.
        first, index = {}, {}
        for i, slot in enumerate(ob.material_slots):
            index[i] = first.setdefault(slot.material.name, len(first))
        keep = [None] * len(first)
        for i, slot in enumerate(ob.material_slots):
            keep[index[i]] = slot.material
        new = [index[p.material_index] for p in ob.data.polygons]
        ob.data.materials.clear()
        for m in keep:
            ob.data.materials.append(m)
        ob.data.polygons.foreach_set("material_index", new)
        for a in ("grain", "tone"):
            if a in ob.data.attributes:
                ob.data.attributes.remove(ob.data.attributes[a])


def shown(name, colour, normal, metal, rough, cut=False):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    t = m.node_tree
    skin = t.nodes["Principled BSDF"]
    skin.inputs["Metallic"].default_value, skin.inputs["Roughness"].default_value = metal, rough
    c = t.nodes.new("ShaderNodeTexImage")
    c.image = colour
    t.links.new(c.outputs[0], skin.inputs["Base Color"])
    if cut:
        # Written as a cut-out: alpha over one half is drawn.
        over = t.nodes.new("ShaderNodeMath")
        over.operation = "GREATER_THAN"
        over.inputs[1].default_value = .5
        t.links.new(c.outputs[1], over.inputs[0])
        t.links.new(over.outputs[0], skin.inputs["Alpha"])
    if normal:
        n = t.nodes.new("ShaderNodeTexImage")
        n.image = normal
        b = t.nodes.new("ShaderNodeNormalMap")
        t.links.new(n.outputs[0], b.inputs["Color"])
        t.links.new(b.outputs[0], skin.inputs["Normal"])
    return m


# ----------------------------------------------------------------------------------------------------------------------
# Looking at it
# ----------------------------------------------------------------------------------------------------------------------

G = lambda x, y, z: Vector((x, z, y))  # the game's place in Blender
BUCKET = (-.66, .287, .07)
TAP = (0, .540, sb.FRONT - .03)
PLACES = {
    "kettle": [("crank", sk.CRANK, None), ("pinion", sk.PINION, None), ("valve", (-.66, .98, -.295), None), ("knob", (.34, .30, .434), None), ("needle", (0, .8014, .381), None),
               ("paddle", (.16, .56, -.10), (-10, 14)), ("mash", (0, .82, sk.KZ), .76), ("wort", BUCKET, None), ("grain", (sk.MX, 1.405, sk.MZ), None)],
    "barrel": [("tap", TAP, None), ("taphandle", (TAP[0], TAP[1] + .050, TAP[2] + .079), None), ("airlock", (0, sb.AXIS_Y + .366, -.09), None), ("airlockglass", (0, sb.AXIS_Y + .366, -.09), None),
               ("mallet", (-.52, 0, .30), (0, -9)), ("crate", (0, 0, 0), None), ("beer-open", (0, .197, TAP[2] + .108), None)],
    "shrine": [], "pew": [], "ryesack": [], "mallet": [],
}
# The eyes of the hand steps, as in BrewWork.cs: station, eye, look, field of view; then parts to leave out.
SHOTS = {
    "grind": ("kettle", (.40, 1.86, .92), (.66, 1.18, .02), 50, ("mash", "paddle")),
    "stir": ("kettle", (0, 1.78, .72), (0, .84, -.06), 56, ()),
    "boil": ("kettle", (.10, .76, 1.58), (.03, .56, 0), 58, ()),
    "water": ("kettle", (-.05, 1.72, 1.12), (-.24, 1.0, -.14), 58, ("mash", "paddle")),
    "whole": ("kettle", (-.9, 1.62, 2.1), (.04, .66, 0), 46, ()),
    "mill": ("kettle", (1.35, 1.45, 1.15), (.70, .85, -.04), 50, ()),
    "crank": ("kettle", (1.02, 1.42, .72), (.72, 1.10, .15), 40, ()),
    "hammer": ("barrel", (-.36, .94, 1.16), (.02, .58, .36), 52, ()),
    "bottle": ("barrel", (.12, .74, 1.10), (.10, .36, .42), 46, ()),
    "shrine": ("shrine", (-.35, .62, 1.55), (0, .38, -.1), 48, ()),
    "slab": ("shrine", (-.10, .55, .50), (.10, .40, -.25), 56, ()),
    "pew": ("pew", (.75, .75, -1.5), (.08, -.02, 0), 48, ()),
    "splinter": ("pew", (1.15, .45, -.75), (.42, .15, 0), 46, ()),
    "mallet": ("mallet", (.26, .52, -.36), (0, .27, 0), 34, ()),
    "malletface": ("mallet", (-.10, .42, -.34), (0, .33, 0), 34, ()),
    "sack": ("ryesack", (-.62, .42, .10), (0, .15, 0), 36, ()),
    "sackside": ("ryesack", (-.40, .30, -.52), (0, .15, 0), 34, ()),
    "sacktop": ("ryesack", (-.30, .60, .06), (0, .22, 0), 36, ()),
    "barrel": ("barrel", (1.35, 1.45, 1.7), (.10, .55, 0), 46, ()),
}


def place(models, station):
    """The station with its parts, as the game shows it."""
    out = []

    def put(name, at, spin):
        for ob in models.get(name, ()):
            c = ob.copy()
            bpy.context.scene.collection.objects.link(c)
            c.hide_render = False
            c.location = G(*at)
            if isinstance(spin, tuple):
                # Unity turns about z, then about x.
                swap = kit.SWAP
                turned = kit.turn((1, 0, 0), spin[0]) @ kit.turn((0, 0, 1), spin[1])
                c.matrix_world = Matrix.Translation(G(*at)) @ (swap @ turned.to_4x4() @ swap)
            elif spin:
                c.scale = (spin, spin, 1)
            c["part"] = name
            out.append(c)
    put(station, (0, 0, 0), None)
    for name, at, spin in PLACES[station]:
        put(name, at, spin)
    if station == "barrel":
        for i in range(8):
            put("beer", (sb.CRATE[0] + (i % 3 - 1) * sb.SLOT, sb.CRATE[1] + .002, sb.CRATE[2] + (1.5 - i // 3) * sb.SLOT), None)
    return out


def light(strength=1.0):
    s = bpy.context.scene
    w = bpy.data.worlds.new("room")
    s.world = w
    w.use_nodes = True
    w.node_tree.nodes["Background"].inputs[0].default_value = (.42, .46, .52, 1)
    w.node_tree.nodes["Background"].inputs[1].default_value = .55 * strength
    for at, size, power, colour in (((-1.2, 2.6, 1.6), .6, 95, (1, .87, .70)), ((1.8, 2.4, 1.2), 1.2, 30, (.75, .85, 1))):
        lamp = bpy.data.lights.new("lamp", "AREA")
        lamp.size, lamp.energy, lamp.color = size, power * strength, colour
        ob = bpy.data.objects.new("lamp", lamp)
        s.collection.objects.link(ob)
        ob.location = G(*at)
        ob.rotation_euler = (G(0, .7, 0) - ob.location).to_track_quat("-Z", "Y").to_euler()


def camera(eye, look, fov, size, path, clear=False):
    s = bpy.context.scene
    cam = bpy.data.cameras.new("eye")
    cam.sensor_fit, cam.angle, cam.clip_start = "VERTICAL", math.radians(fov), .02
    ob = bpy.data.objects.new("eye", cam)
    s.collection.objects.link(ob)
    ob.location = G(*eye)
    ob.rotation_euler = (G(*look) - ob.location).to_track_quat("-Z", "Y").to_euler()
    s.camera = ob
    s.render.resolution_x, s.render.resolution_y = size
    s.render.film_transparent = clear
    s.cycles.samples, s.cycles.use_denoising = 48, True
    s.view_settings.view_transform = "Standard"
    s.render.image_settings.file_format = "PNG"
    s.render.image_settings.color_mode = "RGBA" if clear else "RGB"
    s.render.filepath = path
    bpy.ops.render.render(write_still=True)


def shots(models, work, names):
    floor = bpy.data.meshes.new("floor")
    floor.from_pydata([(-6, -6, 0), (6, -6, 0), (6, 6, 0), (-6, 6, 0)], [], [(0, 1, 2, 3)])
    ob = bpy.data.objects.new("floor", floor)
    m = bpy.data.materials.new("floor")
    m.use_nodes = True
    m.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (.16, .125, .095, 1)
    floor.materials.append(m)
    bpy.context.scene.collection.objects.link(ob)
    for name in names:
        station, eye, look, fov, without = SHOTS[name]
        if station not in models:
            continue
        parts = place(models, station)
        for c in parts:
            c.hide_render = c["part"] in without
        camera(eye, look, fov, (1280, 720), os.path.join(work, "shot-" + name + ".png"))
        for c in parts:
            bpy.data.objects.remove(c)
    ob.hide_render = True


def icons(models):
    views = {"wort": ("wort", (.35, .55, .75), (0, .145, 0), 28), "beer": ("beer", (.0, .16, .62), (0, .117, 0), 24), "recipe": ("recipe", (0, .62, -.06), (0, 0, 0), 30)}
    stations = {"brewkettle": ("kettle", (.95, 1.75, 2.35), (.04, .70, -.05), 45), "beerbarrel": ("barrel", (-1.15, 1.5, 2.1), (.13, .55, -.02), 36)}
    for name, (model, eye, look, fov) in views.items():
        parts = []
        for ob in models[model]:
            c = ob.copy()
            bpy.context.scene.collection.objects.link(c)
            c.hide_render = False
            parts.append(c)
        camera(eye, look, fov, (512, 512), os.path.join(ASSETS, "icon-" + name + ".png"), True)
        for c in parts:
            bpy.data.objects.remove(c)
    for name, (station, eye, look, fov) in stations.items():
        parts = place(models, station)
        camera(eye, look, fov, (512, 512), os.path.join(ASSETS, "icon-" + name + ".png"), True)
        for c in parts:
            bpy.data.objects.remove(c)


def write(models):
    """The file: one node per model; a model with a picture gets it as one more material."""
    done = []
    for name, parts in models.items():
        copies = []
        for ob in parts:
            c = ob.copy()
            c.data = ob.data.copy()
            bpy.context.scene.collection.objects.link(c)
            c.hide_render = False
            copies.append(c)
        only(*copies)
        if len(copies) > 1:
            bpy.ops.object.join()
        one = bpy.context.view_layer.objects.active
        for ob in parts:
            ob.name = ob.data.name = "old"
        one.name = one.data.name = name
        done.append(one)
    only(*done)
    path = os.path.join(ASSETS, "brewery.glb")
    bpy.ops.export_scene.gltf(filepath=path, export_format="GLB", use_selection=True, export_yup=True, export_apply=False, export_image_format="JPEG", export_image_quality=92,
                              export_normals=True, export_tangents=False, export_texcoords=True, export_materials="EXPORT", export_animations=False, export_extras=False, export_attributes=False)
    share(path)
    say("wrote", path, "%.1f MB" % (os.path.getsize(path) / 1e6))


def share(path):
    """Blender writes a texture per material although they show the same picture, and the game would unpack each one: every picture once."""
    with open(path, "rb") as h:
        data = h.read()
    size = struct.unpack("<I", data[12:16])[0]
    tree, rest = json.loads(data[20:20 + size]), data[20 + size:]
    first, kept, index = {}, [], []
    for texture in tree["textures"]:
        key = json.dumps(texture, sort_keys=True)
        if key not in first:
            first[key] = len(kept)
            kept.append(texture)
        index.append(first[key])
    for m in tree["materials"]:
        for slot in (m.get("pbrMetallicRoughness", {}).get("baseColorTexture"), m.get("normalTexture")):
            if slot:
                slot["index"] = index[slot["index"]]
    tree["textures"] = kept
    text = json.dumps(tree, separators=(",", ":")).encode()
    text += b" " * (-len(text) % 4)
    with open(path, "wb") as h:
        h.write(data[:8] + struct.pack("<II", 20 + len(text) + len(rest), len(text)) + data[16:20] + text + rest)
    say(len(index), "textures became", len(kept))


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--work", required=True)
    p.add_argument("--only", default="")
    p.add_argument("--size", type=int, default=2048)
    p.add_argument("--shots", default="")
    p.add_argument("--write", action="store_true")
    a = p.parse_args(sys.argv[sys.argv.index("--") + 1:])
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob)
    gpu()
    picture = bpy.data.images.load(os.path.join(a.work, "picture.png"))
    paper = shown("Based brewery picture", picture, None, 0, .8, True)
    models = {}
    for atlas, makers in ATLASES.items():
        if a.only and atlas not in a.only.split(","):
            continue
        start = time.time()
        solids = []
        for make in makers:
            model = make()
            solid, flat = join(model)
            if solid is not None:
                drop_hidden(solid)
                solids.append(solid)
            if flat is not None:
                flat.data.materials.clear()
                flat.data.materials.append(paper)
            models[model.name] = [o for o in (solid, flat) if o is not None]
        say(atlas, "built in %.0f s," % (time.time() - start), sum(len(q.vertices) - 2 for o in solids for q in o.data.polygons), "triangles")
        unwrap(solids, a.size)
        colour, normal = bake(atlas, solids, a.size, a.work)
        finish(atlas, solids, colour, normal)
    for parts in models.values():
        for ob in parts:
            ob.hide_render = True
    for name, parts in models.items():
        say("%-13s %6d triangles" % (name, sum(len(q.vertices) - 2 for o in parts for q in o.data.polygons)))
    light()
    if a.shots:
        shots(models, a.work, SHOTS if a.shots == "all" else a.shots.split(","))
    if a.write:
        icons(models)
        write(models)


main()
