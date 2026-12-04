"""
The finished motel cellar walked and looked at like a player: the player's own capsule walks standing from the motel
room through both breakthroughs, down the stair, through the passage to Mr. Vance's corner and back; the seams where the
false wall, the side walls, the slabs and the stair meet are covered by drawn parts; the annex's breakthrough frame lies
in one plane; the passage gives 2.15 m of headroom; the wall lamps, the dug-earth faces, the corner fillets, the arch's frame,
the back room's skirting and the TV's volume are as built; route shots at eye height, close-ups, and a brightened copy of
each cellar shot. Prints PASS/FAIL per check.

    python _wt-Based-secretd/tests/motel-cellar-walk.py --slot mptest3 --shots _drafts/based-motelroom/walk-r1
"""
import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
S1 = os.path.join(ROOT, "Workspace", "tools", "bridge", "s1.py")
sys.path.insert(0, os.path.join(ROOT, "Workspace", "tools", "bridge"))
from s1 import Game  # noqa: E402

SITE = "site=motelroom"
FALSE_FACE = 80.70
GAP_WEST, GAP_EAST, GAP_TOP = -69.893, -68.393, 3.0
WEST, EAST = -73.89, -67.893

# Seams as planes of sample points that drawn build parts must cover: (name, axis, at, (a0, b0, a1, b1), step, hole).
# The rect runs over the plane's two other axes in x, y, z order; hole is a rect in the same axes left open (a doorway).
SEAMS = [
    ("stair's south seam (slab to false wall)", "z", 80.722, (-73.87, .43, -69.91, .735), .04, None),
    ("stair's north seam (footing to slot wall)", "z", 81.61, (-73.87, .45, -69.91, .9), .04, None),
    ("annex's north wall in one plane", "z", FALSE_FACE + .006, (WEST + .01, .73, EAST - .01, 3.5), .1, (GAP_WEST, .7, GAP_EAST, GAP_TOP)),
]

# Eye-height shots along the route (eye, target).
ROUTE_SHOTS = [
    ("r01-room-to-backroom", (-71.0, 2.37, 82.8), (-74.2, 2.0, 83.16)),
    ("r02-backroom-to-room", (-77.0, 2.37, 83.16), (-73.9, 2.0, 83.16)),
    ("r03-backroom-corner-nw", (-76.5, 2.37, 83.0), (-80.70, 1.4, 86.62)),
    ("r04-room-to-annex-frame", (-69.15, 2.37, 84.3), (-69.15, 1.8, 80.9)),
    ("r05-annex-frame", (-71.6, 2.37, 78.3), (-68.9, 1.8, 80.95)),
    ("r06-annex-corner-nw", (-72.8, 2.37, 79.6), (-73.89, 1.6, 80.70)),
    ("r07-annex-corner-ne", (-69.0, 2.37, 79.6), (-67.89, 1.6, 80.70)),
    ("r08-annex-frame-head", (-69.1, 2.3, 79.3), (-69.1, 3.0, 80.9)),
    ("r09-stair-from-top", (-69.4, 2.37, 81.15), (-73.4, -.5, 81.15)),
    ("r10-stair-south-seam", (-71.5, .95, 81.3), (-72.0, .6, 80.73)),
    ("r11-landing-up-the-stair", (-73.45, -.05, 81.15), (-70.0, 1.5, 81.15)),
    ("r12-stair-lamp", (-72.6, -.3, 81.15), (-73.88, .4, 81.15)),
    ("r13-stairwell-from-cellar", (-73.0, -.75, 78.6), (-73.45, -1.0, 81.0)),
    ("r14-passage-from-annex", (-69.0, -.75, 78.6), (-69.0, -1.4, 81.2)),
    ("r15-annex-cellar-lamp", (-70.8, -.9, 77.2), (-68.3, -.55, 78.2)),
    ("r16-passage-from-room", (-69.6, -.75, 83.8), (-69.0, -1.4, 81.66)),
    ("r17-room-lamp", (-70.4, -.9, 82.4), (-73.86, -.8, 83.6)),
    ("r18-corner-overview", (-69.0, -.9, 82.4), (-71.6, -2.0, 85.8)),
    ("r19-annex-cellar-ceiling", (-71.2, -.9, 78.4), (-73.6, .42, 80.6)),
    ("r20-passage-header", (-69.0, -1.5, 80.4), (-69.0, -.1, 81.2)),
    ("r21-stair-south-wall", (-72.4, -.3, 81.3), (-73.3, .1, 80.72)),
    ("r22-stair-opening-from-annex-cellar", (-72.0, -.9, 79.2), (-73.3, -.2, 80.72)),
    # Down into the room under the annex: from the lower flight's head and from the upper flight through the header.
    ("r23-annex-cellar-from-lower-flight", (-72.6, -1.0, 80.2), (-68.4, -2.2, 77.5)),
    ("r24-annex-cellar-from-upper-flight", (-71.5, .9, 81.2), (-71.0, -2.4, 78.0)),
    ("r25-annex-cellar-from-landing", (-73.4, -.1, 81.1), (-70.0, -2.4, 77.6)),
    # Close-ups: where the triangle lay, a stair wall, the stair's top opening, both faces of the passage, the cellar's
    # ceiling, and the ceiling over the annex frame upstairs.
    ("c01-triangle-spot", (-72.9, -.1, 81.3), (-73.4, .1, 80.72)),
    ("c02-stair-wall", (-71.6, .2, 81.2), (-71.6, -.2, 81.61)),
    ("c03-stair-top-opening", (-73.3, -.35, 81.15), (-70.6, .9, 81.15)),
    ("c04-passage-annex-face", (-69.15, -1.0, 79.6), (-69.15, -1.3, 80.7)),
    ("c05-passage-room-face", (-69.15, -1.0, 82.8), (-69.15, -1.3, 81.66)),
    ("c06-cellar-ceiling", (-70.8, -1.2, 79.0), (-71.6, .42, 79.6)),
    ("c07-annex-corner-nw-low", (-73.3, 1.1, 80.2), (-73.89, .75, 80.70)),
    ("c08-annex-corner-ne-low", (-68.4, 1.1, 80.2), (-67.89, .75, 80.70)),
    ("c09-backroom-ceiling-skirting", (-77.0, 1.6, 83.16), (-80.4, .9, 85.6)),
]
# Cellar shots get a 2.2x brightened copy under _bright.
CELLAR_SHOTS = ("r09", "r1", "r2", "c01", "c02", "c03", "c04", "c05", "c06")


CELLAR_FLOOR = -2.4


class Run:
    def __init__(self, slot, shots):
        self.g = Game(slot)
        self.slot = slot
        self.shots = shots
        self.failed = 0

    def check(self, name, ok, detail=""):
        print("%s %s%s" % ("PASS" if ok else "FAIL", name, "" if ok else " | " + str(detail)[-500:].replace("\n", " ")), flush=True)
        if not ok:
            self.failed += 1
        return ok

    def mark(self):
        path = self.g.log_path()
        return path, (os.path.getsize(path) if path else 0)

    def since(self, mark):
        path, start = mark
        if not path:
            return ""
        with open(path, "rb") as f:
            f.seek(start)
            return f.read().decode("utf-8", "replace")

    def wait_line(self, mark, pattern, timeout=20):
        end = time.time() + timeout
        while time.time() < end:
            m = re.search(pattern, self.since(mark))
            if m:
                return m.group(0)
            time.sleep(.5)
        return None

    def console(self, command, until, wait_ms=30000):
        return self.g.run(command, until=until, max_wait_ms=wait_ms)

    def s1(self, *args):
        p = subprocess.run([sys.executable, S1, "--slot", self.slot, *map(str, args)], capture_output=True, text=True, encoding="utf-8", errors="replace")
        text = p.stdout
        start = text.find("{")
        return json.loads(text[start:]) if start >= 0 else {"error": (p.stdout + p.stderr)[-400:]}

    def parts(self):
        data = self.s1("find", "MapExpansions.Panel", "--kind", "renderer", "--active-only", "--rect", -75, 75, -67, 87, "-n", 500)
        return [(o.get("name", ""), o["bounds"]) for o in data.get("objects", []) if o.get("bounds")]

    def ceiling(self, x, y, z):
        data = self.s1("sight", "--eye", x, y, z, "--target", x, y + 3.0, z)
        if data.get("status") == "clear":
            return None, "clear"
        b = (data.get("blockers") or [{}])[0]
        return (y + b["distance"]) if "distance" in b else None, b.get("name", "?")

    def shot(self, name, eye, target, settle=8):
        if not self.shots:
            return
        os.makedirs(self.shots, exist_ok=True)
        p = subprocess.run([sys.executable, S1, "--slot", self.slot, "cam", "shot", "--eye", *map(str, eye), "--target", *map(str, target),
                            "--hud", "hide", "--sight", "off", "--settle", str(settle)], capture_output=True, text=True, encoding="utf-8", errors="replace")
        found = [json.loads('"%s"' % m) for m in re.findall(r'"path"\s*:\s*"((?:[^"\\]|\\.)+\.png)"', p.stdout)]
        if found and os.path.isfile(found[-1]):
            shutil.copyfile(found[-1], os.path.join(self.shots, name + ".png"))
            print("shot %s" % name, flush=True)
        else:
            print("shot %s FAILED: %s" % (name, (p.stdout + p.stderr)[-200:]), flush=True)


def covered(parts, axis, at, rect, step, hole, tol=.002):
    i = "xyz".index(axis)
    free = [k for k in range(3) if k != i]
    a0, b0, a1, b1 = rect
    na, nb = max(1, int(round((a1 - a0) / step))), max(1, int(round((b1 - b0) / step)))
    open_points, total = [], 0
    for u in range(na + 1):
        for v in range(nb + 1):
            p = [0.0, 0.0, 0.0]
            p[i] = at
            p[free[0]], p[free[1]] = a0 + (a1 - a0) * u / na, b0 + (b1 - b0) * v / nb
            if hole and hole[0] <= p[free[0]] <= hole[2] and hole[1] <= p[free[1]] <= hole[3]:
                continue
            total += 1
            if not any(all(b["min"][k] - tol <= p[k] <= b["max"][k] + tol for k in range(3)) for _, b in parts):
                open_points.append(p)
    return open_points, total


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--shots", default="")
    parser.add_argument("--no-shots", action="store_true")
    args = parser.parse_args()
    run = Run(args.slot, "" if args.no_shots else (os.path.abspath(args.shots) if args.shots else ""))
    start = run.mark()

    text = json.dumps(run.console("baseddiag %s phase cellar:complete" % SITE, "construction moved to|already|Exception|not"))
    run.check("enter cellar:complete", "construction moved to" in text or "already" in text, text)
    run.s1("time", "2100")
    time.sleep(4)

    # Seams and the frame's plane.
    parts = run.parts()
    run.check("build parts found", len(parts) > 40, len(parts))
    for name, axis, at, rect, step, hole in SEAMS:
        open_points, total = covered(parts, axis, at, rect, step, hole)
        run.check("seam closed: " + name, not open_points,
                  "%d of %d points open, first %s" % (len(open_points), total, ", ".join("(%.3f, %.3f, %.3f)" % tuple(p) for p in open_points[:4])))
    trims = {n.replace("MapExpansions.Panel.", ""): b for n, b in parts if "gap-trim-annex" in n}
    faces = {k: round(b["max"][2], 3) for k, b in trims.items()}
    run.check("annex frame's trims in the false wall's plane", len(faces) == 3 and all(abs(v - FALSE_FACE) < .004 for v in faces.values()), faces)
    run.check("no return strip over the frame", not any("false-wall-return" in n for n, _ in parts), [n for n, _ in parts if "return" in n])
    # The false wall reaches 2 cm into both side walls, so its corners need no bead.
    walls = {n.replace("MapExpansions.Panel.", ""): b for n, b in parts if n.endswith(("Panel.false-wall", "Panel.false-wall-east"))}
    reach = (walls["false-wall"]["min"][0], walls["false-wall-east"]["max"][0]) if len(walls) == 2 else None
    run.check("false wall reaches into both side walls", reach is not None and reach[0] <= WEST - .015 and reach[1] >= EAST + .015, reach or list(walls))
    run.check("no corner beads", not any("false-wall-corner" in n for n, _ in parts), [n for n, _ in parts if "corner" in n])
    # The back room: the motel room's ceiling tiles and a skirting along its papered walls.
    back = run.s1("find", "MapExpansions.Panel.skirting", "--kind", "renderer", "--active-only", "--rect", -82, 80, -73, 88, "-n", 20)
    skirting = sorted(o.get("name", "").replace("MapExpansions.Panel.", "") for o in back.get("objects", []))
    run.check("back room skirting", len(skirting) == 5, skirting or back)
    # The lower flight's opening under the annex's slab is framed in timber.
    frame = run.s1("find", "MapExpansions.Panel.timber-", "--kind", "renderer", "--active-only", "--rect", -75, 80, -72, 81.7, "-n", 10)
    looks = {o.get("name", "").replace("MapExpansions.Panel.", ""): o.get("material", "") for o in frame.get("objects", [])}
    # Header and post on the landing's side, corner post and side beam on the annex cellar's side.
    run.check("lower flight's opening framed in timber",
              {"timber-lower-head", "timber-lower-post", "timber-lower-corner", "timber-lower-side"} <= set(looks) and all("cellar_timber" in m for m in looks.values()),
              looks or frame)

    # Headroom through the passage: from the cellar's floor to the first collider overhead, at the frame's front, middle
    # and back.
    for z in (80.78, 81.2, 81.6):
        top, what = run.ceiling(-69.0, -2.0, z)
        room = None if top is None else top + 2.4
        run.check("passage headroom at z %.2f >= 2.15 m" % z, room is not None and room >= 2.15, "%s m under %s" % (room, what))

    # The player's capsule walks the route standing, both ways.
    for direction in ("", " back"):
        mark = run.mark()
        run.console("baseddiag %s pwalk motelcellar%s" % (SITE, direction), r"pwalk|Exception")
        # The walk's last line: "PASS 16/16 legs" or "FAIL n/16 legs: <where and what>"; each leg logs its own "PASS leg n".
        line = run.wait_line(mark, r"baseddiag pwalk motelcellar%s: (PASS|FAIL) \d+/\d+ legs[^\r\n]*" % direction, 150)
        legs = re.findall(r"baseddiag pwalk motelcellar%s: (PASS leg \d+)" % direction, run.since(mark))
        run.check("walk standing%s" % (direction or " forth"), bool(line) and ": PASS " in line, line or run.since(mark)[-600:])
        print("info %d legs passed%s" % (len(legs), "" if not line else ": " + line[-160:]), flush=True)
        if line and "CROUCHED" in run.since(mark):
            run.check("never crouched on the walk%s" % direction, False, "a leg passed crouched")

    log = run.since(start) + run.since((run.g.log_path(), 0))
    lamps = re.search(r"Motel cellar lights built: (\d+) lamps, (\d+) as wall lamps", log)
    run.check("five wall lamps", lamps is not None and lamps.group(1) == lamps.group(2) == "5", lamps.group(0) if lamps else "no lamp line")
    # The cage sits on a short bracket at the wall: no cable or rod, and the whole lamp at most 30 cm tall.
    mounted = set(re.findall(r"Motel cellar lamp ([\w-]+): cage on its bracket, no cable", log))
    sizes = {i: float(h) for i, h in re.findall(r"Motel cellar lamp ([\w-]+) on the wall at [^\r\n]*?, \([\d.-]+, ([\d.]+), [\d.-]+\) m, bulb", log)}
    tallest = max(sizes.values(), default=0)
    run.check("each wall lamp sits on a bracket without a rod", mounted == {"annex", "room", "stair", "passage-room", "passage-annex"} and 0 < tallest <= .3,
              "bracket %s, heights %s" % (sorted(mounted), {k: round(v, 2) for k, v in sorted(sizes.items())}))
    # Nothing may hang in the air a player walks through: the passage's core and the shaft over the stair's treads
    # (in half-metre steps along the upper flight, from 25 cm over the higher tread up to under the stair top's door head).
    air = [("passage", (-69.3, -2.2, 80.45), (-68.7, -.45, 81.9))]
    top_x, top_y, low_x, low_y = -69.893, .5, -73.01, -1.7
    tread = lambda x: low_y + (x - low_x) * (top_y - low_y) / (top_x - low_x)
    x = top_x
    while x - .5 >= low_x:
        air.append(("stair x %.1f" % x, (x - .5, tread(x) + .25, 80.85), (x, 2.2, 81.48)))
        x -= .5
    air.append(("landing", (-73.8, -1.45, 80.85), (-73.1, .3, 81.48)))
    # The room under the annex, 0.3 m off its walls, from a hand over its floor to just under the slab; a strut of the
    # copied unit hung there at the lawn's height.
    air.append(("annex cellar", (-73.5, -1.9, 76.4), (-68.6, .40, 80.35)))
    intruders = {}
    for name, lo, hi in air:
        out = run.console("baseddiag %s tris %.2f %.2f %.2f %.2f %.2f %.2f" % ((SITE,) + lo + hi), r"renderers draw inside|Exception", wait_ms=20000)
        text = out if isinstance(out, str) else json.dumps(out)
        for path, what in re.findall(r"baseddiag tris: FAIL ([^\[\r\n]+?) \[\w+\]: ([^\r\n\"]+)", text):
            path = path.strip()
            # Wall lamps sit on their wall (their size has its own check); the lower flight's timber side frames the
            # opening under the annex's slab.
            if path.startswith("Based_MotelCellarLights/") or (name == "annex cellar" and ".Panel.timber-" in path):
                print("info allowed in the air: %s | %s: %s" % (path, name, what.strip()), flush=True)
                continue
            intruders.setdefault(path, []).append("%s: %s" % (name, what.strip()))
    for path, where in intruders.items():
        print("info in the air: %s | %s" % (path, "; ".join(where)), flush=True)
    run.check("nothing hangs in the passage, over the stair or in the annex cellar", not intruders, sorted(intruders))

    # The annex's door opens: it is bound in the cellar's states as well, and its leaf swings.
    run.console("baseddiag door motel open", r"baseddiag: motel annex door|Exception|usage")
    time.sleep(2.0)
    out = run.console("baseddiag door motel state", r"baseddiag: motel annex door|Exception|usage")
    text = out if isinstance(out, str) else json.dumps(out)
    angle = re.findall(r"motel annex door open; leaf at [^;]+, angle (-?\d+)", text)
    run.check("annex door bound in the cellar state", "Motel annex door bound" in run.since((run.g.log_path(), 0)), "no bound line")
    run.check("annex door opens", bool(angle) and abs(int(angle[-1])) >= 45, text[-300:])
    run.console("baseddiag door motel close", r"baseddiag: motel annex door|Exception|usage")

    # Placing furniture in the cellar is checked by motel-cellar-build.py.
    run.s1("cam", "release")

    # The cellar's ambient fades in with the camera's height over the stair: none in the annex (standing or crouching),
    # all of it at the cellar's eye height, no step bigger than a third on the way.
    shares = []
    for y in [2.2 - .2 * i for i in range(16)] + [-1.3]:
        out = run.console("baseddiag %s cellarlight -72.0 %.2f 81.17" % (SITE, y), r"cellarlight|Exception")
        m = re.findall(r"cellarlight \([^)]*\) share ([\d.]+)", out if isinstance(out, str) else json.dumps(out))
        shares.append(float(m[-1]) if m else None)
    ok = None not in shares and shares[0] == 0 and shares[1] == 0 and shares[-1] == 1 \
        and all(b >= a for a, b in zip(shares, shares[1:])) and max(b - a for a, b in zip(shares, shares[1:])) <= .34
    run.check("cellar light fades in over the stair without a jump", ok, shares)
    dug = re.findall(r"Motel cellar: (\d+) concrete faces dressed as dug earth, (\d+) of them as trodden floor", log)
    run.check("cellar concrete dressed as dug earth", bool(dug) and int(dug[-1][0]) >= 25 and int(dug[-1][1]) >= 3, dug[-1:] or "no dug-earth line")
    fillets = re.findall(r"Motel cellar liner: (\d+)/(\d+) corner fillets", log)
    run.check("annex cellar corner fillets", bool(fillets) and fillets[-1][0] == fillets[-1][1] != "0", fillets[-1:] or "no fillet line")
    ceiling_tiles = "no loaded material 'ceiling'" not in log
    run.check("back room ceiling material found", ceiling_tiles, "MapExpansions found no material 'ceiling'")
    run.check("back room ceiling tiles matte", "Motel back room: ceiling tiles made matte" in log, "no matte line")
    owned = re.findall(r"Motel cellar: (\d+) renderers switched from the world's light probes to the cellar's ambient \((\d+) in the cellar, ([a-z ]+)\)", log)
    # The full switch is the largest line; a check run before this one in the same game leaves later small sweeps first.
    full = max(owned, key=lambda o: int(o[0])) if owned else None
    run.check("cellar renderers take the cellar's ambient", full is not None and int(full[0]) >= 20 and full[2] == "fixed underground light",
              owned[:3] or "no ambient line")
    sharp = re.findall(r"Motel cellar: (\S+) textures filtered anisotropically \((\d+) maps, quality setting (\w+)\)", log)
    run.check("cellar textures filtered anisotropically", any(n.startswith("cellar_earth") for n, _, _ in sharp), sharp[:4] or "no filter line")
    print("info anisotropic quality setting: %s" % (sharp[0][2] if sharp else "unknown"), flush=True)
    if sharp and sharp[0][2] == "Disable":
        run.check("anisotropic filtering on while in the cellar", "anisotropic filtering on for the cellar's textures" in log, "no filtering line")
    run.check("camera dithers in the cellar", "camera dithering on while the camera is inside" in log or "player camera dithers already" in log,
              "no dithering line")
    skirting = re.search(r"Motel annex: false wall's skirting matched to the side wall's board \('([^']+)', top at ([\d.]+), (\d) board", log)
    run.check("false wall skirting matches the side wall's", skirting is not None and skirting.group(3) == "2", skirting.group(0) if skirting else "no skirting line")
    foot = re.search(r"Motel annex: near the west wall's foot: [^\r\n]*", log)
    print("info %s" % (foot.group(0)[:400] if foot else "no west wall foot line"), flush=True)
    frame = re.search(r"arch frame at [^,]+, [^,]+, [^,]+\), bounds \((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\) to \((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\)", log)
    if run.check("arch frame placed", frame is not None, "no arch frame line"):
        x0, y0, z0, x1, y1, z1 = map(float, frame.groups())
        # The clay collars reach up to 0.37 m past the arch's sides (0.2 m on the east, against the annex's east wall), lie
        # proud of the annex's face and spread over the room's face; the frame stands on the cellar floor, its rocks sunk a few cm into it.
        run.check("arch frame sits in the arch", -70.0 <= x0 <= -69.55 and -68.45 <= x1 <= -68.15 and 80.45 <= z0 <= 80.72 and 81.55 <= z1 <= 82.3
                  and abs(y0 + 2.4) < .08 and y1 <= .25, frame.group(0))
    tv = re.findall(r"TV hiss playing \([^)]*volume ([\d.]+), (\w+) from", log)
    run.check("TV hiss quiet and fading with distance", bool(tv) and float(tv[-1][0]) <= .04 and tv[-1][1] == "logarithmic", tv[-1:] or "no TV line")

    # What hangs under the room's ceiling in front of the annex frame, where a white dot showed (listed, not judged).
    near = run.s1("find", "--kind", "both", "--active-only", "--rect", -70.6, 80.6, -67.9, 82.2, "-n", 200)
    high = sorted({o.get("name", "?") for o in near.get("objects", []) if o.get("bounds") and o["bounds"]["min"][1] > 2.9})
    print("info objects under the room's ceiling by the annex frame: %s" % (high or near.get("error", "none")), flush=True)

    if run.shots:
        for name, eye, target in ROUTE_SHOTS:
            run.shot(name, eye, target)
        subprocess.run([sys.executable, S1, "--slot", run.slot, "cam", "release"], capture_output=True, text=True)
        try:
            from PIL import Image, ImageEnhance
            bright = os.path.join(run.shots, "_bright")
            os.makedirs(bright, exist_ok=True)
            made = 0
            for name, _, _ in ROUTE_SHOTS:
                path = os.path.join(run.shots, name + ".png")
                if name.startswith(CELLAR_SHOTS) and os.path.isfile(path):
                    ImageEnhance.Brightness(Image.open(path).convert("RGB")).enhance(2.2).save(os.path.join(bright, name + ".png"))
                    made += 1
            print("info %d brightened cellar shots in %s" % (made, bright), flush=True)
        except Exception as e:
            print("warn brightened copies failed: %s" % e, flush=True)

    scan = subprocess.run([sys.executable, os.path.join(ROOT, "Workspace", "tools", "checks", "logscan.py"), "scan", "--slot", run.slot, "--since", str(start[1])],
                          capture_output=True, text=True, encoding="utf-8", errors="replace")
    print(scan.stdout[-1500:], flush=True)
    run.check("logscan", scan.returncode == 0, scan.stdout[-400:] + scan.stderr[-200:])
    print("motel-cellar-walk: %d failed" % run.failed, flush=True)
    return 1 if run.failed else 0


if __name__ == "__main__":
    sys.exit(main())
