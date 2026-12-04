"""Rebuilds the whole Secret D "corner" group from scratch: textures (numpy -> PNG), meshes, materials,
corner.blend, corner.fbx, materials.json, stats.json.

Run:  blender --background --factory-startup --python-exit-code 1 --python build_corner.py
Then: blender --background --factory-startup --python-exit-code 1 --python render_corner.py
"""
import sys
import os
import json
import traceback

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import bpy
import bmesh
from mathutils import Vector
import corner_lib as L
import corner_tex as T
import corner_models as M

try:
    # --- clean scene
    bpy.ops.wm.read_factory_settings(use_empty=True)
    L.log("Blender", bpy.app.version_string)

    # --- textures and materials
    T.build_all_textures()
    L.save_textures()
    # the brief names the label atlas jar_labels.png; keep an identical copy next to the FBX
    import shutil
    shutil.copyfile(f"{L.UNITY}/corner_jar_labels_albedo.png", f"{L.UNITY}/jar_labels.png")
    shutil.copyfile(f"{L.UNITY}/corner_jar_labels_albedo.png", f"{L.TEXDIR}/jar_labels.png")
    for name in L.TEX:
        L.make_material(name)

    # --- assets: (builder, parent, target size, tolerance, origin mode)
    assets = [
        (M.model_mattress, "mattress", (0.90, 1.85, 0.18), 0.15, "bottom"),
        (M.model_bucket_open, "bucket_open", (0.30, 0.30, 0.35), 0.08, "bottom"),
        (M.model_bucket_lid, "bucket_lid", (0.30, 0.30, 0.35), 0.08, "bottom"),
        (M.model_shelf, "shelf", (1.40, 0.30, None), 0.08, "bottom"),
        (M.model_jar, "jar", (0.06, 0.06, 0.085), 0.08, "bottom"),
        (M.model_tooth_molar, "tooth_molar", (None, None, None), 0.08, "center"),
        (M.model_tooth_incisor, "tooth_incisor", (None, None, None), 0.08, "center"),
        (M.model_rat, "rat_skeleton", (None, 0.26, None), 0.08, "bottom"),
        (M.model_polaroid, None, None, 0.0, None),
        (M.model_crt, "crt_tv", (0.50, 0.45, 0.45), 0.08, "bottom"),
        (M.model_spoon, None, None, 0.0, None),
        (M.model_spoon_bent, None, None, 0.0, None),
        (M.model_foil, "foil", (0.14, 0.10, None), 0.08, "bottom"),
        (M.model_fly, "fly", (None, 0.0096, None), 0.08, "center"),
    ]
    objs = []
    for builder, parent, target, tol, mode in assets:
        parts = builder()
        if parent is not None:
            pbm = [bm for (n, bm, m) in parts if n == parent][0]
            sc, off = L.normalize_group([bm for (n, bm, m) in parts], pbm, target, tol, mode)
            L.log(f"{parent}: scale {tuple(round(c, 4) for c in sc)} offset {tuple(round(c, 4) for c in off)}")
        for (name, bm, mats) in parts:
            sharp = {"shelf": 40, "crt_tv": 50, "polaroid": 60, "foil": 60, "spoon": 70, "spoon_bent": 70,
                     "jar_label": None}.get(name, 55)
            open_sheet = name in ("crt_screen", "polaroid_photo", "jar_label")
            if open_sheet:
                # open single-sided sheets: orientation is authored, never recomputed. Front = -Y (screen, photo),
                # label faces away from the jar axis.
                bm.normal_update()
                if name == "jar_label":
                    score = sum(f.normal.dot(Vector((f.calc_center_median().x, f.calc_center_median().y, 0))) for f in bm.faces)
                else:
                    score = -sum(f.normal.y for f in bm.faces)
                if score < 0:
                    bmesh.ops.reverse_faces(bm, faces=bm.faces)
                    L.log(f"{name}: flipped faces to face the front")
                bm.normal_update()
                L.log(f"{name}: facing score {score:.4f} (positive = front)")
            ob = L.make_object(name, bm, mats, sharp_deg=sharp, recalc=not (open_sheet or name in ('spoon', 'spoon_bent', 'foil')))
            objs.append(ob)
            bm.free()

    # --- report
    stats = {}
    dg = bpy.context.evaluated_depsgraph_get()
    for ob in objs:
        mw = ob.matrix_world
        pts = [mw @ Vector(c) for c in ob.bound_box]
        lo = Vector((min(p[i] for p in pts) for i in range(3)))
        hi = Vector((max(p[i] for p in pts) for i in range(3)))
        stats[ob.name] = dict(tris=L.tri_count(ob), size=[round(hi[i] - lo[i], 5) for i in range(3)],
                              bbox_min=[round(c, 5) for c in lo], bbox_max=[round(c, 5) for c in hi],
                              origin=[round(c, 5) for c in ob.location],
                              materials=[m.name for m in ob.data.materials])
        s = stats[ob.name]
        L.log(f"{ob.name:16s} tris={s['tris']:5d} size={s['size']} bbox_min={s['bbox_min']} origin={s['origin']} mats={s['materials']}")
    # shelf board tops, usable x range and depth centre; label UV range; facing of the open sheets
    sh = ob_ = bpy.data.objects["shelf"]
    tops = {}
    for p in sh.data.polygons:
        if p.normal.z > 0.99 and p.area > 0.004:
            z = round(p.center.z, 4)
            xs_ = [sh.data.vertices[i].co.x for i in p.vertices]
            ys_ = [sh.data.vertices[i].co.y for i in p.vertices]
            t = tops.setdefault(z, [1e9, -1e9, 1e9, -1e9])
            t[0], t[1] = min(t[0], min(xs_)), max(t[1], max(xs_))
            t[2], t[3] = min(t[2], min(ys_)), max(t[3], max(ys_))
    stats["shelf_boards"] = {str(z): dict(x_min=round(v[0], 4), x_max=round(v[1], 4), y_min=round(v[2], 4), y_max=round(v[3], 4))
                             for z, v in sorted(tops.items())}
    L.log("shelf board tops:", stats["shelf_boards"])
    lab = bpy.data.objects["jar_label"].data
    uvs = [d.uv[:] for d in lab.uv_layers.active.data]
    stats["jar_label_uv"] = dict(u_min=min(u for u, v in uvs), u_max=max(u for u, v in uvs),
                                 v_min=min(v for u, v in uvs), v_max=max(v for u, v in uvs))
    L.log("jar_label uv:", stats["jar_label_uv"])
    for n_ in ("crt_screen", "polaroid_photo", "jar_label"):
        me_ = bpy.data.objects[n_].data
        ny = sum(p.normal.y * p.area for p in me_.polygons)
        L.log(f"{n_}: summed normal.y*area = {ny:.6f} (screen/photo front must be negative)")
    with open(f"{L.ART}/stats.json", "w") as f:
        json.dump(stats, f, indent=1)

    # --- materials.json
    mj = {}
    for k, v in L.MATINFO.items():
        e = dict(smoothness=v["smoothness"], metallic=v["metallic"], emission=v["emission"])
        for extra in ("atlas", "texture", "cutout"):
            if extra in v:
                e[extra] = v[extra]
        mj[k] = e
    mj["corner_screen"]["note"] = "the game draws TV static on this material"
    mj["corner_photo"]["note"] = "white placeholder, the game puts its own picture here"
    with open(f"{L.ART}/materials.json", "w") as f:
        json.dump(mj, f, indent=1)

    # --- save .blend
    bpy.ops.wm.save_as_mainfile(filepath=f"{L.ART}/corner.blend")
    L.log("saved corner.blend")

    # --- FBX
    bpy.ops.object.select_all(action="DESELECT")
    for ob in objs:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.export_scene.fbx(
        filepath=f"{L.UNITY}/corner.fbx", use_selection=True, global_scale=1.0, apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y", bake_space_transform=True,
        object_types={"MESH"}, use_mesh_modifiers=True, mesh_smooth_type="FACE", use_tspace=False,
        add_leaf_bones=False, bake_anim=False, use_custom_props=False, path_mode="AUTO", embed_textures=False)
    L.log("exported corner.fbx", os.path.getsize(f"{L.UNITY}/corner.fbx"), "bytes")
except Exception:
    traceback.print_exc()
    sys.exit(1)
