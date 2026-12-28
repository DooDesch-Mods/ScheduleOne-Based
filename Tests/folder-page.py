"""The folder's page shows its paper, in the hand and on a wall, with every anti-aliasing setting of the game.

Game 0.4.9 covered the page with a full-screen effect and left a blank blue board. Per site and anti-aliasing mode the
page is painted twice: with the game's renderer features left on (the blank board must show, or the cause is wrong) and
as the mod paints it (the paper must show). Needs a Debug build, a game in a loaded save as host, and full graphics
(session.ps1 -Full), since the lean test settings may drop the effects. Prints PASS/FAIL per check and writes the
pages and screenshots to OUT; look at the screenshots, the lit board on screen is not measured.

usage: folder-page.py --slot mptestA --out _drafts/based-folderpage [--no-repro]
--no-repro: for game versions without the fault (0.4.7, 0.4.8), only the painting as the mod does it is checked.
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
# Indoors, so the wall nearest to the player is a room wall.
STANDS = {"motelroom": (-69.0, 1.2, 80.0), "sweatshop": (-63.0, 0.8, 137.0)}
AA_MODES = ("off", "fxaa", "smaa")
# Longer than the board's check interval of one second.
SETTLE = 3

failed = 0


def s1(slot, *args):
    out = subprocess.run([sys.executable, S1, "--slot", slot, *[str(a) for a in args]], capture_output=True,
                         text=True, timeout=180, encoding="utf-8", errors="replace")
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


def keep(path, out, name):
    if path and os.path.isfile(path):
        shutil.copy(path, os.path.join(out, name + ".png"))
        return True
    report(False, "picture %s" % name, path or "no file named")
    return False


def shot(slot, out, name, *args):
    code, text = s1(slot, *(args or ("shot",)))
    found = re.search(r"[A-Z]:[\\/][^\r\n\"]+?\.png", text)
    if code != 0 or not found:
        report(False, "shot %s" % name, text[-300:])
        return
    keep(found.group(0).replace("\\\\", "\\"), out, name)


def paper(slot, out, site, name):
    """The share of paper on the painted page, or None."""
    time.sleep(SETTLE)
    text = folder(slot, site, "dump", "baseddiag: folder page paper")
    found = re.search(r"folder page paper=(\d+\.\d+), file=(.+?\.png)", text)
    if not found:
        report(False, "%s %s" % (site, name), text[-300:])
        return None
    keep(found.group(2), out, "page-%s-%s" % (site, name))
    return float(found.group(1))


def pages(slot, out, site, aa, repro):
    if repro:
        folder(slot, site, "effects-on", "baseddiag: folder page painted with")
        share = paper(slot, out, site, aa + "-unfixed")
        if share is not None:
            report(share < 0.05, "%s aa=%s unfixed: the blank board is reproduced" % (site, aa), "paper %.2f" % share)
    folder(slot, site, "effects-off", "baseddiag: folder page painted with")
    share = paper(slot, out, site, aa + "-fixed")
    if share is not None:
        report(share > 0.3, "%s aa=%s fixed: the page shows its paper" % (site, aa), "paper %.2f" % share)


def wall(slot, out, site, aa):
    """A screenshot of the folder on the wall, from two metres towards the player."""
    state = folder(slot, site, "state", "baseddiag: folder ")
    spot = re.search(r"hung=\[\(([-\d.]+), ([-\d.]+), ([-\d.]+)\)", state)
    player = re.search(r'"position":\s*\[\s*([-\d.e]+),\s*([-\d.e]+),\s*([-\d.e]+)', s1(slot, "where")[1])
    if not spot or not player:
        report(False, "%s aa=%s wall shot" % (site, aa), "no hung folder" if not spot else "no player position")
        return
    target = [float(v) for v in spot.groups()]
    head = [float(v) for v in player.groups()]
    head[1] += 1.4
    away = [h - t for h, t in zip(head, target)]
    length = sum(v * v for v in away) ** 0.5 or 1.0
    eye = [round(t + v / length * 2.0, 3) for t, v in zip(target, away)]
    shot(slot, out, "%s-%s-wall" % (site, aa), "cam", "shot", "--eye", *eye, "--target", *target,
         "--settle", 30, "--sight", "off", "--fov", 55)


def vance(slot, out):
    """Based's other hidden cameras: the quest icons and the polaroid photo, to be looked at."""
    icons = os.path.join(os.path.abspath(out), "vance-icons")
    text = s1(slot, "run", "--until", "quest icons:|rror", "baseddiag", "site=motelroom", "quest", "icons", icons)[1]
    report("quest icons:" in text and "failed" not in text, "Vance quest icons rendered", text[-300:])
    text = s1(slot, "run", "--until", "trip photo:|rror", "baseddiag", "site=motelroom", "trip", "polaroid", "photo")[1]
    found = re.search(r"written to (.+?\.png)", text)
    if found:
        report(keep(found.group(1), out, "vance-polaroid"), "Vance polaroid photo taken")
    else:
        report(False, "Vance polaroid photo taken", text[-300:])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--no-repro", action="store_true")
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    for site in SITES:
        folder(a.slot, site, "give", "baseddiag: folder given")
        folder(a.slot, site, "hold", "baseddiag: folder in hand")
        for aa in AA_MODES:
            folder(a.slot, site, "aa-" + aa, "baseddiag: anti-aliasing")
            pages(a.slot, a.out, site, aa, not a.no_repro)
            shot(a.slot, a.out, "%s-%s-hand" % (site, aa))
        s1(a.slot, "tp", "--", *STANDS[site])
        time.sleep(SETTLE)
        folder(a.slot, site, "wall", "baseddiag: folder hung on the")
        for aa in AA_MODES:
            folder(a.slot, site, "aa-" + aa, "baseddiag: anti-aliasing")
            time.sleep(SETTLE)
            wall(a.slot, a.out, site, aa)
    vance(a.slot, a.out)
    print("%d check(s) failed, pictures in %s" % (failed, os.path.abspath(a.out)))
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
