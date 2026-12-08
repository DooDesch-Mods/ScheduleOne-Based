"""
Checks that no Based per-frame tick causes periodic frame spikes (Mod.cs Frame/LateFrame, Runtime/WorldStateGate.cs).

A tick that waits for an expansion's geometry used to run a scene-wide GameObject.Find or FindObjectsOfType on a timer
for the whole session: 20 to 32 ms every 2 to 3 s for every player without that build. This samples Snitch's snapshot
for a while and fails when any Based section's worst frame in a window goes over the limit, or when the log shows no
WorldStateGate line (the gate never ran).

Needs a Debug build of Based with Snitch in a running test slot with a save loaded.

    python _wt-Based-<topic>/Tests/frame-spikes.py [--slot mptest2] [--port 6240] [--seconds 60] [--limit 5]
"""
import argparse
import json
import pathlib
import subprocess
import sys
import time
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parents[2]
S1 = ROOT / "Workspace" / "tools" / "bridge" / "s1.py"
FAILED = []


def check(name, ok, detail=""):
    print(("PASS  " if ok else "FAIL  ") + name + ("  - " + detail if detail else ""))
    if not ok:
        FAILED.append(name)


def snapshot(port):
    with urllib.request.urlopen(f"http://127.0.0.1:{port}/snapshot", timeout=5) as r:
        return json.load(r)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest2")
    ap.add_argument("--port", type=int, default=6240, help="Snitch ServerPort of the slot")
    ap.add_argument("--seconds", type=float, default=60)
    ap.add_argument("--limit", type=float, default=5.0, help="worst Based section frame in ms")
    a = ap.parse_args()

    worst, frames, errors = {}, [], 0
    end = time.time() + a.seconds
    while time.time() < end:
        try:
            d = snapshot(a.port)
        except Exception as e:
            errors += 1
            print("snapshot failed: " + str(e), file=sys.stderr)
            time.sleep(2)
            continue
        frames.append(d.get("frame", {}).get("maxMs") or 0.0)
        for s in d.get("sections", []):
            if s["label"].startswith("Based.") and s["label"] not in ("Based.OnUpdate", "Based.Frame", "Based.OnLateUpdate"):
                worst[s["label"]] = max(worst.get(s["label"], 0.0), s.get("max") or 0.0)
        time.sleep(2)

    check("snapshots read", len(frames) > 0, f"{len(frames)} read, {errors} failed")
    check("Based sections measured", len(worst) > 0, f"{len(worst)} sections")
    top = sorted(worst.items(), key=lambda kv: -kv[1])[:5]
    print("worst Based sections: " + ", ".join(f"{k} {v:.2f} ms" for k, v in top))
    over = [f"{k} {v:.1f} ms" for k, v in worst.items() if v > a.limit]
    check(f"no Based section over {a.limit} ms", not over, ", ".join(over))
    if frames:
        print(f"frame max per window: median {sorted(frames)[len(frames) // 2]:.1f} ms, worst {max(frames):.1f} ms")

    p = subprocess.run([sys.executable, str(S1), "--slot", a.slot, "log", "--grep", "lookup(s); next lookup after the state changes"],
                       capture_output=True, text=True)
    out = p.stdout + p.stderr
    check("world state gate logged its idle state", "next lookup after the state changes" in out, out.strip().splitlines()[-1] if out.strip() else "no log line")

    print("RESULT " + ("FAIL: " + ", ".join(FAILED) if FAILED else "PASS"))
    sys.exit(1 if FAILED else 0)


if __name__ == "__main__":
    main()
