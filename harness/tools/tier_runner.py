"""Fly ONE harness tier on request: the entry point an agent invokes.

    cd harness && python tools/tier_runner.py --tier {daily|nightly|operator|longhaul}

HOW IT IS USED. The operator asks an agent to run the tests "by type"; the agent
runs this, monitors it, and reports back. The `run-tier` project skill
(``.claude/skills/run-tier/SKILL.md``) encodes that request flow -- coordination
preflight, build/instance agreement, invocation, and what to say about the
result. A human can equally type the line above and walk away. Nothing invokes
it on a schedule; the exit-code contract below happens to suit one, but that is
a side effect, not the model.

WHAT THIS IS. ``run.py`` already knows how to select, fly, verify and classify a
tier. What it does NOT know is anything about running for hours with nobody
watching the window: whether the box is about to fall asleep mid-flight, whether
an interactive KSP is already up, what to do when a sibling holds the machine
lock, and where to leave a one-line trace to read afterwards. This runner owns
exactly that shell, and nothing else. It never decides a verdict, never touches
a result JSON, never re-runs a scenario, and never provisions.

INVOCATION. ``--tier`` is an argparse ``choices=`` over the three tiers a run
may be requested by. That restriction is load-bearing: run.py's ``--tier`` takes
any string, and a typo'd tier selects ZERO scenarios and exits 0 -- a walk-away
run that reads green having flown nothing. Neither a tired human nor an agent
relaying a request should be able to express that.

EXIT-CODE CONTRACT:

  0  GREEN            -- run.py exited 0 with at least one new result line.
  1  RED              -- something needs a human: a PARSEK-FAIL, a KILLED, an
                         INVALID, an XPASS (amber), or NO-SELECTION (the
                         should-be-unreachable "flew nothing" shape, which must
                         never read green to anyone).
  2  NEEDS-PROVISION  -- the instance is not fit (admission drift / missing
                         manifest / incomplete provision). A HUMAN decides
                         whether to provision; see the policy below.
  3  SKIPPED          -- nothing was attempted: the machine lock is held, a KSP
                         is already running, or we lost the preflight race.
  4  ERROR            -- the runner itself broke. run.py's own outcome, if it
                         got that far, is in the log.

POLICY 1 -- SKIP, DO NOT QUEUE. When the machine lock is held or a KSP_x64.exe
is alive, the runner exits 3 without invoking run.py. Letting run.py refuse
instead would be worse than useless: its refusal stamps one junk
``INVALID(instance-locked)`` result JSON PER SELECTED SPEC (46 of them for the
nightly tier) into ``results/`` and onto the contact-sheet index, burying the
real history under a run that never flew. A requested run that did not happen is
a missing history line, which is a cheaper and more honest signal -- and the
agent reports the holder so the operator can decide when to ask again.

POLICY 2 -- NEVER AUTO-PROVISION. ``NEEDS-PROVISION`` reports and stops. The
provisioner DEPLOYs whatever ``Source/Parsek/bin/Debug/Parsek.dll`` the invoking
worktree currently holds, which is as likely to be a half-finished build as a
release candidate -- and whoever requested this run walked away. Deciding which
worktree's DLL the automation instance should carry is the session's explicit
choice, made while it holds the PC turn (Vlad's standing approval in
.claude/CLAUDE.md), never this runner's:

    cd harness && python provision/provision.py --profile stock-minimal

POLICY 3 -- NEVER RE-RUN A FINDING. run.py owns retry policy. A PARSEK-FAIL
that reaches this runner is a finding to investigate, never something to fly
again until it goes away.

ARTIFACTS. Everything the runner itself produces lives under
``harness/results/tier-runs/`` (gitignored):

  ``<tier>_<YYYY-MM-DD_HHMMSS>.log``  one per invocation, UTC-stamped; the full
                                      tee of the runner's own lines AND run.py's
                                      merged stdout/stderr, written unbuffered so
                                      it is tail-able mid-flight.
  ``history.txt``                     ONE line per invocation -- the after-the-run
                                      skim surface.

That dated log is the RECORD OF TRUTH; console output is best-effort. The runner
survives losing its console mid-run (a broken wrapper pipe, a closed terminal):
console writes latch off with one warn INTO the file, and the file keeps going.

The runner rotates ONLY its own ``*.log`` files (60 days). It never prunes
result JSONs, ``summary.txt``, contact sheets or ``.claim`` stakes: those are
permanent by design (harness/README.md, "Contact sheets").

TEST SEAM. ``PARSEK_TIER_RUNPY_ARGS`` appends extra arguments to the run.py
invocation (shlex-split). It exists so the shell can be smoke-tested end to end
with ``--dry-run`` appended, which launches no game and takes no lock. It is
NOT an operating knob: it cannot suppress, rewrite or fake a verdict, and a
dry-run smoke classifies honestly as NO-SELECTION (exit 1) because zero results
were produced.

THE FULL RUN. ``--tier full`` flies EVERY lane: every tier in
``FULL_RUN_TIER_ORDER`` (daily, nightly, weekly, perpr, operator, longhaul;
only ``pending-fixture``, whose fixture does not exist yet, is left out), on every
instance profile. It is not a run.py tier: the runner PLANS the run itself and
hands run.py the ordered id list through ``--ids-file``, so the run is still ONE
run.py invocation (one lock, one Parsek.Tests build, one coverage refresh).

  ORDER       tier by tier in ``FULL_RUN_TIER_ORDER`` (cheap broad signal first,
              the five-hour longhaul set last); inside a tier the reference
              profile (stock-minimal) first, then ``FULL_RUN_PROFILE_ORDER``;
              inside that, spec file order.
  SKIPPED     a lane on an operator-local fixture that is not staged here (it
              would only refuse pre-boot INVALID(staging)); the plan names each
              with its staging command.
  PLAN        ``results/tier-runs/full_<stamp>.plan.json`` (the ordered ids, the
              skipped lanes, the start time, the git HEAD) and
              ``full_<stamp>.ids`` (what run.py reads).
  PREFLIGHT   ``run.py --ids-file ... --admit-only`` admits every profile the plan
              touches (and the mission venv) BEFORE anything flies; an unfit one
              stops the run NEEDS-PROVISION naming the command for each.
  --provision the explicit opt-in to POLICY 2's exception: provision every plan
              profile from THIS worktree's build (reference first) and bootstrap
              the mission venv, then admit. The requester asked for it by name, so
              nobody has walked away from a choice they did not make.
  --resume    continue the latest (or a named) plan: every plan lane with a
              terminal summary line since the plan started is skipped (an attempt-1
              INVALID alone is re-flown). Repeatable; the window stays the plan's.
  --stop      ask the running selection (any tier) to stop at the next lane
              boundary: the lane in flight finishes, unstarted lanes are dropped
              with no result row. The invocation then reads STOPPED (exit 3) unless
              something already went red.
  --plan-only print the plan and the admission preflight; fly nothing, no lock.

Stdlib only, mirroring the rest of harness/. Pure decisions live at module level
(``classify_outcome``, ``tally_verdicts``, ``format_history_line``,
``select_stale_tier_run_logs``, ``evaluate_lock_preflight``) and are unit-tested
in ``harness/lib/test_tier_runner.py``; everything below ``main`` is I/O.
"""

from __future__ import annotations

import argparse
import json
import os
import shlex
import subprocess
import sys
import time
import traceback
from dataclasses import dataclass
from datetime import datetime, timedelta, timezone
from typing import Callable, Dict, List, Optional, Sequence, Tuple

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.abspath(os.path.join(HERE, ".."))
WORKTREE_ROOT = os.path.abspath(os.path.join(HARNESS_ROOT, ".."))
UMBRELLA_ROOT = os.path.abspath(os.path.join(WORKTREE_ROOT, ".."))
RESULTS_DIR = os.path.join(HARNESS_ROOT, "results")
TIER_RUNS_DIR = os.path.join(RESULTS_DIR, "tier-runs")
HISTORY_PATH = os.path.join(TIER_RUNS_DIR, "history.txt")
RUN_PY = os.path.join(HARNESS_ROOT, "run.py")
SUMMARY_PATH = os.path.join(RESULTS_DIR, "summary.txt")

LIB_DIR = os.path.join(HARNESS_ROOT, "lib")
PROVISION_DIR = os.path.join(HARNESS_ROOT, "provision")
for _p in (HERE, LIB_DIR, PROVISION_DIR):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import hlib  # noqa: E402  (tier / profile vocabulary, stop-request + ids-file contract)
import machinelock  # noqa: E402  (lock file I/O; the decision is provlib's)
import leaseio  # noqa: E402  (copy-lease registry I/O; a live lease shares the machine)
import leases  # noqa: E402
import provlib  # noqa: E402
import sharedboot  # noqa: E402  (how summary.txt marks a flight that is no verdict)

SCENARIOS_DIR = os.path.join(HARNESS_ROOT, "scenarios")
DURATION_PATH = os.path.join(HARNESS_ROOT, "coverage", "duration.json")
PROVISION_PY = os.path.join(PROVISION_DIR, "provision.py")
BOOTSTRAP_VENV_PY = os.path.join(HARNESS_ROOT, "missions", "bootstrap_venv.py")
STOP_REQUEST_PATH = os.path.join(RESULTS_DIR, hlib.STOP_REQUEST_FILENAME)


# ---------------------------------------------------------------------------
# Vocabulary
# ---------------------------------------------------------------------------

# The tiers this entry point offers. NOT hlib.TIERS: `perpr` is a PR gate,
# `weekly` currently has no committed specs, and `pending-fixture` is an
# EXCLUSION marker. Widening this set is an operating decision, not a typo fix
# (`longhaul`: owner ruling 2026-10-14, the >= 30 min interplanetary lanes split out
# of `operator` so each is its own deliberate request).
TIER_CHOICES: Tuple[str, ...] = ("daily", "nightly", "operator", "longhaul")

# `full` is NOT a harness tier: it is this runner's planned run over every tier
# (module docstring, "THE FULL RUN"). Offered beside the tiers on --tier.
FULL_RUN = "full"
RUN_CHOICES: Tuple[str, ...] = TIER_CHOICES + (FULL_RUN,)

# The order a full run flies the tiers in: the cheap everyday set first so a broken
# build shows within the first half hour, the long interplanetary set last. Every
# hlib.TIERS member is either here or in FULL_RUN_EXCLUDED_TIERS (pinned by a test),
# so a new tier cannot silently fall out of "every lane".
FULL_RUN_TIER_ORDER: Tuple[str, ...] = ("daily", "nightly", "weekly", "perpr",
                                        "operator", "longhaul")
# `pending-fixture` marks a lane whose fixture does not exist yet: it cannot fly.
FULL_RUN_EXCLUDED_TIERS: Tuple[str, ...] = ("pending-fixture",)
# Profile order inside a tier, and the provisioning order: the reference instance
# first, because the others admit against ITS Parsek.dll.
# c1-career is last: its only lanes (RFF-*) are operator tier on the operator-local
# parsek-c1 fixture, so a full run flies them only on the machine that staged it.
# steam-mirror (the owner's Steam install, copied) comes after it; modded-realchute
# (modded-restock plus RealChute, operator lanes PP-16 / PP-17 only), modded-parts
# (modded-restock plus the pinned part mods, operator part parity lanes PP-20 and up
# only), modded-planets (modded-compat plus Outer Planets Mod, operator lane OPM-1
# only), modded-sites (stock-minimal plus the launch-site mods, operator lanes KKS-1, KSCE-1, KSCE-2 /
# KSW-1 only), modded-planes, modded-rockets and modded-bluedog (modded-restock plus the
# part packs, operator lanes PP-30 to PP-35 and, with Firefly, PP-73 to PP-76 only),
# modded-discovery (stock-minimal plus ResearchBodies, operator lanes RBD-1 / CCR-1 only), modded-procedural (modded-restock plus the
# procedural part mods, operator lanes PP-49 / PP-50 / PP-93 / PP-94 only), modded-nertea (modded-compat plus
# Nertea's engine and tank packs, operator lanes PP-53 to PP-56 and MINE-25 only), modded-b9aero (B9
# Aerospace, SXT Continued and Ven's Stock Revamp, operator lanes PP-58 to PP-61 only),
# modded-stations (modded-restock plus the station, shuttle and surface part packs, operator
# lanes PP-62 to PP-65 only), modded-usi (modded-restock plus the USI packs and Kerbal Foundries,
# operator lanes PP-66 to PP-69 and PP-77 only), stock-nofixes (no KSPCommunityFixes, operator lanes NCF-1 to
# NCF-4 only), modded-minor-planets (modded-planets plus Minor Planets Expansion, operator lanes
# OPM-10 to OPM-13 only), modded-sterling (Sterling Systems, Modular Launch Pads and smaller part
# packs, operator lanes PP-78 to PP-81, PP-95 to PP-97 and PP-109 to PP-111 only),
# modded-raidernick (the Raidernick packs and FASA,
# operator lanes PP-82 to PP-85 only), modded-terrain (stock-minimal plus BurstPQS and an orbit decay
# mod, operator lanes BPQ-1, BPQ-2 and PP-134 only), modded-strategia (stock-minimal plus
# ReStrategia, operator lanes SGA-1 and SGA-2 only), modded-starship (modded-restock plus
# Starship Expansion Project and its launch tower, operator lanes PP-121, PP-122, PP-163 only),
# modded-range (stock-minimal plus Physics Range Extender, operator lanes PP-98 and PP-99 only),
# modded-ferram (modded-restock plus Ferram Aerospace Research, operator lanes FERR-1, FERR-2,
# PP-88 and PP-90 only), modded-lights (stock-minimal plus three light mods and Mk-33, operator lanes PP-123
# and PP-154 only), modded-background (stock-minimal plus Background Resource Processing
# and BonVoyage, operator lanes PP-130 / PP-131 only),
# modded-wildblue (stock-minimal plus MOLE, Pathfinder, Mk-33 and Decals, operator lanes WBI-1,
# PP-152, PP-153, PP-155, PP-185 and PP-186 only),
# modded-rescale (stock-minimal with planets 2.5 times larger, operator lanes PP-135 to PP-138 only),
# modded-cryo (stock-minimal plus DeepFreeze and USI Life Support, operator lane FRZ-1 only),
# modded-avalanche (stock-minimal plus Avalanche and Pasiphae Launch Systems, operator lane PP-141
# only), modded-realplume (stock-minimal plus RealPlume, operator lanes PP-86 and PP-87 only)
# modded-seamless (stock-minimal plus Seamless and Loading Screen Manager, operator lanes SML-1 to
# SML-6 and LSM-1 only),
# modded-krash (stock-minimal plus KRASH, operator lane KRASH-1 only),
# modded-kiu (modded-restock plus the KIU Pack, operator lanes PP-144 to PP-146 and PP-156 only),
# modded-funding (stock-minimal plus the budget mods, operator lane FMP-1 only),
# modded-paint (modded-restock plus Textures Unlimited and ReStock Recolour, operator lanes PP-142 / PP-143 /
# PP-157 / PP-158 only),
# modded-buffalo (stock-minimal plus Buffalo 2, DSEV and Airships, operator lanes PP-159 to PP-161
# only), modded-pbr (modded-restock plus ReStockPBR, operator lanes PP-113 / PP-114
# only), modded-scrapyard (stock-tree plus ScrapYard, operator lane PP-170 only), modded-jnsq
# (stock-minimal with JNSQ's planets, operator lanes PP-165 to PP-168 only), modded-wheels
# (modded-restock plus five KSPWheel part packs, operator lanes PP-181 to PP-184 only) and modded-sunkworks
# (stock-minimal plus Sunk Works Maritime, operator lanes PP-190 to PP-193 only) are last.
FULL_RUN_PROFILE_ORDER: Tuple[str, ...] = ("stock-minimal", "stock-tree", "modded-compat",
                                           "modded-restock", "c1-career", "steam-mirror",
                                           "modded-realchute", "modded-parts", "modded-planets",
                                           "modded-sites", "modded-planes", "modded-rockets",
                                           "modded-bluedog", "modded-discovery",
                                           "modded-procedural", "modded-nertea",
                                           "modded-b9aero", "modded-stations", "modded-usi",
                                           "stock-nofixes",
                                           "modded-minor-planets", "modded-sterling",
                                           "modded-raidernick", "modded-realplume", "modded-terrain",
                                           "modded-strategia", "modded-starship", "modded-range", "modded-ferram",
                                           "modded-lights", "modded-background", "modded-rescale", "modded-cryo",
                                           "modded-avalanche", "modded-seamless", "modded-krash", "modded-kiu",
                                           "modded-funding", "modded-paint", "modded-wildblue",
                                           "modded-buffalo", "modded-pbr",
                                           "modded-scrapyard", "modded-jnsq", "modded-wheels",
                                           "modded-sunkworks")

PLAN_SCHEMA = "parsek-full-run-plan/1"

OUTCOME_GREEN = "GREEN"
OUTCOME_RED = "RED"
OUTCOME_NEEDS_PROVISION = "NEEDS-PROVISION"
OUTCOME_NO_SELECTION = "NO-SELECTION"
OUTCOME_LOCKED = "LOCKED"
OUTCOME_SKIPPED = "SKIPPED"
OUTCOME_ERROR = "ERROR"
OUTCOME_STOPPED = "STOPPED"

EXIT_GREEN = 0
EXIT_RED = 1
EXIT_NEEDS_PROVISION = 2
EXIT_SKIPPED = 3
EXIT_ERROR = 4

# Outcome -> runner exit code. NO-SELECTION maps to RED's code deliberately: the
# invocation did not fly what it was asked to fly, and that must be as loud as a
# failure rather than as quiet as a pass.
OUTCOME_EXIT_CODES: Dict[str, int] = {
    OUTCOME_GREEN: EXIT_GREEN,
    OUTCOME_RED: EXIT_RED,
    OUTCOME_NO_SELECTION: EXIT_RED,
    OUTCOME_NEEDS_PROVISION: EXIT_NEEDS_PROVISION,
    OUTCOME_LOCKED: EXIT_SKIPPED,
    OUTCOME_SKIPPED: EXIT_SKIPPED,
    OUTCOME_STOPPED: EXIT_SKIPPED,
    OUTCOME_ERROR: EXIT_ERROR,
}

# Tiers whose eligible lanes fly several to one KSP process. Only the daily set was flown
# shared in both orders with nothing leaking; add a tier only after the same trial
# (docs/dev/plans/plan-harness-shared-boot.md section 8).
SHARED_BOOT_TIERS: Tuple[str, ...] = ("daily",)

# summary.txt verdict vocabulary, in the order a tally reads best (the good news
# first, then the things that cost a human time).
KNOWN_VERDICTS: Tuple[str, ...] = (
    "PASS", "EXPECTED-FAIL", "PARSEK-FAIL", "KILLED", "INVALID", "XPASS",
)
UNPARSED_VERDICT = "UNPARSED"

# Evidence markers scanned out of run.py's merged stdout. These are the exact
# strings run.py emits (run.py's ADMIT step and its whole-invocation lock
# refusal); a change to either must be mirrored here, which is why they are
# named constants rather than inline literals.
#
# `result=DRIFT` alone is NOT a marker: run.py also emits
# `mission venv-admit stamp=... result=DRIFT` for a mission-VENV drift, which
# provision.py does not fix (missions/bootstrap_venv.py does) -- so a bare
# result=DRIFT match would label a venv problem NEEDS-PROVISION and send the
# operator down the wrong recovery. The INSTANCE admit line is recognised only
# by the `admit instance=` + `result=DRIFT` co-occurrence in
# ``is_admission_drift_line``.
ADMISSION_DRIFT_MARKERS: Tuple[str, ...] = (
    "admit drift field=",     # per-field drift detail
    "manifest-missing",
    "provision-incomplete",
)
INSTANCE_LOCKED_MARKERS: Tuple[str, ...] = (
    "machine lock held by a live sibling run or provision",   # whole-invocation refusal
    "lost the machine lock mid-selection",                    # heartbeat reclaim mid-batch
    "instance-locked",
)

PROVISION_HINT = (
    "instance not fit -- provision is a HUMAN call (a worktree build may be "
    "WIP); run `cd harness && python provision/provision.py --profile "
    "stock-minimal` (or the profile an `admit refused` line names) from the "
    "intended worktree")

TIER_RUN_LOG_KEEP_DAYS = 60
LOG_STAMP_FORMAT = "%Y-%m-%d_%H%M%S"

# How many evidence lines the streaming tee retains for classification. The tee
# writes EVERY line to the log; only lines matching a marker are held in memory,
# so a 50k-line nightly costs a bounded handful of strings.
EVIDENCE_LINE_CAP = 200

# Written INTO THE FILE (never to the console -- the console is what just died)
# the first time a console write fails. See TeeLog.
CONSOLE_LOST_TEMPLATE = "[TierRun][Warn][Log] console lost (%s); continuing file-only"


# ---------------------------------------------------------------------------
# Pure decisions
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class TierRunOutcome:
    outcome: str
    detail: str

    @property
    def exit_code(self) -> int:
        return OUTCOME_EXIT_CODES.get(self.outcome, EXIT_ERROR)


def tally_verdicts(summary_lines: Sequence[str]) -> Dict[str, int]:
    """Count verdicts in ``summary.txt`` lines.

    One line looks like::

        2026-08-05T01:12:33Z PASS S1.6-map-dwell attempt=1 wall=1841s
        2026-08-05T02:44:10Z INVALID B12-foo attempt=2 wall=12s note=flakedThenPassed

    so the verdict is the SECOND whitespace token. A line whose second token is
    not a known verdict counts as ``UNPARSED`` rather than being dropped: a
    format drift must show up in the tally, not silently shrink it.

    A provisional flight of a shared boot is no verdict (the lane flies again alone and
    writes its own line), so it is left out here and named by ``shared_boot_reflights``.
    """
    counts: Dict[str, int] = {}
    for raw in summary_lines:
        line = (raw or "").strip()
        if not line or is_shared_boot_refly(line):
            continue
        parts = line.split()
        verdict = parts[1] if len(parts) >= 2 and parts[1] in KNOWN_VERDICTS else UNPARSED_VERDICT
        counts[verdict] = counts.get(verdict, 0) + 1
    return counts


def is_shared_boot_refly(line: str) -> bool:
    """True for the summary line of a flight whose lane flies again alone."""
    return (line or "").rstrip().endswith(sharedboot.SUMMARY_REFLY_MARK)


def shared_boot_reflights(summary_lines: Sequence[str]) -> int:
    return sum(1 for line in summary_lines if is_shared_boot_refly(line))


def format_tally(counts: Dict[str, int]) -> str:
    """Render a tally in a stable order: known verdicts first, then anything
    else sorted. Empty tally renders as ``no-results``."""
    if not counts:
        return "no-results"
    ordered = [v for v in KNOWN_VERDICTS if counts.get(v)]
    ordered += sorted(k for k in counts if k not in KNOWN_VERDICTS and counts[k])
    return " ".join("%s=%d" % (v, counts[v]) for v in ordered)


def is_admission_drift_line(line: str) -> bool:
    """True when a line is genuine INSTANCE-admission drift evidence. The
    instance admit summary (`admit instance=%s manifest=%s result=DRIFT`) is
    matched by co-occurrence so the mission venv-admit line (`mission
    venv-admit stamp=... result=DRIFT`) can never classify NEEDS-PROVISION --
    provisioning does not touch the venv, so that hint would be wrong."""
    text = line or ""
    if "admit instance=" in text and "result=DRIFT" in text:
        return True
    return any(m in text for m in ADMISSION_DRIFT_MARKERS)


def is_evidence_line(line: str) -> bool:
    """True for a run.py stdout line the classifier may need. Used by the
    streaming tee to keep memory bounded without weakening classification."""
    text = line or ""
    return is_admission_drift_line(text) or \
        any(m in text for m in INSTANCE_LOCKED_MARKERS) or \
        hlib.STOP_HONOURED_MARKER in text


def _contains_any(lines: Sequence[str], markers: Sequence[str]) -> bool:
    return any(any(m in (line or "") for m in markers) for line in lines)


def classify_outcome(run_exit_code: int,
                     new_summary_lines: Sequence[str],
                     runner_captured_lines: Sequence[str]) -> TierRunOutcome:
    """Turn (run.py exit code, new summary.txt lines, captured stdout) into the
    outcome a human reads in ``history.txt``.

    PRECEDENCE, and why:

    1. ``NO-SELECTION`` first, on exit 2 (run.py's "no selection given") or on a
       green exit that produced zero result lines. It outranks GREEN because
       "exited 0" and "flew something" are different claims, and only the second
       one is worth a green light. ``choices=`` should make this unreachable;
       it is classified anyway because the failure mode it guards against --
       a walk-away run reading green while flying nothing -- is exactly the one
       nobody would notice.
    2. ``GREEN`` on exit 0 with results.
    3. ``LOCKED`` before NEEDS-PROVISION, but ONLY when nothing actually flew
       (every new summary line is INVALID, or there are none). A refused
       invocation never reached ADMIT, so drift evidence cannot be genuine on
       that path, and ordering this way means a lost preflight race is never
       mislabelled as a broken instance. The all-INVALID guard matters for the
       OTHER lock path -- run.py losing its lease mid-selection after flying
       real scenarios -- where LOCKED's "skipped, nothing attempted" exit code
       would bury whatever those scenarios found. That case falls through to
       RED with the tally.
    4. ``NEEDS-PROVISION`` before generic RED: "the instance is not fit" is a
       different action for a human than "a test failed", and the INVALID rows
       an unfit instance produces are not product findings.
    5. ``RED`` otherwise.

    The verdict TALLY is in the detail of every non-skip outcome, including
    NEEDS-PROVISION, so a KILLED can never be masked by the surrounding label or
    by twenty passes beside it.
    """
    counts = tally_verdicts(new_summary_lines)
    total = sum(counts.values())
    tally = format_tally(counts)
    killed = counts.get("KILLED", 0)
    if killed:
        tally += " [%d KILLED -- budget kill, investigate the run]" % killed
    reflights = shared_boot_reflights(new_summary_lines)
    if reflights:
        tally += " [%d shared-boot flight(s) not counted: a flight alone decides]" % reflights

    if run_exit_code == 2 or (run_exit_code == 0 and total == 0):
        reason = ("run.py reported no scenario selection" if run_exit_code == 2
                  else "run.py exited 0 but wrote no result line")
        return TierRunOutcome(OUTCOME_NO_SELECTION,
                              "%s -- nothing flew (%s)" % (reason, tally))

    if run_exit_code == 0:
        return TierRunOutcome(OUTCOME_GREEN, tally)

    nothing_flew = counts.get("INVALID", 0) == total
    if nothing_flew and _contains_any(runner_captured_lines, INSTANCE_LOCKED_MARKERS):
        return TierRunOutcome(
            OUTCOME_LOCKED,
            "lost the preflight race -- run.py refused on the machine lock (%s)" % tally)

    if any(is_admission_drift_line(l) for l in runner_captured_lines) or \
            any(is_admission_drift_line(l) for l in new_summary_lines):
        return TierRunOutcome(OUTCOME_NEEDS_PROVISION,
                              "%s (%s)" % (PROVISION_HINT, tally))

    return TierRunOutcome(OUTCOME_RED, tally)


def format_history_line(now_iso: str, tier: str, outcome: str, exit_code: int,
                        detail: str, log_name: str) -> str:
    """One skim-surface line. Whitespace-collapsed so a multi-line detail can
    never break the one-line-per-invocation contract."""
    flat = " ".join((detail or "").split()) or "-"
    return "%s tier=%s outcome=%s exit=%d %s log=%s" % (
        now_iso, tier, outcome, exit_code, flat, log_name)


def parse_tier_run_log_stamp(filename: str) -> Optional[datetime]:
    """UTC datetime encoded in a ``<tier>_<YYYY-MM-DD_HHMMSS>.log`` name, or
    None when the name is not one of ours. Deliberately strict: the tier prefix
    must be a known tier, so nothing else in the directory can ever be
    mistaken for a rotatable runner log."""
    name = filename or ""
    if not name.endswith(".log"):
        return None
    stem = name[: -len(".log")]
    parts = stem.split("_")
    if len(parts) < 3 or parts[0] not in RUN_CHOICES:
        return None
    try:
        stamp = datetime.strptime("_".join(parts[-2:]), LOG_STAMP_FORMAT)
    except ValueError:
        return None
    return stamp.replace(tzinfo=timezone.utc)


def select_stale_tier_run_logs(filenames: Sequence[str], now: datetime,
                              keep_days: int = TIER_RUN_LOG_KEEP_DAYS) -> List[str]:
    """The runner's OWN logs older than ``keep_days``, oldest first.

    Never selects ``history.txt``, a non-``.log`` file, a name whose stamp does
    not parse, or a stamp in the FUTURE (clock skew must not delete evidence).
    A log exactly ``keep_days`` old is KEPT -- the boundary is strictly older.
    Nothing outside ``results/tier-runs/`` is ever passed in.
    """
    cutoff = now - timedelta(days=keep_days)
    stale: List[Tuple[datetime, str]] = []
    for name in filenames:
        stamp = parse_tier_run_log_stamp(name)
        if stamp is None or stamp > now:
            continue
        if stamp < cutoff:
            stale.append((stamp, name))
    return [name for _, name in sorted(stale)]


def evaluate_lock_preflight(existing_lock: Optional[Dict], pid: int, now: float,
                            is_alive_fn: Callable[[int], bool],
                            lease_seconds: Optional[float] = provlib.DEFAULT_LEASE_SECONDS,
                            ) -> Tuple[bool, str]:
    """Advisory preflight: may this tier run proceed to invoke run.py?

    Composes ``provlib.acquire_lock`` as a PURE decision over an already-read
    lock payload -- nothing is written, nothing is reclaimed, and run.py's own
    acquire stays the authority. THIS IS A RACE BY CONSTRUCTION: a sibling can
    take the lock between this read and run.py's acquire, in which case run.py
    refuses and the run classifies LOCKED. That is fine -- the preflight is an
    optimisation to avoid stamping N junk INVALID rows in the common case, not a
    correctness mechanism, and it must never be promoted into one (a runner that
    HELD the lock across the spawn would deadlock run.py against itself).

    Returns ``(proceed, reason)``; ``reason`` is the provlib decision reason.
    """
    decision = provlib.acquire_lock(existing_lock, pid, now, is_alive_fn,
                                    lease_seconds=lease_seconds)
    return bool(decision.acquired), decision.reason


def apply_stop_request(outcome: TierRunOutcome,
                       captured_lines: Sequence[str]) -> TierRunOutcome:
    """A selection stopped by ``--stop`` did not fly everything it was asked to,
    so it must not read GREEN (or NO-SELECTION, when the stop landed before the
    first lane). Anything that already needs a human (RED, NEEDS-PROVISION,
    LOCKED, ERROR) keeps its label and gains the note."""
    if not any(hlib.STOP_HONOURED_MARKER in (l or "") for l in captured_lines):
        return outcome
    note = "stopped by request at a lane boundary"
    if outcome.outcome in (OUTCOME_GREEN, OUTCOME_NO_SELECTION):
        return TierRunOutcome(OUTCOME_STOPPED, "%s (%s)" % (note, outcome.detail))
    return TierRunOutcome(outcome.outcome, "%s [%s]" % (outcome.detail, note))


@dataclass(frozen=True)
class FullRunLane:
    scenario_id: str
    tier: str
    profile: str
    p50_seconds: Optional[float]


@dataclass(frozen=True)
class FullRunPlan:
    lanes: Tuple[FullRunLane, ...]
    skipped: Tuple[Tuple[str, str], ...]   # (scenario id, reason)

    @property
    def ids(self) -> List[str]:
        return [lane.scenario_id for lane in self.lanes]


def _profile_rank(profile: Optional[str]) -> Tuple[int, str]:
    name = str(profile or "")
    if name in FULL_RUN_PROFILE_ORDER:
        return FULL_RUN_PROFILE_ORDER.index(name), name
    return len(FULL_RUN_PROFILE_ORDER), name


def plan_full_run(specs: Sequence[Dict], durations: Dict[str, Dict],
                  local_fixture_staged: Callable[[str], bool]) -> FullRunPlan:
    """Order every flyable lane for a full run (module docstring, "ORDER").

    ``specs`` in spec file order; ``durations`` is duration.json's ``scenarios``
    map (only ``p50`` is read, for the estimate); ``local_fixture_staged`` answers
    for a ``fixtures/local-saves/...`` template whether it exists here. A spec
    with an excluded or unknown tier, or on an unstaged local fixture, lands in
    ``skipped`` with its reason instead of silently vanishing."""
    buckets: Dict[str, List[Tuple[Tuple[int, str], int, FullRunLane]]] = {
        t: [] for t in FULL_RUN_TIER_ORDER}
    skipped: List[Tuple[str, str]] = []
    for index, spec in enumerate(specs):
        sid = str(spec.get("id"))
        tier = spec.get("tier")
        if tier in FULL_RUN_EXCLUDED_TIERS:
            skipped.append((sid, "tier %s (its fixture is not built yet)" % tier))
            continue
        if tier not in buckets:
            skipped.append((sid, "unknown tier %r" % (tier,)))
            continue
        template = (spec.get("fixture", {}) or {}).get("saveTemplate")
        if hlib.is_local_fixture_template(template) and not local_fixture_staged(template):
            skipped.append((sid, "operator-local fixture not staged: %s"
                            % (hlib.local_fixture_hint(template) or template)))
            continue
        entry = durations.get(sid) or {}
        p50 = entry.get("p50")
        p50 = float(p50) if isinstance(p50, (int, float)) and not isinstance(p50, bool) else None
        profile = str(spec.get("instanceProfile"))
        buckets[tier].append((_profile_rank(profile), index,
                              FullRunLane(sid, str(tier), profile, p50)))
    lanes: List[FullRunLane] = []
    for tier in FULL_RUN_TIER_ORDER:
        lanes.extend(lane for _, _, lane in sorted(buckets[tier], key=lambda b: (b[0], b[1])))
    return FullRunPlan(tuple(lanes), tuple(skipped))


def plan_profiles(lanes: Sequence[FullRunLane]) -> List[str]:
    """The distinct profiles a plan flies, in provisioning order (reference
    first)."""
    return sorted({lane.profile for lane in lanes}, key=_profile_rank)


def provision_profiles(flown_profiles: Sequence[str]) -> List[str]:
    """What ``--provision`` provisions: every profile still to fly, in
    provisioning order, and ALWAYS the reference profile first when anything
    flies. The other installs admit against the reference install's DLL, so
    provisioning only them (a resume with no stock-minimal lane left) would
    leave them refused against the old reference build."""
    import hlib as _h
    wanted = set(flown_profiles)
    if wanted:
        wanted.add(_h.REFERENCE_DLL_PROFILE)
    return sorted(wanted, key=_profile_rank)


def format_plan_summary(lanes: Sequence[FullRunLane],
                        skipped: Sequence[Tuple[str, str]] = ()) -> List[str]:
    """Human lines for a plan: one per (tier, profile) segment in flight order
    with its lane count and measured p50 estimate, a total, and every skipped
    lane with its reason. Lanes with no measured wall are COUNTED, never guessed."""
    segments: List[Tuple[str, str]] = []
    stats: Dict[Tuple[str, str], List[float]] = {}
    unmeasured: Dict[Tuple[str, str], int] = {}
    for lane in lanes:
        key = (lane.tier, lane.profile)
        if key not in stats:
            segments.append(key)
            stats[key] = []
            unmeasured[key] = 0
        if lane.p50_seconds is None:
            unmeasured[key] += 1
        else:
            stats[key].append(lane.p50_seconds)
    out: List[str] = []
    for key in segments:
        n = len(stats[key]) + unmeasured[key]
        out.append("segment tier=%s profile=%s lanes=%d p50=%.1fh unmeasured=%d"
                   % (key[0], key[1], n, sum(stats[key]) / 3600.0, unmeasured[key]))
    total_p50 = sum(sum(v) for v in stats.values())
    total_unmeasured = sum(unmeasured.values())
    out.append("total lanes=%d p50=%.1fh (measured lanes only) unmeasured=%d skipped=%d"
               % (len(lanes), total_p50 / 3600.0, total_unmeasured, len(skipped)))
    for sid, reason in skipped:
        out.append("skipped %s: %s" % (sid, reason))
    return out


def _summary_fields(line: str) -> Optional[Tuple[str, str, str, int]]:
    """``(ended_iso, verdict, scenario_id, attempt)`` of a summary.txt line, or
    None when the line is not one."""
    parts = (line or "").split()
    if len(parts) < 4 or parts[1] not in KNOWN_VERDICTS or not parts[3].startswith("attempt="):
        return None
    try:
        attempt = int(parts[3][len("attempt="):])
    except ValueError:
        return None
    return parts[0], parts[1], parts[2], attempt


def full_run_latest_verdicts(summary_lines: Sequence[str], since_iso: str) -> Dict[str, Tuple[str, int]]:
    """Each scenario's LAST summary line at or after ``since_iso`` (the plan's
    start): ``{id: (verdict, attempt)}``. The stamps are the fixed-width
    ``%Y-%m-%dT%H:%M:%SZ`` form, so a string compare is a time compare."""
    latest: Dict[str, Tuple[str, int]] = {}
    for line in summary_lines:
        if is_shared_boot_refly(line):
            continue
        fields = _summary_fields(line)
        if fields is None or fields[0] < since_iso:
            continue
        latest[fields[2]] = (fields[1], fields[3])
    return latest


def full_run_done(verdict: str, attempt: int) -> bool:
    """Whether a lane's latest line in the window settles it for a resume. Only
    an INVALID can be retried (hlib.decide_retry), so an attempt-1 INVALID may be
    a retry the interrupted run never flew, or a refusal (an unprovisioned
    profile) the resume is meant to cure: either way it is flown again."""
    return not (verdict == "INVALID" and attempt < 2)


def full_run_remaining(plan_ids: Sequence[str], summary_lines: Sequence[str],
                       since_iso: str) -> List[str]:
    """The plan's ids a resume still has to fly, in plan order."""
    latest = full_run_latest_verdicts(summary_lines, since_iso)
    return [sid for sid in plan_ids
            if sid not in latest or not full_run_done(*latest[sid])]


def full_run_tally(plan_ids: Sequence[str], summary_lines: Sequence[str],
                   since_iso: str) -> str:
    """The whole planned run's standing, across every invocation (first + each
    resume): the latest verdict per plan lane, plus ``pending`` for lanes with
    no settled line yet."""
    latest = full_run_latest_verdicts(summary_lines, since_iso)
    counts: Dict[str, int] = {}
    pending = 0
    for sid in plan_ids:
        entry = latest.get(sid)
        if entry is None or not full_run_done(*entry):
            pending += 1
            continue
        counts[entry[0]] = counts.get(entry[0], 0) + 1
    text = format_tally(counts)
    return "%s pending=%d of %d" % (text, pending, len(plan_ids))


def full_run_pending_count(plan_ids: Sequence[str], summary_lines: Sequence[str],
                           since_iso: str) -> int:
    """How many plan lanes have no settled line in the window yet."""
    latest = full_run_latest_verdicts(summary_lines, since_iso)
    return sum(1 for sid in plan_ids
               if sid not in latest or not full_run_done(*latest[sid]))


def settle_full_run_outcome(outcome: TierRunOutcome, pending: int,
                            unknown_ids: Sequence[str]) -> TierRunOutcome:
    """A full-run invocation that exited GREEN while plan lanes are still
    unsettled did not fly the plan (a lane whose spec was renamed or deleted
    since the plan was made never gets a line, and every later resume would
    repeat it). That must read RED, naming the lanes. STOPPED and every red
    outcome already say the run is incomplete."""
    if outcome.outcome != OUTCOME_GREEN or pending <= 0:
        return outcome
    names = ""
    if unknown_ids:
        names = "; no spec carries %s (renamed or deleted since the plan)" % ", ".join(
            list(unknown_ids)[:10])
    return TierRunOutcome(OUTCOME_RED, "%s; %d plan lane(s) still unsettled after a green "
                                       "invocation%s" % (outcome.detail, pending, names))


def classify_admit_preflight(exit_code: int,
                             captured_lines: Sequence[str]) -> Optional[TierRunOutcome]:
    """None when ``run.py --admit-only`` admitted every profile and the venv;
    else NEEDS-PROVISION naming the exact command for each unfit piece (each
    drifted profile's provision line, the venv bootstrap), so the recovery is
    the right one per failure."""
    if exit_code == 0:
        return None
    drifted: List[str] = []
    venv = "n/a"
    for line in captured_lines:
        text = line or ""
        if "admit instance=" in text and "result=DRIFT" in text:
            profile = text.split("admit instance=", 1)[1].split()[0]
            if profile not in drifted:
                drifted.append(profile)
        if "venv-admit" in text and "result=" in text:
            venv = text.rsplit("result=", 1)[1].split()[0]
    hints = ["%s: %s" % (p, hlib.provision_command_hint(p))
             for p in sorted(drifted, key=_profile_rank)]
    if venv in ("MISSING", "DRIFT"):
        hints.append("mission venv %s: cd harness && python missions/bootstrap_venv.py" % venv)
    if not hints:
        hints.append("run.py --admit-only exited %d without naming an unfit profile; "
                     "read the log" % exit_code)
    return TierRunOutcome(
        OUTCOME_NEEDS_PROVISION,
        "full-run preflight: the stack is not fit (re-invoke with --provision to "
        "fix it from this worktree's build): " + "; ".join(hints))


def select_latest_plan(filenames: Sequence[str]) -> Optional[str]:
    """The newest ``full_<stamp>.plan.json`` among ``filenames``, by its stamp."""
    best: Optional[Tuple[datetime, str]] = None
    for name in filenames:
        if not (name.startswith(FULL_RUN + "_") and name.endswith(".plan.json")):
            continue
        stamp = name[len(FULL_RUN) + 1: -len(".plan.json")]
        try:
            when = datetime.strptime(stamp, LOG_STAMP_FORMAT)
        except ValueError:
            continue
        if best is None or when > best[0]:
            best = (when, name)
    return best[1] if best else None


# ---------------------------------------------------------------------------
# I/O shell
# ---------------------------------------------------------------------------


def console_write_default(text: str) -> None:
    """The real console write, isolated behind a name so TeeLog can be handed a
    failing one in tests without monkeypatching builtins."""
    print(text)
    sys.stdout.flush()


class TeeLog:
    """Runner log: every line goes to the console AND the dated tier-run log,
    flushed per line so the file is tail-able while a multi-hour tier runs.

    THE FILE IS THE RECORD OF TRUTH; THE CONSOLE IS BEST-EFFORT.

    This runner is started and left alone -- through an agent's or a shell
    wrapper's stdout pipe, a terminal that may be closed, a detached session,
    or (if ever scheduled) a console host that can vanish. Any of those can
    break the pipe underneath a multi-hour flight. An unguarded ``print`` then
    raises OSError out of ``raw`` and unwinds the whole run: no history line, no
    classification, and an orphaned run.py still holding the machine lock. Since
    the console is nobody's evidence once the human has walked away, console
    death is a DOWNGRADE (latch it, note it in the file, keep flying), never an
    outcome.
    """

    def __init__(self, path: str, console_write: Optional[Callable[[str], None]] = None):
        self.path = path
        # Latched on first console failure: one warn into the file, then never
        # touch the console again (a broken pipe stays broken, and retrying it
        # per line would raise on every subsequent write).
        self.console_dead = False
        self._console_write = console_write or console_write_default
        os.makedirs(os.path.dirname(path), exist_ok=True)
        self._fh = open(path, "a", encoding="utf-8")

    def _file_write(self, text: str) -> None:
        if self._fh is None:
            return
        try:
            self._fh.write(text + "\n")
            self._fh.flush()
        except (OSError, ValueError):
            # Both surfaces are now gone. Raising here would kill the run for a
            # LOG, which is the precise failure this class exists to prevent.
            # Drop the handle so we stop retrying a dead file every line.
            self._fh = None

    def raw(self, text: str) -> None:
        if not self.console_dead:
            try:
                self._console_write(text)
            except (OSError, ValueError) as exc:
                # ValueError covers "I/O operation on closed file", which is how
                # a closed stdout presents rather than OSError.
                self.console_dead = True
                self._file_write(CONSOLE_LOST_TEMPLATE % exc)
        self._file_write(text)

    def log(self, level: str, step: str, message: str) -> None:
        self.raw("[TierRun][%s][%s] %s" % (level, step, message))

    def info(self, step, msg):
        self.log("Info", step, msg)

    def warn(self, step, msg):
        self.log("Warn", step, msg)

    def error(self, step, msg):
        self.log("Error", step, msg)

    def close(self) -> None:
        if self._fh:
            self._fh.close()
            self._fh = None


def utcnow() -> datetime:
    return datetime.now(timezone.utc)


def utcnow_iso() -> str:
    return utcnow().strftime("%Y-%m-%dT%H:%M:%SZ")


def pid_alive(pid: int) -> bool:
    """Liveness probe for the lock preflight. FAILS CLOSED (mirrors
    ``run.py`` Runtime.pid_alive): if the probe cannot run, report ALIVE so the
    preflight skips rather than queueing behind a holder it failed to verify was
    gone. Parses the CSV pid COLUMN, not a substring of the whole row (a bare
    `str(pid) in text` also matches the Mem Usage column)."""
    try:
        out = subprocess.run(
            ["tasklist", "/FI", "PID eq %d" % pid, "/FO", "CSV", "/NH"],
            capture_output=True, text=True)
    except OSError:
        return True
    for row in (out.stdout or "").splitlines():
        cells = [c.strip('"') for c in row.split('","')]
        if len(cells) >= 2 and cells[1].strip() == str(pid):
            return True
    return False


def ksp_pid() -> Optional[int]:
    """Pid of a live ``KSP_x64.exe``, ``-1`` when one is alive but its pid did
    not parse, else None. Deliberately COARSE, exactly like run.py's zombie
    preflight: the probe cannot bind a pid to an install, so an interactive dev
    KSP also blocks a requested tier run -- correct on a one-GPU box, where it would
    perturb the flight anyway."""
    try:
        out = subprocess.run(
            ["tasklist", "/FI", "IMAGENAME eq KSP_x64.exe", "/FO", "CSV", "/NH"],
            capture_output=True, text=True)
    except OSError:
        return None
    text = out.stdout or ""
    if "KSP_x64.exe" not in text:
        return None
    for row in text.splitlines():
        cells = [c.strip('"') for c in row.split('","')]
        if cells and cells[0].startswith("KSP_x64"):
            try:
                return int(cells[1])
            except (IndexError, ValueError):
                return -1
    return -1


# SetThreadExecutionState flags (winbase.h).
_ES_CONTINUOUS = 0x80000000
_ES_SYSTEM_REQUIRED = 0x00000001


def assert_system_awake(log: TeeLog) -> bool:
    """Keep the machine awake for the whole invocation.

    You start a multi-hour tier and walk away; the idle timer then suspends the
    box roughly two minutes later -- mid boot, mid flight, mid verification --
    and a KSP that was asleep for four hours is not evidence of anything. The
    same hold covers the case where a future scheduler WAKES the machine to run
    (it would otherwise re-sleep on the same timer). ES_SYSTEM_REQUIRED with
    ES_CONTINUOUS holds the system awake until the flag is cleared (per THREAD,
    and the main thread lives for the whole run). DISPLAY sleep is deliberately
    NOT requested: the monitor powering off does not suspend KSP, and holding a
    display on for hours for nobody is rude to the hardware.

    Non-win32 and any ctypes failure degrade to a Warn and continue -- an
    unattended run that cannot pin the power state is still worth attempting.
    """
    if sys.platform != "win32":
        log.info("Power", "system-awake skipped: platform=%s (win32 only)" % sys.platform)
        return False
    try:
        import ctypes
        rc = ctypes.windll.kernel32.SetThreadExecutionState(
            _ES_CONTINUOUS | _ES_SYSTEM_REQUIRED)
    except Exception as exc:  # noqa: BLE001 - any ctypes trouble is non-fatal here
        log.warn("Power", "system-awake request failed (%s); the machine may sleep mid-run" % exc)
        return False
    if not rc:
        log.warn("Power", "system-awake request returned 0 (previous state unknown); "
                          "the machine may sleep mid-run")
        return False
    # rc is the PREVIOUS execution state. ctypes types the return as a signed
    # int, so ES_CONTINUOUS (0x80000000) comes back negative; mask it before
    # rendering or the log reads "prev=0x-80000000".
    log.info("Power", "system-awake asserted (ES_CONTINUOUS|ES_SYSTEM_REQUIRED, prev=0x%08X)"
             % (rc & 0xFFFFFFFF))
    return True


def release_system_awake(log: TeeLog) -> None:
    if sys.platform != "win32":
        return
    try:
        import ctypes
        ctypes.windll.kernel32.SetThreadExecutionState(_ES_CONTINUOUS)
        log.info("Power", "system-awake released")
    except Exception as exc:  # noqa: BLE001
        log.warn("Power", "system-awake release failed: %s" % exc)


def read_summary_lines(path: str = SUMMARY_PATH) -> List[str]:
    try:
        with open(path, "r", encoding="utf-8") as fh:
            return fh.read().splitlines()
    except OSError:
        return []


def append_history(line: str, log: Optional[TeeLog] = None) -> None:
    try:
        os.makedirs(TIER_RUNS_DIR, exist_ok=True)
        with open(HISTORY_PATH, "a", encoding="utf-8") as fh:
            fh.write(line + "\n")
    except OSError as exc:
        if log:
            log.error("History", "could not append to %s: %s" % (HISTORY_PATH, exc))


def refresh_index(log: TeeLog) -> None:
    """Refresh ``results/index.html``. run.py already does this after every
    attempt and after its own INVALID short-circuit, so this only matters on the
    paths where run.py never ran (a skip) -- but it is unconditional and cheap,
    and a stale index is exactly what a post-run review would misread.
    Failure-isolated, mirroring run.py's own sheet isolation: never changes the
    exit code."""
    try:
        import contact_sheet
        os.makedirs(RESULTS_DIR, exist_ok=True)
        path = contact_sheet.generate_index(RESULTS_DIR)
        log.info("Index", "contact-sheet index refreshed %s" % path)
    except Exception as exc:  # noqa: BLE001 - a sheet failure must never sink a run
        log.warn("Index", "contact-sheet index refresh failed: %s" % exc)


def rotate_tier_run_logs(log: TeeLog, keep_days: int = TIER_RUN_LOG_KEEP_DAYS) -> int:
    """Delete the runner's own stale logs. Scoped to ``results/tier-runs/*.log``
    and to names the strict parser recognises, so ``history.txt``, result JSONs,
    contact sheets and ``.claim`` stakes are structurally out of reach."""
    try:
        names = os.listdir(TIER_RUNS_DIR)
    except OSError:
        return 0
    stale = select_stale_tier_run_logs(names, utcnow(), keep_days)
    removed = 0
    for name in stale:
        try:
            os.remove(os.path.join(TIER_RUNS_DIR, name))
            removed += 1
        except OSError as exc:
            log.warn("Rotate", "could not remove %s: %s" % (name, exc))
    if removed:
        log.info("Rotate", "rotated %d tier-run log(s) older than %d days (%d candidate(s))"
                 % (removed, keep_days, len(stale)))
    return removed


def build_run_argv(tier: str, ids_file: Optional[str] = None) -> List[str]:
    """The run.py command line: ``--tier <tier>`` (with ``--shared-boot`` for the tiers
    in ``SHARED_BOOT_TIERS``), or ``--ids-file <path>`` for a planned full run. ``PARSEK_TIER_RUNPY_ARGS`` (test seam, see the module
    docstring) appends extra args; it can add flags but never removes the
    selection. With serial verification asked for (the env var or the seam's
    ``--serial-verify``) no boot is shared: run.py refuses the two together."""
    extra = shlex.split(os.environ.get("PARSEK_TIER_RUNPY_ARGS", "").strip())
    if ids_file:
        argv = [sys.executable, RUN_PY, "--ids-file", ids_file]
    else:
        argv = [sys.executable, RUN_PY, "--tier", tier]
        if tier in SHARED_BOOT_TIERS and hlib.pipelined_verify_enabled(
                os.environ, "--serial-verify" in extra):
            argv.append("--shared-boot")
    # The runner clears a stale stop request at ITS start (clear_stale_stop_request),
    # so one present when run.py starts was sent during this invocation (during a
    # long --provision, say) and must be honoured, not dropped as stale.
    argv.append("--keep-stop-request")
    return argv + extra


def build_admit_only_argv(ids_file: str) -> List[str]:
    """The read-only admission preflight over a planned run's selection. No
    PARSEK_TIER_RUNPY_ARGS here: the seam's ``--dry-run`` would replace the
    admit with a plan print."""
    return [sys.executable, RUN_PY, "--ids-file", ids_file, "--admit-only"]


def spawn_run(argv: Sequence[str], log: TeeLog,
              keep: Callable[[str], bool] = is_evidence_line) -> Tuple[int, List[str]]:
    """Run run.py, teeing its merged stdout/stderr into the runner log line by
    line, and return ``(exit_code, evidence_lines)``.

    NO TIMER HERE, deliberately. run.py's per-spec budgets own hang-killing, and
    Ctrl-C (or, under a scheduler, its ExecutionTimeLimit) is the outer backstop;
    a third timeout in the middle would only be able to kill a run WITHOUT
    writing its verdict.
    """
    evidence: List[str] = []
    proc = subprocess.Popen(list(argv), cwd=HARNESS_ROOT,
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                            text=True, bufsize=1, encoding="utf-8", errors="replace")
    if proc.stdout is not None:
        for raw in proc.stdout:
            line = raw.rstrip("\r\n")
            log.raw(line)
            if len(evidence) < EVIDENCE_LINE_CAP and keep(line):
                evidence.append(line)
        proc.stdout.close()
    return proc.wait(), evidence


def _finish(log: TeeLog, tier: str, outcome: TierRunOutcome, log_name: str) -> int:
    """Common tail: history line, index refresh, log rotation, exit code."""
    exit_code = outcome.exit_code
    line = format_history_line(utcnow_iso(), tier, outcome.outcome, exit_code,
                               outcome.detail, log_name)
    append_history(line, log)
    log.info("History", line)
    refresh_index(log)
    rotate_tier_run_logs(log)
    log.info("Done", "tier=%s outcome=%s exit=%d" % (tier, outcome.outcome, exit_code))
    return exit_code


def preflight_machine(log: TeeLog) -> Optional[TierRunOutcome]:
    """The advisory lock + live-KSP preflight (run.py's own acquire stays
    authoritative). None to proceed, else the SKIPPED outcome to finish with."""
    lock_path = machinelock.lock_path_for(UMBRELLA_ROOT)
    existing = machinelock.read_lock(lock_path)
    proceed, reason = evaluate_lock_preflight(existing, os.getpid(), time.time(),
                                              pid_alive)
    if not proceed:
        holder = machinelock.describe_holder(existing)
        log.warn("Preflight", "SKIP: machine lock held (%s) -- not queueing behind "
                              "the holder (%s, lock=%s)" % (holder, reason, lock_path))
        return TierRunOutcome(OUTCOME_SKIPPED, "machine lock held (%s)" % holder)
    log.info("Preflight", "machine lock free (decision=%s, lock=%s)" % (reason, lock_path))

    live_lease = leaseio.first_live_lease(UMBRELLA_ROOT, time.time(), pid_alive)
    if live_lease is not None:
        detail = leases.describe_lease(live_lease, time.time())
        log.warn("Preflight", "SKIP: a copy lease is live (%s) -- a tier run needs the "
                              "whole machine; not queueing" % detail)
        return TierRunOutcome(OUTCOME_SKIPPED, "copy lease live (%s)" % detail)

    busy = ksp_pid()
    if busy is not None:
        log.warn("Preflight", "SKIP: KSP_x64.exe already running (pid=%s; interactive "
                              "session or zombie) -- not queueing" % busy)
        return TierRunOutcome(OUTCOME_SKIPPED, "KSP_x64.exe alive (pid=%s)" % busy)
    log.info("Preflight", "no live KSP_x64.exe; proceeding")
    return None


def invoke_and_classify(log: TeeLog, argv: Sequence[str]) -> Tuple[TierRunOutcome, List[str]]:
    """Spawn run.py, classify the invocation (stop requests included). Returns
    the outcome and the new summary lines."""
    before = len(read_summary_lines())
    log.info("Invoke", "spawning %s (cwd=%s, summary lines before=%d)"
             % (" ".join(argv), HARNESS_ROOT, before))
    started = time.time()
    exit_code, evidence = spawn_run(argv, log)
    elapsed = int(round(time.time() - started))
    new_lines = read_summary_lines()[before:]
    log.info("Invoke", "run.py exited %d after %ds; %d new summary line(s)"
             % (exit_code, elapsed, len(new_lines)))
    outcome = apply_stop_request(classify_outcome(exit_code, new_lines, evidence), evidence)
    level = log.info if outcome.outcome == OUTCOME_GREEN else log.warn
    level("Classify", "%s: %s" % (outcome.outcome, outcome.detail))
    return outcome, new_lines


def run(tier: str, log: TeeLog, log_name: str) -> int:
    log.info("Start", "tier-run tier=%s harness=%s umbrella=%s python=%s"
             % (tier, HARNESS_ROOT, UMBRELLA_ROOT, sys.executable))
    assert_system_awake(log)
    try:
        skip = preflight_machine(log)
        if skip is not None:
            return _finish(log, tier, skip, log_name)
        clear_stale_stop_request(log)
        outcome, _ = invoke_and_classify(log, build_run_argv(tier))
        return _finish(log, tier, outcome, log_name)
    finally:
        release_system_awake(log)


# ---------------------------------------------------------------------------
# Full run I/O
# ---------------------------------------------------------------------------


def load_specs() -> List[Dict]:
    """Every scenario spec, in file order (the same walk as run.load_all_specs,
    kept here so the runner does not import run.py)."""
    import tomllib
    specs: List[Dict] = []
    for name in sorted(os.listdir(SCENARIOS_DIR)):
        if not name.endswith(".toml"):
            continue
        with open(os.path.join(SCENARIOS_DIR, name), "rb") as fh:
            spec = tomllib.load(fh)
        spec["_path"] = os.path.join(SCENARIOS_DIR, name)
        specs.append(spec)
    return specs


def load_durations() -> Dict[str, Dict]:
    try:
        with open(DURATION_PATH, "r", encoding="utf-8") as fh:
            data = json.load(fh)
    except (OSError, ValueError):
        return {}
    scenarios = data.get("scenarios") if isinstance(data, dict) else None
    return scenarios if isinstance(scenarios, dict) else {}


def local_fixture_staged(template: str) -> bool:
    return os.path.isdir(os.path.join(HARNESS_ROOT, template.replace("/", os.sep)))


def git_head() -> str:
    try:
        out = subprocess.run(["git", "rev-parse", "HEAD"], cwd=WORKTREE_ROOT,
                             capture_output=True, text=True)
        return (out.stdout or "").strip() or "unknown"
    except OSError:
        return "unknown"


def write_text(path: str, text: str) -> None:
    os.makedirs(os.path.dirname(path), exist_ok=True)
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8", newline="\n") as fh:
        fh.write(text)
    os.replace(tmp, path)


def write_ids_file(path: str, ids: Sequence[str], header: str) -> None:
    write_text(path, "# %s\n%s\n" % (header, "\n".join(ids)))


def new_full_plan(log: TeeLog, stamp: str, started_iso: str,
                  preview: bool = False) -> Tuple[Dict, str]:
    """Plan a fresh full run and write its plan file. Returns the plan dict and
    the plan file name. A ``preview`` (``--plan-only``) is written under a name
    ``--resume`` never picks, so a look at the plan cannot hijack the resume of
    the real run."""
    specs = load_specs()
    plan = plan_full_run(specs, load_durations(), local_fixture_staged)
    for line in format_plan_summary(plan.lanes, plan.skipped):
        log.info("Plan", line)
    record = {
        "schema": PLAN_SCHEMA,
        "createdUtc": started_iso,
        "gitHead": git_head(),
        "specCount": len(specs),
        "ids": plan.ids,
        "lanes": [{"id": l.scenario_id, "tier": l.tier, "profile": l.profile,
                   "p50": l.p50_seconds} for l in plan.lanes],
        "skipped": [{"id": sid, "reason": reason} for sid, reason in plan.skipped],
    }
    name = "%s_%s.%s" % (FULL_RUN, stamp, "preview.json" if preview else "plan.json")
    write_text(os.path.join(TIER_RUNS_DIR, name), json.dumps(record, indent=2) + "\n")
    log.info("Plan", "plan written %s (gitHead=%s)" % (name, record["gitHead"]))
    return record, name


def load_full_plan(resume: str) -> Tuple[Optional[Dict], str]:
    """``(plan, name)`` for ``--resume`` (``latest`` = the newest plan file)."""
    if resume == "latest":
        try:
            name = select_latest_plan(os.listdir(TIER_RUNS_DIR))
        except OSError:
            name = None
        if name is None:
            return None, "no %s_*.plan.json under %s" % (FULL_RUN, TIER_RUNS_DIR)
        path = os.path.join(TIER_RUNS_DIR, name)
    else:
        path = resume if os.path.isabs(resume) else os.path.join(TIER_RUNS_DIR, resume)
        name = os.path.basename(path)
    try:
        with open(path, "r", encoding="utf-8") as fh:
            plan = json.load(fh)
    except (OSError, ValueError) as exc:
        return None, "cannot read plan %s: %s" % (path, exc)
    if not isinstance(plan, dict) or plan.get("schema") != PLAN_SCHEMA:
        return None, "plan %s is not a %s file" % (path, PLAN_SCHEMA)
    return plan, name


def provision_stack(log: TeeLog, profiles: Sequence[str], needs_venv: bool) -> Optional[TierRunOutcome]:
    """``--provision``: provision each profile (reference first) from THIS
    worktree's build, then bootstrap the mission venv when the plan holds an
    autopilot lane. None on success, else NEEDS-PROVISION naming the step."""
    steps: List[Tuple[str, List[str]]] = [
        ("provision %s" % p, [sys.executable, PROVISION_PY, "--profile", p]) for p in profiles]
    if needs_venv:
        steps.append(("bootstrap mission venv", [sys.executable, BOOTSTRAP_VENV_PY]))
    for label, argv in steps:
        log.info("Provision", "%s: %s" % (label, " ".join(argv)))
        code, _ = spawn_run(argv, log)
        if code != 0:
            log.error("Provision", "%s exited %d" % (label, code))
            return TierRunOutcome(OUTCOME_NEEDS_PROVISION,
                                  "--provision: %s exited %d; nothing flew (read the log)"
                                  % (label, code))
        log.info("Provision", "%s: done" % label)
    return None


def run_full(log: TeeLog, log_name: str, stamp: str, resume: Optional[str],
             provision: bool, plan_only: bool) -> int:
    log.info("Start", "full-run harness=%s umbrella=%s python=%s resume=%s provision=%s "
                      "planOnly=%s" % (HARNESS_ROOT, UMBRELLA_ROOT, sys.executable,
                                       resume or "-", provision, plan_only))
    started_iso = utcnow_iso()
    assert_system_awake(log)
    try:
        if not plan_only:
            skip = preflight_machine(log)
            if skip is not None:
                return _finish(log, FULL_RUN, skip, log_name)
            clear_stale_stop_request(log)

        if resume:
            plan, plan_name = load_full_plan(resume)
            if plan is None:
                return _finish(log, FULL_RUN, TierRunOutcome(
                    OUTCOME_ERROR, "--resume: %s" % plan_name), log_name)
            since = str(plan.get("createdUtc"))
            ids = full_run_remaining(list(plan.get("ids") or []), read_summary_lines(), since)
            log.info("Plan", "resuming %s (started %s, gitHead=%s): %d of %d lane(s) left"
                     % (plan_name, since, plan.get("gitHead"), len(ids),
                        len(plan.get("ids") or [])))
            if plan.get("gitHead") != git_head():
                log.warn("Plan", "this worktree is at %s, the plan was made at %s; the "
                                 "resumed lanes fly whatever the instances carry now"
                         % (git_head(), plan.get("gitHead")))
        else:
            plan, plan_name = new_full_plan(log, stamp, started_iso, preview=plan_only)
            since = started_iso
            ids = list(plan["ids"])
        plan_ids = list(plan.get("ids") or [])
        lanes = plan.get("lanes") or []
        remaining = set(ids)
        profiles = sorted({str(l.get("profile")) for l in lanes if l.get("id") in remaining},
                          key=_profile_rank)

        if not ids:
            tally = full_run_tally(plan_ids, read_summary_lines(), since)
            if plan_only:
                log.info("Done", "plan-only: plan %s has no lane left (%s)" % (plan_name, tally))
                return EXIT_GREEN
            return _finish(log, FULL_RUN, TierRunOutcome(
                OUTCOME_SKIPPED, "plan %s has no lane left to fly (%s)" % (plan_name, tally)),
                log_name)

        ids_path = os.path.join(TIER_RUNS_DIR, "%s_%s.%s" % (
            FULL_RUN, stamp, "preview.ids" if plan_only else "ids"))
        write_ids_file(ids_path, ids, "full run plan %s, %d lane(s)" % (plan_name, len(ids)))

        if provision and not plan_only:
            needs_venv = _plan_needs_venv(ids)
            failed = provision_stack(log, provision_profiles(profiles), needs_venv)
            if failed is not None:
                return _finish(log, FULL_RUN, failed, log_name)
            stopped = consume_stop_request(log, "after provisioning")
            if stopped is not None:
                return _finish(log, FULL_RUN, stopped, log_name)

        code, evidence = spawn_run(build_admit_only_argv(ids_path), log,
                                   keep=lambda l: "admit" in l)
        unfit = classify_admit_preflight(code, evidence)
        if plan_only:
            log.info("Done", "plan-only: %d lane(s) planned in %s, admission %s; nothing flew"
                     % (len(ids), plan_name, "OK" if unfit is None else "UNFIT: " + unfit.detail))
            return EXIT_GREEN if unfit is None else EXIT_NEEDS_PROVISION
        if unfit is not None:
            log.warn("Preflight", unfit.detail)
            return _finish(log, FULL_RUN, unfit, log_name)
        stopped = consume_stop_request(log, "after the admission preflight")
        if stopped is not None:
            return _finish(log, FULL_RUN, stopped, log_name)

        known = {s.get("id") for s in load_specs()}
        unknown_ids = [sid for sid in ids if sid not in known]
        if unknown_ids:
            log.warn("Plan", "%d plan lane(s) name no loaded spec (renamed or deleted since "
                             "the plan was made); they cannot fly: %s"
                     % (len(unknown_ids), unknown_ids))
        outcome, _ = invoke_and_classify(log, build_run_argv(FULL_RUN, ids_file=ids_path))
        lines_after = read_summary_lines()
        tally = full_run_tally(plan_ids, lines_after, since)
        log.info("Plan", "full run %s standing: %s" % (plan_name, tally))
        outcome = settle_full_run_outcome(
            outcome, full_run_pending_count(plan_ids, lines_after, since), unknown_ids)
        outcome = TierRunOutcome(outcome.outcome, "%s; plan=%s whole-run=[%s]"
                                 % (outcome.detail, plan_name, tally))
        return _finish(log, FULL_RUN, outcome, log_name)
    finally:
        release_system_awake(log)


def _plan_needs_venv(ids: Sequence[str]) -> bool:
    wanted = set(ids)
    return any(spec.get("id") in wanted
               and (spec.get("driver", {}) or {}).get("kind") == "autopilot"
               for spec in load_specs())


def clear_stale_stop_request(log: TeeLog) -> None:
    """A stop request present when the runner starts belongs to a run that already
    ended; drop it so a request made from now on is unambiguous."""
    if os.path.exists(STOP_REQUEST_PATH):
        try:
            os.remove(STOP_REQUEST_PATH)
            log.info("Stop", "removed a stale stop request left by an earlier run: %s"
                     % STOP_REQUEST_PATH)
        except OSError as exc:
            log.warn("Stop", "could not remove a stale stop request %s: %s"
                     % (STOP_REQUEST_PATH, exc))


def consume_stop_request(log: TeeLog, phase: str) -> Optional[TierRunOutcome]:
    """Honour a stop request between the runner's own phases (before run.py ever
    starts): STOPPED, with the request consumed. None when none is pending."""
    if not os.path.exists(STOP_REQUEST_PATH):
        return None
    try:
        os.remove(STOP_REQUEST_PATH)
    except OSError as exc:
        log.warn("Stop", "stop request %s could not be removed (%s); honouring it anyway"
                 % (STOP_REQUEST_PATH, exc))
    log.warn("Stop", "%s %s; no lane flew" % (hlib.STOP_HONOURED_MARKER, phase))
    return TierRunOutcome(OUTCOME_STOPPED, "stopped by request %s; nothing flew" % phase)


def request_stop() -> int:
    """``--stop``: drop the stop-request file the running selection polls at each
    lane boundary. Takes no lock and starts nothing."""
    try:
        write_text(STOP_REQUEST_PATH, "requested %s by pid %d\n" % (utcnow_iso(), os.getpid()))
    except OSError as exc:
        console_write_default("[TierRun][Error][Stop] could not write %s: %s"
                              % (STOP_REQUEST_PATH, exc))
        return EXIT_ERROR
    console_write_default("[TierRun][Info][Stop] stop requested (%s): the running selection "
                          "finishes its current lane and stops; a planned full run continues "
                          "with --tier full --resume" % STOP_REQUEST_PATH)
    return EXIT_GREEN


def main(argv: Optional[Sequence[str]] = None) -> int:
    parser = argparse.ArgumentParser(
        description="Fly one Parsek automated-test harness tier on request "
                    "(see the run-tier project skill)",
        formatter_class=argparse.RawDescriptionHelpFormatter,
        epilog=("exit codes:\n"
                "  0  GREEN            every selected scenario terminated green\n"
                "  1  RED              a finding, a KILLED, an XPASS, or nothing flew\n"
                "  2  NEEDS-PROVISION  the instance is not fit; provisioning is a HUMAN call\n"
                "  3  SKIPPED          machine lock held / a KSP is running; nothing attempted\n"
                "     STOPPED          (also 3) a --stop request ended the selection early\n"
                "  4  ERROR            the runner itself broke\n"))
    parser.add_argument("--tier", choices=list(RUN_CHOICES),
                        help="which tier to fly (exact tier match; "
                             "run.py's own --tier accepts any string and silently "
                             "selects zero on a typo, which is why this is a choices set), "
                             "or `full` for every lane of every tier")
    parser.add_argument("--resume", nargs="?", const="latest", metavar="PLAN",
                        help="--tier full only: continue the newest full_*.plan.json (or "
                             "the named one), flying only its lanes with no settled result")
    parser.add_argument("--provision", action="store_true",
                        help="--tier full only: provision every profile the plan flies "
                             "from THIS worktree's build and bootstrap the mission venv "
                             "before flying (an explicit opt-in to POLICY 2's exception)")
    parser.add_argument("--plan-only", action="store_true",
                        help="--tier full only: write and print the plan and run the "
                             "admission preflight; fly nothing, take no lock")
    parser.add_argument("--stop", action="store_true",
                        help="ask the running selection to stop at its next lane boundary")
    args = parser.parse_args(argv)

    if args.stop:
        if args.tier or args.resume or args.provision or args.plan_only:
            parser.error("--stop takes no other option")
        return request_stop()
    if not args.tier:
        parser.error("--tier is required (or --stop)")
    if args.tier != FULL_RUN and (args.resume or args.provision or args.plan_only):
        parser.error("--resume / --provision / --plan-only apply to --tier full only")
    if args.plan_only and args.provision:
        parser.error("--plan-only flies nothing and provisions nothing")

    stamp = utcnow().strftime(LOG_STAMP_FORMAT)
    log_name = "%s_%s.log" % (args.tier, stamp)
    log_path = os.path.join(TIER_RUNS_DIR, log_name)
    log: Optional[TeeLog] = None
    try:
        log = TeeLog(log_path)
        if args.tier == FULL_RUN:
            return run_full(log, log_name, stamp, args.resume, args.provision,
                            args.plan_only)
        return run(args.tier, log, log_name)
    except Exception:  # noqa: BLE001 - an internal fault must still leave a history line
        # ORDER IS LOAD-BEARING: the history line is appended FIRST, before any
        # attempt to report the fault. Reporting is an I/O act that can itself
        # fail (the very pipe that broke may be what threw us in here), and a
        # handler that dies while announcing a problem leaves no trace of the
        # problem at all. `log=None` keeps this append off the logger entirely.
        detail = "runner internal error: %s" % traceback.format_exc(limit=3).replace("\n", " | ")
        append_history(format_history_line(utcnow_iso(), args.tier, OUTCOME_ERROR,
                                           EXIT_ERROR, detail, log_name), None)
        # Belt AND braces: TeeLog no longer raises on console loss, but this
        # handler must hold even if the logger is broken in a way it does not
        # model, so the announcement can never change the outcome.
        try:
            if log:
                log.error("Error", detail)
            else:
                console_write_default("[TierRun][Error][Error] %s" % detail)
        except Exception:  # noqa: BLE001
            pass
        return EXIT_ERROR
    finally:
        if log:
            log.close()


if __name__ == "__main__":
    sys.exit(main())
