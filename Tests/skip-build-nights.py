"""
In-game check of the SkipBuildNights preference.

With the preference off, a construction order costs its own price and starts a build. With it on, one order at the
Storage Unit pays for all four builds and finishes them at once. The preference is switched by writing the slot's
MelonPreferences.cfg while the game runs, and is set back to false at the end.

Needs a Debug build of Based in a running test slot with a save that owns neither build yet.

    python tests/skip-build-nights.py --slot mptest5 --cfg <slot>/UserData/MelonPreferences.cfg
"""
import argparse
import re
import subprocess
import sys
import time

S1 = r"F:\Projects\Mods\Schedule1\Workspace\tools\bridge\s1.py"
failed = 0


def s1(slot, *args):
    r = subprocess.run([sys.executable, S1, "--slot", slot, *args], capture_output=True, text=True, encoding="utf-8", errors="replace")
    return (r.stdout or "") + (r.stderr or "")


def run(slot, until, command, wait=15000):
    return s1(slot, "run", "--until", until, "--max-wait", str(wait), command)


def check(name, ok, detail):
    global failed
    failed += 0 if ok else 1
    print("%s %s: %s" % ("PASS" if ok else "FAIL", name, detail))


def cash(slot):
    out = run(slot, r"baseddiag cash", "baseddiag cash")
    found = re.findall(r"baseddiag cash (\d+(?:\.\d+)?)", out)
    if not found:
        raise SystemExit("FAIL no cash line: " + out[-500:])
    return float(found[-1])


def set_pref(path, on):
    text = open(path, encoding="utf-8-sig").read()
    line = "SkipBuildNights = " + ("true" if on else "false")
    if re.search(r"(?m)^SkipBuildNights\s*=", text):
        text = re.sub(r"(?m)^SkipBuildNights\s*=.*$", line, text)
    elif "[Based]" in text:
        text = text.replace("[Based]", "[Based]\n" + line, 1)
    else:
        text = text.rstrip() + "\n\n[Based]\n" + line + "\n"
    open(path, "w", encoding="utf-8").write(text)
    time.sleep(3)


def sites(slot, site):
    out = run(slot, r"baseddiag sites: \d+ " + re.escape(site), "baseddiag sites")
    return next((l for l in out.splitlines() if "baseddiag sites:" in l and " " + site + " " in l), out[-500:])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--cfg", required=True)
    a = ap.parse_args()
    set_pref(a.cfg, False)
    try:
        run(a.slot, "bungalow|owned", "setowned bungalow", 8000)
        run(a.slot, "storageunit|owned", "setowned storageunit", 8000)
        run(a.slot, "changecash|rror", "changecash 100000", 8000)
        time.sleep(3)

        run(a.slot, "Purchase|buy rights", "baseddiag site=bungalow buy rights")
        time.sleep(3)
        before = cash(a.slot)
        run(a.slot, "Purchase|buy construction", "baseddiag site=bungalow buy construction ray.bungalow-carport")
        time.sleep(3)
        paid = before - cash(a.slot)
        line = sites(a.slot, "ray.bungalow")
        check("off: the order costs its own price", paid == 1500, "paid %s" % paid)
        check("off: the build takes its nights", "ray.bungalow-carport=Constructing (0/2)" in line, line.strip()[-300:])

        set_pref(a.cfg, True)
        run(a.slot, "Purchase|buy rights", "baseddiag site=storageunit buy rights")
        time.sleep(3)
        before = cash(a.slot)
        out = run(a.slot, "Builds finished by their order|buy construction for .*: (?!accepted)", "baseddiag site=storageunit buy construction ray.storageunit-loft", 30000)
        time.sleep(5)
        paid = before - cash(a.slot)
        line = sites(a.slot, "ray.storageunit")
        check("on: the order pays for all four builds", paid == 11500, "paid %s" % paid)
        check("on: the order logs what it finished", "Builds finished by their order" in out, out.strip()[-300:])
        for upgrade, nights in (("loft", 3), ("east", 2), ("south", 2), ("bay", 1)):
            want = "ray.storageunit-%s=Complete (%d/%d)" % (upgrade, nights, nights)
            check("on: " + upgrade + " is finished", want in line, want)
    finally:
        set_pref(a.cfg, False)
    print("%d check(s) failed." % failed)
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
