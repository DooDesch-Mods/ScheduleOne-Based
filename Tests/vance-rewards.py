"""
In-game check of the Room One chapter rewards (Based Content/MotelRoom/VanceRewards, VanceVigil, VanceRobe): Vigil's double
value (only the right chain), the customers' text after Vigil, Mr. Vance's wares 25 % cheaper after chapter 4, and the
congregation robe of "Wake them" (registered, given once per player). Drives a running test slot over the ScheduleMCP bridge
and reads the Based log lines. Every check prints PASS or FAIL.

Needs a Debug build of Based and a test save 5 with at least one unlocked customer.

    python _wt-Based-x/Tests/vance-rewards.py [--slot mptest] [--only pockets]
"""
import argparse
import importlib.util
import os
import re

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("sewer_hall", os.path.join(_here, "sewer-hall.py"))
_hall = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_hall)
Run = _hall.Run

SITE = "site=motelroom"


def diag(r, text, wait=1.0):
    r.cmd("baseddiag %s %s" % (SITE, text), wait=wait)


def errors_since(r, mark):
    return [l for l in r.lines(mark) if "[Based]" in l and any(w in l for w in ("Vigil:", "Robe:", "Wares discount", "congregation robe")) and any(w in l for w in ("error", "Error", "Exception"))]


def pockets(r):
    """Gifts with full pockets wait and go in as soon as slots are free."""
    r.cmd("clearinventory", wait=1.0)
    for item in ("banana", "cuke", "donut", "baseballbat", "fryingpan", "machete", "trashbag", "acid", "phosphorus"):
        r.cmd("give %s 1" % item, wait=.3)
    mark = r.mark()
    diag(r, "favour hand")
    said = r.wait_line(mark, r"favour hand: (\d+) waiting", 6)
    r.check("with full pockets all three wares wait", said is not None and "hand: 3 waiting" in said, said)
    r.check("none is added while the pockets are full", not r.lines(mark, " added to the inventory"))
    mark = r.mark()
    r.cmd("clearinventory", wait=3.0)
    added = r.lines(mark, " added to the inventory")
    r.check("all three go in once there is room", len(added) == 3, added)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--only", choices=["pockets"], help="run just this part")
    a = ap.parse_args()
    r = Run(a.slot)
    pockets(r)
    if a.only:
        r.summary()
        return
    start = r.mark()

    # 1. The robe item is registered at the start of the scene.
    mark = r.mark()
    diag(r, "reward robe status")
    line = r.wait_line(mark, r"robe: mesh .*avatar library", 6)
    r.check("the congregation robe is registered with its gown mesh in the avatar library", line is not None, line)

    # 2. Vigil sells for double: only the right chain.
    mark = r.mark()
    diag(r, "quest mix right", wait=2.0)
    line = r.wait_line(mark, r"quest mix right: 5x (\S+) added", 8)
    right_id = re.search(r"5x (\S+) added", line).group(1) if line else None
    r.check("the right mix is made", right_id is not None, line)
    doubled = r.wait_line(mark, r"Vigil: .* is the right mix; its value ([\d.]+) -> ([\d.]+)", 8)
    ok = False
    if doubled:
        m = re.search(r"its value ([\d.]+) -> ([\d.]+)", doubled)
        ok = m is not None and abs(float(m.group(2)) - 2 * float(m.group(1))) < 0.01
    r.check("the right chain's value is doubled once", ok, doubled)
    mark = r.mark()
    diag(r, "reward price %s" % right_id)
    line = r.wait_line(mark, r"reward price: .* chain Right, .*doubled True", 6)
    r.check("price check: right chain, market value is twice the effects' value", line is not None, line)

    mark = r.mark()
    diag(r, "quest mix wrong", wait=2.0)
    line = r.wait_line(mark, r"quest mix wrong: 5x (\S+) added", 8)
    wrong_id = re.search(r"5x (\S+) added", line).group(1) if line else None
    r.check("the wrong mix is made", wrong_id is not None, line)
    mark = r.mark()
    diag(r, "reward price %s" % wrong_id)
    line = r.wait_line(mark, r"reward price: .* chain Wrong, value of the effects ([\d.]+) \(before the factor ([\d.]+)\), market value now ([\d.]+)", 6)
    same = False
    if line:
        m = re.search(r"value of the effects ([\d.]+) .*market value now ([\d.]+)", line)
        same = m is not None and abs(float(m.group(1)) - float(m.group(2))) < 0.01
    r.check("price check: a wrong-order mix keeps its plain value", same, line)
    r.check("only one product was doubled by the two mixes", len(r.lines(start, "is the right mix; its value")) == 1)

    # 3. A customer who took Vigil texts (force skips chance and delay; the host sends).
    mark = r.mark()
    diag(r, "reward took %s" % right_id, wait=1.5)
    took = r.wait_line(mark, r"Vigil: (\S+) took ", 6)
    r.check("a customer taking the right mix is noticed", took is not None, took)
    sent = r.wait_line(mark, r"Vigil: (\S+) texted: ", 15)
    r.check("the customer texts one of the lines", sent is not None and any(t in sent for t in ("pipes", "wall", "quiet", "breaths", "eyes", "floor")), sent)
    mark = r.mark()
    diag(r, "reward took %s" % wrong_id, wait=1.5)
    r.check("a customer taking a wrong-order mix gets no text", not r.lines(mark, "Vigil:") and not r.lines(mark, " texted: "))

    # 4. Chapter 4 closed: his wares cost 25 % less, and back when it is not closed.
    mark = r.mark()
    diag(r, "story clear Trip2", wait=0.5)
    diag(r, "story clear Talk4", wait=0.5)
    diag(r, "reward discount", wait=1.0)
    before = r.lines(mark, "reward: wares")
    r.check("before chapter 4 closes the wares keep their price", not r.lines(mark, "25 % off"), before[-1:] if before else "")
    mark = r.mark()
    diag(r, "story mark Trip2", wait=0.5)
    diag(r, "story mark Talk4", wait=0.5)
    diag(r, "reward discount", wait=1.0)
    off = r.lines(mark, "Wares discount: ")
    r.check("closing chapter 4 sets all three wares 25 % off", sum("25 % off" in l for l in off) == 3, off)
    mark = r.mark()
    diag(r, "story clear Talk4", wait=0.5)
    diag(r, "reward discount", wait=1.0)
    back = r.lines(mark, "Wares discount: ")
    r.check("reopening chapter 4 restores the prices", sum("back to" in l for l in back) == 3, back)
    diag(r, "story mark Talk4", wait=0.5)

    # 5. The robe: not before the finale's choice, once per player after "Wake them".
    # A full inventory is refused before anything else, so it starts empty.
    r.cmd("clearinventory", wait=0.5)
    mark = r.mark()
    diag(r, "story clear Trip3", wait=0.3)
    diag(r, "story choice none", wait=0.3)
    diag(r, "reward robe give", wait=1.5)
    line = r.wait_line(mark, r"Robe: .* asked for the robe but the congregation was not woken", 6)
    r.check("the robe is refused before the congregation was woken", line is not None, line)
    mark = r.mark()
    diag(r, "story mark Trip3", wait=0.3)
    diag(r, "story choice sleep", wait=0.3)
    diag(r, "reward robe give", wait=1.5)
    line = r.wait_line(mark, r"Robe: .* asked for the robe but the congregation was not woken", 6)
    r.check("the robe is refused after \"Let them sleep\"", line is not None, line)
    mark = r.mark()
    diag(r, "story choice wake", wait=0.3)
    diag(r, "reward robe give", wait=2.0)
    given = r.wait_line(mark, r"Robe: the congregation robe is in the inventory", 8)
    r.check("after \"Wake them\" the robe goes into the inventory", given is not None, given)
    mark = r.mark()
    diag(r, "reward robe give", wait=1.5)
    again = r.wait_line(mark, r"Robe: .* has the robe already", 6)
    r.check("a second ask gives nothing", again is not None and not r.lines(mark, "is in the inventory"), again)

    # 6. The Sewer Goblin after "Wake them" (the choice is still set): a ware instead of the meth he took before.
    mark = r.mark()
    diag(r, "reward goblin give", wait=1.5)
    hand = r.wait_line(mark, r"Goblin: hands (based_\w+) to", 8)
    r.check("the goblin's hand-over names one of Mr. Vance's wares", hand is not None, hand)
    got = r.wait_line(mark, r"Goblin: based_\w+ was handed over", 8)
    r.check("the ware reaches the target player's inventory", got is not None, got)

    mark = r.mark()
    diag(r, "reward goblin status")
    line = r.wait_line(mark, r"goblin: gives True", 6)
    r.check("after Wake them the goblin is set to give", line is not None, line)
    _hall.s1(a.slot, "tp", "-9", "-3.6", "85")
    mark = r.mark()
    diag(r, "reward goblin deploy", wait=2.0)
    r.check("the goblin deploys to the player", r.wait_line(mark, r"goblin deployed to the local player", 6) is not None)
    treats = r.wait_line(mark, r"Goblin: the congregation was woken; he starts", 30)
    r.check("he starts his retrieve without asking for meth", treats is not None, treats)
    grabs = r.wait_line(mark, r"Goblin: grabs for .* hands over a ware instead of taking meth", 120)
    r.check("he grabs and does not take meth", grabs is not None, grabs)
    handed = r.wait_line(mark, r"Goblin: hands (based_\w+) to", 10)
    r.check("he hands over a ware", handed is not None, handed)
    r.check("the ware reaches the inventory after his grab", r.wait_line(mark, r"Goblin: based_\w+ was handed over", 10) is not None)
    mark = r.mark()
    diag(r, "reward goblin status", wait=2.0)
    state = r.wait_line(mark, r"goblin: gives True, \d+ gift\(s\) handed, (Retreating|Inactive)", 6)
    r.check("he retreats afterwards", state is not None, state)

    r.check("no reward errors in the log", not errors_since(r, start), errors_since(r, start))
    r.summary()


if __name__ == "__main__":
    main()
