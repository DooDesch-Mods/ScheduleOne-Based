"""The build board lists every build of every site, says why a build is locked, and shows the same on the wall.

Drives a running test slot. For each site it reads the page's own state before the first payment, after it and with a
build under construction, then finishes that build and opens the board again: the finished build must arrive with the
state it was last seen in, so the page plays the stamp. Shoots each state. Prints PASS/FAIL per check.

usage: board-check.py --slot mptestN --out <folder> [--sites bungalow ...]
"""
import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import time

S1 = r"F:\Projects\Mods\Schedule1\Workspace\tools\bridge\s1.py"
APP = "based-plan"
# site: (builds in the list, first build ordered, all builds in the order they can be finished)
SITES = {
    "sweatshop": (2, "ming.restaurant-wing", ["ming.restaurant-wing", "ming.loading-dock"]),
    "motelroom": (4, "donna.motel-annex", ["donna.motel-annex", "donna.motel-backroom", "donna.motel-dock", "donna.motel-cellar"]),
    "bungalow": (4, "ray.bungalow-sunroom", ["ray.bungalow-sunroom", "ray.bungalow-deck", "ray.bungalow-carport", "ray.bungalow-storey"]),
    "storageunit": (4, "ray.storageunit-loft", ["ray.storageunit-loft", "ray.storageunit-east", "ray.storageunit-south", "ray.storageunit-bay"]),
    "barn": (4, "ray.barn-greenhouse", ["ray.barn-greenhouse", "ray.barn-cellar", "ray.barn-dock", "ray.barn-lean-to"]),
    "seweroffice": (3, "jen.seweroffice-hall", ["jen.seweroffice-hall", "jen.seweroffice-room", "jen.seweroffice-dock"]),
}
PERMITS = ("bungalow", "storageunit", "barn", "seweroffice")
FAILS = []


def s1(slot, *args, timeout=180):
    out = subprocess.run([sys.executable, S1, "--slot", slot, *args], capture_output=True, text=True, timeout=timeout,
                         encoding="utf-8", errors="replace")
    return out.returncode, (out.stdout + out.stderr).strip()


def report(ok, label, detail=""):
    print(ascii("%s  %s%s" % ("PASS" if ok else "FAIL", label, ("  - " + str(detail)) if detail and not ok else "")), flush=True)
    if not ok:
        FAILS.append(label)
    return ok


def run(slot, until, *command):
    return s1(slot, "run", "--until", until + "|rror", *command)[1]


class Board:
    def __init__(self, slot, site, out):
        self.slot, self.site, self.out = slot, site, out

    def diag(self, until, *words):
        return run(self.slot, until, "baseddiag", "site=" + self.site, *words)

    def open(self):
        text = self.diag("Project folder opened", "folder", "open")
        report("Project folder opened" in text, self.site + " board opened", text[-200:])

    def close(self):
        self.diag("folder plan closed", "folder", "close")

    def js(self, code):
        text = s1(self.slot, "eval", APP, code)[1].strip()
        for _ in range(3):
            try:
                value = json.loads(text)
            except ValueError:
                return text
            if not isinstance(value, str):
                return value
            text = value
        return text

    def state(self):
        value = self.js("s1.call('plan.state')")
        return value if isinstance(value, dict) else {}

    def shot(self, name):
        asked = time.time()
        code, answer = s1(self.slot, "shot")
        match = re.search(r"([A-Z]:\\[^\"\r\n]+\.png)", answer)
        path = match.group(1).replace("\\\\", "\\") if match else ""
        # The slot keeps the shots of every run and their names repeat: an older file is not this one.
        def fresh():
            return os.path.isfile(path) and os.path.getmtime(path) >= asked - 1
        while time.time() - asked < 10 and not fresh():
            time.sleep(0.2)
        if report(code == 0 and fresh(), "%s %s shot" % (self.site, name), answer[-200:]):
            shutil.copy(path, os.path.join(self.out, "%s-%s.png" % (self.site, name)))


def states(data):
    return {b["id"]: b["state"] for b in data.get("builds") or []}


def check(slot, site, out):
    count, first, order = SITES[site]
    b = Board(slot, site, out)
    s1(slot, "run", "setowned", site)
    if site == "seweroffice":
        run(slot, "baseddiag", "baseddiag", "sewerking")
    b.diag("folder given", "folder", "give")

    b.open()
    time.sleep(1.5)
    data = b.state()
    builds = data.get("builds") or []
    report(data.get("mode") == "menu" and len(builds) == count, "%s lists all %d builds before any payment" % (site, count), data)
    report(all(x["status"] for x in builds if x["state"] == "locked"), site + " every locked build names its reason", builds)
    report(data.get("count") == "0 / %d" % count, site + " counts the finished builds", data.get("count"))
    if site in PERMITS:
        report(bool(data.get("permit")) and all(x["state"] == "locked" for x in builds), site + " sells the permit below the locked photos", data)
    if site == "motelroom":
        hidden = [x for x in builds if x["id"] == "donna.motel-cellar"]
        report(bool(hidden) and hidden[0]["state"] == "mystery" and hidden[0]["name"] == "???" and not hidden[0]["price"] and not hidden[0]["status"],
               "the undiscovered cellar hangs as a mystery", hidden)
        report("cellar" not in json.dumps(hidden[0]).lower().replace("donna.motel-cellar", "") if hidden else False, "the mystery photo gives nothing away", hidden)
        b.js("s1.call('plan.select', 'donna.motel-cellar')")
        report(b.state().get("mode") == "menu", "the mystery photo opens nothing", b.state().get("mode"))
    b.shot("1-start")
    b.close()

    b.diag("buy rights", "buy", "rights")
    time.sleep(2)
    b.diag("marked walls|clear", "packdoorway")
    b.open()
    time.sleep(1.5)
    data = b.state()
    now = states(data)
    report(now.get(first) == "open", site + " the first build can be ordered after the first payment", now)
    b.shot("2-paid")
    b.js("select('%s')" % first)
    time.sleep(1)
    page = b.state()
    report(page.get("mode") == "plan" and bool(page.get("back")) and page.get("card", {}).get("id") == first, site + " a photo opens its page with a way back", page.get("mode"))
    b.shot("3-detail")
    # Furniture on the red walls refuses the plain order; the crew's move takes it off them.
    if "accepted" not in b.diag("buy construction", "buy", "construction", first):
        b.diag("buy movers", "buy", "movers", first)
    time.sleep(2.5)
    report(b.state().get("card", {}).get("state") == "building", site + " the order puts the build under construction", b.state().get("notice"))
    b.shot("4-ordered")
    b.js("select('')")
    time.sleep(1.5)
    data = b.state()
    now = states(data)
    report(len(now) == count, site + " the list stays complete during the work", now)
    others = [x for x in data.get("builds") or [] if x["id"] != first and x["state"] != "mystery"]
    report(all(x["state"] == "locked" and x["status"] for x in others), site + " the other builds wait for the one under construction", others)
    b.shot("5-building")
    b.close()

    b.diag("phase|complete", "phase", "complete", first)
    time.sleep(3)
    b.open()
    card = next((x for x in b.state().get("builds") or [] if x["id"] == first), {})
    report(card.get("state") == "done" and card.get("seen") == "building", site + " the finished build arrives as a change to play", card)
    time.sleep(2.5)
    report(b.js("document.querySelectorAll('.stamp').length") == 1 and b.js("document.querySelectorAll('.stamp.off').length") == 0,
           site + " the stamp has landed", b.js("document.querySelectorAll('.stamp').length"))
    b.shot("6-stamped")
    b.close()
    b.open()
    card = next((x for x in b.state().get("builds") or [] if x["id"] == first), {})
    report(card.get("seen") == "done", site + " the stamp plays only once", card)
    b.close()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--sites", nargs="+", default=list(SITES), choices=list(SITES))
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    s1(a.slot, "run", "changecash", "100000")
    for site in a.sites:
        check(a.slot, site, a.out)
    print("\n===== %s" % ("PASS" if not FAILS else "%d FAIL: %s" % (len(FAILS), ", ".join(FAILS))), flush=True)
    return 1 if FAILS else 0


if __name__ == "__main__":
    sys.exit(main())
