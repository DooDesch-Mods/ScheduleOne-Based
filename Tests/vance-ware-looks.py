"""
Mr. Vance's wares in hand, in a rack and in the mixing station: their models wear textures made like their icons, and
Wall Sweat pours its own colour into the station's jug. Prints PASS/FAIL per check and saves the shots.

Needs a running game with Based (Debug) in a save with a storage rack and a basic mixing station somewhere; the
commands pick the nearest of each.

    python _wt-Based-vance-looks/Tests/vance-ware-looks.py --slot mptest4 --shots _drafts/based-vance-looks/after
"""
import argparse
import os
import re
import shutil
import subprocess
import sys
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
S1 = os.path.join(ROOT, "Workspace", "tools", "bridge", "s1.py")
SITE = "site=motelroom"
IDS = ("based_wallsweat", "based_spoondust", "based_cavecandy")


class Run:
    def __init__(self, slot, shots):
        self.slot = slot
        self.shots = shots
        self.failed = 0
        os.makedirs(shots, exist_ok=True)

    def s1(self, *args):
        p = subprocess.run([sys.executable, S1, "--slot", self.slot, *args], capture_output=True, text=True, encoding="utf-8", errors="replace")
        out = (p.stdout or "") + (p.stderr or "")
        if p.returncode != 0:
            print("info s1 %s exit %d: %s" % (" ".join(args), p.returncode, out.strip()[-300:]), flush=True)
        return out

    def run(self, command):
        return self.s1("run", command)

    def check(self, name, ok, detail=""):
        print("%s %s%s" % ("PASS" if ok else "FAIL", name, "" if ok else " | " + str(detail)[-400:].replace("\n", " ")), flush=True)
        if not ok:
            self.failed += 1
        return ok

    def keep(self, out, name):
        paths = re.findall(r"[A-Za-z]:[^\"\n]+?\.png", out)
        if not paths:
            self.check("shot " + name, False, out)
            return
        target = os.path.join(self.shots, name + ".png")
        shutil.copy(paths[-1].replace("\\\\", "\\"), target)
        print("shot %s" % target, flush=True)

    def shot(self, name):
        self.keep(self.s1("shot"), name)

    def cam(self, name, eye, target, fov="45"):
        self.keep(self.s1("cam", "shot", "--eye", *eye.split(), "--target", *target.split(), "--fov", fov, "--hud", "hide", "--sight", "off"), name)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--shots", required=True)
    a = ap.parse_args()
    run = Run(a.slot, os.path.abspath(a.shots))

    text = run.run("baseddiag %s secret wares" % SITE)
    for ware in IDS:
        run.check("%s retextured" % ware, re.search(r"%s \([^)]*\): retextured [1-9]\d*/\d+ material slots" % ware, text) is not None, text)
    run.check("wall sweat liquid tinted", re.search(r"based_wallsweat \([^)]*\): [^;]*liquid tinted on [1-9]", text) is not None, text)
    run.check("no ware model without its texture", "no material took the ware's texture" not in run.s1("log", "--grep", "no material took", "-n", "5"), "warning in log")

    run.s1("time", "1200")
    run.run("clearinventory")
    for ware in IDS:
        run.run("give %s 5" % ware)
    run.s1("tp", "-70.5", "0.8", "76.2")
    time.sleep(2)
    for slot, ware in enumerate(IDS):
        run.run("baseddiag hold %d" % slot)
        time.sleep(2.5)
        run.shot("hand-" + ware)
    run.run("baseddiag hold 8")

    text = run.run("baseddiag %s secret wares rack" % SITE)
    m = re.search(r"wares rack: 3/3 wares put into [^\r\n]* at \(([-\d.]+), ([-\d.]+), ([-\d.]+)\)", text)
    run.check("wares put into a rack", m is not None, text)
    if m:
        x, y, z = (float(v) for v in m.groups())
        run.s1("tp", str(x), str(y + 1), str(z + 2.5))
        time.sleep(3)
        run.keep(run.s1("cam", "rig", "--target", str(x), str(y + 0.9), str(z), "--radius", "1.8", "--height", "0.6", "--hud", "hide"), "rack")

    # A save with only Mk2 stations gets one swapped for a basic station, the only one that shows the station models.
    text = run.run("baseddiag %s secret wares station" % SITE)
    if "removed the Mk2" in text:
        time.sleep(3)
        run.check("basic station placed", "basic station placed" in run.s1("log", "--grep", "wares station: basic", "-n", "3"), text)
    for ware in IDS:
        text = run.run("baseddiag %s secret wares mix %s" % (SITE, ware))
        run.check("mixing task with %s" % ware, "task running" in text, text)
        time.sleep(3)
        run.shot("station-" + ware)
        run.run("baseddiag %s secret wares end" % SITE)
        time.sleep(2)

    print("vance-ware-looks: %d failed" % run.failed, flush=True)
    return 1 if run.failed else 0


if __name__ == "__main__":
    sys.exit(main())
