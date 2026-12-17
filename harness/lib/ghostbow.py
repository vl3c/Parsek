"""How far a ghost bows off the straight line between its recorded samples, read against the real
vessel beside it: `[expectations.logContracts] ghostPairBow` (todo GHOST-COAST-CHORD-BOB).

Pure. Reads the `[GhostNearVessel] sample` lines (Source/Parsek/Controllers/GhostNearVesselTrace.cs,
written while `ghostRenderTracing` is on). Two vessels coasting side by side drift apart smoothly, so
over one pair of samples the radial offset is a straight line to within millimetres; a ghost drawn on
the chord of a 3 s pair in low Mun orbit leaves 1.3 m in the middle. A push that lasts longer than
one pair hardly shows, which is why this is read per pair and not over the whole stretch.

Spec shape (under [expectations.logContracts]):
  ghostPairBow = [ { ghost = "bce61cff", fromUT = 3402969.162, pairSeconds = 3.0, pairs = 11,
                     minMeasured = 8, maxRadialM = 0.3 } ]
`ghost` is a recording id prefix and `fromUT` the time of a recorded sample. `pairs` pairs are read
from there; at least `minMeasured` of them must have lines at both ends and in the middle, and none
may bow more than `maxRadialM`.
"""

import re
from typing import Dict, List, Optional, Sequence, Tuple

KEY = "ghostPairBow"
MISS_PREFIX = "logContracts.ghostPairBow not satisfied: "
ITEM_KEYS: Tuple[str, ...] = ("ghost", "fromUT", "pairSeconds", "pairs", "minMeasured", "maxRadialM")
# A pair is measured when a line stands this close, in fractions of the pair, to each end and the middle.
MAX_GAP_FRACTION = 0.07

LINE_RE = re.compile(
    r"\[GhostNearVessel\] sample ghostRec=(?P<ghost>\S+) vesselPid=(?P<pid>[0-9]+) "
    r"packed=(?P<packed>True|False) ut=(?P<ut>\S+) frame=[0-9]+ "
    r"radialM=(?P<radial>\S+) alongM=(?P<along>\S+) crossM=(?P<cross>\S+)")
AXES = ("radial", "along", "cross")


def parse(lines) -> Dict[Tuple[str, str], List[Tuple[float, ...]]]:
    """{(ghost, vesselPid): [(ut, radial, along, cross), ...]} in log order."""
    pairs: Dict[Tuple[str, str], List[Tuple[float, ...]]] = {}
    for line in lines:
        m = LINE_RE.search(line)
        if m:
            pairs.setdefault((m["ghost"], m["pid"]), []).append(
                (float(m["ut"]),) + tuple(float(m[a]) for a in AXES))
    return pairs


def radial_bow(samples: Sequence[Tuple[float, ...]], start: float, seconds: float) -> Optional[float]:
    """The radial offset in the middle of one pair minus the line between its ends, or None when a
    line is missing at an end or in the middle."""
    near = []
    for at in (start, start + seconds / 2.0, start + seconds):
        best = min(samples, key=lambda s: abs(s[0] - at), default=None)
        if best is None or abs(best[0] - at) > MAX_GAP_FRACTION * seconds:
            return None
        near.append(best)
    (t0, r0), (t, r), (t1, r1) = ((s[0], s[1]) for s in near)
    return r - (r0 + (r1 - r0) * (t - t0) / (t1 - t0))


def evaluate(items: object, log_text: str) -> List[str]:
    """Mismatch strings for a spec's ``logContracts.ghostPairBow`` (empty: every item holds)."""
    if not isinstance(items, list) or not items:
        return []
    found = parse((log_text or "").split("\n"))
    out: List[str] = []
    for i, item in enumerate(items):
        want = "%s[%d] ghost %s: " % (MISS_PREFIX, i, item["ghost"])
        seconds = float(item["pairSeconds"])
        starts = [float(item["fromUT"]) + k * seconds for k in range(item["pairs"])]
        bows: List[Tuple[float, float]] = []
        for (ghost, _), samples in found.items():
            if ghost.startswith(item["ghost"]):
                bows.extend((s, b) for s in starts
                            for b in (radial_bow(samples, s, seconds),) if b is not None)
        measured = len({s for s, _ in bows})
        if measured < item["minMeasured"]:
            out.append("%s%d of %d pairs measured, %d needed" % (want, measured, len(starts), item["minMeasured"]))
        over = [(s, b) for s, b in bows if not abs(b) <= item["maxRadialM"]]
        if over:
            worst = max(over, key=lambda p: abs(p[1]))
            out.append("%s%d of %d pairs bow more than %.2f m, the worst %.3f m in the pair at UT %.2f"
                       % (want, len({s for s, _ in over}), measured, item["maxRadialM"], worst[1], worst[0]))
    return out


def validate(value: object) -> List[str]:
    """Spec errors for ``[expectations.logContracts] ghostPairBow``."""
    key = "expectations.logContracts.%s" % KEY
    if not isinstance(value, list) or not value:
        return ["%s: %r must be a non-empty list of tables" % (key, value)]
    errors: List[str] = []
    for i, item in enumerate(value):
        ik = "%s[%d]" % (key, i)
        if not isinstance(item, dict) or set(item) != set(ITEM_KEYS):
            errors.append("%s: %r must be a table with exactly the keys %s" % (ik, item, list(ITEM_KEYS)))
            continue
        if not isinstance(item["ghost"], str) or not re.match(r"^[0-9a-f]{8,}$", item["ghost"]):
            errors.append("%s.ghost: %r must be a recording id or at least its first 8 characters"
                          % (ik, item["ghost"]))
        for k in ("fromUT", "pairSeconds", "maxRadialM"):
            if isinstance(item[k], bool) or not isinstance(item[k], (int, float)) or not item[k] > 0:
                errors.append("%s.%s: %r must be a positive number" % (ik, k, item[k]))
        for k in ("pairs", "minMeasured"):
            if isinstance(item[k], bool) or not isinstance(item[k], int) or item[k] < 1:
                errors.append("%s.%s: %r must be a positive whole number" % (ik, k, item[k]))
        if not errors and item["minMeasured"] > item["pairs"]:
            errors.append("%s.minMeasured: %d can never be reached with %d pairs"
                          % (ik, item["minMeasured"], item["pairs"]))
    return errors
