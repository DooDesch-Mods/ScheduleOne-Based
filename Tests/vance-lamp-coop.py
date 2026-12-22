"""
In-game check that a second player sees the flashlight fail down at Mr. Vance's (Based Content/MotelRoom/VanceLamp): one
player goes down with the phone's lamp on, the other one has to see it dip, go out and come back on upstairs. Both ways,
host watching the client and client watching the host. Drives two running test slots in one lobby. Every check prints PASS
or FAIL.

Needs a Debug build of Based and MapExpansions in both slots, the client joined (Workspace/tools/session/duo.ps1 -Join).

    python _wt-Based-x/Tests/vance-lamp-coop.py [--host mptest] [--client mptest2]
"""
import argparse
import importlib.util
import os
import re
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("vance_lamp", os.path.join(_here, "vance-lamp.py"))
_lamp = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_lamp)
Run, lamp, go, switch, SITE = _lamp.Run, _lamp.lamp, _lamp.go, _lamp.switch, _lamp.SITE


def seen(r):
    """The other player's lamp as this one sees it: on or off, the light's strength, the flame's course."""
    state, light, mood = (lamp(r).get("other") or "none/-1/none").split("/")
    return state, float(light), mood


def watch(r, seconds, until):
    row, end = [], time.time() + seconds
    while time.time() < end:
        row.append(seen(r))
        if until(row[-1]):
            break
    return row


def pair(name, doer, doer_slot, viewer, viewer_slot):
    go(viewer, viewer_slot, name + " (watching)", _lamp.ROOM, False)
    go(doer, doer_slot, name, _lamp.ROOM, False)
    switch(doer, True)
    row = watch(viewer, 8, lambda s: s[0] == "on")
    full = row[-1]
    viewer.check(name + ": the lamp is seen upstairs", full[0] == "on" and full[1] > 0, full)
    go(doer, doer_slot, name, _lamp.CELLAR, True)
    row = watch(viewer, 25, lambda s: s[0] == "off")
    lit = [s[1] for s in row if s[0] == "on"]
    viewer.check(name + ": it is seen dipping", bool(lit) and min(lit) < full[1] * .6, (full, min(lit) if lit else None))
    viewer.check(name + ": it is seen going out", row[-1][0] == "off", row[-1])
    go(doer, doer_slot, name + " up", _lamp.ROOM, False)
    row = watch(viewer, 8, lambda s: s[0] == "on" and abs(s[1] - full[1]) < .01)
    viewer.check(name + ": it is seen burning full again", row[-1][0] == "on" and abs(row[-1][1] - full[1]) < .01, (full, row[-1]))
    switch(doer, False)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--host", default="mptest")
    ap.add_argument("--client", default="mptest2")
    a = ap.parse_args()
    host, client = Run(a.host), Run(a.client)
    marks = [(host, host.mark()), (client, client.mark())]
    host.cmd("setowned motelroom", wait=.6)
    host.cmd(SITE + "phase cellar:complete", wait=6.0)
    pair("client's lamp", client, a.client, host, a.host)
    pair("host's lamp", host, a.host, client, a.client)
    for run, mark in marks:
        trouble = [l for l in run.lines(mark) if re.search(_lamp.TROUBLE, l)]
        run.check("no errors in the log", not trouble, trouble[:4])
    return max(host.summary(), client.summary())


if __name__ == "__main__":
    sys.exit(main())
