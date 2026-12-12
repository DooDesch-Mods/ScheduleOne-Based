"""
Mr. Vance when another supplier holds the dead drop behind the motel: he takes another dead drop, his trade opens and
he keeps his own lines. `install` puts a Personnel pack with a rival supplier on that drop into the slot (before the
game starts), `check` runs in the loaded game, `remove` takes the pack out again. `check --clean` is the run without the
rival, where Vance keeps the drop behind the motel. Prints PASS/FAIL per check.

    python <worktree>/Tests/vance-dead-drop.py install --slot mptest
    python <worktree>/Tests/vance-dead-drop.py check --slot mptest
"""
import argparse
import json
import os
import shutil
import sys
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "Workspace", "tools", "bridge"))
from s1 import Game  # noqa: E402

DROP = "d66b3fd6-7b7f-4e98-b000-6d5a197f7437"
FOLDERS = {"mptest": "_MPTest"}
RIVAL = {
    "name": "Rival Supplier",
    "author": "test",
    "schemaVersion": 3,
    "npcs": [{
        "name": "Rival Rick",
        "appearance": {"gender": 0.0, "height": 1.0, "weight": 0.5},
        "spawn": {"x": -64.25, "y": 1.07, "z": 84.49, "region": "Northtown", "physical": True, "auto": True},
        "supplier": {"items": ["ogkushseed"], "stashDeadDrop": DROP},
    }],
}


def pack(slot):
    folder = FOLDERS.get(slot, "_MPTest" + slot.replace("mptest", ""))
    return os.path.join(ROOT, folder, "Schedule I", "UserData", "Personnel", "Packs", "ZzRivalSupplier")


class Run:
    def __init__(self, slot):
        self.g = Game(slot)
        self.failed = 0

    def check(self, name, ok, detail=""):
        print("%s %s%s" % ("PASS" if ok else "FAIL", name, "" if ok else " | " + str(detail)[-400:].replace("\n", " ")), flush=True)
        if not ok:
            self.failed += 1

    def log(self):
        with open(self.g.log_path(), "rb") as f:
            return f.read().decode("utf-8", "replace")

    def command(self, command, until, wait=30000):
        answer = self.g.run(command, until=until, max_wait_ms=wait)
        return "\n".join(l["text"] for l in (answer.get("result") or {}).get("lines", []))

    def vance(self):
        return self.command("baseddiag site=motelroom secret vance", "vance corner")

    def labels(self):
        res = self.g.call("ui_find", {"query": "Dialogue"}, timeout_ms=8000).get("result") or {}
        return " | ".join(e.get("label") for e in res.get("elements", []) if e.get("label"))

    def talk(self):
        answer = self.g.call("interact", {"query": "Based_VanceTalk"}, timeout_ms=8000)
        time.sleep(3)
        said = self.labels()
        print("  shot:", self.g.shot(), flush=True)
        for _ in range(8):
            if "talking=False" in self.vance():
                break
            self.g.call("dialogue_continue", {}, timeout_ms=5000)
            time.sleep(1)
        time.sleep(6)
        return answer, said

    def check_all(self, clean):
        self.command("baseddiag site=motelroom phase cellar:complete", "construction moved to|already")
        time.sleep(8)
        self.command("baseddiag site=motelroom secret story donna.motel-cellar 3", "story-set")
        self.command("baseddiag advance", "requested|Sleep skipped", 60000)
        time.sleep(15)
        state = self.vance()
        self.check("trade open after the sleep", "contact unlocked=True" in state, state)
        self.g.world("teleport", {"x": -71.6, "y": -1.4, "z": 84.2}, 8000)
        time.sleep(5)
        for attempt in (1, 2):
            answer, said = self.talk()
            self.check("talk %d is Vance's own line" % attempt, bool(said) and "in need" not in said.lower(), said or answer)
        log = self.log()
        self.check("no dead drop conflict", "already assigned to another supplier stash" not in log)
        self.check("supplier setup ran", "native Supplier.Start was skipped" not in log)
        self.check("stash is on a dead drop", "stash is not on a dead drop" not in log)
        moved = "of another mod. Mr. Vance uses '" in log
        if clean:
            self.check("keeps the drop behind the motel", not moved and "(" + DROP + ")" in log)
        else:
            self.check("moved to another dead drop", moved)
        errors = [l for l in log.splitlines() if "ERROR" in l and ("Vance" in l or "Supplier" in l) and "spike_" not in l]
        self.check("no supplier errors", not errors, errors[-2:])


def main():
    args = argparse.ArgumentParser()
    args.add_argument("step", choices=("install", "check", "remove"))
    args.add_argument("--slot", default="mptest")
    args.add_argument("--clean", action="store_true")
    a = args.parse_args()
    if a.step == "install":
        os.makedirs(pack(a.slot), exist_ok=True)
        with open(os.path.join(pack(a.slot), "manifest.json"), "w", encoding="utf-8") as f:
            json.dump(RIVAL, f, indent=2)
        print("installed", pack(a.slot))
    elif a.step == "remove":
        if os.path.isdir(pack(a.slot)):
            shutil.rmtree(pack(a.slot))
        print("removed", pack(a.slot))
    else:
        run = Run(a.slot)
        run.check_all(a.clean)
        sys.exit(1 if run.failed else 0)


if __name__ == "__main__":
    main()
