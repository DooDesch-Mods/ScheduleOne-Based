"""
Checks of the visual sweep (Based#199, #204, #222, #229), PASS or FAIL per check.

  sign     the Sweatshop's construction crew sign looks south (its forward vector points to -z), the way the pavement is
           walked; a shot from the south shows its face (#199)
  guard    the invisible walls behind the Bungalow deck's railings end at the railing posts: their top is 1.14 m above the
           boards, a sight line above the railing meets no wall, one 0.3 m above the boards still does (#222)
  dock     the motel dock sign exists in this Debug build (control for the Release check) (#229)
  release  a Release DLL holds no trace of the dock sign, a Debug DLL does (#229)
  motel    shots of the annex's open doorway at night 3, for the eye (#204)

Needs a Debug build of Based in a running test slot and a save where the player owns the Sweatshop, the Bungalow and the
Motel Room. The screenshots go to _drafts/bugsweep/Based-<card>/.

    python Tests/visual-sweep.py --slot mptest6 [--tag after] [--only sign,guard,dock,motel]
    python Tests/visual-sweep.py --only release --release-dll <Release Based.dll> --debug-dll <Debug Based.dll>
"""
import argparse
import json
import pathlib
import shutil
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
S1 = ROOT / "Workspace" / "tools" / "bridge" / "s1.py"
OUT = ROOT / "_drafts" / "bugsweep"
FAILED = []

# BungalowDeck: the boards' top and the railing posts' height above it.
DECK_TOP = -3.70
POST_HEIGHT = 1.14
SIGN_TEXTS = ("Based_MotelDockSign", "LOADING DOCK")


def check(name, ok, detail=""):
    print(("PASS  " if ok else "FAIL  ") + name + (("  - " + str(detail)) if detail else ""), flush=True)
    if not ok:
        FAILED.append(name)
    return ok


def s1(slot, *args):
    proc = subprocess.run([sys.executable, str(S1), "--slot", slot, *args], capture_output=True, text=True,
                          encoding="utf-8", errors="replace")
    return proc.returncode, proc.stdout + proc.stderr


def js(text):
    try:
        return json.loads(text[text.index("{"):])
    except ValueError:
        return None


def console(slot, command):
    code, out = s1(slot, "run", command)
    if code != 0:
        print("WARN  console '%s' exit %d: %s" % (command, code, out.strip()[-200:]), flush=True)
    return out


def find(slot, name, *extra):
    code, out = s1(slot, "find", name, "--active-only", "-n", "40", *extra)
    data = js(out)
    return data["objects"] if data else []


def shot(slot, folder, name, eye, target, brighten=False):
    """One camera shot of the reporter's view, copied into the card's folder."""
    code, out = s1(slot, "cam", "shot", "--eye", *map(str, eye), "--target", *map(str, target), "--hud", "hide",
                   "--settle", "20", "--sight", "off")
    data = js(out)
    path = data.get("path") if data else None
    if code != 0 or not path or not pathlib.Path(path).exists():
        return check("shot " + name, False, out.strip()[-200:])
    folder.mkdir(parents=True, exist_ok=True)
    target_path = folder / (name + ".png")
    shutil.copyfile(path, target_path)
    if brighten:
        subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", str(target_path), "-vf",
                        "eq=brightness=0.2:gamma=2.2:contrast=1.3", str(folder / (name + "-lit.png"))])
    return check("shot " + name, True, target_path)


def sign(slot, tag):
    console(slot, "baseddiag site=sweatshop phase rights")
    console(slot, "baseddiag site=sweatshop phase breakthrough")
    s1(slot, "time", "1200")
    found = [o for o in find(slot, "CS_sign_02", "--under", "based_ming_upper") if o["kind"] == "renderer"]
    if not check("sign: the construction crew sign copy stands", bool(found), "%d renderers" % len(found)):
        return
    forward = found[0].get("forward") or [0, 0, 0]
    check("sign: its face looks south (forward z < -0.5)", forward[2] < -0.5, "forward %s, rotation %s" % (forward, found[0].get("rotation")))
    shot(slot, OUT / "Based-199", tag + "-from-south", (-66.4, -2.6, 129), (-66.3, -3.0, 134))


def guard(slot, tag):
    console(slot, "baseddiag site=bungalow phase rights deck")
    console(slot, "baseddiag site=bungalow phase complete deck")
    walls = [o for o in find(slot, "guard", "--under", "based_bungalow_deck", "--kind", "collider")]
    check("guard: the deck has its three guard walls", len(walls) == 3, [o["name"] for o in walls])
    top = DECK_TOP + POST_HEIGHT
    for o in walls:
        high = o["bounds"]["max"][1]
        check("guard: %s ends at the railing posts' top %.2f" % (o["name"].split(".")[-1], top), abs(high - top) < .02, "top %.3f" % high)

    def blockers(y):
        code, out = s1(slot, "sight", "--eye", "-198", str(y), "113", "--target", "-190", str(y), "113")
        data = js(out)
        return [b["name"] for b in (data or {}).get("blockers", [])]

    above = blockers(DECK_TOP + 1.4)
    low = blockers(DECK_TOP + .3)
    check("guard: a line 1.4 m above the boards meets no guard wall", not any("guard" in n for n in above), above)
    check("guard: a line 0.3 m above the boards still meets the west guard wall", any("west-guard" in n for n in low), low)
    shot(slot, OUT / "Based-222", tag + "-deck", (-189.5, -2.4, 111), (-194, -3.2, 114.5))


def dock(slot, tag):
    console(slot, "baseddiag site=motelroom phase rights dock")
    console(slot, "baseddiag site=motelroom phase complete dock")
    s1(slot, "time", "1200")
    s1(slot, "wait-ready", "--timeout", "30")
    found = find(slot, "", "--under", "Based_MotelDockSign")
    check("dock: this Debug build shows the dock sign once the dock is complete", bool(found), "%d objects" % len(found))
    shot(slot, OUT / "Based-229", tag + "-debug-build-dock-wall", (-60.65, 2.0, 86), (-60.65, 2.0, 78.8))


def release(release_dll, debug_dll):
    def has(path):
        data = pathlib.Path(path).read_bytes()
        return [t for t in SIGN_TEXTS if t.encode("utf-8") in data or t.encode("utf-16-le") in data]

    if debug_dll:
        found = has(debug_dll)
        check("release: the Debug DLL holds the dock sign (control)", bool(found), found)
    found = has(release_dll)
    check("release: the Release DLL holds no dock sign", not found, found or "none of %s" % (SIGN_TEXTS,))


def motel(slot, tag):
    console(slot, "baseddiag site=motelroom phase rights")
    console(slot, "baseddiag site=motelroom phase annex-walls")
    s1(slot, "time", "0400")
    folder = OUT / "Based-204"
    shot(slot, folder, tag + "-annex-doorway-from-inside", (-68.0, 1.7, 77.2), (-67.2, 1.5, 70), brighten=True)
    shot(slot, folder, tag + "-annex-doorway-from-room", (-69.2, 1.7, 76.4), (-65, 1.5, 76.6), brighten=True)
    shot(slot, folder, tag + "-annex-south-view", (-68.5, 1.7, 79.8), (-67.4, 1.5, 74), brighten=True)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest6")
    ap.add_argument("--tag", default="after")
    ap.add_argument("--only", default="sign,guard,dock,motel")
    ap.add_argument("--release-dll", default="")
    ap.add_argument("--debug-dll", default="")
    a = ap.parse_args()
    only = set(a.only.split(","))
    if "sign" in only:
        sign(a.slot, a.tag)
    if "guard" in only:
        guard(a.slot, a.tag)
    if "dock" in only:
        dock(a.slot, a.tag)
    if "release" in only:
        if not a.release_dll:
            check("release: --release-dll given", False)
        else:
            release(a.release_dll, a.debug_dll)
    if "motel" in only:
        motel(a.slot, a.tag)
    print("\n===== %d FAIL" % len(FAILED) + ("" if not FAILED else ": " + "; ".join(FAILED)))
    return 1 if FAILED else 0


if __name__ == "__main__":
    sys.exit(main())
