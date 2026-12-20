"""Finds training examples in everyday use, without asking the person anything.

    python tools/use_mining.py <user data folder> <model.json>     (prints what it finds)

The app keeps 10 s of motion before (and 5 s after) every gesture that ran ("use" snippets).
From those:
  * kept fires: a letter ran and was not taken back: no undo (Ctrl+Z typed, or the undo gesture)
    within UNDO_MS, and no "the last judgement was wrong" report. The motion up to it is an example
    of that letter, drawn the way the person really draws in the middle of work.
  * retries: just before a kept fire of letter L, a rest where the motion already looked like L
    but nothing ran (the model was not sure enough). The person drew L, saw nothing, drew it again.
    That missed drawing is the most useful example: exactly where the model is weak.
Each example comes back like a practice attempt: (label, t, x, y, scale), cut at the last click.
"""
import glob
import json
import os
import sys

import numpy as np

import gesture_ml as gm

UNDO_MS = 5000          # an undo this soon after a fire takes it back
RETRY_WITHIN_MS = 5000  # how far back before a fire a missed drawing may be
RETRY_MIN_P = 0.2       # the missed drawing must look like the same letter at least this much
UNDO_KINDS = {"chevronLeft", "circleCounterClockwise"}


def load_use(folder):
    """All recorded motion, clicks and marks of the folder, de-duplicated (snippets overlap)."""
    pts, clicks, judges, keys, wrongs = set(), set(), [], [], []
    scale = {}
    for path in sorted(glob.glob(os.path.join(folder, "raw-*.jsonl"))):
        for line in open(path, encoding="utf-8"):
            r = json.loads(line)
            k = r["type"]
            if k == "pts":
                pts.update((r["t0"] + p[0], p[1], p[2]) for p in r["pts"])
            elif k == "btn" and r.get("down"):
                clicks.add(r["t"])
            elif k == "judge" and r.get("fired"):
                judges.append(r)
            elif k == "key":
                keys.append(r)
            elif k == "wrong":
                wrongs.append(r)
    m = np.array(sorted(pts), float) if pts else np.zeros((0, 3))
    uniq = {(j["t"], j["rule"]): j for j in judges}
    return m, np.array(sorted(clicks), float), sorted(uniq.values(), key=lambda j: j["t"]), keys, wrongs


def taken_back(j, judges, keys, wrongs):
    t = j["t"]
    if any(w["rule"] == j["rule"] and t <= w["t"] <= t + 60_000 for w in wrongs):
        return True
    if j["rule"] in UNDO_KINDS:
        return False
    if any(t < k["t"] <= t + UNDO_MS and k["keys"].replace(" ", "").lower() == "ctrl+z" for k in keys):
        return True
    return any(t < o["t"] <= t + UNDO_MS and o["rule"] in UNDO_KINDS for o in judges)


def cut(m, clicks, t_end, back_ms=gm.MAX_BACK_MS + 3000):
    """Motion from the last click before t_end (or back_ms) up to t_end."""
    before = clicks[clicks < t_end]
    t_start = max(t_end - back_ms, before[-1] if len(before) else -1e18)
    sel = m[(m[:, 0] > t_start) & (m[:, 0] <= t_end)]
    return sel[:, 0], sel[:, 1], sel[:, 2]


def mine(folder, model):
    """Returns (kept fires, retries): lists of (label, t, x, y, scale)."""
    m, clicks, judges, keys, wrongs = load_use(folder)
    kept, retries = [], []
    if len(m) == 0:
        return kept, retries
    for j in judges:
        label = j["rule"]
        if label not in gm.LETTERS or taken_back(j, judges, keys, wrongs):
            continue
        scale = j.get("scale", 1.0)
        t, x, y = cut(m, clicks, j["t"])
        if len(t) < 6 or j["t"] - t[-1] > 400:
            continue  # the motion before this fire was not recorded
        kept.append((label, t, x, y, scale))
        # where did the fired letter start? the model's best window for it
        ci = gm.CLASSES.index(label)
        found = list(gm.windows_at_rest(t, x, y, scale))
        if not found:
            continue
        p = model.forward(np.stack([f for _, f in found]))[:, ci]
        letter_start = t[-1] - found[int(p.argmax())][0]
        # an earlier rest, before this letter began, that already looked like it
        for r in reversed(gm.rests(t)[:-1]):
            if t[r] > letter_start + 30:
                continue
            if t[-1] - t[r] > RETRY_WITHIN_MS:
                break
            lo = int(np.searchsorted(t, t[r] - gm.MAX_BACK_MS - 50))
            ws = [f for _, f in gm.windows_at_rest(t[lo:r + 1], x[lo:r + 1], y[lo:r + 1], scale)]
            if not ws:
                continue
            P = model.forward(np.stack(ws))
            best = int(P[:, ci].argmax())
            if P[best, ci] >= RETRY_MIN_P and int(P[best, 1:].argmax()) + 1 == ci:
                retries.append((label, t[:r + 1], x[:r + 1], y[:r + 1], scale))
                break
    return kept, retries


def main():
    model, _, _ = gm.load(sys.argv[2])
    kept, retries = mine(sys.argv[1], model)
    m, clicks, judges, keys, wrongs = load_use(sys.argv[1])
    print(f"letters that ran: {sum(1 for j in judges if j['rule'] in gm.LETTERS)}, kept {len(kept)}, retries {len(retries)}")
    for name, rows in [("kept", kept), ("retry", retries)]:
        counts = {}
        for r in rows:
            counts[r[0]] = counts.get(r[0], 0) + 1
        print(f"  {name}: {counts}")


if __name__ == "__main__":
    main()
