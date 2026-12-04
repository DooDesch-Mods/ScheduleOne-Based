"""Round-2: per object, min y (wall at -0.555) and min z (floor at 0) over the kneel and stand-up frames. Read-only."""
import bpy
arm = bpy.data.objects["Armature"]
names = ["vance_body", "vance_shirt", "vance_robe", "vance_hair", "vance_lamp"]
for act, rng in (("kneel_scratch", range(0, 91, 3)), ("stand_up", range(0, 37, 3))):
    arm.animation_data.action = bpy.data.actions[act]
    for n in names:
        ob = bpy.data.objects[n]
        mny, mnz = 9.0, 9.0
        for f in rng:
            bpy.context.scene.frame_set(f)
            ev = ob.evaluated_get(bpy.context.evaluated_depsgraph_get())
            me = ev.to_mesh()
            mny = min(mny, min(v.co.y for v in me.vertices))
            mnz = min(mnz, min(v.co.z for v in me.vertices))
            ev.to_mesh_clear()
        print("VANCE ALLCHECK %s %s min y %.3f min z %.3f" % (act, n, mny, mnz))
