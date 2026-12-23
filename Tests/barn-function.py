"""In-game check of the finished Barn as a furnished base: PASS or FAIL per check.

    python Tests/barn-function.py --slot mptestN [--save 5] [--reloads 1] [--seconds 720]

A supplies rack in the cellar, two pots in the greenhouse, a drying rack and a packaging station in the lean-to. A botanist
carries soil and seeds up to the pots and weed onto the drying rack; a handler carries deliveries from all three bays down
to the rack and baggies up to the station. A tracker follows both and reports warps, stalls and floor changes.

Needs Debug builds of MapExpansions (`mxreach`) and Based (`baseddiag`) and a save whose player owns the Barn. Uses
MapExpansions' Tests/employee-reach.py and Tests/storageunit-function.py for the console helpers.
"""
import argparse
import importlib.util
import os
import re
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
CODE, SITE = "barn", "site=barn"
VEC = r"\((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\)"
TILE = .5
# item, room, tile in the room's grid. The cellar's rack comes first: the setup command gives the botanist the first rack.
FURNITURE = [("smallstoragerack", "cellar", (13, 5)), ("plasticpot", "greenhouse", (10, 4)), ("plasticpot", "greenhouse", (16, 4)),
             ("dryingrack", "lean-to", (24, 2)), ("packagingstation", "lean-to", (10, 2))]
# west, south, east, north, floor
ROOMS = {"greenhouse": (182.7, -26.6, 201.0, -21.4, .2), "cellar": (182.9, -18.6, 201.1, -3.4, -3.0), "lean-to": (182.8, -3.5, 201.0, -.3, .1)}
STATES = {"greenhouse": "based_barn_greenhouse/barn-greenhouse", "cellar": "based_barn_cellar/barn-cellar", "lean-to": "based_barn_lean_to/barn-lean-to"}
BAYS = 3


def load(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def room_of(x, y, z):
    for name, (west, south, east, north, floor) in ROOMS.items():
        if west <= x <= east and south <= z <= north and floor - .3 < y < floor + 2.5:
            return name
    return None


def contents(run, part):
    """(room, what) per placed object in the new rooms whose id contains part."""
    found = []
    for l in run.cmd("baseddiag %s contents %s" % (SITE, part), wait=1.0):
        m = re.search(r"baseddiag contents: (\S+) at " + VEC + r" (?:up|down): (.*)$", l.strip())
        if m:
            room = room_of(*(float(m.group(i)) for i in (2, 3, 4)))
            if room:
                found.append((room, m.group(5)))
    return found


def pots(run):
    found = [c for c in contents(run, "pot") if c[0] == "greenhouse"]
    soiled = [c for c in found if float((re.search(r"soil ([\d.]+)", c[1]) or [0, "0"])[1]) > 0]
    return found, soiled, [c for c in found if "plant none" not in c[1]]


def baggies(run):
    return sum(int(m.group(1)) for c in contents(run, "packagingstation") if c[0] == "lean-to" for m in [re.search(r"packaging baggie x(\d+)", c[1])] if m)


def soil_in_cellar(run):
    return sum(int(n) for c in contents(run, "smallstoragerack") if c[0] == "cellar" for n in re.findall(r"soil x(\d+)", c[1]))


def reach_rows(run):
    rows = []
    for l in run.cmd("mxreach %s" % CODE, wait=3.0):
        m = re.search(r"mxreach:   (\S+) at " + VEC, l)
        if m and "on expansion tiles" in l and "vanilla reach" in l:
            rows.append((m.group(1), room_of(*(float(m.group(i)) for i in (2, 3, 4))), "vanilla reach yes" in l, l.strip()[-200:]))
        if re.search(r"\d expansion tiles:", l):
            rows.append(("tiles", None, " 0 without a path" in l, l.strip()[-260:]))
    return rows


def check_base(run, label):
    rows = reach_rows(run)
    have = [(r[0], r[1]) for r in rows]
    run.check("%s: the furniture stands in its rooms" % label, all(have.count(w) >= [(f[0], f[1]) for f in FURNITURE].count(w) for w in {(f[0], f[1]) for f in FURNITURE}), have)
    bad = [r[3] for r in rows if not r[2]]
    run.check("%s: employees reach every object and every new tile" % label, bool(rows) and any(r[0] == "tiles" for r in rows) and not bad, bad[:4] or "")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--save", type=int, default=5)
    ap.add_argument("--reloads", type=int, default=1)
    ap.add_argument("--seconds", type=int, default=720)
    args = ap.parse_args()
    reach = load("employee_reach", os.path.join(ROOT, "MapExpansions", "Tests", "employee-reach.py"))
    unit = load("storageunit_function", os.path.join(HERE, "storageunit-function.py"))
    run, pick = reach.Run(args.slot), reach.pick

    run.cmd("setowned %s" % CODE, wait=2.0)
    run.cmd("settime 0800", wait=1.0)
    begin = run.mark()
    # Whatever the save has standing in the barn would take the employees' work, and a rack before a new doorway shuts it.
    run.cmd("mxreach clear %s -10 -10 80 80" % CODE, wait=3.0)
    for build in ("greenhouse", "cellar", "dock", "lean-to"):
        log = run.cmd("baseddiag %s phase %s:complete" % (SITE, build), wait=8.0)
        run.check("the %s is complete" % build, any("construction moved to" in l for l in log), pick(log, "baseddiag"))
    grids = {}
    path, _ = begin
    for l in run.lines((path, 0)):
        for room, extension in STATES.items():
            m = re.search(r"property extension: '" + extension + r"' built grid (\d+) of", l)
            if m:
                grids[room] = int(m.group(1))
    if not run.check("each room has its own floor grid", len(grids) == len(STATES) == len(set(grids.values())), grids):
        return run.summary()

    run.cmd("addemployee botanist %s" % CODE, wait=5.0)
    run.cmd("addemployee handler %s" % CODE, wait=5.0)
    log = run.cmd("mxreach place %s locker old" % CODE, wait=2.0)
    run.check("a locker stands in the barn", "built locker" in pick(log, "mxreach place"), pick(log, "mxreach place"))
    for item, room, (x, y) in FURNITURE:
        log = run.cmd("mxreach at %s %s %d %d 0 %d" % (CODE, item, x, y, grids[room]), wait=2.0)
        run.check("built %s in the %s" % (item, room), any("mxreach at: built " + item in l for l in log), pick(log, "mxreach at"))
    log = run.cmd("mxreach setup %s wing" % CODE, wait=2.0)
    run.check("the botanist's supplies are the rack in the cellar", "on expansion tiles" in pick(log, "mxreach setup:"), pick(log, "mxreach setup:"))
    run.check("the handler has a locker and is paid", "locker none" not in pick(log, "setup: handler") and bool(pick(log, "setup: handler")), pick(log, "setup: handler"))
    log = run.cmd("baseddiag %s dockroute route" % SITE, wait=1.0)
    run.check("the handler gets a route from each bay to the rack", all(any("route from dock %d " % d in l and "to shelf" in l for l in log) for d in range(BAYS)), pick(log, "dockroute route"))
    check_base(run, "furnished")

    for label, item, count in (("weed", "ogkush", 10), ("soil", "longlifesoil", 4), ("seeds", "ogkushseed", 4), ("baggies", "baggie", 10)):
        reply = pick(run.cmd("mxreach stock %s %s %d" % (CODE, item, count), wait=1.0), "mxreach stock")
        run.check("%s put into the rack in the cellar" % label, "put %d %s" % (count, item) in reply and "on expansion tiles" in reply, reply)
    log = run.cmd("baseddiag %s route smallstoragerack down packagingstation up baggie" % SITE, wait=1.0)
    run.check("the handler gets a route from the cellar to the station in the lean-to", any("baseddiag route:" in l and "filter baggie" in l for l in log), pick(log, "baseddiag route"))

    mark = run.mark()
    run.cmd("baseddiag %s track %d" % (SITE, args.seconds + 120), wait=1.0)
    before, dried_before = soil_in_cellar(run), unit.wing_drying(run.cmd("mxreach work %s" % CODE, wait=1.0))
    log = run.cmd("baseddiag dock inspect %s" % CODE, wait=1.0)
    shops = [int(m.group(1)) for l in log for m in [re.search(r"dock shop index=(\d+) name='.*?' vehicle=True", l)] if m]
    if run.check("three shops with a delivery vehicle", len(shops) >= BAYS, shops):
        for dock, shop in enumerate(shops[:BAYS]):
            log = run.cmd("baseddiag %s dockroute deliver %d soil %d" % (SITE, shop, dock), wait=1.0)
            run.check("soil ordered to bay %d" % (dock + 1), any("dockroute deliver" in l and "dock %d" % dock in l for l in log), pick(log, "deliver"))

    end = time.time() + args.seconds
    while True:
        work = run.cmd("mxreach work %s" % CODE, wait=1.0)
        dried, soil = unit.wing_drying(work), soil_in_cellar(run)
        _, soiled, planted = pots(run)
        bags = baggies(run)
        # Each delivery holds five bags, and each soiled pot may have used one.
        moved = soil + len(soiled) >= before + 5 * BAYS
        if moved and len(soiled) == len(planted) == 2 and bags > 0 and dried > dried_before or time.time() > end:
            break
        time.sleep(10)
    run.check("the botanist poured the cellar's soil into both pots", len(soiled) == 2, [c[1] for c in pots(run)[0]])
    run.check("and sowed both", len(planted) == 2, [c[1] for c in pots(run)[0]])
    run.check("and hung weed on the drying rack in the lean-to", dried > dried_before, (dried_before, dried))
    run.check("the handler carried the deliveries of all three bays into the cellar", moved, (before, soil, len(soiled)))
    run.check("and baggies up to the station in the lean-to", bags > 0, contents(run, "packagingstation"))

    run.cmd("baseddiag %s track stop" % SITE, wait=2.0)
    summary, traced = {}, []
    for _ in range(6):
        traced = run.lines(mark)
        for l in traced:
            m = re.search(r"baseddiag track: summary (.+?): \d+ samples.*floor changes (\d+), warps (\d+), falls (\d+), .*stalls (\d+),", l)
            if m:
                summary[m.group(1)] = dict(changes=int(m.group(2)), warps=int(m.group(3)), falls=int(m.group(4)), stalls=int(m.group(5)))
        if summary:
            break
        time.sleep(1)
    for kind in ("Botanist", "Packager"):
        name, s = next(((n, v) for n, v in summary.items() if "(" + kind + ")" in n), (kind, None))
        first = name.split(" (")[0]
        run.check("%s walked the cellar stair up and down" % name, s is not None and s["changes"] >= 2, s)
        run.check("%s never jumped" % name, s is not None and s["warps"] == s["falls"] == 0, [l.strip()[-200:] for l in traced if "track: " + first in l and "jumped" in l][:4] or s)
        run.check("%s never stood still while walking" % name, s is not None and s["stalls"] == 0, [l.strip()[-240:] for l in traced if "track: " + first in l and "stall" in l][:4] or s)
        warped = [l.strip()[-200:] for l in traced if "Warping " + first in l]
        run.check("the game never put %s back on the NavMesh" % first, not warped, warped[:4])

    # The game saves a route filter as item ids and loads it as GUIDs, which stops the load; so it goes first.
    run.cmd("baseddiag %s route unfilter" % SITE, wait=1.0)
    for n in range(1, args.reloads + 1):
        if not run.check("reload %d ready" % n, unit.reload(run, args.save)):
            break
        time.sleep(5)
        check_base(run, "reload %d" % n)
        found, _, now = pots(run)
        run.check("reload %d: the pots hold their plants" % n, len(found) == 2 and len(now) >= len(planted), [c[1] for c in found])
        run.check("reload %d: the station holds the baggies" % n, baggies(run) >= bags, (bags, baggies(run)))
    return run.summary()


if __name__ == "__main__":
    sys.exit(main())
