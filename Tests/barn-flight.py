"""The flight of the Last Supper: a picture of each of its moments, its sounds, its frame times and its end.

Needs a Debug build of Based, a loaded save and the Barn owned:

    python Tests/barn-flight.py --slot mptest4 [--at 12,15,29] [--out <folder>]
"""
import argparse
import importlib.util
import os
import re
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("barn_offering", os.path.join(HERE, "barn-offering.py"))
bo = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(bo)
bc = bo.bc
MOMENTS = "9,12.5,14.6,18,21,26,28.6,30.5,34,38,42.6,43.6,44.4,45.3,49,55,59,64.6,67.8,72,76.5"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--at", default=MOMENTS)
    parser.add_argument("--out", default="")
    args = parser.parse_args()
    c = bo.Offering(args.slot)
    if args.out:
        os.makedirs(args.out, exist_ok=True)
        c.out = args.out
    try:
        # The sounds are computed beside the game when the supper begins.
        c.ask("supper", topic="barntrip")
        time.sleep(6)
        for second in args.at.split(","):
            lines = c.run("baseddiag barntrip supper %s" % second, "at second", 6000)
            c.shot("flight-%04.1f" % float(second))
            wrong = [l.strip() for l in lines if re.search(r"rror|xception|not loaded|no sound", l)]
            line = c.ask("status", topic="barntrip")
            c.check("second %s" % second, "last supper: second" in line and not wrong, wrong[:3] or re.sub(r".*(last supper: [^|]*?guests \d+).*", r"\1", line))
        # Once through at its own pace: the frames, and that it lets the player go.
        c.ask("supper 13", topic="barntrip")
        print(bc.s1(args.slot, "frames", 12).strip()[-400:])
        c.ask("supper 74", topic="barntrip")
        ok, line = c.until(r"last supper: off", 40, topic="barntrip")
        c.check("the supper ends by itself", ok, "" if ok else line[-400:])
    finally:
        c.ask("supper off", topic="barntrip")
    print("%s barn flight: %d of %d failed" % ("FAIL" if c.failed else "PASS", c.failed, c.count))
    sys.exit(1 if c.failed else 0)


if __name__ == "__main__":
    main()
