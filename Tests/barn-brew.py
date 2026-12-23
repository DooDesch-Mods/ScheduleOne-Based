"""Brewing in the Barn: the brew kettle, the beer barrel and Last Rites.

Needs a Debug build of Based and MapExpansions, a loaded save and the Barn owned:

    python Tests/barn-brew.py --slot mptest2 [--only batch,pour,window,save,chemist] [--out <folder>]

  batch    a batch from eight ears to eight bottles, through the panel's button and the game's own cook time
  pour     the bucket held over the funnel, tipped with care, and the bung driven in with fast blows
  window   the lab oven's window, left open, does not stand over the brewing
  drink    a bottle in the hand has no bag, pops open, is drunk, and one bottle is gone
  save     the kettle cooking, a barrel fermenting, one waiting for its tap, bottles in a station and in the pockets:
           all as before after a reload
  chemist  a chemist starts the kettle and the barrel, taps it, and the bottles lie in the barrel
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
KETTLE, BARREL = "based_brewkettle", "based_beerbarrel"


class Brew(bo.Offering):
    def brew(self, command="status"):
        return self.ask(command, topic="brew")

    def station(self, line, name, index=0):
        found = [p for p in line.split(" | ") if p.strip().startswith(name + " at ")]
        return found[index] if len(found) > index else ""

    def expect(self, title, name, pattern, seconds=15):
        ok, line = self.until(name + r" at [^|]*" + pattern, seconds, "status", "brew")
        self.check(title, ok, "" if ok else line[-700:])
        return ok

    def stand(self, x, z):
        bc.s1(self.slot, "tp", x, 1.1, z)
        time.sleep(1.2)

    def place(self, item, x, z):
        line = " ".join(self.run("baseddiag bread place %s %s %s 0" % (item, x, z), "baseddiag bread:|rror|xception", 8000))
        self.check("places %s at %s, %s" % (item, x, z), "placed at (" in line, line[-300:])


def work(c, name, hand):
    """The hand work through the panel's button with a script's hand; a picture of every step. Returns the marks."""
    c.brew("open")
    time.sleep(1.5)
    c.shot("%s-panel" % name)
    line = c.brew("begin " + hand)
    seen, end = [], time.time() + 150
    while time.time() < end:
        step = re.search(r"work: (\w+)", line)
        step = step.group(1) if step else "?"
        if step == "none":
            break
        seen.append(step)
        c.shot("%s-%s-%d" % (name, step.lower(), seen.count(step)))
        line = c.brew()
    marks = re.search(r"marks ([\d./]*)", line)
    marks = [float(m) for m in marks.group(1).split("/") if m] if marks else []
    c.check("%s: the hand work runs to its end" % name, "work: none" in line and marks, (sorted(set(seen)), line[-400:]))
    time.sleep(.8)
    c.shot("%s-after" % name)
    c.brew("close")
    return marks


def empty(c):
    c.run("setowned barn")
    c.run("mxreach clear barn -10 -10 80 80", "mxreach", 8000)
    c.run("clearinventory")
    c.run("settime 1000")
    c.stand(193.0, -11.0)


def batch(c):
    empty(c)
    line = c.brew()
    c.check("stations, wort, bottle and beer are registered", "registry True/True" in line and "registry True/True/True/True" in line, line[-300:])
    c.place(KETTLE, 194.5, -8.0)
    c.place(BARREL, 189.0, -8.0)
    c.stand(194.5, -10.0)
    c.expect("an empty kettle asks for rye", KETTLE, "MissingIngredients, in 0")
    c.brew("load")
    c.expect("eight ears make it ready", KETTLE, "Ready, in 8")
    c.brew("open")
    c.brew("begin good")
    time.sleep(3)
    line = c.brew("escape")
    c.check("stopping half way costs nothing", re.search(KETTLE + r" at [^|]*Ready, in 8", line) and "work: none" in line, line[-500:])
    c.brew("close")
    marks = work(c, "kettle", "good")
    c.check("a good hand brews well", marks and sum(marks) / len(marks) >= .8, marks)
    c.expect("the last step starts the kettle", KETTLE, r"Cooking, in 0.*left 2[34]\d min")
    c.shot("kettle-cooking", (195.6, 1.75, -9.7), (194.5, .85, -8.0), 45)
    c.brew("done")
    c.expect("the wort waits in the kettle until it is drained", KETTLE, "Ready, in 0, young 1, out 0")
    c.shot("kettle-ready", (195.6, 1.75, -9.7), (194.5, .85, -8.0), 45)
    marks = work(c, "drain", "good")
    c.check("a good hand drains well", marks and sum(marks) / len(marks) >= .8, marks)
    c.expect("drained it gives one bucket of better wort", KETTLE, "young 0, out 1 based_blackwort Premium", 20)
    c.shot("kettle-wort", (195.6, 1.75, -9.7), (194.5, .85, -8.0), 45)
    line = c.brew("take")
    c.check("the wort is in the pockets", "1 x based_blackwort" in line, line[-200:])
    c.stand(189.0, -10.0)
    c.brew("load")
    marks = work(c, "barrel", "bad")
    c.check("a clumsy hand spills", marks and min(marks) < .8, marks)
    # The loaded wort is standard: a mean under .4 costs one quality, and the good tapping gives one back.
    beer = "Premium" if sum(marks) / len(marks) >= .4 else "Standard"
    c.shot("barrel-ferments", (190.6, 1.6, -9.6), (189.7, .9, -7.0), 45)
    c.expect("the barrel ferments for a day", BARREL, r"Cooking, in 0.*left 14\d\d min")
    c.brew("done")
    c.expect("the young beer waits for the tap", BARREL, "Ready, in 0, young 8, out 0")
    marks = work(c, "tap", "good")
    c.check("a good hand taps well", marks and sum(marks) / len(marks) >= .8, marks)
    c.expect("tapped it gives eight bottles one quality better", BARREL, "young 0, out 8 based:last-rites " + beer, 20)
    c.shot("barrel-bottles", (190.6, 1.6, -9.6), (189.7, .9, -7.0), 45)
    line = c.brew("take")
    c.check("eight bottles are in the pockets", "8 in based_beerbottle " + beer in line, line[-300:])
    time.sleep(2)
    line = c.brew()
    c.check("the beer is discovered", "discovered True" in line, line[-300:])


def pour(c):
    empty(c)
    c.place(BARREL, 189.0, -8.0)
    c.stand(189.0, -10.0)
    c.brew("load")
    marks = work(c, "pour", "good")
    c.check("a good hand pours and locks well", len(marks) == 2 and min(marks) >= .8, marks)


def drink(c):
    c.run("clearinventory")
    c.ask("sober", topic="barntrip")
    c.brew("have bottle 2")
    line = c.brew("drink go")
    c.check("a bottle is in the hand", "rror" not in line and "no bottle" not in line, line[-300:])
    states = []
    for i in range(9):
        c.shot("drink-%d" % i)
        states.append(c.brew("drink"))
        if "open True" in states[-1] and re.search(r"second [1-9]", states[-1]):
            c.shot("drink-gulp-%d" % i)
    c.check("the bottle pops open", any("open True" in s for s in states), states)
    c.check("it is at the mouth for seconds", any(re.search(r"second [1-9]", s) for s in states), states)
    time.sleep(4)
    line = c.ask("status", topic="barntrip")
    c.check("the effect begins", re.search(r"Anthony|fire|last rites", line, re.I), line[-500:])
    c.shot("drink-after")
    c.ask("sober", topic="barntrip")


def window(c):
    empty(c)
    c.place(KETTLE, 194.5, -8.0)
    c.ask("place laboven 191.0 -8.0 180", topic="bread")
    c.stand(191.0, -10.0)
    c.ask("oven open", topic="bread")
    time.sleep(1)
    line = c.brew()
    c.check("the oven's window stands open", "oven window open" in line, line[-300:])
    c.stand(194.5, -10.0)
    c.brew("load")
    c.brew("open")
    c.brew("begin good")
    time.sleep(1.5)
    line = c.brew()
    c.shot("window-closed")
    c.check("it is closed when the brewing begins", "oven window closed" in line and "work: Grind" in line, line[-300:])
    c.brew("escape")
    c.brew("close")


def save(c, slot):
    empty(c)
    c.brew("have bottle 3")
    c.brew("have based_blackwort 1")
    c.place(KETTLE, 194.5, -8.0)
    for x in (189.0, 186.0):
        c.place(BARREL, x, -8.0)
    c.stand(194.5, -10.0)
    c.brew("load")
    c.brew("start")
    c.stand(189.0, -10.0)
    c.brew("load")
    c.brew("start")
    c.stand(186.0, -10.0)
    c.brew("load")
    c.brew("start")
    c.brew("done")
    c.expect("one barrel waits for the tap before the save", BARREL, "Ready, in 0, young 8")
    before = c.brew()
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
    after = c.brew()
    c.check("three stations are back", after.count(BARREL + " at ") == 2 and after.count(KETTLE + " at ") == 1, after[-700:])
    left = lambda line, name: sorted(int(v) for v in re.findall(name + r" at [^|]*left (\d+) min", line))
    was, now = left(before, KETTLE), left(after, KETTLE)
    c.check("the kettle cooks on", was and now and 0 < now[0] <= was[0], (was, now))
    was, now = left(before, BARREL), left(after, BARREL)
    c.check("one barrel ferments on", was and now and 0 < now[-1] <= was[-1], (was, now))
    c.expect("the other still waits for the tap", BARREL, "Ready, in 0, young 8")
    line = c.brew("have bottle 1")
    c.check("the bottles in the pockets are still bottles", re.search(r"4 in based_beerbottle", line), line[-300:])
    c.stand(186.0, -10.0)
    c.brew("start")
    c.expect("the saved barrel can be tapped", BARREL, "young 0, out 8 based:last-rites", 20)


def chemist(c):
    empty(c)
    c.place(KETTLE, 194.5, -8.0)
    c.place(BARREL, 189.0, -8.0)
    for x in (194.5, 189.0):
        c.stand(x, -10.0)
        c.brew("load")
    # A chemist without a locker and the day's pay does not work.
    c.stand(193.0, -11.0)
    c.place("locker", 192.0, -12.5)
    c.run("addemployee chemist barn")
    time.sleep(6)
    line = " ".join(c.run("baseddiag brew chemist", "baseddiag brew:|rror|xception", 15000))
    c.check("a chemist is assigned to both", "assigned 2" in line, line[-300:])
    c.expect("the chemist starts the kettle", KETTLE, "Cooking, in 0", 150)
    c.expect("the chemist starts the barrel", BARREL, "Cooking, in 0", 150)
    c.stand(189.0, -10.0)
    c.brew("done")
    c.expect("the barrel is full", BARREL, "young 8", 15)
    c.expect("the chemist taps it", BARREL, "young 0, out 8 based:last-rites", 150)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--only", default="batch,pour,drink,window,save,chemist")
    parser.add_argument("--out", default="")
    parser.add_argument("--save", type=int, default=5)
    args = parser.parse_args()
    c = Brew(args.slot)
    if args.out:
        os.makedirs(args.out, exist_ok=True)
        c.out = args.out
    for name in args.only.split(","):
        save(c, args.save) if name == "save" else {"batch": batch, "pour": pour, "drink": drink, "window": window, "chemist": chemist}[name](c)
    print("%s barn brew: %d of %d failed" % ("FAIL" if c.failed else "PASS", c.failed, c.count))
    sys.exit(1 if c.failed else 0)


if __name__ == "__main__":
    main()
