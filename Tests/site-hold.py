"""A site whose build is blocked by items on its red walls holds only its own build at night; the other sites build on.

On the host it puts the Sweatshop wing under construction with the save's items still on its marked walls and the
Storage Unit loft under construction with clear walls, then sleeps one night: the loft moves one night on, the wing
stays and keeps naming its blockers, also after the Storage Unit plan was opened (that plan outlines nothing on the
Sweatshop walls, which used to clear the one shared hold). Then the wing's blockers are picked up and one more night
runs: now the wing moves on and its hold is gone. Prints PASS/FAIL per check and writes plan shots to OUT.

Needs a Debug build of Based in a running test slot on template `played` (the Sweatshop walls hold items there).

usage: site-hold.py --slot mptest3 --out _drafts/based-sitehold/shots
"""
import argparse
import os
import re
import shutil
import subprocess
import sys
import time

S1 = r"F:\Projects\Mods\Schedule1\Workspace\tools\bridge\s1.py"
MING, WING = "ming.sweatshop", "ming.restaurant-wing"
STORAGE, LOFT = "ray.storageunit", "ray.storageunit-loft"
failed = 0


def s1(slot, *args, timeout=180):
    out = subprocess.run([sys.executable, S1, "--slot", slot, *args], capture_output=True, text=True, timeout=timeout,
                         encoding="utf-8", errors="replace")
    return out.returncode, (out.stdout + out.stderr).strip()


def run(slot, until, *command):
    return s1(slot, "run", "--max-wait", "60000", "--until", until, *command)[1].replace('\\"', '"')


def report(ok, label, detail=""):
    global failed
    if not ok:
        failed += 1
    print("%s %s%s" % ("PASS" if ok else "FAIL", label, (": " + detail) if detail else ""), flush=True)
    return ok


def nights(slot):
    """(wing nights, loft nights) from baseddiag sites."""
    text = run(slot, r"baseddiag sites: 3|rror", "baseddiag", "sites")
    wing = re.search(re.escape(WING) + r" \w+ \((\d+)/\d+ nights\)", text)
    loft = re.search(re.escape(LOFT) + r"=\w+ \((\d+)/\d+\)", text)
    if not (wing and loft):
        report(False, "sites readout", text[-400:])
        return None, None
    return int(wing.group(1)), int(loft.group(1))


def held(slot, site):
    text = run(slot, "baseddiag held:|rror", "baseddiag", "site=" + site, "heldby")
    m = re.search(r"baseddiag held: language \w+; names '([^']*)'", text)
    if not m:
        report(False, "heldby on " + site, text[-300:])
        return None
    return m.group(1)


def advance(slot):
    text = run(slot, r"Construction sleep cycle \d+ applied|Sleep skipped|rror", "baseddiag", "advance")
    report(bool(re.search(r"Construction sleep cycle \d+ applied", text)), "night applied", text[-200:])
    time.sleep(2)


def open_plan(slot, site):
    run(slot, "baseddiag: folder given|rror", "baseddiag", "site=" + site, "folder", "give")
    for word, expect in (("close", "baseddiag: folder plan closed"), ("hold", "baseddiag: folder in hand"),
                         ("close", "baseddiag: folder plan closed"), ("open", "Project folder opened")):
        text = run(slot, expect + "|rror|not on the hotbar", "baseddiag", "site=" + site, "folder", word)
        if word == "open":
            report(expect in text, "%s plan opened" % site, text[-200:])
    time.sleep(1.5)


def close_plan(slot, site):
    run(slot, "baseddiag: folder plan closed|rror", "baseddiag", "site=" + site, "folder", "close")


def shot(slot, out, name):
    code, text = s1(slot, "shot")
    m = re.search(r"([A-Z]:\\[^\"\r\n]+\.png)", text)
    path = m.group(1).replace("\\\\", "\\") if m else ""
    if report(code == 0 and os.path.isfile(path), "shot " + name, "" if code == 0 else text[-300:]):
        shutil.copy(path, os.path.join(out, name + ".png"))


def notice(slot, site):
    text = run(slot, "baseddiag: \\{|rror", "baseddiag", "site=" + site, "status")
    m = re.search(r'"notice":"([^"\\]*(?:\\.[^"\\]*)*)"', text)
    return m.group(1).replace('\\"', '"') if m else ""


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--out", required=True)
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    slot = a.slot

    run(slot, "baseddiag: language set to|rror", "baseddiag", "lang", "en")
    s1(slot, "time", "1200")
    text = run(slot, "baseddiag: blockers=", "baseddiag", "site=" + MING, "blockers")
    report(bool(re.search(r"blockers=[^;]+;", text)), "sweatshop walls hold items", text[-200:])
    for site, phase in ((MING, "ordered"), (STORAGE, LOFT + ":ordered")):
        text = run(slot, "construction moved to|rror", "baseddiag", "site=" + site, "phase", phase)
        report("construction moved to" in text, site + " under construction", text[-200:])

    wing0, loft0 = nights(slot)
    advance(slot)
    wing1, loft1 = nights(slot)
    if wing0 is not None and wing1 is not None:
        report(loft1 == loft0 + 1, "storage loft built one night while the sweatshop is held", "%s -> %s" % (loft0, loft1))
        report(wing1 == wing0, "sweatshop wing kept its night", "%s -> %s" % (wing0, wing1))
    names = held(slot, MING)
    report(bool(names), "sweatshop hold names its blockers", names or "")
    report(held(slot, STORAGE) == "", "storage unit has no hold")

    # The Storage Unit plan outlines nothing on the Sweatshop walls; the Sweatshop hold must stay.
    open_plan(slot, STORAGE)
    shot(slot, a.out, "storage-plan-while-sweatshop-held")
    close_plan(slot, STORAGE)
    names = held(slot, MING)
    report(bool(names), "sweatshop hold survives the storage unit plan", names or "")
    hold_line = notice(slot, MING)
    # The plan answers in the game's language: English or German.
    report(hold_line.startswith(("On hold: move", "Baustopp:")), "sweatshop plan says on hold", hold_line)
    open_plan(slot, MING)
    shot(slot, a.out, "sweatshop-plan-held")
    close_plan(slot, MING)

    text = run(slot, "baseddiag: blockers=", "baseddiag", "site=" + MING, "blockers", "clear")
    report(bool(re.search(r"blockers=;", text)), "sweatshop walls cleared", text[-200:])
    advance(slot)
    wing2, loft2 = nights(slot)
    if wing1 is not None and wing2 is not None:
        report(wing2 == wing1 + 1, "sweatshop wing builds again once its walls are clear", "%s -> %s" % (wing1, wing2))
        report(loft2 == loft1 + 1, "storage loft built on", "%s -> %s" % (loft1, loft2))
    report(held(slot, MING) == "", "sweatshop hold cleared")
    open_plan(slot, MING)
    shot(slot, a.out, "sweatshop-plan-after-clear")
    close_plan(slot, MING)
    print("site-hold: %d failed" % failed, flush=True)
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
