"""
In-game check of the moments around the Sewer Office's builds (Based Content/Sewer) and of the papers a player hangs on
his walls (Content/MotelRoom/VancePapers): Jen's flyer and her answer before the King, the charges and the detonator at the north wall and
at the old door, the dark finished rooms whose lamps go on at the first look, the hatch's first opening, a paper hung,
read, fallen off a blown wall, taken down and kept over a reload. With --client a joined second slot has to see the same.
Pictures go to Tests/out/juice-*.png for a person to look at. Every check prints PASS or FAIL.

Needs a Debug build of Based and a fresh test save 5. The blast and the first look of the hall are watched from the
player's own eyes.

    python _wt-Based-x/Tests/sewer-juice.py [--slot mptest] [--client mptest4] [--parts note,papers,hall,room|overnight,hatch,reload]
"""
import argparse
import importlib.util
import os
import re
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))


def _load(name, file):
    spec = importlib.util.spec_from_file_location(name, os.path.join(_here, file))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


_hall = _load("sewer_hall", "sewer-hall.py")
_reload = _load("vance_reload", "vance-reload.py")
Run, s1, errors_since = _hall.Run, _hall.s1, _hall.errors_since
SITE = "baseddiag site=jen.seweroffice "
HALL, ROOM, HATCH = "jen.seweroffice-hall", "jen.seweroffice-room", "jen.seweroffice-dock"
FLYER, POLAROID, LETTERS = "based_vance_flyer", "based_vance_polaroid", "based_vance_letters"
TABLE = (52.6, -8.0, 69.6)
# The free stretch of the office's west wall south of the old door.
FLYER_WALL = ((48.6, -8.0, 70.6), (47.15, -7.6, 70.6))
LETTERS_WALL = ((48.6, -8.0, 69.8), (47.15, -7.6, 69.8))


def told(r, text, pattern, timeout=8):
    mark = r.mark()
    r.cmd(SITE + text, wait=.3)
    return r.wait_line(mark, pattern, timeout)


def look(slot, r, stand, at):
    s1(slot, "tp", *map(str, stand))
    time.sleep(.8)
    r.cmd(SITE + "aim %s %s %s" % at, wait=.4)


def noon(r):
    r.cmd("settime 1200", wait=1.0)
    time.sleep(5)


def night(r, times=1):
    for _ in range(times):
        r.cmd(SITE + "advance", wait=2.0)
        time.sleep(5)
    noon(r)


def note(r, slot, peers):
    line = told(r, "papers", r"Jen's note")
    r.check("Jen's flyer hangs while the King stands", bool(line) and "hangs" in line, line)
    mark = r.mark()
    r.cmd("setowned seweroffice", wait=2.5)
    r.cmd("baseddiag jen", wait=1.5)
    line = r.wait_line(mark, r"baseddiag jen: Jen at", 5)
    r.check("Jen has an entry about the office while the King stands", bool(line) and "builds entry True" in line, line)
    mark = r.mark()
    # The choices carry their number in front ("[1] About the sewer office...") and come up once her greeting is written out.
    for _ in range(12):
        found = (r.g.call("ui_find", {"query": "DialogueChoice"}, timeout_ms=8000) or {}).get("result") or {}
        label = next((e["label"] for e in found.get("elements") or [] if "sewer office..." in (e.get("label") or "").lower()), None)
        if label:
            r.g.call("ui_click", {"query": label}, timeout_ms=8000)
            break
        time.sleep(.5)
    line = r.wait_line(mark, r"Jen turns the player away from the builds of", 5)
    r.check("asked before the King, Jen names her condition and opens no plan", line is not None, line)
    time.sleep(2.5)
    r.shot("juice-jen-held")
    r.g.call("dialogue_continue", {}, timeout_ms=5000)
    time.sleep(1)
    r.g.call("dialogue_continue", {}, timeout_ms=5000)
    r.cmd(SITE + "sewerking", wait=.6)
    r.check("Jen offers the builds once the King is beaten", r.wait_line(mark, r"Jen offers the sewer office builds", 8) is not None)
    look(slot, r, (53.6, -8.0, 69.65), (55.14, -7.45, 69.65))
    time.sleep(2.5)
    r.shot("juice-note")
    r.g.call("interact", {"query": "Jen's note"}, timeout_ms=8000)
    time.sleep(1.2)
    r.shot("juice-note-read")
    for peer in peers:
        time.sleep(3)
        line = told(peer, "papers", r"Jen's note")
        peer.check("the joined player sees Jen's note", bool(line) and "hangs" in line, line)


def rights(r, peers):
    r.set_cash(40000)
    mark = r.mark()
    r.cmd(SITE + "buy rights", wait=1.0)
    r.check("the folder is bought", r.wait_line(mark, r"buy rights for jen\.seweroffice-permit: accepted", 5) is not None)
    r.check("the stamp lands", r.wait_line(mark, r"Sewer order: the stamp lands on", 6) is not None)
    r.check("Jen's note is gone with the folder", r.wait_line(mark, r"Sewer note: Jen's note is gone", 8) is not None)


def ready(r):
    """What the parts after the note build on: the King is beaten, the office owned and the folder bought."""
    r.cmd("setowned seweroffice", wait=1.0)
    r.cmd(SITE + "sewerking", wait=1.0)
    r.cmd("sethealth 100", wait=.5)
    r.set_cash(40000)
    r.cmd(SITE + "buy rights", wait=2.0)


def overnight(r, slot, upgrade, wall):
    """Nobody presses the detonator: the crew opens the wall over night and takes the charges along."""
    line = told(r, "blast", r"baseddiag: blast")
    r.check("overnight: the charges hang on the wall", bool(line) and upgrade in line and "scenery True" in line, line)
    mark = r.mark()
    night(r)
    line = told(r, "blast", r"baseddiag: blast")
    r.check("overnight: the charges are gone in the morning", bool(line) and "scenery False" in line, line)
    r.check("overnight: nothing went off", r.wait_line(mark, r"Sewer blast: bang", 1) is None)
    line = r.wait_line(mark, r"phase=room-breach, upgrade=" + re.escape(upgrade), 5)
    r.check("overnight: the first night is done", bool(line), line)
    look(slot, r, TABLE, wall)
    r.shot("juice-overnight")
    bad = errors_since(r, mark)
    r.check("overnight: no sewer errors", not bad, bad[:3])


def hang(r, slot, item, stand, at, name):
    r.cmd("give " + item, wait=.8)
    mark = r.mark()
    r.cmd("baseddiag site=motelroom tunnel hold " + item, wait=.8)
    look(slot, r, stand, at)
    time.sleep(.5)
    r.shot("juice-ghost-" + name)
    line = told(r, "papers hang", r"baseddiag: (hanging|no wall|no paper)")
    ok = r.wait_line(mark, r"Vance papers: .* hung " + item, 6) is not None
    r.check("%s hangs on the wall" % name, ok, line)
    time.sleep(.8)
    r.shot("juice-hung-" + name)


def papers(r, slot, peers):
    hang(r, slot, FLYER, *FLYER_WALL, "flyer")
    hang(r, slot, LETTERS, *LETTERS_WALL, "letters")
    hang(r, slot, POLAROID, (51.1, -8.0, 73.4), (51.1, -7.7, 75.04), "polaroid")
    line = told(r, "papers", r"papers in the state")
    r.check("three papers hang", bool(line) and re.search(r"papers 3 papers in the state, 3 shown", line) is not None, line)
    for peer in peers:
        time.sleep(2)
        line = told(peer, "papers", r"papers in the state")
        peer.check("the joined player sees the three papers", bool(line) and re.search(r"3 papers in the state, 3 shown", line) is not None, line)
    held = told(r, "papers", r"in the hand")
    r.check("the paper left the hand", bool(held) and "in the hand none" in held, held)
    # Outside of an own property nothing hangs: the sewer tunnel in front of the office.
    mark = r.mark()
    r.cmd(SITE + "papers take", wait=1.0)
    line = r.wait_line(mark, r"Vance papers: based_vance_\w+ is back in the inventory", 6)
    r.check("the first paper comes down into the inventory", line is not None, line)
    item = LETTERS if line and LETTERS in line else FLYER
    wall = LETTERS_WALL if item == LETTERS else FLYER_WALL
    hang(r, slot, item, *wall, "%s-again" % ("letters" if item == LETTERS else "flyer"))


def order(r, upgrade):
    mark = r.mark()
    r.cmd(SITE + "buy movers " + upgrade, wait=2.0)
    if r.wait_line(mark, r"buy movers for .*: accepted", 3) is None:
        r.cmd(SITE + "buy construction " + upgrade, wait=2.0)
    r.check("%s is ordered" % upgrade, r.wait_line(mark, r"buy (construction|movers) for %s: accepted" % re.escape(upgrade), 5) is not None)


def blast(r, slot, peers, upgrade, name, wall):
    noon(r)
    line = told(r, "blast", r"baseddiag: blast")
    r.check("%s: the charges hang on the wall" % name, bool(line) and upgrade in line and "scenery True" in line, line)
    look(slot, r, TABLE, wall)
    r.shot("juice-%s-charges" % name)
    # Too close to the wall nothing goes off.
    look(slot, r, tuple(a + (b - a) * .7 for a, b in zip(TABLE, (wall[0], -8.0, wall[2]))), wall)
    line = told(r, "blast press", r"detonator pressed")
    r.check("%s: with somebody at the wall the detonator refuses" % name, bool(line) and "too close" in line.lower(), line)
    r.check("%s: and the fuse stays out" % name, "fuse out" in (told(r, "blast", r"baseddiag: blast") or ""))
    look(slot, r, (50.9, -8.0, 68.4) if name == "hall" else (54.2, -8.0, 71.6), wall)
    time.sleep(1.5)
    marks = [(p, p.mark()) for p in [r] + peers]
    r.cmd(SITE + "blast press", wait=.2)
    r.check("%s: the fuse burns" % name, r.wait_line(marks[0][1], r"Sewer blast: the fuse of", 4) is not None)
    r.shot("juice-%s-fuse" % name)
    r.check("%s: bang" % name, r.wait_line(marks[0][1], r"Sewer blast: bang", 9) is not None)
    for i in range(6):
        r.shot("juice-%s-bang%d" % (name, i))
        time.sleep(.25)
    r.check("%s: the wall is open at once" % name, r.wait_line(marks[0][1], r"Sewer blast: the wall of .* is open; the first night", 5) is not None)
    time.sleep(4)
    r.shot("juice-%s-open" % name)
    for peer, mark in marks[1:]:
        peer.check("%s: the joined player hears the bang" % name, peer.wait_line(mark, r"Sewer blast: bang", 6) is not None)
        line = told(peer, "status", r"constructing", 5)
        peer.note("the joined player's state: %s" % line)
    bad = errors_since(r, marks[0][1])
    r.check("%s: no sewer errors" % name, not bad, bad[:3])


def unveil(r, slot, peers, upgrade, name, nights, stand, at, lamps):
    s1(slot, "tp", "54.0", "-8.6", "68.5")
    mark = r.mark()
    night(r, nights)
    r.check("%s: finished, it waits for the first look" % name, r.wait_line(mark, r"Sewer unveil: %s is finished and waits" % re.escape(upgrade), 10) is not None)
    time.sleep(6)
    line = told(r, "unveil", r"baseddiag: unveil")
    if lamps:
        r.check("%s: all %d lamps are dark" % (name, lamps), bool(line) and line.count("=dark") >= lamps, line)
    look(slot, r, (stand[0] - at[3] * 2.2, stand[1], stand[2] - at[4] * 2.2), at[:3])
    r.shot("juice-%s-dark" % name)
    peer_marks = [(p, p.mark()) for p in peers]
    mark = r.mark()
    look(slot, r, stand, at[:3])
    got = r.wait_line(mark, r"Sewer unveil: .* gets the first look at", 14)
    r.check("%s: the first look starts at the opening" % name, got is not None, r.lines(mark, "Sewer unveil")[-3:])
    for i in range(9):
        r.shot("juice-%s-light%d" % (name, i))
        time.sleep(.35)
    time.sleep(2)
    if lamps:
        line = told(r, "unveil", r"baseddiag: unveil")
        r.check("%s: every lamp is on" % name, bool(line) and "=dark" not in line and line.count("=on") >= lamps, line)
    for peer, pmark in peer_marks:
        peer.check("%s: the joined player gets the moment" % name, peer.wait_line(pmark, r"Sewer unveil: (the lamps of|the loading hatch opens)", 6) is not None)
    bad = errors_since(r, mark)
    r.check("%s: no sewer errors" % name, not bad, bad[:3])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--client")
    ap.add_argument("--load", action="store_true", help="save and load the game first")
    ap.add_argument("--parts", default="note,papers,hall,room,hatch,reload")
    a = ap.parse_args()
    parts = a.parts.split(",")
    r = Run(a.slot)
    if a.load:
        _reload.reload(r, 5)
        time.sleep(15)
    peers = [Run(a.client)] if a.client else []
    for peer in peers:
        # The joined player watches from the office's south-east corner, clear of every wall that goes.
        s1(a.client, "tp", "54.4", "-8.6", "68.0")
    if "note" in parts:
        note(r, a.slot, peers)
        rights(r, peers)
    else:
        ready(r)
    if "papers" in parts:
        papers(r, a.slot, peers)
    if "hall" in parts:
        order(r, HALL)
        mark = r.mark()
        blast(r, a.slot, peers, HALL, "hall", (51.1, -7.9, 75.0))
        if "papers" in parts:
            r.check("the polaroid falls off the blown wall", r.wait_line(mark, r"Vance papers: the wall behind based_vance_polaroid is open; it falls", 8) is not None)
            look(a.slot, r, (51.1, -8.0, 72.4), (51.1, -8.95, 74.6))
            r.shot("juice-polaroid-floor")
        unveil(r, a.slot, peers, HALL, "hall", 2, (51.1, -8.0, 74.4), (51.1, -7.9, 84.0, 0, 1), 6)
    if "room" in parts:
        order(r, ROOM)
        blast(r, a.slot, peers, ROOM, "room", (47.2, -7.9, 72.3))
        unveil(r, a.slot, peers, ROOM, "room", 1, (48.0, -8.0, 72.3), (42.0, -7.9, 72.3, -1, 0), 2)
    elif "overnight" in parts:
        order(r, ROOM)
        overnight(r, a.slot, ROOM, (47.2, -7.9, 72.3))
    if "hatch" in parts:
        order(r, HATCH)
        unveil(r, a.slot, peers, HATCH, "hatch", 1, (45.6, -8.0, 73.0), (43.95, -6.4, 74.0, -1, 0), 0)
    if "reload" in parts:
        mark, loaded = _reload.reload(r, 5)
        r.check("the save loads again", loaded)
        r.wait_line(mark, r"Vance quest items registered", 60)
        time.sleep(15)
        line = told(r, "papers", r"papers in the state")
        r.check("the papers hang after the reload", bool(line) and re.search(r"([1-9]) papers in the state, \1 shown", line) is not None, line)
        line = told(r, "unveil", r"baseddiag: unveil")
        r.check("the seen rooms stay lit after the reload", bool(line) and "=dark" not in line, line)
    s1(a.slot, "cam", "release")
    code = r.summary()
    for peer in peers:
        code = peer.summary() or code
    sys.exit(code)


if __name__ == "__main__":
    main()
