"""The finished Storage Unit's upper door has a prompt, opens and lets the player in.

Needs Debug builds of Based (`baseddiag`) and MapExpansions (`mxwalk`, `mxhover`) in a running test slot.

    python tests/loft-door.py --slot mptest
"""
import argparse
import os
import re
import subprocess
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))


def _bridge():
    folder = _here
    for _ in range(6):
        candidate = os.path.join(folder, "Workspace", "tools", "bridge")
        if os.path.isfile(os.path.join(candidate, "s1.py")):
            return candidate
        folder = os.path.dirname(folder)
    raise SystemExit("[loft-door] Workspace/tools/bridge/s1.py not found above " + _here)


S1 = os.path.join(_bridge(), "s1.py")
# The landing outside the upper door, on the unit's west wall.
LANDING_X, FLOOR, DOOR_Z, EAST = -10.0, 3.31, 105.48, 90
FAILED = []


def s1(*args):
    done = subprocess.run([sys.executable, S1, *args], capture_output=True, text=True, encoding="utf-8", errors="replace")
    return done.stdout + done.stderr


def run(slot, command, until, wait=20000):
    return s1("--slot", slot, "run", command, "--until", until, "--max-wait", str(wait))


def check(name, ok, detail=""):
    print(("PASS " if ok else "FAIL ") + name + (": " + str(detail) if detail != "" else ""), flush=True)
    if not ok:
        FAILED.append(name)


def stand(slot):
    s1("--slot", slot, "tp", str(LANDING_X), str(FLOOR + 1.0), str(DOOR_Z), "--yaw", str(EAST))
    time.sleep(2.0)


def walk(slot):
    out = run(slot, "mxwalk %d 2.5" % EAST, "mxwalk: (walked|stuck)")
    line = next((l.strip() for l in out.splitlines() if re.search(r"mxwalk: (walked|stuck)", l)), "")
    m = re.search(r"(?:stuck at| to) \(([-\d.]+), ([-\d.]+), ([-\d.]+)\)", line)
    return (float(m.group(1)) if m else -99.0), line


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    a = ap.parse_args()
    run(a.slot, "setowned storageunit", "storageunit|owned", 4000)
    out = run(a.slot, "baseddiag site=storageunit phase ray.storageunit-loft:complete",
              "construction moved to|baseddiag phase (failed|usage)", 90000)
    check("the loft is built", "construction moved to" in out, out.strip()[-200:])
    if FAILED:
        sys.exit(1)
    time.sleep(8.0)
    stand(a.slot)
    x, line = walk(a.slot)
    check("shut, the door stops the player", bool(line) and x < -9.0, line[-200:])
    stand(a.slot)
    out = run(a.slot, "mxhover use", "mxhover (use|hits)|mxhover \\d+ hits")
    time.sleep(2.0)
    hovered = next((l.strip() for l in out.splitlines() if "hovered '" in l), out.strip()[-300:])
    check("the door's prompt is under the crosshair and can be used", "mxhover use: interacted with" in out, hovered[-260:])
    x, line = walk(a.slot)
    check("open, the player walks in", x > -8.5, line[-200:])
    print("%s loft-door: %d failed" % ("PASS" if not FAILED else "FAIL", len(FAILED)))
    sys.exit(1 if FAILED else 0)


if __name__ == "__main__":
    main()
