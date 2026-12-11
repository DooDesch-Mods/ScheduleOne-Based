"""Co-op check: a client that joins a host whose Bungalow is fully built must not see the house's far-distance proxy
('Block', the white cladding without door holes) from close up.

The storey's state cuts replace the house's 'Block' and 'OuterWalls' with carved copies and join each copy into the LOD
level of the property's LOD group that held the original. On a joining client the property root is a FishNet object held
inactive until its spawn arrives; a lookup that skipped inactive parents found no group there, so the proxy copy drew at
every distance and filled the ground-floor doors with cladding, seen from outside only (MapExpansions World/MeshPatch.cs,
JoinLod).

Needs a co-op pair from duo.ps1 with Debug builds of Based and MapExpansions (host loaded, client in the menu or already
joined). The host completes the Bungalow site, its sunroom, storey and carport; then the client is restarted with --join
(duo.ps1 -Rejoin) and both logs are read. Shots of both ground-floor doors from outside land in
_drafts/based-bungalow/client-lod/. Prints PASS/FAIL per check, exit 0 only when all pass.

    pwsh -File Workspace/tools/session/duo.ps1 -Build _wt-MapExpansions-x,_wt-Based-y
    python -I Tests/bungalow-client-lod.py --host mptest --client mptest2 [--joined]
"""
import argparse
import datetime
import json
import os
import re
import shutil
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))


def workspace():
    folder = HERE
    for _ in range(6):
        if os.path.isfile(os.path.join(folder, "Workspace", "tools", "bridge", "s1.py")):
            return os.path.join(folder, "Workspace")
        folder = os.path.dirname(folder)
    raise SystemExit("[bungalow-client-lod] Workspace/tools/bridge/s1.py not found above " + HERE)


WS = workspace()
S1 = [sys.executable, os.path.join(WS, "tools", "bridge", "s1.py")]
SHOTS = os.path.normpath(os.path.join(WS, "..", "_drafts", "based-bungalow", "client-lod"))
# The house's west sliding door seen from the sunroom, and its east door seen from the porch under the balcony.
VIEWS = {
    "west-door": ((-179.5, -2.2, 111.4), (-176.1, -2.4, 111.4)),
    "east-door": ((-166.6, -2.2, 113.8), (-170.0, -2.4, 113.8)),
}
CUTS = ("Block", "OuterWalls")
failures = []


def check(name, ok, detail=""):
    print("%s  %s%s" % ("PASS" if ok else "FAIL", name, (" - " + str(detail)) if detail else ""), flush=True)
    if not ok:
        failures.append(name)


def s1(slot, *args, timeout=120):
    done = subprocess.run(S1 + ["--slot", slot] + list(args), capture_output=True, text=True, timeout=timeout)
    return done.stdout + done.stderr


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--host", default="mptest")
    parser.add_argument("--client", default="mptest2")
    parser.add_argument("--joined", action="store_true", help="the client joined after the host built everything")
    args = parser.parse_args()
    # Log lines carry the local clock; with --joined the join happened before this run, so the window starts earlier.
    started = "00:00:00" if args.joined else datetime.datetime.now().strftime("%H:%M:%S")

    if not args.joined:
        for text in ["baseddiag site=bungalow phase complete"] + ["baseddiag site=bungalow phase complete " + u for u in ("sunroom", "storey", "carport")]:
            out = s1(args.host, "run", text)
            check("host: " + text, "construction moved to complete" in out or "already" in out, (re.findall(r"baseddiag: [^\n]*", out) or [out[-200:]])[-1])
        # The restarted game inherits duo.ps1's output handles; a pipe would stay open as long as the game runs, so the
        # output goes to a file.
        out_path = os.path.join(SHOTS, "rejoin.log")
        os.makedirs(SHOTS, exist_ok=True)
        with open(out_path, "w", encoding="utf-8") as out:
            subprocess.run(["pwsh", "-NoProfile", "-File", os.path.join(WS, "tools", "session", "duo.ps1"), "-Rejoin"],
                           stdout=out, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL, timeout=900)
        with open(out_path, encoding="utf-8", errors="replace") as out:
            text = out.read()
        check("client rejoined the host's world", "rejoined:" in text, text.strip().splitlines()[-1:])
        if failures:
            return 1

    for slot in (args.host, args.client):
        failed = re.findall(r"\[(\d\d:\d\d:\d\d)\.\d+\] \[ERROR\] \[MapExpansions\] (world state '[^']+' failed[^\n]*)", s1(slot, "log", "-n", "40000"))
        failed = [f"{at} {text[:160]}" for at, text in failed if at >= started]
        check("%s: no world state failed since the check started" % slot, not failed, failed[-1:])

    log = s1(args.client, "log", "-n", "40000")
    for cut in CUTS:
        lines = re.findall(r"state cut: 'based_bungalow_storey' '%s' cut [^\n]*" % cut, log)
        last = lines[-1] if lines else ""
        check("client: storey cut of '%s' joins the property's LOD group" % cut, "LOD levels of its group" in last, last[-120:] or "no cut line")

    os.makedirs(SHOTS, exist_ok=True)
    for slot in (args.host, args.client):
        s1(slot, "tp", "-172", "-3.6", "113")
        for view, (eye, target) in VIEWS.items():
            out = s1(slot, "cam", "shot", "--eye", *map(str, eye), "--target", *map(str, target), "--sight", "off", "--hud", "hide", "--settle", "10")
            try:
                path = json.loads(out[out.index("{"):out.rindex("}") + 1])["path"]
                dest = os.path.join(SHOTS, "%s-%s.png" % (slot, view))
                shutil.copy(path, dest)
                print("      shot %s" % dest, flush=True)
            except (ValueError, KeyError, OSError) as error:
                check("%s: shot %s" % (slot, view), False, error)

    print("%d checks failed" % len(failures) if failures else "all checks passed", flush=True)
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
