"""
In-game check that a furnished mushroom room does not stand in the way of the Sewer Office's loading hatch: beds in
three corners stay where they are through the order day and the finished build, and a bed on the hoist's stand is refused
with a message that names it.

Needs Debug builds of Based and MapExpansions in a running test slot with a fresh test save 5.

    python _wt-Based-x/Tests/sewer-occupied.py [--slot mptest]
"""
import argparse
import importlib.util
import os
import re
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("sewer_dock", os.path.join(_here, "sewer-dock.py"))
_dock = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_dock)
Run, SITE, DOCK, ROOM, copies = _dock.Run, _dock.SITE, _dock.DOCK, _dock.ROOM, _dock.copies

# Tiles of the room (x -14..-4, y 9..26) away from the stand and the door.
BEDS = ((-13, 11), (-13, 21), (-7, 21))
STAND = (-8, 12)


def beds(r):
    mark = r.mark()
    r.cmd("baseddiag %s contents" % SITE, wait=1.5)
    return sum(1 for l in r.lines(mark) if "mushroombed" in l)


def order(r):
    mark = r.mark()
    r.cmd("baseddiag %s buy construction %s" % (SITE, DOCK), wait=2.0)
    return r.wait_line(mark, r"buy construction for jen\.seweroffice-dock: .*", 4) or ""


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    a = ap.parse_args()
    r = Run(a.slot)

    start = r.mark()
    r.cmd("setowned seweroffice", wait=1.0)
    r.cmd("baseddiag sewerking", wait=1.0)
    r.cmd("baseddiag %s phase jen.seweroffice-room:complete" % SITE, wait=3.0)
    time.sleep(6.0)
    before = beds(r)
    for x, y in BEDS + (STAND,):
        r.cmd("mxreach at seweroffice mushroombed %d %d 0" % (x, y), wait=1.0)
    placed = beds(r) - before
    r.check("four beds stand in the room", placed == len(BEDS) + 1, placed)

    r.set_cash(20000)
    answer = order(r)
    r.check("a bed on the stand's place stops the order by name", "ushroom" in answer and "accepted" not in answer, answer)
    r.check("the refused order costs nothing", abs(r.cash() - 20000) < 1, r.cash())

    r.cmd("mxreach clear seweroffice %d %d %d %d" % (STAND[0], STAND[1], STAND[0], STAND[1]), wait=2.0)
    answer = order(r)
    r.check("the hatch is ordered with three beds in the room", "accepted" in answer, answer)
    r.check("order day: the beds stay", beds(r) - before == len(BEDS), beds(r) - before)

    r.cmd("baseddiag %s advance" % SITE, wait=2.0)
    time.sleep(8.0)
    for part in ("room-ceiling-east", "shaft-wall-west", "palletstand/Platform"):
        found, matched = copies(a.slot, part, ROOM)
        r.check("complete: %s stands" % part, len(found) > 0, "%d of %d" % (len(found), matched))
    plate, _ = copies(a.slot, "room-ceiling-plate", ROOM)
    r.check("complete: the ceiling's plate is gone from the shaft", not plate, len(plate))
    r.check("complete: the beds stay", beds(r) - before == len(BEDS), beds(r) - before)
    bad = [l for l in r.lines(start) if re.search(r"\[ERROR\].*(Based|MapExpansions)", l)]
    r.check("no errors of Based or MapExpansions", not bad, bad[:3])
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
