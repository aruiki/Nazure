"""Makes the installer's pictures (top banner, side picture) and the license as RTF.

    python installer/make_art.py <out folder>
"""
import os
import sys

from PIL import Image, ImageDraw, ImageFont

BLUE = (0, 95, 184)
HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)


def icon(size):
    return Image.open(os.path.join(ROOT, "tools", "icon", "app-256.png")).convert("RGBA").resize((size, size), Image.LANCZOS)


def font(size):
    return ImageFont.truetype("C:/Windows/Fonts/seguisb.ttf", size)


def banner(path):
    # 493 x 58, the dialog's own title text sits on the left, so the picture goes on the right
    img = Image.new("RGB", (493, 58), "white")
    img.paste(icon(40), (493 - 52, 9), icon(40))
    img.save(path)


def dialog(path):
    # 493 x 312: a blue band on the left (164 px), text on the white part is drawn by the dialog
    img = Image.new("RGB", (493, 312), "white")
    d = ImageDraw.Draw(img)
    d.rectangle([0, 0, 164, 312], fill=BLUE)
    ic = icon(96)
    img.paste(ic, (34, 70), ic)
    d.text((82, 196), "Nazure", fill="white", font=font(22), anchor="mm")
    img.save(path)


def license_rtf(path):
    text = open(os.path.join(ROOT, "LICENSE"), encoding="utf-8").read()
    esc = text.replace("\\", "\\\\").replace("{", "\\{").replace("}", "\\}").replace("\n", "\\par\n")
    with open(path, "w", encoding="ascii", errors="replace") as f:
        f.write("{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0 Consolas;}}\\fs16\n" + esc + "}")


if __name__ == "__main__":
    out = sys.argv[1]
    os.makedirs(out, exist_ok=True)
    banner(os.path.join(out, "banner.bmp"))
    dialog(os.path.join(out, "dialog.bmp"))
    license_rtf(os.path.join(out, "License.rtf"))
    print(out)
