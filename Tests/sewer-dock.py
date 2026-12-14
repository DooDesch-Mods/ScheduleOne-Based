"""
In-game check of the Sewer Office's loading hatch (Based Content/Sewer/SewerDock): the order after the mushroom room,
the order day, the finished hatch in the alley with the hoist and pallet below it in the room, and a delivery that a
handler takes at the pallet. Drives a running test slot over the ScheduleMCP bridge, reads the Based and MapExpansions
log lines and takes camera shots into tests/out/ for a person to look at.

Needs Debug builds of Based (`baseddiag`) and of MapExpansions with ExtraWorkerAccess (`mxreach`) in the slot, and a
fresh test save 5. The run makes the player own the Sewer Office, beats the Sewer King, jumps the mushroom room to
complete, then buys the hatch through `baseddiag buy`.

    python _wt-Based-x/Tests/sewer-dock.py [--slot mptest] [--until order|complete|delivery]
"""
import argparse
import importlib.util
import math
import os
import re
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("sewer_hall", os.path.join(_here, "sewer-hall.py"))
_hall = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_hall)
Run, s1, shot, errors_since = _hall.Run, _hall.s1, _hall.shot, _hall.errors_since

SITE = "site=jen.seweroffice"
DOCK = "jen.seweroffice-dock"
EXPANSION = "based_sewer_dock"
STAGES = ["order", "complete", "delivery"]
# Where employees take the goods: east of the pallet under the hatch, on the room's floor.
PICKUP = (45.15, -9.0, 74.5)


def copies(slot, part):
    res = s1(slot, "find", "", "--under", "MapExpansions." + EXPANSION, "-n", "2000")
    objs = res.get("objects") or []
    return [o for o in objs if part in (o.get("path") or "")], res.get("matched", 0)


def pick(lines, text):
    return next((l.strip()[-200:] for l in lines if text in l), "")


def soil_on_shelf(lines):
    for l in lines:
        m = re.search(r"dockroute work: \d+ racks hold .* free slots, soil (\d+)", l)
        if m:
            return int(m.group(1))
    return None


def handler_at(lines):
    # "baseddiag: dockroute work: <name> at (x, y, z), active ..."
    for l in lines:
        m = re.search(r"dockroute work: \S+ at \(([-\d.]+), ([-\d.]+), ([-\d.]+)\)", l)
        if m:
            return tuple(float(v) for v in m.groups())
    return None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--until", default="delivery", choices=STAGES)
    a = ap.parse_args()
    r = Run(a.slot)
    last = STAGES.index(a.until)

    mark = r.mark()
    r.cmd("setowned seweroffice", wait=1.0)
    r.cmd("baseddiag sewerking", wait=0.6)
    r.check("Jen offers the builds once the King is beaten and the office owned",
            r.wait_line(mark, r"Jen offers the sewer office builds\.", timeout=6) is not None)
    r.cmd("baseddiag %s phase jen.seweroffice-room:complete" % SITE, wait=3.0)
    time.sleep(4.0)

    r.set_cash(20000)
    mark = r.mark()
    r.cmd("baseddiag %s buy construction %s" % (SITE, DOCK), wait=2.0)
    bought = r.wait_line(mark, r"buy construction for jen\.seweroffice-dock: \w+", 4)
    r.check("the loading hatch is ordered", bought is not None and "accepted" in bought, bought)
    r.check("the loading hatch costs $1500", abs(r.cash() - 18500) < 1, r.cash())
    time.sleep(3.0)
    r.cmd("settime 1200", wait=1.0)
    time.sleep(4.0)
    table, matched = copies(a.slot, "hall-kit")
    r.check("order day: the foreman's table stands", len(table) > 0, "%d parts of %d" % (len(table), matched))
    if last < 1:
        sys.exit(r.summary())

    mark = r.mark()
    r.cmd("baseddiag %s advance" % SITE, wait=2.0)
    time.sleep(6.0)
    r.cmd("settime 1200", wait=1.0)
    time.sleep(6.0)
    # Copies of vanilla props carry the template's name, panels the part's id.
    for part, count in (("hatch-leaf-south", 1), ("hoist-beam", 1), ("SM_Bld_Crane_Hook_01", 1), ("Pallet Prop (2)", 1), ("Wood Crate Prop (1)/wood crate/Cube", 3)):
        found, matched = copies(a.slot, part)
        r.check("complete: %s stands" % part, len(set(str(o.get("position")) for o in found)) >= count, "%d of %d" % (len(found), matched))
    line = r.wait_line(mark, r"property dock: '[^']*alley-dock' has \d+ worker access point\(s\), 1 placed by the expansion", 6)
    r.check("complete: the dock has the pallet as an extra worker access point", line is not None, line)
    bad = errors_since(r, mark)
    r.check("complete: no sewer errors in the log", not bad, bad[:3])
    dmark = r.mark()
    r.cmd("baseddiag %s dockroute" % SITE, wait=1.0)
    dock_lines = r.lines(dmark)
    r.check("complete: the Sewer Office has its loading dock", any("dockroute dock 0 guid" in l for l in dock_lines),
            pick(dock_lines, "dockroute seweroffice"))
    for l in dock_lines:
        if "employee can get there" in l:
            print("      " + l.strip()[-200:], flush=True)

    shot(r, a.slot, "dock-alley-from-road", (35.0, 2.6, 74.0), (44.0, 0.1, 74.5), 70)
    shot(r, a.slot, "dock-hatch-top", (43.7, 2.4, 72.4), (43.7, 0.1, 74.5), 70)
    shot(r, a.slot, "dock-room-hoist", (41.0, -7.9, 76.8), (43.7, -7.4, 74.5), 75)
    shot(r, a.slot, "dock-room-from-door", (45.3, -7.6, 72.2), (43.9, -8.4, 75.2), 80)
    shot(r, a.slot, "dock-shaft-up", (43.0, -8.2, 73.2), (43.7, -6.4, 74.5), 80)
    if last < 2:
        s1(a.slot, "cam", "release")
        sys.exit(r.summary())

    # A handler with a rack in the office carries a delivery off the dock; the dock's van parks up in the alley, so the
    # handler must take the goods at the pallet below.
    r.cmd("addemployee handler seweroffice", wait=4.0)
    for item in ("locker", "smallstoragerack"):
        log = r.cmd("mxreach place seweroffice %s old" % item, wait=2.0)
        print("      " + (pick(log or [], "mxreach place") or "placed " + item), flush=True)
    mark = r.mark()
    r.cmd("mxreach setup seweroffice", wait=1.0)
    r.check("the handler has a locker", any("setup: handler" in l and "locker none" not in l for l in r.lines(mark)),
            pick(r.lines(mark), "setup: handler"))
    mark = r.mark()
    r.cmd("baseddiag %s dockroute route" % SITE, wait=1.0)
    r.check("the handler gets a route from the dock to the rack", any("to shelf" in l for l in r.lines(mark)),
            pick(r.lines(mark), "dockroute route"))
    mark = r.mark()
    r.cmd("baseddiag %s dockroute work" % SITE, wait=1.0)
    before = soil_on_shelf(r.lines(mark))
    mark = r.mark()
    r.cmd("baseddiag %s dockroute deliver 3 soil" % SITE, wait=1.0)
    r.check("the delivery goes to the hatch", any("dockroute deliver" in l for l in r.lines(mark)), pick(r.lines(mark), "deliver"))

    moved, nearest, van_seen, work = False, None, False, []
    end = time.time() + 240
    while time.time() < end:
        mark = r.mark()
        r.cmd("baseddiag %s dockroute" % SITE, wait=0.5)
        r.cmd("baseddiag %s dockroute work" % SITE, wait=1.0)
        work = r.lines(mark)
        van = pick(work, "dockroute dock 0 van at")
        if van and not van_seen:
            van_seen = True
            print("      " + van, flush=True)
            shot(r, a.slot, "dock-van-alley", (35.0, 2.6, 74.0), (46.0, 1.0, 74.5), 70)
        at = handler_at(work)
        if at is not None:
            d = math.dist(at, PICKUP)
            if nearest is None or d < nearest[0]:
                nearest = (d, at)
        now = soil_on_shelf(work)
        if before is not None and now is not None and now > before:
            moved = True
            break
        time.sleep(1.0)
    r.check("the van parks in the alley", van_seen)
    r.check("the handler takes the goods at the pallet below the hatch", nearest is not None and nearest[0] < 1.0,
            "nearest %.2f m at %s" % nearest if nearest is not None else "no position")
    r.check("the delivery ends on the rack", moved, pick(work, "racks hold"))
    s1(a.slot, "cam", "release")
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
