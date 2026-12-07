"""
Generic geometry checks of every Motel Room build stage (ported from bungalow-checks.py), in build order A, B, C:

  grid    every outer edge of every placement grid of the property 'motelroom' lies on a wall's face or at a floor's
          end (baseddiag gridedges). A wall off the line or a gap row against a wall fails.
  zfight  no two faces of different parts lie in one plane around the build of the stage: the annex with its porch, the
          back room or the dock, each scanned at its own centre and radius (baseddiag zfight). A pair of two read meshes
          fails; a pair with a side that stands in as its bounds ([box]) fails from 100 cm2. A pair in ZFIGHT_ALLOWED
          (with its reason) and a pair with the save's own furniture are listed as INFO.
  place   the game's own placement ghost is valid on the tiles along every annex wall, aimed from the player's eye.

Needs Debug builds of MapExpansions and Based in a running test slot and a save where the player owns the motel room.
Uses MapExpansions' Tests/employee-reach.py for the console helpers.

    python _wt-Based-motelroom/Tests/motelroom-checks.py [--slot mptest] [--only grid,zfight,place]
        [--mapexpansions _wt-MapExpansions-copycut]
"""
import argparse
import importlib.util
import os
import re
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
S1 = os.path.join(HERE, "..", "..", "Workspace", "tools", "bridge", "s1.py")
SITE = "site=motelroom"
CODE = "motelroom"
# upgrade prefix ("" = the annex): phases in build order, and the centre (x, y, z) and radius of that build's z-fight
# scan. Each scan covers its own build with a margin, as the acceptance specs do (zfightAt in Tests/acceptance):
#   annex      x -74.23..-65.53 (walls to the deck), z 74.0..81.67 (porch to the breakthrough), y 0..4
#   back room  x -81.09..-73.89, z 81.30..87.02, y -3.6 (post feet on the slope)..3.52 (roof)
#   dock       bay x -61.9..-58.8, z 81.0..87.2, the sign on Donna's office wall at z 78.82, y 0..2
BUILDS = [
    # "ordered" changes nothing at the room: its grid result is the vanilla one the allow-list stands for.
    ("", ["ordered", "annex-walls", "complete"], (-70.0, 1.5, 78.3, 8.0)),
    ("backroom:", ["backroom-walls", "complete"], (-77.6, 0.5, 84.2, 8.0)),
    ("dock:", ["complete"], (-60.4, 0.5, 83.5, 6.0)),
]
ZFIGHT_FILTER = "based_motel"
# Placement spots along the annex walls (inner faces x -73.89 / -67.893, z 75.94 / 80.69, floor 0.72):
# (name, player x, z, target x, z).
FLOOR = .72
PLACE_SPOTS = [
    ("annex west wall", -72.4, 78.3, -73.6, 78.3),
    ("annex north wall", -71.5, 79.0, -71.5, 80.4),
    ("annex south wall", -71.0, 77.3, -71.0, 76.2),
    ("annex north-west corner", -72.5, 79.2, -73.6, 80.4),
    ("annex south-west corner", -72.5, 77.4, -73.6, 76.2),
]
PLACE_ITEM = "smallstoragerack"


def load_reach(root):
    path = os.path.join(root, "Tests", "employee-reach.py")
    spec = importlib.util.spec_from_file_location("employee_reach", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def player_item(line):
    """Furniture the save holds in the property stands on the grid; the probe meets it where a wall would be."""
    return "Contents Container/" in line


# Grid edges that are no wall off its line, each with its reason: (x0, z0, x1, z1, parts, most cm off the line or None,
# why). An edge is allowed when it lies in the box and the probe met one of the parts; anything else at the same spot
# still fails.
GRID_ALLOWED = [
    (-68.91, 82.14, -67.87, 83.68, ("MotelRoom/InteriorColliders/Cube'", "InteriorColliders/Cube (3)'", "end-wall-east"), None,
     "vanilla grid notch in the room (rows 6-8, cols 10-11): the floor runs on past it, and row 9 is 50 cm deep, so the "
     "probe 60 cm in starts inside the room's north wall"),
    (-67.91, 86.39, -67.87, 86.43, ("MotelRoom/Colliders/Cube (1)'",), None, "vanilla grid corner at the front wall"),
    (-69.91, 81.64, -68.37, 81.68, ("MotelRoom/InteriorColliders/Cube'", "gap-threshold-collision"), None,
     "the room's floor runs on through the breakthrough into the annex"),
    (-69.91, 80.92, -68.37, 80.96, ("Copies/InteriorColliders/Cube'", "gap-threshold-collision"), None,
     "the annex floor runs on through the breakthrough into the room"),
    (-74.41, 82.14, -73.87, 84.18, ("back-wall-sill", "gap-threshold-collision", "boards-collision"), None,
     "the floor runs on through the back room's doorway; its 34 cm wall holds no tile"),
    (-74.41, 81.64, -74.37, 86.68, ("wall-east", "back-wall-south", "back-wall-north"), 17.0,
     "the vanilla wall's face at x -74.24 lies 15 cm off the room's 0.5 m grid, which the back room's grid continues"),
]


def allowed_edge(line):
    m = re.search(r"edge at \((-?[\d.]+),-?[\d.]+,(-?[\d.]+)\)", line)
    if not m:
        return None
    x, z = float(m.group(1)), float(m.group(2))
    off = re.search(r"off (-?[\d.]+) cm", line)
    for x0, z0, x1, z1, parts, cap, why in GRID_ALLOWED:
        if not (x0 <= x <= x1 and z0 <= z <= z1 and any(p in line for p in parts)):
            continue
        if cap is not None and (not off or abs(float(off.group(1))) > cap):
            continue
        return why
    return None


# Plane pairs that are no flicker of ours, each with its reason: (substrings both found in the pair line, why).
ZFIGHT_ALLOWED = [
    (("state cut Quad", "state cut Interior"),
     "vanilla decal 'Decals 0001' on the room's back wall lies as close to the wall as vanilla has it; the cut only makes "
     "both meshes readable"),
]


def allowed_pair(line):
    return next((why for parts, why in ZFIGHT_ALLOWED if all(p in line for p in parts)), None)


def grids(run, pick, label):
    log = run.cmd("baseddiag %s gridedges %s" % (SITE, CODE), wait=4.0)
    verdicts = [l.strip()[-240:] for l in log if re.search(r"baseddiag gridedges grid \d+ '.*' (PASS|FAIL):", l)]
    for l in log:
        if re.search(r"baseddiag gridedges grid \d+ '.*': \d+ tiles, origin", l):
            print("INFO  %s: %s" % (label, l.strip()[-200:]), flush=True)
    done = pick(log, "baseddiag gridedges %s done" % CODE)
    run.check("%s: grid check ran" % label, bool(done) and bool(verdicts), done or "no gridedges summary")
    for v in verdicts:
        grid = re.search(r"grid (\d+) '([^']*)'", v)
        name = "%s: grid %s '%s' edges on the lines" % (label, grid.group(1), grid.group(2)) if grid else label + ": grid"
        offs = [l.strip() for l in log if grid and ("gridedges grid %s " % grid.group(1)) in l and
                re.search(r"off [-\d.]+ cm|reaches more than|goes on past", l)]
        real = [o for o in offs if not player_item(o) and not allowed_edge(o)]
        for o in offs:
            if player_item(o):
                print("INFO  %s: the save's own furniture, not a wall: %s" % (label, o[-160:]), flush=True)
            elif allowed_edge(o):
                print("INFO  %s: %s: %s" % (label, allowed_edge(o), o[-160:]), flush=True)
        run.check(name, " PASS:" in v or (offs and not real), [o[-200:] for o in real[:6]] or v)


def zfight(run, pick, label, centre):
    log = run.cmd("baseddiag %s zfight %s %.1f %.1f %.1f %.1f" % ((SITE, ZFIGHT_FILTER) + tuple(centre)), wait=6.0)
    done = pick(log, "baseddiag zfight done")
    run.check("%s: z-fight check ran" % label, bool(done), done or "no zfight summary")
    pairs = [l.strip()[l.strip().index("FAIL") + 5:] for l in log if "baseddiag zfight: FAIL" in l]
    real = []
    for p in pairs:
        area = re.search(r"(\d+) cm", p)
        if player_item(p):
            print("INFO  %s: the save's own furniture: %s" % (label, p[-260:]), flush=True)
        elif allowed_pair(p):
            print("INFO  %s: %s: %s" % (label, allowed_pair(p), p[-260:]), flush=True)
        elif p.count("[mesh]") < 2 and area and int(area.group(1)) < 100:
            print("INFO  %s: bounds pair under 100 cm2: %s" % (label, p[-260:]), flush=True)
        else:
            real.append(p[-260:])
    run.check("%s: no two faces in one plane" % label, not real, real[:8] + (["... %d more" % (len(real) - 8)] if len(real) > 8 else []))


def s1(slot, *args):
    proc = subprocess.run([sys.executable, S1, "--slot", slot, *[str(a) for a in args]], capture_output=True, text=True)
    return proc.returncode, proc.stdout + proc.stderr


def place(run, slot):
    run.cmd("baseddiag ghost hush", wait=1.0)
    log = run.cmd("baseddiag ghost %s" % PLACE_ITEM, wait=2.0)
    held = any("baseddiag ghost: holding" in l or "baseddiag ghost: gave" in l for l in log)
    run.check("ghost: %s in hand" % PLACE_ITEM, held, [l.strip()[-160:] for l in log if "baseddiag ghost" in l][-2:])
    if not held:
        return
    for name, px, pz, tx, tz in PLACE_SPOTS:
        s1(slot, "tp", px, round(FLOOR + 1.0, 3), pz)
        code, out = s1(slot, "cam", "shot", "--eye", px, round(FLOOR + 1.785, 3), pz, "--target", tx, FLOOR, tz,
                       "--hud", "show", "--settle", "30", "--sight", "off", "--keep")
        read = run.cmd("baseddiag ghost read", wait=1.5)
        verdict = next((l.strip() for l in read if "baseddiag ghost: valid" in l), "")
        run.check("ghost valid at the %s" % name, "valid True" in verdict, verdict[-260:] or ("no ghost line; cam %d %s" % (code, out[-160:])))
    s1(slot, "cam", "release")
    run.cmd("baseddiag ghost drop", wait=1.0)


def stage(run, prefix, phase):
    log = run.cmd("baseddiag %s phase %s%s" % (SITE, prefix, phase), wait=10.0)
    ok = any("construction moved to" in l for l in log)
    failed = next((l.strip()[-240:] for l in log if "' failed" in l and "based_motel" in l), "")
    run.check("%s%s: state applied" % (prefix, phase), ok and not failed,
              failed or next((l.strip()[-200:] for l in log if "baseddiag" in l), "no reply"))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--only", default="grid,zfight,place")
    ap.add_argument("--here", action="store_true", help="check the state the save stands in, without phase changes")
    ap.add_argument("--mapexpansions", default=os.path.join(HERE, "..", "..", "_wt-MapExpansions-copycut"),
                    help="MapExpansions checkout whose Tests/employee-reach.py is used")
    args = ap.parse_args()
    only = set(args.only.split(","))
    reach = load_reach(args.mapexpansions)
    run, pick = reach.Run(args.slot), reach.pick

    run.cmd("settime 1200", wait=1.0)
    if args.here:
        if "grid" in only:
            grids(run, pick, "as is")
        if "zfight" in only:
            # The save's state may hold any of the builds; each build's own scan runs.
            for prefix, _, centre in BUILDS:
                zfight(run, pick, "as is, %s" % (prefix.rstrip(":") or "annex"), centre)
        if "place" in only:
            place(run, args.slot)
        return run.summary()
    # From nothing: the reset takes the back room and the dock out as well.
    run.cmd("baseddiag %s phase none" % SITE, wait=8.0)
    if only & {"grid", "zfight"}:
        for prefix, phases, centre in BUILDS:
            for phase in phases:
                stage(run, prefix, phase)
                label = "%s%s" % (prefix, phase)
                if "grid" in only:
                    grids(run, pick, label)
                if "zfight" in only:
                    zfight(run, pick, label, centre)
    if "place" in only:
        run.cmd("baseddiag %s phase complete" % SITE, wait=8.0)
        place(run, args.slot)
    return run.summary()


if __name__ == "__main__":
    sys.exit(main())
