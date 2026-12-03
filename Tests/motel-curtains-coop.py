"""Co-op check for the Motel Room's copied curtains (Content/MotelRoom/MotelCurtains.cs). Each copy has a slot in the
property's Toggleables, so its state travels over the property's own FishNet RPCs by the slot's index, the same way
as the room's curtains.

The host closes the canal curtains before the client joins; the client must find them closed (late join). Then the
client closes the annex curtains and the host must follow, the host opens them and the client must follow, and the
room's own curtains must still sync at their vanilla index. Prints PASS/FAIL per check.

    pwsh -File Workspace/tools/session/duo.ps1 -Build _wt-Based-<topic>,_wt-MapExpansions-<topic>
    python _wt-Based-<topic>/Tests/motel-curtains-coop.py --host mptest2 --client mptest4

The client joins through `duo.ps1 -Rejoin` by default (the pair must come from duo.ps1 in this session); both slots
need the same Personnel packs, or the client hangs while spawning.
"""
import argparse
import importlib.util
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

STATE = r"baseddiag: curtains: [^\r\n]*"


def state(game):
    line = command(game, "baseddiag curtains", STATE, 8) or ""
    out = {"vanilla": [], "line": line.strip()[-260:]}
    for m in re.finditer(r"\[(\d+)\] (vanilla|slot annex|slot canal) (open|closed|null)", line):
        if m.group(2) == "vanilla":
            out["vanilla"].append(m.group(3))
        else:
            out[m.group(2)[5:]] = m.group(3)
    for m in re.finditer(r"(annex|canal) copy (open|closed|none)", line):
        out[m.group(1) + " copy"] = m.group(2)
    return out


def wait_state(game, want, timeout=10):
    """Polls until every key in want matches; returns the last state either way."""
    end = time.time() + timeout
    last = {}
    while time.time() < end:
        last = state(game)
        if all(last.get(k) == v for k, v in want.items()):
            return last
        time.sleep(1)
    return last


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--host", default="mptest2")
    parser.add_argument("--client", default="mptest4")
    parser.add_argument("--timeout", type=int, default=300)
    parser.add_argument("--join", choices=("duo", "locallobby", "browser"), default="duo")
    parser.add_argument("--joined", action="store_true", help="the client is already in the host's world")
    args = parser.parse_args()
    run = Run(args.host, args.client)
    host, client = run.host, run.client

    for text in ("baseddiag site=motelroom phase complete", "baseddiag site=motelroom phase backroom:complete"):
        line = None
        for attempt in range(12):
            line = command(host, text, r"baseddiag", 10)
            if line and "failed" not in line:
                break
            print("      '%s' not taken yet (attempt %d): %s" % (text, attempt + 1, (line or "no reply")[-160:]), flush=True)
            time.sleep(5)
        run.check("host: %s" % text, bool(line and "failed" not in line), line)
    h = wait_state(host, {"annex copy": "open", "canal copy": "open"}, 15)
    run.check("host: both copies bound open", h.get("annex copy") == "open" and h.get("canal copy") == "open", h["line"])
    command(host, "baseddiag curtains toggle canal", r"curtains toggle canal", 8)
    h = wait_state(host, {"canal": "closed", "canal copy": "closed"})
    run.check("host closes the canal curtains before the join", h.get("canal") == "closed" and h.get("canal copy") == "closed", h["line"])

    if not args.joined and args.join == "duo":
        # duo.ps1 -Rejoin restarts the client with --join and waits until it stands in the host's world and stays
        # listed in the host's lobby past Goldberg's peer time-out.
        duo = os.path.normpath(os.path.join(_here, "..", "..", "Workspace", "tools", "session", "duo.ps1"))
        p = subprocess.run(["pwsh", "-File", duo, "-Rejoin"], capture_output=True, text=True, encoding="utf-8", errors="replace")
        tail = (p.stdout + p.stderr).strip().splitlines()[-1:] or ["no output"]
        if not run.check("client joins through duo.ps1 -Rejoin", p.returncode == 0, "exit %d: %s" % (p.returncode, tail[0][-200:])):
            sys.exit(run.summary())
        finish_creator(client)
    elif not args.joined:
        joined = run.join_locallobby(args.timeout) if args.join == "locallobby" else run.join(args.timeout)
        if not joined:
            sys.exit(run.summary())
        finish_creator(client)

    c = wait_state(client, {"canal": "closed", "canal copy": "closed", "annex copy": "open"}, 60)
    run.check("late joiner finds the canal curtains closed", c.get("canal") == "closed" and c.get("canal copy") == "closed", c["line"])
    run.check("late joiner finds the annex curtains open", c.get("annex") == "open" and c.get("annex copy") == "open", c["line"])
    h = state(host)
    run.check("same vanilla entries on both", h["vanilla"] == c["vanilla"] and len(h["vanilla"]) > 0,
              "host %s, client %s" % (h["vanilla"], c["vanilla"]))

    command(client, "baseddiag curtains toggle annex", r"curtains toggle annex", 8)
    h = wait_state(host, {"annex": "closed", "annex copy": "closed"})
    run.check("host follows the client's annex close", h.get("annex") == "closed" and h.get("annex copy") == "closed", h["line"])
    command(host, "baseddiag curtains toggle annex", r"curtains toggle annex", 8)
    c = wait_state(client, {"annex": "open", "annex copy": "open"})
    run.check("client follows the host's annex open", c.get("annex") == "open" and c.get("annex copy") == "open", c["line"])

    room = state(host)["vanilla"]
    command(host, "baseddiag curtains toggle room", r"curtains toggle room", 8)
    flipped = ["closed" if room and room[0] == "open" else "open"] + room[1:]
    c = wait_state(client, {}, 1)
    end = time.time() + 10
    while time.time() < end and c["vanilla"] != flipped:
        time.sleep(1)
        c = state(client)
    run.check("the room's own curtains still sync at their index", c["vanilla"] == flipped, "expected %s, client %s" % (flipped, c["vanilla"]))
    command(host, "baseddiag curtains toggle room", r"curtains toggle room", 8)

    # A peer without the slots: the client drops them, the host toggles a slot; the client's guard must skip the index
    # with a warning, and the room's own curtains must still sync afterwards (the packet was not dropped).
    line = command(client, "baseddiag curtains unslot", r"curtains unslot[^\r\n]*", 8) or ""
    run.check("client: slots taken out", "2 slot(s) removed" in line, line.strip()[-160:])
    log = Log(client)
    command(host, "baseddiag curtains toggle canal", r"curtains toggle canal", 8)
    end, guard = time.time() + 10, []
    while time.time() < end and not guard:
        time.sleep(1)
        guard = [l for l in log.lines() if "received the state" in l and "skipped" in l]
    run.check("client: guard skips the slot index it lacks", bool(guard), (guard[0] if guard else "no guard line")[-200:])
    errors = [l for l in log.lines() if "IndexOutOfRange" in l or "ArgumentOutOfRange" in l]
    run.check("client: no index exception", not errors, (errors[0] if errors else "none")[-200:])
    room = state(host)["vanilla"]
    command(host, "baseddiag curtains toggle room", r"curtains toggle room", 8)
    flipped = ["closed" if room and room[0] == "open" else "open"] + room[1:]
    end, c = time.time() + 10, state(client)
    while time.time() < end and c["vanilla"] != flipped:
        time.sleep(1)
        c = state(client)
    run.check("room curtains still sync after a skipped index", c["vanilla"] == flipped, "expected %s, client %s" % (flipped, c["vanilla"]))
    command(host, "baseddiag curtains toggle room", r"curtains toggle room", 8)
    command(host, "baseddiag curtains toggle canal", r"curtains toggle canal", 8)
    sys.exit(run.summary())


if __name__ == "__main__":
    main()
