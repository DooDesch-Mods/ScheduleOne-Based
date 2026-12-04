"""
Building in the finished motel cellar, the way a player places furniture: each room under the motel (the room under the
motel room and the room under the annex) has its own grid. The tiles cover the floor between the walls' main faces with
holes only where something stands; no tile is blocked; the grid's edges lie on the walls (distance per side); a bed and a
small storage rack fit in all four corners, along every wall every metre and in the middle, turned 0 and 90 degrees. A spot
whose footprint lies on a hole left for something standing there is reported as taken, not failed. A top-down shot of each
grid's tiles (light green free, red blocked) with the walls around, plus a brightened copy. Prints PASS/FAIL per check.

    python _wt-Based-secretd/tests/motel-cellar-build.py --slot mptest3 --shots _drafts/based-motelroom/build-r1
"""
import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
S1 = os.path.join(ROOT, "Workspace", "tools", "bridge", "s1.py")
sys.path.insert(0, os.path.join(ROOT, "Workspace", "tools", "bridge"))
from s1 import Game  # noqa: E402

SITE = "site=motelroom"
CELLAR_FLOOR = -2.4
ROWS, COLUMNS, TILE = 9, 11, .5
# Item ids to try in turn for each buildable.
BUILD_ITEMS = [("bed", "singlebed"), ("smallstoragerack",)]

# Per room: grid name part, grid's west and north edge (grid x runs south, y east), what stands on the floor, how far the
# visible wall stands in front of the collider the probe hits per side (cm; the annex room's liners have no collider,
# 4 cm of relief stand in front of the concrete), and the top-down camera. Walls count as flush within TOLERANCE_CM of the
# grid's edge; an edge where the floor runs on in the passage between the rooms is a doorway.
NORTH_SHIFT = -.09
ROOMS = [
    {
        "name": "room under the motel room", "grid": "motel-cellar.Grid", "west": -73.77, "north": 86.26,
        "stands": [("mattress", -73.85, 83.90, -72.95, 85.75), ("buckets", -73.78, 85.97 + NORTH_SHIFT, -73.07, 86.33 + NORTH_SHIFT),
                   ("Mr. Vance", -72.80, 85.45 + NORTH_SHIFT, -72.30, 86.30 + NORTH_SHIFT),
                   ("TV", -71.50, 85.94 + NORTH_SHIFT, -71.00, 86.39 + NORTH_SHIFT),
                   ("jar shelf", -70.70, 86.10 + NORTH_SHIFT, -69.30, 86.31), ("spoons and foil", -72.98, 83.42, -72.42, 83.78)],
        "liner": {"west": 0, "east": 0, "north": 0, "south": 0}, "cam": (-71.02, 84.01),
    },
    {
        "name": "room under the annex", "grid": "motel-cellar-annex", "west": -73.84, "north": 80.69,
        "stands": [("lower flight", -73.88, 79.92, -73.013, 80.70), ("hired hand", -70.85, 76.35, -70.35, 76.85)],
        "liner": {"west": 4, "east": 4, "north": 0, "south": 4}, "cam": (-71.09, 78.44),
    },
]
TOLERANCE_CM = 4.0
DOORWAY_X = (-69.95, -68.35)
SIDES = {(0, 1): "north", (0, -1): "south", (1, 0): "east", (-1, 0): "west"}
# Where the player waits while the camera looks from above: in the passage, out of both rooms.
PLAYER_PARK = (-69.1, CELLAR_FLOOR + 1.0, 81.2)


def tile_rect(room, x, y):
    west = room["west"] + y * TILE
    north = room["north"] - x * TILE
    return west, north - TILE, west + TILE, north


def stand_on(room, x, y):
    x0, z0, x1, z1 = tile_rect(room, x, y)
    for what, sx0, sz0, sx1, sz1 in room["stands"]:
        if min(x1, sx1) - max(x0, sx0) > .05 and min(z1, sz1) - max(z0, sz0) > .05:
            return what
    return None


def text_of(out):
    """The command's log lines as plain text, one per line, wherever the bridge result nests them."""
    texts = []

    def walk(node):
        if isinstance(node, dict):
            if isinstance(node.get("text"), str):
                texts.append(node["text"])
            for value in node.values():
                if isinstance(value, (dict, list)):
                    walk(value)
        elif isinstance(node, list):
            for value in node:
                walk(value)

    if isinstance(out, str):
        return out
    walk(out)
    return "\n".join(texts) if texts else json.dumps(out)


class Run:
    def __init__(self, slot, shots):
        self.g = Game(slot)
        self.slot = slot
        self.shots = shots
        self.failed = 0
        self.passed = 0

    def check(self, name, ok, detail=""):
        print("%s %s%s" % ("PASS" if ok else "FAIL", name, "" if ok else " | " + str(detail)[-500:].replace("\n", " ")), flush=True)
        if ok:
            self.passed += 1
        else:
            self.failed += 1
        return ok

    def console(self, command, until, wait_ms=30000):
        return text_of(self.g.run(command, until=until, max_wait_ms=wait_ms))

    def s1(self, *args):
        p = subprocess.run([sys.executable, S1, "--slot", self.slot, *map(str, args)], capture_output=True, text=True, encoding="utf-8", errors="replace")
        text = p.stdout
        start = text.find("{")
        try:
            return json.loads(text[start:]) if start >= 0 else {"error": (p.stdout + p.stderr)[-400:]}
        except ValueError:
            return {"error": text[-400:]}

    def shot(self, name, eye, target, fov):
        os.makedirs(self.shots, exist_ok=True)
        p = subprocess.run([sys.executable, S1, "--slot", self.slot, "cam", "shot", "--eye", *map(str, eye), "--target", *map(str, target),
                            "--fov", str(fov), "--hud", "hide", "--sight", "off", "--settle", "20"],
                           capture_output=True, text=True, encoding="utf-8", errors="replace")
        found = [json.loads('"%s"' % m) for m in re.findall(r'"path"\s*:\s*"((?:[^"\\]|\\.)+\.png)"', p.stdout)]
        if found and os.path.isfile(found[-1]):
            path = os.path.join(self.shots, name + ".png")
            shutil.copyfile(found[-1], path)
            print("shot %s" % name, flush=True)
            return path
        print("shot %s FAILED: %s" % (name, (p.stdout + p.stderr)[-200:]), flush=True)
        return None


GHOSTAT = re.compile(r"baseddiag ghostat: grid '[^']*' anchor (\d+),(\d+) rotation (-?\d+) item '([^']*)': valid (True|False), "
                     r"tiles x (-?\d+)\.\.(-?\d+) y (-?\d+)\.\.(-?\d+)([^\n]*)")
GHOSTAT_UNTIL = r"baseddiag ghostat: grid|baseddiag grid: no grid|no grid placement ghost|no footprint|Exception|usage"


def ghostat(run, room, gx, gy, rot):
    text = run.console("baseddiag ghostat %s %d %d %d" % (room["grid"], gx, gy, rot), GHOSTAT_UNTIL)
    m = GHOSTAT.findall(text)
    return (m[-1], text) if m else (None, text)


def spots(w, h):
    """Anchors (lowest grid x, lowest grid y) for a footprint w rows by h columns: corners, walls every metre, middle."""
    last_x, last_y = ROWS - w, COLUMNS - h
    out = {}

    def add(label, x, y):
        if 0 <= x <= last_x and 0 <= y <= last_y:
            out.setdefault((x, y), label)

    add("NW corner", 0, 0)
    add("NE corner", 0, last_y)
    add("SW corner", last_x, 0)
    add("SE corner", last_x, last_y)
    for y in list(range(0, last_y + 1, 2)) + [last_y]:
        add("north wall y%d" % y, 0, y)
        add("south wall y%d" % y, last_x, y)
    for x in list(range(0, last_x + 1, 2)) + [last_x]:
        add("west wall x%d" % x, x, 0)
        add("east wall x%d" % x, x, last_y)
    add("middle", last_x // 2, last_y // 2)
    return out


def check_room(run, room):
    name = room["name"]
    # Tiles: which exist, coverage, holes only under stands, none blocked.
    text = run.console("baseddiag gridtiles %s" % room["grid"], r"baseddiag gridtiles '[^']*': \d+ tiles|baseddiag grid: no grid|Exception")
    rows = {}
    for x, runs in re.findall(r"baseddiag gridtiles row (-?\d+): ([0-9,\-]+)", text):
        ys = set()
        for part in runs.split(","):
            a, _, b = part.partition("-")
            ys.update(range(int(a), int(b or a) + 1))
        rows[int(x)] = ys
    summary = re.findall(r"baseddiag gridtiles '[^']*': (\d+) tiles, (\d+) not buildable, yaw (-?\d+), world x (-?[\d.]+)\.\.(-?[\d.]+) z (-?[\d.]+)\.\.(-?[\d.]+)", text)
    if not run.check("%s: grid found" % name, bool(summary), text[-300:]):
        return
    count, blocked, yaw, wx0, wx1, wz0, wz1 = summary[-1]
    present = {(x, y) for x, ys in rows.items() for y in ys}
    outside = sorted(c for c in present if not (0 <= c[0] < ROWS and 0 <= c[1] < COLUMNS))
    missing = [(x, y) for x in range(ROWS) for y in range(COLUMNS) if (x, y) not in present]
    unexplained = [c for c in missing if stand_on(room, *c) is None]
    held = {}
    for c in missing:
        held.setdefault(stand_on(room, *c), []).append(c)
    print("info %s: %s tiles, yaw %s, tiles over x %s..%s z %s..%s; holes: %s" % (
        name, count, yaw, wx0, wx1, wz0, wz1, ", ".join("%s %d" % (k, len(v)) for k, v in held.items()) or "none"), flush=True)
    run.check("%s: grid is %dx%d tiles with nothing outside" % (name, ROWS, COLUMNS), not outside, outside[:6])
    run.check("%s: tiles missing only where something stands" % name, not unexplained,
              "holes without a stand: " + ", ".join("%d,%d" % c for c in unexplained[:12]))
    run.check("%s: no tile blocked" % name, blocked == "0", "%s not buildable" % blocked)

    # Edges: every outer edge of the grid lies on its wall's visible face. gridedges with no tolerance logs each wall's
    # distance (positive: the wall stands outside the edge); the liner's relief is taken off where it stands in front.
    text = run.console("baseddiag gridedges motelroom %s 0 0" % room["grid"], r"baseddiag gridedges motelroom done|Exception|no property")
    edge = re.compile(r"gridedges grid \d+ tile (\d+),(\d+) edge at \((-?[\d.]+),(-?[\d.]+),(-?[\d.]+)\) out \((-?[\d.]+),(-?[\d.]+),(-?[\d.]+)\): "
                      r"(wall '[^']*' off (-?[\d.]+) cm|floor '[^']*' goes on past the line|wall '[^']*' reaches more[^\n]*)")
    sides, bad, doorways = {}, [], 0
    for tx, ty, ex, _, ez, dx, _, dz, what, off in edge.findall(text):
        side = SIDES.get((round(float(dx)), round(float(dz))), "?")
        if off:
            visible = float(off) - room["liner"].get(side, 0)
            sides.setdefault(side, []).append(visible)
            if abs(visible) > TOLERANCE_CM:
                bad.append("%s edge of tile %s,%s at x %s z %s: %.1f cm" % (side, tx, ty, ex, ez, visible))
        elif "goes on past" in what and DOORWAY_X[0] < float(ex) < DOORWAY_X[1]:
            doorways += 1
        else:
            bad.append("%s edge of tile %s,%s at x %s z %s: %s" % (side, tx, ty, ex, ez, what[:60]))
    summary = re.findall(r"gridedges grid \d+ '[^']*' (?:PASS|FAIL): (\d+) outer edges, (\d+) at a wall", text)
    if not run.check("%s: wall edges measured" % name, bool(summary) and sides, text[-300:]):
        return
    for side, offs in sorted(sides.items()):
        print("info %s: %s wall %d edges, visible face %.1f..%.1f cm from the grid's edge, mean %.1f" % (
            name, side, len(offs), min(offs), max(offs), sum(offs) / len(offs)), flush=True)
    run.check("%s: all walls flush with the grid within %.0f cm (%s edges, %d at the passage)" % (name, TOLERANCE_CM, summary[-1][0], doorways),
              not bad, "; ".join(bad[:6]) + (" and %d more" % (len(bad) - 6) if len(bad) > 6 else ""))

    # Coverage: the floor between the visible wall faces against the grid's rectangle and against the tiles.
    mean = {side: sum(v) / len(v) / 100.0 for side, v in sides.items()}
    gx0, gx1, gz0, gz1 = float(wx0), float(wx1), float(wz0), float(wz1)
    fx0, fx1 = gx0 - max(0, mean.get("west", 0)), gx1 + max(0, mean.get("east", 0))
    fz0, fz1 = gz0 - max(0, mean.get("south", 0)), gz1 + max(0, mean.get("north", 0))
    floor = (fx1 - fx0) * (fz1 - fz0)
    grid_area = (gx1 - gx0) * (gz1 - gz0)
    stands = sum(max(0, min(fx1, s[3]) - max(fx0, s[1])) * max(0, min(fz1, s[4]) - max(fz0, s[2])) for s in room["stands"])
    tiles_area = len(present) * TILE * TILE
    print("info %s: floor between the visible wall faces %.2f x %.2f m = %.2f m2, grid %.2f m2 (%.0f%%), tiles %.2f m2 of %.2f m2 free floor (%.0f%%)" % (
        name, fx1 - fx0, fz1 - fz0, floor, grid_area, 100 * grid_area / floor, tiles_area, floor - stands, 100 * tiles_area / (floor - stands)), flush=True)
    run.check("%s: grid covers at least 97%% of the floor" % name, grid_area / floor >= .97, "%.0f%%" % (100 * grid_area / floor))

    # Placement: bed and small storage rack at the corners, along the walls and in the middle, turned 0 and 90.
    for item in BUILD_ITEMS:
        holding = None
        for candidate in item:
            text = run.console("baseddiag ghost %s" % candidate, r"baseddiag ghost: (holding|gave)|Unknown item|Exception|usage")
            if "baseddiag ghost: holding" in text:
                holding = candidate
                break
        if not run.check("%s: %s in hand" % (name, item[0]), holding is not None, "none of %s" % (item,)):
            continue
        time.sleep(1.0)
        for rot in (0, 90):
            probe, text = ghostat(run, room, 0, 0, rot)
            if not run.check("%s: %s footprint at rotation %d" % (name, holding, rot), probe is not None, text[-300:]):
                continue
            w = int(probe[6]) - int(probe[5]) + 1
            h = int(probe[8]) - int(probe[7]) + 1
            taken, refused = [], []
            for (gx, gy), label in spots(w, h).items():
                cover = [stand_on(room, x, y) for x in range(gx, gx + w) for y in range(gy, gy + h)]
                by = sorted({c for c in cover if c})
                if by:
                    taken.append("%s (%s)" % (label, ", ".join(by)))
                    continue
                probe, text = ghostat(run, room, gx, gy, rot)
                ok = probe is not None and probe[4] == "True"
                if not ok:
                    refused.append("%s at %d,%d: %s" % (label, gx, gy, (probe[9].strip(" ,.") if probe else text[-160:])))
                run.check("%s: %s %dx%d tiles at rotation %d, %s" % (name, holding, w, h, rot, label), ok, refused[-1] if refused else "")
            if taken:
                print("info %s: %s at rotation %d, taken by what stands there: %s" % (name, holding, rot, "; ".join(taken)), flush=True)
        run.console("baseddiag ghost drop", r"baseddiag ghost: hands free|Exception")

    # Top-down picture of the grid's tiles with the walls around.
    if run.shots:
        text = run.console("baseddiag gridshow %s" % room["grid"], r"baseddiag gridshow '[^']*': \d+ quads|baseddiag grid: no grid|Exception")
        run.check("%s: grid overlay shown" % name, "quads" in text, text[-200:])
        for line in re.findall(r"baseddiag gridshow '[^']*': ([^\n]*)", text):
            print("info %s: overlay %s" % (name, line), flush=True)
        run.s1("tp", *PLAYER_PARK)
        cx, cz = room["cam"]
        path = run.shot("top-%s" % room["grid"].split(".")[0], (cx, .25, cz), (cx, CELLAR_FLOOR, cz + .02), 100)
        if path:
            try:
                from PIL import Image, ImageEnhance
                bright = os.path.join(run.shots, "_bright")
                os.makedirs(bright, exist_ok=True)
                ImageEnhance.Brightness(Image.open(path).convert("RGB")).enhance(2.2).save(os.path.join(bright, os.path.basename(path)))
            except Exception as e:
                print("warn brightened copy failed: %s" % e, flush=True)
        run.console("baseddiag gridshow off", r"baseddiag gridshow: \d+ quads removed|Exception")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--shots", default="")
    args = parser.parse_args()
    run = Run(args.slot, os.path.abspath(args.shots) if args.shots else "")

    text = run.console("baseddiag %s phase cellar:complete" % SITE, "construction moved to|already|Exception|not")
    run.check("enter cellar:complete", "construction moved to" in text or "already" in text, text[-300:])
    run.s1("time", "2100")
    time.sleep(4)
    for room in ROOMS:
        run.s1("tp", room["cam"][0], CELLAR_FLOOR + 1.0, room["cam"][1])
        time.sleep(1.5)
        check_room(run, room)
    run.s1("cam", "release")
    print("BUILD DONE: %d passed, %d failed" % (run.passed, run.failed), flush=True)
    return 1 if run.failed else 0


if __name__ == "__main__":
    sys.exit(main())
