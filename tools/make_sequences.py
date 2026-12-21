"""Counts, in real everyday mouse use, how often each sequence of directions is drawn between two
stops. The app uses this to check a person's own shape before taking it on (Boğaziçi University
Mouse Dynamics Dataset, CC BY 4.0).

    python tools/make_sequences.py <boun npz folder> <out everyday-sequences.json>

The app (CustomShapes.cs) does exactly the same:
  * Each time the cursor rests (PAUSE_MS), the piece of motion since the hand last stopped
    (STILL_MS without moving, or a click), at most KEEP_MS back, is looked at.
  * The piece is resampled to N points evenly along its path; each step gets one of 8 directions
    (0 = right, 2 = down, 4 = left, 6 = up); runs of one direction shorter than MIN_SHARE of the
    whole path are dropped; neighbours that are now the same are merged.
"""
import json
import math
import os
import sys
from collections import Counter

import numpy as np

PAUSE_MS, STILL_MS, KEEP_MS, N, MIN_SHARE, MIN_SIDE = 130, 250, 3000, 32, 0.15, 20


def pieces(t):
    """(start, end) indices of the piece judged at each rest of one run (a run starts after a click)."""
    gap = np.diff(t)
    rest = list(np.nonzero(gap >= PAUSE_MS)[0]) + [len(t) - 1]
    still = np.nonzero(gap >= STILL_MS)[0] + 1
    for r in rest:
        lo_t = t[r] - KEEP_MS
        k = np.searchsorted(still, r, side="right") - 1
        if k >= 0 and t[still[k]] >= lo_t:
            a = still[k]
        elif t[0] >= lo_t:
            a = 0
        else:
            continue
        if r - a + 1 >= 6:
            yield a, r


def directions(x, y):
    """The sequence of directions of one piece, or None if it is too small."""
    if max(x.max() - x.min(), y.max() - y.min()) < MIN_SIDE:
        return None
    seg = np.hypot(np.diff(x), np.diff(y))
    cum = np.concatenate([[0.0], np.cumsum(seg)])
    s = np.linspace(0, cum[-1], N)
    px, py = np.interp(s, cum, x), np.interp(s, cum, y)
    runs = []
    for i in range(N - 1):
        dx, dy = px[i + 1] - px[i], py[i + 1] - py[i]
        k = int(round(math.atan2(dy, dx) / (math.pi / 4))) % 8
        length = math.hypot(dx, dy)
        if runs and runs[-1][0] == k:
            runs[-1][1] += length
        else:
            runs.append([k, length])
    total = sum(r[1] for r in runs)
    out = []
    for k, length in runs:
        if length >= MIN_SHARE * total and (not out or out[-1] != k):
            out.append(k)
    return out


def main():
    folder, out = sys.argv[1], sys.argv[2]
    counts, hours = Counter(), 0.0
    for i in range(1, 20):
        d = np.load(os.path.join(folder, f"user{i}.npz"))
        t, x, y, st = d["t"].astype(float), d["x"].astype(float), d["y"].astype(float), list(d["starts"])
        for a, b in zip(st, st[1:] + [len(t)]):
            if b - a < 6:
                continue
            rt, rx, ry = t[a:b], x[a:b], y[a:b]
            g = np.diff(rt)
            hours += g[g <= 300_000].sum() / 3.6e6
            for p, r in pieces(rt):
                s = directions(rx[p:r + 1], ry[p:r + 1])
                if s and len(s) >= 2:
                    counts["".join(map(str, s))] += 1
        print(f"user{i}: {hours:.0f} h, {len(counts)} sequences", flush=True)
    json.dump({"hours": round(hours, 1), "source": "Boğaziçi University Mouse Dynamics Dataset (CC BY 4.0)",
               "counts": dict(sorted(counts.items()))}, open(out, "w", encoding="utf-8"), ensure_ascii=False)
    print(f"saved {out}: {os.path.getsize(out) / 1e3:.0f} kB")


if __name__ == "__main__":
    main()
