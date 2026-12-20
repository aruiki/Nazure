"""Scores model + template check, the same way personalize.py scores the model alone.

    python tools/tm_eval.py <user data folder> <base model.json> <boun npz folder> <work folder>

5 folds over the person's drawings: each fold's model is adapted on the other drawings (as in
personalize.py), and the other drawings are also its templates. Everyday false fires on the same
held-out 10 h (everyday-test-cache.pkl, written by personalize.py).
"""
import os
import pickle
import sys
import time

import numpy as np

import gesture_ml as gm
import personalize as ps
import templates as tm


def log(*a):
    print(*a, flush=True)


def play_tm(model, tpl, judged, gate, limit, first_t, top=4):
    fired = []
    begin = first_t
    for rt, backs, F in judged:
        keep = backs <= rt - begin + ps.GRID / 2
        if not keep.any():
            continue
        Fk = F[keep]
        letters = model.forward(Fk)[:, 1:]
        best = letters.max(axis=1)
        cand = np.nonzero(best >= gate)[0]
        if len(cand) == 0:
            continue
        cand = cand[np.argsort(-best[cand])][:top]
        D = tm.dirs(Fk[cand])
        winner, wd = None, None
        for w, d in zip(cand, D):
            c = int(letters[w].argmax()) + 1
            dist = tpl.distance(gm.CLASSES[c], d)
            if dist is not None and dist <= limit and (wd is None or dist < wd):
                winner, wd = c, dist
        if winner:
            fired.append((rt, winner))
            begin = rt + 1
    return fired


def judge(fired, label, t_done):
    upto = [e for e in fired if e[0] <= t_done + 1]
    ok = bool(upto) and gm.CLASSES[upto[-1][1]] == label and upto[-1][0] >= t_done - 1
    return ok, len(fired) - (1 if ok else 0)


def main():
    user_folder, base_path, boun, work = sys.argv[1:5]
    t0 = time.time()
    base, _, _ = gm.load(base_path)
    attempts = ps.load_attempts(user_folder)
    R = ps.replay_set(base, os.path.join(work, "replay-cache.npz"), None, boun)
    ex_att = ps.examples_cache(base, attempts)
    ev_judged, h = pickle.load(open(os.path.join(work, "everyday-test-cache.pkl"), "rb"))
    att_judged, ends = [], []
    for l, t, x, y, s in attempts:
        e = ps.letter_end(t, x, y, s)
        att_judged.append((ps.rest_windows(t, x, y, s), l, t[0], t[e]))
        lo = int(np.searchsorted(t, t[e] - gm.MAX_BACK_MS - 50))
        found = list(gm.windows_at_rest(t[lo:e + 1], x[lo:e + 1], y[lo:e + 1], s))
        ends.append((np.array([b for b, _ in found]), np.stack([f for _, f in found]) if found else np.zeros((0, gm.N_FEAT))))
    labels = [a[0] for a in attempts]
    log(f"ready {time.time() - t0:.0f}s")

    folds = 5
    order = np.random.default_rng(3).permutation(len(attempts))
    fold_of = np.empty(len(attempts), int)
    for k, i in enumerate(sorted(order, key=lambda i: attempts[i][0])):
        fold_of[i] = k % folds

    gates = [0.2, 0.4, 0.6]
    limits = [1.2, 1.5, 1.8, 2.2]
    grid = [(g, lim) for g in gates for lim in limits]
    res = {k: [None] * len(attempts) for k in grid}
    rate = {k: 0.0 for k in grid}
    for f in range(folds):
        train = [i for i in range(len(attempts)) if fold_of[i] != f]
        model = ps.adapt(base_path, R, [ex_att[i] for i in train], np.random.default_rng(f), 0.2)
        chosen = tm.pick_templates(base, [ends[i] for i in train], [labels[i] for i in train])
        by = {}
        for i, d in zip(train, chosen):
            if d is not None:
                by.setdefault(labels[i], []).append(d)
        tpl = tm.Templates(by)
        for g, lim in grid:
            for i, (j, l, a, b) in enumerate(att_judged):
                if fold_of[i] == f:
                    res[(g, lim)][i] = judge(play_tm(model, tpl, j, g, lim, a), l, b)
            rate[(g, lim)] += sum(len(play_tm(model, tpl, j, g, lim, tf)) for j, tf in ev_judged) / h / folds
        log(f"  fold {f + 1}/{folds} {time.time() - t0:.0f}s  typical {({k[-1] if k.startswith('letter') else k: round(v, 3) for k, v in tpl.typical.items()})}")
    for g, lim in grid:
        r = res[(g, lim)]
        by = {}
        for (ok, _), l in zip(r, labels):
            b = by.setdefault(l, [0, 0]); b[0] += 1; b[1] += ok
        detail = "  ".join(f"{l[-1] if l.startswith('letter') else l}:{b[1]}/{b[0]}" for l, b in by.items())
        log(f"gate {g} limit {lim}: yours {sum(x[0] for x in r)}/{len(r)} extra {sum(x[1] for x in r)} | everyday {rate[(g, lim)]:.2f}/h | {detail}")


if __name__ == "__main__":
    main()
