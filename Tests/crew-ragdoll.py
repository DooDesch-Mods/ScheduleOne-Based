"""Based#223: a construction worker knocked down and picked up while the annex is built. The game must keep running
(every console round trip answers within three seconds), the worker must come back to work once he is up, and the log
must show no error from the crew while he lies ragdolled, is dragged, or the working day ends under him.

Knock-downs go through the game's own NPC.SendImpact and ActivateRagdoll (baseddiag hit|ragdoll), the pick-up through
the game's DragManager (baseddiag drag). Prints PASS/FAIL per check.

    python -I Tests/crew-ragdoll.py --slot mptest5
"""
import argparse
import os
import re
import sys
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "Workspace", "tools", "bridge"))
from s1 import Game  # noqa: E402

SITE = "site=motelroom"
failed = 0


def check(name, ok, detail=""):
    global failed
    print("%s %s%s" % ("PASS" if ok else "FAIL", name, "" if ok else " | " + str(detail)[-400:].replace("\n", " ")), flush=True)
    if not ok:
        failed += 1
    return ok


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    args = parser.parse_args()
    g = Game(args.slot)
    log = g.log_path()
    slowest = [0.0]

    def lines(command, until, wait_ms=10000):
        t0 = time.time()
        answer = g.run(command, until=until, max_wait_ms=wait_ms)
        slowest[0] = max(slowest[0], time.time() - t0)
        return "\n".join(l["text"] for l in (answer.get("result") or {}).get("lines", []))

    def state(who):
        text = lines("baseddiag npcstate " + who, "npcstate")
        found = re.findall(r"npcstate based_motel_%s; (.*)" % who, text)
        return found[-1] if found else text[-300:]

    lines("baseddiag %s phase annex:annex-walls" % SITE, "construction moved to|already|not", 30000)
    lines("time 1000", "time")
    time.sleep(10)
    check("foreman at work and conscious", "conscious=True" in state("foreman") and "ragdolled=False" in state("foreman"), state("foreman"))
    g.world("teleport", {"x": -67.0, "y": 0.3, "z": 74.6}, 8000)
    time.sleep(2)
    mark = os.path.getsize(log)

    for who in ("foreman", "carpenter"):
        lines("baseddiag heal " + who, "heal")
        time.sleep(1.5)
        lines("baseddiag ragdoll " + who, "ragdoll")
        s = state(who)
        check("%s ragdolled by a knock" % who, "ragdolled=True" in s, s)
        lines("baseddiag drag " + who, "drag")
        time.sleep(3)
        lines("baseddiag drag %s stop" % who, "drag")
        for _ in range(5):
            time.sleep(2)
            s = state(who)
            if "ragdolled=False" in s:
                break
        check("%s gets up again" % who, "ragdolled=False" in s and "conscious=True" in s, s)

    # Knocked out, picked up, and the working day ends and starts again while he lies there.
    for kind in ("heavy", "heavy", "heavy"):
        lines("baseddiag hit foreman " + kind, "baseddiag: hit")
        time.sleep(.5)
    s = state("foreman")
    check("foreman knocked out", "conscious=False" in s, s)
    lines("baseddiag drag foreman", "drag")
    for hour in ("2100", "1000"):
        lines("time " + hour, "time")
        for _ in range(3):
            time.sleep(2)
            s = state("foreman")
        check("answers at %s with the foreman knocked out and dragged" % hour, "conscious=False" in s, s)
    lines("baseddiag drag foreman stop", "drag")
    lines("baseddiag heal foreman", "heal")
    for _ in range(5):
        time.sleep(2)
        s = state("foreman")
        if "ragdolled=False" in s:
            break
    check("foreman back on his feet after waking", "ragdolled=False" in s and "conscious=True" in s, s)

    check("every console round trip answered within 3 s", slowest[0] < 3.0, "slowest %.1f s" % slowest[0])
    with open(log, "rb") as f:
        f.seek(mark)
        text = f.read().decode("utf-8", "replace")
    errors = [l for l in text.splitlines() if re.search(r"\[ERROR\]|Exception", l) and "Database is not set on VOEmitter" not in l]
    check("no error in the log during the run", not errors, errors[:3])
    print("===== %d FAIL" % failed, flush=True)
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
