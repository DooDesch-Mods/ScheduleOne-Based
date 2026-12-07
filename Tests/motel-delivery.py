"""
In-game check: a delivery to the Motel Room loading dock, with the bay blocked first and then free.

1. The finished dock (stage dock:complete). A car parked in the bay makes the dock "in use". Save 5 of the slot copy
   has a coupe on the turning circle; when the dock does not report it, the car nearest the parking lot is set into
   the bay.
2. A delivery of soil from a shop with a van goes to the motel through the game's own SendDelivery, the call the
   phone app's order makes. With the bay blocked the game holds it as Waiting; the phone's Deliveries app is shot
   in that state (app-waiting.png).
3. The car is driven off the bay while the delivery waits, so no van exists yet that the move could catch. The game
   lets the van come and park in the bay (Arrived). The van must stand nose north, rear doors towards Donna's office:
   its yaw near 0 and its rear end on the circle's south kerb. Two camera shots show it: from the pavement in front of
   the office onto the rear doors (van-rear.png), and from the room's step onto its side (van-side.png).
4. While the van stands in the bay: every wheel touches the ground below it (the gap between the tyre's underside and
   the first collider under it is under 5 cm) and the van's roll and pitch, read from its wheels and from its forward
   vector, stay under 2 degrees.
5. The van is emptied. The game completes the delivery three minutes later and the van leaves, so the bay is free
   again for later checks.

Needs a Debug build of Based (`baseddiag`) in a running test slot. Without --enter the dock must already be built (the
acceptance runner has entered dock:complete); --enter walks the site there itself with `baseddiag phase dock:complete`.
Run it as the last check of the dock's complete stage: it moves vehicles, parks a delivery van in the bay and leaves
the player on the pavement in front of the office. Prints one PASS or FAIL line per check, exits 0 only when all pass.

    python _wt-Based-motelroom/Tests/motel-delivery.py --slot mptest [--enter] [--shop 3] [--out <dir>]
"""
import argparse
import math
import os
import re
import shutil
import sys
import time


def _bridge():
    folder = os.path.dirname(os.path.abspath(__file__))
    for _ in range(6):
        candidate = os.path.join(folder, "Workspace", "tools", "bridge")
        if os.path.isfile(os.path.join(candidate, "s1.py")):
            return candidate
        folder = os.path.dirname(folder)
    raise SystemExit("[motel-delivery] Workspace/tools/bridge/s1.py not found above " + os.path.dirname(os.path.abspath(__file__)))


sys.path.insert(0, _bridge())
from s1 import Game  # noqa: E402

SITE = "baseddiag site=motelroom "
PROPERTY = "motelroom"
# The van's centre in the bay; it stands along the road, nose north (yaw 0), 5.5 m long.
BAY = (-60.5, 84.25)
VAN_YAW = 0.0
VAN_HALF_LENGTH = 2.75
# The circle's south kerb, with the pavement in front of Donna's office behind it.
KERB_Z = 81.0
# Where a car driven off the bay is left: the fast food parking lot.
PARK = (-46.0, 62.0)
REAR_EYE = [-60.5, 1.6, 79.4]
REAR_TARGET = [-60.5, 1.0, 84.0]
SIDE_EYE = [-65.6, 1.7, 82.85]
SIDE_TARGET = [-60.5, 0.8, 83.8]
# Wheel contact and attitude of the parked van, read from each wheel's static collider (the MeshCollider 'Collider' under
# Wheel_XX/ModelContainer that the game enables while the van is parked). Renderer bounds do not serve: Unity turns the
# mesh's local box with the wheel's spin, so a turned wheel's renderer bounds reach below the tyre by up to 41% of its
# radius. Parts closer than WHEEL_JOIN in plan belong to one wheel.
WHEEL_PARTS = re.compile(r"(?i)/wheel[^/]*/ModelContainer/(.*/)?Collider$")
WHEEL_JOIN = 0.35
WHEEL_COUNT = 4
# A tyre's underside may stand at most this far above the ground under it, and at most this deep in it.
WHEEL_GAP_MAX = 0.05
WHEEL_SINK_MAX = 0.15
TILT_MAX_DEG = 2.0


class Run:
    def __init__(self, slot, out):
        for stream in (sys.stdout, sys.stderr):
            stream.reconfigure(encoding="utf-8", errors="replace")
        self.g = Game(slot)
        self.out = out
        os.makedirs(out, exist_ok=True)
        self.results = []
        # Whether the last 'dock deliveries' read printed the list at all (its count line).
        self.listed = False

    def check(self, name, ok, detail=""):
        verdict = "PASS" if ok else "FAIL"
        self.results.append((name, verdict, detail))
        print("%s %s%s" % (verdict, name, (": " + str(detail)) if detail else ""), flush=True)
        return ok

    def summary(self):
        failed = [r for r in self.results if r[1] != "PASS"]
        print("%s motel-delivery: %d checks, %d failed" % ("FAIL" if failed else "PASS", len(self.results), len(failed)), flush=True)
        return 1 if failed else 0

    def van_wheels(self, name, at):
        """Wheels of the van as clusters of wheel colliders: {min: [x, y, z], max: [x, y, z], parts}. (None, reason) on a failed read."""
        reply = self.g.world("find_world_objects", {"under": name, "kind": "collider", "includeInactive": False, "limit": 2000,
                                                    "rect": [at[0] - 4, at[2] - 4, at[0] + 4, at[2] + 4]})
        if not reply.get("ok"):
            return None, "find_world_objects failed: %s" % reply.get("error")
        clusters = []
        for o in (reply.get("result") or {}).get("objects") or []:
            if not WHEEL_PARTS.search(o.get("path", "")) or not o.get("enabled", True) or "bounds" not in o:
                continue
            lo, hi = o["bounds"]["min"], o["bounds"]["max"]
            centre = ((lo[0] + hi[0]) / 2, (lo[2] + hi[2]) / 2)
            for c in clusters:
                if math.hypot((c["min"][0] + c["max"][0]) / 2 - centre[0], (c["min"][2] + c["max"][2]) / 2 - centre[1]) < WHEEL_JOIN:
                    c["min"] = [min(a, b) for a, b in zip(c["min"], lo)]
                    c["max"] = [max(a, b) for a, b in zip(c["max"], hi)]
                    c["parts"] += 1
                    break
            else:
                clusters.append({"min": list(lo), "max": list(hi), "parts": 1})
        return clusters, ""

    def ground_under(self, x, z, from_y, van_name):
        """Height of the first collider under (x, from_y, z) that is not part of the van, or None."""
        reply = self.g.world("ground_height", {"x": x, "z": z, "fromY": from_y, "maxHits": 8})
        if not reply.get("ok"):
            print("      ground_height failed at %.2f, %.2f: %s" % (x, z, reply.get("error")), flush=True)
            return None
        for hit in (reply.get("result") or {}).get("raycastHits") or []:
            if van_name not in (hit.get("path") or ""):
                return hit.get("y")
        return None

    def van_attitude(self, store):
        """Wheel contact and roll/pitch of the van of the store's delivery, which must stand in the bay."""
        state = self.delivery(store)
        m = re.search(r"van='([^']*)' at \(([-\d.]+),([-\d.]+),([-\d.]+)\) yaw=[-\d.]+ forward=\(([-\d.]+),([-\d.]+),([-\d.]+)\)",
                      state["van"] if state else "")
        if not m:
            self.check("van wheels on the ground", False, "no van pose in the delivery line: %s" % (state["line"] if state else "no delivery"))
            self.check("van roll and pitch under %.0f degrees" % TILT_MAX_DEG, False, "no van pose in the delivery line")
            return
        name = m.group(1)
        at = [float(m.group(i)) for i in (2, 3, 4)]
        fwd = [float(m.group(i)) for i in (5, 6, 7)]
        wheels, reason = self.van_wheels(name, at)
        if wheels is None or len(wheels) < WHEEL_COUNT:
            found = reason or "%d wheels found, %d expected" % (len(wheels), WHEEL_COUNT)
            self.check("van wheels on the ground", False, "%s (van '%s' at %.2f, %.2f)" % (found, name, at[0], at[2]))
            wheels = None
        else:
            bad, gaps = [], []
            for w in wheels:
                x, z = (w["min"][0] + w["max"][0]) / 2, (w["min"][2] + w["max"][2]) / 2
                ground = self.ground_under(x, z, w["min"][1] + 0.3, name)
                if ground is None:
                    bad.append("(%.2f, %.2f) no ground below" % (x, z))
                    continue
                gap = w["min"][1] - ground
                gaps.append(gap)
                if gap > WHEEL_GAP_MAX or gap < -WHEEL_SINK_MAX:
                    bad.append("(%.2f, %.2f) gap %.3f m" % (x, z, gap))
            self.check("van wheels on the ground", not bad and len(gaps) == len(wheels),
                       "; ".join(bad) if bad else "%d wheels, gaps %s m" % (len(wheels), ", ".join("%.3f" % g for g in gaps)))
        # Pitch from the forward vector; with all four wheels also from their heights, roll only from them.
        horizontal = math.hypot(fwd[0], fwd[2])
        pitch = [math.degrees(math.atan2(fwd[1], horizontal))]
        roll = []
        if wheels is not None and horizontal > 0.01:
            f = (fwd[0] / horizontal, fwd[2] / horizontal)
            r = (f[1], -f[0])
            rows = []
            for w in wheels:
                centre = [(w["min"][i] + w["max"][i]) / 2 for i in range(3)]
                d = (centre[0] - at[0], centre[2] - at[2])
                rows.append((d[0] * f[0] + d[1] * f[1], d[0] * r[0] + d[1] * r[1], centre[1]))
            front, rear = [w for w in rows if w[0] > 0], [w for w in rows if w[0] <= 0]
            left, right = [w for w in rows if w[1] <= 0], [w for w in rows if w[1] > 0]
            mean = lambda rows_, i: sum(w[i] for w in rows_) / len(rows_)  # noqa: E731
            if front and rear and mean(front, 0) - mean(rear, 0) > 0.5:
                pitch.append(math.degrees(math.atan2(mean(front, 2) - mean(rear, 2), mean(front, 0) - mean(rear, 0))))
            if left and right and mean(right, 1) - mean(left, 1) > 0.5:
                roll.append(math.degrees(math.atan2(mean(right, 2) - mean(left, 2), mean(right, 1) - mean(left, 1))))
        label = "van roll and pitch under %.0f degrees" % TILT_MAX_DEG
        detail = "pitch %s deg, roll %s deg" % (", ".join("%.2f" % p for p in pitch), ", ".join("%.2f" % v for v in roll) or "not measurable")
        self.check(label, bool(roll) and all(abs(v) < TILT_MAX_DEG for v in pitch + roll), detail)

    def mark(self):
        path = self.g.log_path()
        return (path, os.path.getsize(path) if path else 0)

    def lines(self, mark):
        path, offset = mark
        now = self.g.log_path()
        if now != path:
            offset = 0
        if not now:
            return []
        with open(now, "rb") as handle:
            handle.seek(offset)
            return handle.read().decode("utf-8", errors="replace").splitlines()

    def cmd(self, command, wait=1.0):
        mark = self.mark()
        self.g.call("run_console_command", {"command": command, "capture": False})
        time.sleep(wait + 0.5)
        return [l for l in self.lines(mark) if "[Based]" in l or "[MapExpansions]" in l or "Console" in l]

    def keep(self, path, name):
        """Copies a screenshot of the slot into the output folder under a fixed name."""
        if not path or not os.path.isfile(path):
            print("      screenshot %s missing: %r" % (name, path), flush=True)
            return None
        target = os.path.join(self.out, name)
        shutil.copyfile(path, target)
        print("      screenshot %s" % target, flush=True)
        return target

    def delivery(self, store, delivery_id=None):
        """The newest delivery line of the store to the motel (of that order when delivery_id is given), or None.
        self.listed tells an empty list from one the probe never printed."""
        found = None
        self.listed = False
        for l in self.cmd(SITE + "dock deliveries", wait=0.5):
            if re.search(r"dock deliveries count=\d+", l):
                self.listed = True
            m = re.search(r"dock delivery \d+ id=(\S+) store='(.*?)' to=(\w+)\[(\d+)\] status=(\w+) minutes=(\d+) (.*)", l)
            if m and m.group(2) == store and m.group(3).lower() == PROPERTY and delivery_id in (None, m.group(1)):
                found = {"id": m.group(1), "status": m.group(5), "minutes": int(m.group(6)), "van": m.group(7), "line": l.strip()[-260:]}
        return found


def has(lines, pattern):
    return any(re.search(pattern, l) for l in lines)


def pick(lines, pattern):
    return next((l.strip()[-240:] for l in lines if re.search(pattern, l)), "")


def wait_status(run, store, wanted, seconds):
    deadline = time.time() + seconds
    last = None
    while time.time() < deadline:
        last = run.delivery(store)
        if last and last["status"] in wanted:
            return last
        time.sleep(3)
    return last


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", required=True)
    ap.add_argument("--shop", type=int, default=-1, help="shop index; default the first shop with a delivery vehicle")
    ap.add_argument("--out", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "_drafts",
                                                  "acceptance-checks", "motelroom-delivery"))
    ap.add_argument("--enter", action="store_true", help="walk the site to dock:complete first; default: the dock is already built")
    args = ap.parse_args()
    run = Run(args.slot, os.path.abspath(args.out))

    if args.enter:
        log = run.cmd(SITE + "phase dock:complete", wait=8.0)
        built = has(log, "construction moved to")
        detail = pick(log, "baseddiag: phase|construction moved to")
    else:
        log = run.cmd(SITE + "dock inspect " + PROPERTY, wait=1.5)
        built = has(log, r"dock inspect %s\[0\] " % PROPERTY)
        detail = pick(log, r"dock inspect %s\[0\]|dock inspect property=" % PROPERTY) or "no 'dock inspect' line: the dock is not built"
    if not run.check("dock complete", built, detail):
        return run.summary()
    run.cmd("settime 1200", wait=1.0)
    # Noon through the bridge as well, and the player on the pavement in front of the office, away from any NPC that
    # could hold a dialogue open over the phone.
    timed = run.g.world("set_time", {"time": 1200})
    print("      set_time: ok=%s %s" % (timed.get("ok"), timed.get("error") or ""), flush=True)
    moved = run.g.world("teleport", {"x": -62.5, "y": 0.2, "z": 79.6, "yaw": 90})
    print("      teleport: ok=%s %s" % (moved.get("ok"), moved.get("error") or ""), flush=True)
    time.sleep(2.0)

    log = run.cmd(SITE + "dock inspect " + PROPERTY, wait=1.5)
    for l in log:
        if "dock inspect " + PROPERTY + "[" in l or "dock occupant" in l:
            print("      " + l.strip()[-240:], flush=True)
    blocked = has(log, r"dock inspect %s\[0\] .*occupied=True" % PROPERTY)
    if not blocked:
        # Sets a car into the bay: first any car on the circle, else one from the parking lot.
        print("      no car reported in the bay; setting one into it", flush=True)
        moved = run.cmd(SITE + "dock vacate %s %s 6 %s %s %s" % (BAY[0], BAY[1], BAY[0], BAY[1], VAN_YAW), wait=1.0)
        if not has(moved, r"dock vacate: [1-9]\d* vehicle"):
            moved = run.cmd(SITE + "dock vacate %s %s 10 %s %s %s" % (PARK[0], PARK[1], BAY[0], BAY[1], VAN_YAW), wait=1.0)
        print("      " + pick(moved, r"dock vacate: \d+ vehicle"), flush=True)
        time.sleep(3.0)
        log = run.cmd(SITE + "dock inspect " + PROPERTY, wait=1.5)
        blocked = has(log, r"dock inspect %s\[0\] .*occupied=True" % PROPERTY)
    run.check("a car blocks the bay before the order", blocked, pick(log, r"dock occupant|occupied=") or "no dock line")

    shops = []
    for l in log:
        m = re.search(r"dock shop index=(\d+) name='(.*?)' vehicle=True", l)
        if m:
            shops.append((int(m.group(1)), m.group(2)))
    if args.shop >= 0:
        shops = [s for s in shops if s[0] == args.shop]
    if not run.check("a shop with a delivery vehicle", len(shops) > 0, ", ".join("%d %s" % s for s in shops)):
        return run.summary()
    index, store = shops[0]
    previous = run.delivery(store)
    if previous and previous["status"] != "Completed":
        print("      an earlier delivery from %s to the motel is still open: %s" % (store, previous["line"]), flush=True)

    log = run.cmd(SITE + "dockroute deliver %d soil 0" % index, wait=1.0)
    if not run.check("delivery ordered from %s" % store, has(log, "dockroute deliver: "), pick(log, "dockroute deliver")):
        return run.summary()

    if blocked:
        state = wait_status(run, store, ("Waiting", "Arrived"), 150)
        run.check("with the bay blocked the delivery waits", state is not None and state["status"] == "Waiting",
                  state["line"] if state else "no delivery line")
        # The phone's Deliveries app in that state.
        run.g.call("phone", {"open": True})
        time.sleep(2.0)
        found = run.g.call("ui_find", {"query": "Deliver"}).get("result") or {}
        for e in (found.get("elements") or [])[:6]:
            print("      ui: %s" % e, flush=True)
        # The phone reopens on the app it last showed; with the Delivery app already open its home icon is not on screen.
        if any("DeliveryApp/" in str((e or {}).get("path", "")) for e in (found.get("elements") or [])):
            clicked = {"ok": True}
            print("      Deliveries app already open", flush=True)
        else:
            clicked = run.g.call("ui_click", {"query": "Deliveries"})
            print("      ui_click Deliveries: ok=%s %s %s" % (clicked.get("ok"), clicked.get("result"), clicked.get("error") or ""),
                  flush=True)
        time.sleep(2.5)
        # The app opens on its Shops tab; the order and its status stand on the Active Orders tab.
        # The tab's label carries the order count ("Active Orders 1"), so it is matched by its path.
        tab = run.g.call("ui_click", {"query": "DeliveryApp/Container/NavigationBar/Container/ActiveOrders"})
        print("      ui_click Active Orders: ok=%s %s" % (tab.get("ok"), tab.get("error") or ""), flush=True)
        time.sleep(2.0)
        # The shot alone proves nothing: the app's entry for this order must be shown and read Waiting. Its labels are
        # plain text, which ui_find does not list; the dock probe reads them.
        entries = [l for l in run.cmd(SITE + "dock deliveries", wait=0.5) if "dock app entr" in l]
        for l in entries:
            print("      " + l.strip()[-260:], flush=True)
        waiting = [l for l in entries if "visible=True" in l and "status='Waiting'" in l and store in l]
        if not waiting:
            print("      no visible app entry of %s reads Waiting" % store, flush=True)
        shot = run.keep(run.g.shot(), "app-waiting.png")
        run.check("phone app shot while waiting", shot is not None and clicked.get("ok") and tab.get("ok") and bool(waiting),
                  shot or str(clicked.get("error")))
        run.g.call("phone", {"open": False})
        time.sleep(1.5)

        # Only while the delivery waits: no van exists yet that the move could catch.
        if state is not None and state["status"] == "Waiting":
            log = run.cmd(SITE + "dock vacate %s %s 4.5 %s %s 0" % (BAY[0], BAY[1], PARK[0], PARK[1]), wait=2.0)
            for l in log:
                if "dock vacate" in l:
                    print("      " + l.strip()[-240:], flush=True)
            run.check("the car is driven off the bay", has(log, r"dock vacate: [1-9]\d* vehicle"),
                      pick(log, r"dock vacate: \d+ vehicle"))

    state = wait_status(run, store, ("Arrived",), 180)
    run.check("the delivery arrives once the bay is free", state is not None and state["status"] == "Arrived",
              state["line"] if state else "no delivery line")
    order_id = state["id"] if state and state["status"] == "Arrived" else None
    if state:
        m = re.search(r"at \(([-\d.]+),([-\d.]+),([-\d.]+)\) yaw=([-\d.]+) forward=\(([-\d.]+),([-\d.]+),([-\d.]+)\)", state["line"])
        if m:
            x, z, yaw = float(m.group(1)), float(m.group(3)), float(m.group(4))
            fx, fz = float(m.group(5)), float(m.group(7))
            rear_x, rear_z = x - fx * VAN_HALF_LENGTH, z - fz * VAN_HALF_LENGTH
            off = abs((yaw - VAN_YAW + 180.0) % 360.0 - 180.0)
            run.check("the van stands nose north, rear towards the office", off < 15.0,
                      "yaw %.1f (expected %.0f), rear end at (%.2f, %.2f)" % (yaw, VAN_YAW, rear_x, rear_z))
            run.check("the rear end stands at the circle's south kerb", abs(rear_z - (KERB_Z + 0.5)) < 1.0 and abs(rear_x - BAY[0]) < 1.0,
                      "rear end at (%.2f, %.2f), kerb z %.1f" % (rear_x, rear_z, KERB_Z))
        else:
            run.check("the van stands nose north, rear towards the office", False, "no van pose in: " + state["line"])

    van = None
    deadline = time.time() + 60
    while time.time() < deadline:
        log = run.cmd(SITE + "dockroute", wait=0.5)
        m = next((re.search(r"dockroute dock 0 guid \S+ at (.*), van (.+?), output slots", l) for l in log
                  if "dockroute dock 0 guid" in l), None)
        if m and m.group(2) != "none":
            van = m.group(0)
            break
        time.sleep(2)
    run.check("the van stands in the motel bay", van is not None, van or "dock 0 has no van within 60 s")

    if van:
        time.sleep(2.0)
        run.van_attitude(store)
        for name, eye, target in (("van-rear.png", REAR_EYE, REAR_TARGET), ("van-side.png", SIDE_EYE, SIDE_TARGET)):
            reply = run.g.world("camera_shot", {"eye": eye, "target": target, "sight": "off"})
            path = (reply.get("result") or {}).get("path")
            shot = run.keep(path, name)
            run.check("shot " + name, shot is not None, shot or str(reply.get("error")))
        run.g.world("camera_release", {})

    log = run.cmd(SITE + "dock unload " + PROPERTY, wait=1.0)
    emptied = has(log, r"dock unload: [1-9]\d* van")
    run.check("the van is emptied", emptied, pick(log, r"dock unload: \d+ van"))
    # The game completes a delivery three game minutes after its van is empty and removes it from
    # DeliveryManager.Deliveries in the same call (SetDeliveryState), so 'dock deliveries' never lists it as Completed.
    # The order is done when a printed list no longer holds it. An unprinted list, an order that never arrived or a van
    # that was not emptied is not done.
    done, last = False, None
    if not order_id:
        why = "no arrived order of %s to %s to wait for" % (store, PROPERTY)
    elif not emptied:
        why = "the van of order %s was not emptied" % order_id
    else:
        why = "order %s still listed after 120 s" % order_id
        deadline = time.time() + 120
        while time.time() < deadline:
            last = run.delivery(store, order_id)
            if run.listed and last is None:
                done = True
                break
            if not run.listed:
                print("WARN 'dock deliveries' printed no list; read again", flush=True)
            time.sleep(3)
        if not done and not run.listed:
            why = "'dock deliveries' printed no list on the last read"
    run.check("the delivery completes and the van leaves", done,
              "order %s left the delivery list" % order_id if done else (last["line"] if last else why))
    deadline = time.time() + 60
    free = False
    while time.time() < deadline and not free:
        free = has(run.cmd(SITE + "dock inspect " + PROPERTY, wait=0.5), r"dock inspect %s\[0\] .*occupied=False" % PROPERTY)
        if not free:
            time.sleep(3)
    run.check("the bay is free again", free)
    return run.summary()


if __name__ == "__main__":
    sys.exit(main())
