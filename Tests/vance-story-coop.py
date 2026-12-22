"""
In-game check that a joined player can play Mr. Vance's story (Based Content/MotelRoom): he hears a night talk, takes the
daily gift, cuts the toenails, brings the last wall down, walks through trip 1, escapes from the throne and makes the
choice. Each step has to be recorded by the host and has to come back to the joined player. Drives two running test slots
in one lobby. Every check prints PASS or FAIL.

Needs a Debug build of Based and MapExpansions in both slots, the client joined (Workspace/tools/session/duo.ps1 -Join).

    python _wt-Based-x/Tests/vance-story-coop.py [--host mptest] [--client mptest3]
"""
import argparse
import importlib.util
import os
import re
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("sewer_hall", os.path.join(_here, "sewer-hall.py"))
_hall = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_hall)
Run, s1 = _hall.Run, _hall.s1
SITE = "baseddiag site=motelroom "


def diag(r, text, wait=1.0):
    r.cmd(SITE + text, wait=wait)


def told(r, text, pattern, timeout=8):
    mark = r.mark()
    diag(r, text, .3)
    return r.wait_line(mark, pattern, timeout)


def shared(host, client, mark, name, noted=None):
    """The step stands in the host's story and has reached the joined player."""
    host.check("%s: the host records it" % name, host.wait_line(mark, noted or r"Vance story: .*%s" % name, 20) is not None, host.lines(mark, "Vance story")[-2:])
    end, line = time.time() + 12, None
    while time.time() < end:
        line = told(client, "story status", r"vance story: chapter", 4)
        if line and re.search(r"milestones \[[^\]]*\b%s\b" % name, line):
            break
        time.sleep(1)
    client.check("%s: the joined player has it too" % name, bool(line) and re.search(r"milestones \[[^\]]*\b%s\b" % name, line) is not None, line)


def close_notice(r):
    # Standing in the street at night ends in an arrest, and its offense notice counts as an open menu.
    reply = r.g.call("ui_click", {"query": "ArrestNoticeScreen"}, timeout_ms=8000) or {}
    print("      offense notice: " + ("closed" if reply.get("ok") else "none (%s)" % (reply.get("error") or "")), flush=True)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--host", default="mptest")
    ap.add_argument("--client", default="mptest3")
    a = ap.parse_args()
    host, client = Run(a.host), Run(a.client)
    marks = [(host, host.mark()), (client, client.mark())]
    spec = importlib.util.spec_from_file_location("vance_hangouts", os.path.join(_here, "vance-hangouts.py"))
    hangouts = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(hangouts)

    # A player who is new to the save stands in the character creator, and no scene starts over an open menu.
    diag(client, "creator", 6.0)
    close_notice(client)
    host.cmd("setowned motelroom", wait=1.0)
    diag(host, "phase cellar:complete", 4.0)
    diag(host, "tunnel set 2", 3.0)
    diag(host, "secret story donna.motel-cellar 3", 1.5)
    diag(host, "hangout reset all")
    diag(host, "hangout chapter 1")
    client.cmd("clearinventory", wait=1.0)

    # The host stays far off, so nothing he does can stand in for the joined player.
    s1(a.host, "tp", "-40", "1", "60")
    host.cmd("settime 2300", wait=1.0)
    s1(a.client, "tp", *map(str, hangouts.MATTRESS))
    time.sleep(5)
    hm, cm = host.mark(), client.mark()
    diag(client, "hangout sit")
    client.check("talk 1: the host says yes", client.wait_line(cm, r"the host answered 'talk' .*: yes, heard", 10) is not None, client.lines(cm, "Vance hangouts")[-2:])
    client.check("talk 1: it plays to its end", client.wait_line(cm, r"Vance scene: the player is free again", 60) is not None)
    shared(host, client, hm, "Talk1")

    cm = client.mark()
    diag(client, "hangout gift")
    # A second run in the same world meets a day whose gift is handed out; the host then says so.
    client.check("gift: it reaches the joined player", client.wait_line(cm, r"the daily gift is 1 x based_\w+|the host gave no gift \(given-today\)", 10) is not None, client.lines(cm, "Vance")[-2:])

    hm, cm = host.mark(), client.mark()
    s1(a.client, "tp", *map(str, hangouts.FEET))
    time.sleep(3)
    diag(client, "favour give trimmers")
    diag(client, "favour nails", 1.5)
    client.check("nails: the cutting starts", client.wait_line(cm, r"Vance nails: the cutting starts at", 8) is not None, client.lines(cm, "Vance")[-2:])
    for nail in range(10):
        for _ in range(3 if nail in (0, 5) else 1):
            diag(client, "favour nail %d" % nail, .7)
    client.check("nails: all ten are off", client.wait_line(cm, r"10 of 10", 8) is not None, client.lines(cm, "Vance nails")[-2:])
    shared(host, client, hm, "Nails")
    client.wait_line(cm, r"the mouse, the view and the hands are back", 12)

    diag(host, "tunnel set 3", 4.0)
    s1(a.client, "tp", "--yaw", "90", "--", "-60.0", "-5.0", "88.0")
    time.sleep(4)
    hm, cm = host.mark(), client.mark()
    s1(a.client, "tp", "--yaw", "90", "--", "-56.6", "-6.0", "89.9")
    client.check("wall: it falls for the joined player", client.wait_line(cm, r"the wall is down", 12) is not None, client.lines(cm, "Vance breach")[-2:])
    shared(host, client, hm, "Breach", r"Vance story: .*the wall fell for")

    diag(host, "story mark Tonight")
    host.cmd("settime 2300", wait=1.0)
    client.cmd("clearinventory", wait=.5)
    diag(client, "trip vigil on")
    s1(a.client, "tp", "-71.0", "-1.3", "83.5")
    time.sleep(3)
    hm, cm = host.mark(), client.mark()
    diag(client, "trip at 1", .5)
    s1(a.client, "tp", "-72.9", "-1.3", "82.6")
    client.check("trip 1: he enters the motel", client.wait_line(cm, r"Vance world: the player entered .motel.", 25) is not None, client.lines(cm, "Vance trips")[-2:])
    time.sleep(5)
    diag(client, "trip pay")
    client.check("trip 1: the rent opens the checkout", client.wait_line(cm, r"the checkout is open at door", 15) is not None)
    time.sleep(4)
    diag(client, "trip motel checkout in")
    shared(host, client, hm, "Trip1")
    client.check("trip 1: the polaroid is in his pocket", client.wait_line(cm, r"the polaroid is in the pocket", 30) is not None, client.lines(cm, "olaroid")[-2:])
    client.check("trip 1: he gets up", client.wait_line(cm, r"the player gets up from the mattress", 30) is not None)
    diag(client, "trip reset", 2.0)

    diag(host, "story chapter 2")
    host.cmd("settime 2300", wait=1.0)
    diag(client, "trip vigil on")
    cm = client.mark()
    diag(client, "trip throne sit")
    client.check("throne: he enters the cathedral", client.wait_line(cm, r"Vance world: the player entered .cathedral.", 30) is not None, client.lines(cm, "hrone")[-2:])
    client.check("throne: the King gives chase", client.wait_line(cm, r"the King gets up and gives chase", 30) is not None)
    diag(client, "trip throne catch", .5)
    client.check("throne: the King takes his pockets", client.wait_line(cm, r"the King empties the pockets", 15) is not None, client.lines(cm, "King")[-2:])
    client.check("throne: he wakes up again", client.wait_line(cm, r"Vance trips: awake at", 40) is not None)
    diag(client, "trip reset", 2.0)

    for step in ("mark Trip2", "chapter 5", "mark Talk5"):
        diag(host, "story " + step)
    host.cmd("settime 2300", wait=1.0)
    diag(client, "trip vigil on")
    hm, cm = host.mark(), client.mark()
    diag(client, "trip go 3")
    client.check("trip 3: he enters the congregation", client.wait_line(cm, r"trip 3 built", 30) is not None, client.lines(cm, "Vance trips")[-2:])
    time.sleep(5)
    diag(client, "trip choose 2", .5)
    client.check("choice: the host answers", client.wait_line(cm, r"the host answered the choice: chosen: LetThemSleep", 10) is not None, client.lines(cm, "choice")[-2:])
    shared(host, client, hm, "Trip3")
    host_line, client_line = (told(r, "story status", r"vance story: chapter") for r in (host, client))
    pick = [re.search(r"choice (\w+)", line or "") for line in (host_line, client_line)]
    client.check("choice: both see the same one", all(pick) and pick[0].group(1) == pick[1].group(1) == "LetThemSleep", (host_line, client_line))

    for run, mark in marks:
        trouble = [l for l in run.lines(mark) if "[Based]" in l and "[WARNING]" not in l and re.search(r"Exception|\bERROR\b|\[Error\]", l)]
        run.check("no errors in the log", not trouble, trouble[:4])
    return max(host.summary(), client.summary())


if __name__ == "__main__":
    sys.exit(main())

