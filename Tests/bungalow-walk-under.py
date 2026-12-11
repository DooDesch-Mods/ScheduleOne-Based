"""
In-game check of the way under the Bungalow's outside stair: the player's capsule walks north and south under the upper
part of the stair and under the landing, is kept out from under the low part, and walks the stair up and down; NPC paths
still lead from the gravel up into the upper rooms.

Needs Debug builds of Based (`baseddiag`) and MapExpansions (`mxnav`) in a running test slot and a save where the player
owns the Bungalow (`setowned bungalow`).

    python Tests/bungalow-walk-under.py --slot mptest3 [--shots <folder>]
"""
import argparse
import pathlib
import re
import shutil
import subprocess
import sys
import time

S1 = pathlib.Path(__file__).resolve().parents[2] / "Workspace" / "tools" / "bridge" / "s1.py"
GROUND, PORCH, UPPER = -3.9, -3.4, .5
FAILED = []


def s1(slot, *args):
    proc = subprocess.run([sys.executable, str(S1), "--slot", slot, *args], capture_output=True, text=True,
                          encoding="utf-8", errors="replace")
    return proc.stdout + proc.stderr


def check(name, ok, detail=""):
    print("%s %s%s" % ("PASS" if ok else "FAIL", name, " | %s" % detail if detail else ""), flush=True)
    if not ok:
        FAILED.append(name)


def walk(slot, name, start, points, passes, height=None):
    # North of the stair the porch floor lies 0.3 m above the gravel.
    if height is None:
        height = PORCH if start[1] > 113 else GROUND
    s1(slot, "tp", str(start[0]), str(height), str(start[1]))
    time.sleep(2)
    route = ";".join("%s,%s" % p for p in [start] + points)
    out = s1(slot, "run", "baseddiag pwalk " + route, "--until", r"pwalk [^ ]+: (PASS|FAIL) \d", "--max-wait", "60000")
    result = re.search(r"baseddiag pwalk [^ ]+: (PASS|FAIL) \d+/\d+ legs[^\r\n]*", out)
    if not result:
        check(name, False, "no walk result: " + out.strip()[-300:])
        return ""
    check(name, (result.group(1) == "PASS") == passes, result.group(0))
    feet = re.findall(r"PASS leg \d+ to .*? feet at \(([^)]*)\)", out)
    return feet[-1] if feet else ""


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest3")
    ap.add_argument("--shots")
    a = ap.parse_args()
    # The house's permit comes first; the storey is a build of its own on top of it.
    s1(a.slot, "run", "baseddiag site=bungalow phase complete")
    out = s1(a.slot, "run", "baseddiag site=bungalow phase complete storey")
    check("the storey stands complete", "ray.bungalow-storey" in out and not re.search(r"baseddiag:[^\n]*failed", out),
          out.strip()[-200:])
    time.sleep(8)

    # The stair's foot is at x -162.46 and the landing's east edge at x -168.35; the stair spans z 111.35 to 112.85.
    for label, x, passes in (("under the upper stair", -167.55, True), ("under the landing", -169.15, True),
                             ("under the low stair", -165.0, False), ("just below the headroom limit", -166.3, False)):
        walk(a.slot, "%s: north is %s" % (label, "open" if passes else "blocked"), (x, 109.8), [(x, 114.2)], passes)
        walk(a.slot, "%s: south is %s" % (label, "open" if passes else "blocked"), (x, 114.2), [(x, 109.8)], passes)
    walk(a.slot, "from under the landing east into the low stair is blocked", (-169.1, 112.1), [(-163.5, 112.1)], False)

    up = walk(a.slot, "up the stair", (-160.8, 112.1), [(-162.6, 112.1), (-169.1, 112.1)], True)
    check("up the stair ends on the upper floor", bool(up) and float(up.split(",")[1]) > -1.0, up)
    down = walk(a.slot, "down the stair", (-169.1, 112.1), [(-162.6, 112.1), (-160.8, 112.1)], True, UPPER)
    check("down the stair ends on the ground", bool(down) and float(down.split(",")[1]) < -3.5, down)

    for name, end in (("west room", "-173 -0.65 112.5"), ("north-east room", "-166.9 -0.65 118.5")):
        out = s1(a.slot, "run", "mxnav path -160.5 -4 111.9 " + end, "--until", "mxnav path")
        line = next((l for l in out.splitlines() if "mxnav path" in l and "status=" in l), "")
        check("NPC path gravel to the upper " + name, "status=PathComplete" in line, line.strip()[-200:] or out[-200:])

    if a.shots:
        folder = pathlib.Path(a.shots)
        folder.mkdir(parents=True, exist_ok=True)
        for name, eye, target in (("under-stair", (-167.5, -2.3, 108.6), (-167.8, -2.6, 113.0)),
                                  ("from-stair", (-165.3, -0.7, 112.1), (-170.0, -0.3, 112.1))):
            out = s1(a.slot, "cam", "shot", "--eye", *map(str, eye), "--target", *map(str, target), "--hud", "hide",
                     "--settle", "20", "--sight", "off")
            found = re.search(r'"path":\s*"([^"]+)"', out)
            if not found:
                check("shot " + name, False, out.strip()[-200:])
                continue
            path = folder / (name + ".png")
            shutil.copyfile(found.group(1).replace("\\\\", "\\"), path)
            print("INFO shot %s" % path, flush=True)
        s1(a.slot, "cam", "release")

    print("%s bungalow-walk-under: %d failed" % ("FAIL" if FAILED else "PASS", len(FAILED)))
    sys.exit(1 if FAILED else 0)


if __name__ == "__main__":
    main()
