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
    start = time.time()
    done = subprocess.run([sys.executable, S1, "--slot", slot, *args], capture_output=True, text=True, encoding="utf-8", errors="replace")
    try:
        res = json.loads(done.stdout)
    except ValueError:
        res = {"raw": done.stdout + done.stderr}
    if args[0] == "shot":
        # The game writes the picture after the answer, and file names repeat: an older picture may still lie at the path.
        path = res.get("path") or res.get("raw", "").strip().split("\n")[-1].strip()
        while time.time() - start < 15 and not (os.path.isfile(path) and os.path.getmtime(path) >= start and os.path.getsize(path) > 0):
            time.sleep(.1)
        time.sleep(.2)
        if not os.path.isfile(path) or os.path.getmtime(path) < start:
            return {"error": "no new picture at " + path}
    return res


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
    return dest


def middle_brightness(path):
    # Mean grey value of the picture's middle third, 0 to 255.
    from PIL import Image, ImageStat
    im = Image.open(path).convert("L")
    w, h = im.size
    return ImageStat.Stat(im.crop((w // 3, h // 3, 2 * w // 3, 2 * h // 3))).mean[0]


def copies(slot, state_part):
    res = s1(slot, "find", "", "--under", "MapExpansions." + EXPANSION, "-n", "2000")
    objs = res.get("objects") or []
    return [o for o in objs if state_part in (o.get("path") or "")], res.get("matched", 0)


def crew_items(lines):
    """baseddiag crewitems lines: guid -> name, position, grid spot or wall, hash of the game's save data."""
    found = {}
    for l in lines:
        m = re.search(r"baseddiag crewitem (\S+) present name='([^']*)' pos=(\S+) (.*?) sha=(\w+)", l)
        if m:
            found[m.group(1)] = {"name": m.group(2), "pos": m.group(3), "spot": m.group(4), "sha": m.group(5)}
    return found


def errors_since(r, mark):
    # A crew move that finds another spot logs "its own spot failed" at info level; that is a result, not an error.
    return [l for l in r.lines(mark) if re.search(r"\[(Based|MapExpansions)\].*(error|fail|exception)|Exception", l, re.I)
            and re.search(r"sewer|Sewer|seweroffice|jen", l) and "its own spot failed" not in l]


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

    r.check("the north hall joined the office's sky enclosure",
            r.wait_line((start[0], 0), r"The Sewer Office north hall joined the sky enclosure", timeout=40) is not None)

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

    # Every object the crew will take, as it stands before the order: position, grid spot and rotation, save data.
    mark = r.mark()
    r.cmd("baseddiag %s crewitems %s" % (SITE, HALL), wait=1.5)
    before = crew_items(r.lines(mark))
    r.note("objects at the north wall before the order: %s" % ", ".join(v["name"] for v in before.values()))
    mark = r.mark()
    r.cmd("baseddiag %s crewitems all" % SITE, wait=2.0)
    everything = crew_items(r.lines(mark))
    r.note("objects in the office before the order: %d" % len(everything))

    mark = r.mark()
    # The office's own furniture at the north wall goes with the crew's move, as a player would order it.
    r.cmd("baseddiag %s buy movers %s" % (SITE, HALL), wait=2.0)
    if r.wait_line(mark, r"Nothing stands on the red walls|nothing stands on the marked walls", 2) is not None:
        r.note("nothing stood at the north wall; ordered without the crew's move")
        r.cmd("baseddiag %s buy construction %s" % (SITE, HALL), wait=2.0)
    r.check("the north hall is ordered", r.wait_line(mark, r"buy (construction|movers) for jen\.seweroffice-hall: accepted", 4) is not None)
    r.check("the hall costs $7000, with the crew's move $9000", any(abs(r.cash() - left) < 1 for left in (12000, 10000)), r.cash())
    time.sleep(3.0)
    r.cmd("settime 1200", wait=1.0)
    time.sleep(4.0)
    table, matched = copies(a.slot, "hall-kit")
    r.check("order day: the foreman's table stands", len(table) > 0, "%d parts of %d" % (len(table), matched))
    shot(r, a.slot, "order-table", (51.4, -7.4, 72.6), (54.0, -8.6, 69.7))

    for stage in range(1, last + 1):
        mark = r.mark()
        r.cmd("baseddiag %s advance" % SITE, wait=2.0)
        time.sleep(6.0)
        r.cmd("settime 1200", wait=1.0)
        time.sleep(6.0)
        name = STAGES[stage]
        # Nothing the crew left standing may vanish over a night.
        nmark = r.mark()
        r.cmd("baseddiag %s crewitems all" % SITE, wait=2.0)
        now = crew_items(r.lines(nmark))
        gone = [v["name"] + " " + v["spot"] for g, v in everything.items() if g not in before and g not in now]
        r.check("%s: every object the crew left stands" % name, not gone, gone)
        parts, matched = copies(a.slot, MARKS[name])
        r.check("%s: the hall's boxes stand" % name, len(parts) > 0, "%d of %d" % (len(parts), matched))
        bad = errors_since(r, mark)
        r.check("%s: the hall's boxes take their probe light inside the hall" % name,
                r.wait_line(mark, r"The Sewer Office north hall: \d+ box\(es\) take their probe light", 5) is not None)
        r.check("%s: no sewer errors in the log" % name, not bad, bad[:3])
        wmark = r.mark()
        r.cmd("baseddiag %s workers" % SITE, wait=1.0)
        if stage < 3:
            stuck = [re.search(r'"id":"([^"]+)".*"failure":"([^"]*)"', l) for l in r.lines(wmark) if "worker diagnostics" in l]
            stuck = ["%s: %s" % m.groups() for m in stuck if m]
            r.check("%s: every worker reaches a work station" % name, not stuck, stuck[:3])
        shot(r, a.slot, name + "-office-north", (51.1, -7.3, 70.2), (51.1, -7.8, 78.5))
        shot(r, a.slot, name + "-opening-close", (51.1, -7.6, 73.2), (51.1, -7.8, 76.5), 80)
        shot(r, a.slot, name + "-jamb-west", (51.6, -7.7, 75.3), (49.0, -7.9, 75.3), 80)
        shot(r, a.slot, name + "-jamb-east", (50.6, -7.7, 75.3), (53.2, -7.9, 75.3), 80)
        shot(r, a.slot, name + "-head", (51.1, -8.3, 74.2), (51.1, -6.6, 75.6), 80)
        shot(r, a.slot, name + "-clock", (50.2, -7.6, 72.4), (48.4, -7.3, 75.0), 70)
        if stage == 3:
            # The crew puts the office's things back once the hall is done; nothing may hang in the opening.
            r.wait_line(mark, r"Crew move of jen\.seweroffice/jen\.seweroffice-hall done", 20)
            clocks = [o for o in (s1(a.slot, "find", "Clock", "--kind", "renderer", "-n", "40").get("objects") or [])
                      if "sewer office" in (o.get("path") or "").lower()]
            spans = [(o["bounds"]["min"][0], o["bounds"]["max"][0], o["bounds"]["min"][2]) for o in clocks]
            free = all(mx < 49.54 or mn > 52.66 or z < 74.9 for mn, mx, z in spans)
            r.check("complete: the office's wall clock hangs on a wall, clear of the opening", bool(spans) and free, spans or "no clock in the office")
            # Every object the crew did not take stands exactly where it stood. What the crew took comes back to its own
            # spot, or, when that spot is in the way through the opening or on the removed wall, to the nearest spot
            # outside it.
            imark = r.mark()
            r.cmd("baseddiag %s crewitems all" % SITE, wait=2.0)
            after = crew_items(r.lines(imark))
            moved = []
            for guid, old in everything.items():
                new = after.get(guid)
                if new is None:
                    r.check("complete: %s stands again" % old["name"], False, "absent")
                    continue
                same = new["pos"] == old["pos"] and new["spot"] == old["spot"]
                if guid not in before:
                    r.check("complete: %s, untouched by the crew, stands exactly as before" % old["name"], same,
                            "%s %s -> %s %s" % (old["pos"], old["spot"], new["pos"], new["spot"]))
                    if same and new["sha"] != old["sha"]:
                        r.note("%s changed its contents over the nights (sha %s -> %s)" % (old["name"], old["sha"], new["sha"]))
                    continue
                if same:
                    r.check("complete: %s is back on its own spot" % old["name"], new["sha"] == old["sha"], "sha %s -> %s" % (old["sha"], new["sha"]))
                    continue
                x, _, z = (float(v) for v in new["pos"].split(","))
                in_way = 49.62 < x < 52.58 and 73.92 < z < 77.18
                moved.append(old["name"])
                r.check("complete: %s left the opening for the nearest free spot, outside the way through" % old["name"], not in_way,
                        "%s %s -> %s %s" % (old["pos"], old["spot"], new["pos"], new["spot"]))
            r.note("moved by the crew: %s" % (", ".join(moved) or "nothing"))
            r.check("complete: only objects the crew took have moved", set(moved) <= {v["name"] for v in before.values()}, moved)
        if stage == 1:
            shot(r, a.slot, name + "-adit-south", (51.1, -7.4, 78.7), (51.1, -7.8, 72.0), 85)
            shot(r, a.slot, name + "-adit-face", (51.1, -7.4, 76.3), (51.1, -8.2, 79.05), 85)
        else:
            shot(r, a.slot, name + "-hall-north", (51.1, -7.3, 76.6), (51.1, -7.8, 90.0), 85)
            shot(r, a.slot, name + "-hall-south", (51.1, -7.3, 89.5), (51.1, -7.8, 75.0), 85)
            shot(r, a.slot, name + "-hall-southwest", (54.2, -7.3, 86.0), (47.6, -7.9, 76.6), 85)
            wall = shot(r, a.slot, name + "-north-wall", (51.1, -7.7, 86.8), (51.1, -7.7, 90.05), 75)
            seen = middle_brightness(wall) if wall else 0.0
            r.check("%s: the hall's far wall is drawn and lit" % name, seen > 12.0, "mean grey %.1f" % seen)
            if stage == 2:
                shot(r, a.slot, name + "-scaffold", (52.2, -7.5, 80.2), (54.7, -7.9, 83.6), 75)
    s1(a.slot, "cam", "release")
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
