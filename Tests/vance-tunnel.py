"""
In-game check of Mr. Vance's tunnel (Based Content/MotelRoom/MotelTunnel): his demand once he was told the rent is
paid, the bucket by his bed taking the held stack, each stage starting when the bucket holds enough and standing after
the night, the hole in the cellar's east wall, the gallery's floor down to the sewer, Donna's text after the gallery,
the breakthrough into the sewer's west arm, and the scraping at night. Drives a running test slot over the ScheduleMCP
bridge, reads the Based and MapExpansions log lines and takes camera shots into tests/out/ for a person to look at.

Needs a Debug build of Based with the Secret D "tunnel" group in its bundle, and a fresh test save 5. The run makes the
player own the Motel Room, jumps the cellar to complete, pays the back rent and sets Vance's story to "told".

    python _wt-Based-x/Tests/vance-tunnel.py [--slot mptest] [--until hole|gallery|breach]
"""
import argparse
import importlib.util
import json
import os
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("sewer_hall", os.path.join(_here, "sewer-hall.py"))
_hall = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_hall)
Run, s1, errors_since_sewer = _hall.Run, _hall.s1, _hall.errors_since
OUT = os.path.join(_here, "out")

SITE = "site=motelroom"
STAGES = ["hole", "gallery", "breach"]
FLOOR = -2.4
# Points on the tunnel's floor: the hole's mouth, the end of V1, the stair's foot and the landing before the end wall.
MOUTH = (-67.95, 84.0)
ALCOVE = (-67.0, 84.0)
FOOT = (-55.6, 90.45)
LANDING = (-54.3, 90.45)
SEWER_FLOOR = -7.5


def shot(r, slot, name, eye, target, fov=75):
    import shutil
    res = s1(slot, "cam", "shot", "--eye", *map(str, eye), "--target", *map(str, target), "--sight", "off", "--fov", str(fov), "--hud", "hide")
    path = res.get("path")
    if not path or not os.path.isfile(path):
        r.note("shot %s failed: %s" % (name, res))
        return None
    os.makedirs(OUT, exist_ok=True)
    dest = os.path.join(OUT, "tunnel-" + name + ".png")
    shutil.copyfile(path, dest)
    r.note("shot: " + dest)
    return dest


def ground(slot, x, z, from_y):
    res = s1(slot, "ground", str(x), str(z), "--from-y", str(from_y))
    for key in ("y", "height", "groundY", "ground"):
        v = res.get(key) if isinstance(res, dict) else None
        if isinstance(v, (int, float)):
            return float(v), res
        if isinstance(v, dict) and isinstance(v.get("y"), (int, float)):
            return float(v["y"]), res
    return None, res


def sight(slot, eye, target):
    res = s1(slot, "sight", "--eye", *map(str, eye), "--target", *map(str, target))
    return (res.get("result") or res.get("state") or res.get("verdict") or json.dumps(res)[:160]), res


def errors_since(r, mark):
    return [l for l in r.lines(mark) if ("[Based]" in l or "[MapExpansions]" in l) and any(w in l for w in ("error", "Error", "fail", "Exception"))
            and any(w in l for w in ("tunnel", "Tunnel", "Vance", "cellar", "bucket", "motel"))]


def advance(r, mark_text):
    mark = r.mark()
    r.cmd("baseddiag %s advance" % SITE, wait=2.0)
    line = r.wait_line(mark, r"Mr\. Vance's tunnel: stage \d stands", 25)
    time.sleep(3.0)
    return line, mark


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--until", default="breach", choices=STAGES)
    a = ap.parse_args()
    r = Run(a.slot)
    last = STAGES.index(a.until)

    start = r.mark()
    r.cmd("setowned motelroom", wait=1.0)
    r.cmd("baseddiag %s phase cellar:complete" % SITE, wait=3.0)
    r.check("the finished cellar stands", r.wait_line(start, r"Motel cellar liner built", 30) is not None)
    r.set_cash(5000)
    # Donna takes the back rent only while the cellar's story waits for it (step 1, "talked").
    r.cmd("baseddiag %s secret story donna.motel-cellar 1" % SITE, wait=1.0)
    mark = r.mark()
    r.cmd("baseddiag %s buy rights donna.motel-vance-rent" % SITE, wait=2.0)
    rent = r.wait_line(mark, r"buy rights for donna\.motel-vance-rent: \w+", 6)
    r.check("the back rent is paid", rent is not None and "accepted" in rent, rent)
    r.cmd("baseddiag %s secret story donna.motel-cellar 3" % SITE, wait=1.5)

    # His demand: the talk is rebuilt with the hole's line once he was told.
    mark = r.mark()
    r.cmd("settime 1300", wait=0.5)
    s1(a.slot, "tp", "-72.2", str(FLOOR + 1.1), "84.9")
    line = r.wait_line(start, r"Mr\. Vance's talk follows story step 3 and his tunnel \(Hear that\?", 10)
    r.check("Vance asks for three things for the hole", line is not None, line)

    # The bucket by his bed takes product only: a held cuke stays in the hand.
    mark = r.mark()
    r.cmd("give cuke 5", wait=1.0)
    r.cmd("baseddiag %s tunnel hold cuke" % SITE, wait=0.8)
    s1(a.slot, "tp", "-72.6", str(FLOOR + 1.1), "85.2")
    res = r.g.call("interact", {"query": "Based_VanceBucket"}, timeout_ms=8000)
    r.note("interact: %s" % json.dumps(res.get("result") or res)[:200])
    refused = r.wait_line(mark, r"Mr\. Vance's bucket: cuke is not product; nothing taken", 6)
    r.check("the bucket refuses a cuke", refused is not None, refused or r.lines(mark, "bucket:")[-2:])

    # Held product goes in, only as much as he asks for; a loose piece counts 1.
    mark = r.mark()
    r.cmd("give ogkush 5", wait=1.0)
    r.cmd("baseddiag %s tunnel hold ogkush" % SITE, wait=0.8)
    res = r.g.call("interact", {"query": "Based_VanceBucket"}, timeout_ms=8000)
    r.note("interact: %s" % json.dumps(res.get("result") or res)[:200])
    taken = r.wait_line(mark, r"Mr\. Vance's bucket: 3x ogkush \(3 units\) taken from the hand \(0 -> 3 of 3\)", 6)
    r.check("the bucket takes 3 of the 5 held OG Kush", taken is not None, taken or r.lines(mark, "bucket:")[-2:])
    counted = r.wait_line(mark, r"Mr\. Vance's bucket: 3x ogkush \(3 units\) from the host counted; the bucket holds 3 in all", 6)
    r.check("the host counts 3 in the bucket", counted is not None, counted)
    r.check("a full bucket alone does not start him: he wants a night's company", r.wait_line(mark, r"tunnel waits: the bucket is full but nobody sat with him", 4) is not None)
    # The talk of the first night.
    r.cmd("baseddiag %s story mark Talk1" % SITE, wait=1.0)
    started = r.wait_line(mark, r"Mr\. Vance's tunnel stage vance\.tunnel-1 starts", 6)
    r.check("the hole starts tonight", started is not None, started)
    mark = r.mark()
    r.cmd("baseddiag %s tunnel" % SITE, wait=0.8)
    r.check("he digs tonight and asks for nothing more", r.wait_line(mark, r"tunnel: finished 0/3, digging True, .*nothing asked", 4) is not None,
            r.lines(mark, "tunnel:")[-1:])
    mark = r.mark()
    r.cmd("baseddiag %s roomone" % SITE, wait=0.8)
    r.check("the journal ticks the bucket off and says to sleep", r.wait_line(mark, r"vance journal: .*\b4:done 5:open 6:-", 4) is not None,
            r.lines(mark, "vance journal")[-1:])
    # The scraping at night.
    mark = r.mark()
    r.cmd("settime 2200", wait=3.0)
    scrape = r.wait_line(mark, r"Mr\. Vance's digging: \d scrape sound", 8)
    r.check("he scrapes at night while he digs", scrape is not None and "no scrape" not in scrape, scrape)

    stand, mark = advance(r, "hole")
    r.check("hole: stage 1 stands after the night", stand is not None and "stage 1" in stand, stand)
    built = r.wait_line(mark, r"Mr\. Vance's tunnel built for stage 1: \d+ renderers, \d+ colliders", 10)
    r.check("hole: the alcove model is built", built is not None, built)
    holed = r.wait_line(start, r"Mr\. Vance's hole opened in \d+ shell mesh", 10)
    r.check("hole: the room shell opens its east wall", holed is not None, holed)
    cut = r.lines(start, "lie in Mr. Vance's hole")
    r.note("shell triangles: " + " | ".join(l.strip()[-90:] for l in cut[-3:]))
    r.cmd("settime 1300", wait=1.0)
    y, raw = ground(a.slot, MOUTH[0], MOUTH[1], FLOOR + 1.2)
    r.check("hole: the floor runs on through the mouth at the cellar's height", y is not None and abs(y - FLOOR) < .08, y if y is not None else raw)
    y, raw = ground(a.slot, ALCOVE[0], ALCOVE[1], FLOOR + 1.2)
    r.check("hole: the alcove has a floor", y is not None and abs(y - FLOOR) < .12, y if y is not None else raw)
    view, raw = sight(a.slot, (-70.5, FLOOR + 1.5, 84.0), (-67.2, FLOOR + 1.0, 84.0))
    r.check("hole: the way into the alcove is open", "clear" in str(view).lower(), view)
    shot(r, a.slot, "hole-cellar", (-71.6, FLOOR + 1.55, 84.6), (-68.2, FLOOR + .9, 84.0))
    shot(r, a.slot, "hole-inside", (-68.5, FLOOR + 1.6, 84.0), (-66.6, FLOOR + .7, 84.0), fov=70)
    bad = errors_since(r, start)
    r.check("hole: no tunnel errors in the log", not bad, bad[:3])
    if last < 1:
        sys.exit(r.summary())

    mark = r.mark()
    r.cmd("baseddiag %s tunnel offer 8" % SITE, wait=1.0)
    r.check("gallery: eight more start the gallery", r.wait_line(mark, r"tunnel stage vance\.tunnel-2 starts", 6) is not None)
    stand, mark = advance(r, "gallery")
    r.check("gallery: stage 2 stands after the night", stand is not None and "stage 2" in stand, stand)
    built = r.wait_line(mark, r"Mr\. Vance's tunnel built for stage 2: \d+ renderers, \d+ colliders, 5 bulbs", 10)
    r.check("gallery: the gallery with its five bulbs is built", built is not None, built)
    donna = r.wait_line(mark, r"crack in the asphalt after the gallery texted by", 10)
    r.check("gallery: Donna texts about the crack the morning after", donna is not None, donna)
    r.cmd("settime 1300", wait=1.0)
    heights = []
    for x, z in (ALCOVE, (-64.5, 84.6), (-61.5, 86.3), (-59.0, 88.6), (-57.2, 89.9), FOOT, LANDING):
        y, raw = ground(a.slot, x, z, 0.0 if x < -66 else -1.0)
        heights.append((x, z, y))
    r.note("gallery floor: " + ", ".join("(%.1f, %.1f) %s" % (x, z, "none" if y is None else "%.2f" % y) for x, z, y in heights))
    ys = [y for _, _, y in heights if y is not None]
    r.check("gallery: the floor goes down all the way, never up", len(ys) == len(heights) and all(b <= a_ + .02 for a_, b in zip(ys, ys[1:])), ys)
    r.check("gallery: the landing lies at the sewer's floor", heights[-1][2] is not None and abs(heights[-1][2] - SEWER_FLOOR) < .1, heights[-1][2])
    view, raw = sight(a.slot, (LANDING[0], SEWER_FLOOR + 1.5, LANDING[1]), (-52.5, SEWER_FLOOR + 1.5, LANDING[1]))
    r.check("gallery: the end wall still stands", "clear" not in str(view).lower(), view)
    shot(r, a.slot, "gallery-down", (-67.0, FLOOR + 1.6, 84.0), (-62.0, FLOOR - 1.2, 85.6), fov=75)
    shot(r, a.slot, "gallery-mid", (-61.0, -3.6, 86.7), (-57.0, -6.2, 89.6), fov=75)
    shot(r, a.slot, "gallery-up", (-56.2, SEWER_FLOOR + 1.6, 90.3), (-61.0, -4.2, 86.8), fov=75)
    shot(r, a.slot, "gallery-end", (-55.6, SEWER_FLOOR + 1.6, 90.45), (-53.6, SEWER_FLOOR + 1.0, 90.45), fov=70)
    bad = errors_since(r, mark)
    r.check("gallery: no tunnel errors in the log", not bad, bad[:3])
    if last < 2:
        sys.exit(r.summary())

    mark = r.mark()
    r.cmd("baseddiag %s tunnel offer 15" % SITE, wait=1.0)
    r.check("breach: first he wants his toenails cut", r.wait_line(mark, r"tunnel waits: the bucket is full but his toenails are not cut", 4) is not None)
    r.cmd("baseddiag %s story mark Nails" % SITE, wait=1.0)
    r.check("breach: fifteen more start the breakthrough", r.wait_line(mark, r"tunnel stage vance\.tunnel-3 starts", 6) is not None)
    stand, mark = advance(r, "breach")
    r.check("breach: stage 3 stands after the night", stand is not None and "stage 3" in stand, stand)
    r.cmd("settime 1300", wait=1.0)
    # The last bricks stand until somebody comes near.
    mark = r.mark()
    s1(a.slot, "tp", "-54.9", str(SEWER_FLOOR + 1.1), str(LANDING[1]))
    r.check("breach: the last bricks fall for the player who comes", r.wait_line(mark, r"Vance breach: the wall is down", 12) is not None, r.lines(mark, "breach")[-3:])
    time.sleep(2.0)
    view, raw = sight(a.slot, (LANDING[0], SEWER_FLOOR + 1.2, LANDING[1]), (-52.6, SEWER_FLOOR + 1.2, LANDING[1]))
    r.check("breach: the way into the sewer is open", "clear" in str(view).lower(), view)
    view, raw = sight(a.slot, (-54.3, SEWER_FLOOR + 1.2, 92.6), (-52.6, SEWER_FLOOR + 1.2, 92.6))
    r.check("breach: the end wall still blocks beside the hole", "clear" not in str(view).lower(), view)
    view, raw = sight(a.slot, (-54.3, SEWER_FLOOR + 2.6, 90.45), (-52.6, SEWER_FLOOR + 2.6, 90.45))
    r.check("breach: the end wall still blocks over the hole", "clear" not in str(view).lower(), view)
    mark2 = r.mark()
    r.cmd("baseddiag %s tunnel" % SITE, wait=0.8)
    r.check("breach: all three stages finished, nothing more asked", r.wait_line(mark2, r"tunnel: finished 3/3, digging False, .*nothing asked", 4) is not None,
            r.lines(mark2, "tunnel:")[-1:])
    # Standing, both ways through the hole: a sight line does not show whether the player's own capsule fits.
    for way, back in (("into the sewer", ""), ("back into the tunnel", " back")):
        mark3 = r.mark()
        r.cmd("baseddiag pwalk breach%s" % back, wait=1.0)
        done = r.wait_line(mark3, r"baseddiag pwalk breach%s: (PASS|FAIL) " % back, 20)
        r.check("breach: the player walks %s standing" % way, done is not None and ": PASS " in done, done or r.lines(mark3, "pwalk")[-2:])
    shot(r, a.slot, "breach-sewer", (-50.5, SEWER_FLOOR + 1.6, 90.2), (-53.6, SEWER_FLOOR + .9, 90.45), fov=75)
    shot(r, a.slot, "breach-tunnel", (-55.8, SEWER_FLOOR + 1.6, 90.45), (-51.0, SEWER_FLOOR + 1.0, 90.6), fov=75)
    bad = errors_since(r, mark)
    r.check("breach: no tunnel errors in the log", not bad, bad[:3])
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
