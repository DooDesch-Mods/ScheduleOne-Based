"""
Scripted checks of black rye and Daily Bread, from the sack in the Barn's cellar to a praying customer. One PASS or FAIL
line per check, exit 0 only when all pass; with --out it also takes the pictures that are judged by eye.

  items    seed, ear and bread are registered and the ear bakes into the bread
  sack     the sack gives a day's seed once
  plant    a pot shows rye at five steps of its growth and carries 8 ears, 12 after the offering
  oven     eight ears lie before the oven, and bake into eight loaves of the same quality
  look     loaf, jar and baggie in the hand; the bread is discovered
  effect   the player's candlelight with a figure at the edge of the view, and its end
  pray     a customer who eats the bread stops and prays
  save     everything comes back after saving and loading

Needs Debug builds of MapExpansions and Based in a running test slot and a save that owns the Barn (`setowned barn`). It
clears the inventory and puts a pot and a lab oven into the cellar.

    python _wt-Based-barn/Tests/barn-bread.py --slot mptest2 [--only plant,oven] [--out DIR] [--save 5]
"""
import argparse
import importlib.util
import os
import re
import shutil
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("barn_checks", os.path.join(HERE, "barn-checks.py"))
bc = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(bc)

SEED, EAR, BREAD = "based_ryeseed", "based_blackrye", "based:daily-bread"
FLOOR = -3.0
POT, OVEN = (190.0, -11.0), (190.0, -15.5)
CUSTOMER = "kyle_cooley"


class Bread(bc.Checks):
    out = None

    def ask(self, command, until="baseddiag bread:", wait=8000):
        lines = [l for l in self.run("baseddiag bread " + command, until + "|rror|xception", wait) if "baseddiag" in l or "rror" in l or "xception" in l]
        return " ".join(l.strip() for l in lines)

    def pocket(self, item):
        m = re.search(re.escape(item) + r"=(\d+)", self.ask("status"))
        return int(m.group(1)) if m else -1

    def shot(self, name, *cam):
        """A picture with the free camera (eye and target) or, without them, the player's own view."""
        if not self.out:
            return
        if cam:
            text = bc.s1(self.slot, "cam", "shot", "--eye", *cam[0], "--target", *cam[1], "--settle", 20, "--sight", "off", "--fov", cam[2] if len(cam) > 2 else 45)
        else:
            text = bc.s1(self.slot, "shot")
        m = re.search(r"[A-Z]:[\\/][^\r\n\"]+?\.png", text)
        if not m:
            return self.check("picture " + name, False, text[-300:])
        shutil.copyfile(m.group(0), os.path.join(self.out, name + ".png"))


def items(c):
    line = c.ask("status")
    c.check("seed, ear and bread are registered", "registry True/True" in line and re.search(r"daily bread: .*registry True", line), line[-400:])
    c.check("the ear bakes into the bread", "bakes into " + BREAD in line, "" if "bakes into " + BREAD in line else line[-400:])


def sack(c):
    c.run("clearinventory")
    if "sack empty True" in c.ask("status"):
        c.run("baseddiag bread refill", "bread:", 4000)
    # By hand: a script's hand digs until the day's seed is together.
    bc.s1(c.slot, "tp", 184.0, FLOOR + 1, -11.2, "--yaw", 270)
    time.sleep(1.5)
    line = c.ask("dig")
    c.check("the digging begins", "digging True" in line, line[-300:])
    for i in range(6):
        c.shot("dig-%d" % i)
    for _ in range(20):
        if c.pocket(SEED) == 10:
            break
        time.sleep(1)
    c.check("the sack gives 10 seeds", c.pocket(SEED) == 10, c.pocket(SEED))
    c.ask("take")
    time.sleep(1)
    c.check("and no more on the same day", c.pocket(SEED) == 10 and "sack empty True" in c.ask("status"), c.pocket(SEED))
    c.shot("sack", (184.6, -1.45, -10.3), (182.9, -1.75, -11.05))
    c.shot("sack-near", (183.8, -1.6, -11.15), (182.95, -1.85, -11.28))


def fixtures(c):
    # Things are placed on the storey the player stands on.
    bc.s1(c.slot, "tp", OVEN[0], FLOOR + 1, OVEN[1] + 1.5)
    time.sleep(1)
    line = c.ask("status")
    if "pots 0" in line:
        c.check("a pot stands in the cellar", "placed at (" in c.ask("place plasticpot %s %s 0" % POT))
    if "ovens 0" in line:
        c.check("a lab oven stands in the cellar", "placed at (" in c.ask("place laboven %s %s 180" % OVEN))


def plant(c):
    fixtures(c)
    pot = re.search(r"pots \d+ at \(([-\d., ]+)\)", c.ask("status"))
    x, y, z = [float(v) for v in pot.group(1).split(",")] if pot else (POT[0], FLOOR, POT[1])
    for growth in (.1, .35, .6, .85, 1):
        c.ask("pots %s" % growth)
        time.sleep(1.5)
        c.shot("plant-%03d" % (growth * 100), (x - 1.0, y + 1.25, z - .9), (x, y + .62, z))
    line = c.ask("status")
    c.check("a grown plant carries 8 ears", re.search(r"plants (\d+) ears (\d+)", line) and all(int(n) == 8 for n in re.search(r"each \[([\d,]*)\]", line).group(1).split(",")), line[-300:])
    c.shot("plant-near", (x - .45, y + 1.15, z - .42), (x, y + .85, z), 40)
    c.run("clearinventory")
    # The game switches a building without a player near it off, its plants with it.
    bc.s1(c.slot, "tp", x - .9, y + 1.1, z)
    time.sleep(4)
    line = c.ask("harvest")
    m = re.search(r"(\d+) ear\(s\) harvested from (\d+) plant", line)
    c.check("the harvest gives the ears", m and int(m.group(1)) == 8 * int(m.group(2)) > 0 and c.pocket(EAR) >= 8, line[-200:])
    c.ask("yield 1")
    time.sleep(3)
    c.ask("clear")
    time.sleep(1)
    c.ask("pots 1")
    time.sleep(2)
    line = c.ask("status")
    c.check("after the offering it is 12", re.search(r"each \[12[\],]", line), line[-300:])
    c.shot("plant-offering", (x - 1.0, y + 1.25, z - .9), (x, y + .62, z))
    c.ask("yield 0")


def oven(c):
    fixtures(c)
    # The command takes the nearest oven. One of the employees' ovens may be in use, so the check brings its own.
    c.ask("place laboven %s %s 180" % OVEN)
    line = c.ask("bake tray")
    at = re.search(r"their middle \(([-\d., ]+)\)", line)
    c.check("eight ears lie before the oven", line.count("8 ear(s) before the oven") == 1, line[-300:])
    time.sleep(2)
    if at:
        x, y, z = [float(v) for v in at.group(1).split(",")]
        c.shot("tray", (x + .45, y + .55, z - .45), (x, y, z), 45)
        c.shot("tray-back", (x - .30, y + .50, z + .35), (x, y, z), 45)
    line = c.ask("bake")
    c.check("eight ears bake into eight loaves of their quality in 6 hours", "oven done after 360 min: 8 x " + BREAD + ", quality Premium" in line, line[-300:])


def look(c):
    c.run("clearinventory")
    for name, packaging in (("loaf", None), ("jar", "jar"), ("baggie", "baggie")):
        c.run("clearinventory")
        c.run("give dailybread 1", "never", 1200)
        c.check("the console gives the bread (%s)" % name, c.pocket(BREAD) == 1)
        c.ask("hold 0")
        time.sleep(1.5)
        if packaging:
            c.run("packageproduct " + packaging, "Applied|rror", 3000)
            time.sleep(1.5)
        c.shot("hand-" + name)
    c.check("the bread is discovered", "discovered True" in c.ask("status"))
    for name, item in (("ear", EAR), ("seed", SEED)):
        c.run("clearinventory")
        c.run("give %s 5" % item, "never", 1200)
        c.ask("hold 0")
        time.sleep(1.5)
        c.shot("hand-" + name)
    c.ask("hold -1")


def effect(c):
    c.run("settime 2100")
    bc.s1(c.slot, "tp", 189.5, 1.1, -8.0)
    c.ask("eat")
    time.sleep(6)
    line = c.ask("status")
    c.check("the bread brings the candlelight", "player True level 1.00" in line, line[-300:])
    c.shot("effect")
    found = None
    for _ in range(20):
        found = re.search(r"figure \(([-\d., ]+)\)", c.ask("status"))
        if found:
            break
        time.sleep(2)
    c.check("a hooded figure stands at the edge of the view", bool(found), "" if found else c.ask("status")[-300:])
    if found:
        c.shot("effect-figure")
    c.ask("sober")
    time.sleep(6)
    c.check("sober, the candles are out", "player False level 0.00" in c.ask("status"), "")


def pray(c):
    line = c.ask("feed " + CUSTOMER)
    c.check("a customer eats the bread", "eats Daily Bread" in line, line[-200:])
    praying = ""
    for _ in range(12):
        time.sleep(1)
        praying = c.ask("status")
        if CUSTOMER + " praying" in praying:
            break
    c.check("and prays", CUSTOMER + " praying" in praying, praying[-300:])
    m = re.search(r"praying at \(([-\d., ]+)\) facing \(([-\d., ]+)\)", praying)
    if m:
        x, y, z = [float(v) for v in m.group(1).split(",")]
        fx, _, fz = [float(v) for v in m.group(2).split(",")]
        bc.s1(c.slot, "tp", x + fx * 3 + fz, y + 1, z + fz * 3 - fx)
        time.sleep(1)
        c.shot("praying", (x + fx * 1.9 + fz * .7, y + 1.6, z + fz * 1.9 - fx * .7), (x, y + 1.2, z), 45)


def save(c, slot):
    c.run("clearinventory")
    c.run("give %s 7" % SEED, "never", 1200)
    c.run("give %s 6" % EAR, "never", 1200)
    c.run("give dailybread 5", "never", 1200)
    c.ask("pots 0.6")
    before = re.search(r"plants (\d+)", c.ask("status"))
    c.game.call("save_now", {}, timeout_ms=60000)
    time.sleep(3)
    c.game.call("return_to_menu", {}, timeout_ms=60000)
    time.sleep(8)
    for _ in range(6):
        reply = c.game.call("load_save", {"slot": slot}, timeout_ms=60000)
        if reply and reply.get("ok") and (reply.get("result") or {}).get("loading"):
            break
        time.sleep(5)
    ready, last = c.game.wait_ready(timeout=600, interval=5, say=lambda s: None)
    c.check("the save loads", ready, "" if ready else last)
    time.sleep(8)
    line = c.ask("status")
    c.check("seeds, ears and loaves are in the pockets again", all("%s=%d" % p in line for p in ((SEED, 7), (EAR, 6), (BREAD, 5))), line[-400:])
    after = re.search(r"plants (\d+)", line)
    c.check("the rye still stands in the pots", before and after and before.group(1) == after.group(1) != "0", (before and before.group(1), after and after.group(1)))
    c.check("the bread stays discovered", "discovered True" in line, "")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--only", default="items,sack,plant,oven,look,effect,pray,save")
    parser.add_argument("--out", default="")
    parser.add_argument("--save", type=int, default=5)
    args = parser.parse_args()
    c = Bread(args.slot)
    if args.out:
        os.makedirs(args.out, exist_ok=True)
        c.out = args.out
    bc.enter(c, "cellar")
    bc.s1(c.slot, "tp", 192.0, FLOOR + 1.1, -9.5)
    time.sleep(3)
    for name in args.only.split(","):
        if name == "save":
            save(c, args.save)
        else:
            {"items": items, "sack": sack, "plant": plant, "oven": oven, "look": look, "effect": effect, "pray": pray}[name](c)
    print("%s barn bread: %d of %d failed" % ("FAIL" if c.failed else "PASS", c.failed, c.count))
    sys.exit(1 if c.failed else 0)


if __name__ == "__main__":
    main()
