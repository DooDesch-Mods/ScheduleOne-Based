"""In-game check of the first look at finished builds (Runtime/FirstLook.cs): PASS or FAIL per check.

    python Tests/first-look.py --slot mptestN [--builds annex loft ...] [--no-night] [--client mptestM]

Needs a Debug build of Based and a save 5 the test may build in.
  <build> waits     finished and not seen: every lamp of the room is dark
  <build> shows     a player walks in: every lamp goes on (rooms), the last blow falls (the others)
  <build> once      walking in again changes nothing
  night             the Sweatshop's last night leaves the room waiting, and a room finished without one stays lit
  <build> co-op     with --client: the joined player sees the room wait, walks in first, and both see it lit
Pictures go to Tests/out/look-<build>-dark|lit.png.
"""
import argparse
import os
import re
import shutil
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
S1 = os.path.join(os.path.dirname(os.path.dirname(HERE)), "Workspace", "tools", "bridge", "s1.py")
OUT = os.path.join(HERE, "out")
# name: site, upgrade, where the player stands, what he looks at, number of lamps
BUILDS = {
    "wing": ("sweatshop", "ming.restaurant-wing", (-59.0, 0.0, 143.0), (-55.0, 1.0, 142.0), 2),
    "storey": ("bungalow", "ray.bungalow-storey", (-175.0, -0.4, 120.5), (-172.0, 1.2, 115.0), 3),
    "sunroom": ("bungalow", "ray.bungalow-sunroom", (-177.5, -3.4, 120.0), (-181.0, -2.0, 113.0), 2),
    "annex": ("motelroom", "donna.motel-annex", (-69.0, 1.0, 80.0), (-72.0, 2.6, 77.0), 2),
    "backroom": ("motelroom", "donna.motel-backroom", (-75.2, 1.0, 83.0), (-79.5, 2.4, 85.0), 2),
    "loft": ("storageunit", "ray.storageunit-loft", (-7.6, 3.3, 105.2), (-5.0, 5.2, 112.0), 3),
    "east": ("storageunit", "ray.storageunit-east", (0.0, 3.3, 104.8), (0.8, 5.2, 112.0), 3),
    "south": ("storageunit", "ray.storageunit-south", (2.4, 3.3, 100.6), (0.6, 5.2, 95.0), 2),
    "carport": ("bungalow", "ray.bungalow-carport", (-160.0, -3.6, 113.0), (-165.3, -2.4, 107.6), 0),
    "deck": ("bungalow", "ray.bungalow-deck", (-185.5, -3.4, 113.0), (-191.0, -3.3, 113.0), 0),
    "ming-dock": ("sweatshop", "ming.loading-dock", (-58.0, -3.4, 154.5), (-58.0, -3.3, 148.5), 0),
    "motel-dock": ("motelroom", "donna.motel-dock", (-57.0, 0.6, 79.5), (-60.3, 1.0, 84.1), 0),
    "bay": ("storageunit", "ray.storageunit-bay", (-4.5, 0.5, 96.5), (-4.0, 0.8, 101.5), 0),
    "greenhouse": ("barn", "ray.barn-greenhouse", (195.5, 0.4, -23.0), (186.0, 2.2, -23.5), 3),
    "cellar": ("barn", "ray.barn-cellar", (189.5, -2.9, -9.0), (197.0, -1.4, -15.0), 8),
    "lean-to": ("barn", "ray.barn-lean-to", (184.5, 0.2, -1.9), (195.0, 1.8, -1.9), 6),
    "barn-dock": ("barn", "ray.barn-dock", (177.5, 0.1, -8.5), (181.0, 0.2, -3.5), 0),
}
AWAY = (-30.0, 1.5, 100.0)
FAILED = []


def s1(slot, *words, timeout=180):
    done = subprocess.run([sys.executable, S1, "--slot", slot] + [str(w) for w in words], capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=timeout)
    return done.stdout + done.stderr


def run(slot, *words, until=None):
    return s1(slot, "run", *((["--until", until]) if until else []), *words)


def report(ok, label, detail=""):
    print("%s  %s%s" % ("PASS" if ok else "FAIL", label, "  - " + detail.strip()[-260:] if detail else ""), flush=True)
    if not ok:
        FAILED.append(label)


def state(slot, upgrade):
    out = run(slot, "baseddiag", "firstlook", until="firstlook showing")
    hit = re.search(re.escape(upgrade) + r"=(\d)(?: \((\d+) of (\d+) lamps on\))?", out)
    return (int(hit.group(1)), int(hit.group(2) or -1), int(hit.group(3) or 0)) if hit else (-1, -1, 0)


def shot(slot, name):
    out = s1(slot, "shot")
    path = next((w for w in re.findall(r"[A-Za-z]:[^\r\n]*?\.png", out)), None)
    if path and time.time() - os.path.getmtime(path) < 30:
        os.makedirs(OUT, exist_ok=True)
        shutil.copy(path, os.path.join(OUT, "look-%s.png" % name))
    else:
        print("INFO  no fresh picture for %s: %s" % (name, out.strip()[-200:]))


def walk_in(slot, site, stand, at):
    s1(slot, "tp", *stand)
    run(slot, "baseddiag", "site=" + site, "aim", *map(str, at))


def check(slot, name):
    site, upgrade, stand, at, lamps = BUILDS[name]
    run(slot, "setowned", site)
    run(slot, "baseddiag", "site=" + site, "phase", "complete", upgrade, until="baseddiag")
    time.sleep(4)
    s1(slot, "tp", *AWAY)
    run(slot, "baseddiag", "firstlook", upgrade, until="firstlook showing")
    time.sleep(3)
    fact, on, count = state(slot, upgrade)
    report(fact == 1 and (lamps == 0 or on == 0 and count == lamps), name + " waits", "fact %d, %d of %d lamps on" % (fact, on, count))
    if lamps:
        s1(slot, "cam", "set", "--eye", stand[0], stand[1] + 1.5, stand[2], "--target", *at, "--sight", "off")
        time.sleep(1)
        shot(slot, name + "-dark")
        s1(slot, "cam", "release")
    run(slot, "baseddiag", "site=" + site, "aim", *map(str, at))
    walk_in(slot, site, stand, at)
    shot(slot, name + "-moment")
    time.sleep(2)
    fact, on, count = state(slot, upgrade)
    for _ in range(5):
        if fact == 2:
            break
        time.sleep(1)
        fact, on, count = state(slot, upgrade)
    log = s1(slot, "log", "--grep", "First look", "-n", "300")
    report(fact == 2 and (lamps > 0 or "the last blow on " + upgrade in log), name + " shows", "fact %d" % fact)
    time.sleep(4)
    if lamps:
        s1(slot, "cam", "set", "--eye", stand[0], stand[1] + 1.5, stand[2], "--target", *at, "--sight", "off")
        time.sleep(1)
    shot(slot, name + "-lit")
    if lamps:
        s1(slot, "cam", "release")
    if lamps:
        lit = re.findall(r"mxlight near '(?:.*/)?Copies/[^']*/(?:Spot )?Light' \w+ at [^:]*: active True, enabled (\w+)", run(slot, "mxlight", *map(str, middle(name)), "4.5", until="point/spot lights"))
        report(len(lit) > 0 and lit.count("True") >= min(lamps, len(lit)) and "False" not in lit, name + " stays lit", "enabled: " + " ".join(lit))
    s1(slot, "tp", *AWAY)
    time.sleep(1)
    walk_in(slot, site, stand, at)
    time.sleep(2)
    report(state(slot, upgrade)[0] == 2, name + " once")


def coop(host, client, name):
    """The joined player gets the first look; the host stands elsewhere."""
    site, upgrade, stand, at, lamps = BUILDS[name]
    run(host, "setowned", site)
    run(host, "baseddiag", "site=" + site, "phase", "complete", upgrade, until="baseddiag")
    time.sleep(6)
    for slot in (host, client):
        s1(slot, "tp", *AWAY)
    run(host, "baseddiag", "firstlook", upgrade, until="firstlook showing")
    time.sleep(5)
    for slot, who in ((host, "host"), (client, "joined player")):
        fact, on, count = state(slot, upgrade)
        report(fact == 1 and on <= 0 and count == lamps, "%s co-op: waits for the %s" % (name, who), "fact %d, %d of %d lamps on" % (fact, on, count))
    walk_in(client, site, stand, at)
    time.sleep(12)
    shot(client, name + "-coop-lit")
    for slot, who in ((host, "host"), (client, "joined player")):
        fact, on, count = state(slot, upgrade)
        report(fact == 2, "%s co-op: the %s has seen it" % (name, who), "fact %d" % fact)
        log = [l for l in s1(slot, "log", "--grep", "First look", "-n", "300").splitlines() if upgrade in l and ("go on" in l or "the last blow" in l)]
        report(bool(log), "%s co-op: the moment plays for the %s" % (name, who), log[-1] if log else "")


def middle(name):
    return {"wing": (-57, 2, 140.6), "storey": (-173, 1.5, 115.5), "sunroom": (-179.7, -1.5, 115.4), "annex": (-71, 3, 78.3), "backroom": (-77.5, 3, 84.2),
            "loft": (-5.5, 5.9, 108.8), "east": (0.6, 5.9, 108.8), "south": (1.1, 5.9, 97.7),
            "greenhouse": (190.2, 3.8, -23.5), "cellar": (191.9, -0.5, -12.2), "lean-to": (191.9, 2.8, -1.9)}[name]


def night(slot):
    """The Sweatshop's real last night: the sleep path leaves the wing waiting."""
    run(slot, "baseddiag", "site=sweatshop", "phase", "roof", until="baseddiag")
    time.sleep(4)
    s1(slot, "tp", *AWAY)
    # Furniture on a marked wall holds the night.
    run(slot, "baseddiag", "site=sweatshop", "packdoorway", until="marked walls|clear")
    run(slot, "baseddiag", "site=sweatshop", "advance", until="started with")
    time.sleep(2)
    fact, on, count = state(slot, "ming.restaurant-wing")
    report(fact == 1 and on == 0 and count == 2, "night leaves the wing waiting and dark", "fact %d, %d of %d lamps on" % (fact, on, count))


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--slot", required=True)
    ap.add_argument("--builds", nargs="+", choices=list(BUILDS), default=list(BUILDS))
    ap.add_argument("--no-night", action="store_true")
    ap.add_argument("--client", help="a joined second slot: only the co-op check runs")
    args = ap.parse_args()
    s1(args.slot, "time", "1200")
    for name in args.builds:
        if args.client:
            coop(args.slot, args.client, name)
        else:
            check(args.slot, name)
    if not args.no_night and not args.client:
        night(args.slot)
    errors = [l for l in s1(args.slot, "log", "--grep", "First look", "-n", "400").splitlines() if "First look" in l and ("WARN" in l.upper() or "ERROR" in l.upper())]
    report(not errors, "no first-look warnings", " | ".join(errors))
    print("===== %s" % ("FAIL: " + ", ".join(FAILED) if FAILED else "PASS"))
    return 1 if FAILED else 0


if __name__ == "__main__":
    sys.exit(main())
