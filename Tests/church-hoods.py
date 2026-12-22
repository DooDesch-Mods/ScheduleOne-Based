"""
The congregation of the finale's church turns its heads to the player: every hood has to stay on its face. Walks the
player to four places in the nave, measures the distance between each member's hood and face, and takes a picture of the
pews from each place (Tests/out/hoods-<n>.png).

Needs a Debug build of Based and a running test slot with a loaded save.

    python Tests/church-hoods.py --slot mptest
"""
import argparse
import importlib.util
import json
import os
import re
import shutil
import subprocess
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("vance_trips", os.path.join(_here, "vance-trips.py"))
t = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(t)

BRIDGE = os.path.join(_here, "..", "..", "Workspace", "tools", "bridge", "s1.py")
BASE = (300.0, -3000.0, -1500.0)
# Farther than this and the hood no longer covers the face.
LIMIT = .25


def parts(slot, name):
    """The middle of every renderer below a part of that name, by member of the congregation."""
    out = subprocess.run([sys.executable, BRIDGE, "--slot", slot, "find", "--under", name, "--kind", "renderer", "--active-only",
                          "--rect", str(BASE[0] - 60), str(BASE[2] - 5), str(BASE[0] + 60), str(BASE[2] + 60), "-n", "400"],
                         capture_output=True, text=True, stdin=subprocess.DEVNULL)
    found = {}
    for o in json.loads(out.stdout or "{}").get("objects", []):
        member = re.search(r"Member (\d+)/", o["path"])
        if member:
            found.setdefault(int(member.group(1)), []).append(o["bounds"]["center"])
    return {k: [sum(c[i] for c in v) / len(v) for i in range(3)] for k, v in found.items()}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    a = ap.parse_args()
    r = t.Run(a.slot)
    for mark in ("Trip1", "Trip2"):
        t.story(r, "mark " + mark)
    t.story(r, "chapter 5")
    t.story(r, "mark Talk5")
    _, entered = t.enter(r, "3", "church")
    r.check("the church opens", entered is not None, entered)
    for n, (x, z) in enumerate(((0, 10.2), (0, 15.6), (-4.0, 16.6), (4.0, 10.2))):
        t.s1(a.slot, "tp", str(BASE[0] + x), str(BASE[1] + 1.1), str(BASE[2] + z))
        time.sleep(2)
        hoods, faces = parts(a.slot, "Hood"), parts(a.slot, "Face")
        gaps = {k: ((hoods[k][0] - faces[k][0]) ** 2 + (hoods[k][2] - faces[k][2]) ** 2) ** .5 for k in hoods if k in faces}
        r.check("place %d: all eight hoods sit on their faces" % n, len(gaps) == 8 and max(gaps.values()) < LIMIT,
                {k: round(v, 2) for k, v in sorted(gaps.items())} or (sorted(hoods), sorted(faces)))
        path = t.shot(r, a.slot, "hoods-%d" % n, (BASE[0], BASE[1] + 2.4, BASE[2] + 17.0), (BASE[0], BASE[1] + 1.0, BASE[2] + 12.0), 85)
        if path:
            shutil.move(path, os.path.join(_here, "out", "hoods-%d.png" % n))
    t.trip(r, "wake entrance", wait=.5)
    r.summary()


if __name__ == "__main__":
    main()
