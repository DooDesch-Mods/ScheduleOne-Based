"""
Fixed views of the Barn's builds: the same eye and target for every stage, so two stages compare picture by picture.
The pictures are judged by eye; the script only fails when a stage or a picture does not come.

    python _wt-Based-barn/Tests/acceptance/barn-views.py --slot mptest2 --out DIR
        [--stages order,frame,complete] [--views barn-side,inside-east] [--time 1200]
"""
import argparse
import os
import sys
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "Workspace", "tools", "bridge"))
sys.path.insert(0, os.path.join(ROOT, "Workspace", "tools", "shots"))
from s1 import Game  # noqa: E402
import acceptance_shots  # noqa: E402

BOX = [182, -0.5, -27, 198.5, 5, -18]
# name: (eye, target, stages it is meant for; empty for all)
VIEWS = {
    "south-west": ((186.2, 3.0, -30.6), (190.0, 1.4, -25.5), ""),
    "south-east": ((199.4, 5.6, -20.0), (190.0, 0.9, -23.4), ""),
    "high-west": ((176.5, 8.0, -20.0), (190.0, 1.5, -22.5), ""),
    "gable-west": ((180.4, 2.0, -21.6), (184.0, 1.9, -23.6), ""),
    "strip-west": ((183.4, 1.7, -19.5), (192.5, 1.2, -19.6), ""),
    "strip-east": ((199.6, 1.7, -19.6), (193.0, 1.2, -19.5), ""),
    "barn-side": ((192.4, 1.75, -13.8), (192.8, 1.2, -18.6), ""),
    "passage": ((192.77, 1.75, -17.9), (192.77, 1.5, -24.0), "frame complete"),
    "inside-east": ((183.3, 2.0, -21.1), (197.0, 1.2, -25.0), "frame complete"),
    "inside-west": ((197.1, 2.0, -26.0), (184.0, 1.4, -21.5), "frame complete"),
    "inside-door": ((192.2, 1.9, -25.9), (192.9, 1.4, -20.4), "frame complete"),
    "roof": ((190.0, 7.4, -30.5), (190.6, 3.4, -23.5), "frame complete"),
}
PHASES = {"order": "greenhouse:ordered", "frame": "greenhouse:greenhouse-frame", "complete": "greenhouse:complete"}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--out", required=True)
    parser.add_argument("--stages", default="order,frame,complete")
    parser.add_argument("--views", default="")
    parser.add_argument("--time", default="1200")
    parser.add_argument("--stay", action="store_true", help="photograph the stage that stands, without entering it")
    args = parser.parse_args()
    game = Game(args.slot)
    failed = 0
    for stage in args.stages.split(","):
        if not args.stay:
            answer = game.run("baseddiag site=barn phase " + PHASES[stage],
                              until="construction moved to|baseddiag: .*(not|no |unknown)|Exception", max_wait_ms=90000)
            text = "\n".join(l["text"] for l in (answer.get("result") or {}).get("lines", []))
            if "construction moved to" not in text:
                print("FAIL enter %s %s" % (stage, text[-300:].replace("\n", " ")))
                failed += 1
                continue
            print("PASS enter %s" % stage, flush=True)
        # An item in hand would show its placement ghost in every picture.
        game.run("baseddiag site=barn folder drop", max_wait_ms=3000)
        game.run("setweather clear", max_wait_ms=3000)
        game.run("settime " + args.time, max_wait_ms=3000)
        time.sleep(3)
        for name, (eye, target, only) in VIEWS.items():
            if args.views and name not in args.views.split(",") or only and stage not in only.split():
                continue
            view = {"name": name, "eye": eye, "target": target, "outside": True, "sight": "off"}
            entry = acceptance_shots.shoot(game, BOX, [view], os.path.join(args.out, stage))[0]
            ok = bool(entry.get("png"))
            failed += 0 if ok else 1
            print("%s view %s/%s %s" % ("PASS" if ok else "FAIL", stage, name, entry.get("png", entry.get("error", ""))), flush=True)
    print("%s barn views: %d failed" % ("FAIL" if failed else "PASS", failed))
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
