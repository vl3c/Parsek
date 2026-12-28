#!/usr/bin/env python3
"""Part ghost parity viewer: a static offline site over one or more sweep directories.

docs/dev/design-part-ghost-parity.md section 8. A sweep directory is what the C#
``PartParitySweep`` verb writes (``manifest.json``, schema ``parsek-part-parity/1``, and
per case ``<caseId>.png`` / ``<caseId>.thumb.png`` / ``<caseId>.part.json``), harvested by
``run.py`` into ``results/<runId>_partparity/<label>/``. This tool reads one or more of
them (shards, or two install profiles such as stock and ReStock) and writes:

  * ``index.html`` - the page: vanilla JS and CSS inline, no CDN, works from ``file://``.
  * ``data.js``    - every manifest and sidecar as ONE JS literal
    (``window.PARITY_DATA = {...};``), because a ``file://`` page cannot ``fetch`` JSON.

Images are never re-encoded: the page crops the atlas with CSS ``background-position``
and differences the two tiles with ``mix-blend-mode: difference`` (canvas pixel reads are
blocked on ``file://``, design D8). They are referenced IN PLACE by relative path, or
copied under ``<out>/img/<k>/`` (``--images copy``; the default when ``--out`` is given,
and the automatic fallback for a sweep on another drive, where no relative path exists).

Verdicts are NOT reimplemented here: every part case is judged by
``harness/lib/partparity.py`` (``judge_case`` / ``judge_view``), and the header's gate
checks are its ``check_controls`` / ``check_completeness`` / ``check_state_press``.
Controls are not judged as parts (design 6): a control's chip is its recorded outcome in
the manifest.

State cases (design Appendix D.7): a part groups part > skin > state > view. A state case
(any state but ``stowed``) carries two judged routes (``routes.event`` / ``routes.start``,
partparity's ``judge_route`` through ``judge_case``) and its ``stateFlags``; each view row
shows the stowed column (the paired stowed case's REAL tile, ``stowedCaseId``, when its
sweep is loaded, else the case's own ``ghost-stowed`` reference row), REAL, GHOST (event
route), GHOST (start route) and the DIFFERENCE. Sweeps of one profile merge (a stowed
sweep and its state sweeps join one part list); controls are exempt: each sweep's
controls keep their own id (``<profile>/<sweep>/<control>``) and controls section.

FX cases (design Appendix E.7; a sidecar with an ``fx`` block): an FX case joins its part's
skin like a state case. Under its body rows the page shows the plume strip (the strip PNG's
real and ghost rows playing in lock step), one row per FX view and layer (REAL, GHOST event,
GHOST start, DIFFERENCE crops of the FX atlas) with the judged entries of ``cv.fx``
(partparity's ``judge_fx``), and for an rcs case the known-difference row. A Waterfall case's
verdict ``reference`` and an optional control's ``n/a`` are neither good nor bad. A failing case
every reason of which ``harness/partparity/accepted.toml`` explains (``partparity.page_state``) reads
``known`` (the owner ruled on it by name) or ``accepted`` (a known cause that is not the ghost's),
counted apart from the fails; its judged verdict, the verdicts file and the gate are unchanged. An
``owner-flagged:<reason>`` chip stays on its case whatever the verdict.

Layout of this module: a PURE core (``build_site_data`` and the helpers it calls:
profile naming, case rows, facets, regression diff, cross-profile links,
``render_data_js``) that takes parsed content and returns plain data, unit-tested in
``harness/lib/test_part_parity_view.py``; and a thin I/O shell (``load_sweep``,
``plan_images``, ``main``).

Motion cases (design Appendix H.5; a sidecar with a ``motion`` block): the case shows its motion
section, the real and ghost frames of the motion atlas in lock step under one Play / Pause, a
0.25x toggle and a frame scrubber, with the timing chart (real and ghost progress against the
seconds since the press) beneath them, and the per-frame and per-transform tables under
Details. Verdicts, flags and measures are partparity's ``judge_motion``; a slow or late
control's normal route (``<controlId>--normal``) is shown as a control row under its control.
``--gif`` writes each motion case's animation (APNG by default, ``--gif-format gif``) from its
motion atlas, the tool and not the browser, and the case links it from its ``strips`` slot.

Usage::

    python harness/tools/part_parity_view.py <dir> [<dir> ...] [--baseline <dir>]
        [--out <dir>] [--images auto|copy|in-place] [--gif [--gif-format apng|gif]]

A ``<dir>`` may be written ``NAME=<dir>`` to name its profile explicitly. Sweeps merge by
profile; a manifest whose recorded profile is ``..`` (every sweep before S3's profile fix)
is named after its label, so a stowed sweep and its state sweeps merge only when passed as
``stock=<pp1> stock=<pp3> stock=<pp5>``. Default output:
``<first dir>/viewer/``. The tool refuses to write into the repository tree (except the
gitignored ``harness/results/``). Stdlib only; ASCII only.
"""

from __future__ import annotations

import argparse
import json
import math
import os
import re
import shutil
import struct
import sys
import urllib.parse
import zlib
from typing import Any, Callable, Dict, Iterable, List, Optional, Sequence, Tuple

_HERE = os.path.dirname(os.path.abspath(__file__))
_LIB = os.path.join(os.path.dirname(_HERE), "lib")
if _LIB not in sys.path:
    sys.path.insert(0, _LIB)

import partparity as pp  # noqa: E402

DATA_SCHEMA = "parsek-part-parity-view/1"
DATA_JS_FILE = "data.js"
INDEX_FILE = "index.html"
DEFAULT_OUT_LEAF = "viewer"
# --pinned: the committed baseline and accepted list (design section 10).
DEFAULT_PINNED_DIR = os.path.join(os.path.dirname(_HERE), pp.BASELINE_DIR_NAME)
DATA_JS_PREFIX = "window.PARITY_DATA = "

KIND_CONTROL = "control"
KIND_PART = "part"

# A control's chip: its recorded outcome, not a part verdict (design 6).
VERDICT_CONTROL_OK = "control-ok"
VERDICT_CONTROL_BAD = "control-bad"
# An optional control with no eligible subject on the install (pp.control_not_applicable).
VERDICT_CONTROL_NA = "control-na"
VERDICT_ORDER: Tuple[str, ...] = (
    VERDICT_CONTROL_BAD, VERDICT_CONTROL_OK, VERDICT_CONTROL_NA, pp.VERDICT_ERROR,
    pp.VERDICT_FAIL, pp.VERDICT_WARN, pp.PAGE_ACCEPTED, pp.PAGE_KNOWN, pp.VERDICT_PASS,
    pp.VERDICT_REFERENCE,
)
# The judged verdicts; ``reference`` (E.6) is counted beside them, never among them.
PART_VERDICTS: Tuple[str, ...] = (pp.VERDICT_PASS, pp.VERDICT_WARN, pp.VERDICT_FAIL,
                                  pp.VERDICT_ERROR)

# The page's reading order (owner): flagged first - fail, then warn, then error (a setup
# fault, not a ghost finding) - then pass. A part group's verdict is its worst skin by
# this order, so a part with one failing skin and one setup fault reads fail. An accepted or
# known difference ranks under every finding and over pass. A reference case (E.6) judges
# nothing, so any judged case outranks it.
SEVERITY: Dict[str, int] = {pp.VERDICT_FAIL: 5, pp.VERDICT_WARN: 4, pp.VERDICT_ERROR: 3,
                            pp.PAGE_ACCEPTED: 2, pp.PAGE_KNOWN: 1,
                            pp.VERDICT_PASS: 0, pp.VERDICT_REFERENCE: -1}

SKIN_BASE = "base"
SKIN_VARIANT = "variant"
SKIN_B9 = "b9"
SKIN_SCALED = "scaled"
SKIN_SHAPED = "shaped"
SKIN_PAINTED = "painted"
_SKIN_KIND_ORDER = {SKIN_BASE: 0, SKIN_VARIANT: 1, SKIN_B9: 2, SKIN_SCALED: 3, SKIN_SHAPED: 4,
                    SKIN_PAINTED: 5}
# GhostPartScaleFields.ModuleName (the resize module of a skins=scaled case).
PART_SCALE_MODULE = "TweakScale"
# PartParityShapeRules.ModuleOf (the modules of a skins=shaped case).
PART_SHAPE_MODULES = ("ProceduralPart", "ProceduralFairingBase", "ProceduralFairingSide",
                      "WingProcedural")
# PartParityPaintRules.Paints (the modules of a skins=painted case).
PART_PAINT_MODULES = ("KSPTextureSwitch", "TUPartVariant")
B9_MODULE = "ModuleB9PartSwitch"
TRIGGER_MAX_PHRASES = 2

# Regression mode (``--baseline``): a measure "moved" when it changed by more than these.
# The instrument is deterministic (Appendix B: identical sides read iou 1.0000), so the
# tolerances only absorb MSAA edge noise.
REG_BLOB_MOVE_PX = 8
REG_COLOR_MOVE_PX = 8
REG_IOU_MOVE = 0.002
# An FX measure is stochastic, so it "moved" past its own warn line (partparity's
# FX_THRESHOLDS): a smaller step is the noise a re-run of the same build shows.
_FXT = pp.FX_THRESHOLDS
REG_FX_MOVES: Tuple[Tuple[str, float], ...] = (
    ("lengthRatio", _FXT["lengthWarnFraction"]), ("widthRatio", _FXT["widthWarnFraction"]),
    ("directionDeg", _FXT["directionWarnDeg"]),
    ("crossSectionAreaRatio", _FXT["crossSectionAreaWarnMax"] - 1.0),
    ("crossSectionOffset", _FXT["crossSectionOffsetFail"]),
    ("chromaDistance", _FXT["chromaFail"] * _FXT["colourWarnFraction"]),
    ("hueL1", _FXT["hueL1Fail"] * _FXT["colourWarnFraction"]),
    ("brightnessRatio", _FXT["brightnessWarnMin"]),
)
REG_MOVED = "moved"
REG_NEW = "new"
REG_SAME = "same"
REG_GONE = "gone"

# A sidecar the row could not read.
SIDECAR_MISSING = "sidecar-missing"
SIDECAR_UNREADABLE = "sidecar-unreadable"

# Per-view keys carried to the page (the sidecar's view object minus bulky ones).
VIEW_FIELDS: Tuple[str, ...] = (
    "view", "width", "height", "realPx", "ghostPx", "andPx", "orPx",
    "realOnlyPx", "ghostOnlyPx", "realOnlyTolPx", "ghostOnlyTolPx",
    "realOnlyBlobPx", "ghostOnlyBlobPx", "realOnlyBlobPct", "ghostOnlyBlobPct",
    "bbox", "centroid", "touchesBorder", "colorOverlapPx", "colorOverPx",
    "colorBlobPx", "colorP99", "colorBlockMax", "iou", "matte",
)

# The state flag kinds the page filters on (design D.7), in this order.
STATE_FLAG_FILTER_KINDS: Tuple[str, ...] = (
    pp.FLAG_STATE_NOT_MODELLED_PREFIX.rstrip(":"), pp.FLAG_STATE_NOT_RECORDED,
    pp.FLAG_START_POSE_NOT_FIRST_FRAME, pp.FLAG_STATE_INVISIBLE,
    pp.FLAG_LIGHT_NOT_SHOWN_PREFIX.rstrip(":"), pp.FLAG_NO_EXHAUST_PREFIX.rstrip(":"),
)
ROUTES: Tuple[str, ...] = (pp.ROUTE_EVENT, pp.ROUTE_START)
# The FX families and states come after P6's (design E.7); ``light`` / ``lit`` are both.
FAMILY_ORDER: Tuple[str, ...] = pp.FAMILIES + tuple(
    f for f in pp.FX_FAMILIES if f not in pp.FAMILIES)
# The motion families and states come after P6's and P8's (design H.5).
FAMILY_ORDER = FAMILY_ORDER + tuple(f for f in pp.MOTION_FAMILIES if f not in FAMILY_ORDER)
STATE_ORDER: Tuple[str, ...] = pp.KNOWN_STATES + tuple(
    s for s in pp.FX_STATES if s not in pp.KNOWN_STATES)
STATE_ORDER = STATE_ORDER + tuple(s for s in pp.MOTION_STATES if s not in STATE_ORDER)
CONTEXT_ORDER: Tuple[str, ...] = pp.KNOWN_CONTEXTS + (pp.CONTEXT_PLATE,)
# The FX flag kinds the page filters on (the part before the first ``:`` of cv.fx.flags).
FX_FLAG_KNOWN_DIFFERENCE = pp.FLAG_RCS_KNOWN_DIFFERENCE_PREFIX.rstrip(":")
FX_FLAG_OWNER_FLAGGED = pp.FLAG_OWNER_FLAGGED_PREFIX.rstrip(":")
FX_FLAG_FILTER_KINDS: Tuple[str, ...] = (
    FX_FLAG_OWNER_FLAGGED, FX_FLAG_KNOWN_DIFFERENCE, pp.CAP_FX_UNSETTLED, pp.TAG_FX_NOT_PLATEAUED_PREFIX.rstrip(":"),
    pp.FLAG_FX_FRAMING_CLAMPED,
) + pp.FX_FLAGS_RAISE_TO_WARN
# The Reference filter (E.7): what an FX case's verdict is worth.
REF_JUDGED = "judged"
REF_REFERENCE = "reference"
# The FX side measures carried to the page (the hue histogram is bulky, and its comparison
# is ``hueL1``).
FX_SIDE_FIELDS: Tuple[str, ...] = tuple(k for k in pp.FX_SIDE_MEASURE_KEYS if k != "hueHistogram")
# The control set a manifest's settings recompute to, by kind (regression pairs controls
# by profile, kind and id, since a stowed sweep and its state sweeps share ctl-empty).
CONTROL_SET_STOWED = "stowed"
CONTROL_SET_ORBIT = "orbit"
CONTROL_SET_AIR = "air"
CONTROL_SET_FX_ORBIT = "fx-orbit"
CONTROL_SET_FX_AIR = "fx-air"

_PROFILE_RE = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$")
_NAMED_DIR_RE = re.compile(r"^([A-Za-z0-9][A-Za-z0-9._-]{0,63})=(.+)$")


# ---------------------------------------------------------------------------
# Pure core.
# ---------------------------------------------------------------------------

def sanitize_name(text: str) -> str:
    """Map to the profile alphabet ``[A-Za-z0-9._-]``; never empty, never all dots."""
    out = re.sub(r"[^A-Za-z0-9._-]", "-", text or "").strip("-")[:64]
    if not out or set(out) <= {"."}:
        return "sweep"
    return out


def profile_name(manifest: Optional[Dict], dir_name: str,
                 explicit: Optional[str] = None) -> Tuple[str, Optional[str]]:
    """The profile a sweep's cases are filed under, and a note when it is not the
    manifest's own. The manifest's ``profile`` is used when it is a plain name; the
    P2/P3 writer records the KSP root's last path segment, which on the harness installs
    reads ``..`` (``KSPUtil.ApplicationRootPath`` ends in ``KSP_x64_Data/../``), so such
    a value falls back to the sweep's ``label``, then the directory name."""
    recorded = manifest.get("profile") if isinstance(manifest, dict) else None
    if explicit:
        return sanitize_name(explicit), None
    if isinstance(recorded, str) and _PROFILE_RE.match(recorded) and set(recorded) - {"."}:
        return recorded, None
    label = manifest.get("label") if isinstance(manifest, dict) else None
    fallback = label if isinstance(label, str) and label.strip() else dir_name
    return sanitize_name(fallback), ("profile recorded as %r; named after the %s, so this "
                                     "sweep merges with no other: pass a stowed sweep and its "
                                     "state sweeps as NAME=DIR with one NAME to merge them" % (
                                         recorded, "label" if fallback is label else "directory"))


def ordered_case_ids(manifest: Optional[Dict], sidecar_ids: Iterable[str]) -> List[Tuple[str, bool]]:
    """Every case of a sweep, as (caseId, listedInManifest): the controls first (the
    run's control set in its order, design 4.5 / D.2, then any other known control on
    disk, then any other control the manifest records), then the manifest's planned
    cases in index order, then any sidecar on disk the manifest does not list, sorted."""
    on_disk = set(sidecar_ids)
    out: List[Tuple[str, bool]] = []
    seen = set()
    m = manifest if isinstance(manifest, dict) else {}
    recorded_controls = [c.get("id") for c in m.get("controls") or []
                         if isinstance(c, dict) and isinstance(c.get("id"), str)]
    for cid in list(pp.manifest_control_set(m)) + list(pp.ALL_CONTROL_IDS) + recorded_controls:
        if cid in seen or (cid not in recorded_controls and cid not in on_disk):
            continue
        seen.add(cid)
        out.append((cid, cid in recorded_controls))
    planned = [c for c in m.get("cases") or [] if isinstance(c, dict)
               and isinstance(c.get("caseId"), str)]
    planned.sort(key=lambda c: (c.get("index") if isinstance(c.get("index"), int) else 1 << 30,
                                c["caseId"]))
    for c in planned:
        if c["caseId"] not in seen:
            seen.add(c["caseId"])
            out.append((c["caseId"], True))
    for cid in sorted(on_disk - seen):
        out.append((cid, False))
    return out


def _min_iou(views: Sequence[Dict]) -> Optional[float]:
    vals = [pp._num(v.get("iou")) for v in views]
    vals = [v for v in vals if v is not None]
    return min(vals) if vals else None


def _blank(value: Any) -> Optional[str]:
    if value is None:
        return None
    text = str(value)
    return text if text != "" else None


def skin_proof(skin: Optional[Dict]) -> Dict[str, Any]:
    """The sidecar's skin block plus the fields to highlight: ``requested != real``
    (exact: the setup fault ``skin-not-applied``), ``real != ghost`` (case-insensitive,
    the way the builder matches a VARIANT: the ghost defect ``skin-mismatch``), and a
    ``snapshot`` that differs from ``real`` (what the ghost was built from). A name that
    was not read (null or empty) is never compared."""
    s = skin if isinstance(skin, dict) else {}
    proof = {k: s.get(k) for k in pp.SKIN_KEYS}
    marks: Dict[str, str] = {}
    req, real, snap, ghost = (_blank(s.get(k)) for k in ("requested", "real", "snapshot", "ghost"))
    if req is not None and real != req:
        marks["requested"] = marks["real"] = "setup"
    if real is not None and ghost is not None and real.lower() != ghost.lower():
        marks["real"] = marks.get("real", "ghost")
        marks["ghost"] = "ghost"
    if real is not None and snap is not None and real.lower() != snap.lower():
        marks["snapshot"] = "snapshot"
    proof["marks"] = marks
    return proof


def _control_index(manifest: Optional[Dict]) -> Dict[str, Dict]:
    out = {}
    for c in (manifest or {}).get("controls") or []:
        if isinstance(c, dict) and isinstance(c.get("id"), str):
            out[c["id"]] = c
    return out


def _summary_index(manifest: Optional[Dict]) -> Dict[str, Dict]:
    out = {}
    for c in (manifest or {}).get("cases") or []:
        if isinstance(c, dict) and isinstance(c.get("caseId"), str):
            out[c["caseId"]] = c
    return out


_MOTION_FLAG_PHRASES: Dict[str, str] = {
    pp.FLAG_MOTION_NOT_MODELLED: "the ghost does not show the motion",
    pp.FLAG_MOTION_SNAP: "the ghost snaps where stock animates",
    pp.FLAG_MOTION_STEPPED: "the ghost moves in steps",
}
_REASON_RES: Tuple[Tuple["re.Pattern[str]", Callable[["re.Match[str]"], str]], ...] = (
    (re.compile(r"^motion:flag:(.*)$"),
     lambda m: _MOTION_FLAG_PHRASES.get(m.group(1), "motion flag %s" % m.group(1))),
    (re.compile(r"^motion:lagS=unmeasured$"), lambda m: "lag not measured (the ghost never crossed t50)"),
    (re.compile(r"^motion:durationRatio=unmeasured$"),
     lambda m: "duration ratio not measured (the ghost never crossed t10 and t90)"),
    (re.compile(r"^motion:lagS=(-?[\d.]+)>([\d.]+)$"),
     lambda m: "ghost %s by %s s (line %s s)" % ("late" if not m.group(1).startswith("-") else "early",
                                                  m.group(1).lstrip("-"), m.group(2))),
    (re.compile(r"^motion:durationRatio=([\d.]+)$"), lambda m: "duration ratio %s" % m.group(1)),
    (re.compile(r"^motion:curveShapeDev=([\d.]+)>([\d.]+)$"),
     lambda m: "curve shape off by %s (line %s)" % (m.group(1), m.group(2))),
    (re.compile(r"^motion:angleMaxDevDeg=([\d.]+)>([\d.]+)$"),
     lambda m: "servo angle off by %s deg (line %s)" % (m.group(1), m.group(2))),
    (re.compile(r"^motion:no-motion-block$"), lambda m: "no motion block"),
    (re.compile(r"^motion:no-timing$"), lambda m: "no timing block"),
    (re.compile(r"^motion:frames=(\d+)<(\d+)$"),
     lambda m: "only %s frame(s), %s needed" % (m.group(1), m.group(2))),
    (re.compile(r"^motion:real-not-reached=(.*)<(.*)$"),
     lambda m: "the real motion never reached %s inside the window (max %s)" % (m.group(2), m.group(1))),
    (re.compile(r"^motion:last-frame:(.+)$"), lambda m: "last frame: %s" % reason_phrase(m.group(1))),
    (re.compile(r"^motion:(.+)$"), lambda m: "motion %s" % m.group(1)),
    (re.compile(r"^missing-rendered:(.*)$"), lambda m: "ghost missing mesh %s" % m.group(1)),
    (re.compile(r"^extra-rendered:(.*)$"), lambda m: "ghost has extra mesh %s" % m.group(1)),
    (re.compile(r"^shape-blob-px:([^=]*)=(\d+)$"),
     lambda m: "shape blob %s px in %s" % (m.group(2), m.group(1))),
    (re.compile(r"^shape-blob-pct:([^=]*)=([\d.]+)$"),
     lambda m: "shape blob %s%% of the box in %s" % (m.group(2), m.group(1))),
    (re.compile(r"^color-blob-px:([^=]*)=(\d+)$"),
     lambda m: "colour blob %s px in %s" % (m.group(2), m.group(1))),
    (re.compile(r"^skin-mismatch:real=(.*) ghost=(.*)$"),
     lambda m: "skin mismatch: real=%s ghost=%s" % (m.group(1), m.group(2))),
    (re.compile(r"^skin-not-applied:requested=(.*) real=(.*)$"),
     lambda m: "skin not applied: requested=%s real=%s" % (m.group(1), m.group(2))),
    (re.compile(r"^skin-not-modelled:b9$"),
     lambda m: "skin not modelled: the ghost shows this B9 subtype only in part (texture, material or module rules)"),
    (re.compile(r"^setup:(.*)$"), lambda m: "setup fault: %s" % m.group(1)),
    (re.compile(r"^(%s):(%s):(.+)$" % ("|".join(pp.FX_VIEWS), "|".join(pp.FX_LAYERS))),
     lambda m: "%s in %s" % (fx_measure_phrase(m.group(2), m.group(3)), m.group(1))),
    (re.compile(r"^missing-fx:(.*)$"), lambda m: "ghost missing effect %s" % m.group(1)),
    (re.compile(r"^extra-fx:(.*)$"), lambda m: "ghost has extra effect %s" % m.group(1)),
    (re.compile(r"^%s:capped at warn$" % re.escape(pp.CAP_FX_UNSETTLED)),
     lambda m: "effect did not converge (capped at warn)"),
    (re.compile(r"^flag:%s$" % re.escape(pp.FLAG_FX_NO_REAL_EFFECT)),
     lambda m: "the real part draws no effect (nothing to compare)"),
    (re.compile(r"^flag:%s$" % re.escape(pp.FLAG_FX_STRUCTURE_NOT_MEASURED)),
     lambda m: "the effect inventories were not compared"),
    (re.compile(r"^flag:%s$" % re.escape(pp.FLAG_FX_NOZZLE_NOT_MEASURED)),
     lambda m: "the nozzle diameter was not measured"),
    (re.compile(r"^flag:%s:(%s|%s):([^:]+):([^:]+):real=(\d+),ghost=(\d+)$" % (
        re.escape(pp.FLAG_FX_WEAK_CORE), pp.ROUTE_EVENT, pp.ROUTE_START)),
     lambda m: "%s route: weak %s core in %s (real %s px, ghost %s px)" % (
         m.group(1), m.group(3), m.group(2), m.group(4), m.group(5))),
    (re.compile(r"^%s$" % re.escape(pp.REASON_SUN_TRACKER_RESIDUAL)),
     lambda m: "sun tracker turned within its measured residual (picture not judged)"),
    (re.compile(r"^%s$" % re.escape(pp.REASON_SPIN_PHASE)),
     lambda m: "spinning loop caught at another phase (picture not judged)"),
    (re.compile(r"^%s:no-views$" % pp.ROUTE_START),
     lambda m: "start route not measured (a view has no start block)"),
    (re.compile(r"^(%s|%s):(.+)$" % (pp.ROUTE_EVENT, pp.ROUTE_START)),
     lambda m: "%s route: %s" % (m.group(1), reason_phrase(m.group(2)))),
    (re.compile(r"^flag:%s(%s|%s):(.*)$" % (re.escape(pp.FLAG_STATE_NOT_MODELLED_PREFIX),
                                             pp.ROUTE_EVENT, pp.ROUTE_START)),
     lambda m: "state not modelled on the %s route (%s)" % (m.group(1), m.group(2))),
    (re.compile(r"^flag:%s$" % re.escape(pp.FLAG_STATE_NOT_RECORDED)),
     lambda m: "state not recorded: the press reached the state but no part event was polled"),
    (re.compile(r"^flag:%s$" % re.escape(pp.FLAG_START_POSE_NOT_FIRST_FRAME)),
     lambda m: "start route not at its pose on the first frame"),
    (re.compile(r"^flag:%s(%s|%s)$" % (re.escape(pp.FLAG_LIGHT_NOT_SHOWN_PREFIX),
                                        pp.ROUTE_EVENT, pp.ROUTE_START)),
     lambda m: "stock shows no light here, so the %s route's no-info is not applicable" % m.group(1)),
    (re.compile(r"^flag:%s(%s|%s)$" % (re.escape(pp.FLAG_NO_EXHAUST_PREFIX),
                                        pp.ROUTE_EVENT, pp.ROUTE_START)),
     lambda m: "the engine has no exhaust, so the %s route's no-info is not applicable" % m.group(1)),
    (re.compile(r"^flag:(.*)$"), lambda m: "flag %s" % m.group(1)),
    (re.compile(r"^press-proof: ?(.*)$"),
     lambda m: "press proof contradicts the setup status: %s" % m.group(1)),
    (re.compile(r"^no-views$"), lambda m: "no measured view"),
    (re.compile(r"^%s$" % SIDECAR_MISSING), lambda m: "no sidecar on disk"),
    (re.compile(r"^%s$" % SIDECAR_UNREADABLE), lambda m: "sidecar unreadable"),
)


_FX_PRESENCE_PHRASES: Dict[str, str] = {
    pp.FX_REASON_FX_MISSING: "ghost draws no flame",
    pp.FX_REASON_FX_EXTRA: "ghost draws a flame the real part does not",
    pp.FX_REASON_SMOKE_MISSING: "ghost draws no smoke",
    pp.FX_REASON_SMOKE_EXTRA: "ghost draws smoke the real part does not",
}


def fx_measure_phrase(layer: str, token: str) -> str:
    """One FX finding's token (``length=0.72``, ``colour=hueL1 0.6``, ``fx-missing``)."""
    if token in _FX_PRESENCE_PHRASES:
        return _FX_PRESENCE_PHRASES[token]
    return "%s %s" % (layer, token.replace("=", " ", 1))


def reason_phrase(reason: str) -> str:
    """One partparity reason token in plain words (unknown tokens pass through)."""
    for rx, fn in _REASON_RES:
        m = rx.match(reason)
        if m:
            return fn(m)
    return reason


_ROUTE_OPT = r"^(?:(%s|%s):)?" % (pp.ROUTE_EVENT, pp.ROUTE_START)
_BLOB_PX_RE = re.compile(_ROUTE_OPT + r"shape-blob-px:([^=]*)=")
_BLOB_PCT_RE = re.compile(_ROUTE_OPT + r"shape-blob-pct:([^=]*)=")


def trigger_line(reasons: Sequence[str], limit: int = TRIGGER_MAX_PHRASES) -> str:
    """What triggered a verdict, in one short line: the first ``limit`` distinct phrases
    (a shape blob's px and % of one view of one route collapse to the px phrase), then
    ``+n more``.
    Empty for a case with no reason (a pass)."""
    phrases: List[str] = []
    px_views = {(m.group(1), m.group(2)) for m in (_BLOB_PX_RE.match(r) for r in reasons) if m}
    for r in reasons:
        m = _BLOB_PCT_RE.match(r)
        if m and (m.group(1), m.group(2)) in px_views:
            continue
        p = reason_phrase(r)
        if p not in phrases:
            phrases.append(p)
    if not phrases:
        return ""
    head = "; ".join(phrases[:limit])
    return head + (" (+%d more)" % (len(phrases) - limit) if len(phrases) > limit else "")


def trigger_reasons(cv: "pp.CaseVerdict", sidecar: Dict) -> List[str]:
    """A case's reasons in the order its trigger line reads them: partparity's own order, but
    for an FX case each fail-level FX reason comes before the warn-level ones, and the FX
    half comes first when it is worse than everything else that judged the case (a trigger
    must name what decided the verdict; what else judged it is ``judge_case`` without the
    ``fx`` block: the routes, the skin, the state flags, the setup)."""
    reasons = list(cv.reasons)
    if cv.fx is None:
        return reasons
    warn = {pp.fx_reason(e.route, e.view, e.layer, f.reason) for e in cv.fx.entries
            for f in e.findings if f.level == pp.VERDICT_WARN}
    mine = set(cv.fx.reasons)
    own = [r for r in reasons if r in mine]
    own.sort(key=lambda r: 1 if r in warn or r.startswith("flag:") else 0)
    rest = [r for r in reasons if r not in mine]
    cap = [r for r in rest if r == pp.REASON_FX_UNSETTLED]
    rest = [r for r in rest if r != pp.REASON_FX_UNSETTLED]
    other = pp.judge_case(dict(sidecar, fx=None)).verdict
    if pp._RANK[cv.fx.verdict] > pp._RANK[other]:
        return own + rest + cap
    return rest + own + cap


def worst(verdicts: Iterable[str]) -> str:
    """The worst part verdict by SEVERITY (pass when there is none; ``reference`` only when
    every case is a reference one)."""
    out: Optional[str] = None
    for v in verdicts:
        if out is None or SEVERITY.get(v, 0) > SEVERITY.get(out, 0):
            out = v
    return out or pp.VERDICT_PASS


ImageUrl = Callable[[str], Optional[str]]


def state_label(state: Optional[str], context: Optional[str]) -> str:
    """A state sub-block's name: the state word, with the context when it is not
    ``alone`` (``stowed (stacked)``, ``semi (air)``)."""
    st = state or pp.STATE_STOWED
    ctx = context or pp.CONTEXT_ALONE
    return st if ctx == pp.CONTEXT_ALONE else "%s (%s)" % (st, ctx)


def state_word(state: Optional[str]) -> str:
    """The state word without the same-word tiebreak of design D.1 (``deployed-m3`` ->
    ``deployed``), what the state filter selects on."""
    st = state or pp.STATE_STOWED
    return st.split(pp.STATE_TIEBREAK_PREFIX, 1)[0]


def is_rest_case(row: Dict) -> bool:
    """The stowed case of a part / skin at ``stowed`` / ``alone``: the case a state case
    pairs with (``stowedCaseId``), and the only kind a stowed sweep holds."""
    return ((row.get("state") or pp.STATE_STOWED) == pp.STATE_STOWED
            and (row.get("context") or pp.CONTEXT_ALONE) == pp.CONTEXT_ALONE)


def control_set_kind(manifest: Optional[Dict]) -> str:
    """Which control set a sweep's settings recompute to (``partparity.control_set``)."""
    ids = pp.manifest_control_set(manifest)
    if ids == pp.CONTROL_IDS:
        return CONTROL_SET_STOWED
    if ids == pp.CONTROL_IDS_FX_ORBIT:
        return CONTROL_SET_FX_ORBIT
    if ids == pp.CONTROL_IDS_FX_AIR:
        return CONTROL_SET_FX_AIR
    return CONTROL_SET_AIR if ids == pp.CONTROL_IDS_AIR else CONTROL_SET_ORBIT


def _measure_row(v: Dict) -> Dict[str, Any]:
    """One view's (or one view's start block's) measures plus partparity's view verdict."""
    jv = pp.judge_view(v)
    row = {k: v.get(k) for k in VIEW_FIELDS}
    row["verdict"], row["reasons"] = jv.verdict, list(jv.reasons)
    row["trigger"] = trigger_line(jv.reasons)
    return row


def _route_row(route: "pp.RouteJudgement", measured: Sequence[Dict]) -> Dict[str, Any]:
    out = route.to_dict()
    out["trigger"] = trigger_line(route.reasons)
    out["minIou"] = _min_iou(measured)
    return out


def _dict(value: Any) -> Dict:
    return value if isinstance(value, dict) else {}


def tally_lines(values: Any) -> List[List[Any]]:
    """[text, count] per distinct entry of a list, in first-seen order."""
    out: Dict[str, int] = {}
    for v in values if isinstance(values, list) else []:
        text = v if isinstance(v, str) else json.dumps(v, sort_keys=True)
        out[text] = out.get(text, 0) + 1
    return [[k, n] for k, n in out.items()]


def fx_reg_key(case_id: str, route: str, view: str, layer: str) -> Optional[str]:
    """An FX entry's regression key (E.7): ``<caseId>/fx/<view>/<layer>[/start]``; None for
    the never-judged ``all`` route."""
    if route not in pp.FX_JUDGED_ROUTES:
        return None
    return "%s/fx/%s/%s%s" % (case_id, view, layer, "/start" if route == pp.ROUTE_START else "")


def fx_inventory_diff(inventory: Any) -> Dict[str, Any]:
    """Per side the number of effects, and per ghost side the effects only the real part or
    only the ghost lists (multiset difference of the inventory lines, tallied)."""
    inv = _dict(inventory)
    out: Dict[str, Any] = {"counts": {s: len(inv[s]) if isinstance(inv.get(s), list) else None
                                      for s in pp.FX_SIDES}, "diff": {}}
    if not isinstance(inv.get("real"), list):
        return out
    a = dict(tally_lines(inv["real"]))
    for side in pp.FX_SIDES[1:]:
        if not isinstance(inv.get(side), list):
            continue
        b = dict(tally_lines(inv[side]))
        out["diff"][side] = {
            "realOnly": [[k, n - b.get(k, 0)] for k, n in a.items() if n > b.get(k, 0)],
            "ghostOnly": [[k, n - a.get(k, 0)] for k, n in b.items() if n > a.get(k, 0)]}
    return out


def _short(value: Any) -> Any:
    """A measure at six significant digits (a case carries about 2000 of them)."""
    if isinstance(value, float):
        return float("%.6g" % value)
    return [_short(v) for v in value] if isinstance(value, list) else value


def _finite(value: Any) -> Any:
    """A value ``data.js`` can carry: a NaN or an infinity (no writer emits one; a damaged
    sidecar can) reads null."""
    if isinstance(value, float):
        return value if math.isfinite(value) else None
    if isinstance(value, dict):
        return {k: _finite(v) for k, v in value.items()}
    return [_finite(v) for v in value] if isinstance(value, list) else value


def _name(value: Any) -> Optional[str]:
    return value if isinstance(value, str) and value else None


def _names(value: Any) -> List[str]:
    return [str(v) for v in value] if isinstance(value, list) else []


def _fx_half(half: Any) -> Dict[str, Any]:
    h = _dict(half)
    out: Dict[str, Any] = {"samples": h.get("samples")}
    for block, keys in (("real", FX_SIDE_FIELDS), ("ghost", FX_SIDE_FIELDS),
                        ("compare", pp.FX_COMPARE_KEYS)):
        out[block] = {k: _short(_dict(h.get(block)).get(k)) for k in keys}
    return out


def fx_entry_row(case_id: str, entry: Dict, judged: Optional["pp.FxEntryVerdict"],
                 is_control: bool, reference: bool) -> Dict[str, Any]:
    """One ``fx.views[]`` entry: its measures (both halves), and for a judged route
    partparity's entry verdict. ``reference``: that verdict is a would-be one."""
    route, view, layer = (str(entry.get(k)) for k in ("route", "view", "layer"))
    halves = _dict(entry.get("splitHalf"))
    out = {"route": route, "view": view, "layer": layer,
           "regKey": fx_reg_key(case_id, route, view, layer),
           "verdict": None if judged is None else judged.verdict,
           "reference": reference or (judged is not None and (judged.reference or judged.unjudged)),
           "unjudged": judged is not None and judged.unjudged,
           "reasons": [] if judged is None else judged.to_dict()["reasons"],
           "trigger": "" if judged is None else "; ".join(
               fx_measure_phrase(layer, f.reason) for f in judged.findings),
           "failing": pp.fx_failing_measures(entry) if is_control else None,
           "empty": not (pp._fx_count(entry.get("real"), "envelopePx")
                         or pp._fx_count(entry.get("ghost"), "envelopePx")),
           "axis": entry.get("axis"),
           "even": _fx_half(halves.get("even")), "odd": _fx_half(halves.get("odd"))}
    out.update({k: v for k, v in _fx_half(entry).items() if k != "samples"})
    return out


def fx_row(case_id: str, sc: Dict, fxj: "pp.FxJudgement", is_control: bool,
           image_url: Optional[ImageUrl]) -> Dict[str, Any]:
    """The FX half of a case row (design E.7): partparity's judgement as ``cv.fx`` returns
    it, every captured entry, the pictures and the proof the details show."""
    fx = _dict(pp.fx_block(sc))
    judged = {(e.route, e.view, e.layer): e for e in fxj.entries}
    reference = fxj.reference is not None
    entries = [fx_entry_row(case_id, e, judged.get((str(e.get("route")), str(e.get("view")),
                                                    str(e.get("layer")))),
                            is_control, reference) for e in pp.fx_entries(sc)]
    meta, strip = _dict(sc.get("fxAtlas")), _dict(sc.get("strip"))
    atlas_file, strip_file = _name(meta.get("file")), _name(strip.get("file"))
    frames = strip.get("frames")
    rcs = None
    if fxj.family == pp.FX_FAMILY_RCS:
        raw = _dict(fx.get("rcs"))
        fired, total = pp._fx_len(raw.get("fired")), pp._fx_len(raw.get("nozzles"))
        known = next((f for f in fxj.flags
                      if f.startswith(pp.FLAG_RCS_KNOWN_DIFFERENCE_PREFIX)), None)
        ratio = fxj.rcs_power_ratio
        rcs = {"flag": known, "fired": fired, "total": total, "powerRatio": ratio,
               "recordedPower": pp._num(_dict(fx.get("drive")).get("recordedPower")),
               "ghostHidden": pp._fx_len(raw.get("ghostHidden")),
               "input": raw.get("input"), "firedNozzles": raw.get("fired"),
               "predicted": raw.get("predicted"),
               # every nozzle fired at the recorded power: the R4 gap is empty on this part
               "noGap": (fired is not None and fired == total and ratio is not None
                         and "%.3f" % ratio == "1.000"),
               "reportedOnly": [dict(r) for r in fxj.reported_only]}
    structure = _dict(fx.get("structure"))
    return _finite({
        "family": fxj.family, "refClass": REF_REFERENCE if reference else REF_JUDGED,
        "wouldBe": fxj.would_be, "verdict": fxj.verdict,
        "trigger": trigger_line(list(fxj.reasons)),
        "routes": dict(fxj.routes), "unsettled": list(fxj.unsettled),
        "flags": list(fxj.flags), "entries": entries, "rcs": rcs,
        "atlas": image_url(atlas_file) if image_url and atlas_file else None,
        "atlasFile": atlas_file, "tile": meta.get("tile"),
        "atlasRows": _names(meta.get("rows")), "atlasCols": _names(meta.get("cols")),
        "strip": image_url(strip_file) if image_url and strip_file else None,
        "stripFile": strip_file,
        "stripFrames": frames if type(frames) is int and frames > 0 else None,
        "stripRows": list(pp.STRIP_ROWS),
        "structure": {k: tally_lines(structure.get(k)) if isinstance(structure.get(k), list)
                      else None for k in pp.FX_STRUCTURE_KEYS},
        "missingRendered": tally_lines(fxj.structure["missing"]),
        "extraRendered": tally_lines(fxj.structure["extra"]),
        "inventory": fx_inventory_diff(fx.get("inventory")),
        "particles": fx.get("particles"), "plate": fx.get("plate"), "drive": fx.get("drive"),
        "hold": fx.get("hold"), "warmupS": fx.get("warmupS"), "plateau": fx.get("plateau"),
        "samples": fx.get("samples"), "cullingMask": fx.get("cullingMask"),
        "clamped": _dict(fx.get("framing")).get("clamped"),
        "layers": {side: {k: len(v) for k, v in names.items() if isinstance(v, list)}
                   for side, names in _dict(fx.get("layers")).items() if isinstance(names, dict)},
        "module": fx.get("module"), "moduleIndex": fx.get("moduleIndex"),
        "engineMode": fx.get("engineMode"), "throttle": fx.get("throttle"),
    })


# ---------------------------------------------------------------------------
# Motion cases (design Appendix H.5): partparity's motion judgement, the per-frame arrays,
# the timing chart's geometry and the play delays. Only a motion case carries these keys, so
# a page with no motion case is byte for byte the page it was (LegacyPagePinTests).
# ---------------------------------------------------------------------------

# The Motion flags filter (H.5), in this order.
MOTION_FLAG_FILTER_KINDS: Tuple[str, ...] = (
    pp.FLAG_MOTION_SNAP, pp.FLAG_MOTION_STEPPED, pp.FLAG_MOTION_NOT_MODELLED,
    pp.FLAG_TRAVEL_DIFFERS, pp.FLAG_PROGRESS_DISAGREE,
)
# Play / Pause and the animations show each frame for its real duration (the frames are not
# evenly spaced in time: the window extension and the doubled spacing), never under 20 ms
# (the shortest GIF delay browsers honour); the last frame is held before the loop restarts.
MOTION_PLAY_MIN_MS = 20
MOTION_LAST_FRAME_HOLD_MS = 1000
MOTION_SLOW_SPEED = 0.25
# The view the animations show (H.5: side-a), else the case's first view.
MOTION_ANIMATION_VIEW = "side-a"
# The timing chart (inline SVG, H.5), in its own viewBox units.
MOTION_CHART_W = 480
MOTION_CHART_H = 150
MOTION_CHART_PAD = (34, 10, 10, 24)  # left, right, top, bottom
MOTION_CHART_LEVELS: Tuple[str, ...] = ("t10", "t50", "t90")
# The frame-table measures shown per view (the start-shaped blocks of each frame).
MOTION_MEASURE_KEYS: Tuple[str, ...] = ("realOnlyBlobPx", "ghostOnlyBlobPx", "colorBlobPx", "iou")


def motion_frame_delays_ms(real_s: Sequence[Any], fallback_s: Optional[float] = None) -> List[int]:
    """How long each frame shows: frame k until frame k + 1's real offset (at least
    MOTION_PLAY_MIN_MS), the last one MOTION_LAST_FRAME_HOLD_MS. An offset that is not a
    number reads the starting spacing (``fallback_s``, else 0.1 s)."""
    step = fallback_s if isinstance(fallback_s, (int, float)) and fallback_s > 0 else 0.1
    out: List[int] = []
    n = len(real_s)
    for k in range(n):
        if k == n - 1:
            out.append(MOTION_LAST_FRAME_HOLD_MS)
            continue
        a, b = pp._num(real_s[k]), pp._num(real_s[k + 1])
        d = (b - a) if a is not None and b is not None else step
        out.append(max(MOTION_PLAY_MIN_MS, int(round(d * 1000.0))))
    return out


def _chart_x(t: float, t_max: float) -> float:
    left, right = MOTION_CHART_PAD[0], MOTION_CHART_PAD[1]
    return round(left + (t / t_max if t_max > 0 else 0.0) * (MOTION_CHART_W - left - right), 2)


def _chart_y(p: float) -> float:
    top, bottom = MOTION_CHART_PAD[2], MOTION_CHART_PAD[3]
    p = min(1.0, max(0.0, p))
    return round(top + (1.0 - p) * (MOTION_CHART_H - top - bottom), 2)


def _polyline(s: Sequence[Any], p: Sequence[Any], t_max: float) -> str:
    pts = []
    for t, v in zip(s, p):
        t, v = pp._num(t), pp._num(v)
        if t is not None and v is not None:
            pts.append("%s,%s" % (_chart_x(t, t_max), _chart_y(v)))
    return " ".join(pts)


def motion_chart(block: Dict, timing: Optional[Dict], event_s: Sequence[float]) -> Dict[str, Any]:
    """The timing chart's geometry (H.5): real pose progress at the real frames and the
    ghost's on its scout grid against the seconds since the press, the press at 0 and each
    polled event as ticks, the t10 / t50 / t90 marks of both sides, the lag drawn between the
    two t50 marks, and the x of every frame (the scrubber's vertical line)."""
    frames = pp.motion_frames(block)
    rs = [f.get("realS") for f in frames]
    rp = [f.get("realProgress") for f in frames]
    scout = _dict(block.get("scout"))
    ss, sp = pp._motion_nums(scout.get("s")), pp._motion_nums(scout.get("progress"))
    ends = [pp._num(x) for x in rs + ss + [_dict(block.get("window")).get("endS")]]
    t_max = max([x for x in ends if x is not None] or [1.0])
    t_max = t_max if t_max > 0 else 1.0
    marks: Dict[str, Dict[str, Optional[float]]] = {}
    for side in ("real", "ghost"):
        cross = _dict(_dict(timing).get(side))
        marks[side] = {lv: (_chart_x(pp._num(cross.get(lv)), t_max)
                            if pp._num(cross.get(lv)) is not None else None)
                       for lv in MOTION_CHART_LEVELS}
    levels = {"t10": 0.10, "t50": 0.50, "t90": 0.90}
    lag = None
    if marks["real"]["t50"] is not None and marks["ghost"]["t50"] is not None:
        lag = [marks["real"]["t50"], marks["ghost"]["t50"]]
    step = 10.0 ** math.floor(math.log10(t_max)) if t_max > 0 else 1.0
    if t_max / step < 3:
        step /= 2.0
    ticks = []
    t = 0.0
    while t <= t_max + 1e-9 and len(ticks) < 12:
        ticks.append([_chart_x(t, t_max), ("%g" % round(t, 6))])
        t += step
    return {
        "w": MOTION_CHART_W, "h": MOTION_CHART_H, "pad": list(MOTION_CHART_PAD), "tMax": t_max,
        "real": _polyline(rs, rp, t_max), "ghost": _polyline(ss, sp, t_max),
        "press": _chart_x(0.0, t_max),
        "events": [_chart_x(t, t_max) for t in event_s if 0.0 <= t <= t_max],
        "marks": marks, "levelY": {lv: _chart_y(levels[lv]) for lv in MOTION_CHART_LEVELS},
        "lag": lag, "y0": _chart_y(0.0), "y1": _chart_y(1.0), "ticks": ticks,
        "frameX": [_chart_x(pp._num(t) or 0.0, t_max) for t in rs],
    }


def _n(value: Any) -> Optional[float]:
    """A sidecar number as the page may format it: an int kept, a float finite, else None."""
    if isinstance(value, int) and not isinstance(value, bool):
        return value
    return pp._num(value)


def _nums(value: Any) -> Optional[List[Optional[float]]]:
    """A sidecar number array with every non-number as None; None when it is not an array."""
    return [pp._num(v) for v in value] if isinstance(value, list) else None


def _motion_measure(block: Any, view: Any) -> Optional[Dict[str, Any]]:
    if not isinstance(block, dict):
        return None
    row = _measure_row(dict(block, view=view))
    out = {k: row.get(k) for k in ("view", "verdict", "reasons", "trigger")}
    out.update({k: _n(row.get(k)) for k in MOTION_MEASURE_KEYS})
    return out


def _motion_timing(timing: Any) -> Optional[Dict[str, Any]]:
    """The timing block with numbers only (the page formats every value as one)."""
    if not isinstance(timing, dict):
        return None
    out: Dict[str, Any] = {}
    for k, v in timing.items():
        if k in ("real", "ghost"):
            out[k] = {lv: pp._num(x) for lv, x in v.items()} if isinstance(v, dict) else None
        elif k == "flags":
            out[k] = [str(x) for x in pp._motion_list(v)]
        else:
            out[k] = pp._num(v)
    return out


def motion_event_offsets(sc: Dict, block: Dict) -> List[float]:
    """The polled events' UTs from the press (``stateProof.events``), in order."""
    press = pp._num(block.get("pressUT"))
    proof = _dict(sc.get("stateProof"))
    out = []
    for e in pp._motion_list(proof.get("events")):
        ut = pp._num(_dict(e).get("ut"))
        if press is not None and ut is not None:
            out.append(ut - press)
    return out


# The per-frame numbers the page formats (``secs`` and the chart): each is a number or null.
MOTION_FRAME_NUMBER_KEYS = ("targetS", "realS", "ut", "realClock", "ghostClock", "realProgress",
                            "ghostProgress", "matchedS", "matchedProgress")


def motion_page_problems(sc: Dict) -> List[str]:
    """What the page reads beyond partparity's block shape check (``motion_case_problems``)
    and found malformed: read as empty or unmeasured, and named on the case."""
    out = []
    block = pp.motion_block(sc) or {}
    events = _dict(sc.get("stateProof")).get("events")
    if events is not None and not isinstance(events, list):
        out.append("stateProof.events: not an array")
    for key in ("pressUT", "predictedS", "ghostClipS", "eventDelayS", "ghostStartDelayS"):
        if block.get(key) is not None and pp._num(block.get(key)) is None:
            out.append("motion.%s: not a number" % key)
    for i, f in enumerate(pp.motion_frames(block)):
        for key in MOTION_FRAME_NUMBER_KEYS:
            if f.get(key) is not None and pp._num(f.get(key)) is None:
                out.append("motion.frames[%d].%s: not a number" % (i, key))
        if f.get("imgProgress") is not None and not isinstance(f.get("imgProgress"), dict):
            out.append("motion.frames[%d].imgProgress: not an object" % i)
    meta = sc.get("motionAtlas")
    if meta is not None and not isinstance(meta, dict):
        out.append("motionAtlas: not an object")
    elif isinstance(meta, dict):
        for key in ("rows", "cols"):
            if not isinstance(meta.get(key), list):
                out.append("motionAtlas.%s: not an array" % key)
        if not (isinstance(meta.get("tile"), int) and not isinstance(meta.get("tile"), bool) and meta["tile"] > 0):
            out.append("motionAtlas.tile: not a positive integer")
        if not _name(meta.get("file")):
            out.append("motionAtlas.file: not a file name")
    return out


def motion_animation_view(views: Sequence[str]) -> Optional[str]:
    if MOTION_ANIMATION_VIEW in views:
        return MOTION_ANIMATION_VIEW
    return views[0] if views else None


def motion_row(case_id: str, sc: Dict, mj: "pp.MotionJudgement",
               image_url: Optional[ImageUrl]) -> Dict[str, Any]:
    """The motion half of a case row (H.5): partparity's ``judge_motion`` verdict, reasons,
    flags and measures, the per-frame arrays and measures, the transforms with their travel
    and stagger, the motion atlas, the chart and the play delays."""
    # Every array is type-checked and every number coerced (a non-number reads None): the
    # page formats them as numbers, and a malformed sidecar must not stop the site build.
    block = pp.motion_block(sc) or {}
    timing = _motion_timing(block.get("timing"))
    frames = pp.motion_frames(block)
    views = pp.motion_view_names(block)
    meta = _dict(sc.get("motionAtlas"))
    atlas_file = _name(meta.get("file"))
    rs = [pp._num(f.get("realS")) for f in frames]
    scout = _dict(block.get("scout"))
    lag = pp._num((timing or {}).get("lagS"))
    transforms = []
    for tr in pp._motion_list(block.get("transforms")):
        if not isinstance(tr, dict):
            continue
        transforms.append({
            "path": _name(tr.get("path")), "channel": _name(tr.get("channel")),
            "travelReal": pp._num(tr.get("travelReal")), "travelGhost": pp._num(tr.get("travelGhost")),
            "travelRatio": pp._motion_ratio(pp._num(tr.get("travelGhost")), pp._num(tr.get("travelReal"))),
            "staggerDev": pp.motion_shape_deviation(rs, _nums(tr.get("real")), pp._motion_nums(scout.get("s")),
                                                     _nums(tr.get("ghost")), lag)})
    rows_out = []
    for i, f in enumerate(frames):
        fv = []
        for v in pp._motion_list(f.get("views")):
            if isinstance(v, dict):
                fv.append({"view": _name(v.get("view")), "same": _motion_measure(v.get("same"), v.get("view")),
                           "matched": _motion_measure(v.get("matched"), v.get("view"))})
        img = f.get("imgProgress")
        k = f.get("k")
        rows_out.append({key: pp._num(f.get(key)) for key in MOTION_FRAME_NUMBER_KEYS}
                        | {"k": k if isinstance(k, int) and not isinstance(k, bool) else i,
                           "imgProgress": {str(r): pp._num(x) for r, x in img.items()} if isinstance(img, dict) else None,
                           "views": fv, "flags": [str(x) for x in pp._motion_list(f.get("flags"))]})
    events = motion_event_offsets(sc, block)
    atlas_rows = _names(meta.get("rows"))
    window = _dict(block.get("window"))
    tile = meta.get("tile")
    report = dict(mj.report)
    report.pop("frameVerdicts", None)
    return _finite({
        "family": mj.family, "kind": mj.kind, "module": block.get("module"),
        "moduleIndex": _n(block.get("moduleIndex")), "pressUT": pp._num(block.get("pressUT")),
        "predictedS": pp._num(block.get("predictedS")), "ghostClipS": pp._num(block.get("ghostClipS")),
        "eventDelayS": pp._num(block.get("eventDelayS")), "ghostStartDelayS": pp._num(block.get("ghostStartDelayS")),
        "framesPerMotion": _n(block.get("framesPerMotion")),
        "window": {"endS": pp._num(window.get("endS")), "spacingS": pp._num(window.get("spacingS")),
                   "capped": window.get("capped") is True},
        "verdict": mj.verdict, "reasons": list(mj.reasons), "trigger": trigger_line(list(mj.reasons)),
        "flags": list(mj.flags), "measures": dict(mj.measures), "report": report,
        "timing": timing, "views": views,
        "matched": any(r.startswith(pp.MOTION_ROW_GHOST_MATCHED + ":") for r in atlas_rows),
        "atlas": image_url(atlas_file) if image_url and atlas_file else None,
        "atlasFile": atlas_file, "tile": tile if isinstance(tile, int) and not isinstance(tile, bool) and tile > 0 else None,
        "atlasRows": atlas_rows,
        "atlasCols": list(meta.get("cols") or []) if isinstance(meta.get("cols"), list) else [],
        "frames": rows_out, "transforms": transforms, "events": events,
        "delaysMs": motion_frame_delays_ms(rs, pp.motion_frame_interval(block)),
        "chart": motion_chart(block, timing, events),
        "animationView": motion_animation_view(views), "slowSpeed": MOTION_SLOW_SPEED,
    })


def motion_strips(row_motion: Dict[str, Any]) -> Dict[str, Any]:
    """A motion case's ``strips`` slot (H.5): the motion atlas, and the animation once
    ``--gif`` wrote one (``apply_animation``)."""
    return {"motionAtlas": row_motion.get("atlas"), "motionAtlasFile": row_motion.get("atlasFile"),
            "animation": None, "animationFile": None, "animationFormat": None}


def motion_flag_kinds(flags: Iterable[str]) -> List[str]:
    kinds = {f.split(":", 1)[0] for f in flags}
    return [k for k in MOTION_FLAG_FILTER_KINDS if k in kinds]


# What a motion measure must move by to read ``moved`` (H.5: past its own warn distance).
def motion_changes(cur: Any, base: Any) -> List[str]:
    """What moved between two motion halves (``motion_row``): the motion verdict, each judged
    measure past its warn distance (lag: half its fail line; the duration ratio: 0.2, the
    distance of its lower warn line from 1; the curve shape and the servo angle: half their
    fail lines) and the motion flag kinds added or dropped (a jitter tag's milliseconds are
    noise, its kind is not)."""
    if not cur and not base:
        return []
    if not cur or not base:
        return ["motion %s -> %s" % ("present" if base else "absent", "present" if cur else "absent")]
    changes = []
    if cur.get("verdict") != base.get("verdict"):
        changes.append("motion.verdict %s -> %s" % (base.get("verdict"), cur.get("verdict")))
    mc, mb = _dict(cur.get("measures")), _dict(base.get("measures"))
    lag_line = pp._num(mc.get("lagLineS")) or pp.MOTION_LAG_FAIL_MIN_S
    angle_line = pp._num(mc.get("angleLineDeg")) or pp.MOTION_SERVO_ANGLE_FAIL_MIN_DEG
    moves = (("lagS", pp.MOTION_WARN_FRACTION * lag_line),
             ("durationRatio", 1.0 - pp.MOTION_DURATION_RATIO_WARN_MIN),
             ("curveShapeDev", pp.MOTION_WARN_FRACTION * pp.MOTION_CURVE_SHAPE_FAIL),
             ("angleMaxDevDeg", pp.MOTION_WARN_FRACTION * angle_line))
    for name, tol in moves:
        x, y = pp._num(mb.get(name)), pp._num(mc.get(name))
        if (x is None) != (y is None):
            changes.append("motion.%s %s -> %s" % (name, _fmt_num(x), _fmt_num(y)))
        elif x is not None and abs(y - x) > tol:
            changes.append("motion.%s %.3f -> %.3f" % (name, x, y))
    fa = {f.split(":", 1)[0] for f in base.get("flags") or []}
    fb = {f.split(":", 1)[0] for f in cur.get("flags") or []}
    if fa != fb:
        changes.append("motion.flags %s" % " ".join(["+" + f for f in sorted(fb - fa)]
                                                    + ["-" + f for f in sorted(fa - fb)]))
    return changes


def _fmt_num(v: Optional[float]) -> str:
    return "null" if v is None else "%.3f" % v


def case_row(profile: str, case_id: str, sidecar: Any, summary: Optional[Dict],
             control: Optional[Dict], listed: bool, is_control: bool,
             image_url: Optional[ImageUrl], row_id: Optional[str] = None,
             fx_run: bool = False,
             motion_judged: Optional[Tuple[str, str]] = None) -> Dict[str, Any]:
    """One case as the page reads it. ``sidecar`` is the parsed sidecar, None when the
    file is absent, or the string ``SIDECAR_UNREADABLE`` when it would not parse.
    ``image_url(file_name)`` returns the page-relative URL of a file of this sweep, or
    None when the file is absent. A state case carries its two judged routes and its
    state flags exactly as ``partparity.judge_case`` returns them, an FX case its FX half
    (``fx_row``). ``fx_run``: the sweep is an FX run, whose controls ``judge_fx_control``
    re-judges, as ``check_controls`` does. A motion case carries its motion half
    (``motion_row``) and the motion atlas in ``strips``; ``motion_judged`` is a motion
    control's (outcome, detail) from ``judge_motion_control``, which needs the sweep."""
    sc = sidecar if isinstance(sidecar, dict) else None
    summ = summary or {}
    problem = None if sc is not None else (
        SIDECAR_UNREADABLE if sidecar == SIDECAR_UNREADABLE else SIDECAR_MISSING)
    views_raw = [v for v in (sc or {}).get("views") or [] if isinstance(v, dict)]
    state = (sc or {}).get("state") or summ.get("state")
    context = (sc or {}).get("context") or summ.get("context")
    is_state = pp.is_state_case(state)
    is_rest = is_rest_case({"state": state, "context": context})
    start_list = pp.start_views(sc) if sc is not None and is_state else None
    routes = None
    state_flags: List[str] = []
    fx = None
    motion = None
    motion_problem = None
    if sc is not None:
        cv = pp.judge_case(sc)
        verdict, reasons = cv.verdict, list(cv.reasons)
        trigger = trigger_line(trigger_reasons(cv, sc))
        if cv.fx is not None:
            fx = fx_row(case_id, sc, cv.fx, is_control, image_url)
            if verdict == pp.VERDICT_REFERENCE and trigger:
                trigger = "reference, would be %s: %s" % (cv.fx.would_be, trigger)
        if cv.motion is not None:
            try:
                shape = pp.motion_case_problems(sc) + motion_page_problems(sc)
                motion = motion_row(case_id, sc, cv.motion, image_url)
                if shape:
                    motion_problem = "the motion sidecar is malformed: " + "; ".join(shape[:5]) + (
                        " (+%d more)" % (len(shape) - 5) if len(shape) > 5 else "")
            except Exception as exc:  # a problem on this case's row, never a stop of the site
                motion_problem = "the motion block would not build: %s: %s" % (type(exc).__name__, exc)
        worst_view, blob_px, blob_pct, color_px = (cv.worst_view, cv.max_shape_blob_px,
                                                   cv.max_shape_blob_pct, cv.max_color_blob_px)
        if cv.is_state_case:
            measured = {pp.ROUTE_EVENT: views_raw, pp.ROUTE_START: start_list or []}
            routes = {r.route: _route_row(r, measured.get(r.route) or []) for r in cv.routes}
            state_flags = list(cv.state_flags)
    else:
        verdict, reasons = pp.VERDICT_ERROR, [problem]
        trigger = trigger_line(reasons)
        worst_view, blob_px, blob_pct = None, int(summ.get("maxShapeBlobPx") or 0), None
        color_px = int(summ.get("maxColorBlobPx") or 0)
    part_verdict = verdict
    owner_flagged = [] if sc is None or is_control else list(pp.owner_flags(cv))
    judged = judged_detail = None
    if is_control:
        outcome = (control or {}).get("outcome")
        verdict = VERDICT_CONTROL_OK if outcome == pp.CONTROLS_OK else VERDICT_CONTROL_BAD
        if pp.control_not_applicable(case_id, outcome):
            verdict = VERDICT_CONTROL_NA
        elif outcome == pp.CONTROLS_OK and motion_judged is not None:
            judged, judged_detail = motion_judged
            if judged != pp.CONTROLS_OK:
                verdict = VERDICT_CONTROL_BAD
        elif outcome == pp.CONTROLS_OK and (fx_run or case_id in pp.STATE_CONTROL_IDS):
            # check_controls re-judges a state or FX control recorded ok from its sidecar; the
            # chip follows that judgement, so a contradicted control never reads ok.
            judged, judged_detail = (pp.judge_fx_control(case_id, sc) if fx_run
                                     else pp.judge_state_control(sc))
            if judged != pp.CONTROLS_OK:
                verdict = VERDICT_CONTROL_BAD
    views = []
    for i, v in enumerate(views_raw):
        row = _measure_row(v)
        start = start_list[i] if start_list is not None and i < len(start_list) else None
        row["start"] = _measure_row(start) if start is not None else None
        ref = v.get("stowedRef")
        row["stowedRef"] = {k: ref.get(k) for k in pp.STOWED_REF_KEYS} \
            if isinstance(ref, dict) else None
        views.append(row)
    structure = (sc or {}).get("structure") if isinstance((sc or {}).get("structure"), dict) else {}
    structure_start = (sc or {}).get("structureStart")
    missing = pp._rendered_entries(structure.get("missingOnGhost"))
    extra = pp._rendered_entries(structure.get("extraOnGhost"))
    skin = (sc or {}).get("skin")
    proof = skin_proof(skin)
    state_proof = (sc or {}).get("stateProof")
    state_proof = state_proof if isinstance(state_proof, dict) else None
    family = (state_proof or {}).get("family") or summ.get("family")
    atlas = (sc or {}).get("atlas") if isinstance((sc or {}).get("atlas"), dict) else {}
    atlas_file = atlas.get("file") or (case_id + pp.ATLAS_SUFFIX)
    setup = (sc or {}).get("setup") if isinstance((sc or {}).get("setup"), dict) else {}
    status = setup.get("status") if sc is not None else (summ.get("setupStatus") or problem)
    skin_display = (summ.get("skin") or _blank(proof.get("requested"))
                    or _blank(proof.get("real")) or "default")
    tags = sorted({str(t) for t in (sc or {}).get("tags") or []})
    if is_control:
        c = control or {}
        trigger = ("outcome %s: %s" % (c.get("outcome") or "absent", c.get("required") or "-"))
        if judged is not None and judged != pp.CONTROLS_OK:
            trigger = "recorded ok, judged %s from its sidecar: %s" % (judged, judged_detail)
    index = summ.get("index") if isinstance(summ.get("index"), int) else None
    row = {
        "id": row_id or "%s/%s" % (profile, case_id),
        "profile": profile,
        "caseId": case_id,
        "regKey": case_id,
        "kind": KIND_CONTROL if is_control else KIND_PART,
        "sweep": None,
        "sweepIndex": None,
        "controlSet": None,
        "index": index,
        "trigger": trigger,
        "skinKind": None,
        "listed": listed,
        "sidecarProblem": problem,
        "part": (sc or {}).get("part") or summ.get("part"),
        "title": (sc or {}).get("title") or summ.get("title"),
        "source": (sc or {}).get("source") or summ.get("source"),
        "category": (sc or {}).get("category"),
        "skin": skin_display,
        "skinModule": proof.get("module"),
        "hasSkins": bool(_blank(proof.get("module"))),
        "skinProof": proof,
        "tags": tags,
        "flags": [str(f) for f in (sc or {}).get("flags") or []],
        "state": state,
        "context": context,
        "stateWord": state_word(state),
        "stateLabel": state_label(state, context),
        "isState": is_state,
        "isRest": is_rest,
        "family": family,
        "routes": routes,
        "stateFlags": state_flags,
        "fx": fx,
        "stateProof": state_proof,
        "stowedCaseId": None if is_rest else (sc or {}).get("stowedCaseId"),
        "stowedPair": None,
        "verdict": verdict,
        "partVerdict": part_verdict,
        "reasons": reasons,
        "worstView": worst_view,
        "worstBlobPx": blob_px,
        "worstBlobPct": blob_pct,
        "colorBlobPx": color_px,
        "minIou": _min_iou(views_raw) if sc is not None else pp._num(summ.get("minIou")),
        "missingRendered": len(missing),
        "extraRendered": len(extra),
        "setupStatus": status,
        "setupDetail": setup.get("detail"),
        "control": None if not is_control else dict(
            {k: (control or {}).get(k) for k in ("subject", "required", "outcome", "detail")},
            judged=judged, judgedDetail=judged_detail),
        "atlas": image_url(atlas_file) if image_url else None,
        "tile": atlas.get("tile"),
        "atlasRows": list(atlas.get("rows") or pp.atlas_rows_for(is_state)),
        "atlasCols": list(atlas.get("cols") or []),
        "views": views,
        "structure": structure,
        "structureStart": structure_start if isinstance(structure_start, dict) else None,
        "partUrl": (sc or {}).get("partUrl"),
        "modelUrls": list((sc or {}).get("modelUrls") or []),
        "modules": (sc or {}).get("modules"),
        "framing": (sc or {}).get("framing"),
        "layers": (sc or {}).get("layers"),
        "ghostRootOffsetM": (sc or {}).get("ghostRootOffsetM"),
        "log": [str(l) for l in (sc or {}).get("log") or []],
        "accepted": None,
        "ownerFlags": owner_flagged,
        "strips": None,
        "regression": None,
        "links": [],
    }
    if motion is not None:
        row["motion"] = motion
        row["strips"] = motion_strips(motion)
    if motion_problem is not None:
        row["motionProblem"] = motion_problem
    return row


def sweep_rows(profile: str, manifest: Optional[Dict], sidecars: Dict[str, Any],
               image_url: Optional[ImageUrl], sweep_key: Optional[str] = None,
               sweep_index: int = 0) -> List[Dict[str, Any]]:
    """Every case row of one sweep, in ``ordered_case_ids`` order. A control's row id
    names its sweep (``<profile>/<sweep>/<control>``) when ``sweep_key`` is given: a
    stowed sweep and its state sweeps merge into one profile, and their controls are
    exempt from that merge (design D.7), so no control id is ever a duplicate."""
    controls = _control_index(manifest)
    summaries = _summary_index(manifest)
    set_kind = control_set_kind(manifest)
    settings = (manifest or {}).get("settings")
    fx_run = pp.is_fx_run(settings if isinstance(settings, dict) else None)
    motion_run = pp.is_motion_run(settings if isinstance(settings, dict) else None)
    normals = motion_normal_routes(sidecars)
    rows = []
    for cid, listed in ordered_case_ids(manifest, sidecars.keys()):
        if cid in normals:
            continue
        is_control = cid in controls or cid in pp.ALL_CONTROL_IDS
        rid = "%s/%s/%s" % (profile, sweep_key, cid) if is_control and sweep_key else None
        judged = (pp.judge_motion_control(cid, sidecars)
                  if is_control and motion_run and cid in pp.MOTION_CONTROL_IDS else None)
        r = case_row(profile, cid, sidecars.get(cid), summaries.get(cid),
                     controls.get(cid), listed, is_control, image_url, rid, fx_run, judged)
        r["sweep"], r["sweepIndex"] = sweep_key, sweep_index
        if is_control:
            r["controlSet"] = set_kind
            r["regKey"] = "ctl:%s:%s" % (set_kind, cid)
        rows.append(r)
        normal = pp.motion_normal_id(cid)
        if is_control and normal in normals:
            rows.append(_normal_route_row(profile, normal, cid, sidecars.get(normal),
                                          controls.get(cid), image_url, sweep_key, sweep_index,
                                          set_kind, r))
    placed = {r["caseId"] for r in rows}
    for normal in normals:
        if normal not in placed:  # a normal route whose control left no row
            rows.append(_normal_route_row(profile, normal, normal[:-len(pp.MOTION_CONTROL_NORMAL_SUFFIX)],
                                          sidecars.get(normal), None, image_url, sweep_key,
                                          sweep_index, set_kind,
                                          {"verdict": VERDICT_CONTROL_BAD, "control": {},
                                           "trigger": "no control row for this normal route"}))
    return rows


def motion_normal_routes(sidecars: Dict[str, Any]) -> List[str]:
    """The slow and late motion controls' normal routes on disk (``<controlId>--normal``,
    H.3): each is shown under its control, never as a part case."""
    return [pp.motion_normal_id(c) for c in pp.MOTION_CONTROLS_WITH_NORMAL
            if pp.motion_normal_id(c) in sidecars]


def _normal_route_row(profile: str, normal: str, cid: str, sidecar: Any, control: Optional[Dict],
                      image_url: Optional[ImageUrl], sweep_key: Optional[str], sweep_index: int,
                      set_kind: str, parent: Dict) -> Dict[str, Any]:
    """A slow or late control's normal route as a control row next to its control: the
    control's own outcome and judgement (the two routes are judged together), its subject
    named as the normal route."""
    c = dict(control or {})
    c["subject"] = "the normal event route %s is judged against (%s)" % (cid, c.get("subject") or "-")
    rid = "%s/%s/%s" % (profile, sweep_key, normal) if sweep_key else None
    r = case_row(profile, normal, sidecar, None, c, True, True, image_url, rid)
    for key in ("verdict", "trigger"):
        r[key] = parent[key]
    r["control"] = dict(r["control"], judged=(parent.get("control") or {}).get("judged"),
                        judgedDetail=(parent.get("control") or {}).get("judgedDetail"))
    r["sweep"], r["sweepIndex"] = sweep_key, sweep_index
    r["controlSet"] = set_kind
    r["regKey"] = "ctl:%s:%s" % (set_kind, normal)
    return r


def fx_writer_problems(manifest: Dict, sidecars: Dict[str, Optional[Dict]]) -> List[str]:
    """partparity's FX writer cross-checks over a sweep (``fx_run_problems``, and
    ``fx_block_problems`` of every captured case). A value a check cannot read is itself a
    problem, so one damaged sidecar never costs the page."""
    problems: List[str] = []

    def run(prefix: str, check: Callable[[], List[str]]) -> None:
        try:
            problems.extend(prefix + p for p in check())
        except (TypeError, ValueError, ArithmeticError, AttributeError, KeyError) as exc:
            problems.append("%sfx check unreadable (%s: %s)" % (
                prefix, type(exc).__name__, str(exc)[:80]))
    run("", lambda: pp.fx_run_problems(manifest, sidecars))
    control_set = set(pp.manifest_control_set(manifest))
    for cid, sc in sidecars.items():
        if isinstance(sc, dict):
            run(cid + " ", lambda c=cid, s=sc: pp.fx_block_problems(s, c in control_set))
    return problems


def motion_writer_problems(manifest: Dict, sidecars: Dict[str, Optional[Dict]]) -> List[str]:
    """partparity's motion writer cross-checks over a sweep (``motion_run_problems``, and
    ``motion_case_problems`` of every motion case, the normal routes included); the atlas
    recompute is the verifier row's. A check that cannot read its input is the problem."""
    problems: List[str] = []

    def run(prefix: str, check: Callable[[], List[str]]) -> None:
        try:
            problems.extend(prefix + p for p in check())
        except (TypeError, ValueError, ArithmeticError, AttributeError, KeyError) as exc:
            problems.append("%smotion check unreadable (%s: %s)" % (
                prefix, type(exc).__name__, str(exc)[:80]))
    run("", lambda: pp.motion_run_problems(manifest, sidecars))
    for cid, sc in sidecars.items():
        if isinstance(sc, dict) and pp.is_motion_case(sc):
            run(cid + " ", lambda s=sc: pp.motion_case_problems(s))
    return problems


def sweep_header(profile: str, note: Optional[str], dir_label: str,
                 manifest: Optional[Dict], manifest_error: Optional[str],
                 sidecars: Dict[str, Any], rows: Sequence[Dict],
                 inflight: Sequence[str] = (), isolate: Sequence[str] = (),
                 verdicts_doc: Optional[Dict] = None, duplicates: Sequence[str] = (),
                 sweep_key: Optional[str] = None) -> Dict:
    """The manifest header the page shows above the grid, with partparity's controls
    (state controls re-judged from their sidecars), completeness, press and writer
    cross-checks computed over this sweep."""
    m = manifest if isinstance(manifest, dict) else {}
    parsed = {k: v for k, v in sidecars.items() if isinstance(v, dict)}
    unreadable = {k: None for k, v in sidecars.items() if not isinstance(v, dict)}
    with_unreadable = dict(parsed, **unreadable)
    controls = pp.check_controls(m, with_unreadable) if manifest is not None else None
    completeness = (pp.check_completeness(m, with_unreadable, isolate, inflight)
                    if manifest is not None else None)
    press = pp.check_state_press(m, with_unreadable) if manifest is not None else None
    instrument: List[str] = []
    if manifest is not None:
        instrument.extend(pp.case_row_problems(m, with_unreadable))
        for p in (pp.run_shape_problem(m, with_unreadable), pp.control_set_disagreement(m)):
            if p:
                instrument.append(p)
        instrument.extend(fx_writer_problems(m, with_unreadable))
        instrument.extend(motion_writer_problems(m, with_unreadable))
    # A slow or late motion control's normal route is part of its control, never a case.
    control_ids = set(_control_index(manifest)) | set(pp.ALL_CONTROL_IDS) | set(motion_normal_routes(parsed))
    state_cvs = [pp.judge_case(sc) for cid, sc in parsed.items()
                 if cid not in control_ids and pp.is_state_case(sc.get("state"))]
    fx_counts = pp.fx_case_counts(state_cvs)
    if fx_counts is not None:
        fx_counts.pop("thresholds")  # the page reads them once, from fxThresholds
    motion_counts = pp.motion_case_counts(state_cvs)
    if motion_counts is not None:
        motion_counts.pop("thresholds")  # the page reads them once, from motionThresholds
    counts = {v: 0 for v in VERDICT_ORDER}
    for r in rows:
        counts[r["verdict"]] = counts.get(r["verdict"], 0) + 1
    progress = m.get("progress") if isinstance(m.get("progress"), dict) else {}
    vd = None
    if isinstance(verdicts_doc, dict):
        vd = {"status": verdicts_doc.get("status"),
              "invalidSubkind": verdicts_doc.get("invalidSubkind"),
              "runId": verdicts_doc.get("runId"),
              "recomputed": len((verdicts_doc.get("recompute") or {}).get("cases") or []),
              "recomputeMismatches": len((verdicts_doc.get("recompute") or {}).get("mismatches") or []),
              "problems": list(verdicts_doc.get("problems") or [])}
    header = {
        "profile": profile,
        "profileNote": note,
        "sweep": sweep_key,
        "dir": dir_label,
        "manifestError": manifest_error,
        "schema": m.get("schema"),
        "schemaOk": m.get("schema") == pp.MANIFEST_SCHEMA if manifest is not None else False,
        "label": m.get("label"),
        "recordedProfile": m.get("profile"),
        "dllHash": m.get("dllHash"),
        "gameDataMods": list(m.get("gameDataMods") or []),
        "tile": m.get("tile"),
        "views": list(m.get("views") or []),
        "settings": m.get("settings") if isinstance(m.get("settings"), dict) else {},
        "measure": m.get("measure") if isinstance(m.get("measure"), dict) else {},
        "progress": progress,
        "exclusions": [e for e in m.get("exclusions") or [] if isinstance(e, dict)],
        "controlSet": control_set_kind(manifest) if manifest is not None else None,
        "controls": None if controls is None else {
            "ok": controls.ok, "state": controls.state, "outcomes": dict(controls.outcomes),
            "problems": list(controls.problems),
            "expected": len(pp.manifest_control_set(m))},
        "completeness": None if completeness is None else {
            "ok": completeness.ok, "planned": completeness.planned,
            "complete": completeness.complete, "setupFaults": completeness.setup_faults,
            "problems": list(completeness.problems)},
        "statePress": None if press is None else press.to_dict(),
        "stateFlagCounts": pp.state_flag_counts(state_cvs) if state_cvs else None,
        "stateCases": len(state_cvs),
        "fx": fx_counts,
        "instrumentProblems": instrument,
        "crashed": list(progress.get("crashed") or []),
        "counts": counts,
        "cases": len(rows),
        "duplicates": list(duplicates),
        "verdictsFile": vd,
    }
    if motion_counts is not None:
        header["motion"] = motion_counts
    return header


def skin_kind(row: Dict, is_first: bool) -> str:
    """``base`` for a part's first case in manifest order (skin ordinal 0: the C# sorts
    a part's cases by ordinal, base, then the ModulePartVariants VARIANTs, then the
    B9 SUBTYPEs), ``b9`` for a case requesting a ModuleB9PartSwitch subtype, else
    ``variant``. A ``skins=scaled`` sweep has no base case, so a case requesting a size is
    ``scaled`` wherever it stands."""
    proof = row.get("skinProof") or {}
    if proof.get("module") == PART_SCALE_MODULE and _blank(proof.get("requested")) is not None:
        return SKIN_SCALED
    if proof.get("module") in PART_SHAPE_MODULES and _blank(proof.get("requested")) is not None:
        return SKIN_SHAPED
    if proof.get("module") in PART_PAINT_MODULES and _blank(proof.get("requested")) is not None:
        return SKIN_PAINTED
    if is_first:
        return SKIN_BASE
    if proof.get("module") == B9_MODULE and _blank(proof.get("requested")) is not None:
        return SKIN_B9
    return SKIN_VARIANT


def _order_key(row: Dict) -> Tuple[int, int, str]:
    """Load order: the sweep (merged sweeps of one profile keep their own index
    sequences), then the manifest index, then the case id."""
    return (row["sweepIndex"] if isinstance(row.get("sweepIndex"), int) else 0,
            row["index"] if isinstance(row.get("index"), int) else 1 << 30, row["caseId"])


def state_order_key(row: Dict) -> Tuple:
    """A state sub-block's place inside its skin (design D.7): stowed first (alone, then
    the context cases), then the families in the D.1 table order (the FX families after
    P6's, E.7), each family's states in the ``STATE_ORDER`` order; load order breaks a tie."""
    st = row.get("state") or pp.STATE_STOWED
    ctx = row.get("context") or pp.CONTEXT_ALONE
    fam = row.get("family")
    word = state_word(st)
    return ((0 if st == pp.STATE_STOWED else 1),
            (0 if ctx == pp.CONTEXT_ALONE else 1),
            FAMILY_ORDER.index(fam) if fam in FAMILY_ORDER else len(FAMILY_ORDER),
            STATE_ORDER.index(word) if word in STATE_ORDER else len(STATE_ORDER),
            CONTEXT_ORDER.index(ctx) if ctx in CONTEXT_ORDER else len(CONTEXT_ORDER),
            st) + _order_key(row)


def _case_trigger(rows: Sequence[Dict], verdict: str, label: Callable[[Dict], str],
                  noun: str) -> str:
    """The trigger of a block of cases: the first case at the block's verdict, named
    by ``label`` when the block holds more than one case, then ``+n more``."""
    flagged = [r for r in rows if r["verdict"] == verdict and verdict != pp.VERDICT_PASS]
    if verdict == pp.VERDICT_REFERENCE:
        flagged = [r for r in flagged if r["trigger"]]  # its would-be verdict may be a pass
    if not flagged:
        return ""
    if len(rows) == 1:
        return rows[0]["trigger"]
    first = flagged[0]
    return "%s: %s" % (label(first), first["trigger"]) + (
        " (+%d more %s %s)" % (len(flagged) - 1, noun, verdict) if len(flagged) > 1 else "")


def _flag_kinds(flags: Iterable[str]) -> List[str]:
    kinds = {f.split(":", 1)[0] for f in flags}
    return [k for k in STATE_FLAG_FILTER_KINDS if k in kinds]


def _fx_flag_kinds(flags: Iterable[str]) -> List[str]:
    kinds = {f.split(":", 1)[0] for f in flags}
    return [k for k in FX_FLAG_FILTER_KINDS if k in kinds]


def group_parts(rows: Sequence[Dict]) -> List[Dict[str, Any]]:
    """The page's blocks: one GROUP per (profile, part), holding its SKINS in the order
    base, variants, B9 subtypes, and inside each skin its STATES (design D.7): the
    stowed case first, then the state and context cases in ``state_order_key`` order.
    A part's skins are its stowed (``stowed`` / ``alone``) cases; a state case joins the
    skin of its paired stowed case (``stowedCaseId``), else the skin of the same name,
    else a skin of its own (a state sweep loaded without its stowed sweep). Each row's
    ``skinKind`` is set in place. A group's verdict is its worst case by SEVERITY and
    its trigger names that case's skin (and state) when the part has more than one
    case. Default order: severity (fail, warn, error, pass), then title. Controls are
    not grouped (they have their own section)."""
    buckets: Dict[Tuple[str, str], List[Dict]] = {}
    for r in rows:
        if r["kind"] != KIND_PART:
            continue
        name = str(r.get("part") or r["caseId"])
        buckets.setdefault((r["profile"], name.lower()), []).append(r)
    groups = []
    for (profile, _), members in buckets.items():
        members.sort(key=_order_key)
        rest = [r for r in members if is_rest_case(r)]
        for i, r in enumerate(rest):
            r["skinKind"] = skin_kind(r, i == 0)
        skins: List[Dict[str, Any]] = [{"skin": r["skin"], "skinKind": r["skinKind"],
                                        "rows": [r], "lead": r} for r in rest]
        by_rest = {r["caseId"]: s for r, s in zip(rest, skins)}
        for r in members:
            if is_rest_case(r):
                continue
            target = by_rest.get(r.get("stowedCaseId") or "")
            if target is None:
                target = next((s for s in skins
                               if str(s["skin"]).lower() == str(r["skin"]).lower()), None)
            if target is None:
                target = {"skin": r["skin"], "skinKind": skin_kind(r, not skins),
                          "rows": [], "lead": r}
                skins.append(target)
            r["skinKind"] = target["skinKind"]
            target["rows"].append(r)
        skins.sort(key=lambda s: (_SKIN_KIND_ORDER[s["skinKind"]],) + _order_key(s["lead"]))
        ordered: List[Dict] = []
        skin_out = []
        for s in skins:
            s["rows"].sort(key=state_order_key)
            ordered.extend(s["rows"])
            sv = worst(r["verdict"] for r in s["rows"])
            skin_out.append({
                "skin": s["skin"], "skinKind": s["skinKind"], "verdict": sv,
                "trigger": _case_trigger(s["rows"], sv, lambda r: r["stateLabel"], "state(s)"),
                "states": len([r for r in s["rows"] if not is_rest_case(r)]),
                "cases": [r["id"] for r in s["rows"]],
            })
        has_states = any(not is_rest_case(r) for r in ordered)
        verdict = worst(r["verdict"] for r in ordered)
        if has_states:
            trigger = _case_trigger(ordered, verdict,
                                    lambda r: "skin %s %s" % (r["skin"], r["stateLabel"]),
                                    "case(s)")
        else:
            trigger = _case_trigger(ordered, verdict, lambda r: "skin %s" % r["skin"],
                                    "skin(s)")
        lead = skins[0]["lead"]
        regs = [(r.get("regression") or {}).get("status") for r in ordered]
        reg = REG_MOVED if REG_MOVED in regs else (REG_NEW if REG_NEW in regs else (
            REG_SAME if REG_SAME in regs else None))
        groups.append({
            "id": "%s/part/%s" % (profile, lead.get("part") or lead["caseId"]),
            "profile": profile,
            "part": lead.get("part"),
            "title": lead.get("title"),
            "source": lead.get("source"),
            "category": lead.get("category"),
            "verdict": verdict,
            "trigger": trigger,
            "regression": reg,
            "cases": [r["id"] for r in ordered],
            "skins": skin_out,
            "hasStates": has_states,
            "states": [w for w in STATE_ORDER if any(r["stateWord"] == w for r in ordered)],
            "families": [f for f in FAMILY_ORDER if any(r.get("family") == f for r in ordered)],
            "stateFlags": _flag_kinds(f for r in ordered for f in r.get("stateFlags") or []),
            "fxFlags": _fx_flag_kinds(f for r in ordered
                                      for f in (r.get("fx") or {}).get("flags") or []),
            "refs": [k for k in (REF_JUDGED, REF_REFERENCE)
                     if any((r.get("fx") or {}).get("refClass") == k for r in ordered)],
            "counts": {v: sum(1 for r in ordered if r["verdict"] == v) for v in PART_VERDICTS},
            "reference": sum(1 for r in ordered if r["verdict"] == pp.VERDICT_REFERENCE),
            "ownerFlags": list(dict.fromkeys(f for r in ordered for f in r.get("ownerFlags") or [])),
        })
        if any(r.get("motion") for r in ordered):
            groups[-1]["motionFlags"] = motion_flag_kinds(
                f for r in ordered for f in (r.get("motion") or {}).get("flags") or [])
    groups.sort(key=lambda g: (-SEVERITY.get(g["verdict"], 0),
                               str(g.get("title") or g.get("part") or "").lower(), g["id"]))
    links: Dict[str, List[Dict]] = {}
    for g in groups:
        links.setdefault(str(g.get("part") or "").lower(), []).append(g)
    for g in groups:
        g["links"] = [{"id": o["id"], "profile": o["profile"], "verdict": o["verdict"],
                       "case": o["cases"][0]}
                      for o in links.get(str(g.get("part") or "").lower(), [])
                      if o["profile"] != g["profile"] and g.get("part")]
    return groups


def page_counts(rows: Sequence[Dict], groups: Sequence[Dict]) -> Dict[str, Any]:
    """The header counter: part CASES by verdict (pass / warn / fail / error), the part
    groups by verdict, the reference cases and groups (E.6, never among the judged ones), the
    known and accepted cases and groups (``apply_page_states``, never among the fails), the
    owner-flagged cases, and the controls ok / bad / not applicable."""
    parts = [r for r in rows if r["kind"] == KIND_PART]
    ctl = [r for r in rows if r["kind"] == KIND_CONTROL]
    return {
        "cases": {v: sum(1 for r in parts if r["verdict"] == v) for v in PART_VERDICTS},
        "parts": {v: sum(1 for g in groups if g["verdict"] == v) for v in PART_VERDICTS},
        "reference": {
            "cases": sum(1 for r in parts if r["verdict"] == pp.VERDICT_REFERENCE),
            "parts": sum(1 for g in groups if g["verdict"] == pp.VERDICT_REFERENCE)},
        "page": {st: {"cases": sum(1 for r in parts if r["verdict"] == st),
                      "parts": sum(1 for g in groups if g["verdict"] == st)}
                 for st in pp.PAGE_STATES},
        "ownerFlagged": sum(1 for r in parts if r.get("ownerFlags")),
        "controls": {"ok": sum(1 for r in ctl if r["verdict"] == VERDICT_CONTROL_OK),
                     "bad": sum(1 for r in ctl if r["verdict"] not in (VERDICT_CONTROL_OK, VERDICT_CONTROL_NA))},
        "controlsNa": sum(1 for r in ctl if r["verdict"] == VERDICT_CONTROL_NA),
    }


def facets(rows: Sequence[Dict], groups: Sequence[Dict]) -> Dict[str, List[List[Any]]]:
    """The filters the page offers (owner: verdict, source, a search box; design D.7:
    state, family and state flags once a state case is loaded; design E.7: reference and FX
    flags once an FX case is), as
    [value, count-of-part-groups] pairs; ``regression`` only in regression mode."""
    def tally(values: Iterable[str]) -> Dict[str, int]:
        out: Dict[str, int] = {}
        for v in values:
            out[v] = out.get(v, 0) + 1
        return out
    sources = tally(str(g.get("source") or "(none)") for g in groups)
    verdicts = tally(g["verdict"] for g in groups)
    regs = tally(g["regression"] for g in groups if g.get("regression"))
    any_states = any(g.get("hasStates") for g in groups)
    states = tally(w for g in groups for w in g.get("states") or []) if any_states else {}
    families = tally(f for g in groups for f in g.get("families") or []) if any_states else {}
    flags = tally(f for g in groups for f in g.get("stateFlags") or [])
    refs = tally(k for g in groups for k in g.get("refs") or [])
    fx_flags = tally(f for g in groups for f in g.get("fxFlags") or [])
    out = {
        "verdict": [[v, verdicts[v]] for v in (pp.VERDICT_FAIL, pp.VERDICT_WARN,
                                               pp.VERDICT_ERROR, pp.PAGE_ACCEPTED,
                                               pp.PAGE_KNOWN, pp.VERDICT_PASS,
                                               pp.VERDICT_REFERENCE)
                    if v in verdicts],
        "source": [[k, sources[k]] for k in sorted(sources, key=lambda s: s.lower())],
        "regression": [[k, regs[k]] for k in (REG_MOVED, REG_NEW, REG_SAME) if k in regs],
        "state": [[k, states[k]] for k in STATE_ORDER if k in states],
        "family": [[k, families[k]] for k in FAMILY_ORDER if k in families],
        "stateFlag": [[k, flags[k]] for k in STATE_FLAG_FILTER_KINDS if k in flags],
        "reference": [[k, refs[k]] for k in (REF_JUDGED, REF_REFERENCE) if k in refs],
        "fxFlag": [[k, fx_flags[k]] for k in FX_FLAG_FILTER_KINDS if k in fx_flags],
    }
    if any("motionFlags" in g for g in groups):
        mflags = tally(f for g in groups for f in g.get("motionFlags") or [])
        out["motionFlag"] = [[k, mflags[k]] for k in MOTION_FLAG_FILTER_KINDS if k in mflags]
    return out


def _iou_change(label: str, a: Optional[float], b: Optional[float]) -> Optional[str]:
    if (a is None) != (b is None) or (a is not None and abs(b - a) > REG_IOU_MOVE):
        return "%s %s -> %s" % (label, "null" if a is None else "%.4f" % a,
                                "null" if b is None else "%.4f" % b)
    return None


def _fx_side_core(entry: Dict, side: str) -> int:
    return pp._fx_count(entry.get(side), "corePx")


def fx_changes(cur: Any, base: Any) -> List[str]:
    """What moved between two FX halves (``fx_row``): its verdict and the would-be verdict of
    a reference case, the rendered FX assets the ghost lacks or adds, the FX flag kinds (the known difference with its numbers, which are deterministic)
    and, per judged entry keyed ``<caseId>/fx/<view>/<layer>[/start]``, its verdict, a flame
    or smoke that came or went on either side, and each measure past ``REG_FX_MOVES``
    (origin and lateral: past their own warn line at the real plume's length)."""
    if not cur and not base:
        return []
    if not cur or not base:
        return ["fx %s -> %s" % ("present" if base else "absent", "present" if cur else "absent")]
    changes = []
    for key in ("verdict", "wouldBe"):
        if cur.get(key) != base.get(key):
            changes.append("fx.%s %s -> %s" % (key, base.get(key), cur.get(key)))
    for key in ("missingRendered", "extraRendered"):
        a, b = dict(base.get(key) or ()), dict(cur.get(key) or ())
        moved = ["%s %d -> %d" % (k, a.get(k, 0), b.get(k, 0))
                 for k in list(a) + [k for k in b if k not in a] if a.get(k, 0) != b.get(k, 0)]
        if moved:
            changes.append("fx.%s %s" % (key, "; ".join(moved)))

    def kinds(row: Dict) -> set:
        return {f if f.startswith(pp.FLAG_RCS_KNOWN_DIFFERENCE_PREFIX) else f.split(":", 1)[0]
                for f in row.get("flags") or []}
    fa, fb = kinds(base), kinds(cur)
    if fa != fb:
        changes.append("fx.flags %s" % " ".join(["+" + f for f in sorted(fb - fa)]
                                                + ["-" + f for f in sorted(fa - fb)]))
    old = {e["regKey"]: e for e in base.get("entries") or [] if e.get("regKey")}
    new = {e["regKey"]: e for e in cur.get("entries") or [] if e.get("regKey")}
    for key in list(old) + [k for k in new if k not in old]:
        a, b = old.get(key), new.get(key)
        if a is None or b is None:
            changes.append("%s %s" % (key, "gone" if b is None else "new"))
            continue
        if a.get("verdict") != b.get("verdict"):
            changes.append("%s verdict %s -> %s" % (key, a.get("verdict"), b.get("verdict")))
        for side in ("real", "ghost"):
            x, y = _fx_side_core(a, side), _fx_side_core(b, side)
            if pp.fx_presence_reason(b.get("layer"), x, y) is not None:
                changes.append("%s %s.corePx %d -> %d" % (key, side, x, y))
        ca, cb = _dict(a.get("compare")), _dict(b.get("compare"))
        length = pp._num(_dict(b.get("real")).get("lengthPx")) or 0.0
        moves = list(REG_FX_MOVES) + [
            (name, max(_FXT[m + "FailMinPx"], _FXT[m + "FailLengthFraction"] * length)
             * _FXT["offsetWarnFraction"])
            for m, name in (("origin", "originDeltaPx"), ("lateral", "lateralOffsetPx"))]
        for name, tol in moves:
            x, y = pp._num(ca.get(name)), pp._num(cb.get(name))
            if x is not None and y is not None and abs(y - x) > tol:
                changes.append("%s %s %.3f -> %.3f" % (key, name, x, y))
    return changes


def compare_rows(cur: Dict, base: Dict) -> List[str]:
    """What moved between a case and its baseline: verdict, setup status, the worst
    shape blob, the colour blob, the minimum IoU, the rendered missing / extra counts and
    the live skin names; for a state case also each judged route (``event`` / ``start``:
    verdict, shape and colour blob, IoU) and the state flags; for an FX case its FX half
    (``fx_changes``). Empty when nothing moved past the REG_* tolerances."""
    changes = []

    def diff_text(key: str):
        if cur.get(key) != base.get(key):
            changes.append("%s %s -> %s" % (key, base.get(key), cur.get(key)))

    diff_text("verdict")
    diff_text("setupStatus")
    for key, tol in (("worstBlobPx", REG_BLOB_MOVE_PX), ("colorBlobPx", REG_COLOR_MOVE_PX),
                     ("missingRendered", 0), ("extraRendered", 0)):
        a, b = int(base.get(key) or 0), int(cur.get(key) or 0)
        if abs(b - a) > tol:
            changes.append("%s %d -> %d" % (key, a, b))
    iou = _iou_change("minIou", base.get("minIou"), cur.get("minIou"))
    if iou:
        changes.append(iou)
    for key in ("real", "ghost"):
        x = _blank((base.get("skinProof") or {}).get(key))
        y = _blank((cur.get("skinProof") or {}).get(key))
        if (x or "").lower() != (y or "").lower():
            changes.append("skin.%s %s -> %s" % (key, x, y))
    base_routes, cur_routes = base.get("routes") or {}, cur.get("routes") or {}
    for route in ROUTES:
        a, b = base_routes.get(route), cur_routes.get(route)
        if a is None and b is None:
            continue
        if a is None or b is None:
            changes.append("%s route %s -> %s" % (route, "absent" if a is None else "judged",
                                                  "absent" if b is None else "judged"))
            continue
        if a.get("verdict") != b.get("verdict"):
            changes.append("%s.verdict %s -> %s" % (route, a.get("verdict"), b.get("verdict")))
        for key, tol in (("maxShapeBlobPx", REG_BLOB_MOVE_PX),
                         ("maxColorBlobPx", REG_COLOR_MOVE_PX)):
            x, y = int(a.get(key) or 0), int(b.get(key) or 0)
            if abs(y - x) > tol:
                changes.append("%s.%s %d -> %d" % (route, key, x, y))
        iou = _iou_change("%s.minIou" % route, a.get("minIou"), b.get("minIou"))
        if iou:
            changes.append(iou)
    fa, fb = list(base.get("stateFlags") or []), list(cur.get("stateFlags") or [])
    if set(fa) != set(fb):
        added = [f for f in fb if f not in fa]
        gone = [f for f in fa if f not in fb]
        changes.append("stateFlags %s" % " ".join(["+" + f for f in added] + ["-" + f for f in gone]))
    changes.extend(fx_changes(cur.get("fx"), base.get("fx")))
    changes.extend(motion_changes(cur.get("motion"), base.get("motion")))
    return changes


def pair_profiles(current: Sequence[str], baseline: Sequence[str]) -> Dict[str, str]:
    """current profile -> baseline profile: the same name first; then, when exactly one
    profile on each side is left unmatched, those two (a re-run whose label changed)."""
    pairs = {p: p for p in current if p in baseline}
    left_c = [p for p in current if p not in pairs]
    left_b = [p for p in baseline if p not in pairs.values()]
    if len(left_c) == 1 and len(left_b) == 1:
        pairs[left_c[0]] = left_b[0]
    return pairs


def apply_regression(rows: List[Dict], baseline_rows: Sequence[Dict],
                     baseline_dirs: Sequence[str]) -> Dict[str, Any]:
    """Mark every row ``moved`` / ``new`` / ``same`` against the baseline (in place) and
    return the summary, including the baseline cases no current sweep has (``gone``).
    Rows pair by profile and ``regKey``: the case id for a part case (a state case is
    then compared route by route, ``compare_rows``), the control set kind and id for a
    control. The first row of a key on each side is the one compared."""
    cur_profiles = list(dict.fromkeys(r["profile"] for r in rows))
    base_profiles = list(dict.fromkeys(r["profile"] for r in baseline_rows))
    pairs = pair_profiles(cur_profiles, base_profiles)
    base_index: Dict[Tuple[str, str], Dict] = {}
    for r in baseline_rows:
        base_index.setdefault((r["profile"], r["regKey"]), r)
    counts = {REG_MOVED: 0, REG_NEW: 0, REG_SAME: 0}
    matched = set()
    for r in rows:
        bp = pairs.get(r["profile"])
        key = (bp, r["regKey"])
        base = base_index.get(key) if bp is not None and key not in matched else None
        if base is None:
            r["regression"] = {"status": REG_NEW, "changes": [], "baseline": None}
            counts[REG_NEW] += 1
            continue
        matched.add(key)
        changes = compare_rows(r, base)
        status = REG_MOVED if changes else REG_SAME
        r["regression"] = {"status": status, "changes": changes,
                           "baseline": {"verdict": base.get("verdict"),
                                        "worstBlobPx": base.get("worstBlobPx"),
                                        "colorBlobPx": base.get("colorBlobPx"),
                                        "minIou": base.get("minIou"),
                                        "routes": {k: (v or {}).get("verdict") for k, v in
                                                   (base.get("routes") or {}).items()}
                                        if base.get("routes") else None}}
        counts[status] += 1
    gone = sorted("%s/%s" % k for k in base_index if k not in matched
                  and k[0] in pairs.values())
    return {"dirs": list(baseline_dirs), "pairs": pairs, "counts": counts,
            "gone": gone, "unpairedBaselineProfiles":
                [p for p in base_profiles if p not in pairs.values()]}


def apply_pinned_regression(rows: List[Dict], sweeps: Sequence[Dict], keys: Sequence[str],
                            pinned: Dict[str, Any]) -> Dict[str, Any]:
    """Regression mode against the COMMITTED baseline (``--pinned``, design section 8 and
    10): each sweep's part cases go through ``partparity.gate_sweep`` with the baseline
    section of its manifest's profile and label and the accepted list, exactly the armed
    gate. A case is ``moved`` when the gate reds on it (drift past tolerance or an
    unaccepted fail), ``new`` when the baseline lacks it, else ``same``; its ``changes``
    list every gate finding on it (accepted fails, near-line fails and moves to the better
    side included, as notes). ``gone`` lists the baseline cases a sweep no longer plans.
    ``pinned`` is ``{"dir", "baselines": {profile: parsed file}, "accepted": [entries],
    "errors": [...]}``. In place."""
    counts = {REG_MOVED: 0, REG_NEW: 0, REG_SAME: 0}
    gone: List[str] = []
    gates: Dict[str, Any] = {}
    by_sweep: Dict[str, List[Dict]] = {}
    for r in rows:
        by_sweep.setdefault(r.get("sweep"), []).append(r)
    for k, s in enumerate(sweeps):
        manifest = s.get("manifest") if isinstance(s.get("manifest"), dict) else None
        sweep_rows_ = [r for r in by_sweep.get(keys[k], []) if r["kind"] == KIND_PART]
        if manifest is None:
            continue
        profile = pp.profile_of(manifest, None)
        label = manifest.get("label")
        doc = (pinned.get("baselines") or {}).get(profile)
        section = ((doc or {}).get("labels") or {}).get(label) if doc else None
        sidecars = {cid: sc for cid, sc in (s.get("sidecars") or {}).items() if isinstance(sc, dict)}
        verdicts = [pp.judge_case(sidecars[r["caseId"]]) for r in sweep_rows_
                    if r["caseId"] in sidecars]
        gate = pp.gate_sweep(str(label), profile, manifest, sidecars, verdicts, section,
                             pinned.get("accepted") or [])
        gates[keys[k]] = {"profile": profile, "label": label, "ok": gate.ok,
                          "baselineRuns": list(gate.baseline_runs), "counts": gate.counts()}
        findings: Dict[str, List[Any]] = {}
        for f in gate.reds:
            if f.case_id is None:
                continue
            if f.kind == pp.GATE_GONE:
                gone.append("%s/%s" % (s["profile"], f.case_id))
                continue
            findings.setdefault(f.case_id, []).append(f)
        for f in gate.unmeasured + gate.notes:
            if f.case_id is not None:
                findings.setdefault(f.case_id, []).append(f)
        for r in sweep_rows_:
            mine = findings.get(r["caseId"], [])
            # An unmeasured case makes the armed row INVALID, so it is never "same".
            red = any(f.kind in pp.GATE_RED_KINDS or f.kind == pp.GATE_UNMEASURED for f in mine)
            new = any(f.kind == pp.NOTE_NEW_CASE for f in mine) or section is None
            status = REG_MOVED if red else (REG_NEW if new else REG_SAME)
            r["regression"] = {"status": status,
                               "changes": [("%s: %s" % (f.kind, f.detail)) for f in mine],
                               "baseline": None}
            counts[status] += 1
    return {"dirs": [pinned.get("dir") or ""], "pairs": {}, "counts": counts,
            "gone": sorted(gone), "unpairedBaselineProfiles": [], "pinned": True,
            "gates": gates, "errors": list(pinned.get("errors") or [])}


def apply_page_states(rows: List[Dict], headers: Sequence[Dict], sweeps: Sequence[Dict],
                      keys: Sequence[str], lists: Dict[str, Any]) -> None:
    """A failing part case the accepted list explains whole (``partparity.page_state``) reads
    ``known`` or ``accepted``: its ``verdict`` (and its sweep header's count) becomes that, its
    ``partVerdict`` stays the judged one, ``accepted`` says by which entries. ``lists`` is
    ``load_pinned``'s dict; only a case its label's baseline measured can read so, after the gate
    judged it. In place, after the regression marks (which compare judged verdicts)."""
    head = {h["sweep"]: h for h in headers}
    by_sweep: Dict[str, List[Dict]] = {}
    for r in rows:
        if r["kind"] == KIND_PART and r["verdict"] == pp.VERDICT_FAIL:
            by_sweep.setdefault(r.get("sweep"), []).append(r)
    for k, s in enumerate(sweeps):
        manifest = s.get("manifest") if isinstance(s.get("manifest"), dict) else None
        if manifest is None or not by_sweep.get(keys[k]):
            continue
        profile = pp.profile_of(manifest, None)
        doc = (lists.get("baselines") or {}).get(profile)
        label = manifest.get("label")
        section = ((doc or {}).get("labels") or {}).get(label) if doc else None
        if section is None:
            continue
        sidecars = {cid: sc for cid, sc in (s.get("sidecars") or {}).items() if isinstance(sc, dict)}
        accepted = lists.get("accepted") or []
        verdicts = [pp.judge_case(sc) for cid, sc in sidecars.items()
                    if cid not in pp.ALL_CONTROL_IDS]
        gate = pp.gate_sweep(str(label), profile, manifest, sidecars, verdicts, section, accepted)
        states = pp.sweep_page_states(verdicts, sidecars, profile, accepted, section, gate)
        for r in by_sweep[keys[k]]:
            st = states.get(r["caseId"])
            if st is None:
                continue
            r["accepted"] = st.to_dict()
            r["verdict"] = st.state
            r["trigger"] = "%s (%s): %s" % (st.state, ", ".join(st.todos), r["trigger"])
            counts = (head.get(keys[k]) or {}).get("counts")
            if isinstance(counts, dict):
                counts[pp.VERDICT_FAIL] = counts.get(pp.VERDICT_FAIL, 0) - 1
                counts[st.state] = counts.get(st.state, 0) + 1


def apply_cross_links(rows: List[Dict]) -> None:
    """Link each case to the same case in every OTHER loaded profile (same ``regKey``:
    the case id, or for a control its set kind and id), else to that profile's cases of
    the same part name (another skin, or a case id that moved), so stock and ReStock
    read side by side. In place."""
    by_case: Dict[str, List[Dict]] = {}
    by_part: Dict[str, List[Dict]] = {}
    for r in rows:
        by_case.setdefault(r["regKey"], []).append(r)
        if r.get("part"):
            by_part.setdefault(str(r["part"]).lower(), []).append(r)
    for r in rows:
        links = []
        linked_profiles = set()
        for o in by_case.get(r["regKey"], []):
            if o["profile"] != r["profile"]:
                links.append({"id": o["id"], "profile": o["profile"], "skin": o["skin"],
                              "verdict": o["verdict"], "match": "same-case"})
                linked_profiles.add(o["profile"])
        if r["kind"] == KIND_PART and r.get("part"):
            for o in by_part.get(str(r["part"]).lower(), []):
                if o["profile"] != r["profile"] and o["profile"] not in linked_profiles \
                        and o["kind"] == KIND_PART:
                    links.append({"id": o["id"], "profile": o["profile"], "skin": o["skin"],
                                  "verdict": o["verdict"], "match": "same-part"})
        r["links"] = links


def apply_stowed_pairs(rows: List[Dict]) -> None:
    """Point each state case at its paired stowed case (``stowedCaseId``, same profile)
    when that case is loaded: the page's stowed column reads that case's REAL tile.
    Unpaired, the column falls back to the case's own ``ghost-stowed`` row. In place."""
    index = {(r["profile"], r["caseId"]): r for r in rows if r["kind"] == KIND_PART}
    for r in rows:
        sid = r.get("stowedCaseId")
        pair = index.get((r["profile"], sid)) if sid else None
        r["stowedPair"] = pair["id"] if pair is not None and pair is not r \
            and is_rest_case(pair) else None


def sweep_keys(sweeps: Sequence[Dict]) -> List[str]:
    """One key per loaded sweep, unique across the site: the manifest's label (else the
    directory name), sanitized, suffixed ``-<n>`` on a repeat."""
    keys: List[str] = []
    for s in sweeps:
        m = s.get("manifest") if isinstance(s.get("manifest"), dict) else {}
        label = m.get("label") if isinstance(m.get("label"), str) and m.get("label") else None
        base = sanitize_name(label or os.path.basename(os.path.normpath(s.get("dir") or "")))
        key, n = base, 2
        while key in keys:
            key, n = "%s-%d" % (base, n), n + 1
        keys.append(key)
    return keys


def build_site_data(sweeps: Sequence[Dict], baseline: Optional[Sequence[Dict]] = None,
                    generated_utc: Optional[str] = None,
                    pinned: Optional[Dict[str, Any]] = None,
                    lists: Optional[Dict[str, Any]] = None) -> Dict[str, Any]:
    """The whole ``data.js`` payload. Each sweep is a dict with ``profile``,
    ``profileNote``, ``dir``, ``manifest``, ``manifestError``, ``sidecars`` (case id ->
    parsed / None / SIDECAR_UNREADABLE), ``imageUrl`` (callable or None) and optional
    ``inflight`` / ``isolate`` lines and ``verdicts`` (a parsed partparity-verdicts.json).
    Sweeps of one profile merge (shards, or a stowed sweep and its state sweeps); a part
    case id seen twice in one profile keeps the first and is listed in the later sweep's
    ``duplicates``. Controls are exempt: each sweep's controls keep their own ids and
    their own entry in ``controlSets``. ``lists`` (``load_pinned``'s dict) gives the failing
    cases their known / accepted state (``apply_page_states``); None shows every fail as one."""
    rows: List[Dict] = []
    headers: List[Dict] = []
    control_sets: List[Dict] = []
    seen = set()
    keys = sweep_keys(sweeps)
    for k, s in enumerate(sweeps):
        sweep = sweep_rows(s["profile"], s.get("manifest"), s.get("sidecars") or {},
                           s.get("imageUrl"), keys[k], k)
        kept, dups = [], []
        for r in sweep:
            if r["id"] in seen:
                dups.append(r["caseId"])
                continue
            seen.add(r["id"])
            kept.append(r)
        rows.extend(kept)
        header = sweep_header(s["profile"], s.get("profileNote"), s.get("dir") or "",
                              s.get("manifest"), s.get("manifestError"),
                              s.get("sidecars") or {}, kept, s.get("inflight") or (),
                              s.get("isolate") or (), s.get("verdicts"), dups, keys[k])
        headers.append(header)
        ctl = [r["id"] for r in kept if r["kind"] == KIND_CONTROL]
        if ctl:
            control_sets.append({"profile": s["profile"], "sweep": keys[k],
                                 "kind": header["controlSet"], "ids": ctl})
    regression = None
    if baseline is not None:
        base_rows: List[Dict] = []
        base_keys = sweep_keys(baseline)
        for k, b in enumerate(baseline):
            base_rows.extend(sweep_rows(b["profile"], b.get("manifest"),
                                        b.get("sidecars") or {}, None, base_keys[k], k))
        regression = apply_regression(rows, base_rows, [b.get("dir") or "" for b in baseline])
    elif pinned is not None:
        regression = apply_pinned_regression(rows, sweeps, keys, pinned)
    if lists is not None:
        apply_page_states(rows, headers, sweeps, keys, lists)
    apply_cross_links(rows)
    apply_stowed_pairs(rows)
    groups = group_parts(rows)
    data = {
        "schema": DATA_SCHEMA,
        "generatedUtc": generated_utc,
        "thresholds": pp.thresholds(),
        "fxThresholds": dict(pp.FX_THRESHOLDS) if any(r["fx"] for r in rows) else None,
        "regressionTolerances": {"blobPx": REG_BLOB_MOVE_PX, "colorPx": REG_COLOR_MOVE_PX,
                                 "iou": REG_IOU_MOVE},
        "sweeps": headers,
        "profiles": list(dict.fromkeys(h["profile"] for h in headers)),
        "regression": regression,
        "counts": page_counts(rows, groups),
        "facets": facets(rows, groups),
        "controls": [r["id"] for r in rows if r["kind"] == KIND_CONTROL],
        "controlSets": control_sets,
        "groups": groups,
        "cases": rows,
    }
    if any(r.get("motion") for r in rows):
        data["motionThresholds"] = pp.motion_thresholds()
    return data


def render_data_js(data: Dict[str, Any]) -> str:
    """One JS statement; ASCII (``\\u`` escapes), and ``</`` broken so the literal is
    safe even if inlined into a ``<script>`` element."""
    text = json.dumps(data, ensure_ascii=True, separators=(",", ":"), allow_nan=False,
                      default=str)
    return DATA_JS_PREFIX + text.replace("</", "<\\/") + ";\n"


def parse_data_js(text: str) -> Dict[str, Any]:
    """The inverse of ``render_data_js`` (tests and tooling)."""
    if not text.startswith(DATA_JS_PREFIX):
        raise ValueError("not a parity data.js")
    body = text[len(DATA_JS_PREFIX):].rstrip()
    if body.endswith(";"):
        body = body[:-1]
    return json.loads(body)


def relative_url(from_dir: str, target: str) -> Optional[str]:
    """``target`` relative to ``from_dir`` as a percent-quoted POSIX URL, or None when no
    relative path exists (another drive on Windows)."""
    try:
        rel = os.path.relpath(target, from_dir)
    except ValueError:
        return None
    parts = rel.replace("\\", "/").split("/")
    return "/".join(urllib.parse.quote(p) for p in parts)


def inside(path: str, root: str) -> bool:
    p, r = os.path.normcase(os.path.abspath(path)), os.path.normcase(os.path.abspath(root))
    try:
        return os.path.commonpath([p, r]) == r
    except ValueError:
        return False


def find_repo_root(start: str) -> Optional[str]:
    cur = os.path.abspath(start)
    while True:
        if os.path.exists(os.path.join(cur, ".git")):
            return cur
        parent = os.path.dirname(cur)
        if parent == cur:
            return None
        cur = parent


def out_dir_refusal(out_dir: str, repo_root: Optional[str]) -> Optional[str]:
    """Why ``out_dir`` may not be written, or None. The repository tree is off limits
    (house rule), except the gitignored ``harness/results/`` the harvest writes to."""
    if repo_root is None or not inside(out_dir, repo_root):
        return None
    if inside(out_dir, os.path.join(repo_root, "harness", "results")):
        return None
    return "refusing to write into the repository tree (%s); pass --out outside it" % out_dir


def split_named_dir(arg: str, isdir: Callable[[str], bool] = os.path.isdir) -> Tuple[Optional[str], str]:
    """``NAME=<dir>`` -> (NAME, dir); a plain existing directory is never split."""
    if isdir(arg):
        return None, arg
    m = _NAMED_DIR_RE.match(arg)
    if m:
        return m.group(1), m.group(2)
    return None, arg


# ---------------------------------------------------------------------------
# --gif (design 9.2 reserved it, H.5 built it): per motion case an animation of the motion
# atlas, each frame the REAL | GHOST same time | GHOST same progress tiles of one view side by
# side, each shown for its real duration (motion_frame_delays_ms). Pure encoders over decoded
# pixels; ``write_motion_animations`` is the I/O around them.
# ---------------------------------------------------------------------------

ANIMATION_APNG = "apng"
ANIMATION_GIF = "gif"
ANIMATION_FORMATS: Tuple[str, ...] = (ANIMATION_APNG, ANIMATION_GIF)
ANIMATION_SUFFIX = {ANIMATION_APNG: ".motion.apng", ANIMATION_GIF: ".motion.gif"}
# A GIF has no partial alpha: its frames are the atlas composited over the page's tile
# background (``--tilebg``, light theme), so a soft edge stays the edge the page shows.
GIF_BACKGROUND: Tuple[int, int, int] = (0x8f, 0x95, 0x9c)
GIF_MAX_COLOURS = 256
_PNG_SIGNATURE = b"\x89PNG\r\n\x1a\n"


def motion_animation_rows(atlas_rows: Sequence[str], view: str) -> List[int]:
    """The atlas rows an animation frame shows, left to right: ``real:<view>``,
    ``ghost:<view>`` and, when the case has one, ``ghost-matched:<view>``."""
    out = []
    for kind in (pp.MOTION_ROW_REAL, pp.MOTION_ROW_GHOST, pp.MOTION_ROW_GHOST_MATCHED):
        name = "%s:%s" % (kind, view)
        if name in atlas_rows:
            out.append(list(atlas_rows).index(name))
    return out


def motion_animation_frames(atlas: Tuple[int, int, int, bytes], tile: int, atlas_rows: Sequence[str],
                            atlas_cols: Sequence[Any], view: str) -> Tuple[int, int, int, List[bytes]]:
    """(width, height, bytes per pixel, frames) of one case's animation: frame i is column i
    of the atlas rows ``motion_animation_rows`` names, side by side. Raises ValueError when
    the atlas is not the layout its sidecar names."""
    width, height, bpp, px = atlas
    if not isinstance(tile, int) or tile <= 0:
        raise ValueError("motionAtlas.tile=%r" % (tile,))
    if bpp not in (3, 4):
        raise ValueError("atlas has %d byte(s) per pixel, not RGB / RGBA" % bpp)
    if width != len(atlas_cols) * tile or height != len(atlas_rows) * tile:
        raise ValueError("atlas %dx%d is not %d cols x %d rows of %d px" % (
            width, height, len(atlas_cols), len(atlas_rows), tile))
    rows = motion_animation_rows(atlas_rows, view)
    if not rows:
        raise ValueError("no real or ghost row for view %s" % view)
    span = tile * bpp
    frames = []
    for i in range(len(atlas_cols)):
        lines = []
        for y in range(tile):
            for r in rows:
                start = ((r * tile + y) * width + i * tile) * bpp
                lines.append(px[start:start + span])
        frames.append(b"".join(lines))
    return len(rows) * tile, tile, bpp, frames


def _png_chunk(kind: bytes, body: bytes) -> bytes:
    return (struct.pack(">I", len(body)) + kind + body
            + struct.pack(">I", zlib.crc32(kind + body) & 0xFFFFFFFF))


def _png_scanlines(w: int, h: int, bpp: int, frame: bytes) -> bytes:
    stride = w * bpp
    return zlib.compress(b"".join(b"\x00" + frame[y * stride:(y + 1) * stride] for y in range(h)), 9)


def encode_apng(w: int, h: int, bpp: int, frames: Sequence[bytes], delays_ms: Sequence[int]) -> bytes:
    """An animated PNG looping forever: frame 0 is the IDAT (so a viewer without APNG shows
    the press frame), every frame replaces the whole canvas (``dispose_op`` none,
    ``blend_op`` source), each shown ``delays_ms[i]`` milliseconds."""
    if not frames or len(frames) != len(delays_ms):
        raise ValueError("%d frame(s), %d delay(s)" % (len(frames), len(delays_ms)))
    out = [_PNG_SIGNATURE,
           _png_chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6 if bpp == 4 else 2, 0, 0, 0)),
           _png_chunk(b"acTL", struct.pack(">II", len(frames), 0))]
    seq = 0
    for i, (frame, delay) in enumerate(zip(frames, delays_ms)):
        out.append(_png_chunk(b"fcTL", struct.pack(">IIIIIHHBB", seq, w, h, 0, 0,
                                                   min(int(delay), 0xFFFF), 1000, 0, 0)))
        seq += 1
        data = _png_scanlines(w, h, bpp, frame)
        if i == 0:
            out.append(_png_chunk(b"IDAT", data))
        else:
            out.append(_png_chunk(b"fdAT", struct.pack(">I", seq) + data))
            seq += 1
    out.append(_png_chunk(b"IEND", b""))
    return b"".join(out)


def _composite(rgba: Tuple[int, int, int, int], bg: Tuple[int, int, int]) -> Tuple[int, int, int]:
    a = rgba[3]
    return tuple((c * a + b * (255 - a) + 127) // 255 for c, b in zip(rgba[:3], bg))  # type: ignore


def median_cut(counts: Dict[Tuple[int, int, int], int],
               limit: int = GIF_MAX_COLOURS) -> Tuple[List[Tuple[int, int, int]], Dict[Tuple[int, int, int], int]]:
    """(palette, colour -> palette index): every colour exactly when there are at most
    ``limit``; else median cut (split the box whose widest channel is widest at its
    pixel-weighted median until ``limit`` boxes, each box's colour its weighted mean)."""
    colours = sorted(counts)
    if len(colours) <= limit:
        return colours, {c: i for i, c in enumerate(colours)}
    boxes = [colours]

    def spread(box):
        return max(max(c[ch] for c in box) - min(c[ch] for c in box) for ch in range(3))

    while len(boxes) < limit:
        boxes.sort(key=lambda b: (spread(b) if len(b) > 1 else -1, len(b)))
        box = boxes.pop()
        if len(box) < 2:
            boxes.append(box)
            break
        ch = max(range(3), key=lambda k: max(c[k] for c in box) - min(c[k] for c in box))
        box.sort(key=lambda c: c[ch])
        total = sum(counts[c] for c in box)
        acc, cut = 0, 1
        for i, c in enumerate(box[:-1]):
            acc += counts[c]
            if acc * 2 >= total:
                cut = i + 1
                break
        else:
            cut = len(box) - 1
        boxes.extend([box[:cut], box[cut:]])
    palette, lut = [], {}
    for i, box in enumerate(boxes):
        w = sum(counts[c] for c in box)
        palette.append(tuple(int(round(sum(c[ch] * counts[c] for c in box) / w)) for ch in range(3)))
        for c in box:
            lut[c] = i
    return palette, lut  # type: ignore


def lzw_encode(indices: bytes, min_code_size: int) -> bytes:
    """GIF's variable-width LZW (codes LSB first, at most 12 bits, a clear code when the
    table is full)."""
    clear, eoi = 1 << min_code_size, (1 << min_code_size) + 1
    out = bytearray()
    acc = nbits = 0

    def emit(code: int, size: int) -> None:
        nonlocal acc, nbits
        acc |= code << nbits
        nbits += size
        while nbits >= 8:
            out.append(acc & 0xFF)
            acc >>= 8
            nbits -= 8

    size = min_code_size + 1
    table: Dict[int, int] = {}
    nxt = eoi + 1
    emit(clear, size)
    if not indices:
        emit(eoi, size)
    else:
        prefix = indices[0]
        for k in indices[1:]:
            key = (prefix << 8) | k
            code = table.get(key)
            if code is not None:
                prefix = code
                continue
            emit(prefix, size)
            if nxt < 4096:
                table[key] = nxt
                nxt += 1
                if nxt > (1 << size) and size < 12:
                    size += 1
            else:
                emit(clear, size)
                table, nxt, size = {}, eoi + 1, min_code_size + 1
            prefix = k
        emit(prefix, size)
        emit(eoi, size)
    if nbits:
        out.append(acc & 0xFF)
    return bytes(out)


def encode_gif(w: int, h: int, bpp: int, frames: Sequence[bytes], delays_ms: Sequence[int],
               background: Tuple[int, int, int] = GIF_BACKGROUND) -> bytes:
    """A looping GIF89a: every frame composited over ``background``, one global palette over
    all frames (``median_cut``), each frame shown ``delays_ms[i]`` rounded to centiseconds
    (at least 2, MOTION_PLAY_MIN_MS)."""
    if not frames or len(frames) != len(delays_ms):
        raise ValueError("%d frame(s), %d delay(s)" % (len(frames), len(delays_ms)))
    counts: Dict[Tuple[int, ...], int] = {}
    for f in frames:
        for i in range(0, len(f), bpp):
            px = tuple(f[i:i + bpp])
            counts[px] = counts.get(px, 0) + 1
    flat = {p: (_composite(p, background) if bpp == 4 else p) for p in counts}
    merged: Dict[Tuple[int, int, int], int] = {}
    for p, n in counts.items():
        merged[flat[p]] = merged.get(flat[p], 0) + n  # type: ignore
    palette, lut = median_cut(merged)
    index_of = {p: lut[flat[p]] for p in counts}  # type: ignore
    bits = max(1, (len(palette) - 1).bit_length())
    table = b"".join(bytes(c) for c in palette) + b"\x00\x00\x00" * ((1 << bits) - len(palette))
    out = [b"GIF89a", struct.pack("<HHBBB", w, h, 0x80 | 0x70 | (bits - 1), 0, 0), table,
           b"\x21\xff\x0bNETSCAPE2.0\x03\x01\x00\x00\x00"]
    mcs = max(2, bits)
    for f, delay in zip(frames, delays_ms):
        cs = max(MOTION_PLAY_MIN_MS // 10, int(round(delay / 10.0)))
        out.append(b"\x21\xf9\x04" + struct.pack("<BHB", 0x04, min(cs, 0xFFFF), 0) + b"\x00")
        out.append(b"\x2c" + struct.pack("<HHHHB", 0, 0, w, h, 0))
        idx = bytes(index_of[tuple(f[i:i + bpp])] for i in range(0, len(f), bpp))
        data = lzw_encode(idx, mcs)
        out.append(bytes([mcs]))
        for i in range(0, len(data), 255):
            block = data[i:i + 255]
            out.append(bytes([len(block)]) + block)
        out.append(b"\x00")
    out.append(b"\x3b")
    return b"".join(out)


def apply_animation(row: Dict[str, Any], url: str, file_name: str, fmt: str) -> None:
    """Point a motion row's ``strips`` slot at the animation ``--gif`` wrote. In place."""
    strips = row.get("strips") if isinstance(row.get("strips"), dict) else motion_strips(row["motion"])
    strips.update(animation=url, animationFile=file_name, animationFormat=fmt)
    row["strips"] = strips


# ---------------------------------------------------------------------------
# I/O shell.
# ---------------------------------------------------------------------------

def _read_json(path: str) -> Tuple[Optional[Any], Optional[str]]:
    try:
        with open(path, "r", encoding="utf-8-sig") as fh:
            return json.load(fh), None
    except FileNotFoundError:
        return None, "absent"
    except (OSError, ValueError) as exc:
        return None, "unreadable: %s" % exc


def _read_lines(path: str) -> List[str]:
    try:
        with open(path, "r", encoding="utf-8-sig") as fh:
            return fh.read().splitlines()
    except OSError:
        return []


def load_sweep(directory: str, explicit_name: Optional[str] = None) -> Dict[str, Any]:
    """Read one sweep directory: the manifest, every sidecar, the state files and an
    optional ``partparity-verdicts.json``. Never raises on bad content."""
    manifest, manifest_error = _read_json(os.path.join(directory, pp.MANIFEST_FILE))
    if manifest is not None and not isinstance(manifest, dict):
        manifest, manifest_error = None, "not a JSON object"
    names = sorted(os.listdir(directory))
    sidecars: Dict[str, Any] = {}
    for name in names:
        if not name.endswith(pp.SIDECAR_SUFFIX):
            continue
        case_id = name[:-len(pp.SIDECAR_SUFFIX)]
        doc, err = _read_json(os.path.join(directory, name))
        sidecars[case_id] = doc if isinstance(doc, dict) else SIDECAR_UNREADABLE
    verdicts, _ = _read_json(os.path.join(directory, pp.VERDICTS_FILE))
    dir_name = os.path.basename(os.path.normpath(directory))
    profile, note = profile_name(manifest, dir_name, explicit_name)
    return {
        "profile": profile, "profileNote": note, "dir": os.path.abspath(directory),
        "manifest": manifest, "manifestError": manifest_error, "sidecars": sidecars,
        "files": set(names), "inflight": _read_lines(os.path.join(directory, pp.INFLIGHT_FILE)),
        "isolate": _read_lines(os.path.join(directory, pp.ISOLATE_FILE)),
        "verdicts": verdicts if isinstance(verdicts, dict) else None,
    }


def load_pinned(base_dir: str, sweeps: Sequence[Dict]) -> Dict[str, Any]:
    """The committed baseline files of every profile the sweeps name, and the accepted
    list, for ``--pinned``. A file that will not load is recorded in ``errors``."""
    import tomllib
    out: Dict[str, Any] = {"dir": os.path.abspath(base_dir), "baselines": {}, "accepted": [],
                           "errors": []}
    for s in sweeps:
        profile = pp.profile_of(s.get("manifest") if isinstance(s.get("manifest"), dict) else None, None)
        if not profile or profile in out["baselines"]:
            continue
        doc, err = _read_json(os.path.join(base_dir, pp.baseline_file_name(profile)))
        problems = [err] if err else pp.validate_baseline(doc, profile)
        if problems:
            out["errors"].append("%s: %s" % (pp.baseline_file_name(profile), "; ".join(problems[:3])))
        else:
            out["baselines"][profile] = doc
    path = os.path.join(base_dir, pp.ACCEPTED_FILE)
    if os.path.isfile(path):
        try:
            with open(path, "rb") as fh:
                entries, errors = pp.parse_accepted(tomllib.load(fh))
            out["accepted"] = entries
            out["errors"].extend(errors)
        except (OSError, ValueError) as exc:
            out["errors"].append("%s: %s" % (pp.ACCEPTED_FILE, exc))
    return out


def plan_images(sweeps: List[Dict], out_dir: str, mode: str) -> List[Tuple[str, str]]:
    """Give every sweep an ``imageUrl`` callable; return the (src, dst) copies owed.
    ``in-place``: relative to the sweep dir (copy only when no relative path exists);
    ``copy``: under ``<out>/img/<k>/``."""
    copies: List[Tuple[str, str]] = []
    for k, s in enumerate(sweeps):
        files = s["files"]
        rel_base = relative_url(out_dir, s["dir"]) if mode == "in-place" else None
        if rel_base is not None:
            def url(name, _files=files, _base=rel_base):
                if name not in _files:
                    return None
                return (_base + "/" if _base not in ("", ".") else "") + urllib.parse.quote(name)
        else:
            sub = "img/%d" % k

            def url(name, _files=files, _dir=s["dir"], _sub=sub):
                if name not in _files:
                    return None
                copies.append((os.path.join(_dir, name), os.path.join(out_dir, *_sub.split("/"), name)))
                return _sub + "/" + urllib.parse.quote(name)
        s["imageUrl"] = url
        s["imageMode"] = "in-place" if rel_base is not None else "copy"
    return copies


def copy_images(copies: Sequence[Tuple[str, str]]) -> Tuple[int, int]:
    """Copy each image unless an up-to-date copy is there; returns (copied, kept)."""
    copied = kept = 0
    for src, dst in dict.fromkeys(copies):
        try:
            st = os.stat(src)
        except OSError:
            continue
        try:
            dt = os.stat(dst)
            if dt.st_size == st.st_size and dt.st_mtime >= st.st_mtime:
                kept += 1
                continue
        except OSError:
            pass
        os.makedirs(os.path.dirname(dst), exist_ok=True)
        shutil.copy2(src, dst)
        copied += 1
    return copied, kept


def _write_text(path: str, text: str) -> None:
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="ascii", newline="\n") as fh:
        fh.write(text)
    os.replace(tmp, path)


def _write_bytes(path: str, data: bytes) -> None:
    tmp = path + ".tmp"
    with open(tmp, "wb") as fh:
        fh.write(data)
    os.replace(tmp, path)


def write_motion_animations(data: Dict[str, Any], sweeps: Sequence[Dict], out_dir: str,
                            fmt: str) -> Tuple[int, List[str]]:
    """``--gif``: encode every motion case's animation (``fmt`` apng or gif) from its motion
    atlas into ``<out>/img/<k>/<caseId>.motion.<ext>`` and point its row's ``strips`` at it.
    Returns (written, problems); a case whose atlas will not read is a problem, never a stop."""
    if _HERE not in sys.path:
        sys.path.insert(0, _HERE)
    import gui_mirror  # the stdlib PNG reader the GUI mirror already ships
    written, problems = 0, []
    for row in data.get("cases") or []:
        m = row.get("motion")
        if not m or not m.get("atlasFile"):
            continue
        k = row.get("sweepIndex") or 0
        if k >= len(sweeps):
            continue
        src = os.path.join(sweeps[k]["dir"], m["atlasFile"])
        try:
            atlas = gui_mirror.read_png(src)
            w, h, bpp, frames = motion_animation_frames(atlas, m.get("tile"), m.get("atlasRows") or [],
                                                        m.get("atlasCols") or [],
                                                        m.get("animationView") or "")
            delays = list(m.get("delaysMs") or [])
            if len(delays) != len(frames):
                raise ValueError("%d atlas column(s), %d frame delay(s)" % (len(frames), len(delays)))
            blob = (encode_apng if fmt == ANIMATION_APNG else encode_gif)(w, h, bpp, frames, delays)
        except Exception as exc:  # gui_mirror.read_png raises what a damaged file makes it raise
            problems.append("%s: %s: %s: %s" % (row.get("id"), m["atlasFile"], type(exc).__name__, exc))
            continue
        name = row["caseId"] + ANIMATION_SUFFIX[fmt]
        sub = "img/%d" % k
        os.makedirs(os.path.join(out_dir, *sub.split("/")), exist_ok=True)
        _write_bytes(os.path.join(out_dir, *sub.split("/"), name), blob)
        apply_animation(row, sub + "/" + urllib.parse.quote(name), name, fmt)
        written += 1
    return written, problems


def main(argv: Optional[Sequence[str]] = None) -> int:
    ap = argparse.ArgumentParser(
        description="Static offline viewer over part ghost parity sweep directories "
                    "(docs/dev/design-part-ghost-parity.md section 8).")
    ap.add_argument("dirs", nargs="+", metavar="DIR",
                    help="sweep directory (manifest.json + per-case files); NAME=DIR names "
                         "its profile")
    ap.add_argument("--baseline", action="append", default=[], metavar="DIR",
                    help="an earlier sweep directory to compare with (regression mode); "
                         "repeat for several profiles")
    ap.add_argument("--pinned", nargs="?", const=DEFAULT_PINNED_DIR, metavar="DIR",
                    help="regression mode against the committed baseline and accepted list "
                         "(the armed gate's view; default dir harness/partparity)")
    ap.add_argument("--out", metavar="DIR",
                    help="output directory (default: <first dir>/viewer/)")
    ap.add_argument("--images", choices=("auto", "copy", "in-place"), default="auto",
                    help="reference images in place or copy them under <out>/img/ "
                         "(auto: in place for the default --out, copy otherwise)")
    ap.add_argument("--gif", action="store_true",
                    help="write each motion case's animation from its motion atlas under "
                         "<out>/img/<k>/ (design Appendix H.5)")
    ap.add_argument("--gif-format", choices=ANIMATION_FORMATS, default=None,
                    help="the animation format for --gif (default apng: exact colours and "
                         "alpha; gif: a 256-colour palette over the tile grey)")
    args = ap.parse_args(argv)

    if args.gif_format and not args.gif:
        print("part_parity_view: --gif-format names the format --gif writes; pass --gif",
              file=sys.stderr)
        return 2

    sweeps = []
    for arg in args.dirs:
        name, directory = split_named_dir(arg)
        if not os.path.isdir(directory):
            print("part_parity_view: not a directory: %s" % directory, file=sys.stderr)
            return 2
        sweeps.append(load_sweep(directory, name))
    baseline = []
    for arg in args.baseline:
        name, directory = split_named_dir(arg)
        if not os.path.isdir(directory):
            print("part_parity_view: baseline is not a directory: %s" % directory,
                  file=sys.stderr)
            return 2
        baseline.append(load_sweep(directory, name))

    if args.pinned and args.baseline:
        print("part_parity_view: --pinned and --baseline are two regression modes; pass one",
              file=sys.stderr)
        return 2
    lists = load_pinned(args.pinned or DEFAULT_PINNED_DIR, sweeps)
    pinned = lists if args.pinned else None
    for err in lists["errors"]:
        if err.endswith(": absent") and not args.pinned:
            continue  # a profile with no baseline (the FX lanes) still has its accepted list
        print("part_parity_view: accepted list / baseline: %s" % err, file=sys.stderr)

    out_dir = os.path.abspath(args.out) if args.out else os.path.join(sweeps[0]["dir"],
                                                                       DEFAULT_OUT_LEAF)
    refusal = out_dir_refusal(out_dir, find_repo_root(_HERE))
    if refusal:
        print("part_parity_view: %s" % refusal, file=sys.stderr)
        return 2
    mode = args.images
    if mode == "auto":
        mode = "copy" if args.out else "in-place"
    os.makedirs(out_dir, exist_ok=True)
    copies = plan_images(sweeps, out_dir, mode)

    import datetime
    stamp = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    data = build_site_data(sweeps, baseline if args.baseline else None, stamp, pinned, lists)
    copied, kept = copy_images(copies)
    animated = None
    if args.gif:
        fmt = args.gif_format or ANIMATION_APNG
        if not any(r.get("motion") for r in data["cases"]):
            print("part_parity_view: --gif: no motion case in these sweeps, no animation written")
        else:
            animated, problems = write_motion_animations(data, sweeps, out_dir, fmt)
            for p in problems:
                print("part_parity_view: --gif: %s" % p, file=sys.stderr)
    data_js = render_data_js(data)
    _write_text(os.path.join(out_dir, DATA_JS_FILE), data_js)
    _write_text(os.path.join(out_dir, INDEX_FILE), INDEX_HTML)
    for s in sweeps:
        if s.get("profileNote"):
            print("part_parity_view: %s: %s" % (s["dir"], s["profileNote"]))
        if s.get("imageMode") == "copy" and mode == "in-place":
            print("part_parity_view: %s: no relative path from the output, images copied"
                  % s["dir"])
    print("part_parity_view: wrote %s (%d case(s), %d profile(s), data.js %d KB, images "
          "copied=%d up-to-date=%d)" % (os.path.join(out_dir, INDEX_FILE), len(data["cases"]),
                                         len(data["profiles"]), len(data_js) // 1024,
                                         copied, kept))
    if animated is not None:
        print("part_parity_view: wrote %d %s animation(s)" % (animated, args.gif_format or ANIMATION_APNG))
    return 0


# ---------------------------------------------------------------------------
# The page. Static: everything it shows comes from data.js. Every dynamic string is
# set through textContent / attributes, never innerHTML.
# ---------------------------------------------------------------------------

INDEX_HTML = r"""<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="color-scheme" content="light dark">
<title>Part ghost parity</title>
<style>
:root {
  --bg: #f4f5f7; --fg: #1b1f24; --muted: #5a636e; --card: #ffffff; --border: #d3d8df; --code: #eef1f4;
  --focus: #1b5fb4;
  /* identity: which side a picture is. Deliberately not a verdict colour. */
  --real: #1d5fd6; --real-fg: #ffffff; --ghost: #a1239f; --ghost-fg: #ffffff; --diff: #3a3f46; --diff-fg: #ffffff;
  /* verdicts */
  --pass: #2f9a4f; --warn: #d39200; --fail: #d22f2f; --error: #8b9099; --known: #4d6fa8;
  --pass-soft: #e2f4e7; --warn-soft: #fcf1d2; --fail-soft: #fbe1e1; --error-soft: #eceef1;
  --warn-text: #8a5d00; --tilebg: #8f959c; --t: min(200px, calc((100vw - 132px) / 3));
  --ts: min(170px, calc((100vw - 150px) / 5));
}
@media (prefers-color-scheme: dark) {
  :root {
    --bg: #121519; --fg: #e3e6ea; --muted: #9aa3ae; --card: #1a1f25; --border: #323a44; --code: #222930;
    --focus: #8fbdf5;
    --real: #4f8ff7; --real-fg: #08152b; --ghost: #d257cf; --ghost-fg: #23061f; --diff: #5b626b; --diff-fg: #ffffff;
    --pass: #49c06b; --warn: #f0b429; --fail: #f05252; --error: #8e949d; --known: #7f9fd6;
    --warn-text: #f0b429; --pass-soft: #163521; --warn-soft: #3d300c; --fail-soft: #431919; --error-soft: #262b31;
  }
}
* { box-sizing: border-box; }
body { margin: 0; background: var(--bg); color: var(--fg);
  font: 14px/1.4 system-ui, -apple-system, "Segoe UI", Roboto, sans-serif; }
a { color: var(--focus); }
:focus-visible { outline: 3px solid var(--focus); outline-offset: 2px; }
.muted, .note { color: var(--muted); }
.note { font-size: 12px; }
h1 { font-size: 18px; margin: 0; }
h2 { font-size: 16px; margin: 0; }
/* sticky header: counters + filters */
#top { position: sticky; top: 0; z-index: 10; background: var(--bg); border-bottom: 1px solid var(--border);
  padding: 8px 16px; display: flex; flex-wrap: wrap; gap: 6px 14px; align-items: center; }
.counters { display: flex; flex-wrap: wrap; gap: 4px; }
#top label { display: inline-flex; gap: 4px; align-items: center; font-size: 13px; color: var(--muted); }
select, input, button { font: inherit; color: var(--fg); background: var(--card); border: 1px solid var(--border);
  border-radius: 6px; padding: 3px 6px; max-width: 200px; }
input[type=search] { width: 200px; }
input[type=checkbox] { width: auto; }
.shown { color: var(--muted); font-size: 12px; margin-left: auto; }
main { padding: 8px 16px 40px; }
/* verdict chips */
.vc { display: inline-block; font-size: 11px; font-weight: 700; letter-spacing: .03em; line-height: 18px;
  padding: 0 7px; border-radius: 9px; color: #fff; text-transform: uppercase; white-space: nowrap; }
.vc.pass { background: var(--pass); } .vc.warn { background: var(--warn); color: #1d1600; }
.vc.fail { background: var(--fail); } .vc.error { background: var(--error); color: #111; }
/* not a verdict: a reference case or entry (design E.6), a not-applicable control, an entry
   whose measures were skipped (weak cores, E.4) or that neither side drew */
.vc.reference, .vc.na, .vc.skipped, .vc.empty { background: transparent; color: var(--fg); border: 1px dashed var(--fg); line-height: 16px; }
/* a fail the accepted list explains whole: known = ruled by the owner, accepted = a known cause
   that is not the ghost's. Counted apart from the fails; what was judged stays, unfilled. */
.vc.known, .vc.accepted { background: transparent; color: var(--fg); border: 2px solid var(--known); line-height: 14px; }
.vc.accepted { border-style: dashed; }
.tr-known, .tr-accepted { color: var(--muted); font-weight: 600; }
.quiet .vc.fail { background: transparent; color: var(--fail); border: 1px dashed var(--fail); line-height: 16px; }
.quiet .tr-fail { color: var(--muted); }
.chip.owner { border: 2px solid var(--fail); color: var(--fail); font-weight: 700; line-height: 14px; }
.chip { display: inline-block; font-size: 11px; line-height: 18px; padding: 0 7px; border-radius: 9px;
  background: var(--code); border: 1px solid var(--border); white-space: nowrap; }
.chip.moved { border-color: var(--warn); }
/* the legend and the identity captions */
.legend { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; margin: 4px 0 10px; font-size: 13px; }
.idtag { display: inline-block; padding: 1px 8px; border-radius: 4px; font-weight: 700; font-size: 12px; }
.idtag.real, figcaption.real { background: var(--real); color: var(--real-fg); }
.idtag.ghost, figcaption.ghost { background: var(--ghost); color: var(--ghost-fg); }
.idtag.diff, figcaption.diff { background: var(--diff); color: var(--diff-fg); }
/* sweeps and controls */
details.box { background: var(--card); border: 1px solid var(--border); border-radius: 8px; margin: 0 0 10px; padding: 6px 10px; }
details.box > summary { cursor: pointer; font-weight: 600; }
details.box.bad { border: 3px solid var(--fail); }
details.box.bad > summary { color: var(--fail); }
.kv { display: grid; grid-template-columns: max-content 1fr; gap: 1px 10px; font-size: 12px; margin: 6px 0; }
.kv > div { overflow-wrap: anywhere; }
.kv > div:nth-child(odd) { color: var(--muted); }
.bad-text { color: var(--fail); font-weight: 600; }
/* part groups and skin subgroups */
.group { background: var(--card); border: 4px solid var(--pass); border-radius: 10px; margin: 0 0 14px; padding: 8px 10px;
  content-visibility: auto; contain-intrinsic-size: auto 700px; }
.group.warn { border-color: var(--warn); } .group.fail { border-color: var(--fail); } .group.error { border-color: var(--error); }
.ghead { display: flex; flex-wrap: wrap; gap: 4px 10px; align-items: baseline; }
.ghead .name, .ghead .src { color: var(--muted); font-size: 13px; }
.trigger { flex-basis: 100%; font-size: 13px; font-weight: 600; }
.tr-fail { color: var(--fail); font-weight: 600; } .tr-warn { color: var(--warn-text); font-weight: 600; }
.tr-error { color: var(--muted); font-weight: 600; }
.skin { border: 2px solid var(--pass); border-radius: 8px; margin: 8px 0 0; padding: 6px 8px; }
.skin.warn { border-color: var(--warn); } .skin.fail { border-color: var(--fail); } .skin.error { border-color: var(--error); }
.skin.ctl-ok { border-color: var(--pass); } .skin.ctl-bad { border-color: var(--fail); } .skin.ctl-na { border-color: var(--border); }
.group.reference, .skin.reference, .state.reference { border-color: var(--muted); border-style: dashed; }
.group.known, .skin.known, .state.known { border-color: var(--known); }
.group.accepted, .skin.accepted, .state.accepted { border-color: var(--known); border-style: dashed; }
/* state sub-blocks inside a skin (design D.7) */
.state { border: 2px solid var(--pass); border-radius: 8px; margin: 6px 0 0 10px; padding: 4px 8px; }
.state.warn { border-color: var(--warn); } .state.fail { border-color: var(--fail); } .state.error { border-color: var(--error); }
.state.ctl-ok { border-color: var(--pass); } .state.ctl-bad { border-color: var(--fail); }
figure.st { width: var(--ts); } figure.st .tile { width: var(--ts); height: var(--ts); }
figure.ref .tile { outline: 2px dashed var(--fg); outline-offset: -5px; }
figcaption.ref { font-style: italic; }
/* effects (design E.7): flame over black, smoke over the page's matte, each crop flattened so
   the difference of two equal tiles is black whatever their coverage */
.fxbox { margin: 6px 0 0; border-top: 1px solid var(--border); padding-top: 4px; }
.fxbox .vname { width: 84px; }
.tile.fx-flame, .tile.fx-flame .layer { background-color: #000; }
.tile.fx-smoke, .tile.fx-smoke .layer { background-color: var(--tilebg); }
.tile.film { background: #262626; }
figure.fxs { width: var(--ts); } figure.fxs .tile { width: var(--ts); height: var(--ts); }
figure.strip, figure.strip .tile { width: min(256px, calc((100vw - 60px) / 2)); }
figure.strip .tile { height: min(256px, calc((100vw - 60px) / 2)); }
@keyframes filmstrip { from { background-position-x: 0%; } to { background-position-x: var(--sxe); } }
.layer.film { animation: filmstrip calc(var(--k) * 110ms) steps(var(--k)) infinite; animation-play-state: paused; }
body.stripsplay .layer.film { animation-play-state: running; }
/* motion (design Appendix H.5): every crop reads its case's frame index --f */
.mobox { margin: 6px 0 0; border-top: 1px solid var(--border); padding-top: 4px; --f: 0; }
.mctl { display: flex; flex-wrap: wrap; gap: 4px 8px; align-items: center; font-size: 12px; padding: 4px 0; }
.mctl input[type=range] { width: min(320px, 60vw); max-width: none; padding: 0; }
.mframe { font-size: 12px; font-variant-numeric: tabular-nums; }
.mchart { width: min(480px, 100%); height: auto; display: block; margin: 4px 0 0; }
.mchart .ax { stroke: var(--muted); } .mchart .lv { stroke: var(--border); stroke-dasharray: 2 3; }
.mchart text { fill: var(--muted); font-size: 10px; }
.mchart .pl { fill: none; stroke-width: 2; } .mchart .pl.real { stroke: var(--real); } .mchart .pl.ghost { stroke: var(--ghost); stroke-dasharray: 5 3; }
.mchart .mk.real { fill: var(--real); } .mchart .mk.ghost { fill: var(--ghost); }
.mchart .press { stroke: var(--fg); } .mchart .ev { stroke: var(--warn); stroke-width: 2; }
.mchart .lag { stroke: var(--fail); stroke-width: 3; } .mchart .fline { stroke: var(--fg); stroke-dasharray: 2 2; }
.knownbox { border: 2px dashed var(--muted); border-radius: 8px; margin: 8px 0 2px; padding: 4px 8px; }
.knownbox .tile { outline: 2px dashed var(--muted); outline-offset: -5px; }
.knownbox .vmeta, .knownbox .cap { color: var(--muted); }
.chip.known { border-style: dashed; color: var(--muted); }
button[aria-pressed=true] { border-color: var(--focus); font-weight: 700; }
.shead { display: flex; flex-wrap: wrap; gap: 4px 8px; align-items: baseline; font-size: 13px; }
.shead .skname { font-weight: 600; }
.shead .trig { flex-basis: 100%; font-size: 12px; }
.vrow { display: flex; flex-wrap: wrap; gap: 6px 8px; align-items: flex-start; padding: 6px 0 2px; }
.vname { width: 64px; font-size: 12px; font-weight: 600; padding-top: 18px; }
figure { margin: 0; width: var(--t); }
figcaption { font-size: 11px; font-weight: 700; padding: 1px 4px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis;
  border-radius: 4px 4px 0 0; }
figcaption .short { display: none; }
.tile { position: relative; width: var(--t); height: var(--t); background: var(--tilebg); overflow: hidden; cursor: zoom-in; border: 0; padding: 0; display: block; }
figure.real .tile { box-shadow: inset 0 0 0 2px var(--real); }
figure.ghost .tile { box-shadow: inset 0 0 0 2px var(--ghost); }
.tile .layer { position: absolute; inset: 0; background-repeat: no-repeat; }
.tile.diff { background: #000; isolation: isolate; }
.tile.diff .layer.blend { mix-blend-mode: difference; }
body.nodiff figure.diff { display: none; }
.vmeta { font-size: 12px; max-width: 220px; padding-top: 18px; }
.vmeta .vc { margin-bottom: 2px; }
.nopic { width: var(--t); height: var(--t); display: flex; align-items: center; justify-content: center; text-align: center;
  font-size: 12px; color: var(--muted); border: 1px dashed var(--border); }
details.more { margin-top: 6px; font-size: 12px; }
details.more > summary { cursor: pointer; color: var(--muted); }
table { border-collapse: collapse; font-size: 12px; margin: 4px 0 8px; }
th, td { border: 1px solid var(--border); padding: 2px 6px; text-align: left; vertical-align: top; overflow-wrap: anywhere; }
th { background: var(--code); }
td.num { text-align: right; font-variant-numeric: tabular-nums; }
td.hit { background: var(--fail-soft); font-weight: 700; }
.tablewrap { overflow-x: auto; max-width: 100%; }
pre { background: var(--code); padding: 6px; border-radius: 6px; font-size: 11px; white-space: pre-wrap; overflow-wrap: anywhere; }
/* the 1:1 dialog */
dialog { border: 1px solid var(--border); border-radius: 10px; background: var(--card); color: var(--fg); max-width: 96vw; max-height: 94vh; padding: 10px; }
dialog::backdrop { background: rgba(0, 0, 0, .6); }
dialog .pair { display: flex; flex-wrap: wrap; gap: 8px; }
dialog figure, dialog figure.st, dialog figure.fxs, dialog figure.strip { width: auto; }
dialog .tile { cursor: default; }
@media (max-width: 640px) {
  :root { --t: calc((100vw - 52px) / 2); --ts: calc((100vw - 52px) / 2); }
  body:not(.nodiff) figure.diff { display: none; }
  figcaption .full { display: none; } figcaption .short { display: inline; }
  .vname { width: 100%; padding-top: 0; } .vmeta { padding-top: 0; max-width: none; }
  input[type=search] { width: 140px; }
}
</style>
</head>
<body>
<div id="top" role="search"></div>
<main>
  <h1>Part ghost parity</h1>
  <div class="legend">
    <span class="idtag real">REAL part (stock KSP)</span>
    <span class="idtag ghost">GHOST (Parsek reconstruction)</span>
    <span class="idtag diff">DIFFERENCE (black = identical)</span>
    <span class="note">Verdicts are automatic (harness/lib/partparity.py); the border colour of a part and of each skin is its verdict. known / accepted (blue): a fail the accepted list explains whole, ruled by the owner / a known cause that is not the ghost's, counted apart. owner-flagged: open, kept in sight whatever the verdict. Click a picture for 1:1. j / k: next / previous part.</span>
  </div>
  <p class="note" id="statelegend" hidden>State cases (deployed, open, lit, semi, full, jettisoned): each view shows STOWED (the paired stowed case's REAL part when its sweep is loaded, else the case's own stowed ghost as a dashed reference, not judged), REAL in the state, GHOST event route (the stowed snapshot plus the recorded part events, as a flight replays it), GHOST start route (a recording that starts in the state) and the DIFFERENCE of real vs the event ghost. Both ghost routes are judged; the case takes the worse one.</p>
  <p class="note" id="fxlegend" hidden>Effect cases (engine plumes, RCS puffs, heat glow, lamps on a plate): under the body rows, the strip plays 12 frames of fx-side-a, body and effects together, REAL and GHOST (event route) in lock step (Play / Pause in the header). Then one row per effect view and layer: flame over black, smoke over the matte, each picture the mean of the samples with how often a pixel was covered as its opacity; a layer is rendered alone, so the body never hides the plume. The measures beside a row are ghost against real (1.00 = equal). A layer nothing draws has no row; the line under the rows names it. A dashed verdict is not judged: a Waterfall case reads reference, with the verdict it would have had. An RCS ghost fires every nozzle at the module's mean power (a known difference, owner ruling 2026-11-22), so the judged rows hide its nozzles the real part did not fire and the dashed block shows all of them, for information only.</p>
  <p class="note" id="motionlegend" hidden>Motion cases (the part moving from stowed to its end state, design Appendix H): each view shows REAL, GHOST at the same time since the press, GHOST at the same progress (the ghost's frame whose pose progress matches the real's) and the DIFFERENCE of real vs the same-time ghost, all crops of the motion atlas on one frame clock. Play / Pause plays the frames at their real offsets from the press (0.25x slows them), the slider picks a frame, and the chart under them plots both sides' progress against time with the frame shown as a dotted line. The chips are the motion measures: lag (t50 ghost minus real), duration ratio (t10 to t90), curve shape and, for a servo, the angle.</p>
  <p id="nodata" hidden>data.js did not load: open this page from the folder the viewer wrote, next to its data.js.</p>
  <details class="box" id="sweeps"><summary id="sweepsum">Sweeps</summary><div id="sweepbody"></div></details>
  <details class="box" id="controls"><summary id="ctlsum">Controls</summary><div id="ctlbody"></div></details>
  <div id="groups"></div>
</main>
<dialog id="zoom" aria-label="One view at 1:1"><form method="dialog"><button>Close (Esc)</button></form><div id="zoombody"></div></dialog>
<script src="data.js"></script>
<script>
(function () {
  "use strict";
  var D = window.PARITY_DATA;
  if (!D) { document.getElementById("nodata").hidden = false; return; }
  var CASE = {}, GROUP_EL = {}, CASE_GROUP = {};
  D.cases.forEach(function (c) { CASE[c.id] = c; });
  D.groups.forEach(function (g, i) {
    g._i = i;
    g.cases.forEach(function (id) { CASE_GROUP[id] = g; });
    g._text = [g.title, g.part, g.source, g.profile].concat(g.cases.map(function (id) { var c = CASE[id]; return [c.caseId, c.skin, c.stateLabel, c.family || ""].concat(c.tags || []).concat(c.stateFlags || []).concat(c.fx ? c.fx.flags : []).concat(c.motion ? c.motion.flags : []).join(" "); })).join(" ").toLowerCase();
  });
  var KNOWN_DIFF = "rcs-known-difference", OWNER_FLAG = "owner-flagged", PAGE_STATES = ["accepted", "known"];
  var state = {verdict: "", source: "", q: "", sort: "severity", regression: "", stateWord: "", family: "", stateFlag: "", refClass: "", fxFlag: "", motionFlag: "", diff: true};
  var FILTER_KEYS = ["verdict", "source", "regression", "stateWord", "family", "stateFlag", "refClass", "fxFlag", "motionFlag"];
  try { var saved = JSON.parse(localStorage.getItem("parity-view-2") || "null"); if (saved) Object.keys(state).forEach(function (k) { if (k in saved) state[k] = saved[k]; }); } catch (e) {}
  function save() { try { localStorage.setItem("parity-view-2", JSON.stringify(state)); } catch (e) {} }

  function el(tag, attrs, kids) {
    var n = document.createElement(tag);
    if (attrs) Object.keys(attrs).forEach(function (k) {
      var v = attrs[k];
      if (v === null || v === undefined || v === false) return;
      if (k === "text") n.textContent = v;
      else if (k === "cls") n.className = v;
      else if (k === "on") Object.keys(v).forEach(function (ev) { n.addEventListener(ev, v[ev]); });
      else n.setAttribute(k, v === true ? "" : v);
    });
    (kids || []).forEach(function (c) { if (c !== null && c !== undefined) n.appendChild(typeof c === "string" ? document.createTextNode(c) : c); });
    return n;
  }
  function fmt(v, d) { if (v === null || v === undefined) return "-"; if (typeof v === "number") return d === undefined ? (Number.isInteger(v) ? String(v) : v.toFixed(4)) : v.toFixed(d); return String(v); }
  function vchip(v, title) { return el("span", {cls: "vc " + v, text: v, title: title || null}); }

  var SELECTS = {}, knownBtn = null, ownerBtn = null;
  // ---- header: counters + filters ----
  function buildTop() {
    var top = document.getElementById("top"), cc = D.counts.cases;
    var counters = el("div", {cls: "counters", title: "part cases (one per skin) by verdict"});
    ["fail", "warn", "error", "pass"].forEach(function (v) { counters.appendChild(el("span", {cls: "vc " + v, text: v + " " + cc[v]})); });
    var ctl = D.counts.controls, page = D.counts.page;
    if (page.accepted.cases) counters.appendChild(el("span", {cls: "vc accepted", text: "accepted " + page.accepted.cases, title: "failing cases with a known cause that is not the ghost's (harness/partparity/accepted.toml), not among the fails"}));
    if (page.known.cases) counters.appendChild(el("span", {cls: "vc known", text: "known " + page.known.cases, title: "failing cases whose difference the owner ruled on by name, not among the fails"}));
    if (D.counts.ownerFlagged) counters.appendChild(el("span", {cls: "chip owner", text: "owner-flagged " + D.counts.ownerFlagged, title: "cases the owner wants kept in sight, whatever their verdict"}));
    if (D.counts.reference.cases) counters.appendChild(el("span", {cls: "vc reference", text: "reference " + D.counts.reference.cases, title: "Waterfall effect cases: shown with the verdict they would have had, never judged"}));
    if (ctl.ok + ctl.bad) counters.appendChild(el("span", {cls: "chip", text: "controls " + ctl.ok + "/" + (ctl.ok + ctl.bad) + " ok" + (D.counts.controlsNa ? ", " + D.counts.controlsNa + " n/a" : ""), style: ctl.bad ? "border-color: var(--fail); color: var(--fail); font-weight: 700" : null}));
    top.appendChild(counters);
    function select(key, label, values, extra) {
      var s = el("select", {"aria-label": label, on: {change: function () { state[key] = s.value; save(); applyFilters(); }}},
        [el("option", {value: "", text: "all"})].concat(extra || []).concat(values.map(function (v) { return el("option", {value: v[0], text: v[0] + " (" + v[1] + ")"}); })));
      s.value = state[key] || ""; if (s.value !== (state[key] || "")) state[key] = "";
      top.appendChild(el("label", null, [label, s]));
      SELECTS[key] = s;
    }
    select("verdict", "Verdict", D.facets.verdict, [el("option", {value: "flagged", text: "flagged (fail, warn, error)"})]);
    select("source", "Source", D.facets.source);
    if (D.facets.state.length) select("stateWord", "State", D.facets.state);
    if (D.facets.family.length) select("family", "Family", D.facets.family);
    if (D.facets.stateFlag.length) select("stateFlag", "State flags", D.facets.stateFlag); else state.stateFlag = "";
    if (D.facets.reference.length) select("refClass", "Reference", D.facets.reference); else state.refClass = "";
    if (D.facets.fxFlag.length) select("fxFlag", "FX flags", D.facets.fxFlag); else state.fxFlag = "";
    if ((D.facets.motionFlag || []).length) select("motionFlag", "Motion flags", D.facets.motionFlag); else state.motionFlag = "";
    if (D.facets.fxFlag.some(function (x) { return x[0] === OWNER_FLAG; })) {
      ownerBtn = el("button", {type: "button", text: "owner-flagged", title: "list every case the owner flagged", on: {click: function () {
        state.fxFlag = state.fxFlag === OWNER_FLAG ? "" : OWNER_FLAG; SELECTS.fxFlag.value = state.fxFlag; save(); applyFilters(); }}});
      top.appendChild(ownerBtn);
    }
    if (D.facets.fxFlag.some(function (x) { return x[0] === KNOWN_DIFF; })) {
      knownBtn = el("button", {type: "button", text: "known difference", title: "list every RCS case that carries " + KNOWN_DIFF, on: {click: function () {
        state.fxFlag = state.fxFlag === KNOWN_DIFF ? "" : KNOWN_DIFF; SELECTS.fxFlag.value = state.fxFlag; save(); applyFilters(); }}});
      top.appendChild(knownBtn);
    }
    if (D.cases.some(function (c) { return (c.fx && c.fx.strip) || c.motion; })) {
      // Every strip runs off one class on <body>: the two rows of a pair, inserted together,
      // take one start time and pause and resume in the same style change (lock step). The
      // motion clocks follow the same button (each case also has its own Play / Pause).
      var still = window.matchMedia ? window.matchMedia("(prefers-reduced-motion: reduce)") : null;
      var play = el("button", {type: "button", id: "stripbtn", on: {click: function () { setPlay(!document.body.classList.contains("stripsplay")); }}});
      var setPlay = function (on) { document.body.classList.toggle("stripsplay", on); play.textContent = on ? "Pause strips" : "Play strips"; play.setAttribute("aria-pressed", on ? "true" : "false");
        MOTION_PLAY = on; Object.keys(MOTION).forEach(function (id) { motionPlay(MOTION[id], on && MOTION[id].c.motion.frames.length > 1); }); };
      setPlay(!(still && still.matches));
      if (still && still.addEventListener) still.addEventListener("change", function () { if (still.matches) setPlay(false); });
      top.appendChild(play);
    }
    if (D.regression) select("regression", "Baseline", D.facets.regression);
    var timer = null;
    var q = el("input", {type: "search", placeholder: "search  ( / )", value: state.q, "aria-label": "Search parts", id: "q",
      on: {input: function () { clearTimeout(timer); timer = setTimeout(function () { state.q = q.value; save(); applyFilters(); }, 150); }}});
    top.appendChild(q);
    var sort = el("select", {"aria-label": "Sort", on: {change: function () { state.sort = sort.value; save(); order(); applyFilters(); }}},
      [el("option", {value: "severity", text: "flagged first"}), el("option", {value: "name", text: "name"})]);
    sort.value = state.sort;
    top.appendChild(el("label", null, ["Sort", sort]));
    var diff = el("input", {type: "checkbox", checked: state.diff, on: {change: function () { state.diff = diff.checked; save(); document.body.classList.toggle("nodiff", !state.diff); }}});
    top.appendChild(el("label", null, [diff, "difference tile"]));
    top.appendChild(el("span", {cls: "shown", id: "shown", "aria-live": "polite"}));
    document.body.classList.toggle("nodiff", !state.diff);
  }

  function counted(o) { return Object.keys(o || {}).map(function (k) { return k + " " + o[k]; }).join(", "); }
  // ---- sweeps (collapsed) ----
  function buildSweeps() {
    var body = document.getElementById("sweepbody"), bad = false, parts = [], perProfile = {};
    D.sweeps.forEach(function (h) { perProfile[h.profile] = (perProfile[h.profile] || 0) + 1; });
    D.sweeps.forEach(function (h) {
      var name = h.profile + (perProfile[h.profile] > 1 ? " / " + h.sweep : "");
      var kv = el("div", {cls: "kv"});
      function row(k, v, cls, title) { kv.appendChild(el("div", {text: k})); kv.appendChild(el("div", {cls: cls || null, title: title || null, text: v})); }
      var compOk = h.completeness ? h.completeness.ok : false;
      var hostDamaged = h.progress && h.progress.hostDamaged === true;
      var pressBad = h.statePress && !h.statePress.ok;
      if (!compOk || h.manifestError || hostDamaged || pressBad || (h.controls && !h.controls.ok) || h.instrumentProblems.length || h.duplicates.length) bad = true;
      row("profile", h.profile + (h.profileNote ? " (" + h.profileNote + ")" : "") + (perProfile[h.profile] > 1 ? " - merged with " + (perProfile[h.profile] - 1) + " other sweep(s) of this profile" : ""));
      row("label / dir", fmt(h.label) + " - " + h.dir);
      if (h.manifestError) row("manifest", h.manifestError, "bad-text");
      row("DLL", h.dllHash ? h.dllHash.slice(0, 16) + "..." : "-", null, h.dllHash);
      row("mods", h.gameDataMods.join(", ") || "-");
      row("tile / views", fmt(h.tile) + " px, " + h.views.join(", "));
      row("settings", Object.keys(h.settings).map(function (k) { return k + "=" + h.settings[k]; }).join("  "));
      if (hostDamaged) row("host", "DAMAGED (" + fmt(h.progress.hostDamage) + ")" + (h.progress.hostDamageDetail ? ": " + h.progress.hostDamageDetail : "") + " - the sweep stopped; the cases after it were not run", "bad-text");
      if (h.completeness) row("completeness", (compOk ? "complete" : "INCOMPLETE") + ": " + h.completeness.complete + "/" + h.completeness.planned + " sidecars, setup faults " + h.completeness.setupFaults + ", crashed " + h.crashed.length + (h.completeness.problems.length ? " - " + h.completeness.problems.join("; ") : ""), compOk ? null : "bad-text");
      row("exclusions", h.exclusions.map(function (e) { return e.part + " (" + e.reason + ")"; }).join(", ") || "none");
      if (h.controls) row("control set", (h.controlSet || "-") + ", " + h.controls.expected + " control(s)" + (h.controls.ok ? ", ok" : " - " + h.controls.problems.join("; ")), h.controls.ok ? null : "bad-text");
      if (h.statePress) row("state press", (h.statePress.ok ? "ok" : "BAD") + ": " + Object.keys(h.statePress.families).map(function (f) { var x = h.statePress.families[f]; return f + " " + x.pressFailed + "/" + x.cases + " failed"; }).join(", ") + (h.statePress.problems.length ? " - " + h.statePress.problems.join("; ") : ""), h.statePress.ok ? null : "bad-text");
      if (h.stateCases) row("state flags", h.stateCases + " state case(s); " + (Object.keys(h.stateFlagCounts || {}).map(function (k) { return k + " " + h.stateFlagCounts[k]; }).join(", ") || "no state flag"));
      if (h.fx) row("effects", h.fx.cases + " FX case(s): " + counted(h.fx.families) + (h.fx.reference ? "; " + h.fx.reference + " reference (would be " + counted(h.fx.referenceWouldBe) + ")" : "; none reference") + "; flags: " + (counted(h.fx.flags) || "none"));
      if (h.motion) row("motion", h.motion.cases + " motion case(s): " + Object.keys(h.motion.families).map(function (f) { return f + " (" + counted(h.motion.families[f]) + ")"; }).join(", ") + "; flags: " + (counted(h.motion.flags) || "none"));
      if (h.instrumentProblems.length) row("writer checks", h.instrumentProblems.slice(0, 5).join("; ") + (h.instrumentProblems.length > 5 ? " (+" + (h.instrumentProblems.length - 5) + " more)" : ""), "bad-text");
      if (h.verdictsFile) row("verifier row", fmt(h.verdictsFile.status) + (h.verdictsFile.invalidSubkind ? " (" + h.verdictsFile.invalidSubkind + ")" : "") + ", recompute " + h.verdictsFile.recomputed + " case(s), " + h.verdictsFile.recomputeMismatches + " mismatch(es)", h.verdictsFile.recomputeMismatches ? "bad-text" : null);
      if (h.duplicates.length) row("duplicates", h.duplicates.length + " case id(s) already loaded from another sweep: " + h.duplicates.slice(0, 5).join(", "), "bad-text");
      body.appendChild(el("div", null, [el("h2", {text: name}), kv]));
      parts.push(name + " (" + (compOk ? "complete" : "INCOMPLETE") + ", " + h.cases + " cases" + (h.duplicates.length ? ", " + h.duplicates.length + " DUPLICATE id(s)" : "") + ")");
    });
    if (D.regression) body.appendChild(el("p", {cls: "note", text: "Baseline " + D.regression.dirs.join(", ") + ": moved " + D.regression.counts.moved + ", new " + D.regression.counts["new"] + ", same " + D.regression.counts.same + ", gone " + D.regression.gone.length + (D.regression.gone.length ? " (" + D.regression.gone.slice(0, 20).join(", ") + ")" : "")}));
    body.appendChild(el("p", {cls: "note", text: "Views are fixed in the part's frame: side-a from -Z, side-b from +X, top from +Y, bottom from -Y; the +Z and -X faces are only seen with views=all, and a rotationally symmetric part cannot prove its yaw. Verdict lines: shape blob > " + D.thresholds.shapeBlobFailPx + " px or " + D.thresholds.shapeBlobFailPct + "% of the box, colour blob > " + D.thresholds.colorBlobFailPx + " px, warn at " + D.thresholds.warnFraction + " of those; a rendered mesh missing or extra on the ghost, or a skin mismatch, fails the case. Generated " + (D.generatedUtc || "?") + "."}));
    var T = D.fxThresholds;
    if (T) body.appendChild(el("p", {cls: "note", text: "Effect lines (starting guesses, P8): fail when a layer one side lacks, origin off by more than " + T.originFailMinPx + " px and " + T.originFailLengthFraction + " of the real length, lateral " + T.lateralFailMinPx + " px and " + T.lateralFailLengthFraction + ", length +-" + T.lengthFailFraction + ", width +-" + T.widthFailFraction + ", direction " + T.directionFailDeg + " deg, cross-section area outside " + T.crossSectionAreaFailMin + " to " + T.crossSectionAreaFailMax + ", colour " + T.chromaFail + " chroma or " + T.hueL1Fail + " hue; brightness and IoU only warn. An rcs case does not judge length, width and brightness. An effect that did not converge is capped at warn."}));
    var MT = D.motionThresholds;
    if (MT) body.appendChild(el("p", {cls: "note", text: "Motion lines (H.3): lag fail past the larger of " + MT.lagFailMinS + " s and " + MT.lagFailRealFraction + " of the real t10-t90, duration ratio outside " + MT.durationRatioFail.join(" to ") + " (warn outside " + MT.durationRatioWarn.join(" to ") + "), curve shape past " + MT.curveShapeFail + ", a servo angle past the larger of " + MT.servoAngleFailMinDeg + " deg and " + MT.servoAngleFailSweepFraction + " of its sweep; warn at " + MT.warnFraction + " of a line. A motion case needs " + MT.minFrames + " frames and its real side reaching " + MT.realReachedProgress + "."}));
    document.getElementById("sweepsum").textContent = "Sweeps: " + parts.join("; ");
    var box = document.getElementById("sweeps");
    if (bad) { box.classList.add("bad"); box.open = true; }
  }

  // ---- tiles: CSS crops of the atlas, image set only near the viewport ----
  function cropStyle(c, row, col) {
    return cropAt(c.atlasRows.length, c.atlasCols.length, row, col);
  }
  function cropAt(nRows, nCols, row, col) {
    var cols = Math.max(1, nCols), rows = Math.max(1, nRows);
    return "background-size:" + (cols * 100) + "% " + (rows * 100) + "%;background-position:" +
      (cols > 1 ? col / (cols - 1) * 100 : 0) + "% " + (rows > 1 ? row / (rows - 1) * 100 : 0) + "%";
  }
  function layerEl(c, row, col, cls) { return el("div", {cls: "layer" + (cls ? " " + cls : ""), style: cropStyle(c, row, col), "data-src": c.atlas}); }
  function rowsOf(c) { var r = c.atlasRows.indexOf("real"), g = c.atlasRows.indexOf("ghost"); return [r < 0 ? 0 : r, g < 0 ? 1 : g]; }
  function figure(kind, tileEl, full, short) {
    return el("figure", {cls: kind}, [el("figcaption", {cls: kind, title: full}, [el("span", {cls: "full", text: full}), el("span", {cls: "short", text: short})]), tileEl]);
  }
  function pairFigures(c, v, s) {
    var col = c.atlasCols.indexOf(v.view), rr = rowsOf(c);
    if (!c.atlas || col < 0) return [el("div", {cls: "nopic", text: c.atlas ? "view not in the atlas" : "no atlas image"})];
    function t(kids, label) { var n = el("div", {cls: "tile", role: "img", "aria-label": label, "data-case": c.id, "data-view": v.view}, kids); if (s) { n.style.width = s + "px"; n.style.height = s + "px"; } return n; }
    var real = t([layerEl(c, rr[0], col)], "real " + v.view);
    var ghost = t([layerEl(c, rr[1], col)], "ghost " + v.view);
    var diff = t([layerEl(c, rr[0], col), layerEl(c, rr[1], col, "blend")], "difference " + v.view); diff.classList.add("diff");
    return [figure("real", real, "REAL part (stock KSP)", "REAL"),
            figure("ghost", ghost, "GHOST (Parsek reconstruction)", "GHOST"),
            figure("diff", diff, "DIFFERENCE (black = same)", "DIFF")];
  }
  function viewMeta(v) {
    var blob = Math.max(v.realOnlyBlobPx || 0, v.ghostOnlyBlobPx || 0);
    return el("div", {cls: "vmeta"}, [vchip(v.verdict, v.reasons.join("\n") || null), el("div", {text: "shape blob " + blob + " px, colour blob " + fmt(v.colorBlobPx) + " px, IoU " + fmt(v.iou)}),
      v.trigger ? el("div", {cls: "tr-" + v.verdict, text: v.trigger}) : null]);
  }
  // A state case's view row (design D.7): STOWED | REAL | GHOST event | GHOST start | DIFF.
  // ``all`` (the 1:1 dialog) adds the start-route difference and, when the stowed column
  // is the paired case's real part, the case's own stowed ghost reference.
  function rowIdx(c, name, dflt) { var i = c.atlasRows.indexOf(name); return i < 0 ? dflt : i; }
  function mkTile(owner, layers, label, view, s) {
    var n = el("div", {cls: "tile", role: "img", "aria-label": label, "data-case": owner.id, "data-view": view}, layers);
    if (s) { n.style.width = s + "px"; n.style.height = s + "px"; }
    return n;
  }
  function stateFigures(c, v, s, all) {
    var col = c.atlasCols.indexOf(v.view);
    if (!c.atlas || col < 0) return [el("div", {cls: "nopic", text: c.atlas ? "view not in the atlas" : "no atlas image"})];
    var R = rowIdx(c, "real", 0), G = rowIdx(c, "ghost", 1), GS = rowIdx(c, "ghost-start", 2), GR = rowIdx(c, "ghost-stowed", 3);
    var loaded = c.atlasRows.indexOf("real-start") >= 0, RS = rowIdx(c, "real-start", R);
    var pair = c.stowedPair ? CASE[c.stowedPair] : null, pcol = pair && pair.atlas ? pair.atlasCols.indexOf(v.view) : -1;
    function one(owner, row, colIx, label) { return mkTile(c, [layerEl(owner, row, colIx)], label, v.view, s); }
    var ref = figure("ghost st ref", one(c, GR, col, "ghost stowed reference " + v.view), "GHOST stowed (reference, not judged)", "STOWED ref");
    var out = [];
    if (pair && pcol >= 0) out.push(figure("real st", one(pair, rowIdx(pair, "real", 0), pcol, "real stowed " + v.view), "REAL stowed (" + pair.caseId + ")", "STOWED"));
    else out.push(ref);
    out.push(figure("real st", one(c, R, col, "real " + c.stateLabel + " " + v.view), "REAL " + c.stateLabel, "REAL"));
    out.push(figure("ghost st", one(c, G, col, "ghost event route " + v.view), "GHOST event route", "GHOST ev"));
    if (loaded) out.push(figure("real st", one(c, RS, col, "real as a load leaves it " + v.view), "REAL as a load leaves it (the start route's real side)", "REAL st"));
    out.push(figure("ghost st", one(c, GS, col, "ghost start route " + v.view), "GHOST start route", "GHOST st"));
    var d = mkTile(c, [layerEl(c, R, col), layerEl(c, G, col, "blend")], "difference real vs event ghost " + v.view, v.view, s); d.classList.add("diff");
    out.push(figure("diff st", d, "DIFFERENCE real vs event ghost", "DIFF ev"));
    if (all) {
      var d2 = mkTile(c, [layerEl(c, RS, col), layerEl(c, GS, col, "blend")], "difference real vs start ghost " + v.view, v.view, s); d2.classList.add("diff");
      out.push(figure("diff st", d2, "DIFFERENCE real vs start ghost", "DIFF st"));
      if (pair && pcol >= 0) out.push(ref);
    }
    return out;
  }
  function routeMeta(name, m) {
    var blob = Math.max(m.realOnlyBlobPx || 0, m.ghostOnlyBlobPx || 0);
    return el("div", null, [el("span", {cls: "note", text: name + " "}), vchip(m.verdict, m.reasons.join("\n") || null),
      el("div", {text: "shape blob " + blob + " px, colour blob " + fmt(m.colorBlobPx) + " px, IoU " + fmt(m.iou)}),
      m.trigger ? el("div", {cls: "tr-" + m.verdict, text: m.trigger}) : null]);
  }
  function stateViewMeta(v) {
    var r = v.stowedRef, kids = [routeMeta("event route", v), v.start ? routeMeta("start route", v.start) : el("div", {cls: "note", text: "start route: not measured"})];
    if (r) kids.push(el("div", {cls: "note", text: "real vs stowed ghost: shape blob " + Math.max(r.realOnlyBlobPx || 0, r.ghostOnlyBlobPx || 0) + " px (reference, not judged)"}));
    return el("div", {cls: "vmeta"}, kids);
  }
  function routeChips(c) {
    if (!c.routes) return [];
    return ["event", "start"].filter(function (r) { return c.routes[r]; }).map(function (r) {
      var x = c.routes[r];
      return el("span", {cls: "chip", title: (x.reasons || []).join("\n") || null}, [r + " route ", el("span", {cls: "vc " + x.verdict, text: x.verdict})]);
    });
  }
  // ---- effects (design E.7) ----
  function fxLayer(fx, rowName, view, cls) {
    var r = fx.atlasRows.indexOf(rowName), k = fx.atlasCols.indexOf(view);
    if (r < 0 || k < 0) return null;
    return el("div", {cls: "layer" + (cls ? " " + cls : ""), style: cropAt(fx.atlasRows.length, fx.atlasCols.length, r, k), "data-src": fx.atlas});
  }
  function fxTile(c, layers, label, view, layer, s, diff) {
    var n = el("div", {cls: "tile fx-" + layer + (diff ? " diff" : ""), role: "img", "aria-label": label, "data-case": c.id, "data-view": view, "data-layer": layer}, layers);
    if (s) { n.style.width = s + "px"; n.style.height = s + "px"; }
    return n;
  }
  function fxEntry(c, route, view, layer) { return c.fx.entries.filter(function (e) { return e.route === route && e.view === view && e.layer === layer; })[0] || null; }
  // rows: [[figure class, atlas row, full caption, short caption], ...]
  function fxFigures(c, view, layer, rows, s) {
    if (!c.fx.atlas) return [el("div", {cls: "nopic", text: c.fx.atlasFile ? "FX atlas " + c.fx.atlasFile + " not found" : "no FX atlas"})];
    return rows.map(function (r) {
      var first = fxLayer(c.fx, r[1] + "-" + layer, view), over = r[4] ? fxLayer(c.fx, r[4] + "-" + layer, view, "blend") : null;
      if (!first || (r[4] && !over)) return figure(r[0] + " fxs", el("div", {cls: "nopic", text: "row not in the atlas"}), r[2], r[3]);
      return figure(r[0] + " fxs", fxTile(c, over ? [first, over] : [first], r[2] + " " + layer + " " + view, view, layer, s, !!over), r[2], r[3]);
    });
  }
  var FX_PART_ROWS = [["real", "real", "REAL part (stock KSP)", "REAL"], ["ghost", "ghost", "GHOST event route", "GHOST ev"], ["ghost", "ghost-start", "GHOST start route", "GHOST st"], ["diff", "real", "DIFFERENCE real vs event ghost", "DIFF ev", "ghost"]];
  var FX_ZOOM_ROW = ["diff", "real", "DIFFERENCE real vs start ghost", "DIFF st", "ghost-start"];
  var FX_CTL_ROWS = [["real", "real", "REAL row (the intact side)", "REAL"], ["ghost", "ghost", "GHOST row (the altered side)", "GHOST"], ["diff", "real", "DIFFERENCE (black = same)", "DIFF", "ghost"]];
  var FX_ALL_ROWS = [["real", "real", "REAL part (stock KSP)", "REAL"], ["ghost", "ghost-all", "GHOST all nozzles (not judged)", "GHOST all"]];
  function fxRows(c, zoom) { return c.kind === "control" ? FX_CTL_ROWS : (zoom ? FX_PART_ROWS.concat([FX_ZOOM_ROW]) : FX_PART_ROWS); }
  function ratioText(x) { return Object.keys(x).filter(function (k) { return x[k] !== null && x[k] !== undefined; }).map(function (k) { return k + " " + fmt(x[k], 2); }).join(", ") || "length, width and brightness not measured"; }
  function ratios(x) { return ratioText({length: x.lengthRatio, width: x.widthRatio, brightness: x.brightnessRatio}); }
  function fxVerdict(e) { return e.reference ? el("span", {cls: "vc reference", text: "would be " + e.verdict, title: e.unjudged ? "orbit smoke both sides draw: measured, not judged" : "reference only, not judged"}) : vchip(e.verdict, e.reasons.map(function (r) { return r.level + " " + r.reason + (r.capped ? " (a fail, capped: did not converge)" : ""); }).join("\n") || ({skipped: "both cores are weak: only presence was judged", empty: "neither side draws anything here"}[e.verdict] || null)); }
  function fxLine(c, name, e) {
    if (!e) return el("div", {cls: "note", text: name + ": not measured"});
    var x = e.compare, rcs = c.fx.family === "rcs";
    var kids = [el("span", {cls: "note", text: name + " "})];
    if (c.kind === "control") kids.push(el("span", {cls: "chip", text: e.failing.length ? "fails " + e.failing.join(", ") : "passes every FX measure"}));
    else kids.push(fxVerdict(e));
    kids.push(el("div", {text: "core " + fmt(e.real.corePx) + " / " + fmt(e.ghost.corePx) + " px" + (rcs ? "" : ", " + ratios(x)) + (x.directionDeg === null ? "" : ", direction " + fmt(x.directionDeg, 1) + " deg") + (x.crossSectionAreaRatio === null ? "" : ", section " + fmt(x.crossSectionAreaRatio, 2)) + ", IoU " + fmt(x.coreIou, 2)}));
    if (rcs) kids.push(el("div", {cls: "note", text: ratios(x) + " (reported only)"}));
    if (c.kind !== "control" && e.trigger) kids.push(el("div", {cls: e.reference ? "note" : "tr-" + e.verdict, text: e.trigger}));
    return el("div", null, kids);
  }
  function fxViews(c) { var seen = []; c.fx.entries.forEach(function (e) { if (seen.indexOf(e.view) < 0) seen.push(e.view); }); return seen; }
  function fxLayers(c) { var seen = []; c.fx.entries.forEach(function (e) { if (seen.indexOf(e.layer) < 0) seen.push(e.layer); }); return seen; }
  function filmTile(c, rowName, label, s) {
    var fx = c.fx, K = fx.stripFrames, R = fx.stripRows.length, r = fx.stripRows.indexOf(rowName);
    var l = el("div", {cls: "layer film", "data-src": fx.strip, style: "background-size:" + (K * 100) + "% " + (R * 100) + "%;background-position:0% " + (R > 1 ? r / (R - 1) * 100 : 0) + "%;--k:" + K + ";--sxe:" + (K > 1 ? K / (K - 1) * 100 : 0) + "%"});
    var n = el("div", {cls: "tile film", role: "img", "aria-label": label, "data-case": c.id, "data-view": "strip"}, [l]);
    if (s) { n.style.width = s + "px"; n.style.height = s + "px"; }
    return n;
  }
  function stripFigures(c, s) {
    return [figure("real strip", filmTile(c, "real", "real strip", s), "REAL part (stock KSP)", "REAL"), figure("ghost strip", filmTile(c, "ghost", "ghost event route strip", s), "GHOST event route", "GHOST ev")];
  }
  function stripRow(c) {
    var fx = c.fx;
    if (!fx.stripFile) return null;
    if (!fx.strip || !fx.stripFrames) return el("div", {cls: "note", text: fx.strip ? "Strip " + fx.stripFile + " names no frame count." : "Strip " + fx.stripFile + " not found."});
    return el("div", {cls: "vrow"}, [el("div", {cls: "vname", text: "strip"})].concat(stripFigures(c)).concat([el("div", {cls: "vmeta"}, [el("div", {cls: "note", text: fx.stripFrames + " frames of fx-side-a, both rows in lock step. Not measured; the rows below are."})])]));
  }
  // The RCS known difference (owner ruling R4): for information, never coloured as a verdict.
  function knownBlock(c) {
    var x = c.fx.rcs;
    if (!x || c.kind === "control") return null;
    var cap = x.noGap ? "no difference on this part: every nozzle fired (" + fmt(x.fired) + " of " + fmt(x.total) + ") at the recorded power" : !x.flag ? "the nozzles that fired were not recorded, so the difference is not known" : "known difference (owner ruling 2026-11-22): the ghost fires all " + fmt(x.total) + " nozzles at the module's mean power " + fmt(x.recordedPower, 3) + "; stock fired " + fmt(x.fired);
    var box = el("div", {cls: "knownbox"}, [el("div", {cls: "shead"}, [x.flag ? el("span", {cls: "chip known", text: KNOWN_DIFF, title: x.flag}) : null, el("span", {cls: "cap", text: cap})])]);
    var empty = [];
    fxLayers(c).forEach(function (layer) { fxViews(c).forEach(function (view) {
      var a = fxEntry(c, "all", view, layer);
      if (!a) return;
      if (a.empty) { empty.push(layer + " " + view); return; }
      var judged = x.reportedOnly.filter(function (r) { return r.view === view && r.layer === layer; });
      var meta = [el("div", {text: "all nozzles: core " + fmt(a.real.corePx) + " / " + fmt(a.ghost.corePx) + " px, " + ratios(a.compare)})].concat(judged.map(function (r) {
        return el("div", {text: "judged row (" + r.route + "), reported only: " + ratioText({length: r.length, width: r.width, brightness: r.brightness})}); }));
      meta.push(el("div", {text: "rcsPowerRatio " + fmt(x.powerRatio, 3)}));
      box.appendChild(el("div", {cls: "vrow"}, [el("div", {cls: "vname", text: view + " " + layer})].concat(fxFigures(c, view, layer, FX_ALL_ROWS)).concat([el("div", {cls: "vmeta"}, meta)])));
    }); });
    if (empty.length) box.appendChild(el("div", {cls: "note", text: "Nothing drawn: " + empty.join(", ") + "."}));
    return box;
  }
  function fxSection(c) {
    var fx = c.fx;
    if (!fx || (!fx.entries.length && !fx.stripFile && !fx.plate)) return null;
    var head = [el("span", {cls: "skname", text: "Effects"}), el("span", {cls: "chip", text: fx.family})];
    if (c.kind !== "control" && fx.routes.event) head.push(c.verdict === "reference" ? el("span", {cls: "vc reference", text: "would be " + fx.verdict}) : vchip(fx.verdict));
    if (c.kind !== "control" && fx.trigger) head.push(el("span", {cls: "trig " + (c.verdict === "reference" ? "note" : "tr-" + fx.verdict), text: fx.trigger}));
    if (fx.plate) head.push(el("span", {cls: "note", text: "plate lit " + fmt(fx.plate.litPct === null || fx.plate.litPct === undefined ? null : fx.plate.litPct * 100, 1) + "% of its area, " + fmt(fx.plate.lightType) + " light"}));
    var box = el("div", {cls: "fxbox"}, [el("div", {cls: "shead"}, head), stripRow(c)]);
    var empty = [];
    fxLayers(c).forEach(function (layer) { fxViews(c).forEach(function (view) {
      var ev = fxEntry(c, "event", view, layer), st = fxEntry(c, "start", view, layer);
      if (!ev && !st) return;
      if ((!ev || (ev.empty && ev.verdict === "empty")) && (!st || (st.empty && st.verdict === "empty"))) { empty.push(layer + " " + view); return; }
      var meta = [fxLine(c, c.kind === "control" ? "real vs ghost" : "event route", ev)];
      if (c.kind !== "control") meta.push(fxLine(c, "start route", st));
      box.appendChild(el("div", {cls: "vrow"}, [el("div", {cls: "vname", text: view + " " + layer})].concat(fxFigures(c, view, layer, fxRows(c))).concat([el("div", {cls: "vmeta"}, meta)])));
    }); });
    if (empty.length) box.appendChild(el("div", {cls: "note", text: "Nothing drawn on any side: " + empty.join(", ") + "."}));
    var known = knownBlock(c);
    if (known) box.appendChild(known);
    return box;
  }
  function fxChips(c) {
    var fx = c.fx;
    if (!fx) return [];
    var out = [];
    if (c.verdict === "reference") out.push(el("span", {cls: "chip", text: "would be " + fx.wouldBe}));
    ["event", "start"].forEach(function (r) { if (fx.routes[r]) out.push(el("span", {cls: "chip"}, ["effects " + r + " ", el("span", {cls: "vc " + (c.verdict === "reference" ? "reference" : fx.routes[r]), text: fx.routes[r]})])); });
    return out.concat(fx.flags.map(function (f) { return el("span", {cls: f.indexOf(OWNER_FLAG) === 0 ? "chip owner" : f.indexOf(KNOWN_DIFF) === 0 ? "chip known" : "chip", text: f}); }));
  }
  function plainTable(head, rows) {
    return el("div", {cls: "tablewrap"}, [el("table", null, [el("thead", null, [el("tr", null, head.map(function (h) { return el("th", {text: h}); }))]),
      el("tbody", null, rows.map(function (r) { return el("tr", null, r.map(function (x, i) { return el(i ? "td" : "th", {cls: i ? "num" : null, text: x}); })); }))])]);
  }
  function cell(v) { return Array.isArray(v) ? v.map(function (x) { return fmt(x, 3); }).join(" ") : fmt(v, typeof v === "number" && !Number.isInteger(v) ? 3 : undefined); }
  var FX_SIDE_KEYS = ["corePx", "envelopePx", "saturatedPx", "originPx", "lengthPx", "widthPx", "luminance", "meanColor", "chromaticity", "coreCentroid"];
  var FX_CMP_KEYS = ["originDeltaPx", "lateralOffsetPx", "lengthRatio", "widthRatio", "directionDeg", "crossSectionAreaRatio", "crossSectionOffset", "chromaDistance", "hueL1", "brightnessRatio", "coreIou"];
  function fillFx(d, c) {
    var fx = c.fx;
    ["event", "start", "all"].forEach(function (route) { fxLayers(c).forEach(function (layer) {
      var list = fxViews(c).map(function (v) { return fxEntry(c, route, v, layer); }).filter(function (e) { return e && !e.empty; });
      if (!list.length) return;
      var head = [route + " " + layer + (route === "all" ? " (not judged)" : "")], rows = [];
      list.forEach(function (e) { head.push(e.view, "even half", "odd half"); });
      function add(label, pick) { rows.push([label].concat([].concat.apply([], list.map(function (e) { return [cell(pick(e)), cell(pick(e.even)), cell(pick(e.odd))]; })))); }
      FX_SIDE_KEYS.forEach(function (k) { ["real", "ghost"].forEach(function (side) { add(side + " " + k, function (x) { return x[side][k]; }); }); });
      FX_CMP_KEYS.forEach(function (k) { if (list.some(function (e) { return e.compare[k] !== null; })) add(k, function (x) { return x.compare[k]; }); });
      d.appendChild(plainTable(head, rows));
    }); });
    var P = fx.particles, sides = P ? Object.keys(P).filter(function (s) { return P[s]; }) : [];
    if (sides.some(function (s) { return P[s].count !== null && P[s].count !== undefined; })) {
      var keys = Object.keys(P[sides[0]]);
      d.appendChild(plainTable(["particles (report only)"].concat(keys), sides.map(function (s) { return [s].concat(keys.map(function (k) { return cell(P[s][k]); })); })));
    }
    var lines = [];
    Object.keys(fx.structure).forEach(function (k) {
      if (fx.structure[k] === null) lines.push([k, "", "not measured"]);
      else fx.structure[k].forEach(function (x) { lines.push([k, "x" + x[1], x[0]]); });
    });
    Object.keys(fx.inventory.diff).forEach(function (side) { ["realOnly", "ghostOnly"].forEach(function (k) {
      fx.inventory.diff[side][k].forEach(function (x) { lines.push(["inventory " + side + " " + k, "x" + x[1], x[0]]); });
    }); });
    d.appendChild(el("div", {cls: "note", text: "effect inventory: " + counted(fx.inventory.counts) + (lines.length ? "" : ", no difference")}));
    if (lines.length) d.appendChild(el("div", {cls: "tablewrap"}, [el("table", null, [el("thead", null, [el("tr", null, ["effect difference", "count", "detail"].map(function (h) { return el("th", {text: h}); }))]),
      el("tbody", null, lines.map(function (x) { return el("tr", null, x.map(function (y) { return el("td", {text: y}); })); }))])]));
  }
  function bySide(o, pick) { return Object.keys(o || {}).filter(function (k) { return o[k] !== null; }).map(function (k) { return k + " " + pick(o[k]); }).join(", "); }
  function fxProof(c, row) {
    var fx = c.fx;
    row("fx module", [fmt(fx.module) + "#" + fmt(fx.moduleIndex), fx.engineMode ? "mode " + fx.engineMode : "", fx.throttle === null ? "" : "throttle " + fmt(fx.throttle)].filter(Boolean).join(", "));
    if (fx.drive) row("drive", Object.keys(fx.drive).map(function (k) { return k + " " + cell(fx.drive[k]); }).join(", "));
    if (fx.hold) row("hold", Object.keys(fx.hold).map(function (k) { return k + " " + (k === "steps" ? fx.hold[k] : fmt(fx.hold[k], 6)); }).join(", "));
    if (fx.warmupS) row("warm-up s", bySide(fx.warmupS, function (v) { return fmt(v, 2); }));
    if (fx.plateau) row("plateau", bySide(fx.plateau, function (v) { return v.signal + (v.settled === true ? " settled" : " NOT settled") + " after " + fmt(v.waitS, 2) + " s"; }));
    row("samples", fmt(fx.samples) + (fx.clamped ? ", framing clamped" : "") + ", culling mask " + fmt(fx.cullingMask));
    row("effect renderers", bySide(fx.layers, function (v) { return "(" + counted(v) + ")"; }));
    if (fx.plate) row("plate", Object.keys(fx.plate).map(function (k) { return k + " " + cell(fx.plate[k]); }).join(", "));
    var x = fx.rcs;
    if (x) row("rcs", "fired " + JSON.stringify(x.firedNozzles) + " of " + fmt(x.total) + " (predicted " + JSON.stringify(x.predicted) + "), ghost nozzles hidden " + fmt(x.ghostHidden) + ", input " + cell(x.input) + ", mean power " + fmt(x.recordedPower, 3) + ", rcsPowerRatio " + fmt(x.powerRatio, 3));
    row("fx flags", fx.flags.join(", ")); if (fx.unsettled.length) row("not converged", fx.unsettled.join("; "));
    if (fx.refClass === "reference") row("reference", "Waterfall: not judged, would be " + fmt(fx.wouldBe));
  }
  function measureTable(title, list) {
    var keys = ["realPx", "ghostPx", "realOnlyTolPx", "ghostOnlyTolPx", "realOnlyBlobPx", "ghostOnlyBlobPx", "realOnlyBlobPct", "ghostOnlyBlobPct", "colorOverlapPx", "colorOverPx", "colorBlobPx", "colorP99", "colorBlockMax", "iou"];
    keys = keys.filter(function (k) { return list.some(function (x) { return x.m && x.m[k] !== undefined && x.m[k] !== null; }); });
    var head = el("tr", null, [el("th", {text: title})].concat(list.map(function (x) { return el("th", {text: x.view}); })));
    var body = el("tbody", null, keys.map(function (k) { return el("tr", null, [el("th", {text: k})].concat(list.map(function (x) { return el("td", {cls: "num", text: x.m ? fmt(x.m[k], k.indexOf("Pct") > 0 ? 3 : undefined) : "-"}); }))); }));
    return el("div", {cls: "tablewrap"}, [el("table", null, [el("thead", null, [head]), body])]);
  }
  function structureTable(label, s) {
    var rows = [];
    s = s || {};
    ["missingOnGhost", "extraOnGhost", "renderedDiffers", "meshDiffers", "transformDiffers", "materialDiffers"].forEach(function (k) {
      (s[k] || []).forEach(function (e) {
        var rest = Object.keys(e).filter(function (x) { return x !== "key"; }).map(function (x) { return x + "=" + (typeof e[x] === "object" ? JSON.stringify(e[x]) : e[x]); }).join("  ");
        rows.push(el("tr", null, [el("td", {cls: (k === "missingOnGhost" || k === "extraOnGhost") && e.rendered === true ? "hit" : null, text: k}), el("td", {text: e.key}), el("td", {text: rest})]));
      });
    });
    var out = [el("div", {cls: "note", text: label + ": renderers real " + fmt(s.realRenderers) + ", ghost " + fmt(s.ghostRenderers) + ", paired " + fmt(s.pairs) + (rows.length ? "" : ", no difference")})];
    if (rows.length) out.push(el("div", {cls: "tablewrap"}, [el("table", null, [el("thead", null, [el("tr", null, [el("th", {text: "kind"}), el("th", {text: "renderer"}), el("th", {text: "detail"})])]), el("tbody", null, rows)])]));
    return out;
  }
  function moreDetails(c) {
    var d = el("details", {cls: "more"}, [el("summary", {text: "details: measures, structure, skin proof, tags, model urls, log"})]);
    d.addEventListener("toggle", function () { if (d.open && !d._built) { d._built = true; fillMore(d, c); } });
    return d;
  }
  function fillMore(d, c) {
    if (c.views.length) {
      d.appendChild(measureTable(c.isState ? "event route" : "measure", c.views.map(function (v) { return {view: v.view, m: v}; })));
      if (c.isState) {
        d.appendChild(measureTable("start route", c.views.map(function (v) { return {view: v.view, m: v.start}; })));
        d.appendChild(measureTable("real vs stowed ghost", c.views.map(function (v) { return {view: v.view, m: v.stowedRef}; })));
      }
    }
    if (c.fx) fillFx(d, c);
    if (c.motion) fillMotion(d, c);
    structureTable(c.isState ? "structure, event route" : "structure", c.structure).forEach(function (n) { d.appendChild(n); });
    if (c.isState) structureTable("structure, start route", c.structureStart).forEach(function (n) { d.appendChild(n); });
    var p = c.skinProof || {}, marks = p.marks || {}, sk = ["module", "moduleId", "requested", "real", "snapshot", "ghost"];
    d.appendChild(el("div", {cls: "tablewrap"}, [el("table", null, [el("thead", null, [el("tr", null, [el("th", {text: "skin proof"})].concat(sk.map(function (k) { return el("th", {text: k}); })))]),
      el("tbody", null, [el("tr", null, [el("th", {text: "value"})].concat(sk.map(function (k) { return el("td", {cls: marks[k] ? "hit" : null, text: p[k] === null || p[k] === undefined ? "null" : (p[k] === "" ? "(empty)" : String(p[k]))}); })))])])]));
    var kv = el("div", {cls: "kv"});
    function row(k, v) { kv.appendChild(el("div", {text: k})); kv.appendChild(el("div", {text: v === null || v === undefined || v === "" ? "-" : String(v)})); }
    row("case id", c.caseId); row("setup", (c.setupStatus || "-") + (c.setupDetail ? " - " + c.setupDetail : ""));
    row("tags", (c.tags || []).join(", ")); row("flags", (c.flags || []).join(", "));
    row("part url", c.partUrl); row("model urls", (c.modelUrls || []).join(", "));
    row("modules", c.modules ? (Array.isArray(c.modules) ? c.modules.join(", ") : c.modules) : "not recorded in the sidecar");
    row("category / state / context", [c.category, c.state, c.context].map(function (x) { return x || "-"; }).join(" / "));
    row("ghost root offset m", fmt(c.ghostRootOffsetM));
    if (c.routes) ["event", "start"].forEach(function (r) { var x = c.routes[r]; if (x) row(r + " route", x.verdict + (x.worstView ? " (worst " + x.worstView + ")" : "") + (x.trigger ? ": " + x.trigger : "")); });
    if (c.isState) row("worst view", c.worstView);
    if (c.stateFlags && c.stateFlags.length) row("state flags", c.stateFlags.join(", "));
    var sp = c.stateProof;
    if (sp) row("state proof", [sp.family + "/" + sp.module + "#" + sp.moduleIndex, "action " + sp.action + " (" + sp.actionResult + ")", "reached " + sp.reached, "wait " + fmt(sp.waitS) + " s",
      "endpoint " + (sp.endpoint ? sp.endpoint.field + "=" + sp.endpoint.value : "-"), "events " + (Array.isArray(sp.events) ? sp.events.map(function (e) { return e.type + "@" + fmt(e.ut); }).join(" ") || "none" : "-"),
      "ghost event " + sp.ghostEvent, "ghost start " + sp.ghostStart, "first frame at target " + (sp.startFirstFrame ? sp.startFirstFrame.atTarget : "-")].join("; "));
    if (c.fx) fxProof(c, row);
    if (c.motion) motionProof(c, row);
    if (c.stowedCaseId) row("stowed case", c.stowedCaseId + (c.stowedPair ? "" : " (not loaded: the stowed column is this case's own stowed ghost)"));
    if (c.regression) row("baseline", c.regression.status + (c.regression.changes.length ? ": " + c.regression.changes.join(", ") : ""));
    if (!c.listed) row("manifest", "this sidecar is not listed in the manifest");
    d.appendChild(kv);
    if (c.log.length) d.appendChild(el("pre", {text: c.log.join("\n")}));
  }
  // ---- motion (design Appendix H.5) ----
  // One clock per case: it sets the frame index --f on the case's motion box (and on the 1:1
  // dialog's figures), and every motion crop's background-position reads that one variable, so
  // the rows cannot drift apart. Frames show for their REAL duration (delaysMs), not steps(K).
  var SVG_NS = "http://www.w3.org/2000/svg", MOTION = {}, MOTION_PLAY = true;
  function svgEl(tag, attrs, kids) {
    var n = document.createElementNS(SVG_NS, tag);
    Object.keys(attrs || {}).forEach(function (k) { if (attrs[k] !== null && attrs[k] !== undefined) n.setAttribute(k, String(attrs[k])); });
    (kids || []).forEach(function (c) { if (c) n.appendChild(c); });
    return n;
  }
  function motionLayer(m, rowName, cls) {
    var r = m.atlasRows.indexOf(rowName), cols = Math.max(1, m.atlasCols.length), rows = Math.max(1, m.atlasRows.length);
    if (r < 0) return null;
    return el("div", {cls: "layer mo" + (cls ? " " + cls : ""), "data-src": m.atlas, "data-row": rowName,
      style: "background-size:" + (cols * 100) + "% " + (rows * 100) + "%;background-position:calc(var(--f) * " + (cols > 1 ? 100 / (cols - 1) : 0) + "%) " + (rows > 1 ? r / (rows - 1) * 100 : 0) + "%"});
  }
  // [figure class, atlas row kind, full caption, short caption, row blended over the first]
  function motionRows(c) {
    var m = c.motion, ctl = c.kind === "control";
    var out = [["real", "real", ctl ? "REAL row (the intact side)" : "REAL part (stock KSP)", "REAL"], ["ghost", "ghost", ctl ? "GHOST row (the altered side), same time" : "GHOST same time", "GHOST"]];
    if (m.matched) out.push(["ghost", "ghost-matched", "GHOST same progress", "GHOST prog"]);
    out.push(["diff", "real", "DIFFERENCE real vs same-time ghost", "DIFF", "ghost"]);
    return out;
  }
  function motionFigures(c, view, s) {
    var m = c.motion;
    if (!m.atlas) return [el("div", {cls: "nopic", text: m.atlasFile ? "motion atlas " + m.atlasFile + " not found" : "no motion atlas"})];
    return motionRows(c).map(function (r) {
      var first = motionLayer(m, r[1] + ":" + view), over = r[4] ? motionLayer(m, r[4] + ":" + view, "blend") : null;
      if (!first || (r[4] && !over)) return figure(r[0] + " st", el("div", {cls: "nopic", text: "row not in the motion atlas"}), r[2], r[3]);
      var t = el("div", {cls: "tile mo" + (over ? " diff" : ""), role: "img", "aria-label": r[2] + " " + view, "data-case": c.id, "data-view": "motion:" + view}, over ? [first, over] : [first]);
      if (s) { t.style.width = s + "px"; t.style.height = s + "px"; }
      return figure(r[0] + " st", t, r[2], r[3]);
    });
  }
  function secs(v) { return v === null || v === undefined ? "-" : (v >= 0 ? "+" : "") + v.toFixed(3) + " s"; }
  function frameText(m, k) {
    var f = m.frames[k] || {};
    return "frame " + (k + 1) + " / " + m.frames.length + ": " + secs(f.realS) + " after the press (target " + secs(f.targetS) + "); progress real " + fmt(f.realProgress, 3) + ", ghost " + fmt(f.ghostProgress, 3) + " at the same time" +
      (m.matched ? ", the ghost's " + fmt(f.matchedProgress, 3) + " at " + secs(f.matchedS) : "") + ((f.flags || []).length ? " - " + f.flags.join(", ") : "");
  }
  function measureLine(name, x) {
    if (!x) return el("div", {cls: "note", text: name + ": not measured"});
    return el("div", null, [el("span", {cls: "note", text: name + " "}), vchip(x.verdict, (x.reasons || []).join("\n") || null),
      " shape blob " + Math.max(x.realOnlyBlobPx || 0, x.ghostOnlyBlobPx || 0) + " px, colour blob " + fmt(x.colorBlobPx) + " px, IoU " + fmt(x.iou, 3)]);
  }
  function fillFrameMeta(n, m, k, view) {
    var f = m.frames[k] || {}, v = (f.views || []).filter(function (x) { return x.view === view; })[0], ip = f.imgProgress || {};
    n.textContent = "";
    n.appendChild(measureLine("same time", v ? v.same : null));
    if (m.matched) n.appendChild(measureLine("same progress", v ? v.matched : null));
    n.appendChild(el("div", {cls: "note", text: "picture progress real " + fmt(ip["real:" + view], 3) + ", ghost " + fmt(ip["ghost:" + view], 3)}));
  }
  function motionShow(st, k) {
    var m = st.c.motion, n = m.frames.length;
    k = Math.max(0, Math.min(n - 1, k | 0)); st.k = k;
    st.roots.concat(st.zoom ? [st.zoom] : []).forEach(function (r) { r.style.setProperty("--f", String(k)); });
    st.scrub.value = String(k);
    st.label.textContent = frameText(m, k);
    if (st.fline) { var x = m.chart.frameX[k]; st.fline.setAttribute("x1", x); st.fline.setAttribute("x2", x); }
    st.metas.forEach(function (x) { fillFrameMeta(x[0], m, k, x[1]); });
  }
  function motionTick(st) {
    var m = st.c.motion, d = (m.delaysMs[st.k] || 100) / (st.slow ? m.slowSpeed : 1);
    st.timer = setTimeout(function () { st.timer = null; if (!st.playing) return; motionShow(st, (st.k + 1) % m.frames.length); motionTick(st); }, d);
  }
  function motionPlay(st, on) {
    if (st.timer !== null) clearTimeout(st.timer);
    st.timer = null; st.playing = on;
    st.btn.textContent = on ? "Pause" : "Play"; st.btn.setAttribute("aria-pressed", on ? "true" : "false");
    if (on && st.c.motion.frames.length > 1) motionTick(st);
  }
  function motionChart(m) {
    var C = m.chart, P = C.pad, kids = [], L = P[0], R = C.w - P[1];
    kids.push(svgEl("line", {"class": "ax", x1: L, y1: C.y0, x2: R, y2: C.y0}), svgEl("line", {"class": "ax", x1: L, y1: C.y1, x2: L, y2: C.y0}));
    ["t10", "t50", "t90"].forEach(function (lv) {
      kids.push(svgEl("line", {"class": "lv", x1: L, y1: C.levelY[lv], x2: R, y2: C.levelY[lv]}));
      kids.push(svgEl("text", {"class": "tk", x: L - 4, y: C.levelY[lv] + 3, "text-anchor": "end"}, [document.createTextNode(lv)]));
    });
    kids.push(svgEl("text", {"class": "tk", x: L - 4, y: C.y0 + 3, "text-anchor": "end"}, [document.createTextNode("0")]), svgEl("text", {"class": "tk", x: L - 4, y: C.y1 + 3, "text-anchor": "end"}, [document.createTextNode("1")]));
    C.ticks.forEach(function (t) { kids.push(svgEl("line", {"class": "ax", x1: t[0], y1: C.y0, x2: t[0], y2: C.y0 + 4}), svgEl("text", {"class": "tk", x: t[0], y: C.y0 + 15, "text-anchor": "middle"}, [document.createTextNode(t[1])])); });
    kids.push(svgEl("text", {"class": "tk", x: R, y: C.h - 1, "text-anchor": "end"}, [document.createTextNode("s since the press")]));
    kids.push(svgEl("line", {"class": "press", x1: C.press, y1: C.y1, x2: C.press, y2: C.y0}));
    C.events.forEach(function (x) { kids.push(svgEl("line", {"class": "ev", x1: x, y1: C.y0 - 8, x2: x, y2: C.y0 + 4})); });
    if (C.real) kids.push(svgEl("polyline", {"class": "pl real", points: C.real}));
    if (C.ghost) kids.push(svgEl("polyline", {"class": "pl ghost", points: C.ghost}));
    ["real", "ghost"].forEach(function (side) { ["t10", "t50", "t90"].forEach(function (lv) { var x = C.marks[side][lv]; if (x !== null && x !== undefined) kids.push(svgEl("circle", {"class": "mk " + side, "data-mark": side + ":" + lv, cx: x, cy: C.levelY[lv], r: 3})); }); });
    if (C.lag) kids.push(svgEl("line", {"class": "lag", x1: C.lag[0], y1: C.levelY.t50, x2: C.lag[1], y2: C.levelY.t50}));
    var fline = svgEl("line", {"class": "fline", x1: C.frameX[0], y1: C.y1, x2: C.frameX[0], y2: C.y0});
    kids.push(fline);
    var lag = m.timing ? m.timing.lagS : null;
    var svg = svgEl("svg", {"class": "mchart", viewBox: "0 0 " + C.w + " " + C.h, role: "img", "aria-label": "pose progress against the seconds since the press: real solid, ghost dashed" + (lag === null || lag === undefined ? "" : ", lag " + fmt(lag, 3) + " s")}, kids);
    return {svg: svg, fline: fline};
  }
  function motionChips(c) {
    var m = c.motion;
    if (!m) return [];
    var x = m.measures || {}, out = [];
    out.push(el("span", {cls: "chip", title: "t50 of the ghost minus t50 of the real; fail past " + fmt(x.lagLineS, 2) + " s", text: "lag " + (x.lagS === null || x.lagS === undefined ? "unmeasured" : fmt(x.lagS, 2) + " s")}));
    out.push(el("span", {cls: "chip", title: "ghost t10-t90 over the real's", text: "duration ratio " + (x.durationRatio === null || x.durationRatio === undefined ? "unmeasured" : fmt(x.durationRatio, 2))}));
    if (x.curveShapeDev !== null && x.curveShapeDev !== undefined) out.push(el("span", {cls: "chip", title: "the largest progress difference once the lag is taken out", text: "curve shape " + fmt(x.curveShapeDev, 2)}));
    if (x.angleMaxDevDeg !== null && x.angleMaxDevDeg !== undefined) out.push(el("span", {cls: "chip", title: "the servo's largest angle difference; fail past " + fmt(x.angleLineDeg, 1) + " deg", text: "angle " + fmt(x.angleMaxDevDeg, 1) + " deg"}));
    return out.concat(m.flags.map(function (f) { return el("span", {cls: "chip", text: f}); }));
  }
  function motionSection(c) {
    var m = c.motion;
    if (!m) return null;
    var st = {c: c, k: 0, playing: false, slow: false, timer: null, roots: [], metas: [], zoom: null, fline: null};
    MOTION[c.id] = st;
    var head = [el("span", {cls: "skname", text: "Motion"}), m.family ? el("span", {cls: "chip", text: m.family + (m.kind ? " " + m.kind : "")}) : null];
    if (c.kind !== "control") head.push(vchip(m.verdict, m.reasons.join("\n") || null));
    if (c.kind !== "control" && m.trigger) head.push(el("span", {cls: "trig tr-" + m.verdict, text: m.trigger}));
    if (c.strips && c.strips.animation) head.push(el("a", {href: c.strips.animation, text: "animation (" + c.strips.animationFormat + ", " + m.animationView + ")"}));
    st.btn = el("button", {type: "button", cls: "mplay", on: {click: function () { motionPlay(st, !st.playing); }}});
    var slow = el("button", {type: "button", cls: "mslow", text: m.slowSpeed + "x", "aria-pressed": "false", title: "play at " + m.slowSpeed + " of the real speed", on: {click: function () {
      st.slow = !st.slow; slow.setAttribute("aria-pressed", st.slow ? "true" : "false"); if (st.playing) motionPlay(st, true); }}});
    st.scrub = el("input", {type: "range", cls: "mscrub", min: 0, max: Math.max(0, m.frames.length - 1), step: 1, value: 0, "aria-label": "motion frame", on: {input: function () { motionPlay(st, false); motionShow(st, +st.scrub.value); }}});
    st.label = el("span", {cls: "mframe", "aria-live": "off"});
    var box = el("div", {cls: "mobox", "data-case": c.id}, [el("div", {cls: "shead"}, head),
      m.frames.length ? el("div", {cls: "mctl"}, [st.btn, slow, st.scrub, st.label]) : el("div", {cls: "note", text: "No motion frame in the sidecar."})]);
    st.roots.push(box);
    m.views.forEach(function (view) {
      var meta = el("div", {cls: "vmeta mmeta"});
      st.metas.push([meta, view]);
      box.appendChild(el("div", {cls: "vrow"}, [el("div", {cls: "vname", text: view})].concat(motionFigures(c, view)).concat([meta])));
    });
    if (m.frames.length) {
      var ch = motionChart(m);
      st.fline = ch.fline;
      box.appendChild(ch.svg);
      box.appendChild(el("div", {cls: "note", text: "Pose progress (0 = stowed, 1 = the end state) against the seconds since the press: REAL solid, GHOST dashed, dots at t10 / t50 / t90, the press as the vertical line at 0, the polled events as short ticks, the lag (red) between the two t50 dots, the dotted line the frame shown above."}));
      motionShow(st, 0);
    }
    motionPlay(st, MOTION_PLAY && m.frames.length > 1);
    return box;
  }
  function fillMotion(d, c) {
    var m = c.motion, head = ["frame", "target s", "real s", "real clock", "ghost clock", "real progress", "ghost progress", "matched s", "matched progress"];
    m.views.forEach(function (v) { head.push(v + " same time"); if (m.matched) head.push(v + " same progress"); });
    head.push("flags");
    function judged(x) { return x ? x.verdict + ", IoU " + fmt(x.iou, 3) + ", blob " + Math.max(x.realOnlyBlobPx || 0, x.ghostOnlyBlobPx || 0) : "-"; }
    d.appendChild(plainTable(head, m.frames.map(function (f) {
      var r = [String(f.k), fmt(f.targetS, 3), fmt(f.realS, 3), fmt(f.realClock, 3), fmt(f.ghostClock, 3), fmt(f.realProgress, 3), fmt(f.ghostProgress, 3), fmt(f.matchedS, 3), fmt(f.matchedProgress, 3)];
      m.views.forEach(function (v) { var x = (f.views || []).filter(function (y) { return y.view === v; })[0]; r.push(judged(x ? x.same : null)); if (m.matched) r.push(judged(x ? x.matched : null)); });
      r.push((f.flags || []).join(", ") || "-");
      return r;
    })));
    if (m.transforms.length) d.appendChild(plainTable(["transform", "channel", "travel real", "travel ghost", "travel ratio", "stagger dev"], m.transforms.map(function (t) {
      return [fmt(t.path), fmt(t.channel), fmt(t.travelReal, 3), fmt(t.travelGhost, 3), fmt(t.travelRatio, 3), fmt(t.staggerDev, 3)]; })));
  }
  function motionProof(c, row) {
    var m = c.motion, w = m.window || {};
    row("motion module", fmt(m.module) + "#" + fmt(m.moduleIndex) + ", " + m.family + " " + m.kind);
    row("motion press", "press UT " + fmt(m.pressUT, 3) + ", predicted " + fmt(m.predictedS, 3) + " s, ghost clip " + fmt(m.ghostClipS, 3) + " s, event delay " + fmt(m.eventDelayS, 3) + " s, ghost start delay " + fmt(m.ghostStartDelayS, 3) + " s");
    row("motion events", m.events.length ? m.events.map(function (t) { return secs(t); }).join(", ") + " after the press" : "none polled");
    row("motion window", fmt(m.frames.length) + " frame(s), " + fmt(m.framesPerMotion) + " per motion, to " + secs(w.endS) + " at " + fmt(w.spacingS, 3) + " s spacing" + (w.capped ? ", capped" : ""));
    row("motion measures", Object.keys(m.measures || {}).map(function (k) { return k + " " + cell(m.measures[k]); }).join(", "));
    row("motion flags", m.flags.join(", ") || "none");
    if (m.reasons.length) row("motion reasons", m.reasons.join("; "));
  }
  function openMotionZoom(c, view) {
    var st = MOTION[c.id], body = document.getElementById("zoombody"); body.textContent = "";
    var pair = el("div", {cls: "pair"}, motionFigures(c, view, c.motion.tile || 512));
    body.appendChild(el("div", {cls: "shead"}, [el("span", {cls: "skname", text: (c.title || c.caseId) + " - " + c.stateLabel + " - " + view + " at 1:1"}), el("span", {cls: "mframe", text: st ? frameText(c.motion, st.k) : ""})]));
    body.appendChild(pair);
    pair.style.setProperty("--f", String(st ? st.k : 0));
    if (st) st.zoom = pair;
    setImages(body, true);
    document.getElementById("zoom").showModal();
  }
  // One case: a stowed skin block (a part with no state case, as before P6), a state
  // sub-block inside a skin container (opts.sub), or a control (opts.control).
  function caseBlock(c, opts) {
    opts = opts || {};
    var isControl = !!opts.control, ctl = {"control-ok": ["ctl-ok", "pass", "control ok"], "control-na": ["ctl-na", "na", "control n/a"]}[c.verdict] || ["ctl-bad", "fail", "control BAD"], cls = isControl ? ctl[0] : c.verdict;
    var setup = c.setupStatus && c.setupStatus !== "ok" ? el("span", {cls: "chip", text: "setup " + c.setupStatus}) : null;
    var reg = c.regression && c.regression.status !== "same" ? el("span", {cls: "chip moved", text: c.regression.status, title: c.regression.changes.join("\n") || null}) : null;
    var flags = (c.stateFlags || []).map(function (f) { return el("span", {cls: "chip", text: f}); });
    var headKids;
    if (isControl) {
      headKids = [el("span", {cls: "skname", text: c.caseId}), el("span", {cls: "vc " + ctl[1], text: ctl[2]}),
        el("span", {cls: "note", text: (c.control.subject || "") + ". Required: " + (c.control.required || "-") + "."}),
        c.control.judged && c.control.judged !== "ok" ? el("span", {cls: "trig tr-fail", text: c.trigger}) : null];
    } else if (opts.sub) {
      headKids = [el("span", {cls: "skname", text: c.stateLabel}), c.family ? el("span", {cls: "chip", text: c.family}) : null, vchip(c.verdict, c.reasons.join("\n") || null)]
        .concat(routeChips(c)).concat(fxChips(c)).concat(motionChips(c)).concat(flags).concat([setup, reg, c.trigger ? el("span", {cls: "trig tr-" + c.verdict, text: c.trigger}) : null]);
    } else {
      headKids = [el("span", {cls: "skname", text: "skin " + c.skin}), el("span", {cls: "chip", text: c.skinKind || "-"}), vchip(c.verdict, c.reasons.join("\n") || null),
        setup, reg, c.trigger && !opts.single ? el("span", {cls: "trig tr-" + c.verdict, text: c.trigger}) : null];
    }
    if (c.accepted) headKids.push(el("span", {cls: "chip", text: "judged " + c.partVerdict + ": " + c.accepted.todos.join(", "), title: c.accepted.reasons.join("\n")}));
    var blk = el("div", {cls: (opts.sub ? "state " : "skin ") + cls + (c.accepted ? " quiet" : ""), id: "c-" + idOf(c.id)}, [el("div", {cls: "shead"}, headKids)]);
    if (c.verdict === "control-na") blk.appendChild(el("div", {cls: "note", text: "Not applicable: no part of this install can be its subject, so it writes no sidecar" + (c.control.detail ? " (" + c.control.detail + ")" : "") + "."}));
    else if (!c.views.length && !c.motion && !c.motionProblem) blk.appendChild(el("div", {cls: "note", text: c.sidecarProblem ? "No sidecar (" + c.sidecarProblem + ")." : "No measured view (setup " + (c.setupStatus || "-") + ")."}));
    c.views.forEach(function (v) {
      var figs = c.isState ? stateFigures(c, v) : pairFigures(c, v), meta = c.isState ? stateViewMeta(v) : viewMeta(v);
      blk.appendChild(el("div", {cls: "vrow"}, [el("div", {cls: "vname", text: v.view})].concat(figs).concat([meta])));
    });
    var fxBox = fxSection(c);
    if (fxBox) blk.appendChild(fxBox);
    if (c.motionProblem) blk.appendChild(el("div", {cls: "note bad-text", text: "Motion: " + c.motionProblem}));
    var moBox = motionSection(c);
    if (moBox) blk.appendChild(moBox);
    if (c.verdict !== "control-na") blk.appendChild(moreDetails(c));
    return blk;
  }
  // A skin with state cases: its stowed case and each state, one bordered sub-block each.
  function skinContainer(sk, single) {
    var hasRest = CASE[sk.cases[0]].isRest;
    var blk = el("div", {cls: "skin " + sk.verdict}, [el("div", {cls: "shead"}, [el("span", {cls: "skname", text: "skin " + sk.skin}), el("span", {cls: "chip", text: sk.skinKind || "-"}), vchip(sk.verdict),
      el("span", {cls: "chip", text: (hasRest ? "stowed + " : "no stowed case loaded, ") + sk.states + " state case(s)"}),
      sk.trigger && !single ? el("span", {cls: "trig tr-" + sk.verdict, text: sk.trigger}) : null])]);
    sk.cases.forEach(function (id) { blk.appendChild(caseBlock(CASE[id], {sub: true})); });
    return blk;
  }
  var ID_SAFE = {};
  function idOf(id) { if (!ID_SAFE[id]) ID_SAFE[id] = "k" + Object.keys(ID_SAFE).length; return ID_SAFE[id]; }

  // Lazy: a group's body is built, and its images set, only near the viewport; the
  // images are dropped again when it scrolls far away, so 1500 atlases never decode at once.
  function setImages(root, on) {
    root.querySelectorAll(".layer[data-src]").forEach(function (l) { l.style.backgroundImage = on ? 'url("' + l.getAttribute("data-src") + '")' : ""; });
  }
  var io = ("IntersectionObserver" in window) ? new IntersectionObserver(function (entries) {
    entries.forEach(function (e) {
      var g = e.target;
      if (e.isIntersecting) { ensureBody(g); setImages(g, true); } else if (g._built) setImages(g, false);
    });
  }, {rootMargin: "1500px 0px"}) : null;
  function ensureBody(sec) {
    if (sec._built) return; sec._built = true;
    var g = sec._group, body = el("div", {cls: "gbody"});
    g.skins.forEach(function (sk) {
      var only = sk.cases.length === 1 ? CASE[sk.cases[0]] : null;
      body.appendChild(only && only.isRest ? caseBlock(only, {single: g.cases.length === 1}) : skinContainer(sk, g.skins.length === 1));
    });
    sec.appendChild(body);
  }
  function fxRowCount(c) { return (c.fx.strip ? 1 : 0) + c.fx.entries.filter(function (e) { return e.route !== "start" && !e.empty; }).length; }
  function groupSection(g) {
    var head = el("div", {cls: "ghead"}, [vchip(g.verdict), el("h2", {text: g.title || g.part}), el("span", {cls: "name", text: g.part}), el("span", {cls: "src", text: g.source || "-"}),
      D.profiles.length > 1 ? el("span", {cls: "chip", text: g.profile}) : null,
      g.skins.length > 1 ? el("span", {cls: "chip", text: g.skins.length + " skins"}) : null,
      g.hasStates ? el("span", {cls: "chip", text: g.states.join(", ")}) : null,
      (g.ownerFlags || []).length ? el("span", {cls: "chip owner", text: "owner-flagged: " + g.ownerFlags.join(", "), title: "open, kept in sight whatever the verdict"}) : null,
      g.regression && g.regression !== "same" ? el("span", {cls: "chip moved", text: g.regression}) : null]);
    (g.links || []).forEach(function (l) { head.appendChild(el("a", {href: "#case=" + encodeURIComponent(l["case"]), text: "same part in " + l.profile + " (" + l.verdict + ")"})); });
    if (g.trigger) head.appendChild(el("div", {cls: "trigger tr-" + g.verdict, text: g.trigger}));
    var sec = el("section", {cls: "group " + g.verdict, id: "g-" + g._i, "aria-label": (g.title || g.part) + ": " + g.verdict}, [head]);
    sec._group = g;
    var views = 0; g.cases.forEach(function (id) { views += Math.max(1, CASE[id].views.length) + (CASE[id].fx ? fxRowCount(CASE[id]) : 0) + (CASE[id].motion ? CASE[id].motion.views.length + 2 : 0); });
    sec.style.containIntrinsicSize = "auto " + (60 + g.cases.length * 70 + views * (tilePx() + 34)) + "px";
    GROUP_EL[g.id] = sec;
    if (io) io.observe(sec); else { ensureBody(sec); setImages(sec, true); }
    return sec;
  }
  var _tp = null;
  function tilePx() { if (_tp === null) { var p = el("div", {style: "width: var(--t); position: absolute; visibility: hidden"}); document.body.appendChild(p); _tp = p.getBoundingClientRect().width || 200; p.remove(); } return _tp; }

  // ---- controls ----
  var fillControls = function () {};
  function buildControls() {
    var box = document.getElementById("controls"), body = document.getElementById("ctlbody");
    var ids = D.controls || [], bad = ids.filter(function (id) { return CASE[id].verdict !== "control-ok" && CASE[id].verdict !== "control-na"; }), na = ids.filter(function (id) { return CASE[id].verdict === "control-na"; });
    if (!ids.length) { document.getElementById("ctlsum").textContent = "Controls: none recorded (a sweep run with controls=false proves nothing about the instrument)"; box.classList.add("bad"); return; }
    document.getElementById("ctlsum").textContent = "Controls: " + (ids.length - bad.length - na.length) + "/" + (ids.length - na.length) + " ok" + (na.length ? ", " + na.length + " n/a" : "") + (bad.length ? " - NOT OK: " + bad.map(function (id) { return ((D.controlSets || []).length > 1 ? CASE[id].sweep + "/" : "") + CASE[id].caseId; }).join(", ") : " (the instrument proved it sees what it claims to)");
    if (bad.length) { box.classList.add("bad"); box.open = true; }
    fillControls = function () {
      if (box._built) return; box._built = true;
      var sets = D.controlSets || [];
      sets.forEach(function (set) {
        if (sets.length > 1) body.appendChild(el("h2", {text: set.profile + " / " + set.sweep + ": " + set.kind + " control set (" + set.ids.length + ")"}));
        set.ids.forEach(function (id) { body.appendChild(caseBlock(CASE[id], {control: true})); });
      });
      setImages(body, true);
    };
    box.addEventListener("toggle", function () { if (box.open) fillControls(); });
    if (box.open) fillControls();
  }

  // ---- order, filters, navigation ----
  var ORDERED = D.groups.slice();
  function order() {
    ORDERED = D.groups.slice();
    if (state.sort === "name") ORDERED.sort(function (a, b) { var x = (a.title || a.part || "").toLowerCase(), y = (b.title || b.part || "").toLowerCase(); return x < y ? -1 : x > y ? 1 : a._i - b._i; });
    var host = document.getElementById("groups"), frag = document.createDocumentFragment();
    ORDERED.forEach(function (g) { frag.appendChild(GROUP_EL[g.id]); });
    host.appendChild(frag);
  }
  function matches(g) {
    if (state.verdict === "flagged" && (g.verdict === "pass" || g.verdict === "reference" || PAGE_STATES.indexOf(g.verdict) >= 0)) return false;
    if (state.verdict && state.verdict !== "flagged" && !g.cases.some(function (id) { return CASE[id].verdict === state.verdict; })) return false;
    if (state.source && (g.source || "(none)") !== state.source) return false;
    if (state.regression && g.regression !== state.regression) return false;
    if (state.stateWord && g.states.indexOf(state.stateWord) < 0) return false;
    if (state.family && g.families.indexOf(state.family) < 0) return false;
    if (state.stateFlag && g.stateFlags.indexOf(state.stateFlag) < 0) return false;
    if (state.refClass && g.refs.indexOf(state.refClass) < 0) return false;
    if (state.fxFlag && g.fxFlags.indexOf(state.fxFlag) < 0) return false;
    if (state.motionFlag && (g.motionFlags || []).indexOf(state.motionFlag) < 0) return false;
    if (state.q) { var w = state.q.toLowerCase().split(/\s+/); for (var i = 0; i < w.length; i++) if (w[i] && g._text.indexOf(w[i]) < 0) return false; }
    return true;
  }
  var VISIBLE = [];
  function applyFilters() {
    VISIBLE = [];
    ORDERED.forEach(function (g) { var ok = matches(g); GROUP_EL[g.id].hidden = !ok; if (ok) VISIBLE.push(g); });
    if (knownBtn) knownBtn.setAttribute("aria-pressed", state.fxFlag === KNOWN_DIFF ? "true" : "false");
    if (ownerBtn) ownerBtn.setAttribute("aria-pressed", state.fxFlag === OWNER_FLAG ? "true" : "false");
    document.getElementById("shown").textContent = VISIBLE.length + " / " + D.groups.length + " part(s) shown";
  }
  function headerHeight() { return document.getElementById("top").getBoundingClientRect().height; }
  var GAP = 8;
  function scrollToEl(t) { window.scrollTo(0, window.scrollY + t.getBoundingClientRect().top - headerHeight() - GAP); }
  function settle(t) {
    scrollToEl(t);
    // content-visibility estimates can move the target once its neighbours render: settle once more.
    requestAnimationFrame(function () { requestAnimationFrame(function () { scrollToEl(t); }); });
  }
  function goTo(sec, target) { ensureBody(sec); setImages(sec, true); settle(target || sec); }
  function currentIndex() {
    var h = headerHeight() + GAP + 4, cur = -1;
    for (var i = 0; i < VISIBLE.length; i++) { var r = GROUP_EL[VISIBLE[i].id].getBoundingClientRect(); if (r.top <= h) cur = i; else break; }
    return cur;
  }
  function step(dir) {
    if (!VISIBLE.length) return;
    var i = currentIndex(), target;
    if (dir > 0) target = Math.min(VISIBLE.length - 1, i + 1);
    else { var r = i >= 0 ? GROUP_EL[VISIBLE[i].id].getBoundingClientRect().top : 0; target = (i >= 0 && r < headerHeight() + GAP - 4) ? i : Math.max(0, i - 1); }
    var g = VISIBLE[target];
    goTo(GROUP_EL[g.id]);
    try { history.replaceState(null, "", "#case=" + encodeURIComponent(g.cases[0])); } catch (e) {}
  }
  function route() {
    var m = /^#case=(.+)$/.exec(location.hash);
    if (!m) return;
    var id = decodeURIComponent(m[1]), c = CASE[id];
    if (!c) return;
    if (c.kind === "control") { var box = document.getElementById("controls"); box.open = true; fillControls(); var t = document.getElementById("c-" + idOf(id)); if (t) settle(t); return; }
    var g = CASE_GROUP[id]; if (!g) return;
    var sec = GROUP_EL[g.id];
    if (sec.hidden) { FILTER_KEYS.forEach(function (k) { state[k] = ""; }); state.q = ""; save(); document.querySelectorAll("#top select").forEach(function (s) { if (s.getAttribute("aria-label") !== "Sort") s.value = ""; }); document.getElementById("q").value = ""; applyFilters(); }
    ensureBody(sec);
    goTo(sec, g.cases[0] === id ? sec : document.getElementById("c-" + idOf(id)));
  }

  // ---- 1:1 ----
  document.addEventListener("click", function (e) {
    var t = e.target.closest ? e.target.closest(".tile[data-case]") : null;
    if (!t || t.closest("dialog")) return;
    openZoom(t.getAttribute("data-case"), t.getAttribute("data-view"), t.getAttribute("data-layer"));
  });
  document.addEventListener("keydown", function (e) {
    var t = e.target;
    if (e.key === "Enter" && t && t.classList && t.classList.contains("tile") && t.hasAttribute("data-case") && !t.closest("dialog")) { openZoom(t.getAttribute("data-case"), t.getAttribute("data-view"), t.getAttribute("data-layer")); e.preventDefault(); return; }
    var typing = t && ((t.tagName === "INPUT" && t.type !== "checkbox") || t.tagName === "SELECT" || t.tagName === "TEXTAREA");
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    if (document.getElementById("zoom").open) return;
    if (e.key === "Escape" && typing) { t.blur(); return; }
    if (typing) return;
    if (e.key === "j") { step(1); e.preventDefault(); }
    else if (e.key === "k") { step(-1); e.preventDefault(); }
    else if (e.key === "/") { document.getElementById("q").focus(); e.preventDefault(); }
  });
  function openFxZoom(c, view, layer) {
    var body = document.getElementById("zoombody"); body.textContent = "";
    var figs = view === "strip" ? stripFigures(c, 512) : fxFigures(c, view, layer, fxRows(c, true).concat(c.fx.rcs && c.kind !== "control" ? [FX_ALL_ROWS[1]] : []), c.fx.tile || 512);
    body.appendChild(el("div", {cls: "shead"}, [el("span", {cls: "skname", text: (c.title || c.caseId) + " - " + c.stateLabel + " - " + (view === "strip" ? "strip, enlarged" : view + " " + layer + " at 1:1")})]));
    body.appendChild(el("div", {cls: "pair"}, figs));
    setImages(body, true);
    document.getElementById("zoom").showModal();
  }
  function openZoom(id, viewName, layer) {
    if (CASE[id] && CASE[id].motion && viewName && viewName.indexOf("motion:") === 0) { openMotionZoom(CASE[id], viewName.slice(7)); return; }
    if (CASE[id] && CASE[id].fx && (layer || viewName === "strip")) { openFxZoom(CASE[id], viewName, layer); return; }
    var c = CASE[id], v = (c.views || []).filter(function (x) { return x.view === viewName; })[0];
    if (!c || !v) return;
    var body = document.getElementById("zoombody"); body.textContent = "";
    body.appendChild(el("div", {cls: "shead"}, [el("span", {cls: "skname", text: (c.title || c.caseId) + " - skin " + c.skin + (c.isState ? " - " + c.stateLabel : "") + " - " + v.view + " at 1:1"}), vchip(c.kind === "control" ? (c.verdict === "control-ok" ? "pass" : "fail") : v.verdict),
      c.isState && v.start ? el("span", {cls: "chip"}, ["start route ", vchip(v.start.verdict)]) : null]));
    body.appendChild(el("div", {cls: "pair"}, c.isState ? stateFigures(c, v, c.tile || 512, true) : pairFigures(c, v, c.tile || 512)));
    setImages(body, true);
    document.getElementById("zoom").showModal();
  }

  if (D.cases.some(function (c) { return c.isState && !c.motion; })) document.getElementById("statelegend").hidden = false;
  if (D.cases.some(function (c) { return c.motion; })) document.getElementById("motionlegend").hidden = false;
  if (D.cases.some(function (c) { return c.fx; })) document.getElementById("fxlegend").hidden = false;
  buildTop(); buildSweeps(); buildControls();
  var host = document.getElementById("groups");
  if (!D.groups.length) host.appendChild(el("p", {cls: "note", text: "No part cases in these sweeps."}));
  D.groups.forEach(function (g) { host.appendChild(groupSection(g)); });
  order(); applyFilters();
  window.addEventListener("resize", function () { _tp = null; });
  window.addEventListener("hashchange", route);
  if (location.hash) route();
})();
</script>
</body>
</html>
"""


if __name__ == "__main__":
    sys.exit(main())
