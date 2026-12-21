"""
In-game check that Mr. Vance's wares, the congregation robe and the quest items keep their item definitions after a save and a
reload through the main menu (Based Content/MotelRoom/MotelVanceWares, VanceRobe, VanceQuestItems). The game drops every runtime
item from the registry before a scene change, so each id is handed out with the game console's `give <id>` before and after the
reload; the console answers "Added 1 <name> to inventory" when the item exists and fits, "Unrecognized item code" when the
registry lost it. Also reads the Based log for the line that says the quest items were registered again. The wares' ids are read
from the Wares list in MotelVanceWares.cs. Drives a running test slot over the ScheduleMCP bridge. Every check prints PASS or FAIL.

Needs a Debug build of Based and a fresh test save 5.

    python _wt-Based-x/Tests/vance-reload.py [--slot mptest2] [--save 5]
"""
import argparse
import importlib.util
import json
import os
import re
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("sewer_hall", os.path.join(_here, "sewer-hall.py"))
_hall = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_hall)
Run = _hall.Run

WARES_FILE = os.path.join(_here, "..", "Content", "MotelRoom", "MotelVanceWares.cs")
ROBE = "based_congregation_robe"
QUEST_ITEM = "based_vance_polaroid"


def ware_ids():
    # The ids are the first string of each tuple in the Wares array.
    text = open(WARES_FILE, encoding="utf-8").read()
    block = text[text.index("Wares =") :]
    block = block[: block.index("};")]
    return re.findall(r'\(\s*"(based_[a-z_]+)"\s*,', block)


def give(r, item):
    """Hands out one item through the game console; returns the answering log line, or None."""
    # The console's answer is not in the MelonLoader log; the bridge's capturing run returns it.
    res = r.g.run("give " + item)
    text = json.dumps(res, ensure_ascii=False)
    found = re.search(r"Added \d+ [^\"\\]* to inventory|Unrecognized item code[^\"\\]*|Insufficient inventory space", text)
    return found.group(0) if found else None


def reload(r, save):
    """Saves, goes to the menu and loads the same slot; returns the mark taken before the save and whether it loaded."""
    mark = r.mark()
    saved = r.g.call("save_now", {}, timeout_ms=60000)
    r.note("save_now: %s" % (saved,))
    r.g.call("return_to_menu", {}, timeout_ms=60000)
    time.sleep(8)
    for attempt in range(6):
        loaded = r.g.call("load_save", {"slot": save}, timeout_ms=60000)
        if loaded and loaded.get("ok") and (loaded.get("result") or {}).get("loading"):
            break
        r.note("load_save attempt %d not accepted: %s" % (attempt + 1, loaded))
        time.sleep(5)
    ready, last = r.g.wait_ready(timeout=300, say=lambda s: None)
    r.note("wait-ready: %s, last log line: %s" % (ready, (last or "").strip()[-160:]))
    r.wait_line(mark, r"Saved Based state[^\r\n]*restored", 60)
    time.sleep(5)
    return mark, bool(saved and saved.get("ok")) and bool(ready)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest2")
    ap.add_argument("--save", type=int, default=5)
    a = ap.parse_args()
    r = Run(a.slot)

    ids = ware_ids()
    items = ids + [ROBE, QUEST_ITEM]
    r.check("the wares list gives three ids", len(ids) == 3, ids)
    r.cmd("setpoliceignoreplayers true", wait=.6)

    # An empty inventory, so a full one cannot answer "Insufficient inventory space" for an item that exists.
    r.cmd("clearinventory", wait=.6)
    for item in items:
        got = give(r, item)
        r.check("before the reload %s can be given" % item, got is not None and got.find("Added") >= 0, got)

    mark, ok = reload(r, a.save)
    r.check("save and reload through the menu", ok)
    r.cmd("setpoliceignoreplayers true", wait=.6)

    r.cmd("clearinventory", wait=.6)
    for item in items:
        got = give(r, item)
        r.check("after the reload %s can be given" % item, got is not None and got.find("Added") >= 0, got)

    again = r.lines(mark, r"Vance quest items are registered again")
    r.check("the log says the quest items are registered again", len(again) > 0, again[-1].strip()[-140:] if again else "no such line")
    lost = [l for l in r.lines(mark) if "[Based]" in l and "lost their definitions" in l]
    r.check("no quest item lost its definition", not lost, lost[-1].strip()[-140:] if lost else "")
    return r.summary()


if __name__ == "__main__":
    raise SystemExit(main())
