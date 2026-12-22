"""In-game check of the sounds after a night of work: PASS or FAIL per check.

    python Tests/morning-sounds.py --slot mptestN [--kinds Plain ...]

Needs a Debug build of Based and a save in which the Sweatshop is not expanded yet (session.ps1's save 5).
  <kind> plays     every clip of the piece is loaded, and its sources put out a signal
  night 1 to 4     the Sweatshop's nights sound like breakthrough, frame, interior and finish
"""
import argparse
import os
import re
import subprocess
import sys
import time

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
S1 = os.path.join(ROOT, "Workspace", "tools", "bridge", "s1.py")
KINDS = ["Plain", "Interior", "Frame", "Breach", "Finished"]
NIGHTS = ["Breach", "Frame", "Interior", "Finished"]
STARTED = r"Morning construction sound (\w+) started with (\d+) of (\d+) hits"
FAILED = []


def run(slot, *words, until=None):
    head = [sys.executable, S1, "--slot", slot, "run"] + (["--until", until] if until else [])
    done = subprocess.run(head + list(words), capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=180)
    return done.stdout + done.stderr


def report(ok, label, detail=""):
    print("%s  %s%s" % ("PASS" if ok else "FAIL", label, "  - " + detail.strip()[-300:] if detail else ""), flush=True)
    if not ok:
        FAILED.append(label)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--slot", required=True)
    ap.add_argument("--kinds", nargs="+", choices=KINDS, help="only these pieces, without the nights")
    args = ap.parse_args()
    slot = args.slot

    for kind in args.kinds or KINDS:
        # The report sees 20 ms of a piece made of short hits, so it is asked until it meets one.
        peak = 0.0
        for _ in range(3):
            out = run(slot, "baseddiag", "morningsound", kind, until="started with")
            hit = re.search(STARTED, out)
            due = 1
            while peak == 0 and due > 0:
                heard = re.search(r"morning sound peak ([\d.]+), (\d+) hits", run(slot, "baseddiag", "morningsound", "report", until="morning sound peak"))
                peak, due = (float(heard.group(1)), int(heard.group(2))) if heard else (0.0, 0)
            if peak > 0:
                break
        report(bool(hit) and hit.group(1) == kind and hit.group(2) == hit.group(3) and "plays without" not in out and peak > 0,
               kind + " plays", "%s, peak %.3f" % (hit.group(0) if hit else out, peak))
        time.sleep(3)

    if args.kinds:
        print("===== %s" % ("FAIL: " + ", ".join(FAILED) if FAILED else "PASS"))
        return 1 if FAILED else 0

    run(slot, "setowned", "sweatshop")
    run(slot, "baseddiag", "site=sweatshop", "buy", "rights", until="buy rights")
    time.sleep(2)
    run(slot, "baseddiag", "site=sweatshop", "packdoorway", until="marked walls|clear")
    if "accepted" not in run(slot, "baseddiag", "site=sweatshop", "buy", "construction", until="buy construction"):
        run(slot, "baseddiag", "site=sweatshop", "buy", "movers", until="buy movers")
    time.sleep(2)
    for night, kind in enumerate(NIGHTS, 1):
        out = run(slot, "baseddiag", "site=sweatshop", "advance", until="started with")
        hit = re.search(STARTED, out)
        report(bool(hit) and hit.group(1) == kind, "night %d sounds like %s" % (night, kind), hit.group(0) if hit else out)
        time.sleep(5)

    print("===== %s" % ("FAIL: " + ", ".join(FAILED) if FAILED else "PASS"))
    return 1 if FAILED else 0


if __name__ == "__main__":
    sys.exit(main())
