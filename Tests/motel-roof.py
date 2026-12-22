"""
In-game check: nobody can stand on the motel's roof. The game's bake covers the long roof as a walkable piece without a
way down; a player saw somebody standing up there.

Needs a Debug build of Based (`baseddiag`) in a running test slot with a fresh save that has no motel employees:

    pwsh -File Workspace/tools/session/session.ps1 -Build _wt-Based-<topic> -NoApp
    python _wt-Based-<topic>/Tests/motel-roof.py --slot <slot>

Finishes the motel annex and hires two employees. Checks, each PASS or FAIL:
  roof not walkable      no Employee or Humanoid NavMesh over the motel between y 3.5 and 9
  places reachable       both places of the annex have a complete route from the street
  warp onto the roof     an employee warped above the roof ends up on a floor below it
  at their places        both employees wait within 1 m of their places
  after load             roof still not walkable and both employees at their places (skipped with --no-reload)
"""
import argparse
import os
import re
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = HERE
while not os.path.isfile(os.path.join(ROOT, "Workspace", "tools", "bridge", "s1.py")):
    parent = os.path.dirname(ROOT)
    if parent == ROOT:
        raise SystemExit("Workspace/tools/bridge/s1.py not found above " + HERE)
    ROOT = parent
sys.path.insert(0, os.path.join(ROOT, "Workspace", "tools", "bridge"))
from s1 import Game  # noqa: E402

SITE = "site=motelroom"
V = r"\((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\)"
STAFF = re.compile(r"baseddiag: staff (\d+)/(\d+)")
PLACE = re.compile(r"baseddiag: place ([01]) at " + V + r" route (\w+)")
EMPLOYEE = re.compile(r"baseddiag: employee (.+?) index (\d+) at " + V + r", waits at " + V)
SCAN = re.compile(r"baseddiag stuck roofscan: x .*?: \d+ cells, (\d+) walkable bands")
results = []


def check(name, ok, detail=""):
    results.append(ok)
    print("%s  %s%s" % ("PASS" if ok else "FAIL", name, ("  - " + str(detail)) if detail else ""), flush=True)
    return ok


def run(g, command, until, wait=30000):
    reply = g.run(command, until=until, max_wait_ms=wait)
    return "\n".join(str(l.get("text", "")) for l in ((reply or {}).get("result") or {}).get("lines") or [] if isinstance(l, dict))


def roof(g, label):
    text = run(g, "baseddiag %s stuck roofscan -84 74 -66 116 3.5 9" % SITE, r"walkable bands")
    m = SCAN.search(text)
    check(label, m is not None and m.group(1) == "0", "%s walkable bands" % m.group(1) if m else "no scan result")


def staff(g):
    text = run(g, "baseddiag %s staff" % SITE, r"baseddiag: staff")
    text = text[max(text.rfind("baseddiag: staff "), 0):]
    head = STAFF.search(text)
    places = {int(p.group(1)): p.group(5) for p in PLACE.finditer(text)}
    employees = [(e.group(1), tuple(map(float, e.group(3, 4, 5))), tuple(map(float, e.group(6, 7, 8)))) for e in EMPLOYEE.finditer(text)]
    return (int(head.group(1)) if head else -1), places, employees


def at_places(g, label, timeout=90):
    end = time.time() + timeout
    while True:
        _, _, employees = staff(g)
        off = ["%s at %s, waits at %s" % (n, p, w) for n, p, w in employees
               if abs(p[0] - w[0]) > 1 or abs(p[2] - w[2]) > 1 or abs(p[1] - w[1]) > 1]
        if len(employees) == 2 and not off:
            return check(label, True)
        if time.time() > end:
            return check(label, False, "%d employees; %s" % (len(employees), "; ".join(off)))
        time.sleep(5)


def reload(g, save):
    g.call("save_now", {}, timeout_ms=60000)
    time.sleep(3)
    g.call("return_to_menu", {}, timeout_ms=60000)
    time.sleep(8)
    # The menu refuses a load while it is still tearing the last one down.
    for attempt in range(6):
        reply = g.call("load_save", {"slot": save}, timeout_ms=60000)
        if reply and reply.get("ok") and (reply.get("result") or {}).get("loading"):
            break
        print("      load_save attempt %d not accepted: %s" % (attempt + 1, reply), flush=True)
        time.sleep(5)
    ready, last = g.wait_ready(timeout=300, interval=5, say=lambda s: None)
    if check("after load: the save loads", ready, "" if ready else str(last)):
        time.sleep(20)
        roof(g, "after load: roof not walkable")
        at_places(g, "after load: at their places")


def summary():
    print("\n===== %d PASS, %d FAIL" % (results.count(True), results.count(False)))
    return 1 if False in results else 0


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--save", type=int, default=5)
    parser.add_argument("--no-reload", action="store_true")
    parser.add_argument("--reload-only", action="store_true", help="only the after-load checks, on a game the script ran before")
    args = parser.parse_args()
    g = Game(args.slot)

    if args.reload_only:
        reload(g, args.save)
        return summary()
    run(g, "baseddiag %s phase complete" % SITE, r"construction moved to complete", 60000)
    time.sleep(6)
    for kind in ("botanist", "handler"):
        run(g, "addemployee %s motelroom" % kind, r"Adding employee")
        time.sleep(3)
    count, places, _ = staff(g)
    if not check("two motel employees hired", count == 2, "%d employees" % count):
        return 1
    check("places reachable", places == {0: "PathComplete", 1: "PathComplete"}, places)
    roof(g, "roof not walkable")
    at_places(g, "at their places")

    _, _, employees = staff(g)
    name = employees[0][0].split()[0]
    run(g, "baseddiag %s stuck put %s -72 5 95" % (SITE, name), r"stuck put")
    time.sleep(3)
    _, _, employees = staff(g)
    height = employees[0][1][1]
    check("warp onto the roof", height < 2.0, "y %.2f after the warp" % height)
    at_places(g, "at their places after the warp")

    if not args.no_reload:
        reload(g, args.save)
    return summary()


if __name__ == "__main__":
    sys.exit(main())
