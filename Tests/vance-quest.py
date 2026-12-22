"""
In-game check of Mr. Vance's hidden quest, Update 1 (Based Content/MotelRoom/VanceQuest*): the flyer at the breach, the morning
after it (jars and hymn), the call from Room One at 3:33, his night lines and the "Show him the mix" choice, the recipe chain
(right and wrong order), the whisper and the eyes, and the throne. Drives a running test slot over the ScheduleMCP bridge and
reads the Based log lines. Every check prints PASS or FAIL.

Needs a Debug build of Based and a fresh test save 5. The run makes the player own the Motel Room, completes the cellar and the
tunnel, then walks the quest. Items are taken through the interactions where the bridge can reach them, otherwise through
`quest take`.

    python _wt-Based-x/Tests/vance-quest.py [--slot mptest]
"""
import argparse
import importlib.util
import json
import os
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("sewer_hall", os.path.join(_here, "sewer-hall.py"))
_hall = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_hall)
Run, s1 = _hall.Run, _hall.s1

SITE = "site=motelroom"
FLOOR = -2.4
SEWER_FLOOR = -7.5
THRONE = (53.2, -8.0, 72.05)


def quest(r, text, wait=1.0):
    r.cmd("baseddiag %s quest %s" % (SITE, text), wait=wait)


def errors_since(r, mark):
    return [l for l in r.lines(mark) if "[Based]" in l and "Vance quest" in l and any(w in l for w in ("error", "Error", "Exception"))]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    a = ap.parse_args()
    r = Run(a.slot)
    start = r.mark()

    # Setup: the cellar and the tunnel stand, so the breakthrough is made.
    r.cmd("setowned motelroom", wait=1.0)
    r.cmd("baseddiag %s phase cellar:complete" % SITE, wait=3.0)
    r.check("the finished cellar stands", r.wait_line(start, r"Motel cellar liner built", 30) is not None)
    r.cmd("baseddiag %s tunnel set 3" % SITE, wait=3.0)
    r.cmd("baseddiag %s secret story donna.motel-cellar 3" % SITE, wait=1.5)
    mark = r.mark()
    quest(r, "step 0")
    quest(r, "status")
    line = r.wait_line(mark, r"vance quest: active True, flags 0 ", 6)
    r.check("the quest is active once the breakthrough stands and starts at flags 0", line is not None, line)

    # 1. The flyer lies at the breach and is taken with E.
    mark = r.mark()
    s1(a.slot, "tp", "-54.9", str(SEWER_FLOOR + 1.1), "90.4")
    built = r.wait_line(mark, r"Vance quest: Flyer pick-up built at", 10)
    r.check("the flyer lies at the breach for a player nearby", built is not None, built)
    r.check("the hymn and the jars are not out before the flyer is taken", not r.lines(mark, "Vance quest: Hymn pick-up built") and not r.lines(mark, "Vance quest: JarWall pick-up built"))
    mark = r.mark()
    res = r.g.call("interact", {"query": "Take"}, timeout_ms=8000)
    r.note("interact: %s" % json.dumps(res.get("result") or res)[:200])
    taken = r.wait_line(mark, r"Vance quest: Flyer taken by the host; flags 0 -> 1", 6)
    if taken is None:
        quest(r, "take Flyer")
        taken = r.wait_line(mark, r"Vance quest: Flyer taken by the host; flags 0 -> 1", 6)
    r.check("taking the flyer sets its flag on the host", taken is not None, taken)
    r.check("the flyer is in the inventory", r.wait_line(mark, r"Vance quest: based_vance_flyer added to the inventory", 6) is not None)
    r.check("the flyer's pick-up is gone", r.wait_line(mark, r"Vance quest: Flyer pick-up removed", 6) is not None)

    # Reading it in the hand.
    mark = r.mark()
    quest(r, "read flyer")
    r.check("the flyer opens in the reader", r.wait_line(mark, r"Vance quest: reader opened for 'Congregation of the Long Night'", 6) is not None)
    # An open page keeps the player from sitting down later.
    r.cmd("baseddiag %s trip throne note close" % SITE, wait=0.5)

    # 2. The morning after the flyer: jars and hymn.
    night = mark = r.mark()
    quest(r, "night")
    morning = r.wait_line(mark, r"Vance quest: the morning after the flyer: three jars stand on Mr\. Vance's shelf and the hymn note lies in the west arm; flags 1 -> 3", 6)
    r.check("the morning after the flyer reveals the jars and the hymn", morning is not None, morning)
    mark = r.mark()
    quest(r, "night")
    r.check("a second morning changes nothing", r.wait_line(mark, r"Vance quest: the morning passes, the jars and the hymn are out already", 6) is not None)
    # The pieces are built as soon as they are out and the player is in the tunnel, so before the walk to them.
    s1(a.slot, "tp", "-70.0", str(FLOOR + 1.1), "85.2")
    jars = [r.wait_line(night, r"Vance quest: %s pick-up built" % j, 10) for j in ("JarWall", "JarSpoon", "JarCandy")]
    r.check("three jars stand on the shelf", all(j is not None for j in jars), jars)
    s1(a.slot, "tp", "-48.0", str(SEWER_FLOOR + 1.1), "91.0")
    hymn = r.wait_line(night, r"Vance quest: Hymn pick-up built at", 10)
    r.check("the hymn lies in the west arm", hymn is not None, hymn)
    mark = r.mark()
    quest(r, "take Hymn")
    r.check("taking the hymn sets its flag", r.wait_line(mark, r"Vance quest: Hymn taken by the host; flags 3 -> 7", 6) is not None)
    mark = r.mark()
    quest(r, "take Flyer")
    r.check("a piece taken once cannot be taken again", r.wait_line(mark, r"Vance quest: Flyer from the host refused, it was taken already", 6) is not None)

    # 3. The call from Room One at 3:33.
    mark = r.mark()
    quest(r, "call reset")
    r.cmd("settime 330", wait=0.5)
    r.cmd("settime 335", wait=2.5)
    ring = r.wait_line(mark, r"Vance quest: the phone rings with the call from Room One \(3:33 on day", 10)
    if ring is None:
        mark = r.mark()
        quest(r, "call now")
        ring = r.wait_line(mark, r"Vance quest: the phone rings with the call from Room One \(console\)", 8)
    r.check("the phone rings from Room One", ring is not None, ring)
    mark = r.mark()
    quest(r, "call answer")
    said = r.wait_line(mark, r"Vance quest: the call from Room One was answered by the console by .*First the wall weeps\. Then the spoon\. Then the sweet\.", 6)
    r.check("the answered call says the mix order", said is not None, said)

    # 4. His night lines and the mix.
    mark = r.mark()
    r.cmd("settime 2300", wait=0.5)
    quest(r, "vance")
    night = r.wait_line(mark, r"quest vance: mix None, night talk True, extra lines 3", 6)
    r.check("at night after the flyer his lines include the ones from below", night is not None, night)

    mark = r.mark()
    quest(r, "mix right")
    r.check("a right-order product is built", r.wait_line(mark, r"quest mix right: 5x vigiltest\d+rcavecandy added, chain shroom > based_wallsweat > based_spoondust > based_cavecandy", 10) is not None)
    quest(r, "mix status")
    right = r.wait_line(mark, r"quest mix: Right", 6)
    r.check("the chain walk finds the right order", right is not None, right)
    s1(a.slot, "tp", "-72.2", str(FLOOR + 1.1), "84.9")
    offered = r.wait_line(mark, r"Mr\. Vance's talk follows story step 3.* and the mix the player carries \(Right\)", 10)
    r.check("Vance's talk offers the choice with the right mix", offered is not None, offered)
    mark = r.mark()
    quest(r, "mix wrong")
    r.check("a wrong-order product is built", r.wait_line(mark, r"quest mix wrong: 5x vigiltest\d+wspoondust added", 10) is not None)
    quest(r, "mix status")
    r.check("the chain walk finds the wrong order", r.wait_line(mark, r"quest mix: (Right|Wrong)", 6) is not None)

    # 6. Taking the right mix: whisper and eyes for one second.
    mark = r.mark()
    quest(r, "whisper")
    r.check("the whisper plays", r.wait_line(mark, r"Vance quest: whisper played", 6) is not None)
    mark = r.mark()
    quest(r, "eyes 1")
    r.check("eyes hang on the walls", r.wait_line(mark, r"Vance quest: eyes on the walls: \d+ panels for 1\.0 s", 6) is not None)

    # 7. The throne.
    mark = r.mark()
    r.cmd("baseddiag sewerking", wait=1.0)
    s1(a.slot, "tp", *map(str, THRONE))
    r.wait_line(mark, r"Vance quest: the throne seat is built at", 12)
    mark = r.mark()
    quest(r, "throne sit")
    sat = r.wait_line(mark, r"Vance quest: the player sits on the throne \(console\), sober", 6)
    r.check("sober, the player sits on the throne", sat is not None, sat)
    stood = r.wait_line(mark, r"Vance quest: the player is free again", 12)
    r.check("the sober player stands up again", stood is not None, stood)
    r.check("no 'Not yet.' for a sober player", not r.lines(mark, "the throne answers"))

    r.check("no quest errors in the log", not errors_since(r, start), errors_since(r, start))
    r.summary()


if __name__ == "__main__":
    main()
