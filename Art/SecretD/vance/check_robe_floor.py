"""Lists robe vertices that go below z=0.01 in the kneel pose (frame 0 and 45). Read-only."""
import bpy
arm = bpy.data.objects["Armature"]
arm.animation_data.action = bpy.data.actions["kneel_scratch"]
ob = bpy.data.objects["vance_robe"]
for f in (0, 45):
    bpy.context.scene.frame_set(f)
    ev = ob.evaluated_get(bpy.context.evaluated_depsgraph_get())
    me = ev.to_mesh()
    bad = [(i, tuple(round(c, 3) for c in v.co)) for i, v in enumerate(me.vertices) if v.co.z < 0.02]
    rest = [tuple(round(c, 3) for c in ob.data.vertices[i].co) for i, _ in bad]
    print("VANCE ROBEFLOOR frame", f, "count", len(bad), bad[:12], "rest", rest[:12])
    ev.to_mesh_clear()
