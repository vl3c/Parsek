"""Pure flight-scene ghost census decisions: what SHOULD be drawn beside what IS.

``ghostlife.py`` counts the ghost meshes that appear and leave. A ghost that is never
spawned writes nothing there, and a ghost built with half its parts reads like a whole
one; both kinds of regression once flew green through every lane that watched the same
flight. The producer read here (``Source/Parsek/Ghost/FlightGhostCensus.cs`` for the
format, ``GhostPlaybackEngine.Census.cs`` for the facts) names every recording a CLOCK
puts in its window, with the reason for each one that is not drawn::

    [Parsek][INFO][GhostCensus] ut=<F1> warp=<F0> why=<change|heartbeat> expected=<n>
        drawn=<n> hidden=<n> skipped=<n> pending=<n> missing=<n> extra=<n>
        rows=<idx>:<recId8>:<state>:<visible>/<attached>/<snapshot>[xN][:<reason>];...
    [Parsek][INFO][GhostCensus] name idx=<int> rec=<8> recId=<id> debris=<T|F> vessel=<free text>

``rows=-`` is an empty census; the parts field is ``-`` when nothing is drawn. A row's
vessel is the newest ``name`` line of its index above it in the log (indices move when the
committed list changes, and the producer writes a new name line when they do).

States: ``drawn`` (expected and up with at least one visible part), ``extra`` (up though no
clock asks for it: an end hold, an older loop copy), ``hidden`` / ``skipped`` (not up, with
the rule that says so), ``pending`` (not up, no reason, under 5 s: a build), ``missing``
(not up, no reason, 5 s or more; or a build that failed, or a turn that threw, ``playback-failed``). ``visible`` counts the ghost's
active part objects, ``attached`` the parts the ghost's own books say are still on the ship,
``snapshot`` the parts it was built from.

DESIGNED REASONS (the producer's tokens): hidden = ``warp-hidden``, ``chain-shadowed``,
``anchor-refly-unstable``, ``distance``, ``coverage-retired``, ``anchor-retired``,
``destroyed-early``, ``exploded``, ``loop-pause``; skipped = every other
``GhostPlaybackSkipReason`` token, ``historical-not-replayed`` and
``mission-loop-unit-inactive`` first among them. NOT in the census: map, Tracking Station
and Space Center ghosts, and the ghosts the host draws outside the playback engine (a
claimed vessel's chain ghost).

The producer is gated by ``ghostRenderTracing``, which ``run.py`` pins off at stage, so a
spec that declares ``[expectations.flightCensus]`` must drive ``SetSetting
ghostRenderTracing=true``. A declared block over a log with no census line is a MISMATCH.
REPORT-ONLY unless the block declares ``gating = true``; the armed set is pinned by
``FLIGHTCENSUS_ARMED_SPECS`` in ``test_flightcensus.py``. Side-effect-free: ``run.py`` hands the log
text in. Plan: ``docs/dev/done/plans/flight-ghost-census.md``.
"""

from __future__ import annotations

import copy
import re
from dataclasses import dataclass, field
from typing import Any, Dict, List, Optional, Sequence, Tuple

import saveparse

CENSUS_SUBSYSTEM_TAG = "[GhostCensus]"

STATE_DRAWN = "drawn"
STATE_EXTRA = "extra"
STATE_HIDDEN = "hidden"
STATE_SKIPPED = "skipped"
STATE_PENDING = "pending"
STATE_MISSING = "missing"
STATES: Tuple[str, ...] = (
    STATE_DRAWN, STATE_EXTRA, STATE_HIDDEN, STATE_SKIPPED, STATE_PENDING, STATE_MISSING)
UP_STATES = (STATE_DRAWN, STATE_EXTRA)

_LINE_RE = re.compile(
    re.escape(CENSUS_SUBSYSTEM_TAG)
    + r" ut=(?P<ut>\S+) warp=(?P<warp>\S+) why=(?P<why>change|heartbeat)"
      r" expected=(?P<expected>\d+) drawn=(?P<drawn>\d+) hidden=(?P<hidden>\d+)"
      r" skipped=(?P<skipped>\d+) pending=(?P<pending>\d+) missing=(?P<missing>\d+)"
      r" extra=(?P<extra>\d+) rows=(?P<rows>\S+)\s*$")
_NAME_RE = re.compile(
    re.escape(CENSUS_SUBSYSTEM_TAG)
    + r" name idx=(?P<idx>\d+) rec=(?P<rec>\S+) recId=(?P<recId>\S+)"
      r" debris=(?P<debris>[TF]) vessel=(?P<vessel>.*?)\s*$")
_ROW_RE = re.compile(
    r"^(?P<idx>\d+):(?P<rec>[^:]*):(?P<state>[a-z]+):"
    r"(?:-|(?P<visible>\d+)/(?P<attached>\d+)/(?P<snapshot>\d+)(?:x(?P<copies>\d+))?)"
    r"(?::(?P<reason>\S+))?$")


@dataclass(frozen=True)
class CensusRow:
    rec_id: str      # the full id when a name line gave it, else the 8-character form
    vessel: str
    debris: bool
    state: str
    reason: str
    visible: Optional[int]
    attached: Optional[int]
    snapshot: Optional[int]
    copies: int

    @property
    def parts_whole(self) -> bool:
        """An up ghost shows every part its books say is on the ship, and has some."""
        return bool(self.attached) and self.visible == self.attached


@dataclass(frozen=True)
class CensusLine:
    ut: str
    why: str
    rows: Tuple[CensusRow, ...]


@dataclass
class FlightCensusSnapshot:
    parsed: bool = False
    error: str = ""
    lines: List[CensusLine] = field(default_factory=list)
    malformed: int = 0


def _parse_rows(text: str, names: Dict[int, Tuple[str, str, str, bool]]
                ) -> Optional[Tuple[CensusRow, ...]]:
    if text == "-":
        return ()
    rows: List[CensusRow] = []
    for part in text.split(";"):
        m = _ROW_RE.match(part)
        if m is None or m.group("state") not in STATES:
            return None
        short, rec_id, vessel, debris = names.get(
            int(m.group("idx")), ("", "", "?", False))
        if short != m.group("rec"):
            rec_id, vessel, debris = m.group("rec"), "?", False
        num = lambda key: None if m.group(key) is None else int(m.group(key))
        up = m.group("visible") is not None
        rows.append(CensusRow(
            rec_id=rec_id, vessel=vessel, debris=debris, state=m.group("state"),
            reason=m.group("reason") or "", visible=num("visible"),
            attached=num("attached"), snapshot=num("snapshot"),
            copies=(num("copies") or 1) if up else 0))
    return tuple(rows)


def parse_flight_census(log_text: Optional[str]) -> FlightCensusSnapshot:
    """Scan a collected KSP.log. ``None`` (never read) gives ``parsed=False``. A line that
    carries the tag but not the format, or whose totals disagree with its rows, is counted
    as malformed and read no further."""
    if log_text is None:
        return FlightCensusSnapshot(parsed=False, error="no log text")
    snap = FlightCensusSnapshot(parsed=True)
    names: Dict[int, Tuple[str, str, str, bool]] = {}
    for raw in log_text.splitlines():
        if CENSUS_SUBSYSTEM_TAG not in raw or "[Parsek]" not in raw:
            continue
        nm = _NAME_RE.search(raw)
        if nm is not None:
            names[int(nm.group("idx"))] = (
                nm.group("rec"), nm.group("recId"), nm.group("vessel"),
                nm.group("debris") == "T")
            continue
        m = _LINE_RE.search(raw)
        rows = None if m is None else _parse_rows(m.group("rows"), names)
        if rows is None or any(
                int(m.group(s)) != sum(1 for r in rows if r.state == s) for s in STATES):
            snap.malformed += 1
            continue
        snap.lines.append(CensusLine(ut=m.group("ut"), why=m.group("why"), rows=rows))
    return snap


# ---------------------------------------------------------------------------
# Spec surface.
# ---------------------------------------------------------------------------

GATING_KEY = saveparse.GATING_KEY
FLIGHT_CENSUS_BLOCK = "flightCensus"
MISSING_KEY = "missing"
VESSELS_KEY = "vessels"
DRAWN_KEY = "drawn"
PEAK_DRAWN_KEY = "peakDrawn"
PARTS_WHOLE_KEY = "partsWhole"
ALLOWED_REASONS_KEY = "allowedSkipReasons"
VESSEL_WINDOW_KEYS: Tuple[str, ...] = (DRAWN_KEY, PEAK_DRAWN_KEY)
FLIGHT_CENSUS_BLOCK_KEYS: Tuple[str, ...] = (
    GATING_KEY, MISSING_KEY, VESSELS_KEY, PARTS_WHOLE_KEY, ALLOWED_REASONS_KEY)

#: The window ``missing`` has when a declared block leaves it out: no recording may ever
#: be missing.
MISSING_DEFAULT: Dict[str, int] = {"max": 0}

STATUS_REPORT = saveparse.STATUS_REPORT
STATUS_PASS = saveparse.STATUS_PASS
STATUS_FAIL = saveparse.STATUS_FAIL


def validate_flight_census_expectations(block: Any) -> List[str]:
    """Pre-launch rejection of a malformed ``[expectations.flightCensus]``."""
    prefix = "expectations.%s" % FLIGHT_CENSUS_BLOCK
    if not isinstance(block, dict):
        return ["%s: must be a table" % prefix]
    errs: List[str] = []
    unknown = sorted(k for k in block if k not in FLIGHT_CENSUS_BLOCK_KEYS)
    if unknown:
        errs.append("%s: unknown key(s) %s (accepted: %s)"
                    % (prefix, unknown, ", ".join(FLIGHT_CENSUS_BLOCK_KEYS)))
    errs.extend(saveparse._validate_gating(prefix, block))
    if MISSING_KEY in block:
        errs.extend(saveparse._validate_window(
            "%s.%s" % (prefix, MISSING_KEY), block[MISSING_KEY]))
    if PARTS_WHOLE_KEY in block and not isinstance(block[PARTS_WHOLE_KEY], bool):
        errs.append("%s.%s: %r must be a bool"
                    % (prefix, PARTS_WHOLE_KEY, block[PARTS_WHOLE_KEY]))
    if ALLOWED_REASONS_KEY in block:
        reasons = block[ALLOWED_REASONS_KEY]
        if not isinstance(reasons, list) or not all(
                isinstance(r, str) and re.match(r"^[a-z0-9-]+$", r) for r in reasons):
            errs.append("%s.%s: must be a list of reason tokens (lower case and dashes)"
                        % (prefix, ALLOWED_REASONS_KEY))
    if VESSELS_KEY in block:
        errs.extend(_validate_vessels("%s.%s" % (prefix, VESSELS_KEY), block[VESSELS_KEY]))
    return errs


def _validate_vessels(prefix: str, vessels: Any) -> List[str]:
    if not isinstance(vessels, dict) or not vessels:
        return ["%s: must be a non-empty table of vessel names" % prefix]
    errs: List[str] = []
    for name in sorted(vessels):
        label = "%s.%s" % (prefix, name)
        windows = vessels[name]
        if not isinstance(windows, dict) or not windows:
            errs.append("%s: must be a table with %s" % (label, " / ".join(VESSEL_WINDOW_KEYS)))
            continue
        unknown = sorted(k for k in windows if k not in VESSEL_WINDOW_KEYS)
        if unknown:
            errs.append("%s: unknown key(s) %s (accepted: %s)"
                        % (label, unknown, ", ".join(VESSEL_WINDOW_KEYS)))
        for key in VESSEL_WINDOW_KEYS:
            if key in windows:
                errs.extend(saveparse._validate_window("%s.%s" % (label, key), windows[key]))
    return errs


def flight_census_expectation_warnings(expectations: Optional[Dict],
                                       steps: Optional[Sequence[Dict]] = None) -> List[str]:
    """A declared block with no step that turns the tracer on measures nothing."""
    if declared_flight_census_block(expectations) is None:
        return []
    for step in (steps or []):
        args = (step or {}).get("args") or {}
        if (step or {}).get("cmd") == "SetSetting" \
                and str(args.get("name")) == "ghostRenderTracing" \
                and str(args.get("value")).lower() == "true":
            return []
    return ["expectations.%s: declared with no `SetSetting ghostRenderTracing = true` step - "
            "the census is written only while that tracer is on, so this run will measure "
            "zero lines (a defined mismatch)" % FLIGHT_CENSUS_BLOCK]


def declared_flight_census_block(expectations: Optional[Dict]) -> Optional[Dict[str, Any]]:
    """The declared block (a copy, for the run's own record), or ``None``."""
    block = (expectations or {}).get(FLIGHT_CENSUS_BLOCK)
    return copy.deepcopy(block) if isinstance(block, dict) else None


def gating_armed(expectations: Optional[Dict]) -> bool:
    block = declared_flight_census_block(expectations)
    return block is not None and block.get(GATING_KEY) is True


# ---------------------------------------------------------------------------
# Facets and evaluation.
# ---------------------------------------------------------------------------

#: Distinct short part counts kept per run; the count beside it is exact.
MAX_PARTS_SHORT_ROWS = 40


def _vessel_facets(snapshot: FlightCensusSnapshot) -> Dict[str, Dict[str, int]]:
    recs: Dict[str, Dict[str, set]] = {}
    peak: Dict[str, int] = {}
    for line in snapshot.lines:
        up_now: Dict[str, int] = {}
        for row in line.rows:
            sets = recs.setdefault(row.vessel, {"expected": set(), "drawn": set()})
            if row.state != STATE_EXTRA:
                sets["expected"].add(row.rec_id)
            if row.state in UP_STATES:
                sets["drawn"].add(row.rec_id)
                up_now[row.vessel] = up_now.get(row.vessel, 0) + 1
        for name, count in up_now.items():
            peak[name] = max(peak.get(name, 0), count)
    return {name: {"expected": len(sets["expected"]), DRAWN_KEY: len(sets["drawn"]),
                   PEAK_DRAWN_KEY: peak.get(name, 0)}
            for name, sets in sorted(recs.items())}


def _ref(row: CensusRow) -> Dict[str, Any]:
    return {"recId": row.rec_id, "vessel": row.vessel}


def observed_flight_census_facets(snapshot: Optional[FlightCensusSnapshot]) -> Dict[str, Any]:
    """The measured facets, recorded on every readable log whether or not a block is
    declared: a lane writes its first windows from a report-only run."""
    if snapshot is None or not snapshot.parsed:
        return {}
    missing: Dict[str, Dict[str, Any]] = {}
    never: Dict[str, Dict[str, Any]] = {}
    drawn = set()
    reasons: Dict[str, Dict[str, int]] = {}
    short: Dict[Tuple[str, Optional[int], Optional[int]], Dict[str, Any]] = {}
    for line in snapshot.lines:
        for row in line.rows:
            if row.state in UP_STATES:
                drawn.add(row.rec_id)
                if not row.parts_whole:
                    short.setdefault(
                        (row.rec_id, row.visible, row.attached),
                        dict(_ref(row), ut=line.ut, visible=row.visible,
                             attached=row.attached, snapshot=row.snapshot))
                continue
            never[row.rec_id] = dict(_ref(row), state=row.state, reason=row.reason)
            if row.state == STATE_MISSING:
                missing.setdefault(row.rec_id, dict(_ref(row), ut=line.ut, reason=row.reason))
            elif row.reason:
                seen = reasons.setdefault("%s:%s" % (row.state, row.reason), {})
                seen[row.vessel] = seen.get(row.vessel, 0) + 1
    return {FLIGHT_CENSUS_BLOCK: {
        "lines": len(snapshot.lines),
        "changes": sum(1 for l in snapshot.lines if l.why == "change"),
        "malformed": snapshot.malformed,
        "peakExpected": max((sum(1 for r in l.rows if r.state != STATE_EXTRA)
                             for l in snapshot.lines), default=0),
        MISSING_KEY: len(missing),
        "missingRows": [missing[k] for k in sorted(missing)],
        # Expected at some point and never once up, with the last state seen. Not judged:
        # a designed hide lands here too, and a loop's hand-over can be shorter than a look.
        "neverDrawn": [never[k] for k in sorted(never) if k not in drawn],
        "reasons": {k: dict(sorted(v.items())) for k, v in sorted(reasons.items())},
        "partsShort": len(short),
        "partsShortRows": list(short.values())[:MAX_PARTS_SHORT_ROWS],
        VESSELS_KEY: _vessel_facets(snapshot),
    }}


@dataclass(frozen=True)
class FlightCensusResult:
    """``REPORT`` moves no verdict. ``FAIL`` (an armed block with a mismatch) becomes the
    ``flight_census_mismatch`` flag, PARSEK-FAIL(flight-census)."""

    status: str
    gating: bool
    mismatches: Tuple[str, ...]
    observed: Dict[str, Any]
    declared: Optional[Dict[str, Any]]
    parsed: Optional[bool]
    parse_error: str


def _judge(block: Dict[str, Any], facets: Dict[str, Any]) -> List[str]:
    out: List[str] = []
    if facets["lines"] == 0:
        out.append("%s: no census lines found (tracer off, or no flight scene with a "
                   "recording) - the block was declared, so this is a mismatch rather than "
                   "a vacuous pass" % FLIGHT_CENSUS_BLOCK)
    if facets["malformed"]:
        out.append("%s: %d census line(s) could not be read - the format moved without its "
                   "parser" % (FLIGHT_CENSUS_BLOCK, facets["malformed"]))
    before = len(out)
    saveparse._check_window("%s.%s" % (FLIGHT_CENSUS_BLOCK, MISSING_KEY),
                            block.get(MISSING_KEY, MISSING_DEFAULT), facets[MISSING_KEY], out)
    if len(out) > before:
        out.extend("%s.%s: rec=%s vessel=%r first at ut=%s reason=%s"
                   % (FLIGHT_CENSUS_BLOCK, MISSING_KEY, r["recId"], r["vessel"], r["ut"],
                      r["reason"] or "none") for r in facets["missingRows"])
    if block.get(PARTS_WHOLE_KEY) is True and facets["partsShort"]:
        out.append("%s.%s: %d drawn row(s) show fewer or more parts than are on the ship, "
                   "first %s" % (FLIGHT_CENSUS_BLOCK, PARTS_WHOLE_KEY, facets["partsShort"],
                                 facets["partsShortRows"][0]))
    if ALLOWED_REASONS_KEY in block:
        allowed = set(block[ALLOWED_REASONS_KEY])
        for key, vessels in facets["reasons"].items():
            if key.split(":", 1)[1] not in allowed:
                out.append("%s.%s: %s is not in the list, seen on %s"
                           % (FLIGHT_CENSUS_BLOCK, ALLOWED_REASONS_KEY, key, sorted(vessels)))
    for name, windows in sorted((block.get(VESSELS_KEY) or {}).items()):
        got = facets[VESSELS_KEY].get(name, {})
        for key in VESSEL_WINDOW_KEYS:
            if key in windows:
                saveparse._check_window(
                    "%s.%s.%s.%s" % (FLIGHT_CENSUS_BLOCK, VESSELS_KEY, name, key),
                    windows[key], got.get(key, 0), out)
    return out


def evaluate_flight_census(expectations: Optional[Dict],
                           snapshot: Optional[FlightCensusSnapshot]) -> FlightCensusResult:
    """Judge ``[expectations.flightCensus]``. A declared block over a log that was never
    read, or that holds no census line, is a mismatch and never a silent pass."""
    block = declared_flight_census_block(expectations)
    armed = gating_armed(expectations)
    observed = observed_flight_census_facets(snapshot)
    mismatches: List[str] = []
    if block is not None:
        if observed:
            mismatches = _judge(block, observed[FLIGHT_CENSUS_BLOCK])
        else:
            mismatches = ["%s: the log was never read" % FLIGHT_CENSUS_BLOCK]
    status = STATUS_REPORT if not armed else (STATUS_FAIL if mismatches else STATUS_PASS)
    return FlightCensusResult(
        status=status, gating=armed, mismatches=tuple(dict.fromkeys(mismatches)),
        observed=observed, declared=block,
        parsed=None if snapshot is None else snapshot.parsed,
        parse_error="" if snapshot is None else snapshot.error)
