"""Fresh import of vance.fbx in a clean Blender: objects, bones vs reference, takes, skinning, pose sanity.

Run: blender.exe -b --python vance_verify_fbx.py   (factory settings, no .blend)
"""
import sys, os, math, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy
from mathutils import Vector, Matrix
from vance_common import *

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=os.path.join(UNITY, "vance.fbx"), use_anim=True, automatic_bone_orientation=False,
                         primary_bone_axis="Y", secondary_bone_axis="X", global_scale=1.0)
ref = json.load(open(REF_BONES_JSON))
arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
log("IMPORT objects:", sorted((o.name, o.type) for o in bpy.data.objects))
log("armature", arm.name, "loc", tuple(round(v, 4) for v in arm.location), "rot", tuple(round(math.degrees(v), 2) for v in arm.rotation_euler), "scale", tuple(round(v, 4) for v in arm.scale))
log("bones in FBX", len(arm.data.bones), "names identical to reference:", set(ref) == {b.name for b in arm.data.bones})
# world-space comparison (the importer adds its own root conversion), positions and axis directions
M = arm.matrix_world
worst_pos, worst_ang, wn = 0.0, 0.0, ""
# ref heads are in the game's world space = the original armature space (identity object transform)
for b in arm.data.bones:
    r = ref[b.name]
    hw = M @ b.head_local
    d = (hw - Vector(r["head"])).length
    mr = Matrix(r["matrix_local"]).to_3x3()
    mw = (M @ b.matrix_local).to_3x3().normalized()
    ang = (mr.to_quaternion().rotation_difference(mw.to_quaternion())).angle
    ang = min(ang, 2 * math.pi - ang)
    if d > worst_pos:
        worst_pos, wn = d, b.name
    worst_ang = max(worst_ang, ang)
log("FBX BONES vs reference (world): max head diff %.3e m (%s), max bone-axes rotation diff %.3e rad" % (worst_pos, wn, worst_ang))
for a in bpy.data.actions:
    chans = sorted({(fc.data_path.split(".")[-1], ) for fc in (a.fcurves if hasattr(a, "fcurves") else [])}) if hasattr(a, "fcurves") else "n/a"
    log("TAKE", a.name, "frame range", tuple(a.frame_range))
for ob in bpy.data.objects:
    if ob.type != "MESH":
        continue
    me = ob.data
    tris = sum(len(p.vertices) - 2 for p in me.polygons)
    maxinf = max((len([g for g in v.groups if g.weight > 1e-6]) for v in me.vertices), default=0)
    log("MESH", ob.name, "tris", tris, "verts", len(me.vertices), "max influences", maxinf, "materials", [m.name if m else None for m in me.materials],
        "uv", [u.name for u in me.uv_layers], "parent", ob.parent.name if ob.parent else None)
# pose sanity: kneel frame 45 and stand_up last frame, body bbox in world space
dg0 = None
for act_name, frame in (("kneel_scratch", 45), ("stand_up", 36)):
    act = next((a for a in bpy.data.actions if a.name.endswith(act_name)), None)
    if act is None:
        log("MISSING TAKE", act_name)
        continue
    arm.animation_data_create()
    arm.animation_data.action = act
    bpy.context.scene.frame_set(frame)
    dg = bpy.context.evaluated_depsgraph_get()
    ob = bpy.data.objects.get("vance_body")
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    pts = [ob.matrix_world @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    log("POSED", act_name, frame, "vance_body bbox min", tuple(round(min(p[i] for p in pts), 3) for i in range(3)), "max", tuple(round(max(p[i] for p in pts), 3) for i in range(3)))
