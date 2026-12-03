"""
Static check of the build plans (the sketch on the clipboard) in every site file: PASS or FAIL per plan.

    python Based/Tests/plan-geometry.py                       # all Content/**/*.cs with a `Plan = new PlanRoom[]`
    python Based/Tests/plan-geometry.py Content/MotelRoom/MotelSite.cs

Two rules, both from the motel room's plan, where the old room used the outer face of a wall and the annex the inner
one, and the sketch drew a 2 px step and a stub wall:
  jog      two rooms' parallel edges that overlap along their length differ by 0 < d < 0.2 m (less than a drawn wall);
           such a difference is a data error, either the same face or a whole wall apart
  opening  every opening lies on the edge of a room (its centre line within 0.1 m of that edge)
"""
import glob
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
ROOM = re.compile(r"new\(PlanRoomKind\.(\w+),\s*(-?[\d.]+)f,\s*(-?[\d.]+)f,\s*(-?[\d.]+)f,\s*(-?[\d.]+)f(?:,\s*\"([^\"]*)\")?\)")
JOG, ON_EDGE = 0.2, 0.1


def plans(path):
    text = open(path, encoding="utf-8").read()
    for m in re.finditer(r"Plan = new PlanRoom\[\]\s*\{(.*?)\}", text, re.S):
        line = text.count("\n", 0, m.start()) + 1
        rooms = [(k, float(a), float(b), float(c), float(d), n or k, text.count("\n", 0, m.start(1) + r.start()) + 1)
                 for r in ROOM.finditer(m.group(1)) for k, a, b, c, d, n in [r.groups()]]
        yield line, rooms


def overlap(a0, a1, b0, b1):
    return min(a1, b1) - max(a0, b0) > 1e-3


def check(rooms):
    bad = []
    solids = [r for r in rooms if r[0] != "Opening"]
    for i, a in enumerate(solids):
        for b in solids[i + 1:]:
            # x edges (west/east) compared where the rooms overlap in z, and z edges where they overlap in x
            for axis, (e0, e1), (s0, s1) in (("x", (1, 3), (2, 4)), ("z", (2, 4), (1, 3))):
                for e in (e0, e1):
                    for f in (e0, e1):
                        d = abs(a[e] - b[f])
                        near = overlap(a[s0] - .05, a[s1] + .05, b[s0] - .05, b[s1] + .05)
                        if 1e-4 < d < JOG and near:
                            bad.append("jog %.3f m in %s between '%s' (line %d) %g and '%s' (line %d) %g"
                                       % (d, axis, a[5], a[6], a[e], b[5], b[6], b[f]))
    for o in (r for r in rooms if r[0] == "Opening"):
        cx, cz = (o[1] + o[3]) / 2, (o[2] + o[4]) / 2
        thin_x = abs(o[3] - o[1]) < abs(o[4] - o[2])  # an opening in a wall that runs along z
        hits = [s for s in solids if (thin_x and any(abs(cx - s[e]) <= ON_EDGE for e in (1, 3)) and s[2] - .01 <= cz <= s[4] + .01)
                or (not thin_x and any(abs(cz - s[e]) <= ON_EDGE for e in (2, 4)) and s[1] - .01 <= cx <= s[3] + .01)]
        if not hits:
            bad.append("opening at line %d (%g, %g) lies on no room edge" % (o[6], cx, cz))
    return bad


def main():
    files = sys.argv[1:] or glob.glob(os.path.join(ROOT, "Content", "**", "*.cs"), recursive=True)
    failed = total = 0
    for path in files:
        for line, rooms in plans(path):
            total += 1
            bad = check(rooms)
            shown = path if os.path.splitdrive(os.path.abspath(path))[0] != os.path.splitdrive(ROOT)[0] else os.path.relpath(path, ROOT)
            name = "%s:%d" % (shown.replace("\\", "/"), line)
            if bad:
                failed += 1
                print("FAIL %s %d rooms: %s" % (name, len(rooms), " | ".join(bad)))
            else:
                print("PASS %s %d rooms" % (name, len(rooms)))
    if not total:
        print("FAIL no plans found in %d files" % len(files))
        return 1
    print("%d plans, %d failed" % (total, failed))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
