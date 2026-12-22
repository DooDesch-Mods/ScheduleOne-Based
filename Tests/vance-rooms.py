"""
In-game check of the four rooms behind the motel corridor's doors (Based Content/MotelRoom/VanceTripRooms.cs): Benji's
shop, the bathroom with the mirror, the customers in the circle and the birthday of 1994. Drives a running test slot over
the ScheduleMCP bridge, presses the rooms' interactions through the game's own path, reads the Based log lines and takes
camera shots into Tests/out/rooms-*.png. Every check prints PASS or FAIL.

Needs a Debug build of Based and a fresh test save 5.

    python _wt-Based-x/Tests/vance-rooms.py [--slot mptest] [--only dealer,bathroom,circle,birthday]
"""
import argparse
import importlib.util
import os
import time

_here = os.path.dirname(os.path.abspath(__file__))


def _load(name, file):
    spec = importlib.util.spec_from_file_location(name, os.path.join(_here, file))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


trips = _load("vance_trips", "vance-trips.py")
Run, s1, trip = trips.Run, trips.s1, trips.trip
BASE = (-900.0, -3000.0, -1500.0)
ROOMS = {"circle": (5, -1), "bathroom": (7, 1), "dealer": (9, -1), "birthday": (11, 1)}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--only", default=",".join(ROOMS))
    a = ap.parse_args()
    only = a.only.split(",")
    r = Run(a.slot)
    start = r.mark()

    def world(room, x, y, z):
        segment, side = ROOMS[room]
        return (BASE[0] + segment * 4 + 2 + side * x, BASE[1] + y, BASE[2] + side * (1.7 + z))

    def look(room, name, eye, target, fov=75):
        trips.shot(r, a.slot, "room-%s-%s" % (room, name), world(room, *eye), world(room, *target), fov)

    def go(room, x, z):
        at = world(room, x, 1.1, z)
        s1(a.slot, "tp", *map(str, at))

    def use(query):
        res = r.g.call("interact", {"query": query}, timeout_ms=8000) or {}
        r.note("interact %s: %s" % (query, str(res)[:160]))

    for name in ("bad off", "vigil on"):
        trip(r, name)
    mark, entered = trips.enter(r, "1", "motel")
    r.check("trip 1 opens the motel world", entered is not None, entered)
    built = r.wait_line(mark, r"trip 1 built: 58 doors, rooms .*Circle,Bathroom,Dealer,Birthday", 5)
    r.check("the corridor has the four new rooms", built is not None, built)

    if "circle" in only:
        mark = r.mark()
        trip(r, "motel circle", wait=1.5)
        look("circle", "door", (0, 1.6, .2), (1.4, .9, 4))
        trip(r, "motel circle in", wait=.2)
        r.check("the customers look at the player", r.wait_line(mark, r"the customers look at the player", 5) is not None)
        time.sleep(2.5)
        look("circle", "in", (0, 1.7, .3), (1.4, .9, 4))
        go("circle", 1.1, 2.2)
        time.sleep(2.0)
        look("circle", "reach", (-.7, 2.3, .8), (1.4, .9, 3.6))
        look("circle", "eyes", (1.1, 1.65, 2.2), (1.4, .95, 5.2))
    if "bathroom" in only:
        mark = r.mark()
        trip(r, "motel bathroom in", wait=1.5)
        look("bathroom", "room", (-1.0, 1.9, .3), (1.2, .5, 3.2), 85)
        look("bathroom", "tub", (.5, 1.6, 1.9), (1.62, .5, 2.9), 80)
        trips.player_shot(r, a.slot, "room-bathroom-mirror-player")
        look("bathroom", "mirror", (.35, 1.65, 1.2), (0, 1.3, 3.9), 70)
        go("bathroom", 0, 2.4)
        r.check("the reflection stops following", r.wait_line(mark, r"the reflection stops following", 20) is not None)
        time.sleep(3.2)
        trips.player_shot(r, a.slot, "room-bathroom-grin")
        time.sleep(2.4)
        trips.player_shot(r, a.slot, "room-bathroom-glass")
        r.check("the light comes back and it follows again", r.wait_line(mark, r"the reflection follows again", 12) is not None)
        go("bathroom", .7, 2.8)
        time.sleep(2.5)
        look("bathroom", "grab", (-.6, 1.8, 1.4), (1.4, .7, 3.0), 75)
    if "dealer" in only:
        mark = r.mark()
        trip(r, "bad on", wait=1.0)
        trip(r, "motel dealer in", wait=2.0)
        look("dealer", "room", (-.7, 1.8, .3), (1.05, .9, 3.6), 75)
        go("dealer", .95, 2.0)
        time.sleep(1.8)
        look("dealer", "offer", (.6, 1.65, 1.8), (1.0, 1.2, 3.8), 70)
        look("dealer", "goods", (1.0, 1.5, 2.8), (1.05, .74, 3.55), 70)
        use("/Bag")
        r.check("Benji's bag is taken", r.wait_line(mark, r"the player took Benji's bag", 6) is not None)
        r.check("the bag brings a wave", r.wait_line(mark, r"the wave comes from Benji's bag", 3) is not None)
        time.sleep(1.2)
        look("dealer", "eyes", (.8, 1.65, 2.3), (1.0, 1.6, 4.3), 55)
        trip(r, "bad off", wait=.5)
    if "birthday" in only:
        mark = r.mark()
        trip(r, "motel birthday in", wait=2.0)
        look("birthday", "room", (-.6, 1.8, .3), (1.4, 1.0, 3.8), 80)
        go("birthday", 1.3, 2.4)
        time.sleep(1.0)
        look("birthday", "cake", (1.0, 1.35, 2.8), (1.31, .9, 3.5), 60)
        look("birthday", "guests", (1.2, 1.6, 2.5), (1.4, 1.5, 4.4), 75)
        use("/Cake")
        r.check("the candles go out", r.wait_line(mark, r"blew out the candles; 5 guests move", 6) is not None)
        time.sleep(3.6)
        look("birthday", "behind", (1.3, 1.65, 2.9), (1.3, 1.5, 1.0), 85)
    errors = trips.errors_since(r, start)
    r.check("no trip errors in the log", not errors, errors[:3])
    trip(r, "finish", wait=1.0)
    return r.summary()


if __name__ == "__main__":
    raise SystemExit(main())
