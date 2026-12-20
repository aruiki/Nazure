"""Turns the Boğaziçi University Mouse Dynamics Dataset (CC BY 4.0) into compact arrays for training.

    python tools/boun_prepare.py <split zip: .../boun-mouse-dynamics-dataset.zip> <out folder>

For each user, the long "training" sessions are unpacked one user at a time, cut into runs of
motion with no button held (a press, release or drag ends a run, as a click clears the app's memory),
saved as <out>/userN.npz (t ms, x, y, run start indices), and the CSV files are deleted again.
"""
import glob
import os
import shutil
import sys

import numpy as np

import splitzip


def runs_from_csv(path):
    t, x, y, starts = [], [], [], []
    prev_t = None
    new_run = True
    for i, line in enumerate(open(path, encoding="utf-8", errors="replace")):
        if i == 0:
            continue
        p = line.rstrip("\n").split(",")
        if len(p) < 5:
            continue
        try:
            ts = float(p[0]) * 1000.0
            xi, yi = int(float(p[1])), int(float(p[2]))
        except ValueError:
            continue
        if p[4] != "Move" or p[3] != "None":
            new_run = True  # button activity: the app forgets what came before
            continue
        if prev_t is not None and ts - prev_t > 60_000:
            new_run = True  # away for a while
        if prev_t is not None and ts < prev_t:
            new_run = True  # clock went back
        if new_run:
            starts.append(len(t))
            new_run = False
        t.append(ts); x.append(xi); y.append(yi)
        prev_t = ts
    return t, x, y, starts


def main():
    archive, out = sys.argv[1], sys.argv[2]
    os.makedirs(out, exist_ok=True)
    parts = splitzip.Parts(archive)
    entries = splitzip.entries(parts)
    users = sorted({e["name"].split("/")[2] for e in entries if e["name"].count("/") >= 4 and "/training/" in e["name"]},
                   key=lambda u: int(u[4:]))
    total_hours = 0.0
    for u in users:
        dest = os.path.join(out, f"{u}.npz")
        if os.path.exists(dest):
            print(u, "already done")
            continue
        T, X, Y, S = [], [], [], []
        for e in entries:
            if f"/users/{u}/training/" not in e["name"] or e["name"].endswith("/"):
                continue
            tmp = os.path.join(out, "_tmp.csv")
            with open(tmp, "wb") as f:
                f.write(splitzip.read_entry(parts, e))
            t, x, y, s = runs_from_csv(tmp)
            os.remove(tmp)
            S.extend(len(T) + k for k in s)
            T.extend(t); X.extend(x); Y.extend(y)
        t = np.array(T)
        t0 = t.min() if len(t) else 0
        np.savez_compressed(dest, t=(t - t0).astype(np.int64), x=np.array(X, np.int32), y=np.array(Y, np.int32),
                            starts=np.array(S, np.int64))
        # active time: gaps up to 5 minutes count
        hours = 0.0
        bounds = list(S) + [len(T)]
        for a, b in zip(bounds[:-1], bounds[1:]):
            g = np.diff(t[a:b])
            hours += g[g <= 300_000].sum() / 3.6e6
        total_hours += hours
        print(f"{u}: {len(T)} points, {len(S)} runs, {hours:.1f} h active", flush=True)
    print(f"total {total_hours:.1f} h")


if __name__ == "__main__":
    main()
