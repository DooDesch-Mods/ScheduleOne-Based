"""
Screenshots for the dock slot conflict (ScheduleOne-Based#144): the notice that names the other mod, and the project
folder's plan page with the "Undo build" button.

Same slot and builds as dock-slot-conflict.py. Prints the path of each screenshot and PASS or FAIL per shot taken.

    python _wt-Based-wingwork/Tests/dock-slot-shots.py --slot mptest2 [--holder Personnel]
"""
import argparse
import importlib.util
import os
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("dock_slot_conflict", os.path.join(_here, "dock-slot-conflict.py"))
dc = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(dc)
bp = dc.bp


def shot(run, label):
    path = run.g.shot()
    run.check("shot: %s" % label, bool(path) and os.path.isfile(path), path or "no screenshot")
    return path


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--save", type=int, default=5)
    ap.add_argument("--holder", default="Personnel")
    args = ap.parse_args()
    run = bp.Run(args.slot)
    path = dc.state_file(run, args.save)

    run.g.call("return_to_menu", {}, timeout_ms=60000)
    time.sleep(8)
    dc.reset_dock(path)
    run.check("setup: the save loads with the dock not yet ordered", dc.load(run, args.save), path)
    run.lines("mxdock squat %s %s" % (bp.CODE, args.holder))
    run.lines("changecash %d" % (dc.PRICE * 2))
    run.lines("baseddiag buy construction %s" % dc.DOCK)
    run.lines("baseddiag advance", max_wait_ms=20000)
    # The notice stays 12 s; the sleep transition takes a few of them.
    time.sleep(3)
    shot(run, "the notice after the night")
    opened = run.lines("baseddiag folder open")
    print("  " + next((l.strip()[:200] for l in opened if "[Based]" in l), "no folder line"), flush=True)
    time.sleep(3)
    shot(run, "the plan page")
    return run.summary()


if __name__ == "__main__":
    sys.exit(main())
