"""Pictures of the whole way to Daily Bread in the running game, one PASS or FAIL per picture: the rye from sowing to harvest,
every step at the lab oven as the player sees it, and the loaf in the hand and packed.

    python Tests/bread-gallery.py --slot mptestN --out DIR [--only field,oven,hands]

Needs Debug builds of MapExpansions and Based and a save that owns the Barn (`setowned barn`).
"""
import argparse
import importlib.util
import os
import re
import shutil
import time

HERE = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("barn_checks", os.path.join(HERE, "barn-checks.py"))
bc = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(bc)

GROWTH = (.12, .35, .6, .85, 1)
FIELD_X, FIELD_Z = (188.45, 189.45, 190.45, 191.45, 192.45), -24.25
# Where the oven is asked for, and where its middle then stands.
OVEN_TILE, OVEN = (195.0, -25.0), (195.7, -24.5)


class Gallery(bc.Checks):
    out = ""

    def ask(self, command):
        return " ".join(l.strip() for l in self.run("baseddiag bread " + command, "baseddiag bread:|rror|xception", 8000) if "bread" in l or "rror" in l)

    def shot(self, name, *cam):
        if cam:
            text = bc.s1(self.slot, "cam", "shot", "--eye", *cam[0], "--target", *cam[1], "--settle", 25, "--sight", "off", "--hud", "hide", "--fov", cam[2])
        else:
            text = bc.s1(self.slot, "shot")
        m = re.search(r"[A-Z]:[\\/][^\r\n\"]+?\.png", text)
        if m:
            shutil.copyfile(m.group(0), os.path.join(self.out, name + ".png"))
        self.check("picture " + name, bool(m), "" if m else text[-300:])


def ready(c):
    c.run("setowned barn")
    c.run("mxreach clear barn -10 -10 80 80", "removed", 8000)
    for build in ("greenhouse", "cellar"):
        c.run("baseddiag site=barn phase %s:complete" % build, "construction moved to|Exception", 90000)
    # The sun stands over the greenhouse only around one; before that the cliff behind it keeps it dark.
    c.run("settime 1235")
    c.run("setweather clear")
    c.run("clearinventory")
    bc.s1(c.slot, "tp", 193.0, 1.4, -22.6)
    # The weather fades over.
    time.sleep(12)


def field(c):
    for x in FIELD_X:
        line = c.ask("place plasticpot %s %s 0" % (x, FIELD_Z))
        c.check("a pot at x %.2f" % x, "placed at (" in line, line[-200:])
    line = c.ask("pots " + " ".join(str(g) for g in GROWTH))
    c.check("five pots are sown", "5 pot(s) sown" in line, line[-300:])
    time.sleep(3)
    c.shot("1-field", (190.45, 1.75, -22.0), (190.45, .75, -24.3), 62)
    for i, x in enumerate(FIELD_X):
        c.shot("1-stage-%d" % (i + 1), (x + .35, 1.55, -23.0), (x, .85, FIELD_Z), 50)
    c.shot("1-ears", (192.75, 1.75, -23.65), (192.45, 1.35, FIELD_Z), 45)


def oven(c):
    line = c.ask("place laboven %s %s 0" % OVEN_TILE)
    c.check("an oven stands there", "placed at (" in line, line[-200:])
    bc.s1(c.slot, "tp", OVEN[0], 1.4, OVEN[1] + 1.6, "--yaw", 180)
    time.sleep(2)
    c.shot("2-oven", (OVEN[0] - 1.1, 1.9, OVEN[1] + 1.7), (OVEN[0], .95, OVEN[1]), 50)
    for step, name, wait in (("open", "3-window", 1.2), ("begin", "4-ears-ready", 1.5), ("door", "5-door-open", 2.0), ("lay", "6-ears-on-tray", 1.0),
                             ("shut", "7-door-shut", 1.6), ("press", "8-started", 1.5)):
        line = c.ask("oven " + step)
        c.check("step " + step, "oven %s: task" % step in line, line[-300:])
        time.sleep(wait)
        c.shot(name)
    c.ask("oven close")
    c.ask("oven done")
    time.sleep(1.5)
    c.ask("oven open")
    time.sleep(1.2)
    c.shot("9-baked-window")
    c.ask("oven begin")
    time.sleep(2.5)
    c.shot("10-out-of-the-oven")
    c.ask("oven cut")
    time.sleep(4.5)
    time.sleep(.35)
    c.shot("11-broken")
    time.sleep(2.5)
    line = c.ask("oven open")
    c.check("eight loaves lie in the output", "out 8" in line, line[-300:])
    time.sleep(1)
    c.shot("12-collect")
    c.ask("oven close")
    time.sleep(1)
    c.shot("12-loaves", (OVEN[0] - .95, 1.85, OVEN[1] + .75), (OVEN[0] - .8, 1.2, OVEN[1]), 40)
    c.shot("12-ears", (OVEN[0] + .95, 1.85, OVEN[1] + .75), (OVEN[0] + .8, 1.2, OVEN[1]), 40)


def hands(c):
    bc.s1(c.slot, "tp", 190.0, 1.4, -22.4, "--yaw", 270)
    time.sleep(1)
    for name, item, packaging in (("seed", "based_ryeseed", None), ("ears", "based_blackrye", None), ("loaf", "dailybread", None), ("baggie", "dailybread", "baggie"), ("jar", "dailybread", "jar")):
        c.run("clearinventory")
        c.run("give %s %d" % (item, 5 if packaging == "jar" else 1), "never", 1200)
        c.ask("hold 0")
        time.sleep(1.2)
        if packaging:
            c.run("packageproduct " + packaging, "Applied|rror", 3000)
            time.sleep(1.5)
        c.shot("13-hand-" + name)
    c.ask("hold -1")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--out", required=True)
    parser.add_argument("--only", default="field,oven,hands")
    args = parser.parse_args()
    os.makedirs(args.out, exist_ok=True)
    c = Gallery(args.slot)
    c.out = args.out
    ready(c)
    steps = {"field": field, "oven": oven, "hands": hands}
    for name in args.only.split(","):
        steps[name](c)
    print("%s bread gallery: %d of %d failed" % ("FAIL" if c.failed else "PASS", c.failed, c.count))
    raise SystemExit(1 if c.failed else 0)


if __name__ == "__main__":
    main()
