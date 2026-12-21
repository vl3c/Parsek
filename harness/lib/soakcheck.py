"""Pure leak-soak judge behind the ``soak`` verifier row.

What it turns into a verdict: "no memory or storage leaks, no matter how many
times we cycle rewind + fast-forward". A soak lane runs the same cycle N times
and ends each one with a ``MemoryProbe label=<prefix><n>`` seam step; the probe
logs ONE line on the TestCommands tag:

    [Parsek][INFO][TestCommands] memprobe label=rff8-cycle3 collect=true gcBytes=... elapsed=2.1s

(``TestCommands/TestCommandMemoryProbe.cs``, ``FormatLine``). This module reads
those lines out of KSP.log, orders the cycle probes by the number after the
label prefix, drops the first ``warmup`` of them (caches fill, the first
rewind loads assets the later ones reuse) and judges the rest:

  - ``counts``: each named metric must stay EXACTLY equal across every
    post-warm-up probe (store sizes, object counts: a cycle that adds one row
    or one GameObject per pass is a leak, however small).
  - ``growth``: each named metric's least-squares slope per cycle over the
    post-warm-up probes must not exceed its limit (memory and bytes drift by
    noise, so a slope, not an equality, is the leak test; a one-off spike in
    the middle of the series barely moves it).

A missing probe (a gap in the cycle numbers), fewer probes than ``minProbes``,
a metric a probe does not carry, or a metric read as ``-1`` (the probe could not
measure it in that scene) is a problem too: a soak that measured nothing must
not pass. Every metric in ``counts`` and ``growth`` is reported with its first,
last, min, max and slope.

Report-only unless the block arms ``gating = true`` (the SOAK_ARMED_SPECS roster
in test_hlib.py). Side-effect-free, stdlib only: run.py hands in the log text.
"""

from __future__ import annotations

import copy
import re
from dataclasses import dataclass, field
from typing import Any, Dict, List, Optional, Sequence, Tuple

import saveparse

SOAK_BLOCK = "soak"
GATING_KEY = saveparse.GATING_KEY
PROBES_KEY = "probes"
WARMUP_KEY = "warmup"
COUNTS_KEY = "counts"
GROWTH_KEY = "growth"
MIN_PROBES_KEY = "minProbes"

SOAK_BLOCK_KEYS: Tuple[str, ...] = (
    GATING_KEY, PROBES_KEY, WARMUP_KEY, COUNTS_KEY, GROWTH_KEY, MIN_PROBES_KEY,
)

DEFAULT_WARMUP = 0
DEFAULT_MIN_PROBES = 3
# A slope needs two points after the warm-up.
MIN_JUDGED_PROBES = 2

STATUS_REPORT = saveparse.STATUS_REPORT
STATUS_PASS = saveparse.STATUS_PASS
STATUS_FAIL = saveparse.STATUS_FAIL
STATUS_SKIPPED = saveparse.STATUS_SKIPPED

# The seam verb and its line, mirrored from TestCommands/TestCommandMemoryProbe.cs
# (MemoryProbeSourceSyncTests in test_hlib.py).
MEMORYPROBE_VERB = "MemoryProbe"
LINE_PREFIX = "memprobe"
UNAVAILABLE = -1

# Every metric the probe line carries, in line order. The runtime / object / store
# keys are the `Metric("<key>", ...)` calls of ParsekTestCommandAddon.MemoryProbe.cs,
# the footprint keys TestCommandMemoryProbe.FootprintKeys; MemoryProbeSourceSyncTests
# keeps the tuple equal to the C# set.
RUNTIME_METRICS: Tuple[str, ...] = (
    "gcBytes", "unityAllocated", "unityReserved", "monoUsed", "monoHeap", "textureMemory",
)
OBJECT_METRICS: Tuple[str, ...] = (
    "gameObjects", "gameObjectsAll", "meshes", "materials", "textures", "vessels",
    "ghostMapVessels", "mapStateEntries", "ghostStates",
)
STORE_METRICS: Tuple[str, ...] = (
    "recordings", "trees", "ledgerActions", "gameStateEvents", "contractSnapshots",
    "baselines", "milestones", "rewindPoints", "supersedes", "retirements", "tombstones",
    "logRateKeys", "logOnChangeKeys",
)
FOOTPRINT_METRICS: Tuple[str, ...] = (
    "saveBytes", "saveFiles", "saveBytesNet", "saveFilesNet", "namedSaveBytes",
    "namedSaveFiles", "persistentBytes", "parsekBytes", "parsekFiles",
    "recordingsBytes", "recordingsFiles", "parsekSavesBytes", "parsekSavesFiles",
    "gameStateBytes", "gameStateFiles", "rewindPointsBytes", "rewindPointsFiles",
)
METRIC_KEYS: Tuple[str, ...] = (
    RUNTIME_METRICS + OBJECT_METRICS + STORE_METRICS + FOOTPRINT_METRICS)

_LINE_RE = re.compile(r"\[TestCommands\] " + LINE_PREFIX + r" label=(\S+)(.*)$")
_PAIR_RE = re.compile(r"([A-Za-z][A-Za-z0-9]*)=(-?[0-9]+)(?=\s|$)")
_LABEL_RE = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._-]*$")


# ---------------------------------------------------------------------------
# Parsing.
# ---------------------------------------------------------------------------

@dataclass(frozen=True)
class Probe:
    """One ``memprobe`` line: its label, its integer metrics, its line number."""

    label: str
    metrics: Dict[str, int]
    line: int


def parse_probes(log_text: Optional[str]) -> List[Probe]:
    """Every ``memprobe`` line in the log, in log order. Non-integer values (the
    ``elapsed=2.1s`` tail, ``collect=true``) are not metrics and are skipped."""
    out: List[Probe] = []
    for i, line in enumerate((log_text or "").splitlines(), start=1):
        m = _LINE_RE.search(line)
        if m is None:
            continue
        metrics = {k: int(v) for k, v in _PAIR_RE.findall(m.group(2))}
        out.append(Probe(m.group(1), metrics, i))
    return out


def cycle_number(label: str, prefix: str) -> Optional[int]:
    """The cycle number a label carries after ``prefix`` (``rff8-cycle10`` ->
    10), or None when the label is not ``prefix`` followed by digits only."""
    if not prefix or not label.startswith(prefix):
        return None
    rest = label[len(prefix):]
    return int(rest) if rest.isdigit() else None


def select_cycle_probes(probes: Sequence[Probe], prefix: str
                        ) -> Tuple[List[Tuple[int, Probe]], List[int]]:
    """The probes of the cycle series, ordered by cycle number, and the numbers
    that appeared more than once (the last line of a repeated label wins)."""
    by_n: Dict[int, Probe] = {}
    repeated: List[int] = []
    for p in probes:
        n = cycle_number(p.label, prefix)
        if n is None:
            continue
        if n in by_n and n not in repeated:
            repeated.append(n)
        by_n[n] = p
    return sorted(by_n.items()), sorted(repeated)


# ---------------------------------------------------------------------------
# Statistics.
# ---------------------------------------------------------------------------

def least_squares_slope(xs: Sequence[float], ys: Sequence[float]) -> float:
    """Ordinary least-squares slope of ys on xs; 0.0 for fewer than two points
    or a degenerate x spread."""
    n = len(xs)
    if n < 2 or n != len(ys):
        return 0.0
    mx = sum(xs) / n
    my = sum(ys) / n
    sxx = sum((x - mx) ** 2 for x in xs)
    if sxx == 0:
        return 0.0
    return sum((x - mx) * (y - my) for x, y in zip(xs, ys)) / sxx


@dataclass
class MetricSeries:
    key: str
    kind: str  # "count" or "growth"
    cycles: List[int] = field(default_factory=list)
    values: List[int] = field(default_factory=list)
    missing: List[int] = field(default_factory=list)
    unavailable: List[int] = field(default_factory=list)

    def summary(self) -> Dict[str, Any]:
        vals = self.values
        out: Dict[str, Any] = {"kind": self.kind, "n": len(vals)}
        if vals:
            out.update({"first": vals[0], "last": vals[-1], "min": min(vals),
                        "max": max(vals),
                        "slope": round(least_squares_slope(self.cycles, vals), 3)})
        if self.missing:
            out["missingIn"] = list(self.missing)
        if self.unavailable:
            out["unavailableIn"] = list(self.unavailable)
        return out


def _series(key: str, kind: str, judged: Sequence[Tuple[int, Probe]]) -> MetricSeries:
    s = MetricSeries(key, kind)
    for n, p in judged:
        if key not in p.metrics:
            s.missing.append(n)
            continue
        v = p.metrics[key]
        if v == UNAVAILABLE:
            s.unavailable.append(n)
            continue
        s.cycles.append(n)
        s.values.append(v)
    return s


# ---------------------------------------------------------------------------
# The [expectations.soak] spec surface.
# ---------------------------------------------------------------------------

def _is_int(v: Any) -> bool:
    return isinstance(v, int) and not isinstance(v, bool)


def validate_soak_expectations(block: Any) -> List[str]:
    """Validate ``[expectations.soak]`` (pre-launch, pure). None => no block =>
    valid. A block must judge something: at least one ``counts`` or ``growth``
    metric, every one a metric the probe line carries."""
    if block is None:
        return []
    prefix = "expectations." + SOAK_BLOCK
    if not isinstance(block, dict):
        return ["%s: must be a table" % prefix]
    errs: List[str] = []
    unknown = sorted(k for k in block if k not in SOAK_BLOCK_KEYS)
    if unknown:
        errs.append("%s: unknown key(s) %s (accepted: %s)"
                    % (prefix, unknown, list(SOAK_BLOCK_KEYS)))
    if GATING_KEY in block and not isinstance(block[GATING_KEY], bool):
        errs.append("%s.%s: %r must be a bool" % (prefix, GATING_KEY, block[GATING_KEY]))
    probes = block.get(PROBES_KEY)
    if not isinstance(probes, str) or not _LABEL_RE.match(probes):
        errs.append("%s.%s: %r must be a MemoryProbe label prefix (alphanumerics, '.', "
                    "'-', '_'; the cycle number follows it)" % (prefix, PROBES_KEY, probes))
    warmup = block.get(WARMUP_KEY, DEFAULT_WARMUP)
    if not _is_int(warmup) or warmup < 0:
        errs.append("%s.%s: %r must be a non-negative int" % (prefix, WARMUP_KEY, warmup))
        warmup = DEFAULT_WARMUP
    min_probes = block.get(MIN_PROBES_KEY, DEFAULT_MIN_PROBES)
    if not _is_int(min_probes) or min_probes < MIN_JUDGED_PROBES:
        errs.append("%s.%s: %r must be an int >= %d"
                    % (prefix, MIN_PROBES_KEY, min_probes, MIN_JUDGED_PROBES))
    elif min_probes < warmup + MIN_JUDGED_PROBES:
        errs.append("%s.%s: %d leaves fewer than %d probes after a warm-up of %d, so "
                    "nothing could be judged" % (prefix, MIN_PROBES_KEY, min_probes,
                                                 MIN_JUDGED_PROBES, warmup))
    counts = block.get(COUNTS_KEY, [])
    if not isinstance(counts, list) or not all(isinstance(c, str) for c in counts):
        errs.append("%s.%s: must be a list of metric names" % (prefix, COUNTS_KEY))
        counts = []
    growth = block.get(GROWTH_KEY, {})
    if not isinstance(growth, dict):
        errs.append("%s.%s: must be a table of metric = max slope per cycle"
                    % (prefix, GROWTH_KEY))
        growth = {}
    if not counts and not growth:
        errs.append("%s: names no metric to judge (counts and growth are both empty)" % prefix)
    seen = set()
    for key in counts:
        if key not in METRIC_KEYS:
            errs.append("%s.%s: %r is not a memprobe metric (known: %s)"
                        % (prefix, COUNTS_KEY, key, list(METRIC_KEYS)))
        if key in seen:
            errs.append("%s.%s: %r listed twice" % (prefix, COUNTS_KEY, key))
        seen.add(key)
    for key, limit in growth.items():
        if key not in METRIC_KEYS:
            errs.append("%s.%s: %r is not a memprobe metric (known: %s)"
                        % (prefix, GROWTH_KEY, key, list(METRIC_KEYS)))
        if key in seen:
            errs.append("%s.%s: %r is also in %s; a metric is judged one way"
                        % (prefix, GROWTH_KEY, key, COUNTS_KEY))
        if not isinstance(limit, (int, float)) or isinstance(limit, bool) or limit < 0:
            errs.append("%s.%s.%s: %r must be a non-negative number"
                        % (prefix, GROWTH_KEY, key, limit))
    return errs


def soak_expectation_warnings(expectations: Optional[Dict],
                              steps: Optional[Sequence[Dict]] = None) -> List[str]:
    """WARN (never refuse) when the driver steps carry fewer ``MemoryProbe`` steps
    whose label is ``<probes><n>`` than ``minProbes``: a mission may probe, but more
    often the prefix was misspelt and the run reports every probe missing."""
    block = (expectations or {}).get(SOAK_BLOCK)
    if not isinstance(block, dict) or not isinstance(block.get(PROBES_KEY), str):
        return []
    prefix = block[PROBES_KEY]
    min_probes = block.get(MIN_PROBES_KEY, DEFAULT_MIN_PROBES)
    found = set()
    for step in steps or []:
        step = step or {}
        if step.get("cmd") != MEMORYPROBE_VERB:
            continue
        label = (step.get("args") or {}).get("label")
        n = cycle_number(label, prefix) if isinstance(label, str) else None
        if n is not None:
            found.add(n)
    if _is_int(min_probes) and len(found) < min_probes:
        return ["expectations.%s: only %d `%s label=%s<n>` driver step(s) for minProbes=%s; "
                "the row reports the rest missing unless a mission probes"
                % (SOAK_BLOCK, len(found), MEMORYPROBE_VERB, prefix, min_probes)]
    return []


def declared_soak_block(expectations: Optional[Dict]) -> Optional[Dict]:
    block = (expectations or {}).get(SOAK_BLOCK)
    return copy.deepcopy(block) if isinstance(block, dict) else None


def gating_armed(expectations: Optional[Dict]) -> bool:
    block = (expectations or {}).get(SOAK_BLOCK)
    return isinstance(block, dict) and block.get(GATING_KEY) is True


# ---------------------------------------------------------------------------
# Evaluation.
# ---------------------------------------------------------------------------

@dataclass
class SoakResult:
    status: str
    gating: bool
    # (cycle number, label) of every series probe found, in cycle order.
    probes: List[Tuple[int, str]]
    judged: List[int]
    metrics: Dict[str, Dict[str, Any]]
    # Every problem that gates when armed.
    problems: List[str]
    declared: Optional[Dict]


def _missing_numbers(numbers: Sequence[int]) -> List[int]:
    if not numbers:
        return []
    present = set(numbers)
    return [n for n in range(min(numbers), max(numbers) + 1) if n not in present]


def _judge_series(s: MetricSeries, limit: Optional[float], problems: List[str]) -> None:
    if s.missing:
        problems.append("%s %s: missing from probe(s) %s" % (s.kind, s.key, s.missing))
    if s.unavailable:
        problems.append("%s %s: unmeasured (-1) in probe(s) %s"
                        % (s.kind, s.key, s.unavailable))
    if len(s.values) < MIN_JUDGED_PROBES:
        return
    if s.kind == "count":
        if len(set(s.values)) > 1:
            steps = ", ".join("%d=%d" % (n, v) for n, v in zip(s.cycles, s.values))
            problems.append("count %s: changed after warm-up (%s)" % (s.key, steps))
        return
    slope = least_squares_slope(s.cycles, s.values)
    if limit is not None and slope > limit:
        problems.append("growth %s: slope %.1f per cycle > limit %s (first=%d last=%d "
                        "max=%d over cycles %d..%d)"
                        % (s.key, slope, limit, s.values[0], s.values[-1], max(s.values),
                           s.cycles[0], s.cycles[-1]))


def evaluate_soak(expectations: Optional[Dict], log_text: Optional[str]) -> SoakResult:
    """Judge the declared soak block over the log. REPORT when unarmed, PASS /
    FAIL when ``gating = true``. A None log (KSP.log never read) is a problem."""
    block = declared_soak_block(expectations) or {}
    gating = block.get(GATING_KEY) is True
    prefix = block.get(PROBES_KEY) if isinstance(block.get(PROBES_KEY), str) else ""
    warmup = block.get(WARMUP_KEY, DEFAULT_WARMUP)
    warmup = warmup if _is_int(warmup) and warmup >= 0 else DEFAULT_WARMUP
    min_probes = block.get(MIN_PROBES_KEY, DEFAULT_MIN_PROBES)
    min_probes = min_probes if _is_int(min_probes) else DEFAULT_MIN_PROBES
    counts = [c for c in block.get(COUNTS_KEY) or [] if isinstance(c, str)]
    growth = {k: v for k, v in (block.get(GROWTH_KEY) or {}).items()
              if isinstance(v, (int, float)) and not isinstance(v, bool)}

    problems: List[str] = []
    if log_text is None:
        problems.append("KSP.log was not read; no probe could be judged")
    series, repeated = select_cycle_probes(parse_probes(log_text), prefix)
    numbers = [n for n, _ in series]
    for n in _missing_numbers(numbers):
        problems.append("probe %s%d missing (cycles %d..%d logged)"
                        % (prefix, n, min(numbers), max(numbers)))
    for n in repeated:
        problems.append("probe %s%d logged more than once; the last line was used" % (prefix, n))
    if len(series) < min_probes:
        problems.append("found %d probe(s) labelled %s<n>, fewer than minProbes=%d"
                        % (len(series), prefix, min_probes))
    judged = series[warmup:]
    if series and len(judged) < MIN_JUDGED_PROBES:
        problems.append("only %d probe(s) after a warm-up of %d; nothing to judge"
                        % (len(judged), warmup))

    report: Dict[str, Dict[str, Any]] = {}
    for key in counts:
        s = _series(key, "count", judged)
        _judge_series(s, None, problems)
        report[key] = s.summary()
    for key, limit in growth.items():
        s = _series(key, "growth", judged)
        _judge_series(s, float(limit), problems)
        summary = s.summary()
        summary["limit"] = limit
        report[key] = summary

    if not gating:
        status = STATUS_REPORT
    else:
        status = STATUS_FAIL if problems else STATUS_PASS
    return SoakResult(status=status, gating=gating,
                      probes=[(n, p.label) for n, p in series],
                      judged=[n for n, _ in judged], metrics=report,
                      problems=problems, declared=declared_soak_block(expectations))


def format_summary(result: SoakResult) -> str:
    """One greppable line for the harness log."""
    parts = []
    for key, s in result.metrics.items():
        if "first" in s:
            parts.append("%s=%s..%s(slope=%s)" % (key, s["first"], s["last"], s["slope"]))
        else:
            parts.append("%s=unmeasured" % key)
    return ("status=%s gating=%s probes=%d judged=%d problems=%d %s"
            % (result.status, result.gating, len(result.probes), len(result.judged),
               len(result.problems), " ".join(parts) or "-"))
