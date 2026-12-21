"""
The motel vent's hints: once the cellar waits, the vent can be looked through at any time, and without its light it
tells the player to come back on a rainy night. Donna's missed-night text names the ladder, the rain and the hour, the
journal page "The glowing vent" opens after the first missed night, and the find closes it. Presses the interact key
on the vent like a player (bridge `interact`), forces weather and light with baseddiag, and reads the log lines.
Prints PASS or FAIL per check.

    python _wt-Based-vent-hint/Tests/motel-vent-hint.py --slot mptest
"""
import argparse
import os
import re
import sys
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "Workspace", "tools", "bridge"))
from s1 import Game  # noqa: E402

SITE = "site=motelroom"
NAME = "donna.motelroom/donna.motel-cellar"
VENDOR = "donna_martin"
LOOK = "Based_MotelSecretLook"
# On the slope west of the annex, facing the grate low in its plinth (MotelSecret: x -74.30, z 77.6..78.0).
STAND = (-75.4, 77.8)
SLEPT = "one sleep cycle requested|Sleep skipped|Exception"
STATUS = "secret actions waiting|Exception"
# The text follows the game language; English and German are checked.
MISSED = r"(That little vent by the ladder behind your annex was glowing all night in the rain again" \
         r"|Die kleine Lüftung an der Leiter hinter deinem Anbau hat im Regen wieder die ganze Nacht geglüht)"


class Run:
    def __init__(self, slot):
        self.game = Game(slot)
        self.failed = 0

    def check(self, name, ok, detail=""):
        print("%s %s%s" % ("PASS" if ok else "FAIL", name, "" if ok else " | " + str(detail)[-400:].replace("\n", " ")))
        if not ok:
            self.failed += 1

    def mark(self):
        path = self.game.log_path()
        return os.path.getsize(path) if path else 0

    def since(self, start):
        path = self.game.log_path()
        if not path:
            return ""
        with open(path, "rb") as f:
            f.seek(start)
            return f.read().decode("utf-8", "replace")

    def wait_line(self, start, pattern, seconds):
        end = time.time() + seconds
        while True:
            match = re.search(pattern, self.since(start))
            if match or time.time() >= end:
                return match
            time.sleep(.5)

    def lines(self, command, until):
        start = self.mark()
        answer = self.game.run(command, until=until, max_wait_ms=60000)
        text = "\n".join(l["text"] for l in (answer.get("result") or {}).get("lines", []))
        return text + "\n" + self.since(start)

    def status(self):
        return self.lines("baseddiag %s secret status" % SITE, STATUS)

    def stand_at_vent(self):
        x, z = STAND
        ground = self.game.call("ground_height", {"x": x, "z": z}).get("result") or {}
        y = float(ground.get("y", ground.get("height", 0.0))) + .1
        self.game.call("teleport", {"x": x, "y": y, "z": z, "yaw": 90.0}, timeout_ms=8000)
        time.sleep(1.5)

    def interact(self):
        answer = self.game.call("interact", {"query": LOOK})
        return answer.get("ok"), answer


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    args = parser.parse_args()
    run = Run(args.slot)
    g = run

    text = g.lines("baseddiag %s phase dock:complete" % SITE, "construction moved to|Exception")
    g.check("enter dock:complete", "construction moved to" in text, text)
    try:
        g.lines("baseddiag rain dry", "baseddiag: rain|Exception")
        g.lines("baseddiag %s secret light auto" % SITE, "secret light auto set|Exception")
        text = g.status()
        g.check("no look before the cellar waits", re.search(r"look (not built|inactive)", text) is not None, text)

        nights_start = g.mark()
        ready = False
        for _ in range(5):
            g.lines("baseddiag advance", SLEPT)
            text = g.status()
            if re.search(re.escape(NAME) + r": ready=True", text):
                ready = True
                break
        g.check("cellar waits after dry nights", ready, text)
        g.check("look active while the cellar waits", g.wait_line(nights_start, r"look active|Motel vent can be looked through", 5) is not None,
                g.since(nights_start))
        g.check("find page closed before a missed night",
                g.wait_line(nights_start, r"Find page of " + re.escape(NAME) + r" stays closed: no missed night yet", 3) is not None,
                g.since(nights_start)[-400:])

        g.stand_at_vent()
        start = g.mark()
        ok, answer = g.interact()
        g.check("interact on the dark vent", bool(ok), answer)
        told = g.wait_line(start, r"looked through the motel vent without its light", 5)
        g.check("dark vent tells the player to come back", told is not None, g.since(start))
        g.check("dark vent finds nothing", "discovered by" not in g.since(start), g.since(start))
        shot = g.game.call("screenshot", {}, timeout_ms=15000).get("result")
        print("info: dark-vent screenshot %s" % shot)

        g.lines("baseddiag rain on", "baseddiag: rain|Exception")
        start = g.mark()
        text = g.lines("baseddiag advance", SLEPT)
        g.check("rainy night is missed", "Hidden build " + NAME + " was missed in the rainy night" in text, text)
        g.check("Donna's text names ladder, rain and hour",
                g.wait_line(start, r"texted by " + VENDOR + r": " + MISSED, 10) is not None, g.since(start))
        g.check("find page opens after the missed night",
                g.wait_line(start, r"Find page of " + re.escape(NAME) + r" started", 10) is not None, g.since(start))

        g.lines("baseddiag %s secret light on" % SITE, "secret light on set|Exception")
        time.sleep(1.5)
        g.stand_at_vent()
        start = g.mark()
        ok, answer = g.interact()
        g.check("interact on the glowing vent", bool(ok), answer)
        g.check("glowing vent finds the cellar", g.wait_line(start, r"discovered by the host", 10) is not None, g.since(start))
        g.check("find page completes with the find",
                g.wait_line(start, r"Find page of " + re.escape(NAME) + r" completed", 10) is not None, g.since(start))
        # A forced light keeps the vent ready; the find is judged with the light left to the night.
        g.lines("baseddiag %s secret light auto" % SITE, "secret light auto set|Exception")
        time.sleep(1.5)
        text = g.status()
        g.check("look gone after the find", re.search(r"look (not built|inactive)", text) is not None, text)
    finally:
        g.lines("baseddiag rain off", "baseddiag: rain|Exception")
        g.lines("baseddiag %s secret light auto" % SITE, "secret light auto set|Exception")
    print("motel-vent-hint: %d failed" % g.failed)
    return 1 if g.failed else 0


if __name__ == "__main__":
    sys.exit(main())
