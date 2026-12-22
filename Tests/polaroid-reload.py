"""
In-game check that a polaroid on a wall keeps showing the photo (Based Content/MotelRoom/VanceNapPhoto, VancePaperSheet): after
it was hung, after the photo was taken again, after a save and a reload through the menu, and after a restart of the game.
Pictures go to Tests/out/polaroid-*.png for a person to look at. Every check prints PASS or FAIL.

Needs a Debug build of Based and a fresh test save 5. For the restart, stop and start the slot with its save kept
(session.ps1 -KeepSlot) and run with --restarted.

    python Tests/polaroid-reload.py [--slot mptest] [--save 5] [--restarted]
"""
import argparse
import importlib.util
import os
import time

_here = os.path.dirname(os.path.abspath(__file__))


def _load(name, file):
    spec = importlib.util.spec_from_file_location(name, os.path.join(_here, file))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


_juice = _load("sewer_juice", "sewer-juice.py")
_reload = _load("vance_reload", "vance-reload.py")
STAND, WALL = (51.1, -8.0, 73.4), (51.1, -7.7, 75.04)
NEAR, SHEET = (50.6, -8.0, 74.3), (50.48, -7.79, 75.05)


def shows(r, slot, name, wait=30):
    """The hung polaroid draws the photo of now; the photo is taken a few seconds after a load."""
    r.cmd("setpoliceignoreplayers true", wait=.4)
    _juice.look(slot, r, NEAR, SHEET)
    end, line = time.time() + wait, ""
    while time.time() < end:
        line = _juice.told(r, "papers", r"papers in the state") or ""
        if "polaroid picture photo" in line:
            break
        time.sleep(3)
    r.check("%s: the hung polaroid shows the photo" % name, "polaroid picture photo" in line, line[-120:])
    time.sleep(1)
    r.shot("polaroid-" + name)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--save", type=int, default=5)
    ap.add_argument("--restarted", action="store_true")
    a = ap.parse_args()
    r = _juice.Run(a.slot)
    if a.restarted:
        shows(r, a.slot, "restarted")
        return r.summary()
    r.cmd("setpoliceignoreplayers true", wait=.4)
    r.cmd("setowned seweroffice", wait=2.5)
    # The King guards this office and would kill the player in front of the picture.
    r.cmd(_juice.SITE + "sewerking", wait=1.0)
    r.cmd("sethealth 100", wait=.5)
    r.cmd("clearinventory", wait=.6)
    r.cmd("baseddiag site=motelroom trip polaroid photo", wait=2.0)
    _juice.hang(r, a.slot, _juice.POLAROID, STAND, WALL, "polaroid")
    shows(r, a.slot, "hung")
    r.cmd("baseddiag site=motelroom trip polaroid photo", wait=2.0)
    shows(r, a.slot, "taken-again", 4)
    _, ok = _reload.reload(r, a.save)
    r.check("save and reload through the menu", ok)
    shows(r, a.slot, "reloaded")
    return r.summary()


if __name__ == "__main__":
    raise SystemExit(main())
