"""Reports the most forward body vertex (min y) and lowest z per kneel_scratch frame. Read-only."""
import bpy
arm = bpy.data.objects["Armature"]
arm.animation_data.action = bpy.data.actions["kneel_scratch"]
ob = bpy.data.objects["vance_body"]
res = []
for f in range(0, 91, 3):
    bpy.context.scene.frame_set(f)
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    ys = min(v.co.y for v in me.vertices)
    zs = min(v.co.z for v in me.vertices)
    ev.to_mesh_clear()
    res.append((f, round(ys, 3), round(zs, 3)))
print("VANCE WALLCHECK min y over frames: %.3f (wall at -0.555), max y %.3f; min z %.3f" % (min(r[1] for r in res), max(r[1] for r in res), min(r[2] for r in res)))
print("VANCE WALLCHECK", res[:12])
