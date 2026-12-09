"""
In-game check of the idle animations: employees that wait at their idle point smoke, drink or look at their phone,
and stop at once when they walk, get work or the option is turned off.

Needs a Debug build of Based (`baseddiag idle`) and a running test slot with a save that has employees with nothing
to do, for example template `mrmonkey-dock`:

    pwsh -File Workspace/tools/session/session.ps1 -Slot mptest3 -Build _wt-Based-<topic> -Template mrmonkey-dock -NoApp
    python Based/tests/idle-life.py [--slot mptest3] [--shots DIR] [--work "baseddiag chemist setup"]

`--shots` saves one camera shot per activity, aimed at the employee. `--work` is a console command that gives the
tested employee work; without it the work check is skipped and reported as such.
Co-op: run it on the host with `--client <slot>`; the client's status shows what the client sees in that employee's hand.
"""
import argparse
import os
import re
import shutil
import sys
import time


def _bridge():
    folder = os.path.dirname(os.path.abspath(__file__))
    for _ in range(6):
        candidate = os.path.join(folder, "Workspace", "tools", "bridge")
        if os.path.isfile(os.path.join(candidate, "s1.py")):
            return candidate
        folder = os.path.dirname(folder)
    raise SystemExit("[idle-life] Workspace/tools/bridge/s1.py not found above " + os.path.dirname(os.path.abspath(__file__)))


sys.path.insert(0, _bridge())
from s1 import Game  # noqa: E402

# "Name: waiting, doing based.coffee for 12 s, holds Avatar/Equippables/Coffee, pos (x, y, z)"
ROW = re.compile(r"(?P<name>[^|:]+): (?P<state>[^,]+), doing (?P<doing>\S+)(?P<rest>.*?), holds (?P<holds>\S+), pos \((?P<x>[-\d.]+), (?P<y>[-\d.]+), (?P<z>[-\d.]+)\)")
ACTIVITIES = {
    "based.cigarette": None,  # equipped through the networked equipper, not Avatar.CurrentEquippable
    "based.coffee": "Avatar/Equippables/Coffee",
    "based.cuke": "Avatar/Equippables/Cuke",
    "based.phone": "Avatar/Equippables/Phone_Lowered",
}


def _texts(answer):
    lines = (answer.get("result") or {}).get("lines", []) if isinstance(answer, dict) else []
    return [l.get("text", "") if isinstance(l, dict) else str(l) for l in lines]


class Run:
    def __init__(self, slot):
        for stream in (sys.stdout, sys.stderr):
            stream.reconfigure(encoding="utf-8", errors="replace")
        self.g = Game(slot)
        self.results = []

    def check(self, name, ok, detail=""):
        verdict = "PASS" if ok else "FAIL"
        self.results.append((name, verdict, detail))
        print("%s  %s%s" % (verdict, name, ("  - " + str(detail)) if detail else ""), flush=True)
        return ok

    def skip(self, name, why):
        self.results.append((name, "SKIP", why))
        print("SKIP  %s  - %s" % (name, why), flush=True)

    def summary(self):
        failed = [r for r in self.results if r[1] == "FAIL"]
        passed = [r for r in self.results if r[1] == "PASS"]
        print("\n===== %d PASS, %d FAIL, %d SKIP" % (len(passed), len(failed), len(self.results) - len(passed) - len(failed)))
        for name, verdict, detail in failed:
            print("%s  %s  - %s" % (verdict, name, detail))
        return 1 if failed else 0

    def lines(self, command, until=None, wait_ms=6000):
        answer = self.g.run(command, until=until, max_wait_ms=wait_ms)
        return _texts(answer)

    def status(self, game=None):
        game = game or self.g
        answer = game.run("baseddiag idle status", until="baseddiag idle:", max_wait_ms=6000)
        lines = _texts(answer)
        text = next((l for l in lines if "baseddiag idle:" in l), "")
        rows = {}
        for part in text.split(" | ")[1:]:
            m = ROW.search(part)
            if m:
                rows[m.group("name").strip()] = m.groupdict()
        return text, rows


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", default="mptest3")
    parser.add_argument("--client", default="")
    parser.add_argument("--shots", default="")
    parser.add_argument("--work", default="")
    parser.add_argument("--name", default="", help="employee to test; default the first one that waits")
    parser.add_argument("--watch", type=int, default=240, help="seconds to wait for an employee that leaves the wait on its own")
    args = parser.parse_args()
    run = Run(args.slot)
    g = run.g

    head = g.log("Idle animations are", lines=1)
    run.check("preference read at start", bool(head) and "Idle animations are on" in head[-1], head[-1] if head else "no line")
    registered = g.log("Idle activity based.", lines=20)
    run.check("five activities registered", sum(1 for l in registered if "registered (weight" in l) >= 5, len(registered))

    text, rows = run.status()
    run.check("status lists employees", len(rows) > 0, text[:300])
    waiting = [n for n, r in rows.items() if r["state"] == "waiting"]
    if not run.check("an employee waits at its idle point", len(waiting) > 0, text[:600]):
        return run.summary()
    name = args.name or waiting[0]
    print("testing with %s" % name, flush=True)

    # Natural start: with timings at 10 % every waiting employee starts within a few seconds.
    run.lines("baseddiag idle fast", until="baseddiag idle:")
    started = []
    deadline = time.time() + 25
    while time.time() < deadline and not started:
        time.sleep(2)
        started = [l for l in g.log("Idle: ", lines=40) if " starts based." in l]
    run.check("an activity starts on its own", bool(started), started[-1] if started else "no start within 25 s")

    # Spread: per base at most a third of the waiting employees (at least one) do the same activity at a time.
    worst = ""
    over = False
    end = time.time() + 20
    while time.time() < end:
        time.sleep(2)
        text = " ".join(run.lines("baseddiag idle status", until="baseddiag idle:"))
        per_base = {}
        for m in re.finditer(r"(?P<name>[^|:]+): waiting, doing (?P<doing>[^,\s]+).*?, at (?P<base>[\w.-]+)", text):
            per_base.setdefault(m.group("base"), []).append(m.group("doing"))
        for base, doing in per_base.items():
            cap = max(1, -(-len(doing) // 3))
            for activity in set(d for d in doing if d != "-"):
                n = doing.count(activity)
                if n > cap:
                    over = True
                    worst = "%s: %d of %d waiting do %s (cap %d)" % (base, n, len(doing), activity, cap)
                elif not worst:
                    worst = "%s: %d waiting, busiest activity %d (cap %d)" % (base, len(doing), max(doing.count(a) for a in set(doing)), cap)
    run.check("at most a third of the waiting staff do the same activity", not over, worst)
    run.lines("baseddiag idle normal", until="baseddiag idle:")

    for activity, asset in ACTIVITIES.items():
        out = run.lines("baseddiag idle start %s %s" % (name, activity), until="baseddiag idle:")
        said = next((l for l in out if "baseddiag idle:" in l), "")
        run.check("%s starts" % activity, "started for 1" in said, said)
        time.sleep(1.5)
        _, rows = run.status()
        row = rows.get(name, {})
        holds_ok = row.get("doing") == activity and (asset is None or row.get("holds") == asset)
        run.check("%s is held" % activity, holds_ok, row)
        if args.client:
            client = Game(args.client)
            _, crow = run.status(client)
            seen = crow.get(name, {})
            run.check("client sees %s" % activity, asset is None or seen.get("holds") == asset, seen)
        if args.shots and row:
            x, y, z = float(row["x"]), float(row["y"]), float(row["z"])
            shot = g.world("camera_shot", {"eye": [x + 1.6, y + 1.7, z + 1.6], "target": [x, y + 1.3, z], "fov": 50, "hideHud": True})
            path = (shot.get("result") or {}).get("path") if isinstance(shot, dict) else None
            path = path or g.newest_shot()
            if path:
                os.makedirs(args.shots, exist_ok=True)
                target = os.path.join(args.shots, "%s.png" % activity.split(".")[-1])
                shutil.copyfile(path, target)
                print("shot  %s" % target, flush=True)

    # Abort on walk: a warp moves the employee off its idle point; IdleBehaviour walks it back.
    run.lines("baseddiag idle start %s based.coffee" % name, until="baseddiag idle:")
    moved = run.lines("baseddiag idle nudge %s 3 0" % name, until="baseddiag idle:", wait_ms=4000)
    print("      " + next((l for l in moved if "baseddiag idle:" in l), "no nudge line"), flush=True)
    time.sleep(1.5)
    ends = [l for l in g.log("Idle: %s ends based.coffee" % name, lines=3)]
    run.check("activity ends when the employee leaves its spot", bool(ends) and ("walks" in ends[-1] or "away from" in ends[-1] or "took over" in ends[-1]), ends[-1] if ends else "no end line")
    _, rows = run.status()
    run.check("hand is empty after the walk", rows.get(name, {}).get("holds") == "-", rows.get(name))
    if args.client:
        _, crow = run.status(Game(args.client))
        run.check("client hand is empty after the walk", crow.get(name, {}).get("holds") == "-", crow.get(name))

    # Abort on work.
    if args.work:
        deadline = time.time() + 30
        while time.time() < deadline:
            _, rows = run.status()
            if rows.get(name, {}).get("state") == "waiting":
                break
            time.sleep(2)
        run.lines("baseddiag idle start %s based.phone" % name, until="baseddiag idle:")
        run.lines(args.work, wait_ms=6000)
        time.sleep(2)
        ends = g.log("Idle: %s ends based.phone" % name, lines=3)
        run.check("activity ends when work comes", bool(ends), ends[-1] if ends else "no end line")
        _, rows = run.status()
        row = rows.get(name, {})
        run.check("employee works after the activity", row.get("state") != "waiting" and row.get("holds") != "Avatar/Equippables/Phone_Lowered", row)
    else:
        run.skip("activity ends when work comes (command)", "no --work command given")

    # Work that arrives on its own: employees leave the wait for a job while an activity runs. Every such end is
    # logged, and no employee that is not waiting may still hold an idle prop.
    idle_props = {p for p in ACTIVITIES.values() if p}
    deadline = time.time() + args.watch
    while time.time() < deadline:
        taken = [l for l in g.log("Idle: ", lines=400) if " ends based." in l and ("took over" in l or "stopped waiting" in l or ": it walks" in l)]
        if taken:
            break
        time.sleep(5)
    run.check("activity ends when an employee leaves the wait on its own", bool(taken), taken[-1] if taken else "none within %d s" % args.watch)
    _, rows = run.status()
    stray = {n: r["holds"] for n, r in rows.items() if r["state"] != "waiting" and r["holds"] in idle_props}
    run.check("no busy employee holds an idle prop", not stray, stray)

    # The option turned off ends everything.
    deadline = time.time() + 30
    while time.time() < deadline:
        _, rows = run.status()
        if any(r["state"] == "waiting" for r in rows.values()):
            break
        time.sleep(2)
    first = next((n for n, r in rows.items() if r["state"] == "waiting"), None)
    if first:
        run.lines("baseddiag idle start %s based.cuke" % first, until="baseddiag idle:")
        run.lines("baseddiag idle off", until="baseddiag idle:")
        time.sleep(1.5)
        _, rows = run.status()
        busy = [n for n, r in rows.items() if r["doing"] != "-"]
        run.check("turning the option off ends every activity", not busy, busy)
        run.lines("baseddiag idle on", until="baseddiag idle:")
    else:
        run.skip("turning the option off ends every activity", "no waiting employee")

    errors = [l for l in g.log("[Based] Idle", lines=50) if "failed" in l or "is off for this session" in l]
    errors += g.log("Couldn't find equippable", lines=5)
    run.check("no idle errors in the log", not errors, errors[-3:])
    return run.summary()


if __name__ == "__main__":
    sys.exit(main())
