"""Payments start when S1API skips Based's save data (PR #245).

S1API 3.3.0-beta.2 and older stop the BeforeBaseGame saveable loop when one saveable throws, so BasedSave.OnLoaded
and OnCreated never run and the host never sets the payment session. This check puts the test mod AaaSaveBreaker
(Tests/SaveBreaker, a saveable that throws in OnLoaded and loads before Based) into the slot and runs two loads:

  a) save without Based data: Based creates its state itself, "baseddiag buy rights" is accepted, saving writes
     based_state.json.
  b) the same save, now with Based data: Based fails with the new message, buying is refused and saving does not
     touch based_state.json.

Each step prints PASS or FAIL. Needs a Debug build of Based already deployed to the slot (session.ps1 -Build) and
the lease on that slot. The next session.ps1 run without -KeepSlot removes the test mod from the slot again.

  python tests/save-session-check.py --slot mptest --steamid 76561199320154780
"""
import argparse
import os
import re
import shutil
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
ROOT = os.path.dirname(REPO)
SESSION = os.path.join(ROOT, "Workspace", "tools", "session", "session.ps1")
S1 = os.path.join(ROOT, "Workspace", "tools", "bridge", "s1.py")
BREAKER_PROJ = os.path.join(REPO, "Tests", "SaveBreaker", "SaveBreaker.csproj")
BREAKER_DLL = os.path.join(REPO, "Tests", "SaveBreaker", "bin", "Release", "net6.0", "AaaSaveBreaker.dll")
SAVES = os.path.join(os.environ["USERPROFILE"], "AppData", "LocalLow", "TVGS", "Schedule I", "Saves")

results = []


def check(name, ok, detail=""):
    results.append(ok)
    print(("PASS " if ok else "FAIL ") + name + (" - " + detail if detail else ""), flush=True)


def game_root(slot):
    suffix = slot[len("mptest"):]
    return os.path.join(ROOT, "_MPTest" + suffix, "Schedule I")


def log_text(slot):
    with open(os.path.join(game_root(slot), "MelonLoader", "Latest.log"), encoding="utf-8", errors="replace") as f:
        return f.read()


def run(slot, command, wait=2.5):
    out = subprocess.run([sys.executable, S1, "--slot", slot, "run", command], capture_output=True, text=True,
                         encoding="utf-8", errors="replace", timeout=120)
    time.sleep(wait)
    return out.stdout + out.stderr


def start(slot):
    print("starting " + slot + " with the slot kept", flush=True)
    out = subprocess.run(["pwsh", "-File", SESSION, "-Slot", slot, "-KeepSlot", "-NoApp", "-Save", "5",
                          "-Purpose", "Based save-session check"], capture_output=True, text=True,
                         encoding="utf-8", errors="replace", timeout=900)
    if out.returncode != 0:
        print(out.stdout[-3000:] + out.stderr[-2000:])
        raise SystemExit("session.ps1 failed with exit " + str(out.returncode))
    # Based checks 3 s after the load; give the check and its log line time to land.
    time.sleep(8)


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--slot", default="mptest")
    p.add_argument("--steamid", required=True)
    a = p.parse_args()

    save = os.path.join(SAVES, a.steamid, "SaveGame_5")
    saveables = os.path.join(save, "Modded", "Saveables")
    state = os.path.join(saveables, "BasedSave", "based_state.json")

    build = subprocess.run(["dotnet", "build", BREAKER_PROJ, "-c", "Release", "-p:DeployVerifyDisable=true"],
                           capture_output=True, text=True, encoding="utf-8", errors="replace")
    if build.returncode != 0:
        print(build.stdout[-3000:])
        raise SystemExit("SaveBreaker build failed")

    mods = os.path.join(game_root(a.slot), "Mods")
    breaker = os.path.join(saveables, "AaaBreakingSave")
    os.makedirs(breaker, exist_ok=True)
    with open(os.path.join(breaker, "breaker.json"), "w", encoding="utf-8") as f:
        f.write('"x"')
    # Case a needs a save without Based data; the slot's save 5 is a disposable copy of the template.
    if os.path.isdir(os.path.dirname(state)):
        shutil.rmtree(os.path.dirname(state))
        print("removed BasedSave from the slot's save 5 for case a")

    # A new file name in Mods can be copied while the game runs; session.ps1 kills it before the restart.
    try:
        shutil.copy2(BREAKER_DLL, os.path.join(mods, "AaaSaveBreaker.dll"))
    except PermissionError as e:
        raise SystemExit("cannot copy AaaSaveBreaker.dll into the slot while the game holds it: " + str(e))

    start(a.slot)
    text = log_text(a.slot)
    check("a: test saveable threw", "AaaBreakingSave.OnLoaded throws on purpose." in text)
    check("a: S1API stopped the saveable loop", "[Saveables] BeforeBaseLoaders failed" in text)
    check("a: OnCreated did not run", "Created Based state for this save." not in text)
    check("a: Based created its state itself", "Based created it itself" in text)
    out = run(a.slot, "baseddiag buy rights")
    check("a: buy rights accepted", "buy rights for" in out and ": accepted." in out, out.strip().splitlines()[-2] if out.strip() else "no output")
    check("a: no 'no save session' refusal", "no save session is set" not in log_text(a.slot))
    run(a.slot, "save", wait=6)
    check("a: save wrote based_state.json", os.path.isfile(state))

    before = os.path.getmtime(state) if os.path.isfile(state) else None
    start(a.slot)
    text = log_text(a.slot)
    check("b: S1API stopped the saveable loop", "[Saveables] BeforeBaseLoaders failed" in text)
    check("b: Based failed with the new message", "S1API did not load Based's save data from" in text)
    check("b: Based did not create a new state", "Based created it itself" not in text)
    out = run(a.slot, "baseddiag buy rights")
    check("b: buy rights not accepted", ": accepted." not in out, out.strip().splitlines()[-2] if out.strip() else "no output")
    run(a.slot, "save", wait=6)
    after = os.path.getmtime(state) if os.path.isfile(state) else None
    check("b: saving left based_state.json untouched", before is not None and before == after,
          "mtime %s -> %s" % (before, after))

    print("%d of %d checks passed" % (sum(results), len(results)))
    return 0 if all(results) else 1


if __name__ == "__main__":
    sys.exit(main())
