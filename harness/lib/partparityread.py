"""The read list: the gate of a part parity label that has no bands (design-part-ghost-parity.md
Appendix I). Pure; ``run.py`` and ``tools/part_parity_baseline.py`` read and write the files.

A mod pack's sweep has no baseline: a band for each view of thousands of cases would have to be
flown twice for every pin. What it has is a flight whose fails somebody looked at.
``harness/partparity/read-<profile>.json`` keeps those fails for each label, each with its size
and a reason. An armed lane reds on a fail that is not on the list, on a listed one that grew
well past the size it was read at, and on a case that is gone; a case that could be measured then
and cannot now makes the row INVALID.

A label with a baseline section keeps the band gate (``partparity.gate_sweep``).
"""

from __future__ import annotations

import fnmatch
import re
from typing import Any, Dict, List, Optional, Sequence, Tuple

import partparity as pp

READ_SCHEMA = "parsek-part-parity-read/1"
# A listed fail may read this many times its size, or this many fail lines more, whichever is
# larger; an unlisted numeric one must be this far over its line. Measured over 107 labels flown
# twice, 2026-12-22 to 2026-12-29 (Appendix I).
GROW_TIMES = 3.0
GROW_LINES = 3.0
NEW_LINES = 2.0

GATE_NEW_FAIL = "new-fail"
GATE_GREW = "grew"
READ_RED_KINDS: Tuple[str, ...] = (GATE_NEW_FAIL, GATE_GREW, pp.GATE_GONE)
NOTE_READ_FAIL = "read-fail"
NOTE_READ_FAIL_GONE = "read-fail-gone"
NOTE_JUST_OVER = "just-over-line"

_BODY_LINES = {"shape-blob-px": pp.SHAPE_BLOB_FAIL_PX, "shape-blob-pct": pp.SHAPE_BLOB_FAIL_PCT,
               "color-blob-px": pp.COLOR_BLOB_FAIL_PX}
_RENDERED_DIFFERS_RE = re.compile(r"^rendered-differs:structure(?:Start)?\.(.*) real=\w+ ghost=\w+$")


def read_file_name(profile: str) -> str:
    """``read-<profile>.json``: one file per install profile, one section per label."""
    return "read-%s.json" % profile


def _mesh_leaf(key: str) -> str:
    """The last two names of a mesh path, enough to know it by within its case."""
    return "/".join(key.split("/")[-2:])


def fail_name(fr: "pp.FailReason", verdict: "pp.CaseVerdict") -> Tuple[str, Optional[float]]:
    """What fails, and how far in fail lines (None: it has no size). The view and the route are
    not part of the name: a difference just over its line shows in one view today and in the next
    one tomorrow. A mesh, an asset, a flag and a missing effect are named."""
    _route, rest = pp._split_route(fr.reason)
    if fr.group in (pp.GROUP_COLOR, pp.GROUP_SHAPE):
        m = pp._NUMERIC_REASON_RE.match(rest)
        return fr.group, (float(m.group(3)) / _BODY_LINES[m.group(1)] if m else None)
    if fr.fx is not None:
        return fr.group, fr.fx[1].severity
    if fr.motion is not None:
        sev = pp.motion_severity(fr.motion[0], fr.motion[1], verdict.motion.measures)
        return fr.group, (sev[1] if sev is not None else None)
    m = _RENDERED_DIFFERS_RE.match(fr.reason)
    if m:
        return "%s:%s" % (fr.group, _mesh_leaf(m.group(1))), None
    if fr.group in (pp.GROUP_STRUCTURE, pp.GROUP_FX_STRUCTURE):
        side, _, key = rest.partition(":")
        return "%s:%s" % (side, _mesh_leaf(key)), None
    if fr.group in (pp.GROUP_FX_PREFIX + "presence", pp.GROUP_FX_PREFIX + "smoke"):
        # ``fx-side-a:flame:fx-missing`` -> ``fx:presence:flame:fx-missing``
        return ":".join([fr.group] + rest.split(":")[1:]), None
    if fr.group in (pp.GROUP_SKIN, pp.GROUP_ANY):
        return "%s:%s" % (fr.group, rest), None
    return fr.group, None


def case_fails(verdict: "pp.CaseVerdict", sidecar: Optional[Dict]) -> Dict[str, Optional[float]]:
    """Every fail of one case by name, with its largest size; empty for a case that passes, was
    not set up or is a reference. The same reasons the band gate reds on."""
    if verdict.verdict in (pp.VERDICT_ERROR, pp.VERDICT_REFERENCE):
        return {}
    out: Dict[str, Optional[float]] = {}
    for fr in pp.fail_reasons(verdict) + (
            pp.qualitative_differences(sidecar) if isinstance(sidecar, dict) else []):
        name, size = fail_name(fr, verdict)
        if name not in out or size is not None and size > (out[name] or 0.0):
            out[name] = size
    return out


def planned_cases(manifest: Dict) -> List[str]:
    return [e["caseId"] for e in manifest.get("cases") or []
            if isinstance(e, dict) and isinstance(e.get("caseId"), str)
            and e["caseId"] not in pp.ALL_CONTROL_IDS]


def _reason(why: Dict[str, str], cid: str) -> Optional[str]:
    """The reason of a case: its own id first, then the longest pattern that matches it."""
    if cid in why:
        return why[cid]
    hits = [p for p in why if fnmatch.fnmatchcase(cid, p)]
    return why[max(hits, key=lambda p: (len(p), p))] if hits else None


def build_read_section(runs: Sequence[Tuple[str, Dict, Dict[str, Optional[Dict]]]],
                       why: Dict[str, str], stamp: str) -> Tuple[Dict, List[str]]:
    """(the label's section from the flights that were read, newest last; the failing cases no
    ``why`` pattern gives a reason). What fails is what the newest one shows; an older one only
    widens the size of a fail both have."""
    _run, manifest, sidecars = runs[-1]
    planned = planned_cases(manifest)
    fails: Dict[str, Dict[str, Optional[float]]] = {}
    not_run: List[str] = []
    for cid in planned:
        side = sidecars.get(cid)
        if not isinstance(side, dict):
            not_run.append(cid)
            continue
        cv = pp.judge_case(side)
        if cv.verdict == pp.VERDICT_ERROR:
            not_run.append(cid)
            continue
        got = case_fails(cv, side)
        if got:
            fails[cid] = got
    for _r, _m, older in runs[:-1]:
        for cid, got in fails.items():
            side = older.get(cid)
            if isinstance(side, dict):
                for name, size in case_fails(pp.judge_case(side), side).items():
                    if size is not None and got.get(name) is not None and size > got[name]:
                        got[name] = size
    used = {p: t for p, t in why.items() if any(fnmatch.fnmatchcase(c, p) for c in fails)}
    section = {
        "runs": [r for r, _m, _s in runs], "writtenUtc": stamp, "cases": len(planned),
        "notRun": sorted(not_run), "why": used,
        "fails": {cid: {n: (None if s is None else round(s, 1)) for n, s in sorted(got.items())}
                  for cid, got in sorted(fails.items())}}
    return section, [cid for cid in sorted(fails) if not _reason(why, cid)]


def validate_read(doc: Any, profile: Optional[str] = None) -> List[str]:
    """Shape problems of a parsed read file (empty: usable). A fail with no reason is one."""
    if not isinstance(doc, dict):
        return ["read list is not a JSON object"]
    errors = []
    if doc.get("schema") != READ_SCHEMA:
        errors.append("read list schema=%s (expected %s)" % (doc.get("schema"), READ_SCHEMA))
    if profile is not None and doc.get("profile") != profile:
        errors.append("read list profile=%s (expected %s)" % (doc.get("profile"), profile))
    if not isinstance(doc.get("labels"), dict):
        return errors + ["read list has no labels object"]
    for label, s in sorted(doc["labels"].items()):
        at = "read list %s" % label
        if not isinstance(s, dict) or not isinstance(s.get("fails"), dict) \
                or not isinstance(s.get("why"), dict) or not isinstance(s.get("notRun"), list):
            errors.append("%s has no fails / why / notRun" % at)
            continue
        if not isinstance(s.get("cases"), int) or s["cases"] < 1 or not s.get("runs"):
            errors.append("%s has no runs or case count" % at)
        for p, text in s["why"].items():
            if not isinstance(text, str) or not text.strip():
                errors.append("%s: the reason of %s is empty" % (at, p))
        for cid, got in s["fails"].items():
            if not isinstance(got, dict) or not got or not all(
                    v is None or pp._num(v) is not None for v in got.values()):
                errors.append("%s/%s is not an object of fail sizes" % (at, cid))
            if _reason(s["why"], cid) is None:
                errors.append("%s/%s has no reason" % (at, cid))
    return errors


def grow_limit(size: float) -> float:
    return max(size * GROW_TIMES, size + GROW_LINES)


def gate_read(label: str, profile: Optional[str], manifest: Dict,
              sidecars: Dict[str, Optional[Dict]], verdicts: Sequence["pp.CaseVerdict"],
              section: Dict) -> "pp.GateResult":
    """The gate of one sweep against its read list."""
    reds: List[pp.GateFinding] = []
    notes: List[pp.GateFinding] = []
    lost: List[pp.GateFinding] = []
    used: List[str] = []
    listed = section["fails"]
    not_run = set(section["notRun"])
    planned = planned_cases(manifest)
    for cv in verdicts:
        cid, side = cv.case_id, sidecars.get(cv.case_id)
        if cv.verdict == pp.VERDICT_ERROR:
            text = ", ".join(cv.reasons[:2]) or "error"
            if cid in not_run:
                notes.append(pp.GateFinding(pp.NOTE_SETUP_FAULT, cid, text))
            elif cv.setup_status == pp.SETUP_CRASHED:
                reds.append(pp.GateFinding(GATE_NEW_FAIL, cid, "crashed (the ghost builder runs "
                                           "inside that guard): %s" % text))
            else:
                lost.append(pp.GateFinding(pp.GATE_UNMEASURED, cid, text))
            continue
        why_lost = pp.unmeasured_reason(side, manifest) if cid not in not_run else None
        if why_lost:
            lost.append(pp.GateFinding(pp.GATE_UNMEASURED, cid, why_lost))
        was = listed.get(cid) or {}
        now = case_fails(cv, side)
        for name, size in sorted(now.items()):
            text = name if size is None else "%s at %.1f fail lines" % (name, size)
            if name in was:
                if size is not None and was[name] is not None and size > grow_limit(was[name]):
                    reds.append(pp.GateFinding(GATE_GREW, cid, "%s, read at %.1f (limit %.1f)" % (
                        text, was[name], grow_limit(was[name]))))
                else:
                    reason = _reason(section["why"], cid)
                    used.append("%s %s <- %s" % (cid, name, reason))
                    notes.append(pp.GateFinding(NOTE_READ_FAIL, cid, "%s (%s)" % (text, reason)))
            elif size is not None and size < NEW_LINES:
                notes.append(pp.GateFinding(NOTE_JUST_OVER, cid, "%s, under %.1f" % (text, NEW_LINES)))
            else:
                reds.append(pp.GateFinding(GATE_NEW_FAIL, cid, "%s, not on the read list" % text))
        for name in sorted(set(was) - set(now)):
            notes.append(pp.GateFinding(NOTE_READ_FAIL_GONE, cid, "%s no longer fails" % name))
    swept = {cv.case_id for cv in verdicts}
    for cid in planned:
        if cid not in swept and cid not in not_run:
            lost.append(pp.GateFinding(pp.GATE_UNMEASURED, cid, "planned but no readable sidecar"))
    for cid in sorted(set(listed) - set(planned)):
        reds.append(pp.GateFinding(pp.GATE_GONE, cid, "on the read list but not planned by this sweep"))
    if len(planned) < section["cases"]:
        reds.append(pp.GateFinding(pp.GATE_GONE, None, "%d cases planned, %d when it was read"
                                   % (len(planned), section["cases"])))
    return pp.GateResult(label, profile, tuple(section["runs"]), reds, notes, used, lost)
