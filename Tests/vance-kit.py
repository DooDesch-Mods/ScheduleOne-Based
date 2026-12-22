"""
Prepares a running test slot for playing Mr. Vance's story by hand: the Motel Room is owned, the wallet pays Donna's rent, and the
hotbar holds everything the story asks for that is not found along the way (26 of a product for the bucket, trimmers, five trash
bags, the Vigil mix). What the story hands out itself (flyer, hymn, jars, letters, tooth, polaroid) stays to be found.

    python Tests/vance-kit.py --slot mptest3 [--chapter 0..5] [--product ogkush]

--chapter opens the story at that chapter with everything before it done; 0 is the start of the story.
Every item is checked in the hotbar afterwards and prints PASS or FAIL.
"""
import argparse
import importlib.util
import os
import re

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("sewer_hall", os.path.join(_here, "sewer-hall.py"))
_hall = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_hall)
Run, s1 = _hall.Run, _hall.s1

SITE = "site=motelroom"
CASH = 25000
BUCKET = 3 + 8 + 15
DONE = {1: [], 2: ["Talk1", "Nails"], 3: ["Talk2", "MailOut", "Mail", "Harvest", "Tonight"], 4: ["Trip1", "Talk3"],
        5: ["Trash", "Tooth", "ToothTaken", "Trip2", "Talk4"]}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--chapter", type=int, default=0, choices=range(6))
    ap.add_argument("--product", default="ogkush")
    a = ap.parse_args()
    r = Run(a.slot)

    r.cmd("setowned motelroom", wait=1.5)
    if a.chapter >= 1:
        r.cmd("baseddiag %s phase cellar:complete" % SITE, wait=3.0)
        r.cmd("baseddiag %s secret story donna.motel-cellar 3" % SITE, wait=1.5)
    if a.chapter >= 2:
        r.cmd("baseddiag %s tunnel set 3" % SITE, wait=3.0)
        r.cmd("baseddiag %s quest step %d" % (SITE, 1 if a.chapter == 2 else 3), wait=1.0)
    for chapter in range(2, a.chapter + 1):
        for mark in DONE[chapter]:
            r.cmd("baseddiag %s story mark %s" % (SITE, mark), wait=.5)
    if a.chapter >= 1:
        r.cmd("baseddiag %s story chapter %d" % (SITE, a.chapter), wait=1.0)

    r.cmd("clearinventory", wait=1.0)
    r.set_cash(CASH)
    r.cmd("give %s 20" % a.product, wait=.8)
    r.cmd("give %s %d" % (a.product, BUCKET - 20), wait=.8)
    r.cmd("give trimmers 1", wait=.8)
    r.cmd("give trashbag 5", wait=.8)
    r.cmd("baseddiag %s quest mix right" % SITE, wait=2.0)

    mark = r.mark()
    r.cmd("baseddiag %s quest kit %s" % (SITE, a.product), wait=1.0)
    line = r.wait_line(mark, r"baseddiag: quest kit:", 8) or ""
    held = dict((k, int(v)) for k, v in re.findall(r"(product|trimmers|trashbag|mix|free|cash)=(\d+)", line))
    r.check("the bucket product is there", held.get("product", 0) >= BUCKET, line)
    r.check("the trimmers are there", held.get("trimmers", 0) >= 1, line)
    r.check("the trash bags are there", held.get("trashbag", 0) >= 5, line)
    r.check("the Vigil mix is there", held.get("mix", 0) >= 3, line)
    r.check("the hotbar has room for what the story hands out", held.get("free", 0) >= 3, line)
    r.check("the wallet pays the rent", held.get("cash", 0) >= 1994, line)
    return r.summary()


if __name__ == "__main__":
    raise SystemExit(main())
