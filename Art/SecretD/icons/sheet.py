"""Contact sheet of the three cursed icons on a dark slot colour: python sheet.py <icons folder> <out.png>"""
import os
import sys

from PIL import Image

src, out = sys.argv[1], sys.argv[2]
names = ["based_wallsweat.png", "based_spoondust.png", "based_cavecandy.png"]
sheet = Image.new("RGBA", (256 * 3 + 40, 296), (58, 62, 70, 255))
for i, name in enumerate(names):
    icon = Image.open(os.path.join(src, name))
    sheet.paste(icon, (10 + i * 266, 20), icon)
sheet.save(out)
print("wrote", out)
