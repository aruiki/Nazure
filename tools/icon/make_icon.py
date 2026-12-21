"""Draws the app icon (a blue square with the white zigzag the tray icon uses) at every size Windows asks for.

    python tools/icon/make_icon.py src/Nazure/app.ico
"""
import sys

from PIL import Image, ImageDraw

BLUE = (0, 95, 184, 255)
ZIGZAG = [(4, 23), (9, 8), (14, 24), (19, 8), (24, 24), (28, 11)]  # same as the tray icon, on a 32 grid


def draw(size):
    k = 8  # draw large, then shrink, for smooth edges
    S = size * k
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    pad = S * 0.04
    d.rounded_rectangle([pad, pad, S - pad, S - pad], radius=S * 0.22, fill=BLUE)
    inner = S * 0.62
    off = (S - inner) / 2
    pts = [(off + x / 32 * inner, off + (y - 0.5) / 32 * inner) for x, y in ZIGZAG]
    w = max(S * 0.085, 1.6 * k)
    d.line(pts, fill=(255, 255, 255, 255), width=int(w), joint="curve")
    for x, y in (pts[0], pts[-1]):
        d.ellipse([x - w / 2, y - w / 2, x + w / 2, y + w / 2], fill=(255, 255, 255, 255))
    return img.resize((size, size), Image.LANCZOS)


if __name__ == "__main__":
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    imgs = [draw(s) for s in sizes]
    imgs[-1].save(sys.argv[1], format="ICO", sizes=[(s, s) for s in sizes], append_images=imgs[:-1])
    imgs[-1].save(sys.argv[1].rsplit(".", 1)[0] + "-256.png")
    print(sys.argv[1])
