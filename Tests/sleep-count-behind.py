"""Construction counts a real night when the save's construction state is ahead of the game's sleep count.

On the host it runs `baseddiag advance` until Based's last construction cycle is three past the game's Sleep_Count (the
state a restored or copied game save leaves), puts the Storage Unit loft under construction, then runs the game's own
sleep (`baseddiag sleep`) twice. Each night must log the warning that it counts as the next cycle, apply that cycle and
move the loft on one night; no night may log "Sleep skipped". Prints PASS/FAIL per check and writes a shot to OUT.

Needs a Debug build of Based in a running test slot on template `played`.

usage: sleep-count-behind.py --slot mptest3 --out _drafts/based-sleepcount/shots
"""
import argparse
import os
import re
import shutil
import subprocess
import sys
import time

S1 = r"F:\Projects\Mods\Schedule1\Workspace\tools\bridge\s1.py"
STORAGE, LOFT = "ray.storageunit", "ray.storageunit-loft"
NIGHT = r"Construction sleep cycle \d+ applied|Sleep skipped|Sleep ended; construction unchanged|rror"
NIGHT_DONE = r"Construction sleep cycle \d+ applied|Sleep skipped|Sleep ended; construction unchanged"
failed = 0
OUT = "."


def s1(slot, *args, timeout=180):
    out = subprocess.run([sys.executable, S1, "--slot", slot, *args], capture_output=True, text=True, timeout=timeout,
                         encoding="utf-8", errors="replace")
    return out.returncode, (out.stdout + out.stderr).strip()


def run(slot, until, *command, wait=60000):
    return s1(slot, "run", "--max-wait", str(wait), "--until", until, *command)[1].replace('\\"', '"')


def report(ok, label, detail=""):
    global failed
    if not ok:
        failed += 1
    print("%s %s%s" % ("PASS" if ok else "FAIL", label, (": " + detail) if detail else ""), flush=True)
    return ok


def counts(slot):
    text = run(slot, r"baseddiag: sleep count|rror", "baseddiag", "sleep", "count")
    m = re.search(r"sleep count (\d+), last construction cycle (-?\d+)", text)
    if not m:
        report(False, "sleep count readout", text[-300:])
        return None, None
    return int(m.group(1)), int(m.group(2))


def loft_nights(slot):
    text = run(slot, r"baseddiag sites: 3|rror", "baseddiag", "sites")
    m = re.search(re.escape(LOFT) + r"=(\w+)(?: \((\d+)/(\d+)\))?", text)
    if not m:
        report(False, "loft readout", text[-400:])
        return None
    return m.group(0)


def nights_of(readout):
    m = re.search(r"\((\d+)/\d+\)", readout or "")
    return int(m.group(1)) if m else None


def real_sleep(slot, label):
    count, last = counts(slot)
    before = loft_nights(slot)
    # The sleep waits on the daily summary until the player clicks Continue; the night step follows that click.
    text = run(slot, r"local player ready|no local player", "baseddiag", "sleep", wait=10000)
    for _ in range(4):
        time.sleep(3)
        text += "\n" + run(slot, NIGHT_DONE, "baseddiag", "sleep", "continue", wait=30000)
        if re.search(NIGHT_DONE, text):
            break
    with open(os.path.join(OUT, label.replace(" ", "-") + ".log"), "w", encoding="utf-8") as f:
        f.write(text)
    expected = "The game's sleep count %d is not past the last construction cycle %d; this night counts as cycle %d." % (
        count + 1, last, last + 1)
    # The command capture keeps only its newest lines, and NPC walk traces can push the warning out; the log has it.
    logged = s1(slot, "log", "-n", "3000", "--grep", "not past the last construction cycle")[1]
    report(expected in logged, label + " warns and counts the night as cycle %d" % (last + 1), expected if expected in logged else logged[-400:] or text[-400:])
    report("Construction sleep cycle %d applied" % (last + 1) in text and "Sleep skipped" not in text,
           label + " applied cycle %d" % (last + 1), (re.findall(NIGHT, text) or ["no night line"])[-1])
    time.sleep(8)
    after = loft_nights(slot)
    b, a = nights_of(before), nights_of(after)
    report(b is not None and (a == b + 1 or (a is None and "Complete" in (after or ""))),
           label + " moved the loft one night", "%s -> %s" % (before, after))
    count2, last2 = counts(slot)
    report(count2 == count + 1 and last2 == last + 1, label + " counts", "game %s -> %s, construction %s -> %s" % (count, count2, last, last2))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--out", required=True)
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    global OUT
    OUT = a.out
    slot = a.slot

    run(slot, "baseddiag: language set to|rror", "baseddiag", "lang", "en")
    count, last = counts(slot)
    if count is None:
        sys.exit(1)
    for _ in range(60):
        if last >= count + 3:
            break
        run(slot, NIGHT, "baseddiag", "advance")
        time.sleep(1)
        count, last = counts(slot)
    report(last >= count + 3, "construction state ahead of the game's sleep count", "sleep count %s, last cycle %s" % (count, last))

    text = run(slot, "construction moved to|rror", "baseddiag", "site=" + STORAGE, "phase", LOFT + ":ordered")
    report("construction moved to" in text, "storage loft under construction", text[-200:])

    real_sleep(slot, "first real sleep")
    time.sleep(5)
    real_sleep(slot, "second real sleep")

    code, text = s1(slot, "shot")
    m = re.search(r"([A-Z]:\\[^\"\r\n]+\.png)", text)
    path = m.group(1).replace("\\\\", "\\") if m else ""
    if report(code == 0 and os.path.isfile(path), "shot after the second night"):
        shutil.copy(path, os.path.join(a.out, "after-second-night.png"))
    print("sleep-count-behind: %d failed" % failed, flush=True)
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
