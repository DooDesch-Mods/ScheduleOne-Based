"""
The back room's foreman reaches his stations at the site table (turned along the annex path, block x -68.90..-67.80,
z 68.97..71.23) in every stage the table stands: ordered, clearing, posts, walls. Per stage at 12:00 it asks
`baseddiag site=motelroom workers` until the worker whose anchor is one of the foreman's two stations stands on it with
no failure (90 s). Before that, the ground under both stations must lie within 10 cm of the station's height, and no
station may stand inside the table's block. Prints PASS/FAIL per check; exit 1 on any FAIL.

    python -I _wt-Based-secretd/Tests/motel-foreman-table.py --slot mptest4
"""
import argparse
import json
import os
import re
import subprocess
import sys
import time

S1 = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "Workspace", "tools", "bridge", "s1.py"))
STATIONS = {"primary": (-68.35, .1, 68.55), "secondary": (-69.35, .06, 70.0)}
TABLE = (-68.90, 68.97, -67.80, 71.23)
STAGES = ["ordered", "backroom-clearing", "backroom-posts", "backroom-walls"]
results = []


def s1(slot, *args):
    p = subprocess.run([sys.executable, S1, "--slot", slot, *args], capture_output=True, text=True, encoding="utf-8", errors="replace")
    return p.stdout + p.stderr


def check(name, ok, detail):
    results.append(ok)
    print("%s %s | %s" % ("PASS" if ok else "FAIL", name, detail), flush=True)
    return ok


def foreman(text):
    """The worker diagnostics whose anchor is one of the foreman's stations, with the station's name."""
    for m in re.finditer(r"worker diagnostics: (\{.*?\})(?=\\n|\"|$|\n)", text):
        try:
            data = json.loads(m.group(1).replace('\\"', '"'))
        except ValueError:
            continue
        anchor = data.get("anchor")
        if not anchor:
            continue
        for name, (x, y, z) in STATIONS.items():
            if abs(anchor[0] - x) < .3 and abs(anchor[2] - z) < .3:
                return name, data
    return None, None


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    args = parser.parse_args()

    for name, (x, y, z) in STATIONS.items():
        inside = TABLE[0] < x < TABLE[2] and TABLE[1] < z < TABLE[3]
        check("%s station clear of the table" % name, not inside, "station %.2f,%.2f, table x %.2f..%.2f z %.2f..%.2f" % ((x, z) + TABLE))
        out = s1(args.slot, "ground", str(x), str(z), "--from-y", "2")
        m = re.search(r"\"(?:y|height|groundY|ground)\"\s*:\s*(-?\d+(?:\.\d+)?)", out)
        ground = float(m.group(1)) if m else None
        check("%s station on the ground" % name, ground is not None and abs(ground - y) <= .1,
              "ground %s, station y %.2f" % ("%.3f" % ground if ground is not None else out.strip()[-200:], y))

    for stage in STAGES:
        out = s1(args.slot, "run", "baseddiag site=motelroom phase backroom:%s" % stage)
        if not check("%s entered" % stage, "construction moved to" in out or "needs nothing" in out, out.strip()[-200:]):
            continue
        s1(args.slot, "time", "1200")
        deadline, name, data = time.time() + 90, None, None
        while time.time() < deadline:
            name, data = foreman(s1(args.slot, "run", "baseddiag site=motelroom workers"))
            if data and data.get("atAnchor") and not data.get("failure"):
                break
            time.sleep(5)
        ok = data is not None and data.get("atAnchor") and not data.get("failure")
        check("%s foreman at the table" % stage, bool(ok),
              "station %s, position %s, atAnchor %s, failure %s" % (name, data and data.get("position"), data and data.get("atAnchor"), data and data.get("failure"))
              if data else "no worker with a foreman station as anchor")

    print("===== %d PASS, %d FAIL" % (sum(results), len(results) - sum(results)), flush=True)
    sys.exit(0 if all(results) else 1)


if __name__ == "__main__":
    main()
