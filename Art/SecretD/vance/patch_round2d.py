"""Round-2 follow-up d: soften the receding chin and the nasolabial pinch, bury the eyes a little deeper."""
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
    ("ks = [(1.598, 0.80), (1.64, 0.86), (1.69, 0.93), (1.72, 0.98), (1.76, 1.0)]",
     "ks = [(1.598, 0.90), (1.64, 0.94), (1.69, 0.97), (1.72, 1.0), (1.76, 1.0)]"),
    ('("mouthslit", 0.0, 1.652, 0.034, 0.015, -0.034)', '("mouthslit", 0.0, 1.652, 0.032, 0.013, -0.026)'),
    ('("cheekhollow", 0.054, 1.672, 0.027, 0.032, -0.044)', '("cheekhollow", 0.056, 1.676, 0.024, 0.030, -0.036)'),
    ('("chin", 0.0, 1.612, 0.016, 0.012, 0.012)', '("chin", 0.0, 1.612, 0.016, 0.012, 0.006)'),
    ('("underlip", 0.0, 1.627, 0.024, 0.006, -0.007)', '("underlip", 0.0, 1.626, 0.024, 0.007, -0.010)'),
])
patch("build_vance.py", [("cy = ys + 0.0055 ", "cy = ys + 0.0085 ")])
print("patch d ok")
