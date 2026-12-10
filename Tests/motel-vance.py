"""
Mr. Vance in the finished motel cellar (Secret D): he is placed in his corner and kneels, stands when the player comes
near, his talk moves the cellar's story (talked, then told), his trade opens the morning after, his three wares mix,
his corner stands with its cursed looks, and the cellar scare fires once per player. Talks go through the game's own
interaction and dialogue choices, like a player; posture and scare through teleports. Prints PASS/FAIL per check and
saves the review shots.

    python _wt-Based-secretd/Tests/motel-vance.py --slot mptest --shots _drafts/based-motelroom/vance-r1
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
CELLAR = "donna.motel-cellar"
VANCE = "baseddiag %s secret vance" % SITE
SPOT = (-72.55, -2.4, 85.86)


class Run:
    def __init__(self, slot, shots):
        self.g = Game(slot)
        self.shots = shots
        self.failed = 0
        self.german = None  # set by choose(): whether the game showed the German choice labels

    def check(self, name, ok, detail=""):
        print("%s %s%s" % ("PASS" if ok else "FAIL", name, "" if ok else " | " + str(detail)[-400:].replace("\n", " ")), flush=True)
        if not ok:
            self.failed += 1
        return ok

    def lines(self, command, until, wait_ms=30000):
        path = self.g.log_path()
        start = os.path.getsize(path) if path else 0
        answer = self.g.run(command, until=until, max_wait_ms=wait_ms)
        text = "\n".join(l["text"] for l in (answer.get("result") or {}).get("lines", []))
        if path:
            with open(path, "rb") as f:
                f.seek(start)
                text += "\n" + f.read().decode("utf-8", "replace")
        return text

    def mark(self):
        path = self.g.log_path()
        return path, (os.path.getsize(path) if path else 0)

    def since(self, mark):
        path, start = mark
        if not path:
            return ""
        with open(path, "rb") as f:
            f.seek(start)
            return f.read().decode("utf-8", "replace")

    def wait_line(self, mark, pattern, timeout=20):
        end = time.time() + timeout
        while time.time() < end:
            m = re.search(pattern, self.since(mark))
            if m:
                return m.group(0)
            time.sleep(.5)
        return None

    def vance(self):
        return self.lines(VANCE, r"vance corner:|Exception")

    def wait_vance(self, pattern, timeout=40):
        end, text = time.time() + timeout, ""
        while time.time() < end:
            text = self.vance()
            if re.search(pattern, text):
                return True, text
            time.sleep(2)
        return False, text

    def tp(self, x, y, z):
        self.g.world("teleport", {"x": x, "y": y, "z": z}, 8000)
        time.sleep(1.2)

    def story(self, step):
        return self.lines("baseddiag %s secret story %s %d" % (SITE, CELLAR, step), r"baseddiag: secret donna|Exception")

    # ---- dialogue through the game's own UI ----

    def dialog(self):
        res = self.g.call("ui_find", {"query": "Dialogue"}, timeout_ms=8000).get("result") or {}
        return [e for e in (res.get("elements") or []) if "Dialogue" in (e.get("path") or "")]

    def choices(self):
        return [e.get("label") or "" for e in self.dialog() if "DialogueChoice" in (e.get("path") or "")]

    def talk(self):
        # The dialogue canvas closes with a fade; until then interaction counts as blocked.
        last, start = None, time.time()
        for attempt in range(12):
            r = self.g.call("interact", {"query": "Based_VanceTalk"}, timeout_ms=8000) or {}
            if r.get("ok"):
                if attempt:
                    print("      talk took %d attempts over %.1f s" % (attempt + 1, time.time() - start), flush=True)
                time.sleep(1.2)
                return True, (r.get("result") or {}).get("target")
            last = r.get("error")
            if (last or {}).get("code") != "BUSY":
                break
            time.sleep(1)
        if (last or {}).get("code") == "BUSY":
            print("      still blocked after %.1f s; dialogue elements: %s; %s" % (time.time() - start, [(e.get("path") or "")[-60:] for e in self.dialog()][:5],
                                                                             (re.findall(r"talking=\w+, open ui=\[[^\]]*\]", self.vance()) or ["no ui line"])[-1]), flush=True)
        return False, last

    # The test slot may run the game in German; Based then shows its German texts (UI/Text.cs).
    GERMAN = {"Who are you?": "Wer bist du?", "What do you want?": "Was willst du?", "And if I pay?": "Und wenn ich zahle?",
              "Donna got her rent.": "Donna hat ihre Miete."}

    def choose(self, label, timeout=12):
        labels = {label, self.GERMAN.get(label, label)}
        end = time.time() + timeout
        while time.time() < end:
            found = self.choices()
            # The game numbers its choices ("[1] Who are you?").
            match = next((f for f in found if re.sub(r"^\[\d+\]\s*", "", f) in labels), None)
            if match is not None:
                if self.GERMAN.get(label, label) != label:
                    self.german = re.sub(r"^\[\d+\]\s*", "", match) == self.GERMAN[label]
                self.g.call("ui_click", {"query": match}, timeout_ms=8000)
                time.sleep(1.0)
                return True, found
            self.g.call("dialogue_continue", {}, timeout_ms=5000)
            time.sleep(.7)
        return False, self.choices()

    def finish(self):
        # A line without choices shows only "Continue", which the UI search does not list; his own diag says whether the
        # talk still runs. A long line types out before a continue closes it.
        text = ""
        for _ in range(15):
            text = self.vance()
            if "talking=False" in text:
                return
            self.g.call("dialogue_continue", {}, timeout_ms=5000)
            time.sleep(.8)
        print("      dialogue still open after the talk: %s" % (re.findall(r"talking=\w+, open ui=\[[^\]]*\]", text) or ["no ui line"])[-1], flush=True)

    def shot(self, name, eye=None, target=None, settle=20):
        if not self.shots:
            return
        os.makedirs(self.shots, exist_ok=True)
        if eye:
            s1 = os.path.join(ROOT, "Workspace", "tools", "bridge", "s1.py")
            p = subprocess.run([sys.executable, s1, "--slot", self.g.slot, "cam", "shot", "--eye", *map(str, eye), "--target", *map(str, target),
                                "--hud", "hide", "--sight", "off", "--settle", str(settle)], capture_output=True, text=True, encoding="utf-8", errors="replace")
            # cam shot prints a JSON object; its "path" names the saved image.
            found = [json.loads('"%s"' % m) for m in re.findall(r'"path"\s*:\s*"((?:[^"\\]|\\.)+\.png)"', p.stdout)]
            path, detail = (found[-1] if found else ""), (p.stdout + p.stderr)
            subprocess.run([sys.executable, s1, "--slot", self.g.slot, "cam", "release"], capture_output=True, text=True)
        else:
            path = self.g.shot() or ""
            detail = path
        if path and os.path.isfile(path):
            shutil.copyfile(path, os.path.join(self.shots, name + ".png"))
            print("shot %s" % name, flush=True)
        else:
            print("shot %s FAILED: %s" % (name, str(detail)[-200:]), flush=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--slot", required=True)
    parser.add_argument("--shots", default="")
    args = parser.parse_args()
    run = Run(args.slot, os.path.abspath(args.shots) if args.shots else "")

    text = run.lines("baseddiag %s phase cellar:complete" % SITE, "construction moved to|Exception|not")
    run.check("enter cellar:complete", "construction moved to" in text or "already" in text, text)
    run.lines("time 2100", "time|Exception")

    ok, text = run.wait_vance(r"shown=True, placed=True")
    run.check("Vance placed and shown in his corner", ok, text)

    def at_spot(text):
        m = re.search(r"Mr\. Vance: at \((-?[\d.]+), (-?[\d.]+), (-?[\d.]+)\)", text)
        at = tuple(float(v) for v in m.groups()) if m else None
        return at, at is not None and abs(at[0] - SPOT[0]) < .6 and abs(at[2] - SPOT[2]) < .6 and abs(at[1] - SPOT[1]) < .3

    # He must still be there after several of the host's drift checks (every 3 s).
    time.sleep(10)
    text = run.vance()
    at, ok = at_spot(text)
    run.check("Vance stays at his spot", ok, str(at))
    m = re.search(r"Mr\. Vance's schedule switched off \(active action [^)]*\)", run.since((run.g.log_path(), 0)) if run.g.log_path() else "")
    print("info %s" % (m.group(0) if m else "no schedule switch-off logged"), flush=True)
    run.check("head lamp and flies", "lamp=True, flies=9" in text, text)
    run.check("supplier root", "supplier=True" in text, text)
    m = re.search(r"vance corner: built=True, active=True, props=(\d+), models=(\d+), cursed=(\d+)/(\d+), polaroidRender=(\w+)", text)
    run.check("corner built", m is not None and int(m.group(1)) > 20, text)
    run.check("corner props are models", m is not None and int(m.group(2)) > 20, text)
    run.check("corner cursed looks", m is not None and m.group(3) == m.group(4), text)
    run.check("newest polaroid shows the room", m is not None and m.group(5) == "ok", text)
    run.check("dug cellar walls with the tally", re.search(r"cellar liner: built, (\d+)/\1 panels, tally ok", text) is not None, text)
    facing = re.findall(r"Motel cellar liner: tally faces [^\r\n]*", run.since((run.mark()[0], 0)))
    run.check("the tally faces the room (Unity culls its back)", bool(facing) and "towards the room" in facing[-1], facing[-1] if facing else "no facing line")
    model = re.search(r"vance model: on: (\d+) meshes \(([^)]*)\)[^\r\n]*clips ([^\r\n]*?), skeleton residual ([\d.]+) m", text)
    run.check("Vance wears his own model", model is not None and "vance_body" in model.group(2), text)
    run.check("his clips loaded", model is not None and "kneel_scratch" in model.group(3) and "stand_up" in model.group(3), text)
    run.check("his model fits the skeleton", model is not None and float(model.group(4)) < .05, model.group(0) if model else text)
    run.check("the model wears the head lamp", "(the model's lamp)" in run.since((run.g.log_path(), 0)), "no model lamp line")

    text = run.lines("baseddiag %s secret wares" % SITE, r"vance wares|Exception")
    # The command's lines come back from the bridge and from the log, so each ware shows up twice.
    mixing = {m.group(1) for m in re.finditer(r"(based_\w+) \([^)]*\): retextured [1-9]\d*/\d+ material slots[^;]*?, (?:own|vanilla) icon, mixes", text)}
    run.check("three wares mix", len(mixing) == 3, text)
    run.check("wall sweat pours its own colour", re.search(r"based_wallsweat \([^)]*\): [^;]*liquid tinted on [1-9]", text) is not None, text)
    icons = {m.group(1) for m in re.finditer(r"(based_\w+) \([^)]*\): [^;]*own icon", text)}
    run.check("three wares have their own icon", len(icons) == 3, text)

    # Posture: kneeling far off, standing within four metres.
    run.tp(-70.6, -1.4, 77.0)
    ok, text = run.wait_vance(r"standing=False", 10)
    run.check("kneels while nobody is near", ok, text)
    # His posture takes the camera for the player's eye: the kneeling shot stays beyond his four metres.
    run.shot("vance-kneel", (-70.0, -1.2, 82.2), (-72.55, -1.9, 85.86))
    run.check("cellar ambient turned down with the camera inside", "Motel cellar: ambient light at the cellar's 12%" in run.since((run.g.log_path(), 0)), "no ambient line")
    mark = run.mark()
    run.tp(-71.6, -1.4, 84.2)
    ok, text = run.wait_vance(r"standing=True", 10)
    run.check("stands when the player is near", ok, text)
    run.check("his stand-up clip plays", bool(run.wait_line(mark, r"Mr\. Vance's model: StandUp", 5)), run.since(mark)[-300:])
    timed = run.wait_line(mark, r"Vance bone cracks: \d+ timed for StandUp at [^\r\n]*", 5)
    played = run.wait_line(mark, r"Vance bone cracks: (\d+) played during StandUp", 8)
    run.check("his bones crack while he stands up", bool(played) and int(re.search(r"(\d+) played", played).group(1)) >= 2, [timed, played])
    time.sleep(1.5)
    # He turns his head, then his body towards the camera; the shot waits for both.
    run.shot("vance-stand-face", (-72.3, -0.9, 84.9), (-72.55, -1.0, 85.86), settle=150)
    run.shot("vance-stand-player")

    # Story: talked, paid (as the paid permit sets it), told.
    run.story(0)
    mark = run.mark()
    ok, target = run.talk()
    if run.check("talk to Vance", ok, target):
        for label in ("Who are you?", "What do you want?", "And if I pay?"):
            chosen, seen = run.choose(label)
            run.check("choice '%s'" % label, chosen, seen)
        run.finish()
    line = run.wait_line(mark, r"Story of [^\r\n]*donna\.motel-cellar moved to step 1[^\r\n]*", 15)
    run.check("talk moves the story to step 1", bool(line), run.since(mark)[-300:])
    run.story(2)
    mark = run.mark()
    ok, target = run.talk()
    if run.check("talk to Vance after the payment", ok, target):
        chosen, seen = run.choose("Donna got her rent.")
        run.check("choice 'Donna got her rent.'", chosen, seen)
        run.finish()
    line = run.wait_line(mark, r"Story of [^\r\n]*donna\.motel-cellar moved to step 3[^\r\n]*", 15)
    run.check("telling him moves the story to step 3", bool(line), run.since(mark)[-300:])

    # The talk turns his whole body to the player; once the player walks off he kneels and faces the wall again.
    m = re.search(r"off wall (\d+) deg", run.vance())
    print("info after the talks his body points %s deg off the wall" % (m.group(1) if m else "?"), flush=True)
    # A talk started from the console does not turn him like a player's talk does; turn him by hand while he stands.
    mark = run.mark()
    if not m or int(m.group(1)) < 15:
        print("info %s" % run.lines(VANCE + " turn 120", r"Mr\. Vance turned[^\r\n]*|not there|not a number|Exception").strip()[-120:], flush=True)
    run.tp(-70.6, -1.4, 77.0)
    ok, text = run.wait_vance(r"standing=False, off wall (?:[0-9]|1[0-4]) deg", 12)
    run.check("kneels facing the wall again after the talk", ok, re.findall(r"standing=\w+, off wall \d+ deg", text)[-1:] or text)
    turned = re.search(r"Mr\. Vance turns back to the wall from \d+ deg \([^)]*\)", run.since(mark))
    run.check("turns back to the wall", bool(turned), run.since(mark)[-300:])
    down = re.search(r"Vance bone cracks: (\d+) played during KneelDown", run.since(mark))
    run.check("his bones crack while he kneels down", bool(down) and int(down.group(1)) >= 2, down.group(0) if down else run.since(mark)[-300:])
    run.shot("vance-kneel-after-talk", (-70.0, -1.2, 82.2), (-72.55, -1.9, 85.86))

    mark = run.mark()
    run.lines("baseddiag advance", r"one sleep cycle requested|Sleep skipped|Exception", 60000)
    line = run.wait_line(mark, r"Mr\. Vance's trade opened[^\r\n]*he texted[^\r\n]*", 30)
    run.check("trade opens the morning after", bool(line), run.since(mark)[-300:])
    ok, text = run.wait_vance(r"contact unlocked=True", 20)
    run.check("Vance is an unlocked supplier", ok, text)

    # The scare: once at the foot of the lower flight, not a second time.
    run.lines("baseddiag %s secret scare reset" % SITE, r"cellar scare:|Exception")
    run.tp(-70.6, -1.4, 77.0)
    mark = run.mark()
    run.tp(-73.45, -1.4, 79.0)
    line = run.wait_line(mark, r"Cellar scare played for [^\r\n]*", 8)
    run.check("scare at the foot of the stair", bool(line) and "apparition True, shake True, sound True" in line, line or run.since(mark)[-300:])
    face = re.search(r"Cellar scare: his face at ([\d.]+) m in front of the camera \(own model\)", run.since(mark))
    run.check("scare shows his own face close up", face is not None and float(face.group(1)) < .6, run.since(mark)[-300:])
    recorded = run.wait_line(mark, r"One-time event of [^\r\n]*recorded for [^\r\n]*", 10)
    run.check("host records the scare", bool(recorded), run.since(mark)[-300:])
    gone = run.wait_line(mark, r"Cellar scare: apparition gone after ([\d.]+) s", 6)
    held = float(re.search(r"([\d.]+) s", gone).group(1)) if gone else 0.0
    run.check("he stays in view 1.0 to 1.2 s", 1.0 <= held <= 1.25, gone or run.since(mark)[-300:])
    sting = re.search(r"Cellar scare: sound cellar_scare played \(([\d.]+) s\)", run.since(mark))
    run.check("the chosen scare sound plays", sting is not None and 1.0 <= float(sting.group(1)) <= 1.2, sting.group(0) if sting else "no sound line")
    run.tp(-70.6, -1.4, 77.0)
    mark = run.mark()
    run.tp(-73.45, -1.4, 79.0)
    time.sleep(3)
    run.check("no second scare", "Cellar scare played" not in run.since(mark), run.since(mark)[-300:])

    # Review shots of the corner and a held apparition.
    run.tp(-70.6, -1.4, 77.0)
    run.shot("corner-overview", (-69.0, -0.9, 82.4), (-71.6, -2.0, 85.8))
    run.shot("corner-tv-shelf", (-70.4, -1.4, 84.6), (-70.4, -1.6, 86.31))
    run.shot("corner-mattress-polaroids", (-71.6, -1.2, 84.6), (-73.88, -1.5, 84.8))
    run.shot("corner-rats", (-71.4, -1.7, 84.9), (-71.4, -2.4, 85.75))
    run.shot("corner-wall", (-72.0, -1.0, 83.4), (-72.4, -1.2, 86.31))
    run.shot("cellar-room-west", (-68.8, -1.0, 83.6), (-73.88, -1.5, 83.6))
    run.shot("cellar-annex-south", (-70.8, -1.0, 80.2), (-70.8, -1.7, 75.95))
    run.shot("vance-close", (-72.55, -1.1, 85.1), (-72.55, -1.7, 85.86))
    # Close-ups: the polaroids in the corner's own light, and his head lamp.
    run.shot("polaroids-close", (-72.7, -1.3, 84.75), (-73.88, -1.45, 84.8))
    run.shot("headlamp-close", (-71.8, -1.25, 85.96), (-72.55, -1.3, 85.96))
    run.check("head lamp glass dimmed", re.search(r"Mr\. Vance's model: head lamp glass glow [^\r\n]* dimmed to 30%", run.since((run.g.log_path(), 0))) is not None, "no glass line")
    run.tp(-73.0, -1.4, 80.0)
    s1 = os.path.join(ROOT, "Workspace", "tools", "bridge", "s1.py")
    p = subprocess.run([sys.executable, s1, "--slot", run.g.slot, "where"], capture_output=True, text=True, encoding="utf-8", errors="replace")
    print("      player before the held scare: %s" % " ".join(p.stdout.split())[:300], flush=True)
    run.lines("baseddiag %s secret scare now 8" % SITE, r"Cellar scare played|Exception")
    time.sleep(.8)
    run.shot("scare-held")
    # The wares carry the names of the language the talk ran in (German labels in choose() mean a German game).
    registered = re.findall(r"Mr\. Vance's wares registered: [^\r\n]*", run.since((run.g.log_path(), 0)))
    names = sorted(re.findall(r"based_\w+ '([^']*)'", registered[-1])) if registered else []
    expected = sorted(["Wandschweiß", "Löffelstaub", "Kellerkonfekt"] if run.german else ["Wall Sweat", "Spoon Dust", "Cave Candy"])
    run.check("wares named in the game's language (%s)" % ("German" if run.german else "English"), names == expected,
              registered[-1] if registered else "no registration line")
    print("info ware names: " + ", ".join(names), flush=True)
    print("motel-vance: %d failed" % run.failed, flush=True)
    return 1 if run.failed else 0


if __name__ == "__main__":
    sys.exit(main())
