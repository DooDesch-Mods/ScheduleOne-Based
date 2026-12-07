"""
In-game check for employees that get stuck where the management clipboard cannot reach them (Based#155, Based#130).

Each case puts a Sweatshop employee into one state from the report's candidates and then asks two things: is the
employee back on the Employee NavMesh where it can walk, and does the player's clipboard path open on it (take the
clipboard from the hotbar, stand 1.6 m away, look at the employee, press interact; `baseddiag stuck aim`).

  roof-mesh           the Sweatshop wing, Storage Unit and Bungalow roofs carry no walkable Employee NavMesh
  pot-over-botanist   a plastic pot is built on the tile a working Botanist stands on
  roof                the Botanist's agent turned on 2.5 m above the wing floor binds to the floor, not the roof
  roof-island         the Botanist warped onto the old room's roof (an island of the world's NavMesh) is freed
  off-mesh            the Chemist's agent comes up off the NavMesh (turned on 12 m under the alley)
  removed-pot         a pot assigned to the Botanist is removed, then the clipboard opens on the Botanist
  upstairs            employees put on the Storage Unit loft (waiting, working) and the Bungalow storey walk down
                      by themselves
  no-extra-warps      the staff check moved nobody but the employees the cases put there

Finishes every Storage Unit build, buys the Bungalow, finishes its storey and hires a Botanist there.

Needs Debug builds of MapExpansions (`mxreach`) and Based (`baseddiag stuck`) and a save whose Sweatshop wing is
finished and staffed, for example template `mrmonkey-dock`:

    pwsh -File Workspace/tools/session/session.ps1 -Slot mptest2 -Build _wt-MapExpansions-holes,_wt-Based-staffstuck -Mods Personnel -Version MapExpansions=1.6.1 -Template mrmonkey-dock -NoApp
    python _wt-Based-staffstuck/Tests/staff-stuck.py --slot mptest2 [--wait 30]

Prints PASS or FAIL per check and a summary line; exit 1 when a check failed.
"""
import argparse
import os
import re
import sys
import time


def _bridge():
    folder = os.path.dirname(os.path.abspath(__file__))
    for _ in range(6):
        candidate = os.path.join(folder, "Workspace", "tools", "bridge")
        if os.path.isfile(os.path.join(candidate, "s1.py")):
            return candidate
        folder = os.path.dirname(folder)
    raise SystemExit("[staff-stuck] Workspace/tools/bridge/s1.py not found above " + os.path.dirname(os.path.abspath(__file__)))


sys.path.insert(0, _bridge())
from s1 import Game  # noqa: E402

SITE = "site=ming.sweatshop"
CODE = "sweatshop"
STAFF = re.compile(r"baseddiag stuck: (\w+) \((\w+)\) at \(([-\d.]+), ([-\d.]+), ([-\d.]+)\), agent (?:on mesh (True|False)|disabled|none)"
                   r".*?active (.+?), moving (\w+).*?tile (\S+), clipboard")
AIM = re.compile(r"baseddiag stuck aim: (\w+) clipboard opens (True|False) \((.*)\)")
AIM_HIT = re.compile(r"baseddiag stuck aim: (\w+) from .*?first hit (.+?), canvas hovers (.+?), hovered interactable")
MOVED = re.compile(r"Staff check: moved (\w+) \((\w+)\) at (\w+) from (.+)")
ROOFSCAN = re.compile(r"baseddiag stuck roofscan: Employee y ([-\d.]+): ([\d.]+) m2 walkable")
# Grid 0 of the Sweatshop starts at tile 0,0 = (-64.75, 135.25) with 0.5 m tiles; pots are 2 x 2 tiles.
ORIGIN_X, ORIGIN_Z, TILE = -64.75, 135.25, 0.5
# Under the wing roof, 2.5 m above its floor: before the roof left the bake, the agent bound to the roof 0.8 m above.
ROOF_SPOT = (-58.0, 2.24, 143.5)
# The old room's roof west of the wing: a small island of the world's own NavMesh that no stair reaches.
OLD_ROOF = (-60.45, 3.04, 138.97)
# Roof rectangles (x1 z1 x2 z2 minY maxY) per site, and a floor point on the upper level of the two-storey sites.
ROOFS = {"wing": ("ming.sweatshop", "-60.1 134 -53 146 2.6 4.5"), "storage unit": ("ray.storageunit", "-11 94 -2 114 4.0 8.0"),
         "bungalow": ("ray.bungalow", "-177 108 -157 123 0.5 7")}
LOFT = (-5.5, 3.25, 108.0)
STOREY = (-170.0, -0.65, 115.0)


class Run:
    def __init__(self, slot):
        for stream in (sys.stdout, sys.stderr):
            stream.reconfigure(encoding="utf-8", errors="replace")
        self.g = Game(slot)
        self.results = []
        self.start = None

    def check(self, name, ok, detail=""):
        self.results.append((name, "PASS" if ok else "FAIL", detail))
        print("%s  %s%s" % ("PASS" if ok else "FAIL", name, ("  - " + str(detail)) if detail else ""), flush=True)
        return ok

    def log_file(self):
        latest = os.path.join(self.g.root, "MelonLoader", "Latest.log")
        return latest if os.path.isfile(latest) else self.g.log_path()

    def lines(self, command, settle=0.0):
        """Log lines the command wrote, read from the log file; settle waits for lines a coroutine writes later."""
        log = self.log_file()
        start = os.path.getsize(log)
        result = self.g.run(command, max_wait_ms=10000)
        if isinstance(result, dict) and not result.get("ok", True):
            print("  %s: bridge error %s" % (command, result.get("error")), flush=True)
        if settle:
            time.sleep(settle)
        with open(log, encoding="utf-8", errors="replace") as f:
            f.seek(start)
            return f.read().splitlines()

    def since_start(self):
        with open(self.log_file(), encoding="utf-8", errors="replace") as f:
            f.seek(self.start)
            return f.read().splitlines()

    def staff(self, site=SITE):
        out = {}
        for line in self.lines("baseddiag %s stuck" % site):
            m = STAFF.search(line)
            if m:
                out[m.group(1)] = {"role": m.group(2), "pos": tuple(float(v) for v in m.group(3, 4, 5)),
                                   "mesh": m.group(6) == "True", "active": m.group(7), "moving": m.group(8) == "True",
                                   "tile": m.group(9)}
        return out

    def first(self, role):
        return next((n for n, s in self.staff().items() if s["role"] == role), None)

    def aim(self, name):
        # The look aims at where the employee stands, so a walk back after a warp ends first; the player comes close
        # first, so the employee is not culled for distance when the look is cast.
        ok, state, _ = self.wait_free(name, lambda s: not s["moving"], 20)
        if state:
            self.lines("mxtp %.2f %.2f %.2f" % (state["pos"][0], state["pos"][1] + 0.1, state["pos"][2]), settle=2.5)
        text = self.lines("baseddiag %s stuck aim %s" % (SITE, name), settle=3.5)
        opened = next((AIM.search(l) for l in text if AIM.search(l)), None)
        hit = next((AIM_HIT.search(l) for l in text if AIM_HIT.search(l)), None)
        detail = ("first hit %s, hovers %s; " % (hit.group(2), hit.group(3)) if hit else "") + (opened.group(3) if opened else "no aim result line")
        return bool(opened and opened.group(2) == "True"), detail

    def wait_free(self, name, test, seconds, site=SITE):
        """Polls the employee until test(state) holds; returns (ok, last state, seconds waited)."""
        t0 = time.time()
        state = None
        while time.time() - t0 < seconds:
            state = self.staff(site).get(name)
            if state and test(state):
                return True, state, time.time() - t0
            time.sleep(3)
        return False, state, time.time() - t0


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest2")
    ap.add_argument("--wait", type=float, default=30, help="seconds an employee gets to come free")
    a = ap.parse_args()
    r = Run(a.slot)
    r.start = os.path.getsize(r.log_file())
    shoved = set()

    # The two-storey sites: every Storage Unit build and the Bungalow storey finished, one Botanist hired there.
    r.lines("baseddiag site=ray.storageunit phase ray.storageunit-bay:complete", settle=4)
    r.lines("mxbuy bungalow")
    r.lines("baseddiag site=ray.bungalow phase complete", settle=3)
    r.lines("baseddiag site=ray.bungalow phase complete storey", settle=6)
    if not r.staff("site=ray.bungalow"):
        r.lines("addemployee botanist bungalow", settle=4)

    # roof-mesh: no walkable NavMesh on the roofs Based builds
    for name, (site, rect) in ROOFS.items():
        bands = [m for m in (ROOFSCAN.search(l) for l in r.lines("baseddiag site=%s stuck roofscan %s" % (site, rect))) if m]
        area = sum(float(m.group(2)) for m in bands)
        r.check("roof-mesh: the %s roof has under 0.5 m2 of Employee NavMesh" % name, area < 0.5,
                "; ".join("y %s %s m2" % m.groups() for m in bands) or "none")

    # Work for the Botanist: daytime, supplies and pots assigned, seeds in the stash.
    # The Botanist picks up new work on the next time change, so the clock is set last.
    r.lines("mxreach setup %s" % CODE)
    r.lines("mxreach stock %s ogkushseed 20" % CODE)
    # The pots name the seed to sow; without it the Botanist reports no seeds for them.
    r.lines("mxreach route %s ogkushseed" % CODE)
    r.lines("settime 0900")
    staff = r.staff()
    print("  staff: " + ", ".join("%s (%s) %s" % (n, s["role"], s["active"]) for n, s in staff.items()), flush=True)
    botanist = r.first("Botanist")
    chemist = r.first("Chemist") or r.first("Packager")
    if not r.check("setup: the Sweatshop has a Botanist and a second employee", botanist and chemist, "%s, %s" % (botanist, chemist)):
        return summary(r)

    # pot-over-botanist
    # A 2 x 2 pot covers the tile from four origins; a working Botanist often stands beside a pot or rack that holds
    # all of them, so the next standstill is tried until a pot fits, for up to 2 minutes.
    ok, built, state, t0 = False, "", None, time.time()
    while not ok and time.time() - t0 < 120:
        ok, state, _ = r.wait_free(botanist, lambda s: s["tile"] != "none" and not s["moving"], 30)
        if not ok:
            continue
        x, y = (int(v) for v in state["tile"].split(":")[1].split(","))
        for x, y in ((x, y), (x - 1, y), (x, y - 1), (x - 1, y - 1)):
            built = "\n".join(r.lines("mxreach at %s plasticpot %d %d 0" % (CODE, x, y)))
            if "mxreach at: built" in built:
                break
        ok = "mxreach at: built" in built
        if not ok:
            time.sleep(5)
    if r.check("pot-over-botanist: the Botanist stands on a grid tile inside", state is not None and state["tile"] != "none", state):
        if r.check("pot-over-botanist: a pot is built on the Botanist's tile %d,%d" % (x, y), "mxreach at: built" in built, built.strip().splitlines()[-1] if built.strip() else "no line"):
            time.sleep(15)
            s = r.staff()[botanist]
            r.check("pot-over-botanist: the Botanist is on the NavMesh 15 s later", s["mesh"], s)
            opened, detail = r.aim(botanist)
            r.check("pot-over-botanist: the clipboard opens on the Botanist", opened, detail)

    # roof: the agent turned on under the wing roof now binds to the floor
    here = r.staff()[botanist]["pos"]
    r.lines("baseddiag %s stuck shove %s %.2f %.2f %.2f" % ((SITE, botanist) + tuple(t - h for t, h in zip(ROOF_SPOT, here))), settle=1)
    s = r.staff()[botanist]
    r.check("roof: the Botanist's agent turned on under the wing roof stays below it", s["pos"][1] < 1.0 and s["mesh"], s["pos"])

    # roof-island: the staff check frees an employee warped onto the old room's roof island
    r.lines("baseddiag %s stuck put %s %.2f %.2f %.2f" % ((SITE, botanist) + OLD_ROOF), settle=1)
    s = r.staff()[botanist]
    shoved.add((botanist, CODE))
    if r.check("roof-island: the Botanist stands on the old room's roof", s["pos"][1] > 2.5 and s["mesh"], s["pos"]):
        ok, s, waited = r.wait_free(botanist, lambda s: s["pos"][1] < 1.0 and s["mesh"], a.wait)
        r.check("roof-island: the Botanist is back on the ground within %d s" % a.wait, ok, "%s after %.0f s" % (s["pos"] if s else None, waited))
        opened, detail = r.aim(botanist)
        r.check("roof-island: the clipboard opens on the Botanist", opened, detail)

    # off-mesh
    r.lines("baseddiag %s stuck shove %s 0 -12 0" % (SITE, chemist), settle=1)
    s = r.staff()[chemist]
    shoved.add((chemist, CODE))
    if r.check("off-mesh: the %s's agent is off the NavMesh" % s["role"], not s["mesh"], s["pos"]):
        ok, s, waited = r.wait_free(chemist, lambda s: s["mesh"] and s["pos"][1] > -5, a.wait)
        r.check("off-mesh: the employee is back on the NavMesh within %d s" % a.wait, ok, "%s after %.0f s" % (s["pos"] if s else None, waited))
        opened, detail = r.aim(chemist)
        r.check("off-mesh: the clipboard opens on the employee", opened, detail)

    # removed-pot
    pots = [l for l in r.lines("mxreach pots %s" % CODE) if "botanist %s" % botanist in l]
    m = re.search(r"mxreach pots: \(([-\d.]+), [-\d.]+, ([-\d.]+)\)", pots[0]) if pots else None
    if r.check("removed-pot: the Botanist has an assigned pot", m is not None, len(pots)):
        tx = int(round((float(m.group(1)) - ORIGIN_X) / TILE - 0.5))
        ty = int(round((float(m.group(2)) - ORIGIN_Z) / TILE - 0.5))
        cleared = "\n".join(r.lines("mxreach clear %s %d %d %d %d" % (CODE, tx, ty, tx + 1, ty + 1)))
        r.check("removed-pot: the pot is removed", "mxreach clear: removing" in cleared, cleared.strip().splitlines()[-1] if cleared.strip() else "no line")
        time.sleep(2)
        opened, detail = r.aim(botanist)
        r.check("removed-pot: the clipboard opens on the Botanist", opened, detail)

    # upstairs: employees on the Storage Unit loft and the Bungalow storey walk down on their own and are never moved
    storage = r.staff("site=ray.storageunit")
    waiting = next((n for n, s in storage.items() if s["active"] == "Wait ouside"), None)
    working = next((n for n, s in storage.items() if s["active"] not in ("Wait ouside", "none") and n != waiting), None)
    bungalow = next((n for n, s in r.staff("site=ray.bungalow").items() if s["active"] == "Wait ouside"), None)
    for label, site, name, spot in (("Storage Unit loft, waiting", "site=ray.storageunit", waiting, LOFT),
                                    ("Storage Unit loft, working", "site=ray.storageunit", working, LOFT),
                                    ("Bungalow storey, waiting", "site=ray.bungalow", bungalow, STOREY)):
        if not r.check("upstairs (%s): an employee in that state" % label, name is not None, name):
            continue
        put = "\n".join(r.lines("baseddiag %s stuck put %s %.2f %.2f %.2f" % ((site, name) + spot)))
        ok, s, waited = r.wait_free(name, lambda s: s["pos"][1] < spot[1] - 1.0, 45, site)
        r.check("upstairs (%s): %s walks down from %s by itself" % (label, name, spot), ok,
                "%s, %s after %.0f s" % (s["pos"] if s else None, s["active"] if s else None, waited))

    r.lines("mxcam off")
    moved = [MOVED.search(l) for l in r.since_start() if MOVED.search(l)]
    for mv in moved:
        print("  staff check: " + mv.group(0), flush=True)
    extra = [(mv.group(1), mv.group(3)) for mv in moved if (mv.group(1), mv.group(3)) not in shoved]
    r.check("no-extra-warps: the staff check moved only the employees the cases put there", not extra,
            "moved %s; put there %s" % (sorted({(mv.group(1), mv.group(3)) for mv in moved}) or "nobody", sorted(shoved)))
    return summary(r)


def summary(r):
    failed = [x for x in r.results if x[1] != "PASS"]
    print("\n===== %d PASS, %d FAIL" % (len(r.results) - len(failed), len(failed)))
    for name, verdict, detail in failed:
        print("%s  %s  - %s" % (verdict, name, detail))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
