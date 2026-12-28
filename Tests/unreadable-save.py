"""
In-game check: a based_state.json that S1API cannot read turns saving off instead of loading an empty expansion that
the next save writes over the stored one.

Needs a Debug build of Based (`baseddiag`), S1API 3.3.0 or later and save 5 in a running test slot:

    pwsh -File Workspace/tools/session/session.ps1 -Build _wt-Based-<topic> -NoApp \
        -Check _wt-Based-<topic>/Tests/unreadable-save.py

The script builds the Bungalow's upper floor, saves, breaks the stored file from the menu, loads, tries to save, puts
the file back and loads again. Checks, each PASS or FAIL:
  stored        the save holds the built upper floor
  told          the load names the file it could not read
  refused       a save is refused
  file-kept     the refused save leaves the unreadable file as it is
  copy          S1API's copy of the unreadable file is there
  restored      with the file back, the upper floor is built again and the game saves
"""
import importlib.util
import os
import re
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("ray_plan_copies", os.path.join(_here, "ray-plan-copies.py"))
_rpc = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_rpc)

SAVE = 5
SAVES = os.path.join(os.environ.get("USERPROFILE", ""), "AppData", "LocalLow", "TVGS", "Schedule I", "Saves")
BROKEN = b"{ this is not json"
UNREAD = r"S1API could not read .*based_state\.json"


def read(path):
    with open(path, "rb") as handle:
        return handle.read()


def write(path, data):
    with open(path, "wb") as handle:
        handle.write(data)


def state_file(run):
    """The slot's own stored state. Only the slot's emulated Steam profile is touched, never a real one."""
    ini = os.path.join(run.g.root, "Schedule I_Data", "Plugins", "x86_64", "steam_settings", "configs.user.ini")
    with open(ini, encoding="utf-8") as handle:
        found = re.search(r"^account_steamid=(\d+)", handle.read(), re.M)
    if not found:
        raise SystemExit("[unreadable-save] no account_steamid in " + ini)
    return os.path.join(SAVES, found.group(1), "SaveGame_%d" % SAVE, "Modded", "Saveables", "BasedSave",
                        "based_state.json")


def save(run):
    mark = run.mark()
    answer = run.g.call("save_now", {}, timeout_ms=60000)
    time.sleep(5)
    return answer, run.lines(mark)


def menu(run):
    run.g.call("return_to_menu", {}, timeout_ms=60000)
    time.sleep(8)


def load(run):
    for attempt in range(6):
        loaded = run.g.call("load_save", {"slot": SAVE}, timeout_ms=60000)
        if loaded and loaded.get("ok") and (loaded.get("result") or {}).get("loading"):
            break
        run.note("load_save attempt %d not accepted: %s" % (attempt + 1, loaded))
        time.sleep(5)
    ready, last = run.g.wait_ready(timeout=300, say=lambda s: None)
    run.note("wait-ready: %s, last log line: %s" % (ready, (last or "").strip()[-160:]))
    time.sleep(8)


def bungalow(run):
    lines = run.cmd("baseddiag sites", wait=1.0)
    line = next((l for l in lines if "baseddiag sites:" in l and "property bungalow," in l), "")
    return line.split("property bungalow,")[-1].split(", plan centre")[0].strip()


def main():
    run = _rpc.Run(os.environ.get("S1_SLOT") or sys.argv[1])
    run.cmd("setowned bungalow", wait=2.0)
    for command in ("phase complete", "phase storey-walls storey", "phase storey-roof storey", "phase complete storey"):
        run.cmd("baseddiag site=bungalow " + command, wait=5.0)
    built = bungalow(run)
    path = state_file(run)
    before = os.path.getmtime(path) if os.path.isfile(path) else 0
    save(run)
    written = os.path.isfile(path) and os.path.getmtime(path) != before
    if not run.check("stored", written, path if written else "not written: " + path):
        return run.summary()
    good = read(path)

    menu(run)
    write(path, BROKEN)
    try:
        mark = run.mark()
        load(run)
        told = run.wait_line(mark, UNREAD, timeout=30)
        run.check("told", bool(told), told.strip()[-240:] if told else "no line naming the unreadable file")
        _, lines = save(run)
        blocked = next((l.strip()[-240:] for l in lines if "Save blocked" in l), "")
        run.check("refused", bool(blocked), blocked or lines[-3:])
        run.check("file-kept", read(path) == BROKEN, read(path)[:120])
        run.check("copy", os.path.isfile(path + ".corrupt"), path + ".corrupt")
    finally:
        menu(run)
        write(path, good)
    load(run)
    again = bungalow(run)
    _, lines = save(run)
    bad = [l for l in lines if re.search("Save blocked", l)]
    run.check("restored", again == built and not bad, bad[:1] or "before: %s | after: %s" % (built, again))
    return run.summary()


if __name__ == "__main__":
    sys.exit(main())
