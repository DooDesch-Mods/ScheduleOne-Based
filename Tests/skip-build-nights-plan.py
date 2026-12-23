"""
In-game check of the SkipBuildNights preference on the plan page, with real clicks, and of saving and loading afterwards.

For the Storage Unit (rights, then construction) and the Barn (permit, then construction) it opens the plan, picks a
build by its photo and presses the buy button twice through the raycast of the game, once for the rights or the permit and once
for the construction. Prints PASS or FAIL per check:
  price     the button names the sum of all open builds, and the cash drops by exactly that after a double click
  finished  every build of the site is complete at once
  loaded    after saving, leaving to the menu and loading the save, the builds are complete, the cash is the same, the
            plan offers nothing to buy, no world state failed and the game saves again
  sleep     one night later nothing has changed

Needs a Debug build of Based in a running slot, a save that owns neither build yet, and in the UserData/MelonPreferences.cfg
of the slot, before the start: [Based] SkipBuildNights = true.

    python Tests/skip-build-nights-plan.py --slot mptest3
"""
import argparse
import importlib.util
import json
import os
import re
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))


def _load(name, file):
    spec = importlib.util.spec_from_file_location(name, os.path.join(_here, file))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


_mid = _load("save_mid_build", "save-mid-build.py")
_reload = _load("vance_reload", "vance-reload.py")
SURFACE, FAILED = _mid.SURFACE, _mid.FAILED + r"|\[ERROR\]"
SITES = {
    "storageunit": ("ray.storageunit", "ray.storageunit-loft", 4, ()),
    "barn": ("ray.barn", "ray.barn-greenhouse", 4, ("greenhouse", "cellar", "dock", "lean-to")),
}


class Run(_mid.Run):
    def stages(self, base):
        """Upgrade id to stage for one site, from the last baseddiag sites answer."""
        for line in reversed(self.cmd("baseddiag sites", wait=1.5)):
            if "baseddiag sites:" in line and " " + base + " " in line:
                return dict(re.findall(r"(" + re.escape(base) + r"[\w-]*)=(\w+)", line))
        return {}

    def open_plan(self, site):
        self.cmd("baseddiag planfree on", wait=0.4)
        self.cmd("baseddiag site=%s plan" % site, wait=2.5)
        end = time.time() + 20
        while not self.plan().get("mode") and time.time() < end:
            time.sleep(1)
        return self.plan()

    def close_plan(self):
        self.cmd("baseddiag planfree off", wait=0.4)
        self.close_dialog()

    def pick(self, build):
        """Clicks the photo of a build in the list."""
        ids = [b["id"] for b in self.plan().get("builds") or []]
        if build not in ids:
            self.note("no photo of %s in the list: %s" % (build, ids))
            return
        self.g.eval(SURFACE, "(() => { document.querySelectorAll(\".build\")[%d].id = \"picked\"; return 1; })()" % ids.index(build))
        time.sleep(0.5)
        self.note("click on the photo of %s: %s" % (build, self.g.click(SURFACE, "#picked")))
        time.sleep(1.5)

    def press_twice(self, selector):
        for _ in range(2):
            self.note("click %s: %s" % (selector, self.g.click(SURFACE, selector)))
        time.sleep(4)


def dollars(text):
    found = re.search(r"\$([\d.,]+)", text or "")
    return int(re.sub(r"[.,]", "", found.group(1))) if found else -1


def order(r, site):
    base, build, count, _ = SITES[site]
    r.cmd("setowned " + site, wait=2)
    # Furniture on a wall that any covered build opens refuses the order, so the walls are cleared first.
    for short in SITES[site][3]:
        r.cmd("baseddiag site=%s blockers clear %s" % (site, short), wait=1)
    r.set_cash(100000)
    time.sleep(1)
    state = r.open_plan(site)
    r.check("the plan page opens", bool(state.get("mode")), state.get("mode"))
    if state.get("permit"):
        price, before = dollars(state["permit"]), r.cash()
        r.press_twice("#permit")
        r.check("a double click pays the permit once", before - r.cash() == price > 0, "button %s, paid %s" % (price, before - r.cash()))
    if r.plan().get("mode") == "menu":
        r.pick(build)
    state = r.plan()
    if state.get("buyKind") == "rights":
        price, before = dollars(state.get("buy")), r.cash()
        r.press_twice("#buy")
        r.check("a double click pays the rights once", before - r.cash() == price > 0, "button %s, paid %s" % (price, before - r.cash()))
        state = r.plan()
        if state.get("mode") == "menu":
            r.pick(build)
            state = r.plan()
    r.shot("skip-%s-order" % site)
    r.note("page: %s" % json.dumps({k: state.get(k) for k in ("mode", "buyKind", "buy", "canBuy", "construction", "duration", "movers", "notice")}))
    r.check("the page offers the order", state.get("canBuy") is True and state.get("buyKind") == "construction", state.get("notice"))
    price, before = dollars(state.get("buy")), r.cash()
    mark = r.mark()
    r.press_twice("#buy")
    line = r.wait_line(mark, "Builds finished by their order at " + re.escape(base), 20)
    paid = before - r.cash()
    r.check("a double click pays the price on the button once", paid == price > 0, "button %s, paid %s" % (price, paid))
    r.check("the order finishes its builds", bool(line), line)
    time.sleep(6)
    r.shot("skip-%s-bought" % site)
    stages = r.stages(base)
    r.check("every build is complete at once", len([s for s in stages.values() if s == "Complete"]) >= count
            and all(s == "Complete" for s in stages.values()), stages)
    r.close_plan()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default=os.environ.get("S1_SLOT"))
    ap.add_argument("--save", type=int, default=5)
    a = ap.parse_args()
    r = Run(a.slot)
    on = r.g.log(grep="Build nights are skipped", lines=1)
    if not r.check("the preference is on", bool(on), on or "set [Based] SkipBuildNights = true before the start"):
        return r.summary()
    start = r.mark()
    r.close_dialog()
    for site in SITES:
        r.prefix = site + ": "
        order(r, site)
    r.prefix = ""
    errors = r.lines(start, FAILED)
    r.check("no error while ordering", not errors, errors[:3])

    before = {site: r.stages(SITES[site][0]) for site in SITES}
    cash = r.cash()
    mark, ready = _reload.reload(r, a.save)
    r.check("saved, left to the menu and loaded again", ready)
    # Leaving to the menu makes the game log errors of its own (weather, vending machines); those are only noted.
    for line in [l for l in r.lines(mark, FAILED) if "[ERROR]" in l]:
        r.note("while leaving or loading: " + line[:200])
    broken = r.lines(mark, _mid.FAILED + r"|\[ERROR\] \[(Based|MapExpansions)\]")
    r.check("loaded: no world state failed", not broken, broken[:3])
    mark = r.mark()
    time.sleep(10)
    r.close_dialog()
    r.check("loaded: the cash is the same", abs(r.cash() - cash) < 0.5, "%s, was %s" % (r.cash(), cash))
    for site in SITES:
        now = r.stages(SITES[site][0])
        r.check("loaded: %s is complete" % site, bool(now) and now == before[site] and set(now.values()) == {"Complete"}, now)
        state = r.open_plan(site)
        if state.get("mode") == "menu":
            open_builds = [b["id"] for b in state.get("builds") or [] if b.get("state") != "done"]
            r.check("loaded: the plan of %s has nothing left to buy" % site, not open_builds and not state.get("permit"), open_builds)
        else:
            r.check("loaded: the plan of %s has nothing left to buy" % site, bool(state.get("mode")) and not state.get("canBuy"), state.get("stage"))
        r.shot("skip-%s-loaded" % site)
        r.close_plan()
    errors = r.lines(mark, FAILED)
    r.check("loaded: no error in the loaded game", not errors, errors[:3])

    r.cmd("baseddiag advance", wait=8)
    r.check("a night later: nothing changed", all(r.stages(SITES[s][0]) == before[s] for s in SITES) and abs(r.cash() - cash) < 0.5, r.cash())
    again, lines = r.save()
    blocked = [l for l in lines if re.search("Save blocked", l)]
    r.check("the loaded game saves again", bool(again and again.get("ok")) and not blocked, blocked or again)
    return r.summary()


if __name__ == "__main__":
    sys.exit(main())
