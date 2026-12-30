"""Shared mission-shell runtime for the M-B1 flown missions (design M-B1).

This is the THIN I/O shell the two mission programs (``b1_pad_hop.py`` /
``b2_lko_ascent.py``) share. It owns everything that is NOT a pure decision:

  - the injectable telemetry/control SEAM (``MissionControl``): the real
    ``KrpcMissionControl`` wraps the kRPC client (imported LAZILY inside
    ``open()`` so this module -- and the mission shells -- import clean on the
    BASE interpreter with NO krpc installed, which is what lets the unittest
    discovery + the fake-telemetry tests run without the venv); a test injects a
    fake with the same surface,
  - the bounded connect-retry loop (driven by ``mlib.decide_connect_retry``),
  - the bounded per-frame fly loop (driven by a mission's ``mlib`` phase machine),
  - the mission-result JSON write (via ``mlib.serialize_mission_result``),
  - the ``[Mission][LEVEL][Phase]`` diagnostic logging (design "Diagnostic
    Logging"), and the CLI parsing.

EVERY decision is delegated to ``mlib`` (the pure, kRPC-free, unittest-covered
library): the phase machines, the assertion evaluators, the connect-retry
decision, and the result serialization all live there. This module only performs
the I/O the decisions dictate. It NEVER hangs: connect is bounded by a budget +
attempt cap, every phase is bounded by an ``mlib`` phase budget, and the whole
fly loop is bounded by a wall-clock deadline (the ``--budget`` the harness
passes); every terminal path writes the mission-result JSON and returns an exit
code (0 only on MISSION-OK), and any exception is caught (never a hang), with the
kRPC connection closed in a ``finally``.

Exception taxonomy (design edges 5 / 8 vs 9), classified by WHEN + WHERE it
originates:
  - PRE-connect / setup / an internal non-kRPC bug (a None dereference, a bad
    param) -> MISSION-ERROR (subkind tooling-mission).
  - POST-connect kRPC RPC / connection-drop exception (a mid-flight socket reset,
    a dropped stream, a vessel-invalid RPC error) -> MISSION-FLAKE (subkind
    autopilot-flake), retryable on a fresh boot -- a transient the mission-validity
    gate keeps out of the Parsek-defect bucket.
The pre/post split is a ``connected`` flag; the kRPC-vs-internal origin split is
the pure ``mlib.classify_post_connect_exception`` (mlib never imports krpc).

GPLv3 NOTICE: the mission shells (this file + ``b1_pad_hop.py`` /
``b2_lko_ascent.py``) import the kRPC client (GPLv3) and are therefore themselves
taken as GPLv3 (a derivative of the GPL client). The obligation is confined to
these kRPC-importing mission shells and never reaches Parsek, run.py, hlib,
provlib, or the kRPC-free ``mlib`` (design "The dependency decision").

ASCII only; stdlib only outside the lazily-imported kRPC client; LF line endings.
"""

from __future__ import annotations

import argparse
import json
import math
import os
import sys
import threading
import time
import traceback
from collections import deque
from dataclasses import dataclass, replace
from typing import Callable, Dict, List, Optional, Sequence, Tuple, Union

# The mission shells run as subprocesses (``python missions/<name>.py ...``) with
# their own directory (missions/) as sys.path[0]; the pure decision library lives
# in missions/lib. Put it on the path BEFORE importing mlib so the shell is
# self-sufficient whether launched as a script or imported by the tests (where
# missions/lib is already the discovery root).
_MISSIONS_DIR = os.path.dirname(os.path.abspath(__file__))
_MLIB_DIR = os.path.join(_MISSIONS_DIR, "lib")
if _MLIB_DIR not in sys.path:
    sys.path.insert(0, _MLIB_DIR)

import mlib  # noqa: E402  (deliberately after the sys.path bootstrap above)


# ---------------------------------------------------------------------------
# Bounded connect-retry defaults (design "Connection lifecycle" step 2: "up to
# 10 attempts over 30 s"). These are shell constants, not missionParams: the spec
# tunes the FLIGHT budgets, the connect budget is a fixed server-bind allowance.
# ---------------------------------------------------------------------------

CONNECT_BUDGET_SECONDS = 30.0
CONNECT_MAX_ATTEMPTS = 10
CONNECT_BACKOFF_SECONDS = 3.0

# Consecutive telemetry-read failures that mean the active vessel is GONE (KSP
# destroyed the craft and handed active-vessel to invalid debris) rather than a
# one-off transient. Below this the read re-raises (the existing transient path);
# at or above it read_snapshot emits a vessel_lost snapshot the phase machine
# terminates on (design "First live B1 flown-mission run": vessel-destroyed
# terminal).
READ_FAIL_STREAK_LIMIT = 3

# Mid-mission command-seam CommitTree bounded poll (route 1, section 3.2). The
# CommitTree verb executes on the Unity main thread in one frame, so the response
# appears fast; the bound only exists so a wedged addon can never hang the fly
# loop -- expiry yields TIMEOUT (the machine flakes it, driver-INVALID). WALL
# seconds (the game-time station-commit phase budget is the machine's separate
# backstop).
SEAM_COMMIT_POLL_SECONDS = 120.0
SEAM_COMMIT_POLL_INTERVAL = 0.5

# Per-frame telemetry poll cadence. The fly loop reads a snapshot, decides, and
# executes actions this often; the design's telemetry log line is rate-limited to
# ~1 Hz over this cadence.
POLL_INTERVAL_SECONDS = 0.5

# Bounded settle-tail sampled AFTER the phase machine reaches a real terminal
# (LANDED / ORBIT), before evaluating the assertions. The design requires "K
# consecutive in-tolerance snapshots" once warp has settled to 1x (guardrails:
# MechJeb warp-stutter debounce); the phase machine reaches ORBIT on the FIRST
# frame that crosses the transition threshold, so a few settled samples are needed
# for the K-consecutive periapsis / eccentricity debounce to have data. Sized one
# above the default debounce depth. Not sampled on a flake (we are aborting).
DEFAULT_SETTLE_FRAMES = mlib.DEFAULT_DEBOUNCE_K + 1

# A course-correction plan below this total dv (m/s) is removed instead of
# executed: it is smaller than the NodeExecutor's 1.0 m/s tolerance (which
# never engages on such a node -- sixth live B5 flight 2026-07-22) and the
# residual it would fix is within the flyby floor's margin anyway.
NEGLIGIBLE_CORRECTION_DV = 0.5

# Native-warp watchdog (Path A, docs/dev/research/native-warp-to-ut.md):
# WALL seconds of game-UT standstill tolerated while a WarpService warp is
# active before the watchdog acts. First action on a stall is the pause probe
# (a dialog pause does NOT freeze the kRPC server -- PauseServerWithGame
# defaults false -- so KRPC.Paused is readable AND clearable from the primary
# connection); a stall that persists WITHOUT a pause (or after clearing one)
# cancels the warp so the mission never rides a wedged continuation.
WARP_STALL_WALL_SECONDS = 10.0

# WarpService thread-join allowance on cancel (the server discards the
# dropped connection's continuation on its next FixedUpdate; the thread's
# blocked receive raises out well inside this).
WARP_CANCEL_JOIN_SECONDS = 5.0

# Live observability (design docs/dev/design-live-observability.md Phase 2).
# MACHINE-STATE line cadence (2a): the decision state verbatim, rate-limited
# alongside the ~1 Hz telemetry line.
MACHINE_STATE_INTERVAL_SECONDS = 5.0
# Event-window ring buffer depth (2c): at the 0.5 s poll cadence, 20 frames
# is a ~10 s flight-data-recorder window dumped once on transition / flake /
# vessel-lost / gate-flip.
RING_BUFFER_FRAMES = 20
# Minimum WALL gap between two GATE-FLIP window dumps (audit finding G4). Sized
# at exactly the ring's own span -- RING_BUFFER_FRAMES * POLL_INTERVAL_SECONDS
# = 10.0 s -- so consecutive admitted dumps carry CONTIGUOUS, non-overlapping
# history: no frame is emitted twice and no frame between two dumps is lost.
# A shorter gap re-emits frames the previous dump already carried (the measured
# 71% duplication on a healthy run); a longer one would drop frames that fell
# out of the ring. Only gate-flip dumps are limited; see
# mlib.should_dump_gate_flip_window for the measured amplification.
GATE_FLIP_WINDOW_DUMP_INTERVAL_SECONDS = RING_BUFFER_FRAMES * POLL_INTERVAL_SECONDS
# Live status file rewrite cadence (2d): results/<runId>_status.json,
# atomic tmp+os.replace, best-effort (never blocks the fly loop).
STATUS_WRITE_INTERVAL_SECONDS = 2.0

# CS-7's classic-path loft: each setter's KRPC.MechJeb AscentAutopilot property, and the
# relative tolerance a float read-back is held to (the server stores doubles; this only
# absorbs a float32 round trip).
_MJ_CLASSIC_PATH_ATTRS = {
    mlib.ACTION_MJ_SET_AUTO_PATH: "auto_path",
    mlib.ACTION_MJ_SET_TURN_START_ALTITUDE: "turn_start_altitude",
    mlib.ACTION_MJ_SET_TURN_START_VELOCITY: "turn_start_velocity",
    mlib.ACTION_MJ_SET_TURN_END_ALTITUDE: "turn_end_altitude",
    mlib.ACTION_MJ_SET_TURN_SHAPE_EXPONENT: "turn_shape_exponent",
    mlib.ACTION_MJ_SET_TURN_END_ANGLE: "turn_end_angle",
}
MJ_CLASSIC_READBACK_TOLERANCE = 1e-4


class WarpStallTracker:
    """PURE stall detector for the native-warp watchdog: tracks the last time
    game UT ADVANCED (wall-clock stamped) and reports a stall once it has
    stood still for ``stall_seconds`` of wall time while a warp is active.
    The caller resets it whenever no warp is active. Kept free of I/O so the
    watchdog decision is unit-testable headless."""

    def __init__(self, stall_seconds: float = WARP_STALL_WALL_SECONDS) -> None:
        self.stall_seconds = float(stall_seconds)
        self._last_ut: Optional[float] = None
        self._last_advance_wall: Optional[float] = None

    def reset(self) -> None:
        self._last_ut = None
        self._last_advance_wall = None

    def update(self, wall_now: float, ut: float) -> bool:
        """Feed one (wall clock, game UT) sample; True = UT has not advanced
        for at least ``stall_seconds`` of wall time. A non-finite UT counts
        as no-advance (fail closed toward detection: a stalled/unreadable
        clock is exactly the wedge class the watchdog exists for)."""
        finite = isinstance(ut, (int, float)) and not isinstance(ut, bool) \
            and math.isfinite(ut)
        if self._last_advance_wall is None:
            self._last_ut = float(ut) if finite else None
            self._last_advance_wall = wall_now
            return False
        if finite and (self._last_ut is None or float(ut) > self._last_ut + 1e-6):
            self._last_ut = float(ut)
            self._last_advance_wall = wall_now
            return False
        return (wall_now - self._last_advance_wall) >= self.stall_seconds


class WarpService:
    """Owns a DEDICATED second kRPC connection whose only job is to sit inside
    the blocking ``SpaceCenter.WarpTo`` RPC, on a daemon background thread --
    the primary telemetry connection never blocks (per-connection RPC
    serialization, pinned kRPC Core.cs; research doc section 1). The thread
    touches ONLY its own connection object; shared state (target, error text)
    sits behind a lock. The thread NEVER raises into the main loop: any
    exception (including the deliberate socket close from ``cancel``) is
    logged and the service goes idle.

    Cancel contract (research doc): close the warp socket -- the server
    discards the continuation on its next FixedUpdate -- then the PRIMARY
    connection zeroes both warp factors (the dropped stepper leaves the rate
    where it was)."""

    def __init__(self, host: str, rpc_port: int, stream_port: int,
                 connect_fn: Optional[Callable] = None,
                 client_name: str = "parsek-warp") -> None:
        self._addr = (str(host), int(rpc_port), int(stream_port))
        self._client_name = client_name
        self._connect_fn = connect_fn        # test seam; None = krpc.connect
        self._lock = threading.Lock()
        self._conn = None
        self._thread: Optional[threading.Thread] = None
        self._target_ut = float("nan")
        # Per-dispatch cancellation (delta-review B1): every warp_to_ut
        # mints a FRESH Event + a generation number the thread captures. A
        # zombie thread from a timed-out cancel join (old thread stuck in
        # krpc.connect past the 5 s bound) then sees ITS OWN still-set event
        # -- the next dispatch can no longer clear it out from under the
        # zombie -- and its state writes (conn store, target NaN) are
        # generation-guarded so it can never clobber the live warp's state.
        self._cancelled = threading.Event()
        self._generation = 0

    # -- state ---------------------------------------------------------------

    @property
    def active(self) -> bool:
        t = self._thread
        return t is not None and t.is_alive()

    @property
    def target_ut(self) -> float:
        """The commanded target UT while active, NaN when idle (the
        TelemetrySnapshot.warping_to source: fail closed to idle)."""
        with self._lock:
            return self._target_ut if self.active else float("nan")

    # -- commands ------------------------------------------------------------

    def warp_to_ut(self, ut: float, primary_sc) -> None:
        """Fire-and-forget native warp: spawn the daemon thread that connects
        its own client and blocks inside SpaceCenter.WarpTo. An active warp is
        cancelled first (kRPC WarpTo cannot retarget; research doc: WarpTo
        while engaged is a no-op server-side for the STOCK path and a second
        continuation for ours -- never let two run)."""
        if self.active:
            self.cancel(primary_sc)
        with self._lock:
            self._target_ut = float(ut)
            self._generation += 1
            generation = self._generation
            cancelled = threading.Event()
            self._cancelled = cancelled
        thread = threading.Thread(
            target=self._run, args=(float(ut), generation, cancelled),
            name="parsek-warp-to-ut", daemon=True)
        with self._lock:
            self._thread = thread
        thread.start()
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "Warp", "native warp_to dispatched target ut=%.3f" % float(ut)))

    def cancel(self, primary_sc) -> None:
        """Hard-cancel: drop the warp connection, join the thread (bounded),
        then zero BOTH warp factors from the primary connection (the dropped
        continuation leaves the rate where it was). Idempotent."""
        self._cancelled.set()
        with self._lock:
            conn = self._conn
            self._conn = None
            thread = self._thread
        if conn is not None:
            try:
                conn.close()
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Warp", "warp connection close failed: %s" % (exc,)))
        if thread is not None and thread.is_alive():
            thread.join(timeout=WARP_CANCEL_JOIN_SECONDS)
        with self._lock:
            self._thread = None
            self._target_ut = float("nan")
        if primary_sc is not None:
            # The dropped stepper leaves warp at its last rate: always pair
            # the socket drop with the factor reset (research doc, residual
            # risks). Best-effort: a dead primary is the transport-drop path.
            try:
                primary_sc.rails_warp_factor = 0
                primary_sc.physics_warp_factor = 0
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Warp", "post-cancel factor reset failed: %s" % (exc,)))
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "Warp", "native warp cancelled (factors zeroed)"))

    def close(self) -> None:
        """Teardown at mission end: drop the warp connection + thread. No
        factor reset (the whole client is going away)."""
        self._cancelled.set()
        with self._lock:
            conn = self._conn
            self._conn = None
            thread = self._thread
            self._thread = None
            self._target_ut = float("nan")
        if conn is not None:
            try:
                conn.close()
            except Exception:
                pass
        if thread is not None and thread.is_alive():
            thread.join(timeout=WARP_CANCEL_JOIN_SECONDS)

    # -- background thread ---------------------------------------------------

    def _run(self, ut: float, generation: int,
             cancelled: threading.Event) -> None:
        """Thread body: connect the dedicated client, sit inside WarpTo, go
        idle. EVERY exception is caught and logged -- the deliberate cancel
        (socket closed under the blocked receive) lands here too and is
        logged at Info, anything else at Warn. Nothing propagates.
        ``generation``/``cancelled`` are THIS dispatch's own (delta-review
        B1): a zombie from a timed-out cancel join checks its own event and
        writes shared state only while its generation is still current."""
        conn = None
        try:
            if self._connect_fn is not None:
                conn = self._connect_fn()
            else:
                import krpc  # LAZY: only the warp thread needs it
                host, rpc_port, stream_port = self._addr
                conn = krpc.connect(name=self._client_name, address=host,
                                    rpc_port=rpc_port, stream_port=stream_port)
            with self._lock:
                stale = cancelled.is_set() or self._generation != generation
                if not stale:
                    self._conn = conn
            if stale:
                try:
                    conn.close()
                except Exception:
                    pass
                return
            conn.space_center.warp_to(ut)
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Warp", "native warp_to completed at target ut=%.3f" % ut))
        except Exception as exc:
            level = "Info" if cancelled.is_set() else "Warn"
            _stdout_sink(mlib.format_mission_log_line(
                level, "Warp", "warp thread ended (%s: %s)"
                % (type(exc).__name__, str(exc)[:160])))
        finally:
            with self._lock:
                if self._generation == generation:
                    if self._conn is conn:
                        self._conn = None
                    self._target_ut = float("nan")


# ---------------------------------------------------------------------------
# Injectable telemetry/control seam (design Mental Model "kRPC calls behind an
# injectable interface"). The pure mlib decisions drive this; the real impl wraps
# kRPC, a test injects a fake with the same surface.
# ---------------------------------------------------------------------------


class MissionControl:
    """The telemetry/control seam a mission drives. All kRPC access sits behind
    this interface so the pure ``mlib`` decisions never touch the client and the
    fake-telemetry tests inject a scripted stand-in.

    Contract:
      - ``open(host, rpc_port, stream_port)`` establishes the connection or raises
        (the connect-retry loop catches the raise and decides RETRY/TIMEOUT).
      - ``client_version`` / ``server_version`` are readable after a successful
        ``open`` (the on-connect ABI check reads them).
      - ``read_snapshot()`` returns a frozen ``mlib.TelemetrySnapshot`` of the
        live flight quantities.
      - ``perform(action)`` executes one ``mlib.Action`` (throttle/stage/chute for
        B1, MechJeb calls for B2).
      - ``close()`` tears the connection down (called in a ``finally``; must
        swallow its own teardown errors or raise them for the caller to swallow).
    """

    client_version: str = ""
    server_version: str = ""

    def open(self, host: str, rpc_port: int, stream_port: int) -> None:
        raise NotImplementedError

    def read_snapshot(self) -> "mlib.TelemetrySnapshot":
        raise NotImplementedError

    def perform(self, action: "mlib.Action") -> None:
        raise NotImplementedError

    def close(self) -> None:
        raise NotImplementedError

    def configure_seam(self, commands_path: str, responses_path: str,
                       commit_id: str) -> None:
        """Wire the mid-mission command-seam bridge (route 1, section 3.2). The
        default is a no-op; only ``KrpcMissionControl`` (and a bdock fake)
        implement it. run_mission calls it AFTER make_control when the mission
        was spawned with seam args, so a non-B-DOCK control cleanly ignores it."""
        return None

    def read_game_paused(self) -> Optional[bool]:
        """The game's paused state for the paused-clock watchdog, or None when
        unread. The default None is NO evidence, so a control that does not
        implement it (every fake) can never trip the watchdog."""
        return None

    def paused_clock_exempt(self) -> bool:
        """True while the control itself owns the game's pause handling, so the
        paused-clock watchdog must re-arm instead of judging (the kRPC control:
        a native warp is running and ``_warp_watchdog`` clears pauses)."""
        return False


class KrpcMissionControl(MissionControl):
    """Real telemetry/control seam: wraps the kRPC client. ``import krpc`` is
    LAZY (inside ``open``), so importing this module on the base interpreter (no
    krpc) succeeds -- only an actual flight, in the mission venv, imports the
    client.

    NOTE (PENDING-OPERATOR): the exact kRPC API surface below cannot be verified
    offline in this environment (no venv, no server). It is a best-effort mapping
    of the design's phase actions + telemetry fields to the 0.5.x client API; the
    live B1/B2 runbook (design Test Plan "PENDING-OPERATOR") is where it is
    confirmed. The fake-telemetry tests exercise the SHELL's control flow, not
    this class. Reads are defensive: a missing MechJeb surface leaves the B2
    carried-evidence flags at their benign defaults.
    """

    def __init__(self, use_mechjeb: bool = False, client_name: str = "parsek-mission",
                 read_docking: bool = False, read_crew: bool = False,
                 read_chute: bool = False,
                 read_node_executor: bool = False,
                 tolerate_unreadable_nodes: bool = False,
                 read_periapsis: bool = False,
                 read_landing: bool = False,
                 read_camera: bool = False,
                 read_science: bool = False,
                 read_vessel_name: bool = False,
                 read_klaw: bool = False,
                 read_aircraft: bool = False,
                 read_air_target: bool = False,
                 read_depth: bool = False,
                 read_target_orbit: bool = False) -> None:
        self._use_mechjeb = use_mechjeb
        self._client_name = client_name
        # OPT-IN B-DOCK docking/rendezvous/transfer telemetry (design section 5.2).
        # OFF for B1/B2/B4/B5/B7 so their read_snapshot stays byte-identical (they
        # never touch the MechJeb target controller / docking-port surface). The
        # bdock shell constructs this True.
        self._read_docking = bool(read_docking)
        # OPT-IN crew-count telemetry (the two fixture forges: FORGE-LKO and the
        # pad forge_station, whose minCrew gates certify a stamped fixture is
        # CREWED). OFF everywhere else so their read_snapshot stays
        # byte-identical (crew_count keeps its -1 unread sentinel, which fails
        # every crew gate closed). ONE extra RPC per poll.
        self._read_crew = bool(read_crew)
        # OPT-IN parachute-state telemetry (EVA-4). OFF everywhere else so every other
        # mission's read_snapshot stays byte-identical (craft_chute_state keeps its ""
        # unread sentinel, which fails every chute gate closed). ONE extra RPC per poll,
        # taken only by the mission whose whole terminal depends on OBSERVING the canopy
        # rather than trusting that it commanded one (EVA-4 flight-1 lesson).
        self._read_chute = bool(read_chute)
        # OPT-IN MechJeb NodeExecutor.Enabled telemetry (B11/B12 ORBIT lane). OFF
        # everywhere else so every other mission's read_snapshot stays
        # byte-identical (node_executor_enabled keeps its -1 UNREAD sentinel,
        # which grants no executor verdict at all). ONE extra RPC per poll, taken
        # only by the missions whose CAPTURE phase must OBSERVE that the executor
        # engaged rather than trust that it commanded one (B11 flight-1 lesson,
        # the same commanded-vs-observed gap as the B-DOCK docking AP).
        self._read_node_executor = bool(read_node_executor)
        # OPT-IN, and default False is load-bearing: see _read_nodes. Turning
        # this on CHANGES WHAT A FRAME MEANS to the machine reading it, so it is
        # per-mission rather than global.
        self._tolerate_unreadable_nodes = bool(tolerate_unreadable_nodes)
        # OPT-IN periapsis-clock telemetry (B11/B12 ORBIT lane). OFF everywhere
        # else so every other mission's read_snapshot stays byte-identical
        # (time_to_periapsis keeps its NaN UNREAD sentinel, which disables the
        # capture-mode flyby warp outright). ONE extra RPC per poll, taken only
        # by the missions whose TARGET-FLYBY must NOT warp past periapsis --
        # the B12 flight-3 lesson: an altitude-trend rails stair cannot bound a
        # capture point, only the orbit's own clock can.
        self._read_periapsis = bool(read_periapsis)
        # OPT-IN target-orbit telemetry (station_pair_dock's one-lap return): the target
        # vessel's semi-major axis and its along-track lead. OFF everywhere else so every
        # other mission's read_snapshot stays byte-identical (NaN sentinels). About eight
        # RPCs per poll while a target vessel is set.
        self._read_target_orbit_on = bool(read_target_orbit)
        # The targeted port's position, velocity and axis: off until a mission sets the
        # port target with value 1.0 (station_pair_dock's return). About six RPCs per poll.
        self._read_target_port_on = False
        self._targeted_port = None          # the port last set as the target
        self._warned_target_port_read = False
        # OPT-IN landing telemetry (B13/B14 LANDING lane): MechJeb
        # LandingAutopilot.Enabled (the OBSERVED channel the descent supervisor
        # gates on), its Status string (diagnosability) and the surface
        # HORIZONTAL speed (the conjunct that separates a settled lander from
        # one still sliding). OFF everywhere else so every other mission's
        # read_snapshot stays byte-identical: landing_ap_enabled keeps its -1
        # UNREAD sentinel (which grants no autopilot verdict at all) and
        # horizontal_speed keeps its NaN sentinel (which fails the settled gate
        # closed). THREE extra RPCs per poll, taken only by the missions whose
        # DESCENT must OBSERVE that MechJeb took control rather than trust that
        # it was asked to -- the same commanded-vs-observed gap that produced
        # the B11 flight-1 NodeExecutor defect, the B1 chute latch and the
        # EVA-4 ladder release.
        self._read_landing = bool(read_landing)
        # OPT-IN aircraft telemetry (AIR-1): heading / roll / pitch off the local
        # horizon (the vessel's surface frame) and latitude / longitude / surface
        # speed off the body frame. OFF everywhere else so every other mission's
        # read_snapshot stays byte-identical (the five fields keep their NaN UNREAD
        # sentinels; the AIR machine refuses to stage on a dark channel). SEVEN extra
        # RPCs per poll: a surface-frame Flight handle plus heading / roll / pitch on
        # it, and latitude / longitude / speed on the body-frame handle already read.
        self._read_aircraft = bool(read_aircraft)
        self._warned_aircraft_read = False
        # OPT-IN air-target telemetry (AIR-3): the WATCHED SIBLING's position relative
        # to the active vessel in its surface frame and both vessels' part counts
        # (_read_air_target). It reuses the handle the sibling sweep matched on the
        # same poll, so it adds three RPCs (Vessel.Position, two Parts.All) and no
        # second enumeration. OFF everywhere else so every other mission's
        # read_snapshot stays byte-identical (NaN triple / -1 sentinels).
        self._read_air_target = bool(read_air_target)
        self._warned_air_target_read = False
        # OPT-IN depth telemetry (the submarine kit's psub_dive): the altitude above
        # SEA LEVEL (kRPC Flight.MeanAltitude; ``altitude`` is SurfaceAltitude, which
        # under water is the height above the sea FLOOR), the terrain elevation under
        # the vessel (Flight.Elevation, negative over the sea: the sea floor), the
        # current stage number (Control.CurrentStage) and the active vessel's part
        # count (len(Parts.All), the drop-confirmation signal). OFF everywhere else so
        # every other mission's read_snapshot stays byte-identical (NaN / -1 / 0
        # UNREAD sentinels, and every psub gate fails closed on them). FOUR extra RPCs
        # per poll.
        self._read_depth = bool(read_depth)
        self._warned_depth_read = False
        # OPT-IN camera-mode telemetry (V1 map-dwell lane). OFF everywhere else
        # so every other mission's read_snapshot stays byte-identical
        # (camera_mode keeps its "" UNREAD sentinel, which fails the V1
        # staged-map-camera gate closed). Two extra RPCs per poll (the Camera
        # handle get + the Mode get), taken only by the mission whose dwell
        # must OBSERVE that the map camera actually engaged rather than trust
        # that camera.mode was assigned -- the same commanded-vs-observed
        # discipline as every other opt-in channel here.
        self._read_camera = bool(read_camera)
        # OPT-IN career science / recovery telemetry (the science_bench_recover
        # lane). OFF everywhere else so every other mission's read_snapshot stays
        # byte-identical: the three count channels and vessel_recoverable keep
        # their -1 UNREAD sentinels and the two career pools keep their NaN, all
        # of which fail every gate on that lane closed.
        #
        # THE COST, stated because it is the highest of any opt-in channel here.
        # The pools are 2 RPCs; Vessel.Recoverable is 1; the experiment sweep is
        # 1 (Parts.Experiments) plus 2 per experiment (HasData and Available;
        # Inoperable is read only by the RUN verb, not by the per-poll sweep). On
        # a two-experiment craft that is 8 RPCs per poll. It is taken only by the
        # mission whose entire subject is what those channels say, and it is the
        # same trade the landing lane's three reads make.
        self._read_science = bool(read_science)
        # OPT-IN read of kRPC Vessel.Name, ON only for kx_rewind_watch, so every
        # other mission's read_snapshot stays byte-identical (vessel_name keeps its
        # "" UNREAD sentinel, which matches no declared name and therefore fails
        # every identity gate CLOSED). It is what lets a machine tell the craft it
        # just launched from the one the launch's scene reload replaced - see the
        # field's note in mlib.TelemetrySnapshot.
        self._read_vessel_name = bool(read_vessel_name)
        self._warned_vessel_name_read = False
        # OPT-IN Klaw approach telemetry (ast_klaw_grab only): the captured target's
        # position in the active vessel's frame and its relative velocity in the
        # body's non-rotating frame rotated into the vessel's axes (_read_klaw_target).
        # OFF everywhere else so every other mission's read_snapshot stays
        # byte-identical (both triples keep their NaN UNREAD sentinel, which zeroes
        # every translation the machine would command). Five RPCs per poll.
        self._read_klaw = bool(read_klaw)
        self._warned_klaw_read = False
        # Dark-channel Warn latches for the two families (same discipline as the
        # executor / periapsis / landing / camera latches): both degrade to
        # sentinels that stand real machinery down, so each must NAME itself once
        # rather than produce a mute give-up a phase budget later.
        self._warned_science_read = False
        # One latch PER POOL: the two pools are read independently (a stock
        # SCIENCE game has a science pool and no funds pool), so each dark pool
        # names itself once and a dark funds pool cannot mute a later science one.
        self._warned_career_funds_read = False
        self._warned_career_science_read = False
        # Experiments the TRANSMIT_SCIENCE verb has actually sent over the WHOLE
        # RUN. A capped transmit (Action.value = science_bench_recover's
        # transmitMaxExperiments) sends at most cap minus this many, so a bounded
        # re-emit can retry a send that raised but never send past the cap.
        self._transmit_sent_total = 0
        # PERFORM-SEAM outcome of the last recover attempt, riding
        # TelemetrySnapshot.recover_request_result (the seam_command_result
        # precedent). "" until one terminates. It is STICKY on purpose: the
        # machine reads it as a level, and the recovery that succeeds usually
        # makes the very next snapshot a vessel_lost one, so a value that lived
        # for exactly one frame could be missed at the only moment it matters.
        #
        # WHY IT EXISTS AT ALL. _perform_recover_vessel can DECLINE (read-before-
        # ask: Recoverable false or unreadable) or fail. A decline that stayed
        # inside the runner left the machine believing a recovery had been issued
        # when none was - and that belief is what decides whether a break-up
        # afterwards is a loss or a candidate recovery.
        self._recover_request_result: str = mlib.RECOVER_REQUEST_UNREAD
        # The camera channel's own dark-channel Warn latch (same rationale as
        # the executor/periapsis/landing latches below).
        self._warned_camera_read = False
        # Flameout-corrected available thrust (_read_available_thrust): the
        # per-engine status-module cache, the probe's dark-channel Warn latch,
        # and the last logged set of excluded engines (one Info line per
        # change, not per frame).
        self._engine_status_modules: dict = {}
        self._warned_flameout_probe = False
        self._flameout_correction_key: tuple = ()
        # DARK-CHANNEL WARN LATCHES (reviewer finding, 2026-07-25). Both opt-in
        # reads degrade to their UNREAD sentinel on a bare `except Exception`,
        # and both sentinels DISABLE machinery downstream (-1 grants no executor
        # verdict; NaN disables the capture warp AND the capture arming gate).
        # Silently. Combined with the capture-never-armed liveness gap, a
        # drifted kRPC surface used to produce a SILENT wall kill with nothing
        # in the log naming the channel. One Warn on the FIRST fault per
        # channel: enough to name it, rate-limited by construction so a
        # permanently dark channel cannot spam a multi-thousand-poll flight.
        self._warned_node_executor_read = False
        self._warned_nodes_read = False
        self._warned_periapsis_read = False
        # Same latch for the landing channel: its -1 / NaN sentinels stand the
        # descent supervisor and the settled gate DOWN silently, so a drifted
        # kRPC surface must name itself once instead of producing a mute
        # no-progress give-up 900 game seconds later.
        self._warned_landing_read = False
        # THE SETTLED GATE'S OWN CHANNEL, latched SEPARATELY (reviewer finding,
        # 2026-07-26). ``_warned_landing_read`` covers only the MechJeb module
        # handle inside ``_read_landing_autopilot``; the surface HORIZONTAL speed
        # is a DIFFERENT kRPC surface (``flight_srf.horizontal_speed``) read in
        # ``read_snapshot``, and it degraded to NaN on a bare except with no warn
        # at all. ``mlib.landed_stable`` requires ``_is_finite(horizontal_speed)``,
        # so a NaN fails the settled gate FOREVER: a perfectly settled lander
        # sits through the whole ``landedTimeoutSeconds`` dwell and flakes
        # ``landed-never-stable`` with NOTHING in the log naming the channel that
        # decided it. One Warn on the first fault, latched.
        self._warned_horizontal_speed_read = False
        self._warned_surface_pitch_read = False
        self._conn = None
        self._mechjeb = None
        self._ascent = None
        # --- B-DOCK handle caching (P9 / Q4). Never name/pid; captured kRPC
        # object handles resolved while the object was reachable.
        self._station_vessel = None          # captured at STATION-COMMIT
        self._station_port = None            # its top docking port
        self._station_tanks: Dict[str, object] = {}   # resource -> station-side tank part
        self._active_transfer = None         # the in-flight ResourceTransfer handle
        # Part lists of the two ships read at DOCK entry, before they merge
        # (BDOCK-FIXTURE-TRANSFER-INVERTED): the transfer sides are told apart by
        # these, not by which half controls the merged vessel.
        self._dock_station_parts: List[object] = []
        self._dock_transport_parts: List[object] = []
        # --- B-DOCK-2 handles (bdock_second_dock's background tail).
        self._home_vessel = None             # the docked combination
        self._bg_subject = None              # the stock-clicked background subject
        # --- Mid-mission command-seam bridge (route 1, section 3.2). Set via
        # configure_seam(); the reserved command-id + the channel file paths the
        # ACTION_PARSEK_COMMIT_TREE case writes/polls. None = no seam configured
        # (any non-B-DOCK mission never emits the action).
        self._seam_commands_path: Optional[str] = None
        self._seam_responses_path: Optional[str] = None
        self._seam_commit_id: Optional[str] = None
        self._seam_commit_result: str = ""   # rides TelemetrySnapshot.seam_commit_result
        # --- GENERALIZED seam-command bridge (ACTION_PARSEK_SEAM_COMMAND). Shares
        # the SAME reserved id + channel paths configure_seam already wires; only
        # the per-command sub-id, the verb and the args differ. Three fail-closed
        # UNREAD sentinels riding TelemetrySnapshot.seam_command_*.
        self._seam_command_result: str = ""
        self._seam_command_tag: str = ""
        self._seam_command_payload: Tuple[Tuple[str, str], ...] = ()
        # Latches True the first time the AscentAutopilot reads as enabled, so
        # "complete" is never inferred BEFORE the autopilot has ever been engaged
        # (NIT 8: pre-engage, enabled==False must NOT read as ascent-complete=True).
        self._mj_ever_enabled = False
        # The first refused MechJeb ascent setting (a raise or a read-back that
        # disagrees), or "" while none was refused. ACTION_MJ_ENGAGE_ASCENT reads
        # it and withholds the engage. Only the career and classic-path setters write it.
        self._mj_config_refusal = ""
        # True once the mission itself chose MechJeb's "skip circularization".
        self._mj_skip_circularization_set = False
        # True once the mission itself chose MechJeb's autostage limit.
        self._mj_autostage_limit_set = False
        # The classic-path values the loft overwrote (property -> value read before the
        # write), written back at ACTION_MJ_RESTORE_CLASSIC_PATH or at close(): MechJeb
        # keeps its ascent settings per craft type and globally, so the loft must not
        # outlive the Kerbin ascent (the Mun ascent, the next lane).
        self._mj_classic_restore: Dict[str, object] = {}
        # Consecutive telemetry-read failures. A one-off error still re-raises (the
        # existing transient path); only a SUSTAINED streak (>= _READ_FAIL_LIMIT)
        # means the active vessel is gone -- KSP destroyed the craft and handed
        # active-vessel to invalid debris -- so we emit a vessel_lost snapshot the
        # phase machine terminates on rather than let the mission burn its budget.
        self._read_fail_streak = 0
        # The kerbal ACTION_SET_ROSTER_WATCH armed, or "" (unarmed). Unarmed means
        # _read_crew_roster_status returns "" without issuing an RPC, so every
        # mission that does not arm it keeps a byte-identical snapshot.
        self._roster_watch_name: str = ""
        # The vessel name ACTION_SET_SIBLING_WATCH armed, or "" (unarmed). Unarmed
        # means _read_sibling_situation returns the UNREAD pair without issuing an
        # RPC, so every mission that does not watch a sibling is untouched.
        self._sibling_watch_name: str = ""
        # The handle the last sibling sweep matched (None when it matched nothing or
        # did not run). Read only by _read_air_target on the SAME poll, never across
        # polls: the watched vessel is created mid-flight by a split.
        self._sibling_match = None
        self.client_version = ""
        self.server_version = ""
        # Native-warp service (Path A): built lazily on the first warp_to_ut
        # action, with the address captured at open(). The stall tracker is
        # the pure watchdog core; wall clock injectable for tests.
        self._warp: Optional[WarpService] = None
        self._warp_stall = WarpStallTracker()
        self._addr: Optional[Tuple[str, int, int]] = None
        # Mission warp policy: per-body (atmosphere_depth, surface_gravity)
        # read once from the game, and the channels already reported unreadable.
        self._body_constants: Dict[str, Tuple[float, float]] = {}
        self._warp_input_failed: set = set()

    def open(self, host: str, rpc_port: int, stream_port: int) -> None:
        import krpc  # LAZY: the base interpreter must import this shell with no krpc.

        self._addr = (str(host), int(rpc_port), int(stream_port))
        self._conn = krpc.connect(
            name=self._client_name, address=host,
            rpc_port=int(rpc_port), stream_port=int(stream_port))
        status = self._conn.krpc.get_status()
        self.server_version = str(getattr(status, "version", ""))
        self.client_version = str(getattr(krpc, "__version__", ""))
        if self._use_mechjeb:
            # KRPC.MechJeb service; the AscentAutopilot is the B2 driver.
            self._mechjeb = self._conn.mech_jeb
            self._ascent = self._mechjeb.ascent_autopilot

    def read_snapshot(self) -> "mlib.TelemetrySnapshot":
        # Wrapped so a SUSTAINED read-failure streak (the active vessel destroyed +
        # handed to invalid debris) becomes a vessel_lost snapshot the phase machine
        # terminates on, while a one-off transient still re-raises (the existing
        # error path). The streak resets on any successful read.
        try:
            sc = self._conn.space_center
            v = sc.active_vessel
            orbit = v.orbit
            # Handle caching (review N-B1): every attribute access on a kRPC
            # proxy is one RPC round trip -- fetch each intermediate object
            # (body, resources, control) exactly once per poll.
            body = orbit.body
            resources = v.resources
            control_handle = v.control
            flight_srf = v.flight(body.reference_frame)
            mj_enabled = False
            mj_complete = False
            if self._ascent is not None:
                try:
                    mj_enabled = bool(self._ascent.enabled)
                    if mj_enabled:
                        self._mj_ever_enabled = True
                    # The AscentAutopilot disables itself once the ascent is complete;
                    # "complete" = engaged EARLIER (latched) AND now disabled. Before it
                    # has ever been engaged, disabled is PRELAUNCH, NOT complete (NIT 8).
                    mj_complete = self._mj_ever_enabled and not mj_enabled
                except Exception as exc:
                    # Log-what-you-gate-on (review N-B2): the ascent-complete
                    # gate reads these; a silent False on a read error would
                    # be indistinguishable from a real not-complete.
                    _stdout_sink(mlib.format_mission_log_line(
                        "Warn", "Telemetry",
                        "MechJeb ascent enabled/complete read failed (%s: %s); "
                        "reporting enabled=False complete=False this frame"
                        % (type(exc).__name__, str(exc)[:120])))
                    mj_enabled = False
                    mj_complete = False
            warp_mode, warp_rate = _read_warp_state(sc)
            # AutoPilot pointing error (degrees). kRPC raises when the AP is not
            # engaged; NaN then, which the B4 attitude AND-gate treats as
            # not-aligned (a wedged AP ends as the bounded deorbit-budget flake,
            # never a throttle-up on an unknown attitude).
            try:
                ap_error = float(v.auto_pilot.error)
            except Exception:
                ap_error = float("nan")
            # Maneuver-node list, via a helper so the guard is testable (the
            # _read_angular_velocity / _read_docking_ap_status precedent).
            nodes = self._read_nodes(control_handle)
            # Patched-conic arrival evidence (finding 16): the NEXT orbit's
            # body + periapsis, read only while an SOI change is predicted.
            # Own try/except: a conic repatch mid-read must degrade to the
            # fail-closed NaN/"", never count toward the vessel-lost streak.
            next_body = ""
            next_pe = float("nan")
            try:
                tts = float(orbit.time_to_soi_change)
                if math.isfinite(tts):
                    next_orbit = orbit.next_orbit
                    if next_orbit is not None:
                        next_body = str(next_orbit.body.name)
                        next_pe = float(next_orbit.periapsis_altitude)
            except Exception:
                next_body = ""
                next_pe = float("nan")
            # --- B-DOCK docking / rendezvous / transfer telemetry (opt-in, section
            # 5.2). All default fail-closed; only read when self._read_docking, so
            # the B1/B2/B4/B5/B7 snapshot is byte-identical. Each read is in its
            # own try/except: a docking-surface read must degrade to the fail-
            # closed sentinel, NEVER count toward the vessel-lost read-fail streak.
            target_distance = float("nan")
            target_rel_speed = float("nan")
            target_ca_ut = float("nan")
            target_ca_distance = float("nan")
            target_sma = float("nan")
            target_lead = float("nan")
            target_port = (mlib.NAN3, mlib.NAN3, mlib.NAN3)
            node_next_pe = float("nan")
            docking_state = ""
            target_set = False
            mj_rv_enabled = False
            mj_dock_enabled = False
            vessel_count = 0
            part_count = 0
            transfer_complete = False
            transfer_amount = float("nan")
            monopropellant = float("nan")
            angular_velocity = float("nan")
            target_angular_velocity = float("nan")
            sas_enabled = False
            rcs_enabled = False
            docking_ap_status = ""
            if self._read_docking:
                target_distance, target_rel_speed, target_set = \
                    self._read_target_controller()
                target_ca_ut, target_ca_distance = self._read_target_closest_approach(sc, v)
                if self._read_target_orbit_on:
                    target_sma, target_lead = self._read_target_orbit(sc, v)
                if self._read_target_port_on:
                    target_port = self._read_target_port(sc, v)
                node_next_pe = self._read_node_next_pe(nodes)
                mj_rv_enabled, mj_dock_enabled = self._read_docking_ap_enabled()
                docking_state = self._read_docking_state(v)
                try:
                    vessel_count = len(sc.vessels)
                except Exception:
                    vessel_count = 0
                # The active vessel's OWN part count: the split signal another
                # vessel's removal cannot mask (mlib.split_bump_observed). One
                # parts-list call per frame, cheap beside the reads around it;
                # own try/except so a fault degrades to the 0 unread sentinel.
                try:
                    part_count = len(v.parts.all)
                except Exception:
                    part_count = 0
                transfer_complete, transfer_amount = self._read_active_transfer()
                try:
                    monopropellant = float(resources.amount("MonoPropellant"))
                except Exception:
                    monopropellant = float("nan")
                # Prox-ops observability (flight-10): the tumble signal + control
                # + AP-status reads, each fail-closed in its own try/except so a
                # fault degrades to the sentinel and never trips the vessel-lost
                # read-fail streak.
                angular_velocity = self._read_angular_velocity(v)
                if target_set:
                    target_angular_velocity = self._read_target_angular_velocity(sc)
                try:
                    sas_enabled = bool(control_handle.sas)
                except Exception:
                    sas_enabled = False
                try:
                    rcs_enabled = bool(control_handle.rcs)
                except Exception:
                    rcs_enabled = False
                docking_ap_status = self._read_docking_ap_status()
            # Crew count (opt-in, FORGE-LKO). Own try/except with the -1 unread
            # sentinel: a crew read fault must degrade to fail-closed, NEVER
            # count toward the vessel-lost read-fail streak.
            crew_count = -1
            if self._read_crew:
                try:
                    crew_count = int(v.crew_count)
                except Exception:
                    crew_count = -1
            # Parachute state (opt-in, EVA-4). Own try/except with the "" unread
            # sentinel: a chute read fault must degrade to fail-closed (the EVA window
            # cannot open on a blind frame), NEVER count toward the vessel-lost
            # read-fail streak.
            craft_chute_state = ""
            if self._read_chute:
                craft_chute_state = self._read_craft_chute_state(v)
            # Watched kerbal's roster status (armed by ACTION_SET_ROSTER_WATCH; CL-1).
            # Own try/except inside the helper with the "" UNREAD sentinel, same
            # fail-closed discipline as the chute read, and it never counts toward the
            # vessel-lost read-fail streak.
            crew_roster_status = self._read_crew_roster_status(sc)
            # Watched SIBLING vessel's situation (armed by ACTION_SET_SIBLING_WATCH;
            # GS-1). Own try/except inside the helper with the UNREAD sentinel pair,
            # same fail-closed discipline as the chute and roster reads, and it never
            # counts toward the vessel-lost read-fail streak.
            sibling_situation, sibling_present = self._read_sibling_situation(sc)
            # AIR TARGET channel (opt-in, AIR-3). Own try/except inside the helper with
            # the NaN / -1 sentinels; never counts toward the vessel-lost read-fail
            # streak.
            air_target_rel = mlib.NAN3
            air_target_parts = -1
            own_parts = -1
            if self._read_air_target:
                air_target_rel, air_target_parts, own_parts = self._read_air_target_channel(v)
            # DEPTH channel (opt-in, psub_dive). One try/except per surface; the
            # UNREAD sentinel on a fault, one Warn per run naming the surface.
            mean_altitude = float("nan")
            sea_floor = float("nan")
            current_stage = -1
            if self._read_depth:
                try:
                    mean_altitude = float(flight_srf.mean_altitude)
                    sea_floor = float(flight_srf.elevation)
                except Exception as exc:
                    self._warn_depth_read("Flight(body frame) mean_altitude/elevation", exc)
                try:
                    current_stage = int(control_handle.current_stage)
                except Exception as exc:
                    current_stage = -1
                    self._warn_depth_read("Control.current_stage", exc)
                if part_count <= 0:
                    try:
                        part_count = len(v.parts.all)
                    except Exception as exc:
                        part_count = 0
                        self._warn_depth_read("Parts.All", exc)
            # MechJeb NodeExecutor.Enabled (opt-in, B11/B12). Own try/except with
            # the -1 UNREAD sentinel: an executor read fault must degrade to
            # fail-closed (no executor verdict is granted on a blind frame),
            # NEVER count toward the vessel-lost read-fail streak.
            node_executor_enabled = -1
            if self._read_node_executor:
                node_executor_enabled = self._read_node_executor_enabled()
            # Periapsis clock (opt-in, B11/B12). Own try/except with the NaN
            # UNREAD sentinel: a fault must degrade to fail-closed (no warp),
            # NEVER count toward the vessel-lost read-fail streak. Surface
            # verified against the installed krpc 0.5.4 client
            # (Orbit_get_TimeToPeriapsis, seconds).
            # NOT silent: the NaN sentinel disables the capture warp AND the
            # capture arming gate, so a channel that faults must SAY SO once.
            time_to_periapsis = float("nan")
            if self._read_periapsis:
                try:
                    time_to_periapsis = float(orbit.time_to_periapsis)
                except Exception as exc:
                    time_to_periapsis = float("nan")
                    if not self._warned_periapsis_read:
                        self._warned_periapsis_read = True
                        _stdout_sink(mlib.format_mission_log_line(
                            "Warn", "Telemetry",
                            "periapsis clock UNREADABLE (%s: %s); "
                            "time_to_periapsis degrades to the NaN UNREAD "
                            "sentinel, which DISABLES the capture-mode flyby "
                            "warp and the capture arming gate. Logged once "
                            "per run."
                            % (type(exc).__name__, str(exc)[:160])))
            # Camera mode (opt-in, V1 map-dwell). Own try/except with the ""
            # UNREAD sentinel: a camera read fault must degrade to fail-closed
            # (the staged-map gate can never be met on a blind frame), NEVER
            # count toward the vessel-lost read-fail streak. NOT silent (the
            # dark-channel Warn-latch discipline of every opt-in channel in
            # this function): the "" sentinel stands the whole dwell down, so
            # a drifted kRPC camera surface must name itself once instead of
            # producing a mute camera_mode-never-read give-up 40 frames later.
            camera_mode = ""
            # Klaw approach channel (opt-in): NaN triples unless read_klaw. Own
            # try/except inside the helper, so a dead target handle (the rock merged
            # into the probe at the capture) degrades to the sentinel and NEVER counts
            # toward the vessel-lost read-fail streak.
            klaw_rel_position = mlib.NAN3
            klaw_rel_velocity = mlib.NAN3
            if self._read_klaw:
                klaw_rel_position, klaw_rel_velocity = self._read_klaw_target(sc, v, body)
            # "" = UNREAD, the fail-closed sentinel: it matches no declared craft
            # name, so an unread channel can never satisfy a launch-identity gate.
            vessel_name = ""
            if self._read_vessel_name:
                try:
                    vessel_name = str(v.name)
                except Exception as exc:
                    vessel_name = ""
                    if not self._warned_vessel_name_read:
                        self._warned_vessel_name_read = True
                        _stdout_sink(mlib.format_mission_log_line(
                            "Warn", "Telemetry",
                            "active vessel NAME UNREADABLE (%s: %s); vessel_name "
                            "degrades to the \"\" UNREAD sentinel, which matches "
                            "no declared craft name and so fails every "
                            "launch-identity gate CLOSED - a rollout / watcher "
                            "phase will flake its named give-up at its frame "
                            "bound rather than fly the wrong craft. Logged once "
                            "per run." % (type(exc).__name__, str(exc)[:120])))
            if self._read_camera:
                try:
                    camera_mode = mlib.normalize_camera_mode(
                        sc.camera.mode.name)
                except Exception as exc:
                    camera_mode = ""
                    if not self._warned_camera_read:
                        self._warned_camera_read = True
                        _stdout_sink(mlib.format_mission_log_line(
                            "Warn", "Telemetry",
                            "camera mode UNREADABLE (%s: %s); camera_mode "
                            "degrades to the \"\" UNREAD sentinel, which "
                            "fails the V1 staged-map-camera gate CLOSED - "
                            "the DWELL-CAMERA phase will flake its named "
                            "give-up at its frame bound. Logged once per run."
                            % (type(exc).__name__, str(exc)[:160])))
            # LANDING channel (opt-in, B13/B14). Own try/except per read with
            # the fail-closed sentinels (-1 / "" / NaN): a landing-surface fault
            # must NEVER count toward the vessel-lost read-fail streak, and it
            # must never be silent (the sentinels stand real machinery down).
            landing_ap_enabled = -1
            landing_ap_status = ""
            horizontal_speed = float("nan")
            surface_pitch = float("nan")
            if self._read_landing:
                landing_ap_enabled, landing_ap_status = \
                    self._read_landing_autopilot()
                # The lander's lean (mlib.mlr_lander_tilt_deg). kRPC's Flight.Pitch is
                # measured in the FLIGHT's own reference frame, so it must be the
                # vessel's surface frame (local horizon); in the body frame (flight_srf)
                # a level lander read -77 on the Mun (CS-7 2026-11-04_1106). Own
                # try/except, NaN on a fault (the tilt gate then stands down).
                try:
                    surface_pitch = float(v.flight(v.surface_reference_frame).pitch)
                except Exception as exc:
                    surface_pitch = float("nan")
                    if not self._warned_surface_pitch_read:
                        self._warned_surface_pitch_read = True
                        _stdout_sink(mlib.format_mission_log_line(
                            "Warn", "Telemetry",
                            "Flight.Pitch UNREADABLE (%s: %s); the lander tilt gate "
                            "stands down (NaN). Logged once per run."
                            % (type(exc).__name__, str(exc)[:160])))
                try:
                    horizontal_speed = float(flight_srf.horizontal_speed)
                except Exception as exc:
                    horizontal_speed = float("nan")
                    if not self._warned_horizontal_speed_read:
                        self._warned_horizontal_speed_read = True
                        _stdout_sink(mlib.format_mission_log_line(
                            "Warn", "Telemetry",
                            "Flight.HorizontalSpeed UNREADABLE (%s: %s); the "
                            "channel degrades to the NaN UNREAD sentinel, and "
                            "mlib.landed_stable fails CLOSED on it -- so the "
                            "settled gate can NEVER be met, a perfectly settled "
                            "lander sits out the whole landedTimeoutSeconds "
                            "dwell and the phase flakes landed-never-stable. "
                            "Logged once per run."
                            % (type(exc).__name__, str(exc)[:160])))
            # AIRCRAFT channel (opt-in, AIR-1). One try/except per surface; NaN on a
            # fault, one Warn per run naming the surface that went dark.
            heading = float("nan")
            roll = float("nan")
            latitude = float("nan")
            longitude = float("nan")
            surface_speed = float("nan")
            if self._read_aircraft:
                try:
                    horizon = v.flight(v.surface_reference_frame)
                    heading = float(horizon.heading)
                    roll = float(horizon.roll)
                    if not math.isfinite(surface_pitch):
                        surface_pitch = float(horizon.pitch)
                except Exception as exc:
                    self._warn_aircraft_read("Flight(surface frame) heading/roll/pitch",
                                             exc)
                try:
                    latitude = float(flight_srf.latitude)
                    longitude = float(flight_srf.longitude)
                    surface_speed = float(flight_srf.speed)
                except Exception as exc:
                    self._warn_aircraft_read("Flight(body frame) latitude/longitude/speed",
                                             exc)
            # CAREER SCIENCE / RECOVERY channels (opt-in, science_bench_recover).
            # Two helpers, each with its own try/except and its own fail-closed
            # sentinels, because the two families answer different questions and
            # survive different events (see the TelemetrySnapshot field block).
            # Neither ever counts toward the vessel-lost read-fail streak.
            science_experiments = mlib.SCIENCE_COUNT_UNREAD
            science_data = mlib.SCIENCE_COUNT_UNREAD
            science_available = mlib.SCIENCE_COUNT_UNREAD
            vessel_recoverable = mlib.RECOVERABLE_UNREAD
            career_funds = float("nan")
            career_science = float("nan")
            if self._read_science:
                science_experiments, science_data, science_available = \
                    self._read_science_channels(v)
                vessel_recoverable = self._read_vessel_recoverable(v)
                career_funds, career_science = self._read_career_pools(sc)
            # MISSION WARP POLICY inputs (2026-10-01). Own try/except inside
            # the helper: an unread value degrades to NaN, which fails every
            # policy decision CLOSED (no warp), and never counts toward the
            # vessel-lost read-fail streak.
            vessel_mass, atmosphere_depth, surface_gravity = (
                self._read_warp_policy_inputs(v, body))
            snapshot = mlib.TelemetrySnapshot(
                ut=float(sc.ut),
                altitude=float(flight_srf.surface_altitude),
                vertical_speed=float(flight_srf.vertical_speed),
                apoapsis=float(orbit.apoapsis_altitude),
                periapsis=float(orbit.periapsis_altitude),
                eccentricity=float(orbit.eccentricity),
                inclination=math.degrees(float(orbit.inclination)),
                situation=_situation_name(v.situation),
                # PENDING-OPERATOR / v1 LIMITATION: this reads the VESSEL-TOTAL SolidFuel,
                # NOT the active-stage total. It is correct for the v1 B1 fixture (a
                # single-SRB pad-hop, where vessel-total == active-stage SolidFuel), and
                # the B1 "ASCENT -> COAST when solid fuel exhausted" transition relies on
                # that. A MULTI-SRB or asparagus-staged craft would keep vessel-total
                # SolidFuel > 0 while an earlier SRB stage is spent, so this would NOT
                # detect the per-stage burnout -- reading the active decouple stage's own
                # SolidFuel (v.resources_in_decouple_stage / a stage-scoped query) is the
                # deferred fix when a multi-SRB fixture lands.
                stage_solid_fuel=float(v.resources.amount("SolidFuel")),
                mj_autopilot_enabled=mj_enabled,
                mj_ascent_complete=mj_complete,
                ap_error=ap_error,
                warp_mode=warp_mode,
                warp_rate=warp_rate,
                # SOI body + pending-node evidence (B5 cross-SOI gates + the
                # PLAN/BURN transitions) + the first node's remaining dv (the
                # DIY correction burner's cut/overshoot gates). Direct reads: a
                # failure re-raises into the surrounding try/except and counts
                # toward the vessel-lost read-fail streak (the fly loop
                # tolerates non-transport raises). The machine-side guards for
                # an EMPTY body ("" = no reading) and a NaN node_dv fail closed.
                body=str(body.name),
                node_count=len(nodes),
                node_dv=(float(nodes[0].remaining_delta_v) if nodes else float("nan")),
                liquid_fuel=float(resources.amount("LiquidFuel")),
                electric_charge=float(resources.amount("ElectricCharge")),
                throttle=float(control_handle.throttle),
                # Flameout-staging evidence (twenty-second flight): total
                # thrust the ACTIVE engines can produce right now; 0.0 while
                # a burn is commanded = the active stage is dry/flamed out
                # (the machine pops the next stage, bounded). Flamed-out
                # engines are excluded here: kRPC alone keeps reporting their
                # full thrust inside its HasFuel blind band.
                available_thrust=self._read_available_thrust(v),
                sibling_situation=sibling_situation,
                sibling_present=sibling_present,
                # Warp-toward-node + SOI-approach warp bounds (operator
                # directive 2026-07-22). Node.UT is the burn instant of the
                # first pending node (NaN with no node: the machine's
                # warp-toward-node stair fails closed to 1x).
                # Orbit.TimeToSOIChange is NaN when no SOI change is on the
                # trajectory (pinned kRPC 0.5.4 Orbit.cs: UTsoi - UT, negative
                # -> NaN), which the machine's SOI bound skips (fail open).
                node_ut=(float(nodes[0].ut) if nodes else float("nan")),
                time_to_soi=float(orbit.time_to_soi_change),
                next_body=next_body,
                next_pe=next_pe,
                # Native warp state: target UT while the WarpService warp is
                # active, NaN when idle (the machine's do-not-touch-rails
                # gate + self-healing re-issue read this).
                warping_to=(self._warp.target_ut if self._warp is not None
                            else float("nan")),
                # B-DOCK docking / rendezvous / transfer + the mid-mission seam
                # commit result (all fail-closed defaults when not read_docking).
                target_distance=target_distance,
                target_rel_speed=target_rel_speed,
                target_ca_ut=target_ca_ut,
                target_ca_distance=target_ca_distance,
                target_sma=target_sma,
                target_lead=target_lead,
                target_port_position=target_port[0],
                target_port_velocity=target_port[1],
                target_port_axis=target_port[2],
                node_next_pe=node_next_pe,
                docking_state=docking_state,
                target_set=target_set,
                mj_rendezvous_enabled=mj_rv_enabled,
                mj_docking_enabled=mj_dock_enabled,
                vessel_count=vessel_count,
                part_count=part_count,
                transfer_complete=transfer_complete,
                transfer_amount=transfer_amount,
                monopropellant=monopropellant,
                craft_chute_state=craft_chute_state,
                chute_read_on=self._read_chute,
                crew_roster_status=crew_roster_status,
                seam_commit_result=self._seam_commit_result,
                # Generalized seam-command outcome. All three stay at their UNREAD
                # defaults ("" / "" / ()) for every mission that never emits
                # ACTION_PARSEK_SEAM_COMMAND, so no pre-existing snapshot moves.
                seam_command_result=self._seam_command_result,
                seam_command_tag=self._seam_command_tag,
                seam_command_payload=self._seam_command_payload,
                # Prox-ops observability (flight-10): tumble / control / AP-status.
                angular_velocity=angular_velocity,
                target_angular_velocity=target_angular_velocity,
                sas_enabled=sas_enabled,
                rcs_enabled=rcs_enabled,
                docking_ap_status=docking_ap_status,
                # Crew aboard (-1 = not read / read failed; fails every crew gate
                # closed).
                crew_count=crew_count,
                # OBSERVED MechJeb NodeExecutor.Enabled (-1 = not read / read
                # failed; grants no executor verdict at all).
                node_executor_enabled=node_executor_enabled,
                # Seconds to periapsis of the CURRENT orbit (NaN = not read /
                # read failed; disables the capture-mode flyby warp).
                time_to_periapsis=time_to_periapsis,
                # OBSERVED MechJeb LandingAutopilot.Enabled (-1 = not read /
                # read failed; grants no autopilot verdict at all), its status
                # string, and the surface horizontal speed the settled gate
                # reads (NaN = not read; fails that gate closed).
                landing_ap_enabled=landing_ap_enabled,
                landing_ap_status=landing_ap_status,
                horizontal_speed=horizontal_speed,
                # The lean off the local horizon (NaN = not read; the tilt gate
                # stands down).
                surface_pitch=surface_pitch,
                # OBSERVED camera mode ("" = not read / read failed; fails the
                # V1 staged-map-camera gate closed).
                camera_mode=camera_mode,
                # Aircraft channel (NaN unless read_aircraft; the AIR machine
                # refuses to stage on a dark channel).
                heading=heading,
                roll=roll,
                latitude=latitude,
                longitude=longitude,
                surface_speed=surface_speed,
                # Air-target channel (NaN triple / -1 unless read_air_target).
                air_target_rel_position=air_target_rel,
                air_target_part_count=air_target_parts,
                own_part_count=own_parts,
                # OBSERVED active-vessel name ("" = not read / read failed; fails
                # every launch-identity gate closed).
                vessel_name=vessel_name,
                # Klaw approach channel (NaN triples unless read_klaw).
                klaw_target_rel_position=klaw_rel_position,
                klaw_target_rel_velocity=klaw_rel_velocity,
                # Career science / recovery (all six at their UNREAD sentinels
                # unless read_science; each fails its own gate closed).
                science_experiment_count=science_experiments,
                science_data_count=science_data,
                science_available_count=science_available,
                vessel_recoverable=vessel_recoverable,
                career_funds=career_funds,
                career_science=career_science,
                # The perform-seam outcome of the recover verb. NOT gated on
                # read_science: it costs no RPC (it is the runner's own record of
                # what its last attempt did) and it stays "" for every mission
                # that never emits the action, so no other snapshot moves.
                recover_request_result=self._recover_request_result,
                vessel_mass=vessel_mass,
                atmosphere_depth=atmosphere_depth,
                surface_gravity=surface_gravity,
                # Depth channel (NaN / -1 unless read_depth; every psub gate fails
                # closed on them).
                mean_altitude=mean_altitude,
                sea_floor=sea_floor,
                current_stage=current_stage,
            )
            self._read_fail_streak = 0
            self._warp_watchdog(sc, snapshot.ut)
            return snapshot
        except Exception:
            self._read_fail_streak += 1
            if self._read_fail_streak < READ_FAIL_STREAK_LIMIT:
                # A one-off / transient read error: preserve the existing behaviour
                # (the run_mission handler classifies a post-connect kRPC/socket drop
                # as a flake, an internal bug as an error).
                raise
            # Sustained streak: the active vessel is gone. Emit a vessel_lost snapshot
            # (best-effort UT so the phase-entry clock still advances) instead of
            # re-raising, so the phase machine reaches its vessel-lost terminal.
            ut = 0.0
            sc = None
            try:
                sc = self._conn.space_center
                ut = float(sc.ut)
            except Exception:
                ut = 0.0
            # THE ONE CHANNEL THAT STILL CARRIES TRUTH ON THIS PATH (CL-1). Every
            # other field stays at its benign default because it is a property OF
            # THE VESSEL and a destroyed vessel has none; a kerbal's roster status
            # is a property of the KERBAL and outlives the craft that killed them.
            # Best-effort and fail-closed: an unread roster leaves the "" sentinel,
            # which satisfies no gate.
            crew_roster_status = self._read_crew_roster_status(sc) if sc is not None else ""
            # THE SECOND FAMILY THAT STILL CARRIES TRUTH ON THIS PATH (the
            # science_bench_recover lane), and here it is not merely useful -
            # it is the only way the mission's success terminal is observable
            # at all. Recovering the active vessel REMOVES it, so the frame
            # that proves the recovery happened necessarily has no vessel on
            # it; the career pools are properties of the SAVE and outlive the
            # craft exactly as a kerbal's roster status does. The three
            # vessel-scoped science channels are deliberately NOT read here:
            # they are properties OF THE VESSEL and a recovered craft has none,
            # so they stay at the UNREAD sentinels the constructor defaults
            # give them. Best-effort and fail-closed: an unread pool leaves NaN,
            # which satisfies no gain gate.
            career_funds = float("nan")
            career_science = float("nan")
            if self._read_science and sc is not None:
                career_funds, career_science = self._read_career_pools(sc)
            # THE AIR TARGET OUTLIVES THE CHASER (AIR-3, read_air_target only): the
            # watched vessel is not the active one, so its presence, situation and
            # part count stay readable when the chaser is gone, and they are what the
            # mission's collision and aftermath gates read. The relative position
            # needs the active vessel and stays NaN.
            lost_sibling_situation, lost_sibling_present = "", -1
            lost_target_parts = -1
            if self._read_air_target and sc is not None:
                lost_sibling_situation, lost_sibling_present = \
                    self._read_sibling_situation(sc)
                _rel, lost_target_parts, _own = self._read_air_target_channel(None)
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Telemetry",
                "vessel-lost: telemetry read failed %d consecutive samples; "
                "emitting vessel_lost snapshot ut=%s roster=%s funds=%s science=%s"
                % (self._read_fail_streak, _fmt(ut), crew_roster_status or "UNREAD",
                   _fmt(career_funds), _fmt(career_science))))
            return mlib.TelemetrySnapshot(ut=ut, vessel_lost=True,
                                          crew_roster_status=crew_roster_status,
                                          career_funds=career_funds,
                                          career_science=career_science,
                                          # THE FOURTH FAMILY THAT MUST SURVIVE
                                          # THIS PATH, and the one whose absence
                                          # was a LATENT DEADLOCK rather than a
                                          # lost diagnostic.
                                          #
                                          # The seam poll does NOT run here: it
                                          # runs inside perform(), which BLOCKS
                                          # until the terminal lands and stores it
                                          # on the control. read_snapshot's only
                                          # job is to PUBLISH what is already
                                          # stored - and a machine reads a seam
                                          # terminal exclusively off a snapshot.
                                          #
                                          # Dropping the three fields here meant a
                                          # terminal that arrived while the active
                                          # vessel was unreadable could never be
                                          # seen. That is not an edge case for a
                                          # scene-straddling verb: it is the
                                          # NORMAL case. InvokeRewind /
                                          # InvokeRewindToLaunch / LoadGame all
                                          # answer with the world torn down, and
                                          # kx_rewind_watch spends every frame
                                          # from its rewind to its watcher launch
                                          # on this path - so its REWIND phase
                                          # would have burned its whole frame
                                          # bound and flaked on EVERY healthy run.
                                          # `seam_commit_result` rides along for
                                          # the same reason, one verb earlier.
                                          seam_commit_result=self._seam_commit_result,
                                          seam_command_result=self._seam_command_result,
                                          seam_command_tag=self._seam_command_tag,
                                          seam_command_payload=self._seam_command_payload,
                                          # THE THIRD THING THAT MUST SURVIVE
                                          # THIS PATH, and the argument is the
                                          # career pools' argument exactly: a
                                          # successful recovery removes the craft
                                          # immediately, so ISSUED and
                                          # vessel-gone routinely arrive on the
                                          # SAME snapshot. Dropping the seam
                                          # result here would leave the issued
                                          # latch false on the only frame that
                                          # could set it, and every good recovery
                                          # would be condemned as a break-up
                                          # before the recovery.
                                          recover_request_result=self._recover_request_result,
                                          sibling_situation=lost_sibling_situation,
                                          sibling_present=lost_sibling_present,
                                          air_target_part_count=lost_target_parts)

    def _perform_launch_vessel(self, sc, action: "mlib.Action") -> None:
        """ACTION_LAUNCH_VESSEL: put a fresh craft on the pad.

        kRPC v0.5.4 SpaceCenter.launch_vessel(craft_directory, name, launch_site,
        recover=True, crew=None, ...): resolves <save>/Ships/VAB/<name>.craft,
        recovers any vessel already on the pad, then StartWithNewLaunch (a scene
        reload focused on the new craft). crew MUST be passed as an explicit EMPTY
        LIST by KEYWORD: the installed 0.5.4 client stub orders recover BEFORE crew
        (a positional list lands on recover: "argument 3 must be bool"), and its
        crew=None default fails protobuf coercion (None -> List(string) ValueError)
        before the RPC is even sent - both caught by the first FORGE-bdock-station
        live runs. The server doc contract is "Pass an empty list to use default
        crew assignments" (pinned source SpaceCenter.cs LaunchVessel), so [] =
        default manifest, controllable pod. Named crew seeding (the EVA-3 3-crew
        pod) is threaded via action.crew, a tuple of KERBAL NAMES: crew=[names]
        launches the pod with exactly those kerbals aboard. By NAME, never a count
        -- kRPC 0.5.4 exposes no roster-enumeration API (only get_kerbal(name) +
        launch_vessel(crew: List[str])), so a count could not be resolved to names
        server-side. launch_site is likewise threaded from action.launch_site
        (None -> "LaunchPad").

        Both are DECLARED fields on mlib.Action (default None), so they are read
        DIRECTLY: a getattr-with-default here would silently swallow a rename or a
        hand-built action object missing the field, and quietly launch from the pad
        with the default crew instead of failing loudly.

        Re-resolves the MechJeb handles against the NEW active vessel and resets
        the ascent-complete latch + the read-fail streak, so the fresh craft is
        judged from its own engage.

        EXTRACTED FROM THE perform() CHAIN (it used to be one `elif` among the
        B-DOCK actions) so it can be dispatched ABOVE the `sc.active_vessel`
        resolve: this is the one action a mission legitimately issues while NO
        vessel exists, and `active_vessel` raises in SPACECENTER. The body is
        unchanged."""
        launch_site = action.launch_site or "LaunchPad"
        crew_names = action.crew
        crew_arg = [str(n) for n in crew_names] if crew_names else []
        sc.launch_vessel("VAB", str(action.text), str(launch_site), crew=crew_arg)
        self._mj_ever_enabled = False
        self._mj_config_refusal = ""
        self._read_fail_streak = 0
        if self._use_mechjeb:
            try:
                self._mechjeb = self._conn.mech_jeb
                self._ascent = self._mechjeb.ascent_autopilot
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Launch",
                    "MechJeb re-resolve after launch failed: %s" % (exc,)))

    def _perform_vessel_free(self, action: "mlib.Action") -> None:
        """Perform one action from ``mlib.VESSEL_FREE_ACTION_KINDS``.

        These are the actions that touch NO vessel surface, so none of them may be
        routed through ``perform()``'s ``sc.active_vessel`` resolve: that read
        RAISES whenever the game is not in FLIGHT (SPACECENTER has no active vessel
        at all) or is mid-scene-reload, and ``perform()`` is NOT wrapped by the fly
        loop, so the raise would end the mission as a MISSION-ERROR rather than as
        anything an operator could diagnose.

        The SET is the authority (see its note in mlib) - not a hand-maintained
        chain of positional special cases here, which is what this replaced and
        which had no way to state its own rule. Adding a kind to the set and adding
        a branch here is the whole wiring; the AST cell in `test_r1_seam_bridge.py`
        pins that every member is dispatched above the resolve, and a behavioural
        cell drives each one against a connection whose ``active_vessel`` raises."""
        kind = action.kind
        if kind == mlib.ACTION_SET_ROSTER_WATCH:
            # Issues no RPC of its own, and the channel is designed to OUTLIVE the
            # craft (a kerbal's roster status is a property of the kerbal), so
            # binding it to a live vessel would be exactly backwards.
            self._roster_watch_name = str(action.text or "")
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Roster", "roster watch armed kerbal=%r"
                % (self._roster_watch_name,)))
            return
        if kind == mlib.ACTION_SET_SIBLING_WATCH:
            # Same: no RPC, and the watched vessel is NOT the active one.
            self._sibling_watch_name = str(action.text or "")
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Sibling", "sibling watch armed vessel=%r"
                % (self._sibling_watch_name,)))
            return
        if kind == mlib.ACTION_PARSEK_COMMIT_TREE:
            self._perform_seam_commit()
            return
        if kind == mlib.ACTION_PARSEK_SEAM_COMMAND:
            self._perform_seam_command(action.seam_verb, action.seam_args,
                                       action.seam_tag)
            return
        if kind == mlib.ACTION_LAUNCH_VESSEL:
            # The one action a mission legitimately issues while no vessel exists.
            # It needs the SpaceCenter service handle but never `v` / `control`.
            self._perform_launch_vessel(self._conn.space_center, action)
            return
        raise ValueError(
            "mlib.VESSEL_FREE_ACTION_KINDS declares %r but _perform_vessel_free "
            "has no branch for it" % (kind,))

    # How long the throttle readback waits for the game's UT to advance (one
    # physics tick applies a kRPC control set) before it reads the value back.
    THROTTLE_TICK_WAIT_SECONDS = 0.25

    def _wait_one_physics_tick(self, sc) -> None:
        """Return once ``sc.ut`` advanced, or after THROTTLE_TICK_WAIT_SECONDS (a
        paused game, or a client with no readable UT, waits the full bound)."""
        deadline = time.monotonic() + self.THROTTLE_TICK_WAIT_SECONDS
        try:
            ut0 = float(sc.ut)
        except Exception:
            ut0 = None
        while time.monotonic() < deadline:
            time.sleep(0.02)
            if ut0 is None:
                continue
            try:
                if float(sc.ut) != ut0:
                    return
            except Exception:
                ut0 = None

    def _confirm_throttle(self, sc, control, want: float) -> None:
        """Read the throttle back after a set: straight away, after one physics tick,
        and after one re-assert and another tick. Silent when the immediate read
        matches, Verbose when only the tick-delayed read does, Info when the re-assert
        took, Warn naming all three readbacks when none did."""
        first = float(control.throttle)
        if abs(first - want) <= 0.01:
            return
        self._wait_one_physics_tick(sc)
        second = float(control.throttle)
        if abs(second - want) <= 0.01:
            _stdout_sink(mlib.format_mission_log_line(
                "Verbose", "Throttle",
                "set_throttle %.2f read back %.2f at once and %.2f after a physics tick "
                "(the readback lags the set by a tick)" % (want, first, second)))
            return
        control.throttle = want
        self._wait_one_physics_tick(sc)
        third = float(control.throttle)
        if abs(third - want) <= 0.01:
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Throttle",
                "set_throttle %.2f took on the re-assert (readbacks %.2f at once, %.2f "
                "after a tick, %.2f after the re-assert)" % (want, first, second, third)))
            return
        _stdout_sink(mlib.format_mission_log_line(
            "Warn", "Throttle",
            "set_throttle %.2f did not stick (readbacks %.2f at once, %.2f after a "
            "physics tick, %.2f after a re-assert): another controller holds the "
            "throttle" % (want, first, second, third)))

    def perform(self, action: "mlib.Action") -> None:
        # THE VESSEL-FREE SET IS DISPATCHED FIRST, and the set - not this line - is
        # where membership is decided (mlib.VESSEL_FREE_ACTION_KINDS). Everything
        # below this point may assume a live active vessel; nothing above it may
        # touch one. BEHAVIOUR-PRESERVING for every pre-existing mission: no member
        # ever read `v` or `control`, so a caller that had an active vessel sees
        # exactly what it saw before.
        if action.kind in mlib.VESSEL_FREE_ACTION_KINDS:
            self._perform_vessel_free(action)
            return
        sc = self._conn.space_center
        v = sc.active_vessel
        control = v.control
        kind = action.kind
        if kind == mlib.ACTION_SET_THROTTLE:
            want = float(action.value if action.value is not None else 0.0)
            control.throttle = want
            # Readback (thirteenth flight diagnosability): a set that does not stick
            # means another controller (MechJeb thrust module) is zeroing the
            # throttle every frame -- name it loudly. But kRPC applies a control set
            # at the next physics tick, so the read straight after the set returns
            # the PREVIOUS tick's value (every AIR-1 flight read 0.00 after its 1.00
            # brake-release set and 1.00 on the next frame, and the abort's 0.00 cut
            # read 1.00): the check waits for a tick, re-asserts once, and warns
            # only when the value still does not stick.
            try:
                self._confirm_throttle(sc, control, want)
            except Exception:
                pass
        elif kind == mlib.ACTION_CUT_THROTTLE:
            control.throttle = 0.0
        elif kind == mlib.ACTION_ACTIVATE_STAGE:
            control.activate_next_stage()
        elif kind == mlib.ACTION_DEPLOY_CHUTE:
            # Fire every deployable parachute (stock action group not assumed). The
            # count is LOGGED, like the deploy-altitude setter's: RB-1 2026-09-27_1353
            # armed "0 parachute(s)" (kRPC read a clone's parts) and the deploy itself
            # said nothing, so the 230 m/s impact read as a chute that failed to open.
            deployed = 0
            failures = []
            for p in v.parts.parachutes:
                try:
                    p.deploy()
                    deployed += 1
                except Exception as exc:
                    failures.append("%s: %s" % (type(exc).__name__, exc))
            _stdout_sink(mlib.format_mission_log_line(
                "Info" if deployed and not failures else "Warn", "Chute",
                "deployed %d parachute(s)%s" % (
                    deployed, (" (%d raised)" % len(failures)) if failures else "")))
            for failure in failures[:5]:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Chute", "deploy raised: %s" % failure))
        elif kind == mlib.ACTION_SET_LIGHTS:
            control.lights = bool(action.value)
        elif kind == mlib.ACTION_SET_GEAR:
            control.gear = bool(action.value)
        elif kind == mlib.ACTION_SET_BRAKES:
            control.brakes = bool(action.value)
        elif kind == mlib.ACTION_SET_WHEEL_STEERING:
            # AIR-1 ground roll: steer the nose wheel from the machine's heading
            # error (sign per the pinned kRPC client: +1 steers left). Only the AIR
            # machine emits it, so no other mission sees a change.
            control.wheel_steering = max(-1.0, min(1.0, float(action.value or 0.0)))
        elif kind == mlib.ACTION_SET_PITCH_INPUT:
            # AIR-1 elevator: the rotation and the in-flight pitch loop, no AutoPilot
            # (the machine's rotatePitchSign carries the sign). Only the AIR machine
            # emits it.
            control.pitch = max(-1.0, min(1.0, float(action.value or 0.0)))
        elif kind == mlib.ACTION_SET_ROLL_INPUT:
            # AIR-1 ailerons: the in-flight bank loop, no AutoPilot (the machine's
            # rollInputSign carries the sign). Only the AIR machine emits it.
            control.roll = max(-1.0, min(1.0, float(action.value or 0.0)))
        elif kind == mlib.ACTION_TOGGLE_ACTION_GROUP:
            control.toggle_action_group(int(action.value))
        elif kind == mlib.ACTION_SET_DEPLOYABLES:
            # GS-6 part sweep. The three ModuleDeployablePart populations Parsek
            # records through ONE family pair, driven through one action. Each part
            # is guarded separately (the ACTION_DEPLOY_CHUTE precedent): a static
            # OX-STAT panel raises on the `deployed` setter, and losing the rest of
            # the craft's panels to that raise would silently halve the sweep.
            # `deployable` is READ first where the class exposes it, so the common
            # static-panel case is skipped rather than caught.
            want = bool(action.value)
            counts = {"panel": 0, "antenna": 0, "radiator": 0}
            for label, parts in (("panel", v.parts.solar_panels),
                                 ("antenna", v.parts.antennas),
                                 ("radiator", v.parts.radiators)):
                for p in parts:
                    try:
                        if not p.deployable:
                            continue
                        p.deployed = want
                        counts[label] += 1
                    except Exception:
                        continue
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Sweep",
                "set deployed=%s on %d panel(s), %d antenna(s), %d radiator(s)"
                % (want, counts["panel"], counts["antenna"], counts["radiator"])))
        elif kind == mlib.ACTION_SET_CARGO_BAYS:
            want = bool(action.value)
            set_count = 0
            for p in v.parts.cargo_bays:
                try:
                    p.open = want
                    set_count += 1
                except Exception:
                    continue
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Sweep", "set open=%s on %d cargo bay(s)" % (want, set_count)))
        elif kind == mlib.ACTION_SET_CONVERTERS:
            # ResourceConverter is START/STOP (a converter is a LIST of processes,
            # each with its own index), ResourceHarvester is a plain `active` flag.
            # Both land on the same Parsek family pair, so both ride this action.
            want = bool(action.value)
            set_count = 0
            for p in v.parts.resource_converters:
                for idx in range(int(getattr(p, "count", 0) or 0)):
                    try:
                        p.start(idx) if want else p.stop(idx)
                        set_count += 1
                    except Exception:
                        continue
            for p in v.parts.resource_harvesters:
                try:
                    p.active = want
                    set_count += 1
                except Exception:
                    continue
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Sweep", "set active=%s on %d converter process(es)"
                % (want, set_count)))
        elif kind == mlib.ACTION_SET_ENGINES_ACTIVE:
            # Per-engine, guarded per part on the ACTION_DEPLOY_CHUTE precedent: an
            # engine that cannot be shut down (an SRB) raises on the setter and must
            # not cost the rest of the craft its command.
            want = bool(action.value)
            set_count = 0
            for p in v.parts.engines:
                try:
                    p.active = want
                    set_count += 1
                except Exception:
                    continue
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Sweep", "set active=%s on %d engine(s)" % (want, set_count)))
        elif kind == mlib.ACTION_SET_REACTION_WHEELS:
            # Per-wheel, guarded per part like ACTION_SET_ENGINES_ACTIVE, then read
            # back: the log names how many wheels the vessel holds, how many took the
            # command and how many read the wanted state, so a coast that still drains
            # is diagnosable from the mission stdout alone.
            want = bool(action.value)
            wheels = list(v.parts.reaction_wheels)
            set_count = 0
            read_ok = 0
            for w in wheels:
                try:
                    w.active = want
                    set_count += 1
                except Exception:
                    continue
            for w in wheels:
                try:
                    if bool(w.active) == want:
                        read_ok += 1
                except Exception:
                    continue
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Wheels", "set active=%s on %d of %d reaction wheel(s), %d read "
                "back (%s)" % (want, set_count, len(wheels), read_ok,
                               action.text or "-")))
        elif kind == mlib.ACTION_ARM_CHUTES:
            arm_count = 0
            for p in v.parts.parachutes:
                try:
                    p.arm()
                    arm_count += 1
                except Exception:
                    continue
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Sweep", "armed %d parachute(s)" % arm_count))
        elif kind == mlib.ACTION_CUT_CHUTES:
            # kRPC RAISES on a chute that is not out, so the STATE is read first and
            # only a deployed canopy is cut. The count is logged either way: "cut 0"
            # is the reading that says the timeline fired the cut before the chutes
            # were open, which is a timeline bug and must not look like a success.
            cut_count = 0
            for p in v.parts.parachutes:
                try:
                    state = str(p.state)
                    if "DEPLOY" not in state.upper():
                        continue
                    p.cut()
                    cut_count += 1
                except Exception:
                    continue
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Sweep", "cut %d deployed parachute(s)" % cut_count))
        elif kind == mlib.ACTION_SET_CHUTE_DEPLOY_ALTITUDE:
            # Raise the stock full-deploy altitude on every parachute (kRPC
            # Parachute.DeployAltitude, the stock PAW tweakable). EVA-4 does this in the
            # same frame it arms, so the module's first ACTIVE FixedUpdate already sees
            # the raised value. Per-part try/except: a non-stock chute (RealChute) throws
            # on the setter and must not abort the remaining parts or the frame.
            target_alt = float(action.value)
            set_count = 0
            for p in v.parts.parachutes:
                try:
                    p.deploy_altitude = target_alt
                    set_count += 1
                except Exception:
                    continue
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Chute",
                "set deploy_altitude=%.0fm on %d parachute(s)" % (target_alt, set_count)))
        elif kind == mlib.ACTION_MJ_SET_TARGET_APOAPSIS:
            self._ascent.desired_orbit_altitude = float(action.value)
        elif kind == mlib.ACTION_MJ_ENABLE_AUTOSTAGE:
            self._ascent.autostage = True
        elif kind in (mlib.ACTION_MJ_SET_AUTOSTAGE_LIMIT,
                      mlib.ACTION_MJ_SET_SKIP_CIRCULARIZATION,
                      mlib.ACTION_MJ_SET_ASCENT_TYPE):
            self._perform_mj_ascent_setting(action)
        elif kind in _MJ_CLASSIC_PATH_ATTRS:
            self._perform_mj_classic_path_setting(action)
        elif kind == mlib.ACTION_MJ_RESTORE_CLASSIC_PATH:
            self._restore_mj_classic_path("ascent done")
        elif kind == mlib.ACTION_MJ_ENGAGE_ASCENT:
            # A refused MechJeb setting (see _perform_mj_ascent_setting) withholds
            # the engage: an autopilot that would stage the pod's own separation or
            # try a node circularization the save cannot make must not fly. The
            # machine's PRELAUNCH engage gate then names the give-up. Unset unless
            # one of the three career setters ran, so every other lane engages as
            # before.
            if self._mj_config_refusal:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "MjConfig",
                    "REFUSING to engage the AscentAutopilot: %s"
                    % self._mj_config_refusal))
                return
            self._force_node_executor_autowarp("ascent engage")
            self._clear_leftover_skip_circularization()
            self._clear_leftover_autostage_limit()
            self._ascent.enabled = True
        elif kind == mlib.ACTION_MJ_REBIND_ASCENT:
            # Re-read the AscentAutopilot handle off the ACTIVE vessel: _ascent was
            # cached at connect, and CS-7's Mun ascent comes after an EVA and a
            # boarding switched the active vessel away and back. A failed read keeps
            # the old handle and says so; the machine's engage gate reads the result.
            if self._mechjeb is None:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "MjConfig", "ascent rebind requested without MechJeb"))
                return
            try:
                self._ascent = self._mechjeb.ascent_autopilot
                _stdout_sink(mlib.format_mission_log_line(
                    "Info", "MjConfig", "AscentAutopilot handle re-bound to the active "
                    "vessel"))
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "MjConfig", "AscentAutopilot rebind failed (%s: %s); keeping "
                    "the launch handle" % (type(exc).__name__, str(exc)[:120])))
        elif kind == mlib.ACTION_MJ_EXECUTE_CIRCULARIZATION:
            # Execute the circularization node IF the autopilot left one.
            # MechJeb's AscentAutopilot usually performs the circularization
            # burn itself before self-disabling, so an empty node list here is
            # the NORMAL completed case - and ExecuteAllNodes on an empty list
            # is a server-side RPCError (first live B2 run 2026-07-20).
            if len(control.nodes) > 0:
                self._force_node_executor_autowarp("circularization")
                self._mechjeb.node_executor.execute_all_nodes()
        elif kind == mlib.ACTION_AP_POINT_RETROGRADE:
            # kRPC's NATIVE AutoPilot (NOT MechJeb SmartASS): point orbital
            # retrograde. Surface verified against the installed krpc 0.5.4
            # python client source (harness/missions/.venv): Vessel.auto_pilot,
            # AutoPilot.reference_frame / target_direction setters, engage();
            # Vessel.orbital_reference_frame's y-axis is the orbital PROGRADE
            # direction, so retrograde is (0, -1, 0) in that frame. Live
            # behavior proof rides the first B4 operator run.
            # Defensive: if the (abnormal) circularize path left MechJeb's node
            # executor running, abort it first - two autopilots fighting over
            # attitude wedges the flip until the deorbit budget flakes (Fable
            # review of PR #1335, NIT).
            if self._mechjeb is not None:
                try:
                    self._mechjeb.node_executor.abort()
                except Exception:
                    pass
            ap = v.auto_pilot
            ap.reference_frame = v.orbital_reference_frame
            ap.target_direction = (0.0, -1.0, 0.0)
            # Heavy-stack tuning: the AP's default 5s deceleration time is
            # tuned for agile craft and limit-cycles on a low-torque stack
            # like the post-circularization Kerbal X (pod reaction wheel
            # turning the whole orbiter), overshooting the target repeatedly.
            # A longer deceleration window makes the approach critically
            # damped at the cost of a slower (but converging) flip.
            try:
                ap.deceleration_time = (15.0, 15.0, 15.0)
            except Exception:
                pass  # tuning is best-effort; the attitude gate is the safety
            if action.value is not None:
                # The slew-rate cap: kRPC's max angular velocity is the available
                # angular acceleration times stopping_time (default 0.5 s).
                try:
                    ap.stopping_time = (float(action.value),) * 3
                    _stdout_sink(mlib.format_mission_log_line(
                        "Info", "Autopilot", "retrograde slew stopping_time=%.2f s"
                        % float(action.value)))
                except Exception as exc:
                    _stdout_sink(mlib.format_mission_log_line(
                        "Warn", "Autopilot", "stopping_time not set (%s: %s); the slew "
                        "runs at kRPC's default" % (type(exc).__name__, exc)))
            ap.engage()
        elif kind == mlib.ACTION_AP_POINT_PROGRADE:
            # The prograde sibling of AP_POINT_RETROGRADE above (SOI-1): the same
            # native AutoPilot, executor abort and heavy-stack tuning, with the
            # orbital frame's +y (prograde). orbital_reference_frame is rebuilt from
            # the vessel's current orbit, so the target follows an SOI change.
            if self._mechjeb is not None:
                try:
                    self._mechjeb.node_executor.abort()
                except Exception:
                    pass
            ap = v.auto_pilot
            ap.reference_frame = v.orbital_reference_frame
            ap.target_direction = (0.0, 1.0, 0.0)
            try:
                ap.deceleration_time = (15.0, 15.0, 15.0)
            except Exception:
                pass  # tuning is best-effort; the machine reads ap_error
            ap.engage()
        elif kind == mlib.ACTION_AP_POINT_SHIELD_FORWARD:
            # kRPC's own tuning: what turns here is a pod on its reaction wheel, not the
            # heavy stack the two above are tuned for.
            ap = v.auto_pilot
            ap.reference_frame = v.surface_velocity_reference_frame
            ap.target_direction = (0.0, -1.0, 0.0)
            ap.engage()
        elif kind == mlib.ACTION_AP_DISENGAGE:
            v.auto_pilot.disengage()
        elif kind == mlib.ACTION_AP_SET_PITCH_HEADING:
            # KX-REWIND-WATCH gravity turn. kRPC's NATIVE AutoPilot in the vessel's
            # SURFACE reference frame: target_pitch_and_heading takes degrees in
            # exactly that frame (pinned 0.5.4 client), so the frame is written
            # EXPLICITLY rather than relying on the constructor default - a mission
            # that had previously pointed the AP at an orbital or node frame (this
            # runner does both) would otherwise steer a surface pitch through the
            # wrong basis. engage() is re-issued every time: it is idempotent on an
            # already-engaged AP and is what re-takes control after an
            # ACTION_AP_DISENGAGE.
            #
            # COMMANDED ONLY. No machine gate reads "we emitted this"; the mission's
            # OBSERVED channels are altitude / apoapsis / available_thrust. A failed
            # steer degrades the ascent shape, never the evidence.
            pitch, heading = action.pitch_heading
            ap = v.auto_pilot
            ap.reference_frame = v.surface_reference_frame
            ap.target_pitch_and_heading(float(pitch), float(heading))
            ap.engage()
        elif kind == mlib.ACTION_AP_SET_PITCH_HEADING_ROLL:
            # The branch above plus a ROLL target. Written for AIR-1, which no longer
            # emits it: engaged at 16.9 m on the third flight (2026-11-16_2126) it
            # rolled the Mallard inverted within 3.5 s, so AIR-1 flies raw inputs. Kept
            # for any later mission that holds a roll target. kRPC
            # (0.5.x AutoPilot.target_roll / roll_threshold; NOT verified against
            # the pinned client in the authoring environment, which had no venv)
            # applies the roll target only while the pointing error is under
            # roll_threshold (default 5 deg); a banked turn is exactly when it is
            # not, so the threshold is widened to 180. Best-effort: a missing
            # roll_threshold leaves the default and the machine's turn-sign check
            # and leg timeouts name the outcome. COMMANDED ONLY.
            pitch, heading = action.pitch_heading
            ap = v.auto_pilot
            ap.reference_frame = v.surface_reference_frame
            ap.target_pitch_and_heading(float(pitch), float(heading))
            ap.target_roll = float(action.value if action.value is not None else 0.0)
            try:
                ap.roll_threshold = 180.0
            except Exception:
                pass
            ap.engage()
        elif kind == mlib.ACTION_WARP_TO:
            # Blocking RAILS warp to the machine-chosen target UT (bounded hops;
            # mlib emits now + warpHopSeconds per decision frame). Blocking is
            # acceptable: the fly loop's poll gap simply widens across the call,
            # and the B4 phase budgets are game-time so the warped span is
            # budgeted correctly. The warp guard permits RAILS via the spec's
            # allow_rails_warp.
            sc.warp_to(float(action.value))
        elif kind == mlib.ACTION_SET_TARGET_BODY:
            # B5: target the transfer body (the ManeuverPlanner's OperationTransfer
            # is a Hohmann-to-target and needs it). Surface verified against the
            # pinned kRPC 0.5.4 source (SpaceCenter.TargetBody settable property,
            # SpaceCenter.Bodies name dict).
            sc.target_body = sc.bodies[str(action.text)]
        elif kind == mlib.ACTION_MJ_PLAN_TRANSFER:
            # KRPC.MechJeb 0.8.1: maneuver_planner.operation_transfer.make_nodes()
            # (a Hohmann transfer to the current target). INTERCEPT-ONLY BUT
            # TARGETED -- semantics verified against the DECOMPILED MechJeb
            # 2.15.1 OperationGeneric (2026-07-21):
            #   capture=False      -> the GUI's "intercept only" checkbox
            #                         (Capture = !intercept_only); a single TLI
            #                         node, no arrival/insertion second node
            #                         (which the first live flight showed parks
            #                         the flyby machine).
            #   plan_capture=False -> belt+braces (only read when Capture).
            #   rendezvous=True    -> the TARGETED-INTERCEPT flag: it flows into
            #                         DeltaVAndTimeForHohmannTransfer as the
            #                         "arrive AT the target" mode. False is the
            #                         GUI's phase-blind "Transfer" (reach the
            #                         target's ALTITUDE at arbitrary phase) --
            #                         forcing it False on the third live flight
            #                         produced a deterministic no-encounter
            #                         coast (ap 11.4M, fell back to Kerbin) with
            #                         a persistent ~403 m/s re-aim demand.
            # A plan with no valid window/target throws a server-side
            # OperationException: log + swallow, node_count stays 0, and the
            # machine's bounded re-plan cadence owns the retry (re-issuing is
            # safe ONLY while no node exists).
            try:
                op = self._mechjeb.maneuver_planner.operation_transfer
                op.capture = False
                op.plan_capture = False
                op.rendezvous = True
                op.make_nodes()
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Plan", "operation_transfer.make_nodes failed: %s" % (exc,)))
        elif kind == mlib.ACTION_MJ_PLAN_PARK_TRIM:
            # PARK ROUND-OUT (park_trim_ecc_max): MechJeb's circularize
            # operation aimed at the next APOAPSIS, so the trim can only RAISE
            # the park and the interplanetary lanes' rails-warp-legality
            # argument (park above the stock factor-7 altitude limit) survives
            # it by construction.
            #
            # Same SET-then-READ-BACK contract as ACTION_MJ_PLAN_CAPTURE, for
            # the same reason: OperationCircularize's TimeSelector is SHARED,
            # PERSISTED MechJeb state (decompiled MechJeb 2.15.1: a single
            # `static readonly TimeSelector _timeSelector`), its setter THROWS
            # on a reference the operation does not allow, and a refused set
            # would leave whatever reference MechJeb inherited -- planning a
            # perfectly valid circularization at an ARBITRARY UT that the
            # machine would then accept as a round-out. APOAPSIS is in
            # OperationCircularize's allowed set (APOAPSIS / PERIAPSIS /
            # X_FROM_NOW / ALTITUDE), so a refusal here means something is
            # wrong, not that the request was unreasonable.
            #
            # A refusal or a throw leaves node_count at 0, which routes to the
            # machine's bounded PARK_TRIM_MAX_ATTEMPTS ladder and its named
            # give-up -- the same throw/log/swallow contract as every other
            # plan action.
            try:
                op = self._mechjeb.maneuver_planner.operation_circularize
                want = self._mechjeb.TimeReference.apoapsis
                confirmed = False
                try:
                    op.time_selector.time_reference = want
                    confirmed = (op.time_selector.time_reference == want)
                    if not confirmed:
                        _stdout_sink(mlib.format_mission_log_line(
                            "Warn", "ParkTrim",
                            "circularize time-selector READ BACK as %r, not "
                            "apoapsis: REFUSING to plan (MechJeb kept an "
                            "inherited time reference)"
                            % (op.time_selector.time_reference,)))
                except Exception as exc:
                    _stdout_sink(mlib.format_mission_log_line(
                        "Warn", "ParkTrim",
                        "circularize time-selector apoapsis retarget FAILED "
                        "(%s): REFUSING to plan rather than let MechJeb's "
                        "inherited time reference place the trim node"
                        % (exc,)))
                if confirmed:
                    op.make_nodes()
                    _stdout_sink(mlib.format_mission_log_line(
                        "Info", "ParkTrim",
                        "park round-out plan issued (circularize at apoapsis, "
                        "time reference READ BACK confirmed); ecc=%.5f "
                        "ap=%.0f pe=%.0f nodes=%d"
                        % (float(v.orbit.eccentricity),
                           float(v.orbit.apoapsis_altitude),
                           float(v.orbit.periapsis_altitude),
                           len(control.nodes))))
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "ParkTrim",
                    "park round-out operation_circularize.make_nodes failed: "
                    "%s" % (exc,)))
        elif kind == mlib.ACTION_MJ_PLAN_INTERPLANETARY_TRANSFER:
            # KRPC.MechJeb 0.8.1 maneuver_planner.operation_interplanetary_transfer
            # (pinned source ManeuverPlanner.cs:79 OperationInterplanetaryTransfer
            # KRPCProperty -> MuMech.OperationInterplanetaryTransfer; the only
            # surface is WaitForPhaseAngle, Maneuver/OperationInterplanetaryTransfer.cs).
            # WaitForPhaseAngle=True plans the ejection node at the next transfer
            # window (up to ~1 synodic ahead). Same throw/log/swallow contract as
            # operation_transfer: a no-window plan throws server-side, node_count
            # stays 0, and the machine's bounded re-plan owns the retry.
            try:
                op = self._mechjeb.maneuver_planner.operation_interplanetary_transfer
                # value=0.0 selects ASAP mode (WaitForPhaseAngle OFF) for the
                # PAD-ALIGN lanes, whose phase alignment already happened via
                # the pre-launch epoch jump; every other lane emits the action
                # with value=None and keeps the LIVE-PROVEN window wait.
                op.wait_for_phase_angle = not (action.value == 0.0)
                planned = op.make_nodes()
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Plan",
                    "operation_interplanetary_transfer.make_nodes failed: %s" % (exc,)))
            else:
                # OBSERVED PLAN DIAGNOSTIC (B15 flight-4, 2026-07-26). The first
                # three Eve flights were BLIND here: the machine saw only
                # node_count and node_dv, so a plan that ejected correctly but
                # was aimed NOWHERE NEAR the target read exactly like a good one,
                # and the failure only surfaced 11.8M game seconds later as a
                # coast-budget overrun with `nextBody` never once reading Eve.
                # This reads the plan's OWN patched-conic chain at plan time and
                # answers the only question that matters -- DOES THIS TRANSFER
                # REACH THE TARGET'S ORBIT AT ALL -- for the cost of a handful
                # of RPCs, once per plan attempt.
                #
                # The verdict is an ANNULUS OVERLAP, not a direction test: the
                # transfer leg reaches the target's orbit iff its own [pe, ap]
                # radius band overlaps the target's. That is one expression for
                # BOTH an outward (B7/Duna) and an inward (B15/Eve) transfer,
                # so it needs no notion of which way the craft is going.
                # Everything is read defensively -- a diagnostic must never
                # break a flight, so every failure degrades to a "?" and the
                # line still prints what it did manage to read.
                #
                # ITS OWN try/except, AND THE else: IS THE POINT (review
                # follow-up). This diagnostic is the ONE change on this action
                # that is NOT param-gated -- it runs on B7's plans too. Inside
                # `make_nodes()`'s try, a raise from the diagnostic's own
                # unguarded tail (the patches loop, the %-format, the sink)
                # would be reported as "make_nodes failed", i.e. a false
                # plan-FAILURE message on a plan that SUCCEEDED -- exactly the
                # misleading-message class this lane exists to remove. Split
                # out, a diagnostic fault names itself and the plan verdict
                # (node_count, which the diagnostic cannot touch) is untouched.
                try:
                    self._log_transfer_plan_diagnostic(sc, planned)
                except Exception as exc:
                    _stdout_sink(mlib.format_mission_log_line(
                        "Warn", "Plan",
                        "interplanetary plan diagnostic raised (%s: %s); the "
                        "PLAN ITSELF SUCCEEDED and is unaffected -- only this "
                        "observability line was lost"
                        % (type(exc).__name__, str(exc)[:160])))
        elif kind == mlib.ACTION_MJ_PLAN_COURSE_CORRECT:
            # KRPC.MechJeb 0.8.1: course-correct the existing target encounter to
            # the machine-chosen flyby periapsis (metres). Same throw/log/swallow
            # contract as the transfer plan; MechJeb transiently sees no encounter
            # right after a burn and the machine re-plans on its bounded cadence.
            # DV CAP (action.limit, m/s): a genuine course correction is a SMALL
            # tweak. The second live flight (2026-07-21) had MechJeb plan an
            # oversized "correction" (executing it re-shaped the transfer,
            # ap 11.4M -> 16.6M, and wedged the executor until the burn budget
            # flaked). An over-cap plan's nodes are removed here, so the machine
            # sees node_count stay 0 and PLAN-CORRECTION's bounded fall-through
            # coasts on the raw Hohmann intercept instead.
            search = getattr(action, "correction_search", None)
            if search is not None:
                # NODE SEARCH (correctionNodeSearch): MechJeb still plans first,
                # then its node is judged by KSP's own patched-conic prediction
                # and refined when it misses the periapsis window. Its own
                # method so the unarmed branch below stays byte-identical.
                # A fault mid-search removes every node: a half-written node
                # is not a plan, and node_count 0 routes to the bounded re-plan.
                try:
                    self._plan_course_correction_with_search(sc, v, action, search)
                except Exception as exc:
                    try:
                        v.control.remove_nodes()
                    except Exception:
                        pass
                    _stdout_sink(mlib.format_mission_log_line(
                        "Warn", "Plan",
                        "course-correction node search raised (%s: %s); every "
                        "node removed" % (type(exc).__name__, str(exc)[:160])))
                return
            try:
                op = self._mechjeb.maneuver_planner.operation_course_correction
                op.course_correct_final_pe_a = float(action.value)
                nodes = op.make_nodes()
                if nodes:
                    total_dv = 0.0
                    for n in nodes:
                        total_dv += abs(float(n.delta_v))
                    cap = float(action.limit) if action.limit else 0.0
                    # PURE decider (review SF-3): thresholds live in
                    # mlib.classify_correction_plan (unit-tested); this block
                    # only performs the verdict. NaN dv classifies over_cap
                    # (fail closed: an unquantifiable plan never flies).
                    verdict = mlib.classify_correction_plan(
                        total_dv, cap, NEGLIGIBLE_CORRECTION_DV)
                    if verdict == mlib.PLAN_OVER_CAP:
                        v.control.remove_nodes()
                        _stdout_sink(mlib.format_mission_log_line(
                            "Warn", "Plan",
                            "course-correction dv %.1f m/s exceeds cap %.1f; "
                            "plan removed (correction disqualified, coast will "
                            "fly the raw intercept)" % (total_dv, cap)))
                    elif verdict == mlib.PLAN_NEGLIGIBLE:
                        # A node smaller than the executor's own 1.0 m/s
                        # tolerance never engages (sixth live flight: execute
                        # issued, no warp, no burn); a sub-0.5 m/s residual is
                        # also within the flyby floor's margin. Skip the round.
                        v.control.remove_nodes()
                        _stdout_sink(mlib.format_mission_log_line(
                            "Info", "Plan",
                            "course-correction dv %.2f m/s is negligible "
                            "(< %.1f); plan removed (trajectory already good)"
                            % (total_dv, NEGLIGIBLE_CORRECTION_DV)))
                    else:
                        # classify=fly (design-live-observability 2b): the
                        # ACCEPTED verdict was the only silent disposition --
                        # log it so every classify outcome is a sparse event.
                        _stdout_sink(mlib.format_mission_log_line(
                            "Info", "Plan",
                            "course-correction dv %.2f m/s classified fly "
                            "(cap %.1f, floor %.1f); plan accepted"
                            % (total_dv, cap, NEGLIGIBLE_CORRECTION_DV)))
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Plan",
                    "operation_course_correction.make_nodes failed: %s" % (exc,)))
        elif kind == mlib.ACTION_ADD_MANEUVER_NODE:
            # PARENT-RELAY escape node (B5_ESCAPE). The ONE maneuver node this
            # runner authors WITHOUT MechJeb, and it exists because MechJeb's
            # own interplanetary planner REFUSES a moon-parked origin (see
            # mlib.B5_ESCAPE). Surface: kRPC CORE, not KRPC.MechJeb --
            # SpaceCenter.Control.add_node(ut, prograde=, normal=, radial=),
            # verified against the pinned 0.5.4 client (Control.AddNode returns
            # the created Node).
            #
            # PROGRADE ONLY. mlib computes a pure prograde dv and does NOT aim
            # the outgoing asymptote (escape_node_plan's docstring says why and
            # what it costs); passing a normal/radial component here would imply
            # an aiming capability that does not exist and would silently
            # diverge from the number the machine's own evidence rows report.
            #
            # SET-then-READ-BACK, the ACTION_MJ_PLAN_PARK_TRIM contract: the UT
            # and dv are read back off the created node and LOGGED, because a
            # node that landed somewhere other than where the machine computed
            # it is the one failure this action can have that node_count alone
            # cannot see. Same throw/log/swallow discipline as the PLAN_*
            # actions: a failure leaves node_count at 0 and the ESCAPE phase's
            # bounded re-plan cadence + its NAMED budget give-up own it.
            # ONE GUARD THAT THE PLAN_* ACTIONS DO NOT NEED, and it closes a
            # window unique to this one. The machine re-issues a plan only while
            # it BELIEVES node_count is 0, which is a reading up to one poll old;
            # `make_nodes` is safe under that lag because MechJeb replaces its
            # own plan, but `add_node` is PURELY ADDITIVE - a stale read would
            # stack a SECOND full escape burn. The existing stray-node cleanup at
            # the TRANSFER-BURN exit would abort it, but only after the executor
            # had a chance to fly it. Checking LIVE truth at the moment of the
            # call removes the window instead of surviving it.
            #
            # THE LABEL, and it is the ONLY thing B29's elliptical capture added
            # here: `action.text` names the phase authoring the node, defaulting
            # to "Escape". Every pre-B29 emission leaves `text` None and its three
            # log lines are byte-identical; the elliptical capture passes
            # "Capture" so a retrograde arrival node does not report itself as an
            # escape in the flight ledger. The ARITHMETIC and the stale-node guard
            # below are shared verbatim -- a capture node is the same additive
            # `add_node(ut, prograde=)` call with a NEGATIVE prograde.
            label = str(getattr(action, "text", None) or "Escape")
            noun = label.lower()
            try:
                if len(control.nodes) > 0:
                    _stdout_sink(mlib.format_mission_log_line(
                        "Warn", label,
                        "%s node add SKIPPED: %d node(s) already pending "
                        "(the machine's node_count read was stale; adding would "
                        "stack a second %s burn)"
                        % (noun, len(control.nodes), noun)))
                    return
                node_ut = float(action.node_ut)
                prograde = float(action.value)
                radial = getattr(action, "node_radial", None)
                if radial is None:
                    node = control.add_node(node_ut, prograde=prograde)
                else:
                    # AEROCAPTURE nodes (lane B17A) are the one two-component node
                    # this runner authors. mlib says which periapsis the orbit
                    # after it must have, so the sign KSP gives "radial" is
                    # settled by reading that back: the mirrored node is kept when
                    # it lands closer.
                    node = self._add_aimed_node(control, node_ut, prograde,
                                                float(radial),
                                                float(action.node_expect_pe))
                back_ut, back_dv = float("nan"), float("nan")
                try:
                    back_ut, back_dv = float(node.ut), float(node.prograde)
                except Exception:
                    pass  # the read-back is observability; the node still stands
                _stdout_sink(mlib.format_mission_log_line(
                    "Info", label,
                    "%s node added ut=%.3f prograde=%.2f m/s "
                    "(read back ut=%s prograde=%s); nodes=%d"
                    % (noun, node_ut, prograde, _fmt(back_ut), _fmt(back_dv),
                       len(control.nodes))))
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", label,
                    "%s node add failed (ut=%s prograde=%s): %s"
                    % (noun, action.node_ut, action.value, exc)))
        elif kind == mlib.ACTION_MJ_PLAN_CAPTURE:
            # ORBIT missions (B11/B12): plan the CAPTURE burn inside the target
            # SOI -- MechJeb's circularize operation aimed at the next PERIAPSIS.
            # Surface verified against the pinned KRPC.MechJeb source
            # (mods/KRPC.MechJeb/ManeuverPlanner.cs OperationCircularize
            # KRPCProperty -> Maneuver/OperationCircularize.cs, a TimedOperation
            # whose TimeSelector exposes TimeReference; the class doc says
            # verbatim "To match apoapsis to periapsis, set the time to
            # TimeReference.Periapsis"). The service generates snake_case python
            # attributes, so: op.time_selector.time_reference =
            # mech_jeb.TimeReference.periapsis.
            #
            # NO target altitude: the capture circularizes at WHATEVER arrival
            # periapsis the course-correction rounds produced, and the machine's
            # PARK window judges the result -- a tolerance, never a golden orbit.
            #
            # COMMANDED IS NOT OBSERVED (reviewer finding, 2026-07-25). The
            # earlier shape set time_reference inside its own try/except, LOGGED
            # a failure, and then called make_nodes() ANYWAY. That is not
            # defensive, it is dangerous: TimeSelector's setter THROWS
            # OperationException on a reference the operation does not allow
            # (pinned KRPC.MechJeb Maneuver/TimeSelector.cs:120-124), and the
            # backing currentTimeRef is SHARED, PERSISTED MechJeb state -- so a
            # refused set left whatever reference MechJeb had inherited from a
            # previous session or operation and planned a perfectly valid node
            # at an ARBITRARY UT, which the machine then accepted as a capture.
            # Exactly the commanded-vs-OBSERVED gap this branch already closed
            # for NodeExecutor.Enabled.
            #
            # So: SET, then READ BACK (the getter exists, TimeSelector.cs:114),
            # and plan ONLY on a reference that reads periapsis. A refusal
            # leaves node_count at 0, which routes to the machine's already
            # bounded PLAN-CAPTURE re-plan cadence and named flake -- the same
            # throw/log/swallow contract as every other plan action.
            try:
                op = self._mechjeb.maneuver_planner.operation_circularize
                want = self._mechjeb.TimeReference.periapsis
                confirmed = False
                try:
                    op.time_selector.time_reference = want
                    confirmed = (op.time_selector.time_reference == want)
                    if not confirmed:
                        _stdout_sink(mlib.format_mission_log_line(
                            "Warn", "Capture",
                            "circularize time-selector READ BACK as %r, not "
                            "periapsis: REFUSING to plan (MechJeb kept an "
                            "inherited time reference)"
                            % (op.time_selector.time_reference,)))
                except Exception as exc:
                    _stdout_sink(mlib.format_mission_log_line(
                        "Warn", "Capture",
                        "circularize time-selector periapsis retarget FAILED "
                        "(%s): REFUSING to plan rather than let MechJeb's "
                        "inherited time reference place the capture node"
                        % (exc,)))
                if confirmed:
                    op.make_nodes()
                    _stdout_sink(mlib.format_mission_log_line(
                        "Info", "Capture",
                        "capture plan issued (circularize at periapsis, time "
                        "reference READ BACK confirmed); nodes=%d"
                        % (len(control.nodes),)))
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Capture",
                    "operation_circularize.make_nodes failed: %s" % (exc,)))
        elif kind == mlib.ACTION_MJ_PLAN_MOON_RETURN:
            self._perform_plan_moon_return(action, control)
        elif kind == mlib.ACTION_MJ_LAND_UNTARGETED:
            self._perform_land_untargeted(action)
        elif kind == mlib.ACTION_MJ_STOP_LANDING:
            # Release MechJeb's LandingAutopilot. Idempotent by design (its own
            # FinalDescent step stops it on the touchdown frame), and swallowed
            # like every other MechJeb call: the machine's OBSERVED channel and
            # the landed-settle gate own the outcome, not this call returning.
            try:
                self._mechjeb.landing_autopilot.stop_landing()
                _stdout_sink(mlib.format_mission_log_line(
                    "Info", "Landing", "landing autopilot released "
                                       "(StopLanding)"))
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Landing", "stop_landing failed: %s" % (exc,)))
        elif kind == mlib.ACTION_MJ_EXECUTE_NODES:
            # Hand the planned node(s) to MechJeb's NodeExecutor with autowarp:
            # it rails-warps to each node and burns it (the warp guard permits
            # RAILS via allow_rails_warp). Guarded on node count like the B2
            # circularize case: ExecuteAllNodes on an empty list is a server-side
            # RPCError (first live B2 run 2026-07-20).
            # NOTE: no tolerance override -- the KRPC.MechJeb 0.8.1 wrapper
            # never initializes its Tolerance backing object (InitInstance
            # sets only leadTime, verified in the pinned source), so setting
            # it throws server-side and the executor keeps its 0.1 default.
            # TLI-scale nodes execute fine on the defaults (the far-node
            # autowarp branch carries them); corrections use the DIY burner.
            if len(control.nodes) > 0:
                ne = self._mechjeb.node_executor
                ne.autowarp = True
                ne.execute_all_nodes()
        elif kind == mlib.ACTION_SET_RAILS_WARP:
            # Non-blocking rails warp (operator design critique: warp changes
            # only when an action is imminent -- no more per-hop ramp sawtooth,
            # no blocking RPC to wedge under a dialog). The server clamps the
            # factor to the altitude-legal maximum; 0 = 1x. The machine now
            # pre-clamps via mlib.max_legal_rails_factor so the commanded
            # factor is achievable and escalates as the vessel climbs (KSP
            # never auto-raises a clamped rate).
            sc.rails_warp_factor = int(action.value)
        elif kind == mlib.ACTION_SET_PHYSICS_WARP:
            # Non-blocking PHYSICS warp (the correction-burn attitude flip
            # runs at 2x; the machine always drops to 0 before throttle-up).
            # kRPC clamps to [0, 3] (pinned 0.5.4 SpaceCenter.cs
            # PhysicsWarpFactor setter); precedent for flipping under mild
            # physics warp is MechJeb's own WarpToUT 2.0x physics cap
            # (decompiled 2.15.1 MechJebModuleWarpController).
            sc.physics_warp_factor = int(action.value)
        elif kind == mlib.ACTION_WARP_TO_UT:
            # Native fire-and-forget warp (Path A): the WarpService's
            # dedicated second connection blocks inside SpaceCenter.WarpTo on
            # a daemon thread; this primary connection keeps polling. An
            # active warp is cancelled + re-issued (retarget contract).
            self._ensure_warp_service().warp_to_ut(float(action.value), sc)
            self._warp_stall.reset()
        elif kind == mlib.ACTION_CANCEL_WARP:
            # Hard-cancel the native warp: drop the warp socket (server
            # discards the continuation next FixedUpdate) + zero both warp
            # factors from THIS primary connection. Idempotent when idle.
            #
            # THE FACTOR RESET IS UNCONDITIONAL, and it was not until
            # 2026-08-25. `self._warp` is created ONLY by ACTION_WARP_TO_UT
            # (`_ensure_warp_service`), so a mission that climbs the rails
            # ladder with ACTION_SET_RAILS_WARP but never issues a native
            # warp_to had NO warp service, and this whole handler was a no-op
            # that reset a stall counter. `m3_loop_arrival_dwell` is exactly
            # that mission - its legs are seam TimeJump epoch shifts by design
            # - and it is the first in the suite to pair SET_RAILS_WARP with
            # CANCEL_WARP without WARP_TO_UT, which is why a latent runner gap
            # surfaced on V24W's first flight and nowhere before. MEASURED,
            # run 2026-08-25_1415: all four issued cancels logged nothing, all
            # three "1x holds" ran their full 900 game-seconds at RAILSx10
            # (128 consecutive `warp=RAILSx10.000` telemetry frames per hold),
            # and the mission cost 455 wall seconds against the ~2,850 its own
            # spec sized. `SPEC.allow_rails_warp=True` on that lane, so the
            # residual rails state was tolerated and the run PASSed having
            # never once dwelled at 1x.
            #
            # Behaviour-preserving where a warp service DOES exist:
            # `WarpService.cancel` sets these same two properties to 0 on this
            # same primary connection, so the two are idempotent rather than
            # additive.
            if self._warp is not None:
                self._warp.cancel(sc)
            sc.rails_warp_factor = 0
            sc.physics_warp_factor = 0
            self._warp_stall.reset()
        elif kind == mlib.ACTION_CAMERA_SET_MAP:
            # V1 map-dwell camera staging: switch the game camera to MAP view
            # (kRPC SpaceCenter.Camera.Mode, pinned 0.5.4 -- the map camera is
            # scriptable exactly like the flight camera). COMMANDED only: the
            # machine gates on the OBSERVED snapshot.camera_mode readback
            # (read_camera=True), never on this assignment having run.
            sc.camera.mode = sc.CameraMode.map
        elif kind == mlib.ACTION_CAMERA_FOCUS_BODY:
            # Focus the map camera on a named body. In map mode
            # focussed_body drives which object the camera orbits; the body
            # dict lookup raises loudly on a bad name (a spec typo must be a
            # diagnosable fault, not a silently un-aimed dwell).
            sc.camera.focussed_body = sc.bodies[str(action.text)]
        elif kind == mlib.ACTION_CAMERA_SET_POSE:
            # Deterministic pitch / heading / distance, clamped to the
            # camera's own live min/max bounds (kRPC exposes them; writing
            # outside the bounds is a server-side error, and the bounds are
            # mode- and focus-dependent so a spec value cannot pre-clamp).
            pitch, heading, distance = action.camera_pose
            cam = sc.camera
            try:
                pitch = max(float(cam.min_pitch),
                            min(float(cam.max_pitch), float(pitch)))
            except Exception:
                pitch = float(pitch)
            cam.pitch = float(pitch)
            cam.heading = float(heading)
            try:
                distance = max(float(cam.min_distance),
                               min(float(cam.max_distance), float(distance)))
            except Exception:
                distance = float(distance)
            cam.distance = float(distance)
        elif kind == mlib.ACTION_AP_POINT_NODE:
            # DIY correction burner (live finding 8): point kRPC's NATIVE
            # AutoPilot along the first node's burn vector. Node.ReferenceFrame's
            # y-axis IS the burn vector (pinned kRPC source); same heavy-stack
            # deceleration tuning as the B4 retro flip.
            # (perform's OWN control local, NOT read_snapshot's cached
            # control_handle -- that local lives in a different method; the
            # twentieth flight died on exactly that NameError at
            # CORRECTION-BURN entry.)
            nodes = control.nodes
            if len(nodes) > 0:
                # Release MechJeb's throttle hold FIRST (eleventh live flight,
                # via the new thr= readback: after the TLI executor runs,
                # set_throttle commands read back 0.000 -- MechJeb's thrust
                # controller keeps zeroing the throttle until the executor's
                # full abort teardown runs). This mirrors B4's proven
                # AP_POINT_RETROGRADE pattern, whose SET_THROTTLE always
                # worked because it aborts the executor before engaging the
                # native AP. Executor re-use poisoning is moot: corrections
                # never touch the executor again.
                if self._mechjeb is not None:
                    # LOUD abort (thirteenth flight: corrections still zero-
                    # thrust + 0.07 deg/s crawl -- something retains vessel
                    # control; a silently-failed abort would explain it, so
                    # log the outcome + the executor's enabled state).
                    try:
                        self._mechjeb.node_executor.abort()
                        _stdout_sink(mlib.format_mission_log_line(
                            "Info", "Point", "executor abort ok; enabled=%s"
                            % (self._mechjeb.node_executor.enabled,)))
                    except Exception as exc:
                        _stdout_sink(mlib.format_mission_log_line(
                            "Warn", "Point", "executor abort FAILED: %s" % (exc,)))
                # SAS/RCS off before engaging the kRPC AP (standard practice;
                # a stock SAS hold left on by MechJeb's teardown would cancel
                # most of the wheel torque = exactly the measured 0.07 deg/s
                # crawl that survived every AP-tuning change).
                try:
                    v.control.sas = False
                    v.control.rcs = False
                except Exception:
                    pass
                # SmartASS OFF: force-release MechJeb's ATTITUDE controller
                # (the crawl + throttle hold survived the executor abort AND
                # sas=False on the fourteenth flight -- MechJeb's attitude
                # module is the remaining candidate holder, and Smart A.S.S.
                # Off is its exposed release lever; pinned-source verified
                # SmartASSAutopilotMode.Off + Update(false)).
                try:
                    sa = self._mechjeb.smart_ass
                    sa.autopilot_mode = self._mechjeb.SmartASSAutopilotMode.off
                    sa.update(False)
                    _stdout_sink(mlib.format_mission_log_line(
                        "Info", "Point", "smart-ass forced OFF"))
                except Exception as exc:
                    _stdout_sink(mlib.format_mission_log_line(
                        "Warn", "Point", "smart-ass OFF failed: %s" % (exc,)))
                ap = v.auto_pilot
                ap.reference_frame = nodes[0].reference_frame
                ap.target_direction = (0.0, 1.0, 0.0)
                # deceleration_time (15,15,15), the B4-PROVEN tuning. Finding
                # 9(c) had this BACKWARDS: on a low-torque craft this window
                # RAISES the angular-velocity cap (the AP permits spin it can
                # stop within the window; omega_max ~ alpha * window). With
                # the override removed the twelfth flight crawled at
                # ~0.05 deg/s under kRPC's default ~0.5 s stopping profile;
                # B4's measured 0.5 deg/s flip runs (15,15,15). Operator
                # observed the 1x multi-hour coast live and flagged it.
                try:
                    ap.deceleration_time = (15.0, 15.0, 15.0)
                except Exception:
                    pass  # best-effort; the give-up bound owns a slow flip
                ap.engage()
        elif kind == mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES:
            # B5 burn-exit cleanup: remove every remaining node, so the coast
            # hops are not suppressed by node_count > 0 and no unwanted burn
            # ever flies. Deliberately NO node_executor.abort() call: MechJeb's
            # executor aborts ITSELF on the next physics frame once the node
            # list is empty (decompiled 2.15.1 OnFixedUpdate: !_hasNodes ->
            # Abort()), and an EXTERNAL Abort() is the prime suspect for the
            # poisoned re-engage observed on flights 6-7 (every fresh
            # ExecuteAllNodes works; every post-external-abort one never
            # starts). Letting MechJeb run its own abort path keeps its
            # attitude/thrust user bookkeeping consistent.
            v.control.remove_nodes()
        # --- B-DOCK actions (design section 5.1). Handle-based selection (P9):
        # never name/pid; the runner resolves each intent against a captured kRPC
        # object handle. All best-effort + try/excepted where a live surface may
        # be absent; the machine's bounded give-ups own a non-advancing outcome.
        elif kind == mlib.ACTION_CAPTURE_STATION:
            # Capture the Station handle (P9/Q4) while it IS the active vessel: the
            # vessel, its top docking port, and its per-resource station-side tanks.
            # ANSWER to P9 (flight-13): the VESSEL handle survives the later
            # launch_vessel FLIGHT reload (kRPC keys it by the vessel id, stable
            # on-rails), but the PART handles (port + tanks) do NOT -- the reload
            # destroys/recreates every Part object, so a captured Part proxy resolves
            # to a destroyed part server-side. The port + tanks are therefore
            # captured only as LAST-RESORT fallbacks; SET_TARGET_DOCKING_PORT,
            # _read_docking_state, and the transfer all RE-RESOLVE the parts LIVE.
            self._station_vessel = v
            try:
                ports = v.parts.docking_ports
                self._station_port = ports[0] if ports else None
            except Exception:
                self._station_port = None
            self._station_tanks = {}
            for res in ("LiquidFuel", "MonoPropellant"):
                part = self._find_tank_with_resource(v, res)
                if part is not None:
                    self._station_tanks[res] = part
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Capture",
                "captured station handle port=%s tanks=%s"
                % (self._station_port is not None, sorted(self._station_tanks.keys()))))
        # --- B-DOCK-2 vessel handles (mlib ACTION_CAPTURE_HOME_VESSEL et al.). A
        # VESSEL handle survives an in-bubble switch (kRPC keys it by vessel id);
        # every call is best-effort and logged, so a dead handle degrades the
        # background half instead of raising out of perform().
        elif kind == mlib.ACTION_CAPTURE_HOME_VESSEL:
            self._home_vessel = v
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Capture", "captured home vessel name=%r"
                % (self._safe_vessel_name(v),)))
        elif kind == mlib.ACTION_CAPTURE_BG_SUBJECT:
            self._bg_subject = v
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Capture", "captured background subject name=%r"
                % (self._safe_vessel_name(v),)))
        elif kind == mlib.ACTION_SWITCH_TO_HOME_VESSEL:
            if self._home_vessel is None:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Switch", "switch_to_home_vessel: no captured home handle"))
            else:
                try:
                    sc.active_vessel = self._home_vessel
                    _stdout_sink(mlib.format_mission_log_line(
                        "Info", "Switch", "switched active vessel to home name=%r"
                        % (self._safe_vessel_name(self._home_vessel),)))
                except Exception as exc:  # noqa: BLE001
                    _stdout_sink(mlib.format_mission_log_line(
                        "Warn", "Switch", "switch_to_home_vessel failed: %s: %s"
                        % (type(exc).__name__, str(exc)[:160])))
        elif kind == mlib.ACTION_SWITCH_TO_NEAREST_NAMED_VESSEL:
            self._switch_to_nearest_named_vessel(sc, v, str(action.text or ""))
        elif kind == mlib.ACTION_TARGET_NEAREST_NAMED_VESSEL:
            self._target_nearest_named_vessel(sc, v, str(action.text or ""))
        elif kind == mlib.ACTION_SWITCH_TO_NEAREST_OTHER_VESSEL:
            self._switch_to_nearest_other_vessel(sc, v, str(action.text or ""))
        elif kind == mlib.ACTION_SWITCH_TO_EVA_KERBAL:
            self._switch_to_eva_kerbal(sc, v, str(action.text or ""))
        elif kind == mlib.ACTION_CONTROL_FROM_DOCKING_PORT:
            self._control_from_docking_port(v)
        elif kind == mlib.ACTION_BG_SUBJECT_SET_ENGINES_ACTIVE:
            want = bool(action.value)
            set_count = 0
            if self._bg_subject is None:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "BgSubject", "bg_subject_set_engines_active: no captured subject"))
            else:
                try:
                    engines = list(self._bg_subject.parts.engines)
                except Exception as exc:  # noqa: BLE001
                    engines = []
                    _stdout_sink(mlib.format_mission_log_line(
                        "Warn", "BgSubject", "engine list read failed: %s: %s"
                        % (type(exc).__name__, str(exc)[:160])))
                for p in engines:
                    try:
                        p.active = want
                        set_count += 1
                    except Exception:
                        continue
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "BgSubject", "set active=%s on %d background-subject engine(s)"
                % (want, set_count)))
        # The five mlib.VESSEL_FREE_ACTION_KINDS never reach this chain: they are
        # dispatched at the TOP of perform(), above the active-vessel resolve.
        elif kind == mlib.ACTION_SET_TARGET_VESSEL:
            if self._station_vessel is not None:
                sc.target_vessel = self._station_vessel
            else:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Target", "set_target_vessel: no captured station handle"))
        elif kind == mlib.ACTION_SET_TARGET_DOCKING_PORT:
            if action.value:
                self._read_target_port_on = True
            self._set_target_docking_port_live(sc)
            self._capture_dock_side_parts(sc, v)
        elif kind == mlib.ACTION_MJ_ENABLE_RENDEZVOUS:
            rv = self._mechjeb.rendezvous_autopilot
            if action.value is not None:
                rv.desired_distance = float(action.value)
            if action.limit is not None:
                rv.max_phasing_orbits = float(action.limit)
            # Force node-executor autowarp ON at rendezvous enable (flight 12):
            # the rendezvous AP consults the shared executor's autowarp for its
            # between-burn / phasing-wait warping, and we only ever set it
            # inside OTHER actions - so whether a rendezvous warped was luck.
            # Flight 12 ran its entire phasing wait at 1x (game ut == wall
            # second-for-second, warpMode NONE) and ate the whole mission
            # budget; flight 11 with identical machine code happened to warp.
            try:
                self._mechjeb.node_executor.autowarp = True
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Rendezvous", "autowarp set failed: %s" % (exc,)))
            rv.enabled = True
        elif kind == mlib.ACTION_MJ_DISABLE_RENDEZVOUS:
            # RENDEZVOUS NODE GUARD: stop the AP re-planning (its
            # OnModuleDisabled aborts the executor). Logged, never raised.
            try:
                self._mechjeb.rendezvous_autopilot.enabled = False
                _stdout_sink(mlib.format_mission_log_line(
                    "Info", "Rendezvous", "rendezvous AP disabled (%s)"
                    % (getattr(action, "text", None) or "no reason")))
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Rendezvous", "rendezvous AP disable failed: %s" % (exc,)))
        elif kind == mlib.ACTION_MJ_KILL_REL_VEL:
            # Belt+braces to the rendezvous AP's own terminal match: plan +
            # execute a kill-relative-velocity node. Throw/log/swallow (a
            # no-target plan throws server-side; the machine's match-velocity gate
            # owns the outcome).
            #
            # Flight 5 sat ~4300 s in MATCH-VELOCITY: operation_kill_rel_vel is a
            # TimedOperation whose DEFAULT time selector is closest approach, which
            # -- after the rendezvous AP has already delivered us to ~approach
            # distance -- can land the node nearly a full orbit ahead. (a) clear
            # any stale node first (a re-issue must not stack nodes), then (b) point
            # the op at XFromNow + ~15 s lead so the burn is imminent.
            try:
                control.remove_nodes()
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Match",
                    "remove_nodes before kill-rel-vel failed: %s" % (exc,)))
            try:
                op = self._mechjeb.maneuver_planner.operation_kill_rel_vel
                # The KRPC.MechJeb service generates snake_case python attributes
                # from the C# KRPCProperty names: TimedOperation.TimeSelector ->
                # op.time_selector; TimeSelector.TimeReference / .LeadTime ->
                # .time_reference / .lead_time; the MechJeb-service enum value
                # XFromNow -> mech_jeb.TimeReference.x_from_now. Defensive: fall
                # back to the default selector on any AttributeError (an API-shape
                # drift must not stop the node from planning).
                try:
                    ts = op.time_selector
                    ts.time_reference = self._mechjeb.TimeReference.x_from_now
                    ts.lead_time = 15.0
                except Exception as exc:
                    _stdout_sink(mlib.format_mission_log_line(
                        "Warn", "Match",
                        "kill-rel-vel time-selector default kept (retarget failed: %s)"
                        % (exc,)))
                op.make_nodes()
                if len(control.nodes) > 0:
                    ne = self._mechjeb.node_executor
                    ne.autowarp = True
                    ne.execute_all_nodes()
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Match", "operation_kill_rel_vel failed: %s" % (exc,)))
        elif kind == mlib.ACTION_MJ_ENABLE_DOCKING:
            dk = self._mechjeb.docking_autopilot
            if action.value is not None:
                dk.speed_limit = float(action.value)
            dk.enabled = True
        elif kind == mlib.ACTION_MJ_SET_DOCKING_SPEED:
            # Unguarded like the enable: a speed that did not drop would dock at the
            # far-leg speed, so the mission must fail instead.
            self._mechjeb.docking_autopilot.speed_limit = float(action.value)
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Dock", "docking speed_limit=%.2f m/s for the final approach"
                % float(action.value)))
        elif kind == mlib.ACTION_MJ_SET_NODE_AUTOWARP:
            # The rendezvous node-wait hold (mlib RENDEZVOUS NODE WAITS): off
            # while the machine rails-warps toward the node itself, so the
            # executor's StateWarpAlign stops calling MinimumWarp; back on at
            # 1x. Nothing else on the executor is touched (its node, mode and
            # users stay as the rendezvous AP left them).
            try:
                self._mechjeb.node_executor.autowarp = bool(action.value)
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Rendezvous", "node executor autowarp=%s failed: %s"
                    % (bool(action.value), exc)))
        elif kind == mlib.ACTION_MJ_DISABLE_DOCKING:
            try:
                self._mechjeb.docking_autopilot.enabled = False
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Dock", "disable docking AP failed: %s" % (exc,)))
        elif kind == mlib.ACTION_MJ_ABORT_NODE_EXEC:
            # Flight-8 prox-ops rule: no pending maneuver execution may survive
            # into terminal approach. MATCH-VELOCITY can complete in ~0.5 s (rel-
            # speed already under the floor) with the kill-rel-vel node still
            # PENDING in the executor with autowarp=True; that node then rails-
            # warps to ~92 m, packing clears the docking-port target, and the
            # docking AP NREs forever. Abort the executor + clear the nodes BEFORE
            # DOCK enables the docking AP. Best-effort (Warn-and-continue).
            try:
                self._mechjeb.node_executor.abort()
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Dock", "node_executor.abort() failed: %s" % (exc,)))
            try:
                control.remove_nodes()
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Dock", "remove_nodes at DOCK entry failed: %s" % (exc,)))
        elif kind == mlib.ACTION_SET_SAS and action.value is not None \
                and float(action.value) == 0.0:
            # SAS OFF (station_pair_dock's phasing burns, before the kRPC AutoPilot).
            try:
                control.sas = False
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Attitude", "set sas=False failed: %s" % (exc,)))
        elif kind == mlib.ACTION_SET_SAS:
            # Flight-10 tumble fix: hold attitude after a stage separation / before
            # the docking AP takes over. control.sas is the primary; sas_mode is a
            # separate best-effort (a craft with no stability-assist availability
            # must still get SAS on).
            try:
                control.sas = True
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Attitude", "set sas=True failed: %s" % (exc,)))
            try:
                control.sas_mode = sc.SASMode.stability_assist
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Attitude",
                    "set sas_mode=stability_assist failed: %s" % (exc,)))
        elif kind == mlib.ACTION_SET_TRANSLATION:
            self._perform_set_translation(control, action.translation)
        elif kind == mlib.ACTION_SAS_TARGET:
            # SAS on, then Target mode (a fixture's full-SAS-in-sandbox switch makes
            # every mode available to a probe core). Each half best-effort and logged.
            try:
                control.sas = True
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Attitude", "set sas=True failed: %s" % (exc,)))
            try:
                control.sas_mode = sc.SASMode.target
                _stdout_sink(mlib.format_mission_log_line(
                    "Info", "Attitude", "sas_mode=target"))
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Attitude", "set sas_mode=target failed: %s" % (exc,)))
        elif kind == mlib.ACTION_TRIGGER_PART_EVENT:
            self._trigger_part_event(v, str(action.text or ""))
        elif kind == mlib.ACTION_SET_RCS:
            on = bool(action.value) if action.value is not None else True
            try:
                control.rcs = on
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Attitude", "set rcs=%s failed: %s" % (on, exc)))
        elif kind == mlib.ACTION_RUN_SCIENCE_EXPERIMENTS:
            # text = the staged-science name filter ("a,b"), or None for every module.
            self._perform_run_science(v, action.text)
        elif kind == mlib.ACTION_TRANSMIT_SCIENCE:
            # value = the run-wide transmit cap, or None for every module.
            self._perform_transmit_science(v, action.value)
        elif kind == mlib.ACTION_RECOVER_VESSEL:
            self._perform_recover_vessel(v)
        elif kind == mlib.ACTION_RECOVER_NAMED_VESSEL:
            self._perform_recover_named_vessel(sc, str(action.text or ""))
        elif kind == mlib.ACTION_START_RESOURCE_TRANSFER:
            self._start_resource_transfer(sc, v, action)
        elif kind == mlib.ACTION_UNDOCK:
            # Resolve the DOCKED port LIVE from the merged active vessel
            # (flight 15: the captured pre-reload handle answered "The docking
            # port is not docked" - the stale-part-handle family, same as the
            # flight-13 targeting fix). Post-dock the active vessel carries
            # BOTH mated ports; undock whichever reports docked, captured
            # handle as last resort.
            undocked = False
            try:
                for port in v.parts.docking_ports:
                    try:
                        st_name = getattr(port.state, "name", "") or ""
                        if str(st_name).lower() == "docked":
                            port.undock()
                            undocked = True
                            _stdout_sink(mlib.format_mission_log_line(
                                "Info", "Undock", "undocked live-resolved port"))
                            break
                    except Exception as exc:
                        _stdout_sink(mlib.format_mission_log_line(
                            "Warn", "Undock",
                            "live port undock candidate failed: %s" % (exc,)))
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Undock", "live port enumeration failed: %s" % (exc,)))
            if not undocked and self._station_port is not None:
                try:
                    self._station_port.undock()
                    _stdout_sink(mlib.format_mission_log_line(
                        "Info", "Undock", "undocked via captured handle"))
                except Exception as exc:
                    _stdout_sink(mlib.format_mission_log_line(
                        "Warn", "Undock", "port.undock() failed: %s" % (exc,)))
            elif not undocked and self._station_port is None:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Undock", "undock: no docked port resolved"))
        else:
            raise ValueError("unknown action kind: %r" % (kind,))

    # ---- Klaw lanes (ast_klaw_grab) ----

    def _read_klaw_target(self, sc, v, body):
        """(rel_position, rel_velocity) of the captured target (``_station_vessel``,
        set by ACTION_TARGET_NEAREST_NAMED_VESSEL) for mlib.klaw_translation: the
        position in the active vessel's reference frame, and the target's velocity
        minus the vessel's, both read in the body's NON-ROTATING frame and rotated
        into the vessel's axes (transform_direction keeps the length). NaN triples
        when no target is captured or a read raises (the rock's own vessel is gone
        once the Klaw merges it); a raise is named once per run."""
        tv = self._station_vessel
        if tv is None:
            return mlib.NAN3, mlib.NAN3
        try:
            pos = tuple(float(c) for c in tv.position(v.reference_frame))
            nrf = body.non_rotating_reference_frame
            tvel = tv.velocity(nrf)
            vvel = v.velocity(nrf)
            rel = (tvel[0] - vvel[0], tvel[1] - vvel[1], tvel[2] - vvel[2])
            relv = tuple(float(c) for c in sc.transform_direction(rel, nrf,
                                                                  v.reference_frame))
            return pos, relv
        except Exception as exc:  # noqa: BLE001
            if not self._warned_klaw_read:
                self._warned_klaw_read = True
                _stdout_sink(mlib.format_mission_log_line(
                    "Info", "Klaw",
                    "target relative state unreadable (%s: %s); NaN until a target "
                    "reads again (expected once the rock merges into the probe). "
                    "Logged once per run." % (type(exc).__name__, str(exc)[:120])))
            return mlib.NAN3, mlib.NAN3

    @staticmethod
    def _perform_set_translation(control, translation) -> None:
        """control.right / forward / up = the (right, forward, up) triple, each
        clamped to [-1, 1]; None or a malformed triple zeroes all three."""
        r = f = u = 0.0
        try:
            if translation is not None and len(translation) == 3:
                r, f, u = (max(-1.0, min(1.0, float(c))) for c in translation)
        except (TypeError, ValueError):
            r = f = u = 0.0
        try:
            control.right = r
            control.forward = f
            control.up = u
        except Exception as exc:  # noqa: BLE001
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Klaw", "set translation (%.2f, %.2f, %.2f) failed: %s"
                % (r, f, u, exc)))

    def _trigger_part_event(self, v, spec_text: str) -> None:
        """Fire one part-module event on the ACTIVE vessel by GUI name
        (mlib.parse_part_event_spec / pick_part_event). Never raises: a miss is a
        Warn listing every module's events on the named parts, and the machine's
        own give-up (no capture / no release observed) names the consequence."""
        spec = mlib.parse_part_event_spec(spec_text)
        if spec is None:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "PartEvent", "malformed part-event spec %r" % (spec_text,)))
            return
        part_name, module_name, wanted = spec
        offered = []
        try:
            parts = list(v.parts.with_name(part_name))
        except Exception as exc:  # noqa: BLE001
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "PartEvent", "parts.with_name(%r) failed: %s" % (part_name, exc)))
            return
        for p in parts:
            try:
                modules = list(p.modules)
            except Exception:  # noqa: BLE001
                continue
            for m in modules:
                try:
                    mname = str(m.name)
                    if module_name and mname != module_name:
                        continue
                    events = list(m.events)
                except Exception:  # noqa: BLE001
                    continue
                offered.append("%s:[%s]" % (mname, ", ".join(str(e) for e in events)))
                pick = mlib.pick_part_event(events, wanted)
                if pick is None:
                    continue
                try:
                    m.trigger_event(pick)
                    _stdout_sink(mlib.format_mission_log_line(
                        "Info", "PartEvent", "fired %r on %s/%s (asked %r)"
                        % (pick, part_name, mname, wanted)))
                except Exception as exc:  # noqa: BLE001
                    _stdout_sink(mlib.format_mission_log_line(
                        "Warn", "PartEvent", "trigger_event(%r) on %s/%s failed: %s"
                        % (pick, part_name, mname, exc)))
                return
        _stdout_sink(mlib.format_mission_log_line(
            "Warn", "PartEvent", "no event matching %r on %d part(s) named %r%s; offered: %s"
            % (wanted, len(parts), part_name,
               (" module %r" % module_name) if module_name else "",
               "; ".join(offered) or "(none)")))

    # ---- Career science / recovery helpers (science_bench_recover lane) ----
    #
    # The three verbs and the two read families. Every one of them is written to
    # NEVER RAISE out of `perform` / `read_snapshot`: the fly loop does not wrap
    # `control.perform`, so a throw there ends the mission as MISSION-ERROR
    # instead of as the named outcome the pure machine already has a terminal
    # for. What the runner owes the machine is an honest OBSERVATION, not an
    # exception.

    def _iter_experiments(self, vessel):
        """The active vessel's experiment modules, or [] when the surface is
        unreachable. One RPC (Parts.Experiments); the caller pays the per-module
        reads."""
        try:
            return list(vessel.parts.experiments or [])
        except Exception:
            return []

    def _read_science_channels(self, vessel):
        """(experimentCount, dataCount, availableCount) for the active vessel, or
        the UNREAD sentinel triple when the enumeration itself failed.

        THE UNREAD-vs-ZERO SPLIT IS THE POINT. A successful enumeration that
        found no experiments returns (0, 0, 0) - a real fact about the craft,
        which the machine names `no-experiments-aboard` within two polls. A
        FAILED enumeration returns (-1, -1, -1), which the machine names
        `science-channel-dark` and FLAKES (retryable). Collapsing the two would
        file a fixture fault as a channel fault, or worse, the reverse.

        Per-module read faults are absorbed into the counts rather than
        propagated: a single module that refuses to answer must not blind the
        whole sweep."""
        # ENUMERATE EXACTLY ONCE, inside this function's own try/except.
        #
        # An earlier revision called the swallowing `_iter_experiments` helper and
        # then RE-PROBED `vessel.parts.experiments` to tell "empty" from
        # "unreadable", discarding the re-probe's result. That turned a single
        # TRANSIENT enumeration fault into a fabricated OBSERVED zero: the first
        # read raised and was swallowed to [], the re-probe succeeded (possibly
        # returning a full list), and the function reported (0, 0, 0) for a craft
        # that has experiments. Two such polls complete the debounce and condemn
        # `no-experiments-aboard` - a NON-RETRYABLE ASSERT-FAIL manufactured out of
        # a retryable channel fault, which is the exact inversion the
        # UNREAD-vs-zero split exists to prevent. Reading once and counting
        # whatever THAT read returned removes the window entirely.
        try:
            experiments = list(vessel.parts.experiments or [])
        except Exception as exc:
            if not self._warned_science_read:
                self._warned_science_read = True
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Science",
                    "experiment enumeration UNREADABLE (%s: %s); the three "
                    "science count channels degrade to the -1 UNREAD "
                    "sentinel, which fails every collect gate CLOSED and "
                    "will flake the mission `science-channel-dark`. Logged "
                    "once per run." % (type(exc).__name__, str(exc)[:160])))
            return (mlib.SCIENCE_COUNT_UNREAD, mlib.SCIENCE_COUNT_UNREAD,
                    mlib.SCIENCE_COUNT_UNREAD)
        if not experiments:
            return 0, 0, 0
        data = 0
        available = 0
        for exp in experiments:
            try:
                if bool(exp.has_data):
                    data += 1
            except Exception:
                pass
            try:
                if bool(exp.available):
                    available += 1
            except Exception:
                pass
        return len(experiments), data, available

    def _read_vessel_recoverable(self, vessel) -> int:
        """kRPC Vessel.Recoverable as the tri-state the machine reads: 1 / 0 /
        -1 UNREAD. Read EVERY poll while the lane is armed, because the RECOVER
        phase refuses to ask until it has OBSERVED a true reading - kRPC's
        Recover() throws on a non-recoverable vessel."""
        try:
            return mlib.RECOVERABLE_YES if bool(vessel.recoverable) else mlib.RECOVERABLE_NO
        except Exception:
            return mlib.RECOVERABLE_UNREAD

    def _read_warp_policy_inputs(self, vessel, body):
        """``(vessel_mass kg, atmosphere_depth m, surface_gravity m/s^2)`` for
        the mission warp policy. The two body constants come from the GAME's
        CelestialBody (not a committed table) and are cached per body name, so
        a steady poll costs one RPC (the mass) plus the name read. Any failure
        degrades that value to NaN, which every policy decision treats as
        "do not warp"; a failure is logged once per channel per run."""
        mass = float("nan")
        try:
            mass = float(vessel.mass)
        except Exception as exc:
            self._warp_input_fail_once("mass", exc)
        atmo = float("nan")
        gravity = float("nan")
        try:
            name = str(body.name)
            cached = self._body_constants.get(name)
            if cached is None:
                depth = (float(body.atmosphere_depth)
                         if bool(body.has_atmosphere) else 0.0)
                cached = (depth, float(body.surface_gravity))
                self._body_constants[name] = cached
            atmo, gravity = cached
        except Exception as exc:
            self._warp_input_fail_once("body", exc)
        return mass, atmo, gravity

    def _warp_input_fail_once(self, channel: str, exc: Exception) -> None:
        if channel in self._warp_input_failed:
            return
        self._warp_input_failed.add(channel)
        _stdout_sink(mlib.format_mission_log_line(
            "Warn", "Warp",
            "warp-policy input %s UNREADABLE (%s: %s); it reads NaN and every "
            "warp decision that needs it fails closed to 1x. Logged once per "
            "run." % (channel, type(exc).__name__, str(exc)[:160])))

    def _read_career_pools(self, sc):
        """(funds, science) from SpaceCenter.Funds / .Science; an unreadable pool
        reads NaN.

        Read from the SPACE CENTER handle, never from the vessel, which is what
        lets the vessel-lost path carry them - and that path is the only one on
        which the recovery terminal is observable at all.

        THE TWO POOLS ARE READ INDEPENDENTLY. Funds raises outside CAREER, while
        Science is readable in both CAREER and SCIENCE games; reading them in one
        try made a Science game read NaN science too, which left the whole
        science lane dark there. Each NaN is the honest answer for its own pool
        (a funds credit is not a thing a SCIENCE save has) and the machine names
        a dark pool `career-pool-channel-dark` only where it gates on it."""
        funds = self._read_one_career_pool(sc, "funds")
        science = self._read_one_career_pool(sc, "science")
        return funds, science

    def _read_one_career_pool(self, sc, pool: str) -> float:
        """One pool's reading, or NaN with a once-per-run Warn for that pool."""
        try:
            return float(getattr(sc, pool))
        except Exception as exc:
            latch = "_warned_career_%s_read" % (pool,)
            if not getattr(self, latch):
                setattr(self, latch, True)
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Science",
                    "career %s pool UNREADABLE (%s: %s); career_%s degrades to the "
                    "NaN UNREAD sentinel, which fails every gate that measures this "
                    "pool CLOSED. A save whose game mode has no %s pool reads "
                    "exactly like this. Logged once per run."
                    % (pool, type(exc).__name__, str(exc)[:160], pool, pool)))
            return float("nan")

    def _perform_run_science(self, vessel, names=None) -> None:
        """Run every experiment that is Available, not Inoperable and not already
        holding data. Idempotent by that skip, which is what makes the machine's
        bounded re-emit safe. Per-module faults are one Warn each, never a raise:
        the OBSERVED science_data_count owns the outcome.

        ``names`` (the action's text, comma-separated experiment names such as
        "mysteryGoo,crewReport") narrows the sweep to one eligible module per
        listed name, in kRPC's enumeration order; a module holding data never
        counts, so a re-emit runs only what is still missing. None or empty =
        every eligible module."""
        wanted = [n.strip() for n in str(names or "").split(",") if n.strip()]
        filtered = bool(wanted)
        ran = 0
        skipped = 0
        failed = 0
        for exp in self._iter_experiments(vessel):
            try:
                if bool(exp.has_data) or bool(exp.inoperable) or not bool(exp.available):
                    skipped += 1
                    continue
                if filtered:
                    name = str(exp.name)
                    if name not in wanted:
                        skipped += 1
                        continue
                    wanted.remove(name)
                exp.run()
                ran += 1
            except Exception as exc:
                failed += 1
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Science", "experiment run failed: %s: %s"
                    % (type(exc).__name__, str(exc)[:120])))
        line = "run_science_experiments ran=%d skipped=%d failed=%d" % (ran, skipped, failed)
        if names:
            line += " names=%s unmatched=%s" % (names, ",".join(wanted) or "-")
        _stdout_sink(mlib.format_mission_log_line("Info", "Science", line))

    def _perform_transmit_science(self, vessel, max_total=None) -> None:
        """Transmit the stored data of every experiment that reads HasData.
        Same swallow-per-module discipline; the OBSERVED career science pool owns
        the outcome, because this call succeeds on a craft with no antenna, no
        ElectricCharge or no connection and credits nothing.

        ``max_total`` (the TRANSMIT action's ``value``, None = no cap) bounds the
        sends over the WHOLE RUN, counted in ``_transmit_sent_total``: this call
        sends at most ``max_total`` minus what earlier calls sent, walking the
        experiments in kRPC's enumeration order (the vessel's part order, stable
        for one craft), so which modules keep their data is deterministic. Only a
        transmit() that RETURNED counts as sent; one that raised can be retried by
        a re-emit."""
        cap = None
        if max_total is not None:
            try:
                cap = max(0, int(max_total))
            except (TypeError, ValueError):
                cap = 0
        sent = 0
        skipped = 0
        failed = 0
        capped = 0
        for exp in self._iter_experiments(vessel):
            try:
                if not bool(exp.has_data):
                    skipped += 1
                    continue
                if cap is not None and self._transmit_sent_total >= cap:
                    capped += 1
                    continue
                exp.transmit()
                sent += 1
                self._transmit_sent_total += 1
            except Exception as exc:
                failed += 1
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Science", "experiment transmit failed: %s: %s"
                    % (type(exc).__name__, str(exc)[:120])))
        line = "transmit_science sent=%d skipped=%d failed=%d" % (sent, skipped, failed)
        if cap is not None:
            line += " cap=%d runTotal=%d heldBack=%d" % (
                cap, self._transmit_sent_total, capped)
        _stdout_sink(mlib.format_mission_log_line("Info", "Science", line))

    def _perform_recover_vessel(self, vessel) -> None:
        """Recover the active vessel (kRPC Vessel.Recover -> stock's
        OnVesselRecoveryRequested).

        READ-BEFORE-ASK, and it is not defensive padding: kRPC's Recover()
        raises InvalidOperationException when Vessel.Recoverable is false, and an
        unhandled raise out of perform() ends the mission as MISSION-ERROR
        instead of as the `vessel-not-recoverable` ASSERT-FAIL the machine
        already has a name for. The machine also gates on its OWN observation of
        the same property, so this read is the second of two locks, not the only
        one.

        EVERY EXIT STAMPS ``_recover_request_result``, and that is the point of
        the rewrite (review, 2026-08-19). This lock DECLINES - a craft can settle
        a moment after the machine's debounced YES and read false right here -
        and a decline that stayed inside the runner left the machine's latch
        saying a recovery had been issued when none was, which routed a
        subsequent break-up into the success branch. The stamp is a real
        OBSERVATION (Recoverable READ false AT PERFORM), and it is what lets
        `vessel-lost-before-recovery` cover the whole window up to an actual
        issue and lets the machine re-ask once the craft has settled.

        AFTER A SUCCESSFUL CALL THE CRAFT IS GONE. Stock recovery removes the
        vessel and leaves the FLIGHT scene, so every subsequent telemetry read
        fails and the read-fail streak escalates to a vessel_lost snapshot -
        which is exactly the frame the machine's success terminal reads, and the
        frame the ISSUED stamp has to reach it on. The machine emits no further
        action once it observes that stamp."""
        try:
            recoverable = bool(vessel.recoverable)
        except Exception as exc:
            self._recover_request_result = mlib.RECOVER_REQUEST_UNREADABLE
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Recover",
                "Vessel.Recoverable UNREADABLE (%s: %s); NOT asking for a recovery "
                "(kRPC Recover() throws on a non-recoverable vessel). Reported to the "
                "machine as %s: nothing was issued, so a break-up from here is a loss, "
                "not a recovery."
                % (type(exc).__name__, str(exc)[:120],
                   mlib.RECOVER_REQUEST_UNREADABLE)))
            return
        if not recoverable:
            self._recover_request_result = mlib.RECOVER_REQUEST_DECLINED
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Recover",
                "Vessel.Recoverable READ false; NOT asking for a recovery. Reported to "
                "the machine as %s, which keeps its issued latch false and lets it "
                "re-ask once the craft has settled; a persistently false reading lands "
                "on its `vessel-not-recoverable` terminal."
                % (mlib.RECOVER_REQUEST_DECLINED,)))
            return
        try:
            vessel.recover()
            self._recover_request_result = mlib.RECOVER_REQUEST_ISSUED
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Recover",
                "recover_vessel ISSUED; the craft is expected to disappear and "
                "the funds pool to rise - both OBSERVED on the frames that follow"))
        except Exception as exc:
            self._recover_request_result = mlib.RECOVER_REQUEST_FAILED
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Recover", "Vessel.Recover() failed: %s: %s (reported as %s)"
                % (type(exc).__name__, str(exc)[:160], mlib.RECOVER_REQUEST_FAILED)))

    def _perform_recover_named_vessel(self, sc, name: str) -> None:
        """ACTION_RECOVER_NAMED_VESSEL: recover the ONE vessel named ``name`` among
        ``sc.vessels``, active or not (kRPC 0.5.4 has no persistent id).

        The pick is the pure ``mlib.pick_unique_named``: no match or more than one
        stamps ``RECOVER_REQUEST_NO_MATCH`` / ``RECOVER_REQUEST_AMBIGUOUS`` and asks
        nothing. The picked vessel then goes through ``_perform_recover_vessel``'s
        read-before-ask lock verbatim, so every exit stamps
        ``_recover_request_result`` and nothing here can raise out of perform().
        After an ISSUED call stock loads SPACECENTER, so the ACTIVE vessel's reads
        fail too and the read-fail streak escalates to vessel_lost snapshots, the
        frames the machine's scene watch counts."""
        try:
            vessels = list(sc.vessels)
        except Exception as exc:  # noqa: BLE001
            vessels = []
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Recover", "vessel list read failed: %s: %s"
                % (type(exc).__name__, str(exc)[:160])))
        names = [self._safe_vessel_name(other) for other in vessels]
        idx, token = mlib.pick_unique_named(names, name)
        if idx is None:
            self._recover_request_result = token
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Recover",
                "recover_named_vessel: %s for %r (%d vessel(s) scanned, %d named so); "
                "NOT asking for a recovery"
                % (token, name, len(names), names.count(name))))
            return
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "Recover", "recover_named_vessel: picked the one vessel named %r "
            "(%d vessel(s) scanned)" % (name, len(names))))
        self._perform_recover_vessel(vessels[idx])

    # ---- B-DOCK helpers (handle capture, seam bridge, docking telemetry) ----

    def configure_seam(self, commands_path: str, responses_path: str,
                       commit_id: str) -> None:
        """Wire the mid-mission command-seam bridge (route 1, section 3.2): the
        reserved command-id + the two channel file paths the
        ACTION_PARSEK_COMMIT_TREE case writes / polls."""
        self._seam_commands_path = str(commands_path) if commands_path else None
        self._seam_responses_path = str(responses_path) if responses_path else None
        self._seam_commit_id = str(commit_id) if commit_id else None
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "Seam",
            "seam bridge configured commit-id=%s commands=%s responses=%s"
            % (self._seam_commit_id, self._seam_commands_path, self._seam_responses_path)))

    def _perform_seam_commit(self) -> None:
        """Route-1 mid-mission CommitTree: write a CommitTree command with the
        reserved id into the request channel, then bounded-poll the response
        channel for that id. The result rides TelemetrySnapshot.seam_commit_result
        ("OK" advances, "ERROR"/"TIMEOUT" flakes the machine). Never raises: a
        missing seam config / an IO fault / a poll expiry all resolve to a
        fail-closed result token the machine flakes on, never a MISSION-ERROR."""
        self._seam_commit_result = ""
        if not (self._seam_commands_path and self._seam_responses_path
                and self._seam_commit_id):
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Seam", "commit requested but no seam configured -> ERROR"))
            self._seam_commit_result = "ERROR"
            return
        cid = self._seam_commit_id
        try:
            with open(self._seam_commands_path, "a", encoding="utf-8") as fh:
                fh.write("id=%s cmd=CommitTree\n" % cid)
        except OSError as exc:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Seam", "commit command write failed: %s -> ERROR" % (exc,)))
            self._seam_commit_result = "ERROR"
            return
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "Seam", "commit command written id=%s cmd=CommitTree; polling" % cid))
        deadline = time.monotonic() + SEAM_COMMIT_POLL_SECONDS
        while time.monotonic() < deadline:
            verdict = self._read_seam_response(cid)
            if verdict is not None:
                self._seam_commit_result = "OK" if verdict == "OK" else "ERROR"
                _stdout_sink(mlib.format_mission_log_line(
                    "Info", "Seam", "commit response id=%s verdict=%s -> %s"
                    % (cid, verdict, self._seam_commit_result)))
                return
            time.sleep(SEAM_COMMIT_POLL_INTERVAL)
        self._seam_commit_result = "TIMEOUT"
        _stdout_sink(mlib.format_mission_log_line(
            "Warn", "Seam", "commit poll expired (%ds) id=%s -> TIMEOUT"
            % (int(SEAM_COMMIT_POLL_SECONDS), cid)))

    def _perform_seam_command(self, verb: Optional[str],
                              args: Optional[Tuple[Tuple[str, str], ...]],
                              tag: Optional[str],
                              poll_seconds: Optional[float] = None) -> None:
        """GENERALIZED route-1 mid-mission seam command: write ``id=<reserved>.<tag>
        cmd=<verb> [k=v ...]`` into the request channel, then bounded-poll the
        response channel for that id. The verb-agnostic sibling of
        ``_perform_seam_commit``, which is deliberately left untouched (five
        scenarios are live-proven on its exact bytes).

        Shares the SAME transport as the commit path: the same reserved id and the
        same channel paths ``configure_seam`` wires, and the same first-wins
        response reader (``_read_seam_response_fields``). Only the sub-id, the verb
        and the args differ. The DISTINCT sub-id matters: the C# seam SKIPS
        DUPLICATE IDS, so a second command re-using the bare reserved id would be
        silently dropped and its poll would expire as a TIMEOUT that looks like a
        wedged addon.

        The outcome rides ``TelemetrySnapshot.seam_command_result`` / ``_tag`` /
        ``_payload``. NEVER raises: a missing seam config, a missing verb/tag, an
        IO fault, or a poll expiry all resolve to a fail-closed terminal token the
        machine gives up on by name, never a MISSION-ERROR.

        The tag is published ALONGSIDE the token (and reset to the new tag BEFORE
        the poll) so a phase gate can require its OWN command's result: a machine
        that read only the token would advance on the PREVIOUS command's OK."""
        verb_name = str(verb or "")
        tag_name = str(tag or "")
        # Reset first: the previous command's OK must never survive into this one.
        self._seam_command_result = ""
        self._seam_command_tag = tag_name
        self._seam_command_payload = ()

        if not verb_name or not tag_name:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Seam",
                "seam command missing verb/tag (verb=%r tag=%r) -> ERROR"
                % (verb_name, tag_name)))
            self._seam_command_result = "ERROR"
            return
        if not (self._seam_commands_path and self._seam_responses_path
                and self._seam_commit_id):
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Seam",
                "seam command %s requested but no seam configured -> ERROR" % verb_name))
            self._seam_command_result = "ERROR"
            return

        cid = mlib.seam_command_id(self._seam_commit_id, tag_name)
        if not cid:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Seam",
                "seam command %s could not derive a distinct id "
                "(reserved=%r tag=%r) -> ERROR"
                % (verb_name, self._seam_commit_id, tag_name)))
            self._seam_command_result = "ERROR"
            return

        line = mlib.format_seam_command_line(cid, verb_name, args)
        try:
            with open(self._seam_commands_path, "a", encoding="utf-8") as fh:
                fh.write(line + "\n")
        except OSError as exc:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Seam",
                "seam command write failed: %s -> ERROR" % (exc,)))
            self._seam_command_result = "ERROR"
            return

        # poll_seconds is a TEST SEAM (production always passes None and takes the
        # pure per-verb window); it mirrors how the commit bridge's tests rebind
        # SEAM_COMMIT_POLL_SECONDS.
        if poll_seconds is None:
            poll_seconds = mlib.seam_command_poll_seconds(verb_name)
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "Seam",
            "seam command written [%s]; polling %ds" % (line, int(poll_seconds))))
        deadline = time.monotonic() + poll_seconds
        while time.monotonic() < deadline:
            fields = self._read_seam_response_fields(cid)
            if fields is not None:
                verdict = fields.get("verdict", "")
                self._seam_command_result = "OK" if verdict == "OK" else "ERROR"
                self._seam_command_payload = tuple(
                    (k, v) for k, v in fields.items()
                    if k not in ("id", "cmd", "verdict", "seq"))
                _stdout_sink(mlib.format_mission_log_line(
                    "Info", "Seam",
                    "seam command response id=%s cmd=%s verdict=%s -> %s payload=%s"
                    % (cid, verb_name, verdict, self._seam_command_result,
                       ",".join("%s=%s" % kv for kv in self._seam_command_payload)
                       or "-")))
                return
            time.sleep(SEAM_COMMIT_POLL_INTERVAL)
        self._seam_command_result = "TIMEOUT"
        _stdout_sink(mlib.format_mission_log_line(
            "Warn", "Seam",
            "seam command poll expired (%ds) id=%s cmd=%s -> TIMEOUT"
            % (int(poll_seconds), cid, verb_name)))

    def _read_seam_response_fields(self, command_id: str) -> Optional[Dict[str, str]]:
        """The full ``key=value`` field map of the FIRST terminal response line for
        ``command_id`` in the response channel, or None if none yet. Terminal =
        the line carries a ``verdict``. First-wins mirrors the seam's
        crash-recovery rewrite contract; first-key-wins within a line mirrors the
        original commit reader (a duplicated key is ignored, never overwritten)."""
        try:
            with open(self._seam_responses_path, "r", encoding="utf-8",
                      errors="replace") as fh:
                lines = fh.readlines()
        except OSError:
            return None
        for line in lines:
            fields: Dict[str, str] = {}
            for tok in line.split():
                if "=" in tok:
                    k, _, val = tok.partition("=")
                    if k and k not in fields:
                        fields[k] = val
            if fields.get("id") == command_id and "verdict" in fields:
                return fields
        return None

    def _read_seam_response(self, commit_id: str) -> Optional[str]:
        """Return the verdict of the FIRST terminal response line for commit_id in
        the response channel (id/cmd/verdict key=value tokens), or None if none
        yet. First-wins mirrors the seam's crash-recovery rewrite contract.

        Behaviour-preserving delegation to ``_read_seam_response_fields`` (which is
        the same loop, returning the whole field map instead of just the verdict):
        the selection rule -- first line whose ``id`` matches AND that carries a
        ``verdict`` -- is unchanged, so ``_perform_seam_commit`` reads exactly what
        it read before."""
        fields = self._read_seam_response_fields(commit_id)
        return None if fields is None else fields.get("verdict")

    @staticmethod
    def _safe_vessel_name(vessel) -> str:
        """The vessel's name for a log line, or "?" when the read raises (a
        dead handle must never turn a diagnostic into a MISSION-ERROR)."""
        try:
            return str(vessel.name)
        except Exception:  # noqa: BLE001
            return "?"

    def _target_nearest_named_vessel(self, sc, active, name: str) -> None:
        """d5_redock re-dock target: the nearest loaded vessel named ``name`` other
        than ``active`` becomes the captured station handle and `sc.target_vessel`.
        Best-effort and logged: a miss leaves the target unset, which the machine's
        RD-TARGET give-up names. The pick is `mlib.pick_nearest_named`."""
        handles, candidates = self._scan_named_vessels(sc, active, name, "Target")
        idx = mlib.pick_nearest_named(candidates, name)
        if idx is None:
            if self._capture_stock_target_named(sc, active, name, candidates):
                return
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Target", "target_nearest_named_vessel: no loaded vessel "
                "named %r beside the active one (%d vessel(s) scanned: %s; the stock target "
                "is not it either)"
                % (name, len(candidates), mlib.format_scan_names(candidates))))
            return
        try:
            self._station_vessel = handles[idx]
            sc.target_vessel = handles[idx]
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Target", "targeted nearest %r at %.1f m"
                % (name, candidates[idx][1])))
        except Exception as exc:  # noqa: BLE001
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Target", "target_nearest_named_vessel failed: %s: %s"
                % (type(exc).__name__, str(exc)[:160])))

    def _capture_stock_target_named(self, sc, active, name: str, candidates) -> bool:
        """The scan's fallback: kRPC's sc.vessels omits SpaceObject vessels, so a rock the
        save restored as the active vessel's stock target is captured from
        sc.target_vessel when its name is ``name`` (`mlib.stock_target_matches`).
        Logged either way it decides."""
        try:
            target = sc.target_vessel
        except Exception as exc:  # noqa: BLE001
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Target", "stock target read failed: %s: %s"
                % (type(exc).__name__, str(exc)[:160])))
            return False
        if target is None:
            return False
        try:
            target_name = str(target.name)
            is_active = target == active
        except Exception as exc:  # noqa: BLE001
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Target", "stock target name read failed: %s: %s"
                % (type(exc).__name__, str(exc)[:160])))
            return False
        if not mlib.stock_target_matches(target_name, is_active, name):
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Target", "stock target %r is not %r" % (target_name, name)))
            return False
        dist = float("nan")
        try:
            x, y, z = target.position(active.reference_frame)
            dist = (x * x + y * y + z * z) ** 0.5
        except Exception:  # noqa: BLE001
            pass
        self._station_vessel = target
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "Target", "targeted %r through the stock target at %.1f m (not among "
            "the %d listed vessel(s): kRPC lists no SpaceObject)"
            % (name, dist, len(candidates))))
        return True

    def _scan_named_vessels(self, sc, active, name: str, tag: str):
        """(handles, candidates) over sc.vessels for `mlib.pick_nearest_named`:
        each candidate is (vessel_name, distance_m from ``active``, is_active);
        the distance is read only for vessels named ``name`` other than
        ``active`` (NaN otherwise, never nearest)."""
        candidates = []
        handles = []
        try:
            vessels = list(sc.vessels)
        except Exception as exc:  # noqa: BLE001
            vessels = []
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", tag, "vessel list read failed: %s: %s"
                % (type(exc).__name__, str(exc)[:160])))
        try:
            frame = active.reference_frame
        except Exception:  # noqa: BLE001
            frame = None
        for other in vessels:
            try:
                is_active = other == active
                other_name = str(other.name)
                dist = float("nan")
                if frame is not None and other_name == name and not is_active:
                    x, y, z = other.position(frame)
                    dist = (x * x + y * y + z * z) ** 0.5
            except Exception:  # noqa: BLE001
                continue
            candidates.append((other_name, dist, is_active))
            handles.append(other)
        return handles, candidates

    def _switch_to_nearest_named_vessel(self, sc, active, name: str) -> None:
        """kx debris-promotion switch: `sc.active_vessel = ` the nearest loaded
        vessel named ``name`` other than ``active``. Best-effort and logged: a
        failed switch leaves the active vessel unchanged, which the machine's own
        name read-back gate then names. The pick is `mlib.pick_nearest_named`."""
        candidates = []
        handles = []
        try:
            vessels = list(sc.vessels)
        except Exception as exc:  # noqa: BLE001
            vessels = []
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Switch", "vessel list read failed: %s: %s"
                % (type(exc).__name__, str(exc)[:160])))
        try:
            frame = active.reference_frame
        except Exception:  # noqa: BLE001
            frame = None
        described = []
        for other in vessels:
            is_active, other_name, dist, err = False, "?", float("nan"), ""
            try:
                is_active = other == active
                other_name = str(other.name)
                if frame is not None and other_name == name and not is_active:
                    x, y, z = other.position(frame)
                    dist = (x * x + y * y + z * z) ** 0.5
            except Exception as exc:  # noqa: BLE001
                err = "%s: %s" % (type(exc).__name__, str(exc)[:80])
            candidates.append((other_name, dist, is_active))
            handles.append(other)
            described.append((other_name, "", dist, is_active, err))
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "Switch", "switch_to_nearest_named_vessel %r candidates: %s"
            % (name, mlib.format_switch_candidates(described))))
        idx = mlib.pick_nearest_named(candidates, name)
        if idx is None:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Switch", "switch_to_nearest_named_vessel: no loaded vessel "
                "named %r beside the active one (%d vessel(s) scanned)"
                % (name, len(candidates))))
            return
        try:
            sc.active_vessel = handles[idx]
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Switch", "switched active vessel to nearest %r at %.1f m"
                % (name, candidates[idx][1])))
        except Exception as exc:  # noqa: BLE001
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Switch", "switch_to_nearest_named_vessel failed: %s: %s"
                % (type(exc).__name__, str(exc)[:160])))

    def _switch_to_eva_kerbal(self, sc, active, name: str) -> None:
        """mlr's ragdoll recovery switch-back: `sc.active_vessel = ` the EVA kerbal,
        picked by `mlib.pick_switch_back_kerbal` (by name, else the nearest EVA-type
        vessel; kRPC exposes no persistentId). Every scanned vessel is logged with
        its name, type, distance and any read error, and a read error never drops a
        candidate. Best-effort: a failed switch leaves the active vessel unchanged,
        which the machine's read-back gate then re-sends and finally names."""
        try:
            vessels = list(sc.vessels)
        except Exception as exc:  # noqa: BLE001
            vessels = []
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Switch", "vessel list read failed: %s: %s"
                % (type(exc).__name__, str(exc)[:160])))
        try:
            frame = active.reference_frame
        except Exception:  # noqa: BLE001
            frame = None
        candidates, described, handles = [], [], []
        for other in vessels:
            is_active, other_name, vtype, dist, errs = False, "?", "", float("nan"), []
            try:
                is_active = other == active
            except Exception as exc:  # noqa: BLE001
                errs.append("active %s" % type(exc).__name__)
            try:
                other_name = str(other.name)
            except Exception as exc:  # noqa: BLE001
                errs.append("name %s" % type(exc).__name__)
            try:
                vtype = str(other.type).split(".")[-1].lower()
            except Exception as exc:  # noqa: BLE001
                errs.append("type %s" % type(exc).__name__)
            if frame is not None and not is_active:
                try:
                    x, y, z = other.position(frame)
                    dist = (x * x + y * y + z * z) ** 0.5
                except Exception as exc:  # noqa: BLE001
                    errs.append("position %s: %s" % (type(exc).__name__, str(exc)[:60]))
            candidates.append((other_name, vtype == "eva", dist, is_active))
            described.append((other_name, vtype, dist, is_active, ",".join(errs)))
            handles.append(other)
        idx, how = mlib.pick_switch_back_kerbal(candidates, name)
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "Switch", "switch_to_eva_kerbal %r pick=%s candidates: %s"
            % (name, how, mlib.format_switch_candidates(described))))
        if idx is None:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Switch", "switch_to_eva_kerbal: no vessel named %r and no EVA "
                "vessel beside the active one (%d vessel(s) scanned)"
                % (name, len(candidates))))
            return
        try:
            sc.active_vessel = handles[idx]
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Switch", "switched active vessel to %r by %s at %s m"
                % (candidates[idx][0], how, "%.1f" % candidates[idx][2])))
        except Exception as exc:  # noqa: BLE001
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Switch", "switch_to_eva_kerbal failed: %s: %s"
                % (type(exc).__name__, str(exc)[:160])))

    def _switch_to_nearest_other_vessel(self, sc, active, skip_name: str) -> None:
        """d5_redock separated start: `sc.active_vessel = ` the nearest loaded
        vessel other than ``active`` NOT named ``skip_name``. Best-effort and
        logged: a failed switch leaves the active vessel unchanged, which the
        machine's RD-SWITCH part-count gate then names. The pick is
        `mlib.pick_nearest_other`."""
        candidates = []
        handles = []
        try:
            vessels = list(sc.vessels)
        except Exception as exc:  # noqa: BLE001
            vessels = []
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Switch", "vessel list read failed: %s: %s"
                % (type(exc).__name__, str(exc)[:160])))
        try:
            frame = active.reference_frame
        except Exception:  # noqa: BLE001
            frame = None
        for other in vessels:
            try:
                is_active = other == active
                other_name = str(other.name)
                dist = float("nan")
                if frame is not None and other_name != skip_name and not is_active:
                    x, y, z = other.position(frame)
                    dist = (x * x + y * y + z * z) ** 0.5
            except Exception:  # noqa: BLE001
                continue
            candidates.append((other_name, dist, is_active))
            handles.append(other)
        idx = mlib.pick_nearest_other(candidates, skip_name)
        if idx is None:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Switch", "switch_to_nearest_other_vessel: no loaded vessel "
                "other than %r beside the active one (%d vessel(s) scanned)"
                % (skip_name, len(candidates))))
            return
        try:
            sc.active_vessel = handles[idx]
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Switch", "switched active vessel to nearest other %r at %.1f m"
                % (candidates[idx][0], candidates[idx][1])))
        except Exception as exc:  # noqa: BLE001
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Switch", "switch_to_nearest_other_vessel failed: %s: %s"
                % (type(exc).__name__, str(exc)[:160])))

    def _control_from_docking_port(self, v) -> None:
        """d5_redock separated start: control the ACTIVE vessel from its docking
        port (`Parts.controlling`, settable in kRPC 0.5.4), the Ready port first
        (`mlib.pick_ready_port_index`). Best-effort and logged: a miss leaves the
        control point alone, and the DOCK phase's own watchdogs name a docking
        autopilot that cannot close."""
        try:
            ports = list(v.parts.docking_ports)
        except Exception as exc:  # noqa: BLE001
            ports = []
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Control", "docking port list read failed: %s: %s"
                % (type(exc).__name__, str(exc)[:160])))
        states = []
        for port in ports:
            try:
                states.append(getattr(port.state, "name", ""))
            except Exception:  # noqa: BLE001
                states.append("")
        idx = mlib.pick_ready_port_index(states)
        if idx is None:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Control", "control_from_docking_port: the active vessel "
                "has no docking port (%d read)" % len(ports)))
            return
        try:
            v.parts.controlling = ports[idx].part
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Control", "controlling from docking port %d of %d state=%s"
                % (idx, len(ports), states[idx])))
        except Exception as exc:  # noqa: BLE001
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Control", "control_from_docking_port failed: %s: %s"
                % (type(exc).__name__, str(exc)[:160])))

    def _find_tank_with_resource(self, vessel, resource: str):
        """A part on ``vessel`` carrying > 0 of ``resource`` (best-effort; the
        first match). Returns a kRPC Part handle or None. Per-part reads are
        try/excepted so one odd part never aborts the scan."""
        try:
            parts = vessel.parts.all
        except Exception:
            return None
        for part in parts:
            try:
                if part.resources.amount(resource) > 0.0:
                    return part
            except Exception:
                continue
        return None

    def _start_resource_transfer(self, sc, v, action: "mlib.Action") -> None:
        """Start a kRPC ResourceTransfer between the transport + station tanks
        (Q4 handle-based selection). The station-side tank is the handle captured
        at STATION-COMMIT; the transport-side tank is a merged-vessel part with the
        resource that is NOT that station tank. Direction rides action.limit
        (DELIVER = transport->station, PICKUP = station->transport). Best-effort:
        a failure logs a warn and leaves _active_transfer None, and the machine's
        transfer-stall give-up owns the non-advancing outcome."""
        resource = str(action.text)
        amount = float(action.value) if action.value is not None else 0.0
        direction = float(action.limit) if action.limit is not None else mlib.TRANSFER_DIR_DELIVER
        # Re-resolve BOTH tanks LIVE from the docked active vessel (flight-13: the
        # captured self._station_tanks are PRE-launch-reload handles, destroyed by
        # the reload exactly like the port handle, so the transfer would hit the
        # same stale-handle wall). Partition the merged part tree at the mated
        # docked-port pair; fall back to live-first-two, then the captured handle.
        station_tank, transport_tank, tank_path = self._resolve_transfer_tanks_live(
            v, resource, direction)
        if station_tank is None or transport_tank is None:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Transfer",
                "transfer %s amt=%.1f: could not resolve tanks (station=%s transport=%s)"
                % (resource, amount, station_tank is not None, transport_tank is not None)))
            self._active_transfer = None
            return
        if direction == mlib.TRANSFER_DIR_DELIVER:
            from_part, to_part = transport_tank, station_tank
            label = "transport->station"
        else:
            from_part, to_part = station_tank, transport_tank
            label = "station->transport"
        try:
            # kRPC 0.5.4: ResourceTransfer.start is a CLASSMETHOD on the
            # generated service class (RPC ResourceTransfer_static_Start), NOT
            # an attribute of the SpaceCenter instance (flight 14:
            # "'SpaceCenter' object has no attribute 'resource_transfer'").
            # The class gets its _client stamped at connect, so the module
            # import path is callable after connection; prefer an
            # instance-attached class if this client version exposes one.
            rt_cls = getattr(sc, "ResourceTransfer", None)
            if rt_cls is None:
                from krpc.services.spacecenter import ResourceTransfer as rt_cls
            self._active_transfer = rt_cls.start(
                from_part, to_part, resource, amount)
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Transfer",
                "started %s amt=%.1f %s (tanks via %s)"
                % (resource, amount, label, tank_path)))
        except Exception as exc:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Transfer", "ResourceTransfer.start failed: %s" % (exc,)))
            self._active_transfer = None

    def _capture_dock_side_parts(self, sc, v) -> None:
        """Read the TARGET vessel's parts (station side) and the ACTIVE vessel's parts
        (transport side) while the two are still separate ships. Called at every
        port (re)target, which only happens before the dock; once the active vessel
        reads docked the lists are kept as they are (a merged vessel holds both
        sides). Every kRPC read guarded; a failed read leaves the previous lists."""
        try:
            if self._read_docking_state(v) == mlib.DOCKING_STATE_DOCKED:
                return
        except Exception:  # noqa: BLE001
            pass
        try:
            tv = sc.target_vessel
            if tv is None:
                tp = sc.target_docking_port
                tv = tp.part.vessel if tp is not None else None
            if tv is None:
                return
            station = list(tv.parts.all)
            transport = list(v.parts.all)
        except Exception as exc:  # noqa: BLE001
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Transfer", "dock side capture failed: %s: %s"
                % (type(exc).__name__, str(exc)[:160])))
            return
        self._dock_station_parts = station
        self._dock_transport_parts = transport
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "Transfer", "dock sides captured: station=%d parts transport=%d parts"
            % (len(station), len(transport))))

    def _resolve_tanks_by_captured_sides(self, v, resource, direction):
        """(station_tank, transport_tank) from the part lists captured at DOCK entry
        (`mlib.pick_dock_transfer_parts`), or (None, None)."""
        if not self._dock_station_parts or not self._dock_transport_parts:
            return None, None
        try:
            parts = list(v.parts.all)
        except Exception:  # noqa: BLE001
            return None, None
        rows = []
        for part in parts:
            try:
                side = mlib.classify_dock_side(
                    any(part == p for p in self._dock_station_parts),
                    any(part == p for p in self._dock_transport_parts))
                res = part.resources
                rows.append((side, float(res.amount(resource)), float(res.max(resource))))
            except Exception:  # noqa: BLE001
                rows.append((None, 0.0, 0.0))
        picked = mlib.pick_dock_transfer_parts(rows, direction)
        if picked is None:
            return None, None
        return parts[picked[0]], parts[picked[1]]

    def _resolve_transfer_tanks_live(self, v, resource, direction=mlib.TRANSFER_DIR_DELIVER):
        """(station_tank, transport_tank, path) resolved LIVE from the docked active
        vessel (flight-13). Primary since BDOCK-FIXTURE-TRANSFER-INVERTED: the part
        lists of the two ships captured at DOCK entry, before they merged. Next:
        partition the merged part tree at the mated
        docked-port pair; the TRANSPORT (Interceptor) side holds the active CONTROL
        part (it launched last + is the active/controlling craft), the STATION side
        is the other. Fallback: the first two distinct resource-bearing parts (side
        assignment then arbitrary). Last resort: the captured station tank + a live
        transport tank.

        The controlling-part partition is no longer primary: on every flight that
        produced bdock-recorded it put the two sides the wrong way round (the window
        holds both requests reversed), so it runs only as a logged cross-check and as
        the fallback when the DOCK-entry lists are missing. The bounded TRANSFER-stall
        liveness watchdog still covers a mis-resolved-tank stall."""
        station_tank, transport_tank = self._resolve_tanks_by_captured_sides(
            v, resource, direction)
        if station_tank is not None and transport_tank is not None:
            # Cross-check against the controlling-part partition, which recorded
            # bdock-recorded's transfers reversed: log whether it would agree.
            p_station, p_transport = self._partition_docked_tanks(v, resource)
            if p_station is not None and p_transport is not None:
                try:
                    agrees = any(p_station == p for p in self._dock_station_parts)
                except Exception:  # noqa: BLE001
                    agrees = None
                _stdout_sink(mlib.format_mission_log_line(
                    "Info", "Transfer", "partition cross-check %s: agrees=%s"
                    % (resource, agrees)))
            return station_tank, transport_tank, "captured-sides"
        # Next: docked-port partition.
        station_tank, transport_tank = self._partition_docked_tanks(v, resource)
        if station_tank is not None and transport_tank is not None:
            return station_tank, transport_tank, "partition"
        # Fallback: first two distinct live resource-bearing parts (arbitrary side).
        first = self._find_transport_tank(v, resource, None)
        second = self._find_transport_tank(v, resource, first)
        if first is not None and second is not None:
            return second, first, "live-first-two(TODO:sides-arbitrary)"
        # Last resort: the captured (possibly stale) station tank + a live transport.
        captured = self._station_tanks.get(resource)
        transport = self._find_transport_tank(v, resource, captured)
        return captured, transport, "captured-fallback(TODO:stale-handle)"

    def _partition_docked_tanks(self, v, resource):
        """Partition the docked active vessel at the mated docked-port pair and pick
        (station_tank, transport_tank) holding ``resource``. Transport = the side
        with the active control part. Returns (None, None) if it cannot resolve
        (the caller falls back). Every kRPC read is guarded."""
        try:
            docked = [p for p in v.parts.docking_ports
                      if str(getattr(p.state, "name", "")).strip().lower() == "docked"]
        except Exception:
            return None, None
        if not docked:
            return None, None
        port = docked[0]
        try:
            near = port.part            # this port's part (side A)
            across = port.docked_part   # the mated port's part (side B)
        except Exception:
            return None, None
        if near is None or across is None:
            return None, None
        side_a = self._collect_side_parts(near, across)
        if not side_a:
            return None, None
        try:
            all_parts = list(v.parts.all)
        except Exception:
            return None, None
        try:
            side_b = [p for p in all_parts if p not in side_a]
        except Exception:
            return None, None
        if not side_b:
            return None, None
        try:
            control_part = v.parts.controlling
        except Exception:
            control_part = None
        if control_part is not None and control_part in side_a:
            transport_side, station_side = list(side_a), side_b
        else:
            transport_side, station_side = side_b, list(side_a)
        station_tank = self._first_resource_part(station_side, resource)
        transport_tank = self._first_resource_part(transport_side, resource)
        if station_tank is None or transport_tank is None:
            return None, None
        return station_tank, transport_tank

    def _collect_side_parts(self, start, stop_at):
        """BFS the part tree from ``start`` over parent/children WITHOUT crossing the
        docked joint at ``stop_at`` (the mated port's part). Returns the set of parts
        on ``start``'s side. Every kRPC read guarded."""
        seen = []
        stack = [start]
        while stack:
            part = stack.pop()
            if part is None:
                continue
            try:
                if any(part == s for s in seen):
                    continue
                if stop_at is not None and part == stop_at:
                    continue
            except Exception:
                continue
            seen.append(part)
            neighbors = []
            try:
                neighbors.extend(list(part.children))
            except Exception:
                pass
            try:
                parent = part.parent
                if parent is not None:
                    neighbors.append(parent)
            except Exception:
                pass
            for n in neighbors:
                if n is None:
                    continue
                try:
                    if n == stop_at:
                        continue
                except Exception:
                    continue
                stack.append(n)
        return seen

    def _first_resource_part(self, parts, resource):
        """The first part in ``parts`` holding a positive amount of ``resource``, or
        None. Every kRPC read guarded."""
        for part in parts:
            try:
                if part.resources.amount(resource) > 0.0:
                    return part
            except Exception:
                continue
        return None

    def _find_transport_tank(self, vessel, resource: str, station_tank):
        """A merged-vessel part with ``resource`` that is NOT ``station_tank`` (a
        live first-distinct-resource-part finder used by the transfer fallbacks)."""
        try:
            parts = vessel.parts.all
        except Exception:
            return None
        for part in parts:
            try:
                if part.resources.amount(resource) <= 0.0:
                    continue
                if station_tank is not None and part == station_tank:
                    continue
                return part
            except Exception:
                continue
        return None

    def _read_target_controller(self) -> Tuple[float, float, bool]:
        """(target_distance, target_rel_speed, target_set) from MechJeb's target
        controller. Fail-closed on any read fault (NaN / NaN / False)."""
        try:
            tc = self._mechjeb.target_controller
        except Exception:
            return float("nan"), float("nan"), False
        target_set = False
        try:
            target_set = bool(tc.normal_target_exists)
        except Exception:
            target_set = False
        distance = float("nan")
        try:
            distance = float(tc.distance)
        except Exception:
            distance = float("nan")
        rel_speed = float("nan")
        try:
            rv = tc.relative_velocity
            rel_speed = math.sqrt(sum(float(c) * float(c) for c in rv))
        except Exception:
            rel_speed = float("nan")
        if not (math.isfinite(rel_speed) and math.isfinite(distance)):
            # Pinned-stack fallback (flights 6+7): KRPC.MechJeb 0.8.1's
            # RelativeVelocity casts MechJeb's value to (Vector3) server-side
            # (TargetController.cs:109) and the unbox throws against MechJeb
            # 2.15.1's Vector3d property, so that read NaNs on EVERY call;
            # and once the target is a docking PORT (the DOCK phase's
            # set_target_docking_port), tc.distance goes dark too (flight 7:
            # DOCK flew blind, both None). Compute both from kRPC core
            # instead: resolve the target vessel directly OR via the target
            # port's parent vessel, then rel-speed = |active velocity in the
            # target's orbital frame| and distance = |active position in the
            # target's frame| (the stock docking-tutorial approach, no
            # MechJeb surface involved).
            try:
                sc = self._conn.space_center
                tv = sc.target_vessel
                if tv is None:
                    tp = sc.target_docking_port
                    tv = tp.part.vessel if tp is not None else None
                if tv is not None:
                    av = sc.active_vessel
                    if not math.isfinite(rel_speed):
                        vel = av.velocity(tv.orbital_reference_frame)
                        rel_speed = math.sqrt(
                            sum(float(c) * float(c) for c in vel))
                    if not math.isfinite(distance):
                        pos = av.position(tv.reference_frame)
                        distance = math.sqrt(
                            sum(float(c) * float(c) for c in pos))
                    target_set = True
            except Exception:
                pass
        return distance, rel_speed, target_set

    def _read_raw_encounter(self, v) -> Tuple[str, float, float]:
        """(next body, next periapsis altitude, time to SOI change) of the
        vessel's own unburned trajectory, the telemetry read's shape; ("", NaN,
        NaN) on any fault or with no SOI change predicted."""
        try:
            orbit = v.orbit
            tts = float(orbit.time_to_soi_change)
            if not math.isfinite(tts):
                return "", float("nan"), float("nan")
            nxt = orbit.next_orbit
            if nxt is None:
                return "", float("nan"), tts
            return str(nxt.body.name), float(nxt.periapsis_altitude), tts
        except Exception:
            return "", float("nan"), float("nan")

    @staticmethod
    def _read_node_encounter(node) -> Tuple[str, float]:
        """(body, periapsis altitude) of the patch after the node's own
        post-burn orbit (kRPC Node.orbit.next_orbit); ("", NaN) when the
        post-burn orbit predicts no SOI change or on any fault."""
        try:
            nxt = node.orbit.next_orbit
            if nxt is None:
                return "", float("nan")
            return str(nxt.body.name), float(nxt.periapsis_altitude)
        except Exception:
            return "", float("nan")

    def _plan_course_correction_with_search(self, sc, v, action: "mlib.Action",
                                            search) -> None:
        """ACTION_MJ_PLAN_COURSE_CORRECT with correctionNodeSearch armed.

        MechJeb plans first. Its node's predicted target periapsis is read off
        KSP's patched conics and LOGGED; mlib.correction_search_decision then
        keeps it, removes it (the raw trajectory is already in the window, or
        the node is negligible), or refines it: every node is removed, ONE node
        is added at mlib.correction_search_node_ut, and
        mlib.search_correction_node chooses its direction and magnitude by
        writing the node's components and reading the prediction back. The
        chosen node passes mlib.classify_refined_correction (the dv cap and the
        window, on read-back values) or is removed, so CORRECTION-BURN only
        ever flies a node whose own prediction is in the window. A removed
        node leaves node_count 0, which the machine's bounded PLAN-CORRECTION
        re-plan and fall-through already own."""
        target, pe_lo, pe_hi = str(search[0]), float(search[1]), float(search[2])
        lead = float(search[3])
        window = (pe_lo, pe_hi)
        cap = float(action.limit) if action.limit else 0.0
        control = v.control
        raw_body, raw_pe, raw_tts = self._read_raw_encounter(v)
        nodes = None
        try:
            op = self._mechjeb.maneuver_planner.operation_course_correction
            op.course_correct_final_pe_a = float(action.value)
            nodes = op.make_nodes()
        except Exception as exc:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Plan",
                "operation_course_correction.make_nodes failed: %s (node search "
                "judges the raw trajectory)" % (exc,)))
        mj_dv = float("nan")
        mj_body, mj_pe = "", float("nan")
        if nodes:
            try:
                mj_dv = sum(abs(float(n.delta_v)) for n in nodes)
            except Exception:
                mj_dv = float("nan")
            mj_body, mj_pe = self._read_node_encounter(nodes[-1])
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "Plan",
            "course-correction node search: MechJeb nodes=%d dv=%s predicts "
            "nextBody=%s nextPe=%s; raw nextBody=%s nextPe=%s tts=%s; window "
            "[%.0f, %.0f] cap %.1f"
            % (len(nodes or ()), _fmt(mj_dv), mj_body or "?", _fmt(mj_pe),
               raw_body or "?", _fmt(raw_pe), _fmt(raw_tts), pe_lo, pe_hi, cap)))
        verdict, why = mlib.correction_search_decision(
            raw_body, raw_pe, mj_dv, mj_body, mj_pe, target, window, cap,
            NEGLIGIBLE_CORRECTION_DV)
        if verdict == mlib.CC_SEARCH_KEEP:
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Plan",
                "course-correction dv %.2f m/s classified fly (cap %.1f, floor "
                "%.1f); plan accepted (%s)"
                % (mj_dv, cap, NEGLIGIBLE_CORRECTION_DV, why)))
            return
        if verdict in (mlib.CC_SEARCH_ALREADY_GOOD, mlib.CC_SEARCH_NEGLIGIBLE):
            control.remove_nodes()
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Plan",
                "course-correction plan removed (trajectory already good): %s"
                % (why,)))
            return
        ut = float(sc.ut)
        node_ut, why_not = mlib.correction_search_node_ut(ut, lead, raw_tts)
        control.remove_nodes()
        if node_ut is None:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Plan",
                "course-correction node search REFUSED (%s); %s; no node left "
                "(correction disqualified this attempt)" % (why_not, why)))
            return
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "Plan",
            "course-correction node search: refining (%s); node at ut=%.3f "
            "(now + %.0f s)" % (why, node_ut, node_ut - ut)))
        # The node is written component by component, and only the components
        # that change, because every write re-solves the patched conics. A
        # setter fault falls back to re-adding the node with all three.
        cell = {"node": control.add_node(node_ut, prograde=0.0, normal=0.0,
                                         radial=0.0),
                "vec": (0.0, 0.0, 0.0)}

        def _write(vec) -> None:
            node = cell["node"]
            old = cell["vec"]
            try:
                if vec[0] != old[0]:
                    node.prograde = float(vec[0])
                if vec[1] != old[1]:
                    node.normal = float(vec[1])
                if vec[2] != old[2]:
                    node.radial = float(vec[2])
            except Exception:
                try:
                    node.remove()
                except Exception:
                    control.remove_nodes()
                cell["node"] = control.add_node(
                    node_ut, prograde=float(vec[0]), normal=float(vec[1]),
                    radial=float(vec[2]))
            cell["vec"] = (float(vec[0]), float(vec[1]), float(vec[2]))

        def _eval_pe(direction, dv):
            _write((dv * direction[0], dv * direction[1], dv * direction[2]))
            body, pe = self._read_node_encounter(cell["node"])
            if body != target:
                return None
            return pe

        wall0 = time.monotonic()
        result = mlib.search_correction_node(
            _eval_pe, mlib.CORRECTION_SEARCH_DIRECTIONS, cap,
            mlib.CORRECTION_SEARCH_STEP_MPS, window)
        wall = time.monotonic() - wall0
        if result.direction is None:
            control.remove_nodes()
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Plan",
                "course-correction node search found no node: %s (directions=%d "
                "evals=%d wall=%.1fs); no node left (correction disqualified "
                "this attempt)"
                % (result.reason, result.directions_tried, result.evaluations, wall)))
            return
        d = result.direction
        _write((result.dv * d[0], result.dv * d[1], result.dv * d[2]))
        back_dv = float("nan")
        back_ut = float("nan")
        try:
            back_dv = float(cell["node"].delta_v)
            back_ut = float(cell["node"].ut)
        except Exception:
            pass
        body, pe = self._read_node_encounter(cell["node"])
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "Plan",
            "course-correction node search: directions=%d evals=%d wall=%.1fs "
            "chose (prograde %.3f, normal %.3f, radial %.3f) dv %.2f m/s "
            "searchPe %.0f; read back dv=%s ut=%s nextBody=%s nextPe=%s%s"
            % (result.directions_tried, result.evaluations, wall, d[0], d[1], d[2],
               result.dv, result.pe, _fmt(back_dv), _fmt(back_ut), body or "?",
               _fmt(pe), (" (%s)" % result.reason) if result.reason else "")))
        verdict2, why2 = mlib.classify_refined_correction(
            back_dv, body, pe, target, window, cap, NEGLIGIBLE_CORRECTION_DV)
        if verdict2 != mlib.PLAN_FLY:
            control.remove_nodes()
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Plan",
                "course-correction refined node removed (%s): %s; no node left "
                "(correction disqualified this attempt)" % (verdict2, why2)))
            return
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "Plan",
            "course-correction dv %.2f m/s classified fly (cap %.1f, floor %.1f); "
            "refined plan accepted, node lead %s s"
            % (back_dv, cap, NEGLIGIBLE_CORRECTION_DV, _fmt(node_ut - float(sc.ut)))))

    def _add_aimed_node(self, control, node_ut: float, prograde: float,
                        radial: float, expect_pe: float):
        """Add a prograde + radial node whose next periapsis must read
        ``expect_pe`` (m), flipping the radial sign when the flipped node lands
        closer. mlib re-reads the periapsis before it flies the node."""
        node = control.add_node(node_ut, prograde=prograde, radial=radial)
        miss = abs(float(node.orbit.periapsis_altitude) - expect_pe)
        flipped = False
        if miss > 100.0:
            node.radial = -radial
            other = abs(float(node.orbit.periapsis_altitude) - expect_pe)
            flipped = other < miss
            if not flipped:
                node.radial = radial
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "Aerocapture",
            "aimed node: prograde=%.2f radial=%.2f m/s, next periapsis %.0f m "
            "(planned %.0f)%s"
            % (prograde, -radial if flipped else radial,
               float(node.orbit.periapsis_altitude), expect_pe,
               ", radial sign flipped" if flipped else "")))
        return node

    def _read_node_next_pe(self, nodes) -> float:
        """Periapsis altitude (m) of the orbit after the first maneuver node
        (kRPC Node.orbit), the RENDEZVOUS NODE GUARD's input; NaN with no node
        or on any fault, which never trips the guard and never counts toward
        the vessel-lost read-fail streak."""
        try:
            if not nodes:
                return float("nan")
            return float(nodes[0].orbit.periapsis_altitude)
        except Exception:
            return float("nan")

    def _read_target_closest_approach(self, sc, vessel) -> Tuple[float, float]:
        """(time, distance) of the next closest approach to the TARGET VESSEL
        over one orbit from now (kRPC Orbit.TimeOfClosestApproach /
        DistanceAtClosestApproach; decompiled CalcClosestAproach samples one
        period of both orbits). The rendezvous node-wait hold's target-safety
        input (mlib RENDEZVOUS NODE WAITS). (NaN, NaN) with no target vessel
        (a docking-port target included: the hold never runs then) or on any
        fault, which refuses every rendezvous warp; never counts toward the
        vessel-lost read-fail streak."""
        try:
            tv = sc.target_vessel
            if tv is None:
                return float("nan"), float("nan")
            orbit = vessel.orbit
            target_orbit = tv.orbit
            return (float(orbit.time_of_closest_approach(target_orbit)),
                    float(orbit.distance_at_closest_approach(target_orbit)))
        except Exception:
            return float("nan"), float("nan")

    def _read_target_orbit(self, sc, vessel) -> Tuple[float, float]:
        """(semi-major axis, along-track lead) of the target VESSEL in metres, both
        vessels placed from their orbits (an unloaded station has no live position to
        trust); mlib.spair_along_track_lead. (NaN, NaN) with no target vessel, another
        body's orbit or any fault."""
        try:
            tv = sc.target_vessel
            if tv is None:
                return float("nan"), float("nan")
            orbit, target_orbit = vessel.orbit, tv.orbit
            body = orbit.body
            if str(target_orbit.body.name) != str(body.name):
                return float("nan"), float("nan")
            frame = body.non_rotating_reference_frame
            ut = float(sc.ut)
            own_sma = float(orbit.semi_major_axis)
            lead = mlib.spair_along_track_lead(
                orbit.position_at(ut, frame), orbit.position_at(ut + 10.0, frame),
                target_orbit.position_at(ut, frame), own_sma)
            return float(target_orbit.semi_major_axis), lead
        except Exception:
            return float("nan"), float("nan")

    def _read_target_port(self, sc, v):
        """(position, velocity, axis) of the targeted docking port in the active vessel's
        axes, as TelemetrySnapshot.target_port_* names them; the velocity as
        _read_klaw_target takes it. NaN triples with no port ever targeted or on any fault,
        which is named once per run."""
        try:
            port = sc.target_docking_port
            if port is None:
                # Stock swaps a port target for its vessel beyond 200 m (ModuleDockingNode),
                # so farther out the position comes from the port that was asked for.
                port = self._targeted_port
            if port is None:
                return mlib.NAN3, mlib.NAN3, mlib.NAN3
            frame = v.reference_frame
            nrf = v.orbit.body.non_rotating_reference_frame
            theirs, ours = port.part.vessel.velocity(nrf), v.velocity(nrf)
            rel = tuple(float(a) - float(b) for a, b in zip(theirs, ours))
            return (tuple(float(c) for c in port.position(frame)),
                    tuple(float(c) for c in sc.transform_direction(rel, nrf, frame)),
                    tuple(float(c) for c in port.direction(frame)))
        except Exception as exc:  # noqa: BLE001
            if not self._warned_target_port_read:
                self._warned_target_port_read = True
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Target", "target port state unreadable (%s: %s); logged once "
                    "per run" % (type(exc).__name__, str(exc)[:120])))
            return mlib.NAN3, mlib.NAN3, mlib.NAN3

    def _read_docking_ap_enabled(self) -> Tuple[bool, bool]:
        """(rendezvous_enabled, docking_enabled) MechJeb AP Enabled latches.
        Fail-closed False on a read fault (the machine's latch never falsely
        flips)."""
        rv = False
        dk = False
        try:
            rv = bool(self._mechjeb.rendezvous_autopilot.enabled)
        except Exception:
            rv = False
        try:
            dk = bool(self._mechjeb.docking_autopilot.enabled)
        except Exception:
            dk = False
        return rv, dk

    # Patched-conic patches the plan diagnostic will walk before giving up.
    # Kerbin -> (Mun) -> Sun -> target is three or four; 6 is generous headroom
    # over any real chain and a hard stop against a pathological cycle.
    _PLAN_CHAIN_MAX_PATCHES = 6

    def _log_transfer_plan_diagnostic(self, sc, planned) -> None:
        """Emit ONE loud line describing the interplanetary transfer MechJeb
        just planned, and whether it is aimed at the target at all.

        WHY THIS EXISTS. B15-eve-flyby failed three times with the node planned,
        the executor burning it, the node consumed and a real hyperbolic escape
        on the board -- every signal the machine had said the transfer worked.
        It had not: the ejection was sized ~117 m/s light, which near escape
        velocity is most of the hyperbolic excess, and the resulting
        heliocentric leg never came within 2.46e9 m of Eve's orbit. Across 632
        `nextBody` reads on that flight (547 blank, 24 Kerbin, 35 Mun, 26 Sun)
        it named Eve exactly zero times, the retry reproduced that verdict, and
        the mission died 11.8M game seconds later on a coast budget that was
        never the problem. The plan was observable the whole time; nothing
        observed it. This does.

        WHAT IT READS. The node's OWN post-burn orbit (`Node.Orbit`) and then
        the patched-conic chain hanging off it (`Orbit.NextOrbit`), which is the
        game's own prediction of where this burn sends the craft -- not our
        arithmetic about where it ought to. From that chain it takes:
          - the post-burn conic in the departure frame (is this an escape?),
          - the leg in the TARGET'S PARENT frame (the transfer proper), and
          - whether any patch lands in the TARGET's own SOI (a real encounter,
            the strongest possible reading).
        The leg's radius band is then compared against the target body's own
        via the pure `mlib.classify_transfer_reach`.

        EVERY READ IS DEFENSIVE AND THE WHOLE THING IS BEST-EFFORT. A
        diagnostic that can break a flight is worse than no diagnostic: each
        read degrades to a "?" / NaN sentinel, the verdict degrades to
        "unknown", and the line still prints whatever it did manage to read.
        The caller wraps this in its OWN try -- separate from the one around
        `make_nodes()` -- so an unexpected raise here can neither reach the plan
        action nor be mis-reported as a plan failure."""
        target_name = "?"
        target_pe = target_ap = float("nan")
        target_soi = 0.0
        parent_name = "?"
        try:
            target = sc.target_body
            target_name = str(target.name)
            # kRPC Orbit.Periapsis / Apoapsis are RADII from the parent's
            # centre -- the same quantity as the leg's, so the comparison
            # needs no body-radius constant on either side.
            target_pe = float(target.orbit.periapsis)
            target_ap = float(target.orbit.apoapsis)
            parent_name = str(target.orbit.body.name)
        except Exception:
            pass
        try:
            # Read SEPARATELY so an SOI read fault cannot cost us the orbit
            # radii too: without the SOI the verdict just gets stricter (0.0
            # degrades to the bare band comparison), but without the radii
            # there is no verdict at all.
            target_soi = float(target.sphere_of_influence)
        except Exception:
            target_soi = 0.0

        node_ut = node_dv = float("nan")
        try:
            # THE NODES make_nodes() ITSELF RETURNED, never control.nodes[0].
            # B15 flight 4: a leftover park-trim node was still on the board
            # when the plan ran, so control.nodes[0] was that node -- the
            # diagnostic dutifully reported a 69.5 m/s circularization that
            # never leaves Kerbin and read `reachesTargetOrbit=unknown`. The
            # return value is the plan, by construction.
            if not planned:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Plan",
                    "interplanetary plan diagnostic: make_nodes returned no "
                    "nodes -- nothing planned to inspect"))
                return
            node = planned[0]
            node_ut = float(node.ut)
            node_dv = float(node.delta_v)
        except Exception as exc:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Plan",
                "interplanetary plan diagnostic: node read failed (%s: %s)"
                % (type(exc).__name__, str(exc)[:120])))
            return

        # Walk the plan's patched-conic chain. patches[0] is the post-burn
        # conic in the departure body's frame; the leg we care about is the
        # patch whose body is the TARGET'S PARENT.
        patches = []
        encountered = False
        try:
            orbit = node.orbit
            for _ in range(self._PLAN_CHAIN_MAX_PATCHES):
                if orbit is None:
                    break
                body_name = str(orbit.body.name)
                patches.append((body_name,
                                float(orbit.periapsis),
                                float(orbit.apoapsis),
                                float(orbit.eccentricity)))
                if body_name == target_name:
                    encountered = True
                    break
                orbit = orbit.next_orbit
        except Exception as exc:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Plan",
                "interplanetary plan diagnostic: conic chain read stopped "
                "after %d patch(es) (%s: %s); verdict falls back to what was "
                "read" % (len(patches), type(exc).__name__, str(exc)[:120])))

        leg_pe = leg_ap = float("nan")
        for body_name, pe, ap, _ecc in patches:
            if body_name == parent_name:
                leg_pe, leg_ap = pe, ap
                break

        verdict, gap = mlib.classify_transfer_reach(
            leg_pe, leg_ap, target_pe, target_ap, target_soi)
        chain = " -> ".join(
            "%s(pe=%.4g ap=%.4g ecc=%.4f)" % (b, pe, ap, ecc)
            for b, pe, ap, ecc in patches) or "?"
        # The gap is also reported in SOI radii: "6.96e6 m" means nothing at a
        # glance, "0.08 SOI" means the transfer is fine and "28.9 SOI" means it
        # was never aimed at the target.
        gap_soi = (gap / target_soi) if target_soi > 0.0 else float("nan")
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "Plan",
            "interplanetary plan: target=%s nodeUt=%.3f nodeDv=%.3f | "
            "conic chain %s | transfer leg (in %s) pe=%.6g ap=%.6g vs %s orbit "
            "pe=%.6g ap=%.6g soi=%.6g | reachesTargetOrbit=%s gap=%.6g m "
            "(%.3f SOI) | targetSoiEncounterPredicted=%s"
            % (target_name, node_ut, node_dv, chain, parent_name,
               leg_pe, leg_ap, target_name, target_pe, target_ap, target_soi,
               verdict, gap, gap_soi, "YES" if encountered else "NO")))

    def _read_node_executor_enabled(self) -> int:
        """OBSERVED MechJeb NodeExecutor.Enabled as the tri-state int the
        snapshot carries: 1 = armed, 0 = down, -1 = UNREAD.

        Surface: KRPC.MechJeb 0.8.1 ``NodeExecutor : ComputerModule`` exposes
        ``Enabled`` (the inherited ``MuMech.ComputerModule.Enabled`` property)
        as a KRPCProperty, so the python client attribute is
        ``mechjeb.node_executor.enabled``. That is the ONLY observable executor
        channel the service wraps -- MechJeb's own
        ``MechJebModuleNodeExecutor.State`` (WARPALIGN / LEAD / BURN / IDLE) is
        a public field but is NOT bound by the wrapper (pinned source
        NodeExecutor.cs binds Autowarp / LeadTime / ExecuteOneNode /
        ExecuteAllNodes / Abort only), and its ``Tolerance`` property is
        outright broken (InitInstance never initializes the backing object).

        Fail-CLOSED to -1 on ANY fault: an unread channel must never be read as
        either "armed" (which would suppress the liveness watchdog) or "down"
        (which would fast-fail a healthy burn). NOT silent, though: -1 quietly
        stands the whole executor supervisor down, so the FIRST fault emits one
        Warn naming the channel (latched, so a permanently dark surface cannot
        spam a multi-thousand-poll flight)."""
        try:
            return 1 if bool(self._mechjeb.node_executor.enabled) else 0
        except Exception as exc:
            if not self._warned_node_executor_read:
                self._warned_node_executor_read = True
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Telemetry",
                    "NodeExecutor.Enabled UNREADABLE (%s: %s); the channel "
                    "degrades to the -1 UNREAD sentinel, which stands the "
                    "CAPTURE-BURN executor supervisor down (no re-issue, no "
                    "named executor-dead flake). Logged once per run."
                    % (type(exc).__name__, str(exc)[:160])))
            return -1

    # The LandingAutopilot settings mj_land_untargeted writes, as
    # (python attribute, human name, LOAD-BEARING?). Load-bearing settings get a
    # Warn on a read-back mismatch AND are named in the engage line; the rest
    # are Info. Nothing here REFUSES to engage on a mismatch, unlike the capture
    # planner's time-reference gate, and that asymmetry is deliberate: a wrong
    # TimeReference silently produced a VALID-LOOKING node at an arbitrary UT
    # that the machine then flew, whereas every setting here is a comfort knob
    # whose failure the machine's own OBSERVED gates still catch (deploy_chutes
    # is inert on an airless body by physics; deploy_gears failing shows up as a
    # broken lander, i.e. landing-vessel-lost; touchdown_speed and
    # rcs_adjustment only shade the descent profile).
    _LANDING_SETTINGS = (
        ("touchdown_speed", "TouchdownSpeed", False),
        ("deploy_gears", "DeployGears", True),
        ("deploy_chutes", "DeployChutes", True),
        ("rcs_adjustment", "RcsAdjustment", False),
    )

    # A read-back of OperationMoonReturn.MoonReturnAltitude within this of the
    # value written counts as confirmed (the backing EditableDoubleMult stores the
    # double verbatim; the slack only absorbs a wire round-trip).
    _MOON_RETURN_READBACK_TOLERANCE_M = 1.0

    def _perform_plan_moon_return(self, action: "mlib.Action", control) -> None:
        """ACTION_MJ_PLAN_MOON_RETURN: MechJeb's OperationMoonReturn aimed at
        ``action.value`` metres above the parent body (KRPC.MechJeb
        ManeuverPlanner.OperationMoonReturn; decompiled MechJeb2 2.15.1
        MakeNodesImpl solves the ejection for that periapsis RADIUS).

        Three guards, each the contract a sibling plan action already carries:
        LIVE node truth first (make_nodes PLACES nodes, so a stale node_count read
        would stack a second ejection - the ACTION_ADD_MANEUVER_NODE guard);
        SET-then-READ-BACK of the target altitude (the setting is SHARED,
        PERSISTED MechJeb state, so a refused write would plan for an inherited
        altitude - the ACTION_MJ_PLAN_CAPTURE guard); and throw/log/swallow, so a
        refused plan leaves node_count at 0 for the machine's bounded re-plan.
        The plan's own node, and its predicted parent periapsis, are logged off
        the nodes make_nodes returned, never control.nodes[0]."""
        try:
            pending = len(control.nodes)
        except Exception:
            pending = 0
        if pending > 0:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Depart",
                "moon-return plan SKIPPED: %d node(s) already pending (the "
                "machine's node_count read was stale; planning would stack a "
                "second ejection)" % pending))
            return
        want = float(action.value)
        try:
            op = self._mechjeb.maneuver_planner.operation_moon_return
            try:
                op.moon_return_altitude = want
                back = float(op.moon_return_altitude)
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Depart",
                    "moon-return altitude set FAILED (%s): REFUSING to plan rather "
                    "than let MechJeb's inherited altitude aim the ejection" % (exc,)))
                return
            if not (math.isfinite(back)
                    and abs(back - want) <= self._MOON_RETURN_READBACK_TOLERANCE_M):
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Depart",
                    "moon-return altitude READ BACK as %s, not %.1f: REFUSING to "
                    "plan" % (_fmt(back), want)))
                return
            planned = op.make_nodes()
        except Exception as exc:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Depart", "operation_moon_return.make_nodes failed: %s"
                % (exc,)))
            return
        node_ut = node_dv = next_pe = float("nan")
        next_body = "?"
        try:
            if planned:
                node = planned[0]
                node_ut = float(node.ut)
                node_dv = float(node.delta_v)
                nxt = node.orbit.next_orbit
                if nxt is not None:
                    next_body = str(nxt.body.name)
                    next_pe = float(nxt.periapsis_altitude)
        except Exception:
            pass  # observability only; the machine reads node_count / node_dv
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "Depart",
            "moon-return plan issued (target periapsis %.0f m READ BACK confirmed); "
            "nodes=%d ut=%s dv=%s nextBody=%s nextPe=%s"
            % (want, len(planned or ()), _fmt(node_ut), _fmt(node_dv), next_body,
               _fmt(next_pe))))

    def _force_node_executor_autowarp(self, context: str) -> None:
        """Set MechJeb's ``node_executor.autowarp`` True and log what it was.

        The flag (``Core.Node.Autowarp``) is SHARED GLOBAL MechJeb state, saved
        to ``mechjeb_settings_global.cfg`` and so carried across lanes and KSP
        sessions on one install. The AscentAutopilot gates both its own
        atmospheric physics warp and the warp of its circularization coast on
        it, so an ascent engaged with the flag left False by an earlier lane
        flies the whole coast to apoapsis at 1x (2026-11-05 full run: B7's
        retry and B16 each coasted ~1,250 game-s at 1x, ~20 wall-min, while
        the same craft on attempt 1 warped). Setting it here makes the ascent's
        warp independent of lane order. A failed read or write is logged and
        never raised: the ascent still flies, only slower."""
        if self._mechjeb is None:
            return
        try:
            ne = self._mechjeb.node_executor
            try:
                before = bool(ne.autowarp)
            except Exception:
                before = None
            ne.autowarp = True
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "MjConfig",
                "node executor autowarp forced on for %s (was %s)"
                % (context, "unread" if before is None else before)))
        except Exception as exc:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "MjConfig",
                "node executor autowarp=True failed for %s (%s: %s); the "
                "ascent's coast may run at 1x" % (context, type(exc).__name__,
                                                  str(exc)[:120])))

    def _perform_land_untargeted(self, action: "mlib.Action") -> None:
        """Configure and engage MechJeb's UNTARGETED LandingAutopilot, then READ
        BACK whether it actually armed.

        Order matters and is not arbitrary:

        1. ``node_executor.autowarp = True`` FIRST. MechJeb's landing states
           gate their OWN time-warp on ``Core.Node.Autowarp`` -- the NodeExecutor
           flag, which is SHARED GLOBAL MechJeb state (the B-DOCK flight-12
           lesson: an unset autowarp warps or coasts at 1x by luck). The
           machine deliberately issues NO warp of its own during DESCENT, so
           this flag is the only thing standing between a warped descent and a
           1:1 real-time one; setting it explicitly is what makes the wall
           budget predictable.
        2. Settings, each SET then READ BACK. A refused set is logged with the
           value that actually stuck.
        3. ``land_untargeted()``.
        4. ``enabled`` READ BACK. This line is the commanded-vs-observed record
           for the flight log; the machine does NOT consume it (it re-reads the
           channel every poll through ``_read_landing_autopilot``), so an
           engage that silently no-ops is named by the DESCENT supervisor within
           LANDING_AP_DISABLED_DEBOUNCE_FRAMES either way.
        """
        cfg = action.landing_config
        if not cfg or len(cfg) < 4:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Landing",
                "mj_land_untargeted carried no landing_config (%r); falling "
                "back to conservative defaults (touchdown 0.5 m/s, gears ON, "
                "chutes OFF, RCS OFF)" % (cfg,)))
            cfg = (0.5, True, False, False)
        wanted = (float(cfg[0]), bool(cfg[1]), bool(cfg[2]), bool(cfg[3]))
        try:
            landing = self._mechjeb.landing_autopilot
        except Exception as exc:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Landing",
                "MechJeb LandingAutopilot unreachable (%s): the descent cannot "
                "be commanded, and the DESCENT supervisor will name it "
                "landing-autopilot-not-enabled" % (exc,)))
            return
        try:
            self._mechjeb.node_executor.autowarp = True
        except Exception as exc:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Landing",
                "node_executor.autowarp=True failed (%s): MechJeb's landing "
                "states gate their own warp on it, so the descent may run at "
                "1x for its whole ballistic fall" % (exc,)))
        applied = []
        for (attr, label, load_bearing), want in zip(self._LANDING_SETTINGS,
                                                     wanted):
            try:
                setattr(landing, attr, want)
                back = getattr(landing, attr)
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Landing",
                    "LandingAutopilot.%s = %r FAILED (%s)"
                    % (label, want, exc)))
                continue
            applied.append("%s=%r" % (label, back))
            # NUMERIC settings compare NUMERICALLY (reviewer finding,
            # 2026-07-26). The old form was `bool(back) != bool(want) and not
            # isinstance(want, float)`, which EXCLUDED touchdown_speed from the
            # mismatch check entirely -- a `bool(0.5) != bool(0.5)` compare says
            # nothing, and the float carve-out then silenced it. TouchdownSpeed
            # is the knob that makes MechJeb's FinalDescent slow near the ground,
            # so it is exactly the setting whose silent refusal changes the
            # descent's duration (and interacts with the no-progress window).
            # 1e-6 absolute: these are m/s in the 0.1-10 range and the wrapper
            # round-trips a float, so anything beyond float noise is a refusal.
            # LEVEL stays Info (load_bearing False) deliberately: the commanded
            # 0.5 m/s IS MechJeb's own default, so a refusal currently lands on
            # the same value. The point of this fix is that the line EXISTS if
            # the pinned default ever moves, not that it should red a flight.
            if isinstance(want, float):
                mismatched = not (isinstance(back, (int, float))
                                  and not isinstance(back, bool)
                                  and math.isfinite(float(back))
                                  and abs(float(back) - want) <= 1e-6)
            else:
                mismatched = bool(back) != bool(want)
            if mismatched:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn" if load_bearing else "Info", "Landing",
                    "LandingAutopilot.%s READ BACK as %r, not %r"
                    % (label, back, want)))
        try:
            landing.land_untargeted()
        except Exception as exc:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Landing", "land_untargeted() failed: %s" % (exc,)))
            return
        observed, status = self._read_landing_autopilot()
        _stdout_sink(mlib.format_mission_log_line(
            "Info" if observed == 1 else "Warn", "Landing",
            "landing engaged (untargeted); config %s; OBSERVED enabled=%s "
            "status=%s -- the DESCENT supervisor re-reads this channel every "
            "poll, so an engage that did not take is named "
            "landing-autopilot-not-enabled, never assumed away"
            % (" ".join(applied) or "(none applied)", observed,
               status or "?")))

    def _warn_depth_read(self, surface: str, exc: BaseException) -> None:
        """One Warn per run for a dark depth channel (psub_dive): its UNREAD
        sentinels hold the dive machine in place until a phase budget runs out, so the
        fault must name itself."""
        if self._warned_depth_read:
            return
        self._warned_depth_read = True
        _stdout_sink(mlib.format_mission_log_line(
            "Warn", "Telemetry",
            "%s UNREADABLE (%s: %s); the depth channel degrades to its UNREAD "
            "sentinels. Logged once per run."
            % (surface, type(exc).__name__, str(exc)[:160])))

    def _warn_aircraft_read(self, surface: str, exc: BaseException) -> None:
        """One Warn per run for a dark aircraft channel (AIR-1): its NaN sentinels
        keep the machine on the ground (a dark channel before the stage click) or
        wings level (after it), so the fault must name itself."""
        if self._warned_aircraft_read:
            return
        self._warned_aircraft_read = True
        _stdout_sink(mlib.format_mission_log_line(
            "Warn", "Telemetry",
            "%s UNREADABLE (%s: %s); the aircraft channel degrades to its NaN "
            "UNREAD sentinels. Logged once per run."
            % (surface, type(exc).__name__, str(exc)[:160])))

    def _read_landing_autopilot(self) -> Tuple[int, str]:
        """OBSERVED MechJeb LandingAutopilot state as
        ``(enabled_tristate, status)``: enabled is 1 = armed, 0 = down,
        -1 = UNREAD; status is the module's own progress string ("" = unread).

        SURFACE (verified against the INSTALLED pin, not the umbrella clone):
        ``automation/stock-minimal/GameData/kRPC/KRPC.MechJeb.json`` exports
        ``LandingAutopilot_get_Enabled`` and ``LandingAutopilot_get_Status``, so
        the python attributes are ``mech_jeb.landing_autopilot.enabled`` /
        ``.status``. ``Enabled`` is the inherited
        ``MuMech.ComputerModule.Enabled`` re-exposed as a KRPCProperty by
        ``AutopilotModule : KRPCComputerModule``; ``Status`` is
        ``AutopilotModule.Status``. Unlike the NodeExecutor -- whose internal
        State field the wrapper does NOT bind -- the landing module DOES expose
        a status string, so this lane gets both the gate channel and a human
        channel for free.

        Fail-CLOSED to (-1, "") on ANY fault, for the NodeExecutor reason: an
        unread channel must never be read as either "armed" (which would
        suppress the liveness watchdog on a dead descent) or "down" (which would
        fast-fail a healthy one). NOT silent: the -1 sentinel quietly stands the
        whole descent supervisor down, so the FIRST fault emits one Warn naming
        the channel, latched so a permanently dark surface cannot spam a
        multi-thousand-poll flight.

        The two reads share ONE latch and ONE except: they come from the same
        module handle, so a drifted surface breaks both together and two Warns
        would say the same thing twice."""
        try:
            landing = self._mechjeb.landing_autopilot
            enabled = 1 if bool(landing.enabled) else 0
            try:
                status = str(landing.status or "")[:60]
            except Exception:
                status = ""
            return enabled, status
        except Exception as exc:
            if not self._warned_landing_read:
                self._warned_landing_read = True
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Telemetry",
                    "LandingAutopilot.Enabled UNREADABLE (%s: %s); the channel "
                    "degrades to the -1 UNREAD sentinel, which stands the "
                    "DESCENT autopilot supervisor down (no re-issue, no named "
                    "landing-autopilot-not-enabled flake) and leaves the "
                    "altitude-trend watchdog + the descent budget as the only "
                    "bounds. Logged once per run."
                    % (type(exc).__name__, str(exc)[:160])))
            return -1, ""

    def _set_target_docking_port_live(self, sc) -> None:
        """Set the target docking port, resolved LIVE from the rendezvous target
        vessel (flight-13 root cause of EVERY dock failure since flight 7):
        ACTION_SET_TARGET_DOCKING_PORT used to assign the captured self._station_port
        -- a handle captured at STATION-COMMIT, BEFORE the launch_vessel FLIGHT
        reload destroyed/recreated every Part object. The stale handle resolves
        server-side to a destroyed ModuleDockingNode; KSP's SetVesselTarget on a
        destroyed ITargetable silently CLEARS the target (tgtD went None right after
        the set in every flight), and MechJeb then refuses to engage the docking AP
        with no port target (the "enable never took" / benched-NRE family). The
        VESSEL target survived the reload all along, which masked this. Resolve the
        port from sc.target_vessel (alive) instead; keep the captured handle only as
        a last resort when a live vessel target exists; and if there is NO target
        vessel, leave the target alone rather than clobber it with a dead handle."""
        try:
            tv = sc.target_vessel
        except Exception:
            tv = None
        live_port = None
        path = "none"
        if tv is not None:
            try:
                ports = list(tv.parts.docking_ports)
            except Exception:
                ports = []
            states = []
            for p in ports:
                try:
                    states.append(getattr(p.state, "name", ""))
                except Exception:
                    states.append("")
            idx = mlib.pick_ready_port_index(states)
            if idx is not None:
                live_port = ports[idx]
                path = "live-ready" if str(states[idx]).strip().lower() == "ready" else "live-first"
        if live_port is not None:
            sc.target_docking_port = live_port
            self._targeted_port = live_port
            try:
                st = getattr(live_port.state, "name", "?")
            except Exception:
                st = "?"
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "Target",
                "set_target_docking_port: live port via %s state=%s" % (path, st)))
        elif tv is not None and self._station_port is not None:
            # A live target vessel exists but exposed no docking port; the captured
            # handle is the last resort (may be stale, but tv is set so the vessel
            # target is real).
            sc.target_docking_port = self._station_port
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Target",
                "set_target_docking_port: LAST-RESORT captured handle "
                "(target vessel has no live docking port)"))
        else:
            # No target vessel: never clear a working target with a dead handle.
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Target",
                "set_target_docking_port: no live target vessel; leaving target "
                "unchanged (not clobbering with a possibly-dead captured handle)"))

    def _read_docking_state(self, v) -> str:
        """The docking-port state.name (kRPC DockingPortState) normalized to the
        machine's PascalCase, or "" (fail-closed: matches no gate). Resolved LIVE
        from the ACTIVE vessel's ports (flight-13: the captured self._station_port
        is a PRE-reload handle, so its .state read faulted to "" in every
        post-reload flight, blinding the DOCK-done and undock gates). Post-merge the
        active vessel carries BOTH mated ports; any 'docked'/'docking' port is
        authoritative, and a post-undock split reads e.g. 'ready'. Falls back to the
        captured handle only if the active vessel exposes no readable port."""
        try:
            ports = list(v.parts.docking_ports)
        except Exception:
            ports = []
        states = []
        for p in ports:
            try:
                states.append(mlib.normalize_docking_state(getattr(p.state, "name", "")))
            except Exception:
                continue
        states = [s for s in states if s]
        if states:
            for want in (mlib.DOCKING_STATE_DOCKED, mlib.DOCKING_STATE_DOCKING):
                if want in states:
                    return want
            return states[0]
        # Last fallback: the captured handle (may be stale post-reload).
        if self._station_port is not None:
            try:
                return mlib.normalize_docking_state(getattr(self._station_port.state, "name", ""))
            except Exception:
                return ""
        return ""

    def _read_craft_chute_state(self, v) -> str:
        """The active vessel's aggregate stock-parachute state (kRPC
        ParachuteState.name, decompiled KRPC.SpaceCenter.Services.Parts: stowed / armed /
        semi_deployed / deployed / cut) normalized to the machine's PascalCase, or ""
        (fail-closed: matches no gate, so the EVA window can never open on a blind frame).

        The MOST-DEPLOYED port wins across a multi-chute craft: Deployed beats
        SemiDeployed beats everything else. EVA-4's window gates on Deployed, and a craft
        is "under full canopy" as soon as any of its chutes is - a min/first-wins read
        would hide that behind an unrelated stowed spare.

        Resolved LIVE from the active vessel every poll (never a captured handle: the same
        stale-handle trap that blinded the B-DOCK docking gates post-reload)."""
        try:
            chutes = list(v.parts.parachutes)
        except Exception:
            return ""
        states = []
        for p in chutes:
            try:
                states.append(mlib.normalize_parachute_state(getattr(p.state, "name", "")))
            except Exception:
                continue
        states = [s for s in states if s]
        if not states:
            return ""
        for want in (mlib.CHUTE_STATE_DEPLOYED, mlib.CHUTE_STATE_SEMI_DEPLOYED):
            if want in states:
                return want
        return states[0]

    def _read_crew_roster_status(self, sc) -> str:
        """The WATCHED kerbal's roster status, or "" when no watch is armed / the
        read faulted (CL-1).

        `SpaceCenter.GetKerbal(name)` at the pinned kRPC v0.5.4 scans
        `HighLogic.CurrentGame.CrewRoster.Crew` and returns null when no kerbal of
        that name is in it; `CrewMember.RosterStatus` maps stock's
        `ProtoCrewMember.RosterStatus` (Available / Assigned / Dead / Missing).
        Both were verified present at the pinned commit before this was written -
        neither is a newer-kRPC feature.

        THREE distinct outcomes, and keeping them distinct is the point:
          ""            the read RAISED, or no watch is armed. Fail-closed.
          "NotInRoster" GetKerbal returned null - an OBSERVATION, not a failure.
          "<Status>"    the normalized roster status.
        The middle one is what turns a misspelled `crewName` from a mystery
        budget burn into a named terminal, and it is also the reading a kerbal
        would produce if stock ever removed a dead one from the roster outright.

        Resolved LIVE from the connection every poll and never through the active
        vessel: that independence is exactly why this survives the destruction of
        the craft, which is the frame a crew-loss mission most needs it on."""
        name = self._roster_watch_name
        if not name:
            return ""
        try:
            kerbal = sc.get_kerbal(name)
        except Exception:
            return ""
        if kerbal is None:
            return mlib.ROSTER_STATUS_NOT_IN_ROSTER
        try:
            return mlib.normalize_roster_status(getattr(kerbal.roster_status, "name", ""))
        except Exception:
            return ""

    def _read_sibling_situation(self, sc):
        """The WATCHED SIBLING vessel's situation as ``(situation, present)``, or the
        UNREAD pair ``("", -1)`` when no watch is armed / the read faulted (GS-1).

        WHY A MISSION NEEDS THIS AT ALL. GS-1 stages a booster it never flies and then
        has to wait for it to reach the ground, because a sibling still under canopy
        at scene exit closes its recording SubOrbital rather than Landed. kRPC's
        telemetry is active-vessel-scoped, so the only way to see the booster is to
        enumerate `SpaceCenter.vessels` and match by name.

        THREE distinct outcomes, and keeping them distinct is the whole point:
          ("", -1)          the enumeration RAISED, or no watch is armed. Fail-closed:
                            matches no gate, and a caller must neither advance nor
                            erase a streak on it.
          ("", 0)           the enumeration SUCCEEDED and no vessel of that name is in
                            it - an OBSERVATION, not a failure. That is what a
                            DESTROYED booster reads, and it is also what a misspelled
                            watch name reads, which is why the caller is required to
                            have seen `present=1` at least once before treating it as
                            a conclusion.
          ("<Situation>", 1) the live situation of the matched vessel.

        Resolved LIVE from the connection every poll and never through a captured
        handle: the watched vessel is CREATED MID-FLIGHT by a staging split, and a
        handle taken across that split is exactly the stale-handle trap that blinded
        the B-DOCK docking gates post-reload."""
        self._sibling_match = None
        name = self._sibling_watch_name
        if not name:
            return "", -1
        try:
            vessels = list(sc.vessels)
        except Exception:
            return "", -1
        match = None
        faulted = False
        for candidate in vessels:
            try:
                if candidate.name == name:
                    match = candidate
                    break
            except Exception:
                # A PER-VESSEL read fault. It is NOT evidence that this vessel is
                # some other vessel: the name is exactly what could not be read, so
                # the watched one cannot be ruled out. Keep sweeping (the match may
                # still be ahead of us) but remember that the sweep was BLIND.
                faulted = True
                continue
        if match is None and faulted:
            # NOT FOUND, BUT THE SWEEP WAS BLIND somewhere - so "not found" is
            # unproven and this must be the FAULT sentinel, never the
            # enumerated-and-absent OBSERVATION. Returning ("", 0) here would let
            # two such polls satisfy a caller's absent-debounce and conclude a LIVE
            # vessel destroyed; on GS-1 that ends the mission early, the
            # world-mutating tail is skipped, and the scenario reds on a missing
            # reap - a driver fault misattributed as a product red, which is the
            # exact class this lane spent three flights eliminating.
            return "", -1
        if match is None:
            # A CLEAN sweep that did not find the name: a real observation.
            return "", 0
        self._sibling_match = match
        try:
            return str(getattr(match.situation, "name", "")).upper(), 1
        except Exception:
            # Present but unreadable: report presence, withhold the situation.
            return "", 1

    def _read_air_target_channel(self, v):
        """AIR-3's target read: ``(rel_up_north_east, target_parts, own_parts)``.

        The target is the vessel the sibling sweep matched on THIS poll (it must run
        first). ``rel`` is the target's centre of mass in the active vessel's surface
        reference frame (kRPC: x up, y north, z east, origin at the active vessel's
        centre of mass), a NaN triple when there is no match, no active vessel
        (``v`` None, the vessel-lost path) or the read faulted. A part count is -1
        when unread. One Warn per run names the surface that went dark."""
        rel = mlib.NAN3
        target_parts = -1
        own_parts = -1
        target = self._sibling_match
        if target is not None:
            try:
                target_parts = len(target.parts.all)
            except Exception as exc:
                target_parts = -1
                self._warn_air_target_read("target Parts.All", exc)
            if v is not None:
                try:
                    pos = target.position(v.surface_reference_frame)
                    rel = (float(pos[0]), float(pos[1]), float(pos[2]))
                except Exception as exc:
                    rel = mlib.NAN3
                    self._warn_air_target_read("target Position(surface frame)", exc)
        if v is not None:
            try:
                own_parts = len(v.parts.all)
            except Exception as exc:
                own_parts = -1
                self._warn_air_target_read("own Parts.All", exc)
        return rel, target_parts, own_parts

    def _warn_air_target_read(self, surface: str, exc: BaseException) -> None:
        if self._warned_air_target_read:
            return
        self._warned_air_target_read = True
        _stdout_sink(mlib.format_mission_log_line(
            "Warn", "Telemetry",
            "air-target %s UNREADABLE (%s: %s); the channel degrades to its NaN / -1 "
            "UNREAD sentinels, which fail every AIR-3 pursuit and collision gate "
            "CLOSED. Logged once per run." % (surface, type(exc).__name__,
                                              str(exc)[:160])))

    def _read_available_thrust(self, v) -> float:
        """Vessel available thrust with flamed-out engines excluded (todo
        HARNESS-KRPC-FLAMEOUT-BLIND-BAND; rationale on
        mlib.corrected_available_thrust). The raw ``v.available_thrust`` read
        stays direct, so a failure raises into the caller's try exactly as
        before. The per-engine probe runs only when the raw reading is
        positive and ``v.thrust`` is zero (a flamed-out engine produces no
        thrust), and any probe failure returns the raw reading: falling back
        to 0.0 would pop a stage through the flameout watchdog."""
        raw = float(v.available_thrust)
        if not raw > 0.0:
            return raw
        try:
            vessel_thrust = float(v.thrust)
        except Exception:
            return raw
        if not vessel_thrust <= 0.0:
            self._flameout_correction_key = ()
            return raw
        try:
            engines = []
            for e in v.parts.engines:
                if not e.active:
                    continue
                avail = float(e.available_thrust)
                if not avail > 0.0:
                    engines.append(("", True, avail, False))
                    continue
                status_modules = self._engine_status_modules.get(e)
                if status_modules is None:
                    # Module handles live as long as the part, so the name
                    # filter (one RPC per module) runs once per engine.
                    status_modules = [
                        m for m in e.part.modules
                        if m.name in mlib.ENGINE_MODULE_NAMES
                        and m.has_field_with_id(mlib.ENGINE_STATUS_FIELD_ID)]
                    self._engine_status_modules[e] = status_modules
                flamed = any(
                    mlib.engine_status_is_flameout(
                        m.get_field_by_id(mlib.ENGINE_STATUS_FIELD_ID))
                    for m in status_modules)
                title = str(e.part.title) if flamed else ""
                engines.append((title, True, avail, flamed))
        except Exception as exc:
            if not self._warned_flameout_probe:
                self._warned_flameout_probe = True
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Telemetry",
                    "engine flameout probe UNREADABLE (%s: %s); available_thrust "
                    "falls back to the raw kRPC reading, which keeps reporting "
                    "full thrust on an engine flamed out with a propellant "
                    "residual above kRPC's 0.02 HasFuel threshold. Logged once "
                    "per run." % (type(exc).__name__, str(exc)[:160])))
            return raw
        corrected, excluded = mlib.corrected_available_thrust(
            raw, vessel_thrust, engines)
        key = tuple(excluded)
        if key != self._flameout_correction_key:
            self._flameout_correction_key = key
            if excluded:
                _stdout_sink(mlib.format_mission_log_line(
                    "Info", "Telemetry",
                    "available_thrust corrected for flamed-out engine(s) %s: "
                    "raw=%.3f corrected=%.3f (kRPC HasFuel still true, "
                    "ModuleEngines status reads Flame-Out)"
                    % (", ".join(excluded), raw, corrected)))
        return corrected

    def _perform_mj_classic_path_setting(self, action: "mlib.Action") -> None:
        """SET-then-READ-BACK one MechJeb classic-path setting (CS-7's loft): AutoPath
        (bool) or a TurnStart / TurnEnd / TurnShapeExponent / TurnEndAngle value (a
        float, read back within MJ_CLASSIC_READBACK_TOLERANCE relative). KRPC.MechJeb
        surfaces AscentAutopilot.AutoPath, TurnStartAltitude, TurnStartVelocity,
        TurnEndAltitude, TurnShapeExponent and TurnEndAngle (get/set) and
        AutoTurnStartAltitude / AutoTurnEndAltitude (get only). Before AutoPath goes
        off the auto path's own altitudes are read and logged (report only), so a
        flight records the profile it replaced. A refusal withholds the engage, as
        the career setters' does."""
        kind = action.kind
        attr = _MJ_CLASSIC_PATH_ATTRS[kind]
        try:
            if attr not in self._mj_classic_restore:
                self._mj_classic_restore[attr] = getattr(self._ascent, attr)
        except Exception:  # noqa: BLE001
            pass  # an unreadable original is not restored; the write below decides
        try:
            if kind == mlib.ACTION_MJ_SET_AUTO_PATH:
                try:
                    _stdout_sink(mlib.format_mission_log_line(
                        "Info", "MjConfig",
                        "auto path before the loft: auto_turn_start_altitude=%.1f "
                        "auto_turn_end_altitude=%.1f turn_shape_exponent=%.3f"
                        % (float(self._ascent.auto_turn_start_altitude),
                           float(self._ascent.auto_turn_end_altitude),
                           float(self._ascent.turn_shape_exponent))))
                except Exception as exc:  # noqa: BLE001
                    _stdout_sink(mlib.format_mission_log_line(
                        "Info", "MjConfig", "auto path read skipped (%s: %s)"
                        % (type(exc).__name__, str(exc)[:120])))
                want = bool(action.value)
                setattr(self._ascent, attr, want)
                got = bool(getattr(self._ascent, attr))
                ok = got == want
            else:
                want = float(action.value)
                setattr(self._ascent, attr, want)
                got = float(getattr(self._ascent, attr))
                ok = abs(got - want) <= MJ_CLASSIC_READBACK_TOLERANCE * max(1.0, abs(want))
        except Exception as exc:  # noqa: BLE001
            reason = "%s set FAILED (%s: %s)" % (kind, type(exc).__name__, str(exc)[:160])
            self._mj_config_refusal = self._mj_config_refusal or reason
            _stdout_sink(mlib.format_mission_log_line("Warn", "MjConfig", reason))
            return
        if not ok:
            reason = "%s READ BACK as %r, not %r" % (attr, got, want)
            self._mj_config_refusal = self._mj_config_refusal or reason
            _stdout_sink(mlib.format_mission_log_line("Warn", "MjConfig", reason))
            return
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "MjConfig", "%s=%r (read back confirmed)" % (attr, got)))

    def _restore_mj_classic_path(self, context: str) -> None:
        """Write back every classic-path value the loft overwrote (read before each
        write), AutoPath last, and log it. Report only: a failed write is logged as a
        Warn and never raised (the flight goes on; the next loft lane writes its own)."""
        pending = self._mj_classic_restore
        if not pending:
            return
        self._mj_classic_restore = {}
        done, failed = [], []
        for attr in sorted(pending, key=lambda a: a == "auto_path"):
            try:
                setattr(self._ascent, attr, pending[attr])
                done.append("%s=%r" % (attr, pending[attr]))
            except Exception as exc:  # noqa: BLE001
                failed.append("%s (%s: %s)" % (attr, type(exc).__name__, str(exc)[:80]))
        if done:
            _stdout_sink(mlib.format_mission_log_line(
                "Info", "MjConfig", "classic path restored for %s: %s"
                % (context, " ".join(done))))
        if failed:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "MjConfig", "classic path restore failed for %s: %s"
                % (context, "; ".join(failed))))

    def _clear_leftover_skip_circularization(self) -> None:
        """Turn MechJeb's "skip circularization" off when this mission never chose it.

        MechJeb keeps the setting per KSP copy, so a mission that switched it on
        (b4_reentry_career) leaves it on for every later flight of that copy, and the
        next ascent coasts through its apoapsis and never reaches orbit (RACE-33 run
        2026-12-26_2323). Off is MechJeb's own default. Never withholds the engage: a
        failed read or write is only logged."""
        if self._mj_skip_circularization_set:
            return
        try:
            if not self._ascent.skip_circularization:
                return
            self._ascent.skip_circularization = False
            left = bool(self._ascent.skip_circularization)
        except Exception as exc:  # noqa: BLE001
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "MjConfig", "skip_circularization left as it is (%s: %s)"
                % (type(exc).__name__, str(exc)[:160])))
            return
        _stdout_sink(mlib.format_mission_log_line(
            "Warn" if left else "Info", "MjConfig",
            "skip_circularization was on from an earlier flight of this KSP copy: %s"
            % ("could not be turned off" if left else "turned off")))

    def _clear_leftover_autostage_limit(self) -> None:
        """Put MechJeb's autostage limit back to 0 when this mission never chose one.

        The same trap as _clear_leftover_skip_circularization: MechJeb keeps the limit
        in its global settings file too (Persistent TYPE | GLOBAL), so after a mission
        that set it (the career lanes 2, a stock fairing 1) every craft without a
        settings file of its own flies with that limit on this KSP copy, and a craft
        whose stage 0 lights the last engine never lights it. 0 is MechJeb's own
        default. Never withholds the engage: a failed read or write is only logged."""
        if self._mj_autostage_limit_set:
            return
        try:
            staging = self._ascent.staging_controller
            found = int(staging.autostage_limit)
            if found == 0:
                return
            staging.autostage_limit = 0
            left = int(staging.autostage_limit)
        except Exception as exc:  # noqa: BLE001
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "MjConfig", "autostage_limit left as it is (%s: %s)"
                % (type(exc).__name__, str(exc)[:160])))
            return
        _stdout_sink(mlib.format_mission_log_line(
            "Warn" if left else "Info", "MjConfig",
            "autostage_limit was %d from an earlier flight of this KSP copy: %s"
            % (found, "still %d" % left if left else "set back to 0")))

    def _perform_mj_ascent_setting(self, action: "mlib.Action") -> None:
        """SET-then-READ-BACK one MechJeb AscentAutopilot setting (the CS-4 career
        setters). KRPC.MechJeb surfaces, from GameData/kRPC/KRPC.MechJeb.json:
        AscentAutopilot.StagingController.AutostageLimit (SINT32),
        AscentAutopilot.SkipCircularization (BOOL), AscentAutopilot.AscentType
        (SINT32, 0 = classic). A raise or a read-back that disagrees is recorded in
        ``_mj_config_refusal`` (logged Warn) so the engage that follows is
        withheld: a wrong autostage limit would fire the pod's separation in the
        ascent, and a skip that did not take would leave MechJeb trying a node
        circularization the save cannot make."""
        kind = action.kind
        try:
            if kind == mlib.ACTION_MJ_SET_AUTOSTAGE_LIMIT:
                label, want = "autostage_limit", int(action.value)
                self._mj_autostage_limit_set = True
                staging = self._ascent.staging_controller
                staging.autostage_limit = want
                got = int(staging.autostage_limit)
            elif kind == mlib.ACTION_MJ_SET_SKIP_CIRCULARIZATION:
                label, want = "skip_circularization", bool(action.value)
                self._mj_skip_circularization_set = True
                self._ascent.skip_circularization = want
                got = bool(self._ascent.skip_circularization)
            else:
                label, want = "ascent_type", int(action.value)
                self._ascent.ascent_type = want
                got = int(self._ascent.ascent_type)
        except Exception as exc:  # noqa: BLE001
            reason = "%s set FAILED (%s: %s)" % (kind, type(exc).__name__, str(exc)[:160])
            self._mj_config_refusal = self._mj_config_refusal or reason
            _stdout_sink(mlib.format_mission_log_line("Warn", "MjConfig", reason))
            return
        if got != want:
            reason = "%s READ BACK as %r, not %r" % (label, got, want)
            self._mj_config_refusal = self._mj_config_refusal or reason
            _stdout_sink(mlib.format_mission_log_line("Warn", "MjConfig", reason))
            return
        _stdout_sink(mlib.format_mission_log_line(
            "Info", "MjConfig", "%s=%r (read back confirmed)" % (label, got)))

    def _read_nodes(self, control_handle):
        """The maneuver-node list, or the EMPTY-LIST sentinel when kRPC refuses.

        kRPC RAISES rather than returning empty when nodes are unusable:
        "Maneuver node editing is not available" fires for a CAREER save whose
        Tracking Station is not upgraded AND for any vessel sitting PRELAUNCH.
        Both are ordinary states for a pad-start career lane, so the UNGUARDED
        read made three consecutive polls on the pad indistinguishable from a
        genuinely lost vessel - CL-3 died vessel-lost 1.2 s in without ever
        leaving its first phase (run 2026-08-03_1826, INVALID(mission)).

        OPT-IN, DEFAULT OFF, and that default is the whole design. Tolerating the
        refusal is NOT a free widening: before it, ONE field's exception aborted
        the WHOLE telemetry read, so the frame arrived BLIND (vessel_lost,
        roster=UNREAD) and a machine could correctly treat it as proving nothing.
        Degrading the field instead makes the frame COMPLETE AND TRUSTED - which
        is right for a machine that ignores nodes, and WRONG for one whose
        terminal reads the very fields the blind frame used to withhold.

        MEASURED, not theorised. Flipping this on globally broke CL-1-pod-impact,
        a live-proven nightly: with the tolerance its `crew-survived-impact`
        terminal fires 1.9 s in on a craft still SITTING ON THE PAD (situation
        LANDED, roster Assigned, altitude 27 m), because the pad frames it used
        to discard as blind are now believable. Same build, tolerance off:
        `2026-08-04_0538` PASS, 158 s. Tolerance on: `_0535` / `_0536` / `_0541`
        all INVALID. So this is per-mission, and only CL-3 asks for it.

        (CL-1 also has a LATENT defect the masking hid - a craft that never
        launched satisfies "landed with crew alive" trivially, so that terminal
        wants a has-flown precondition. Filed in todo-and-known-bugs.md; NOT
        fixed here, because fixing it is not what makes CL-3 work and this branch
        should not be the one to change CL-1's verdict logic.)

        When tolerated, the empty list is the SAME value a vessel with no pending
        node yields, so node_count=0 / node_dv=NaN / node_ut=NaN keep the
        fail-closed meaning node-gating machines rely on, and the fault never
        counts toward the vessel-lost streak. Warned once per run.
        """
        if not self._tolerate_unreadable_nodes:
            # DEFAULT PATH: propagate, exactly as before this helper existed.
            return control_handle.nodes
        try:
            return control_handle.nodes
        except Exception as exc:
            if not self._warned_nodes_read:
                self._warned_nodes_read = True
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Telemetry",
                    "maneuver-node list UNREADABLE (%s: %s); degrades to the "
                    "EMPTY-LIST sentinel (node_count=0 / node_dv=NaN / "
                    "node_ut=NaN), the same fail-closed reading a vessel with "
                    "no pending node produces. Normal on the pad and for an "
                    "un-upgraded Tracking Station. Logged once per run."
                    % (type(exc).__name__, str(exc)[:160])))
            return []

    def _read_angular_velocity(self, v) -> float:
        """|angular velocity| (rad/s) in the vessel's ORBITAL reference frame --
        the tumble signal (flight-10). The orbital frame excludes body rotation,
        so a stabilized ship reads ~0 and a tumble reads high. Fail-closed NaN on
        any read fault (the DOCK progress watchdog never counts an unread angvel as
        tumble-killed progress)."""
        try:
            av = v.angular_velocity(v.orbital_reference_frame)
            return math.sqrt(sum(float(c) * float(c) for c in av))
        except Exception:
            return float("nan")

    def _read_target_angular_velocity(self, sc) -> float:
        """|angular velocity| (rad/s) of the TARGET vessel in its own orbital frame:
        the targeted vessel, or a targeted docking port's vessel (the DOCK phase
        targets the port). Fail-closed NaN on any read fault or with no target.
        Diagnosability only (a turning target swings its port around)."""
        try:
            tv = sc.target_vessel
            if tv is None:
                tp = sc.target_docking_port
                tv = tp.part.vessel if tp is not None else None
            if tv is None:
                return float("nan")
            av = tv.angular_velocity(tv.orbital_reference_frame)
            return math.sqrt(sum(float(c) * float(c) for c in av))
        except Exception:
            return float("nan")

    def _read_docking_ap_status(self) -> str:
        """MechJeb docking_autopilot.status (KRPC.MechJeb DockingAutopilot.Status),
        truncated to 60 chars; "" (fail-closed) on any read fault. Diagnosability
        only -- what the AP thinks it is doing (the flight-10 blind spot)."""
        try:
            status = self._mechjeb.docking_autopilot.status
            return str(status)[:60] if status else ""
        except Exception:
            return ""

    def _read_active_transfer(self) -> Tuple[bool, float]:
        """(complete, amount) of the in-flight ResourceTransfer, or (False, NaN)
        when there is none / the read faults (fail-closed for the transfer gate)."""
        rt = self._active_transfer
        if rt is None:
            return False, float("nan")
        complete = False
        amount = float("nan")
        try:
            complete = bool(rt.complete)
        except Exception:
            complete = False
        try:
            amount = float(rt.amount)
        except Exception:
            amount = float("nan")
        return complete, amount

    def _ensure_warp_service(self) -> "WarpService":
        if self._warp is None:
            if self._addr is None:
                raise RuntimeError("warp_to_ut before open(): no address")
            host, rpc_port, stream_port = self._addr
            self._warp = WarpService(host, rpc_port, stream_port,
                                     client_name=self._client_name + "-warp")
        return self._warp

    def read_game_paused(self) -> Optional[bool]:
        """KRPC.Paused over the primary connection (the same read
        ``_warp_watchdog`` probes: a dialog pause does not freeze the kRPC
        server). Best-effort: any fault is None, which never trips."""
        conn = self._conn
        if conn is None:
            return None
        try:
            return bool(conn.krpc.paused)
        except Exception:
            return None

    def paused_clock_exempt(self) -> bool:
        warp = self._warp
        return warp is not None and bool(warp.active)

    def _warp_watchdog(self, sc, ut: float) -> None:
        """Per-poll native-warp watchdog (fly-loop contract, research doc):
        while a WarpService warp is active, a game-UT standstill of
        WARP_STALL_WALL_SECONDS first probes KRPC.Paused -- a dialog pause
        does NOT freeze the kRPC server (PauseServerWithGame defaults false),
        so the pause is cleared remotely and the warp resumes -- and cancels
        the warp when the stall has no pause to clear (a wedged continuation
        must never outlive the watchdog). Never raises: every probe is
        best-effort and a failure escalates to the cancel path."""
        warp = self._warp
        if warp is None or not warp.active:
            self._warp_stall.reset()
            return
        if not self._warp_stall.update(time.monotonic(), ut):
            return
        paused = False
        try:
            paused = bool(self._conn.krpc.paused)
        except Exception as exc:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Warp", "watchdog pause probe failed: %s" % (exc,)))
        if paused:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Warp",
                "UT stalled %ds mid-warp with game PAUSED; clearing pause"
                % int(self._warp_stall.stall_seconds)))
            try:
                self._conn.krpc.paused = False
                self._warp_stall.reset()
                return
            except Exception as exc:
                _stdout_sink(mlib.format_mission_log_line(
                    "Warn", "Warp", "unpause failed (%s); cancelling warp" % (exc,)))
        else:
            _stdout_sink(mlib.format_mission_log_line(
                "Warn", "Warp",
                "UT stalled %ds mid-warp (not paused); cancelling warp"
                % int(self._warp_stall.stall_seconds)))
        try:
            warp.cancel(sc)
        finally:
            self._warp_stall.reset()

    def close(self) -> None:
        if self._mj_classic_restore and self._conn is not None:
            try:
                self._restore_mj_classic_path("mission end")
            except Exception:  # noqa: BLE001
                pass
        warp = self._warp
        self._warp = None
        if warp is not None:
            try:
                warp.close()
            except Exception:
                pass
        conn = self._conn
        self._conn = None
        if conn is not None:
            conn.close()


def _situation_name(situation) -> str:
    """Normalize a kRPC VesselSituation enum to the design's UPPER token
    (LANDED / SPLASHED / PRE_LAUNCH / ...). kRPC exposes the enum member's
    ``name`` in lower_snake ('landed', 'splashed'); the design's landed set is
    ('LANDED', 'SPLASHED'), so upper-casing the name lines the two up."""
    name = getattr(situation, "name", None)
    if name is None:
        name = str(situation).rsplit(".", 1)[-1]
    return str(name).upper()


def _read_warp_state(sc):
    """Read (warp_mode, warp_rate) derived from ONE warp_rate sample. The rate
    is read exactly once and the mode classified from THAT sample: reading them
    as two separate RPCs let a ramp crossing 1.0 report mode NONE with a rate
    above 1, which the guard treats as an inconsistent state (Fable review of
    the PR #1328 tail, SF-1: a single-sample false MISSION-FLAKE risked on
    every warp-engagement ramp). Defensive: an unknown surface reports
    (NONE, 1.0)."""
    try:
        rate = float(getattr(sc, "warp_rate", 1.0))
        if not (rate > 1.0):
            return "NONE", rate
        mode = getattr(sc, "warp_mode", None)
        name = getattr(mode, "name", None) or str(mode)
        return ("RAILS" if "rail" in str(name).lower() else "PHYSICS"), rate
    except Exception:
        return "NONE", 1.0


# ---------------------------------------------------------------------------
# Pure ABI version check (design "Connection lifecycle" step 3). Testable.
# ---------------------------------------------------------------------------


def major_minor_mismatch(client_version: str, server_version: str) -> bool:
    """True iff client and server MAJOR.MINOR differ (an ABI-incompatible pair) or
    either version is unparseable (a foreign / unknown server, edge 2/3). A patch
    difference (0.5.4 vs 0.5.3) is NOT a mismatch. On True the mission aborts
    MISSION-ERROR rather than flying against a mismatched RPC surface."""
    c = _major_minor(client_version)
    s = _major_minor(server_version)
    if c is None or s is None:
        return True
    return c != s


def _major_minor(version: str) -> Optional[Tuple[int, int]]:
    parts = str(version or "").strip().split(".")
    if len(parts) < 2:
        return None
    try:
        return (int(parts[0]), int(parts[1]))
    except (TypeError, ValueError):
        return None


# ---------------------------------------------------------------------------
# Diagnostic logging (design "Diagnostic Logging"). The sink is injectable so the
# tests capture lines; default is stdout (captured by run.py into the harness log).
# ---------------------------------------------------------------------------


@dataclass
class MissionLogger:
    """Thin ``[Mission][LEVEL][Phase]`` line emitter (format from
    ``mlib.format_mission_log_line``). ``sink`` is a callable taking one line;
    default writes to stdout. ``rate_limit`` throttles the per-frame telemetry
    line to ~1 Hz keyed by a tag (batch-counting convention: one summary line,
    not one per frame)."""
    sink: Callable[[str], None]
    clock: Callable[[], float]
    _last_emit: dict = None

    def __post_init__(self) -> None:
        if self._last_emit is None:
            self._last_emit = {}

    def emit(self, level: str, phase: str, message: str) -> None:
        self.sink(mlib.format_mission_log_line(level, phase, message))

    def info(self, phase: str, message: str) -> None:
        self.emit("Info", phase, message)

    def warn(self, phase: str, message: str) -> None:
        self.emit("Warn", phase, message)

    def error(self, phase: str, message: str) -> None:
        self.emit("Error", phase, message)

    def verbose(self, phase: str, message: str) -> None:
        self.emit("Verbose", phase, message)

    def verbose_rate_limited(self, key: str, phase: str, message: str,
                             interval: float = 1.0) -> None:
        now = self.clock()
        last = self._last_emit.get(key)
        if last is None or (now - last) >= interval:
            self._last_emit[key] = now
            self.emit("VerboseRateLimited", phase, message)


def _stdout_sink(line: str) -> None:
    sys.stdout.write(line + "\n")


# ---------------------------------------------------------------------------
# Live status file (design-live-observability 2d): the mission atomically
# rewrites results/<runId>_status.json every ~2 s so the supervisor-side
# status.py reads decoded machine state instead of parsing the log tail.
# BEST-EFFORT by contract: every failure is swallowed (a stale/missing status
# file degrades status.py to log parsing; it must NEVER block the fly loop).
# ---------------------------------------------------------------------------


def status_path_for(result_path: str) -> str:
    """Derive the live status-file path from the mission-result path:
    ``<runId>_mission.json`` -> ``<runId>_status.json`` (the shape status.py
    prefers); any other result name gets a ``.status.json`` sibling."""
    if result_path.endswith("_mission.json"):
        return result_path[:-len("_mission.json")] + "_status.json"
    return result_path + ".status.json"


class StatusFileWriter:
    """Cadence-bounded atomic JSON status writer. ``maybe_write(builder)``
    calls the zero-arg ``builder`` only when the interval elapsed (payload
    construction is skipped off-cadence too), serializes deterministically,
    writes ``path + '.tmp'`` and ``os.replace``s it into place (same atomic
    pattern as ``_write_result_file``). Every exception -- builder, dumps,
    filesystem -- is swallowed: the status file is observability, never a
    mission dependency."""

    def __init__(self, path: str,
                 clock: Callable[[], float] = time.monotonic,
                 interval: float = STATUS_WRITE_INTERVAL_SECONDS,
                 base: Optional[Dict] = None) -> None:
        self.path = path
        self.interval = float(interval)
        self._clock = clock
        self._last_write: Optional[float] = None
        self.writes = 0          # diagnostics/tests
        self.failures = 0        # diagnostics/tests
        # Static payload fields (mission name, port) merged into every write.
        self.base: Dict = dict(base or {})
        # Last ~10 sparse event lines (Info/Warn/Error), fed by the logger
        # sink tee run_mission installs; rides the payload's "events" block.
        self.recent_events: deque = deque(maxlen=10)

    def maybe_write(self, builder: Callable[[], Dict]) -> bool:
        """Write if due; True only when a write happened."""
        try:
            now = self._clock()
            if (self._last_write is not None
                    and (now - self._last_write) < self.interval):
                return False
            payload = builder()
            text = json.dumps(payload, sort_keys=True)
            tmp = self.path + ".tmp"
            with open(tmp, "w", encoding="ascii", newline="\n") as fh:
                fh.write(text)
            os.replace(tmp, self.path)
            self._last_write = now
            self.writes += 1
            return True
        except Exception:  # noqa: BLE001 -- best-effort by contract (2d/2e)
            self.failures += 1
            return False


# ---------------------------------------------------------------------------
# Bounded connect + fly loops (I/O; every wait bounded, design "A mission never
# hangs"). Every decision is delegated to mlib.
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class ConnectResult:
    ok: bool
    attempts: int
    connected_seconds: float          # NaN when never connected
    last_error: Optional[str]


def connect_with_retry(
    control: MissionControl, host: str, rpc_port: int, stream_port: int,
    log: MissionLogger,
    budget: float = CONNECT_BUDGET_SECONDS,
    max_attempts: int = CONNECT_MAX_ATTEMPTS,
    backoff: float = CONNECT_BACKOFF_SECONDS,
    clock: Callable[[], float] = time.monotonic,
    sleep: Callable[[float], None] = time.sleep,
) -> ConnectResult:
    """Bounded connect loop (design "Connection lifecycle" step 2). Attempts to
    ``open`` the seam; on each failure ``mlib.decide_connect_retry`` decides RETRY
    (sleep the backoff, try again) vs TIMEOUT (give up). Bounded by BOTH the
    attempt cap and the wall budget, so an unreachable server can never retry
    forever. Returns a ``ConnectResult``; ``ok=False`` maps to
    MISSION-CONNECT-TIMEOUT."""
    start = clock()
    attempts = 0
    last_error: Optional[str] = None
    while True:
        attempts += 1
        try:
            control.open(host, rpc_port, stream_port)
            connected = clock() - start
            log.info("Connect", "connected in %ss attempts=%d serverVersion=%s clientVersion=%s"
                     % (_fmt(connected), attempts, control.server_version, control.client_version))
            return ConnectResult(True, attempts, connected, None)
        except Exception as exc:  # noqa: BLE001 -- any connect failure is a retry candidate
            last_error = "%s: %s" % (type(exc).__name__, exc)
            elapsed = clock() - start
            log.verbose_rate_limited(
                "connect", "Connect",
                "connect attempt=%d/%d elapsed=%s/%s" % (attempts, max_attempts, _fmt(elapsed), _fmt(budget)))
            if mlib.decide_connect_retry(elapsed, attempts, budget, max_attempts) == mlib.CONNECT_RETRY:
                sleep(backoff)
                continue
            log.warn("Connect", "connect timeout after %d attempts / %ss -> %s"
                     % (attempts, _fmt(elapsed), mlib.MISSION_CONNECT_TIMEOUT))
            return ConnectResult(False, attempts, float("nan"), last_error)


def fly_loop(
    control: MissionControl, initial_state, decide, log: MissionLogger,
    deadline: float,
    clock: Callable[[], float] = time.monotonic,
    sleep: Callable[[float], None] = time.sleep,
    poll_interval: float = POLL_INTERVAL_SECONDS,
    settle_frames: int = DEFAULT_SETTLE_FRAMES,
    allow_rails_warp: Union[bool, Callable[[object], bool]] = False,
    max_physics_warp: Union[float, Callable[[object], float]] = 0.0,
    status_writer: Optional[StatusFileWriter] = None,
    wall_budget: Optional[float] = None,
):
    """Drive a mission's ``mlib`` phase machine to completion, bounded by BOTH the
    machine's per-phase budgets (inside ``decide``) AND a wall-clock ``deadline``
    (the ``--budget`` the harness passes). Returns ``(final_state, frames)``.

    Each frame: read a snapshot, feed it to the pure ``decide`` (which returns the
    next state + the actions to perform), execute those actions on the seam, log a
    transition when the phase changes, and rate-limit a telemetry line. The loop
    NEVER blocks unbounded: if the machine wedges without hitting its own phase
    budget (e.g. frozen UT), the wall deadline forces a MISSION-FLAKE naming the
    stuck phase, so the shell always terminates and writes a result.

    Physics-warp guard (design edge 7): each frame the snapshot's warp state is
    checked via the pure ``mlib.is_unexpected_warp`` (PHYSICS warp is never
    permitted; RAILS warp only when ``allow_rails_warp``). An unexpected warp state
    is a determinism violation -> MISSION-FLAKE naming the phase + the warp state,
    with the WARP log line, so a stray high-warp request never silently distorts
    the recorded trajectory.

    On a REAL terminal (LANDED / ORBIT, ``state.verdict is None``) the loop then
    samples a bounded SETTLE-TAIL of ``settle_frames`` more snapshots before
    returning, so the assertion evaluators' K-consecutive debounce has settled
    orbit data (design guardrails: sample only after warp settles, require K
    consecutive in-tolerance snapshots). A flake terminal skips the settle-tail.

    ``wall_budget`` is the ``--budget`` the deadline was derived from, carried
    ONLY so the live status file can publish wall elapsed / remaining / budget
    (audit finding G1). It bounds nothing on its own -- ``deadline`` is still
    the sole authority for the wall reaper."""
    state = initial_state
    frames: List = []
    # Seed the exception-state slot immediately: without this, a raise BEFORE
    # the loop body's first publish (e.g. a malformed build_state result) would
    # attach the PREVIOUS mission's final state to THIS mission's error result
    # (Fable review of the PR #1328 tail, NIT-2).
    _FLY_LOOP_LAST_STATE["state"] = state
    try:
        return _fly_loop_body(control, state, decide, log, deadline, clock, sleep,
                              poll_interval, settle_frames, allow_rails_warp, max_physics_warp, frames,
                              status_writer, wall_budget)
    except Exception as exc:
        # Preserve the ADVANCED machine state for the shell's error result:
        # without this a mid-flight kRPC error reported phasesReached=[] even
        # though the machine had reached CIRCULARIZE (first live B2 run).
        # ``mission_state`` rides the exception; run_mission reads it back.
        if not hasattr(exc, "mission_state"):
            exc.mission_state = _FLY_LOOP_LAST_STATE.get("state", state)  # type: ignore[attr-defined]
        # ... and CLOSE the open warp-utilisation row. _wu_close ran on every
        # normal exit path and none of the raising ones, so a crashed run lost
        # its FINAL phase's row -- exactly the phase whose warp accounting a
        # post-mortem needs. Closing with the last FINITE ut keeps a real game
        # span; the accumulator no-ops when the row is already closed.
        wu = _FLY_LOOP_WU
        if wu is not None:
            wu.close(wu.last_ut)
        raise
    finally:
        # G4 batch summary: ONE line naming how many gate-flip window dumps
        # were emitted vs suppressed, on EVERY exit path (the five returns, the
        # terminal break and the exception unwind), so the rate limit is never
        # silent. Best-effort like every other observability write here.
        limiter = _FLY_LOOP_GATE_DUMPS
        if limiter is not None:
            try:
                log.info("Window", limiter.summary_message())
            except Exception:  # noqa: BLE001 -- observability never breaks a flight
                pass


# The loop body publishes its current state here each frame so the fly_loop
# wrapper can attach it to an escaping exception (single-threaded shell; the
# dict is overwritten per call and read only on the unwind path).
_FLY_LOOP_LAST_STATE: Dict = {}
# Per-phase WARP-UTILISATION accumulator (B12 flight 2 follow-up). The fly loop
# appends one mlib.warp_utilisation_row per phase it leaves; run_mission folds
# the list into the mission result. A module-level accumulator (the same shape
# as _FLY_LOOP_LAST_STATE) keeps _fly_loop_body's signature and every caller
# untouched. THE number it carries is gameSecondsPerWallSecond: B12 flight 2's
# thrashing coast read ~1.3 while issuing 3,603 warp commands, which names the
# defect in one line instead of a 51 MB log grep. The full mission
# time-accounting task owns the richer version (per-warp-mode segments, wall
# attribution across the whole run); this is the cheap slice that pays for the
# incident that motivated it.
_FLY_LOOP_WARP_UTILISATION: List[Dict] = []


class _WarpUtilisation:
    """Per-phase warp accounting for the fly loop, held as an OBJECT rather
    than loop locals so the ``fly_loop`` wrapper can close the open row on the
    EXCEPTION UNWIND.

    Before this, ``_wu_close`` was a closure over ``_fly_loop_body`` locals and
    was called on every NORMAL exit path but none of the raising ones, so a
    crashed run silently lost its FINAL phase's row -- precisely the phase a
    post-mortem needs the warp accounting for. Single-threaded shell; one
    instance is published module-side (mirroring _FLY_LOOP_LAST_STATE) and the
    wrapper closes it if it is still open.
    """

    def __init__(self, clock) -> None:
        self._clock = clock
        self.phase = ""
        self.wall_start = 0.0
        self.ut_start: Optional[float] = None
        self.warp_cmds = 0
        # The subset that actually ARMED warp (mlib.is_warp_arming_command).
        # A cancel-to-1x is a warp command but not an arming one, and that
        # distinction is what separates "this phase tried to warp and got
        # nothing" from "this phase deliberately ran at 1x".
        self.armed_warp_cmds = 0
        # The last FINITE ut seen this phase: the unwind closes with it so the
        # crashing phase still reports a real game span.
        self.last_ut: Optional[float] = None
        self.open = False

    def begin(self, phase: str, ut: Optional[float] = None) -> None:
        self.phase = phase
        self.wall_start = self._clock()
        self.ut_start = ut
        self.last_ut = ut
        self.warp_cmds = 0
        self.armed_warp_cmds = 0
        self.open = True

    def note_ut(self, ut: float) -> None:
        if math.isfinite(ut):
            if self.ut_start is None:
                self.ut_start = float(ut)
            self.last_ut = float(ut)

    def note_warp_command(self, armed: bool = False) -> None:
        self.warp_cmds += 1
        if armed:
            self.armed_warp_cmds += 1

    def close(self, end_ut: Optional[float]) -> None:
        if not self.open:
            return
        self.open = False
        game = ((end_ut - self.ut_start)
                if (end_ut is not None and self.ut_start is not None)
                else float("nan"))
        _FLY_LOOP_WARP_UTILISATION.append(mlib.warp_utilisation_row(
            self.phase, self._clock() - self.wall_start, game, self.warp_cmds,
            self.armed_warp_cmds))


# The live accumulator, published for the fly_loop wrapper's unwind path.
_FLY_LOOP_WU: Optional[_WarpUtilisation] = None


class _GateFlipDumpLimiter:
    """Rate limiter + batch counter for GATE-FLIP event-window dumps (audit
    finding G4). Held as an OBJECT and published module-side for the same
    reason ``_WarpUtilisation`` is: the fly loop has five exit paths (wall
    budget, warp flake, warp-liveness flake, terminal break, exception unwind)
    and the suppression summary must be emitted on ALL of them, so ``fly_loop``
    logs it from a ``finally``.

    Batch-counting convention: no per-item log inside the loop, one summary
    line after it, so the suppression is never silent.

    NOVELTY FIRST (2026-07-26 review, MINOR-7): the FIRST occurrence of each
    ``(phase, gate-field)`` pair is admitted unconditionally and only REPEATS
    face the time limit. The whole 43 MB pathological run contained just 16
    distinct pairs against 7,218 dumps, so the novelty rule is both the bigger
    reduction and the safer one -- a novel flip can never lose its 20-frame
    context, which the time rule alone could not promise.
    """

    # Distinct (phase, field) pairs one flight may admit on novelty. Sized far
    # above the 16 the pathological run produced; a flight that somehow exceeds
    # it simply falls back to the time rule (bounded memory, never unbounded).
    NOVELTY_KEY_CAP = 512

    def __init__(self, interval: float = GATE_FLIP_WINDOW_DUMP_INTERVAL_SECONDS) -> None:
        self.interval = float(interval)
        self.last_dump: Optional[float] = None
        self.emitted = 0
        self.suppressed = 0
        self.novel = 0
        self.seen_keys: set = set()

    def admit(self, now: float, keys: Optional[Sequence[str]] = None) -> bool:
        """True when this gate-flip dump may be emitted; counts either way.

        ``keys`` are this frame's ``mlib.gate_flip_novelty_keys``; any key not
        seen this flight admits unconditionally."""
        fresh = [k for k in (keys or ()) if k not in self.seen_keys]
        first_seen = bool(fresh) and len(self.seen_keys) < self.NOVELTY_KEY_CAP
        if first_seen:
            self.seen_keys.update(fresh)
        if mlib.should_dump_gate_flip_window(now, self.last_dump, self.interval,
                                             first_seen=first_seen):
            self.last_dump = now
            self.emitted += 1
            if first_seen:
                self.novel += 1
            return True
        self.suppressed += 1
        return False

    def summary_message(self) -> str:
        return ("gate-flip window dumps emitted=%d (novel=%d) suppressed=%d "
                "distinctGateKeys=%d (first (phase,field) occurrence always "
                "admitted; repeats rate-limited to %.1fs; phase-transition / "
                "terminal / vessel-lost dumps are never suppressed)"
                % (self.emitted, self.novel, self.suppressed,
                   len(self.seen_keys), self.interval))


# The live gate-flip limiter, published for the fly_loop wrapper's summary.
_FLY_LOOP_GATE_DUMPS: Optional[_GateFlipDumpLimiter] = None


def _fly_loop_body(control, state, decide, log, deadline, clock, sleep,
                   poll_interval, settle_frames, allow_rails_warp, max_physics_warp, frames,
                   status_writer=None, wall_budget=None):
    warp_violations = 0
    # Event-window ring buffer (design-live-observability 2c): the last
    # RING_BUFFER_FRAMES raw snapshots in compact one-line form, dumped ONCE
    # at Verbose on transition / flake / vessel-lost / gate-flip so the
    # frames BETWEEN rate-limited telemetry samples are recoverable post-hoc.
    ring: deque = deque(maxlen=RING_BUFFER_FRAMES)
    # GATE-FLIP window-dump rate limiter (audit finding G4). Published FIRST so
    # the fly_loop wrapper's finally can never log a PRIOR flight's suppression
    # counts if anything below raises during setup.
    global _FLY_LOOP_GATE_DUMPS
    gate_dumps = _GateFlipDumpLimiter()
    _FLY_LOOP_GATE_DUMPS = gate_dumps
    # WARP-UTILISATION accounting (B12 flight 2): wall + game span and warp
    # commands issued per phase. Reset here so a retried mission never
    # inherits a prior attempt's rows.
    global _FLY_LOOP_WU
    del _FLY_LOOP_WARP_UTILISATION[:]
    wu = _WarpUtilisation(clock)
    _FLY_LOOP_WU = wu
    wu.begin(state.phase)
    # NATIVE-WARP LIVENESS EPISODE (reviewer finding, 2026-07-25). Armed only
    # while the machine has a native warp command outstanding, so a deliberate
    # 1x phase (B5's PARK dwell, every B1/B2/B4 phase, the whole FORGE /
    # B-DOCK family, which never set warp_to_cmd) can never trip it. See
    # mlib.warp_liveness_starved.
    wl_wall_start: Optional[float] = None
    wl_ut_start: Optional[float] = None
    # PAUSED-CLOCK WATCHDOG (todo HARNESS-POST-FLIGHT-DIALOG-STALLS): the pure
    # watch mlib.paused_clock_step advances once per poll; see the block note
    # there for the scope rules.
    pc_watch = mlib.PausedClockWatch()
    # FROZEN-TELEMETRY NOTES: lines emitted this flight by
    # mlib.frozen_detector_note, capped at mlib.FROZEN_NOTE_LIMIT.
    frozen_notes = 0

    def _wu_close(end_ut: Optional[float]) -> None:
        wu.close(end_ut)

    while not state.done:
        _FLY_LOOP_LAST_STATE["state"] = state
        if clock() >= deadline:
            log.warn(state.phase, "wall budget elapsed in phase %s -> %s"
                     % (state.phase, mlib.MISSION_FLAKE))
            _dump_event_window(log, state.phase, ring, "wall-budget-flake")
            _wu_close(None)
            return replace(state, verdict=mlib.MISSION_FLAKE, flake_phase=state.phase, done=True), frames
        try:
            snapshot = control.read_snapshot()
        except Exception as exc:  # noqa: BLE001
            if mlib.is_transport_drop_exception(type(exc).__name__):
                raise  # dead connection: the retryable-flake path (edges 5/8)
            # A server-ANSWERED read failure (vessel-state RPC error, e.g. the
            # maneuver-nodes read on a just-destroyed vessel -- seventh live B5
            # flight): tolerate and poll on. Bounded inherently: the control
            # seam's read-fail streak escalates to a vessel_lost snapshot
            # within READ_FAIL_STREAK_LIMIT consecutive failures, so at most
            # two of these continues happen before the machine reaches its
            # honest vessel-lost terminal.
            log.warn(state.phase, "telemetry read failed (%s: %s); polling on"
                     % (type(exc).__name__, str(exc)[:160]))
            sleep(poll_interval)
            continue
        frames.append(snapshot)
        ring.append(mlib.format_snapshot_compact(snapshot))
        wu.note_ut(snapshot.ut)
        # Edge 7: an unexpected physics (or, for B1, any) warp state distorts the
        # flight; flake naming the phase + warp state rather than record a warped
        # run. DEBOUNCED to two CONSECUTIVE violating samples (Fable review of
        # the PR #1328 tail, SF-1/SF-2): TimeWarp.CurrentRate is a jittery,
        # continuously-ramping quantity, so a single sample caught mid-ramp or
        # on a frame-hitch spike must not kill an otherwise clean flight; a
        # REAL unexpected warp state persists across the 0.5s poll gap.
        # `allow_rails_warp` may be a PER-STATE predicate (a callable taking the live
        # machine state): kx_rewind_watch permits rails warp ONLY inside its GS-12
        # loop-arm block and keeps GS-4's no-warp contract everywhere else.
        allow_rails_now = (allow_rails_warp(state) if callable(allow_rails_warp)
                           else allow_rails_warp)
        # `max_physics_warp` may likewise be a PER-STATE callable: the kx shell
        # permits the stock 4x only inside its COAST wait (mission warp policy,
        # 2026-10-01) and keeps physics warp a flake everywhere else.
        max_physics_now = (max_physics_warp(state) if callable(max_physics_warp)
                           else max_physics_warp)
        if mlib.is_unexpected_warp(snapshot.warp_mode, snapshot.warp_rate, allow_rails_now,
                                   max_physics_warp=max_physics_now):
            warp_violations += 1
            log.warn(state.phase, "unexpected %s-warp x%s in phase %s (allow_rails=%s) strike %d/2"
                     % (snapshot.warp_mode, _fmt(snapshot.warp_rate), state.phase,
                        allow_rails_now, warp_violations))
            if warp_violations >= 2:
                log.warn(state.phase, "unexpected warp persisted 2 consecutive samples -> %s"
                         % (mlib.MISSION_FLAKE,))
                _dump_event_window(log, state.phase, ring, "warp-flake")
                _wu_close(snapshot.ut if math.isfinite(snapshot.ut) else None)
                return replace(state, verdict=mlib.MISSION_FLAKE, flake_phase=state.phase, done=True), frames
        else:
            warp_violations = 0
        # PAUSED-CLOCK WATCHDOG. A game paused with UT frozen stops every GAME-time
        # phase budget, and the frozen-telemetry detector ignores a stopped clock,
        # so without this the mission rides a FlightResultsDialog pause to the
        # wall reaper. The pause RPC is spent only on a poll whose UT
        # did not move, so a healthy flight issues no extra read. A vessel_lost
        # snapshot re-arms the watch and is left to the machine's own loss
        # terminal. The wall clock is read only on a paused frozen poll, so a
        # control that never reports a pause (every fake) keeps its clock read
        # sequence unchanged.
        if snapshot.vessel_lost:
            pc_watch = mlib.PausedClockWatch()
        else:
            pc_exempt = (control.paused_clock_exempt()
                         or bool(getattr(state, "game_pause_owned", False)))
            pc_paused = (control.read_game_paused()
                         if not pc_exempt and mlib.paused_clock_needs_probe(
                             pc_watch, snapshot.ut)
                         else None)
            pc_wall = clock() if pc_paused is True else float("nan")
            pc_prev = pc_watch
            pc_watch, pc_reading = mlib.paused_clock_step(
                pc_watch, snapshot.ut, pc_paused, pc_wall, exempt=pc_exempt)
            if pc_prev.paused_since is None and pc_watch.paused_since is not None:
                log.info(state.phase,
                         "gate %s armed | game PAUSED with UT frozen at %s "
                         "limit=%.0fs"
                         % (mlib.PAUSED_CLOCK_GIVEUP, _fmt(snapshot.ut),
                            mlib.PAUSED_CLOCK_WALL_SECONDS))
            elif pc_prev.paused_since is not None and pc_watch.paused_since is None:
                log.info(state.phase,
                         "gate %s cleared | ut=%s paused=%s exempt=%s"
                         % (mlib.PAUSED_CLOCK_GIVEUP, _fmt(snapshot.ut),
                            pc_paused, pc_exempt))
            if pc_reading.tripped:
                reason = mlib.format_paused_clock_reason(state.phase, pc_reading)
                log.warn(state.phase,
                         "gate %s TRIP | frozenUt=%s pausedFor=%.1fs limit=%.0fs "
                         "-> %s"
                         % (mlib.PAUSED_CLOCK_GIVEUP, _fmt(pc_reading.frozen_ut),
                            pc_reading.paused_seconds,
                            mlib.PAUSED_CLOCK_WALL_SECONDS, reason))
                _dump_event_window(log, state.phase, ring, "paused-clock")
                _wu_close(snapshot.ut if math.isfinite(snapshot.ut) else None)
                return mlib.paused_clock_terminal(state, reason), frames
        prev_state = state
        prev_phase = state.phase
        state, actions = decide(state, snapshot)
        # Re-publish post-decide: a perform() failure below must report the
        # phase the machine had ALREADY entered this frame.
        _FLY_LOOP_LAST_STATE["state"] = state
        # Frozen-telemetry reset / within-tolerance note: names the field that
        # broke (or would have broken) a frozen run. Silent on a healthy
        # flight, so no clock read and no line there; capped per flight.
        frozen_note = mlib.frozen_detector_note(prev_state, state, snapshot)
        if frozen_note is not None:
            frozen_notes += 1
            if frozen_notes <= mlib.FROZEN_NOTE_LIMIT:
                log.info(state.phase, frozen_note)
            elif frozen_notes == mlib.FROZEN_NOTE_LIMIT + 1:
                log.info(state.phase,
                         "frozen-telemetry notes reached %d this flight; "
                         "further notes suppressed" % mlib.FROZEN_NOTE_LIMIT)
        if state.phase != prev_phase:
            _wu_close(snapshot.ut if math.isfinite(snapshot.ut) else None)
            wu.begin(state.phase,
                     float(snapshot.ut) if math.isfinite(snapshot.ut) else None)
            # avThr rides every transition line: the B-DOCK SEPARATE->ORBIT /
            # SEPARATE->PHASING handoff must show the orbital stage still has
            # thrust for the rendezvous (available_thrust > 0), and it is a cheap
            # diagnosability channel for every other transition too.
            log.info(state.phase, "phase %s -> %s ut=%s alt=%s ap=%s vsurf=%s avThr=%s%s"
                     % (prev_phase, state.phase, _fmt(snapshot.ut), _fmt(snapshot.altitude),
                        _fmt(snapshot.apoapsis), _fmt(snapshot.vertical_speed),
                        _fmt(snapshot.available_thrust),
                        mlib.format_split_channels(snapshot)))
        # GATE-EVIDENCE lines (design-live-observability 2b): every sparse
        # machine latch/gate flip logs the exact values that decided it, on
        # the frame it happened -- a single-frame transient (e.g. the
        # attitude-error dip that opens the throttle gate between telemetry
        # samples) is loud by definition, independent of any rate limit.
        gate_changes = mlib.diff_machine_state(prev_state, state)
        # The two split channels (vessels= / parts=) ride the gate, telemetry
        # and transition lines whenever they were read, so a separation that
        # did not certify shows both counts next to the baselines the machine
        # line carries. Empty when unread: a mission that does not opt in to
        # read_docking keeps byte-identical lines.
        split_token = mlib.format_split_channels(snapshot)
        for change in gate_changes:
            log.info(state.phase,
                     "gate %s | ut=%s alt=%s nodeDv=%s apErr=%s thr=%s avThr=%s "
                     "nextPe=%s warp=%sx%s%s"
                     % (change, _fmt(snapshot.ut), _fmt(snapshot.altitude),
                        _fmt(snapshot.node_dv), _fmt(snapshot.ap_error),
                        _fmt(snapshot.throttle), _fmt(snapshot.available_thrust),
                        _fmt(snapshot.next_pe), snapshot.warp_mode,
                        _fmt(snapshot.warp_rate), split_token))
        for action in actions:
            if action.kind in (mlib.ACTION_WARP_TO_UT, mlib.ACTION_CANCEL_WARP,
                               mlib.ACTION_SET_RAILS_WARP):
                wu.note_warp_command(
                    armed=mlib.is_warp_arming_command(action.kind, action.value))
            control.perform(action)
            log.info(state.phase, "action %s value=%s%s"
                     % (action.kind, _fmt(action.value),
                        (" text=%s" % action.text) if getattr(action, "text", None) else ""))
            # A seam step's perform() blocked until its terminal: re-arm the
            # paused-clock watch so that wall time never counts as a stall.
            if action.kind in mlib.PAUSED_CLOCK_REARM_ACTION_KINDS:
                pc_watch = mlib.PausedClockWatch()
        # NATIVE-WARP LIVENESS FLOOR (reviewer finding, 2026-07-25). The thrash
        # watchdog inside the machine bounds a warp being RE-ISSUED; nothing
        # bounded a warp armed ONCE that simply crawls. The warp-stall watchdog
        # needs UT to FREEZE for WARP_STALL_WALL_SECONDS (a crawling warp
        # advances UT), and a GAME-time phase budget is either advanced by the
        # crawl or -- for CORRECTION-BURN's aim-warp -- suppressed outright, so
        # the only thing left was the generic un-named wall reaper.
        #
        # The episode is armed by the MACHINE's own outstanding native warp
        # command, so a deliberate 1x phase can never trip it, and it is reset
        # whenever the command clears (arrival, cancel, phase exit).
        #
        # The `wl_ut_start is None` re-stamp closes a FAIL-OPEN hole (2026-07-26
        # review): if `snapshot.ut` read non-finite on the very frame the
        # episode armed, the UT baseline was never taken and NO later branch
        # took it either -- the judging branch requires it non-None -- so the
        # floor stayed disarmed for the whole episode, until warp_to_cmd
        # cleared. A liveness guard that fails open on its own arming frame is
        # worse than no guard, because the roadmap counts it as covering the
        # shape. The re-stamp also RESETS the wall clock, so the judged window
        # always starts from a frame with a real UT and can never bill the
        # blind frames against the ratio.
        armed = getattr(state, "warp_to_cmd", None) is not None
        if not armed:
            wl_wall_start = None
            wl_ut_start = None
        elif wl_wall_start is None:
            wl_wall_start = clock()
            wl_ut_start = (float(snapshot.ut) if math.isfinite(snapshot.ut)
                           else None)
        elif wl_ut_start is None:
            wl_wall_start = clock()
            wl_ut_start = (float(snapshot.ut) if math.isfinite(snapshot.ut)
                           else None)
        elif math.isfinite(snapshot.ut):
            wl_wall = clock() - wl_wall_start
            wl_game = float(snapshot.ut) - wl_ut_start
            if mlib.warp_liveness_starved(wl_game, wl_wall):
                reason = ("phase %s: %s (a native warp has been armed for "
                          "%.0f wall-s and advanced only %.0f game-s = "
                          "%.2f game-s/wall-s, floor %.1f; warp=%sx%s "
                          "warpTo=%s ut=%s). The warp is running but not "
                          "warping."
                          % (state.phase, mlib.WARP_LIVENESS_GIVEUP, wl_wall,
                             wl_game, wl_game / wl_wall if wl_wall else 0.0,
                             mlib.WARP_LIVENESS_MIN_RATIO, snapshot.warp_mode,
                             _fmt(snapshot.warp_rate),
                             _fmt(snapshot.warping_to), _fmt(snapshot.ut)))
                log.warn(state.phase, reason)
                _dump_event_window(log, state.phase, ring, "warp-liveness-flake")
                _wu_close(float(snapshot.ut))
                # LEAVE NOTHING WARPED BEHIND (2026-07-26 review round 2). This
                # terminal fires ONLY while a native warp is armed, so it is the
                # one fly-loop terminal guaranteed to end on a warping game --
                # and the game IS driven afterwards. The shipped comment here
                # claimed "nothing drives the game afterwards: run_mission
                # evaluates, closes, and run.py kills the process for the
                # retry", and that is FALSE: hlib classifies StopRecording and
                # FlushAndQuit as TAIL_ROLE_CLEANUP (hlib.TAIL_ROLE_CLEANUP,
                # IMPLEMENTED_SEAM_VERBS) and hlib.plan_unmet_mission_tail
                # drives those verbs after ANY unmet mission -- MISSION-FLAKE
                # included, since MISSION_VERDICT_SUBKINDS maps it to
                # autopilot-flake exactly like an ASSERT-FAIL. Observed in a
                # live suite run: "mission UNMET verdict=... driving cleanup
                # [0006:StopRecording, 0008:FlushAndQuit]". Driving the seam
                # against a rails-warping game is the one thing every machine
                # terminal is careful not to do (mlib._b5_stop_all_warp), so
                # this terminal owes the same teardown.
                #
                # It is performed INLINE and BEST-EFFORT. The cancel itself is
                # bounded and near-unraisable by construction (WarpService.cancel
                # try/excepts the socket close, joins the daemon thread with
                # WARP_CANCEL_JOIN_SECONDS, and try/excepts the factor reset),
                # but perform() still reads space_center / active_vessel over the
                # primary connection, so the whole call sits under a bare except:
                # an RPC that dies on a degraded connection must NEVER escape as
                # a post-connect drop and destroy the named give-up, which is the
                # entire value of this terminal. A failed teardown is logged and
                # the named verdict is returned anyway.
                #
                # HONEST SCOPE: the other two fly-loop terminals (the wall reaper
                # and the unexpected-warp flake) still return without a teardown.
                # That is a KNOWN residual, filed in todo-and-known-bugs.md, not
                # a claim of parity -- the unexpected-warp flake in particular
                # fires with a warp active by definition. Pinned by
                # test_shells.WarpLivenessRealMachineTests.
                torn_down = False
                try:
                    control.perform(mlib.Action(mlib.ACTION_CANCEL_WARP))
                    torn_down = True
                    log.info(state.phase,
                             "warp-liveness give-up: cancelled the armed native "
                             "warp before returning (leave nothing warped behind)")
                except Exception as exc:  # noqa: BLE001
                    log.warn(state.phase,
                             "warp-liveness give-up: warp teardown failed "
                             "(%s: %s); returning the named give-up anyway"
                             % (type(exc).__name__, str(exc)[:160]))
                terminal = dict(verdict=mlib.MISSION_FLAKE,
                                flake_phase=state.phase, done=True)
                # The machine's own expectation follows the game, and ONLY when
                # the cancel actually landed: a terminal that tore the warp down
                # must not return a state still claiming one is armed
                # (mlib._b5_stop_all_warp clears exactly these two), and one
                # whose cancel FAILED must not claim it did. getattr-generic for
                # the same reason as flake_reason below.
                if torn_down:
                    if hasattr(state, "warp_to_cmd"):
                        terminal["warp_to_cmd"] = None
                    if hasattr(state, "warp_cmd"):
                        terminal["warp_cmd"] = 0
                # Every machine that can arm a native warp carries
                # flake_reason today; stay getattr-generic anyway so a future
                # one cannot turn this give-up into a TypeError.
                if hasattr(state, "flake_reason"):
                    terminal["flake_reason"] = reason
                return replace(state, **terminal), frames
        # AIR-3 RELEASE diagnostic (the 2026-11-17 re-flights loitered the whole
        # 600 s ASCEND bound with no line naming the release gate that held): the
        # machine's own whitespace-free kv line of every release gate's reading,
        # the ready streak, the roll-out latch and the loiter point, on the
        # telemetry cadence. Gated on the AIR-3 machine field (empty outside ASCEND),
        # so every other mission's log is byte-identical.
        release_note = getattr(state, "release_note", "")
        if release_note:
            log.verbose_rate_limited("release", state.phase, release_note)
        # MATCH-VELOCITY diagnostic (flight-5: the phase had NO per-frame line, so
        # a stuck rel-speed silently ate the whole wall). Rate-limited per-phase
        # key carrying the fields the gate reads, so a stall is greppable + rides
        # the status file (targetDistance / targetRelSpeed added to snapshot_dict).
        if state.phase == mlib.BDOCK_MATCH_VELOCITY:
            log.verbose_rate_limited(
                "match", state.phase,
                "match-velocity tgtDist=%s tgtRelV=%s nodes=%d nodeDv=%s ut=%s"
                % (_fmt(snapshot.target_distance), _fmt(snapshot.target_rel_speed),
                   snapshot.node_count, _fmt(snapshot.node_dv), _fmt(snapshot.ut)))
        # DOCK diagnostic (flight-10: the operator watched a tumble for ~28 min
        # with DOCK logging NOTHING between entry and the give-up dump). Rate-
        # limited per-phase key carrying the prox-ops signature (tumble / control /
        # AP status) so a stall is greppable + rides the status file.
        if state.phase == mlib.BDOCK_DOCK:
            log.verbose_rate_limited(
                "dock", state.phase,
                "dock dist=%s relSpd=%s dockState=%s angVel=%s tgtAngVel=%s sas=%s "
                "rcs=%s apStatus=%s apEnabled=%s ut=%s"
                % (_fmt(snapshot.target_distance), _fmt(snapshot.target_rel_speed),
                   snapshot.docking_state or "?", _fmt(snapshot.angular_velocity),
                   _fmt(snapshot.target_angular_velocity),
                   snapshot.sas_enabled, snapshot.rcs_enabled,
                   snapshot.docking_ap_status or "?", snapshot.mj_docking_enabled,
                   _fmt(snapshot.ut)))
        if state.phase == mlib.SPAIR_RT_FRONT:
            log.verbose_rate_limited(
                "front", state.phase,
                "front leg=%s port=%s portVel=%s portAxis=%s angVel=%s mono=%s ut=%s"
                % (state.rt_front_leg or "?",
                   *(",".join(_fmt(c) for c in t) for t in (
                       snapshot.target_port_position, snapshot.target_port_velocity,
                       snapshot.target_port_axis)),
                   _fmt(snapshot.angular_velocity), _fmt(snapshot.monopropellant),
                   _fmt(snapshot.ut)))
        # DESCENT diagnostic (the B13/B14 landing lane; same rationale as the
        # MATCH-VELOCITY and DOCK lines above -- a phase whose actor is a MechJeb
        # module we do not own must never be silent between its entry and its
        # give-up). Carries the module's OWN status string, which is the first
        # question asked of a descent that reads ENABLED and is not descending;
        # whitespace is collapsed so the line stays kv-parseable.
        #
        # GATED ON THE MACHINE FIELD, NOT THE PHASE NAME. "DESCENT" is NOT unique
        # to this lane: B1's pad hop, B4's suborbital lane and EVA-4 all have a
        # phase of that name, and none of them has a landing autopilot to report
        # on. `landing_engaged` exists only on the B5 state and is only ever True
        # inside the landing tail, so those three missions' logs stay
        # byte-identical.
        if getattr(state, "landing_engaged", False) and state.phase == mlib.B5_DESCENT:
            log.verbose_rate_limited(
                "descent", state.phase,
                "descent landAP=%d landStatus=%s alt=%s vspd=%s hspd=%s "
                "thr=%s situation=%s body=%s warp=%sx%s ut=%s"
                % (snapshot.landing_ap_enabled,
                   "_".join((snapshot.landing_ap_status or "?").split()),
                   _fmt(snapshot.altitude), _fmt(snapshot.vertical_speed),
                   _fmt(snapshot.horizontal_speed), _fmt(snapshot.throttle),
                   snapshot.situation or "?", snapshot.body or "?",
                   snapshot.warp_mode, _fmt(snapshot.warp_rate),
                   _fmt(snapshot.ut)))
        # alt/vspeed/body/nodes ride the line too: B4 attempt-1 (2026-07-21)
        # stalled in REENTRY with a line that omitted altitude, leaving
        # frozen-physics vs normal-coast undiagnosable from the log. Log what
        # the machines gate on.
        # The OPT-IN telemetry tail: nodeExec= (the OBSERVED MechJeb
        # NodeExecutor.Enabled tri-state) and ttPe= (the periapsis clock the
        # capture warp gates on) are each appended ONLY when their channel was
        # actually read, so every mission that reads neither keeps a
        # byte-identical telemetry line. (Named opt_token, not node_exec_token:
        # it has carried more than the executor since the periapsis clock
        # landed.)
        opt_token = ("" if snapshot.node_executor_enabled < 0
                     else (" nodeExec=%d" % snapshot.node_executor_enabled))
        if math.isfinite(snapshot.time_to_periapsis):
            opt_token += " ttPe=%s" % _fmt(snapshot.time_to_periapsis)
        # LANDING lane (B13/B14): the OBSERVED autopilot tri-state and the
        # horizontal speed, each appended ONLY when its channel was read, so
        # every mission that does not opt in keeps a byte-identical line. Both
        # are GATE inputs (landing-autopilot-not-enabled reads the first, the
        # settled-touchdown gate reads the second), and the standing rule is to
        # log what you gate on. The AP STATUS STRING is deliberately NOT here:
        # it contains spaces, and parse_kv_tokens splits on whitespace, so it
        # rides its own DESCENT line below instead of corrupting this one.
        if snapshot.landing_ap_enabled >= 0:
            opt_token += " landAP=%d" % snapshot.landing_ap_enabled
        if math.isfinite(snapshot.horizontal_speed):
            opt_token += " hspd=%s" % _fmt(snapshot.horizontal_speed)
        # AIRCRAFT channel (AIR-1): the guidance inputs, each only when read.
        for _key, _val in (("hdg", snapshot.heading), ("roll", snapshot.roll),
                           ("lat", snapshot.latitude), ("lon", snapshot.longitude),
                           ("srfSpd", snapshot.surface_speed)):
            if math.isfinite(_val):
                opt_token += " %s=%s" % (_key, _fmt(_val))
        opt_token += split_token
        log.verbose_rate_limited(
            "telemetry", state.phase,
            "telemetry ap=%s pe=%s ecc=%s inc=%s alt=%s vspd=%s body=%s nodes=%d "
            "nodeDv=%s nodeUt=%s tts=%s nextBody=%s nextPe=%s warpTo=%s lf=%s "
            "ec=%s thr=%s avThr=%s situation=%s chute=%s warp=%sx%s apErr=%s ut=%s%s"
            % (_fmt(snapshot.apoapsis), _fmt(snapshot.periapsis), _fmt(snapshot.eccentricity),
               _fmt(snapshot.inclination), _fmt(snapshot.altitude),
               _fmt(snapshot.vertical_speed), snapshot.body or "?", snapshot.node_count,
               _fmt(snapshot.node_dv), _fmt(snapshot.node_ut), _fmt(snapshot.time_to_soi),
               snapshot.next_body or "?", _fmt(snapshot.next_pe),
               _fmt(snapshot.warping_to), _fmt(snapshot.liquid_fuel),
               _fmt(snapshot.electric_charge), _fmt(snapshot.throttle),
               _fmt(snapshot.available_thrust), snapshot.situation,
               snapshot.craft_chute_state or "-", snapshot.warp_mode,
               _fmt(snapshot.warp_rate), _fmt(snapshot.ap_error), _fmt(snapshot.ut),
               opt_token))
        # MACHINE-STATE line (design-live-observability 2a): the decision
        # state verbatim on a ~5 s cadence, so an operator report maps to
        # machine state without inference.
        log.verbose_rate_limited(
            "machine", state.phase,
            mlib.format_machine_state(state, snapshot.ut),
            interval=MACHINE_STATE_INTERVAL_SECONDS)
        # Event-window dump (2c): once per trigger frame, most significant
        # reason wins (a terminal frame usually also flips gates).
        dump_reason = None
        if state.done and getattr(state, "verdict", None) is not None:
            dump_reason = "terminal-%s" % state.verdict
        elif snapshot.vessel_lost:
            dump_reason = "vessel-lost"
        elif state.phase != prev_phase:
            dump_reason = "phase-transition"
        elif gate_changes:
            dump_reason = "gate-flip"
        if dump_reason is not None:
            # G4: gate-flip is the ONLY rate-limited trigger. Everything else
            # here (terminal-*, vessel-lost, phase-transition) is sparse by
            # construction and stays unconditional. A gate-flip whose
            # (phase, field) pair is new this flight is admitted unconditionally
            # too (MINOR-7); only repeats face the time limit.
            if dump_reason != "gate-flip" or gate_dumps.admit(
                    clock(),
                    mlib.gate_flip_novelty_keys(state.phase, gate_changes)):
                _dump_event_window(log, state.phase, ring, dump_reason)
        # LIVE STATUS FILE (2d): atomic best-effort rewrite every ~2 s; the
        # builder only runs when the write is due, and every failure is
        # swallowed inside maybe_write (never blocks the fly loop).
        if status_writer is not None:
            status_writer.maybe_write(
                lambda: _build_status_payload(status_writer, state, snapshot,
                                              deadline=deadline, clock=clock,
                                              wall_budget=wall_budget, wu=wu))
        if state.done:
            _wu_close(snapshot.ut if math.isfinite(snapshot.ut) else None)
            break
        sleep(poll_interval)

    # Settle-tail (real terminal only): gather K-ish settled samples for debounce.
    # A machine sets skip_settle_tail when its terminal makes the tail worthless or
    # harmful, for two DIFFERENT reasons: B1's DOWN terminal (operator decision
    # 2026-07-20 option A) because the vessel is GONE and the tail would only gather
    # vessel_lost / garbage frames, and EVA-4's EVA-WINDOW terminal because the craft is
    # ALIVE, AIRBORNE and still sinking - every settle sample would spend altitude the
    # kerbal needs for its own canopy before the seam's time-critical EvaExit runs.
    # LANDED / ORBIT / SPLASHDOWN keep the tail.
    if state.verdict is None and getattr(state, "skip_settle_tail", False):
        log.info(state.phase, "settle tail skipped: terminal opts out "
                              "(skip_settle_tail set)")
    elif state.verdict is None:
        for _ in range(max(0, settle_frames)):
            if clock() >= deadline:
                break
            snapshot = control.read_snapshot()
            frames.append(snapshot)
            log.verbose_rate_limited(
                "settle", state.phase,
                "settle ap=%s pe=%s ecc=%s inc=%s situation=%s"
                % (_fmt(snapshot.apoapsis), _fmt(snapshot.periapsis), _fmt(snapshot.eccentricity),
                   _fmt(snapshot.inclination), snapshot.situation))
            sleep(poll_interval)
    return state, frames


def _dump_event_window(log, phase: str, ring, reason: str) -> None:
    """Dump the event-window ring buffer ONCE at Verbose (design 2c): a
    header naming the trigger + one compact line per buffered frame, oldest
    first. Bounded by RING_BUFFER_FRAMES; triggers are sparse by contract."""
    lines = list(ring)
    log.verbose(phase, "window dump reason=%s frames=%d (oldest first)"
                % (reason, len(lines)))
    for index, line in enumerate(lines):
        log.verbose(phase, "window[%02d/%d] %s" % (index + 1, len(lines), line))


def _build_status_payload(status_writer: "StatusFileWriter", state,
                          snapshot, deadline: Optional[float] = None,
                          clock: Optional[Callable[[], float]] = None,
                          wall_budget: Optional[float] = None,
                          wu: Optional["_WarpUtilisation"] = None) -> Dict:
    """The live status-file payload (design 2d): static base fields + phase +
    machine-state dict + decoded snapshot + the last sparse events, PLUS the
    WALL accounting (audit finding G1) and the OPEN phase's live warp
    utilisation (G2). Pure apart from the wall timestamp.

    Why the wall block is here: every phase budget in this system is GAME time,
    so a mission could burn 57% of its WALL budget in one phase while every
    displayed budget read ~7.5% consumed -- which is exactly how a B12 run died
    on ``mission-budget-expired`` with no warning anywhere in the live surface.
    ``deadline`` and ``wall_budget`` are the two numbers the fly loop was
    already holding; nothing new is measured.
    """
    payload = dict(status_writer.base)
    payload["schema"] = 1
    payload["wallWritten"] = time.time()
    payload["phase"] = getattr(state, "phase", "?")
    payload["phasesReached"] = list(getattr(state, "phases_reached", ()))
    verdict = getattr(state, "verdict", None)
    if verdict is not None:
        payload["verdict"] = verdict
    now = clock() if clock is not None else None
    payload.update(mlib.wall_budget_block(
        now if now is not None else float("nan"), deadline, wall_budget))
    # G2: the OPEN phase's live {wall, game, ratio}. Same row shape the mission
    # result's per-phase warpUtilisation block uses, so the live number and the
    # post-hoc number are the same quantity read at different times.
    phase_wall: Optional[float] = None
    if wu is not None and now is not None and wu.open:
        phase_wall = round(now - wu.wall_start, 3)
        game = ((float(snapshot.ut) - wu.ut_start)
                if (wu.ut_start is not None and math.isfinite(snapshot.ut))
                else float("nan"))
        payload["phaseWarp"] = mlib.warp_utilisation_row(
            wu.phase, now - wu.wall_start, game, wu.warp_cmds,
            wu.armed_warp_cmds)
    payload["phaseWallSeconds"] = phase_wall
    payload["machine"] = mlib.machine_state_dict(state, snapshot.ut)
    payload["snapshot"] = mlib.snapshot_dict(snapshot)
    payload["events"] = list(status_writer.recent_events)
    return payload


# ---------------------------------------------------------------------------
# Mission spec (the per-mission wiring b1_pad_hop / b2_lko_ascent supply) + the
# generic runner that flies it. This is the whole mission control flow; the two
# shells just build a MissionSpec and call run_mission.
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class MissionSpec:
    """Everything the generic runner needs to fly one mission, supplied by the
    concrete shell (b1/b2):
      - ``name``:        the mission id written into the result.
      - ``build_state``: params-dict -> the mlib initial phase-machine state.
      - ``decide``:      the mlib per-frame decision fn ``(state, snapshot) -> (state, actions)``.
      - ``evaluate``:    ``(frames, params, state) -> list[mlib.AssertionOutcome]``.
        ``state`` is the TERMINATED phase-machine state (carried evidence: B1's
        DOWN terminal, B4's phases_reached / chute_deployed); shells that only
        need frames accept and ignore it (``state=None`` default).
      - ``make_control``: () -> a real MissionControl (KrpcMissionControl); tests
        inject their own control and never call this.
      - ``allow_rails_warp``: a bool, or a callable ``(state) -> bool`` evaluated per
        frame on the live machine state; whether RAILS warp is a PERMITTED warp state for this
        mission's fly loop (design edge 7). B1 never leaves the atmosphere (False); B2
        permits RAILS on its exo-atmospheric coast (True). PHYSICS warp has its own
        bound, ``max_physics_warp``. An unexpected warp state flakes the mission.
    """
    name: str
    build_state: Callable[[dict], object]
    decide: Callable
    evaluate: Callable
    make_control: Callable[[], MissionControl]
    allow_rails_warp: Union[bool, Callable[[object], bool]] = False
    # Highest PERMITTED physics-warp rate (0.0 = never), or a callable of the
    # live state (the raw-kRPC hops: 2x under a settled canopy only). B2
    # sets 2.0: MechJeb's AscentAutopilot engages its own 2x physics warp
    # during ascent and KRPC.MechJeb 0.8.1 exposes no toggle for it (observed
    # live 2026-07-20). Above the bound (plus the ramp allowance) the warp
    # guard still flakes the mission.
    max_physics_warp: Union[float, Callable[[object], float]] = 0.0
    # Settle-tail frames sampled after a real terminal (review SF-4). B1/B2/B4
    # keep the default: their assertion evaluators run K-consecutive debounce
    # windows over the FRAMES and need settled post-terminal samples. B5/B6
    # set 0: every assertion is machine-carried evidence (evaluate discards
    # frames), so the tail only adds reads that can transiently fail after
    # RETURN and flip a finished pass into a spurious FLAKE.
    settle_frames: int = DEFAULT_SETTLE_FRAMES


def run_mission(
    spec: MissionSpec, params: dict, host: str, rpc_port: int, stream_port: int,
    result_path: str, budget: float,
    control: Optional[MissionControl] = None,
    log: Optional[MissionLogger] = None,
    clock: Callable[[], float] = time.monotonic,
    sleep: Callable[[float], None] = time.sleep,
    writer: Optional[Callable[[str, str], None]] = None,
    status_writer: Optional[StatusFileWriter] = None,
    seam_config: Optional[Dict] = None,
) -> int:
    """Fly ``spec`` end-to-end and write the mission-result JSON. Returns the
    process exit code (0 only on MISSION-OK; nonzero on every non-OK verdict so
    run.py has a fallback signal if the result file is missing, edge 12).

    The whole body is wrapped so NOTHING escapes as a hang or an unwritten result:
    connect (bounded) -> ABI check -> fly (bounded) -> evaluate assertions ->
    resolve verdict; any exception -> MISSION-ERROR with a traceback; the seam is
    ALWAYS closed in the ``finally`` before the result is written, so the client
    is gone before the harness sends FlushAndQuit (design step 5 / edge 10).

    ``control`` / ``log`` / ``writer`` are injectable for the fake-telemetry
    tests; production passes none and gets the real kRPC seam, stdout logging, and
    a filesystem write."""
    if log is None:
        log = MissionLogger(sink=_stdout_sink, clock=clock)
    if control is None:
        control = spec.make_control()
    # Mid-mission command-seam bridge (route 1, section 3.2): wire the reserved
    # command-id + channel paths into the control when the mission was spawned
    # with seam args. A control lacking configure_seam (or a mission that never
    # emits ACTION_PARSEK_COMMIT_TREE) is unaffected -- the base no-op ignores it.
    if seam_config and hasattr(control, "configure_seam"):
        try:
            control.configure_seam(
                seam_config.get("commands_path"),
                seam_config.get("responses_path"),
                seam_config.get("commit_id"))
        except Exception as exc:  # noqa: BLE001 -- never a hang; the machine flakes
            log.warn("Seam", "configure_seam failed: %s (mid-mission commit will ERROR)" % (exc,))
    if status_writer is None and writer is None:
        # Production run (real filesystem result writer): stand up the live
        # status file next to the result (design-live-observability 2d).
        # Tests that inject an in-memory result writer get NO status file
        # unless they pass one explicitly (hermetic by default).
        status_writer = StatusFileWriter(
            status_path_for(result_path), clock=clock,
            base={"mission": spec.name, "rpcPort": rpc_port})
    if status_writer is not None:
        # Tee the logger sink: every sparse Info/Warn/Error line also lands
        # in the status payload's last-10 events (telemetry / machine /
        # settle lines are VerboseRateLimited and excluded by prefix).
        base_sink = log.sink

        def _tee_sink(line: str, _orig=base_sink,
                      _events=status_writer.recent_events) -> None:
            if (line.startswith("[Mission][Info]")
                    or line.startswith("[Mission][Warn]")
                    or line.startswith("[Mission][Error]")):
                _events.append(line)
            _orig(line)

        log.sink = _tee_sink
    if writer is None:
        writer = _write_result_file

    wall_start = clock()
    verdict = mlib.MISSION_ERROR
    reason = "mission did not run"
    phases_reached: List[str] = []
    connect_attempts = 0
    connected_seconds = float("nan")
    assertion_rows: List = []
    error: Optional[str] = None
    # Track whether the kRPC connect (+ ABI check) succeeded, so a post-connect
    # exception is classified by the mission-validity gate (edge 5/8: a connection
    # drop or kRPC RPC error is a MISSION-FLAKE, not a MISSION-ERROR); only a
    # pre-connect / setup / internal non-kRPC exception stays MISSION-ERROR (edge 9).
    connected = False

    try:
        cr = connect_with_retry(control, host, rpc_port, stream_port, log,
                                clock=clock, sleep=sleep)
        connect_attempts = cr.attempts
        if not cr.ok:
            verdict = mlib.MISSION_CONNECT_TIMEOUT
            reason = "server unreachable within connect budget"
            error = cr.last_error
        else:
            connected_seconds = cr.connected_seconds
            if major_minor_mismatch(control.client_version, control.server_version):
                verdict = mlib.MISSION_ERROR
                reason = ("kRPC version mismatch client=%s server=%s"
                          % (control.client_version, control.server_version))
                error = reason
                log.error("Connect", "version mismatch client=%s server=%s -> %s"
                          % (control.client_version, control.server_version, mlib.MISSION_ERROR))
            else:
                connected = True
                state = spec.build_state(params)
                deadline = wall_start + float(budget)
                state, frames = fly_loop(control, state, spec.decide, log, deadline,
                                         clock=clock, sleep=sleep,
                                         settle_frames=spec.settle_frames,
                                         allow_rails_warp=spec.allow_rails_warp,
                                         max_physics_warp=spec.max_physics_warp,
                                         status_writer=status_writer,
                                         wall_budget=float(budget))
                phases_reached = list(state.phases_reached)
                outcomes = spec.evaluate(frames, params, state)
                for o in outcomes:
                    v = o.value
                    non_finite = isinstance(v, float) and not math.isfinite(v)
                    if non_finite:
                        log.warn("Assert", "assert %s non-finite value; unmet-for-now" % (o.name,))
                    log.info("Assert", "assert %s value=%s met=%s"
                             % (o.name, ("null" if non_finite else _fmt(v)), o.met))
                assertion_rows = [o.to_dict() for o in outcomes]
                verdict, reason = mlib.resolve_flight_verdict(state, outcomes)
    except Exception as exc:  # noqa: BLE001 -- caught so nothing escapes as a hang / unwritten result
        error = traceback.format_exc()
        # Recover the advanced machine state fly_loop attached to the exception
        # so the error result reports the phases the flight actually reached.
        lost_state = getattr(exc, "mission_state", None)
        if lost_state is not None and getattr(lost_state, "phases_reached", None):
            phases_reached = list(lost_state.phases_reached)
        if connected:
            # A drop / kRPC RPC error AFTER a successful connect is autopilot-flake
            # (retryable on a fresh boot); a non-kRPC internal error stays ERROR.
            exc_verdict = mlib.classify_post_connect_exception(
                type(exc).__module__, type(exc).__name__)
            if exc_verdict == mlib.MISSION_FLAKE:
                verdict = mlib.MISSION_FLAKE
                # Carry the exception MESSAGE, not just the type: an RPCError's
                # server-side text names the failing procedure/cause, and losing
                # it cost a full diagnose cycle on the first live B2 run.
                reason = ("connection dropped / kRPC error post-connect: %s: %s"
                          % (type(exc).__name__, str(exc)[:300]))
                log.warn("Verdict", "post-connect drop (%s: %s) -> %s"
                         % (type(exc).__name__, str(exc)[:300], mlib.MISSION_FLAKE))
            else:
                verdict = mlib.MISSION_ERROR
                reason = "unexpected exception in mission"
                log.error("Verdict", "unexpected post-connect exception -> %s"
                          % (mlib.MISSION_ERROR,))
        else:
            verdict = mlib.MISSION_ERROR
            reason = "unexpected exception in mission (pre-connect / setup)"
            log.error("Verdict", "unexpected pre-connect exception -> %s" % (mlib.MISSION_ERROR,))
    finally:
        closed = False
        try:
            control.close()
            closed = True
        except Exception as exc:  # noqa: BLE001
            log.warn("Connect", "disconnect error swallowed: %s" % (exc,))
        log.verbose("Connect", "disconnect (finally) closed=%s" % (closed,))

    wall_seconds = clock() - wall_start
    # HANDOFF DISCLOSURE, applied HERE and not inside build_mission_result. A handoff
    # mission (EVA-4) certifies only the state it handed off, and the rest of the
    # scenario's contract is owned by a later seam step - but this log line is the
    # channel a human and `harness/status.py` actually read (its _VERDICT_RE parses
    # exactly this format, and run.py folds it into the harness log). Extending only the
    # result JSON would have left the operator-facing line reading
    # "reason=all telemetry assertions met" over a dead kerbal, byte-identical to the
    # 2026-07-25 line this exists to stop being misread. One source of truth, both
    # channels: build_mission_result now receives the already-extended reason.
    if verdict == mlib.MISSION_OK:
        reason = mlib.handoff_ok_reason(spec.name, reason)
    log.info("Verdict", "mission verdict=%s reason=%s phasesReached=%s wall=%ss"
             % (verdict, reason, phases_reached, _fmt(wall_seconds)))

    result = mlib.build_mission_result(
        mission=spec.name,
        verdict=verdict,
        reason=reason,
        phases_reached=phases_reached,
        connect_attempts=connect_attempts,
        connected_seconds=connected_seconds,
        rpc_port=rpc_port,
        assertions=assertion_rows,
        wall_seconds=round(wall_seconds, 3),
        krpc_client_version=str(getattr(control, "client_version", "") or ""),
        krpc_server_version=str(getattr(control, "server_version", "") or ""),
        # Per-phase warp utilisation (B12 flight 2). Empty on any path that
        # never entered the fly loop, and then omitted from the JSON entirely.
        warp_utilisation=list(_FLY_LOOP_WARP_UTILISATION),
        error=error,
    )
    # Failure-safe: this runs after the try/finally, so a serializer fault here
    # would kill the shell with NO result file and the harness would read a
    # missing result (INVALID(tooling-mission)) instead of the real verdict. The
    # fallback keeps the verdict, the reason and every assertion name / met.
    text, ser_failure = mlib.serialize_mission_result_failsafe(result)
    if ser_failure is not None:
        log.error("Verdict", "%s -> wrote the minimal result (verdict=%s kept)"
                  % (ser_failure, verdict))
    writer(result_path, text)
    return 0 if verdict == mlib.MISSION_OK else 1


def _write_result_file(path: str, text: str) -> None:
    """Write the mission-result text via a temp-file + atomic replace, so a reader
    (run.py) never sees a half-written result. Creates the parent dir if needed."""
    parent = os.path.dirname(os.path.abspath(path))
    if parent and not os.path.isdir(parent):
        os.makedirs(parent, exist_ok=True)
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="ascii", newline="\n") as fh:
        fh.write(text)
    os.replace(tmp, path)


def _fmt(value) -> str:
    """Format a value for a log line: floats to 3dp, None as 'none', everything
    else via str. Kept locale-independent (no thousands separators)."""
    if value is None:
        return "none"
    if isinstance(value, float):
        if not math.isfinite(value):
            return "nan"
        return ("%.3f" % value)
    return str(value)


# ---------------------------------------------------------------------------
# CLI (design Mental Model: --params <json> --rpc-host --rpc-port --stream-port
# --result <path> --budget <s>). Shared by both mission shells.
# ---------------------------------------------------------------------------


def build_arg_parser(mission_name: str) -> argparse.ArgumentParser:
    p = argparse.ArgumentParser(
        prog=mission_name,
        description="M-B1 flown mission %s (kRPC autopilot driver)." % mission_name)
    p.add_argument("--params", required=True,
                   help="missionParams block as a JSON object string")
    p.add_argument("--rpc-host", default="127.0.0.1", help="kRPC RPC host")
    p.add_argument("--rpc-port", type=int, default=50000, help="kRPC RPC port")
    p.add_argument("--stream-port", type=int, default=50001, help="kRPC stream port")
    p.add_argument("--result", required=True,
                   help="path to write the mission-result JSON")
    p.add_argument("--budget", type=float, required=True,
                   help="mission wall-clock budget in seconds (the mission-step budget)")
    # Mid-mission command-seam bridge (route 1, section 3.2). Optional: only
    # B-DOCK emits ACTION_PARSEK_COMMIT_TREE, and run.py passes these only for an
    # autopilot mission with a channel. A mission that never emits the action
    # ignores them entirely.
    p.add_argument("--seam-commands", default=None,
                   help="path to the seam command channel (parsek-test-commands.txt)")
    p.add_argument("--seam-responses", default=None,
                   help="path to the seam response channel (parsek-test-responses.txt)")
    p.add_argument("--seam-commit-id", default=None,
                   help="reserved monotonic command-id for the mid-mission CommitTree")
    return p


def main_from_spec(spec: MissionSpec, argv: Optional[List[str]] = None) -> int:
    """Parse the CLI, decode ``--params`` JSON, and fly ``spec``. This is the
    entry the two shells call from ``__main__``. A malformed ``--params`` is a
    MISSION-ERROR written to the result path (never an uncaught crash), so run.py
    still reads a verdict."""
    args = build_arg_parser(spec.name).parse_args(argv)
    log = MissionLogger(sink=_stdout_sink, clock=time.monotonic)
    log.info("Spawn", "mission start name=%s rpc=%s:%d stream=%d budget=%ss result=%s"
             % (spec.name, args.rpc_host, args.rpc_port, args.stream_port, _fmt(args.budget), args.result))
    try:
        params = json.loads(args.params)
        if not isinstance(params, dict):
            raise ValueError("--params must be a JSON object, got %s" % type(params).__name__)
    except Exception as exc:  # noqa: BLE001 -- a bad --params is MISSION-ERROR, not a crash
        log.error("Spawn", "bad --params: %s -> %s" % (exc, mlib.MISSION_ERROR))
        result = mlib.build_mission_result(
            mission=spec.name, verdict=mlib.MISSION_ERROR,
            reason="bad --params json", phases_reached=[], connect_attempts=0,
            connected_seconds=float("nan"), rpc_port=args.rpc_port, assertions=[],
            wall_seconds=0.0, krpc_client_version="", krpc_server_version="",
            error=traceback.format_exc())
        _write_result_file(args.result, mlib.serialize_mission_result_failsafe(result)[0])
        return 1
    seam_config = None
    if args.seam_commit_id and args.seam_commands and args.seam_responses:
        seam_config = {"commands_path": args.seam_commands,
                       "responses_path": args.seam_responses,
                       "commit_id": args.seam_commit_id}
        log.info("Spawn", "seam bridge armed commit-id=%s" % args.seam_commit_id)
    return run_mission(spec, params, args.rpc_host, args.rpc_port, args.stream_port,
                       args.result, args.budget, log=log, seam_config=seam_config)
