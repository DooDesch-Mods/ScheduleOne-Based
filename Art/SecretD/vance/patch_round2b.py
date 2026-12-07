"""Round-2 follow-up patch: deeper eye cap, deeper mouth slit, lower collar so the neck shows."""
import os
D = os.path.dirname(os.path.abspath(__file__))


def patch(name, pairs):
    p = os.path.join(D, name)
    s = open(p, encoding="utf-8").read()
    for a, b in pairs:
        assert a in s, a
        s = s.replace(a, b, 1)
    open(p, "w", encoding="utf-8").write(s)


patch("build_vance.py", [
    ("cy = ys + 0.0115 ", "cy = ys + 0.003 "),
    ("    (1.640, 0.088, -0.098, 0.098), (1.600, 0.104, -0.108, 0.108), (1.545, 0.138, -0.108, 0.108),",
     "    (1.585, 0.098, -0.100, 0.100), (1.560, 0.112, -0.108, 0.108), (1.530, 0.140, -0.110, 0.110),"),
    ("rz = [1.640, 1.600, 1.55, 1.505, 1.44,", "rz = [1.585, 1.560, 1.53, 1.505, 1.44,"),
    ("    if rz[i] < 1.60:\n        if rz[i] < 0.95",
     "    if rz[i] < 1.60:\n        if rz[i] < 1.56 and dj in (-2, 1):\n            DROP.add(fi)\n        if rz[i] < 0.95"),
    ("smoothstep(1.62, 1.55, z) * smoothstep(0.95, 1.25, z) if z < 1.62 else 0.0",
     "smoothstep(1.58, 1.52, z) * smoothstep(0.95, 1.25, z) if z < 1.58 else 0.0"),
    ("fold += 0.018 * smoothstep(1.52, 1.60, z)", "fold += 0.014 * smoothstep(1.50, 1.58, z)"),
])
patch("vance_common.py", [
    ('("mouthslit", 0.0, 1.652, 0.030, 0.011, -0.020)', '("mouthslit", 0.0, 1.652, 0.031, 0.012, -0.030)'),
])
print("patched b")
