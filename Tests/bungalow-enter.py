"""Can the player get into the Bungalow's finished upper storey? Walks the player's own collision capsule up the outside
stair and through each upstairs door, opening the doors by aiming at them and using the hovered prompt.

Needs Debug builds of Based (`baseddiag`) and MapExpansions (`mxwalk`, `mxhover`) in a running test slot.

    python Tests/bungalow-enter.py --slot mptest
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
    raise SystemExit("[bungalow-enter] Workspace/tools/bridge/s1.py not found above " + _here)


S1 = os.path.join(_bridge(), "s1.py")
UPPER, STAIR_Z = -.65, 112.1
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


def walk(slot, yaw, metres):
    """(x, y, z) where the walk ended and its log line."""
    out = run(slot, "mxwalk %s %s" % (yaw, metres), "mxwalk: (walked|stuck)")
    line = next((l for l in out.splitlines() if re.search(r"mxwalk: (walked|stuck)", l)), "")
    m = re.search(r"(?:stuck at| to) \(([-\d.]+), ([-\d.]+), ([-\d.]+)\)", line)
    return (tuple(float(v) for v in m.groups()) if m else (0.0, 0.0, 0.0)), line.strip()


def stand(slot, x, floor, z, yaw):
    s1("--slot", slot, "tp", str(x), str(floor + 1.0), str(z), "--yaw", str(yaw))
    time.sleep(1.5)


def use(slot, name):
    out = run(slot, "mxhover use", "mxhover (use|hits)|mxhover \\d+ hits")
    time.sleep(2.0)
    hovered = next((l.strip() for l in out.splitlines() if "hovered '" in l), out.strip()[-300:])
    check(name + ": the door's prompt is under the crosshair and can be used", "mxhover use: interacted with" in out and "Based " in out,
          hovered[-220:])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    a = ap.parse_args()
    run(a.slot, "setowned bungalow", "bungalow|owned", 4000)
    for command in ("phase complete", "phase storey-walls storey", "phase storey-roof storey", "phase complete storey"):
        out = run(a.slot, "baseddiag site=bungalow " + command, "baseddiag", 40000)
        check(command, "baseddiag" in out and not re.search(r"baseddiag:[^\n]*failed", out), out.strip()[-200:])
        time.sleep(4)

    stand(a.slot, -160.8, -4.0, STAIR_Z, 270)
    end, line = walk(a.slot, 270, 8.3)
    check("stair: the player walks up to the landing", end[0] < -168.6 and end[1] > UPPER, line)

    # From the landing north onto the balcony, then west through the landing door.
    end, line = walk(a.slot, 0, 1.75)
    check("landing: the player walks on to the landing door", end[2] > 113.5, line)
    s1("--slot", a.slot, "tp", "-169.0", str(UPPER + 1.0), "113.85", "--yaw", "270")
    time.sleep(1.5)
    end, line = walk(a.slot, 270, 2.0)
    check("landing door: shut, it stops the player", end[0] > -170.0, line)
    stand(a.slot, -168.9, UPPER, 113.85, 270)
    use(a.slot, "landing door")
    end, line = walk(a.slot, 270, 2.6)
    check("landing door: open, the player walks into the west room", end[0] < -171.0 and end[1] > UPPER, line)

    stand(a.slot, -175.0, UPPER, 112.1, 270)
    use(a.slot, "upper sliding door")
    end, line = walk(a.slot, 270, 2.0)
    check("upper sliding door: the player walks onto the terrace", end[0] < -176.5, line)

    stand(a.slot, -168.9, UPPER, 118.5, 270)
    use(a.slot, "hall door")
    stand(a.slot, -168.9, UPPER, 118.5, 270)
    end, line = walk(a.slot, 270, 2.6)
    check("hall door: the player walks into the north-west room", end[0] < -171.0 and end[1] > UPPER, line)

    print(("FAIL" if FAILED else "PASS") + " bungalow-enter: %d failed" % len(FAILED))
    sys.exit(1 if FAILED else 0)


if __name__ == "__main__":
    main()
