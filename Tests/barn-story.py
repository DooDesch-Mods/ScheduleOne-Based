"""The loaves on the oven's tray and the way to the beer: recipe, Hank's find, journal, Mr. Vance in the cellar.

Needs a Debug build of Based and MapExpansions, a loaded save and the Barn owned (`setowned barn`):

    python Tests/barn-story.py --slot mptest2 [--only loaves,recipe,hank,journal,vance] [--out <folder>]

  loaves   eight loaves rise in the oven, get their crosses and lie in the output as eight pieces
  recipe   the sheet sticks behind the sack; reading it is noted and both clerks can be asked
  hank     asked, he calls a day later; paid once, kettle and barrel are fetched behind his store; then he sells more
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

    def choices(self):
        found = self.game.call("ui_find", {"query": "Dialogue"}, timeout_ms=8000) or {}
        return [e.get("label") or "" for e in (found.get("result") or {}).get("elements") or [] if "DialogueChoice" in (e.get("path") or "")]

    def pick(self, words, seconds=10):
        """Clicks the choice with these words in the open conversation; skips lines that offer none."""
        seen, end = [], time.time() + seconds
        while time.time() < end:
            seen = self.choices()
            hit = next((label for label in seen if words in label), None)
            if hit:
                self.game.call("ui_click", {"query": hit}, timeout_ms=8000)
                time.sleep(.9)
                return True, seen
            if not seen:
                self.game.call("dialogue_continue", {}, timeout_ms=5000)
            time.sleep(.5)
        return False, seen

    def talk(self, who, *picks):
        """A conversation at the counter: clicks the picks one after the other, with a picture after each."""
        where = {"dan": (-20.5, -2.9, 136.4, 0), "hank": (107.3, 1.1, 24.9, 180)}[who]
        bc.s1(self.slot, "tp", *where[:3], "--yaw", where[3])
        time.sleep(2)
        self.gear("talk " + who)
        time.sleep(1.2)
        for i, words in enumerate(picks):
            ok, seen = self.pick(words)
            self.check("%s: he can be told \"%s\"" % (who, words), ok, "" if ok else seen)
            time.sleep(1.8)
            self.shot("talk-%s-%s" % (who, re.sub("[^a-z]+", "-", words.lower())[:24]))
        for _ in range(6):
            self.game.call("dialogue_continue", {}, timeout_ms=5000)
            time.sleep(.3)
        self.gear("talk end-" + who)
        time.sleep(.6)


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
    bc.s1(c.slot, "tp", 184.3, -2.0, -11.3, "--yaw", 270)
    time.sleep(1.5)
    c.shot("recipe-niche", (184.2, -1.35, -11.0), (182.9, -1.62, -11.2), 48)
    c.shot("recipe-near", (183.55, -1.45, -11.28), (182.85, -1.66, -11.40), 48)
    line = c.gear("read")
    time.sleep(1)
    c.shot("recipe-read")
    line = c.gear()
    c.check("recipe: reading it is noted", "recipe True" in line, line[:400])
    c.gear("shut")


def hank(c):
    c.run("clearinventory")
    c.run("changecash 9000")
    c.run("settime 1000")
    time.sleep(2)
    line = c.gear()
    c.check("hank: both clerks can be asked", 'dan "Do you sell' in line and 'hank "I need a kettle' in line, line[:500])
    c.talk("dan", "Do you sell brew kettles")
    ok, line = c.until(r'asked 1.*dan ""', 8, "gear", "brew")
    c.check("hank: Dan is asked once", ok, line[:400])
    c.talk("hank", "I need a kettle")
    ok, line = c.until(r'asked 3, due False, news False.*hank "Any luck', 8, "gear", "brew")
    c.check("hank: he looks around and does not call on the same day", ok, line[:400])
    text = " ".join(c.run("baseddiag brew gear due", "Hank calls|no phone|not place", 9000))
    c.check("hank: on his day the phone rings", "the phone rings, Hank calls" in text, text[-300:])
    time.sleep(2)
    c.shot("hank-call")
    c.gear("answer")
    ok, line = c.until(r"news True, paid False, bought 0, lot 3", 8, "gear", "brew")
    c.check("hank: after his news both stand behind the store", ok, line[:400])
    bc.s1(c.slot, "tp", 123.9, 1.1, 24.6, "--yaw", 120)
    time.sleep(2.5)
    c.shot("hank-lot", (122.9, 1.8, 25.4), (125.8, .7, 22.4), 62)
    c.shot("hank-lot-near", (124.0, 1.6, 21.0), (125.8, .7, 21.7), 60)
    c.gear("take")
    time.sleep(1)
    line = c.gear()
    c.check("hank: nothing is fetched before it is paid", "bought 0" in line, line[:400])
    before = float(((c.game.call("get_state", {}, timeout_ms=6000) or {}).get("result") or {}).get("cash") or 0)
    c.talk("hank", "I am here for the kettle", "Here is the money")
    after = float(((c.game.call("get_state", {}, timeout_ms=6000) or {}).get("result") or {}).get("cash") or 0)
    c.check("hank: both cost $3,700", abs(before - after - 3700) < 1, (before, after))
    bc.s1(c.slot, "tp", 123.9, 1.1, 24.6, "--yaw", 120)
    time.sleep(1)
    c.shot("hank-lot-paid", (124.0, 1.6, 21.0), (125.8, .7, 21.7), 60)
    text = " ".join(c.run("baseddiag brew gear take", BARREL + " fetched", 8000))
    ok, line = c.until(r"paid True, bought 3, lot 0", 8, "gear", "brew")
    c.check("hank: both are fetched and gone from the grass", ok, line[:400])
    c.check("hank: one of each in the pockets", KETTLE + " fetched" in text and BARREL + " fetched" in text, text[-400:])
    time.sleep(1.5)
    c.talk("hank", "I need another kettle", "Beer Barrel - $1,200")
    last = float(((c.game.call("get_state", {}, timeout_ms=6000) or {}).get("result") or {}).get("cash") or 0)
    c.check("hank: he sells another barrel for $1,200", abs(after - last - 1200) < 1, (after, last))


def journal(c):
    time.sleep(2)
    line = c.gear()
    page = line[line.find("journal Last Rites"):]
    c.check("journal: the page is open and asks for the wort", re.search(r"0:done 1:done 2:done 3:done 4:done 5:done 6:(open|done 7:open)", page), page[:400])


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


PARTS = {"loaves": loaves, "recipe": recipe, "hank": hank, "journal": journal, "vance": vance}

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
