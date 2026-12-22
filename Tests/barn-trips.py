"""The trips of Daily Bread and Last Rites, and the Last Supper of both.

Needs a Debug build of Based and MapExpansions, a loaded save and the Barn owned:

    python Tests/barn-trips.py --slot mptest2 [--only bread,beer,supper,guests,rules] [--out <folder>] [--at 45,120]

  bread   the trip at its moments: rye, window, halos, procession, Mr. Vance, the blow; afterwards everything is gone
  beer    the trip at its moments: song, lamps, heads, flood, dancers, hiccups, the drain; weight and lamps are back
  supper  the table from the first look to the waking; the Barn is whole again and the night is noted
  guests  customers on bread and beer
  rules   both products in one night lead to the supper, by day and a second time they do not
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

BREAD = [5, 30, 47, 60, 85, 104, 125, 152, 165, 185, 203, 208, 214, 226, 231, 236]
BEER = [6, 25, 45, 70, 86, 100, 122, 135, 160, 176, 195, 211, 226, 235, 238]
SUPPER = [5.6, 10, 13, 15.5, 24, 38, 56, 66, 68, 71, 75.8, 77.2]
# The same flight with the head turned: second, yaw, pitch.
ROUND = [(13, 0, -40), (17, 60, 20), (20, 100, 45), (23, -100, 40), (30, 70, 15), (38, -60, 20), (46, 80, 20), (56, -80, 15), (63, 0, 25), (64, 90, 40)]


class Trips(bo.Offering):
    at = None

    def trip(self, command="status"):
        return self.ask(command, topic="barntrip")

    def look(self, kind, seconds, wait=1.6):
        """Jumps to seconds of a trip and takes the player's own view."""
        line = ""
        for second in self.at or seconds:
            line = self.trip("%s %s" % (kind, second))
            time.sleep(wait)
            self.shot("%s-%05.1f" % (kind, second))
        return line

    def stand(self, x, z, yaw, y=1.1):
        bc.s1(self.slot, "tp", x, y, z, "--yaw", yaw)
        time.sleep(1.5)

    def errors(self, title):
        text = bc.s1(self.slot, "log", "--grep", "failed:|Exception|\\[ERROR\\]", "-n", 12)
        bad = [l for l in text.splitlines() if "Based" in l and ("failed" in l or "xception" in l or "ERROR" in l)]
        self.check(title + ": no error in the log", not bad, " / ".join(bad)[-700:])


def bread(c):
    c.run("settime 1700")
    c.stand(*STREET)
    c.look("bread", BREAD)
    line = c.trip()
    c.check("bread: rye grew where the player looked", re.search(r"rye \d+ of [1-9]", line), line[:400])
    c.trip("bread off")
    time.sleep(6)
    line = c.trip()
    c.check("bread: afterwards nothing is left", "window False" in line and "hoods 0" in line and "people 0" in line and "picture: normal" in line, line[:900])
    c.errors("bread")


def beer(c):
    c.run("settime 1700")
    c.stand(*STREET)
    line = c.look("beer", BEER)
    c.check("beer: the song plays", "song True" in line, line[:600])
    c.trip("beer off")
    time.sleep(3)
    line = c.trip()
    c.check("beer: afterwards nothing is left", "light False" in line and "lamps 0" in line and "barrels 0" in line and "picture: normal" in line, line[:900])
    c.errors("beer")


def supper(c):
    c.run("settime 2300")
    c.stand(176.0, -30.0, 0)
    c.trip("supper")
    time.sleep(3.2)
    line = c.trip()
    c.check("supper: twelve guests sit at the table", "guests 12" in line and "petals 0" not in line, line[:900])
    c.look("supper", SUPPER, 1.0)
    if not c.at:
        for second, yaw, pitch in ROUND:
            c.trip("supper %s %s %s" % (second, yaw, pitch))
            time.sleep(1)
            c.shot("supper-round-%02d-%s" % (second, yaw))
        c.trip("supper 72")
    ok, line = c.until("last supper: off", 25, "status", "barntrip")
    c.check("supper: it ends by itself", ok, line[:900])
    time.sleep(3)
    c.shot("supper-wake")
    where = bc.s1(c.slot, "where")
    c.check("supper: the player wakes on the circle", re.search(r"187\.\d+", where), where[:300])
    line = c.trip()
    c.check("supper: the Barn is drawn again and the night is noted", "hidden 0" in line and "tonight True" in line, line[:900])
    c.errors("supper")


def guests(c):
    c.run("settime 1500")
    c.stand(*STREET)
    for who, what, ahead, right in (("jessi_waters", "bread", 3.6, -1.6), ("beth_penn", "beer", 4.2, .6), ("peter_file", "beer", 4.2, 1.8)):
        c.trip("guest %s %s %s %s" % (who, what, ahead, right))
    time.sleep(3)
    c.shot("guests-0")
    time.sleep(3)
    c.shot("guests-1")
    time.sleep(6)
    c.shot("guests-2")
    line = c.trip()
    c.check("guests: they are on bread and beer", "jessi_waters" in line or "beth_penn" in line, line[:900])
    for who in ("jessi_waters", "beth_penn", "peter_file"):
        c.trip("guest %s off" % who)
    c.errors("guests")


def rules(c):
    c.trip("sober")
    c.run("settime 1300")
    c.trip("take bread")
    time.sleep(1)
    c.trip("take beer")
    time.sleep(1)
    line = c.trip()
    c.check("rules: by day bread and beer are two trips", "last supper: off" in line and "beer trip: second" in line, line[:900])
    c.trip("sober")
    c.run("settime 2300")
    # Asked at night: by day no night is running that it could count for.
    line = c.trip()
    had = "tonight True" in line
    c.trip("take bread")
    time.sleep(1)
    c.trip("take beer")
    time.sleep(2)
    line = c.trip()
    if had:
        c.check("rules: a second supper in one night does not come", "last supper: off" in line, line[:900])
    else:
        c.check("rules: at night both together are the supper", "last supper: second" in line, line[:900])
        c.trip("supper off")
        time.sleep(3)
    c.trip("sober")
    c.errors("rules")


# A street with lamps, houses and people: x, z, yaw, y.
STREET = (28.0, 4.0, 25, 1.2)
PARTS = {"bread": bread, "beer": beer, "supper": supper, "guests": guests, "rules": rules}

if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--slot", required=True)
    p.add_argument("--only", default=",".join(PARTS))
    p.add_argument("--out")
    p.add_argument("--at", help="only these seconds")
    p.add_argument("--street", help="x,z,yaw,y of the place the trips are looked at")
    a = p.parse_args()
    if a.out:
        os.makedirs(a.out, exist_ok=True)
    if a.street:
        STREET = tuple(float(v) for v in a.street.split(","))
    c = Trips(a.slot)
    c.out = a.out
    c.at = [float(v) for v in a.at.split(",")] if a.at else None
    for part in a.only.split(","):
        PARTS[part](c)
    print("%s barn trips: %d of %d failed" % ("FAIL" if c.failed else "PASS", c.failed, c.count))
    sys.exit(1 if c.failed else 0)
