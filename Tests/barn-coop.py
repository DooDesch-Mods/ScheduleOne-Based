"""In-game check of the Barn with a joined player: PASS or FAIL per check, exit 0 only when all pass.

  builds   the joined player orders the greenhouse, and all four finished builds stand at both players
  sack     the joined player takes the seeds from the sack, and the host's copy knows it
  offering the joined player brings the bread, meets Mr. Vance and plays the scene while the host stands by; both know the
           end, see the circle and get twelve ears
  decor    a stand the host placed is lit by the joined player and burns at both

Needs Debug builds of MapExpansions and Based in both slots, the client joined (Workspace/tools/session/duo.ps1 -Join), and
a fresh save on the host.

    python _wt-Based-barn/Tests/barn-coop.py --host mptest2 --client mptest3 [--out DIR]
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
SEED = "based_ryeseed"
STATES = ("based_barn_greenhouse", "based_barn_cellar", "based_barn_dock", "based_barn_lean_to")


class Peer(bo.Offering):
    def __init__(self, slot, name):
        super().__init__(slot)
        self.name = name

    def check(self, name, ok, detail=""):
        super().check("%s: %s" % (self.name, name), ok, detail)
        return ok

    def log(self, offset=0):
        with open(self.game.log_path(), "rb") as handle:
            handle.seek(offset)
            return handle.read().decode("utf-8", errors="replace")

    def size(self):
        return os.path.getsize(self.game.log_path())

    def seen(self, pattern, offset, seconds):
        end = time.time() + seconds
        while time.time() < end:
            if re.search(pattern, self.log(offset)):
                return True
            time.sleep(1)
        return False

    def at(self, x, y, z):
        """Puts the player there and tells where they stand after the fall."""
        bc.s1(self.slot, "tp", x, y, z)
        time.sleep(2.5)
        m = re.search(r'"position":\s*\[\s*([-\d.e]+),\s*([-\d.e]+),\s*([-\d.e]+)', bc.s1(self.slot, "where"))
        return tuple(float(v) for v in m.groups()) if m else None

    def pockets(self, item, count):
        """The game's own give does nothing on a client."""
        return " ".join(self.run("baseddiag brew have %s %d" % (item, count), "in the pockets", 5000))


def out_of_creator(client):
    """A player who is new to the save stands in the character creator some time after the join, and no task starts over it."""
    for _ in range(12):
        if "not open" not in " ".join(client.run(bo.MOTEL + "creator", "creator", 8000)):
            return True
        time.sleep(2)
    return False


def builds(host, client):
    host.run("setowned barn")
    host.run("changecash 40000")
    host.run("mxreach clear barn -10 -10 80 80", "mxreach", 8000)
    host.run("baseddiag site=barn blockers clear", "blockers", 5000)
    host.run("baseddiag site=barn buy rights", "buy rights", 5000)
    time.sleep(3)
    marks = host.size(), client.size()
    client.run("baseddiag tip wallet 20000", "wallet", 5000)
    time.sleep(1)
    line = " ".join(client.run("baseddiag site=barn buy construction ray.barn-greenhouse", "buy construction", 8000))
    client.check("orders the greenhouse", host.seen(r"Construction quest of ray\.barn/ray\.barn-greenhouse started", marks[0], 15), line[-300:])
    client.check("sees the order day", client.seen(r"world state: 'based_barn_greenhouse' applied 'order'", marks[1], 30))
    for build in ("greenhouse", "cellar", "dock", "lean-to"):
        host.run("baseddiag site=barn phase %s:complete" % build, "construction moved to|Exception", 90000)
        time.sleep(4)
    for state in STATES:
        client.check("%s is complete" % state, client.seen(r"world state: '%s' applied 'complete'" % state, marks[1], 40))
    for peer in (host, client):
        for room, x, y, z, floor in (("greenhouse", 191.0, 1.6, -24.0, .3), ("cellar", 189.7, -1.6, -11.0, -3.0), ("lean-to", 191.0, 1.4, -1.8, .1)):
            stands = peer.at(x, y, z)
            peer.check("stands on the floor of the %s" % room, stands is not None and floor - .1 < stands[1] < floor + 1.6 and abs(stands[0] - x) < .6, stands)
    client.shot("coop-cellar", (185.0, -1.3, -17.0), (197.0, -2.2, -8.0), 60)


def sack(host, client):
    client.run("clearinventory")
    client.run("baseddiag bread take", "baseddiag bread:", 5000)
    time.sleep(2)
    line = " ".join(client.run("baseddiag bread status", "baseddiag bread:", 5000))
    client.check("gets ten seeds from the sack", re.search(re.escape(SEED) + r"=10", line), line[-400:])
    for peer in (host, client):
        line = " ".join(peer.run("baseddiag bread status", "baseddiag bread:", 5000))
        peer.check("the sack is empty for today", "sack empty True" in line, line[-400:])


def offering(host, client):
    bo.setup(host)
    bc.s1(host.slot, "tp", 172.0, 1.1, -34.0)
    client.run("clearinventory")
    host.run("clearinventory")
    host.ask("fact harvest 0")
    time.sleep(2)
    client.pockets("based:daily-bread", 2)
    for peer in (client, host):
        ok, line = peer.until(r"harvest [1-9]", 20)
        peer.check("the harvest is noted", ok, "" if ok else line[-400:])
    bc.s1(client.slot, "tp", 176.0, 1.1, -30.0, "--yaw", 180)
    host.run("settime 2200")
    for peer in (client, host):
        ok, line = peer.until(r"visitor Doors", 30)
        peer.check("he stands before the doors", ok, "" if ok else line[-500:])
    bc.s1(client.slot, "tp", 178.6, 1.1, -13.2, "--yaw", 80)
    time.sleep(2)
    client.ask("talk")
    time.sleep(2)
    client.check("he asked for the bread", "met True" in client.ask("status"))
    time.sleep(9)
    bc.s1(client.slot, "tp", 176.0, 1.1, -30.0, "--yaw", 180)
    ok, line = client.until(r"visitor Nave", 30)
    client.check("unseen he goes into the nave", ok, "" if ok else line[-500:])
    bc.s1(host.slot, "tp", 183.6, 1.1, -14.0, "--yaw", 60)
    bc.s1(client.slot, "tp", 185.0, 1.1, -11.0, "--yaw", 90)
    time.sleep(2)
    client.ask("break")
    ok, line = client.until(r"offering scene: at", 20)
    client.check("the church opens", ok, "" if ok else line[-500:])
    line = host.ask("status")
    host.check("stays in the Barn", "offering scene: not running, last never played" in line, line[-300:])
    # What the host sees while the other lies there.
    host.shot("coop-host-sees")
    host.shot("coop-host-circle", (184.0, 1.8, -13.4), (187.2, .3, -11.0), 55)
    ok, line = client.until(r"offering scene: not running, last played", 80)
    client.check("the scene plays to its end", ok, "" if ok else line[-500:])
    # Whoever brought the bread is through with it; the other one can still do it.
    for peer, pattern in ((client, r"done True, day [1-9]"), (host, r"done False, day [1-9]")):
        ok, line = peer.until(pattern, 20)
        peer.check("the offering is done", ok, "" if ok else line[-500:])
        line = peer.ask("status")
        peer.check("the field gives 12 ears and the circle lies in the nave", "ears 12" in line and "marks True" in line, line[-500:])


def brew(host, client):
    """One batch from ears to bottles, each step at another peer; both have to see the same station."""
    host.run("settime 1000")
    for peer in (host, client):
        bc.s1(peer.slot, "tp", 193.0 if peer is host else 192.0, 1.1, -11.0)
    time.sleep(2)
    for item, x in (("based_brewkettle", 194.5), ("based_beerbarrel", 189.0)):
        line = " ".join(host.run("baseddiag bread place %s %s -8.0 0" % (item, x), "baseddiag bread:|rror|xception", 8000))
        host.check("places " + item, "placed at (" in line, line[-300:])

    def both(name, pattern, seconds=15):
        for peer in (host, client):
            ok, line = peer.until(pattern, seconds, "status", "brew")
            peer.check(name, ok, "" if ok else line[-600:])

    both("sees both stations", r"based_brewkettle at .*MissingIngredients.*based_beerbarrel at .*MissingIngredients|based_beerbarrel at .*MissingIngredients.*based_brewkettle at .*MissingIngredients")
    bc.s1(client.slot, "tp", 194.5, 1.1, -10.0)
    client.run("baseddiag brew load", "baseddiag brew:", 5000)
    both("the client's ears lie in the kettle", r"based_brewkettle at [^|]*Ready, in 8")
    client.run("baseddiag brew start", "baseddiag brew:", 5000)
    both("the kettle cooks", r"based_brewkettle at [^|]*Cooking, in 0")
    bc.s1(host.slot, "tp", 194.5, 1.1, -10.5)
    time.sleep(1)
    host.run("baseddiag brew done", "baseddiag brew:", 5000)
    both("the wort waits to be drained", r"based_brewkettle at [^|]*Ready, in 0, young 1")
    client.run("baseddiag brew start", "baseddiag brew:", 5000)
    both("the wort is drained", r"based_brewkettle at [^|]*young 0, out 1 based_blackwort", 20)
    client.run("baseddiag brew take", "baseddiag brew:", 5000)
    both("the client took the wort", r"based_brewkettle at [^|]*out 0")
    for peer in (host, client):
        bc.s1(peer.slot, "tp", 189.0, 1.1, -10.0 if peer is host else -10.6)
    time.sleep(1)
    host.run("baseddiag brew load", "baseddiag brew:", 5000)
    both("the wort lies in the barrel", r"based_beerbarrel at [^|]*Ready, in 1")
    client.run("baseddiag brew start", "baseddiag brew:", 5000)
    both("the barrel ferments", r"based_beerbarrel at [^|]*Cooking, in 0")
    host.run("baseddiag brew done", "baseddiag brew:", 5000)
    both("the barrel waits for the tap", r"based_beerbarrel at [^|]*Ready, in 0, young 8")
    client.run("baseddiag brew start", "baseddiag brew:", 5000)
    both("eight bottles stand there", r"based_beerbarrel at [^|]*young 0, out 8 based:last-rites", 25)
    line = " ".join(client.run("baseddiag brew take", "baseddiag brew:", 5000))
    client.check("carries eight bottles", "8 in based_beerbottle" in line, line[-300:])


def beerstory(host, client):
    """The recipe, Hank's find and the loaves on the tray, each read by the other peer."""
    bc.enter(host, "cellar")
    out_of_creator(client)
    client.run("baseddiag brew gear read", "baseddiag brew:", 5000)
    time.sleep(1)
    client.shot("coop-client-recipe")
    client.run("baseddiag brew gear shut", "baseddiag brew:", 3000)
    for peer in (host, client):
        ok, line = peer.until(r"recipe True, asked 0.*hank \"I need", 15, "gear", "brew")
        peer.check("after the client's reading both can ask Hank", ok, "" if ok else line[:300])
    host.run("clearinventory")
    host.run("changecash 5000")
    time.sleep(1)
    client.run("baseddiag brew gear hank", "baseddiag brew:", 5000)
    time.sleep(1)
    host.run("settime 1000")
    host.run("baseddiag brew gear due", "Hank calls", 9000)
    client.run("baseddiag brew gear answer", "baseddiag brew:", 5000)
    for peer in (host, client):
        ok, line = peer.until(r"news True, paid False, bought 0, lot 3", 15, "gear", "brew")
        peer.check("Hank's news reach both and the find stands behind the store", ok, "" if ok else line[:400])
    host.run("baseddiag brew gear pay", "Hank got|refused|no cash", 6000)
    ok, line = client.until(r"paid True", 15, "gear", "brew")
    client.check("the host's payment counts for both", ok, "" if ok else line[:400])
    host.run("baseddiag brew gear take", "fetched|not taken", 6000)
    for peer in (host, client):
        ok, line = peer.until(r"bought 3", 15, "gear", "brew")
        peer.check("what the host fetched is noted", ok, "" if ok else line[:300])
    for peer in (host, client):
        bc.s1(peer.slot, "tp", 190.0 if peer is host else 189.0, -2.0, -14.0, "--yaw", 180)
    time.sleep(2)
    host.run("baseddiag bread place laboven 190.0 -15.5 180", "baseddiag bread:|rror|xception", 8000)
    time.sleep(2)
    host.run("baseddiag bread bake", "baseddiag bread:", 5000)
    for peer in (host, client):
        ok, line = peer.until(r"batches 1 of 8", 12, "oven state", "bread")
        peer.check("eight loaves lie in the oven", ok, "" if ok else line[:300])
    # Every peer counts the oven's minutes itself; "bake" let them pass at the host alone.
    client.ask("oven done", topic="bread")
    client.ask("oven open", topic="bread")
    time.sleep(1)
    client.ask("oven begin", topic="bread")
    time.sleep(2)
    client.ask("oven cut", topic="bread")
    time.sleep(5)
    for peer in (host, client):
        ok, line = peer.until(r"batches 0.*bakes nothing.*out 8", 12, "oven state", "bread")
        peer.check("the client's crosses give eight pieces", ok, "" if ok else line[:400])
    client.ask("oven close", topic="bread")


def trips(host, client):
    """Beer and bread of one player, seen by the other."""
    host.run("settime 1500")
    host.at(28.0, 1.2, 4.0)
    client.at(29.4, 1.2, 7.0)
    bc.s1(host.slot, "tp", 28.0, 1.2, 4.0, "--yaw", 25)
    bc.s1(client.slot, "tp", 29.4, 1.2, 7.0, "--yaw", 205)
    for what, seen in (("beer", r"others: bread 0, beer 1"), ("bread", r"others: bread 1, beer 0")):
        client.run("baseddiag barntrip take " + what, "baseddiag barntrip:", 5000)
        ok, line = host.until(seen, 15, "status", "barntrip")
        host.check("sees the client on " + what, ok, "" if ok else line[-400:])
        time.sleep(3)
        host.shot("coop-host-sees-" + what)
        host.shot("coop-face-" + what, (29.0, 1.75, 5.9), (29.4, 1.65, 6.75), 40)
        for peer in (client, host):
            peer.run("baseddiag barntrip sober", "baseddiag barntrip:", 5000)
        ok, line = host.until(r"others: bread 0, beer 0", 15, "status", "barntrip")
        host.check("sees the client sober again", ok, "" if ok else line[-400:])


def decor(host, client):
    host.run("settime 1200")
    for peer in (host, client):
        bc.s1(peer.slot, "tp", 193.0 if peer is host else 192.0, 1.1, -11.0)
    time.sleep(2)
    line = " ".join(host.run("baseddiag bread place %s 194.5 -8.0 0" % bo.STAND, "baseddiag bread:|rror|xception", 8000))
    host.check("places a candle stand", "placed at (" in line, line[-300:])
    ok, line = client.until(r"stands 1", 15)
    client.check("sees the stand", ok, "" if ok else line[-300:])
    client.ask("light on")
    for peer in (client, host):
        ok, line = peer.until(r"lit 1", 10)
        peer.check("the stand burns", ok, "" if ok else line[-300:])
    client.shot("coop-client-stand", (193.0, 1.6, -9.6), (194.5, .8, -8.0), 45)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--host", required=True)
    parser.add_argument("--client", required=True)
    parser.add_argument("--only", default="builds,sack,offering,brew,beerstory,trips,decor")
    parser.add_argument("--out", default="")
    args = parser.parse_args()
    host, client = Peer(args.host, "host"), Peer(args.client, "client")
    if args.out:
        os.makedirs(args.out, exist_ok=True)
        host.out = client.out = args.out
    begin = host.size(), client.size()
    out_of_creator(client)
    for peer in (host, client):
        peer.run("setpoliceignoreplayers true")
    steps = {"builds": builds, "sack": sack, "offering": offering, "brew": brew, "beerstory": beerstory, "trips": trips, "decor": decor}
    for name in args.only.split(","):
        steps[name](host, client)
    for peer, offset in zip((host, client), begin):
        errors = [l.strip()[:260] for l in peer.log(offset).splitlines() if "[ERROR] [Based]" in l or "[ERROR] [MapExpansions]" in l]
        peer.check("no error of Based or MapExpansions in the log", not errors, errors[:4])
    failed = host.failed + client.failed
    print("%s barn co-op: %d of %d failed" % ("FAIL" if failed else "PASS", failed, host.count + client.count))
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
