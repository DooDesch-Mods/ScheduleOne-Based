"""
In-game check of the Vigil trips of "Room One" (Based Content/MotelRoom/VanceTrip*): the tally path and the entrance, the
Vance world of trips 1 to 3 (motel corridor and rent till, toy town and town hall, sewer church and the choice), waking on
the mattress with the polaroid, waking at the spots and at the entrance, the replay, the effect running out, the live tally
with the red stroke and the empty robes. Drives a running test slot over the ScheduleMCP bridge, reads the Based log lines
and takes camera shots into Tests/out/. Every check prints PASS or FAIL.

Needs a Debug build of Based and a fresh test save 5. The run makes the player own the Motel Room, completes the cellar and
the tunnel, and sets the story through `baseddiag story`. Vigil is forced with `trip vigil on` because the console cannot
consume a product.

    python _wt-Based-x/Tests/vance-trips.py [--slot mptest2] [--only path,marks,trip1,trip2,trip3,replay,wear,tally,robes,pocket]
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
ALL = ["path", "marks", "trip1", "trip2", "trip3", "replay", "wear", "tally", "robes", "pocket"]


def trip(r, text, wait=1.0):
    r.cmd("baseddiag %s trip %s" % (SITE, text), wait=wait)


def story(r, text, wait=.8):
    r.cmd("baseddiag %s story %s" % (SITE, text), wait=wait)


def shot(r, slot, name, eye, target, fov=70):
    res = s1(slot, "cam", "shot", "--eye", *map(str, eye), "--target", *map(str, target), "--sight", "off", "--fov", str(fov), "--hud", "hide")
    path = res.get("path")
    if not path or not os.path.isfile(path):
        r.note("shot %s failed: %s" % (name, res))
        return None
    os.makedirs(OUT, exist_ok=True)
    dest = os.path.join(OUT, "trips-" + name + ".png")
    shutil.copyfile(path, dest)
    r.note("shot: " + dest)
    return dest


def player_shot(r, slot, name):
    # The plain screenshot prints its path instead of JSON.
    res = s1(slot, "shot")
    path = res.get("path") or res.get("raw", "").strip().split("\n")[-1].strip()
    if not path or not os.path.isfile(path):
        r.note("player shot %s failed: %s" % (name, res))
        return None
    os.makedirs(OUT, exist_ok=True)
    dest = os.path.join(OUT, "trips-" + name + ".png")
    shutil.copyfile(path, dest)
    r.note("shot: " + dest)
    return dest


def errors_since(r, mark):
    # Failures log at error level; warnings for parts deliberately left out (an NPC template without an ID) do not count.
    return [l for l in r.lines(mark) if "[Based]" in l and ("Vance trips" in l or "Vance world" in l) and ("[ERROR]" in l or " failed" in l)]


def enter(r, args, world, timeout=25):
    # A screen transition still running (the last wake opening the eyes) refuses the start; try again a few times.
    for attempt in range(4):
        mark = r.mark()
        trip(r, "go " + args, wait=.5)
        if r.wait_line(mark, r"trip go %s: refused" % re.escape(args), 1.5) is None:
            break
        time.sleep(2.5)
    line = r.wait_line(mark, r"Vance world: the player entered '%s'" % world, timeout)
    if line:
        time.sleep(4.5)
    return mark, line


def awake(r, mark, where, timeout=25):
    return r.wait_line(mark, r"Vance trips: awake at %s" % where, timeout)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest2")
    ap.add_argument("--only", default=",".join(ALL))
    a = ap.parse_args()
    only = set(a.only.split(","))
    r = Run(a.slot)
    start = r.mark()

    # Setup: the cellar and the tunnel stand, the story stands at "Tonight.", it is night, Vigil is forced.
    r.cmd("setowned motelroom", wait=1.0)
    s1(a.slot, "tp", "-71.0", "1.0", "77.0")
    r.cmd("baseddiag %s phase cellar:complete" % SITE, wait=3.0)
    s1(a.slot, "tp", "-71.0", "-1.3", "83.5")
    cellar = r.wait_line(start, r"Motel cellar liner built|live tally shows \d+ strokes", 20)
    if cellar is None:
        # A rerun in the same game: the cellar stood before this run; the trip status names the live tally on its wall.
        trip(r, "status", wait=2.0)
        cellar = r.wait_line(start, r"live tally \d+\+\d", 6)
    r.check("the finished cellar stands", cellar is not None, cellar)
    r.cmd("baseddiag %s tunnel set 3" % SITE, wait=3.0)
    r.cmd("baseddiag %s secret story donna.motel-cellar 3" % SITE, wait=1.5)
    trip(r, "reset")
    story(r, "choice none")
    for m in ("Trip1", "Trip2", "Trip3", "Polaroid", "BarnPolaroid", "ToothTaken", "Talk5", "Talk6"):
        story(r, "clear " + m, wait=.3)
    story(r, "mark Tonight")
    r.cmd("settime 2300", wait=1.0)
    trip(r, "vigil on")

    if "path" in only:
        mark = r.mark()
        s1(a.slot, "tp", "-71.0", "-1.3", "83.5")
        trip(r, "status", wait=1.5)
        st = r.wait_line(mark, r"trip: phase Idle.*planned 1 via entrance 1, path wanted", 6)
        r.check("under Vigil at night story trip 1 is planned through the cellar wall", st is not None, st)
        r.check("entrance 1 is probed against the cellar wall", r.wait_line(start, r"entrance 1 probed: mark|entrances 1@\(", 8) is not None)
        r.check("the tally path shows", r.wait_line(start, r"the tally path shows, leading to entrance 1", 8) is not None)
        r.check("the entrance mark glows", r.wait_line(start, r"the entrance mark of trip 1 .fresh. glows", 8) is not None)
        shot(r, a.slot, "path-cellar", (-70.6, -1.2, 84.4), (-73.85, -1.6, 82.55), 80)
        mark = r.mark()
        trip(r, "at 1", wait=.5)
        s1(a.slot, "tp", "-72.9", "-1.3", "82.6")
        began = r.wait_line(mark, r"trip 1 \(story\) begins at entrance 1 \(the player reached the entrance\)", 12)
        r.check("walking into the entrance closes the eyes and starts trip 1", began is not None, began)
        entered = r.wait_line(mark, r"Vance world: the player entered 'motel'", 20)
        r.check("the player is put into the motel world", entered is not None, entered)
        if entered:
            time.sleep(4.5)
            trip(r, "wake entrance", wait=.5)
            r.check("woken at the entrance again", awake(r, mark, "Entrance") is not None)

    if "marks" in only:
        # From places a player really starts at: the trail must know the way on foot, lie in front and be fresh.
        story(r, "mark Breach")
        for name, at, target in (("motel", (-57.3, 1.75, 76.3), 1), ("town", (-20.0, 1.6, 100.0), 1), ("cellar", (-70.0, -1.3, 78.0), 2), ("westarm", (-45.0, -6.4, 90.5), 1), ("sewer", (-24.0, -6.6, 75.5), 3)):
            trip(r, "path off", wait=.6)
            s1(a.slot, "tp", *[str(v) for v in at])
            time.sleep(1.0)
            mark = r.mark()
            trip(r, "path on %d" % target, wait=.5)
            laid = r.wait_line(mark, r"the trail to entrance %d is laid ahead: \d+ m" % target, 8)
            r.check("from the %s the trail to entrance %d knows the way" % (name, target), laid is not None and "no way known" not in laid, laid)
            stands = r.wait_line(mark, r"the trail stands with \d+ marks", 12)
            r.check("its marks stand (%s)" % name, stands is not None, stands)
            for metres in (0, 12):
                trip(r, "walk %d" % metres, wait=1.2)
                player_shot(r, a.slot, "marks-%s-%d" % (name, metres))
        # The same way once more as the way to a trip the player knows.
        s1(a.slot, "tp", "-70.0", "-1.3", "78.0")
        mark = r.mark()
        trip(r, "path on 2 seen", wait=.5)
        r.check("the way to a known trip is laid dried", r.wait_line(mark, r"the trail to entrance 2 is laid ahead: \d+ m .*dried", 8) is not None)
        r.wait_line(mark, r"the trail stands with \d+ marks", 12)
        trip(r, "walk 0", wait=1.2)
        player_shot(r, a.slot, "marks-cellar-known")
        trip(r, "path off", wait=.6)

    if "trip1" in only:
        # The polaroid needs a free slot.
        r.cmd("clearinventory", wait=.5)
        mark, entered = enter(r, "1", "motel")
        r.check("trip 1 opens the motel world", entered is not None, entered)
        built = r.wait_line(mark, r"trip 1 built: 58 doors, rooms Congregation,Polaroids,Teeth,Office,Circle,Bathroom,Dealer,Birthday", 5)
        r.check("the corridor has 58 doors and the eight rooms in story order", built is not None, built)
        # The world is built in one frame: the game stands still for this long, and Windows offers to close a game that does.
        opened = r.wait_line(mark, r"Vance world: 'motel' opened", 2)
        stamps = [re.match(r"\[(\d+):(\d+):([\d.]+)\]", line or "") for line in (opened, built)]
        seconds = None
        if all(stamps):
            first, last = [int(m[1]) * 3600 + int(m[2]) * 60 + float(m[3]) for m in stamps]
            seconds = (last - first) % 86400
        r.check("the motel world is built within 8 s", seconds is not None and seconds < 8, "%s s" % seconds)
        shot(r, a.slot, "trip1-corridor", (-882.0, -2998.4, -1500.0), (-860.0, -2998.6, -1500.0), 75)
        shot(r, a.slot, "trip1-door", (-866.0, -2998.5, -1500.6), (-864.0, -2998.8, -1498.6), 70)
        shot(r, a.slot, "trip1-congregation", (-879.6, -2998.2, -1498.0), (-877.5, -2999.4, -1495.0), 90)
        base = (-1500.0 + 600.0, -3000.0, -1500.0)
        shot(r, a.slot, "trip1-corridor-before", (base[0] + 49.5, base[1] + 1.6, base[2]), (base[0] + 40.0, base[1] + 1.5, base[2]), 75)
        s1(a.slot, "tp", str(base[0] + 51.0), str(base[1] + 1.1), str(base[2]))
        r.check("past 50 m the corridor wraps", r.wait_line(mark, r"the corridor wraps by -32 m", 8) is not None)
        shot(r, a.slot, "trip1-corridor-after", (base[0] + 17.5, base[1] + 1.6, base[2]), (base[0] + 8.0, base[1] + 1.5, base[2]), 75)
        mark = r.mark()
        trip(r, "motel teeth in", wait=1.0)
        r.check("a visited room's marks dry", r.wait_line(mark, r"in room Teeth; its marks dry \(7 rooms not seen yet\)", 6) is not None)
        trip(r, "motel teeth", wait=1.0)
        shot(r, a.slot, "trip1-doors-new-seen", (base[0] + 34.0, base[1] + 1.6, base[2] - 1.1), (base[0] + 38.5, base[1] + .7, base[2] + 1.4), 85)
        shot(r, a.slot, "trip1-door-new", (base[0] + 30.0, base[1] + 1.6, base[2] + 1.0), (base[0] + 30.0, base[1] + 1.0, base[2] - 1.5), 75)
        # Inside the office, in front of the mouth (the room lies behind the south door of segment 11).
        s1(a.slot, "tp", str(base[0] + 45.4), str(base[1] + 1.1), str(base[2] - 4.6))
        greet = r.wait_line(mark, r"line queued \(Donna\): \"Rent's due", 8)
        r.check("near the rent till Donna says the rent is due", greet is not None, greet)
        shot(r, a.slot, "trip1-office", (-853.8, -2998.2, -1502.0), (-851.6, -2998.6, -1507.2), 85)
        mark = r.mark()
        trip(r, "pay", wait=.5)
        r.check("the rent goes into the mouth", r.wait_line(mark, r"the rent is paid into the mouth", 5) is not None)
        time.sleep(3.0)
        shot(r, a.slot, "trip1-mouth-chews", (base[0] + 45.2, base[1] + 1.65, base[2] - 6.0), (base[0] + 45.2, base[1] + 1.5, base[2] - 8.0), 70)
        opened = r.wait_line(mark, r"the checkout is open at door 10S", 10)
        r.check("the rent opens the checkout beside the till", opened is not None, opened)
        time.sleep(4.0)
        trip(r, "status", wait=1.0)
        r.check("the trip goes on after the rent", r.wait_line(mark, r"trip: phase Inside", 5) is not None and not r.lines(mark, "trip 1 ends"))
        shot(r, a.slot, "trip1-checkout", (base[0] + 45.5, base[1] + 1.6, base[2] + .9), (base[0] + 42.0, base[1] + 1.2, base[2] - 1.5), 80)
        trip(r, "motel checkout in", wait=.5)
        r.check("walking out through the checkout ends the trip", r.wait_line(mark, r"trip 1 ends \(the player went out through the checkout\)", 6) is not None)
        r.check("the host records story trip 1", r.wait_line(mark, r"Vance story: Trip1 done", 15) is not None)
        r.check("the player wakes on the mattress after story trip 1", r.wait_line(mark, r"wakes on Mr\. Vance's mattress \(story", 20) is not None)
        r.check("the polaroid camera flashes", r.wait_line(mark, r"the polaroid camera flashes", 8) is not None)
        r.check("the host records the polaroid", r.wait_line(mark, r"Vance story: Polaroid done", 8) is not None)
        r.check("the polaroid lands in the pocket", r.wait_line(mark, r"the polaroid is in the pocket \(first polaroid", 8) is not None)
        said = r.wait_line(mark, r"line queued \(Mr\. Vance\): \"You were gone six minutes\. I counted\.\"", 8)
        r.check("he says the player was gone six minutes", said is not None, said)
        shot(r, a.slot, "trip1-mattress", (-71.2, -1.3, 85.6), (-73.2, -1.8, 84.4), 70)
        r.check("the player gets up", r.wait_line(mark, r"the player gets up from the mattress \(done\)", 15) is not None)

    if "trip2" in only:
        story(r, "mark Trip1")
        story(r, "chapter 4")
        story(r, "mark ToothTaken")
        mark, entered = enter(r, "2", "toy-town", 40)
        r.check("trip 2 opens the toy town", entered is not None, entered)
        built = r.wait_line(mark, r"trip 2 built: (\d+) town parts, 1 terrain", 5)
        r.check("the toy town is copied from the map with its ground", built is not None, built)
        shot(r, a.slot, "trip2-town", (-310.0, -2985.0, -1480.0), (-298.0, -3000.0, -1500.0), 70)
        shot(r, a.slot, "trip2-door", (-299.0, -2999.0, -1498.3), (-297.3, -2999.6, -1498.45), 70)
        mark = r.mark()
        trip(r, "hall", wait=.5)
        read = r.wait_line(mark, r"the hall reads deals \d+, earnings \d+, days \d+, sleeps \d+", 10)
        r.check("inside the hall Mr. Vance reads the save's numbers", read is not None, read)
        shot(r, a.slot, "trip2-hall", (-300.0, -2998.3, -1337.5), (-300.0, -2998.7, -1332.8), 70)
        r.check("the host records story trip 2", r.wait_line(mark, r"Vance story: Trip2 done", 40) is not None)
        woke = awake(r, mark, "(Roof|Dumpster|Porch|Grate)", 30)
        r.check("after trip 2 the player wakes at one of the four spots", woke is not None, woke)
        player_shot(r, a.slot, "trip2-wake")

    if "trip3" in only:
        story(r, "mark Trip1")
        story(r, "mark Trip2")
        story(r, "chapter 5")
        story(r, "mark Talk5")
        mark, entered = enter(r, "3", "church")
        r.check("trip 3 opens the church", entered is not None, entered)
        built = r.wait_line(mark, r"trip 3 built: 8 robed members", 5)
        r.check("the church holds eight robed members", built is not None, built)
        shot(r, a.slot, "trip3-nave", (300.0, -2998.0, -1490.4), (300.0, -2998.6, -1482.0), 80)
        shot(r, a.slot, "trip3-pulpit", (300.4, -2998.3, -1485.4), (302.8, -2998.6, -1482.0), 65)
        base = (-1500.0 + 3 * 600.0, -3000.0, -1500.0)
        s1(a.slot, "tp", str(base[0]), str(base[1] + 1.1), str(base[2] + 15.6))
        mark = r.mark()
        trip(r, "choose 2", wait=.5)
        chosen = r.wait_line(mark, r"the host answered the choice: chosen: LetThemSleep", 8)
        r.check("the host keeps the first choice (Let them sleep)", chosen is not None, chosen)
        r.check("Trip3 is recorded", r.wait_line(mark, r"Vance story: Trip3 done", 5) is not None)
        r.check("Mr. Vance sleeps tonight (vance.asleep set)", r.wait_line(mark, r"Vance story: vance\.asleep = \d+", 5) is not None)
        r.check("the church plays the choice for every tripper", r.wait_line(mark, r"the church plays the choice LetThemSleep", 5) is not None)
        shot(r, a.slot, "trip3-asleep", (300.0, -2997.6, -1488.0), (302.5, -2998.6, -1480.5), 70)
        mark2 = r.mark()
        trip(r, "choose 1", wait=.5)
        again = r.wait_line(mark2, r"choice 1 ignored \(console\), the stage is (Playing|Done)|chosen before: LetThemSleep", 8)
        r.check("a second choice does not overrule the first", again is not None, again)
        r.check("after the choice the player wakes at the crawl hatch", awake(r, mark, "Entrance", 30) is not None)

    if "replay" in only:
        trip(r, "status", wait=1)
        mark, entered = enter(r, "1 replay", "motel-replay")
        r.check("a replay opens its own motel world", entered is not None, entered)
        built = r.wait_line(mark, r"trip 1 built: 58 doors, rooms .* \(shuffled\)", 5)
        r.check("the replay shuffles the rooms", built is not None, built)
        mark = r.mark()
        trip(r, "pay", wait=.5)
        r.check("the rent opens the checkout in a replay", r.wait_line(mark, r"the checkout is open", 14) is not None)
        time.sleep(1.0)
        trip(r, "motel checkout in", wait=.5)
        woke = awake(r, mark, "(Mattress|Roof|Dumpster|Porch|Grate)", 30)
        r.check("the replay wakes at a picked spot", woke is not None, woke)
        r.check("a replay records no story milestone", not r.lines(mark, "Vance story: Trip1 done"))

    if "wear" in only:
        mark, entered = enter(r, "1 replay", "motel-replay")
        r.check("a trip starts for the wear-off check", entered is not None, entered)
        mark = r.mark()
        trip(r, "vigil off", wait=.5)
        time.sleep(4.0)
        trip(r, "status", wait=1.0)
        r.check("the trip goes on when the Vigil wears off", r.wait_line(mark, r"trip: phase Inside", 5) is not None and not r.lines(mark, "trip 1 ends"))
        trip(r, "wake entrance", wait=.5)
        r.check("the player is awake again", awake(r, mark, "Entrance", 15) is not None)
        trip(r, "vigil on")

    if "tally" in only:
        s1(a.slot, "tp", "-71.0", "-1.3", "83.5")
        mark = r.mark()
        trip(r, "status", wait=2.5)
        live = r.wait_line(start, r"live tally shows \d+ strokes", 10)
        r.check("Mr. Vance's live tally hangs in the cellar", live is not None, live)
        story(r, "mark Talk6")
        story(r, "morning", wait=2.5)
        red = r.wait_line(mark, r"live tally shows \d+ strokes and one in red, with the barn polaroid of 1971", 10)
        r.check("after the last talk's morning a red stroke and the barn polaroid show", red is not None, red)
        shot(r, a.slot, "tally-wall", (-72.0, -1.6, 82.6), (-73.85, -1.8, 82.55), 60)

    if "robes" in only:
        mark = r.mark()
        story(r, "choice wake")
        story(r, "mark Trip3")
        trip(r, "robes", wait=1.0)
        s1(a.slot, "tp", "-49.0", "-6.4", "91.5")
        robes = r.wait_line(mark, r"empty robes lie in the west arm", 12)
        r.check("the morning after Wake them the empty robes lie in the west arm", robes is not None, robes)
        shot(r, a.slot, "robes", (-43.6, -5.9, 91.5), (-49.0, -7.5, 91.5), 75)

    trip(r, "reset")
    if "pocket" in only:
        r.cmd("clearinventory", wait=.5)
        for _ in range(9):
            r.cmd("give baseballbat", wait=.3)
        mark = r.mark()
        r.cmd("baseddiag %s story mark Tonight" % SITE, wait=.5)
        trip(r, "polaroid", wait=.5)
        r.check("with full pockets the polaroid waits", r.wait_line(mark, r"the polaroid does not fit .* it waits for a free slot", 6) is not None)
        r.check("it is not given while the pockets are full", r.wait_line(mark, r"the polaroid is in the pocket", 5) is None)
        r.cmd("clearinventory", wait=.5)
        r.check("it goes in once a slot is free", r.wait_line(mark, r"the polaroid is in the pocket", 6) is not None)

    r.check("no trip errors in the log", not errors_since(r, start), errors_since(r, start))
    r.summary()


if __name__ == "__main__":
    main()
