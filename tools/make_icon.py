#!/usr/bin/env python3
"""Generates Assets/island.ico (multi-size) — rounded gradient tile with a black 'island' pill."""
import sys
from PIL import Image, ImageDraw, ImageFilter

def tile(size: int) -> Image.Image:
    s = size * 4  # supersample
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    # gradient background
    grad = Image.new("RGBA", (s, s))
    top, bottom = (10, 132, 255), (94, 92, 230)
    for y in range(s):
        t = y / (s - 1)
        c = tuple(int(top[i] + (bottom[i] - top[i]) * t) for i in range(3)) + (255,)
        ImageDraw.Draw(grad).line([(0, y), (s, y)], fill=c)
    mask = Image.new("L", (s, s), 0)
    r = int(s * 0.23)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, s - 1, s - 1], radius=r, fill=255)
    img.paste(grad, (0, 0), mask)
    d = ImageDraw.Draw(img)
    # the island (pill)
    pw, ph = int(s * 0.70), int(s * 0.26)
    x0, y0 = (s - pw) // 2, int(s * 0.37)
    shadow = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle([x0, y0 + s * 0.03, x0 + pw, y0 + ph + s * 0.03], radius=ph // 2, fill=(0, 0, 0, 90))
    shadow = shadow.filter(ImageFilter.GaussianBlur(s * 0.03))
    img = Image.alpha_composite(img, shadow)
    d = ImageDraw.Draw(img)
    d.rounded_rectangle([x0, y0, x0 + pw, y0 + ph], radius=ph // 2, fill=(0, 0, 0, 255))
    # camera dot + activity dot
    cr = int(ph * 0.22)
    cx, cy = x0 + pw - ph // 2, y0 + ph // 2
    d.ellipse([cx - cr, cy - cr, cx + cr, cy + cr], fill=(48, 209, 88, 255))
    bx = x0 + ph // 2
    for i, h in enumerate((0.35, 0.6, 0.45)):
        bw = max(1, int(ph * 0.10))
        bh = int(ph * h)
        xx = bx - bw + i * int(bw * 2.2)
        d.rounded_rectangle([xx, cy - bh // 2, xx + bw, cy + bh // 2], radius=bw // 2, fill=(255, 255, 255, 235))
    return img.resize((size, size), Image.LANCZOS)

out = sys.argv[1]
sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
images = [tile(sz) for sz in sizes]
images[-1].save(out, format="ICO", sizes=[(s, s) for s in sizes], append_images=images[:-1])
images[-1].save(out.replace(".ico", "-256.png"))
print("written", out)
