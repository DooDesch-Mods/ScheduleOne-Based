"""
In-game check of how the Vigil gets into the player (Based Content/MotelRoom/VanceFeeding): by day Mr. Vance gives the mix
back, from nightfall it calls (the slot beats, a whisper, the first marks glimmer), at night he pushes it into the player's
mouth and the marks catch one after another up to the cellar wall, which takes the player. With --client a joined player
gets the same. Pictures go to Tests/out/feeding-*.png for a person to look at. Every check prints PASS or FAIL.

Needs a Debug build of Based and a fresh test save 5. EMPTIES THE HOTBAR and changes the story of the save.

    python Tests/vance-feeding.py [--slot mptest] [--client mptest3]
"""
import argparse
import importlib.util
import os
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("vance_scenes", os.path.join(_here, "vance-scenes.py"))
_scenes = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_scenes)
Run, s1, diag, VANCE, FACE = _scenes.Run, _scenes.s1, _scenes.diag, _scenes.VANCE, _scenes.FACE
BEFORE = next(i for i, s in enumerate(_scenes.SCENES, 1) if s.done == "Harvest" and s.at == VANCE)
WALL = (-72.95, _scenes.FLOOR, 82.55)


def mixline(r, wanted):
    mark = r.mark()
    diag(r, "hangout mixline right")
    line = r.wait_line(mark, r"hangout mixline right", 6)
    r.check("he answers '%s'" % wanted, bool(line) and wanted in line, line)


def talk(r):
    """Shows him the mix through his talk, with the keys a player uses."""
    for _ in range(6):
        if (r.g.call("interact", {"query": "Based_VanceTalk"}, timeout_ms=8000) or {}).get("ok"):
            break
        time.sleep(1)
    for _ in range(16):
        found = (r.g.call("ui_find", {"query": "DialogueChoice"}, timeout_ms=8000) or {}).get("result") or {}
        label = next((e["label"] for e in found.get("elements") or [] if "show him the mix" in (e.get("label") or "").lower()), None)
        if label:
            r.g.call("ui_click", {"query": label}, timeout_ms=8000)
            return True
        time.sleep(.5)
    return False


def day(r):
    r.cmd("settime 1200", wait=1.5)
    mixline(r, "Keep it warm.")
    mark = r.mark()
    diag(r, "hangout tonight", 1.0)
    r.check("by day the mix opens the night", r.wait_line(mark, r"Vance story: Tonight done", 8) is not None)
    time.sleep(3)
    r.check("by day he feeds nobody and nothing calls", not r.lines(mark, r"Vance feeding: (he takes|the Vigil in the hotbar starts)"))


def call(r):
    mark = r.mark()
    r.cmd("settime 2005", wait=.5)
    r.check("after 8 PM the mix calls", r.wait_line(mark, r"Vance feeding: the Vigil in the hotbar starts to call", 8) is not None)
    r.check("it whispers and asks to be swallowed", r.wait_line(mark, r"Vance scene: line 'Swallow me\.'", 5) is not None)
    r.check("the first marks glimmer", r.wait_line(mark, r"Vance trips: the tally path glimmers", 5) is not None)
    r.wait_line(mark, r"Vance trips: the trail stands with", 5)
    r.shot("feeding-call")
    s1(r.slot, "tp", *map(str, WALL))
    time.sleep(3)
    r.check("a glimmer takes nobody into the trip", not r.lines(mark, r"Vance trips: .*reached the entrance"))
    s1(r.slot, "tp", *map(str, VANCE), "--yaw", "342")
    time.sleep(1)


def feed(r, name, by_talk):
    r.cmd("settime 2300", wait=1.0)
    mixline(r, "Give it here, landlord.")
    diag(r, "trip face %g %g %g" % FACE, .4)
    mark = r.mark()
    if by_talk:
        r.check("his talk offers to show him the mix", talk(r))
    else:
        diag(r, "hangout tonight", .2)
    started = r.wait_line(mark, r"Vance scene: 'feeding' starts", 12)
    r.check("he breaks off and takes the mix", started is not None, r.lines(mark, "Vance feeding")[-2:])
    if not started:
        return
    begin = time.time()
    for at, what in ((1.2, "smell"), (4.6, "grab"), (6.6, "wider")):
        time.sleep(max(0, begin + at - time.time()))
        r.shot("feeding-%s-%s" % (name, what))
    r.check("the player swallowed it", r.wait_line(mark, r"Vance feeding: the player swallowed one .*\(he pushed it in\)", 10) is not None)
    r.check("the mix takes hold", r.wait_line(mark, r"Vance quest: the mix takes hold", 8) is not None)
    r.check("the player is free again", r.wait_line(mark, r"Vance scene: the player is free again", 8) is not None)
    r.check("the whole way shows", r.wait_line(mark, r"Vance trips: the trail stands with", 8) is not None)
    r.shot("feeding-%s-marks" % name)
    r.check("the entrance lights up last", r.wait_line(mark, r"Vance trips: the entrance mark of trip 1 .*glows", 8) is not None)
    r.check("he says to follow the marks", r.wait_line(mark, r"line 'Now follow the marks, landlord\.'", 6) is not None)
    time.sleep(3)
    r.shot("feeding-%s-lit" % name)
    left = diag(r, "quest mix status", 1.0)
    r.check("one mix is gone from the hotbar", "Right" not in "".join(left), left)
    mark = r.mark()
    s1(r.slot, "tp", *map(str, WALL))
    r.check("the cellar wall takes the player into the first trip", r.wait_line(mark, r"the player reached the entrance|Vance trips: .*trip 1", 12) is not None)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--client")
    a = ap.parse_args()
    r = Run(a.slot)
    r.slot = a.slot
    peers = [(r, r.mark())]
    _scenes.jump(r, a.slot, BEFORE, "ogkush")
    day(r)
    if a.client:
        # The joined player first: the story trip stays open until somebody finishes it.
        c = Run(a.client)
        c.slot = a.client
        peers.append((c, c.mark()))
        r.cmd("settime 2300", wait=1.0)
        s1(a.client, "tp", *map(str, VANCE), "--yaw", "342")
        diag(c, "quest mix right", 3.0)
        feed(c, "client", False)
        r.check("the host was not fed along with the joined player", not r.lines(peers[0][1], r"Vance feeding: the player swallowed"))
    call(r)
    feed(r, "host", True)
    for run, mark in peers:
        trouble = [l for l in run.lines(mark) if "[Based]" in l and any(w in l for w in ("[error]", "Exception"))]
        run.check("no errors of Based in the log", not trouble, trouble[:3])
        diag(run, "trip reset", 1.0)
    return max([run.summary() for run, _ in peers])


if __name__ == "__main__":
    sys.exit(main())
