#!/usr/bin/env python3
"""After a talk with Mr. Vance the player can walk and look again: talk, take the daily gift, end the talk, and read every
quarter second what holds the player. Prints PASS/FAIL per check.

  python Tests/vance-free.py --slot mptest [--rounds 3]
"""
import argparse
import importlib.util
import os
import re
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
GIFT = ("Anything for me today?", "Hast du heute was für mich?")


def load(name):
    spec = importlib.util.spec_from_file_location(name.replace("-", "_"), os.path.join(HERE, name + ".py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--slot", default="mptest")
    p.add_argument("--rounds", type=int, default=3)
    a = p.parse_args()
    looks = load("vance-looks")
    r = looks.Run(a.slot)
    g = r.g

    def free():
        text = " ".join(r.cmd("baseddiag site=motelroom hangout free", wait=.05) or [])
        found = re.search(r"hangout free: move (\w+), look (\w+), mouse (\w+), open \[(.*?)\], (.*)", text)
        return found.groups() if found else None

    def choices():
        res = g.call("ui_find", {"query": "DialogueChoice"}, timeout_ms=8000).get("result") or {}
        return [e.get("label") or "" for e in res.get("elements") or []]

    # The night with the bucket: he is in his cellar, eight pieces of product lie in it.
    scenes = load("vance-scenes")
    scenes.jump(r, a.slot, 1 + next(i for i, s in enumerate(scenes.SCENES) if s.title == "Der Eimer"), "ogkush")
    looks.diag(r, "tunnel offer 8")
    for turn in range(a.rounds):
        looks.s1(a.slot, "tp", *map(str, scenes.VANCE), "--yaw", "342")
        time.sleep(1.5)
        reply = g.call("interact", {"query": "Based_VanceTalk"}, timeout_ms=8000) or {}
        r.check("round %d: he talks" % (turn + 1), reply.get("ok"), reply.get("error"))
        time.sleep(1.5)
        took = False
        for _ in range(12):
            for label in choices():
                if any(line in label for line in GIFT):
                    g.call("ui_click", {"query": label}, timeout_ms=8000)
                    took = True
            if took:
                break
            g.call("dialogue_continue", {}, timeout_ms=5000)
            time.sleep(.5)
        # He gives once a day: only the first talk can ask for it.
        if turn == 0:
            r.check("round 1: the gift is asked for", took, choices())
        since, last, state = time.time(), None, None
        freed = None
        while time.time() - since < 14:
            state = free()
            if state != last:
                r.note("%5.1f s: %s" % (time.time() - since, state))
                last = state
            if state and state[0] == "True" and state[1] == "True" and not state[3]:
                freed = freed or time.time() - since
            elif freed:
                r.note("held again after %.1f s" % (time.time() - since))
                freed = None
            if not freed:
                g.call("dialogue_continue", {}, timeout_ms=5000)
            time.sleep(.25)
        r.check("round %d: the player is free after the talk and stays so" % (turn + 1), freed is not None, state)
    return r.summary()


if __name__ == "__main__":
    sys.exit(main())
