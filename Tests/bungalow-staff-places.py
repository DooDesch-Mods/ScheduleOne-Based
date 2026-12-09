"""
Bungalow with every build finished: the employees above the game's five wait outside beside the game's own places,
not in the middle of the west room. A player reported the extra employees standing in the first room.

Needs a Debug build of Based (`baseddiag`) in a running test slot whose save owns the Bungalow and no employees there:

    pwsh -File Workspace/tools/session/session.ps1 -Slot mptest3 -Build MapExpansions,_wt-Based-<topic> -NoApp
    python _wt-Based-<topic>/Tests/bungalow-staff-places.py --slot mptest3 [--no-jump] [--no-reload]

Checks, each PASS or FAIL:
  limit 10              every build finished gives a limit of 10 and 10 places
  place N outside       each place Based adds stands outside the house and the sunroom
  place N reachable     each place has a complete route from the street and lies on the walking map
  places apart          every two places stand at least 0.9 m apart
  hires to 10           addemployee fills the Bungalow
  at their places       every employee on a place Based added waits within 1 m of it, none inside the house
  after load            the same places and every employee after a save and load (skipped with --no-reload)
"""
import argparse
import math
import os
import re
import subprocess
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

SITE = "site=bungalow"
CODE = "bungalow"
TYPES = ["botanist", "handler", "chemist", "cleaner"]
GAME_PLACES = 5
# The house's rooms (the plan's west room, north-west room and main room) and the sunroom west of them, as x0, z0,
# x1, z1. The porch and the game's own places lie east of the west room, outside.
INSIDE = {"west room": (-176.0, 109.35, -170.0, 115.35), "north-west room": (-176.0, 115.5, -170.0, 121.5),
          "main room": (-170.0, 115.5, -163.85, 121.5), "sunroom": (-183.5, 108.5, -176.0, 121.5)}
V = r"\((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\)"
STAFF = re.compile(r"baseddiag: staff (\d+)/(\d+), places (\d+)")
PLACE = re.compile(r"baseddiag: place (\d+) at " + V + r" route (\w+), mesh ([\d.]+) m away")
EMPLOYEE = re.compile(r"baseddiag: employee (.+?) index (\d+) at " + V + r", waits at " + V)
results = []


def cli(slot, *args):
    proc = subprocess.run([sys.executable, os.path.join(ROOT, "Workspace", "tools", "bridge", "s1.py"), "--slot", slot, *args],
                          capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=420)
    return proc.returncode, proc.stdout + proc.stderr


def check(name, ok, detail=""):
    results.append((name, ok, detail))
    print("%s  %s%s" % ("PASS" if ok else "FAIL", name, ("  - " + str(detail)) if detail else ""), flush=True)
    return ok


def run(g, command, until, wait=20000):
    reply = g.run(command, until=until, max_wait_ms=wait)
    return "\n".join(str(l.get("text", "")) for l in ((reply or {}).get("result") or {}).get("lines") or [] if isinstance(l, dict))


def staff(g):
    text = run(g, "baseddiag %s staff" % SITE, r"baseddiag: staff")
    tail = text[text.rfind("baseddiag: staff "):] if "baseddiag: staff " in text else ""
    m = STAFF.search(tail)
    head = (int(m.group(1)), int(m.group(2)), int(m.group(3))) if m else None
    places = {int(p.group(1)): ((float(p.group(2)), float(p.group(4))), p.group(5), float(p.group(6))) for p in PLACE.finditer(tail)}
    employees = [(e.group(1), int(e.group(2)), (float(e.group(3)), float(e.group(5))), (float(e.group(6)), float(e.group(8))))
                 for e in EMPLOYEE.finditer(tail)]
    return head, places, employees


def inside(p):
    return [n for n, (x0, z0, x1, z1) in INSIDE.items() if x0 < p[0] < x1 and z0 < p[1] < z1]


def reload(g, slot):
    g.call("save_now", {}, timeout_ms=60000)
    time.sleep(3)
    g.call("return_to_menu", {}, timeout_ms=60000)
    time.sleep(8)
    for _ in range(6):
        reply = g.call("load_save", {"slot": 5}, timeout_ms=60000)
        if reply and reply.get("ok") and ((reply.get("result") or {}).get("loading")):
            break
        time.sleep(5)
    ok = cli(slot, "wait-ready", "--timeout", "300")[0] == 0
    # The world states and the staff places are applied a few seconds after the save reports ready.
    time.sleep(15)
    return ok


def wait_at_places(g, label):
    end = time.time() + 180
    head, places, employees = staff(g)
    while time.time() < end:
        away = [e for e in employees if e[1] >= GAME_PLACES and math.dist(e[2], e[3]) > 1.0]
        if head and employees and len(employees) == head[0] and not away:
            break
        time.sleep(10)
        head, places, employees = staff(g)
    # Only the employees on Based's places: one on a game place may be at work inside.
    ours = [e for e in employees if e[1] >= GAME_PLACES]
    away = [(e[0], e[1]) for e in ours if math.dist(e[2], e[3]) > 1.0]
    check("%s: at their places" % label, head is not None and len(ours) == head[0] - GAME_PLACES and not away, "%s, away %s" % (head, away))
    indoors = [(e[0], e[1], inside(e[2])) for e in ours if inside(e[2])]
    check("%s: nobody on Based's places waits inside" % label, not indoors, indoors)
    return places


def main():
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8", errors="replace")
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--no-jump", action="store_true", help="the save already has every build finished")
    ap.add_argument("--no-reload", action="store_true")
    a = ap.parse_args()
    g = Game(a.slot)

    if not a.no_jump:
        cli(a.slot, "time", "1200")
        for upgrade in ("", " storey", " sunroom", " carport", " deck"):
            text = run(g, "baseddiag %s phase complete%s" % (SITE, upgrade), r"construction moved to|baseddiag: .*(not|no |unknown)", 90000)
            check("build complete%s" % (upgrade or " (permit)"), "construction moved to" in text, text.strip()[-200:])
    head, places, _ = staff(g)
    if not check("limit 10", head is not None and head[1] == 10 and head[2] == 10, head):
        return summary()

    ours = {i: p for i, p in places.items() if i >= GAME_PLACES}
    for i, (at, route, mesh) in sorted(ours.items()):
        check("place %d outside" % i, not inside(at), "%s in %s" % (at, inside(at)) if inside(at) else str(at))
        check("place %d reachable" % i, route == "PathComplete" and mesh < .3, "route %s, mesh %.2f" % (route, mesh))
    pts = [p[0] for p in places.values()]
    closest = min(math.dist(p, q) for i, p in enumerate(pts) for q in pts[i + 1:])
    check("places apart", closest >= .9, "closest %.2f m" % closest)

    count = head[0]
    while count < head[1]:
        run(g, "addemployee %s %s" % (TYPES[count % len(TYPES)], CODE), r"Adding employee|capacity")
        time.sleep(3)
        n, _, _ = staff(g)
        if not check("hire %d" % (count + 1), n is not None and n[0] == count + 1, n):
            break
        count = n[0]
    check("hires to 10", count == 10, count)
    before = wait_at_places(g, "first load")

    if not a.no_reload and check("save loaded again", reload(g, a.slot)):
        after = wait_at_places(g, "after load")
        moved = [i for i in before if i not in after or math.dist(before[i][0], after[i][0]) > .05]
        check("after load: same places", not moved and len(after) == len(before), moved)
    return summary()


def summary():
    failed = [r for r in results if not r[1]]
    print("\n===== %d PASS, %d FAIL" % (len(results) - len(failed), len(failed)))
    for name, _, detail in failed:
        print("FAIL  %s  - %s" % (name, detail))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
