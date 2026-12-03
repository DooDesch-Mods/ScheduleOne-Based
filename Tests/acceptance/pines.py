"""Checks whether the pines on a Motel Room lot are drawn: four on the annex lot, one at the site table, two on the
back-room lot.

The game draws map trees from instancing source objects named InstanceWorldObject, which are always inactive, so the
acceptance runner's find (active objects only) cannot see them. A removed tree keeps its source object with the
renderer switched off. This script reads every source object near each pine and reports one PASS or FAIL line per pine.
Exits 0 only when every pine matches the expectation.

    --lot annex|table|backroom   which lot's pines to read (default annex)
    --expect drawn|gone          drawn = the tree is rendered, gone = its renderer is switched off
                                 (standing is the old name of drawn)

Stages: the table pine is gone from the order day on; the annex pines are drawn until the annex is ordered and gone
from annex-clearing on; the back-room pines are drawn until the back room is ordered and gone from its first stage on.

    python -I Tests/acceptance/pines.py --slot mptest --lot annex --expect drawn
    python -I Tests/acceptance/pines.py --slot mptest --lot annex --expect gone
    python -I Tests/acceptance/pines.py --slot mptest --lot backroom --expect gone
"""
import argparse
import json
import os
import subprocess
import sys

PINES = {
    "annex": [(-75.36, 76.11), (-76.57, 79.18), (-68.39, 74.51), (-73.64, 73.36)],
    # The pine at the site table goes on the order day already, so it is gone in every stage.
    "table": [(-67.93, 70.55)],
    "backroom": [(-79.27, 83.40), (-77.46, 87.82)],
}
# The find rect spans all three lots; a pine is matched when a source object's bounds centre is this close in plan.
RECT = ("-82", "69", "-66", "90")
MATCH = .3
# The find call returns at most this many objects; more than that would hide a pine's source object.
LIMIT = 2000
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
S1 = os.path.join(ROOT, "Workspace", "tools", "bridge", "s1.py")


def find(slot):
    """The tree source objects in the lots' rect, or None after a FAIL line that says why they could not be read."""
    cmd = [sys.executable, "-I", S1, "--slot", slot, "find", "InstanceWorldObject", "--kind", "renderer",
           "--rect", *RECT, "--limit", str(LIMIT)]
    try:
        out = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=120)
    except (subprocess.TimeoutExpired, OSError) as error:
        print("FAIL pines find: s1.py did not run: %s" % error, flush=True)
        return None
    text = out.stdout
    start = text.find("{")
    if out.returncode != 0 or start < 0:
        print("FAIL pines find: exit %d, %s %s" % (out.returncode, text[:300].strip(), out.stderr[:300].strip()), flush=True)
        return None
    try:
        data = json.JSONDecoder().raw_decode(text[start:])[0]
    except ValueError as error:
        print("FAIL pines find: unreadable JSON (%s): %s" % (error, text[start:start + 200]), flush=True)
        return None
    objects = data.get("objects")
    if objects is None:
        print("FAIL pines find: the answer has no 'objects': %s" % text[start:start + 200], flush=True)
        return None
    matched = data.get("matched", data.get("count"))
    if isinstance(matched, int) and matched > len(objects):
        print("WARN pines find: %d source objects matched, %d returned; a pine's object may be missing" % (matched, len(objects)), flush=True)
    return objects


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--expect", choices=("drawn", "standing", "gone"), required=True)
    ap.add_argument("--lot", choices=sorted(PINES), default="annex")
    args = ap.parse_args()
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8", errors="replace")
    expect = "gone" if args.expect == "gone" else "drawn"
    objects = find(args.slot)
    if objects is None:
        sys.exit(1)
    failed = 0
    for x, z in PINES[args.lot]:
        name = "pines %s (%.2f, %.2f)" % (args.lot, x, z)
        near = [o for o in objects
                if abs(o["bounds"]["center"][0] - x) < MATCH and abs(o["bounds"]["center"][2] - z) < MATCH]
        if not near:
            print("FAIL %s: no tree source object found within %.1f m, expected %s" % (name, MATCH, expect), flush=True)
            failed += 1
            continue
        drawn = any(o.get("enabled", True) for o in near)
        ok = drawn if expect == "drawn" else not drawn
        print("%s %s: %d source objects, drawn=%s, expected %s" % ("PASS" if ok else "FAIL", name, len(near), drawn, expect),
              flush=True)
        failed += 0 if ok else 1
    total = len(PINES[args.lot])
    print("%s pines %s: %d of %d pines as expected (%s)" % ("FAIL" if failed else "PASS", args.lot, total - failed, total, expect),
          flush=True)
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
