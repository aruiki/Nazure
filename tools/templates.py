"""Compares a candidate drawing with the person's own drawings (templates), Jackknife-style.

Shape only: the 32 evenly spaced points the model's features already hold are turned into 31
direction vectors (unit length), and two drawings are compared with dynamic time warping where
the cost of matching two steps is 1 - cos(angle between them) (Taranta et al., CHI 2017, after
Penny Pincher). Size, position and speed do not matter; the model takes care of those.

Used as a second opinion after the model: the model (made more willing) finds windows that may be
a letter; a window only runs if it is also close enough to the person's own drawings of that letter.
"""
import numpy as np

import gesture_ml as gm

BAND = 3  # how far the warping may stray from the diagonal, in steps


def dirs(F):
    """Direction vectors of window features: (n, 31, 2)."""
    F = np.atleast_2d(F)
    n = gm.N_SHAPE
    pts = np.stack([F[:, :n], F[:, n:2 * n]], axis=2)
    d = np.diff(pts, axis=1)
    norm = np.linalg.norm(d, axis=2, keepdims=True)
    return d / np.maximum(norm, 1e-6)


def dtw(a, T):
    """Distance from one drawing a (m, 2) to each template in T (k, m, 2)."""
    m = a.shape[0]
    cost = 1.0 - np.einsum("id,kjd->kij", a, T)  # (k, m, m)
    k = T.shape[0]
    inf = 1e9
    D = np.full((k, m + 1, m + 1), inf)
    D[:, 0, 0] = 0.0
    for i in range(1, m + 1):
        lo, hi = max(1, i - BAND), min(m, i + BAND)
        for j in range(lo, hi + 1):
            D[:, i, j] = cost[:, i - 1, j - 1] + np.minimum(np.minimum(D[:, i - 1, j], D[:, i, j - 1]), D[:, i - 1, j - 1])
    return D[:, m, m] / m


class Templates:
    """The person's drawings, by letter, with a per-letter yardstick: how far a drawing of that
    letter usually is from its nearest other drawing of the same letter."""

    def __init__(self, by_class):
        self.T = {c: np.stack(v) for c, v in by_class.items() if len(v) >= 2}
        self.typical = {}
        for c, T in self.T.items():
            nn = []
            for i in range(len(T)):
                d = dtw(T[i], np.delete(T, i, axis=0))
                nn.append(d.min())
            self.typical[c] = float(np.median(nn))

    def distance(self, c, D):
        """D: direction vectors of one candidate. Distance to the nearest drawing of letter c,
        in units of that letter's typical distance (1.0 = as close as the person's drawings
        usually are to each other). None if there are no drawings of c."""
        if c not in self.T:
            return None
        return float(dtw(D, self.T[c]).min()) / max(self.typical[c], 1e-3)


def pick_templates(base, windows_by_attempt, labels, rounds=2):
    """Where does each drawing's letter start? Starts at the base model's best window for the
    asked letter, then moves each drawing to the start that best agrees with the others' drawings
    of the same letter. windows_by_attempt: list of (backs, F) at the rest where the letter ended.
    Returns the chosen direction vectors per attempt (or None)."""
    D_all = [dirs(F) if len(F) else None for _, F in windows_by_attempt]
    choice = []
    for (backs, F), label in zip(windows_by_attempt, labels):
        if len(F) == 0:
            choice.append(None)
            continue
        p = base.forward(F)[:, gm.CLASSES.index(label)]
        choice.append(int(p.argmax()))
    for _ in range(rounds):
        new = []
        for i, label in enumerate(labels):
            if D_all[i] is None:
                new.append(None)
                continue
            others = [D_all[j][choice[j]] for j, l in enumerate(labels)
                      if l == label and j != i and D_all[j] is not None]
            if len(others) < 2:
                new.append(choice[i])
                continue
            O = np.stack(others)
            score = [np.sort(dtw(d, O))[:3].mean() for d in D_all[i]]
            new.append(int(np.argmin(score)))
        choice = new
    return [None if c is None else D_all[i][c] for i, c in enumerate(choice)]
