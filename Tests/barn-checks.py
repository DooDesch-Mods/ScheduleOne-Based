"""
Scripted checks of the Barn's builds. One PASS or FAIL line per check, exit 0 only when all pass.

  enter    the stage stands and MapExpansions wrote no error and no failed navigation probe for it
  nav      from inside the barn a person's path reaches a 1 m net of points on the greenhouse's floor and ends on that
           floor, not on the game's old walking map over or under it; the yard outside keeps its way
  crew     the workers of the stage are visible
  grid     the greenhouse's grid ends at its walls (baseddiag gridedges)
  zfight   no two faces of the build lie in one plane (baseddiag zfight)
  place    the game's own placement ghost is valid in the greenhouse
  wall     a wall lamp can hang on the barn's south wall at both sides of the new opening (baseddiag aim, ghost)
  lights   the greenhouse's switch turns its three lamps off and on
  litter   the crew's trash of the finished build lies inside its rooms

The cellar's stages (cellar-order, cellar-dig, cellar-walls, cellar) run the same steps on the cellar; its order day also
checks the building's blocked aisle, and `closed` that nothing can be placed over or before the stair.

Needs Debug builds of MapExpansions and Based in a running test slot and a save that owns the Barn (`setowned barn`).

    python _wt-Based-barn/Tests/barn-checks.py --slot mptest2 [--stages order,frame,complete,cellar-order,cellar-dig,cellar-walls,cellar] [--only nav,zfight]
"""
import argparse
import os
import re
import subprocess
import sys
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "Workspace", "tools", "bridge"))
from s1 import Game  # noqa: E402

S1 = os.path.join(ROOT, "Workspace", "tools", "bridge", "s1.py")
PHASES = {"order": "greenhouse:ordered", "frame": "greenhouse:greenhouse-frame", "complete": "greenhouse:complete",
          "cellar-order": "cellar:ordered", "cellar-dig": "cellar:cellar-dig", "cellar-walls": "cellar:cellar-walls", "cellar": "cellar:complete",
          "dock": "dock:complete",
          "lean-order": "lean-to:ordered", "lean-frame": "lean-to:lean-to-frame", "lean-to": "lean-to:complete"}
FLOOR = .3
WEST, EAST, SOUTH, NORTH = 182.70, 197.70, -26.50, -20.50
INSIDE_BARN = (189.5, .1, -11.0)
YARD_WEST, YARD_FAR = (181.0, 0, -19.5), (189.0, 0, -19.4)
CREW = {"order": ["foreman", "lumberjack"], "frame": ["foreman", "carpenter"], "complete": [],
        "cellar-order": ["foreman"], "cellar-dig": ["foreman", "carpenter", "lumberjack"], "cellar-walls": ["foreman", "carpenter", "lumberjack"], "cellar": [],
        "dock": [], "lean-order": ["foreman", "lumberjack"], "lean-frame": ["foreman", "carpenter"], "lean-to": []}
CELLAR_FLOOR = -3.0
LEAN_FLOOR, LEAN_WEST, LEAN_EAST, LEAN_SOUTH, LEAN_NORTH = .1, 182.90, 200.90, -3.40, -.40
LEAN_SWITCH = (193.72, 1.40, -3.40)
# The table, the timber and the can that stand in the shed while its frame does.
LEAN_STANDING = [(184.9, -2.9, 188.2, -.8), (196.0, -2.2, 199.2, -.3), (188.2, -1.5, 189.6, -.3)]
CELLAR_SWITCH = (200.70, -1.70, -7.25)
# What the crew leaves standing in the cellar while it works, and the finished room's columns: west, south, east, north.
CELLAR_STANDING = {
    "cellar-dig": [(194.4, -15.3, 196.2, -14.0), (194.4, -10.3, 196.9, -7.9), (196.4, -14.2, 198.7, -12.4)],
    "cellar-walls": [(183.2, -9.4, 184.3, -6.5), (190.3, -12.1, 194.1, -10.1), (184.7, -11.0, 187.9, -8.4), (194.7, -17.2, 197.0, -16.0), (192.4, -17.9, 193.6, -16.5), (199.6, -9.3, 200.8, -6.8)]
                    + [(x - .55, z - .55, x + .55, z + .55) for x in (184.7, 187.0, 189.5, 194.4, 196.9, 199.4) for z in (-15.8, -11.1, -7.1)]
                    + [(x - .62, z - .62, x + .62, z + .62) for x in (187.45, 191.95, 196.45) for z in (-13.35, -8.85)],
    "cellar": [(x - .55, z - .55, x + .55, z + .55) for x in (187.45, 191.95, 196.45) for z in (-13.35, -8.85)]}
SWITCH = (193.57, 1.10, -20.5)
PLACE_SPOTS = [
    ("in the middle", 190.0, -22.0, 188.0, -23.5),
    ("in the south-west corner", 185.0, -24.0, 183.6, -25.6),
    ("in the south-east corner", 195.0, -24.0, 196.8, -25.6),
]


class Checks:
    def __init__(self, slot):
        for stream in (sys.stdout, sys.stderr):
            stream.reconfigure(encoding="utf-8", errors="replace")
        self.game, self.slot, self.failed, self.count = Game(slot), slot, 0, 0

    def run(self, command, until="", wait=1500):
        answer = self.game.run(command, until=until, max_wait_ms=wait) if until else self.game.run(command, max_wait_ms=wait)
        return [l["text"] for l in (answer.get("result") or {}).get("lines", [])]

    def check(self, name, ok, detail=""):
        self.count += 1
        self.failed += 0 if ok else 1
        print("%s  %s%s" % ("PASS" if ok else "FAIL", name, "" if ok and not detail else "  | " + str(detail)[:900]), flush=True)


def enter(c, stage):
    lines = c.run("baseddiag site=barn phase " + PHASES[stage],
                  "construction moved to|baseddiag: .*(not|no |unknown)|Exception", 90000)
    text = "\n".join(lines)
    c.check("%s: stage entered" % stage, "construction moved to" in text, "" if "construction moved to" in text else text[-600:])
    bad = [l.strip() for l in lines if "based_barn" in l and re.search(r"has no (complete path|navigation)|probe checks failed|failed|Exception|not below|skipped|holds no ground", l)]
    c.check("%s: MapExpansions built it without a warning" % stage, not bad, bad[:5] or "")
    time.sleep(3)


def path(c, a, b):
    lines = c.run("mxnav path %.2f %.2f %.2f %.2f %.2f %.2f" % (*a, *b), "mxnav path .*ms\\)", 3000)
    m = re.search(r"status=(\w+) corners=\d+ length=([\d.]+) m end=\((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\)", "\n".join(lines))
    return (m.group(1), float(m.group(2)), tuple(float(g) for g in m.groups()[2:])) if m else ("none", 0, (0, 0, 0))


def cellar_nav(c, stage):
    if stage == "cellar-order":
        return
    west, south, north = (194.7, -15.1, -7.6) if stage == "cellar-dig" else (183.2, -18.1, -4.1)
    bad, points = [], 0
    x = west + .5
    while x <= 200.7 - .4:
        z = south + .5
        while z <= north - .4:
            in_core = x > 198.8 and -13.0 < z < -8.3 or x > 198.8 and stage == "cellar-dig"
            standing = any(w <= x <= e and s <= z <= n for w, s, e, n in CELLAR_STANDING[stage])
            if not in_core and not standing:
                points += 1
                status, _, end = path(c, INSIDE_BARN, (x, CELLAR_FLOOR, z))
                if status == "none" or abs(end[1] - CELLAR_FLOOR) > .12 or abs(end[0] - x) + abs(end[2] - z) > .35:
                    bad.append("(%.1f %.1f) %s end (%.1f %.2f %.1f)" % (x, z, status, *end))
            z += 1.0
        x += 1.0
    c.check("%s: %d floor points reached from the barn" % (stage, points), not bad, "%d missed: %s" % (len(bad), "; ".join(bad[:14])) if bad else "")
    # The barn's floor round the shaft keeps its way, and no path walks over the opening.
    for name, a, b, most in (("round the stair to the loft's steps", (198.6, .1, -14.4), (200.0, .1, -6.8), 11), ("beside the stair", (198.6, .1, -13.4), (198.6, .1, -6.8), 8)):
        status, length, end = path(c, a, b)
        c.check("%s: the barn's floor is walkable %s" % (stage, name), status == "PathComplete" and length < most and abs(end[1] - .1) < .15, (status, length, end))
    status, length, _ = path(c, (200.05, .1, -13.6), (200.05, .1, -7.0))
    c.check("%s: nobody walks over the opening" % stage, status == "PathComplete" and length > 6.9, (status, length))


def lean_nav(c, stage):
    if stage == "lean-order":
        return
    bad, points = [], 0
    x = LEAN_WEST + .5
    while x <= LEAN_EAST - .4:
        for z in (LEAN_SOUTH + .5, (LEAN_SOUTH + LEAN_NORTH) / 2, LEAN_NORTH - .5):
            if stage == "lean-frame" and any(w <= x <= e and s <= z <= n for w, s, e, n in LEAN_STANDING):
                continue
            points += 1
            status, _, end = path(c, INSIDE_BARN, (x, LEAN_FLOOR, z))
            if status == "none" or abs(end[1] - LEAN_FLOOR) > .08 or abs(end[0] - x) + abs(end[2] - z) > .3:
                bad.append("(%.1f %.1f) %s end (%.1f %.2f %.1f)" % (x, z, status, *end))
        x += 1.0
    c.check("%s: %d floor points reached from the barn" % (stage, points), not bad, "%d missed: %s" % (len(bad), "; ".join(bad[:14])) if bad else "")
    status, length, _ = path(c, (192.77, .1, -4.6), (192.77, .1, -2.4))
    # mxnav prints whole metres; the straight way is 2.2 m.
    c.check("%s: the way through the doorway is straight" % stage, status == "PathComplete" and length <= 3, (status, length))


def dock_nav(c):
    text = "\n".join(c.run("mxproperty barn", "idle point 9", 4000))
    docks = re.findall(r"dock (\d+) '[^']*' guid (\S+), at \(([-\d.]+), ([-\d.]+), ([-\d.]+)\)", text)
    c.check("dock: the barn has three loading bays", len(docks) == 3 and abs(float(docks[2][2]) - 180.90) < .05 and abs(float(docks[2][4]) + 1.53) < .05, docks)
    idle = [(float(x), float(z)) for x, _, z in re.findall(r"idle point \d+ at \(([-\d.]+), ([-\d.]+), ([-\d.]+)\)", text)]
    c.check("dock: nobody waits on the new bay", len(idle) >= 10 and all(z < -6.4 for _, z in idle), idle)
    bad = []
    for x, z in idle:
        status, length, end = path(c, (180.6, 0, -11.0), (x, 0, z))
        if status != "PathComplete" or abs(end[0] - x) + abs(end[2] - z) > .3:
            bad.append((x, z, status, end))
    c.check("dock: every waiting place is reached from the barn doors", bool(idle) and not bad, bad)
    lines = c.run("baseddiag site=barn dockroute", "dockroute dock 2 guid", 6000)
    time.sleep(1)
    lines = [l.strip() for l in c.run("baseddiag site=barn dockroute", "never", 2500) if "dockroute" in l]
    third = next((i for i, l in enumerate(lines) if "dockroute dock 2 guid" in l), None)
    part = lines[third:] if third is not None else []
    wrong = [l[-220:] for l in part if "no Employee NavMesh" in l or "route none" in l or "PathInvalid" in l or "PathPartial" in l]
    c.check("dock: employees reach the third bay", bool(part) and not wrong, wrong or [l[-200:] for l in part[:6]])


def nav(c, stage):
    if stage.startswith("cellar"):
        return cellar_nav(c, stage)
    if stage.startswith("lean"):
        return lean_nav(c, stage)
    if stage == "dock":
        return dock_nav(c)
    if stage != "order":
        bad, points = [], 0
        x = WEST + .5
        while x <= EAST - .4:
            z = SOUTH + .5
            while z <= NORTH - .4:
                # The crew's table and stock stand inside while the frame does.
                blocked = stage == "frame" and (188.4 < x < 191.7 and -24.5 < z < -22.3 or 194.2 < x < 196.8 and -25.7 < z < -23.1)
                if not blocked:
                    points += 1
                    status, _, end = path(c, INSIDE_BARN, (x, FLOOR, z))
                    # The game asks whether the path ends within 1 m of the point (NPCMovement.CanGetTo), so a point on
                    # the thin strip of the old map that stays in the floor's height is reached by a partial path.
                    if status == "none" or abs(end[1] - FLOOR) > .08 or abs(end[0] - x) + abs(end[2] - z) > .3:
                        bad.append("(%.1f %.1f) %s end y %.2f" % (x, z, status, end[1]))
                z += 1.0
            x += 1.0
        c.check("%s: %d floor points reached from the barn" % (stage, points), not bad, "%d missed: %s" % (len(bad), "; ".join(bad[:14])) if bad else "")
    status, length, _ = path(c, YARD_WEST, YARD_FAR)
    c.check("%s: the strip between barn and greenhouse is walkable" % stage, status == "PathComplete" and length < 12, (status, length))


def crew(c, stage):
    c.run("settime 1200")
    text, want = "", CREW[stage]
    for _ in range(10):
        text = "\n".join(c.run("baseddiag site=barn workers", "worker diagnostics|stagecheck:.*vfx off-stage", 5000))
        seen = [w for w in ("foreman", "carpenter", "lumberjack") if re.search(r'"id":"based_barn_%s"[^\n]*"visible":true' % w, text)]
        if sorted(seen) == sorted(want):
            break
        time.sleep(4)
    c.check("%s: crew on site: %s" % (stage, ", ".join(want) or "nobody"), sorted(seen) == sorted(want), "" if sorted(seen) == sorted(want) else (seen, text[-500:]))


def grid(c, stage):
    if stage == "cellar":
        return cellar_grid(c)
    if stage == "lean-to":
        return lean_grid(c)
    if stage != "complete":
        return
    lines = c.run("baseddiag site=barn gridedges barn", "gridedges barn done", 20000)
    verdicts = [l.strip() for l in lines if re.search(r"gridedges grid \d+ '.*' (PASS|FAIL):", l)]
    mine = [v for v in verdicts if "greenhouse" in v.lower()]
    c.check("complete: the greenhouse's grid was checked", bool(mine), verdicts[:4] if not mine else "")
    for v in mine:
        numbers = re.search(r"grid (\d+) ", v).group(1)
        offs = [l.strip()[-220:] for l in lines if "gridedges grid %s " % numbers in l and re.search(r"off [-\d.]+ cm|reaches more than|goes on past", l)]
        # Trash on the floor (_Temp) is no wall. The floor runs on through the passage's end, which is the way in and has no tiles.
        real = [o for o in offs if not re.search(r"edge at \(19[23]\.\d+,[-\d.]+,-20\.500\) out \(-?0\.000,-?0\.000,1\.000\)", o)
                and "'_Temp/" not in o]
        ok = " PASS:" in v or bool(offs) and not real
        c.check("complete: the greenhouse's grid ends at its walls", ok, "" if ok else (v[-200:], real[:5]))


def lean_grid(c):
    lines = c.run("baseddiag site=barn gridedges barn", "gridedges barn done", 30000)
    verdicts = [l.strip() for l in lines if re.search(r"gridedges grid \d+ '.*' (PASS|FAIL):", l)]
    mine = [v for v in verdicts if "lean" in v.lower()]
    c.check("lean-to: the lean-to's grid was checked", bool(mine), verdicts[:6] if not mine else "")
    for v in mine:
        numbers = re.search(r"grid (\d+) ", v).group(1)
        offs = [l.strip()[-220:] for l in lines if "gridedges grid %s " % numbers in l and re.search(r"off [-\d.]+ cm|reaches more than|goes on past", l)]
        # The doorway to the barn has floor without tiles.
        # The end walls' surfaces lie 1 cm behind the last tile's line, so an item there keeps clear of the boards.
        real = [o for o in offs if "'_Temp/" not in o and "off 1.0 cm" not in o and not re.search(r"edge at \(19[23]\.\d+,[-\d.]+,-3\.400\)", o)]
        c.check("lean-to: the lean-to's grid ends at its walls", " PASS:" in v or bool(offs) and not real, (v[-200:], real[:6]))


def cellar_grid(c):
    lines = c.run("baseddiag site=barn gridedges barn", "gridedges barn done", 30000)
    verdicts = [l.strip() for l in lines if re.search(r"gridedges grid \d+ '.*' (PASS|FAIL):", l)]
    mine = [v for v in verdicts if "cellar" in v.lower()]
    c.check("cellar: the cellar's grid was checked", bool(mine), verdicts[:5] if not mine else "")
    for v in mine:
        numbers = re.search(r"grid (\d+) ", v).group(1)
        offs = [l.strip()[-220:] for l in lines if "gridedges grid %s " % numbers in l and re.search(r"off [-\d.]+ cm|reaches more than|goes on past", l)]
        # The landing at the foot of the stair and the strip before it are floor without tiles. A column is 40 cm wide
        # and stands in the middle of its 50 cm tile.
        real = [o for o in offs if "'_Temp/" not in o and not ("Block.column-" in o and "off 5.0 cm" in o) and not re.search(r"edge at \((19[89]|200)\.\d+,[-\d.]+,-([789]|1[0-4])\.\d+\)", o)]
        c.check("cellar: the cellar's grid ends at its walls", " PASS:" in v or bool(offs) and not real, (v[-200:], real[:6]))


def zfight(c, stage):
    if stage in ("order", "cellar-order", "lean-order", "dock"):
        return
    lines = c.run("baseddiag site=barn zfight " + ("based_barn_cellar 197 -1 -11 24 194.45 -3.05 -15.35 200.95 3 -7.35" if stage == "cellar-dig" else "based_barn_cellar 192 -1 -11 24 182.95 -3.05 -18.35 200.95 3 -3.85" if stage.startswith("cellar") else "based_barn_lean_to 192 1.5 -2 22 182.6 -.3 -3.39 201.2 5 1" if stage.startswith("lean") else "based_ 190 1.5 -22 22 165 -3 -45 215 14 -3.5"), "zfight done|usage", 60000)
    c.check("%s: z-fight check ran" % stage, any("zfight done" in l for l in lines), "" if any("zfight done" in l for l in lines) else lines[-3:])
    # A pair with a [box] compares bounds of parts whose mesh cannot be read, which is no drawn face.
    pairs = [l.strip() for l in lines if "baseddiag zfight: FAIL" in l and l.count("[mesh]") == 2]
    # The tops of the cellar's walls lie under the barn's own floor.
    pairs = [p for p in pairs if not re.search(r"facing \(-?0\.000,1\.000,-?0\.000\), at \([\d.]+,0\.0[0-8]", p)]
    c.check("%s: no two faces in one plane" % stage, not pairs, "%d: %s" % (len(pairs), "\n        ".join(p[p.index("FAIL") + 5:][:330] for p in pairs[:12])) if pairs else "")


def s1(slot, *args):
    proc = subprocess.run([sys.executable, S1, "--slot", slot, *[str(a) for a in args]], capture_output=True, text=True)
    return proc.stdout + proc.stderr


# (name, stand, aim) of spots in the finished cellar that take a pot, and over and before the stair that must not.
CELLAR_SPOTS = [
    ("in the middle", (190.0, -11.0), (189.7, -12.6)),
    ("in the south-east corner", (198.8, -16.2), (199.9, -17.3)),
    ("in the north-east corner", (198.8, -6.2), (199.9, -4.9)),
    ("beside the stair's wall", (197.4, -11.2), (198.7, -10.7)),
]
CLOSED_SPOTS = [("before the stair's head", (198.3, -14.8), (199.9, -13.3)), ("on the stair", (198.3, -11.6), (199.9, -11.0))]


def ghost(c, stand, aim, floor, aim_floor):
    s1(c.slot, "tp", stand[0], floor + 1, stand[1])
    s1(c.slot, "cam", "shot", "--eye", stand[0], floor + 1.785, stand[1], "--target", aim[0], aim_floor, aim[1], "--hud", "show", "--settle", "30", "--sight", "off", "--keep")
    return next((l.strip() for l in c.run("baseddiag ghost read", "ghost: valid", 4000) if "ghost: valid" in l), "no ghost line")


def cellar_place(c):
    c.run("baseddiag ghost hush")
    held = "\n".join(c.run("baseddiag ghost moisturepreservingpot", "ghost: (holding|gave)|Exception", 6000))
    c.check("cellar: a pot in hand", "ghost: holding" in held or "ghost: gave" in held, "" if "ghost:" in held else held[-300:])
    for name, stand, aim in CELLAR_SPOTS:
        verdict = ghost(c, stand, aim, CELLAR_FLOOR, CELLAR_FLOOR)
        c.check("cellar: a pot can stand %s" % name, "valid True" in verdict, "" if "valid True" in verdict else verdict[-300:])
    for name, stand, aim in CLOSED_SPOTS:
        verdict = ghost(c, stand, aim, .1, .1 if "before" in name else -.2)
        c.check("cellar: no pot can stand %s" % name, "valid False" in verdict, verdict[-300:])
    s1(c.slot, "cam", "release")
    c.run("baseddiag ghost drop")


LEAN_SPOTS = [
    ("at the west end", (185.0, -1.9), (183.6, -1.0)),
    ("at the east end", (198.8, -1.9), (200.2, -2.8)),
    ("under a window", (191.2, -2.4), (191.9, -.9)),
]


def lean_place(c):
    c.run("baseddiag ghost hush")
    held = "\n".join(c.run("baseddiag ghost moisturepreservingpot", "ghost: (holding|gave)|Exception", 6000))
    c.check("lean-to: a pot in hand", "ghost: holding" in held or "ghost: gave" in held, "" if "ghost:" in held else held[-300:])
    for name, stand, aim in LEAN_SPOTS:
        verdict = ghost(c, stand, aim, LEAN_FLOOR, LEAN_FLOOR)
        c.check("lean-to: a pot can stand %s" % name, "valid True" in verdict, "" if "valid True" in verdict else verdict[-300:])
    s1(c.slot, "cam", "release")
    c.run("baseddiag ghost drop")


def place(c, stage):
    if stage == "cellar":
        return cellar_place(c)
    if stage == "lean-to":
        return lean_place(c)
    if stage != "complete":
        return
    c.run("baseddiag ghost hush")
    held = "\n".join(c.run("baseddiag ghost moisturepreservingpot", "ghost: (holding|gave)|Exception", 6000))
    c.check("complete: a pot in hand", "ghost: holding" in held or "ghost: gave" in held, "" if "ghost:" in held else held[-300:])
    for name, px, pz, tx, tz in PLACE_SPOTS:
        s1(c.slot, "tp", px, FLOOR + 1, pz)
        s1(c.slot, "cam", "shot", "--eye", px, FLOOR + 1.785, pz, "--target", tx, FLOOR, tz, "--hud", "show", "--settle", "30", "--sight", "off", "--keep")
        verdict = next((l.strip() for l in c.run("baseddiag ghost read", "ghost: valid", 4000) if "ghost: valid" in l), "no ghost line")
        c.check("complete: a pot can stand %s" % name, "valid True" in verdict, "" if "valid True" in verdict else verdict[-300:])
    s1(c.slot, "cam", "release")
    c.run("baseddiag ghost drop")


# Points on the south wall's inside, free of posts, windows and the opening: (x, height).
WALL_SPOTS = [(186.6, 1.6), (188.3, 1.6), (191.1, 1.6), (194.2, 1.2), (195.6, 1.6)]


# In the lean-to stage: the barn's north wall from inside, then the shed's own walls: (name, stand x z, aim x y z).
LEAN_WALLS = [
    ("the barn's north wall", (186.6, -5.0), (186.6, 1.6, -3.50)),
    ("the barn's north wall by the doorway", (191.1, -5.0), (191.1, 1.6, -3.50)),
    ("the shed's north wall", (189.1, -2.0), (189.1, 1.6, -.385)),
    ("the shed's west wall", (184.4, -1.9), (182.885, 1.6, -1.9)),
    ("the shed's east wall", (199.4, -1.9), (200.915, 1.6, -1.9)),
]


def lean_wall(c):
    c.run("give modernwalllamp 1")
    for name, (px, pz), (x, y, z) in LEAN_WALLS:
        s1(c.slot, "tp", px, 1.1, pz)
        time.sleep(1)
        for _ in range(2):
            c.run("baseddiag aim %.3f %.2f %.3f - - modernwalllamp" % (x, y, z), "never", 1500)
            line = next((l for l in c.run("baseddiag ghost", "baseddiag ghost", 3000) if "baseddiag ghost" in l), "no ghost line")
            ok = "modernwalllamp" in line and "valid True" in line
            if ok:
                break
        c.check("lean-to: a lamp can hang on %s" % name, ok, "" if ok else line.strip()[-300:])
    c.run("baseddiag ghost drop")


def wall(c, stage):
    if stage == "lean-to":
        return lean_wall(c)
    if stage not in ("frame", "complete"):
        return
    c.run("give modernwalllamp 1")
    for x, y in WALL_SPOTS:
        s1(c.slot, "tp", x, 1.3, -17.0)
        time.sleep(1)
        # The first aim after a teleport can still turn the view of the frame before.
        for _ in range(2):
            c.run("baseddiag aim %.2f %.2f -18.50 - - modernwalllamp" % (x, y), "never", 1500)
            line = next((l for l in c.run("baseddiag ghost", "baseddiag ghost", 3000) if "baseddiag ghost" in l), "no ghost line")
            ok = "modernwalllamp" in line and "valid True" in line
            if ok:
                break
        c.check("%s: a lamp can hang on the south wall at x %.1f" % (stage, x), ok, "" if ok else line.strip()[-300:])
    c.run("baseddiag ghost drop")


def lights(c, stage):
    if stage not in ("complete", "cellar", "lean-to"):
        return
    here, name, lamps = {"complete": (SWITCH, "greenhouse-switch", 3), "cellar": (CELLAR_SWITCH, "cellar-switch", 9), "lean-to": (LEAN_SWITCH, "lean-to-switch", 6)}[stage]
    at = "%.2f %.2f %.2f .5" % here
    for action in ("off", "on"):
        lines = c.run("mxswitch %s %s" % (at, action), "never", 2500)
        moved = sum("%s by 'copy:%s'" % (action, name) in l for l in lines)
        c.check("%s: the switch turns its %d lamps %s" % (stage, lamps, action), moved >= lamps, "" if moved >= lamps else [l.strip()[-200:] for l in lines[-6:]])


def litter(c, stage):
    if stage not in ("complete", "cellar", "lean-to"):
        return
    build = {"complete": "ray.barn-greenhouse", "cellar": "ray.barn-cellar", "lean-to": "ray.barn-lean-to"}[stage]
    c.run("baseddiag site=barn litter drop " + build, "Construction litter for", 6000)
    now = next((l for l in c.run("baseddiag site=barn litter " + build, "in the rooms now", 5000) if "in the rooms now" in l), "")
    m = re.search(r"in the rooms now (-?\d+)", now)
    c.check(stage + ": the crew's trash lies in the rooms", bool(m) and int(m.group(1)) >= 8, now.strip()[-200:])


STEPS = {"nav": nav, "crew": crew, "grid": grid, "zfight": zfight, "place": place, "wall": wall, "lights": lights, "litter": litter}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--stages", default=",".join(PHASES))
    parser.add_argument("--only", default="")
    args = parser.parse_args()
    c = Checks(args.slot)
    for stage in args.stages.split(","):
        enter(c, stage)
        for name, step in STEPS.items():
            if not args.only or name in args.only.split(","):
                step(c, stage)
    print("%s barn checks: %d of %d failed" % ("FAIL" if c.failed else "PASS", c.failed, c.count))
    sys.exit(1 if c.failed else 0)


if __name__ == "__main__":
    main()
