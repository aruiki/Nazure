"""Draws the person's letters (every other one) next to synthetic ones, to see where synth.py is off.

    python tools/compare_synth.py <user data folder> <out.png>
"""
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont

import personalize as ps
import synth

KINDS = ["letterD", "letterC", "letterX", "chevronLeft", "chevronRight", "letterV"]
NAMES = {"letterD": "D", "chevronLeft": "＜", "chevronRight": "＞", "letterC": "C", "letterV": "V", "letterX": "X"}
W = 140


def main():
    att = ps.load_attempts(sys.argv[1])
    font = ImageFont.truetype("C:/Windows/Fonts/YuGothM.ttc", 15)
    img = Image.new("RGB", (W * 6 + 90, W * 12 + 10), "white")
    d = ImageDraw.Draw(img)

    def draw(ox, oy, x, y, t):
        sz = max(np.ptp(x), np.ptp(y), 1); k = (W - 24) / sz
        px = ox + 12 + (x - x.min()) * k + (W - 24 - np.ptp(x) * k) / 2
        py = oy + 12 + (y - y.min()) * k + (W - 24 - np.ptp(y) * k) / 2
        for j in range(1, len(px)):
            a = (t[j] - t[0]) / max(t[-1] - t[0], 1)
            d.line([(px[j - 1], py[j - 1]), (px[j], py[j])], fill=(int(40 + 180 * (1 - a)), int(90 * (1 - a)), int(200 * a + 40)), width=2)
        d.ellipse([px[0] - 4, py[0] - 4, px[0] + 4, py[0] + 4], outline="green", width=2)
        d.ellipse([px[-1] - 4, py[-1] - 4, px[-1] + 4, py[-1] + 4], fill="red")

    rng = np.random.default_rng(2)
    for r, kd in enumerate(KINDS):
        for half, lab in [(0, "あなた"), (1, "合成")]:
            oy = (r * 2 + half) * W + 5
            d.text((5, oy + W // 2 - 10), f"{NAMES[kd]} {lab}", fill="black", font=font)
            if half == 0:
                for c, (l, t, x, y, s) in enumerate([a for a in att if a[0] == kd][::2][:6]):
                    e = ps.letter_end(t, x, y, s)
                    sel = (t >= t[e] - 1200) & (t <= t[e])
                    draw(90 + c * W, oy, x[sel], y[sel], t[sel])
            else:
                for c in range(6):
                    t, x, y = synth.gesture(kd, rng)
                    draw(90 + c * W, oy, x.astype(float), y.astype(float), t.astype(float))
    for i in range(1, 12):
        d.line([(0, i * W + 5), (W * 6 + 90, i * W + 5)], fill="#ddd")
    img.save(sys.argv[2])


if __name__ == "__main__":
    main()
