"""One photo per finished build, for the polaroids of the build board.

Needs a Debug build of Based in a running test slot. Each row either shoots a finished build or takes a picture from
docs/img. Writes <upgrade id>.png and sheet.jpg to _drafts/based-board/photos and prints PASS or FAIL per photo.

    python Tests/board-photos.py --slot mptest3 [--only ray.bungalow-deck,ming.loading-dock] [--no-build]
    python Tests/board-photos.py --sheet-only
"""
import argparse
import json
import pathlib
import subprocess
import sys
import time

from PIL import Image, ImageDraw, ImageFont

REPO = pathlib.Path(__file__).resolve().parents[1]
ROOT = REPO.parent
S1 = ROOT / "Workspace" / "tools" / "bridge" / "s1.py"
OUT = ROOT / "_drafts" / "based-board" / "photos"
DOCS = REPO / "docs" / "img"

# property code -> the key "baseddiag site=" takes.
SITES = {"sweatshop": "sweatshop", "motelroom": "motelroom", "bungalow": "bungalow",
         "storageunit": "storageunit", "seweroffice": "jen.seweroffice", "barn": "barn"}


def view(site, eye, target, fov=70, time_="1200", lift=1.0, setup=()):
    """lift is a gamma below 1 that raises a dark picture; setup are console commands the subject needs."""
    return {"property": site, "eye": eye, "target": target, "fov": fov, "time": time_, "lift": lift, "setup": setup}


def copy(name):
    return {"copy": name}


PHOTOS = {
    "ming.restaurant-wing": view("sweatshop", (-67.0, 3.5, 146.0), (-57.5, -0.3, 140.0), 50, "1300", 0.8),
    # A delivery puts a van into the marked bay.
    "ming.loading-dock": view("sweatshop", (-62.0, 0.0, 146.8), (-58.0, -2.5, 149.4), 40, "1200", 0.7,
                              ("baseddiag site=sweatshop dockroute deliver 3 soil",)),
    "donna.motel-annex": copy("motel-annex.jpg"),
    "donna.motel-backroom": view("motelroom", (-74.6, 2.4, 82.0), (-80.0, 1.2, 86.0), 80),
    "donna.motel-dock": copy("motel-dock.jpg"),
    # The room under the annex: the room under the motel room itself holds story props.
    "donna.motel-cellar": view("motelroom", (-68.6, -0.7, 76.5), (-72.5, -2.0, 79.8), 80, "1200", 0.5),
    "ray.bungalow-storey": view("bungalow", (-159.0, 0.6, 103.5), (-169.5, -0.4, 115.0), 46, "1000"),
    "ray.bungalow-sunroom": copy("bungalow-sunroom.jpg"),
    "ray.bungalow-carport": view("bungalow", (-158.0, -1.6, 114.0), (-166.0, -2.6, 107.0), 55, "1000", 0.85),
    "ray.bungalow-deck": view("bungalow", (-199.0, 0.5, 107.0), (-189.5, -4.2, 113.5), 46, "1430", 0.85),
    "ray.storageunit-loft": view("storageunit", (-13.0, 4.2, 101.5), (-9.0, 3.6, 106.0), 48, "1600", 0.6),
    "ray.storageunit-east": view("storageunit", (2.9, 4.9, 113.4), (-2.0, 4.0, 104.5), 75, "1200", 0.8),
    "ray.storageunit-south": view("storageunit", (-0.9, 4.9, 101.4), (1.9, 3.8, 95.4), 80, "1200", 0.8),
    "ray.storageunit-bay": view("storageunit", (-5.3, 2.2, 93.9), (-5.3, 0.3, 101.5), 70, "1200", 0.6),
    "ray.barn-greenhouse": view("barn", (183.3, 2.0, -21.1), (197.0, 0.8, -25.0), 62, "1200", 0.8),
    "ray.barn-cellar": view("barn", (183.7, -1.2, -6.2), (196.0, -2.0, -14.0), 72, "1200", 0.55),
    # Vans in the first and in the new bay beside the barn.
    "ray.barn-dock": view("barn", (181.6, 3.0, -10.4), (179.5, 0.9, -2.8), 50, "1200", 0.85,
                          ("baseddiag site=barn dockroute deliver 3 soil 0", "baseddiag site=barn dockroute deliver 1 soil 2")),
    "ray.barn-lean-to": view("barn", (183.4, 1.8, -1.2), (196.0, 1.0, -2.2), 66, "1200", 0.7),
    "jen.seweroffice-hall": copy("sewer-hall.jpg"),
    "jen.seweroffice-room": copy("sewer-room.jpg"),
    "jen.seweroffice-dock": copy("sewer-hatch.jpg"),
}


def s1(slot, *args):
    proc = subprocess.run([sys.executable, str(S1), "--slot", slot, *args], capture_output=True, text=True,
                          encoding="utf-8", errors="replace")
    return proc.returncode, proc.stdout + proc.stderr


def console(slot, command):
    code, out = s1(slot, "run", command)
    if code != 0:
        print("WARN console '%s' exit %d: %s" % (command, code, out.strip()[-300:]), flush=True)
    return out


def build(slot, names):
    """Gives the player each property and finishes its builds; returns the upgrade ids the game did not confirm."""
    owned, missing = set(), set()
    for name in names:
        row = PHOTOS[name]
        if "copy" in row:
            continue
        code = row["property"]
        if code not in owned:
            console(slot, "setowned " + code)
            owned.add(code)
        out = console(slot, "baseddiag site=%s phase %s:complete" % (SITES[code], name))
        if "construction moved to complete" not in out:
            print("WARN build %s not confirmed: %s" % (name, out.strip()[-300:]), flush=True)
            missing.add(name)
    for name in names:
        if name not in missing:
            for command in PHOTOS[name].get("setup", ()):
                console(slot, command)
    return missing


def save(source, target, lift=1.0):
    image = Image.open(source).convert("RGB")
    if image.width < 1280 or image.height < 720 or image.width <= image.height:
        raise ValueError("%s is %dx%d, needs landscape of at least 1280x720" % (source, image.width, image.height))
    if lift != 1.0:
        image = image.point([round(255 * (i / 255) ** lift) for i in range(256)] * 3)
    image.save(target)


def shoot(slot, row, target):
    code, out = s1(slot, "time", row["time"])
    if code != 0:
        raise RuntimeError("time %s: %s" % (row["time"], out.strip()[-300:]))
    s1(slot, "fog", "off")
    args = ["cam", "shot", "--eye", *map(str, row["eye"]), "--target", *map(str, row["target"]), "--fov", str(row["fov"]),
            "--hud", "hide", "--sight", "off", "--settle", "30"]
    code, out = s1(slot, *args)
    # A hitch while the game streams the new view can outlast the bridge's wait; that shot is taken once more.
    if "did not finish" in out:
        print("WARN the game did not answer in time, shooting again", flush=True)
        code, out = s1(slot, *args)
    if code != 0:
        raise RuntimeError("cam shot exit %d: %s" % (code, out.strip()[-300:]))
    save(json.loads(out[out.index("{"):])["path"], target, row["lift"])


def sheet():
    columns, width, height, label = 4, 320, 180, 24
    names = list(PHOTOS)
    rows = (len(names) + columns - 1) // columns
    page = Image.new("RGB", (columns * width, rows * (height + label)), (24, 24, 24))
    draw = ImageDraw.Draw(page)
    font = ImageFont.load_default(16)
    for index, name in enumerate(names):
        x, y = index % columns * width, index // columns * (height + label)
        path = OUT / (name + ".png")
        if path.exists():
            page.paste(Image.open(path).convert("RGB").resize((width, height), Image.LANCZOS), (x, y))
        else:
            print("WARN sheet: %s is missing" % path, flush=True)
        draw.text((x + 6, y + height + 3), name, fill=(255, 255, 255), font=font)
    page.save(OUT / "sheet.jpg", quality=92)
    print("PASS sheet: %s" % (OUT / "sheet.jpg"))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--slot", default="mptest3")
    ap.add_argument("--only", default="")
    ap.add_argument("--no-build", action="store_true", help="the builds and their setup already stand in this game")
    ap.add_argument("--sheet-only", action="store_true")
    a = ap.parse_args()
    OUT.mkdir(parents=True, exist_ok=True)
    failed = 0
    if not a.sheet_only:
        names = [n for n in a.only.split(",") if n] or list(PHOTOS)
        console(a.slot, "setweather clear")
        missing = set() if a.no_build else build(a.slot, names)
        # The weather fades over and a delivery van needs a moment to arrive.
        time.sleep(10.0)
        for name in names:
            row, target = PHOTOS[name], OUT / (name + ".png")
            try:
                if name in missing:
                    raise RuntimeError("the build was not confirmed as finished")
                if "copy" in row:
                    save(DOCS / row["copy"], target)
                else:
                    shoot(a.slot, row, target)
                print("PASS %s -> %s" % (name, target), flush=True)
            except (OSError, ValueError, KeyError, RuntimeError) as e:
                failed += 1
                print("FAIL %s: %s" % (name, e), flush=True)
        code, out = s1(a.slot, "cam", "release")
        if code != 0:
            print("WARN cam release: %s" % out.strip()[-300:])
    sheet()
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
