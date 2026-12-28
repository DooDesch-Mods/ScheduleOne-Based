"""
In-game check: a save with the dug motel cellar and both sewer rooms loads complete, and one world state that fails
does not take Mr. Vance and the dug cellar with it.

Needs a Debug build of Based (`baseddiag`), MapExpansions and save 5 in a running test slot:

    pwsh -File Workspace/tools/session/session.ps1 -Build _wt-Based-<topic>,MapExpansions -NoApp \
        -Check _wt-Based-<topic>/Tests/failed-state.py

The script builds the motel cellar and the sewer rooms, saves and loads that save twice: once as it is, once with the
sewer room's world state forced to fail (`baseddiag failstate`). Checks, each PASS or FAIL:
  load: states     no world state fails on a plain load
  load: liner      the dug cellar walls and ceiling stand
  load: vance      Mr. Vance stands in the cellar
  failed: told     the forced failure is logged
  failed: liner    the dug cellar walls and ceiling still stand
  failed: vance    Mr. Vance is still there
  failed: refused  a save is refused
  after: saves     with the failure off, the save loads and saves again
Screenshots of the cellar go to Tests/out/.
"""
import importlib.util
import json
import os
import re
import shutil
import subprocess
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("unreadable_save", os.path.join(_here, "unreadable-save.py"))
_us = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_us)
_rpc = _us._rpc

TARGET = "based_sewer_room"
S1 = os.path.join(_rpc._bridge(), "s1.py")
VIEWS = {
    "cellar": ((-71.2, -1.2, 79.0), (-71.5, -0.5, 85.0)),
    "corner": ((-70.0, -1.2, 82.2), (-72.55, -1.9, 85.86)),
}


def s1(run, *args):
    done = subprocess.run([sys.executable, S1, "--slot", run.g.slot, *args], capture_output=True, text=True,
                          encoding="utf-8", errors="replace")
    return done.stdout


def shots(run, prefix):
    os.makedirs(_rpc.OUT, exist_ok=True)
    for name, (eye, target) in VIEWS.items():
        out = s1(run, "cam", "shot", "--eye", *map(str, eye), "--target", *map(str, target))
        found = re.search(r'"path"\s*:\s*"([^"]+)"', out)
        path = json.loads('"%s"' % found.group(1)) if found else ""
        if path and os.path.isfile(path):
            saved = os.path.join(_rpc.OUT, "failed-state-%s-%s.png" % (prefix, name))
            shutil.copyfile(path, saved)
            run.note("screenshot: " + saved)
        else:
            run.note("screenshot %s failed: %s" % (name, out.strip()[-200:]))
    s1(run, "cam", "release")


def liner(run):
    answer = run.g.call("find_world_objects", {"under": "Based_MotelCellarLiner", "kind": "renderer",
                                               "includeInactive": False, "limit": 50}, timeout_ms=30000)
    return len(((answer or {}).get("result") or {}).get("objects") or [])


def content(run):
    count = liner(run)
    run.check("liner", count > 0, "%d active renderers under Based_MotelCellarLiner" % count)
    lines = run.cmd("baseddiag site=motelroom secret vance", wait=3.0)
    text = next((l for l in lines if "shown=" in l), lines[-1] if lines else "no answer")
    run.check("vance", "shown=True, placed=True" in text, text.strip()[-240:])


def reload_save(run):
    _us.menu(run)
    mark = run.mark()
    _us.load(run)
    time.sleep(5)
    run.cmd("settime 2100", wait=2.0)
    return mark


def main():
    run = _rpc.Run(os.environ.get("S1_SLOT") or sys.argv[1])
    run.cmd("setowned motelroom", wait=2.0)
    run.cmd("setowned seweroffice", wait=2.0)
    run.cmd("baseddiag site=motelroom phase complete cellar", wait=15.0)
    run.cmd("baseddiag site=seweroffice phase complete room", wait=15.0)
    _, lines = _us.save(run)
    if not run.check("built and saved", not any("Save blocked" in l for l in lines), lines[-3:]):
        return run.summary()

    mark = reload_save(run)
    run.prefix = "load: "
    failed = [l for l in run.lines(mark) if "applying world state" in l]
    run.check("states", not failed, failed[0].strip()[-300:] if failed else "no failed world state")
    content(run)
    shots(run, "load")

    run.cmd("baseddiag failstate " + TARGET, wait=1.0)
    mark = reload_save(run)
    run.prefix = "failed: "
    told = run.wait_line(mark, r"applying world state %s/.*Forced by baseddiag failstate" % TARGET, timeout=20)
    run.check("told", bool(told), told.strip()[-200:] if told else "no forced failure logged")
    content(run)
    shots(run, "forced")
    _, lines = _us.save(run)
    blocked = next((l.strip()[-200:] for l in lines if "Save blocked" in l), "")
    run.check("refused", bool(blocked), blocked or lines[-3:])

    run.cmd("baseddiag failstate off", wait=1.0)
    reload_save(run)
    run.prefix = "after: "
    _, lines = _us.save(run)
    bad = [l for l in lines if "Save blocked" in l]
    run.check("saves", not bad, bad[:1] or "saved")
    return run.summary()


if __name__ == "__main__":
    sys.exit(main())
