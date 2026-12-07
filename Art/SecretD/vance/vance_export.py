"""Stage 4: armature check against the reference, FBX export (rig settings from the Vance brief).

Run: blender.exe -b vance.blend --python vance_export.py
"""
import sys, os, math, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bpy
from mathutils import Vector, Matrix, Quaternion
from vance_common import *

ref = json.load(open(REF_BONES_JSON))
arm = bpy.data.objects["Armature"]

# ---- 1. the armature must be exactly the game's: compare every bone head, tail and roll -------------
def compare_bones(arm_obj, ref, label):
    worst = {"head": 0.0, "tail": 0.0, "roll": 0.0, "matrix": 0.0}
    worst_name = {}
    names_ok = set(ref) == {b.name for b in arm_obj.data.bones}
    for b in arm_obj.data.bones:
        r = ref[b.name]
        dh = (b.head_local - Vector(r["head"])).length
        dt = (b.tail_local - Vector(r["tail"])).length
        axis = (b.tail_local - b.head_local).normalized()
        _, roll = bpy.types.Bone.AxisRollFromMatrix(b.matrix_local.to_3x3(), axis=axis)
        dr = abs(math.atan2(math.sin(roll - r["roll"]), math.cos(roll - r["roll"])))
        dm = max(abs(b.matrix_local[i][j] - r["matrix_local"][i][j]) for i in range(4) for j in range(4))
        par_ok = (b.parent.name if b.parent else None) == r["parent"]
        if not par_ok:
            log("PARENT MISMATCH", b.name)
        for k, v in (("head", dh), ("tail", dt), ("roll", dr), ("matrix", dm)):
            if v > worst[k]:
                worst[k] = v
                worst_name[k] = b.name
    log("ARMATURE CHECK", label, "bone count", len(arm_obj.data.bones), "names identical:", names_ok,
        "max head diff %.3e (%s), max tail diff %.3e (%s), max roll diff %.3e rad (%s), max matrix_local diff %.3e (%s)" % (
            worst["head"], worst_name.get("head"), worst["tail"], worst_name.get("tail"), worst["roll"], worst_name.get("roll"),
            worst["matrix"], worst_name.get("matrix")))
    return worst


compare_bones(arm, ref, "vance.blend vs reference GLB import")
log("armature object transform loc", tuple(arm.location), "rot", tuple(arm.rotation_euler), "scale", tuple(arm.scale))

# ---- 2. rest pose for the export ----------------------------------------------------------------------
if arm.animation_data:
    arm.animation_data.action = None
for pb in arm.pose.bones:
    pb.rotation_quaternion = Quaternion((1, 0, 0, 0))
    pb.location = Vector((0, 0, 0))
bpy.context.scene.frame_set(0)
for a in bpy.data.actions:
    a.use_fake_user = True

# ---- 3. FBX ---------------------------------------------------------------------------------------------
for o in bpy.context.view_layer.objects:
    o.select_set(False)
arm.select_set(True)
for n in PARTS:
    bpy.data.objects[n].select_set(True)
bpy.context.view_layer.objects.active = arm
fbx = os.path.join(UNITY, "vance.fbx")
bpy.ops.export_scene.fbx(
    filepath=fbx, use_selection=True, object_types={"ARMATURE", "MESH"},
    global_scale=1.0, apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL",
    axis_forward="-Z", axis_up="Y", bake_space_transform=False,
    use_mesh_modifiers=True, mesh_smooth_type="FACE", use_tspace=False,
    use_custom_props=False, add_leaf_bones=False, primary_bone_axis="Y", secondary_bone_axis="X",
    use_armature_deform_only=False, armature_nodetype="NULL",
    bake_anim=True, bake_anim_use_all_bones=True, bake_anim_use_nla_strips=False, bake_anim_use_all_actions=True,
    bake_anim_force_startend_keying=True, bake_anim_step=1.0, bake_anim_simplify_factor=0.0,
    path_mode="AUTO", embed_textures=False, batch_mode="OFF")
log("exported", fbx, os.path.getsize(fbx), "bytes")

# ---- 4. per-object report on the source -----------------------------------------------------------------
bone_names = {b.name for b in arm.data.bones}
for n in PARTS:
    ob = bpy.data.objects[n]
    me = ob.data
    tris = sum(len(p.vertices) - 2 for p in me.polygons)
    maxinf, worst_sum = 0, 0.0
    bad_groups = [g.name for g in ob.vertex_groups if g.name not in bone_names]
    for v in me.vertices:
        ws = [g.weight for g in v.groups if g.weight > 1e-6]
        maxinf = max(maxinf, len(ws))
        worst_sum = max(worst_sum, abs(sum(ws) - 1.0))
    log("OBJECT", n, "tris", tris, "verts", len(me.vertices), "max influences", maxinf, "max |sum-1| %.2e" % worst_sum,
        "groups not bones:", bad_groups, "materials", [m.name for m in me.materials],
        "modifiers", [m.type for m in ob.modifiers], "parent", ob.parent.name if ob.parent else None)
    bb = [ob.matrix_world @ Vector(c) for c in ob.bound_box]
    log("   bbox min", tuple(round(min(p[i] for p in bb), 3) for i in range(3)), "max", tuple(round(max(p[i] for p in bb), 3) for i in range(3)))
for a in bpy.data.actions:
    log("ACTION", a.name, "frame range", tuple(a.frame_range), "fps", bpy.context.scene.render.fps)
