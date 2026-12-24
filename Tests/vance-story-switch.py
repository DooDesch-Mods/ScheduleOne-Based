"""
In-game check of the VanceStory preference. The preference is switched with `baseddiag vancestory on|off`, which the
next load of the save applies.

  on      a fresh cellar stays hidden: not sold, the vent page opens after a missed rainy night
  off     the page is gone, the cellar is sold and built without a find, its employee place comes with it, no Mr. Vance
  again   on: Mr. Vance is there, the place stays
  story   off and on in the middle of Room One: the step and the page come back
  bread   off: "Daily Bread" ends with the first loaf and the field yields 12 ears
  rites   off: "Last Rites" ends with the night of bread and beer, without the offering

Needs a Debug build of Based and MapExpansions in a running test slot, on a save where the player owns the Motel Room and
has no build on it (save 5 of template `played`). Prints PASS/FAIL per check.

    python Tests/vance-story-switch.py --slot mptest [--save 5] [--out <folder>]
"""
import argparse
import importlib.util
import os
import re
import shutil
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("motel_vance", os.path.join(HERE, "motel-vance.py"))
mv = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(mv)

S1 = r"F:\Projects\Mods\Schedule1\Workspace\tools\bridge\s1.py"
CELLAR = mv.CELLAR
BUY = "baseddiag site=motelroom buy construction " + CELLAR
STATE = (r"baseddiag: vancestory setting=(\w+) save=(\w+) kept=(\w+) vance=(\w+) limit=(-?\d+) yield=(\d+) "
         r"vent=\[(\w*)\] roomone=\[(\w*)\] bread=\[(\w*)\] rites=\[(\w*)\] yeast=(\d+)")
KEYS = ("setting", "save", "kept", "vance", "limit", "yield", "vent", "roomone", "bread", "rites", "yeast")


def state(run):
    text = run.lines("baseddiag vancestory", r"baseddiag: vancestory setting|Exception")
    found = re.findall(STATE, text)
    return dict(zip(KEYS, found[-1])) if found else {"error": text[-300:]}


def settle(run, seconds=8, **want):
    """The state once it matches, or the last one after the wait."""
    end = time.time() + 30
    time.sleep(seconds)
    while True:
        now = state(run)
        if all(now.get(k) == v for k, v in want.items()) or time.time() > end:
            return now
        time.sleep(2)


def expect(run, name, **want):
    now = settle(run, 0, **want)
    run.check(name, all(now.get(k) == v for k, v in want.items()), "want %s, got %s" % (want, now))
    return now


def switch(run, save, setting):
    run.lines("baseddiag vancestory " + setting, r"baseddiag: vancestory setting|Exception")
    mark = run.mark()
    run.g.call("save_now", {}, timeout_ms=60000)
    time.sleep(3)
    run.g.call("return_to_menu", {}, timeout_ms=60000)
    time.sleep(8)
    for _ in range(6):
        loaded = run.g.call("load_save", {"slot": save}, timeout_ms=60000)
        if loaded and loaded.get("ok") and (loaded.get("result") or {}).get("loading"):
            break
        time.sleep(5)
    ready, last = run.g.wait_ready(timeout=300, say=lambda s: None)
    run.check("%s: save and load" % setting, bool(ready), last)
    said = run.wait_line(mark, r"Mr\. Vance's story is %s in this save" % setting, 90)
    run.check("%s: the loaded save says so" % setting, bool(said), run.since(mark)[-300:])
    time.sleep(15)
    return mark


def night(run, rain):
    run.lines("baseddiag rain " + rain, r"baseddiag: rain|Exception")
    run.lines("baseddiag advance", r"one sleep cycle requested|Sleep skipped|Exception", 60000)


def shot(slot, out, name, eye, target):
    if not out:
        return
    text = subprocess.run([sys.executable, S1, "--slot", slot, "cam", "shot", "--eye", *map(str, eye), "--target",
                           *map(str, target), "--settle", "20", "--sight", "off", "--fov", "65"],
                          capture_output=True, text=True, encoding="utf-8", errors="replace").stdout or ""
    found = re.search(r"[A-Z]:[\\/][^\r\n\"]+?\.png", text)
    if found:
        shutil.copy(found.group(0), os.path.join(out, name + ".png"))
        print("      shot %s.png" % name, flush=True)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default=os.environ.get("S1_SLOT"), required=not os.environ.get("S1_SLOT"))
    ap.add_argument("--save", type=int, default=5)
    ap.add_argument("--out", default="")
    a = ap.parse_args()
    run = mv.Run(a.slot, "")
    mark_start = run.mark()

    # ---- on: as before ----
    run.lines("baseddiag site=motelroom phase dock:complete", r"construction moved to|already|Exception")
    for _ in range(3):
        night(run, "dry")
    night(run, "on")
    run.lines("baseddiag rain off", r"baseddiag: rain|Exception")
    run.lines("changecash 100000", r"changecash|rror", 8000)
    time.sleep(3)
    refused = run.lines(BUY, r"buy construction for [^:]+: |Exception")
    run.check("on: the hidden cellar is not sold", "not found" in refused or "accepted" not in refused, refused[-300:])
    before = expect(run, "on: the vent page is open, no Room One", save="on", vent="A", roomone="none")

    # ---- off: ordinary build ----
    switch(run, a.save, "off")
    expect(run, "off: the vent page is gone", save="off", vent="none", roomone="none")
    mark = run.mark()
    night(run, "on")
    run.lines("baseddiag rain off", r"baseddiag: rain|Exception")
    run.check("off: a rainy night sends no missed notice", "missed-night notice" not in run.since(mark), run.since(mark)[-300:])
    bought = run.lines(BUY, r"buy construction for [^:]+: |Exception")
    run.check("off: the cellar is sold without a find", "accepted" in bought, bought[-300:])
    for _ in range(3):
        night(run, "off")
    time.sleep(10)
    done = expect(run, "off: finished, the place is kept, no Mr. Vance, no page", vance="False", kept="True", roomone="none", vent="none")
    old = int(before.get("limit", "-99"))
    run.check("off: one more employee with the finished cellar", int(done.get("limit", "-99")) == old + 1,
              "limit %s before, %s after" % (old, done.get("limit")))
    shot(a.slot, a.out, "off-cellar-west", (-68.4, -1.0, 76.6), (-73.0, -2.2, 80.0))
    shot(a.slot, a.out, "off-cellar-north", (-72.6, -1.0, 76.6), (-70.0, -2.2, 85.0))
    shot(a.slot, a.out, "off-cellar-east", (-73.2, -1.0, 85.8), (-68.2, -2.2, 80.0))

    # ---- on again ----
    switch(run, a.save, "on")
    back = expect(run, "again: Mr. Vance is in the cellar, the place stays", save="on", vance="True", limit=done.get("limit", "?"))

    # ---- the middle of Room One ----
    run.story(2)
    mid = settle(run, 6)
    run.check("story: Room One is open at step 2", mid.get("roomone", "").startswith("CCA"), mid)
    switch(run, a.save, "off")
    expect(run, "story off: page gone, no Mr. Vance, the place stays", roomone="none", vance="False", limit=back.get("limit", "?"))
    switch(run, a.save, "on")
    expect(run, "story on: the page is back as it was", roomone=mid.get("roomone", "?"), vance="True")
    told = run.lines("baseddiag site=motelroom secret", r"secret actions waiting|Exception")
    run.check("story on: the step is still 2", "story=2" in told, told[-400:])

    # ---- Daily Bread ----
    switch(run, a.save, "off")
    run.lines("setowned barn", r"barn|rror", 8000)
    time.sleep(3)
    run.lines("baseddiag site=barn phase cellar:complete", r"construction moved to|already|Exception", 60000)
    page = settle(run, 10)
    run.check("bread off: the page is open", page.get("bread", "none") not in ("none", ""), page)
    run.lines("give dailybread 1", r"dailybread|daily-bread|rror", 8000)
    ended = expect(run, "bread off: the page ends with the loaf, 12 ears", bread="none", **{"yield": "1"})
    run.check("bread off: the page was completed", "the page \"Daily Bread\" completed" in run.since(mark_start), ended)

    # ---- Last Rites ----
    run.lines("baseddiag brew gear read", r"baseddiag brew:|Exception")
    time.sleep(2)
    run.lines("baseddiag brew gear shut", r"baseddiag brew:|Exception")
    page = settle(run, 8)
    run.check("rites off: the page is open without the offering", page.get("rites", "none") not in ("none", ""), page)
    run.lines("settime 2300", r"time|rror", 8000)
    time.sleep(3)
    began = run.lines("baseddiag barntrip supper", r"baseddiag barntrip:|Exception")
    run.check("rites off: the night of bread and beer begins", "Exception" not in began, began[-300:])
    said = run.wait_line(mark_start, r"Last supper: recorded \([^)]*\)", 240)
    run.check("rites off: the night is recorded", bool(said), run.since(mark_start)[-300:])
    expect(run, "rites off: the yeast is there and the page ends", rites="none", yeast="1")
    run.lines("baseddiag barntrip supper off", r"baseddiag barntrip:|Exception")

    text = run.since(mark_start)
    trouble = [m.group(0) for m in re.finditer(r"\[Based\] (?![^\r\n]*\b0 failed\.)[^\r\n]*(Exception|could not|failed)[^\r\n]*", text)]
    run.check("no Based errors in the run", not trouble, trouble[:4])
    print("%d check(s) failed." % run.failed)
    sys.exit(1 if run.failed else 0)


if __name__ == "__main__":
    main()
