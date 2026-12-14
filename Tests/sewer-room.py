"""
In-game check of the Sewer Office's mushroom room (Based Content/Sewer/SewerChamber): the order at Jen's plan, the order
day, the first night (the old west door broken out, the room dug) and the finished room, then the north hall after it,
so each room's employees wait in their own room. Drives a running test slot over the ScheduleMCP bridge, reads the Based
and MapExpansions log lines and takes camera shots into tests/out/ for a person to look at.

Needs a Debug build of Based in the slot and a fresh test save 5 (the office's rooms not built). The run makes the player
own the Sewer Office, beats the Sewer King through `baseddiag sewerking`, sets cash and buys through `baseddiag buy`.

    python _wt-Based-x/Tests/sewer-room.py [--slot mptest] [--until order|breach|complete|hall]
"""
import argparse
import importlib.util
import os
import re
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("sewer_hall", os.path.join(_here, "sewer-hall.py"))
_hall = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_hall)
Run, s1, shot, middle_brightness, errors_since = _hall.Run, _hall.s1, _hall.shot, _hall.middle_brightness, _hall.errors_since

SITE = "site=jen.seweroffice"
ROOM = "jen.seweroffice-room"
HALL = "jen.seweroffice-hall"
EXPANSION = "based_sewer_room"
STAGES = ["order", "breach", "complete", "hall"]
MARKS = {"breach": "room-roof", "complete": "room-ceiling"}


def copies(slot, part, expansion=EXPANSION):
    res = s1(slot, "find", "", "--under", "MapExpansions." + expansion, "-n", "2000")
    objs = res.get("objects") or []
    return [o for o in objs if part in (o.get("path") or "")], res.get("matched", 0)


def places(line):
    # "seweroffice has N places for employees, K of them added at x,z x,z."
    m = re.search(r"added at ([\d., -]+)\.", line or "")
    return [tuple(float(v) for v in p.split(",")) for p in m.group(1).split()] if m else []


def advance(r):
    mark = r.mark()
    r.cmd("baseddiag %s advance" % SITE, wait=2.0)
    time.sleep(6.0)
    r.cmd("settime 1200", wait=1.0)
    time.sleep(6.0)
    return mark


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--until", default="hall", choices=STAGES)
    a = ap.parse_args()
    r = Run(a.slot)
    start = r.mark()
    last = STAGES.index(a.until)

    r.check("the mushroom room joined the office's sky enclosure",
            r.wait_line((start[0], 0), r"The Sewer Office mushroom room joined the sky enclosure", timeout=40) is not None)

    mark = r.mark()
    r.cmd("setowned seweroffice", wait=1.0)
    r.cmd("baseddiag sewerking", wait=0.6)
    r.check("Jen offers the builds once the King is beaten and the office owned",
            r.wait_line(mark, r"Jen offers the sewer office builds\.", timeout=6) is not None)

    r.set_cash(20000)
    mark = r.mark()
    r.cmd("baseddiag %s buy rights" % SITE, wait=1.0)
    r.check("the rights are bought", r.wait_line(mark, r"buy rights for jen\.seweroffice-permit: accepted", 4) is not None)

    # Nothing stands at the old west door, so the room is ordered without the crew's move.
    mark = r.mark()
    r.cmd("baseddiag %s buy construction %s" % (SITE, ROOM), wait=2.0)
    r.check("the mushroom room is ordered", r.wait_line(mark, r"buy construction for jen\.seweroffice-room: accepted", 4) is not None)
    r.check("the mushroom room costs $4000", abs(r.cash() - 15000) < 1, r.cash())
    time.sleep(3.0)
    r.cmd("settime 1200", wait=1.0)
    time.sleep(4.0)
    table, matched = copies(a.slot, "hall-kit")
    r.check("order day: the foreman's table stands", len(table) > 0, "%d parts of %d" % (len(table), matched))
    shot(r, a.slot, "room-order-west", (50.6, -7.4, 72.3), (47.15, -7.9, 72.3))

    for stage in range(1, min(last, 2) + 1):
        mark = advance(r)
        name = STAGES[stage]
        parts, matched = copies(a.slot, MARKS[name])
        r.check("%s: the room's boxes stand" % name, len(parts) > 0, "%d of %d" % (len(parts), matched))
        r.check("%s: the room's boxes take their probe light inside the room" % name,
                r.wait_line(mark, r"The Sewer Office mushroom room: \d+ box\(es\) take their probe light", 5) is not None)
        bad = errors_since(r, mark)
        r.check("%s: no sewer errors in the log" % name, not bad, bad[:3])
        if stage == 1:
            wmark = r.mark()
            r.cmd("baseddiag %s workers" % SITE, wait=1.0)
            stuck = [re.search(r'"id":"([^"]+)".*"failure":"([^"]*)"', l) for l in r.lines(wmark) if "worker diagnostics" in l]
            stuck = ["%s: %s" % m.groups() for m in stuck if m]
            r.check("%s: every worker reaches a work station" % name, not stuck, stuck[:3])
        shot(r, a.slot, "room-" + name + "-office-west", (50.6, -7.4, 72.3), (47.15, -7.9, 72.3))
        shot(r, a.slot, "room-" + name + "-door-close", (48.4, -7.6, 72.3), (45.0, -7.8, 72.3), 80)
        shot(r, a.slot, "room-" + name + "-jamb-south", (46.4, -7.7, 72.8), (46.4, -7.9, 70.8), 80)
        shot(r, a.slot, "room-" + name + "-jamb-north", (46.4, -7.7, 71.8), (46.4, -7.9, 73.8), 80)
        shot(r, a.slot, "room-" + name + "-sill", (48.2, -7.5, 72.3), (46.4, -9.0, 72.3), 60)
        shot(r, a.slot, "room-" + name + "-head", (47.5, -8.3, 72.3), (46.2, -6.6, 72.3), 80)
        shot(r, a.slot, "room-" + name + "-north", (42.9, -7.3, 72.2), (42.9, -7.8, 80.5), 85)
        shot(r, a.slot, "room-" + name + "-south", (42.9, -7.3, 80.0), (42.9, -7.8, 71.6), 85)
        shot(r, a.slot, "room-" + name + "-east", (41.0, -7.3, 76.0), (45.6, -7.8, 73.5), 85)
        wall = shot(r, a.slot, "room-" + name + "-west-wall", (44.6, -7.7, 76.0), (40.15, -7.7, 76.0), 75)
        seen = middle_brightness(wall) if wall else 0.0
        r.check("%s: the room's west wall is drawn and lit" % name, seen > 12.0, "mean grey %.1f" % seen)
        if stage == 2:
            line = r.wait_line(mark, r"seweroffice has \d+ places for employees, \d+ of them added", 5)
            got = places(line)
            r.check("complete: the room's two employees wait in the room", len(got) == 2 and all(40.15 < x < 45.65 and 71.55 < z < 80.55 for x, z in got), line)
            r.check("complete: the employee limit rises to 2",
                    r.wait_line(mark, r"Employee limit of seweroffice is now 2 ", 5) is not None)

    if last >= 3:
        # The north hall after the room: its four employees take the hall's places, not the room's again.
        mark = r.mark()
        r.cmd("changecash 20000", wait=0.6)
        r.cmd("baseddiag %s buy construction %s" % (SITE, HALL), wait=2.0)
        if r.wait_line(mark, r"buy construction for jen\.seweroffice-hall: accepted", 4) is None:
            r.cmd("baseddiag %s buy movers %s" % (SITE, HALL), wait=2.0)
        r.check("the north hall is ordered after the room", r.wait_line(mark, r"buy (construction|movers) for jen\.seweroffice-hall: accepted", 4) is not None)
        for _ in range(3):
            hmark = advance(r)
        line = r.wait_line(hmark, r"seweroffice has \d+ places for employees, \d+ of them added", 8)
        got = places(line)
        r.check("hall: the hall's four employees wait in the hall", len(got) == 4 and all(47.15 < x < 55.15 and 75.55 < z < 90.05 for x, z in got), line)
        r.check("hall: the employee limit rises to 6", r.wait_line(hmark, r"Employee limit of seweroffice is now 6 ", 5) is not None)
        bad = errors_since(r, hmark)
        r.check("hall: no sewer errors in the log", not bad, bad[:3])
        shot(r, a.slot, "room-hall-office-west", (50.6, -7.4, 72.3), (47.15, -7.9, 72.3))
        shot(r, a.slot, "room-hall-office-north", (51.1, -7.3, 70.2), (51.1, -7.8, 78.5))
    s1(a.slot, "cam", "release")
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
