"""
Mr. Vance's first text after the sleep must not kill the game. The game builds his Messages entry on that first text
and reads his conversation's name string there; a name the collector had freed crashed natively in coreclr
(offset 0x1d4089, stack MSGConversation.SendMessage -> MessagesApp.CreateConversationUI). Each check reads every NPC
conversation's name with `baseddiag gcprobe` (is it still a string with the NPC's full name, does it survive full
collections), then runs the morning that opens his trade. Prints PASS/FAIL per check. One game start covers one
first text, so run it once per start in a fresh slot.

    python _wt-Based-vancecrash/tests/vance-text-crash.py --slot mptest
"""
import argparse
import os
import re
import sys
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "Workspace", "tools", "bridge"))
from s1 import Game, BridgeDown  # noqa: E402

SITE = "site=motelroom"
CELLAR = "donna.motel-cellar"


class Run:
    def __init__(self, slot):
        self.g = Game(slot)
        self.failed = 0

    def check(self, name, ok, detail=""):
        print("%s %s%s" % ("PASS" if ok else "FAIL", name, "" if ok else " | " + str(detail)[-500:].replace("\n", " ")), flush=True)
        if not ok:
            self.failed += 1
        return ok

    def lines(self, command, until, wait_ms=30000):
        answer = self.g.run(command, until=until, max_wait_ms=wait_ms)
        return "\n".join(l["text"] for l in (answer.get("result") or {}).get("lines", []))

    def probe(self, label):
        text = self.lines("baseddiag gcprobe 3", r"gc probe: \d+ conversations|Exception", 60000)
        summary = re.search(r"gc probe: (\d+) conversations, (\d+) broken names before, (\d+) freed", text)
        for line in text.splitlines():
            if "gc probe:" in line:
                print("info [%s] %s" % (label, line.split("gc probe:", 1)[1].strip()), flush=True)
        ok = summary is not None and summary.group(2) == "0" and summary.group(3) == "0"
        self.check("conversation names intact (%s)" % label, ok, text)
        return summary


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    args = parser.parse_args()
    run = Run(args.slot)

    run.probe("after load")
    text = run.lines("baseddiag %s phase cellar:complete" % SITE, "construction moved to|Exception|not")
    run.check("enter cellar:complete", "construction moved to" in text or "already" in text, text)
    run.lines("time 2100", "time|Exception")
    end, text = time.time() + 60, ""
    while time.time() < end:
        text = run.lines("baseddiag %s secret vance" % SITE, r"vance corner:|Exception")
        if "shown=True" in text and "contact unlocked=False" in text:
            break
        time.sleep(2)
    run.check("Vance attached, trade still closed", "shown=True" in text and "contact unlocked=False" in text, text)
    run.probe("Vance attached")

    text = run.lines("baseddiag %s secret story %s 3" % (SITE, CELLAR), r"baseddiag: secret story|Exception")
    run.check("story at 'told'", "= 3" in text, text)
    run.probe("before the morning")

    try:
        text = run.lines("baseddiag %s advance" % SITE, r"one sleep cycle requested|Exception", 60000)
        opened = re.search(r"Mr\. Vance's trade opened[^\r\n]*", text)
        run.check("trade opens and he texts, game alive", bool(opened) and run.g.up(), text)
    except BridgeDown as error:
        run.check("trade opens and he texts, game alive", False, "game died: %s | last log: %s" % (error, run.g.last_log_line()))
        print("RESULT %d failed" % (run.failed,), flush=True)
        return 1
    run.probe("after his text")
    print("RESULT %d failed" % run.failed, flush=True)
    return 1 if run.failed else 0


if __name__ == "__main__":
    sys.exit(main())
