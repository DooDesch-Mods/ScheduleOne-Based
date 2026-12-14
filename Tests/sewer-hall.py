"""
In-game check of the Sewer Office's north hall (Based Content/Sewer): Jen's builds entry, the rights, the order day and
the first night (the breakthrough with the adit). Drives a running test slot over the ScheduleMCP bridge, reads the
Based and MapExpansions log lines and takes camera shots into tests/out/ for a person to look at.

Needs a Debug build of Based in the slot and test save 5. The run makes the player own the Sewer Office, beats the
Sewer King through `baseddiag sewerking`, sets cash and buys through `baseddiag buy`.

    python _wt-Based-x/Tests/sewer-hall.py [--slot mptest] [--until order|breach|shell|complete]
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
_spec = importlib.util.spec_from_file_location("ray_plan_copies", os.path.join(_here, "ray-plan-copies.py"))
_rpc = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_rpc)
Run = _rpc.Run
S1 = os.path.join(_rpc._bridge(), "s1.py")
OUT = os.path.join(_here, "out")

SITE = "site=jen.seweroffice"
HALL = "jen.seweroffice-hall"
EXPANSION = "based_sewer_hall"
STAGES = ["order", "breach", "shell", "complete"]
# A part only the state of each stage carries.
MARKS = {"breach": "adit-roof", "shell": "hall-rock", "complete": "hall-ceiling"}


def s1(slot, *args):
    done = subprocess.run([sys.executable, S1, "--slot", slot, *args], capture_output=True, text=True, encoding="utf-8", errors="replace")
    try:
        return json.loads(done.stdout)
    except ValueError:
        return {"raw": done.stdout + done.stderr}


def shot(r, slot, name, eye, target, fov=75):
    res = s1(slot, "cam", "shot", "--eye", *map(str, eye), "--target", *map(str, target), "--sight", "off", "--fov", str(fov), "--hud", "hide")
    path = res.get("path")
    if not path or not os.path.isfile(path):
        r.note("shot %s failed: %s" % (name, res))
        return
    os.makedirs(OUT, exist_ok=True)
    dest = os.path.join(OUT, "sewer-" + name + ".png")
    shutil.copyfile(path, dest)
    r.note("shot: " + dest)


def copies(slot, state_part):
    res = s1(slot, "find", "", "--under", "MapExpansions." + EXPANSION, "-n", "2000")
    objs = res.get("objects") or []
    return [o for o in objs if state_part in (o.get("path") or "")], res.get("matched", 0)


def errors_since(r, mark):
    return [l for l in r.lines(mark) if re.search(r"\[(Based|MapExpansions)\].*(error|fail|exception)|Exception", l, re.I)
            and re.search(r"sewer|Sewer|seweroffice|jen", l)]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--until", default="breach", choices=STAGES)
    a = ap.parse_args()
    r = Run(a.slot)
    start = r.mark()
    last = STAGES.index(a.until)

    # Jen binds once a second after the load; her entry stays off until the King is beaten and the office is owned.
    log = r.lines((start[0], 0))
    r.check("Jen's dialogue carries the sewer office builds", any("Jen's dialogue extended with the builds of jen.seweroffice" in l for l in log))
    r.check("Jen holds the builds back while the King stands",
            any("Jen holds back the builds of jen.seweroffice: the Sewer King still holds the office" in l for l in log))

    mark = r.mark()
    r.cmd("setowned seweroffice", wait=1.0)
    r.cmd("baseddiag sewerking", wait=0.6)
    line = r.wait_line(mark, r"Jen offers the sewer office builds\.", timeout=6)
    r.check("Jen offers the builds once the King is beaten and the office owned", line is not None)

    r.set_cash(20000)
    mark = r.mark()
    r.cmd("baseddiag %s buy rights" % SITE, wait=1.0)
    r.check("the rights are bought", r.wait_line(mark, r"buy rights for jen\.seweroffice-permit: accepted", 4) is not None)
    r.check("the rights cost $1000", abs(r.cash() - 19000) < 1, r.cash())

    mark = r.mark()
    r.cmd("baseddiag %s blockers clear %s" % (SITE, HALL), wait=1.5)
    r.cmd("baseddiag %s buy construction %s" % (SITE, HALL), wait=2.0)
    r.check("the north hall is ordered", r.wait_line(mark, r"buy construction for jen\.seweroffice-hall: accepted", 4) is not None)
    r.check("the hall costs $7000", abs(r.cash() - 12000) < 1, r.cash())
    time.sleep(3.0)
    r.cmd("settime 1200", wait=1.0)
    time.sleep(4.0)
    table, matched = copies(a.slot, "hall-kit")
    r.check("order day: the foreman's table stands", len(table) > 0, "%d parts of %d" % (len(table), matched))
    shot(r, a.slot, "order-table", (50.6, -7.4, 72.6), (48.2, -8.6, 70.3))

    for stage in range(1, last + 1):
        mark = r.mark()
        r.cmd("baseddiag %s advance" % SITE, wait=2.0)
        time.sleep(6.0)
        r.cmd("settime 1200", wait=1.0)
        time.sleep(6.0)
        name = STAGES[stage]
        parts, matched = copies(a.slot, MARKS[name])
        r.check("%s: the hall's boxes stand" % name, len(parts) > 0, "%d of %d" % (len(parts), matched))
        bad = errors_since(r, mark)
        r.check("%s: no sewer errors in the log" % name, not bad, bad[:3])
        r.cmd("baseddiag %s workers" % SITE, wait=1.0)
        shot(r, a.slot, name + "-office-north", (51.1, -7.3, 70.2), (51.1, -7.8, 78.5))
        shot(r, a.slot, name + "-opening-close", (51.1, -7.6, 73.2), (51.1, -7.8, 76.5), 80)
        if stage == 1:
            shot(r, a.slot, name + "-adit-south", (51.1, -7.4, 78.7), (51.1, -7.8, 72.0), 85)
            shot(r, a.slot, name + "-adit-face", (51.1, -7.4, 76.3), (51.1, -8.2, 79.05), 85)
        else:
            shot(r, a.slot, name + "-hall-north", (51.1, -7.3, 76.6), (51.1, -7.8, 90.0), 85)
            shot(r, a.slot, name + "-hall-south", (51.1, -7.3, 89.5), (51.1, -7.8, 75.0), 85)
    s1(a.slot, "cam", "release")
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
