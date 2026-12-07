"""Round 3 follow-up: the briefs reach down over the crotch so no pelvis skin shows between the shorts legs."""
import os
p = os.path.join(os.path.dirname(os.path.abspath(__file__)), "build_vance.py")
s = open(p, encoding="utf-8").read()
a = "bz = [0.995, 0.965, 0.93, 0.895, 0.86, 0.83, 0.805]"
assert a in s
s = s.replace(a, "bz = [0.995, 0.965, 0.93, 0.895, 0.86, 0.83, 0.805, 0.788, 0.774]", 1)
open(p, "w", encoding="utf-8").write(s)
print("patch round3b ok")
