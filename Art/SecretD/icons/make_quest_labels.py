# The labels of the three jars of Mr. Vance's hidden quest, in the shelf atlas' own handwriting (Unity/CursedShaders/
# Assets/SecretD/corner/jar_labels.png, 1995-2024): 1997 and 2003 are cut from the atlas, 1994 is the 1995 cell with its
# "5" replaced by the "4" of 2004. Usage: make_quest_labels.py <jar_labels.png> <out dir>
from PIL import Image
import sys

src, outdir = sys.argv[1], sys.argv[2]
im = Image.open(src).convert("RGBA")
W, H = im.size
cw, ch = W / 6, H / 5

def cell(year):
    i = year - 1995
    c, r = i % 6, i // 6
    return im.crop((round(c * cw), round(r * ch), round((c + 1) * cw), round((r + 1) * ch)))

def ink(p):
    r, g, b, a = p
    return b - r > -70

base = cell(1995).copy()
four = cell(2004)
x0, x1, y0, y1 = 58, 80, 16, 68
bp, fp = base.load(), four.load()
# erase the 5: every ink pixel takes the colour of the nearest paper pixel to its left or right on the same row
for y in range(y0, y1):
    for x in range(x0, x1):
        if ink(bp[x, y]):
            for d in range(1, 20):
                for xx in (x - d, x + d):
                    if 0 <= xx < base.width and not ink(bp[xx, y]) and not (x0 <= xx < x1):
                        bp[x, y] = bp[xx, y]
                        break
                else:
                    continue
                break
# paint the 4 with its own ink colour, blended by how inky the pixel is
for y in range(y0, y1):
    for x in range(x0, x1):
        r, g, b, a = fp[x, y]
        k = max(0.0, min(1.0, (b - r + 85) / 60.0))
        if k > 0:
            pr, pg, pb, pa = bp[x, y]
            bp[x, y] = (round(pr + (r - pr) * k), round(pg + (g - pg) * k), round(pb + (b - pb) * k), 255)
import os
base.save(os.path.join(outdir, "jar-1994.png"))
cell(1997).save(os.path.join(outdir, "jar-1997.png"))
cell(2003).save(os.path.join(outdir, "jar-2003.png"))
print("labels written to", outdir, base.size)
