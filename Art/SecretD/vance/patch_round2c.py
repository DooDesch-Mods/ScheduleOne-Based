"""Round-2 reviewer follow-up: skull-shaped head, deeper face sculpt, small strap lamp, heavier robe folds, readable eyes/mouth/robe paint."""
import os
D = os.path.dirname(os.path.abspath(__file__))


def patch(name, pairs):
    p = os.path.join(D, name)
    s = open(p, encoding="utf-8").read()
    for a, b in pairs:
        assert a in s, (name, a[:80])
        s = s.replace(a, b, 1)
    open(p, "w", encoding="utf-8").write(s)


patch("vance_common.py", [
    ("HEAD_EXP = 2.5", "HEAD_EXP = 2.2"),
    ('("eyesock", 0.044, 1.768, 0.022, 0.016, -0.024)', '("eyesock", 0.044, 1.768, 0.024, 0.018, -0.036)'),
    ('("browridge", 0.044, 1.800, 0.030, 0.007, 0.010)', '("browridge", 0.044, 1.803, 0.032, 0.008, 0.014)'),
    ('("temple", 0.100, 1.790, 0.022, 0.035, -0.016)', '("temple", 0.098, 1.790, 0.024, 0.036, -0.024)'),
    ('("cheekhollow", 0.058, 1.683, 0.026, 0.030, -0.030)', '("cheekhollow", 0.054, 1.672, 0.027, 0.032, -0.044)'),
    ('("cheekbone", 0.070, 1.722, 0.020, 0.009, 0.010)', '("cheekbone", 0.068, 1.724, 0.022, 0.010, 0.017)'),
    ('("jawhollow", 0.085, 1.645, 0.022, 0.020, -0.012)', '("jawhollow", 0.075, 1.640, 0.022, 0.020, -0.020)'),
    ('("chin", 0.0, 1.612, 0.016, 0.012, 0.009)', '("chin", 0.0, 1.612, 0.016, 0.012, 0.012)'),
    ('("mouthslit", 0.0, 1.652, 0.031, 0.012, -0.030)', '("mouthslit", 0.0, 1.652, 0.034, 0.015, -0.034)'),
    ("def head_dims(z):",
     '''def skull_w(z):
    """Width factor of the face below the cranium: narrow jaw, cheekbones at 1.72, full cranium above 1.80."""
    ks = [(1.598, 0.50), (1.64, 0.58), (1.69, 0.74), (1.72, 0.90), (1.76, 0.96), (1.80, 0.985), (1.85, 1.0)]
    if z <= ks[0][0]:
        return ks[0][1]
    for (z0, v0), (z1, v1) in zip(ks, ks[1:]):
        if z <= z1:
            t = (z - z0) / (z1 - z0)
            return v0 + (v1 - v0) * t * t * (3 - 2 * t)
    return 1.0


def skull_d(z):
    """Depth factor: the chin and mouth recede."""
    ks = [(1.598, 0.80), (1.64, 0.86), (1.69, 0.93), (1.72, 0.98), (1.76, 1.0)]
    if z <= ks[0][0]:
        return ks[0][1]
    for (z0, v0), (z1, v1) in zip(ks, ks[1:]):
        if z <= z1:
            t = (z - z0) / (z1 - z0)
            return v0 + (v1 - v0) * t * t * (3 - 2 * t)
    return 1.0


def head_dims(z):'''),
])

patch("build_vance.py", [
    ("    a *= 0.96 * (1.0 - 0.24 * (1 - smoothstep(1.62, 1.73, z)) if z < 1.73 else 1.0)\n",
     "    a *= skull_w(z)\n    d *= skull_d(z)\n"),
    ("    a, cy, d = head_dims(z)\n    s = max(-1.0, min(1.0, spow(x / a, 1.0 / HE)))",
     "    a, cy, d = head_dims(z)\n    a *= skull_w(z)\n    d *= skull_d(z)\n    s = max(-1.0, min(1.0, spow(x / a, 1.0 / HE)))"),
    ("band_z0, band_z1 = 1.823, 1.847", "band_z0, band_z1 = 1.827, 1.842"),
    ("wid = 0.009\n", "wid = 0.0045\n"),
    ("rs_ = [0.021, 0.027, 0.0295, 0.0295]", "rs_ = [0.011, 0.0145, 0.0165, 0.0165]"),
    ("ys_ = [y_surf + 0.002, y_surf - 0.006, y_surf - 0.026, y_surf - 0.031]", "ys_ = [y_surf + 0.002, y_surf - 0.004, y_surf - 0.016, y_surf - 0.021]"),
    ("0.0247 * math.cos(2 * math.pi * j / 20), y_front + 0.0055, lamp_z + 0.0247 * math.sin(2 * math.pi * j / 20)",
     "0.0135 * math.cos(2 * math.pi * j / 20), y_front + 0.0035, lamp_z + 0.0135 * math.sin(2 * math.pi * j / 20)"),
    ("gl_c = LB.vert(Vector((0, y_front + 0.0055 - 0.0045, lamp_z)), tag=\"lamp\")", "gl_c = LB.vert(Vector((0, y_front + 0.0035 - 0.003, lamp_z)), tag=\"lamp\")"),
    ("fold = (0.007 + 0.020 * smoothstep(1.3, 0.5, z)) * (math.sin(6 * th + 1.1 * math.sin(z * 4.0)) * 0.6 + math.sin(10 * th + z * 6) * 0.4)",
     "fold = (0.012 + 0.032 * smoothstep(1.3, 0.5, z)) * (math.sin(6 * th + 1.1 * math.sin(z * 4.0)) * 0.5 + math.sin(10 * th + z * 6) * 0.35 + math.sin(4 * th - z * 5) * 0.3)"),
    ("fold += 0.007 * (rng.random() - 0.5) * smoothstep(1.3, 0.5, z)", "fold += 0.011 * (rng.random() - 0.5) * smoothstep(1.3, 0.5, z)"),
])

patch("vance_textures.py", [
    ("S(0.62 + rag, 0.56 + rag, alpha))", "S(0.95 + rag, 0.88 + rag, alpha))"),
    ("S(0.47 + rag, 0.42 + rag, alpha))      # wide, ragged pupil", "S(0.80 + rag, 0.74 + rag, alpha))      # huge, ragged pupil"),
    ("col(0.20, 0.03, 0.04), gum * 0.9 *", "col(0.52, 0.04, 0.05), gum * 0.95 *"),
    ("base = np.tile(col(0.46, 0.40, 0.30), (len(x), 1))\n    c = mix(base, col(0.30, 0.26, 0.20), S(0.4, 0.8, n1) * 0.8)\n    c = mix(c, col(0.58, 0.52, 0.38), S(0.55, 0.85, n2) * 0.4)",
     "base = np.tile(col(0.36, 0.34, 0.29), (len(x), 1))\n    c = mix(base, col(0.22, 0.20, 0.17), S(0.4, 0.8, n1) * 0.8)\n    c = mix(c, col(0.47, 0.45, 0.36), S(0.55, 0.85, n2) * 0.3)"),
    ("c = mix(c, col(0.12, 0.09, 0.07), S(0.62, 0.78, noise(P, 14, 3, 103)) * 0.85)",
     "c = mix(c, col(0.09, 0.07, 0.05), S(0.55, 0.72, noise(P, 14, 3, 103)) * 0.9)\n"
     "    c = mix(c, col(0.08, 0.06, 0.04), S(0.58, 0.78, noise(P * np.array([1.0, 1.0, 0.12]), 38, 3, 130)) * 0.75)      # long vertical drip stains\n"
     "    c = mix(c, col(0.30, 0.05, 0.04), S(0.80, 0.88, noise(P, 55, 2, 131)) * 0.8)                                      # old blood spots"),
    ("mud = mix(np.tile(col(0.24, 0.16, 0.10), (len(x), 1)), col(0.44, 0.34, 0.23), S(0.45, 0.8, noise(P, 90, 3, 106)))",
     "mud = mix(np.tile(col(0.14, 0.10, 0.07), (len(x), 1)), col(0.30, 0.23, 0.15), S(0.45, 0.8, noise(P, 90, 3, 106)))"),
    ("hem = S(0.95, 0.35, z + 0.18 * (noise(P, 18, 3, 105) - 0.5))", "hem = S(1.05, 0.45, z + 0.18 * (noise(P, 18, 3, 105) - 0.5))"),
])
print("patch c ok")
