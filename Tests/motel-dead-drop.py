"""
The vanilla dead drop "Behind motel office" is Mr. Vance's stash (MotelVance.DeadDrop). Before his trade opens it must
react like any other dead drop; after it opens it is his stash. The player stands beside the box and presses interact
through the bridge (the game's own InteractableObject path), which refuses a disabled interactable just as the game does.
The storage menu's own title and subtitle labels are read back while it is open. Prints PASS/FAIL per check and saves a
shot of each open menu.

    pwsh -File Workspace/tools/session/session.ps1 -Build _wt-Based-<topic> -NoApp
    python _wt-Based-<topic>/Tests/motel-dead-drop.py --slot mptest2 [--unlock] [--shots <folder>]

--unlock opens Mr. Vance's trade (baseddiag secret supplier) after the locked checks and checks the stash side. It changes
the save in the slot; save 5 is a fresh template copy on every session.ps1 start.
"""
import argparse
import os
import re
import shutil
import subprocess
import sys
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "Workspace", "tools", "bridge"))
from s1 import Game  # noqa: E402

DIAG = "baseddiag site=motelroom secret deaddrop"
DROP = "Deaddrops/Behind motel office"
STAND = (-67.0, 1.2, 77.2)
LINE = re.compile(r"motel dead drop: mode=.*")


class Run:
    def __init__(self, slot, shots):
        for stream in (sys.stdout, sys.stderr):
            stream.reconfigure(encoding="utf-8", errors="replace")
        self.g = Game(slot)
        self.slot = slot
        self.shots = shots
        self.failed = 0

    def check(self, name, ok, detail=""):
        print("%s %s%s" % ("PASS" if ok else "FAIL", name, "  - " + str(detail)[-400:].replace("\n", " ") if detail else ""), flush=True)
        if not ok:
            self.failed += 1
        return ok

    def text(self, command, until):
        answer = self.g.run(command, until=until, max_wait_ms=20000) or {}
        return "\n".join(str(l.get("text", "")) for l in (answer.get("result") or {}).get("lines", []))

    def state(self, close=False):
        out = self.text(DIAG + (" close" if close else ""), r"motel dead drop: mode=")
        m = LINE.search(out)
        return m.group(0) if m else "(no state line) " + out[-300:]

    def shot(self, label):
        r = self.g.call("screenshot", {}, timeout_ms=15000) or {}
        path = (r.get("result") or r).get("path")
        if self.shots and path and os.path.isfile(path):
            os.makedirs(self.shots, exist_ok=True)
            target = os.path.join(self.shots, "motel-dead-drop-%s.png" % label)
            shutil.copy(path, target)
            print("  shot %s" % target, flush=True)

    def side(self, label, unlocked, mode, title, subtitle):
        before = self.state()
        self.check("%s: Mr. Vance unlocked=%s" % (label, unlocked), "vance unlocked=%s" % unlocked in before, before)
        self.check("%s: mode is '%s'" % (label, mode), "mode=%s," % mode in before, before)
        self.g.call("teleport", {"x": STAND[0], "y": STAND[1], "z": STAND[2]}, timeout_ms=8000)
        time.sleep(1.2)
        r = self.g.call("interact", {"query": DROP}, timeout_ms=8000) or {}
        self.check("%s: the box reacts to interact" % label, bool(r.get("ok")), r)
        time.sleep(1.5)
        opened = self.state()
        self.check("%s: storage menu shows '%s'" % (label, title), re.search(r"menu open '%s' / '%s" % (re.escape(title), subtitle), opened) is not None, opened)
        self.shot(label)
        closed = self.state(close=True)
        self.check("%s: storage menu closes" % label, "menu closed" in closed, closed)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest2")
    ap.add_argument("--unlock", action="store_true")
    ap.add_argument("--shots", default="")
    a = ap.parse_args()
    ready = subprocess.run([sys.executable, os.path.join(ROOT, "Workspace", "tools", "bridge", "s1.py"), "--slot", a.slot,
                            "wait-ready", "--timeout", "300"])
    if ready.returncode != 0:
        print("FAIL the game in %s is not in a loaded save" % a.slot)
        return 1
    time.sleep(3)
    run = Run(a.slot, a.shots)
    # Locked: a plain dead drop, titled like the others, subtitled with its own name.
    run.side("locked", False, "dead drop", "Dead Drop", "Behind motel office")
    if a.unlock:
        run.text("baseddiag site=motelroom secret supplier", r"trade opened|Exception")
        time.sleep(2.5)
        run.side("unlocked", True, "stash", "Mr. Vance's Stash", "You owe Mr. Vance")
    print("\n===== %s" % ("ALL PASS" if run.failed == 0 else "%d FAIL" % run.failed))
    return 1 if run.failed else 0


if __name__ == "__main__":
    sys.exit(main())
