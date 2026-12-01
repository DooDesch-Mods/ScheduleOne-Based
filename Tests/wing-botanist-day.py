"""
In-game check: Botanists keep working the pots in the finished Sweatshop wing after a night's sleep and after a
reload, not only on the day the wing was finished.

A player report: the wing worked for a day, then the Botanists answered "There's nothing for me to do right now."
for every pot in the wing while the old bay kept working. The game hands a Botanist a pot only when
NavMeshUtility.GetReachableAccessPoint finds an access point inside the property bounds that its path reaches, so
each phase reads that verdict for every pot (`mxreach sweatshop`) and then watches the Botanists harvest.

Phases: the day the layout is built, the morning after `forcesleep`, and (with --reload) the same save loaded again.

Needs Debug builds of MapExpansions (`mxreach`) and Based in a running test slot whose wing is finished, for example
template `mrmonkey-dock`:

    pwsh -File Workspace/tools/session/session.ps1 -Profile main -Build _wt-MapExpansions-<topic>,_wt-Based-<topic> -Mods ActuallyWorkingEmployees -Template mrmonkey-dock -NoApp
    python _wt-Based-<topic>/Tests/wing-botanist-day.py [--slot mptest] [--minutes 3] [--reload] [--no-setup]

Prints PASS or FAIL per check and a summary line.
"""
import argparse
import importlib.util
import os
import re
import sys
import time

_spec = importlib.util.spec_from_file_location("botanist_pots", os.path.join(os.path.dirname(os.path.abspath(__file__)), "botanist-pots.py"))
bp = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(bp)

EMPLOYEE = re.compile(r"mxreach: employee (\w+) \((\w+)\) at")
ITEM = re.compile(r"mxreach:   (\w+) at \(([-\d.]+), ([-\d.]+), ([-\d.]+)\)( on expansion tiles)?: vanilla reach (yes|NO)")
POINT = re.compile(r"mxreach:     point \d+ at .*?: bounds (in|OUT), .*path (yes|NO)")
TILES = re.compile(r"mxreach:   (\d+) expansion tiles: (\d+) outside the bounds, (\d+) without a path")


def reach(run):
    """Per Botanist: wing pots the game would hand out, wing pots it would not, and why (bounds or path)."""
    out = {}
    who = None
    last = None
    for line in run.lines("mxreach %s" % bp.CODE, max_wait_ms=30000):
        m = EMPLOYEE.search(line)
        if m:
            who = m.group(1) if m.group(2) == "Botanist" else None
            if who:
                out[who] = {"wing_yes": 0, "wing_no": 0, "old_yes": 0, "old_no": 0, "why": {}, "tiles_out": None}
            continue
        if not who:
            continue
        m = ITEM.search(line)
        if m:
            last = None
            if m.group(1) != bp.POT:
                continue
            key = ("wing_" if m.group(5) else "old_") + ("yes" if m.group(6) == "yes" else "no")
            out[who][key] += 1
            last = key
            continue
        m = POINT.search(line)
        if m and last and last.endswith("_no"):
            reason = "bounds OUT" if m.group(1) == "OUT" else ("no path" if m.group(2) == "NO" else "other")
            out[who]["why"][reason] = out[who]["why"].get(reason, 0) + 1
            continue
        m = TILES.search(line)
        if m:
            out[who]["tiles_out"] = int(m.group(2))
    return out


def phase(run, label, minutes, results):
    # The harvest count reads the trace's lines; a load turns the trace off again.
    run.lines("mxreach trace on")
    seen = reach(run)
    for name, r in sorted(seen.items()):
        print("  %s %s: wing pots reachable %d, not %d %s; old pots reachable %d, not %d; wing tiles outside the bounds %s"
              % (label, name, r["wing_yes"], r["wing_no"], r["why"] or "", r["old_yes"], r["old_no"], r["tiles_out"]), flush=True)
    run.check("%s: a Botanist is measured" % label, bool(seen), ", ".join(seen) or "none")
    for name, r in sorted(seen.items()):
        run.check("%s: %s reaches every wing pot" % (label, name), r["wing_yes"] > 0 and r["wing_no"] == 0,
                  "%d reachable, %d not %s" % (r["wing_yes"], r["wing_no"], r["why"] or ""))
        run.check("%s: the wing tiles lie inside the Sweatshop bounds for %s" % (label, name), r["tiles_out"] == 0,
                  "%s outside" % r["tiles_out"])
    run.pot_states("%s at the start" % label)
    print("  " + run.ripen(), flush=True)
    history, crossings, first, pots, loops = run.watch(minutes)
    names = list(seen)
    for name in names:
        harvests = sum(n for full, n in run.harvests.items() if full.split(" ")[0] == name)
        issue = run.issues.get(name, "")
        full = "destination is full" in issue
        results.append((label, name, harvests, issue))
        run.check("%s: %s harvests in the wing, or waits with the game's 'destination is full' issue" % (label, name),
                  harvests >= 2 or full, "%d harvests in %.1f min, issues: %s" % (harvests, minutes, issue or "none"))
        # With every drying rack full the game lists each ready pot as "destination is full" and then says "nothing to
        # do"; only a "nothing to do" without that reason is the reported fault.
        run.check("%s: %s does not say 'nothing to do' while wing pots are ready" % (label, name),
                  "nothing for me to do" not in issue or full or (pots is not None and pots[3] == 0),
                  "issues: %s, pots %s" % (issue or "none", pots))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--minutes", type=float, default=3)
    ap.add_argument("--save", type=int, default=5)
    ap.add_argument("--reload", action="store_true", help="also save, load the save again and check a third time")
    ap.add_argument("--only-reload", action="store_true", help="skip day 1 and the sleep, check only after a reload")
    ap.add_argument("--no-setup", action="store_true")
    args = ap.parse_args()
    run = bp.Run(args.slot)
    if not args.no_setup:
        run.setup()
    results = []
    if not args.only_reload:
        phase(run, "day 1", args.minutes, results)
        sleep = run.lines("forcesleep", max_wait_ms=20000)
        print("  forcesleep: " + (next((l for l in sleep if "leep" in l), "no sleep line")), flush=True)
        time.sleep(40)
        run.lines("settime 0800")
        phase(run, "after sleep", args.minutes, results)

    if args.reload or args.only_reload:
        run.g.call("save_now", {}, timeout_ms=60000)
        time.sleep(3)
        # A save loads only from the menu; in game the bridge answers BUSY.
        run.g.call("return_to_menu", {}, timeout_ms=60000)
        time.sleep(8)
        accepted = None
        for attempt in range(6):
            reply = run.g.call("load_save", {"slot": args.save}, timeout_ms=60000)
            if reply and reply.get("ok") and ((reply.get("result") or {}).get("loading")):
                accepted = reply
                break
            print("      load_save attempt %d not accepted: %s" % (attempt + 1, reply), flush=True)
            time.sleep(5)
        run.check("reload: the save loads again", accepted is not None, str(accepted or reply)[:200])
        ready, last = run.g.wait_ready(timeout=600, interval=5, say=lambda s: None)
        run.check("reload: the game is ready", ready, str(last)[:200])
        time.sleep(20)
        run.lines("settime 0800")
        phase(run, "after reload", args.minutes, results)
    return run.summary()


if __name__ == "__main__":
    sys.exit(main())
