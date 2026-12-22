"""
Camera pictures of every scene the Vance story builds, for a person to look at: the three trip worlds, the throne
cathedral and the trash bag, the tally path and the west arm's robes. Drives a running test slot and writes
Tests/out/look-<name>.png. Prints PASS per picture, FAIL when a world does not open or a picture is missing.

Needs a Debug build of Based and a fresh test save 5.

    python _wt-Based-x/Tests/vance-shots.py --slot mptest3 [--only path,trip1,trip2,trip3,throne,robes]
"""
import argparse
import importlib.util
import os
import shutil
import time

_here = os.path.dirname(os.path.abspath(__file__))


def _load(name, file):
    spec = importlib.util.spec_from_file_location(name, os.path.join(_here, file))
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


t = _load("vance_trips", "vance-trips.py")
th = _load("vance_throne", "vance-throne.py")
Run, s1, trip, story, enter = t.Run, t.s1, t.trip, t.story, t.enter
ALL = ["path", "trip1", "trip2", "trip3", "throne", "robes"]
SEGMENT, HALF = 4.0, 1.5


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--only", default=",".join(ALL))
    a = ap.parse_args()
    only = set(a.only.split(","))
    r = Run(a.slot)
    start = r.mark()

    def look(name, eye, target, fov=70):
        res = s1(a.slot, "cam", "shot", "--eye", *map(str, eye), "--target", *map(str, target), "--sight", "off", "--fov", str(fov), "--hud", "hide")
        path = res.get("path")
        ok = bool(path) and os.path.isfile(path)
        if ok:
            os.makedirs(t.OUT, exist_ok=True)
            shutil.copyfile(path, os.path.join(t.OUT, "look-" + name + ".png"))
        r.check("picture " + name, ok, None if ok else res)

    def player(name):
        res = s1(a.slot, "shot")
        path = res.get("path") or res.get("raw", "").strip().split("\n")[-1].strip()
        ok = bool(path) and os.path.isfile(path)
        if ok:
            shutil.copyfile(path, os.path.join(t.OUT, "look-" + name + ".png"))
        r.check("picture " + name, ok, None if ok else res)

    r.cmd("setpoliceignoreplayers true", wait=.4)
    # Empty hands: whatever is held would stand in the corner of every camera picture.
    trip(r, "gags off", wait=.5)
    r.cmd("clearinventory", wait=.8)
    r.cmd("setowned motelroom", wait=1.0)
    s1(a.slot, "tp", "-71.0", "1.0", "77.0")
    r.cmd("baseddiag %s phase cellar:complete" % t.SITE, wait=3.0)
    s1(a.slot, "tp", "-71.0", "-1.3", "83.5")
    time.sleep(3)
    r.cmd("baseddiag %s tunnel set 3" % t.SITE, wait=3.0)
    r.cmd("baseddiag %s secret story donna.motel-cellar 3" % t.SITE, wait=1.5)
    r.cmd("baseddiag sewerking", wait=1.0)
    trip(r, "reset")
    story(r, "choice none")
    story(r, "mark Tonight")
    r.cmd("settime 2300", wait=1.0)
    trip(r, "vigil on")

    if "path" in only:
        time.sleep(3)
        look("path-cellar", (-70.6, -1.2, 84.4), (-73.85, -1.6, 82.55), 80)

    if "trip1" in only:
        _, entered = enter(r, "1", "motel")
        r.check("the motel world opens", entered is not None, entered)
        base = (-900.0, -3000.0, -1500.0)

        def room(segment, side, x, y, z):
            # A point of a room behind the door of a segment: x to the side, z into the room.
            return (base[0] + (segment + .5) * SEGMENT + side * x, base[1] + y, base[2] + side * (HALF + .2 + z))

        look("motel-corridor", (base[0] + 18, base[1] + 1.65, base[2]), (base[0] + 40, base[1] + 1.4, base[2]), 75)
        look("motel-door", (base[0] + 33.2, base[1] + 1.6, base[2] - .9), (base[0] + 34, base[1] + 1.3, base[2] + 1.5), 70)
        look("motel-lamp", (base[0] + 31, base[1] + 1.5, base[2]), (base[0] + 34, base[1] + 2.65, base[2]), 60)
        look("congregation", room(5, 1, -.9, 1.9, .4), room(5, 1, 1.5, .6, 4.8), 85)
        for i in range(3):
            x = -.36 + i * 1.67
            look("sleeper-%d" % i, room(5, 1, x + .1, 2.3, 3.6), room(5, 1, x, .7, 5.0), 60)
        for i in range(3):
            x = -.36 + i * 1.67
            look("sleeper-face-%d" % i, room(5, 1, x + .45, 1.75, 4.9), room(5, 1, x, .72, 5.55), 50)
        look("polaroids", room(7, -1, -.6, 1.6, .3), room(7, -1, 1.2, 1.3, 6.0), 85)
        look("polaroids-chair", room(7, -1, -.8, 1.6, 4.6), room(7, -1, 2.6, .9, 1.8), 80)
        look("polaroid-near", room(7, -1, -.2, 1.5, 4.9), room(7, -1, -.4, 1.5, 6.1), 60)
        look("teeth", room(9, 1, -.6, 1.6, .3), room(9, 1, .9, 1.1, 6.0), 85)
        look("teeth-near", room(9, 1, .9, 1.45, 4.1), room(9, 1, .9, 1.2, 5.6), 60)
        look("teeth-bench", room(9, 1, .6, 1.6, 3.4), room(9, 1, 2.2, 1.0, 4.6), 65)
        look("office", room(11, -1, -.2, 1.8, .3), room(11, -1, -2.4, 1.4, 5.5), 85)
        look("office-left", room(11, -1, 1.4, 1.8, 3.6), room(11, -1, -5.0, .9, .8), 85)
        look("office-mouth", room(11, -1, .8, 1.6, 3.8), room(11, -1, .8, 1.4, 6.3), 70)
        look("office-donna", room(11, -1, -2.2, 1.7, 2.2), room(11, -1, -2.2, 1.6, 5.6), 70)
        trip(r, "wake entrance", wait=.5)
        t.awake(r, start, "Entrance")
        time.sleep(3)

    if "trip2" in only:
        story(r, "mark Trip1")
        _, entered = enter(r, "2", "toy-town", 40)
        r.check("the toy town opens", entered is not None, entered)
        player("town-player")
        look("town", (-304.0, -2998.3, -1495.5), (-297.5, -2999.3, -1500.0), 75)
        look("town-hall", (-300.4, -2998.7, -1497.6), (-297.0, -2999.4, -1498.45), 65)
        look("town-hall-side", (-298.6, -2999.0, -1500.6), (-296.8, -2999.4, -1498.4), 65)
        trip(r, "hall", wait=3.0)
        time.sleep(4)
        look("hall", (-300.0, -2998.3, -1339.0), (-300.0, -2998.9, -1332.8), 80)
        look("hall-side", (-297.0, -2998.2, -1331.5), (-303.0, -2999.2, -1335.5), 80)
        look("hall-desk", (-301.4, -2998.4, -1335.0), (-300.0, -2998.9, -1332.4), 60)
        t.awake(r, start, "(Roof|Dumpster|Porch|Grate)", 60)
        time.sleep(6)

    if "trip3" in only:
        for m in ("Trip1", "Trip2", "Talk5"):
            story(r, "mark " + m)
        story(r, "chapter 5")
        _, entered = enter(r, "3", "church")
        r.check("the church opens", entered is not None, entered)
        b = (300.0, -3000.0, -1500.0)
        look("church-entry", (b[0], b[1] - .1, b[2] + .6), (b[0], b[1] + 1.8, b[2] + 14), 80)
        look("church-passage", (b[0] - 12, b[1] + .4, b[2] + 1.5), (b[0] + 4, b[1] - .4, b[2] + 6), 80)
        look("nave", (b[0], b[1] + 2.0, b[2] + 9.6), (b[0], b[1] + 1.4, b[2] + 18), 80)
        look("nave-high", (b[0] - 9.5, b[1] + 6.0, b[2] + 8.5), (b[0] + 2, b[1] + .5, b[2] + 16), 80)
        look("pews", (b[0] - .3, b[1] + 1.7, b[2] + 16.2), (b[0] + 3.5, b[1] + .9, b[2] + 13), 75)
        look("pulpit", (b[0] + .4, b[1] + 1.7, b[2] + 14.6), (b[0] + 2.8, b[1] + 1.4, b[2] + 18.0), 65)
        look("altar", (b[0] - .3, b[1] + 1.7, b[2] + 13.0), (b[0], b[1] + 1.1, b[2] + 17.5), 70)
        look("king-goblin", (b[0] - 1.6, b[1] + 1.7, b[2] + 14.6), (b[0] - 2.1, b[1] + 1.0, b[2] + 18), 65)
        s1(a.slot, "tp", str(b[0]), str(b[1] + 1.1), str(b[2] + 15.6))
        time.sleep(1.5)
        player("church-player")
        trip(r, "wake entrance", wait=.5)
        time.sleep(8)

    if "throne" in only:
        story(r, "chapter 2")
        r.cmd("settime 2300", wait=1.0)
        trip(r, "vigil on")
        th.fill(r)
        trip(r, "throne hold", wait=.5)
        mark = th.sit(r, a.slot)
        entered = r.wait_line(mark, r"Vance world: the player entered 'cathedral'", 20)
        r.check("the cathedral opens", entered is not None, entered)
        time.sleep(5)
        c = th.SLOT6
        look("cathedral-nave", (c[0] + 1.5, c[1] + 2.4, c[2] + 9.0), (c[0], c[1] + 3.8, c[2] - 9.0), 85)
        look("cathedral-windows", (c[0] + 1.0, c[1] + 2.4, c[2] - 3.0), (c[0], c[1] + 5.0, c[2] + 11.0), 85)
        look("cathedral-mouth", (c[0] - 5.0, c[1] + 2.0, c[2] + 1.0), (c[0] + 16.0, c[1] + 2.0, c[2]), 80)
        look("cathedral-king", (c[0] + 1.6, c[1] + 2.0, c[2] + .8), (c[0], c[1] + 3.2, c[2] - 6.0), 75)
        look("cathedral-pipe", (c[0] + 30.0, c[1] + 2.0, c[2] + 14.0), (c[0] + 30.0, c[1] + 1.8, c[2] + 40.0), 75)
        look("cathedral-bend", (c[0] + 30.0, c[1] + 2.0, c[2] + 52.0), (c[0] + 25.0, c[1] + 2.0, c[2] + 68.0), 80)
        player("cathedral-player")
        trip(r, "throne hold off", wait=.3)
        trip(r, "throne catch", wait=.5)
        r.wait_line(mark, r"the player is up after the bin \(done\)", 40)
        s1(a.slot, "tp", "51.6", "-8.0", "72.05")
        time.sleep(3)
        look("bags", (51.7, -7.0, 70.9), (53.8, -8.0, 72.1), 65)
        look("bags-front", (52.2, -7.4, 72.05), (53.6, -8.1, 72.05), 60)
        trip(r, "throne bag", wait=2.0)
        player("bag-open")
        trip(r, "throne bag close", wait=1.5)
        player("bag-closed")

    if "robes" in only:
        story(r, "choice wake")
        story(r, "mark Trip3")
        trip(r, "robes", wait=1.0)
        s1(a.slot, "tp", "-49.0", "-6.4", "91.5")
        time.sleep(4)
        look("robes", (-43.6, -5.9, 91.5), (-49.0, -7.5, 91.5), 75)

    trip(r, "reset")
    r.check("no errors in the log", not t.errors_since(r, start), t.errors_since(r, start)[:3])
    r.summary()


if __name__ == "__main__":
    main()
