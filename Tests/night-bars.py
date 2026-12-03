"""
In-game check for dark bars on the inner walls of the motel annex and back room at night (audit N13). Copied lamps at a
raised range drew view-dependent black bars across the north walls of the Storage Unit; this looks for them here.

For each inner wall of each site it shoots the wall straight on from 2.5 m, at 22:00, once with the site's copied lamps
on and once with them off (the same eye, so the two images line up), and reads both:

  <site>-<wall>-lamps-lit   the lamps-on view is brighter than the lamps-off view, so the comparison means something
  <site>-<wall>-bands       no dark stripe wider than 3 px runs across the wall in the lamps-on view that is missing in the
                            lamps-off view. A stripe is a run of columns (vertical) or rows (horizontal) of the wall's
                            mean luminance that falls below the running median around it by more than --depth and --abs
                            levels. A stripe also counts as present with the lamps off when the lamps-off view, brightened
                            to the lamps-on level, shows at least half of its depth at the same place. Doors, trim, the
                            switch and the breakthrough show in both and do not count.

Images go to --out as <site>-<wall>-on.png and <site>-<wall>-off.png; a wall with a flagged band also gets
<site>-<wall>-bands.png with the bands outlined in red. Walls: the annex's west, east, south and north inner faces and the
back room's, from Content/MotelRoom/MotelAnnex.cs and MotelBackRoom.cs.

Needs Debug builds of MapExpansions (`mxswitch`, `mxlight`) and Based in a running test slot whose save owns the motel
room with the annex and the back room both in their `complete` stage, and numpy and Pillow:

    python _wt-Based-motelroom/Tests/night-bars.py --slot mptest [--out <folder>] [--sites annex,backroom]

Prints one `PASS <name>: <detail>` or `FAIL <name>: <detail>` line per check and exits 0 only when every check passed.
The lamps are left on.
"""
import argparse
import importlib.util
import json
import math
import os
import shutil
import sys
import time

import numpy as np
from numpy.lib.stride_tricks import sliding_window_view
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("motel_lights", os.path.join(HERE, "motel-lights.py"))
ml = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(ml)

# Floor and ceiling heights of the finished rooms. The walls themselves are ml.SITES[site]["bounds"].
HEIGHTS = {"annex": (.72, 3.52), "backroom": (.72, 3.30)}
WALLS = ("west", "east", "south", "north")
# The player stands this far behind the camera, so the free camera never sees the avatar and the lamps stay uncovered by
# the light-culling distance.
STAND_BEHIND = .6


def view(site, wall, distance):
    """Eye, target, the wall's width and height and the player's standing point for one straight-on wall view."""
    west, south, east, north = ml.SITES[site]["bounds"]
    floor, ceiling = HEIGHTS[site]
    y = (floor + ceiling) / 2
    xm, zm = (west + east) / 2, (south + north) / 2
    if wall == "west":
        eye, target, span, away = (west + distance, y, zm), (west, y, zm), north - south, (1, 0)
    elif wall == "east":
        eye, target, span, away = (east - distance, y, zm), (east, y, zm), north - south, (-1, 0)
    elif wall == "south":
        eye, target, span, away = (xm, y, south + distance), (xm, y, south), east - west, (0, 1)
    elif wall == "north":
        eye, target, span, away = (xm, y, north - distance), (xm, y, north), east - west, (0, -1)
    else:
        raise ValueError("unknown wall %r" % wall)
    stand = (eye[0] + away[0] * STAND_BEHIND, floor + 1.0, eye[2] + away[1] * STAND_BEHIND)
    return eye, target, span, ceiling - floor, stand


def wall_crop(size, span, height, distance, fov, inset):
    """Pixel box (x0, y0, x1, y1) of the wall inside a straight-on image, shrunk by INSET of its size on every side so
    corners and the floor and ceiling edges stay out."""
    width, tall = size
    visible_h = 2 * distance * math.tan(math.radians(fov) / 2)
    visible_w = visible_h * width / tall
    fw, fh = min(1.0, span / visible_w), min(1.0, height / visible_h)
    x0 = int(width * ((1 - fw) / 2 + fw * inset))
    x1 = int(width * ((1 + fw) / 2 - fw * inset))
    y0 = int(tall * ((1 - fh) / 2 + fh * inset))
    y1 = int(tall * ((1 + fh) / 2 - fh * inset))
    return x0, y0, x1, y1


# Breakthroughs in a wall, as (from, to) along the wall in world metres (x for south and north walls, z for west and
# east walls), trims and header included. What shows through an opening is the next room and the save's furniture there,
# lit by other lamps, so those columns are not the wall and are not judged.
OPENINGS = {
    ("annex", "north"): [(-69.893 - .15, -68.393 + .15)],   # MotelAnnex.GapWest/GapEast, header 0.1 m wider
    ("backroom", "east"): [(82.16 - .11, 84.16 + .11)],     # MotelBackRoom.GapSouth/GapNorth, trims 0.06 m
}


def opening_columns(site, wall, size, distance, fov):
    """Pixel column ranges (u0, u1) of the wall's OPENINGS in a straight-on image."""
    width, tall = size
    west, south, east, north = ml.SITES[site]["bounds"]
    visible_w = 2 * distance * math.tan(math.radians(fov) / 2) * width / tall
    # Image right is world +z looking west, -z looking east, -x looking south, +x looking north.
    if wall in ("west", "east"):
        mid, sign = (south + north) / 2, (1 if wall == "west" else -1)
    else:
        mid, sign = (west + east) / 2, (-1 if wall == "south" else 1)
    cols = []
    for a, b in OPENINGS.get((site, wall), []):
        u = sorted(width / 2 + sign * (s - mid) / visible_w * width for s in (a, b))
        cols.append((int(u[0]), int(math.ceil(u[1]))))
    return cols


def wall_pieces(crop, cuts, min_width=50):
    """The crop's column ranges between the opening columns CUTS, each at least MIN_WIDTH px wide."""
    x0, _, x1, _ = crop
    pieces, start = [], x0
    for a, b in sorted(cuts):
        if b <= start or a >= x1:
            continue
        if a > start:
            pieces.append((start, a))
        start = max(start, b)
    if start < x1:
        pieces.append((start, x1))
    return [(a, b) for a, b in pieces if b - a >= min_width]


def running_median(a, w):
    pad = w // 2
    return np.median(sliding_window_view(np.pad(a, pad, mode="reflect"), w), axis=1)


def profile_depth(gray, crop, axis, max_w, min_abs):
    """Mean luminance per column ("v", stripes run up and down) or row ("h") of the crop, its running median, and how far
    below it each position lies as a fraction of it."""
    x0, y0, x1, y1 = crop
    region = gray[y0:y1, x0:x1]
    prof = region.mean(axis=0 if axis == "v" else 1)
    n = len(prof)
    w = min(2 * max_w + 1, n if n % 2 else n - 1)
    base = running_median(prof, w)
    depth = (base - prof) / np.maximum(base, 1.0)
    return prof, base, depth


def runs_of(mask):
    runs, i, n = [], 0, len(mask)
    while i < n:
        if mask[i]:
            j = i
            while j < n and mask[j]:
                j += 1
            runs.append((i, j))
            i = j
        else:
            i += 1
    return runs


def dark_stripes(gray, crop, axis, args):
    """Stripes wider than --min-width and at most --max-width-frac of the crop, as (start, end, mean depth), start and end
    relative to the crop. A stripe that touches the crop's edge is the wall's own corner shading and is dropped."""
    x0, y0, x1, y1 = crop
    n = (x1 - x0) if axis == "v" else (y1 - y0)
    max_w = max(args.min_width + 1, int(n * args.max_width_frac))
    prof, base, depth = profile_depth(gray, crop, axis, max_w, args.abs)
    mask = ((base - prof) > args.abs) & (depth > args.depth)
    found = [(a, b, float(depth[a:b].mean())) for a, b in runs_of(mask) if args.min_width < b - a <= max_w and a > 0 and b < n]
    return found, depth, max_w


def depth_near(depth, a, b, shift=2):
    """Mean depth over [a, b) at the best of a few pixels' offset, since the two views line up to a pixel or two."""
    return max(float(np.roll(depth, s)[a:b].mean()) for s in range(-shift, shift + 1))


def judge(site, wall, on_path, off_path, crop_args, fov, out, args):
    name = "%s-%s" % (site, wall)
    on = np.asarray(Image.open(on_path).convert("L"), dtype=np.float32)
    off = np.asarray(Image.open(off_path).convert("L"), dtype=np.float32)
    if on.shape != off.shape:
        ml.check(name + "-bands", False, "the lamps-on image is %s and the lamps-off image %s" % (on.shape, off.shape))
        return
    span, height = crop_args
    size = (on.shape[1], on.shape[0])
    crop = wall_crop(size, span, height, args.distance, fov, args.inset)
    x0, y0, x1, y1 = crop
    if x1 - x0 < 50 or y1 - y0 < 50:
        ml.check(name + "-bands", False, "the wall covers only %dx%d px of the image" % (x1 - x0, y1 - y0))
        return
    cuts = opening_columns(site, wall, size, args.distance, fov)
    pieces = wall_pieces(crop, cuts)
    where = "fov %.1f, wall x %d-%d y %d-%d" % (fov, x0, x1, y0, y1)
    if cuts:
        where += ", opening columns %s skipped" % ", ".join("%d-%d" % c for c in cuts)
    ml.info("%s: %s" % (name, where))
    if not pieces:
        ml.check(name + "-bands", False, "no wall piece of 50 px or more beside the openings (%s)" % where)
        return
    cols = np.concatenate([np.arange(a, b) for a, b in pieces])
    mean_on, mean_off = float(on[y0:y1, cols].mean()), float(off[y0:y1, cols].mean())
    ratio = mean_on / max(mean_off, .01)
    ml.check(name + "-lamps-lit", ratio >= args.lit_ratio,
             "mean luminance on %.1f, off %.1f, ratio %.2f (needs %.2f)" % (mean_on, mean_off, ratio, args.lit_ratio))
    if mean_off < 3.0:
        ml.check(name + "-bands", False, "the lamps-off view is black (mean %.1f), so no band can be shown absent in it" % mean_off)
        return
    # Brightened to the lamps-on level, the dark view shows its own stripes at a depth that can be compared.
    off_bright = np.clip(off * min(16.0, max(1.0, mean_on / mean_off)), 0, 255)
    flagged = []  # (axis, from, to in image px, piece x0, piece x1, depth on, depth off)
    for pa, pb in pieces:
        piece = (pa, y0, pb, y1)
        for axis in ("v", "h"):
            stripes, _, max_w = dark_stripes(on, piece, axis, args)
            _, _, off_depth = profile_depth(off_bright, piece, axis, max_w, args.abs)
            for a, b, depth_on in stripes:
                depth_off = depth_near(off_depth, a, b)
                if depth_off >= .5 * depth_on:
                    continue
                base = pa if axis == "v" else y0
                flagged.append((axis, base + a, base + b, pa, pb, depth_on, depth_off))
    if not flagged:
        ml.check(name + "-bands", True, "no dark stripe wider than %d px that the lamps-off view lacks (%s)" % (args.min_width, where))
        return
    image = Image.open(on_path).convert("RGB")
    draw = ImageDraw.Draw(image)
    parts = []
    for axis, a, b, pa, pb, depth_on, depth_off in flagged:
        if axis == "v":
            draw.rectangle([a, y0, b, y1], outline=(255, 0, 0))
            parts.append("vertical x %d-%d (%d px) depth on %.2f off %.2f" % (a, b, b - a, depth_on, depth_off))
        else:
            draw.rectangle([pa, a, pb, b], outline=(255, 0, 0))
            parts.append("horizontal y %d-%d (%d px, wall piece x %d-%d) depth on %.2f off %.2f" % (a, b, b - a, pa, pb, depth_on, depth_off))
    marked = os.path.join(out, name + "-bands.png")
    image.save(marked)
    ml.check(name + "-bands", False, "%d dark bands only with the lamps on: %s; see %s" % (len(flagged), "; ".join(parts[:4]), marked))


def shoot(lab, site, wall, state, out, args):
    """One wall view with the player behind the camera; returns the saved image's path and the camera's field of view.
    No fov is passed: vanilla PlayerCamera.LateUpdate moves fieldOfView back to the settings FOV every frame unless its
    own OverrideFOV ran, so a fov set by camera_shot is gone by the time the frame is captured. The fov the camera reports
    is that settings FOV, which LateUpdate holds; it is stored beside the image for --judge."""
    eye, target, span, height, stand = view(site, wall, args.distance)
    lab.world("teleport", {"x": stand[0], "y": stand[1], "z": stand[2]})
    time.sleep(.6)
    result = lab.world("camera_shot", {"eye": list(eye), "target": list(target), "hideHud": True,
                                       "sight": "off", "settleFrames": args.settle})
    path = result.get("path")
    if not path or not os.path.isfile(path):
        raise ml.Fault("camera_shot of the %s %s wall gave no image file: %s" % (site, wall, result))
    fov = result.get("fov")
    if not isinstance(fov, (int, float)) or not 5 <= fov <= 150:
        raise ml.Fault("camera_shot of the %s %s wall reported no usable fov: %r" % (site, wall, fov))
    saved = os.path.join(out, "%s-%s-%s.png" % (site, wall, state))
    shutil.copyfile(path, saved)
    with open(saved[:-4] + ".json", "w", encoding="utf-8") as f:
        json.dump({"fov": fov, "eye": list(eye), "target": list(target)}, f)
    return saved, float(fov)


def run_site(lab, site, out, args):
    lab.set_time(args.time)
    lab.stand(site)
    try:
        sw = lab.find_switch(site)
    except ml.Fault as e:
        ml.check("%s-switch" % site, False, e)
        for wall in WALLS:
            ml.check("%s-%s-bands" % (site, wall), False, "not run: the %s-switch check failed" % site)
        return
    pictures = {}
    try:
        for state in ("on", "off"):
            want = state == "on"
            lab.click(sw, want)
            snap, lamps, bad = lab.settle(site, want)
            if bad or not lamps:
                raise ml.Fault("the %s lamps did not go %s: %d lights, %d wrong" % (site, state, len(lamps), len(bad)))
            # The shadows and the probes catch up with the lamps a moment after they switch.
            time.sleep(1.5)
            for wall in WALLS:
                try:
                    pictures[(wall, state)] = shoot(lab, site, wall, state, out, args)
                except ml.Fault as e:
                    ml.check("%s-%s-bands" % (site, wall), False, "%s view: %s" % (state, e))
                    pictures[(wall, state)] = None
    except ml.Fault as e:
        # The cause is reported once; walls without a verdict yet only point at it.
        ml.check("%s-switch" % site, False, e)
        for wall in WALLS:
            if not any(n.startswith("%s-%s-" % (site, wall)) for n, _ in ml.results):
                ml.check("%s-%s-bands" % (site, wall), False, "not judged: the %s-switch check failed" % site)
        return
    finally:
        try:
            lab.click(sw, True)
        except ml.Fault as e:
            ml.info("could not switch the %s lamps on again: %s" % (site, e))
    for wall in WALLS:
        on, off = pictures.get((wall, "on")), pictures.get((wall, "off"))
        if not on or not off:
            if not any(n == "%s-%s-bands" % (site, wall) for n, _ in ml.results):
                ml.check("%s-%s-bands" % (site, wall), False, "no image of the %s view" % ("lamps-on" if not on else "lamps-off"))
            continue
        if abs(on[1] - off[1]) > .5:
            ml.check("%s-%s-bands" % (site, wall), False, "the camera's fov changed between the views: on %.1f, off %.1f" % (on[1], off[1]))
            continue
        _, _, span, height, _ = view(site, wall, args.distance)
        judge(site, wall, on[0], off[0], (span, height), on[1], out, args)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default=None)
    # Outside the repository: the shots are run output, not source (_drafts sits beside the worktrees).
    ap.add_argument("--out", default=os.path.abspath(os.path.join(HERE, "..", "..", "_drafts", "based-motelroom", "night-bars")))
    ap.add_argument("--sites", default="annex,backroom")
    ap.add_argument("--time", type=int, default=2200, help="time of day HHMM")
    ap.add_argument("--fov", type=float, default=None,
                    help="with --judge: the field of view of saved images that have no <image>.json beside them")
    ap.add_argument("--distance", type=float, default=2.5, help="m from the wall to the camera")
    ap.add_argument("--settle", type=int, default=30, help="frames before the capture")
    ap.add_argument("--inset", type=float, default=.06, help="share of the wall's size cut off every side of the analysed area")
    ap.add_argument("--min-width", type=int, default=3, help="a stripe must be wider than this many px")
    ap.add_argument("--max-width-frac", type=float, default=.06, help="widest stripe as a share of the analysed width or height")
    ap.add_argument("--depth", type=float, default=.40, help="share of the surrounding luminance a stripe falls below")
    ap.add_argument("--abs", type=float, default=12.0, help="levels (0-255) a stripe falls below its surroundings")
    ap.add_argument("--lit-ratio", type=float, default=1.1, help="how much brighter the lamps-on view must be")
    ap.add_argument("--judge", default=None, help="only judge the <site>-<wall>-on/-off.png images already in this folder")
    args = ap.parse_args()
    if args.judge:
        for site in [s.strip() for s in args.sites.split(",") if s.strip()]:
            for wall in WALLS:
                on, off = (os.path.join(args.judge, "%s-%s-%s.png" % (site, wall, s)) for s in ("on", "off"))
                if not (os.path.isfile(on) and os.path.isfile(off)):
                    ml.check("%s-%s-bands" % (site, wall), False, "no saved image pair in %s" % args.judge)
                    continue
                fov, side = args.fov, on[:-4] + ".json"
                if os.path.isfile(side):
                    with open(side, encoding="utf-8") as f:
                        fov = json.load(f).get("fov")
                if not isinstance(fov, (int, float)):
                    ml.check("%s-%s-bands" % (site, wall), False, "no fov: %s is missing and --fov is not given" % side)
                    continue
                _, _, span, height, _ = view(site, wall, args.distance)
                judge(site, wall, on, off, (span, height), float(fov), args.judge, args)
        return 0 if all(ok for _, ok in ml.results) else 1
    wanted = [s.strip() for s in args.sites.split(",") if s.strip()]
    unknown = [s for s in wanted if s not in ml.SITES]
    if unknown:
        print("FAIL arguments: unknown site %s, known: %s" % (unknown, sorted(ml.SITES)))
        return 1
    os.makedirs(args.out, exist_ok=True)

    lab = ml.Lab(args.slot, 5)
    aborted = None
    try:
        for site in wanted:
            run_site(lab, site, args.out, args)
    except (ml.BridgeDown, TimeoutError) as e:
        aborted = e
        ml.check("game", False, "the game stopped answering, the remaining checks did not run: %s" % e)
    finally:
        try:
            lab.world("camera_release", {})
        except (ml.Fault, ml.BridgeDown, TimeoutError) as e:
            ml.info("camera_release failed: %s" % e)
    failed = [n for n, ok in ml.results if not ok]
    print("===== %d PASS, %d FAIL%s; images in %s" % (len(ml.results) - len(failed), len(failed), ", aborted" if aborted else "", args.out), flush=True)
    return 1 if failed or aborted else 0


if __name__ == "__main__":
    sys.exit(main())
