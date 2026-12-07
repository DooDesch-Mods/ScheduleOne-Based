"""
Save and load of the motel cellar (Secret D), three rounds of save, menu and load in one save slot:

  waiting   the cellar waits to be found after its nights and one missed rainy night: still waiting and not found after
            the load, with the same notice night
  building  the cellar half built (walls and stairs): still building in that phase, without state-cut errors
  story     the cellar finished, Mr. Vance told (story step 3), his trade open and the scare seen: story, trade, scare
            record and the employee limit come back, and the scare does not fire again

Needs Debug builds of Based and MapExpansions in a running test slot, on a save where the player owns the Motel Room
(save 5 of template `played`). Prints PASS/FAIL per check.

    python _wt-Based-secretd/Tests/motel-secret-save.py --slot mptest [--save 5]
"""
import argparse
import os
import re
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, _here)
import importlib.util  # noqa: E402

_spec = importlib.util.spec_from_file_location("motel_vance", os.path.join(_here, "motel-vance.py"))
_mv = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_mv)

SITE = _mv.SITE
CELLAR = _mv.CELLAR
NIGHTS = 3
SLEPT = r"one sleep cycle requested|Sleep skipped|Exception"
STATUS = re.escape("baseddiag: secret donna.motelroom/" + CELLAR) + \
    r": ready=(\w+), discovered=(\w+), stage=(\w+), noticeCycle=(-?\d+), story=(-?\d+), seenBy=(\d+)"
LIMIT = r"Employee limit of motelroom is now (\d+)|motelroom has (\d+) places for employees"
# Not trouble: MapExpansions' [dev] walk check (other mods' NPCs stuck anywhere on the map), its weather lookup while the
# old scene unloads on the way to the menu, and Based's Storage Unit summary with "0 failed".
TROUBLE = (r"\[Based\] (?![^\r\n]*\b0 failed\.)[^\r\n]*(Exception|could not|failed)"
           r"|\[MapExpansions\] (?!\[dev\] walk)(?![^\r\n]*old scene unloading)[^\r\n]*(Exception|failed|refused)")


def status(run):
    text = run.lines("baseddiag %s secret" % SITE, r"secret actions waiting|Exception")
    found = re.findall(STATUS, text)
    if not found:
        return None, text
    ready, discovered, stage, notice, story, seen = found[-1]
    return {"ready": ready, "discovered": discovered, "stage": stage, "notice": int(notice), "story": int(story), "seen": int(seen)}, text


def last_limit(text):
    values = [int(a or b) for a, b in re.findall(LIMIT, text)]
    return values[-1] if values else None


def reload(run, save):
    """Saves, goes to the menu and loads the same slot; returns the log mark taken before the save."""
    mark = run.mark()
    saved = run.g.call("save_now", {}, timeout_ms=60000)
    print("      save_now: %s" % (saved,), flush=True)
    run.g.call("return_to_menu", {}, timeout_ms=60000)
    time.sleep(8)
    for attempt in range(6):
        loaded = run.g.call("load_save", {"slot": save}, timeout_ms=60000)
        if loaded and loaded.get("ok") and (loaded.get("result") or {}).get("loading"):
            break
        print("      load_save attempt %d not accepted: %s" % (attempt + 1, loaded), flush=True)
        time.sleep(5)
    ready, last = run.g.wait_ready(timeout=300, say=lambda s: None)
    print("      wait-ready: %s, last log line: %s" % (ready, (last or "").strip()[-160:]), flush=True)
    # Based restores its state and applies the world after the save's objects; the status waits for that.
    run.wait_line(mark, r"Saved Based state[^\r\n]*restored", 60)
    time.sleep(5)
    return mark, bool(saved and saved.get("ok")) and bool(ready)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--save", type=int, default=5)
    args = parser.parse_args()
    run = _mv.Run(args.slot, "")

    # ---- waiting: found after the reveal nights, one rainy night missed ----
    text = run.lines("baseddiag %s phase dock:complete" % SITE, "construction moved to|Exception|not")
    run.check("enter dock:complete", "construction moved to" in text or "already" in text, text[-300:])
    run.lines("baseddiag rain dry", "baseddiag: rain|Exception")
    for _ in range(NIGHTS):
        run.lines("baseddiag advance", SLEPT, 60000)
    run.lines("baseddiag rain on", "baseddiag: rain|Exception")
    run.lines("baseddiag advance", SLEPT, 60000)
    run.lines("baseddiag rain off", "baseddiag: rain|Exception")
    before, text = status(run)
    run.check("waiting: cellar waits, not found, one notice", before is not None and before["ready"] == "True"
              and before["discovered"] == "False" and before["notice"] >= 0, before or text[-300:])
    mark, ok = reload(run, args.save)
    run.check("waiting: save and load", ok)
    after, text = status(run)
    run.check("waiting: still waits after the load, not found, same notice night", after is not None and before is not None
              and after["ready"] == "True" and after["discovered"] == "False" and after["notice"] == before["notice"],
              "before %s, after %s" % (before, after or text[-300:]))
    trouble = [m.group(0) for m in re.finditer(TROUBLE, run.since(mark))]
    run.check("waiting: no errors around the load", not trouble, trouble[:3])

    # ---- building: half built ----
    text = run.lines("baseddiag %s phase cellar:cellar-shell" % SITE, "construction moved to|Exception|not")
    run.check("enter cellar:cellar-shell", "construction moved to" in text, text[-300:])
    before, text = status(run)
    mark, ok = reload(run, args.save)
    run.check("building: save and load", ok)
    after, text = status(run)
    run.check("building: still building, found, after the load", after is not None and after["stage"] == "Constructing"
              and after["discovered"] == "True", "before %s, after %s" % (before, after or text[-300:]))
    phase = re.findall(r"world state: 'based_motel_annex' applied 'cellar-shell'", run.since(mark))
    run.check("building: the walls-and-stairs state comes back", bool(phase), run.since(mark)[-300:])
    trouble = [m.group(0) for m in re.finditer(TROUBLE, run.since(mark))]
    run.check("building: no errors around the load", not trouble, trouble[:3])

    # ---- story: finished, told, trade open, scare seen ----
    mark = run.mark()
    text = run.lines("baseddiag %s phase cellar:complete" % SITE, "construction moved to|Exception|not")
    run.check("enter cellar:complete", "construction moved to" in text, text[-300:])
    run.story(3)
    run.lines("baseddiag %s secret supplier" % SITE, r"trade opened|Exception")
    run.lines("baseddiag %s secret scare reset" % SITE, r"cellar scare:|Exception")
    run.tp(-70.6, -1.4, 77.0)
    scare = run.mark()
    run.tp(-73.45, -1.4, 79.0)
    recorded = run.wait_line(scare, r"One-time event of [^\r\n]*recorded for [^\r\n]*", 10)
    run.tp(-70.6, -1.4, 77.0)
    time.sleep(4)
    before, text = status(run)
    limit_before = last_limit(run.since(mark))
    vance = run.vance()
    run.check("story: told, trade open, scare recorded", before is not None and before["story"] == 3 and before["seen"] >= 1
              and bool(recorded) and "contact unlocked=True" in vance, "%s | %s" % (before, vance[-200:]))
    mark, ok = reload(run, args.save)
    run.check("story: save and load", ok)
    after, text = status(run)
    run.check("story: step 3 and the scare record come back", after is not None and after["story"] == 3 and after["stage"] == "Complete"
              and before is not None and after["seen"] == before["seen"], "before %s, after %s" % (before, after or text[-300:]))
    ok, vance = run.wait_vance(r"shown=True, placed=True", 60)
    run.check("story: Vance back in his corner", ok, vance[-300:])
    run.check("story: his trade stays open", "contact unlocked=True" in vance, vance[-300:])
    limit_after = last_limit(run.since(mark))
    run.check("story: employee limit with the cellar's place comes back", limit_before is not None and limit_after == limit_before,
              "before %s, after %s" % (limit_before, limit_after))
    run.tp(-70.6, -1.4, 77.0)
    scare = run.mark()
    run.tp(-73.45, -1.4, 79.0)
    time.sleep(4)
    run.tp(-70.6, -1.4, 77.0)
    run.check("story: no scare again after the load", "Cellar scare played" not in run.since(scare), run.since(scare)[-300:])
    known = re.search(r"Cellar scare: \S+ had it already in this save", run.since(mark))
    run.check("story: the scare knows it was seen", bool(known), run.since(mark)[-300:])
    trouble = [m.group(0) for m in re.finditer(TROUBLE, run.since(mark))]
    run.check("story: no errors around the load", not trouble, trouble[:3])

    print("motel-secret-save: %d failed" % run.failed, flush=True)
    return 1 if run.failed else 0


if __name__ == "__main__":
    sys.exit(main())
