"""Checks that the parts under and beside the brick bands of the Motel Room's annex and back room stand in the band's
plane, measured on the drawn triangles to half a millimetre (Content/MotelRoom/MotelAnnex.cs UnitCopies,
MotelBackRoom.cs Shell). The bridge reports renderer bounds in centimetres, too coarse for a step the player sees
at the wall's foot, so this sweeps 0.5 mm slabs with `baseddiag tris` and takes the slab where a part draws the most
area as its face.

- Annex: plinth-unit/plinth-end stand 1 to 3.5 mm behind the band's face (2 mm by design, so they never share its
  plane) on the west, south and east-end walls.
- Back room: sill-west/-south/-north and the corner posts brick-corner-sw/-nw stand in the band's plane (0.75 mm), and
  each post's top meets the bands' top ledge (1.5 mm, 2 mm y-slabs).

The site must stand in a stage with walls (annex-walls or complete; backroom-walls or complete). Prints PASS/FAIL per
face; exit 1 on any FAIL.

    python _wt-Based-<topic>/Tests/motel-band-flush.py --slot mptest [--part annex|backroom|all]
"""
import argparse
import os
import re
import subprocess
import sys

S1 = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "Workspace", "tools", "bridge", "s1.py"))
SLAB = .0005
SPAN = .0045
LINE = re.compile(r"tris: FAIL (.*) \[mesh\]: (\d+) triangles, (\d+) cm")

# id, part, axis, outward sign, expected band plane, box over the other two axes (y0, y1, a0, a1), parts, offset range
# (part plane minus band plane, inward positive, metres).
FACES = [
    ("annex-west", "annex", "x", -1, -74.3058, (-.9, .8, 75.0, 80.5), ("plinth-unit", "plinth-end"), (.001, .0035)),
    ("annex-south", "annex", "z", -1, 74.9033, (-.9, .8, -74.1, -67.9), ("plinth-end",), (.001, .0035)),
    ("annex-east-end", "annex", "x", 1, -67.7035, (-.9, .8, 74.95, 75.5), ("plinth-end",), (.001, .0035)),
    ("backroom-west", "backroom", "x", -1, -81.1657, (-.11, .80, 81.16, 87.16), ("sill-west", "brick-corner-sw", "brick-corner-nw"), (-.00075, .00075)),
    ("backroom-south", "backroom", "z", -1, 81.2243, (-.11, .80, -81.16, -74.4), ("sill-south", "brick-corner-sw"), (-.00075, .00075)),
    ("backroom-north", "backroom", "z", 1, 87.0957, (-.11, .80, -81.16, -74.4), ("sill-north", "brick-corner-nw"), (-.00075, .00075)),
]


# Back room corner posts: their top must meet the bands' flat top ledge (1.5 mm), not stand above it as a stub.
# id, band box beside the corner (x0, x1, z0, z1), post box on its outer face (x0, x1, z0, z1), post name.
TOPS = [
    ("backroom-sw-top", (-81.175, -81.155, 81.5, 82.0), (-81.175, -81.155, 81.23, 81.29), "brick-corner-sw"),
    ("backroom-nw-top", (-81.175, -81.155, 86.3, 86.8), (-81.175, -81.155, 87.03, 87.09), "brick-corner-nw"),
]
TOP_FROM, TOP_TO, TOP_STEP, TOP_TOL = .68, .86, .002, .0015


def top_of(slot, box, keep):
    """Upper end of the highest y-slab in which a path that passes keep draws triangles, or None."""
    x0, x1, z0, z1 = box
    top, y = None, TOP_FROM
    while y < TOP_TO - 1e-7:
        if any(keep(p) for p in tris(slot, (x0, y, z0, x1, y + TOP_STEP, z1))):
            top = y + TOP_STEP
        y += TOP_STEP
    return top


def tris(slot, box):
    cmd = "baseddiag tris %s" % " ".join("%.4f" % v for v in box)
    p = subprocess.run([sys.executable, S1, "--slot", slot, "run", cmd], capture_output=True, text=True, encoding="utf-8",
                       errors="replace")
    areas = {}
    for line in (p.stdout + p.stderr).splitlines():
        m = LINE.search(line)
        if m and " of " not in line:
            areas[m.group(1)] = areas.get(m.group(1), 0) + int(m.group(3))
    if p.returncode != 0 and not areas:
        print("      tris exit %d: %s" % (p.returncode, (p.stdout + p.stderr).strip()[-200:]), flush=True)
    return areas


def sweep(slot, axis, plane, other):
    """Area per slab centre, split into band (not a Based panel) and each panel name."""
    y0, y1, a0, a1 = other
    slabs = []
    v = plane - SPAN
    while v < plane + SPAN - 1e-7:
        if axis == "x":
            box = (v, y0, a0, v + SLAB, y1, a1)
        else:
            box = (a0, y0, v, a1, y1, v + SLAB)
        slabs.append((v + SLAB / 2, tris(slot, box)))
        v += SLAB
    return slabs


def face_of(slabs, keep):
    best, at = 0, None
    for centre, areas in slabs:
        area = sum(a for path, a in areas.items() if keep(path))
        if area > best:
            best, at = area, centre
    return at, best


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", default="mptest")
    parser.add_argument("--part", choices=("annex", "backroom", "all"), default="all")
    args = parser.parse_args()
    passed = failed = 0
    for fid, part, axis, outward, plane, other, panels, (lo, hi) in FACES:
        if args.part not in ("all", part):
            continue
        slabs = sweep(args.slot, axis, plane, other)
        band, band_area = face_of(slabs, lambda p: "Panel." not in p)
        if band is None:
            print("FAIL  %s-band  - no band triangles within %.1f mm of %.4f (is the %s in a stage with walls?)" % (
                fid, SPAN * 1000, plane, "annex" if part == "annex" else "back room"), flush=True)
            failed += 1
            continue
        for panel in panels:
            at, area = face_of(slabs, lambda p, n=panel: ("Panel." + n) in p)
            if at is None:
                print("FAIL  %s/%s  - no face within %.1f mm of the band at %.4f" % (fid, panel, SPAN * 1000, band), flush=True)
                failed += 1
                continue
            inward = (band - at) * outward
            ok = lo - 1e-6 <= inward <= hi + 1e-6
            print("%s  %s/%s  - band %s %.4f (%d cm2), part %.4f (%d cm2), %.1f mm %s, allowed %.2f..%.2f mm" % (
                "PASS" if ok else "FAIL", fid, panel, axis, band, band_area, at, area, abs(inward) * 1000,
                "behind" if inward >= 0 else "in front", lo * 1000, hi * 1000), flush=True)
            passed, failed = passed + ok, failed + (not ok)
    for tid, band_box, post_box, post in TOPS if args.part in ("all", "backroom") else []:
        band_top = top_of(args.slot, band_box, lambda p: "Panel." not in p)
        post_top = top_of(args.slot, post_box, lambda p, n=post: ("Panel." + n) in p)
        if band_top is None or post_top is None:
            print("FAIL  %s  - no triangles between y %.2f and %.2f (band %s, %s %s)" % (
                tid, TOP_FROM, TOP_TO, band_top, post, post_top), flush=True)
            failed += 1
            continue
        ok = abs(post_top - band_top) <= TOP_TOL + 1e-6
        print("%s  %s  - band top y %.3f, %s top y %.3f, %.1f mm %s, allowed %.1f mm" % (
            "PASS" if ok else "FAIL", tid, band_top, post, post_top, abs(post_top - band_top) * 1000,
            "above" if post_top >= band_top else "below", TOP_TOL * 1000), flush=True)
        passed, failed = passed + ok, failed + (not ok)
    print("===== %d PASS, %d FAIL" % (passed, failed), flush=True)
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
