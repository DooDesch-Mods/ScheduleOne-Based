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

Needs Debug builds of MapExpansions and Based in a running test slot and a save that owns the Barn (`setowned barn`).

    python _wt-Based-barn/Tests/barn-checks.py --slot mptest2 [--stages order,frame,complete] [--only nav,zfight]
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
PHASES = {"order": "greenhouse:ordered", "frame": "greenhouse:greenhouse-frame", "complete": "greenhouse:complete"}
FLOOR = .3
WEST, EAST, SOUTH, NORTH = 182.70, 197.70, -26.50, -20.50
INSIDE_BARN = (189.5, .1, -11.0)
YARD_WEST, YARD_FAR = (181.0, 0, -19.5), (189.0, 0, -19.4)
CREW = {"order": ["foreman", "lumberjack"], "frame": ["foreman", "carpenter"], "complete": []}
SWITCH = (193.575, 1.60, -20.5)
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


def nav(c, stage):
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


def zfight(c, stage):
    if stage == "order":
        return
    lines = c.run("baseddiag site=barn zfight based_ 190 1.5 -22 22", "zfight done|usage", 60000)
    c.check("%s: z-fight check ran" % stage, any("zfight done" in l for l in lines), "" if any("zfight done" in l for l in lines) else lines[-3:])
    # A pair with a [box] compares bounds of parts whose mesh cannot be read, which is no drawn face.
    pairs = [l.strip() for l in lines if "baseddiag zfight: FAIL" in l and l.count("[mesh]") == 2]
    c.check("%s: no two faces in one plane" % stage, not pairs, "%d: %s" % (len(pairs), "\n        ".join(p[p.index("FAIL") + 5:][:330] for p in pairs[:12])) if pairs else "")


def s1(slot, *args):
    proc = subprocess.run([sys.executable, S1, "--slot", slot, *[str(a) for a in args]], capture_output=True, text=True)
    return proc.stdout + proc.stderr


def place(c, stage):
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


def wall(c, stage):
    if stage == "order":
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
    if stage != "complete":
        return
    at = "%.2f %.2f %.2f .5" % SWITCH
    for action in ("off", "on"):
        lines = c.run("mxswitch %s %s" % (at, action), "never", 2500)
        moved = sum("%s by 'copy:greenhouse-switch'" % action in l for l in lines)
        c.check("complete: the switch turns the three lamps %s" % action, moved >= 3, "" if moved >= 3 else [l.strip()[-200:] for l in lines[-6:]])


def litter(c, stage):
    if stage != "complete":
        return
    c.run("baseddiag site=barn litter drop ray.barn-greenhouse", "Construction litter for", 6000)
    now = next((l for l in c.run("baseddiag site=barn litter ray.barn-greenhouse", "in the rooms now", 5000) if "in the rooms now" in l), "")
    m = re.search(r"in the rooms now (-?\d+)", now)
    c.check("complete: the crew's trash lies in the rooms", bool(m) and int(m.group(1)) >= 8, now.strip()[-200:])


STEPS = {"nav": nav, "crew": crew, "grid": grid, "zfight": zfight, "place": place, "wall": wall, "lights": lights, "litter": litter}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--stages", default="order,frame,complete")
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
