"""The crew's move: a build ordered with it clears the marked walls, keeps the room closed and puts everything back.

On the host, on template `played` (the Sweatshop walls hold items there):
  order   lists the objects on the Sweatshop's marked walls with a hash of their save data, orders the wing with the
          crew's move (rights first when missing), then checks that every object left the world, that the crew's record
          holds them, that the plan names them, that every closed grid refuses the player and accepts the crew, and that
          the price was the build plus the crew's fee. Writes the objects to STATE.
  held    after a save and a reload: the crew's record and the closed room are still there, the objects still gone.
  finish  sleeps until the wing is finished, then checks that every object stands again with its own GUID, that one
          back on its own spot has the same save data as before, that the record is gone and the room open again.
  bungalow  every Bungalow build has no marked walls, so nothing has to be moved there.
  place     a pot's placement ghost in the finished wing: the game accepts at least one spot.

--link-fail makes every link restore of the finish throw, as the game's screens can; the room still has to open.

Prints PASS/FAIL per check. Needs a Debug build of Based in a running test slot.

usage: crew-move.py --slot mptest3 --state _drafts/based-crewmove/state.json order|held|finish|place|bungalow [--link-fail]
"""
import argparse
import json
import os
import re
import subprocess
import sys
import time

S1 = r"F:\Projects\Mods\Schedule1\Workspace\tools\bridge\s1.py"
MING, WING = "ming.sweatshop", "ming.restaurant-wing"
BUNGALOW_BUILDS = ("ray.bungalow-storey", "ray.bungalow-sunroom", "ray.bungalow-carport", "ray.bungalow-deck")
FEE = 2000
failed = 0


def s1(slot, *args, timeout=240):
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


def items(slot, guids=()):
    text = run(slot, "baseddiag crewitems listed|rror", "baseddiag", "site=" + MING, "crewitems", *guids)
    found = {}
    for m in re.finditer(r"baseddiag crewitem (\S+) present name='([^']*)' pos=(\S+) (.*?) sha=(\w+)", text):
        found[m.group(1)] = {"name": m.group(2), "pos": m.group(3), "spot": m.group(4), "sha": m.group(5)}
    absent = re.findall(r"baseddiag crewitem (\S+) absent", text)
    return found, absent, text


def moves(slot):
    text = run(slot, "crew moves listed|rror", "baseddiag", "moves")
    m = re.search(r"crew move " + re.escape(MING) + r"/(\S+) packed=(\w+) items=(\d+) \[(.*?)\] refs=(\d+) grids=(\d+) walls=(\d+)", text)
    return m, text


def stage(slot):
    text = run(slot, "baseddiag sites: 3", "baseddiag", "sites")
    m = re.search(re.escape(WING) + r" (\w+) \((\d+)/(\d+) nights\)", text)
    return (m.group(1), int(m.group(2)), int(m.group(3))) if m else (None, 0, 0), text


def cash(slot):
    text = run(slot, r"baseddiag cash|rror", "baseddiag", "cash")
    m = re.search(r"baseddiag cash ([\d.]+)", text)
    return float(m.group(1)) if m else None


def lock(slot):
    text = run(slot, "baseddiag crewlock: done|no closed grid|rror", "baseddiag", "crewlock")
    return re.findall(r"crewlock: grid (.*?) \((\S+)\) tiles=(\d+) player-valid=(\d+) crew-valid=(\d+)", text), text


def check_lock(slot, label):
    grids, text = lock(slot)
    report(len(grids) > 0, label + ": the crew closed at least one grid", text[-300:] if not grids else "%d grid(s)" % len(grids))
    for name, _, tiles, player, crew in grids:
        report(int(player) == 0, label + ": grid %s refuses the player" % name, "player-valid=%s of %s" % (player, tiles))
    report(any(int(c) > 0 for *_, c in grids), label + ": the crew still finds free spots in the room",
           "; ".join("%s crew-valid=%s" % (g[0], g[4]) for g in grids))


def order(slot, state_path):
    s1(slot, "time", "1200")
    before, _, text = items(slot)
    if not report(len(before) > 0, "objects stand on the Sweatshop's marked walls", "%d: %s" % (len(before), ", ".join(v["name"] for v in before.values()))):
        print(text[-600:])
        return
    run(slot, "changecash|rror", "changecash", "60000")
    st, _ = stage(slot)
    if st[0] == "RightsMissing":
        text = run(slot, "baseddiag: buy rights|rror", "baseddiag", "site=" + MING, "buy", "rights", WING)
        time.sleep(4)
        st, _ = stage(slot)
    report(st[0] == "RightsOwned", "wing rights owned before the order", str(st))
    cash_before = cash(slot)
    text = run(slot, r"Crew move of " + re.escape(MING) + r"/\S+: \d+ object|baseddiag: buy movers.*?: (?!accepted)|rror", "baseddiag", "site=" + MING, "buy", "movers", WING, wait=90000)
    report("accepted" in text, "order with the crew's move accepted", re.search(r"baseddiag: buy movers[^\r\n]*", text).group(0) if "baseddiag: buy movers" in text else text[-300:])
    deadline = time.time() + 30
    job = None
    while time.time() < deadline:
        job, _ = moves(slot)
        if job:
            break
        time.sleep(2)
    if not report(job is not None, "the crew's record exists"):
        return
    report(job.group(2) == "True" and int(job.group(3)) == len(before), "the record holds every object", "items=%s of %d" % (job.group(3), len(before)))
    st, _ = stage(slot)
    report(st[0] == "Constructing", "the wing is under construction", str(st))
    cash_after = cash(slot)
    if cash_before is not None and cash_after is not None:
        paid = round(cash_before - cash_after)
        report(paid > FEE, "the price includes the crew's fee", "paid %d" % paid)
    _, absent, text = items(slot, list(before))
    report(len(absent) == len(before), "every object left the world", "%d of %d absent" % (len(absent), len(before)))
    blockers = run(slot, "baseddiag: blockers=", "baseddiag", "site=" + MING, "blockers", WING)
    report(bool(re.search(r"blockers=;", blockers)), "the marked walls are clear", blockers[-200:])
    status = run(slot, r"baseddiag: \{|rror", "baseddiag", "site=" + MING, "status")
    report("The crew holds" in status or "Die Crew verwahrt" in status, "the plan names what the crew holds", re.search(r'"notes":\[[^\]]*\]', status).group(0)[:300] if '"notes"' in status else status[-200:])
    report("Keep the red walls clear" not in status and "Halte die roten" not in status, "the plan drops the red-wall rule while the crew holds the room")
    check_lock(slot, "order")
    with open(state_path, "w", encoding="utf-8") as f:
        json.dump({"before": before, "paid": round(cash_before - cash_after) if cash_before and cash_after else None}, f, indent=2)


def held(slot, state_path):
    before = json.load(open(state_path, encoding="utf-8"))["before"]
    job, text = moves(slot)
    report(job is not None and int(job.group(3)) == len(before), "the crew's record survived save and reload", text[-300:] if job is None else "items=" + job.group(3))
    _, absent, _ = items(slot, list(before))
    report(len(absent) == len(before), "the objects are still gone after the reload", "%d of %d absent" % (len(absent), len(before)))
    check_lock(slot, "reload")


def finish(slot, state_path, link_fail=False):
    before = json.load(open(state_path, encoding="utf-8"))["before"]
    if link_fail:
        job, text = moves(slot)
        if not report(job is not None and int(job.group(5)) > 0, "the crew's record holds links to restore",
                      "refs=" + job.group(5) if job else text[-300:]):
            return
        text = run(slot, "crew link restores fail|rror", "baseddiag", "crewlinkfail")
        report("restores fail: True" in text, "link restores are forced to fail")
    for _ in range(8):
        st, _ = stage(slot)
        if st[0] == "Complete":
            break
        run(slot, r"Construction sleep cycle \d+ applied|Sleep skipped|rror", "baseddiag", "advance")
        time.sleep(3)
    st, _ = stage(slot)
    report(st[0] == "Complete", "the wing is finished", str(st))
    deadline = time.time() + 30
    job = True
    while time.time() < deadline:
        job, _ = moves(slot)
        if not job:
            break
        time.sleep(2)
    report(not job, "the crew's record is gone once everything is back")
    after, absent, text = items(slot, list(before))
    report(not absent and len(after) == len(before), "every object stands again with its own GUID", "%d of %d, absent %s" % (len(after), len(before), absent))
    same = 0
    for guid, old in before.items():
        new = after.get(guid)
        if not new:
            continue
        if new["spot"] == old["spot"]:
            ok = new["sha"] == old["sha"]
            same += ok
            report(ok, "%s back on its spot with the same save data" % old["name"], "%s sha %s -> %s" % (old["spot"], old["sha"], new["sha"]))
        else:
            report(False, "%s back on its own spot" % old["name"], "moved from %s to %s" % (old["spot"], new["spot"]))
    grids, _ = lock(slot)
    report(not grids, "the room is open again")


# (name, stand, aim) of spots in the finished wing, over its floor.
WING_SPOTS = [("north", (-57.0, 141.8), (-57.0, 143.3)), ("north-east", (-55.8, 142.2), (-55.0, 143.8)),
              ("east", (-56.6, 139.5), (-55.0, 139.5)), ("south", (-57.2, 138.6), (-57.2, 136.9))]
WING_FLOOR = -0.25


def place(slot):
    run(slot, "baseddiag ghost:|rror", "baseddiag", "ghost", "hush")
    held = run(slot, "ghost: (holding|gave)|Exception", "baseddiag", "ghost", "moisturepreservingpot")
    report("ghost: holding" in held or "ghost: gave" in held, "a pot in hand", "" if "ghost:" in held else held[-300:])
    valid, seen = [], []
    for name, stand, aim in WING_SPOTS:
        s1(slot, "tp", str(stand[0]), str(WING_FLOOR + 1), str(stand[1]))
        s1(slot, "cam", "shot", "--eye", str(stand[0]), str(WING_FLOOR + 1.785), str(stand[1]), "--target", str(aim[0]),
           str(WING_FLOOR), str(aim[1]), "--hud", "show", "--settle", "30", "--sight", "off", "--keep")
        text = run(slot, "ghost: valid|rror", "baseddiag", "ghost", "read")
        line = next((l.strip() for l in text.splitlines() if "ghost: valid" in l), "no ghost line")
        seen.append("%s: %s" % (name, line[line.find("ghost:"):][:200]))
        if "valid True" in line:
            valid.append(name)
    s1(slot, "cam", "release")
    run(slot, "baseddiag ghost:|rror", "baseddiag", "ghost", "drop")
    report(bool(valid), "a pot can stand in the finished wing", ", ".join(valid) if valid else " | ".join(seen))


def client(slot, state_path, when):
    """The joined client's view: 'held' while the crew holds the objects, 'back' after the host's finish."""
    before = json.load(open(state_path, encoding="utf-8"))["before"]
    found, absent, text = items(slot, list(before))
    if when == "held":
        report(len(absent) == len(before), "client: the objects are gone", "%d of %d absent" % (len(absent), len(before)))
        job, text = moves(slot)
        report(job is not None, "client: the crew's record arrived", "" if job else text[-300:])
        check_lock(slot, "client")
    else:
        report(len(found) == len(before), "client: every object stands again", "%d of %d, absent %s" % (len(found), len(before), absent))
        for guid, old in before.items():
            new = found.get(guid)
            if new:
                report(new["pos"] == old["pos"], "client: %s at its old position" % old["name"], "%s -> %s" % (old["pos"], new["pos"]))
        grids, _ = lock(slot)
        report(not grids, "client: the room is open again")


def bungalow(slot):
    for build in BUNGALOW_BUILDS:
        text = run(slot, "baseddiag: blockers=", "baseddiag", "site=ray.bungalow", "blockers", build)
        m = re.search(r"baseddiag: blockers=([^;]*);", text)
        report(m is not None and m.group(1) == "", "%s needs nothing moved" % build, text[-200:] if not m else "blockers='%s'" % m.group(1))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--state", required=True)
    ap.add_argument("phase", choices=["order", "held", "finish", "place", "bungalow", "client-held", "client-back"])
    ap.add_argument("--link-fail", action="store_true")
    a = ap.parse_args()
    os.makedirs(os.path.dirname(os.path.abspath(a.state)), exist_ok=True)
    {"order": lambda: order(a.slot, a.state), "held": lambda: held(a.slot, a.state),
     "finish": lambda: finish(a.slot, a.state, a.link_fail), "place": lambda: place(a.slot),
     "bungalow": lambda: bungalow(a.slot),
     "client-held": lambda: client(a.slot, a.state, "held"),
     "client-back": lambda: client(a.slot, a.state, "back")}[a.phase]()
    print("crew-move %s: %d failed" % (a.phase, failed), flush=True)
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
