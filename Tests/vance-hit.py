"""Based#227: Mr. Vance is hit in the finished cellar. He stays in his corner, takes no damage, does not call the police or
flee, answers with one short line, and can still be talked to. Before the fix the game walked him away (Flee, Call
Police, Cowering) while the host warped him back every three seconds.

Hits go through the game's own NPC.SendImpact (baseddiag hit), the talk through the interaction bridge, like a player.
Prints PASS/FAIL per check.

    python -I Tests/vance-hit.py --slot mptest5 [--shots <dir>]
"""
import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "Workspace", "tools", "bridge"))
from s1 import Game  # noqa: E402

SITE = "site=motelroom"
SPOT = (-72.55, -2.4, 85.86)
failed = 0


def check(name, ok, detail=""):
    global failed
    print("%s %s%s" % ("PASS" if ok else "FAIL", name, "" if ok else " | " + str(detail)[-400:].replace("\n", " ")), flush=True)
    if not ok:
        failed += 1
    return ok


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--shots", default="")
    args = parser.parse_args()
    g = Game(args.slot)
    log = g.log_path()

    def lines(command, until, wait_ms=15000):
        answer = g.run(command, until=until, max_wait_ms=wait_ms)
        return "\n".join(l["text"] for l in (answer.get("result") or {}).get("lines", []))

    def since(mark):
        with open(log, "rb") as f:
            f.seek(mark)
            return f.read().decode("utf-8", "replace")

    def state():
        text = lines("baseddiag npcstate vance", "npcstate")
        found = re.findall(r"npcstate based_motel_vance; (.*)", text)
        return found[-1] if found else text[-300:]

    lines("baseddiag %s phase cellar:complete" % SITE, "construction moved to|already|not", 30000)
    lines("time 2100", "time")
    placed, text = False, ""
    for _ in range(20):
        text = lines("baseddiag %s secret vance" % SITE, "Mr. Vance: |Exception")
        if "shown=True, placed=True" in text:
            placed = True
            break
        time.sleep(2)
    check("Vance placed and shown in his corner", placed, text)
    lines("baseddiag heal vance", "heal")
    full = open(log, "rb").read().decode("utf-8", "replace")
    check("hit handling applied when he attached", "Mr. Vance keeps still when he is hit or threatened" in full)

    # The cellar floor is at y -2.4; the bridge's teleport takes the player's own height.
    g.world("teleport", {"x": -71.6, "y": -1.4, "z": 84.2}, 8000)
    time.sleep(2)
    mark = os.path.getsize(log)
    for kind in ("punch", "punch", "punch", "heavy", "lethal", "punch"):
        lines("baseddiag hit vance " + kind, "baseddiag: hit")
        time.sleep(.5)
        if kind == "heavy" and args.shots:
            os.makedirs(args.shots, exist_ok=True)
            s1 = os.path.join(ROOT, "Workspace", "tools", "bridge", "s1.py")
            p = subprocess.run([sys.executable, s1, "--slot", args.slot, "cam", "shot", "--eye", "-71.0", "-0.9", "83.0", "--target", "-72.55", "-1.4", "85.9",
                                "--hud", "hide", "--sight", "off", "--settle", "4"], capture_output=True, text=True, encoding="utf-8", errors="replace")
            found = re.findall(r'"path"\s*:\s*"((?:[^"\\]|\\.)+\.png)"', p.stdout)
            path = json.loads('"%s"' % found[-1]) if found else ""
            subprocess.run([sys.executable, s1, "--slot", args.slot, "cam", "release"], capture_output=True, text=True)
            if path and os.path.isfile(path):
                shutil.copyfile(path, os.path.join(args.shots, "vance-after-hit.png"))
                print("shot vance-after-hit", flush=True)
            else:
                print("shot vance-after-hit FAILED: " + (p.stdout + p.stderr)[-200:], flush=True)

    worst, behaviours, last = 0.0, set(), ""
    for _ in range(8):
        time.sleep(2)
        last = state()
        at = re.search(r"at \((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\)", last)
        if at:
            x, y, z = (float(v) for v in at.groups())
            worst = max(worst, ((x - SPOT[0]) ** 2 + (z - SPOT[2]) ** 2) ** .5)
        b = re.search(r"active behaviour=([^,]+)", last)
        if b:
            behaviours.add(b.group(1))
    text = since(mark)
    check("stays in his corner after six hits", worst < 1.2, "furthest %.1f m from the corner" % worst)
    check("host never had to put him back", "drifted" not in text, re.findall(r"[^\n]*drifted[^\n]*", text)[:2])
    bad = behaviours & {"Flee", "Call Police", "Cowering", "Combat", "Ragdoll", "Unconscious"}
    check("no flight, police call, cowering or fight", not bad, "behaviours seen: %s" % sorted(behaviours))
    check("takes no damage and stays up", "health=100" in last and "conscious=True" in last and "ragdolled=False" in last, last)
    said = re.findall(r"Mr\. Vance was hit \(\w+, damage [\d.]+\) and answered '([^']+)'", text)
    check("answers a hit with a short line", len(said) >= 2, "lines: %s" % said)

    g.world("teleport", {"x": -71.6, "y": -1.4, "z": 84.2}, 8000)
    time.sleep(2)
    talked, err = False, None
    for attempt in range(12):
        r = g.call("interact", {"query": "Based_VanceTalk"}, timeout_ms=8000) or {}
        if r.get("ok"):
            talked = True
            break
        err = r.get("error")
        if (err or {}).get("code") != "BUSY":
            break
        time.sleep(1)
    check("can still be talked to", talked, err)
    for _ in range(15):
        text = lines("baseddiag %s secret vance" % SITE, "Mr. Vance: |Exception")
        if "talking=False" in text:
            break
        g.call("dialogue_continue", {}, timeout_ms=5000)
        time.sleep(.8)

    print("===== %d FAIL" % failed, flush=True)
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
