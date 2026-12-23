"""A built upper floor is still there after the game restarts.

Needs Debug builds of Based (`baseddiag`) and MapExpansions (`mxwalk`) in a running test slot with save 5 loaded.

    python tests/reload-check.py --slot mptest --step build    builds the bungalow's upper floor and saves
    (quit the game, start it again, load save 5)
    python tests/reload-check.py --slot mptest --step check    walks up the stair onto the floor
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
    raise SystemExit("[reload-check] Workspace/tools/bridge/s1.py not found above " + _here)


S1 = os.path.join(_bridge(), "s1.py")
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


def stair(slot, name):
    """Walks from the ground up the outside stair; ending on the landing means the floor is built."""
    s1("--slot", slot, "tp", "-160.8", "-3.0", "112.1", "--yaw", "270")
    time.sleep(2.0)
    out = run(slot, "mxwalk 270 8.3", "mxwalk: (walked|stuck)")
    line = next((l.strip() for l in out.splitlines() if re.search(r"mxwalk: (walked|stuck)", l)), "")
    m = re.search(r"(?:stuck at| to) \(([-\d.]+), ([-\d.]+), ([-\d.]+)\)", line)
    at = tuple(float(v) for v in m.groups()) if m else (0.0, -99.0, 0.0)
    check(name, "mxwalk: walked" in line and at[1] > -1.0, line[-200:])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--step", choices=("build", "check"), required=True)
    a = ap.parse_args()
    if a.step == "build":
        run(a.slot, "setowned bungalow", "bungalow|owned", 4000)
        for command in ("phase complete", "phase storey-walls storey", "phase storey-roof storey", "phase complete storey"):
            run(a.slot, "baseddiag site=bungalow " + command, "baseddiag", 40000)
            time.sleep(4.0)
        stair(a.slot, "before the save: the player walks up to the upper floor")
        out = run(a.slot, "save", "[Ss]av(ed|ing)", 20000)
        time.sleep(12.0)
        print("save: " + " | ".join(l.strip()[-160:] for l in out.splitlines() if re.search(r"[Ss]av", l))[:600])
    else:
        stair(a.slot, "after the restart: the player walks up to the upper floor")
    print("%s reload-check: %d failed" % ("PASS" if not FAILED else "FAIL", len(FAILED)))
    sys.exit(1 if FAILED else 0)


if __name__ == "__main__":
    main()
