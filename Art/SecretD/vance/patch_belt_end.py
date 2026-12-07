"""Shortens the left loose belt end (0.52 -> 0.40 m) in vance.blend and in build_vance.py so it stays above the floor when kneeling.

Run: blender.exe -b vance.blend --python patch_belt_end.py     (the source patch is applied by the same run)
"""
import os, json, bpy
D = os.path.dirname(os.path.abspath(__file__))

p = os.path.join(D, "build_vance.py")
s = open(p, encoding="utf-8").read()
old = "((1, 0.045, 0.52), (-1, -0.060, 0.40))"
if old in s:
    s = s.replace(old, "((1, 0.045, 0.40), (-1, -0.060, 0.40))")
    open(p, "w", encoding="utf-8").write(s)
    print("VANCE source patched")
else:
    print("VANCE source already patched or anchor missing:", "0.045, 0.40" in s)

r = json.load(open(os.path.join(D, "uv_layout.json")))["vance_robe"]["rects"]["beltend"]
ob = bpy.data.objects["vance_robe"]
me = ob.data
uv = me.uv_layouts[0] if hasattr(me, "uv_layouts") else me.uv_layers.active
moved = set()
for poly in me.polygons:
    us = [uv.data[li].uv for li in poly.loop_indices]
    cu = sum(u[0] for u in us) / len(us)
    cv = sum(u[1] for u in us) / len(us)
    if r[0] <= cu <= r[2] and r[1] <= cv <= r[3]:
        moved.update(poly.vertices)
n = 0
for vi in moved:
    v = me.vertices[vi]
    if v.co.x > 0:
        v.co.z = 1.01 - (1.01 - v.co.z) * (0.40 / 0.52)
        n += 1
me.update()
print("VANCE belt end vertices found", len(moved), "moved", n)
bpy.ops.wm.save_mainfile()
