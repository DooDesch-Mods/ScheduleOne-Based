"""Draws the brewery's one picture: the bottle's label (left top), the barrel's brand (right top), the recipe (left bottom)
and the thermometer's dial (right bottom).

    python Art/Brewery/pictures.py <out.png>
"""
import importlib.util
import math
import os
import random
import sys

from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("make_models", os.path.join(HERE, "..", "..", "Assets", "barn", "make_models.py"))
mm = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(mm)

INK, BLOOD, BURNT = (30, 20, 17, 255), (112, 26, 20, 255), (24, 13, 8, 255)


def shaky(draw, points, fill, width, r):
    """A line drawn by hand: short pieces that wander."""
    for a, b in zip(points, points[1:]):
        steps = max(2, int(math.hypot(b[0] - a[0], b[1] - a[1]) / 9))
        last = a
        for k in range(1, steps + 1):
            t = k / steps
            p = (a[0] + (b[0] - a[0]) * t + r.uniform(-1.4, 1.4), a[1] + (b[1] - a[1]) * t + r.uniform(-1.4, 1.4))
            w = width + r.uniform(-1.2, 1.2)
            draw.line([last, p], fill=fill, width=max(1, int(round(w))))
            draw.ellipse([p[0] - w / 2, p[1] - w / 2, p[0] + w / 2, p[1] + w / 2], fill=fill)
            last = p


def dial(size):
    """Cold on the lower left, hot on the lower right; the green is where the boil belongs. The needle turns 270 degrees."""
    over = 3
    n = size * over
    image = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    draw = ImageDraw.Draw(image)
    c = n / 2
    draw.ellipse((n * .012, n * .012, n * .988, n * .988), fill=(236, 226, 200, 255))
    # On the picture the angle runs clockwise from three o'clock; the scale starts at 135 degrees.
    at = lambda t: 135 + 270 * t
    band = lambda r0, a, b, colour, wide: draw.arc((c - r0, c - r0, c + r0, c + r0), at(a), at(b), fill=colour, width=int(wide))
    band(n * .400, 0, .62, (126, 156, 170, 255), n * .075)
    band(n * .400, .62, .80, (62, 148, 58, 255), n * .105)
    band(n * .400, .80, 1, (196, 44, 30, 255), n * .075)
    for k in range(41):
        t, long = k / 40, k % 5 == 0
        a = math.radians(at(t))
        r0, r1 = n * (.250 if long else .285), n * .325
        draw.line([(c + math.cos(a) * r0, c + math.sin(a) * r0), (c + math.cos(a) * r1, c + math.sin(a) * r1)], fill=INK, width=int(n * (.013 if long else .006)))
    draw.text((c, n * .665), "1971", font=mm.font(int(n * .085)), fill=BLOOD, anchor="mm")
    draw.ellipse((n * .012, n * .012, n * .988, n * .988), outline=(120, 100, 66, 255), width=int(n * .010))
    return image.resize((size, size), Image.LANCZOS)


def picture():
    size = 1024
    r = random.Random(71)
    image = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    half = size // 2
    label = mm.paper(half, half, 11).convert("RGBA")
    draw = ImageDraw.Draw(label)
    for inset, wide in ((14, 5), (26, 2)):
        shaky(draw, [(inset, inset), (half - inset, inset), (half - inset, half - inset), (inset, half - inset), (inset, inset)], INK, wide, r)
    draw.text((half / 2, 98), "LAST RITES", font=mm.font(74), fill=INK, anchor="mm")
    # An ear of rye that hangs like an inverted cross.
    x, y0, y1 = half / 2, 160, 392
    shaky(draw, [(x, y0), (x, y1)], BLOOD, 11, r)
    shaky(draw, [(x - 62, y1 - 66), (x + 62, y1 - 66)], BLOOD, 11, r)
    for k in range(6):
        y = y0 + 10 + k * 21
        for s in (-1, 1):
            shaky(draw, [(x, y + 14), (x + s * 27, y - 6)], BLOOD, 8, r)
    for a in range(12):
        t = a / 12 * 2 * math.pi
        cx, cy = x + math.cos(t) * 150, 270 + math.sin(t) * 104
        shaky(draw, [(cx, cy), (cx + math.cos(t) * 26, cy + math.sin(t) * 20)], INK, 3, r)
    draw.text((half / 2, 446), "BREWED 1971", font=mm.font(44), fill=INK, anchor="mm")
    image.paste(label, (0, 0))
    brand = Image.new("RGBA", (half, half), (0, 0, 0, 0))
    draw = ImageDraw.Draw(brand)
    draw.ellipse((18, 18, half - 18, half - 18), outline=BURNT, width=12)
    draw.ellipse((44, 44, half - 44, half - 44), outline=BURNT, width=4)
    shaky(draw, [(half / 2, 96), (half / 2, 340)], BURNT, 20, r)
    shaky(draw, [(half / 2 - 70, 276), (half / 2 + 70, 276)], BURNT, 20, r)
    draw.text((half / 2 - 118, 196), "19", font=mm.font(96), fill=BURNT, anchor="mm")
    draw.text((half / 2 + 118, 196), "71", font=mm.font(96), fill=BURNT, anchor="mm")
    draw.text((half / 2, 398), "LAST RITES", font=mm.font(50), fill=BURNT, anchor="mm")
    image.paste(brand, (half, 0))
    sheet = mm.paper(int(size * .36), half, 23).convert("RGBA")
    draw = ImageDraw.Draw(sheet)
    w = sheet.width
    draw.text((w / 2, 40), "Last Rites", font=mm.font(48), fill=INK, anchor="mm")
    shaky(draw, [(40, 72), (w - 40, 72)], BLOOD, 3, r)
    lines = ("8 ears of the black", "grind. no lumps", "water to the rivets", "stir till it sings", "boil. NOT over!", "one day in the barrel", "hammer in the tap")
    for k, line in enumerate(lines):
        y = 106 + k * 43
        draw.text((62, y), line, font=mm.font(25), fill=INK, anchor="lm")
        shaky(draw, [(30, y - 6), (38, y + 6), (50, y - 10)], BLOOD, 3, r)
    draw.text((w / 2, 432), "drink with bread.", font=mm.font(27), fill=BLOOD, anchor="mm")
    draw.text((w / 2, 470), "never alone.  V.", font=mm.font(27), fill=BLOOD, anchor="mm")
    for _ in range(3):
        a, b, q = r.randint(20, w - 60), r.randint(80, half - 60), r.randint(16, 34)
        ring = Image.new("RGBA", sheet.size, (0, 0, 0, 0))
        ImageDraw.Draw(ring).ellipse((a, b, a + q * 2, b + q * 2), outline=(74, 44, 20, 90), width=5)
        sheet = Image.alpha_composite(sheet, ring)
    image.paste(sheet, (0, half))
    image.paste(dial(half), (half, half))
    return image


if __name__ == "__main__":
    picture().save(sys.argv[1])
