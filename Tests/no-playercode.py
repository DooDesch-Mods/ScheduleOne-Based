"""
A player whose game gave them no PlayerCode (Steam API not started) can still buy. Empties the code through
`baseddiag nocode`, buys the permit of Donna's site (motelroom) through the plan's purchase path, checks one debit, the
owned permit and that a second order takes no money, saves and reloads, checks the permit again, then restores the code
and makes one ordinary purchase at Ming's site (sweatshop). Prints PASS/FAIL per check, exit code 1 on any failure.

Needs a Debug build of Based in a running test slot, on a save without either permit, as host.

    python _wt-Based-permit/Tests/no-playercode.py --slot mptest [--save 5]
"""
import argparse
import os
import re
import sys
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "Workspace", "tools", "bridge"))
from s1 import Game  # noqa: E402

FIRST, SECOND = "motelroom", "sweatshop"


class Run:
    def __init__(self, slot):
        self.g = Game(slot)
        self.failed = 0

    def check(self, name, ok, detail=""):
        print("%s %s%s" % ("PASS" if ok else "FAIL", name, "" if ok else " | " + str(detail)[-400:].replace("\n", " ")), flush=True)
        if not ok:
            self.failed += 1
        return ok

    def mark(self):
        path = self.g.log_path()
        return path, os.path.getsize(path)

    def since(self, mark):
        with open(mark[0], "rb") as f:
            f.seek(mark[1])
            return f.read().decode("utf-8", "replace")

    def ask(self, command, pattern, timeout=15):
        mark = self.mark()
        self.g.call("run_console_command", {"command": command, "capture": False})
        end = time.time() + timeout
        while time.time() < end:
            m = re.search(pattern, self.since(mark))
            if m:
                return m
            time.sleep(.5)
        return None

    def cash(self):
        m = self.ask("baseddiag cash", r"baseddiag cash (-?[\d.]+)\.")
        return float(m.group(1)) if m else float("nan")

    def site(self, code):
        """(owned, permit id, stage) of a site."""
        m = self.ask("baseddiag sites", r"property %s, owned (\w+), (\S+) (\w+) \(" % code)
        return (m.group(1), m.group(2), m.group(3)) if m else ("?", "?", "?")

    def buy(self, code, label):
        owned, permit, stage = self.site(code)
        if owned != "True":
            self.g.call("run_console_command", {"command": "setowned " + code, "capture": False})
            time.sleep(3)
            owned, permit, stage = self.site(code)
        if not self.check("%s: %s owned, %s not bought yet" % (label, code, permit), owned == "True" and stage == "RightsMissing", (owned, permit, stage)):
            return
        self.g.call("run_console_command", {"command": "changecash 50000", "capture": False})
        time.sleep(1)
        before, mark = self.cash(), self.mark()
        answer = self.ask("baseddiag site=%s buy rights" % code, r"baseddiag: buy rights for [^\r\n]*")
        self.check("%s: order accepted" % label, answer is not None and "accepted" in answer.group(0), answer.group(0) if answer else self.since(mark))
        time.sleep(4)
        debits = re.findall(r"\[Based/Pay\] debited (\d+)", self.since(mark))
        paid = before - self.cash()
        self.check("%s: cash debited once" % label, len(debits) == 1 and abs(paid - float(debits[0])) < 1, (debits, paid))
        self.check("%s: permit owned" % label, self.site(code)[2] not in ("RightsMissing", "?"), self.site(code))
        before = self.cash()
        self.ask("baseddiag site=%s buy rights" % code, r"baseddiag: buy rights for [^\r\n]*")
        time.sleep(4)
        self.check("%s: a second order takes no money" % label, abs(before - self.cash()) < 1, (before, self.cash()))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--save", type=int, default=5)
    args = parser.parse_args()
    run = Run(args.slot)

    m = run.ask("baseddiag nocode", r"baseddiag: PlayerCode '([^']*)' -> '([^']*)', Based id '([^']*)'\.")
    if not run.check("PlayerCode emptied, Based id is 'local'", m is not None and m.group(2) == "" and m.group(3) == "local", m.group(0) if m else "no line"):
        sys.exit(1)
    code = m.group(1)

    run.buy(FIRST, "no code")

    run.g.call("save_now", {}, timeout_ms=60000)
    time.sleep(8)
    run.g.call("load_save", {"slot": args.save}, timeout_ms=60000)
    time.sleep(5)
    if run.check("save reloaded", run.g.wait_ready(timeout=300)[0], "not ready"):
        run.check("no code: permit still owned after reload", run.site(FIRST)[2] not in ("RightsMissing", "?"), run.site(FIRST))

    if run.check("the game's own code is back after the reload", bool(code), "the slot's game had no code"):
        run.ask("baseddiag nocode " + code, r"baseddiag: PlayerCode [^\r\n]*")
        run.buy(SECOND, "with code")

    print("%d failure(s)" % run.failed)
    sys.exit(1 if run.failed else 0)


if __name__ == "__main__":
    main()
