"""Draws every practice attempt in a data folder as a grid of small pictures.

Colour runs from blue (start) to red (end) along time; grey dots mark rests (gaps >= 130 ms),
where the app cuts the motion. Usage: python tools/plot_attempts.py <data folder> <out.png>
"""
import glob
import json
import os
import sys

from PIL import Image, ImageDraw


def load(folder):
    attempts, moves = [], []
    for path in sorted(glob.glob(os.path.join(folder, "raw-*.jsonl"))):
        with open(path, encoding="utf-8") as f:
            for line in f:
                r = json.loads(line)
                if r["type"] == "pts":
                    t0 = r["t0"]
                    moves.extend((t0 + p[0], p[1], p[2]) for p in r["pts"])
                elif r["type"] == "attempt":
                    attempts.append(r)
    moves.sort()
    return attempts, moves


def main():
    folder, out = sys.argv[1], sys.argv[2]
    attempts, moves = load(folder)
    cell, cols = 220, 8
    rows = (len(attempts) + cols - 1) // cols
    img = Image.new("RGB", (cols * cell, rows * (cell + 18)), "white")
    d = ImageDraw.Draw(img)
    for i, a in enumerate(attempts):
        pts = [m for m in moves if a["start"] <= m[0] <= a["end"]]
        ox, oy = (i % cols) * cell, (i // cols) * (cell + 18)
        d.rectangle([ox, oy, ox + cell - 2, oy + cell + 16], outline=(220, 220, 220))
        rule = ",".join(a.get("rule", [])) or "-"
        dur = (pts[-1][0] - pts[0][0]) if pts else 0
        d.text((ox + 4, oy + cell), f"{i} {a['label']} {dur}ms -> {rule}", fill="black")
        if len(pts) < 2:
            continue
        xs, ys = [p[1] for p in pts], [p[2] for p in pts]
        size = max(max(xs) - min(xs), max(ys) - min(ys), 1)
        k = (cell - 20) / size
        cx, cy = (max(xs) + min(xs)) / 2, (max(ys) + min(ys)) / 2

        def at(p):
            return (ox + cell / 2 + (p[1] - cx) * k, oy + cell / 2 + (p[2] - cy) * k)

        n = len(pts)
        for j in range(1, n):
            f = j / n
            d.line([at(pts[j - 1]), at(pts[j])], fill=(int(255 * f), 60, int(255 * (1 - f))), width=2)
            if pts[j][0] - pts[j - 1][0] >= 130:
                x, y = at(pts[j - 1])
                d.ellipse([x - 4, y - 4, x + 4, y + 4], fill=(150, 150, 150))
    img.save(out)
    print(f"{len(attempts)} attempts -> {out}")


if __name__ == "__main__":
    main()
