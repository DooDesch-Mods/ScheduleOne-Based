"""The Bungalow sunroom is built although something stands just inside the sliding door, and the game still saves.

A carving box stands in for a placed machine. Needs Debug builds of Based (`baseddiag`) and MapExpansions (`mxnav`)
in a running test slot with a save that has no sunroom yet.

    python tests/sunroom-seam.py --slot mptest
"""
import argparse
import os
import subprocess
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))


def _bridge():
    folder = _here
    for _ in range(6):
        candidate = os.path.join(folder, "Workspace", "tools", "bridge")
        if os.path.isfile(os.path.join(candidate, "s1.py")):
            return candidate
        folder = os.path.dirname(folder)
    raise SystemExit("[sunroom-seam] Workspace/tools/bridge/s1.py not found above " + _here)


S1 = os.path.join(_bridge(), "s1.py")
FAILED = []


def run(slot, command, until, wait=20000):
    done = subprocess.run([sys.executable, S1, "--slot", slot, "run", command, "--until", until, "--max-wait", str(wait)],
                          capture_output=True, text=True, encoding="utf-8", errors="replace")
    return done.stdout + done.stderr


def check(name, ok, detail=""):
    print(("PASS " if ok else "FAIL ") + name + (": " + str(detail) if detail != "" else ""), flush=True)
    if not ok:
        FAILED.append(name)


def line(out, *words):
    return next((l.strip() for l in out.splitlines() if all(w in l for w in words)), "")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    a = ap.parse_args()
    run(a.slot, "setowned bungalow", "bungalow|owned", 4000)
    out = run(a.slot, "mxnav carve -175.3 -3.7 111.4 2 1 2", "mxnav carve on", 6000)
    check("something stands inside the sliding door", "mxnav carve on" in out, out.strip()[-200:])
    if FAILED:
        sys.exit(1)
    time.sleep(2.0)
    out = run(a.slot, "baseddiag site=bungalow phase ray.bungalow-sunroom:sunroom-glass",
              "applying world state based_bungalow|World states requested: .*based_bungalow_sunroom/glass|baseddiag phase (failed|usage)",
              90000)
    failed = line(out, "applying world state")
    requested = line(out, "World states requested", "based_bungalow_sunroom/glass")
    check("the sunroom's frames are built", bool(requested) and not failed, (failed or requested or out.strip())[-260:])
    time.sleep(3.0)
    out = run(a.slot, "baseddiag site=bungalow phase ray.bungalow-sunroom:complete",
              "applying world state based_bungalow|World states requested: .*based_bungalow_sunroom/complete|baseddiag phase (failed|usage)",
              90000)
    failed = line(out, "applying world state")
    requested = line(out, "World states requested", "based_bungalow_sunroom/complete")
    check("the finished sunroom is built", bool(requested) and not failed, (failed or requested or out.strip())[-260:])
    time.sleep(3.0)
    out = run(a.slot, "save", "Saving game to|Save blocked", 30000)
    check("the game saves", "Saving game to" in out and "Save blocked" not in out,
          (line(out, "Save blocked") or line(out, "Saving game to") or out.strip())[-260:])
    run(a.slot, "mxnav carve off", "carve off", 4000)
    print("%s sunroom-seam: %d failed" % ("PASS" if not FAILED else "FAIL", len(FAILED)))
    sys.exit(1 if FAILED else 0)


if __name__ == "__main__":
    main()
