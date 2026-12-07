"""Round-2 follow-up e: larger visible eyes (the pupil reads), duller shirt and briefs."""
import os
D = os.path.dirname(os.path.abspath(__file__))


def patch(name, pairs):
    p = os.path.join(D, name)
    s = open(p, encoding="utf-8").read()
    for a, b in pairs:
        assert a in s, (name, a[:80])
        s = s.replace(a, b, 1)
    open(p, "w", encoding="utf-8").write(s)


patch("vance_common.py", [("EYE_R = 0.0185", "EYE_R = 0.0225")])
patch("build_vance.py", [("cy = ys + 0.0085 ", "cy = ys + 0.0075 ")])
patch("vance_textures.py", [
    ("c = np.tile(col(0.74, 0.70, 0.54), (len(x), 1))", "c = np.tile(col(0.56, 0.54, 0.44), (len(x), 1))"),
    ("bc = np.tile(col(0.78, 0.68, 0.26), (len(x), 1))", "bc = np.tile(col(0.52, 0.46, 0.24), (len(x), 1))"),
])
print("patch e ok")
