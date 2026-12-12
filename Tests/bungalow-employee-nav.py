"""
In-game check that the employees' NavMesh at the Bungalow leaves out the ground under the low part of the outside stair,
the landing's posts and the carport's posts, so no employee is sent against their unseen blocks (Based#218).

  clear of ...       the Employee NavMesh lies at least 0.3 m from each sampled point under the low stair, from the
                     landing's two posts and from each of the six carport posts
  paths              employees still find complete paths from the street to the wait places by the stair and from the
                     gravel up the stair into both upper rooms
  walk past a post   an employee from the wait places by the stair walks along the north carport post row and back,
                     and arrives both ways within the time limit

Finishes the Bungalow, its storey and its carport and hires employees there when it has fewer than two. Needs Debug
builds of Based (`baseddiag`) and MapExpansions (`mxnav`) in a running test slot:

    pwsh -File Workspace/tools/session/session.ps1 -Build _wt-Based-<topic>,MapExpansions
    python _wt-Based-<topic>/Tests/bungalow-employee-nav.py --slot mptest

Prints PASS or FAIL per check and a summary line; exit 1 when a check failed.
"""
import argparse
import pathlib
import re
import subprocess
import sys
import time

S1 = pathlib.Path(__file__).resolve().parents[2] / "Workspace" / "tools" / "bridge" / "s1.py"
POST_X = (-168.5, -165.35, -162.2)
POST_Z = (104.45, 110.85)
# Under the low run, from the upright end block (x -166.8) toward the foot (x -162.46); the stair spans z 111.35 .. 112.85.
CLEAR = [("the low stair at %s" % x, x, 112.1) for x in (-166.3, -165.0, -164.2)] + \
        [("the landing's south post", -168.42, 111.42), ("the landing's north post", -168.42, 112.78)] + \
        [("carport post %s %s" % (x, z), x, z) for x in POST_X for z in POST_Z]
# The game's first wait place, moved by the storey to the gravel south of the stair.
PATHS = [("street to the wait place by the stair", "-160.5 -4 105", "-168.58 -4 110.0"),
         ("gravel up to the upper west room", "-160.5 -4 111.9", "-173 -0.65 112.5"),
         ("gravel up to the upper north-east room", "-160.5 -4 111.9", "-166.9 -0.65 118.5")]
FAILED = []


def s1(slot, *args):
    proc = subprocess.run([sys.executable, str(S1), "--slot", slot, *args], capture_output=True, text=True,
                          encoding="utf-8", errors="replace")
    return proc.stdout + proc.stderr


def check(name, ok, detail=""):
    print("%s %s%s" % ("PASS" if ok else "FAIL", name, " | %s" % detail if detail else ""), flush=True)
    if not ok:
        FAILED.append(name)


def walk(slot, name, who, target, limit):
    out = s1(slot, "run", "mxnav walk %s %s %s %s" % ((who,) + target), "--until", r"mxnav walk: .*(arrived|without arrival)",
             "--max-wait", str(int(limit * 1000) + 20000))
    done = re.search(r"mxnav walk: ([^ ]+) arrived after (\d+) s[^\r\n]*", out)
    if done:
        check(name, int(done.group(2)) <= limit, done.group(0))
        return done.group(1)
    failed = re.search(r"mxnav walk: watch ended without arrival[^\r\n]*", out)
    check(name, False, failed.group(0) if failed else "no walk result: " + out.strip()[-300:])
    return None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    a = ap.parse_args()
    s1(a.slot, "run", "mxbuy bungalow")
    s1(a.slot, "run", "baseddiag site=ray.bungalow phase complete")
    s1(a.slot, "run", "baseddiag site=ray.bungalow phase complete storey")
    out = s1(a.slot, "run", "baseddiag site=ray.bungalow phase complete carport")
    check("the carport stands complete", "ray.bungalow-carport" in out and not re.search(r"baseddiag:[^\n]*failed", out),
          out.strip()[-200:])
    count = re.search(r"bungalow has (\d+) employees", s1(a.slot, "run", "baseddiag site=ray.bungalow stuck"))
    for _ in range(max(0, 2 - int(count.group(1) if count else 0))):
        s1(a.slot, "run", "addemployee botanist bungalow")
    # Obstacles carve once their copy stands still; new hires walk in from the street.
    time.sleep(45)

    for label, x, z in CLEAR:
        out = s1(a.slot, "run", "mxnav sample %s -4 %s" % (x, z))
        hit = re.search(r"mxnav sample [^\n]* Employee: \(([^)]*)\) \(([\d.]+) m\)", out)
        if not hit:
            check("Employee NavMesh clear of " + label, False, out.strip()[-200:])
            continue
        px, py, pz = (float(v) for v in hit.group(1).split(","))
        away = ((px - x) ** 2 + (pz - z) ** 2) ** .5
        # Under the stair a hit on the treads above counts as clear: it is the walk up, not the ground below.
        check("Employee NavMesh clear of " + label, away >= .3 or py > -3.3, "nearest at %.2f m, y %.2f" % (away, py))

    for label, start, end in PATHS:
        out = s1(a.slot, "run", "mxnav path %s %s" % (start, end), "--until", "mxnav path")
        line = next((l for l in out.splitlines() if "mxnav path" in l and "status=" in l), "")
        check("path " + label, "status=PathComplete" in line, line.strip()[-200:] or out[-200:])

    # mxnav walk nearest picks the NPC nearest to the player: the player stands among the wait places by the stair, and
    # the employee found there walks to the west end of the north post row. From there east along the row and back; a
    # walk counts as arrived 2 m before its target, so both legs reach well past the middle post, whose centre lies on
    # the straight way within 0.4 m (block half width and agent radius).
    s1(a.slot, "tp", "-169.3", "-3.9", "109.3")
    time.sleep(2)
    who = walk(a.slot, "an employee reaches the west end of the north row", "nearest", (-169.6, -4, 110.4), 30)
    if who:
        walk(a.slot, "walk east past the north posts", who, (-160.6, -4, 110.6), 25)
        walk(a.slot, "walk west past the north posts", who, (-169.9, -4, 110.9), 25)

    print("%s bungalow-employee-nav: %d failed" % ("FAIL" if FAILED else "PASS", len(FAILED)))
    sys.exit(1 if FAILED else 0)


if __name__ == "__main__":
    main()
