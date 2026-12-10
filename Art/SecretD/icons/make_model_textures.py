"""Model textures for Mr. Vance's wares, so the shelf, hand and station models look like their icons (make_icons.py).

    python make_model_textures.py <ripped Assets/Texture2D folder> <output folder>

Each texture is the vanilla model texture run through the same treatment as the ware's icon: the same tints, grime,
drips, tape, powder and mould. Writes into the output folder:

    wallsweat-label.png  Motor Oil can label, red turned brown, taped over with WALL SWEAT
    wallsweat-metal.png  can body, dirty brass with drips
    wallsweat-lid.png    can lid, same dirt
    spoondust-foil.png   pill pack foil, yellowed and dusted with powder
    spoondust-pill.png   crumbly pill surface
    cavecandy-donut.png  donut atlas, glaze turned to mould, dough darkened, grit and blooms

Deterministic: every random choice comes from a fixed seed.
"""
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from make_icons import FONT, blend, lum, noise  # noqa: E402


def load(path, size):
    img = Image.open(path).convert("RGBA")
    if img.size != (size, size):
        img = img.resize((size, size), Image.LANCZOS)
    return np.asarray(img).astype(np.float32) / 255.0


def save(arr, path, opaque=True):
    arr = np.clip(arr, 0, 1).copy()
    if opaque:
        arr[..., 3] = 1.0
    Image.fromarray((arr * 255).astype(np.uint8), "RGBA").save(path, optimize=True)
    print("wrote", path, os.path.getsize(path), "bytes")


def big_noise(rng, size, scales, weights):
    """make_icons.noise for any size."""
    out = np.zeros((size, size), np.float32)
    for s, w in zip(scales, weights):
        small = Image.fromarray((rng.random((s, s)) * 255).astype(np.uint8), "L")
        out += np.asarray(small.resize((size, size), Image.BICUBIC)).astype(np.float32) / 255.0 * w
    return out / sum(weights)


def dirt(rgb, rng, strength, tint, size):
    n = big_noise(rng, size, (4, 8, 16, 32, 64, 128), (0.3, 0.25, 0.2, 0.12, 0.08, 0.05))
    return blend(rgb, tint, np.clip((n - 0.45) * 2.6, 0, 1) * strength)


def drip_layer(rng, size, count, x_range, y_start, length, width):
    """Runs from y_start downwards with a bead at the end, in 0..1."""
    layer = Image.new("L", (size, size), 0)
    d = ImageDraw.Draw(layer)
    for _ in range(count):
        x = rng.uniform(*x_range)
        y0 = rng.uniform(*y_start)
        h = rng.uniform(*length)
        w = rng.uniform(*width)
        d.rounded_rectangle([x - w / 2, y0, x + w / 2, y0 + h], radius=w / 2, fill=int(rng.uniform(150, 230)))
        d.ellipse([x - w * 0.9, y0 + h - w * 0.6, x + w * 0.9, y0 + h + w * 1.1], fill=230)
    return np.asarray(layer.filter(ImageFilter.GaussianBlur(size / 320))).astype(np.float32) / 255.0


def sweat_drips(rgb, rng, size):
    s = size / 256
    a = drip_layer(rng, size, 14, (0, size), (0, 30 * s), (40 * s, 150 * s), (2 * s, 5 * s))
    rgb = blend(rgb, (0.20, 0.16, 0.06), a * 0.85)
    a = drip_layer(rng, size, 8, (0, size), (40 * s, 120 * s), (20 * s, 70 * s), (2 * s, 3 * s))
    return blend(rgb, (0.42, 0.36, 0.12), a * 0.85)


def wall_sweat_label(src, rng):
    # The label's text runs up the texture's x axis: its left edge is the top of the can. Turned a quarter clockwise,
    # the texture stands like the can, so the drips run down and the tape reads like the icon's.
    size = 1024
    arr = load(src, size)
    img = Image.fromarray((arr * 255).astype(np.uint8), "RGBA").rotate(-90, expand=True)
    arr = np.asarray(img).astype(np.float32) / 255.0
    rgb = arr[..., :3]
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    red = (r > 0.5) & (g < 0.4) & (b < 0.4)
    rgb[red] = blend(rgb[red], (0.36, 0.30, 0.13), 0.85)
    white = lum(rgb) > 0.75
    rgb[white] = rgb[white] * np.array([0.86, 0.80, 0.60], np.float32)
    dark = (lum(rgb) < 0.3) & ~red

    # The old MOTOR OIL text, one block per printed face: the dark pixels below the drop logo, split at the middle.
    boxes = []
    ys, xs = np.nonzero(dark[295:500])
    for half in (xs < size // 2, xs >= size // 2):
        if half.sum() > 50:
            hx, hy = xs[half], ys[half] + 295
            boxes.append((hx.min(), hy.min(), hx.max(), hy.max()))
    rgb = dirt(rgb, rng, 0.65, (0.24, 0.18, 0.08), size)
    rgb = sweat_drips(rgb, rng, size)
    arr[..., :3] = rgb
    img = Image.fromarray((np.clip(arr, 0, 1) * 255).astype(np.uint8), "RGBA")

    # Masking tape over each old label text, with his writing on it.
    font = ImageFont.truetype(FONT, 60)
    for x0, y0, x1, y1 in boxes:
        cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
        w, h = max(300, (x1 - x0) * 2.1), max(170, (y1 - y0) * 1.5)
        tape = Image.new("RGBA", (int(w), int(h)), (0, 0, 0, 0))
        td = ImageDraw.Draw(tape)
        td.polygon([(8, 12), (w - 8, 4), (w - 4, h - 8), (4, h - 2)], fill=(214, 198, 148, 255))
        for i in range(0, int(w), 14):
            td.line([(i, 4), (i + 6, 0)], fill=(0, 0, 0, 0), width=4)
            td.line([(i, h - 4), (i + 6, h)], fill=(0, 0, 0, 0), width=4)
        td.text((w * 0.08, h * 0.08), "WALL", font=font, fill=(38, 26, 20, 255))
        td.text((w * 0.17, h * 0.47), "SWEAT", font=font, fill=(38, 26, 20, 255))
        tape = tape.rotate(-6, resample=Image.BICUBIC, expand=True)
        img.alpha_composite(tape, (int(cx - tape.width / 2), int(cy - tape.height / 2)))
    print("label text blocks taped:", boxes)
    img = img.rotate(90, expand=True)
    return np.asarray(img).astype(np.float32) / 255.0


def wall_sweat_metal(src, rng, size):
    arr = load(src, size)
    rgb = arr[..., :3]
    # Red paint (the lid) turns the label's brown; bare metal takes a dirty brass tint.
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    red = (r > 0.3) & (g < r * 0.6) & (b < r * 0.6)
    rgb[~red] = rgb[~red] * np.array([0.80, 0.68, 0.42], np.float32)
    rgb[red] = blend(rgb[red], (0.36, 0.30, 0.13), 0.85)
    rgb = dirt(rgb, rng, 0.7, (0.24, 0.18, 0.08), size)
    rgb = sweat_drips(rgb, rng, size)
    arr[..., :3] = rgb
    return arr


def spoon_dust_foil(src, rng):
    size = 512
    arr = load(src, size)
    rgb = arr[..., :3] * np.array([0.78, 0.72, 0.58], np.float32)
    rgb = dirt(rgb, rng, 0.55, (0.22, 0.17, 0.10), size)
    # Powder spilled over the foil: fine specks heaped in drifts.
    layer = Image.new("L", (size, size), 0)
    d = ImageDraw.Draw(layer)
    for _ in range(40):
        cx, cy = rng.uniform(0, size), rng.uniform(0, size)
        sx, sy = rng.uniform(8, 30), rng.uniform(6, 22)
        for _ in range(int(rng.uniform(40, 140))):
            x, y = cx + rng.normal(0, sx), cy + rng.normal(0, sy)
            rad = rng.uniform(0.6, 2.2)
            d.ellipse([x - rad, y - rad, x + rad, y + rad], fill=int(rng.uniform(140, 255)))
    dust = np.asarray(layer.filter(ImageFilter.GaussianBlur(0.6))).astype(np.float32) / 255.0
    arr[..., :3] = blend(rgb, (0.80, 0.77, 0.62), dust * 0.8)
    return arr


def spoon_dust_pill(rng):
    size = 256
    rgb = np.ones((size, size, 3), np.float32)
    n = noise(rng, size, scales=(16, 32, 64, 128), weights=(0.3, 0.3, 0.25, 0.15))
    crumble = blend(rgb, (0.74, 0.70, 0.52), 0.6) * (0.75 + 0.4 * n[..., None])
    arr = np.ones((size, size, 4), np.float32)
    arr[..., :3] = dirt(crumble, rng, 0.35, (0.22, 0.17, 0.10), size)
    return arr


def cave_candy(src, rng):
    size = 512
    arr = load(src, size)
    rgb = arr[..., :3]
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    # The atlas has pink glaze, orange dough and a grey unused background.
    grey = (np.abs(r - g) < 0.04) & (np.abs(g - b) < 0.04)
    dough = (r > g + 0.08) & (g > b + 0.12) & ~grey
    glaze = ~grey & ~dough
    n = big_noise(rng, size, (4, 8, 16, 32, 64), (0.35, 0.25, 0.2, 0.12, 0.08))
    mould = blend(np.broadcast_to(np.array([0.42, 0.46, 0.34], np.float32), rgb.shape).copy(), (0.20, 0.24, 0.16), np.clip(n * 1.4 - 0.2, 0, 1))
    shade = (lum(rgb) / np.maximum(lum(rgb)[glaze].mean(), 1e-3))[..., None]
    rgb[glaze] = (mould * np.clip(shade, 0.4, 1.3))[glaze]
    rgb[dough] = rgb[dough] * np.array([0.55, 0.45, 0.32], np.float32)
    arr[..., :3] = rgb
    # Grit and chips of tooth pressed into the glaze where the sprinkles were.
    chips = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    cd = ImageDraw.Draw(chips)
    gys, gxs = np.nonzero(glaze)
    for k in range(260):
        i = rng.integers(len(gxs))
        x, y = gxs[i], gys[i]
        if k < 50:
            cd.polygon([(x + rng.uniform(-4, 4), y + rng.uniform(-4, 4)) for _ in range(4)], fill=(232, 222, 182, 255))
        else:
            rad = rng.uniform(0.9, 2.0)
            cd.ellipse([x - rad, y - rad, x + rad, y + rad], fill=(26, 20, 14, 255))
    ca = np.asarray(chips).astype(np.float32) / 255.0
    arr[..., :3] = arr[..., :3] * (1 - ca[..., 3:4]) + ca[..., :3] * ca[..., 3:4]
    arr[..., :3] = dirt(arr[..., :3], rng, 0.5, (0.16, 0.14, 0.09), size) * (~grey)[..., None] + arr[..., :3] * grey[..., None]
    # Fuzzy mould blooms on the glaze.
    layer = Image.new("L", (size, size), 0)
    d = ImageDraw.Draw(layer)
    for _ in range(50):
        i = rng.integers(len(gxs))
        rad = rng.uniform(6, 16)
        d.ellipse([gxs[i] - rad, gys[i] - rad, gxs[i] + rad, gys[i] + rad], fill=int(rng.uniform(150, 230)))
    bloom = np.asarray(layer.filter(ImageFilter.GaussianBlur(3.5))).astype(np.float32) / 255.0 * glaze
    arr[..., :3] = blend(arr[..., :3], (0.78, 0.82, 0.68), bloom * 0.75)
    return arr


def main():
    src, out = sys.argv[1], sys.argv[2]
    os.makedirs(out, exist_ok=True)

    def path(name):
        p = os.path.join(src, name)
        if not os.path.exists(p):
            raise SystemExit("missing source texture: " + p)
        return p

    save(wall_sweat_label(path("Metal cannister_Label_BaseColor.png"), np.random.default_rng(21)), os.path.join(out, "wallsweat-label.png"))
    save(wall_sweat_metal(path("Metal cannister_Metal_BaseColor.png"), np.random.default_rng(22), 512), os.path.join(out, "wallsweat-metal.png"))
    save(wall_sweat_metal(path("Metal cannister_Lid_BaseColor.png"), np.random.default_rng(23), 256), os.path.join(out, "wallsweat-lid.png"))
    save(spoon_dust_foil(path("Round pill pack_Metal_BaseColor.png"), np.random.default_rng(24)), os.path.join(out, "spoondust-foil.png"))
    save(spoon_dust_pill(np.random.default_rng(25)), os.path.join(out, "spoondust-pill.png"))
    save(cave_candy(path("donut tex_Base_Color.png"), np.random.default_rng(26)), os.path.join(out, "cavecandy-donut.png"))


if __name__ == "__main__":
    main()
