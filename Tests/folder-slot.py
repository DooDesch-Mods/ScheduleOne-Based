"""
Puts a site's project folder into the inventory for a hand-over and checks that it is there, preferably in one hotbar
slot. With --reload the save is stored, left and loaded again, and the folder must still be in the inventory. With
--handling the folder is also taken into the hand and put away again:

  - open floor: with the folder in the hand and the aim on open floor 2 m from a wall, the game's wall placement finds
    no valid surface (`aimedAtWall=False`, which is what shows the ghost) and no placement ghost model is active;
  - holstering: after the hands are freed no folder model is active in the first-person view.

The aim is set with the free camera, which the build code reads as the player's camera. The vanilla "Place Item"
prompt is the game's own input-prompt module, loaded for as long as the placement runs; nothing reads it from outside,
so --shots DIR saves a screenshot of the aim for a look at the prompt.

    python -I Tests/folder-slot.py --slot mptest --site motelroom [--number 8] [--reload] [--save 5]
        [--handling [--floor X Z] [--from X Z] [--wall-eye X Y Z --wall-target X Y Z] [--shots DIR]]

--floor is the point on the floor to aim at and --from the plan position the aim starts from, a metre further from the
wall. Both default for motelroom (2 m west of the annex's west wall, on the lawn); other sites need them. A wall aim
(--wall-eye, --wall-target) is the positive control: there the placement must be valid.

Prints PASS or FAIL per check and INFO for the slot the folder ended up in. Exits 0 only when all checks pass.
"""
import argparse
import json
import math
import os
import re
import shutil
import subprocess
import sys
import time


def _bridge():
    folder = os.path.dirname(os.path.abspath(__file__))
    for _ in range(6):
        candidate = os.path.join(folder, "Workspace", "tools", "bridge")
        if os.path.isfile(os.path.join(candidate, "s1.py")):
            return candidate
        folder = os.path.dirname(folder)
    raise SystemExit("[folder-slot] Workspace/tools/bridge/s1.py not found above " + os.path.dirname(os.path.abspath(__file__)))


BRIDGE = _bridge()
S1 = os.path.join(BRIDGE, "s1.py")
# The folder's model; the same object name serves the hand, the placement ghost and a hung folder.
MODEL = "Based_ProjectFolder"
# A model counts as the equipped one when its path names the equip rig or it hangs within this reach of the camera.
HELD_PATH = re.compile(r"(?i)equip|fpequipped|first ?person|viewmodel")
HELD_REACH = 1.5
# The vanilla placement ghost is a clone of the item under the build handler object (BuildStart_Surface instantiates it
# with its own transform as the parent; the handler prefab is BuildHandler_Surface).
GHOST_PATH = re.compile(r"(?:^|/)BuildHandler_[^/]*(?:/|$)")
# Where the open-floor aim stands per site: the floor point and the start of the aim, a metre further from the wall.
OPEN_FLOOR = {"motelroom": {"floor": (-75.89, 77.65), "from": (-76.89, 77.65)}}
EYE_HEIGHT = 1.7


def run(slot, command, until):
    out = subprocess.run([sys.executable, S1, "--slot", slot, "run", "--max-wait", "60000", "--until", until, command],
                         capture_output=True, text=True, timeout=120, encoding="utf-8", errors="replace")
    return (out.stdout + out.stderr).replace('\\"', '"')


def s1(slot, *args):
    """(exit code, stdout + stderr) of one s1.py call."""
    try:
        proc = subprocess.run([sys.executable, S1, "--slot", slot, *[str(a) for a in args]], capture_output=True, text=True,
                              timeout=120, encoding="utf-8", errors="replace")
    except (subprocess.TimeoutExpired, OSError) as error:
        print("INFO s1 %s did not run: %s" % (args[0] if args else "", error), flush=True)
        return 99, str(error)
    return proc.returncode, proc.stdout + proc.stderr


def json_of(out):
    start = out.find("{")
    if start < 0:
        return None
    try:
        return json.JSONDecoder().raw_decode(out[start:])[0]
    except ValueError as error:
        print("INFO unreadable JSON from s1: %s in %r" % (error, out[start:start + 120]), flush=True)
        return None


def state(slot, site):
    """(carried, hotbar numbers, raw line) from `baseddiag folder state`."""
    line = run(slot, "baseddiag site=%s folder state" % site, r"baseddiag: folder |failed")
    carried = re.search(r"carried=(True|False)", line)
    hotbar = re.search(r"hotbar=\[([^\]]*)\]", line)
    numbers = [int(n) for n in hotbar.group(1).split(",") if n.strip()] if hotbar else []
    return (carried is not None and carried.group(1) == "True"), numbers, line


def flag(line, name):
    """The True/False value of `name=` in a folder state line, or None."""
    m = re.search(name + r"=(True|False)", line)
    return None if m is None else m.group(1) == "True"


def verdict(ok, label, detail=""):
    print("%s %s%s" % ("PASS" if ok else "FAIL", label, (": " + str(detail)) if detail != "" else ""), flush=True)
    return ok


def report(label, carried, numbers, line, preferred):
    ok = verdict(carried, label, ("carried, hotbar=%s" % numbers) if carried else line[-300:])
    if carried and preferred not in numbers:
        print("INFO the folder is not in hotbar slot %d but in %s" % (preferred, numbers or "the backpack"), flush=True)
    return ok


def reload(slot, save):
    sys.path.insert(0, BRIDGE)
    from s1 import Game
    game = Game(slot)
    game.call("save_now", {}, timeout_ms=60000)
    time.sleep(3)
    game.call("return_to_menu", {}, timeout_ms=60000)
    time.sleep(8)
    for attempt in range(6):
        reply = game.call("load_save", {"slot": save}, timeout_ms=60000)
        result = (reply or {}).get("result") or {}
        if reply and reply.get("ok") and result.get("loading"):
            break
        print("INFO load_save attempt %d not accepted: %s" % (attempt + 1, reply), flush=True)
        time.sleep(5)
    ready, _ = game.wait_ready(timeout=1200, interval=10, say=lambda s: None)
    return ready


def camera_position(slot):
    rc, out = s1(slot, "where")
    where = json_of(out) if rc == 0 else None
    cam = (where or {}).get("camera")
    if not isinstance(cam, dict) or "position" not in cam:
        print("INFO camera position unreadable (exit %d): %s" % (rc, out.strip()[-200:]), flush=True)
        return None
    return cam["position"]


def folder_models(slot):
    """Active, enabled folder model renderers in the world, or None when the read failed."""
    rc, out = s1(slot, "find", MODEL, "--kind", "renderer", "--active-only", "--limit", 200)
    result = json_of(out) if rc == 0 else None
    if result is None:
        print("INFO find %s failed (exit %d): %s" % (MODEL, rc, out.strip()[-200:]), flush=True)
        return None
    return [o for o in result.get("objects") or [] if o.get("active", True) and o.get("enabled", True) and "bounds" in o]


def centre(o):
    lo, hi = o["bounds"]["min"], o["bounds"]["max"]
    return [(lo[i] + hi[i]) / 2 for i in range(3)]


def split_models(models, cam):
    """(held, other): the models that are the equipped one, and every other active folder model."""
    held, other = [], []
    for o in models:
        path = o.get("path", "")
        by_path = HELD_PATH.search(path) is not None
        near = cam is not None and not GHOST_PATH.search(path) and math.dist(centre(o), cam) < HELD_REACH
        if near and not by_path:
            # The reach is a heuristic: a prop that merely stands in front of the camera would count too.
            print("INFO folder model counted as held by reach only (%.1f m from the camera): %s" % (HELD_REACH, path[-100:]), flush=True)
        (held if by_path or near else other).append(o)
    return held, other


def ground(slot, x, z):
    # The ray starts a few metres up: from the default 1000 m it would stop on the first roof or treetop.
    rc, out = s1(slot, "ground", x, z, "--from-y", 4)
    result = json_of(out) if rc == 0 else None
    y = (result or {}).get("ground")
    if y is None:
        print("INFO no ground read at %.2f, %.2f (exit %d): %s" % (x, z, rc, out.strip()[-200:]), flush=True)
    return y


def aim(slot, eye, target):
    """Puts the player under the aim and the free camera on it; the build code raycasts from the camera."""
    s1(slot, "tp", eye[0], eye[1] - EYE_HEIGHT + 0.3, eye[2])
    time.sleep(1.5)
    rc, out = s1(slot, "cam", "set", "--eye", *eye, "--target", *target, "--sight", "off")
    if rc != 0:
        print("INFO cam set failed (exit %d): %s" % (rc, out.strip()[-200:]), flush=True)
    time.sleep(1.5)
    return rc == 0


def handling(slot, site, a):
    """The N8 checks: the folder in the hand over open floor, then put away. Returns True when all pass."""
    ok = True
    floor, start = a.floor, a.start
    if floor is None or start is None:
        preset = OPEN_FLOOR.get(site)
        if preset is None:
            return verdict(False, "open floor point configured", "no preset for site %s; pass --floor X Z and --from X Z" % site)
        floor, start = floor or preset["floor"], start or preset["from"]

    out = run(slot, "baseddiag site=%s folder hold" % site, r"baseddiag: folder in hand|baseddiag folder (failed|usage)")
    held_line = re.search(r"baseddiag: folder in hand from hotbar \d+", out)
    ok = verdict(held_line is not None, "folder taken into the hand", held_line.group(0) if held_line else out[-300:]) and ok
    time.sleep(1.5)
    _, _, line = state(slot, site)
    ok = verdict(flag(line, "holding") is True, "the game reports the folder as held", line[-200:]) and ok
    models = folder_models(slot)
    if models is not None:
        held, other = split_models(models, camera_position(slot))
        ok = verdict(len(held) >= 1, "the held folder model is found by the probe",
                     "%d held, %d other: %s" % (len(held), len(other), "; ".join(o["path"][-70:] for o in models[:4]))) and ok
    else:
        ok = verdict(False, "the held folder model is found by the probe", "model read failed") and ok

    if a.wall_eye and a.wall_target:
        aimed = aim(slot, a.wall_eye, a.wall_target)
        _, _, line = state(slot, site)
        ok = verdict(aimed and flag(line, "aimedAtWall") is True, "control: aimed at a wall the placement is valid", line[-200:]) and ok

    g = ground(slot, floor[0], floor[1])
    if g is None:
        s1(slot, "cam", "release")
        return verdict(False, "open floor aim", "no ground height at %.2f, %.2f" % tuple(floor)) and False
    eye = (start[0], g + EYE_HEIGHT, start[1])
    aimed = aim(slot, eye, (floor[0], g, floor[1]))
    _, _, line = state(slot, site)
    ok = verdict(aimed and flag(line, "aimedAtWall") is False, "aimed at open floor: no valid placement surface (no ghost, no prompt)",
                 "floor %.2f, %.2f, ground y %.2f; %s" % (floor[0], floor[1], g, line[-160:])) and ok
    models = folder_models(slot)
    if models is None:
        ok = verdict(False, "aimed at open floor: no placement ghost model active", "model read failed") and ok
    else:
        held, other = split_models(models, camera_position(slot))
        ghosts = [o for o in other if GHOST_PATH.search(o.get("path", ""))]
        ok = verdict(not ghosts, "aimed at open floor: no placement ghost model active",
                     "; ".join(o["path"][-80:] for o in ghosts) if ghosts else "%d held, %d other active models" % (len(held), len(other))) and ok
        for o in other:
            if o not in ghosts:
                print("INFO other active folder model: %s" % o["path"][-100:], flush=True)
    if a.shots:
        rc, shot = s1(slot, "shot")
        path = shot.strip().splitlines()[-1] if rc == 0 and shot.strip() else ""
        if os.path.isfile(path):
            os.makedirs(a.shots, exist_ok=True)
            shutil.copyfile(path, os.path.join(a.shots, "folder-open-floor-aim.png"))
            print("INFO screenshot of the aim: %s" % os.path.join(a.shots, "folder-open-floor-aim.png"), flush=True)
        else:
            print("INFO no screenshot of the aim (exit %d): %s" % (rc, shot.strip()[-200:]), flush=True)
    s1(slot, "cam", "release")
    time.sleep(1.0)

    out = run(slot, "baseddiag site=%s folder drop" % site, r"baseddiag: hands free on hotbar|baseddiag folder (failed|usage)")
    freed = re.search(r"baseddiag: hands free on hotbar \d+", out)
    ok = verdict(freed is not None, "hands freed", freed.group(0) if freed else out[-300:]) and ok
    time.sleep(2.0)
    _, _, line = state(slot, site)
    ok = verdict(flag(line, "holding") is False, "holstered: the game no longer reports the folder as held", line[-200:]) and ok
    models = folder_models(slot)
    if models is None:
        return verdict(False, "holstered: no equipped item model active in view", "model read failed") and False
    held, other = split_models(models, camera_position(slot))
    ok = verdict(not held, "holstered: no equipped item model active in view",
                 "; ".join(o["path"][-80:] for o in held) if held else "%d other active folder models, none in the hand" % len(other)) and ok
    return ok


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--site", default="storageunit")
    ap.add_argument("--number", type=int, default=8, help="1-8; key 9 is the management clipboard or cash, no item slot")
    ap.add_argument("--reload", action="store_true")
    ap.add_argument("--save", type=int, default=5)
    ap.add_argument("--handling", action="store_true", help="also check the folder in the hand over open floor and after holstering")
    ap.add_argument("--floor", type=float, nargs=2, metavar=("X", "Z"), default=None, help="floor point to aim at, 2 m from a wall")
    ap.add_argument("--from", dest="start", type=float, nargs=2, metavar=("X", "Z"), default=None, help="where the aim starts")
    ap.add_argument("--wall-eye", type=float, nargs=3, metavar=("X", "Y", "Z"), default=None, help="control aim at a wall: eye")
    ap.add_argument("--wall-target", type=float, nargs=3, metavar=("X", "Y", "Z"), default=None, help="control aim at a wall: target")
    ap.add_argument("--shots", default="", help="folder for the screenshot of the open-floor aim")
    a = ap.parse_args()
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8", errors="replace")
    placed = run(a.slot, "baseddiag site=%s folder slot %d" % (a.site, a.number), r"folder in hotbar slot|failed")
    m = re.search(r"folder in hotbar slot \d+: [^\"\n]*", placed)
    print("INFO " + (m.group(0) if m else placed[-300:]), flush=True)
    ok = report("project folder in the inventory", *state(a.slot, a.site), a.number)
    if a.handling:
        ok = handling(a.slot, a.site, a) and ok
    if a.reload:
        ready = reload(a.slot, a.save)
        verdict(ready, "the save loads again")
        ok = ready and ok
        if ready:
            time.sleep(5)
            ok = report("project folder still in the inventory after the reload", *state(a.slot, a.site), a.number) and ok
    print("%s folder-slot: site %s" % ("PASS" if ok else "FAIL", a.site), flush=True)
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
