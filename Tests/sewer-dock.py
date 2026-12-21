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
import json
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
ROOM = "based_sewer_room"
STAGES = ["order", "complete", "delivery"]
# Where employees take the goods: south of the pallet stand under the hatch, on the room's floor.
PICKUP = (43.95, -9.0, 72.57)


def copies(slot, part, expansion=EXPANSION):
    res = s1(slot, "find", "", "--under", "MapExpansions." + expansion, "-n", "3000")
    objs = res.get("objects") or []
    return [o for o in objs if part in (o.get("path") or "")], res.get("matched", 0)


def pick(lines, text):
    return next((l.strip()[-200:] for l in reversed(lines) if text in l), "")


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

    start = mark = r.mark()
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
    for expansion, part, count in ((EXPANSION, "hatch-leaf-south", 1), (EXPANSION, "hatch-leaf-north", 1),
                                   (EXPANSION, "hatch-leaf-south-frame-w", 1), (EXPANSION, "hatch-leaf-north-rib-2", 1),
                                   (EXPANSION, "hatch-leaf-south-handle", 1), (ROOM, "room-ceiling-east", 1),
                                   (ROOM, "shaft-wall-west", 1), (ROOM, "hoist-beam-web", 1), (ROOM, "hoist-trolley-block", 1),
                                   (ROOM, "SM_Bld_Crane_Hook_01", 1), (ROOM, "palletstand/Platform", 1), (ROOM, "Pallet/pallet/Topboards", 1)):
        found, matched = copies(a.slot, part, expansion)
        r.check("complete: %s stands" % part, len(set(str(o.get("position")) for o in found)) >= count, "%d of %d" % (len(found), matched))
    found, _ = copies(a.slot, "Wood Crate Prop", ROOM)
    r.check("complete: no made-up crates on the pallet", not found, len(found))
    for rule in ("shaft-shell",):
        line = r.wait_line(start, "'" + rule + r"' applied [1-9]\d* geometry change", 2)
        r.check("complete: %s is cut over the shaft" % rule, line is not None, line or pick(r.lines(start), rule))
    line = r.wait_line(mark, r"Sewer hatch: leaves \((\d+)\+(\d+) parts\)", 6)
    m = re.search(r"leaves \((\d+)\+(\d+) parts\)", line or "")
    r.check("complete: each leaf turns with its frame, ribs and handle", m is not None and int(m.group(1)) >= 9 and int(m.group(2)) >= 9, line)
    line = r.wait_line(start, r"Sewer pallet: \d+ storage grid\(s\) of Hank's stand copied .* [1-9]\d* tiles", 6)
    r.check("complete: the stand under the hatch has Hank's storage grids", line is not None, line or pick(r.lines(start), "Sewer pallet"))
    found, _ = copies(a.slot, "palletstand/Container/Interaction", ROOM)
    r.check("complete: the stand's own pickup interaction stays behind", not found, len(found))
    found = r.wait_line(mark, r"Sewer hatch: leaves .*hook, cable and the dock .* found", 6)
    r.check("complete: the hatch finds its leaves, hook and dock", found is not None, found)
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

    # An empty bay hides the stand's prompt; a stand left without a message would draw the "<Message>" placeholder.
    umark = r.mark()
    r.cmd("baseddiag %s hatch" % SITE, wait=1.0)
    line = pick(r.lines(umark), "sewer pallet:")
    r.check("complete: the empty bay hides the stand's prompt", line is not None and re.search(r"use Disabled '[^'<]+'", line) is not None, line)

    shot(r, a.slot, "dock-alley-from-road", (35.0, 2.6, 74.0), (44.0, 0.1, 74.5), 70)
    shot(r, a.slot, "dock-hatch-top", (43.7, 2.4, 72.4), (43.7, 0.1, 74.5), 70)
    shot(r, a.slot, "dock-room-hoist", (41.0, -7.9, 76.8), (43.7, -7.4, 74.5), 75)
    shot(r, a.slot, "dock-room-from-door", (45.3, -7.6, 72.2), (43.9, -8.4, 75.2), 80)
    shot(r, a.slot, "dock-shaft-up", (42.6, -8.4, 72.6), (43.95, -6.2, 74.0), 80)

    # Held open from the console: the leaves swing up, then the hook comes down to the crates.
    mark = r.mark()
    r.cmd("baseddiag %s hatch open" % SITE, wait=1.0)
    time.sleep(6.0)
    r.cmd("baseddiag %s hatch" % SITE, wait=1.0)
    state = pick(r.lines(mark), "sewer hatch: leaves")
    r.check("open: the leaves are up and the hook is down", "leaves 1.00, hook 1.00" in state, state)
    shot(r, a.slot, "dock-open-alley", (40.5, 2.8, 74.0), (44.0, -.5, 74.0), 70)
    shot(r, a.slot, "dock-open-down", (43.95, 2.6, 72.6), (43.95, -6.0, 74.0), 70)
    shot(r, a.slot, "dock-open-room", (41.0, -7.9, 76.8), (43.95, -7.8, 74.0), 75)
    shot(r, a.slot, "dock-open-shaft-up", (42.6, -8.4, 72.6), (43.95, -6.2, 74.0), 80)
    mark = r.mark()
    r.cmd("baseddiag %s hatch bay" % SITE, wait=1.0)
    time.sleep(6.0)
    r.cmd("baseddiag %s hatch" % SITE, wait=1.0)
    state = pick(r.lines(mark), "sewer hatch: leaves")
    r.check("closed: the empty bay shuts the hatch again", "leaves 0.00, hook 0.00" in state, state)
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
    delivered = mark
    r.check("the delivery goes to the hatch", any("dockroute deliver" in l for l in r.lines(mark)), pick(r.lines(mark), "deliver"))

    moved, nearest, van_seen, opened, work = False, None, False, None, []
    checked_goods, used = None, None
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
            shot(r, a.slot, "dock-van-alley", (35.0, 2.6, 74.0), (46.0, 1.0, 74.0), 70)
        if van_seen and opened is None:
            opened = r.wait_line(delivered, r"Sewer hatch opens: a delivery van stands in the bay", 1)
            if opened is not None:
                time.sleep(5.5)
                shot(r, a.slot, "dock-van-open", (41.0, 2.8, 72.6), (44.5, .2, 74.0), 70)
                shot(r, a.slot, "dock-van-room", (41.0, -7.9, 76.8), (43.95, -7.8, 74.0), 75)
                shot(r, a.slot, "dock-van-down", (43.7, 1.75, 72.9), (44.1, -9.0, 74.2), 70)
                goods = r.wait_line(delivered, r"Sewer pallet: the stand shows [1-9]\d* piece", 4)
                checked_goods = goods
                # The stand opens the van's own storage for a player beside it.
                # West of the stand, off the handler's pickup point south of it; the camera leaves the last shot.
                s1(a.slot, "cam", "release")
                # A teleport straight into the dug-out room lifts the player out, so the player walks in from the office:
                # west through the old door, then north to the stand's east side, clear of the handler's pickup point.
                r.g.call("teleport", {"x": 49.0, "y": -8.9, "z": 72.3}, timeout_ms=8000)
                time.sleep(0.8)
                r.cmd("mxwalk 270 3.5", wait=2.5)
                r.cmd("mxwalk 0 2.4", wait=2.0)
                r.cmd("baseddiag %s hatch emptyhand" % SITE, wait=0.8)
                umark = r.mark()
                r.cmd("baseddiag %s hatch" % SITE, wait=1.0)
                line = pick(r.lines(umark), "sewer pallet:")
                r.check("van: the stand offers its labelled prompt", line is not None and re.search(r"use Default '[^'<]+'", line) is not None, line)
                where = r.g.call("player_position", {}, timeout_ms=8000)
                print("      at the stand: %s" % json.dumps(where.get("result") or where)[:160], flush=True)
                umark = r.mark()
                res = r.g.call("interact", {"query": "Based_SewerPallet"}, timeout_ms=8000)
                print("      interact: %s" % json.dumps(res.get("result") or res)[:200], flush=True)
                used = r.wait_line(umark, r"Sewer pallet: the van's storage opened from the stand", 4)
                # The menu must stay open beside the stand although the van is 9 m away.
                time.sleep(2.0)
                # Only the player walking off may close it early; the van driving off closes it on purpose.
                closed = r.wait_line(umark, r"Sewer pallet: (the menu closed;|the player walked)", 0.5)
                r.check("the van's menu stays open at the stand", used is not None and closed is None,
                        closed or pick(r.lines(umark), "the van left the bay") or "still open after 2 s")
                r.cmd("baseddiag %s hatch closemenu" % SITE, wait=0.8)
                back = r.wait_line(umark, r"Sewer pallet: (the menu closed|the van left the bay).*access limit is back at [\d.]+ m", 3)
                r.check("closing the menu gives the van its access limit back", back is not None, back)
                r.cmd("baseddiag %s hatch closemenu" % SITE, wait=0.8)
                r.g.call("teleport", {"x": 49.0, "y": -8.9, "z": 72.3}, timeout_ms=8000)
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
    r.check("the hatch opens for the van", opened is not None, opened)
    r.check("the pallet shows the van's goods", checked_goods is not None, checked_goods)
    r.check("the key at the pallet opens the van's storage", used is not None, used)
    taken = r.wait_line(delivered, r"Sewer pallet: goods left the van .* nearest worker .* ([\d.]+) m from the stand's pickup point", 2)
    m = re.search(r"([\d.]+) m from the stand's pickup point", taken or "")
    r.check("the handler takes the goods at the pallet below the hatch", m is not None and float(m.group(1)) < 1.5,
            taken or ("polled nearest %.2f m at %s" % nearest if nearest is not None else "no position"))
    r.check("the delivery ends on the rack", moved, pick(work, "racks hold"))
    empty = r.wait_line(delivered, r"Sewer pallet: (no van in the bay; the stand is empty|the stand shows 0 piece)", 90)
    r.check("the pallet is empty once the van is unloaded or gone", empty is not None, empty)
    s1(a.slot, "cam", "release")
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
