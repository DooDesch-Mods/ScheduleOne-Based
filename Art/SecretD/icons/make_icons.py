"""Cursed inventory icons for Mr. Vance's wares, made from the game's own icons so the silhouettes stay familiar.

    python make_icons.py <ripped Resources/ingredients folder> <output folder>

Writes based_wallsweat.png (from Motor Oil), based_spoondust.png (from Paracetamol) and based_cavecandy.png (from Donut),
256x256 RGBA like the originals. Deterministic: every random choice comes from a fixed seed.
"""
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

FONT = r"C:\Windows\Fonts\Inkfree.ttf"


def load(path):
    img = Image.open(path).convert("RGBA")
    if img.size != (256, 256):
        raise SystemExit("unexpected icon size %s for %s" % (img.size, path))
    return np.asarray(img).astype(np.float32) / 255.0


def save(arr, path):
    Image.fromarray((np.clip(arr, 0, 1) * 255).astype(np.uint8), "RGBA").save(path)
    print("wrote", path)


def noise(rng, size, scales=(4, 8, 16, 32, 64), weights=(0.35, 0.25, 0.2, 0.12, 0.08)):
    """Value noise in 0..1, summed over a few octaves."""
    out = np.zeros((size, size), np.float32)
    for s, w in zip(scales, weights):
        small = Image.fromarray((rng.random((s, s)) * 255).astype(np.uint8), "L")
        out += np.asarray(small.resize((size, size), Image.BICUBIC)).astype(np.float32) / 255.0 * w
    return out / sum(weights)


def lum(rgb):
    return rgb[..., 0] * 0.299 + rgb[..., 1] * 0.587 + rgb[..., 2] * 0.114


def blend(rgb, colour, amount):
    """Mixes towards a colour; amount is an HxW array or a number."""
    a = amount[..., None] if np.ndim(amount) else amount
    return rgb * (1 - a) + np.asarray(colour, np.float32) * a


def grime(arr, rng, strength, tint=(0.18, 0.14, 0.08)):
    """Patchy dirt inside the icon and a darker rim along its outline."""
    rgb, alpha = arr[..., :3], arr[..., 3]
    n = noise(rng, 256)
    dirt = np.clip((n - 0.45) * 2.6, 0, 1) * strength * (alpha > 0.5)
    rgb = blend(rgb, tint, dirt)
    mask = Image.fromarray((alpha * 255).astype(np.uint8), "L")
    inner = np.asarray(mask.filter(ImageFilter.MinFilter(9)).filter(ImageFilter.GaussianBlur(3))).astype(np.float32) / 255.0
    rim = np.clip(alpha - inner, 0, 1)
    rgb = blend(rgb, (0.08, 0.06, 0.04), rim * 0.55)
    arr[..., :3] = rgb
    return arr


def drips(arr, rng, colour, count, x_range, y_start, length, width=(2, 5)):
    """Dark runs from y_start downwards with a bead at the end, clipped to the icon."""
    alpha = arr[..., 3]
    layer = Image.new("L", (256, 256), 0)
    d = ImageDraw.Draw(layer)
    for _ in range(count):
        x = rng.uniform(*x_range)
        y0 = rng.uniform(*y_start)
        h = rng.uniform(*length)
        w = rng.uniform(*width)
        d.rounded_rectangle([x - w / 2, y0, x + w / 2, y0 + h], radius=w / 2, fill=int(rng.uniform(150, 230)))
        d.ellipse([x - w * 0.9, y0 + h - w * 0.6, x + w * 0.9, y0 + h + w * 1.1], fill=230)
    a = np.asarray(layer.filter(ImageFilter.GaussianBlur(0.8))).astype(np.float32) / 255.0 * (alpha > 0.5)
    arr[..., :3] = blend(arr[..., :3], colour, a * 0.85)
    return arr


def wall_sweat(src, rng):
    arr = load(src)
    rgb, alpha = arr[..., :3], arr[..., 3]
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    red = (r > 0.55) & (g < 0.4) & (b < 0.4)
    rgb[red] = blend(rgb[red], (0.36, 0.30, 0.13), 0.85)
    white = lum(rgb) > 0.75
    rgb[white] = rgb[white] * np.array([0.86, 0.80, 0.60], np.float32)
    arr[..., :3] = rgb
    arr = grime(arr, rng, 0.65, tint=(0.24, 0.18, 0.08))
    arr = drips(arr, rng, (0.20, 0.16, 0.06), 9, (68, 196), (18, 40), (40, 150))
    arr = drips(arr, rng, (0.42, 0.36, 0.12), 5, (75, 190), (60, 120), (20, 70), width=(2, 3))

    # Masking tape over the old label, with his writing on it.
    tape = Image.new("RGBA", (156, 80), (0, 0, 0, 0))
    td = ImageDraw.Draw(tape)
    td.polygon([(4, 6), (152, 2), (154, 74), (2, 78)], fill=(214, 198, 148, 242))
    for i in range(0, 156, 7):
        td.line([(i, 2), (i + 3, 0)], fill=(0, 0, 0, 0), width=2)
        td.line([(i, 78), (i + 3, 80)], fill=(0, 0, 0, 0), width=2)
    font = ImageFont.truetype(FONT, 27)
    td.text((12, 8), "WALL", font=font, fill=(38, 26, 20, 255))
    td.text((26, 38), "SWEAT", font=font, fill=(38, 26, 20, 255))
    tape = tape.rotate(-6, resample=Image.BICUBIC, expand=True)
    img = Image.fromarray((np.clip(arr, 0, 1) * 255).astype(np.uint8), "RGBA")
    layer = Image.new("RGBA", img.size, (0, 0, 0, 0))
    layer.paste(tape, (58, 124), tape)
    la = np.asarray(layer).astype(np.float32) / 255.0
    la[..., 3] *= alpha > 0.5
    out = np.asarray(img).astype(np.float32) / 255.0
    out[..., :3] = out[..., :3] * (1 - la[..., 3:4]) + la[..., :3] * la[..., 3:4]
    return out


def spoon_dust(src, rng):
    arr = load(src)
    rgb, alpha = arr[..., :3], arr[..., 3]
    l = lum(rgb)
    pills = (l > 0.78) & (alpha > 0.5)
    foil = (~pills) & (alpha > 0.5)
    rgb[foil] = rgb[foil] * np.array([0.78, 0.72, 0.58], np.float32)
    n = noise(rng, 256, scales=(16, 32, 64, 128), weights=(0.3, 0.3, 0.25, 0.15))
    crumble = blend(rgb, (0.74, 0.70, 0.52), 0.6)
    crumble = crumble * (0.75 + 0.4 * n[..., None])
    rgb[pills] = crumble[pills]
    arr[..., :3] = rgb
    arr = grime(arr, rng, 0.55, tint=(0.22, 0.17, 0.10))

    # Powder spilled over the foil: fine specks heaped around a streak, and a few pills ground flat.
    layer = Image.new("L", (256, 256), 0)
    d = ImageDraw.Draw(layer)
    for _ in range(900):
        t = rng.random()
        x = 60 + t * 150 + rng.normal(0, 18)
        y = 150 - t * 70 + rng.normal(0, 14)
        rad = rng.uniform(0.6, 1.8)
        d.ellipse([x - rad, y - rad, x + rad, y + rad], fill=int(rng.uniform(140, 255)))
    # Most pills ground flat into small heaps: one heap per pill, found on a coarse grid over the bright pixels.
    ys, xs = np.nonzero(pills)
    seen = set()
    for x, y in zip(xs[::7], ys[::7]):
        key = (int(x) // 22, int(y) // 22)
        if key in seen or rng.random() > 0.7:
            continue
        seen.add(key)
        for _ in range(60):
            dx, dy = rng.normal(0, 7), rng.normal(0, 5)
            rad = rng.uniform(0.8, 2.4)
            d.ellipse([x + dx - rad, y + dy - rad, x + dx + rad, y + dy + rad], fill=int(rng.uniform(170, 255)))
    dust = np.asarray(layer.filter(ImageFilter.GaussianBlur(0.6))).astype(np.float32) / 255.0 * (alpha > 0.5)
    arr[..., :3] = blend(arr[..., :3], (0.80, 0.77, 0.62), dust * 0.8)
    return arr


def cave_candy(src, rng):
    arr = load(src)
    rgb, alpha = arr[..., :3], arr[..., 3]
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    dough = (r > g + 0.08) & (g > b + 0.12) & (alpha > 0.5)
    glaze = (alpha > 0.5) & ~dough
    n = noise(rng, 256)
    mould = blend(np.broadcast_to(np.array([0.42, 0.46, 0.34], np.float32), rgb.shape).copy(), (0.20, 0.24, 0.16), np.clip(n * 1.4 - 0.2, 0, 1))
    shade = (lum(rgb) / np.maximum(lum(rgb)[glaze].mean(), 1e-3))[..., None]
    rgb[glaze] = (mould * np.clip(shade, 0.4, 1.3))[glaze]
    rgb[dough] = rgb[dough] * np.array([0.55, 0.45, 0.32], np.float32)
    arr[..., :3] = rgb
    # Grit and chips of tooth pressed into the glaze where the sprinkles were.
    chips = Image.new("RGBA", (256, 256), (0, 0, 0, 0))
    cd = ImageDraw.Draw(chips)
    gys, gxs = np.nonzero(glaze)
    for k in range(70):
        i = rng.integers(len(gxs))
        x, y = gxs[i], gys[i]
        if k < 14:
            cd.polygon([(x + rng.uniform(-3, 3), y + rng.uniform(-3, 3)) for _ in range(4)], fill=(232, 222, 182, 255))
        else:
            rad = rng.uniform(0.7, 1.6)
            cd.ellipse([x - rad, y - rad, x + rad, y + rad], fill=(26, 20, 14, 255))
    ca = np.asarray(chips).astype(np.float32) / 255.0
    arr[..., :3] = arr[..., :3] * (1 - ca[..., 3:4]) + ca[..., :3] * ca[..., 3:4]
    arr = grime(arr, rng, 0.5, tint=(0.16, 0.14, 0.09))

    # Fuzzy mould blooms on the glaze.
    layer = Image.new("L", (256, 256), 0)
    d = ImageDraw.Draw(layer)
    ys, xs = np.nonzero(glaze)
    for _ in range(14):
        i = rng.integers(len(xs))
        rad = rng.uniform(4, 11)
        d.ellipse([xs[i] - rad, ys[i] - rad, xs[i] + rad, ys[i] + rad], fill=int(rng.uniform(150, 230)))
    bloom = np.asarray(layer.filter(ImageFilter.GaussianBlur(2.5))).astype(np.float32) / 255.0 * glaze
    arr[..., :3] = blend(arr[..., :3], (0.78, 0.82, 0.68), bloom * 0.75)
    return arr


def main():
    src, out = sys.argv[1], sys.argv[2]
    os.makedirs(out, exist_ok=True)
    jobs = [
        ("based_wallsweat.png", os.path.join(src, "motoroil", "Motor Oil_Icon.png"), wall_sweat, 11),
        ("based_spoondust.png", os.path.join(src, "paracetamol", "paracetamol_Icon.png"), spoon_dust, 12),
        ("based_cavecandy.png", os.path.join(src, "donut", "Donut_Icon.png"), cave_candy, 13),
    ]
    for name, path, make, seed in jobs:
        if not os.path.exists(path):
            raise SystemExit("missing source icon: " + path)
        save(make(path, np.random.default_rng(seed)), os.path.join(out, name))


if __name__ == "__main__":
    main()
