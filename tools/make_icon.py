# Draws the JumpShip logo: an app tile leaping from a heeling old ship to a new one under full sail.
# Output: assets/jumpship.png (256 px) and assets/jumpship.ico (16-256 px).
import math, os
from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
S = 1024
K = S / 240  # same coordinates as the card's SVG

im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(im)
P = lambda *xy: [(x * K, y * K) for x, y in xy]
W = lambda w: round(w * K)

d.ellipse([W(12), W(12), W(228), W(228)], fill=(10, 22, 44, 255))
art = Image.new("RGBA", (S, S), (0, 0, 0, 0))
a = ImageDraw.Draw(art)
a.rectangle([0, W(172), S, S], fill=(10, 32, 64, 255))
# old ship, going down by the stern
a.line(P((62, 148), (50, 84)), fill=(143, 163, 191, 255), width=W(4))
a.polygon(P((56, 90), (66, 140), (92, 134)), fill=(110, 128, 156, 255))
a.polygon(P((20, 156), (104, 140), (98, 172), (36, 184)), fill=(112, 80, 52, 255))
# new ship, upright
a.line(P((172, 150), (172, 62)), fill=(232, 226, 208, 255), width=W(4))
a.polygon(P((178, 66), (178, 138), (214, 138)), fill=(232, 226, 208, 255))
a.polygon(P((166, 78), (166, 138), (138, 138)), fill=(200, 192, 170, 255))
a.polygon(P((126, 146), (222, 146), (206, 178), (140, 178)), fill=(196, 150, 96, 255))
for k, y in enumerate((178, 196, 212)):
    pts = [(x, y * K + 14 * math.sin(x / 55.0 + k)) for x in range(0, S + 10, 8)]
    a.line(pts, fill=(0, 229, 255, 230 - k * 70), width=W(4 - k * .8))
mask = Image.new("L", (S, S), 0)
ImageDraw.Draw(mask).ellipse([W(18), W(18), W(222), W(222)], fill=255)
im.paste(art, (0, 0), Image.composite(art.split()[3], Image.new("L", (S, S), 0), mask))
d = ImageDraw.Draw(im)
# the leap
for i in range(7):
    t = math.radians(200 + i * 17)
    x, y = 112 + 50 * math.cos(t), 100 + 56 * math.sin(t)
    if i < 4:
        d.ellipse([W(x - 2.6), W(y - 2.6), W(x + 2.6), W(y + 2.6)], fill=(255, 181, 71, 255))
tile = Image.new("RGBA", (W(60), W(60)), (0, 0, 0, 0))
t = ImageDraw.Draw(tile)
t.rounded_rectangle([W(10), W(10), W(50), W(50)], radius=W(9), fill=(255, 181, 71, 255), outline=(255, 232, 196, 255), width=W(2.5))
for x in (18, 32):
    for y in (18, 32):
        t.rounded_rectangle([W(x), W(y), W(x + 10), W(y + 10)], radius=W(2), fill=(6, 13, 27, 255))
im.alpha_composite(tile.rotate(-14, resample=Image.BICUBIC), (W(90), W(22)))
d.ellipse([W(12), W(12), W(228), W(228)], outline=(0, 229, 255, 255), width=W(6))

os.makedirs(os.path.join(ROOT, "assets"), exist_ok=True)
big = im.resize((256, 256), Image.LANCZOS)
big.save(os.path.join(ROOT, "assets", "jumpship.png"))
big.save(os.path.join(ROOT, "assets", "jumpship.ico"), sizes=[(n, n) for n in (16, 24, 32, 48, 64, 128, 256)])
