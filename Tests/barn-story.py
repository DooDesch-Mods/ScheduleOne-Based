"""The loaves on the oven's tray and the way to the beer: recipe, Ray's sale, journal, Mr. Vance in the cellar.

Needs a Debug build of Based and MapExpansions, a loaded save and the Barn owned (`setowned barn`):

    python Tests/barn-story.py --slot mptest2 [--only loaves,recipe,ray,journal,vance] [--out <folder>]

  loaves   eight loaves rise in the oven, get their crosses and lie in the output as eight pieces
  recipe   the sheet sticks behind the sack; reading it is noted and opens Ray's offer
  ray      kettle and barrel for cash, one of each in the pockets, the money is gone
  journal  the page "Last Rites" follows the steps
  vance    he stands in the cellar, speaks once and leaves unseen
"""
import argparse
import importlib.util
import os
import re
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("barn_offering", os.path.join(HERE, "barn-offering.py"))
bo = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(bo)
bc = bo.bc

OVEN = (190.0, -15.5)
KETTLE, BARREL = "based_brewkettle", "based_beerbarrel"


class Story(bo.Offering):
    def oven(self, step):
        return self.ask("oven " + step, topic="bread")

    def gear(self, step=""):
        return self.ask("gear " + step, topic="brew")


def loaves(c):
    bc.s1(c.slot, "tp", OVEN[0], -2.0, OVEN[1] + 1.3, "--yaw", 180)
    time.sleep(1.5)
    c.ask("place laboven %s %s 180" % OVEN, topic="bread")
    time.sleep(1)
    c.ask("bake", topic="bread")
    c.oven("half")
    line = ""
    for _ in range(12):
        line = c.oven("state")
        if re.search(r"batches [1-9]", line):
            break
        time.sleep(.5)
    c.check("loaves: they lie in the oven while it bakes", re.search(r"batches \d+ of (\d+/)*8", line), line[-400:])
    size = re.search(r"size (?:[\d.]+/)*([\d.]+)", line)
    c.check("loaves: they fill the tray", size and float(size.group(1)) > .3, size and size.group(0))
    c.shot("loaves-rising")
    c.oven("done")
    time.sleep(.6)
    c.oven("open")
    time.sleep(1)
    c.shot("loaves-window")
    c.oven("begin")
    time.sleep(.8)
    c.shot("loaves-tray-out")
    time.sleep(1.2)
    c.shot("loaves-uncut")
    line = c.oven("cut")
    c.check("loaves: the knife is out", "knife True" in line, line[-400:])
    time.sleep(1.2)
    c.shot("loaves-cutting")
    time.sleep(1.3)
    c.shot("loaves-cut")
    time.sleep(.5)
    c.shot("loaves-done")
    time.sleep(2.2)
    line = c.oven("state")
    c.check("loaves: eight crosses, eight pieces in the output, the oven is free", "crosses 8" in line and "out 8" in line and "bakes nothing" in line and "knife False" in line, line[-400:])
    c.shot("loaves-out")
    c.oven("close")


def recipe(c):
    c.oven("close")
    bc.s1(c.slot, "tp", 199.6, -2.0, -10.7, "--yaw", 90)
    time.sleep(1.5)
    c.shot("recipe-niche", (199.7, -1.35, -11.0), (201.0, -1.62, -10.8), 48)
    c.shot("recipe-near", (200.35, -1.45, -10.72), (201.05, -1.66, -10.60), 48)
    line = c.gear("read")
    time.sleep(1)
    c.shot("recipe-read")
    line = c.gear()
    c.check("recipe: reading it is noted", "recipe True" in line, line[:400])
    c.gear("shut")


def ray(c):
    c.run("clearinventory")
    c.run("changecash 5000")
    time.sleep(2)
    line = c.gear()
    c.check("ray: he offers the gear", "offered True" in line, line[:300])
    text = " ".join(c.run("baseddiag brew gear kettle", "Ray sold|refused|failed|no room", 6000))
    c.check("ray: the kettle for $2,500", "Ray sold " + KETTLE + " for $2,500" in text, text[-300:])
    text = " ".join(c.run("baseddiag brew gear barrel", "Ray sold|refused|failed|no room", 6000))
    c.check("ray: the barrel for $1,200", "Ray sold " + BARREL + " for $1,200" in text, text[-300:])
    time.sleep(1)
    line = c.gear()
    c.check("ray: both purchases are noted", "bought 3" in line, line[:300])


def journal(c):
    time.sleep(2)
    line = c.gear()
    page = line[line.find("journal Last Rites"):]
    c.check("journal: the page is open and asks for the wort", re.search(r"0:done 1:done 2:open", page), page[:400])


def vance(c):
    c.run("settime 2200")
    bc.s1(c.slot, "tp", 186.0, -2.0, -11.0, "--yaw", 270)
    time.sleep(1)
    c.gear("come")
    ok, line = c.until(r"here \(", 15, "gear", "brew")
    c.check("vance: he stands in the cellar behind the player's back", ok, line[:500])
    m = re.search(r"here \(([-\d., ]+)\)", line)
    if not m:
        return
    x, y, z = [float(v) for v in m.group(1).split(",")]
    bc.s1(c.slot, "tp", x - 3.4, y + 1, z, "--yaw", 90)
    time.sleep(1.8)
    c.shot("vance-cellar")
    ok, line = c.until(r"said True", 10, "gear", "brew")
    c.check("vance: he speaks when the player comes near", ok, line[:500])
    time.sleep(9.5)
    bc.s1(c.slot, "tp", 186.0, -2.0, -11.0, "--yaw", 270)
    ok, line = c.until(r"here no", 12, "gear", "brew")
    c.check("vance: he is gone once nobody looks", ok and "visited True" in line, line[:500])


PARTS = {"loaves": loaves, "recipe": recipe, "ray": ray, "journal": journal, "vance": vance}

if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--slot", required=True)
    p.add_argument("--only", default=",".join(PARTS))
    p.add_argument("--out")
    a = p.parse_args()
    if a.out:
        os.makedirs(a.out, exist_ok=True)
    c = Story(a.slot)
    c.out = a.out
    bc.enter(c, "cellar")
    for part in a.only.split(","):
        PARTS[part](c)
    text = bc.s1(a.slot, "log", "--grep", "Exception|failed|\\[ERROR\\]", "-n", 15)
    bad = [l for l in text.splitlines() if "[Based]" in l and ("xception" in l or "ERROR" in l or "failed" in l)]
    c.check("no error of Based in the log", not bad, " / ".join(bad)[-900:])
    print("%s barn story: %d of %d failed" % ("FAIL" if c.failed else "PASS", c.failed, c.count))
    sys.exit(1 if c.failed else 0)
