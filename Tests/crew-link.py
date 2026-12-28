"""A crew move whose link restore throws must still open the room, also on a save that already hangs in that state.

Run as the -Check of session.ps1 with a Debug build of Based, on template `played`:
  stuck   orders the wing with the crew's move, makes every link restore throw, finishes the build, then checks the
          finished room and saves. On a Based without the fix the room stays closed.
  reopen  on the save `stuck` left (-KeepSlot -Template none): loads it with the fix and checks record, objects and
          placement; then loads the same save again with the link restores throwing and checks once more.

usage: crew-link.py stuck|reopen   (the phase can also come from $env:CREW_LINK_PHASE; the slot from $env:S1_SLOT)
"""
import importlib.util
import os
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


def stuck(slot, run):
    os.makedirs(os.path.dirname(STATE), exist_ok=True)
    _cm.order(slot, STATE)
    _cm.finish(slot, STATE, link_fail=True)
    _cm.place(slot)
    answer, lines = _us.save(run)
    _cm.report(bool(answer and answer.get("ok")), "the finished room is saved", str(answer))


def restored_lines(run, mark):
    return [l for l in run.lines(mark) if "link(s) restored" in str(l)]


def reopen(slot, run):
    print("-- load with the fix", flush=True)
    _cm.finish(slot, STATE)
    _cm.place(slot)
    print("-- the same save again, every link restore throwing", flush=True)
    run.cmd("baseddiag crewlinkfail", wait=2.0)
    _us.menu(run)
    mark = run.mark()
    _us.load(run)
    time.sleep(5)
    lines = restored_lines(run, mark)
    _cm.report(any(" 0 of " in str(l) for l in lines), "the room opens although every link restore throws",
               str(lines[-1])[-200:] if lines else "no crew move ran on this load")
    _cm.finish(slot, STATE)
    _cm.place(slot)


def main():
    slot = os.environ.get("S1_SLOT") or "mptest9"
    phase = sys.argv[1] if len(sys.argv) > 1 else os.environ.get("CREW_LINK_PHASE", "")
    if phase not in ("stuck", "reopen"):
        sys.exit(__doc__)
    run = _us._rpc.Run(slot)
    {"stuck": stuck, "reopen": reopen}[phase](slot, run)
    print("crew-link %s: %d failed" % (phase, _cm.failed), flush=True)
    sys.exit(1 if _cm.failed else 0)


if __name__ == "__main__":
    main()
