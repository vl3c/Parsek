#!/usr/bin/env python3
"""How much a ghost swings against the real vessel it flies beside, from a KSP.log.

Reads the `[GhostNearVessel] sample ...` lines (Source/Parsek/Controllers/GhostNearVesselTrace.cs,
written while `ghostRenderTracing` is on) and prints, per ghost / vessel pair, the peak-to-peak swing
of the radial, along and cross offset in metres after the slow drift between the two is taken out
(a cubic fitted over each window of WINDOW_SECONDS). Two vessels coasting side by side leave
millimetres; a ghost drawn on straight chords between 3 s samples at the Mun leaves 1.3 m of radial
swing (todo GHOST-COAST-CHORD-BOB).

    python harness/tools/ghost_near_vessel.py <KSP.log or KSP.log.gz> [--ghost REC_ID_PREFIX]
"""

import argparse
import gzip
import re
import sys

WINDOW_SECONDS = 9.0
MIN_SAMPLES = 30

LINE_RE = re.compile(
    r"\[GhostNearVessel\] sample ghostRec=(?P<ghost>\S+) vesselPid=(?P<pid>[0-9]+) "
    r"packed=(?P<packed>True|False) ut=(?P<ut>\S+) frame=[0-9]+ "
    r"radialM=(?P<radial>\S+) alongM=(?P<along>\S+) crossM=(?P<cross>\S+)")
AXES = ("radial", "along", "cross")


def parse(lines):
    """{(ghost, vesselPid): [(ut, radial, along, cross), ...]} in log order."""
    pairs = {}
    for line in lines:
        m = LINE_RE.search(line)
        if m:
            pairs.setdefault((m["ghost"], m["pid"]), []).append(
                (float(m["ut"]),) + tuple(float(m[a]) for a in AXES))
    return pairs


def _solve(a, b):
    n = len(b)
    rows = [list(a[i]) + [b[i]] for i in range(n)]
    for i in range(n):
        p = max(range(i, n), key=lambda r: abs(rows[r][i]))
        rows[i], rows[p] = rows[p], rows[i]
        for r in range(i + 1, n):
            f = rows[r][i] / rows[i][i]
            rows[r] = [x - f * y for x, y in zip(rows[r], rows[i])]
    out = [0.0] * n
    for i in reversed(range(n)):
        out[i] = (rows[i][n] - sum(rows[i][j] * out[j] for j in range(i + 1, n))) / rows[i][i]
    return out


def swing(times, values):
    """Peak-to-peak of `values` after their least-squares cubic in `times` is removed."""
    mid = (times[0] + times[-1]) / 2.0
    half = (times[-1] - times[0]) / 2.0
    xs = [(t - mid) / half for t in times]
    sums = [sum(x ** k for x in xs) for k in range(7)]
    fit = _solve([[sums[i + j] for j in range(4)] for i in range(4)],
                 [sum(v * x ** i for x, v in zip(xs, values)) for i in range(4)])
    rest = [v - sum(c * x ** i for i, c in enumerate(fit)) for x, v in zip(xs, values)]
    return max(rest) - min(rest)


def measure(samples):
    """The worst window's swing per axis, or None when no whole window has MIN_SAMPLES."""
    worst = None
    start = 0
    while start < len(samples):
        end = start
        while end < len(samples) and samples[end][0] - samples[start][0] <= WINDOW_SECONDS:
            end += 1
        window = samples[start:end]
        if len(window) >= MIN_SAMPLES and window[-1][0] - window[0][0] >= WINDOW_SECONDS * 0.75:
            times = [s[0] for s in window]
            here = [swing(times, [s[i + 1] for s in window]) for i in range(3)]
            worst = here if worst is None else [max(a, b) for a, b in zip(worst, here)]
        start = end
    return worst


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("log")
    ap.add_argument("--ghost", default="", help="only this ghost recording id (prefix)")
    args = ap.parse_args(argv)
    opener = gzip.open if args.log.endswith(".gz") else open
    with opener(args.log, "rt", encoding="utf-8", errors="replace") as fh:
        pairs = parse(fh)
    shown = 0
    for (ghost, pid), samples in pairs.items():
        if not ghost.startswith(args.ghost):
            continue
        shown += 1
        worst = measure(samples)
        text = ("too few samples" if worst is None
                else " ".join("%sSwingM=%.3f" % (a, w) for a, w in zip(AXES, worst)))
        print("ghost=%s vesselPid=%s samples=%d ut=%.2f..%.2f %s"
              % (ghost, pid, len(samples), samples[0][0], samples[-1][0], text))
    if not shown:
        print("no [GhostNearVessel] samples (is ghostRenderTracing on in the lane?)")
    return 0 if shown else 1


if __name__ == "__main__":
    sys.exit(main())
