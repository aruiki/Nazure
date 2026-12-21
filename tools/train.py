"""Builds training data, trains the letter spotter, scores it, and saves the model.

    python tools/train.py <user data folder> <out model.json> <boun npz folder> [epochs]

Data:
  * letters: tools/synth.py, flowing in from real everyday motion (train users)
  * not letters: real everyday motion of Boğaziçi users 1-15, judged at every rest like the app
Scores (nothing here was trained on):
  * synthetic letters, held out
  * the user's own practice attempts (real hand): right letter at the end, and extra fires before it
  * everyday motion of Boğaziçi users 16-19: fires per hour
Also writes <out>.everyday-test.jsonl, the same held-out motion in the app's recording format,
so the hand-written rules can be scored on it too (DetectorTests: dotnet run -- eval <folder>).
"""
import glob
import json
import os
import sys
import time

import numpy as np

import gesture_ml as gm
import synth

rng = np.random.default_rng(7)
TRAIN_USERS = [f"user{i}" for i in range(1, 16)]
TEST_USERS = [f"user{i}" for i in range(16, 20)]


def log(*a):
    print(*a, flush=True)


# ---------------------------------------------------------------- everyday motion

class Everyday:
    """Runs of real motion (no button held), as (t, x, y) float arrays."""

    def __init__(self, folder, users, min_points=20):
        self.runs = []
        for u in users:
            p = os.path.join(folder, f"{u}.npz")
            if not os.path.exists(p):
                continue
            d = np.load(p)
            t, x, y, s = d["t"].astype(float), d["x"].astype(float), d["y"].astype(float), list(d["starts"])
            for a, b in zip(s, s[1:] + [len(t)]):
                if b - a >= min_points:
                    self.runs.append((t[a:b], x[a:b], y[a:b]))
        self.lengths = np.array([len(r[0]) for r in self.runs], float)

    def hours(self, runs=None):
        h = 0.0
        for t, _, _ in (runs or self.runs):
            g = np.diff(t)
            h += g[g <= 300_000].sum() / 3.6e6
        return h

    def random_run(self, rng):
        return self.runs[rng.choice(len(self.runs), p=self.lengths / self.lengths.sum())]

    def context(self, rng, ms=2600):
        """A random stretch of real motion about `ms` long."""
        for _ in range(20):
            t, x, y = self.random_run(rng)
            if t[-1] - t[0] < ms:
                continue
            end = rng.integers(np.searchsorted(t, t[0] + ms), len(t))
            lo = np.searchsorted(t, t[end] - ms)
            return t[lo:end + 1], x[lo:end + 1], y[lo:end + 1]
        return None


def with_context(t, x, y, ls, rng, everyday):
    """Real everyday motion before a gesture, joined where the gesture starts. Usually the hand flows
    in (gap shorter than a rest); sometimes it rests first."""
    c = everyday.context(rng)
    if c is None:
        return t, x, y, ls
    ct, cx, cy = c
    gap = rng.uniform(8, 60) if rng.random() < 0.7 else rng.uniform(150, 800)
    shift = t[0] - gap - ct[-1]
    return (np.concatenate([ct + shift, t]), np.concatenate([cx + x[0] - cx[-1], x]),
            np.concatenate([cy + y[0] - cy[-1], y]), ls)


def positives(n_per_class, rng, everyday):
    X, Y, W = [], [], []
    for ci, kind in enumerate(gm.LETTERS, start=1):
        for _ in range(n_per_class):
            t, x, y = synth.gesture(kind, rng)
            ls = synth.gesture.letter_start
            t, x, y, ls = with_context(t.astype(float), x.astype(float), y.astype(float), ls, rng, everyday)
            for back, f in gm.windows_at_rest(t, x, y):
                off = (t[-1] - back) - ls
                if -60 <= off <= 60:
                    X.append(f); Y.append(ci); W.append(1.0)
                elif off < -300 or off > 180:
                    X.append(f); Y.append(0); W.append(1.0)  # wrong start: not this letter
    return X, Y, W


def negatives(everyday, n_rests, rng, per_rest=8):
    """Windows at randomly chosen rests of real motion: all 'not a letter'."""
    X = []
    while len(X) < n_rests * per_rest * 0.8:
        t, x, y = everyday.random_run(rng)
        rs = gm.rests(t)
        for r in rng.choice(rs, size=min(len(rs), 5), replace=False):
            lo = int(np.searchsorted(t, t[r] - gm.MAX_BACK_MS - 50))
            ws = [f for _, f in gm.windows_at_rest(t[lo:r + 1], x[lo:r + 1], y[lo:r + 1])]
            if len(ws) > per_rest:
                ws = [ws[i] for i in rng.choice(len(ws), per_rest, replace=False)]
            X.extend(ws)
    return X


# ---------------------------------------------------------------- scoring

def fires_in_run(model, t, x, y, threshold, pick):
    """Plays a run like the app: judge at each rest over the motion since the last click
    (up to 2.5 s back), forget it after a fire. Returns [(time, class)]."""
    fired = []
    begin = 0
    for r in gm.rests(t):
        lo = max(begin, int(np.searchsorted(t, t[r] - gm.MAX_BACK_MS - 50)))
        if r - lo < 5:
            continue
        c, _ = gm.detect(model, t[lo:r + 1], x[lo:r + 1], y[lo:r + 1], threshold=threshold, pick=pick)
        if c:
            fired.append((t[r], c))
            begin = r + 1
    return fired


def load_attempts(folder):
    moves, attempts = [], []
    for path in sorted(glob.glob(os.path.join(folder, "raw-*.jsonl"))):
        for line in open(path, encoding="utf-8"):
            r = json.loads(line)
            if r["type"] == "pts":
                moves.extend((r["t0"] + p[0], p[1], p[2]) for p in r["pts"])
            elif r["type"] == "attempt":
                attempts.append(r)
    if not moves:
        return []
    moves.sort()
    m = np.array(moves, dtype=float)
    out = []
    for a in attempts:
        sel = m[(m[:, 0] >= a["start"]) & (m[:, 0] <= a["end"])]
        if len(sel) >= 6:
            out.append((a["label"], sel[:, 0], sel[:, 1], sel[:, 2]))
    return out


def score_attempts(model, attempts, threshold, pick):
    rows = {}
    for label, t, x, y in attempts:
        f = fires_in_run(model, t, x, y, threshold, pick)
        ok = bool(f) and gm.CLASSES[f[-1][1]] == label and f[-1][0] >= t[-1] - 1
        r = rows.setdefault(label, [0, 0, 0, {}])
        r[0] += 1; r[1] += ok; r[2] += len(f) - (1 if ok else 0)
        if not ok:
            last = gm.CLASSES[f[-1][1]] if f else "none"
            r[3][last] = r[3].get(last, 0) + 1
    return rows


def write_everyday_jsonl(runs, path):
    """The held-out everyday motion in the app's recording format (one 'continuous' session per run)."""
    with open(path, "w", encoding="utf-8") as f:
        for t, x, y in runs:
            f.write(json.dumps({"type": "session", "kind": "continuous", "time": "2020-01-01T00:00:00", "tick": 0, "scale": 1.0}) + "\n")
            t0 = int(t[0])
            for k in range(0, len(t), 500):
                pts = [[int(a) - t0, int(b), int(c)] for a, b, c in zip(t[k:k + 500], x[k:k + 500], y[k:k + 500])]
                f.write(json.dumps({"type": "pts", "t0": t0, "pts": pts}) + "\n")


def main():
    user_folder, out_path, boun = sys.argv[1], sys.argv[2], sys.argv[3]
    no_score = "--no-score" in sys.argv
    args = [a for a in sys.argv if a != "--no-score"]
    epochs = int(args[4]) if len(args) > 4 else 25
    t0 = time.time()
    train_ev = Everyday(boun, TRAIN_USERS)
    test_ev = Everyday(boun, TEST_USERS)
    log(f"everyday motion: train {len(train_ev.runs)} runs {train_ev.hours():.0f} h, test {len(test_ev.runs)} runs {test_ev.hours():.0f} h")

    log("making letters ...")
    Xp, Yp, Wp = positives(1500, rng, train_ev)
    log(f"  {len(Xp)} windows ({sum(1 for y in Yp if y)} letter) {time.time() - t0:.0f}s")
    log("taking everyday windows ...")
    Xn = negatives(train_ev, 40000, rng)
    log(f"  {len(Xn)} windows {time.time() - t0:.0f}s")
    X = np.stack(Xp + Xn)
    Y = np.array(Yp + [0] * len(Xn))
    W = np.array(Wp + [1.0] * len(Xn), dtype=np.float32)
    pos = Y > 0
    W[pos] *= W[~pos].sum() / W[pos].sum()
    model = gm.MLP([gm.N_FEAT, 128, 96, len(gm.CLASSES)], rng)
    log("training ...")
    model.train(X, Y, W, epochs=epochs, rng=rng)

    # ---- hard negatives: where the model fires on real everyday motion, teach it 'not a letter'
    for round_ in range(2):
        mine_rng = np.random.default_rng(100 + round_)
        hard, h = [], 0.0
        runs = []
        for i in mine_rng.permutation(len(train_ev.runs)):
            runs.append(train_ev.runs[i])
            if len(runs) % 2000 == 0 and train_ev.hours(runs) >= 40:
                break
        h = train_ev.hours(runs)
        for t, x, y in runs:
            for r in gm.rests(t):
                lo = int(np.searchsorted(t, t[r] - gm.MAX_BACK_MS - 50))
                if r - lo < 5:
                    continue
                found = list(gm.windows_at_rest(t[lo:r + 1], x[lo:r + 1], y[lo:r + 1]))
                if not found:
                    continue
                F = np.stack([f for _, f in found])
                p = model.forward(F)[:, 1:].max(axis=1)
                hard.extend(F[p > 0.5])
        log(f"hard negatives round {round_ + 1}: {len(hard)} windows from {h:.0f} h of training users")
        if not hard:
            break
        X = np.concatenate([X, np.stack(hard)])
        Y = np.concatenate([Y, np.zeros(len(hard), int)])
        W = np.concatenate([W, np.full(len(hard), 3.0, np.float32)])
        model = gm.MLP([gm.N_FEAT, 128, 96, len(gm.CLASSES)], rng)
        model.train(X, Y, W, epochs=epochs, rng=rng)

    if no_score:
        model.save(out_path, 0.95, "max")
        log(f"saved {out_path} (not scored) {time.time() - t0:.0f}s")
        return

    # ---- scores
    log("scoring ...")
    test_rng = np.random.default_rng(12345)
    # about 10 hours of held-out everyday motion, whole runs
    order = test_rng.permutation(len(test_ev.runs))
    test_runs, h = [], 0.0
    for i in order:
        test_runs.append(test_ev.runs[i])
        h = test_ev.hours(test_runs)
        if h >= 10:
            break
    write_everyday_jsonl(test_runs, out_path + ".everyday-test.jsonl")
    syn_tests = []
    for kind in gm.LETTERS:
        for _ in range(150):
            t, x, y = synth.gesture(kind, test_rng)
            t, x, y, _ = with_context(t.astype(float), x.astype(float), y.astype(float), 0, test_rng, test_ev)
            syn_tests.append((kind, t, x, y))
    attempts = load_attempts(user_folder)
    log(f"  held-out everyday: {h:.1f} h; your attempts: {len(attempts)}")
    results = []
    for pick in ["max", "longest"]:
        for th in [0.9, 0.97, 0.99, 0.995, 0.998]:
            fires = sum(len(fires_in_run(model, t, x, y, th, pick)) for t, x, y in test_runs)
            syn = score_attempts(model, syn_tests, th, pick)
            real = score_attempts(model, attempts, th, pick)
            syn_acc = sum(r[1] for r in syn.values()) / sum(r[0] for r in syn.values())
            n_real = max(1, sum(r[0] for r in real.values()))
            real_acc = sum(r[1] for r in real.values()) / n_real
            extra = sum(r[2] for r in real.values())
            log(f"{pick:7s} {th}: everyday {fires / h:5.2f}/h | synthetic {syn_acc:.1%} | yours {real_acc:.1%} (extra fires {extra})")
            for k, r in sorted(real.items()):
                log(f"     {k:14s} {r[1]}/{r[0]} extra {r[2]} misses {r[3]}")
            results.append((pick, th, fires / h, real_acc))
    # choose: at most 1 fire per hour of everyday use, then best on the user's own attempts
    ok = [r for r in results if r[2] <= 1.0] or [min(results, key=lambda r: r[2])]
    pick, th, rate, acc = max(ok, key=lambda r: (r[3], -r[2]))
    model.save(out_path, th, pick)
    log(f"saved {out_path}: pick {pick}, threshold {th}, everyday {rate:.2f}/h, yours {acc:.1%}, {time.time() - t0:.0f}s")


if __name__ == "__main__":
    main()
