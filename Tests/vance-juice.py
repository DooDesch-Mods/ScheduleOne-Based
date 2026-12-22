"""
In-game check of the hits in Mr. Vance's story (Based Content/MotelRoom/VanceJuice, VanceJuiceMoments, VanceBreach): every
particle and clip they ask the game for exists, each moment moves the camera or plays something and is gone again after it,
the last bricks stand, are struck and fall once, and nothing stays muted or tilted. Drives a running test slot over the
ScheduleMCP bridge and reads the Based log. Every check prints PASS or FAIL.

Needs a Debug build of Based and MapExpansions and a loaded test save.

    python _wt-Based-x/Tests/vance-juice.py [--slot mptest] [--only sources,moments,bricks,breach] [--shots]
"""
import argparse
import importlib.util
import os
import re
import shutil
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("sewer_hall", os.path.join(_here, "sewer-hall.py"))
_hall = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_hall)
Run, s1 = _hall.Run, _hall.s1

SITE = "baseddiag site=motelroom "
ALL = ["sources", "moments", "bricks", "breach"]
PLACE = (-71.0, 1.0, 77.0)
MOMENTS = ["nail", "lastnail", "bucket", "letters", "trash", "tooth", "lick", "spit", "scrape", "snap", "swallow", "hit", "in", "land",
           "wake", "rent", "seen", "risen", "toppled", "swallowed", "step", "caught", "dig", "strike", "down", "find"]
# The longest a moment may still move the camera.
SETTLED = 7.0
TROUBLE = r"Vance (juice|breach): .*(failed|could not|no particles|did not record)|Vance trip: .*no clip|Exception"


def juice(r, text, wait=.1):
    mark = r.mark()
    r.cmd(SITE + "trip juice " + text, wait=wait)
    return r.wait_line(mark, r"juice", 6) or ""


def status(r):
    mark = r.mark()
    r.cmd(SITE + "trip juice status", wait=.05)
    line = r.wait_line(mark, r"juice: peak ", 6) or ""
    turn = [float(n) for n in re.findall(r"-?\d+\.\d+", (re.search(r"turn \(([^)]*)\)", line) or [None, ""])[1])]

    def number(pattern):
        found = re.search(pattern, line)
        return float(found.group(1)) if found else 0.0
    return {"line": line, "turn": max(map(abs, turn), default=0.0), "peak": number(r"peak ([\d.]+)"), "zoom": abs(number(r"zoom (-?[\d.]+)")), "tremor": number(r"tremor ([\d.]+)"),
            "pushes": number(r"pushes (\d+)"), "hush": "hush on" in line, "listener": number(r"listener ([\d.]+)"),
            "bursts": number(r"(\d+) burst"), "sounds": number(r"(\d+) sound"), "chips": number(r"(\d+) chip\(s\)")}


def picture(slot, name, *cam):
    res = s1(slot, *(cam or ("shot",)))
    path = res.get("path") or res.get("raw", "").strip().split("\n")[-1].strip()
    if os.path.isfile(path):
        shutil.copyfile(path, os.path.join(_here, "out", name + ".png"))
    else:
        print("  no picture " + name + ": " + str(res)[:200])


def calm(s):
    return s["turn"] < .3 and s["zoom"] < .4 and s["tremor"] < .02 and s["pushes"] == 0 and not s["hush"]


def sources(r):
    mark = r.mark()
    r.cmd(SITE + "trip juice sources", wait=.5)
    line = r.wait_line(mark, r"juice sources:", 8) or ""
    r.check("sources: every particle and clip is there", "missing none" in line, line[-300:])


def moments(r, slot, shots):
    for name in MOMENTS:
        before = status(r)
        if not calm(before):
            time.sleep(3)
            before = status(r)
        r.cmd(SITE + "trip juice " + name, wait=.02)
        if shots:
            time.sleep(.15)
            picture(slot, "juice-" + name)
        peak, last = 0.0, before
        end = time.time() + SETTLED
        while time.time() < end:
            last = status(r)
            peak = max(peak, last["peak"])
            # Some moments pause before their sound, so a quiet view alone is not the end.
            if peak > .3 and calm(last) and (last["sounds"] > before["sounds"] or name == "scrape"):
                break
        moved = peak > .3
        heard = last["sounds"] > before["sounds"]
        r.check("%s: it is felt and heard" % name, moved and (heard or name == "scrape"),
                "peak %.2f, sounds +%d, bursts +%d, chips +%d" % (peak, last["sounds"] - before["sounds"], last["bursts"] - before["bursts"], last["chips"] - before["chips"]))
        r.check("%s: the view is quiet again" % name, calm(last), last["line"][-260:])
    s = status(r)
    # LocalLobby sets the listener to 0 while the window has no focus, so 0 without a hush is the test rig, not the mod.
    r.check("moments: the sound is back at full", not s["hush"] and (s["listener"] > .99 or s["listener"] == 0), s["listener"])


def bricks(r, slot):
    """The last wall blow by blow: every brick keeps its map, with one picture from the tunnel per stage."""
    r.cmd("setowned motelroom", wait=.6)
    r.cmd(SITE + "phase cellar:complete", wait=3.0)
    r.cmd(SITE + "tunnel set 3", wait=3.0)
    juice(r, "breach again", .5)
    s1(slot, "tp", "--yaw", "90", "--", "-60.0", "-5.0", "88.0")
    time.sleep(3)
    front = ("cam", "shot", "--eye", "-55.9", "-6.1", "90.2", "--target", "-53.4", "-6.75", "90.5", "--sight", "off", "--fov", "65", "--hud", "hide")
    floor = ("cam", "shot", "--eye", "-54.0", "-5.9", "90.45", "--target", "-52.4", "-7.5", "90.45", "--sight", "off", "--fov", "75", "--hud", "hide")
    low = ("cam", "shot", "--eye", "-50.9", "-6.9", "89.6", "--target", "-52.6", "-7.45", "90.5", "--sight", "off", "--fov", "60", "--hud", "hide")
    for step, what in ((0, "stands"), (1, "blow-1"), (2, "blow-2"), (3, "blow-3"), (4, "fallen")):
        if step:
            juice(r, "breach " + ("hit" if step < 4 else "fall"), .2)
            if step == 4:
                picture(slot, "bricks-falling", *floor)
            time.sleep(2.2)
        mark = r.mark()
        juice(r, "breach look", .3)
        said = r.wait_line(mark, r"Bricks with their map \d+", 4) or "no answer"
        found = re.search(r"Bricks with their map (\d+), without (\d+)", said)
        r.check("bricks: %s, all with their map" % what, found and int(found.group(1)) > 100 and found.group(2) == "0", said[-160:])
        if step < 4:
            picture(slot, "bricks-" + what, *front)
        else:
            picture(slot, "bricks-fallen", *floor)
            picture(slot, "bricks-fallen-low", *low)
    s1(slot, "cam", "release")


def breach(r, slot, shots):
    r.cmd("setowned motelroom", wait=.6)
    r.cmd(SITE + "phase cellar:complete", wait=3.0)
    r.cmd(SITE + "tunnel set 3", wait=3.0)
    juice(r, "breach again", .5)
    s1(slot, "tp", "--yaw", "90", "--", "-60.0", "-5.0", "88.0")
    mark = r.mark()
    r.check("breach: the bricks stand in the hole", r.wait_line(mark, r"Vance breach: the last bricks stand in the hole \(\d+\)", 8) is not None
            or "stands with" in juice(r, "status"))
    time.sleep(1)
    if shots:
        picture(slot, "breach-before", "cam", "shot", "--eye", "-56.4", "-5.9", "90.3", "--target", "-53.6", "-6.6", "90.45", "--sight", "off", "--fov", "70", "--hud", "hide")
        s1(slot, "cam", "release")
    mark = r.mark()
    s1(slot, "tp", "--yaw", "90", "--", "-56.6", "-6.0", "89.9")
    r.check("breach: coming near strikes it", r.wait_line(mark, r"the bricks are struck \(the player came near\)", 6) is not None)
    r.check("breach: it falls", r.wait_line(mark, r"the wall is down", 5) is not None)
    if shots:
        picture(slot, "breach-fall")
    r.check("breach: the host records it", r.wait_line(mark, r"wall fell for", 5) is not None or "recorded True" in juice(r, "status"))
    time.sleep(1)
    mark = r.mark()
    s1(slot, "tp", "--yaw", "90", "--", "-60.0", "-5.0", "88.0")
    time.sleep(3)
    r.check("breach: it stays open", "open" in juice(r, "status") and not [l for l in r.lines(mark) if "bricks stand" in l])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--only", default=",".join(ALL))
    ap.add_argument("--shots", action="store_true")
    a = ap.parse_args()
    want = [w.strip() for w in a.only.split(",") if w.strip()]
    unknown = [w for w in want if w not in ALL]
    if unknown:
        ap.error("unknown part(s): " + ", ".join(unknown))
    r = Run(a.slot)
    start = r.mark()
    r.cmd(SITE + "trip reset", wait=1.0)
    r.cmd("settime 1200", wait=1.0)
    s1(a.slot, "tp", *map(str, PLACE), "--yaw", "0")
    time.sleep(3)
    if "sources" in want:
        sources(r)
        time.sleep(4)
    if "moments" in want:
        moments(r, a.slot, a.shots)
    if "bricks" in want:
        bricks(r, a.slot)
    if "breach" in want:
        breach(r, a.slot, a.shots)
    trouble = [l for l in r.lines(start) if re.search(TROUBLE, l)]
    r.check("no errors in the log", not trouble, trouble[:4])
    return r.summary()


if __name__ == "__main__":
    sys.exit(main())
