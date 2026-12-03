"""Round 3: undershirt up to a round neck under the Adam's apple (no scoop), shorts down to mid-thigh, wall gap +0.045."""
import os
D = os.path.dirname(os.path.abspath(__file__))


def patch(name, pairs):
    p = os.path.join(D, name)
    s = open(p, encoding="utf-8").read()
    for a, b in pairs:
        assert a in s, (name, a[:80])
        s = s.replace(a, b, 1)
    open(p, "w", encoding="utf-8").write(s)


patch("build_vance.py", [
    ("sz = [0.93, 0.98, 1.04, 1.10, 1.17, 1.24, 1.31, 1.38, 1.44, 1.49, 1.525]",
     "sz = [0.93, 0.98, 1.04, 1.10, 1.17, 1.24, 1.31, 1.38, 1.44, 1.49, 1.525, 1.552]"),
    ("N_S = 24\ns_thetas",
     "# funnel closing round the neck: the rim is a smooth ring just under the Adam's apple (z 1.598)\n"
     "for z_, a_, b_, cy_ in ((1.566, 0.071, 0.061, 0.0015), (1.576, 0.052, 0.050, 0.005), (1.584, 0.043, 0.043, 0.0075)):\n"
     "    sc_.append(Vector((0, cy_, z_)))\n    sa.append(a_)\n    sb_.append(b_)\n"
     "N_S = 24\ns_thetas"),
    ("    if c.z > 1.435 and abs(c.x) < 0.052 and c.y < cyz:", "    if False:"),
    ("    if c.z > 1.48 and abs(c.x) < 0.052 and c.y >= cyz:", "    if False:"),
    ("            lr = max(interp_table(LEG_REF, max(c.z, 0.07))[:2]) * 0.8 + 0.012",
     "            lr = min(interp_table(LEG_REF, max(c.z, 0.07))[0] * 0.80, interp_table(LEG_REF, max(c.z, 0.07))[1] * 0.78) + 0.004"),
    ("# apply deletion\nnf, nu, np_, ns = [], [], [], []\nfor fi in range(len(SB.f)):",
     "# shorts legs down to mid-thigh so no thigh skin shows between the robe flaps\n"
     "for sx_ in (1, -1):\n"
     "    cs_, as_, bs_ = [], [], []\n"
     "    for z_ in (0.90, 0.84, 0.78, 0.72, 0.66, 0.62):\n"
     "        ax0, by0, cy0 = interp_table(LEG_REF, z_)\n"
     "        as_.append(ax0 * 0.80 + 0.010)\n        bs_.append(by0 * 0.78 + 0.010)\n"
     "        cs_.append(Vector((sx_ * leg_cx(z_), cy0, z_)))\n"
     "    n0_ = len(SB.f)\n"
     "    tube(SB, \"shorts\" + (\"L\" if sx_ > 0 else \"R\"), cs_, as_, bs_, Y, thetas=[2 * math.pi * j / 12 for j in range(12)], cap0=None, cap1=None,\n"
     "         tag=\"briefs\", n_exp=2.2)\n"
     "    keep.extend([True] * (len(SB.f) - n0_))\n"
     "# apply deletion\nnf, nu, np_, ns = [], [], [], []\nfor fi in range(len(SB.f)):"),
])
patch("vance_textures.py", [
    ('brief = pname == "briefs"', 'brief = np.isin(pname, ["briefs", "shortsL", "shortsR"])'),
])
patch("vance_anim.py", [
    ("gap = 0.155 + 0.008", "gap = 0.200 + 0.008"),
])
print("patch round3 ok")
