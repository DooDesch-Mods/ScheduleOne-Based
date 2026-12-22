# Paints the textures of the motel trip's rooms (bathroom, birthday, Benji's shop). Usage:
#   python Art/SecretD/motel/motel_tex.py
# Every texture tiles; one tile covers the metres named in TILE, which build_motel.py lays its UVs by.
import os
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.abspath(os.path.join(HERE, "..", "..", "..", "Unity", "CursedShaders", "Assets", "SecretD", "motel"))
N = 1024


def rerank(a):
    flat = a.ravel()
    r = np.empty(flat.size, np.float32)
    r[np.argsort(flat, kind="stable")] = np.linspace(0, 1, flat.size, dtype=np.float32)
    return r.reshape(a.shape)


def noise(sx, sy=None, seed=0, n=N):
    """Periodic noise, evenly spread over 0..1; sx and sy are the blur in texels along the columns and rows."""
    sy = sx if sy is None else sy
    w = np.random.default_rng(seed).standard_normal((n, n)).astype(np.float32)
    f = np.fft.rfft2(w)
    fy, fx = np.fft.fftfreq(n)[:, None], np.fft.rfftfreq(n)[None, :]
    f *= np.exp(-2 * np.pi ** 2 * ((sx * fx) ** 2 + (sy * fy) ** 2))
    return rerank(np.fft.irfft2(f, s=(n, n)).astype(np.float32))


def fbm(base, octaves=5, seed=0, stretch=1.0):
    total = np.zeros((N, N), np.float32)
    amp = 1.0
    for o in range(octaves):
        s = max(base / 2 ** o, .6)
        total += amp * noise(s * stretch, s, seed + 17 * o)
        amp *= .55
    return rerank(total)


def step(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def vein(base, width, seed):
    """Thin lines along the middle level of a noise, 1 on the line."""
    return 1 - step(0, width, np.abs(fbm(base, 3, seed) - .5))


def C(*rgb):
    return np.array(rgb, np.float32) / 255


def paint(rgb, colour, k):
    return rgb + (np.asarray(colour, np.float32) - rgb) * np.clip(k, 0, 1)[..., None]


def fill(colour):
    return np.ones((N, N, 3), np.float32) * colour


def save(name, rgb, height=None, metres=1.0):
    Image.fromarray((np.clip(rgb, 0, 1) * 255 + .5).astype(np.uint8)).save(os.path.join(OUT, name + "_albedo.png"), optimize=True)
    if height is not None:
        texel = metres / N
        dx = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) / (2 * texel)
        # Rows run downwards, v upwards.
        dy = (np.roll(height, 1, 0) - np.roll(height, -1, 0)) / (2 * texel)
        n = np.stack([-dx, -dy, np.ones_like(height)], -1)
        n /= np.linalg.norm(n, axis=-1, keepdims=True)
        Image.fromarray(((n * .5 + .5) * 255 + .5).astype(np.uint8)).save(os.path.join(OUT, name + "_normal.png"), optimize=True)
    print("TEX", name, "mean", np.round(rgb.reshape(-1, 3).mean(0), 2))


def drips(seed, amount=.62):
    """Runs of dirt: streaks longer than wide."""
    return step(amount, 1, noise(5, 90, seed)) * step(.25, .8, noise(60, 60, seed + 1))


def tile():
    # 8 x 8 tiles on 1.2 m.
    k = N // 8
    y, x = np.mgrid[0:N, 0:N]
    ex, ey = np.minimum(x % k, k - 1 - x % k), np.minimum(y % k, k - 1 - y % k)
    edge = np.minimum(ex, ey) + (noise(6, seed=4) - .5) * 2
    face = step(3, 6, edge)
    r = np.random.default_rng(12)
    shade = r.uniform(-1, 1, (8, 8))[y // k, x // k]
    rgb = fill(C(176, 182, 160)) * (1 + .05 * shade)[..., None]
    gone = r.uniform(0, 1, (8, 8)) < .05
    crack = np.where(r.uniform(0, 1, (8, 8))[y // k, x // k] < .22, vein(70, .012, 31), 0)
    grime = fbm(130, 5, 40)
    rgb = paint(rgb, C(108, 98, 58), .75 * step(.45, 1, grime))
    rgb = paint(rgb, C(92, 52, 24), .85 * drips(60))
    rgb = paint(rgb, C(64, 14, 10), .8 * drips(70, .86))
    # Dirt gathers along the joints.
    rgb = paint(rgb, C(70, 62, 38), .6 * (1 - step(4, 20 + 14 * noise(20, seed=8), edge)))
    rgb = paint(rgb, C(24, 20, 14), .9 * crack)
    rgb = paint(rgb, C(34, 30, 22), 1 - face)
    hole = gone[y // k, x // k] * face
    rgb = paint(rgb, C(66, 58, 46) * (.7 + .6 * fbm(6, 3, 77))[..., None], hole)
    height = .0022 * step(2, 9, edge) - .0012 * crack - .004 * hole + .0002 * fbm(8, 3, 3) * hole
    save("motel_tile", rgb, height, 1.2)


def enamel():
    rgb = fill(C(206, 200, 180))
    rgb = paint(rgb, C(160, 142, 92), .7 * step(.4, 1, fbm(120, 5, 101)))
    rgb = paint(rgb, C(112, 60, 24), .85 * drips(105, .55))
    rgb = paint(rgb, C(48, 30, 18), .7 * drips(109, .8))
    chips = step(.93, .945, fbm(26, 4, 120))
    ring = step(.905, .93, fbm(26, 4, 120)) * (1 - chips)
    rgb = paint(rgb, C(116, 62, 28), ring)
    rgb = paint(rgb, C(40, 28, 24), chips)
    hair = vein(90, .006, 130) * step(.5, .9, noise(80, seed=131))
    rgb = paint(rgb, C(60, 46, 34), .7 * hair)
    save("motel_enamel", rgb, -.0012 * chips - .0003 * hair + .0006 * fbm(60, 3, 6), 1.0)


def broth():
    swirl = fbm(70, 5, 201, 2.2)
    rgb = fill(C(16, 11, 8))
    rgb = paint(rgb, C(58, 34, 14), .75 * step(.55, 1, swirl))
    rgb = paint(rgb, C(42, 48, 18), .6 * step(.65, 1, fbm(50, 4, 210)))
    fat = step(.90, .93, fbm(18, 2, 220))
    rim = step(.87, .90, fbm(18, 2, 220)) * (1 - fat)
    rgb = paint(rgb, C(120, 96, 46), .75 * fat)
    rgb = paint(rgb, C(172, 146, 88), .7 * rim)
    rgb = paint(rgb, C(70, 10, 8), .7 * vein(80, .02, 230) * step(.4, .8, noise(90, seed=231)))
    save("motel_broth", rgb, .004 * fbm(44, 4, 240) + .0012 * (fat + rim), 1.0)


def meat():
    # Minced meat: worms of flesh with fat between them.
    worms = np.abs(fbm(13, 2, 301) - .5) * 2
    ridge = 1 - step(0, .5, worms)
    rgb = fill(C(136, 22, 20))
    rgb = paint(rgb, C(190, 58, 48), step(.3, 1, ridge) * .8)
    rgb = paint(rgb, C(54, 6, 10), step(.55, 1, worms))
    rgb = paint(rgb, C(86, 14, 30), .7 * step(.55, 1, fbm(80, 4, 310)))
    fat = step(.8, .86, fbm(15, 3, 320, 1.8))
    rgb = paint(rgb, C(222, 186, 150), .9 * fat)
    rgb = paint(rgb, C(66, 30, 66), .8 * vein(60, .012, 330))
    save("motel_meat", rgb, .0035 * ridge + .0012 * fat, .3)


def icing():
    rgb = fill(C(214, 184, 140))
    rgb = paint(rgb, C(178, 138, 72), .8 * step(.45, 1, fbm(70, 5, 401)))
    rgb = paint(rgb, C(150, 26, 22), .9 * step(.74, .95, fbm(40, 4, 410, .4)))
    rgb = paint(rgb, C(108, 118, 52), .55 * step(.8, 1, fbm(60, 4, 420)))
    rgb = paint(rgb, C(120, 20, 24), .6 * vein(70, .012, 430))
    save("motel_icing", rgb, .0016 * fbm(22, 4, 440), .3)


def balloon():
    rgb = fill(C(196, 122, 104))
    rgb = paint(rgb, C(226, 164, 138), .8 * step(.45, 1, fbm(110, 4, 501)))
    rgb = paint(rgb, C(142, 44, 46), .7 * step(.6, 1, fbm(60, 4, 510)))
    big, small = vein(120, .014, 520), vein(46, .012, 530) * step(.35, .8, noise(70, seed=531))
    rgb = paint(rgb, C(70, 40, 84), .85 * big)
    rgb = paint(rgb, C(140, 20, 32), .7 * small)
    save("motel_balloon", rgb, .0022 * vein(120, .05, 520) + .0008 * small + .0005 * fbm(5, 2, 540), .5)


def paper():
    # Party paper: diagonal stripes, faded, crumpled and stained.
    y, x = np.mgrid[0:N, 0:N]
    band = ((x + y) // (N // 8)) % 4
    colours = np.array([C(150, 34, 32), C(206, 192, 156), C(40, 92, 88), C(206, 192, 156)])
    rgb = colours[band] * (.86 + .14 * fbm(40, 5, 601))[..., None]
    rgb = paint(rgb, C(112, 82, 44), .7 * step(.55, 1, fbm(110, 5, 610)))
    rgb = paint(rgb, C(66, 10, 8), .9 * step(.9, .93, fbm(40, 5, 620)))
    crease = vein(80, .02, 630)
    rgb = paint(rgb, C(222, 212, 184), .4 * crease)
    save("motel_paper", rgb, .001 * fbm(50, 4, 640) + .0006 * crease, .4)


def cloth():
    rgb = fill(C(188, 180, 154))
    r = np.random.default_rng(7)
    dots = Image.new("RGB", (N, N))
    mask = Image.new("L", (N, N))
    d, m = ImageDraw.Draw(dots), ImageDraw.Draw(mask)
    for _ in range(150):
        cx, cy, q = r.integers(0, N), r.integers(0, N), r.integers(7, 14)
        colour = [(150, 40, 38), (44, 98, 92), (176, 132, 44), (86, 60, 104)][r.integers(0, 4)]
        for ox in (-N, 0, N):
            for oy in (-N, 0, N):
                box = [cx + ox - q, cy + oy - q, cx + ox + q, cy + oy + q]
                d.ellipse(box, fill=colour)
                m.ellipse(box, fill=235)
    k = np.asarray(mask, np.float32) / 255 * (.5 + .5 * fbm(8, 4, 701))
    rgb = rgb + (np.asarray(dots, np.float32) / 255 - rgb) * k[..., None]
    rgb = paint(rgb, C(116, 88, 48), .7 * step(.5, 1, fbm(120, 5, 710)))
    spill = fbm(90, 5, 720)
    rgb = paint(rgb, C(74, 10, 10), .9 * step(.86, .88, spill))
    rgb = paint(rgb, C(110, 40, 26), .6 * step(.82, .86, spill) * (1 - step(.86, .88, spill)))
    save("motel_cloth", rgb, .0012 * fbm(60, 4, 730) + .0002 * noise(1.2, seed=740), 1.0)


def curtain():
    # The bottom of the picture is the curtain's hem: the mould climbs from there.
    v = 1 - (np.arange(N)[:, None] + .5) / N * np.ones((1, N))
    rgb = fill(C(170, 172, 146))
    rgb = paint(rgb, C(128, 116, 72), .6 * step(.4, 1, fbm(130, 5, 801)))
    mould = step(.55, .8, fbm(26, 5, 810) * .65 + .62 * (1 - v) ** 1.4)
    rgb = paint(rgb, C(34, 38, 26), .92 * mould)
    rgb = paint(rgb, C(76, 92, 48), .5 * step(.5, .62, fbm(26, 5, 810) * .65 + .62 * (1 - v) ** 1.4) * (1 - mould))
    hand = step(.9, .93, fbm(60, 5, 820))
    rgb = paint(rgb, C(84, 14, 12), .85 * hand)
    save("motel_curtain", rgb, .0008 * fbm(70, 4, 830), 1.7)


def flesh():
    rgb = fill(C(170, 140, 122))
    rgb = paint(rgb, C(124, 100, 112), .75 * step(.45, 1, fbm(110, 5, 901)))
    rgb = paint(rgb, C(134, 132, 92), .55 * step(.6, 1, fbm(70, 4, 910)))
    rgb = paint(rgb, C(132, 40, 44), .6 * step(.7, 1, fbm(40, 4, 920)))
    rgb = paint(rgb, C(74, 50, 92), .75 * vein(90, .014, 930))
    lines = vein(16, .05, 940)
    rgb = paint(rgb, C(96, 66, 62), .35 * lines)
    save("motel_flesh", rgb, -.0004 * lines + .0008 * vein(90, .05, 930) + .0006 * fbm(30, 3, 950), .15)


def letters():
    # The bunting's flags: 8 x 2 fields, one hand-painted letter each, the last two stay empty.
    text = "HAPPYBIRTHDAY"
    w, h = N, N // 2
    y, x = np.mgrid[0:h, 0:w]
    cell = N // 8
    base = np.array([C(196, 182, 146), C(138, 40, 36), C(48, 92, 88), C(172, 132, 52)])[(x // cell + 2 * (y // (h // 2))) % 4]
    wear = fbm(50, 5, 1001)[:h, :w]
    rgb = base * (.82 + .18 * fbm(12, 4, 1002)[:h, :w])[..., None]
    mask = Image.new("L", (w, h))
    font = ImageFont.truetype("C:/Windows/Fonts/impact.ttf", 104)
    for i, letter in enumerate(text):
        glyph = Image.new("L", (cell, h // 2))
        ImageDraw.Draw(glyph).text((cell / 2, 78), letter, 255, font, anchor="mm")
        mask.paste(glyph.rotate([4, -6, 3, 8, -4][i % 5], center=(cell / 2, 78)), (i % 8 * cell, i // 8 * (h // 2)))
    k = np.asarray(mask, np.float32) / 255 * step(.06, .2, fbm(7, 4, 1010)[:h, :w])
    rgb = paint(rgb, C(24, 16, 14), .93 * k)
    rgb = paint(rgb, C(112, 82, 44), .65 * step(.6, 1, wear))
    rgb = paint(rgb, C(74, 10, 10), .85 * step(.92, .94, wear))
    save("motel_letters", rgb)


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    jobs = [tile, enamel, broth, meat, icing, balloon, paper, cloth, curtain, flesh, letters]
    for job in jobs:
        if len(sys.argv) < 2 or job.__name__ in sys.argv[1:]:
            job()
