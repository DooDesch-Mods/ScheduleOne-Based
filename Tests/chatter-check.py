"""
In-game check of the staff chatter: bubbles appear for a watched employee, one speaker per area, replies come from a
colleague, the player budget holds, walking speakers keep their pace, and a client renders the line in its own language.

Needs a Debug build of Based (`baseddiag chatter`, `baseddiag idle`) and a running test slot with a save that has
employees, for example template `mrmonkey-dock`:

    pwsh -File Workspace/tools/session/session.ps1 -Slot mptest3 -Build _wt-Based-<topic> -Template mrmonkey-dock -NoApp
    python Based/tests/chatter-check.py [--slot mptest3] [--client mptest4 --client-lang de] [--minutes 3]
"""
import argparse
import math
import os
import re
import sys
import time


def _bridge():
    folder = os.path.dirname(os.path.abspath(__file__))
    for _ in range(6):
        candidate = os.path.join(folder, "Workspace", "tools", "bridge")
        if os.path.isfile(os.path.join(candidate, "s1.py")):
            return candidate
        folder = os.path.dirname(folder)
    raise SystemExit("[chatter] Workspace/tools/bridge/s1.py not found above " + os.path.dirname(os.path.abspath(__file__)))


sys.path.insert(0, _bridge())
from s1 import Game  # noqa: E402

SAID = re.compile(r"Chatter: (?P<name>\S+) at (?P<base>\S+) says (?P<key>\S+) \((?P<trigger>[^,]+), depth (?P<depth>\d)(?P<walking>, walking)?, (?P<peers>\d+) peers\): (?P<text>.*)$")
ROW = re.compile(r"(?P<name>[^|:]+): (?P<state>[^,]+), doing (?P<doing>\S+)(?P<rest>.*?), holds (?P<holds>\S+), pos \((?P<x>[-\d.]+), (?P<y>[-\d.]+), (?P<z>[-\d.]+)\)")


def _texts(answer):
    lines = (answer.get("result") or {}).get("lines", []) if isinstance(answer, dict) else []
    return [l.get("text", "") if isinstance(l, dict) else str(l) for l in lines]


class Run:
    def __init__(self, slot):
        for stream in (sys.stdout, sys.stderr):
            stream.reconfigure(encoding="utf-8", errors="replace")
        self.g = Game(slot)
        self.results = []

    def check(self, name, ok, detail=""):
        verdict = "PASS" if ok else "FAIL"
        self.results.append((name, verdict, detail))
        print("%s  %s%s" % (verdict, name, ("  - " + detail) if detail else ""), flush=True)

    def run(self, command, game=None):
        return " ".join(_texts((game or self.g).run(command)))

    def positions(self):
        found = {}
        for match in ROW.finditer(self.run("baseddiag idle status")):
            found[match.group("name").strip()] = (float(match.group("x")), float(match.group("z")))
        return found

    def said(self, game=None, lines=4000):
        found = []
        for line in (game or self.g).log(grep="Chatter: ", lines=lines):
            text = line.get("text", "") if isinstance(line, dict) else str(line)
            match = SAID.search(text)
            if match:
                found.append(match.groupdict())
        return found


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", default="mptest3")
    parser.add_argument("--client", help="client slot of a co-op duo")
    parser.add_argument("--client-lang", default="de", help="language the client shows")
    parser.add_argument("--minutes", type=float, default=3.0, help="how long chatter runs fast")
    parser.add_argument("--watch-seconds", type=int, default=110, help="how long the player keeps watching the crew (0 skips)")
    args = parser.parse_args()
    r = Run(args.slot)

    status = r.run("baseddiag chatter status")
    lines = re.search(r"lines (\d+)", status)
    r.check("line packs loaded (>= 1000 lines)", lines is not None and int(lines.group(1)) >= 1000, status[:160])
    r.check("at least one base with staff", re.search(r"staff [1-9]", status) is not None, status[:200])

    names = list(r.positions().keys())
    r.check("employees listed", len(names) > 0, ", ".join(names))
    if names:
        facts = r.run("baseddiag chatter facts " + names[0])
        r.check("facts read without error", "facts " in facts and "name=" in facts, facts[:240])

    # Natural path first, while the player budget is untouched: stand 3.5 m in front of a waiting employee and look at
    # it; a line must come within 25 s (enter, look or stare), without any debug shortcut.
    rows = {m.group("name").strip(): m for m in ROW.finditer(r.run("baseddiag idle status"))}
    target = next((n for n, m in rows.items() if m.group("state") == "waiting"), None)
    if target:
        m = rows[target]
        x, y, z = float(m.group("x")), float(m.group("y")), float(m.group("z"))
        px, pz = x - 3.5, z
        yaw = math.degrees(math.atan2(x - px, z - pz))
        # Start clean: look away from the crew so a watch that began at spawn ends first (grace 3 s).
        r.g.world("teleport", {"x": px - 25, "y": y + 0.1, "z": pz, "yaw": yaw + 180}, 8000)
        time.sleep(6)
        count = len(r.said())
        watch_start = count
        r.g.world("teleport", {"x": px, "y": y + 0.1, "z": pz, "yaw": yaw}, 8000)
        first = None
        end = time.time() + 25
        while time.time() < end and first is None:
            time.sleep(1)
            new = r.said()[count:]
            first = new[0] if new else None
        reasons = [(l.get("text", str(l)) if isinstance(l, dict) else str(l)) for l in r.g.log(grep="Chatter: no line", lines=200)][-3:]
        r.check("looking at a waiting employee brings a line within 25 s", first is not None,
                ("%s says %s (%s)" % (first["name"], first["key"], first["trigger"])) if first else "; ".join(reasons))
    else:
        r.check("looking at a waiting employee brings a line within 25 s", False, "no waiting employee found")

    # The boss is watching: keep looking at the waiting crew and expect the ladder step by step, then look away and
    # expect the relief. Each step is a line with its trigger; reactions show up as "Reaction:" log lines.
    if target and args.watch_seconds > 0:
        # The ladder starts with the look above, so its steps count from there.
        count = watch_start
        watch_log = len(r.g.log(grep="Chatter: ", lines=4000))
        shots = {}
        end = time.time() + args.watch_seconds
        while time.time() < end:
            time.sleep(2)
            for line in r.said()[count:]:
                step = line["trigger"]
                if step.startswith("watch.") and step not in shots:
                    shots[step] = r.g.shot() if step in ("watch.notice", "watch.show", "watch.group") else ""
                    print("info  %s: %s says %s: %s" % (step, line["name"], line["key"], line["text"]), flush=True)
        steps = [l["trigger"] for l in r.said()[count:]]
        texts = [(l.get("text", str(l)) if isinstance(l, dict) else str(l)) for l in r.g.log(grep="", lines=6000)]
        r.check("watching starts the ladder", any("starts watching the crew" in t for t in texts))
        expected = ["watch.notice", "watch.address", "watch.group", "watch.busy", "watch.show"]
        if args.watch_seconds >= 100:
            expected.append("watch.joke")
        for step in expected:
            r.check("watch step %s spoken" % step, step in steps, shots.get(step) or "")
        watch_lines = [l for l in r.said()[count:] if l["trigger"].startswith("watch.")]
        r.check("a watching player gets a line at least every 30 s",
                len(watch_lines) >= int(args.watch_seconds // 30), "%d watch lines in %d s" % (len(watch_lines), args.watch_seconds))
        r.check("crew turns to the boss on notice", any("Reaction:" in t and "looks at" in t for t in texts))
        r.check("crew looks busy (idle props end)", any("looks busy until" in t for t in texts))
        r.check("a bragger dances on show", any("Reaction:" in t and "dances" in t for t in texts), shots.get("watch.show") or "")
        # Look away: turn the camera 180 degrees and walk back 25 m.
        r.g.world("teleport", {"x": px - 25, "y": y + 0.1, "z": pz, "yaw": yaw + 180}, 8000)
        time.sleep(10)
        texts = [(l.get("text", str(l)) if isinstance(l, dict) else str(l)) for l in r.g.log(grep="Chatter: ", lines=400)]
        relief = [l for l in r.said()[count:] if l["trigger"] == "watch.relief"]
        r.check("looking away ends the watch", any("stops watching the crew" in t for t in texts))
        r.check("looking away brings relief", len(relief) > 0, relief[0]["text"] if relief else "")
        time.sleep(5)

    # Frame time with both features on and with both off.
    def frames(seconds=15):
        answer = r.g.world("frame_stats", {"seconds": seconds}, seconds * 1000 + 5000)
        return answer.get("result", answer) if isinstance(answer, dict) else answer

    r.run("baseddiag perf reset")
    on = frames()
    print("info  based cost with features on: %s" % r.run("baseddiag perf"), flush=True)
    r.run("baseddiag chatter setting off")
    r.run("baseddiag idle off")
    off = frames()
    r.run("baseddiag idle on")
    r.run("baseddiag chatter setting normal")
    print("info  frames on:  %s" % on)
    print("info  frames off: %s" % off)

    before = len(r.said())
    if names:
        forced = r.run("baseddiag chatter say %s based.smalltalk.1" % names[0])
        r.check("a forced line is said", "says" in forced, forced)

    # Two phases of the same length: chatter off, then fast chatter without the watch condition. The distance the staff
    # walks is their work pace; chatter is cosmetic, so both phases should be alike.
    def walked(seconds):
        last, total, end = {}, 0.0, time.time() + seconds
        while time.time() < end:
            for name, pos in r.positions().items():
                if name in last:
                    total += math.dist(last[name], pos)
                last[name] = pos
            time.sleep(0.5)
        return total

    # Staff walk in waves (shift start, deliveries), so the phases alternate in short blocks after a warm-up.
    block = args.minutes * 15
    r.run("baseddiag chatter setting off")
    walked(30)
    quiet = busy = 0.0
    # Off, on, on, off: work runs out over the run, so this order cancels the trend between the phases.
    for phase in ("off", "on", "on", "off"):
        if phase == "off":
            r.run("baseddiag chatter setting off")
            quiet += walked(block)
        else:
            r.run("baseddiag chatter setting chatty")
            r.run("baseddiag chatter fast")
            r.run("baseddiag chatter watch off")
            busy += walked(block)
            r.run("baseddiag chatter watch on")
            r.run("baseddiag chatter normal")
    r.run("baseddiag chatter setting normal")
    ratio = busy / quiet if quiet > 1 else float("nan")
    r.check("staff walks as far with chatter as without (0.7-1.3)", quiet > 1 and 0.7 <= ratio <= 1.3,
            "off %.0f m, on %.0f m, ratio %.2f" % (quiet, busy, ratio))

    spoken = r.said()[before:]
    r.check("lines spoken while fast (>= 5)", len(spoken) >= 5, "%d lines" % len(spoken))
    replies = [s for s in spoken if s["depth"] != "0"]
    r.check("replies come from a colleague", all(s["name"] for s in replies) and len(replies) > 0, "%d replies" % len(replies))
    # Speaker and responder face each other: every reply has a "Reaction: <responder> looks at <speaker>" before it.
    names = set(r.positions().keys())
    looks = [(l.get("text", str(l)) if isinstance(l, dict) else str(l)) for l in r.g.log(grep="Reaction: ", lines=4000)]
    turned = [t for t in looks if " looks at " in t and t.split(" looks at ")[1].split(" for ")[0] in names]
    shot = r.g.shot() if turned else ""
    r.check("speakers in a chain turn to each other", len(turned) >= len(replies) > 0,
            "%d looks at colleagues for %d replies %s" % (len(turned), len(replies), shot))
    if args.client:
        client_looks = [(l.get("text", str(l)) if isinstance(l, dict) else str(l)) for l in Game(args.client).log(grep="Reaction: ", lines=4000)]
        r.check("client applies the head turns", any(" look " in t and "here for" in t for t in client_looks),
                "%d reactions on the client" % len(client_looks))
    walking = [s for s in spoken if s["walking"]]
    r.check("walking speakers spoke (light work)", len(walking) > 0, "%d walking lines" % len(walking))

    # A walking speaker starts no reply chain: the next line after it at the same base is not a reply.
    chained = 0
    for i, s in enumerate(spoken[:-1]):
        nxt = spoken[i + 1]
        if s["walking"] and nxt["base"] == s["base"] and nxt["depth"] != "0":
            chained += 1
    r.check("walking speakers start no replies", chained == 0, "%d chains" % chained)

    # Budget with normal gaps and the watch condition back on: no new bubble within 60 s of standing still.
    r.run("baseddiag chatter normal")
    count = len(r.said())
    time.sleep(60)
    extra = r.said()[count:]
    natural = [s for s in extra if s["depth"] == "0"]
    r.check("normal pace: at most 1 new line per minute", len(natural) <= 1, "%d lines" % len(natural))

    if args.client:
        c = Game(args.client)
        lang_ok = False
        shown = []
        for line in c.log(grep="Chatter: ", lines=4000):
            text = line.get("text", "") if isinstance(line, dict) else str(line)
            if " says " not in text or "[" not in text:
                continue
            shown.append(text)
            if "[" + args.client_lang + "]" in text:
                lang_ok = True
        r.check("client shows bubbles", len(shown) > 0, "%d shown" % len(shown))
        r.check("client renders in " + args.client_lang, lang_ok, shown[-1][:200] if shown else "")

    # Spoken lines (" says ") can contain the word "error"; only the mod's own failure lines count.
    errors = [l for l in r.g.log(grep="Chatter", lines=4000) if (" says " not in str(l)) and ("rror" in str(l) or "failed" in str(l))]
    r.check("no chatter errors in the log", not errors, str(errors[:3]))

    failed = sum(1 for _, v, _ in r.results if v == "FAIL")
    print("===== %d PASS, %d FAIL" % (len(r.results) - failed, failed))
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
