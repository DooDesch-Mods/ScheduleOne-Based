"""
The journal page "Room One" always names a task. The run walks Mr. Vance's story fact by fact, from the talk about the rent to the
finale, and reads the page after every one: at least one entry is open each time, also on the nights after a talk and while he
sleeps. Only the finished story leaves the page without one. Every state prints PASS or FAIL with the open entries.

    python Tests/vance-journal.py --slot mptest2

The slot runs a Debug build of Based. The run changes the story of the loaded save.
"""
import argparse
import importlib.util
import os
import re
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("vance_scenes", os.path.join(_here, "vance-scenes.py"))
_scenes = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_scenes)
Run, diag = _scenes.Run, _scenes.diag

# What happens next in the story, and a word the open tasks must hold then (None: any task will do).
WALK = [
    ("he talked, the rent is due", ["secret story donna.motel-cellar 1"], "Pay Donna"),
    ("the rent is paid", ["secret story donna.motel-cellar 2"], "Tell Mr. Vance"),
    ("he knows", ["secret story donna.motel-cellar 3", "story chapter 1"], "Sit with Mr. Vance"),
    ("the first night is over", ["story mark Talk1"], "3 of your product"),
    ("the first bucket is full", ["tunnel set 0 dig"], "Sleep"),
    ("the first stage is dug", ["tunnel set 1"], "8 of your product"),
    ("the second bucket is full", ["tunnel set 1 dig"], "Sleep"),
    ("the second stage is dug", ["tunnel set 2"], "toenails"),
    ("his nails are cut", ["story mark Nails"], "15 of your product"),
    ("the third bucket is full", ["tunnel set 2 dig"], "Sleep"),
    ("the tunnel is through", ["tunnel set 3", "story mark Breach"], "breach"),
    ("the flyer is taken", ["quest step 1"], None),
    ("the morning after the flyer", ["quest step 2", "story chapter 2"], "three jars"),
    ("jars and hymn are taken", ["quest step 3"], "Sit with Mr. Vance"),
    ("the phone was answered", ["quest call answer"], "Sit with Mr. Vance"),
    ("the letters lie out", ["story mark MailOut"], "letters"),
    ("the second night is over", ["story mark Talk2"], "letters"),
    ("he ate the letters", ["story mark Mail"], "harvest"),
    ("the harvest is in", ["story mark Harvest"], "Show him the mix"),
    ("he saw the mix", ["story mark Tonight"], "Swallow the Vigil"),
    ("chapter 3", ["story chapter 3"], "Swallow the Vigil"),
    ("the first trip is over", ["story mark Trip1"], "Sit with Mr. Vance"),
    ("the third night is over", ["story mark Talk3"], None),
    ("chapter 4", ["story chapter 4"], "trash bags"),
    ("he ate the bags", ["story mark Trash"], "Sleep"),
    ("the tooth lies in the bucket", ["story mark Tooth"], "bucket"),
    ("the tooth is taken", ["story mark ToothTaken"], "Swallow the Vigil"),
    ("the second trip is over", ["story mark Trip2"], "Sit with Mr. Vance"),
    ("the fourth night is over", ["story mark Talk4"], None),
    ("chapter 5", ["story chapter 5"], "Sit with Mr. Vance"),
    ("the fifth night is over", ["story mark Talk5"], "Swallow the Vigil"),
    ("the third trip is over", ["story choice wake", "story mark Trip3"], "Sit with Mr. Vance"),
]


def page(r):
    """The open entries on the page, read once it had time to follow the story (it looks twice a second or slower)."""
    lines = diag(r, "story journal", .4)
    line = next((l for l in reversed(lines) if "journal page:" in l), "")
    found = re.search(r"journal page: (\d+) open \[(.*?)\], vance journal", line)
    return (int(found.group(1)), found.group(2)) if found else (-1, line)


def settled(r, want):
    """Reads the page until it holds the wanted word, at most a few times."""
    count, text = -1, ""
    for _ in range(6):
        count, text = page(r)
        if count > 0 and (want is None or want in text):
            break
    return count, text


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--finale", action="store_true", help="walk the story without reading the page and check only its end")
    a = ap.parse_args()
    r = Run(a.slot)
    diag(r, "trip reset", 1.5)
    r.cmd("setowned motelroom", wait=.6)
    if "stage=Complete" not in "".join(diag(r, "secret scare status")):
        diag(r, "phase cellar:complete", 3.0)
    for command in ("hangout reset all", "tunnel set 0", "quest step 0", "story chapter 0", "story heard 0"):
        diag(r, command, .8)

    for name, commands, want in WALK:
        for command in commands:
            diag(r, command, .8)
        if a.finale:
            continue
        count, text = settled(r, want)
        r.check("%s: the page names the task" % name, count > 0 and (want is None or want in text), "[%s]" % text)
        # The same state while he sleeps: a talk that has to wait still leaves something to do.
        diag(r, "hangout asleep 1", .8)
        count, text = settled(r, None)
        r.check("%s, he sleeps: the page is not empty" % name, count > 0, "[%s]" % text)
        diag(r, "hangout asleep 0", .4)

    mark = r.mark()
    diag(r, "story mark Talk6", 1.0)
    r.check("the finale closes the page", r.wait_line(mark, r'Vance journal: page "Room One" completed', 10) is not None)
    time.sleep(6)
    again = [l for l in r.lines(mark) if 'page "Room One" started' in l]
    r.check("the closed page stays closed", not again, "%d new pages" % len(again))
    trouble = [l for l in r.lines(mark) if re.search(_scenes.TROUBLE, l)]
    r.check("no errors", not trouble, trouble[:3])
    return r.summary()


if __name__ == "__main__":
    raise SystemExit(main())
