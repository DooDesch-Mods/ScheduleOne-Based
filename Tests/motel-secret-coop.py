"""Co-op check for the motel cellar (Secret D). The host owns the hidden build's state: a late joiner must find the cellar
hidden, a find on the client goes to the host, which records it and has Donna text, and both sides then see it found.
Once the host builds the cellar, the joiner stands in the same world state and can walk down to the cellar's floor.
Prints PASS/FAIL per check.

    pwsh -File Workspace/tools/session/duo.ps1 -Build _wt-MapExpansions-<topic>,_wt-Based-<topic>
    python _wt-Based-<topic>/Tests/motel-secret-coop.py --host mptest2 --client mptest4

The client joins through `duo.ps1 -Rejoin` (the pair must come from duo.ps1 in this session); both slots need the
same Personnel packs, or the client hangs while spawning.
"""
import argparse
import importlib.util
import json
import os
import re
import subprocess
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))


def _load(name, file):
    spec = importlib.util.spec_from_file_location(name, os.path.join(_here, file))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


folder_join = _load("folder_join", "folder-join.py")
doors = _load("doors_coop", "doors-coop.py")
Log, Run = folder_join.Log, folder_join.Run
command, finish_creator = doors.command, doors.finish_creator

NAME = "donna.motelroom/donna.motel-cellar"
NIGHTS = 3
STATUS = re.escape(NAME) + r": ready=(\w+), discovered=(\w+)[^\r\n]*"


def status(game):
    line = command(game, "baseddiag site=motelroom secret status", STATUS, 10) or ""
    m = re.search(STATUS, line)
    return (m.group(1) == "True", m.group(2) == "True", line.strip()[-200:]) if m else (None, None, line.strip()[-200:] or "no status line")


def wait_found(game, timeout=20):
    end, last = time.time() + timeout, (None, None, "")
    while time.time() < end:
        last = status(game)
        if last[1]:
            return last
        time.sleep(1)
    return last


def ground(slot, x, z):
    s1 = os.path.normpath(os.path.join(_here, "..", "..", "Workspace", "tools", "bridge", "s1.py"))
    p = subprocess.run([sys.executable, s1, "--slot", slot, "ground", str(x), str(z)], capture_output=True, text=True,
                       encoding="utf-8", errors="replace")
    text = p.stdout
    try:
        data = json.loads(text[text.index("{"):])
        return [(h.get("y"), h.get("collider")) for h in data.get("raycastHits", [])]
    except (ValueError, KeyError) as error:
        print("      ground %s %s on %s unreadable: %s | %s" % (x, z, slot, error, (text + p.stderr)[-200:]), flush=True)
        return []


def phase(run, game, text):
    line = None
    for attempt in range(12):
        # "reset nothing" in the jump's first line must not read as a refusal.
        line = command(game, text, r"construction moved to|baseddiag: [^\r\n]*(\bnot\b|\bno\b|unknown)|Exception", 15)
        if line and "construction moved to" in line:
            break
        print("      '%s' not taken yet (attempt %d): %s" % (text, attempt + 1, (line or "no reply")[-160:]), flush=True)
        time.sleep(5)
    return run.check("host: %s" % text, bool(line and "construction moved to" in line), (line or "")[-200:])


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--host", default="mptest2")
    parser.add_argument("--client", default="mptest4")
    parser.add_argument("--joined", action="store_true", help="the client is already in the host's world")
    args = parser.parse_args()
    run = Run(args.host, args.client)
    host, client = run.host, run.client

    phase(run, host, "baseddiag site=motelroom phase dock:complete")
    # The host sleeps alone through the reveal nights; then the cellar waits to be found.
    for _ in range(NIGHTS + 2):
        ready, found, line = status(host)
        if ready:
            break
        command(host, "baseddiag advance", r"one sleep cycle requested|Sleep skipped|Exception", 60)
        time.sleep(3)
    ready, found, line = status(host)
    run.check("host: cellar waits to be found, hidden before the join", ready is True and found is False, line)

    if not args.joined:
        duo = os.path.normpath(os.path.join(_here, "..", "..", "Workspace", "tools", "session", "duo.ps1"))
        p = subprocess.run(["pwsh", "-File", duo, "-Rejoin"], capture_output=True, text=True, encoding="utf-8", errors="replace")
        tail = (p.stdout + p.stderr).strip().splitlines()[-1:] or ["no output"]
        if not run.check("client joins through duo.ps1 -Rejoin", p.returncode == 0, "exit %d: %s" % (p.returncode, tail[0][-200:])):
            sys.exit(run.summary())
        finish_creator(client)

    ready, found, line = status(client)
    run.check("late joiner finds the cellar hidden", found is False, line)

    host_log = Log(host)
    line = command(client, "baseddiag site=motelroom secret find donna.motel-cellar", r"counted by the host|refused by the host|secret find for[^\r\n]*", 20)
    run.check("client: find goes to the host", bool(line), (line or "no reply")[-200:])
    found_line = host_log.wait(r"Hidden build " + re.escape(NAME) + r" discovered by [^\r\n]*", 20)
    run.check("host records the client's find", bool(found_line), (found_line or "no line")[-200:])
    text_line = host_log.wait(r"texted by donna_martin[^\r\n]*", 20)
    run.check("host: Donna texts the find", bool(text_line), (text_line or "no line")[-200:])
    ready, found, line = wait_found(host)
    run.check("host: cellar found", found is True, line)
    ready, found, line = wait_found(client)
    run.check("client: cellar found", found is True, line)

    phase(run, host, "baseddiag site=motelroom phase cellar:complete")
    end, hits = time.time() + 60, []
    while time.time() < end:
        hits = ground(args.client, -71, 78)
        if any(c and "cellar-floor" in c for _, c in hits):
            break
        time.sleep(3)
    run.check("client: the cellar stands in its world", any(c and "cellar-floor" in c for _, c in hits), str(hits)[-240:])

    s1 = os.path.normpath(os.path.join(_here, "..", "..", "Workspace", "tools", "bridge", "s1.py"))
    # The teleport sets the player's centre, about a metre above the feet; lower, the capsule starts inside the annex
    # floor and drops into the cellar.
    subprocess.run([sys.executable, s1, "--slot", args.client, "tp", "-69.1", "1.75", "79.4"], capture_output=True, text=True,
                   encoding="utf-8", errors="replace")
    time.sleep(2)
    client_log = Log(client)
    scare_host_log = Log(host)
    command(client, "baseddiag walk -69.15 81.15 -69.75 81.15 -73.45 81.15 -73.45 79.4 -71 78", r"baseddiag walk[^\r\n]*", 10)
    done = client_log.wait(r"baseddiag walk: (route finished|stopped at)[^\r\n]*", 40)
    p = subprocess.run([sys.executable, s1, "--slot", args.client, "where"], capture_output=True, text=True, encoding="utf-8", errors="replace")
    m = re.search(r'"groundBelow":\s*(-?[\d.]+)', p.stdout)
    below = float(m.group(1)) if m else None
    run.check("client walks down to the cellar's floor", below is not None and abs(below - (-2.4)) < .1,
              "groundBelow %s; walk %s" % (below, (done or "no end line")[-120:]))

    # The walk passes the foot of the lower flight: the scare plays on the client only, and the host records it for that player.
    scare = client_log.wait(r"Cellar scare played for [^\r\n]*", 10)
    run.check("client: the scare plays at the foot of the stair", bool(scare), (scare or "no line")[-200:])
    recorded = scare_host_log.wait(r"One-time event of [^\r\n]*recorded for [^\r\n]*", 15)
    run.check("host records the client's scare", bool(recorded), (recorded or "no line")[-200:])
    run.check("host: no scare on the host's screen", not scare_host_log.wait(r"Cellar scare played for [^\r\n]*", 1), "the host played it")
    vance = r"Mr\. Vance: at [^\r\n]*"
    line = command(client, "baseddiag site=motelroom secret vance", vance, 10) or ""
    run.check("client: Mr. Vance is shown in the cellar", "shown=True" in line, line[-200:])
    line = command(host, "baseddiag site=motelroom secret vance", vance, 10) or ""
    m = re.search(r"at \((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\)", line)
    at = tuple(float(v) for v in m.groups()) if m else None
    run.check("host: Mr. Vance stays in his corner", at is not None and abs(at[0] + 72.55) < .6 and abs(at[2] - 85.95) < .6, line[-200:])
    sys.exit(run.summary())


if __name__ == "__main__":
    main()
