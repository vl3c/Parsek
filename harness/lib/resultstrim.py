"""Which bulky files of OLD test flights may go (HARNESS-RESULTS-TRIM). Pure: no I/O.

``results/`` keeps three bulky things per run: the save copy (``<runId>_save*``), the
collected artifacts (``<runId>_shots``: pictures and KSP.log) and the part comparison
pictures (``<runId>_partparity``). The count-based retention passes in run.py bound each of
them per worktree, which over many worktrees and hundreds of lanes is still tens of GB.
This module decides, by AGE, what else may go. ``tools/trim_results.py`` does the I/O.

A run is touched only when EVERY one of these holds; anything unknown keeps it:

* it is older than ``KEEP_DAYS`` by its run id AND by the newest write to its files
  (``KEEP_DAYS_NOT_PASS`` when its verdict is not PASS);
* its result JSON is readable in the machine-wide results archive;
* no document cites it (``citation_stamps``) and no ``<runId>.keep`` file marks it.

Result files, logs, contact sheets and sidecars are never touched. Of the part comparison
pictures only those of parts that passed go: every picture of a part that failed, warned or
was flagged in ANY sweep still in the results dir stays, and while one of those sweeps has no
readable verdicts no part picture goes at all.
"""

from __future__ import annotations

import re
from dataclasses import dataclass
from datetime import datetime, timedelta, timezone
from typing import Any, Dict, FrozenSet, Iterable, List, Optional, Sequence, Set, Tuple

KEEP_DAYS = 3
KEEP_DAYS_NOT_PASS = 14
# run.py trims at most this often per worktree.
AUTO_INTERVAL_HOURS = 12

# The machine switch run.py reads (umbrella-relative). Absent, or any content but ``on``:
# run.py trims nothing. Only the owner creates it.
SWITCH_RELPATH: Tuple[str, ...] = ("automation", "results-trim.txt")
SWITCH_ON = "on"

KEEP_MARKER_SUFFIX = ".keep"
PICTURE_SUFFIXES = (".png", ".jpg", ".jpeg")

# hlib.format_run_id: ``<stamp>_<scenario>[_run<N>][_a<N>]``.
_RUN_ID_RE = re.compile(r"^(\d{4}-\d{2}-\d{2}_\d{4})_[A-Za-z0-9.-]+(?:_run\d+)?(?:_a\d+)?$")
_DIR_RE = re.compile(r"^(?P<run>.+?)_(?P<kind>save(?:-[a-z0-9]+)?|shots|partparity)$")
_CITATION_RE = re.compile(r"(\d{4}-\d{2}-\d{2})[_ T](\d{2}):?(\d{2})")
# The same shape for ``git grep -E``.
CITATION_GREP = "20[0-9]{2}-[0-9]{2}-[0-9]{2}[_ T][0-9]{2}:?[0-9]{2}"
# Part comparison lanes: their loose pictures stay, no verdict says which part they show.
_PART_LANE_RE = re.compile(r"^\d{4}-\d{2}-\d{2}_\d{4}_PPS?-")

REASON_RECENT = "recent"
REASON_CITED = "cited"
REASON_MARKED = "marked keep"
REASON_NOT_ARCHIVED = "not archived"
REASON_OK = "ok"


def switch_is_on(text: Optional[str]) -> bool:
    return text is not None and text.strip().lower() == SWITCH_ON


def run_stamp(run_id: str) -> Optional[str]:
    """``YYYY-MM-DD_HHMM`` of a run id, None for any other name."""
    m = _RUN_ID_RE.match(run_id or "")
    return m.group(1) if m else None


def split_bulky_dir(name: str) -> Optional[Tuple[str, str]]:
    """``(run id, kind)`` of a bulky results dir; kind is ``save``, ``shots`` or
    ``partparity`` (``_save-a`` / ``_save-b`` read as ``save``). None for anything else."""
    m = _DIR_RE.match(name or "")
    if m is None or run_stamp(m.group("run")) is None:
        return None
    return m.group("run"), m.group("kind").split("-")[0]


def citation_stamps(text: str) -> Set[str]:
    """Every minute a text names, as ``YYYY-MM-DD_HHMM``. A run is cited when its minute is:
    documents write a run as its id, as the bare stamp or as a plain date and time."""
    return {"%s_%s%s" % m for m in _CITATION_RE.findall(text or "")}


@dataclass(frozen=True)
class RunFacts:
    run_id: str
    newest_write_epoch: float
    archived: bool              # the archived result JSON parses and names this run
    verdict: Optional[str]
    marked_keep: bool = False


def decide_run(facts: RunFacts, cited: Iterable[str], now_epoch: float,
               keep_days: float = KEEP_DAYS,
               keep_days_not_pass: float = KEEP_DAYS_NOT_PASS) -> str:
    """``REASON_OK`` when the run's bulky files may go, else why it stays."""
    stamp = run_stamp(facts.run_id)
    if stamp is None:
        return REASON_NOT_ARCHIVED
    days = keep_days if facts.verdict == "PASS" else max(keep_days, keep_days_not_pass)
    cutoff = now_epoch - days * 86400.0
    try:
        started = datetime.strptime(stamp, "%Y-%m-%d_%H%M").replace(tzinfo=timezone.utc)
    except ValueError:
        return REASON_NOT_ARCHIVED
    if started.timestamp() > cutoff or facts.newest_write_epoch > cutoff:
        return REASON_RECENT
    if facts.marked_keep:
        return REASON_MARKED
    if stamp in cited:
        return REASON_CITED
    if not facts.archived:
        return REASON_NOT_ARCHIVED
    return REASON_OK


def select_shots_files(run_id: str, names: Sequence[str], ksp_log_archived: bool) -> List[str]:
    """Files of a ``_shots`` dir that go: its pictures, and KSP.log once the archive holds it
    whole. A part comparison lane's pictures stay."""
    out = [] if _PART_LANE_RE.match(run_id) else [
        n for n in names if n.lower().endswith(PICTURE_SUFFIXES)]
    if ksp_log_archived and "KSP.log" in names:
        out.append("KSP.log")
    return sorted(out)


def _non_empty_keys(value: Any) -> Set[str]:
    if isinstance(value, dict):
        return {str(k) for k in value}
    return {str(v) for v in value} if isinstance(value, (list, tuple)) else set()


@dataclass(frozen=True)
class SweepVerdicts:
    """One ``partparity-verdicts.json``: every case's part, and the parts not to touch."""
    part_of: Dict[str, str]
    flagged_parts: FrozenSet[str]
    # False for an invalid sweep: its flags count, its own pictures stay.
    trusted: bool = True


def read_sweep_verdicts(doc: Any) -> Optional[SweepVerdicts]:
    """None when the document cannot name every red and yellow part of its sweep."""
    if not isinstance(doc, dict) or not isinstance(doc.get("cases"), list):
        return None
    special = (_non_empty_keys(doc.get("pageStates")) | _non_empty_keys(doc.get("ownerFlagged"))
               | _non_empty_keys((doc.get("recompute") or {}).get("mismatches")))
    part_of: Dict[str, str] = {}
    flagged: Set[str] = set()
    for case in doc["cases"]:
        if not isinstance(case, dict) or not case.get("caseId") or not case.get("part"):
            return None
        cid, part = str(case["caseId"]), str(case["part"])
        part_of[cid] = part
        if case.get("verdict") != "pass" or case.get("reasons") or cid in special:
            flagged.add(part)
    return SweepVerdicts(part_of, frozenset(flagged), doc.get("invalidSubkind") is None)


def select_green_pictures(names: Sequence[str], verdicts: SweepVerdicts,
                          flagged_anywhere: Iterable[str]) -> List[str]:
    """The pictures of one sweep dir that go: ``<caseId>.<...>.png`` of a part flagged in no
    sweep. A picture of no known case stays."""
    if not verdicts.trusted:
        return []
    flagged = set(flagged_anywhere) | set(verdicts.flagged_parts)
    out = []
    for name in names:
        if not name.lower().endswith(PICTURE_SUFFIXES):
            continue
        # A case id may hold dots (``decoupler.0--basic--0106ee70``): longest prefix first.
        stem = name
        while "." in stem:
            stem = stem.rsplit(".", 1)[0]
            if stem in verdicts.part_of:
                if verdicts.part_of[stem] not in flagged:
                    out.append(name)
                break
    return sorted(out)


def auto_due(last_epoch: Optional[float], now_epoch: float,
             interval_hours: float = AUTO_INTERVAL_HOURS) -> bool:
    """False while the last trim is younger than the interval; a clock set back is due."""
    return last_epoch is None or not 0 <= now_epoch - last_epoch < interval_hours * 3600.0
