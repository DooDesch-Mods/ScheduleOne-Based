"""A crew move never leaves the room closed and never puts an object back twice.

Run as the -Check of session.ps1 with a Debug build of Based, on template `played`:
  stuck   sets up a botanist, orders the wing with the crew's move, makes every link restore throw and finishes the
          build. Then the player picks up two of the objects the crew put back, the game is saved, quit to the menu and
          loaded again. The room has to be open and the two objects must stay gone.
          Up to Based 1.11.4 the room stays closed and the load puts the two objects back although the player has them.
  reopen  on the save `stuck` left (-KeepSlot -Template none): loads it after a full restart, then once more with every
          link restore throwing, then saves and loads again. Room open, no object doubled, none back that was picked up.
  healed  on the save a fix run left (-KeepSlot -Template none): the same checks after a restart, then saved and loaded
          once more.

usage: crew-link.py stuck|reopen|healed   (the phase can also come from $env:CREW_LINK_PHASE; the slot from $env:S1_SLOT)
"""
import importlib.util
import json
import os
import re
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))


def _module(name, file):
    spec = importlib.util.spec_from_file_location(name, os.path.join(_here, file))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


_cm = _module("crew_move", "crew-move.py")
_us = _module("unreadable_save", "unreadable-save.py")
STATE = os.path.join(_here, "..", "..", "_drafts", "based-crewlink", "state.json")
PICKUPS = 2


def placed(slot):
    text = _cm.run(slot, r"baseddiag placed:|rror", "baseddiag", "placed")
    m = re.search(r"placed: objects=(\d+) doubled=(\d+) sameguid=(\d+) unregistered=(\d+) listed=(\d+) \[(.*?)\]", text)
    if not m:
        _cm.report(False, "the object count answers", text[-300:])
        return None
    return {"objects": int(m.group(1)), "doubled": int(m.group(2)), "sameguid": int(m.group(3)), "unregistered": int(m.group(4)),
            "listed": int(m.group(5)), "spots": m.group(6)}


def check_count(slot, label, expected):
    now = placed(slot)
    if now:
        _cm.report(now["objects"] == expected["objects"] and now["doubled"] <= expected["doubled"] and now["sameguid"] == 0,
                   label + ": no object is doubled or lost",
                   "objects expected %d, found %d, doubled %d -> %d, same guid %d, unregistered %d %s"
                   % (expected["objects"], now["objects"], expected["doubled"], now["doubled"], now["sameguid"], now["unregistered"],
                      now["spots"][:300]))


def check_open(slot, label, expected):
    job, _ = _cm.moves(slot)
    _cm.report(not job, label + ": the crew's record is gone", "" if not job else job.group(0)[-200:])
    grids, _ = _cm.lock(slot)
    _cm.report(not grids, label + ": the room is open")
    check_count(slot, label, expected)


def pickup(slot, count):
    with open(STATE, encoding="utf-8") as f:
        before = json.load(f)["before"]
    text = _cm.run(slot, r"crewpickup done \d+|rror", "baseddiag", "crewpickup", str(count), *before)
    m = re.search(r"crewpickup done (\d+) \[(.*?)\]", text)
    _cm.report(bool(m) and int(m.group(1)) == count, "the player picks up %d of the crew's objects" % count,
               m.group(2) if m else text[-300:])
    return int(m.group(1)) if m else 0


def note_crew(run, mark):
    for line in run.lines(mark):
        text = str(line)
        if ("Crew move of" in text and "already stands" not in text) or "already registered" in text:
            run.note(text[-220:])


def stuck(slot, run):
    os.makedirs(os.path.dirname(STATE), exist_ok=True)
    # The template has nothing assigned to anyone, so the crew would have no link to restore.
    mark = run.mark()
    run.cmd("addemployee botanist sweatshop", wait=10.0)
    run.cmd("mxreach setup sweatshop", wait=3.0)
    setup = [str(l) for l in run.lines(mark) if "mxreach setup" in str(l)]
    _cm.report(any(" more objects (" in l for l in setup), "a botanist is set up with objects", setup[-1][-220:] if setup else "no answer")
    baseline = placed(slot)
    _cm.order(slot, STATE)
    _cm.finish(slot, STATE, link_fail=True)
    _cm.place(slot)
    check_count(slot, "after the finish", baseline)
    # A second night, as a player waiting for the crew sleeps.
    _cm.run(slot, r"Construction sleep cycle \d+ applied|Sleep skipped|rror", "baseddiag", "advance")
    time.sleep(6)
    check_count(slot, "after another night", baseline)
    expected = dict(baseline, objects=baseline["objects"] - pickup(slot, PICKUPS))
    with open(STATE + ".count", "w", encoding="utf-8") as f:
        json.dump(expected, f)
    check_count(slot, "after picking up", expected)
    answer, _ = _us.save(run)
    _cm.report(bool(answer and answer.get("ok")), "the game is saved", str(answer))
    print("-- save and quit to the menu, then load, link restores working again", flush=True)
    run.cmd("baseddiag crewlinkfail off", wait=2.0)
    _us.menu(run)
    mark = run.mark()
    _us.load(run)
    time.sleep(10)
    note_crew(run, mark)
    check_open(slot, "after save, quit to menu and load", expected)


def reopen(slot, run):
    with open(STATE + ".count", encoding="utf-8") as f:
        expected = json.load(f)
    print("-- load of the saved game after a restart", flush=True)
    time.sleep(10)
    check_open(slot, "after the restart", expected)
    _cm.place(slot)
    print("-- the same save again, every link restore throwing", flush=True)
    run.cmd("baseddiag crewlinkfail", wait=2.0)
    _us.menu(run)
    mark = run.mark()
    _us.load(run)
    time.sleep(8)
    note_crew(run, mark)
    lines = [str(l) for l in run.lines(mark) if "link(s) restored" in str(l)]
    _cm.report(any(" 0 of " in l for l in lines), "the room opens although every link restore throws",
               lines[-1][-200:] if lines else "no crew move ran on this load")
    check_open(slot, "with failing links", expected)
    _cm.place(slot)
    print("-- save, quit to the menu, load", flush=True)
    run.cmd("baseddiag crewlinkfail off", wait=2.0)
    answer, _ = _us.save(run)
    _cm.report(bool(answer and answer.get("ok")), "the healed game is saved", str(answer))
    _us.menu(run)
    _us.load(run)
    time.sleep(10)
    check_open(slot, "healed save loaded again", expected)


def healed(slot, run):
    with open(STATE + ".count", encoding="utf-8") as f:
        expected = json.load(f)
    time.sleep(10)
    check_open(slot, "healed save after a restart", expected)
    _cm.place(slot)
    answer, _ = _us.save(run)
    _cm.report(bool(answer and answer.get("ok")), "the game is saved again", str(answer))
    _us.menu(run)
    _us.load(run)
    time.sleep(10)
    check_open(slot, "saved and loaded once more", expected)


def main():
    slot = os.environ.get("S1_SLOT") or "mptest9"
    phase = sys.argv[1] if len(sys.argv) > 1 else os.environ.get("CREW_LINK_PHASE", "")
    if phase not in ("stuck", "reopen", "healed"):
        sys.exit(__doc__)
    run = _us._rpc.Run(slot)
    {"stuck": stuck, "reopen": reopen, "healed": healed}[phase](slot, run)
    print("crew-link %s: %d failed" % (phase, _cm.failed), flush=True)
    sys.exit(1 if _cm.failed else 0)


if __name__ == "__main__":
    main()
