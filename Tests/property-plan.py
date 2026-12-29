"""Another mod's expansion through BasedApi.Properties, with the example mod Examples/ManorTerrace.

Run as the -Check of session.ps1 with a Debug build of Based, on template `played` (the player owns Hyland Manor). The
example's DLL goes into the slot's Mods folder by hand, so the three phases can run with and without it:
  build    with it: Ray lists the manor; permit, terrace and pergola up to its first night, a picture of every stage; save.
  without  -KeepSlot -Template none, DLL taken out: the save loads, the pergola pauses, nothing breaks, and it saves.
  back     -KeepSlot -Template none, DLL put back: the terrace stands, the pergola goes on where it was and finishes; then
           saved and loaded once more.
Pictures go to Tests/out/property-plan-*.png; a person looks at them.

usage: property-plan.py build|without|back   (the phase can also come from $env:PROPERTY_PLAN_PHASE)
"""
import importlib.util
import os
import re
import shutil
import subprocess
import sys
import time

_here = os.path.dirname(os.path.abspath(__file__))


def _module(name, file):
    spec = importlib.util.spec_from_file_location(name, os.path.join(_here, file))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


_us = _module("unreadable_save", "unreadable-save.py")
_rpc = _us._rpc
S1 = os.path.join(_rpc._bridge(), "s1.py")
PLAN = "doodesch.manor-terrace"
SITE = "baseddiag site=" + PLAN + " "
EXPAND = r"expand one of my properties|meiner Immobilien ausbauen"
TROUBLE = r"\[ERROR\]|Save blocked|Saving is off|refused|could not be (applied|taken)"
# eye, target, field of view
VIEWS = {"garden": ((154.5, 14.0, -41.0), (159.8, 10.6, -47.5), 60), "porch": ((165.0, 12.6, -45.8), (159.0, 10.7, -47.6), 60),
         "edge": ((160.0, 12.3, -50.4), (159.2, 10.5, -47.6), 70),
         "under": ((153.5, 9.6, -43.0), (158.5, 9.9, -46.0), 60)}


def shots(run, stage, views=("garden", "porch", "edge")):
    # Ray's answer to a purchase stays open and would cover every picture; rain and fog hide the wood.
    run.close_dialog()
    run.cmd("setweather clear", wait=1.0)
    subprocess.run([sys.executable, S1, "--slot", run.slot, "fog", "off"], capture_output=True, timeout=60)
    time.sleep(4)
    for view in views:
        eye, target, fov = VIEWS[view]
        out = subprocess.run([sys.executable, S1, "--slot", run.slot, "cam", "shot", "--eye", *map(str, eye), "--target", *map(str, target),
                              "--settle", "25", "--sight", "off", "--hud", "hide", "--fov", str(fov)],
                             capture_output=True, text=True, timeout=180, encoding="utf-8", errors="replace").stdout
        found = re.search(r"[A-Za-z]:[^\r\n\"]*?\.png", out)
        if not found:
            run.note("no picture of %s/%s: %s" % (stage, view, out[-200:]))
            continue
        os.makedirs(_rpc.OUT, exist_ok=True)
        path = os.path.join(_rpc.OUT, "property-plan-%s-%s.png" % (stage, view))
        shutil.copyfile(found.group(0).replace("\\\\", "\\"), path)
        run.note("picture: " + path)
    subprocess.run([sys.executable, S1, "--slot", run.slot, "cam", "release"], capture_output=True, timeout=60)


def state(run):
    line = next((l for l in run.cmd("baseddiag sites", wait=1.0) if " %s property manor" % PLAN in l), "")
    found = dict((m[0], (m[1], int(m[2]), int(m[3]))) for m in re.findall(re.escape(PLAN) + r"\.([\w-]+)=(\w+) \((\d+)/(\d+)\)", line))
    return found, line


def expect(run, label, build, stage, nights):
    found, line = state(run)
    run.check(label, found.get(build, ("", -1, 0))[:2] == (stage, nights), found or line or "the site is not registered")


def buy(run, kind, build):
    lines = run.cmd(SITE + "buy %s %s.%s" % (kind, PLAN, build), wait=3.0)
    run.check("buy " + build, any(": accepted." in l for l in lines), [l[-200:] for l in lines if "buy" in l or "rror" in l][-3:])


def night(run):
    mark = run.mark()
    run.cmd("baseddiag advance", wait=1.0)
    line = run.wait_line(mark, r"Construction sleep cycle \d+ applied", timeout=30)
    time.sleep(6)
    # The crew works from eight to six.
    run.g.world("set_time", {"time": 1100})
    time.sleep(12)
    return mark, line


def news(run, mark, build, text):
    line = run.wait_line(mark, r"\[Manor.Terrace\] " + build + ": " + text, timeout=15)
    run.check("the mod hears '%s: %s'" % (build, text), bool(line), line or "")


def crew(run, stage, count):
    lines = [l.strip()[:420] for l in run.cmd(SITE + "workers", wait=1.5) if "aseddiag" in l or "worker" in l.lower()]
    for line in lines:
        run.note(line)
    active = next((int(m.group(1)) for m in (re.search(r"active=(\d+)", l) for l in lines) if m), -1)
    # "2 stations, 0 off-stage, 0 vfx, 0 vfx off-stage" is the good answer.
    off = [l for l in lines if re.search(r"\b[1-9]\d* (vfx )?off-stage", l)]
    run.check("%s: %d workers stand at their spots" % (stage, count), active == count and not off, off or "active %d" % active)


def healthy(run, label, mark, allowed=None):
    bad = [l.strip()[-300:] for l in run.lines(mark, TROUBLE) if not (allowed and re.search(allowed, l))]
    ours = [l for l in bad if re.search(r"Based|Manor|MapExpansions|Save blocked", l)]
    run.check(label + ": no error of Based, the example or MapExpansions", not ours, ours[:4])


def save(run, label):
    path = _us.state_file(run)
    before = os.path.getmtime(path) if os.path.isfile(path) else 0
    answer, lines = _us.save(run)
    written = os.path.isfile(path) and os.path.getmtime(path) != before
    run.check(label + ": the game saves", written and not any("Save blocked" in l for l in lines), answer)
    text = _us.read(path).decode("utf-8", "replace") if os.path.isfile(path) else ""
    run.check(label + ": the save holds both builds", PLAN + ".terrace" in text and PLAN + ".pergola" in text, path)


def build(run):
    start = (run.g.log_path(), 0)
    taken = run.lines(start, r"Property plan " + re.escape(PLAN))
    if not run.check("the plan is taken", any(" taken: 2 build(s) at manor" in l for l in taken), taken[-1:] or "no line"):
        return
    run.cmd("setowned manor", wait=2.0)
    run.set_cash(60000)
    run.g.world("set_time", {"time": 1000})
    time.sleep(6)
    run.talk("office")
    run.click(EXPAND)
    listed = run.wait_choices()
    run.check("Ray lists Hyland Manor", any("Hyland Manor" in c for c in listed), listed)
    run.shot("property-plan-ray")
    run.close_dialog()

    mark = run.mark()
    buy(run, "rights", "permit")
    run.cmd(SITE + "plan", wait=6.0)
    run.shot("property-plan-folder")
    run.cmd(SITE + "folder close", wait=1.0)
    time.sleep(2)
    cash = run.cash()
    buy(run, "construction", "terrace")
    run.check("the terrace costs $6,000", abs(cash - run.cash() - 6000) < 1, "%s -> %s" % (cash, run.cash()))
    for phase, name in ((1, "posts"), (2, "boards")):
        seen, _ = night(run)
        news(run, seen, "terrace", "UnderConstruction, phase %d" % phase)
        crew(run, name, 2)
        shots(run, name)
    seen, _ = night(run)
    news(run, seen, "terrace", "Finished")
    expect(run, "the terrace is finished", "terrace", "Complete", 3)
    shots(run, "terrace", ("garden", "porch", "edge", "under"))
    for line in run.cmd("baseddiag gridtiles terrace", wait=1.5)[-12:]:
        run.note(line.strip()[-200:])

    buy(run, "construction", "pergola")
    seen, _ = night(run)
    news(run, seen, "pergola", "UnderConstruction, phase 1")
    crew(run, "frame", 2)
    shots(run, "frame")
    healthy(run, "building", mark)
    save(run, "mid-build")


def without(run):
    start = (run.g.log_path(), 0)
    time.sleep(25)
    found, line = state(run)
    run.check("the site is not registered", not line, line[-200:])
    run.note("log: %r" % [l.strip()[-220:] for l in run.lines(start, r"[Pp]aused|definition is missing|parked|whose mod is missing")][:6])
    healthy(run, "load without the mod", start)
    night(run)
    healthy(run, "a night without the mod", start)
    run.shot("property-plan-without")
    save(run, "without the mod")


def back(run):
    start = (run.g.log_path(), 0)
    time.sleep(10)
    expect(run, "the terrace is still finished", "terrace", "Complete", 3)
    expect(run, "the pergola goes on after its first night", "pergola", "Constructing", 1)
    news(run, start, "terrace", "Finished")
    news(run, start, "pergola", "UnderConstruction, phase 1")
    shots(run, "back")
    seen, _ = night(run)
    news(run, seen, "pergola", "Finished")
    expect(run, "the pergola is finished", "pergola", "Complete", 2)
    shots(run, "pergola", ("garden", "porch", "edge", "under"))
    limits = [l.strip()[-220:] for l in run.cmd(SITE + "staff", wait=1.5) if re.search(r"manor|limit|staff \d+/\d+|place \d+ at", l, re.I)]
    for line in limits:
        run.note("staff: " + line)
    save(run, "finished")
    _us.menu(run)
    mark = run.mark()
    _us.load(run)
    expect(run, "loaded again: the pergola stands", "pergola", "Complete", 2)
    news(run, mark, "pergola", "Finished")
    healthy(run, "with the mod again", start)
    save(run, "loaded again")


def main():
    phase = sys.argv[1] if len(sys.argv) > 1 else os.environ.get("PROPERTY_PLAN_PHASE", "")
    if phase not in ("build", "without", "back"):
        sys.exit(__doc__)
    slot = os.environ.get("S1_SLOT") or "mptest9"
    run = _rpc.Run(slot)
    run.slot = slot
    {"build": build, "without": without, "back": back}[phase](run)
    return run.summary()


if __name__ == "__main__":
    sys.exit(main())
