"""Refuses a letter model that has stopped seeing one of its letters.

    python tools/check_model.py <model.json> [<boun npz folder>] [--min 0.6]

Draws 120 synthetic examples of every letter (with real everyday motion before them, like the
app sees) and judges them at the model's own thresholds. Exits 1 if any letter is found less
often than --min. A model tuned on someone's drawings can lose a letter they never drew (12/21:
S and A at 0% after tuning on an old cache); this catches it before the model is put in use.
"""
import sys
import numpy as np
import gesture_ml as gm, synth, train


def main():
    args = sys.argv[1:]
    least = 0.6
    if "--min" in args:
        i = args.index("--min"); least = float(args[i + 1]); del args[i:i + 2]
    path = args[0]
    boun = args[1] if len(args) > 1 else "../_data/boun/npz"
    m, th, pick = gm.load(path)
    ev = train.Everyday(boun, train.TEST_USERS)
    rng = np.random.default_rng(999)
    bad = []
    for k in gm.LETTERS:
        ok = 0
        for _ in range(120):
            t, x, y = synth.gesture(k, rng)
            t, x, y, _ = train.with_context(t.astype(float), x.astype(float), y.astype(float), 0, rng, ev)
            ok += gm.CLASSES[gm.detect(m, t, x, y, threshold=th, pick=pick or "max")[0]] == k
        rate = ok / 120
        print(f"{k:13s} {rate:.0%}", flush=True)
        if rate < least:
            bad.append(k)
    if bad:
        print("NOT OK: hardly finds " + ", ".join(bad))
        sys.exit(1)
    print("ok")


if __name__ == "__main__":
    main()
