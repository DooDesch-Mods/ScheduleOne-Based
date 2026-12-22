"""
In-game check of the King's throne bad trip and the co-op gags of "Room One" (Based Content/MotelRoom/VanceThroneTrip,
VanceQuestThrone, VanceTripGags): the plain sit when sober, the old teaser under Vigil by day, the trip at night from
chapter 2 on (the trash cathedral, the King's chase, the way out up a ladder with full pockets, or caught or out of time
and the pockets go to the host), waking inside the skip bin behind Hyland Medical and climbing out, the pile and the note on the throne, the pile across save and load,
taking everything back, and the gags (the bat as a gun, Vance heads, the congregation, the goblin) on and off with the
Vigil. Drives a running test slot over the ScheduleMCP bridge, reads the Based log and takes shots into Tests/out/.
Every check prints PASS or FAIL.

Needs a Debug build of Based and MapExpansions and a fresh test save 5. Vigil is forced with `trip vigil on` because the
console cannot consume a product; the story chapter is set with `baseddiag story chapter`.

    python _wt-Based-x/Tests/vance-throne.py [--slot mptest2] [--save 5] [--only teaser,escape,trip,timeout,pile,save,take,gags]
"""
import argparse
import importlib.util
import os
import re
import shutil
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("sewer_hall", os.path.join(_here, "sewer-hall.py"))
_hall = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_hall)
Run, s1 = _hall.Run, _hall.s1
OUT = os.path.join(_here, "out")

SITE = "site=motelroom"
ALL = ["teaser", "escape", "trip", "timeout", "pile", "save", "take", "gags"]
THRONE = (53.2, -8.0, 72.05)
SLOT6 = (-1500.0 + 6 * 600.0, -3000.0, -1500.0)
POCKETS = r"pockets now (\d+) slot\(s\) filled \[([^\]]*)\], cash ([\d.]+)"
BAG_THERE = r"Vance throne: \d+ bag\(s\), one is this player's lie in front of the throne"
PILES = r"piles (\d+) \(mine (\d+)\)"
CASH = 300


def trip(r, text, wait=1.0):
    r.cmd("baseddiag %s trip %s" % (SITE, text), wait=wait)


def story(r, text, wait=.8):
    r.cmd("baseddiag %s story %s" % (SITE, text), wait=wait)


def save_shot(r, path, name):
    if not path or not os.path.isfile(path):
        r.note("shot %s failed: %s" % (name, path))
        return None
    os.makedirs(OUT, exist_ok=True)
    dest = os.path.join(OUT, "throne-" + name + ".png")
    shutil.copyfile(path, dest)
    r.note("shot: " + dest)
    return dest


def shot(r, slot, name, eye, target, fov=70, sight="off"):
    res = s1(slot, "cam", "shot", "--eye", *map(str, eye), "--target", *map(str, target), "--sight", sight, "--fov", str(fov), "--hud", "hide")
    return save_shot(r, res.get("path"), name)


def player_shot(r, slot, name):
    # The plain screenshot prints its path instead of JSON.
    res = s1(slot, "shot")
    return save_shot(r, res.get("path") or res.get("raw", "").strip().split("\n")[-1].strip(), name)


def player(r):
    st = r.g.call("get_state", {}, timeout_ms=6000).get("result") or {}
    p = st.get("player") or {}
    return p.get("x") or 0, p.get("y") or 0, p.get("z") or 0


def press(r, query):
    return r.g.call("interact", {"query": query}, timeout_ms=8000)


# Street covers of the sewer, x and z; the player comes out beside one of them.
COVERS = [(30, 86), (52.5, 52.5), (.5, 52.5), (-51.5, 91.5)]


def status(r):
    """The throne status line: the pockets now, the piles and the rest."""
    mark = r.mark()
    trip(r, "throne status", wait=1.0)
    return r.wait_line(mark, r"baseddiag: throne trip: ", 6) or ""


def pockets(line):
    m = re.search(POCKETS, line)
    return (int(m.group(1)), m.group(2).split(), float(m.group(3))) if m else (None, [], None)


def piles(line):
    m = re.search(PILES, line)
    return (int(m.group(1)), int(m.group(2))) if m else (None, None)


def fill(r):
    """A known inventory: a bat, some weed and the cash."""
    r.cmd("clearinventory", wait=.8)
    r.cmd("give baseballbat 1", wait=.8)
    r.cmd("give ogkush 5", wait=.8)
    r.set_cash(CASH)


def sit(r, slot):
    s1(slot, "tp", *map(str, THRONE))
    time.sleep(1.5)
    # The seat refuses while a game menu is open (the console closing, the last stand still releasing); try again.
    for attempt in range(4):
        mark = r.mark()
        trip(r, "throne sit", wait=.5)
        refused = r.wait_line(mark, r"no sit on the throne, a menu is open", 1.0)
        if refused is None:
            break
        r.note("sit refused: " + refused.strip()[-120:])
        time.sleep(2.0)
    return mark


def trouble(r, mark):
    # Failures log at error level; a health loss inside a trip is a failure too (nothing in a trip hurts on purpose).
    return [l for l in r.lines(mark) if "[Based]" in l and ("[ERROR]" in l or re.search(r"Vance (throne|gags|trips|world|quest).* failed|lost [\d.]+ health", l))]


def reload(r, save):
    """Saves, goes to the menu and loads the same slot; returns the mark taken before the save and whether it loaded."""
    mark = r.mark()
    saved = r.g.call("save_now", {}, timeout_ms=60000)
    r.note("save_now: %s" % (saved,))
    r.g.call("return_to_menu", {}, timeout_ms=60000)
    time.sleep(8)
    for attempt in range(6):
        loaded = r.g.call("load_save", {"slot": save}, timeout_ms=60000)
        if loaded and loaded.get("ok") and (loaded.get("result") or {}).get("loading"):
            break
        r.note("load_save attempt %d not accepted: %s" % (attempt + 1, loaded))
        time.sleep(5)
    ready, last = r.g.wait_ready(timeout=300, say=lambda s: None)
    r.note("wait-ready: %s, last log line: %s" % (ready, (last or "").strip()[-160:]))
    r.wait_line(mark, r"Saved Based state[^\r\n]*restored", 60)
    time.sleep(5)
    return mark, bool(saved and saved.get("ok")) and bool(ready)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest2")
    ap.add_argument("--save", type=int, default=5)
    ap.add_argument("--only", default=",".join(ALL))
    a = ap.parse_args()
    only = set(a.only.split(","))
    r = Run(a.slot)
    start = r.mark()

    trip(r, "reset")
    trip(r, "gags off")
    r.cmd("setpoliceignoreplayers true", wait=.6)
    # The vanilla Sewer King still holds his office in save 5 and beats the player to death next to the throne.
    mark = r.mark()
    r.cmd("baseddiag sewerking", wait=1.0)
    r.note("sewer king: %s" % r.wait_line(mark, r"baseddiag: .*", 4))

    if "teaser" in only:
        trip(r, "vigil off")
        story(r, "chapter 2")
        r.cmd("settime 2300", wait=1.0)
        mark = sit(r, a.slot)
        sober = r.wait_line(mark, r"the player sits on the throne \(console\), sober", 6)
        r.check("sober, the throne is a plain seat", sober is not None, sober)
        r.check("sober, no trip begins", r.wait_line(mark, r"trip 4 \(the throne\) begins", 6) is None)
        trip(r, "reset", wait=2.0)
        trip(r, "vigil on")
        r.cmd("settime 1200", wait=1.0)
        mark = sit(r, a.slot)
        day = r.wait_line(mark, r"under the mix, but not at night: it will not take them yet", 6)
        r.check("under Vigil by day the throne keeps the old teaser", day is not None, day)
        notyet = r.wait_line(mark, r"the throne answers \"Not yet\.\" and the eyes open", 10)
        r.check("the teaser says Not yet. and the eyes open", notyet is not None, notyet)
        r.check("by day no trip begins", r.wait_line(mark, r"trip 4 \(the throne\) begins", 3) is None)
        trip(r, "reset", wait=2.0)
        trip(r, "vigil on")
        story(r, "chapter 1")
        r.cmd("settime 2300", wait=1.0)
        mark = sit(r, a.slot)
        early = r.wait_line(mark, r"under the mix, but chapter 1 \(the throne trip opens with chapter 2\): it will not take them yet", 6)
        r.check("before chapter 2 the throne keeps the old teaser", early is not None, early)
        r.check("before chapter 2 no trip begins", r.wait_line(mark, r"trip 4 \(the throne\) begins", 6) is None)
        trip(r, "reset", wait=2.0)

    if "escape" in only:
        story(r, "chapter 2")
        r.cmd("settime 2300", wait=1.0)
        trip(r, "vigil on")
        fill(r)
        before = pockets(status(r))
        mark = sit(r, a.slot)
        entered = r.wait_line(mark, r"Vance world: the player entered 'cathedral'", 25)
        r.check("the throne trip opens for the escape", entered is not None, entered)
        chase = r.wait_line(mark, r"the King gets up and gives chase; the way out is at", 25)
        r.check("the King gives chase and there is a way out", chase is not None, chase)
        time.sleep(1.0)
        player_shot(r, a.slot, "escape-chase")
        trip(r, "throne exit", wait=1.5)
        player_shot(r, a.slot, "escape-light")
        trip(r, "throne escape", wait=.6)
        player_shot(r, a.slot, "escape-ladder")
        if r.wait_line(mark, r"the player is on the ladder after", 2) is None:
            r.note("interact: %s" % press(r, "ClimbOut"))
        climbs = r.wait_line(mark, r"the player is on the ladder after", 6)
        r.check("the player gets onto the ladder", climbs is not None, climbs)
        time.sleep(1.0)
        player_shot(r, a.slot, "escape-climb")
        over = r.wait_line(mark, r"the chase ends: escaped after .* the pockets kept", 12)
        r.check("the chase ends with the pockets kept", over is not None, over)
        ends = r.wait_line(mark, r"trip 4 ends \(the player climbed out to the street\); waking at Manhole", 10)
        r.check("the trip ends at a manhole", ends is not None, ends)
        r.check("awake at Manhole", r.wait_line(mark, r"Vance trips: awake at Manhole", 15) is not None)
        time.sleep(2.5)
        player_shot(r, a.slot, "escape-street")
        x, y, z = player(r)
        r.check("the player stands beside a street cover", any(abs(x - cx) < 4 and abs(z - cz) < 4 for cx, cz in COVERS), (x, y, z))
        r.check("the pockets are as before", pockets(status(r)) == before, before)
        r.check("nothing was put on the throne", r.wait_line(mark, r"the King empties the pockets", .5) is None)
        r.check("no trouble in the escape", not trouble(r, mark), trouble(r, mark)[:3])

    if "trip" in only:
        story(r, "chapter 2")
        r.cmd("settime 2300", wait=1.0)
        trip(r, "vigil on")
        fill(r)
        before = pockets(status(r))
        r.check("before the trip the bat, the weed and the cash are in the pockets", before[0] == 2 and before[2] is not None and abs(before[2] - CASH) < 1, before)
        # The King stays on his throne for the shots; the chase starts after them.
        trip(r, "throne hold", wait=.5)
        mark = sit(r, a.slot)
        took = r.wait_line(mark, r"the player sits on the throne \(console\), the throne takes them: under Vigil at night in chapter 2", 6)
        r.check("under Vigil at night in chapter 2 the throne takes the player", took is not None, took)
        r.check("the camera sinks into the throne", r.wait_line(mark, r"the throne swallows the player, the camera sinks", 8) is not None)
        r.check("trip 4 begins", r.wait_line(mark, r"trip 4 \(the throne\) begins at entrance 0", 8) is not None)
        built = r.wait_line(mark, r"the trash cathedral is built: ", 12)
        r.check("the trash cathedral is built with the King himself and a way out", built is not None and "King himself" in built and "14 of 14" in built and "the way out at" in built, built)
        entered = r.wait_line(mark, r"Vance world: the player entered 'cathedral'", 12)
        r.check("the player stands in the cathedral (slot 6)", entered is not None and "2100.00" in entered, entered)
        if entered:
            # The eyes open slowly after the black; shots before that are black.
            time.sleep(4.5)
        line = r.wait_line(mark, r"line queued \(Sewer King\): \"Who sat in my chair\?\"", 6)
        r.check("the King asks who sat in his chair", line is not None, line)
        inside = pockets(status(r))
        r.check("inside, the pockets are still full", inside == before, inside)
        shot(r, a.slot, "cathedral-nave", (SLOT6[0] + 1.5, SLOT6[1] + 2.4, SLOT6[2] + 9.0), (SLOT6[0], SLOT6[1] + 3.8, SLOT6[2] - 9.0), 85)
        shot(r, a.slot, "cathedral-pipe", (SLOT6[0] + 30.0, SLOT6[1] + 2.0, SLOT6[2] + 14.0), (SLOT6[0] + 30.0, SLOT6[1] + 1.6, SLOT6[2] + 40.0), 75)
        player_shot(r, a.slot, "cathedral-player")
        r.check("the King waits on his throne while held", r.wait_line(mark, r"the King gets up and gives chase", 1) is None)
        mark = r.mark()
        trip(r, "throne hold off", wait=.3)
        chase = r.wait_line(mark, r"the King gets up and gives chase", 8)
        r.check("the King gets up and chases", chase is not None, chase)
        player_shot(r, a.slot, "chase")
        trip(r, "throne catch", wait=.5)
        caught = r.wait_line(mark, r"line queued \(Sewer King\): \"Got you\. Your pockets stay on my throne\.\"", 6)
        r.check("caught: the King says the pockets stay on his throne", caught is not None, caught)
        emptied = r.wait_line(mark, r"the King empties the pockets \(the King caught the player\): 2 item\(s\), cash 300(\.\d+)?\.", 8)
        r.check("caught: the King empties both slots and the cash", emptied is not None, emptied)
        stored = r.wait_line(mark, r"'throne-stash' \(0\) from .+? for \S+: yes, stored 3, 4 on the throne", 6)
        r.check("the host stores the pockets plus the note (4 things)", stored is not None, stored)
        ended = r.wait_line(mark, r"trip 4 ends \(the King caught the player\); waking at Bin", 8)
        r.check("the trip ends with the catch and wakes at the bin", ended is not None, ended)
        binpos = r.wait_line(mark, r"the skip bin '@Businesses/Hyland Medical/Exterior/Disposal skip bin' spans .* the player wakes inside at \(([-\d., ]+)\)", 10)
        r.check("the skip bin behind Hyland Medical is found and its position logged", binpos is not None, binpos)
        lying = r.wait_line(mark, r"the player wakes lying in the skip bin, the pockets emptied", 10)
        r.check("the player wakes lying in the skip bin", lying is not None, lying)
        time.sleep(1.0)
        player_shot(r, a.slot, "bin-lying")
        time.sleep(1.5)
        player_shot(r, a.slot, "bin-lying-later")
        r.check("awake at Bin", r.wait_line(mark, r"Vance trips: awake at Bin", 8) is not None)
        r.check("the player gets up in the bin", r.wait_line(mark, r"the player is up after the bin \(done\)", 12) is not None)
        time.sleep(1.0)
        player_shot(r, a.slot, "bin-inside")
        x, y, z = player(r)
        r.check("the player stands inside the bin", 99.4 < x < 103.2 and 71.0 < z < 72.8, (x, y, z))
        r.note("interact: %s" % press(r, "BinRim"))
        r.check("the rim of the bin lets the player climb out", r.wait_line(mark, r"the player climbed out of the skip bin", 8) is not None)
        time.sleep(1.5)
        player_shot(r, a.slot, "bin-out")
        x, y, z = player(r)
        r.check("the player stands outside the bin behind Hyland Medical", abs(x - 101.3) < 3 and 73 < z < 77, (x, y, z))
        after = pockets(status(r))
        r.check("after waking the pockets are empty", after[0] == 0 and after[2] == 0, after)
        r.check("no trouble and no health lost in the trip", not trouble(r, mark), trouble(r, mark)[:3])

    if "timeout" in only:
        r.cmd("clearinventory", wait=.8)
        r.cmd("give ogkush 3", wait=.8)
        r.set_cash(0)
        mark = sit(r, a.slot)
        entered = r.wait_line(mark, r"Vance world: the player entered 'cathedral'", 20)
        r.check("a second trip opens the cathedral again", entered is not None, entered)
        r.wait_line(mark, r"the King gets up and gives chase", 8)
        trip(r, "throne timeout", wait=.5)
        ran = r.wait_line(mark, r"line queued \(Sewer King\): \"Run, then\. Your pockets stay on my throne\.\"", 6)
        r.check("out of time: the King lets the player run", ran is not None, ran)
        r.check("out of time the pockets go too", r.wait_line(mark, r"the King empties the pockets \(the chase ran out of time\)", 6) is not None)
        r.check("the timeout ends the trip at the bin", r.wait_line(mark, r"trip 4 ends \(the chase ran out of time\); waking at Bin|Vance trips: awake at Bin", 20) is not None)
        # The weed and, if set_cash left cents, a cash entry; the pile grows by exactly that, no second note.
        stored = r.wait_line(mark, r"'throne-stash' \(0\) .* stored (\d+), (\d+) on the throne", 2)
        m = re.search(r"stored (\d+), (\d+) on the throne", stored or "")
        r.check("the second pockets join the pile (the note is not added twice)", m is not None and int(m.group(2)) == 4 + int(m.group(1)), stored)
        r.wait_line(mark, r"the player is up after the bin \(done\)", 12)
        r.check("no trouble in the timeout trip", not trouble(r, mark), trouble(r, mark)[:3])

    if "pile" in only:
        s1(a.slot, "tp", "51.5", "-8.0", "72.05")
        mark = r.mark()
        bag = r.wait_line(mark, BAG_THERE, 10) or r.wait_line(start, BAG_THERE, 3)
        r.check("a trash bag with the player's things lies in front of the throne", bag is not None, bag)
        shot(r, a.slot, "bag", (51.7, -7.0, 70.9), (53.8, -8.0, 72.1), 65)
        mark = r.mark()
        trip(r, "throne note", wait=1.0)
        read = r.wait_line(mark, r"reader opened for 'From the King' \(pencil page\)", 5)
        r.check("the King's note opens in the reader", read is not None, read)
        player_shot(r, a.slot, "note")
        trip(r, "throne note close", wait=.6)
        r.check("the reader closes", r.wait_line(mark, r"reader closed \(console\)", 5) is not None)

    if "save" in only:
        line = status(r)
        before = piles(line)
        mark, ok = reload(r, a.save)
        r.check("save and load", ok)
        trip(r, "vigil on")
        line = status(r)
        after = piles(line)
        r.check("the pile is the same after the load", before[0] is not None and before == after, "%s -> %s" % (before, after))
        items = r.wait_line(mark, r"Vance quest items (are registered again|lost their definitions)", 2)
        r.check("the quest items (the note) survive the load", items is not None and "registered again" in items and "lost" not in items, items)

    if "take" in only:
        s1(a.slot, "tp", "51.5", "-8.0", "72.05")
        r.cmd("clearinventory", wait=.8)
        r.set_cash(0)
        time.sleep(1.0)
        mark = r.mark()
        held = piles(status(r))
        trip(r, "throne bag", wait=1.5)
        opened = r.wait_line(mark, r"the bag is open with (\d+) thing\(s\)", 8)
        m = re.search(r"open with (\d+) thing", opened or "")
        r.check("the bag opens the storage window with every thing in it", m is not None and int(m.group(1)) == held[1], "%s, held %s" % (opened, held))
        player_shot(r, a.slot, "bag-open")
        trip(r, "throne bag close", wait=1.5)
        left = r.wait_line(mark, r"(\d+) thing\(s\) went back into the bag \(left in the bag", 8)
        r.check("closing the full bag hands everything back to the host", left is not None and piles(status(r)) == held, "%s, %s" % (left, piles(status(r))))
        there = s1(a.slot, "find", "", "--under", "Based_VanceThroneBags", "-n", "20").get("matched", 0)
        r.check("the bag still lies there after closing it full", there > 0, "%s renderers and colliders of the bag" % there)
        trip(r, "throne take", wait=1.5)
        back = r.wait_line(mark, r"taken back from the throne: ", 10)
        r.check("the things come back from the throne", back is not None, back)
        line = status(r)
        now = pockets(line)
        ids = " ".join(now[1])
        r.check("the bat, the weed and the note are back in the pockets", "baseballbat" in ids and "ogkush" in ids and "based_vance_kingnote" in ids, now)
        r.check("the cash is back", now[2] is not None and abs(now[2] - CASH) < 1, now)
        r.check("the weed of both trips is back (5 + 3)", "ogkushx8" in ids or ids.count("ogkush") >= 2, ids)
        r.check("the throne is empty afterwards", piles(line) == (0, 0), piles(line))
        time.sleep(4)
        found = s1(a.slot, "find", "", "--under", "Based_VanceThroneBags", "-n", "20")
        r.check("the empty bag is gone", not (found.get("objects") or []) and "raw" not in found, str(found)[:200])
        mark2 = r.mark()
        trip(r, "throne take", wait=1.5)
        r.check("a second take gives nothing", r.wait_line(mark2, r"nothing taken from the throne", 6) is not None)
        r.check("no trouble while taking back", not trouble(r, mark), trouble(r, mark)[:3])

    if "gags" in only:
        trip(r, "vigil off", wait=1.0)
        trip(r, "gags off", wait=.5)
        r.cmd("clearinventory", wait=.8)
        r.cmd("give baseballbat 1", wait=.8)
        mark = r.mark()
        trip(r, "gags equip baseballbat", wait=1.0)
        sober = status_gags = r.wait_line(mark, r"trip gags equip: slot \d+ \(baseballbat\) equipped", 5)
        r.check("sober, the bat is equipped", sober is not None, sober)
        r.check("sober, no gag starts", r.wait_line(mark, r"Vance gags: on", 3) is None)
        player_shot(r, a.slot, "gags-sober-bat")
        # Near the motel, where NPCs walk, so a few avatars are in range for the heads.
        s1(a.slot, "tp", "-53.0", "1.1", "79.0")
        time.sleep(2.0)
        mark = r.mark()
        trip(r, "vigil on", wait=2.0)
        r.check("under Vigil the gags start", r.wait_line(mark, r"Vance gags: on for the tripping player \(under Vigil\)", 5) is not None)
        gun = r.wait_line(mark, r"Vance gags: the player's bat looks like a gun now|Vance gags: .* looks like a gun now", 6)
        r.check("the bat looks like a gun", gun is not None, gun)
        player_shot(r, a.slot, "gags-gun")
        time.sleep(2.0)
        mark2 = r.mark()
        trip(r, "gags status", wait=1.0)
        st = r.wait_line(mark2, r"trip gags: gags: on, (\d+) bat\(s\) as guns, (\d+) Vance head\(s\)", 5)
        m = re.search(r"(\d+) Vance head\(s\)", st or "")
        r.check("other people wear Vance heads", m is not None and int(m.group(1)) > 0, st)
        # By day and with empty hands, or the held gun stands in the corner of the pictures.
        r.cmd("clearinventory", wait=.8)
        r.cmd("settime 1300", wait=1.5)
        for i, (dx, dz) in enumerate(((1, 1), (-1, -1), (1, -1), (-1, 1))):
            # The wearer walks on between the pictures; the camera moves out of the way of walls and trees.
            mark2 = r.mark()
            trip(r, "gags status", wait=.3)
            st = r.wait_line(mark2, r"trip gags: gags: on, (\d+) bat\(s\) as guns, (\d+) Vance head\(s\)", 5)
            head = re.search(r"a head at \(([-\d.]+), ([-\d.]+), ([-\d.]+)\)", st or "")
            if head:
                hx, hy, hz = map(float, head.groups())
                shot(r, a.slot, "gags-head-%d" % (i + 1), (hx + dx * 1.5, hy + .1, hz + dz * 1.5), (hx, hy - .3, hz), 60, "move")
        mark3 = r.mark()
        # Held, the figures stay for the shots instead of going once looked at.
        trip(r, "gags hold", wait=.5)
        trip(r, "gags congregation", wait=1.5)
        cong = r.wait_line(mark3, r"member\(s\) of the congregation stand behind the player at \(([-\d.]+), ([-\d.]+), ([-\d.]+)\)", 5)
        r.check("the congregation stands behind the player", cong is not None, cong)
        trip(r, "gags goblin", wait=1.5)
        gob = r.wait_line(mark3, r"the goblin peeks round a corner at \(([-\d.]+), ([-\d.]+), ([-\d.]+)\)", 5)
        r.check("the goblin peeks round a corner", gob is not None, gob)
        if cong:
            x, y, z = map(float, re.search(r"at \(([-\d.]+), ([-\d.]+), ([-\d.]+)\)", cong).groups())
            shot(r, a.slot, "gags-congregation", (x + 3.0, y + 1.6, z + 3.0), (x, y + 1.2, z), 60, "move")
        if gob:
            x, y, z = map(float, re.search(r"at \(([-\d.]+), ([-\d.]+), ([-\d.]+)\)", gob).groups())
            shot(r, a.slot, "gags-goblin", (x + 2.5, y + 1.2, z + 2.5), (x, y + .8, z), 60, "move")
        mark4 = r.mark()
        trip(r, "gags hold off", wait=.5)
        trip(r, "vigil off", wait=2.0)
        off = r.wait_line(mark4, r"Vance gags: off \((.*)\); (\d+) gun\(s\) are bats again, (\d+) Vance head\(s\) taken off", 5)
        r.check("when the Vigil ends every gag stops", off is not None, off)
        trip(r, "gags status", wait=1.0)
        clean = r.wait_line(mark4, r"trip gags: gags: off.*0 bat\(s\) as guns, 0 Vance head\(s\), 0 figure\(s\)", 5)
        r.check("nothing of the gags is left", clean is not None, clean)
        player_shot(r, a.slot, "gags-off-bat")
        trip(r, "status", wait=1.0)
        path = r.wait_line(mark4, r"trip: phase Idle.*path off \(vigil False", 5)
        r.check("sober, the tally path is off", path is not None, path)
        r.check("no gag errors", not trouble(r, mark), trouble(r, mark)[:3])

    trip(r, "reset")
    r.check("no throne or trip errors in the whole run", not trouble(r, start), trouble(r, start)[:3])
    r.summary()


if __name__ == "__main__":
    main()
