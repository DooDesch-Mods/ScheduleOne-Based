"""Based#181: the motel cellar's last night ("Walls and stairs" -> finished) must go through while things stand in the
annex. The cellar takes only the annex's north row west and east of the breakthrough (the false wall); before
MapExpansions reshaped extensions in place, any item on any annex tile paused construction with "the expansion could not
be applied" (log: "added tile 4,0 is occupied by blackrubbermat_4x4").

Steps, each PASS/FAIL:
  1. cellar at 'cellar-shell' (annex and the other prerequisites complete)
  2. a black rubber mat on the annex's own grid, away from the north row (as in the report)
  3. cellar to 'complete': no refusal, no Based failure
  4. the mat still stands on its tiles
  5. back to 'cellar-shell', a second mat in the annex's north-west corner (row 0, which the false wall takes)
  6. cellar to 'complete' is refused naming that mat (the row must stay clear, as the plan says)
  7. corner mat removed, cellar to 'complete' goes through; the first mat is removed, cellar back to 'complete'

    python -I _wt-Based-<topic>/Tests/motel-cellar-occupied.py --slot mptest3
"""
import argparse
import os
import re
import subprocess
import sys

S1 = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "Workspace", "tools", "bridge", "s1.py"))
MAT = "blackrubbermat_4x4"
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
    return ok


def moved(out, phase):
    return ("moved to " + phase) in out or "needs nothing" in out


def failed(out):
    return "is occupied by" in out or "could not be applied" in out or "applying world state" in out or "has a mounted item" in out


def phase(slot, phase_id):
    return run(slot, "baseddiag site=motelroom phase cellar:" + phase_id)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", default="mptest3")
    args = parser.parse_args()
    s = args.slot

    out = phase(s, "cellar-shell")
    check("shell", moved(out, "cellar-shell") and not failed(out), "cellar at cellar-shell")

    # The annex builds its own grid on the motel room; find it by name.
    grid, mat = None, None
    for g in range(1, 6):
        out = run(s, "mxreach place motelroom %s wing 0 %d" % (MAT, g))
        m = re.search(r"built %s on expansion tile (-?\d+),(-?\d+) of grid (\d+) \(([^,]+)," % MAT, out)
        if m and "annex" in m.group(4) and "cellar" not in m.group(4):
            grid, mat = g, (int(m.group(1)), int(m.group(2)))
            break
        if m:  # built on another expansion's grid: take it away again
            x, y = int(m.group(1)), int(m.group(2))
            run(s, "mxreach clear motelroom %d %d %d %d" % (x, y, x + 3, y + 3))
        if "has no grid" in out:
            break
    if not check("mat-placed", grid is not None and mat[0] > 0, "grid %s tile %s" % (grid, mat)):
        return finish()

    out = phase(s, "complete")
    check("cellar-with-mat", moved(out, "complete") and not failed(out),
          "construction finished with the mat in the annex" if not failed(out) else "refused: " + (re.search(r"[^\r\n]*(occupied|could not be applied|applying world state)[^\r\n]*", out) or [""])[0][:250])

    out = run(s, "mxreach at motelroom %s %d %d 0 %d" % (MAT, mat[0], mat[1], grid))
    check("mat-stays", "is occupied by" in out and MAT in out, "the mat's tile is still taken by it")

    out = phase(s, "cellar-shell")
    check("back-to-shell", moved(out, "cellar-shell") and not failed(out), "cellar back at cellar-shell, mat kept")

    corner = None
    for x, y in ((0, 0), (0, 3), (3, 0), (3, 3)):
        out = run(s, "mxreach at motelroom %s %d %d 0 %d" % (MAT, x, y, grid))
        if "mxreach at: built" in out:
            corner = (x, y)
            break
    if check("corner-mat-placed", corner is not None, "corner mat at %s" % (corner,)):
        out = phase(s, "complete")
        hit = re.search(r"added tile (-?\d+),(-?\d+) is occupied by ([^\r\n]+)", out)
        check("north-row-refused", hit is not None and MAT in hit.group(3) and hit.group(1) == "0",
              hit.group(0)[:200] if hit else "no 'is occupied by' line")
        cx, cy = corner
        out = run(s, "mxreach clear motelroom %d %d %d %d" % (cx, cy, cx + 3, cy + 3))
        out = phase(s, "complete")
        check("cellar-after-clearing", moved(out, "complete") and not failed(out), "construction finished once the row is clear")

    run(s, "mxreach clear motelroom %d %d %d %d" % (mat[0], mat[1], mat[0] + 3, mat[1] + 3))
    return finish()


def finish():
    print("===== %d PASS, %d FAIL" % (sum(results), len(results) - sum(results)), flush=True)
    sys.exit(0 if results and all(results) else 1)


if __name__ == "__main__":
    main()
