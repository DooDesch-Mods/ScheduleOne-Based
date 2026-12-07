"""
Whether the game's NullReferenceException in BuildStart_Base.UnloadInputPrompts on the way to the menu comes from the
cellar: the player holds a bed in build mode once in the motel room's own floor (vanilla grid) and once on the cellar's
floor, and goes to the menu each time. The game's OnDestroy unloads the build prompts through Player.LocalPlayerState,
which is already gone by then. Prints PASS/FAIL per check and one FINDING line per place.

    python _wt-Based-secretd/tests/build-ghost-menu.py --slot mptest3 [--save 5]
"""
import argparse
import os
import re
import sys
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "Workspace", "tools", "bridge"))
from s1 import Game  # noqa: E402

SITE = "site=motelroom"
# (place, player position, look target): the motel room's floor and the cellar's floor under it.
PLACES = [
    ("motel room (vanilla grid)", (-71.0, 1.72, 84.6), (-71.0, .72, 83.4)),
    ("cellar (cellar grid)", (-69.6, -1.4, 84.9), (-70.6, -2.4, 83.9)),
]
NRE = re.compile(r"NullReferenceException[^\r\n]*\r?\n[^\r\n]*\r?\n?[^\r\n]*UnloadInputPrompts")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--save", type=int, default=5)
    args = ap.parse_args()
    g = Game(args.slot)
    failed = 0

    def check(name, ok, detail=""):
        nonlocal failed
        print("%s %s%s" % ("PASS" if ok else "FAIL", name, "" if ok else " | " + str(detail)[-400:]), flush=True)
        failed += 0 if ok else 1
        return ok

    def since(mark):
        path, start = mark
        with open(path, "rb") as f:
            f.seek(start)
            return f.read().decode("utf-8", "replace")

    findings = {}
    for i, (place, at, target) in enumerate(PLACES):
        if i > 0:
            loaded = g.call("load_save", {"slot": args.save}, timeout_ms=60000)
            print("      load_save: %s" % (loaded,), flush=True)
            ready, last = g.wait_ready(timeout=300, say=lambda s: None)
            if not check("loaded again for the %s" % place, bool(ready), last):
                break
            time.sleep(8)
        out = g.run("baseddiag %s phase cellar:complete" % SITE, until=r"construction moved to|already|Exception", max_wait_ms=60000)
        time.sleep(6)
        moved = g.call("teleport", {"x": at[0], "y": at[1], "z": at[2]}, timeout_ms=8000)
        check("player in the %s" % place, bool(moved and moved.get("ok")), moved)
        held = ""
        for item in ("bed", "singlebed"):
            text = str(g.run("baseddiag ghost %s" % item, until=r"baseddiag ghost: (holding|gave)|Unknown item|Exception", max_wait_ms=15000))
            if "baseddiag ghost: holding" in text:
                held = item
                break
        if not check("bed in hand in the %s" % place, bool(held), "no holding line"):
            continue
        path = g.log_path()
        mark = (path, os.path.getsize(path))
        menu = g.call("return_to_menu", {}, timeout_ms=60000)
        time.sleep(10)
        text = since(mark)
        findings[place] = bool(NRE.search(text))
        check("went to the menu from the %s" % place, bool(menu and menu.get("ok")), menu)
        print("FINDING %s: UnloadInputPrompts NullReferenceException on the way to the menu: %s" % (place, "yes" if findings[place] else "no"), flush=True)
    if len(findings) == 2:
        print("FINDING %s" % ("the exception comes in the vanilla room as well: the game's own, not the cellar's"
                               if findings[PLACES[0][0]] else
                               "the exception comes only with the cellar's grid" if findings[PLACES[1][0]] else
                               "no exception in either place"), flush=True)
    print("build-ghost-menu: %d failed" % failed, flush=True)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
