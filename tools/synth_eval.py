"""Scores a model on the person's drawings and on held-out everyday motion, the way the app judges.

    python tools/synth_eval.py <user data folder> <work folder> <model.json> [<model.json> ...]

Drawings are split: even ones (per letter) were looked at while shaping synth.py, odd ones were not.
"""
import os
import pickle
import sys

import numpy as np

import gesture_ml as gm
import personalize as ps


def main():
    folder, work = sys.argv[1], sys.argv[2]
    att = ps.load_attempts(folder)
    seen, half = {}, []
    for a in att:
        k = seen.get(a[0], 0); seen[a[0]] = k + 1; half.append(k % 2)
    judged = []
    for l, t, x, y, s in att:
        e = ps.letter_end(t, x, y, s)
        judged.append((ps.rest_windows(t, x, y, s), l, t[0], t[e]))
    ev, h = pickle.load(open(os.path.join(work, "everyday-test-cache.pkl"), "rb"))
    for path in sys.argv[3:]:
        m, _, _ = gm.load(path)
        m.thresholds = None
        print(os.path.basename(path))
        for th in [0.9, 0.95, 0.97]:
            res = [ps.judge_attempt(m, j, l, a, b, th)[0] for j, l, a, b in judged]
            odd = [r for r, hf in zip(res, half) if hf]
            by = {}
            for r, (l, *_), hf in zip(res, att, half):
                if hf:
                    b = by.setdefault(l, [0, 0]); b[0] += 1; b[1] += r
            rate = sum(len(ps.play(m, j, th, tf)) for j, tf in ev) / h
            detail = " ".join(f"{gm.CLASSES.index(l)}:{v[1]}/{v[0]}" for l, v in by.items())
            print(f"  {th}: all {sum(res)}/{len(res)}  unseen half {sum(odd)}/{len(odd)} [{detail}]  everyday {rate:.2f}/h")


if __name__ == "__main__":
    main()
