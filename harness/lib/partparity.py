"""Part ghost parity: the pure verifier behind the ``partParity`` row.

docs/dev/design-part-ghost-parity.md sections 5, 6 and 10. The C# capture engine
(``PartParitySweepRunner``) writes one sweep directory per label,
``<KSP root>/parsek-partparity/<label>/``, holding ``manifest.json`` (schema
``parsek-part-parity/1``), and per case ``<caseId>.png`` (the atlas: rows real /
ghost, columns the views, RGBA), ``<caseId>.thumb.png`` and ``<caseId>.part.json``
(schema ``parsek-part-parity-case/1``), plus ``inflight.txt`` / ``isolate.txt`` while
work is owed. ``run.py``'s harvest leg moves that directory into
``results/<runId>_partparity/<label>/``; this module judges it in place.

The C# side is a measuring instrument; every verdict is decided here (design D7), so
the thresholds re-pin with no flight. Six things are judged:

  * the HOST (design 4.1): the C# host-integrity guard stopped the sweep because the
    host vessel lost parts, left its orbit or vanished (``progress.hostDamaged``). The
    unrun cases are the instrument's fault, never part findings:
    ``INVALID(parity-host-damaged)``, ahead of every other gate. Gates from the start.

  * per view and per case: the PART verdicts (pass / warn / fail / error). These are
    REPORT-ONLY until a lane declares ``[expectations.partParity] gating = true``;
    armed, a failing case reds ``PARSEK-FAIL(part-parity)``.
  * the CONTROLS (design 4.5): the manifest's recorded control outcomes. Any control
    not ``ok`` is ``INVALID(parity-controls)``: the instrument did not prove it sees
    what it claims to. Gates from the start, armed or not.
  * COMPLETENESS: the sweep reached ``progress.complete = true`` and every planned
    case has a complete sidecar or a recorded setup fault, no case is still owed a
    solo run. Otherwise ``INVALID(parity-incomplete)``. Gates from the start.
  * the INSTRUMENT: for every control case and a seeded 2 % sample of the part cases,
    the shape measures are recomputed from the atlas PNG and compared with the
    sidecar. A mismatch is ``INVALID(parity-instrument)``. Gates from the start.
  * the skin proof (design 3.2): ``requested != real`` is the setup fault
    ``skin-not-applied`` (an ``error`` case), ``real != ghost`` a ``fail``
    (``skin-mismatch``), compared only where both names were read.
  * the STATE PRESS (design D.6, a state run only): per family, when more than half of
    its cases end ``action-failed`` or ``state-timeout``, the press / wait / poll path of
    that family is broken, not its ghosts: ``INVALID(parity-state-press)``, after the
    controls gate and before the recompute.

A state case (design D.2, D.5, D.6: any state but ``stowed``) has two judged routes, the
event route (the view measures and ``structure``) and the start route (each view's
``start`` block and ``structureStart``); its verdict is the worse of the two, each reason
prefixed by its route. The stowed reference row (``stowedRef``) is not judged; it only
yields the report-only flag ``state-invisible``. A stowed case is judged exactly as
before P6.

An FX case (design Appendix E, an ``fx`` block: engine plumes, RCS puffs, heat glow, lamps on
a plate) is a state case whose stochastic effects are judged from accumulated 8-bit tiles on
top of its body routes (``judge_fx``), recomputed from its FX atlas, and whose Waterfall
cases read ``reference``.

Stdlib only, no I/O: the caller lists the directory, parses the JSON and hands a PNG
reader in (``run.py`` passes ``harness/tools/gui_mirror.py``'s ``read_png``).
"""

from __future__ import annotations

import copy
import math
import random
import re

import slots
from dataclasses import dataclass, field, replace
from typing import Any, Callable, Collection, Dict, FrozenSet, Iterable, List, Optional, Sequence, Tuple

# ---------------------------------------------------------------------------
# The C# contract, mirrored (PartParitySourceSyncTests pins each against the source).
# ---------------------------------------------------------------------------

SWEEP_VERB = "PartParitySweep"
SWEEP_ROOT_DIR = "parsek-partparity"
MANIFEST_FILE = "manifest.json"
INFLIGHT_FILE = "inflight.txt"
ISOLATE_FILE = "isolate.txt"
SIDECAR_SUFFIX = ".part.json"
ATLAS_SUFFIX = ".png"
THUMB_SUFFIX = ".thumb.png"

MANIFEST_SCHEMA = "parsek-part-parity/1"
CASE_SCHEMA = "parsek-part-parity-case/1"

# Key tables of PartParityJson.cs, in writer order. The reader needs only a subset;
# the full tables are mirrored so a renamed C# key reds the sync cell, not a flight.
MANIFEST_KEYS: Tuple[str, ...] = (
    "schema", "label", "profile", "gameDataMods", "dllHash", "tile", "views", "measure",
    "settings", "controls", "cases", "exclusions", "progress",
)
CASE_KEYS: Tuple[str, ...] = (
    "schema", "caseId", "part", "title", "source", "partUrl", "modelUrls", "category",
    "tags", "skin", "state", "context", "measure", "atlas", "framing", "ghostRootOffsetM",
    "layers", "flags", "views", "structure", "setup", "log",
    "stateProof", "structureStart", "stowedCaseId",
    "fx", "fxAtlas", "strip",
    "burst", "dust",
    "motion", "motionAtlas",
)
SKIN_KEYS: Tuple[str, ...] = ("module", "moduleId", "requested", "real", "snapshot", "ghost")
ATLAS_KEYS: Tuple[str, ...] = ("file", "thumb", "tile", "rows", "cols")
VIEW_KEYS: Tuple[str, ...] = (
    "view", "width", "height",
    "realPx", "ghostPx", "andPx", "orPx", "realOnlyPx", "ghostOnlyPx",
    "realOnlyTolPx", "ghostOnlyTolPx", "realOnlyBlobPx", "ghostOnlyBlobPx",
    "realOnlyBlobPct", "ghostOnlyBlobPct",
    "bbox", "centroid", "touchesBorder",
    "colorOverlapPx", "colorOverPx", "colorBlobPx", "colorP99", "colorBlockMax",
    "iou", "matte",
    "start", "stowedRef",
)
# A state case's view blocks (design D.2): `start` carries the full measure set of a view
# (real vs ghost-start), `stowedRef` exactly the shape keys the recompute checks for it.
START_KEYS: Tuple[str, ...] = VIEW_KEYS[1:-2]
STOWED_REF_KEYS: Tuple[str, ...] = (
    "realPx", "ghostPx", "realOnlyPx", "ghostOnlyPx", "realOnlyTolPx", "ghostOnlyTolPx",
    "realOnlyBlobPx", "ghostOnlyBlobPx", "realOnlyBlobPct", "ghostOnlyBlobPct",
)
STATE_PROOF_KEYS: Tuple[str, ...] = (
    "family", "module", "moduleIndex", "state", "action", "eventVisible", "actionResult",
    "reached", "waitS", "endpoint", "events", "ghostEvent", "ghostStart",
    "startFirstFrame", "sunTracker", "canopy", "nodes",
)
ENDPOINT_KEYS: Tuple[str, ...] = ("field", "value")
STATE_EVENT_KEYS: Tuple[str, ...] = ("type", "ut", "pid", "midx")
START_FIRST_FRAME_KEYS: Tuple[str, ...] = ("atTarget", "trackerDeg")
SUN_TRACKER_KEYS: Tuple[str, ...] = ("targetDeg", "eventDeg", "startFirstFrameDeg")
CANOPY_KEYS: Tuple[str, ...] = ("tiltDeg", "wobbleDeg", "transform")
CONTEXT_NODE_KEYS: Tuple[str, ...] = ("node", "part")
STRUCTURE_KEYS: Tuple[str, ...] = (
    "realRenderers", "ghostRenderers", "pairs", "missingOnGhost", "extraOnGhost",
    "transformDiffers", "materialDiffers", "meshDiffers", "renderedDiffers",
)
RENDERER_REF_KEYS: Tuple[str, ...] = ("key", "mesh", "rendered", "nonVisual")
RENDERED_DIFF_KEYS: Tuple[str, ...] = ("key", "field", "real", "ghost", "nonVisual")
# One structure.transformDiffers entry (PartParityJson.TransformDiffKeys). The canopy lever
# arm is written on an air case's canopy renderers only (null elsewhere, and absent from
# sidecars written before it existed).
TRANSFORM_DIFF_KEYS: Tuple[str, ...] = (
    "key", "positionDeltaM", "rotationDeltaDeg", "scaleDeltaPct", "canopyPivotDistanceM",
)
CANOPY_PIVOT_DISTANCE_KEY = "canopyPivotDistanceM"
SETUP_KEYS: Tuple[str, ...] = ("status", "detail")
CONTROL_KEYS: Tuple[str, ...] = ("id", "subject", "required", "outcome", "detail")
CASE_SUMMARY_KEYS: Tuple[str, ...] = (
    "index", "caseId", "part", "title", "source", "skin", "state", "context", "sidecar",
    "setupStatus", "maxShapeBlobPx", "maxColorBlobPx", "minIou", "missingRendered",
    "extraRendered", "family", "actionResult", "reached",
)
PROGRESS_KEYS: Tuple[str, ...] = (
    "complete", "cases", "completeCases", "setupFaults", "controls", "crashed",
    "hostDamaged", "hostDamage", "hostDamageDetail",
)
# PartParityHostIntegrity: the host damage reasons the manifest's progress.hostDamage
# names, and the label files that carry the guard across steps.
HOST_DAMAGE_REASONS: Tuple[str, ...] = ("gone", "parts", "situation")
HOST_BASELINE_FILE = "host.txt"
HOST_DAMAGE_FILE = "hostdamage.txt"
# host.txt's `mode=` for an air run's baseline (absent = an orbit run).
HOST_MODE_AIR = "air"

# TestCommandPartParitySweep: setup statuses, IsSetupFault, the control ids and the
# controls-state tokens.
SETUP_OK = "ok"
SETUP_SKIN_NOT_APPLIED = "skin-not-applied"
SETUP_SPAWN_TIMEOUT = "spawn-timeout"
SETUP_STILL_ANIMATING = "still-animating"
SETUP_DIED_SETTLING = "died-settling"
SETUP_CRASHED = "crashed"
# A real depth-mask module the capture's repair could not fix (design 4.2 step 0): the real
# picture is not the part a player sees, so the case is a setup fault (``error``), like
# ``skin-not-applied``; the sidecar also carries ``depth-mask-unrepaired:<count>``.
SETUP_DEPTH_MASK_UNREPAIRED = "depth-mask-unrepaired"
SETUP_ACTION_FAILED = "action-failed"
SETUP_STATE_TIMEOUT = "state-timeout"
# P8 (design Appendix E.5): a plate case whose real side lit too little of the plate, and an
# rcs case whose fired nozzles differ from the prediction. Both are setup faults (``error``).
SETUP_PLATE_NOT_LIT = "plate-not-lit"
SETUP_RCS_INPUT_MISMATCH = "rcs-input-mismatch"
# P9 (design Appendix G.4): a burst case whose real side drew nothing it was meant to, and a
# dust case whose stock raycast never hit a surface. Both are setup faults (``error``).
SETUP_BURST_NOT_TRIGGERED = "burst-not-triggered"
SETUP_DUST_NO_STOCK_HIT = "dust-no-stock-hit"
SETUP_STATUSES: Tuple[str, ...] = (
    SETUP_OK, SETUP_SKIN_NOT_APPLIED, SETUP_SPAWN_TIMEOUT, SETUP_STILL_ANIMATING,
    SETUP_DIED_SETTLING, SETUP_CRASHED, SETUP_DEPTH_MASK_UNREPAIRED, SETUP_ACTION_FAILED,
    SETUP_STATE_TIMEOUT, SETUP_PLATE_NOT_LIT, SETUP_RCS_INPUT_MISMATCH,
    SETUP_BURST_NOT_TRIGGERED, SETUP_DUST_NO_STOCK_HIT,
)
# The stowed run's eight controls (ControlIds): a run without states= / contexts=.
CONTROL_IDS: Tuple[str, ...] = (
    "ctl-empty", "ctl-ghost-absent", "ctl-real-vs-real", "ctl-ghost-scale90",
    "ctl-ghost-rot90", "ctl-ghost-flip", "ctl-ghost-missing-mesh", "ctl-wrong-skin",
)
CONTROL_STATE_EVENTS_DROPPED = "ctl-state-events-dropped"
CONTROL_STATE_EVENTS_DROPPED_AIR = "ctl-state-events-dropped-air"
# OrbitStateControlIds / AirControlIds (design D.2).
CONTROL_IDS_ORBIT_STATE: Tuple[str, ...] = CONTROL_IDS + (CONTROL_STATE_EVENTS_DROPPED,)
CONTROL_IDS_AIR: Tuple[str, ...] = (
    "ctl-empty", "ctl-ghost-absent", "ctl-real-vs-real", CONTROL_STATE_EVENTS_DROPPED_AIR,
)
# The FX run's controls (FxOrbitControlIds / FxAirControlIds, design E.5).
CONTROL_IDS_FX_ORBIT: Tuple[str, ...] = (
    "ctl-empty", "ctl-ghost-absent", "ctl-fx-real-vs-real", "ctl-fx-plume-off",
    "ctl-fx-plume-short", "ctl-fx-plume-hue", "ctl-fx-plume-shift", "ctl-fx-smoke-dropped",
    "ctl-heat-events-dropped", "ctl-plate-light-off", "ctl-plate-light-off-point",
)
CONTROL_IDS_FX_AIR: Tuple[str, ...] = (
    "ctl-empty", "ctl-ghost-absent", "ctl-fx-real-vs-real-air", "ctl-fx-plume-off-air",
)
# The burst and dust run's controls (BurstControlIds / DustControlIds, design G.4).
CONTROL_IDS_BURST: Tuple[str, ...] = (
    "ctl-burst-empty", "ctl-burst-real-vs-real", "ctl-burst-off", "ctl-burst-late",
    "ctl-burst-power", "ctl-burst-shift", "ctl-burst-hue",
)
CONTROL_IDS_DUST: Tuple[str, ...] = ("ctl-dust-real-vs-real", "ctl-dust-off", "ctl-dust-above-reach")
# The motion run's controls (MotionOrbitControlIds / MotionAirControlIds, Appendix H.3).
CONTROL_MOTION_REAL_VS_REAL = "ctl-motion-real-vs-real"
CONTROL_MOTION_GHOST_SLOW = "ctl-motion-ghost-slow"
CONTROL_MOTION_GHOST_LATE = "ctl-motion-ghost-late"
CONTROL_MOTION_REAL_VS_REAL_AIR = "ctl-motion-real-vs-real-air"
CONTROL_IDS_MOTION_ORBIT: Tuple[str, ...] = (
    "ctl-empty", "ctl-ghost-absent", "ctl-real-vs-real", CONTROL_MOTION_REAL_VS_REAL,
    CONTROL_MOTION_GHOST_SLOW, CONTROL_MOTION_GHOST_LATE,
)
CONTROL_IDS_MOTION_AIR: Tuple[str, ...] = (
    "ctl-empty", "ctl-ghost-absent", CONTROL_MOTION_REAL_VS_REAL_AIR,
)
# OptionalControlIds: no subject on the install records ``n/a`` (ControlsNotApplicable),
# never ``bad``.
OPTIONAL_CONTROL_IDS: Tuple[str, ...] = ("ctl-plate-light-off-point",)
# KnownDifferenceControlIds: ``n/a`` while a known ghost difference stands (G.4). Empty since
# fix Y3 judges ctl-dust-above-reach (G.8 item 3).
KNOWN_DIFFERENCE_CONTROL_IDS: Tuple[str, ...] = ()
ALL_CONTROL_IDS: Tuple[str, ...] = (
    CONTROL_IDS_ORBIT_STATE + (CONTROL_STATE_EVENTS_DROPPED_AIR,)
    + CONTROL_IDS_FX_ORBIT[2:] + CONTROL_IDS_FX_AIR[2:]
    + CONTROL_IDS_BURST + CONTROL_IDS_DUST
    + CONTROL_IDS_MOTION_ORBIT[3:] + CONTROL_IDS_MOTION_AIR[2:]
)

# The states= / contexts= selection (TestCommandPartParitySweep, PartParityStateRules) and
# the manifest settings a run records it under.
ARG_NONE = "none"
STATES_ALL = "all"
SETTING_STATES = "states"
SETTING_CONTEXTS = "contexts"
SETTING_CONTROL_SET = "controlSet"
# TestCommandPartParitySweep.SettingFx: written by an FX run only; absent reads ``none``.
SETTING_FX = "fx"
# SettingMotion / SettingFrames: written by a motion run only (Appendix H.2).
SETTING_MOTION = "motion"
SETTING_FRAMES = "frames"
STATE_STOWED = "stowed"
KNOWN_STATES: Tuple[str, ...] = (
    "stowed", "deployed", "open", "lit", "semi", "full", "jettisoned", "separated",
)
CONTEXT_ALONE = "alone"
CONTEXT_STACKED = "stacked"
CONTEXT_AIR = "air"
# The class word of the FGV contexts (PartParityStateRules.ContextFgv / ContextClass): a
# contexts= csv names it to select every fgv-<n>-<name> context (design D.10 S8).
CONTEXT_FGV = "fgv"
CONTEXT_FGV_PREFIX = "fgv-"
KNOWN_CONTEXTS: Tuple[str, ...] = (CONTEXT_ALONE, CONTEXT_STACKED, CONTEXT_AIR, CONTEXT_FGV)
ORBIT_CONTEXTS: Tuple[str, ...] = (CONTEXT_ALONE, CONTEXT_STACKED, CONTEXT_FGV)
# FGV-1's six configurations as contexts (PartParityStateRules.FairingContexts), FGV's order.
FAIRING_CONTEXTS: Tuple[str, ...] = (
    "fgv-1-plain-capped", "fgv-2-interstage-truss", "fgv-3-open-top", "fgv-4-colour-variant",
    "fgv-5-engine-plate", "fgv-6-engine-shroud",
)


def context_class(context: Optional[str]) -> Optional[str]:
    """PartParityStateRules.ContextClass: ``fgv`` for every ``fgv-<n>-<name>`` context,
    the context itself otherwise."""
    if isinstance(context, str) and context.startswith(CONTEXT_FGV_PREFIX):
        return CONTEXT_FGV
    return context


def is_context_case(context: Optional[str]) -> bool:
    """A context that authors parts beside the subject and may plan a stowed case with no
    press: the stacked shroud context and the FGV contexts (not alone, not air)."""
    return context_class(context) in (CONTEXT_STACKED, CONTEXT_FGV)
STATE_TIEBREAK_PREFIX = "-m"


def _setting(settings: Optional[Dict], key: str) -> str:
    value = settings.get(key) if isinstance(settings, dict) else None
    return value if isinstance(value, str) and value else ARG_NONE


def is_air_run(settings: Optional[Dict]) -> bool:
    """TestCommandPartParitySweep.IsAirRun over a manifest's ``settings``: ``contexts=air``."""
    return CONTEXT_AIR in _setting(settings, SETTING_CONTEXTS).split(",")


def is_fx_run(settings: Optional[Dict]) -> bool:
    """TestCommandPartParitySweep.IsFxRun over a manifest's ``settings``: ``fx`` other than
    ``none`` (a manifest written before P8 has no ``fx`` and reads ``none``)."""
    return _setting(settings, SETTING_FX) != ARG_NONE


def _first_fx_word(settings: Optional[Dict]) -> Optional[str]:
    fx = _setting(settings, SETTING_FX)
    return None if fx in (ARG_NONE, FX_ARG_ALL) else fx.split(",")[0]


def is_burst_run(settings: Optional[Dict]) -> bool:
    """TestCommandPartParitySweep.IsBurstRun: ``fx`` of burst words (one kind per run)."""
    return _first_fx_word(settings) in FX_BURST_ARG_WORDS


def is_dust_run(settings: Optional[Dict]) -> bool:
    """TestCommandPartParitySweep.IsDustRun: ``fx=dust``."""
    return _first_fx_word(settings) in FX_DUST_ARG_WORDS


def is_ground_run(settings: Optional[Dict]) -> bool:
    """TestCommandPartParitySweep.IsGroundRun: ``contexts=ground``."""
    return CONTEXT_GROUND in _setting(settings, SETTING_CONTEXTS).split(",")


def is_motion_run(settings: Optional[Dict]) -> bool:
    """TestCommandPartParitySweep.IsMotionRun over a manifest's ``settings``: ``motion``
    other than ``none`` (a manifest written before P7 has no ``motion`` and reads ``none``)."""
    return _setting(settings, SETTING_MOTION) != ARG_NONE


def control_set(settings: Optional[Dict]) -> Tuple[str, ...]:
    """TestCommandPartParitySweep.ControlSetFor, recomputed from a manifest's ``settings``
    (design D.2, E.5, G.4, H.3): a burst or dust run its own set; a motion run its motion
    set (the air one for ``contexts=air``); an FX run its FX set (the air one for
    ``contexts=air``); no ``states`` / ``contexts`` (absent or ``none``, as every manifest
    written before P6 reads) is the stowed eight; an air run its four; any other state run
    the eight plus ``ctl-state-events-dropped``."""
    if is_burst_run(settings):
        return CONTROL_IDS_BURST
    if is_dust_run(settings):
        return CONTROL_IDS_DUST
    if is_motion_run(settings):
        return CONTROL_IDS_MOTION_AIR if is_air_run(settings) else CONTROL_IDS_MOTION_ORBIT
    if is_fx_run(settings):
        return CONTROL_IDS_FX_AIR if is_air_run(settings) else CONTROL_IDS_FX_ORBIT
    if (_setting(settings, SETTING_STATES) == ARG_NONE
            and _setting(settings, SETTING_CONTEXTS) == ARG_NONE):
        return CONTROL_IDS
    return CONTROL_IDS_AIR if is_air_run(settings) else CONTROL_IDS_ORBIT_STATE


def is_state_case(state: Optional[str]) -> bool:
    """TestCommandPartParitySweep.IsStateCase: any state but ``stowed``. A ``motion-`` state
    is a state case here too (the press gate, the press proof and the row cross-checks count
    it as one), but it does not write the four-row atlas: see ``is_four_row_case``."""
    return (state or STATE_STOWED) != STATE_STOWED


def is_four_row_case(sidecar: Optional[Dict]) -> bool:
    """PartParityStateRun.FourRows as the capture leaves it: a state case that is not a motion
    case (PartParityMotionDriver.Attach sets FourRows false). Only such a case writes the
    four-row state atlas (``atlas_rows_for(True)``) and the views' ``start`` and ``stowedRef``
    blocks; a motion case's P6 atlas, when it writes one, has the stowed case's two rows and
    its views carry ``start`` and ``stowedRef`` null (its own evidence is the ``motion`` block
    and ``motionAtlas``, judged by the motion recompute)."""
    if not isinstance(sidecar, dict):
        return False
    return is_state_case(sidecar.get("state")) and not is_motion_case(sidecar)


# The transformation families (PartParityStateRules.Families, design D.1 table order):
# the press gate's family table (design D.6) and the viewer's state order.
FAMILIES: Tuple[str, ...] = (
    "deployable", "gear", "ladder", "animation-group", "cargo-bay", "animate-generic",
    "airbrake", "light", "cabin-light", "parachute", "jettison", "fairing",
    "mod-deploy", "module-pose",
)
# The setup statuses the press gate counts per family (PartParityStateRules.PressGateStatuses).
PRESS_GATE_STATUSES: Tuple[str, ...] = (SETUP_ACTION_FAILED, SETUP_STATE_TIMEOUT)
# The exclusion reasons a state run writes (PartParityStateRules.ExclusionReasons).
STATE_EXCLUSION_REASONS: Tuple[str, ...] = (
    "ground-deploy", "no-pose", "fairing-bay", "bay-deploy-not-animated", "cs-deploy-sign",
    "jettison-blocked-by-node", "jettison-node-missing", "p7-robotics", "p8-heat", "p8-fx",
    "not-polled", "no-animation", "fairing-no-context", "auto-deploy", "no-control",
    "no-press",
)
# stateProof.actionResult and the two ghost routes' outcomes (design D.2, D.5).
ACTION_RESULTS: Tuple[str, ...] = ("invoked", "missing", "threw", "refused")
GHOST_OUTCOME_APPLIED = "applied"
GHOST_OUTCOME_NO_INFO = "no-info"
GHOST_OUTCOMES: Tuple[str, ...] = (GHOST_OUTCOME_APPLIED, GHOST_OUTCOME_NO_INFO, "pose-not-sampled", "not-reached")
ROUTE_EVENT = "event"
ROUTE_START = "start"
# The flags and tags a state case writes (design D.3 to D.6).
FLAG_STATE_NOT_MODELLED_PREFIX = "state-not-modelled:"
FLAG_STATE_NOT_RECORDED = "state-not-recorded"
FLAG_START_POSE_NOT_FIRST_FRAME = "start-pose-not-first-frame"
FLAG_STATE_INVISIBLE = "state-invisible"
FLAG_SUN_TRACKER_FIRST_FRAME_PREFIX = "sun-tracker-first-frame:"
# Python only (design D.6, todo PARTPARITY-STOCK-INVISIBLE-LIGHT-READBACK): a lit case whose
# route reads no-info where stock itself shows no light; report-only.
FLAG_LIGHT_NOT_SHOWN_PREFIX = "light-not-shown:"
# Its engine twin (design D.6): the real engine has no exhaust to show either; report-only.
FLAG_NO_EXHAUST_PREFIX = "no-exhaust:"
TAG_STILL_TRACKING = "still-tracking"
TAG_CANOPY_WOBBLE_PREFIX = "canopy-wobble:"
TAG_CONTEXT_HIDDEN_PREFIX = "context-hidden:"
TAG_JETTISON_DEBRIS_HIDDEN_PREFIX = "jettison-debris-hidden:"
CONTROLS_OK = "ok"
CONTROLS_BAD = "bad"
CONTROLS_PENDING = "pending"
CONTROLS_OFF = "off"
CONTROLS_NOT_APPLICABLE = "n/a"
# PartParityJson.StowedAtlasRows / StateAtlasRows (AtlasRowsFor).
ATLAS_ROWS: Tuple[str, ...] = ("real", "ghost")
ATLAS_ROWS_STATE: Tuple[str, ...] = ("real", "ghost", "ghost-start", "ghost-stowed")
# PartParityJson.ReloadedStateAtlasRows: the real part as a load leaves its glow ramp, which
# the ``start`` blocks are measured against (E.4, "Start-route reload").
ROW_REAL_START = "real-start"
ATLAS_ROWS_STATE_RELOADED: Tuple[str, ...] = ATLAS_ROWS_STATE + (ROW_REAL_START,)
# PartParityRampHold.FlagReloadedPrefix: written exactly when that row is.
FLAG_START_RELOADED_PREFIX = "start-route-reloaded:"


def atlas_rows_for(state_case: bool, start_reloaded: bool = False) -> Tuple[str, ...]:
    """PartParityJson.AtlasRowsFor: four rows for a state case (five with a reloaded start
    route), two for a stowed one."""
    if not state_case:
        return ATLAS_ROWS
    return ATLAS_ROWS_STATE_RELOADED if start_reloaded else ATLAS_ROWS_STATE


def start_reloaded(sidecar: Optional[Dict]) -> bool:
    """The case's flag says its start route was compared with the loaded real part."""
    flags = sidecar.get("flags") if isinstance(sidecar, dict) else None
    return any(isinstance(f, str) and f.startswith(FLAG_START_RELOADED_PREFIX)
               for f in (flags if isinstance(flags, list) else []))

# PartParityMetrics: coverage is alpha >= 0.5, i.e. the alpha byte >= 128.
COVERAGE_ALPHA_BYTE = 128


def is_setup_fault(status: Optional[str]) -> bool:
    """TestCommandPartParitySweep.IsSetupFault: anything but ``ok`` and
    ``still-animating`` (a still-animating case is captured and measured anyway)."""
    return status not in (SETUP_OK, SETUP_STILL_ANIMATING)


# ---------------------------------------------------------------------------
# The P8 FX contract (design Appendix E, piece F1), mirrored from PartParityFxRules.cs,
# PartParityJson.cs and TestCommandPartParitySweep.cs (PartParitySourceSyncTests'
# test_the_fx_* cells). Every constant the FX measures (F1b) and the FX judge (F4) read
# lives here, so neither adds a mirrored literal.
# ---------------------------------------------------------------------------

# Families (E.1 order), the fx= words (``plate`` selects the lamps) and the state words.
FX_FAMILIES: Tuple[str, ...] = ("plume", "rcs", "heat", "light")
FX_STOCHASTIC_FAMILIES: Tuple[str, ...] = ("plume", "rcs")
FX_ARG_WORDS: Tuple[str, ...] = ("plume", "rcs", "heat", "plate")
# Every fx= word a run may name: those of ``all``, then the ones it asks for by name.
FX_ARG_KNOWN_WORDS: Tuple[str, ...] = FX_ARG_WORDS + ("plume-main", "plume-air")
FX_ARG_ALL = "all"
# The plume cases on the vessel's main throttle (PartParityFxOption.MainThrottle); every other
# plume case runs on the engine's independent throttle with the vessel's at 0.
FX_MAIN_STATES: Tuple[str, ...] = ("main-full", "main-low")
FX_STATES: Tuple[str, ...] = ("burn-full", "burn-low") + FX_MAIN_STATES + (
    "rcs-fire", "heat-medium", "heat-hot", "lit")
CONTEXT_PLATE = "plate"
# The one view a plate case photographs (PartParityFxDriver.ViewPlate).
PLATE_VIEW = "plate"
FX_ORBIT_CONTEXTS: Tuple[str, ...] = (CONTEXT_ALONE, CONTEXT_PLATE)
FX_EXCLUSION_REASONS: Tuple[str, ...] = (
    "fx-reentry-camera", "fx-blackbody", "fx-ablator-char", "fx-needs-air", "fx-throttle-locked",
    "fx-no-light", "fx-needs-water", "fx-engine-cannot-start",
)
# fx.reference of a case judged reference-only (E.6).
REFERENCE_WATERFALL = "waterfall"


def fx_family_for_arg(word: Optional[str]) -> Optional[str]:
    """PartParityFxRules.FamilyForArg: ``plate`` selects the ``light`` family; each P9 word its
    own family."""
    return {"plume": "plume", "rcs": "rcs", "heat": "heat", "plate": "light",
            "plume-main": "plume", "plume-air": "plume",
            "explode": "explode", "vessel-explode": "vessel-explode",
            "burst-custom": "burst-custom", "decouple": "decouple", "dust": "dust"}.get(word or "")


# Views, layers and sides (E.3); the FX atlas's rows and columns (E.5).
FX_VIEWS: Tuple[str, ...] = ("fx-side-a", "fx-side-b", "fx-bottom", "fx-far")
FX_RENDERER_LAYERS: Tuple[str, ...] = ("body", "flame", "smoke")
FX_LAYERS: Tuple[str, ...] = ("flame", "smoke")
FX_SIDES: Tuple[str, ...] = ("real", "ghost", "ghostStart", "ghostAll")
FX_ATLAS_ROWS: Tuple[str, ...] = (
    "real-flame", "ghost-flame", "ghost-start-flame", "real-smoke", "ghost-smoke", "ghost-start-smoke",
)
FX_ATLAS_ROWS_RCS: Tuple[str, ...] = FX_ATLAS_ROWS + ("ghost-all-flame", "ghost-all-smoke")
STRIP_ROWS: Tuple[str, ...] = ("real", "ghost")
FX_ATLAS_SUFFIX = ".fx.png"
STRIP_SUFFIX = ".strip.png"
FX_STRIP_FRAMES = 12


def fx_atlas_rows_for(rcs_case: bool) -> Tuple[str, ...]:
    """PartParityJson.FxAtlasRowsFor: eight rows for an rcs case, six otherwise."""
    return FX_ATLAS_ROWS_RCS if rcs_case else FX_ATLAS_ROWS


# The FX key tables of PartParityJson.cs (every key always written, null when not measured).
FX_KEYS: Tuple[str, ...] = (
    "family", "module", "moduleIndex", "engineMode", "throttle", "drive", "warmupS", "plateau",
    "hold", "rcs", "samples", "framing", "layers", "cullingMask", "views", "particles",
    "structure", "inventory", "plate", "reference", "emission",
)
# Keys a sidecar written before they existed lacks; what reads one treats it as not measured.
FX_OPTIONAL_KEYS: Tuple[str, ...] = ("emission",)
FX_DRIVE_KEYS: Tuple[str, ...] = (
    "ignited", "finalThrust", "currentThrottle", "recordedPower", "cheat", "mainThrottle", "independentThrottle",
)
# PartParityFxRules.ThrottleDoneTolerance, and the throttle each main-throttle word burns at
# (BurnFullThrottle, BurnLowThrottle).
FX_THROTTLE_DONE_TOLERANCE = 0.01
FX_MAIN_THROTTLES: Dict[str, float] = {"main-full": 1.0, "main-low": 0.3}
FX_SIDE_KEYS: Tuple[str, ...] = FX_SIDES
FX_PLATEAU_KEYS: Tuple[str, ...] = ("signal", "settled", "waitS")
FX_HOLD_KEYS: Tuple[str, ...] = ("maxDriftM", "stepM", "steps")
FX_RCS_KEYS: Tuple[str, ...] = ("input", "predicted", "fired", "nozzles", "ghostHidden", "powerRatio")
FX_FRAMING_KEYS: Tuple[str, ...] = ("near", "far", "clamped")
FX_LAYER_KEYS: Tuple[str, ...] = FX_RENDERER_LAYERS
FX_VIEW_KEYS: Tuple[str, ...] = (
    "view", "route", "layer", "width", "height", "axis", "real", "ghost", "compare", "splitHalf",
)
FX_AXIS_KEYS: Tuple[str, ...] = ("originPx", "dirPx", "nozzleDiameterPx")
FX_SIDE_MEASURE_KEYS: Tuple[str, ...] = (
    "corePx", "envelopePx", "saturatedPx", "originPx", "lengthPx", "widthPx", "coreCentroid",
    "meanColor", "chromaticity", "luminance", "hueHistogram",
)
FX_COMPARE_KEYS: Tuple[str, ...] = (
    "originDeltaPx", "lateralOffsetPx", "lengthRatio", "widthRatio", "directionDeg",
    "crossSectionAreaRatio", "crossSectionOffset", "chromaDistance", "hueL1", "brightnessRatio",
    "coreIou",
)
FX_SPLIT_HALF_KEYS: Tuple[str, ...] = ("even", "odd")
FX_HALF_KEYS: Tuple[str, ...] = ("samples", "real", "ghost", "compare")
FX_PARTICLE_KEYS: Tuple[str, ...] = ("count", "speed", "direction", "size", "alongP95", "acrossP95")
FX_EMISSION_KEYS: Tuple[str, ...] = ("emitters", "minPerFrame", "maxPerFrame")
FX_STRUCTURE_KEYS: Tuple[str, ...] = ("fxMissingOnGhost", "fxExtraOnGhost", "fxDiffers", "lightsDiffer")
FX_PLATE_KEYS: Tuple[str, ...] = ("litPct", "lightType", "range", "spotAngle", "cullingMask")
FX_ATLAS_KEYS: Tuple[str, ...] = ("file", "rows", "cols", "tile")
FX_STRIP_KEYS: Tuple[str, ...] = ("file", "frames")

# The plateau signal vocabulary (E.2, E0 U5).
PLATEAU_SIGNAL_PARTICLES = "particles"
PLATEAU_SIGNAL_COVERAGE = "coverage"

# The measures (E.4), their reason tokens and the tags, flags and caps an FX case writes.
FX_MEASURES: Tuple[str, ...] = (
    "presence", "origin", "lateral", "length", "width", "direction", "cross-section", "colour",
    "brightness", "smoke", "core-iou",
)
FX_RCS_REPORT_ONLY_MEASURES: Tuple[str, ...] = ("length", "width", "brightness")
# The compare keys E.4 judges at a fail line, per kind of view.
FX_SIDE_VIEW_KEYS: Tuple[str, ...] = (
    "originDeltaPx", "lateralOffsetPx", "lengthRatio", "widthRatio", "directionDeg",
    "chromaDistance", "hueL1")
FX_AXIS_VIEW_KEYS: Tuple[str, ...] = (
    "crossSectionAreaRatio", "crossSectionOffset", "chromaDistance", "hueL1")
FX_REASON_FX_MISSING = "fx-missing"
FX_REASON_FX_EXTRA = "fx-extra"
FX_REASON_SMOKE_MISSING = "smoke-missing"
FX_REASON_SMOKE_EXTRA = "smoke-extra"
FX_MISSING_REASONS: Tuple[str, ...] = (FX_REASON_FX_MISSING, FX_REASON_SMOKE_MISSING)
TAG_FX_NOT_PLATEAUED_PREFIX = "fx-not-plateaued:"
CAP_FX_UNSETTLED = "fx-unsettled"
FLAG_FX_FRAMING_CLAMPED = "fx-framing-clamped"
FLAG_RCS_KNOWN_DIFFERENCE_PREFIX = "rcs-known-difference:"

# The 8-bit tile rule and the measure constants (E.4), every one PartParityFxRules'.
FX_SAMPLES = 16
FX_MAX_SAMPLES = 255
FX_CORE_FRACTION = 0.5
FX_ALPHA_COVERED = 128
# The dust layer's matte line (PartParityFxRules.DustAlphaCovered): stock's dust is a faint haze.
FX_DUST_ALPHA_COVERED = 16
FX_FLAME_VALUE_MIN = 16
FX_SATURATED_VALUE = 255
FX_HUE_BINS = 12
FX_LUMINANCE_WEIGHTS: Tuple[float, float, float] = (0.2126, 0.7152, 0.0722)
FX_PRESENCE_MIN_PX = 64
FX_SMOKE_MIN_PX = 256
FX_SPLIT_HALF_PCT = 0.10
PLATE_LIT_MIN_PCT = 0.02
PLATE_LIT_MIN_LUM = 8

# The judge's noise rules (E.4, "What the judge leaves to the picture's own noise"): Python
# only, over the recorded measures, so an archived sweep re-judges without a flight. None of
# them changes a measure or a baseline band.
# A sample half's core may differ from the other half's by this factor at most, and the whole
# set's core may not fall under this fraction of either half's, before the side is unsettled:
# puffs that land in different places in each half (orbit smoke, PARTPARITY-ORBIT-SMOKE-PUFF-NOISE).
FX_SPLIT_HALF_CORE_RATIO = 4.0
FX_SPLIT_HALF_WHOLE_CORE_FRACTION = 0.5
# The cross-section offset line grows with the plume: base + slope x (real side-view length /
# nozzle diameter), the end-on centroid of a plume tilted about 2.3 deg moving that far over
# its half length.
FX_CROSS_SECTION_OFFSET_SLOPE = 0.02
# Hue is not judged where both sides' mean core colour is this close to grey ((max - min) / max):
# a grey or dim flame's hue histogram is 8-bit noise. Before the L1, each histogram is spread
# over its two neighbour bins (1/4, 1/2, 1/4, circular), so a hue near a bin edge does not jump.
FX_HUE_MIN_SATURATION = 0.15
FX_HUE_SMOOTHING: Tuple[float, float, float] = (0.25, 0.5, 0.25)
FX_HUE_L1_MATCH = 1e-6
# Direction is not judged where the REAL plume is shorter than this fraction of the tile (40 px
# of a 512 px tile) or shorter than it is wide: one line through a short, wide puff turns with
# its brightest pixels.
FX_DIRECTION_MIN_LENGTH_FRACTION = 40.0 / 512.0
# fx-weak-core stands down where the two weak cores agree within max(this, fraction x larger)
# px and the envelopes within this ratio, and for orbit smoke with no core on either side.
FX_WEAK_CORE_MATCH_PX = 4
FX_WEAK_CORE_MATCH_FRACTION = 0.2
FX_WEAK_CORE_ENVELOPE_RATIO = 2.0

# The threshold defaults (starting guesses, re-pinned from the reading runs and the controls).
FX_THRESHOLDS: Dict[str, float] = {
    "originFailMinPx": 4.0, "originFailLengthFraction": 0.10,
    "lateralFailMinPx": 4.0, "lateralFailLengthFraction": 0.05, "offsetWarnFraction": 0.75,
    "lengthFailFraction": 0.25, "lengthWarnFraction": 0.1875,
    "widthFailFraction": 0.30, "widthWarnFraction": 0.225,
    "directionFailDeg": 10.0, "directionWarnDeg": 7.5,
    "crossSectionAreaFailMin": 0.6, "crossSectionAreaFailMax": 1.6,
    "crossSectionAreaWarnMin": 0.7, "crossSectionAreaWarnMax": 1.4,
    "crossSectionOffsetFail": 0.1,
    "chromaFail": 0.06, "hueL1Fail": 0.5, "colourWarnFraction": 0.5,
    "brightnessWarnMin": 0.5, "brightnessWarnMax": 2.0, "coreIouWarnMin": 0.35,
}


def fx_tile_alpha(k: int, n: int) -> int:
    """PartParityFxRules.TileAlpha: ``floor(255 k / n + 0.5)``, in integers."""
    return 0 if n <= 0 or k <= 0 else (510 * k + n) // (2 * n)


def fx_covered_samples(alpha: int, n: int) -> int:
    """PartParityFxRules.CoveredSamples: ``round(alpha n / 255)``, exact for n up to 255."""
    return 0 if n <= 0 or alpha <= 0 else (2 * alpha * n + 255) // 510


def fx_tile_channel(total: int, k: int) -> int:
    """PartParityFxRules.TileChannel: the covered samples' mean, ``floor(sum / k + 0.5)``."""
    return 0 if k <= 0 else (2 * total + k) // (2 * k)


def fx_is_core(k: int, n: int) -> bool:
    """PartParityFxRules.IsCore: covered in at least half the samples."""
    return n > 0 and k > 0 and 2 * k >= n


def fx_sample_covered(layer: str, r: int, g: int, b: int, a: int) -> bool:
    """PartParityFxRules.SampleCovered: a flame sample by its max channel, a dust one by alpha
    at the dust line, a smoke one by alpha."""
    if layer == "flame":
        return max(r, g, b) >= FX_FLAME_VALUE_MIN
    if layer == "dust":
        return a >= FX_DUST_ALPHA_COVERED
    return a >= FX_ALPHA_COVERED


def fx_is_saturated(r: int, g: int, b: int) -> bool:
    """PartParityFxRules.IsSaturated: a clipped channel (colour and brightness skip the pixel)."""
    return r >= FX_SATURATED_VALUE or g >= FX_SATURATED_VALUE or b >= FX_SATURATED_VALUE


def fx_luminance(r: int, g: int, b: int) -> float:
    """PartParityFxRules.Luminance: Rec. 709 over the 8-bit colour."""
    wr, wg, wb = FX_LUMINANCE_WEIGHTS
    return wr * r + wg * g + wb * b


def fx_reason(route: str, view: str, layer: str, reason: str) -> str:
    """PartParityFxRules.FormatReason: ``<route>:<view>:<layer>:<reason>``."""
    return "%s:%s:%s:%s" % (route or "", view or "", layer or "", reason or "")


# ---------------------------------------------------------------------------
# The P9 burst and dust contract (design Appendix G, piece X1), mirrored from
# PartParityFxRules.Burst.cs, PartParityJson.cs and TestCommandPartParitySweep.cs
# (PartParitySourceSyncTests' test_the_burst_* cells). Every constant the burst measures
# (X3) and the burst judge (X5) read lives here, so neither adds a mirrored literal.
# ---------------------------------------------------------------------------

# Families (G.7 order) and the fx= words (each selects its own family).
BUILT_FAMILIES: Tuple[str, ...] = ("explode", "vessel-explode", "burst-custom", "decouple", "dust")
BURST_FAMILIES: Tuple[str, ...] = ("explode", "vessel-explode", "burst-custom", "decouple")
DUST_FAMILIES: Tuple[str, ...] = ("dust",)
FX_BURST_ARG_WORDS: Tuple[str, ...] = ("explode", "vessel-explode", "burst-custom", "decouple")
FX_DUST_ARG_WORDS: Tuple[str, ...] = ("dust",)
# Every word an fx= csv may name (KnownArgWords); fx=all stays FX_ARG_WORDS (P8).
FX_KNOWN_ARG_WORDS: Tuple[str, ...] = FX_ARG_KNOWN_WORDS + FX_BURST_ARG_WORDS + FX_DUST_ARG_WORDS

# State words; a stack is vessel-explode-x<n>, a custom explosion custom-l<L>.
BUILT_STATES: Tuple[str, ...] = (
    "explode", "decouple", "joint-break", "dust-low", "dust-high", "dust-water",
)
STATE_VESSEL_EXPLODE_PREFIX = "vessel-explode-x"
STATE_CUSTOM_EXPLOSION_PREFIX = "custom-l"
# The dust run's context (not a P6 context: KNOWN_CONTEXTS does not hold it) and the burst one.
CONTEXT_GROUND = "ground"
CONTEXT_BURST = CONTEXT_AIR
# Every context a contexts= csv may name (TestCommandPartParitySweep.KnownRunContexts).
KNOWN_RUN_CONTEXTS: Tuple[str, ...] = KNOWN_CONTEXTS + (CONTEXT_GROUND,)

# The ground context's slots (G.2.2): heights as fractions of each part's maxDistance.
SURFACE_SLOT_TERRAIN = "terrain"
SURFACE_SLOT_WATER = "water"
DUST_SLOT_STATES: Tuple[str, ...] = ("dust-low", "dust-high", "dust-water")
DUST_SLOT_SURFACES: Tuple[str, ...] = (SURFACE_SLOT_TERRAIN, SURFACE_SLOT_TERRAIN, SURFACE_SLOT_WATER)
DUST_SLOT_FRACTIONS: Tuple[float, ...] = (0.2, 0.7, 0.4)
DUST_ABOVE_REACH_FRACTION = 1.2
# ModuleSurfaceFX's stock field defaults and the pad's FX tag.
SURFACE_FX_DEFAULT_THRUST_PROVIDER_MODULE_INDEX = -1
SURFACE_FX_DEFAULT_FX_MAX = 1.0
SURFACE_FX_DEFAULT_MAX_DISTANCE_M = 50.0
SURFACE_FX_DEFAULT_FALLOFF = 2.0
LAUNCHPAD_FX_TAG = "LaunchpadFX"
DUST_SURFACES: Tuple[str, ...] = ("terrain", "water", "launchpad", "none")
DUST_SURFACE_NONE = "none"

# Part facts (stock's Part / ModuleDecouplerBase field defaults).
DEFAULT_EXPLOSION_POTENTIAL = 0.5
DEFAULT_DECOUPLE_FX_GROUP = "decouple"

# The burst subjects (G.2.1, G.5).
VESSEL_EXPLODE_STACK_PARTS: Tuple[str, ...] = ("fuelTank", "fuelTankSmallFlat")
VESSEL_EXPLODE_STACK_SIZES: Tuple[int, ...] = (1, 2, 3, 6)
CUSTOM_EXPLOSION_LENGTHS_M: Tuple[float, ...] = (1.0, 5.0, 10.0, 15.0, 20.0)
TERMINAL_EXPLOSION_LENGTH_DIVISOR_M = 20.0
BURST_CUSTOM_PART = "parsek.customExplosion"
JOINT_BREAK_PARTS: Tuple[str, ...] = ("fuelTank", "trussPiece1x")
STAND_IN_CUSTOM = "custom"

# The burst window, bins and trials (G.2.1).
BURST_WINDOW_S = 4.0
DECOUPLE_BURST_WINDOW_S = 2.0
BURST_BIN_S = 0.25
BURST_TRIALS = 4
# PartParityFxRules.BurstRealVsRealTrials: ctl-burst-real-vs-real's trials, four a side.
BURST_REAL_VS_REAL_TRIALS = 2 * BURST_TRIALS
BURST_TRIAL_SPACING_M = 40.0
BURST_GHOST_SEPARATION_M = 20.0
FXMONGER_MERGE_DISTANCE_M = 10.0
BURST_TAG_RADIUS_M = 10.0

# Views and layers (G.2.1, G.2.2).
BURST_VIEWS: Tuple[str, ...] = ("burst-side", "burst-top", "burst-far")
DUST_VIEWS: Tuple[str, ...] = ("dust-side", "dust-top", "dust-far")
DUST_AXIS_VIEW = "dust-top"
LAYER_DUST = "dust"
BURST_LAYERS: Tuple[str, ...] = ("flame", "smoke")

# The measures (G.3), their reasons and lines.
BURST_MEASURES: Tuple[str, ...] = (
    "presence", "onset", "peak-time", "duration", "peak-area", "radius", "centroid-offset",
    "colour", "brightness", "smoke", "schedule",
)
DUST_MEASURES: Tuple[str, ...] = (
    "presence", "origin", "lateral", "length", "width", "cross-section", "colour", "brightness",
)
BURST_REASON_MISSING = "burst-missing"
BURST_REASON_EXTRA = "burst-extra"
DUST_REASON_MISSING = "dust-missing"
DUST_REASON_EXTRA_PREFIX = "dust-extra:"
# The G.3 lines (starting guesses). Bin deltas fail over their fail line and warn at or over
# their warn line; the rest fail / warn outside their band or over their line.
BURST_THRESHOLDS: Dict[str, float] = {
    "burstOnsetFailBins": 1, "burstPeakTimeFailBins": 2, "burstPeakTimeWarnBins": 1,
    "burstDurationFailFraction": 0.40, "burstDurationWarnFraction": 0.20,
    "burstPeakAreaFailMin": 0.6, "burstPeakAreaFailMax": 1.6,
    "burstPeakAreaWarnMin": 0.8, "burstPeakAreaWarnMax": 1.25,
    "burstRadiusPercentile": 0.95,
    "burstRadiusFailMin": 0.7, "burstRadiusFailMax": 1.4,
    "burstRadiusWarnMin": 0.85, "burstRadiusWarnMax": 1.18,
    "burstCentroidOffsetFail": 0.5, "burstCentroidOffsetWarn": 0.15,
    "burstSchedulePositionToleranceM": 1.0, "burstSchedulePowerEpsilon": 0.0001,
}
LEVEL_OK = "ok"
LEVEL_WARN = "warn"
LEVEL_FAIL = "fail"
BUILT_EXCLUSION_REASONS: Tuple[str, ...] = (
    "decouple-no-fx-group", "dust-no-thrust-provider", "burst-subject-absent",
)

# The controls (G.4).
BURST_CONTROL_PARTS: Tuple[str, ...] = ("fuelTank", "fuelTankSmallFlat")
DUST_CONTROL_PARTS: Tuple[str, ...] = ("liquidEngine2.v2",)
DUST_ABOVE_REACH_GHOST_JUDGED = True
BURST_LATE_CONTROL_S = 0.5
BURST_SHIFT_CONTROL_M = 3.0
BURST_POWER_CONTROL_INDEX_STEP = 1
# PartParityFxRules.BurstPeakPlateauFraction: the peak is the centre of the bins within this
# fraction of the largest envelope; the peak colour is pooled over them.
BURST_PEAK_PLATEAU_FRACTION = 0.10

# The burst and dust sidecar blocks (PartParityJson), every key always written.
BURST_KEYS: Tuple[str, ...] = (
    "family", "module", "moduleIndex", "potential", "stackSize", "standIn", "lengthM", "fxGroup",
    "windowS", "binS", "bins", "trials", "samples", "trigger", "schedule", "scheduleCompare",
    "atlas", "views", "structure",
)
BURST_SIDE_KEYS: Tuple[str, ...] = ("real", "ghost")
BURST_TRIGGER_KEYS: Tuple[str, ...] = ("frame", "ut", "realTagged", "ghostTagged", "ghostEvent")
BURST_SCHEDULE_ENTRY_KEYS: Tuple[str, ...] = ("frame", "t", "offsetM", "power", "prefab", "index")
BURST_SCHEDULE_COMPARE_KEYS: Tuple[str, ...] = (
    "realCount", "ghostCount", "countDiffers", "indexDiffers", "powerDiffers", "maxOffsetDeltaM",
)
BURST_ATLAS_KEYS: Tuple[str, ...] = ("file", "rows", "views", "bins", "tile")
BURST_VIEW_KEYS: Tuple[str, ...] = (
    "view", "layer", "width", "height", "source", "real", "ghost", "compare", "splitHalf",
)
BURST_SOURCE_KEYS: Tuple[str, ...] = ("realPx", "ghostPx", "diameterPx")
BURST_SIDE_MEASURE_KEYS: Tuple[str, ...] = ("bins", "onsetBin", "peakBin", "lastCoreBin", "peakCorePx")
BURST_BIN_MEASURE_KEYS: Tuple[str, ...] = (
    "corePx", "envelopePx", "saturatedPx", "coreCentroid", "radiusPx", "meanColor", "chromaticity",
    "luminance", "hueHistogram",
)
BURST_COMPARE_KEYS: Tuple[str, ...] = (
    "presence", "onsetDeltaBins", "peakTimeDeltaBins", "durationDelta", "peakAreaRatio", "radiusRatio",
    "centroidOffset", "chromaDistance", "hueL1", "brightnessRatio", "chromaDistanceMean", "hueL1Mean",
)
BURST_HALF_KEYS: Tuple[str, ...] = ("trials", "samples", "real", "ghost", "compare")
BURST_ATLAS_ROWS: Tuple[str, ...] = ("real-flame", "ghost-flame", "real-smoke", "ghost-smoke")
DUST_KEYS: Tuple[str, ...] = (
    "family", "module", "moduleIndex", "engineModule", "engineModuleIndex", "surface", "slotFraction",
    "heightM", "maxDistanceM", "falloff", "fxMax", "throttle", "drive", "warmupS", "plateau", "hold",
    "samples", "raycast", "framing", "layers", "atlas", "views", "structure",
)
DUST_RAYCAST_KEYS: Tuple[str, ...] = (
    "surface", "hits", "misses", "distanceM", "scaledFx", "pointM", "normal", "samples",
)
DUST_RAYCAST_SAMPLE_KEYS: Tuple[str, ...] = ("hit", "surface", "distanceM", "scaledFx")
DUST_ATLAS_ROWS: Tuple[str, ...] = ("real-dust", "ghost-dust", "real-flame", "ghost-flame")
BURST_ATLAS_SUFFIX = ".burst.png"
DUST_ATLAS_SUFFIX = ".dust.png"


def is_burst_family(family: Optional[str]) -> bool:
    return family in BURST_FAMILIES


def is_dust_family(family: Optional[str]) -> bool:
    return family in DUST_FAMILIES


def vessel_explode_state(parts: int) -> str:
    """PartParityFxRules.VesselExplodeState."""
    return "%s%d" % (STATE_VESSEL_EXPLODE_PREFIX, parts)


def burst_window_for(family: Optional[str]) -> float:
    """PartParityFxRules.BurstWindowFor: 2 s for a decouple case, 4 s for every other burst."""
    return DECOUPLE_BURST_WINDOW_S if family == "decouple" else BURST_WINDOW_S


def burst_bin_count(window_s: float) -> int:
    """PartParityFxRules.BurstBinCount: 16 bins for 4 s, 8 for 2 s."""
    if window_s is None or window_s != window_s or window_s <= 0.0:
        return 0
    return int(round(window_s / BURST_BIN_S))


def burst_bin_index(t: float, window_s: float) -> int:
    """PartParityFxRules.BurstBinIndex: floor(t / 0.25), -1 before the trigger or past the window."""
    bins = burst_bin_count(window_s)
    if t is None or t != t or t < 0.0 or bins == 0:
        return -1
    b = int(math.floor(t / BURST_BIN_S))
    return b if b < bins else -1


def burst_trial_count(case_id: Optional[str]) -> int:
    """PartParityBurstPlan.BurstTrialCount: BURST_REAL_VS_REAL_TRIALS for ctl-burst-real-vs-real,
    BURST_TRIALS for every other burst case and control."""
    return BURST_REAL_VS_REAL_TRIALS if case_id == "ctl-burst-real-vs-real" else BURST_TRIALS


def is_even_trial(trial: int) -> bool:
    """PartParityFxRules.IsEvenTrial: trials 1 and 3 (0-based 0, 2) are the even half."""
    return trial % 2 == 0


def terminal_explosion_power(length_m: Optional[float]) -> float:
    """PartParityFxRules.TerminalExplosionPower: Clamp01(length / 20)."""
    if length_m is None or length_m != length_m:
        return 0.0
    return min(1.0, max(0.0, length_m / TERMINAL_EXPLOSION_LENGTH_DIVISOR_M))


def fxmonger_prefab_index(power: Optional[float], prefab_count: int) -> int:
    """PartParityFxRules.FxMongerPrefabIndex: (int)(Clamp01(power) * (n - 1)), -1 with no prefab."""
    if prefab_count <= 0 or power is None or power != power:
        return -1
    return int(min(1.0, max(0.0, power)) * (prefab_count - 1))


def stock_surface_fx_scale(thrust_fraction: float, fx_max: float, distance_m: float,
                           max_distance_m: float, falloff: float) -> float:
    """PartParityFxRules.StockSurfaceFxScale: thrust / maxThrust * fxMax * (1 - d / maxDistance)^falloff."""
    vals = (thrust_fraction, fx_max, distance_m, max_distance_m, falloff)
    if any(v is None or v != v for v in vals) or max_distance_m <= 0.0 \
            or distance_m < 0.0 or distance_m >= max_distance_m:
        return 0.0
    return thrust_fraction * fx_max * math.pow(1.0 - distance_m / max_distance_m, falloff)


def dust_extra_reason(surface: Optional[str]) -> str:
    """PartParityFxRules.DustExtraReason: ``dust-extra:<surface>``."""
    return DUST_REASON_EXTRA_PREFIX + (surface or DUST_SURFACE_NONE)


def _burst_band(v: float, fail_min: float, fail_max: float, warn_min: float, warn_max: float) -> str:
    if v < fail_min or v > fail_max:
        return LEVEL_FAIL
    if v < warn_min or v > warn_max:
        return LEVEL_WARN
    return LEVEL_OK


def burst_measure_level(measure: str, value: Optional[float]) -> Optional[str]:
    """PartParityFxRules.BurstMeasureLevel: the G.3 line of one numeric burst measure (``ok`` /
    ``warn`` / ``fail``), None for a measure with no numeric line or an undefined value."""
    if value is None or value != value or value in (float("inf"), float("-inf")):
        return None
    t = BURST_THRESHOLDS
    a = abs(value)
    if measure == "onset":
        return LEVEL_FAIL if a > t["burstOnsetFailBins"] else LEVEL_OK
    if measure == "peak-time":
        if a > t["burstPeakTimeFailBins"]:
            return LEVEL_FAIL
        return LEVEL_WARN if a >= t["burstPeakTimeWarnBins"] else LEVEL_OK
    if measure == "duration":
        if a > t["burstDurationFailFraction"]:
            return LEVEL_FAIL
        return LEVEL_WARN if a > t["burstDurationWarnFraction"] else LEVEL_OK
    if measure == "peak-area":
        return _burst_band(value, t["burstPeakAreaFailMin"], t["burstPeakAreaFailMax"],
                           t["burstPeakAreaWarnMin"], t["burstPeakAreaWarnMax"])
    if measure == "radius":
        return _burst_band(value, t["burstRadiusFailMin"], t["burstRadiusFailMax"],
                           t["burstRadiusWarnMin"], t["burstRadiusWarnMax"])
    if measure == "centroid-offset":
        if a > t["burstCentroidOffsetFail"]:
            return LEVEL_FAIL
        return LEVEL_WARN if a > t["burstCentroidOffsetWarn"] else LEVEL_OK
    if measure == "brightness":
        return (LEVEL_WARN if value < FX_THRESHOLDS["brightnessWarnMin"]
                or value > FX_THRESHOLDS["brightnessWarnMax"] else LEVEL_OK)
    return None


def burst_colour_level(chroma_distance: Optional[float], hue_l1: Optional[float]) -> Optional[str]:
    """PartParityFxRules.BurstColourLevel: E.4's colour lines over a burst (either undefined
    value reads as unmeasured)."""
    c = chroma_distance is not None and chroma_distance == chroma_distance
    h = hue_l1 is not None and hue_l1 == hue_l1
    if not c and not h:
        return None
    t = FX_THRESHOLDS
    if (c and chroma_distance > t["chromaFail"]) or (h and hue_l1 > t["hueL1Fail"]):
        return LEVEL_FAIL
    if ((c and chroma_distance > t["colourWarnFraction"] * t["chromaFail"])
            or (h and hue_l1 > t["colourWarnFraction"] * t["hueL1Fail"])):
        return LEVEL_WARN
    return LEVEL_OK


# ---------------------------------------------------------------------------
# The P7 motion contract (Appendix H; PartParityMotionRules.cs, PartParityJson.cs,
# mirrored by PartParitySourceSyncTests.test_the_motion_* cells). Every constant the
# motion judge (M4) reads lives here, and the timing measures of H.1 are recomputed
# from a sidecar's per-frame arrays by ``motion_timing`` exactly as the C# writes them.
# ---------------------------------------------------------------------------

# Families (H.1 table order); the motion= words; the last two families are reading-only.
MOTION_FAMILIES: Tuple[str, ...] = (
    "deployable", "gear", "ladder", "animation-group", "cargo-bay", "animate-generic",
    "airbrake", "parachute", "robotics", "control-surface", "mod-deploy", "module-pose", "light", "cabin-light",
)
MOTION_ARG_WORDS: Tuple[str, ...] = MOTION_FAMILIES[:12]
MOTION_ARG_LIGHT = "light"
MOTION_ARG_KNOWN_WORDS: Tuple[str, ...] = MOTION_ARG_WORDS + (MOTION_ARG_LIGHT,)
MOTION_ARG_ALL = "all"
MOTION_KINDS: Tuple[str, ...] = ("clip", "servo", "surface", "canopy", "fade", "pose")
MOTION_KIND_SERVO = "servo"
MOTION_STATE_PREFIX = "motion-"
MOTION_STATES: Tuple[str, ...] = (
    "motion-deployed", "motion-open", "motion-semi", "motion-full", "motion-swept", "motion-lit",
)
CONTEXT_RADIAL = "radial"
MOTION_ORBIT_CONTEXTS: Tuple[str, ...] = (CONTEXT_ALONE, CONTEXT_RADIAL)
MOTION_RADIAL_FILLER_PART = "fuelTankSmallFlat"
# The servo modules the robotic poll reads, and the rotor P7 excludes.
MOTION_SERVO_MODULES: Tuple[str, ...] = (
    "ModuleRoboticServoHinge", "ModuleRoboticRotationServo", "ModuleRoboticServoPiston",
)
MOTION_ROTOR_MODULE = "ModuleRoboticServoRotor"
MOTION_EXCLUSION_REASONS: Tuple[str, ...] = (
    "motion-physics", "light-fade", "synthesized-from-trajectory", "loop-phase", "ground-scan",
    "rotor-spin-not-primed", "not-polled",
    "ground-deploy", "no-pose", "fairing-bay", "bay-deploy-not-animated", "no-animation", "auto-deploy",
    "no-control", "no-press",
)
MOTION_COUNTS_LITERAL = "motion cases:"

# The frame schedule (H.2, PartParityMotionRules.PlanFrameTargets).
MOTION_MIN_PREDICTED_S = 0.25
MOTION_MAX_PREDICTED_S = 30.0
MOTION_DEFAULT_FRAMES = 8
MOTION_MIN_FRAMES_PER_MOTION = 4
MOTION_MAX_FRAMES_PER_MOTION = 16
MOTION_DOUBLING_BLOCK_MOTIONS = 4
MOTION_WINDOW_PAD_S = 0.5
MOTION_WINDOW_CAP_S = 40.0
MOTION_SERVO_STOP_HOLD_S = 0.25
MOTION_SCOUT_STEP_S = 0.05
MOTION_SCOUT_MERGE_EPSILON_S = 1e-9
MOTION_FRAMING_GROW_FRACTION = 0.2
MOTION_TILE_PX = 256
MOTION_DEFAULT_VIEWS: Tuple[str, ...] = ("side-a", "side-b")
MOTION_SERVO_SWEEP_DEG = 45.0
MOTION_PISTON_SWEEP_FRACTION = 0.5

# Progress (H.1).
MOTION_TRANSFORM_STILL_DEG = 0.5
MOTION_TRANSFORM_STILL_M = 0.001
MOTION_TRANSFORM_STILL_SCALE = 0.001
MOTION_CHANNELS: Tuple[str, ...] = ("position", "rotation", "scale")
MOTION_CROSSING_LEVELS: Tuple[float, ...] = (0.02, 0.10, 0.50, 0.90, 0.98)
MOTION_SHAPE_BAND_LOW = 0.05
MOTION_SHAPE_BAND_HIGH = 0.95
MOTION_MATCH_JUMP_MAX = 0.25
MOTION_SCOUT_RENDER_TOLERANCE = 1e-4

# Flags (H.1, H.2) and their thresholds.
MOTION_SNAP_LOW = 0.1
MOTION_SNAP_HIGH = 0.9
MOTION_SNAP_REAL_MIN_FRAMES = 3
MOTION_STEP_REAL_RISE = 0.05
MOTION_STEP_STILL_EPSILON = 1e-4
MOTION_STEP_MIN_HOLDS = 2
MOTION_STEP_HOLD_LOW = 0.02
MOTION_STEP_HOLD_HIGH = 0.98
MOTION_NOT_MODELLED_REAL = 0.9
MOTION_NOT_MODELLED_GHOST = 0.1
FLAG_MOTION_SNAP = "motion-snap"
FLAG_MOTION_STEPPED = "motion-stepped"
FLAG_MOTION_NOT_MODELLED = "motion-not-modelled"
FLAG_MOTION_WINDOW_CAPPED = "motion-window-capped"
FLAG_MOTION_CLIPPED_AT_BORDER = "motion-clipped-at-border"
FLAG_FRAME_JITTER_PREFIX = "frame-jitter:"
FLAG_MOTION_NO_MATCH = "no-match"
FLAG_SCOUT_RENDER_DISAGREE = "scout-render-disagree"
FLAG_TRAVEL_DIFFERS = "travel-differs"
FLAG_PROGRESS_DISAGREE = "progress-disagree"

# Verdict thresholds (H.3; starting guesses, re-pinned from the reading runs).
MOTION_LAG_FAIL_MIN_S = 0.5
MOTION_LAG_FAIL_REAL_FRACTION = 0.25
MOTION_DURATION_RATIO_FAIL_MIN = 0.6
MOTION_DURATION_RATIO_FAIL_MAX = 1.67
MOTION_CURVE_SHAPE_FAIL = 0.30
MOTION_SERVO_ANGLE_FAIL_MIN_DEG = 5.0
MOTION_SERVO_ANGLE_FAIL_SWEEP_FRACTION = 0.15
MOTION_DURATION_RATIO_WARN_MIN = 0.8
MOTION_DURATION_RATIO_WARN_MAX = 1.25
MOTION_WARN_FRACTION = 0.5
MOTION_MIN_FRAMES = 5
MOTION_REAL_REACHED_PROGRESS = 0.9
MOTION_TRAVEL_DIFFERS_MIN = 0.9
MOTION_TRAVEL_DIFFERS_MAX = 1.1
MOTION_PROGRESS_DISAGREE_FRAMES = 2

# The motion controls (H.3): subjects and the judges' lines.
MOTION_CONTROL_PART = "longAntenna"
MOTION_CONTROL_SLOW_PART = "airbrake1"
MOTION_CONTROL_AIR_PART = "parachuteSingle"
MOTION_LATE_SHIFT_S = 1.0
MOTION_SLOW_CLIP_FACTOR = 2.0
MOTION_REAL_VS_REAL_LAG_MOTION_FRACTION = 0.02
MOTION_REAL_VS_REAL_DURATION_TOLERANCE = 0.05
MOTION_REAL_VS_REAL_CURVE_SHAPE_MAX = 0.05
MOTION_SLOW_RATIO_MIN = 1.9
MOTION_SLOW_RATIO_MAX = 2.1
MOTION_LATE_LAG_MIN = 0.98
MOTION_LATE_LAG_MAX = 1.02
MOTION_LATE_DURATION_TOLERANCE = 0.02

# Files and the sidecar's motion blocks (PartParityJson.cs; every key always written).
MOTION_ATLAS_SUFFIX = ".motion.png"
MOTION_KEYS: Tuple[str, ...] = (
    "family", "kind", "module", "moduleIndex", "pressUT", "predictedS", "ghostClipS",
    "eventDelayS", "ghostStartDelayS", "framesPerMotion", "window", "scout", "frames",
    "transforms", "timing",
)
MOTION_WINDOW_KEYS: Tuple[str, ...] = ("endS", "spacingS", "capped")
MOTION_SCOUT_KEYS: Tuple[str, ...] = ("stepS", "s", "progress")
MOTION_FRAME_KEYS: Tuple[str, ...] = (
    "k", "targetS", "realS", "ut", "realClock", "ghostClock", "realProgress", "ghostProgress",
    "matchedS", "matchedProgress", "imgProgress", "views", "flags",
)
MOTION_FRAME_VIEW_KEYS: Tuple[str, ...] = ("view", "same", "matched")
MOTION_TRANSFORM_KEYS: Tuple[str, ...] = ("path", "channel", "travelReal", "travelGhost", "real", "ghost")
MOTION_TIMING_KEYS: Tuple[str, ...] = (
    "real", "ghost", "lagS", "onsetLagS", "endLagS", "durationRatio", "curveShapeDev",
    "staggerDev", "travelRatio", "angleMaxDevDeg", "flags",
)
MOTION_CROSSING_KEYS: Tuple[str, ...] = ("t02", "t10", "t50", "t90", "t98")
MOTION_ATLAS_KEYS: Tuple[str, ...] = ("file", "tile", "rows", "cols")
MOTION_ROW_REAL = "real"
MOTION_ROW_GHOST = "ghost"
MOTION_ROW_GHOST_MATCHED = "ghost-matched"
# The timing keys motion_timing recomputes as numbers (every key but the crossings and flags).
MOTION_TIMING_NUMBER_KEYS: Tuple[str, ...] = MOTION_TIMING_KEYS[2:-1]

# The motion judge (H.3, piece M4); Python-only words except where noted.
MOTION_CONTROL_IDS: Tuple[str, ...] = (
    CONTROL_MOTION_REAL_VS_REAL, CONTROL_MOTION_GHOST_SLOW, CONTROL_MOTION_GHOST_LATE,
    CONTROL_MOTION_REAL_VS_REAL_AIR,
)
MOTION_REAL_VS_REAL_CONTROL_IDS: Tuple[str, ...] = (CONTROL_MOTION_REAL_VS_REAL,
                                                    CONTROL_MOTION_REAL_VS_REAL_AIR)
# The slow and late controls judge an altered route against the same subject's normal one:
# the control's own sidecar is the altered route, ``<controlId>--normal`` the normal route
# over the same real frames (H.3).
MOTION_CONTROLS_WITH_NORMAL: Tuple[str, ...] = (CONTROL_MOTION_GHOST_SLOW, CONTROL_MOTION_GHOST_LATE)
MOTION_CONTROL_NORMAL_SUFFIX = "--normal"
# The two families P6 has no end state for: their last frame is judged by the P6 rules (H.3).
MOTION_LAST_FRAME_JUDGED_FAMILIES: Tuple[str, ...] = ("robotics", "control-surface")
# PartParitySweepPlan.RealVsRealColorNoisePx / RealVsRealColorTotalPx: the real-vs-real
# allowance of 4.5, the largest patch and all pixels of a view.
REAL_VS_REAL_COLOR_NOISE_PX = 8
REAL_VS_REAL_COLOR_TOTAL_PX = 64
# The id suffix the instrument check lists a motion atlas recompute under.
MOTION_RECOMPUTE_ID_SUFFIX = ".motion"


def is_motion_state(state: Optional[str]) -> bool:
    """PartParityMotionRules.IsMotionState: a ``motion-`` word (any tiebreak suffix)."""
    return isinstance(state, str) and state.startswith(MOTION_STATE_PREFIX)


def motion_atlas_rows(views: Sequence[str], matched: bool = True) -> Tuple[str, ...]:
    """PartParityJson.MotionAtlasRows: per view ``real:<view>``, ``ghost:<view>`` and, when
    ``matched``, ``ghost-matched:<view>``."""
    rows: List[str] = []
    for v in views or ():
        rows.append("%s:%s" % (MOTION_ROW_REAL, v))
        rows.append("%s:%s" % (MOTION_ROW_GHOST, v))
        if matched:
            rows.append("%s:%s" % (MOTION_ROW_GHOST_MATCHED, v))
    return tuple(rows)


def motion_block(sidecar: Optional[Dict]) -> Optional[Dict]:
    """The sidecar's ``motion`` block, or None for every other case."""
    block = sidecar.get("motion") if isinstance(sidecar, dict) else None
    return block if isinstance(block, dict) else None


# ----- the frame schedule (PartParityMotionRules) -----

def _finite(v: Any) -> bool:
    return isinstance(v, (int, float)) and not isinstance(v, bool) and math.isfinite(v)


def clamp_predicted_seconds(t: Any) -> float:
    """ClampPredictedSeconds: T in [0.25, 30] s; not a finite positive time reads 30."""
    if not _finite(t) or t <= 0.0:
        return MOTION_MAX_PREDICTED_S
    return min(max(float(t), MOTION_MIN_PREDICTED_S), MOTION_MAX_PREDICTED_S)


def motion_spacing_seconds(predicted_s: Any, frames_per_motion: int) -> float:
    """SpacingSeconds: T / frames."""
    return clamp_predicted_seconds(predicted_s) / max(1, frames_per_motion)


def motion_frame_target_seconds(k: int, predicted_s: Any, frames_per_motion: int) -> float:
    """FrameTargetSeconds: k T / n for the first block of 4 n intervals, each further block
    at twice the previous block's spacing."""
    if k <= 0:
        return 0.0
    s = motion_spacing_seconds(predicted_s, frames_per_motion)
    block = MOTION_DOUBLING_BLOCK_MOTIONS * max(1, frames_per_motion)
    m = 0 if k <= block else (k - 1) // block
    return block * s * (2.0 ** m - 1.0) + (k - m * block) * s * 2.0 ** m


def _nonneg(v: Any) -> float:
    return float(v) if _finite(v) and v >= 0.0 else 0.0


def motion_window_end_seconds(real_done_s: Any, ghost_run_s: Any, control_extra_s: Any = 0.0) -> Tuple[float, bool]:
    """WindowEndSeconds: (end, capped)."""
    end = _nonneg(real_done_s) + _nonneg(ghost_run_s) + MOTION_WINDOW_PAD_S + _nonneg(control_extra_s)
    capped = end > MOTION_WINDOW_CAP_S
    return (MOTION_WINDOW_CAP_S if capped else end), capped


def plan_motion_frame_targets(predicted_s: Any, real_done_s: Any, ghost_run_s: Any,
                              control_extra_s: Any = 0.0,
                              frames_per_motion: int = MOTION_DEFAULT_FRAMES) -> Dict[str, Any]:
    """PlanFrameTargets: ``{"targetsS", "endS", "spacingS", "capped"}``."""
    end, capped = motion_window_end_seconds(real_done_s, ghost_run_s, control_extra_s)
    targets: List[float] = []
    k = 0
    while True:
        t = motion_frame_target_seconds(k, predicted_s, frames_per_motion)
        if t > end + 1e-9:
            break
        targets.append(t)
        k += 1
    return {"targetsS": targets, "endS": end,
            "spacingS": motion_spacing_seconds(predicted_s, frames_per_motion), "capped": capped}


def motion_frame_jitter_tag(target_s: float, actual_s: float, predicted_s: Any,
                            frames_per_motion: int = MOTION_DEFAULT_FRAMES) -> Optional[str]:
    """FrameJitterTag: ``frame-jitter:<ms>`` for a frame later than half a frame interval."""
    late = actual_s - target_s
    if not late > motion_spacing_seconds(predicted_s, frames_per_motion) / 2.0:
        return None
    ms = math.floor(late * 1000.0 + 0.5) if late >= 0 else -math.floor(-late * 1000.0 + 0.5)
    return FLAG_FRAME_JITTER_PREFIX + str(int(ms))


def motion_picture_progress(a: float, b: float) -> float:
    """PictureProgress: a / (a + b), 0 when both are 0."""
    total = a + b
    return a / total if total > 0 else 0.0


def motion_matched_offset(scout_s: Sequence[float], scout_p: Sequence[float], target: float) -> Optional[float]:
    """MatchedOffset (H.2 step 2): None when the ghost never reaches the target or the
    bracketing scout interval jumps more than MOTION_MATCH_JUMP_MAX."""
    if not scout_s or not scout_p or len(scout_s) != len(scout_p):
        return None
    if target <= 0.0:
        return scout_s[0]
    for k, p in enumerate(scout_p):
        if p < target:
            continue
        if k == 0:
            return scout_s[0]
        dp = p - scout_p[k - 1]
        if dp > MOTION_MATCH_JUMP_MAX:
            return None
        if target >= 1.0:
            return scout_s[k]
        return scout_s[k - 1] + (target - scout_p[k - 1]) * (scout_s[k] - scout_s[k - 1]) / dp
    return None


# ----- the timing measures (PartParityMotionRules.Timing), None for not measured -----

def motion_crossing(s: Sequence[float], p: Sequence[float], level: float) -> Optional[float]:
    """Crossing: the first time p reaches level, linear between the bracketing points."""
    if not s or not p or len(s) != len(p):
        return None
    for k, v in enumerate(p):
        if v is None or not v >= level:
            continue
        if k == 0:
            return s[0]
        if p[k - 1] is None or s[k] is None or s[k - 1] is None:
            return None
        return s[k - 1] + (level - p[k - 1]) * (s[k] - s[k - 1]) / (v - p[k - 1])
    return None


def motion_crossings(s: Sequence[float], p: Sequence[float]) -> List[Optional[float]]:
    return [motion_crossing(s, p, level) for level in MOTION_CROSSING_LEVELS]


def motion_interpolate(s: Sequence[float], p: Sequence[float], at: Optional[float]) -> Optional[float]:
    """Interpolate: linear between points, the end values outside them. A None is read as
    the C# NaN a sidecar writes as null: a comparison with it is false (a None offset stops
    the scan and its span is not positive, so the answer is ``p[k]``), and a None progress
    the interpolation reads makes the answer None."""
    if not s or not p or len(s) != len(p) or at is None:
        return None
    if s[0] is not None and at <= s[0]:
        return p[0]
    for k in range(1, len(s)):
        if s[k] is not None and at > s[k]:
            continue
        span = None if s[k] is None or s[k - 1] is None else s[k] - s[k - 1]
        if span is None or not span > 0:
            return p[k]
        if p[k - 1] is None or p[k] is None:
            return None
        return p[k - 1] + (at - s[k - 1]) * (p[k] - p[k - 1]) / span
    return p[-1]


def motion_shape_deviation(real_s: Sequence[float], real_p: Sequence[float], ghost_s: Sequence[float],
                           ghost_p: Sequence[float], lag_s: Optional[float]) -> Optional[float]:
    """ShapeDeviation: max |ghost(t + lag) - real(t)| over the real points inside the band.
    A None real point is outside the band and a None ghost value is skipped (C#: NaN
    compares false, and a NaN distance never replaces a measured one)."""
    if lag_s is None or real_s is None or real_p is None or len(real_s) != len(real_p):
        return None
    worst: Optional[float] = None
    for t, p in zip(real_s, real_p):
        if p is None or not (MOTION_SHAPE_BAND_LOW < p < MOTION_SHAPE_BAND_HIGH):
            continue
        g = None if t is None else motion_interpolate(ghost_s, ghost_p, t + lag_s)
        if g is None:
            continue
        d = abs(g - p)
        if worst is None or d > worst:
            worst = d
    return worst


def _motion_diff(a: Optional[float], b: Optional[float]) -> Optional[float]:
    return None if a is None or b is None else a - b


def _motion_ratio(num: Optional[float], den: Optional[float]) -> Optional[float]:
    return None if num is None or den is None or den <= 0 else num / den


def motion_not_modelled(real_p: Sequence[float], ghost_p: Sequence[float]) -> bool:
    """NotModelled: the real reaches 0.9 and the ghost never 0.1."""
    real_n = [v for v in real_p or () if v is not None]
    ghost_n = [v for v in ghost_p or () if v is not None]
    r = max(real_n) if real_n else None
    g = max(ghost_n) if ghost_n else None
    return r is not None and r >= MOTION_NOT_MODELLED_REAL and (g is None or g < MOTION_NOT_MODELLED_GHOST)


def motion_snapped(real_p: Sequence[float], ghost_p: Sequence[float]) -> bool:
    """Snapped: the ghost jumps under 0.1 -> over 0.9 between adjacent frames while the real
    takes 3 frames or more. A None value compares false (the C# NaN)."""
    if real_p is None or ghost_p is None or len(real_p) != len(ghost_p):
        return False
    high = next((k for k, v in enumerate(real_p) if v is not None and v > MOTION_SNAP_HIGH), -1)
    if high < 0:
        return False
    low = next((k for k in range(high - 1, -1, -1)
                if real_p[k] is not None and real_p[k] < MOTION_SNAP_LOW), -1)
    if low < 0 or high - low < MOTION_SNAP_REAL_MIN_FRAMES:
        return False
    return any(ghost_p[k] is not None and ghost_p[k + 1] is not None
               and ghost_p[k] < MOTION_SNAP_LOW and ghost_p[k + 1] > MOTION_SNAP_HIGH
               for k in range(len(ghost_p) - 1))


def motion_stepped(real_p: Sequence[float], ghost_p: Sequence[float]) -> bool:
    """Stepped: two or more separate holds of the ghost (still, inside the hold band) while
    the real rises more than 0.05 per frame. A pair with a None value is not still (the C#
    NaN compares false), so it ends a hold."""
    if real_p is None or ghost_p is None or len(real_p) != len(ghost_p):
        return False
    holds, in_hold = 0, False
    for k in range(len(ghost_p) - 1):
        known = None not in (ghost_p[k], ghost_p[k + 1], real_p[k], real_p[k + 1])
        still = (known and abs(ghost_p[k + 1] - ghost_p[k]) <= MOTION_STEP_STILL_EPSILON
                 and MOTION_STEP_HOLD_LOW < ghost_p[k] < MOTION_STEP_HOLD_HIGH
                 and real_p[k + 1] - real_p[k] > MOTION_STEP_REAL_RISE)
        if still and not in_hold:
            holds += 1
        in_hold = still
    return holds >= MOTION_STEP_MIN_HOLDS


def motion_max_abs_difference(a: Optional[Sequence[float]], b: Optional[Sequence[float]]) -> Optional[float]:
    """MaxAbsDifference over the points both carry (a None point is skipped)."""
    if a is None or b is None:
        return None
    worst: Optional[float] = None
    for x, y in zip(a, b):
        if x is None or y is None:
            continue
        d = abs(x - y)
        if worst is None or d > worst:
            worst = d
    return worst


def motion_series(block: Optional[Dict]) -> Optional[Dict[str, Any]]:
    """The per-frame arrays of a sidecar ``motion`` block, in the shape ``motion_timing``
    reads: realS / realProgress / ghostSameProgress from ``frames[]``, scoutS / scoutProgress
    from ``scout``, realClock / ghostClock (a servo only, else None) and the transforms."""
    if not isinstance(block, dict):
        return None
    frames = [f for f in _motion_list(block.get("frames")) if isinstance(f, dict)]
    scout = block.get("scout") if isinstance(block.get("scout"), dict) else {}
    servo = block.get("kind") == MOTION_KIND_SERVO
    # Numbers only (a non-number reads as the null C# writes for NaN), so a malformed block
    # measures as unmeasured instead of raising.
    return {
        "realS": [_num(f.get("realS")) for f in frames],
        "realProgress": [_num(f.get("realProgress")) for f in frames],
        "ghostSameProgress": [_num(f.get("ghostProgress")) for f in frames],
        "scoutS": _motion_nums(scout.get("s")),
        "scoutProgress": _motion_nums(scout.get("progress")),
        "realClock": [_num(f.get("realClock")) for f in frames] if servo else None,
        "ghostClock": [_num(f.get("ghostClock")) for f in frames] if servo else None,
        "transforms": [dict(t, real=_motion_nums(t.get("real")) if isinstance(t.get("real"), list) else None,
                            ghost=_motion_nums(t.get("ghost")) if isinstance(t.get("ghost"), list) else None,
                            travelReal=_num(t.get("travelReal")), travelGhost=_num(t.get("travelGhost")))
                       for t in _motion_list(block.get("transforms")) if isinstance(t, dict)],
    }


def motion_timing(series: Optional[Dict[str, Any]]) -> Optional[Dict[str, Any]]:
    """PartParityMotionRules.Timing over the per-frame arrays: a dict with every
    MOTION_TIMING_KEYS key (crossings as MOTION_CROSSING_KEYS dicts, flags in C# order),
    None for not measured. The instrument recompute compares it with the sidecar's
    ``timing`` block within RECOMPUTE_FLOAT_TOLERANCE."""
    if not isinstance(series, dict):
        return None
    rs, rp = series.get("realS") or [], series.get("realProgress") or []
    ss, sp = series.get("scoutS") or [], series.get("scoutProgress") or []
    real = motion_crossings(rs, rp)
    ghost = motion_crossings(ss, sp)
    lag = _motion_diff(ghost[2], real[2])
    out: Dict[str, Any] = {
        "real": dict(zip(MOTION_CROSSING_KEYS, real)),
        "ghost": dict(zip(MOTION_CROSSING_KEYS, ghost)),
        "lagS": lag,
        "onsetLagS": _motion_diff(ghost[0], real[0]),
        "endLagS": _motion_diff(ghost[4], real[4]),
        "durationRatio": _motion_ratio(_motion_diff(ghost[3], ghost[1]), _motion_diff(real[3], real[1])),
        "curveShapeDev": motion_shape_deviation(rs, rp, ss, sp, lag),
        "staggerDev": None,
        "travelRatio": None,
    }
    flags: List[str] = []
    for tr in series.get("transforms") or []:
        d = motion_shape_deviation(rs, tr.get("real"), ss, tr.get("ghost"), lag)
        if d is not None and (out["staggerDev"] is None or d > out["staggerDev"]):
            out["staggerDev"] = d
        r = _motion_ratio(tr.get("travelGhost"), tr.get("travelReal"))
        if r is not None and (out["travelRatio"] is None or abs(r - 1.0) > abs(out["travelRatio"] - 1.0)):
            out["travelRatio"] = r
    tr_ratio = out["travelRatio"]
    if tr_ratio is not None and (tr_ratio < MOTION_TRAVEL_DIFFERS_MIN or tr_ratio > MOTION_TRAVEL_DIFFERS_MAX):
        flags.append(FLAG_TRAVEL_DIFFERS)
    out["angleMaxDevDeg"] = motion_max_abs_difference(series.get("realClock"), series.get("ghostClock"))
    same = series.get("ghostSameProgress") or []
    if motion_not_modelled(rp, sp):
        flags.append(FLAG_MOTION_NOT_MODELLED)
    if motion_snapped(rp, same):
        flags.append(FLAG_MOTION_SNAP)
    if motion_stepped(rp, same):
        flags.append(FLAG_MOTION_STEPPED)
    out["flags"] = flags
    return out


def motion_real_duration(timing: Optional[Dict[str, Any]]) -> Optional[float]:
    """PartParityMotionTiming.RealDurationS: real t98 - t02."""
    real = timing.get("real") if isinstance(timing, dict) else None
    if not isinstance(real, dict):
        return None
    return _motion_diff(real.get("t98"), real.get("t02"))


def motion_lag_fails(lag_s: Optional[float], real_duration_s: Optional[float]) -> bool:
    """LagFails: |lagS| > max(0.5 s, 0.25 T_real)."""
    if lag_s is None:
        return False
    return abs(lag_s) > max(MOTION_LAG_FAIL_MIN_S, MOTION_LAG_FAIL_REAL_FRACTION * (real_duration_s or 0.0))


def motion_duration_fails(ratio: Optional[float]) -> bool:
    """DurationFails: outside [0.6, 1.67]."""
    return ratio is not None and (ratio < MOTION_DURATION_RATIO_FAIL_MIN or ratio > MOTION_DURATION_RATIO_FAIL_MAX)


def motion_progress_disagrees(pose_t50: Optional[float], picture_t50: Optional[float],
                              frame_interval_s: float) -> bool:
    """ProgressDisagrees: the two t50 more than two frame intervals apart."""
    return (pose_t50 is not None and picture_t50 is not None
            and abs(pose_t50 - picture_t50) > MOTION_PROGRESS_DISAGREE_FRAMES * frame_interval_s)


def motion_timing_diffs(recorded: Any, recomputed: Optional[Dict[str, Any]]) -> List[str]:
    """Where a sidecar's ``timing`` block differs from ``motion_timing`` (numbers within
    RECOMPUTE_FLOAT_TOLERANCE, None against null, flags exactly)."""
    if not isinstance(recorded, dict) or recomputed is None:
        return [] if recorded is None and recomputed is None else ["timing:missing"]
    out: List[str] = []

    def same(a: Any, b: Any) -> bool:
        if a is None or b is None:
            return a is None and b is None
        return _finite(a) and _finite(b) and abs(a - b) <= RECOMPUTE_FLOAT_TOLERANCE

    for side in ("real", "ghost"):
        rec = recorded.get(side) if isinstance(recorded.get(side), dict) else {}
        for key in MOTION_CROSSING_KEYS:
            if not same(rec.get(key), recomputed[side][key]):
                out.append("timing:%s.%s" % (side, key))
    for key in MOTION_TIMING_NUMBER_KEYS:
        if not same(recorded.get(key), recomputed[key]):
            out.append("timing:%s" % key)
    if list(recorded.get("flags") or []) != list(recomputed["flags"]):
        out.append("timing:flags")
    return out


# ---------------------------------------------------------------------------
# Verdict constants: the ONE place the thresholds live (design 6). Starting guesses,
# re-pinned after the first full reading run against the controls and a hand-checked
# sample; a re-pin is an edit here and needs no flight.
# ---------------------------------------------------------------------------

# A view fails when either largest shape blob (real-only or ghost-only, after the 1 px
# tolerance) exceeds this percentage of the projected shared box area...
SHAPE_BLOB_FAIL_PCT = 0.2
# ...or this many pixels, or when the largest blob of over-T colour pixels exceeds
# COLOR_BLOB_FAIL_PX.
SHAPE_BLOB_FAIL_PX = 64
# Re-pinned 64 -> 256 from the 2026-11-21 reading runs (PP-1 2306, PP-2 2317): one-pixel
# texture-seam lines on otherwise identical parts join into 68-200 px blobs, while every
# diagnosed colour defect was 2000 px or more and the wrong-skin control reads >= 28000.
COLOR_BLOB_FAIL_PX = 256
# warn at this fraction of every fail line.
WARN_FRACTION = 0.25

# The instrument check: every control plus this fraction of the part cases (at least
# one when any part case has an atlas), drawn by a generator seeded with the run id.
RECOMPUTE_SAMPLE_FRACTION = 0.02
# Float measures (centroid, iou) compare within this; every count compares exactly.
RECOMPUTE_FLOAT_TOLERANCE = 1e-9

VERDICT_PASS = "pass"
VERDICT_WARN = "warn"
VERDICT_FAIL = "fail"
VERDICT_ERROR = "error"
# An FX ENTRY nothing but presence was judged on (E.4, weak cores); never a case verdict.
VERDICT_SKIPPED = "skipped"
VERDICT_EMPTY = "empty"
VERDICTS: Tuple[str, ...] = (VERDICT_PASS, VERDICT_WARN, VERDICT_FAIL, VERDICT_ERROR)
_RANK = {VERDICT_PASS: 0, VERDICT_SKIPPED: 0, VERDICT_EMPTY: 0, VERDICT_WARN: 1, VERDICT_FAIL: 2, VERDICT_ERROR: 3}

# Row statuses (saveparse's vocabulary plus INVALID for the three instrument gates).
STATUS_PASS = "PASS"
STATUS_FAIL = "FAIL"
STATUS_REPORT = "REPORT"
STATUS_INVALID = "INVALID"
STATUS_SKIPPED = "SKIPPED"

# The verdict classes this row can drive (registered in hlib).
INVALID_CONTROLS_SUBKIND = "parity-controls"
INVALID_INSTRUMENT_SUBKIND = "parity-instrument"
INVALID_INCOMPLETE_SUBKIND = "parity-incomplete"
INVALID_HOST_DAMAGED_SUBKIND = "parity-host-damaged"
# Design D.6: more than half of one family's state cases could not be pressed or never
# reached the state, so that family's cases say nothing about its ghosts.
INVALID_STATE_PRESS_SUBKIND = "parity-state-press"
INVALID_SUBKINDS: Tuple[str, ...] = (
    INVALID_CONTROLS_SUBKIND, INVALID_INSTRUMENT_SUBKIND, INVALID_INCOMPLETE_SUBKIND,
    INVALID_HOST_DAMAGED_SUBKIND, INVALID_STATE_PRESS_SUBKIND,
)
PARSEK_FAIL_SUBKIND = "part-parity"

# The verifier's own output, written beside the sweep it judged.
VERDICTS_FILE = "partparity-verdicts.json"
VERDICTS_SCHEMA = "parsek-part-parity-verdicts/1"

# How many worst cases the summary line names.
WORST_CASES_IN_SUMMARY = 5

# ---------------------------------------------------------------------------
# The spec surface: [expectations.partParity].
# ---------------------------------------------------------------------------

PART_PARITY_BLOCK = "partParity"
PART_PARITY_BLOCK_KEYS: Tuple[str, ...] = ("gating",)

_LABEL_RE = re.compile(r"^[A-Za-z0-9._-]{1,96}$")


def sweep_labels(spec: Optional[Dict]) -> List[str]:
    """The labels the spec's ``PartParitySweep`` steps name, first-use order, each
    once. A label that is not a literal (a ``${...}`` substitution, a non-string) or
    falls outside the label alphabet is left out: the harvest moves directories by
    name, so it only ever touches a name the spec states verbatim."""
    labels: List[str] = []
    driver = (spec or {}).get("driver") or {}
    for step in driver.get("steps") or []:
        if not isinstance(step, dict) or step.get("cmd") != SWEEP_VERB:
            continue
        label = (step.get("args") or {}).get("label")
        if isinstance(label, str) and _LABEL_RE.match(label) and label not in labels \
                and label not in (".", ".."):
            labels.append(label)
    return labels


def declared_block(expectations: Optional[Dict]) -> Optional[Dict]:
    block = (expectations or {}).get(PART_PARITY_BLOCK)
    return block if isinstance(block, dict) else None


def gating_armed(expectations: Optional[Dict]) -> bool:
    """True iff ``[expectations.partParity] gating = true``. Arming is a per-scenario
    operator decision taken after a report-only reading run (the saveparse arming
    rule); the armed set is pinned by PARTPARITY_ARMED_SPECS in test_hlib.py."""
    block = declared_block(expectations)
    return bool(block) and block.get("gating") is True


def validate_part_parity_expectations(block: Any, steps: Optional[Sequence] = None) -> List[str]:
    """Pre-launch shape checks for ``[expectations.partParity]``. None (no block) is
    valid. ``steps`` is the driver's step list: a declared block with no
    PartParitySweep step has nothing to judge, so it is refused rather than reading
    as a SKIPPED row forever."""
    if block is None:
        return []
    prefix = "expectations.%s" % PART_PARITY_BLOCK
    if not isinstance(block, dict):
        return ["%s must be a table" % prefix]
    errors: List[str] = []
    for key in sorted(block):
        if key not in PART_PARITY_BLOCK_KEYS:
            errors.append("%s.%s is not a known key (known: %s)"
                          % (prefix, key, ", ".join(PART_PARITY_BLOCK_KEYS)))
    if "gating" in block and not isinstance(block.get("gating"), bool):
        errors.append("%s.gating must be a bool" % prefix)
    if steps is not None and not sweep_labels({"driver": {"steps": list(steps)}}):
        errors.append("%s is declared but no %s step names a literal label, so the row "
                      "would have nothing to judge" % (prefix, SWEEP_VERB))
    return errors


# ---------------------------------------------------------------------------
# P8 F4: the FX judge (design Appendix E.4 to E.6, "F4 as built"). Everything FX that
# decides lives in this block; the shared functions below call into it by name.
#
# Every FX measure is recomputable from the 8-bit FX atlas and the sidecar alone:
# fx_measure_tile / fx_compare transcribe PartParityFxMetrics.MeasureTile / Compare in the
# same order of operations, so an integer matches exactly and a float within 1e-9.
# ---------------------------------------------------------------------------

# A case judged reference-only (E.6): counted apart, never a fail, never gated.
VERDICT_REFERENCE = "reference"
# The route of an rcs case's ``ghost-all`` entries (the event-route ghost with every nozzle
# shown, R4): captured, measured and recomputed, never judged.
FX_ROUTE_ALL = "all"
FX_JUDGED_ROUTES: Tuple[str, ...] = (ROUTE_EVENT, ROUTE_START)
FX_ROUTE_ROW: Dict[str, str] = {ROUTE_EVENT: "ghost", ROUTE_START: "ghost-start",
                                FX_ROUTE_ALL: "ghost-all"}
FX_VIEW_AXIS = "fx-bottom"
# The views judged across the axis rather than along it: P8's bottom view and the dust run's
# straight-down view (G.2.2: the surface normal projects to a point there). P8 entries never
# name ``dust-top``, so a P8 measure reads exactly as before.
FX_AXIS_VIEWS: Tuple[str, ...] = (FX_VIEW_AXIS, DUST_AXIS_VIEW)
FX_LAYER_FLAME = "flame"
FX_LAYER_SMOKE = "smoke"
FX_FAMILY_PLUME = "plume"
FX_FAMILY_RCS = "rcs"
FX_FAMILY_LIGHT = "light"
# What a stochastic case did not measure, so a check did not run: its FX structure lists (the
# inventory raise), the bottom view's nozzle diameter (the cross-section offset), and a real
# side with no effect at all (nothing to compare). Each raises its case to at least ``warn``.
# So does a layer with a weak core (``fx-weak-core:<route>:<view>:<layer>:real=<n>,ghost=<n>``,
# ``fx_weak_core_flag``).
FLAG_FX_STRUCTURE_NOT_MEASURED = "fx-structure-not-measured"
FLAG_FX_NOZZLE_NOT_MEASURED = "fx-nozzle-not-measured"
FLAG_FX_NO_REAL_EFFECT = "fx-no-real-effect"
FLAG_FX_WEAK_CORE = "fx-weak-core"
# Findings the owner looked at and wants kept in sight until a todo settles them, whatever the
# case's verdict (``owner-flagged:<reason>``; it moves no verdict, no cap and no rule). Reason
# -> the OPEN todo that owns it. Empty since 2026-11-24: ``smoke-extra`` was the ghost's smoke
# riding the active vessel (GHOST-SMOKE-RIDES-ACTIVE-VESSEL, fixed); what is left of it is a puff
# either side draws now and then (PARTPARITY-ORBIT-SMOKE-PUFF-NOISE), noise, not an owner's finding.
FLAG_OWNER_FLAGGED_PREFIX = "owner-flagged:"
OWNER_FLAGGED_REASONS: Dict[str, str] = {}
# Flag kinds: the part of a flag before its first ``:``.
FX_FLAGS_RAISE_TO_WARN: Tuple[str, ...] = (
    FLAG_FX_STRUCTURE_NOT_MEASURED, FLAG_FX_NOZZLE_NOT_MEASURED, FLAG_FX_NO_REAL_EFFECT,
    FLAG_FX_WEAK_CORE)
# The family of each FX state word (PartParityFxRules.Enumerate).
FX_STATE_FAMILY: Dict[str, str] = {
    "burn-full": "plume", "burn-low": "plume", "main-full": "plume", "main-low": "plume",
    "rcs-fire": "rcs", "heat-medium": "heat", "heat-hot": "heat", "lit": "light"}
_TIEBREAK_RE = re.compile(r"-m\d+$")
REASON_FX_UNSETTLED = CAP_FX_UNSETTLED + ":capped at warn"
# Route, view, layer of one ``fx.views[]`` entry.
FxEntryKey = Tuple[str, str, str]
EVENT_ENGINE_IGNITED = "EngineIgnited"


def fx_block(sidecar: Optional[Dict]) -> Optional[Dict]:
    """The sidecar's ``fx`` block, or None (every non-FX case writes null)."""
    fx = sidecar.get("fx") if isinstance(sidecar, dict) else None
    return fx if isinstance(fx, dict) else None


def is_fx_stochastic(sidecar: Optional[Dict]) -> bool:
    """A plume or rcs case: the one kind whose FX entries are judged."""
    fx = fx_block(sidecar)
    return fx is not None and fx.get("family") in FX_STOCHASTIC_FAMILIES


def _fx_setup_fault(sidecar: Dict) -> bool:
    setup = sidecar.get("setup") if isinstance(sidecar.get("setup"), dict) else {}
    return is_setup_fault(setup.get("status"))


def fx_entries(sidecar: Optional[Dict]) -> List[Dict]:
    views = (fx_block(sidecar) or {}).get("views")
    return [v for v in views if isinstance(v, dict)] if isinstance(views, list) else []


def _fx_count(side: Any, key: str) -> int:
    return int(_num(side.get(key)) or 0) if isinstance(side, dict) else 0


def fx_real_effect(sidecar: Optional[Dict]) -> bool:
    """The real side drew something: some entry's real envelope is not empty."""
    return any(_fx_count(e.get("real"), "envelopePx") for e in fx_entries(sidecar))


# --- the measures (PartParityFxMetrics.cs) -----------------------------------------------

def fx_hue_bin(r: int, g: int, b: int) -> int:
    """PartParityFxMetrics.HueBin: integer arithmetic, -1 for a grey colour."""
    mx, mn = max(r, g, b), min(r, g, b)
    d = mx - mn
    if d <= 0:
        return -1
    if mx == r:
        hn = g - b
        if hn < 0:
            hn += 6 * d
    elif mx == g:
        hn = b - r + 2 * d
    else:
        hn = r - g + 4 * d
    return min(FX_HUE_BINS * hn // (6 * d), FX_HUE_BINS - 1)


FxAxis = Tuple[float, float, float, float]


def fx_axis(view: Any, axis: Any) -> Optional[FxAxis]:
    """PartParityFxMetrics.TryAxis: (ox, oy, ux, uy); None on the axis view or with no
    origin or a zero direction."""
    if view in FX_AXIS_VIEWS or not isinstance(axis, dict):
        return None
    origin, direction = axis.get("originPx"), axis.get("dirPx")
    if not (isinstance(origin, list) and len(origin) >= 2
            and isinstance(direction, list) and len(direction) >= 2):
        return None
    dx, dy = direction[0], direction[1]
    length = math.sqrt(dx * dx + dy * dy)
    if not length > 0.0 or math.isinf(length):
        return None
    return origin[0], origin[1], dx / length, dy / length


def _fx_along(cx: float, cy: float, a: FxAxis) -> float:
    return (cx - a[0]) * a[2] + (cy - a[1]) * a[3]


def _fx_across(cx: float, cy: float, a: FxAxis) -> float:
    return (cy - a[1]) * a[2] - (cx - a[0]) * a[3]


def _fx_pixel_mean(sx: int, sy: int, n: int) -> List[float]:
    return [(sx + 0.5 * n) / n, (sy + 0.5 * n) / n]


def _fx_core_direction(core: Sequence[Tuple[int, int]], centroid: Sequence[float],
                       a: FxAxis) -> Optional[float]:
    """PartParityFxMetrics.CoreDirectionDeg: the line from the centroid of the core's
    upstream half to that of its downstream half, against the axis, in degrees."""
    tc = _fx_along(centroid[0], centroid[1], a)
    up, down = [0, 0, 0], [0, 0, 0]
    for x, y in core:
        half = up if _fx_along(x + 0.5, y + 0.5, a) < tc else down
        half[0] += x
        half[1] += y
        half[2] += 1
    if not up[2] or not down[2]:
        return None
    pu, pd = _fx_pixel_mean(*up), _fx_pixel_mean(*down)
    dt = _fx_along(pd[0], pd[1], a) - _fx_along(pu[0], pu[1], a)
    ds = _fx_across(pd[0], pd[1], a) - _fx_across(pu[0], pu[1], a)
    return math.atan2(ds, dt) * 180.0 / math.pi


def fx_wrap_deg(d: float) -> float:
    """PartParityFxMetrics.WrapDeg: into (-180, 180]."""
    while d > 180.0:
        d -= 360.0
    while d <= -180.0:
        d += 360.0
    return d


@dataclass
class FxTile:
    """One recomputed FX tile: ``measures`` (every FX_SIDE_MEASURE_KEYS key), the core
    pixels, the core's direction, and what breaks the 8-bit tile rule (``problems``)."""
    measures: Dict[str, Any]
    core: frozenset
    direction: Optional[float]
    problems: List[str]


def fx_measure_tile(pixels: bytes, width: int, x0: int, y0: int, tile: int, n: int,
                    view: Any, axis: Any) -> FxTile:
    """PartParityFxMetrics.MeasureTile over the ``tile`` px square at (x0, y0) of an RGBA
    image ``width`` px wide. A pixel that breaks the tile rule (an alpha no sample count
    writes, a colour on an uncovered pixel) is a problem: the C# side cannot have
    written it."""
    a = fx_axis(view, axis)
    k_of = [fx_covered_samples(al, n) for al in range(256)]
    exact = [fx_tile_alpha(k_of[al], n) == al for al in range(256)]
    core_of = [fx_is_core(k, n) for k in k_of]
    problems: List[str] = []

    def problem(text: str) -> None:
        if len(problems) < 3:
            problems.append(text)

    core: List[Tuple[int, int]] = []
    env = sat = sx = sy = un = ur = ug = ub = 0
    bins = [[0, 0, 0] for _ in range(FX_HUE_BINS)]
    t_min = s_min = math.inf
    t_max = s_max = -math.inf
    for y in range(tile):
        start = ((y0 + y) * width + x0) * 4
        row = pixels[start:start + tile * 4]
        if len(row) != tile * 4:
            raise ValueError("fx atlas tile out of range at row %d" % (y0 + y))
        if not row.strip(b"\0"):
            continue
        for x in range(tile):
            i = x * 4
            al = row[i + 3]
            r, g, b = row[i], row[i + 1], row[i + 2]
            if not al:
                if r or g or b:
                    problem("colour on an uncovered pixel (%d, %d)" % (x, y))
                continue
            if not exact[al]:
                problem("alpha %d at (%d, %d) is no count of %d samples" % (al, x, y, n))
            k = k_of[al]
            if k <= 0:
                continue
            env += 1
            saturated = fx_is_saturated(r, g, b)
            if not saturated:
                h = fx_hue_bin(r, g, b)
                if h >= 0:
                    acc = bins[h]
                    acc[0] += r
                    acc[1] += g
                    acc[2] += b
            if a is not None:
                t, s = _fx_along(x + 0.5, y + 0.5, a), _fx_across(x + 0.5, y + 0.5, a)
                t_min, t_max = min(t_min, t), max(t_max, t)
                s_min, s_max = min(s_min, s), max(s_max, s)
            if not core_of[al]:
                continue
            core.append((x, y))
            sx += x
            sy += y
            if saturated:
                sat += 1
                continue
            un += 1
            ur += r
            ug += g
            ub += b
    m: Dict[str, Any] = {k: None for k in FX_SIDE_MEASURE_KEYS}
    m.update({"corePx": len(core), "envelopePx": env, "saturatedPx": sat})
    if core:
        m["coreCentroid"] = _fx_pixel_mean(sx, sy, len(core))
    if a is not None and env:
        m["originPx"], m["lengthPx"], m["widthPx"] = t_min, t_max - t_min, s_max - s_min
    direction = _fx_core_direction(core, m["coreCentroid"], a) if a is not None and core else None
    if un:
        m["meanColor"] = [ur / un, ug / un, ub / un]
        m["luminance"] = fx_luminance(ur, ug, ub) / un
        total = ur + ug + ub
        if total:
            m["chromaticity"] = [ur / total, ug / total]
    m["hueHistogram"] = [fx_luminance(*acc) for acc in bins]
    return FxTile(m, frozenset(core), direction, problems)


def _fx_ratio(num: Optional[float], den: Optional[float]) -> Optional[float]:
    return num / den if num is not None and den is not None and den > 0 else None


def fx_compare(view: Any, axis: Any, real: FxTile, ghost: FxTile) -> Dict[str, Optional[float]]:
    """PartParityFxMetrics.Compare: every FX_COMPARE_KEYS key, ghost minus real."""
    out: Dict[str, Optional[float]] = {k: None for k in FX_COMPARE_KEYS}
    r, g = real.measures, ghost.measures
    a = fx_axis(view, axis)
    rc, gc = r["coreCentroid"], g["coreCentroid"]
    if a is not None:
        if r["originPx"] is not None and g["originPx"] is not None:
            out["originDeltaPx"] = g["originPx"] - r["originPx"]
        out["lengthRatio"] = _fx_ratio(g["lengthPx"], r["lengthPx"])
        out["widthRatio"] = _fx_ratio(g["widthPx"], r["widthPx"])
        if rc is not None and gc is not None:
            out["lateralOffsetPx"] = _fx_across(gc[0], gc[1], a) - _fx_across(rc[0], rc[1], a)
        if real.direction is not None and ghost.direction is not None:
            out["directionDeg"] = fx_wrap_deg(ghost.direction - real.direction)
    elif view in FX_AXIS_VIEWS:
        if r["corePx"] > 0:
            out["crossSectionAreaRatio"] = g["corePx"] / r["corePx"]
        nozzle = axis.get("nozzleDiameterPx") if isinstance(axis, dict) else None
        if rc is not None and gc is not None and nozzle is not None and nozzle > 0:
            dx, dy = gc[0] - rc[0], gc[1] - rc[1]
            out["crossSectionOffset"] = math.sqrt(dx * dx + dy * dy) / nozzle
    if r["chromaticity"] is not None and g["chromaticity"] is not None:
        dr = g["chromaticity"][0] - r["chromaticity"][0]
        dg = g["chromaticity"][1] - r["chromaticity"][1]
        out["chromaDistance"] = math.sqrt(dr * dr + dg * dg)
    sa, sb = sum(r["hueHistogram"]), sum(g["hueHistogram"])
    if sa > 0 and sb > 0:
        out["hueL1"] = sum(abs(x / sa - y / sb)
                           for x, y in zip(r["hueHistogram"], g["hueHistogram"]))
    out["brightnessRatio"] = _fx_ratio(g["luminance"], r["luminance"])
    union = len(real.core | ghost.core)
    out["coreIou"] = len(real.core & ghost.core) / union if union else 1.0
    return out


# --- the recompute (E.4) ------------------------------------------------------------------

FX_EXACT_KEYS: Tuple[str, ...] = ("corePx", "envelopePx", "saturatedPx")


def _fx_value_diffs(at: str, recorded: Any, got: Any, exact: bool) -> List[str]:
    if isinstance(got, list):
        if not isinstance(recorded, list) or len(recorded) != len(got):
            return ["%s:%s!=%s" % (at, recorded, got)]
        return [d for i, (a, b) in enumerate(zip(recorded, got))
                for d in _fx_value_diffs("%s[%d]" % (at, i), a, b, exact)]
    if exact:
        ok = type(recorded) is int and recorded == got
    else:
        ok = not isinstance(recorded, (bool, str, list, dict)) and _float_equal(recorded, got)
    return [] if ok else ["%s:%s!=%s" % (at, recorded, got)]


def recompute_fx_case(sidecar: Dict, atlas: Tuple[int, int, int, bytes]) -> List[str]:
    """Recompute every ``fx.views[]`` entry from the decoded FX atlas and return the
    differences with the sidecar (the split halves have no tiles; their shape is
    ``fx_block_problems``'). An atlas whose layout does not match ``fxAtlas`` is itself a
    difference."""
    width, height, bpp, pixels = atlas
    fx = fx_block(sidecar) or {}
    meta = sidecar.get("fxAtlas") if isinstance(sidecar.get("fxAtlas"), dict) else {}
    tile, n = meta.get("tile"), fx.get("samples")
    if type(tile) is not int or tile <= 0:
        return ["fx atlas block unusable: tile=%s" % tile]
    if type(n) is not int or not 0 < n <= FX_MAX_SAMPLES:
        return ["fx.samples=%s" % n]
    rows = list(fx_atlas_rows_for(fx.get("family") == FX_FAMILY_RCS))
    cols = list(FX_VIEWS)
    if list(meta.get("rows") or []) != rows or list(meta.get("cols") or []) != cols:
        return ["fx atlas rows=%s cols=%s (expected %s, %s)"
                % (meta.get("rows"), meta.get("cols"), rows, cols)]
    if width != tile * len(cols) or height != tile * len(rows):
        return ["fx atlas size %dx%d != %d cols x %d rows of %d px"
                % (width, height, len(cols), len(rows), tile)]
    if bpp != 4:
        return ["fx atlas is not RGBA (bytes per pixel %d)" % bpp]
    diffs: List[str] = []
    cache: Dict[Tuple[str, str, str], FxTile] = {}

    def tile_of(row: str, view: str, axis: Any) -> FxTile:
        key = (row, view, repr(axis))
        if key not in cache:
            cache[key] = fx_measure_tile(pixels, width, cols.index(view) * tile,
                                         rows.index(row) * tile, tile, n, view, axis)
            diffs.extend("%s/%s: %s" % (row, view, p) for p in cache[key].problems)
        return cache[key]

    for e in fx_entries(sidecar):
        view, route, layer, axis = e.get("view"), e.get("route"), e.get("layer"), e.get("axis")
        at = fx_reason(str(route), str(view), str(layer), "")
        ghost_row = "%s-%s" % (FX_ROUTE_ROW.get(str(route)), layer)
        if view not in cols or layer not in FX_LAYERS or ghost_row not in rows:
            diffs.append("%s not in the fx atlas" % at)
            continue
        if e.get("width") != tile or e.get("height") != tile:
            diffs.append("%ssize:%sx%s!=%d" % (at, e.get("width"), e.get("height"), tile))
            continue
        real, ghost = tile_of("real-%s" % layer, view, axis), tile_of(ghost_row, view, axis)
        for name, got in (("real", real), ("ghost", ghost)):
            rec = e.get(name) if isinstance(e.get(name), dict) else {}
            for key in FX_SIDE_MEASURE_KEYS:
                diffs.extend(_fx_value_diffs("%s%s.%s" % (at, name, key), rec.get(key),
                                             got.measures[key], key in FX_EXACT_KEYS))
        rec = e.get("compare") if isinstance(e.get("compare"), dict) else {}
        for key, value in fx_compare(view, axis, real, ghost).items():
            diffs.extend(_fx_value_diffs("%scompare.%s" % (at, key), rec.get(key), value, False))
    return diffs


def fx_expected_entries(family: Any, control: bool) -> List[Tuple[str, str, str]]:
    """The (route, view, layer) entries a stochastic case must write: the event and start
    routes (a control: the event route, its pair), and ``all`` on an rcs part case."""
    routes: List[str] = [ROUTE_EVENT] if control else list(FX_JUDGED_ROUTES)
    if family == FX_FAMILY_RCS and not control:
        routes.append(FX_ROUTE_ALL)
    return [(r, v, layer) for r in routes for layer in FX_LAYERS for v in FX_VIEWS]


def _missing_keys(at: str, block: Any, keys: Sequence[str]) -> List[str]:
    if not isinstance(block, dict):
        return ["%s: block missing" % at]
    missing = [k for k in keys if k not in block]
    return ["%s: missing key(s) %s" % (at, ",".join(missing))] if missing else []


def _fx_numbers(value: Any, count: int) -> bool:
    return isinstance(value, list) and len(value) == count and all(_num(v) is not None for v in value)


def _fx_side_problems(at: str, side: Any, has_axis: bool) -> List[str]:
    """One side block: every key, counts that are counts, and each value a number (or a list
    of them) exactly where PartParityFxMetrics.MeasureTile defines it, null elsewhere."""
    problems = _missing_keys(at, side, FX_SIDE_MEASURE_KEYS)
    if problems:
        return problems
    for key in FX_EXACT_KEYS:
        if type(side[key]) is not int or side[key] < 0 or _num(side[key]) is None:
            problems.append("%s.%s=%s" % (at, key, side[key]))
    if problems:
        return problems
    core, env, sat = (side[k] for k in FX_EXACT_KEYS)
    if not sat <= core <= env:
        problems.append("%s: corePx=%d envelopePx=%d saturatedPx=%d" % (at, core, env, sat))
    lit, along = core > sat, has_axis and env > 0
    black = lit and _fx_numbers(side["meanColor"], 3) and not any(side["meanColor"])
    for key, count, defined in (
            ("originPx", 0, along), ("lengthPx", 0, along), ("widthPx", 0, along),
            ("coreCentroid", 2, core > 0), ("meanColor", 3, lit), ("chromaticity", 2, lit and not black),
            ("luminance", 0, lit), ("hueHistogram", FX_HUE_BINS, True)):
        v = side[key]
        if not defined:
            ok = v is None
        else:
            ok = _fx_numbers(v, count) if count else _num(v) is not None
        if not ok:
            problems.append("%s.%s=%s" % (at, key, v))
    return problems


def _fx_compare_problems(at: str, view: Any, axis: Any, block: Dict, size: Any) -> List[str]:
    """One compare block against the side blocks beside it (both already shaped): every value
    they determine is recomputed from them; ``coreIou`` and ``directionDeg``, which need the
    tile, are range-checked. Run on every captured case, so a compare block that lost or bent
    its numbers cannot unjudge a case the atlas recompute did not sample."""
    recorded = block.get("compare")
    problems = _missing_keys(at, recorded, FX_COMPARE_KEYS)
    if problems:
        return problems
    real, ghost = [FxTile(block[name], frozenset(), None, []) for name in ("real", "ghost")]
    for key, value in fx_compare(view, axis, real, ghost).items():
        if key not in ("directionDeg", "coreIou"):
            problems.extend(_fx_value_diffs("%s.%s" % (at, key), recorded[key], value, False))
    iou, turn = _num(recorded["coreIou"]), recorded["directionDeg"]
    if iou is None or not 0.0 <= iou <= 1.0:
        problems.append("%s.coreIou=%s" % (at, recorded["coreIou"]))
    core = min(block["real"]["corePx"], block["ghost"]["corePx"])
    has_axis = fx_axis(view, axis) is not None
    if turn is None:
        # A core of more pixels than a tile row holds has two halves, so a direction.
        bad = has_axis and (type(size) is not int or core > size)
    else:
        bad = not has_axis or not core or _num(turn) is None or abs(turn) > 180.0
    if bad:
        problems.append("%s.directionDeg=%s with a core of %d px" % (at, turn, core))
    return problems


def _fx_measure_problems(at: str, view: Any, axis: Any, block: Dict, size: Any) -> List[str]:
    """The real, ghost and compare blocks of an entry or of one of its halves."""
    has_axis = fx_axis(view, axis) is not None
    problems = [p for name in ("real", "ghost")
                for p in _fx_side_problems("%s.%s" % (at, name), block.get(name), has_axis)]
    return problems or _fx_compare_problems(at + ".compare", view, axis, block, size)


def _fx_half_problems(at: str, entry: Dict, n: Optional[int]) -> List[str]:
    split = entry.get("splitHalf")
    problems = _missing_keys(at, split, FX_SPLIT_HALF_KEYS)
    if problems:
        return problems
    for half in FX_SPLIT_HALF_KEYS:
        block, hat = split[half], "%s.%s" % (at, half)
        missing = _missing_keys(hat, block, FX_HALF_KEYS)
        if missing:
            problems.extend(missing)
            continue
        want = None if n is None else ((n + 1) // 2 if half == "even" else n // 2)
        if want is not None and block["samples"] != want:
            problems.append("%s.samples=%s (expected %d)" % (hat, block["samples"], want))
        problems.extend(_fx_measure_problems(hat, entry.get("view"), entry.get("axis"), block,
                                             entry.get("width")))
    return problems


def _fx_axis_problem(view: Any, axis: Any, required: bool) -> Optional[str]:
    """An entry's axis: null, or its three keys, each null or numbers; a side or far view of a
    plume or rcs case (``required``) needs a usable one (E.4: every side view carries it;
    without one five measures are not defined, so not judged)."""
    if axis is not None:
        missing = _missing_keys("axis", axis, FX_AXIS_KEYS)
        if missing:
            return missing[0]
        for key in ("originPx", "dirPx"):
            if axis[key] is not None and not _fx_numbers(axis[key], 2):
                return "axis.%s=%s" % (key, axis[key])
        if axis["nozzleDiameterPx"] is not None and _num(axis["nozzleDiameterPx"]) is None:
            return "axis.nozzleDiameterPx=%s" % axis["nozzleDiameterPx"]
    if required and view not in FX_AXIS_VIEWS and fx_axis(view, axis) is None:
        return "no exhaust axis"
    return None


def fx_contradictions(sidecar: Optional[Dict]) -> List[str]:
    """What a captured FX part case says against itself (the pattern of
    ``press_proof_problem``: the case is ``error`` and the sweep INVALID(parity-instrument)):
    ``fx.family``, the switch that decides what is judged, against the state word and
    ``stateProof.family``; an ``ok`` rcs case that fired nothing or not the predicted nozzles
    (the C# side records ``rcs-input-mismatch``); an ``ok`` light case whose real side is
    under the plate floor (``plate-not-lit``, never judged)."""
    fx = fx_block(sidecar)
    if fx is None or _fx_setup_fault(sidecar):
        return []
    family = fx.get("family")
    problems: List[str] = []
    word = _TIEBREAK_RE.sub("", str(sidecar.get("state")))
    if FX_STATE_FAMILY.get(word) != family:
        problems.append("fx.family=%s on a %s case" % (family, sidecar.get("state")))
    proof = sidecar.get("stateProof")  # a missing one is press_proof_problem's
    if isinstance(proof, dict) and proof.get("family") != family:
        problems.append("fx.family=%s stateProof.family=%s" % (family, proof.get("family")))
    if family == FX_FAMILY_RCS:
        rcs = fx.get("rcs") if isinstance(fx.get("rcs"), dict) else {}
        fired, predicted, total = rcs.get("fired"), rcs.get("predicted"), _fx_len(rcs.get("nozzles"))
        same = sorted(map(str, fired)) == sorted(map(str, predicted)) \
            if isinstance(fired, list) and isinstance(predicted, list) else fired == predicted
        if not _fx_len(fired) or not same or total is None or total < _fx_len(fired):
            problems.append("rcs fired=%s predicted=%s nozzles=%s on an ok case"
                            % (fired, predicted, rcs.get("nozzles")))
    if family == FX_FAMILY_LIGHT:
        plate = fx.get("plate") if isinstance(fx.get("plate"), dict) else {}
        lit = _num(plate.get("litPct"))
        if lit is None or lit < PLATE_LIT_MIN_PCT:
            problems.append("plate litPct=%s on an ok case" % plate.get("litPct"))
    if family == FX_FAMILY_PLUME:
        problem = fx_throttle_problem(word, fx)
        if problem is not None:
            problems.append(problem)
    return problems


def fx_throttle_problem(word: str, fx: Dict) -> Optional[str]:
    """The throttle a plume case says drove it against its state word: a ``main-*`` case's
    vessel held the word's main throttle and its engine followed it; any other plume case's
    engine ran on the independent throttle with the vessel's at 0 (a main-throttle case never
    reaches another one). A sidecar written before the two drive keys is not asked, except for
    a ``main-*`` case, which no such build could write."""
    drive = fx.get("drive") if isinstance(fx.get("drive"), dict) else {}
    main, independent = _num(drive.get("mainThrottle")), drive.get("independentThrottle")
    if word in FX_MAIN_STATES:
        want = FX_MAIN_THROTTLES[word]
        if (main is None or independent is not False or _num(fx.get("throttle")) != want
                or abs(main - want) > FX_THROTTLE_DONE_TOLERANCE):
            return ("drive mainThrottle=%s independentThrottle=%s throttle=%s on a %s case"
                    % (drive.get("mainThrottle"), independent, fx.get("throttle"), word))
        return None
    if independent is False or (main is not None and abs(main) > FX_THROTTLE_DONE_TOLERANCE):
        return "drive mainThrottle=%s independentThrottle=%s on a %s case" % (
            drive.get("mainThrottle"), independent, word)
    return None


def fx_block_problems(sidecar: Optional[Dict], control: bool = False) -> List[str]:
    """The shape of an ``fx`` block (E.5), run over every captured FX case, sampled or not:
    a known family that agrees with the case (``fx_contradictions``); ``reference`` null or
    ``waterfall``, and only on a stochastic family; a sample count; every expected entry
    exactly once, with an axis and every value of its blocks where the C# side defines it; the
    split halves' blocks, whose sample counts are the even and odd halves of the set."""
    fx = fx_block(sidecar)
    if fx is None or _fx_setup_fault(sidecar):
        return []
    problems = _missing_keys("fx", fx, [k for k in FX_KEYS if k not in FX_OPTIONAL_KEYS])
    family = fx.get("family")
    if family not in FX_FAMILIES:
        problems.append("fx.family=%s" % family)
    stochastic = family in FX_STOCHASTIC_FAMILIES
    reference = fx.get("reference")
    if reference is not None and (reference != REFERENCE_WATERFALL or not stochastic):
        problems.append("fx.reference=%s on a %s case" % (reference, family))
    if not control:
        problems.extend(fx_contradictions(sidecar))
    structure = fx.get("structure")
    if structure is not None:
        problems.extend(_missing_keys("fx.structure", structure, FX_STRUCTURE_KEYS))
        for key in FX_STRUCTURE_KEYS if isinstance(structure, dict) else ():
            if structure.get(key) is not None and not isinstance(structure[key], list):
                problems.append("fx.structure.%s=%s" % (key, structure[key]))
    views = fx.get("views")
    if views is not None and not (isinstance(views, list) and all(isinstance(v, dict) for v in views)):
        problems.append("fx.views is not a list of entries")
    entries = fx_entries(sidecar)
    if not stochastic and not entries:
        return problems
    n = fx.get("samples")
    if type(n) is not int or not 0 < n <= FX_MAX_SAMPLES:
        problems.append("fx.samples=%s" % n)
        n = None
    meta = sidecar.get("fxAtlas") if isinstance(sidecar.get("fxAtlas"), dict) else {}
    tile = meta.get("tile")
    seen: Dict[Tuple[str, str, str], int] = {}
    for e in entries:
        key = (str(e.get("route")), str(e.get("view")), str(e.get("layer")))
        seen[key] = seen.get(key, 0) + 1
        at = "fx:%s:%s:%s" % key
        problems.extend(_missing_keys(at, e, FX_VIEW_KEYS))
        if key[0] not in FX_ROUTE_ROW or key[1] not in FX_VIEWS or key[2] not in FX_LAYERS:
            problems.append("%s: not a known route, view and layer" % at)
        if type(tile) is not int or tile <= 0 or e.get("width") != tile or e.get("height") != tile:
            problems.append("%s: size %sx%s, tile %s" % (at, e.get("width"), e.get("height"), tile))
        bad_axis = _fx_axis_problem(e.get("view"), e.get("axis"), stochastic)
        if bad_axis is not None:
            problems.append("%s: %s" % (at, bad_axis))
            continue
        problems.extend(_fx_measure_problems(at, e.get("view"), e.get("axis"), e, e.get("width")))
        problems.extend(_fx_half_problems(at + ".splitHalf", e, n))
    if stochastic:
        lost = ["%s:%s:%s" % k for k in fx_expected_entries(family, control) if k not in seen]
        if lost:
            problems.append("fx.views lacks %d entr(ies): %s" % (len(lost), ", ".join(lost[:3])))
    twice = sorted("%s:%s:%s" % k for k, c in seen.items() if c > 1)
    if twice:
        problems.append("fx.views repeats %s" % ", ".join(twice[:3]))
    return problems


def fx_run_problems(manifest: Dict, sidecars: Dict[str, Optional[Dict]]) -> List[str]:
    """Writer cross-checks of an FX run (E.5): a case that carries an ``fx`` block while the
    settings recompute a non-FX control set, a captured case of an FX run with none, a row
    family that is not the sidecar's, and an rcs family whose every captured case drew nothing
    on its real side (no control has an rcs subject, so nothing else would notice a capture
    that cannot see a puff; a stock jet legitimately draws no plume, E.12)."""
    settings = manifest.get("settings") if isinstance(manifest.get("settings"), dict) else {}
    fx_run = is_fx_run(settings) and not is_burst_run(settings) and not is_dust_run(settings)
    problems: List[str] = []
    rcs: List[bool] = []
    for entry in manifest.get("cases") or []:
        cid = entry.get("caseId") if isinstance(entry, dict) else None
        side = sidecars.get(cid) if isinstance(cid, str) else None
        if not isinstance(side, dict) or cid in ALL_CONTROL_IDS:
            continue
        has = fx_block(side) is not None
        if has and not fx_run:
            problems.append("%s carries an fx block but settings fx=%s recompute a non-FX "
                            "control set" % (cid, _setting(settings, SETTING_FX)))
        elif fx_run and not has and not _fx_setup_fault(side):
            problems.append("%s has no fx block in an fx=%s run"
                            % (cid, _setting(settings, SETTING_FX)))
        if has and not _fx_setup_fault(side):
            family = fx_block(side).get("family")
            if entry.get("family") is not None and entry.get("family") != family:
                problems.append("%s row family=%s fx.family=%s" % (cid, entry.get("family"), family))
            if family == FX_FAMILY_RCS:
                rcs.append(fx_real_effect(side))
    if rcs and not any(rcs):
        problems.append("rcs: the real side of all %d captured case(s) drew nothing" % len(rcs))
    return problems


def fx_atlas_problem(sidecar: Dict, atlases: Optional[Collection[str]]) -> Optional[str]:
    """Completeness of a captured stochastic case's pictures: a harvested FX atlas, and the
    strip when it names one (None: complete)."""
    if atlases is None or not is_fx_stochastic(sidecar):
        return None
    for block in ("fxAtlas", "strip"):
        meta = sidecar.get(block)
        name = meta.get("file") if isinstance(meta, dict) else None
        if not name:
            if block == "fxAtlas":
                return "no-fx-atlas"
        elif name not in atlases:
            return "%s-missing:%s" % (block, name)
    return None


def fx_recompute(sidecars: Dict[str, Optional[Dict]], atlases: Collection[str],
                 part_ids: Sequence[str], control_ids: Sequence[str], run_id: str,
                 read_png: Optional["PngReader"],
                 atlas_path: Callable[[str], str]) -> Tuple[List[str], List[str]]:
    """The FX half of the instrument check: every control with an FX atlas and the seeded
    sample of the part cases with one are recomputed from it; every captured FX case has
    its block shape checked. Returns (``<caseId>.fx`` ids recomputed, mismatches)."""
    def file_of(cid: str) -> Optional[str]:
        side = sidecars.get(cid)
        meta = side.get("fxAtlas") if isinstance(side, dict) else None
        name = meta.get("file") if isinstance(meta, dict) else None
        return name if name in atlases else None

    mismatches: List[str] = []
    controls = set(control_ids)
    for cid in list(part_ids) + list(control_ids):
        mismatches.extend("%s %s" % (cid, p)
                          for p in fx_block_problems(sidecars.get(cid), cid in controls))
    if read_png is None:
        return [], mismatches
    ids = [c for c in control_ids if file_of(c)]
    ids += select_recompute_sample([c for c in part_ids if file_of(c)], run_id)
    for cid in ids:
        try:
            diffs = recompute_fx_case(sidecars[cid], read_png(atlas_path(file_of(cid))))
        except Exception as exc:  # noqa: BLE001 - an unreadable atlas is the finding
            diffs = ["fx atlas unreadable (%s: %s)" % (type(exc).__name__, exc)]
        mismatches.extend("%s %s" % (cid, d) for d in diffs)
    return ["%s.fx" % c for c in ids], mismatches


# --- the judge (E.4) ----------------------------------------------------------------------

@dataclass(frozen=True)
class FxFinding:
    """One measure of one entry over a line: ``level`` fail or warn, ``reason`` its token,
    ``side`` the line it crossed without the number (``origin-``, ``length+``,
    ``colour:hueL1``), which two sample halves are compared by. ``capped``: a fail the
    split-half rule holds at ``warn`` (``fx_cap_findings``). ``held_by``: the named rule that
    holds a settled fail at ``warn`` (``FLAG_FX_SPARSE_EMITTER_PHASE``,
    ``FLAG_FX_FEW_PARTICLE_START``). ``key``: the compare value it read
    (empty: presence, or a warn-only measure); ``severity``: that value in fail lines
    (``fx_severity``)."""
    measure: str
    level: str
    reason: str
    side: str = ""
    capped: bool = False
    key: str = ""
    severity: float = 0.0
    held_by: str = ""


def fx_presence_reason(layer: Any, real_core: int, ghost_core: int) -> Optional[str]:
    """PartParityFxMetrics.PresenceReason."""
    smoke = layer == FX_LAYER_SMOKE
    min_px = FX_SMOKE_MIN_PX if smoke else FX_PRESENCE_MIN_PX
    if real_core >= min_px and ghost_core == 0:
        return FX_REASON_SMOKE_MISSING if smoke else FX_REASON_FX_MISSING
    if ghost_core >= min_px and real_core == 0:
        return FX_REASON_SMOKE_EXTRA if smoke else FX_REASON_FX_EXTRA
    return None


def fx_both_cores_weak(real_core: int, ghost_core: int) -> bool:
    """PartParityFxMetrics.BothCoresWeak: neither core reaches FX_PRESENCE_MIN_PX, on either
    layer, so the tile holds no plume to compare and only presence is judged."""
    return real_core < FX_PRESENCE_MIN_PX and ghost_core < FX_PRESENCE_MIN_PX


def fx_weak_cores_agree(layer: Any, cores: Tuple[int, int], envelopes: Tuple[int, int],
                        orbit: bool) -> bool:
    """Two weak cores that say the same thing: orbit smoke with no core on either side (the
    stray envelope pixels of a vacuum trail), or cores within max(FX_WEAK_CORE_MATCH_PX,
    FX_WEAK_CORE_MATCH_FRACTION x the larger) px of each other whose envelopes are within
    FX_WEAK_CORE_ENVELOPE_RATIO of each other (an empty envelope only beside an empty one)."""
    if orbit and layer == FX_LAYER_SMOKE and cores == (0, 0):
        return True
    if abs(cores[0] - cores[1]) > max(FX_WEAK_CORE_MATCH_PX, FX_WEAK_CORE_MATCH_FRACTION * max(cores)):
        return False
    lo, hi = min(envelopes), max(envelopes)
    if lo == 0:
        return hi == 0
    return hi <= FX_WEAK_CORE_ENVELOPE_RATIO * lo


def fx_weak_core_flag(entry: Dict, orbit: bool = False) -> Optional[str]:
    """The flag of an entry with a weak core, so none passes silently. Both weak with anything
    drawn (an envelope pixel on either side): its measures were skipped, unless the two weak
    cores agree (``fx_weak_cores_agree``). One weak and presence does not decide (its core is
    under the minimum but not 0, or a smoke core is under FX_SMOKE_MIN_PX): every measure is
    still judged. None otherwise. ``orbit``: the case is not an air case."""
    real = entry.get("real") if isinstance(entry.get("real"), dict) else {}
    ghost = entry.get("ghost") if isinstance(entry.get("ghost"), dict) else {}
    cores = (_fx_count(real, "corePx"), _fx_count(ghost, "corePx"))
    if fx_both_cores_weak(*cores):
        envelopes = (_fx_count(real, "envelopePx"), _fx_count(ghost, "envelopePx"))
        if not any(envelopes) or fx_weak_cores_agree(entry.get("layer"), cores, envelopes, orbit):
            return None
    elif min(cores) >= FX_PRESENCE_MIN_PX or fx_presence_reason(entry.get("layer"), *cores) is not None:
        return None
    return "%s:%s:%s:%s:real=%d,ghost=%d" % (
        (FLAG_FX_WEAK_CORE, entry.get("route"), entry.get("view"), entry.get("layer")) + cores)


def _over(v: float, fail: float, warn: float) -> Optional[str]:
    return VERDICT_FAIL if v > fail else (VERDICT_WARN if v > warn else None)


def _outside(v: float, lo: float, hi: float) -> bool:
    return v < lo or v > hi


def fx_cross_section_offset_line(plume_diameters: Optional[float]) -> float:
    """The cross-section offset's fail line: FX_THRESHOLDS' base plus
    FX_CROSS_SECTION_OFFSET_SLOPE per nozzle diameter of real plume length (the longest real
    side view of the entry's route and layer, ``FX_ENTRY_PLUME_DIAMETERS``; unknown: the base)."""
    base = FX_THRESHOLDS["crossSectionOffsetFail"]
    if plume_diameters is None or not plume_diameters > 0.0 or math.isinf(plume_diameters):
        return base
    return base + FX_CROSS_SECTION_OFFSET_SLOPE * plume_diameters


def fx_severity(key: str, value: float, real_length: float,
                plume_diameters: Optional[float] = None) -> Tuple[str, float]:
    """(side, distance) of one compare value: the side of the line it lies on
    (``FxFinding.side``) and its distance from a perfect match in fail lines, so 1.0 is the
    line. ``real_length``: the real plume's length, which scales the origin and lateral lines;
    ``plume_diameters``: the plume's length in nozzle diameters, which scales the cross-section
    offset line (``fx_cross_section_offset_line``)."""
    th = FX_THRESHOLDS
    if key in ("originDeltaPx", "lateralOffsetPx"):
        measure = "origin" if key == "originDeltaPx" else "lateral"
        fail = max(th[measure + "FailMinPx"], th[measure + "FailLengthFraction"] * real_length)
        return measure + ("+" if value > 0 else "-"), abs(value) / fail
    if key in ("lengthRatio", "widthRatio"):
        measure = key[:-len("Ratio")]
        return (measure + ("+" if value > 1.0 else "-"),
                abs(value - 1.0) / th[measure + "FailFraction"])
    if key == "directionDeg":
        return "direction" + ("+" if value > 0 else "-"), abs(value) / th["directionFailDeg"]
    if key == "crossSectionAreaRatio":
        if value > 1.0:
            return "cross-section:area+", (value - 1.0) / (th["crossSectionAreaFailMax"] - 1.0)
        return "cross-section:area-", (1.0 - value) / (1.0 - th["crossSectionAreaFailMin"])
    if key == "crossSectionOffset":
        return "cross-section:offset", value / fx_cross_section_offset_line(plume_diameters)
    return "colour:" + key, value / th["chromaFail" if key == "chromaDistance" else "hueL1Fail"]


# Keys the case judge writes into an entry it judges (never into a sidecar): the plume length
# in nozzle diameters, whether the case is an orbit case, whether its rcs block fires more than
# one nozzle, and whether both sides of the entry's route draw smoke (any envelope or core
# pixel) in some view.
FX_ENTRY_PLUME_DIAMETERS = "_plumeDiameters"
FX_ENTRY_ORBIT = "_orbit"
FX_ENTRY_MULTI_PUFF = "_multiPuff"
FX_ENTRY_SMOKE_BOTH_SIDES = "_smokeBothSides"
FX_ENTRY_SPARSE_EMITTER = "_sparseEmitter"
# The orbit smoke rule (todos PARTPARITY-ORBIT-SMOKE-PUFF-NOISE, PARTPARITY-ORBIT-SRB-SMOKE-NOISE):
# in vacuum a smoke trail is world-space puffs that the Krakensbane shear carries 130 to 160 m
# off and that land in whichever view a sample catches, on the real side against itself too, so
# no view of it says anything about the ghost. Where both sides of an orbit route draw smoke in
# some view, that route's smoke entries are measured and reported (``FxEntryVerdict.unjudged``,
# their would-be verdict shown), never judged; a side that draws no smoke in any view of the
# route is still judged (missing or extra), as in the smoke-dropped control.
# The sparse emitter phase rule (GHOST-RAPIER-AIR-LOW-PARTICLE-PHASE). A stock emitter below
# one particle a frame emits on a fixed frame cycle, so which frame each nozzle's newest
# particle belongs to is chance on both sides: the flame starts up to one frame of particle
# travel further from the nozzle, and the colour mix follows the particles' age. Where the
# capture MEASURED every lit stock emitter of both sides under one particle a frame
# (``fx.emission``), an origin or colour fail no further than FX_SPARSE_EMITTER_MAX_SEVERITY
# fail lines out is that phase and reads ``warn``. An emitter at one particle a frame or more
# emits every frame and has no phase: the same offset on a dense flame still fails, however few
# particles it holds (a short-lived dense flame holds few). The severity bound is a margin over
# the one failing reading seen (1.07 and 1.05 lines, PP-5 ``2026-11-30_1354``), not derived from
# particle travel.
FLAG_FX_SPARSE_EMITTER_PHASE = "sparse-emitter-phase"
FX_SPARSE_EMITTER_MAX_PER_FRAME = 1.0
FX_SPARSE_EMITTER_RATE_TOLERANCE = 0.10
FX_SPARSE_EMITTER_MAX_SEVERITY = 1.25
FX_SPARSE_EMITTER_MEASURES: Tuple[str, ...] = ("origin", "colour")
# The few particle start rule (PARTPARITY-FLAME-START-OF-SIX-PARTICLES). A flame of six live
# particles starts at whichever is newest, and one entry's two sample halves can agree by chance
# while the same flame's halves in the other side view lie 16 px apart. Its origin fail reads
# ``warn`` when it is no further than the real part's own halves in some side view of that route
# (FX_FEW_PARTICLE_SLACK_PX for the pixel grid), no further than the mean gap between two live
# particles (length over count, the fuller side's), and the entry's only fail. A dense flame has
# no such gap: 50 particles over 120 px leave 2 px.
FLAG_FX_FEW_PARTICLE_START = "few-particle-start"
FX_FEW_PARTICLE_SLACK_PX = 1.0
FX_ENTRY_START_SCATTER = "_realStartScatter"
FX_ENTRY_PARTICLES = "_liveParticles"
FX_ROUTE_PARTICLE_SIDE: Dict[str, str] = {ROUTE_EVENT: "ghost", ROUTE_START: "ghostStart"}
# What one line cannot measure on a fan of puffs (an rcs block firing more than one nozzle):
# one direction and one centroid fitted to 2 to 4 puffs turn with their brightness, seen from
# the side (direction, lateral) or end-on (the cross-section offset).
FX_MULTI_PUFF_SKIPPED_KEYS: Tuple[str, ...] = ("directionDeg", "lateralOffsetPx", "crossSectionOffset")


def _fx_saturation(color: Any) -> Optional[float]:
    if not (isinstance(color, list) and len(color) >= 3):
        return None
    vals = [_num(x) for x in color[:3]]
    if any(v is None for v in vals):
        return None
    hi, lo = max(vals), min(vals)
    return (hi - lo) / hi if hi > 0 else 0.0


def fx_noise_skipped_keys(entry: Dict, rcs_case: bool) -> Tuple[str, ...]:
    """The compare keys the judge leaves out of an entry as the picture's own noise: hue where
    both mean core colours are under FX_HUE_MIN_SATURATION; direction where the real plume is
    under FX_DIRECTION_MIN_LENGTH_FRACTION of the tile long or shorter than it is wide; FX_MULTI_PUFF_SKIPPED_KEYS
    on an rcs block firing more than one nozzle (``FX_ENTRY_MULTI_PUFF``)."""
    real = entry.get("real") if isinstance(entry.get("real"), dict) else {}
    ghost = entry.get("ghost") if isinstance(entry.get("ghost"), dict) else {}
    out: List[str] = []
    sr, sg = _fx_saturation(real.get("meanColor")), _fx_saturation(ghost.get("meanColor"))
    if sr is not None and sg is not None and sr < FX_HUE_MIN_SATURATION and sg < FX_HUE_MIN_SATURATION:
        out.append("hueL1")
    length, width = _num(real.get("lengthPx")), _num(real.get("widthPx"))
    tile = _num(entry.get("width")) or 0.0
    if length is not None and (length < FX_DIRECTION_MIN_LENGTH_FRACTION * tile
                               or (width is not None and length < width)):
        out.append("directionDeg")
    if rcs_case and entry.get(FX_ENTRY_MULTI_PUFF) is True:
        out.extend(k for k in FX_MULTI_PUFF_SKIPPED_KEYS if k not in out)
    return tuple(out)


def fx_hue_smooth(hist: Any) -> Optional[List[float]]:
    """A hue histogram normalised to 1 and spread over its two neighbour bins
    (FX_HUE_SMOOTHING, circular); None when it is not a list of numbers or sums to 0."""
    if not isinstance(hist, list) or not hist or any(_num(x) is None for x in hist):
        return None
    total = sum(float(x) for x in hist)
    if not total > 0.0:
        return None
    n = len(hist)
    a, b, c = FX_HUE_SMOOTHING
    return [(a * float(hist[(i - 1) % n]) + b * float(hist[i]) + c * float(hist[(i + 1) % n])) / total
            for i in range(n)]


def fx_hue_l1_smoothed(real_hist: Any, ghost_hist: Any, recorded: Optional[float]) -> Optional[float]:
    """The hue L1 the judge reads: of the two smoothed histograms (``fx_hue_smooth``). The
    recorded value when either histogram is unusable or the two do not reproduce it unsmoothed
    (within FX_HUE_L1_MATCH): a value its histograms do not stand behind is read as written.
    A whole-bin hue shift still reads 1.0 (twice hueL1Fail), half a bin about 0.5."""
    sr, sg = fx_hue_smooth(real_hist), fx_hue_smooth(ghost_hist)
    if sr is None or sg is None or len(sr) != len(sg) or recorded is None:
        return recorded
    tr, tg = sum(float(x) for x in real_hist), sum(float(x) for x in ghost_hist)
    raw = sum(abs(float(x) / tr - float(y) / tg) for x, y in zip(real_hist, ghost_hist))
    if abs(raw - recorded) > FX_HUE_L1_MATCH:
        return recorded
    return sum(abs(x - y) for x, y in zip(sr, sg))


def fx_entry_findings(entry: Dict, rcs_case: bool) -> List[FxFinding]:
    """Every E.4 measure of one ``fx.views[]`` entry over its warn or fail line, in
    FX_MEASURES order. A null measure is not measured and never moves a verdict;
    brightness and core IoU are warn-only; an rcs case leaves out
    FX_RCS_REPORT_ONLY_MEASURES (R4). A layer one side lacks is named by its presence
    reason alone: the tile has no second plume for the other measures to compare. Where both
    cores are weak nothing but presence is judged (``fx_weak_core_flag`` raises the case)."""
    th = FX_THRESHOLDS
    layer = entry.get("layer")
    real = entry.get("real") if isinstance(entry.get("real"), dict) else {}
    ghost = entry.get("ghost") if isinstance(entry.get("ghost"), dict) else {}
    compare = entry.get("compare") if isinstance(entry.get("compare"), dict) else {}
    c = {k: _num(compare.get(k)) for k in FX_COMPARE_KEYS}
    length = _num(real.get("lengthPx")) or 0.0
    plume = _num(entry.get(FX_ENTRY_PLUME_DIAMETERS))
    for key in fx_noise_skipped_keys(entry, rcs_case):
        c[key] = None
    if c["hueL1"] is not None:
        c["hueL1"] = fx_hue_l1_smoothed(real.get("hueHistogram"), ghost.get("hueHistogram"), c["hueL1"])
    found: List[FxFinding] = []

    def add(measure: str, level: Optional[str], text: str, side: str, key: str = "") -> None:
        if level is not None:
            found.append(FxFinding(measure, level, text, side, key=key,
                                   severity=fx_severity(key, c[key], length, plume)[1] if key else 0.0))

    def sign(value: float) -> str:
        return "+" if value > 0 else "-"

    presence = fx_presence_reason(layer, _fx_count(real, "corePx"), _fx_count(ghost, "corePx"))
    if presence is not None:
        return [FxFinding("smoke" if layer == FX_LAYER_SMOKE else "presence",
                          VERDICT_FAIL, presence, presence)]
    if fx_both_cores_weak(_fx_count(real, "corePx"), _fx_count(ghost, "corePx")):
        return []
    for measure, key in (("origin", "originDeltaPx"), ("lateral", "lateralOffsetPx")):
        if c[key] is not None:
            fail = max(th[measure + "FailMinPx"], th[measure + "FailLengthFraction"] * length)
            add(measure, _over(abs(c[key]), fail, fail * th["offsetWarnFraction"]),
                "%s=%.2fpx" % (measure, c[key]), measure + sign(c[key]), key)
    for measure in ("length", "width"):
        ratio = c[measure + "Ratio"]
        if ratio is not None:
            add(measure, _over(abs(ratio - 1.0), th[measure + "FailFraction"],
                               th[measure + "WarnFraction"]), "%s=%.3f" % (measure, ratio),
                measure + sign(ratio - 1.0), measure + "Ratio")
    if c["directionDeg"] is not None:
        add("direction", _over(abs(c["directionDeg"]), th["directionFailDeg"],
                               th["directionWarnDeg"]), "direction=%.2fdeg" % c["directionDeg"],
            "direction" + sign(c["directionDeg"]), "directionDeg")
    area = c["crossSectionAreaRatio"]
    if area is not None:
        level = None
        if _outside(area, th["crossSectionAreaFailMin"], th["crossSectionAreaFailMax"]):
            level = VERDICT_FAIL
        elif _outside(area, th["crossSectionAreaWarnMin"], th["crossSectionAreaWarnMax"]):
            level = VERDICT_WARN
        add("cross-section", level, "cross-section=area %.3f" % area,
            "cross-section:area" + sign(area - 1.0), "crossSectionAreaRatio")
    offset = c["crossSectionOffset"]
    if offset is not None and offset > fx_cross_section_offset_line(plume):
        add("cross-section", VERDICT_FAIL, "cross-section=offset %.3f" % offset,
            "cross-section:offset", "crossSectionOffset")
    for key, line in (("chromaDistance", "chromaFail"), ("hueL1", "hueL1Fail")):
        if c[key] is not None:
            add("colour", _over(c[key], th[line], th[line] * th["colourWarnFraction"]),
                "colour=%s %.4f" % (key, c[key]), "colour:" + key, key)
    bright = c["brightnessRatio"]
    if bright is not None and _outside(bright, th["brightnessWarnMin"], th["brightnessWarnMax"]):
        add("brightness", VERDICT_WARN, "brightness=%.3f" % bright,
            "brightness" + sign(bright - 1.0))
    if c["coreIou"] is not None and c["coreIou"] < th["coreIouWarnMin"]:
        add("core-iou", VERDICT_WARN, "core-iou=%.3f" % c["coreIou"], "core-iou")
    skip = FX_RCS_REPORT_ONLY_MEASURES if rcs_case else ()
    return [f for m in FX_MEASURES if m not in skip for f in found if f.measure == m]


def fx_failing_measures(entry: Dict, rcs_case: bool = False) -> List[str]:
    """PartParityFxMetrics.FailingMeasures: the measures over their fail line."""
    failing = {f.measure for f in fx_entry_findings(entry, rcs_case) if f.level == VERDICT_FAIL}
    return [m for m in FX_MEASURES if m in failing]


def fx_split_half_disagreement(entry: Dict) -> Optional[str]:
    """PartParityFxViewResult.SplitHalfDisagreement over the written halves: the real side's,
    else the ghost's, as ``<side> <measure> even=<v> odd=<v>``; None when both settled, and
    where both whole-set cores are weak (stray particles must not cap a case that fails
    elsewhere)."""
    whole = [entry.get(s) if isinstance(entry.get(s), dict) else {} for s in ("real", "ghost")]
    if fx_both_cores_weak(*(_fx_count(s, "corePx") for s in whole)):
        return None
    split = entry.get("splitHalf") if isinstance(entry.get("splitHalf"), dict) else {}
    halves = [split.get(h) if isinstance(split.get(h), dict) else {} for h in FX_SPLIT_HALF_KEYS]
    for side, whole_side in zip(("real", "ghost"), whole):
        even, odd = [h.get(side) if isinstance(h.get(side), dict) else {} for h in halves]
        cores = (_fx_count(even, "corePx"), _fx_count(odd, "corePx"))
        if fx_presence_reason(entry.get("layer"), *cores) is not None:
            return "%s presence even=%d odd=%d" % ((side,) + cores)
        why = fx_split_half_core_unsettled(
            _fx_count(whole_side, "corePx"), cores,
            FX_SMOKE_MIN_PX if entry.get("layer") == FX_LAYER_SMOKE else FX_PRESENCE_MIN_PX)
        if why is not None:
            return "%s %s" % (side, why)
        for name in ("length", "width"):
            a, b = _num(even.get(name + "Px")), _num(odd.get(name + "Px"))
            if a is not None and b is not None and abs(a - b) > FX_SPLIT_HALF_PCT * max(a, b):
                return "%s %s even=%.3f odd=%.3f" % (side, name, a, b)
    return None


def fx_split_half_core_unsettled(whole: int, cores: Tuple[int, int],
                                 min_px: int = FX_PRESENCE_MIN_PX) -> Optional[str]:
    """One side's core against its own halves, where the larger half reaches ``min_px`` (the
    layer's presence minimum): the halves differ by more than FX_SPLIT_HALF_CORE_RATIO (a puff in one
    half only), or the whole set's core is under FX_SPLIT_HALF_WHOLE_CORE_FRACTION of a half's
    (the halves' puffs lie in different places, so few pixels are covered in half the samples).
    A steady plume's whole core is about each half's."""
    lo, hi = min(cores), max(cores)
    if hi < min_px:
        return None
    if lo * FX_SPLIT_HALF_CORE_RATIO < hi:
        return "core even=%d odd=%d" % cores
    if whole < FX_SPLIT_HALF_WHOLE_CORE_FRACTION * lo:
        return "core whole=%d even=%d odd=%d" % ((whole,) + cores)
    return None


def fx_entry_key(entry: Dict) -> FxEntryKey:
    return str(entry.get("route")), str(entry.get("view")), str(entry.get("layer"))


def fx_unsettled_entries(entries: Sequence[Dict]) -> Dict[FxEntryKey, str]:
    """The entries whose own halves disagree, and why (``fx_split_half_disagreement``)."""
    out: Dict[FxEntryKey, str] = {}
    for e in entries:
        why = fx_split_half_disagreement(e)
        if why is not None:
            out[fx_entry_key(e)] = why
    return out


def fx_entry_capped(key: FxEntryKey, unsettled: Collection[FxEntryKey]) -> bool:
    """Whether the fails of this entry are held at ``warn`` (a missing effect's aside): its own halves disagree, or it
    is a smoke entry and another view of its route's smoke disagrees. Smoke is one
    world-space trail seen from four views (in orbit a few stray puffs, E.12 U8): a trail
    that did not settle in one view settled in none. A flame's views are judged apart."""
    if key in unsettled:
        return True
    return key[2] == FX_LAYER_SMOKE and any(
        k[0] == key[0] and k[2] == FX_LAYER_SMOKE for k in unsettled)


def fx_self_failing(entry: Dict, rcs_case: bool) -> FrozenSet[str]:
    """The compare keys (``FxFinding.key``; a presence measure by its name) one side of an entry
    fails against ITSELF, its even samples against its odd ones: noise at that size is in the
    picture, so a fail of that value says nothing about the ghost. By key and not by measure: a
    puff whose centre jitters says nothing about its area. Direction needs the pixels and is
    not read here."""
    return _fx_self_findings(entry, rcs_case, (VERDICT_FAIL,))


# The extent keys: read off the envelope's extremes, so one stray particle moves them
# (PARTPARITY-SPARK-FLAME-ORIGIN). A warn of one that a side gives against itself is noise.
FX_EXTENT_KEYS: Tuple[str, ...] = ("originDeltaPx", "lengthRatio", "widthRatio")


def fx_self_noisy_extents(entry: Dict, rcs_case: bool) -> FrozenSet[str]:
    """The extent keys (FX_EXTENT_KEYS) one side of an entry warns or fails on against itself,
    even samples against odd ones."""
    return frozenset(k for k in _fx_self_findings(entry, rcs_case, (VERDICT_WARN, VERDICT_FAIL))
                     if k in FX_EXTENT_KEYS)


def _fx_self_findings(entry: Dict, rcs_case: bool, levels: Sequence[str]) -> FrozenSet[str]:
    """The keys of the findings at ``levels`` either side of an entry reads against itself."""
    split = entry.get("splitHalf") if isinstance(entry.get("splitHalf"), dict) else {}
    halves = [split.get(h) if isinstance(split.get(h), dict) else {} for h in FX_SPLIT_HALF_KEYS]
    view, axis = entry.get("view"), entry.get("axis")
    if _fx_axis_problem(view, axis, False) is not None:
        return frozenset()
    out: set = set()
    for side in ("real", "ghost"):
        even, odd = [h.get(side) for h in halves]
        try:
            has_axis = fx_axis(view, axis) is not None
            if any(_fx_side_problems("", m, has_axis) for m in (even, odd)):
                continue  # malformed: fx_block_problems is the finding
            compare = fx_compare(view, axis, FxTile(even, frozenset(), None, []),
                                 FxTile(odd, frozenset(), None, []))
        except ArithmeticError:
            continue  # an integer no double's square can hold: malformed too
        out.update(f.key or f.measure for f in fx_entry_findings(
            dict(entry, real=even, ghost=odd, compare=compare), rcs_case)
            if f.level in levels)
    return frozenset(out)


def fx_cap_findings(entry: Dict, findings: Sequence[FxFinding], rcs_case: bool,
                    capped: bool) -> Tuple[FxFinding, ...]:
    """The findings of one entry: a fail stands only when each sample half fails on the same
    side of the same line, when neither side fails that value against itself
    (``fx_self_failing``), and in an entry that is not ``capped``; every other fail counts as
    ``warn``. The rule holds in every case, settled or not: a fail its own samples do not repeat
    is their noise. ``capped`` does not hold a MISSING effect: an unsettled length or width says
    nothing about a layer the real part shows in both halves and the ghost in neither. An extra
    one stays held (the orbit smoke noise, E.4), and the gate asks the baseline
    (``fx_unmeasured``)."""
    findings = fx_hold_noise_findings(entry, findings, rcs_case)
    if not any(f.level == VERDICT_FAIL for f in findings):
        return tuple(findings)
    split = entry.get("splitHalf") if isinstance(entry.get("splitHalf"), dict) else {}
    halves: List[set] = []
    for h in FX_SPLIT_HALF_KEYS:
        block = split.get(h) if isinstance(split.get(h), dict) else {}
        half = dict(entry, real=block.get("real"), ghost=block.get("ghost"),
                    compare=block.get("compare"))
        halves.append({f.side for f in fx_entry_findings(half, rcs_case)
                       if f.level == VERDICT_FAIL})
    noisy = fx_self_failing(entry, rcs_case)

    def stands(f: FxFinding) -> bool:
        held = capped and f.reason not in FX_MISSING_REASONS
        return not held and all(f.side in h for h in halves) \
            and (f.key or f.measure) not in noisy

    standing = tuple(replace(f, level=VERDICT_WARN, capped=True)
                     if f.level == VERDICT_FAIL and not stands(f) else f for f in findings)
    return fx_hold_few_particle_start(entry, fx_hold_sparse_emitter_phase(entry, standing))


def fx_orbit_smoke_unjudged(entry: Dict) -> bool:
    """An orbit case's smoke entry whose route draws smoke on both sides in some view
    (``FX_ENTRY_SMOKE_BOTH_SIDES``): measured and reported, never judged (the orbit smoke
    rule above)."""
    return entry.get("layer") == FX_LAYER_SMOKE and entry.get(FX_ENTRY_ORBIT) is True \
        and entry.get(FX_ENTRY_SMOKE_BOTH_SIDES) is True


def fx_hold_noise_findings(entry: Dict, findings: Sequence[FxFinding],
                           rcs_case: bool) -> Tuple[FxFinding, ...]:
    """The findings the picture's own noise explains, before the split-half rule: a warn on an
    extent key a side gives against itself (``fx_self_noisy_extents``) is dropped."""
    out: List[FxFinding] = []
    noisy: Optional[FrozenSet[str]] = None
    for f in findings:
        if f.level == VERDICT_WARN and f.key in FX_EXTENT_KEYS:
            if noisy is None:
                noisy = fx_self_noisy_extents(entry, rcs_case)
            if f.key in noisy:
                continue
        out.append(f)
    return tuple(out)


def fx_entry_skipped(entry: Dict) -> bool:
    """Both cores weak and anything drawn: the entry's measures were skipped (E.4, weak
    cores)."""
    sides = [entry.get(s) if isinstance(entry.get(s), dict) else {} for s in ("real", "ghost")]
    return fx_both_cores_weak(*(_fx_count(s, "corePx") for s in sides)) \
        and any(_fx_count(s, "envelopePx") for s in sides)


def fx_entry_empty(entry: Dict) -> bool:
    """Nothing drawn on either side, core and envelope (a smoke layer in vacuum). Two empty
    pictures agree, so the entry moves no verdict, but nothing was compared either: the gate
    asks the baseline whether the layer is empty there too (``fx_unmeasured``)."""
    sides = [entry.get(s) if isinstance(entry.get(s), dict) else {} for s in ("real", "ghost")]
    return not any(_fx_count(s, k) for s in sides for k in ("corePx", "envelopePx"))


def fx_entry_nulls(entry: Dict, rcs_case: bool) -> Tuple[str, ...]:
    """The compare keys E.4 judges in this view that are null: checks that did not run (a core
    with no unsaturated pixel has no colour, one side with no core has no shape). None for an
    entry that presence decides, that is ``skipped`` or ``empty``: their own words say it."""
    sides = [entry.get(s) if isinstance(entry.get(s), dict) else {} for s in ("real", "ghost")]
    cores = tuple(_fx_count(s, "corePx") for s in sides)
    if fx_both_cores_weak(*cores) or fx_presence_reason(entry.get("layer"), *cores) is not None:
        return ()
    compare = entry.get("compare") if isinstance(entry.get("compare"), dict) else {}
    keys = FX_AXIS_VIEW_KEYS if entry.get("view") == FX_VIEW_AXIS else FX_SIDE_VIEW_KEYS
    skip = {m + "Ratio" for m in FX_RCS_REPORT_ONLY_MEASURES} if rcs_case else set()
    return tuple(k for k in keys if k not in skip and _num(compare.get(k)) is None)


@dataclass(frozen=True)
class FxEntryVerdict:
    """One judged entry. ``reference``: shown with its would-be verdict, moves nothing (a
    heat or light case's FX entry). Its verdict is the one it counts with: a capped fail is a
    ``warn``; an entry whose measures were skipped (``fx_entry_skipped``) is ``skipped`` and one
    with nothing drawn on either side (``fx_entry_empty``) is ``empty``, which move nothing (a
    skipped one's case is raised by its ``fx-weak-core`` flag). ``nulls``: ``fx_entry_nulls``."""
    route: str
    view: str
    layer: str
    verdict: str
    findings: Tuple[FxFinding, ...]
    reference: bool
    nulls: Tuple[str, ...] = ()
    # Measured and reported, never judged (``fx_orbit_smoke_unjudged``): ``verdict`` is the
    # would-be one, its findings uncapped, and the entry moves nothing.
    unjudged: bool = False

    def to_dict(self) -> Dict[str, Any]:
        out = {"route": self.route, "view": self.view, "layer": self.layer,
               "verdict": self.verdict, "reference": self.reference,
               "reasons": [{"measure": f.measure, "level": f.level, "reason": f.reason,
                            "capped": f.capped} for f in self.findings]}
        if self.unjudged:
            out["unjudged"] = True
        return out


def judge_fx_entry(entry: Dict, rcs_case: bool, reference: bool = False,
                   unsettled: Collection[FxEntryKey] = ()) -> FxEntryVerdict:
    """One entry. The split-half rule (``fx_cap_findings``) decides which fails stand;
    ``unsettled``: the unsettled entries of its case, if any. An orbit smoke entry the orbit
    smoke rule leaves unjudged keeps its raw findings and reads its would-be verdict."""
    findings = tuple(fx_entry_findings(entry, rcs_case))
    unjudged = not reference and fx_orbit_smoke_unjudged(entry)
    if not reference and not unjudged:  # a heat or light case's entries judge nothing
        findings = fx_cap_findings(entry, findings, rcs_case,
                                   fx_entry_capped(fx_entry_key(entry), unsettled))
    verdict = VERDICT_PASS
    if not findings and fx_entry_skipped(entry):
        verdict = VERDICT_SKIPPED
    elif fx_entry_empty(entry):
        verdict = VERDICT_EMPTY
    for f in findings:
        if _RANK[f.level] > _RANK[verdict]:
            verdict = f.level
    return FxEntryVerdict(str(entry.get("route")), str(entry.get("view")),
                          str(entry.get("layer")), verdict, findings, reference,
                          fx_entry_nulls(entry, rcs_case), unjudged)


@dataclass(frozen=True)
class FxJudgement:
    """The FX half of one case. ``verdict`` / ``reasons``: the FX measures per route, each entry
    under the split-half cap, and the FX structure raise, which no cap lowers. ``would_be`` (a
    reference case only): the verdict the whole case would have had."""
    family: str
    reference: Optional[str]
    verdict: str
    reasons: Tuple[str, ...]
    routes: Tuple[Tuple[str, str], ...]
    entries: Tuple[FxEntryVerdict, ...]
    unsettled: Tuple[str, ...]
    flags: Tuple[str, ...]
    reported_only: Tuple[Dict[str, Any], ...]
    rcs_power_ratio: Optional[float]
    structure: Dict[str, Any]
    would_be: Optional[str] = None

    @property
    def capped(self) -> bool:
        """Any fail held at ``warn`` by the split-half cap."""
        return any(f.capped for e in self.entries for f in e.findings)

    def to_dict(self) -> Dict[str, Any]:
        out = {"family": self.family, "reference": self.reference, "wouldBe": self.would_be,
               "verdict": self.verdict, "reasons": list(self.reasons),
               "routes": dict(self.routes), "entries": [e.to_dict() for e in self.entries],
               "unsettled": list(self.unsettled), "flags": list(self.flags),
               "structure": dict(self.structure)}
        if self.family == FX_FAMILY_RCS:
            out["rcs"] = {"powerRatio": self.rcs_power_ratio,
                          "reportedOnly": list(self.reported_only)}
        return out


def _fx_len(value: Any) -> Optional[int]:
    if isinstance(value, list):
        return len(value)
    return value if type(value) is int else None


def fx_rcs_known_difference(sidecar: Dict) -> Optional[str]:
    """The R4 flag as PartParityFxRules.FormatRcsKnownDifference writes it, derived from
    ``fx.rcs`` (``fired`` / ``nozzles`` lists or counts); None when the block does not say,
    or when every nozzle fired at the recorded power (no difference)."""
    rcs = (fx_block(sidecar) or {}).get("rcs")
    if not isinstance(rcs, dict):
        return None
    fired, total = _fx_len(rcs.get("fired")), _fx_len(rcs.get("nozzles"))
    power = _num(rcs.get("powerRatio"))
    if fired is None or total is None:
        return None
    text = "null" if power is None else "%.3f" % power
    if fired == total and text == "1.000":
        return None
    return "%snozzles=%d/%d,power=%s" % (FLAG_RCS_KNOWN_DIFFERENCE_PREFIX, fired, total, text)


def fx_flags(sidecar: Dict, unsettled: bool) -> Tuple[str, ...]:
    """The FX flags and tags of a case, none of which fails it: those written in ``flags`` or
    ``tags``, then the ones its ``fx`` block implies and the writer left out (the union, so a
    dropped one cannot hide): ``fx-not-plateaued:<side>``, ``fx-framing-clamped``,
    ``rcs-known-difference:*``; then the ones Python decides: ``fx-unsettled`` and what was not
    measured (``FX_FLAGS_RAISE_TO_WARN``)."""
    fx = fx_block(sidecar) or {}
    out: List[str] = []
    for key in ("flags", "tags"):
        for f in sidecar.get(key) if isinstance(sidecar.get(key), list) else []:
            if isinstance(f, str) and f not in out and (
                    f == FLAG_FX_FRAMING_CLAMPED or f.startswith(TAG_FX_NOT_PLATEAUED_PREFIX)
                    or f.startswith(FLAG_RCS_KNOWN_DIFFERENCE_PREFIX)):
                out.append(f)
    plateau = fx.get("plateau") if isinstance(fx.get("plateau"), dict) else {}
    for side in FX_SIDES:
        block, tag = plateau.get(side), TAG_FX_NOT_PLATEAUED_PREFIX + side
        if isinstance(block, dict) and block.get("settled") is False and tag not in out:
            out.append(tag)
    framing = fx.get("framing")
    if isinstance(framing, dict) and framing.get("clamped") is True \
            and FLAG_FX_FRAMING_CLAMPED not in out:
        out.append(FLAG_FX_FRAMING_CLAMPED)
    if fx.get("family") == FX_FAMILY_RCS and not any(
            f.startswith(FLAG_RCS_KNOWN_DIFFERENCE_PREFIX) for f in out):
        known = fx_rcs_known_difference(sidecar)
        if known is not None:
            out.append(known)
    if unsettled:
        out.append(CAP_FX_UNSETTLED)
    if is_fx_stochastic(sidecar) and not _fx_setup_fault(sidecar):
        structure = fx.get("structure") if isinstance(fx.get("structure"), dict) else {}
        if not all(isinstance(structure.get(k), list) for k in ("fxMissingOnGhost", "fxExtraOnGhost")):
            out.append(FLAG_FX_STRUCTURE_NOT_MEASURED)
        for e in fx_entries(sidecar):
            axis = e.get("axis") if isinstance(e.get("axis"), dict) else {}
            if e.get("view") == FX_VIEW_AXIS and not (_num(axis.get("nozzleDiameterPx")) or 0.0) > 0.0:
                out.append(FLAG_FX_NOZZLE_NOT_MEASURED)
                break
        if not fx_real_effect(sidecar) and not fx_quiet_at_reached_state(sidecar):
            out.append(FLAG_FX_NO_REAL_EFFECT)
        orbit = fx_is_orbit_case(sidecar)
        for e in fx_annotate_entries(sidecar, fx_entries(sidecar)):
            if str(e.get("route")) not in FX_JUDGED_ROUTES or fx_orbit_smoke_unjudged(e):
                continue
            weak = fx_weak_core_flag(e, orbit)
            if weak is not None and weak not in out:
                out.append(weak)
    return tuple(out)


def _fx_rendered_assets(entries: Any) -> List[str]:
    """The keys of the RENDERED FX assets of one ``fx.structure`` list: an entry is a key
    string or a ``{"key", "rendered"}`` object; one that does not say it was not rendered
    counts (a writer that drops the field cannot lower a verdict)."""
    keys = []
    for e in entries if isinstance(entries, list) else []:
        if isinstance(e, str):
            keys.append(e)
        elif isinstance(e, dict) and e.get("rendered") is not False:
            keys.append(str(e.get("key")))
    return keys


# The two side views, whose length reads the plume's own (the far view's box is stretched).
FX_SIDE_VIEW_NAMES: Tuple[str, ...] = ("fx-side-a", "fx-side-b")


def fx_is_orbit_case(sidecar: Dict) -> bool:
    """Every FX case but an air one (``context`` ``air``) runs in vacuum."""
    return sidecar.get("context") != CONTEXT_AIR


def fx_rcs_multi_puff(sidecar: Dict) -> bool:
    """An rcs case whose block fired more than one nozzle (``fx.rcs.fired``)."""
    rcs = (fx_block(sidecar) or {}).get("rcs")
    fired = _fx_len(rcs.get("fired")) if isinstance(rcs, dict) else None
    return fired is not None and fired >= 2


def fx_sparse_emitter_route(sidecar: Dict, route: str) -> bool:
    """Whether every lit stock emitter of a plume case emits under one particle a frame on both
    sides of this route, as the capture measured it (``fx.emission``: the lit emitters of a side
    and the most particles a frame any of them could emit at a sample frame). Both sides hold a
    lit emitter, the same number of them, each side's ``maxPerFrame`` is above zero and under
    FX_SPARSE_EMITTER_MAX_PER_FRAME, and the two are within FX_SPARSE_EMITTER_RATE_TOLERANCE of
    each other (a ghost emitting more or less than the part is not a phase difference). A
    sidecar with no ``emission`` block (written before the field) is never sparse."""
    fx = fx_block(sidecar) or {}
    if fx.get("family") != FX_FAMILY_PLUME:
        return False
    emission = fx.get("emission") if isinstance(fx.get("emission"), dict) else {}
    rates: List[float] = []
    emitters: List[int] = []
    for side in ("real", FX_ROUTE_PARTICLE_SIDE.get(route, "")):
        block = emission.get(side) if isinstance(emission.get(side), dict) else {}
        count, rate = block.get("emitters"), _num(block.get("maxPerFrame"))
        if type(count) is not int or count < 1 or rate is None \
                or not 0.0 < rate < FX_SPARSE_EMITTER_MAX_PER_FRAME:
            return False
        emitters.append(count)
        rates.append(rate)
    return emitters[0] == emitters[1] \
        and abs(rates[0] - rates[1]) <= FX_SPARSE_EMITTER_RATE_TOLERANCE * max(rates)


def fx_hold_sparse_emitter_phase(entry: Dict, findings: Sequence[FxFinding]) -> Tuple[FxFinding, ...]:
    """The sparse emitter phase rule over an entry's standing findings: on a flame entry of a
    sparse route (``FX_ENTRY_SPARSE_EMITTER``) whose fails are all origin or colour, each no
    further out than FX_SPARSE_EMITTER_MAX_SEVERITY fail lines, those fails read ``warn``
    (``held_by``). Any other fail in the entry, or one further out, leaves every fail standing:
    a moved, longer, wider or turned flame is not a one-frame particle age."""
    if entry.get(FX_ENTRY_SPARSE_EMITTER) is not True or entry.get("layer") != FX_LAYER_FLAME:
        return tuple(findings)
    fails = [f for f in findings if f.level == VERDICT_FAIL]
    if not fails or any(f.measure not in FX_SPARSE_EMITTER_MEASURES or not f.key
                        or not f.severity <= FX_SPARSE_EMITTER_MAX_SEVERITY for f in fails):
        return tuple(findings)
    return tuple(replace(f, level=VERDICT_WARN, held_by=FLAG_FX_SPARSE_EMITTER_PHASE)
                 if f.level == VERDICT_FAIL else f for f in findings)


def fx_real_start_scatter(entry: Dict) -> Optional[float]:
    """How far apart the real side's two sample halves start in a side view's flame, over the
    length of a metre of thrust axis on the tile (``axis.dirPx``), so views of another scale
    compare; None when it is not such an entry or a half has no origin."""
    if entry.get("layer") != FX_LAYER_FLAME or entry.get("view") not in FX_SIDE_VIEW_NAMES:
        return None
    scale = _fx_axis_scale(entry)
    split = entry.get("splitHalf") if isinstance(entry.get("splitHalf"), dict) else {}
    starts = []
    for h in FX_SPLIT_HALF_KEYS:
        half = split.get(h) if isinstance(split.get(h), dict) else {}
        real = half.get("real") if isinstance(half.get("real"), dict) else {}
        starts.append(_num(real.get("originPx")))
    if scale is None or None in starts:
        return None
    return abs(starts[0] - starts[1]) / scale


def _fx_axis_scale(entry: Dict) -> Optional[float]:
    axis = entry.get("axis") if isinstance(entry.get("axis"), dict) else {}
    d = axis.get("dirPx")
    if not (isinstance(d, list) and len(d) >= 2 and None not in (_num(d[0]), _num(d[1]))):
        return None
    return math.hypot(d[0], d[1]) or None


def fx_route_live_particles(sidecar: Dict, route: str) -> Optional[float]:
    """The live particles of a plume case's route, the fuller side's mean (``fx.particles``);
    None unless both sides hold some."""
    fx = fx_block(sidecar) or {}
    if fx.get("family") != FX_FAMILY_PLUME:
        return None
    particles = fx.get("particles") if isinstance(fx.get("particles"), dict) else {}
    counts = []
    for side in ("real", FX_ROUTE_PARTICLE_SIDE.get(route, "")):
        block = particles.get(side) if isinstance(particles.get(side), dict) else {}
        counts.append(_num(block.get("count")))
    return max(counts) if all(c is not None and c > 0.0 for c in counts) else None


def fx_hold_few_particle_start(entry: Dict, findings: Sequence[FxFinding]) -> Tuple[FxFinding, ...]:
    """The few particle start rule over an entry's standing findings: a flame's origin fail, when
    it is the entry's only one, reads ``warn`` within both the real side's own start scatter on
    the route (``FX_ENTRY_START_SCATTER``) and the mean gap between two live particles."""
    fails = [f for f in findings if f.level == VERDICT_FAIL]
    scatter, count = _num(entry.get(FX_ENTRY_START_SCATTER)), _num(entry.get(FX_ENTRY_PARTICLES))
    scale = _fx_axis_scale(entry)
    if len(fails) != 1 or fails[0].key != "originDeltaPx" or None in (scatter, count, scale) \
            or entry.get("layer") != FX_LAYER_FLAME:
        return tuple(findings)
    compare = entry.get("compare") if isinstance(entry.get("compare"), dict) else {}
    real = entry.get("real") if isinstance(entry.get("real"), dict) else {}
    delta, length = _num(compare.get("originDeltaPx")), _num(real.get("lengthPx"))
    if delta is None or length is None or abs(delta) > scatter * scale + FX_FEW_PARTICLE_SLACK_PX \
            or abs(delta) * count > length:
        return tuple(findings)
    return tuple(replace(f, level=VERDICT_WARN, held_by=FLAG_FX_FEW_PARTICLE_START)
                 if f is fails[0] else f for f in findings)


def fx_annotate_entries(sidecar: Dict, entries: Sequence[Dict]) -> List[Dict]:
    """Copies of a case's entries with what the judge reads from the case around them
    (``FX_ENTRY_*``): the orbit context, an rcs fan, the route's plume length in nozzle
    diameters on its axis view (the longest real side view of that route and layer), and
    whether both sides of the route draw smoke (any smoke pixel in some view)."""
    orbit = fx_is_orbit_case(sidecar)
    multi = fx_rcs_multi_puff(sidecar)
    longest: Dict[Tuple[str, str], float] = {}
    smoke: Dict[str, List[bool]] = {}
    for e in entries:
        route, layer = str(e.get("route")), str(e.get("layer"))
        real = e.get("real") if isinstance(e.get("real"), dict) else {}
        ghost = e.get("ghost") if isinstance(e.get("ghost"), dict) else {}
        if e.get("view") in FX_SIDE_VIEW_NAMES:
            length = _num(real.get("lengthPx"))
            if length is not None and length > longest.get((route, layer), 0.0):
                longest[(route, layer)] = length
        if layer == FX_LAYER_SMOKE:
            seen = smoke.setdefault(route, [False, False])
            seen[0] = seen[0] or _fx_count(real, "envelopePx") > 0 or _fx_count(real, "corePx") > 0
            seen[1] = seen[1] or _fx_count(ghost, "envelopePx") > 0 or _fx_count(ghost, "corePx") > 0
    scatter: Dict[str, float] = {}
    for e in entries:
        own = fx_real_start_scatter(e)
        if own is not None:
            scatter[str(e.get("route"))] = max(own, scatter.get(str(e.get("route")), 0.0))
    out: List[Dict] = []
    for e in entries:
        route, layer = str(e.get("route")), str(e.get("layer"))
        a = dict(e)
        a[FX_ENTRY_ORBIT] = orbit
        a[FX_ENTRY_START_SCATTER] = scatter.get(route)
        a[FX_ENTRY_PARTICLES] = fx_route_live_particles(sidecar, route)
        a[FX_ENTRY_MULTI_PUFF] = multi
        a[FX_ENTRY_SMOKE_BOTH_SIDES] = all(smoke.get(route, [False, False]))
        a[FX_ENTRY_SPARSE_EMITTER] = fx_sparse_emitter_route(sidecar, route)
        axis = e.get("axis") if isinstance(e.get("axis"), dict) else {}
        nozzle = _num(axis.get("nozzleDiameterPx"))
        if e.get("view") == FX_VIEW_AXIS and nozzle and nozzle > 0.0 and (route, layer) in longest:
            a[FX_ENTRY_PLUME_DIAMETERS] = longest[(route, layer)] / nozzle
        out.append(a)
    return out


def fx_quiet_at_reached_state(sidecar: Dict) -> bool:
    """Neither side drew anything at a state both reached: the engine ignited, both plateaus
    settled, and every entry is empty on both sides (a jet at 30 % in the air: stock and the
    ghost both draw nothing). The two pictures agree; ``fx-no-real-effect`` stands down."""
    fx = fx_block(sidecar) or {}
    drive = fx.get("drive") if isinstance(fx.get("drive"), dict) else {}
    plateau = fx.get("plateau") if isinstance(fx.get("plateau"), dict) else {}
    settled = all(isinstance(plateau.get(side), dict) and plateau[side].get("settled") is True
                  for side in ("real", "ghost"))
    entries = fx_entries(sidecar)
    return (drive.get("ignited") is True and settled and bool(entries)
            and not any(_fx_count(e.get(side), "envelopePx")
                        for e in entries for side in ("real", "ghost")))


def judge_fx(sidecar: Dict) -> Optional[FxJudgement]:
    """The FX half of a case (E.4), None for a case with no ``fx`` block. A plume or rcs
    case: each judged entry's measures, worst per route, each reason
    ``<route>:<view>:<layer>:<reason>``, raised to fail by a rendered FX asset missing or
    extra on the ghost; a case without its entries, or one that contradicts itself
    (``fx_contradictions``), is ``error``. The ``all`` route of an rcs
    case is never judged, and neither are the entries of a heat or light case: a lamp's
    ``flame`` layer is the Waterfall flare its ghost leaves out (E.6)."""
    fx = fx_block(sidecar)
    if fx is None:
        return None
    family = str(fx.get("family"))
    stochastic = family in FX_STOCHASTIC_FAMILIES
    rcs_case = family == FX_FAMILY_RCS
    reference = REFERENCE_WATERFALL if stochastic \
        and fx.get("reference") == REFERENCE_WATERFALL else None
    entries: List[FxEntryVerdict] = []
    reported: List[Dict[str, Any]] = []
    judged = fx_annotate_entries(sidecar, [e for e in fx_entries(sidecar)
                                           if str(e.get("route")) in FX_JUDGED_ROUTES])
    loose = fx_unsettled_entries([e for e in judged if not fx_orbit_smoke_unjudged(e)]) \
        if stochastic else {}
    unsettled = [fx_reason(*key, why) for key, why in loose.items()]
    for e in judged:
        route = str(e.get("route"))
        entries.append(judge_fx_entry(e, rcs_case, reference=not stochastic, unsettled=loose))
        if rcs_case:
            compare = e.get("compare") if isinstance(e.get("compare"), dict) else {}
            reported.append({"route": route, "view": e.get("view"), "layer": e.get("layer"),
                             "length": _num(compare.get("lengthRatio")),
                             "width": _num(compare.get("widthRatio")),
                             "brightness": _num(compare.get("brightnessRatio"))})
    verdict = VERDICT_PASS
    reasons: List[str] = []
    routes: List[Tuple[str, str]] = []
    missing: List[str] = []
    extra: List[str] = []
    structure = fx.get("structure") if isinstance(fx.get("structure"), dict) else {}
    if stochastic:
        for route in FX_JUDGED_ROUTES:
            worst = VERDICT_PASS
            for j in entries:
                if j.route != route or j.unjudged:
                    continue
                reasons.extend(fx_reason(route, j.view, j.layer, f.reason) for f in j.findings)
                if _RANK[j.verdict] > _RANK[worst]:
                    worst = j.verdict
            routes.append((route, worst))
            if _RANK[worst] > _RANK[verdict]:
                verdict = worst
        missing = _fx_rendered_assets(structure.get("fxMissingOnGhost"))
        extra = _fx_rendered_assets(structure.get("fxExtraOnGhost"))
        if missing or extra:
            reasons.extend("missing-fx:%s" % k for k in missing)
            reasons.extend("extra-fx:%s" % k for k in extra)
            verdict = VERDICT_FAIL
        have = {(j.route, j.view, j.layer) for j in entries}
        lost = [k for k in fx_expected_entries(family, False)
                if k[0] in FX_JUDGED_ROUTES and k not in have]
        if lost and not _fx_setup_fault(sidecar):
            reasons.insert(0, "fx-no-entries:%d lost, first %s:%s:%s" % ((len(lost),) + lost[0]))
            verdict = VERDICT_ERROR
    flags = fx_flags(sidecar, bool(unsettled))
    if stochastic and reference is None:
        seen = {f.reason for j in entries if not j.unjudged for f in j.findings}
        flags += tuple(FLAG_OWNER_FLAGGED_PREFIX + r for r in OWNER_FLAGGED_REASONS if r in seen)
    for held in (FLAG_FX_SPARSE_EMITTER_PHASE, FLAG_FX_FEW_PARTICLE_START):
        if any(f.held_by == held for j in entries for f in j.findings):
            flags += (held,)
            reasons.append("flag:%s" % held)
    for f in flags:
        if f.split(":", 1)[0] in FX_FLAGS_RAISE_TO_WARN:
            reasons.append("flag:%s" % f)
            if _RANK[VERDICT_WARN] > _RANK[verdict]:
                verdict = VERDICT_WARN
    contradictions = fx_contradictions(sidecar)
    if contradictions:
        reasons[:0] = contradictions
        verdict = VERDICT_ERROR
    rcs = fx.get("rcs") if isinstance(fx.get("rcs"), dict) else {}
    return FxJudgement(
        family, reference, verdict, tuple(reasons), tuple(routes), tuple(entries),
        tuple(unsettled), flags, tuple(reported),
        _num(rcs.get("powerRatio")) if rcs_case else None,
        {"missing": missing, "extra": extra,
         "fxDiffers": _fx_len(structure.get("fxDiffers")) or 0,
         "lightsDiffer": _fx_len(structure.get("lightsDiffer")) or 0})


def apply_fx(sidecar: Dict, verdict: str, reasons: List[str]) -> Tuple[str, Optional[FxJudgement]]:
    """Fold the FX half into a case's verdict (E.4): the worse of the body and the FX, whose
    entries are already under the split-half cap (a measure that did not converge never
    fails). The body routes, the structure raise and the settled entries keep their verdict:
    no unsettled sample is in them. Appends to ``reasons``, with ``REASON_FX_UNSETTLED`` when
    only capped fails keep the case from ``fail``."""
    fx = judge_fx(sidecar)
    if fx is None:
        return verdict, None
    reasons.extend(fx.reasons)
    if _RANK[fx.verdict] > _RANK[verdict]:
        verdict = fx.verdict
    if fx.capped and verdict == VERDICT_WARN:
        reasons.append(REASON_FX_UNSETTLED)
    return verdict, fx


def apply_fx_reference(verdict: str, fx: Optional[FxJudgement]) -> Tuple[str, Optional[FxJudgement]]:
    """The reference class (E.6): a Waterfall plume or rcs case keeps its would-be verdict
    for display and reads ``reference``, unless it is an ``error`` (a setup fault or a
    writer contradiction is not a finding about the ghost)."""
    if fx is None or fx.reference is None or verdict == VERDICT_ERROR:
        return verdict, fx
    return VERDICT_REFERENCE, replace(fx, would_be=verdict)


# --- the FX control judges (E.5, PartParityFxRules.JudgeFxControl) ------------------------

# Control -> (measures that must fail, measures that must pass).
FX_CONTROL_MEASURES: Dict[str, Tuple[Tuple[str, ...], Tuple[str, ...]]] = {
    "ctl-fx-plume-off": (("presence",), ()),
    "ctl-fx-plume-off-air": (("presence",), ()),
    "ctl-fx-plume-short": (("length",), ("presence", "colour")),
    "ctl-fx-plume-hue": (("colour",), ("presence", "length")),
    "ctl-fx-plume-shift": (("origin", "lateral"), ("length", "colour")),
    "ctl-fx-smoke-dropped": (("smoke",), ("presence",)),
}


def _color_fails(m: Any) -> bool:
    """``PartParitySweepPlan.ColorFails``."""
    return isinstance(m, dict) and (_num(m.get("colorBlobPx")) or 0) > COLOR_BLOB_FAIL_PX


def judge_fx_control(cid: str, sidecar: Optional[Dict]) -> Tuple[str, str]:
    """``PartParityFxRules.JudgeFxControl`` / ``JudgeHeatEventsDroppedControl`` over a
    control's sidecar. The evidence is the event-route entries (the control's pair, its
    ``real`` side the intact one); a measure fails when any entry fails it. Stricter than
    the C# judge in two ways: a plume control whose intact side has no flame core proves
    nothing (``ctl-fx-real-vs-real`` would pass on two empty pictures), and
    ``ctl-fx-plume-off``'s recorded event must be ``EngineIgnited``."""
    if not isinstance(sidecar, dict):
        return CONTROLS_BAD, "no sidecar"
    if _fx_setup_fault(sidecar):
        setup = sidecar.get("setup") if isinstance(sidecar.get("setup"), dict) else {}
        return CONTROLS_BAD, "setup %s" % (setup.get("status") or "<none>")
    proof = sidecar.get("stateProof") if isinstance(sidecar.get("stateProof"), dict) else {}
    events = proof.get("events") if isinstance(proof.get("events"), list) else []
    views = sidecar.get("views")
    views = [v for v in views if isinstance(v, dict)] if isinstance(views, list) else []
    if cid == "ctl-heat-events-dropped":
        if proof.get("reached") is not True:
            return CONTROLS_BAD, "the press never reached heat-hot"
        if not events:
            return CONTROLS_BAD, "no event recorded"
        if not any(_color_fails(v) for v in views):
            return CONTROLS_BAD, "the event-route views pass on colour"
        return CONTROLS_OK, ""
    if cid in ("ctl-plate-light-off", "ctl-plate-light-off-point"):
        plate = (fx_block(sidecar) or {}).get("plate")
        lit = _num(plate.get("litPct")) if isinstance(plate, dict) else None
        if lit is None or lit < PLATE_LIT_MIN_PCT:
            return CONTROLS_BAD, "the real side is under the plate floor"
        if not any(_shape_fails(v) or _color_fails(v) for v in views):
            return CONTROLS_BAD, "the plate views pass"
        return CONTROLS_OK, ""
    entries = [e for e in fx_entries(sidecar) if e.get("route") == ROUTE_EVENT]
    have = {(str(e.get("route")), str(e.get("view")), str(e.get("layer"))) for e in entries}
    if any(k not in have for k in fx_expected_entries(None, True)):
        return CONTROLS_BAD, "the event-route entries are incomplete"
    real_env = any(_fx_count(e.get("real"), "envelopePx") for e in entries)
    ghost_env = any(_fx_count(e.get("ghost"), "envelopePx") for e in entries)
    body_real = any(_num(v.get("realPx")) for v in views)
    body_ghost = any(_num(v.get("ghostPx")) for v in views)
    if cid == "ctl-empty":
        if real_env or ghost_env or body_real or body_ghost:
            return CONTROLS_BAD, "a layer is covered"
        return CONTROLS_OK, ""
    if cid == "ctl-ghost-absent":
        if ghost_env or body_ghost:
            return CONTROLS_BAD, "a ghost layer is covered"
        return (CONTROLS_OK, "") if real_env else (CONTROLS_BAD, "the real side is not covered")
    core = max((_fx_count(e.get("real"), "corePx") for e in entries
                if e.get("layer") == FX_LAYER_FLAME), default=0)
    if core < FX_PRESENCE_MIN_PX:
        return CONTROLS_BAD, "no real core"
    failing = {m for e in entries for m in fx_failing_measures(e)}
    if cid in ("ctl-fx-real-vs-real", "ctl-fx-real-vs-real-air"):
        if failing:
            return CONTROLS_BAD, "fails %s" % ",".join(m for m in FX_MEASURES if m in failing)
        return CONTROLS_OK, ""
    if cid not in FX_CONTROL_MEASURES:
        return CONTROLS_BAD, "not an FX control: %s" % cid
    if cid.startswith("ctl-fx-plume-off") and not any(
            isinstance(e, dict) and e.get("type") == EVENT_ENGINE_IGNITED for e in events):
        return CONTROLS_BAD, "no %s recorded" % EVENT_ENGINE_IGNITED
    must_fail, must_pass = FX_CONTROL_MEASURES[cid]
    for m in must_fail:
        if m not in failing:
            return CONTROLS_BAD, "%s passes" % m
    for m in must_pass:
        if m in failing:
            return CONTROLS_BAD, "%s fails" % m
    return CONTROLS_OK, ""


def control_not_applicable(cid: Any, outcome: Any) -> bool:
    """An optional control recorded ``n/a`` (no eligible subject on the install): met, and
    it owes no sidecar. A required control's ``n/a`` is a problem."""
    return cid in OPTIONAL_CONTROL_IDS and outcome == CONTROLS_NOT_APPLICABLE


# --- the press gate and the documents -----------------------------------------------------

def fx_press_failed(status: Any, detail: Any, sidecar: Optional[Dict]) -> bool:
    """A press that did nothing under a status of its own (E.5: an RCS that never fires, a
    lamp that never lights): a lamp under the plate floor (``plate-not-lit``); an rcs press
    that fired NOTHING, which is ``rcs-input-mismatch`` (the RCS group books ``RCSActivated``
    at zero input, so it does not time out) with an empty ``fired`` set in ``fx.rcs`` or in
    the detail. A press that fired other nozzles than predicted is a wrong prediction, not a
    dead press path."""
    if status == SETUP_PLATE_NOT_LIT:
        return True
    if status != SETUP_RCS_INPUT_MISMATCH:
        return False
    rcs = (fx_block(sidecar) or {}).get("rcs")
    if isinstance(rcs, dict) and rcs.get("fired") is not None:
        return _fx_len(rcs.get("fired")) == 0
    return isinstance(detail, str) and "fired=[]" in detail


def fx_case_counts(cases: Iterable["CaseVerdict"]) -> Optional[Dict[str, Any]]:
    """The FX counts of a sweep (None without an FX case): the cases per family, the
    reference ones and their would-be verdicts, how many carry each FX flag kind, and the
    thresholds that judged them."""
    judged = [c for c in cases if c.fx is not None]
    if not judged:
        return None
    flags: Dict[str, int] = {}
    would: Dict[str, int] = {}
    families: Dict[str, int] = {}
    for c in judged:
        families[c.fx.family] = families.get(c.fx.family, 0) + 1
        for kind in {f.split(":", 1)[0] for f in c.fx.flags}:
            flags[kind] = flags.get(kind, 0) + 1
        if c.verdict == VERDICT_REFERENCE:
            would[str(c.fx.would_be)] = would.get(str(c.fx.would_be), 0) + 1
    return {"cases": len(judged), "families": dict(sorted(families.items())),
            "reference": sum(would.values()), "referenceWouldBe": dict(sorted(would.items())),
            "flags": dict(sorted(flags.items())), "thresholds": dict(FX_THRESHOLDS)}


def fx_summary(cases: Iterable["CaseVerdict"]) -> str:
    """`` reference=<n>`` (E.6) on an FX sweep's summary line, empty otherwise."""
    counts = fx_case_counts(cases)
    return "" if counts is None else " reference=%d" % counts["reference"]


# ---------------------------------------------------------------------------
# Per-view and per-case verdicts.
# ---------------------------------------------------------------------------

def _num(value: Any) -> Optional[float]:
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        return None
    if isinstance(value, float) and (math.isnan(value) or math.isinf(value)):
        return None
    try:
        return float(value)
    except OverflowError:  # a JSON integer no float holds
        return None


@dataclass(frozen=True)
class ViewVerdict:
    view: str
    verdict: str
    reasons: Tuple[str, ...]
    shape_blob_px: int
    shape_blob_pct: Optional[float]
    color_blob_px: int


def judge_view(view: Dict) -> ViewVerdict:
    """One view: ``fail`` when either largest shape blob exceeds SHAPE_BLOB_FAIL_PCT of
    the box area or SHAPE_BLOB_FAIL_PX, or the largest colour blob exceeds
    COLOR_BLOB_FAIL_PX; ``warn`` at WARN_FRACTION of those lines; else ``pass``. A
    percentage the C# side could not compute (null: no box area) is not judged."""
    name = str(view.get("view") or "?")
    blob_px = int(max(_num(view.get("realOnlyBlobPx")) or 0, _num(view.get("ghostOnlyBlobPx")) or 0))
    pcts = [p for p in (_num(view.get("realOnlyBlobPct")), _num(view.get("ghostOnlyBlobPct")))
            if p is not None]
    blob_pct = max(pcts) if pcts else None
    color_px = int(_num(view.get("colorBlobPx")) or 0)

    def over(scale: float) -> List[str]:
        hits = []
        if blob_px > SHAPE_BLOB_FAIL_PX * scale:
            hits.append("shape-blob-px:%s=%d" % (name, blob_px))
        if blob_pct is not None and blob_pct > SHAPE_BLOB_FAIL_PCT * scale:
            hits.append("shape-blob-pct:%s=%.3f" % (name, blob_pct))
        if color_px > COLOR_BLOB_FAIL_PX * scale:
            hits.append("color-blob-px:%s=%d" % (name, color_px))
        return hits

    fail = over(1.0)
    if fail:
        return ViewVerdict(name, VERDICT_FAIL, tuple(fail), blob_px, blob_pct, color_px)
    warn = over(WARN_FRACTION)
    if warn:
        return ViewVerdict(name, VERDICT_WARN, tuple(warn), blob_px, blob_pct, color_px)
    return ViewVerdict(name, VERDICT_PASS, (), blob_px, blob_pct, color_px)


@dataclass(frozen=True)
class CaseVerdict:
    case_id: str
    part: Optional[str]
    skin: Optional[str]
    source: Optional[str]
    verdict: str
    reasons: Tuple[str, ...]
    worst_view: Optional[str]
    max_shape_blob_px: int
    max_shape_blob_pct: Optional[float]
    max_color_blob_px: int
    setup_status: Optional[str]
    # A state case only (design D.6); a stowed case leaves them empty and its verdicts
    # document entry carries exactly the keys it carried before P6.
    state: Optional[str] = None
    family: Optional[str] = None
    context: Optional[str] = None
    routes: Tuple["RouteJudgement", ...] = ()
    state_flags: Tuple[str, ...] = ()
    # A P8 FX case only (design E.4): the FX half of the verdict.
    fx: Optional["FxJudgement"] = None
    # A P7 motion case only (Appendix H.3): the motion judgement.
    motion: Optional["MotionJudgement"] = None
    # A P9 burst or dust case only (Appendix G.3, G.4): the burst or dust judgement.
    burst: Optional["BurstJudgement"] = None

    @property
    def is_state_case(self) -> bool:
        return self.state is not None

    def to_dict(self) -> Dict[str, Any]:
        out = {"caseId": self.case_id, "part": self.part, "skin": self.skin,
               "source": self.source, "verdict": self.verdict,
               "reasons": list(self.reasons), "worstView": self.worst_view,
               "maxShapeBlobPx": self.max_shape_blob_px,
               "maxShapeBlobPct": self.max_shape_blob_pct,
               "maxColorBlobPx": self.max_color_blob_px,
               "setupStatus": self.setup_status}
        if self.is_state_case:
            out.update({"state": self.state, "family": self.family, "context": self.context,
                        "routes": {r.route: r.to_dict() for r in self.routes},
                        "stateFlags": list(self.state_flags)})
        if self.fx is not None:
            out["fx"] = self.fx.to_dict()
        if self.motion is not None:
            out["motion"] = self.motion.to_dict()
        if self.burst is not None:
            out[self.burst.kind] = self.burst.to_dict()
        return out


_NON_VISUAL_FALLBACK_RE = re.compile(r"(^|/)Waterfall(/|$)|mask[^/]*$", re.IGNORECASE)


def is_non_visual(entry: Dict) -> bool:
    """A renderer the ghost leaves out by design: the C# ``nonVisual`` reason
    (``depth-mask`` / ``fx`` from its shader names, ``no-mesh``). A sidecar written before that key
    existed carries no shader, so its path decides: under a ``Waterfall`` segment, or a
    leaf name containing ``mask``."""
    if "nonVisual" in entry:
        return bool(entry.get("nonVisual"))
    return bool(_NON_VISUAL_FALLBACK_RE.search(str(entry.get("key") or "")))


def visible_rendered_differs(structure: Any) -> List[Dict]:
    """The ``renderedDiffers`` entries that say something about the ghost: every one but a
    renderer that draws nothing a picture can show (its ``nonVisual``). An engine that is off
    keeps its Waterfall plume mesh switched on and invisible while the ghost switches it off;
    a plume the ghost draws and the real part does not is a difference and stays in. No path
    fallback: a sidecar without the key says nothing, and a mesh whose name merely contains
    "mask" must not hide from the gate."""
    raw = structure.get("renderedDiffers") if isinstance(structure, dict) else None
    out = []
    for e in raw or []:
        if not isinstance(e, dict):
            continue
        reason = e.get("nonVisual")
        if reason and not (reason == "fx" and rendered_diff_group(e) == GROUP_DRAWN):
            continue
        out.append(e)
    return out


def rendered_diff_group(entry: Dict) -> str:
    """``hidden`` (the real side draws it, the ghost does not) or ``drawn``."""
    pair = (str(entry.get("real")).lower(), str(entry.get("ghost")).lower())
    return GROUP_HIDDEN if pair == ("true", "false") else GROUP_DRAWN


def _rendered_entries(entries: Any) -> List[str]:
    """The keys of RENDERED structure entries that are not non-visual (``is_non_visual``)."""
    keys = []
    for e in entries or []:
        if isinstance(e, dict) and e.get("rendered") is True and not is_non_visual(e):
            keys.append(str(e.get("key")))
    return keys


# PartParityCaseRules.TagContextDependent: wheels, suspension, legs and ground parts,
# whose orbital pose (suspension at full droop, bogies tilted) is not the landed pose
# the ghost keeps by design (owner ruling 2026-11-22: no suspension modelling). Their
# picture differences cap at warn; a missing / extra rendered mesh or a skin mismatch
# still fails.
TAG_CONTEXT_DEPENDENT = "context-dependent"
REASON_CONTEXT_POSE = "context-pose:picture differences capped at warn"
# A part whose real side carries a depth mask the ghost skips by design (owner ruling
# 2026-11-22) is judged like any other: the capture repairs the real mask to the
# depth-only look a player sees (PartParityDepthMaskRepair, design 4.2 step 0), so its
# pictures match the ghost's. A mask the repair could not fix makes the case the setup
# fault ``depth-mask-unrepaired`` (SETUP_DEPTH_MASK_UNREPAIRED), an ``error``.


SKIN_B9_MODULE = "ModuleB9PartSwitch"
SKIN_FLAG_MISMATCH = "skin-mismatch"
# PartParityCaseCapture.FlagGhostNotBuilt: the ghost build failed, so the C# side wrote
# no skin proof flags (it computes them only for a built ghost).
FLAG_GHOST_NOT_BUILT = "ghost-not-built"
SKIN_FLAG_NOT_MODELLED_B9 = "skin-not-modelled:b9"


def skin_flags(skin: Optional[Dict]) -> Tuple[str, ...]:
    """The ghost-defect skin flags, exactly ``PartParitySkinRules.GhostFlags``: no module,
    no flags; a B9 module whose ghost name is null is ``skin-not-modelled:b9`` (the builder
    recorded no subtype, or the subtype carries texture, material or module rules it does not
    apply); otherwise ``skin-mismatch`` when real and ghost differ
    case-insensitively, a null on one side only counting as a difference."""
    if not isinstance(skin, dict) or skin.get("module") is None:
        return ()
    real, ghost = skin.get("real"), skin.get("ghost")
    if skin.get("module") == SKIN_B9_MODULE and ghost is None:
        return (SKIN_FLAG_NOT_MODELLED_B9,)
    if (real is None) != (ghost is None) or (
            real is not None and str(real).lower() != str(ghost).lower()):
        return (SKIN_FLAG_MISMATCH,)
    return ()


def judge_skin(skin: Optional[Dict], ghost_built: bool = True) -> Tuple[Optional[str], Tuple[str, ...]]:
    """The skin proof. Returns (verdict or None, reasons). ``requested != real`` (exact)
    is a setup fault (``error``); ``skin-mismatch`` (``skin_flags``) is a ghost defect
    (``fail``) even when the pictures look alike; ``skin-not-modelled:b9`` is a known
    builder gap, reported as ``warn``."""
    if not isinstance(skin, dict):
        return None, ()
    requested, real, ghost = skin.get("requested"), skin.get("real"), skin.get("ghost")
    if requested is not None and real != requested:
        return VERDICT_ERROR, ("skin-not-applied:requested=%s real=%s" % (requested, real),)
    if not ghost_built:
        return None, ()
    flags = skin_flags(skin)
    if SKIN_FLAG_MISMATCH in flags:
        return VERDICT_FAIL, ("skin-mismatch:real=%s ghost=%s" % (real, ghost),)
    if SKIN_FLAG_NOT_MODELLED_B9 in flags:
        return VERDICT_WARN, (SKIN_FLAG_NOT_MODELLED_B9,)
    return None, ()


def skin_flag_disagreement(sidecar: Dict) -> Optional[str]:
    """None when the sidecar's own ``skin-*`` flags (written by the C# runner) equal the
    flags this module derives from its ``skin`` block; else the difference. Only a case
    with views and a built ghost is compared (the C# side computes the flags only for a
    built ghost; a failed build is flagged ``ghost-not-built`` and still captures views)."""
    if not isinstance(sidecar, dict) or not sidecar.get("views"):
        return None
    if FLAG_GHOST_NOT_BUILT in (sidecar.get("flags") or []):
        return None
    wrote = sorted(f for f in sidecar.get("flags") or []
                   if isinstance(f, str) and f.startswith("skin-") and f != "skin-not-applied")
    derived = sorted(skin_flags(sidecar.get("skin")))
    if wrote == derived:
        return None
    return "skin flags: sidecar=%s derived=%s" % (",".join(wrote) or "-", ",".join(derived) or "-")


@dataclass(frozen=True)
class RouteJudgement:
    """One judged route of a case: the view rules, the structural raise and the caps."""
    route: Optional[str]
    verdict: str
    reasons: Tuple[str, ...]
    worst_view: Optional[str]
    max_shape_blob_px: int
    max_shape_blob_pct: Optional[float]
    max_color_blob_px: int

    def to_dict(self) -> Dict[str, Any]:
        return {"route": self.route, "verdict": self.verdict, "reasons": list(self.reasons),
                "worstView": self.worst_view, "maxShapeBlobPx": self.max_shape_blob_px,
                "maxShapeBlobPct": self.max_shape_blob_pct,
                "maxColorBlobPx": self.max_color_blob_px}


# The air case's canopy cap (design D.4): a canopy follows the airflow and wobbles while
# the ghost's holds its sampled pose, so a picture fail whose only structural difference
# is a renderer ROTATION within the measured tilt + wobble + this margin caps at warn.
CANOPY_ROTATION_MARGIN_DEG = 1.0
# PartParityStateRules.CanopyWindowDeg: the capture waits for tilt + wobble under this;
# a capture at or over it is the 4 s timeout one (tagged canopy-wobble:<deg>), which the
# cap refuses. So the bound never exceeds CANOPY_ROTATION_CEILING_DEG.
CANOPY_WINDOW_DEG = 3.0
CANOPY_ROTATION_CEILING_DEG = CANOPY_WINDOW_DEG + CANOPY_ROTATION_MARGIN_DEG
# stateProof.canopy's canopy transform name (ModuleParachute.canopyName), written by the
# air context (S7) and listed in PartParityJson.CanopyKeys / CANOPY_KEYS; a sidecar whose
# value is null or empty is never capped.
CANOPY_TRANSFORM_KEY = "transform"
REASON_CANOPY_AIRFLOW = "canopy-airflow:picture differences capped at warn"
# PartParityStructure.PositionToleranceM / RotationToleranceDeg / ScaleTolerancePct: a
# transformDiffers entry exceeds at least one tolerance; the canopy cap needs scale inside its
# tolerance and position inside its tolerance plus the arc the allowed rotation sweeps at the
# entry's lever arm (canopy_position_allowance_m).
STRUCTURE_POSITION_TOLERANCE_M = 0.001
STRUCTURE_ROTATION_TOLERANCE_DEG = 0.5
STRUCTURE_SCALE_TOLERANCE_PCT = 1.0
# A clean structure (no transformDiffers at all) on an air case in its window is a canopy
# turn under the structure's own 0.5 deg rotation tolerance; it explains a picture fail only
# when the measured turn (|tilt| + |wobble|) is at least this. Below it, even a 5 m lever arm
# sweeps under 1 cm, under a pixel at the air tiles' scale, so the pictures cannot differ
# because of it.
CANOPY_MIN_TURN_DEG = 0.1


@dataclass(frozen=True)
class CanopyCap:
    """What the air case's canopy cap allows: renderer rotations up to ``bound_deg``, on
    renderers under the canopy transform ``transform`` only."""
    bound_deg: float
    transform: str
    # The measured turn |tilt| + |wobble| (the bound without its margin).
    turn_deg: float = 0.0


def canopy_cap_for(sidecar: Dict) -> Optional[CanopyCap]:
    """The canopy cap of an air case (design D.4), or None (no cap). It needs: context
    ``air``; numeric ``stateProof.canopy.tiltDeg`` and ``wobbleDeg`` whose absolute sum is
    under ``CANOPY_WINDOW_DEG`` (the capture found its window; a timeout capture is not
    capped) and no ``canopy-wobble:<deg>`` marker in ``tags`` or ``flags`` (the same
    timeout, wherever the C# side writes it); a non-empty ``stateProof.canopy.transform``
    naming the canopy transform. The bound is |tilt| + |wobble| + 1 deg, never over
    ``CANOPY_ROTATION_CEILING_DEG``."""
    if not isinstance(sidecar, dict) or sidecar.get("context") != CONTEXT_AIR:
        return None
    markers = [m for key in ("tags", "flags")
               for m in (sidecar.get(key) if isinstance(sidecar.get(key), list) else [])]
    if any(isinstance(m, str) and m.startswith(TAG_CANOPY_WOBBLE_PREFIX) for m in markers):
        return None
    proof = sidecar.get("stateProof") if isinstance(sidecar.get("stateProof"), dict) else {}
    canopy = proof.get("canopy") if isinstance(proof.get("canopy"), dict) else {}
    tilt, wobble = _num(canopy.get("tiltDeg")), _num(canopy.get("wobbleDeg"))
    if tilt is None or wobble is None or abs(tilt) + abs(wobble) >= CANOPY_WINDOW_DEG:
        return None
    transform = canopy.get(CANOPY_TRANSFORM_KEY)
    if not isinstance(transform, str) or not transform:
        return None
    turn = abs(tilt) + abs(wobble)
    bound = min(turn + CANOPY_ROTATION_MARGIN_DEG, CANOPY_ROTATION_CEILING_DEG)
    return CanopyCap(bound, transform, turn)


def is_canopy_renderer_key(key: Any, transform: str) -> bool:
    """True when a structure key (a part-relative ``/`` path, maybe ``#k``-suffixed) runs
    through the canopy transform: one of its segments is the canopy transform's name, so
    the renderer is the canopy itself or under it."""
    if not isinstance(key, str) or not transform:
        return False
    return transform in key.split("#", 1)[0].split("/")


def canopy_position_allowance_m(entry: Dict, bound_deg: float) -> float:
    """How far a canopy renderer may sit from its ghost under the canopy cap: the position
    tolerance plus the chord a rigid turn of the canopy subtree sweeps at the renderer's
    lever arm, ``2 d sin(t / 2)``. ``d`` is the entry's ``canopyPivotDistanceM`` (its
    distance from the canopy pivot, written by the C# air context); ``t`` is the entry's OWN
    measured rotation plus the structure's rotation tolerance, never over the cap's bound:
    the records are part-relative, so a rigid turn of the canopy shows on each renderer as
    that same rotation, and a canopy moved WITHOUT turning gets no arc. An entry without a
    readable, non-negative lever arm or rotation gets the tolerance alone (a renderer AT the
    pivot, or a sidecar written before the key existed)."""
    if not isinstance(entry, dict):
        return STRUCTURE_POSITION_TOLERANCE_M
    arm = _num(entry.get(CANOPY_PIVOT_DISTANCE_KEY))
    rot = _num(entry.get("rotationDeltaDeg"))
    if arm is None or arm < 0.0 or rot is None:
        return STRUCTURE_POSITION_TOLERANCE_M
    turn = min(abs(rot) + STRUCTURE_ROTATION_TOLERANCE_DEG, bound_deg)
    return STRUCTURE_POSITION_TOLERANCE_M + 2.0 * arm * math.sin(math.radians(turn) / 2.0)


def _canopy_cap_applies(structure: Dict, cap: Optional[CanopyCap]) -> bool:
    """True when the route's structural diff is explained by the canopy's airflow turn
    within the cap's bound, and nothing else differs (no material, mesh, rendered, missing
    or extra difference). Two shapes: (1) every transform difference is on a canopy renderer
    (``is_canopy_renderer_key``), its rotation within the bound, its scale inside the C#
    tolerance and its position inside ``canopy_position_allowance_m`` (a renderer metres
    from the pivot moves with the turn); (2) no transform differs at all, so every canopy
    renderer turned under the structure's 0.5 deg tolerance, and the measured turn
    (|tilt| + |wobble|, the cap's bound minus its margin) is at least
    ``CANOPY_MIN_TURN_DEG`` (a canopy that did not turn explains nothing)."""
    if cap is None or not isinstance(structure, dict):
        return False
    if _rendered_entries(structure.get("missingOnGhost")) or \
            _rendered_entries(structure.get("extraOnGhost")):
        return False
    if structure.get("materialDiffers") or structure.get("meshDiffers") \
            or visible_rendered_differs(structure):
        return False
    raw = structure.get("transformDiffers")
    if not isinstance(raw, list):
        # No structure measured (a route whose ghost was not built writes null, which
        # judge_route reads as {}): nothing proves the canopy is the only difference.
        return False
    transforms = [t for t in raw if isinstance(t, dict)]
    if not transforms:
        return cap.turn_deg >= CANOPY_MIN_TURN_DEG
    for t in transforms:
        if not is_canopy_renderer_key(t.get("key"), cap.transform):
            return False
        rot, pos, scl = (_num(t.get("rotationDeltaDeg")), _num(t.get("positionDeltaM")),
                         _num(t.get("scaleDeltaPct")))
        if rot is None or abs(rot) > cap.bound_deg:
            return False
        if pos is None or pos > canopy_position_allowance_m(t, cap.bound_deg):
            return False
        if scl is None or scl > STRUCTURE_SCALE_TOLERANCE_PCT:
            return False
    return True


# The noise a still cannot judge (design D.6, "Noise rules"; todos
# PARTPARITY-SUN-TRACKER-RESIDUAL and PARTPARITY-SPIN-PHASE). Each one, with the canopy cap's
# structural proof, leaves a route's PICTURE warn or fail unjudged (pass, the reason kept) only
# when the route's structural diff is explained by the noise alone: no material, mesh,
# rendered, missing or extra difference, and every transform difference of the kind the noise
# makes. The owner's ruling (2026-12-11) is that instrument noise reads green, where the
# canopy's airflow, a real pose the ghost only approximates, stays a warn. A missing or extra
# rendered mesh still raises the route to fail after the cap.

# PartParityStateRules.SunTrackerRemainingDeg: the still rule captures a sun tracker with at
# most this much of its slew left, while the ghost's primes reach the aim.
SUN_TRACKER_REMAINING_DEG = 0.85
# The margin over the measured residual: the structure's own rotation tolerance, which an
# entry must pass to be listed at all.
SUN_TRACKER_ROTATION_MARGIN_DEG = STRUCTURE_ROTATION_TOLERANCE_DEG
# The sidecar names no tracker pivot and no lever arm, so a turned renderer may move by the
# chord of its own turn at this arm: the reach of the largest tracking panel or radiator from
# its pivot, with margin (an assumption, not a measure).
SUN_TRACKER_MAX_ARM_M = 10.0
# A clean structure (no transform listed) explains a picture fail only when the measured
# residual is at least this (CANOPY_MIN_TURN_DEG's reasoning).
SUN_TRACKER_MIN_TURN_DEG = CANOPY_MIN_TURN_DEG
REASON_SUN_TRACKER_RESIDUAL = "sun-tracker-residual:picture differences not judged"
# The parts whose running loop spins while the state holds, and the transforms that spin, by
# the part name the sidecar carries (lower case). A replayed spin is not phase-locked to the
# live one by design, so a still catches the two at different angles. Names from the flights'
# structure diffs (todos GHOST-SCANNER-STATE-NO-INFO, GHOST-GOLIATH-FAN-STATIC); a
# `parent/child` name matches only that pair, for a spinner whose still parent shares its name.
SPIN_TRANSFORMS: Dict[str, Tuple[str, ...]] = {
    # ReStock's M4435, then the stock one.
    "orbitalscanner": ("Scanner_Body", "scanner/scanner"),
    "turbofansize2": ("FanCone", "FanBlades"),
    # B9's jet pods, SXT's lift fan and its two contra-rotating propellers (B9-SXT-VEN-PARTS).
    "b9.engine.jet.pod.medium": ("fan_holder",),
    "b9.engine.jet.pod.small": ("fan_holder",),
    "sxtvtolturbofan": ("spinJETVTOL3",),
    "sxtnk12m": ("propHub", "propHub1"),
    # The USI packs' fans, propellers and jet blades (USI-FOUNDRIES-PARTS, PP-77 2026-12-25).
    "ftt.ductedfan.atl": ("RotoTop", "RotoBottom"),
    "ftt.ductedfan.jumbo": ("RotoTop", "RotoBottom"),
    "ftt.ductedfan.lg": ("RotoTop", "RotoBottom"),
    "ftt.ductedfan.med": ("RotoTop", "RotoBottom"),
    "ftt.engine.375.02": ("RotoTop", "RotoBottom"),
    "ka.jet.propfan.01": ("props1", "props2"),
    "ka.jet.propfan.02": ("tailMountProps1", "tailMountProps2", "tailSpinner"),
    "ka.jet.propfan.03": ("props1", "props2", "noseMountSpinner"),
    "ka.jet.radial.01": ("intakeBlades", "intakeBlades2", "exhaustBlades", "exhaustBlades2"),
    "lfka.jet.propfan.01": ("props1", "props2"),
    "lfka.jet.propfan.02": ("tailMountProps1", "tailMountProps2", "tailSpinner"),
    "lfka.jet.propfan.03": ("props1", "props2", "noseMountSpinner"),
    "lfka.jet.radial.01": ("intakeBlades", "intakeBlades2", "exhaustBlades", "exhaustBlades2"),
    "minisub.engine": ("Blades",),
    "minisub.engine125": ("Propeller",),
    # Two USI parts that turn while they are out (PP-67): Karbonite's scanner, and the MKS habitat
    # ring, whole. Which way and how fast the ring turns is PP-148's to prove.
    "ka.scanner.01": ("scannerBoom06",),
    "tundra.habring": ("HabRing/HabRing",),
    # Kerbal Aircraft Expansion's propellers and rotors, blades and blur discs (PP-127), from its
    # configs' propellerName and rotorDiscName and the models.
    "kaxelectricprop": ("Prop", "Spinner", "geo_propBlur"),
    "kaxkueyengine": ("Rotor", "Collective", "geo_propBlur"),
    "kaxkueytailrotor": ("geo_rotorShaft", "geo_rotorBlur"),
    "kaxradialprop": ("Prop", "Spinner", "geo_propBlur"),
    "kaxradialproplc": ("Prop", "Spinner", "geo_propBlur"),
    "kaxsportprop": ("Prop", "Spinner", "geo_propBlur"),
    "kaxturboprop": ("Prop", "Spinner", "geo_propBlur"),
    "kaxvintagepropelator": ("Spinner", "hub", "Disk"),
    "kaxvintagepropelatorextra": ("Spinner", "hub", "Disk"),
    "kaxvintagepropelators": ("Spinner", "hub", "Disk"),
    "kaxvintagepropelatorss": ("Spinner", "hub", "Disk"),
}
REASON_SPIN_PHASE = "spin-phase:picture differences not judged"


@dataclass(frozen=True)
class SunTrackerCap:
    """What the sun tracker cap allows: renderer rotations up to ``bound_deg``, all turned as
    one subtree; ``residual_deg`` is the measured |targetDeg - eventDeg|."""
    bound_deg: float
    residual_deg: float


@dataclass(frozen=True)
class SpinCap:
    """What the spin cap allows: any turn of the renderers under ``transforms``, on the routes
    in ``routes`` (those whose ghost runs the loop)."""
    transforms: Tuple[str, ...]
    routes: Tuple[str, ...]


def _markers(sidecar: Dict) -> List[str]:
    return [m for key in ("tags", "flags")
            for m in (sidecar.get(key) if isinstance(sidecar.get(key), list) else [])
            if isinstance(m, str)]


def sun_tracker_cap_for(sidecar: Dict) -> Optional[SunTrackerCap]:
    """The sun tracker cap of a state case, or None. It needs numeric
    ``stateProof.sunTracker.targetDeg`` (the real pivot's angle from its neutral pose) and
    ``eventDeg`` (the event ghost's) whose difference is at most SUN_TRACKER_REMAINING_DEG (the
    still rule's capture), and no ``still-tracking`` marker (a capture at the cap, still
    slewing). The bound is the residual plus SUN_TRACKER_ROTATION_MARGIN_DEG. The start ghost's
    last angle is not recorded; its primes reach the same aim as the event ghost's (D.5), and
    a start route that did not is refused by its own larger rotations."""
    if not isinstance(sidecar, dict) or not is_state_case(sidecar.get("state")):
        return None
    if TAG_STILL_TRACKING in _markers(sidecar):
        return None
    proof = sidecar.get("stateProof") if isinstance(sidecar.get("stateProof"), dict) else {}
    sun = proof.get("sunTracker") if isinstance(proof.get("sunTracker"), dict) else {}
    target, event = _num(sun.get("targetDeg")), _num(sun.get("eventDeg"))
    if target is None or event is None:
        return None
    residual = abs(target - event)
    if residual > SUN_TRACKER_REMAINING_DEG:
        return None
    return SunTrackerCap(residual + SUN_TRACKER_ROTATION_MARGIN_DEG, residual)


def spin_cap_for(sidecar: Dict) -> Optional[SpinCap]:
    """The spin cap of a state or FX case of a SPIN_TRANSFORMS part, or None: the routes whose
    ghost outcome is ``applied`` (the ghost runs the loop; a ghost that does not is the
    ``state-not-modelled`` flag's finding, never this cap's), or whose engine has no exhaust
    (``no_exhaust_routes``: a propeller turns without one)."""
    if not isinstance(sidecar, dict) or not is_state_case(sidecar.get("state")):
        return None
    transforms = SPIN_TRANSFORMS.get(str(sidecar.get("part") or "").lower())
    if not transforms:
        return None
    proof = sidecar.get("stateProof") if isinstance(sidecar.get("stateProof"), dict) else {}
    no_exhaust = no_exhaust_routes(sidecar)
    routes = tuple(route for route, key in ((ROUTE_EVENT, "ghostEvent"), (ROUTE_START, "ghostStart"))
                   if proof.get(key) == GHOST_OUTCOME_APPLIED or route in no_exhaust)
    return SpinCap(transforms, routes) if routes else None


def _structure_transforms_only(structure: Any) -> Optional[List[Dict]]:
    """The transform differences of a measured route structure that differs in nothing else
    (no material, mesh, rendered, missing or extra rendered difference), else None. A route
    whose structure was not measured (null ``transformDiffers``) is None too."""
    if not isinstance(structure, dict):
        return None
    if _rendered_entries(structure.get("missingOnGhost")) or \
            _rendered_entries(structure.get("extraOnGhost")):
        return None
    if structure.get("materialDiffers") or structure.get("meshDiffers") \
            or visible_rendered_differs(structure):
        return None
    raw = structure.get("transformDiffers")
    if not isinstance(raw, list):
        return None
    return [t for t in raw if isinstance(t, dict)]


def sun_tracker_position_allowance_m(rotation_deg: float, bound_deg: float) -> float:
    """How far a renderer of a turned tracker may sit from its ghost: the position tolerance
    plus the chord its own turn (plus the rotation tolerance, never over the bound) sweeps at
    SUN_TRACKER_MAX_ARM_M."""
    turn = min(abs(rotation_deg) + STRUCTURE_ROTATION_TOLERANCE_DEG, bound_deg)
    return STRUCTURE_POSITION_TOLERANCE_M + 2.0 * SUN_TRACKER_MAX_ARM_M * math.sin(math.radians(turn) / 2.0)


def _sun_tracker_cap_applies(structure: Any, cap: Optional[SunTrackerCap]) -> bool:
    """True when the route's structural diff is the tracker's residual turn: nothing but
    transform differences, each turned no further than the cap's bound, all by the same turn
    within the rotation tolerance (one pivot subtree, a rigid turn), its scale inside the
    tolerance and its position inside ``sun_tracker_position_allowance_m``; or no transform
    differs and the measured residual is at least SUN_TRACKER_MIN_TURN_DEG."""
    if cap is None:
        return False
    transforms = _structure_transforms_only(structure)
    if transforms is None:
        return False
    if not transforms:
        return cap.residual_deg >= SUN_TRACKER_MIN_TURN_DEG
    rots = []
    for t in transforms:
        rot, pos, scl = (_num(t.get("rotationDeltaDeg")), _num(t.get("positionDeltaM")),
                         _num(t.get("scaleDeltaPct")))
        if rot is None or abs(rot) > cap.bound_deg:
            return False
        if pos is None or pos > sun_tracker_position_allowance_m(rot, cap.bound_deg):
            return False
        if scl is None or scl > STRUCTURE_SCALE_TOLERANCE_PCT:
            return False
        rots.append(abs(rot))
    return max(rots) - min(rots) <= STRUCTURE_ROTATION_TOLERANCE_DEG


def _runs_through_transform(key: Any, name: str) -> bool:
    """True when a structure key runs through ``name``, one segment or a ``/`` chain of them."""
    if not isinstance(key, str) or not name:
        return False
    return "/%s/" % name in "/%s/" % key.split("#", 1)[0]


def _spin_cap_applies(structure: Any, cap: Optional[SpinCap], route: Optional[str]) -> bool:
    """True when the route's ghost runs the loop and its structural diff is the spin alone:
    nothing but transform differences, at least one, each on a renderer under a spinning
    transform (a segment of its key, as the canopy's), its scale inside the tolerance, and a
    renderer that moved also turned (the spin carries a renderer anywhere on its circle, so the
    turn and the move are not bounded; a move without a turn is no spin)."""
    if cap is None or route not in cap.routes:
        return False
    transforms = _structure_transforms_only(structure)
    if not transforms:
        return False
    for t in transforms:
        if not any(_runs_through_transform(t.get("key"), name) for name in cap.transforms):
            return False
        rot, pos, scl = (_num(t.get("rotationDeltaDeg")), _num(t.get("positionDeltaM")),
                         _num(t.get("scaleDeltaPct")))
        if rot is None or pos is None or scl is None or scl > STRUCTURE_SCALE_TOLERANCE_PCT:
            return False
        if pos > STRUCTURE_POSITION_TOLERANCE_M and abs(rot) <= STRUCTURE_ROTATION_TOLERANCE_DEG:
            return False
    return True


def judge_route(views: Sequence[Dict], structure: Optional[Dict], tags: Sequence[str],
                route: Optional[str] = None,
                canopy: Optional[CanopyCap] = None,
                sun: Optional[SunTrackerCap] = None,
                spin: Optional[SpinCap] = None) -> RouteJudgement:
    """One route of a case: the worst view, the context-dependent cap (and, on an air case,
    the canopy cap), or the sun tracker residual or spin phase rule (a picture warn or fail
    the noise explains reads ``pass``, its reason kept), raised to ``fail`` by a missing /
    extra RENDERED mesh in ``structure``. ``route`` None is a stowed
    case (reasons carry no prefix); else every reason is ``<route>:<reason>``."""
    judged = [judge_view(v) for v in views]
    max_px = max([j.shape_blob_px for j in judged], default=0)
    pcts = [j.shape_blob_pct for j in judged if j.shape_blob_pct is not None]
    max_pct = max(pcts) if pcts else None
    max_color = max([j.color_blob_px for j in judged], default=0)
    worst = None
    verdict = VERDICT_PASS
    reasons: List[str] = []
    for j in judged:
        if _RANK[j.verdict] > _RANK[verdict]:
            verdict, worst = j.verdict, j.view
        reasons.extend(j.reasons)
    structure = structure if isinstance(structure, dict) else {}
    if TAG_CONTEXT_DEPENDENT in tags and verdict == VERDICT_FAIL:
        verdict = VERDICT_WARN
        reasons.append(REASON_CONTEXT_POSE)
    elif verdict == VERDICT_FAIL and _canopy_cap_applies(structure, canopy):
        verdict = VERDICT_WARN
        reasons.append(REASON_CANOPY_AIRFLOW)
    elif verdict in (VERDICT_WARN, VERDICT_FAIL) and _sun_tracker_cap_applies(structure, sun):
        verdict = VERDICT_PASS
        reasons.append(REASON_SUN_TRACKER_RESIDUAL)
    elif verdict in (VERDICT_WARN, VERDICT_FAIL) and _spin_cap_applies(structure, spin, route):
        verdict = VERDICT_PASS
        reasons.append(REASON_SPIN_PHASE)
    missing = _rendered_entries(structure.get("missingOnGhost"))
    extra = _rendered_entries(structure.get("extraOnGhost"))
    if missing or extra:
        reasons.extend(["missing-rendered:%s" % k for k in missing])
        reasons.extend(["extra-rendered:%s" % k for k in extra])
        if _RANK[VERDICT_FAIL] > _RANK[verdict]:
            verdict = VERDICT_FAIL
    if route is not None:
        reasons = ["%s:%s" % (route, r) for r in reasons]
    return RouteJudgement(route, verdict, tuple(reasons), worst, max_px, max_pct, max_color)


def start_views(sidecar: Dict) -> Optional[List[Dict]]:
    """The start route's views of a state case: each view's ``start`` block, named after
    its view. None when any view lacks a ``start`` block (the route was not measured)."""
    out: List[Dict] = []
    for v in sidecar.get("views") or []:
        if not isinstance(v, dict):
            continue
        block = v.get("start")
        if not isinstance(block, dict):
            return None
        rec = dict(block)
        rec["view"] = v.get("view")
        out.append(rec)
    return out


# How each state flag moves a state case's verdict (design D.6). Flags not listed
# (state-invisible, sun-tracker-first-frame:<deg>) are report-only.
STATE_FLAGS_RAISE_TO_WARN: Tuple[str, ...] = (FLAG_STATE_NOT_RECORDED,)
STATE_FLAG_PREFIXES_RAISE_TO_WARN: Tuple[str, ...] = (FLAG_STATE_NOT_MODELLED_PREFIX,)
STATE_FLAGS_RAISE_TO_FAIL: Tuple[str, ...] = (FLAG_START_POSE_NOT_FIRST_FRAME,)


def derived_state_flags(sidecar: Dict) -> List[str]:
    """The D.6 flags derived from a state case's ``stateProof`` (the C# side writes the
    same flags into ``flags``; the judge reads the union, so a flag the writer dropped
    cannot hide): a ghost route whose outcome is a string other than ``applied`` is
    ``state-not-modelled:<route>:<outcome>``; a press that ``reached`` its state with an
    empty ``events`` list is ``state-not-recorded``; ``startFirstFrame.atTarget`` false is
    ``start-pose-not-first-frame``. A null (not measured) value derives nothing."""
    proof = sidecar.get("stateProof") if isinstance(sidecar, dict) else None
    if not isinstance(proof, dict):
        return []
    flags: List[str] = []
    for route, key in ((ROUTE_EVENT, "ghostEvent"), (ROUTE_START, "ghostStart")):
        outcome = proof.get(key)
        if isinstance(outcome, str) and outcome and outcome != GHOST_OUTCOME_APPLIED:
            flags.append("%s%s:%s" % (FLAG_STATE_NOT_MODELLED_PREFIX, route, outcome))
    events = proof.get("events")
    if proof.get("reached") is True and isinstance(events, list) and not events:
        flags.append(FLAG_STATE_NOT_RECORDED)
    first = proof.get("startFirstFrame")
    if isinstance(first, dict) and first.get("atTarget") is False:
        flags.append(FLAG_START_POSE_NOT_FIRST_FRAME)
    return flags


def state_invisible(sidecar: Dict) -> bool:
    """True when real vs ``ghost-stowed`` (each view's ``stowedRef``) has no shape blob at
    the warn level in any view: the state does not change the picture (report-only).
    False when there are no views or any view lacks a ``stowedRef`` block."""
    views = [v for v in sidecar.get("views") or [] if isinstance(v, dict)]
    if not views:
        return False
    for v in views:
        ref = v.get("stowedRef")
        if not isinstance(ref, dict):
            return False
        probe = dict(ref)
        probe["view"] = v.get("view")
        probe["colorBlobPx"] = 0
        if judge_view(probe).verdict != VERDICT_PASS:
            return False
    return True


# The light families whose lit case can be one stock does not show (design D.6).
LIGHT_FAMILIES: Tuple[str, ...] = ("light", "cabin-light")


def light_not_shown_routes(sidecar: Dict) -> Tuple[str, ...]:
    """The routes of a lit light case whose ghost reads ``no-info`` where stock itself shows no
    light (todo PARTPARITY-STOCK-INVISIBLE-LIGHT-READBACK: the KV pods' ablator char owns the
    window, a NoTunnel variant hides every emissive material, a ladder bay has no ``Light``):
    a P6 light or cabin-light case (no ``fx`` block) that is ``state-invisible``, whose route
    reads ``no-info``, and whose real part, lit, matches that light-less ghost in every view of
    the route (no view at the fail line: a light stock draws shows as a colour fail against a
    ghost without one). The ghost is right to carry no light info there, so the route's flags
    are not applicable."""
    if not isinstance(sidecar, dict) or not is_state_case(sidecar.get("state")) \
            or fx_block(sidecar) is not None:
        return ()
    proof = sidecar.get("stateProof") if isinstance(sidecar.get("stateProof"), dict) else {}
    if proof.get("family") not in LIGHT_FAMILIES or not state_invisible(sidecar):
        return ()
    views = [v for v in sidecar.get("views") or [] if isinstance(v, dict)]
    out = []
    for route, key, route_views in ((ROUTE_EVENT, "ghostEvent", views),
                                    (ROUTE_START, "ghostStart", start_views(sidecar))):
        if proof.get(key) != GHOST_OUTCOME_NO_INFO or not route_views:
            continue
        if all(judge_view(v).verdict != VERDICT_FAIL for v in route_views):
            out.append(route)
    return tuple(out)


# The stock effect a `flameout` config line names, and its bare part under a `parent` key.
FLAMEOUT_FX_ASSET = "fx_exhaustSparks_flameout"

# The stock puff of a decoupler (a part-level `fx_gasBurst_white = ..., decouple` line).
DECOUPLE_FX_ASSET = "fx_gasBurst_white"

# The rig names its real vessel this way: an asset whose parent carries it hangs on the part root.
_RIG_PART_ROOT = "(PartParity "


def _is_flameout_asset(entry: Any) -> bool:
    """True for a structure entry (``asset<parent``) of stock's flameout sparks, not rendered."""
    if not isinstance(entry, dict) or entry.get("rendered") is not False:
        return False
    names = str(entry.get("key") or "").split("<", 1)
    return names[0].startswith(FLAMEOUT_FX_ASSET) \
        or (len(names) == 2 and names[1].startswith(FLAMEOUT_FX_ASSET))


def _is_unplayed_asset(entry: Any, module: Any) -> bool:
    """True for an asset the real part holds, does not show, and no running engine plays: the
    flameout sparks, the decoupler's puff on the part root, and any other part-level ``fx_*``
    child when the engine is stock's ModuleEnginesFX, which plays EFFECTS only (decompiled: it
    overrides InitializeFX and FXUpdate and never sets up the legacy groups)."""
    if _is_flameout_asset(entry):
        return True
    if not isinstance(entry, dict) or entry.get("rendered") is not False:
        return False
    asset, _, parent = str(entry.get("key") or "").partition("<")
    if _RIG_PART_ROOT not in parent:
        return False
    return asset == DECOUPLE_FX_ASSET or (module == "ModuleEnginesFX" and asset.startswith("fx_"))


def no_exhaust_routes(sidecar: Dict) -> Tuple[str, ...]:
    """The routes of a running engine (a ``plume`` case) whose ghost reads ``no-info`` because
    the real engine has no exhaust to show either (SXT's propellers, the separation motors in
    KIU Pack's fairings): the case is quiet on both sides (``fx_quiet_at_reached_state``), the
    real part emitted no particle, and the structure lists no FX asset the ghost lacks but those
    no running engine plays (``_is_unplayed_asset``). Any other asset
    the real part holds but does not show here (a plume that needs vacuum) is listed there, so
    its flag stands. The body pictures judge the blades and the glow."""
    fx = fx_block(sidecar)
    if fx is None or fx.get("family") != FX_FAMILY_PLUME or not is_state_case(sidecar.get("state")) \
            or not fx_quiet_at_reached_state(sidecar):
        return ()
    particles = fx.get("particles") if isinstance(fx.get("particles"), dict) else {}
    real = particles.get("real") if isinstance(particles.get("real"), dict) else {}
    structure = fx.get("structure") if isinstance(fx.get("structure"), dict) else {}
    missing = structure.get("fxMissingOnGhost")
    if _num(real.get("count")) != 0.0 or not isinstance(missing, list) \
            or not all(_is_unplayed_asset(e, fx.get("module")) for e in missing):
        return ()
    proof = sidecar.get("stateProof") if isinstance(sidecar.get("stateProof"), dict) else {}
    return tuple(route for route, key in ((ROUTE_EVENT, "ghostEvent"), (ROUTE_START, "ghostStart"))
                 if proof.get(key) == GHOST_OUTCOME_NO_INFO)


def not_applicable_state_flags(sidecar: Dict) -> FrozenSet[str]:
    """The state flags that a light stock does not show (``light_not_shown_routes``) or an
    engine without exhaust (``no_exhaust_routes``) makes not applicable: each such route's
    ``state-not-modelled:<route>:no-info``, and on the start route
    ``start-pose-not-first-frame``, the same no-info read on its first frame."""
    out = set()
    for route in light_not_shown_routes(sidecar) + no_exhaust_routes(sidecar):
        out.add("%s%s:%s" % (FLAG_STATE_NOT_MODELLED_PREFIX, route, GHOST_OUTCOME_NO_INFO))
        if route == ROUTE_START:
            out.add(FLAG_START_POSE_NOT_FIRST_FRAME)
    return frozenset(out)


def state_flags(sidecar: Dict) -> Tuple[str, ...]:
    """Every state flag of a case, in a fixed order: the state flags among the C# side's
    ``flags`` (written order), then the derived ones not already written, less the ones
    ``not_applicable_state_flags`` names, then ``light-not-shown:<route>`` or
    ``no-exhaust:<route>`` per route that names them, then ``state-invisible`` when it holds. Tags (``still-tracking``,
    ``canopy-wobble:<deg>``, ``context-hidden:<n>``, ``jettison-debris-hidden:<n>``) are not
    flags and stay out."""
    known = (FLAG_STATE_NOT_RECORDED, FLAG_START_POSE_NOT_FIRST_FRAME, FLAG_STATE_INVISIBLE)
    out: List[str] = []
    for f in sidecar.get("flags") or []:
        if not isinstance(f, str) or f in out:
            continue
        if f in known or f.startswith(FLAG_STATE_NOT_MODELLED_PREFIX) \
                or f.startswith(FLAG_SUN_TRACKER_FIRST_FRAME_PREFIX):
            out.append(f)
    for f in derived_state_flags(sidecar):
        if f not in out:
            out.append(f)
    dropped = not_applicable_state_flags(sidecar)
    out = [f for f in out if f not in dropped]
    out.extend(FLAG_LIGHT_NOT_SHOWN_PREFIX + r for r in light_not_shown_routes(sidecar))
    out.extend(FLAG_NO_EXHAUST_PREFIX + r for r in no_exhaust_routes(sidecar))
    if FLAG_STATE_INVISIBLE not in out and state_invisible(sidecar):
        out.append(FLAG_STATE_INVISIBLE)
    return tuple(out)


def state_flag_floor(flag: str) -> Optional[str]:
    """The verdict a state flag raises its case to at least, or None (report-only)."""
    if flag in STATE_FLAGS_RAISE_TO_FAIL:
        return VERDICT_FAIL
    if flag in STATE_FLAGS_RAISE_TO_WARN or any(
            flag.startswith(p) for p in STATE_FLAG_PREFIXES_RAISE_TO_WARN):
        return VERDICT_WARN
    return None


ACTION_RESULT_INVOKED = "invoked"


def press_proof_problem(sidecar: Optional[Dict]) -> Optional[str]:
    """A writer contradiction on a case whose setup is NOT a fault (design D.6): the press
    proof says the state was not reached. The C# side records a press that failed as
    ``action-failed`` and a wait that ran out as ``state-timeout``; an ``ok`` (or
    ``still-animating``) case must therefore carry a proof whose ``actionResult`` is
    ``invoked`` and whose ``reached`` is true. Rules:
      * a state case (``is_state_case``) needs a ``stateProof`` with a non-null ``action``;
      * a proof whose ``action`` is non-null needs ``actionResult == "invoked"`` and
        ``reached == true``, whatever the case's state;
      * a proof whose ``action`` is null on a stowed-state case must be a stowed context
        case (context ``stacked`` or an FGV context, ``is_context_case``, with
        ``reached == true``: no press is required); a case with no proof and a stowed
        state (every pre-P6 sidecar, every plain stowed case) is not checked.
    Returns the problem, or None. judge_case makes such a case ``error`` and
    evaluate_sweep lists it as a recompute mismatch, INVALID(parity-instrument): the
    sidecar contradicts itself, so neither its verdict nor its status can be trusted."""
    if not isinstance(sidecar, dict):
        return None
    setup = sidecar.get("setup") if isinstance(sidecar.get("setup"), dict) else {}
    status = setup.get("status")
    if status is None or is_setup_fault(status):
        return None
    state_case = is_state_case(sidecar.get("state"))
    proof = sidecar.get("stateProof")
    if not isinstance(proof, dict):
        return "press-proof: state=%s setup=%s but no stateProof" % (
            sidecar.get("state"), status) if state_case else None
    action = proof.get("action")
    if action is None:
        if state_case:
            return "press-proof: state=%s setup=%s but stateProof.action=null" % (
                sidecar.get("state"), status)
        # The one stowed shape that carries a proof: a stowed context case (the stacked
        # shroud, FGV's intact), which presses nothing but must show its context reached.
        if is_context_case(sidecar.get("context")) and proof.get("reached") is True:
            return None
        return "press-proof: state=%s context=%s setup=%s stateProof.action=null reached=%s " \
               "(only a reached stowed context case may skip the press)" % (
                   sidecar.get("state"), sidecar.get("context"), status, proof.get("reached"))
    result, reached = proof.get("actionResult"), proof.get("reached")
    if result == ACTION_RESULT_INVOKED and reached is True:
        return None
    return "press-proof: setup=%s action=%s actionResult=%s reached=%s" % (
        status, action, result, reached)


def _non_alone(context: Any) -> bool:
    return context is not None and context != CONTEXT_ALONE


def case_row_problems(manifest: Dict, sidecars: Dict[str, Optional[Dict]]) -> List[str]:
    """Writer cross-checks between a planned case's manifest row and its sidecar (design
    D.2, D.6), for every row that is a state or context case on either side (a state other
    than ``stowed`` or a context other than ``alone``, so a stowed sweep compares nothing):
    the row's and the sidecar's ``state`` and ``context`` must be equal (a state dropped to
    null on either side is a problem). Also, anywhere: a sidecar whose ``stateProof.action``
    is non-null while its ``state`` is not a state case (a press on a case judged as
    stowed), and a ``stateProof.state`` that differs from the sidecar's ``state``. A missing
    sidecar is completeness's, not this check's."""
    problems: List[str] = []
    for entry in manifest.get("cases") or []:
        if not isinstance(entry, dict) or not isinstance(entry.get("caseId"), str):
            continue
        cid = entry["caseId"]
        side = sidecars.get(cid)
        if not isinstance(side, dict):
            continue
        rs, rc = entry.get("state"), entry.get("context")
        ss, sc = side.get("state"), side.get("context")
        if (is_state_case(rs) or is_state_case(ss) or _non_alone(rc) or _non_alone(sc)) \
                and (rs != ss or rc != sc):
            problems.append("%s row state/context=%s/%s sidecar=%s/%s" % (cid, rs, rc, ss, sc))
        proof = side.get("stateProof")
        if isinstance(proof, dict) and proof.get("action") is not None \
                and not is_state_case(ss):
            problems.append("%s stateProof.action=%s on a case whose state is %s"
                            % (cid, proof.get("action"), ss))
        if isinstance(proof, dict) and proof.get("state") != ss:
            problems.append("%s stateProof.state=%s sidecar state=%s"
                            % (cid, proof.get("state"), ss))
    return problems


def run_shape_problem(manifest: Dict, sidecars: Dict[str, Optional[Dict]]) -> Optional[str]:
    """A run that planned state or context cases (any row or sidecar with a state other
    than ``stowed`` or a context other than ``alone``) while its ``settings`` recompute the
    stowed control set (``states`` / ``contexts`` absent or ``none``): the manifest does
    not describe the run it holds (design D.2), INVALID(parity-instrument)."""
    if manifest_control_set(manifest) != CONTROL_IDS:
        return None
    for entry in manifest.get("cases") or []:
        if not isinstance(entry, dict):
            continue
        side = sidecars.get(entry.get("caseId")) if isinstance(entry.get("caseId"), str) else None
        side = side if isinstance(side, dict) else {}
        if is_state_case(entry.get("state")) or is_state_case(side.get("state")) \
                or _non_alone(entry.get("context")) or _non_alone(side.get("context")):
            settings = manifest.get("settings") if isinstance(manifest.get("settings"), dict) else {}
            return ("state/context case %s planned but settings states=%s contexts=%s "
                    "recompute the stowed control set"
                    % (entry.get("caseId"), _setting(settings, SETTING_STATES),
                       _setting(settings, SETTING_CONTEXTS)))
    return None


# ---------------------------------------------------------------------------
# P7: the motion judge (Appendix H.3, piece M4). A motion case's verdict reads the timing
# measures of its sidecar's ``motion.timing`` block (the instrument check recomputes that
# block from the per-frame arrays for every motion case, ``motion_case_problems``), never a
# per-frame picture; the per-frame pictures, ``staggerDev``, ``travelRatio``, the picture
# progress and the border / jitter / match tags are report-only.
# ---------------------------------------------------------------------------

def _motion_list(value: Any) -> List[Any]:
    """A sidecar array as written, or empty when the writer put anything else there: the
    readers judge a malformed motion block (``motion_case_problems`` names it), never crash."""
    return value if isinstance(value, list) else []


def _motion_nums(value: Any) -> List[Optional[float]]:
    """A sidecar number array with every non-number read as None (empty when not an array)."""
    return [_num(v) for v in _motion_list(value)]


def motion_frames(block: Optional[Dict]) -> List[Dict]:
    """The ``frames[]`` entries of a motion block that are objects, in order."""
    frames = block.get("frames") if isinstance(block, dict) else None
    return [f for f in frames if isinstance(f, dict)] if isinstance(frames, list) else []


def motion_frame_interval(block: Optional[Dict]) -> float:
    """The motion's starting frame interval: ``window.spacingS``, else T / n from the block."""
    window = block.get("window") if isinstance(block, dict) else None
    spacing = _num(window.get("spacingS")) if isinstance(window, dict) else None
    if spacing is not None and spacing > 0:
        return spacing
    n = (block or {}).get("framesPerMotion")
    n = n if isinstance(n, int) and not isinstance(n, bool) and n > 0 else MOTION_DEFAULT_FRAMES
    return motion_spacing_seconds((block or {}).get("predictedS"), n)


def motion_servo_sweep(block: Optional[Dict]) -> Optional[float]:
    """A servo's sweep: the largest ``|realClock - realClock[0]|`` over its frames (None when
    frame 0 carries no clock)."""
    clocks = [_num(f.get("realClock")) for f in motion_frames(block)]
    if not clocks or clocks[0] is None:
        return None
    travel = [abs(c - clocks[0]) for c in clocks if c is not None]
    return max(travel) if travel else None


def motion_lag_line(real_duration_s: Optional[float]) -> float:
    """The lag fail line, ``max(0.5 s, 0.25 T_real)`` (``motion_lag_fails``)."""
    return max(MOTION_LAG_FAIL_MIN_S, MOTION_LAG_FAIL_REAL_FRACTION * (real_duration_s or 0.0))


def motion_angle_line(sweep: Optional[float]) -> float:
    """A servo's angle fail line, ``max(5 deg, 0.15 x sweep)``."""
    return max(MOTION_SERVO_ANGLE_FAIL_MIN_DEG, MOTION_SERVO_ANGLE_FAIL_SWEEP_FRACTION * (sweep or 0.0))


def motion_view_names(block: Optional[Dict]) -> List[str]:
    """The views of a motion case, in the order its first frame lists them."""
    frames = motion_frames(block)
    views = _motion_list(frames[0].get("views")) if frames else []
    return [str(v.get("view")) for v in views if isinstance(v, dict)]


def motion_frame_views(frame: Dict, which: str) -> List[Dict]:
    """One frame's ``same`` (or ``matched``) blocks as view records named after their view;
    a null block is left out."""
    out: List[Dict] = []
    for v in _motion_list(frame.get("views")):
        if not isinstance(v, dict) or not isinstance(v.get(which), dict):
            continue
        rec = dict(v[which])
        rec["view"] = v.get("view")
        out.append(rec)
    return out


def motion_last_frame_route(sidecar: Dict) -> Optional[RouteJudgement]:
    """The last frame's same-time pictures judged by the P6 end-state rules (``judge_route``
    with the case's ``structure`` and tags); None without frames."""
    frames = motion_frames(motion_block(sidecar))
    if not frames:
        return None
    tags = sidecar.get("tags") if isinstance(sidecar.get("tags"), list) else []
    return judge_route(motion_frame_views(frames[-1], "same"), sidecar.get("structure"), tags)


def _motion_frames_with(frames: Sequence[Dict], pred: Callable[[str], bool]) -> List[int]:
    out = []
    for i, f in enumerate(frames):
        if any(isinstance(x, str) and pred(x) for x in _motion_list(f.get("flags"))):
            k = f.get("k")
            out.append(k if isinstance(k, int) and not isinstance(k, bool) else i)
    return out


def motion_picture_t50s(block: Optional[Dict]) -> Dict[str, Optional[float]]:
    """Per real or same-time ghost atlas row, the picture progress t50 over the real frames'
    offsets (``imgProgress``; a frame without one compares false)."""
    frames = motion_frames(block)
    rs = [_num(f.get("realS")) for f in frames]
    out: Dict[str, Optional[float]] = {}
    for view in motion_view_names(block):
        for row in ("%s:%s" % (MOTION_ROW_REAL, view), "%s:%s" % (MOTION_ROW_GHOST, view)):
            series = []
            for f in frames:
                img = f.get("imgProgress")
                series.append(_num(img.get(row)) if isinstance(img, dict) else None)
            out[row] = motion_crossing(rs, series, 0.5)
    return out


def motion_progress_disagreement(block: Optional[Dict]) -> List[str]:
    """The rows whose picture t50 and pose t50 differ by more than two frame intervals
    (``progress-disagree``, an instrument hint, report-only): a real row against the real
    pose t50, a same-time ghost row against the ghost's same-time pose t50."""
    frames = motion_frames(block)
    rs = [_num(f.get("realS")) for f in frames]
    pose = {MOTION_ROW_REAL: motion_crossing(rs, [_num(f.get("realProgress")) for f in frames], 0.5),
            MOTION_ROW_GHOST: motion_crossing(rs, [_num(f.get("ghostProgress")) for f in frames], 0.5)}
    interval = motion_frame_interval(block)
    return [row for row, t50 in motion_picture_t50s(block).items()
            if motion_progress_disagrees(pose[row.split(":", 1)[0]], t50, interval)]


# The case-level flags a motion case may carry beside its timing flags (H.1, H.2).
_MOTION_CASE_FLAGS: Tuple[str, ...] = (FLAG_MOTION_WINDOW_CAPPED, FLAG_MOTION_CLIPPED_AT_BORDER,
                                       FLAG_SCOUT_RENDER_DISAGREE)
_MOTION_FRAME_FLAG_KINDS: Tuple[str, ...] = (FLAG_MOTION_NO_MATCH, FLAG_MOTION_CLIPPED_AT_BORDER,
                                             FLAG_SCOUT_RENDER_DISAGREE)


def motion_flags(sidecar: Dict) -> Tuple[str, ...]:
    """Every motion flag of a case, in a fixed order: the timing block's flags (C# order),
    ``motion-window-capped`` (the case flag or ``window.capped``), the other case flags, the
    frame flag kinds (``no-match``, ``motion-clipped-at-border``, ``scout-render-disagree``,
    each once) and each ``frame-jitter:<ms>`` tag in frame order, then ``progress-disagree``
    when ``motion_progress_disagreement`` names a row."""
    block = motion_block(sidecar)
    out: List[str] = []

    def add(f: str) -> None:
        if f not in out:
            out.append(f)

    timing = block.get("timing") if isinstance(block, dict) else None
    for f in (timing.get("flags") if isinstance(timing, dict) else None) or []:
        if isinstance(f, str):
            add(f)
    window = block.get("window") if isinstance(block, dict) else None
    case_flags = [f for f in _motion_list(sidecar.get("flags")) if isinstance(f, str)]
    if (isinstance(window, dict) and window.get("capped") is True) or FLAG_MOTION_WINDOW_CAPPED in case_flags:
        add(FLAG_MOTION_WINDOW_CAPPED)
    for f in case_flags:
        if f in _MOTION_CASE_FLAGS:
            add(f)
    frames = motion_frames(block)
    frame_flags = [x for fr in frames for x in _motion_list(fr.get("flags")) if isinstance(x, str)]
    for kind in _MOTION_FRAME_FLAG_KINDS:
        if kind in frame_flags:
            add(kind)
    for x in frame_flags:
        if x.startswith(FLAG_FRAME_JITTER_PREFIX):
            add(x)
    if motion_progress_disagreement(block):
        add(FLAG_PROGRESS_DISAGREE)
    return tuple(out)


@dataclass(frozen=True)
class MotionJudgement:
    """The motion half of a motion case's verdict (H.3): the verdict, its reasons, the flags,
    the judged measures and the report-only ones."""
    verdict: str
    reasons: Tuple[str, ...]
    flags: Tuple[str, ...]
    family: Optional[str]
    kind: Optional[str]
    measures: Dict[str, Any]
    report: Dict[str, Any]

    def to_dict(self) -> Dict[str, Any]:
        return {"verdict": self.verdict, "reasons": list(self.reasons), "flags": list(self.flags),
                "family": self.family, "kind": self.kind, "measures": dict(self.measures),
                "report": copy.deepcopy(self.report)}


def _fmt3(v: Optional[float]) -> str:
    return "null" if v is None else "%.3f" % v


def motion_ratio_resolved(timing: Optional[Dict], frames: Sequence[Dict]) -> bool:
    """Whether the frames can tell the two durations apart: the real craft and the ghost differ in
    their 10 to 90 % time by more than the widest gap between two frames of the real motion (up to
    its t90; a hitch after it says nothing). A panel that opens in 0.2 s photographed every 0.26 s
    has no measured duration. True when any number is missing, so an unreadable sidecar is judged
    as before."""
    spans = [_motion_diff(_num(((timing or {}).get(side) or {}).get("t90")),
                          _num(((timing or {}).get(side) or {}).get("t10"))) for side in ("real", "ghost")]
    difference = _motion_diff(spans[0], spans[1])
    times = [_num(f.get("realS")) for f in frames]
    if difference is None or len(times) < 2 or any(t is None for t in times):
        return True
    end = _num(timing["real"].get("t90"))
    gaps = [b - a for a, b in zip(times, times[1:]) if a < end]
    return not gaps or abs(difference) > max(gaps)


def judge_motion(sidecar: Dict) -> MotionJudgement:
    """The H.3 levels over one motion case's sidecar.

    ``fail``: ``motion-not-modelled``; ``motion-snap``; ``|lagS| > max(0.5 s, 0.25 T_real)``;
    ``durationRatio`` outside [0.6, 1.67], when the frames can tell the two durations apart
    (:func:`motion_ratio_resolved`); ``curveShapeDev > 0.30``; a servo's
    ``angleMaxDevDeg > max(5 deg, 0.15 x sweep)``; a ``lagS`` or ``durationRatio`` left
    unmeasured while the real moved and the ghost did not read not-modelled (the ghost never
    crossed a level the real crossed); on ``robotics`` and ``control-surface`` only, the last
    frame failing the P6 picture and structure rules. ``warn``: each numeric line at half its
    distance from the ideal (lag, curve shape and servo angle at half the line, the duration
    ratio outside [0.8, 1.25]), ``motion-stepped``, and that last frame at warn. ``error``: no
    motion or timing block, fewer than MOTION_MIN_FRAMES frames, or no real frame reaching
    0.9 (the window rule failed). The setup fault and the press proof are judge_case's."""
    block = motion_block(sidecar)
    family = block.get("family") if isinstance(block, dict) else None
    kind = block.get("kind") if isinstance(block, dict) else None
    flags = motion_flags(sidecar)
    frames = motion_frames(block)
    timing = block.get("timing") if isinstance(block, dict) else None
    timing = timing if isinstance(timing, dict) else None
    reasons: List[str] = []
    verdict = VERDICT_PASS

    def raise_to(level: str, reason: str) -> None:
        nonlocal verdict
        reasons.append("motion:" + reason)
        if _RANK[level] > _RANK[verdict]:
            verdict = level

    real_p = [_num(f.get("realProgress")) for f in frames]
    reached = max([p for p in real_p if p is not None], default=None)
    real_duration = motion_real_duration(timing)
    lag = _num((timing or {}).get("lagS"))
    ratio = _num((timing or {}).get("durationRatio"))
    shape = _num((timing or {}).get("curveShapeDev"))
    angle = _num((timing or {}).get("angleMaxDevDeg"))
    sweep = motion_servo_sweep(block) if kind == MOTION_KIND_SERVO else None
    lag_line = motion_lag_line(real_duration)
    angle_line = motion_angle_line(sweep)
    measures = {
        "frames": len(frames), "predictedS": _num((block or {}).get("predictedS")),
        "eventDelayS": _num((block or {}).get("eventDelayS")),
        "ghostStartDelayS": _num((block or {}).get("ghostStartDelayS")),
        "realDurationS": real_duration, "realReached": reached,
        "lagS": lag, "lagLineS": lag_line,
        "onsetLagS": _num((timing or {}).get("onsetLagS")),
        "endLagS": _num((timing or {}).get("endLagS")),
        "durationRatio": ratio, "durationResolved": motion_ratio_resolved(timing, frames),
        "curveShapeDev": shape,
        "angleMaxDevDeg": angle if kind == MOTION_KIND_SERVO else None,
        "servoSweep": sweep, "angleLineDeg": angle_line if kind == MOTION_KIND_SERVO else None,
    }
    report: Dict[str, Any] = {
        "staggerDev": _num((timing or {}).get("staggerDev")),
        "travelRatio": _num((timing or {}).get("travelRatio")),
        "pictureT50": motion_picture_t50s(block),
        "progressDisagree": motion_progress_disagreement(block),
        "noMatchFrames": _motion_frames_with(frames, lambda x: x == FLAG_MOTION_NO_MATCH),
        "clippedFrames": _motion_frames_with(frames, lambda x: x == FLAG_MOTION_CLIPPED_AT_BORDER),
        "jitterFrames": _motion_frames_with(frames, lambda x: x.startswith(FLAG_FRAME_JITTER_PREFIX)),
        "frameVerdicts": {which: [judge_route(motion_frame_views(f, which), None, ()).verdict
                                  if motion_frame_views(f, which) else None for f in frames]
                          for which in ("same", "matched")},
        "lastFrame": None,
    }
    if block is None:
        raise_to(VERDICT_ERROR, "no-motion-block")
        return MotionJudgement(verdict, tuple(reasons), flags, family, kind, measures, report)
    if timing is None:
        raise_to(VERDICT_ERROR, "no-timing")
    if len(frames) < MOTION_MIN_FRAMES:
        raise_to(VERDICT_ERROR, "frames=%d<%d" % (len(frames), MOTION_MIN_FRAMES))
    if reached is None or reached < MOTION_REAL_REACHED_PROGRESS:
        raise_to(VERDICT_ERROR, "real-not-reached=%s<%.1f" % (_fmt3(reached), MOTION_REAL_REACHED_PROGRESS))
    not_modelled = FLAG_MOTION_NOT_MODELLED in flags
    if not_modelled:
        raise_to(VERDICT_FAIL, "flag:" + FLAG_MOTION_NOT_MODELLED)
    if FLAG_MOTION_SNAP in flags:
        raise_to(VERDICT_FAIL, "flag:" + FLAG_MOTION_SNAP)
    if FLAG_MOTION_STEPPED in flags:
        raise_to(VERDICT_WARN, "flag:" + FLAG_MOTION_STEPPED)
    if timing is not None and not not_modelled and verdict != VERDICT_ERROR:
        for name, value in (("lagS", lag), ("durationRatio", ratio)):
            if value is None:
                raise_to(VERDICT_FAIL, "%s=unmeasured" % name)
    if lag is not None:
        if motion_lag_fails(lag, real_duration):
            raise_to(VERDICT_FAIL, "lagS=%.3f>%.3f" % (lag, lag_line))
        elif abs(lag) > MOTION_WARN_FRACTION * lag_line:
            raise_to(VERDICT_WARN, "lagS=%.3f>%.3f" % (lag, MOTION_WARN_FRACTION * lag_line))
    if ratio is not None and measures["durationResolved"]:
        if motion_duration_fails(ratio):
            raise_to(VERDICT_FAIL, "durationRatio=%.3f" % ratio)
        elif ratio < MOTION_DURATION_RATIO_WARN_MIN or ratio > MOTION_DURATION_RATIO_WARN_MAX:
            raise_to(VERDICT_WARN, "durationRatio=%.3f" % ratio)
    if shape is not None:
        if shape > MOTION_CURVE_SHAPE_FAIL:
            raise_to(VERDICT_FAIL, "curveShapeDev=%.3f>%.3f" % (shape, MOTION_CURVE_SHAPE_FAIL))
        elif shape > MOTION_WARN_FRACTION * MOTION_CURVE_SHAPE_FAIL:
            raise_to(VERDICT_WARN, "curveShapeDev=%.3f>%.3f" % (shape, MOTION_WARN_FRACTION * MOTION_CURVE_SHAPE_FAIL))
    if kind == MOTION_KIND_SERVO and angle is not None:
        if angle > angle_line:
            raise_to(VERDICT_FAIL, "angleMaxDevDeg=%.3f>%.3f" % (angle, angle_line))
        elif angle > MOTION_WARN_FRACTION * angle_line:
            raise_to(VERDICT_WARN, "angleMaxDevDeg=%.3f>%.3f" % (angle, MOTION_WARN_FRACTION * angle_line))
    if frames and not motion_frame_views(frames[-1], "same"):
        raise_to(VERDICT_ERROR, "last-frame-no-pictures")
    last = motion_last_frame_route(sidecar)
    if last is not None and verdict != VERDICT_ERROR:
        if family in MOTION_LAST_FRAME_JUDGED_FAMILIES:
            for r in last.reasons:
                reasons.append("motion:last-frame:" + r)
            if _RANK[last.verdict] > _RANK[verdict]:
                verdict = last.verdict
        else:
            report["lastFrame"] = last.to_dict()
    return MotionJudgement(verdict, tuple(reasons), flags, family, kind, measures, report)


def motion_press_proof_problem(sidecar: Optional[Dict]) -> Optional[str]:
    """``press_proof_problem`` for a motion case (H.2: the press gate reads it like a state
    case), with one difference: a servo is driven through its target field, not pressed, so
    its proof may carry ``action`` null when it ``reached`` its target."""
    if not isinstance(sidecar, dict):
        return None
    block = motion_block(sidecar)
    proof = sidecar.get("stateProof")
    setup = sidecar.get("setup") if isinstance(sidecar.get("setup"), dict) else {}
    if (isinstance(block, dict) and block.get("kind") == MOTION_KIND_SERVO and isinstance(proof, dict)
            and proof.get("action") is None and not is_setup_fault(setup.get("status"))):
        return None if proof.get("reached") is True else (
            "press-proof: servo setup=%s action=null reached=%s" % (setup.get("status"), proof.get("reached")))
    return press_proof_problem(sidecar)


def is_motion_case(sidecar: Optional[Dict]) -> bool:
    """A sidecar judged by the motion judge: it carries a ``motion`` block or a motion state."""
    return isinstance(sidecar, dict) and (motion_block(sidecar) is not None
                                          or is_motion_state(sidecar.get("state")))


def judge_motion_case(sidecar: Dict) -> "CaseVerdict":
    """A motion case's CaseVerdict: ``judge_motion``, raised by the skin proof, and ``error``
    for a setup fault or a press proof that contradicts the case (judge_case's rules). The
    worst view and the blob maxima are the last frame's when it is judged, else empty."""
    case_id = str(sidecar.get("caseId") or "?")
    skin = sidecar.get("skin") if isinstance(sidecar.get("skin"), dict) else {}
    status = (sidecar.get("setup") or {}).get("status") if isinstance(sidecar.get("setup"), dict) else None
    motion = judge_motion(sidecar)
    verdict, reasons = motion.verdict, list(motion.reasons)
    last = motion_last_frame_route(sidecar) if motion.family in MOTION_LAST_FRAME_JUDGED_FAMILIES else None
    skin_verdict, skin_reasons = judge_skin(
        skin, ghost_built=FLAG_GHOST_NOT_BUILT not in (sidecar.get("flags") or []))
    reasons.extend(skin_reasons)
    if skin_verdict is not None and _RANK[skin_verdict] > _RANK[verdict]:
        verdict = skin_verdict
    if status is None or is_setup_fault(status):
        reasons.insert(0, "setup:%s" % (status or "missing"))
        verdict = VERDICT_ERROR
    contradiction = motion_press_proof_problem(sidecar)
    if contradiction is not None:
        reasons.insert(0, contradiction)
        verdict = VERDICT_ERROR
    state = sidecar.get("state")
    return CaseVerdict(case_id, sidecar.get("part"), skin.get("requested"), sidecar.get("source"),
                       verdict, tuple(reasons),
                       None if last is None or last.worst_view is None else "last-frame:%s" % last.worst_view,
                       last.max_shape_blob_px if last else 0, last.max_shape_blob_pct if last else None,
                       last.max_color_blob_px if last else 0, status,
                       state=state if is_state_case(state) else None, family=motion.family,
                       context=sidecar.get("context"), motion=motion)


def motion_case_counts(cases: Iterable["CaseVerdict"]) -> Optional[Dict[str, Any]]:
    """The verdicts document's ``motion`` section: the motion cases' verdicts per family, the
    cases per flag kind and the judge's lines; None when the sweep has no motion case."""
    motion = [c for c in cases if c.motion is not None]
    if not motion:
        return None
    families: Dict[str, Dict[str, int]] = {}
    flags: Dict[str, int] = {}
    for c in motion:
        fam = families.setdefault(str(c.motion.family or PRESS_UNKNOWN_FAMILY), {v: 0 for v in VERDICTS})
        fam[c.verdict] = fam.get(c.verdict, 0) + 1
        for kind in sorted({f.split(":", 1)[0] for f in c.motion.flags}):
            flags[kind] = flags.get(kind, 0) + 1
    return {"cases": len(motion), "families": dict(sorted(families.items())),
            "flags": dict(sorted(flags.items())), "thresholds": motion_thresholds()}


def motion_thresholds() -> Dict[str, Any]:
    return {"lagFailMinS": MOTION_LAG_FAIL_MIN_S, "lagFailRealFraction": MOTION_LAG_FAIL_REAL_FRACTION,
            "durationRatioFail": [MOTION_DURATION_RATIO_FAIL_MIN, MOTION_DURATION_RATIO_FAIL_MAX],
            "durationRatioWarn": [MOTION_DURATION_RATIO_WARN_MIN, MOTION_DURATION_RATIO_WARN_MAX],
            "curveShapeFail": MOTION_CURVE_SHAPE_FAIL, "warnFraction": MOTION_WARN_FRACTION,
            "servoAngleFailMinDeg": MOTION_SERVO_ANGLE_FAIL_MIN_DEG,
            "servoAngleFailSweepFraction": MOTION_SERVO_ANGLE_FAIL_SWEEP_FRACTION,
            "minFrames": MOTION_MIN_FRAMES, "realReachedProgress": MOTION_REAL_REACHED_PROGRESS}


def motion_summary(cases: Iterable["CaseVerdict"]) -> str:
    """The summary line's motion part (empty when the sweep has no motion case)."""
    counts = motion_case_counts(cases)
    if counts is None:
        return ""
    fl = counts["flags"]
    return " motion=%d notModelled=%d snap=%d stepped=%d" % (
        counts["cases"], fl.get(FLAG_MOTION_NOT_MODELLED, 0), fl.get(FLAG_MOTION_SNAP, 0),
        fl.get(FLAG_MOTION_STEPPED, 0))


def judge_case(sidecar: Dict) -> CaseVerdict:
    """Case verdict = the worst view, raised to ``fail`` by a missing / extra RENDERED
    mesh in the structural diff or a skin mismatch; ``error`` for a setup fault (the
    measurements, if any, are not a finding about the ghost).

    A state case (design D.6) is judged on two routes, the event route (the views and
    ``structure``) and the start route (each view's ``start`` and ``structureStart``),
    each like a stowed case; the case takes the worse route (the event route on a tie),
    every reason prefixed by its route. Its state flags then raise it:
    ``state-not-modelled:*`` and ``state-not-recorded`` to at least ``warn``,
    ``start-pose-not-first-frame`` to ``fail``; ``state-invisible`` is report-only. A
    state case with views but no ``start`` block is ``error`` (``start:no-views``). The
    stowed reference row is not judged. A stowed case is judged exactly as before P6.

    A P8 FX case (design E.4, an ``fx`` block) adds its FX half (``apply_fx``): the worse of
    the body routes and the FX measures, an entry whose halves did not converge capped at
    ``warn``; a Waterfall one reads ``reference`` (``apply_fx_reference``)."""
    if is_motion_case(sidecar):
        return judge_motion_case(sidecar)
    if is_p9_case(sidecar):
        return judge_p9_case(sidecar)
    case_id = str(sidecar.get("caseId") or "?")
    skin = sidecar.get("skin") if isinstance(sidecar.get("skin"), dict) else {}
    status = (sidecar.get("setup") or {}).get("status") if isinstance(sidecar.get("setup"), dict) else None
    views = [v for v in sidecar.get("views") or [] if isinstance(v, dict)]
    tags = sidecar.get("tags") if isinstance(sidecar.get("tags"), list) else []
    state = sidecar.get("state")
    state_case = is_state_case(state)
    routes: Tuple[RouteJudgement, ...] = ()
    flags: Tuple[str, ...] = ()
    if not state_case:
        r = judge_route(views, sidecar.get("structure"), tags)
        verdict, reasons, worst = r.verdict, list(r.reasons), r.worst_view
        max_px, max_pct, max_color = r.max_shape_blob_px, r.max_shape_blob_pct, r.max_color_blob_px
    else:
        cap, sun, spin = canopy_cap_for(sidecar), sun_tracker_cap_for(sidecar), spin_cap_for(sidecar)
        ev = judge_route(views, sidecar.get("structure"), tags, ROUTE_EVENT, cap, sun, spin)
        sv_views = start_views(sidecar)
        st = judge_route(sv_views or [], sidecar.get("structureStart"), tags, ROUTE_START, cap,
                         sun, spin)
        routes = (ev, st)
        worse = st if _RANK[st.verdict] > _RANK[ev.verdict] else ev
        verdict = worse.verdict
        worst = None if worse.worst_view is None else "%s:%s" % (worse.route, worse.worst_view)
        reasons = list(ev.reasons) + list(st.reasons)
        max_px = max(ev.max_shape_blob_px, st.max_shape_blob_px)
        pcts = [p for p in (ev.max_shape_blob_pct, st.max_shape_blob_pct) if p is not None]
        max_pct = max(pcts) if pcts else None
        max_color = max(ev.max_color_blob_px, st.max_color_blob_px)
        if views and sv_views is None:
            reasons.append("%s:no-views" % ROUTE_START)
            verdict = VERDICT_ERROR
        flags = state_flags(sidecar)
        for f in flags:
            floor = state_flag_floor(f)
            if floor is None:
                continue
            reasons.append("flag:%s" % f)
            if _RANK[floor] > _RANK[verdict]:
                verdict = floor
    skin_verdict, skin_reasons = judge_skin(
        skin, ghost_built=FLAG_GHOST_NOT_BUILT not in (sidecar.get("flags") or []))
    reasons.extend(skin_reasons)
    if skin_verdict is not None and _RANK[skin_verdict] > _RANK[verdict]:
        verdict = skin_verdict
    verdict, fx = apply_fx(sidecar, verdict, reasons)
    if status is None or is_setup_fault(status):
        reasons.insert(0, "setup:%s" % (status or "missing"))
        verdict = VERDICT_ERROR
    elif not views:
        reasons.insert(0, "no-views")
        verdict = VERDICT_ERROR
    contradiction = press_proof_problem(sidecar)
    if contradiction is not None:
        reasons.insert(0, contradiction)
        verdict = VERDICT_ERROR
    verdict, fx = apply_fx_reference(verdict, fx)
    proof = sidecar.get("stateProof") if isinstance(sidecar.get("stateProof"), dict) else {}
    return CaseVerdict(case_id, sidecar.get("part"), skin.get("requested"),
                       sidecar.get("source"), verdict, tuple(reasons), worst, max_px,
                       max_pct, max_color, status,
                       state=state if state_case else None,
                       family=proof.get("family") if state_case else None,
                       context=sidecar.get("context") if state_case else None,
                       routes=routes, state_flags=flags, fx=fx)


# ---------------------------------------------------------------------------
# Controls and completeness.
# ---------------------------------------------------------------------------

@dataclass(frozen=True)
class ControlsCheck:
    ok: bool
    state: Optional[str]
    outcomes: Tuple[Tuple[str, str], ...]
    problems: Tuple[str, ...]


STATE_CONTROL_IDS: Tuple[str, ...] = (CONTROL_STATE_EVENTS_DROPPED,
                                      CONTROL_STATE_EVENTS_DROPPED_AIR)


def manifest_control_set(manifest: Optional[Dict]) -> Tuple[str, ...]:
    """The control set a manifest's ``settings`` recompute to (``control_set``)."""
    settings = manifest.get("settings") if isinstance(manifest, dict) else None
    return control_set(settings if isinstance(settings, dict) else None)


def control_set_disagreement(manifest: Optional[Dict]) -> Optional[str]:
    """None when the manifest's written ``settings.controlSet`` (the ids comma-joined) is
    absent (a manifest written before P6) or equals the set recomputed from its
    ``states`` / ``contexts``; else the difference (design D.2: INVALID(parity-instrument))."""
    settings = manifest.get("settings") if isinstance(manifest, dict) else None
    if not isinstance(settings, dict) or SETTING_CONTROL_SET not in settings:
        return None
    written = settings.get(SETTING_CONTROL_SET)
    ids = tuple(written.split(",")) if isinstance(written, str) and written else ()
    want = manifest_control_set(manifest)
    if ids == want:
        return None
    return "settings.controlSet=%s recomputed=%s" % (written, ",".join(want))


def judge_state_control(sidecar: Optional[Dict]) -> Tuple[str, str]:
    """``PartParitySweepPlan.JudgeStateControl`` over a state control's sidecar (design
    D.6): ``ok`` only when the setup is not a fault, the press reached the state, at least
    one event was recorded, some event-route view fails on shape and some ``stowedRef``
    fails on shape too. Returns (outcome, detail)."""
    if not isinstance(sidecar, dict):
        return CONTROLS_BAD, "no sidecar"
    setup = sidecar.get("setup") if isinstance(sidecar.get("setup"), dict) else {}
    status = setup.get("status")
    if is_setup_fault(status):
        return CONTROLS_BAD, "setup %s" % (status or "<none>")
    proof = sidecar.get("stateProof") if isinstance(sidecar.get("stateProof"), dict) else {}
    if proof.get("reached") is not True:
        return CONTROLS_BAD, "the press never reached the state"
    events = proof.get("events")
    if not isinstance(events, list) or not events:
        return CONTROLS_BAD, "no event recorded"
    views = [v for v in sidecar.get("views") or [] if isinstance(v, dict)]
    if not views:
        return CONTROLS_BAD, "no views"
    if not any(_shape_fails(v) for v in views):
        return CONTROLS_BAD, "the event-route views pass on shape"
    if not any(_shape_fails(v.get("stowedRef")) for v in views):
        return CONTROLS_BAD, "stowedRef passes on shape in every view"
    return CONTROLS_OK, ""


# --- the motion controls (Appendix H.3), PartParityMotionRules.Judge* -------------------

def _cs_num(v: Optional[float]) -> str:
    """PartParityMotionRules.Num: ``nan`` for not measured, else ``0.###``."""
    if v is None:
        return "nan"
    text = "%.3f" % v
    text = text.rstrip("0").rstrip(".")
    return "0" if text in ("-0", "") else text


def _motion_control_verdict(why: List[str]) -> Tuple[str, str]:
    return (CONTROLS_OK, "") if not why else (CONTROLS_BAD, "; ".join(why))


def _timing_number(timing: Optional[Dict], key: str) -> Optional[float]:
    return _num(timing.get(key)) if isinstance(timing, dict) else None


def judge_motion_real_vs_real(timing: Optional[Dict], frame_interval_s: float, predicted_s: Optional[float],
                              end_frames_within_allowance: bool, setup_status: Optional[str]) -> Tuple[str, str]:
    """``JudgeRealVsReal``: copy B's curve against copy A's within the live capture's timing
    noise floor (``|lagS| <= max(one frame interval, 0.02 T)``, ``|durationRatio - 1| <= 0.05``,
    ``curveShapeDev <= 0.05`` when measured) and frame 0 and the last frame within the
    real-vs-real allowance. Returns (outcome, detail)."""
    if is_setup_fault(setup_status):
        return CONTROLS_BAD, "setup %s" % (setup_status or "<none>")
    if not isinstance(timing, dict):
        return CONTROLS_BAD, "no timing"
    lag_allowed = max(frame_interval_s, MOTION_REAL_VS_REAL_LAG_MOTION_FRACTION * (predicted_s or 0.0))
    lag, ratio, shape = (_timing_number(timing, k) for k in ("lagS", "durationRatio", "curveShapeDev"))
    why: List[str] = []
    if lag is None or abs(lag) > lag_allowed:
        why.append("lagS=" + _cs_num(lag))
    if ratio is None or abs(ratio - 1.0) > MOTION_REAL_VS_REAL_DURATION_TOLERANCE:
        why.append("durationRatio=" + _cs_num(ratio))
    if shape is not None and shape > MOTION_REAL_VS_REAL_CURVE_SHAPE_MAX:
        why.append("curveShapeDev=" + _cs_num(shape))
    if not end_frames_within_allowance:
        why.append("end frames differ")
    return _motion_control_verdict(why)


def judge_motion_ghost_slow(normal: Optional[Dict], slow: Optional[Dict], frame_interval_s: float,
                            slow_last_frame_passes: bool, setup_status: Optional[str]) -> Tuple[str, str]:
    """``JudgeGhostSlow``, relative to the same subject's normal route: the duration ratio
    doubles ([1.9, 2.1]), the onset stays within one frame interval, the slow route fails on
    duration and its last frame passes the P6 end-state rules."""
    if is_setup_fault(setup_status):
        return CONTROLS_BAD, "setup %s" % (setup_status or "<none>")
    if not isinstance(normal, dict) or not isinstance(slow, dict):
        return CONTROLS_BAD, "no timing"
    why: List[str] = []
    ratio = _motion_ratio(_timing_number(slow, "durationRatio"), _timing_number(normal, "durationRatio"))
    if ratio is None or ratio < MOTION_SLOW_RATIO_MIN or ratio > MOTION_SLOW_RATIO_MAX:
        why.append("ratio=" + _cs_num(ratio))
    onset = _motion_diff(_timing_number(slow, "onsetLagS"), _timing_number(normal, "onsetLagS"))
    if onset is None or abs(onset) > frame_interval_s:
        why.append("onset=" + _cs_num(onset))
    if not motion_duration_fails(_timing_number(slow, "durationRatio")):
        why.append("slow route does not fail on duration")
    if not slow_last_frame_passes:
        why.append("slow last frame fails the end-state rules")
    return _motion_control_verdict(why)


def motion_late_must_fail_on_lag(real_duration_s: Optional[float]) -> bool:
    """Whether the late route must fail on lag: only when the 1.0 s shift is past the lag
    fail line for that real motion (``max(0.5 s, 0.25 T_real)``), so a real motion longer
    than about 4 s holds the shift inside the line and the requirement is the relative one."""
    return MOTION_LATE_SHIFT_S > motion_lag_line(real_duration_s)


def judge_motion_ghost_late(normal: Optional[Dict], late: Optional[Dict],
                            setup_status: Optional[str]) -> Tuple[str, str]:
    """``JudgeGhostLate``, relative to the same subject's normal route: ``lagS(late) -
    lagS(normal)`` in [0.98, 1.02] s and ``durationRatio`` unchanged within 0.02; the late
    route failing on lag is required only when ``motion_late_must_fail_on_lag`` (H.3)."""
    if is_setup_fault(setup_status):
        return CONTROLS_BAD, "setup %s" % (setup_status or "<none>")
    if not isinstance(normal, dict) or not isinstance(late, dict):
        return CONTROLS_BAD, "no timing"
    why: List[str] = []
    shift = _motion_diff(_timing_number(late, "lagS"), _timing_number(normal, "lagS"))
    if shift is None or shift < MOTION_LATE_LAG_MIN or shift > MOTION_LATE_LAG_MAX:
        why.append("lag shift=" + _cs_num(shift))
    dr = _motion_diff(_timing_number(late, "durationRatio"), _timing_number(normal, "durationRatio"))
    if dr is None or abs(dr) > MOTION_LATE_DURATION_TOLERANCE:
        why.append("durationRatio change=" + _cs_num(dr))
    real_duration = motion_real_duration(late)
    if motion_late_must_fail_on_lag(real_duration) and not motion_lag_fails(
            _timing_number(late, "lagS"), real_duration):
        why.append("late route does not fail on lag")
    return _motion_control_verdict(why)


def motion_end_frames_within_allowance(block: Optional[Dict]) -> bool:
    """Frame 0 and the last frame of a real-vs-real control within the real-vs-real allowance
    of 4.5 (``PartParitySweepPlan`` ``ctl-real-vs-real``): every view's same-time block has no
    real-only or ghost-only pixel outside the edge tolerance (``realOnlyTolPx`` /
    ``ghostOnlyTolPx``; the two copies sit at different places, so an edge can differ by a
    pixel), no patch of colour pixels over the threshold larger than REAL_VS_REAL_COLOR_NOISE_PX
    and at most REAL_VS_REAL_COLOR_TOTAL_PX of them, and some view has coverage."""
    frames = motion_frames(block)
    if not frames:
        return False
    for frame in (frames[0], frames[-1]):
        views = [v for v in _motion_list(frame.get("views")) if isinstance(v, dict)]
        if not views:
            return False
        for v in views:
            m = v.get("same")
            if not isinstance(m, dict) or m.get("realOnlyTolPx") != 0 or m.get("ghostOnlyTolPx") != 0 \
                    or (_num(m.get("colorBlobPx")) or 0) > REAL_VS_REAL_COLOR_NOISE_PX \
                    or (_num(m.get("colorOverPx")) or 0) > REAL_VS_REAL_COLOR_TOTAL_PX:
                return False
        if not any((_num((v.get("same") or {}).get("realPx")) or 0) > 0 for v in views):
            return False
    return True


def motion_normal_id(control_id: str) -> str:
    """The sidecar id of a slow or late control's normal route."""
    return control_id + MOTION_CONTROL_NORMAL_SUFFIX


def judge_motion_control(cid: str, sidecars: Dict[str, Optional[Dict]]) -> Tuple[str, str]:
    """A motion control re-judged from its sidecar(s) (H.3), as the C# judges do. Returns
    (outcome, detail)."""
    side = sidecars.get(cid)
    if not isinstance(side, dict):
        return CONTROLS_BAD, "no sidecar"
    setup = side.get("setup") if isinstance(side.get("setup"), dict) else {}
    status = setup.get("status")
    block = motion_block(side)
    timing = block.get("timing") if isinstance(block, dict) else None
    if cid in MOTION_REAL_VS_REAL_CONTROL_IDS:
        # The air control judges the canopy-scale curves only (H.3): stock aims each open
        # canopy along its own airflow every tick, so two chutes falling side by side never
        # draw the same last frame. PartParityMotionDriver's air judge passes true the same way.
        ends_ok = (True if cid == CONTROL_MOTION_REAL_VS_REAL_AIR
                   else motion_end_frames_within_allowance(block))
        return judge_motion_real_vs_real(timing, motion_frame_interval(block),
                                         _num((block or {}).get("predictedS")),
                                         ends_ok, status)
    if is_setup_fault(status):
        return CONTROLS_BAD, "setup %s" % (status or "<none>")
    normal_side = sidecars.get(motion_normal_id(cid))
    if not isinstance(normal_side, dict):
        return CONTROLS_BAD, "no normal route sidecar %s" % motion_normal_id(cid)
    normal_status = (normal_side.get("setup") or {}).get("status") \
        if isinstance(normal_side.get("setup"), dict) else None
    if is_setup_fault(normal_status):
        return CONTROLS_BAD, "normal route setup %s" % (normal_status or "<none>")
    normal_block = motion_block(normal_side)
    normal = normal_block.get("timing") if isinstance(normal_block, dict) else None
    if cid == CONTROL_MOTION_GHOST_SLOW:
        last = motion_last_frame_route(side)
        passes = last is not None and last.verdict != VERDICT_FAIL
        return judge_motion_ghost_slow(normal, timing, motion_frame_interval(block), passes, status)
    if cid == CONTROL_MOTION_GHOST_LATE:
        return judge_motion_ghost_late(normal, timing, status)
    return CONTROLS_BAD, "unknown motion control"


def _shape_fails(m: Any) -> bool:
    """``PartParitySweepPlan.ShapeFails``: the larger shape blob over the px or pct line."""
    if not isinstance(m, dict):
        return False
    blob = max(_num(m.get("realOnlyBlobPx")) or 0, _num(m.get("ghostOnlyBlobPx")) or 0)
    pct = max(_num(m.get("realOnlyBlobPct")) or 0.0, _num(m.get("ghostOnlyBlobPct")) or 0.0)
    return blob > SHAPE_BLOB_FAIL_PX or pct > SHAPE_BLOB_FAIL_PCT


def check_controls(manifest: Dict,
                   sidecars: Optional[Dict[str, Optional[Dict]]] = None) -> ControlsCheck:
    """Every control of the run's set (``control_set`` over the manifest's ``settings``:
    the stowed eight, the orbit state nine or the air four, design D.2) must be recorded
    with outcome ``ok``, and the manifest's own controls state must read ``ok``. A sweep
    run with ``controls=false`` (state ``off``) proves nothing about the instrument, so it
    fails this check too. With ``sidecars``, a state control the manifest records ``ok`` is
    re-judged from its sidecar (``judge_state_control``) and a disagreement is a problem; in
    an FX run every control is (``judge_fx_control``), and an optional one recorded ``n/a``
    (``control_not_applicable``) is met."""
    outcomes: Dict[str, str] = {}
    for c in manifest.get("controls") or []:
        if isinstance(c, dict) and isinstance(c.get("id"), str):
            outcomes[c["id"]] = str(c.get("outcome"))
    ids = manifest_control_set(manifest)
    settings = manifest.get("settings")
    settings = settings if isinstance(settings, dict) else None
    p9_run = is_burst_run(settings) or is_dust_run(settings)
    fx_run = is_fx_run(settings) and not p9_run
    motion_run = is_motion_run(settings)
    problems: List[str] = []
    for cid in ids:
        got = outcomes.get(cid)
        if got is None:
            problems.append("%s:absent" % cid)
        elif control_not_applicable(cid, got):
            continue
        elif got == CONTROLS_NOT_APPLICABLE and cid in KNOWN_DIFFERENCE_CONTROL_IDS:
            # n/a while the known difference stands (G.4), and only when its evidence says so.
            if sidecars is not None:
                outcome, detail = judge_p9_control(cid, sidecars.get(cid))
                if outcome != CONTROLS_NOT_APPLICABLE:
                    problems.append("%s:recorded-n/a-judged-%s(%s)" % (cid, outcome, detail))
        elif got != CONTROLS_OK:
            problems.append("%s:%s" % (cid, got))
        elif sidecars is not None and p9_run:
            outcome, detail = judge_p9_control(cid, sidecars.get(cid))
            if outcome != CONTROLS_OK:
                problems.append("%s:recorded-ok-judged-%s(%s)" % (cid, outcome, detail))
        elif sidecars is not None and motion_run and cid in MOTION_CONTROL_IDS:
            outcome, detail = judge_motion_control(cid, sidecars)
            if outcome != CONTROLS_OK:
                problems.append("%s:recorded-ok-judged-%s(%s)" % (cid, outcome, detail))
        elif sidecars is not None and (fx_run or cid in STATE_CONTROL_IDS):
            outcome, detail = (judge_fx_control(cid, sidecars.get(cid)) if fx_run
                               else judge_state_control(sidecars.get(cid)))
            if outcome != CONTROLS_OK:
                problems.append("%s:recorded-ok-judged-%s(%s)" % (cid, outcome, detail))
    state = (manifest.get("progress") or {}).get("controls") \
        if isinstance(manifest.get("progress"), dict) else None
    if state != CONTROLS_OK:
        problems.append("progress.controls=%s" % state)
    ordered = tuple((cid, outcomes[cid]) for cid in ids if cid in outcomes)
    return ControlsCheck(not problems, state, ordered, tuple(problems))


def host_damage(manifest: Dict) -> Optional[str]:
    """None while the C# host-integrity guard never tripped, else one problem line naming
    the reason and detail (``progress.hostDamaged`` true). A damaged host stops the sweep
    with its remaining cases unrun, so the sweep says nothing about those parts."""
    progress = manifest.get("progress") if isinstance(manifest.get("progress"), dict) else {}
    if progress.get("hostDamaged") is not True:
        return None
    return "host damaged: reason=%s detail=%s" % (progress.get("hostDamage"),
                                                  progress.get("hostDamageDetail"))


def _sidecar_complete(sidecar: Optional[Dict], case_id: str,
                      atlases: Optional[Collection[str]] = None) -> Optional[str]:
    """None when the sidecar is a complete record of ``case_id``; else why not. With
    ``atlases`` (the harvested atlas file names), a case with views must also name an
    atlas that was harvested: its pictures are the evidence the viewer shows."""
    if not isinstance(sidecar, dict):
        return "no-sidecar"
    if sidecar.get("schema") != CASE_SCHEMA:
        return "schema=%s" % sidecar.get("schema")
    if sidecar.get("caseId") != case_id:
        return "caseId=%s" % sidecar.get("caseId")
    setup = sidecar.get("setup")
    status = setup.get("status") if isinstance(setup, dict) else None
    if status not in SETUP_STATUSES:
        return "setup.status=%s" % status
    if is_setup_fault(status):
        return None  # a recorded setup fault is a complete record
    if is_motion_case(sidecar):
        return motion_sidecar_incomplete(sidecar, atlases)
    if is_p9_case(sidecar):
        return p9_sidecar_incomplete(sidecar, atlases)
    views = sidecar.get("views")
    if not isinstance(views, list) or not views:
        return "no-views"
    if atlases is not None:
        meta = sidecar.get("atlas")
        name = meta.get("file") if isinstance(meta, dict) else None
        if not name:
            return "no-atlas"
        if name not in atlases:
            return "atlas-missing:%s" % name
    return fx_atlas_problem(sidecar, atlases)


@dataclass(frozen=True)
class CompletenessCheck:
    ok: bool
    planned: int
    complete: int
    setup_faults: int
    problems: Tuple[str, ...]


def check_completeness(manifest: Dict, sidecars: Dict[str, Optional[Dict]],
                       isolate_lines: Sequence[str] = (),
                       inflight_lines: Sequence[str] = (),
                       atlases: Optional[Collection[str]] = None) -> CompletenessCheck:
    """The sweep reached ``progress.complete = true``; every planned case (the
    manifest's ``cases[]``, which already leaves the exclusions out) and, when controls
    ran, every control has a complete sidecar or a recorded setup fault; and no case
    is still owed a solo run (``isolate.txt``). A stale ``inflight.txt`` at the end
    names a case the last step left in flight, so it is a problem too. ``sidecars``
    maps case id -> parsed sidecar (None: present but unreadable); ``atlases``, when
    given, is the set of harvested atlas file names a case with views must name."""
    problems: List[str] = []
    progress = manifest.get("progress") if isinstance(manifest.get("progress"), dict) else {}
    if progress.get("complete") is not True:
        problems.append("progress.complete=%s" % progress.get("complete"))
    planned_ids: List[str] = []
    for entry in manifest.get("cases") or []:
        if isinstance(entry, dict) and isinstance(entry.get("caseId"), str):
            planned_ids.append(entry["caseId"])
    if not planned_ids:
        problems.append("no planned cases")
    if progress.get("controls") != CONTROLS_OFF:
        outcomes = {c.get("id"): c.get("outcome") for c in manifest.get("controls") or []
                    if isinstance(c, dict) and isinstance(c.get("id"), str)}
        ctl_ids = [c for c in manifest_control_set(manifest)
                   if not control_not_applicable(c, outcomes.get(c))]
        planned_ids = list(ctl_ids) + [c for c in planned_ids if c not in ctl_ids]
    complete = faults = 0
    incomplete: List[str] = []
    for cid in planned_ids:
        why = _sidecar_complete(sidecars.get(cid), cid, atlases)
        if why is None:
            complete += 1
            status = ((sidecars.get(cid) or {}).get("setup") or {}).get("status")
            if is_setup_fault(status):
                faults += 1
        else:
            incomplete.append("%s:%s" % (cid, why))
    if incomplete:
        problems.append("%d case(s) without a complete sidecar: %s"
                        % (len(incomplete), ", ".join(incomplete[:5])
                           + (" ..." if len(incomplete) > 5 else "")))
    owed = [l.strip() for l in isolate_lines if l.strip() and not l.strip().startswith("#")]
    if owed:
        problems.append("isolate.txt owes %d solo run(s): %s" % (len(owed), ", ".join(owed[:5])))
    stale = [l.strip() for l in inflight_lines if l.strip() and not l.strip().startswith("#")]
    if stale:
        problems.append("inflight.txt left behind: %s" % ", ".join(stale[:5]))
    return CompletenessCheck(not problems, len(planned_ids), complete, faults, tuple(problems))


@dataclass(frozen=True)
class PressCheck:
    """The press gate (design D.6). ``families`` maps a family with planned state cases to
    ``(cases, press-failed)``; ``problems`` names each family over the line."""
    ok: bool
    families: Tuple[Tuple[str, int, int], ...]
    problems: Tuple[str, ...]

    def to_dict(self) -> Dict[str, Any]:
        return {"ok": self.ok,
                "families": {f: {"cases": n, "pressFailed": k} for f, n, k in self.families},
                "problems": list(self.problems)}


# The press gate's bucket for a state case whose row and sidecar both lack a family.
PRESS_UNKNOWN_FAMILY = "unknown"


def check_state_press(manifest: Dict, sidecars: Dict[str, Optional[Dict]]) -> Optional[PressCheck]:
    """The fail-open guard on the press path (design D.6): per family with planned cases,
    when more than half of its cases (so also its only case) end ``action-failed`` or
    ``state-timeout`` (``PRESS_GATE_STATUSES``), the family's press, wait or poll path is
    broken: a problem naming the family, its counts and its first such case's status and
    detail. EVERY planned state case counts (``is_state_case`` of its manifest row's
    ``state`` or of its sidecar's; a stowed context case such as the stacked shroud presses
    nothing and does not count, nor do the controls). Its family is the row's ``family``,
    else the sidecar's ``stateProof.family``, else its ``fx.family``, else
    ``PRESS_UNKNOWN_FAMILY`` (a crashed case's sidecar may carry no proof, so a family-less
    case is still counted); the four FX families count like P6's, and a press that did
    nothing under its own status (``fx_press_failed``) counts as failed; a case's status is
    the sidecar's ``setup.status``, else the row's ``setupStatus``. None when no planned
    case is a state case (a stowed run: the gate does not apply)."""
    ctl = set(ALL_CONTROL_IDS)
    dead_press = set()
    per_family: Dict[str, List[Tuple[str, Optional[str], Optional[str]]]] = {}
    for entry in manifest.get("cases") or []:
        if not isinstance(entry, dict) or not isinstance(entry.get("caseId"), str):
            continue
        cid = entry["caseId"]
        if cid in ctl:
            continue
        side = sidecars.get(cid) if isinstance(sidecars.get(cid), dict) else None
        if not (is_state_case(entry.get("state"))
                or (side is not None and is_state_case(side.get("state")))):
            continue
        proof = (side or {}).get("stateProof")
        family = entry.get("family")
        if not isinstance(family, str) or not family:
            family = proof.get("family") if isinstance(proof, dict) else None
        if not isinstance(family, str) or not family:
            family = (fx_block(side) or {}).get("family")
        if not isinstance(family, str) or not family:
            family = (motion_block(side) or {}).get("family")
        if not isinstance(family, str) or not family:
            family = (burst_block(side) or dust_block(side) or {}).get("family")
        if not isinstance(family, str) or not family:
            family = PRESS_UNKNOWN_FAMILY
        setup = (side or {}).get("setup")
        status = setup.get("status") if isinstance(setup, dict) else None
        detail = setup.get("detail") if isinstance(setup, dict) else None
        if status is None:
            status = entry.get("setupStatus")
        if fx_press_failed(status, detail, side) or p9_press_failed(status):
            dead_press.add(cid)
        per_family.setdefault(family, []).append((cid, status, detail))
    if not per_family:
        return None
    known = FAMILIES + tuple(f for f in FX_FAMILIES if f not in FAMILIES)
    known += tuple(f for f in MOTION_FAMILIES if f not in known)
    order = {f: i for i, f in enumerate(known + tuple(f for f in BUILT_FAMILIES if f not in known))}
    rows: List[Tuple[str, int, int]] = []
    problems: List[str] = []
    for family in sorted(per_family, key=lambda f: (order.get(f, len(order)), f)):
        cases = per_family[family]
        failed = [c for c in cases if c[1] in PRESS_GATE_STATUSES or c[0] in dead_press]
        rows.append((family, len(cases), len(failed)))
        if 2 * len(failed) > len(cases):
            cid, status, detail = failed[0]
            problems.append("family=%s %d/%d case(s) %s: first %s %s: %s"
                            % (family, len(failed), len(cases), "|".join(PRESS_GATE_STATUSES),
                               cid, status, detail if detail else "-"))
    return PressCheck(not problems, tuple(rows), tuple(problems))


# ---------------------------------------------------------------------------
# The Python recompute of the shape measures (PartParityMetrics.Measure, shape half).
#
# Definitions, exactly the C# ones: coverage is the alpha byte >= 128; a real-only
# pixel counts toward the TOLERANT mismatch only when no ghost-covered pixel lies in
# its 8-neighbourhood (and the mirror for ghost-only; including the pixel itself is
# equivalent, since a real-only pixel is not ghost-covered); a blob is a 4-connected
# component; bbox is [x, y, w, h] of the covered pixels; the centroid is the mean of
# the pixel centres (x + 0.5, y + 0.5); iou is and / or, 1 when both sides are empty.
#
# Rows are Python ints (bit (w - 1 - x) is pixel x), so the dilation, the masks and
# the counts are whole-row integer operations, and the blobs are found over row runs.
# ---------------------------------------------------------------------------

_BIT_TABLE = bytes((0x31 if b >= COVERAGE_ALPHA_BYTE else 0x30) for b in range(256))


def tile_alpha_rows(pixels: bytes, width: int, bpp: int, x0: int, y0: int,
                    tile: int) -> List[int]:
    """The coverage rows of one atlas tile: ``tile`` ints, bit ``tile - 1 - x`` set
    when pixel x of that row has alpha >= 0.5."""
    if bpp != 4:
        raise ValueError("atlas is not RGBA (bytes per pixel %d)" % bpp)
    rows = []
    stride = width * 4
    for y in range(tile):
        start = (y0 + y) * stride + x0 * 4
        alpha = pixels[start + 3:start + tile * 4:4]
        if len(alpha) != tile:
            raise ValueError("atlas tile out of range at row %d" % (y0 + y))
        rows.append(int(alpha.translate(_BIT_TABLE), 2))
    return rows


def _dilate(rows: Sequence[int], width: int) -> List[int]:
    full = (1 << width) - 1
    horiz = [(r | (r << 1) | (r >> 1)) & full for r in rows]
    out = []
    n = len(horiz)
    for y in range(n):
        v = horiz[y]
        if y > 0:
            v |= horiz[y - 1]
        if y + 1 < n:
            v |= horiz[y + 1]
        out.append(v)
    return out


def _runs(row: int, width: int) -> List[Tuple[int, int]]:
    """[x_start, x_end] (inclusive) runs of set pixels in one row."""
    if not row:
        return []
    text = format(row, "0%db" % width)
    return [(m.start(), m.end() - 1) for m in re.finditer("1+", text)]


def largest_blob(rows: Sequence[int], width: int) -> int:
    """Size of the largest 4-connected component (0 when empty): runs of one row join
    runs of the next row they overlap in x, union-find over the runs."""
    parent: List[int] = []
    size: List[int] = []

    def find(i: int) -> int:
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    prev: List[Tuple[int, int, int]] = []
    for row in rows:
        cur: List[Tuple[int, int, int]] = []
        for a, b in _runs(row, width):
            idx = len(parent)
            parent.append(idx)
            size.append(b - a + 1)
            for pa, pb, pidx in prev:
                if pb < a or pa > b:
                    continue
                ra, rb = find(idx), find(pidx)
                if ra != rb:
                    if size[ra] < size[rb]:
                        ra, rb = rb, ra
                    parent[rb] = ra
                    size[ra] += size[rb]
            cur.append((a, b, idx))
        prev = cur
    best = 0
    for i in range(len(parent)):
        if parent[i] == i and size[i] > best:
            best = size[i]
    return best


def _bit_weights(width: int) -> List[int]:
    """W_k: the int whose bit b is set when bit k of b is set (b < width)."""
    weights = []
    k = 0
    while (1 << k) < width:
        w = 0
        for b in range(width):
            if (b >> k) & 1:
                w |= 1 << b
        weights.append(w)
        k += 1
    return weights


def _shape(rows: Sequence[int], width: int, weights: Sequence[int]) -> Dict[str, Any]:
    count = 0
    sum_x = 0
    sum_y = 0
    min_x = min_y = None
    max_x = max_y = None
    border = False
    left = 1 << (width - 1)
    for y, r in enumerate(rows):
        if not r:
            continue
        c = r.bit_count()
        count += c
        sum_y += y * c
        bit_sum = 0
        for k, w in enumerate(weights):
            bit_sum += (1 << k) * (r & w).bit_count()
        sum_x += (width - 1) * c - bit_sum
        lo_x = width - r.bit_length()
        hi_x = width - 1 - ((r & -r).bit_length() - 1)
        min_x = lo_x if min_x is None else min(min_x, lo_x)
        max_x = hi_x if max_x is None else max(max_x, hi_x)
        if min_y is None:
            min_y = y
        max_y = y
        if r & left or r & 1:
            border = True
    if count and (min_y == 0 or max_y == len(rows) - 1):
        border = True
    if not count:
        return {"px": 0, "bbox": None, "centroid": None, "touchesBorder": False}
    return {"px": count,
            "bbox": [min_x, min_y, max_x - min_x + 1, max_y - min_y + 1],
            "centroid": [(sum_x + 0.5 * count) / count, (sum_y + 0.5 * count) / count],
            "touchesBorder": border}


def recompute_view(real_rows: Sequence[int], ghost_rows: Sequence[int],
                   width: int) -> Dict[str, Any]:
    """The shape measures of one view from its two coverage-row lists, keyed as the
    sidecar keys them."""
    full = (1 << width) - 1
    weights = _bit_weights(width)
    dil_real = _dilate(real_rows, width)
    dil_ghost = _dilate(ghost_rows, width)
    real_only_tol: List[int] = []
    ghost_only_tol: List[int] = []
    out = {"realPx": 0, "ghostPx": 0, "andPx": 0, "orPx": 0, "realOnlyPx": 0,
           "ghostOnlyPx": 0, "realOnlyTolPx": 0, "ghostOnlyTolPx": 0}
    for r, g, dr, dg in zip(real_rows, ghost_rows, dil_real, dil_ghost):
        ro = r & ~g & full
        go = g & ~r & full
        rt = ro & ~dg & full
        gt = go & ~dr & full
        out["realPx"] += r.bit_count()
        out["ghostPx"] += g.bit_count()
        out["andPx"] += (r & g).bit_count()
        out["orPx"] += (r | g).bit_count()
        out["realOnlyPx"] += ro.bit_count()
        out["ghostOnlyPx"] += go.bit_count()
        out["realOnlyTolPx"] += rt.bit_count()
        out["ghostOnlyTolPx"] += gt.bit_count()
        real_only_tol.append(rt)
        ghost_only_tol.append(gt)
    out["realOnlyBlobPx"] = largest_blob(real_only_tol, width)
    out["ghostOnlyBlobPx"] = largest_blob(ghost_only_tol, width)
    rs = _shape(real_rows, width, weights)
    gs = _shape(ghost_rows, width, weights)
    out["bbox"] = {"real": rs["bbox"], "ghost": gs["bbox"]}
    out["centroid"] = {"real": rs["centroid"], "ghost": gs["centroid"]}
    out["touchesBorder"] = {"real": rs["touchesBorder"], "ghost": gs["touchesBorder"]}
    out["iou"] = out["andPx"] / out["orPx"] if out["orPx"] > 0 else 1.0
    return out


RECOMPUTED_INT_KEYS: Tuple[str, ...] = (
    "realPx", "ghostPx", "andPx", "orPx", "realOnlyPx", "ghostOnlyPx",
    "realOnlyTolPx", "ghostOnlyTolPx", "realOnlyBlobPx", "ghostOnlyBlobPx",
)


def _float_equal(a: Any, b: Any) -> bool:
    if a is None or b is None:
        return a is None and b is None
    try:
        return abs(float(a) - float(b)) <= RECOMPUTE_FLOAT_TOLERANCE * max(1.0, abs(float(b)))
    except (TypeError, ValueError):
        return False


def compare_view(recorded: Dict, recomputed: Dict) -> List[str]:
    """Every difference between a sidecar view and its recompute, as
    ``<view>.<key>:<recorded>!=<recomputed>``."""
    view = str(recorded.get("view") or "?")
    diffs: List[str] = []
    for key in RECOMPUTED_INT_KEYS:
        if recorded.get(key) != recomputed[key]:
            diffs.append("%s.%s:%s!=%s" % (view, key, recorded.get(key), recomputed[key]))
    for side in ATLAS_ROWS:
        rb = (recorded.get("bbox") or {}).get(side)
        if rb != recomputed["bbox"][side]:
            diffs.append("%s.bbox.%s:%s!=%s" % (view, side, rb, recomputed["bbox"][side]))
        rt = (recorded.get("touchesBorder") or {}).get(side)
        if rt != recomputed["touchesBorder"][side]:
            diffs.append("%s.touchesBorder.%s:%s!=%s"
                         % (view, side, rt, recomputed["touchesBorder"][side]))
        rc = (recorded.get("centroid") or {}).get(side)
        nc = recomputed["centroid"][side]
        if (rc is None) != (nc is None) or (
                rc is not None and not (isinstance(rc, list) and len(rc) == 2
                                        and _float_equal(rc[0], nc[0])
                                        and _float_equal(rc[1], nc[1]))):
            diffs.append("%s.centroid.%s:%s!=%s" % (view, side, rc, nc))
    if not _float_equal(recorded.get("iou"), recomputed["iou"]):
        diffs.append("%s.iou:%s!=%s" % (view, recorded.get("iou"), recomputed["iou"]))
    return diffs


PngReader = Callable[[str], Tuple[int, int, int, bytes]]


def recompute_case(sidecar: Dict, atlas: Tuple[int, int, int, bytes]) -> List[str]:
    """Recompute every view of one case from its decoded atlas (``(w, h, bpp,
    pixels)``, rows top-down) and return the differences with the sidecar. An atlas
    whose layout does not match the sidecar's ``atlas`` block is itself a difference. A motion
    case's P6 atlas is read with the stowed case's two rows (``is_four_row_case``)."""
    width, height, bpp, pixels = atlas
    meta = sidecar.get("atlas") if isinstance(sidecar.get("atlas"), dict) else {}
    tile = meta.get("tile")
    cols = meta.get("cols") or []
    rows = meta.get("rows") or []
    if not isinstance(tile, int) or tile <= 0 or not cols:
        return ["atlas block unusable: tile=%s cols=%s" % (tile, cols)]
    if is_four_row_case(sidecar):
        return _recompute_state_case(sidecar, atlas, tile, list(cols), list(rows))
    if list(rows) != list(ATLAS_ROWS):
        return ["atlas rows=%s (expected %s)" % (rows, list(ATLAS_ROWS))]
    if width != tile * len(cols) or height != tile * len(ATLAS_ROWS):
        return ["atlas size %dx%d != %d cols x %d rows of %d px"
                % (width, height, len(cols), len(ATLAS_ROWS), tile)]
    if bpp != 4:
        return ["atlas is not RGBA (bytes per pixel %d)" % bpp]
    diffs: List[str] = []
    views = [v for v in sidecar.get("views") or [] if isinstance(v, dict)]
    if len(views) != len(cols):
        diffs.append("views=%d atlas cols=%d" % (len(views), len(cols)))
    for view in views:
        name = view.get("view")
        if name not in cols:
            diffs.append("%s: not in the atlas columns %s" % (name, cols))
            continue
        if view.get("width") != tile or view.get("height") != tile:
            diffs.append("%s.size:%sx%s!=%d" % (name, view.get("width"), view.get("height"), tile))
            continue
        c = cols.index(name)
        real_rows = tile_alpha_rows(pixels, width, bpp, c * tile, 0, tile)
        ghost_rows = tile_alpha_rows(pixels, width, bpp, c * tile, tile, tile)
        diffs.extend(compare_view(view, recompute_view(real_rows, ghost_rows, tile)))
    return diffs


STOWED_REF_INT_KEYS: Tuple[str, ...] = tuple(k for k in STOWED_REF_KEYS if not k.endswith("Pct"))
STOWED_REF_PCT_KEYS: Tuple[str, ...] = tuple(k for k in STOWED_REF_KEYS if k.endswith("Pct"))
# Each blob percentage of a view's three blocks is 100 * blob / the view's projected box
# area (one area per view: the box is shared by every row).
_PCT_BLOB_KEY = {"realOnlyBlobPct": "realOnlyBlobPx", "ghostOnlyBlobPct": "ghostOnlyBlobPx"}


def start_reload_problem(sidecar: Dict) -> Optional[str]:
    """The reloaded start route's flag and its ``real-start`` atlas row go together, on a
    four-row state case only (``is_four_row_case``); None when they agree or no atlas was
    written."""
    atlas = sidecar.get("atlas") if isinstance(sidecar.get("atlas"), dict) else {}
    rows = atlas.get("rows")
    if not isinstance(rows, list):
        return None
    row, flag = ROW_REAL_START in rows, start_reloaded(sidecar)
    if row == flag and not (row and not is_four_row_case(sidecar)):
        return None
    return "start reload: flag=%s but atlas rows=%s" % (str(flag).lower(), rows)


def state_view_block_problems(sidecar: Dict) -> List[str]:
    """The view-block shape a state case must carry (design D.2, D.6): every view has a
    ``start`` block with every ``START_KEYS`` key and a ``stowedRef`` block with every
    ``STOWED_REF_KEYS`` key, and a reloaded start route has both its flag and its row
    (``start_reload_problem``, any case). A stowed case, a motion case (``is_four_row_case``:
    its views carry ``start`` and ``stowedRef`` null, its blocks are ``motion_case_problems``'
    and a missing ``motion`` block is completeness's), or a case with no views, has no other
    problem. Run over every case, not only the recompute sample."""
    reload = start_reload_problem(sidecar)
    problems: List[str] = [] if reload is None else [reload]
    if not is_four_row_case(sidecar):
        return problems
    for v in sidecar.get("views") or []:
        if not isinstance(v, dict):
            continue
        name = v.get("view")
        for block, keys in (("start", START_KEYS), ("stowedRef", STOWED_REF_KEYS)):
            got = v.get(block)
            if not isinstance(got, dict):
                problems.append("%s.%s: block missing" % (name, block))
                continue
            missing = [k for k in keys if k not in got]
            if missing:
                problems.append("%s.%s: missing key(s) %s" % (name, block, ",".join(missing)))
    return problems


def _stowed_ref_pct_diffs(view: Dict, ref: Dict) -> List[str]:
    """The ``stowedRef`` blob percentages checked against the view's own box area: a
    percentage is null exactly when the view's is (no box area), 0 for a zero blob, and
    otherwise equals 100 * its blob / the area every non-zero blob of the view's three
    blocks implies (all of them must imply one area). The sidecar does not carry the area
    itself, so a view whose only non-zero blob is the ``stowedRef`` one checks that
    percentage for being a number and nothing more."""
    name = str(view.get("view") or "?")
    diffs: List[str] = []
    area_null = _num(view.get("realOnlyBlobPct")) is None
    areas: List[float] = []
    if not area_null:
        for block in (view, view.get("start"), ref):
            if not isinstance(block, dict):
                continue
            for pk, bk in _PCT_BLOB_KEY.items():
                pct, blob = _num(block.get(pk)), _num(block.get(bk))
                if pct and blob:
                    areas.append(100.0 * blob / pct)
    area = areas[0] if areas else None
    if areas and any(not _float_equal(a, area) for a in areas[1:]):
        diffs.append("%s.stowedRef: blob percentages imply different box areas %s"
                     % (name, sorted(set(round(a, 6) for a in areas))))
    for pk in STOWED_REF_PCT_KEYS:
        got = ref.get(pk)
        blob = _num(ref.get(_PCT_BLOB_KEY[pk])) or 0.0
        if area_null:
            if got is not None:
                diffs.append("%s.stowedRef.%s:%s!=None" % (name, pk, got))
            continue
        if _num(got) is None:
            diffs.append("%s.stowedRef.%s:%s!=<number>" % (name, pk, got))
        elif blob == 0 and _num(got) != 0:
            diffs.append("%s.stowedRef.%s:%s!=0" % (name, pk, got))
        elif area is not None and not _float_equal(got, 100.0 * blob / area):
            diffs.append("%s.stowedRef.%s:%s!=%s" % (name, pk, got, 100.0 * blob / area))
    return diffs


def _recompute_state_case(sidecar: Dict, atlas: Tuple[int, int, int, bytes], tile: int,
                          cols: List[str], rows: List[str]) -> List[str]:
    """A state case's four-row atlas (design D.6): rows 1 (ghost) and 2 (ghost-start)
    against row 0 with the full recomputed key set (the view, then its ``start`` block),
    row 3 (ghost-stowed) against row 0 for exactly the keys ``stowedRef`` carries: the
    counts exactly, the blob percentages against the view's box area. A case whose start route
    was reloaded (``start_reloaded``) has a fifth row, the loaded real part, and its row 2 is
    read against that one. A missing block or key is a difference."""
    width, height, bpp, pixels = atlas
    reloaded = start_reloaded(sidecar)
    want_rows = list(atlas_rows_for(True, reloaded))
    if rows != want_rows:
        return ["atlas rows=%s (expected %s)" % (rows, want_rows)]
    if width != tile * len(cols) or height != tile * len(want_rows):
        return ["atlas size %dx%d != %d cols x %d rows of %d px"
                % (width, height, len(cols), len(want_rows), tile)]
    if bpp != 4:
        return ["atlas is not RGBA (bytes per pixel %d)" % bpp]
    diffs: List[str] = list(state_view_block_problems(sidecar))
    views = [v for v in sidecar.get("views") or [] if isinstance(v, dict)]
    if len(views) != len(cols):
        diffs.append("views=%d atlas cols=%d" % (len(views), len(cols)))
    for view in views:
        name = view.get("view")
        if name not in cols:
            diffs.append("%s: not in the atlas columns %s" % (name, cols))
            continue
        if view.get("width") != tile or view.get("height") != tile:
            diffs.append("%s.size:%sx%s!=%d" % (name, view.get("width"), view.get("height"), tile))
            continue
        c = cols.index(name)
        real_rows = tile_alpha_rows(pixels, width, bpp, c * tile, 0, tile)
        ghost_rows = tile_alpha_rows(pixels, width, bpp, c * tile, tile, tile)
        diffs.extend(compare_view(view, recompute_view(real_rows, ghost_rows, tile)))
        start = view.get("start")
        if isinstance(start, dict):
            start_rows = tile_alpha_rows(pixels, width, bpp, c * tile, 2 * tile, tile)
            real_start = real_rows if not reloaded else tile_alpha_rows(
                pixels, width, bpp, c * tile, want_rows.index(ROW_REAL_START) * tile, tile)
            rec = dict(start)
            rec["view"] = "%s/%s" % (name, ROUTE_START)
            diffs.extend(compare_view(rec, recompute_view(real_start, start_rows, tile)))
        ref = view.get("stowedRef")
        if isinstance(ref, dict):
            stowed_rows = tile_alpha_rows(pixels, width, bpp, c * tile, 3 * tile, tile)
            got = recompute_view(real_rows, stowed_rows, tile)
            for key in STOWED_REF_INT_KEYS:
                if key in ref and ref.get(key) != got[key]:
                    diffs.append("%s/stowedRef.%s:%s!=%s" % (name, key, ref.get(key), got[key]))
            diffs.extend(_stowed_ref_pct_diffs(view, ref))
    return diffs


# ---------------------------------------------------------------------------
# P7: the motion instrument check (Appendix H.3, piece M4).
#
# For EVERY motion case (the motion controls and a slow / late control's normal route too):
# the block shape (every key written, the arrays' lengths agree), the timing block against
# ``motion_timing`` over its own per-frame arrays (exact to RECOMPUTE_FLOAT_TOLERANCE), each
# frame's same-time ghost progress against the scout series at that frame's offset (within
# MOTION_SCOUT_RENDER_TOLERANCE), and ``scout-render-disagree`` anywhere. For every motion
# control and the seeded ceil(2 %) of the motion part cases with a harvested motion atlas:
# each frame's same-time and matched measures from the atlas tiles (``recompute_view``, the
# section 6 shape measures) and each row's picture progress, ``a / (a + b)`` with ``a`` the
# tolerant mismatch (realOnlyTolPx + ghostOnlyTolPx of the pair) of the frame against the
# row's frame 0 and ``b`` against the row's last frame.
# ---------------------------------------------------------------------------

def motion_atlas_matched(case_id: Optional[str]) -> bool:
    """Whether a motion case's atlas carries the matched rows: every case but the two
    real-vs-real controls (copy B's live frames stand in for the ghost, no matched row)."""
    return case_id not in MOTION_REAL_VS_REAL_CONTROL_IDS


def motion_sidecar_incomplete(sidecar: Dict, atlases: Optional[Collection[str]]) -> Optional[str]:
    """Completeness of a captured motion case (not a setup fault): its motion block with
    frames, and (``atlases`` given) its harvested motion atlas. None: complete."""
    block = motion_block(sidecar)
    if block is None:
        return "no-motion-block"
    frames = motion_frames(block)
    if not frames:
        return "no-motion-frames"
    # The window rule (H.3): a case judged on fewer frames, on a real part that never got
    # there, or with no same-time picture at its end has no evidence a verdict could stand on.
    if len(frames) < MOTION_MIN_FRAMES:
        return "motion-frames=%d<%d" % (len(frames), MOTION_MIN_FRAMES)
    if not isinstance(block.get("timing"), dict):
        return "no-motion-timing"
    real_p = [_num(f.get("realProgress")) for f in frames]
    reached = max([p for p in real_p if p is not None], default=None)
    if reached is None or reached < MOTION_REAL_REACHED_PROGRESS:
        return "motion-real-not-reached=%s<%.1f" % (_fmt3(reached), MOTION_REAL_REACHED_PROGRESS)
    if not motion_frame_views(frames[-1], "same"):
        return "motion-last-frame-no-pictures"
    if atlases is not None:
        meta = sidecar.get("motionAtlas")
        name = meta.get("file") if isinstance(meta, dict) else None
        if not name:
            return "no-motion-atlas"
        if name not in atlases:
            return "motion-atlas-missing:%s" % name
    return None


def _missing(at: str, block: Any, keys: Sequence[str]) -> List[str]:
    if not isinstance(block, dict):
        return ["%s: block missing" % at]
    gone = [k for k in keys if k not in block]
    return ["%s: missing key(s) %s" % (at, ",".join(gone))] if gone else []


def motion_block_problems(sidecar: Optional[Dict]) -> List[str]:
    """The shape of a captured motion case's blocks (H.2: every key always written): the
    ``motion`` block and its window, scout, frames, frame views, transforms and timing carry
    every key of their tables; the scout's two arrays, and each transform's ghost array, have
    the scout's length; each transform's real array has one value per frame. A setup fault
    or a sidecar with no motion block has none (completeness names a missing block)."""
    if not isinstance(sidecar, dict):
        return []
    setup = sidecar.get("setup") if isinstance(sidecar.get("setup"), dict) else {}
    block = motion_block(sidecar)
    if block is None or is_setup_fault(setup.get("status")):
        return []
    problems = _missing("motion", block, MOTION_KEYS)
    problems += _missing("motion.window", block.get("window"), MOTION_WINDOW_KEYS)
    scout = block.get("scout")
    problems += _missing("motion.scout", scout, MOTION_SCOUT_KEYS)
    n_scout = None
    if isinstance(scout, dict):
        ss, sp = scout.get("s"), scout.get("progress")
        if not isinstance(ss, list) or not isinstance(sp, list) or len(ss) != len(sp):
            problems.append("motion.scout: s and progress are not two arrays of one length")
        else:
            n_scout = len(ss)
    frames = motion_frames(block)
    if "frames" in block and not isinstance(block["frames"], list):
        problems.append("motion.frames: not an array")
    elif len(frames) != len(_motion_list(block.get("frames"))):
        problems.append("motion.frames: an entry is not an object")
    views0 = motion_view_names(block)
    for i, f in enumerate(frames):
        problems += _missing("motion.frames[%d]" % i, f, MOTION_FRAME_KEYS)
        for key in ("views", "flags"):
            if key in f and not isinstance(f[key], list):
                problems.append("motion.frames[%d].%s: not an array" % (i, key))
        for j, v in enumerate(_motion_list(f.get("views"))):
            problems += _missing("motion.frames[%d].views[%d]" % (i, j), v, MOTION_FRAME_VIEW_KEYS)
            for which in ("same", "matched"):
                m = v.get(which) if isinstance(v, dict) else None
                if m is not None:
                    problems += _missing("motion.frames[%d].views[%d].%s" % (i, j, which), m, START_KEYS)
        names = [str(v.get("view")) for v in _motion_list(f.get("views")) if isinstance(v, dict)]
        if names != views0:
            problems.append("motion.frames[%d]: views %s != frame 0's %s" % (i, names, views0))
    if "transforms" in block and not isinstance(block["transforms"], list):
        problems.append("motion.transforms: not an array")
    for i, t in enumerate(_motion_list(block.get("transforms"))):
        problems += _missing("motion.transforms[%d]" % i, t, MOTION_TRANSFORM_KEYS)
        if not isinstance(t, dict):
            continue
        if not isinstance(t.get("real"), list) or len(t["real"]) != len(frames):
            problems.append("motion.transforms[%d]: real has not one value per frame" % i)
        if n_scout is not None and (not isinstance(t.get("ghost"), list) or len(t["ghost"]) != n_scout):
            problems.append("motion.transforms[%d]: ghost has not one value per scout point" % i)
    timing = block.get("timing")
    problems += _missing("motion.timing", timing, MOTION_TIMING_KEYS)
    if isinstance(timing, dict):
        for side in ("real", "ghost"):
            problems += _missing("motion.timing.%s" % side, timing.get(side), MOTION_CROSSING_KEYS)
    return problems


def motion_case_problems(sidecar: Optional[Dict]) -> List[str]:
    """The checks run on EVERY motion case (no atlas needed): the block shape, the timing
    block against its recompute from the per-frame arrays, each frame's same-time ghost
    progress against the scout at that frame's offset, and ``scout-render-disagree`` on the
    case or any frame (an instrument mismatch, never a ghost finding)."""
    problems = motion_block_problems(sidecar)
    block = motion_block(sidecar)
    if block is None or problems:
        return problems
    setup = sidecar.get("setup") if isinstance(sidecar.get("setup"), dict) else {}
    if is_setup_fault(setup.get("status")):
        return problems
    problems += motion_timing_diffs(block.get("timing"), motion_timing(motion_series(block)))
    scout = block.get("scout") if isinstance(block.get("scout"), dict) else {}
    ss, sp = _motion_nums(scout.get("s")), _motion_nums(scout.get("progress"))
    for i, f in enumerate(motion_frames(block)):
        got = _num(f.get("ghostProgress"))
        want = motion_interpolate(ss, sp, _num(f.get("realS")))
        if (got is None) != (want is None) or (
                got is not None and abs(got - want) > MOTION_SCOUT_RENDER_TOLERANCE):
            problems.append("frame %s: ghostProgress=%s scout=%s" % (f.get("k", i), got, want))
        if FLAG_SCOUT_RENDER_DISAGREE in (_motion_list(f.get("flags"))):
            problems.append("frame %s: %s" % (f.get("k", i), FLAG_SCOUT_RENDER_DISAGREE))
    if FLAG_SCOUT_RENDER_DISAGREE in _motion_list(sidecar.get("flags")):
        problems.append("case flag %s" % FLAG_SCOUT_RENDER_DISAGREE)
    return problems


def motion_tolerant_mismatch(a_rows: Sequence[int], b_rows: Sequence[int], width: int) -> int:
    """Section 6's tolerant mismatch between two tiles: realOnlyTolPx + ghostOnlyTolPx."""
    m = recompute_view(a_rows, b_rows, width)
    return m["realOnlyTolPx"] + m["ghostOnlyTolPx"]


def recompute_motion_case(sidecar: Dict, atlas: Tuple[int, int, int, bytes]) -> List[str]:
    """Recompute one motion case from its decoded motion atlas and return the differences:
    the layout (rows ``motion_atlas_rows`` over the frames' views, cols the frames' ``k`` in
    order, tile size, RGBA), each frame's same-time and matched blocks per view (a null
    matched block must sit over an empty tile), and each row's picture progress
    (``imgProgress[<row>]``; null is accepted only on a matched row whose block is null)."""
    width, height, bpp, pixels = atlas
    block = motion_block(sidecar) or {}
    meta = sidecar.get("motionAtlas") if isinstance(sidecar.get("motionAtlas"), dict) else {}
    tile, rows, cols = meta.get("tile"), list(meta.get("rows") or []), list(meta.get("cols") or [])
    frames = motion_frames(block)
    views = motion_view_names(block)
    want_rows = list(motion_atlas_rows(views, motion_atlas_matched(sidecar.get("caseId"))))
    if not isinstance(tile, int) or isinstance(tile, bool) or tile <= 0 or not frames:
        return ["motion atlas block unusable: tile=%s frames=%d" % (tile, len(frames))]
    if rows != want_rows:
        return ["motion atlas rows=%s (expected %s)" % (rows, want_rows)]
    want_cols = [f.get("k") for f in frames]
    if cols != want_cols:
        return ["motion atlas cols=%s (expected the frames' k %s)" % (cols, want_cols)]
    if width != tile * len(cols) or height != tile * len(rows):
        return ["motion atlas size %dx%d != %d cols x %d rows of %d px"
                % (width, height, len(cols), len(rows), tile)]
    if bpp != 4:
        return ["motion atlas is not RGBA (bytes per pixel %d)" % bpp]
    cache: Dict[Tuple[int, int], List[int]] = {}

    def tile_rows(r: int, c: int) -> List[int]:
        if (r, c) not in cache:
            cache[(r, c)] = tile_alpha_rows(pixels, width, bpp, c * tile, r * tile, tile)
        return cache[(r, c)]

    diffs: List[str] = []
    last = len(frames) - 1
    for c, f in enumerate(frames):
        at = "frame %s" % f.get("k")
        by_view = {str(v.get("view")): v for v in _motion_list(f.get("views")) if isinstance(v, dict)}
        for view in views:
            v = by_view.get(view) or {}
            real = tile_rows(rows.index("%s:%s" % (MOTION_ROW_REAL, view)), c)
            for which, row_word in (("same", MOTION_ROW_GHOST), ("matched", MOTION_ROW_GHOST_MATCHED)):
                row_name = "%s:%s" % (row_word, view)
                if row_name not in rows:
                    if v.get(which) is not None:
                        diffs.append("%s %s.%s: a block with no atlas row" % (at, view, which))
                    continue
                ghost = tile_rows(rows.index(row_name), c)
                rec = v.get(which)
                if rec is None:
                    if which == "same" or any(ghost):
                        diffs.append("%s %s.%s: null block over a drawn tile" % (at, view, which))
                    continue
                if rec.get("width") != tile or rec.get("height") != tile:
                    diffs.append("%s %s.%s.size:%sx%s!=%d" % (at, view, which, rec.get("width"),
                                                              rec.get("height"), tile))
                    continue
                named = dict(rec)
                named["view"] = "%s %s.%s" % (at, view, which)
                diffs.extend(compare_view(named, recompute_view(real, ghost, tile)))
        img = f.get("imgProgress") if isinstance(f.get("imgProgress"), dict) else {}
        for r, row_name in enumerate(rows):
            got = img.get(row_name)
            if got is None:
                matched_null = row_name.startswith(MOTION_ROW_GHOST_MATCHED + ":") and \
                    (by_view.get(row_name.split(":", 1)[1]) or {}).get("matched") is None
                if not matched_null:
                    diffs.append("%s imgProgress[%s]: null" % (at, row_name))
                continue
            a = motion_tolerant_mismatch(tile_rows(r, 0), tile_rows(r, c), tile)
            b = motion_tolerant_mismatch(tile_rows(r, c), tile_rows(r, last), tile)
            want = motion_picture_progress(a, b)
            if not _float_equal(got, want):
                diffs.append("%s imgProgress[%s]:%s!=%s" % (at, row_name, got, want))
    return diffs


def motion_run_problems(manifest: Dict, sidecars: Dict[str, Optional[Dict]]) -> List[str]:
    """Writer cross-checks of a motion run (H.2): a motion run plans ONLY motion cases, a
    run whose settings name no motion plans none (no motion state, no motion block), and a
    row family that is not the sidecar's ``motion.family``."""
    settings = manifest.get("settings") if isinstance(manifest.get("settings"), dict) else {}
    motion_run = is_motion_run(settings)
    problems: List[str] = []
    for entry in manifest.get("cases") or []:
        cid = entry.get("caseId") if isinstance(entry, dict) else None
        if not isinstance(cid, str) or cid in ALL_CONTROL_IDS:
            continue
        side = sidecars.get(cid) if isinstance(sidecars.get(cid), dict) else None
        motion = is_motion_state(entry.get("state")) or is_motion_case(side)
        if motion and not motion_run:
            problems.append("%s is a motion case but settings motion=%s plan no motion"
                            % (cid, _setting(settings, SETTING_MOTION)))
        elif motion_run and not motion:
            problems.append("%s state=%s is not a motion case in a motion=%s run"
                            % (cid, entry.get("state"), _setting(settings, SETTING_MOTION)))
        block = motion_block(side)
        if block is not None and entry.get("family") is not None and entry.get("family") != block.get("family"):
            problems.append("%s row family=%s motion.family=%s" % (cid, entry.get("family"), block.get("family")))
    return problems


def motion_recompute(sidecars: Dict[str, Optional[Dict]], atlases: Collection[str],
                     part_ids: Sequence[str], control_ids: Sequence[str], run_id: str,
                     read_png: Optional["PngReader"],
                     atlas_path: Callable[[str], str]) -> Tuple[List[str], List[str]]:
    """The motion half of the instrument check. Every motion case of the run (part cases,
    controls and the slow / late controls' normal routes) gets ``motion_case_problems``;
    every motion control with a harvested motion atlas, its normal route's, and the seeded
    sample (``select_recompute_sample``, ceil(2 %), at least one) of the motion part cases
    with one get ``recompute_motion_case``. Returns (``<caseId>.motion`` ids recomputed,
    mismatches)."""
    normals = [motion_normal_id(c) for c in control_ids if c in MOTION_CONTROLS_WITH_NORMAL]
    every = [c for c in list(part_ids) + list(control_ids) + normals if is_motion_case(sidecars.get(c))]
    mismatches: List[str] = []
    for cid in every:
        mismatches.extend("%s %s" % (cid, p) for p in motion_case_problems(sidecars.get(cid)))

    def file_of(cid: str) -> Optional[str]:
        side = sidecars.get(cid)
        meta = side.get("motionAtlas") if isinstance(side, dict) else None
        name = meta.get("file") if isinstance(meta, dict) else None
        return name if name in atlases else None

    if read_png is None or not every:
        return [], mismatches
    parts = set(part_ids)
    ids = [c for c in every if c not in parts and file_of(c)]
    ids += select_recompute_sample([c for c in every if c in parts and file_of(c)], run_id)
    for cid in ids:
        try:
            diffs = recompute_motion_case(sidecars[cid], read_png(atlas_path(file_of(cid))))
        except Exception as exc:  # noqa: BLE001 - an unreadable atlas is the finding
            diffs = ["motion atlas unreadable (%s: %s)" % (type(exc).__name__, exc)]
        mismatches.extend("%s %s" % (cid, d) for d in diffs)
    return ["%s%s" % (c, MOTION_RECOMPUTE_ID_SUFFIX) for c in ids], mismatches


def select_recompute_sample(part_case_ids: Sequence[str], run_id: str,
                            fraction: float = RECOMPUTE_SAMPLE_FRACTION) -> List[str]:
    """The seeded sample of part cases the instrument check recomputes:
    ``ceil(fraction * n)`` ids (at least one when any exist), drawn by
    ``random.Random(<run id>)`` from the ids in sorted order, so a run's sample is
    reproducible from its id alone. Returned sorted."""
    ids = sorted(set(part_case_ids))
    if not ids:
        return []
    k = min(len(ids), max(1, int(math.ceil(fraction * len(ids)))))
    return sorted(random.Random(str(run_id)).sample(ids, k))


# ---------------------------------------------------------------------------
# P5: the committed baseline, the accepted-differences list and the regression gate
# (design section 10).
#
# The baseline ``harness/partparity/baseline-<profile>.json`` holds, per sweep label and
# case, the RAW measures of the reading runs that wrote it: for every judged view (a
# state case's two routes as ``event:<view>`` / ``start:<view>``) the band [lo, hi] of
# ``realOnlyBlobPx``, ``ghostOnlyBlobPx``, ``colorBlobPx`` and ``iou`` over those runs,
# leaving out a band that is exactly the identical-sides value (0 px, iou 1). Verdicts
# are never stored: they are recomputed from the sidecars, so a threshold re-pin needs
# no new baseline. ``harness/partparity/accepted.toml`` lists the known differences
# (case / view / measure, reason, todo id), each a ruling or an open todo.
#
# Armed (``gating = true``), a sweep reds PARSEK-FAIL(part-parity) on any of:
#   * drift: a measure moved past its tolerance on the WORSE side of its band (more blob
#     pixels, a lower IoU), unless an accepted entry marked ``noisy`` covers it;
#   * an unaccepted fail: a failing case with a fail-level reason no accepted entry
#     covers, where the reason is qualitative (a missing / extra rendered mesh, a skin
#     mismatch, a state flag that raises to fail) or the case has no baseline (a new
#     case). A numeric fail reason of a baselined case is judged by the drift rule: a
#     measure inside its band's tolerance that crosses the fail line is the noise of a
#     case that sits near the line in every run, not a regression;
#   * a case the baseline holds that the sweep no longer plans (``gone``), and a gated
#     sweep with no baseline section at all (``no-baseline``).
#   * a qualitative difference whatever the case's verdict, unless an entry names its group:
#     a renderer one side draws and the other hides (``renderedDiffers``; a ghost mesh that
#     exists but is disabled is in no missing / extra list), a ghost that was not built
#     (``ghost-not-built*``), a state the ghost does not model or the recorder did not
#     record (``state-not-*``), a case the capture recorded ``crashed`` (the ghost builder
#     runs inside that guard).
# An FX case's numeric measures carry bands too (``fx`` of its entry: the raw compare values of
# every measure some run read at FX_BAND_MIN of its fail line or more, capped or not). A fail
# that stands on a baselined case is judged by its band as a body measure is
# (``fx_drift_limit``): inside, it is a note; past it, the case reds. Presence, smoke and a
# missing or extra FX asset have no band: each reds unless an entry names it. A waiver (a noisy
# entry, the split-half cap) holds up to FX_FAR times the limit.
# A baselined case the sweep could NOT measure any more (another setup fault, a view or a
# route missing, a null measure or structure, an FX entry ``skipped`` for weak cores or
# ``empty`` on both sides, an FX check that did not run, an FX value that is null, a missing or
# extra effect held at ``warn``, ``fx_unmeasured``, a capped FX fail far past its band) is
# ``unmeasured``:
# the armed row is INVALID(parity-incomplete), because silence is neither a pass nor a ghost
# defect. A fault or an FX check the baseline itself recorded for that case is a note (an
# empty layer, what most cases' smoke is, not even that). Moves to the BETTER side, new
# cases that pass, near-line fails and accepted entries that matched nothing are notes:
# the fix that removes a difference removes its accepted entry and re-pins the baseline
# in the same commit (``harness/tools/part_parity_baseline.py``).
# ---------------------------------------------------------------------------

BASELINE_DIR_NAME = "partparity"
BASELINE_SCHEMA = "parsek-part-parity-baseline/1"
ACCEPTED_FILE = "accepted.toml"
ACCEPTED_SCHEMA = 1
ACCEPTED_TABLE = "accepted"


def baseline_file_name(profile: str) -> str:
    """``baseline-<profile>.json``: one file per install profile, one section per label."""
    return "baseline-%s.json" % profile


BASELINE_MEASURES: Tuple[str, ...] = ("realOnlyBlobPx", "ghostOnlyBlobPx", "colorBlobPx", "iou")
# The value identical sides read; a band equal to it on both ends is not stored.
MEASURE_IDENTITY: Dict[str, float] = {"realOnlyBlobPx": 0, "ghostOnlyBlobPx": 0,
                                      "colorBlobPx": 0, "iou": 1.0}
GROUP_SHAPE = "shape-blob"
GROUP_COLOR = "color-blob"
GROUP_IOU = "iou"
GROUP_STRUCTURE = "structure"
GROUP_SKIN = "skin"
# renderedDiffers: the real side draws a renderer the ghost hides / the reverse.
GROUP_HIDDEN = "hidden"
GROUP_DRAWN = "drawn"
GROUP_FLAG_PREFIX = "flag:"
# An FX measure over its fail line (``fx:<measure>`` of FX_MEASURES) or a rendered FX asset
# only one side has (``fx:structure``). Never covered by ``*``.
GROUP_FX_PREFIX = "fx:"
GROUP_FX_STRUCTURE = GROUP_FX_PREFIX + "structure"
GROUP_ANY = "*"
MEASURE_GROUP: Dict[str, str] = {"realOnlyBlobPx": GROUP_SHAPE, "ghostOnlyBlobPx": GROUP_SHAPE,
                                 "colorBlobPx": GROUP_COLOR, "iou": GROUP_IOU}
ACCEPT_GROUPS: Tuple[str, ...] = (GROUP_SHAPE, GROUP_COLOR, GROUP_IOU, GROUP_STRUCTURE,
                                  GROUP_SKIN, GROUP_HIDDEN, GROUP_DRAWN, GROUP_ANY)
# What ``measure = "*"`` covers. Never structure, skin or flag:*, and never the gate's own
# unexplained-fail group: those need an entry that names them.
PICTURE_GROUPS: Tuple[str, ...] = (GROUP_SHAPE, GROUP_COLOR, GROUP_IOU)
VIEW_ANY = "*"
IOU_DIGITS = 4
# TestCommandPartParitySweep.KnownViews (an accepted entry names one of them).
KNOWN_VIEWS: Tuple[str, ...] = ("side-a", "side-b", "top", "bottom", "side-c", "side-d", "hero")
# What an accepted entry may name as its view (a route aside).
ACCEPT_VIEWS: Tuple[str, ...] = KNOWN_VIEWS + (PLATE_VIEW,) + FX_VIEWS

# Drift tolerances (a measure is worse when it leaves its band by more than these). A
# blob's limit is hi + max(abs, rel * hi); an IoU's is lo - abs. Pinned from the measured
# run-to-run spread of matching reading runs on one build (design Appendix F): edge
# shading and seam-line pixels move a stable case's blobs by tens of pixels, and a
# blob that already reads hundreds of pixels moves by a fraction of itself.
DRIFT_SHAPE_ABS_PX = 48
DRIFT_COLOR_ABS_PX = 192
DRIFT_BLOB_REL = 0.5
DRIFT_IOU_ABS = 0.01
# FX measures, in fail lines (``fx_severity``): a standing fail of a baselined case reds past
# max(1, hi + max(abs, rel * hi)) of its band's far end, the body blobs' rule. A measure every
# run kept under FX_BAND_MIN reds at the fail line itself, so its band is not stored.
DRIFT_FX_ABS = 0.5
DRIFT_FX_REL = 0.5
FX_BAND_MIN = 0.5
FX_BAND_KEYS: Tuple[str, ...] = tuple(dict.fromkeys(FX_SIDE_VIEW_KEYS + FX_AXIS_VIEW_KEYS))
FX_BAND_DIGITS = 4
# A waiver stretches that limit, it does not lift it: a noisy entry's fail still reds past
# FX_FAR of the limit, and a fail the split-half rule caps is ``unmeasured`` past it (a plume
# half as long is 2 fail lines off and unsettles itself; the worst capped reading of the clean
# runs is 1.66, the Spark's).
FX_FAR = 1.75
# Motion (H.3): the judged timing measures of a motion case, banded like the FX measures in
# fail lines (``motion_severity``): a standing fail of a baselined case reds past
# max(1, hi + max(abs, rel * hi)) of its band's far end on its side, a noisy entry's at
# MOTION_FAR times that; a measure every run kept under MOTION_BAND_MIN of its line is not
# banded (it reds at the line). Passing and warn readings never red: the motion lanes'
# frame timing moves a measure by a tenth of a line run to run (H.3).
GROUP_MOTION_PREFIX = "motion:"
MOTION_GATE_MEASURES: Tuple[str, ...] = ("lagS", "durationRatio", "curveShapeDev", "angleMaxDevDeg")
GROUP_MOTION_UNMEASURED = GROUP_MOTION_PREFIX + "unmeasured"
GROUP_MOTION_LAST_FRAME = GROUP_MOTION_PREFIX + "last-frame"
GROUP_MOTION_FLAG_PREFIX = GROUP_MOTION_PREFIX + "flag:"
GROUP_MOTION_ANY = GROUP_MOTION_PREFIX + "*"
MOTION_ACCEPT_GROUPS: Tuple[str, ...] = tuple(GROUP_MOTION_PREFIX + m for m in MOTION_GATE_MEASURES) + (
    GROUP_MOTION_UNMEASURED, GROUP_MOTION_LAST_FRAME, GROUP_MOTION_FLAG_PREFIX + "motion-not-modelled",
    GROUP_MOTION_FLAG_PREFIX + "motion-snap", GROUP_MOTION_ANY)
DRIFT_MOTION_ABS = 0.5
DRIFT_MOTION_REL = 0.5
MOTION_BAND_MIN = 0.5
MOTION_BAND_DIGITS = 4
MOTION_FAR = 1.75
# A noisy entry waives the drift rule, not a picture that is gone: an IoU under this
# fraction of its band's low end reds on a noisy case too (a blank ghost reads IoU 0).
NOISY_IOU_FLOOR = 0.5

GATE_DRIFT = "drift"
GATE_UNACCEPTED_FAIL = "unaccepted-fail"
GATE_GONE = "gone"
GATE_NO_BASELINE = "no-baseline"
GATE_RED_KINDS: Tuple[str, ...] = (GATE_DRIFT, GATE_UNACCEPTED_FAIL, GATE_GONE, GATE_NO_BASELINE)
NOTE_IMPROVED = "improved"
NOTE_NEW_CASE = "new-case"
NOTE_NEAR_LINE_FAIL = "near-line-fail"
NOTE_ACCEPTED_FAIL = "accepted-fail"
NOTE_STALE_ACCEPTED = "stale-accepted"
NOTE_SETUP_FAULT = "setup-fault"
NOTE_REFERENCE = "reference"
# An FX entry or check the baseline runs could not judge either (``fx_unmeasured``).
NOTE_FX_UNMEASURED = "fx-unmeasured"
# A baselined case the sweep could not measure (INVALID, not a red).
GATE_UNMEASURED = "unmeasured"

_CASE_ID_RE = re.compile(r"^[a-z0-9._-]{1,128}$")
_TODO_ID_RE = re.compile(r"^[A-Z0-9][A-Z0-9-]*[A-Z0-9]$")
ACCEPTED_KEYS: Tuple[str, ...] = ("case", "profile", "view", "measure", "noisy", "kind", "reason", "todo")
# What an accepted difference IS, read by the page states (``page_state``) and nothing else:
# ``ruled``, the owner ruled on it by name (the todo says so); ``accepted``, a known cause that
# is not the ghost's (an instrument limit, another mod's effect, a stock artifact); ``defect``, a
# real ghost difference not fixed yet. An entry without one reads as a defect does.
KIND_RULED = "ruled"
KIND_ACCEPTED = "accepted"
KIND_DEFECT = "defect"
ACCEPTED_KINDS: Tuple[str, ...] = (KIND_RULED, KIND_ACCEPTED, KIND_DEFECT)
ACCEPTED_REQUIRED: Tuple[str, ...] = ("case", "view", "measure", "reason", "todo")
_PLACEHOLDER_RE = re.compile(r"^\s*(todo|tbd|fixme|xxx|\?+)?\s*$", re.IGNORECASE)


def view_key(view: str, route: Optional[str]) -> str:
    """A judged view's key: the bare view of a stowed case, ``<route>:<view>`` of a state case."""
    return view if route is None else "%s:%s" % (route, view)


def case_measures(sidecar: Dict) -> Dict[str, Dict[str, float]]:
    """The raw measures of one case by view key (``case_measures`` is what the baseline
    stores and the gate compares): every BASELINE_MEASURES value that is a number. A
    stowed case keys its views bare; a state case keys its event route ``event:<view>``
    (the view block itself) and its start route ``start:<view>`` (each view's ``start``
    block). The ``stowedRef`` block is not judged, so it is not baselined. A motion case has
    none: its pictures are the motion frames', judged through its timing
    (``motion_case_measures``)."""
    out: Dict[str, Dict[str, float]] = {}
    if is_motion_case(sidecar):
        return out
    state_case = is_state_case(sidecar.get("state"))
    for v in sidecar.get("views") or []:
        if not isinstance(v, dict) or not isinstance(v.get("view"), str):
            continue
        blocks = ((ROUTE_EVENT, v), (ROUTE_START, v.get("start"))) if state_case else ((None, v),)
        for route, block in blocks:
            if not isinstance(block, dict):
                continue
            rec = {}
            for m in BASELINE_MEASURES:
                x = _num(block.get(m))
                if x is not None:
                    rec[m] = x if m == "iou" else int(x)
            out[view_key(v["view"], route)] = rec
    return out


def _band_value(measure: str, lo: float, hi: float) -> List[float]:
    if measure == "iou":
        return [math.floor(lo * 10 ** IOU_DIGITS) / 10 ** IOU_DIGITS,
                math.ceil(hi * 10 ** IOU_DIGITS) / 10 ** IOU_DIGITS]
    return [int(lo), int(hi)]


def fx_entry_label(key: FxEntryKey) -> str:
    return "%s:%s:%s" % key


def fx_case_measures(sidecar: Dict) -> Dict[str, Dict[str, Tuple[float, float]]]:
    """The judged FX entries of one plume or rcs case by ``<route>:<view>:<layer>``: compare
    key -> (value, distance in fail lines). Left out, as in ``fx_entry_findings``: an entry
    presence decides, one with two weak cores, and what an rcs case only reports."""
    fx = fx_block(sidecar)
    if fx is None or fx.get("family") not in FX_STOCHASTIC_FAMILIES:
        return {}
    skip = {m + "Ratio" for m in FX_RCS_REPORT_ONLY_MEASURES} \
        if fx.get("family") == FX_FAMILY_RCS else set()
    out: Dict[str, Dict[str, Tuple[float, float]]] = {}
    for e in fx_annotate_entries(sidecar, fx_entries(sidecar)):
        sides = [e.get(s) if isinstance(e.get(s), dict) else {} for s in ("real", "ghost")]
        cores = tuple(_fx_count(s, "corePx") for s in sides)
        if str(e.get("route")) not in FX_JUDGED_ROUTES or fx_both_cores_weak(*cores) \
                or fx_presence_reason(e.get("layer"), *cores) is not None:
            continue
        compare = e.get("compare") if isinstance(e.get("compare"), dict) else {}
        length = _num(sides[0].get("lengthPx")) or 0.0
        rec: Dict[str, Tuple[float, float]] = {}
        for k in FX_BAND_KEYS:
            x = _num(compare.get(k))
            if x is not None and k not in skip:
                rec[k] = (x, fx_severity(k, x, length, _num(e.get(FX_ENTRY_PLUME_DIAMETERS)))[1])
        out[fx_entry_label(fx_entry_key(e))] = rec
    return out


def fx_baseline_bands(sidecars: Sequence[Dict]) -> Dict[str, Dict[str, List[float]]]:
    """The FX bands of one case over its runs: entry label -> compare key -> [lo, hi] of the
    raw values, whatever the split-half rule made of them, for each measure some run read at
    FX_BAND_MIN of its fail line or more."""
    values: Dict[Tuple[str, str], List[float]] = {}
    kept = set()
    for s in sidecars:
        for label, rec in fx_case_measures(s).items():
            for k, (x, severity) in rec.items():
                values.setdefault((label, k), []).append(x)
                if severity >= FX_BAND_MIN:
                    kept.add((label, k))
    out: Dict[str, Dict[str, List[float]]] = {}
    scale = 10 ** FX_BAND_DIGITS
    for label, k in sorted(kept):
        xs = values[(label, k)]
        out.setdefault(label, {})[k] = [math.floor(min(xs) * scale) / scale,
                                        math.ceil(max(xs) * scale) / scale]
    return out


def fx_drift_limit(band: Optional[Sequence[float]], key: str, side: str,
                   real_length: float, plume_diameters: Optional[float] = None) -> float:
    """The distance, in fail lines, past which a standing fail on ``side`` reds: the band's far
    end on that side plus its tolerance, never under the fail line itself."""
    hi = 0.0
    for x in band or ():
        band_side, severity = fx_severity(key, float(x), real_length, plume_diameters)
        if band_side == side:
            hi = max(hi, severity)
    return max(1.0, hi + max(DRIFT_FX_ABS, DRIFT_FX_REL * hi))


def baseline_case_entry(sidecars: Sequence[Dict]) -> Dict[str, Any]:
    """One case's baseline entry from its sidecars in the reading runs (one per run):
    ``setup`` the sorted set of setup statuses seen, ``views`` the measure bands over the
    runs whose setup is not a fault (a band equal to the identity on both ends is left
    out; a missing view or measure means the identity)."""
    statuses = sorted({str((s.get("setup") or {}).get("status")) for s in sidecars
                       if isinstance(s, dict)})
    bands: Dict[str, Dict[str, List[float]]] = {}
    for s in sidecars:
        if not isinstance(s, dict) or is_setup_fault((s.get("setup") or {}).get("status")):
            continue
        for vk, rec in case_measures(s).items():
            for m, x in rec.items():
                b = bands.setdefault(vk, {}).setdefault(m, [x, x])
                b[0], b[1] = min(b[0], x), max(b[1], x)
    views: Dict[str, Dict[str, List[float]]] = {}
    for vk in sorted(bands):
        kept = {}
        for m in BASELINE_MEASURES:
            if m not in bands[vk]:
                continue
            lo, hi = bands[vk][m]
            if lo == MEASURE_IDENTITY[m] and hi == MEASURE_IDENTITY[m]:
                continue
            kept[m] = _band_value(m, lo, hi)
        if kept:
            views[vk] = kept
    measured = any(isinstance(s, dict) and not is_setup_fault((s.get("setup") or {}).get("status"))
                   for s in sidecars)
    entry = {"setup": statuses, "measured": measured, "views": views}
    fx_bands = fx_baseline_bands([s for s in sidecars if isinstance(s, dict)
                                  and not is_setup_fault((s.get("setup") or {}).get("status"))])
    if fx_bands:
        # Written only when a run read a measure near its line.
        entry["fx"] = fx_bands
    motion_bands = motion_baseline_bands([s for s in sidecars if isinstance(s, dict)
                                          and not is_setup_fault((s.get("setup") or {}).get("status"))])
    if motion_bands:
        # Written only when a run read a timing measure near its line.
        entry["motion"] = motion_bands
    if any(isinstance(s, dict) and judge_case(s).verdict == VERDICT_REFERENCE for s in sidecars):
        # Waterfall reference case: never gated (E.6). Written only when true.
        entry["reference"] = True
    fx_lost = sorted({t for s in sidecars if isinstance(s, dict)
                      for t in fx_unmeasured(judge_case(s))})
    if fx_lost:
        # What the runs could not judge of the case's FX. Written only when any.
        entry["fxUnmeasured"] = fx_lost
    return entry


def build_baseline_section(runs: Sequence[Tuple[str, Dict, Dict[str, Optional[Dict]]]],
                           written_utc: Optional[str] = None) -> Dict[str, Any]:
    """A label's baseline section from its reading runs, each ``(run id, manifest,
    sidecars by case id)``. Cases are the union of the runs' planned part cases (controls
    are instrument cases, judged by their recorded outcomes, never baselined)."""
    per_case: Dict[str, List[Dict]] = {}
    hashes: List[str] = []
    views: List[str] = []
    for _run_id, manifest, sidecars in runs:
        views += [str(v) for v in manifest.get("views") or [] if str(v) not in views]
        h = manifest.get("dllHash")
        if isinstance(h, str) and h not in hashes:
            hashes.append(h)
        for entry in manifest.get("cases") or []:
            cid = entry.get("caseId") if isinstance(entry, dict) else None
            if not isinstance(cid, str) or cid in ALL_CONTROL_IDS:
                continue
            per_case.setdefault(cid, [])
            s = sidecars.get(cid)
            if isinstance(s, dict):
                per_case[cid].append(s)
    return {"runs": [r[0] for r in runs], "dllHashes": hashes, "writtenUtc": written_utc, "views": views,
            "tolerances": drift_tolerances(),
            "cases": {cid: baseline_case_entry(per_case[cid]) for cid in sorted(per_case)}}


def drift_tolerances() -> Dict[str, Any]:
    return {"shapeAbsPx": DRIFT_SHAPE_ABS_PX, "colorAbsPx": DRIFT_COLOR_ABS_PX,
            "blobRel": DRIFT_BLOB_REL, "iouAbs": DRIFT_IOU_ABS,
            "fxAbs": DRIFT_FX_ABS, "fxRel": DRIFT_FX_REL,
            "motionAbs": DRIFT_MOTION_ABS, "motionRel": DRIFT_MOTION_REL}


def validate_baseline(doc: Any, profile: Optional[str] = None) -> List[str]:
    """Shape problems of a parsed baseline file (empty: usable)."""
    if not isinstance(doc, dict):
        return ["baseline is not a JSON object"]
    errors = []
    if doc.get("schema") != BASELINE_SCHEMA:
        errors.append("baseline schema=%s (expected %s)" % (doc.get("schema"), BASELINE_SCHEMA))
    if profile is not None and doc.get("profile") != profile:
        errors.append("baseline profile=%s (expected %s)" % (doc.get("profile"), profile))
    labels = doc.get("labels")
    if not isinstance(labels, dict):
        return errors + ["baseline has no labels object"]
    for label, section in sorted(labels.items()):
        if not isinstance(section, dict) or not isinstance(section.get("cases"), dict):
            errors.append("baseline label %s has no cases object" % label)
            continue
        for cid, entry in section["cases"].items():
            if not isinstance(entry, dict) or not isinstance(entry.get("views"), dict):
                errors.append("baseline %s/%s has no views object" % (label, cid))
                continue
            if not isinstance(entry.get("measured"), bool) or not isinstance(entry.get("setup"), list):
                errors.append("baseline %s/%s has no measured / setup" % (label, cid))
            lost = entry.get("fxUnmeasured", [])
            if not isinstance(lost, list) or not all(isinstance(t, str) for t in lost):
                errors.append("baseline %s/%s fxUnmeasured is not a list of strings" % (label, cid))
            for vk, rec in entry["views"].items():
                for m, band in (rec or {}).items():
                    if m not in BASELINE_MEASURES or not (
                            isinstance(band, list) and len(band) == 2
                            and all(_num(x) is not None for x in band) and band[0] <= band[1]):
                        errors.append("baseline %s/%s %s.%s is not a [lo, hi] band"
                                      % (label, cid, vk, m))
            motion = entry.get("motion", {})
            if not isinstance(motion, dict):
                errors.append("baseline %s/%s motion is not an object" % (label, cid))
                motion = {}
            for k, band in motion.items():
                if k not in MOTION_GATE_MEASURES or not (
                        isinstance(band, list) and len(band) == 2
                        and all(_num(x) is not None for x in band) and band[0] <= band[1]):
                    errors.append("baseline %s/%s motion.%s is not a [lo, hi] band" % (label, cid, k))
            bands = entry.get("fx", {})
            if not isinstance(bands, dict) or not all(isinstance(r, dict) for r in bands.values()):
                errors.append("baseline %s/%s fx is not an object of entries" % (label, cid))
                continue
            for at, rec in bands.items():
                for k, band in rec.items():
                    if k not in FX_BAND_KEYS or not (
                            isinstance(band, list) and len(band) == 2
                            and all(_num(x) is not None for x in band) and band[0] <= band[1]):
                        errors.append("baseline %s/%s fx %s.%s is not a [lo, hi] band"
                                      % (label, cid, at, k))
    return errors


@dataclass(frozen=True)
class AcceptedEntry:
    """One known difference: ``case`` (exact case id), ``view`` (``*``, a view, or a
    route-qualified ``event:<view>`` / ``start:<view>``), ``measure`` (a group of
    ACCEPT_GROUPS, or ``flag:<flag>`` with an optional trailing ``*`` for a prefix; ``*`` is
    every PICTURE measure and nothing else),
    ``reason`` and ``todo`` (the ruling or open todo that owns it), ``profile`` (None:
    every profile), ``kind`` (ACCEPTED_KINDS or None, for the page alone) and ``noisy`` (the measure moves run to run, so the drift rule is
    waived for it too; otherwise only its fail verdict is waived and drift still gates)."""
    case: str
    view: str
    measure: str
    reason: str
    todo: str
    profile: Optional[str] = None
    noisy: bool = False
    kind: Optional[str] = None

    def covers(self, case_id: str, profile: Optional[str], vk: Optional[str], group: str) -> bool:
        if self.case != case_id:
            return False
        if self.profile is not None and profile is not None and self.profile != profile:
            return False
        if self.view != VIEW_ANY:
            if vk is None:
                return False
            if self.view != vk and not (":" not in self.view and vk.split(":")[-1] == self.view):
                return False
        if self.measure == GROUP_ANY:
            # Pictures only: a wildcard that also waived a missing mesh, a skin mismatch or a
            # state flag would let a hidden renderer through on every noisy case.
            return group in PICTURE_GROUPS
        if self.measure.endswith("*") and self.measure.startswith(GROUP_FLAG_PREFIX):
            return group.startswith(self.measure[:-1])
        if self.measure == GROUP_MOTION_ANY:
            return group.startswith(GROUP_MOTION_PREFIX)
        return self.measure == group

    def label(self) -> str:
        return "%s %s %s (%s)" % (self.case, self.view, self.measure, self.todo)


def parse_accepted(doc: Any) -> Tuple[List[AcceptedEntry], List[str]]:
    """``accepted.toml`` (already parsed) -> (entries, errors). Every entry needs a case
    id, a view, a measure, a reason and a todo id; a placeholder reason or todo is refused
    (a difference is never accepted silently), as is an exact duplicate."""
    if doc is None:
        return [], []
    if not isinstance(doc, dict):
        return [], ["accepted list is not a table"]
    errors: List[str] = []
    for key in sorted(doc):
        if key not in ("schema", ACCEPTED_TABLE):
            errors.append("accepted list: unknown top-level key %s" % key)
    if doc.get("schema") != ACCEPTED_SCHEMA:
        errors.append("accepted list: schema=%s (expected %d)" % (doc.get("schema"), ACCEPTED_SCHEMA))
    rows = doc.get(ACCEPTED_TABLE, [])
    if not isinstance(rows, list):
        return [], errors + ["accepted list: [[accepted]] must be an array of tables"]
    entries: List[AcceptedEntry] = []
    seen = set()
    for i, row in enumerate(rows):
        where = "accepted[%d]" % i
        if not isinstance(row, dict):
            errors.append("%s is not a table" % where)
            continue
        bad = [k for k in sorted(row) if k not in ACCEPTED_KEYS]
        if bad:
            errors.append("%s: unknown key(s) %s" % (where, ", ".join(bad)))
        missing = [k for k in ACCEPTED_REQUIRED if not isinstance(row.get(k), str) or not row.get(k)]
        if missing:
            errors.append("%s: missing or empty %s" % (where, ", ".join(missing)))
            continue
        case, view, measure = row["case"], row["view"], row["measure"]
        if not _CASE_ID_RE.match(case):
            errors.append("%s: case %r is not a case id" % (where, case))
        if view != VIEW_ANY:
            route, _, bare = view.rpartition(":")
            if bare not in ACCEPT_VIEWS or route not in ("", ROUTE_EVENT, ROUTE_START):
                errors.append("%s: view %r is not *, a view or <event|start>:<view>" % (where, view))
        fx_groups = [GROUP_FX_STRUCTURE] + [GROUP_FX_PREFIX + m for m in FX_MEASURES]
        if measure not in ACCEPT_GROUPS and measure not in fx_groups and measure not in MOTION_ACCEPT_GROUPS \
                and not (measure.startswith(GROUP_FLAG_PREFIX) and len(measure) > len(GROUP_FLAG_PREFIX)):
            errors.append("%s: measure %r is not one of %s, fx:<measure>, motion:<measure> or flag:<flag>"
                          % (where, measure, ", ".join(ACCEPT_GROUPS)))
        elif measure in MOTION_ACCEPT_GROUPS and view != VIEW_ANY:
            errors.append("%s: a motion measure is judged over the whole case: view must be *" % where)
        if _PLACEHOLDER_RE.match(row["reason"]):
            errors.append("%s: reason is a placeholder" % where)
        if not _TODO_ID_RE.match(row["todo"]) or _PLACEHOLDER_RE.match(row["todo"]):
            errors.append("%s: todo %r is not a todo id" % (where, row["todo"]))
        profile = row.get("profile")
        if profile is not None and (not isinstance(profile, str) or not profile):
            errors.append("%s: profile must be a non-empty string" % where)
            profile = None
        noisy = row.get("noisy", False)
        if not isinstance(noisy, bool):
            errors.append("%s: noisy must be a bool" % where)
            noisy = False
        kind = row.get("kind")
        if kind is not None and kind not in ACCEPTED_KINDS:
            errors.append("%s: kind %r is not one of %s" % (where, kind, ", ".join(ACCEPTED_KINDS)))
            kind = None
        if kind == KIND_RULED and "owner ruling" not in row["reason"]:
            errors.append("%s: kind ruled needs the owner ruling in its reason" % where)
            kind = None
        entry = AcceptedEntry(case, view, measure, row["reason"], row["todo"], profile, noisy, kind)
        key = (case, view, measure, profile)
        if key in seen:
            errors.append("%s: duplicate of an earlier entry (%s)" % (where, entry.label()))
        seen.add(key)
        entries.append(entry)
    return entries, errors


# Reasons of judge_case, classified for the gate.
_ROUTE_PREFIX_RE = re.compile(r"^(event|start):(.*)$")
_NUMERIC_REASON_RE = re.compile(r"^(shape-blob-px|shape-blob-pct|color-blob-px):([^=]+)=(-?[0-9.]+)$")
_STRUCTURE_REASON_RE = re.compile(r"^(missing-rendered|extra-rendered):")
_CAP_REASONS: Tuple[str, ...] = (REASON_CONTEXT_POSE, REASON_CANOPY_AIRFLOW,
                                 REASON_SUN_TRACKER_RESIDUAL, REASON_SPIN_PHASE)
_FX_REASON_RE = re.compile(r"^((event|start):)?fx-[a-z]+(-[a-z]+)?:|^(missing|extra)-fx:")


@dataclass(frozen=True)
class FailReason:
    """A reason that holds a case at ``fail``: ``group`` an ACCEPT_GROUPS member or
    ``flag:<flag>``; ``view`` the view key (None for a case-level reason); ``numeric``
    when it is a measure over its fail line (the drift rule judges it on a baselined case);
    ``fx`` (a numeric FX reason) its entry label and its finding."""
    reason: str
    group: str
    view: Optional[str]
    numeric: bool
    fx: Optional[Tuple[str, FxFinding]] = None
    # A numeric motion reason: its measure and value (``motion_drift_text``).
    motion: Optional[Tuple[str, float]] = None


def _split_route(reason: str) -> Tuple[Optional[str], str]:
    m = _ROUTE_PREFIX_RE.match(reason)
    return (m.group(1), m.group(2)) if m else (None, reason)


def _numeric_over_fail_line(kind: str, value: float) -> bool:
    if kind == "shape-blob-px":
        return value > SHAPE_BLOB_FAIL_PX
    if kind == "shape-blob-pct":
        # The reason prints three decimals, so a fail just over the line reads as the line.
        return value >= SHAPE_BLOB_FAIL_PCT
    return value > COLOR_BLOB_FAIL_PX


def fx_fail_reasons(verdict: CaseVerdict) -> List[FailReason]:
    """The fail-level FX findings of a case, read from its FX judgement (its reason text
    mixes warn-level findings in): one per entry and measure over its fail line (``numeric``,
    judged by its band on a baselined case, when it has a compare value), one per rendered FX
    asset one side lacks. Presence, smoke and the assets red unless an entry names them. An FX half that failed with no finding to show, or FX reasons with no
    judgement to read, yields one unexplained reason: a body fail never hides it."""
    fx = verdict.fx
    if fx is None:
        texts = [r for r in verdict.reasons if _FX_REASON_RE.match(r)]
        return [FailReason("unexplained-fx:%s" % ",".join(texts[:3]), GROUP_ANY, None, False)] \
            if texts else []
    if fx.verdict != VERDICT_FAIL:
        return []
    out: List[FailReason] = []
    for j in fx.entries:
        if j.reference or j.unjudged:
            continue
        for f in j.findings:
            if f.level == VERDICT_FAIL:
                at = (fx_entry_label((j.route, j.view, j.layer)), f) if f.key else None
                out.append(FailReason(fx_reason(j.route, j.view, j.layer, f.reason),
                                      GROUP_FX_PREFIX + f.measure, view_key(j.view, j.route),
                                      at is not None, at))
    for side in ("missing", "extra"):
        out.extend(FailReason("%s-fx:%s" % (side, k), GROUP_FX_STRUCTURE, None, False)
                   for k in fx.structure.get(side) or [])
    if not out:
        out.append(FailReason("unexplained-fx:%s" % ",".join(fx.reasons[:3]), GROUP_ANY, None, False))
    return out


def fail_reasons(verdict: CaseVerdict) -> List[FailReason]:
    """The reasons that hold a ``fail`` case at fail (empty for any other verdict): a
    numeric view reason over its fail line on a route no cap lowered (the context-pose
    and canopy caps lower a whole route to warn, the noise rules to pass), a missing / extra
    rendered mesh, a skin
    mismatch, a state flag that raises to fail, and every fail-level FX finding beside
    them. A fail none of these explains yields one ``unexplained`` reason, so the gate
    fails closed."""
    if verdict.verdict != VERDICT_FAIL:
        return []
    capped = set()
    for r in verdict.reasons:
        route, rest = _split_route(r)
        if rest in _CAP_REASONS:
            capped.add(route)
    out: List[FailReason] = []
    for r in verdict.reasons:
        route, rest = _split_route(r)
        m = _NUMERIC_REASON_RE.match(rest)
        if m:
            if route in capped or not _numeric_over_fail_line(m.group(1), float(m.group(3))):
                continue
            group = GROUP_COLOR if m.group(1) == "color-blob-px" else GROUP_SHAPE
            out.append(FailReason(r, group, view_key(m.group(2), route), True))
        elif _STRUCTURE_REASON_RE.match(rest):
            out.append(FailReason(r, GROUP_STRUCTURE, None, False))
        elif rest.startswith(SKIN_FLAG_MISMATCH + ":"):
            out.append(FailReason(r, GROUP_SKIN, None, False))
        elif rest.startswith("flag:") and state_flag_floor(rest[len("flag:"):]) == VERDICT_FAIL:
            out.append(FailReason(r, GROUP_FLAG_PREFIX + rest[len("flag:"):], None, False))
    out.extend(fx_fail_reasons(verdict))
    out.extend(p9_fail_reasons(verdict))
    out.extend(motion_fail_reasons(verdict))
    if not out:
        out.append(FailReason("unexplained-fail:%s" % ",".join(verdict.reasons[:3]),
                              GROUP_ANY, None, False))
    return out


def motion_severity(measure: str, value: Optional[float], measures: Dict[str, Any]) -> Optional[Tuple[str, float]]:
    """A judged motion measure's (side, distance in fail lines): 1.0 at its H.3 fail line,
    0 at the ideal. The lag is read against the case's own line (``lagLineS``, from this run's
    real duration) and the servo angle against ``angleLineDeg``; the side is the lag's sign
    and the duration ratio's side of 1 (``late`` / ``early``, ``slow`` / ``fast``), one side
    for the others. None when the value or its line is not a number, and for a duration ratio the
    frames could not tell (:func:`motion_ratio_resolved`)."""
    if value is None or value != value or value in (float("inf"), float("-inf")):
        return None
    if measure == "lagS":
        line = _num(measures.get("lagLineS"))
        if line is None or not line > 0:
            return None
        return ("late" if value >= 0 else "early"), abs(value) / line
    if measure == "durationRatio":
        if not measures.get("durationResolved", True):
            return None
        if value >= 1.0:
            return "slow", (value - 1.0) / (MOTION_DURATION_RATIO_FAIL_MAX - 1.0)
        return "fast", (1.0 - value) / (1.0 - MOTION_DURATION_RATIO_FAIL_MIN)
    if measure == "curveShapeDev":
        return "", value / MOTION_CURVE_SHAPE_FAIL
    if measure == "angleMaxDevDeg":
        line = _num(measures.get("angleLineDeg"))
        if line is None or not line > 0:
            return None
        return "", value / line
    return None


def motion_fail_reasons(verdict: "CaseVerdict") -> List[FailReason]:
    """The fail-level findings of a motion case for the gate (H.3): one per timing measure over
    its fail line (group ``motion:<measure>``, numeric: the drift rule reads its band), the
    not-modelled and snap flags (``motion:flag:<flag>``), an unmeasured lag or duration
    (``motion:unmeasured``) and the judged last frame's picture failure
    (``motion:last-frame``); empty for any other case."""
    j = verdict.motion
    if j is None or j.verdict != VERDICT_FAIL:
        return []
    out: List[FailReason] = []
    for r in j.reasons:
        rest = r[len("motion:"):] if r.startswith("motion:") else r
        if rest.startswith("flag:") and rest[len("flag:"):] in (FLAG_MOTION_NOT_MODELLED, FLAG_MOTION_SNAP):
            out.append(FailReason(r, GROUP_MOTION_FLAG_PREFIX + rest[len("flag:"):], None, False))
        elif rest.endswith("=unmeasured"):
            out.append(FailReason(r, GROUP_MOTION_UNMEASURED, None, False))
    for m in MOTION_GATE_MEASURES:
        value = _num(j.measures.get(m))
        sev = motion_severity(m, value, j.measures)
        if sev is None or not sev[1] > 1.0:
            continue
        reason = next((r for r in j.reasons if r.startswith("motion:%s=" % m)), "motion:%s=%.3f" % (m, value))
        out.append(FailReason(reason, GROUP_MOTION_PREFIX + m, None, True, motion=(m, value)))
    last = [r for r in j.reasons if r.startswith("motion:last-frame:")]
    if last and j.family in MOTION_LAST_FRAME_JUDGED_FAMILIES:
        out.append(FailReason(", ".join(last[:2]), GROUP_MOTION_LAST_FRAME, None, False))
    return out


def motion_case_measures(sidecar: Dict) -> Dict[str, Tuple[str, float]]:
    """The banded timing measures of one judged motion case: measure -> (side, fail lines),
    over ``judge_motion``'s measures; empty for any other case or a judge error."""
    if not is_motion_case(sidecar):
        return {}
    j = judge_motion(sidecar)
    if j.verdict == VERDICT_ERROR:
        return {}
    out = {}
    for m in MOTION_GATE_MEASURES:
        sev = motion_severity(m, _num(j.measures.get(m)), j.measures)
        if sev is not None:
            out[m] = sev
    return out


def motion_baseline_bands(sidecars: Sequence[Dict]) -> Dict[str, List[float]]:
    """The motion bands of one case over its runs: measure -> [lo, hi] of the raw values, for
    each measure some run read at MOTION_BAND_MIN of its fail line or more."""
    values: Dict[str, List[float]] = {}
    kept = set()
    for s in sidecars:
        if not is_motion_case(s):
            continue
        j = judge_motion(s)
        if j.verdict == VERDICT_ERROR:
            continue
        for m in MOTION_GATE_MEASURES:
            v = _num(j.measures.get(m))
            sev = motion_severity(m, v, j.measures)
            if sev is None:
                continue
            values.setdefault(m, []).append(v)
            if sev[1] >= MOTION_BAND_MIN:
                kept.add(m)
    scale = 10 ** MOTION_BAND_DIGITS
    return {m: [math.floor(min(values[m]) * scale) / scale, math.ceil(max(values[m]) * scale) / scale]
            for m in MOTION_GATE_MEASURES if m in kept}


def motion_drift_limit(band: Optional[Sequence[float]], measure: str, side: str, measures: Dict[str, Any]) -> float:
    """The distance, in fail lines, past which a standing motion fail on ``side`` reds: the
    band's far end on that side (read against this run's lines) plus its tolerance, never
    under the fail line itself."""
    hi = 0.0
    for x in band or ():
        sev = motion_severity(measure, _num(x), measures)
        if sev is not None and sev[0] == side:
            hi = max(hi, sev[1])
    return max(1.0, hi + max(DRIFT_MOTION_ABS, DRIFT_MOTION_REL * hi))


def motion_drift_text(fr: FailReason, base: Dict, verdict: "CaseVerdict", waivers: int = 0) -> Optional[str]:
    """How one numeric motion fail left its band (None: inside). ``waivers``: how often
    MOTION_FAR stretches the limit (a noisy entry's)."""
    if fr.motion is None or verdict.motion is None:
        return None
    measure, value = fr.motion
    sev = motion_severity(measure, value, verdict.motion.measures)
    if sev is None:
        return None
    bands = base.get("motion") if isinstance(base.get("motion"), dict) else {}
    band = bands.get(measure)
    limit = motion_drift_limit(band, measure, sev[0], verdict.motion.measures) * MOTION_FAR ** waivers
    if sev[1] <= limit:
        return None
    return "%s is %.2f fail lines off, band %s (limit %.2f)" % (
        fr.reason, sev[1], "[%g, %g]" % tuple(band) if band else "under half its line", limit)


# The flags of an FX check that did not run (``FX_FLAGS_RAISE_TO_WARN`` without the weak-core
# one: a weak core's measures are judged unless the entry is ``skipped``).
_FX_NOT_RUN_FLAGS: Tuple[str, ...] = (FLAG_FX_STRUCTURE_NOT_MEASURED, FLAG_FX_NOZZLE_NOT_MEASURED,
                                      FLAG_FX_NO_REAL_EFFECT)


def fx_unmeasured(verdict: CaseVerdict) -> Tuple[str, ...]:
    """What the FX half of a judged case did not judge, sorted (empty for any other case, an
    ``error`` and a ``reference`` one): ``skipped:<route>:<view>:<layer>`` per judged entry
    whose two weak cores left only presence (``fx_entry_skipped``), ``empty:...`` per judged
    entry with nothing drawn on either side (``fx_entry_empty``), ``null:...:<key>`` per value of
    a judged entry that was not measured (``fx_entry_nulls``), ``capped:...:<reason>`` per
    missing or extra effect the split-half rule holds at ``warn``, and each flag of a check that
    did not run. One the baseline runs also show is the part's own effect. An orbit smoke entry
    the orbit smoke rule leaves unjudged says the same skipped / empty / null tokens it said
    when it was judged (its findings are never capped), so the rule adds no token a committed
    baseline lacks."""
    fx = verdict.fx
    if fx is None or verdict.verdict in (VERDICT_ERROR, VERDICT_REFERENCE):
        return ()
    out = {"%s:%s:%s:%s" % (e.verdict, e.route, e.view, e.layer) for e in fx.entries
           if e.verdict in (VERDICT_SKIPPED, VERDICT_EMPTY) and not e.reference}
    out.update("null:%s:%s:%s:%s" % (e.route, e.view, e.layer, k) for e in fx.entries
               if not e.reference for k in e.nulls)
    out.update("capped:%s:%s:%s:%s" % (e.route, e.view, e.layer, f.reason) for e in fx.entries
               if not e.reference for f in e.findings if f.capped and not f.key)
    out.update(f for f in fx.flags if f in _FX_NOT_RUN_FLAGS)
    return tuple(sorted(out))


def fx_known_tokens(tokens: Sequence[str]) -> FrozenSet[str]:
    """The baseline's ``fxUnmeasured`` tokens, where an entry the runs read ``skipped`` (stray
    particles, two weak cores) may read ``empty``: the strays are not there. Never the reverse:
    in a layer no run drew, a ghost's faint new smoke is not a stray."""
    out = set(tokens)
    for t in tokens:
        word, _, rest = t.partition(":")
        if word == VERDICT_SKIPPED:
            out.add("%s:%s" % (VERDICT_EMPTY, rest))
    return frozenset(out)


@dataclass(frozen=True)
class GateFinding:
    kind: str
    case_id: Optional[str]
    detail: str

    def to_dict(self) -> Dict[str, Any]:
        return {"kind": self.kind, "caseId": self.case_id, "detail": self.detail}

    def text(self) -> str:
        return "%s %s: %s" % (self.kind, self.case_id or "-", self.detail)


@dataclass
class GateResult:
    """The regression gate over one sweep. ``reds`` would red an armed lane; ``notes``
    are report-only; ``accepted`` lists the entries that matched a fail reason."""
    label: str
    profile: Optional[str]
    baseline_runs: Tuple[str, ...]
    reds: List[GateFinding]
    notes: List[GateFinding]
    accepted: List[str]
    unmeasured: List[GateFinding] = field(default_factory=list)

    @property
    def ok(self) -> bool:
        return not self.reds and not self.unmeasured

    def counts(self) -> Dict[str, int]:
        out = {k: 0 for k in GATE_RED_KINDS}
        for f in self.reds:
            out[f.kind] = out.get(f.kind, 0) + 1
        for f in self.notes + self.unmeasured:
            out[f.kind] = out.get(f.kind, 0) + 1
        return out

    def to_dict(self) -> Dict[str, Any]:
        return {"label": self.label, "profile": self.profile,
                "baselineRuns": list(self.baseline_runs), "ok": self.ok,
                "tolerances": drift_tolerances(), "counts": self.counts(),
                "reds": [f.to_dict() for f in self.reds],
                "unmeasured": [f.to_dict() for f in self.unmeasured],
                "notes": [f.to_dict() for f in self.notes],
                "accepted": list(self.accepted)}


def _drift_limit(measure: str, band: Sequence[float]) -> float:
    lo, hi = float(band[0]), float(band[1])
    if measure == "iou":
        return lo - DRIFT_IOU_ABS
    absolute = DRIFT_COLOR_ABS_PX if MEASURE_GROUP[measure] == GROUP_COLOR else DRIFT_SHAPE_ABS_PX
    return hi + max(absolute, DRIFT_BLOB_REL * hi)


def _improve_limit(measure: str, band: Sequence[float]) -> float:
    lo, hi = float(band[0]), float(band[1])
    if measure == "iou":
        return hi + DRIFT_IOU_ABS
    absolute = DRIFT_COLOR_ABS_PX if MEASURE_GROUP[measure] == GROUP_COLOR else DRIFT_SHAPE_ABS_PX
    return lo - max(absolute, DRIFT_BLOB_REL * lo)


def measure_drift(measure: str, value: float, band: Sequence[float]) -> int:
    """+1 when ``value`` left ``band`` past its tolerance on the worse side (more blob
    pixels, a lower IoU), -1 past it on the better side, 0 inside."""
    if measure == "iou":
        if value < _drift_limit(measure, band):
            return 1
        return -1 if value > _improve_limit(measure, band) else 0
    if value > _drift_limit(measure, band):
        return 1
    return -1 if value < _improve_limit(measure, band) else 0


def _band(entry: Dict, vk: str, measure: str) -> List[float]:
    rec = (entry.get("views") or {}).get(vk) or {}
    band = rec.get(measure)
    if isinstance(band, list) and len(band) == 2:
        return [float(band[0]), float(band[1])]
    ident = float(MEASURE_IDENTITY[measure])
    return [ident, ident]


def _fmt(measure: str, value: float) -> str:
    return "%.4f" % value if measure == "iou" else "%d" % int(value)


_GATED_FLAG_PREFIXES: Tuple[str, ...] = (FLAG_GHOST_NOT_BUILT, FLAG_STATE_NOT_MODELLED_PREFIX,
                                         FLAG_STATE_NOT_RECORDED)
_CAPTURE_FAULT_PREFIXES: Tuple[str, ...] = ("exception-", "capture-error:")


def qualitative_differences(sidecar: Dict) -> List[FailReason]:
    """Differences that red whatever the verdict (the rules above): hidden / drawn
    renderers of both routes and the ghost-not-built / state-not-* flags, written or
    derived, less the ones a light stock does not show or an engine without exhaust makes not
    applicable (``not_applicable_state_flags``). Non-visual renderers are left out, as in the judge."""
    out: List[FailReason] = []
    for key in ("structure", "structureStart"):
        structure = sidecar.get(key)
        for e in visible_rendered_differs(structure):
            out.append(FailReason("rendered-differs:%s.%s real=%s ghost=%s"
                                  % (key, e.get("key"), str(e.get("real")).lower(),
                                     str(e.get("ghost")).lower()),
                                  rendered_diff_group(e), None, False))
    flags = list(sidecar.get("flags") or [])
    flags += [f for f in derived_state_flags(sidecar) if f not in flags]
    dropped = not_applicable_state_flags(sidecar)
    for f in flags:
        if isinstance(f, str) and f.startswith(_GATED_FLAG_PREFIXES) and f not in dropped:
            out.append(FailReason("flag:%s" % f, GROUP_FLAG_PREFIX + f, None, False))
    return out


def unmeasured_reason(sidecar: Optional[Dict], manifest: Dict,
                      baseline_views: Sequence[str] = ()) -> Optional[str]:
    """Why a case that has no setup fault still says nothing about its ghost, or None:
    a planned view or a route missing, a measure that is not a number, a structure that
    was not measured, a capture that threw."""
    if not isinstance(sidecar, dict):
        return "no readable sidecar"
    for f in sidecar.get("flags") or []:
        if isinstance(f, str) and f.startswith(_CAPTURE_FAULT_PREFIXES):
            return "flag %s" % f
    if is_motion_case(sidecar):
        # Its frames' pictures are not gated; what it owes is its timing (an unmeasured lag
        # or duration of a judged case is a fail reason, ``motion:unmeasured``).
        block = motion_block(sidecar)
        if not isinstance(block, dict) or not isinstance(block.get("timing"), dict):
            return "motion has no timing block"
        return None
    state_case = is_state_case(sidecar.get("state"))
    current = case_measures(sidecar)
    # The baseline's own view set too: a view dropped from the manifest is still owed.
    views = [str(v) for v in manifest.get("views") or []]
    views += [v for v in baseline_views if v not in views]
    if sidecar.get("context") == CONTEXT_PLATE:
        # A plate case photographs its plate, the only view it has (E.2).
        views = [PLATE_VIEW]
    for view in views or sorted({k.split(":")[-1] for k in current}):
        for route in ((ROUTE_EVENT, ROUTE_START) if state_case else (None,)):
            vk = view_key(str(view), route)
            lost = [m for m in BASELINE_MEASURES if m not in current.get(vk, {})]
            if lost:
                return "view %s has no %s" % (vk, ", ".join(lost))
    for key in ("structure", "structureStart") if state_case else ("structure",):
        if not isinstance(sidecar.get(key), dict):
            return "%s was not measured" % key
    return None


def fx_drift_text(at: str, f: FxFinding, reason: str, base: Dict, sidecar: Optional[Dict],
                  waivers: int = 0) -> Optional[str]:
    """How one numeric FX finding of the entry ``at`` left its band (None: inside, or not a
    value). ``waivers``: how often FX_FAR stretches the limit."""
    if not f.key:
        return None
    bands = base.get("fx") if isinstance(base.get("fx"), dict) else {}
    band = (bands.get(at) or {}).get(f.key)
    entries = fx_annotate_entries(sidecar, fx_entries(sidecar)) if isinstance(sidecar, dict) else []
    entry = next((e for e in entries if fx_entry_label(fx_entry_key(e)) == at), {})
    real = entry.get("real") if isinstance(entry.get("real"), dict) else {}
    limit = fx_drift_limit(band, f.key, f.side, _num(real.get("lengthPx")) or 0.0,
                           _num(entry.get(FX_ENTRY_PLUME_DIAMETERS))) \
        * FX_FAR ** waivers
    if f.severity <= limit:
        return None
    return "%s is %.2f fail lines off, band %s (limit %.2f)" % (
        reason, f.severity, "[%g, %g]" % tuple(band) if band else "under half its line", limit)


def fx_capped_far(verdict: CaseVerdict, base: Dict, entries: Sequence[AcceptedEntry],
                  profile: Optional[str], sidecar: Optional[Dict]) -> List[str]:
    """The FX fails of a baselined case that the split-half rule caps and that lie far past
    their band: the picture did not converge, and what it reads is no noise the runs saw."""
    out = []
    for j in verdict.fx.entries if verdict.fx is not None else ():
        for f in j.findings:
            if not f.capped or j.reference or j.unjudged:
                continue
            noisy = any(e.noisy and e.covers(verdict.case_id, profile, view_key(j.view, j.route),
                                             GROUP_FX_PREFIX + f.measure) for e in entries)
            text = fx_drift_text(fx_entry_label((j.route, j.view, j.layer)), f, fx_reason(
                j.route, j.view, j.layer, f.reason), base, sidecar, 1 + noisy)
            if text is not None:
                out.append(text)
    return out


def gate_sweep(label: str, profile: Optional[str], manifest: Dict,
               sidecars: Dict[str, Optional[Dict]], verdicts: Sequence[CaseVerdict],
               section: Optional[Dict], accepted: Sequence[AcceptedEntry]) -> GateResult:
    """The regression gate of one sweep against its baseline ``section`` (None: the
    label has no baseline) and the accepted list (the rules are in the section comment
    above). Pure: the caller reads the files."""
    reds: List[GateFinding] = []
    notes: List[GateFinding] = []
    unmeasured: List[GateFinding] = []
    used: List[str] = []
    entries = [e for e in accepted if e.profile is None or profile is None or e.profile == profile]
    if section is None:
        reds.append(GateFinding(GATE_NO_BASELINE, None,
                                "no baseline section for label %s in %s and no read list"
                                % (label, baseline_file_name(profile or "?"))))
        base_cases: Dict[str, Dict] = {}
        runs: Tuple[str, ...] = ()
    else:
        base_cases = section.get("cases") if isinstance(section.get("cases"), dict) else {}
        runs = tuple(str(r) for r in section.get("runs") or [])
    planned = [e["caseId"] for e in manifest.get("cases") or []
               if isinstance(e, dict) and isinstance(e.get("caseId"), str)
               and e["caseId"] not in ALL_CONTROL_IDS]
    planned_set = set(planned)
    matched_entries = set()
    for cv in verdicts:
        cid = cv.case_id
        base = base_cases.get(cid) if section is not None else None
        baselined = isinstance(base, dict) and bool(base.get("measured"))
        side = sidecars.get(cid)
        if cv.verdict == VERDICT_ERROR:
            text = ", ".join(cv.reasons[:2]) or "error"
            if section is None or cv.setup_status in ((base or {}).get("setup") or []) \
                    and is_setup_fault(cv.setup_status):
                notes.append(GateFinding(NOTE_SETUP_FAULT, cid, text))
            elif cv.setup_status == SETUP_CRASHED:
                reds.append(GateFinding(GATE_UNACCEPTED_FAIL, cid, "crashed (the ghost builder "
                                        "runs inside that guard): %s" % text))
            elif baselined:
                unmeasured.append(GateFinding(GATE_UNMEASURED, cid, text))
            else:
                notes.append(GateFinding(NOTE_SETUP_FAULT, cid, text))
            continue
        if cv.verdict == VERDICT_REFERENCE:
            # Shown and measured, never gated (E.6). A case the baseline pinned as an ordinary
            # one that now calls itself a reference would otherwise leave the gate unseen.
            if baselined and not base.get("reference"):
                unmeasured.append(GateFinding(GATE_UNMEASURED, cid, "reads reference; its baseline was judged"))
            else:
                notes.append(GateFinding(NOTE_REFERENCE, cid, "reference (Waterfall), not gated"))
            continue
        for fr in fail_reasons(cv) + (qualitative_differences(side) if isinstance(side, dict) else []):
            over = far = None
            if baselined and fr.fx is not None:
                over = fx_drift_text(fr.fx[0], fr.fx[1], fr.reason, base, side)
                far = fx_drift_text(fr.fx[0], fr.fx[1], fr.reason, base, side, 1)
            elif baselined and fr.motion is not None:
                over = motion_drift_text(fr, base, cv)
                far = motion_drift_text(fr, base, cv, 1)
            # Drift past an FX band is waived by a noisy entry alone, as a body measure's is,
            # and by no entry far past it.
            cover = next((e for e in entries if e.covers(cid, profile, fr.view, fr.group)
                          and (over is None or e.noisy and far is None)), None)
            over = far or over
            if cover is not None:
                matched_entries.add(cover)
                used.append("%s <- %s" % (fr.reason, cover.label()))
                notes.append(GateFinding(NOTE_ACCEPTED_FAIL, cid, "%s (%s)" % (fr.reason, cover.todo)))
            elif over is not None:
                reds.append(GateFinding(GATE_DRIFT, cid, over))
            elif fr.numeric and baselined:
                notes.append(GateFinding(NOTE_NEAR_LINE_FAIL, cid,
                                         "%s (inside its baseline band's tolerance; the drift "
                                         "rule judges it)" % fr.reason))
            elif section is not None:
                reds.append(GateFinding(GATE_UNACCEPTED_FAIL, cid,
                                        "%s%s" % (fr.reason, "" if baselined else " (no baseline: a new case)")))
        if section is None:
            continue
        known = fx_known_tokens((base or {}).get("fxUnmeasured") or [])
        fx_lost = fx_unmeasured(cv)
        fx_new = [t for t in fx_lost if t not in known] if baselined else []
        fx_noted = [t for t in fx_lost if t not in fx_new]
        if baselined:
            unmeasured.extend(GateFinding(GATE_UNMEASURED, cid, "fx not settled: %s" % t)
                              for t in fx_capped_far(cv, base, entries, profile, side))
        if fx_new:
            unmeasured.append(GateFinding(GATE_UNMEASURED, cid, "fx not judged: %s" % ", ".join(fx_new)))
        # A layer drawn by neither side is the usual state of it, not a note.
        fx_noted = [t for t in fx_noted if not t.startswith(VERDICT_EMPTY + ":")]
        if fx_noted:
            notes.append(GateFinding(NOTE_FX_UNMEASURED, cid, "fx not judged: %s" % ", ".join(fx_noted)))
        if not baselined:
            if base is None:
                notes.append(GateFinding(NOTE_NEW_CASE, cid, "not in the baseline (verdict %s)" % cv.verdict))
            else:
                notes.append(GateFinding(NOTE_NEW_CASE, cid, "baselined only as a setup fault "
                                         "(verdict %s)" % cv.verdict))
            continue
        lost = unmeasured_reason(side, manifest, section.get("views") or ())
        if lost:
            unmeasured.append(GateFinding(GATE_UNMEASURED, cid, lost))
        current = case_measures(side) if isinstance(side, dict) else {}
        for vk in sorted(current):
            for m in BASELINE_MEASURES:
                if m not in current[vk]:
                    continue
                v = current[vk][m]
                band = _band(base, vk, m)
                d = measure_drift(m, v, band)
                if d == 0:
                    continue
                text = "%s %s %s outside band [%s, %s] (limit %s)" % (
                    vk, m, _fmt(m, v), _fmt(m, band[0]), _fmt(m, band[1]),
                    _fmt(m, _drift_limit(m, band) if d > 0 else _improve_limit(m, band)))
                if d < 0:
                    notes.append(GateFinding(NOTE_IMPROVED, cid, text))
                    continue
                cover = next((e for e in entries if e.noisy
                              and e.covers(cid, profile, vk, MEASURE_GROUP[m])), None)
                if cover is not None and m == "iou" and v < NOISY_IOU_FLOOR * band[0]:
                    cover, text = None, text + " and under the noisy floor"
                if cover is not None:
                    matched_entries.add(cover)
                    used.append("drift %s %s <- %s" % (vk, m, cover.label()))
                    continue
                reds.append(GateFinding(GATE_DRIFT, cid, text))
    if section is not None:
        for cid in sorted(base_cases):
            if cid not in planned_set:
                reds.append(GateFinding(GATE_GONE, cid, "in the baseline but not planned by this sweep"))
    swept = {cv.case_id for cv in verdicts}
    for cid in sorted(planned_set & set(base_cases)):
        if cid not in swept and (base_cases[cid] or {}).get("measured"):
            unmeasured.append(GateFinding(GATE_UNMEASURED, cid, "planned but no readable sidecar"))
    for e in entries:
        if e.case in swept and e not in matched_entries:
            notes.append(GateFinding(NOTE_STALE_ACCEPTED, e.case,
                                     "accepted %s %s (%s) matched nothing in this sweep"
                                     % (e.view, e.measure, e.todo)))
    return GateResult(label, profile, runs, reds, notes, used, unmeasured)


# The page's reading of a ``fail`` every reason of which the accepted list explains: neither
# moves the verdict, the counts or the gate, which keep their own.
PAGE_KNOWN = "known"
PAGE_ACCEPTED = "accepted"
PAGE_STATES: Tuple[str, ...] = (PAGE_ACCEPTED, PAGE_KNOWN)
# What no accepted entry can ever put out of sight: a missing, extra or hidden mesh, a skin, an
# effect one side lacks, a fail nothing explains.
PAGE_NEVER_GROUPS: FrozenSet[str] = frozenset((
    GROUP_STRUCTURE, GROUP_SKIN, GROUP_HIDDEN, GROUP_DRAWN, GROUP_FX_STRUCTURE, GROUP_ANY,
    GROUP_FX_PREFIX + "presence", GROUP_FX_PREFIX + "smoke"))


@dataclass(frozen=True)
class PageState:
    """``state``: PAGE_KNOWN (the owner ruled on every reason by name) or PAGE_ACCEPTED (each
    has a known cause that is not the ghost's, or a ruling). ``entries``: what explains it."""
    state: str
    entries: Tuple[AcceptedEntry, ...]

    @property
    def todos(self) -> Tuple[str, ...]:
        return tuple(sorted({e.todo for e in self.entries}))

    def to_dict(self) -> Dict[str, Any]:
        return {"state": self.state, "todos": list(self.todos),
                "reasons": sorted({e.reason for e in self.entries})}


def page_state(verdict: CaseVerdict, sidecar: Optional[Dict], profile: Optional[str],
               accepted: Sequence[AcceptedEntry], section: Optional[Dict],
               gate: Optional["GateResult"]) -> Optional[PageState]:
    """How the page shows a ``fail`` case, or None when it stays red: every fail reason and every
    qualitative difference must be covered by an entry of kind ``ruled`` or ``accepted`` for the
    sweep's own profile, none may be of PAGE_NEVER_GROUPS, and an owner-flagged case always stays
    red. So does a case whose SIZE nothing bounds: the gate must have judged it against a measured
    band of its label's baseline (``section``, ``gate``) and neither red nor lost it, so a
    difference that grew past its band is not the accepted one. (What a ``noisy`` entry waives
    there it waives here too, Appendix F.)"""
    if verdict.verdict != VERDICT_FAIL or not isinstance(sidecar, dict):
        return None
    if profile is None or section is None or gate is None:
        return None
    base = section.get("cases") if isinstance(section.get("cases"), dict) else {}
    band = base.get(verdict.case_id)
    if not isinstance(band, dict) or not band.get("measured"):
        return None
    if verdict.fx is not None and any(f.startswith(FLAG_OWNER_FLAGGED_PREFIX)
                                      for f in verdict.fx.flags):
        return None
    if any(f.case_id == verdict.case_id for f in gate.reds + gate.unmeasured):
        return None
    used: List[AcceptedEntry] = []
    for fr in fail_reasons(verdict) + qualitative_differences(sidecar):
        if fr.group in PAGE_NEVER_GROUPS:
            return None
        cover = [e for e in accepted if e.covers(verdict.case_id, profile, fr.view, fr.group)]
        if not cover or any(e.kind not in (KIND_RULED, KIND_ACCEPTED) for e in cover):
            return None
        used.extend(cover)
    if not used:
        return None
    state = PAGE_KNOWN if all(e.kind == KIND_RULED for e in used) else PAGE_ACCEPTED
    return PageState(state, tuple(dict.fromkeys(used)))


def sweep_page_states(verdicts: Sequence[CaseVerdict], sidecars: Dict[str, Optional[Dict]],
                      profile: Optional[str], accepted: Sequence[AcceptedEntry],
                      section: Optional[Dict], gate: Optional["GateResult"]
                      ) -> Dict[str, PageState]:
    """``page_state`` of every case that has one."""
    out: Dict[str, PageState] = {}
    for cv in verdicts:
        st = page_state(cv, sidecars.get(cv.case_id), profile, accepted, section, gate)
        if st is not None:
            out[cv.case_id] = st
    return out


def page_summary(sweep: "SweepResult") -> str:
    """`` pageKnown=<n> pageAccepted=<n> ownerFlagged=<n>`` on the summary line, each only when
    it is not 0."""
    states = [s.state for s in sweep.page_states.values()]
    flagged = sum(1 for c in sweep.cases if owner_flags(c))
    return "".join(" %s=%d" % (k, n) for k, n in (
        ("pageKnown", states.count(PAGE_KNOWN)), ("pageAccepted", states.count(PAGE_ACCEPTED)),
        ("ownerFlagged", flagged)) if n)


def owner_flags(verdict: CaseVerdict) -> Tuple[str, ...]:
    """The owner-flagged findings of a case (``OWNER_FLAGGED_REASONS`` keys), in flag order."""
    n = len(FLAG_OWNER_FLAGGED_PREFIX)
    return () if verdict.fx is None else tuple(
        f[n:] for f in verdict.fx.flags if f.startswith(FLAG_OWNER_FLAGGED_PREFIX))


def unaccepted_fails(verdicts: Sequence[CaseVerdict], profile: Optional[str],
                     accepted: Sequence[AcceptedEntry],
                     sidecars: Optional[Dict[str, Optional[Dict]]] = None
                     ) -> List[Tuple[str, FailReason]]:
    """Every fail reason of these verdicts (and, with ``sidecars``, every qualitative
    difference) no accepted entry covers: what the baseline
    writer refuses to pin (a difference is never accepted silently)."""
    entries = [e for e in accepted if e.profile is None or profile is None or e.profile == profile]
    out = []
    for cv in verdicts:
        side = (sidecars or {}).get(cv.case_id)
        extra = qualitative_differences(side) if isinstance(side, dict) \
            and cv.verdict not in (VERDICT_ERROR, VERDICT_REFERENCE) else []
        for fr in fail_reasons(cv) + extra:
            if not any(e.covers(cv.case_id, profile, fr.view, fr.group) for e in entries):
                out.append((cv.case_id, fr))
    return out


def profile_of(manifest: Optional[Dict], fallback: Optional[str]) -> Optional[str]:
    """The install profile a sweep ran on: ``fallback`` (the spec's instanceProfile) when the
    caller has one, else the manifest's ``profile`` without a slot copy's ``-<k>`` (the C#
    side writes the install folder's name), else None (``..`` on sweeps before P6)."""
    if fallback:
        return fallback
    p = (manifest or {}).get("profile")
    if not (isinstance(p, str) and re.match(r"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$", p)):
        return None
    try:
        return slots.parse_slot_name(p)[0]
    except slots.SlotError:
        return p


@dataclass(frozen=True)
class GateInput:
    """What the shell read for one sweep's gate: the profile, the label's baseline
    section (None: absent), the accepted entries and any read error (a baseline or
    accepted file that would not load: the gate reds with it)."""
    profile: Optional[str]
    section: Optional[Dict]
    accepted: Tuple[AcceptedEntry, ...] = ()
    errors: Tuple[str, ...] = ()
    # The label's section of ``read-<profile>.json`` (``partparityread``): gates a label that
    # has no baseline section.
    read: Optional[Dict] = None


# ---------------------------------------------------------------------------
# One sweep directory, and the row over every label.
# ---------------------------------------------------------------------------

@dataclass
class SweepInput:
    """What the shell read from one sweep directory. ``manifest`` is None when the
    file is absent or unreadable (``manifest_error`` says which); ``sidecars`` maps a
    case id to its parsed sidecar (None: present but unreadable); ``atlases`` is the
    set of atlas file names present."""
    label: str
    present: bool
    manifest: Optional[Dict] = None
    manifest_error: Optional[str] = None
    sidecars: Dict[str, Optional[Dict]] = field(default_factory=dict)
    atlases: Tuple[str, ...] = ()
    inflight_lines: Tuple[str, ...] = ()
    isolate_lines: Tuple[str, ...] = ()


@dataclass
class SweepResult:
    label: str
    status: str
    invalid_subkind: Optional[str]
    gating: bool
    problems: List[str]
    controls: Optional[ControlsCheck]
    completeness: Optional[CompletenessCheck]
    cases: List[CaseVerdict]
    recompute_ids: List[str]
    recompute_mismatches: List[str]
    counts: Dict[str, int]
    # The press gate (design D.6); None for a sweep with no state case (a stowed run).
    press: Optional[PressCheck] = None
    # The P5 regression gate (baseline + accepted list); None when the caller passed no
    # GateInput (then an armed sweep fails on any failing case, the pre-P5 rule).
    gate: Optional[GateResult] = None
    # The failing cases the page shows ``known`` or ``accepted`` (``page_state``), by case id.
    page_states: Dict[str, PageState] = field(default_factory=dict)

    def worst(self, n: int = WORST_CASES_IN_SUMMARY) -> List[CaseVerdict]:
        ranked = [c for c in self.cases if c.verdict in (VERDICT_FAIL, VERDICT_WARN, VERDICT_ERROR)]
        ranked.sort(key=lambda c: (-_RANK[c.verdict], -c.max_shape_blob_px,
                                   -c.max_color_blob_px, c.case_id))
        return ranked[:n]


def _count(cases: Iterable[CaseVerdict]) -> Dict[str, int]:
    counts = {v: 0 for v in VERDICTS}
    n = 0
    for c in cases:
        counts[c.verdict] = counts.get(c.verdict, 0) + 1
        n += 1
    counts["cases"] = n
    return counts


def evaluate_sweep(sweep: SweepInput, run_id: str, gating: bool,
                   read_png: Optional[PngReader],
                   atlas_path: Callable[[str], str],
                   gate_input: Optional[GateInput] = None) -> SweepResult:
    """Judge one sweep directory. ``read_png(path) -> (w, h, bpp, pixels)`` decodes an
    atlas; ``atlas_path(file_name)`` resolves a file of this sweep to a path the reader
    takes. ``read_png`` None skips the recompute and records that as an instrument
    problem (the row cannot vouch for the C# numbers without it). ``gate_input`` runs the
    P5 regression gate (``gate_sweep``) over the judged cases: armed, the sweep FAILs on
    any gate red instead of on any failing case; report-only, the gate is recorded."""
    problems: List[str] = []
    if not sweep.present:
        return SweepResult(sweep.label, STATUS_INVALID, INVALID_INCOMPLETE_SUBKIND, gating,
                           ["label directory not harvested"], None, None, [], [], [],
                           _count([]))
    manifest = sweep.manifest
    if manifest is None or manifest.get("schema") != MANIFEST_SCHEMA:
        why = sweep.manifest_error or ("schema=%s" % (manifest or {}).get("schema"))
        return SweepResult(sweep.label, STATUS_INVALID, INVALID_INCOMPLETE_SUBKIND, gating,
                           ["manifest unusable: %s" % why], None, None, [], [], [], _count([]))

    controls = check_controls(manifest, sweep.sidecars)
    completeness = check_completeness(manifest, sweep.sidecars, sweep.isolate_lines,
                                      sweep.inflight_lines, sweep.atlases)
    press = check_state_press(manifest, sweep.sidecars)
    ctl_ids = manifest_control_set(manifest)

    planned = [e["caseId"] for e in manifest.get("cases") or []
               if isinstance(e, dict) and isinstance(e.get("caseId"), str)]
    part_ids = [cid for cid in planned if cid not in ALL_CONTROL_IDS]
    cases = [judge_case(sweep.sidecars[cid]) for cid in part_ids
             if isinstance(sweep.sidecars.get(cid), dict)]

    # The instrument check: every control with an atlas, plus the seeded sample of
    # the part cases with an atlas.
    def has_atlas(cid: str) -> bool:
        s = sweep.sidecars.get(cid)
        meta = s.get("atlas") if isinstance(s, dict) else None
        return isinstance(meta, dict) and meta.get("file") in sweep.atlases

    controls_with_atlas = [cid for cid in ctl_ids if has_atlas(cid)]
    sample = select_recompute_sample([cid for cid in part_ids if has_atlas(cid)], run_id)
    recompute_ids = controls_with_atlas + sample
    mismatches: List[str] = []
    if read_png is None:
        mismatches.append("no PNG reader: the recompute did not run")
    else:
        for cid in recompute_ids:
            sidecar = sweep.sidecars[cid]
            try:
                atlas = read_png(atlas_path(sidecar["atlas"]["file"]))
                diffs = recompute_case(sidecar, atlas)
            except Exception as exc:  # noqa: BLE001 - an unreadable atlas is the finding
                diffs = ["atlas unreadable (%s: %s)" % (type(exc).__name__, exc)]
            mismatches.extend("%s %s" % (cid, d) for d in diffs)
    # The skin cross-check: the C# runner's skin flags against the ones derived here,
    # over every part case (a control builds its ghost, or none, by its own rule).
    for cid in part_ids:
        why = skin_flag_disagreement(sweep.sidecars.get(cid))
        if why:
            mismatches.append("%s %s" % (cid, why))
    # The state view blocks (design D.6): every four-row state case with views (not a
    # motion case, ``is_four_row_case``) must carry its start and stowedRef blocks whole,
    # sampled or not (the sampled ones are re-checked by
    # the recompute itself, so they are skipped here to name each problem once).
    sampled = set(recompute_ids) if read_png is not None else set()
    for cid in part_ids + list(ctl_ids):
        s = sweep.sidecars.get(cid)
        if cid in sampled or not isinstance(s, dict):
            continue
        mismatches.extend("%s %s" % (cid, p) for p in state_view_block_problems(s))
    # The run's written control set against the one its settings recompute to (D.2).
    wrong_set = control_set_disagreement(manifest)
    if wrong_set:
        mismatches.append(wrong_set)
    # The FX half (E.4, E.5): the FX atlas recompute, the block shapes, the run shape.
    fx_ids, fx_mismatches = fx_recompute(sweep.sidecars, sweep.atlases, part_ids, ctl_ids,
                                         run_id, read_png, atlas_path)
    mismatches.extend(fx_mismatches)
    mismatches.extend(fx_run_problems(manifest, sweep.sidecars))
    # The motion half (H.3): the timing arrays of every motion case, the motion atlas of
    # every motion control and the seeded sample, the block shapes, the run shape.
    motion_ids, motion_mismatches = motion_recompute(sweep.sidecars, sweep.atlases, part_ids,
                                                     ctl_ids, run_id, read_png, atlas_path)
    mismatches.extend(motion_mismatches)
    mismatches.extend(motion_run_problems(manifest, sweep.sidecars))
    # The P9 half (G.3, G.4): the burst and dust atlas recompute, the block shapes, the run shape.
    p9_ids, p9_mismatches = p9_recompute(sweep.sidecars, sweep.atlases, part_ids, ctl_ids,
                                         run_id, read_png, atlas_path)
    mismatches.extend(p9_mismatches)
    mismatches.extend(p9_run_problems(manifest, sweep.sidecars))
    # Writer cross-checks (D.6): a state / context case whose settings say a stowed run,
    # a row and sidecar that disagree on state or context, an ok case whose press proof
    # says the state was never reached.
    shape = run_shape_problem(manifest, sweep.sidecars)
    if shape:
        mismatches.append(shape)
    mismatches.extend(case_row_problems(manifest, sweep.sidecars))
    for cid in part_ids:
        side = sweep.sidecars.get(cid)
        if is_p9_case(side):
            continue  # no press: its trigger and raycast are p9_block_problems'
        why = motion_press_proof_problem(side) if is_motion_case(side) else press_proof_problem(side)
        if why:
            mismatches.append("%s %s" % (cid, why))
    if not recompute_ids and not p9_ids and read_png is not None:
        mismatches.append("nothing to recompute: no control or part case has an atlas")
    recompute_ids = recompute_ids + fx_ids + motion_ids + p9_ids

    counts = _count(cases)
    gate = None
    if gate_input is not None:
        if gate_input.section is None and gate_input.read is not None:
            import partparityread  # it imports this module
            gate = partparityread.gate_read(sweep.label, gate_input.profile, manifest,
                                            sweep.sidecars, cases, gate_input.read)
        else:
            gate = gate_sweep(sweep.label, gate_input.profile, manifest, sweep.sidecars, cases,
                              gate_input.section, gate_input.accepted)
        for err in gate_input.errors:
            gate.reds.insert(0, GateFinding(GATE_NO_BASELINE, None, err))
    page_states = sweep_page_states(
        cases, sweep.sidecars, gate_input.profile, gate_input.accepted, gate_input.section,
        gate) if gate_input is not None else {}
    damaged = host_damage(manifest)
    if damaged:
        # The root cause outranks its symptoms: the controls, completeness and recompute
        # problems a stopped sweep also shows are still listed below.
        status, subkind = STATUS_INVALID, INVALID_HOST_DAMAGED_SUBKIND
        problems.append(damaged)
        if not controls.ok:
            problems.append("controls: " + ", ".join(controls.problems))
    elif not controls.ok:
        status, subkind = STATUS_INVALID, INVALID_CONTROLS_SUBKIND
        problems.append("controls: " + ", ".join(controls.problems))
    elif press is not None and not press.ok:
        status, subkind = STATUS_INVALID, INVALID_STATE_PRESS_SUBKIND
    elif mismatches:
        status, subkind = STATUS_INVALID, INVALID_INSTRUMENT_SUBKIND
    elif not completeness.ok:
        status, subkind = STATUS_INVALID, INVALID_INCOMPLETE_SUBKIND
    else:
        subkind = None
        if gating:
            failed = bool(gate.reds) if gate is not None else bool(counts[VERDICT_FAIL])
            status = STATUS_FAIL if failed else STATUS_PASS
            if gate is not None and gate.unmeasured:
                # A red is a finding even when another case went unmeasured.
                if not failed:
                    status, subkind = STATUS_INVALID, INVALID_INCOMPLETE_SUBKIND
                problems.append("gate: %d baselined case(s) not measured: %s" % (
                    len(gate.unmeasured), "; ".join(f.text() for f in gate.unmeasured[:5])))
            if failed and gate is not None:
                problems.append("gate: %d red(s): %s" % (
                    len(gate.reds), "; ".join(f.text() for f in gate.reds[:5])
                    + (" ..." if len(gate.reds) > 5 else "")))
        else:
            status = STATUS_REPORT
    if press is not None and not press.ok:
        problems.append("state press: " + "; ".join(press.problems))
    if mismatches:
        problems.append("recompute: %d mismatch(es): %s"
                        % (len(mismatches), "; ".join(mismatches[:5])
                           + (" ..." if len(mismatches) > 5 else "")))
    if not completeness.ok:
        problems.append("completeness: " + "; ".join(completeness.problems))
    return SweepResult(sweep.label, status, subkind, gating, problems, controls,
                       completeness, cases, recompute_ids, mismatches, counts, press, gate,
                       page_states)


# The row's INVALID ranking: the host first (its symptoms show in every other gate), then
# the controls, the state press (design D.6: after the controls, before the recompute),
# the instrument recompute, completeness.
_SUBKIND_ORDER = {INVALID_HOST_DAMAGED_SUBKIND: 0, INVALID_CONTROLS_SUBKIND: 1,
                  INVALID_STATE_PRESS_SUBKIND: 2, INVALID_INSTRUMENT_SUBKIND: 3,
                  INVALID_INCOMPLETE_SUBKIND: 4}


@dataclass(frozen=True)
class RowResult:
    status: str
    invalid_subkind: Optional[str]
    gating: bool
    sweeps: Tuple[SweepResult, ...]

    @property
    def part_fail(self) -> bool:
        return any(s.counts.get(VERDICT_FAIL, 0) for s in self.sweeps)


def combine(sweeps: Sequence[SweepResult], gating: bool) -> RowResult:
    """The row over every label: INVALID when any sweep is (the first subkind in
    host-damaged > controls > state-press > instrument > incomplete order), else
    FAIL / PASS when armed, else REPORT."""
    invalid = [s for s in sweeps if s.status == STATUS_INVALID]
    if invalid:
        sub = min((s.invalid_subkind for s in invalid),
                  key=lambda k: _SUBKIND_ORDER.get(k or "", 99))
        return RowResult(STATUS_INVALID, sub, gating, tuple(sweeps))
    if gating:
        status = STATUS_FAIL if any(s.status == STATUS_FAIL for s in sweeps) else STATUS_PASS
    else:
        status = STATUS_REPORT
    return RowResult(status, None, gating, tuple(sweeps))


def format_summary(row: RowResult) -> str:
    """The one-line summary the verifier logs."""
    parts = []
    for s in row.sweeps:
        worst = ",".join("%s(%s:%s)" % (c.case_id, c.verdict,
                                        c.reasons[0] if c.reasons else "-")
                         for c in s.worst())
        parts.append("label=%s status=%s cases=%d pass=%d warn=%d fail=%d error=%d "
                     "controls=%s complete=%s recompute=%d mismatches=%d worst=[%s]"
                     % (s.label, s.status, s.counts["cases"], s.counts[VERDICT_PASS],
                        s.counts[VERDICT_WARN], s.counts[VERDICT_FAIL],
                        s.counts[VERDICT_ERROR],
                        "ok" if s.controls is not None and s.controls.ok
                        else ("-" if s.controls is None else "bad"),
                        "-" if s.completeness is None else str(s.completeness.ok).lower(),
                        len(s.recompute_ids), len(s.recompute_mismatches), worst or "-")
                     + ("" if s.press is None else " press=%s" % ("ok" if s.press.ok else "bad"))
                     + ("" if s.gate is None else " gate=%s reds=%d unmeasured=%d drift=%d unaccepted=%d gone=%d "
                        "accepted=%d nearLine=%d improved=%d new=%d readList=%d newFail=%d grew=%d"
                        % ("ok" if s.gate.ok else ("red" if s.gate.reds else "unmeasured"),
                           len(s.gate.reds), len(s.gate.unmeasured),
                           s.gate.counts().get(GATE_DRIFT, 0),
                           s.gate.counts().get(GATE_UNACCEPTED_FAIL, 0),
                           s.gate.counts().get(GATE_GONE, 0),
                           s.gate.counts().get(NOTE_ACCEPTED_FAIL, 0),
                           s.gate.counts().get(NOTE_NEAR_LINE_FAIL, 0),
                           s.gate.counts().get(NOTE_IMPROVED, 0),
                           s.gate.counts().get(NOTE_NEW_CASE, 0),
                           *(s.gate.counts().get(k, 0) for k in ("read-fail", "new-fail", "grew")))))
        parts[-1] += fx_summary(s.cases) + motion_summary(s.cases) + p9_summary(s.cases) + page_summary(s)
    return "status=%s gating=%s subkind=%s %s" % (
        row.status, row.gating, row.invalid_subkind or "-", " | ".join(parts) or "no sweeps")


def thresholds() -> Dict[str, Any]:
    return {"shapeBlobFailPct": SHAPE_BLOB_FAIL_PCT, "shapeBlobFailPx": SHAPE_BLOB_FAIL_PX,
            "colorBlobFailPx": COLOR_BLOB_FAIL_PX, "warnFraction": WARN_FRACTION,
            "recomputeSampleFraction": RECOMPUTE_SAMPLE_FRACTION}


def state_flag_counts(cases: Iterable[CaseVerdict]) -> Dict[str, int]:
    """How many state cases carry each state flag kind (the part before the first ``:``
    of a prefixed flag, e.g. ``state-not-modelled``), sorted by kind."""
    counts: Dict[str, int] = {}
    for c in cases:
        for kind in sorted({f.split(":", 1)[0] for f in c.state_flags}):
            counts[kind] = counts.get(kind, 0) + 1
    return dict(sorted(counts.items()))


def verdicts_document(sweep: SweepResult, run_id: str) -> Dict[str, Any]:
    """``partparity-verdicts.json`` for one label. A sweep with state cases (its press
    check ran) adds ``statePress`` and ``stateFlags``, one with FX cases ``fx``; a stowed sweep's document is
    exactly the pre-P6 one."""
    c = sweep.controls
    k = sweep.completeness
    doc = {
        "schema": VERDICTS_SCHEMA,
        "label": sweep.label,
        "runId": run_id,
        "status": sweep.status,
        "invalidSubkind": sweep.invalid_subkind,
        "gating": sweep.gating,
        "thresholds": thresholds(),
        "counts": dict(sweep.counts),
        "problems": list(sweep.problems),
        "controls": None if c is None else {
            "ok": c.ok, "state": c.state, "outcomes": dict(c.outcomes),
            "problems": list(c.problems)},
        "completeness": None if k is None else {
            "ok": k.ok, "planned": k.planned, "complete": k.complete,
            "setupFaults": k.setup_faults, "problems": list(k.problems)},
        "recompute": {"cases": list(sweep.recompute_ids),
                      "mismatches": list(sweep.recompute_mismatches)},
        "worst": [w.case_id for w in sweep.worst()],
        "cases": [cv.to_dict() for cv in sweep.cases],
    }
    fx_counts = fx_case_counts(sweep.cases)
    if fx_counts is not None:
        doc["fx"] = fx_counts
    motion_counts = motion_case_counts(sweep.cases)
    if motion_counts is not None:
        doc["motion"] = motion_counts
    p9_counts = p9_case_counts(sweep.cases)
    if p9_counts is not None:
        doc["burst"] = p9_counts
    if sweep.press is not None:
        doc["statePress"] = sweep.press.to_dict()
        doc["stateFlags"] = state_flag_counts(sweep.cases)
    if sweep.gate is not None:
        doc["gate"] = sweep.gate.to_dict()
    if sweep.page_states:
        doc["pageStates"] = {cid: s.to_dict() for cid, s in sorted(sweep.page_states.items())}
    flagged = {cv.case_id: list(owner_flags(cv)) for cv in sweep.cases if owner_flags(cv)}
    if flagged:
        doc["ownerFlagged"] = flagged
    return doc


# --- which pictures of an old sweep may go (owner rule: only those of green parts) --------

PICTURE_SUFFIXES: Tuple[str, ...] = (".png", ".jpg", ".jpeg")
# Written into a label dir before its green pictures go: a viewer site is never built from
# such a sweep (tools/parity_regen.py ``sweep_candidates``).
THINNED_MARKER = "green-pictures-removed.txt"


@dataclass(frozen=True)
class SweepPictures:
    """What one verdicts document says about its sweep's pictures."""
    part_of: Dict[str, str]             # case id -> part
    flagged_parts: FrozenSet[str]       # a part with any case that is not plainly green
    # False for an invalid sweep: its flags count, its own pictures all stay.
    trusted: bool = True


def read_sweep_pictures(doc: Any) -> Optional[SweepPictures]:
    """A ``partparity-verdicts.json`` as ``SweepPictures``; None when it cannot name every
    red and yellow part of its sweep. Plainly green is a pass with no reason, no page state,
    no owner flag, no recompute mismatch and no finding of the regression gate (a drift can
    red an armed lane on a case that passed)."""
    if not isinstance(doc, dict) or not isinstance(doc.get("cases"), list):
        return None
    special = set(doc.get("pageStates") or ()) | set(doc.get("ownerFlagged") or ())
    # A mismatch line is ``<caseId> <why>``.
    special |= {str(m).split(" ")[0] for m in (doc.get("recompute") or {}).get("mismatches") or ()}
    gate = doc.get("gate") or {}
    special |= {str(f.get("caseId")) for key in ("reds", "unmeasured") for f in gate.get(key) or ()}
    part_of: Dict[str, str] = {}
    flagged = set()
    for case in doc["cases"]:
        if not isinstance(case, dict) or not case.get("caseId") or not case.get("part"):
            return None
        cid, part = str(case["caseId"]), str(case["part"])
        part_of[cid] = part
        if case.get("verdict") != VERDICT_PASS or case.get("reasons") or cid in special:
            flagged.add(part)
    return SweepPictures(part_of, frozenset(flagged), doc.get("invalidSubkind") is None)


def select_green_pictures(names: Sequence[str], sweep: SweepPictures,
                          flagged_elsewhere: Collection[str] = ()) -> List[str]:
    """The pictures of one sweep dir that may go: ``<caseId>.<...>.png`` of a part flagged
    neither in this sweep nor in ``flagged_elsewhere``, and those of the built-in control cases,
    which show no part. A picture of no known case stays."""
    if not sweep.trusted:
        return []
    out = []
    for name in names:
        stem = name if name.lower().endswith(PICTURE_SUFFIXES) else ""
        # A case id may hold dots (``decoupler.0--basic--0106ee70``): longest prefix first.
        while "." in stem:
            stem = stem.rsplit(".", 1)[0]
            if stem in ALL_CONTROL_IDS:
                out.append(name)
                break
            part = sweep.part_of.get(stem)
            if part is not None:
                if part not in sweep.flagged_parts and part not in flagged_elsewhere:
                    out.append(name)
                break
    return sorted(out)


def detail_record(row: RowResult) -> Dict[str, Any]:
    """The result JSON's ``detail.partParity`` (compact: the per-case list stays in
    the verdicts file)."""
    return {
        "status": row.status, "subkind": row.invalid_subkind, "gating": row.gating,
        "sweeps": [{"label": s.label, "status": s.status, "subkind": s.invalid_subkind,
                    "counts": dict(s.counts), "problems": list(s.problems),
                    "recomputed": len(s.recompute_ids),
                    "recomputeMismatches": len(s.recompute_mismatches),
                    "worst": [{"caseId": w.case_id, "verdict": w.verdict,
                               "reasons": list(w.reasons[:3])} for w in s.worst()],
                    "gate": None if s.gate is None else {
                        "ok": s.gate.ok, "profile": s.gate.profile,
                        "baselineRuns": list(s.gate.baseline_runs),
                        "counts": s.gate.counts(),
                        "reds": [f.text() for f in s.gate.reds[:20]]}}
                   for s in row.sweeps],
    }


# --- the burst measures (PartParityBurstMetrics.cs, design G.3, piece X3) ---------------
#
# A stdlib transcription of PartParityBurstMetrics: every value is computed from the 8-bit
# tiles the burst atlas holds, in the C# order of operations, so the recompute reproduces
# the sidecar exactly where integral and to RECOMPUTE_FLOAT_TOLERANCE otherwise.

BURST_EXACT_KEYS: Tuple[str, ...] = ("corePx", "envelopePx", "saturatedPx")


def _nearest_rank(values: List[float], q: float) -> float:
    """PartParityMetrics.NearestRankPercentile: sorted, rank ceil(q n) clamped to 1..n."""
    values = sorted(values)
    rank = int(math.ceil(q * len(values)))
    rank = max(1, min(len(values), rank))
    return values[rank - 1]


def burst_measure_bin(pixels: bytes, width: int, x0: int, y0: int, tile: int, n: int,
                      source: Optional[Sequence[float]]) -> Tuple[Dict[str, Any], List[str]]:
    """PartParityBurstMetrics.MeasureBin over the ``tile`` px square at (x0, y0) of an RGBA
    image ``width`` px wide: every BURST_BIN_MEASURE_KEYS key, and what breaks the tile rule."""
    k_of = [fx_covered_samples(al, n) for al in range(256)]
    exact = [fx_tile_alpha(k_of[al], n) == al for al in range(256)]
    core_of = [fx_is_core(k, n) for k in k_of]
    problems: List[str] = []
    has_source = (isinstance(source, (list, tuple)) and len(source) >= 2
                  and all(_num(v) is not None for v in source[:2]))
    env = core = sat = sx = sy = un = ur = ug = ub = 0
    bins = [[0, 0, 0] for _ in range(FX_HUE_BINS)]
    distances: List[float] = []
    for y in range(tile):
        start = ((y0 + y) * width + x0) * 4
        row = pixels[start:start + tile * 4]
        if len(row) != tile * 4:
            raise ValueError("burst atlas tile out of range at row %d" % (y0 + y))
        if not row.strip(b"\0"):
            continue
        for x in range(tile):
            i = x * 4
            al = row[i + 3]
            r, g, b = row[i], row[i + 1], row[i + 2]
            if not al:
                if (r or g or b) and len(problems) < 3:
                    problems.append("colour on an uncovered pixel (%d, %d)" % (x, y))
                continue
            if not exact[al] and len(problems) < 3:
                problems.append("alpha %d at (%d, %d) is no count of %d samples" % (al, x, y, n))
            if k_of[al] <= 0:
                continue
            env += 1
            saturated = fx_is_saturated(r, g, b)
            if not saturated:
                h = fx_hue_bin(r, g, b)
                if h >= 0:
                    acc = bins[h]
                    acc[0] += r
                    acc[1] += g
                    acc[2] += b
            if has_source:
                dx, dy = x + 0.5 - source[0], y + 0.5 - source[1]
                distances.append(math.sqrt(dx * dx + dy * dy))
            if not core_of[al]:
                continue
            core += 1
            sx += x
            sy += y
            if saturated:
                sat += 1
                continue
            un += 1
            ur += r
            ug += g
            ub += b
    m: Dict[str, Any] = {k: None for k in BURST_BIN_MEASURE_KEYS}
    m.update({"corePx": core, "envelopePx": env, "saturatedPx": sat})
    if core:
        m["coreCentroid"] = _fx_pixel_mean(sx, sy, core)
    if has_source and distances:
        m["radiusPx"] = _nearest_rank(distances, BURST_THRESHOLDS["burstRadiusPercentile"])
    if un:
        m["meanColor"] = [ur / un, ug / un, ub / un]
        m["luminance"] = fx_luminance(ur, ug, ub) / un
        total = ur + ug + ub
        if total:
            m["chromaticity"] = [ur / total, ug / total]
    m["hueHistogram"] = [fx_luminance(*acc) for acc in bins]
    return m, problems


def burst_measure_side(bins: Sequence[Dict[str, Any]]) -> Dict[str, Any]:
    """PartParityBurstMetrics.MeasureSide: onset (first envelope), peak (the peak plateau's
    envelope-weighted centre, ``burst_peak_plateau``), last core bin and largest core."""
    side: Dict[str, Any] = {"bins": list(bins), "onsetBin": None, "peakBin": None,
                            "lastCoreBin": None, "peakCorePx": 0}
    for b, m in enumerate(bins):
        if not isinstance(m, dict):
            continue
        env, core = m.get("envelopePx") or 0, m.get("corePx") or 0
        if env > 0 and side["onsetBin"] is None:
            side["onsetBin"] = b
        if core > 0:
            side["lastCoreBin"] = b
        if core > side["peakCorePx"]:
            side["peakCorePx"] = core
    side["peakBin"] = burst_plateau_centre(bins, burst_peak_plateau(bins))
    return side


def burst_peak_plateau(bins: Sequence[Any]) -> List[int]:
    """PartParityBurstMetrics.PeakPlateau: the bins whose envelope is at least
    1 - BURST_PEAK_PLATEAU_FRACTION of the largest (empty with no envelope)."""
    envs = [(m.get("envelopePx") or 0) if isinstance(m, dict) else None for m in bins]
    largest = max([e for e in envs if e is not None], default=0)
    if largest <= 0:
        return []
    floor = (1.0 - BURST_PEAK_PLATEAU_FRACTION) * largest
    return [b for b, e in enumerate(envs) if e is not None and e >= floor]


def burst_plateau_centre(bins: Sequence[Any], plateau: Sequence[int]) -> Optional[int]:
    """PartParityBurstMetrics.PlateauCentre: the envelope-weighted centre bin, half up."""
    if not plateau:
        return None
    num = den = 0.0
    for b in plateau:
        e = float(bins[b].get("envelopePx") or 0)
        num += float(b) * e
        den += e
    return int(math.floor(num / den + 0.5)) if den > 0.0 else None


def burst_pooled_plateau(bins: Sequence[Any], plateau: Sequence[int]) -> Optional[Dict[str, Any]]:
    """PartParityBurstMetrics.PooledPlateau: the chromaticity and luminance as envelope-weighted
    means over the plateau bins that carry them, the hue histograms summed."""
    if not plateau:
        return None
    cw = c0 = c1 = lw = lum = 0.0
    hist: Optional[List[float]] = None
    for b in plateau:
        m = bins[b]
        e = float(m.get("envelopePx") or 0)
        ch = m.get("chromaticity")
        if ch is not None:
            c0 += e * ch[0]
            c1 += e * ch[1]
            cw += e
        lu = _num(m.get("luminance"))
        if lu is not None:
            lum += e * lu
            lw += e
        h = m.get("hueHistogram")
        if h is not None:
            if hist is None:
                hist = [0.0] * len(h)
            for i in range(min(len(h), len(hist))):
                hist[i] += h[i]
    return {"chromaticity": [c0 / cw, c1 / cw] if cw > 0.0 else None,
            "luminance": lum / lw if lw > 0.0 else None, "hueHistogram": hist}


def burst_presence_reason(layer: str, real: Dict[str, Any], ghost: Dict[str, Any]) -> Optional[str]:
    """PartParityBurstMetrics.PresenceReason: over the window, one side's largest core at the
    layer's minimum and the other side's 0."""
    smoke = layer == FX_LAYER_SMOKE
    low = FX_SMOKE_MIN_PX if smoke else FX_PRESENCE_MIN_PX
    if real["peakCorePx"] >= low and ghost["peakCorePx"] == 0:
        return FX_REASON_SMOKE_MISSING if smoke else BURST_REASON_MISSING
    if ghost["peakCorePx"] >= low and real["peakCorePx"] == 0:
        return FX_REASON_SMOKE_EXTRA if smoke else BURST_REASON_EXTRA
    return None


def _burst_chroma(a: Any, b: Any) -> Optional[float]:
    if a is None or b is None:
        return None
    dr, dg = b[0] - a[0], b[1] - a[1]
    return math.sqrt(dr * dr + dg * dg)


def _burst_hue_l1(a: Any, b: Any) -> Optional[float]:
    if a is None or b is None or len(a) != len(b):
        return None
    sa = sb = 0.0
    for x, y in zip(a, b):
        sa += x
        sb += y
    if not sa > 0 or not sb > 0:
        return None
    d = 0.0
    for x, y in zip(a, b):
        d += abs(x / sa - y / sb)
    return d


def burst_centroid_offset(real_centroid: Any, ghost_centroid: Any, source: Any) -> Optional[float]:
    """PartParityBurstMetrics.CentroidOffset: each centroid from its own side's source point,
    ghost minus real, its length over the source part's box diameter."""
    if real_centroid is None or ghost_centroid is None or not isinstance(source, dict):
        return None
    rs, gs, d = source.get("realPx"), source.get("ghostPx"), _num(source.get("diameterPx"))
    if rs is None or gs is None or d is None or not d > 0:
        return None
    dx = (ghost_centroid[0] - gs[0]) - (real_centroid[0] - rs[0])
    dy = (ghost_centroid[1] - gs[1]) - (real_centroid[1] - rs[1])
    return math.sqrt(dx * dx + dy * dy) / d


def burst_first_core_bin(side: Dict[str, Any]) -> Optional[int]:
    """PartParityBurstMetrics.FirstCoreBin: a side's first bin with a core pixel, or None."""
    for b, m in enumerate(side.get("bins") or []):
        if isinstance(m, dict) and (m.get("corePx") or 0) > 0:
            return b
    return None


def burst_radius_ratio(real_peak: Any, ghost_at_real_peak: Any) -> Optional[float]:
    """PartParityBurstMetrics.RadiusRatio: ghost over real at the real peak bin; None without
    a real radius; 0 when the ghost draws no envelope pixel in that bin (a fire already out is
    smaller there, not unmeasured); None for a ghost envelope with no radius. burst_compare
    asks it only for a ghost that draws somewhere in the window."""
    if not isinstance(real_peak, dict) or not isinstance(ghost_at_real_peak, dict):
        return None
    rr = _num(real_peak.get("radiusPx"))
    if rr is None or not rr > 0:
        return None
    if ghost_at_real_peak.get("envelopePx") == 0:
        return 0.0
    gr = _num(ghost_at_real_peak.get("radiusPx"))
    return gr / rr if gr is not None else None


def burst_compare(real: Dict[str, Any], ghost: Dict[str, Any], source: Any,
                  layer: str) -> Dict[str, Any]:
    """PartParityBurstMetrics.Compare: every BURST_COMPARE_KEYS key, ghost minus real."""
    c: Dict[str, Any] = {k: None for k in BURST_COMPARE_KEYS}
    c["presence"] = burst_presence_reason(layer, real, ghost)
    if real["onsetBin"] is not None and ghost["onsetBin"] is not None:
        c["onsetDeltaBins"] = float(ghost["onsetBin"] - real["onsetBin"])
    if real["peakBin"] is not None and ghost["peakBin"] is not None:
        c["peakTimeDeltaBins"] = float(ghost["peakBin"] - real["peakBin"])
    if real["lastCoreBin"] is not None and ghost["lastCoreBin"] is not None:
        c["durationDelta"] = (ghost["lastCoreBin"] - real["lastCoreBin"]) / (real["lastCoreBin"] + 1)
    if real["peakCorePx"] > 0:
        c["peakAreaRatio"] = ghost["peakCorePx"] / real["peakCorePx"]
    p = real["peakBin"]
    if p is not None and ghost["onsetBin"] is not None:
        c["radiusRatio"] = burst_radius_ratio(real["bins"][p], ghost["bins"][p])
    # The centroid at each side's own first core bin: where the blast was placed.
    rf, gf = burst_first_core_bin(real), burst_first_core_bin(ghost)
    if rf is not None and gf is not None:
        r, g = real["bins"][rf], ghost["bins"][gf]
        c["centroidOffset"] = burst_centroid_offset(r.get("coreCentroid"), g.get("coreCentroid"), source)
    # Colour and brightness over each side's own peak plateau, the means over onset-paired bins.
    if real["peakBin"] is not None and ghost["peakBin"] is not None:
        r = burst_pooled_plateau(real["bins"], burst_peak_plateau(real["bins"]))
        g = burst_pooled_plateau(ghost["bins"], burst_peak_plateau(ghost["bins"]))
        if isinstance(r, dict) and isinstance(g, dict):
            c["chromaDistance"] = _burst_chroma(r.get("chromaticity"), g.get("chromaticity"))
            c["hueL1"] = _burst_hue_l1(r.get("hueHistogram"), g.get("hueHistogram"))
            rl, gl = _num(r.get("luminance")), _num(g.get("luminance"))
            if rl is not None and gl is not None and rl > 0:
                c["brightnessRatio"] = gl / rl
    shift = int(c["onsetDeltaBins"]) if c["onsetDeltaBins"] is not None else 0
    chroma = hue = 0.0
    nc = nh = 0
    for b, r in enumerate(real["bins"]):
        gb = b + shift
        if gb < 0 or gb >= len(ghost["bins"]):
            continue
        g = ghost["bins"][gb]
        if not isinstance(r, dict) or not isinstance(g, dict):
            continue
        d = _burst_chroma(r.get("chromaticity"), g.get("chromaticity"))
        if d is not None:
            chroma += d
            nc += 1
        h = _burst_hue_l1(r.get("hueHistogram"), g.get("hueHistogram"))
        if h is not None:
            hue += h
            nh += 1
    if nc:
        c["chromaDistanceMean"] = chroma / nc
    if nh:
        c["hueL1Mean"] = hue / nh
    return c


def burst_schedule_compare(real: Sequence[Dict], ghost: Sequence[Dict]) -> Dict[str, Any]:
    """PartParityBurstMetrics.CompareSchedule: every BURST_SCHEDULE_COMPARE_KEYS key, and the
    level under ``level``."""
    real, ghost = list(real or []), list(ghost or [])
    t = BURST_THRESHOLDS
    s: Dict[str, Any] = {"realCount": len(real), "ghostCount": len(ghost),
                         "countDiffers": len(real) != len(ghost), "indexDiffers": False,
                         "powerDiffers": False, "maxOffsetDeltaM": None}
    position = False
    for r, g in zip(real, ghost):
        if r.get("index") != g.get("index"):
            s["indexDiffers"] = True
        elif abs(g.get("power") - r.get("power")) > t["burstSchedulePowerEpsilon"]:
            s["powerDiffers"] = True
        ro, go = r.get("offsetM") or [], g.get("offsetM") or []
        total = 0.0
        for i in range(3):
            d = (go[i] if len(go) > i else 0.0) - (ro[i] if len(ro) > i else 0.0)
            total += d * d
        d = math.sqrt(total)
        if s["maxOffsetDeltaM"] is None or d > s["maxOffsetDeltaM"]:
            s["maxOffsetDeltaM"] = d
        if d > t["burstSchedulePositionToleranceM"]:
            position = True
    fail = s["countDiffers"] or s["indexDiffers"] or position
    s["level"] = LEVEL_FAIL if fail else (LEVEL_WARN if s["powerDiffers"] else LEVEL_OK)
    return s


def burst_failing_measures(layer: str, real: Dict[str, Any], ghost: Dict[str, Any],
                           c: Dict[str, Any]) -> List[str]:
    """PartParityBurstMetrics.FailingMeasures: the measures over their fail line, in
    BURST_MEASURES order (presence alone on a layer one side lacks; only presence where both
    largest cores are weak; ``smoke`` alone on the smoke layer)."""
    weak = real["peakCorePx"] < FX_PRESENCE_MIN_PX and ghost["peakCorePx"] < FX_PRESENCE_MIN_PX

    def fails(measure: str, value: Any) -> bool:
        return value is not None and burst_measure_level(measure, value) == LEVEL_FAIL

    if layer == FX_LAYER_SMOKE:
        bad = c["presence"] is not None or (not weak and fails("peak-area", c["peakAreaRatio"]))
        return ["smoke"] if bad else []
    if c["presence"] is not None:
        return ["presence"]
    if weak:
        return []
    out = [m for m, key in (("onset", "onsetDeltaBins"), ("peak-time", "peakTimeDeltaBins"),
                            ("duration", "durationDelta"), ("peak-area", "peakAreaRatio"),
                            ("radius", "radiusRatio"), ("centroid-offset", "centroidOffset"))
           if fails(m, c[key])]
    if (burst_colour_level(c["chromaDistance"], c["hueL1"]) == LEVEL_FAIL
            or burst_colour_level(c["chromaDistanceMean"], c["hueL1Mean"]) == LEVEL_FAIL):
        out.append("colour")
    return out


def _burst_value_diffs(at: str, recorded: Any, got: Any, exact: bool) -> List[str]:
    if isinstance(got, list):
        if not isinstance(recorded, list) or len(recorded) != len(got):
            return ["%s:%s!=%s" % (at, recorded, got)]
        return [d for i, (a, b) in enumerate(zip(recorded, got))
                for d in _burst_value_diffs("%s[%d]" % (at, i), a, b, exact)]
    if got is None or isinstance(got, str):
        return [] if recorded == got else ["%s:%s!=%s" % (at, recorded, got)]
    if exact:
        ok = type(recorded) is int and recorded == got
    else:
        ok = not isinstance(recorded, (bool, str, list, dict)) and _float_equal(recorded, got)
    return [] if ok else ["%s:%s!=%s" % (at, recorded, got)]


def _burst_side_diffs(at: str, recorded: Any, got: Dict[str, Any]) -> List[str]:
    if not isinstance(recorded, dict):
        return ["%s: block missing" % at]
    out: List[str] = []
    for key in ("onsetBin", "peakBin", "lastCoreBin", "peakCorePx"):
        out.extend(_burst_value_diffs("%s.%s" % (at, key), recorded.get(key), got[key], True))
    return out


def recompute_burst_case(sidecar: Dict, atlas: Tuple[int, int, int, bytes]) -> List[str]:
    """Recompute every ``burst.views[]`` entry from the decoded burst atlas, and the schedule
    diff from the schedule; return the differences with the sidecar. Each bin's tile is
    measured; each side's summary and the comparison are recomputed from those measures; the
    split halves have no tiles, so their comparisons are recomputed from their own recorded
    side blocks. An atlas whose layout does not match ``burst.atlas`` is itself a difference."""
    width, height, _bpp, pixels = atlas
    burst = sidecar.get("burst") if isinstance(sidecar.get("burst"), dict) else {}
    meta = burst.get("atlas") if isinstance(burst.get("atlas"), dict) else {}
    tile, bins = meta.get("tile"), meta.get("bins")
    rows, views = meta.get("rows"), meta.get("views")
    if type(tile) is not int or tile <= 0 or type(bins) is not int or bins <= 0:
        return ["burst atlas block unusable: tile=%s bins=%s" % (tile, bins)]
    if list(rows or []) != list(BURST_ATLAS_ROWS) or not isinstance(views, list) or not views:
        return ["burst atlas rows=%s views=%s" % (rows, views)]
    if (width, height) != (len(views) * bins * tile, len(rows) * tile):
        return ["burst atlas is %dx%d, the block says %dx%d" % (
            width, height, len(views) * bins * tile, len(rows) * tile)]
    samples = burst.get("samples") if isinstance(burst.get("samples"), dict) else {}
    diffs: List[str] = []
    for e in burst.get("views") or []:
        view, layer = e.get("view"), e.get("layer")
        at = "%s:%s" % (view, layer)
        if view not in views or layer not in BURST_LAYERS:
            diffs.append("%s: not in the atlas" % at)
            continue
        source = e.get("source") if isinstance(e.get("source"), dict) else {}
        got_sides: Dict[str, Dict[str, Any]] = {}
        for side in BURST_SIDE_KEYS:
            n_of = samples.get(side)
            if not isinstance(n_of, list) or len(n_of) != bins:
                diffs.append("%s: burst.samples.%s=%s" % (at, side, n_of))
                break
            row = rows.index("%s-%s" % (side, layer))
            measured = []
            for b in range(bins):
                n = n_of[b]
                if type(n) is not int or not 0 <= n <= FX_MAX_SAMPLES:
                    diffs.append("%s: %s samples[%d]=%s" % (at, side, b, n))
                    break
                m, problems = burst_measure_bin(pixels, width, (views.index(view) * bins + b) * tile,
                                                row * tile, tile, n, source.get("%sPx" % side))
                diffs.extend("%s.%s.bins[%d]: %s" % (at, side, b, p) for p in problems)
                measured.append(m)
            recorded = (e.get(side) or {}).get("bins") if isinstance(e.get(side), dict) else None
            if not isinstance(recorded, list) or len(recorded) != len(measured):
                diffs.append("%s.%s.bins: %s entries, %d measured" % (
                    at, side, None if not isinstance(recorded, list) else len(recorded), len(measured)))
                continue
            for b, (rec, m) in enumerate(zip(recorded, measured)):
                for key in BURST_BIN_MEASURE_KEYS:
                    diffs.extend(_burst_value_diffs("%s.%s.bins[%d].%s" % (at, side, b, key),
                                                    (rec or {}).get(key), m[key], key in BURST_EXACT_KEYS))
            got_sides[side] = burst_measure_side(measured)
            diffs.extend(_burst_side_diffs("%s.%s" % (at, side), e.get(side), got_sides[side]))
        if len(got_sides) == 2:
            got = burst_compare(got_sides["real"], got_sides["ghost"], source, layer)
            for key in BURST_COMPARE_KEYS:
                diffs.extend(_burst_value_diffs("%s.compare.%s" % (at, key),
                                                (e.get("compare") or {}).get(key), got[key], False))
        halves = e.get("splitHalf") if isinstance(e.get("splitHalf"), dict) else {}
        for half in FX_SPLIT_HALF_KEYS:
            h = halves.get(half)
            if not isinstance(h, dict) or not isinstance(h.get("real"), dict) or not isinstance(h.get("ghost"), dict):
                diffs.append("%s.splitHalf.%s: block missing" % (at, half))
                continue
            sides = {s: burst_measure_side(h[s].get("bins") or []) for s in BURST_SIDE_KEYS}
            for s in BURST_SIDE_KEYS:
                diffs.extend(_burst_side_diffs("%s.splitHalf.%s.%s" % (at, half, s), h[s], sides[s]))
            got = burst_compare(sides["real"], sides["ghost"], source, layer)
            for key in BURST_COMPARE_KEYS:
                diffs.extend(_burst_value_diffs("%s.splitHalf.%s.compare.%s" % (at, half, key),
                                                (h.get("compare") or {}).get(key), got[key], False))
    schedule = burst.get("schedule") if isinstance(burst.get("schedule"), dict) else {}
    got = burst_schedule_compare(schedule.get("real") or [], schedule.get("ghost") or [])
    recorded = burst.get("scheduleCompare") if isinstance(burst.get("scheduleCompare"), dict) else {}
    for key in BURST_SCHEDULE_COMPARE_KEYS:
        exact = key != "maxOffsetDeltaM"
        if isinstance(got[key], bool):
            if recorded.get(key) is not got[key]:
                diffs.append("scheduleCompare.%s:%s!=%s" % (key, recorded.get(key), got[key]))
        else:
            diffs.extend(_burst_value_diffs("scheduleCompare.%s" % key, recorded.get(key), got[key], exact))
    return diffs


# ---------------------------------------------------------------------------
# P9 X5: the burst and dust judge (design G.3, G.4, "X5 as built"). A burst case (a ``burst``
# block) and a dust case (a ``dust`` block) are judged from their own blocks, never from body
# views: per (event route, view, layer) entry the G.3 measures with the split-half cap, then
# the schedule, the structural raise, the flags and the contradictions; a dust case reads
# E.4's measures over its ``dust`` layer and stock's raycast record. The verdicts are
# Python's (design D7); the control judges transcribe PartParityFxRules.JudgeBurstControl /
# JudgeDustControl, their detail wording included.
# ---------------------------------------------------------------------------

# The one route of a P9 rig case (G.4: a recording that starts after a burst replays none).
P9_ROUTE = ROUTE_EVENT
STATE_BUILT_EXPLODE, STATE_BUILT_DECOUPLE, STATE_BUILT_JOINT_BREAK = BUILT_STATES[:3]
# The families whose real side is FXMonger's (a schedule of blasts on the real side).
BURST_FXMONGER_FAMILIES: Tuple[str, ...] = ("explode", "vessel-explode", "burst-custom")
# The stand-ins' schedule is reported, never judged: the ghost draws a kept copy of stock's
# explosion (or Parsek's hand-built one), never an FXMonger blast, so its count always differs from the prefab it stands in for.
BURST_SCHEDULE_REPORTED_FAMILIES: Tuple[str, ...] = ("burst-custom",)
# The states whose stock side is meant to draw nothing (G.2: a plain joint break).
BURST_DRAWS_NOTHING_STATES: Tuple[str, ...] = (STATE_BUILT_JOINT_BREAK,)
# A dust case's layers: the dust judged, the engine's flame measured for ctl-dust-off only.
DUST_LAYERS: Tuple[str, ...] = (LAYER_DUST, FX_LAYER_FLAME)
DUST_JUDGED_LAYERS: Tuple[str, ...] = (LAYER_DUST,)
# The raycast surfaces where stock draws no dust: a ghost that does reads dust-extra:<surface>.
DUST_NO_DUST_SURFACES: Tuple[str, ...] = (DUST_SURFACE_NONE, DUST_SURFACES[2])
# Flags (Python's): a structure the writer did not measure, a weak core (E.4's rule), an
# entry whose trial halves disagree (its fails capped at warn).
FLAG_BURST_STRUCTURE_NOT_MEASURED = "burst-structure-not-measured"
FLAG_DUST_STRUCTURE_NOT_MEASURED = "dust-structure-not-measured"
FLAG_BURST_WEAK_CORE = "burst-weak-core"
CAP_BURST_UNSETTLED = "burst-unsettled"
REASON_BURST_UNSETTLED = CAP_BURST_UNSETTLED + ":capped at warn"
P9_FLAGS_RAISE_TO_WARN: Tuple[str, ...] = (
    FLAG_BURST_STRUCTURE_NOT_MEASURED, FLAG_DUST_STRUCTURE_NOT_MEASURED, FLAG_BURST_WEAK_CORE,
    FLAG_FX_WEAK_CORE)
P9_KINDS: Tuple[str, ...] = ("burst", "dust")
# The id suffixes the instrument check lists a burst or dust atlas recompute under.
BURST_RECOMPUTE_ID_SUFFIX = ".burst"
DUST_RECOMPUTE_ID_SUFFIX = ".dust"
# The gate's fail-reason groups of a P9 case (no accepted entry names them: no P9 lane joins
# the P5 gate before its reading runs, G.4).
GROUP_BURST_PREFIX = "burst:"
GROUP_DUST_PREFIX = "dust:"


def _d(value: Any) -> Dict:
    return value if isinstance(value, dict) else {}


def burst_block(sidecar: Optional[Dict]) -> Optional[Dict]:
    """The sidecar's ``burst`` block, or None (every non-burst case writes null)."""
    b = sidecar.get("burst") if isinstance(sidecar, dict) else None
    return b if isinstance(b, dict) else None


def dust_block(sidecar: Optional[Dict]) -> Optional[Dict]:
    """The sidecar's ``dust`` block, or None."""
    b = sidecar.get("dust") if isinstance(sidecar, dict) else None
    return b if isinstance(b, dict) else None


def is_p9_case(sidecar: Optional[Dict]) -> bool:
    """A sidecar judged by the burst or the dust judge: it carries a ``burst`` or ``dust`` block."""
    return burst_block(sidecar) is not None or dust_block(sidecar) is not None


def built_family_for_state(state: Any) -> Optional[str]:
    """The P9 family a state word belongs to (PartParityFxRules.EnumerateBurstDust), the D.1
    same-word tiebreak (``-m<index>``) left off; None for any other word."""
    word = _TIEBREAK_RE.sub("", str(state or ""))
    if word == STATE_BUILT_EXPLODE:
        return "explode"
    if word.startswith(STATE_VESSEL_EXPLODE_PREFIX):
        return "vessel-explode"
    if word.startswith(STATE_CUSTOM_EXPLOSION_PREFIX):
        return "burst-custom"
    if word in (STATE_BUILT_DECOUPLE, STATE_BUILT_JOINT_BREAK):
        return "decouple"
    if word in DUST_SLOT_STATES:
        return "dust"
    return None


def p9_press_failed(status: Any) -> bool:
    """A trigger that drew nothing or a raycast that hit nothing: the press gate counts the
    case as a dead press (a family over half of them is INVALID(parity-state-press))."""
    return status in (SETUP_BURST_NOT_TRIGGERED, SETUP_DUST_NO_STOCK_HIT)


# --- the burst entries ---------------------------------------------------------------

def burst_entries(sidecar: Optional[Dict]) -> List[Dict]:
    views = (burst_block(sidecar) or {}).get("views")
    return [v for v in views if isinstance(v, dict)] if isinstance(views, list) else []


def burst_expected_entries() -> List[Tuple[str, str, str]]:
    """The (route, view, layer) entries a burst case writes: every view and layer, event route."""
    return [(P9_ROUTE, v, layer) for v in BURST_VIEWS for layer in BURST_LAYERS]


def burst_entry_key(entry: Dict) -> FxEntryKey:
    return P9_ROUTE, str(entry.get("view")), str(entry.get("layer"))


def _peak_core(side: Any) -> int:
    v = _num(_d(side).get("peakCorePx"))
    return int(v) if v is not None else 0


def _side_drew(side: Any) -> bool:
    """Any bin of the side has an envelope pixel."""
    bins = _d(side).get("bins")
    return any((_num(_d(b).get("envelopePx")) or 0) > 0 for b in bins) if isinstance(bins, list) else False


def _sign(value: float) -> str:
    return "+" if value > 0 else "-"


def _f4(value: Optional[float]) -> str:
    return "-" if value is None else "%.4f" % value


def _finding_level(level: Optional[str]) -> Optional[str]:
    return VERDICT_FAIL if level == LEVEL_FAIL else (VERDICT_WARN if level == LEVEL_WARN else None)


def burst_findings(layer: Any, real: Any, ghost: Any, compare: Any) -> List[FxFinding]:
    """Every G.3 measure of one burst entry at or over its warn line, in BURST_MEASURES order;
    its fails are exactly PartParityBurstMetrics.FailingMeasures (``burst_failing_measures``).
    A layer one side lacks is its presence reason alone; where both largest cores are weak only
    presence is judged; the smoke layer is judged on ``smoke`` (its presence, its peak area);
    colour is read at the real peak bin and over the bins; brightness is warn-only."""
    c = _d(compare)
    rp, gp = _peak_core(real), _peak_core(ghost)
    presence = burst_presence_reason(str(layer), {"peakCorePx": rp}, {"peakCorePx": gp})
    weak = fx_both_cores_weak(rp, gp)
    found: List[FxFinding] = []

    def add(measure: str, level: Optional[str], text: str, side: str) -> None:
        level = _finding_level(level)
        if level is not None:
            found.append(FxFinding(measure, level, text, side))

    if layer == FX_LAYER_SMOKE:
        if presence is not None:
            return [FxFinding("smoke", VERDICT_FAIL, presence, presence)]
        area = _num(c.get("peakAreaRatio"))
        if not weak and area is not None:
            add("smoke", burst_measure_level("peak-area", area), "smoke=peak-area %.3f" % area,
                "smoke:peak-area" + _sign(area - 1.0))
        return found
    if presence is not None:
        return [FxFinding("presence", VERDICT_FAIL, presence, presence)]
    if weak:
        return []
    for measure, key, bins in (("onset", "onsetDeltaBins", True), ("peak-time", "peakTimeDeltaBins", True),
                               ("duration", "durationDelta", False), ("peak-area", "peakAreaRatio", False),
                               ("radius", "radiusRatio", False), ("centroid-offset", "centroidOffset", False)):
        v = _num(c.get(key))
        if v is None:
            continue
        if bins:
            text, side = "%s=%+dbins" % (measure, int(round(v))), measure + _sign(v)
        elif measure == "duration":
            text, side = "%s=%+.3f" % (measure, v), measure + _sign(v)
        elif measure == "centroid-offset":
            text, side = "%s=%.3f" % (measure, v), measure
        else:
            text, side = "%s=%.3f" % (measure, v), measure + _sign(v - 1.0)
        add(measure, burst_measure_level(measure, v), text, side)
    for scope, ck, hk in (("peak", "chromaDistance", "hueL1"), ("mean", "chromaDistanceMean", "hueL1Mean")):
        chroma, hue = _num(c.get(ck)), _num(c.get(hk))
        add("colour", burst_colour_level(chroma, hue),
            "colour=%s chroma %s hueL1 %s" % (scope, _f4(chroma), _f4(hue)), "colour:" + scope)
    bright = _num(c.get("brightnessRatio"))
    if bright is not None:
        add("brightness", burst_measure_level("brightness", bright), "brightness=%.3f" % bright,
            "brightness" + _sign(bright - 1.0))
    return found


def burst_entry_failing(entry: Dict) -> List[str]:
    """The measures one entry fails (BURST_MEASURES order), read from its findings."""
    failing = {f.measure for f in burst_findings(entry.get("layer"), entry.get("real"),
                                                  entry.get("ghost"), entry.get("compare"))
               if f.level == VERDICT_FAIL}
    return [m for m in BURST_MEASURES if m in failing]


def burst_split_half_disagreement(entry: Dict) -> Optional[str]:
    """PartParityBurstViewResult.SplitHalfDisagreement over the written halves: the real
    side's, else the ghost's, as ``<side> presence <reason>`` or ``<side> peakCorePx
    <even>/<odd>``; None when both sides' halves agree."""
    split = _d(entry.get("splitHalf"))
    even, odd = _d(split.get("even")), _d(split.get("odd"))
    layer = str(entry.get("layer"))
    for side in BURST_SIDE_KEYS:
        e, o = _peak_core(even.get(side)), _peak_core(odd.get(side))
        presence = burst_presence_reason(layer, {"peakCorePx": e}, {"peakCorePx": o})
        if presence is not None:
            return "%s presence %s" % (side, presence)
        larger = max(e, o)
        if larger > 0 and abs(e - o) > FX_SPLIT_HALF_PCT * larger:
            return "%s peakCorePx %d/%d" % (side, e, o)
    return None


def burst_entry_skipped(entry: Dict) -> bool:
    """Both largest cores weak and anything drawn: the entry's measures were skipped."""
    real, ghost = entry.get("real"), entry.get("ghost")
    return fx_both_cores_weak(_peak_core(real), _peak_core(ghost)) and (_side_drew(real) or _side_drew(ghost))


def burst_weak_core_flag(entry: Dict) -> Optional[str]:
    """E.4's weak-core flag over a burst entry's largest cores (``fx_weak_core_flag``'s rule):
    both weak with anything drawn, or one weak where presence does not decide."""
    real, ghost = entry.get("real"), entry.get("ghost")
    cores = (_peak_core(real), _peak_core(ghost))
    layer = str(entry.get("layer"))
    if fx_both_cores_weak(*cores):
        if not (_side_drew(real) or _side_drew(ghost)):
            return None
    elif min(cores) >= FX_PRESENCE_MIN_PX or burst_presence_reason(
            layer, {"peakCorePx": cores[0]}, {"peakCorePx": cores[1]}) is not None:
        return None
    return "%s:%s:%s:%s:real=%d,ghost=%d" % (
        (FLAG_BURST_WEAK_CORE, P9_ROUTE, entry.get("view"), layer) + cores)


def judge_burst_entry(entry: Dict, unsettled: Collection[FxEntryKey] = ()) -> FxEntryVerdict:
    """One burst entry: its findings, each fail held at ``warn`` when the entry's own trial
    halves disagree (the per-entry cap, G.4)."""
    key = burst_entry_key(entry)
    findings = tuple(burst_findings(entry.get("layer"), entry.get("real"), entry.get("ghost"),
                                    entry.get("compare")))
    if key in unsettled:
        findings = tuple(replace(f, level=VERDICT_WARN, capped=True) if f.level == VERDICT_FAIL else f
                         for f in findings)
    verdict = VERDICT_SKIPPED if not findings and burst_entry_skipped(entry) else VERDICT_PASS
    for f in findings:
        if _RANK[f.level] > _RANK[verdict]:
            verdict = f.level
    return FxEntryVerdict(key[0], key[1], key[2], verdict, findings, False)


# --- the schedule ----------------------------------------------------------------------

def _blast_problem(at: str, blast: Any) -> Optional[str]:
    if not isinstance(blast, dict):
        return "%s is not a blast" % at
    missing = [k for k in BURST_SCHEDULE_ENTRY_KEYS if k not in blast]
    if missing:
        return "%s: missing key(s) %s" % (at, ",".join(missing))
    if type(blast["index"]) is not int or type(blast["frame"]) is not int:
        return "%s: index=%s frame=%s" % (at, blast["index"], blast["frame"])
    if _num(blast["power"]) is None or _num(blast["t"]) is None or not _fx_numbers(blast["offsetM"], 3):
        return "%s: power=%s t=%s offsetM=%s" % (at, blast["power"], blast["t"], blast["offsetM"])
    if blast["prefab"] is not None and not isinstance(blast["prefab"], str):
        return "%s: prefab=%s" % (at, blast["prefab"])
    return None


def burst_schedule_problems(burst: Dict) -> List[str]:
    """The schedule's shape (every blast's keys and types) and its diff recomputed."""
    schedule = burst.get("schedule")
    if not isinstance(schedule, dict):
        return ["burst.schedule: block missing"]
    problems: List[str] = []
    for side in BURST_SIDE_KEYS:
        blasts = schedule.get(side)
        if not isinstance(blasts, list):
            problems.append("burst.schedule.%s=%s" % (side, blasts))
            continue
        problems.extend(p for i, b in enumerate(blasts)
                        for p in [_blast_problem("burst.schedule.%s[%d]" % (side, i), b)] if p)
    if problems:
        return problems
    got = burst_schedule_compare(schedule["real"], schedule["ghost"])
    recorded = burst.get("scheduleCompare")
    problems.extend(_missing_keys("burst.scheduleCompare", recorded, BURST_SCHEDULE_COMPARE_KEYS))
    if problems:
        return problems
    for key in BURST_SCHEDULE_COMPARE_KEYS:
        if isinstance(got[key], bool):
            if recorded[key] is not got[key]:
                problems.append("burst.scheduleCompare.%s:%s!=%s" % (key, recorded[key], got[key]))
        else:
            problems.extend(_burst_value_diffs("burst.scheduleCompare.%s" % key, recorded[key], got[key],
                                               key != "maxOffsetDeltaM"))
    return problems


def burst_schedule_judgement(burst: Dict) -> Tuple[Dict[str, Any], List[FxFinding]]:
    """The schedule of a burst case (G.3): its diff (``burst_schedule_compare``), whether it
    is judged (every family but the stand-ins'), and its findings: a count, prefab index or
    position more than 1 m off fails, a power off inside one index warns (the first pair of
    each kind is named). A malformed schedule has no findings (``burst_block_problems`` names it)."""
    family = burst.get("family")
    doc: Dict[str, Any] = {"judged": family not in BURST_SCHEDULE_REPORTED_FAMILIES, "level": None,
                           "realCount": None, "ghostCount": None}
    schedule = _d(burst.get("schedule"))
    real, ghost = schedule.get("real"), schedule.get("ghost")
    if not (isinstance(real, list) and isinstance(ghost, list)) or any(
            _blast_problem("", b) for b in list(real) + list(ghost)):
        return doc, []
    sc = burst_schedule_compare(real, ghost)
    doc.update({"level": sc["level"], "realCount": sc["realCount"], "ghostCount": sc["ghostCount"],
                "indexDiffers": sc["indexDiffers"], "powerDiffers": sc["powerDiffers"],
                "maxOffsetDeltaM": sc["maxOffsetDeltaM"]})
    t = BURST_THRESHOLDS
    found: List[FxFinding] = []
    if sc["countDiffers"]:
        found.append(FxFinding("schedule", VERDICT_FAIL, "schedule=count %d/%d" % (len(real), len(ghost)),
                               "schedule:count"))
    kinds = set()
    for i, (r, g) in enumerate(zip(real, ghost)):
        if r["index"] != g["index"]:
            if "index" not in kinds:
                found.append(FxFinding("schedule", VERDICT_FAIL, "schedule=index blast %d %d/%d"
                                       % (i, r["index"], g["index"]), "schedule:index"))
                kinds.add("index")
        elif abs(g["power"] - r["power"]) > t["burstSchedulePowerEpsilon"] and "power" not in kinds:
            found.append(FxFinding("schedule", VERDICT_WARN, "schedule=power blast %d %.4f/%.4f"
                                   % (i, r["power"], g["power"]), "schedule:power"))
            kinds.add("power")
        d = math.sqrt(sum((g["offsetM"][k] - r["offsetM"][k]) ** 2 for k in range(3)))
        if d > t["burstSchedulePositionToleranceM"] and "offset" not in kinds:
            found.append(FxFinding("schedule", VERDICT_FAIL, "schedule=offset blast %d %.3fm" % (i, d),
                                   "schedule:offset"))
            kinds.add("offset")
    return doc, found


# --- the judgement ------------------------------------------------------------------------

@dataclass(frozen=True)
class BurstJudgement:
    """The P9 half of one case (``kind`` burst or dust): ``verdict`` / ``reasons`` over its
    entries (each under the per-entry split-half cap), the schedule (a burst case), stock's
    raycast record (a dust case), the structural raise, the flags and the contradictions."""
    kind: str
    family: str
    verdict: str
    reasons: Tuple[str, ...]
    entries: Tuple[FxEntryVerdict, ...]
    unsettled: Tuple[str, ...]
    flags: Tuple[str, ...]
    structure: Dict[str, Any]
    schedule: Optional[Dict[str, Any]] = None
    raycast: Optional[Dict[str, Any]] = None

    @property
    def capped(self) -> bool:
        return any(f.capped for e in self.entries for f in e.findings)

    def to_dict(self) -> Dict[str, Any]:
        out = {"family": self.family, "verdict": self.verdict, "reasons": list(self.reasons),
               "entries": [e.to_dict() for e in self.entries], "unsettled": list(self.unsettled),
               "flags": list(self.flags), "structure": dict(self.structure)}
        if self.kind == "burst":
            out["schedule"] = self.schedule
        else:
            out["raycast"] = self.raycast
        return out


def _p9_structure(structure: Any) -> Tuple[List[str], List[str], bool]:
    """(missing, extra, measured) of a P9 block's ``structure`` (FX_STRUCTURE_KEYS)."""
    s = _d(structure)
    measured = all(isinstance(s.get(k), list) for k in ("fxMissingOnGhost", "fxExtraOnGhost"))
    return (_fx_rendered_assets(s.get("fxMissingOnGhost")), _fx_rendered_assets(s.get("fxExtraOnGhost")),
            measured)


def _p9_setup_fault(sidecar: Dict) -> bool:
    return is_setup_fault(_d(sidecar.get("setup")).get("status"))


def burst_contradictions(sidecar: Optional[Dict]) -> List[str]:
    """What a captured burst part case says against itself (the case is ``error``, the sweep
    INVALID(parity-instrument)): ``burst.family`` against its state word and the burst context
    (``air``); a case whose stock side is meant to draw (every state but ``joint-break``) that
    drew nothing on an ``ok`` setup: no envelope in any entry, no tagged effect
    (``trigger.realTagged``), or, for an FXMonger family, an empty real schedule. The C# side
    records that case ``burst-not-triggered``."""
    burst = burst_block(sidecar)
    if burst is None or _p9_setup_fault(sidecar):
        return []
    family, state = burst.get("family"), sidecar.get("state")
    problems: List[str] = []
    if built_family_for_state(state) != family or family not in BURST_FAMILIES:
        problems.append("burst.family=%s on a %s case" % (family, state))
    if sidecar.get("context") != CONTEXT_BURST:
        problems.append("burst case context=%s (the burst context is %s)" % (sidecar.get("context"), CONTEXT_BURST))
    if _TIEBREAK_RE.sub("", str(state)) not in BURST_DRAWS_NOTHING_STATES:
        drew = any(_side_drew(e.get("real")) for e in burst_entries(sidecar))
        trigger = burst.get("trigger")
        tagged = _num(trigger.get("realTagged")) if isinstance(trigger, dict) else None
        real = _d(burst.get("schedule")).get("real")
        blasts = len(real) if isinstance(real, list) else 0
        if not drew or tagged == 0 or (family in BURST_FXMONGER_FAMILIES and not blasts):
            problems.append("the real side drew nothing on an ok %s case (envelope=%s realTagged=%s "
                            "realBlasts=%d; the writer records %s)"
                            % (state, str(drew).lower(), tagged if tagged is None else int(tagged), blasts,
                               SETUP_BURST_NOT_TRIGGERED))
    return problems


def burst_flags(sidecar: Dict, unsettled: bool) -> Tuple[str, ...]:
    """The flags of a burst case, none of which fails it: the structure the writer did not
    measure, each entry's weak core, and the cap's ``burst-unsettled``."""
    burst = burst_block(sidecar) or {}
    out: List[str] = []
    if unsettled:
        out.append(CAP_BURST_UNSETTLED)
    if not _p9_setup_fault(sidecar):
        if not _p9_structure(burst.get("structure"))[2]:
            out.append(FLAG_BURST_STRUCTURE_NOT_MEASURED)
        for e in burst_entries(sidecar):
            weak = burst_weak_core_flag(e)
            if weak is not None and weak not in out:
                out.append(weak)
    return tuple(out)


def _p9_fold_flags(flags: Sequence[str], verdict: str, reasons: List[str]) -> str:
    for f in flags:
        if f.split(":", 1)[0] in P9_FLAGS_RAISE_TO_WARN:
            reasons.append("flag:%s" % f)
            if _RANK[VERDICT_WARN] > _RANK[verdict]:
                verdict = VERDICT_WARN
    return verdict


def judge_burst(sidecar: Dict) -> Optional[BurstJudgement]:
    """The burst half of a case (G.3, G.4), None without a ``burst`` block: the worst of its
    entries (each ``event:<view>:<layer>:<reason>``, an entry whose trial halves disagree
    capped at warn), its schedule (judged for every family but the stand-ins'), a rendered
    effect missing or extra on the ghost (``missing-burst:<key>`` / ``extra-burst:<key>``,
    fail), the flags that raise to warn; ``error`` for a lost entry or a contradiction."""
    burst = burst_block(sidecar)
    if burst is None:
        return None
    family = str(burst.get("family"))
    raw = burst_entries(sidecar)
    loose: Dict[FxEntryKey, str] = {}
    for e in raw:
        why = burst_split_half_disagreement(e)
        if why is not None:
            loose[burst_entry_key(e)] = why
    entries = tuple(judge_burst_entry(e, loose) for e in raw)
    verdict = VERDICT_PASS
    reasons: List[str] = []
    for j in entries:
        reasons.extend(fx_reason(j.route, j.view, j.layer, f.reason) for f in j.findings)
        if _RANK[j.verdict] > _RANK[verdict]:
            verdict = j.verdict
    schedule, found = burst_schedule_judgement(burst)
    schedule["findings"] = [{"level": f.level, "reason": f.reason} for f in found]
    if schedule["judged"]:
        for f in found:
            reasons.append(f.reason)
            if _RANK[f.level] > _RANK[verdict]:
                verdict = f.level
    missing, extra, _ = _p9_structure(burst.get("structure"))
    if missing or extra:
        reasons.extend("missing-burst:%s" % k for k in missing)
        reasons.extend("extra-burst:%s" % k for k in extra)
        verdict = VERDICT_FAIL
    have = {burst_entry_key(e) for e in raw}
    lost = [k for k in burst_expected_entries() if k not in have]
    if lost and not _p9_setup_fault(sidecar):
        reasons.insert(0, "burst-no-entries:%d lost, first %s:%s:%s" % ((len(lost),) + lost[0]))
        verdict = VERDICT_ERROR
    flags = burst_flags(sidecar, bool(loose))
    verdict = _p9_fold_flags(flags, verdict, reasons)
    contradictions = burst_contradictions(sidecar)
    if contradictions:
        reasons[:0] = contradictions
        verdict = VERDICT_ERROR
    if verdict == VERDICT_WARN and any(f.capped for e in entries for f in e.findings):
        reasons.append(REASON_BURST_UNSETTLED)
    return BurstJudgement("burst", family, verdict, tuple(reasons), entries,
                          tuple(fx_reason(*k, why) for k, why in loose.items()), flags,
                          {"missing": missing, "extra": extra}, schedule=schedule)


# --- the dust entries ----------------------------------------------------------------------

def dust_entries(sidecar: Optional[Dict]) -> List[Dict]:
    views = (dust_block(sidecar) or {}).get("views")
    return [v for v in views if isinstance(v, dict)] if isinstance(views, list) else []


def dust_expected_entries() -> List[Tuple[str, str, str]]:
    """The (route, view, layer) entries a dust case writes: every dust view, the dust and the
    flame layer, the event route."""
    return [(P9_ROUTE, v, layer) for v in DUST_VIEWS for layer in DUST_LAYERS]


def dust_raycast_surface(sidecar: Optional[Dict]) -> str:
    surface = _d((dust_block(sidecar) or {}).get("raycast")).get("surface")
    return surface if isinstance(surface, str) and surface else DUST_SURFACE_NONE


def _dust_finding(f: FxFinding, surface: str) -> FxFinding:
    """E.4's presence reasons in the dust words: ``dust-missing``, ``dust-extra:<surface>``."""
    if f.reason == FX_REASON_FX_MISSING:
        return replace(f, reason=DUST_REASON_MISSING)
    if f.reason == FX_REASON_FX_EXTRA:
        return replace(f, reason=dust_extra_reason(surface))
    return f


def judge_dust_entry(entry: Dict, surface: str, unsettled: Collection[FxEntryKey] = ()) -> FxEntryVerdict:
    """One dust-layer entry: E.4's findings (``judge_fx_entry`` with P8's split-half rule),
    only the dust measures (G.3; no direction, no core IoU), presence in the dust words."""
    j = judge_fx_entry(entry, False, unsettled=unsettled)
    findings = tuple(_dust_finding(f, surface) for f in j.findings if f.measure in DUST_MEASURES)
    verdict = VERDICT_SKIPPED if j.verdict == VERDICT_SKIPPED and not findings else VERDICT_PASS
    for f in findings:
        if _RANK[f.level] > _RANK[verdict]:
            verdict = f.level
    return replace(j, verdict=verdict, findings=findings)


def dust_failing(entry: Dict) -> List[str]:
    """The dust measures one dust-layer entry fails, DUST_MEASURES order (the evidence of a dust control)."""
    failing = set(fx_failing_measures(entry))
    return [m for m in DUST_MEASURES if m in failing]


def dust_contradictions(sidecar: Optional[Dict]) -> List[str]:
    """What a captured dust part case says against itself: ``dust.family`` against its state
    word and the ground context, and an ``ok`` case whose stock raycast never hit a surface
    (the writer records that ``dust-no-stock-hit``)."""
    dust = dust_block(sidecar)
    if dust is None or _p9_setup_fault(sidecar):
        return []
    problems: List[str] = []
    family, state = dust.get("family"), sidecar.get("state")
    if family not in DUST_FAMILIES or built_family_for_state(state) != family:
        problems.append("dust.family=%s on a %s case" % (family, state))
    if sidecar.get("context") != CONTEXT_GROUND:
        problems.append("dust case context=%s (the dust context is %s)" % (sidecar.get("context"), CONTEXT_GROUND))
    raycast = dust.get("raycast")
    hits = _num(raycast.get("hits")) if isinstance(raycast, dict) else None
    if not hits:
        problems.append("stock's raycast hits=%s on an ok %s case (the writer records %s)"
                        % (None if hits is None else int(hits), state, SETUP_DUST_NO_STOCK_HIT))
    return problems


def dust_flags(sidecar: Dict, unsettled: bool) -> Tuple[str, ...]:
    """The flags of a dust case: the tags its block implies (``fx-not-plateaued:<side>``,
    ``fx-framing-clamped``, report-only, as P8's), the structure not measured, each dust
    entry's weak core (E.4's flag) and the cap's ``fx-unsettled``."""
    dust = dust_block(sidecar) or {}
    out: List[str] = []
    plateau = _d(dust.get("plateau"))
    for side in FX_SIDES:
        block = plateau.get(side)
        if isinstance(block, dict) and block.get("settled") is False:
            out.append(TAG_FX_NOT_PLATEAUED_PREFIX + side)
    if _d(dust.get("framing")).get("clamped") is True:
        out.append(FLAG_FX_FRAMING_CLAMPED)
    if unsettled:
        out.append(CAP_FX_UNSETTLED)
    if not _p9_setup_fault(sidecar):
        if not _p9_structure(dust.get("structure"))[2]:
            out.append(FLAG_DUST_STRUCTURE_NOT_MEASURED)
        for e in dust_entries(sidecar):
            if e.get("layer") in DUST_JUDGED_LAYERS:
                weak = fx_weak_core_flag(e)
                if weak is not None and weak not in out:
                    out.append(weak)
    return tuple(out)


def judge_dust(sidecar: Dict) -> Optional[BurstJudgement]:
    """The dust half of a case (G.3), None without a ``dust`` block: the worst of its dust-layer
    entries (E.4's measures, the dust words, P8's split-half cap), then stock's raycast record:
    a ghost that draws dust where stock's raycast hit nothing or the pad fails
    ``dust-extra:<surface>``; a rendered effect missing or extra on the ghost
    (``missing-dust:<key>`` / ``extra-dust:<key>``) fails; the flags that raise to warn;
    ``error`` for a lost entry or a contradiction. The flame layer is not judged here (P8 does)."""
    dust = dust_block(sidecar)
    if dust is None:
        return None
    surface = dust_raycast_surface(sidecar)
    raw = [e for e in dust_entries(sidecar) if e.get("layer") in DUST_JUDGED_LAYERS]
    loose = fx_unsettled_entries(raw)
    entries = tuple(judge_dust_entry(e, surface, loose) for e in raw)
    verdict = VERDICT_PASS
    reasons: List[str] = []
    for j in entries:
        reasons.extend(fx_reason(j.route, j.view, j.layer, f.reason) for f in j.findings)
        if _RANK[j.verdict] > _RANK[verdict]:
            verdict = j.verdict
    extra_reason = dust_extra_reason(surface)
    if surface in DUST_NO_DUST_SURFACES and not any(r.endswith(":" + extra_reason) for r in reasons) \
            and any(_fx_count(e.get("ghost"), "corePx") >= FX_PRESENCE_MIN_PX for e in raw):
        reasons.append(extra_reason)
        verdict = VERDICT_FAIL
    missing, extra, _ = _p9_structure(dust.get("structure"))
    if missing or extra:
        reasons.extend("missing-dust:%s" % k for k in missing)
        reasons.extend("extra-dust:%s" % k for k in extra)
        verdict = VERDICT_FAIL
    have = {fx_entry_key(e) for e in dust_entries(sidecar)}
    lost = [k for k in dust_expected_entries() if k not in have]
    if lost and not _p9_setup_fault(sidecar):
        reasons.insert(0, "dust-no-entries:%d lost, first %s:%s:%s" % ((len(lost),) + lost[0]))
        verdict = VERDICT_ERROR
    flags = dust_flags(sidecar, bool(loose))
    verdict = _p9_fold_flags(flags, verdict, reasons)
    contradictions = dust_contradictions(sidecar)
    if contradictions:
        reasons[:0] = contradictions
        verdict = VERDICT_ERROR
    if verdict == VERDICT_WARN and any(f.capped for e in entries for f in e.findings):
        reasons.append(REASON_FX_UNSETTLED)
    raycast = _d(dust.get("raycast"))
    return BurstJudgement("dust", str(dust.get("family")), verdict, tuple(reasons), entries,
                          tuple(fx_reason(*k, why) for k, why in loose.items()), flags,
                          {"missing": missing, "extra": extra},
                          raycast={"surface": surface, "hits": raycast.get("hits"),
                                   "misses": raycast.get("misses"), "scaledFx": raycast.get("scaledFx")})


def judge_p9_case(sidecar: Dict) -> CaseVerdict:
    """A burst or dust case's CaseVerdict (``judge_burst`` / ``judge_dust``), ``error`` for a
    setup fault (``burst-not-triggered`` and ``dust-no-stock-hit`` included). The worst view is
    the first entry at the case's verdict; there are no body views, so no blob maxima."""
    case_id = str(sidecar.get("caseId") or "?")
    status = _d(sidecar.get("setup")).get("status")
    j = judge_burst(sidecar) if burst_block(sidecar) is not None else judge_dust(sidecar)
    verdict, reasons = j.verdict, list(j.reasons)
    if status is None or is_setup_fault(status):
        reasons.insert(0, "setup:%s" % (status or "missing"))
        verdict = VERDICT_ERROR
    worst = next(("%s:%s" % (e.view, e.layer) for e in j.entries
                  if e.verdict == verdict and verdict in (VERDICT_WARN, VERDICT_FAIL)), None)
    state = sidecar.get("state")
    return CaseVerdict(case_id, sidecar.get("part"), None, sidecar.get("source"), verdict,
                       tuple(reasons), worst, 0, None, 0, status,
                       state=state if is_state_case(state) else None, family=j.family,
                       context=sidecar.get("context"), burst=j)


# --- the block shapes and the recompute ----------------------------------------------------

def _burst_bin_problem(at: str, b: Any) -> Optional[str]:
    if not isinstance(b, dict):
        return "%s is not a bin" % at
    missing = [k for k in BURST_BIN_MEASURE_KEYS if k not in b]
    if missing:
        return "%s: missing key(s) %s" % (at, ",".join(missing))
    for k in BURST_EXACT_KEYS:
        if type(b[k]) is not int or b[k] < 0:
            return "%s.%s=%s" % (at, k, b[k])
    if not b["saturatedPx"] <= b["corePx"] <= b["envelopePx"]:
        return "%s: corePx=%d envelopePx=%d saturatedPx=%d" % (at, b["corePx"], b["envelopePx"], b["saturatedPx"])
    for key, count in (("coreCentroid", 2), ("meanColor", 3), ("chromaticity", 2), ("hueHistogram", FX_HUE_BINS)):
        if b[key] is not None and not _fx_numbers(b[key], count):
            return "%s.%s=%s" % (at, key, b[key])
    for key in ("radiusPx", "luminance"):
        if b[key] is not None and _num(b[key]) is None:
            return "%s.%s=%s" % (at, key, b[key])
    if b["hueHistogram"] is None:
        return "%s.hueHistogram=None" % at
    if (b["coreCentroid"] is None) != (b["corePx"] == 0):
        return "%s.coreCentroid=%s with a core of %d px" % (at, b["coreCentroid"], b["corePx"])
    return None


def _burst_sides_problems(at: str, block: Any, bins: Optional[int], source: Any, layer: str) -> List[str]:
    """A real / ghost / compare block (an entry or one of its halves): each side's keys and
    bins, its summary recomputed from its own bins, the compare recomputed from the sides."""
    problems = _missing_keys(at, block, ("real", "ghost", "compare"))
    if problems:
        return problems
    sides: Dict[str, Dict[str, Any]] = {}
    for name in BURST_SIDE_KEYS:
        side, sat = block[name], "%s.%s" % (at, name)
        missing = _missing_keys(sat, side, BURST_SIDE_MEASURE_KEYS)
        if missing:
            problems.extend(missing)
            continue
        got = side["bins"]
        if not isinstance(got, list) or (bins is not None and len(got) != bins):
            problems.append("%s.bins: %s entries, %s bins" % (sat, len(got) if isinstance(got, list) else got, bins))
            continue
        bad = [p for i, b in enumerate(got) for p in [_burst_bin_problem("%s.bins[%d]" % (sat, i), b)] if p]
        if bad:
            problems.extend(bad[:3])
            continue
        sides[name] = burst_measure_side(got)
        problems.extend(_burst_side_diffs(sat, side, sides[name]))
    if len(sides) < 2:
        return problems
    compare = block["compare"]
    missing = _missing_keys(at + ".compare", compare, BURST_COMPARE_KEYS)
    if missing:
        return problems + missing
    got = burst_compare(sides["real"], sides["ghost"], source, layer)
    for key in BURST_COMPARE_KEYS:
        problems.extend(_burst_value_diffs("%s.compare.%s" % (at, key), compare[key], got[key], False))
    return problems


def burst_block_problems(sidecar: Optional[Dict], control: bool = False) -> List[str]:
    """The shape of a ``burst`` block (G.2.1, X1's tables), run over every captured burst case,
    sampled or not: every key; the window, bins, bin length and trials the family plans; the
    sample counts; the atlas block; the trigger; the schedule and its diff recomputed; every
    expected entry exactly once with its source, sides, bins, summaries and compare recomputed
    from its own numbers (the pixels are the atlas recompute's); the halves the same way; the
    structure lists; and, on a part case, the contradictions (``burst_contradictions``)."""
    burst = burst_block(sidecar)
    if burst is None or _p9_setup_fault(sidecar):
        return []
    problems = _missing_keys("burst", burst, BURST_KEYS)
    if problems:
        return problems
    family = burst["family"]
    if family not in BURST_FAMILIES:
        problems.append("burst.family=%s" % family)
    window = burst_window_for(family)
    bins = burst_bin_count(window)
    trials = burst_trial_count(_d(sidecar).get("caseId"))
    if (_num(burst["windowS"]) != window or _num(burst["binS"]) != BURST_BIN_S
            or burst["bins"] != bins or type(burst["bins"]) is not int or burst["trials"] != trials):
        problems.append("burst windowS=%s binS=%s bins=%s trials=%s (the %s family plans %s, %s, %d, %d)"
                        % (burst["windowS"], burst["binS"], burst["bins"], burst["trials"], family,
                           window, BURST_BIN_S, bins, trials))
    samples = burst["samples"]
    for side in BURST_SIDE_KEYS:
        n_of = _d(samples).get(side)
        if not (isinstance(n_of, list) and len(n_of) == bins
                and all(type(n) is int and 0 <= n <= FX_MAX_SAMPLES for n in n_of)):
            problems.append("burst.samples.%s=%s" % (side, n_of))
    meta = burst["atlas"]
    problems.extend(_missing_keys("burst.atlas", meta, BURST_ATLAS_KEYS))
    if isinstance(meta, dict) and not problems:
        if (list(meta.get("rows") or []) != list(BURST_ATLAS_ROWS) or list(meta.get("views") or []) != list(BURST_VIEWS)
                or meta.get("bins") != bins or type(meta.get("tile")) is not int or meta["tile"] <= 0):
            problems.append("burst.atlas rows=%s views=%s bins=%s tile=%s"
                            % (meta.get("rows"), meta.get("views"), meta.get("bins"), meta.get("tile")))
    trigger = burst["trigger"]
    if trigger is not None:
        missing = _missing_keys("burst.trigger", trigger, BURST_TRIGGER_KEYS)
        problems.extend(missing)
        if not missing and not (all(type(trigger[k]) is int and trigger[k] >= 0 for k in ("frame", "realTagged", "ghostTagged"))
                                and _num(trigger["ut"]) is not None
                                and (trigger["ghostEvent"] is None or isinstance(trigger["ghostEvent"], str))):
            problems.append("burst.trigger=%s" % trigger)
    problems.extend(burst_schedule_problems(burst))
    structure = burst["structure"]
    if structure is not None:
        problems.extend(_missing_keys("burst.structure", structure, FX_STRUCTURE_KEYS))
        for key in FX_STRUCTURE_KEYS if isinstance(structure, dict) else ():
            if structure.get(key) is not None and not isinstance(structure[key], list):
                problems.append("burst.structure.%s=%s" % (key, structure[key]))
    views = burst["views"]
    if not (isinstance(views, list) and all(isinstance(v, dict) for v in views)):
        problems.append("burst.views is not a list of entries")
    tile = _d(meta).get("tile")
    seen: Dict[FxEntryKey, int] = {}
    for e in burst_entries(sidecar):
        key = burst_entry_key(e)
        seen[key] = seen.get(key, 0) + 1
        at = "burst:%s:%s" % key[1:]
        missing = _missing_keys(at, e, BURST_VIEW_KEYS)
        if missing:
            problems.extend(missing)
            continue
        if key[1] not in BURST_VIEWS or key[2] not in BURST_LAYERS:
            problems.append("%s: not a known view and layer" % at)
            continue
        if type(tile) is not int or e["width"] != tile or e["height"] != tile:
            problems.append("%s: size %sx%s, tile %s" % (at, e["width"], e["height"], tile))
        source = e["source"]
        missing = _missing_keys(at + ".source", source, BURST_SOURCE_KEYS)
        if missing:
            problems.extend(missing)
            continue
        for k in ("realPx", "ghostPx"):
            if source[k] is not None and not _fx_numbers(source[k], 2):
                problems.append("%s.source.%s=%s" % (at, k, source[k]))
        if source["diameterPx"] is not None and _num(source["diameterPx"]) is None:
            problems.append("%s.source.diameterPx=%s" % (at, source["diameterPx"]))
        problems.extend(_burst_sides_problems(at, e, bins, source, key[2]))
        split = e["splitHalf"]
        missing = _missing_keys(at + ".splitHalf", split, FX_SPLIT_HALF_KEYS)
        if missing:
            problems.extend(missing)
            continue
        for half in FX_SPLIT_HALF_KEYS:
            hat = "%s.splitHalf.%s" % (at, half)
            block = split[half]
            missing = _missing_keys(hat, block, BURST_HALF_KEYS)
            if missing:
                problems.extend(missing)
                continue
            problems.extend(_burst_sides_problems(hat, block, bins, source, key[2]))
    lost = ["%s:%s" % k[1:] for k in burst_expected_entries() if k not in seen]
    if lost:
        problems.append("burst.views lacks %d entr(ies): %s" % (len(lost), ", ".join(lost[:3])))
    twice = sorted("%s:%s" % k[1:] for k, c in seen.items() if c > 1)
    if twice:
        problems.append("burst.views repeats %s" % ", ".join(twice[:3]))
    if not control:
        problems.extend(burst_contradictions(sidecar))
    return problems


def dust_block_problems(sidecar: Optional[Dict], control: bool = False) -> List[str]:
    """The shape of a ``dust`` block, run over every captured dust case: every key, the
    family, the slot surface, the sample count, the atlas block (FX_ATLAS_KEYS, rows
    DUST_ATLAS_ROWS, columns DUST_VIEWS), stock's raycast record (its keys, surface, counts and
    samples agreeing), every expected entry exactly once in E.4's entry shape (FX_VIEW_KEYS,
    the event route, an axis on every side view, the measures where PartParityFxMetrics
    defines them, the compare recomputed from the sides), the halves, the structure lists and,
    on a part case, the contradictions."""
    dust = dust_block(sidecar)
    if dust is None or _p9_setup_fault(sidecar):
        return []
    problems = _missing_keys("dust", dust, DUST_KEYS)
    if problems:
        return problems
    if dust["family"] not in DUST_FAMILIES:
        problems.append("dust.family=%s" % dust["family"])
    if dust["surface"] not in (SURFACE_SLOT_TERRAIN, SURFACE_SLOT_WATER):
        problems.append("dust.surface=%s" % dust["surface"])
    n = dust["samples"]
    if type(n) is not int or not 0 < n <= FX_MAX_SAMPLES:
        problems.append("dust.samples=%s" % n)
        n = None
    meta = dust["atlas"]
    missing = _missing_keys("dust.atlas", meta, FX_ATLAS_KEYS)
    problems.extend(missing)
    if not missing and (list(meta.get("rows") or []) != list(DUST_ATLAS_ROWS)
                        or list(meta.get("cols") or []) != list(DUST_VIEWS)
                        or type(meta.get("tile")) is not int or meta["tile"] <= 0):
        problems.append("dust.atlas rows=%s cols=%s tile=%s" % (meta.get("rows"), meta.get("cols"), meta.get("tile")))
    raycast = dust["raycast"]
    missing = _missing_keys("dust.raycast", raycast, DUST_RAYCAST_KEYS)
    problems.extend(missing)
    if not missing:
        hits, misses, rs = raycast["hits"], raycast["misses"], raycast["samples"]
        if raycast["surface"] not in DUST_SURFACES:
            problems.append("dust.raycast.surface=%s" % raycast["surface"])
        if type(hits) is not int or type(misses) is not int or hits < 0 or misses < 0:
            problems.append("dust.raycast hits=%s misses=%s" % (hits, misses))
        elif (hits == 0) != (raycast["surface"] == DUST_SURFACE_NONE):
            problems.append("dust.raycast hits=%d surface=%s" % (hits, raycast["surface"]))
        if not isinstance(rs, list) or any(_missing_keys("", s, DUST_RAYCAST_SAMPLE_KEYS) for s in rs):
            problems.append("dust.raycast.samples=%s" % (rs if not isinstance(rs, list) else "malformed"))
        elif type(hits) is int and type(misses) is int and (
                len(rs) != hits + misses or sum(1 for s in rs if s.get("hit") is True) != hits):
            problems.append("dust.raycast hits=%s misses=%s over %d sample(s)" % (hits, misses, len(rs)))
    structure = dust["structure"]
    if structure is not None:
        problems.extend(_missing_keys("dust.structure", structure, FX_STRUCTURE_KEYS))
    views = dust["views"]
    if not (isinstance(views, list) and all(isinstance(v, dict) for v in views)):
        problems.append("dust.views is not a list of entries")
    tile = _d(meta).get("tile")
    seen: Dict[FxEntryKey, int] = {}
    for e in dust_entries(sidecar):
        key = fx_entry_key(e)
        seen[key] = seen.get(key, 0) + 1
        at = "dust:%s:%s:%s" % key
        missing = _missing_keys(at, e, FX_VIEW_KEYS)
        if missing:
            problems.extend(missing)
            continue
        if key[0] != P9_ROUTE or key[1] not in DUST_VIEWS or key[2] not in DUST_LAYERS:
            problems.append("%s: not a known route, view and layer" % at)
            continue
        if type(tile) is not int or e["width"] != tile or e["height"] != tile:
            problems.append("%s: size %sx%s, tile %s" % (at, e["width"], e["height"], tile))
        bad_axis = _fx_axis_problem(e["view"], e["axis"], True)
        if bad_axis is not None:
            problems.append("%s: %s" % (at, bad_axis))
            continue
        problems.extend(_fx_measure_problems(at, e["view"], e["axis"], e, e["width"]))
        problems.extend(_fx_half_problems(at + ".splitHalf", e, n))
    lost = ["%s:%s:%s" % k for k in dust_expected_entries() if k not in seen]
    if lost:
        problems.append("dust.views lacks %d entr(ies): %s" % (len(lost), ", ".join(lost[:3])))
    twice = sorted("%s:%s:%s" % k for k, c in seen.items() if c > 1)
    if twice:
        problems.append("dust.views repeats %s" % ", ".join(twice[:3]))
    if not control:
        problems.extend(dust_contradictions(sidecar))
    return problems


def recompute_dust_case(sidecar: Dict, atlas: Tuple[int, int, int, bytes]) -> List[str]:
    """Recompute every ``dust.views[]`` entry from the decoded dust atlas (E.4's tile measures,
    ``dust-top`` as the axis view) and return the differences with the sidecar; an atlas whose
    layout does not match ``dust.atlas`` is itself a difference."""
    width, height, bpp, pixels = atlas
    dust = dust_block(sidecar) or {}
    meta = _d(dust.get("atlas"))
    tile, n = meta.get("tile"), dust.get("samples")
    if type(tile) is not int or tile <= 0:
        return ["dust atlas block unusable: tile=%s" % tile]
    if type(n) is not int or not 0 < n <= FX_MAX_SAMPLES:
        return ["dust.samples=%s" % n]
    rows, cols = list(DUST_ATLAS_ROWS), list(DUST_VIEWS)
    if list(meta.get("rows") or []) != rows or list(meta.get("cols") or []) != cols:
        return ["dust atlas rows=%s cols=%s (expected %s, %s)" % (meta.get("rows"), meta.get("cols"), rows, cols)]
    if width != tile * len(cols) or height != tile * len(rows):
        return ["dust atlas size %dx%d != %d cols x %d rows of %d px" % (width, height, len(cols), len(rows), tile)]
    if bpp != 4:
        return ["dust atlas is not RGBA (bytes per pixel %d)" % bpp]
    diffs: List[str] = []
    for e in dust_entries(sidecar):
        view, layer, axis = e.get("view"), e.get("layer"), e.get("axis")
        at = fx_reason(str(e.get("route")), str(view), str(layer), "")
        if view not in cols or layer not in DUST_LAYERS:
            diffs.append("%s not in the dust atlas" % at)
            continue
        if e.get("width") != tile or e.get("height") != tile:
            diffs.append("%ssize:%sx%s!=%d" % (at, e.get("width"), e.get("height"), tile))
            continue
        tiles = {}
        for side in BURST_SIDE_KEYS:
            t = fx_measure_tile(pixels, width, cols.index(view) * tile, rows.index("%s-%s" % (side, layer)) * tile,
                                tile, n, view, axis)
            diffs.extend("%s-%s/%s: %s" % (side, layer, view, p) for p in t.problems)
            tiles[side] = t
            rec = _d(e.get(side))
            for key in FX_SIDE_MEASURE_KEYS:
                diffs.extend(_fx_value_diffs("%s%s.%s" % (at, side, key), rec.get(key), t.measures[key],
                                             key in FX_EXACT_KEYS))
        rec = _d(e.get("compare"))
        for key, value in fx_compare(view, axis, tiles["real"], tiles["ghost"]).items():
            diffs.extend(_fx_value_diffs("%scompare.%s" % (at, key), rec.get(key), value, False))
    return diffs


def p9_atlas_file(sidecar: Optional[Dict]) -> Optional[str]:
    """The burst or dust atlas a P9 case names, or None."""
    block = burst_block(sidecar) or dust_block(sidecar) or {}
    name = _d(block.get("atlas")).get("file")
    return name if isinstance(name, str) and name else None


def p9_sidecar_incomplete(sidecar: Dict, atlases: Optional[Collection[str]]) -> Optional[str]:
    """Completeness of a captured burst or dust case: its entries, and its atlas harvested."""
    if not (burst_entries(sidecar) or dust_entries(sidecar)):
        return "no-%s-views" % ("burst" if burst_block(sidecar) is not None else "dust")
    if atlases is not None:
        name = p9_atlas_file(sidecar)
        if name is None:
            return "no-p9-atlas"
        if name not in atlases:
            return "p9-atlas-missing:%s" % name
    return None


def p9_recompute(sidecars: Dict[str, Optional[Dict]], atlases: Collection[str],
                 part_ids: Sequence[str], control_ids: Sequence[str], run_id: str,
                 read_png: Optional["PngReader"],
                 atlas_path: Callable[[str], str]) -> Tuple[List[str], List[str]]:
    """The P9 half of the instrument check: every captured burst or dust case has its block
    shape checked; every control with a P9 atlas and the seeded sample of the part cases with
    one are recomputed from it. Returns (``<caseId>.burst`` / ``.dust`` ids recomputed, mismatches)."""
    controls = set(control_ids)
    mismatches: List[str] = []
    for cid in list(part_ids) + list(control_ids):
        side = sidecars.get(cid)
        problems = burst_block_problems(side, cid in controls) + dust_block_problems(side, cid in controls)
        mismatches.extend("%s %s" % (cid, p) for p in problems)
    if read_png is None:
        return [], mismatches

    def file_of(cid: str) -> Optional[str]:
        name = p9_atlas_file(sidecars.get(cid))
        return name if name in atlases else None

    ids = [c for c in control_ids if file_of(c)]
    ids += select_recompute_sample([c for c in part_ids if file_of(c)], run_id)
    out: List[str] = []
    for cid in ids:
        side = sidecars[cid]
        burst = burst_block(side) is not None
        try:
            atlas = read_png(atlas_path(file_of(cid)))
            diffs = recompute_burst_case(side, atlas) if burst else recompute_dust_case(side, atlas)
        except Exception as exc:  # noqa: BLE001 - an unreadable atlas is the finding
            diffs = ["p9 atlas unreadable (%s: %s)" % (type(exc).__name__, exc)]
        mismatches.extend("%s %s" % (cid, d) for d in diffs)
        out.append(cid + (BURST_RECOMPUTE_ID_SUFFIX if burst else DUST_RECOMPUTE_ID_SUFFIX))
    return out, mismatches


def p9_run_problems(manifest: Dict, sidecars: Dict[str, Optional[Dict]]) -> List[str]:
    """Writer cross-checks of a burst or dust run: a ``burst`` block outside a burst run (or a
    ``dust`` one outside a dust run), a captured case of such a run without its block, and a
    manifest row whose family is not the block's."""
    settings = manifest.get("settings") if isinstance(manifest.get("settings"), dict) else {}
    runs = {"burst": is_burst_run(settings), "dust": is_dust_run(settings)}
    problems: List[str] = []
    for entry in manifest.get("cases") or []:
        cid = entry.get("caseId") if isinstance(entry, dict) else None
        side = sidecars.get(cid) if isinstance(cid, str) else None
        if not isinstance(side, dict) or cid in ALL_CONTROL_IDS:
            continue
        for kind, block in (("burst", burst_block(side)), ("dust", dust_block(side))):
            if block is not None and not runs[kind]:
                problems.append("%s carries a %s block but settings fx=%s contexts=%s are not a %s run"
                                % (cid, kind, _setting(settings, SETTING_FX),
                                   _setting(settings, SETTING_CONTEXTS), kind))
            elif runs[kind] and block is None and not _p9_setup_fault(side):
                problems.append("%s has no %s block in an fx=%s run" % (cid, kind, _setting(settings, SETTING_FX)))
            if block is not None and entry.get("family") is not None and entry.get("family") != block.get("family"):
                problems.append("%s row family=%s %s.family=%s" % (cid, entry.get("family"), kind, block.get("family")))
    return problems


# --- the controls (G.4, PartParityFxRules.JudgeBurstControl / JudgeDustControl) ------------

def burst_control_evidence(sidecar: Dict) -> Dict[str, Any]:
    """PartParityBurstControlEvidence read from a control's sidecar: the measures any entry
    fails (``burst_entry_failing``) and ``schedule`` at its fail level, whether every bin and
    layer of both sides drew nothing, the schedule's counts and whether its index differs;
    plus the real flame's largest core (the Python judge's own floor)."""
    burst = burst_block(sidecar) or {}
    failing: set = set()
    entries = burst_entries(sidecar)
    for e in entries:
        failing.update(burst_entry_failing(e))
    schedule = _d(burst.get("schedule"))
    real, ghost = schedule.get("real"), schedule.get("ghost")
    ok = isinstance(real, list) and isinstance(ghost, list) and not any(
        _blast_problem("", b) for b in list(real) + list(ghost))
    sc = burst_schedule_compare(real, ghost) if ok else None
    if sc is not None and sc["level"] == LEVEL_FAIL:
        failing.add("schedule")
    return {"failing": failing,
            "allCoverageZero": bool(entries) and not any(_side_drew(e.get(s)) for e in entries for s in BURST_SIDE_KEYS),
            "realBlasts": sc["realCount"] if sc else 0, "ghostBlasts": sc["ghostCount"] if sc else 0,
            "indexDiffers": bool(sc and sc["indexDiffers"]),
            "realFlameCore": max((_peak_core(e.get("real")) for e in entries if e.get("layer") == FX_LAYER_FLAME),
                                 default=0)}


def _ordered(order: Sequence[str], names: Collection[str]) -> str:
    return ",".join(m for m in order if m in names)


def _require(cond: bool, why: str) -> Tuple[str, str]:
    return (CONTROLS_OK, "") if cond else (CONTROLS_BAD, why)


def _require_measures(failing: Collection[str], must_fail: Sequence[str], must_pass: Sequence[str]) -> Tuple[str, str]:
    for m in must_fail:
        if m not in failing:
            return CONTROLS_BAD, "%s passes" % m
    for m in must_pass:
        if m in failing:
            return CONTROLS_BAD, "%s fails" % m
    return CONTROLS_OK, ""


def judge_burst_control(cid: str, sidecar: Optional[Dict]) -> Tuple[str, str]:
    """``PartParityFxRules.JudgeBurstControl`` over a control's sidecar, each detail worded as
    the C# writes it. Stricter in one way, as ``judge_fx_control``: a control other than
    ``ctl-burst-empty`` whose real flame has no core proves nothing (``no real core``)."""
    if not isinstance(sidecar, dict):
        return CONTROLS_BAD, "no sidecar"
    status = _d(sidecar.get("setup")).get("status")
    if is_setup_fault(status):
        return CONTROLS_BAD, "setup %s" % (status or "<none>")
    if burst_block(sidecar) is None:
        return CONTROLS_BAD, "no burst block"
    ev = burst_control_evidence(sidecar)
    f = ev["failing"]
    if cid == CONTROL_IDS_BURST[0]:  # ctl-burst-empty
        return _require(ev["allCoverageZero"], "a bin is covered")
    if cid not in CONTROL_IDS_BURST:
        return CONTROLS_BAD, "not a burst control: %s" % (cid or "<none>")
    if ev["realFlameCore"] < FX_PRESENCE_MIN_PX:
        return CONTROLS_BAD, "no real core"
    if cid == "ctl-burst-real-vs-real":
        return _require(not f, "fails " + _ordered(BURST_MEASURES, f))
    if cid == "ctl-burst-off":
        if "presence" not in f:
            return CONTROLS_BAD, "presence passes"
        return _require(ev["realBlasts"] == 1 and ev["ghostBlasts"] == 0,
                        "the schedule reads %d against %d" % (ev["realBlasts"], ev["ghostBlasts"]))
    if cid == "ctl-burst-late":
        return _require_measures(f, ("onset",), ("peak-area", "colour"))
    if cid == "ctl-burst-power":
        if "schedule" not in f or not ev["indexDiffers"]:
            return CONTROLS_BAD, "the schedule index matches"
        return _require("peak-area" in f or "radius" in f, "peak area and radius pass")
    if cid == "ctl-burst-shift":
        return _require_measures(f, ("centroid-offset",), ("peak-area", "colour"))
    if cid == "ctl-burst-hue":
        if "colour" not in f:
            return CONTROLS_BAD, "colour passes"
        return _require(len(f) == 1, "fails " + _ordered(BURST_MEASURES, f))
    return CONTROLS_BAD, "not a burst control: %s" % cid


def dust_control_evidence(sidecar: Dict) -> Dict[str, Any]:
    """PartParityDustControlEvidence read from a control's sidecar: the dust measures the dust
    entries fail, the measures the flame entries fail, stock's raycast hit, each side's dust
    covered; plus the real dust's largest core (the Python judge's own floor)."""
    dust_fail: set = set()
    flame_fail: set = set()
    real_cov = ghost_cov = False
    core = 0
    for e in dust_entries(sidecar):
        if e.get("route") != P9_ROUTE:
            continue
        if e.get("layer") == LAYER_DUST:
            dust_fail.update(dust_failing(e))
            real_cov = real_cov or _fx_count(e.get("real"), "envelopePx") > 0
            ghost_cov = ghost_cov or _fx_count(e.get("ghost"), "envelopePx") > 0
            core = max(core, _fx_count(e.get("real"), "corePx"))
        elif e.get("layer") == FX_LAYER_FLAME:
            flame_fail.update(fx_failing_measures(e))
    raycast = _d((dust_block(sidecar) or {}).get("raycast"))
    return {"dustFailing": dust_fail, "flameFailing": flame_fail,
            "stockRaycastHit": (_num(raycast.get("hits")) or 0) > 0,
            "realDustCovered": real_cov, "ghostDustCovered": ghost_cov, "realDustCore": core}


def judge_dust_control(cid: str, sidecar: Optional[Dict]) -> Tuple[str, str]:
    """``PartParityFxRules.JudgeDustControl`` over a control's sidecar, each detail worded as
    the C# writes it: ``ok``, ``bad``, or for ``ctl-dust-above-reach`` ``n/a`` while
    DUST_ABOVE_REACH_GHOST_JUDGED is false and the ghost draws dust where stock missed.
    Stricter in one way: the real-vs-real and off controls need a real dust core."""
    if not isinstance(sidecar, dict):
        return CONTROLS_BAD, "no sidecar"
    if cid not in CONTROL_IDS_DUST:
        return CONTROLS_BAD, "not a dust control: %s" % (cid or "<none>")
    status = _d(sidecar.get("setup")).get("status")
    above = cid == CONTROL_IDS_DUST[2]
    if is_setup_fault(status) and not (above and status == SETUP_DUST_NO_STOCK_HIT):
        return CONTROLS_BAD, "setup %s" % (status or "<none>")
    if dust_block(sidecar) is None:
        return CONTROLS_BAD, "no dust block"
    ev = dust_control_evidence(sidecar)
    if above:
        if ev["stockRaycastHit"] or ev["realDustCovered"]:
            return CONTROLS_BAD, "stock drew dust past its reach"
        if not ev["ghostDustCovered"]:
            return CONTROLS_OK, ""
        if not DUST_ABOVE_REACH_GHOST_JUDGED:
            return CONTROLS_NOT_APPLICABLE, "the ghost draws dust past stock's reach (G.8 item 3)"
        return CONTROLS_BAD, "the ghost draws dust past stock's reach"
    if ev["realDustCore"] < FX_PRESENCE_MIN_PX:
        return CONTROLS_BAD, "no real dust core"
    if cid == CONTROL_IDS_DUST[0]:  # ctl-dust-real-vs-real
        return _require(not ev["dustFailing"], "fails " + _ordered(DUST_MEASURES, ev["dustFailing"]))
    if "presence" not in ev["dustFailing"]:
        return CONTROLS_BAD, "dust presence passes"
    return _require(not ev["flameFailing"], "the flame layer fails " + _ordered(DUST_MEASURES, ev["flameFailing"]))


def judge_p9_control(cid: str, sidecar: Optional[Dict]) -> Tuple[str, str]:
    """A burst or dust run's control re-judged from its sidecar (G.4)."""
    if cid in CONTROL_IDS_DUST:
        return judge_dust_control(cid, sidecar)
    return judge_burst_control(cid, sidecar)


# --- the documents and the gate -----------------------------------------------------------

def p9_case_counts(cases: Iterable["CaseVerdict"]) -> Optional[Dict[str, Any]]:
    """The verdicts document's ``burst`` section: the burst and dust cases' verdicts per
    family, the cases per flag kind and the lines; None when the sweep has none."""
    judged = [c for c in cases if c.burst is not None]
    if not judged:
        return None
    families: Dict[str, Dict[str, int]] = {}
    flags: Dict[str, int] = {}
    kinds = {k: 0 for k in P9_KINDS}
    for c in judged:
        kinds[c.burst.kind] = kinds.get(c.burst.kind, 0) + 1
        fam = families.setdefault(str(c.burst.family), {v: 0 for v in VERDICTS})
        fam[c.verdict] = fam.get(c.verdict, 0) + 1
        for kind in sorted({f.split(":", 1)[0] for f in c.burst.flags}):
            flags[kind] = flags.get(kind, 0) + 1
    return {"cases": len(judged), "kinds": kinds, "families": dict(sorted(families.items())),
            "flags": dict(sorted(flags.items())), "thresholds": dict(BURST_THRESHOLDS)}


def p9_summary(cases: Iterable["CaseVerdict"]) -> str:
    """`` burst=<n> dust=<n>`` on a P9 sweep's summary line, empty otherwise."""
    counts = p9_case_counts(cases)
    if counts is None:
        return ""
    return " burst=%d dust=%d" % (counts["kinds"]["burst"], counts["kinds"]["dust"])


def p9_fail_reasons(verdict: "CaseVerdict") -> List["FailReason"]:
    """The fail-level findings of a burst or dust case for the gate: one per entry and measure
    over its fail line (group ``burst:<measure>`` / ``dust:<measure>``), the schedule's, the
    raycast's ``dust-extra`` and each structure one; empty for any other case."""
    j = verdict.burst
    if j is None or j.verdict != VERDICT_FAIL:
        return []
    group = GROUP_BURST_PREFIX if j.kind == "burst" else GROUP_DUST_PREFIX
    out: List[FailReason] = []
    for e in j.entries:
        for f in e.findings:
            if f.level == VERDICT_FAIL:
                out.append(FailReason(fx_reason(e.route, e.view, e.layer, f.reason), group + f.measure,
                                      view_key(e.view, e.route), False))
    if j.schedule and j.schedule.get("judged"):
        out.extend(FailReason(f["reason"], group + "schedule", None, False)
                   for f in j.schedule.get("findings") or [] if f["level"] == VERDICT_FAIL)
    for r in j.reasons:
        if r.startswith(DUST_REASON_EXTRA_PREFIX):
            out.append(FailReason(r, group + "raycast", None, False))
    for side in ("missing", "extra"):
        out.extend(FailReason("%s-%s:%s" % (side, j.kind, k), group + "structure", None, False)
                   for k in j.structure.get(side) or [])
    return out
