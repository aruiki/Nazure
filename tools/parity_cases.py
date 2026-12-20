"""Writes test cases so the C# model code can be checked against this Python code.

    python tools/parity_cases.py <model.json> <out cases.json>

Each case: a run of motion ending at a rest, the features of every window, the network's output
for each, and the final decision. DetectorTests (`dotnet run -- parity <model> <cases>`) recomputes them.
"""
import json
import sys

import numpy as np

import gesture_ml as gm
import synth


def load_model(path):
    return gm.load(path)


def main():
    model, th, pick = load_model(sys.argv[1])
    rng = np.random.default_rng(99)
    cases = []
    for kind in gm.LETTERS:
        for _ in range(3):
            t, x, y = synth.gesture(kind, rng)
            t, x, y = t.astype(float), x.astype(float), y.astype(float)
            if _ == 2:
                # like a 1000 Hz mouse: a point every millisecond, often several in the same one
                tt = np.arange(t[0], t[-1] + 1, 1.0)
                tt = np.sort(np.concatenate([tt, tt[rng.random(len(tt)) < 0.3]]))
                x, y = np.round(np.interp(tt, t, x)), np.round(np.interp(tt, t, y))
                t = tt
            feats = [f for _, f in gm.windows_at_rest(t, x, y)]
            probs = model.forward(np.stack(feats)) if feats else np.zeros((0, len(gm.CLASSES)))
            c, conf = gm.detect(model, t, x, y, threshold=th, pick=pick)
            cases.append({
                "pts": [[int(a), int(b), int(cc)] for a, b, cc in zip(t, x, y)],
                "features": [f.tolist() for f in feats],
                "probs": probs.tolist(),
                "decision": gm.CLASSES[c],
                "confidence": conf,
            })
    json.dump(cases, open(sys.argv[2], "w"))
    print(f"{len(cases)} cases -> {sys.argv[2]}")


if __name__ == "__main__":
    main()
