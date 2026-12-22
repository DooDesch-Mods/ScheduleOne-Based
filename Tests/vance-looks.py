"""
In-game check of two scenes of "Room One" that have to look right: the harvest in the west arm (Based
Content/MotelRoom/VanceHarvest: licking, spitting, scraping and breaking at one point of the wall) and the polaroid with
the player's own sleeping body (VanceNapPhoto, the reader and the item's icon). Drives a running test slot over the
ScheduleMCP bridge, reads the Based log and takes shots into Tests/out/looks-*. Every check prints PASS or FAIL.

Needs a Debug build of Based and MapExpansions and a fresh test save 5.

    python _wt-Based-x/Tests/vance-looks.py [--slot mptest] [--only polaroid,harvest]
"""
import argparse
import importlib.util
import os
import shutil
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("sewer_hall", os.path.join(_here, "sewer-hall.py"))
_hall = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_hall)
Run, s1 = _hall.Run, _hall.s1
OUT = os.path.join(_here, "out")
SITE = "site=motelroom"
HARVEST = ("-47.5", "-6.4", "89.6")


def diag(r, text, wait=.8):
    r.cmd("baseddiag %s %s" % (SITE, text), wait=wait)


def shot(r, slot, name):
    res = s1(slot, "shot")
    path = res.get("path") or res.get("raw", "").strip().split("\n")[-1].strip()
    if not path or not os.path.isfile(path):
        r.note("shot %s failed: %s" % (name, path))
        return
    os.makedirs(OUT, exist_ok=True)
    shutil.copyfile(path, os.path.join(OUT, "looks-" + name + ".png"))
    r.note("shot: looks-" + name)


def harvest(r, slot):
    diag(r, "story chapter 3")
    r.cmd("settime 2300", wait=1.0)
    s1(slot, "tp", *HARVEST)
    mark = r.mark()
    diag(r, "favour show clear")
    diag(r, "favour show harvest")
    built = r.wait_line(mark, r"Vance favours: he waits in the west arm at .*figure built", 15)
    r.check("he stands in the west arm", built is not None, built)
    wall = r.wait_line(mark, r"Vance harvest: wall found at", 5)
    r.check("the wall he works on is measured", wall is not None, wall)
    time.sleep(1.5)
    shot(r, slot, "harvest-wait")
    mark = r.mark()
    diag(r, "favour harvest", wait=0)
    started = r.wait_line(mark, r"Vance scene: 'harvest' starts", 6)
    r.check("the harvest starts", started is not None, started)
    begun = time.time()
    for at, name in ((1.5, "look"), (4.4, "lick"), (6.8, "spit"), (9.0, "scrape"), (12.3, "break"), (13.1, "loose"), (15.4, "hand")):
        time.sleep(max(0, begun + at - time.time()))
        shot(r, slot, "harvest-" + name)
    r.check("the harvest ends and is marked", r.wait_line(mark, r"Vance story: Harvest done", 15) is not None)
    r.check("the player is free after it", r.wait_line(mark, r"Vance scene: the player is free again", 8) is not None)
    bad = r.lines(mark, r"\[ERROR\]|Exception")
    r.check("no error in the harvest", not bad, bad[:3])


def polaroid(r, slot):
    mark = r.mark()
    diag(r, "trip polaroid photo", wait=1.5)
    taken = r.wait_line(mark, r"Vance photo: the player asleep on his mattress is on the polaroid", 8)
    r.check("the picture of the player is taken", taken is not None, taken)
    path = r.wait_line(mark, r"photo: taken.*written to", 4)
    r.check("it is written out", path is not None, path)
    if path:
        source = path.split("written to ")[-1].strip()
        if os.path.isfile(source):
            os.makedirs(OUT, exist_ok=True)
            shutil.copyfile(source, os.path.join(OUT, "looks-polaroid-photo.png"))
    r.cmd("clearinventory", wait=.8)
    r.cmd("give based_vance_polaroid 1", wait=1.5)
    shot(r, slot, "polaroid-icon")
    mark = r.mark()
    diag(r, "trip polaroid show", wait=1.0)
    r.check("the reader shows the picture", r.wait_line(mark, r"Vance quest: the polaroid shows its picture", 5) is not None)
    shot(r, slot, "polaroid-reader")
    diag(r, "trip polaroid close", wait=1.0)
    bad = r.lines(mark, r"\[ERROR\]|Exception")
    r.check("no error with the polaroid", not bad, bad[:3])


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--slot", default="mptest")
    p.add_argument("--only", default="harvest,polaroid")
    a = p.parse_args()
    r = Run(a.slot)
    only = a.only.split(",")
    if "polaroid" in only:
        polaroid(r, a.slot)
    if "harvest" in only:
        harvest(r, a.slot)
    return r.summary()


if __name__ == "__main__":
    raise SystemExit(main())
