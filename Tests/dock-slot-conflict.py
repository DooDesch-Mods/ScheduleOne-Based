"""
In-game check: the Sweatshop loading dock meets a dock slot that another mod already took (Nexus report, error
"dock index 0 must append at 1; existing delivery indices cannot move").

The run plays the other mod with MapExpansions' dev command `mxdock squat`, which appends an inactive dock copy to the
Sweatshop under a root named after a loaded mod. Then it orders the dock and sleeps one night.

--before   the build without the fix: the dock's world state fails, Based pauses the build and blocks saving.
default    the build with the fix: the dock alone is left out, a warning and a notice name the other mod, saving and the
           wing stay on, the build plan undoes the dock for its $1500 refund, and once the slot is free the dock is
           ordered again and stands in slot 1 after a reload.

Needs Debug builds of MapExpansions and Based in a running test slot whose wing and dock are finished, for example
template `mrmonkey-dock`:

    pwsh -File Workspace/tools/session/session.ps1 -Slot mptest2 -Profile main -Build _wt-MapExpansions-<topic>,_wt-Based-<topic>,ActuallyWorkingEmployees -Template mrmonkey-dock -NoApp
    python _wt-Based-<topic>/Tests/dock-slot-conflict.py --slot mptest2 [--before] [--holder Personnel]

Prints PASS or FAIL per check and a summary line.
"""
import argparse
import importlib.util
import json
import os
import re
import sys
import time

_spec = importlib.util.spec_from_file_location("botanist_pots", os.path.join(os.path.dirname(os.path.abspath(__file__)), "botanist-pots.py"))
bp = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(bp)

DOCK = "ming.loading-dock"
PRICE = 1500
DOCK_LINE = re.compile(r"mxproperty: dock (\d+) '([^']+)'")
TILES = re.compile(r"mxreach:   (\d+) expansion tiles: (\d+) outside the bounds, (\d+) without a path")
EMPLOYEE = re.compile(r"mxreach: employee (\w+) \((\w+)\) at")
REFUND = re.compile(r"Undo refund of (\d+) for \S+ paid in cash: (-?[\d,]+(?:\.\d+)?) -> (-?[\d,]+(?:\.\d+)?)")
# The answer in the game's language: English or German.
REFUNDED = ("refunded in cash", "bar erstattet")


def state_file(run, save):
    """The slot's own save folder, under the Goldberg steam id the slot table gives it."""
    sys.path.insert(0, os.path.join(os.path.dirname(bp._bridge()), "slots"))
    import slots
    steam = slots.SLOTS[run.g.slot]["steamid"]
    path = os.path.join(os.environ["USERPROFILE"], "AppData", "LocalLow", "TVGS", "Schedule I", "Saves", steam,
                        "SaveGame_%d" % save, "Modded", "Saveables", "BasedSave", "based_state.json")
    if not os.path.isfile(path):
        raise SystemExit("[dock-slot-conflict] %s not found" % path)
    return path


def dock_state(path):
    with open(path, encoding="utf-8") as f:
        data = json.load(f)
    return next((u for u in data["State"]["Upgrades"] if u["UpgradeId"] == DOCK), None), data


def reset_dock(path):
    """The save as it was before the dock was ordered: stage 0, nothing paid, the order gone."""
    upgrade, data = dock_state(path)
    upgrade.update({"Stage": 0, "CompletedCycles": 0, "RightsPaid": 0, "ConstructionPaid": 0, "LastSleepCycle": 0, "Tips": 0,
                    "RainDelayed": False, "RainDelayedCycle": 0})
    data["State"]["Purchases"] = [p for p in data["State"]["Purchases"] if p["Command"]["UpgradeId"] != DOCK]
    with open(path, "w", encoding="utf-8") as f:
        json.dump(data, f, indent=2)


def load(run, save):
    run.g.call("return_to_menu", {}, timeout_ms=60000)
    time.sleep(8)
    for attempt in range(6):
        reply = run.g.call("load_save", {"slot": save}, timeout_ms=60000)
        result = (reply or {}).get("result") or {}
        if reply and reply.get("ok") and result.get("loading"):
            break
        print("      load_save attempt %d not accepted: %s" % (attempt + 1, reply), flush=True)
        time.sleep(5)
    else:
        return False
    ready, last = run.g.wait_ready(timeout=600, interval=5, say=lambda s: None)
    if ready:
        time.sleep(20)
    return ready


def docks(run):
    return [(int(m.group(1)), m.group(2)) for m in (DOCK_LINE.search(l) for l in run.lines("mxproperty %s" % bp.CODE)) if m]


def since(run, mark):
    with open(run.log_file(), encoding="utf-8", errors="replace") as f:
        f.seek(mark)
        return f.read().splitlines()


def mark(run):
    return os.path.getsize(run.log_file())


def night(run):
    """Orders the dock and sleeps one cycle; the log lines of both."""
    start = mark(run)
    bought = run.lines("baseddiag buy construction %s" % DOCK)
    run.check("the dock order is accepted", any("buy construction for %s: accepted" % DOCK in l for l in bought),
              next((l.strip()[:160] for l in bought if "baseddiag: buy" in l), "no buy line"))
    run.lines("baseddiag advance", max_wait_ms=20000)
    time.sleep(15)
    return since(run, start)


def save(run, path):
    before = os.path.getmtime(path)
    start = mark(run)
    reply = run.g.call("save_now", {}, timeout_ms=60000)
    time.sleep(6)
    lines = since(run, start)
    blocked = next((l.strip()[:200] for l in lines if "Save blocked" in l), "")
    return bool(reply and reply.get("ok")), blocked, os.path.getmtime(path) > before


def reach(run):
    tiles, botanists = None, []
    for line in run.lines("mxreach %s" % bp.CODE, max_wait_ms=30000):
        m = EMPLOYEE.search(line)
        if m:
            botanists.append(m.group(1))
        m = TILES.search(line)
        if m and tiles is None:
            tiles = (int(m.group(1)), int(m.group(2)))
    return tiles, botanists


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--save", type=int, default=5)
    ap.add_argument("--before", action="store_true", help="expect the failure of the build without the fix")
    ap.add_argument("--holder", default="Personnel", help="a loaded mod's name for the squatting dock's root")
    args = ap.parse_args()
    run = bp.Run(args.slot)
    path = state_file(run, args.save)

    # A save from before the dock was ordered.
    run.g.call("return_to_menu", {}, timeout_ms=60000)
    time.sleep(8)
    reset_dock(path)
    run.check("setup: the save loads with the dock not yet ordered", load(run, args.save), path)
    found = docks(run)
    run.check("setup: the Sweatshop has no dock", found == [], str(found))

    squat = run.lines("mxdock squat %s %s" % (bp.CODE, args.holder))
    found = docks(run)
    run.check("setup: another mod's dock takes slot 0", len(found) == 1 and args.holder in found[0][1],
              "%s; %s" % (found, next((l.strip()[:160] for l in squat if "mxdock" in l), "no squat line")))
    run.lines("changecash %d" % (PRICE * 2))

    lines = night(run)
    # The world state's own failure; the fixed build quotes the same reason in its warning, which is not a failure.
    failed = next((l.strip()[:240] for l in lines if "based_ming_dock/complete' failed" in l), "")

    if args.before:
        run.check("before: the dock's world state fails with the slot error", "must append at" in failed, failed or "no failure line")
        ok, blocked, written = save(run, path)
        run.check("before: saving is blocked", bool(blocked) and not written, blocked or "no 'Save blocked' line, file written %s" % written)
        return run.summary()

    run.check("the dock's world state does not fail", not failed, failed or "no failure line")
    mx = next((l.strip() for l in lines if "stands without its loading dock" in l and "property extension" in l), "")
    run.check("MapExpansions warns and names the other mod", bool(mx) and args.holder in mx, mx[:260] or "no MapExpansions warning")
    based = next((l.strip() for l in lines if "[Based]" in l and "stands without its loading dock" in l), "")
    run.check("Based warns with the build's name and the other mod", bool(based) and args.holder in based, based[:260] or "no Based warning")
    shown = next((l.strip() for l in lines if "Missing part notice shown" in l), "")
    run.check("the notice is shown", bool(shown), shown[:200] or "no notice line")

    skipped = run.lines("baseddiag skipped")
    count = next((l.strip() for l in skipped if "skipped part(s) on" in l), "")
    run.check("baseddiag lists the left-out dock", "baseddiag: 1 skipped part(s)" in count, count or "no count line")

    tiles, botanists = reach(run)
    run.check("the wing stands inside the Sweatshop bounds", tiles is not None and tiles[0] > 0 and tiles[1] == 0, str(tiles))
    run.check("the workers are measured in the Sweatshop", bool(botanists), ", ".join(botanists) or "none")

    ok, blocked, written = save(run, path)
    upgrade, _ = dock_state(path)
    run.check("saving works", ok and not blocked and written, blocked or "bridge ok %s, file written %s" % (ok, written))
    run.check("the save holds the dock as finished", upgrade and upgrade["Stage"] == 3 and upgrade["ConstructionPaid"] == PRICE, str(upgrade))

    start = mark(run)
    undo = run.lines("baseddiag undo %s" % DOCK)
    lines = undo + since(run, start)
    said = next((l.strip() for l in undo if "baseddiag: undo" in l), "")
    run.check("the undo answers with the refund", any(t in said for t in REFUNDED), said[:200] or "no undo line")
    refund = next((REFUND.search(l) for l in lines if REFUND.search(l)), None)
    if refund:
        before, after = (float(x.replace(",", "")) for x in refund.group(2, 3))
        run.check("the refund adds $%d cash" % PRICE, int(refund.group(1)) == PRICE and abs(after - before - PRICE) < 0.5,
                  "%s -> %s" % (before, after))
    else:
        run.check("the refund adds $%d cash" % PRICE, False, "no refund line")
    skipped = run.lines("baseddiag skipped")
    count = next((l.strip() for l in skipped if "skipped part(s) on" in l), "")
    run.check("nothing is left out after the undo", "baseddiag: 0 skipped part(s)" in count, count or "no count line")
    ok, blocked, written = save(run, path)
    upgrade, _ = dock_state(path)
    run.check("the save holds the dock as not ordered", ok and not blocked and upgrade and upgrade["Stage"] == 0 and upgrade["ConstructionPaid"] == 0,
              "%s %s" % (blocked, upgrade))

    freed = run.lines("mxdock free %s" % bp.CODE)
    run.check("the other mod's dock is gone", docks(run) == [], next((l.strip()[:160] for l in freed if "mxdock" in l), "no free line"))
    lines = night(run)
    failed = next((l.strip()[:240] for l in lines if "failed" in l and "based_ming_dock" in l), "")
    left = next((l.strip()[:240] for l in lines if "stands without its loading dock" in l), "")
    run.check("ordered again, the dock stands", not failed and not left, failed or left or "no failure line")
    found = docks(run)
    run.check("the dock takes slot 0 once", len(found) == 1, str(found))

    ok, blocked, written = save(run, path)
    run.check("saving works with the dock", ok and not blocked and written, blocked or "bridge ok %s, file written %s" % (ok, written))
    run.check("reload: the save loads again", load(run, args.save))
    found = docks(run)
    run.check("reload: the dock stands once", len(found) == 1, str(found))
    return run.summary()


if __name__ == "__main__":
    sys.exit(main())
