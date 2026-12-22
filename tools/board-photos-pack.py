"""Turns the photos of the finished builds into the pictures the build board hangs up.

Reads <source>/<upgrade id>.png|jpg and writes Assets/based/photo-<id with dashes>.jpg plus the washed-out "-grey" print
of a locked build, and photo-mystery.jpg (a dark, blurred picture for a build nobody has found) from --mystery.
Prints PASS per build of Content/, FAIL (exit 1) for a build without a photo.

usage: python tools/board-photos-pack.py <source folder> [--mystery <picture>]
"""
import argparse
import re
import sys
from pathlib import Path

from PIL import Image, ImageEnhance, ImageFilter, ImageOps

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "Assets" / "based"
SIZE = (512, 320)
SITES = ["ming", "donna", "ray", "jen"]


def fit(path):
    picture = ImageOps.fit(Image.open(path).convert("RGB"), SIZE, Image.LANCZOS)
    return ImageOps.autocontrast(picture, cutoff=(1, 1), preserve_tone=True)


def builds():
    text = "".join(p.read_text(encoding="utf-8") for p in (ROOT / "Content").rglob("*.cs"))
    ids = set(re.findall(r'const string (?:\w*)Id = "((?:%s)\.[\w-]+)"' % "|".join(SITES), text))
    bases = set(re.findall(r'const string BaseId = "([^"]+)"', text))
    return sorted(i for i in ids - bases if not i.endswith(("-permit", "-rent")))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("source", type=Path)
    ap.add_argument("--mystery", type=Path)
    a = ap.parse_args()
    missing = 0
    for build in builds():
        source = next((a.source / (build + end) for end in (".png", ".jpg") if (a.source / (build + end)).is_file()), None)
        if source is None:
            print("FAIL %s: no photo in %s" % (build, a.source))
            missing += 1
            continue
        picture = fit(source)
        name = "photo-" + build.replace(".", "-")
        picture.save(OUT / (name + ".jpg"), quality=86, optimize=True)
        grey = ImageOps.colorize(ImageOps.grayscale(picture), "#7c7f82", "#e6e7e6")
        grey.save(OUT / (name + "-grey.jpg"), quality=80, optimize=True)
        print("PASS %s" % build)
    if a.mystery:
        dark = fit(a.mystery).filter(ImageFilter.GaussianBlur(16))
        dark = ImageEnhance.Brightness(ImageEnhance.Color(dark).enhance(.5)).enhance(.45)
        dark.save(OUT / "photo-mystery.jpg", quality=80, optimize=True)
        print("PASS mystery")
    return 1 if missing else 0


if __name__ == "__main__":
    sys.exit(main())
