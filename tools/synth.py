"""Makes human-like mouse gestures for training, with the sigma-lognormal model of hand movement
(Plamondon's kinematic theory): a movement is a sum of overlapping strokes, each with a lognormal
speed profile, moving along a circular arc from a start direction to an end direction.

Shaped after real recordings: the hand flows into the letter from wherever it was (usually no rest
before), letters vary a lot in size, slant and roundness, and often end with a small flick.

    python tools/synth.py demo <out.png>      draws a grid of examples of every kind
"""
import math
import sys

import numpy as np

DT = 8.0  # ms between mouse samples (about 125 Hz)

KINDS = [
    "letterC", "letterV", "letterX", "letterD", "chevronLeft", "chevronRight", "letterS", "letterA",
    "shakeHorizontal", "shakeVertical", "circleCounterClockwise", "circleClockwise",
]


def stroke_velocity(t, t0, mu, sigma):
    """Lognormal speed profile, normalised to cover unit distance."""
    x = t - t0
    out = np.zeros_like(t)
    m = x > 1e-6
    xm = x[m]
    out[m] = np.exp(-((np.log(xm) - mu) ** 2) / (2 * sigma**2)) / (sigma * math.sqrt(2 * math.pi) * xm)
    return out


def render(strokes, t_end, rng):
    """strokes: list of dict(t0, mu, sigma, D, th0, th1). Returns (t, x, y) arrays, time in ms."""
    t = np.arange(0.0, t_end, DT) / 1000.0
    t = t + rng.uniform(-0.6, 0.6, size=t.shape) / 1000.0  # sampling jitter
    t.sort()
    vx = np.zeros_like(t)
    vy = np.zeros_like(t)
    for s in strokes:
        v = stroke_velocity(t, s["t0"], s["mu"], s["sigma"]) * s["D"]
        # fraction of the stroke done so far, from the lognormal CDF, sets the direction on the arc
        x = np.maximum(t - s["t0"], 1e-9)
        from math import erf
        frac = 0.5 * (1 + np.vectorize(erf)((np.log(x) - s["mu"]) / (s["sigma"] * math.sqrt(2))))
        th = s["th0"] + (s["th1"] - s["th0"]) * frac
        vx += v * np.cos(th)
        vy += v * np.sin(th)
    dt = np.diff(t, prepend=t[0])
    x = np.cumsum(vx * dt)
    y = np.cumsum(vy * dt)
    return t * 1000.0, x, y


def arc_length_for(chord, sweep):
    """Length of an arc whose chord is `chord` and which turns by `sweep` radians."""
    s = abs(sweep)
    if s < 1e-3:
        return chord
    return chord * (s / 2) / math.sin(s / 2) if s < 2 * math.pi - 1e-3 else chord * 4


def make_stroke(t0, dur, D, th0, th1, rng, sigma=None):
    """A stroke lasting about `dur` seconds (from start to near-stop)."""
    sigma = rng.uniform(0.18, 0.38) if sigma is None else sigma
    # lognormal: most of the movement happens within exp(mu +- 2 sigma); pick mu so that spans dur
    mu = math.log(dur / (2 * math.sinh(2 * sigma)))
    return dict(t0=t0, mu=mu, sigma=sigma, D=D, th0=th0, th1=th1)


def deg(a):
    return a * math.pi / 180


def letter_plan(kind, rng, approach=None):
    """Returns a list of (direction_start_deg, direction_end_deg, relative_length) for the letter.
    Screen y points down: 0 = right, 90 = down, 180 = left, -90 = up."""
    j = lambda s: rng.normal(0, s)
    if kind == "letterC":
        # counter-clockwise on screen, drawn one of two ways
        if approach is None:
            # the textbook way, from any direction: from the right side heading up, over the top,
            # down the left and back right along the bottom, sometimes closing into a loop
            sweep = rng.uniform(250, 420)
            start = -110 + j(25)
            n = int(rng.integers(1, 4))
            cuts = np.sort(rng.uniform(0.3, 0.7, n - 1)) if n > 1 else []
            marks = [0.0, *cuts, 1.0]
            return [(start - sweep * a, start - sweep * b, 0.5) for a, b in zip(marks, marks[1:])]
        # carried on from the move in (from below heading up, or from the left heading right): a small
        # hairpin over the top, then a wide bowl down the left and along the bottom
        a0 = approach
        end = -40 + j(35)  # the bottom of the bowl often swings up at the end
        sweep = (a0 - end) % 360
        if sweep < 200:
            sweep += 360
        sweep = min(sweep, 430)
        top = sweep * rng.uniform(0.3, 0.45)
        r_top, r_bowl = rng.uniform(0.08, 0.16), rng.uniform(0.28, 0.42)
        plan = [(a0, a0 - top, r_top), (a0 - top, a0 - sweep, r_bowl)]
        if rng.random() < 0.3:
            h = a0 - sweep
            plan.append((h, h - rng.uniform(20, 50), rng.uniform(0.06, 0.12)))
        return plan
    if kind == "letterV":
        a = 62 + j(12)
        b = -62 + j(12)
        return [(a + j(4), a + j(6), 1.0), (b + j(6), b + j(6), rng.uniform(0.8, 1.25))]
    if kind == "chevronLeft":
        a = 160 + j(8)
        b = 20 + j(8)
        return [(a + j(4), a + j(6), 1.0), (b + j(6), b + j(6), rng.uniform(0.8, 1.25))]
    if kind == "chevronRight":
        a = 20 + j(8)
        b = 160 + j(8)
        return [(a + j(4), a + j(6), 1.0), (b + j(6), b + j(6), rng.uniform(0.8, 1.25))]
    if kind == "letterX":
        # either diagonal first; then straight up, then the other diagonal
        mirror = rng.random() < 0.5
        a, c = (45 + j(10), 135 + j(10)) if not mirror else (135 + j(10), 45 + j(10))
        up = -90 + j(12)
        L = 1.0
        return [(a, a + j(5), L * 1.41), (up, up + j(5), L * rng.uniform(0.8, 1.1)), (c, c + j(5), L * 1.41)]
    if kind == "letterS":
        # two round parts: over the top counter-clockwise (from heading up-left round to heading
        # right at the waist), then the bottom clockwise (round to heading left)
        start = -150 + j(25)
        top = rng.uniform(160, 230)
        bottom = rng.uniform(150, 220)
        mid = start - top
        r_top, r_bot = rng.uniform(0.2, 0.3), rng.uniform(0.22, 0.34)
        return [(start, mid, r_top), (mid + j(10), mid + bottom, r_bot)]
    if kind == "letterA":
        # drawn without the bar, like an upside-down V: up to the right, then down to the right
        a = -64 + j(12)
        b = 64 + j(12)
        return [(a + j(4), a + j(6), 1.0), (b + j(6), b + j(6), rng.uniform(0.8, 1.25))]
    if kind == "letterD":
        # the stem ends at the top (down and back up, or drawn upwards), then the bowl goes
        # clockwise on screen: right, round and down, ending at the bottom heading left
        bowl_start = rng.uniform(-30, 10)
        sweep = rng.uniform(160, 240)
        bowl = (bowl_start, bowl_start + sweep, rng.uniform(1.4, 2.1))
        if rng.random() < 0.6:
            down = 90 + j(8)
            return [(down, down + j(4), 1.0), (down + 180 + j(6), down + 180 + j(4), rng.uniform(0.85, 1.0)), bowl]
        up = -90 + j(8)
        return [(up, up + j(4), 1.0), bowl]
    if kind in ("shakeHorizontal", "shakeVertical"):
        base = 0 if kind == "shakeHorizontal" else 90
        base += j(12)
        n = int(rng.integers(6, 11))
        return [(base + 180 * (i % 2) + j(8),) * 2 + (rng.uniform(0.7, 1.3),) for i in range(n)]
    if kind in ("circleCounterClockwise", "circleClockwise"):
        sign = -1 if kind == "circleCounterClockwise" else 1
        turns = rng.uniform(1.9, 3.0)
        start = rng.uniform(-180, 180)
        n = int(math.ceil(turns * 2))
        per = 360 * turns / n
        return [(start + sign * per * i, start + sign * per * (i + 1), 1.0) for i in range(n)]
    raise ValueError(kind)


def gesture(kind, rng, scale=1.0, travel=True):
    """One gesture as (t, x, y) int arrays, with a travel-in before and a rest after (no samples)."""
    approach = None
    if kind == "letterC" and travel and rng.random() < 0.5:
        # carried on from the move in, which comes mostly from below or from the left
        approach = -90 + rng.normal(0, 30) if rng.random() < 0.6 else -15 + rng.normal(0, 25)
    plan = letter_plan(kind, rng, approach)
    shake = kind.startswith("shake")
    size = rng.uniform(25, 90) if shake else float(np.exp(rng.uniform(math.log(60), math.log(260))))
    size *= scale
    speed = rng.uniform(0.6, 1.6)  # overall tempo
    strokes = []
    t = 0.0
    if travel:
        # flow in from somewhere: one stroke ending at the letter's start, overlapping it (no rest)
        dist = rng.uniform(30, 400) * scale
        if approach is None:
            th = rng.uniform(-math.pi, math.pi)
            th1 = th + deg(rng.normal(0, 25))
        else:
            # the letter carries straight on from the move in
            th1 = deg(approach + rng.normal(0, 8))
            th = th1 + deg(rng.normal(0, 20))
        dur = rng.uniform(0.2, 0.6)
        strokes.append(make_stroke(0.0, dur, dist, th, th1, rng))
        rest = rng.random() < 0.25
        # the hand has mostly slowed down by the time the letter starts
        t = dur * (rng.uniform(1.1, 1.5) if rest else rng.uniform(0.9, 1.15))
    letter = not shake and not kind.startswith("circle")
    for n_done, (a, b, rel) in enumerate(plan):
        sweep = deg(b - a)
        D = size * rel * (arc_length_for(1.0, sweep) if not shake else 1.0)
        if kind.startswith("circle"):
            D = size * math.pi * abs(b - a) / 360
        elif kind in ("letterC", "letterS"):
            # round parts: rel is the radius as a share of the letter's size
            D = size * rel * abs(sweep)
        elif kind == "letterD" and abs(b - a) > 90:
            # round parts: along a circle about as wide as the letter
            D = size * 0.5 * abs(sweep) * rel / 1.75
        dur = (0.16 + 0.0016 * D / scale) / speed
        if letter:
            dur *= 0.5  # letters are dashed off: about 0.3-0.7 s for the whole letter
        if kind == "letterC" and n_done == 0:
            dur *= 0.7  # the hairpin over the top is taken without slowing down much
        if shake:
            dur = rng.uniform(0.07, 0.13) / speed
        last = n_done == len(plan) - 1
        # the last stroke of a letter stops short (narrow speed profile), the hand does not drift to a halt
        strokes.append(make_stroke(t, dur, D, deg(a), deg(b), rng, rng.uniform(0.12, 0.24) if letter and last and kind != "letterC" else None))
        # the next stroke starts before this one ends: smooth corners (shakes barely overlap, or they cancel out)
        sharp = kind in ("letterV", "letterX", "chevronLeft", "chevronRight", "letterA")
        t += dur * (rng.uniform(0.9, 1.05) if shake else rng.uniform(0.6, 0.85) if sharp else rng.uniform(0.65, 0.9))
    if rng.random() < 0.4 and not shake:
        # end flick: a short stroke, often upward or continuing the last direction
        th = deg(rng.choice([-90, rng.uniform(-180, 180)]))
        strokes.append(make_stroke(t, rng.uniform(0.06, 0.15), size * rng.uniform(0.05, 0.18), th, th, rng))
        t += 0.1
    t_end = (t + 0.35) * 1000
    tt, x, y = render(strokes, t_end, rng)
    letter_start = strokes[1]["t0"] * 1000 if travel else 0.0
    if not shake and not kind.startswith("circle"):
        # people draw letters wider or narrower than the plan; stretch around where the letter starts
        i0 = int(np.searchsorted(tt, letter_start))
        k = float(np.exp(rng.normal(0.12, 0.18)))
        x = np.concatenate([x[:i0], x[i0] + (x[i0:] - x[i0]) * k]) if i0 < len(x) else x
    # drop the tail where the hand has stopped (the mouse sends nothing while still)
    sp = np.hypot(np.diff(x, prepend=x[0]), np.diff(y, prepend=y[0]))
    keep = np.nonzero(sp > 0.35)[0]
    last = keep[-1] + 1 if len(keep) else len(tt)
    tt, x, y = tt[:last], x[:last], y[:last]
    # pixels: the mouse reports whole pixels, and repeated positions are not sent
    xi, yi = np.round(x).astype(int), np.round(y).astype(int)
    m = np.ones(len(xi), bool)
    m[1:] = (np.diff(xi) != 0) | (np.diff(yi) != 0)
    gesture.letter_start = letter_start  # when the letter itself begins (ms), for labelling
    return tt[m].astype(np.int64), xi[m], yi[m]


def ordinary(rng, seconds=20.0, scale=1.0):
    """Everyday pointing: aimed moves between targets with small corrections, hovering, back-and-forth,
    and rests of various lengths. Used as "nothing" until real recordings are available."""
    strokes = []
    t = 0.0
    while t < seconds:
        r = rng.random()
        dist = float(np.exp(rng.uniform(math.log(20), math.log(900)))) * scale
        th = rng.uniform(-math.pi, math.pi)
        bend = deg(rng.normal(0, 25))
        dur = 0.15 + 0.12 * math.log2(1 + dist / (8 * scale)) * rng.uniform(0.7, 1.3)
        if r < 0.15:
            # back and forth between two places
            for k in range(int(rng.integers(2, 5))):
                a = th + math.pi * (k % 2)
                strokes.append(make_stroke(t, dur, dist, a, a + bend, rng))
                t += dur * rng.uniform(0.7, 1.3)
        elif r < 0.25:
            # hovering / small nudges while reading
            for _ in range(int(rng.integers(2, 6))):
                a = rng.uniform(-math.pi, math.pi)
                d = rng.uniform(3, 25) * scale
                strokes.append(make_stroke(t, rng.uniform(0.08, 0.2), d, a, a, rng))
                t += rng.uniform(0.08, 0.35)
        else:
            # an aimed move, often with an overshoot or a correction at the end
            strokes.append(make_stroke(t, dur, dist, th, th + bend, rng))
            t += dur * rng.uniform(0.6, 0.95)
            for _ in range(int(rng.choice([0, 0, 1, 1, 2]))):
                a = th + rng.normal(0, 0.8) + (math.pi if rng.random() < 0.5 else 0)
                d = dist * rng.uniform(0.03, 0.15)
                cd = rng.uniform(0.1, 0.25)
                strokes.append(make_stroke(t, cd, d, a, a, rng))
                t += cd * rng.uniform(0.6, 1.1)
        t += float(rng.choice([rng.uniform(0.0, 0.12), rng.uniform(0.13, 0.6), rng.uniform(0.6, 3.0)]))
    tt, x, y = render(strokes, (t + 0.3) * 1000, rng)
    sp = np.hypot(np.diff(x, prepend=x[0]), np.diff(y, prepend=y[0]))
    keep = sp > 0.35
    tt, x, y = tt[keep], x[keep], y[keep]
    xi, yi = np.round(x).astype(int), np.round(y).astype(int)
    m = np.ones(len(xi), bool)
    m[1:] = (np.diff(xi) != 0) | (np.diff(yi) != 0)
    return tt[m].astype(np.int64), xi[m], yi[m]


def demo(out):
    from PIL import Image, ImageDraw

    rng = np.random.default_rng(1)
    cell, per = 170, 8
    img = Image.new("RGB", (per * cell, len(KINDS) * (cell + 16)), "white")
    d = ImageDraw.Draw(img)
    for r, kind in enumerate(KINDS):
        for c in range(per):
            t, x, y = gesture(kind, rng)
            ox, oy = c * cell, r * (cell + 16)
            size = max(x.max() - x.min(), y.max() - y.min(), 1)
            k = (cell - 16) / size
            cx, cy = (x.max() + x.min()) / 2, (y.max() + y.min()) / 2
            n = len(t)
            for i in range(1, n):
                f = i / n
                d.line([(ox + cell / 2 + (x[i - 1] - cx) * k, oy + cell / 2 + (y[i - 1] - cy) * k),
                        (ox + cell / 2 + (x[i] - cx) * k, oy + cell / 2 + (y[i] - cy) * k)],
                       fill=(int(255 * f), 60, int(255 * (1 - f))), width=2)
            d.text((ox + 4, oy + cell), f"{kind} {t[-1] - t[0]}ms", fill="black")
    img.save(out)
    print(out)


if __name__ == "__main__":
    if sys.argv[1] == "demo":
        demo(sys.argv[2])
