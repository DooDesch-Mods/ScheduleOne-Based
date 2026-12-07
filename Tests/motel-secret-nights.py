"""
The motel cellar's nights (Secret D): it waits three nights after the loading dock, a dry night passes without a notice,
every rainy night it waits through costs a text from Donna, and once found no night sends one again. Forces the
weather with baseddiag, sleeps with baseddiag advance and reads the log lines of each step.

    python _wt-Based-secretd/Tests/motel-secret-nights.py --slot mptest
"""
import argparse
import os
import re
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "Workspace", "tools", "bridge"))
from s1 import Game  # noqa: E402

SITE = "site=motelroom"
NAME = "donna.motelroom/donna.motel-cellar"
VENDOR = "donna_martin"
NIGHTS = 3
SLEPT = "one sleep cycle requested|Sleep skipped|Exception"
STATUS = "secret actions waiting|Exception"


def lines(game, command, until):
    # The bridge returns the lines it caught while the command ran; a line logged in the same frame as the sleep
    # can be missed there, so the log written meanwhile is read as well.
    path = game.log_path()
    start = os.path.getsize(path) if path else 0
    answer = game.run(command, until=until, max_wait_ms=60000)
    text = "\n".join(l["text"] for l in (answer.get("result") or {}).get("lines", []))
    if path:
        with open(path, "rb") as f:
            f.seek(start)
            text += "\n" + f.read().decode("utf-8", "replace")
    else:
        print("warn: no MelonLoader log found; only the bridge lines are checked")
    return text


def status(game):
    text = lines(game, "baseddiag %s secret status" % SITE, STATUS)
    match = re.search(re.escape(NAME) + r": ready=(\w+), discovered=(\w+)", text)
    if not match:
        print("warn: no secret status line for %s | %s" % (NAME, text[-300:].replace("\n", " ")))
        return None, None, text
    return match.group(1) == "True", match.group(2) == "True", text


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    args = parser.parse_args()
    game = Game(args.slot)
    failed = 0

    def check(name, ok, detail):
        nonlocal failed
        print("%s %s%s" % ("PASS" if ok else "FAIL", name, "" if ok else " | " + detail[-400:].replace("\n", " ")))
        if not ok:
            failed += 1

    text = lines(game, "baseddiag %s phase dock:complete" % SITE, "construction moved to|Exception")
    check("enter dock:complete", "construction moved to" in text, text)
    try:
        text = lines(game, "baseddiag rain dry", "baseddiag: rain|Exception")
        check("nights forced dry", "rain dry set" in text or "forced=False" in text, text)
        ready, found, text = status(game)
        check("hidden after the dock", ready is False and found is False, text)

        # Dry nights until the cellar waits to be found; it takes exactly the reveal nights.
        nights, quiet = 0, True
        while nights < NIGHTS + 2:
            text = lines(game, "baseddiag advance", SLEPT)
            nights += 1
            if "Hidden build " + NAME in text and "missed" in text:
                quiet = False
            ready, found, detail = status(game)
            if ready:
                break
        check("waits after %d nights" % NIGHTS, ready is True and nights == NIGHTS, "ready=%s after %d nights | %s" % (ready, nights, detail))
        check("no notice before it waits", quiet, text)

        text = lines(game, "baseddiag advance", SLEPT)
        check("dry night sends no notice", "waited through sleep cycle" in text and "without rain" in text
              and "texted by " + VENDOR not in text, text)

        text = lines(game, "baseddiag rain on", "baseddiag: rain|Exception")
        check("nights forced rainy", "forced=True" in text, text)
        for night in (1, 2):
            text = lines(game, "baseddiag advance", SLEPT)
            check("rainy night %d is missed" % night, "Hidden build " + NAME + " was missed in the rainy night" in text, text)
            check("rainy night %d texts Donna" % night, re.search(r"missed-night notice of " + re.escape(NAME) + " texted by " + VENDOR, text) is not None, text)
        ready, found, text = status(game)
        check("still waiting after missed nights", ready is True and found is False, text)

        text = lines(game, "baseddiag %s secret find donna.motel-cellar" % SITE, "texted by " + VENDOR + "|could not be sent|as a notification|refused|Exception")
        check("found at the vent", "discovered by the host" in text and "texted by " + VENDOR in text, text)
        ready, found, text = status(game)
        check("found, no longer waiting", ready is False and found is True, text)

        text = lines(game, "baseddiag advance", SLEPT)
        check("rainy night after the find sends nothing", "Hidden build " + NAME not in text and "missed-night notice" not in text, text)
    finally:
        lines(game, "baseddiag rain off", "baseddiag: rain|Exception")
    print("motel-secret-nights: %d failed" % failed)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
