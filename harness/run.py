"""M-A5 automated-testing harness orchestrator (the thin I/O shell).

This is the imperative half of module M-A5: run.py owns everything OUTSIDE KSP
(process launch, channel-file tail, process-tree kill, fixture copy, subprocess
the ps1/py verifiers, result + coverage writes) and delegates EVERY decision to
the pure ``hlib`` library (the M-A5 analogue of provlib.py). It never links kRPC,
never parses a .sfs for a verdict, never reaches into KSP memory: its only
channels into a running game are the launch env vars, the M-A2 command/response
files, and the files KSP leaves on disk (KSP.log, the save, the results file, the
analyzer report).

Design authority: docs/dev/design-autotest-harness-core.md (Module M-A5). The
KSP-process functions and the external verifier subprocesses sit behind a small
injectable ``Runtime`` seam so a fake-KSP stub (test_run_smoke.py) can drive the
whole loop with no real game.

Two invariants shape the shell (design Mental Model):
  - The seam + hooks own everything inside KSP; run.py owns everything outside.
  - A run never hangs and never lies: every wait has a budget, expiry kills the
    process tree -> KILLED, and every verdict is derived from an explicit signal
    the verifier chain read and logged.

ASCII only; stdlib only (plus hlib + provlib, the pure siblings).
"""

from __future__ import annotations

import argparse
import filecmp
import gzip
import json
import os
import shutil
import socket
import subprocess
import sys
import threading
import time
import tomllib
import zlib
from collections import deque
from datetime import datetime, timedelta, timezone
from typing import Any, Callable, Dict, List, Optional, Sequence, Set, Tuple

HERE = os.path.dirname(os.path.abspath(__file__))
LIB_DIR = os.path.join(HERE, "lib")
PROVISION_DIR = os.path.join(HERE, "provision")
for _p in (LIB_DIR, PROVISION_DIR):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import campaign  # noqa: E402  (the campaign-chain decisions behind --stage-from)
import ghostlife  # noqa: E402  (the pure sibling behind the ghostLifecycle row)
import flightcensus  # noqa: E402  (the pure sibling behind the flightCensus row)
import careercmp  # noqa: E402  (the pure career comparer behind the careerCompare row)
import soakcheck  # noqa: E402  (the pure leak-soak judge behind the soak row)
import foldersync  # noqa: E402  (the sync client of a pair-synced half)
import hlib  # noqa: E402
import ledgerverify  # noqa: E402  (the ledger-oracle verifier's decision core, shared with mutledger)
import partparity  # noqa: E402  (the part ghost parity pure sibling behind the partParity row)
import partparityread  # noqa: E402  (its gate for a label with a read list instead of bands)
import missionverify  # noqa: E402  (the mission-verdict decision core, shared with mutmission)
import machinelock  # noqa: E402  (shared lock I/O; pure decisions live in provlib)
import leaseio  # noqa: E402  (copy-lease file I/O; pure decisions live in lib/leases)
import leases  # noqa: E402  (the copy-lease contract: one thread owns one install copy)
import parallel  # noqa: E402  (exclusive-lane detection and the window-mode resolution)
import oracle  # noqa: E402
import outsidelinks  # noqa: E402  (a copy that leads outside the umbrella is refused at ADMIT)
import krpcdocs  # noqa: E402  (hides kRPC's doc XML from the boot: about 4 s a boot)
import provlib  # noqa: E402
import raceoverlay  # noqa: E402  (the pure half of `[fixture.raceOverlay]`, multiplayer T-48)
import raceparse  # noqa: E402  (the race evaluator behind the raceParse row, multiplayer T-38)
import raceboard  # noqa: E402  (the board oracle behind the raceBoardOracle row, multiplayer T-51)
import racestructure  # noqa: E402  (its structure facets, multiplayer T-21)
import racestats  # noqa: E402  (the counted numbers worked out again, behind the raceStats row, R9-06)
import resultstrim  # noqa: E402  (which old results a document cites; the trim by age)
import rendercompose  # noqa: E402  (the M-A7 pure sibling behind the renderCompose row)
import savepatch  # noqa: E402  (the pure FLIGHTSTATE patcher behind [[fixture.liveState]])
import sharedboot  # noqa: E402
import slimrun  # noqa: E402  (what a flight on an operator-local fixture keeps)
import slotrun  # noqa: E402  (install-slot decisions: ports, runner token, launch args, report)
import slots  # noqa: E402  (the install-slot contract shared with provision and the runner)
import samplingq  # noqa: E402  (the recording-sampling measures behind the saveParse row's sampling block)
import saveparse  # noqa: E402
import watchlane  # noqa: E402  (the attended hold mode and the watch-lane generator)

# ---------------------------------------------------------------------------
# Path layout (mirrors provision.py so the harness and the provisioner agree on
# the umbrella / instance geometry).
# ---------------------------------------------------------------------------

HARNESS_ROOT = HERE
WORKTREE_ROOT = os.path.abspath(os.path.join(HARNESS_ROOT, ".."))
DEFAULT_UMBRELLA_ROOT = os.path.abspath(os.path.join(WORKTREE_ROOT, ".."))
SCRIPTS_DIR = os.path.join(WORKTREE_ROOT, "scripts")
SCENARIOS_DIR = os.path.join(HARNESS_ROOT, "scenarios")
REGISTRY_PATH = os.path.join(HARNESS_ROOT, "coverage", "registry.toml")
RESULTS_DIR = os.path.join(HARNESS_ROOT, "results")
COVERAGE_DIR = os.path.join(HARNESS_ROOT, "coverage")
FIXTURES_DIR = os.path.join(HARNESS_ROOT, "fixtures")
# The shared craft library + its per-save manifest. A craft used by two or more
# save fixtures is committed ONCE here and overlaid into the staged save (see
# shared-ships.toml's header for why, and hlib.plan_shared_ship_overlay for the
# pure resolution).
SHIPS_DIR = os.path.join(FIXTURES_DIR, hlib.SHARED_SHIPS_DIRNAME)
# Committed race shared folders (`[fixture.race] sharedFolder = "fixtures/race/<n>"`).
RACE_FIXTURES_DIR = os.path.join(FIXTURES_DIR, "race")
# Committed race overlays (`[fixture.raceOverlay] from = "fixtures/race-overlay/<n>"`).
RACE_OVERLAYS_DIR = os.path.join(FIXTURES_DIR, "race-overlay")
SHARED_SHIPS_PATH = os.path.join(FIXTURES_DIR, hlib.SHARED_SHIPS_MANIFEST_NAME)
PROFILES_DIR = os.path.join(PROVISION_DIR, "profiles")
TOOLS_DIR = os.path.join(HARNESS_ROOT, "tools")

# M-B1 mission library (design "Mission Library"). The autopilot missions, the
# pure mlib decision core, the pinned requirements, and the vendored venv all live
# under harness/missions/. run.py NEVER imports anything from the venv: it resolves
# schemas (shell-side spec admission), admits the venv stamp (pre-launch ADMIT),
# and spawns the mission as an isolated SUBPROCESS with the venv python.
MISSIONS_DIR = os.path.join(HARNESS_ROOT, "missions")
VENV_DIR = os.path.join(MISSIONS_DIR, ".venv")
# venv python per the design mental model: .venv/Scripts/python on win32,
# .venv/bin/python elsewhere.
VENV_PYTHON = (os.path.join(VENV_DIR, "Scripts", "python.exe")
               if sys.platform == "win32" else os.path.join(VENV_DIR, "bin", "python"))
VENV_STAMP_PATH = os.path.join(VENV_DIR, ".venv-stamp.json")
REQUIREMENTS_PATH = os.path.join(MISSIONS_DIR, "requirements.txt")

# The mission-result JSON schema run.py accepts (design Data Model "Mission
# result": schema = 1). run.py must NOT import mlib (it stays stdlib + hlib/provlib
# only, never links the mission package), so this is an INLINE mirror of
# mlib.MISSION_RESULT_SCHEMA, defined in missionverify; a result carrying a
# different schema is treated as unreadable (fail-closed), never mis-parsed.
MISSION_RESULT_SCHEMA = missionverify.MISSION_RESULT_SCHEMA

# kRPC endpoint (design "Connection lifecycle" item 1). Before every launch run.py
# stamps the instance's kRPC settings with its install slot's ports
# (slotrun.krpc_ports_for_instance: stock-minimal copy 1 keeps 50000 / 50001) and
# hands the same ports to the mission.
DEFAULT_RPC_HOST = "127.0.0.1"
DEFAULT_RPC_PORT, DEFAULT_STREAM_PORT = slotrun.DEFAULT_KRPC_PORTS
# The pre-launch "port already in use" probe's connect timeout.
PORT_PROBE_TIMEOUT_SECONDS = 0.5

# Per-verifier wall-clock timeouts (design S14): distinct from the KSP run budget
# (already spent by the time the chain starts). A verifier subprocess that exceeds
# its timeout is killed and its result is INVALID(tooling), never a silent PASS.
ANALYZER_TIMEOUT_SECONDS = 900
LOGVALIDATE_TIMEOUT_SECONDS = 600
COLLECT_LOGS_TIMEOUT_SECONDS = 600
INJECT_TIMEOUT_SECONDS = 600
# The selection-start build of Parsek.Tests (HARNESS-OVERHEAD). Every later verifier
# runs with -NoBuild behind it, so it gets the same ceiling as the slowest verifier.
TESTS_BUILD_TIMEOUT_SECONDS = 900
TESTS_PROJECT_PATH = os.path.join(WORKTREE_ROOT, "Source", "Parsek.Tests", "Parsek.Tests.csproj")
TESTS_ASSEMBLY_PATH = os.path.join(WORKTREE_ROOT, "Source", "Parsek.Tests",
                                   "bin", "Debug", "net472", "Parsek.Tests.dll")

# Fixture-injection presets run.py will drive, and the RP quicksave sidecar each one
# MUST leave on disk (the fail-closed postcondition; a preset with no RP maps to None).
# Keep in step with scripts/inject-recordings.ps1's $injectFilterByPreset.
# HONEST LIMIT (an earlier draft of this comment claimed the opposite):
# hlib.validate_spec checks a spec against hlib's OWN INJECTED_RECORDINGS tuple, NOT
# against this table. A preset added there but missed here would validate clean,
# stage with NO injection and NO postcondition check, and the run would boot against
# an un-injected save - the HARNESS-INJECT-FAILS-OPEN shape. The sync is asserted by
# harness/lib/test_injection_preset_sync.py across all FOUR surfaces (hlib tuple,
# this table, the ps1 filter map, the xUnit Inject* facts).
RP_SIDECAR_BY_PRESET = {
    "all-synthetic": None,
    "rewind-b9": "rp_b9_root",
    "rewind-crew-loss": "rp_cl_root",
    # S4.2's world-preservation RP: the only sidecar carrying an unrelated fleet.
    "refly-world-preservation": "rp_wp_root",
    # The S1.8 SoiCrossingPlayback corpus: a committed tree only, no RP.
    "looped-interplanetary": None,
    # S1.9's part-showcase corpus: every "Part Showcase - <part>" row and nothing
    # else, committed trees only, no RP.
    "part-showcase": None,
    # S0.9's AUTOMERGE-ON-BY-DEFAULT fixture: one tree under the `isActive` marker
    # (a NON-Finalized pending tree on disk), no RP.
    "pending-limbo-tree": None,
    # RL-1's live-PID loop-anchor recording: a committed tree only, no RP.
    "relative-loop": None,
    # SPW-11's single-point-hold host: one committed one-point recording, no RP.
    "single-point-hold": None,
    # EX-2's single-point hold with the widened spawn box: same shape, no RP.
    "single-point-hold-wide": None,
    # SS-1's spawn-safety pair: two committed single-recording trees, no RP.
    "spawn-safety": None,
    # RSC-1's Real Spawn Control candidate: one committed landed recording, no RP.
    "spawn-control-target": None,
    # RSC-4's looped Real Spawn Control candidate: one committed landed recording, no RP.
    "spawn-control-loop": None,
    # HV-1's M2 synthetic drill-run tree alone: a committed tree only, no RP.
    "drill-harvest-route": None,
    # CI-5's background-claim tree: one committed two-recording tree, no RP.
    "background-claim": None,
    # CN-1 / CN-1T's three relay copies: three committed single-recording trees, no RP.
    "ghost-commnet-relay": None,
    # CN-2's three recordings on the Duna probe's orbit: three committed trees, no RP.
    "ghost-commnet-live": None,
    # CN-3's deploy / destroyed / held relays: three committed trees, no RP.
    "ghost-commnet-timeline": None,
    # LAB-11's one relay recording on lab-lko-relay: one committed tree, no RP.
    "ghost-commnet-lab": None,
    # OC-1's per-recording overlap-cap loop: one committed tree, no RP.
    "overlap-cap": None,
    # SLM-1's standalone non-overlap orbital loop: one committed tree, no RP.
    "standalone-loop-map": None,
    # SLE-1's two standalone loops (a crash, a wait): two committed trees, no RP.
    "standalone-loop-ends": None,
    # LCO-1's flight to Dres that brakes low and stays in orbit: one committed tree, no RP.
    "low-capture-orbit": None,
    # LCO-2's flight to Dres that brakes low, circles and lands: one committed tree of four rows, no RP.
    "low-capture-landing": None,
    # V3M's flight that lands straight on Moho: one committed tree, no RP.
    "moho-direct-landing": None,
    # RB-1 / RB-3's resurrection RP: the two-slot tree under rp_rb_root, whose
    # quicksave re-admits the host's own Jumping Flea.
    "rewind-readback": "rp_rb_root",
    # VB-1's eight in-window probe ghosts: eight committed trees, no RP.
    "vessel-budget": None,
    # CI-6's chain-tip-recovery tree: one committed two-recording tree, no RP.
    "chain-tip-recovery": None,
    # CI-9's chain-tip-dock tree: one committed two-recording tree, no RP.
    "chain-tip-dock": None,
    # RSC-5's and RSC-6's chain-station trees: two committed two-recording trees of one station, no RP.
    "chain-station": None,
    # RSC-7's station-raised trees: that station, raised by its second flight, and a buoy. No RP.
    "station-raised": None,
    # RSC-8's parked-hopper tree: one committed recording, no RP.
    "parked-hopper": None,
    # The Warp to Real stress ships (RSC-9 to RSC-15): two-recording trees, no RP.
    "station-long-life": None,
    "stations-in-a-row": None,
    "stations-at-the-limits": None,
    "group-around-the-player": None,
    # RSC-17's two parked probes: single-recording trees, no RP.
    "parked-for-years": None,
    "stations-other-orbits": None,
    "stations-other-bodies": None,
    # CI-16's depot and the docking mission: two committed trees, no RP.
    "depot-docked-elsewhere": None,
    # CSB-1's chain-born-later tree: one committed two-recording tree, no RP.
    "chain-born-later": None,
    # LS-1's launch-site-claim tree: one committed two-recording tree, no RP.
    "launch-site-claim": None,
    # RS-1's substitute: one committed tree APPENDED to a recorded host, no RP.
    "rescan-substitute": None,
    # RDK-9's visit by a crew ship: one committed tree APPENDED to a recorded host, no RP.
    "docked-pair-visited": None,
    # WSH-15's visit that is over before the rewind: one committed tree APPENDED to dkn-drift-dock-lko, no RP.
    "drift-station-visited": None,
    # SR-3's visit that is over before the launch: one committed tree APPENDED to miner-rover-pad, no RP.
    "depot-visited": None,
    # RVR-28's old supply route: a ROUTE and its event log APPENDED to a recorded host, no
    # recording and no RP.
    "old-ground-route": None,
    # RVR-31's longer docked stay: times moved in a recorded host's own recordings, no recording
    # added and no RP.
    "long-last-stay": None,
    # RSC-2's leaves-departure recording: one committed single-recording tree, no RP.
    "leaves-departure": None,
    # The spawn-room recording, ~6 m ahead of the Kerbal X or (RSC-3) inside its hull: one committed
    # single-recording tree, no RP.
    "spawn-room": None,
    "spawn-room-taken": None,
    # RSC-23's and RSC-24's station, its panels folded or open: one committed single-recording
    # tree each, no RP.
    "station-panels-folded": None,
    "station-panels-open": None,
    # SPW-12's three probes that burn after their last stored orbit: three committed
    # single-recording trees, no RP.
    "spawn-late-tail": None,
    # SGH-5's two ships whose last sample lies 2.58 s before their recording ends: two committed
    # single-recording trees, no RP.
    "open-tail": None,
    # TSS-3's two landed deliveries on one spot and two long planes 20 m apart: four committed
    # single-recording trees, no RP.
    "spawn-stack": None,
    # H86's two ships 6 m apart beside the host's rover: two committed trees, no RP.
    "base-modules": None,
    # CI-13's landed ship with a part no install has: one committed tree, no RP.
    "spawn-missing-part": None,
    # TSS-4's lander on Mun ground below zero altitude: one committed tree, no RP.
    "spawn-below-zero": None,
    # TSS-5's dropped piece with no ground sample: one committed tree, no RP.
    "landed-piece-no-sample": None,
    # CI-14's resumed tug and its launch-id link row: one committed tree, no RP.
    "resumed-spawn-dock": None,
    # CI-15's split flight under rp_hcr_root, whose quicksave re-admits the host's own ships.
    "hold-copy-refly": "rp_hcr_root",
    # KSG-1's two looped probes by the pad, one of a part no install has: two trees, no RP.
    "ksc-missing-part-loop": None,
    # FRM-1's one recording that starts after the save's clock: one committed tree, no RP.
    "future-recording-map": None,
    # FRM-2's ghost that leaves its parking orbit: one committed tree, no RP.
    "passed-segments-map": None,
    # FRM-3's Mun flight whose map line follows its profile sections: one committed tree, no RP.
    "profile-sections-map": None,
    # FRM-4's Kerbin parking orbit flown as physics points only: one committed tree, no RP.
    "measured-stay-map": None,
    # FRM-5's Mun flight with an EVA in its transfer coast: one committed tree, no RP.
    "eva-coast-map": None,
    # FRM-7's Mun flight that docks in its parking orbit and leaves joined: one committed tree, no RP.
    "docked-pair-map": None,
    # PLH-1's placed part whose recording starts before its first sample: one committed tree, no RP.
    "placed-part-hold": None,
    # PLH-2's placed part whose recording ends Landed just above the terrain: one committed tree, no RP.
    "placed-part-spawn": None,
    # OPM-1's orbiters of Sarnus, Urlum and Eeloo: three committed single-recording trees, no RP.
    "outer-planets": None,
}
INJECTION_PRESETS = tuple(RP_SIDECAR_BY_PRESET)
# The tree of a `forged-<flight>` preset (ForgeWriter names it), in the save as the product writes it.
FORGED_TREE_TOKEN = "treeName = Forged ship"


def forged_tree_token(preset):
    """The tree line of a forged preset. A flight of several ships (ForgeWriter.WriteShips, ProbesToJool)
    names its tree after the flight."""
    if preset.startswith("forged-carrier-"):
        return "treeName = " + preset[len("forged-"):]
    return FORGED_TREE_TOKEN


# Presets whose subject is METADATA-ONLY: a RECORDING_TREE authored as a ConfigNode, whose
# recordings carry no trajectory and so get no sidecar at all (they load as the #422
# synthetic-fixture marker, `trajectory-missing` with zero points, which the load keeps).
# For these the non-empty Parsek/Recordings/ half of the postcondition cannot hold by
# construction, so the proof is the preset's own tree id in the staged persistent.sfs.
SAVE_TOKEN_BY_METADATA_ONLY_PRESET = {
    "drill-harvest-route": "tree-drill-harvest-m2",
    # No recording at all: the route's own id (OldGroundRouteLaneTests.RouteId).
    "old-ground-route": "0c1d9b7a4e5f46d2a3b8c7e6f5041327",
    # The recorded host's own sidecars, edited: the last undock, moved from 335.32 to 355.32. The
    # preset writes the save after them (LongLastStayLaneTests.LengthenLastStay).
    "long-last-stay": "undockUT = 355.3",
}

# Presets that APPEND a tree to a RECORDED host, whose own Parsek/Recordings/ is
# already non-empty, so that half of the postcondition proves nothing. The proof is
# the preset's own trajectory sidecar.
SIDECAR_BY_APPENDED_PRESET = {
    "rescan-substitute": "rs1-substitute-rec.prec",
    "docked-pair-visited": "rdk9-pair.prec",
    "drift-station-visited": "wsh15-station.prec",
    "depot-visited": "sr3-depot.prec",
}

# Per-step wait default when a step names no budget (a non-deferred verb resolves
# fast; the run budget is the real ceiling).
DEFAULT_STEP_BUDGET_SECONDS = 60
DEFAULT_BOOT_BUDGET_SECONDS = 300

# The cadence for every poll that is NOT a seam response read right after a command
# write (the mission-subprocess wait, the post-steps clean-exit wait, and a seam step
# past hlib.SEAM_FAST_POLL_WINDOW_SECONDS). A seam step's own schedule is
# hlib.seam_poll_interval.
POLL_INTERVAL_SECONDS = hlib.SEAM_SLOW_POLL_SECONDS
# A seam step's "still waiting" Verbose line is time-throttled (it used to be every
# 40th poll, i.e. every 10 s at the old flat 0.25 s cadence).
SEAM_POLL_VERBOSE_EVERY_SECONDS = 10.0
# How often the boot-stall watchdog stats + reads KSP.log while the boot is not yet
# ready. Far below its thresholds (hlib.BootWatchdogLimits), and coarse enough that
# the fast seam poll right after the LoadGame write does not re-stat the log 40x/s.
BOOT_WATCH_POLL_SECONDS = 0.5
# After a watchdog kill (boot-hang or budget), how long to wait for the killed KSP to
# actually exit. `taskkill /F` returns before the process is gone, and attempt 2's
# zombie preflight refuses a still-alive KSP as a terminal INVALID(instance-busy),
# which would lose the retry a boot-hang is owed.
KILL_EXIT_WAIT_SECONDS = 30.0
# Pipelined verification only: how long the next lane's zombie preflight waits for a
# still-running KSP (the previous lane's, typically a watchdog kill still tearing
# down) before refusing instance-busy. The serial path's verifier chain used to
# cover this window.
PIPELINED_PRIOR_KSP_EXIT_WAIT_SECONDS = 180.0
# Slot and lease runs only: how long the zombie preflight probes again while every
# KSP that blocks it has an unreadable exe path. A sibling copy's KSP that is starting
# or exiting hides its path for a moment (todo PARALLEL-RUNNER-INSTANCE-BUSY).
UNREADABLE_KSP_REPROBE_SECONDS = 10.0


# ---------------------------------------------------------------------------
# Value encoding (matches the M-A2 percent codec, TestCommandProtocol.Encode):
# a value with whitespace / '=' / '%' / a control or non-ASCII byte is
# percent-encoded so the addon's parser round-trips it exactly.
# ---------------------------------------------------------------------------


def encode_value(value: str) -> str:
    out = []
    for b in str(value).encode("utf-8"):
        if b <= 0x20 or b == 0x25 or b == 0x3D or b >= 0x7F:
            out.append("%%%02X" % b)
        else:
            out.append(chr(b))
    return "".join(out)


def format_command_line(step_id: str, verb: str, args: Dict) -> str:
    parts = ["id=%s" % step_id, "cmd=%s" % verb]
    for k, v in (args or {}).items():
        parts.append("%s=%s" % (k, encode_value(v)))
    return " ".join(parts)


def utcnow_iso(plus_seconds: int = 0) -> str:
    return (datetime.now(timezone.utc) + timedelta(seconds=plus_seconds)).strftime("%Y-%m-%dT%H:%M:%SZ")


def default_harness_log_path(slot: Optional[str] = None) -> str:
    """Per-INVOCATION harness log path ``harness/results/<ts>_harness.log`` (S6),
    ``<ts>_<slot>_harness.log`` for a ``--slot`` child (two children of one
    parallel run can start in the same second). One run.py invocation runs a
    whole selection, so the log is keyed by the launch timestamp, not a
    per-scenario runId; every stdout line is also appended here so a scheduled
    unattended run is reconstructable from the file alone."""
    ts = datetime.now(timezone.utc).strftime("%Y-%m-%d_%H%M%S")
    return os.path.join(RESULTS_DIR, slotrun.harness_log_name(ts, slot))


# ---------------------------------------------------------------------------
# Harness logger: stdout + append-only per-run log (design Diagnostic Logging).
# ---------------------------------------------------------------------------


class HarnessLogger:
    def __init__(self, log_path: Optional[str] = None):
        self.log_path = log_path
        self._fh = None
        if log_path:
            os.makedirs(os.path.dirname(log_path), exist_ok=True)
            self._fh = open(log_path, "a", encoding="utf-8")

    def log(self, level: str, step: str, message: str) -> None:
        line = hlib.format_log_line(level, step, message)
        print(line)
        if self._fh:
            self._fh.write(line + "\n")
            self._fh.flush()

    def info(self, step, msg):
        self.log("Info", step, msg)

    def warn(self, step, msg):
        self.log("Warn", step, msg)

    def verbose(self, step, msg):
        self.log("Verbose", step, msg)

    def error(self, step, msg):
        self.log("Error", step, msg)

    def close(self):
        if self._fh:
            self._fh.close()
            self._fh = None


# ---------------------------------------------------------------------------
# ToolResult: the outcome of one external verifier subprocess.
# ---------------------------------------------------------------------------


class ToolResult:
    def __init__(self, exit_code: int, timed_out: bool, stdout: str = "", stderr: str = ""):
        self.exit_code = exit_code
        self.timed_out = timed_out
        self.stdout = stdout
        self.stderr = stderr

    @property
    def ok(self) -> bool:
        return (not self.timed_out) and self.exit_code == 0


# ---------------------------------------------------------------------------
# Runtime seam: everything the shell does to the OS (launch KSP, poll/kill it,
# shell out to the ps1/py verifiers). The DEFAULT drives a real KSP + real
# scripts; the fake-KSP test injects a stub for all of it.
# ---------------------------------------------------------------------------


class Runtime:
    """Default runtime: real KSP process + real verifier subprocesses (Windows)."""

    # True once _run_selection's selection-start build of Parsek.Tests succeeded; the
    # verifier subprocesses then pass -NoBuild. A class attribute so every injected
    # test runtime (most never call Runtime.__init__) starts False, i.e. the scripts
    # keep building for themselves exactly as before.
    tests_prebuilt = False
    # True for a `--slot` child: only a KSP whose exe lives in THIS instance blocks
    # it (another slot's KSP is a sibling, not a zombie). Serial runs keep the
    # any-KSP-on-the-machine rule.
    scope_ksp_to_instance = False
    # Minimum wall seconds between two KSP starts machine-wide (slot mode only).
    launch_spacing_seconds = slots.DEFAULT_LAUNCH_SPACING_SECONDS

    def now(self) -> float:
        return time.time()

    def sleep(self, seconds: float) -> None:
        time.sleep(seconds)

    def pid_alive(self, pid: int) -> bool:
        """Liveness probe behind the lock decision. FAILS CLOSED (leak L5): if the
        probe itself cannot run, report ALIVE so the caller refuses rather than
        stealing a lock it failed to verify was free. The lease expiry in
        provlib.acquire_lock is the escape hatch for a genuinely dead holder, so
        failing closed cannot wedge anything permanently.

        Parses the CSV pid COLUMN rather than substring-matching the whole
        tasklist output: a bare `str(pid) in text` also matches the Mem Usage
        column ("42" inside "1,142 K") and the session id.
        """
        try:
            out = subprocess.run(
                ["tasklist", "/FI", "PID eq %d" % pid, "/FO", "CSV", "/NH"],
                capture_output=True, text=True)
        except OSError:
            return True
        text = out.stdout or ""
        for row in text.splitlines():
            cells = [c.strip('"') for c in row.split('","')]
            if len(cells) >= 2 and cells[1].strip() == str(pid):
                return True
        return False

    def ksp_running(self, instance_dir: str) -> Optional[int]:
        """Return the pid of a KSP_x64.exe that blocks a launch into the instance
        (zombie preflight, reusing the provisioner's EC-1 approach), else None.
        Serial runs: any KSP on the machine. Slot children
        (``scope_ksp_to_instance``): only a KSP whose exe lives in this instance,
        or whose path cannot be read (slotrun.blocking_ksp_pid)."""
        blocker = self.ksp_blocker(instance_dir)
        return None if blocker is None else blocker.pid

    def ksp_blocker(self, instance_dir: str) -> Optional["slotrun.KspBlocker"]:
        """``ksp_running`` with whether the blocker's exe path was readable."""
        return slotrun.find_ksp_blocker(self.list_ksp_processes(), instance_dir,
                                        bool(self.scope_ksp_to_instance))

    def list_ksp_processes(self) -> List[Tuple[int, Optional[str]]]:
        """Every live KSP_x64.exe as (pid, exe path or None). Windows: pids by
        name from a Toolhelp32 snapshot, image paths best-effort through
        QueryFullProcessImageNameW (an unreadable one stays as None, read as
        busy); when the snapshot fails, tasklist pids with unknown paths."""
        if os.name == "nt":
            try:
                return _windows_ksp_processes()
            except Exception:  # noqa: BLE001 - fall back to the coarse probe
                pass
        return self._tasklist_ksp_processes()

    def _tasklist_ksp_processes(self) -> List[Tuple[int, Optional[str]]]:
        try:
            out = subprocess.run(
                ["tasklist", "/FI", "IMAGENAME eq KSP_x64.exe", "/FO", "CSV", "/NH"],
                capture_output=True, text=True)
        except OSError:
            return []
        text = out.stdout or ""
        if "KSP_x64.exe" not in text:
            return []
        procs: List[Tuple[int, Optional[str]]] = []
        for row in text.splitlines():
            cells = [c.strip('"') for c in row.split('","')]
            if cells and cells[0].startswith("KSP_x64"):
                try:
                    procs.append((int(cells[1]), None))
                except (IndexError, ValueError):
                    procs.append((-1, None))
        return procs or [(-1, None)]

    def disk_free_bytes(self, path: str) -> Optional[int]:
        """Free bytes on the disk holding ``path`` (the disk-floor preflight), or
        None when it cannot be read."""
        try:
            return shutil.disk_usage(path).free
        except OSError:
            return None

    def port_accepts(self, host: str, port: int) -> bool:
        """True when something accepts a TCP connection on host:port."""
        try:
            with socket.create_connection((host, int(port)), timeout=PORT_PROBE_TIMEOUT_SECONDS):
                return True
        except OSError:
            return False

    def foreground_window(self) -> Optional[Tuple[int, Optional[str]]]:
        """(hwnd, exe path of its process or None) of the foreground window, or
        None off Windows / when there is none."""
        if os.name != "nt":
            return None
        try:
            return _windows_foreground_window()
        except Exception:  # noqa: BLE001 - placement is report-only
            return None

    def virtual_desktops(self) -> Tuple[List[str], Optional[str]]:
        """(desktop ids, current id) from the registry; ([], None) off Windows.
        The parallel runner's reader, loaded by file path (``--lease`` runs only)."""
        return _load_parallel_runner_module().read_virtual_desktops()

    def minimize_process_windows(self, pid: int) -> Optional[int]:
        """Minimise (without activating) every visible top-level window of
        ``pid``. Returns how many were minimised, or None when unsupported."""
        if os.name != "nt":
            return None
        try:
            return _windows_minimize_process_windows(int(pid))
        except Exception:  # noqa: BLE001 - placement is report-only
            return None

    def unity_prefs_begin(self, umbrella_root: str, logger) -> str:
        return _load_unity_prefs_module().begin(
            umbrella_root, lambda level, msg: getattr(logger, level.lower())("UnityPrefs", msg))

    def unity_prefs_end(self, umbrella_root: str, logger) -> str:
        return _load_unity_prefs_module().end(
            umbrella_root, lambda level, msg: getattr(logger, level.lower())("UnityPrefs", msg))

    def capture_hang(self, pid: int, instance_dir: str, umbrella_root: str, label: str,
                     reason: str, logger) -> Optional[str]:
        """The stacks of a game that went silent, taken right before its kill
        (tools/hang_dump.py: nothing off Windows, nothing for a game that still logs,
        never raises). Returns the folder with the evidence or None."""
        return _load_hang_dump_module().capture_if_frozen(
            pid, instance_dir, umbrella_root, label, reason,
            lambda level, msg: getattr(logger, level.lower())("Hang", msg))

    def keep_muted(self, proc, logger) -> None:
        """Mute this KSP in Windows' volume mixer until it exits (a mod can play
        past MASTER_VOLUME 0). Sound never decides a run: a failure only warns."""
        try:
            _load_audio_mute_module().start(
                proc, lambda level, msg: getattr(logger, level)("Audio", msg))
        except Exception as exc:  # noqa: BLE001
            logger.warn("Audio", "KSP is not muted in Windows (%s)" % exc)

    def resolve_exe(self, instance_dir: str) -> str:
        return os.path.join(instance_dir, "KSP_x64.exe")

    def desktop_work_area(self) -> Optional[Tuple[Tuple[int, int], Tuple[int, int]]]:
        """((work width, work height), (frame width, frame height)) of the primary
        desktop in PHYSICAL pixels, or None when it cannot be probed (non-Windows,
        a ctypes failure). The frame is what a sizable captioned window adds
        around its client area (the KSP window is one). Read with the thread
        per-monitor DPI aware, because the Unity player is DPI aware and sizes
        its client area in physical pixels; a DPI-unaware read would report the
        scaled work area and clamp a window that actually fits."""
        if os.name != "nt":
            return None
        try:
            import ctypes
            from ctypes import wintypes
            user32 = ctypes.windll.user32
            prev = None
            try:
                user32.SetThreadDpiAwarenessContext.restype = ctypes.c_void_p
                user32.SetThreadDpiAwarenessContext.argtypes = [ctypes.c_void_p]
                prev = user32.SetThreadDpiAwarenessContext(ctypes.c_void_p(-4))
            except (AttributeError, OSError):
                prev = None
            try:
                rect = wintypes.RECT()
                # SPI_GETWORKAREA = 0x0030: the primary monitor minus the taskbar.
                if not user32.SystemParametersInfoW(0x0030, 0, ctypes.byref(rect), 0):
                    return None
                work = (int(rect.right - rect.left), int(rect.bottom - rect.top))
                gsm = user32.GetSystemMetrics
                # SM_CXFRAME 32, SM_CYFRAME 33, SM_CXPADDEDBORDER 92, SM_CYCAPTION 4
                pad = int(gsm(92))
                frame = (2 * (int(gsm(32)) + pad), int(gsm(4)) + 2 * (int(gsm(33)) + pad))
                return work, frame
            finally:
                if prev:
                    user32.SetThreadDpiAwarenessContext(ctypes.c_void_p(prev))
        except Exception:  # noqa: BLE001 - a probe failure only skips the clamp
            return None

    def launch(self, exe: str, args: Sequence[str], env: Dict[str, str], cwd: str):
        return subprocess.Popen([exe] + list(args), env=env, cwd=cwd,
                                stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

    def boot_watchdog_limits(self) -> "hlib.BootWatchdogLimits":
        """The boot-stall watchdog thresholds (hlib constants). A seam so the
        fake-KSP smoke can drive the watchdog in seconds instead of minutes."""
        return hlib.BootWatchdogLimits()

    def poll_exit(self, proc) -> Optional[int]:
        return proc.poll()

    def kill_tree(self, proc) -> List[int]:
        pid = proc.pid
        try:
            subprocess.run(["taskkill", "/T", "/F", "/PID", str(pid)],
                           capture_output=True, text=True)
        except OSError:
            try:
                proc.kill()
            except OSError:
                pass
        return [pid]

    # ---- verifier subprocesses -------------------------------------------

    def build_tests(self, timeout: float) -> ToolResult:
        """Build Parsek.Tests (and Parsek through its ProjectReference) ONCE for the
        selection. Started from the worktree root, so the KSP deploy gate already
        skips; -p:SkipKspDeploy=true makes that explicit."""
        args = ["dotnet", "build", TESTS_PROJECT_PATH, "-v", "minimal", "-nologo",
                "-p:SkipKspDeploy=true"]
        return self._run(args, timeout, cwd=WORKTREE_ROOT)

    def tests_assembly_present(self) -> bool:
        return os.path.isfile(TESTS_ASSEMBLY_PATH)

    def run_analyzer(self, save_dir: str, fresh_gate: bool, timeout: float) -> ToolResult:
        args = ["pwsh", "-NoProfile", "-File",
                os.path.join(SCRIPTS_DIR, "analyze-recordings.ps1"),
                "-SaveDir", save_dir, "-FailOnRed"]
        if fresh_gate:
            args.append("-FreshSaveGate")
        if self.tests_prebuilt:
            args.append("-NoBuild")
        return self._run(args, timeout, cwd=WORKTREE_ROOT)

    def run_seed_analyzer(self, save_dir: str, out_dir: str, timeout: float) -> ToolResult:
        """Pre-launch seed baseline (M-B2, design Terminology ~92): run the OFFLINE
        analyzer over the STAGED template save and REDIRECT its report OUT of the
        save tree (``-ResultsDir out_dir``, NEVER inside the save KSP will boot) so
        no analyzer artifact rides into the launched save. No ``-FailOnRed`` /
        ``-FreshSaveGate``: this run exists ONLY to parse the template's ``careerSave``
        block for the seed (ONE parser produces both the seed and the produced-save
        totals, so a parser drift can never desync the legs)."""
        args = ["pwsh", "-NoProfile", "-File",
                os.path.join(SCRIPTS_DIR, "analyze-recordings.ps1"),
                "-SaveDir", save_dir, "-ResultsDir", out_dir]
        if self.tests_prebuilt:
            args.append("-NoBuild")
        return self._run(args, timeout, cwd=WORKTREE_ROOT)

    def run_log_validate(self, log_path: str, killed: bool, no_recording: bool,
                         timeout: float, background_end: bool = False) -> ToolResult:
        args = ["pwsh", "-NoProfile", "-File",
                os.path.join(SCRIPTS_DIR, "validate-ksp-log.ps1"),
                "-LogPath", log_path]
        if killed:
            args.append("-KilledRun")
        if no_recording:
            args.append("-NoRecordingRun")
        if background_end:
            args.append("-RecordingEndsInBackground")
        if self.tests_prebuilt:
            args.append("-NoBuild")
        return self._run(args, timeout, cwd=WORKTREE_ROOT)

    def run_collect_logs(self, label: str, save_name: str, instance_dir: str,
                         timeout: float, player_log: Optional[str] = None,
                         slim: bool = False) -> ToolResult:
        args = [sys.executable, os.path.join(SCRIPTS_DIR, "collect-logs.py"),
                label, "--save", save_name, "--ksp-dir", instance_dir]
        if slim:
            # run.py itself puts the changed files of the save, and the pointer to the one
            # KSP.log.gz, into the folder (slimrun).
            args += ["--compress-logs", "--skip-ksp-log", "--skip-save"]
        # Pipelined verification hands collect-logs a private copy of Player.log
        # (the next lane's boot rewrites the live one); otherwise it reads the
        # instance's own, the -logFile every launch passes.
        if not player_log:
            player_log = self.player_log_path(instance_dir)
        if player_log:
            args += ["--player-log", player_log]
        return self._run(args, timeout, cwd=WORKTREE_ROOT)

    def player_log_path(self, instance_dir: Optional[str] = None) -> Optional[str]:
        """Unity's Player.log for a launch into ``instance_dir``: every launch
        passes ``-logFile <instance>/Player.log`` (slotrun.ksp_launch_args), so
        each install keeps its own. Without an instance dir, the machine-wide
        default path collect-logs.py's find_player_log reads."""
        if instance_dir:
            return slotrun.instance_player_log(instance_dir)
        if sys.platform == "win32":
            appdata = os.environ.get("APPDATA")
            if not appdata:
                return None
            return os.path.normpath(os.path.join(appdata, "..", "LocalLow", "Squad",
                                                 "Kerbal Space Program", "Player.log"))
        home = os.path.expanduser("~")
        if sys.platform == "darwin":
            return os.path.join(home, "Library", "Logs", "Unity", "Player.log")
        return os.path.join(home, ".config", "unity3d", "Squad", "Kerbal Space Program",
                            "Player.log")

    def run_inject(self, instance_dir: str, save_name: str, timeout: float,
                   preset: str = "all-synthetic") -> ToolResult:
        env = dict(os.environ)
        env["KSPDIR"] = instance_dir
        args = ["pwsh", "-NoProfile", "-File",
                os.path.join(SCRIPTS_DIR, "inject-recordings.ps1"),
                "-SaveName", save_name, "-Preset", preset]
        return self._run(args, timeout, cwd=WORKTREE_ROOT, env=env)

    # ---- mission subprocess + venv I/O (M-B1) ----------------------------

    def read_venv_stamp(self, stamp_path: str) -> Optional[Dict]:
        """Read the mission venv stamp JSON (design "Dependency manifest"). Returns
        None when the stamp is absent (never bootstrapped) or unparseable -- both
        read as a refusal by hlib.venv_admission (fail-closed)."""
        if not os.path.isfile(stamp_path):
            return None
        try:
            with open(stamp_path, "r", encoding="utf-8") as fh:
                return json.load(fh)
        except (OSError, ValueError):
            return None

    def read_requirements_text(self, requirements_path: str) -> str:
        """Read the committed requirements.txt verbatim (parsed shell-side by
        _parse_requirements). Missing file reads as empty (no pins to enforce)."""
        try:
            with open(requirements_path, "r", encoding="utf-8", errors="replace") as fh:
                return fh.read()
        except OSError:
            return ""

    def spawn_mission(self, venv_python: str, mission_py: str, args: Sequence[str],
                      cwd: str, stdout_path: str):
        """Spawn the mission SUBPROCESS with the venv python (design handoff step 3).
        stdout+stderr are captured to stdout_path so run.py can fold the mission's
        [Mission] lines into the per-invocation harness log after it exits.
        -u (unbuffered): without it python fully buffers stdout to the file, so a
        budget-expired kill loses EVERY line the mission printed and the hang site
        is undiagnosable (first live B1 run, 2026-07-19)."""
        out = open(stdout_path, "w", encoding="utf-8")
        try:
            return subprocess.Popen([venv_python, "-u", mission_py] + list(args), cwd=cwd,
                                    stdout=out, stderr=subprocess.STDOUT)
        finally:
            out.close()

    def _run(self, args, timeout, cwd, env=None) -> ToolResult:
        try:
            out = subprocess.run(args, capture_output=True, text=True,
                                 timeout=timeout, cwd=cwd, env=env)
            return ToolResult(out.returncode, False, out.stdout or "", out.stderr or "")
        except subprocess.TimeoutExpired as exc:
            return ToolResult(-1, True, exc.stdout or "", exc.stderr or "")
        except OSError as exc:
            return ToolResult(-1, False, "", str(exc))


# ---------------------------------------------------------------------------
# Windows process / window probes behind the Runtime seam (ctypes, imported
# lazily so every suite runs on Linux). Each raises on failure; the Runtime
# wrappers catch and degrade.
# ---------------------------------------------------------------------------

_PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
_SW_SHOWMINNOACTIVE = 7
_TH32CS_SNAPPROCESS = 0x00000002


def _windows_image_path(pid: int) -> Optional[str]:
    """The full exe path of ``pid``, or None when it cannot be opened / read."""
    import ctypes
    from ctypes import wintypes
    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel32.OpenProcess.restype = wintypes.HANDLE
    kernel32.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
    kernel32.QueryFullProcessImageNameW.argtypes = [
        wintypes.HANDLE, wintypes.DWORD, wintypes.LPWSTR, ctypes.POINTER(wintypes.DWORD)]
    kernel32.CloseHandle.argtypes = [wintypes.HANDLE]
    handle = kernel32.OpenProcess(_PROCESS_QUERY_LIMITED_INFORMATION, False, int(pid))
    if not handle:
        return None
    try:
        size = wintypes.DWORD(32768)
        buf = ctypes.create_unicode_buffer(size.value)
        if not kernel32.QueryFullProcessImageNameW(handle, 0, buf, ctypes.byref(size)):
            return None
        return buf.value or None
    finally:
        kernel32.CloseHandle(handle)


def _windows_process_names() -> List[Tuple[int, str]]:
    """Every live process as (pid, exe file name) from a Toolhelp32 snapshot.
    The snapshot names every process without opening it, so a KSP whose image
    path cannot be read (OpenProcess denied) is still listed."""
    import ctypes
    from ctypes import wintypes

    class PROCESSENTRY32W(ctypes.Structure):
        _fields_ = [("dwSize", wintypes.DWORD), ("cntUsage", wintypes.DWORD),
                    ("th32ProcessID", wintypes.DWORD), ("th32DefaultHeapID", ctypes.c_size_t),
                    ("th32ModuleID", wintypes.DWORD), ("cntThreads", wintypes.DWORD),
                    ("th32ParentProcessID", wintypes.DWORD), ("pcPriClassBase", ctypes.c_long),
                    ("dwFlags", wintypes.DWORD), ("szExeFile", ctypes.c_wchar * 260)]

    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel32.CreateToolhelp32Snapshot.restype = wintypes.HANDLE
    kernel32.CreateToolhelp32Snapshot.argtypes = [wintypes.DWORD, wintypes.DWORD]
    kernel32.Process32FirstW.argtypes = [wintypes.HANDLE, ctypes.POINTER(PROCESSENTRY32W)]
    kernel32.Process32NextW.argtypes = [wintypes.HANDLE, ctypes.POINTER(PROCESSENTRY32W)]
    kernel32.CloseHandle.argtypes = [wintypes.HANDLE]
    snap = kernel32.CreateToolhelp32Snapshot(_TH32CS_SNAPPROCESS, 0)
    if not snap or snap == ctypes.c_void_p(-1).value:
        raise OSError("CreateToolhelp32Snapshot failed")
    try:
        entry = PROCESSENTRY32W()
        entry.dwSize = ctypes.sizeof(PROCESSENTRY32W)
        out: List[Tuple[int, str]] = []
        ok = kernel32.Process32FirstW(snap, ctypes.byref(entry))
        if not ok:
            raise OSError("Process32FirstW failed")
        while ok:
            out.append((int(entry.th32ProcessID), entry.szExeFile))
            ok = kernel32.Process32NextW(snap, ctypes.byref(entry))
        return out
    finally:
        kernel32.CloseHandle(snap)


def _windows_ksp_processes(lister: Optional[Callable[[], List[Tuple[int, str]]]] = None,
                           image_path_fn: Optional[Callable[[int], Optional[str]]] = None
                           ) -> List[Tuple[int, Optional[str]]]:
    """Every KSP_x64.exe as (pid, exe path or None). The pids come by NAME from a
    process snapshot first; the full image paths are filled in best-effort, and
    a KSP whose path cannot be read stays listed with None, which every caller
    reads as busy (slotrun.ksp_processes_from_listing)."""
    return slotrun.ksp_processes_from_listing((lister or _windows_process_names)(),
                                              image_path_fn or _windows_image_path)


def _windows_foreground_window() -> Optional[Tuple[int, Optional[str]]]:
    import ctypes
    from ctypes import wintypes
    user32 = ctypes.WinDLL("user32", use_last_error=True)
    user32.GetForegroundWindow.restype = wintypes.HWND
    user32.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]
    hwnd = user32.GetForegroundWindow()
    if not hwnd:
        return None
    pid = wintypes.DWORD()
    user32.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
    return int(hwnd), (_windows_image_path(pid.value) if pid.value else None)


def _windows_minimize_process_windows(pid: int) -> int:
    """ShowWindowAsync(SW_SHOWMINNOACTIVE) on every visible top-level window
    owned by ``pid`` (EnumWindows + GetWindowThreadProcessId: a title lookup
    would pick a random KSP when several run)."""
    import ctypes
    from ctypes import wintypes
    user32 = ctypes.WinDLL("user32", use_last_error=True)
    user32.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]
    user32.IsWindowVisible.argtypes = [wintypes.HWND]
    user32.ShowWindowAsync.argtypes = [wintypes.HWND, ctypes.c_int]
    found: List[int] = []
    proto = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)

    def _each(hwnd, _lparam):
        owner = wintypes.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(owner))
        if owner.value == pid and user32.IsWindowVisible(hwnd):
            found.append(hwnd)
        return True

    user32.EnumWindows(proto(_each), 0)
    for hwnd in found:
        user32.ShowWindowAsync(hwnd, _SW_SHOWMINNOACTIVE)
    return len(found)


_parallel_runner_module = None


def _load_parallel_runner_module():
    """Load harness/tools/parallel_runner.py by FILE PATH (the unity_prefs rule)
    for its virtual-desktop registry reader."""
    global _parallel_runner_module
    if _parallel_runner_module is not None:
        return _parallel_runner_module
    import importlib.util
    path = os.path.join(TOOLS_DIR, "parallel_runner.py")
    spec = importlib.util.spec_from_file_location("parsek_parallel_runner", path)
    if spec is None or spec.loader is None:
        raise ImportError("cannot load parallel_runner from %s" % path)
    module = importlib.util.module_from_spec(spec)
    # Registered BEFORE exec: its @dataclass declarations look their module up in
    # sys.modules (Python 3.13 raises on a module missing there).
    sys.modules[spec.name] = module
    try:
        spec.loader.exec_module(module)
    except BaseException:
        sys.modules.pop(spec.name, None)
        raise
    _parallel_runner_module = module
    return module


_audio_mute_module = None


def _load_audio_mute_module():
    """Load harness/tools/audio_mute.py by FILE PATH (the unity_prefs rule)."""
    global _audio_mute_module
    if _audio_mute_module is None:
        import importlib.util
        path = os.path.join(TOOLS_DIR, "audio_mute.py")
        spec = importlib.util.spec_from_file_location("parsek_audio_mute", path)
        if spec is None or spec.loader is None:
            raise ImportError("cannot load audio_mute from %s" % path)
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        _audio_mute_module = module
    return _audio_mute_module


_hang_dump_module = None


def _load_hang_dump_module():
    """Load harness/tools/hang_dump.py by FILE PATH (the contact-sheet rule)."""
    global _hang_dump_module
    if _hang_dump_module is not None:
        return _hang_dump_module
    import importlib.util
    path = os.path.join(TOOLS_DIR, "hang_dump.py")
    spec = importlib.util.spec_from_file_location("parsek_hang_dump", path)
    if spec is None or spec.loader is None:
        raise ImportError("cannot load hang_dump from %s" % path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    _hang_dump_module = module
    return module


_unity_prefs_module = None


def _load_unity_prefs_module():
    """Load harness/tools/unity_prefs.py by FILE PATH (the contact-sheet rule: no
    sys.path insert of tools/)."""
    global _unity_prefs_module
    if _unity_prefs_module is not None:
        return _unity_prefs_module
    import importlib.util
    path = os.path.join(TOOLS_DIR, "unity_prefs.py")
    spec = importlib.util.spec_from_file_location("parsek_unity_prefs", path)
    if spec is None or spec.loader is None:
        raise ImportError("cannot load unity_prefs from %s" % path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    _unity_prefs_module = module
    return module


# ---------------------------------------------------------------------------
# Spec + registry loading.
# ---------------------------------------------------------------------------


def load_toml(path: str) -> Dict:
    with open(path, "rb") as fh:
        return tomllib.load(fh)


def load_registry() -> Dict:
    return load_toml(REGISTRY_PATH)


def load_shared_ships_manifest() -> Tuple[Dict[str, Tuple[str, ...]], str]:
    """Parse `fixtures/shared-ships.toml` into ``({save: (ship, ...)}, error)``.

    ``error`` is "" on success, otherwise a reason string the caller turns into a
    pre-boot staging abort.

    A MISSING manifest is an ERROR, not an empty mapping. It used to be treated as
    "degrade to the pre-library behavior", which was wrong the moment the library
    landed: before the dedup a verbatim copytree CARRIED the craft, and now it
    carries nothing, so a missing manifest silently stages twelve fixtures
    craftless and reports success. That also left the two failure modes
    inconsistent -- a missing `fixtures/ships/` failed closed pre-boot while a
    missing manifest failed open and booted. Both now fail closed.

    A manifest that exists but is unparseable is likewise an error rather than a
    traceback: `_run_selection` has no per-scenario `except`, so raising here would
    take down the remaining scenarios of the whole selection, contradicting its own
    "one broken spec cannot abort the batch". `SharedShipsManifestTests` catches a
    malformed manifest in CI long before a run sees it."""
    if not os.path.isfile(SHARED_SHIPS_PATH):
        return {}, ("shared-ships manifest missing at %s; every fixture that "
                    "relies on the shared craft library would stage craftless"
                    % SHARED_SHIPS_PATH)
    try:
        return hlib.parse_shared_ships_manifest(load_toml(SHARED_SHIPS_PATH)), ""
    except (OSError, ValueError, tomllib.TOMLDecodeError) as exc:
        return {}, "shared-ships manifest unreadable (%s): %s" % (SHARED_SHIPS_PATH, exc)


def library_ship_names() -> List[str]:
    """Ship names committed under `fixtures/ships/` (basenames minus `.craft`)."""
    if not os.path.isdir(SHIPS_DIR):
        return []
    suffix = hlib.SHARED_SHIP_SUFFIX
    return sorted(n[:-len(suffix)] for n in os.listdir(SHIPS_DIR) if n.endswith(suffix))


def load_all_specs() -> List[Dict]:
    specs = []
    if not os.path.isdir(SCENARIOS_DIR):
        return specs
    for name in sorted(os.listdir(SCENARIOS_DIR)):
        if not name.endswith(".toml"):
            continue
        spec = load_toml(os.path.join(SCENARIOS_DIR, name))
        spec["_path"] = os.path.join(SCENARIOS_DIR, name)
        specs.append(spec)
    return specs


def resolve_instance_dir(profile_name: str, umbrella_root: str,
                         override: Optional[str]) -> Optional[str]:
    if override:
        return os.path.abspath(override)
    profile_path = os.path.join(PROFILES_DIR, "%s.toml" % profile_name)
    if not os.path.isfile(profile_path):
        return None
    profile = load_toml(profile_path)
    rel = profile.get("instanceDir")
    if not rel:
        return None
    return os.path.abspath(os.path.join(umbrella_root, rel))


# ---------------------------------------------------------------------------
# M-B1 mission spec admission (design "Spec admission" / "Spec-validation rules
# for kind = autopilot"). SHELL-SIDE resolution: read the mission's declared
# param schema from harness/missions/<mission>.schema.toml and confirm the
# mission .py resolves on disk, then hand the parsed registry to the PURE
# hlib.validate_spec for the param / handoff checks.
# ---------------------------------------------------------------------------


def _canonical_dist(name: str) -> str:
    """Canonical distribution key (lowercase, ``_``/``.`` -> ``-``), MIRRORING
    bootstrap_venv._canonical_dist so both sides of the venv-admission comparison
    agree (NIT 10). The bootstrap canonicalizes when it parses requirements + writes
    the stamp pins; run.py must canonicalize identically so a non-canonical committed
    pin (e.g. ``KRPC==0.5.4`` / ``proto_buf==...``) matches the canonical stamp key
    instead of drifting to a false tooling-venv refusal."""
    return name.strip().lower().replace("_", "-").replace(".", "-")


def _parse_requirements(text: str) -> Dict[str, str]:
    """Parse a committed requirements.txt body into {canonical distribution: pinned
    version} (design "Dependency manifest"; the venv_admission docstring assigns this
    parse to the caller). Only exact ``name==version`` pins are enforced; comment
    lines, blank lines, and the PROVISIONAL (commented) protobuf line are skipped.
    The distribution name is CANONICALIZED (NIT 10) so it matches the venv stamp's
    canonical pin keys regardless of the requirement's spelling / separators."""
    reqs: Dict[str, str] = {}
    for raw in (text or "").splitlines():
        line = raw.strip()
        if not line or line.startswith("#"):
            continue
        # strip a trailing inline comment (" # ...") before the pin check.
        hashpos = line.find(" #")
        if hashpos >= 0:
            line = line[:hashpos].strip()
        if "==" not in line:
            continue
        name, _, ver = line.partition("==")
        name = name.strip()
        ver = ver.strip()
        if name and ver:
            reqs[_canonical_dist(name)] = ver
    return reqs


def resolve_mission_schemas(spec: Dict, logger: Optional[HarnessLogger] = None
                            ) -> Tuple[Optional[Dict], List[str]]:
    """Resolve an autopilot spec's mission reference SHELL-SIDE (design "Spec
    admission"). Returns (mission_schemas_registry, shell_errors):

    - Non-autopilot spec: (None, []) -- the pure seam rules apply unchanged.
    - Autopilot spec: reads harness/missions/<mission>.schema.toml (when present)
      into the registry the pure validator consumes, AND checks the mission .py
      resolves on disk. A missing schema file makes the mission ABSENT from the
      registry (the pure validator then rejects it as an unknown mission); a
      missing mission .py adds a shell error here. Either is a spec-invalid INVALID
      per the design (no KSP boot for a mission that cannot run). A non-filename-safe
      mission ref is left to the pure validator (no disk probe on an unsafe name)."""
    driver = spec.get("driver", {}) or {}
    if driver.get("kind") != "autopilot":
        return None, []
    mission = driver.get("mission")
    registry: Dict = {}
    errors: List[str] = []
    if not isinstance(mission, str) or not mission or not hlib._MISSION_RE.match(mission):
        # The pure validator emits the filename-safety error; do not probe disk with
        # an unsafe name (a traversal token must never reach os.path.join).
        return registry, errors
    schema_path = os.path.join(MISSIONS_DIR, "%s.schema.toml" % mission)
    if os.path.isfile(schema_path):
        try:
            registry[mission] = load_toml(schema_path)
        except (OSError, ValueError, tomllib.TOMLDecodeError) as exc:
            errors.append("driver.mission: schema %s failed to parse: %s" % (schema_path, exc))
    # else: absent schema -> mission not in registry -> pure validator rejects it as
    # an unknown mission (design: unknown mission -> reject), so no shell error here.
    py_path = os.path.join(MISSIONS_DIR, "%s.py" % mission)
    if not os.path.isfile(py_path):
        errors.append("driver.mission: no mission script at %s" % py_path)
    if errors and logger is not None:
        for e in errors:
            logger.warn("Admit", "mission-ref: %s" % e)
    return registry, errors


class MissionContext:
    """Per-attempt autopilot handoff context (built once at pre-launch ADMIT after
    the venv is admitted). Carries the resolved venv python + mission script, the
    JSON-serializable missionParams, the instance cwd, and the venv stamp path +
    parsed requirements for the in-flight backstop re-check."""

    def __init__(self, mission_name: str, venv_python: str, mission_py: str,
                 mission_params: Dict, cwd: str, stamp_path: str, requirements: Dict):
        self.mission_name = mission_name
        self.venv_python = venv_python
        self.mission_py = mission_py
        self.mission_params = mission_params
        self.cwd = cwd
        self.stamp_path = stamp_path
        self.requirements = requirements
        # The instance's kRPC ports, set by run_attempt after it stamped them.
        self.rpc_port = DEFAULT_RPC_PORT
        self.stream_port = DEFAULT_STREAM_PORT


# ---------------------------------------------------------------------------
# Admission (design Instance admission / edge 6). Reads the on-disk manifest and
# refuses on a missing manifest, a .provision-incomplete marker, or a nonempty
# diff. See the module NOTE on expected-manifest construction in v1.
# ---------------------------------------------------------------------------

PARSEK_DLL_REL = os.path.join("GameData", "Parsek", "Plugins", "Parsek.dll")


def _sha256_file(path: str) -> Optional[str]:
    import hashlib
    try:
        h = hashlib.sha256()
        with open(path, "rb") as fh:
            for chunk in iter(lambda: fh.read(65536), b""):
                h.update(chunk)
        return h.hexdigest()
    except OSError:
        return None


def read_manifest(instance_dir: str) -> Tuple[Optional[Dict], bool]:
    """Return (manifest_or_None, incomplete_marker). A manifest that fails to
    parse reads as missing (never a silent admit)."""
    parsek_gd = os.path.join(instance_dir, "GameData", "Parsek")
    manifest_path = os.path.join(parsek_gd, "provision-manifest.json")
    incomplete = os.path.isfile(os.path.join(parsek_gd, ".provision-incomplete"))
    if not os.path.isfile(manifest_path):
        return None, incomplete
    try:
        with open(manifest_path, "r", encoding="utf-8") as fh:
            return json.load(fh), incomplete
    except (OSError, ValueError):
        return None, incomplete


def build_expected_from_manifest(manifest: Dict, instance_dir: str,
                                 logger: Optional[HarnessLogger] = None) -> Dict:
    """v1 expected-admission construction (design S11 ADAPTATION -- see NOTE).

    The provisioner's live manifest-stamping recipe (phase_deploy content hashes)
    is not yet implemented, so the harness cannot re-derive provision-time content
    hashes / resolved git commits from committed sources alone. v1 therefore
    projects the on-disk manifest as the expected baseline and substitutes the
    ONE substantive drift check the design calls out loudest: the DEPLOYED
    Parsek.dll sha vs the manifest's recorded parsek dll hash.

    NOTE (v1 adaptation, adjudication 1): this detects POST-PROVISION CLOBBER only
    -- the deployed DLL was CHANGED after the provisioner stamped the manifest
    (fresh sha != recorded sha -> drift). It does NOT detect a STALE DEPLOY (Parsek
    rebuilt in source but never redeployed, so the manifest and the deployed DLL
    still agree on the old hash); catching source-newer-than-deployed needs the
    provisioner's live content-hash recipe and is deferred. The remaining fields
    admit as-recorded until that live hashing lands.
    """
    import copy
    expected = copy.deepcopy({k: manifest.get(k) for k in provlib.ADMISSION_KEYS if k in manifest})
    parsek = ((expected.get("components") or {}).get("parsek")) or {}
    recorded_keys = [k for k in ("dllSha256", "sha256", "dllHash") if k in parsek]
    dll_path = os.path.join(instance_dir, PARSEK_DLL_REL)
    if recorded_keys and os.path.isfile(dll_path):
        fresh = _sha256_file(dll_path)
        if fresh is not None:
            for k in recorded_keys:
                parsek[k] = fresh
    elif logger is not None:
        # N2: no recorded parsek dll hash means the ONE substantive drift check is a
        # no-op and admission rubber-stamps on the remaining as-recorded fields.
        logger.warn("Admit", "admission: manifest parsek component carries no dll hash (%s); the DLL clobber check is a no-op, admitting on the remaining fields only (N2)"
                    % ("dll file missing" if recorded_keys else "no dllSha256/sha256/dllHash key"))
    return expected


def _reference_dll_drift(profile: Optional[str], instance_dir: str, umbrella_root: str,
                         logger: HarnessLogger) -> Optional["provlib.ManifestDiff"]:
    """The I/O half of hlib.decide_reference_dll_drift: hash this instance's and
    the reference instance's DEPLOYED Parsek.dll. One Info line either way.
    Keyed on the instance DIR: only the reference dir itself is skipped, so a
    copy of stock-minimal (``automation/stock-minimal-2``) is compared too.

    A ``--lease`` run compares against its lease's DLL PIN instead (the hash its
    owner provisioned or accepted at claim): two leased copies may carry two
    different builds on purpose, and a copy someone else deployed over refuses."""
    if _CTX.lease_mode:
        return _lease_dll_drift(instance_dir, umbrella_root, logger)
    ref_dir = resolve_instance_dir(hlib.REFERENCE_DLL_PROFILE, umbrella_root, None)
    same = ref_dir is not None and slots.same_instance_dir(ref_dir, instance_dir)
    mine = _sha256_file(os.path.join(instance_dir, PARSEK_DLL_REL))
    ref = (_sha256_file(os.path.join(ref_dir, PARSEK_DLL_REL))
           if ref_dir is not None and not same else None)
    diff = hlib.decide_reference_dll_drift(profile, mine, ref, same_instance=same)
    if same or not mine or not ref:
        logger.info("Admit", "admit parsek-dll vs %s: skipped (%s)"
                    % (hlib.REFERENCE_DLL_PROFILE,
                       "same instance" if same else
                       "no deployed Parsek.dll here" if not mine else
                       "no reference instance DLL at %s" % ref_dir))
    else:
        logger.info("Admit", "admit parsek-dll vs %s: %s instance=%s reference=%s"
                    % (hlib.REFERENCE_DLL_PROFILE, "DRIFT" if diff else "match",
                       mine[:12], ref[:12]))
    return diff


def _lease_dll_drift(instance_dir: str, umbrella_root: str,
                     logger: HarnessLogger) -> Optional["provlib.ManifestDiff"]:
    """The lease half of the reference-DLL check (leases.decide_dll_pin), against
    the registry's CURRENT pin (a provision under the lease re-pins)."""
    lease = leaseio.read_lease(umbrella_root, _CTX.lease_slot) or _CTX.lease
    mine = _sha256_file(os.path.join(instance_dir, PARSEK_DLL_REL))
    drift = leases.decide_dll_pin(lease, mine)
    if drift is None:
        logger.info("Admit", "admit parsek-dll vs lease pin (%s): match instance=%s"
                    % (_CTX.lease_slot, (mine or "")[:12]))
        return None
    logger.warn("Admit", "admit parsek-dll vs lease pin (%s): DRIFT pin=%s instance=%s"
                % (_CTX.lease_slot, drift[0][:16], drift[1][:16]))
    return provlib.ManifestDiff(leases.LEASE_DLL_DIFF_FIELD, drift[0], drift[1], "changed")


def admit_instance_dir(profile: Optional[str], instance_dir: str, umbrella_root: str,
                       logger: HarnessLogger):
    """The ADMIT step for one instance: read its manifest, rebuild the expected
    projection, add the reference-DLL check, decide, and log the admit lines.
    Returns ``(admission, admit_diff, reference_diff)``. Shared by every attempt
    and by ``--admit-only`` so a preflight and a lane admit by the same rule."""
    manifest, incomplete = read_manifest(instance_dir)
    expected = build_expected_from_manifest(manifest, instance_dir, logger) if manifest else {}
    reference_diff = (_reference_dll_drift(profile, instance_dir, umbrella_root, logger)
                      if manifest else None)
    # A copy that shares a folder or a file with a game elsewhere would change that
    # game: KSP writes below GameData at every start.
    # A copy kept elsewhere may hold its own files, but not a folder it is only a
    # link to.
    own = [] if outsidelinks.is_linked_path(instance_dir) else [instance_dir]
    outside = (outsidelinks.find(instance_dir, [umbrella_root] + own)
               if manifest else [])
    if outside:
        logger.warn("Admit", "admit refused: instance=%s %s; re-provision it"
                    % (profile, outsidelinks.describe(outside)))
    admission = hlib.admit_instance(
        expected, manifest, incomplete, reference_diff,
        [provlib.ManifestDiff("outsideLink.%s" % l.path, None, l.target, "changed")
         for l in outside])
    admit_diff = [
        {"field": d.field, "expected": d.expected, "actual": d.actual, "kind": d.kind}
        for d in admission.diff
    ]
    logger.info("Admit", "admit instance=%s manifest=%s result=%s"
                % (profile, "present" if manifest else "missing",
                   "OK" if admission.admitted else "DRIFT"))
    if not admission.admitted:
        for d in admit_diff:
            logger.warn("Admit", "admit drift field=%s expected=%s actual=%s"
                        % (d["field"], d["expected"], d["actual"]))
        if reference_diff is not None and _CTX.lease_mode:
            logger.warn("Admit", "admit refused: the leased copy %s deploys another Parsek.dll "
                                 "than its lease pin; re-provision it under the lease: "
                                 "python provision/provision.py --profile %s --lease"
                        % (_CTX.lease_slot, _CTX.lease_profile))
        elif reference_diff is not None:
            logger.warn("Admit", "admit refused: instance=%s deploys another Parsek.dll than "
                                 "%s (the instance every routine provision updates); "
                                 "provision it (a HUMAN call): %s"
                        % (profile, hlib.REFERENCE_DLL_PROFILE,
                           hlib.provision_command_hint(
                               profile, slotrun.instance_copy_number(instance_dir))))
    return admission, admit_diff, reference_diff


# ---------------------------------------------------------------------------
# Machine run lock (design Run lock / edge 7, EC-10).
#
# ONE FILE, ONE MACHINE, SHARED WITH THE PROVISIONER. This used to be
# `<instance>/GameData/Parsek/.harness-run.lock`, a SECOND file that
# provision.py's `.provision.lock` never read (and vice versa), so a routine
# `provision.py --profile stock-minimal` could overwrite Parsek.dll under a live
# run -- the wrong-DLL flight that reads as a product defect. Both shells now
# take THIS file, so provisioning and running are mutually exclusive by
# construction. See provlib.MACHINE_LOCK_RELPATH for why the key is the machine
# rather than the instance directory (kRPC ports, one GPU).
#
# SCOPE IS THE WHOLE INVOCATION, not one attempt: acquiring per-attempt left the
# lock free in the gaps between a selection's scenarios, so a sibling could take
# the instance mid-nightly and every remaining scenario died non-retryable
# INVALID(instance-locked).
# ---------------------------------------------------------------------------


def run_lock_path(umbrella_root: str) -> str:
    return machinelock.lock_path_for(umbrella_root)


def _lock_payload(runtime: Runtime, selection: str) -> Dict:
    """Rich holder identity, so a refusal names WHO holds the lock and from
    where instead of just a bare pid."""
    return {
        "pid": os.getpid(),
        "timestamp": runtime.now(),
        "worktree": WORKTREE_ROOT,
        "selection": selection,
        "startedIso": utcnow_iso(),
    }


def acquire_run_lock(umbrella_root: str, runtime: Runtime, logger: HarnessLogger,
                     selection: str = "?",
                     lease_seconds: Optional[float] = provlib.DEFAULT_LEASE_SECONDS):
    """Acquire the machine lock, or return None if a live sibling holds it.

    The protocol lives in ``machinelock.acquire`` and is SHARED with
    provision.py -- see that module for why winning is decided solely by the
    exclusive create and why a stale lock is reclaimed by verified quarantine
    rather than a bare remove.
    """
    lock_path = run_lock_path(umbrella_root)
    # A machine owner refuses while any copy lease is live (leaseio.acquire_machine
    # takes the lock, checks the lease registry, and gives it back on a live one).
    path, reason, holder = leaseio.acquire_machine(
        lock_path, umbrella_root,
        payload_fn=lambda: _lock_payload(runtime, selection),
        now_fn=runtime.now,
        pid_alive_fn=runtime.pid_alive,
        lease_seconds=lease_seconds,
        log_fn=lambda level, msg: getattr(logger, level.lower())("Lock", msg))
    if path is None:
        logger.warn("Lock", "run-lock refused (%s): holder %s (lockfile %s)"
                    % (reason, machinelock.describe_holder(holder), lock_path))
        return None
    logger.info("Lock", "run-lock acquired (%s) path=%s pid=%d selection=%s"
                % (reason, lock_path, os.getpid(), selection))
    return lock_path


def heartbeat_run_lock(lock_path: Optional[str], runtime: Runtime,
                       logger: HarnessLogger, selection: str = "?") -> bool:
    """Refresh our lock's timestamp so a long but LIVE selection never hits the
    lease expiry. Returns False when the lock is no longer ours, which the
    caller MUST treat as fatal: continuing would fly unlocked beside whoever
    reclaimed us -- the two-KSPs-one-port case the lock exists to prevent."""
    if not lock_path:
        return True
    return machinelock.heartbeat(
        lock_path, payload_fn=lambda: _lock_payload(runtime, selection),
        log_fn=lambda level, msg: getattr(logger, level.lower())("Lock", msg))


def release_run_lock(lock_path: Optional[str], logger: Optional[HarnessLogger] = None) -> None:
    """Delete the lock ONLY if it is still ours (leak L2)."""
    machinelock.release(
        lock_path,
        log_fn=(lambda level, msg: getattr(logger, level.lower())("Lock", msg))
        if logger else None)


# ---------------------------------------------------------------------------
# Install slots (parallel runs; plan harness/parallel-runs-plan-2026-11-14.md).
#
# Every run.py holds the SLOT LOCK of each instance it flies
# (``automation/.ksp-slot-<slot>.lock``, the machinelock protocol): a serial run
# takes it beside the machine lock, before the instance's first lane, and keeps
# it to the end of the invocation. A ``--slot`` child of the parallel runner
# takes ONLY its slot lock: the runner holds the machine lock for its whole run,
# and the child checks at every attempt boundary that the lock still carries the
# runner's token and that the runner pid is alive (slotrun.decide_runner_token).
# An instance dir that is not a slot name (a test's --instance-dir) has no slot
# lock.
# ---------------------------------------------------------------------------


class SelectionContext:
    """What one invocation knows about its slot mode, held module-wide for the
    duration of ``run()`` (the deep helpers, result writes and prune passes read
    it). The default instance is a serial run with nothing held, which is what a
    test that calls ``_run_selection`` / ``run_attempt`` directly gets."""

    def __init__(self, slot: Optional[str] = None,
                 window_mode: str = slotrun.WINDOW_NORMAL,
                 desktop_id: Optional[str] = None,
                 umbrella_root: Optional[str] = None,
                 lease_requested: bool = False,
                 lease: Optional[Dict] = None,
                 lease_decision: Optional["leases.UseDecision"] = None):
        self.slot = slot
        self.slot_profile = slots.parse_slot_name(slot)[0] if slot else None
        # ``--lease``: this worktree's copy lease (lib/leases.py). ``lease`` is the
        # registry payload when the lease was live at selection start, else None and
        # ``lease_decision`` says why; every lane is then refused lease-invalid.
        self.lease_requested = bool(lease_requested)
        self.lease = dict(lease) if lease else None
        self.lease_decision = lease_decision
        self.window_mode = window_mode
        self.desktop_id = desktop_id
        self.umbrella_root = umbrella_root
        # --stage-from: the save stage_fixture copies instead of the template
        # (a campaign runner's chained stage), checked by _stage_from_refusal.
        self.stage_from: Optional[str] = None
        # --race-from: the race folder an earlier campaign stage left, for
        # sharedFolder = "handover" (multiplayer T-50), checked by _race_from_refusal.
        self.race_from: Optional[str] = None
        # What stock awarded in the lanes that led to that folder, from its marker
        # (multiplayer T-51); None when a lane before has no raceBoardOracle row.
        self.race_awards: Any = None
        # --pair-dir / --pair-shared (multiplayer T-54): a pair child's barrier folder
        # (results/parallel/<run>/pairs/<group>) and the pair's shared folder
        # (<umbrella>/automation/rs/<run>/<group>), checked by _pair_args_refusal.
        self.pair_dir: Optional[str] = None
        self.pair_shared: Optional[str] = None
        # The sync client of a pair-synced half (foldersync), from staging to the drive's end.
        self.folder_pull: Optional[foldersync.FolderPull] = None
        # slot name -> held lock path
        self.slot_locks: Dict[str, str] = {}
        self.report_results: List[Tuple[Dict, str]] = []
        self._results_lock = threading.Lock()

    @property
    def slot_mode(self) -> bool:
        return self.slot is not None

    @property
    def lease_mode(self) -> bool:
        """A ``--lease`` run holding a live lease (not a slot child)."""
        return self.lease is not None

    @property
    def lease_slot(self) -> Optional[str]:
        return str(self.lease["slot"]) if self.lease else None

    @property
    def lease_profile(self) -> Optional[str]:
        return slots.parse_slot_name(self.lease_slot)[0] if self.lease else None

    def note_result(self, result: Dict, path: str) -> None:
        with self._results_lock:
            self.report_results.append((dict(result), path))


_CTX = SelectionContext()


def _arg_str(args, name: str) -> Optional[str]:
    """A string CLI value, or None. ``args`` may be None or a test Mock whose
    unset attributes are Mocks, which must never read as a value."""
    value = getattr(args, name, None) if args is not None else None
    return value if isinstance(value, str) and value else None


def _slot_lock_payload(runtime: Runtime, selection: str, slot: str) -> Dict:
    payload = _lock_payload(runtime, selection)
    payload["slot"] = slot
    return payload


def ensure_instance_slot_lock(instance_dir: str, umbrella_root: str, runtime: Runtime,
                              logger, selection: str = "?") -> bool:
    """Hold the slot lock of ``instance_dir`` for the rest of the invocation.
    True when held (or the dir is not a slot); False when a live process holds it."""
    slot = slotrun.instance_slot_name(instance_dir)
    if slot is None or slot in _CTX.slot_locks:
        return True
    lock_path = slots.slot_lock_path(umbrella_root, slot)
    path, reason, holder = machinelock.acquire(
        lock_path,
        payload_fn=lambda: _slot_lock_payload(runtime, selection, slot),
        now_fn=runtime.now,
        pid_alive_fn=runtime.pid_alive,
        log_fn=lambda level, msg: getattr(logger, level.lower())("Lock", msg))
    if path is None:
        logger.warn("Lock", "slot-lock refused slot=%s (%s): holder %s (lockfile %s)"
                    % (slot, reason, machinelock.describe_holder(holder), lock_path))
        return False
    _CTX.slot_locks[slot] = path
    logger.info("Lock", "slot-lock acquired slot=%s (%s) path=%s pid=%d"
                % (slot, reason, path, os.getpid()))
    return True


def heartbeat_slot_locks(runtime: Runtime, logger, selection: str = "?") -> Optional[str]:
    """Refresh every held slot lock; the first slot whose lock is no longer ours,
    or None."""
    for slot, path in list(_CTX.slot_locks.items()):
        ok = machinelock.heartbeat(
            path, payload_fn=lambda s=slot: _slot_lock_payload(runtime, selection, s),
            log_fn=lambda level, msg: getattr(logger, level.lower())("Lock", msg))
        if not ok:
            _CTX.slot_locks.pop(slot, None)
            return slot
    return None


def release_slot_locks(logger) -> None:
    for slot, path in list(_CTX.slot_locks.items()):
        machinelock.release(path, log_fn=lambda level, msg: getattr(logger, level.lower())(
            "Lock", "%s (slot=%s)" % (msg, slot)))
        _CTX.slot_locks.pop(slot, None)


def check_runner_token(umbrella_root: str, runtime: Runtime,
                       env: Optional[Dict[str, str]] = None) -> "slotrun.RunnerTokenDecision":
    env = os.environ if env is None else env
    return slotrun.decide_runner_token(env.get(slotrun.RUNNER_TOKEN_ENV),
                                       env.get(slotrun.RUNNER_PID_ENV),
                                       machinelock.read_lock(run_lock_path(umbrella_root)),
                                       runtime.pid_alive)


def _selection_boundary_check(umbrella_root: str, runtime: Runtime, logger,
                              selection: str) -> Optional[Tuple[str, str]]:
    """The slot half of the attempt-boundary check (the machine-lock heartbeat is
    the other): (subkind, note) when the selection must stop, else None."""
    if _CTX.slot_mode:
        decision = check_runner_token(umbrella_root, runtime)
        if not decision.ok:
            logger.error("Lock", "runner check failed: %s; stopping this slot child"
                         % decision.reason)
            return hlib.RUNNER_TOKEN_SUBKIND, "runner check failed: %s" % decision.reason
    if _CTX.lease_requested and not renew_lease(umbrella_root, runtime, logger):
        return (hlib.LEASE_INVALID_SUBKIND,
                "the copy lease of %s is no longer this worktree's" % (_CTX.lease_slot or "?"))
    lost = heartbeat_slot_locks(runtime, logger, selection)
    if lost is not None:
        logger.error("Lock", "lost the slot lock of %s mid-selection; stopping" % lost)
        return hlib.SLOT_LOCKED_SUBKIND, "slot lock of %s lost mid-selection" % lost
    return None


def renew_lease(umbrella_root: str, runtime: Runtime, logger) -> bool:
    """Renew this worktree's copy lease (its time to live runs from now again).
    False when the lease is no longer ours: the caller stops, it never flies on a
    copy another thread may now hold."""
    if not _CTX.lease:
        return False
    updated = leaseio.renew_if_ours(umbrella_root, str(_CTX.lease["token"]), _CTX.lease_slot,
                                    runtime.now(),
                                    holding_slot_lock=_CTX.lease_slot in _CTX.slot_locks)
    if updated is None:
        logger.error("Lease", "copy lease of %s lost (released, expired or re-claimed); "
                              "stopping" % _CTX.lease_slot)
        _CTX.lease_decision = leases.UseDecision(
            False, "lease-lost", _CTX.lease_slot,
            "the lease of %s was released, expired or re-claimed while this run held it"
            % _CTX.lease_slot)
        return False
    _CTX.lease = updated
    logger.verbose("Lease", "copy lease renewed %s" % leases.describe_lease(updated, runtime.now()))
    return True


def _lane_instance(spec: Dict, umbrella_root: str, args) -> Tuple[Optional[str], Optional[str]]:
    """(instance dir, refusal subkind) for one lane. A slot child flies only lanes
    of its slot's profile, in its slot's dir; so does a ``--lease`` run, in its
    leased copy, and it refuses a lane that needs the whole machine."""
    profile = spec.get("instanceProfile")
    if hlib.spec_pair(spec) is not None and _CTX.pair_dir is None:
        # A paired lane flies only beside its partner (multiplayer T-54).
        return None, hlib.PARTNER_LOST_SUBKIND
    if _CTX.lease_requested:
        if not _CTX.lease:
            return None, hlib.LEASE_INVALID_SUBKIND
        if profile != _CTX.lease_profile:
            return None, hlib.SLOT_PROFILE_MISMATCH_SUBKIND
        if spec.get("id") is not None and parallel.exclusive_reason(spec):
            return None, hlib.LEASE_EXCLUSIVE_SUBKIND
        return slots.instance_dir(umbrella_root, _CTX.lease_slot), None
    if _CTX.slot_mode:
        if profile != _CTX.slot_profile:
            return None, hlib.SLOT_PROFILE_MISMATCH_SUBKIND
        return slots.instance_dir(umbrella_root, _CTX.slot), None
    return resolve_instance_dir(profile, umbrella_root, _arg_str(args, "instance_dir")), None


# ---------------------------------------------------------------------------
# Launch-site helpers: kRPC port stamp, screen args, launch spacing, window step.
# ---------------------------------------------------------------------------

# A launch-spacing mini-lock older than this is a crashed holder's, never a live
# one (the lock spans one spacing wait plus one Popen).
LAUNCH_LOCK_STALE_SECONDS = 120.0
LAUNCH_LOCK_WAIT_SECONDS = 120.0


def krpc_settings_path(instance_dir: str) -> str:
    return os.path.join(instance_dir, *slotrun.KRPC_SETTINGS_RELPATH)


def stamp_krpc_ports(instance_dir: str, rpc_port: int, stream_port: int, logger) -> bool:
    """Write the golden kRPC settings with the slot's ports (provlib's template,
    the one provisioning stamps). Skipped when the instance has no kRPC; written
    only when the bytes differ. Never raises: a failure is one Warn and the lane
    flies on the file as it stands."""
    kdir = os.path.join(instance_dir, "GameData", "kRPC")
    if not os.path.isdir(kdir):
        logger.verbose("Preflight", "kRPC stamp skipped: no %s" % kdir)
        return False
    path = krpc_settings_path(instance_dir)
    try:
        want = provlib.stamp_krpc_settings(None, rpc_port=rpc_port, stream_port=stream_port)
        try:
            with open(path, "r", encoding="utf-8", newline="") as fh:
                have = fh.read()
        except OSError:
            have = None
        if have == want:
            logger.verbose("Preflight", "kRPC settings already carry rpc=%d stream=%d"
                           % (rpc_port, stream_port))
            return True
        os.makedirs(os.path.dirname(path), exist_ok=True)
        tmp = path + ".harness-tmp"
        with open(tmp, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(want)
        os.replace(tmp, path)
    except Exception as exc:  # noqa: BLE001 - see the docstring
        logger.warn("Preflight", "kRPC port stamp FAILED path=%s (%s: %s)"
                    % (path, type(exc).__name__, exc))
        return False
    logger.info("Preflight", "kRPC settings stamped rpc=%d stream=%d slot=%s (%s)"
                % (rpc_port, stream_port, slotrun.instance_slot_name(instance_dir) or "-",
                   "replaced" if have is not None else "absent before"))
    return True


def park_krpc_docs(instance_dir: str, logger) -> int:
    """Hide kRPC's documentation XML from the boot (``krpcdocs``: kRPC's service scan
    walks it once per procedure). Never raises: a failure is one Warn and a boot a
    few seconds slower."""
    try:
        count = krpcdocs.park(instance_dir)
    except Exception as exc:  # noqa: BLE001 - see the docstring
        logger.warn("Preflight", "kRPC docs not parked (%s: %s); the boot scans them"
                    % (type(exc).__name__, exc))
        return 0
    logger.verbose("Preflight", "kRPC docs parked files=%d" % count)
    return count


def restore_krpc_docs(instance_dir: str, logger) -> int:
    """Put them back: provisioning inventories the folder. Never raises; a file left
    parked is restored by the next attempt's teardown or the next provision."""
    try:
        count = krpcdocs.restore(instance_dir)
    except Exception as exc:  # noqa: BLE001 - see the docstring
        logger.warn("Preflight", "kRPC docs not restored (%s: %s); the next lane or "
                                 "provision restores them" % (type(exc).__name__, exc))
        return 0
    logger.verbose("Preflight", "kRPC docs restored files=%d" % count)
    return count


def read_ksp_screen_values(instance_dir: str) -> Dict[str, str]:
    """The screen keys of the instance settings.cfg as they stand now (after the
    stage screen patch), or {} when unreadable."""
    try:
        with open(ksp_settings_path(instance_dir), "r", encoding="utf-8",
                  errors="replace", newline="") as fh:
            return hlib.read_ksp_settings_values(fh.read())
    except OSError:
        return {}


def _read_launch_stamp(path: str) -> Optional[float]:
    try:
        with open(path, "r", encoding="utf-8") as fh:
            return float(fh.read().strip())
    except (OSError, ValueError):
        return None


def _acquire_launch_lock(lock_path: str, runtime: Runtime, logger) -> bool:
    """The O_EXCL mini-lock around one spacing wait + launch. A lock older than
    LAUNCH_LOCK_STALE_SECONDS is removed; after LAUNCH_LOCK_WAIT_SECONDS the
    launch goes ahead without it (spacing never stalls a run)."""
    return _acquire_mini_lock(lock_path, runtime.now, runtime.sleep, logger, "launch-spacing",
                              "launching")


def _acquire_mini_lock(lock_path: str, now_fn, sleep_fn, logger, label: str,
                       going_ahead: str) -> bool:
    """A best-effort O_EXCL mutex file (``_acquire_launch_lock``'s rule): stale
    past LAUNCH_LOCK_STALE_SECONDS, given up on past LAUNCH_LOCK_WAIT_SECONDS."""
    start = now_fn()
    os.makedirs(os.path.dirname(lock_path), exist_ok=True)
    while True:
        try:
            fd = os.open(lock_path, os.O_CREAT | os.O_EXCL | os.O_WRONLY)
        except FileExistsError:
            try:
                age = time.time() - os.path.getmtime(lock_path)
            except OSError:
                continue
            if age > LAUNCH_LOCK_STALE_SECONDS:
                logger.warn("Launch", "%s lock %s is %.0fs old; removing it"
                            % (label, lock_path, age))
                try:
                    os.remove(lock_path)
                except OSError:
                    pass
                continue
            if now_fn() - start > LAUNCH_LOCK_WAIT_SECONDS:
                logger.warn("Launch", "%s lock %s still held after %.0fs; %s without it"
                            % (label, lock_path, LAUNCH_LOCK_WAIT_SECONDS, going_ahead))
                return False
            sleep_fn(0.2)
            continue
        except OSError as exc:
            logger.warn("Launch", "%s lock unusable (%s); %s without it"
                        % (label, exc, going_ahead))
            return False
        with os.fdopen(fd, "w", encoding="utf-8") as fh:
            fh.write("%d\n" % os.getpid())
        return True


def _shares_stock_files(instance_a: str, instance_b: str) -> bool:
    """True when two copies read one and the same stock folder (junctions to the
    dev install). One copy never waits for itself: it runs one game at a time."""
    return not slots.same_instance_dir(instance_a, instance_b) and any(slots.same_instance_dir(os.path.join(instance_a, "GameData", name),
                                       os.path.join(instance_b, "GameData", name))
               for name in slots.SHARED_STOCK_DIRS)


def _boot_log_reached_file_step(instance_dir: str, started_epoch: float) -> bool:
    """Whether the game started at ``started_epoch`` has logged the shared-file
    step. Player.log is read beside KSP.log because stock writes KSP.log in
    batches. A log last written before the start is the run before's."""
    for name in ("KSP.log", "Player.log"):
        path = os.path.join(instance_dir, name)
        try:
            if os.path.getmtime(path) < started_epoch:
                continue
            with open(path, "rb") as fh:
                if slots.boot_reached_file_step(fh.read()):
                    return True
        except OSError:
            continue
    return False


def _read_launch_records(umbrella_root: str, now_epoch: float) -> List[dict]:
    try:
        with open(slots.launch_record_path(umbrella_root), "r", encoding="utf-8") as fh:
            return slots.launch_records_to_wait_for(json.load(fh), now_epoch)
    except (OSError, ValueError):
        return []


def _wait_for_previous_boot_file_step(umbrella_root: str, instance_dir: str,
                                      runtime: Runtime, logger) -> None:
    """Hold this start until every KSP started shortly before it is at the loading
    step that opens a shared stock file alone (slots.BOOT_FILE_STEP_MARKERS). A
    game whose copy shares no stock folder with this one is not waited for; the
    wait ends at once when a game is gone, and at the latest
    slots.BOOT_FILE_STEP_LIMIT_SECONDS after its start."""
    for record in _read_launch_records(umbrella_root, runtime.now()):
        if not _shares_stock_files(record["instance"], instance_dir):
            continue
        began = runtime.now()
        outcome = "its time limit is over"
        while slots.launch_records_to_wait_for([record], runtime.now()):
            if not runtime.pid_alive(record["pid"]):
                outcome = "that game is gone"
                break
            if _boot_log_reached_file_step(record["instance"], record["epoch"]):
                outcome = "it is there"
                break
            runtime.sleep(0.5)
        logger.info("Launch", "shared stock file: waited %.1fs for the KSP started before "
                              "(pid=%s instance=%s), %s"
                    % (runtime.now() - began, record["pid"], record["instance"], outcome))


def spaced_launch(umbrella_root: str, runtime: Runtime, logger, launch_fn,
                  instance_dir: str = ""):
    """Run ``launch_fn`` (it starts KSP) at least ``runtime.launch_spacing_seconds``
    after the previous KSP start on the machine (slots.launch_stamp_path) and not
    before that game is at the step two copies must not do at once
    (``_wait_for_previous_boot_file_step``), and stamp this start right after it.
    Slot children and ``--lease`` runs only: a
    serial run is the one KSP on the machine. Retries pass through here too."""
    if not (_CTX.slot_mode or _CTX.lease_mode):
        return launch_fn()
    stamp = slots.launch_stamp_path(umbrella_root)
    lock_path = stamp + ".lock"
    held = _acquire_launch_lock(lock_path, runtime, logger)
    try:
        wait = slots.launch_wait_seconds(_read_launch_stamp(stamp), runtime.now(),
                                         float(runtime.launch_spacing_seconds))
        if wait > 0:
            logger.info("Launch", "launch spacing: waiting %.1fs after the previous KSP start "
                                  "on this machine" % wait)
            deadline = runtime.now() + wait
            while runtime.now() < deadline:
                runtime.sleep(min(1.0, max(0.0, deadline - runtime.now())))
        _wait_for_previous_boot_file_step(umbrella_root, instance_dir, runtime, logger)
        proc = launch_fn()
        # The stamp stays a bare number: worktrees without the record read it too.
        epoch = runtime.now()
        records = _read_launch_records(umbrella_root, epoch) + [
            slots.build_launch_record(epoch, instance_dir, getattr(proc, "pid", None))]
        for path, text in ((stamp, "%.3f\n" % epoch),
                           (slots.launch_record_path(umbrella_root), json.dumps(records))):
            try:
                tmp = "%s.tmp-%d" % (path, os.getpid())
                with open(tmp, "w", encoding="utf-8") as fh:
                    fh.write(text)
                os.replace(tmp, path)
            except OSError as exc:
                logger.warn("Launch", "launch stamp write FAILED %s (%s)" % (path, exc))
        return proc
    finally:
        if held:
            try:
                os.remove(lock_path)
            except OSError:
                pass


def apply_window_mode(proc, ksp_log_path: str, runtime: Runtime, logger) -> str:
    """The once-per-attempt window step after boot (``--window``): read this
    launch's window-placement line from KSP.log (desktop mode) and minimise the
    child's own windows when slotrun.decide_window_action says so. Returns the
    action taken."""
    mode = _CTX.window_mode
    placement = None
    if mode == slotrun.WINDOW_DESKTOP:
        try:
            with open(ksp_log_path, "r", encoding="utf-8", errors="replace") as fh:
                placement = slotrun.parse_window_placement(fh.read())
        except OSError:
            placement = None
    action, reason = slotrun.decide_window_action(mode, placement)
    placed = ("desktop=%s foreground=%s" % (placement.get("desktop"), placement.get("foreground")
                                             or "-")) if placement else "none"
    if action == slotrun.WINDOW_ACTION_MINIMIZE:
        count = runtime.minimize_process_windows(getattr(proc, "pid", 0))
        logger.info("Window", "window mode=%s placement=%s action=minimize windows=%s (%s)"
                    % (mode, placed, "unsupported" if count is None else count, reason))
    else:
        logger.info("Window", "window mode=%s placement=%s action=none (%s)"
                    % (mode, placed, reason))
    return action


# ---------------------------------------------------------------------------
# Fixture staging (design Fixture staging).
# ---------------------------------------------------------------------------

CHANNEL_FILES = (
    "parsek-test-commands.txt",
    "parsek-test-responses.txt",
    "parsek-test-commands.journal",
    "parsek-test-commands.lock",
)
RESULTS_FILE = "parsek-test-results.txt"


def clear_rewatch_return_points(instance_dir: str, logger: "HarnessLogger") -> int:
    """Remove the instance's Mission Rewatch return points
    (``GameData/Parsek/PluginData/Rewatch/``, design-mission-rewatch.md 6.4) when a fresh
    save is staged: a lane killed mid-rewatch leaves a marker there, and the next boot's
    recovery addon would restore that lane's return point over the next lane's fixture.
    Returns the number of entries removed; logs one line either way."""
    root = os.path.join(instance_dir, *hlib.REWATCH_RETURN_POINT_SEGMENTS)
    if not os.path.isdir(root):
        logger.verbose("Stage", "rewatch return points: none under %s" % root)
        return 0
    removed = 0
    failed = []
    for entry in sorted(os.listdir(root)):
        path = os.path.join(root, entry)
        if not _is_strictly_inside(path, root):
            failed.append(entry)
            continue
        try:
            if os.path.isdir(path) and not os.path.islink(path):
                shutil.rmtree(path)
            else:
                os.remove(path)
            removed += 1
        except OSError:
            failed.append(entry)
    if failed:
        logger.warn("Stage", "rewatch return points: %d removed, %d could not be removed (%s) "
                             "under %s; a recovery on the next boot may restore one"
                    % (removed, len(failed), ", ".join(failed[:5]), root))
    else:
        logger.info("Stage", "rewatch return points cleared: %d entr%s under %s"
                    % (removed, "y" if removed == 1 else "ies", root))
    return removed


def remove_set_aside_boot_logs(instance_dir: str, logger: "HarnessLogger") -> int:
    """Remove ``KSP.boot<N>.log`` / ``Player.boot<N>.log`` a two-boot lane left in the
    instance root (one killed between its boots never stitched them back), so the next
    lane's stitch can never pick up another lane's boot. Logs only when it removed one."""
    removed = 0
    try:
        names = sorted(os.listdir(instance_dir))
    except OSError:
        return 0
    for name in names:
        if hlib.is_relaunch_set_aside_name(name):
            try:
                os.remove(os.path.join(instance_dir, name))
                removed += 1
            except OSError:
                logger.warn("Stage", "could not remove a set-aside boot log %s" % name)
    if removed:
        logger.info("Stage", "removed %d set-aside boot log(s) a two-boot lane left" % removed)
    return removed


def set_aside_boot_logs(instance_dir: str, boot_number: int,
                        logger: "HarnessLogger") -> List[str]:
    """Move a finished boot's KSP.log / Player.log aside (``KSP.boot<N>.log``) before the
    next launch rewrites them. Returns the set-aside names."""
    moved = []
    for log_name in hlib.RELAUNCH_BOOT_LOGS:
        src = os.path.join(instance_dir, log_name)
        if not os.path.isfile(src):
            continue
        dst_name = hlib.relaunch_set_aside_name(log_name, boot_number)
        try:
            os.replace(src, os.path.join(instance_dir, dst_name))
            moved.append(dst_name)
        except OSError as ex:
            logger.warn("Relaunch", "could not set %s aside as %s (%s); the next boot "
                                    "overwrites it" % (log_name, dst_name, ex))
    return moved


def stitch_boot_logs(instance_dir: str, boots: int, logger: "HarnessLogger") -> None:
    """After a multi-boot drive, with KSP down: rewrite each per-boot log as every boot's
    text in boot order (hlib.stitch_boot_logs), so the verifier chain, the artifacts and
    collect-logs read one log covering the whole attempt, then remove the set-aside files.
    A boot whose log was never written contributes an empty text."""
    for log_name in hlib.RELAUNCH_BOOT_LOGS:
        texts = []
        aside = []
        for n in range(1, boots):
            path = os.path.join(instance_dir, hlib.relaunch_set_aside_name(log_name, n))
            aside.append(path)
            try:
                with open(path, "r", encoding="utf-8", errors="replace", newline="") as fh:
                    texts.append(fh.read())
            except OSError:
                texts.append("")
        if not any(os.path.isfile(p) for p in aside):
            continue
        live = os.path.join(instance_dir, log_name)
        try:
            with open(live, "r", encoding="utf-8", errors="replace", newline="") as fh:
                texts.append(fh.read())
        except OSError:
            texts.append("")
        try:
            write_text_atomic(live, hlib.stitch_boot_logs(texts))
        except OSError as ex:
            logger.warn("Relaunch", "could not stitch %s (%s); the earlier boots stay in %s"
                        % (log_name, ex, ", ".join(os.path.basename(p) for p in aside)))
            continue
        for path in aside:
            try:
                os.remove(path)
            except OSError:
                pass
        logger.info("Relaunch", "stitched %s: %d boot(s), %d chars"
                    % (log_name, boots, sum(len(t) for t in texts)))


def settings_sidecar_path(instance_dir: str) -> str:
    """The instance-wide Parsek settings sidecar SetSetting writes through."""
    return os.path.join(instance_dir, *hlib.SETTINGS_SIDECAR_RELPATH)


def reset_settings_sidecar(instance_dir: str, logger: HarnessLogger, phase: str,
                           tracers_on: Sequence[str] = ()) -> bool:
    """Write the deterministic baseline (tracers OFF, readable mirrors ON) into
    the instance's Parsek settings sidecar. Returns True when the file is left
    holding the baseline.

    WHY (see hlib's section comment for the full contract): `SetSetting` on any of
    the eight sidecar-tracked settings persists INSTANCE-WIDE, and Parsek applies
    the sidecar OVER each loaded save, so without this one scenario's
    `mapRenderTracing=true` silently pins the per-frame render tracer on for every
    later run on the instance. Called TWICE per attempt - at STAGE (so the run
    starts from a declared state) and at TEARDOWN in the per-attempt finally (so
    the instance is left clean even when the budget watchdog killed KSP). Both
    calls write the SAME baseline rather than restoring a captured prior state:
    restoring the prior state would faithfully preserve a previous run's
    contamination, which is the bug.

    `tracers_on` (stage only) is what the spec asks for with `[runtime]
    ledgerTracing = true`; the teardown call never passes it.

    Never raises: a sidecar the harness could not write is a WARNED degradation,
    not a reason to fail a scenario that has nothing to do with it. A run whose
    teardown never executes at all (the harness process itself killed) is healed
    by the next run's stage call.
    """
    path = settings_sidecar_path(instance_dir)
    prior_text = ""
    if os.path.isfile(path):
        try:
            with open(path, "r", encoding="utf-8", errors="replace") as fh:
                prior_text = fh.read()
        except OSError:
            prior_text = ""
    was_on = hlib.settings_sidecar_tracers_on(prior_text)
    baseline = hlib.render_settings_sidecar_baseline(tracers_on)
    try:
        os.makedirs(os.path.dirname(path), exist_ok=True)
        tmp = path + ".harness-tmp"
        with open(tmp, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(baseline)
        os.replace(tmp, path)
    except Exception as exc:  # noqa: BLE001 - see below
        # Deliberately BROAD: the teardown call runs inside run_attempt's finally,
        # where ANY escaping exception would replace the attempt's real verdict
        # with a settings-file error. Housekeeping must never be the reason a
        # result is lost, so every failure degrades to a warning.
        logger.warn("Settings", "settings-sidecar reset FAILED phase=%s path=%s (%s: %s); "
                                "a stale tracer flag may leak into this or a later run"
                    % (phase, path, type(exc).__name__, exc))
        return False
    logger.info("Settings", "settings-sidecar baseline written phase=%s tracers=%s readableMirrors=on%s"
                % (phase, ",".join(tracers_on) or "off",
                   (" (cleared leaked: %s)" % ",".join(was_on)) if was_on else ""))
    return True


def ksp_settings_path(instance_dir: str) -> str:
    """The instance-root KSP settings.cfg (NOT Parsek's PluginData sidecar)."""
    return os.path.join(instance_dir, "settings.cfg")


def ksp_screen_restore_marker_path(instance_dir: str) -> str:
    return os.path.join(instance_dir, hlib.KSP_SCREEN_RESTORE_MARKER)


def _write_text_atomic(path: str, text: str) -> None:
    tmp = path + ".harness-tmp"
    with open(tmp, "w", encoding="utf-8", newline="") as fh:
        fh.write(text)
    os.replace(tmp, path)


def restore_ksp_screen_settings(instance_dir: str, logger: HarnessLogger, phase: str) -> bool:
    """Put back the screen keys a `[runtime] screenResolution` run overwrote, from
    the restore marker, and delete the marker. A no-op (True) when there is no
    marker. Called at STAGE of EVERY run (heals a run whose teardown never ran)
    and at TEARDOWN in the per-attempt finally. See hlib's section comment.

    Never raises, for the same reason reset_settings_sidecar never does: the
    teardown call runs inside run_attempt's finally. A failed restore keeps the
    marker, so the next run's stage retries it (and refuses to apply a size over
    it). The file is byte-identical to before the run when it carried all three
    keys, as a provisioned settings.cfg does; a key the file lacked was appended
    by the apply and stays, at the value that run wrote.
    """
    marker = ksp_screen_restore_marker_path(instance_dir)
    if not os.path.isfile(marker):
        return True
    settings = ksp_settings_path(instance_dir)
    try:
        with open(marker, "r", encoding="utf-8", newline="") as fh:
            original = hlib.read_ksp_settings_values(fh.read())
        if original and os.path.isfile(settings):
            with open(settings, "r", encoding="utf-8", newline="") as fh:
                current = fh.read()
            before = hlib.read_ksp_settings_values(current)
            _write_text_atomic(settings, hlib.rewrite_ksp_settings_values(current, original))
        else:
            before = {}
        os.remove(marker)
    except Exception as exc:  # noqa: BLE001 - housekeeping never replaces a verdict
        logger.warn("Settings", "screen-resolution restore FAILED phase=%s path=%s (%s: %s); "
                                "the marker is kept and the next run's stage retries it"
                    % (phase, settings, type(exc).__name__, exc))
        return False
    logger.info("Settings", "screen-resolution restored phase=%s %s (was %s)"
                % (phase, _fmt_screen(original), _fmt_screen(before)))
    return True


def _fmt_screen(values: Dict[str, str]) -> str:
    if not values:
        return "n/a"
    return "%sx%s fullscreen=%s" % (values.get("SCREEN_RESOLUTION_WIDTH", "?"),
                                    values.get("SCREEN_RESOLUTION_HEIGHT", "?"),
                                    values.get("FULLSCREEN", "?"))


def apply_ksp_screen_settings(spec: Dict, instance_dir: str, runtime: Runtime,
                              logger: HarnessLogger) -> Optional[Tuple[int, int]]:
    """Patch the instance settings.cfg to the spec's `[runtime] screenResolution`
    (windowed) for this run. Returns the size written, or None when the spec
    declares none or the patch could not be made (a WARNED degradation: the run
    still flies, at the instance's own size, and every GUI dump records the
    screen it was taken at). The marker is written BEFORE the patch; the matching
    restore is restore_ksp_screen_settings at teardown.

    An EXISTING marker refuses the apply. It holds the only record of the
    instance's real values (a restore that failed keeps it), and the file it
    describes is still patched, so reading "original" values from that file and
    writing a new marker would record the patched size as the original: teardown
    would then restore the census size and delete the marker, leaving the shared
    instance at that size for every later lane."""
    requested = hlib.spec_screen_resolution(spec)
    if requested is None:
        return None
    marker = ksp_screen_restore_marker_path(instance_dir)
    if os.path.exists(marker):
        logger.warn("Settings", "screen-resolution apply SKIPPED: a restore marker is still "
                                "present at %s (a restore failed); this run keeps the current "
                                "window size and the marker is left for teardown to restore"
                    % marker)
        return None
    probe = runtime.desktop_work_area()
    work, frame = probe if probe else (None, (0, 0))
    size, clamped = hlib.fit_screen_resolution(requested, work, frame)
    if clamped:
        logger.warn("Settings", "screen-resolution requested=%dx%d does not fit the desktop "
                                "work area %dx%d with a %dx%d window frame; using %dx%d"
                    % (requested[0], requested[1], work[0], work[1], frame[0], frame[1],
                       size[0], size[1]))
    settings = ksp_settings_path(instance_dir)
    try:
        with open(settings, "r", encoding="utf-8", newline="") as fh:
            current = fh.read()
        original = hlib.read_ksp_settings_values(current)
        _write_text_atomic(marker, hlib.render_screen_restore_marker(original))
        _write_text_atomic(settings, hlib.rewrite_ksp_settings_values(
            current, hlib.screen_setting_values(size)))
    except Exception as exc:  # noqa: BLE001 - see the docstring
        logger.warn("Settings", "screen-resolution apply FAILED path=%s (%s: %s); "
                                "this run keeps the instance's own window size"
                    % (settings, type(exc).__name__, exc))
        return None
    logger.info("Settings", "screen-resolution applied %dx%d windowed (requested=%dx%d "
                            "workArea=%s prior=%s)"
                % (size[0], size[1], requested[0], requested[1],
                   ("%dx%d" % tuple(work)) if work else "unknown", _fmt_screen(original)))
    return size


def ksp_gameplay_restore_marker_path(instance_dir: str) -> str:
    return os.path.join(instance_dir, hlib.KSP_GAMEPLAY_RESTORE_MARKER)


def _fmt_gameplay(values: Dict[str, str]) -> str:
    if not values:
        return "n/a"
    return " ".join("%s=%s" % (k, values[k]) for k in hlib.KSP_GAMEPLAY_SETTING_KEYS
                    if k in values)


def restore_ksp_gameplay_settings(instance_dir: str, logger: HarnessLogger, phase: str) -> bool:
    """Put back the gameplay keys a `[runtime] kspSettings` run overwrote, from
    its restore marker, and delete the marker. A no-op (True) with no marker.
    Called at STAGE of EVERY run and at TEARDOWN in the per-attempt finally;
    never raises (a failed restore keeps the marker for the next stage). Same
    contract as restore_ksp_screen_settings, on its own marker."""
    marker = ksp_gameplay_restore_marker_path(instance_dir)
    if not os.path.isfile(marker):
        return True
    settings = ksp_settings_path(instance_dir)
    keys = hlib.KSP_GAMEPLAY_SETTING_KEYS
    try:
        with open(marker, "r", encoding="utf-8", newline="") as fh:
            original = hlib.read_ksp_settings_values(fh.read(), keys)
        if original and os.path.isfile(settings):
            with open(settings, "r", encoding="utf-8", newline="") as fh:
                current = fh.read()
            before = hlib.read_ksp_settings_values(current, keys)
            _write_text_atomic(settings, hlib.rewrite_ksp_settings_values(current, original))
        else:
            before = {}
        os.remove(marker)
    except Exception as exc:  # noqa: BLE001 - housekeeping never replaces a verdict
        logger.warn("Settings", "gameplay-settings restore FAILED phase=%s path=%s (%s: %s); "
                                "the marker is kept and the next run's stage retries it"
                    % (phase, settings, type(exc).__name__, exc))
        return False
    logger.info("Settings", "gameplay-settings restored phase=%s %s (was %s)"
                % (phase, _fmt_gameplay(original), _fmt_gameplay(before)))
    return True


def apply_ksp_gameplay_settings(spec: Dict, instance_dir: str,
                                logger: HarnessLogger) -> Tuple[bool, Dict[str, str]]:
    """Patch the instance settings.cfg to the spec's `[runtime] kspSettings` for
    this run. Returns (ok, values written). A spec declaring none is (True, {}).
    Marker first (the ORIGINAL values), patch second; the matching restore is
    restore_ksp_gameplay_settings at teardown. ANY failure is (False, {}) and the
    caller refuses the run pre-boot: a settings-axis lane flown at the profile's
    values would measure the wrong game. An existing marker also refuses: it holds
    the only record of the instance's real values."""
    wanted = hlib.spec_ksp_gameplay_settings(spec)
    if not wanted:
        return True, {}
    marker = ksp_gameplay_restore_marker_path(instance_dir)
    if os.path.exists(marker):
        logger.error("Settings", "gameplay-settings apply REFUSED: a restore marker is still "
                                 "present at %s (a restore failed)" % marker)
        return False, {}
    settings = ksp_settings_path(instance_dir)
    try:
        with open(settings, "r", encoding="utf-8", newline="") as fh:
            current = fh.read()
        original = hlib.read_ksp_settings_values(current, hlib.KSP_GAMEPLAY_SETTING_KEYS)
        # A declared key the file does not carry would be APPENDED and never removed by the
        # restore (the marker records only keys that existed), leaking into every later lane.
        # A provisioned settings.cfg carries both keys, so an absent one means a hand-made file.
        absent = [k for k in wanted if k not in original]
        if absent:
            logger.error("Settings", "gameplay-settings apply REFUSED: settings.cfg at %s carries "
                                     "no %s line, and an appended key would outlive the restore"
                         % (settings, ", ".join(absent)))
            return False, {}
        _write_text_atomic(marker, hlib.render_gameplay_restore_marker(original))
        _write_text_atomic(settings, hlib.rewrite_ksp_settings_values(current, wanted))
    except Exception as exc:  # noqa: BLE001 - see the docstring
        logger.error("Settings", "gameplay-settings apply FAILED path=%s (%s: %s)"
                     % (settings, type(exc).__name__, exc))
        return False, {}
    logger.info("Settings", "gameplay-settings applied %s (prior=%s)"
                % (_fmt_gameplay(wanted), _fmt_gameplay(original)))
    return True, wanted


def _is_strictly_inside(child_path: str, parent_path: str) -> bool:
    """True iff realpath(child) is strictly BELOW realpath(parent) (never equal,
    never a sibling/escape). Case-normalized for Windows; a cross-drive pair (which
    makes os.path.commonpath raise) is an escape. The staging rmtree/copytree guard
    (S1) relies on this to refuse a target that resolves outside saves/."""
    parent_real = os.path.normcase(os.path.realpath(parent_path))
    child_real = os.path.normcase(os.path.realpath(child_path))
    if child_real == parent_real:
        return False
    try:
        return os.path.commonpath([parent_real, child_real]) == parent_real
    except ValueError:
        return False


def _inject_postcondition_missing(save_dir: str, preset: str) -> List[str]:
    """The artifacts a fixture-injection preset MUST have written into the staged
    save, as a list of what is MISSING (empty = postcondition holds).

    This is the fail-closed half of HARNESS-INJECT-FAILS-OPEN: the injector's exit
    code proves only that a process ran, and `dotnet test --no-build` against a
    never-built assembly exits 0 having injected nothing (measured, S1.5 attempt 1
    + both V1-map-dwell flights). The check is mechanism-independent - whatever the
    injection subprocess returned, either the fixture exists on disk or it does not.

    - ``all-synthetic``    -> a non-empty ``Parsek/Recordings/``.
    - ``rewind-b9``        -> the same, plus ``Parsek/RewindPoints/rp_b9_root.sfs``
      (the RP every rewind-b9 consumer's ``InvokeRewind rp=rp_b9_root`` needs).
    - ``rewind-crew-loss`` -> the same, plus ``Parsek/RewindPoints/rp_cl_root.sfs``
      (CL stage B's crewed re-fly target).
    - ``refly-world-preservation`` -> the same, plus
      ``Parsek/RewindPoints/rp_wp_root.sfs``. That sidecar is doubly load-bearing
      here: it is the re-fly target AND the ground truth the in-game
      ``ReFlyWorldPreservation`` cells read back to name what the pre-rewind world
      held, so a missing one turns the whole batch into skips rather than failures.
    - ``looped-interplanetary`` -> a non-empty ``Parsek/Recordings/`` only (a
      committed looped tree, no RP; the S1.8 SoiCrossingPlayback corpus).
    - ``pending-limbo-tree`` -> a non-empty ``Parsek/Recordings/`` only (one tree
      under the ``isActive`` marker, no RP; the S0.9 auto-merge fixture).
    - a METADATA-ONLY preset (``SAVE_TOKEN_BY_METADATA_ONLY_PRESET``, e.g.
      ``drill-harvest-route``) -> its tree id in the staged ``persistent.sfs``, since
      its recordings carry no trajectory and write no sidecar.
    - an APPENDED preset (``SIDECAR_BY_APPENDED_PRESET``, e.g. ``rescan-substitute``)
      -> its own ``.prec`` under ``Parsek/Recordings/``, since the recorded host's
      sidecars already fill that directory."""
    missing: List[str] = []
    token = SAVE_TOKEN_BY_METADATA_ONLY_PRESET.get(preset)
    if token:
        try:
            with open(os.path.join(save_dir, "persistent.sfs"), "r",
                      encoding="utf-8", errors="replace") as fh:
                has_token = token in fh.read()
        except OSError:
            has_token = False
        if not has_token:
            missing.append("persistent.sfs carrying %s" % token)
        return missing
    rec_dir = os.path.join(save_dir, "Parsek", "Recordings")
    appended = SIDECAR_BY_APPENDED_PRESET.get(preset)
    if appended:
        if not os.path.isfile(os.path.join(rec_dir, appended)):
            missing.append("Parsek/Recordings/%s" % appended)
        return missing
    try:
        has_recordings = os.path.isdir(rec_dir) and bool(os.listdir(rec_dir))
    except OSError:
        has_recordings = False
    if not has_recordings:
        missing.append("non-empty Parsek/Recordings/")
    if hlib.is_forged_preset(preset):
        # The sidecars are written before the save, so they do not prove that the save holds the flight.
        try:
            with open(os.path.join(save_dir, "persistent.sfs"), "r", encoding="utf-8", errors="replace") as fh:
                has_flight = forged_tree_token(preset) in fh.read()
        except OSError:
            has_flight = False
        if not has_flight:
            missing.append("persistent.sfs carrying %s" % forged_tree_token(preset))
    rp_id = RP_SIDECAR_BY_PRESET.get(preset)
    if rp_id:
        # The point quicksave is stored plain (<rpId>.sfs) or compressed
        # (<rpId>.sfs.gz, design-recorder-format-step.md 8.6.3); either satisfies it.
        rp = os.path.join(save_dir, "Parsek", "RewindPoints", rp_id + ".sfs")
        if not (os.path.isfile(rp) or os.path.isfile(rp + ".gz")):
            missing.append("Parsek/RewindPoints/%s.sfs" % rp_id)
    return missing


# ---------------------------------------------------------------------------
# Race shared folder (multiplayer T-03; contract in hlib "Race shared-folder
# staging"). Inert for every spec without `[fixture.race]`.
# ---------------------------------------------------------------------------

# Run-module aliases, so the folder's instance-relative path is spelled by string
# constants (the pipelined-verify copy-set walk reads paths built from them).
RACE_SHARED_ROOT_DIRNAME = hlib.RACE_SHARED_ROOT
RACE_SHARED_LEAF = hlib.RACE_SHARED_DEFAULT_LEAF

# The record a race lane's result carries when no copy was taken.
_EMPTY_RACE_SNAPSHOT: Dict = {"ran": False, "path": None, "listing": None, "files": 0,
                              "bytes": 0, "reason": "not-attempted"}


def list_race_fixtures() -> List[str]:
    """The committed race shared-folder fixtures (folder names under
    fixtures/race/); [] when there are none."""
    try:
        return sorted(n for n in os.listdir(RACE_FIXTURES_DIR)
                      if os.path.isdir(os.path.join(RACE_FIXTURES_DIR, n)))
    except OSError:
        return []


def _io_path(path: str) -> str:
    """``path`` for a file-system call. On Windows the extended-length form, so a
    deep rival folder copies and deletes past MAX_PATH; containment checks always
    run on the plain path."""
    if os.name == "nt":
        return provlib.to_extended_length_path(os.path.abspath(path))
    return path


def _is_plain_child(path: str, parent: str) -> bool:
    """True when ``path`` is ``parent``/<leaf> on disk, reached through no link or
    junction (its real path is the parent's real path plus its own name)."""
    expected = os.path.join(os.path.realpath(parent), os.path.basename(path))
    return (not os.path.islink(path)
            and os.path.normcase(os.path.realpath(path)) == os.path.normcase(expected))


def _rmtree_contained(path: str, parent: str) -> bool:
    """Remove the directory ``path``, a plain child of ``parent``, and report
    whether it is gone. Refuses (False, nothing removed) a path that resolves
    anywhere else. rmtree never follows a link or junction inside the tree. A
    read-only file is made writable and retried."""
    if not os.path.lexists(path):
        return True
    if not _is_strictly_inside(path, parent) or not _is_plain_child(path, parent):
        return False

    def _retry(func, failed, _exc):
        try:
            os.chmod(failed, 0o700 if os.path.isdir(failed) else 0o600)
            func(failed)
        except OSError:
            pass

    # onexc is 3.12+; the harness floor is 3.11, where only onerror exists (same
    # (func, path, exc-or-exc_info) shape, and _retry ignores the third argument).
    if sys.version_info >= (3, 12):
        shutil.rmtree(_io_path(path), onexc=_retry)
    else:
        shutil.rmtree(_io_path(path), onerror=_retry)
    return not os.path.lexists(path)


def _tree_rows(root: str) -> List[Tuple[str, int, str]]:
    """(forward-slash relative path, bytes, sha256) of every file under ``root``."""
    rows: List[Tuple[str, int, str]] = []
    base = _io_path(root)
    for dirpath, _dirs, files in os.walk(base):
        for name in files:
            full = os.path.join(dirpath, name)
            rel = os.path.relpath(full, base).replace(os.sep, "/")
            rows.append((rel, os.path.getsize(full), _sha256_file(full) or ""))
    return rows


def stage_race_shared(spec: Dict, instance_dir: str, logger: HarnessLogger) -> bool:
    """Stage the lane's race shared folder: wipe ``<instance>/rs/`` and create
    ``<instance>/rs/<n>`` empty or as a copy of the committed fixture. True on
    success and for a spec without ``[fixture.race]`` (nothing touched); False,
    with the cause logged, when the run must stop pre-boot INVALID(staging)."""
    race = hlib.spec_race_fixture(spec)
    if race is None:
        return True
    source = race.get(hlib.RACE_SHARED_FOLDER_KEY)
    if source == hlib.RACE_SHARED_PAIR:
        # The pair's folder: the runner wiped it at the pair's dispatch and the
        # partner may already be writing it, so staging only checks it is there.
        pair_root = _pair_shared_root()
        if pair_root is None:
            logger.error("Stage", "race shared folder: sharedFolder=%r but no usable "
                                  "--pair-shared folder (%s); aborting pre-boot (INVALID "
                                  "staging)" % (source, _CTX.pair_shared))
            return False
        rows = _tree_rows(pair_root)
        logger.info("Stage", "race shared folder is the pair's path=%s files=%d bytes=%d "
                             "(wiped by the runner at dispatch; nothing staged here)"
                    % (pair_root, len(rows), sum(r[1] for r in rows)))
        return True
    if source == hlib.RACE_SHARED_PAIR_SYNCED:
        return _stage_synced_folder(spec, race.get(hlib.RACE_START_KEY), logger)
    root = os.path.join(instance_dir, RACE_SHARED_ROOT_DIRNAME)
    target = os.path.join(root, RACE_SHARED_LEAF)
    if not _is_strictly_inside(target, instance_dir) \
            or _is_strictly_inside(target, FIXTURES_DIR):
        logger.error("Stage", "race shared folder %s is not inside the instance %s, or is "
                              "inside the committed fixtures; aborting pre-boot (INVALID "
                              "staging)" % (os.path.realpath(target), instance_dir))
        return False
    src = None
    if (source == hlib.RACE_SHARED_HANDOVER) != (_CTX.race_from is not None):
        logger.error("Stage", "race shared folder: sharedFolder=%r and --race-from=%s go "
                              "together; a lane that starts from another lane's folder flies "
                              "only through tools/campaign_runner.py; aborting pre-boot "
                              "(INVALID staging)" % (source, _CTX.race_from))
        return False
    if source == hlib.RACE_SHARED_HANDOVER:
        src = _CTX.race_from
    elif source != hlib.RACE_SHARED_EMPTY:
        if not hlib.is_race_fixture_path(source):
            logger.error("Stage", "race shared folder: sharedFolder=%r is not %r or %s<name>; "
                                  "aborting pre-boot (INVALID staging)"
                         % (source, hlib.RACE_SHARED_EMPTY, hlib.RACE_FIXTURE_PREFIX))
            return False
        src = os.path.join(RACE_FIXTURES_DIR, hlib.race_fixture_name(source))
        if not os.path.isdir(src) or not _is_strictly_inside(src, RACE_FIXTURES_DIR):
            logger.error("Stage", "race shared folder: fixture %s missing or outside %s; "
                                  "aborting pre-boot (INVALID staging)" % (src, RACE_FIXTURES_DIR))
            return False
    had_prior = os.path.lexists(root)
    if not _rmtree_contained(root, instance_dir):
        logger.error("Stage", "race shared folder: could not wipe %s (still present, or it "
                              "resolves outside the instance); aborting pre-boot (INVALID "
                              "staging)" % root)
        return False
    try:
        if src is not None:
            os.makedirs(root)
            shutil.copytree(_io_path(src), _io_path(target))
        else:
            os.makedirs(target)
        rows = _tree_rows(target)
    except OSError as exc:
        logger.error("Stage", "race shared folder: staging %s failed (%s: %s); aborting "
                              "pre-boot (INVALID staging)" % (target, type(exc).__name__, exc))
        return False
    logger.info("Stage", "race shared folder staged path=%s from=%s files=%d bytes=%d "
                         "wiped-prior=%s"
                % (os.path.abspath(target), source, len(rows), sum(r[1] for r in rows),
                   had_prior))
    return True


def _stage_synced_folder(spec: Dict, start: Optional[str], logger: HarnessLogger) -> bool:
    """Make this half's own folder ``<pair folder>/<role>``, empty or a copy of the committed
    fixture ``start``, and the sync client that will bring the partner's files into it. The
    folder appears under its name only when it is whole: the partner's client reads it."""
    pair_root, ident = _pair_shared_root(), hlib.spec_pair_identity(spec)
    if pair_root is None or ident is None:
        logger.error("Stage", "race shared folder: sharedFolder=%r but no usable --pair-shared "
                              "folder (%s); aborting pre-boot (INVALID staging)"
                     % (hlib.RACE_SHARED_PAIR_SYNCED, _CTX.pair_shared))
        return False
    own = os.path.join(pair_root, ident[1])
    making = own + ".making"
    try:
        for stale in (own, making):
            if os.path.lexists(stale) and not _rmtree_contained(stale, pair_root):
                raise OSError("could not clear %s" % stale)
        if start is None:
            os.makedirs(making)
        else:
            src = os.path.join(RACE_FIXTURES_DIR, hlib.race_fixture_name(start))
            if not (os.path.isdir(src) and _is_plain_child(src, RACE_FIXTURES_DIR)) \
                    or _tree_has_link(src):
                raise OSError("fixture %s is missing or holds a link" % src)
            shutil.copytree(_io_path(src), _io_path(making))
        os.rename(making, own)
        # The seed is the pair's and the half's, so a lane brings its files in one order each time.
        _CTX.folder_pull = foldersync.FolderPull(
            os.path.join(pair_root, hlib.pair_partner_role(ident[1])), own,
            seed=zlib.crc32("/".join(ident).encode("ascii")))
        rows = _tree_rows(own)
    except OSError as exc:
        logger.error("Stage", "race shared folder: staging %s failed (%s: %s); aborting pre-boot "
                              "(INVALID staging)" % (own, type(exc).__name__, exc))
        return False
    logger.info("Stage", "race shared folder is this half's own path=%s from=%s files=%d; its "
                         "sync client reads %s"
                % (own, start or "empty", len(rows), _CTX.folder_pull.source))
    return True


def _synced_folder_root(spec: Dict) -> Optional[str]:
    """This half's own folder (``pair-synced``); None when it is not there or is a link."""
    pair_root, ident = _pair_shared_root(), hlib.spec_pair_identity(spec)
    if pair_root is None or ident is None:
        return None
    own = os.path.join(pair_root, ident[1])
    return own if os.path.isdir(own) and _is_plain_child(own, pair_root) else None


def stop_folder_pull(logger: HarnessLogger) -> None:
    """The drive is over: the half's folder stays as it is from here on."""
    pull, _CTX.folder_pull = _CTX.folder_pull, None
    if pull is None:
        return
    pull.stop()
    logger.info("Pair", "sync client stopped: files=%d halves=%d deleted=%d fault=%s"
                % (pull.files, pull.halves, pull.deleted, pull.fault or "none"))


def _pair_shared_root() -> Optional[str]:
    """The pair's shared folder (``--pair-shared``) when it is a plain folder
    reached through no link: ``<umbrella>/automation/rs/<run>/<group>``, each
    level a plain child of the one before. None otherwise."""
    path = _CTX.pair_shared
    if not path or _CTX.umbrella_root is None or not os.path.isdir(path):
        return None
    automation = os.path.join(_CTX.umbrella_root, slots.AUTOMATION_DIR)
    group_dir = os.path.abspath(path)
    run_dir = os.path.dirname(group_dir)
    rs_dir = os.path.dirname(run_dir)
    if os.path.normcase(rs_dir) != os.path.normcase(
            os.path.abspath(os.path.join(automation, hlib.RACE_SHARED_ROOT))):
        return None
    if not (_is_plain_child(rs_dir, automation) and _is_plain_child(run_dir, rs_dir)
            and _is_plain_child(group_dir, run_dir)):
        return None
    return group_dir


def race_shared_root(spec: Dict, instance_dir: str) -> Optional[str]:
    """The folder ``${raceShared}`` names for this lane: the pair's shared folder
    for ``sharedFolder = "pair"`` (multiplayer T-54; None when it is unusable, which
    staging already refused), this half's own for ``"pair-synced"``, else ``<instance>/rs/0``."""
    if hlib.spec_uses_synced_folders(spec):
        return _synced_folder_root(spec)
    if hlib.spec_uses_pair_folder(spec):
        return _pair_shared_root()
    return hlib.race_shared_dir(instance_dir)


def stage_race_overlay(spec: Dict, instance_dir: str, target_save: str,
                       logger: HarnessLogger) -> bool:
    """Make the staged save the race save the spec declares (multiplayer T-48): lay
    `[fixture.raceOverlay]` over it, then write the lane's shared folder into the
    save's own `local.cfg` (an overlay's or a harvested race fixture's). True when
    done, and for a spec without `[fixture.race]` (nothing touched); False, logged, on
    any fault. The rules are `raceoverlay`'s."""
    if hlib.spec_race_fixture(spec) is None:
        return True
    declared = raceoverlay.declared_race_overlay(spec.get("fixture"))
    race_dir = os.path.join(target_save, *raceoverlay.RACE_SAVE_DIR)
    try:
        if declared is not None and _CTX.stage_from:
            with open(os.path.join(target_save, "persistent.sfs"), "rb") as fh:
                raceoverlay.check_handover(fh.read().decode("utf-8"), declared[1])
            logger.info("Stage", "race overlay not laid: the save handed over is the race save "
                        "slot=%d save=%s" % (declared[1], os.path.basename(target_save)))
        elif declared is not None:
            name, slot = declared
            if os.path.lexists(race_dir):
                raise raceoverlay.RaceOverlayError(
                    "the save template already carries race files (Parsek/Race)")
            node, files = _overlay_seat(spec)
            sfs_path = os.path.join(target_save, "persistent.sfs")
            with open(sfs_path, "rb") as fh:
                patched = raceoverlay.splice_race_node(fh.read().decode("utf-8"), node)
            with open(sfs_path, "wb") as fh:
                fh.write(patched.encode("utf-8"))
            _write_tree(race_dir, files)
            player = raceoverlay.declared_race_player(spec.get("fixture"))
            if player is not None:
                _write_join_record(race_shared_root(spec, instance_dir), player["id"],
                                   files[raceoverlay.RACE_OWN_PLAYER_FILE])
            logger.info("Stage", "race overlay staged name=%s slot=%d files=%d save=%s"
                        % (name, slot, len(_tree_rows(race_dir)), os.path.basename(target_save)))
        local_path = os.path.join(race_dir, raceoverlay.RACE_LOCAL_FILE)
        if declared is None and not os.path.isfile(local_path):
            return True
        with open(local_path, "rb") as fh:
            local_text = fh.read().decode("utf-8")
        local_text, resolved = raceoverlay.resolve_shared_folder(
            local_text, os.path.abspath(race_shared_root(spec, instance_dir) or ""))
        if declared is None and resolved == 0 and not raceoverlay.names_a_folder(local_text):
            return True  # a race save whose player picked no folder yet
        if resolved != 1:
            raise raceoverlay.RaceOverlayError(
                "%s names %s %d times, expected once"
                % (local_path, raceoverlay.RACE_SHARED_TOKEN, resolved))
        with open(local_path, "wb") as fh:
            fh.write(local_text.encode("utf-8"))
        logger.info("Stage", "race save points at the lane's shared folder save=%s"
                    % os.path.basename(target_save))
        end = _stage_race_end(spec, instance_dir, race_dir)
        if end is not None:
            logger.info("Stage", "race end date staged end=%s save=%s"
                        % (end, os.path.basename(target_save)))
    except (raceoverlay.RaceOverlayError, OSError, UnicodeDecodeError) as ex:
        logger.error("Stage", "race overlay: %s; aborting pre-boot (INVALID staging)" % ex)
        return False
    return True


def _overlay_seat(spec: Dict) -> Tuple[List[str], Dict[str, bytes]]:
    """The race node's lines and the race files of the declared overlay's seat, as they are
    committed or, for a `player` with no folder, made from the overlay's first seat."""
    name, slot = raceoverlay.declared_race_overlay(spec.get("fixture"))
    player = raceoverlay.declared_race_player(spec.get("fixture"))
    root = os.path.join(RACE_OVERLAYS_DIR, name)
    source = os.path.join(root, "slot%d" % slot)
    if player is not None:
        if os.path.lexists(source):
            raise raceoverlay.RaceOverlayError("%s is there, so its seat takes no player" % source)
        seats = sorted(n for n in (os.listdir(root) if os.path.isdir(root) else ())
                       if n.startswith("slot"))
        source = os.path.join(root, seats[0] if seats else "slot0")
    files_dir = os.path.join(source, raceoverlay.RACE_OVERLAY_FILES_DIR)
    if not _is_strictly_inside(source, RACE_OVERLAYS_DIR) or not os.path.isdir(files_dir):
        raise raceoverlay.RaceOverlayError("overlay folder %s is missing" % files_dir)
    if _tree_has_link(source):
        raise raceoverlay.RaceOverlayError("%s holds a link or junction" % source)
    with open(os.path.join(source, raceoverlay.RACE_OVERLAY_NODE_FILE), "rb") as fh:
        node = fh.read().decode("utf-8")
    files = _read_tree(files_dir)
    if player is not None:
        node, files = raceoverlay.seat_of_player(node, files, player, slot)
    return raceoverlay.read_race_node(node, slot), files


def _write_tree(root: str, files: Dict[str, bytes]) -> None:
    os.makedirs(_io_path(root), exist_ok=True)
    for rel, data in files.items():
        path = os.path.join(root, *rel.split("/"))
        os.makedirs(_io_path(os.path.dirname(path)), exist_ok=True)
        with open(_io_path(path), "wb") as fh:
            fh.write(data)


def _write_join_record(shared: Optional[str], player_id: str, record: bytes) -> None:
    """What the join in the game leaves in the shared folder: the player's folder with their
    `player.cfg`, the same bytes as in the save."""
    own = os.path.join(shared or "", "players", player_id)
    if not shared or not os.path.isdir(shared) or os.path.lexists(own):
        raise raceoverlay.RaceOverlayError("the shared folder %s is missing or has %s already"
                                           % (shared, player_id))
    _write_tree(own, {"player.cfg": record})


def _stage_race_end(spec: Dict, instance_dir: str, race_dir: str) -> Optional[str]:
    """Write the declared end date into the shared `race.cfg` and the save's own, and return
    it; None when the spec declares none. The two must be the same: the creator's game puts
    its own copy back over a shared one that differs."""
    end = (hlib.spec_race_fixture(spec) or {}).get(hlib.RACE_END_KEY)
    if end is None:
        return None
    paths = [os.path.join(folder, raceoverlay.RACE_FILE)
             for folder in (race_shared_root(spec, instance_dir) or "", race_dir)]
    texts = []
    for path in paths:
        with open(_io_path(path), "rb") as fh:
            texts.append(fh.read().decode("utf-8"))
    if end == hlib.RACE_END_NOW:
        now = utcnow_iso()
        had = raceoverlay.end_date(texts[0])
        end = had if had is not None and had < now else now
    elif hlib.race_end_seconds(end) is not None:
        end = utcnow_iso(hlib.race_end_seconds(end))
    for path, text in zip(paths, texts):
        with open(_io_path(path), "wb") as fh:
            fh.write(raceoverlay.with_end_date(text, end).encode("utf-8"))
    return end


def _staged_overlay(spec: Dict, instance_dir: str) -> Tuple[List[str], Dict[str, bytes]]:
    """The declared overlay as `stage_race_overlay` lays it: the race node's lines, and the
    files by path under the save's Parsek/."""
    if hlib.RACE_END_KEY in (hlib.spec_race_fixture(spec) or {}):
        raise raceoverlay.RaceOverlayError("a lane with an endDate cannot compare its race files")
    node, files = _overlay_seat(spec)
    local = files[raceoverlay.RACE_LOCAL_FILE].decode("utf-8")
    files[raceoverlay.RACE_LOCAL_FILE] = raceoverlay.resolve_shared_folder(
        local, os.path.abspath(race_shared_root(spec, instance_dir) or ""))[0].encode("utf-8")
    return node, {raceoverlay.RACE_SAVE_DIR[1] + "/" + rel: data for rel, data in files.items()}


def _read_tree(root: str) -> Dict[str, bytes]:
    files: Dict[str, bytes] = {}
    for rel, _size, _sha in _tree_rows(root):
        with open(_io_path(os.path.join(root, *rel.split("/"))), "rb") as fh:
            files[rel] = fh.read()
    return files


def _race_folder_entry(root: str, parts: Sequence[str]) -> Optional[str]:
    """``root``/<parts> when every part of it that exists on disk is a plain child
    of the one before (no link, no junction, no other resolution) and the whole path
    resolves strictly inside ``root``; None otherwise. The entry itself may be
    absent (a replace creates it)."""
    expected = os.path.normcase(os.path.realpath(root))
    path = root
    for part in parts:
        path = os.path.join(path, part)
        expected = os.path.join(expected, os.path.normcase(part))
        if not os.path.lexists(path):
            break
        if os.path.islink(path) or os.path.normcase(os.path.realpath(path)) != expected:
            return None
    if not _is_strictly_inside(path, root):
        return None
    return path


def _tree_has_link(path: str) -> bool:
    """True when ``path`` or anything below it is a link or a junction (a folder
    whose real path is not its parent's real path plus its name)."""
    if os.path.islink(path):
        return True
    if not os.path.isdir(path):
        return False
    for dirpath, dirs, files in os.walk(path, followlinks=False):
        for name in dirs + files:
            child = os.path.join(dirpath, name)
            if os.path.islink(child):
                return True
            if os.path.isdir(child) and not _is_plain_child(child, dirpath):
                return True
    return False


def _remove_entry(path: str) -> bool:
    """Remove the file or folder ``path`` (already contained and link-free)."""
    if os.path.isdir(path) and not os.path.islink(path):
        return _rmtree_contained(path, os.path.dirname(path))
    os.remove(_io_path(path))
    return not os.path.lexists(path)


def apply_race_folder_step(args: Dict, instance_dir: str,
                           pair_folder: bool = False,
                           pair_root: Optional[str] = None) -> Tuple[bool, str]:
    """Carry out one ``raceFolder`` harness step on the lane's race shared folder.
    ``(True, "done")`` or ``(False, <why>)``; nothing is touched on a refusal. The
    args are re-checked with the validator spec validation used, then every path
    on disk is checked: the shared folder must be the plain ``<instance>/rs/0``,
    and the target and the fixture entry must resolve through no link or junction
    inside their folders (hlib "Harness-side steps")."""
    problems = hlib.race_folder_args_problems("raceFolder", args, True,
                                              list_race_fixtures())
    if problems:
        return False, "args refused: %s" % "; ".join(problems)
    op = args.get(hlib.RACE_FOLDER_OP_KEY)
    rel = args.get(hlib.RACE_FOLDER_PATH_KEY)
    parts = hlib.race_folder_path_parts(rel) if rel is not None else ()
    if pair_folder:
        root = pair_root
        if root is None:
            return False, ("the pair's shared folder %s is missing, or is not the plain "
                           "<automation>/%s/<run>/<group>"
                           % (_CTX.pair_shared, RACE_SHARED_ROOT_DIRNAME))
    else:
        rs_dir = os.path.join(instance_dir, RACE_SHARED_ROOT_DIRNAME)
        root = os.path.join(rs_dir, RACE_SHARED_LEAF)
        if not (os.path.isdir(root) and _is_strictly_inside(root, instance_dir)
                and _is_plain_child(rs_dir, instance_dir) and _is_plain_child(root, rs_dir)
                and not _is_strictly_inside(root, FIXTURES_DIR)):
            return False, ("the race shared folder %s is missing, or is not the plain "
                           "<instance>/%s/%s"
                           % (root, RACE_SHARED_ROOT_DIRNAME, RACE_SHARED_LEAF))
    target = _race_folder_entry(root, parts) if parts else root
    if target is None:
        return False, "path %r resolves through a link or outside the shared folder" % rel
    src = None
    if op == hlib.RACE_FOLDER_OP_REPLACE:
        src_root = os.path.join(RACE_FIXTURES_DIR,
                                hlib.race_fixture_name(args[hlib.RACE_FOLDER_FROM_KEY]))
        if not (os.path.isdir(src_root) and _is_strictly_inside(src_root, RACE_FIXTURES_DIR)
                and _is_plain_child(src_root, RACE_FIXTURES_DIR)):
            return False, "fixture %s missing or outside %s" % (src_root, RACE_FIXTURES_DIR)
        src = _race_folder_entry(src_root, parts) if parts else src_root
        if src is None or not os.path.lexists(src):
            return False, "the fixture has no entry %r" % rel
        if _tree_has_link(src):
            return False, "the fixture entry %s holds a link or junction" % src
        if not (os.path.isdir(src) or os.path.isfile(src)):
            return False, "the fixture entry %s is neither a file nor a folder" % src
    elif not os.path.lexists(target):
        return False, "op=%s: %r does not exist in the shared folder" % (op, rel)
    if os.path.lexists(target) and _tree_has_link(target):
        return False, "%r holds a link or junction" % (rel or ".")
    if op == hlib.RACE_FOLDER_OP_EDIT:
        if not os.path.isfile(target):
            return False, "op=edit: %r is not a regular file" % rel
        with open(_io_path(target), "ab") as fh:
            fh.write(hlib.RACE_FOLDER_EDIT_BYTES)
        return True, "done"
    if os.path.lexists(target) and not _remove_entry(target):
        return False, "could not remove %r" % (rel or ".")
    if op == hlib.RACE_FOLDER_OP_REPLACE:
        if parts:
            os.makedirs(_io_path(os.path.dirname(target)), exist_ok=True)
        if os.path.isdir(src):
            shutil.copytree(_io_path(src), _io_path(target))
        else:
            shutil.copyfile(_io_path(src), _io_path(target))
    return True, "done"


def apply_race_save_step(args: Dict, instance_dir: str, spec: Dict) -> Tuple[bool, str]:
    """Carry out one ``raceSave`` harness step (multiplayer T-43) on a save of the lane's
    own. ``(True, "done")`` or ``(False, <why>)``; nothing is touched on a refusal."""
    template = str((spec.get("fixture") or {}).get("saveTemplate", ""))
    run_save_name = os.path.basename(template.replace("\\", "/").rstrip("/"))
    problems = hlib.race_save_args_problems("raceSave", args, True, spec, run_save_name)
    if problems:
        return False, "args refused: %s" % "; ".join(problems)
    name = hlib.race_save_step_name(spec, run_save_name, args[hlib.RACE_SAVE_SAVE_KEY])
    saves_dir = os.path.join(instance_dir, "saves")
    save = os.path.join(saves_dir, name)
    if not (os.path.isdir(save) and _is_plain_child(saves_dir, instance_dir)
            and _is_plain_child(save, saves_dir)):
        return False, "save %r is missing, or is not a plain folder of saves/" % name
    if args[hlib.RACE_SAVE_OP_KEY] == hlib.RACE_SAVE_OP_UNCHANGED:
        try:
            with open(os.path.join(save, "persistent.sfs"), "rb") as fh:
                text = fh.read().decode("utf-8")
            changed = raceoverlay.differences(text, _read_tree(os.path.join(save, raceoverlay.RACE_SAVE_DIR[0])),
                                              *_staged_overlay(spec, instance_dir))
        except (raceoverlay.RaceOverlayError, OSError, UnicodeDecodeError) as ex:
            return False, str(ex)
        return (False, "the game changed %s" % ", ".join(changed)) if changed else (True, "done")
    if args[hlib.RACE_SAVE_OP_KEY] == hlib.RACE_SAVE_OP_SINGLE:
        race_dir = _race_folder_entry(save, raceoverlay.RACE_SAVE_DIR)
        path = _race_folder_entry(save, ("persistent.sfs",))
        if race_dir is None or not os.path.isdir(race_dir) or path is None:
            return False, "save %r has no plain %s" % (name, "/".join(raceoverlay.RACE_SAVE_DIR))
        try:
            with open(_io_path(path), "rb") as fh:
                text = raceoverlay.without_race(fh.read().decode("utf-8"))
            with open(_io_path(path), "wb") as fh:
                fh.write(text.encode("utf-8"))
        except (raceoverlay.RaceOverlayError, OSError, UnicodeDecodeError) as ex:
            return False, str(ex)
        # The template has no Parsek data (stage_race_overlay), so nothing else is lost with it.
        return (True, "done") if _rmtree_contained(os.path.dirname(race_dir), save) \
            else (False, "could not remove Parsek/")
    if args[hlib.RACE_SAVE_OP_KEY] == hlib.RACE_SAVE_OP_CRAFT:
        return _copy_craft(os.path.join(saves_dir, run_save_name), save)
    lose = args[hlib.RACE_SAVE_OP_KEY] == hlib.RACE_SAVE_OP_LOSE
    parts = [raceoverlay.RACE_SAVE_DIR + (f,)
             for f in (raceoverlay.RACE_FILE, raceoverlay.RACE_LOCAL_FILE)] if lose \
        else [("persistent.sfs",)]
    files = [_race_folder_entry(save, p) for p in parts]
    for path, rel in zip(files, parts):
        if path is None or not os.path.isfile(path):
            return False, "save %r has no plain file %s" % (name, "/".join(rel))
    if lose:
        for path in files:
            if not _remove_entry(path):
                return False, "could not remove %s" % os.path.basename(path)
        return True, "done"
    with open(_io_path(files[0]), "rb") as fh:
        try:
            text = raceoverlay.add_newer_race(fh.read().decode("utf-8"))
        except (raceoverlay.RaceOverlayError, UnicodeDecodeError) as ex:
            return False, str(ex)
    with open(_io_path(files[0]), "wb") as fh:
        fh.write(text.encode("utf-8"))
    return True, "done"


def _copy_craft(source: str, target: str) -> Tuple[bool, str]:
    """Every craft of the save ``source`` into the save ``target``, for ``raceSave op=craft``."""
    copied = 0
    for editor in ("VAB", "SPH"):
        craft_dir = _race_folder_entry(source, ("Ships", editor))
        if craft_dir is None or not os.path.isdir(craft_dir):
            continue
        for name in sorted(n for n in os.listdir(craft_dir) if n.endswith(".craft")):
            path = _race_folder_entry(source, ("Ships", editor, name))
            if path is None or not os.path.isfile(path):
                return False, "Ships/%s/%s is no plain file" % (editor, name)
            if _race_folder_entry(target, ("Ships", editor)) is None:
                return False, "Ships/%s of the other save is no plain folder" % editor
            os.makedirs(_io_path(os.path.join(target, "Ships", editor)), exist_ok=True)
            to = _race_folder_entry(target, ("Ships", editor, name))
            if to is None:
                return False, "Ships/%s/%s of the other save is no plain file" % (editor, name)
            shutil.copyfile(_io_path(path), _io_path(to))
            copied += 1
    return (True, "done") if copied else (False, "the run save has no craft")


def harness_step_row(step: Dict, step_id: str) -> Dict:
    """The result row a harness step starts from (``driver.harnessSteps``)."""
    kind = hlib.harness_step_kind(step)
    args = step.get("args")
    args = dict(args) if isinstance(args, dict) else {}
    if kind == hlib.BARRIER_STEP:
        return {"id": step_id, "harness": kind, "name": args.get(hlib.BARRIER_NAME_KEY),
                "timeout": args.get(hlib.BARRIER_TIMEOUT_KEY), "met": False, "reason": "",
                "waited": 0.0}
    if kind == hlib.RACE_SAVE_STEP:
        return {"id": step_id, "harness": kind, "op": args.get(hlib.RACE_SAVE_OP_KEY),
                "save": args.get(hlib.RACE_SAVE_SAVE_KEY), "met": False, "reason": ""}
    if kind == hlib.FOLDER_SYNC_STEP:
        return {"id": step_id, "harness": kind, "op": args.get(hlib.FOLDER_SYNC_OP_KEY),
                "how": args.get(hlib.FOLDER_SYNC_HOW_KEY), "met": False, "reason": "", "files": 0}
    return {"id": step_id, "harness": kind,
            "op": args.get(hlib.RACE_FOLDER_OP_KEY),
            "path": args.get(hlib.RACE_FOLDER_PATH_KEY),
            "from": args.get(hlib.RACE_FOLDER_FROM_KEY),
            "met": False, "reason": "", "files": 0, "bytes": 0}


def _write_marker(path: str, text: str) -> None:
    """Write a small marker file whole (tmp + rename), so a reader polling for it
    never sees it half written."""
    tmp = "%s.tmp-%d" % (path, os.getpid())
    with open(tmp, "w", encoding="utf-8", newline="\n") as fh:
        fh.write(text)
    os.replace(tmp, path)


def wait_at_barrier(barrier_dir: str, name: str, role: str, timeout: float,
                    now_fn: Callable[[], float] = time.monotonic,
                    sleep_fn: Callable[[float], None] = time.sleep,
                    poll_seconds: float = hlib.BARRIER_POLL_SECONDS) -> Tuple[bool, str, float]:
    """One half's barrier (multiplayer T-54): write ``<name>.<role>.arrived`` into
    the pair's barrier folder, then poll until the partner's arrival (met), the
    partner's ``.ended`` marker or the timeout (lost; hlib.barrier_decision).
    Returns (met, reason, seconds waited)."""
    partner = hlib.pair_partner_role(role)
    _write_marker(os.path.join(barrier_dir, hlib.barrier_arrival_file(name, role)),
                  "%s pid=%d\n" % (utcnow_iso(), os.getpid()))
    arrived = os.path.join(barrier_dir, hlib.barrier_arrival_file(name, partner))
    ended = os.path.join(barrier_dir, hlib.pair_ended_file(partner))
    gave_up = os.path.join(barrier_dir, hlib.barrier_gave_up_file(name, partner))
    start = now_fn()
    while True:
        elapsed = now_fn() - start
        decision, reason = hlib.barrier_decision(os.path.exists(arrived), os.path.exists(ended),
                                                 elapsed, float(timeout), name, partner,
                                                 os.path.exists(gave_up))
        if decision == hlib.BARRIER_LOST:
            # Our arrival file stays; this marker tells a late partner we left.
            try:
                _write_marker(os.path.join(barrier_dir, hlib.barrier_gave_up_file(name, role)),
                              "%s pid=%d %s\n" % (utcnow_iso(), os.getpid(), reason))
            except OSError:
                pass
        if decision != hlib.BARRIER_WAIT:
            return decision == hlib.BARRIER_MET, reason, elapsed
        sleep_fn(poll_seconds)


def mark_pair_ended(spec: Dict, logger, why: str) -> None:
    """Write this half's ``<role>.ended`` marker once (multiplayer T-54): it
    reaches no further barrier, so a partner waiting at one is released as
    partner-lost at once instead of at its timeout. A no-op for an unpaired lane."""
    ident = hlib.spec_pair_identity(spec)
    if ident is None or not _CTX.pair_dir:
        return
    path = os.path.join(_CTX.pair_dir, hlib.pair_ended_file(ident[1]))
    if os.path.exists(path):
        return
    try:
        _write_marker(path, "%s pid=%d %s\n" % (utcnow_iso(), os.getpid(), why))
        logger.info("Pair", "pair %s role %s ended (%s): %s" % (ident[0], ident[1], why, path))
    except OSError as exc:
        logger.warn("Pair", "could not write the ended marker %s (%s); the partner waits "
                            "for its barrier timeout instead" % (path, exc))


def run_barrier_step(step: Dict, row: Dict, spec: Dict) -> Tuple[bool, str]:
    """Carry out one barrier step for this half; (met, reason)."""
    ident = hlib.spec_pair_identity(spec)
    if ident is None or not _CTX.pair_dir or not os.path.isdir(_CTX.pair_dir):
        return False, ("no pair barrier folder (a paired lane flies only from "
                       "tools/parallel_runner.py)")
    args = step.get("args") if isinstance(step.get("args"), dict) else {}
    problems = hlib.barrier_args_problems("barrier", args, True, None)
    if problems:
        return False, "args refused: %s" % "; ".join(problems)
    met, reason, waited = wait_at_barrier(_CTX.pair_dir, args[hlib.BARRIER_NAME_KEY],
                                          ident[1], float(args[hlib.BARRIER_TIMEOUT_KEY]))
    row["waited"] = round(waited, 3)
    return met, reason


def run_folder_sync_step(args: Dict, row: Dict, spec: Dict) -> Tuple[bool, str]:
    """Carry out one ``folderSync`` step of a pair-synced half; (met, reason)."""
    problems = hlib.folder_sync_args_problems("folderSync", args,
                                              hlib.spec_uses_synced_folders(spec))
    if problems:
        return False, "args refused: %s" % "; ".join(problems)
    pull = _CTX.folder_pull
    if pull is None or _synced_folder_root(spec) is None:
        return False, "this half has no folder of its own (staging makes it)"
    op = args[hlib.FOLDER_SYNC_OP_KEY]
    if op == hlib.FOLDER_SYNC_OP_START:
        pull.start()
        return True, "running"
    if op == hlib.FOLDER_SYNC_OP_WAIT:
        met, reason = pull.wait(float(args[hlib.FOLDER_SYNC_TIMEOUT_KEY]))
        row["files"] = pull.files
        return met, reason
    if pull.running:
        return False, "op=pull while the client runs by itself"
    row["files"] = pull.pull(args[hlib.FOLDER_SYNC_HOW_KEY])
    # A state that no file is in proves nothing about the game.
    return row["files"] > 0, "files=%d" % row["files"]


def run_harness_step(step: Dict, index: int, step_id: str, instance_dir: str,
                     logger: HarnessLogger, spec: Optional[Dict] = None) -> Dict:
    """Run one harness step (multiplayer T-06, T-54) and return its result row.
    Failure isolation: any exception is a refused step (the caller stops the
    drive), never a crash of the attempt. A barrier whose partner is lost carries
    ``subkind = partner-lost``; every other failure is INVALID(harness-step)."""
    kind = hlib.harness_step_kind(step)
    args = step.get("args")
    args = dict(args) if isinstance(args, dict) else {}
    row = harness_step_row(step, step_id)
    subkind = hlib.HARNESS_STEP_INVALID_SUBKIND
    pair_folder = hlib.spec_uses_pair_folder(spec)
    try:
        if kind == hlib.BARRIER_STEP:
            subkind = hlib.PARTNER_LOST_SUBKIND
            ok, reason = run_barrier_step(step, row, spec or {})
        elif kind == hlib.RACE_SAVE_STEP:
            ok, reason = apply_race_save_step(args, instance_dir, spec or {})
        elif kind == hlib.FOLDER_SYNC_STEP:
            ok, reason = run_folder_sync_step(args, row, spec or {})
        elif kind != hlib.RACE_FOLDER_STEP:
            ok, reason = False, "unknown harness step kind %r" % kind
        else:
            ok, reason = apply_race_folder_step(
                args, instance_dir, pair_folder=pair_folder,
                pair_root=race_shared_root(spec or {}, instance_dir) if pair_folder else None)
        if ok and kind == hlib.RACE_FOLDER_STEP:
            rows = _tree_rows(race_shared_root(spec or {}, instance_dir))
            row["files"], row["bytes"] = len(rows), sum(r[1] for r in rows)
    except Exception as exc:  # noqa: BLE001 - a harness fault is an INVALID, not a crash
        ok, reason = False, "%s: %s" % (type(exc).__name__, exc)
        subkind = hlib.HARNESS_STEP_INVALID_SUBKIND
    row["met"], row["reason"] = ok, reason
    if not ok:
        row["subkind"] = subkind
    if ok and kind == hlib.BARRIER_STEP:
        logger.info("Drive", "harness step=%d id=%s %s %s result=met waited=%.1fs: %s "
                             "(no channel line written)"
                    % (index, step_id, kind, hlib.format_harness_step_args(step),
                       row["waited"], reason))
    elif ok and kind == hlib.FOLDER_SYNC_STEP:
        logger.info("Drive", "harness step=%d id=%s %s %s result=done %s (no channel line written)"
                    % (index, step_id, kind, hlib.format_harness_step_args(step), reason))
    elif ok and kind == hlib.RACE_SAVE_STEP:
        logger.info("Drive", "harness step=%d id=%s %s %s result=done (no channel line written)"
                    % (index, step_id, kind, hlib.format_harness_step_args(step)))
    elif ok:
        logger.info("Drive", "harness step=%d id=%s %s %s result=done files=%d bytes=%d "
                             "(no channel line written)"
                    % (index, step_id, kind, hlib.format_race_folder_step_args(args),
                       row["files"], row["bytes"]))
    else:
        logger.warn("Drive", "harness step=%d id=%s %s %s REFUSED: %s -> INVALID(%s)"
                    % (index, step_id, kind, hlib.format_harness_step_args(step),
                       reason, subkind))
    return row


def _snapshot_race_shared(run_id: str, spec: Dict, instance_dir: str,
                          logger: HarnessLogger) -> Optional[Dict]:
    """Copy the lane's race shared folder to ``results/<runId>_race/`` and write its
    listing to ``results/<runId>_race.listing.txt``. Taken as soon as the lane's KSP
    exits, before the next lane stages over the instance, in both the serial and
    the pipelined loop. None for a spec without ``[fixture.race]``; otherwise the
    record for the result's ``raceSnapshot`` key. Verdict-neutral: a failure is a
    Warn with ``ran=False``."""
    if hlib.spec_race_fixture(spec) is None:
        return None
    snap = dict(_EMPTY_RACE_SNAPSHOT)
    dst = os.path.join(RESULTS_DIR, run_id + hlib.RACE_SNAPSHOT_DIR_SUFFIX)
    tmp = dst + SAVE_SNAPSHOT_TMP_SUFFIX
    try:
        src = race_shared_root(spec, instance_dir)
        if not src or not os.path.isdir(src):
            snap["reason"] = "no-shared-folder"
            logger.info("Snapshot", "race shared-folder snapshot run=%s result=skipped "
                                    "reason=no-shared-folder" % run_id)
            return snap
        os.makedirs(RESULTS_DIR, exist_ok=True)
        for stale in (tmp, dst):
            if os.path.lexists(stale) and not _rmtree_contained(stale, RESULTS_DIR):
                raise OSError("could not clear %s" % stale)
        shutil.copytree(_io_path(src), _io_path(tmp))
        slimrun.replace_patiently(tmp, dst)
        rows = _tree_rows(dst)
        listing = os.path.join(RESULTS_DIR, run_id + hlib.RACE_LISTING_SUFFIX)
        with open(listing, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(hlib.format_race_listing(run_id, rows))
        snap.update({"ran": True, "path": os.path.basename(dst),
                     "listing": os.path.basename(listing), "files": len(rows),
                     "bytes": sum(r[1] for r in rows), "reason": "copied"})
        logger.info("Snapshot", "race shared-folder snapshot run=%s result=copied files=%d "
                                "bytes=%d path=%s" % (run_id, snap["files"], snap["bytes"], dst))
    except Exception as exc:  # noqa: BLE001 - failure isolation by design
        snap.update({"ran": False, "path": None, "listing": None, "files": 0, "bytes": 0,
                     "reason": "copy-failed %s" % type(exc).__name__})
        logger.warn("Snapshot", "race shared-folder snapshot FAILED run=%s (%s: %s); verdict "
                                "unaffected" % (run_id, type(exc).__name__, exc))
        if os.path.lexists(tmp):
            _rmtree_contained(tmp, RESULTS_DIR)
    try:
        _prune_race_snapshot_dirs(os.path.basename(dst), logger)
    except Exception as exc:  # noqa: BLE001 - failure isolation by design
        logger.warn("Snapshot", "race-snapshot retention FAILED run=%s (%s: %s); verdict "
                                "unaffected" % (run_id, type(exc).__name__, exc))
    return snap


def _stage_second_save(template_abs: str, target: str, saves_dir: str,
                       logger: HarnessLogger) -> bool:
    """Copy a two-career lane's second save into place (over a previous run's copy), with
    the two craft folders stock makes for every save. False = INVALID(staging)."""
    if not _is_strictly_inside(target, saves_dir) or not os.path.isdir(template_abs):
        logger.error("Stage", "second save: template %s missing, or target %s outside saves/; "
                              "aborting pre-boot (INVALID staging)" % (template_abs, target))
        return False
    if os.path.isdir(target):
        shutil.rmtree(target, ignore_errors=True)
    shutil.copytree(template_abs, target)
    for facility_dir in ("VAB", "SPH"):
        os.makedirs(os.path.join(target, "Ships", facility_dir), exist_ok=True)
    logger.info("Stage", "stage second save=%s template=%s"
                % (os.path.basename(target), os.path.basename(template_abs)))
    return True


def stage_fixture(spec: Dict, instance_dir: str, runtime: Runtime,
                  logger: HarnessLogger) -> Tuple[bool, str, str]:
    """Stage the scenario's fixture. Returns (ok, run_save_name, subkind); subkind
    is "" on success, "spec-invalid" on a containment violation (a runSaveName that
    escapes saves/), "staging" on a missing template OR an unsatisfiable shared-craft
    overlay (missing/unreadable manifest, a declared craft absent from the library, or
    a fixture that both declares and commits one), or "stage-inject-noop" when a
    requested fixture injection left no fixture on disk (fail-closed postcondition;
    the run never boots KSP)."""
    fixture = spec.get("fixture", {}) or {}
    save_template = fixture.get("saveTemplate", "")
    run_save_name = os.path.basename(save_template.replace("\\", "/").rstrip("/"))
    saves_dir = os.path.join(instance_dir, "saves")
    target_save = os.path.join(saves_dir, run_save_name)

    # (0) BELT-AND-BRACES containment assert (S1): hlib.validate_spec already
    # rejects a non-filename-safe runSaveName before launch, but before ANY
    # destructive rmtree/copytree confirm the resolved target is strictly inside
    # saves/. A target that escapes (traversal, symlink, cross-drive) aborts as
    # INVALID(spec-invalid) with NOTHING removed or copied.
    if not _is_strictly_inside(target_save, saves_dir):
        logger.error("Stage", "save containment violation: runSaveName=%r target=%s escapes saves=%s; aborting (INVALID spec-invalid)"
                     % (run_save_name, os.path.realpath(target_save), os.path.realpath(saves_dir)))
        return False, run_save_name, "spec-invalid"

    # (1) remove any prior staged save, (2) copy the template verbatim.
    template_abs = os.path.join(HARNESS_ROOT, save_template)
    if _CTX.stage_from:
        # A campaign runner's chained stage: the previous stage's harvested save,
        # staged under this spec's own leaf (the shared-ship overlay keys on it).
        template_abs = _CTX.stage_from
        logger.info("Stage", "campaign handover: staging %s instead of %s as save=%s"
                    % (template_abs, save_template, run_save_name))
    if not os.path.isdir(template_abs):
        # Fixtures may not be committed (heavy); a missing template is a staging
        # failure, surfaced by the caller as INVALID(admission-adjacent staging).
        logger.error("Stage", "save template missing: %s" % template_abs)
        # An OPERATOR-LOCAL template (fixtures/local-saves/...) is EXPECTED to be
        # absent on any machine but the operator's, so the useful thing to add is the
        # command that produces it rather than a second way of saying it is missing.
        # The verdict is unchanged either way - this is one extra error LINE, not a
        # different classification.
        hint = hlib.local_fixture_hint(save_template)
        if hint:
            logger.error("Stage", "save template: %s" % hint)
        return False, run_save_name, "staging"
    if os.path.isdir(target_save):
        shutil.rmtree(target_save, ignore_errors=True)
    # (1b) reap prior PreParsekBackup siblings (career-fixtures review F2):
    # a fixture with NO Parsek footprint (the fresh-* ledger saves) triggers
    # Parsek's pre-Parsek backup on every run's cold OnLoad, and the backup
    # lands as a saves-root SIBLING "<name> (pre-Parsek <ts>)" outside the
    # run-save leaf -- unbounded Load-menu clutter without this reap. Never
    # pre-seed the backup marker instead: that would create the very Parsek
    # footprint the fresh-contact scenarios exclude.
    # A NewGame `as=<runSave>-<suffix>` step (the main-menu save switch) creates a second
    # Parsek-less save; should a backup be written for it, it lands as
    # "<runSave>-<suffix> (pre-Parsek <ts>)" and is reaped
    # by the same rule (hlib.is_run_save_backup_entry), and so is the save a rewatch's return
    # point became, "<runSave> (before rewatch <ts>)" (lane MRW-20). The second save itself is left for
    # the next run's NewGame to overwrite, like stock's New Game.
    if os.path.isdir(saves_dir):
        for entry in os.listdir(saves_dir):
            if hlib.is_run_save_backup_entry(entry, run_save_name):
                backup_dir = os.path.join(saves_dir, entry)
                if os.path.isdir(backup_dir) and _is_strictly_inside(backup_dir, saves_dir):
                    shutil.rmtree(backup_dir, ignore_errors=True)
                    logger.verbose("Stage", "reaped a save Parsek made in a prior run: %s" % entry)
    # (1c) multiplayer T-04: remove every `snapshotSaves` save a prior run left, so a
    # folder present after this flight is this run's and an absent one reads as absent.
    # Fail closed: a stale folder that cannot be removed would be snapshotted as ours.
    for snapshot_save_name, _suffix in hlib.spec_snapshot_saves(spec, run_save_name):
        stale = os.path.join(saves_dir, snapshot_save_name)
        if not os.path.lexists(stale):
            continue
        if not _rmtree_contained(stale, saves_dir):
            logger.error("Stage", "snapshotSaves: could not remove prior save %s; aborting "
                                  "pre-boot (INVALID staging)" % stale)
            return False, run_save_name, "staging"
        logger.info("Stage", "snapshotSaves: removed prior save %s" % snapshot_save_name)
    os.makedirs(saves_dir, exist_ok=True)
    shutil.copytree(template_abs, target_save)

    # (2b) overlay the shared craft library. A craft flown by two or more fixtures
    # is committed once under fixtures/ships/ and copied in here, rather than
    # duplicated into each save's own Ships/VAB (shared-ships.toml header for the
    # rationale). This runs BEFORE injection so an injected fixture sees the same
    # Ships/VAB a verbatim template copy would have had.
    #
    # FAIL CLOSED, pre-boot: a manifest row the library cannot satisfy means the
    # staged save's `launch_vessel` will not resolve its craft, and the mission
    # would fail minutes later as a driver-INVALID with a misleading cause. The
    # error names the ship and the save instead.
    vab_dir = os.path.join(target_save, *hlib.SHARED_SHIPS_DEST_SEGMENTS)
    existing_vab = os.listdir(vab_dir) if os.path.isdir(vab_dir) else []
    shared_ships, manifest_error = load_shared_ships_manifest()
    if manifest_error:
        logger.error("Stage", "shared-ship overlay: %s" % manifest_error)
        logger.error("Stage", "aborting pre-boot (INVALID staging) staging save=%s"
                     % run_save_name)
        return False, run_save_name, "staging"
    overlay = hlib.plan_shared_ship_overlay(
        run_save_name, shared_ships, library_ship_names(), existing_vab)
    if overlay.errors:
        for err in overlay.errors:
            logger.error("Stage", "shared-ship overlay: %s" % err)
        logger.error("Stage", "aborting pre-boot (INVALID staging): %d shared-craft "
                              "error(s) staging save=%s" % (len(overlay.errors), run_save_name))
        return False, run_save_name, "staging"
    if overlay.entries:
        os.makedirs(vab_dir, exist_ok=True)
        for lib_leaf, dest_leaf in overlay.entries:
            shutil.copy2(os.path.join(SHIPS_DIR, lib_leaf), os.path.join(vab_dir, dest_leaf))
        logger.verbose("Stage", "shared-ship overlay: %d craft into %s/Ships/VAB [%s]"
                       % (len(overlay.entries), run_save_name,
                          ", ".join(d for _, d in overlay.entries)))
    else:
        # ALWAYS say something. The unlisted path is legitimate (most fixtures need
        # no shared craft) but silence here made the harness log unable to tell
        # "overlay ran" from "no manifest row", which is precisely the state a
        # dedup slip leaves behind. Naming the craftless case gives the log a
        # fingerprint to grep when a mission dies on an unresolvable launch_vessel.
        total_craft = len(existing_vab) + len(overlay.entries)
        logger.verbose("Stage", "shared-ship overlay: no rows for save=%s "
                                "(Ships/VAB carries %d committed craft)"
                       % (run_save_name, total_craft))

    # (2c) the save's two craft folders, exactly as stock creates them for a new game
    # (GamePersistence) and on a Main Menu resume (MainMenu): `Ships/VAB` and
    # `Ships/SPH`. The seam's LoadGame bypasses the Main Menu, and git cannot carry an
    # empty directory, so a staged fixture without craft had neither. The editor then
    # has no default save folder (EditorDriver.SetDefaultSaveFolder requires the
    # directory to exist) and its Launch button writes the auto-saved ship to the
    # drive root - an UnauthorizedAccessException no player can reach.
    for facility_dir in ("VAB", "SPH"):
        os.makedirs(os.path.join(target_save, "Ships", facility_dir), exist_ok=True)

    # (2d) the race shared folder (`[fixture.race]`, multiplayer T-03). Before the
    # injector, so a refused folder stops the run before the slow step. A spec
    # without the block touches nothing here.
    if not stage_race_shared(spec, instance_dir, logger):
        return False, run_save_name, "staging"

    # (2e) the second save of a two-career lane (hlib.SECOND_SAVE_KEY), staged beside the
    # run save as `<runSave>-b`. Nothing else in the pipeline reads it.
    second_template = fixture.get(hlib.SECOND_SAVE_KEY)
    if second_template and not _stage_second_save(
            os.path.join(HARNESS_ROOT, second_template),
            os.path.join(saves_dir, hlib.second_save_name(run_save_name)), saves_dir, logger):
        return False, run_save_name, "staging"

    # (3) inject synthetic recordings when requested (recording OFF by construction).
    #
    # FAIL CLOSED ON THE POSTCONDITION, not the exit code (HARNESS-INJECT-FAILS-OPEN,
    # found by S1.5 attempt 1 and reconfirmed by two full V1-map-dwell flights). The
    # injector's `dotnet test --filter Inject* --no-build` against a never-built test
    # assembly exits 0 having run NOTHING (measured), and its KSP.log lock probe
    # refuses through the same reports-success path - so `res.ok` proved the process
    # exited, never that a fixture exists. The miss then surfaced minutes later as an
    # unrelated seam rejection (`invokerewind refused: unknown-rp`), classified
    # driver-INVALID against a correct spec, after a full KSP boot (or a full flight).
    # Asserting what the preset MUST have written is mechanism-independent: it catches
    # every way an injection can no-op, pre-boot, with the cause named. The subkind is
    # NOT in RETRYABLE_INVALID_SUBKINDS on purpose - the miss is deterministic (same
    # worktree, same result), so a retry burns the `once` budget to learn nothing.
    inj = fixture.get("injectedRecordings", "none")
    if inj in INJECTION_PRESETS or hlib.is_forged_preset(inj):
        res = runtime.run_inject(instance_dir, run_save_name, INJECT_TIMEOUT_SECONDS, preset=inj)
        if not res.ok:
            logger.warn("Stage", "inject-recordings failed preset=%s exit=%s"
                        % (inj, res.exit_code))
        missing = _inject_postcondition_missing(target_save, inj)
        if missing:
            assembly = os.path.join(WORKTREE_ROOT, "Source", "Parsek.Tests",
                                    "bin", "Debug", "net472", "Parsek.Tests.dll")
            cause = ("Parsek.Tests assembly missing (never built in this worktree; the "
                     "injector's deliberate --no-build runs nothing) - remedy: "
                     "dotnet build Source/Parsek.Tests"
                     if not os.path.isfile(assembly)
                     else "injector exited without writing the fixture (assembly present; "
                          "check the KSP.log lock probe and the injector output)")
            logger.error("Stage", "inject postcondition failed preset=%s exit=%s missing=[%s]; "
                                  "aborting pre-boot (INVALID stage-inject-noop). likely cause: %s"
                         % (inj, res.exit_code, ", ".join(missing), cause))
            return False, run_save_name, "stage-inject-noop"

    # (3b) apply the spec's declared LIVE ENDPOINT STATE ([[fixture.liveState]]).
    #
    # ORDERED AFTER INJECTION, deliberately: the injector rewrites the staged
    # save wholesale, so patching before it would be silently undone on any
    # fixture that injects. Last writer wins, and the spec's own declaration is
    # the one that must win - every token a liveState lane pins is derived from
    # these numbers.
    #
    # FAIL CLOSED, PRE-BOOT, and this is the whole point of doing it here rather
    # than trusting the fixture: a patch that quietly did nothing would leave the
    # lane measuring the UNPATCHED fixture and produce a GREEN run that proves
    # the opposite of what its header claims. Every fault - a pid the save does
    # not carry, a resource the vessel does not have, an amount above maxAmount,
    # a window index out of range - aborts with the cause named and KSP never
    # launched. Same containment discipline as the rest of this function: the
    # file must resolve strictly inside saves/.
    live_state = savepatch.declared_live_state(fixture)
    # `[[fixture.crewInventory]]` (coverage wave 10) rides the same read / patch /
    # write, second: it touches only GAME / ROSTER, disjoint from liveState.
    crew_inventory = savepatch.declared_crew_inventory(fixture)
    # `[[fixture.partInventory]]` (the ground-science cluster lanes) rides it third:
    # FLIGHTSTATE container parts, applied AFTER liveState so a liveState removal
    # that re-points activeVessel cannot shift the vessel it addresses (it is
    # addressed by persistentId, never by index, so the order is belt and braces).
    part_inventory = savepatch.declared_part_inventory(fixture)
    # `trackingStationIntroDone = true` rides it fourth: one key of stock's
    # ScenarioNewGameIntro node, disjoint from every surface above.
    ts_intro_done = savepatch.declared_ts_intro_done(fixture)
    # `[[fixture.partPose]]`: where one part stands on its FLIGHTSTATE vessel.
    part_pose = savepatch.declared_part_pose(fixture)
    # `windowRootParts = [pid]`: one key on the dock windows of a recording older than 1.0.
    window_roots = savepatch.declared_window_root_parts(fixture)
    if (live_state or crew_inventory or part_inventory or part_pose or window_roots
            or ts_intro_done):
        sfs_path = os.path.join(target_save, "persistent.sfs")
        if not _is_strictly_inside(sfs_path, saves_dir) or not os.path.isfile(sfs_path):
            logger.error("Stage", "liveState: staged save %s has no readable "
                                  "persistent.sfs; aborting pre-boot (INVALID staging)"
                         % run_save_name)
            return False, run_save_name, "staging"
        live_notes: List[str] = []
        crew_notes: List[str] = []
        part_notes: List[str] = []
        pose_notes: List[str] = []
        root_notes: List[str] = []
        intro_notes: List[str] = []
        try:
            with open(sfs_path, "rb") as fh:
                sfs_text = fh.read().decode("utf-8")
            patched_text, live_notes = savepatch.apply_live_state(
                sfs_text, live_state, run_save_name)
            patched_text, crew_notes = savepatch.apply_crew_inventory(
                patched_text, crew_inventory)
            patched_text, part_notes = savepatch.apply_part_inventory(
                patched_text, part_inventory)
            patched_text, pose_notes = savepatch.apply_part_pose(patched_text, part_pose)
            patched_text, root_notes = savepatch.apply_window_root_parts(
                patched_text, window_roots)
            patched_text, intro_notes = savepatch.apply_ts_intro_done(
                patched_text, ts_intro_done)
            with open(sfs_path, "wb") as fh:
                fh.write(patched_text.encode("utf-8"))
        except savepatch.LiveStatePatchError as ex:
            logger.error("Stage", "%s; aborting pre-boot (INVALID staging) save=%s"
                         % (ex, run_save_name))
            return False, run_save_name, "staging"
        except (OSError, UnicodeDecodeError) as ex:
            logger.error("Stage", "liveState: could not read/write %s (%s); aborting "
                                  "pre-boot (INVALID staging)" % (sfs_path, ex))
            return False, run_save_name, "staging"
        for note in live_notes:
            logger.info("Stage", "liveState patched %s" % note)
        for note in crew_notes:
            logger.info("Stage", "crewInventory patched %s" % note)
        for note in part_notes:
            logger.info("Stage", "partInventory patched %s" % note)
        for note in pose_notes:
            logger.info("Stage", "partPose patched %s" % note)
        for note in root_notes:
            logger.info("Stage", "windowRootParts patched %s" % note)
        for note in intro_notes:
            logger.info("Stage", "trackingStationIntroDone patched %s" % note)

    # `[fixture.rewindPointClock]`: a file of its own, the staged rewind point quicksave.
    rp_clock = savepatch.declared_rewind_point_clock(fixture)
    if rp_clock is not None:
        rp_id, later_seconds = rp_clock
        rp_path = os.path.join(target_save, "Parsek", "RewindPoints", rp_id + ".sfs")
        if not _is_strictly_inside(rp_path, saves_dir) or not os.path.isfile(rp_path):
            logger.error("Stage", "rewindPointClock: staged save %s has no plain %s.sfs; "
                                  "aborting pre-boot (INVALID staging)"
                         % (run_save_name, rp_id))
            return False, run_save_name, "staging"
        try:
            with open(rp_path, "rb") as fh:
                rp_text = fh.read().decode("utf-8")
            rp_text, clock_note = savepatch.apply_rewind_point_clock(rp_text, later_seconds)
            with open(rp_path, "wb") as fh:
                fh.write(rp_text.encode("utf-8"))
        except (savepatch.LiveStatePatchError, OSError, UnicodeDecodeError) as ex:
            logger.error("Stage", "rewindPointClock: %s; aborting pre-boot (INVALID "
                                  "staging) save=%s" % (ex, run_save_name))
            return False, run_save_name, "staging"
        logger.info("Stage", "rewindPointClock patched rp=%s %s" % (rp_id, clock_note))

    # `[[fixture.rewindPointDamage]]`: the staged save's POINT node and / or the point's
    # own quicksave.
    for damage in savepatch.declared_rewind_point_damage(fixture):
        rp_id = damage["rp"]
        jobs = []
        if damage.get("corrupted"):
            jobs.append((os.path.join(target_save, "persistent.sfs"),
                         savepatch.apply_rewind_point_corrupted, rp_id))
        if damage.get("missingPart"):
            jobs.append((os.path.join(target_save, "Parsek", "RewindPoints", rp_id + ".sfs"),
                         savepatch.apply_rewind_point_missing_part, damage["missingPart"]))
        for path, apply, arg in jobs:
            if not _is_strictly_inside(path, saves_dir) or not os.path.isfile(path):
                logger.error("Stage", "rewindPointDamage: staged save %s has no plain %s; "
                                      "aborting pre-boot (INVALID staging)"
                             % (run_save_name, os.path.basename(path)))
                return False, run_save_name, "staging"
            try:
                with open(path, "rb") as fh:
                    text = fh.read().decode("utf-8")
                text, note = apply(text, arg)
                with open(path, "wb") as fh:
                    fh.write(text.encode("utf-8"))
            except (savepatch.LiveStatePatchError, OSError, UnicodeDecodeError) as ex:
                logger.error("Stage", "rewindPointDamage: %s; aborting pre-boot (INVALID "
                                      "staging) save=%s" % (ex, run_save_name))
                return False, run_save_name, "staging"
            logger.info("Stage", "rewindPointDamage patched rp=%s %s" % (rp_id, note))

    # (3c) the race overlay (`[fixture.raceOverlay]`, multiplayer T-48). After the
    # injector and the save patches, which rewrite persistent.sfs.
    if not stage_race_overlay(spec, instance_dir, target_save, logger):
        return False, run_save_name, "staging"

    # (4) stage craft files.
    craft = fixture.get("craft", []) or []
    ships_dir = os.path.join(instance_dir, "Ships")
    for c in craft:
        src = os.path.join(HARNESS_ROOT, c)
        if os.path.isfile(src):
            os.makedirs(ships_dir, exist_ok=True)
            shutil.copy2(src, ships_dir)

    # (5) truncate the four channel files + rotate any stale results file so this
    # attempt reads only its own rows (M-A2 cross-run reuse: monotonic ids +
    # truncate; design staging step 5).
    for fname in CHANNEL_FILES:
        open(os.path.join(instance_dir, fname), "w", encoding="utf-8").close()
    # (5a) a fresh save never inherits another lane's Mission Rewatch return point
    # (design-mission-rewatch.md 6.4).
    clear_rewatch_return_points(instance_dir, logger)
    # (5b) nor a boot log a two-boot lane set aside and never stitched back (killed
    # between its boots); the relaunch itself never stages, so it keeps its own.
    remove_set_aside_boot_logs(instance_dir, logger)
    results_rotated = False
    results_path = os.path.join(instance_dir, RESULTS_FILE)
    if os.path.isfile(results_path):
        try:
            os.remove(results_path)
            results_rotated = True
        except OSError:
            pass
    # The M-A7 render manifest is rotated on EXACTLY the same contract, and for
    # exactly the same reason: the recorder writes it to the instance root and
    # the instance is REUSED across runs, so a manifest left by run A is sitting
    # there when run B stages. Without this, a run B that never armed the
    # recorder (or armed it and never flushed) would read run A's file as its own
    # and evaluate a composition that belongs to a different flight - the one
    # fault `evaluate_render_composition`'s absent-manifest mismatch exists to
    # report, silently converted into a green reading of stale evidence.
    manifest_rotated = False
    manifest_path = os.path.join(instance_dir, RENDER_MANIFEST_FILENAME)
    if os.path.isfile(manifest_path):
        try:
            os.remove(manifest_path)
            manifest_rotated = True
        except OSError:
            pass
    # The ghost samples too: the sampler appends (a rewatch has several flight scenes in
    # one boot), so an older run's file would be read as the start of this one's.
    samples_path = os.path.join(instance_dir, GHOST_SAMPLES_FILENAME)
    if os.path.isfile(samples_path):
        os.remove(samples_path)

    # (6) pin the instance-wide Parsek settings sidecar to the tracers-OFF
    # baseline so this run starts from a DECLARED tracer state instead of
    # inheriting whichever SetSetting a previous scenario persisted. The matching
    # teardown write lives in run_attempt's finally.
    reset_settings_sidecar(instance_dir, logger, "stage", hlib.spec_staged_tracers(spec))

    # (7) the KSP window size. First heal any restore marker a previous run left
    # (its teardown never ran), whatever THIS spec declares, then apply this
    # spec's `[runtime] screenResolution` if it has one. The matching teardown
    # restore lives in run_attempt's finally.
    if restore_ksp_screen_settings(instance_dir, logger, "stage"):
        apply_ksp_screen_settings(spec, instance_dir, runtime, logger)
    elif hlib.spec_screen_resolution(spec) is not None:
        logger.warn("Settings", "screen-resolution apply SKIPPED: the stage restore failed, "
                                "so this run keeps the current window size")

    # (8) the stock gameplay settings (`[runtime] kspSettings`), same heal-then-
    # apply order on their own marker. Unlike the window size this one fails the
    # run closed: a settings-axis lane at the wrong budget proves nothing.
    # A failed heal refuses EVERY run, declaring or not: the file may still carry a
    # previous lane's budget / declutter values, and a lane that declares nothing would
    # otherwise boot on them (as would every later lane until a restore succeeds).
    if not restore_ksp_gameplay_settings(instance_dir, logger, "stage"):
        logger.error("Stage", "gameplay-settings: the stage restore of a leftover marker "
                              "failed, so settings.cfg may still carry another lane's "
                              "kspSettings; aborting pre-boot (INVALID staging)")
        return False, run_save_name, "staging"
    if hlib.spec_ksp_gameplay_settings(spec):
        applied_ok, _ = apply_ksp_gameplay_settings(spec, instance_dir, logger)
        if not applied_ok:
            logger.error("Stage", "gameplay-settings: kspSettings not applied; aborting "
                                  "pre-boot (INVALID staging)")
            return False, run_save_name, "staging"

    logger.info("Stage", "stage save=%s template=%s inject=%s craft=%d "
                         "results-rotated=%s manifest-rotated=%s"
                % (run_save_name, save_template, inj, len(craft), results_rotated,
                   manifest_rotated))
    return True, run_save_name, ""


# ---------------------------------------------------------------------------
# Seam driving (design Driving the seam).
# ---------------------------------------------------------------------------


def _read_response_lines(path: str) -> List[str]:
    if not os.path.isfile(path):
        return []
    try:
        with open(path, "r", encoding="utf-8", errors="replace") as fh:
            return [l.rstrip("\n") for l in fh if l.strip()]
    except OSError:
        return []


class ResponseTail:
    """Incremental reader over the append-only seam response file (seam design,
    "Orchestrator response contract"). Each poll reads only the bytes past the last
    consumed offset, so a GUI census lane writing thousands of lines no longer re-reads
    and re-parses the whole file several times a second. The split and the restart rule
    are pure (hlib.split_complete_response_lines / hlib.response_tail_restarted).

    ``lines()`` returns exactly what the whole-file ``_read_response_lines`` would (the
    torn trailing fragment included), for ``result.response_lines``. ``first_terminal``
    answers from COMPLETE lines only and is FIRST-WINS per id: an M-A2 crash-recovery
    rewrite re-emits a byte-equivalent line, so the first is what the seam's own
    orchestrator treats as authoritative - and the R10 capture store reads the SAME
    line the verdict was taken from."""

    def __init__(self, path: str):
        self.path = path
        self._offset = 0
        self._carry = b""
        self._complete: List[str] = []
        self._first_by_id: Dict[str, Dict[str, str]] = {}

    def _reset(self) -> None:
        self._offset = 0
        self._carry = b""
        self._complete = []
        self._first_by_id = {}

    def poll(self) -> List[str]:
        try:
            size = os.path.getsize(self.path)
        except OSError:
            return self.lines()
        if hlib.response_tail_restarted(self._offset, size):
            self._reset()
        if size > self._offset:
            try:
                with open(self.path, "rb") as fh:
                    fh.seek(self._offset)
                    chunk = fh.read(size - self._offset)
            except OSError:
                return self.lines()
            self._offset += len(chunk)
            new_lines, self._carry = hlib.split_complete_response_lines(self._carry, chunk)
            for line in new_lines:
                parsed = hlib._parse_response_line(line)
                if parsed is not None and parsed.get("id") not in self._first_by_id:
                    self._first_by_id[parsed.get("id")] = parsed
            self._complete.extend(new_lines)
        return self.lines()

    def lines(self) -> List[str]:
        return self._complete + hlib.torn_response_tail_lines(self._carry)

    def first_terminal(self, step_id: str) -> Optional[Dict[str, str]]:
        return self._first_by_id.get(step_id)


def _response_has_terminal(lines: Sequence[str], step_id: str) -> Optional[str]:
    for line in lines:
        parsed = hlib._parse_response_line(line)
        if parsed is not None and parsed.get("id") == step_id:
            return parsed.get("verdict")
    return None


def _evidence_before_kill(result: "DriveResult", proc, instance_dir: str,
                          reason: str, runtime: "Runtime", logger: "HarnessLogger") -> None:
    """Call right before killing a game for outliving its budget: a frozen game's stacks
    are the only record of what it stood in."""
    result.hang_evidence = runtime.capture_hang(
        proc.pid, instance_dir, _CTX.umbrella_root or DEFAULT_UMBRELLA_ROOT,
        result.run_id or "run", reason, logger)


def _wait_for_killed_exit(proc, runtime: "Runtime", logger: "HarnessLogger",
                          tag: str, bound: float = KILL_EXIT_WAIT_SECONDS) -> bool:
    """Wait (bounded) for a killed process to be gone, through the runtime seam
    (poll_exit / now / sleep). True when it exited; on the bound, Warn and return
    False so the caller carries on exactly as before the wait existed."""
    start = runtime.now()
    while True:
        code = runtime.poll_exit(proc)
        if code is not None:
            logger.info(tag, "killed process exited after %.1fs exit=%s pid=%s"
                        % (runtime.now() - start, code, getattr(proc, "pid", "?")))
            return True
        if runtime.now() - start >= bound:
            logger.warn(tag, "killed process still alive after %.0fs pid=%s; continuing "
                             "(the next attempt's zombie preflight may refuse it)"
                        % (bound, getattr(proc, "pid", "?")))
            return False
        runtime.sleep(POLL_INTERVAL_SECONDS)


def _wait_for_prior_ksp_exit(runtime: "Runtime", instance_dir: str, pid,
                             logger: "HarnessLogger",
                             bound: Optional[float] = None):
    """Poll ``runtime.ksp_running`` until no KSP is live or ``bound`` seconds pass.
    Returns the pid still running (the caller refuses instance-busy) or None."""
    if bound is None:
        bound = PIPELINED_PRIOR_KSP_EXIT_WAIT_SECONDS
    start = runtime.now()
    logger.info("Preflight", "a KSP (pid=%s) is still running; waiting up to %.0fs for it "
                             "to exit before the zombie check refuses" % (pid, bound))
    while pid is not None and runtime.now() - start < bound:
        runtime.sleep(POLL_INTERVAL_SECONDS)
        pid = runtime.ksp_running(instance_dir)
    if pid is None:
        logger.info("Preflight", "prior KSP exited after %.1fs" % (runtime.now() - start))
    else:
        logger.warn("Preflight", "KSP pid=%s still running after %.0fs" % (pid, bound))
    return pid


def _reprobe_unreadable_blocker(runtime: "Runtime", instance_dir: str,
                                blocker: Optional["slotrun.KspBlocker"],
                                logger: "HarnessLogger",
                                bound: Optional[float] = None
                                ) -> Optional["slotrun.KspBlocker"]:
    """Probe again while the only thing blocking this copy is a KSP whose exe path
    cannot be read, up to ``bound`` seconds: it exits (clear), or its path reads and
    says whose it is. Still unreadable at the bound stays busy (fail closed). A KSP
    known to be this copy's returns at once."""
    if blocker is None or not blocker.path_unreadable:
        return blocker
    if bound is None:
        bound = UNREADABLE_KSP_REPROBE_SECONDS
    start = runtime.now()
    first = blocker.pid
    probes = 0
    logger.info("Preflight", "KSP pid=%s has an unreadable exe path (a sibling copy starting or "
                             "exiting?); probing again for up to %.0fs" % (first, bound))
    while blocker is not None and blocker.path_unreadable and runtime.now() - start < bound:
        runtime.sleep(POLL_INTERVAL_SECONDS)
        blocker = runtime.ksp_blocker(instance_dir)
        probes += 1
    logger.info("Preflight", "KSP pid=%s re-probed %d time(s) in %.1fs: %s" % (
        first, probes, runtime.now() - start,
        "no longer blocks this copy" if blocker is None
        else "path still unreadable" if blocker.path_unreadable
        else "pid=%s runs from this copy" % blocker.pid))
    return blocker


def _ksp_log_identity(path: str) -> Optional[Tuple[int, int]]:
    """``(size, mtime_ns)`` of KSP.log, or None when it does not exist / cannot be
    stat'ed. Taken once before launch (the stale-log baseline) and on every boot poll."""
    try:
        st = os.stat(path)
    except OSError:
        return None
    return (int(st.st_size), int(st.st_mtime_ns))


class BootWatch:
    """The boot-stall watchdog's I/O half (decisions: hlib.boot_watch_phase,
    hlib.decide_boot_stall, hlib.boot_log_scan_start, hlib.scan_boot_ready,
    hlib.scan_seam_receipt). Watches THIS launch's KSP.log from launch through the
    main menu until the seam has acknowledged the first command - hlib.BOOT_READY_MARKER
    AND hlib.SEAM_RECEIPT_MARKER seen, or any seam response line - and then latches
    off for the rest of the attempt. Between MAINMENU and the receipt only the
    no-growth rule applies (rule no-seam-receipt, todo VB-1-KSP-HANG-AT-MAIN-MENU).
    Growth is measured on file size; KSP.log is line-flushed."""

    TAIL_KEEP_BYTES = 4096

    def __init__(self, log_path: str, pre_identity: Optional[Tuple[int, int]],
                 launch_time: float, limits: "hlib.BootWatchdogLimits",
                 on_ready=None):
        self.log_path = log_path
        # Called once when the boot is ready (the window step of a non-normal
        # --window mode). A failure there is logged and never touches the run.
        self.on_ready = on_ready
        self.pre_identity = pre_identity
        self.launch_time = launch_time
        self.limits = limits
        self.offset: Optional[int] = None   # None while the file is still the stale log
        self.size = 0
        self.last_growth = launch_time
        self.carry = b""
        self.receipt_carry = b""
        self.tail = b""
        self.mainmenu = False
        self.receipt = False
        self.ready = False
        self.ready_via = ""
        self.next_poll = launch_time

    def mark_ready(self, via: str, now: float, logger: "HarnessLogger") -> None:
        if self.ready:
            return
        self.ready = True
        self.ready_via = via
        logger.info("Boot-Wait", "boot ready via=%s elapsed=%.1fs kspLogBytes=%d; "
                                 "boot-stall watchdog off for this attempt"
                    % (via, now - self.launch_time, self.size))
        if self.on_ready is not None:
            try:
                self.on_ready()
            except Exception as exc:  # noqa: BLE001 - window placement is report-only
                logger.warn("Window", "window step FAILED (%s: %s); the run goes on"
                            % (type(exc).__name__, exc))

    def _mark_mainmenu(self, now: float, logger: "HarnessLogger") -> None:
        self.mainmenu = True
        logger.info("Boot-Wait", "boot at main menu elapsed=%.1fs kspLogBytes=%d; "
                                 "watching until the seam's first receipt (rule %s)"
                    % (now - self.launch_time, self.size,
                       hlib.BOOT_STALL_RULE_NO_SEAM_RECEIPT))

    def _read_new(self, now: float) -> Tuple[bool, bool]:
        """Read this launch's new KSP.log bytes; returns (MAINMENU marker among them,
        seam receipt marker among them). A size change (either way) counts as growth."""
        ident = _ksp_log_identity(self.log_path)
        if self.offset is None:
            start = hlib.boot_log_scan_start(self.pre_identity, ident)
            if start is None:
                return False, False
            self.offset = start
            self.size = ident[0]
            self.last_growth = now
        elif ident is None:
            return False, False
        else:
            if ident[0] != self.size:
                self.last_growth = now
            if ident[0] < self.offset:
                self.offset = 0
                self.carry = b""
                self.receipt_carry = b""
            self.size = ident[0]
        if self.size <= self.offset:
            return False, False
        try:
            with open(self.log_path, "rb") as fh:
                fh.seek(self.offset)
                chunk = fh.read(self.size - self.offset)
        except OSError:
            return False, False
        self.offset += len(chunk)
        self.tail = (self.tail + chunk)[-self.TAIL_KEEP_BYTES:]
        found_menu, self.carry = hlib.scan_boot_ready(self.carry, chunk)
        found_receipt, self.receipt_carry = hlib.scan_seam_receipt(self.receipt_carry, chunk)
        return found_menu, found_receipt

    def poll(self, now: float, logger: "HarnessLogger") -> Optional["hlib.BootStallDecision"]:
        """A stalled decision, or None (ready, not yet due, or not stalled)."""
        if self.ready or now < self.next_poll:
            return None
        self.next_poll = now + BOOT_WATCH_POLL_SECONDS
        found_menu, found_receipt = self._read_new(now)
        if found_menu and not self.mainmenu:
            self._mark_mainmenu(now, logger)
        if found_receipt:
            self.receipt = True
        phase = hlib.boot_watch_phase(self.mainmenu, self.receipt, False)
        if phase == hlib.BOOT_WATCH_PHASE_OFF:
            self.mark_ready("seam-receipt", now, logger)
            return None
        decision = hlib.decide_boot_stall(now - self.launch_time, now - self.last_growth,
                                          False, self.limits,
                                          at_mainmenu=(phase == hlib.BOOT_WATCH_PHASE_MENU))
        return decision if decision.stalled else None

    def last_line(self) -> str:
        return hlib.last_complete_log_line(self.tail)


class DriveResult:
    def __init__(self):
        # The part parity harvest record (``_harvest_part_parity``), taken right
        # after the drive while the instance lock is still held; None for a lane
        # that drives no PartParitySweep step.
        self.part_parity_harvest: Optional[Dict] = None
        self.steps_with_ids: List[Dict] = []
        self.response_lines: List[str] = []
        self.killed = False
        self.kill_scope = ""
        self.boot_crashed = False
        # The boot-stall watchdog killed the tree before the boot was ready
        # (INVALID boot-hang, retryable). `boot_hang` is the record: rule,
        # stallSeconds, elapsedSeconds, kspLogBytes, lastLine.
        self.boot_hung = False
        self.boot_hang: Optional[Dict] = None
        self.batch_crashed = False
        self.pending_step_id: Optional[str] = None
        self.exit_code: Optional[int] = None
        self.killed_pids: List[int] = []
        # The folder with the stacks of a game that had gone silent when its budget ran
        # out (Runtime.capture_hang), or None. Never part of a verdict. run_id names it.
        self.hang_evidence: Optional[str] = None
        self.run_id: Optional[str] = None
        # The open handle of a relaunch step's `relaunchHoldFile` (hold_file), or None.
        self.held_file = None
        # M-B1: the one mission-kind step's outcome row (design "Mission result"
        # driver.steps row), or None for a seam-only driver.
        self.mission_step: Optional[Dict] = None
        # The mission's OWN wallSeconds, read out of the mission-result JSON the
        # mission step already parses (audit finding G6). None when the mission
        # never ran / wrote no readable result.
        self.mission_wall_seconds: Optional[float] = None
        # The tail steps NOT driven because the mission step came back UNMET (design
        # "The unmet-mission tail", reason mission-unmet) or because a seam step missed
        # its expect and already made the attempt a driver-stage INVALID (reason
        # step-unmet). Each row: id / cmd / role / reason. Empty on every other path,
        # so a normal result record is byte-identical to what it was before this seam
        # existed.
        self.skipped_tail_steps: List[Dict] = []
        # The step-unmet stop ({"id", "cmd", "verdict", "msg", "subkind"}), or None.
        self.stopped_at_step: Optional[Dict] = None
        # True IFF a mission came back UNMET while the spec's skipTailOnUnmetMission was
        # false, i.e. the full tail was driven BY POLICY. Without this the durable record
        # of such a run is indistinguishable from one where the policy never applied
        # (both have an empty skipped list), and the opt-out would live only in the
        # harness log.
        self.tail_skip_opted_out = False
        # R10: the reference that could NOT be resolved at its step / at the mission
        # spawn ({"id", "ref", "kind", "reason"}), or None. Set INSTEAD of `killed`:
        # the KSP tree is brought down through the same kill path, but the attempt is
        # recorded under the DRIVER stage, not as a watchdog KILLED -- a KILLED would
        # outrank the driver subkind in classify_verdict and mask the actual fault.
        # WHICH driver subkind is keyed on `kind` (run_verifiers' R10 block): a
        # no-such-field miss is the non-retryable driver-unresolved-handle, while a
        # no-payload miss defers to the earlier step's own (retryable) refusal.
        self.unresolved_handle: Optional[Dict[str, str]] = None
        # HARNESS-MIDMISSION-COMMIT-BYPASS: what the mission subprocess wrote into the
        # seam channel on its own account (route 1). REPORT-ONLY -- see hlib's section
        # comment. None on every seam-only driver and on any run whose channel could not
        # be read, so a normal result record is unchanged.
        self.mid_mission_seam_writes: Optional[hlib.MidMissionSeamWrites] = None
        # Set instead when the channel could not be read/parsed, so an unreadable channel
        # records a GAP rather than being indistinguishable from "the mission wrote nothing".
        self.mid_mission_seam_read_error: Optional[str] = None
        # Multiplayer T-03: the race shared-folder snapshot record, taken right after
        # the KSP exits (run_attempt); None for a spec without [fixture.race].
        self.race_snapshot: Optional[Dict] = None
        # Multiplayer T-06: one row per harness step run (run_harness_step), and the
        # first refused one. Empty / None for every spec without a harness step, so
        # their result record is unchanged.
        self.harness_steps: List[Dict] = []
        self.harness_step_failure: Optional[Dict] = None
        # Attended hold (run.py --hold): True once the drive reached the hold point
        # with KSP still running; the first setup step that did not come back as
        # expected ({"id", "cmd", "verdict", "reason"}), which starts the hold early.
        self.hold_reached = False
        self.hold_unmet_step: Optional[Dict] = None
        # Two-boot lanes (`relaunchAfter`): how many boots the drive ran, one row per
        # relaunch ({"afterStep", "mode", "boot", "exitCode", "exitWaitSeconds",
        # "setAside"}), and the LAST boot's process (None while the first boot is the only
        # one), which the caller reads instead of the process it launched.
        self.boots = 1
        self.relaunches: List[Dict] = []
        self.proc = None


def _read_mission_result(result_path: str) -> Optional[Dict]:
    """The mission-result JSON as a dict, or None when the file is absent /
    unparseable / carries the WRONG schema. The ``schema`` gate (design Backward
    Compatibility: "a schema bump makes the harness refuse an old artifact ...
    rather than mis-parse") makes run.py refuse a result whose top-level
    ``schema`` is not the one it understands, so a future/legacy mission-result
    shape is treated as unreadable rather than silently mis-read. The parse and
    the gate are ``missionverify.parse_mission_result_text`` (shared with the
    mission mutation checker); this shell owns the file read."""
    if not os.path.isfile(result_path):
        return None
    try:
        with open(result_path, "r", encoding="utf-8", errors="replace") as fh:
            text = fh.read()
    except OSError:
        return None
    return missionverify.parse_mission_result_text(text)


def _read_mission_verdict(result_path: str) -> Optional[str]:
    """The mission result's ``verdict`` string, or None when the result is
    absent / unreadable / carries no string verdict (design edge 12: a missing
    or unreadable result fails closed via hlib.classify_mission_step(None))."""
    return missionverify.mission_verdict_of(_read_mission_result(result_path))


def _read_mission_wall_seconds(result_path: str) -> Optional[float]:
    """The mission's OWN measured wall span, for the harness-vs-mission residue
    (audit finding G6).

    ``harness wallSeconds - missionWallSeconds`` is the whole non-flight cost of
    a run in one subtraction: KSP boot, LoadGame, the SetSetting steps, the
    verifier chain, FlushAndQuit, collect-logs. The audit MEASURED that residue
    at a stable 40-67 s across 16 archived runs (KSP boot ~35 s + verifier chain
    ~10 s), which is why the seven individual call sites are deliberately NOT
    instrumented: the subtraction already bounds them, and every extra timer is
    a permanent maintenance cost for a quantity that does not move. If the
    residue ever climbs past ~120 s, THAT is the signal to go instrument the
    call sites -- not before."""
    return missionverify.mission_wall_seconds_of(_read_mission_result(result_path))


def _forward_mission_stdout(stdout_path: str, logger: HarnessLogger) -> None:
    """Fold the mission subprocess's captured stdout ([Mission] lines) into the
    per-invocation harness log so a scheduled run is reconstructable from the log
    alone (design Diagnostic Logging)."""
    if not os.path.isfile(stdout_path):
        return
    try:
        with open(stdout_path, "r", encoding="utf-8", errors="replace") as fh:
            for line in fh:
                line = line.rstrip("\n")
                if line:
                    logger.verbose("Mission", "mission-stdout: %s" % line)
    except OSError:
        pass


def _log_handoff_return(logger: HarnessLogger, step_index: int,
                        verdict: Optional[str], met: bool, subkind: str) -> None:
    """HANDOFF-RETURN log line (design Diagnostic Logging)."""
    shown = verdict if verdict is not None else "<no-result>"
    if met:
        logger.info("Drive", "mission step=%d verdict=%s -> met" % (step_index, shown))
    else:
        logger.warn("Drive", "mission step failed: %s -> INVALID subkind=%s (retry per policy)"
                    % (shown, subkind))


def _preceding_loadgame_ok(steps: Sequence[Dict], mission_index: int,
                           responses_path: str) -> bool:
    """design "The handoff" step 1: True IFF the nearest preceding ``LoadGame`` step
    returned ``OK`` (evidence of a settled FLIGHT). A boot that did not settle must
    not hand off to the mission (a failed LoadGame would otherwise burn the whole
    600-780s mission budget flying against a game that never reached FLIGHT). If
    there is no preceding LoadGame at all the handoff is invalid (validate_spec
    requires one), so this returns False."""
    load_index = None
    for j in range(mission_index - 1, -1, -1):
        if (steps[j] or {}).get("cmd") == "LoadGame":
            load_index = j
            break
    if load_index is None:
        return False
    load_id = hlib.step_id_for_index(load_index)
    return _response_has_terminal(_read_response_lines(responses_path), load_id) == "OK"


def _drive_mission_step(result: DriveResult, step: Dict, step_id: str, step_index: int,
                        proc, runtime: Runtime, logger: HarnessLogger,
                        run_budget: float, run_start: float,
                        mission_ctx: Optional[MissionContext], run_id: Optional[str],
                        preceding_load_ok: bool = True,
                        capture_store: Optional[Dict[str, Dict[str, str]]] = None) -> bool:
    """Drive the one mission-kind step (design "The handoff" steps 2-4). Records the
    mission step row on ``result.mission_step`` and returns True IFF the RUN budget
    expired mid-mission (mission killed FIRST, then the KSP tree -> KILLED). A
    mission-STEP-budget expiry kills only the mission subprocess -> INVALID
    (autopilot-flake) and returns False so run.py drives the seam teardown."""
    expect = step.get("expect", hlib.MISSION_STEP_EXPECT)

    # Defensive: a mission step under a non-autopilot driver is a spec bug that
    # validation should have caught; fail closed rather than spawn nothing silently.
    if mission_ctx is None or not run_id:
        logger.warn("Drive", "mission step id=%s has no mission context -> INVALID tooling-mission" % step_id)
        result.mission_step = {"id": step_id, "phase": "mission", "expect": expect,
                               "missionVerdict": None, "met": False, "subkind": "tooling-mission"}
        _log_handoff_return(logger, step_index, None, False, "tooling-mission")
        return False

    # (1) design "The handoff" step 1: only hand off to the mission if the preceding
    # LoadGame returned OK (a settled FLIGHT). A failed boot must NOT burn the
    # mission budget flying against a game that never reached FLIGHT -- skip the
    # spawn and record the mission step unmet. (Classification is driven by the
    # pre-step LoadGame failure, so this is INVALID(load-failed) either way; the
    # value here is spending ZERO mission budget on a dead boot.) The unmet-step stop
    # in drive_seam normally skips the mission step before this point; this stays as
    # the backstop for a LoadGame whose spec expects a non-OK verdict.
    if not preceding_load_ok:
        logger.warn("Drive", "mission step id=%s: preceding LoadGame not OK -> skipping mission spawn (INVALID load-failed)"
                    % step_id)
        result.mission_step = {"id": step_id, "phase": "mission", "expect": expect,
                               "missionVerdict": None, "met": False, "subkind": "load-failed",
                               "reason": "preceding LoadGame not OK"}
        _log_handoff_return(logger, step_index, None, False, "load-failed")
        return False

    # (2) In-flight venv BACKSTOP: re-read the stamp (the load-bearing gate already
    # ran at pre-launch ADMIT). This only catches a venv mutated AFTER admission; a
    # trip fails the mission step tooling-venv with NO subprocess spawned.
    stamp = runtime.read_venv_stamp(mission_ctx.stamp_path)
    venv_ok, venv_subkind = hlib.venv_admission(stamp, mission_ctx.requirements)
    if not venv_ok:
        logger.warn("Mission", "mission venv backstop tripped (post-ADMIT mutation, %s) -> INVALID tooling-venv; no subprocess spawned"
                    % ("stamp missing" if not stamp else "pin drift"))
        result.mission_step = {"id": step_id, "phase": "mission", "expect": expect,
                               "missionVerdict": None, "met": False, "subkind": venv_subkind}
        _log_handoff_return(logger, step_index, None, False, venv_subkind)
        return False

    mission_budget = float(step.get("budget") or run_budget)
    result_path = os.path.join(RESULTS_DIR, "%s_mission.json" % run_id)
    stdout_path = os.path.join(RESULTS_DIR, "%s_mission.stdout.log" % run_id)
    os.makedirs(RESULTS_DIR, exist_ok=True)

    # (3) DELETE any stale result at the target path before spawning (delete-before-
    # spawn + the per-attempt runId close any stale-result read).
    for p in (result_path, stdout_path):
        try:
            if os.path.isfile(p):
                os.remove(p)
        except OSError:
            pass

    # R10 harness -> mission bridge: resolve ${step.field} in the mission params
    # IMMEDIATELY before the spawn, so a param can carry a live id a pre-mission seam
    # step listed. Same two tiers as a step arg -- a spec-authorable fault was already
    # refused by validate_spec, so anything left here is the runtime miss.
    mission_params, param_subs, param_unresolved = hlib.substitute_mission_params(
        mission_ctx.mission_params, capture_store)
    for sub in param_subs:
        logger.info("Mission", "substituted id=%s arg=%s ref=%s value=%s"
                    % (step_id, sub["arg"], sub["ref"], sub["value"]))
    if param_unresolved:
        miss = param_unresolved[0]
        result.unresolved_handle = {"id": step_id, "ref": miss["ref"],
                                    "kind": miss["kind"], "reason": miss["reason"]}
        # Same ownership rule as the step-arg path (run_verifiers' R10 block): the
        # consumer owns the subkind only when NOTHING earlier failed. A no-payload
        # miss means the producer refused / never answered, and on every reachable
        # no-payload shape that producer is a PRE-mission step, so `pre_met` is False
        # and run_verifiers names its refusal through _stage_subkind_for BEFORE it
        # ever reads this row's subkind. `driver-stage` is the retryable generic that
        # keeps the row honest in the event it is read anyway.
        row_subkind = (hlib.DRIVER_UNRESOLVED_HANDLE_SUBKIND
                       if miss["kind"] == hlib.UNRESOLVED_HANDLE_NO_SUCH_FIELD
                       else "driver-stage")
        result.mission_step = {"id": step_id, "phase": "mission", "expect": expect,
                               "missionVerdict": None, "met": False,
                               "subkind": row_subkind,
                               "unresolvedHandle": dict(miss)}
        logger.warn("Mission",
                    "unresolved handle in missionParams.%s ref=%s kind=%s: %s; NO "
                    "subprocess spawned -> INVALID (driver stage subkind %s)"
                    % (miss["arg"], miss["ref"], miss["kind"], miss["reason"],
                       row_subkind))
        result.killed_pids = runtime.kill_tree(proc)
        logger.info("Mission", "kill complete pids=%s" % result.killed_pids)
        return True
    params_json = json.dumps(mission_params, sort_keys=True)
    args = ["--params", params_json,
            "--rpc-host", DEFAULT_RPC_HOST,
            "--rpc-port", str(mission_ctx.rpc_port),
            "--stream-port", str(mission_ctx.stream_port),
            "--result", result_path,
            "--budget", str(int(mission_budget))]
    # Mid-mission command-seam bridge (route 1, section 3.2 of the B-DOCK design):
    # hand the mission the two channel file paths (at the instance root =
    # mission_ctx.cwd) + a RESERVED command-id. The reserved id is the mission
    # step's OWN step_id -- the mission step consumes an index but writes NOTHING
    # to the channel, so its id is free and collision-safe against the surrounding
    # driver.steps ids (which use their own indices), and monotonic (the
    # mid-mission commit fires chronologically between the pre- and post-mission
    # seam steps). Missions that never emit ACTION_PARSEK_COMMIT_TREE (B1/B2/B4/
    # B5/B7/forge) ignore these entirely.
    args += ["--seam-commands", os.path.join(mission_ctx.cwd, "parsek-test-commands.txt"),
             "--seam-responses", os.path.join(mission_ctx.cwd, "parsek-test-responses.txt"),
             "--seam-commit-id", step_id]
    logger.info("Mission", "mission spawn name=%s venv-python=%s rpc=%s:%d stream=%d budget=%ds result=%s"
                % (mission_ctx.mission_name, mission_ctx.venv_python, DEFAULT_RPC_HOST,
                   mission_ctx.rpc_port, mission_ctx.stream_port, int(mission_budget),
                   result_path))
    mproc = runtime.spawn_mission(mission_ctx.venv_python, mission_ctx.mission_py,
                                  args, mission_ctx.cwd, stdout_path)

    # (4) Bounded, NON-blocking poll: (a) subprocess exit, (b) mission-step budget,
    # (c) run budget. Two distinct kills; the mission never blocks unbounded.
    mission_start = runtime.now()
    polls = 0
    verdict: Optional[str] = None
    expiry_reason: Optional[str] = None
    while True:
        polls += 1
        exit_code = runtime.poll_exit(mproc)
        if exit_code is not None:
            verdict = _read_mission_verdict(result_path)
            met, subkind = hlib.classify_mission_step(verdict)
            logger.info("Mission", "mission subprocess exit=%s verdict=%s met=%s"
                        % (exit_code, verdict if verdict is not None else "<no-result>", met))
            break
        now = runtime.now()
        if now - run_start > run_budget:
            logger.warn("Budget", "budget exceeded scope=run during mission elapsed=%.0f; killing mission then KSP tree root pid=%d"
                        % (now - run_start, proc.pid))
            runtime.kill_tree(mproc)
            result.killed = True
            result.kill_scope = "run"
            _evidence_before_kill(result, proc, mission_ctx.cwd,
                                  "run budget during the mission", runtime, logger)
            result.killed_pids = runtime.kill_tree(proc)
            logger.info("Budget", "kill complete pids=%s" % result.killed_pids)
            _forward_mission_stdout(stdout_path, logger)
            # Read the channel BEFORE the early return -- this path used to skip the
            # instrument entirely, losing its highest-value case (a world-mutating write
            # with no verdict yet), and the mission's own stdout is block-buffered and
            # routinely lost when the process is killed.
            #
            # DO NOT hardcode mission_met=False here, however obvious "a killed mission has
            # no verdict" sounds. `poll_exit` is checked BEFORE the budget, so the live
            # window is "result already written, process not yet reaped" - the ordinary
            # shape for a long mission near its wall. The mission-budget branch immediately
            # below exists for exactly that reason and does this same final read.
            # Hardcoding False made the record claim `exposedAfterUnmetMission` and the log
            # say "returned UNMET" over a mission that had already written MISSION-OK - and
            # this path never sets result.mission_step, so nothing else in the record
            # contradicts it.
            killed_verdict = _read_mission_verdict(result_path)
            killed_met, _ = hlib.classify_mission_step(killed_verdict)
            _record_mid_mission_seam_writes(result, mission_ctx, step_id, killed_met, logger)
            return True
        if now - mission_start > mission_budget:
            logger.warn("Budget", "mission budget exceeded (%ds) elapsed=%.0f; killing mission subprocess"
                        % (int(mission_budget), now - mission_start))
            runtime.kill_tree(mproc)
            # NIT 7: the mission may have finished WRITING a real result inside the
            # last poll interval (before we killed it). Attempt ONE final read; a
            # valid verdict there is authoritative (e.g. a MISSION-OK the mission
            # just wrote), used instead of fabricating a FLAKE the mission never
            # reported. Only when no valid result exists do we fabricate the
            # autopilot-flake row, tagged so it never reads as the mission itself
            # reporting FLAKE.
            final_verdict = _read_mission_verdict(result_path)
            if final_verdict is not None:
                verdict = final_verdict
                met, subkind = hlib.classify_mission_step(verdict)
                logger.info("Mission", "mission budget expired but a valid result was already written verdict=%s met=%s; using it"
                            % (verdict, met))
            else:
                verdict = hlib.MISSION_VERDICT_FLAKE
                met, subkind = False, "autopilot-flake"
                expiry_reason = "mission-budget-expired (no result)"
                logger.warn("Mission", "mission budget expired with no result -> INVALID autopilot-flake (%s)"
                            % expiry_reason)
            break
        if polls % 40 == 0:
            logger.verbose("Mission", "mission poll elapsed=%.0f/%.0f" % (now - mission_start, mission_budget))
        runtime.sleep(POLL_INTERVAL_SECONDS)

    _forward_mission_stdout(stdout_path, logger)
    result.mission_step = {"id": step_id, "phase": "mission", "expect": expect,
                           "missionVerdict": verdict, "met": met, "subkind": subkind or ""}
    if expiry_reason:
        result.mission_step["reason"] = expiry_reason
    # R10: emitted only when the mission params actually carried a reference, so a
    # pre-R10 autopilot run's mission row is byte-identical.
    if param_subs:
        result.mission_step["paramSubstitutions"] = list(param_subs)
    # G6: carry the mission's own wall span up to the harness result so the
    # harness-vs-mission residue is a subtraction, not an investigation.
    result.mission_wall_seconds = _read_mission_wall_seconds(result_path)
    if result.mission_wall_seconds is not None:
        logger.info("Mission", "mission wall=%.0fs (harness residue = run "
                               "wallSeconds - this: KSP boot + verifier chain)"
                    % result.mission_wall_seconds)
    _record_mid_mission_seam_writes(result, mission_ctx, step_id, met, logger)
    _log_handoff_return(logger, step_index, verdict, met, subkind or "")
    return False


def _record_mid_mission_seam_writes(result: "DriveResult", mission_ctx, reserved_id: str,
                                    mission_met: bool, logger: HarnessLogger) -> None:
    """HARNESS-MIDMISSION-COMMIT-BYPASS (report-only): read the route-1 writes.

    The mission subprocess writes into the SAME channel run.py drives, under the
    reserved id handed to it at spawn -- so the channel file IS driver-side evidence
    and no mission-side change is needed to read it.

    Failure-isolated: an unreadable channel must never move a verdict. But it must
    not be SILENT either. This instrument exists precisely because a mid-mission
    write was invisible, and a bare `except OSError: pass` reproduced that
    invisibility -- an unreadable channel used to leave a record byte-identical to
    "the mission wrote nothing", intermittently and without a trace. So the failure
    is warned AND recorded, and `Exception` is caught rather than `OSError` alone
    (the read and the parse both live under it now; an instrument may not cost an
    attempt its result).

    Called from the normal exit path AND from the run-budget kill path: a mission
    killed mid-flight is BY CONSTRUCTION a mission with no verdict at all, which is
    the very shape this measures, and the early `return True` used to skip it.
    """
    try:
        with open(os.path.join(mission_ctx.cwd, "parsek-test-commands.txt"),
                  "r", encoding="utf-8", errors="replace") as fh:
            channel_text = fh.read()
        writes = hlib.parse_mid_mission_seam_writes(channel_text, reserved_id, mission_met)
    except Exception as exc:                                   # noqa: BLE001 - instrument
        result.mid_mission_seam_read_error = "%s: %s" % (type(exc).__name__, exc)
        logger.warn("Mission", "mid-mission seam writes UNREADABLE (%s); this run's "
                               "midMissionSeamWrites is a GAP, not a zero"
                    % result.mid_mission_seam_read_error)
        return
    result.mid_mission_seam_writes = writes
    if writes.exposed:
        logger.warn("Mission", "mid-mission seam writes: %s" % writes.summary)
    elif writes.total:
        logger.info("Mission", "mid-mission seam writes: %s" % writes.summary)


def _maybe_stop_after_unmet_step(result: "DriveResult", step_id: str, verb: str,
                                 verdict: str, terminal: Optional[Dict],
                                 logger: HarnessLogger) -> None:
    """Set ``result.stopped_at_step`` when the step just answered (unmet) already made
    the attempt a terminal driver-stage INVALID (todo
    SEAM-DRIVER-KEEPS-DRIVING-AFTER-A-REFUSED-STEP). The decision is
    ``missionverify.drive_stop_subkind`` over the driven prefix, the same
    composition run_verifiers classifies with, so the stop and the verdict agree."""
    ev = hlib.evaluate_response_stream(result.response_lines, result.steps_with_ids)
    subkind = missionverify.drive_stop_subkind(ev, result.mission_step)
    if not subkind:
        logger.info("Drive", "step UNMET id=%s cmd=%s verdict=%s does not fail the driver "
                             "stage on its own (post-mission, non-gating); driving on"
                    % (step_id, verb, verdict))
        return
    result.stopped_at_step = {"id": step_id, "cmd": verb, "verdict": verdict,
                              "msg": (terminal or {}).get("msg", "") or "",
                              "subkind": subkind}


def plant_old_file(save_dir: str, rel_path: str,
                   logger: "HarnessLogger") -> bool:
    """Write the `relaunchOldFile` of a relaunch step into the run save with an old last
    write time (hlib.RELAUNCH_OLD_FILE_AGE_SECONDS ago). False, and nothing written, when the
    save folder is missing or the file already exists."""
    path = os.path.join(save_dir, *rel_path.split("/"))
    if not os.path.isdir(save_dir) or os.path.exists(path):
        logger.warn("Relaunch", "old file NOT planted path=%s (%s)"
                    % (path, "it exists" if os.path.exists(path) else "no save folder"))
        return False
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        fh.write(hlib.RELAUNCH_OLD_FILE_TEXT)
    stamp = time.time() - hlib.RELAUNCH_OLD_FILE_AGE_SECONDS
    os.utime(path, (stamp, stamp))
    logger.info("Relaunch", "planted an old file between the boots path=%s ageDays=%.0f"
                % (path, hlib.RELAUNCH_OLD_FILE_AGE_SECONDS / 86400.0))
    return True


def raise_clock(save_dir: str, seconds: float, logger: "HarnessLogger") -> bool:
    """The `relaunchAddSeconds` of a relaunch step (hlib.RELAUNCH_ADD_SECONDS_KEY): only the
    clock of persistent.sfs moves, every other byte stays. False when it has none."""
    path = os.path.join(save_dir, "persistent.sfs")
    try:
        with open(path, "r", encoding="utf-8", newline="") as fh:
            raised = hlib.raise_save_clock(fh.read(), seconds)
        if raised is not None:
            with open(path, "w", encoding="utf-8", newline="") as fh:
                fh.write(raised[0])
    except OSError as ex:
        logger.warn("Relaunch", "clock NOT raised path=%s (%s)" % (path, ex))
        return False
    if raised is None:
        logger.warn("Relaunch", "clock NOT raised path=%s (no FLIGHTSTATE UT)" % path)
        return False
    logger.info("Relaunch", "raised the save's clock between the boots path=%s ut=%r -> %r"
                % (path, raised[1], raised[2]))
    return True


def _open_exclusive(path: str):
    """Open ``path`` so no other program can open, replace or delete it, and return an object
    with ``close()``. Windows: CreateFileW with share mode 0. Elsewhere there is no such
    lock: a plain handle, enough for the fake game."""
    if os.name != "nt":
        return open(path, "rb")
    import ctypes
    from ctypes import wintypes
    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel32.CreateFileW.restype = wintypes.HANDLE
    kernel32.CreateFileW.argtypes = [wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD,
                                     ctypes.c_void_p, wintypes.DWORD, wintypes.DWORD,
                                     wintypes.HANDLE]
    kernel32.CloseHandle.argtypes = [wintypes.HANDLE]
    # GENERIC_READ, share nothing, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL.
    handle = kernel32.CreateFileW(path, 0x80000000, 0, None, 3, 0x80, None)
    if handle is None or handle == wintypes.HANDLE(-1).value:
        raise ctypes.WinError(ctypes.get_last_error())

    class _Handle:
        closed = False

        def close(self):
            if not self.closed:
                self.closed = True
                kernel32.CloseHandle(handle)

        __del__ = close
    return _Handle()


def hold_file(result: "DriveResult", save_dir: str, rel_path: str,
              logger: "HarnessLogger", tag: str = "Relaunch",
              when: str = "between the boots") -> bool:
    """Take the `relaunchHoldFile` of a relaunch step (hlib.RELAUNCH_HOLD_FILE_KEY) or the
    `holdFile` of a step (hlib.HOLD_FILE_KEY). The drive lets it go once the next step it
    drives answered, and on every way out of the drive."""
    path = os.path.join(save_dir, *rel_path.split("/"))
    try:
        result.held_file = _open_exclusive(path)
    except OSError as ex:
        logger.warn(tag, "file NOT held path=%s (%s)" % (path, ex))
        return False
    logger.info(tag, "holding a file %s path=%s" % (when, path))
    return True


def release_held_file(result: "DriveResult", logger: "HarnessLogger", why: str) -> None:
    if result.held_file is None:
        return
    result.held_file.close()
    result.held_file = None
    logger.info("Relaunch", "released the held file (%s)" % why)


def _relaunch_between_boots(result: "DriveResult", step: Dict, step_id: str, verb: str,
                            proc, instance_dir: str, runtime: "Runtime",
                            logger: "HarnessLogger", run_start: float, run_budget: float,
                            hold: bool, relaunch_fn, save_dir: str):
    """End the boot a met `relaunchAfter` step closed, then start the next one on the SAME
    install. Mode "exit": wait (bounded by hlib.RELAUNCH_EXIT_WAIT_SECONDS and the run
    budget) for the game's own exit; past the bound the tree is killed (KILLED, scope
    relaunch-exit: the quit never came). Mode "kill": kill the tree now (a crash) and wait
    for it to go. Then move the boot's KSP.log / Player.log aside and launch again through
    ``relaunch_fn`` (the attempt's own launch path: same env, args, spacing and window
    handling; no staging, so the save, the channel files and PluginData stay as the boot
    left them, and the slot lock / lease the attempt holds covers every boot). Returns the
    new (proc, boot_watch), or None when the drive must stop."""
    mode = hlib.step_relaunch_mode(step)
    boot = result.boots
    wait_start = runtime.now()
    if mode == hlib.RELAUNCH_KILL:
        logger.info("Relaunch", "step id=%s cmd=%s answered; killing KSP (pid=%s) as a crash, "
                                "then boot %d on the same install"
                    % (step_id, verb, getattr(proc, "pid", "?"), boot + 1))
        killed = runtime.kill_tree(proc)
        logger.info("Relaunch", "kill complete pids=%s" % killed)
        if not _wait_for_killed_exit(proc, runtime, logger, "Relaunch"):
            # A tree that outlives the kill would race the next boot for the install.
            result.killed = True
            result.kill_scope = hlib.RELAUNCH_KILL_SCOPE
            result.killed_pids = killed
            return None
        exit_code = runtime.poll_exit(proc)
    else:
        logger.info("Relaunch", "step id=%s cmd=%s answered; waiting up to %.0fs for KSP "
                                "(pid=%s) to exit, then boot %d on the same install"
                    % (step_id, verb, hlib.RELAUNCH_EXIT_WAIT_SECONDS,
                       getattr(proc, "pid", "?"), boot + 1))
        while True:
            exit_code = runtime.poll_exit(proc)
            if exit_code is not None:
                break
            now = runtime.now()
            over_run = (not hold) and now - run_start > run_budget
            if over_run or now - wait_start > hlib.RELAUNCH_EXIT_WAIT_SECONDS:
                scope = "run" if over_run else hlib.RELAUNCH_KILL_SCOPE
                logger.warn("Budget", "budget exceeded scope=%s elapsed=%.0f: KSP did not exit "
                                      "after step id=%s cmd=%s answered; killing process tree "
                                      "root pid=%s" % (scope, now - wait_start, step_id, verb,
                                                       getattr(proc, "pid", "?")))
                result.killed = True
                result.kill_scope = scope
                _evidence_before_kill(result, proc, instance_dir, scope, runtime, logger)
                result.killed_pids = runtime.kill_tree(proc)
                logger.info("Budget", "kill complete pids=%s" % result.killed_pids)
                _wait_for_killed_exit(proc, runtime, logger, "Budget")
                return None
            runtime.sleep(POLL_INTERVAL_SECONDS)
    waited = runtime.now() - wait_start
    result.exit_code = exit_code
    if relaunch_fn is None:
        logger.warn("Relaunch", "boot %d ended (exit=%s) but this drive has no relaunch path; "
                                "stopping the drive" % (boot, exit_code))
        return None
    moved = set_aside_boot_logs(instance_dir, boot, logger)
    old_file = step.get(hlib.RELAUNCH_OLD_FILE_KEY)
    if old_file:
        plant_old_file(save_dir, old_file, logger)
    add_seconds = step.get(hlib.RELAUNCH_ADD_SECONDS_KEY)
    if add_seconds:
        raise_clock(save_dir, add_seconds, logger)
    held_file = step.get(hlib.RELAUNCH_HOLD_FILE_KEY)
    if held_file:
        hold_file(result, save_dir, held_file, logger)
    new_proc, new_watch = relaunch_fn()
    result.boots = boot + 1
    result.proc = new_proc
    result.relaunches.append({"afterStep": step_id, "mode": mode, "boot": boot + 1,
                              "exitCode": exit_code, "exitWaitSeconds": round(waited, 1),
                              "setAside": list(moved)})
    logger.info("Relaunch", "boot %d ended (mode=%s exit=%s) after %.1fs; logs set aside [%s]; "
                            "boot %d launched pid=%s (no re-staging)"
                % (boot, mode, exit_code, waited, ", ".join(moved) or "-", boot + 1,
                   getattr(new_proc, "pid", "?")))
    return new_proc, new_watch


def drive_seam(spec: Dict, instance_dir: str, run_save_name: str, proc,
               runtime: Runtime, logger: HarnessLogger, run_budget: float,
               mission_ctx: Optional[MissionContext] = None,
               run_id: Optional[str] = None,
               boot_watch: Optional[BootWatch] = None,
               hold_plan: Optional["watchlane.HoldPlan"] = None,
               relaunch_fn=None, stay_after_flush: bool = False) -> DriveResult:
    """Drive the spec's steps. With ``hold_plan`` (run.py --hold) the drive stops
    BEFORE the hold point with KSP left running, the run budget is not enforced,
    and a setup step that misses its expect or outwaits its step wait starts the
    hold early instead of killing the game (design "Attended hold mode").

    A met step declaring ``relaunchAfter`` (a two-boot lane) ends the boot: the drive
    waits for KSP to exit (or kills it), sets the boot's logs aside and calls
    ``relaunch_fn`` for the next boot's process and boot watch, then drives the next
    step against it (``_relaunch_between_boots``).

    ``stay_after_flush`` (run.py --shared-boot, a lane another one follows in this KSP):
    the closing FlushAndQuit saves and stays, and the drive returns with KSP running."""
    result = DriveResult()
    result.run_id = run_id
    steps = (spec.get("driver", {}) or {}).get("steps", []) or []
    commands_path = os.path.join(instance_dir, "parsek-test-commands.txt")
    responses_path = os.path.join(instance_dir, "parsek-test-responses.txt")
    run_start = runtime.now()
    any_response_seen = False
    skip_tail = hlib.spec_skips_tail_on_unmet_mission(spec)
    # R10 capture store, keyed by BOTH the step's harness id and (when declared) its
    # label. Per ATTEMPT by construction -- it is a local of this function and a retry
    # calls it again -- which is the design's rule: a retry's captures are its own.
    capture_store: Dict[str, Dict[str, str]] = {}
    tail_plan: Optional[hlib.UnmetTailPlan] = None
    tail_reason = hlib.TAIL_SKIP_REASON_MISSION_UNMET
    response_tail = ResponseTail(responses_path)
    # ${raceShared}: the lane's staged race folder, absolute (multiplayer T-03).
    _race_root = (race_shared_root(spec, instance_dir)
                  if hlib.spec_race_fixture(spec) is not None else None)
    race_shared_value = os.path.abspath(_race_root) if _race_root else None
    # Per boot: the response lines already written when the boot started (its own answers
    # are the ones past this floor) and the first step it drives (a boot that dies before
    # its first answer is a boot crash, not a batch crash). 0 / 0 for the first boot.
    boot_response_floor = 0
    boot_first_index = 0

    for i, step in enumerate(steps):
        step_id = hlib.step_id_for_index(i)
        if hold_plan is not None and i >= hold_plan.hold_index:
            result.hold_reached = True
            result.response_lines = _read_response_lines(responses_path)
            logger.info("Hold", "hold point reached at step=%d (%s); %d step(s) not driven"
                        % (i, hold_plan.source, len(hold_plan.skipped)))
            return result
        # Checked BEFORE the mission handoff: a refused pre-mission step skips the
        # mission step itself (plan_unmet_step_tail), so no mission budget is spent.
        if tail_plan is not None and i in tail_plan.skipped_indices:
            role = hlib.seam_verb_tail_role(step.get("cmd", ""))
            row = {"id": step_id, "cmd": step.get("cmd", ""), "role": role,
                   "reason": tail_reason}
            if hlib.is_harness_step(step):
                row["role"] = hlib.TAIL_ROLE_WORLD_MUTATING
                row["harness"] = hlib.harness_step_kind(step)
            elif step.get("phase") == "mission":
                row["role"] = hlib.TAIL_ROLE_WORLD_MUTATING
                row["phase"] = "mission"
            result.skipped_tail_steps.append(row)
            # Bounded (a driver has well under 40 steps), so log per skipped step: the
            # KSP.log / harness log is the only place the omission is auditable.
            logger.info("Drive", "drive step=%d id=%s cmd=%s SKIPPED role=%s reason=%s "
                                 "(no channel line written)"
                        % (i, step_id, row["cmd"] or (hlib.harness_step_display(step)
                                                      if "harness" in row else "mission"),
                           row["role"], tail_reason))
            continue
        # Multiplayer T-06: a harness step runs here, after the previous seam step's
        # terminal reply and before the next line is written; nothing reaches the
        # channel. It runs only while every step driven before it is met
        # (hlib.harness_step_skip_reason): after an unmet step that did not stop the
        # drive (a post-mission ERROR on a MISSION-OK run) it is skipped and the drive
        # goes on, so that step keeps its own verdict. A refused step is the
        # harness's fault: drive the cleanup tail only and classify
        # INVALID(harness-step) in run_verifiers.
        if hlib.is_harness_step(step):
            skip_reason = hlib.harness_step_skip_reason(
                hlib.evaluate_response_stream(result.response_lines,
                                              result.steps_with_ids),
                result.mission_step)
            if skip_reason is not None:
                row = harness_step_row(step, step_id)
                row.update({"skipped": True, "reason": skip_reason})
                result.harness_steps.append(row)
                logger.info("Drive", "harness step=%d id=%s %s %s SKIPPED (%s); the "
                                     "earlier step owns the verdict; driving on"
                            % (i, step_id, hlib.harness_step_kind(step),
                               hlib.format_harness_step_args(step), skip_reason))
                if hlib.harness_step_kind(step) == hlib.BARRIER_STEP:
                    mark_pair_ended(spec, logger, "barrier %s skipped"
                                    % hlib.barrier_name(step))
                continue
            if hlib.harness_step_kind(step) == hlib.RACE_FOLDER_STEP:
                # A token that stays unresolved is refused with the step's args.
                filled, substitutions, _ = hlib.substitute_step_args(step.get("args"), capture_store)
                step = dict(step, args=filled)
                for sub in substitutions:
                    logger.info("Drive", "substituted id=%s arg=%s ref=%s value=%s"
                                % (step_id, sub["arg"], sub["ref"], sub["value"]))
            row = run_harness_step(step, i, step_id, instance_dir, logger, spec=spec)
            result.harness_steps.append(row)
            if not row["met"] and result.harness_step_failure is None:
                stop_subkind = row.get("subkind") or hlib.HARNESS_STEP_INVALID_SUBKIND
                result.harness_step_failure = dict(row)
                result.stopped_at_step = {"id": step_id, "cmd": "",
                                          "harness": row["harness"],
                                          "verdict": hlib.VERDICT_INVALID,
                                          "msg": row["reason"],
                                          "subkind": stop_subkind}
                tail_plan = hlib.plan_unmet_step_tail(steps, i)
                tail_reason = hlib.TAIL_SKIP_REASON_STEP_UNMET
                logger.warn("Drive", "harness step REFUSED id=%s -> driver-INVALID(%s); "
                                     "stopping the drive: %s"
                            % (step_id, stop_subkind, tail_plan.summary))
                mark_pair_ended(spec, logger, "harness step %s refused" % step_id)
            continue
        # M-B1 handoff (design "The handoff"): a phase=mission step is NOT written to
        # the channel; run.py spawns the mission subprocess and bounded-waits it, then
        # drives the remaining seam steps. On a MET mission the whole tail runs; on an
        # UNMET one only the CLEANUP tail runs (design "The unmet-mission tail").
        if step.get("phase") == "mission":
            load_ok = _preceding_loadgame_ok(steps, i, responses_path)
            killed = _drive_mission_step(result, step, step_id, i, proc, runtime,
                                         logger, run_budget, run_start, mission_ctx, run_id,
                                         preceding_load_ok=load_ok,
                                         capture_store=capture_store)
            if killed:
                return result
            if result.mission_step is not None and not result.mission_step.get("met"):
                tail_plan = hlib.plan_unmet_mission_tail(steps, i, skip_tail=skip_tail)
                result.tail_skip_opted_out = not tail_plan.skip_enabled
                log = logger.info if not tail_plan.skipped_indices else logger.warn
                log("Drive", "mission UNMET verdict=%s subkind=%s: %s"
                    % (result.mission_step.get("missionVerdict") or "<no-result>",
                       result.mission_step.get("subkind") or "-", tail_plan.summary))
            continue
        verb = step.get("cmd", "")
        args = dict(step.get("args", {}) or {})
        # Substitute ${runSave} before the line hits the channel (design [driver]),
        # and ${raceShared} with the lane's staged race folder (validate_spec admits
        # it only in a spec that declares [fixture.race]).
        for k, v in list(args.items()):
            if v == hlib.RUN_SAVE_TOKEN:
                args[k] = run_save_name
            elif v == hlib.RACE_SHARED_TOKEN and race_shared_value is not None:
                args[k] = race_shared_value
        if stay_after_flush and verb == "FlushAndQuit":
            args[sharedboot.STAY_ARG] = sharedboot.STAY_FLUSH
        record_step = {"id": step_id, "cmd": verb, "expect": step.get("expect", "OK")}
        for key in (hlib.OK_WHEN_WATCHED_KEY, hlib.OK_WHEN_OFF_KEY):
            if key in step:
                record_step[key] = step[key]
        result.steps_with_ids.append(record_step)

        # R10 substitution, AFTER ${runSave} (which keeps its own meaning and is the
        # only dot-less form, so the two can never contend for the same token). A
        # substituted value is re-encoded by format_command_line below, so a captured
        # id round-trips byte-exact and a value with spaces stays one wire token.
        # A `holdFile` path rides the same substitution, under its own key, off the wire.
        if hlib.HOLD_FILE_KEY in step:
            args[hlib.HOLD_FILE_KEY] = step[hlib.HOLD_FILE_KEY]
        args, substitutions, unresolved = hlib.substitute_step_args(args, capture_store)
        held_rel = args.pop(hlib.HOLD_FILE_KEY, None)
        for sub in substitutions:
            logger.info("Drive", "substituted id=%s arg=%s ref=%s value=%s"
                        % (step_id, sub["arg"], sub["ref"], sub["value"]))
        if substitutions:
            record_step["substitutions"] = list(substitutions)
        if unresolved:
            # NEVER a literal ${...} on the wire: the line is not written at all. The
            # process tree comes down through the watchdog's own kill path, but
            # `result.killed` stays FALSE -- KILLED outranks driver-INVALID in
            # classify_verdict and would mask the reference that actually failed.
            # WHICH subkind the attempt ends up under is decided in run_verifiers off
            # the row's `kind`, not here: a no-payload miss must not overwrite the
            # EARLIER step's own (retryable) refusal subkind.
            miss = unresolved[0]
            record_step["unresolvedHandle"] = dict(miss)
            result.unresolved_handle = {"id": step_id, "ref": miss["ref"],
                                        "kind": miss["kind"],
                                        "reason": miss["reason"]}
            logger.warn("Drive",
                        "unresolved handle at step=%d id=%s cmd=%s arg=%s ref=%s "
                        "kind=%s: %s; the command line is NOT written -> INVALID"
                        % (i, step_id, verb, miss["arg"], miss["ref"], miss["kind"],
                           miss["reason"]))
            if hold_plan is not None:
                # Attended: never kill the owner's game; hold with the setup incomplete.
                result.hold_unmet_step = {"id": step_id, "cmd": verb,
                                          "verdict": "UNRESOLVED-HANDLE",
                                          "reason": miss["reason"]}
                result.hold_reached = True
                logger.warn("Hold", "setup step id=%s cmd=%s has an unresolved handle; "
                                    "holding now with the setup incomplete (no kill)"
                            % (step_id, verb))
                return result
            result.killed_pids = runtime.kill_tree(proc)
            logger.info("Drive", "kill complete pids=%s" % result.killed_pids)
            return result

        if held_rel:
            hold_file(result, os.path.join(instance_dir, "saves", run_save_name), held_rel,
                      logger, tag="Drive", when="for step id=%s" % step_id)
        line = format_command_line(step_id, verb, args)
        with open(commands_path, "a", encoding="utf-8") as fh:
            fh.write(line + "\n")
        logger.info("Drive", "drive step=%d id=%s cmd=%s expect=%s"
                    % (i, step_id, verb, record_step["expect"]))

        # Per-step wait (S5/N1): a deferred verb (RunTests/LoadGame) can park at the
        # seam head up to the seam's OWN 600s fallback deferral ceiling before it
        # self-emits a TIMEOUT verdict, so the harness must out-wait the LARGER of
        # the spec's per-step budget and that 600s ceiling, plus the 60s margin, so a
        # genuine seam TIMEOUT is OBSERVED (a retryable driver-INVALID) instead of
        # being pre-empted by a harness KILL. The wait is capped at the run budget
        # (the hard ceiling); when the cap bites below the seam window the run is too
        # tight to surface a seam TIMEOUT and would KILL instead -- warned once.
        step_budget = step.get("budget")
        if step_budget is None:
            step_budget = (DEFAULT_BOOT_BUDGET_SECONDS if verb == "LoadGame"
                           else DEFAULT_STEP_BUDGET_SECONDS)
        if verb in hlib.DEFERRED_SEAM_VERBS:
            seam_deferral = max(float(step_budget), float(hlib.SEAM_FALLBACK_DEFERRAL_SECONDS))
            step_wait = hlib.required_step_wait(seam_deferral)
            if step_wait > run_budget:
                step_wait = run_budget
                if not hlib.step_wait_ok(step_wait, seam_deferral):
                    logger.warn("Budget", "deferred step %s: step-wait %.0fs capped by run budget is below seam deferral %.0fs + margin; a seam TIMEOUT may KILL instead of surfacing driver-INVALID"
                                % (verb, step_wait, seam_deferral))
        else:
            # A non-two-phase verb still defers at the seam head up to its OWN dispatch
            # deferral budget (AnswerMergeDialog 60s, KscAction 60s, ... default 60s)
            # before the seam self-emits a TIMEOUT. Out-wait that budget + the 60s margin
            # so the seam's own verdict (retryable driver-INVALID) is OBSERVED instead of
            # the harness KILLing a genuinely-deferring verb; a spec-pinned larger step
            # budget still wins. Capped at the run budget (M-A5 integration item 3).
            dispatch_wait = hlib.required_dispatch_step_wait(verb)
            step_wait = max(float(step_budget), dispatch_wait)
            if step_wait > run_budget:
                step_wait = run_budget
                if step_wait < dispatch_wait:
                    logger.warn("Budget", "dispatch-deferring step %s: step-wait %.0fs capped by run budget is below dispatch deferral %.0fs + margin; a seam TIMEOUT may KILL instead of surfacing driver-INVALID"
                                % (verb, step_wait, dispatch_wait))
        step_start = runtime.now()
        last_verbose = step_start

        verdict = None
        while True:
            result.response_lines = response_tail.poll()
            if len(result.response_lines) > boot_response_floor:
                any_response_seen = True
            terminal = response_tail.first_terminal(step_id)
            verdict = terminal.get("verdict") if terminal is not None else None
            if verdict is not None:
                met = hlib.step_answer_met(record_step, verdict, (terminal or {}).get("msg", ""))
                logger.info("Drive", "drive resp id=%s verdict=%s met=%s" % (step_id, verdict, met))
                # R10 capture. Only a verdict=OK step captures: a refusal's payload is
                # diagnostic, not a handle source, and a reference to it is unresolvable
                # by definition. Stored under BOTH keys a ${ref} may use, and stored
                # even when EMPTY so an unresolvable reference reports "no such field"
                # (what the verb emits) rather than "no such step" (a spec typo).
                if verdict == "OK":
                    captured = hlib.capture_step_payload(terminal)
                    label = step.get(hlib.STEP_LABEL_KEY)
                    capture_store[step_id] = captured
                    if isinstance(label, str) and label:
                        capture_store[label] = captured
                    if captured:
                        record_step["captured"] = dict(captured)
                        logger.info("Drive", "captured id=%s label=%s fields=%s"
                                    % (step_id, label if label else "-",
                                       ",".join(captured)))
                if hold_plan is not None and not met:
                    result.hold_unmet_step = {
                        "id": step_id, "cmd": verb, "verdict": verdict,
                        "reason": (terminal or {}).get("msg", "") or ""}
                    result.hold_reached = True
                    logger.warn("Hold", "setup step UNMET id=%s cmd=%s verdict=%s expect=%s; "
                                        "holding now with the setup incomplete"
                                % (step_id, verb, verdict, record_step["expect"]))
                    return result
                if tail_plan is None and not met:
                    _maybe_stop_after_unmet_step(result, step_id, verb, verdict, terminal,
                                                 logger)
                    if result.stopped_at_step is not None:
                        tail_plan = hlib.plan_unmet_step_tail(steps, i)
                        tail_reason = hlib.TAIL_SKIP_REASON_STEP_UNMET
                        logger.warn("Drive", "step UNMET id=%s cmd=%s verdict=%s expect=%s "
                                             "-> driver-INVALID(%s); stopping the drive: %s"
                                    % (step_id, verb, verdict, record_step["expect"],
                                       result.stopped_at_step["subkind"], tail_plan.summary))
                break

            exit_code = runtime.poll_exit(proc)
            if exit_code is not None:
                result.exit_code = exit_code
                if not any_response_seen and i == boot_first_index:
                    result.boot_crashed = True
                    logger.warn("Boot-Wait",
                                "boot-crash: process exited (exit=%s) with no response -> INVALID"
                                % exit_code)
                else:
                    result.batch_crashed = True
                    result.pending_step_id = step_id
                    logger.warn("Drive",
                                "batch-crashed: KSP exited (exit=%s) with step id=%s pending -> PARSEK-FAIL"
                                % (exit_code, step_id))
                return result

            now = runtime.now()
            # Boot-stall watchdog: only until the seam has acknowledged the first
            # command (MAINMENU and the seam's receipt line in this launch's
            # KSP.log, or any seam response), then latched off. A boot crash (exit
            # above) outranks it; it fires long before the 660 s LoadGame wait
            # would have.
            if boot_watch is not None and not boot_watch.ready:
                if any_response_seen:
                    boot_watch.mark_ready("seam-response", now, logger)
                else:
                    stall = boot_watch.poll(now, logger)
                    if stall is not None:
                        elapsed = now - boot_watch.launch_time
                        last_line = boot_watch.last_line()
                        logger.warn("Boot-Wait", hlib.format_boot_hang_line(
                            stall, elapsed, boot_watch.size, last_line))
                        result.boot_hung = True
                        result.boot_hang = {"rule": stall.rule,
                                            "stallSeconds": int(round(stall.stall_seconds)),
                                            "elapsedSeconds": int(round(elapsed)),
                                            "kspLogBytes": boot_watch.size,
                                            "lastLine": last_line}
                        _evidence_before_kill(result, proc, instance_dir, "boot-hang", runtime,
                                              logger)
                        result.killed_pids = runtime.kill_tree(proc)
                        logger.info("Boot-Wait", "kill complete pids=%s" % result.killed_pids)
                        _wait_for_killed_exit(proc, runtime, logger, "Boot-Wait")
                        return result
            if hold_plan is not None and now - step_start > step_wait:
                result.hold_unmet_step = {"id": step_id, "cmd": verb, "verdict": "NO-REPLY",
                                          "reason": "no reply within %.0fs" % step_wait}
                result.hold_reached = True
                logger.warn("Hold", "setup step id=%s cmd=%s got no reply within %.0fs; "
                                    "holding now with the setup incomplete (no kill)"
                            % (step_id, verb, step_wait))
                return result
            if hold_plan is None and now - run_start > run_budget:
                logger.warn("Budget", "budget exceeded scope=run elapsed=%.0f; killing process tree root pid=%d"
                            % (now - run_start, proc.pid))
                result.killed = True
                result.kill_scope = "run"
                _evidence_before_kill(result, proc, instance_dir, "run", runtime, logger)
                result.killed_pids = runtime.kill_tree(proc)
                logger.info("Budget", "kill complete pids=%s" % result.killed_pids)
                _wait_for_killed_exit(proc, runtime, logger, "Budget")
                return result
            if now - step_start > step_wait:
                logger.warn("Budget", "budget exceeded scope=step:%s elapsed=%.0f; killing process tree root pid=%d"
                            % (verb, now - step_start, proc.pid))
                result.killed = True
                result.kill_scope = "step:%s" % verb
                _evidence_before_kill(result, proc, instance_dir, result.kill_scope, runtime,
                                      logger)
                result.killed_pids = runtime.kill_tree(proc)
                logger.info("Budget", "kill complete pids=%s" % result.killed_pids)
                _wait_for_killed_exit(proc, runtime, logger, "Budget")
                return result
            if now - last_verbose >= SEAM_POLL_VERBOSE_EVERY_SECONDS:
                last_verbose = now
                logger.verbose("Drive", "poll: pendingId=%s elapsed=%.0f/%.0f"
                               % (step_id, now - step_start, step_wait))
            # Fast right after the write (the addon answers a synchronous verb within a
            # frame or two), the old cadence once the step has been pending a while.
            runtime.sleep(hlib.seam_poll_interval(now - step_start))

        # The next boot's LoadGame answered (met or not): the file it met held is free again.
        release_held_file(result, logger, "step id=%s answered" % step_id)

        # Two-boot lanes: a met `relaunchAfter` step ends this boot.
        if (hlib.step_relaunch_mode(step) is not None and verdict == record_step["expect"]
                and result.stopped_at_step is None):
            relaunched = _relaunch_between_boots(result, step, step_id, verb, proc,
                                                 instance_dir, runtime, logger, run_start,
                                                 run_budget, hold_plan is not None,
                                                 relaunch_fn,
                                                 os.path.join(instance_dir, "saves",
                                                              run_save_name))
            if relaunched is None:
                return result
            proc, boot_watch = relaunched
            any_response_seen = False
            boot_response_floor = len(response_tail.poll())
            boot_first_index = i + 1

    # All steps got a terminal response; drain a final read and wait briefly for a
    # clean self-exit (the QUIT owner). A clean exit is the normal PASS path.
    result.response_lines = _read_response_lines(responses_path)
    if hold_plan is not None:
        # Every step was setup (no FlushAndQuit, no holdBefore): hold after the last.
        result.hold_reached = True
        logger.info("Hold", "hold point reached after the last step (%s)" % hold_plan.source)
        return result
    if stay_after_flush:
        return result
    deadline = runtime.now() + 30.0
    while runtime.now() < deadline:
        exit_code = runtime.poll_exit(proc)
        if exit_code is not None:
            result.exit_code = exit_code
            break
        runtime.sleep(POLL_INTERVAL_SECONDS)
    else:
        # Steps all met but the process did not exit within the grace: force it
        # down so the verifier chain can read a stable set of files.
        result.killed_pids = runtime.kill_tree(proc)
    return result


# ---------------------------------------------------------------------------
# Verifier chain (design The verifier chain).
# ---------------------------------------------------------------------------


def count_recordings(save_dir: str) -> int:
    rec_dir = os.path.join(save_dir, "Parsek", "Recordings")
    if not os.path.isdir(rec_dir):
        return 0
    return sum(1 for f in os.listdir(rec_dir) if f.endswith(".prec"))


def read_save_structure(save_dir: str) -> Optional["saveparse.ParsekSaveSnapshot"]:
    """Read + parse the produced save's persistent.sfs for the M-C2 save-parse
    verifier. Thin I/O only - every parse decision is saveparse.py. Returns None
    when the file is missing/unreadable (a DEFINED fault the evaluator names;
    never read a missing save as zero rows)."""
    sfs_path = os.path.join(save_dir, "persistent.sfs")
    if not os.path.isfile(sfs_path):
        return None
    try:
        with open(sfs_path, "r", encoding="utf-8", errors="replace") as fh:
            snapshot = saveparse.parse_parsek_scenario(fh.read())
    except OSError:
        return None
    names = read_rewind_point_listing(save_dir)
    if names is None:
        return snapshot
    return saveparse.with_rewind_point_files(snapshot, names)


def read_career_compare_inputs(save_dir: str, expectations: Dict
                               ) -> List["careercmp.PairInput"]:
    """Read every save file the ``[expectations.careerCompare]`` pairs name from
    the produced save folder. Thin I/O only; a missing or unreadable file reaches
    the evaluator as ``None`` (a defined problem), never as an empty text."""
    def read(name: str) -> Optional[str]:
        path = os.path.join(save_dir, name)
        if not os.path.isfile(path):
            return None
        try:
            with open(path, "r", encoding="utf-8", errors="replace") as fh:
                return fh.read()
        except OSError:
            return None
    return [careercmp.PairInput(ref, cand, read(ref), read(cand))
            for ref, cand in careercmp.declared_pairs(expectations)]


def _career_compare_skipped(expectations: Dict, reason: str) -> Dict:
    """The careerCompare row's shape on every non-evaluating path."""
    return {"status": "SKIPPED", "reason": reason, "gating": False,
            "declared": careercmp.declared_career_compare_block(expectations),
            "pairs": [], "mismatches": [], "knownMismatches": [],
            "knownButClean": [], "comparedMin": {}}


def _flight_census_unjudged(expectations: Dict, log_text: Optional[str], status: str,
                            reason: str) -> Dict:
    """The flightCensus row where the run is not judged: the facets, no verdict."""
    snap = flightcensus.parse_flight_census(log_text)
    return {"status": status, "reason": reason, "gating": False,
            "declared": flightcensus.declared_flight_census_block(expectations),
            "mismatches": [], "observed": flightcensus.observed_flight_census_facets(snap),
            "parsed": snap.parsed, "parseError": snap.error}


def _flight_census_summary(observed: Dict) -> str:
    facets = observed.get(flightcensus.FLIGHT_CENSUS_BLOCK) or {}
    return "lines=%s peakExpected=%s missing=%s neverDrawn=%s partsShort=%s malformed=%s" % (
        facets.get("lines", "-"), facets.get("peakExpected", "-"),
        facets.get("missing", "-"), len(facets.get("neverDrawn", [])),
        facets.get("partsShort", "-"), facets.get("malformed", "-"))


def _soak_skipped(expectations: Dict, reason: str) -> Dict:
    """The soak row's shape on every non-evaluating path."""
    return {"status": "SKIPPED", "reason": reason, "gating": False,
            "declared": soakcheck.declared_soak_block(expectations),
            "probes": [], "judged": [], "metrics": {}, "problems": []}


def read_rewind_point_listing(save_dir: str) -> Optional[List[str]]:
    """The rewind point quicksave files beside the save (``Parsek/RewindPoints``),
    for the rewind block's file facets. A missing folder is an empty listing; an
    unreadable one is None, which leaves the facets unmeasured (absent), never
    zero. Shared by read_save_structure and tools/mutation_check.py, so the
    mutation check judges the listing the live verifier judges."""
    rp_dir = os.path.join(save_dir, "Parsek", "RewindPoints")
    try:
        return os.listdir(rp_dir) if os.path.isdir(rp_dir) else []
    except OSError:
        return None


def read_sampling_input(save_dir: str, log_text: str) -> "samplingq.SamplingInput":
    """Read every readable sidecar mirror (``<id>.prec.txt``) of the produced save
    for the ``[expectations.recordings.sampling]`` block. Thin I/O only; a
    ``.prec`` sidecar with no mirror is COUNTED (a defined mismatch in the
    evaluator), never skipped silently. The mirrors exist because the harness
    settings baseline pins ``writeReadableSidecarMirrors`` ON for every run."""
    rec_dir = os.path.join(save_dir, "Parsek", "Recordings")
    texts: Dict[str, str] = {}
    missing = 0
    try:
        names = sorted(os.listdir(rec_dir))
    except OSError:
        names = []
    for name in names:
        if not name.endswith(".prec"):
            continue
        rid = name[:-len(".prec")]
        mirror = os.path.join(rec_dir, name + ".txt")
        try:
            with open(mirror, "r", encoding="utf-8", errors="replace") as fh:
                texts[rid] = fh.read()
        except OSError:
            missing += 1
    return samplingq.SamplingInput(prec_texts=texts, log_text=log_text or "",
                                   missing_mirrors=missing)


RENDER_MANIFEST_FILENAME = "parsek-render-manifest.txt"
GHOST_SAMPLES_FILENAME = hlib.GHOST_SAMPLES_FILENAME


def read_render_manifest(instance_dir: str) -> Optional["rendercompose.ManifestSnapshot"]:
    """Read + parse the produced ``parsek-render-manifest.txt`` off the KSP root
    for the M-A7 render-composition verifier. Thin I/O only - every parse
    decision is rendercompose.py. Returns None when the file is missing/
    unreadable (a DEFINED fault the evaluator names; never read an absent
    manifest as zero records)."""
    path = os.path.join(instance_dir, RENDER_MANIFEST_FILENAME)
    if not os.path.isfile(path):
        return None
    try:
        with open(path, "r", encoding="utf-8", errors="replace") as fh:
            return rendercompose.parse_render_manifest(fh.read())
    except OSError:
        return None


def grep_anomaly_tokens(log_text: str) -> List[str]:
    # Thin delegate: the matching is a DECISION and lives in hlib (anchored on the
    # tracers' `phase=Anomaly ... reason=<token>` raise shape, not a bare substring
    # search over the whole log).
    return hlib.grep_anomaly_tokens(log_text)


# ---------------------------------------------------------------------------
# Ledger oracle glue (M-B2, design "The ledger-oracle verifier" ~444). run.py owns
# the I/O (seed subprocess, careerSave file read, manifest write); every DECISION
# is oracle.py / hlib. The oracle NEVER reads a Parsek-computed number.
# ---------------------------------------------------------------------------

# The captured-award facet -> careerSave/diff pool name (oracle diff facet names).
_AWARD_FACET_TO_DIFF = ledgerverify.AWARD_FACET_TO_DIFF


class SeedCapture:
    """The pre-launch seed baseline outcome (design Terminology ~92 / edge 15).
    ``status`` is one of: ``ok`` (seed parsed), ``skipped`` (non-ledger or world-only
    scenario -- no seed needed), ``invalid-fixture`` (template parsed but no career
    pools while [expectations.ledger] is declared -> INVALID(fixture-authoring)),
    ``invalid-tooling`` (the analyzer threw / could not parse -> INVALID(tooling))."""

    def __init__(self, seed, status: str, block: Optional[Dict]):
        self.seed = seed          # oracle.SeedBaseline or None
        self.status = status
        self.block = block        # the raw seed careerSave dict or None


def _capture_seed_baseline(spec: Dict, instance_dir: str, run_save_name: str,
                           run_id: str, runtime: Runtime, logger: HarnessLogger) -> SeedCapture:
    """Acquire the fixture seed baseline pre-launch (design ~92). Runs ONLY for a
    scenario declaring ``[expectations.ledger]`` with ``seedFrom = "template"`` (a
    world-only scenario needs no seed). Distinguishes edge-15 failure modes by the
    seed careerSave block's ``parsed`` / ``hasX`` flags."""
    expectations = spec.get("expectations", {}) or {}
    ledger_block = expectations.get("ledger")
    if ledger_block is None or (ledger_block.get("seedFrom", "template") != "template"):
        return SeedCapture(None, "skipped", None)

    save_dir = os.path.join(instance_dir, "saves", run_save_name)
    seed_out = os.path.join(RESULTS_DIR, "%s.seed" % run_id)
    os.makedirs(seed_out, exist_ok=True)
    res = runtime.run_seed_analyzer(save_dir, seed_out, ANALYZER_TIMEOUT_SECONDS)
    block = None
    if res.ok:
        leaf = os.path.basename(save_dir.rstrip("/\\"))
        json_path = os.path.join(seed_out, "%s.analysis.json" % leaf)
        if os.path.isfile(json_path):
            try:
                with open(json_path, "r", encoding="utf-8", errors="replace") as fh:
                    block = hlib.parse_career_save_block(fh.read())
            except OSError:
                block = None
    # Delete the seed artifact before boot (it is outside the save tree already;
    # remove for tidiness so no stale seed report lingers, design ~98).
    shutil.rmtree(seed_out, ignore_errors=True)

    if block is None or not block.get("parsed", False):
        logger.warn("Seed", "ledger-seed: template careerSave missing/parsed=false -> INVALID(tooling)")
        return SeedCapture(None, "invalid-tooling", block)
    has_any = bool(block.get("hasFunds") or block.get("hasScience") or block.get("hasRep"))
    if not has_any:
        # SANDBOX carve-out (career-fixtures review, resolution (a)): a
        # template with NO career pools is a VALID seed IFF the declared
        # manifest is EMPTY -- L1-passive-sandbox's whole point is proving
        # the facet-skip path + the trusted empty-manifest cross-check over
        # a pool-less save (compute_expected yields all-None, the diff
        # facet-skips; test_passive_sandbox_empty_manifest_expected_equals_
        # absent_seed proves the math). Any scenario with a NONZERO manifest
        # still INVALIDs here: an expected delta needs a pool to land in.
        declared = ledger_block.get("manifest") or []
        if not declared:
            logger.info("Seed", "ledger-seed: pool-less template accepted (empty declared manifest; sandbox facet-skip contract)")
            return SeedCapture(oracle.parse_seed_baseline(block), "ok", block)
        logger.warn("Seed", "ledger-seed: template parsed but no career pools + [expectations.ledger] declared -> INVALID(fixture-authoring)")
        return SeedCapture(None, "invalid-fixture", block)
    try:
        seed = oracle.parse_seed_baseline(block)
    except ValueError as exc:
        # A hasX=true facet with a non-numeric value is a malformed careerSave block
        # (writer-contract violation), not a real seed -> tooling INVALID, never a
        # silent facet-absent degrade (item 10).
        logger.warn("Seed", "ledger-seed: malformed careerSave block (%s) -> INVALID(tooling)" % exc)
        return SeedCapture(None, "invalid-tooling", block)
    logger.info("Seed", "ledger-seed template=%s via=analyzer parsed=True funds=%s science=%s rep=%s hasFunds=%s hasScience=%s hasRep=%s resultsRedirect=%s"
                % (run_save_name, seed.funds, seed.science, seed.reputation,
                   block.get("hasFunds"), block.get("hasScience"), block.get("hasRep"), seed_out))
    return SeedCapture(seed, "ok", block)


def _read_career_save_block(save_dir: str) -> Optional[Dict]:
    """Read the produced save's ``careerSave`` block from the analyzer's
    ``.analysis.json`` (verifier 3 already produced it). None => the block is ABSENT
    (old/broken analyzer -> the ledger verifier treats it as INVALID(tooling),
    edge 13). A ``{parsed:false}`` block is returned as-is (facet-absent)."""
    leaf = os.path.basename(save_dir.rstrip("/\\"))
    json_path = os.path.join(save_dir, "analysis", "%s.analysis.json" % leaf)
    if not os.path.isfile(json_path):
        return None
    try:
        with open(json_path, "r", encoding="utf-8", errors="replace") as fh:
            return hlib.parse_career_save_block(fh.read())
    except OSError:
        return None


# The manifest-entry serializer now lives with the verifier core; the alias keeps
# the name test_hlib reads.
_manifest_entry_to_dict = ledgerverify.manifest_entry_to_dict


def _write_accumulated_manifest(manifest: Dict, run_id: str, logger: HarnessLogger) -> None:
    """Write ``harness/results/<runId>.manifest.json`` deterministically (design
    ~262: sorted keys, ``\\n`` endings). Never raises: a write failure degrades to
    an Error log (the verdict is still computed from the in-memory manifest)."""
    os.makedirs(RESULTS_DIR, exist_ok=True)
    path = os.path.join(RESULTS_DIR, "%s.manifest.json" % run_id)
    text = json.dumps(manifest, sort_keys=True, indent=2).replace("\r\n", "\n") + "\n"
    try:
        with open(path, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(text)
        logger.info("Verify", "manifest written %s" % path)
    except OSError as exc:
        logger.error("Verify", "manifest write failed: %s" % exc)


_world_declared_vessels = ledgerverify.world_declared_vessels


def _run_ledger_oracle(ledger_block: Optional[Dict], world_block: Optional[Dict],
                       career_block: Optional[Dict], seed_capture: Optional[SeedCapture],
                       log_text: str, run_id: str, logger: HarnessLogger) -> Tuple[Dict, bool, bool]:
    """Run the ledger-oracle verifier (design ~444). Returns ``(ledgerOracle result
    row, ledger_drift, tooling_invalid)``. The decisions (leg-A manifest build, the
    oracle diff, the cross-check, the world / roster diffs, the tooling routes) are
    ``ledgerverify.evaluate``, which the ledger mutation checker replays; this shell
    only supplies the logger and the ``<runId>.manifest.json`` write.

    Edge 13: an ABSENT careerSave block on an ACTIVE ledger verifier is
    INVALID(tooling) (an active ledger check must never green on a missing input).
    """
    seed = seed_capture.seed if seed_capture else None

    def log(level: str, msg: str) -> None:
        getattr(logger, level)("Verify", msg)

    verdict = ledgerverify.evaluate(
        ledger_block, world_block, career_block, seed, log_text, run_id, log,
        on_manifest=lambda manifest: _write_accumulated_manifest(manifest, run_id, logger))
    return verdict.result, verdict.drift, verdict.tooling


def _race_parse_skipped_row(expectations: Dict, reason: str) -> Dict:
    """The raceParse row when the scan does not run (same keys as a run row)."""
    return {"status": "SKIPPED", "reason": reason,
            "gating": raceparse.race_gating_armed(expectations), "leaked": False,
            "folderLeaked": False, "folder": None, "unevaluable": False,
            "raceSnapshot": None, "folderFiles": 0, "folderErrors": [],
            "unrecognised": [], "saves": [], "mismatches": [],
            "structure": {"status": "SKIPPED", "declared": False, "players": [],
                          "gating": raceparse.race_structure_armed(expectations),
                          "mismatches": [], "errors": []}}


def _machine_names() -> Tuple[str, ...]:
    """The account and computer name of this PC: what a shared race file must never say."""
    names = (os.environ.get(k) for k in ("USERNAME", "USER", "COMPUTERNAME"))
    return tuple(sorted({n for n in names if n}))


def _race_parse_row(rp: "raceparse.RaceParseResult", drive: DriveResult) -> Dict:
    snap = drive.race_snapshot or {}
    row = {"status": rp.status, "reason": "", "gating": rp.gating, "leaked": rp.leaked,
           "folderLeaked": rp.folder_leaked,
           "folder": rp.folder.to_dict(raceparse.ROW_FINDINGS_CAP) if rp.folder else None,
           "unevaluable": rp.unevaluable, "raceSnapshot": snap.get("path"),
           "folderFiles": rp.folder_files, "folderErrors": list(rp.folder_errors),
           "unrecognised": list(rp.unrecognised[:raceparse.ROW_FINDINGS_CAP]),
           "saves": [r.to_dict() for r in rp.saves],
           "mismatches": rp.mismatches[:raceparse.ROW_FINDINGS_CAP],
           "structure": rp.structure.to_dict()}
    if rp.same_session is not None:
        row["sameSession"] = rp.same_session.to_dict()
    return row


def _read_race_snapshot(drive: DriveResult, run_id: Optional[str]
                        ) -> Tuple[Optional[Dict[str, bytes]], List[str]]:
    """The run's copy of the shared folder, or None and why it could not be read whole."""
    snap = drive.race_snapshot or {}
    if not snap.get("ran") or not run_id:
        return None, ["race shared-folder snapshot not taken (%s)"
                      % (snap.get("reason") or "no record")]
    folder, problems = raceparse.read_save_tree(
        os.path.join(RESULTS_DIR, run_id + hlib.RACE_SNAPSHOT_DIR_SUFFIX), skip_race=False)
    return (None, list(problems)) if problems else (folder, [])


def _run_race_parse(spec: Dict, save_dir: str, run_save_name: str, instance_dir: str,
                    drive: DriveResult, run_id: Optional[str],
                    logger: HarnessLogger) -> "raceparse.RaceParseResult":
    """Read the lane's race snapshot and produced saves and evaluate the raceParse
    row (thin I/O; every decision is raceparse.evaluate_race_parse)."""
    expectations = spec.get("expectations", {}) or {}
    folder, folder_errors = _read_race_snapshot(drive, run_id)
    saves: List[raceparse.RaceSaveInput] = []
    host_ids = raceparse.host_flight_ids(spec, HARNESS_ROOT)
    if os.path.isdir(save_dir):
        files, problems = raceparse.read_save_tree(save_dir)
        saves.append(raceparse.RaceSaveInput(run_save_name, files, problems, host_ids))
    else:
        saves.append(raceparse.RaceSaveInput(run_save_name, None, ("no produced save",)))
    for snapshot_save_name, _suffix in hlib.spec_snapshot_saves(spec, run_save_name):
        named_dir = os.path.join(instance_dir, "saves", snapshot_save_name)
        if os.path.isdir(named_dir):
            files, problems = raceparse.read_save_tree(named_dir)
            saves.append(raceparse.RaceSaveInput(snapshot_save_name, files, problems, host_ids))
        else:
            saves.append(raceparse.RaceSaveInput(snapshot_save_name, None,
                                                 ("no produced save",)))
    rp = raceparse.evaluate_race_parse(expectations, folder, folder_errors, saves,
                                       _machine_names())
    logger.info("Verify", "verify raceParse status=%s gating=%s leaked=%s folder=%s "
                          "folderFindings=%d folderUnread=%d folderUnjudged=%d folderFiles=%d "
                          "saves=%s unrecognised=%d"
                % (rp.status, rp.gating, rp.leaked, rp.folder.status if rp.folder else "-",
                   len(rp.folder.findings) if rp.folder else 0,
                   len(rp.folder.unread) if rp.folder else 0,
                   len(rp.folder.unjudged) if rp.folder else 0, rp.folder_files,
                   ",".join("%s:%s:own=%s:ids=%d:files=%d:findings=%d"
                            % (r.label, r.status, r.own_player or "-", r.ids_scanned,
                               r.files_scanned, len(r.findings)) for r in rp.saves) or "-",
                   len(rp.unrecognised)))
    for save in rp.saves:
        for w in save.witness:
            logger.info("Verify", "raceParse witness save=%s rival=%s seen=%d highest=%d "
                                  "newestInFolder=%d marks=%s problems=%s (report-only)"
                        % (save.label, w.player or w.folder, w.seen, w.highest_seen,
                           w.newest_in_folder, ",".join(w.marks) or "-", list(w.problems)))
    mismatches = rp.mismatches
    if mismatches and not rp.gating:
        logger.warn("Verify", "raceParse recorded %d report-only finding(s) (not gating; "
                              "arm with [expectations.race] gating = true): %s"
                    % (len(mismatches), mismatches[:raceparse.ROW_FINDINGS_CAP]))
    elif mismatches:
        logger.warn("Verify", "raceParse (armed) %s: %s"
                    % ("LEAK -> PARSEK-FAIL(%s)" % hlib.RACE_ISOLATION_SUBKIND if rp.leaked
                       else "PRIVATE DATA SHARED -> PARSEK-FAIL(%s)" % hlib.RACE_FOLDER_LEAK_SUBKIND
                       if rp.folder_leaked
                       else "proved nothing -> INVALID(%s)" % hlib.RACE_PARSE_INVALID_SUBKIND,
                       mismatches[:raceparse.ROW_FINDINGS_CAP]))
    pair = rp.same_session
    if pair is not None:
        log = logger.warn if rp.same_session_mismatches else logger.info
        log("Verify", "raceParse same session status=%s gating=%s save=%s findings=%d masked=%d: %s"
            % (pair.result.status, pair.gating, pair.save or "-", len(pair.result.findings),
               len(pair.result.masked),
               rp.same_session_mismatches[:raceparse.ROW_FINDINGS_CAP]))
    structure = rp.structure
    logger.info("Verify", "verify raceStructure status=%s gating=%s declared=%s players=%s"
                % (structure.status, structure.gating, structure.declared,
                   " ".join("slot%s:%s" % (p.slot, ",".join(
                       "%s=%d" % kv for kv in p.values.items())) for p in structure.players) or "-"))
    wrong = structure.mismatches + structure.errors
    if wrong:
        logger.warn("Verify", "raceStructure %s: %s" % (
            "recorded %d report-only finding(s) (not gating; arm with [expectations.race."
            "structure] gating = true)" % len(wrong) if not structure.gating
            else "(armed) does not hold -> PARSEK-FAIL(%s)" % hlib.RACE_STRUCTURE_SUBKIND
            if structure.failed
            else "(armed) not read -> INVALID(%s)" % hlib.RACE_PARSE_INVALID_SUBKIND,
            list(wrong[:raceparse.ROW_FINDINGS_CAP])))
    return rp


def run_verifiers(spec: Dict, instance_dir: str, run_save_name: str,
                  drive: DriveResult, runtime: Runtime, logger: HarnessLogger,
                  seed_capture: Optional["SeedCapture"] = None,
                  run_id: Optional[str] = None) -> Dict:
    """Run the ordered verifier chain and return the (driver, verifiers) fact dicts
    for hlib.classify_verdict plus a per-verifier detail record."""
    expectations = spec.get("expectations", {}) or {}
    recordings = expectations.get("recordings", {}) or {}
    count_spec = recordings.get("count", {}) or {}
    # validate_spec rejects a non-table count pre-launch; never crash the verifier
    # chain on one that reached here anyway.
    count_max = count_spec.get("max") if isinstance(count_spec, dict) else None
    log_contracts = expectations.get("logContracts", {}) or {}
    required = log_contracts.get("required", []) or []
    requires_batch = any("BATCH_COMPLETE" in str(p) for p in required)

    save_dir = os.path.join(instance_dir, "saves", run_save_name)
    log_path = os.path.join(instance_dir, "KSP.log")
    log_text = ""
    # ghostlife distinguishes "we looked and saw zero lines" (empty str) from "we
    # never looked" (None) - a missing or unopenable KSP.log must reach it as the
    # latter, or the declared block reports "tracer off or nothing rendered" for a
    # log that was never read. Every OTHER consumer of log_text keeps the empty
    # string it always had.
    ghostlife_log_text: Optional[str] = None
    if os.path.isfile(log_path):
        try:
            with open(log_path, "r", encoding="utf-8", errors="replace") as fh:
                log_text = fh.read()
            ghostlife_log_text = log_text
        except OSError:
            log_text = ""

    # A boot-hang kill takes the KILLED short-circuit (the tree was killed, so the
    # save is not ground truth and the log is read in killed-run mode) but is NOT a
    # watchdog-budget KILLED: verifiers["killed"] below stays drive.killed, and
    # classify_verdict names it INVALID boot-hang off driver["boot_hung"].
    killed = drive.killed or drive.boot_hung
    detail: Dict[str, Dict] = {}
    # SF1: every subprocess-scoped verifier retry that fired this attempt, recorded in
    # the durable result JSON so a recovered flake is auditable AND the flake ledger can
    # accrue it (hlib.flake_attempt_entries reads verifiers.subprocessRetry).
    subprocess_retries: List[Dict] = []

    # 1. Driver validity (from the response stream + the mission step, M-B1).
    ev = hlib.evaluate_response_stream(drive.response_lines, drive.steps_with_ids)
    mission = drive.mission_step
    # The composition (seam-only vs autopilot carve-out, the EVA-4 missionOutcome
    # row) is missionverify.compose_driver_validity, which the mission mutation
    # checker replays; this shell keeps the log line and the R10 override below.
    dv = missionverify.compose_driver_validity(ev, mission,
                                               drive.boot_crashed or drive.boot_hung,
                                               drive.batch_crashed)
    driver_valid = dv.driver_valid
    stage_subkind = dv.stage_subkind
    mission_outcome_unmet = dv.mission_outcome_unmet
    if mission is not None:
        detail["mission"] = dv.detail_mission
        detail["missionOutcome"] = dv.detail_mission_outcome
        outcome_unmet = dv.outcome_unmet
        logger.info("Verify", "verify missionOutcome status=%s gating=%d firstUnmet=%s"
                    % (dv.detail_mission_outcome["status"], len(dv.gating_verbs),
                       "-" if outcome_unmet is None
                       else "%s(%s) verdict=%s msg=%s -> %s"
                            % (outcome_unmet.cmd, outcome_unmet.step_id,
                               outcome_unmet.verdict, outcome_unmet.msg or "-",
                               "mission-outcome" if dv.is_flight_outcome
                               else "driver:%s" % dv.outcome_driver_subkind)))
        if dv.recording_refusal is not None:
            logger.info("Verify", "verify missionOutcome recordingRefusal=%s(%s) verdict=%s "
                                  "msg=%s -> driver:%s"
                        % (dv.recording_refusal.cmd, dv.recording_refusal.step_id,
                           dv.recording_refusal.verdict, dv.recording_refusal.msg or "-",
                           dv.recording_refusal_subkind))
    # R10: an unresolved ${step.field} always invalidates the driver stage, but it
    # OWNS the subkind only when it is the FIRST thing that went wrong.
    #   no-such-field: the producer answered OK and simply emits no such key. Its own
    #     row is met, so _stage_subkind_for would read the never-written consumer as
    #     the generic `driver-stage` -- RETRYABLE, which this fault is not (a second
    #     boot cannot grow a field the verb does not emit). Asserted here.
    #   no-payload: the producer REFUSED / timed out / never ran, so an earlier row is
    #     already unmet and _stage_subkind_for(first_unmet) has mapped its own
    #     refusal. Overwriting that would blame the consumer for the producer's fault
    #     AND turn a retryable refusal into a non-retryable verdict, so the mapping
    #     stands. The step row and the verifier row below still name the reference.
    if drive.unresolved_handle is not None:
        driver_valid = False
        if (drive.unresolved_handle.get("kind")
                == hlib.UNRESOLVED_HANDLE_NO_SUCH_FIELD):
            stage_subkind = hlib.DRIVER_UNRESOLVED_HANDLE_SUBKIND
        elif not stage_subkind:
            # no-payload with nothing else already blamed. Reachable only where the
            # producer's own stage is NON-gating (a post-mission step on a MISSION-OK
            # run), so name that step's outcome; the unresolved subkind is the last
            # resort so an INVALID driver stage is never left unnamed.
            stage_subkind = (_stage_subkind_for(ev.first_unmet)
                             or hlib.DRIVER_UNRESOLVED_HANDLE_SUBKIND)
        detail["unresolvedHandle"] = dict(drive.unresolved_handle)
    # Multiplayer T-06: a refused harness step is the harness's fault, so the driver
    # stage is INVALID (terminal, never PARSEK-FAIL). A harness step runs only while
    # every step driven before it is met (drive_seam skips it otherwise), so a
    # refusal is always the first thing that went wrong and owns the subkind; a step
    # unmet after it is a cleanup-tail step the stop drove.
    if drive.harness_step_failure is not None:
        stage_subkind = (drive.harness_step_failure.get("subkind")
                         or hlib.HARNESS_STEP_INVALID_SUBKIND)
        driver_valid = False
        detail["harnessStep"] = dict(drive.harness_step_failure)
    detail["driverValidity"] = {
        "status": "PASS" if driver_valid else ("SKIPPED" if killed else "FAIL"),
        "allExpectedMet": ev.all_expected_met, "subkind": stage_subkind,
    }
    # allMet covers the steps actually DRIVEN, so on a tail-skipped run it can read true
    # next to status=FAIL (the mission, not a seam step, is what failed). Name the skipped
    # count inline so that pairing reads as designed rather than as a contradiction.
    logger.info("Verify", "verify driverValidity status=%s allMet=%s%s subkind=%s%s"
                % (detail["driverValidity"]["status"], ev.all_expected_met,
                   (" (over the %d driven step(s); %d tail step(s) skipped)"
                    % (len(ev.steps), len(drive.skipped_tail_steps)))
                   if drive.skipped_tail_steps else "",
                   stage_subkind or "-",
                   (" missionVerdict=%s" % mission["missionVerdict"]) if mission else ""))

    # The unmet-mission tail skip, recorded next to the verifier rows it EXPLAINS: on
    # this path the analyzer is triage-only and logValidate / testResults /
    # anomalySweep / expectations / ledgerOracle are all SKIPPED on `not driver_valid`,
    # so the produced save is deliberately incomplete (no committed tree) and no
    # verifier reads it as ground truth. Without this row a reader of the result JSON
    # would have to reconstruct WHY the save has no committed recording.
    # The step-unmet stop gets its own row (unmetStepTail) naming the step it stopped
    # at; the two skips never both fire in one attempt (the step-unmet stop is not
    # consulted once a mission came back UNMET).
    if drive.skipped_tail_steps:
        stopped = drive.stopped_at_step
        row_key = "unmetMissionTail" if stopped is None else "unmetStepTail"
        detail[row_key] = {
            "status": "SKIPPED",
            "reason": (hlib.TAIL_SKIP_REASON_MISSION_UNMET if stopped is None
                       else hlib.TAIL_SKIP_REASON_STEP_UNMET),
            "skippedSteps": [dict(r) for r in drive.skipped_tail_steps],
        }
        if stopped is not None:
            detail[row_key]["stoppedAt"] = dict(stopped)
        logger.info("Verify", "verify %s skipped=%d [%s]%s; the produced save is "
                               "deliberately incomplete and every save-reading verifier is "
                               "triage-only/SKIPPED on driver-invalid"
                    % (row_key, len(drive.skipped_tail_steps),
                       ", ".join("%s:%s" % (r["id"], r["cmd"] or (
                                     "harness:%s" % r["harness"] if "harness" in r
                                     else "mission"))
                                 for r in drive.skipped_tail_steps),
                       "" if stopped is None
                       else " stoppedAt=%s:%s verdict=%s" % (
                           stopped["id"],
                           stopped["cmd"] or "harness:%s" % stopped.get("harness", "?"),
                           stopped["verdict"])))

    # 2. BATCH_COMPLETE presence (parsed even on short-circuit; cheap triage).
    # M-A5.1 (N3): a multi-category selector ("all" / "A,B") emits per-category lines
    # plus a category=multi:<count> AGGREGATE; resolve_batch_complete gates on the
    # aggregate union (failed==0 means EVERY category passed) and flags a missing
    # aggregate with per-category lines present as a defined fault (never a silent pass).
    # A comma-list selector is COMMITTABLE since the 2026-09-07 multi-category
    # amendment (validate_spec admits one on per-constituent whole pins), so this row
    # is no longer reachable only through the batchVacuityOptOut escape. Nothing here
    # changes for it: `_driven_category` returns the selector verbatim, and the row's
    # own `multi` / `perCategoryCount` fields are what a reader needs to see that the
    # gate was the aggregate rather than a single per-category line. The CONSTITUENTS
    # are gated statically instead, at validation time, one whole pin each.
    # Every RunTests step's batch gates, not only the first
    # (HARNESS-GATES-ON-THE-FIRST-OF-TWO-SAME-CATEGORY-BATCHES): a category driven twice
    # owes two lines and its failed counts sum.
    driven_selectors = hlib.spec_batch_selectors(spec)
    driven_category = (",".join(str(s) for s in dict.fromkeys(driven_selectors))
                       if len(set(driven_selectors)) > 1 else _driven_category(spec))
    batches = hlib.find_batch_complete_lines(log_text)
    sel = hlib.resolve_spec_batch_complete(batches, driven_selectors)
    batch_present = sel.present
    batch_failed = sel.failed
    batch_results_comparable_failed = sel.results_comparable_failed
    detail["batchComplete"] = {
        "status": "PASS" if batch_present else ("SKIPPED" if not requires_batch else "FAIL"),
        "found": batch_present, "failed": batch_failed,
        "category": sel.category if sel.category is not None else driven_category,
        "multi": sel.multi, "aggregateMissing": sel.aggregate_missing,
        "categoryCountMismatch": sel.category_count_mismatch,
        "duplicateAggregate": sel.duplicate_aggregate,
        "expectedCategoryCount": sel.expected_category_count,
        "perCategoryCount": sel.per_category_count,
        "matchedRuns": sel.matched_runs, "expectedRuns": sel.expected_runs,
        "runsShort": sel.runs_short,
    }
    if sel.runs_short:
        logger.warn("Verify", "verify batchComplete: selector '%s' is driven by %d RunTests step(s) but only %d matching BATCH_COMPLETE line(s) are present -> runs_short defined fault (a later batch cut off before its BATCH_COMPLETE); reds batch-incomplete, never a pass off the earlier line"
                    % (driven_category, sel.expected_runs, sel.matched_runs))
    if sel.duplicate_aggregate:
        logger.warn("Verify", "verify batchComplete: multi-category selector '%s' emitted MORE THAN ONE category=multi:<n> aggregate line -> duplicate_aggregate defined fault (the summary emitted twice); reds batch-incomplete, never a silent first-wins (M-A5 integration item 10)"
                    % (driven_category,))
    if sel.aggregate_missing:
        logger.warn("Verify", "verify batchComplete: multi-category selector '%s' emitted %d per-category line(s) but NO category=multi:<n> aggregate -> defined fault (batch cut off before H1 summary); reds batch-incomplete, never a silent pass (M-A5.1 N3)"
                    % (driven_category, sel.per_category_count))
    if sel.category_count_mismatch:
        logger.warn("Verify", "verify batchComplete: multi-category aggregate category=%s declares %s categor(ies) but %d per-category BATCH_COMPLETE line(s) present -> category_count_mismatch defined fault (a category batch cut off, or an unexpected extra batch); reds batch-incomplete, never a silent pass (M-A5.1 SF2)"
                    % (sel.category, sel.expected_category_count, sel.per_category_count))
    logger.info("Verify", "verify batchComplete status=%s found=%s failed=%s multi=%s perCategory=%d runs=%d/%d"
                % (detail["batchComplete"]["status"], batch_present, batch_failed,
                   sel.multi, sel.per_category_count, sel.matched_runs, sel.expected_runs))

    # Multiplayer T-04: every declared snapshotSaves save must exist after the run.
    # Only a valid driver stage reds it (an invalid one already explains the absence).
    snapshot_saves_missing = []
    for snapshot_save_name, _suffix in hlib.spec_snapshot_saves(spec, run_save_name):
        if not os.path.isdir(os.path.join(instance_dir, "saves", snapshot_save_name)):
            snapshot_saves_missing.append(snapshot_save_name)
    if hlib.spec_snapshot_saves(spec, run_save_name):
        detail["snapshotSaves"] = {
            "status": "FAIL" if snapshot_saves_missing else "PASS",
            "missing": snapshot_saves_missing}
        logger.info("Verify", "verify snapshotSaves status=%s declared=%d missing=%s"
                    % (detail["snapshotSaves"]["status"],
                       len(hlib.spec_snapshot_saves(spec, run_save_name)),
                       ",".join(snapshot_saves_missing) or "-"))

    verifiers: Dict = {
        "killed": drive.killed,
        "batch_expected": requires_batch,
        "batch_present": batch_present,
        # False on every seam-only driver (no mission step -> every step already gates
        # through all_expected_met) and on every autopilot run whose post-mission
        # outcome steps all answered.
        "mission_outcome_unmet": mission_outcome_unmet,
        # DRIVER-VALIDITY-PASSES-WITH-UNMET-STEPS: a valid stage with a driven step
        # that missed its expect (a post-mission recording verb's own ERROR) is never
        # a PASS; classify_verdict reds it last, after every richer verifier.
        "unmet_step": dv.unmet_step and driver_valid,
        "snapshot_save_missing": bool(snapshot_saves_missing) and driver_valid,
    }
    driver_facts: Dict = {
        "spec_valid": True,
        "admission_ok": True,
        "instance_lock_ok": True,
        "instance_busy": False,
        "boot_crashed": drive.boot_crashed,
        "boot_crash_repeated": False,  # set by the caller across attempts
        "boot_hung": drive.boot_hung,
        "batch_crashed": drive.batch_crashed,
        "valid": driver_valid,
        "stage_subkind": stage_subkind or "driver-stage",
    }

    # KILLED short-circuits the SAVE-reading verifiers (design edge 5): a torn save
    # is never ground truth. Only killed-run log validation + batch lines apply.
    if killed:
        prof = hlib.select_logvalidate_profile(hlib.spec_expects_live_recording_in_last_boot(spec), True)
        no_rec = prof.suppress_recording_rules
        lv = runtime.run_log_validate(log_path, killed=True, no_recording=no_rec,
                                      timeout=LOGVALIDATE_TIMEOUT_SECONDS)
        detail["logValidate"] = {
            "status": "INVALID" if lv.timed_out else ("PASS" if lv.ok else "FAIL"),
            "recRulesSuppressed": prof.suppress_recording_rules, "killedRunMode": True,
        }
        logger.info("Verify", "verify logValidate status=%s recRulesSuppressed=%s killedRunMode=True"
                    % (detail["logValidate"]["status"], prof.suppress_recording_rules))
        # Results parse is triage-only on a killed run (design S9): recorded, never
        # verdict-driving.
        results_failures = _parse_results(instance_dir)
        detail["testResults"] = {"status": "SKIPPED", "failures": results_failures,
                                 "reason": "killed-triage-only"}
        detail["analyzer"] = {"status": "SKIPPED", "reason": "killed-torn-save"}
        detail["anomalySweep"] = {"status": "SKIPPED", "reason": "killed"}
        detail["expectations"] = {"status": "SKIPPED", "reason": "killed"}
        # The save-parse verifier is SKIPPED on any KILLED attempt: a torn save is
        # never ground truth (design edge 5), and a half-written persistent.sfs is
        # exactly the file this row must not read counts off. Full key set on
        # every branch so a consumer never KeyErrors on the row shape.
        detail["saveParse"] = {
            "status": "SKIPPED", "reason": "killed", "gating": False,
            "blocks": [], "armedBlocks": [], "mismatches": [], "observed": {},
            "parsed": None, "parseError": "", "scenarioFound": None}
        # M-A7: the render-composition row is SKIPPED on any KILLED attempt for the
        # same reason - the export is flushed at scene exit / process teardown, so a
        # watchdog-killed process leaves either no manifest at all or a half-written
        # one, and neither is ground truth. Full key set on every branch so a
        # consumer never KeyErrors on the row shape.
        detail["renderCompose"] = {
            "status": "SKIPPED", "reason": "killed", "gating": False,
            "blocks": [], "armedBlocks": [], "mismatches": [], "observed": {},
            "parsed": None, "parseError": "", "findings": [], "unevaluable": {}}
        # The raw-Unity-exception scan DOES run on a killed attempt, triage-only. What
        # a watchdog kill tears is the SAVE, not the log - and an exception storm is a
        # leading suspect for the hang that got the process killed, so this is the run
        # whose count an operator most wants. Never gating here regardless of a
        # declared block (KILLED precedes every verifier flag in classify_verdict, and
        # a torn attempt must not be judged on a ceiling).
        killed_stacks = hlib.scan_unity_exception_stacks(log_text)
        killed_ue = hlib.evaluate_unity_exceptions(killed_stacks.counts, None, killed_stacks)
        detail["unityExceptions"] = {"status": hlib.UNITY_EXCEPTIONS_STATUS_REPORT,
                                     "gating": False, "total": killed_ue.total,
                                     "counts": dict(killed_ue.counts),
                                     "maxTotal": None, "mismatches": [],
                                     "parsekFrames": killed_ue.parsek_frames,
                                     "afterQuit": killed_ue.after_quit,
                                     "afterQuitFrameless": killed_ue.after_quit_frameless,
                                     "knownThirdParty": killed_ue.known_third_party,
                                     "knownThirdPartySites":
                                         dict(killed_ue.known_third_party_sites),
                                     "quitMarkerSeen": killed_stacks.quit_marker_seen,
                                     "uncountedExceptions": killed_stacks.uncounted,
                                     "parsekFrameSites": dict(killed_ue.parsek_frame_sites),
                                     "maxParsekFrames": None,
                                     "parsekThrowSite": killed_ue.parsek_throw_site,
                                     "parsekCaller": killed_ue.parsek_caller,
                                     "parsekThrowSiteSites":
                                         dict(killed_ue.parsek_throw_site_sites),
                                     "maxParsekThrowSite": None,
                                     "reason": "killed-triage-only"}
        logger.info("Verify", "verify unityExceptions status=REPORT (killed-triage-only) "
                              "total=%d counts=%s parsekFrames=%d parsekThrowSite=%d "
                              "parsekCaller=%d afterQuit=%d"
                    % (killed_ue.total, dict(killed_ue.counts), killed_ue.parsek_frames,
                       killed_ue.parsek_throw_site, killed_ue.parsek_caller,
                       killed_ue.after_quit))
        # The ghost-lifecycle row DOES run on a killed attempt, triage-only, and it
        # follows the unityExceptions precedent rather than the saveParse /
        # renderCompose one BECAUSE OF ITS SOURCE: those two read the produced SAVE
        # and the teardown-flushed manifest, which a watchdog kill tears; this one
        # reads the collected KSP.log, which the kill does not - the lines were
        # written as the meshes appeared, long before the hang. On the run whose
        # ghosts stopped appearing, that census is the evidence an operator most
        # wants. NEVER gating here regardless of a declared block: KILLED precedes
        # every verifier flag in classify_verdict, and a torn attempt must not be
        # judged on a floor it may have been killed before reaching.
        killed_gl = ghostlife.parse_ghost_lifecycle(ghostlife_log_text)
        killed_gl_observed = ghostlife.observed_ghost_lifecycle_facets(killed_gl)
        killed_gl_facets = killed_gl_observed.get(ghostlife.GHOST_LIFECYCLE_BLOCK) or {}
        detail["ghostLifecycle"] = {
            "status": ghostlife.STATUS_REPORT, "reason": "killed-triage-only",
            "gating": False,
            # `blocks` mirrors the DECLARATION on this non-evaluating path (see
            # the SKIPPED row's comment): triage output must not contradict its
            # own `declared` field.
            "blocks": list(ghostlife.declared_ghost_lifecycle_blocks(expectations)),
            "armedBlocks": [], "mismatches": [],
            "declared": ghostlife.declared_ghost_lifecycle_block(expectations),
            "observed": killed_gl_observed,
            "parsed": killed_gl.parsed, "parseError": killed_gl.error}
        logger.info("Verify", "verify ghostLifecycle status=REPORT (killed-triage-only) "
                              "spawned=%s spawnLines=%s destroyLines=%s unbalanced=%s"
                    % (killed_gl_facets.get("spawned", "-"),
                       killed_gl_facets.get("spawnLines", "-"),
                       killed_gl_facets.get("destroyLines", "-"),
                       len(killed_gl_facets.get("unbalanced", []) or [])))
        # The flight census is triage-only on a killed attempt, for the same reason.
        detail["flightCensus"] = _flight_census_unjudged(
            expectations, ghostlife_log_text, flightcensus.STATUS_REPORT, "killed-triage-only")
        logger.info("Verify", "verify flightCensus status=REPORT (killed-triage-only) %s"
                    % _flight_census_summary(detail["flightCensus"]["observed"]))
        # The career-compare row reads named saves out of the produced save folder;
        # a killed attempt may have written none of them, or half of one.
        detail["careerCompare"] = _career_compare_skipped(
            expectations, "killed" if careercmp.declared_career_compare_block(expectations)
            is not None else "no-block-declared")
        # The soak row judges the cycle probes of a run that finished; a killed attempt
        # stopped somewhere inside the series.
        detail["soak"] = _soak_skipped(
            expectations, "killed" if soakcheck.declared_soak_block(expectations)
            is not None else "no-block-declared")
        # The ledger-oracle verifier is SKIPPED on any KILLED attempt: a torn save is
        # never ground truth (design edge 11), regardless of whether it was declared.
        ledger_active_killed = (expectations.get("ledger") is not None
                                or expectations.get("world") is not None)
        detail["ledgerOracle"] = {"status": "SKIPPED",
                                  "reason": "killed" if ledger_active_killed else "no-ledger-block-declared"}
        # Multiplayer T-38: a torn save is never ground truth, so the leak scan is
        # SKIPPED on a killed attempt (KILLED precedes every verifier flag anyway).
        if hlib.spec_race_fixture(spec) is not None:
            detail["raceParse"] = _race_parse_skipped_row(expectations, "killed")
        detail["subprocessRetry"] = subprocess_retries
        return {"driver": driver_facts, "verifiers": verifiers, "detail": detail,
                "recordingCount": None}

    # Non-killed: run the full chain, short-circuiting after the first hard fail
    # (but always keeping batch + results as triage context).
    short_circuited = False

    # 3. Offline analyzer over the produced save, Forbid (fresh-save gate).
    #
    # The row's MODE comes from the spec: GATING by default (every committed spec
    # but the two GUI-census lanes), REPORT-ONLY when `[expectations.analyzer]`
    # declares `gating = false`. A report-only row still RUNS the analyzer and still
    # records its classified verdict - it simply neither short-circuits the chain
    # nor reaches classify_verdict, so every LATER verifier evaluates. See
    # hlib.evaluate_analyzer_row for why the alternative (an `[expectedFail]`
    # analyzer quarantine) silently deletes the rest of the chain.
    #
    # The declaration demotes FINDINGS ONLY: an analyzer INVALID (analyzer-error /
    # tooling / fixture-*) stays a verdict and still short-circuits, because it is a
    # statement about the analyzer RUN rather than about the host's recordings
    # (hlib.analyzer_report_only_covers). `row.gating` is therefore "this row
    # ACTED", not "the spec asked for gating", which is what the two branches below
    # split on.
    analyzer_verdict = None
    analyzer_gating = hlib.analyzer_gating(expectations)
    # Row 4's log validation is started NOW, beside the analyzer, when both run
    # -NoBuild (hlib.verifiers_may_overlap). It is SPECULATIVE: its log lines are
    # buffered and replayed at row 4's own position, and its result is used only if
    # the chain reaches row 4, so the verdict, the report rows, the subprocess-retry
    # record order and the log order are all exactly the sequential chain's. On a
    # short-circuit it is joined and discarded.
    lv_profile = hlib.select_logvalidate_profile(hlib.spec_expects_live_recording_in_last_boot(spec), False,
                                                 hlib.spec_recording_ends_in_background(spec))
    lv_background = None
    if driver_valid and hlib.verifiers_may_overlap(getattr(runtime, "tests_prebuilt", False)):
        lv_background = _BackgroundVerifier(
            "logValidate",
            lambda lg: _run_log_validate_retrying(
                runtime, log_path, lv_profile.suppress_recording_rules, lg,
                lv_profile.suppress_recording_stop_rule))
    analyzer_wall = None
    if driver_valid:
        t_analyzer = time.monotonic()
        analyzer_raw, analyzer_detail, analyzer_retry = _run_analyzer_retrying(
            save_dir, runtime, logger)
        analyzer_wall = time.monotonic() - t_analyzer
        row = hlib.evaluate_analyzer_row(analyzer_raw, analyzer_gating)
        analyzer_verdict = row.verdict
        analyzer_detail["gating"] = row.gating
        if not row.gating:
            # The classified verdict stays in the row (`verdictStatus` / `subkind` /
            # `topRule` / `red` are already in analyzer_detail) so a reader still sees
            # WHAT the analyzer found; only `status` says it was not judged on.
            analyzer_detail["verdictStatus"] = analyzer_detail.get("status")
            analyzer_detail["status"] = row.status
            logger.warn("Verify",
                        "verify analyzer status=REPORT (gating=false, declared by "
                        "[expectations.analyzer]) verdictStatus=%s red=%s subkind=%s "
                        "topRule=%s failNonBaselined=%s - RECORDED, NOT GATING, and the "
                        "chain is NOT short-circuited"
                        % (analyzer_detail.get("verdictStatus"),
                           analyzer_detail.get("red"),
                           analyzer_detail.get("subkind"),
                           analyzer_detail.get("topRule"),
                           analyzer_detail.get("failNonBaselined")))
        elif not analyzer_gating:
            # Declared report-only, and the row acted anyway: the carve-out fired.
            # Named on its own line because the operator who wrote `gating = false`
            # will otherwise read an INVALID on this lane as the declaration failing
            # to take effect.
            logger.warn("Verify",
                        "verify analyzer status=%s subkind=%s - the spec declares "
                        "gating=false, which demotes FINDINGS ONLY; an analyzer "
                        "INVALID is a statement about the analyzer RUN and stays a "
                        "verdict (hlib.analyzer_report_only_covers)"
                        % (row.status, analyzer_detail.get("subkind")))
        detail["analyzer"] = analyzer_detail
        if analyzer_retry is not None:
            subprocess_retries.append(analyzer_retry)
        if row.short_circuit:
            short_circuited = True
    else:
        # N6: even on a terminal driver-INVALID, run the analyzer ONCE triage-only
        # (non-verdict) for the record, then let the driver flags drive the verdict.
        # NIT 3: NO subprocess retry here -- a triage-only analyzer over an already-
        # INVALID driver save is non-verdict, so re-running a wedged subprocess is
        # pure waste (call _run_analyzer directly, not the retrying wrapper).
        _, analyzer_detail = _run_analyzer(save_dir, runtime, logger, triage_only=True)
        analyzer_detail["gating"] = analyzer_gating
        detail["analyzer"] = analyzer_detail
    # `analyzer_verdict` is already None on the triage path AND on a report-only row
    # (evaluate_analyzer_row drops it there), so this stays the single feed into
    # classify_verdict.
    verifiers["analyzer"] = analyzer_verdict if driver_valid else None

    # 4. Log validation + LogContract.
    if driver_valid and not short_circuited:
        prof = lv_profile
        no_rec = prof.suppress_recording_rules
        if lv_background is not None:
            lv, lv_retry = lv_background.join(logger)
            lv_wall = lv_background.wall
        else:
            t_lv = time.monotonic()
            lv, lv_retry = _run_log_validate_retrying(runtime, log_path, no_rec, logger,
                                                      prof.suppress_recording_stop_rule)
            lv_wall = time.monotonic() - t_lv
        logger.info("Verify", "verify timing analyzer=%.1fs logValidate=%.1fs mode=%s"
                    % (analyzer_wall or 0.0, lv_wall or 0.0,
                       "concurrent" if lv_background is not None else "sequential"))
        if lv_retry is not None:
            subprocess_retries.append(lv_retry)
        if lv.timed_out:
            verifiers["tooling_invalid"] = True
            verifiers["tooling_subkind"] = "tooling"
            detail["logValidate"] = {"status": "INVALID", "subkind": "tooling",
                                     "reason": "subprocess timed out"}
        else:
            failed = not lv.ok
            verifiers["log_validate_failed"] = failed
            detail["logValidate"] = {"status": "FAIL" if failed else "PASS",
                                     "recRulesSuppressed": prof.suppress_recording_rules,
                                     "recStopSuppressed": prof.suppress_recording_stop_rule,
                                     "killedRunMode": False}
            if failed:
                short_circuited = True
        logger.info("Verify", "verify logValidate status=%s recRulesSuppressed=%s recStopSuppressed=%s killedRunMode=False"
                    % (detail["logValidate"]["status"], prof.suppress_recording_rules,
                       prof.suppress_recording_stop_rule))
    else:
        detail.setdefault("logValidate", {"status": "SKIPPED", "reason": "short-circuit"})
        if lv_background is not None:
            # The chain stopped before row 4: the speculative run is waited out (no
            # orphaned dotnet process outlives the chain) and dropped, buffered log
            # lines included, so the record reads exactly as a sequential chain's. A
            # raise is dropped too: the sequential chain would never have made the call.
            try:
                lv_background.join(None)
            except Exception:  # noqa: BLE001 - discarded speculative run
                pass
            logger.verbose("Verify", "verify timing logValidate ran concurrently "
                                     "wall=%.1fs; result discarded (chain short-circuited "
                                     "before row 4)" % (lv_background.wall or 0.0))

    # 5. Results parse (always parsed for triage; drives verdict when reachable).
    results_failures = _parse_results(instance_dir)
    # The results file keeps the last status per test per scene, so the cross-check
    # reads the count it can corroborate; a repeated batch's earlier failures still
    # gate through batch_failed below.
    results_mismatch = (batch_present and batch_results_comparable_failed is not None
                        and results_failures != batch_results_comparable_failed)
    if driver_valid and not short_circuited:
        results_failed = results_failures > 0 or bool(batch_present and batch_failed)
        verifiers["results_failed"] = results_failed
        verifiers["results_mismatch"] = results_mismatch
        detail["testResults"] = {"status": "FAIL" if (results_failed or results_mismatch) else "PASS",
                                 "failures": results_failures, "batchFailed": batch_failed}
        if results_failed or results_mismatch:
            short_circuited = True
    else:
        detail["testResults"] = {"status": "SKIPPED", "failures": results_failures,
                                 "reason": "short-circuit-or-invalid-driver"}

    # 6. Anomaly sweep.
    if driver_valid and not short_circuited:
        allowed = expectations.get("allowedAnomalies", []) or []
        hits = grep_anomaly_tokens(log_text)
        # Per-token RAISE COUNTS: the input the `{ token, maxCount }` budget form
        # needs. Recorded unconditionally (even with no budget declared) so an
        # operator sizing a future ceiling reads the number off a green run instead
        # of guessing it.
        hit_counts = hlib.count_anomaly_tokens(log_text)
        unallowed = hlib.evaluate_anomaly_sweep(hits, allowed, hit_counts)
        # REPORT-ONLY: anomaly reasons the mod raised that the harness token set
        # does not carry, so the known ANOMALY_TOKENS drift is visible per-run
        # rather than a silent fail-open. Never affects the verdict.
        unlisted = hlib.unlisted_anomaly_reasons(log_text)
        verifiers["anomaly_hit"] = bool(unallowed)
        detail["anomalySweep"] = {"status": "FAIL" if unallowed else "PASS",
                                  "hits": unallowed, "allowed": list(allowed),
                                  "hitCounts": hit_counts,
                                  "unlistedReasons": unlisted}
        if unallowed:
            short_circuited = True
        logger.info("Verify", "verify anomalySweep status=%s hits=%s counts=%s"
                    % (detail["anomalySweep"]["status"], unallowed, hit_counts))
        if unlisted:
            logger.warn("Verify", "anomalySweep saw %d raise(s) with reason(s) NOT in the "
                                  "harness token set (REPORT-ONLY, not gating): %s"
                        % (len(unlisted), unlisted))
    else:
        detail.setdefault("anomalySweep", {"status": "SKIPPED", "reason": "short-circuit"})

    # 6b. Raw Unity exception scan. REPORT-ONLY unless the scenario declares
    # [expectations.unityExceptions] (armed on the 14-spec allowlist pinned by
    # UnityExceptionScanTests since 2026-08-04), mirroring how
    # anomalySweep.unlistedReasons surfaces a blind spot without moving a verdict.
    # It exists because NOTHING else in the chain reads a line Parsek did not write:
    # the forbidden tokens are all `[Parsek]`-shaped and validate-ksp-log parses only
    # `[Parsek]` lines, so a NullReferenceException storm has always passed silently.
    if driver_valid and not short_circuited:
        # One walk of the log yields both the per-pattern counts and the stack figures
        # (parsekFrames / afterQuit); the two ceilings are independent keys.
        ue_stacks = hlib.scan_unity_exception_stacks(log_text)
        ue = hlib.evaluate_unity_exceptions(
            ue_stacks.counts,
            expectations.get(hlib.UNITY_EXCEPTIONS_BLOCK),
            ue_stacks)
        verifiers["unity_exceptions_over_budget"] = (ue.status == "FAIL")
        detail["unityExceptions"] = {"status": ue.status, "gating": ue.gating,
                                     "total": ue.total, "counts": dict(ue.counts),
                                     "maxTotal": ue.max_total,
                                     "mismatches": list(ue.mismatches),
                                     "parsekFrames": ue.parsek_frames,
                                     "afterQuit": ue.after_quit,
                                     "afterQuitFrameless": ue.after_quit_frameless,
                                     "knownThirdParty": ue.known_third_party,
                                     "knownThirdPartySites": dict(ue.known_third_party_sites),
                                     "quitMarkerSeen": ue_stacks.quit_marker_seen,
                                     "uncountedExceptions": ue_stacks.uncounted,
                                     "parsekFrameSites": dict(ue.parsek_frame_sites),
                                     "maxParsekFrames": ue.max_parsek_frames,
                                     "parsekThrowSite": ue.parsek_throw_site,
                                     "parsekCaller": ue.parsek_caller,
                                     "parsekThrowSiteSites": dict(ue.parsek_throw_site_sites),
                                     "maxParsekThrowSite": ue.max_parsek_throw_site}
        if ue.status == "FAIL":
            short_circuited = True
        logger.info("Verify", "verify unityExceptions status=%s gating=%s total=%d counts=%s "
                              "parsekFrames=%d parsekThrowSite=%d parsekCaller=%d afterQuit=%d "
                              "afterQuitFrameless=%d knownThirdParty=%d%s"
                    % (ue.status, ue.gating, ue.total, dict(ue.counts), ue.parsek_frames,
                       ue.parsek_throw_site, ue.parsek_caller, ue.after_quit,
                       ue.after_quit_frameless or 0, ue.known_third_party or 0,
                       (" %s" % dict(ue.known_third_party_sites))
                       if ue.known_third_party_sites else ""))
        if ue.total and ue.max_total is None:
            logger.warn("Verify", "unityExceptions saw %d raw Unity exception line(s) "
                                  "(REPORT-ONLY, not gating; arm with "
                                  "[expectations.unityExceptions] maxTotal = N): %s"
                        % (ue.total, dict(ue.counts)))
        if ue.parsek_frames and ue.max_parsek_frames is None:
            logger.warn("Verify", "unityExceptions saw %d exception(s) with a Parsek frame on "
                                  "the stack, %d of them at the throw site (REPORT-ONLY, not "
                                  "gating; arm with [expectations.unityExceptions] "
                                  "maxParsekFrames = 0 or maxParsekThrowSite = 0): %s"
                        % (ue.parsek_frames, ue.parsek_throw_site,
                           dict(ue.parsek_frame_sites)))
    else:
        detail.setdefault("unityExceptions",
                          {"status": "SKIPPED", "reason": "short-circuit"})

    # 7. Expectations manifest.
    recording_count = count_recordings(save_dir)
    if driver_valid and not short_circuited:
        exp = hlib.evaluate_expectations(expectations, recording_count, log_text)
        verifiers["expectation_mismatch"] = (exp.status != "PASS")
        detail["expectations"] = {"status": exp.status, "mismatches": list(exp.mismatches),
                                  "reserved": list(exp.reserved),
                                  "observed": dict(exp.observed)}
        logger.info("Verify", "verify expectations status=%s mismatches=%d"
                    % (exp.status, len(exp.mismatches)))
    else:
        # The MEASURED facets ride the SKIPPED branch TOO. The whole point of
        # `observed` is that a green run's numbers survive into
        # results/<runId>.json instead of dying with the transient save -- and a
        # run that short-circuited or came back driver-INVALID is exactly the
        # run whose recording count an operator most wants (did the save have
        # ANY recordings? did a killed run get partway?). recording_count is
        # already computed above; recording it costs nothing and omitting it
        # made the number absent precisely where it was needed.
        detail.setdefault("expectations",
                          {"status": "SKIPPED", "reason": "short-circuit",
                           "observed": hlib.observed_expectation_facets(
                               recording_count)})

    # 7b. Save-parse structural verifier (M-C2 / R9). Parses the produced save's
    # ParsekScenario SCENARIO surfaces (RECORDING_TREE topology, supersede rows,
    # tombstones, rewind points) and evaluates [expectations.rewind] +
    # [expectations.recordings.structure] + [expectations.recordings.points].
    # REPORT-ONLY by default (VERDICT
    # NEUTRALITY: S4.1 already declares a rewind block, so a gating default would
    # move a committed nightly's verdict with no live run to prove the readings);
    # a block opts in with gating = true - declared by exactly ONE committed
    # spec, S4.1-rewind-merge, armed 2026-07-31 after its report-only reading run
    # (guarded by an ALLOWLIST test-suite sweep, so a second declarer still reds).
    # This branch CAN move that scenario's verdict; it moves no other spec's.
    # Like the ledger oracle it runs independent
    # of the later-verifier short-circuit (a structural read of the save is its
    # own triage signal), but only over a driver-VALID save (a driver-INVALID
    # save is deliberately incomplete, not ground truth - the facets are still
    # recorded for triage, the row stays SKIPPED).
    snapshot = read_save_structure(save_dir)
    sp_parsed = None if snapshot is None else bool(snapshot.parsed)
    sp_error = "missing persistent.sfs" if snapshot is None else snapshot.error
    sp_found = None if (snapshot is None or not snapshot.parsed) else snapshot.scenario_found
    if not driver_valid:
        detail["saveParse"] = {
            "status": "SKIPPED", "reason": "driver-invalid", "gating": False,
            "blocks": [], "armedBlocks": [], "mismatches": [],
            "observed": saveparse.observed_structure_facets(snapshot),
            "parsed": sp_parsed, "parseError": sp_error, "scenarioFound": sp_found}
        logger.info("Verify", "verify saveParse status=SKIPPED reason=driver-invalid")
    else:
        sampling_input = None
        declared_sp = saveparse.declared_structure_blocks(expectations)
        if "recordings.sampling" in declared_sp or "recordings.endings" in declared_sp:
            # The endings block reads the same `.prec.txt` mirrors.
            sampling_input = read_sampling_input(save_dir, log_text)
        sp = saveparse.evaluate_save_structure(expectations, snapshot, sampling_input)
        if sp.gating:
            verifiers["save_structure_mismatch"] = (sp.status == saveparse.STATUS_FAIL)
        detail["saveParse"] = {
            "status": sp.status, "reason": "", "gating": sp.gating,
            "blocks": list(sp.blocks), "armedBlocks": list(sp.armed_blocks),
            "mismatches": list(sp.mismatches), "observed": dict(sp.observed),
            # The verdict-driving subset; an [expectedFail] subkind="save-structure"
            # per-token signature is compared against exactly this list.
            "armedMismatches": list(sp.armed_mismatches),
            "parsed": sp_parsed, "parseError": sp_error,
            "scenarioFound": sp.scenario_found,
        }
        rewind_obs = (sp.observed.get("rewind") or {})
        # Gate 12: the recorded-POINTS distribution rides the SAME line. It is
        # recorded unconditionally (no block needed), so an operator sizing a
        # first window can read it straight off a green run's console output
        # instead of digging the number out of results/<runId>.json.
        points_obs = ((sp.observed.get("recordings") or {}).get("points") or {})
        # The SUPPLY-ROUTE facets ride the same line for the same reason: a route
        # lane sizing its first window reads them off the console instead of
        # digging in results/<runId>.json, and `routeCodecRejects` is the one
        # number that says the save carries a route the game will DROP on load.
        routes_obs = (sp.observed.get("routes") or {})
        logger.info("Verify", "verify saveParse status=%s gating=%s blocks=%s armed=%s "
                              "scenarioFound=%s supersedeRows=%s tombstones=%s "
                              "rewindPoints=%s pointsTotal=%s pointsLargest=%s "
                              "pointsSmallest=%s pointsUnparsed=%s routes=%s "
                              "routeStatuses=%s routeCodecRejects=%s mismatches=%d"
                    % (sp.status, sp.gating, list(sp.blocks) or "-",
                       list(sp.armed_blocks) or "-", sp.scenario_found,
                       rewind_obs.get("supersedeRows", "-"),
                       rewind_obs.get("tombstones", "-"),
                       rewind_obs.get("rewindPoints", "-"),
                       points_obs.get("total", "-"),
                       points_obs.get("largest", "-"),
                       points_obs.get("smallest", "-"),
                       points_obs.get("unparsed", "-"),
                       routes_obs.get("count", "-"),
                       routes_obs.get("statuses", "-"),
                       routes_obs.get("codecRejects", "-"), len(sp.mismatches)))
        # The remove-Parsek-safely facet (measured-only, gates nothing): printed
        # only when the save carries something stock cannot read.
        stock_obs = (sp.observed.get("stockLoad") or {})
        if stock_obs.get("findings"):
            logger.info("Verify", "verify saveParse stockLoad findings=%s kinds=%s first=%s"
                        % (stock_obs.get("findings"), stock_obs.get("kinds"),
                           stock_obs.get("first")))
        report_only = [m for m in sp.mismatches if m not in sp.armed_mismatches]
        sampling_obs = ((sp.observed.get("recordings") or {}).get("sampling") or {})
        if sampling_obs:
            phys = sampling_obs.get(samplingq.CLASS_PHYS) or {}
            norm = sampling_obs.get(samplingq.CLASS_NORMAL) or {}
            logger.info("Verify", "verify saveParse sampling density=%s sections=%s "
                                  "totals=%s 1x(gaps=%s p50=%s max=%s) phys(gaps=%s p50=%s "
                                  "max=%s triggered=%s maxRate=%s) warpCloseLines=%s "
                                  "missingMirrors=%s findings=%s"
                        % (sampling_obs.get("density"), sampling_obs.get("sectionsInScope"),
                           sampling_obs.get("totals"), norm.get("gaps"), norm.get("p50Gap"),
                           norm.get("maxGap"), phys.get("gaps"), phys.get("p50Gap"),
                           phys.get("maxGap"), phys.get("triggered"), phys.get("maxRate"),
                           sampling_obs.get("warpCloseLines"),
                           sampling_obs.get("missingMirrors"),
                           sampling_obs.get("findings") or "-"))
        if report_only:
            logger.warn("Verify", "saveParse recorded %d report-only mismatch(es) "
                                  "(not gating; arm with gating = true inside the "
                                  "declared block after reading report-only runs): %s"
                        % (len(report_only), report_only))

    # 7c. Render-composition verifier (M-A7). Parses the produced
    # parsek-render-manifest.txt off the KSP root and evaluates
    # [expectations.renderComposition]. REPORT-ONLY by default and by intent: the
    # row ships with NO committed spec arming it (guarded by the
    # RENDERCOMPOSE_ARMED_SPECS sweep in test_hlib.py), so landing it cannot move
    # any nightly's verdict; arming is a per-scenario operator decision taken only
    # after a report-only reading run whose facets match the declared windows.
    # Like the saveParse row above it runs independent of the later-verifier
    # short-circuit (a composition read is its own triage signal) but only over a
    # driver-VALID run - a driver-INVALID run never got the render moment the
    # manifest describes, so the row stays SKIPPED with the facets still recorded.
    # The manifest is read UNCONDITIONALLY (not only when a block is declared):
    # PARSEK_RENDER_MANIFEST is set at launch iff the block was declared, so an
    # undeclared spec simply finds no file and reports the absence, while a stale
    # manifest from a previous run stays visible in the facets rather than being
    # silently skipped.
    rc_snapshot = read_render_manifest(instance_dir)
    rc_parsed = None if rc_snapshot is None else bool(rc_snapshot.parsed)
    rc_error = ("missing %s" % RENDER_MANIFEST_FILENAME) if rc_snapshot is None \
        else rc_snapshot.error
    if not driver_valid:
        detail["renderCompose"] = {
            "status": "SKIPPED", "reason": "driver-invalid", "gating": False,
            "blocks": [], "armedBlocks": [], "mismatches": [],
            # Recorded on the SKIPPED path too: a driver-INVALID control flight
            # still has to say which assertion it was carrying, otherwise the
            # retry is flown blind.
            "declared": rendercompose.declared_composition_block(expectations),
            "observed": rendercompose.observed_composition_facets(rc_snapshot),
            "parsed": rc_parsed, "parseError": rc_error,
            "findings": [], "unevaluable": {}}
        logger.info("Verify", "verify renderCompose status=SKIPPED reason=driver-invalid")
    else:
        rc = rendercompose.evaluate_render_composition(expectations, rc_snapshot)
        if rc.gating:
            verifiers["render_composition_mismatch"] = (
                rc.status == rendercompose.STATUS_FAIL)
        rc_facets = (rc.observed.get(rendercompose.RENDER_COMPOSITION_BLOCK) or {})
        detail["renderCompose"] = {
            "status": rc.status, "reason": "", "gating": rc.gating,
            "blocks": list(rc.blocks), "armedBlocks": list(rc.armed_blocks),
            # `declared` is the block's KEY/VALUES as evaluated, not just its
            # name. A negative-control flight has to be able to say what it
            # asserted from its OWN artifacts: run `2026-08-25_1811` armed a
            # control by substring-replacing the spec's `warpBuckets` line, the
            # replace hit a rationale COMMENT that quotes the same literal ahead
            # of the real key, and the flight silently evaluated the uninverted
            # block - a question that took an offline replay across five module
            # versions to settle because nothing on disk recorded the block.
            "declared": rc.declared,
            "mismatches": list(rc.mismatches), "observed": dict(rc.observed),
            "parsed": rc_parsed, "parseError": rc_error,
            "findings": [{"ruleId": f.rule_id, "level": f.level, "target": f.target,
                          "message": f.message, "citedContract": f.cited_contract}
                         for f in rc.findings],
            "unevaluable": dict(rc.unevaluable),
        }
        finding_levels = {lvl: sum(1 for f in rc.findings if f.level == lvl)
                          for lvl in rendercompose.LEVELS}
        logger.info("Verify", "verify renderCompose status=%s gating=%s blocks=%s armed=%s "
                              "parsed=%s dwells=%s cycles=%s unevaluable=%s "
                              "findings=%s mismatches=%d declared=%s"
                    % (rc.status, rc.gating, list(rc.blocks) or "-",
                       list(rc.armed_blocks) or "-", rc_parsed,
                       rc_facets.get("dwells", "-"), rc_facets.get("cycles", "-"),
                       rc_facets.get("unevaluable", "-"), finding_levels,
                       len(rc.mismatches),
                       # The evaluated assertion, in the LOG as well as the JSON:
                       # the harness log is what an operator reads first, and the
                       # one thing this incident proved missing was a line that
                       # says which block the run was actually carrying.
                       rc.declared if rc.declared is not None else "-"))
        rc_report_only = [m for m in rc.mismatches if m not in rc.armed_mismatches]
        if rc_report_only:
            logger.warn("Verify", "renderCompose recorded %d report-only mismatch(es) "
                                  "(not gating; arm with gating = true inside the "
                                  "declared block after reading report-only runs): %s"
                        % (len(rc_report_only), rc_report_only))

    # 7d. Ghost-lifecycle verifier. Scans the COLLECTED KSP.log for the
    # GhostRenderTrace flight-scene mesh spawn/destroy events
    # (`phase=MeshSpawned` / `phase=MeshDestroyed`) and evaluates
    # [expectations.ghostLifecycle]. It reads `log_text`, which this function
    # already holds for the logContracts / anomaly / unityExceptions rows, so the
    # row costs no second read of a multi-hundred-megabyte file.
    #
    # REPORT-ONLY by default and by intent: the row ships with NO committed spec
    # arming it (guarded by the GHOSTLIFE_ARMED_SPECS sweep in test_hlib.py), so
    # landing it cannot move any nightly's verdict; arming is a per-scenario
    # operator decision taken only after a report-only reading run whose facets
    # match the declared windows.
    #
    # WHY IT EXISTS BESIDE renderCompose rather than inside it: that row reads the
    # MAP pipeline's manifest, and the flight-scene mesh is a different surface
    # with a different failure mode. A change that stopped spawning ghost meshes
    # flies green past every other row - the recordings still exist, still carry
    # points, and the save topology is unchanged.
    #
    # The scan runs UNCONDITIONALLY (not only when a block is declared), the
    # renderCompose convention: the facets are how a lane earns its first honest
    # window off a green report-only run. Gated on driver_valid for the saveParse
    # / renderCompose reason - a driver-INVALID run never got the playback moment
    # these lines describe, so the row stays SKIPPED with the facets recorded.
    gl_snapshot = ghostlife.parse_ghost_lifecycle(ghostlife_log_text)
    if not driver_valid:
        detail["ghostLifecycle"] = {
            "status": "SKIPPED", "reason": "driver-invalid", "gating": False,
            # `blocks` mirrors what the spec DECLARED here (unlike the evaluated
            # path, where it is what the evaluator judged): a SKIPPED row must
            # not read "carried no assertion" while its own `declared` says
            # otherwise.
            "blocks": list(ghostlife.declared_ghost_lifecycle_blocks(expectations)),
            "armedBlocks": [], "mismatches": [],
            # Recorded on the SKIPPED path too: a driver-INVALID control flight
            # still has to say which assertion it was carrying.
            "declared": ghostlife.declared_ghost_lifecycle_block(expectations),
            "observed": ghostlife.observed_ghost_lifecycle_facets(gl_snapshot),
            "parsed": gl_snapshot.parsed, "parseError": gl_snapshot.error}
        logger.info("Verify", "verify ghostLifecycle status=SKIPPED reason=driver-invalid")
    else:
        gl = ghostlife.evaluate_ghost_lifecycle(expectations, gl_snapshot)
        if gl.gating:
            verifiers["ghost_lifecycle_mismatch"] = (
                gl.status == ghostlife.STATUS_FAIL)
        gl_facets = (gl.observed.get(ghostlife.GHOST_LIFECYCLE_BLOCK) or {})
        detail["ghostLifecycle"] = {
            "status": gl.status, "reason": "", "gating": gl.gating,
            "blocks": list(gl.blocks), "armedBlocks": list(gl.armed_blocks),
            "declared": gl.declared,
            "mismatches": list(gl.mismatches), "observed": dict(gl.observed),
            "parsed": gl.parsed, "parseError": gl.parse_error,
        }
        logger.info("Verify", "verify ghostLifecycle status=%s gating=%s blocks=%s armed=%s "
                              "spawned=%s spawnLines=%s destroyLines=%s "
                              "unbalanced=%s malformed=%s reasons=%s mismatches=%d "
                              "declared=%s"
                    % (gl.status, gl.gating, list(gl.blocks) or "-",
                       list(gl.armed_blocks) or "-",
                       gl_facets.get("spawned", "-"),
                       gl_facets.get("spawnLines", "-"),
                       gl_facets.get("destroyLines", "-"),
                       len(gl_facets.get("unbalanced", []) or []),
                       gl_facets.get("malformed", "-"),
                       gl_facets.get("destroyedReasons", "-"),
                       len(gl.mismatches),
                       gl.declared if gl.declared is not None else "-"))
        gl_report_only = [m for m in gl.mismatches if m not in gl.armed_mismatches]
        if gl_report_only:
            logger.warn("Verify", "ghostLifecycle recorded %d report-only mismatch(es) "
                                  "(not gating; arm with gating = true inside the "
                                  "declared block after reading report-only runs): %s"
                        % (len(gl_report_only), gl_report_only))

    # 7d2. Flight-scene ghost census: the [GhostCensus] lines (what should be drawn beside
    # what is) against [expectations.flightCensus]. Same rules as 7d: read off the log text
    # already in hand, facets always recorded, REPORT-ONLY unless the block is armed.
    if not driver_valid:
        detail["flightCensus"] = _flight_census_unjudged(
            expectations, ghostlife_log_text, "SKIPPED", "driver-invalid")
        logger.info("Verify", "verify flightCensus status=SKIPPED reason=driver-invalid")
    else:
        fc = flightcensus.evaluate_flight_census(
            expectations, flightcensus.parse_flight_census(ghostlife_log_text))
        if fc.gating:
            verifiers["flight_census_mismatch"] = fc.status == flightcensus.STATUS_FAIL
        detail["flightCensus"] = {
            "status": fc.status, "reason": "", "gating": fc.gating, "declared": fc.declared,
            "mismatches": list(fc.mismatches), "observed": fc.observed,
            "parsed": fc.parsed, "parseError": fc.parse_error}
        logger.info("Verify", "verify flightCensus status=%s gating=%s %s mismatches=%d "
                              "declared=%s"
                    % (fc.status, fc.gating, _flight_census_summary(fc.observed),
                       len(fc.mismatches), fc.declared if fc.declared is not None else "-"))
        if fc.mismatches and not fc.gating:
            logger.warn("Verify", "flightCensus recorded %d report-only mismatch(es): %s"
                        % (len(fc.mismatches), list(fc.mismatches)))

    # 7e. Part ghost parity verifier (docs/dev/design-part-ghost-parity.md sections 6
    # and 10). Active iff the spec drives a PartParitySweep step; judges the sweep
    # directories the harvest leg moved into results/<runId>_partparity/ IN PLACE
    # (never through the pipelined private copy) and writes partparity-verdicts.json
    # beside each. Four gates from the start, armed or not, each a terminal INVALID
    # ahead of the contract verifiers: a host the C# integrity guard found damaged,
    # which stopped the sweep (parity-host-damaged, ranked first), a control not `ok`
    # (parity-controls), a Python
    # recompute of the shape measures that disagrees with the C# sidecar
    # (parity-instrument), a sweep that did not finish or left a planned case without
    # a complete sidecar or a recorded setup fault (parity-incomplete). The part
    # verdicts are REPORT-ONLY until the spec declares [expectations.partParity]
    # gating = true (the PARTPARITY_ARMED_SPECS sweep in test_hlib.py); armed, a failing
    # part case reds PARSEK-FAIL(part-parity). Over a driver-INVALID run the row is
    # evaluated for triage and gates nothing (the driver's own INVALID names the run).
    pp_row = evaluate_part_parity(spec, run_id or "", drive.part_parity_harvest, logger) \
        if partparity.sweep_labels(spec) else None
    if pp_row is not None:
        pp_detail = partparity.detail_record(pp_row)
        pp_detail["harvest"] = drive.part_parity_harvest
        if not driver_valid:
            pp_detail["reason"] = "driver-invalid-triage-only"
        else:
            if pp_row.status == partparity.STATUS_INVALID:
                verifiers["part_parity_invalid"] = True
                verifiers["part_parity_subkind"] = pp_row.invalid_subkind
                verifiers["part_parity_reason"] = "; ".join(
                    p for s_ in pp_row.sweeps for p in s_.problems[:2]) or pp_row.invalid_subkind
            elif pp_row.gating:
                verifiers["part_parity_mismatch"] = (pp_row.status == partparity.STATUS_FAIL)
        detail["partParity"] = pp_detail
        logger.info("Verify", "verify partParity %s%s"
                    % (partparity.format_summary(pp_row),
                       "" if driver_valid else " (driver-invalid, triage only)"))
        for s_ in pp_row.sweeps:
            for problem in s_.problems:
                logger.warn("Verify", "partParity label=%s %s" % (s_.label, problem))

    # 7f. Career-compare verifier (careercmp.py). Active iff the spec declares
    # [expectations.careerCompare]: the lane saved a REFERENCE save, rewound,
    # fast-forwarded back to the same UT and saved CANDIDATE saves, all in the
    # produced save folder; each declared pair is diffed facet by facet. REPORT-ONLY
    # unless the block arms gating = true (the CAREERCMP_ARMED_SPECS roster in
    # test_hlib.py). Gated on driver_valid like saveParse: a driver-INVALID run may
    # never have reached the SaveGame steps, so a missing file there says nothing.
    if careercmp.declared_career_compare_block(expectations) is None:
        detail["careerCompare"] = _career_compare_skipped(expectations, "no-block-declared")
    elif not driver_valid:
        detail["careerCompare"] = _career_compare_skipped(expectations, "driver-invalid")
        logger.info("Verify", "verify careerCompare status=SKIPPED reason=driver-invalid")
    else:
        cc = careercmp.evaluate_career_compare(
            expectations, read_career_compare_inputs(save_dir, expectations))
        if cc.gating:
            verifiers["career_compare_mismatch"] = (cc.status == careercmp.STATUS_FAIL)
        detail["careerCompare"] = {
            "status": cc.status, "reason": "", "gating": cc.gating,
            "declared": cc.declared, "pairs": cc.pairs,
            "mismatches": list(cc.mismatches),
            "knownMismatches": list(cc.known_mismatches),
            "knownButClean": list(cc.known_but_clean),
            "comparedMin": dict(cc.compared_min),
        }
        logger.info("Verify", "verify careerCompare status=%s gating=%s pairs=%d "
                              "mismatches=%d known=%d knownButClean=%s compared=%s"
                    % (cc.status, cc.gating, len(cc.pairs), len(cc.mismatches),
                       len(cc.known_mismatches), cc.known_but_clean or "-",
                       cc.compared_min or "-"))
        if cc.mismatches:
            logger.warn("Verify", "careerCompare %s %d mismatch(es)%s: %s"
                        % ("GATING" if cc.gating else "recorded", len(cc.mismatches),
                           "" if cc.gating else " (report-only, not gating)",
                           cc.mismatches))

    # 7g. Leak-soak verifier (soakcheck.py). Active iff the spec declares
    # [expectations.soak]: the lane ran one cycle N times with a MemoryProbe after each,
    # and the row judges the `memprobe` lines in KSP.log (counts stay equal after the
    # warm-up, memory and footprint slopes stay under their limits). REPORT-ONLY unless
    # the block arms gating = true (the SOAK_ARMED_SPECS roster in test_hlib.py). Gated
    # on driver_valid like careerCompare: a driver-INVALID run may have stopped before
    # its last probe, so a missing one there says nothing. The unread log reaches the
    # judge as None (a problem), never as an empty text.
    if soakcheck.declared_soak_block(expectations) is None:
        detail["soak"] = _soak_skipped(expectations, "no-block-declared")
    elif not driver_valid:
        detail["soak"] = _soak_skipped(expectations, "driver-invalid")
        logger.info("Verify", "verify soak status=SKIPPED reason=driver-invalid")
    else:
        sk = soakcheck.evaluate_soak(expectations, ghostlife_log_text)
        if sk.gating:
            verifiers["soak_growth"] = (sk.status == soakcheck.STATUS_FAIL)
        detail["soak"] = {
            "status": sk.status, "reason": "", "gating": sk.gating,
            "declared": sk.declared,
            "probes": [{"cycle": n, "label": label} for n, label in sk.probes],
            "judged": list(sk.judged), "metrics": dict(sk.metrics),
            "problems": list(sk.problems),
        }
        logger.info("Verify", "verify soak %s" % soakcheck.format_summary(sk))
        if sk.problems:
            logger.warn("Verify", "soak %s %d problem(s)%s: %s"
                        % ("GATING" if sk.gating else "recorded", len(sk.problems),
                           "" if sk.gating else " (report-only, not gating)", sk.problems))

    # 7h. raceParse (multiplayer T-38): the leak scan over every save a race lane
    # produced (a rival's id in it) and over its shared folder (anything private in it).
    # Runs only for a spec with [fixture.race] (no row, no flag, no log line
    # otherwise, so no other lane's result JSON changes). Reads the race shared-folder
    # snapshot results/<runId>_race/ (taken at KSP exit, before the next lane stages)
    # and the run save plus each snapshotSaves save under verify_root (the post-quit
    # private copy on the pipelined path), never the live shared folder. Report-only
    # unless [expectations.race] gating = true; armed, a leak reds
    # PARSEK-FAIL(race-isolation) or PARSEK-FAIL(race-folder-leak) and a scan that
    # proved nothing is INVALID(race-parse). The same row holds the structure facets
    # (T-21) over the snapshot and the saves' own mirrors, always measured; armed by
    # [expectations.race.structure] gating = true, a window that does not hold reds
    # PARSEK-FAIL(race-structure).
    if hlib.spec_race_fixture(spec) is not None:
        if not driver_valid:
            detail["raceParse"] = _race_parse_skipped_row(expectations, "driver-invalid")
            logger.info("Verify", "verify raceParse status=SKIPPED reason=driver-invalid")
        else:
            rp = _run_race_parse(spec, save_dir, run_save_name, instance_dir, drive, run_id,
                                 logger)
            detail["raceParse"] = _race_parse_row(rp, drive)
            verifiers.update(raceparse.verdict_flags(rp))

    # 7i. raceBoardOracle (multiplayer T-51): who should hold each first, from stock's own
    # award lines in this log and those handed over with the shared folder, against the
    # board readings the spec names. Runs only for a spec with [expectations.race.board];
    # report-only unless its gating = true, then a wrong board reds PARSEK-FAIL(race-board)
    # and one it cannot judge is INVALID(race-parse).
    race_block = expectations.get(raceparse.RACE_BLOCK)
    if raceboard.board_block(race_block) is not None:
        if not driver_valid:
            detail[raceboard.ROW_NAME] = {"status": "SKIPPED", "reason": "driver-invalid"}
            logger.info("Verify", "verify raceBoardOracle status=SKIPPED reason=driver-invalid")
        else:
            board = raceboard.board_oracle(
                race_block, log_text,
                () if _CTX.race_from is None else _CTX.race_awards)
            detail[raceboard.ROW_NAME] = board.to_dict()
            verifiers.update(raceboard.verdict_flags(board))
            verifiers[raceparse.FLAG_UNEVALUABLE] = \
                verifiers.get(raceparse.FLAG_UNEVALUABLE, False) or board.unevaluable
            logger.info("Verify", "verify raceBoardOracle status=%s gating=%s readings=%s "
                                  "judged=%d awards=%d handed=%d"
                        % (board.status, board.gating, ",".join(board.readings) or "-",
                           board.judged, len(board.awards), len(board.handed)))
            for line in board.errors + board.mismatches:
                logger.warn("Verify", "raceBoardOracle%s: %s"
                            % ("" if board.gating else " (report-only)", line))

    # 7j. raceStats (R9-06): the numbers that every player in the shared folder counted of
    # the own flights, worked out again from those flights, and the record holders that this
    # lane's board named. Runs only for a spec with [expectations.race.stats]; report-only
    # unless its gating = true, then a wrong number, a missing one or another holder reds
    # PARSEK-FAIL(race-stats) and what cannot be judged is INVALID(race-parse).
    if racestats.stats_block(race_block) is not None:
        if not driver_valid:
            detail[racestats.ROW_NAME] = {"status": "SKIPPED", "reason": "driver-invalid"}
            logger.info("Verify", "verify raceStats status=SKIPPED reason=driver-invalid")
        else:
            stats = racestats.evaluate(race_block, _read_race_snapshot(drive, run_id)[0], log_text)
            detail[racestats.ROW_NAME] = stats.to_dict()
            verifiers.update(racestats.verdict_flags(stats))
            verifiers[raceparse.FLAG_UNEVALUABLE] = \
                verifiers.get(raceparse.FLAG_UNEVALUABLE, False) or stats.unevaluable
            logger.info("Verify", "verify raceStats status=%s gating=%s players=%d judged=%d "
                                  "holders=%d unjudged=%s"
                        % (stats.status, stats.gating, stats.players, stats.judged, stats.holders,
                           list(stats.unjudged)))
            for line in stats.errors + stats.mismatches:
                logger.warn("Verify", "raceStats%s: %s"
                            % ("" if stats.gating else " (report-only)", line))

    # 8. Ledger oracle (M-B2). Active iff the scenario declares [expectations.ledger]
    # OR [expectations.world]; else SKIPPED(no-ledger-block-declared), the reserved
    # contract. Runs after the analyzer (verifier 3) produced the .analysis.json
    # careerSave block; independent of the later-verifier short-circuit (a ledger drift
    # is its own signal). Gated on driver_valid: a driver-INVALID save is not ground truth.
    ledger_block = expectations.get("ledger")
    world_block = expectations.get("world")
    if ledger_block is None and world_block is None:
        detail["ledgerOracle"] = {"status": "SKIPPED", "reason": "no-ledger-block-declared"}
    elif not driver_valid:
        detail["ledgerOracle"] = {"status": "SKIPPED", "reason": "driver-invalid"}
        logger.info("Verify", "verify ledgerOracle status=SKIPPED reason=driver-invalid")
    else:
        career_block = _read_career_save_block(save_dir)
        led_detail, ledger_drift, ledger_tooling = _run_ledger_oracle(
            ledger_block, world_block, career_block, seed_capture,
            log_text, run_id or "", logger)
        detail["ledgerOracle"] = led_detail
        if ledger_tooling:
            verifiers["tooling_invalid"] = True
            verifiers["tooling_subkind"] = led_detail.get("subkind", "tooling")
        if ledger_drift:
            verifiers["ledger_drift"] = True

    detail["subprocessRetry"] = subprocess_retries
    return {"driver": driver_facts, "verifiers": verifiers, "detail": detail,
            "recordingCount": recording_count}


# Map the first unmet seam-step outcome to a driver-stage subkind; the decision
# lives in missionverify (shared with the mission mutation checker).
_stage_subkind_for = missionverify.stage_subkind_for


def _driven_category(spec: Dict) -> Optional[str]:
    """The spec's batch SELECTOR, verbatim - not necessarily one category.

    Three shapes reach here and all three are returned unchanged, because the
    selector string is what the seam consumes and what `hlib.resolve_batch_complete`
    is written against: a single category (`"Watch"`), a comma list
    (`"Watch,Unity,Bug289"`, admitted since the 2026-09-07 multi-category
    amendment), and None when the spec owns no batch. `"all"` is a fourth shape the
    seam accepts and `validate_spec` refuses on a batch-owning spec.

    CONSUMERS MUST TREAT THIS AS A SELECTOR. The one consumer today is the
    `batchComplete` verifier row, which passes it to `hlib.resolve_batch_complete`;
    that function tests `is_multi_category_selector` itself and gates a comma list
    on the `category=multi:<n>` AGGREGATE (union failed) after cross-checking the
    aggregate's declared count against the per-category lines, so the row already
    reports `multi=True perCategory=<n>` for such a spec with no change here.
    Anything that ever needs the CATEGORIES rather than the selector must split it
    with `hlib.parse_batch_selector_categories` rather than reading it as one name.
    Nothing else in run.py reads the batch category: the coverage refresh keys off
    `dimensionsCovered`, `hlib.spec_expects_live_recording` reads StartRecording /
    SetSetting steps, `requires_batch` keys off the presence of a BATCH_COMPLETE
    pattern, and the launch env forwards `driver.autorun.tests` verbatim - all four
    are category-blind and therefore already multi-safe.
    """
    driver = spec.get("driver", {}) or {}
    for step in driver.get("steps", []) or []:
        if step.get("cmd") == "RunTests":
            return (step.get("args", {}) or {}).get("category")
    autorun = driver.get("autorun")
    if autorun and autorun.get("tests"):
        return autorun.get("tests")
    return None


def _parse_results(instance_dir: str) -> int:
    path = os.path.join(instance_dir, RESULTS_FILE)
    if not os.path.isfile(path):
        return 0
    try:
        with open(path, "r", encoding="utf-8", errors="replace") as fh:
            return hlib.parse_results_failures(fh.read())
    except OSError:
        return 0


class _BufferedLogger:
    """A HarnessLogger stand-in for a verifier running on a background thread: it
    records calls and replays them later, in order, onto the real logger, so the
    harness log reads exactly as if the verifier had run in its sequential slot."""

    def __init__(self):
        self.entries: List[Tuple[str, str, str]] = []

    def log(self, level, step, message):
        self.entries.append((level, step, message))

    def info(self, step, msg):
        self.log("Info", step, msg)

    def warn(self, step, msg):
        self.log("Warn", step, msg)

    def verbose(self, step, msg):
        self.log("Verbose", step, msg)

    def error(self, step, msg):
        self.log("Error", step, msg)

    def replay(self, logger) -> None:
        for level, step, message in self.entries:
            logger.log(level, step, message)


class _BackgroundVerifier:
    """Run ``fn(buffered_logger)`` on a daemon thread. ``join(logger)`` waits, replays
    the buffered log lines onto ``logger`` (None drops them), re-raises anything the
    call raised, and returns its result. ``wall`` is the call's own duration."""

    def __init__(self, name: str, fn):
        self._buffer = _BufferedLogger()
        self._replayed = False
        self._result = None
        self._error: Optional[BaseException] = None
        self.wall: Optional[float] = None
        self._start = time.monotonic()
        self._thread = threading.Thread(target=self._body, args=(fn,),
                                        name="verifier-%s" % name, daemon=True)
        self._thread.start()

    def _body(self, fn) -> None:
        try:
            self._result = fn(self._buffer)
        except BaseException as exc:  # noqa: BLE001 - re-raised on the caller's thread
            self._error = exc
        finally:
            self.wall = time.monotonic() - self._start

    def join(self, logger):
        self._thread.join()
        if logger is not None and not self._replayed:
            # Flagged first: a join resumed after an interrupt must not replay twice.
            self._replayed = True
            self._buffer.replay(logger)
        if self._error is not None:
            raise self._error
        return self._result

    def alive(self) -> bool:
        return self._thread.is_alive()

    def wait(self, timeout: float) -> None:
        self._thread.join(timeout)


def _run_analyzer(save_dir: str, runtime: Runtime, logger: HarnessLogger,
                  triage_only: bool = False):
    res = runtime.run_analyzer(save_dir, fresh_gate=True, timeout=ANALYZER_TIMEOUT_SECONDS)
    if res.timed_out:
        detail = {"status": "INVALID", "subkind": "tooling", "reason": "analyzer subprocess timed out"}
        logger.warn("Verify", "verify analyzer status=INVALID subkind=tooling: subprocess timed out")
        return (hlib.AnalyzerVerdict("INVALID", "tooling", None) if not triage_only else None), detail
    leaf = os.path.basename(save_dir.rstrip("/\\"))
    analysis_dir = os.path.join(save_dir, "analysis")
    txt_path = os.path.join(analysis_dir, "%s.analysis.txt" % leaf)
    json_path = os.path.join(analysis_dir, "%s.analysis.json" % leaf)
    red = None
    aj = None
    if os.path.isfile(txt_path):
        with open(txt_path, "r", encoding="utf-8", errors="replace") as fh:
            red = hlib.parse_analysis_red_token(fh.read())
    if os.path.isfile(json_path):
        with open(json_path, "r", encoding="utf-8", errors="replace") as fh:
            aj = hlib.parse_analysis_json(fh.read())
    verdict = hlib.classify_analyzer(red, aj)
    detail = {
        "status": verdict.status, "red": red, "subkind": verdict.subkind,
        "failNonBaselined": aj.fail_non_baselined if aj else None,
        "staleNonBaselined": aj.stale_non_baselined if aj else None,
        "topRule": verdict.top_rule,
        "reportTxt": txt_path if os.path.isfile(txt_path) else None,
        "reportJson": json_path if os.path.isfile(json_path) else None,
        "triageOnly": triage_only,
    }
    logger.info("Verify", "verify analyzer status=%s red=%s subkind=%s topRule=%s%s"
                % (verdict.status, red, verdict.subkind, verdict.top_rule,
                   " (triage-only)" if triage_only else ""))
    return verdict, detail


# ---------------------------------------------------------------------------
# Subprocess-scoped retry (M-A5.1). When a verifier that shells out over the
# already-produced run artifacts flakes on a TOOLING fault (a wedged pwsh analyzer,
# a transient log-validate timeout) -- not a Parsek verdict -- re-invoke JUST that
# subprocess ONCE over the SAME artifacts before the whole-attempt retry burns a
# fresh ~10-min KSP boot. The SCOPE decision is pure (hlib.classify_retry_scope);
# the re-invocation is behind the Runtime seam. BOTH attempts' outcomes are logged
# so a subprocess retry never masks nondeterminism.
# ---------------------------------------------------------------------------


def _verifier_with_subprocess_retry(stage, invoke, classify, logger):
    """Run a verifier subprocess (``invoke()``) and, on a subprocess-retryable tooling
    fault, re-run it ONCE over the same artifacts. ``classify(raw)`` -> ``(is_tooling_
    fault, subkind, label)``. Returns ``(raw_result, retry_info)`` where ``retry_info``
    is None when no subprocess retry fired, else a self-contained detail dict
    ``{"stage","retried":True,"attempt1","attempt2","recovered"}`` (M-A5.1 SF1 / NIT 1):
    the durable result JSON records it so a recovered flake is auditable AND the flake
    ledger can accrue it. On a recovery the second (good) result is returned so no
    whole-attempt retry is needed; on a repeat fault the second (still-faulted) result
    is returned and flows through the unchanged INVALID(tooling) -> whole-attempt retry
    taxonomy."""
    raw = invoke()
    tooling, subkind, label = classify(raw)
    scope = hlib.classify_retry_scope(stage, tooling, subkind)
    if scope != hlib.RETRY_SCOPE_SUBPROCESS:
        return raw, None
    logger.warn("Verify", "verify %s subprocess-retry: attempt 1 tooling fault subkind=%s (%s); re-running the SAME subprocess over the same run artifacts, no fresh boot (M-A5.1)"
                % (stage, subkind, label))
    raw2 = invoke()
    tooling2, subkind2, label2 = classify(raw2)
    # Log BOTH attempts' outcomes: a subprocess retry must never mask nondeterminism.
    logger.info("Verify", "verify %s subprocess-retry outcomes: attempt1=%s attempt2=%s"
                % (stage, label, label2))
    recovered = not tooling2
    if recovered:
        logger.info("Verify", "verify %s subprocess-retry RECOVERED on attempt 2 (attempt1 tooling subkind=%s -> attempt2 %s); no whole-attempt retry needed"
                    % (stage, subkind, label2))
    else:
        logger.warn("Verify", "verify %s subprocess-retry: attempt 2 ALSO tooling subkind=%s; deferring to the unchanged whole-attempt retry policy"
                    % (stage, subkind2))
    retry_info = {"stage": stage, "retried": True, "attempt1": label,
                  "attempt2": label2, "recovered": recovered}
    return raw2, retry_info


def _classify_analyzer_outcome(vd_detail):
    """(is_tooling_fault, subkind, label) for an ``_run_analyzer`` return. A tooling
    fault is an analyzer INVALID whose subkind a subprocess retry can address
    (``tooling`` subprocess timeout / ``analyzer-error`` no-gate-token crash). A
    PARSEK-FAIL (RED=1) or a fixture-* INVALID is NOT a tooling fault -> not re-run."""
    _verdict, detail = vd_detail
    status = detail.get("status")
    subkind = detail.get("subkind", "") or ""
    tooling = (status == "INVALID" and subkind in hlib.SUBPROCESS_RETRYABLE_SUBKINDS)
    label = "%s%s" % (status, ("/%s" % subkind if subkind else ""))
    return tooling, subkind, label


def _run_analyzer_retrying(save_dir, runtime, logger):
    """`_run_analyzer` with the M-A5.1 subprocess-scoped retry wrapped around it.
    Returns ``(verdict, detail, retry_info)``; ``retry_info`` is None when no subprocess
    retry fired, else the self-contained subprocessRetry dict the result JSON records.
    Used ONLY on the verdict-driving path -- the triage-only analyzer run (a driver-
    INVALID save is non-verdict) calls ``_run_analyzer`` directly, no retry (NIT 3)."""
    def invoke():
        return _run_analyzer(save_dir, runtime, logger, triage_only=False)
    (verdict, detail), retry_info = _verifier_with_subprocess_retry(
        "analyzer", invoke, _classify_analyzer_outcome, logger)
    return verdict, detail, retry_info


def _run_log_validate_retrying(runtime, log_path, no_rec, logger, background_end=False):
    """`runtime.run_log_validate` (non-killed) with the M-A5.1 subprocess-scoped retry.
    A log-validate TIMEOUT is a tooling flake (re-run once); a clean PASS or a genuine
    validation FAIL (a Parsek verdict) is returned as-is, never re-run. Returns
    ``(lv, retry_info)`` (retry_info None when no subprocess retry fired).
    ``background_end`` (REC-003 alone suppressed, `recordingEndsInBackground`) is
    passed only when set, so a runtime written before it keeps its signature."""
    def invoke():
        extra = {"background_end": True} if background_end else {}
        return runtime.run_log_validate(log_path, killed=False, no_recording=no_rec,
                                        timeout=LOGVALIDATE_TIMEOUT_SECONDS, **extra)

    def classify(lv):
        tooling = lv.timed_out
        subkind = "tooling" if tooling else ""
        label = "timeout" if tooling else ("PASS" if lv.ok else "FAIL")
        return tooling, subkind, label
    lv, retry_info = _verifier_with_subprocess_retry("logValidate", invoke, classify, logger)
    return lv, retry_info


# ---------------------------------------------------------------------------
# Pipelined post-quit verification (owner ruling 2026-10-14: "verify lane N while
# lane N+1 boots; same verifiers, same verdicts; a retry decision may land one
# lane later"). Once a lane's KSP has exited, everything the post-quit steps read
# from the shared instance is copied into results/.verify-private/<runId>/ (same
# relative layout), and the verifier chain, classification, collect-logs, the
# produced-save snapshot, the artifact copy and the result writes all run on that
# copy on a worker thread while the main loop stages and launches the next lane.
#
# The copy set is every instance path the post-quit code reads (kept honest by
# test_run_smoke.PipelinedVerifyCopySetTests, which walks that code for them):
#   KSP.log                    run_verifiers (log text, logValidate), the artifact
#                              copy, collect-logs
#   parsek-test-results.txt    _parse_results, collect-logs
#   parsek-render-manifest.txt read_render_manifest, the artifact copy, collect-logs
#   parsek-ghost-samples.jsonl the artifact copy
#   Logs/ModuleManager/*.log   collect-logs
#   saves/<runSave>/           the analyzer (which also WRITES analysis/ there),
#                              count_recordings, read_save_structure,
#                              read_sampling_input, the careerSave read, the
#                              produced-save snapshot, collect-logs
#   saves/<snapshotSave>/      the snapshotSaves presence check and snapshots (T-04)
#   Screenshots/ (this run's)  the artifact copy; selected at copy time
#   Player.log (machine-wide)  collect-logs; the next boot rewrites it
# plus the deployed Parsek.dll's sha256, taken in the main loop for the archive.
# ---------------------------------------------------------------------------

POST_QUIT_COPY_DIRNAME = ".verify-private"
POST_QUIT_ROOT_FILES: Tuple[str, ...] = (
    "KSP.log",
    RESULTS_FILE,
    RENDER_MANIFEST_FILENAME,
    GHOST_SAMPLES_FILENAME,
    os.path.join("Logs", "ModuleManager", "ModuleManager.log"),
    os.path.join("Logs", "ModuleManager", "MMPatch.log"),
)
POST_QUIT_PLAYER_LOG_NAME = "Player.log"
# The directories _take_post_quit_copy copies whole (relative to the instance;
# "<runSave>" is the lane's run save leaf, "<snapshotSave>" each `snapshotSaves` save
# of the spec). Screenshots/ holds only this run's selected files, which are the only
# ones the artifact step reads.
POST_QUIT_COPIED_DIRS: Tuple[Tuple[str, ...], ...] = (
    ("saves", "<runSave>"), ("saves", "<snapshotSave>"), ("Screenshots",))


class _PostQuitCopy:
    """A lane's private, immutable copy of its post-quit inputs."""

    def __init__(self, root: str, instance_dir: str,
                 screenshot_plan: Optional[Tuple[List[str], int, int]],
                 player_log: str):
        self.root = root
        self.instance_dir = instance_dir
        self.screenshot_plan = screenshot_plan
        # Always a path inside ``root`` (present or not), so collect-logs never
        # falls back to the machine-wide Player.log the next lane has rewritten.
        self.player_log = player_log


class _DeferredAttempt:
    """What run_attempt returns with ``defer_post_quit``: the attempt's run id, its
    post-quit copy (None for a pre-launch refusal or a copy that failed),
    ``finish(logger) -> result`` for the worker, ``in_place`` when ``finish``
    reads the live instance (the copy failed), so the caller must let it land
    before the next lane stages, and ``fail(logger, exc) -> result``, which writes
    the INVALID(post-quit-error) row when ``finish`` raised (None: no row), and
    ``ksp_killed`` when the harness killed this lane's KSP (its tree may outlive
    the kill wait, so the next lane's preflight waits for it)."""

    def __init__(self, run_id: Optional[str], post_quit_copy: Optional[_PostQuitCopy],
                 finish, in_place: bool = False, fail=None, ksp_killed: bool = False):
        self.run_id = run_id
        self.post_quit_copy = post_quit_copy
        self.finish = finish
        self.in_place = in_place
        self.fail = fail
        self.ksp_killed = ksp_killed


def _take_post_quit_copy(run_id: str, instance_dir: str, run_save_name: Optional[str],
                         run_start_epoch: float, runtime: Runtime,
                         logger, snapshot_save_names: Sequence[str] = ()
                         ) -> Optional[_PostQuitCopy]:
    """Copy the lane's post-quit inputs out of the instance (see the section
    comment). Plain copies, never links: KSP truncates KSP.log and rewrites the
    root files in place at the next boot. Returns None (Warn) when any copy fails;
    the caller then verifies on the live instance before the next lane stages."""
    t0 = time.monotonic()
    root = os.path.join(RESULTS_DIR, POST_QUIT_COPY_DIRNAME, run_id)
    files = 0
    total = 0
    try:
        shutil.rmtree(root, ignore_errors=True)
        os.makedirs(root)
        for rel in POST_QUIT_ROOT_FILES:
            src = os.path.join(instance_dir, rel)
            if not os.path.isfile(src):
                continue
            dst = os.path.join(root, rel)
            os.makedirs(os.path.dirname(dst), exist_ok=True)
            shutil.copy2(src, dst)
            files += 1
            total += os.path.getsize(dst)
        if run_save_name:
            save_src = os.path.join(instance_dir, "saves", run_save_name)
            if os.path.isdir(save_src):
                save_dst = os.path.join(root, "saves", run_save_name)
                shutil.copytree(save_src, save_dst)
                files += _dir_file_count(save_dst)
                total += _dir_size_bytes(save_dst)
        for snapshot_save_name in snapshot_save_names:
            save_src = os.path.join(instance_dir, "saves", snapshot_save_name)
            if os.path.isdir(save_src):
                save_dst = os.path.join(root, "saves", snapshot_save_name)
                shutil.copytree(save_src, save_dst)
                files += _dir_file_count(save_dst)
                total += _dir_size_bytes(save_dst)
        plan = _plan_run_screenshots(os.path.join(instance_dir, "Screenshots"),
                                     run_start_epoch)
        if plan is not None:
            shots = os.path.join(root, "Screenshots")
            os.makedirs(shots)
            for name in plan[0]:
                try:
                    shutil.copy2(os.path.join(instance_dir, "Screenshots", name), shots)
                    files += 1
                except OSError:
                    # The artifact step counts it as copy-failed, as it would
                    # have counted a failed copy from the instance.
                    continue
        player_log = os.path.join(root, POST_QUIT_PLAYER_LOG_NAME)
        player_src = runtime.player_log_path(instance_dir)
        if player_src and os.path.isfile(player_src):
            shutil.copy2(player_src, player_log)
            files += 1
    except Exception as exc:  # noqa: BLE001 - degrade to verifying in place
        shutil.rmtree(root, ignore_errors=True)
        logger.warn("Pipeline", "post-quit copy FAILED run=%s (%s: %s); verifying this "
                                "lane on the live instance before the next lane stages"
                    % (run_id, type(exc).__name__, exc))
        return None
    logger.info("Pipeline", "post-quit copy run=%s files=%d bytes=%d wall=%.2fs -> %s"
                % (run_id, files, total, time.monotonic() - t0, root))
    return _PostQuitCopy(root, instance_dir, plan, player_log)


def _remap_post_quit_paths(detail: Dict, post_quit_copy: _PostQuitCopy) -> None:
    """The analyzer row records where its report files were written. On the copy
    that is under the private root, which is deleted after the lane; record the
    instance path the serial path records, so the row is the same either way (the
    report itself survives in results/<runId>_save/analysis/ when the snapshot ran)."""
    row = detail.get("analyzer")
    if not isinstance(row, dict):
        return
    for key in ("reportTxt", "reportJson"):
        value = row.get(key)
        if not isinstance(value, str):
            continue
        rel = os.path.relpath(value, post_quit_copy.root)
        if rel != os.pardir and not rel.startswith(os.pardir + os.sep):
            row[key] = os.path.join(post_quit_copy.instance_dir, rel)


def _instance_dll_sha(instance_dir: Optional[str]) -> Optional[str]:
    if not instance_dir:
        return None
    path = os.path.join(instance_dir, PARSEK_DLL_REL)
    return _sha256_file(path) if os.path.isfile(path) else None


# ---------------------------------------------------------------------------
# One scenario, one attempt.
# ---------------------------------------------------------------------------


def _run_id_stamp() -> str:
    """The runId's UTC minute stamp. A seam: the smoke test pins it to drive two
    runs into ONE minute and prove both keep their results."""
    return datetime.now(timezone.utc).strftime(hlib.RUN_ID_TIMESTAMP_FORMAT)


def _claimed_run_ids() -> Set[str]:
    """Run ids results/ already holds an artifact for (I/O half of
    ``hlib.claimed_run_ids``). Reads the ``.pending`` fallback dir too -- a
    verdict that degraded to .pending is still a run's evidence."""
    claimed: Set[str] = set()
    for directory in (RESULTS_DIR, os.path.join(RESULTS_DIR, ".pending")):
        try:
            claimed |= hlib.claimed_run_ids(os.listdir(directory))
        except OSError:
            continue
    return claimed


def _resolve_run_id(scenario_id: str, attempt: int, run_ordinal: int,
                    logger: Optional[HarnessLogger]) -> hlib.RunIdResolution:
    """Resolve this attempt's runId against what results/ already holds, and SAY
    SO when the base id was taken.

    Two runs of one scenario started inside the same minute used to share an id,
    and the second overwrote the first's result JSON, _shots dir (KSP.log
    included) and contact sheet with nothing warning. The resolution never
    overwrites; the Warn is what makes the collision impossible to miss in the
    per-invocation harness log."""
    res = hlib.resolve_run_id(_run_id_stamp(), scenario_id, _claimed_run_ids(),
                              attempt=attempt, min_ordinal=run_ordinal)
    if res.collided and logger is not None:
        logger.warn("Result", "runId collision: %s is already claimed in results/; "
                              "this run writes %s instead (%d id%s stepped over; the "
                              "earlier run's result JSON, _shots artifacts and contact "
                              "sheet are kept)"
                    % (res.collided_with[0], res.run_id, len(res.collided_with),
                       "" if len(res.collided_with) == 1 else "s"))
    return res


# Hang guard on the resolve-stake-re-resolve loop (see _make_run_id). Set far
# above any real contention: staking loses a pass only to a genuinely concurrent
# invocation, and the scan sees that id on the very next pass.
_RUN_ID_CLAIM_ATTEMPTS = 100


def _try_claim_run_id(run_id: str) -> bool:
    """Stake ``results/<runId>.claim`` atomically. ``open(..., "x")`` is
    O_CREAT|O_EXCL on both NTFS and POSIX -- the one primitive that closes the
    window between RESOLVING an id and writing the first artifact under it.

    That window is real: two concurrent run.py invocations of one scenario both
    resolve before either writes anything, and the per-instance run lock does not
    serialize them (the refused one writes its INVALID(instance-locked) record
    immediately, while the winner is still flying).

    The stake is never reaped. A claim left by a run that died is CORRECT: that
    id was issued, and re-issuing it is exactly the overwrite this guards. The
    files are empty-ish and results/ already keeps every result JSON forever.

    Returns False ONLY when the id itself was already staked. An I/O failure
    returns True -- a results dir that cannot be written to must not block a run
    (design edge 10: never lose a verdict); the run then falls back to scan-only
    resolution, which is still strictly better than the unguarded id.

    The two failures are kept in SEPARATE try blocks deliberately: makedirs over
    a path that exists as a FILE raises FileExistsError too, and folding that in
    with the stake's would report "already staked" forever and spin the caller's
    re-resolve loop."""
    try:
        os.makedirs(RESULTS_DIR, exist_ok=True)
    except OSError:
        return True
    path = os.path.join(RESULTS_DIR, "%s%s" % (run_id, hlib.RUN_ID_CLAIM_SUFFIX))
    try:
        with open(path, "x", encoding="utf-8", newline="\n") as fh:
            fh.write(utcnow_iso() + "\n")
        return True
    except FileExistsError:
        return False
    except OSError:
        return True


def _make_run_id(scenario_id: str, attempt: int, run_ordinal: int = 1,
                 logger: Optional[HarnessLogger] = None) -> str:
    """The per-attempt runId (design "Mission result": ATTEMPT-SUFFIXED so each
    retry writes its own <runId>_mission.json). Computed ONCE per attempt in
    run_attempt so the mission-result filename the handoff writes/reads matches the
    runId the durable result JSON records, even if the minute rolls over during a
    long flight.

    Resolves against results/ and then STAKES the id, re-resolving from the next
    ordinal if a concurrent invocation staked it first. Each pass starts strictly
    above an ordinal now taken on disk, and the bounded loop is a HANG GUARD, not
    a collision cap: a stake that reports "taken" for a reason unrelated to the
    id (the makedirs-over-a-file shape `_try_claim_run_id` calls out) would
    otherwise spin an unattended nightly forever. Exhausting it degrades to the
    scan-only id -- loudly."""
    ordinal = run_ordinal
    res = None
    for _ in range(_RUN_ID_CLAIM_ATTEMPTS):
        res = _resolve_run_id(scenario_id, attempt, ordinal, logger)
        if _try_claim_run_id(res.run_id):
            return res.run_id
        if logger is not None:
            logger.warn("Result", "runId %s was claimed by a concurrent run between "
                                  "resolving and staking it; re-resolving above "
                                  "ordinal %d" % (res.run_id, res.ordinal))
        ordinal = res.ordinal + 1
    if logger is not None:
        logger.error("Result", "runId staking failed %d times for scenario=%s; "
                               "falling back to the scan-only id %s (results/ may be "
                               "unwritable -- an artifact overwrite is possible)"
                     % (_RUN_ID_CLAIM_ATTEMPTS, scenario_id, res.run_id))
    return res.run_id


def run_attempt(spec: Dict, instance_dir: str, umbrella_root: str, runtime: Runtime,
                attempt: int, prior_boot_crashed: bool, logger: HarnessLogger,
                run_ordinal: int = 1, defer_post_quit: bool = False,
                wait_for_prior_ksp: bool = False,
                hold: Optional["HoldContext"] = None,
                shared: Optional["SharedLane"] = None):
    """One attempt. Returns its result dict, or, with ``defer_post_quit`` (the
    pipelined selection loop), a ``_DeferredAttempt`` whose ``finish(logger)`` runs
    everything after KSP exited (verifier chain, classify, result + artifact
    writes) over a private copy of the lane's artifacts, so the caller can stage
    and boot the next lane meanwhile. Admission, staging, launch, drive and the
    teardown resets in the finally stay here, serial, either way.

    ``shared`` (run.py --shared-boot, always with ``defer_post_quit``): the lane flies in
    the session's live KSP when there is one, and may leave its own running."""
    scenario_id = spec.get("id")
    profile = spec.get("instanceProfile")
    started = utcnow_iso()
    start_wall = runtime.now()
    run_id = _make_run_id(scenario_id, attempt, run_ordinal, logger)

    def _refuse(verdict, admission, extra=None):
        # A pre-launch refusal reads nothing from the instance after this point, so
        # deferring it only moves its result write onto the post-quit worker (the
        # one writer of results/ while the next lane flies).
        if defer_post_quit:
            return _DeferredAttempt(run_id, None, lambda lg: _terminal_result(
                spec, profile, attempt, started, start_wall, runtime, verdict,
                admission=admission, logger=lg, run_id=run_id, result_extra=extra),
                fail=lambda lg, exc: _post_quit_failure(lg, exc, admission))
        # A hold refused before launch is still a hold run: tagged, so no flake /
        # coverage / index reader counts its INVALID.
        hold_extra = None
        if hold is not None:
            hold_extra = {hlib.RESULT_MODE_KEY: hlib.RESULT_MODE_HOLD,
                          "hold": watchlane.build_hold_block(
                              hold.plan, watchlane.END_REFUSED_BEFORE_LAUNCH, False,
                              None, None, hold.max_minutes)}
        return _terminal_result(spec, profile, attempt, started, start_wall, runtime,
                                verdict, admission=admission, logger=logger,
                                run_id=run_id, result_extra=hold_extra)

    def _post_quit_failure(lg, exc, admission):
        # The pipelined worker raised. The lane still gets a result row, INVALID and
        # naming the exception, never a verdict the chain did not reach.
        what = "post-quit work raised %s: %s" % (type(exc).__name__, exc)
        return _terminal_result(spec, profile, attempt, started, start_wall, runtime,
                                hlib.Verdict(hlib.VERDICT_INVALID,
                                             hlib.POST_QUIT_ERROR_SUBKIND, False, what,
                                             note=what),
                                admission=admission, logger=lg, run_id=run_id)

    # ---- ADMIT -----------------------------------------------------------
    admission, admit_diff, reference_diff = admit_instance_dir(profile, instance_dir,
                                                               umbrella_root, logger)
    if not admission.admitted:
        reason = "admission %s" % admission.subkind
        note = ""
        if reference_diff is not None:
            hint = hlib.provision_command_hint(profile,
                                               slotrun.instance_copy_number(instance_dir))
            note = ("this instance's Parsek.dll is not the build %s carries; "
                    "provision it: %s" % (hlib.REFERENCE_DLL_PROFILE, hint))
            reason += "; " + note
        return _refuse(hlib.Verdict(hlib.VERDICT_INVALID, admission.subkind, False, reason,
                                    note=note),
                       {"admitted": False, "subkind": admission.subkind, "diff": admit_diff})

    admission_rec = {"admitted": True, "subkind": "", "diff": []}

    # ---- VENV ADMIT (M-B1, autopilot only) -------------------------------
    # The mission venv is admitted at pre-launch ADMIT, alongside instance admission
    # (design edge 4): a missing / drifted venv refuses TERMINAL INVALID(tooling-venv)
    # with NO KSP boot and NO retry (a provisioning fault a retry cannot fix).
    mission_ctx: Optional[MissionContext] = None
    driver = spec.get("driver", {}) or {}
    if driver.get("kind") == "autopilot":
        stamp = runtime.read_venv_stamp(VENV_STAMP_PATH)
        requirements = _parse_requirements(runtime.read_requirements_text(REQUIREMENTS_PATH))
        venv_ok, venv_subkind = hlib.venv_admission(stamp, requirements)
        venv_result = "OK" if venv_ok else ("MISSING" if not stamp else "DRIFT")
        logger.info("Mission", "mission venv-admit stamp=%s result=%s" % (VENV_STAMP_PATH, venv_result))
        if not venv_ok:
            logger.warn("Mission", "mission venv drift/missing: %s vs %s; INVALID %s (terminal, no KSP boot)"
                        % (REQUIREMENTS_PATH, VENV_STAMP_PATH, venv_subkind))
            return _refuse(hlib.Verdict(hlib.VERDICT_INVALID, venv_subkind, False,
                                        "mission venv %s" % venv_result),
                           admission_rec)
        mission_ctx = MissionContext(
            mission_name=str(driver.get("mission")),
            venv_python=VENV_PYTHON,
            mission_py=os.path.join(MISSIONS_DIR, "%s.py" % driver.get("mission")),
            mission_params=dict(driver.get("missionParams", {}) or {}),
            cwd=instance_dir,
            stamp_path=VENV_STAMP_PATH,
            requirements=requirements)

    # ---- LOCK ------------------------------------------------------------
    # The machine lock is held by run() for the WHOLE invocation (see
    # acquire_run_lock): acquiring it here, per attempt, left it free in the gaps
    # between a selection's scenarios, so a sibling could steal the instance
    # mid-nightly and every remaining scenario died non-retryable
    # INVALID(instance-locked). ADMIT above now also runs under the lock, so the
    # DLL-hash check can no longer be invalidated by a concurrent provision
    # between the check and the launch.
    try:
        # ---- ZOMBIE PREFLIGHT --------------------------------------------
        # Deliberately still PER ATTEMPT and deliberately still COARSE: this is
        # the backstop for the KSPs no lockfile knows about (a manual launch, an
        # orphan from a killed run). It cannot bind a pid to a directory, so the
        # message must not claim it did.
        # A lane joining a shared boot: the live KSP is this selection's own.
        joined = shared.join(instance_dir, logger) if shared is not None else None
        zombie_pid = None if joined is not None else runtime.ksp_running(instance_dir)
        if zombie_pid is not None and defer_post_quit and wait_for_prior_ksp:
            # Pipelined: this preflight now runs seconds after the previous lane's
            # KSP was killed, where the serial path first spent its verifier chain
            # (a minute or more) - and a watchdog kill only waits
            # KILL_EXIT_WAIT_SECONDS for the tree to go. Give that KSP the time the
            # serial path gave it before refusing a lane that is not at fault. Only
            # after a lane whose KSP the harness killed: any other live KSP is
            # foreign and refuses at once, as on the serial path.
            zombie_pid = _wait_for_prior_ksp_exit(runtime, instance_dir, zombie_pid, logger)
        whose = "is running on this machine; a serial run needs the only KSP"
        if zombie_pid is not None and runtime.scope_ksp_to_instance:
            blocker = _reprobe_unreadable_blocker(
                runtime, instance_dir, runtime.ksp_blocker(instance_dir), logger)
            zombie_pid = None if blocker is None else blocker.pid
            if blocker is not None:
                whose = ("may run from this instance: its exe path is unreadable"
                         if blocker.path_unreadable else "runs from this instance")
        if zombie_pid is not None:
            logger.warn("Preflight", "instance-busy: a live KSP_x64.exe (pid=%s) %s, so refusing "
                        "before %s (INVALID instance-busy). Close KSP, or check for an orphan "
                        "from a killed run." % (zombie_pid, whose, instance_dir))
            return _refuse(hlib.Verdict(hlib.VERDICT_INVALID, "instance-busy", False,
                                        "a live KSP is bound to the instance"),
                           admission_rec)
        logger.info("Preflight", "zombie-check instance=%s result=CLEAR" % profile)

        # ---- DISK FLOOR --------------------------------------------------
        # A disk that fills mid-flight truncates the save and the logs the
        # verifiers read, so a lane refuses before staging or booting KSP when
        # the instance's disk is under the floor (hlib.DISK_FLOOR_DEFAULT_GB).
        floor_bytes = hlib.disk_floor_bytes(os.environ.get(hlib.DISK_FLOOR_ENV))
        free_bytes = runtime.disk_free_bytes(instance_dir)
        disk_ok, disk_reason = hlib.decide_disk_floor(free_bytes, floor_bytes)
        if not disk_ok:
            logger.warn("Preflight", "disk-floor: %s on the disk of %s; refusing before "
                                     "staging (INVALID %s). Free space, or set %s."
                        % (disk_reason, instance_dir, hlib.DISK_FLOOR_SUBKIND,
                           hlib.DISK_FLOOR_ENV))
            return _refuse(hlib.Verdict(hlib.VERDICT_INVALID, hlib.DISK_FLOOR_SUBKIND, False,
                                        disk_reason),
                           admission_rec)
        logger.info("Preflight", "disk-floor free=%s floor=%d result=%s"
                    % ("unknown" if free_bytes is None else str(free_bytes), floor_bytes,
                       disk_reason))

        # ---- KRPC PORTS --------------------------------------------------
        # Stamp the instance's kRPC server with its slot's ports and refuse when
        # either already accepts a connection: a mission would otherwise drive
        # whatever listens there (another copy's KSP).
        rpc_port, stream_port = slotrun.krpc_ports_for_instance(instance_dir)
        busy_ports = []
        if joined is None:
            stamp_krpc_ports(instance_dir, rpc_port, stream_port, logger)
            busy_ports = [p for p in (rpc_port, stream_port)
                          if runtime.port_accepts(DEFAULT_RPC_HOST, p)]
        if busy_ports:
            logger.warn("Preflight", "port-busy: kRPC port(s) %s on %s already accept a "
                                     "connection; refusing before %s (INVALID %s)"
                        % (busy_ports, DEFAULT_RPC_HOST, instance_dir,
                           hlib.PORT_BUSY_SUBKIND))
            return _refuse(hlib.Verdict(hlib.VERDICT_INVALID, hlib.PORT_BUSY_SUBKIND, False,
                                        "kRPC port(s) %s already accept connections"
                                        % busy_ports),
                           admission_rec)
        logger.info("Preflight", "port-check rpc=%d stream=%d result=CLEAR"
                    % (rpc_port, stream_port))
        if mission_ctx is not None:
            mission_ctx.rpc_port, mission_ctx.stream_port = rpc_port, stream_port

        # ---- STAGE -------------------------------------------------------
        try:
            staged, run_save_name, stage_subkind = stage_fixture(spec, instance_dir, runtime,
                                                                 logger)
        except OSError as exc:
            if joined is None:
                raise
            # The live KSP can hold a file of the last lane's save open.
            logger.warn("Stage", "staging beside the live KSP failed (%s: %s)"
                        % (type(exc).__name__, exc))
            staged, run_save_name, stage_subkind = False, "", "staging"
        if not staged and joined is not None:
            verdict, extra = shared.staging_failed(joined, stage_subkind, logger)
            return _refuse(verdict, admission_rec, extra)
        if not staged:
            reason = {
                "spec-invalid": "staged target escaped saves/ (containment guard)",
                "stage-inject-noop": "fixture injection wrote no fixture "
                                     "(fail-closed staging postcondition)",
            }.get(stage_subkind, "fixture staging failed")
            return _refuse(hlib.Verdict(hlib.VERDICT_INVALID, stage_subkind or "staging",
                                        False, reason),
                           admission_rec)

        # ---- SEED BASELINE (M-B2, ledger scenarios) ----------------------
        # Acquire the fixture seed pre-launch by running the analyzer over the STAGED
        # save (design ~92). Edge 15: a template with no career pools (fixture bug)
        # or an analyzer that could not parse it (tooling) is a TERMINAL INVALID with
        # no boot -- there is nothing to assert against. Non-ledger / world-only
        # scenarios skip this entirely.
        seed_capture = _capture_seed_baseline(spec, instance_dir, run_save_name,
                                              run_id, runtime, logger)
        if seed_capture.status in ("invalid-fixture", "invalid-tooling"):
            subkind = "fixture-authoring" if seed_capture.status == "invalid-fixture" else "tooling"
            return _refuse(hlib.Verdict(hlib.VERDICT_INVALID, subkind, False,
                                        "ledger seed baseline %s" % seed_capture.status),
                           admission_rec)

        # ---- LAUNCH ------------------------------------------------------
        env = dict(os.environ)
        # LOAD-BEARING and deliberately UNCONDITIONAL: besides arming the M-A2
        # command seam, this env var (or PARSEK_AUTORUN_TESTS below) is what stops
        # ParsekScenario.OnLoad's hidden-settings clamp (ParsekSettings
        # .AutomationEnvPresent) from overwriting fixture-pinned / SetSetting
        # values of autoRecordOnLaunch / autoRecordOnEva /
        # autoRecordOnFirstModificationAfterSwitch / autoMerge /
        # forceFaithfulLoopPlayback at every scene load. ~40 committed fixtures
        # pin autoMerge=False; making this conditional would silently flip them.
        env["PARSEK_TEST_COMMANDS"] = "1"
        autorun = (spec.get("driver", {}) or {}).get("autorun")
        if autorun and autorun.get("tests"):
            env["PARSEK_AUTORUN_TESTS"] = str(autorun.get("tests"))
            if autorun.get("exit"):
                env["PARSEK_AUTORUN_EXIT"] = "1"
            # R5: the isolated arm is a separate var, never a selector prefix -- the
            # selector string is consumed verbatim as the `category=` token both the
            # runner stamps and hlib's anti-vacuity probe synthesizes, so a prefix
            # would desynchronize the two and silently weaken that gate. Set ONLY on
            # the autorun path; a RunTests-step spec carries the flag as a wire arg
            # on the step itself (validate_spec forbids declaring both).
            if autorun.get(hlib.BATCH_ISOLATED_KEY):
                env["PARSEK_AUTORUN_ISOLATED"] = "1"
        # M-A7 (SPEC decision 5): the render-composition recorder is armed ONLY for
        # a spec that declares [expectations.renderComposition]. Conditional rather
        # than unconditional on purpose - the accumulation core costs per-frame work
        # and writes a KSP-root artifact, and a lane that declares nothing has no
        # consumer for either. The DECLARATION is the arming surface; `gating` only
        # decides whether the row can move the verdict.
        if rendercompose.declared_composition_blocks(spec.get("expectations") or {}):
            env["PARSEK_RENDER_MANIFEST"] = "1"
        env.pop(hlib.GHOST_SAMPLES_ENV, None)
        if hlib.spec_ghost_samples(spec) is not None:
            env[hlib.GHOST_SAMPLES_ENV] = hlib.spec_ghost_samples(spec)
        env.pop("PARSEK_ANALYZER_BASELINE_MODE", None)  # never set at KSP launch
        run_budget = float((spec.get("runtime", {}) or {}).get("budgetSeconds", 600))
        exe = runtime.resolve_exe(instance_dir)
        if joined is None:
            park_krpc_docs(instance_dir, logger)
        # The boot-stall watchdog's stale-log baseline: KSP truncates KSP.log at
        # boot, so the file as it stands BEFORE the launch is the previous run's.
        ksp_log_path = os.path.join(instance_dir, "KSP.log")
        boot_log_baseline = _ksp_log_identity(ksp_log_path)
        # Per-instance Player.log and a windowed boot at the size settings.cfg
        # carries (after stage_fixture's screen patch), whatever the machine-wide
        # Unity prefs say.
        player_log = (runtime.player_log_path(instance_dir)
                      or slotrun.instance_player_log(instance_dir))
        launch_args = slotrun.ksp_launch_args(player_log, read_ksp_screen_values(instance_dir))
        if _CTX.desktop_id:
            env[slotrun.DESKTOP_ID_ENV] = _CTX.desktop_id

        def _launch_now():
            # Captured AFTER the spacing wait, right before KSP takes the foreground.
            fg = None
            if _CTX.window_mode != slotrun.WINDOW_NORMAL:
                fg = runtime.foreground_window()
            if fg is not None and slotrun.should_return_foreground(
                    _CTX.window_mode, fg[1], umbrella_root):
                env[slotrun.RETURN_FOREGROUND_ENV] = str(fg[0])
            return runtime.launch(exe, launch_args, env, instance_dir)

        proc = (joined.proc if joined is not None
                else spaced_launch(umbrella_root, runtime, logger, _launch_now,
                                   instance_dir))
        if joined is None:
            mute_fn = getattr(runtime, "keep_muted", None)
            if mute_fn is not None:
                mute_fn(proc, logger)
        if shared is not None and joined is None:
            shared.launched(proc, run_id, instance_dir)
        limits_fn = getattr(runtime, "boot_watchdog_limits", None)
        boot_limits = hlib.boot_limits_for_profile(
            limits_fn() if callable(limits_fn) else hlib.BootWatchdogLimits(),
            spec.get("instanceProfile"))
        on_ready = None
        if _CTX.window_mode != slotrun.WINDOW_NORMAL:
            def on_ready(p=proc, path=ksp_log_path):
                apply_window_mode(p, path, runtime, logger)
        boot_watch = None if joined is not None else BootWatch(
            ksp_log_path, boot_log_baseline, runtime.now(), boot_limits, on_ready=on_ready)
        if joined is not None:
            logger.info("Launch", "no launch: joining boot=%s pid=%s as its lane %d budget=%ds"
                        % (joined.boot_id, proc.pid, len(joined.lanes), int(run_budget)))
        else:
            logger.info("Launch", "launch exe=%s pid=%s env=[TEST_COMMANDS=1 AUTORUN=%s EXIT=%s ISOLATED=%s RENDER_MANIFEST=%s GHOST_SAMPLES=%s] batchIsolated=%s budget=%ds"
                        % (exe, proc.pid, env.get("PARSEK_AUTORUN_TESTS", "unset"),
                           env.get("PARSEK_AUTORUN_EXIT", "0"),
                           env.get("PARSEK_AUTORUN_ISOLATED", "0"),
                           env.get("PARSEK_RENDER_MANIFEST", "0"),
                           env.get(hlib.GHOST_SAMPLES_ENV, "0"),
                           hlib.spec_batch_isolated(spec), int(run_budget)))
            logger.info("Launch", "launch args=%s window=%s desktopId=%s returnForeground=%s"
                        % (" ".join(launch_args), _CTX.window_mode,
                           env.get(slotrun.DESKTOP_ID_ENV, "-"),
                           env.get(slotrun.RETURN_FOREGROUND_ENV, "-")))

        # Two-boot lanes: a later boot of THIS attempt, launched exactly as the first
        # (same env, args, launch spacing and window handling) with no staging.
        def _relaunch():
            new_proc = spaced_launch(umbrella_root, runtime, logger, _launch_now,
                                   instance_dir)
            new_on_ready = None
            if _CTX.window_mode != slotrun.WINDOW_NORMAL:
                def new_on_ready(p=new_proc, path=ksp_log_path):
                    apply_window_mode(p, path, runtime, logger)
            # The previous boot's log was set aside, so the stale-log baseline is "none".
            new_watch = BootWatch(ksp_log_path, _ksp_log_identity(ksp_log_path),
                                  runtime.now(), boot_limits, on_ready=new_on_ready)
            logger.info("Launch", "relaunch exe=%s pid=%s (same env and args, no staging)"
                        % (exe, new_proc.pid))
            return new_proc, new_watch

        # ---- DRIVE + BUDGET ----------------------------------------------
        drive = drive_seam(spec, instance_dir, run_save_name, proc, runtime, logger,
                           run_budget, mission_ctx=mission_ctx, run_id=run_id,
                           boot_watch=boot_watch,
                           hold_plan=hold.plan if hold is not None else None,
                           relaunch_fn=_relaunch,
                           stay_after_flush=shared is not None and shared.stay)
        release_held_file(drive, logger, "the drive ended")
        if drive.proc is not None:
            proc = drive.proc
        # A multi-boot drive whose KSP is down: stitch the boots' logs into one now, so
        # everything after this reads one KSP.log for the attempt (a hold stitches once
        # the owner closed the game, _finish_hold).
        if drive.boots > 1 and hold is None:
            _stitch_after_drive(proc, instance_dir, drive.boots, runtime, logger)

        stop_folder_pull(logger)
        # A paired half reaches no further barrier once its drive is over.
        mark_pair_ended(spec, logger, "drive over")

        # ---- ATTENDED HOLD (run.py --hold) ---------------------------------
        # No verifier chain: hold the game open until the owner closes it, then
        # write the OBSERVED record (design "Attended hold mode").
        if hold is not None:
            return _finish_hold(spec, profile, started, start_wall, runtime,
                                admission_rec, drive, proc, run_save_name,
                                instance_dir, run_id, hold, logger)

        # The race shared folder, copied out before the next lane can stage over it
        # (both loops; the pipelined copy set below does not carry it).
        drive.race_snapshot = _snapshot_race_shared(run_id, spec, instance_dir, logger)

        # ---- PART PARITY HARVEST ------------------------------------------
        # The lane's KSP has exited and the instance lock is still held: move the
        # sweep directories out of the instance before anything can re-stage it.
        # The verifier reads them in place under results/, so neither the serial
        # path nor the pipelined private copy carries them.
        drive.part_parity_harvest = _harvest_part_parity(spec, run_id, instance_dir, logger)

        # ---- POST-QUIT -----------------------------------------------------
        # The lane's KSP has exited. Pipelined: copy what the post-quit steps read
        # out of the shared instance, then hand them to the caller's worker; the
        # next lane may stage over the instance as soon as this returns.
        if defer_post_quit:
            # The saves a lane names in `snapshotSaves` go into the copy on both paths.
            def _copy_lane():
                return _take_post_quit_copy(
                    run_id, instance_dir, run_save_name, start_wall, runtime, logger,
                    snapshot_save_names=[n for n, _ in hlib.spec_snapshot_saves(
                        spec, run_save_name)])

            post_quit_copy = None
            shared_end = None
            if shared is not None:
                post_quit_copy, shared_end = shared.finish_lane(drive, _copy_lane, logger)
            else:
                post_quit_copy = _copy_lane()
            if post_quit_copy is not None:
                def _finish_on_copy(lg):
                    try:
                        return _verify_classify_finish(
                            spec, profile, attempt, started, start_wall, runtime,
                            admission_rec, drive, run_save_name, post_quit_copy.root,
                            prior_boot_crashed, seed_capture, run_id, lg,
                            post_quit_copy=post_quit_copy, shared_end=shared_end)
                    finally:
                        shutil.rmtree(post_quit_copy.root, ignore_errors=True)
                return _DeferredAttempt(
                    run_id, post_quit_copy, _finish_on_copy,
                    fail=lambda lg, exc: _post_quit_failure(lg, exc, admission_rec),
                    ksp_killed=bool(drive.killed_pids))
            # The copy failed: verify on the live instance. ``in_place`` makes the
            # caller run this to completion before it stages the next lane (and,
            # like every post-quit job, after the previous lane's has landed).
            return _DeferredAttempt(
                run_id, None,
                lambda lg: _verify_classify_finish(
                    spec, profile, attempt, started, start_wall, runtime, admission_rec,
                    drive, run_save_name, instance_dir, prior_boot_crashed, seed_capture,
                    run_id, lg, shared_end=shared_end),
                in_place=True,
                fail=lambda lg, exc: _post_quit_failure(lg, exc, admission_rec),
                ksp_killed=bool(drive.killed_pids))
        return _verify_classify_finish(spec, profile, attempt, started, start_wall,
                                       runtime, admission_rec, drive, run_save_name,
                                       instance_dir, prior_boot_crashed, seed_capture,
                                       run_id, logger)
    finally:
        # Leave the instance's tracer settings in the declared baseline state no
        # matter HOW this attempt ended - PASS, verifier red, budget-watchdog
        # process-tree kill, or an exception on any path after the lock. Without
        # this a scenario's `SetSetting mapRenderTracing=true` stays persisted
        # instance-wide and every later flight silently pays the per-frame tracer
        # cost and gets gated by an anomaly sweep it never declared.
        reset_settings_sidecar(instance_dir, logger, "teardown")
        # And put the KSP window size back, so a `screenResolution` lane never
        # changes the frame of the next lane on this instance.
        restore_ksp_screen_settings(instance_dir, logger, "teardown")
        # And the stock gameplay settings a `kspSettings` lane moved.
        restore_ksp_gameplay_settings(instance_dir, logger, "teardown")
        # And kRPC's documentation files, hidden for the boot.
        restore_krpc_docs(instance_dir, logger)


# ---------------------------------------------------------------------------
# Shared boot (run.py --shared-boot, harness/lib/sharedboot.py): several lanes in one KSP.
# ---------------------------------------------------------------------------


class SharedBoot:
    """One live KSP process and the lanes it has flown."""

    def __init__(self, proc, boot_id: str, instance_dir: str, key: Tuple):
        self.proc = proc
        self.boot_id = boot_id
        self.instance_dir = instance_dir
        self.key = key
        self.lanes: List[str] = []
        self.prefix: Optional[bytes] = None
        self.next_start = 0
        self.log_name = "KSP.log"

    def read_log(self) -> bytes:
        try:
            with open(os.path.join(self.instance_dir, self.log_name), "rb") as fh:
                return fh.read()
        except OSError:
            return b""


class SharedLaneEnd:
    """What the post-quit work needs to know about a lane that shared its boot."""

    def __init__(self, boot: SharedBoot, index: int, error: str,
                 log_slice: Optional["sharedboot.LogSlice"], earlier: bytes):
        self.boot_id = boot.boot_id
        self.index = index
        self.after = list(boot.lanes[:index - 1])
        self.error = error
        self.log_slice = log_slice
        self.earlier = earlier

    def record(self) -> Dict:
        return {"boot": self.boot_id, "index": self.index, "after": self.after}


class SharedSession:
    """The selection's shared-boot state: at most one live KSP between lanes."""

    def __init__(self, per_boot: int, runtime: Runtime):
        self.per_boot = per_boot
        self.runtime = runtime
        self.boot: Optional[SharedBoot] = None
        # Lanes whose shared flight was provisional: scenario id -> its sharedBoot record.
        # They are queued again and fly alone.
        self.owed: Dict[str, Dict] = {}
        self.undecided: Set[str] = set()

    def lane(self, spec: Dict, following: Optional[Dict]) -> Optional["SharedLane"]:
        """How this lane flies: None = alone, as without the flag. ``following`` is the
        next lane in the queue when it has not flown yet."""
        if spec.get("id") in self.owed or sharedboot.ineligible_reason(spec):
            return None
        key = sharedboot.boot_key(spec)
        flown = len(self.boot.lanes) if self.boot is not None and self.boot.key == key else 0
        stay = (following is not None and following.get("id") not in self.owed
                and not sharedboot.ineligible_reason(following)
                and sharedboot.boot_key(following) == key and flown + 1 < self.per_boot)
        if not stay and not flown:
            return None
        return SharedLane(self, spec, key, stay)

    def close(self, reason: str, logger) -> bool:
        """End the live KSP, if any. It sits at the main menu with nothing to save."""
        boot, self.boot = self.boot, None
        if boot is None:
            return False
        if self.runtime.poll_exit(boot.proc) is not None:
            return False
        logger.info("SharedBoot", "closing KSP pid=%s boot=%s after %d lane(s): %s"
                    % (getattr(boot.proc, "pid", "?"), boot.boot_id, len(boot.lanes), reason))
        self.runtime.kill_tree(boot.proc)
        _wait_for_killed_exit(boot.proc, self.runtime, logger, "SharedBoot")
        return True


class SharedLane:
    """One lane of a shared boot, as run_attempt sees it."""

    def __init__(self, session: SharedSession, spec: Dict, key: Tuple, stay: bool):
        self.session = session
        self.spec = spec
        self.key = key
        self.stay = stay

    def join(self, instance_dir: str, logger) -> Optional[SharedBoot]:
        """The live boot this lane flies in, or None when it must launch its own."""
        boot = self.session.boot
        if boot is None:
            return None
        if boot.key != self.key or os.path.normpath(boot.instance_dir) != os.path.normpath(
                instance_dir):
            self.session.close("the next lane needs another boot", logger)
            return None
        if self.session.runtime.poll_exit(boot.proc) is not None:
            logger.warn("SharedBoot", "KSP of boot=%s exited while idle at the main menu; "
                                      "launching a new one" % boot.boot_id)
            self.session.boot = None
            return None
        boot.lanes.append(self.spec.get("id"))
        return boot

    def launched(self, proc, run_id: str, instance_dir: str) -> None:
        self.session.boot = SharedBoot(proc, run_id, instance_dir, self.key)
        self.session.boot.lanes.append(self.spec.get("id"))

    def staging_failed(self, boot: SharedBoot, subkind: str, logger
                       ) -> Tuple["hlib.Verdict", Dict]:
        """A joining lane could not be staged beside the live KSP: end the boot and let the
        lane stage again alone, where a real fixture fault refuses it as always."""
        error = "staging failed beside the live KSP (%s)" % (subkind or "staging")
        end = SharedLaneEnd(boot, len(boot.lanes), error, None, b"")
        self.session.close(error, logger)
        return _judge_shared_lane(self.spec, hlib.Verdict(
            hlib.VERDICT_INVALID, subkind or "staging", False, error), end, logger)

    def finish_lane(self, drive: "DriveResult", take_copy, logger
                    ) -> Tuple[Optional[_PostQuitCopy], SharedLaneEnd]:
        """Copy the lane's outputs, bring the game back to the main menu (or end the boot),
        and cut the lane's own log into the copy. Any fault ends the boot and makes the
        lane provisional; it never stops the selection."""
        session, boot = self.session, self.session.boot
        index = len(boot.lanes)
        error = "" if _drive_all_met(drive) else "the drive did not complete"
        if error:
            session.close("lane %s: %s" % (self.spec.get("id"), error), logger)
        copy = take_copy()
        if copy is None:
            error = error or "the post-quit copy failed"
        if self.stay and not error:
            error = _return_to_menu(boot, session.runtime, logger)
        log = boot.read_log()
        if boot.prefix is None:
            boot.prefix = sharedboot.boot_prefix(log)
            boot.next_start = len(boot.prefix or b"")
        start = boot.next_start
        cut = None
        if boot.prefix is not None:
            cut = sharedboot.slice_log(log, boot.prefix, start, index, boot.boot_id,
                                       last=not self.stay)
        if cut is None:
            error = error or "the lane's part of KSP.log could not be cut out"
        # Without a clean cut the evidence is the boot plus everything since the last lane.
        data = cut.data if cut is not None else (boot.prefix or b"") + log[start:]
        if copy is not None:
            try:
                with open(os.path.join(copy.root, boot.log_name), "wb") as fh:
                    fh.write(data)
            except OSError as exc:
                error = error or "writing the lane's log failed (%s)" % exc
        end = SharedLaneEnd(boot, index, error, cut, log[len(boot.prefix or b""):start])
        if self.stay and not error:
            boot.next_start = sharedboot.settled_end(log, start)
        else:
            session.close("lane %s was the boot's last%s"
                          % (self.spec.get("id"), " (%s)" % error if error else ""), logger)
        (logger.warn if error else logger.info)(
            "SharedBoot", "lane end boot=%s lane=%d id=%s stay=%s logBytes=%d%s"
            % (boot.boot_id, index, self.spec.get("id"), self.stay, len(data),
               " error=%s" % error if error else ""))
        return copy, end


def _drive_all_met(drive: "DriveResult") -> bool:
    """Every step answered as expected and nothing was killed or died."""
    if (drive.killed or drive.boot_hung or drive.boot_crashed or drive.batch_crashed
            or drive.killed_pids or drive.stopped_at_step is not None
            or drive.unresolved_handle is not None):
        return False
    ev = hlib.evaluate_response_stream(drive.response_lines, drive.steps_with_ids)
    return bool(ev.steps) and all(s.met for s in ev.steps)


def _return_to_menu(boot: SharedBoot, runtime: Runtime, logger) -> str:
    """Send the harness's own ``FlushAndQuit stay=menu`` and wait until the game sits at the
    main menu, the command is closed in the journal and the log line is on disk. Returns ""
    or what went wrong."""
    root = boot.instance_dir
    with open(os.path.join(root, CHANNEL_FILES[0]), "a", encoding="utf-8") as fh:
        fh.write(format_command_line(sharedboot.BOUNDARY_STEP_ID, "FlushAndQuit",
                                     {sharedboot.STAY_ARG: sharedboot.STAY_MENU}) + "\n")
    tail = ResponseTail(os.path.join(root, CHANNEL_FILES[1]))
    done = "id=%s phase=DONE" % sharedboot.BOUNDARY_STEP_ID
    began = runtime.now()
    answered = False
    while True:
        if not answered:
            tail.poll()
            terminal = tail.first_terminal(sharedboot.BOUNDARY_STEP_ID)
            if terminal is not None:
                if terminal.get("verdict") != "OK":
                    return "the menu return answered %s %s" % (terminal.get("verdict"),
                                                               terminal.get("msg", ""))
                answered = True
        if answered:
            try:
                with open(os.path.join(root, CHANNEL_FILES[2]), encoding="utf-8",
                          errors="replace") as fh:
                    closed = done in fh.read()
            except OSError:
                closed = False
            if closed and sharedboot.settled_end(boot.read_log(), boot.next_start) is not None:
                logger.info("SharedBoot", "main menu reached boot=%s wall=%.1fs"
                            % (boot.boot_id, runtime.now() - began))
                return ""
        code = runtime.poll_exit(boot.proc)
        if code is not None:
            return "KSP exited (%s) on the way to the main menu" % code
        elapsed = runtime.now() - began
        if elapsed > sharedboot.BOUNDARY_WAIT_SECONDS:
            return "no main menu within %.0f s" % elapsed
        runtime.sleep(hlib.seam_poll_interval(elapsed))


def _judge_shared_lane(spec: Dict, verdict: "hlib.Verdict", end: SharedLaneEnd, logger
                       ) -> Tuple["hlib.Verdict", Dict]:
    """The verdict a shared lane reports, and its result keys. Anything but a clean PASS
    is provisional: INVALID(shared-boot-refly), read by no counter, and the lane flies
    again alone (_pipeline_join)."""
    record = end.record()
    teardown_only: List[str] = []
    earlier: List[str] = []
    if end.log_slice is not None:
        teardown_only = sharedboot.teardown_only_patterns(
            spec, end.log_slice.before_teardown.decode("utf-8", "replace"),
            end.log_slice.data.decode("utf-8", "replace"))
        earlier = sharedboot.earlier_forbidden_patterns(
            spec, end.earlier.decode("utf-8", "replace"))
    reason = sharedboot.provisional_reason(verdict.verdict, verdict.subkind, end.error,
                                           teardown_only, earlier)
    if not reason:
        return verdict, {"sharedBoot": record}
    record.update({"verdict": verdict.verdict, "subkind": verdict.subkind, "reason": reason})
    logger.warn("SharedBoot", "PROVISIONAL scenario=%s boot=%s lane=%d: %s; the lane flies "
                              "again alone" % (spec.get("id"), end.boot_id, end.index, reason))
    return (hlib.Verdict(hlib.VERDICT_INVALID, sharedboot.PROVISIONAL_SUBKIND, False, reason),
            {hlib.RESULT_MODE_KEY: hlib.RESULT_MODE_SHARED_PROVISIONAL, "sharedBoot": record})


class HoldContext:
    """What ``run.py --hold`` hands run_attempt: the hold plan, the ceiling and
    the locks the hold loop keeps alive."""

    def __init__(self, plan: "watchlane.HoldPlan", max_minutes: float,
                 lock_path: Optional[str], selection: str):
        self.plan = plan
        self.max_minutes = max_minutes
        self.lock_path = lock_path
        self.selection = selection


def _hold_until_closed(proc, runtime: Runtime, logger: HarnessLogger,
                       hold: HoldContext) -> Tuple[str, float, Optional[int]]:
    """Keep the game open until KSP exits, a stop request lands or the ceiling
    runs out. Heartbeats the machine and slot locks so a long hold never loses
    them. Returns (end reason, held seconds, exit code)."""
    start = runtime.now()
    last_beat = start
    last_status = start
    ceiling = max(0.0, float(hold.max_minutes)) * 60.0
    logger.info("Hold", "HOLDING: the game stays open until you close KSP "
                        "(ceiling %g min, 0 = none; drop %s to end it early)"
                % (hold.max_minutes, stop_request_path()))
    while True:
        code = runtime.poll_exit(proc)
        now = runtime.now()
        held = now - start
        stop = code is None and consume_stop_request(logger)
        reason = watchlane.decide_hold_end(held, ceiling, code is not None, stop)
        if reason is not None:
            if reason != watchlane.END_OWNER_CLOSED:
                logger.warn("Hold", "hold ended reason=%s after %.0fs; closing KSP pid=%s"
                            % (reason, held, getattr(proc, "pid", "?")))
                runtime.kill_tree(proc)
                _wait_for_killed_exit(proc, runtime, logger, "Hold")
                code = runtime.poll_exit(proc)
            else:
                logger.info("Hold", "KSP closed (exit=%s) after a %.0fs hold" % (code, held))
            return reason, held, code
        if now - last_beat >= watchlane.HOLD_HEARTBEAT_SECONDS:
            last_beat = now
            if not heartbeat_run_lock(hold.lock_path, runtime, logger,
                                      selection=hold.selection):
                logger.warn("Hold", "the machine lock is no longer held by this run; "
                                    "the hold goes on, but nothing else should launch "
                                    "beside this KSP")
            heartbeat_slot_locks(runtime, logger, hold.selection)
        if now - last_status >= watchlane.HOLD_STATUS_LOG_SECONDS:
            last_status = now
            logger.info("Hold", "still holding: %.0f min" % (held / 60.0))
        runtime.sleep(POLL_INTERVAL_SECONDS)


def _stitch_after_drive(proc, instance_dir: str, boots: int, runtime: Runtime,
                        logger: HarnessLogger) -> None:
    """Stitch a multi-boot attempt's logs once its last KSP is gone (a still-dying tree
    would hold KSP.log open); a tree still alive after the bounded wait is stitched
    anyway, and a failed stitch keeps the set-aside files (stitch_boot_logs warns)."""
    if runtime.poll_exit(proc) is None:
        _wait_for_killed_exit(proc, runtime, logger, "Relaunch")
    stitch_boot_logs(instance_dir, boots, logger)


def _finish_hold(spec: Dict, profile, started: str, start_wall: float,
                 runtime: Runtime, admission_rec: Dict, drive: "DriveResult", proc,
                 run_save_name: str, instance_dir: str, run_id: str,
                 hold: HoldContext, logger: HarnessLogger) -> Dict:
    """Hold (when the drive reached the hold point), then write the OBSERVED
    record: no verifier chain, collect-logs + artifacts as on any non-PASS run,
    and nothing a coverage / flake / index reader counts (``mode = "hold"``)."""
    held_seconds: Optional[float] = None
    if drive.boot_crashed:
        end_reason = watchlane.END_BOOT_CRASH
    elif drive.boot_hung:
        end_reason = watchlane.END_BOOT_HANG
    elif drive.exit_code is not None or not drive.hold_reached:
        end_reason = watchlane.END_CLOSED_DURING_SETUP
    else:
        end_reason, held_seconds, code = _hold_until_closed(proc, runtime, logger, hold)
        drive.exit_code = code
    if drive.boots > 1:
        _stitch_after_drive(proc, instance_dir, drive.boots, runtime, logger)
    setup_complete = (drive.hold_reached and drive.hold_unmet_step is None
                      and end_reason not in (watchlane.END_CLOSED_DURING_SETUP,
                                             watchlane.END_BOOT_CRASH,
                                             watchlane.END_BOOT_HANG))
    verdict_s, subkind, note = watchlane.classify_hold(end_reason, setup_complete)
    # Positional on purpose: a hold result is never indexed, so its note is not one
    # of the run index's note producers (test_runindex.NoteProducerSourceSyncTests).
    verdict = hlib.Verdict(verdict_s, subkind, False, note, False, note)
    logger.info("Classify", "hold run verdict=%s subkind=%s endReason=%s setupComplete=%s"
                % (verdict_s, subkind or "-", end_reason, setup_complete))
    extra = {hlib.RESULT_MODE_KEY: hlib.RESULT_MODE_HOLD,
             "hold": watchlane.build_hold_block(hold.plan, end_reason, setup_complete,
                                                held_seconds, drive.hold_unmet_step,
                                                hold.max_minutes)}
    return _finish_result(spec, profile, 1, started, start_wall, runtime, verdict,
                          admission_rec, drive, None, run_save_name, instance_dir,
                          logger, run_id=run_id, result_extra=extra)


def _verify_classify_finish(spec: Dict, profile, attempt: int, started: str,
                            start_wall: float, runtime: Runtime, admission_rec: Dict,
                            drive: "DriveResult", run_save_name: str, verify_root: str,
                            prior_boot_crashed: bool, seed_capture: "SeedCapture",
                            run_id: str, logger,
                            post_quit_copy: Optional["_PostQuitCopy"] = None,
                            shared_end: Optional["SharedLaneEnd"] = None) -> Dict:
    """Everything after the lane's KSP exited: the verifier chain, classification
    and the result / artifact writes. ``verify_root`` is the instance dir on the
    serial path, or the private post-quit copy (same layout) on the pipelined one;
    nothing here reads any other instance path."""
    scenario_id = spec.get("id")
    # ---- VERIFY ------------------------------------------------------
    facts = run_verifiers(spec, verify_root, run_save_name, drive, runtime, logger,
                          seed_capture=seed_capture, run_id=run_id)
    if post_quit_copy is not None:
        _remap_post_quit_paths(facts["detail"], post_quit_copy)
    driver_facts = facts["driver"]
    # NOTE (N4): v1 flags boot-crash-repeated on ANY second boot-crash. The S7
    # boot-crash SIGNATURE compare (exit code + last KSP.log lines) that would
    # distinguish a deterministic boot crash from two unrelated boot flakes is
    # DEFERRED; here a second consecutive boot-crash attempt is treated as
    # repeated regardless of signature.
    if drive.boot_crashed and prior_boot_crashed:
        driver_facts["boot_crash_repeated"] = True

    # ---- CLASSIFY ----------------------------------------------------
    ef = spec.get("expectedFail", {}) or {}
    bug_id = ef.get("bugId", "") or ""
    ef_subkind = ef.get("subkind", "") or ""
    ef_mismatches = ef.get(hlib.EXPECTED_FAIL_MISMATCHES_KEY)
    base = hlib.classify_verdict(driver_facts, facts["verifiers"], {}, attempt,
                                 (spec.get("retry", {}) or {}).get("policy", "once"))
    # Signature match (S2): expectedFail.subkind narrows the demotion to one
    # PARSEK-FAIL class; an empty subkind falls back to bugId-only matching (any
    # PARSEK-FAIL demotes), warned here at demotion time so the bugId-only scope
    # is visible in the log. An optional expectedFail.mismatches narrows it to
    # ONE defect: the failing verifier's mismatch set must equal the declared one.
    observed_mismatches = hlib.expected_fail_observed_mismatches(
        base.subkind, facts.get("detail"))
    ef_optional = ef.get(hlib.EXPECTED_FAIL_OPTIONAL_MISMATCHES_KEY)
    signature_matched = hlib.expected_fail_signature_matched(
        base.verdict, base.subkind, ef_subkind, ef_mismatches, observed_mismatches,
        ef_optional)
    if (bug_id and ef_mismatches is not None
            and base.verdict == hlib.VERDICT_PARSEK_FAIL and not signature_matched):
        declared = set(ef_mismatches)
        seen = set(observed_mismatches or []) - set(ef_optional or [])
        logger.warn("Classify", "expected-fail bugId=%s mismatch signature not met: "
                                "runSubkind=%s unexpected=%s missing=%s (stays PARSEK-FAIL)"
                    % (bug_id, base.subkind, sorted(seen - declared),
                       sorted(declared - seen)))
    if bug_id and base.verdict == hlib.VERDICT_PARSEK_FAIL and not ef_subkind:
        logger.warn("Classify", "expected-fail bugId=%s has no subkind; matching on bugId only (any PARSEK-FAIL demotes to EXPECTED-FAIL)"
                    % bug_id)
    verdict = hlib.classify_expected_fail(base, bug_id, signature_matched)
    logger.info("Classify", "verdict=%s scenario=%s attempt=%d reason=%s"
                % (verdict.verdict, scenario_id, attempt, verdict.reason))
    if bug_id:
        logger.info("Classify", "expected-fail bugId=%s matched=%s"
                    % (bug_id, verdict.expected_fail_matched))
    if verdict.verdict == hlib.VERDICT_XPASS:
        logger.warn("Classify", "XPASS bugId=%s scenario=%s: confirm bug closed, remove expectedFail key"
                    % (bug_id, scenario_id))

    result_extra = None
    if shared_end is not None:
        verdict, result_extra = _judge_shared_lane(spec, verdict, shared_end, logger)
    return _finish_result(spec, profile, attempt, started, start_wall, runtime,
                          verdict, admission_rec, drive, facts, run_save_name,
                          verify_root, logger, run_id=run_id,
                          post_quit_copy=post_quit_copy, result_extra=result_extra)


def _terminal_result(spec, profile, attempt, started, start_wall, runtime, verdict,
                     admission, logger, run_id, drive=None, facts=None, result_extra=None):
    """Build + write a result for an early-refusal path (no launch / no verify)."""
    return _finish_result(spec, profile, attempt, started, start_wall, runtime, verdict,
                          admission, drive, facts, None, None, logger, run_id=run_id,
                          result_extra=result_extra)


# ---------------------------------------------------------------------------
# V3 always-collect artifacts + contact sheet (design-testing-unified section 6,
# V3). The heavy non-PASS collect-logs snapshot is UNCHANGED; this is the light
# UNCONDITIONAL step -- a green run is exactly the run a human wants to scan, and
# before this nothing durable survived a PASS but the result JSON. Both steps are
# failure-isolated by construction: artifact or sheet trouble degrades to a Warn
# and NEVER touches the verdict (verdict-neutrality is the V3 contract).
# ---------------------------------------------------------------------------


_EMPTY_ARTIFACTS: Dict = {"ran": False, "shotsDir": None, "kspLog": False,
                          "kspLogTruncated": False, "screenshots": 0,
                          "screenshotsSkipped": 0, "renderManifest": False,
                          "ghostSamples": False}

# M-A7: the produced render manifest is a KSP-root artifact like the results file.
# The cap is deliberately far below the KSP.log cap - the accumulation core's own
# record caps hold a real export to a few hundred KB, so anything past this is a
# runaway export and the head is the diagnostic part of it.
ARTIFACT_RENDER_MANIFEST_CAP_BYTES = 4 * 1024 * 1024


def _copy_bounded(src, out, limit: int) -> int:
    """Stream at most ``limit`` bytes from ``src`` to ``out``; returns bytes
    copied. The BOUND is the point (review MINOR 3): the source KSP.log can
    GROW between the size snapshot and the copy (a not-fully-reaped KSP child
    still appending at high warp), and an unbounded copyfileobj would then
    bust the cap and falsify the truncation marker."""
    copied = 0
    while copied < limit:
        chunk = src.read(min(1024 * 1024, limit - copied))
        if not chunk:
            break
        out.write(chunk)
        copied += len(chunk)
    return copied


def _plan_run_screenshots(screenshots_dir: str, run_start_epoch: float
                          ) -> Optional[Tuple[List[str], int, int]]:
    """``hlib.select_run_screenshots`` over the files in ``screenshots_dir``, or None
    when the dir is absent. Shared by the artifact step and the pipelined post-quit
    copy, which selects at copy time and copies only the selected files."""
    if not os.path.isdir(screenshots_dir):
        return None
    candidates = []
    for name in sorted(os.listdir(screenshots_dir)):
        path = os.path.join(screenshots_dir, name)
        if os.path.isfile(path):
            try:
                st = os.stat(path)
                candidates.append((name, st.st_mtime, st.st_size))
            except OSError:
                continue
    return hlib.select_run_screenshots(candidates, run_start_epoch)


def _put_only_log(tmp: str, dst: str) -> None:
    """Give a slim run's one log its name. A rename that stays refused becomes a copy: no
    other folder has this log."""
    try:
        slimrun.replace_patiently(tmp, dst)
    except PermissionError:
        shutil.copyfile(tmp, dst)
        try:
            os.remove(tmp)
        except OSError:
            pass  # a leftover .harness-tmp beside the log


def _collect_run_artifacts(run_id: str, instance_dir: Optional[str],
                           run_start_epoch: float, logger: HarnessLogger,
                           screenshot_plan: Optional[Tuple[List[str], int, int]] = None,
                           slim: bool = False, log_dir: Optional[str] = None) -> Dict:
    """Copy the run's KSP.log (bounded, hlib.plan_artifact_log_copy) and any
    run-window Screenshots/ images (hlib.select_run_screenshots) into
    ``results/<runId>_shots/``, then run the shots-dir retention pass
    (hlib.select_shots_dirs_to_prune). Returns the additive ``artifacts``
    result block. ``screenshot_plan`` is the selection the pipelined post-quit
    copy already made (its Screenshots/ holds only the selected files). ``slim``
    writes ``KSP.log.gz`` instead, whole up to ``slimrun.LOG_CAP_BYTES``, into ``log_dir``
    when given (the collect-logs folder, which the retention pass never prunes) with a
    pointer in the shots dir."""
    artifacts: Dict = dict(_EMPTY_ARTIFACTS)
    if not instance_dir:
        return artifacts
    try:
        shots_dir = os.path.join(RESULTS_DIR, "%s_shots" % run_id)
        os.makedirs(shots_dir, exist_ok=True)
        artifacts["ran"] = True
        artifacts["shotsDir"] = os.path.basename(shots_dir)

        # (1) KSP.log, bounded. Oversize keeps head + tail with an explicit
        # marker line (rationale on the hlib constants). Written tmp+rename
        # (review NIT 9) so a mid-copy death never leaves a TORN KSP.log that
        # the sheet would then render as the run's authoritative key lines.
        # EVERY copy leg is byte-bounded (review MINOR 3): the source can grow
        # under us, and the bound is what keeps the artifact <= cap + marker.
        log_src = os.path.join(instance_dir, "KSP.log")
        if os.path.isfile(log_src):
            size = os.path.getsize(log_src)
            dst = os.path.join(shots_dir, "KSP.log")
            if slim:
                cap = slimrun.LOG_CAP_BYTES
                plan = hlib.plan_artifact_log_copy(size, cap, slimrun.LOG_HEAD_BYTES,
                                                   cap - slimrun.LOG_HEAD_BYTES)
                dst = os.path.join(log_dir or shots_dir, hlib.RESULTS_ARCHIVE_KSP_LOG_NAME)
                artifacts["kspLogGzip"] = True
            else:
                cap = hlib.ARTIFACT_LOG_CAP_BYTES
                plan = hlib.plan_artifact_log_copy(size)
            tmp = dst + ".harness-tmp"
            with open(log_src, "rb") as src, \
                    (gzip.open(tmp, "wb", compresslevel=6) if slim
                     else open(tmp, "wb")) as out:
                if plan.copy_all:
                    copied = _copy_bounded(src, out, cap)
                    if src.read(1):
                        # The file outgrew its copy-all snapshot past the cap
                        # mid-copy; say so instead of silently cutting.
                        out.write(("\n[harness-artifact] KSP.log grew past the "
                                   "%d-byte cap during the copy; remainder dropped\n"
                                   % cap).encode("utf-8"))
                else:
                    _copy_bounded(src, out, plan.head_bytes)
                    out.write(("\n[harness-artifact] KSP.log TRUNCATED for the "
                               "contact-sheet copy: original %d bytes, kept first "
                               "%d + last %d (hlib.ARTIFACT_LOG_CAP_BYTES)\n"
                               % (size, plan.head_bytes, plan.tail_bytes)).encode("utf-8"))
                    src.seek(max(plan.head_bytes, size - plan.tail_bytes))
                    _copy_bounded(src, out, plan.tail_bytes)
                    if src.read(1):
                        # Review NEW-2: the tail region was computed from the
                        # size SNAPSHOT; a source that grew mid-copy means the
                        # kept slice is NOT the real end of the log. Say so --
                        # a reader must not trust a mid-log slice as the
                        # teardown/BATCH_COMPLETE tail.
                        out.write(("\n[harness-artifact] KSP.log GREW during the "
                                   "copy (snapshot %d bytes); the kept tail region "
                                   "is from the snapshot, NOT the real end of the "
                                   "log\n" % size).encode("utf-8"))
                    artifacts["kspLogTruncated"] = True
            if slim:
                _put_only_log(tmp, dst)
                if log_dir:
                    _point_at_log([shots_dir], dst, logger)
            else:
                os.replace(tmp, dst)
            artifacts["kspLog"] = True

        # (2) Screenshots stamped inside this run's wall-clock window (the
        # instance dir accumulates across runs; V4's capture verbs will feed
        # this -- today it is usually empty and that is fine). A GUI-tree dump
        # (<label>.gui.json, written into the same directory by GuiTreeRecorder)
        # rides along: hlib.ARTIFACT_SHOTS_SUFFIXES carries that suffix too.
        screenshots_dir = os.path.join(instance_dir, "Screenshots")
        plan = (screenshot_plan if screenshot_plan is not None
                else _plan_run_screenshots(screenshots_dir, run_start_epoch))
        if plan is not None:
            selected, prior, over_cap = plan
            copy_missed = 0
            for name in selected:
                try:
                    shutil.copy2(os.path.join(screenshots_dir, name), shots_dir)
                    artifacts["screenshots"] += 1
                except OSError:
                    copy_missed += 1
            # skipped = this run's captures that did NOT land in the snapshot
            # (cap-dropped or copy-failed); prior-run files are not "skipped",
            # they belong to older runs and are only logged.
            artifacts["screenshotsSkipped"] = over_cap + copy_missed
            if prior or over_cap or copy_missed:
                logger.verbose("Artifacts", "screenshots skipped: %d prior-run, %d over-cap, %d copy-failed"
                               % (prior, over_cap, copy_missed))

        # (2b) The M-A7 render manifest, bounded + tmp+rename like the log copy.
        # A PASS runs no collect-logs and the instance root is overwritten by the
        # next boot, so without this leg a green run's manifest - the ONE artifact
        # a report-only composition row exists to produce - dies with that boot.
        manifest_src = os.path.join(instance_dir, RENDER_MANIFEST_FILENAME)
        if os.path.isfile(manifest_src):
            dst = os.path.join(shots_dir, RENDER_MANIFEST_FILENAME)
            tmp = dst + ".harness-tmp"
            with open(manifest_src, "rb") as src, open(tmp, "wb") as out:
                _copy_bounded(src, out, ARTIFACT_RENDER_MANIFEST_CAP_BYTES)
                if src.read(1):
                    out.write(("\n[harness-artifact] %s TRUNCATED at the %d-byte "
                               "cap; the copy is a HEAD slice, not the whole "
                               "export\n" % (RENDER_MANIFEST_FILENAME,
                                             ARTIFACT_RENDER_MANIFEST_CAP_BYTES))
                              .encode("utf-8"))
            os.replace(tmp, dst)
            artifacts["renderManifest"] = True

        # (2c) The ghost samples, whole: the sampler itself stops at its byte budget
        # (GhostSampleLog.MaxFileBytes), and a cut file could not be compared.
        samples_src = os.path.join(instance_dir, GHOST_SAMPLES_FILENAME)
        if os.path.isfile(samples_src):
            shutil.copy2(samples_src, shots_dir)
            artifacts["ghostSamples"] = True

        logger.info("Artifacts", "artifacts collected run=%s kspLog=%s truncated=%s screenshots=%d renderManifest=%s ghostSamples=%s -> %s"
                    % (run_id, artifacts["kspLog"], artifacts["kspLogTruncated"],
                       artifacts["screenshots"], artifacts["renderManifest"],
                       artifacts["ghostSamples"],
                       shots_dir))
    except Exception as exc:  # noqa: BLE001 - failure isolation by design (V3)
        logger.warn("Artifacts", "artifact collection FAILED run=%s (%s: %s); "
                                 "snapshot degraded, verdict unaffected"
                    % (run_id, type(exc).__name__, exc))
    # (3) Retention (review MAJOR 1): results/ is gitignored and nothing else
    # ever prunes it, so the heavy *_shots dirs are bounded here -- newest-first
    # keep window, this run's own dir always protected. The KB-scale history
    # (result JSONs, summary, contact HTML -- which already embeds the extracted
    # key lines as text) is never touched. In its OWN try (review NEW-5): a
    # FAILED copy is exactly when pruning matters most (disk full fails the
    # copy; skipping the prune would then keep the disk full run after run).
    try:
        _prune_shots_dirs("%s_shots" % run_id, logger)
    except Exception as exc:  # noqa: BLE001 - failure isolation by design (V3)
        logger.warn("Artifacts", "shots-dir retention FAILED run=%s (%s: %s); "
                                 "verdict unaffected" % (run_id, type(exc).__name__, exc))
    return artifacts


def _dir_size_bytes(path: str) -> int:
    total = 0
    for root, _dirs, files in os.walk(path):
        for f in files:
            try:
                total += os.path.getsize(os.path.join(root, f))
            except OSError:
                continue
    return total


# The cited minutes, read again after this long: a tier run of many hours must see the
# documents written meanwhile, and one reading goes over every worktree on the PC.
CITATIONS_MAX_AGE_SECONDS = 1800.0
# (read at, umbrella, minutes); None for the minutes when they could not be read.
_citations_cache: Optional[Tuple[float, str, Optional[Set[str]]]] = None


def _cited_minutes(logger: HarnessLogger) -> Optional[Set[str]]:
    """Every flight minute the documents name (tools/trim_results.py ``collect_citations``,
    the source the trim by age uses). None when they cannot be read in full."""
    global _citations_cache
    umbrella = _CTX.umbrella_root or DEFAULT_UMBRELLA_ROOT
    now = time.monotonic()
    if (_citations_cache is not None and _citations_cache[1] == umbrella
            and now - _citations_cache[0] < CITATIONS_MAX_AGE_SECONDS):
        return _citations_cache[2]
    try:
        cited: Optional[Set[str]] = _load_trim_results_module().collect_citations(
            WORKTREE_ROOT, umbrella)
    except Exception as exc:  # noqa: BLE001 - unreadable documents keep every old flight
        logger.warn("Trim", "the documents that cite flights could not be read (%s: %s)"
                    % (type(exc).__name__, exc))
        cited = None
    _citations_cache = (now, umbrella, cited)
    return cited


def _drop_cited_runs(prune: Sequence[str], tag: str, logger: HarnessLogger) -> List[str]:
    """``prune`` (names of ``results/<runId>_*`` dirs past a count budget) without the
    flights that stay: marked ``<runId>.keep`` or named by a document
    (resultstrim.select_uncited). The documents are read only when a dated dir would go."""
    left = [n for n in prune if not any(
        os.path.exists(os.path.join(RESULTS_DIR, run_id + resultstrim.KEEP_MARKER_SUFFIX))
        for run_id in [(resultstrim.split_bulky_dir(n) or ("",))[0]] if run_id)]
    if any(resultstrim.citation_stamps(n) for n in left):
        left = resultstrim.select_uncited(left, _cited_minutes(logger))
    if len(left) < len(prune):
        logger.info(tag, "retention kept %d old dir(s) past the budget: cited by a document, "
                         "marked keep, or the documents could not be read"
                    % (len(prune) - len(left)))
    return left


def _prune_shots_dirs(protect_name: str, logger: HarnessLogger) -> None:
    """Remove the oldest ``results/*_shots`` dirs past the retention budget
    (hlib.select_shots_dirs_to_prune; the current run's dir is always kept, and so is
    one a document cites, ``_drop_cited_runs``).
    Skipped in a ``--slot`` child: a sibling child may be writing the dir this
    would prune; the runner sweeps once at its end (``run.py --sweep-results``)."""
    if _CTX.slot_mode:
        logger.verbose("Artifacts", "shots-dir retention skipped (slot mode; the runner sweeps)")
        return
    entries = []
    for name in os.listdir(RESULTS_DIR):
        if not name.endswith("_shots"):
            continue
        path = os.path.join(RESULTS_DIR, name)
        if not os.path.isdir(path):
            continue
        try:
            mtime = os.path.getmtime(path)
        except OSError:
            continue
        entries.append((name, mtime, _dir_size_bytes(path)))
    prune = _drop_cited_runs(
        hlib.select_shots_dirs_to_prune(entries, protect_name=protect_name), "Artifacts", logger)
    for name in prune:
        shutil.rmtree(os.path.join(RESULTS_DIR, name), ignore_errors=True)
    if prune:
        logger.info("Artifacts", "retention pruned %d old shots dir(s) "
                                 "(keep newest %d dirs / %d MiB total): %s"
                    % (len(prune), hlib.ARTIFACT_SHOTS_KEEP_DIRS,
                       hlib.ARTIFACT_SHOTS_MAX_TOTAL_BYTES // (1024 * 1024),
                       ", ".join(prune[:5]) + (" ..." if len(prune) > 5 else "")))


# ---------------------------------------------------------------------------
# Part ghost parity: the harvest leg and the verifier's directory reader
# (docs/dev/design-part-ghost-parity.md section 5.1; decisions in hlib / partparity).
# ---------------------------------------------------------------------------


def _move_dir(src: str, dst: str) -> str:
    """Rename ``src`` to ``dst``; across volumes copy then delete. Returns "moved" or
    "copied"; raises on any other failure (the caller records it)."""
    try:
        os.rename(src, dst)
        return "moved"
    except OSError as exc:
        if not hlib.partparity_move_needs_copy(exc.errno, getattr(exc, "winerror", None)):
            raise
    shutil.copytree(src, dst)
    shutil.rmtree(src)
    return "copied"


def _harvest_part_parity(spec: Dict, run_id: str, instance_dir: Optional[str],
                         logger: HarnessLogger) -> Optional[Dict]:
    """Move ``<instance>/parsek-partparity/<label>/`` for every label the spec's
    PartParitySweep steps name into ``results/<runId>_partparity/<label>/``, then run
    the part parity retention pass. Returns the harvest record (None for a lane with
    no sweep step). Never raises: a failed move is recorded on its label, and the
    verifier's completeness check then reds the lane INVALID(parity-incomplete)."""
    labels = partparity.sweep_labels(spec)
    if not labels or not instance_dir:
        return None
    dest_root = os.path.join(RESULTS_DIR, hlib.partparity_results_dir_name(run_id))
    source_root = os.path.join(instance_dir, hlib.PARTPARITY_INSTANCE_ROOT)
    record: Dict = {"dir": os.path.basename(dest_root), "labels": []}
    try:
        present = [l for l in labels if os.path.isdir(os.path.join(source_root, l))]
        plan = hlib.plan_part_parity_harvest(labels, present)
        for entry in plan:
            row = {"label": entry.label, "result": "absent", "files": 0, "bytes": 0}
            record["labels"].append(row)
            if entry.action != "move":
                logger.warn("PartParity", "harvest run=%s label=%s: absent (no %s/%s in the "
                                          "instance; the sweep never wrote it)"
                            % (run_id, entry.label, hlib.PARTPARITY_INSTANCE_ROOT, entry.label))
                continue
            src = os.path.join(source_root, entry.label)
            dst = os.path.join(dest_root, entry.label)
            try:
                os.makedirs(dest_root, exist_ok=True)
                shutil.rmtree(dst, ignore_errors=True)
                t0 = time.monotonic()
                row["result"] = _move_dir(src, dst)
                row["files"] = _dir_file_count(dst)
                row["bytes"] = _dir_size_bytes(dst)
                logger.info("PartParity", "harvest run=%s label=%s result=%s files=%d bytes=%d "
                                          "wall=%.2fs -> %s"
                            % (run_id, entry.label, row["result"], row["files"], row["bytes"],
                               time.monotonic() - t0, dst))
            except Exception as exc:  # noqa: BLE001 - recorded, the verifier reds it
                row["result"] = "failed"
                row["reason"] = "%s: %s" % (type(exc).__name__, exc)
                logger.warn("PartParity", "harvest run=%s label=%s FAILED (%s); the partParity "
                                          "row will read the label as not harvested"
                            % (run_id, entry.label, row["reason"]))
    except Exception as exc:  # noqa: BLE001 - failure isolation; the row reds incomplete
        record["error"] = "%s: %s" % (type(exc).__name__, exc)
        logger.warn("PartParity", "harvest run=%s FAILED (%s)" % (run_id, record["error"]))
    try:
        _prune_partparity_dirs(os.path.basename(dest_root), logger)
    except Exception as exc:  # noqa: BLE001 - retention never touches a verdict
        logger.warn("PartParity", "part parity retention FAILED run=%s (%s: %s); verdict "
                                  "unaffected" % (run_id, type(exc).__name__, exc))
    return record


def _prune_partparity_dirs(protect_name: str, logger: HarnessLogger) -> None:
    """Take the green parts' pictures out of the oldest ``results/*_partparity`` dirs past
    the retention budget (hlib.select_partparity_dirs_to_prune; the current run's dir is
    always kept). Pictures of a part that failed, warned or was flagged in any judged sweep
    here stay (owner rule), and so does a sweep with pictures and no readable verdicts; a sweep
    with nothing to keep goes whole.
    Skipped in a ``--slot`` child, like the shots pass; the runner sweeps once."""
    if _CTX.slot_mode:
        logger.verbose("PartParity", "part parity retention skipped (slot mode; the runner "
                                     "sweeps)")
        return
    if not os.path.isdir(RESULTS_DIR):
        return
    entries = []
    for name in os.listdir(RESULTS_DIR):
        if not name.endswith(hlib.PARTPARITY_RESULTS_DIR_SUFFIX):
            continue
        path = os.path.join(RESULTS_DIR, name)
        if not os.path.isdir(path) or _is_link(path):
            continue
        try:
            mtime = os.path.getmtime(path)
        except OSError:
            continue
        entries.append((name, mtime, _dir_size_bytes(path)))
    prune = hlib.select_partparity_dirs_to_prune(entries, protect_name=protect_name)
    if not prune:
        return
    sweeps = {name: _read_sweep_pictures(os.path.join(RESULTS_DIR, name))
              for name, _mtime, _size in entries}
    flagged = {part for labels in sweeps.values() for _dir, pics in labels
               if pics is not None for part in pics.flagged_parts}
    whole, thinned, removed = [], [], 0
    for name in prune:
        path = os.path.join(RESULTS_DIR, name)
        green: List[Tuple[str, List[str]]] = []
        keeps = False
        for label_dir, pics in sweeps[name]:
            pictures = [n for n in os.listdir(label_dir)
                        if n.lower().endswith(partparity.PICTURE_SUFFIXES)]
            go = [] if pics is None else partparity.select_green_pictures(pictures, pics, flagged)
            keeps = keeps or len(go) < len(pictures)
            if go:
                green.append((label_dir, go))
        if not keeps:
            shutil.rmtree(path, ignore_errors=True)
            whole.append(name)
            continue
        for label_dir, go in green:
            try:
                with open(os.path.join(label_dir, partparity.THINNED_MARKER), "w",
                          encoding="utf-8") as fh:
                    fh.write("The pictures of green parts were removed by run.py's retention.\n")
            except OSError:
                continue
            for picture in go:
                try:
                    os.remove(os.path.join(label_dir, picture))
                    removed += 1
                except OSError:
                    pass
        if green:
            thinned.append(name)
    if whole or thinned:
        logger.info("PartParity", "retention past the newest %d dirs / %d MiB: removed %d old "
                                  "part parity dir(s) whole, took %d green picture(s) out of %d "
                                  "that hold red or yellow parts: %s"
                    % (hlib.PARTPARITY_KEEP_DIRS,
                       hlib.PARTPARITY_MAX_TOTAL_BYTES // (1024 * 1024), len(whole), removed,
                       len(thinned), ", ".join((whole + thinned)[:5])
                       + (" ..." if len(whole + thinned) > 5 else "")))


def _is_link(path: str) -> bool:
    return os.path.islink(path) or getattr(os.path, "isjunction", lambda _p: False)(path)


def _read_sweep_pictures(sweep_root: str
                         ) -> List[Tuple[str, "Optional[partparity.SweepPictures]"]]:
    """``(label dir, its verdicts)`` for each label of one ``*_partparity`` dir; None where
    the verdicts file is missing or unreadable, and for a link (nothing goes behind one)."""
    out = []
    for label in sorted(os.listdir(sweep_root)):
        label_dir = os.path.join(sweep_root, label)
        if not os.path.isdir(label_dir):
            continue
        try:
            with open(os.path.join(label_dir, partparity.VERDICTS_FILE), "r",
                      encoding="utf-8") as fh:
                doc = json.load(fh)
        except (OSError, ValueError):
            doc = None
        if _is_link(label_dir):
            doc = None
        out.append((label_dir, partparity.read_sweep_pictures(doc)))
    return out


def _read_text_lines(path: str) -> Tuple[str, ...]:
    if not os.path.isfile(path):
        return ()
    with open(path, "r", encoding="utf-8", errors="replace") as fh:
        return tuple(l.rstrip("\r\n") for l in fh)


def read_part_parity_sweep(label_dir: str, label: str) -> "partparity.SweepInput":
    """The I/O half of the partParity row for one label: list the directory, parse
    the manifest and every sidecar, read inflight.txt / isolate.txt. A sidecar that
    does not parse maps to None (the completeness check names it)."""
    if not os.path.isdir(label_dir):
        return partparity.SweepInput(label, False)
    names = sorted(os.listdir(label_dir))
    manifest = None
    manifest_error = None
    mpath = os.path.join(label_dir, partparity.MANIFEST_FILE)
    if not os.path.isfile(mpath):
        manifest_error = "missing %s" % partparity.MANIFEST_FILE
    else:
        try:
            with open(mpath, "r", encoding="utf-8-sig") as fh:
                manifest = json.load(fh)
            if not isinstance(manifest, dict):
                manifest, manifest_error = None, "not a JSON object"
        except (OSError, ValueError) as exc:
            manifest_error = "%s: %s" % (type(exc).__name__, exc)
    sidecars: Dict[str, Optional[Dict]] = {}
    for name in names:
        if not name.endswith(partparity.SIDECAR_SUFFIX):
            continue
        case_id = name[:-len(partparity.SIDECAR_SUFFIX)]
        try:
            with open(os.path.join(label_dir, name), "r", encoding="utf-8-sig") as fh:
                doc = json.load(fh)
            sidecars[case_id] = doc if isinstance(doc, dict) else None
        except (OSError, ValueError):
            sidecars[case_id] = None
    atlases = tuple(n for n in names if n.endswith(partparity.ATLAS_SUFFIX)
                    and not n.endswith(partparity.THUMB_SUFFIX))
    return partparity.SweepInput(
        label, True, manifest, manifest_error, sidecars, atlases,
        _read_text_lines(os.path.join(label_dir, partparity.INFLIGHT_FILE)),
        _read_text_lines(os.path.join(label_dir, partparity.ISOLATE_FILE)))


_gui_mirror_module = None


def _load_png_reader():
    """``read_png`` of harness/tools/gui_mirror.py, loaded by FILE PATH (the
    contact-sheet rule: no sys.path insert of tools/). The part parity recompute
    decodes the atlases with the same stdlib codec the GUI mirror uses."""
    global _gui_mirror_module
    if _gui_mirror_module is None:
        existing = sys.modules.get("gui_mirror")
        if existing is not None:
            _gui_mirror_module = existing
        else:
            import importlib.util
            path = os.path.join(TOOLS_DIR, "gui_mirror.py")
            spec = importlib.util.spec_from_file_location("gui_mirror", path)
            if spec is None or spec.loader is None:
                raise ImportError("cannot load gui_mirror from %s" % path)
            module = importlib.util.module_from_spec(spec)
            sys.modules["gui_mirror"] = module
            try:
                spec.loader.exec_module(module)
            except BaseException:
                sys.modules.pop("gui_mirror", None)
                raise
            _gui_mirror_module = module
    return _gui_mirror_module.read_png


# The committed P5 baseline and accepted list (design-part-ghost-parity.md section 10).
PARTPARITY_BASELINE_DIR = os.path.join(HARNESS_ROOT, partparity.BASELINE_DIR_NAME)


def load_part_parity_accepted(base_dir: str = PARTPARITY_BASELINE_DIR
                              ) -> Tuple[List["partparity.AcceptedEntry"], List[str]]:
    """``accepted.toml`` -> (entries, errors). An absent file is an empty list."""
    path = os.path.join(base_dir, partparity.ACCEPTED_FILE)
    if not os.path.isfile(path):
        return [], []
    try:
        with open(path, "rb") as fh:
            doc = tomllib.load(fh)
    except (OSError, ValueError, tomllib.TOMLDecodeError) as exc:
        return [], ["%s unreadable (%s: %s)" % (partparity.ACCEPTED_FILE, type(exc).__name__, exc)]
    return partparity.parse_accepted(doc)


def _load_part_parity_section(profile: Optional[str], label: str, base_dir: str,
                              file_name, validate) -> Tuple[Optional[Dict], List[str]]:
    if not profile:
        return None, ["no install profile to pick a baseline file by"]
    path = os.path.join(base_dir, file_name(profile))
    if not os.path.isfile(path):
        return None, []
    try:
        with open(path, "r", encoding="utf-8") as fh:
            doc = json.load(fh)
    except (OSError, ValueError) as exc:
        return None, ["%s unreadable (%s: %s)" % (os.path.basename(path), type(exc).__name__, exc)]
    errors = validate(doc, profile)
    if errors:
        return None, errors[:5]
    section = (doc.get("labels") or {}).get(label)
    return (section if isinstance(section, dict) else None), []


def load_part_parity_baseline_section(profile: Optional[str], label: str,
                                      base_dir: str = PARTPARITY_BASELINE_DIR
                                      ) -> Tuple[Optional[Dict], List[str]]:
    """The label's section of ``baseline-<profile>.json`` -> (section or None, errors).
    An absent file or label is (None, []): the gate names it ``no-baseline``."""
    return _load_part_parity_section(profile, label, base_dir, partparity.baseline_file_name,
                                     partparity.validate_baseline)


def load_part_parity_read_section(profile: Optional[str], label: str,
                                  base_dir: str = PARTPARITY_BASELINE_DIR
                                  ) -> Tuple[Optional[Dict], List[str]]:
    """The label's section of ``read-<profile>.json``, the same way."""
    return _load_part_parity_section(profile, label, base_dir, partparityread.read_file_name,
                                     partparityread.validate_read)


def evaluate_part_parity(spec: Dict, run_id: str, harvest: Optional[Dict],
                         logger: HarnessLogger) -> Optional["partparity.RowResult"]:
    """The partParity row's I/O shell: judge every label the spec sweeps, in place
    under ``results/<runId>_partparity/``, and write each label's
    ``partparity-verdicts.json`` beside it. None for a lane with no sweep step."""
    labels = partparity.sweep_labels(spec)
    if not labels:
        return None
    gating = partparity.gating_armed(spec.get("expectations") or {})
    root = os.path.join(RESULTS_DIR, hlib.partparity_results_dir_name(run_id))
    try:
        read_png = _load_png_reader()
    except Exception as exc:  # noqa: BLE001 - recorded as an instrument problem
        logger.warn("PartParity", "PNG reader unavailable (%s: %s); the recompute cannot run"
                    % (type(exc).__name__, exc))
        read_png = None
    failed = {r.get("label"): r for r in (harvest or {}).get("labels", [])
              if r.get("result") == "failed"}
    accepted, accepted_errors = load_part_parity_accepted()
    results = []
    for label in labels:
        label_dir = os.path.join(root, label)
        sweep = (partparity.SweepInput(label, False) if label in failed
                 else read_part_parity_sweep(label_dir, label))
        profile = partparity.profile_of(sweep.manifest, spec.get("instanceProfile"))
        section, baseline_errors = load_part_parity_baseline_section(profile, label)
        read, read_errors = (None, []) if section is not None or baseline_errors \
            else load_part_parity_read_section(profile, label)
        gate_input = partparity.GateInput(profile, section, tuple(accepted),
                                          tuple(accepted_errors + baseline_errors + read_errors),
                                          read)
        res = partparity.evaluate_sweep(sweep, run_id, gating, read_png,
                                        lambda name, d=label_dir: os.path.join(d, name),
                                        gate_input)
        results.append(res)
        if sweep.present:
            try:
                path = os.path.join(label_dir, partparity.VERDICTS_FILE)
                with open(path, "w", encoding="utf-8", newline="\n") as fh:
                    json.dump(partparity.verdicts_document(res, run_id), fh, indent=1,
                              sort_keys=True)
                    fh.write("\n")
            except OSError as exc:
                logger.warn("PartParity", "verdicts write FAILED label=%s (%s: %s)"
                            % (label, type(exc).__name__, exc))
    return partparity.combine(results, gating)


# ---------------------------------------------------------------------------
# Produced-save snapshot (HARNESS-PRODUCED-SAVE-CLOBBERED-BY-SIBLING-RUN).
#
# The produced save is <instance>/saves/<saveTemplate leaf>, and the leaf is
# shared by every scenario staging from the same template. Staging rmtree's it
# (stage_fixture, step 1) and the machine lock is released when a run ENDS --
# so a sibling session's next run destroys the finished run's output within
# seconds, and the harvest then describes a pad-bound vessel for a flight that
# reached orbit. This step gives every finished run its OWN copy of the bytes,
# taken inside the lock, so nothing can rewrite them afterwards.
#
# Naming follows the *_shots convention exactly: results/<runId>_save/. The
# runId already carries the scenario id, so no second copy of it is spelled into
# the directory name.
# ---------------------------------------------------------------------------

# Aliases, not copies: the pure sweep gates on these exact suffixes, so one
# definition (hlib) has to be the source for both halves.
SAVE_SNAPSHOT_DIR_SUFFIX = hlib.SAVE_SNAPSHOT_DIR_SUFFIX
SAVE_SNAPSHOT_TMP_SUFFIX = hlib.SAVE_SNAPSHOT_TMP_SUFFIX

# The placeholder written before the copy is attempted, and the record an
# instance-locked / invalid-spec row keeps: reason "not-attempted" says the
# phase never got to run at all, which is a different fact from a refusal
# (no-produced-save, spec-opt-out, size-cap, free-disk-floor) or a failure
# (copy-failed <ExcType>).
_EMPTY_SNAPSHOT: Dict = {"ran": False, "path": None, "bytes": 0, "files": 0,
                         "reason": "not-attempted"}


def _dir_file_count(path: str) -> int:
    total = 0
    for _root, _dirs, files in os.walk(path):
        total += len(files)
    return total


def _snapshot_produced_save(run_id: str, spec: Dict, verdict: str,
                            instance_dir: Optional[str],
                            run_save_name: Optional[str],
                            logger: HarnessLogger) -> Dict:
    """Copy this run's produced save into ``results/<runId>_save/``.

    Runs after the verifier chain and collect-logs and BEFORE the machine lock
    is released, which is the whole point: the lock is what keeps a sibling out
    of the instance, and the produced save's useful life starts the moment it is
    dropped. Failure-isolated by construction -- a copy that fails is a Warn and
    ``ran=False``; it never moves the verdict.
    """
    snap = dict(_EMPTY_SNAPSHOT)
    try:
        src = None
        if instance_dir and run_save_name:
            src = os.path.join(instance_dir, "saves", run_save_name)
        present = bool(src) and os.path.isdir(src)
        save_bytes = None
        free_bytes = None
        if present:
            try:
                save_bytes = _dir_size_bytes(src)
            except OSError:
                save_bytes = None
            try:
                os.makedirs(RESULTS_DIR, exist_ok=True)
                free_bytes = shutil.disk_usage(RESULTS_DIR).free
            except OSError:
                free_bytes = None
        decision = hlib.decide_save_snapshot(verdict, spec, save_bytes, free_bytes,
                                             save_present=present)
        snap["reason"] = decision.reason
        if not decision.snapshot:
            logger.info("Snapshot", "produced-save snapshot run=%s result=skipped reason=%s"
                        % (run_id, decision.reason))
            return snap
        dst = os.path.join(RESULTS_DIR, "%s%s" % (run_id, SAVE_SNAPSHOT_DIR_SUFFIX))
        tmp = dst + SAVE_SNAPSHOT_TMP_SUFFIX
        # Copy into a tmp name and rename, so a run killed mid-copy leaves no
        # PARTIAL directory that a later harvest would read as the whole save.
        # The tmp dir it DOES leave is reaped by the stale-tmp sweep in
        # _prune_save_snapshot_dirs on any later run.
        shutil.rmtree(tmp, ignore_errors=True)
        shutil.rmtree(dst, ignore_errors=True)
        shutil.copytree(src, tmp)
        slimrun.replace_patiently(tmp, dst)
        snap["ran"] = True
        # The BASENAME, not the absolute path -- same rule as artifacts.shotsDir:
        # the record must be byte-identical across machines, and the dir is
        # always directly under harness/results/. The absolute path goes in the
        # log line, which is where an operator reads it from.
        snap["path"] = os.path.basename(dst)
        snap["bytes"] = _dir_size_bytes(dst)
        snap["files"] = _dir_file_count(dst)
        logger.info("Snapshot", "produced-save snapshot run=%s result=copied bytes=%d "
                                "files=%d reason=%s path=%s"
                    % (run_id, snap["bytes"], snap["files"], snap["reason"], dst))
    except Exception as exc:  # noqa: BLE001 - failure isolation by design
        snap["ran"] = False
        snap["path"] = None
        snap["reason"] = "copy-failed %s" % type(exc).__name__
        logger.warn("Snapshot", "produced-save snapshot FAILED run=%s (%s: %s); "
                                "the harvest source is the instance save again, "
                                "verdict unaffected" % (run_id, type(exc).__name__, exc))
        shutil.rmtree(os.path.join(RESULTS_DIR,
                                   "%s%s%s" % (run_id, SAVE_SNAPSHOT_DIR_SUFFIX,
                                               SAVE_SNAPSHOT_TMP_SUFFIX)),
                      ignore_errors=True)
    _retain_save_snapshots(run_id, logger)
    return snap


def _keep_slim_save(run_id: str, spec: Dict, verdict: str, instance_dir: str,
                    run_save_name: str, collect_dir: Optional[str],
                    logger: HarnessLogger) -> Optional[Dict]:
    """The produced save of a lane on an operator-local fixture, without the files its
    template holds (slimrun). A run that did not pass keeps it in its collect-logs folder
    (``collect_dir``), which outlives the worktree and the retention pass, and nowhere else;
    any other run in ``results/<runId>_save/``. Returns the ``snapshot`` record, or None when
    it could not be kept that way: the caller then copies the whole save as for any lane."""
    try:
        src = os.path.join(instance_dir, "saves", run_save_name)
        if not os.path.isdir(src):
            return None
        template_name = spec["fixture"]["saveTemplate"]
        slim = slimrun.compare_save(src, os.path.join(HARNESS_ROOT, template_name))
        snap = dict(_EMPTY_SNAPSHOT)
        snap["slim"] = {"template": template_name, "unchangedFiles": len(slim.unchanged),
                        "unchangedBytes": slim.unchanged_bytes}
        if collect_dir:
            dst = os.path.join(collect_dir, "saves", run_save_name)
            snap["reason"] = "kept-in-collect-logs verdict=%s" % verdict
        else:
            dst = os.path.join(RESULTS_DIR, "%s%s" % (run_id, SAVE_SNAPSHOT_DIR_SUFFIX))
            os.makedirs(RESULTS_DIR, exist_ok=True)
            decision = hlib.decide_save_snapshot(verdict, spec, slim.kept_bytes,
                                                 shutil.disk_usage(RESULTS_DIR).free)
            snap["reason"] = decision.reason
            if not decision.snapshot:
                logger.info("Snapshot", "produced-save snapshot run=%s result=skipped reason=%s"
                            % (run_id, decision.reason))
                return snap
            shutil.rmtree(dst, ignore_errors=True)
        slimrun.write_slim_save(slim, dst, run_id, template_name)
        if not collect_dir:
            snap["ran"] = True
            snap["path"] = os.path.basename(dst)
        snap["bytes"] = _dir_size_bytes(dst)
        snap["files"] = _dir_file_count(dst)
        logger.info("Snapshot", "produced-save snapshot run=%s result=slim bytes=%d files=%d "
                                "unchangedFiles=%d unchangedBytes=%d reason=%s path=%s"
                    % (run_id, snap["bytes"], snap["files"], len(slim.unchanged),
                       slim.unchanged_bytes, snap["reason"], dst))
    except Exception as exc:  # noqa: BLE001 - failure isolation by design
        logger.warn("Snapshot", "slim produced-save copy FAILED run=%s (%s: %s); copying the "
                                "whole save, verdict unaffected"
                    % (run_id, type(exc).__name__, exc))
        return None
    _retain_save_snapshots(run_id, logger)
    return snap


def _slim_collect_dir(stdout: str) -> Optional[str]:
    """The folder collect-logs wrote: the last line of its output that is one."""
    for line in reversed((stdout or "").splitlines()):
        if line.strip() and os.path.isabs(line.strip()) and os.path.isdir(line.strip()):
            return line.strip()
    return None


def _point_at_log(folders: Sequence[str], target: str, logger: HarnessLogger) -> bool:
    """Name ``target`` as the run's one KSP.log in every folder; False when one failed."""
    ok = True
    for folder in folders:
        try:
            slimrun.write_where(folder, target)
        except OSError as exc:
            ok = False
            logger.warn("Artifacts", "no KSP.log pointer in %s (%s)" % (folder, exc))
    return ok


def _keep_archived_log_only(result: Dict, archived_dir: str, logger: HarnessLogger) -> None:
    """A slim run's own ``KSP.log.gz`` (in ``_shots``, or in the collect-logs folder of a run
    that did not pass) once the archive holds the same bytes: drop it and point there. Kept
    when anything is in doubt."""
    if not (result.get("artifacts") or {}).get("kspLogGzip"):
        return
    shots = os.path.join(RESULTS_DIR, "%s_shots" % result["runId"])
    local = slimrun.resolve_log(os.path.join(shots, "KSP.log"))
    if local is None:
        return
    archived = os.path.join(archived_dir, hlib.RESULTS_ARCHIVE_KSP_LOG_NAME)
    try:
        if os.path.exists(archived) and os.path.samefile(local, archived):
            return
        if not filecmp.cmp(local, archived, shallow=False):
            raise OSError("the archived copy differs")
        if _point_at_log([shots, os.path.dirname(local)], archived, logger):
            os.remove(local)
            logger.info("Archive", "KSP.log.gz of run=%s kept in the archive only" % result["runId"])
    except OSError as exc:
        logger.warn("Archive", "KSP.log.gz of run=%s stays at %s (%s)"
                    % (result["runId"], local, exc))


def _retain_save_snapshots(run_id: str, logger: HarnessLogger) -> None:
    # Retention in its OWN try (mirroring the shots pass): a copy that failed
    # for want of disk is exactly when pruning matters most.
    try:
        _prune_save_snapshot_dirs("%s%s" % (run_id, SAVE_SNAPSHOT_DIR_SUFFIX), logger)
    except Exception as exc:  # noqa: BLE001 - failure isolation by design
        logger.warn("Snapshot", "save-snapshot retention FAILED run=%s (%s: %s); "
                                "verdict unaffected" % (run_id, type(exc).__name__, exc))


def _snapshot_named_saves(run_id: str, spec: Dict, verdict: str,
                          instance_dir: Optional[str], run_save_name: Optional[str],
                          logger: HarnessLogger) -> Optional[List[Dict]]:
    """Copy each ``[fixture] snapshotSaves`` save into ``results/<runId>_save-<suffix>/``
    (multiplayer T-04) the way _snapshot_produced_save copies the run save: same
    place in the post-quit step (so the pipelined path reads the private copy), the
    same size / free-disk decision, tmp-and-rename, a Warn and ``ran=False`` on a
    failure, then retention. None for a spec without the key (the result keeps no
    ``snapshotSaves`` field); otherwise one record per declared save, in order."""
    declared = hlib.spec_snapshot_saves(spec, run_save_name)
    if not declared:
        return None
    records: List[Dict] = []
    protect: List[str] = []
    for snapshot_save_name, suffix in declared:
        snap = dict(_EMPTY_SNAPSHOT)
        snap["save"] = snapshot_save_name
        dst = os.path.join(RESULTS_DIR, hlib.snapshot_save_dir_name(run_id, suffix))
        tmp = dst + SAVE_SNAPSHOT_TMP_SUFFIX
        protect.extend([os.path.basename(dst), os.path.basename(tmp)])
        try:
            src = None
            if instance_dir:
                src = os.path.join(instance_dir, "saves", snapshot_save_name)
            present = bool(src) and os.path.isdir(src)
            save_bytes = None
            free_bytes = None
            if present:
                try:
                    save_bytes = _dir_size_bytes(src)
                except OSError:
                    save_bytes = None
                try:
                    os.makedirs(RESULTS_DIR, exist_ok=True)
                    free_bytes = shutil.disk_usage(RESULTS_DIR).free
                except OSError:
                    free_bytes = None
            # spec=None: [harvest] snapshotProducedSave names the run save only; a
            # declared save is the spec asking for this copy.
            decision = hlib.decide_save_snapshot(verdict, None, save_bytes, free_bytes,
                                                 save_present=present)
            snap["reason"] = decision.reason
            if not decision.snapshot:
                logger.info("Snapshot", "named-save snapshot run=%s save=%s result=skipped "
                                        "reason=%s" % (run_id, snapshot_save_name,
                                                       decision.reason))
                records.append(snap)
                continue
            for stale in (tmp, dst):
                if os.path.lexists(stale) and not _rmtree_contained(stale, RESULTS_DIR):
                    raise OSError("could not clear %s" % stale)
            shutil.copytree(src, tmp)
            slimrun.replace_patiently(tmp, dst)
            snap.update({"ran": True, "path": os.path.basename(dst),
                         "bytes": _dir_size_bytes(dst), "files": _dir_file_count(dst)})
            logger.info("Snapshot", "named-save snapshot run=%s save=%s result=copied bytes=%d "
                                    "files=%d reason=%s path=%s"
                        % (run_id, snapshot_save_name, snap["bytes"], snap["files"],
                           snap["reason"], dst))
        except Exception as exc:  # noqa: BLE001 - failure isolation by design
            snap.update({"ran": False, "path": None, "bytes": 0, "files": 0,
                         "reason": "copy-failed %s" % type(exc).__name__})
            logger.warn("Snapshot", "named-save snapshot FAILED run=%s save=%s (%s: %s); "
                                    "verdict unaffected" % (run_id, snapshot_save_name,
                                                            type(exc).__name__, exc))
            if os.path.lexists(tmp):
                _rmtree_contained(tmp, RESULTS_DIR)
        records.append(snap)
    try:
        _prune_named_save_snapshot_dirs(protect, logger)
    except Exception as exc:  # noqa: BLE001 - failure isolation by design
        logger.warn("Snapshot", "named-save snapshot retention FAILED run=%s (%s: %s); "
                                "verdict unaffected" % (run_id, type(exc).__name__, exc))
    return records


def _prune_named_save_snapshot_dirs(protect_names: Sequence[str],
                                    logger: HarnessLogger) -> None:
    """Retention for ``results/<runId>_save-<suffix>`` dirs (multiplayer T-04): the
    run save's window per scenario and suffix (hlib.select_snapshot_save_dirs_to_prune; a
    cited run's dir stays, ``_drop_cited_runs``)
    and the stale ``.harness-tmp`` sweep (hlib.select_stale_snapshot_save_tmp_dirs).
    Touches no other name under results/. Skipped in a ``--slot`` child."""
    if _CTX.slot_mode or not os.path.isdir(RESULTS_DIR):
        return
    entries = []
    names = []
    for name in os.listdir(RESULTS_DIR):
        path = os.path.join(RESULTS_DIR, name)
        if not os.path.isdir(path):
            continue
        names.append(name)
        parsed = hlib.parse_snapshot_save_dir_name(name)
        if parsed is None:
            continue
        try:
            mtime = os.path.getmtime(path)
        except OSError:
            continue
        entries.append((name, _scenario_id_of_snapshot_dir(
            name, hlib.SNAPSHOT_SAVE_DIR_INFIX + parsed[1]), mtime))
    removed = []
    for name in (_drop_cited_runs(hlib.select_snapshot_save_dirs_to_prune(entries, protect_names),
                                  "Snapshot", logger)
                 + hlib.select_stale_snapshot_save_tmp_dirs(names, protect_names)):
        if _rmtree_contained(os.path.join(RESULTS_DIR, name), RESULTS_DIR):
            removed.append(name)
    if removed:
        logger.info("Snapshot", "retention removed %d old named-save snapshot(s) "
                                "(keep newest %d per scenario and save): %s"
                    % (len(removed), hlib.SAVE_SNAPSHOT_KEEP_PER_SCENARIO,
                       ", ".join(removed[:5]) + (" ..." if len(removed) > 5 else "")))


def _scenario_id_of_snapshot_dir(name: str, suffix: str = SAVE_SNAPSHOT_DIR_SUFFIX) -> str:
    """The scenario a ``<runId>_save`` (or ``<runId><suffix>``) dir belongs to, read
    from that run's own result JSON. Authoritative rather than parsed out of the
    run-id grammar; an unreadable / absent record returns "" and the retention pass
    then buckets the dir alone, so it is never pruned by another scenario's budget."""
    run_id = name[:-len(suffix)]
    try:
        with open(os.path.join(RESULTS_DIR, "%s.json" % run_id), "r",
                  encoding="utf-8") as fh:
            sid = json.load(fh).get("scenarioId")
        return sid if isinstance(sid, str) else ""
    except (OSError, ValueError):
        return ""


def _prune_save_snapshot_dirs(protect_name: str, logger: HarnessLogger) -> None:
    """Remove ``results/*_save`` dirs past the PER-SCENARIO keep window
    (hlib.select_save_snapshot_dirs_to_prune; the current run's dir is always
    kept, and so is one a document cites, ``_drop_cited_runs``), and sweep orphaned
    ``results/*_save.harness-tmp`` dirs left by a run killed mid-copy
    (hlib.select_stale_save_snapshot_tmp_dirs_to_sweep; the current run's own tmp
    name is never swept). Touches nothing but those two
    name shapes directly under results/. Skipped in a ``--slot`` child (a
    sibling child's copy in progress is not stale); the runner sweeps once."""
    if _CTX.slot_mode:
        logger.verbose("Snapshot", "save-snapshot retention skipped (slot mode; the runner "
                                   "sweeps)")
        return
    if not os.path.isdir(RESULTS_DIR):
        return
    entries = []
    all_dir_names = []
    for name in os.listdir(RESULTS_DIR):
        path = os.path.join(RESULTS_DIR, name)
        if not os.path.isdir(path):
            continue
        # Every directory name goes to the tmp sweep; the NAME pattern is the
        # gate there, so a _shots dir or a contact-sheet folder can never be
        # selected.
        all_dir_names.append(name)
        if not name.endswith(SAVE_SNAPSHOT_DIR_SUFFIX):
            continue
        try:
            mtime = os.path.getmtime(path)
        except OSError:
            continue
        entries.append((name, _scenario_id_of_snapshot_dir(name), mtime))
    prune = _drop_cited_runs(
        hlib.select_save_snapshot_dirs_to_prune(entries, protect_name=protect_name), "Snapshot", logger)
    for name in prune:
        target = os.path.join(RESULTS_DIR, name)
        # Belt-and-braces: only ever a *_save directory directly under results/.
        if not name.endswith(SAVE_SNAPSHOT_DIR_SUFFIX) or not os.path.isdir(target):
            continue
        shutil.rmtree(target, ignore_errors=True)
    if prune:
        logger.info("Snapshot", "retention pruned %d old save snapshot(s) "
                                "(keep newest %d per scenario): %s"
                    % (len(prune), hlib.SAVE_SNAPSHOT_KEEP_PER_SCENARIO,
                       ", ".join(prune[:5]) + (" ..." if len(prune) > 5 else "")))
    # The stale-tmp sweep. Retention above never sees these names (they do not
    # end in _save), and only a later run reproducing the SAME runId would
    # overwrite one, so without this pass a mid-copy kill leaks a whole save's
    # worth of bytes permanently.
    tmp_protect = protect_name + SAVE_SNAPSHOT_TMP_SUFFIX
    stale_tmp = hlib.select_stale_save_snapshot_tmp_dirs_to_sweep(
        all_dir_names, protect_name=tmp_protect)
    swept = []
    for name in stale_tmp:
        target = os.path.join(RESULTS_DIR, name)
        # Belt-and-braces, same shape as above: only ever a
        # *_save.harness-tmp directory directly under results/.
        if not name.endswith(SAVE_SNAPSHOT_DIR_SUFFIX + SAVE_SNAPSHOT_TMP_SUFFIX) \
                or not os.path.isdir(target):
            continue
        shutil.rmtree(target, ignore_errors=True)
        swept.append(name)
    if swept:
        logger.info("Snapshot", "retention swept %d stale save-snapshot tmp dir(s) "
                                "(a run killed mid-copy leaves one): %s"
                    % (len(swept),
                       ", ".join(swept[:5]) + (" ..." if len(swept) > 5 else "")))


def _prune_race_snapshot_dirs(protect_name: str, logger: HarnessLogger) -> None:
    """Retention for ``results/<runId>_race`` dirs (multiplayer T-03): the produced-
    save rules (hlib.select_save_snapshot_dirs_to_prune, newest 3 per scenario, the
    current run's and a cited one's kept) and the stale ``_race.harness-tmp`` sweep. Touches nothing
    under results/ but those two name shapes. Skipped in a ``--slot`` child."""
    if _CTX.slot_mode or not os.path.isdir(RESULTS_DIR):
        return
    suffix = hlib.RACE_SNAPSHOT_DIR_SUFFIX
    entries = []
    names = []
    for name in os.listdir(RESULTS_DIR):
        path = os.path.join(RESULTS_DIR, name)
        if not os.path.isdir(path):
            continue
        names.append(name)
        if name.endswith(suffix) and len(name) > len(suffix):
            try:
                mtime = os.path.getmtime(path)
            except OSError:
                continue
            entries.append((name, _scenario_id_of_snapshot_dir(name, suffix), mtime))
    removed = []
    for name in _drop_cited_runs(
            hlib.select_save_snapshot_dirs_to_prune(entries, protect_name=protect_name), "Snapshot", logger):
        if name.endswith(suffix) and _rmtree_contained(os.path.join(RESULTS_DIR, name),
                                                       RESULTS_DIR):
            removed.append(name)
    for name in hlib.select_stale_save_snapshot_tmp_dirs_to_sweep(
            names, protect_name=protect_name + SAVE_SNAPSHOT_TMP_SUFFIX, dir_suffix=suffix):
        if _rmtree_contained(os.path.join(RESULTS_DIR, name), RESULTS_DIR):
            removed.append(name)
    if removed:
        logger.info("Snapshot", "retention removed %d old race shared-folder snapshot(s) "
                                "(keep newest %d per scenario): %s"
                    % (len(removed), hlib.SAVE_SNAPSHOT_KEEP_PER_SCENARIO,
                       ", ".join(removed[:5]) + (" ..." if len(removed) > 5 else "")))


_contact_sheet_module = None


def _load_contact_sheet_module():
    """Load harness/tools/contact_sheet.py by FILE PATH -- no sys.path mutation
    (review NIT 11: an insert(0) of tools/ would let a future
    ``harness/tools/<stdlib-name>.py`` silently shadow the stdlib for the rest
    of the process). An already-imported ``contact_sheet`` (the smoke tests
    import it from tools/ to monkeypatch) is reused, so a test's patch and
    run.py always see the SAME module object."""
    global _contact_sheet_module
    if _contact_sheet_module is not None:
        return _contact_sheet_module
    existing = sys.modules.get("contact_sheet")
    if existing is not None:
        _contact_sheet_module = existing
        return existing
    import importlib.util
    path = os.path.join(TOOLS_DIR, "contact_sheet.py")
    spec = importlib.util.spec_from_file_location("contact_sheet", path)
    if spec is None or spec.loader is None:
        raise ImportError("cannot load contact_sheet from %s" % path)
    module = importlib.util.module_from_spec(spec)
    sys.modules["contact_sheet"] = module
    try:
        spec.loader.exec_module(module)
    except BaseException:
        sys.modules.pop("contact_sheet", None)
        raise
    _contact_sheet_module = module
    return module


def _generate_contact_sheet(run_id: str, logger: HarnessLogger) -> None:
    """Emit ``results/<runId>_contact.html`` + refresh ``results/index.html``
    via harness/tools/contact_sheet.py. Failure-isolated: any trouble (module
    missing, disk full, malformed inputs) is a Warn, never a verdict change."""
    try:
        contact_sheet = _load_contact_sheet_module()
        sheet_path = contact_sheet.generate_run_sheet(RESULTS_DIR, run_id)
        contact_sheet.generate_index(RESULTS_DIR)
        logger.info("Sheet", "contact sheet written %s (+ index.html)" % sheet_path)
    except Exception as exc:  # noqa: BLE001 - failure isolation by design (V3)
        logger.warn("Sheet", "contact-sheet generation FAILED run=%s (%s: %s); "
                             "sheet degraded, verdict unaffected"
                    % (run_id, type(exc).__name__, exc))


# ---------------------------------------------------------------------------
# Machine-wide results archive (HARNESS-RESULTS-ARCHIVE). Every decision is in
# hlib (plan_results_archive / build_results_archive_manifest); this is the copy.
# Verdict-neutral: any failure is one Warn line and the run carries on.
# ---------------------------------------------------------------------------


def results_archive_root(umbrella_root: str) -> str:
    return os.path.join(umbrella_root, *hlib.RESULTS_ARCHIVE_RELPATH)


def _read_git_head(worktree: str) -> Optional[str]:
    try:
        proc = subprocess.run(["git", "-C", worktree, "rev-parse", "HEAD"],
                              capture_output=True, text=True, timeout=15)
    except (OSError, subprocess.SubprocessError):
        return None
    head = (proc.stdout or "").strip()
    return head if proc.returncode == 0 and head else None


def _read_text_lines_maybe_gz(path: str) -> List[str]:
    """Lines with their endings, from a plain or gzipped text file."""
    if path.endswith(".gz"):
        with gzip.open(path, "rt", encoding="utf-8", errors="replace", newline="") as fh:
            return fh.readlines()
    with open(path, "r", encoding="utf-8", errors="replace", newline="") as fh:
        return fh.readlines()


def _rmtree_quiet(path: str) -> None:
    if os.path.isdir(path):
        shutil.rmtree(path, ignore_errors=True)


# Sentinel: archive_run_results hashes the instance's deployed DLL itself.
_DLL_SHA_FROM_INSTANCE = object()


def _json_value(path: str, key: str):
    """One top-level value of a JSON file, or None when it cannot be read."""
    try:
        with open(path, "r", encoding="utf-8") as fh:
            obj = json.load(fh)
        return obj.get(key) if isinstance(obj, dict) else None
    except (OSError, ValueError):
        return None


def _archive_entry_conflict(run_id: str, held: str, new: str) -> Optional[str]:
    """Why the archive entry ``held`` must not be replaced by ``new``, or None. A run id has
    a resolution of one minute, so two worktrees that fly the same lane can share one; and
    the entry may hold the only KSP.log of its run."""
    for name, key in (("%s.json" % run_id, "startedUtc"),
                      (hlib.RESULTS_ARCHIVE_MANIFEST_NAME, "worktree")):
        ours, theirs = (_json_value(os.path.join(d, name), key) for d in (new, held))
        if key == "worktree":
            ours, theirs = (os.path.normcase(os.path.normpath(v)) if isinstance(v, str) else None
                            for v in (ours, theirs))
        if ours and theirs and ours != theirs:
            return "it is another run (%s %s, not %s)" % (key, theirs, ours)
    log = hlib.RESULTS_ARCHIVE_KSP_LOG_NAME
    if os.path.isfile(os.path.join(held, log)) and not os.path.isfile(os.path.join(new, log)):
        return "it holds the run's KSP.log and the new copy does not"
    return None


def archive_run_results(run_id: str, results_dir: str, archive_root: str,
                        harness_log_path: Optional[str], logger,
                        instance_dir: Optional[str] = None,
                        worktree: Optional[str] = WORKTREE_ROOT,
                        origin: str = "run",
                        record_git_head: bool = True,
                        parsek_dll_sha256=_DLL_SHA_FROM_INSTANCE) -> Optional[str]:
    """Copy one run's durable artifacts into ``<archive_root>/<runId>/``.

    Built in ``.<runId>.archive-tmp`` and renamed into place, so a re-archive
    of the same run replaces the old dir whole and a reader never sees a torn
    one. An entry of another run, or one with a KSP.log the new copy lacks, is
    left as it is (_archive_entry_conflict). Returns the archived dir, or None when skipped / failed (a Warn is
    logged). Never raises. ``record_git_head=False`` is the back-fill shape:
    the worktree's HEAD today says nothing about the HEAD that flew the run.
    ``parsek_dll_sha256`` given (pipelined verification) is the hash taken when
    the lane's KSP exited; the instance is not read, since by then the next lane
    has staged it."""
    try:
        try:
            names = os.listdir(results_dir)
        except OSError:
            names = []
        shots_log = os.path.join(results_dir, "%s_shots" % run_id, "KSP.log")
        # A slim run's log is gzipped there already, or (archived before) only in the
        # archive, where a second archiving must not lose it.
        kept_log = None if os.path.isfile(shots_log) else slimrun.resolve_log(shots_log)
        harness_name = (os.path.basename(harness_log_path)
                        if harness_log_path and os.path.isfile(harness_log_path) else None)
        pp_root = os.path.join(results_dir, hlib.partparity_results_dir_name(run_id))
        pp_listing: Dict[str, List[str]] = {}
        if os.path.isdir(pp_root):
            for label in os.listdir(pp_root):
                if os.path.isdir(os.path.join(pp_root, label)):
                    pp_listing[label] = os.listdir(os.path.join(pp_root, label))
        plan = hlib.plan_results_archive(run_id, names, os.path.isfile(shots_log),
                                         harness_name,
                                         hlib.select_partparity_archive_files(pp_listing),
                                         kept_ksp_log=kept_log is not None)
        if plan.skip_reason:
            logger.warn("Archive", "results archive skipped run=%s reason=%s"
                        % (run_id, plan.skip_reason))
            return None
        os.makedirs(archive_root, exist_ok=True)
        final = os.path.join(archive_root, run_id)
        tmp = os.path.join(archive_root, hlib.results_archive_tmp_name(run_id))
        old = os.path.join(archive_root, hlib.results_archive_old_name(run_id))
        _rmtree_quiet(tmp)
        _rmtree_quiet(old)
        os.makedirs(tmp)
        files = []
        missing = list(plan.missing)
        harness_log_kind = None
        for entry in plan.entries:
            src = (os.path.join(results_dir, *entry.source_rel)
                   if entry.source_rel is not None else harness_log_path)
            kept = entry.dest_name == hlib.RESULTS_ARCHIVE_KSP_LOG_NAME and not entry.gzip
            if kept:
                src = kept_log
            dst = os.path.join(tmp, *entry.dest_name.split("/"))
            try:
                if os.path.dirname(dst) != tmp:
                    os.makedirs(os.path.dirname(dst), exist_ok=True)
                if entry.source_rel is None:
                    # Only this scenario's block of the per-invocation log
                    # (hlib.slice_harness_log_for_run): whole-log copies grow
                    # quadratically over a selection.
                    lines = _read_text_lines_maybe_gz(src)
                    block = hlib.slice_harness_log_for_run(lines, run_id)
                    harness_log_kind = "slice" if block is not None else "full"
                    with gzip.open(dst, "wt", encoding="utf-8", newline="",
                                   compresslevel=6) as fout:
                        fout.write("".join(block if block is not None else lines))
                elif entry.gzip:
                    with open(src, "rb") as fin, \
                            gzip.open(dst, "wb", compresslevel=6) as fout:
                        shutil.copyfileobj(fin, fout, 1024 * 1024)
                else:
                    shutil.copyfile(src, dst)
                files.append((entry.dest_name, os.path.getsize(dst),
                              slimrun.gzip_text_bytes(dst) if kept else os.path.getsize(src)))
            except OSError as exc:
                # A file that vanished or is unreadable costs only itself.
                missing.append("%s (%s)" % (entry.dest_name, type(exc).__name__))
        dll_sha = None
        if parsek_dll_sha256 is not _DLL_SHA_FROM_INSTANCE:
            dll_sha = parsek_dll_sha256
        elif instance_dir:
            dll_path = os.path.join(instance_dir, PARSEK_DLL_REL)
            if os.path.isfile(dll_path):
                dll_sha = _sha256_file(dll_path)
        manifest = hlib.build_results_archive_manifest(
            run_id, origin, utcnow_iso(), worktree,
            _read_git_head(worktree) if (worktree and record_git_head) else None,
            dll_sha, files, missing, harness_log=harness_log_kind)
        with open(os.path.join(tmp, hlib.RESULTS_ARCHIVE_MANIFEST_NAME), "w",
                  encoding="utf-8", newline="\n") as fh:
            fh.write(hlib.serialize_results_archive_manifest(manifest))
        # A directory rename cannot replace an existing dir on Windows, so move
        # the old copy aside first and drop it once the new one is in place.
        replacing = os.path.isdir(final)
        if replacing:
            conflict = _archive_entry_conflict(run_id, final, tmp)
            if conflict:
                _rmtree_quiet(tmp)
                logger.warn("Archive", "results archive entry kept run=%s: %s; this copy is not "
                                       "archived" % (run_id, conflict))
                return None
            slimrun.replace_patiently(final, old)
        try:
            slimrun.replace_patiently(tmp, final)
        except OSError:
            if replacing:
                slimrun.replace_patiently(old, final)
            raise
        _rmtree_quiet(old)
        logger.info("Archive", "results archived run=%s files=%d bytes=%d missing=%d -> %s"
                    % (run_id, len(files), manifest["totalBytes"], len(missing), final))
        return final
    except Exception as exc:  # noqa: BLE001 - verdict-neutral by contract
        logger.warn("Archive", "results archive FAILED run=%s (%s: %s); verdict unaffected"
                    % (run_id, type(exc).__name__, exc))
        return None


def _archive_attempt_results(results: Sequence[Dict], umbrella_root: Optional[str],
                             instance_dir: Optional[str], logger,
                             dll_sha_by_run: Optional[Dict[str, Optional[str]]] = None
                             ) -> None:
    """Archive every attempt of one scenario run. Runs AFTER the scenario's
    Cost line, so the copied harness log carries its Retry / Cost facts.
    ``dll_sha_by_run`` (pipelined verification) carries each attempt's DLL hash,
    taken when its KSP exited, in place of a read of the live instance."""
    if hlib.results_archive_disabled(os.environ):
        logger.verbose("Archive", "results archive disabled by %s"
                       % hlib.RESULTS_ARCHIVE_OPT_OUT_ENV)
        return
    if not umbrella_root:
        return
    root = results_archive_root(umbrella_root)
    archived: List[str] = []
    for result in results:
        run_id = (result or {}).get("runId")
        if not run_id:
            continue
        if dll_sha_by_run is not None:
            done = archive_run_results(run_id, RESULTS_DIR, root,
                                       getattr(logger, "log_path", None), logger,
                                       instance_dir=None,
                                       parsek_dll_sha256=dll_sha_by_run.get(run_id))
        else:
            done = archive_run_results(run_id, RESULTS_DIR, root,
                                       getattr(logger, "log_path", None), logger,
                                       instance_dir=instance_dir)
        if done:
            archived.append(run_id)
            _keep_archived_log_only(result, done, logger)
    if archived and _CTX.slot_mode:
        # The runner appends every run id once at its end (run_index.append_runs
        # is idempotent); two children appending at once would race the file.
        logger.verbose("Archive", "run index append skipped (slot mode; the runner appends "
                                  "%s)" % ", ".join(archived))
    elif archived:
        _index_archived_runs(root, archived, logger)


_run_index_module = None


def _load_run_index_module():
    """Load harness/tools/run_index.py by FILE PATH (the contact-sheet rule: no
    sys.path insert of tools/). An already-imported ``run_index`` is reused, so
    a test's patch and run.py see the same module object."""
    global _run_index_module
    if _run_index_module is not None:
        return _run_index_module
    existing = sys.modules.get("run_index")
    if existing is not None:
        _run_index_module = existing
        return existing
    import importlib.util
    path = os.path.join(TOOLS_DIR, "run_index.py")
    spec = importlib.util.spec_from_file_location("run_index", path)
    if spec is None or spec.loader is None:
        raise ImportError("cannot load run_index from %s" % path)
    module = importlib.util.module_from_spec(spec)
    sys.modules["run_index"] = module
    try:
        spec.loader.exec_module(module)
    except BaseException:
        sys.modules.pop("run_index", None)
        raise
    _run_index_module = module
    return module


def _load_trim_results_module():
    """tools/trim_results.py by file path, no sys.path change."""
    import importlib.util
    spec = importlib.util.spec_from_file_location(
        "trim_results", os.path.join(TOOLS_DIR, "trim_results.py"))
    module = importlib.util.module_from_spec(spec)
    # dataclasses resolves annotations through sys.modules.
    sys.modules["trim_results"] = module
    spec.loader.exec_module(module)
    return module


def _trim_old_results(umbrella_root: str, logger) -> None:
    """The age-based trim of this worktree's old saves and pictures
    (tools/trim_results.py, rules in lib/resultstrim.py). Off unless the owner's switch
    file is on; never in a slot child, whose siblings may be flying. Verdict-neutral."""
    if _CTX.slot_mode:
        return
    try:
        module = _load_trim_results_module()
    except Exception as exc:  # noqa: BLE001 - never let the trim touch a verdict
        logger.warn("Trim", "old-result trim not loaded (%s: %s)" % (type(exc).__name__, exc))
        return
    module.auto_trim(RESULTS_DIR, umbrella_root, logger)


def _compress_results(logger) -> None:
    """Shrink the text files of the last day's results in place (scripts/compress_text.py):
    lossless, every reader sees the same bytes. Never in a slot child, whose siblings may be
    flying. Verdict-neutral."""
    if _CTX.slot_mode:
        return
    try:
        import importlib.util
        spec = importlib.util.spec_from_file_location(
            "compress_text", os.path.join(SCRIPTS_DIR, "compress_text.py"))
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        since = time.time() - 86400.0
        with os.scandir(RESULTS_DIR) as it:
            recent = [e.path for e in it
                      if not e.name.startswith(".") and e.stat().st_mtime > since]
        files, size = module.compress(recent)
        logger.info("Trim", "results text compressed files=%d bytes=%d" % (files, size))
    except Exception as exc:  # noqa: BLE001 - never let the compression touch a verdict
        logger.warn("Trim", "results text not compressed (%s: %s); verdict unaffected"
                    % (type(exc).__name__, exc))


RUN_INDEX_MUTEX_NAME = ".index-append.lock"


def _index_archived_runs(archive_root: str, run_ids: Sequence[str], logger) -> None:
    """Append just-archived attempts to ``<archive>/index.jsonl`` (A7).
    Verdict-neutral: any failure is one Warn line and the run goes on; the
    index can always be rebuilt from the archive (``run_index.py rebuild``)."""
    mutex = None
    if _CTX.lease_mode:
        # Two leased threads append from two worktrees; append_runs is a
        # read-modify-replace, so serialize it machine-wide (O_EXCL mini-lock,
        # never stalls: past the wait it appends without it).
        mutex = os.path.join(archive_root, RUN_INDEX_MUTEX_NAME)
        if not _acquire_mini_lock(mutex, time.time, time.sleep, logger, "run-index",
                                  "appending"):
            mutex = None
    try:
        module = _load_run_index_module()
        counts, skipped, path = module.append_runs(archive_root, list(run_ids))
    except Exception as exc:  # noqa: BLE001 - never let the index touch a verdict
        logger.warn("Archive", "run index append FAILED for %s (%s: %s); verdict unaffected"
                    % (", ".join(run_ids), type(exc).__name__, exc))
        return
    finally:
        if mutex:
            try:
                os.remove(mutex)
            except OSError:
                pass
    logger.info("Archive", "run index %s: %s%s"
                % (path, module.format_append_counts(counts),
                   "" if not skipped else " (%s)" % "; ".join("%s: %s" % s for s in skipped)))


def _finish_result(spec, profile, attempt, started, start_wall, runtime, verdict,
                   admission, drive, facts, run_save_name, instance_dir, logger,
                   run_id: Optional[str] = None,
                   post_quit_copy: Optional["_PostQuitCopy"] = None,
                   result_extra: Optional[Dict] = None) -> Dict:
    scenario_id = spec.get("id")
    ended = utcnow_iso()
    wall = int(runtime.now() - start_wall)
    if run_id is None:
        run_id = _make_run_id(scenario_id, attempt, logger=logger)

    steps_rec = []
    if drive is not None:
        ev = hlib.evaluate_response_stream(drive.response_lines, drive.steps_with_ids)
        # R10 per-step extras, carried across from the drive loop's own rows (ev.steps
        # is built from the RESPONSE stream and knows nothing about what was captured
        # or substituted). Each key is emitted ONLY when non-empty, so every pre-R10
        # step row is byte-identical.
        extras_by_id = {str(s.get("id")): s for s in drive.steps_with_ids}
        for o in ev.steps:
            row = {"cmd": o.cmd, "id": o.step_id, "expect": o.expect,
                   "verdict": o.verdict, "met": o.met}
            # The reply's msg= reason (emitted only when non-empty, so a reply without
            # one keeps a byte-identical row); hlib.decide_retry reads it.
            if o.msg:
                row["msg"] = o.msg
            extra = extras_by_id.get(str(o.step_id), {})
            for key in ("captured", "substitutions", "unresolvedHandle"):
                if extra.get(key):
                    row[key] = extra[key]
            steps_rec.append(row)
        # M-B1: fold the mission-kind step in as a driver.steps row (design "Mission
        # result" row shape), inserted in id order so it reads inline with the seam
        # steps. verdict is the mission verdict on a met step, else "INVALID".
        m = drive.mission_step
        if m is not None:
            mrow = {"phase": "mission", "id": m["id"], "expect": m["expect"],
                    "verdict": m["missionVerdict"] if m["met"] else hlib.VERDICT_INVALID,
                    "missionVerdict": m["missionVerdict"], "met": m["met"],
                    "subkind": m["subkind"] or None}
            if m.get("reason"):
                mrow["reason"] = m["reason"]
            # R10 (both emitted only when present, so a pre-R10 mission row is
            # byte-identical): what the params resolved to, or the reference that
            # stopped the spawn.
            for key in ("paramSubstitutions", "unresolvedHandle"):
                if m.get(key):
                    mrow[key] = m[key]
            steps_rec.append(mrow)
            steps_rec.sort(key=lambda s: s["id"])
    driver_rec = {"steps": steps_rec,
                  "allExpectedMet": all(s["met"] for s in steps_rec) if steps_rec else False}
    # The unmet-mission tail steps that were deliberately NOT driven. Recorded OUTSIDE
    # driver.steps on purpose: a step the harness chose not to send is not an unmet
    # step, so it must not drag allExpectedMet down or read as a seam verdict miss.
    # Emitted only when non-empty, so every other run's record is unchanged.
    if drive is not None and drive.skipped_tail_steps:
        driver_rec["skippedTailSteps"] = list(drive.skipped_tail_steps)
    # Multiplayer T-06: the harness steps run, outside driver.steps (they are not seam
    # exchanges). Emitted only when the spec has one, so every other record is
    # unchanged; a refused one makes allExpectedMet false.
    if drive is not None and drive.harness_steps:
        driver_rec["harnessSteps"] = [dict(r) for r in drive.harness_steps]
        if not all(r.get("met") for r in drive.harness_steps):
            driver_rec["allExpectedMet"] = False
    # The mirror case: an UNMET mission whose spec opted OUT, so the full tail was driven
    # by policy. Named after the spec key a reader would go looking for. Emitted only in
    # that case, so a default-policy run's record is unchanged.
    if drive is not None and drive.tail_skip_opted_out:
        driver_rec[hlib.SKIP_TAIL_ON_UNMET_MISSION_KEY] = False
    # The boot-stall watchdog's record. Emitted only when it fired, so every other
    # run's record is unchanged.
    if drive is not None and drive.boot_hang is not None:
        driver_rec["bootHang"] = dict(drive.boot_hang)
    if drive is not None and drive.hang_evidence:
        driver_rec["hangEvidence"] = drive.hang_evidence
    # HARNESS-MIDMISSION-COMMIT-BYPASS (report-only): the route-1 writes the tail gate
    # never sees. Emitted only when the mission actually wrote some, so every existing
    # run's record -- including every seam-only driver's -- is byte-identical.
    if drive is not None and drive.mid_mission_seam_writes is not None \
            and drive.mid_mission_seam_writes.total:
        mm = drive.mid_mission_seam_writes
        driver_rec["midMissionSeamWrites"] = {
            # Counts WIRE WRITES, not executed commands: the seam skips a duplicate id, so a
            # mission that retries its commit writes twice and executes once. Read these as
            # "what the mission put on the wire", which is what the tail gate would have been
            # judging too.
            "total": mm.total,
            "worldMutating": mm.world_mutating,
            "verbs": list(mm.verbs),
            # True = a world-mutating write was made and the mission did NOT come back met
            # (unmet, or killed with no verdict at all). REPORT-ONLY: nothing reads this to
            # move a verdict.
            "exposedAfterUnmetMission": mm.exposed,
        }
    elif drive is not None and drive.mid_mission_seam_read_error:
        # A GAP is not a zero. Recorded so a reader can tell "we looked and saw none" from
        # "we could not look" -- the distinction this whole instrument exists to make.
        driver_rec["midMissionSeamWrites"] = {"readError": drive.mid_mission_seam_read_error}

    verifiers_detail = facts["detail"] if facts else {}
    ef = spec.get("expectedFail", {}) or {}

    # kspExit.killed reports that the harness killed the tree, by either watchdog.
    killed = bool(drive and (drive.killed or drive.boot_hung))
    exit_code = drive.exit_code if drive else None

    # A lane on an operator-local fixture keeps only what the flight changed, once
    # (slimrun). The verifiers have read the full files by now.
    slim = slimrun.applies(spec, os.environ)
    slim_kwargs = {"slim": True} if slim else {}
    collect_dir = None
    # collect-logs on non-PASS (design results layout / edge 18).
    collect = {"ran": False, "path": None}
    if verdict.verdict != hlib.VERDICT_PASS and run_save_name and instance_dir:
        if post_quit_copy is not None:
            res = runtime.run_collect_logs(scenario_id, run_save_name, instance_dir,
                                           COLLECT_LOGS_TIMEOUT_SECONDS,
                                           player_log=post_quit_copy.player_log,
                                           **slim_kwargs)
        else:
            res = runtime.run_collect_logs(scenario_id, run_save_name, instance_dir,
                                           COLLECT_LOGS_TIMEOUT_SECONDS, **slim_kwargs)
        if res.ok:
            collect = {"ran": True, "path": _extract_collect_path(res.stdout)}
            if slim:
                collect_dir = _slim_collect_dir(res.stdout)
                collect["path"] = collect_dir or collect["path"]
            logger.info("Collect", "collect-logs label=%s -> %s" % (scenario_id, collect["path"]))
        else:
            logger.error("Collect", "collect-logs failed: exit=%s timedOut=%s; snapshot degraded: %s"
                         % (res.exit_code, res.timed_out, _last_line(res.stderr) or "(no stderr)"))

    result = {
        "schema": hlib.SCHEMA_VERSION,
        "runId": run_id,
        "scenarioId": scenario_id,
        "tier": spec.get("tier"),
        "instanceProfile": profile,
        "startedUtc": started,
        "endedUtc": ended,
        "wallSeconds": wall,
        # G6: the mission subprocess's own wall span (None on a seam-only run /
        # a mission that wrote no readable result). wallSeconds minus this IS
        # the harness overhead; see _read_mission_wall_seconds.
        "missionWallSeconds": (int(round(drive.mission_wall_seconds))
                               if drive is not None
                               and drive.mission_wall_seconds is not None
                               else None),
        "attempt": attempt,
        "verdict": verdict.verdict,
        "subkind": verdict.subkind,
        "note": verdict.note,
        "admission": admission,
        "driver": driver_rec,
        "verifiers": verifiers_detail,
        "expectedFail": {"bugId": ef.get("bugId", "") or "",
                         "matched": verdict.expected_fail_matched},
        "kspExit": {"code": exit_code, "killed": killed},
        "collectLogs": collect,
        # The run's own copy of the produced save (results/<runId>_save/).
        # Written FIRST as the placeholder for the same reason as artifacts
        # below -- the verdict must be durable before a multi-MB copy runs --
        # then enriched and re-written.
        "snapshot": dict(_EMPTY_SNAPSHOT),
        # V3 additive key: what the always-collect step snapshotted. Written
        # FIRST as the empty placeholder so the VERDICT is durable before the
        # (possibly slow) artifact copy runs (review MINOR 4: a Ctrl-C or a
        # process-tree kill landing inside a multi-MB copy must not cost the
        # attempt's result), then enriched and re-written below.
        "artifacts": dict(_EMPTY_ARTIFACTS),
    }
    _add_race_snapshot_field(result, spec, drive)
    _add_snapshot_saves_field(result, spec)
    if drive is not None and getattr(drive, "relaunches", None):
        # Additive (two-boot lanes): the boot count and one row per relaunch; absent on a
        # one-boot run, so a normal record is byte-identical.
        result["kspExit"]["boots"] = drive.boots
        result["kspExit"]["relaunches"] = list(drive.relaunches)
    if result_extra:
        # Additive keys (the attended hold's ``mode`` / ``hold``); absent on every
        # other run, so a normal record is byte-identical.
        result.update(result_extra)
    write_result(result, logger)
    # HARNESS-PRODUCED-SAVE-CLOBBERED-BY-SIBLING-RUN: take the run's own copy of
    # the produced save while the machine lock is still held. Verdict-neutral.
    snapshot = None
    if slim and instance_dir and run_save_name:
        snapshot = _keep_slim_save(run_id, spec, verdict.verdict, instance_dir,
                                   run_save_name, collect_dir, logger)
    result["snapshot"] = snapshot or _snapshot_produced_save(
        run_id, spec, verdict.verdict, instance_dir, run_save_name, logger)
    # Multiplayer T-04: the lane's other declared saves, the same way.
    named = _snapshot_named_saves(run_id, spec, verdict.verdict, instance_dir,
                                  run_save_name, logger)
    if named is not None:
        result["snapshotSaves"] = named
    # V3 always-collect: the light UNCONDITIONAL artifact snapshot (KSP.log +
    # run-window screenshots into results/<runId>_shots/), verdict-neutral.
    result["artifacts"] = _collect_run_artifacts(
        run_id, instance_dir, start_wall, logger,
        screenshot_plan=post_quit_copy.screenshot_plan if post_quit_copy else None,
        **(dict(slim_kwargs, log_dir=collect_dir) if slim else {}))
    write_result(result, logger, append_summary=False)
    # V3 contact sheet: AFTER the durable result lands so the sheet reads the
    # written record. Failure-isolated; never moves the verdict.
    _generate_contact_sheet(run_id, logger)
    return result


def _add_race_snapshot_field(result: Dict, spec: Dict, drive) -> None:
    """Multiplayer T-03: a spec with [fixture.race] carries ``raceSnapshot``; every
    other run's record is unchanged."""
    if hlib.spec_race_fixture(spec) is not None:
        snap = drive.race_snapshot if drive is not None else None
        result["raceSnapshot"] = dict(snap or _EMPTY_RACE_SNAPSHOT)


def _add_snapshot_saves_field(result: Dict, spec: Dict) -> None:
    """Multiplayer T-04: a spec with ``[fixture] snapshotSaves`` carries one
    not-attempted ``snapshotSaves`` record per declared save until the post-quit
    step fills them in; every other run's record is unchanged."""
    run_save_name = hlib._leaf_of(((spec or {}).get("fixture") or {}).get("saveTemplate", ""))
    declared = hlib.spec_snapshot_saves(spec, run_save_name)
    if declared:
        result["snapshotSaves"] = [dict(_EMPTY_SNAPSHOT, save=name) for name, _ in declared]


def _last_line(text: str) -> str:
    """The last non-blank line of a tool's output, or an empty string."""
    lines = [line.strip() for line in (text or "").splitlines() if line.strip()]
    return lines[-1] if lines else ""


def _extract_collect_path(stdout: str) -> Optional[str]:
    for line in (stdout or "").splitlines():
        line = line.strip()
        if line and (os.sep in line or "/" in line) and "logs" in line.lower():
            return line
    return None


# ---------------------------------------------------------------------------
# Result + summary persistence (design edge 10: never lose a verdict).
# ---------------------------------------------------------------------------


def write_result(result: Dict, logger: HarnessLogger,
                 append_summary: bool = True) -> None:
    """Persist one result record. ``append_summary=False`` re-writes the JSON
    WITHOUT a second summary.txt line -- used by the per-scenario cost pass,
    which enriches an already-written result and must not double the rolling
    summary for every run."""
    os.makedirs(RESULTS_DIR, exist_ok=True)
    text = hlib.serialize_result(result)
    path = os.path.join(RESULTS_DIR, "%s.json" % result["runId"])
    try:
        tmp = path + ".tmp"
        with open(tmp, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(text)
        os.replace(tmp, path)
        logger.info("Result", "result written %s" % path)
        _CTX.note_result(result, path)
    except OSError as exc:
        # Degrade to a .pending fallback, then to stdout, so a verdict is never lost.
        try:
            pending = os.path.join(RESULTS_DIR, ".pending")
            os.makedirs(pending, exist_ok=True)
            with open(os.path.join(pending, "%s.json" % result["runId"]), "w",
                      encoding="utf-8", newline="\n") as fh:
                fh.write(text)
            logger.error("Result", "result write to %s failed: %s; wrote .pending" % (path, exc))
        except OSError:
            logger.error("Result", "result write failed: %s; emitted to stdout+log" % exc)
            print(text)

    if not append_summary:
        return
    summary = "%s %s %s attempt=%d wall=%ds%s" % (
        result["endedUtc"], result["verdict"], result["scenarioId"], result["attempt"],
        result["wallSeconds"], (" note=%s" % result["note"]) if result.get("note") else "")
    if result.get(hlib.RESULT_MODE_KEY) == hlib.RESULT_MODE_SHARED_PROVISIONAL:
        # Not a verdict: the lane flies again alone. tier_runner leaves the line out.
        summary += sharedboot.SUMMARY_REFLY_MARK
    try:
        with open(os.path.join(RESULTS_DIR, "summary.txt"), "a", encoding="utf-8") as fh:
            fh.write(summary + "\n")
    except OSError:
        pass


# ---------------------------------------------------------------------------
# Coverage + flake refresh (design Coverage + flake generation, via hlib).
# ---------------------------------------------------------------------------


def load_all_results(results_dir: Optional[str] = None) -> List[Dict]:
    """Every schema-valid result record under ``results_dir`` (default: the
    module's RESULTS_DIR). The parameter is the INJECTABLE seam the duration
    ledger's I/O tests read through -- see refresh_coverage_and_flake."""
    out = []
    results_root = RESULTS_DIR if results_dir is None else results_dir
    if not os.path.isdir(results_root):
        return out
    for name in sorted(os.listdir(results_root)):
        if not name.endswith(".json"):
            continue
        try:
            with open(os.path.join(results_root, name), "r", encoding="utf-8") as fh:
                obj = json.load(fh)
        except (OSError, ValueError):
            continue
        ok, _ = hlib.check_schema(obj)
        # An attended hold run asserted nothing: no coverage, flake or duration
        # reader may count it (watchlane / design "Attended hold mode").
        if ok and not hlib.is_uncounted_result(obj):
            out.append(obj)
    return out


def write_text_atomic(path: str, text: str) -> None:
    """tmp + ``os.replace`` write for a generated/committed artifact, mirroring
    ``write_result``.

    A truncate-in-place write leaves a PARTIAL file when the process dies
    between the truncate and the write (Ctrl-C, the run-budget process-tree
    kill, power loss). For ``coverage/duration.json`` -- the one COMMITTED
    artifact here -- that partial file is then unparseable to the next run,
    which is exactly the state the duration recovery path must never resolve by
    replacing the record (2026-07-26 review, MAJOR-4).
    """
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8", newline="\n") as fh:
        fh.write(text)
    os.replace(tmp, path)


def read_duration_ledger(path: str, logger: HarnessLogger) -> Tuple[Dict, bool]:
    """The committed duration ledger's ``scenarios`` block, plus whether the
    read is TRUSTWORTHY.

    Fail LOUD, never fail quiet: a missing file is a legitimate first write
    (``{}``, ok=True), but a file that EXISTS and does not parse / fails the
    schema gate / has no scenarios map returns ok=False, and the caller then
    SKIPS the duration write entirely for this run. Silently treating an
    unreadable ledger as empty would replace a 24-scenario committed record with
    this checkout's handful -- reopening the very bug the merge exists to close,
    and doing it in a form ``git status`` shows as an ordinary modification.
    """
    if not os.path.isfile(path):
        return {}, True
    try:
        with open(path, "r", encoding="utf-8") as fh:
            obj = json.load(fh)
    except (OSError, ValueError) as exc:
        logger.error("Duration", "duration ledger %s exists but did not parse "
                                 "(%s); SKIPPING the duration write this run so a "
                                 "partial file cannot replace the committed record"
                     % (path, exc))
        return {}, False
    ok, message = hlib.check_schema(obj)
    if not ok:
        logger.error("Duration", "duration ledger %s failed the schema gate (%s); "
                                 "SKIPPING the duration write this run" % (path, message))
        return {}, False
    scenarios = (obj or {}).get("scenarios")
    if not isinstance(scenarios, dict):
        logger.error("Duration", "duration ledger %s has no scenarios map "
                                 "(got %r); SKIPPING the duration write this run"
                     % (path, type(scenarios).__name__))
        return {}, False
    return scenarios, True


def refresh_coverage_and_flake(specs: Sequence[Dict], registry: Dict,
                               logger: HarnessLogger,
                               coverage_dir: Optional[str] = None,
                               results_dir: Optional[str] = None) -> None:
    """Recompute coverage / flake / the duration ledger from the results store.

    ``coverage_dir`` and ``results_dir`` are INJECTABLE seams, defaulting to the
    module's COVERAGE_DIR / RESULTS_DIR. They exist for one reason: the duration
    ledger is the ONE COMMITTED artifact this function writes, so its I/O tests
    must drive the real read / merge / write path against a COPY of the
    committed bytes without touching the tracked file. A suite run that leaves
    harness/coverage/duration.json modified smuggles a rewritten ledger into an
    unrelated commit, which can clobber a sample another branch added. An
    injected directory beats monkeypatching the module globals: a cell that dies
    between patch and restore would leave every later cell pointed at a temp dir.
    """
    coverage_root = COVERAGE_DIR if coverage_dir is None else coverage_dir
    results = load_all_results(results_dir)
    report = hlib.compute_coverage(specs, results, registry)
    os.makedirs(coverage_root, exist_ok=True)
    write_text_atomic(os.path.join(coverage_root, "coverage.json"),
                      json.dumps(hlib.coverage_to_json_obj(report),
                                 sort_keys=True, indent=2) + "\n")
    write_text_atomic(os.path.join(coverage_root, "coverage.txt"),
                      hlib.coverage_to_txt(report))

    # Flake: per scenario (v1 stage = "run"), a rolling window of attempt outcomes.
    prior = {}
    flake_path = os.path.join(coverage_root, "flake.json")
    if os.path.isfile(flake_path):
        try:
            with open(flake_path, "r", encoding="utf-8") as fh:
                prior = {k: v.get("quarantined", False)
                         for k, v in (json.load(fh).get("scenarios", {}) or {}).items()}
        except (OSError, ValueError):
            prior = {}
    by_scenario: Dict[str, List[Dict]] = {}
    for r in results:
        sid = r.get("scenarioId")
        if sid is None:
            continue
        # SF1: one result contributes its own verdict entry PLUS, for a PASS that
        # recovered a subprocess-scoped verifier flake, a synthetic INVALID entry -- so
        # a recovered flake accrues toward quarantine exactly like a whole-attempt
        # flakedThenPassed's attempt-1 INVALID JSON does.
        by_scenario.setdefault(sid, []).extend(hlib.flake_attempt_entries(r))
    now = utcnow_iso()
    flake_out = {"schema": hlib.SCHEMA_VERSION, "scenarios": {}}
    for sid, attempts in sorted(by_scenario.items()):
        fr = hlib.compute_flake(attempts, now=now, prior_quarantined=prior.get(sid, False))
        flake_out["scenarios"][sid] = {"stage": "run", "total": fr.total,
                                       "numerator": fr.numerator, "rate": fr.rate,
                                       "quarantined": fr.quarantined}
        if fr.quarantined:
            logger.warn("Coverage", "flake quarantine scenario=%s stage=run rate=%.2f over 7d"
                        % (sid, fr.rate))
    write_text_atomic(flake_path, json.dumps(flake_out, sort_keys=True, indent=2) + "\n")

    # Cross-run DURATION record (audit finding G5). Committed, unlike
    # coverage.json / flake.json: it is a few hundred bytes and it IS the
    # history -- results/*.json, results/summary.txt and every *.log are
    # gitignored, so without this nothing durable knows how long a scenario
    # takes and a backwards ordering claim can sit in a spec unnoticed across
    # four measured runs (it did).
    #
    # MERGE, never recompute (2026-07-26 review, BLOCKER-1 / MAJOR-2). This
    # checkout's results/ dir holds only the scenarios THIS worktree flew, so a
    # recompute-and-overwrite replaces the committed record with a one-entry
    # file, and even a missing-scenarios-only merge downgrades a measured
    # scenario's n=5 record to a per-checkout n=1 -- which disarms the very
    # regression warn the ledger exists for. hlib.merge_durations unions the
    # committed SAMPLES with this run's new PASS values.
    duration_path = os.path.join(coverage_root, "duration.json")
    prior_durations, ledger_ok = read_duration_ledger(duration_path, logger)
    if ledger_ok:
        fresh_samples = hlib.duration_samples(results)
        durations = hlib.merge_durations(prior_durations, fresh_samples)
        write_text_atomic(duration_path,
                          json.dumps({"schema": hlib.SCHEMA_VERSION,
                                      "scenarios": durations},
                                     sort_keys=True, indent=2) + "\n")
        for sid in hlib.duration_regressions(durations):
            entry = durations[sid]
            logger.warn("Duration", "duration regression scenario=%s last=%.0fs "
                                    "p50=%.0fs p95=%.0fs n=%d lastVsP50=%.2fx"
                        % (sid, entry.get("last", 0), entry.get("p50", 0),
                           entry.get("p95", 0), entry.get("n", 0),
                           entry.get("lastVsP50", 0) or 0))
        logger.info("Duration", "duration record scenarios=%d measured-this-run=%d "
                                "(PASS results only) -> %s"
                    % (len(durations), len(fresh_samples), duration_path))
    # else: the reader already logged an Error and NOTHING is written. An
    # unreadable ledger must be repaired (git checkout), never replaced by this
    # checkout's partial view.

    logger.info("Coverage", "coverage: values=%d covered=%d uncovered=%d expectedFail=%d xpass=%d"
                % (report.rollup["values"], report.rollup["covered"], report.rollup["uncovered"],
                   report.rollup["expectedFailValues"], report.rollup["xpass"]))


# ---------------------------------------------------------------------------
# CLI + orchestration.
# ---------------------------------------------------------------------------


def build_select_expr(args) -> Optional[str]:
    if args.id:
        return "--id %s" % args.id
    if args.tier:
        return "--tier %s" % args.tier
    if args.tag:
        return "--tag %s" % args.tag
    if args.cadence:
        return "--cadence %s" % args.cadence
    if getattr(args, "ids_file", None):
        return "--ids-file %s" % args.ids_file
    if getattr(args, "spec", None):
        return "--spec %s" % args.spec
    return None


def print_dry_run_plan(selected: Sequence[Dict], instance_root_fn, logger: HarnessLogger) -> None:
    print("")
    print("=== DRY-RUN ACTION PLAN: %d scenario(s) ===" % len(selected))
    for spec in selected:
        sid = spec.get("id")
        profile = spec.get("instanceProfile")
        inst = instance_root_fn(profile)
        fixture = spec.get("fixture", {}) or {}
        driver = spec.get("driver", {}) or {}
        steps = driver.get("steps", []) or []
        is_autopilot = driver.get("kind") == "autopilot"
        print("  [SELECT ] %s tier=%s profile=%s kind=%s"
              % (sid, spec.get("tier"), profile, driver.get("kind")))
        pair_ident = hlib.spec_pair_identity(spec)
        if pair_ident is not None:
            print("  [PAIR   ] group=%s role=%s: flies only beside its partner under "
                  "tools/parallel_runner.py; a run without --pair-dir refuses it pre-boot "
                  "INVALID(%s)" % (pair_ident[0], pair_ident[1], hlib.PARTNER_LOST_SUBKIND))
        print("  [ADMIT  ] read %s/GameData/Parsek/provision-manifest.json" % inst)
        # M-B1: an autopilot spec ALSO admits the mission venv at pre-launch ADMIT
        # (terminal INVALID(tooling-venv) with no KSP boot); surface it in the plan.
        if is_autopilot:
            print("  [VENV-ADMIT] mission=%s stamp=%s vs %s (terminal tooling-venv on drift/missing; no KSP boot)"
                  % (driver.get("mission"), VENV_STAMP_PATH, REQUIREMENTS_PATH))
        print("  [STAGE  ] template=%s inject=%s craft=%d"
              % (fixture.get("saveTemplate"), fixture.get("injectedRecordings"),
                 len(fixture.get("craft", []) or [])))
        # M-B2: a ledger scenario captures the seed baseline pre-launch (analyzer
        # over the staged template, redirected OUT of the save tree).
        exp = spec.get("expectations", {}) or {}
        ledger_block = exp.get("ledger")
        world_block = exp.get("world")
        if ledger_block is not None and (ledger_block.get("seedFrom", "template") == "template"):
            print("  [SEED   ] analyzer over staged template -> seed baseline "
                  "(careerSave block; redirect out of save tree; terminal INVALID on edge-15 fixture/tooling fault)")
        # M-A7: the render-composition recorder is armed by the DECLARATION, so the
        # plan must say whether this spec's KSP boots with PARSEK_RENDER_MANIFEST
        # set - a lane whose manifest never gets written reads as a product defect
        # otherwise.
        rc_declared = rendercompose.declared_composition_blocks(exp)
        print("  [LAUNCH ] %s/KSP_x64.exe budget=%ss env=[PARSEK_TEST_COMMANDS=1%s]"
              % (inst, (spec.get("runtime", {}) or {}).get("budgetSeconds"),
                 (" PARSEK_RENDER_MANIFEST=1" if rc_declared else "")
                 + (" %s=%s" % (hlib.GHOST_SAMPLES_ENV, hlib.spec_ghost_samples(spec))
                    if hlib.spec_ghost_samples(spec) else "")))
        for i, step in enumerate(steps):
            if hlib.harness_step_kind(step) == hlib.BARRIER_STEP:
                # Multiplayer T-54: the pair rendezvous; no channel line.
                print("  [HARNESS] step=%d %s %s (run.py meets the partner; lost -> INVALID(%s))"
                      % (i, hlib.harness_step_kind(step), hlib.format_harness_step_args(step),
                         hlib.PARTNER_LOST_SUBKIND))
            elif hlib.is_harness_step(step):
                # Multiplayer T-06, T-43: run by run.py on the race shared folder or on a save
                # of the lane; no channel line.
                print("  [HARNESS] step=%d %s %s (run.py edits %s; refusal -> INVALID(%s))"
                      % (i, hlib.harness_step_kind(step), hlib.format_harness_step_args(step),
                         "the save" if hlib.harness_step_kind(step) == hlib.RACE_SAVE_STEP
                         else hlib.RACE_SHARED_TOKEN,
                         hlib.HARNESS_STEP_INVALID_SUBKIND))
            elif step.get("phase") == "mission":
                # M-B1 handoff: spawn the mission SUBPROCESS with the venv python
                # (no channel traffic); bounded by the mission-step budget.
                print("  [MISSION] step=%d handoff mission=%s expect=%s budget=%s (venv-python subprocess; kRPC autopilot)"
                      % (i, driver.get("mission"), step.get("expect", hlib.MISSION_STEP_EXPECT),
                         step.get("budget", "-")))
            else:
                print("  [DRIVE  ] step=%d cmd=%s expect=%s budget=%s"
                      % (i, step.get("cmd"), step.get("expect", "OK"), step.get("budget", "-")))
        # The part parity harvest leg runs right after the drive, inside the lock.
        pp_labels = partparity.sweep_labels(spec)
        if pp_labels:
            print("  [HARVEST] move %s -> results/<runId>%s/<label>/ (rename; copy + delete "
                  "across volumes); archive: manifest.json + *%s only"
                  % (", ".join("%s/%s" % (hlib.PARTPARITY_INSTANCE_ROOT, l) for l in pp_labels),
                     hlib.PARTPARITY_RESULTS_DIR_SUFFIX, partparity.SIDECAR_SUFFIX))
        # unityExceptions (row 6b) runs on every driver-valid run, but - same
        # lesson as the saveParse row below - the plan must say whether it can
        # MOVE THE VERDICT for this spec: 14 specs arm a maxTotal since
        # 2026-08-04, and a hand-maintained "report-only" literal advertised
        # every one of them as unarmed.
        ue_block = exp.get(hlib.UNITY_EXCEPTIONS_BLOCK)
        ue_armed = []
        for ue_key in hlib.UNITY_EXCEPTIONS_KEYS:
            ue_val = ue_block.get(ue_key) if isinstance(ue_block, dict) else None
            if isinstance(ue_val, int) and not isinstance(ue_val, bool):
                ue_armed.append("%s=%d" % (ue_key, ue_val))
        if ue_armed:
            ue_part = ("unityExceptions(armed: %s -> "
                       "PARSEK-FAIL(unity-exception) over budget)" % ", ".join(ue_armed))
        else:
            ue_part = "unityExceptions(report-only)"
        verify_line = ("  [VERIFY ] driverValidity, batchComplete, analyzer(-FreshSaveGate), "
                       "logValidate, results, anomalySweep, %s, "
                       "expectations" % ue_part)
        if is_autopilot:
            # POSITION matters: only steps AFTER the mission handoff gate through this row
            # (a pre-mission outcome verb already gates through driverValidity), so the plan
            # must not advertise one that does not.
            mission_idx = next((i for i, s in enumerate(steps) if s.get("phase") == "mission"),
                               len(steps))
            gating = [s.get("cmd") for s in steps[mission_idx + 1:]
                      if s.get("cmd") and hlib.post_mission_step_gates(s.get("cmd"))]
            verify_line += (", missionOutcome(%s -> PARSEK-FAIL(mission-outcome) on an unmet "
                            "post-mission outcome step)"
                            % (", ".join(gating) if gating else "no gating verbs"))
        # saveParse (row 7b) runs on every driver-valid run, but the plan must say
        # whether it can MOVE THE VERDICT for this spec: gating is per-block and
        # opt-in, so "declared" and "armed" are different facts and the enumeration
        # was silently omitting both. S4.1 arms `rewind` (2026-07-31), and a plan
        # that does not name the one gate an operator is about to fly is worse than
        # no plan - it reads as report-only when it is not.
        sp_declared = saveparse.declared_structure_blocks(exp)
        sp_armed = saveparse.armed_structure_blocks(exp)
        if sp_armed:
            verify_line += (", saveParse(armed: %s -> PARSEK-FAIL(save-structure) on a "
                            "mismatch; report-only: %s)"
                            % (", ".join(sp_armed),
                               ", ".join(b for b in sp_declared if b not in sp_armed) or "none"))
        elif sp_declared:
            verify_line += ", saveParse(report-only: %s)" % ", ".join(sp_declared)
        else:
            verify_line += ", saveParse(facets only, no block declared)"
        # renderCompose (row 7c) - the SAME three states, and the same lesson: the
        # row runs on every driver-valid run, so the plan must distinguish "armed"
        # (can move the verdict) from "declared" (report-only) from "no block".
        rc_armed = rendercompose.armed_composition_blocks(exp)
        # The plan prints the block's KEY/VALUES, not only its name. A negative
        # control is applied by EDITING this block, and an edit can miss it - run
        # `2026-08-25_1811` inverted `warpBuckets` by substring replace, hit a
        # rationale COMMENT quoting the same literal, and flew the uninverted
        # block for 48 minutes. `--dry-run` is the cheap pre-flight read that
        # settles "is my control actually loaded?" before the machine lock.
        rc_block = rendercompose.declared_composition_block(exp)
        # `is not None`, not truthiness: a declared-but-EMPTY block is the inert
        # declaration, and `declared: {}` says that out loud instead of reading
        # as "no block".
        rc_assertions = "" if rc_block is None else "; declared: %s" % (rc_block,)
        if rc_armed:
            verify_line += (", renderCompose(armed: %s -> PARSEK-FAIL(render-composition) "
                            "on a mismatch or a FAIL-level finding; report-only: %s%s)"
                            % (", ".join(rc_armed),
                               ", ".join(b for b in rc_declared if b not in rc_armed)
                               or "none", rc_assertions))
        elif rc_declared:
            verify_line += (", renderCompose(report-only: %s%s)"
                            % (", ".join(rc_declared), rc_assertions))
        else:
            verify_line += ", renderCompose(facets only, no block declared)"
        # ghostLifecycle (row 7d) - the SAME three states, and the same lesson.
        # The declared KEY/VALUES ride here too, for the `2026-08-25_1811` reason:
        # a negative control applied by editing this block has to be readable
        # pre-flight, before the machine lock.
        gl_declared = ghostlife.declared_ghost_lifecycle_blocks(exp)
        gl_armed = ghostlife.armed_ghost_lifecycle_blocks(exp)
        gl_block = ghostlife.declared_ghost_lifecycle_block(exp)
        gl_assertions = "" if gl_block is None else "; declared: %s" % (gl_block,)
        if gl_armed:
            verify_line += (", ghostLifecycle(armed: %s -> PARSEK-FAIL(ghost-lifecycle) "
                            "on a mismatch%s)" % (", ".join(gl_armed), gl_assertions))
        elif gl_declared:
            verify_line += (", ghostLifecycle(report-only: %s%s)"
                            % (", ".join(gl_declared), gl_assertions))
        else:
            verify_line += ", ghostLifecycle(facets only, no block declared)"
        # flightCensus (row 7d2): only for a lane that declares the block.
        fc_block = flightcensus.declared_flight_census_block(exp)
        if fc_block is not None:
            verify_line += (", flightCensus(%s; declared: %s)"
                            % ("armed -> PARSEK-FAIL(flight-census) on a mismatch"
                               if flightcensus.gating_armed(exp) else "report-only", fc_block))
        # careerCompare (row 7f): only for a lane that declares the block.
        cc_block = careercmp.declared_career_compare_block(exp)
        if cc_block is not None:
            cc_pairs = ", ".join("%s->%s" % p for p in careercmp.declared_pairs(exp))
            verify_line += (", careerCompare(%s: %s; declared: %s)"
                            % ("armed -> PARSEK-FAIL(%s) on a mismatch"
                               % hlib.CAREER_COMPARE_SUBKIND
                               if careercmp.gating_armed(exp) else "report-only",
                               cc_pairs or "no pairs", cc_block))
        # soak (row 7g): only for a lane that declares the block.
        sk_block = soakcheck.declared_soak_block(exp)
        if sk_block is not None:
            verify_line += (", soak(%s; declared: %s)"
                            % ("armed -> PARSEK-FAIL(%s) on a problem"
                               % hlib.SOAK_GROWTH_SUBKIND
                               if soakcheck.gating_armed(exp) else "report-only", sk_block))
        # partParity (row 7e): only for a lane that sweeps. The three instrument gates
        # (controls, recompute, completeness) always gate; the part verdicts only when
        # armed, so the plan names which.
        if pp_labels:
            if partparity.gating_armed(exp):
                pp_part = ("parts armed -> PARSEK-FAIL(%s) on a failing case"
                           % partparity.PARSEK_FAIL_SUBKIND)
            else:
                pp_part = "parts report-only"
            verify_line += (", partParity(labels: %s; INVALID(%s) on a bad control / "
                            "recompute mismatch / incomplete sweep / damaged host; %s)"
                            % (", ".join(pp_labels), "|".join(partparity.INVALID_SUBKINDS),
                               pp_part))
        if ledger_block is not None or world_block is not None:
            verify_line += (", ledgerOracle(manifest-capture + oracle diff -> PARSEK-FAIL(ledger) on hard drift)")
        named_saves = hlib.spec_snapshot_saves(
            spec, hlib._leaf_of(fixture.get("saveTemplate", "") or ""))
        if named_saves:
            verify_line += (", snapshotSaves(%s -> PARSEK-FAIL(%s) when one is absent; "
                            "copied to results/<runId>_save-<suffix>/)"
                            % (", ".join(n for n, _ in named_saves),
                               hlib.SNAPSHOT_SAVE_MISSING_SUBKIND))
        if hlib.spec_race_fixture(spec) is not None:
            if raceparse.race_gating_armed(exp):
                verify_line += (", raceParse(armed: leak scan -> PARSEK-FAIL(%s) on a rival id in a "
                                "save, PARSEK-FAIL(%s) on private data in the race folder, "
                                "INVALID(%s) when it proves nothing)"
                                % (hlib.RACE_ISOLATION_SUBKIND, hlib.RACE_FOLDER_LEAK_SUBKIND,
                                   hlib.RACE_PARSE_INVALID_SUBKIND))
            else:
                verify_line += ", raceParse(report-only leak scan)"
            pair = (exp.get(raceparse.RACE_BLOCK) or {}).get(raceparse.SAME_SESSION_KEY)
            if pair:
                verify_line += ", sameSession(%s against %s, %s)" % (
                    pair.get(raceparse.SAME_SESSION_WITH_KEY),
                    pair.get(raceparse.SAME_SESSION_WITHOUT_KEY),
                    "armed" if pair.get(raceparse.GATING_KEY) else "report-only")
            if raceparse.race_structure_armed(exp):
                verify_line += (", raceStructure(armed: a window that does not hold -> "
                                "PARSEK-FAIL(%s))" % hlib.RACE_STRUCTURE_SUBKIND)
            elif racestructure.structure_block(exp.get(raceparse.RACE_BLOCK)) is not None:
                verify_line += ", raceStructure(report-only windows)"
            race_block = exp.get(raceparse.RACE_BLOCK)
            if raceboard.board_block(race_block) is not None:
                verify_line += ", raceBoardOracle(%s)" % (
                    "armed: a wrong board -> PARSEK-FAIL(%s)" % hlib.RACE_BOARD_SUBKIND
                    if raceboard.armed(race_block) else "report-only")
            if racestats.stats_block(race_block) is not None:
                verify_line += ", raceStats(%s)" % (
                    "armed: a wrong number or holder -> PARSEK-FAIL(%s)" % hlib.RACE_STATS_SUBKIND
                    if racestats.armed(race_block) else "report-only")
        print(verify_line)
        print("")
    print("=== end plan ===")
    print("")


def run(argv: Optional[Sequence[str]] = None, runtime: Optional[Runtime] = None) -> int:
    parser = argparse.ArgumentParser(
        description="M-A5 automated-testing harness orchestrator",
        formatter_class=argparse.RawDescriptionHelpFormatter,
        epilog=(
            "exit-code contract (N8):\n"
            "  0  every selected scenario terminated PASS or EXPECTED-FAIL (green)\n"
            "  1  at least one PARSEK-FAIL, INVALID, KILLED, or XPASS. XPASS exits 1\n"
            "     as SCHEDULER-AMBER: the run passed but an expected-fail guard now\n"
            "     passes and a human must confirm the bug is closed + remove the key,\n"
            "     so it must not read green to a scheduler.\n"
            "  2  no scenario selection given (also argparse's own bad-argument code)\n"))
    sel = parser.add_mutually_exclusive_group()
    sel.add_argument("--id", help="run one scenario by id")
    sel.add_argument("--tier", help="run all specs of a tier (exact match; "
                                    "perpr|daily|nightly|weekly|pending-fixture|operator|longhaul)")
    sel.add_argument("--tag", help="run every spec carrying this tag")
    sel.add_argument("--cadence", help="run the tier set a cadence maps to (per-pr|daily|nightly|weekly)")
    sel.add_argument("--spec", help="run ONE spec file given by path (an operator's own "
                                    "watch lane under scenarios/local/, which is gitignored)")
    sel.add_argument("--ids-file", help="run the scenario ids listed in this file (one per line, "
                                        "# comments allowed) in FILE order; the selection "
                                        "tools/tier_runner.py --tier full plans")
    parser.add_argument("--hold", action="store_true",
                        help="attended watch mode (one scenario, seam driver): run the setup "
                             "steps, stop before the hold point (the first FlushAndQuit, or "
                             "[watch] holdBefore), keep KSP open until you close it, then "
                             "write an OBSERVED result that no coverage / flake / run-index "
                             "reader counts")
    parser.add_argument("--hold-max-minutes", type=float,
                        default=watchlane.DEFAULT_HOLD_MAX_MINUTES,
                        help="--hold only: close KSP after this many minutes held "
                             "(default %(default)s; 0 = no ceiling)")
    parser.add_argument("--dry-run", action="store_true",
                        help="print the action plan and validate every selected "
                             "spec; launch nothing. Exits 1 if any spec is invalid.")
    parser.add_argument("--umbrella-root", help="override the umbrella root (default: parent of the worktree)")
    parser.add_argument("--instance-dir", help="override the resolved instance dir (single-profile runs / tests)")
    parser.add_argument("--no-coverage", action="store_true", help="skip the coverage/flake refresh")
    parser.add_argument("--keep-stop-request", action="store_true",
                        help="do NOT drop a stop request found at selection start: the caller "
                             "(tools/tier_runner.py) already cleared stale ones at its own start, "
                             "so one present now was sent during this invocation")
    parser.add_argument("--admit-only", action="store_true",
                        help="run the ADMIT step once per instance profile the selection "
                             "touches (plus the mission venv when it holds an autopilot "
                             "lane); launch nothing, take no lock. Exits 0 when every one "
                             "admits, else 1")
    parser.add_argument("--shared-boot", type=int, nargs="?", metavar="N",
                        const=sharedboot.DEFAULT_LANES_PER_BOOT,
                        help="fly up to N lanes (default %d) in one KSP process where that is "
                             "sound; a lane that is not a clean PASS there flies again alone "
                             "before it counts (tools/shared_boot_plan.py lists the lanes)"
                             % sharedboot.DEFAULT_LANES_PER_BOOT)
    parser.add_argument("--serial-verify", action="store_true",
                        help="verify each lane before the next one stages (the pre-2026-10-14 "
                             "path); same as %s=1" % hlib.SERIAL_VERIFY_ENV)
    parser.add_argument("--slot",
                        help="fly in install slot SLOT (automation/<SLOT>, e.g. stock-minimal-2) "
                             "as a child of tools/parallel_runner.py: takes the slot lock only, "
                             "requires the runner's machine-lock token in %s / %s, verifies "
                             "serially, skips the results prune, the run-index append, the "
                             "coverage refresh and the stop-request clear"
                             % (slotrun.RUNNER_TOKEN_ENV, slotrun.RUNNER_PID_ENV))
    parser.add_argument("--tests-prebuilt", action="store_true",
                        help="skip the selection-start Parsek.Tests build (the caller built "
                             "it); --slot only")
    parser.add_argument("--report-json",
                        help="write a parsek-run-report/1 JSON (per lane: verdict, failure "
                             "class, attempts, run ids, wall, result paths) to this path at "
                             "the end, refusals included")
    parser.add_argument("--window", choices=slotrun.WINDOW_MODES, default=None,
                        help="what happens to the KSP window after boot: desktop (Parsek moves "
                             "it to --desktop-id; minimised when that did not happen), "
                             "minimize, or normal (default; desktop under --lease, on the "
                             "last virtual desktop that is not the current one)")
    parser.add_argument("--lease", action="store_true",
                        help="fly in this worktree's leased install copy "
                             "(tools/ksp_lease.py claim): takes that copy's slot lock only, "
                             "never the machine lock, renews the lease at every attempt, "
                             "admits the copy against the lease's DLL pin, refuses a lane of "
                             "another profile or one that needs the whole machine")
    parser.add_argument("--desktop-id",
                        help="virtual desktop GUID handed to KSP as %s"
                             % slotrun.DESKTOP_ID_ENV)
    parser.add_argument("--stage-from",
                        help="stage this save instead of the spec's saveTemplate: a "
                             "tools/campaign_runner.py chained stage (<run>/<chain>/<stage>/in "
                             "under results/campaign/, with the runner's handover marker); "
                             "--slot or --lease only, one lane")
    parser.add_argument("--race-from",
                        help="the shared race folder a lane with sharedFolder = \"handover\" "
                             "starts from: a tools/campaign_runner.py stage's race/ folder, "
                             "with the runner's marker; --slot or --lease only, one lane")
    parser.add_argument("--pair-dir",
                        help="a paired lane's barrier folder (results/parallel/<run>/pairs/"
                             "<group>), handed by tools/parallel_runner.py; --slot only, one "
                             "lane, with --pair-shared")
    parser.add_argument("--pair-shared",
                        help="the pair's shared folder (<umbrella>/automation/rs/<run>/<group>), "
                             "what ${raceShared} names for sharedFolder = \"pair\"; with "
                             "--pair-dir")
    parser.add_argument("--sweep-results", action="store_true",
                        help="maintenance: run the results retention sweeps (old _shots, old "
                             "and orphaned _save / _save-<suffix> / _race snapshots, stale "
                             ".verify-private) and exit; "
                             "what the parallel runner calls once after its slots drained")
    parser.add_argument("--refresh-coverage", action="store_true",
                        help="maintenance: refresh coverage/duration/flake from results/ and "
                             "exit")
    args = parser.parse_args(argv)
    slot = args.slot
    if slot is not None:
        try:
            slots.parse_slot_name(slot)
        except slots.SlotError as exc:
            parser.error("--slot: %s" % exc)
        if args.instance_dir:
            parser.error("--slot and --instance-dir are mutually exclusive")
    if args.tests_prebuilt and slot is None:
        parser.error("--tests-prebuilt is accepted only with --slot")
    for flag, value in (("--stage-from", args.stage_from), ("--race-from", args.race_from)):
        if value and slot is None and not args.lease:
            parser.error("%s is accepted only with --slot or --lease (a campaign "
                         "runner's child)" % flag)
    if bool(args.pair_dir) != bool(args.pair_shared):
        parser.error("--pair-dir and --pair-shared go together")
    if args.pair_dir and slot is None:
        parser.error("--pair-dir is accepted only with --slot (a parallel runner's pair child)")
    if args.lease:
        if slot is not None:
            parser.error("--lease and --slot are mutually exclusive")
        if args.instance_dir:
            parser.error("--lease and --instance-dir are mutually exclusive")
        if args.hold:
            parser.error("--hold cannot run under a lease (it needs the whole machine)")
    if args.shared_boot is not None:
        if not 2 <= args.shared_boot <= sharedboot.MAX_LANES_PER_BOOT:
            parser.error("--shared-boot takes 2 to %d lanes" % sharedboot.MAX_LANES_PER_BOOT)
        if slot is not None or args.hold or not hlib.pipelined_verify_enabled(
                os.environ, args.serial_verify):
            parser.error("--shared-boot needs the pipelined selection loop: not with --slot, "
                         "--hold, --serial-verify or %s" % hlib.SERIAL_VERIFY_ENV)
    if args.hold:
        if slot is not None:
            parser.error("--hold cannot run in a slot (it needs the owner at the screen)")
        if not (args.id or args.spec):
            parser.error("--hold takes exactly one scenario: --id ID or --spec PATH")

    runtime = runtime or Runtime()
    umbrella_root = os.path.abspath(args.umbrella_root) if args.umbrella_root else DEFAULT_UMBRELLA_ROOT
    lease = lease_decision = None
    window_mode = args.window or (slotrun.WINDOW_DESKTOP if args.lease else slotrun.WINDOW_NORMAL)
    desktop_id = args.desktop_id
    if args.lease:
        lease_decision, lease = leaseio.resolve(WORKTREE_ROOT, umbrella_root, runtime.now())
        if not lease_decision.ok:
            lease = None
        if window_mode == slotrun.WINDOW_DESKTOP and not desktop_id:
            try:
                desktops, current = runtime.virtual_desktops()
            except Exception as exc:  # noqa: BLE001 - an unreadable registry falls back below
                print("[run] --lease window: cannot read the virtual desktops (%s: %s); "
                      "falling back" % (type(exc).__name__, exc), flush=True)
                desktops, current = [], None
            resolution = parallel.resolve_window_mode(window_mode, desktops, current)
            window_mode, desktop_id = resolution.mode, resolution.desktop_id
            print("[run] --lease window=%s desktopId=%s (%d virtual desktop(s) read)"
                  % (window_mode, desktop_id or "-", len(desktops)), flush=True)
    ctx = SelectionContext(slot=slot, window_mode=window_mode, desktop_id=desktop_id,
                           umbrella_root=umbrella_root, lease_requested=bool(args.lease),
                           lease=lease, lease_decision=lease_decision)
    global _CTX
    prev_ctx, _CTX = _CTX, ctx
    # A slot child and a leased run share the PC with other KSPs: only a KSP in
    # their own instance counts as a zombie.
    runtime.scope_ksp_to_instance = ctx.slot_mode or ctx.lease_requested
    logger = HarnessLogger(default_harness_log_path(slot) if slot
                           else default_harness_log_path())
    selected_ids: List[str] = []
    exit_code = 1
    try:
        exit_code = _run_invocation(args, runtime, umbrella_root, logger, selected_ids)
        return exit_code
    finally:
        if args.report_json:
            write_run_report(args.report_json, slot, exit_code, selected_ids, logger)
        logger.close()
        _CTX = prev_ctx


def write_run_report(path: str, slot: Optional[str], exit_code: int,
                     selected_ids: Sequence[str], logger) -> None:
    """``--report-json``: the caller's read-back of this invocation (slotrun.build_run_report)."""
    report = slotrun.build_run_report(slot, exit_code, selected_ids, _CTX.report_results)
    try:
        path = os.path.abspath(path)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        write_text_atomic(path, json.dumps(report, indent=1, sort_keys=True) + "\n")
        logger.info("Report", "run report -> %s lanes=%d exit=%d"
                    % (path, len(report["lanes"]), exit_code))
    except OSError as exc:
        logger.error("Report", "run report write FAILED %s (%s)" % (path, exc))


def _run_invocation(args, runtime, umbrella_root: str, logger, selected_ids: List[str]) -> int:
    """Everything ``run()`` does after argument parsing; the caller owns the
    logger and the report. Returns the exit code."""
    if args.sweep_results or args.refresh_coverage:
        return _run_maintenance(args, runtime, umbrella_root, logger)

    registry = load_registry()
    specs = load_all_specs()

    expr = build_select_expr(args)
    if expr is None:
        logger.error("Select", "no selection given (use --id / --tier / --tag / --cadence / --ids-file)")
        return 2
    if getattr(args, "spec", None):
        spec_path = os.path.abspath(args.spec)
        try:
            one = load_toml(spec_path)
        except (OSError, ValueError) as exc:
            logger.error("Select", "cannot read --spec %s: %s" % (args.spec, exc))
            return 2
        one["_path"] = spec_path
        selected = [one]
    elif getattr(args, "ids_file", None):
        try:
            with open(args.ids_file, "r", encoding="utf-8") as fh:
                ids_text = fh.read()
        except OSError as exc:
            logger.error("Select", "cannot read --ids-file %s: %s" % (args.ids_file, exc))
            return 2
        selected, unknown_ids = hlib.select_scenarios_by_ids(
            specs, hlib.parse_ids_file_text(ids_text))
        if unknown_ids:
            logger.warn("Select", "--ids-file names %d id(s) no loaded spec carries (skipped, "
                                  "no result row): %s" % (len(unknown_ids), unknown_ids))
    else:
        selected = hlib.select_scenarios(specs, expr)
    selected_ids.extend(str(s.get("id")) for s in selected)
    logger.info("Select", "select expr='%s' -> %d scenarios: %s"
                % (expr, len(selected), [s.get("id") for s in selected]))
    if _CTX.slot_mode:
        logger.info("Select", "slot mode slot=%s instance=%s window=%s"
                    % (_CTX.slot, slots.instance_dir(umbrella_root, _CTX.slot), _CTX.window_mode))
    if _CTX.lease_mode:
        logger.info("Select", "lease mode %s instance=%s window=%s%s"
                    % (leases.describe_lease(_CTX.lease, runtime.now()),
                       slots.instance_dir(umbrella_root, _CTX.lease_slot), _CTX.window_mode,
                       (" desktop=%s" % _CTX.desktop_id) if _CTX.desktop_id else ""))
    elif _CTX.lease_requested:
        logger.error("Select", "lease mode requested but refused: %s"
                     % _lane_refusal_note(hlib.LEASE_INVALID_SUBKIND, None, None))

    def instance_root_fn(profile):
        return _lane_instance({"instanceProfile": profile}, umbrella_root, args)[0] \
            or "<unresolved>"

    if args.dry_run:
        print_dry_run_plan(selected, instance_root_fn, logger)
        # VALIDATE ON --dry-run TOO (2026-07-27). This used to `return 0` straight
        # after printing the plan, so --dry-run rendered a clean plan for a spec
        # validate_spec would REJECT - and the natural read of a green dry-run is
        # "this spec is fine to schedule". A reviewer proved the gap by breaking a
        # logContracts pattern: clean plan, exit 0, and the error surfaced only
        # after the flight. The real run path already validates (below); this makes
        # the FREE check agree with it. Deliberately AFTER the plan print, so the
        # author still gets the plan they asked for, and non-zero so a script can
        # gate on it.
        # Warnings are surfaced too, and bug_ids hoisted out of the loop, so this
        # reports EXACTLY what the real path reports rather than a subset - a spec
        # that looks cleaner on dry-run than on the real run is the same class of
        # gap this block was added to close.
        dry_bug_ids = _load_bug_ids()
        dry_errors = 0
        for spec in selected:
            schemas, schema_errors = resolve_mission_schemas(spec, logger)
            validation = hlib.validate_spec(spec, registry, dry_bug_ids, schemas,
                                            race_fixtures=list_race_fixtures())
            for w in validation.warnings:
                logger.warn("Select", "spec warning id=%s: %s" % (spec.get("id"), w))
            problems = list(validation.errors) + schema_errors
            for problem in problems:
                logger.error("Select", "spec invalid id=%s: %s"
                             % (spec.get("id"), problem))
            dry_errors += len(problems)
        if dry_errors:
            logger.error("Select",
                         "dry-run found %d spec validation error(s)" % dry_errors)
            return 1
        return 0

    if getattr(args, "admit_only", False):
        return admit_only(selected, umbrella_root, args, runtime, logger)

    # A leased run whose lease is gone goes on to its lease-invalid row, which tells the
    # campaign runner more than a usage refusal.
    if _arg_str(args, "stage_from") and not (_CTX.lease_requested and not _CTX.lease_mode):
        refusal, real = _stage_from_refusal(args.stage_from, selected_ids, runtime)
        if refusal:
            logger.error("Select", "refusing --stage-from: %s" % refusal)
            return 2
        _CTX.stage_from = real
        logger.info("Select", "campaign handover accepted: --stage-from %s" % real)
    if _arg_str(args, "race_from") and not (_CTX.lease_requested and not _CTX.lease_mode):
        refusal, real = _race_from_refusal(args.race_from, selected_ids, runtime)
        if refusal:
            logger.error("Select", "refusing --race-from: %s" % refusal)
            return 2
        _CTX.race_from, _CTX.race_awards = real, _race_awards_beside(real)
        logger.info("Select", "campaign handover accepted: --race-from %s" % real)

    if _arg_str(args, "pair_dir"):
        refusal = _pair_args_refusal(args.pair_dir, args.pair_shared, selected, umbrella_root)
        if refusal:
            logger.error("Select", "refusing --pair-dir: %s" % refusal)
            return 2
        # Kept as given (absolute, not resolved), so _pair_shared_root still sees a
        # link on the way and refuses it.
        _CTX.pair_dir = os.path.abspath(args.pair_dir)
        _CTX.pair_shared = os.path.abspath(args.pair_shared)
        logger.info("Select", "pair child accepted: lane=%s pair=%s barriers=%s shared=%s"
                    % (selected[0].get("id"), "/".join(hlib.spec_pair_identity(selected[0])),
                       _CTX.pair_dir, _CTX.pair_shared))
    if getattr(args, "hold", False):
        if len(selected) != 1:
            logger.error("Hold", "--hold needs exactly one scenario; the selection has %d"
                         % len(selected))
            return 2
        refusal = watchlane.hold_refusal(selected[0])
        if refusal:
            logger.error("Hold", "cannot hold %s: %s" % (selected[0].get("id"), refusal))
            return 2

    if _CTX.slot_mode:
        return _run_slot_child(selected, specs, registry, umbrella_root, args, runtime,
                               logger, expr)
    if _CTX.lease_requested:
        return _run_leased(selected, specs, registry, umbrella_root, args, runtime, logger,
                           expr)

    # ---- MACHINE LOCK (whole invocation) ---------------------------------
    # Acquired ONCE here, around the entire selection, and released in the
    # finally below. A nightly therefore holds the machine for its full duration
    # -- which is CORRECT on a one-GPU box: the alternative (the old per-attempt
    # lock) let a sibling take the instance between two scenarios and killed the
    # rest of the selection with non-retryable INVALIDs.
    lock_path = acquire_run_lock(umbrella_root, runtime, logger, selection=expr)
    if lock_path is None:
        holder_note = "machine lock held by a live sibling run or provision"
        logger.error("Lock", "refusing selection '%s': %s. If you are certain no run is "
                             "active, delete %s" % (expr, holder_note, run_lock_path(umbrella_root)))
        for spec in selected:
            _write_instance_locked_result(spec, holder_note, runtime, logger)
        return 1

    # The machine-lock holder owns the Unity screen prefs every KSP on the PC
    # shares: snapshot now, restore after the last KSP exited (below).
    _unity_prefs_step(runtime, umbrella_root, logger, begin=True)
    try:
        if getattr(args, "hold", False):
            return _run_hold(selected[0], registry, umbrella_root, args, runtime,
                             logger, lock_path, expr)
        return _run_selection(selected, specs, registry, umbrella_root, args,
                              runtime, logger, lock_path, expr)
    finally:
        # Restore the prefs and release FIRST so a release warning still reaches
        # an open log; the caller closes it. All of this runs even if the
        # selection raises: an exception must not leave the machine locked until
        # the lease expires.
        _unity_prefs_step(runtime, umbrella_root, logger, begin=False)
        release_slot_locks(logger)
        release_run_lock(lock_path, logger)


def _pair_args_refusal(pair_dir: str, pair_shared: str, selected: Sequence[Dict],
                       umbrella_root: str) -> Optional[str]:
    """Refusal text or None for ``--pair-dir`` / ``--pair-shared``: the file reads
    around ``hlib.pair_child_refusal`` (both folders must exist)."""
    for flag, path in (("--pair-dir", pair_dir), ("--pair-shared", pair_shared)):
        if not os.path.isdir(path):
            return "%s %s is not a folder" % (flag, path)

    def fold(text: str) -> str:
        # The one normalisation: every path AND every spec name compared with a
        # path part goes through it (Windows lower-cases in normcase).
        return os.path.normcase(text).replace(os.sep, "/")

    def norm(p: str) -> str:
        return fold(os.path.realpath(p))

    return hlib.pair_child_refusal(
        _CTX.slot_mode, list(selected), norm(pair_dir), norm(pair_shared),
        norm(os.path.join(RESULTS_DIR, "parallel")),
        norm(os.path.join(umbrella_root, slots.AUTOMATION_DIR, hlib.RACE_SHARED_ROOT)),
        fold=fold)


def _stage_from_refusal(stage_from: str, selected_ids: Sequence[str], runtime: Runtime,
                        env: Optional[Dict[str, str]] = None) -> Tuple[Optional[str], str]:
    """(refusal or None, resolved path) for ``--stage-from``: the file reads
    around ``campaign.stage_from_refusal`` (the handover marker beside the
    folder, the save's persistent.sfs). A slot child's runner holds the machine
    lock, checked at every boundary; a leased run's holds its own lock under
    ``results/campaign/``, checked here."""
    return _handover_refusal(campaign.stage_from_refusal, campaign.HANDOVER_FILE,
                             "persistent.sfs", stage_from, selected_ids, runtime, env)


def _race_from_refusal(race_from: str, selected_ids: Sequence[str], runtime: Runtime,
                       env: Optional[Dict[str, str]] = None) -> Tuple[Optional[str], str]:
    """``_stage_from_refusal`` for ``--race-from``."""
    return _handover_refusal(campaign.race_from_refusal, campaign.RACE_HANDOVER_FILE,
                             "race.cfg", race_from, selected_ids, runtime, env)


def _race_awards_beside(race_dir: str) -> Any:
    """The ``awards`` of the marker beside a handed-over race folder."""
    try:
        with open(os.path.join(os.path.dirname(race_dir), campaign.RACE_HANDOVER_FILE), "r",
                  encoding="utf-8") as fh:
            return json.load(fh).get(campaign.RACE_AWARDS_KEY)
    except (OSError, ValueError, AttributeError):
        return None


def _handover_refusal(decide, marker_file: str, needed_file: str, path: str,
                      selected_ids: Sequence[str], runtime: Runtime,
                      env: Optional[Dict[str, str]]) -> Tuple[Optional[str], str]:
    env = os.environ if env is None else env
    real = os.path.realpath(path)
    root = os.path.realpath(os.path.join(RESULTS_DIR, campaign.CAMPAIGN_RESULTS_DIRNAME))
    if _CTX.lease_mode:
        runner = slotrun.decide_runner_token(
            env.get(slotrun.RUNNER_TOKEN_ENV), env.get(slotrun.RUNNER_PID_ENV),
            machinelock.read_lock(os.path.join(root, campaign.LEASE_RUNNER_LOCK_FILE)),
            runtime.pid_alive, "leased campaign runner's lock")
        if not runner.ok:
            return "no live campaign_runner.py --lease behind it: %s" % runner.reason, real
    try:
        with open(os.path.join(os.path.dirname(real), marker_file), "r",
                  encoding="utf-8") as fh:
            marker = json.load(fh)
    except (OSError, ValueError):
        marker = None

    def norm(p: str) -> str:
        return os.path.normcase(p).replace(os.sep, "/")

    refusal = decide(
        norm(real), norm(root), list(selected_ids), _CTX.slot_mode or _CTX.lease_mode,
        env.get(slotrun.RUNNER_TOKEN_ENV), marker,
        os.path.isfile(os.path.join(real, needed_file)))
    return refusal, real


def _unity_prefs_step(runtime, umbrella_root: str, logger, begin: bool) -> None:
    fn = getattr(runtime, "unity_prefs_begin" if begin else "unity_prefs_end", None)
    if fn is None:
        return
    try:
        fn(umbrella_root, logger)
    except Exception as exc:  # noqa: BLE001 - prefs hygiene never costs a run
        logger.warn("UnityPrefs", "unity prefs %s FAILED (%s: %s)"
                    % ("snapshot" if begin else "restore", type(exc).__name__, exc))


def _run_slot_child(selected, specs, registry, umbrella_root: str, args, runtime, logger,
                    expr: str) -> int:
    """A ``--slot`` child: no machine lock (the runner holds it), the runner token
    checked now and at every attempt boundary, the slot lock for the selection."""
    decision = check_runner_token(umbrella_root, runtime)
    if not decision.ok:
        note = "runner check failed: %s" % decision.reason
        logger.error("Lock", "refusing selection '%s' in slot %s: %s"
                     % (expr, _CTX.slot, decision.reason))
        for spec in selected:
            _write_selection_refusal_result(spec, hlib.RUNNER_TOKEN_SUBKIND, note, logger)
        return 1
    logger.info("Lock", "runner check ok: %s" % decision.reason)
    instance_dir = slots.instance_dir(umbrella_root, _CTX.slot)
    try:
        if not ensure_instance_slot_lock(instance_dir, umbrella_root, runtime, logger, expr):
            note = _lane_refusal_note(hlib.SLOT_LOCKED_SUBKIND, None, instance_dir)
            for spec in selected:
                _write_selection_refusal_result(spec, hlib.SLOT_LOCKED_SUBKIND, note, logger)
            return 1
        return _run_selection(selected, specs, registry, umbrella_root, args, runtime,
                              logger, None, expr)
    finally:
        release_slot_locks(logger)


def _run_leased(selected, specs, registry, umbrella_root: str, args, runtime, logger,
                expr: str) -> int:
    """A ``--lease`` run: no machine lock and no Unity prefs duty (a lease claim
    took the prefs snapshot, the last release restores it), the lease renewed now
    and at every attempt boundary, the leased copy's slot lock for the selection.
    Every other duty of a serial run stays: this worktree's results, coverage and
    retention sweeps are its own, and the run-index append takes a machine-wide
    mutex."""
    if not _CTX.lease or not renew_lease(umbrella_root, runtime, logger):
        note = _lane_refusal_note(hlib.LEASE_INVALID_SUBKIND, None, None)
        logger.error("Lease", "refusing selection '%s': %s" % (expr, note))
        for spec in selected:
            _write_selection_refusal_result(spec, hlib.LEASE_INVALID_SUBKIND, note, logger)
        return 1
    instance_dir = slots.instance_dir(umbrella_root, _CTX.lease_slot)
    try:
        if not ensure_instance_slot_lock(instance_dir, umbrella_root, runtime, logger, expr):
            note = _lane_refusal_note(hlib.SLOT_LOCKED_SUBKIND, None, instance_dir)
            for spec in selected:
                _write_selection_refusal_result(spec, hlib.SLOT_LOCKED_SUBKIND, note, logger)
            return 1
        return _run_selection(selected, specs, registry, umbrella_root, args, runtime,
                              logger, None, expr)
    finally:
        release_slot_locks(logger)


def _run_maintenance(args, runtime, umbrella_root: str, logger) -> int:
    """``--sweep-results`` / ``--refresh-coverage``: under the machine lock, or
    under a live parallel runner's (its token in the env)."""
    lock_path = None
    if os.environ.get(slotrun.RUNNER_TOKEN_ENV):
        decision = check_runner_token(umbrella_root, runtime)
        if not decision.ok:
            logger.error("Lock", "maintenance refused: runner check failed: %s"
                         % decision.reason)
            return 1
        logger.info("Lock", "maintenance under the parallel runner: %s" % decision.reason)
    else:
        lock_path = acquire_run_lock(umbrella_root, runtime, logger, selection="maintenance")
        if lock_path is None:
            logger.error("Lock", "maintenance refused: the machine lock is held")
            return 1
    try:
        if args.sweep_results:
            sweep_results_dir(logger)
        if args.refresh_coverage:
            refresh_coverage_and_flake(load_all_specs(), load_registry(), logger)
        return 0
    finally:
        release_run_lock(lock_path, logger)


def sweep_results_dir(logger) -> None:
    """The results retention passes a slot child skips, once: old ``_shots`` dirs,
    old / orphaned ``_save``, ``_save-<suffix>`` and ``_race`` snapshots and leftover
    old ``_partparity`` sweeps, old / orphaned ``_save`` snapshots and leftover
    ``.verify-private`` copies.
    Run only while no lane is flying (the runner calls it after its slots drained)."""
    if not os.path.isdir(RESULTS_DIR):
        logger.info("Artifacts", "sweep: no results dir at %s" % RESULTS_DIR)
        return
    _prune_shots_dirs("", logger)
    _prune_partparity_dirs("", logger)
    _prune_save_snapshot_dirs("", logger)
    _prune_named_save_snapshot_dirs((), logger)
    _prune_race_snapshot_dirs("", logger)
    stale_copies = os.path.join(RESULTS_DIR, POST_QUIT_COPY_DIRNAME)
    if os.path.isdir(stale_copies):
        logger.info("Pipeline", "sweep: removing %d stale post-quit copy dir(s): %s"
                    % (len(os.listdir(stale_copies)), stale_copies))
        shutil.rmtree(stale_copies, ignore_errors=True)
    logger.info("Artifacts", "sweep: results retention done (%s)" % RESULTS_DIR)


ADMIT_ONLY_SUMMARY_PREFIX = "admit-only summary"


def admit_only(selected, umbrella_root, args, runtime, logger) -> int:
    """``--admit-only``: the ADMIT step for every instance profile the selection
    touches, in first-use order, plus the mission venv admit when the selection
    holds an autopilot lane. Reads files only: no lock, no build, no launch, no
    result row. It is a PREFLIGHT, not an authority: every lane still admits for
    itself at launch. Prints one ``admit instance=`` line per profile (the same
    line a lane writes) and one summary line; exits 0 when all admit, else 1."""
    profiles: List[str] = []
    for spec in selected:
        profile = spec.get("instanceProfile")
        if profile not in profiles:
            profiles.append(profile)
    drifted: List[str] = []
    for profile in profiles:
        instance_dir = _lane_instance({"instanceProfile": profile}, umbrella_root, args)[0]
        if instance_dir is None:
            logger.error("Admit", "admit instance=%s manifest=missing result=DRIFT "
                                  "(cannot resolve the instance dir)" % profile)
            drifted.append(str(profile))
            continue
        admission, _diff, _ref = admit_instance_dir(profile, instance_dir, umbrella_root,
                                                    logger)
        if not admission.admitted:
            drifted.append(str(profile))
    venv = "n/a"
    if any((s.get("driver", {}) or {}).get("kind") == "autopilot" for s in selected):
        stamp = runtime.read_venv_stamp(VENV_STAMP_PATH)
        requirements = _parse_requirements(runtime.read_requirements_text(REQUIREMENTS_PATH))
        venv_ok, _subkind = hlib.venv_admission(stamp, requirements)
        venv = "OK" if venv_ok else ("MISSING" if not stamp else "DRIFT")
        logger.info("Mission", "mission venv-admit stamp=%s result=%s" % (VENV_STAMP_PATH, venv))
    ok = not drifted and venv in ("OK", "n/a")
    line = "%s profiles=%s drifted=%s venv=%s result=%s" % (
        ADMIT_ONLY_SUMMARY_PREFIX, ",".join(str(p) for p in profiles) or "-",
        ",".join(drifted) or "-", venv, "OK" if ok else "UNFIT")
    (logger.info if ok else logger.warn)("Admit", line)
    return 0 if ok else 1


def stop_request_path() -> str:
    return os.path.join(RESULTS_DIR, hlib.STOP_REQUEST_FILENAME)


def clear_stale_stop_request(logger) -> None:
    """A stop request left over from a run that already ended must not stop this
    one: drop it at selection start, with one line saying so. Never in a
    ``--slot`` child: the stop request is the parallel runner's to clear."""
    if _CTX.slot_mode:
        return
    path = stop_request_path()
    if os.path.exists(path):
        try:
            os.remove(path)
            logger.info("Select", "removed a stale stop request left by an earlier run: %s" % path)
        except OSError as exc:
            logger.warn("Select", "could not remove a stale stop request %s: %s" % (path, exc))


def consume_stop_request(logger) -> bool:
    """True (and the request file removed) when a stop has been requested. A
    ``--slot`` child honours it READ-ONLY: the runner and every sibling child
    must see the same request."""
    path = stop_request_path()
    if not os.path.exists(path):
        return False
    if _CTX.slot_mode:
        logger.warn("Select", "stop request %s present; honoured read-only (slot mode)" % path)
        return True
    try:
        os.remove(path)
    except OSError as exc:
        logger.warn("Select", "stop request %s could not be removed (%s); honouring it anyway"
                    % (path, exc))
    return True


def _run_selection(selected, specs, registry, umbrella_root, args, runtime, logger,
                   lock_path, expr) -> int:
    """The selection loop, running under an already-held machine lock."""
    if getattr(args, "keep_stop_request", False) is not True:
        clear_stale_stop_request(logger)
    if getattr(args, "tests_prebuilt", False) is True:
        prebuilt_ok = _accept_prebuilt_tests(runtime, logger)
    else:
        prebuilt_ok = _prebuild_tests_for_selection(runtime, logger)
    # Build Parsek.Tests ONCE, before the first lane, so every verifier subprocess
    # (seed analyzer, analyzer, log validation) runs -NoBuild behind it. A failed
    # build refuses the WHOLE selection pre-boot with one INVALID(tooling-build) row
    # per scenario, like the lock refusal: verifiers must never judge a flight with
    # whatever stale assembly happens to be on disk.
    if not prebuilt_ok:
        note = "Parsek.Tests build failed at selection start (see the Build log line)"
        for spec in selected:
            _write_selection_refusal_result(spec, hlib.TESTS_BUILD_INVALID_SUBKIND,
                                            note, logger)
        return 1
    # Validate every selected spec; an invalid spec is SKIPPED with an INVALID-SPEC
    # result (never launches KSP), so one broken spec cannot abort the batch.
    bug_ids = _load_bug_ids()
    # A slot child verifies serially: no .verify-private copies beside its siblings'.
    serial_flag = bool(getattr(args, "serial_verify", False)) or _CTX.slot_mode
    refresh_coverage = not (args.no_coverage or _CTX.slot_mode) if args is not None else False
    if hlib.pipelined_verify_enabled(os.environ, serial_flag):
        exit_code, ran_any = _run_selection_pipelined(selected, registry, bug_ids,
                                                      umbrella_root, args, runtime, logger,
                                                      lock_path, expr)
        if ran_any and refresh_coverage:
            refresh_coverage_and_flake(specs, registry, logger)
        if ran_any:
            _trim_old_results(umbrella_root, logger)
            _compress_results(logger)
        return exit_code
    exit_code = 0
    ran_any = False
    ran_count = 0
    for index, spec in enumerate(selected):
        if consume_stop_request(logger):
            logger.warn("Select", hlib.format_stop_honoured_line(ran_count,
                                                                 len(selected) - index))
            break
        # Refresh our lease at each scenario boundary so a long but LIVE
        # selection can never expire out from under itself.
        #
        # Losing the lock here is FATAL, not a warning. If a sibling reclaimed
        # us (lease overrun, or a hand-deleted lockfile) it is now flying the
        # same instance; continuing would put two KSPs on one kRPC port and one
        # GPU, which is the exact failure this lock exists to prevent -- and the
        # resulting flight could report a confident false PASS. Stop the
        # selection and leave the remaining scenarios unrun rather than produce
        # evidence we cannot trust.
        if not heartbeat_run_lock(lock_path, runtime, logger, selection=expr):
            logger.error("Lock", "lost the machine lock mid-selection; a sibling has "
                                 "reclaimed it. Stopping after %d scenario(s) rather than "
                                 "running unlocked." % ran_count)
            # Leave the same evidence the acquire-refusal path leaves: one
            # INVALID(instance-locked) row per ABANDONED scenario. Without this
            # the unrun tail is simply absent from results/, which reads as
            # "never selected" rather than "stopped because the lock was lost".
            note = "machine lock lost mid-selection after %d scenario(s)" % ran_count
            for abandoned in selected[index:]:
                _write_instance_locked_result(abandoned, note, runtime, logger)
            return max(exit_code, 1)
        # The slot half: a slot child's runner must still hold the machine, and
        # every slot lock this invocation holds must still be ours.
        stop = _selection_boundary_check(umbrella_root, runtime, logger, expr)
        if stop is not None:
            for abandoned in selected[index:]:
                _write_selection_refusal_result(abandoned, stop[0], stop[1], logger)
            return max(exit_code, 1)
        # M-B1 spec admission: resolve the autopilot mission ref SHELL-SIDE (read
        # the mission's declared schema toml + confirm the mission .py exists) and
        # hand the parsed registry to the pure validator. A missing schema / missing
        # mission .py is a spec-invalid INVALID (no KSP boot for a mission that
        # cannot run). Non-autopilot specs get (None, []) -- unchanged seam path.
        mission_schemas, mission_errors = resolve_mission_schemas(spec, logger)
        validation = hlib.validate_spec(spec, registry, bug_ids, mission_schemas,
                                        race_fixtures=list_race_fixtures())
        for w in validation.warnings:
            logger.warn("Select", "spec warning id=%s: %s" % (spec.get("id"), w))
        all_errors = list(validation.errors) + mission_errors
        if all_errors:
            logger.warn("Select", "spec invalid id=%s reasons=%s"
                        % (spec.get("id"), all_errors))
            _write_invalid_spec_result(spec, all_errors, runtime, logger)
            exit_code = 1
            continue

        profile = spec.get("instanceProfile")
        instance_dir, refusal = _lane_instance(spec, umbrella_root, args)
        if refusal is None and instance_dir is not None and not ensure_instance_slot_lock(
                instance_dir, umbrella_root, runtime, logger, expr):
            refusal = hlib.SLOT_LOCKED_SUBKIND
        if refusal is not None:
            note = _lane_refusal_note(refusal, profile, instance_dir, spec)
            logger.warn("Admit", "lane %s refused INVALID(%s): %s"
                        % (spec.get("id"), refusal, note))
            _write_selection_refusal_result(spec, refusal, note, logger)
            exit_code = 1
            continue
        if instance_dir is None:
            logger.error("Admit", "cannot resolve instance dir for profile=%s" % profile)
            exit_code = 1
            continue

        ran_any = True
        ran_count += 1
        terminal = _run_scenario_with_retry(spec, instance_dir, umbrella_root, runtime, logger)
        if terminal["verdict"] in (hlib.VERDICT_PARSEK_FAIL, hlib.VERDICT_INVALID,
                                   hlib.VERDICT_KILLED, hlib.VERDICT_XPASS):
            exit_code = max(exit_code, 1)

    if ran_any and refresh_coverage:
        refresh_coverage_and_flake(specs, registry, logger)
    if ran_any:
        _trim_old_results(umbrella_root, logger)
        _compress_results(logger)

    # The caller (run) owns logger.close() -- it must happen AFTER the lock is
    # released in its finally, so a release warning still reaches the log.
    return exit_code


def _run_hold(spec, registry, umbrella_root, args, runtime, logger, lock_path,
              expr) -> int:
    """``--hold``: one attempt, no retry, under the already-held machine lock.
    The verifier chain never runs, so the Parsek.Tests build is needed only when
    staging injects recordings. Exit 0 on OBSERVED, 1 otherwise."""
    clear_stale_stop_request(logger)
    validation = hlib.validate_spec(spec, registry, _load_bug_ids(), None)
    for w in validation.warnings:
        logger.warn("Select", "spec warning id=%s: %s" % (spec.get("id"), w))
    if validation.errors:
        for problem in validation.errors:
            logger.error("Select", "spec invalid id=%s: %s" % (spec.get("id"), problem))
        return 1
    injected = ((spec.get("fixture") or {}).get("injectedRecordings") or "none")
    if injected != "none" and not _prebuild_tests_for_selection(runtime, logger):
        logger.error("Hold", "Parsek.Tests build failed; the injector needs it")
        return 1
    instance_dir, refusal = _lane_instance(spec, umbrella_root, args)
    if refusal is None and instance_dir is not None and not ensure_instance_slot_lock(
            instance_dir, umbrella_root, runtime, logger, expr):
        refusal = hlib.SLOT_LOCKED_SUBKIND
    if refusal is not None or instance_dir is None:
        logger.error("Hold", "lane %s refused: %s" % (
            spec.get("id"), _lane_refusal_note(refusal or "instance-unresolved",
                                               spec.get("instanceProfile"), instance_dir)))
        return 1
    plan = watchlane.plan_hold(spec)
    hold = HoldContext(plan, float(args.hold_max_minutes), lock_path, expr)
    logger.info("Hold", "hold run id=%s: drive steps 0..%d, hold before step %d (%s); "
                        "skipped=%s"
                % (spec.get("id"), plan.hold_index - 1, plan.hold_index, plan.source,
                   [c for _i, c in plan.skipped]))
    result = run_attempt(spec, instance_dir, umbrella_root, runtime, 1, False, logger,
                         hold=hold)
    logger.info("Hold", "hold run done: verdict=%s note=%s (not archived, not indexed)"
                % (result.get("verdict"), result.get("note")))
    return 0 if result.get("verdict") == hlib.HOLD_VERDICT_OBSERVED else 1


class _ScenarioRetryState:
    """One scenario's attempts under its retry policy. The serial path
    (_run_scenario_with_retry) and the pipelined selection loop fold attempts in
    through the same ``record`` / ``finish`` calls, so the retry decision, the
    terminal, the flakedThenPassed rewrite and the Retry / Classify / Cost lines are
    one implementation; the pipelined loop differs only in WHEN an attempt's result
    arrives (one lane later) and so when attempt 2 flies."""

    def __init__(self, spec: Dict, run_ordinal: int):
        self.spec = spec
        self.retry_policy = (spec.get("retry", {}) or {}).get("policy", "once")
        self.attempts: List[hlib.Verdict] = []
        self.attempt_results: List[Dict] = []
        self.last_result: Optional[Dict] = None
        self.prior_boot_crashed = False
        self.attempts_wall = 0.0
        self.attempts_run = 0
        # ONE run-instance ordinal for the whole scenario run, resolved (and warned
        # about) exactly once by the caller, then carried into both attempts --
        # `..._run2` and `..._run2_a2` -- instead of each attempt disambiguating on
        # its own and drifting onto different stems. Each attempt still re-stamps
        # its own minute (a long flight rolls the clock over), so the ordinal is
        # what is carried, not the whole id; `_a<N>` stays the terminal suffix.
        self.run_ordinal = run_ordinal

    def record(self, result: Dict, logger) -> bool:
        """Fold in one finished attempt; True when the policy calls for another."""
        attempt = self.attempts_run + 1
        self.last_result = result
        self.attempt_results.append(result)
        self.attempts_run = attempt
        wall = result.get("wallSeconds")
        if isinstance(wall, (int, float)) and not isinstance(wall, bool):
            self.attempts_wall += float(wall)
        v = hlib.Verdict(result["verdict"], result.get("subkind", ""), False,
                         "", result.get("expectedFail", {}).get("matched", False),
                         result.get("note", ""))
        self.attempts.append(v)
        self.prior_boot_crashed = (result.get("subkind") == "boot-crash")
        retry, retry_skip = hlib.decide_retry(v, attempt, self.retry_policy, result)
        if retry_skip is not None:
            result[hlib.RETRY_SKIPPED_KEY] = retry_skip
            logger.info("Retry", hlib.format_retry_skip_line(self.spec.get("id"), retry_skip))
        if not retry:
            return False
        logger.info("Retry", "retry scenario=%s attempt=2 reason=%s"
                    % (self.spec.get("id"), result["verdict"]))
        return True

    def finish(self, logger) -> "hlib.Verdict":
        """The terminal: flakedThenPassed rewrite, enriched result, sheet, Cost line.
        Returns the terminal verdict; the caller archives after this."""
        last_result = self.last_result
        terminal = hlib.resolve_terminal(self.attempts)
        flaked_then_passed = (terminal.note == "flakedThenPassed"
                              and last_result is not None)
        if flaked_then_passed:
            last_result["note"] = "flakedThenPassed"
            logger.info("Classify", "verdict=PASS scenario=%s reason=flakedThenPassed (attempt-1 INVALID)"
                        % self.spec.get("id"))
        if last_result is not None:
            last_result["attemptsWallSeconds"] = int(round(self.attempts_wall))
            # Re-write the enriched record. The summary line is appended ONLY on
            # the flakedThenPassed path (which is what it always did); the plain
            # path already wrote its summary line inside run_attempt and must not
            # write a second one.
            write_result(last_result, logger, append_summary=flaked_then_passed)
            # Re-render the sheet + index over the enriched record (idempotent;
            # failure-isolated exactly like the in-attempt generation).
            _generate_contact_sheet(last_result["runId"], logger)
        logger.info("Cost", "scenario cost attempts=%d wallTotal=%ds terminal=%s"
                    % (self.attempts_run, int(round(self.attempts_wall)), terminal.verdict))
        return terminal


def _run_scenario_with_retry(spec, instance_dir, umbrella_root, runtime, logger) -> Dict:
    """Run a scenario with the spec's retry policy and return the LAST attempt's
    result, enriched with ``attemptsWallSeconds`` (audit finding G6).

    Before this, each attempt wrote its own result and nothing summed them, so
    B7-duna burning 794 + 776 = 1,570 wall seconds across two INVALID attempts
    and producing nothing was traceable only as two unrelated summary lines.
    """
    state = _ScenarioRetryState(spec, _resolve_run_id(spec.get("id"), 1, 1, logger).ordinal)
    for attempt in (1, 2):
        result = run_attempt(spec, instance_dir, umbrella_root, runtime, attempt,
                             state.prior_boot_crashed, logger, run_ordinal=state.run_ordinal)
        if not state.record(result, logger):
            break
    state.finish(logger)
    # HARNESS-RESULTS-ARCHIVE: copy each attempt's durable artifacts outside the
    # worktree. Verdict-neutral (Warn on failure); last, so the copied harness
    # log already holds this scenario's Retry / Cost lines.
    _archive_attempt_results(state.attempt_results, umbrella_root, instance_dir, logger)
    return state.last_result


class _PipelineScenario:
    """One admitted scenario in the pipelined selection loop."""

    def __init__(self, spec: Dict, instance_dir: str, state: _ScenarioRetryState):
        self.spec = spec
        self.instance_dir = instance_dir
        self.state = state
        # The scenario's post-quit lines (worker output, Retry, Classify, Result,
        # Sheet, Cost) are held here until its terminal and then written as ONE
        # block, so a Cost block in the invocation log carries only this
        # scenario's Result / Retry / Cost lines while other lanes fly in between.
        self.deferred = _BufferedLogger()
        # runId -> the deployed DLL's sha256 when that attempt's KSP exited, for
        # the archive (which runs after the next lane has staged the instance).
        self.dll_sha_by_run: Dict[str, Optional[str]] = {}
        self.finalized = False


_TERMINAL_RED_VERDICTS = (hlib.VERDICT_PARSEK_FAIL, hlib.VERDICT_INVALID,
                          hlib.VERDICT_KILLED, hlib.VERDICT_XPASS)


def _pipeline_finalize(scen: _PipelineScenario, umbrella_root: str, logger) -> int:
    """The scenario's terminal: finish (rewrite, sheet, Cost) into its held block,
    write the block, then archive (which slices the block back out of the log).
    Returns the exit-code contribution. Idempotent: a second call is a no-op."""
    if scen.finalized:
        return 0
    scen.finalized = True
    if scen.state.attempts_run:
        scen.state.finish(scen.deferred)
    scen.deferred.replay(logger)
    scen.deferred = _BufferedLogger()
    if not scen.state.attempts_run:
        return 0
    _archive_attempt_results(scen.state.attempt_results, umbrella_root, scen.instance_dir,
                             logger, dll_sha_by_run=scen.dll_sha_by_run)
    last = scen.state.last_result or {}
    return 1 if last.get("verdict") in _TERMINAL_RED_VERDICTS else 0


class _PipelineLane:
    """One lane's post-quit work on its worker thread, plus how far the main loop
    got with it. ``joined`` / ``recorded`` make _pipeline_join safe to call again
    after an interrupted call (the drain does), without dropping or double-recording
    the attempt: _ScenarioRetryState.record is not idempotent."""

    def __init__(self, scen: Optional[_PipelineScenario], deferred: _DeferredAttempt):
        self.scen = scen
        self.deferred = deferred
        self.bg = _BackgroundVerifier("post-quit-%s" % (deferred.run_id or "row"),
                                      deferred.finish)
        self.joined = False
        self.result: Optional[Dict] = None
        self.recorded = False
        self.retry = False


def _pipeline_join(lane: _PipelineLane, queue, umbrella_root: str, logger,
                   allow_retry: bool = True,
                   no_retry_reason: str = "the machine lock was lost",
                   session: Optional[SharedSession] = None) -> int:
    """Wait for a lane's post-quit work, fold its result into the scenario and
    either queue the retry at the FRONT (it flies next, i.e. right after the lane
    that was flying meanwhile) or finalize. Returns the exit-code contribution.

    A worker that RAISED still yields a row: its buffered lines are kept and
    ``fail`` writes INVALID(post-quit-error) naming the exception, so a harness
    defect can never read as a verdict the chain did not reach. Re-entrant: a call
    interrupted part-way (Ctrl-C inside the join) is resumed by the next call.

    With a shared-boot ``session`` a provisional lane is queued again as a NEW scenario at
    the end (so whatever stops the selection treats it as not flown), and a retry goes to
    the end too: neither may break up the lanes of a live boot."""
    scen, deferred = lane.scen, lane.deferred
    target = scen.deferred if scen is not None else logger
    if not lane.joined:
        try:
            result = lane.bg.join(target)
        except Exception as exc:  # noqa: BLE001 - becomes the lane's INVALID row
            target.error("Pipeline", "post-quit work FAILED run=%s (%s: %s); the lane is "
                                     "INVALID(%s)"
                         % (deferred.run_id, type(exc).__name__, exc,
                            hlib.POST_QUIT_ERROR_SUBKIND))
            result = deferred.fail(target, exc) if deferred.fail is not None else None
            if result is None:
                lane.joined = lane.recorded = True
                return 1
        lane.result = result
        lane.joined = True
    if scen is None:
        # A spec-invalid row: no scenario, no Cost line, exactly as serial.
        lane.recorded = True
        return 0
    if (lane.result or {}).get(hlib.RESULT_MODE_KEY) == hlib.RESULT_MODE_SHARED_PROVISIONAL:
        if not scen.finalized:
            scen.finalized = True
            scen.deferred.replay(logger)
            scen.deferred = _BufferedLogger()
            if session is not None and allow_retry:
                session.owed[scen.spec.get("id")] = lane.result["sharedBoot"]
                session.undecided.add(scen.spec.get("id"))
                queue.append(("new", scen.spec))
            else:
                logger.warn("SharedBoot", "scenario=%s has NO verdict: its flight alone was "
                                          "not flown (%s)" % (scen.spec.get("id"),
                                                              no_retry_reason))
                return 1
        return 0
    if not lane.recorded:
        lane.retry = scen.state.record(lane.result, scen.deferred)
        lane.recorded = True
        if lane.retry and allow_retry:
            if session is not None:
                queue.append(("retry", scen))
            else:
                queue.appendleft(("retry", scen))
            return 0
        if lane.retry:
            scen.deferred.warn("Retry", "retry scenario=%s attempt=2 NOT flown: %s; "
                                        "attempt 1 is the terminal"
                               % (scen.spec.get("id"), no_retry_reason))
    elif ("retry", scen) in queue:
        return 0  # its owed retry is queued; whoever empties the queue closes it
    if session is not None and scen.spec.get("id") in session.undecided:
        session.undecided.discard(scen.spec.get("id"))
        scen.deferred.info("SharedBoot", sharedboot.outcome_line(
            scen.spec.get("id"), session.owed[scen.spec.get("id")],
            (scen.state.last_result or {}).get("verdict") or "none"))
    return _pipeline_finalize(scen, umbrella_root, logger)


# How long the drain keeps waiting for a lane's post-quit thread (it may be reading
# the LIVE instance, for an in-place lane) before it gives up on that lane. The
# caller releases the machine lock after the drain, so this bounds that wait too.
PIPELINE_DRAIN_JOIN_SECONDS = float(ANALYZER_TIMEOUT_SECONDS + COLLECT_LOGS_TIMEOUT_SECONDS)


def _pipeline_wait_thread(lane: _PipelineLane, logger, bound: float) -> bool:
    """Block (bounded, logged) until the lane's worker thread has finished; another
    Ctrl-C while waiting is logged and the wait goes on. True when it finished."""
    start = time.monotonic()
    announced = False
    while lane.bg.alive():
        waited = time.monotonic() - start
        if waited >= bound:
            logger.error("Pipeline", "post-quit work for run=%s still running after %.0fs; "
                                     "leaving it unfinalized" % (lane.deferred.run_id, bound))
            return False
        if not announced:
            logger.warn("Pipeline", "stopping: waiting up to %.0fs for run=%s's post-quit "
                                    "work to finish before the lock is released"
                        % (bound, lane.deferred.run_id))
            announced = True
        try:
            lane.bg.wait(1.0)
        except KeyboardInterrupt:
            logger.warn("Pipeline", "interrupt ignored: run=%s's post-quit work is still "
                                    "running (%.0fs of %.0fs)"
                        % (lane.deferred.run_id, time.monotonic() - start, bound))
    return True


def _pipeline_drain(worker, flown, queue, active, umbrella_root: str, logger,
                    reason: str) -> None:
    """The selection is stopping early (an exception, Ctrl-C). Land the lane in
    post-quit work and the lane that just flew, then close every scenario that has
    attempts but no terminal yet (an owed retry, or the retry that was flying), so
    each keeps its result rows, held lines, Cost line and archive entry. A lane's
    thread is waited for (bounded) before anything is finalized, and before the
    caller releases the lock. Best effort: a failure here is logged, never raised
    over the original exception."""
    # One lane at a time, as in the loop: the flown lane's worker starts only once
    # the lane in post-quit work has landed, so no two write results/ at once.
    for item in (worker, flown):
        if item is None:
            continue
        lane = item
        if not isinstance(item, _PipelineLane):
            try:
                lane = _PipelineLane(*item)
            except BaseException as exc:  # noqa: BLE001 - never mask the original
                logger.error("Pipeline", "starting the last lane's post-quit work FAILED "
                                         "(%s: %s)" % (type(exc).__name__, exc))
                continue
        if not _pipeline_wait_thread(lane, logger, PIPELINE_DRAIN_JOIN_SECONDS):
            # Still running past the bound: starting another lane's work beside it
            # would break the one-writer rule, so stop here.
            break
        try:
            _pipeline_join(lane, queue, umbrella_root, logger, allow_retry=False,
                           no_retry_reason=reason)
        except BaseException as exc:  # noqa: BLE001 - never mask the original
            logger.error("Pipeline", "draining run=%s FAILED (%s: %s)"
                         % (lane.deferred.run_id, type(exc).__name__, exc))
    open_scens = [item for kind, item in queue if kind == "retry"]
    if active is not None and active not in open_scens:
        open_scens.append(active)
    for scen in open_scens:
        if scen.finalized:
            continue
        if scen.state.attempts_run:
            scen.deferred.warn("Retry", "retry scenario=%s attempt=%d NOT flown: %s; "
                                        "attempt %d is the terminal"
                               % (scen.spec.get("id"), scen.state.attempts_run + 1,
                                  reason, scen.state.attempts_run))
        try:
            _pipeline_finalize(scen, umbrella_root, logger)
        except BaseException as exc:  # noqa: BLE001 - never mask the original
            logger.error("Pipeline", "closing scenario=%s FAILED (%s: %s)"
                         % (scen.spec.get("id"), type(exc).__name__, exc))
    queue.clear()


def _shared_session(args, runtime) -> Optional[SharedSession]:
    per_boot = getattr(args, "shared_boot", None)
    return (SharedSession(per_boot, runtime)
            if isinstance(per_boot, int) and per_boot > 1 else None)


def _run_selection_pipelined(selected, registry, bug_ids, umbrella_root, args, runtime,
                             logger, lock_path, expr) -> Tuple[int, bool]:
    """The selection loop with pipelined post-quit verification. Returns
    ``(exit_code, ran_any)``.

    One lane flies at a time and at most one lane is in post-quit work, so the
    machine lock, instance staging and KSP launch stay strictly serial. Each turn:
    join the worker (the lane before the one that just flew), queue its retry or
    finalize its scenario, start the worker on the lane that just flew, then fly
    the next queued lane. A retry therefore flies one lane later than on the
    serial path; per-scenario attempt numbering, run ids, the retry rules and the
    terminal lines are unchanged (_ScenarioRetryState)."""
    logger.info("Pipeline", "post-quit verification pipelined: lane N verifies on a "
                            "private copy while lane N+1 stages and boots; a retry "
                            "flies after the lane in flight (opt out: %s=1 or "
                            "--serial-verify)" % hlib.SERIAL_VERIFY_ENV)
    try:
        # Load once here: the worker and the main loop both render sheets.
        _load_contact_sheet_module()
    except Exception:  # noqa: BLE001 - the sheet step logs its own failure later
        pass
    # A copy is deleted when its lane lands; one left behind belongs to an
    # invocation that died mid-lane. This one holds the machine lock, so none of
    # them is in use.
    stale_copies = os.path.join(RESULTS_DIR, POST_QUIT_COPY_DIRNAME)
    if os.path.isdir(stale_copies):
        logger.info("Pipeline", "removing %d stale post-quit copy dir(s) left by an "
                                "earlier invocation: %s"
                    % (len(os.listdir(stale_copies)), stale_copies))
        shutil.rmtree(stale_copies, ignore_errors=True)
    exit_code = 0
    ran_any = False
    ran_count = 0
    session = _shared_session(args, runtime)
    if session is not None:
        selected = sharedboot.order_selection(selected)
        shareable = sum(1 for spec in selected if not sharedboot.ineligible_reason(spec))
        logger.info("SharedBoot", "on: up to %d lanes per KSP; %d of %d selected lane(s) may "
                                  "share, flown first and grouped by boot"
                    % (session.per_boot, shareable, len(selected)))
    queue = deque(("new", spec) for spec in selected)
    worker = None
    flown = None
    active = None
    prior_ksp_killed = False
    try:
        while queue or worker is not None or flown is not None:
            # `worker` is cleared only once its join has returned, so an interrupt
            # inside the join leaves the lane where _pipeline_drain finds it.
            if worker is not None:
                exit_code = max(exit_code, _pipeline_join(worker, queue, umbrella_root,
                                                          logger, session=session))
                worker = None
            if flown is not None:
                pending, flown = flown, None
                worker = _PipelineLane(*pending)
                if worker.deferred.in_place:
                    # Its finish reads the live instance: land it before anything
                    # stages over that.
                    exit_code = max(exit_code, _pipeline_join(worker, queue, umbrella_root,
                                                              logger, session=session))
                    worker = None
            if not queue:
                continue
            # Same contract as the serial loop: losing the lock is fatal, and every
            # scenario that has not flown gets its INVALID(instance-locked) row.
            if not heartbeat_run_lock(lock_path, runtime, logger, selection=expr):
                logger.error("Lock", "lost the machine lock mid-selection; a sibling has "
                                     "reclaimed it. Stopping after %d scenario(s) rather "
                                     "than running unlocked." % ran_count)
                if worker is not None:
                    exit_code = max(exit_code, _pipeline_join(worker, queue, umbrella_root,
                                                              logger, allow_retry=False))
                    worker = None
                note = "machine lock lost mid-selection after %d scenario(s)" % ran_count
                for kind, item in list(queue):
                    if kind == "new":
                        _write_instance_locked_result(item, note, runtime, logger)
                    else:
                        item.deferred.warn("Retry", "retry scenario=%s attempt=2 NOT "
                                                    "flown: %s; attempt 1 is the terminal"
                                           % (item.spec.get("id"), note))
                        exit_code = max(exit_code,
                                        _pipeline_finalize(item, umbrella_root, logger))
                queue.clear()
                return max(exit_code, 1), ran_any
            stop = _selection_boundary_check(umbrella_root, runtime, logger, expr)
            if stop is not None:
                if worker is not None:
                    exit_code = max(exit_code, _pipeline_join(worker, queue, umbrella_root,
                                                              logger, allow_retry=False,
                                                              no_retry_reason=stop[1]))
                    worker = None
                for kind, item in list(queue):
                    if kind == "new":
                        _write_selection_refusal_result(item, stop[0], stop[1], logger)
                    else:
                        item.deferred.warn("Retry", "retry scenario=%s attempt=2 NOT "
                                                    "flown: %s; attempt 1 is the terminal"
                                           % (item.spec.get("id"), stop[1]))
                        exit_code = max(exit_code,
                                        _pipeline_finalize(item, umbrella_root, logger))
                queue.clear()
                return max(exit_code, 1), ran_any
            if queue[0][0] == "new" and consume_stop_request(logger):
                # Unstarted lanes are dropped; a queued attempt-2 retry of a lane
                # that already flew stays, so that scenario still gets its terminal.
                dropped = sum(1 for k, _ in queue if k == "new")
                if session is not None and session.undecided:
                    exit_code = 1
                kept = deque((k, it) for k, it in queue if k != "new")
                queue.clear()
                queue.extend(kept)
                logger.warn("Select", hlib.format_stop_honoured_line(ran_count, dropped))
                continue
            kind, item = queue.popleft()
            if kind == "new":
                spec = item
                mission_schemas, mission_errors = resolve_mission_schemas(spec, logger)
                validation = hlib.validate_spec(spec, registry, bug_ids, mission_schemas,
                                                race_fixtures=list_race_fixtures())
                for w in validation.warnings:
                    logger.warn("Select", "spec warning id=%s: %s" % (spec.get("id"), w))
                all_errors = list(validation.errors) + mission_errors
                if all_errors:
                    logger.warn("Select", "spec invalid id=%s reasons=%s"
                                % (spec.get("id"), all_errors))
                    flown = (None, _DeferredAttempt(
                        None, None,
                        lambda lg, s=spec, e=all_errors: _write_invalid_spec_result(
                            s, e, runtime, lg)))
                    exit_code = 1
                    continue
                profile = spec.get("instanceProfile")
                instance_dir, refusal = _lane_instance(spec, umbrella_root, args)
                if refusal is None and instance_dir is not None and \
                        not ensure_instance_slot_lock(instance_dir, umbrella_root, runtime,
                                                      logger, expr):
                    refusal = hlib.SLOT_LOCKED_SUBKIND
                if refusal is not None:
                    note = _lane_refusal_note(refusal, profile, instance_dir, spec)
                    logger.warn("Admit", "lane %s refused INVALID(%s): %s"
                                % (spec.get("id"), refusal, note))
                    flown = (None, _DeferredAttempt(
                        None, None,
                        lambda lg, s=spec, k=refusal, n=note: _write_selection_refusal_result(
                            s, k, n, lg)))
                    exit_code = 1
                    continue
                if instance_dir is None:
                    logger.error("Admit", "cannot resolve instance dir for profile=%s" % profile)
                    exit_code = 1
                    continue
                ran_any = True
                ran_count += 1
                scen = _PipelineScenario(spec, instance_dir, _ScenarioRetryState(
                    spec, _resolve_run_id(spec.get("id"), 1, 1, logger).ordinal))
            else:
                scen = item
            scenario_id = scen.spec.get("id")
            attempt = scen.state.attempts_run + 1
            active = scen
            logger.info("Lane", hlib.format_lane_begin_message(scenario_id, attempt))
            shared = None
            if session is not None:
                if kind == "new":
                    shared = session.lane(scen.spec, queue[0][1] if queue
                                          and queue[0][0] == "new" else None)
                if shared is None and session.close("the next lane flies alone", logger):
                    prior_ksp_killed = True
            deferred = run_attempt(scen.spec, scen.instance_dir, umbrella_root, runtime,
                                   attempt, scen.state.prior_boot_crashed, logger,
                                   run_ordinal=scen.state.run_ordinal,
                                   defer_post_quit=True,
                                   wait_for_prior_ksp=prior_ksp_killed or session is not None,
                                   **({"shared": shared} if shared is not None else {}))
            prior_ksp_killed = deferred.ksp_killed
            scen.dll_sha_by_run[deferred.run_id] = _instance_dll_sha(scen.instance_dir)
            logger.info("Lane", hlib.format_lane_end_message(deferred.run_id, scenario_id,
                                                             attempt))
            flown = (scen, deferred)
            active = None
    except BaseException as exc:
        # An exception (or Ctrl-C): land what is in flight and close every open
        # scenario before the caller releases the lock, then re-raise.
        _pipeline_drain(worker, flown, queue, active, umbrella_root, logger,
                        "the selection stopped (%s)" % type(exc).__name__)
        raise
    finally:
        if session is not None:
            session.close("the selection ended", logger)
            if session.undecided:
                logger.warn("SharedBoot", "NO verdict: %s flew only in a shared boot and the "
                                          "flight alone was not finished"
                            % ", ".join(sorted(session.undecided)))
    return exit_code, ran_any


def _prebuild_tests_for_selection(runtime, logger) -> bool:
    """Build Parsek.Tests once for the selection and, on success, switch the runtime's
    verifier subprocesses to -NoBuild. Returns False (refuse the selection) on a
    failed, timed-out, or assembly-less build (hlib.classify_tests_prebuild)."""
    t0 = time.monotonic()
    logger.info("Build", "tests prebuild: dotnet build %s (once per selection; the "
                         "verifiers then run -NoBuild)" % TESTS_PROJECT_PATH)
    res = runtime.build_tests(TESTS_BUILD_TIMEOUT_SECONDS)
    decision = hlib.classify_tests_prebuild(res.exit_code, res.timed_out,
                                            runtime.tests_assembly_present())
    wall = time.monotonic() - t0
    if not decision.ok:
        tail = ((res.stdout or "").strip().splitlines()[-15:]
                + (res.stderr or "").strip().splitlines()[-5:])
        for line in tail:
            logger.error("Build", "tests prebuild output: %s" % line)
        logger.error("Build", "tests prebuild REFUSED wall=%.1fs: %s -> every selected "
                              "scenario INVALID(%s); no KSP boot (the verifiers would "
                              "otherwise run stale rules)"
                     % (wall, decision.reason, hlib.TESTS_BUILD_INVALID_SUBKIND))
        return False
    runtime.tests_prebuilt = True
    logger.info("Build", "tests prebuild ok wall=%.1fs; verifiers run -NoBuild" % wall)
    return True


def _accept_prebuilt_tests(runtime, logger) -> bool:
    """``--tests-prebuilt`` (a slot child of the parallel runner, which built
    Parsek.Tests once for every child): skip the build, but refuse the selection
    like a failed build when the assembly is not there."""
    if not runtime.tests_assembly_present():
        logger.error("Build", "tests prebuild REFUSED: --tests-prebuilt given but %s is missing "
                              "-> every selected scenario INVALID(%s)"
                     % (TESTS_ASSEMBLY_PATH, hlib.TESTS_BUILD_INVALID_SUBKIND))
        return False
    runtime.tests_prebuilt = True
    logger.info("Build", "tests prebuild skipped (--tests-prebuilt: the caller built %s); "
                         "verifiers run -NoBuild" % TESTS_ASSEMBLY_PATH)
    return True


def _lane_refusal_note(subkind: str, profile, instance_dir: Optional[str],
                       spec: Optional[Dict] = None) -> str:
    if subkind == hlib.SLOT_PROFILE_MISMATCH_SUBKIND and _CTX.lease_requested:
        return ("lane profile %s is not the leased copy %s's profile %s"
                % (profile, _CTX.lease_slot, _CTX.lease_profile))
    if subkind == hlib.SLOT_PROFILE_MISMATCH_SUBKIND:
        return ("lane profile %s is not slot %s's profile %s"
                % (profile, _CTX.slot, _CTX.slot_profile))
    if subkind == hlib.LEASE_INVALID_SUBKIND:
        decision = _CTX.lease_decision
        return ("no live copy lease for this worktree (%s)"
                % (("%s: %s" % (decision.reason, decision.detail)) if decision is not None
                   else "lost mid-selection"))
    if subkind == hlib.LEASE_EXCLUSIVE_SUBKIND:
        return ("lane %s needs the whole machine (%s); fly it with no copy lease live"
                % ((spec or {}).get("id"), parallel.exclusive_reason(spec or {}) or "exclusive"))
    if subkind == hlib.SLOT_LOCKED_SUBKIND:
        return ("the slot lock of %s is held by another live process"
                % (slotrun.instance_slot_name(instance_dir) or instance_dir))
    if subkind == hlib.PARTNER_LOST_SUBKIND:
        return ("a paired lane flies only beside its partner: run its pair with "
                "tools/parallel_runner.py, which needs the whole machine and so no copy "
                "lease live (no --pair-dir here)")
    return subkind


def _write_selection_refusal_result(spec, subkind, note, logger) -> None:
    """One terminal INVALID(<subkind>) result for a scenario the selection refused
    before staging (no instance dir, no boot). Shared by the machine-lock refusal and
    the selection-start build refusal; the row shape is the one every downstream
    reader (results/, the index, coverage) already reads."""
    scenario_id = spec.get("id") or os.path.basename(spec.get("_path", "unknown")).replace(".toml", "")
    safe_id = "".join(c if (c.isalnum() or c in "._-") else "_" for c in scenario_id)
    started = utcnow_iso()
    result = {
        "schema": hlib.SCHEMA_VERSION,
        "runId": "%s_%s" % (datetime.now(timezone.utc).strftime("%Y-%m-%d_%H%M"), safe_id),
        "scenarioId": scenario_id,
        "tier": spec.get("tier"),
        "instanceProfile": spec.get("instanceProfile"),
        "startedUtc": started,
        "endedUtc": started,
        "wallSeconds": 0,
        "attempt": 1,
        "verdict": hlib.VERDICT_INVALID,
        "subkind": subkind,
        "note": note,
        "admission": {"admitted": False, "subkind": subkind, "diff": []},
        "driver": {"steps": [], "allExpectedMet": False},
        "verifiers": {},
        "expectedFail": {"bugId": (spec.get("expectedFail", {}) or {}).get("bugId", "") or "",
                         "matched": False},
        "kspExit": {"code": None, "killed": False},
        "collectLogs": {"ran": False, "path": None},
        "snapshot": dict(_EMPTY_SNAPSHOT),
        "artifacts": dict(_EMPTY_ARTIFACTS),
    }
    _add_race_snapshot_field(result, spec, None)
    _add_snapshot_saves_field(result, spec)
    write_result(result, logger)
    _generate_contact_sheet(result["runId"], logger)


def _write_instance_locked_result(spec, holder_note, runtime, logger) -> None:
    """One INVALID(instance-locked) result per SELECTED scenario when the machine
    lock is refused for the whole invocation.

    The lock moved from per-attempt to per-invocation, but the RESULTS contract
    deliberately did not: previously every scenario refused individually and each
    wrote its own INVALID record, so results/, the index and coverage all saw one
    row per selected scenario. Emitting the same shape keeps every downstream
    reader unchanged, and keeps the "a refusal is never a product verdict"
    property (INVALID, not PARSEK-FAIL).
    """
    _write_selection_refusal_result(spec, "instance-locked", holder_note, logger)


def _write_invalid_spec_result(spec, errors, runtime, logger) -> None:
    scenario_id = spec.get("id") or os.path.basename(spec.get("_path", "unknown")).replace(".toml", "")
    # This id belongs to a spec that FAILED validation -- possibly on the
    # filename-safety rule itself -- and the runId becomes a results/ path
    # component (the .json and now the contact sheet's .html). Sanitize the
    # runId only; scenarioId in the record keeps the raw value (review NIT 10).
    safe_id = "".join(c if (c.isalnum() or c in "._-") else "_" for c in scenario_id)
    started = utcnow_iso()
    result = {
        "schema": hlib.SCHEMA_VERSION,
        "runId": _make_run_id(safe_id, 1, logger=logger),
        "scenarioId": scenario_id,
        "tier": spec.get("tier"),
        "instanceProfile": spec.get("instanceProfile"),
        "startedUtc": started,
        "endedUtc": started,
        "wallSeconds": 0,
        "attempt": 1,
        "verdict": hlib.VERDICT_INVALID,
        "subkind": "spec-invalid",
        "note": "",
        "admission": {"admitted": False, "subkind": "spec-invalid", "diff": []},
        "driver": {"steps": [], "allExpectedMet": False},
        "verifiers": {"specValidation": {"status": "FAIL", "errors": errors}},
        "expectedFail": {"bugId": (spec.get("expectedFail", {}) or {}).get("bugId", "") or "",
                         "matched": False},
        "kspExit": {"code": None, "killed": False},
        "collectLogs": {"ran": False, "path": None},
        "snapshot": dict(_EMPTY_SNAPSHOT),
        "artifacts": dict(_EMPTY_ARTIFACTS),
    }
    _add_race_snapshot_field(result, spec, None)
    _add_snapshot_saves_field(result, spec)
    write_result(result, logger)
    _generate_contact_sheet(result["runId"], logger)


def _load_bug_ids() -> List[str]:
    """Best-effort scrape of resolvable todo-doc bug ids (design: expectedFail.bugId
    is a WARN, not a hard fail, so a missing doc never blocks a run)."""
    doc = os.path.join(WORKTREE_ROOT, "docs", "dev", "todo-and-known-bugs.md")
    if not os.path.isfile(doc):
        return []
    try:
        with open(doc, "r", encoding="utf-8", errors="replace") as fh:
            return hlib.parse_todo_bug_ids(fh.read())
    except OSError:
        return []


def main(argv: Optional[Sequence[str]] = None) -> int:
    return run(argv)


if __name__ == "__main__":
    sys.exit(main())
