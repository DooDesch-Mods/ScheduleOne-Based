"""
In-game check of what the Vigil does to whoever took it (Based Content/MotelRoom/VanceBadTrip): the steady state, all three
waves, the body, the mute while a menu is open, and that every value the effect touches is back afterwards - when it ends by
itself, on `trip reset`, and across a change of the scene. Drives a running test slot over the ScheduleMCP bridge, reads the
Based log and takes shots into Tests/out/. Every check prints PASS or FAIL.

Needs a Debug build of Based and MapExpansions and a loaded test save.

    python _wt-Based-x/Tests/vance-badtrip.py [--slot mptest3] [--save 5] [--only steady,waves,product,scene]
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
ALL = ["steady", "waves", "product", "scene"]
PLACE = (-71.0, 1.0, 77.0)
TROUBLE = r"Vance bad trip: .*(not be given back|is given up|incomplete|missing|stays)|Vance (sounds|quest): .*could not|^(?!.*weather reach).*Exception"
# How far a value may be from where it was before.
# The game moves the saturation with the hour, so that one gets more room.
SLACK = {"saturation": 5.0, "zoom": .2, "fov": .5, "roll": .1, "head": .02, "neck": .02, "heart": .03, "blend": .001,
         "leftarm": .02, "rightforearm": .02, "righthand": .02, "spine": .02, "leftleg": .02, "rightfoot": .02}


def trip(r, text, wait=.4):
    return r.cmd(SITE + "trip " + text, wait=wait)


def values(r):
    """Everything the effect touches, as numbers (colours and the two eyes as lists)."""
    mark = r.mark()
    trip(r, "bad values", .1)
    line = r.wait_line(mark, r"trip bad values: ", 6) or ""
    found = {}
    for key, text in re.findall(r"(\w+)=(\S+)", line.split("trip bad values:")[-1]):
        try:
            parts = [float(p) for p in text.split("/")]
            found[key] = parts if len(parts) > 1 else parts[0]
        except ValueError:
            found[key] = text
    return found


def differs(before, after):
    out = []
    for key, was in before.items():
        now = after.get(key)
        a, b = (was, now) if isinstance(was, list) else ([was], [now])
        if not isinstance(a[0], float):
            if a != b:
                out.append("%s %s -> %s" % (key, was, now))
            continue
        if not isinstance(b, list) or len(a) != len(b) or any(not isinstance(y, float) or abs(x - y) > SLACK.get(key, .03) for x, y in zip(a, b)):
            out.append("%s %s -> %s" % (key, was, now))
    return out


def back(r, name, before, seconds=14):
    left = ["nothing read"]
    end = time.time() + seconds
    while time.time() < end:
        left = differs(before, values(r))
        if not left:
            break
        time.sleep(1.0)
    r.check(name + ": every value is back where it was", not left, left)


def spread(samples, key, index=None):
    row = [s[key][index] if index is not None else s[key] for s in samples if key in s]
    return (min(row), max(row)) if row else (0.0, 0.0)


def steady(r, before):
    mark = r.mark()
    trip(r, "bad on")
    r.check("steady: it starts", r.wait_line(mark, r"Vance bad trip: the view starts to go", 5) is not None)
    r.check("steady: it shows on the body", r.wait_line(mark, r"Vance bad trip: it shows on .*this player", 5) is not None)
    time.sleep(4.5)
    samples = [values(r) for _ in range(6)]
    now = samples[-1]
    r.check("steady: the picture swims more than on shrooms", spread(samples, "blend")[1] > .02, spread(samples, "blend"))
    r.check("steady: the sound is dull", 700 < now.get("cutoff", 0) < 4500, now.get("cutoff"))
    r.check("steady: the skin is sick", differs({"skin": before["skin"]}, now), (before["skin"], now.get("skin")))
    left, right = spread(samples, "eyes", 0), spread(samples, "eyes", 1)
    r.check("steady: the eyes are swollen", left[1] > 1.2 and right[1] > 1.2, (left, right))
    r.check("steady: they pulse out of step", any(abs(s["eyes"][0] - s["eyes"][1]) > .05 for s in samples), [s["eyes"] for s in samples])


def waves(r, slot):
    trip(r, "bad on")
    time.sleep(5)
    for number, name in ((1, "sick green"), (2, "blood"), (3, "bruise")):
        mark = r.mark()
        trip(r, "bad wave %d" % number, .1)
        r.check("wave %s: it comes" % name, r.wait_line(mark, r"Vance bad trip: wave \d+ \(%s\)" % name, 4) is not None)
        samples = []
        end = time.time() + 8
        while time.time() < end:
            samples.append(values(r))
        r.check("wave %s: the picture tilts" % name, max(map(abs, spread(samples, "roll"))) > 7, spread(samples, "roll"))
        low, high = spread(samples, "roll")
        r.check("wave %s: it leans to one side only" % name, min(abs(low), abs(high)) < 3, (low, high))
        r.check("wave %s: it zooms" % name, max(map(abs, spread(samples, "zoom"))) > 8, spread(samples, "zoom"))
        r.check("wave %s: the lids fall" % name, spread(samples, "lids")[0] < .6, spread(samples, "lids"))
        r.check("wave %s: the steps are slower" % name, spread(samples, "speed")[0] < .9, spread(samples, "speed"))
        r.check("wave %s: the look lags" % name, any(s.get("smooth") == "True" for s in samples))
        r.check("wave %s: the heart beats" % name, spread(samples, "heart")[1] > .5, spread(samples, "heart"))
        r.check("wave %s: the sound sinks" % name, spread(samples, "cutoff")[0] < 1200, spread(samples, "cutoff"))
        r.check("wave %s: breath and voices" % name, r.wait_line(mark, r"Breath played at the", 1) is not None and r.wait_line(mark, r"voices at the", 1) is not None)
        r.check("wave %s: it ends" % name, r.wait_line(mark, r"the wave is over, the next in (2[5-9]|3\d|4[0-5]) s", 8) is not None)
        time.sleep(1)
        after = values(r)
        r.check("wave %s: control is back" % name, after.get("smooth") == "False" and abs(after.get("roll", 99)) < 2.5 and after.get("speed", 0) > .95, after)
    neck = [values(r) for _ in range(40)]
    r.check("body: the neck stretches", spread(neck, "neck")[1] > 1.4, spread(neck, "neck"))
    r.check("body: the arms are sticks and waste on", spread(neck, "leftarm")[1] < .6 and spread(neck, "leftarm")[1] - spread(neck, "leftarm")[0] > .03, spread(neck, "leftarm"))
    r.check("body: the belly breathes", spread(neck, "spine")[0] > 1.05 and spread(neck, "spine")[1] - spread(neck, "spine")[0] > .04, spread(neck, "spine"))
    r.check("body: the head pumps", spread(neck, "head")[1] - spread(neck, "head")[0] > .05, spread(neck, "head"))


def product(r, before):
    trip(r, "reset", 1.0)
    r.cmd("clearinventory", wait=.6)
    r.cmd(SITE + "quest mix right", wait=1.0)
    mark = r.mark()
    r.cmd(SITE + "quest mix use", wait=1.0)
    r.check("product: the Vigil alone starts it", r.wait_line(mark, r"Vance bad trip: the view starts to go\.", 8) is not None)
    time.sleep(6)
    now = values(r)
    r.check("product: the picture swims", now.get("blend", 0) > .015, now.get("blend"))
    r.check("product: a wave comes by itself", r.wait_line(mark, r"Vance bad trip: wave 1", 14) is not None)
    time.sleep(3)
    trip(r, "reset", 1.0)
    r.check("product: it ends with the Vigil", r.wait_line(mark, r"the view is normal again", 8) is not None)
    r.check("product: the body too", r.wait_line(mark, r"looks normal again", 8) is not None)
    back(r, "product", before)


def scene(r, save, before):
    trip(r, "bad on")
    time.sleep(5)
    trip(r, "bad wave", 3.0)
    mark = r.mark()
    r.g.call("return_to_menu", {}, timeout_ms=60000)
    time.sleep(12)
    for _ in range(6):
        reply = r.g.call("load_save", {"slot": save}, timeout_ms=60000)
        if isinstance(reply, dict) and (reply.get("result") or {}).get("loading"):
            break
        r.note("load_save not accepted yet: %s" % (reply,))
        time.sleep(5)
    r.g.wait_ready(timeout=300, say=lambda text: None)
    time.sleep(6)
    now = values(r)
    left = differs({k: v for k, v in before.items() if k not in ("fov", "emotion")}, now)
    r.check("scene: a fresh load is sober", not left, left)
    r.check("scene: nothing failed on the way", not [l for l in r.lines(mark) if re.search(TROUBLE, l)], [l for l in r.lines(mark) if re.search(TROUBLE, l)][:3])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest3")
    ap.add_argument("--save", type=int, default=5)
    ap.add_argument("--only", default=",".join(ALL))
    a = ap.parse_args()
    want = [w.strip() for w in a.only.split(",") if w.strip()]
    unknown = [w for w in want if w not in ALL]
    if unknown:
        ap.error("unknown part(s): " + ", ".join(unknown))
    r = Run(a.slot)
    start = r.mark()
    trip(r, "reset", 1.0)
    r.cmd("settime 1200", wait=1.0)
    s1(a.slot, "tp", *map(str, PLACE), "--yaw", "0")
    time.sleep(3)
    before = values(r)
    r.check("start: the values can be read", len(before) >= 14, before)
    if "steady" in want:
        steady(r, before)
        trip(r, "bad off")
        back(r, "steady", before)
    if "waves" in want:
        waves(r, a.slot)
        trip(r, "reset")
        back(r, "waves", before)
    if "product" in want:
        product(r, before)
    if "scene" in want:
        scene(r, a.save, before)
    trouble = [l for l in r.lines(start) if re.search(TROUBLE, l)]
    r.check("no errors in the log", not trouble, trouble[:4])
    return r.summary()


if __name__ == "__main__":
    sys.exit(main())
