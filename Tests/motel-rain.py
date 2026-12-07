"""
In-game check: the motel annex's and back room's roofs are written into the game's rain mask (MapExpansions
World/RainMask.cs, Based#156) and rain keeps falling outside.

Drives a running test slot over the ScheduleMCP bridge (Workspace/tools/bridge/s1.py). Needs Debug builds of
MapExpansions (`mxcover mask`) and Based (`baseddiag phase`). Leaves heavy rain on and annex and back room complete.
Prints one PASS or FAIL line per check and exits 0 only when all pass.

Checks:
- the write and the read-back: one "written" line with raised texels and a "read back ...: match" line per state
- the mask at points: annex and back room raised to their roofs, the game's CPU copy agrees; the vanilla room and the
  lawn outside read the same with the state roofs out of the mask (`mxcover mask off`) and in it
- the view from the vanilla room through each breakthrough, with the state roofs out of the mask and in it: shots, with
  the opening drawn in; the motion inside the opening is printed only, since the held camera shifts between captures
- the rain outside: moving rain pixels in the air in front of the buildings, seen from the lawn
- shots: the views into the annex and the back room and the view from outside are kept

    python Tests/motel-rain.py --slot mptest3 [--shots DIR] [--no-enter]
"""
import argparse
import math
import os
import re
import shutil
import sys
import time


def _bridge():
    folder = os.path.dirname(os.path.abspath(__file__))
    for _ in range(6):
        candidate = os.path.join(folder, "Workspace", "tools", "bridge")
        if os.path.isfile(os.path.join(candidate, "s1.py")):
            return candidate
        folder = os.path.dirname(folder)
    raise SystemExit("[motel-rain] Workspace/tools/bridge/s1.py not found above " + os.path.dirname(os.path.abspath(__file__)))


sys.path.insert(0, _bridge())
from s1 import Game  # noqa: E402

try:
    from PIL import Image, ImageChops, ImageDraw
except ImportError:  # the motion checks need Pillow; they report FAIL with the reason
    Image = None

STATES = ("based_motel_annex", "based_motel_backroom")
ANNEX = (-71.0, 78.5)        # inside the annex, under its roof
BACKROOM = (-77.5, 84.0)     # inside the back room, under its roof
ROOM = (-71.0, 84.5)         # the vanilla motel room, baked roof
LAWN = (-79.0, 76.0)         # open lawn south of the back room, west of the annex
ROOF_MIN = 2.5               # both roofs are above 3.3 m
PLAYER_SPOT = "-72.8 0.75 86.1"   # the player waits in the room's north-west corner, out of both views
FOV = 60.0

# The breakthroughs, as seen from the room: the annex's in the room's south wall (z 81.66), the back room's in its west
# wall (x -74.23); each a rectangle of world corners, the eye a few metres back in the room.
ANNEX_EYE, ANNEX_TARGET = (-69.143, 1.4, 85.8), (-69.143, 1.2, 77.0)
ANNEX_GAP = [(-69.893, 0.73, 81.66), (-68.393, 0.73, 81.66), (-68.393, 3.0, 81.66), (-69.893, 3.0, 81.66)]
BACK_EYE, BACK_TARGET = (-69.5, 1.4, 83.16), (-79.0, 1.2, 83.16)
BACK_GAP = [(-74.23, 0.73, 82.16), (-74.23, 0.73, 84.16), (-74.23, 2.95, 84.16), (-74.23, 2.95, 82.16)]
# The back room's west window, behind which rain keeps falling.
BACK_WINDOW = [(-81.09, 1.63, 83.33), (-81.09, 1.63, 84.99), (-81.09, 2.72, 84.99), (-81.09, 2.72, 83.33)]
# Shrinks of the opening, so its side walls and their openings stay out of the region.
SHRINK_X, SHRINK_Y = 0.5, 0.8
# From the lawn south-west of both buildings, looking at the annex's end and the back room.
OUT_EYE, OUT_TARGET = (-83.0, 1.7, 72.0), (-74.0, 2.2, 80.0)

MOVING = 40       # changed pixels from falling rain in a region, at the least




class Run:
    def __init__(self, slot, shots):
        for stream in (sys.stdout, sys.stderr):
            stream.reconfigure(encoding="utf-8", errors="replace")
        self.g = Game(slot)
        self.shots = shots
        self.results = []

    def check(self, name, ok, detail=""):
        verdict = "PASS" if ok else "FAIL"
        self.results.append((name, verdict, detail))
        print("%s %s%s" % (verdict, name, (": " + str(detail)) if detail != "" else ""), flush=True)
        return ok

    def summary(self):
        failed = [r for r in self.results if r[1] != "PASS"]
        print("%s motel-rain: %d checks, %d failed" % ("FAIL" if failed else "PASS", len(self.results), len(failed)), flush=True)
        return 1 if failed else 0

    def mark(self):
        path = self.g.log_path()
        return (path, os.path.getsize(path) if path else 0)

    def lines(self, mark):
        path, offset = mark
        now = self.g.log_path()
        if now != path:
            offset = 0
        if not now:
            print("INFO no game log to read the command's answer from", flush=True)
            return []
        with open(now, "rb") as handle:
            handle.seek(offset)
            return handle.read().decode("utf-8", errors="replace").splitlines()

    def cmd(self, command, wait=0.6):
        mark = self.mark()
        self.g.call("run_console_command", {"command": command, "capture": False})
        time.sleep(wait + 0.4)
        return self.lines(mark)

    def mask(self, x, z):
        """The mask's height and the game's CPU height at x, z from `mxcover mask x z`."""
        line = next((l for l in self.cmd("mxcover mask %s %s" % (x, z), wait=0.4) if "rain mask: x " in l), "")
        m = re.search(r"R [0-9.\-]+ \(([0-9.\-]+) m\).*game CPU copy ([0-9.\-]+) m", line)
        if not m:
            print("INFO mxcover mask %s %s answered: %s" % (x, z, line or "nothing"), flush=True)
            return None, None, line
        return float(m.group(1)), float(m.group(2)), line

    def shot(self, name, eye, target, keep=False):
        args = {"eye": list(eye), "target": list(target), "fov": FOV, "hideHud": True, "settleFrames": 20, "sight": "check"}
        if keep:
            args["keep"] = True
        try:
            result = self.g.call("camera_shot", args, timeout_ms=15000)
        except Exception as e:  # noqa: BLE001 - a missing picture is reported by its check
            print("INFO shot %s failed: %s" % (name, e), flush=True)
            return None
        path = (result.get("result") or {}).get("path") if isinstance(result, dict) else None
        if not path or not os.path.isfile(path):
            print("INFO shot %s: the game returned no file (%s)" % (name, result), flush=True)
            return None
        if self.shots:
            dest = os.path.join(self.shots, name)
            shutil.copyfile(path, dest)
            path = dest
        print("INFO shot %s: %s" % (name, path), flush=True)
        return path

    def release(self):
        try:
            self.g.call("camera_release", {}, timeout_ms=8000)
        except Exception as e:  # noqa: BLE001
            print("INFO camera release failed: %s" % e, flush=True)

    def motion(self, label, eye, target):
        """Three shots of the same view a moment apart, as greyscale frames, and their paths; None when one is missing."""
        paths = []
        for frame in "abc":
            paths.append(self.shot("rain-%s-%s.png" % (label, frame), eye, target, keep=True))
            time.sleep(0.3)
        self.release()
        if not all(paths) or Image is None:
            print("INFO motion %s: shots %s; Pillow %s" % (label, paths, "missing" if Image is None else "present"), flush=True)
            return None, ", ".join(str(p) for p in paths)
        return [Image.open(p).convert("L") for p in paths], ", ".join(paths)


def project(eye, target, point, size):
    """Pixel of a world point in a shot from eye to target with the vertical field of view FOV (Unity: left-handed,
    y up); None when the point lies behind the camera."""
    sub = lambda a, b: (a[0] - b[0], a[1] - b[1], a[2] - b[2])  # noqa: E731
    dot = lambda a, b: a[0] * b[0] + a[1] * b[1] + a[2] * b[2]  # noqa: E731
    cross = lambda a, b: (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])  # noqa: E731

    def norm(v):
        n = math.sqrt(dot(v, v))
        return (v[0] / n, v[1] / n, v[2] / n)

    f = norm(sub(target, eye))
    r = norm(cross((0.0, 1.0, 0.0), f))
    u = cross(f, r)
    d = sub(point, eye)
    depth = dot(d, f)
    if depth <= 0:
        return None
    w, h = size
    scale = (h / 2.0) / math.tan(math.radians(FOV) / 2.0)
    return (w / 2.0 + dot(d, r) / depth * scale, h / 2.0 - dot(d, u) / depth * scale)


def box(eye, target, corners, size, shrink_x=1.0, shrink_y=1.0):
    """The pixel rectangle of the projected corners, shrunk about its centre."""
    pts = [project(eye, target, c, size) for c in corners]
    if any(p is None for p in pts):
        return None
    x0, x1 = min(p[0] for p in pts), max(p[0] for p in pts)
    y0, y1 = min(p[1] for p in pts), max(p[1] for p in pts)
    cx, cy, hw, hh = (x0 + x1) / 2, (y0 + y1) / 2, (x1 - x0) / 2 * shrink_x, (y1 - y0) / 2 * shrink_y
    w, h = size
    return (max(0, int(cx - hw)), max(0, int(cy - hh)), min(w, int(cx + hw)), min(h, int(cy + hh)))


def moving(frames, region, holes=()):
    """Pixels in region, outside the holes, whose brightness changed by more than 10 between consecutive frames,
    summed. The scene stands still, so what moves there is rain."""
    if frames is None or region is None:
        return None
    total = 0
    for a, b in zip(frames, frames[1:]):
        diff = ImageChops.difference(a, b).point(lambda v: 255 if v > 10 else 0)
        for hole in holes:
            if hole:
                diff.paste(0, hole)
        total += sum(1 for v in diff.crop(region).getdata() if v)
    return total


def outline(path, regions):
    """A copy of the shot with the measured regions drawn in, beside the shot."""
    if not path or Image is None:
        return
    img = Image.open(path).convert("RGB")
    draw = ImageDraw.Draw(img)
    for region, colour in regions:
        if region:
            draw.rectangle(region, outline=colour, width=3)
    out = path[:-4] + "-regions.png"
    img.save(out)
    print("INFO regions drawn: %s" % out, flush=True)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest3")
    ap.add_argument("--shots", default="")
    ap.add_argument("--no-enter", dest="enter", action="store_false", default=True)
    args = ap.parse_args()
    if args.shots:
        os.makedirs(args.shots, exist_ok=True)
    run = Run(args.slot, args.shots)

    run.cmd("mxtp " + PLAYER_SPOT, wait=2.0)
    if args.enter:
        # A stage already reached answers with its "phase:" line instead of a move.
        for label, phase in (("annex", "complete"), ("back room", "backroom:complete")):
            log = run.cmd("baseddiag site=motelroom phase " + phase, wait=6.0)
            stage = [l for l in log if "construction moved to complete" in l or "baseddiag: phase:" in l]
            refused = [l for l in log if l not in stage and re.search(r"baseddiag: .*(not|no |unknown)|Exception", l)]
            run.check("%s complete" % label, bool(stage) and not refused,
                      (refused or stage or ["no stage line"])[-1].split("] ", 1)[-1])
    run.cmd("setweather heavyrain", wait=1.0)
    run.cmd("settime 1200", wait=1.0)
    time.sleep(3.0)

    # The writes and their read-backs, from the whole log of this session; the last line of each state counts.
    path = run.g.log_path()
    text = open(path, "rb").read().decode("utf-8", errors="replace").splitlines() if path else []
    for state in STATES:
        writes = [l for l in text if re.search(r"rain mask: '%s' world state \S+ written" % state, l)]
        raised = re.search(r"(\d+) raised to the roofs", writes[-1]) if writes else None
        run.check("%s: write logged with raised texels" % state, bool(raised) and int(raised.group(1)) > 0,
                  writes[-1].split("] ", 1)[-1] if writes else "no write line")
        reads = [l for l in text if re.search(r"rain mask: '%s' world state \S+ read back" % state, l)]
        run.check("%s: read-back matches" % state, bool(reads) and reads[-1].rstrip().endswith("match"),
                  reads[-1].split("] ", 1)[-1] if reads else "no read-back line")

    for label, (x, z) in (("annex", ANNEX), ("back room", BACKROOM)):
        h, cpu, line = run.mask(x, z)
        run.check("%s texel raised to the roof" % label, h is not None and h >= ROOF_MIN, line.split("] ", 1)[-1])
        run.check("%s: game CPU copy agrees" % label, cpu is not None and cpu >= ROOF_MIN, "CPU %s m" % cpu)
    on_points = {label: run.mask(*p) for label, p in (("room", ROOM), ("lawn", LAWN))}

    # The rain through each breakthrough: baked mask only, then with the state roofs.
    run.cmd("mxcover mask off", wait=1.5)
    off_points = {label: run.mask(*p) for label, p in (("room", ROOM), ("lawn", LAWN))}
    off_annex, files_off_annex = run.motion("annex-off", ANNEX_EYE, ANNEX_TARGET)
    off_back, files_off_back = run.motion("back-off", BACK_EYE, BACK_TARGET)
    run.cmd("mxcover mask on", wait=1.5)
    on_annex, files_on_annex = run.motion("annex-on", ANNEX_EYE, ANNEX_TARGET)
    on_back, files_on_back = run.motion("back-on", BACK_EYE, BACK_TARGET)
    out, files_out = run.motion("outside", OUT_EYE, OUT_TARGET)

    for label in ("room", "lawn"):
        a, b = on_points[label][0], off_points[label][0]
        run.check("%s texel the same with and without the state roofs" % label,
                  a is not None and b is not None and abs(a - b) < (0.3 if label == "room" else 0.01), "%s m with, %s m without" % (a, b))

    size = on_annex[0].size if on_annex else (off_annex[0].size if off_annex else (1920, 1080))
    annex_region = box(ANNEX_EYE, ANNEX_TARGET, ANNEX_GAP, size, SHRINK_X, SHRINK_Y)
    back_region = box(BACK_EYE, BACK_TARGET, BACK_GAP, size, SHRINK_X, SHRINK_Y)
    window = box(BACK_EYE, BACK_TARGET, BACK_WINDOW, size, 1.3, 1.3)
    print("INFO regions in %s: annex opening %s, back room opening %s, its west window %s" % (size, annex_region, back_region, window), flush=True)
    outline(files_on_annex.split(", ")[0] if files_on_annex else None, [(annex_region, (0, 255, 0))])
    outline(files_on_back.split(", ")[0] if files_on_back else None, [(back_region, (0, 255, 0)), (window, (255, 0, 0))])

    for label, off, on, region, holes, files in (
            ("annex", off_annex, on_annex, annex_region, (), (files_off_annex, files_on_annex)),
            ("back room", off_back, on_back, back_region, (window,), (files_off_back, files_on_back))):
        # Seen from the room, the held camera shifts by a few pixels between captures, and the room's walls and racks
        # change more pixels than rain would; the motion inside the openings is reported, the shots are the evidence.
        m_off, m_on = moving(off, region, holes), moving(on, region, holes)
        print("INFO moving pixels in the %s opening (camera shift included): %s with the baked mask, %s with the roofs" % (label, m_off, m_on), flush=True)
        run.check("shots into the %s with and without the state roofs taken" % label, off is not None and on is not None,
                  "%s / %s" % (files[0], files[1]))

    w, h = size
    air = (0, 0, w, h // 5)
    m_out = moving(out, air)
    run.check("roofs written: rain still falls outside", m_out is not None and m_out >= MOVING, "%s px in the air above the lawn (%s)" % (m_out, files_out))
    return run.summary()


if __name__ == "__main__":
    sys.exit(main())
