"""Save check for the Motel Room's copied curtains (Content/MotelRoom/MotelCurtains.cs): the annex's and the canal
window's curtains take a slot each in the property's Toggleables, behind the vanilla entries, and the property saves
their state with its own.

Needs a Debug build of Based and MapExpansions in a running test slot and a save where the player owns the Motel Room
(save 5 of template `played`). The first load of that save has no entries for the slots, which is the save-without-copies
case.

    python _wt-Based-<topic>/Tests/motel-curtains-save.py [--slot mptest] [--save 5]

Checks, PASS or FAIL each:
  slots-added        the boot log names both slots behind the vanilla entries
  old-save-open      a save without the slots loads them open, copies bound and posed open, no curtain warning
  vanilla-unchanged  the vanilla entries keep their indices (slots start at the vanilla count)
  toggle-annex       the annex copy closes through its interaction, its slot follows, the canal stays open
  saved-states       the property's save string holds the vanilla states plus closed annex, open canal
  annex-scale        the annex copy's curtains stand closed (x 0.603), the canal's open (x 0.271)
  reload-state       after save, menu and load: annex slot and copy closed, canal open
  reload-scale       the same in the curtains' scale
  reopen-saved       the annex opened again and the game saves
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
_spec = importlib.util.spec_from_file_location("ray_plan_copies", os.path.join(_here, "ray-plan-copies.py"))
_rpc = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_rpc)

ROOT = os.path.normpath(os.path.join(_here, "..", ".."))
S1 = os.path.join(ROOT, "Workspace", "tools", "bridge", "s1.py")
STATE = r"baseddiag: curtains: (.*)"
ADDED = r"Motel curtains: slots added to 'motelroom' behind its (\d+) own toggleable\(s\): annex at (\d+), canal at (\d+)"
BOUND = r"Motel curtains: the (annex|canal) copy is bound to slot (\d+) and posed (open|closed)"
TROUBLE = r"Motel curtains.*(left as copied|not posed|neither saved nor synced|slot is gone)|\[Based\].*motel curtain.*(Exception|failed)"


def curtains(run, args=""):
    lines = run.cmd("baseddiag curtains " + args, wait=1.0)
    for line in reversed(lines):
        m = re.search(STATE, line) or re.search(r"baseddiag: (curtains (toggle|saved).*)", line)
        if m:
            return m.group(1).strip()
    return ""


def parse(state):
    """{'annex': 'closed', 'canal': 'open', 'annex copy': ..., 'vanilla': [states]} from the curtains line."""
    out = {"vanilla": []}
    for m in re.finditer(r"\[(\d+)\] (vanilla|slot annex|slot canal) (open|closed|null)", state):
        if m.group(2) == "vanilla":
            out["vanilla"].append(m.group(3))
        else:
            out[m.group(2)[5:]] = m.group(3)
            out[m.group(2)[5:] + " index"] = int(m.group(1))
    for m in re.finditer(r"(annex|canal) copy (open|closed|none)", state):
        out[m.group(1) + " copy"] = m.group(2)
    return out


def scales(slot):
    proc = subprocess.run([sys.executable, S1, "--slot", slot, "find", "Curtain single", "--kind", "renderer", "-n", "40"],
                          capture_output=True, text=True, encoding="utf-8", errors="replace", cwd=ROOT)
    out = proc.stdout + proc.stderr
    try:
        data = json.loads(out[out.index("{"):])
    except ValueError:
        return None, out[-300:]
    found = {"annex": [], "canal": []}
    for o in data.get("objects", []):
        path, sx = o.get("path", ""), (o.get("scale") or [0])[0]
        if "based_motel_annex" in path:
            found["annex"].append(round(sx, 3))
        elif "based_motel_backroom" in path:
            found["canal"].append(round(sx, 3))
    return found, ""


def closed_scale(values, closed):
    want = .603 if closed else .271
    return bool(values) and all(abs(v - want) < .01 for v in values)


def wait_bound(run, mark, timeout=30):
    end = time.time() + timeout
    bound = {}
    while time.time() < end and len(bound) < 2:
        for line in run.lines(mark, BOUND):
            m = re.search(BOUND, line)
            if m:
                bound[m.group(1)] = (int(m.group(2)), m.group(3))
        time.sleep(1)
    return bound


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", default="mptest")
    parser.add_argument("--save", type=int, default=5)
    args = parser.parse_args()
    run = _rpc.Run(args.slot)

    added = run.lines((run.g.log_path(), 0), ADDED)
    m = re.search(ADDED, added[-1]) if added else None
    run.check("slots-added", bool(m), added[-1].strip()[-220:] if added else "no 'slots added' line since boot")
    vanilla = int(m.group(1)) if m else -1

    mark = run.mark()
    for text in ("baseddiag site=motelroom phase complete", "baseddiag site=motelroom phase backroom:complete"):
        run.cmd(text, wait=1.5)
    bound = wait_bound(run, (run.g.log_path(), 0))
    state = parse(curtains(run))
    trouble = run.lines((run.g.log_path(), 0), TROUBLE)
    run.check("old-save-open", state.get("annex") == "open" and state.get("canal") == "open" and
              bound.get("annex", (0, ""))[1] == "open" and bound.get("canal", (0, ""))[1] == "open" and not trouble,
              "state %s, bound %s%s" % (state, bound, ", trouble: " + trouble[0].strip()[-200:] if trouble else ""))
    run.check("vanilla-unchanged", vanilla >= 0 and len(state["vanilla"]) == vanilla and
              state.get("annex index") == vanilla and state.get("canal index") == vanilla + 1, state)
    room_before = list(state["vanilla"])

    toggled = curtains(run, "toggle annex")
    state = parse(curtains(run))
    run.check("toggle-annex", state.get("annex") == "closed" and state.get("annex copy") == "closed" and
              state.get("canal") == "open" and state.get("canal copy") == "open" and state["vanilla"] == room_before,
              "%s | %s" % (toggled[-160:], state))
    saved = curtains(run, "saved")
    m = re.search(r"\[([^\]]*)\]", saved)
    values = [v.strip().lower() for v in m.group(1).split(",")] if m else []
    want = [("true" if v == "closed" else "false") for v in room_before] + ["true", "false"]
    run.check("saved-states", values == want, "saved %s, expected %s" % (values, want))
    time.sleep(2)
    found, err = scales(args.slot)
    run.check("annex-scale", found is not None and closed_scale(found["annex"], True) and closed_scale(found["canal"], False),
              found if found is not None else err)

    mark = run.mark()
    saved_ok = run.g.call("save_now", {}, timeout_ms=60000)
    run.note("save_now: %s" % (saved_ok,))
    run.g.call("return_to_menu", {}, timeout_ms=60000)
    time.sleep(8)
    for attempt in range(6):
        loaded = run.g.call("load_save", {"slot": args.save}, timeout_ms=60000)
        if loaded and loaded.get("ok") and ((loaded.get("result") or {}).get("loading")):
            break
        run.note("load_save attempt %d not accepted: %s" % (attempt + 1, loaded))
        time.sleep(5)
    ready, last = run.g.wait_ready(timeout=300, say=lambda s: None)
    run.note("wait-ready: %s, last log line: %s" % (ready, (last or "").strip()[-160:]))
    bound = wait_bound(run, mark, 60)
    state = parse(curtains(run))
    run.check("reload-state", state.get("annex") == "closed" and state.get("annex copy") == "closed" and
              state.get("canal") == "open" and state.get("canal copy") == "open" and state["vanilla"] == room_before,
              "state %s, bound %s" % (state, bound))
    time.sleep(2)
    found, err = scales(args.slot)
    run.check("reload-scale", found is not None and closed_scale(found["annex"], True) and closed_scale(found["canal"], False),
              found if found is not None else err)

    curtains(run, "toggle annex")
    state = parse(curtains(run))
    saved_ok = run.g.call("save_now", {}, timeout_ms=60000)
    run.check("reopen-saved", state.get("annex") == "open" and bool(saved_ok and saved_ok.get("ok")), "state %s, save %s" % (state, saved_ok))
    trouble = run.lines(mark, TROUBLE)
    if trouble:
        run.check("no-curtain-trouble", False, trouble[0].strip()[-240:])
    return run.summary()


if __name__ == "__main__":
    sys.exit(main())
