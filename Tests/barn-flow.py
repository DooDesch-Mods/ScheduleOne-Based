"""
The Barn's greenhouse from the order to the finished room, the way a save goes through it: permit and build paid in cash,
furniture on the marked wall holds the work, two nights, and a save and reload in the middle of the work and after it.
One PASS or FAIL line per check, exit 0 only when all pass.

Starts from a save that owns the Barn and has no Barn build (template `played` after `setowned barn`); the save holds the
finished greenhouse afterwards. Needs Debug builds of MapExpansions and Based in a running test slot.

    python _wt-Based-barn/Tests/barn-flow.py --slot mptest2 [--save 5]
"""
import argparse
import importlib.util
import os
import re
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("ray_plan_copies", os.path.join(HERE, "ray-plan-copies.py"))
_rpc = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_rpc)

SITE = "baseddiag site=barn "
PERMIT, BUILD = "ray.barn-permit", "ray.barn-greenhouse"
PERMIT_PRICE, BUILD_PRICE, STAFF = 1500, 4500, 3
FAILED = r"world state '[^']*' failed|Save blocked|construction unchanged because of an earlier failure|\[Based\].*could not be applied"
APPLIED = r"world state: 'based_barn_greenhouse' applied '%s'"


class Run(_rpc.Run):
    def ask(self, command, pattern, timeout=10):
        mark = self.mark()
        self.g.call("run_console_command", {"command": command, "capture": False})
        return (self.wait_line(mark, pattern, timeout) or "").strip()

    def build(self):
        line = self.ask("baseddiag sites", r"baseddiag sites: \d+ ray\.barn ")
        permit = re.search(re.escape(PERMIT) + r" (\w+) \(", line)
        work = re.search(re.escape(BUILD) + r"=(\w+) \((\d+)/", line)
        return (permit.group(1) if permit else "?", work.group(1) if work else "?", int(work.group(2)) if work else -1)

    def limit(self):
        m = re.search(r"staff (\d+)/(\d+)", self.ask(SITE + "staff", r"baseddiag: staff \d+/\d+"))
        return int(m.group(2)) if m else -1

    def buy(self, kind, upgrade, price):
        before = self.cash()
        line = self.ask(SITE + "buy %s %s" % (kind, upgrade), r"baseddiag: buy |rror", 20)
        time.sleep(2)
        paid = before - self.cash()
        self.check("%s of %s bought for $%d" % (kind, upgrade, price), "accepted" in line and abs(paid - price) < 1, "%s | paid %s" % (line[-160:], paid))

    def night(self):
        mark = self.mark()
        self.g.call("run_console_command", {"command": "baseddiag advance", "capture": False})
        line = self.wait_line(mark, r"sleep cycle \d+ applied|held in sleep cycle|Sleep skipped|" + FAILED, 60) or ""
        time.sleep(3)
        return line.strip()

    def reload(self, save, label, expected, state):
        mark = self.mark()
        answer = self.g.call("save_now", {}, timeout_ms=60000)
        time.sleep(3)
        bad = [l for l in self.lines(mark) if re.search(FAILED, l)]
        self.check("%s: saved" % label, bool(answer and answer.get("ok")) and not bad, bad[:1] or "")
        cash, limit = self.cash(), self.limit()
        self.g.call("return_to_menu", {}, timeout_ms=60000)
        time.sleep(8)
        mark = self.mark()
        for _ in range(6):
            reply = self.g.call("load_save", {"slot": save}, timeout_ms=60000)
            if reply and reply.get("ok") and (reply.get("result") or {}).get("loading"):
                break
            time.sleep(5)
        ready, last = self.g.wait_ready(timeout=600, interval=5, say=lambda s: None)
        self.check("%s: loaded" % label, ready, "" if ready else last)
        time.sleep(8)
        self.check("%s: the build is where it was" % label, self.build() == expected, (self.build(), expected))
        self.check("%s: its world state stands" % label, bool(self.lines(mark, APPLIED % state)), "" if self.lines(mark, APPLIED % state) else "no applied line")
        self.check("%s: cash and employee limit kept" % label, abs(self.cash() - cash) < 1 and self.limit() == limit, (self.cash(), cash, self.limit(), limit))
        bad = [l.strip()[-220:] for l in self.lines(mark, FAILED)]
        self.check("%s: no failure in the log" % label, not bad, bad[:2] or "")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--save", type=int, default=5)
    args = parser.parse_args()
    r = Run(args.slot)
    r.set_cash(20000)
    limit = r.limit()
    if not r.check("the save has no Barn build yet", r.build()[1] in ("RightsMissing", "RightsOwned") and r.build()[2] == 0, r.build()):
        return r.summary()
    # Furniture on the marked wall refuses the order and is named; with a clear wall the missing permit does.
    blocked = r.ask(SITE + "blockers greenhouse", r"baseddiag: blockers=")
    if re.search(r"blockers=[^;]+;", blocked):
        line = r.ask(SITE + "buy construction " + BUILD, r"baseddiag: buy |rror", 20)
        r.check("furniture in front of the new doorway refuses the order", "accepted" not in line and "Move" in line, line[-200:])
        r.ask(SITE + "blockers clear greenhouse", r"baseddiag: blockers=")
    else:
        r.note("no furniture in front of the new doorway in this save")
    # The request goes out and the host's engine refuses it, so the cash and the stage tell.
    cash = r.cash()
    r.ask(SITE + "buy construction " + BUILD, r"baseddiag: buy |rror", 20)
    time.sleep(3)
    r.check("no build and no payment without the permit", r.build() == ("RightsMissing", "RightsMissing", 0) and abs(r.cash() - cash) < 1, (r.build(), cash, r.cash()))
    r.buy("rights", PERMIT, PERMIT_PRICE)
    mark = r.mark()
    r.buy("construction", BUILD, BUILD_PRICE)
    r.check("order day: the marked pines and the foreman's table stand", bool(r.wait_line(mark, APPLIED % "order", 20)))
    r.reload(args.save, "order day", ("Complete", "Constructing", 0), "order")

    mark = r.mark()
    r.note(r.night()[-160:])
    r.check("night 1: the frame stands", r.build()[1:] == ("Constructing", 1) and bool(r.wait_line(mark, APPLIED % "frame", 20)), r.build())
    r.reload(args.save, "frame", ("Complete", "Constructing", 1), "frame")
    r.check("frame: no more employees yet", r.limit() == limit, (r.limit(), limit))

    mark = r.mark()
    r.note(r.night()[-160:])
    r.check("night 2: the greenhouse is finished", r.build()[1:] == ("Complete", 2) and bool(r.wait_line(mark, APPLIED % "complete", 20)), r.build())
    r.check("three more employees can work here", r.limit() == limit + STAFF, (limit, r.limit()))
    r.reload(args.save, "finished", ("Complete", "Complete", 2), "complete")
    return r.summary()


if __name__ == "__main__":
    sys.exit(main())
