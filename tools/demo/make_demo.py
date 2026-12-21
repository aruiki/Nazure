"""Draws the README's moving picture (docs/demo.gif): text is selected, the cursor draws C (copy),
moves and draws V (paste), then draws < (undo). The faint line only shows the motion; the real app
draws no line, only the small label next to the cursor.

    python tools/demo/make_demo.py docs/demo.gif
"""
import math
import sys

from PIL import Image, ImageDraw, ImageFont

W, H = 720, 360
FPS = 25
BG = (243, 243, 243)
BLUE = (0, 95, 184)
FONT = "C:/Windows/Fonts/YuGothM.ttc"
FONT_B = "C:/Windows/Fonts/YuGothB.ttc"


def ease(u):
    return u * u * (3 - 2 * u)


def shape(kind, cx, cy, s):
    """Points of a motion around (cx, cy), size s, in drawing order."""
    pts = []
    if kind == "C":
        for i in range(41):
            a = math.radians(-40 - 280 * i / 40)
            pts.append((cx + s * 0.5 * math.cos(a), cy + s * 0.55 * math.sin(a)))
    elif kind == "V":
        pts = [(cx - s * 0.4, cy - s * 0.5), (cx, cy + s * 0.5), (cx + s * 0.4, cy - s * 0.5)]
    elif kind == "<":
        pts = [(cx + s * 0.4, cy - s * 0.45), (cx - s * 0.4, cy), (cx + s * 0.4, cy + s * 0.45)]
    return even(pts, 40)


def even(p, n):
    d = [0.0]
    for a, b in zip(p, p[1:]):
        d.append(d[-1] + math.dist(a, b))
    out, j = [], 1
    for k in range(n):
        t = d[-1] * k / (n - 1)
        while j < len(p) - 1 and d[j] < t:
            j += 1
        seg = d[j] - d[j - 1] or 1
        f = (t - d[j - 1]) / seg
        out.append((p[j - 1][0] + (p[j][0] - p[j - 1][0]) * f, p[j - 1][1] + (p[j][1] - p[j - 1][1]) * f))
    return out


def cursor(d, x, y):
    arrow = [(0, 0), (0, 17), (4, 13), (7, 20), (10, 19), (7, 12), (12, 12)]
    pts = [(x + a, y + b) for a, b in arrow]
    d.polygon(pts, fill="white", outline="black")


def toast(img, x, y, text, alpha):
    if alpha <= 0:
        return
    f = ImageFont.truetype(FONT_B, 17)
    layer = Image.new("RGBA", img.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    tw = d.textlength(text, font=f)
    box = [x + 22, y + 14, x + 22 + tw + 24, y + 14 + 34]
    d.rounded_rectangle(box, radius=8, fill=(32, 32, 32, int(235 * alpha)))
    d.text((box[0] + 12, box[1] + 6), text, font=f, fill=(255, 255, 255, int(255 * alpha)))
    img.alpha_composite(layer)


def scene_frames():
    """Yields (state) per frame: a small script of what happens."""
    script = []
    hold = lambda n, **k: script.extend([dict(k)] * n)
    # 1: the word 「マウス」 is selected; draw C -> copy
    p_c = shape("C", 300, 170, 90)
    for i in range(18):
        script.append(dict(cur=(150 + i * 6, 240 - i * 3), sel=True, text=0))
    start = script[-1]["cur"]
    lead = even([start, p_c[0]], 8)
    for q in lead:
        script.append(dict(cur=q, sel=True, text=0))
    for i in range(1, 23):
        k = int(ease(i / 22) * (len(p_c) - 1))
        script.append(dict(cur=p_c[k], trail=("C", k), sel=True, text=0))
    for i in range(30):
        script.append(dict(cur=p_c[-1], trail=("C", len(p_c) - 1), fade=i, sel=True, text=0, toast=("コピー", i)))
    # 2: move to the end of the text, stop, draw V -> paste
    end = (470, 120)
    for q in even([p_c[-1], end], 16):
        script.append(dict(cur=q, text=0))
    hold(6, cur=end, text=0)
    p_v = shape("V", 520, 190, 80)
    for q in even([end, p_v[0]], 6):
        script.append(dict(cur=q, text=0))
    hold(5, cur=p_v[0], text=0)
    for i in range(1, 17):
        k = int(ease(i / 16) * (len(p_v) - 1))
        script.append(dict(cur=p_v[k], trail=("V", k), text=0))
    for i in range(30):
        script.append(dict(cur=p_v[-1], trail=("V", len(p_v) - 1), fade=i, text=1, toast=("貼り付け", i)))
    # 3: draw < -> undo
    p_l = shape("<", 330, 230, 80)
    for q in even([p_v[-1], p_l[0]], 10):
        script.append(dict(cur=q, text=1))
    hold(5, cur=p_l[0], text=1)
    for i in range(1, 17):
        k = int(ease(i / 16) * (len(p_l) - 1))
        script.append(dict(cur=p_l[k], trail=("<", k), text=1))
    for i in range(34):
        script.append(dict(cur=p_l[-1], trail=("<", len(p_l) - 1), fade=i, text=0, toast=("元に戻す", i)))
    return script, dict(C=p_c, V=p_v, **{"<": p_l})


def frame(st, paths):
    img = Image.new("RGBA", (W, H), BG + (255,))
    d = ImageDraw.Draw(img)
    # a window with some text in it
    d.rounded_rectangle([40, 40, W - 40, H - 30], radius=10, fill="white", outline=(225, 225, 225))
    d.rectangle([40, 40, W - 40, 72], fill=(249, 249, 249))
    d.text((56, 47), "メモ", font=ImageFont.truetype(FONT, 14), fill=(90, 90, 90))
    f = ImageFont.truetype(FONT, 22)
    x0, y0 = 70, 100
    before, word, after = "Nazure は", "マウス", "で操作する道具です。"
    xw = x0 + d.textlength(before, font=f)
    ww = d.textlength(word, font=f)
    if st.get("sel"):
        d.rectangle([xw, y0 - 2, xw + ww, y0 + 30], fill=(204, 228, 247))
    line = before + word + after + (word if st.get("text") else "")
    d.text((x0, y0), line, font=f, fill=(27, 27, 27))
    # the motion, faint (the real app draws no line)
    if "trail" in st:
        kind, k = st["trail"]
        pts = paths[kind][: k + 1]
        a = max(0.0, 1 - st.get("fade", 0) / 12)
        if len(pts) > 1 and a > 0:
            layer = Image.new("RGBA", img.size, (0, 0, 0, 0))
            ImageDraw.Draw(layer).line(pts, fill=BLUE + (int(110 * a),), width=4, joint="curve")
            img.alpha_composite(layer)
            d = ImageDraw.Draw(img)
    if "toast" in st:
        text, i = st["toast"]
        alpha = min(1.0, i / 3) * (1.0 if i < 24 else max(0.0, 1 - (i - 24) / 6))
        toast(img, *st["cur"], text, alpha)
        d = ImageDraw.Draw(img)
    cursor(d, *st["cur"])
    return img.convert("RGB")


if __name__ == "__main__":
    script, paths = scene_frames()
    frames = [frame(s, paths) for s in script]
    frames = [f.convert("P", palette=Image.ADAPTIVE, colors=64) for f in frames]
    frames[0].save(sys.argv[1], save_all=True, append_images=frames[1:], duration=int(1000 / FPS), loop=0, optimize=True)
    print(sys.argv[1], len(frames), "frames")
