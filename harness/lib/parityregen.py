"""Pure decisions behind ``tools/parity_regen.py``: the part ghost parity module's one-command
regenerate, view and media inventory (``harness/partparity/README.md``).

Nothing here reads a file, runs a process or looks at a clock. The shell hands in parsed specs,
directory listings and byte counts, and gets back plans, argv lists and report lines.

What it decides:

* ``parity_lanes`` - every committed lane tagged ``part-parity`` (the sweep lanes PP-*, and the
  picture lane FXC-1), with its install profile, its sweep labels, armed or report-only, what
  each label regenerates (read from the step args) and a wall-time estimate (the lane's last
  measured wall in ``coverage/duration.json``, else its p50, else its ``budgetSeconds``).
* ``runner_argv`` / ``provision_argv`` - the existing runners' command lines; flying is
  ``tools/parallel_runner.py``'s, provisioning ``provision/provision.py``'s.
* ``parse_partparity_dir`` / ``pick_newest_sweeps`` - which harvested sweep
  (``results/<runId>_partparity/<label>/``) a profile's viewer site is built from: per label the
  newest run of the lane that owns the label, a complete sweep preferred.
* ``viewer_argv`` / ``baseline_check_argv`` - ``part_parity_view.py`` and
  ``part_parity_baseline.py check`` over those sweeps.
* ``media_*`` - the read-only inventory: what kind of bytes sit where, which lane regenerates
  them and whether they are safe to delete. Nothing in this module or its shell deletes.

Stdlib only.
"""

from __future__ import annotations

import re
from dataclasses import dataclass
from typing import Any, Dict, Iterable, List, Optional, Sequence, Tuple

import partparity

PARITY_TAG = "part-parity"
# A local or throwaway spec (never committed) carries this tag and is never planned.
LOCAL_TAG = "local"
SWEEP_VERB = partparity.SWEEP_VERB

# Profile order of every report and of `run`: stock first (the armed baselines), then the
# modded installs.
PROFILE_ORDER: Tuple[str, ...] = ("stock-minimal", "modded-compat", "modded-restock",
                                  "modded-realchute", "modded-parts",
                                  "modded-planes", "modded-rockets", "modded-bluedog",
                                  "modded-procedural", "modded-nertea",
                                  "modded-b9aero", "modded-stations", "modded-usi",
                                  "modded-sterling", "modded-raidernick", "modded-starship",
                                  "modded-realplume", "modded-ferram", "modded-avalanche", "modded-paint",
                                  "modded-pbr", "modded-kiu", "modded-wheels", "modded-sunkworks")

KIND_SWEEP = "sweep"        # PartParitySweep labels, harvested into <runId>_partparity/
KIND_PICTURES = "pictures"  # screenshots into <runId>_shots/ (FXC-1)

EST_SOURCE_LAST = "last measured"
EST_SOURCE_P50 = "p50"
EST_SOURCE_BUDGET = "budget"

RESULTS_PARTPARITY_SUFFIX = "_partparity"   # hlib.PARTPARITY_RESULTS_DIR_SUFFIX
RESULTS_SHOTS_SUFFIX = "_shots"
ARCHIVE_PARTPARITY_SUBDIR = "partparity"    # hlib.PARTPARITY_ARCHIVE_SUBDIR
INSTANCE_PARTPARITY_DIR = "parsek-partparity"  # hlib.PARTPARITY_INSTANCE_ROOT
MANIFEST_FILE = "manifest.json"

# <umbrella>/logs/partparity/current/<profile>/: the fixed home of each profile's site.
SITE_ROOT_PARTS: Tuple[str, ...] = ("logs", "partparity", "current")

_STAMP_RE = re.compile(r"^(\d{4}-\d{2}-\d{2}_\d{4})_(.+)$")
_ATTEMPT_RE = re.compile(r"_a(\d+)$")
_ORDINAL_RE = re.compile(r"_run(\d+)$")
_RUN_NAME_SAFE_RE = re.compile(r"[^A-Za-z0-9._-]")

IMAGE_SUFFIXES: Tuple[str, ...] = (".png", ".apng", ".gif", ".jpg", ".jpeg")
SIDECAR_SUFFIX = ".part.json"


# ---------------------------------------------------------------------------
# Lanes
# ---------------------------------------------------------------------------

@dataclass(frozen=True)
class LabelPlan:
    label: str
    regenerates: str
    steps: int


@dataclass(frozen=True)
class ParityLane:
    lane_id: str
    file: str
    profile: str
    tier: str
    kind: str
    labels: Tuple[LabelPlan, ...]
    armed: bool
    budget_seconds: int
    est_seconds: float
    est_source: str
    flown: bool
    regenerates: str

    @property
    def label_names(self) -> Tuple[str, ...]:
        return tuple(lp.label for lp in self.labels)


def _tags(spec: Dict) -> List[str]:
    tags = spec.get("tags") or []
    return [t for t in tags if isinstance(t, str)]


def is_parity_spec(spec: Dict) -> bool:
    """A committed part parity lane: tagged ``part-parity`` and not ``local``."""
    tags = _tags(spec or {})
    return PARITY_TAG in tags and LOCAL_TAG not in tags


def _steps(spec: Dict) -> List[Dict]:
    driver = (spec or {}).get("driver") or {}
    return [s for s in (driver.get("steps") or []) if isinstance(s, dict)]


def describe_sweep_args(args: Dict) -> str:
    """One label's case kind in plain words, from its first run step's args (the C# plans
    exactly one kind per run: motion, FX, state or stowed; design D.2 / E.5 / H.1)."""
    contexts = str(args.get("contexts", "none"))
    where = {"air": "in the air over KSC", "ground": "on the ground at KSC"}.get(contexts,
                                                                                "in orbit")
    extra = []
    for key in ("source", "filter", "limit", "shard"):
        if key in args:
            extra.append("%s=%s" % (key, args[key]))
    tail = (" (" + ", ".join(extra) + ")") if extra else ""
    if str(args.get("motion", "none")) != "none":
        return "motion %s %s%s" % (args["motion"], where, tail)
    fx = str(args.get("fx", "none"))
    if fx != "none":
        words = fx.split(",")
        if any(w in partparity_burst_words() for w in words):
            return "burst effects (%s) %s%s" % (fx, where, tail)
        if "dust" in words:
            return "launch dust %s%s" % (where, tail)
        return "engine / RCS / heat effects fx=%s %s%s" % (fx, where, tail)
    if str(args.get("states", "none")) != "none":
        return "deployed states (states=%s) %s%s" % (args["states"], where, tail)
    skins = str(args.get("skins", "default"))
    return "every part stowed, skins=%s, %s%s" % (skins, where, tail)


def partparity_burst_words() -> Tuple[str, ...]:
    """The burst ``fx=`` words (hlib.PARTPARITY_FX_BURST_VALUES; PartParityFxRules.BurstArgWords)."""
    return ("explode", "vessel-explode", "burst-custom", "decouple")


def label_plans(spec: Dict) -> Tuple[LabelPlan, ...]:
    """Per sweep label (first-use order, ``partparity.sweep_labels``): what it regenerates and
    how many ``op=run`` steps it has."""
    plans = []
    for label in partparity.sweep_labels(spec):
        runs = [s for s in _steps(spec) if s.get("cmd") == SWEEP_VERB
                and (s.get("args") or {}).get("label") == label
                and str((s.get("args") or {}).get("op", "run")) == "run"]
        first = (runs[0].get("args") or {}) if runs else {}
        plans.append(LabelPlan(label, describe_sweep_args(first), len(runs)))
    return tuple(plans)


def estimate_seconds(lane_id: str, budget_seconds: int,
                     durations: Optional[Dict[str, Any]]) -> Tuple[float, str]:
    """(seconds, source): the lane's LAST measured wall (a lane whose shape grew, PP-5, reads
    truer from its last run than from an old p50), else its p50, else its budget."""
    entry = ((durations or {}).get("scenarios") or {}).get(lane_id) or {}
    for key, source in (("last", EST_SOURCE_LAST), ("p50", EST_SOURCE_P50)):
        v = entry.get(key) if isinstance(entry, dict) else None
        if isinstance(v, (int, float)) and not isinstance(v, bool) and v > 0:
            return float(v), source
    return float(budget_seconds), EST_SOURCE_BUDGET


def parity_lanes(specs: Iterable[Tuple[str, Dict]],
                 durations: Optional[Dict[str, Any]] = None) -> List[ParityLane]:
    """Every committed parity lane among ``(file name, parsed spec)``, ordered by profile
    (``PROFILE_ORDER``, unknown profiles last) and then by lane number."""
    lanes = []
    for name, spec in specs:
        if not isinstance(spec, dict) or not is_parity_spec(spec):
            continue
        lane_id = str(spec.get("id") or name)
        labels = label_plans(spec)
        kind = KIND_SWEEP if labels else KIND_PICTURES
        budget = int(((spec.get("runtime") or {}).get("budgetSeconds")) or 0)
        est, source = estimate_seconds(lane_id, budget, durations)
        armed = partparity.gating_armed(spec.get("expectations") or {})
        if kind == KIND_SWEEP:
            regen = "; ".join("%s: %s" % (lp.label, lp.regenerates) for lp in labels)
        else:
            regen = "screenshots into <runId>_shots/ (%s)" % ", ".join(
                sorted(mark_labels(spec)) or ["no MissionMark"])
        lanes.append(ParityLane(
            lane_id=lane_id, file=name, profile=str(spec.get("instanceProfile") or ""),
            tier=str(spec.get("tier") or ""), kind=kind, labels=labels, armed=armed,
            budget_seconds=budget, est_seconds=est, est_source=source,
            flown="flown" in _tags(spec), regenerates=regen))
    return sorted(lanes, key=lane_sort_key)


def mark_labels(spec: Dict) -> List[str]:
    """The MissionMark labels a picture lane's steps name (FXC-1: fxc1-real / fxc1-ghost)."""
    out = []
    for s in _steps(spec):
        if s.get("cmd") == "MissionMark":
            label = (s.get("args") or {}).get("label")
            if isinstance(label, str) and label not in out:
                out.append(label)
    return out


def _lane_number(lane_id: str) -> Tuple[str, int, str]:
    m = re.match(r"^([A-Za-z]+)-(\d+)(.*)$", lane_id)
    if not m:
        return (lane_id, 0, "")
    return (m.group(1), int(m.group(2)), m.group(3))


def _profile_rank(profile: str) -> int:
    return PROFILE_ORDER.index(profile) if profile in PROFILE_ORDER else len(PROFILE_ORDER)


def lane_sort_key(lane: ParityLane):
    return (_profile_rank(lane.profile), lane.profile, _lane_number(lane.lane_id))


def profiles_of(lanes: Sequence[ParityLane]) -> List[str]:
    out: List[str] = []
    for lane in sorted(lanes, key=lane_sort_key):
        if lane.profile not in out:
            out.append(lane.profile)
    return out


def select_lanes(lanes: Sequence[ParityLane], profiles: Sequence[str] = (),
                 ids: Sequence[str] = (), armed_only: bool = False,
                 sweeps_only: bool = False) -> Tuple[List[ParityLane], List[str]]:
    """(selected lanes, errors). An id may be the full lane id or its short prefix
    (``PP-1`` names ``PP-1-part-parity-stock``, never ``PP-10``); an unknown id or profile is
    an error naming it, so a typo never flies nothing quietly."""
    errors = []
    known_profiles = {l.profile for l in lanes}
    for p in profiles:
        if p not in known_profiles:
            errors.append("no parity lane flies profile %r (known: %s)"
                          % (p, ", ".join(profiles_of(lanes))))
    chosen = list(lanes)
    if profiles:
        chosen = [l for l in chosen if l.profile in profiles]
    if ids:
        picked = []
        for want in ids:
            hits = [l for l in lanes if l.lane_id == want or l.lane_id.startswith(want + "-")]
            if len(hits) != 1:
                errors.append("lane id %r matches %d parity lanes" % (want, len(hits)))
                continue
            if hits[0] in chosen and hits[0] not in picked:
                picked.append(hits[0])
        chosen = picked
    if armed_only:
        chosen = [l for l in chosen if l.armed]
    if sweeps_only:
        chosen = [l for l in chosen if l.kind == KIND_SWEEP]
    return sorted(chosen, key=lane_sort_key), errors


def format_minutes(seconds: float) -> str:
    return "%d min" % max(1, int(round(seconds / 60.0)))


def plan_lines(lanes: Sequence[ParityLane]) -> List[str]:
    """The ``plan`` report: per profile its lanes (armed or report-only, estimate, labels and
    what each regenerates) and the profile's serial total."""
    lines = []
    for profile in profiles_of(lanes):
        group = [l for l in lanes if l.profile == profile]
        total = sum(l.est_seconds for l in group)
        lines.append("%s: %d lane(s), about %s flown one after another"
                     % (profile, len(group), format_minutes(total)))
        for l in group:
            gate = "armed" if l.armed else ("report-only" if l.kind == KIND_SWEEP else "pictures")
            state = "" if l.flown else ", NEVER FLOWN"
            lines.append("  %-40s %-11s est %s (%s), budget %d s%s"
                         % (l.lane_id, gate, format_minutes(l.est_seconds), l.est_source,
                            l.budget_seconds, state))
            if l.kind == KIND_SWEEP:
                for lp in l.labels:
                    lines.append("      %-10s %s (%d run step%s)"
                                 % (lp.label, lp.regenerates, lp.steps,
                                    "" if lp.steps == 1 else "s"))
            else:
                lines.append("      %s" % l.regenerates)
    grand = sum(l.est_seconds for l in lanes)
    lines.append("all: %d lane(s), about %s on one copy (less with --slots 2 or 3)"
                 % (len(lanes), format_minutes(grand)))
    return lines


# ---------------------------------------------------------------------------
# Running: the existing runners' command lines
# ---------------------------------------------------------------------------

def run_name(profile: str, stamp: str) -> str:
    """The parallel runner's run name (its folder under results/parallel/)."""
    return _RUN_NAME_SAFE_RE.sub("-", "parity-%s-%s" % (profile, stamp))[:64]


def runner_argv(python: str, profile_lanes: Sequence[ParityLane], name: str, slots: int,
                window: Optional[str] = None, dry_run: bool = False) -> List[str]:
    """``tools/parallel_runner.py run`` over one profile's lanes (cwd = harness/)."""
    argv = [python, "tools/parallel_runner.py", "run", "--name", name,
            "--ids", ",".join(l.lane_id for l in profile_lanes), "--slots", str(slots)]
    if window:
        argv += ["--window", window]
    if dry_run:
        argv.append("--dry-run")
    return argv


def profile_slots(slots: int, lane_count: int) -> int:
    """KSP copies one profile flies on: ``--slots`` capped at the profile's own lane count
    (at least 1), so ``--slots 3`` never provisions copies no lane of that profile uses."""
    return max(1, min(int(slots), int(lane_count)))


def provision_argv(python: str, profile: str, copy: int = 1) -> List[str]:
    """``provision/provision.py`` for one copy of one profile (cwd = harness/). Copy 1 is
    ``automation/<profile>``; copy k is provisioned with ``--copy k``."""
    argv = [python, "provision/provision.py", "--profile", profile]
    if copy > 1:
        argv += ["--copy", str(copy)]
    return argv


# ---------------------------------------------------------------------------
# Viewing: which harvested sweeps a site is built from
# ---------------------------------------------------------------------------

@dataclass(frozen=True)
class RunDirName:
    run_id: str
    stamp: str
    lane_id: str
    ordinal: int
    attempt: int


def parse_run_id(run_id: str) -> Optional[RunDirName]:
    """``<YYYY-MM-DD_HHMM>_<laneId>[_run<N>][_a<N>]`` (hlib.format_run_id)."""
    m = _STAMP_RE.match(run_id or "")
    if not m:
        return None
    stamp, rest = m.group(1), m.group(2)
    attempt = 1
    a = _ATTEMPT_RE.search(rest)
    if a:
        attempt = int(a.group(1))
        rest = rest[:a.start()]
    ordinal = 1
    o = _ORDINAL_RE.search(rest)
    if o:
        ordinal = int(o.group(1))
        rest = rest[:o.start()]
    if not rest:
        return None
    return RunDirName(run_id, stamp, rest, ordinal, attempt)


def parse_partparity_dir(name: str) -> Optional[RunDirName]:
    """A results entry named ``<runId>_partparity``."""
    if not name.endswith(RESULTS_PARTPARITY_SUFFIX):
        return None
    return parse_run_id(name[:-len(RESULTS_PARTPARITY_SUFFIX)])


def parse_shots_dir(name: str) -> Optional[RunDirName]:
    if not name.endswith(RESULTS_SHOTS_SUFFIX):
        return None
    return parse_run_id(name[:-len(RESULTS_SHOTS_SUFFIX)])


@dataclass(frozen=True)
class SweepCandidate:
    run: RunDirName
    label: str
    path: str
    complete: Optional[bool]   # manifest progress.complete; None when unreadable


def manifest_complete(manifest: Any) -> Optional[bool]:
    if not isinstance(manifest, dict):
        return None
    progress = manifest.get("progress")
    if not isinstance(progress, dict) or not isinstance(progress.get("complete"), bool):
        return None
    return progress["complete"]


def _run_order(run: RunDirName):
    return (run.stamp, run.ordinal, run.attempt, run.run_id)


def pick_newest_sweeps(lanes: Sequence[ParityLane],
                       candidates: Sequence[SweepCandidate]) -> Dict[str, Optional[SweepCandidate]]:
    """Per label of the given lanes, the sweep a site is built from: the newest run OF THE
    LANE THAT OWNS THE LABEL (so a throwaway spec reusing a label never slips in), a complete
    sweep before an incomplete one; None when no run left one."""
    owner = {lp.label: l.lane_id for l in lanes for lp in l.labels}
    picked: Dict[str, Optional[SweepCandidate]] = {label: None for label in owner}
    for c in candidates:
        if owner.get(c.label) != c.run.lane_id:
            continue
        cur = picked.get(c.label)
        if cur is None or (c.complete is True, _run_order(c.run)) > (cur.complete is True,
                                                                     _run_order(cur.run)):
            picked[c.label] = c
    return picked


def site_dir_parts(profile: str) -> Tuple[str, ...]:
    """``logs/partparity/current/<profile>`` under the umbrella root."""
    return SITE_ROOT_PARTS + (profile,)


def viewer_argv(python: str, profile: str, sweeps: Sequence[SweepCandidate],
                out_dir: str, pinned: bool = False) -> List[str]:
    """``tools/part_parity_view.py`` over every picked sweep of one profile, each passed as
    ``<profile>=<dir>`` so a stowed sweep and its state / FX / motion sweeps merge into one
    part list (design section 8), images copied under ``<out>/img/`` so the site stands
    alone, motion animations written (``--gif``)."""
    argv = [python, "tools/part_parity_view.py"]
    argv += ["%s=%s" % (profile, s.path) for s in sweeps]
    argv += ["--out", out_dir, "--images", "copy", "--gif"]
    if pinned:
        argv.append("--pinned")
    return argv


SITE_LABELS_FILE = "parity-labels.json"


def site_labels_record(picked: Dict[str, Optional[SweepCandidate]]) -> Dict[str, str]:
    """What a site was built from, label -> run id, written beside the site so the next
    ``view`` can tell whether a rebuild would drop a label the site shows today."""
    return {label: c.run.run_id for label, c in sorted(picked.items()) if c is not None}


def labels_a_rebuild_drops(previous: Any, picked: Dict[str, Optional[SweepCandidate]]
                           ) -> List[str]:
    """Labels the site's last build showed that no harvested sweep backs any more (the
    run.py retention pass removed it): rebuilding now would drop their pictures from the
    site's data, so ``view`` leaves the site as it is unless asked to rebuild anyway. An
    unreadable or missing record drops nothing (an old site has no record)."""
    if not isinstance(previous, dict):
        return []
    return sorted(label for label in previous
                  if isinstance(label, str) and picked.get(label) is None)


def baseline_check_argv(python: str, sweep: SweepCandidate) -> List[str]:
    return [python, "tools/part_parity_baseline.py", "check", "--label", sweep.label, sweep.path]


def armed_labels(lanes: Sequence[ParityLane]) -> List[str]:
    return [lp.label for l in lanes if l.armed for lp in l.labels]


def view_summary_lines(profile: str, lanes: Sequence[ParityLane],
                       picked: Dict[str, Optional[SweepCandidate]],
                       site: Optional[str], site_rc: Optional[int],
                       checks: Dict[str, Tuple[int, str]]) -> List[str]:
    """The short per-profile summary ``view`` and ``run`` print."""
    lines = []
    if site is None:
        lines.append("%s: no harvested sweep found, no site written" % profile)
    else:
        lines.append("%s: site %s%s" % (profile, site,
                                        "" if site_rc in (0, None) else
                                        " (viewer exit %d)" % site_rc))
    for l in lanes:
        if l.kind != KIND_SWEEP:
            continue
        for lp in l.labels:
            c = picked.get(lp.label)
            if c is None:
                lines.append("  %-10s %-34s no run found" % (lp.label, l.lane_id))
                continue
            state = {True: "complete", False: "INCOMPLETE", None: "manifest unreadable"}[c.complete]
            gate = ""
            if lp.label in checks:
                rc, first = checks[lp.label]
                gate = "  gate %s" % ("ok" if rc == 0 else "RED (exit %d)" % rc)
                if first:
                    gate += ": " + first
            elif not l.armed:
                gate = "  report-only"
            lines.append("  %-10s %-34s %s%s" % (lp.label, c.run.run_id, state, gate))
    return lines


# ---------------------------------------------------------------------------
# Media inventory (read only)
# ---------------------------------------------------------------------------

LOC_RESULTS = "results"
LOC_SHOTS = "shots"
LOC_ARCHIVE = "archive"
LOC_SITE = "site"
LOC_INSTANCE = "instance"
LOC_BRANCH = "branch"


@dataclass(frozen=True)
class MediaRow:
    location: str
    path: str
    image_bytes: int
    other_bytes: int
    lane: str
    regenerable_by: str   # "" when nothing on main regenerates it
    safe_to_delete: bool
    note: str = ""

    @property
    def total_bytes(self) -> int:
        return self.image_bytes + self.other_bytes


def is_image(name: str) -> bool:
    return name.lower().endswith(IMAGE_SUFFIXES)


def split_bytes(files: Iterable[Tuple[str, int]]) -> Tuple[int, int]:
    """(image bytes, other bytes) over ``(file name, size)``."""
    img = other = 0
    for name, size in files:
        if is_image(name):
            img += size
        else:
            other += size
    return img, other


def lane_for_label(lanes: Sequence[ParityLane], label: str) -> Optional[ParityLane]:
    for l in lanes:
        if label in l.label_names:
            return l
    return None


def lane_by_id(lanes: Sequence[ParityLane], lane_id: str) -> Optional[ParityLane]:
    for l in lanes:
        if l.lane_id == lane_id:
            return l
    return None


def results_row(lanes: Sequence[ParityLane], path: str, run: RunDirName,
                files: Iterable[Tuple[str, int]], archived: bool) -> MediaRow:
    """One harvested ``<runId>_partparity`` directory. Its pictures are safe to delete once
    the run's manifest and sidecars are in the results archive (all the baseline tool and the
    archive-based reviews read); the lane that flew it regenerates them on today's build."""
    img, other = split_bytes(files)
    lane = lane_by_id(lanes, run.lane_id)
    if lane is None:
        return MediaRow(LOC_RESULTS, path, img, other, run.lane_id, "", False,
                        "not a committed parity lane (throwaway or renamed spec): keep, "
                        "or copy what matters first")
    if archived:
        return MediaRow(LOC_RESULTS, path, img, other, lane.lane_id, lane.lane_id, True,
                        "sidecars archived")
    return MediaRow(LOC_RESULTS, path, img, other, lane.lane_id, lane.lane_id, False,
                    "not archived yet: run tools/archive_results.py --from <results dir> first")


def shots_row(lanes: Sequence[ParityLane], path: str, run: RunDirName,
              files: Iterable[Tuple[str, int]]) -> Optional[MediaRow]:
    """A picture lane's ``<runId>_shots`` directory (FXC-1); other lanes' shots are not
    parity media and are left out."""
    lane = lane_by_id(lanes, run.lane_id)
    if lane is None or lane.kind != KIND_PICTURES:
        return None
    img, other = split_bytes(files)
    return MediaRow(LOC_SHOTS, path, img, other, lane.lane_id, lane.lane_id, True,
                    "the KSP.log and result JSON of the run are archived separately")


def archive_row(path: str, files: Iterable[Tuple[str, int]]) -> MediaRow:
    img, other = split_bytes(files)
    return MediaRow(LOC_ARCHIVE, path, img, other, "", "", False,
                    "manifests and sidecars only: keep (baseline re-pins and spread read them)")


def site_row(path: str, files: Iterable[Tuple[str, int]]) -> MediaRow:
    img, other = split_bytes(files)
    return MediaRow(LOC_SITE, path, img, other, "", "parity_regen.py view", True,
                    "a viewer site: copies of results images")


def instance_row(path: str, files: Iterable[Tuple[str, int]]) -> MediaRow:
    img, other = split_bytes(files)
    return MediaRow(LOC_INSTANCE, path, img, other, "", "", True,
                    "left in a KSP install (a dev or killed run); the harvest moves a lane's own")


# The P9 picture store: git branch p9-y-flights, docs/dev/research/p9-y-flights/<folder>/.
# Per folder: the rig that took it, the committed lane that takes the same kind of picture on
# today's build ("" when none does), and why it must stay. Nothing there is safe to delete:
# every folder records a build or a rig that no longer exists on main.
P9_BRANCH = "p9-y-flights"
P9_PATH = "docs/dev/research/p9-y-flights"
P9_FOLDERS: Dict[str, Tuple[str, str, str]] = {
    "before": ("P9-burst-dust (throwaway, labels pb / pd)", "PP-12",
               "the main build of 2026-11-28 before the Y fixes; PP-12 shows today's build only"),
    "before2": ("P9-burst-dust (throwaway, labels pb / pd)", "PP-12",
                "main 2026-11-28_1305, before the Y fixes"),
    "after": ("P9-burst-dust (throwaway, labels pb / pd)", "PP-12",
              "the Y2 / Y3 / Y4 / Y7 build 2026-11-28_1325"),
    "fxc1": ("FXC-1 first flight 2026-11-28_1908", "FXC-1", "the first reentry / splash sheet"),
    "splash-run1": ("SPL-1 first flights", "SPL-1", "the Y6 splash before and after"),
    "splash-run2": ("SPL-1 first flights", "SPL-1", "the Y6 splash before and after"),
    "seacrash": ("SCR-1 (throwaway sea crash rig)", "",
                 "owner ruling Q1 of G.10.7 was taken from these frames"),
    "decoupler-force": ("DCF-1 (throwaway decoupler force rig)", "", "Y4's stock reading"),
    "shroud": ("P9-shroud-wl1 (throwaway)", "", "engine shroud frames"),
    "debris-shroud": ("P9-shroud-wl1 (throwaway, spec.toml kept beside it)", "",
                      "debris shroud frames"),
    "fire-cap": ("PPS-20c-fire-cap (throwaway)", "", "Y1 fire cap frames"),
    "decouple-fire": ("check_decouple_fire.py (throwaway)", "", "a script and its log only"),
    "(top)": ("RECIPE.md", "", "how the throwaway rig was flown"),
}


def p9_rows(entries: Iterable[Tuple[str, int]], ref: str) -> List[MediaRow]:
    """Rows of the P9 picture store from ``git ls-tree -r -l`` entries ``(path, size)`` below
    ``P9_PATH``, one per top folder. Never safe to delete: the branch is the only copy of
    pictures of builds and throwaway rigs that are gone."""
    by_folder: Dict[str, List[Tuple[str, int]]] = {}
    prefix = P9_PATH.rstrip("/") + "/"
    for path, size in entries:
        if not path.startswith(prefix):
            continue
        rest = path[len(prefix):]
        folder = rest.split("/", 1)[0] if "/" in rest else "(top)"
        by_folder.setdefault(folder, []).append((rest.rsplit("/", 1)[-1], size))
    rows = []
    for folder in sorted(by_folder):
        img, other = split_bytes(by_folder[folder])
        rig, lane, why = P9_FOLDERS.get(folder, ("unknown", "", "not in the table"))
        note = "%s; %s; the only copy" % (rig, why)
        regen = ("%s (today's build only)" % lane) if lane else ""
        rows.append(MediaRow(LOC_BRANCH, "%s:%s/%s" % (ref, P9_PATH, folder), img, other,
                             rig.split(" ", 1)[0], regen, False, note))
    return rows


def format_bytes(n: int) -> str:
    for unit, scale in (("GB", 1 << 30), ("MB", 1 << 20), ("KB", 1 << 10)):
        if n >= scale:
            return "%.1f %s" % (n / float(scale), unit)
    return "%d B" % n


@dataclass
class MediaTotals:
    image_bytes: int = 0
    other_bytes: int = 0
    safe_bytes: int = 0
    rows: int = 0


def media_totals(rows: Sequence[MediaRow]) -> Dict[str, MediaTotals]:
    out: Dict[str, MediaTotals] = {}
    for r in rows:
        t = out.setdefault(r.location, MediaTotals())
        t.image_bytes += r.image_bytes
        t.other_bytes += r.other_bytes
        t.rows += 1
        if r.safe_to_delete:
            t.safe_bytes += r.total_bytes
    return out


LOCATION_TITLES: Dict[str, str] = {
    LOC_RESULTS: "harvested sweeps (<worktree>/harness/results/<runId>_partparity/)",
    LOC_SHOTS: "picture lane shots (<worktree>/harness/results/<runId>_shots/)",
    LOC_SITE: "viewer sites (<umbrella>/logs/partparity/)",
    LOC_INSTANCE: "left in KSP installs (<install>/parsek-partparity/)",
    LOC_ARCHIVE: "results archive (<umbrella>/automation/results-archive/<runId>/partparity/)",
    LOC_BRANCH: "P9 picture store (git branch %s)" % P9_BRANCH,
}
LOCATION_ORDER: Tuple[str, ...] = (LOC_RESULTS, LOC_SHOTS, LOC_SITE, LOC_INSTANCE,
                                   LOC_ARCHIVE, LOC_BRANCH)


def media_lines(rows: Sequence[MediaRow], verbose: bool = False) -> List[str]:
    """The ``media`` report: per location its bytes (pictures / other), what is safe to
    delete, and (verbose) one line per directory."""
    totals = media_totals(rows)
    lines = []
    for loc in LOCATION_ORDER:
        t = totals.get(loc)
        if t is None:
            lines.append("%s: none found" % LOCATION_TITLES[loc])
            continue
        lines.append("%s: %d dir(s), pictures %s, other %s, safe to delete %s"
                     % (LOCATION_TITLES[loc], t.rows, format_bytes(t.image_bytes),
                        format_bytes(t.other_bytes), format_bytes(t.safe_bytes)))
        for r in rows:
            if r.location != loc:
                continue
            if not verbose and r.safe_to_delete and loc != LOC_BRANCH:
                continue
            lines.append("  %s %s  [%s] regen: %s; %s"
                         % ("SAFE" if r.safe_to_delete else "KEEP",
                            r.path, format_bytes(r.total_bytes),
                            r.regenerable_by or "NOT regenerable from main", r.note))
    total = sum(r.total_bytes for r in rows)
    safe = sum(r.total_bytes for r in rows if r.safe_to_delete)
    lines.append("total: %s, of which safe to delete %s (nothing is deleted by this tool)"
                 % (format_bytes(total), format_bytes(safe)))
    return lines
