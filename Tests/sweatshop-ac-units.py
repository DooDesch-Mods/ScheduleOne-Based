"""Checks the two AC units of the finished Sweatshop wing: the north AC unit is gone, where the south unit draws, and the old room's walls.

Runs as the -Check of session.ps1. Walls are shot with the player's own camera (teleport, then screenshot), the AC
units with the free camera.

    pwsh -File Workspace/tools/session/session.ps1 -Build MapExpansions,Based -NoApp -Check <this file>
"""
import json
import os
import shutil
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
S1 = os.path.join(HERE, "..", "..", "Workspace", "tools", "bridge", "s1.py")
SLOT = os.environ["S1_SLOT"]
OUT = os.path.join(HERE, "..", "..", "_drafts", "based-ac-units")
# name, feet position, yaw (0 = north, 90 = east)
PLAYER_VIEWS = [
    ("old-room-north", (-62.5, -0.2, 136.8), 0),
    ("old-room-west", (-61.0, -0.2, 138.0), 270),
    ("old-room-south", (-62.5, -0.2, 139.5), 180),
    ("wing-southwest-corner", (-57.0, -0.2, 143.6), 233),
    ("wing-east", (-57.5, -0.2, 140.5), 90),
    ("north-unit-outside", (-61.6, -0.2, 144.6), 165),
    ("south-unit-from-street", (-45.0, -3.4, 140.5), 270),
]
# name, eye, target
FREE_VIEWS = [
    ("north-inside", (-57.0, 1.4, 143.6), (-60.1, 2.2, 141.3)),
    ("north-outside", (-63.5, 3.2, 144.5), (-60.3, 2.2, 141.2)),
    ("south-front", (-51.0, 2.3, 140.5), (-53.8, 2.25, 140.5)),
    ("south-from-north", (-51.5, 2.6, 143.5), (-53.8, 2.25, 140.5)),
    ("south-from-south", (-51.5, 2.6, 137.5), (-53.8, 2.25, 140.5)),
    ("south-close", (-52.6, 2.3, 141.2), (-53.8, 2.2, 140.5)),
    ("south-from-street", (-49.0, -2.3, 140.5), (-53.8, 2.25, 140.5)),
]
failures = []


def s1(*args):
    out = subprocess.run([sys.executable, S1, "--slot", SLOT, *args], capture_output=True, text=True, timeout=240,
                         encoding="utf-8", errors="replace")
    return (out.stdout + out.stderr).strip()


def check(name, ok, detail=""):
    print("%s  %s  %s" % ("PASS" if ok else "FAIL", name, detail))
    if not ok:
        failures.append(name)


def renderers(name, rect):
    args = ["find"] + ([name] if name else []) + ["--kind", "renderer", "--rect", *map(str, rect), "-n", "80"]
    text = s1(*args)
    found = []

    def walk(node):
        if isinstance(node, dict):
            if "path" in node and "bounds" in node:
                found.append(node)
            for value in node.values():
                walk(value)
        elif isinstance(node, list):
            for value in node:
                walk(value)

    try:
        walk(json.loads(text[text.index("{"):text.rindex("}") + 1]))
    except ValueError as error:
        check("find %s answered" % (name or "all"), False, "%s %s" % (error, text[-300:]))
    for r in found:
        print("    ", r["path"], "enabled" if r.get("enabled") else "off", "center", r["bounds"]["center"],
              "size", r["bounds"]["size"], "batched", r.get("staticBatched"))
    return found


def keep(text, label):
    try:
        raw = text[text.index("{"):text.rindex("}") + 1] if "{" in text else None
        path = json.loads(raw)["path"] if raw else text.splitlines()[-1].strip()
        dest = os.path.join(OUT, label + ".png")
        shutil.copy(path, dest)
        print("shot", dest)
    except Exception as error:
        check("shot " + label, False, "%s %s" % (error, text[-300:]))


def shoot(phase):
    for name, at, yaw in PLAYER_VIEWS:
        if phase == "before" and name.startswith("wing"):
            continue
        s1("tp", *map(str, at), "--yaw", str(yaw))
        time.sleep(1.5)
        keep(s1("shot"), "%s-player-%s" % (phase, name))
    for name, eye, target in FREE_VIEWS:
        keep(s1("cam", "shot", "--eye", *map(str, eye), "--target", *map(str, target), "--hud", "hide", "--sight", "off"),
             "%s-%s" % (phase, name))


os.makedirs(OUT, exist_ok=True)
s1("time", "1300")
shoot("before")
s1("time", "0800")
text = s1("run", "--until", "construction moved to|baseddiag: .*(not|no |unknown)", "--max-wait", "90000",
          "baseddiag site=ming.sweatshop phase ming.loading-dock:complete")
check("upgrade finished", "construction moved to" in text, text[-300:])
time.sleep(3)
s1("time", "1300")

print("----- north unit and stain")
north = [r for r in renderers("SM_AC", (-62, 140.5, -59.5, 142)) if "/SM_AC (1)/" in r["path"]]
check("north unit found and switched off", bool(north) and not any(r.get("enabled") for r in north), len(north))
stain = s1("log", "--grep", r"Rust 1 \(3\).*Remove: 1 renderers", "-n", "3")
check("north stain taken out", "Remove: 1 renderers" in stain, stain[-200:])
print("----- south unit: everything that draws at its new place on the east wall")
renderers("SM_AC", (-60.5, 135, -52, 146))
renderers(None, (-53.95, 140.0, -53.5, 141.0))
print("----- north unit: everything that draws at its new place")
renderers(None, (-61.2, 141.1, -60.2, 141.5))
shoot("after")
print(s1("log", "--grep", "relocated-room-ac|north-ac|changed no geometry|world state.*fail", "-n", "20"))
print("%d FAIL" % len(failures), failures)
sys.exit(1 if failures else 0)
