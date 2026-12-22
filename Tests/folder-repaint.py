"""The folder's page comes back after the game lost it, without a sleep or a change of the construction state.

Gives and holds the motel and the sweatshop folder, throws each page texture away, waits, and reads the middle pixel
and the hand. A lost page is black until something paints it again. Prints PASS/FAIL per check and writes one shot
per site and step to OUT.

usage: folder-repaint.py --slot mptestA --out _drafts/based-motelfolder
"""
import argparse
import os
import re
import shutil
import subprocess
import sys
import time

S1 = r"F:\Projects\Mods\Schedule1\Workspace\tools\bridge\s1.py"
SITES = ("motelroom", "sweatshop")
# Longer than the board's check interval of one second.
SETTLE = 3

failed = 0


def s1(slot, *args):
    out = subprocess.run([sys.executable, S1, "--slot", slot, *args], capture_output=True, text=True, timeout=180,
                         encoding="utf-8", errors="replace")
    return out.returncode, (out.stdout + out.stderr).strip()


def report(ok, label, detail=""):
    global failed
    if not ok:
        failed += 1
    print("%s %s%s" % ("PASS" if ok else "FAIL", label, (": " + detail) if detail else ""), flush=True)


def folder(slot, site, word, expect):
    text = s1(slot, "run", "--until", expect + "|rror", "baseddiag", "site=" + site, "folder", word)[1]
    if expect not in text:
        report(False, "%s folder %s" % (site, word), text[-300:])
    return text


def painted(slot, site, label):
    text = folder(slot, site, "pixel", "baseddiag: folder pixel")
    found = re.search(r"folder pixel created=(\w+), middle=(\d+\.\d+)/(\d+\.\d+)/(\d+\.\d+)", text)
    if not found:
        report(False, "%s %s" % (site, label), text[-300:])
        return
    # The page is cream paper in the middle; a lost or never painted texture is black.
    bright = max(float(found.group(i)) for i in (2, 3, 4))
    report(bright > 0.3, "%s %s" % (site, label), found.group(0))


def shot(slot, out, name):
    code, text = s1(slot, "shot")
    found = re.search(r"([A-Z]:\\[^\"\r\n]+\.png)", text)
    path = found.group(1).replace("\\\\", "\\") if found else ""
    if code == 0 and os.path.isfile(path):
        shutil.copy(path, os.path.join(out, name + ".png"))
        report(True, "shot %s" % name)
    else:
        report(False, "shot %s" % name, text[-300:])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--out", required=True)
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    for site in SITES:
        folder(a.slot, site, "give", "baseddiag: folder given")
        folder(a.slot, site, "hold", "baseddiag: folder in hand")
        time.sleep(SETTLE)
        painted(a.slot, site, "painted in the hand")
        folder(a.slot, site, "lose", "baseddiag: folder page texture released")
        time.sleep(SETTLE)
        shot(a.slot, a.out, site + "-after-loss")
        painted(a.slot, site, "painted again after the loss")
    print("%d check(s) failed" % failed)
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
