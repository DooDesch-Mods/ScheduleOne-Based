"""Checks that no ceiling lamp of a Motel Room part hangs on a seam: under each lamp's footprint the ceiling must be one
surface. A ceiling surface is a drawn renderer whose underside lies within --band of the lamp's top; a seam is an edge
of such a surface that runs through the footprint, or two surfaces meeting there. Also fails when a lamp's footprint
reaches a breakthrough part (header, post, trim).

    python -I lamp-seams.py --slot mptest --under based_motel_backroom [--band 0.08]

Prints one PASS or FAIL line per lamp and exits 0 only when every lamp passes."""
import argparse
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
S1 = os.path.normpath(os.path.join(HERE, "..", "..", "Workspace", "tools", "bridge", "s1.py"))
if not os.path.exists(S1):
    S1 = "F:/Projects/Mods/Schedule1/Workspace/tools/bridge/s1.py"
BREAKTHROUGH = ("header", "breakthrough", "bt-post", "trim")


def find(slot, name, rect):
    proc = subprocess.run([sys.executable, S1, "--slot", slot, "find", *([name] if name else []), "--kind", "renderer",
                           "--active-only", "--rect", *["%.3f" % v for v in rect], "-n", "500", "--sort", "none"],
                          capture_output=True, text=True, encoding="utf-8", errors="replace")
    out = proc.stdout
    try:
        data = json.loads(out[out.index("{"):])
    except ValueError:
        print("FAIL find %s: exit %d %s" % (name, proc.returncode, (out + proc.stderr)[-300:]), flush=True)
        return None
    return [o for o in data.get("objects", []) if isinstance(o, dict) and o.get("enabled", True)]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--under", required=True, help="path part of the site's world state, e.g. based_motel_backroom")
    ap.add_argument("--rect", nargs=4, type=float, default=[-81.5, 81.0, -73.5, 87.5])
    ap.add_argument("--band", type=float, default=0.08)
    args = ap.parse_args()

    lamps = find(args.slot, "Round Ceiling Light", args.rect)
    if lamps is None:
        sys.exit(1)
    # One renderer per lamp body: the lamp's own shade, not its child light gizmos.
    lamps = [o for o in lamps if args.under in o["path"]]
    if not lamps:
        print("FAIL lamps: no drawn 'Round Ceiling Light' under %s in rect %s" % (args.under, args.rect), flush=True)
        sys.exit(1)
    # Renderers of one lamp (shade, bulb) lie within 0.6 m of each other; copies of one lamp may share a name.
    bodies = {}
    for o in lamps:
        mn, mx = o["bounds"]["min"], o["bounds"]["max"]
        c = o["bounds"]["center"]
        root = next((k for k, (bmn, bmx) in bodies.items()
                     if abs((bmn[0] + bmx[0]) / 2 - c[0]) < .6 and abs((bmn[2] + bmx[2]) / 2 - c[2]) < .6), None)
        if root is None:
            root = "%s @%.2f,%.2f" % (o["path"].split("/Round Ceiling Light")[0].split("/")[-2:][0], c[0], c[2])
            bodies[root] = [list(mn), list(mx)]
        b = bodies[root]
        for i in range(3):
            b[0][i] = min(b[0][i], mn[i])
            b[1][i] = max(b[1][i], mx[i])
    bad = 0
    for root, (mn, mx) in sorted(bodies.items()):
        top = mx[1]
        near = find(args.slot, "", [mn[0] - .5, mn[2] - .5, mx[0] + .5, mx[2] + .5]) or []
        ceilings, seams, parts = [], [], []
        for o in near:
            if "Round Ceiling Light" in o["path"]:
                continue
            omn, omx = o["bounds"]["min"], o["bounds"]["max"]
            overlaps = omn[0] < mx[0] and omx[0] > mn[0] and omn[2] < mx[2] and omx[2] > mn[2]
            if not overlaps:
                continue
            low = o["path"].lower()
            if any(k in low for k in BREAKTHROUGH) and omn[1] < top + .05:
                parts.append(o["path"])
            if abs(omn[1] - top) <= args.band:
                ceilings.append(o)
                for axis, lo, hi in ((0, mn[0], mx[0]), (2, mn[2], mx[2])):
                    for edge in (omn[axis], omx[axis]):
                        if lo < edge < hi:
                            seams.append("%s edge %s=%.3f" % (o["path"].split("/")[-1], "xz"[axis // 2], edge))
        where = "lamp %s at x %.2f..%.2f z %.2f..%.2f, top %.3f" % (root.split("/")[-1], mn[0], mx[0], mn[2], mx[2], top)
        if not ceilings:
            print("FAIL %s: no ceiling surface within %.2f m above it" % (where, args.band), flush=True)
            bad += 1
        elif seams or parts:
            print("FAIL %s: seam %s; breakthrough parts %s" % (where, seams or "none", parts or "none"), flush=True)
            bad += 1
        else:
            print("PASS %s: under %d ceiling surface(s) (%s) with no edge across it, no breakthrough part" % (
                where, len(ceilings), ", ".join(sorted({c["path"].split("/")[-1] for c in ceilings}))), flush=True)
    sys.exit(1 if bad else 0)


if __name__ == "__main__":
    main()
