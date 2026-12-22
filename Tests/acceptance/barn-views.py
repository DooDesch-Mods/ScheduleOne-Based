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
CELLAR_BOX = [183, -3.1, -18.2, 201, 3, -3.6]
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
    "near-door-west": ((193.0, 1.7, -21.3), (192.1, 1.1, -20.35), "frame complete"),
    "near-door-east": ((192.5, 1.7, -21.3), (193.45, 1.1, -20.35), "frame complete"),
    "near-door-foot-west": ((192.9, 1.3, -21.1), (192.15, 0.3, -20.45), "frame complete"),
    "near-door-foot-east": ((192.6, 1.3, -21.1), (193.4, 0.3, -20.45), "frame complete"),
    "near-door-top-west": ((193.0, 1.6, -21.4), (192.1, 2.55, -20.35), "frame complete"),
    "near-door-top-east": ((192.5, 1.6, -21.4), (193.45, 2.55, -20.35), "frame complete"),
    "near-door-back-west": ((192.95, 1.7, -19.3), (192.1, 1.0, -20.25), "frame complete"),
    "near-door-back-top": ((192.9, 1.6, -19.2), (192.1, 2.5, -20.3), "frame complete"),
    "near-door-out-west": ((191.2, 1.9, -19.2), (192.1, 1.2, -20.3), "frame complete"),
    "near-door-out-east": ((194.4, 1.9, -19.2), (193.45, 1.2, -20.3), "frame complete"),
    "near-door-out-top": ((191.0, 3.1, -19.0), (192.1, 2.55, -20.3), "frame complete"),
    "near-switch": ((193.3, 1.6, -21.4), (193.57, 1.1, -20.5), "frame complete"),
    "near-eave-in": ((188.4, 1.7, -21.8), (187.65, 2.7, -20.35), "frame complete"),
    "near-eave-south": ((188.4, 1.7, -25.2), (187.65, 2.7, -26.65), "frame complete"),
    "near-eave-corner": ((184.0, 1.7, -25.3), (182.55, 2.7, -26.65), "frame complete"),
    "near-eave-out": ((181.0, 3.2, -19.0), (182.5, 2.7, -20.35), "frame complete"),
    "near-gable-in": ((184.6, 2.2, -23.5), (182.55, 3.6, -23.5), "frame complete"),
    "near-gable-out": ((180.3, 2.9, -24.6), (182.55, 3.7, -23.5), "frame complete"),
    "near-ridge-in": ((186.6, 2.4, -24.6), (185.1, 4.4, -23.5), "frame complete"),
    "near-sill-in": ((188.3, 1.8, -25.7), (187.65, 1.3, -26.65), "frame complete"),
    "near-sill-out": ((188.3, 2.0, -27.9), (187.65, 1.3, -26.65), "frame complete"),
    "near-passage-roof": ((191.1, 3.1, -19.6), (192.6, 2.4, -19.3), "frame complete"),
    "near-corner-south-out": ((183.9, 1.9, -28.1), (182.3, 1.0, -26.7), "frame complete"),
    "near-corner-east-in": ((196.5, 1.8, -25.2), (197.7, 1.1, -26.5), "frame complete"),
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
# The cellar's stages. Every joint of the stair, the curb, the railing, the walls, the columns and the niche from close up.
C_ALL, C_DUG, C_ROOM = "cellar-order cellar-dig cellar-walls cellar", "cellar-dig cellar-walls cellar", "cellar-walls cellar"
VIEWS.update({
    "c-aisle-east": ((199.9, 1.8, -15.9), (200.1, 0.3, -10.4), C_ALL),
    "c-aisle-south": ((195.6, 1.9, -11.9), (200.1, 0.4, -10.6), C_ALL),
    "c-aisle-west": ((197.4, 1.9, -7.6), (200.2, 0.2, -11.0), C_ALL),
    "c-stair-down": ((200.05, 1.7, -13.4), (200.05, -2.2, -9.4), C_DUG),
    "c-stair-mid": ((200.05, 0.75, -11.4), (199.95, -2.6, -8.0), C_DUG),
    "c-stair-up": ((199.9, -1.35, -8.1), (200.1, 0.0, -12.4), C_DUG),
    "c-stair-back": ((200.1, -0.6, -9.0), (200.05, 0.9, -12.7), C_DUG),
    "c-landing": ((197.6, -1.3, -8.1), (200.4, -2.2, -8.2), C_DUG),
    "c-head-north": ((200.2, 1.2, -13.6), (200.75, 0.1, -12.6), C_DUG),
    "c-head-south": ((199.9, 1.2, -13.6), (199.35, 0.1, -12.6), C_DUG),
    "c-curb-nw-in": ((199.8, 1.4, -10.0), (200.7, 0.1, -8.7), C_DUG),
    "c-curb-sw-in": ((200.3, 1.4, -10.0), (199.4, 0.1, -8.7), C_DUG),
    "c-curb-sw-out": ((198.4, 1.2, -7.8), (199.35, 0.3, -8.65), C_DUG),
    "c-curb-nw-out": ((199.9, 1.3, -7.7), (200.75, 0.3, -8.65), C_DUG),
    "c-curb-se-out": ((198.3, 1.2, -13.4), (199.35, 0.3, -12.55), C_DUG),
    "c-curb-under": ((199.8, -1.4, -8.0), (200.4, 0.0, -8.7), C_DUG),
    "c-wall-end": ((198.2, -1.3, -7.9), (199.3, -1.6, -8.75), C_DUG),
    "c-wall-end-foot": ((198.5, -1.8, -8.0), (199.3, -2.9, -8.75), C_DUG),
    "c-core-room": ((196.8, -1.3, -10.9), (199.2, -1.6, -10.7), C_DUG),
    "c-core-east": ((197.8, -1.3, -14.4), (199.8, -1.5, -12.6), C_DUG),
    "c-pit-east": ((198.2, -1.25, -8.4), (195.4, -2.0, -15.0), "cellar-dig"),
    "c-pit-west": ((198.5, -1.25, -14.6), (195.2, -2.0, -7.8), "cellar-dig"),
    "c-pit-south": ((198.5, -1.2, -11.4), (194.7, -2.0, -11.4), "cellar-dig"),
    "c-pit-pew": ((195.4, -1.5, -13.0), (195.7, -2.0, -15.0), "cellar-dig"),
    "c-pit-roof": ((196.0, -1.5, -13.3), (198.4, -0.2, -10.0), "cellar-dig"),
    "c-room-nw": ((183.7, -1.2, -6.2), (196.0, -2.0, -14.0), C_ROOM),
    "c-room-se": ((200.2, -1.2, -17.6), (187.0, -1.8, -8.0), C_ROOM),
    "c-room-sw": ((183.7, -1.2, -17.6), (196.0, -1.8, -8.0), C_ROOM),
    "c-room-ne": ((200.2, -1.2, -4.6), (188.0, -1.9, -13.0), C_ROOM),
    "c-corner-nw": ((185.0, -1.3, -7.2), (183.2, -1.4, -9.0), C_ROOM),
    "c-corner-sw": ((184.8, -1.3, -16.6), (183.2, -1.6, -18.1), C_ROOM),
    "c-corner-se": ((199.2, -1.3, -16.6), (200.7, -1.6, -18.1), C_ROOM),
    "c-corner-ne": ((199.2, -1.3, -5.6), (200.7, -1.6, -4.1), C_ROOM),
    "c-corner-top": ((199.4, -1.5, -5.4), (200.7, -0.2, -4.1), C_ROOM),
    "c-column-top": ((190.6, -1.4, -11.9), (191.95, -0.4, -13.35), C_ROOM),
    "c-column-foot": ((190.6, -1.4, -11.9), (191.95, -2.95, -13.35), C_ROOM),
    "c-beam-wall": ((199.3, -1.4, -12.0), (200.7, -0.35, -13.35), C_ROOM),
    "c-south-wall": ((192.0, -1.2, -15.0), (194.0, -1.8, -18.1), C_ROOM),
    "c-niche": ((184.9, -1.35, -11.0), (183.0, -1.6, -11.0), C_ROOM),
    "c-niche-near": ((183.7, -1.4, -11.1), (182.9, -1.75, -10.95), C_ROOM),
    "c-niche-edge": ((184.1, -1.3, -9.7), (183.15, -1.5, -10.6), C_ROOM),
    "c-switch": ((199.6, -1.4, -6.5), (200.7, -1.7, -7.25), "cellar"),
    "c-pew": ((186.2, -1.4, -6.9), (183.6, -2.5, -7.9), C_ROOM),
    "c-lamp": ((190.9, -1.4, -10.9), (191.95, -0.3, -12.2), C_ROOM),
})
# The third loading bay beside the barn, its painted number, and where the employees wait.
DOCK_BOX = [175, -0.5, -21, 183.5, 5, 0]
VIEWS.update({
    "d-bays": ((173.6, 4.6, -9.6), (180.0, 0.0, -3.6), "dock"),
    "d-over": ((180.6, 5.4, -9.0), (179.6, 0.0, -3.2), "dock"),
    "d-marking": ((180.9, 2.7, -7.4), (180.9, 0.0, -2.8), "dock"),
    "d-end": ((180.9, 1.8, -4.8), (180.9, 0.5, -0.9), "dock"),
    "d-between": ((179.3, 1.8, -6.9), (179.3, 0.1, -3.5), "dock"),
    "d-wall": ((179.9, 1.8, -7.6), (182.6, 0.3, -3.4), "dock"),
    "d-waiting": ((176.4, 4.2, -10.9), (181.2, 0.2, -10.8), "dock"),
})
# The lean-to along the north wall: its joints with the barn, the ground, the fence and its own roof.
LEAN_BOX = [182, -0.5, -4, 202, 4, 0.5]
L_ALL, L_UP, L_DONE = "lean-order lean-frame lean-to", "lean-frame lean-to", "lean-to"
VIEWS.update({
    "l-north-west": ((186.6, 2.0, 2.4), (183.6, 1.4, -0.6), L_ALL),
    "l-north-east": ((195.4, 2.2, 2.4), (200.4, 1.6, -0.6), L_ALL),
    "l-west-end": ((178.4, 1.9, -2.2), (183.0, 1.5, -2.2), L_ALL),
    "l-east-end": ((204.6, 2.6, -2.8), (201.0, 1.5, -2.0), L_ALL),
    "l-high": ((183.0, 7.5, 5.0), (191.0, 2.0, -2.2), L_UP),
    "l-inside-east": ((183.4, 1.8, -1.2), (196.0, 1.2, -2.2), L_UP),
    "l-inside-west": ((200.4, 1.8, -1.2), (188.0, 1.2, -2.2), L_UP),
    "l-door-barn": ((192.4, 1.75, -8.4), (192.8, 1.2, -3.4), L_ALL),
    "l-door-shed": ((193.6, 1.7, -.7), (192.7, 1.3, -3.5), L_UP),
    "l-door-foot": ((192.77, 1.5, -4.6), (192.77, .1, -3.4), L_UP),
    "l-door-top-west": ((192.8, 1.7, -4.4), (192.14, 2.4, -3.5), L_UP),
    "l-door-top-east": ((192.7, 1.7, -2.5), (193.43, 2.4, -3.42), L_UP),
    "l-roof-wall": ((187.0, 1.7, -2.0), (188.4, 3.2, -3.45), L_UP),
    "l-roof-wall-out": ((181.0, 3.0, -1.2), (182.8, 3.2, -3.3), L_UP),
    "l-rafter-foot": ((187.0, 1.7, -1.6), (188.0, 2.55, -.40), L_UP),
    "l-corner-nw-in": ((184.4, 1.7, -1.7), (182.9, 1.2, -.42), L_UP),
    "l-corner-nw-top": ((184.4, 1.6, -1.7), (182.9, 2.6, -.42), L_UP),
    "l-corner-ne-in": ((199.4, 1.7, -1.7), (200.9, 1.2, -.42), L_UP),
    "l-corner-sw-in": ((184.4, 1.7, -2.0), (182.9, 1.6, -3.4), L_UP),
    "l-corner-nw-out": ((181.4, 1.8, 1.3), (182.75, 1.0, -.22), L_UP),
    "l-corner-nw-foot": ((181.7, 1.1, .9), (182.7, .1, -.2), L_UP),
    "l-corner-ne-out": ((202.4, 2.2, 1.0), (201.1, 1.2, -.22), L_UP),
    "l-eave-out": ((185.2, 1.8, 1.7), (186.4, 2.5, -.1), L_UP),
    "l-window-out": ((186.9, 1.7, 1.2), (186.4, 1.6, -.3), L_DONE),
    "l-window-in": ((187.0, 1.7, -1.6), (186.4, 1.6, -.4), L_DONE),
    "l-gable-out": ((180.6, 1.9, -2.6), (182.8, 2.0, -1.9), L_UP),
    "l-gable-barn": ((181.2, 1.8, -2.4), (182.8, 1.6, -3.4), L_UP),
    "l-fence": ((181.0, 1.7, -2.3), (182.4, .7, -.9), L_UP),
    "l-fence-out": ((180.8, 1.7, .8), (182.4, .7, -.9), L_UP),
    "l-fence-east": ((203.4, 2.2, -2.6), (201.6, .8, -.9), L_UP),
    "l-switch": ((193.4, 1.6, -2.3), (193.72, 1.3, -3.4), L_DONE),
    "l-pine": ((190.4, 1.7, 2.8), (191.6, .6, 1.0), L_ALL),
})
PHASES = {"lean-order": "lean-to:ordered", "lean-frame": "lean-to:lean-to-frame", "lean-to": "lean-to:complete", "dock": "dock:complete", "cellar-order": "cellar:ordered", "cellar-dig": "cellar:cellar-dig", "cellar-walls": "cellar:cellar-walls", "cellar": "cellar:complete",
          "order": "greenhouse:ordered", "frame": "greenhouse:greenhouse-frame", "complete": "greenhouse:complete"}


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
        game.run("baseddiag site=barn blockers clear " + ("cellar" if stage.startswith("cellar") else "dock" if stage == "dock" else "lean-to" if stage.startswith("lean") else "greenhouse"), until="baseddiag: blockers=", max_wait_ms=8000)
        # An item in hand would show its placement ghost in every picture.
        game.run("baseddiag site=barn folder drop", max_wait_ms=3000)
        game.run("setweather clear", max_wait_ms=3000)
        game.run("settime " + args.time, max_wait_ms=3000)
        time.sleep(3)
        for name, (eye, target, only) in VIEWS.items():
            if args.views and name not in args.views.split(",") or only and stage not in only.split() or not only and stage not in ("order", "frame", "complete"):
                continue
            box = {"c-": CELLAR_BOX, "d-": DOCK_BOX, "l-": LEAN_BOX}.get(name[:2], BOX)
            view = {"name": name, "eye": eye, "target": target, "outside": True, "sight": "off"}
            entry = acceptance_shots.shoot(game, box, [view], os.path.join(args.out, stage))[0]
            ok = bool(entry.get("png"))
            failed += 0 if ok else 1
            print("%s view %s/%s %s" % ("PASS" if ok else "FAIL", stage, name, entry.get("png", entry.get("error", ""))), flush=True)
    print("%s barn views: %d failed" % ("FAIL" if failed else "PASS", failed))
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
