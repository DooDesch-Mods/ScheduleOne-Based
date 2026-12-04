"""Round-2 texture follow-up: narrower eye rims, greyer skin, sores off the mouth corners, darker gums."""
import os
D = os.path.dirname(os.path.abspath(__file__))
p = os.path.join(D, "vance_textures.py")
s = open(p, encoding="utf-8").read()
for a, b in [
    ("base = col(0.58, 0.64, 0.52)", "base = col(0.55, 0.60, 0.53)"),
    ("S(0.55, 0.85, n2) * 0.45)\n    c = mix(c, col(0.40, 0.48, 0.50)", "S(0.55, 0.85, n2) * 0.22)\n    c = mix(c, col(0.40, 0.48, 0.50)"),
    ("rim = S(0.030, 0.024, dr) * S(0.0125, 0.0175, dr) * (0.65 + 0.35 * noise(P, 300, 2, 17))",
     "rim = S(0.0215, 0.0155, dr) * S(0.0100, 0.0135, dr) * (0.25 + 0.75 * noise(P, 260, 3, 17)) * (0.45 + 0.55 * (z < 1.768))"),
    ("rim * 0.85), c)", "rim * 0.75), c)"),
    ("((0.036, 1.650), 0.0125), ((-0.039, 1.656), 0.0065)", "((0.062, 1.628), 0.0105), ((-0.052, 1.612), 0.0060)"),
    ("col(0.42, 0.04, 0.05), gum * 0.9 *", "col(0.20, 0.03, 0.04), gum * 0.9 *"),
]:
    assert a in s, a
    s = s.replace(a, b, 1)
open(p, "w", encoding="utf-8").write(s)
print("tex patch b ok")
