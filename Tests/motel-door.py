"""Single-player check for the motel annex door (Content/MotelRoom/MotelDoors.cs).

Before the annex is complete the door has no leaf; once it is complete the copied door stands shut in the annex's east
wall with an interaction whose prompt sits on the leaf, swings open and shuts again on the console. Prints one PASS or
FAIL line per check and exits 0 only when all pass.

A copied door that is open closes itself when no player is near, so the player is kept within 30 m of it: before the
first command the player is teleported to the deck in front of the door, and before every door command, state reading
and shot the distance is read again and the player sent back when it grew. The door state is asserted again right
before each shot.

    --stage complete   the annex is complete: leaf, position, prompt, open, shut (default)
    --stage walls      the annex stands in annex-walls: no leaf yet
    --enter            walk the site through annex-walls and complete itself, running both stages' checks
    --shots DIR        also shoot the open door from the deck into DIR

    python -I Tests/motel-door.py --slot mptest [--stage complete|walls] [--enter] [--shots DIR]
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


def _find_s1():
    folder = os.path.dirname(os.path.abspath(__file__))
    for _ in range(6):
        candidate = os.path.join(folder, "Workspace", "tools", "bridge", "s1.py")
        if os.path.isfile(candidate):
            return candidate
        folder = os.path.dirname(folder)
    raise SystemExit("[motel-door] Workspace/tools/bridge/s1.py not found above " + os.path.dirname(os.path.abspath(__file__)))


S1 = _find_s1()
# "baseddiag: motel annex door closed; leaf at (x, y, z), angle 0; interaction 'Open' in 2.5 m, prompt 0.40 m from the leaf's middle."
STATE = re.compile(
    r"baseddiag: motel annex door (?P<pose>open|closed); (?:no leaf bound|leaf at \((?P<x>[-\d.]+), (?P<y>[-\d.]+), (?P<z>[-\d.]+)\), "
    r"angle (?P<angle>-?[\d.]+))[^;]*; (?P<hit>no interaction|interaction '[^']*')(?: in [\d.]+ m)?"
    r"(?:, prompt (?P<prompt>[\d.]+) m from the leaf's middle)?")
# The annex door stands in the copied unit's front, 5.72 m south of the room's door (x about -67.9, z about 77.1).
DOOR_X, DOOR_Z, TOL = -67.9, 77.1, 1.0
# Above the deck in front of the door, facing it (yaw 270 looks along -x); the player drops onto the deck.
NEAR = (-66.6, 1.2, 75.2)
NEAR_YAW = 270
# The vanilla door closes itself when no player is within 40 m; stay well inside.
MAX_PLAYER_DISTANCE = 30.0
# The prompt belongs on the leaf away from its middle (the knob side) and must stay inside the leaf, which is about a
# metre wide. The bungalow's door-prompt checks use the same lower bound.
PROMPT_MIN, PROMPT_MAX = 0.25, 0.6
# The open door seen from the deck, as the motel spec's "deck" view.
SHOT_EYE = (-66.6, 1.6, 74.5)
SHOT_TARGET = (-67.8, 1.4, 77.1)
# A phase switch is done when the construction line is there; a usage line, an unknown command or a refusal is not.
PHASE_OK = "construction moved to"
PHASE_UNTIL = PHASE_OK + "|baseddiag: .*(not|no |unknown)|Exception|baseddiag [a-z]+ usage: "
FAILED = []
DISTANCES = []


def s1(slot, *args, timeout=90):
    """(exit code, stdout + stderr) of one s1.py call; a call that cannot run is reported and counts as exit code 99."""
    try:
        proc = subprocess.run([sys.executable, S1, "--slot", slot, *[str(a) for a in args]], capture_output=True, text=True,
                              encoding="utf-8", errors="replace", timeout=timeout)
    except (subprocess.TimeoutExpired, OSError) as error:
        print("INFO s1 %s did not run: %s" % (" ".join(str(a) for a in args[:2]), error), flush=True)
        return 99, str(error)
    return proc.returncode, proc.stdout + proc.stderr


def check(name, ok, detail=""):
    print(("PASS " if ok else "FAIL ") + name + (": " + str(detail) if detail != "" else ""), flush=True)
    if not ok:
        FAILED.append(name)
    return ok


def json_of(out):
    start = out.find("{")
    if start < 0:
        return None
    try:
        return json.JSONDecoder().raw_decode(out[start:])[0]
    except ValueError as error:
        print("INFO unreadable JSON from s1: %s in %r" % (error, out[start:start + 120]), flush=True)
        return None


def run(slot, command, until="baseddiag", max_wait=20000):
    rc, out = s1(slot, "run", command, "--until", until, "--max-wait", max_wait)
    if rc != 0:
        print("INFO s1 run '%s' exited %d: %s" % (command, rc, out.strip()[-200:]), flush=True)
    return out


def distance_to_door(slot):
    """Metres in plan from the player to the door, or None when the position cannot be read."""
    rc, out = s1(slot, "where")
    where = json_of(out) if rc == 0 else None
    if not where or "position" not in where:
        print("INFO player position unreadable (exit %d): %s" % (rc, out.strip()[-200:]), flush=True)
        return None
    return math.hypot(where["position"][0] - DOOR_X, where["position"][2] - DOOR_Z)


def go_near(slot):
    rc, out = s1(slot, "tp", NEAR[0], NEAR[1], NEAR[2], "--yaw", NEAR_YAW)
    if rc != 0:
        print("INFO teleport to the deck failed (exit %d): %s" % (rc, out.strip()[-200:]), flush=True)
    time.sleep(1.5)


def keep_near(slot):
    """Sends the player back to the deck when it stands farther than the limit from the door; records the distance."""
    d = distance_to_door(slot)
    DISTANCES.append(d)
    if d is None or d > MAX_PLAYER_DISTANCE - 5:
        print("INFO player %s from the door; teleporting to the deck" % ("unlocated" if d is None else "%.1f m" % d), flush=True)
        go_near(slot)
    return d


def state(slot, timeout=8):
    """The door's reading once two readings a second apart show the same angle, or the last reading, or None."""
    end, last = time.time() + timeout, None
    while time.time() < end:
        out = run(slot, "baseddiag door motel state")
        m = STATE.search(out)
        if not m:
            print("INFO unreadable door state: " + out.strip()[-200:], flush=True)
        else:
            angle = float(m.group("angle")) if m.group("angle") else None
            reading = {"open": m.group("pose") == "open", "angle": angle,
                       "x": float(m.group("x")) if m.group("x") else None, "z": float(m.group("z")) if m.group("z") else None,
                       "hit": m.group("hit"), "prompt": float(m.group("prompt")) if m.group("prompt") else None}
            if last and angle is not None and last["angle"] is not None and abs(angle - last["angle"]) < .5:
                return reading
            last = reading
        time.sleep(1)
    return last


def door_in(reading, want_open):
    """Whether the reading shows the leaf bound and in the wanted pose: swung past 30 degrees, or shut within 1 degree."""
    if not reading or reading["angle"] is None or reading["open"] != want_open:
        return False
    return abs(reading["angle"]) > 30 if want_open else abs(reading["angle"]) < 1


def shoot(slot, shots, name):
    rc, out = s1(slot, "cam", "shot", "--eye", *SHOT_EYE, "--target", *SHOT_TARGET, "--sight", "off")
    result = json_of(out) if rc == 0 else None
    path = (result or {}).get("path")
    if not path or not os.path.isfile(path):
        return None, "no screenshot (exit %d): %s" % (rc, out.strip()[-200:])
    os.makedirs(shots, exist_ok=True)
    target = os.path.join(shots, name)
    shutil.copyfile(path, target)
    return target, ""


def walls_checks(slot):
    keep_near(slot)
    s = state(slot)
    check("annex-walls: no leaf yet", bool(s and s["angle"] is None), s)


def complete_checks(slot, shots):
    keep_near(slot)
    s = state(slot)
    check("complete: leaf bound and shut", door_in(s, False), s)
    check("complete: leaf in the annex's east wall",
          bool(s and s["x"] is not None and abs(s["x"] - DOOR_X) < TOL and abs(s["z"] - DOOR_Z) < TOL), s)
    check("complete: has an interaction", bool(s and s["hit"].startswith("interaction")), s and s["hit"])
    prompt = s["prompt"] if s else None
    check("complete: door prompt inside the door frame, off the leaf's middle", prompt is not None and PROMPT_MIN <= prompt <= PROMPT_MAX,
          "prompt %s m from the leaf's middle, wanted %.2f to %.2f m" % (prompt, PROMPT_MIN, PROMPT_MAX) if prompt is not None
          else "the state line carries no prompt offset: %s" % s)

    keep_near(slot)
    run(slot, "baseddiag door motel open")
    keep_near(slot)
    s = state(slot)
    check("complete: swings open", door_in(s, True), s)

    if shots:
        # The leaf may have closed on its own while the player moved; read it again right before the picture.
        keep_near(slot)
        before = state(slot)
        if not check("complete: door still open right before the shot", door_in(before, True), before):
            run(slot, "baseddiag door motel open")
            keep_near(slot)
            before = state(slot)
            check("complete: door open again right before the shot", door_in(before, True), before)
        target, why = shoot(slot, shots, "annex-door-open.png")
        check("complete: shot of the open door", target is not None, target or why)
        s1(slot, "cam", "release")

    keep_near(slot)
    run(slot, "baseddiag door motel close")
    keep_near(slot)
    s = state(slot)
    check("complete: shuts again", door_in(s, False), s)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--stage", choices=("complete", "walls"), default="complete")
    ap.add_argument("--enter", action="store_true", help="enter annex-walls and complete through the phase command, checking both")
    ap.add_argument("--shots", default="", help="folder for the shot of the open door")
    a = ap.parse_args()
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8", errors="replace")
    go_near(a.slot)

    if a.enter:
        out = run(a.slot, "baseddiag site=motelroom phase annex:annex-walls", PHASE_UNTIL, 60000)
        check("phase annex-walls", PHASE_OK in out, out.strip()[-200:])
        time.sleep(3)
        walls_checks(a.slot)
        out = run(a.slot, "baseddiag site=motelroom phase annex:complete", PHASE_UNTIL, 60000)
        check("phase complete", PHASE_OK in out, out.strip()[-200:])
        time.sleep(3)
        complete_checks(a.slot, a.shots)
    elif a.stage == "walls":
        walls_checks(a.slot)
    else:
        complete_checks(a.slot, a.shots)

    far = [d for d in DISTANCES if d is not None and d > MAX_PLAYER_DISTANCE]
    unread = DISTANCES.count(None)
    check("player stayed within %.0f m of the door" % MAX_PLAYER_DISTANCE, not far and unread == 0,
          "%d readings, %d beyond the limit, %d unreadable" % (len(DISTANCES), len(far), unread))
    print(("FAIL" if FAILED else "PASS") + " motel-door: %d failed" % len(FAILED), flush=True)
    sys.exit(1 if FAILED else 0)


if __name__ == "__main__":
    main()
