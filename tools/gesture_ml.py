"""Learns to spot letter gestures (C, V, X, D, <, >) in mouse motion, using numpy only.

How it decides (the app will do exactly the same in C#):
  * Each time the cursor rests (no move for 130 ms), look back over the motion since the last click.
  * Try every start point on a 50 ms grid from 0.3 s to 2.5 s back. Each try is a "window".
  * Turn each window into 84 numbers (features) and ask a small neural network what it is.
  * If the most confident letter over all windows passes a threshold, that letter fires.

Features of a window (see features()):
  * shape:  32 points spaced evenly along the path, centred and scaled to unit size (64 numbers)
  * timing: speed in 16 equal slices of the window's time, divided by the mean speed (16 numbers)
  * duration, size, path length / size, and how long the hand had rested just before (4 numbers)

Data:
  * letters: made by tools/synth.py (human-like timing), flowing in from real motion
  * everything else: real everyday mouse use (Boğaziçi dataset, CC BY 4.0), cut at rests like the app
  * the user's own practice attempts are only used for scoring, never for training
"""
import json
import math
import os
import sys

import numpy as np

import synth

PAUSE_MS = 130
GRID_MS = 50
MIN_BACK_MS = 300
MAX_BACK_MS = 2500
N_SHAPE = 32
N_SPEED = 16
N_FEAT = 2 * N_SHAPE + N_SPEED + 4
LETTERS = ["letterC", "letterV", "letterX", "letterD", "chevronLeft", "chevronRight", "letterS", "letterA"]
CLASSES = ["none"] + LETTERS


# ---------------------------------------------------------------- features

def features(t, x, y, rest_before_ms, scale=1.0):
    """t, x, y: float arrays of one window (ms, px). Returns N_FEAT floats or None if too small."""
    if len(t) < 6:
        return None
    dx, dy = np.diff(x), np.diff(y)
    seg = np.hypot(dx, dy)
    path = seg.sum()
    w, h = x.max() - x.min(), y.max() - y.min()
    size = max(w, h)
    if size < 12 * scale or path <= 0:
        return None
    # shape: even spacing along the path
    cum = np.concatenate([[0.0], np.cumsum(seg)])
    s = np.linspace(0, path, N_SHAPE)
    px, py = np.interp(s, cum, x), np.interp(s, cum, y)
    cx, cy = (x.max() + x.min()) / 2, (y.max() + y.min()) / 2
    shape = np.concatenate([(px - cx) / size, (py - cy) / size])
    # timing: speed per time slice
    dur = t[-1] - t[0]
    edges = np.linspace(t[0], t[-1], N_SPEED + 1)
    d_at = np.interp(edges, t, cum)
    speed = np.diff(d_at)
    mean = speed.mean()
    speed = speed / mean if mean > 0 else speed
    extra = np.array([
        math.log(max(dur, 1) / 1000.0),
        math.log(size / scale / 100.0),
        math.log(path / size),
        math.log1p(min(rest_before_ms, 1000) / 100.0),
    ])
    return np.concatenate([shape, speed, extra]).astype(np.float32)


THIN_MS = 6


def thin(t, x, y):
    """Keeps a point only if it comes at least THIN_MS after the last kept one (and always the last),
    so a 1000 Hz mouse looks like the 125 Hz recordings the model learned from."""
    if len(t) == 0:
        return t, x, y
    keep = [0]
    last = t[0]
    for i in range(1, len(t)):
        if t[i] - last >= THIN_MS:
            keep.append(i)
            last = t[i]
    if keep[-1] != len(t) - 1:
        keep.append(len(t) - 1)
    k = np.array(keep)
    return t[k], x[k], y[k]


def windows_at_rest(t, x, y, scale=1.0):
    """All windows ending at the last point (a rest). t must start after the last click.
    Yields (back_ms, features)."""
    t, x, y = thin(t, x, y)
    end = t[-1]
    gaps = np.diff(t, prepend=t[0])
    for back in range(MIN_BACK_MS, MAX_BACK_MS + 1, GRID_MS):
        start_t = end - back
        if start_t < t[0] - GRID_MS / 2:
            break
        i = int(np.searchsorted(t, start_t))
        if i >= len(t) - 5:
            continue
        rest = gaps[i] if i > 0 else 1000.0
        f = features(t[i:], x[i:], y[i:], rest, scale)
        if f is not None:
            yield back, f


def rests(t, min_gap=PAUSE_MS):
    """Indices of points after which the cursor rested (or the run ended)."""
    gap = np.diff(t)
    idx = list(np.nonzero(gap >= min_gap)[0])
    idx.append(len(t) - 1)
    return idx


# ---------------------------------------------------------------- the network

class MLP:
    def __init__(self, sizes, rng):
        self.W = [rng.normal(0, math.sqrt(2 / a), (a, b)).astype(np.float32) for a, b in zip(sizes[:-1], sizes[1:])]
        self.b = [np.zeros(b, np.float32) for b in sizes[1:]]
        self.mean = np.zeros(sizes[0], np.float32)
        self.std = np.ones(sizes[0], np.float32)

    def forward(self, X, keep=False):
        a = (X - self.mean) / self.std
        acts = [a]
        for i, (W, b) in enumerate(zip(self.W, self.b)):
            z = a @ W + b
            a = np.maximum(z, 0) if i < len(self.W) - 1 else z
            acts.append(a)
        z = a - a.max(axis=1, keepdims=True)
        p = np.exp(z)
        p /= p.sum(axis=1, keepdims=True)
        return (p, acts) if keep else p

    def train(self, X, Y, weights, epochs, rng, lr=2e-3, batch=512, l2=1e-5, log=print, keep_norm=False):
        if not keep_norm:  # keep_norm: fine-tuning a trained model, its input scaling stays
            self.mean = X.mean(axis=0)
            self.std = X.std(axis=0) + 1e-4
        m = [np.zeros_like(w) for w in self.W] + [np.zeros_like(b) for b in self.b]
        v = [np.zeros_like(w) for w in self.W] + [np.zeros_like(b) for b in self.b]
        step = 0
        n = len(X)
        for ep in range(epochs):
            order = rng.permutation(n)
            total = 0.0
            for k in range(0, n, batch):
                idx = order[k:k + batch]
                p, acts = self.forward(X[idx], keep=True)
                yb, wb = Y[idx], weights[idx]
                total += float(-(np.log(p[np.arange(len(idx)), yb] + 1e-9) * wb).sum())
                g = p.copy()
                g[np.arange(len(idx)), yb] -= 1
                g *= (wb / wb.sum())[:, None]
                grads_w, grads_b = [], []
                for i in range(len(self.W) - 1, -1, -1):
                    grads_w.insert(0, acts[i].T @ g + l2 * self.W[i])
                    grads_b.insert(0, g.sum(axis=0))
                    if i > 0:
                        g = (g @ self.W[i].T) * (acts[i] > 0)
                step += 1
                rate = lr * (0.5 * (1 + math.cos(math.pi * ep / epochs)))
                params = self.W + self.b
                grads = grads_w + grads_b
                for j, (P, G) in enumerate(zip(params, grads)):
                    m[j] = 0.9 * m[j] + 0.1 * G
                    v[j] = 0.999 * v[j] + 0.001 * G * G
                    mh = m[j] / (1 - 0.9**step)
                    vh = v[j] / (1 - 0.999**step)
                    P -= rate * mh / (np.sqrt(vh) + 1e-8)
            log(f"  epoch {ep + 1}/{epochs} loss {total / weights.sum():.4f}")

    def save(self, path, threshold, pick="longest", thresholds=None):
        json.dump({
            **({"thresholds": thresholds} if thresholds else {}),
            "classes": CLASSES, "pauseMs": PAUSE_MS, "gridMs": GRID_MS, "minBackMs": MIN_BACK_MS,
            "maxBackMs": MAX_BACK_MS, "nShape": N_SHAPE, "nSpeed": N_SPEED, "threshold": threshold,
            "pick": pick,
            "mean": self.mean.tolist(), "std": self.std.tolist(),
            "layers": [{"w": W.T.tolist(), "b": b.tolist()} for W, b in zip(self.W, self.b)],
        }, open(path, "w"))


def load(path):
    """A saved model: (MLP, threshold, pick)."""
    d = json.load(open(path))
    m = MLP([N_FEAT, 1, len(CLASSES)], np.random.default_rng(0))
    m.W = [np.array(l["w"], np.float32).T for l in d["layers"]]
    m.b = [np.array(l["b"], np.float32) for l in d["layers"]]
    m.mean = np.array(d["mean"], np.float32)
    m.std = np.array(d["std"], np.float32)
    m.thresholds = d.get("thresholds")
    return m, d["threshold"], d.get("pick", "longest")


def class_thresholds(model, threshold):
    """Threshold per class index (1..), from the model's per-letter thresholds if it has them."""
    per = getattr(model, "thresholds", None) or {}
    return np.array([per.get(c, threshold) for c in LETTERS])


def detect(model, t, x, y, scale=1.0, threshold=0.5, pick="longest"):
    """What the model would fire at this rest: (class index, confidence) or (0, best).
    pick="longest": of the windows confident about a letter, the one looking back furthest wins
    (the end of a C alone can look like a ＜, but the whole C is the longer window).
    pick="max": the single most confident window wins."""
    found = list(windows_at_rest(t, x, y, scale))
    if not found:
        return 0, 0.0
    p = model.forward(np.stack([f for _, f in found]))
    letters = p[:, 1:]
    top = letters.max(axis=1)
    ok = np.nonzero(top >= class_thresholds(model, threshold)[letters.argmax(axis=1)])[0]
    if len(ok) == 0:
        return 0, float(top.max())
    if pick == "max":
        w = int(ok[top[ok].argmax()])
    else:
        w = ok[-1]  # windows come shortest first: the last confident one looks back furthest
    c = int(letters[w].argmax()) + 1
    return c, float(letters[w, c - 1])
