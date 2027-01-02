"""
Frame spikes with every Based build finished and two project folders on walls: finishes all builds, hangs the folders,
saves, loads the save again, then lets Snitch write its report once far from the folders and once next to one. Prints
the worst frame and the period per Based and Sideload section, records what the room light lit and takes camera shots.

Needs Debug builds of Based, Sideload and Snitch (mod Snitch in the slot) and test save 5.

    $env:PERF_LABEL = "after"
    pwsh -File Workspace/tools/session/session.ps1 -Build _wt-Based-x,Sideload,Snitch -Full -NoApp -Check _wt-Based-x/Tests/perf-built.py
"""
import importlib.util
import os
import re
import shutil
import statistics
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("sewer_hall", os.path.join(_here, "sewer-hall.py"))
sewer = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(sewer)

SLOT = os.environ.get("S1_SLOT", "mptest")
LABEL = os.environ.get("PERF_LABEL", "run")
OUT = os.path.join(_here, "out", "perf-" + LABEL)
# Where the player stands to hang a folder: inside the Sweatshop wing and inside the Storage Unit.
FOLDERS = {"ming.sweatshop": (-57.0, 0.0, 140.5), "ray.storageunit": (0.5, 3.4, 99.0)}
FAR = (51.0, -8.9, 80.0)
SHOTS = {
    "sewer-hall": ((48.2, -7.3, 76.0), (53.0, -8.6, 86.0)),
    "sewer-room": ((45.2, -7.3, 72.3), (41.5, -8.6, 79.0)),
    "storage-loft": ((-8.1, 4.9, 104.5), (-3.0, 3.6, 112.0)),
    "storage-south": ((0.7, 4.9, 95.0), (2.6, 3.6, 100.5)),
    "sweatshop-wing": ((-54.8, 1.7, 136.8), (-59.5, 1.0, 144.0)),
}


def tp(r, at):
    sewer.s1(SLOT, "tp", str(at[0]), str(at[1]), str(at[2]))
    time.sleep(2.0)


def sites(r):
    mark = r.mark()
    r.cmd("baseddiag sites", wait=1.5)
    found = []
    for line in r.lines(mark):
        m = re.search(r"baseddiag sites: \d+ (\S+) property (\S+), owned \w+, (\S+) (\w+) .*follow-ups \[(.*?)\], plan centre", line)
        if m:
            follow = re.findall(r"([\w.\-]+)=(\w+)", m.group(5))
            found.append((m.group(1), m.group(2), [(m.group(3), m.group(4))] + follow))
    return found


def build_everything(r):
    listed = sites(r)
    r.check("the sites are listed", len(listed) > 0, "%d sites" % len(listed))
    for _, prop, _ in listed:
        r.cmd("setowned %s" % prop, wait=1.0)
    r.cmd("baseddiag sewerking", wait=1.0)
    for site, _, builds in listed:
        for upgrade, _ in builds:
            mark = r.mark()
            r.cmd("baseddiag site=%s phase %s:complete" % (site, upgrade), wait=3.0)
            bad = [l for l in r.lines(mark) if re.search(r"\[Based\].*(failed|exception)", l, re.I)]
            if bad:
                r.note("%s: %s" % (upgrade, bad[0][-200:]))
    time.sleep(10.0)
    open_builds = ["%s=%s" % b for _, _, builds in sites(r) for b in builds if b[1] != "Complete"]
    r.check("every build is finished", not open_builds, open_builds)


def hang(r):
    spots = {}
    for site, at in FOLDERS.items():
        tp(r, at)
        time.sleep(3.0)
        mark = r.mark()
        r.cmd("baseddiag site=%s folder wall" % site, wait=4.0)
        lines = r.lines(mark)
        r.check("folder of %s hangs on a wall" % site, any("folder hung on the" in l for l in lines))
        for line in lines:
            m = re.search(r"Project folder hung at \(?(-?[\d.]+), (-?[\d.]+), (-?[\d.]+)", line)
            if m:
                spots[site] = tuple(float(v) for v in m.groups())
        r.note("%s folder at %s" % (site, spots.get(site)))
    return spots


def reload(r):
    res = r.g.call("save_now", timeout_ms=30000)
    r.check("the game saved", bool(res.get("ok")), res)
    time.sleep(15.0)
    r.g.call("return_to_menu", timeout_ms=30000)
    time.sleep(20.0)
    r.g.call("load_save", {"slot": 5}, timeout_ms=90000)
    time.sleep(10.0)
    ready, last = r.g.wait_ready(timeout=240, say=lambda *_: None)
    r.check("the save loads again", ready, last)


def analyse(path):
    text = open(path, encoding="utf-8", errors="replace").read()
    print("      report: " + path)
    for row in re.findall(r"^\| ((?:Based|Sideload)\.[^|]*?) \|[^|]*\|\s*([\d.]+) \|[^|]*\|[^|]*\|\s*([\d.]+) \|$", text, re.M):
        if float(row[2]) >= 2.0:
            print("      section %-40s worst %6.1f ms, %s ms per frame" % (row[0], float(row[2]), row[1]))
    events = {}
    for cells in (l.split("|")[1:-1] for l in text.split("## Stutters", 1)[-1].split("\n## ")[0].splitlines() if l.startswith("|")):
        cells = [c.strip() for c in cells]
        try:
            ago, excess = float(cells[0]), float(cells[4])
        except (ValueError, IndexError):
            continue
        events.setdefault(cells[3], []).append((ago, excess, cells[-1]))
    for cause, seen in sorted(events.items(), key=lambda kv: -max(e[1] for e in kv[1])):
        agos = sorted(e[0] for e in seen)
        gaps = [b - a for a, b in zip(agos, agos[1:])]
        worst = max(seen, key=lambda e: e[1])
        print("      stutter %-40s %2dx, worst +%.1f ms, median period %s, grew: %s" % (
            cause, len(seen), worst[1], "%.2f s" % statistics.median(gaps) if gaps else "-", worst[2]))


def measure(r, where):
    print("----- measure %s -----" % where, flush=True)
    r.cmd("snitch stop", wait=1.0)
    r.cmd("snitch start", wait=3.0)
    r.cmd("baseddiag perf reset", wait=0.6)
    time.sleep(25.0)
    mark = r.mark()
    r.cmd("snitch report share", wait=1.0)
    line = r.wait_line(mark, r"[A-Za-z]:\\.*snitch-report[^\\]*\.txt", 60)
    m = re.search(r"([A-Za-z]:\\.*?snitch-report[^\\]*?\.txt)", line or "")
    r.check("%s: Snitch wrote its report" % where, bool(m), line)
    if m and os.path.isfile(m.group(1)):
        copy = os.path.join(OUT, "report-%s.txt" % where)
        shutil.copyfile(m.group(1), copy)
        analyse(copy)
    mark = r.mark()
    r.cmd("baseddiag perf", wait=1.5)
    perf = next((l for l in r.lines(mark) if " avg " in l and "calls" in l), "")
    entries = re.findall(r"(Based\.[\w]+) avg ([\d.,]+) ms, max ([\d.,]+) ms, calls (\d+)", perf)
    top = sorted(entries, key=lambda e: -float(e[2].replace(",", ".")))[:8]
    print("      baseddiag perf worst: " + ", ".join("%s %s ms (%s calls)" % (e[0], e[2], e[3]) for e in top))


def shots(r):
    for name, (eye, target) in SHOTS.items():
        tp(r, (eye[0], round(eye[1] - 1.4, 2), eye[2]))
        time.sleep(4.0)
        path = sewer.shot(r, SLOT, name, eye, target, 80)
        if path:
            shutil.move(path, os.path.join(OUT, name + ".png"))
        sewer.s1(SLOT, "cam", "release")
    mark = r.mark()
    r.cmd("baseddiag roomlight report", wait=1.5)
    for line in r.lines(mark):
        if "roomlight:" in line:
            r.note(line.split("roomlight:", 1)[1].strip()[:160])


def main():
    os.makedirs(OUT, exist_ok=True)
    r = sewer.Run(SLOT)
    r.cmd("settime 1200", wait=1.0)
    build_everything(r)
    spots = hang(r)
    reload(r)
    r.cmd("settime 1200", wait=1.0)
    r.cmd("setpoliceignoreplayers true", wait=1.0)
    tp(r, FAR)
    time.sleep(60.0)
    measure(r, "far")
    tp(r, FOLDERS["ming.sweatshop"])
    time.sleep(8.0)
    measure(r, "near")
    at = spots.get("ming.sweatshop")
    if at:
        stand = FOLDERS["ming.sweatshop"]
        dx, dz = stand[0] - at[0], stand[2] - at[2]
        length = max((dx * dx + dz * dz) ** .5, .1)
        eye = (round(at[0] + dx / length * 1.3, 2), round(at[1] + .1, 2), round(at[2] + dz / length * 1.3, 2))
        path = sewer.shot(r, SLOT, "folder", eye, at, 60)
        if path:
            shutil.move(path, os.path.join(OUT, "folder-near.png"))
        sewer.s1(SLOT, "cam", "release")
    shots(r)
    sys.exit(r.summary())


if __name__ == "__main__":
    main()
