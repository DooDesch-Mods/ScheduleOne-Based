"""
In-game check of the room lamps (Based Content/RoomLight) in the Sewer Office's dig states and the Storage Unit's upper
level: how many surfaces and boxes each room got, and one picture without and one with the fix per room into Tests/out/
for a person to look at.

Needs a Debug build of Based in the slot and test save 5.

    python Tests/room-light.py --slot mptest6
"""
import argparse
import importlib.util
import os
import re
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("sewer_hall", os.path.join(_here, "sewer-hall.py"))
sewer = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(sewer)

JEN, RAY = "jen.seweroffice", "ray.storageunit"


def light(r, mode):
    mark = r.mark()
    r.cmd("baseddiag roomlight %s" % mode, wait=.6)
    r.wait_line(mark, r"baseddiag roomlight: %s\." % mode, 6)


def report(r, room):
    """(surfaces, boxes) of one room as it stands now; off and on again makes the counts start over."""
    light(r, "off")
    light(r, "on")
    mark = r.mark()
    r.cmd("baseddiag roomlight report", wait=1.0)
    line = r.wait_line(mark, r"roomlight: %s built=" % room, 6) or ""
    found = re.search(r"built=True surfaces=(\d+) boxes=(\d+)", line)
    return (int(found.group(1)), int(found.group(2))) if found else (0, 0)


def build(r, site, upgrade, phase):
    mark = r.mark()
    r.cmd("baseddiag site=%s phase %s:%s" % (site, upgrade, phase), wait=2.0)
    bad = [l for l in r.lines(mark) if re.search(r"\[Based\].*(failed|exception)", l, re.I)]
    r.check("%s goes to %s" % (upgrade, phase), not bad, bad[:2])
    time.sleep(6.0)


def rooms_lit(r, stage, room, more_than=0):
    end = time.time() + 15
    while True:
        surfaces, boxes = report(r, room)
        if (surfaces > more_than and boxes == 1) or time.time() >= end:
            break
        time.sleep(2.0)
    r.check("%s: %s has its surfaces and its box" % (stage, room), surfaces > more_than and boxes == 1,
            "surfaces=%d (needs more than %d) boxes=%d" % (surfaces, more_than, boxes))


def look(r, slot, name, eye, target):
    sewer.s1(slot, "tp", str(eye[0]), str(round(eye[1] - 1.4, 2)), str(eye[2]))
    time.sleep(6.0)
    seen = {}
    for mode in ("off", "on"):
        light(r, mode)
        time.sleep(1.5)
        path = sewer.shot(r, slot, "light-%s-%s" % (name, mode), eye, target, 80)
        seen[mode] = sewer.middle_brightness(path) if path else 0.0
    sewer.s1(slot, "cam", "release")
    r.check("%s: the room is drawn, not black" % name, seen["on"] > 12.0, "mean grey off %.1f, on %.1f" % (seen["off"], seen["on"]))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    a = ap.parse_args()
    r = sewer.Run(a.slot)
    start = r.mark()
    r.cmd("settime 1200", wait=1.0)
    for code in ("seweroffice", "storageunit"):
        r.cmd("setowned %s" % code, wait=1.5)
    r.cmd("baseddiag sewerking", wait=1.0)

    hall, room = JEN + "-hall", JEN + "-room"
    build(r, JEN, hall, "hall-breach")
    rooms_lit(r, "breakthrough", "sewer hall")
    look(r, a.slot, "hall-breach", (51.1, -7.4, 76.3), (51.1, -8.2, 79.05))
    build(r, JEN, hall, "hall-shell")
    rooms_lit(r, "shell", "sewer hall")
    look(r, a.slot, "hall-shell", (48.2, -7.3, 76.0), (53.0, -8.6, 86.0))
    build(r, JEN, hall, "complete")
    rooms_lit(r, "finished", "sewer hall")
    build(r, JEN, room, "room-breach")
    rooms_lit(r, "breakthrough", "sewer room")
    look(r, a.slot, "room-breach", (45.2, -7.3, 72.3), (41.5, -8.6, 79.0))
    build(r, JEN, room, "complete")
    rooms_lit(r, "finished", "sewer room")
    build(r, JEN, JEN + "-dock", "complete")
    rooms_lit(r, "hatch", "sewer room")

    # The thresholds are the counts without the rooms' linings.
    build(r, RAY, RAY + "-south", "complete")
    rooms_lit(r, "finished", "storage loft", 15)
    rooms_lit(r, "finished", "storage east room")
    rooms_lit(r, "finished", "storage south room", 4)
    look(r, a.slot, "storage-loft", (-8.1, 4.9, 104.5), (-3.0, 3.6, 112.0))
    look(r, a.slot, "storage-east", (-1.4, 4.9, 104.6), (2.8, 3.6, 112.0))
    look(r, a.slot, "storage-south", (0.7, 4.9, 95.0), (2.6, 3.6, 100.5))

    bad = [l for l in r.lines(start) if re.search(r"indoor light of built rooms|stay unlit by the lamps|own interior box is not there", l)]
    r.check("the room light ran without a warning", not bad, bad[:3])
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
