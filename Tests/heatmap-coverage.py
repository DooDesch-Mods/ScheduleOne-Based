"""
Temperature heatmap over every Based build: finishes every build of every site, opens each property's temperature view
and checks per grid that the heatmap's mask marks every placement tile, that no tile lies outside the mask, and that a
view on a floor above its grid's plane is lifted onto that floor. Takes one screenshot per checked floor for the eye.

Needs Debug builds of MapExpansions (`mxheat`) and Based (`baseddiag`) in a running test slot and a save where the
player owns all four sites (template `played`).

    python Tests/heatmap-coverage.py [--slot mptest] [--shots <folder>] [--no-build]
"""
import argparse
import json
import os
import re
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
S1 = os.path.normpath(os.path.join(HERE, "..", "..", "Workspace", "tools", "bridge", "s1.py"))
SITES = {
    "sweatshop": ["", "wing", "dock"],
    "storageunit": ["", "loft", "east", "south", "bay"],
    "bungalow": ["", "storey", "sunroom", "carport", "deck"],
    "motelroom": ["", "backroom", "dock", "cellar"],
}
# Floors a player builds on: (property, name, eye, target). Grid planes from `mxgrid <code>`.
VIEWS = [
    ("storageunit", "storage-ground", (-6.5, 2.4, 104.8), (-6.5, 0.1, 111.0)),
    ("storageunit", "storage-upper", (-2.0, 5.4, 97.0), (-2.0, 3.25, 106.0)),
    ("storageunit", "storage-upper-north", (-6.0, 5.4, 112.0), (-6.0, 3.25, 100.0)),
    ("bungalow", "bungalow-storey", (-170.0, 1.6, 112.0), (-170.0, -0.65, 118.0)),
    ("bungalow", "bungalow-sunroom", (-177.0, -1.6, 110.0), (-179.0, -3.7, 115.0)),
    ("bungalow", "bungalow-deck", (-184.0, -1.2, 110.0), (-190.0, -3.7, 112.0)),
    ("sweatshop", "sweatshop-wing", (-59.5, 2.2, 136.0), (-59.5, -0.25, 142.0)),
    ("motelroom", "motel-annex", (-68.0, 2.6, 78.0), (-72.0, 0.72, 82.0)),
]

results = []


def check(name, ok, detail=""):
    results.append((name, ok))
    print("%s  %s%s" % ("PASS" if ok else "FAIL", name, ("  - " + str(detail)) if detail else ""), flush=True)


def run(slot, cmd, wait=8000):
    out = subprocess.run([sys.executable, S1, "--slot", slot, "run", "--max-wait", str(wait), "--settle-ms", "2500", cmd],
                         capture_output=True, text=True).stdout
    return out.splitlines()


def shot(slot, eye, target):
    out = subprocess.run([sys.executable, S1, "--slot", slot, "cam", "shot", "--eye", *map(str, eye), "--target", *map(str, target),
                          "--sight", "off", "--hud", "hide", "--settle", "20", "--keep"], capture_output=True, text=True).stdout
    m = re.search(r'"path":\s*"([^"]+)"', out)
    return json.loads('"%s"' % m.group(1)) if m else None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest")
    ap.add_argument("--shots", default=os.path.join(HERE, "out", "heatmap"))
    ap.add_argument("--no-build", action="store_true", help="the builds already stand")
    a = ap.parse_args()
    os.makedirs(a.shots, exist_ok=True)

    if not a.no_build:
        for site, suffixes in SITES.items():
            for s in suffixes:
                log = run(a.slot, ("baseddiag site=%s phase complete %s" % (site, s)).strip(), 15000)
                ok = any("construction moved to complete" in l for l in log)
                check("%s %s: build complete" % (site, s or "main"), ok, "" if ok else (log[-1][-200:] if log else "no reply"))

    for site in SITES:
        log = run(a.slot, "mxheat %s on" % site, 4000)
        grids = [re.search(r"grid (\d+) of '\w+' has (\d+) tiles, the mask marks (\d+)", l) for l in log]
        grids = [g for g in grids if g]
        check("%s: heatmap knows its grids" % site, bool(grids), "" if grids else "no mxheat grid lines")
        for g in grids:
            i, tiles, marked = g.group(1), int(g.group(2)), int(g.group(3))
            check("%s grid %s: mask marks every tile" % (site, i), tiles == marked, "%d tiles, %d marked" % (tiles, marked))
        run(a.slot, "mxheat %s" % site, 2000)

    # No tile may be reported as outside the heatmap by this build.
    log = subprocess.run([sys.executable, S1, "--slot", a.slot, "log", "--grep", "outside the heatmap|stay uncoloured", "-n", "20"],
                         capture_output=True, text=True).stdout
    outside = [l for l in log.splitlines() if "uncoloured" in l]
    check("no tile outside a heatmap window", not outside, outside[-1][-220:] if outside else "")

    for code, name, eye, target in VIEWS:
        # The player stands at the floor, as with the clipboard: floor colliders switch off when nobody is near.
        subprocess.run([sys.executable, S1, "--slot", a.slot, "tp", str(target[0]), str(target[1] + 0.3), str(target[2])], capture_output=True)
        run(a.slot, "mxheat %s on" % code, 3000)
        path = shot(a.slot, eye, target)
        if path:
            dest = os.path.join(a.shots, name + ".png")
            with open(path, "rb") as f, open(dest, "wb") as g:
                g.write(f.read())
            print("SHOT  %s -> %s" % (name, dest), flush=True)
        else:
            check("%s: screenshot" % name, False, "no path")
        run(a.slot, "mxheat %s" % code, 2000)
    subprocess.run([sys.executable, S1, "--slot", a.slot, "cam", "release"], capture_output=True)

    lifted = subprocess.run([sys.executable, S1, "--slot", a.slot, "log", "--grep", "view lifted to", "-n", "40"],
                            capture_output=True, text=True).stdout
    for code, grid in (("storageunit", "storage-east-floor"), ("bungalow", "bungalow-storey-north")):
        ok = any(grid in l and "'%s'" % code in l for l in lifted.splitlines())
        check("%s: view on '%s' lifted onto its floor" % (code, grid), ok)

    # A lift is a floor a centimetre above its grid; more means furniture or a far-away floor was measured.
    high = []
    for l in lifted.splitlines():
        m = re.search(r"view lifted to (-?[\d.]+)", l)
        if m and float(m.group(1)) > 0.05:
            high.append(l)
    check("no view lifted more than 5 cm", not high, high[-1][-200:] if high else "")

    failed = [n for n, ok in results if not ok]
    print("\n%d checks, %d failed%s" % (len(results), len(failed), (": " + ", ".join(failed)) if failed else ""))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
