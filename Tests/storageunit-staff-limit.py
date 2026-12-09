"""
Storage Unit with every build finished: the employee limit holds when another mod lowers it, Manny hires up to the
rooms' 8, a save and load keeps everyone, and the player walks up the outside stair and through the loft door.

A player with Operations Manager could hire no more than the game's 3 at the finished Storage Unit: that mod keeps a
limit per property and writes it back after Based raised it. `baseddiag limit <n>` writes the limit the same way.

Needs Debug builds of MapExpansions (`mapedit walk`) and Based (`baseddiag`) in a running test slot whose save owns
the Storage Unit:

    pwsh -File Workspace/tools/session/session.ps1 -Slot mptest3 -Build MapExpansions,_wt-Based-<topic> -NoApp
    python _wt-Based-<topic>/tests/storageunit-staff-limit.py --slot mptest3 [--no-jump] [--no-reload]

Checks, each PASS or FAIL:
  limit 8               every build finished gives 8 places and a limit of 8
  check same frame      a limit lowered to 3 and Manny's check in one frame: the check accepts, the limit is 8 again
  lowered warning       the first lowering logs a warning naming the old and the restored limit
  tick restores         a limit lowered to 3 is 8 again two seconds later
  hire past 3           addemployee hires up to 4 after a lowering
  after load            the limit is 8 and every employee is back after a save and load (skipped with --no-reload)
  fill to 8 / full      hires up to 8 succeed; Manny refuses the 9th with "Employee limit reached (8/8)"
  at their places       all eight employees wait at their places outside
  stair                 with them there, the player walks from the hall's mouth up the stair onto the landing
  loft door             the door opens and the player walks through it into the loft
  way to the fire       the player walks from the hall's mouth past the stair pair's corner towards the fire
"""
import argparse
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

SITE = "site=storageunit"
CODE = "storageunit"
TYPES = ["botanist", "handler", "chemist", "cleaner"]
STAFF = re.compile(r"baseddiag: staff (\d+)/(\d+), places (\d+)")
WAITING = re.compile(r"baseddiag: employee (.+?) index \d+ at \((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\), waits at \((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\)")
results = []


def cli(slot, *args):
    proc = subprocess.run([sys.executable, os.path.join(ROOT, "Workspace", "tools", "bridge", "s1.py"), "--slot", slot, *args],
                          capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=420)
    return proc.returncode, proc.stdout + proc.stderr


def check(name, ok, detail=""):
    results.append((name, ok, detail))
    print("%s  %s%s" % ("PASS" if ok else "FAIL", name, ("  - " + str(detail)) if detail else ""), flush=True)
    return ok


def lines(reply):
    return [str(l.get("text", "")) for l in ((reply or {}).get("result") or {}).get("lines") or [] if isinstance(l, dict)]


def run(g, command, until=None, wait=20000):
    return "\n".join(lines(g.run(command, max_wait_ms=wait, until=until) if until else g.run(command, max_wait_ms=wait)))


def staff(g):
    text = run(g, "baseddiag %s staff" % SITE, r"baseddiag: staff")
    m = None
    for m in STAFF.finditer(text):
        pass
    return (int(m.group(1)), int(m.group(2)), int(m.group(3))) if m else None


def hire(g, n):
    kind = TYPES[n % len(TYPES)]
    return run(g, "addemployee %s %s" % (kind, CODE), r"Adding employee|capacity")


def reload(g):
    g.call("save_now", {}, timeout_ms=60000)
    time.sleep(3)
    g.call("return_to_menu", {}, timeout_ms=60000)
    time.sleep(8)
    for _ in range(6):
        reply = g.call("load_save", {"slot": 5}, timeout_ms=60000)
        if reply and reply.get("ok") and ((reply.get("result") or {}).get("loading")):
            break
        time.sleep(5)
    ok = cli(g.slot, "wait-ready", "--timeout", "300")[0] == 0
    # The world states and the staff places are applied a few seconds after the save reports ready.
    time.sleep(15)
    return ok


def walk(g, dx, dz, metres):
    return run(g, "mapedit walk %s %s %s" % (dx, dz, metres), r"\[dev\] walk:", 20000)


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
        cli(a.slot, "time", "0800")
        text = run(g, "baseddiag %s phase ray.storageunit-bay:complete" % SITE, r"construction moved to|baseddiag: .*(not|no |unknown)", 90000)
        check("every build finished", "construction moved to" in text, text[-200:])
    h = staff(g)
    if not check("limit 8", h is not None and h[1] == 8 and h[2] == 8, h):
        return summary()

    text = run(g, "baseddiag %s limit 3 check" % SITE, r"baseddiag: limit check")
    after = staff(g)
    check("check same frame", "limit check storageunit accepted" in text and after and after[1] == 8, "%s | %s" % (text.strip()[-220:], after))
    log = " | ".join(g.log(grep="Employee limit of storageunit was lowered to 3", lines=3))
    check("lowered warning", "[WARNING]" in log and "sets it back to 8" in log, log[-300:])

    run(g, "baseddiag %s limit 3" % SITE, r"baseddiag: limit of")
    time.sleep(2)
    after = staff(g)
    check("tick restores", after is not None and after[1] == 8, after)

    count = after[0] if after else 0
    while count < 4:
        run(g, "baseddiag %s limit 3" % SITE, r"baseddiag: limit of")
        hire(g, count)
        time.sleep(3)
        n = staff(g)
        if not check("hire %d" % (count + 1), n is not None and n[0] == count + 1, n):
            break
        count = n[0]
    check("hire past 3", count >= 4, count)

    if not a.no_reload:
        if check("save loaded again", reload(g)):
            n = staff(g)
            check("after load", n is not None and n[1] == 8 and n[0] == count, "%s, expected %d/8" % (n, count))

    n = staff(g)
    count = n[0] if n else count
    while count < 8:
        hire(g, count)
        time.sleep(3)
        n = staff(g)
        if not check("fill hire %d" % (count + 1), n is not None and n[0] == count + 1, n):
            break
        count = n[0]
    check("fill to 8", count == 8, count)
    text = run(g, "baseddiag %s limit check" % SITE, r"baseddiag: limit check")
    check("full", "Employee limit reached (8/8)" in text, text.strip()[-200:])

    # Employees without a locker wait outside at their places; the stair is checked with all eight standing there.
    waiting = WAITING.findall(run(g, "baseddiag %s staff" % SITE, r"baseddiag: staff"))
    end = time.time() + 150
    while time.time() < end:
        far = [w for w in waiting if ((float(w[1]) - float(w[4])) ** 2 + (float(w[3]) - float(w[6])) ** 2) ** .5 > 1.0]
        if waiting and not far:
            break
        time.sleep(10)
        waiting = WAITING.findall(run(g, "baseddiag %s staff" % SITE, r"baseddiag: staff"))
    check("employees at their places", len(waiting) == 8 and not far, "%d listed, %d away: %s" % (len(waiting), len(far), [w[0] for w in far]))

    # From the hall's mouth straight up the stair, between the employees' places.
    cli(a.slot, "tp", "-9.84", "0.3", "95.0")
    time.sleep(1)
    text = walk(g, 0, 1, 10.5)
    m = re.search(r"to \((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\)", text)
    check("stair", "nothing stopped the player" in text and m and float(m.group(2)) > 4.0, text.strip()[-200:])
    door = g.call("interact", {"query": "Industrial Metal Door (2)"}, timeout_ms=10000)
    time.sleep(1.5)
    text = walk(g, 1, 0, 3)
    check("loft door", "nothing stopped the player" in text, "%s | %s" % (door, text.strip()[-200:]))
    # From the hall's mouth north past the stair pair's corner towards the fire barrel.
    cli(a.slot, "tp", "-10.85", "0.3", "96.0")
    time.sleep(1)
    text = walk(g, 0, 1, 3.3)
    check("way to the fire", "nothing stopped the player" in text, text.strip()[-200:])
    return summary()


def summary():
    failed = [r for r in results if not r[1]]
    print("\n===== %d PASS, %d FAIL" % (len(results) - len(failed), len(failed)))
    for name, _, detail in failed:
        print("FAIL  %s  - %s" % (name, detail))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
