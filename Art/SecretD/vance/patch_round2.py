"""One-off patch applying the round-2 art changes to build_vance.py and vance_common.py (kept for the record)."""
import re, os
D = os.path.dirname(os.path.abspath(__file__))


def patch(path, pairs):
    s = open(os.path.join(D, path), encoding="utf-8").read()
    for old, new in pairs:
        assert old in s, (path, old[:70])
        s = s.replace(old, new, 1)
    open(os.path.join(D, path), "w", encoding="utf-8").write(s)


# ---------------- vance_common ----------------
c = open(os.path.join(D, "vance_common.py"), encoding="utf-8").read()
a = c.index("FACE_SCULPT = [")
b = c.index("EYE_CENTER = ")
new_sculpt = '''FACE_SCULPT = [
    ("eyesock", 0.044, 1.768, 0.022, 0.016, -0.024),
    ("browridge", 0.044, 1.800, 0.030, 0.007, 0.010),
    ("temple", 0.100, 1.790, 0.022, 0.035, -0.016),
    ("cheekhollow", 0.058, 1.683, 0.026, 0.030, -0.030),
    ("cheekbone", 0.070, 1.722, 0.020, 0.009, 0.010),
    ("nosebridge", 0.0, 1.735, 0.0065, 0.030, 0.016),
    ("nosetip", 0.0, 1.702, 0.011, 0.010, 0.014),
    ("nostril", 0.0105, 1.692, 0.0045, 0.004, -0.009),
    ("nosewing", 0.017, 1.698, 0.005, 0.006, 0.004),
    ("philtrum", 0.0, 1.676, 0.006, 0.006, -0.003),
    ("mouthslit", 0.0, 1.652, 0.030, 0.011, -0.020),
    ("upperlip", 0.0, 1.668, 0.026, 0.004, 0.0045),
    ("lowerlip", 0.0, 1.636, 0.022, 0.004, 0.004),
    ("underlip", 0.0, 1.627, 0.024, 0.006, -0.007),
    ("chin", 0.0, 1.612, 0.016, 0.012, 0.009),
    ("jawhollow", 0.085, 1.645, 0.022, 0.020, -0.012),
]
HEAD_DZ = 0.04    # head, hair and lamp sit this much higher: the neck is built about 1.3x longer into the mesh
'''
c = c[:a] + new_sculpt + c[b:]
c = c.replace("EYE_R = 0.0215", "EYE_R = 0.0185")
open(os.path.join(D, "vance_common.py"), "w", encoding="utf-8").write(c)

# ---------------- build_vance ----------------
s = open(os.path.join(D, "build_vance.py"), encoding="utf-8").read()


def rep(old, new):
    global s
    assert old in s, old[:80]
    s = s.replace(old, new, 1)


# head resolution
rep("[math.radians(-70 + 140 * k / 24) for k in range(25)] +", "[math.radians(-70 + 140 * k / 40) for k in range(41)] +")
rep("[math.radians(70 + 220 * k / 12 - 360) if (70 + 220 * k / 12) >= 180 - 1e-9 else math.radians(70 + 220 * k / 12) for k in range(1, 12)]))",
    "[math.radians(70 + 220 * k / 14 - 360) if (70 + 220 * k / 14) >= 180 - 1e-9 else math.radians(70 + 220 * k / 14) for k in range(1, 14)]))")
rep("HEAD_Z = ([1.598, 1.607, 1.616] + [round(1.624 + 0.008 * k, 4) for k in range(0, 28)] +",
    "HEAD_Z = ([1.598, 1.607, 1.616] + [round(1.622 + 0.006 * k, 4) for k in range(0, 39)] +")
# gaunt skull silhouette: narrow jaw, slightly narrower overall
rep("    a *= 1.0 - 0.10 * (1 - smoothstep(1.615, 1.70, z)) if z < 1.70 else 1.0\n",
    "    a *= 0.96 * (1.0 - 0.24 * (1 - smoothstep(1.62, 1.73, z)) if z < 1.73 else 1.0)\n")
# neck: longer, thinner, tendons and Adam's apple
rep('''neck_z = [1.50, 1.54, 1.58, 1.62, 1.665]
nc = [Vector((0, 0.002 + 0.01 * (1 - smoothstep(1.5, 1.66, z)), z)) for z in neck_z]
tube(BB, "neck", nc, [0.047, 0.043, 0.040, 0.041, 0.043], [0.048, 0.044, 0.041, 0.042, 0.045], Y,
     thetas=[2 * math.pi * j / 12 for j in range(12)], cap0=None, cap1=None, tag="neck", n_exp=2.2)
''', '''neck_z = [1.50, 1.54, 1.58, 1.62, 1.66, 1.70]
nc = [Vector((0, 0.002 + 0.01 * (1 - smoothstep(1.5, 1.66, z)) - 0.012 * smoothstep(1.6, 1.7, z), z)) for z in neck_z]
neck_grid = tube(BB, "neck", nc, [0.045, 0.039, 0.035, 0.033, 0.034, 0.036], [0.046, 0.040, 0.036, 0.034, 0.035, 0.037], Y,
                 thetas=[2 * math.pi * j / 16 for j in range(16)], cap0=None, cap1=None, tag="neck", n_exp=2.2)
for row in neck_grid:
    for vi in row:
        p = BB.v[vi]
        cyn = 0.002 + 0.01 * (1 - smoothstep(1.5, 1.66, p.z)) - 0.012 * smoothstep(1.6, 1.7, p.z)
        if p.y < cyn + 0.012:
            d = 0.0105 * math.exp(-((p.x / 0.009) ** 2 + ((p.z - 1.598) / 0.013) ** 2))           # Adam's apple
            xt = 0.012 + 0.020 * (p.z - 1.50) / 0.18
            for sg in (1, -1):
                d += 0.0065 * math.exp(-((p.x - sg * xt) / 0.0065) ** 2) * smoothstep(1.50, 1.54, p.z) * smoothstep(1.69, 1.64, p.z)
            d -= 0.004 * math.exp(-((p.x / 0.008) ** 2)) * smoothstep(1.52, 1.56, p.z) * smoothstep(1.60, 1.58, p.z) * 0   # keep notch simple
            n = Vector((p.x / 0.045 ** 2, p.y - cyn, 0)).normalized()
            BB.v[vi] = p + n * d
# ears
for sx_, sd_ in ((1, "L"), (-1, "R")):
    ex_ = [0.109, 0.119, 0.128, 0.135, 0.140]
    ey_ = head_dims(1.735)[1] + 0.008
    ec = [Vector((sx_ * x, ey_, 1.737)) for x in ex_]
    tube(BB, "ear" + sd_, ec, [0.011, 0.019, 0.017, 0.012, 0.006], [0.020, 0.032, 0.030, 0.022, 0.012], Z,
         thetas=[2 * math.pi * j / 10 for j in range(10)], cap0="flat", cap1="dome", tag="head", n_exp=2.4)
''')
# arms thinner, fingers longer with long nails
rep("        a.append(ay)\n        b.append(bz)\n    tube(BB, \"arm\"", "        a.append(ay * 0.88)\n        b.append(bz * 0.90)\n    tube(BB, \"arm\"")
rep("    f_tip = [0.802, 0.812, 0.800, 0.778]\n    f_r = [0.0068, 0.0070, 0.0064, 0.0054]",
    "    f_tip = [0.834, 0.847, 0.832, 0.806]\n    f_r = [0.0058, 0.0060, 0.0055, 0.0046]")
rep("        xs_f = [0.700, 0.716, 0.731, 0.746, 0.760, 0.774, f_tip[k] - 0.004]\n        rs = [1.0, 1.18, 0.88, 1.12, 0.82, 1.0, 0.72]    # knuckle swellings",
    "        xs_f = [0.700, 0.718, 0.738, 0.756, 0.774, 0.794, f_tip[k] - 0.004, f_tip[k] + 0.010]\n        rs = [1.0, 1.22, 0.84, 1.16, 0.80, 1.05, 0.70, 0.56]    # knuckle swellings, then the long nail")
rep("            fa.append(f_r[k] * rr)\n            fb.append(f_r[k] * rr * 0.9)",
    "            fa.append(f_r[k] * rr)\n            fb.append(f_r[k] * rr * (0.9 if rr > 0.6 else 0.40))")
# feet with toes
rep('''    ys = [0.072, 0.062, 0.045, 0.025, 0.005, -0.015, -0.035, -0.055, -0.075, -0.095, -0.115, -0.135]
    hh = [0.040, 0.062, 0.070, 0.070, 0.066, 0.056, 0.047, 0.040, 0.034, 0.028, 0.022, 0.014]
    ww = [0.020, 0.028, 0.031, 0.031, 0.030, 0.029, 0.030, 0.031, 0.032, 0.032, 0.029, 0.018]''',
    '''    ys = [0.072, 0.062, 0.045, 0.025, 0.005, -0.015, -0.035, -0.055, -0.075, -0.092]
    hh = [0.040, 0.062, 0.068, 0.068, 0.062, 0.052, 0.044, 0.036, 0.028, 0.020]
    ww = [0.020, 0.027, 0.029, 0.029, 0.028, 0.027, 0.028, 0.029, 0.030, 0.029]''')
rep('''    tube(BB, "foot" + side, fc, fa, fb, Z, thetas=[2 * math.pi * j / 10 for j in range(10)], cap0="dome", cap1="dome",
         tag="foot" + side, n_exp=2.6, dome=0.5)
''', '''    tube(BB, "foot" + side, fc, fa, fb, Z, thetas=[2 * math.pi * j / 10 for j in range(10)], cap0="dome", cap1="flat",
         tag="foot" + side, n_exp=2.6, dome=0.5)
    # five toes, big toe on the inner side
    offs = [-0.0215, -0.0105, 0.0, 0.0095, 0.0175]
    trad = [0.0095, 0.0072, 0.0065, 0.0058, 0.0050]
    tend = [-0.152, -0.143, -0.136, -0.128, -0.117]
    for t_ in range(5):
        x_ = sx * (0.1215 + offs[t_])
        r_ = trad[t_]
        tcs = [Vector((x_, y_, 0.0015 + r_ * 0.8 + 0.004 * (1 - (-0.082 - y_) / 0.07))) for y_ in
               (-0.080, -0.080 + (tend[t_] + 0.080) * 0.45, -0.080 + (tend[t_] + 0.080) * 0.8, tend[t_])]
        tube(BB, "toe%s%d" % (side, t_), tcs, [r_, r_ * 1.05, r_ * 0.95, r_ * 0.78], [r_ * 0.80, r_ * 0.84, r_ * 0.76, r_ * 0.62], Z,
             thetas=[2 * math.pi * j / 6 for j in range(6)], cap0=None, cap1="dome", tag="foot" + side, n_exp=2.0, dome=0.7)
''')
# eyes deeper
rep("    cy = ys + 0.0075                       # centre sits behind the socket surface, the cap shows through",
    "    cy = ys + 0.0115                       # centre sits deep behind the socket surface, the cap shows through")
# teeth: few, long, crooked, pointed
a_ = s.index("mouth_z = 1.652")
b_ = s.index("for ti, (x, ys_, zc, w, h, dep, tilt, row) in enumerate(TEETH):")
s = s[:a_] + '''mouth_z = 1.652
TEETH = []
up_x = [-0.024, -0.016, -0.006, 0.003, 0.012, 0.021]
up_skip = {1, 4}
lo_x = [-0.019, -0.010, 0.001, 0.011, 0.019]
lo_skip = {1, 3}
for row, xs_, skip in (("up", up_x, up_skip), ("lo", lo_x, lo_skip)):
    for i, x in enumerate(xs_):
        if i in skip:
            continue
        w = 0.0050 + 0.0020 * rng.random()
        h = (0.013 if row == "up" else 0.011) * (0.7 + 0.9 * rng.random())
        anchor = mouth_z + 0.0085 if row == "up" else mouth_z - 0.0085
        zc = anchor - h / 2 if row == "up" else anchor + h / 2
        tilt = (rng.random() - 0.5) * 0.9
        y_s = head_surface_y(x, zc) + 0.0030
        depth = 0.0050
        TEETH.append((x, y_s, zc, w, h, depth, tilt, row))
''' + s[b_:]
rep("                px_ = x + dx + tilt * dz\n", "                tip_ = (dz < 0) if row == \"up\" else (dz > 0)\n                px_ = x + dx * (0.45 if tip_ else 1.0) + tilt * dz\n")
# robe + hair replaced
a_ = s.index("RB = Builder()")
b_ = s.index("# ---------------------------------------------------------------------------------------------\n# LAMP:")
s = s[:a_] + open(os.path.join(D, "robe_hair_r2.txt"), encoding="utf-8").read() + s[b_:]
# shift head things up (longer neck) before UV packing
rep("# ---- UV atlas packing", '''# ---- lift head, ears, eyes, teeth, hair and lamp by HEAD_DZ (the neck is longer in the mesh) ----
for i, t in enumerate(BB.tag):
    if t in ("head", "teeth") or (isinstance(t, str) and t.startswith("eye")):
        BB.v[i] = BB.v[i] + Vector((0, 0, HEAD_DZ))
for Bd_ in (HB, LB):
    for i in range(len(Bd_.v)):
        Bd_.v[i] = Bd_.v[i] + Vector((0, 0, HEAD_DZ))
for k_, v_ in list(EYE_PART.items()):
    EYE_PART[k_] = (v_[0], v_[1], v_[2] + HEAD_DZ, v_[3])

# ---- UV atlas packing''')
open(os.path.join(D, "build_vance.py"), "w", encoding="utf-8").write(s)
print("patched")
