"""
In-game check of the copied light switches and lamps of the motel annex and back room, at 22:00:

  <site>-found          the site's copied switch stands spawned inside the site, and every copied ceiling lamp of the
                        site is there (annex: 'Round Ceiling Light' and 'Round Ceiling Light (1)', back room: 'Round
                        Ceiling Light')
  <site>-switch-off     switching off: every lamp light of the site reports enabled False, the switch reports off, and
                        no other light within 14 m of the motel changed its enabled state
  <site>-switch-on      switching on: the same lamps report enabled True, the switch reports on, the others unchanged
  <site>-reload-off     (N4) switch off, save, return to the menu, load the save again: the lamps are still off and the
                        switch reports off
  <site>-reload-on      switch on, save, reload: the lamps are still on and the switch reports on
  template-<site>-<lamp>  a copied light's range and intensity are at least those of the vanilla light it was copied from
                        (read from `mxlight`, which prints range to 0.1 and intensity to 0.01)

Needs Debug builds of MapExpansions (`mxswitch`, `mxlight`) and Based in a running test slot whose save owns the motel
room with the annex and the back room both in their `complete` stage:

    python _wt-Based-motelroom/Tests/motel-lights.py --slot mptest [--save 5] [--sites annex,backroom] [--time 2200]

Prints one `PASS <name>: <detail>` or `FAIL <name>: <detail>` line per check, `INFO` lines for context, and exits 0 only
when every check passed. The save is written and loaded twice.
"""
import argparse
import os
import re
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
BRIDGE = os.path.join(ROOT, "Workspace", "tools", "bridge")
sys.path.insert(0, BRIDGE)
from s1 import BridgeDown, Game  # noqa: E402

# Inner faces of the two rooms as Content/MotelRoom/MotelAnnex.cs and MotelBackRoom.cs give them: (west, south, east,
# north) in world x and z. The annex's north face is the wallpaper in front of the old end cap.
SITES = {
    "annex": {
        "bounds": (-73.89, 75.94, -67.893, 80.94),
        "lamps": ["Round Ceiling Light", "Round Ceiling Light (1)"],
        "stand": (-70.9, 1.72, 78.3),
    },
    "backroom": {
        "bounds": (-80.74, 81.66, -74.24, 86.66),
        "lamps": ["Round Ceiling Light"],
        "stand": (-77.5, 1.72, 84.2),
    },
}
# Lights are read inside this sphere around the motel's west end; it holds both rooms, the walkway bars and the room's
# own lamps the copies were made from.
CENTRE = (-74.5, 2.0, 81.5)
RADIUS = 14.0
# A copied ceiling lamp sits inside its room; a copied switch on the wall face can lie just outside the inner bounds.
LAMP_MARGIN = .5
SWITCH_MARGIN = .8
# The zone of every motel copy, for naming a copied light's site in the template rows.
ZONE_MARGIN = 3.0

LIGHT = re.compile(r"mxlight near '(?P<path>.*)' (?P<type>\w+) at \(\s*(?P<x>-?[\d.]+),\s*(?P<y>-?[\d.]+),\s*(?P<z>-?[\d.]+)\s*\): "
                   r"active (?P<active>\w+), enabled (?P<enabled>\w+), intensity (?P<intensity>-?[\d.]+), range (?P<range>-?[\d.]+)")
LIGHT_TOTAL = re.compile(r"mxlight near: (\d+) point/spot lights")
SWITCH = re.compile(r"mxswitch '(?P<path>.*)' at \(\s*(?P<x>-?[\d.]+),\s*(?P<y>-?[\d.]+),\s*(?P<z>-?[\d.]+)\s*\): "
                    r"active (?P<active>\w+), spawned (?P<spawned>\w+), on (?P<on>\w+), lamps (?P<lamps>-?\d+), lit (?P<lit>\d+)")
LAMP_NAME = re.compile(r"Copies/(Round Ceiling Light(?: \(\d+\))?)(?:/|$)")


class Fault(RuntimeError):
    """A step of the check could not run; the caller reports it as a FAIL of the check it belonged to."""


results = []


def check(name, ok, detail=""):
    results.append((name, ok))
    print("%s %s: %s" % ("PASS" if ok else "FAIL", name, str(detail)[:600]), flush=True)
    return ok


def info(text):
    print("INFO %s" % text, flush=True)


def inside(x, z, bounds, margin):
    west, south, east, north = bounds
    return west - margin <= x <= east + margin and south - margin <= z <= north + margin


class Lab:
    def __init__(self, slot, save):
        for stream in (sys.stdout, sys.stderr):
            stream.reconfigure(encoding="utf-8", errors="replace")
        self.g = Game(slot)
        self.save = save

    # ---- the game --------------------------------------------------------------------------------

    def console(self, command, until, max_wait_ms=10000):
        """Runs a console command and returns the log lines it wrote; raises when the closing line never came."""
        path = self.g.log_path()
        start = os.path.getsize(path) if path and os.path.isfile(path) else None
        answer = self.g.run(command, until=until, max_wait_ms=max_wait_ms)
        if not answer.get("ok"):
            raise Fault("console '%s' failed: %s" % (command, answer.get("error")))
        result = answer.get("result") or {}
        if result.get("untilMatched") is False:
            raise Fault("console '%s': no line matching /%s/ within %d ms (is this a Debug build of MapExpansions?)" % (command, until, max_wait_ms))
        # The bridge caps the lines it returns; the log holds all of them.
        if start is not None:
            with open(path, "rb") as f:
                f.seek(start)
                tail = f.read().decode("utf-8", "replace").splitlines()
            if any(re.search(until, l) for l in tail):
                return tail
        return [str(l.get("text", "")) for l in result.get("lines") or [] if isinstance(l, dict)]

    def world(self, command, args):
        answer = self.g.world(command, args)
        if not answer.get("ok"):
            raise Fault("%s %s failed: %s" % (command, args, answer.get("error")))
        return answer.get("result") or {}

    def set_time(self, hhmm):
        self.world("set_time", {"time": hhmm})

    def stand(self, site):
        x, y, z = SITES[site]["stand"]
        self.world("teleport", {"x": x, "y": y, "z": z})
        time.sleep(1.0)

    # ---- lights and switches ---------------------------------------------------------------------

    def lights(self):
        """Every point and spot light within RADIUS of the motel, as dicts with path, position, enabled, range, intensity."""
        until = r"mxlight near: \d+ point/spot lights"
        lines = self.console("mxlight %.1f %.1f %.1f %.0f" % (*CENTRE, RADIUS), until, max_wait_ms=15000)
        found = []
        for line in lines:
            m = LIGHT.search(line)
            if m:
                found.append({"path": m.group("path"), "x": float(m.group("x")), "y": float(m.group("y")), "z": float(m.group("z")),
                              "active": m.group("active") == "True", "enabled": m.group("enabled") == "True",
                              "range": float(m.group("range")), "intensity": float(m.group("intensity"))})
        total = next((int(LIGHT_TOTAL.search(l).group(1)) for l in lines if LIGHT_TOTAL.search(l)), None)
        if total is None or total != len(found):
            raise Fault("mxlight listed %d of %s lights; the bridge output may be capped" % (len(found), total))
        return found

    def switches(self, x, y, z, radius):
        lines = self.console("mxswitch %.2f %.2f %.2f %.1f" % (x, y, z, radius), r"mxswitch \d+ switches within")
        found = []
        for line in lines:
            m = SWITCH.search(line)
            if m:
                found.append({"path": m.group("path"), "x": float(m.group("x")), "y": float(m.group("y")), "z": float(m.group("z")),
                              "active": m.group("active") == "True", "spawned": m.group("spawned") == "True", "on": m.group("on") == "True",
                              "lamps": int(m.group("lamps"))})
        return found

    def find_switch(self, site):
        """The spawned copied switch inside the site, or raises with every candidate seen."""
        found = self.switches(CENTRE[0], 1.5, CENTRE[2], 30.0)
        bounds = SITES[site]["bounds"]
        here = [s for s in found if s["active"] and s["spawned"] and inside(s["x"], s["z"], bounds, SWITCH_MARGIN)]
        if len(here) != 1:
            seen = ["%s at (%.1f, %.1f, %.1f) active %s spawned %s" % (s["path"][-60:], s["x"], s["y"], s["z"], s["active"], s["spawned"]) for s in found]
            raise Fault("%d spawned switches inside the %s (expected 1); seen: %s" % (len(here), site, seen[:6] or "none within 30 m"))
        return here[0]

    def switch_on(self, sw):
        """The switch's own state, read again at its position."""
        found = [s for s in self.switches(sw["x"], sw["y"], sw["z"], .6) if s["active"] and s["spawned"]]
        if len(found) != 1:
            raise Fault("%d spawned switches at (%.1f, %.1f, %.1f) (expected 1)" % (len(found), sw["x"], sw["y"], sw["z"]))
        return found[0]["on"]

    def click(self, sw, want):
        """Switches the copied switch like a click; a switch already in the wanted state is left alone."""
        action = "on" if want else "off"
        lines = self.console("mxswitch %.2f %.2f %.2f .6 %s" % (sw["x"], sw["y"], sw["z"], action), r"mxswitch \d+ switches within")
        if not any("mxswitch clicked" in l or "is %s already" % action in l for l in lines):
            raise Fault("mxswitch %s at (%.1f, %.1f, %.1f) neither clicked nor found it already %s: %s" % (
                action, sw["x"], sw["y"], sw["z"], action, [l[-120:] for l in lines][-3:]))

    def lamp_lights(self, snap, site):
        s = SITES[site]
        return [l for l in snap if "Copies/" in l["path"] and "Copy Templates" not in l["path"] and LAMP_NAME.search(l["path"])
                and l["active"] and inside(l["x"], l["z"], s["bounds"], LAMP_MARGIN)]

    def settle(self, site, want, timeout=10.0):
        """Reads the lights until every lamp light of the site is in the wanted state or the time is up. The lamps follow
        their switch from a tick of 0.2 s."""
        end = time.time() + timeout
        while True:
            snap = self.lights()
            lamps = self.lamp_lights(snap, site)
            bad = [l for l in lamps if l["enabled"] != want]
            if (lamps and not bad) or time.time() > end:
                return snap, lamps, bad
            time.sleep(.7)

    @staticmethod
    def key(light):
        return (light["path"], round(light["x"], 1), round(light["y"], 1), round(light["z"], 1))

    def changed(self, before, after, skip):
        """Lights outside SKIP whose enabled state or presence differs between two snapshots, as (key, old, new)."""
        skipped = {self.key(l) for l in skip}
        old = {self.key(l): l["enabled"] for l in before if self.key(l) not in skipped}
        new = {self.key(l): l["enabled"] for l in after if self.key(l) not in skipped}
        diff = [(k, old[k], new.get(k)) for k in old if old[k] != new.get(k)]
        diff += [(k, None, new[k]) for k in new if k not in old]
        # An NPC's eye lights ride on its head bones and come and go as the NPC walks through the read sphere; they
        # follow no switch.
        walkers = [d for d in diff if "mixamorig" in d[0][0]]
        if walkers:
            info("%d light change(s) on walking NPCs left out: %s" % (len(walkers), [d[0][0][-45:] for d in walkers[:3]]))
        return [d for d in diff if d not in walkers]

    @staticmethod
    def sorted_out(moved, lamps, sw, want):
        """Splits the lights that changed besides the site's ceiling lamps into those the switch itself drives and the
        rest. The switch reports how many lamps it controls (`lamps N`); copied lights (path under Copies/, such as the
        walkway bar) that went to the wanted state complete that count, anything else is a light that must not follow."""
        followers = [m for m in moved if "Copies/" in m[0][0] and "Copy Templates" not in m[0][0] and m[2] == want]
        others = [m for m in moved if m not in followers]
        if followers and len(lamps) + len(followers) != sw["lamps"]:
            # The count does not add up, so these are not known to belong to the switch.
            others, followers = moved, []
        return followers, others

    # ---- save and reload -------------------------------------------------------------------------

    def reload(self):
        saved = self.g.call("save_now", {}, timeout_ms=60000)
        if not saved.get("ok"):
            raise Fault("save_now failed: %s" % (saved.get("error"),))
        time.sleep(3)
        menu = self.g.call("return_to_menu", {}, timeout_ms=60000)
        if not menu.get("ok"):
            raise Fault("return_to_menu failed: %s" % (menu.get("error"),))
        time.sleep(8)
        loaded = False
        for attempt in range(6):
            reply = self.g.call("load_save", {"slot": self.save}, timeout_ms=60000)
            if reply and reply.get("ok") and (reply.get("result") or {}).get("loading"):
                loaded = True
                break
            info("load_save attempt %d not accepted: %s" % (attempt + 1, reply))
            time.sleep(5)
        if not loaded:
            raise Fault("load_save slot %s was not accepted in 6 attempts" % self.save)
        ready, last = self.g.wait_ready(timeout=600, interval=5, say=lambda s: None)
        if not ready:
            raise Fault("the game was not ready 600 s after the load; last log line: %s" % last)

    def wait_switch(self, site, timeout=90.0):
        """After a load the copied switch is spawned a few seconds late; waits for it."""
        end = time.time() + timeout
        last = "no attempt"
        while time.time() < end:
            try:
                return self.find_switch(site)
            except Fault as e:
                last = str(e)
                time.sleep(3)
        raise Fault("the %s switch did not stand after the load in %d s: %s" % (site, timeout, last))


# ---- checks ----------------------------------------------------------------------------------------

def check_found(lab, site):
    sw = lab.find_switch(site)
    snap = lab.lights()
    names = sorted({LAMP_NAME.search(l["path"]).group(1) for l in lab.lamp_lights(snap, site)})
    want = sorted(SITES[site]["lamps"])
    ok = names == want
    check("%s-found" % site, ok, "switch '%s' at (%.1f, %.1f, %.1f) on %s; lamps %s%s" % (
        sw["path"][-50:], sw["x"], sw["y"], sw["z"], sw["on"], names, "" if ok else ", expected %s" % want))
    return sw if ok else None


def check_toggle(lab, site, sw):
    lab.stand(site)
    lab.click(sw, True)
    base, lamps, bad = lab.settle(site, True)
    if bad or not lamps:
        raise Fault("%s lamps are not on at the start: %d lights, %d not enabled" % (site, len(lamps), len(bad)))
    for want in (False, True):
        name = "%s-switch-%s" % (site, "on" if want else "off")
        lab.click(sw, want)
        snap, lamps, bad = lab.settle(site, want)
        state = lab.switch_on(sw)
        followers, others = lab.sorted_out(lab.changed(base, snap, lamps), lamps, sw, want)
        moved = ["%s %s -> %s" % (k[0][-50:], old, new) for k, old, new in others]
        if followers:
            info("%s: %d copied light(s) share the switch (switch reports %d lamps): %s" % (
                site, len(followers), sw["lamps"], [k[0][-40:] for k, _, _ in followers]))
        ok = bool(lamps) and not bad and state == want and not moved
        problems = []
        if not lamps:
            problems.append("no lamp lights found")
        if bad:
            problems.append("lamps still %s: %s" % ("off" if want else "on", [l["path"][-40:] for l in bad]))
        if state != want:
            problems.append("switch reports %s" % ("on" if state else "off"))
        if moved:
            problems.append("other lights changed: %s" % moved[:4])
        check(name, ok, "%d lamp lights %s, switch %s, %d other lights unchanged" % (
            len(lamps), "enabled" if want else "disabled", "on" if state else "off", len(snap) - len(lamps) - len(followers)) if ok else "; ".join(problems))


def check_reload(lab, sites, want):
    word = "on" if want else "off"
    for site, sw in sites.items():
        lab.stand(site)
        lab.click(sw, want)
        snap, lamps, bad = lab.settle(site, want)
        if bad or not lamps:
            raise Fault("%s lamps did not go %s before the save: %d lights, %d wrong" % (site, word, len(lamps), len(bad)))
    lab.reload()
    lab.set_time(lab.hhmm)
    for site in sites:
        name = "%s-reload-%s" % (site, word)
        try:
            sw = lab.wait_switch(site)
            lab.stand(site)
            snap, lamps, bad = lab.settle(site, want, timeout=20.0)
            state = lab.switch_on(sw)
        except Fault as e:
            check(name, False, "after the reload: %s" % e)
            continue
        ok = bool(lamps) and not bad and state == want
        problems = []
        if not lamps:
            problems.append("no lamp lights found")
        if bad:
            problems.append("lamps %s after the reload: %s" % ("off" if want else "on", [l["path"][-40:] for l in bad]))
        if state != want:
            problems.append("switch reports %s, saved %s" % ("on" if state else "off", word))
        check(name, ok, "%d lamp lights %s and the switch %s after save and reload" % (len(lamps), "enabled" if want else "disabled", word) if ok else "; ".join(problems))
        sites[site] = sw


def zone_name(light):
    for site, s in SITES.items():
        if inside(light["x"], light["z"], s["bounds"], ZONE_MARGIN):
            return site
    return "motel"


def check_templates(lab):
    snap = lab.lights()
    copies = [l for l in snap if "Copies/" in l["path"] and "Copy Templates" not in l["path"] and l["active"]
              and any(inside(l["x"], l["z"], s["bounds"], ZONE_MARGIN) for s in SITES.values())]
    vanilla = [l for l in snap if "MapExpansions." not in l["path"] and "Copies/" not in l["path"]]
    if not copies:
        raise Fault("no copied light inside the motel zone among %d lights" % len(snap))
    seen = {}
    for copy in copies:
        key = copy["path"].rsplit("Copies/", 1)[1]
        site = zone_name(copy)
        label = "template-%s-%s" % (site, key.replace(" ", "-").replace("/", "-"))
        seen[label] = seen.get(label, 0) + 1
        if seen[label] > 1:
            label += "-%d" % seen[label]
        sources = [v for v in vanilla if v["path"] == key or v["path"].endswith("/" + key)]
        if not sources:
            check(label, False, "no vanilla light with path ending '%s' within %.0f m, so nothing to compare with" % (key, RADIUS))
            continue
        src = min(sources, key=lambda v: (v["x"] - copy["x"]) ** 2 + (v["z"] - copy["z"]) ** 2)
        if len(sources) > 1:
            # mxlight prints a path tail, not an instance id: with several lights of that name the nearest one is the source.
            info("%s: %d vanilla lights end in '%s'; the nearest, %.1f m away, is compared" % (
                label, len(sources), key, ((src["x"] - copy["x"]) ** 2 + (src["z"] - copy["z"]) ** 2) ** .5))
        narrow = copy["range"] + .06 < src["range"]
        dim = copy["intensity"] + .006 < src["intensity"]
        detail = "copy range %.1f intensity %.2f, vanilla '%s' range %.1f intensity %.2f" % (
            copy["range"], copy["intensity"], src["path"][-45:], src["range"], src["intensity"])
        check(label, not narrow and not dim, detail + ("" if not narrow and not dim else " - " + ", ".join(
            [w for w, bad in (("range below the template", narrow), ("intensity below the template", dim)) if bad])))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default=None)
    ap.add_argument("--save", type=int, default=5, help="save slot the reload loads again")
    ap.add_argument("--sites", default="annex,backroom")
    ap.add_argument("--time", type=int, default=2200, help="time of day HHMM")
    args = ap.parse_args()
    wanted = [s.strip() for s in args.sites.split(",") if s.strip()]
    unknown = [s for s in wanted if s not in SITES]
    if unknown:
        print("FAIL arguments: unknown site %s, known: %s" % (unknown, sorted(SITES)))
        return 1

    lab = Lab(args.slot, args.save)
    lab.hhmm = args.time
    aborted = None
    found = {}
    try:
        lab.set_time(args.time)
        for site in wanted:
            lab.stand(site)
            try:
                sw = check_found(lab, site)
            except Fault as e:
                check("%s-found" % site, False, e)
                sw = None
            if sw:
                found[site] = sw
            else:
                for name in ("switch-off", "switch-on", "reload-off", "reload-on"):
                    check("%s-%s" % (site, name), False, "not run: %s-found failed" % site)
        for site, sw in found.items():
            try:
                check_toggle(lab, site, sw)
            except Fault as e:
                for name in ("switch-off", "switch-on"):
                    if not any(n == "%s-%s" % (site, name) for n, _ in results):
                        check("%s-%s" % (site, name), False, e)
        try:
            check_templates(lab)
        except Fault as e:
            check("template-lamps", False, e)
        if found:
            for want in (False, True):
                try:
                    check_reload(lab, found, want)
                except Fault as e:
                    for site in found:
                        name = "%s-reload-%s" % (site, "on" if want else "off")
                        if not any(n == name for n, _ in results):
                            check(name, False, e)
    except (BridgeDown, TimeoutError) as e:
        aborted = e
        check("game", False, "the game stopped answering, the remaining checks did not run: %s" % e)
    failed = [n for n, ok in results if not ok]
    print("===== %d PASS, %d FAIL%s" % (len(results) - len(failed), len(failed), "" if not aborted else ", aborted"), flush=True)
    return 1 if failed or aborted else 0


if __name__ == "__main__":
    sys.exit(main())
