"""Secret D group "tunnel": Mr. Vance's hand-dug tunnel from the motel cellar into the sewer.

Run:  blender -b --factory-startup --python-exit-code 1 --python build_tunnel.py

Rebuilds from scratch: textures (exported PNGs for brick, metal, cable, bulb; render-only placeholders for earth,
floor, timber), every mesh, tunnel.blend, tunnel.fbx, materials.json and stats.json.
"""
import json
import math
import os
import sys
import time
import traceback

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import tunnel_common as tc   # noqa: E402  (sets the BLAS thread count before numpy loads)

import bmesh   # noqa: E402
import bpy     # noqa: E402
import numpy as np   # noqa: E402
from mathutils import Vector   # noqa: E402
from mathutils.bvhtree import BVHTree   # noqa: E402
from mathutils.geometry import tessellate_polygon   # noqa: E402

import tunnel_geo as tg   # noqa: E402
import tunnel_tex as tt   # noqa: E402

log = tc.log

MATERIALS_JSON = {
    "tunnel_earth": {"smoothness": 0.12, "metallic": 0.0, "emission": [0, 0, 0]},
    "tunnel_floor": {"smoothness": 0.07, "metallic": 0.0, "emission": [0, 0, 0]},
    "tunnel_timber": {"smoothness": 0.1, "metallic": 0.0, "emission": [0, 0, 0]},
    "tunnel_brick": {"smoothness": 0.08, "metallic": 0.0, "emission": [0, 0, 0]},
    "tunnel_loosebrick": {"smoothness": 0.08, "metallic": 0.0, "emission": [0, 0, 0]},
    "tunnel_metal": {"smoothness": 0.45, "metallic": 0.8, "emission": [0, 0, 0]},
    "tunnel_cable": {"smoothness": 0.3, "metallic": 0.0, "emission": [0, 0, 0]},
    "tunnel_bulb": {"smoothness": 0.85, "metallic": 0.0, "emission": [0.6, 0.468, 0.3]},
}
PLACEHOLDER_MATS = ("tunnel_earth", "tunnel_floor", "tunnel_timber")
RENDER_TILE = {"tunnel_earth": 1.5, "tunnel_floor": 1.5, "tunnel_timber": 1.0}


def mesh_from_builder(name, mb, weld=True):
    verts = np.array(mb.verts, np.float64)
    tris = np.array(mb.tris, np.int64)
    mats = np.array(mb.mat, np.int64)
    uvs = np.array(mb.uvs, np.float64)
    a = np.linalg.norm(np.cross(verts[tris[:, 1]] - verts[tris[:, 0]], verts[tris[:, 2]] - verts[tris[:, 0]]), axis=1)
    keep = a > 1e-10
    if (~keep).any():
        log("%s: dropped %d zero-area triangles before welding" % (name, int((~keep).sum())))
    tris, mats = tris[keep], mats[keep]
    me = bpy.data.meshes.new(name)
    me.vertices.add(len(verts))
    me.vertices.foreach_set("co", verts.astype(np.float32).reshape(-1))
    me.loops.add(len(tris) * 3)
    me.polygons.add(len(tris))
    me.loops.foreach_set("vertex_index", tris.astype(np.int32).reshape(-1))
    me.polygons.foreach_set("loop_start", (np.arange(len(tris)) * 3).astype(np.int32))
    me.polygons.foreach_set("loop_total", np.full(len(tris), 3, np.int32))
    me.update(calc_edges=True)
    layer = me.uv_layers.new(name="UVMap")
    layer.data.foreach_set("uv", uvs[tris.reshape(-1)].astype(np.float32).reshape(-1))
    me.polygons.foreach_set("material_index", mats.astype(np.int32))
    if weld:
        bm = bmesh.new()
        bm.from_mesh(me)
        bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=2e-5)
        bmesh.ops.dissolve_degenerate(bm, dist=1e-7, edges=bm.edges)
        loose = [v for v in bm.verts if not v.link_faces]
        if loose:
            bmesh.ops.delete(bm, geom=loose, context="VERTS")
        bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 3])
        bm.to_mesh(me)
        bm.free()
    me.polygons.foreach_set("use_smooth", np.ones(len(me.polygons), bool))
    if me.validate(verbose=True):
        log("WARN %s: validate() corrected the mesh" % name)
    me.update()
    return me


def make_material(name, albedo_path, normal_path, smoothness, metallic=0.0, emission=None, tile=None):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Roughness"].default_value = 1.0 - smoothness
    bsdf.inputs["Metallic"].default_value = metallic
    uvsrc = None
    if tile:
        tc_node = nt.nodes.new("ShaderNodeTexCoord")
        mp = nt.nodes.new("ShaderNodeMapping")
        mp.inputs["Scale"].default_value = (1.0 / tile, 1.0 / tile, 1.0)
        nt.links.new(tc_node.outputs["UV"], mp.inputs["Vector"])
        uvsrc = mp.outputs["Vector"]
    alb = nt.nodes.new("ShaderNodeTexImage")
    alb.image = bpy.data.images.load(albedo_path)
    alb.image.colorspace_settings.name = "sRGB"
    if uvsrc is not None:
        nt.links.new(uvsrc, alb.inputs["Vector"])
    nt.links.new(alb.outputs["Color"], bsdf.inputs["Base Color"])
    if normal_path:
        nimg = nt.nodes.new("ShaderNodeTexImage")
        nimg.image = bpy.data.images.load(normal_path)
        nimg.image.colorspace_settings.name = "Non-Color"
        if uvsrc is not None:
            nt.links.new(uvsrc, nimg.inputs["Vector"])
        nmap = nt.nodes.new("ShaderNodeNormalMap")
        nmap.uv_map = "UVMap"
        nt.links.new(nimg.outputs["Color"], nmap.inputs["Color"])
        nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    if emission is not None:
        bsdf.inputs["Emission Color"].default_value = (*emission, 1.0)
        bsdf.inputs["Emission Strength"].default_value = 1.0
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    return mat


def add_object(coll, name, mb, mats, weld=True):
    me = mesh_from_builder(name, mb, weld)
    for m in mats:
        me.materials.append(m)
    ob = bpy.data.objects.new(name, me)
    coll.objects.link(ob)
    return ob


def textures():
    os.makedirs(tc.UNITY_DIR, exist_ok=True)
    os.makedirs(tc.PLACEHOLDER_DIR, exist_ok=True)
    paths = {}
    t0 = time.time()
    a, n = tt.brick_tex()
    paths["tunnel_brick"] = (os.path.join(tc.UNITY_DIR, "tunnel_brick_albedo.png"), os.path.join(tc.UNITY_DIR, "tunnel_brick_normal.png"))
    tc.write_png(paths["tunnel_brick"][0], a); tc.write_png(paths["tunnel_brick"][1], n)
    log("tunnel_brick %dx%d albedo mean %.1f (%.1fs)" % (a.shape[1], a.shape[0], a.mean(), time.time() - t0))
    for name, fn in (("tunnel_loosebrick", tt.loose_brick_tex), ("tunnel_metal", tt.metal_tex), ("tunnel_cable", tt.cable_tex)):
        a, n = fn()
        pa, pn = os.path.join(tc.UNITY_DIR, name + "_albedo.png"), os.path.join(tc.UNITY_DIR, name + "_normal.png")
        tc.write_png(pa, a); tc.write_png(pn, n)
        paths[name] = (pa, pn)
        log("%s %dx%d albedo mean %.1f" % (name, a.shape[1], a.shape[0], a.mean()))
    a = tt.bulb_tex()
    pa = os.path.join(tc.UNITY_DIR, "tunnel_bulb_albedo.png")
    tc.write_png(pa, a)
    paths["tunnel_bulb"] = (pa, None)
    for name, fn in (("tunnel_earth", tt.earth_placeholder), ("tunnel_floor", tt.floor_placeholder), ("tunnel_timber", tt.timber_placeholder)):
        t0 = time.time()
        a, n = fn()
        pa, pn = os.path.join(tc.PLACEHOLDER_DIR, name + "_albedo.png"), os.path.join(tc.PLACEHOLDER_DIR, name + "_normal.png")
        tc.write_png(pa, a); tc.write_png(pn, n)
        paths[name] = (pa, pn)
        log("placeholder %s %dx%d albedo mean %.1f (%.1fs)" % (name, a.shape[1], a.shape[0], a.mean(), time.time() - t0))
    return paths


def obj_stats(ob):
    me = ob.data
    co = np.zeros(len(me.vertices) * 3)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    return dict(tris=len(me.polygons), bbox_min=[round(float(v), 4) for v in co.min(0)],
                bbox_max=[round(float(v), 4) for v in co.max(0)],
                size=[round(float(v), 4) for v in (co.max(0) - co.min(0))],
                origin=[round(float(v), 4) for v in ob.location], materials=[m.name for m in me.materials])


def main():
    t_start = time.time()
    log("Blender %s" % bpy.app.version_string)
    paths = textures()
    with open(os.path.join(tc.ART_DIR, "materials.json"), "w") as f:
        json.dump(MATERIALS_JSON, f, indent=2)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1.0
    coll = bpy.data.collections.new(tc.GROUP)
    scene.collection.children.link(coll)
    M = {}
    for name, spec in MATERIALS_JSON.items():
        pa, pn = paths[name]
        M[name] = make_material(name, pa, pn, spec["smoothness"], spec["metallic"],
                                emission=spec["emission"] if name == "tunnel_bulb" else None, tile=RENDER_TILE.get(name))

    def mats(key):
        return [M[n] for n in tg.MATS[key]]

    route = tc.Route()
    log("route: s_B %.3f s_E %.3f s_F %.3f tread %.4f min radius %.3f m at X %.2f, off C %.3f m, off D %.3f m"
        % (route.s_B, route.s_E, route.s_F, route.tread, route.min_radius, route.min_radius_x, route.dist_C, route.dist_D))
    log("stations s: %s" % np.round(route.stations, 3).tolist())
    t0 = time.time()
    tube = tg.Tube(route)
    log("relief raster %.1fs" % (time.time() - t0))
    info = {}
    t0 = time.time()
    mb, info["tunnel_gallery"] = tube.build("gallery")
    gallery_rows = tube.last_grid
    add_object(coll, "tunnel_gallery", mb, mats("tunnel_gallery"))
    log("gallery %s (%.1fs)" % (info["tunnel_gallery"], time.time() - t0))
    t0 = time.time()
    mb, info["tunnel_alcove"] = tube.build("alcove")
    info["tunnel_alcove"]["spoon"] = tube.spoon_info
    add_object(coll, "tunnel_alcove", mb, mats("tunnel_alcove"))
    log("alcove %s (%.1fs)" % (info["tunnel_alcove"], time.time() - t0))
    add_object(coll, "tunnel_alcove_col", tg.build_col(tube, "alcove"), mats("tunnel_alcove_col"))
    add_object(coll, "tunnel_gallery_col", tg.build_col(tube, "gallery"), mats("tunnel_gallery_col"))
    add_object(coll, "tunnel_breach_col", tg.build_breach_col(), mats("tunnel_breach_col"))
    mb, info["tunnel_timbers"] = tg.build_timbers(tube)
    add_object(coll, "tunnel_timbers", mb, mats("tunnel_timbers"))
    g_ob = bpy.data.objects["tunnel_gallery"]
    g_tree = BVHTree.FromObject(g_ob, bpy.context.evaluated_depsgraph_get())

    def ceil_fn(x, y, z):
        loc, nrm, idx, d = g_tree.ray_cast(Vector((x, y, z)), Vector((0, 0, 1)), 6.0)
        if loc is None:
            raise RuntimeError("no ceiling above (%.3f, %.3f, %.3f)" % (x, y, z))
        return loc.z
    mb, info["tunnel_cable"], bulbs, cable_pts = tg.build_cable(tube, info["tunnel_timbers"], ceil_fn)
    add_object(coll, "tunnel_cable", mb, mats("tunnel_cable"))
    info["bulb_centres"] = []
    for i, sock in enumerate(bulbs):
        mbb, centre = tg.build_bulb(sock)
        add_object(coll, "tunnel_bulb_%d" % (i + 1), mbb, mats("tunnel_bulb"))
        info["bulb_centres"].append([round(float(v), 4) for v in centre])
    mb, info["tunnel_end_brick"] = tg.build_end_brick(tube)
    add_object(coll, "tunnel_end_brick", mb, mats("tunnel_end_brick"))
    mb, binfo, U, opening, xs, poly, rng = tg.build_breach(tube)
    tris = tessellate_polygon([[Vector((y, z, 0.0)) for y, z in U]])
    n_b, crust_w = tg.finish_breach(mb, tris, U, opening, xs, poly, rng)
    binfo.update(tg.build_rubble(mb, rng, tube))
    binfo.update(bricks=n_b, crust_width=crust_w, slab_tris=len(tris))
    info["tunnel_breach"] = binfo
    breach = add_object(coll, "tunnel_breach", mb, mats("tunnel_breach"))
    breach.data.set_sharp_from_angle(angle=math.radians(38))
    # the single bricks of the last wall: six whole ones and two halves
    for i in range(8):
        half = i >= 6
        mbb = tc.MeshBuilder()
        tg.loose_brick(mbb, i, np.random.default_rng(940 + i), 0, half)
        brick = add_object(coll, "tunnel_lastbrick_%s%d" % ("half_" if half else "", i - 5 if half else i + 1), mbb, mats("tunnel_lastbrick"))
        brick.data.set_sharp_from_angle(angle=math.radians(30))
    add_object(coll, "tunnel_marker_o", tg.build_marker((0.0, 0.0, 0.0)), mats("tunnel_marker"))
    add_object(coll, "tunnel_marker_f", tg.build_marker((tc.X_F, tc.Y_E, tc.Z_E)), mats("tunnel_marker"))
    bpy.context.view_layer.update()

    # route data the verify and render scripts read back
    route_json = dict(s_B=route.s_B, s_E=route.s_E, s_F=route.s_F, tread=route.tread, min_radius=route.min_radius,
                      dist_C=route.dist_C, dist_D=route.dist_D, stations=route.stations.tolist(),
                      riser_s0=route.riser_s0.tolist(), cable_points=np.asarray(cable_pts).round(4).tolist(),
                      info=info)
    with open(os.path.join(tc.ART_DIR, "route.json"), "w") as f:
        json.dump(route_json, f, indent=1, default=float)

    blend_path = os.path.join(tc.ART_DIR, "tunnel.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend_path)
    for im in bpy.data.images:
        try:
            im.filepath = bpy.path.relpath(im.filepath_from_user(), start=tc.ART_DIR)
        except ValueError as e:
            log("WARN: cannot make %s relative: %s" % (im.name, e))
    bpy.ops.wm.save_as_mainfile(filepath=blend_path)
    log("blend written %s" % blend_path)

    # FBX: the three materials the game replaces carry no texture reference
    for name in PLACEHOLDER_MATS:
        nt = M[name].node_tree
        for node in [n for n in nt.nodes if n.type in ("TEX_IMAGE", "MAPPING", "TEX_COORD", "NORMAL_MAP")]:
            nt.nodes.remove(node)
    bpy.ops.object.select_all(action="DESELECT")
    for ob in coll.objects:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = coll.objects[0]
    fbx_path = os.path.join(tc.UNITY_DIR, "tunnel.fbx")
    bpy.ops.export_scene.fbx(
        filepath=fbx_path, use_selection=True, global_scale=1.0, apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y", bake_space_transform=True,
        object_types={"MESH"}, use_mesh_modifiers=True, mesh_smooth_type="FACE", use_tspace=False,
        use_custom_props=False, bake_anim=False, path_mode="AUTO", embed_textures=False)
    log("fbx written %s (%d bytes)" % (fbx_path, os.path.getsize(fbx_path)))

    stats = {ob.name: obj_stats(ob) for ob in sorted(coll.objects, key=lambda o: o.name)}
    for name, st in stats.items():
        log("%-20s tris %6d  bbox %s .. %s  size %s  origin %s  mats %s" % (name, st["tris"], st["bbox_min"], st["bbox_max"],
                                                                           st["size"], st["origin"], st["materials"]))
    with open(os.path.join(tc.ART_DIR, "stats.json"), "w") as f:
        json.dump(stats, f, indent=1)
    log("done in %.1fs" % (time.time() - t_start))


try:
    main()
except Exception:
    traceback.print_exc()
    log("ERROR: build failed")
    sys.exit(1)
