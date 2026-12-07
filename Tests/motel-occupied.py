"""Checks that taking the Motel Room annex back while an item stands on it is refused with the item's name
(MapExpansions PropertyExtensions: "property '...' added tile x,y is occupied by ...").

Puts the annex in 'complete', builds a mixing station on an annex tile (the annex builds its own grid on the motel
room, so the script tries each grid until one has expansion tiles), asks for 'phase annex:none', expects the refusal
naming the station, then removes the station and puts the annex back to 'complete'. Prints PASS/FAIL per step; exit 1
on any FAIL.

    python -I _wt-Based-<topic>/Tests/motel-occupied.py --slot mptest
"""
import argparse
import os
import re
import subprocess
import sys

S1 = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "Workspace", "tools", "bridge", "s1.py"))
results = []


def run(slot, cmd):
    p = subprocess.run([sys.executable, S1, "--slot", slot, "run", cmd], capture_output=True, text=True, encoding="utf-8",
                       errors="replace")
    out = p.stdout + p.stderr
    print("run %s -> %d\n%s" % (cmd, p.returncode, "\n".join("  " + l.strip()[-300:] for l in out.splitlines() if l.strip())[-2500:]),
          flush=True)
    return out


def check(name, ok, detail):
    results.append(ok)
    print("%s  %s - %s" % ("PASS" if ok else "FAIL", name, detail), flush=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", default="mptest")
    args = parser.parse_args()
    out = run(args.slot, "baseddiag site=motelroom phase complete")
    check("annex-complete", "moved to complete" in out or "needs nothing" in out, "phase complete answered")
    m = None
    for grid in (1, 0, 2):
        out = run(args.slot, "mxreach place motelroom mixingstation wing 0 %d" % grid)
        m = re.search(r"built mixingstation on expansion tile (-?\d+),(-?\d+) of grid (\d+)", out)
        if m or "has no grid" in out:
            break
    check("placed", m is not None, m.group(0) if m else "no 'built mixingstation' line on grids 1, 0, 2")
    if m:
        x, y, grid = int(m.group(1)), int(m.group(2)), int(m.group(3))
        out = run(args.slot, "baseddiag site=motelroom phase annex:none")
        hit = re.search(r"added tile -?\d+,-?\d+ is occupied by ([^\r\n]+)", out)
        check("refusal-names-item", hit is not None and "ixing" in hit.group(1),
              hit.group(0)[:200] if hit else "no 'is occupied by' line")
        # mxreach clear matches tile coordinates on every grid of the property, so the rect stays on the station's
        # footprint to leave the motel room's own items alone.
        out = run(args.slot, "mxreach clear motelroom %d %d %d %d" % (x, y, x + 1, y + 1))
        check("station-removed", "removed 0 items" not in out and "removed" in out, "grid %d, tiles %d,%d..%d,%d" % (grid, x, y, x + 1, y + 1))
    out = run(args.slot, "baseddiag site=motelroom phase complete")
    check("back-to-complete", "moved to complete" in out or "needs nothing" in out, "phase complete answered")
    print("===== %d PASS, %d FAIL" % (sum(results), len(results) - sum(results)), flush=True)
    sys.exit(0 if all(results) else 1)


if __name__ == "__main__":
    main()
