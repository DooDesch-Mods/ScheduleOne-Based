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
    # Joints from close up: the passage's ends, its floor, the casing's corners, the base walls' corners, the fence's ends.
    "near-casing-foot": ((192.77, 1.5, -17.7), (192.77, 0.1, -18.7), "frame complete"),
    "near-casing-foot-west": ((192.7, 0.9, -18.0), (192.15, 0.15, -18.6), "frame complete"),
    "near-casing-foot-east": ((192.85, 0.9, -18.0), (193.42, 0.15, -18.6), "frame complete"),
    "near-casing-top-west": ((192.8, 1.8, -17.9), (192.15, 2.38, -18.55), "frame complete"),
    "near-casing-top-east": ((192.7, 1.8, -17.9), (193.42, 2.38, -18.55), "frame complete"),
    "near-casing-back-west": ((193.1, 1.7, -19.5), (192.13, 2.4, -18.62), "frame complete"),
    "near-casing-back-east": ((192.4, 1.7, -19.5), (193.41, 2.4, -18.62), "frame complete"),
    "near-pillar-west": ((193.0, 1.5, -21.3), (192.1, 0.5, -20.3), "frame complete"),
    "near-pillar-east": ((192.5, 1.5, -21.3), (193.45, 0.5, -20.3), "frame complete"),
    "near-pillar-top-west": ((193.0, 1.6, -21.4), (192.1, 2.5, -20.35), "frame complete"),
    "near-pillar-top-east": ((192.5, 1.6, -21.4), (193.45, 2.5, -20.35), "frame complete"),
    "near-pillar-back": ((192.9, 1.6, -19.2), (192.1, 0.4, -20.2), "frame complete"),
    "near-corner-in": ((184.0, 1.8, -25.2), (182.7, 1.1, -26.5), "frame complete"),
    "near-corner-out": ((181.2, 1.9, -19.2), (182.4, 1.1, -20.2), "frame complete"),
    "near-passage-out-west": ((190.6, 1.9, -18.9), (192.1, 0.9, -19.6), "frame complete"),
    "near-passage-out-east": ((195.0, 1.6, -19.3), (193.45, 0.9, -19.5), "frame complete"),
    "near-fence-west": ((180.2, 1.8, -19.3), (181.8, 0.6, -21.3), ""),
    "near-fence-west-out": ((180.0, 1.9, -23.6), (181.9, 0.7, -21.0), ""),
    "near-fence-east": ((199.9, 2.0, -19.4), (198.6, 0.6, -21.3), ""),
    "near-fence-east-out": ((199.8, 2.4, -23.6), (198.8, 0.7, -21.0), ""),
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
        # The template save keeps a rack in front of the new doorway.
        game.run("baseddiag site=barn blockers clear greenhouse", until="baseddiag: blockers=", max_wait_ms=8000)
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
