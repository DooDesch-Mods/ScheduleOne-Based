"""
Scripted checks of the offering in the Barn: Mr. Vance before the doors, the bread broken in the nave, the church of 1971,
the waking, what stays behind, and the decor he sells afterwards. One PASS or FAIL line per check, exit 0 only when all pass;
with --out it also takes the pictures that are judged by eye.

  setup    the finished cellar, the finished story "Room One", the night
  visit    he stands before the doors, asks, and waits in the nave
  break    one loaf goes, the scene plays to its end, the player wakes on the mattress, the host records it
  after    circle in the nave, 12 ears, orders at Mr. Vance, the page closes
  again    bread eaten on the circle at night leads there again; the scene is held at single seconds for pictures
  decor    a candle stand and a cross placed, lit and seen
  save     everything comes back after saving and loading

Needs Debug builds of MapExpansions and Based in a running test slot and a fresh save that owns the Barn (`setowned barn`).

    python _wt-Based-barn/Tests/barn-offering.py --slot mptest2 [--only visit,break] [--out DIR] [--save 5]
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

BREAD, STAND, CROSS = "based:daily-bread", "based_candlestand", "based_invertedcross"
MOTEL = "baseddiag site=motelroom "
DOORS, CIRCLE = (181.1, 0, -12.75), (187.2, .1, -11.0)
MILESTONES = "Talk1 Talk2 Talk3 Talk4 Talk5 Talk6 Nails MailOut Mail Harvest Tonight Trip1 Trash Tooth ToothTaken Trip2 Trip3 Polaroid Breach"
# Seconds of the scene worth a picture.
MOMENTS = [("drag", 3.6), ("drag-near", 9.0), ("crosses", 14.2), ("podium", 20.5), ("lying", 26.5), ("awake", 30.3), ("over", 32.1)]


class Offering(bc.Checks):
    out = None

    def ask(self, command, wait=8000, topic="offering"):
        lines = [l for l in self.run("baseddiag %s %s" % (topic, command), "baseddiag %s:|rror|xception" % topic, wait) if "baseddiag" in l or "rror" in l or "xception" in l]
        return " ".join(l.strip() for l in lines)

    def until(self, pattern, seconds, command="status", topic="offering"):
        """The first status line that matches, or the last one."""
        end, line = time.time() + seconds, ""
        while time.time() < end:
            line = self.ask(command, topic=topic)
            if re.search(pattern, line):
                return True, line
            time.sleep(1.5)
        return False, line

    def shot(self, name, *cam):
        if not self.out:
            return
        asked = time.time()
        if cam:
            text = bc.s1(self.slot, "cam", "shot", "--eye", *cam[0], "--target", *cam[1], "--settle", 20, "--sight", "off", "--fov", cam[2] if len(cam) > 2 else 45)
        else:
            text = bc.s1(self.slot, "shot")
        m = re.search(r"[A-Z]:[\\/][^\r\n\"]+?\.png", text)
        if not m:
            return self.check("picture " + name, False, text[-300:])
        # The slot keeps the pictures of every run and their names repeat: an older file is not this one.
        while time.time() < asked + 6 and not (os.path.isfile(m.group(0)) and os.path.getmtime(m.group(0)) >= asked - 1):
            time.sleep(.2)
        if not os.path.isfile(m.group(0)) or os.path.getmtime(m.group(0)) < asked - 1:
            return self.check("picture " + name, False, "only an older file: " + m.group(0))
        shutil.copyfile(m.group(0), os.path.join(self.out, name + ".png"))

    def bread(self):
        line = " ".join(self.run("baseddiag bread status", "baseddiag bread:", 5000))
        m = re.search(re.escape(BREAD) + r"=(\d+)", line)
        return int(m.group(1)) if m else -1


def setup(c):
    bc.enter(c, "cellar")
    c.run("setowned motelroom")
    c.run(MOTEL + "phase cellar:complete", "construction moved to|Exception", 60000)
    time.sleep(3)
    c.run(MOTEL + "secret story donna.motel-cellar 3", "baseddiag", 4000)
    text = " ".join(c.run(MOTEL + "story mark " + MILESTONES, "story mark", 5000))
    c.check("the story \"Room One\" is set to its end", "story mark" in text, text[-300:])
    c.run(MOTEL + "story choice wake", "story choice", 4000)
    c.run("settime 1200")
    time.sleep(2)
    bc.s1(c.slot, "tp", 176.0, 1.1, -30.0)


def visit(c):
    # Bread or ears left in the pockets would count as the harvest again at once.
    c.run("clearinventory")
    c.ask("fact harvest 0")
    time.sleep(1)
    line = c.ask("status")
    c.check("without a harvest he does not come", "harvest 0" in line and "due False" in line and "visitor None" in line, line[-500:])
    c.run("give dailybread 2", "never", 1200)
    ok, line = c.until(r"harvest [1-9]", 15)
    c.check("the first loaf in the pockets is noted as the harvest", ok, "" if ok else line[-400:])
    c.check("by day he does not come", "due False" in line and "visitor None" in line, line[-500:] if "due False" not in line else "")
    c.check("the page asks to meet him", "Meet Mr. Vance at the Barn doors" in line or "Barn doors" in line or "vor den Toren" in line, line[-400:])
    c.run("settime 2200")
    # Behind the barn, so nobody sees him come.
    bc.s1(c.slot, "tp", 176.0, 1.1, -30.0, "--yaw", 180)
    ok, line = c.until(r"visitor Doors", 20)
    c.check("at night he stands before the doors", ok, "" if ok else line[-500:])
    c.shot("visit-doors", (177.6, 1.65, -14.6), (181.1, 1.1, -12.75), 40)
    c.shot("visit-doors-far", (172.0, 1.7, -8.0), (182.0, 2.2, -12.0), 50)
    bc.s1(c.slot, "tp", 178.6, 1.1, -13.2, "--yaw", 80)
    time.sleep(2)
    c.shot("visit-player")
    c.ask("talk")
    time.sleep(1.5)
    c.shot("visit-talk")
    c.check("he asked for the bread", "met True" in c.ask("status"))
    time.sleep(9)
    bc.s1(c.slot, "tp", 176.0, 1.1, -30.0, "--yaw", 180)
    ok, line = c.until(r"visitor Nave", 25)
    c.check("unseen he goes into the nave", ok, "" if ok else line[-500:])
    c.check("the page asks to break the bread", re.search(r"open \[\"(Break Daily Bread|Brich)", line), line[-300:])
    m = re.search(r"visitor Nave at \(([-\d., ]+)\)", line)
    if m:
        x, y, z = [float(v) for v in m.group(1).split(",")]
        c.shot("visit-nave", (x - 3.4, y + 1.7, z + .9), (x, y + 1.0, z), 45)
        bc.s1(c.slot, "tp", x - 2.2, y + 1, z, "--yaw", 90)
        time.sleep(1.5)
        c.shot("visit-nave-player")


def break_(c):
    before = c.bread()
    c.ask("break")
    time.sleep(1)
    c.check("one loaf is gone", c.bread() == before - 1 >= 0, (before, c.bread()))
    ok, line = c.until(r"offering scene: at", 20)
    c.check("the church opens", ok, "" if ok else line[-500:])
    for i in range(12):
        c.shot("real-%02d" % i)
        time.sleep(1.6)
    ok, line = c.until(r"offering scene: not running, last played", 40)
    c.check("the scene plays to its end", ok, "" if ok else line[-500:])
    ok, line = c.until(r"done True, day [1-9]", 15)
    c.check("the host records it", ok, "" if ok else line[-500:])
    # The waking on the mattress: the eyes open, his line, then the player stands.
    for i in range(6):
        c.shot("wake-%d" % i)
        time.sleep(1.2)
    trip = " ".join(c.run(MOTEL + "trip status", "phase|trip", 4000))
    time.sleep(6)
    where = bc.s1(c.slot, "where")
    c.check("the player can move and wakes in the Motel Room's cellar", re.search(r"-7\d\.", where), where[-300:] + trip[-200:])


def after(c):
    line = c.ask("status")
    c.check("the field gives 12 ears", "ears 12" in line, line[-500:] if "ears 12" not in line else "")
    c.check("the page is closed", "no page" in line, line[-300:] if "no page" not in line else "")
    ok, line = c.until(r"sold orders", 10)
    c.check("Mr. Vance takes orders for the decor", ok, re.search(r"sold [^|]*", line).group(0) if "sold" in line else line[-300:])
    c.check("the circle lies in the nave", "marks True" in line)
    c.shot("circle", (184.4, 2.6, -11.0), (187.2, .1, -11.0), 60)
    c.shot("circle-near", (186.0, .9, -12.0), (186.2, .1, -10.6), 50)
    c.shot("circle-far", (183.4, 1.7, -8.0), (188.0, .1, -11.6), 60)


def again(c):
    c.run("settime 2230")
    c.run("clearinventory")
    bc.s1(c.slot, "tp", CIRCLE[0], CIRCLE[1] + 1, CIRCLE[2], "--yaw", 90)
    time.sleep(2)
    c.ask("hold %s" % MOMENTS[0][1])
    c.run("baseddiag bread eat", "baseddiag bread:", 5000)
    ok, line = c.until(r"offering scene: at", 20)
    c.check("bread on the circle at night leads there again", ok, "" if ok else line[-500:])
    time.sleep(3)
    for name, second in MOMENTS:
        c.ask("hold %s" % second)
        time.sleep(1.2)
        c.shot("scene-" + name)
    c.ask("hold off")
    ok, line = c.until(r"offering scene: not running, last played", 30)
    c.check("and ends", ok, "" if ok else line[-500:])
    time.sleep(8)
    where = bc.s1(c.slot, "where")
    c.check("the player wakes on the circle", re.search(r"18[67]\.\d", where), where[-300:])
    c.shot("wake-circle")
    c.ask("lying on")
    time.sleep(2)
    c.shot("lying-body", (184.8, 1.7, -9.4), (187.0, .3, -11.0), 50)
    c.ask("lying off")


def decor(c):
    c.run("settime 1200")
    bc.s1(c.slot, "tp", 193.0, 1.1, -11.0)
    time.sleep(2)
    line = " ".join(c.run("baseddiag bread place %s 194.5 -8.0 0" % STAND, "baseddiag bread:|rror|xception", 8000))
    c.check("a candle stand can be placed", "placed at (" in line, line[-300:])
    line = c.ask("hang 197 1.9 -8 197 1.9 0")
    c.check("a cross hangs on the wall", "cross placed at (" in line, line[-300:])
    m = re.search(r"placed at \(([-\d., ]+)\) facing \(([-\d., ]+)\)", line)
    time.sleep(1.5)
    c.shot("stand-off", (193.0, 1.6, -9.6), (194.5, .8, -8.0), 45)
    line = c.ask("light on")
    c.check("the stand switches on", "lit 1" in c.ask("status"), line[-300:])
    time.sleep(1)
    c.shot("stand-on", (193.0, 1.6, -9.6), (194.5, .8, -8.0), 45)
    c.shot("stand-near", (194.1, 1.6, -8.9), (194.5, 1.3, -8.0), 40)
    if m:
        x, y, z = [float(v) for v in m.group(1).split(",")]
        fx, _, fz = [float(v) for v in m.group(2).split(",")]
        c.shot("cross", (x + fx * 2.2 + fz * .8, y + .1, z + fz * 2.2 - fx * .8), (x, y, z), 55)
    bc.s1(c.slot, "tp", 193.0, 1.1, -11.0)
    for name, item in (("stand", STAND), ("cross", CROSS)):
        c.run("clearinventory")
        c.run("give %s 1" % item, "never", 1200)
        c.run("baseddiag bread hold 0", "baseddiag bread:", 4000)
        target = (194.6, .1, -9.6) if name == "stand" else (199.0, 1.8, -3.5)
        bc.s1(c.slot, "cam", "shot", "--eye", 193.0, 1.785, -11.0, "--target", *target, "--hud", "show", "--settle", "40", "--sight", "off", "--keep")
        c.shot("ghost-" + name)
        bc.s1(c.slot, "cam", "release")
    c.run("baseddiag bread hold -1", "baseddiag bread:", 4000)


def save(c, slot):
    before = c.ask("status")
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
    time.sleep(10)
    line = c.ask("status")
    c.check("the offering is remembered", "done True" in line and "ears 12" in line and "marks True" in line and "no page" in line, line[-600:])
    for key in (r"stands (\d+)", r"lit (\d+)", r"crosses (\d+)"):
        was, now = re.search(key, before), re.search(key, line)
        c.check("%s as before" % key.split(" ")[0], was and now and was.group(1) == now.group(1) != "0", (was and was.group(1), now and now.group(1)))
    c.check("he still sells the decor", "sold orders" in line, re.search(r"sold [^|]*", line).group(0) if "sold" in line else "")
    c.shot("saved-stand", (193.0, 1.6, -9.6), (194.5, .8, -8.0), 45)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--only", default="setup,visit,break,after,again,decor,save")
    parser.add_argument("--out", default="")
    parser.add_argument("--save", type=int, default=5)
    args = parser.parse_args()
    c = Offering(args.slot)
    if args.out:
        os.makedirs(args.out, exist_ok=True)
        c.out = args.out
    steps = {"setup": setup, "visit": visit, "break": break_, "after": after, "again": again, "decor": decor}
    for name in args.only.split(","):
        save(c, args.save) if name == "save" else steps[name](c)
    print("%s barn offering: %d of %d failed" % ("FAIL" if c.failed else "PASS", c.failed, c.count))
    sys.exit(1 if c.failed else 0)


if __name__ == "__main__":
    main()
