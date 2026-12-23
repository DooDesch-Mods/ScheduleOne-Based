"""The flight of the Last Supper: a picture of each of its moments, its sounds, its frame times and its end.

Needs a Debug build of Based, a loaded save and the Barn owned:

    python Tests/barn-flight.py --slot mptest4 [--at 12,15,29] [--homes] [--no-end] [--out <folder>]

--homes owns every property, finishes every build and takes three pictures of what each does as the table passes;
with --homes, --at none leaves the other moments out.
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
MOMENTS = "9,12.5,14.6,18,21,26,28.6,30.5,34,38,42.6,43.6,44.4,45.3,49,55,59,64.6,67,69,72.5,76.4,78.4,80,102.5,155.5,158.5,160.6"
HOMES = ("storageunit", "motelroom", "sweatshop", "bungalow", "dockswarehouse", "seweroffice", "manor", "barn")
BUILDS = [("sweatshop", ""), ("sweatshop", "ming.loading-dock"), ("bungalow", "storey"), ("bungalow", "sunroom"), ("bungalow", "carport"), ("bungalow", "deck"),
          ("motelroom", ""), ("motelroom", "backroom"), ("motelroom", "dock"), ("storageunit", "loft"), ("storageunit", "east"), ("storageunit", "south"),
          ("storageunit", "bay"), ("seweroffice", "hall"), ("seweroffice", "room"), ("seweroffice", "dock"), ("barn", "greenhouse"), ("barn", "cellar"), ("barn", "dock"), ("barn", "to")]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--at", default=MOMENTS)
    parser.add_argument("--homes", action="store_true")
    parser.add_argument("--built", action="store_true", help="every build is finished already")
    parser.add_argument("--no-end", action="store_true")
    parser.add_argument("--out", default="")
    args = parser.parse_args()
    c = bo.Offering(args.slot)
    if args.out:
        os.makedirs(args.out, exist_ok=True)
        c.out = args.out
    if args.homes and not args.built:
        for home in HOMES:
            bc.s1(args.slot, "run", "setowned " + home)
        for site, build in BUILDS:
            bc.s1(args.slot, "run", "baseddiag site=%s phase complete %s" % (site, build))
            time.sleep(3)
    try:
        # The sounds are computed beside the game when the supper begins.
        c.ask("supper", topic="barntrip")
        time.sleep(9)
        moments = [] if args.at == "none" else [(s, s) for s in args.at.split(",")]
        if args.homes:
            found = re.findall(r"(\w+):(\w+)@([\d.]+) (\d+)/(\d+) crew (\d+)", c.ask("status", topic="barntrip"))
            c.check("every home has its act", len(found) == len(HOMES) and all(f[1] != "Hop" or f[0] in ("dockswarehouse", "manor") for f in found), found)
            c.check("every act has its crew", all(int(f[5]) > 0 for f in found), found)
            moments += [("%.1f" % (float(at) + d), "%s%+.1f" % (code, d)) for code, _, at, *_ in found for d in ((-3.2, -1.6, .2) if code != "motelroom" else (-3.2, -1, 2.5, 5))]
        for second, name in moments:
            lines = c.run("baseddiag barntrip supper %s" % second, "at second", 6000)
            c.shot("flight-%05.1f-%s" % (float(second), name))
            wrong = [l.strip() for l in lines if re.search(r"rror|xception|not loaded|no sound", l)]
            line = c.ask("status", topic="barntrip")
            c.check("second %s" % second, "last supper: second" in line and not wrong, wrong[:3] or re.sub(r".*(last supper: [^|]*?guests \d+).*", r"\1", line))
        if args.no_end:
            return
        # Once through at its own pace: the frames, and that it lets the player go.
        c.ask("supper 13", topic="barntrip")
        print(bc.s1(args.slot, "frames", 12).strip()[-400:])
        c.ask("supper 156", topic="barntrip")
        ok, line = c.until(r"last supper: off", 40, topic="barntrip")
        c.check("the supper ends by itself", ok, "" if ok else line[-400:])
    finally:
        c.ask("supper off", topic="barntrip")
        print("%s barn flight: %d of %d failed" % ("FAIL" if c.failed else "PASS", c.failed, c.count))
        sys.exit(1 if c.failed else 0)


if __name__ == "__main__":
    main()
