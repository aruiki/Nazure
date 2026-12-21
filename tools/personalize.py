"""Adapts a trained letter model to one person's hand, from their own recorded attempts.

    python tools/personalize.py <user data folder> <base model.json> <boun npz folder> <out model.json>
        [--mine-with <model.json>] [--final <user weight> <threshold>] [--per letterC=0.9,...]

  --mine-with: also learn from everyday use (tools/use_mining.py): letters that ran and were not
               taken back, and the missed drawings just before a retry. Found with this model
               (the one the app was using). They are only learned from, never scored.
  --final: skip the 5-fold scoring, just build the model from everything and save it.

How:
  * the person's attempts (practice window, labelled by what they were asked to draw) give
    positives: at the final rest, the window the base model finds most like the asked letter marks
    where the letter starts; windows starting near it are that letter, much shorter ones are not.
    Each attempt is copied with small changes (size, slant, stretch, speed) so 41 drawings teach
    more than 41 examples. Rests before the final one are 'not a letter' (the drawing wasn't done).
  * a replay set from the base training (synthetic letters, real everyday motion, and the everyday
    windows the base model is most tempted by) keeps it from forgetting everyday motion.
  * the base model is trained a little more on both (same input scaling).
Scoring is honest: 5-fold, each attempt is scored by a model that never saw it; everyday false
fires are counted on held-out Boğaziçi users 16-19 (10 h), the same stretch train.py scores on.
"""
import os
import sys
import time

import numpy as np

import gesture_ml as gm
import use_mining
import synth
import train as tr

GRID = gm.GRID_MS


def log(*a):
    print(*a, flush=True)


def load_attempts(folder):
    """Like train.load_attempts, with the screen scale each attempt was drawn at."""
    import glob, json
    moves, attempts = [], []
    for path in sorted(glob.glob(os.path.join(folder, "raw-*.jsonl"))):
        for line in open(path, encoding="utf-8"):
            r = json.loads(line)
            if r["type"] == "pts":
                moves.extend((r["t0"] + p[0], p[1], p[2]) for p in r["pts"])
            elif r["type"] == "attempt":
                attempts.append(r)
    moves.sort()
    m = np.array(moves, dtype=float)
    out = []
    for a in attempts:
        sel = m[(m[:, 0] >= a["start"]) & (m[:, 0] <= a["end"])]
        if len(sel) >= 6:
            out.append((a["label"], sel[:, 0], sel[:, 1], sel[:, 2], a.get("scale", 1.0)))
    return out


# ---------------------------------------------------------------- precomputed judging

def rest_windows(t, x, y, scale):
    """For every rest of a stretch of motion: (rest time, backs, features) of all windows."""
    out = []
    for r in gm.rests(t):
        lo = int(np.searchsorted(t, t[r] - gm.MAX_BACK_MS - 50))
        if r - lo < 5:
            continue
        found = list(gm.windows_at_rest(t[lo:r + 1], x[lo:r + 1], y[lo:r + 1], scale))
        if found:
            out.append((t[r], np.array([b for b, _ in found], float), np.stack([f for _, f in found])))
    return out


def play(model, judged, threshold, first_t):
    """Plays precomputed rests like the app (pick max; motion before the last fire is forgotten).
    Returns [(time, class)]."""
    fired = []
    begin = first_t
    for rt, backs, F in judged:
        keep = backs <= rt - begin + GRID / 2
        if not keep.any():
            continue
        letters = model.forward(F[keep])[:, 1:]
        top = letters.max(axis=1)
        ok = np.nonzero(top >= gm.class_thresholds(model, threshold)[letters.argmax(axis=1)])[0]
        if len(ok):
            w = int(ok[top[ok].argmax()])
            fired.append((rt, int(letters[w].argmax()) + 1))
            begin = rt + 1
    return fired


def letter_end(t, x, y, scale):
    """Index of the rest where the drawing was finished: the first rest after which the cursor
    hardly moves any more (a small nudge before the click is not part of the letter)."""
    seg = np.hypot(np.diff(x), np.diff(y))
    left = seg[::-1].cumsum()[::-1]  # path still to come after each point
    left = np.append(left, 0.0)
    for r in gm.rests(t):
        if left[r] < 30 * scale:
            return r
    return len(t) - 1


def judge_attempt(model, judged, label, t_first, t_done, threshold):
    """Right if the last thing that ran by the time the letter was finished is that letter, and it
    ran at that moment. Anything that ran before or after it counts as extra."""
    f = play(model, judged, threshold, t_first)
    upto = [e for e in f if e[0] <= t_done + 1]
    ok = bool(upto) and gm.CLASSES[upto[-1][1]] == label and upto[-1][0] >= t_done - 1
    return ok, len(f) - (1 if ok else 0), (gm.CLASSES[upto[-1][1]] if upto else "none")


# ---------------------------------------------------------------- training data from attempts

def augment(t, x, y, rng):
    """The same drawing a little bigger or smaller, slanted, stretched and faster or slower."""
    s = np.exp(rng.uniform(-0.35, 0.35))
    a = np.radians(rng.uniform(-12, 12))
    sx, sy = np.exp(rng.uniform(-0.12, 0.12, 2))
    sh = rng.uniform(-0.12, 0.12)
    cx, cy = x[-1], y[-1]
    dx, dy = (x - cx) * sx, (y - cy) * sy
    dx = dx + sh * dy
    nx = s * (np.cos(a) * dx - np.sin(a) * dy) + cx
    ny = s * (np.sin(a) * dx + np.cos(a) * dy) + cy
    k = np.exp(rng.uniform(-0.2, 0.2))
    nt = t[0] + (t - t[0]) * k
    return nt, np.round(nx), np.round(ny)


def attempt_examples(base, attempt, rng, copies=40):
    """Windows from one of the person's drawings: (X, Y). Positives anchored by the base model.
    Rests before the letter was finished are 'not a letter'; nudges after it are left out."""
    X, Y = [], []
    label, t, x, y, scale = attempt
    ci = gm.CLASSES.index(label)
    e = letter_end(t, x, y, scale)
    # where does the letter start? the base model's best window for this letter where it ends
    lo = int(np.searchsorted(t, t[e] - gm.MAX_BACK_MS - 50))
    found = list(gm.windows_at_rest(t[lo:e + 1], x[lo:e + 1], y[lo:e + 1], scale))
    if not found:
        return X, Y
    p = base.forward(np.stack([f for _, f in found]))[:, ci]
    letter_start = t[e] - found[int(p.argmax())][0]
    t, x, y = t[:e + 1], x[:e + 1], y[:e + 1]
    for c in range(copies + 1):
        at, ax, ay = (t, x, y) if c == 0 else augment(t, x, y, rng)
        ls = at[0] + (letter_start - t[0]) * ((at[-1] - at[0]) / max(t[-1] - t[0], 1))
        rs = gm.rests(at)
        for r in rs:
            lo = int(np.searchsorted(at, at[r] - gm.MAX_BACK_MS - 50))
            if r - lo < 5:
                continue
            final = r == rs[-1]
            for back, f in gm.windows_at_rest(at[lo:r + 1], ax[lo:r + 1], ay[lo:r + 1], scale):
                if not final:
                    X.append(f); Y.append(0)  # not finished yet
                    continue
                off = (at[r] - back) - ls
                if -60 <= off <= 60:
                    X.append(f); Y.append(ci)
                elif off > 180:
                    X.append(f); Y.append(0)  # only the end of it
    return X, Y


def examples_cache(base, attempts, seed=5, copies=40):
    """attempt_examples for each drawing, as arrays, computed once."""
    out = []
    for i, a in enumerate(attempts):
        X, Y = attempt_examples(base, a, np.random.default_rng(seed + i), copies)
        out.append((np.stack(X) if X else np.zeros((0, gm.N_FEAT), np.float32), np.array(Y, int)))
    return out


def replay_set(base, path, rng, boun):
    """Base training data, smaller: built once and cached."""
    # a cache built for another set of letters would teach the new ones as 'not a letter'
    if os.path.exists(path):
        d = np.load(path)
        if "classes" in d and list(d["classes"]) == gm.CLASSES:
            return d["X"], d["Y"], d["W"]
        log("  replay: cache is for other letters, building it again")
    t0 = time.time()
    ev = tr.Everyday(boun, tr.TRAIN_USERS)
    Xp, Yp, Wp = tr.positives(500, rng, ev)
    Xn = tr.negatives(ev, 15000, rng)
    log(f"  replay: {len(Xp)} letter windows, {len(Xn)} everyday {time.time() - t0:.0f}s")
    # the everyday windows the base model is most tempted by
    hard = []
    runs = [ev.runs[i] for i in rng.permutation(len(ev.runs))[:6000]]
    for t, x, y in runs:
        for _, _, F in rest_windows(t, x, y, 1.0):
            p = base.forward(F)[:, 1:].max(axis=1)
            hard.extend(F[p > 0.3])
    log(f"  replay: {len(hard)} tempting everyday windows from {ev.hours(runs):.0f} h {time.time() - t0:.0f}s")
    X = np.stack(Xp + Xn + hard)
    Y = np.array(Yp + [0] * (len(Xn) + len(hard)))
    W = np.array(Wp + [1.0] * len(Xn) + [3.0] * len(hard), np.float32)
    np.savez_compressed(path, X=X, Y=Y, W=W, classes=np.array(gm.CLASSES))
    return X, Y, W


def adapt(base_path, R, examples, rng, user_weight, epochs=12, lr=8e-4):
    """examples: the (X, Y) of the drawings to learn from (from examples_cache)."""
    model, _, _ = gm.load(base_path)
    Xa = np.concatenate([e[0] for e in examples]); Ya = np.concatenate([e[1] for e in examples])
    RX, RY, RW = R
    Wa = np.ones(len(Xa), np.float32)
    # the person's windows together weigh user_weight of everything
    Wa *= user_weight / (1 - user_weight) * RW.sum() / Wa.sum()
    X = np.concatenate([RX, Xa]); Y = np.concatenate([RY, Ya]); W = np.concatenate([RW, Wa])
    model.train(X, Y, W, epochs=epochs, rng=rng, lr=lr, keep_norm=True, log=lambda *a: None)
    return model


# ---------------------------------------------------------------- main

def main():
    args = sys.argv[1:]
    opts = {}
    for name, n in [("--mine-with", 1), ("--final", 2), ("--configs", 1), ("--per", 1)]:
        if name in args:
            i = args.index(name); opts[name] = args[i + 1:i + 1 + n]; del args[i:i + 1 + n]
    user_folder, base_path, boun, out_path = args[:4]
    work = os.path.dirname(os.path.abspath(out_path))
    t0 = time.time()
    rng = np.random.default_rng(21)
    base, _, _ = gm.load(base_path)
    attempts = load_attempts(user_folder)
    log(f"attempts: {len(attempts)} " + str({l: sum(1 for a in attempts if a[0] == l) for l in gm.LETTERS}))
    R = replay_set(base, os.path.join(work, "replay-cache.npz"), rng, boun)
    mined = []
    if "--mine-with" in opts:
        kept, retries = use_mining.mine(user_folder, gm.load(opts["--mine-with"][0])[0])
        mined = kept + retries
        count = lambda rows: {l: n for l in gm.LETTERS if (n := sum(1 for r in rows if r[0] == l))}
        log(f"from everyday use: {len(kept)} letters that ran {count(kept)}, {len(retries)} missed before a retry {count(retries)}")
    ex_att = examples_cache(base, attempts)
    ex_mined = examples_cache(base, mined, seed=1000)
    log(f"examples from drawings ready {time.time() - t0:.0f}s")
    if "--final" in opts:
        uw, th = map(float, opts["--final"])
        model = adapt(base_path, R, ex_att + ex_mined, np.random.default_rng(99), uw)
        per = dict(kv.split("=") for kv in opts["--per"][0].split(",")) if "--per" in opts else None
        model.save(out_path, th, "max", {k: float(v) for k, v in per.items()} if per else None)
        log(f"saved {out_path}: weight {uw}, threshold {th}, {time.time() - t0:.0f}s")
        return

    # held-out everyday motion: the same 10 h train.py scores on (precomputed once, cached)
    import pickle
    ev_cache = os.path.join(work, "everyday-test-cache.pkl")
    if os.path.exists(ev_cache):
        ev_judged, h = pickle.load(open(ev_cache, "rb"))
    else:
        test_ev = tr.Everyday(boun, tr.TEST_USERS)
        trng = np.random.default_rng(12345)
        runs, h = [], 0.0
        for i in trng.permutation(len(test_ev.runs)):
            runs.append(test_ev.runs[i]); h = test_ev.hours(runs)
            if h >= 10:
                break
        ev_judged = [(rest_windows(t, x, y, 1.0), t[0]) for t, x, y in runs]
        pickle.dump((ev_judged, h), open(ev_cache, "wb"))
    att_judged = []
    for l, t, x, y, s in attempts:
        e = letter_end(t, x, y, s)
        att_judged.append((rest_windows(t, x, y, s), l, t[0], t[e]))
    log(f"held-out everyday {h:.1f} h, precomputed {time.time() - t0:.0f}s")

    ths = [0.9, 0.93, 0.95, 0.97, 0.98]

    def everyday_rate(model, th):
        return sum(len(play(model, j, th, t_first)) for j, t_first in ev_judged) / h

    def report(name, per_attempt, rates):
        for th in ths:
            res = per_attempt[th]
            n_ok = sum(r[0] for r in res); extra = sum(r[1] for r in res)
            by = {}
            for (ok, _, got), (l, *_rest) in zip(res, attempts):
                b = by.setdefault(l, [0, 0, {}]); b[0] += 1; b[1] += ok
                if not ok:
                    b[2][got] = b[2].get(got, 0) + 1
            detail = "  ".join(f"{l[-1] if l.startswith('letter') else l}:{b[1]}/{b[0]}" for l, b in by.items())
            log(f"{name:24s} {th}: yours {n_ok}/{len(res)} extra {extra} | everyday {rates[th]:.2f}/h | {detail}")

    per = {th: [judge_attempt(base, j, l, a, b, th) for j, l, a, b in att_judged] for th in ths}
    report("base", per, {th: everyday_rate(base, th) for th in ths})

    # 5 folds: every drawing is judged by a model that did not learn from it
    folds = 5
    order = np.random.default_rng(3).permutation(len(attempts))
    fold_of = np.empty(len(attempts), int)
    for k, i in enumerate(sorted(order, key=lambda i: attempts[i][0])):
        fold_of[i] = k % folds
    configs = [c.split(":") for c in opts.get("--configs", ["0.2:6:4e-4"])[0].split(",")]
    for uw, ep, lr in configs:
        uw, ep, lr = float(uw), int(ep), float(lr)
        per = {th: [None] * len(attempts) for th in ths}
        rates = {th: 0.0 for th in ths}
        for f in range(folds):
            train_ex = [e for e, k in zip(ex_att, fold_of) if k != f] + ex_mined
            model = adapt(base_path, R, train_ex, np.random.default_rng(f), uw, epochs=ep, lr=lr)
            for i, (j, l, a, b) in enumerate(att_judged):
                if fold_of[i] == f:
                    for th in ths:
                        per[th][i] = judge_attempt(model, j, l, a, b, th)
            for th in ths:
                rates[th] += everyday_rate(model, th) / folds
        report(f"w{uw} ep{ep} lr{lr}", per, rates)
        log(f"  ({time.time() - t0:.0f}s)")


if __name__ == "__main__":
    main()
