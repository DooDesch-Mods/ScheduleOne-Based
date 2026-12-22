"""
In-game check of the flashlights that fail down at Mr. Vance's (Based Content/MotelRoom/VanceLamp): the phone's lamp flickers,
goes out, comes back by itself and fails again, comes back on up the stairs and in the sewer, stays off when the player
switched it off, and the flashlight item loses its light and gets it back. With TightBeam in the slot its cone has to follow.
Drives a running test slot over the ScheduleMCP bridge and reads the Based log. Every check prints PASS or FAIL.

Needs a Debug build of Based and MapExpansions and a loaded test save.

    python _wt-Based-x/Tests/vance-lamp.py [--slot mptest] [--only phone,off,sewer,item]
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
ALL = ["phone", "off", "sewer", "item"]
# The middle of the body stands about 1.1 m over the floor.
ROOM, CELLAR = (-71.0, 1.85, 77.0), (-72.2, -1.3, 84.4)
TUNNEL, SEWER = (-55.2, -6.4, 90.45), (-44.5, -7.9, 91.8)
TROUBLE = r"Vance lamp: .*(could not|did not switch|holds no light)|Exception"


def lamp(r, what="status"):
    """Runs `trip lamp <what>` and returns its line as a dictionary."""
    mark = r.mark()
    r.cmd(SITE + "trip lamp " + what, wait=.05)
    line = r.wait_line(mark, r"trip lamp down=", 6) or ""
    found = dict(re.findall(r"(\w+)=(\S+)", line))
    for key in ("level", "light"):
        found[key] = float(found.get(key, "-9"))
    return found


def go(r, slot, name, at, down):
    x, y, z = at
    s1(slot, "tp", "--yaw", "180", "--", str(x), str(y), str(z))
    end = time.time() + 6
    now = {}
    while time.time() < end:
        now = lamp(r)
        if now.get("down") == str(down):
            break
        time.sleep(.3)
    r.check("%s: the place counts as %s" % (name, "down there" if down else "outside"), now.get("down") == str(down), now)


def rest(r):
    """The lamp up here, burning full."""
    end = time.time() + 6
    now = lamp(r)
    while time.time() < end and now["level"] < 1:
        time.sleep(.3)
        now = lamp(r)
    return now


def switch(r, on):
    if lamp(r).get("phone") != ("on" if on else "off"):
        lamp(r, "toggle")


def sample(r, seconds, stop=None):
    row, end = [], time.time() + seconds
    while time.time() < end:
        row.append(lamp(r))
        if stop and stop(row[-1]):
            break
    return row


def beam_follows(r, name, full, row):
    """With TightBeam the cone has to dim along with the lamp."""
    if row[0].get("beam", "none") == "none":
        r.note(name + ": no TightBeam in this slot")
        return
    was = float(full["beam"].split("/")[1])
    lows = [float(s["beam"].split("/")[1]) / was for s in row if s["phone"] == "on"]
    r.check(name + ": TightBeam's cone dips too", min(lows) < .6, (was, min(lows)))


def phone(r, slot):
    go(r, slot, "phone", ROOM, False)
    switch(r, True)
    full = rest(r)
    r.check("phone: up here it burns full", full["level"] == 1 and full["light"] > 0, full)
    mark = r.mark()
    go(r, slot, "phone", CELLAR, True)
    row = sample(r, 18, lambda s: s["phone"] == "off")
    r.check("phone: it starts to flicker", r.wait_line(mark, r"Vance lamp: the flashlight starts to flicker", 1) is not None)
    lit = [s["level"] for s in row if s["phone"] == "on"]
    r.check("phone: it dips and swells", min(lit) < .5 and len({round(v, 1) for v in lit}) > 4, sorted({round(v, 1) for v in lit}))
    r.check("phone: the light itself follows", min(s["light"] for s in row) < full["light"] * .6, (full["light"], min(s["light"] for s in row)))
    beam_follows(r, "phone", full, row)
    r.check("phone: it goes out by its own switch", row[-1]["phone"] == "off" and row[-1]["owed"] == "True", row[-1])
    mark = r.mark()
    back = r.wait_line(mark, r"comes back by itself for a moment", 21)
    r.check("phone: it comes back by itself", back is not None and lamp(r)["phone"] == "on")
    row = sample(r, 15, lambda s: s["phone"] == "off")
    r.check("phone: and dies again", row[-1]["phone"] == "off", row[-1])
    mark = r.mark()
    lamp(r, "toggle")
    r.check("phone: switching it on answers", r.wait_line(mark, r"switched on down there, it (burns for now|does not catch)", 3) is not None)
    row = sample(r, 16, lambda s: s["phone"] == "off")
    r.check("phone: it does not hold", row[-1]["phone"] == "off", row[-1])
    mark = r.mark()
    go(r, slot, "phone up", ROOM, False)
    r.check("phone: upstairs it comes back on", r.wait_line(mark, r"the flashlight comes back on", 3) is not None)
    now = rest(r)
    r.check("phone: and burns as before", now["phone"] == "on" and now["level"] == 1 and abs(now["light"] - full["light"]) < .01, (full, now))
    if now.get("beam", "none") != "none":
        time.sleep(.5)
        now = lamp(r)
        r.check("phone: TightBeam's cone is its own again", now["beam"].endswith("/free") and now["beam"].split("/")[1] == full["beam"].split("/")[1], (full["beam"], now["beam"]))


def off(r, slot):
    go(r, slot, "off", ROOM, False)
    switch(r, True)
    go(r, slot, "off", CELLAR, True)
    switch(r, False)
    time.sleep(2)
    row = sample(r, 20, lambda s: s["phone"] == "on")
    r.check("off: what the player switched off stays off down there", all(s["phone"] == "off" for s in row), row[-1])
    go(r, slot, "off up", ROOM, False)
    time.sleep(2)
    r.check("off: and upstairs", lamp(r)["phone"] == "off")


def sewer(r, slot):
    r.cmd(SITE + "tunnel set 3", wait=2.0)
    go(r, slot, "sewer", ROOM, False)
    switch(r, True)
    go(r, slot, "sewer: his tunnel", TUNNEL, True)
    lamp(r, "out")
    row = sample(r, 6, lambda s: s["phone"] == "off")
    r.check("sewer: it goes out in his tunnel", row[-1]["phone"] == "off", row[-1])
    go(r, slot, "sewer: past the hole", SEWER, False)
    now = rest(r)
    r.check("sewer: out there it burns again", now["phone"] == "on" and now["level"] == 1, now)
    time.sleep(9)
    now = lamp(r)
    r.check("sewer: and keeps burning", now["phone"] == "on" and now["level"] == 1, now)


def item(r, slot):
    go(r, slot, "item", ROOM, False)
    switch(r, False)
    r.cmd("clearinventory", wait=.6)
    r.cmd("give flashlight 1", wait=.8)
    r.cmd(SITE + "tunnel hold flashlight", wait=1.0)
    full = rest(r)
    r.check("item: it is in hand and burns", full["item"] == "held" and full["light"] > 0, full)
    go(r, slot, "item", CELLAR, True)
    row = sample(r, 18, lambda s: s["mood"] == "Dark")
    r.check("item: it goes dark", row[-1]["mood"] == "Dark" and row[-1]["light"] < .02, row[-1])
    r.check("item: the phone's lamp stays out of it", all(s["phone"] == "off" for s in row))
    go(r, slot, "item up", ROOM, False)
    now = rest(r)
    r.check("item: upstairs it burns as before", abs(now["light"] - full["light"]) < .01, (full, now))
    r.cmd("clearinventory", wait=.6)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--only", default=",".join(ALL))
    a = ap.parse_args()
    want = [w.strip() for w in a.only.split(",") if w.strip()]
    unknown = [w for w in want if w not in ALL]
    if unknown:
        ap.error("unknown part(s): " + ", ".join(unknown))
    r = Run(a.slot)
    start = r.mark()
    r.cmd("setowned motelroom", wait=.6)
    r.cmd(SITE + "trip reset", wait=1.0)
    r.cmd(SITE + "phase cellar:complete", wait=3.0)
    for name, part in (("phone", phone), ("off", off), ("sewer", sewer), ("item", item)):
        if name in want:
            part(r, a.slot)
    switch(r, False)
    trouble = [l for l in r.lines(start) if re.search(TROUBLE, l)]
    r.check("no errors in the log", not trouble, trouble[:4])
    return r.summary()


if __name__ == "__main__":
    sys.exit(main())
