"""
In-game check: employees a second mod adds at the motel wait somewhere they can stand, before and after its rooms are
built, and one of them works. A player raised the limit with Actually Working Employees and found employees on the roof:
their waiting places lay in rooms that were not built.

Needs Debug builds of Based and Actually Working Employees in a running test slot with a fresh save:

    pwsh -File Workspace/tools/session/session.ps1 -Build _wt-Based-<topic>,ActuallyWorkingEmployees -NoApp
    python _wt-Based-<topic>/Tests/motel-extra-staff.py --slot <slot>

Raises the limit to 8 and hires 8 at the motel with nothing built, then finishes the annex, then the back room.
Checks after each step, each PASS or FAIL:
  places walkable        every waiting place has a complete route from the street
  at their places        every employee waits within 1.2 m of its place, on its level
  on the ground floor    no employee stands under the motel or on a roof (y between -0.6 and 1.5)
and at the end:
  after load             the same checks after a save and load (skipped with --no-reload)
  an extra one works     a chemist hired past the built places starts a cook (skipped with --no-work)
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
TYPES = ["botanist", "handler", "chemist", "cleaner"]
COUNT = 8
V = r"\((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\)"
STAFF = re.compile(r"baseddiag: staff (\d+)/(\d+)")
PLACE = re.compile(r"baseddiag: place (\d+) at " + V + r" route (\w+)")
EMPLOYEE = re.compile(r"baseddiag: employee (.+?) index (\d+) at " + V + r", waits at " + V)
results = []


def check(name, ok, detail=""):
    results.append(ok)
    print("%s  %s%s" % ("PASS" if ok else "FAIL", name, ("  - " + str(detail)) if detail else ""), flush=True)
    return ok


def run(g, command, until, wait=30000):
    reply = g.run(command, until=until, max_wait_ms=wait)
    return "\n".join(str(l.get("text", "")) for l in ((reply or {}).get("result") or {}).get("lines") or [] if isinstance(l, dict))


def staff(g):
    text = run(g, "baseddiag %s staff" % SITE, r"baseddiag: staff")
    text = text[max(text.rfind("baseddiag: staff "), 0):]
    head = STAFF.search(text)
    places = {int(p.group(1)): (tuple(map(float, p.group(2, 3, 4))), p.group(5)) for p in PLACE.finditer(text)}
    employees = [(e.group(1), tuple(map(float, e.group(3, 4, 5))), tuple(map(float, e.group(6, 7, 8)))) for e in EMPLOYEE.finditer(text)]
    return (int(head.group(1)) if head else -1), places, employees


def off_place(employees):
    return [(n, p, w) for n, p, w in employees if abs(p[0] - w[0]) > 1.2 or abs(p[2] - w[2]) > 1.2 or abs(p[1] - w[1]) > 1]


def settled(g, label, timeout=150):
    end = time.time() + timeout
    while True:
        count, places, employees = staff(g)
        if len(employees) == COUNT and not off_place(employees) or time.time() > end:
            break
        time.sleep(8)
    bad = {i: p for i, p in places.items() if i < COUNT and p[1] != "PathComplete"}
    check("%s: places walkable" % label, len(places) >= COUNT and not bad, "%d places; %s" % (len(places), bad or "all"))
    off = off_place(employees)
    check("%s: at their places" % label, len(employees) == COUNT and not off,
          "%d employees; %s" % (len(employees), "; ".join("%s at %s, waits at %s" % o for o in off) or "all"))
    low_high = ["%s at %s" % (n, p) for n, p, _ in employees if not -0.6 <= p[1] <= 1.5]
    check("%s: on the ground floor" % label, employees and not low_high, "; ".join(low_high))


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
        settled(g, "after load")


def work(g):
    run(g, "awe set property.employeecapacity %d" % (COUNT + 1), r"employeecapacity")
    time.sleep(3)
    run(g, "awe chemcook place motelroom", r"chemcook")
    time.sleep(20)
    run(g, "awe chemcook setup", r"chemcook\] setup")
    end = time.time() + 180
    progress = None
    while time.time() < end and not progress:
        time.sleep(8)
        text = run(g, "awe chemcook status", r"chemcook\] station")
        progress = re.search(r"chemcook\] station=.*?progress=([1-9]\d*/\d+)", text)
    check("an extra one works: the chemist's cook runs", progress is not None, progress.group(1) if progress else "no progress")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--save", type=int, default=5)
    parser.add_argument("--no-reload", action="store_true")
    parser.add_argument("--no-work", action="store_true")
    parser.add_argument("--reload-only", action="store_true", help="only save, load and check a game the script ran before")
    args = parser.parse_args()
    g = Game(args.slot)
    if args.reload_only:
        reload(g, args.save)
        print("\n===== %d PASS, %d FAIL" % (results.count(True), results.count(False)))
        return 1 if False in results else 0

    run(g, "awe set property.enableemployeecapacityoverride true", r"enableemployeecapacityoverride")
    run(g, "awe set property.employeecapacity %d" % COUNT, r"employeecapacity")
    time.sleep(5)
    for i in range(COUNT):
        run(g, "addemployee %s motelroom" % TYPES[i % len(TYPES)], r"Adding employee")
        time.sleep(2)
    count, _, _ = staff(g)
    if not check("%d motel employees hired" % COUNT, count == COUNT, "%d employees" % count):
        return 1
    settled(g, "nothing built")
    run(g, "baseddiag %s phase complete" % SITE, r"construction moved to complete", 60000)
    time.sleep(8)
    settled(g, "annex built")
    run(g, "baseddiag %s phase backroom:complete" % SITE, r"construction moved to complete", 60000)
    time.sleep(8)
    settled(g, "back room built")
    if not args.no_reload:
        reload(g, args.save)
    if not args.no_work:
        work(g)
    print("\n===== %d PASS, %d FAIL" % (results.count(True), results.count(False)))
    return 1 if False in results else 0


if __name__ == "__main__":
    sys.exit(main())
