"""Shared boot (run.py --shared-boot): several lanes in one KSP process. Pure decisions.

A lane pays about 30 s of KSP boot before its first step, whatever it tests. With
--shared-boot, consecutive eligible lanes that need the same boot fly in one process: the
finished lane's game is saved with ``FlushAndQuit stay=flush``, its save and logs are copied
away, ``FlushAndQuit stay=menu`` unloads to the main menu, and the next lane stages its own
save and channel files and starts with its own LoadGame.

What this module decides: which lanes may share (``ineligible_reason``), which may share
WITH EACH OTHER (``boot_key``), the flying order (``order_selection``), what part of the one
KSP.log each lane's verifiers read (``slice_log``), and when a lane's verdict does not count
until it has flown alone (``provisional_reason``). No I/O. Design:
docs/dev/plans/plan-harness-shared-boot.md.
"""

from __future__ import annotations

import re
from typing import Dict, Iterable, List, Optional, Sequence, Tuple

import hlib
import parallel

DEFAULT_LANES_PER_BOOT = 8
MAX_LANES_PER_BOOT = 20

# The seam argument (TestCommandFlushAndQuit.StayArgKey); hlib.validate_spec refuses it in a spec.
STAY_ARG = "stay"
STAY_FLUSH = "flush"
STAY_MENU = "menu"
BOUNDARY_STEP_ID = "shared-boot-menu"
# The seam's own budget for the menu return is 120 s; out-wait it.
BOUNDARY_WAIT_SECONDS = 150.0

PROVISIONAL_SUBKIND = "shared-boot-refly"
# Ends the summary.txt line of a provisional flight, so a tally can leave it out.
SUMMARY_REFLY_MARK = " mode=%s" % hlib.RESULT_MODE_SHARED_PROVISIONAL

# Verbs that change process state no save load resets, end or restart the process, or
# answer for the whole process. A lane driving one flies alone.
SOLO_VERBS: Dict[str, str] = {
    "RunTests": "in-game tests call test hooks that reset process-wide state",
    "NewGame": "creates a second save and drives the main menu itself",
    "ExitToMainMenu": "its subject is the return to the main menu",
    "SafeWriteCrash": "kills the process in the middle of a write",
    "MemoryProbe": "measures the whole process",
    "FrameProbe": "measures frame times",
    "Rewatch": "its return point survives a process restart by design",
    "CheatTeleport": "arms a process-wide test mode",
    "KrashPractice": "KRASH keeps its practice state in statics for the whole process",
    "MenusKey": "rewrites the stock key binding of the process",
    "ExportRenderManifest": "needs the render manifest recorder armed at boot",
    "PartParitySweep": "builds hundreds of parts, so it grows the process",
}

# Verbs known to touch only the loaded game, the scene and Parsek's save-scoped state. A
# verb in neither table is not eligible, so a new verb is decided here before it can share.
SHARED_VERBS = frozenset((
    "AlarmJump", "Alarms", "AnswerMergeDialog", "CaptureScreenshot", "CleanVessel", "CommitTree",
    "CrewTransfer", "CycleVessel", "DifficultySettings", "DiscardTree", "DriveVessel", "DumpGuiTree", "DumpMapGeometry",
    "EnterMapView", "EnterWatchMode", "EvaBoard", "EvaExit", "EvaGroundScience", "EvaMove",
    "EvaSeatBoard", "EvaSeatLeave", "ExitMapView", "ExitToSpaceCenter", "FarWatch",
    "FlushAndQuit", "GoToEditor", "GoToTrackingStation", "InvokeRewind",
    "InvokeRewindToLaunch", "KscAction", "KscMarkerRecover", "LaunchFromEditor",
    "LaunchSiteProbe", "LeaveTrackingStation", "ListHandles", "LoadGame", "MapCamera",
    "MissionConfig", "MissionMark", "PartAction", "PickUpFlag", "PlaceBeside", "PlantFlag",
    "ReFlyRevert", "ReadVesselResources", "RealSpawn", "RecordingState", "Recover",
    "RenameVessel", "RevertToLaunch", "RouteCommand", "SaveGame", "SealSlot", "SetSetting",
    "SetVesselOrbit", "SimulateStockSwitchClick", "SpinVessel", "StartLoopPlayback",
    "StartRecording", "StashSlot", "StockScreen", "StopRecording", "TimeJump",
    "TrackingStationRecover", "TrackingStationTerminate",
    "TrackingStationWarpToSpawn", "UiAction", "WarpToUT",
))


def ineligible_reason(spec: Dict) -> str:
    """Why this lane must have its own KSP process, as a stable code, or "" when it may
    share one."""
    spec = spec or {}
    driver = spec.get("driver") or {}
    steps = driver.get("steps") or []
    fixture = spec.get("fixture") or {}
    expectations = spec.get("expectations") or {}
    if driver.get("kind") == "autopilot" or any(
            isinstance(s, dict) and s.get("phase") == "mission" for s in steps):
        return "mission"
    if driver.get("autorun"):
        return "autorun"
    if hlib.spec_pair(spec) is not None:
        return "paired-lane"  # meets a partner's KSP at barriers; a wait would hold the boot
    if hlib.spec_race_fixture(spec) is not None:
        # The live KSP reads and watches the shared folder that staging wipes between lanes.
        return "race-shared-folder"
    if any(hlib.is_harness_step(s) for s in steps):
        return "harness-step"
    if not steps or steps[0].get("cmd") != "LoadGame":
        return "first-step-not-loadgame"
    if [i for i, s in enumerate(steps) if s.get("cmd") == "FlushAndQuit"] != [len(steps) - 1]:
        return "flush-and-quit-not-last"
    if any(hlib.step_relaunch_mode(s) is not None for s in steps):
        return "two-boot-lane"
    for step in steps:
        verb = step.get("cmd", "")
        if verb in SOLO_VERBS:
            return "verb:" + verb
        if verb not in SHARED_VERBS:
            return "verb-undecided:" + verb
    if parallel.exclusive_reason(spec) is not None:
        return "cursor-or-focus"
    if (fixture.get("injectedRecordings") or "none") != "none":
        return "injected-recordings"  # the injector refuses while KSP holds KSP.log
    for block in ("renderComposition", "partParity", "soak"):
        if expectations.get(block):
            return "expectation:" + block
    if hlib.spec_ghost_samples(spec) is not None:
        return "ghost-samples"  # armed by an environment variable of the boot, one file a boot
    if (spec.get("expectedFail") or {}).get("bugId"):
        return "expected-fail"  # its red is the wanted result, so it would always re-fly
    if any("Application" in p and "Quit" in p for p in _contract_patterns(spec)):
        return "quit-line-contract"
    return ""


def _contract_patterns(spec: Dict, keys: Sequence[str] = ("required", "forbidden")) -> List[str]:
    contracts = ((spec or {}).get("expectations") or {}).get("logContracts") or {}
    return [p for key in keys for p in (contracts.get(key) or []) if isinstance(p, str)]


def boot_key(spec: Dict, instance_dir: str = "") -> Tuple:
    """What a boot fixes for its whole life: the install, the window size and the stock
    settings KSP reads once at start. Lanes share a boot only when all of it is equal."""
    return (spec.get("instanceProfile"), instance_dir, hlib.spec_screen_resolution(spec),
            tuple(sorted(hlib.spec_ksp_gameplay_settings(spec).items())))


def order_selection(specs: Sequence[Dict]) -> List[Dict]:
    """The flying order: the lanes that may share, grouped by boot key (groups in order of
    first appearance, each group in selection order), then every other lane in selection
    order. A group of one saves nothing and simply flies alone."""
    groups: Dict[Tuple, List[Dict]] = {}
    solo: List[Dict] = []
    for spec in specs:
        if ineligible_reason(spec):
            solo.append(spec)
        else:
            groups.setdefault(boot_key(spec), []).append(spec)
    return [s for group in groups.values() for s in group] + solo


def boots_needed(group_sizes: Iterable[int], per_boot: int) -> int:
    return sum((n + per_boot - 1) // per_boot for n in group_sizes if n > 0)


# ---------------------------------------------------------------------------
# Log slicing. One process writes one KSP.log; each lane's verifiers read a log of
# their own: the boot, then only this lane's part.
# ---------------------------------------------------------------------------

_RECV = re.compile(rb"^[^\r\n]*\[TestCommands\] recv id=", re.M)
_FLUSHED = re.compile(rb"^[^\r\n]*\[TestCommands\] flushandquit: saved=[^\r\n]*(?:\r?\n|\Z)", re.M)
_LEAVING = re.compile(rb"^[^\r\n]*\[TestCommands\] recv id=" + BOUNDARY_STEP_ID.encode("ascii")
                      + rb"\b[^\r\n]*(?:\r?\n|\Z)", re.M)
_SETTLED = re.compile(rb"^[^\r\n]*\[TestCommands\] flushandquit stay=menu: main menu settled"
                      rb"[^\r\n]*(?:\r?\n)", re.M)
MARKER = "[harness-shared-boot]"


class LogSlice:
    """One lane's log. ``head`` ends at the lane's own save; ``tail`` is the unload to the
    main menu that followed it, a process exit's teardown in a lane that flew alone."""

    def __init__(self, prefix: bytes, head: bytes, tail: bytes, marker: bytes):
        self.prefix = prefix
        self.head = head
        self.tail = tail
        self.marker = marker

    @property
    def data(self) -> bytes:
        return self.prefix + self.marker + self.head + self.tail

    @property
    def before_teardown(self) -> bytes:
        return self.prefix + self.marker + self.head


def boot_prefix(log: bytes) -> Optional[bytes]:
    """Everything before the first command's receipt: the boot, common to every lane of it."""
    m = _RECV.search(log)
    return log[:m.start()] if m else None


def settled_end(log: bytes, start: int) -> Optional[int]:
    """The byte after the lane's "main menu settled" line, where the next lane's part of the
    log starts; None while the line is not in the file yet."""
    m = _SETTLED.search(log, start)
    return m.end() if m else None


def slice_log(log: bytes, prefix: bytes, start: int, index: int, boot_id: str,
              last: bool) -> Optional[LogSlice]:
    """The lane that started at byte ``start`` of ``log``, or None when a line the cut
    stands on is missing (the lane then flies alone). ``last``: the lane ended with the
    ordinary quit, so its part runs to the end of the file. The pause between the lane's
    save and the harness's return command (the copy) is left out."""
    if start < len(prefix) or start > len(log):
        return None
    end = len(log) if last else settled_end(log, start)
    if end is None:
        return None
    segment = log[start:end]
    marker = ("%s boot=%s lane=%d: the lines above are the boot, those below this lane's\n"
              % (MARKER, boot_id, index)).encode("ascii")
    flushed = _FLUSHED.search(segment)
    if flushed is None or _FLUSHED.search(segment, flushed.end()) is not None:
        return None
    if last:
        return LogSlice(prefix, segment[:flushed.end()], segment[flushed.end():], marker)
    leaving = _LEAVING.search(segment, flushed.end())
    if leaving is None:
        return None
    return LogSlice(prefix, segment[:flushed.end()], segment[leaving.end():], marker)


# ---------------------------------------------------------------------------
# When a shared verdict counts.
# ---------------------------------------------------------------------------


def _matches(patterns: Sequence[str], text: str) -> List[str]:
    """The patterns found in ``text``, by hlib.evaluate_expectations' own rule (a plain
    re.search over the whole text)."""
    out = []
    for pattern in patterns:
        try:
            if re.search(pattern, text):
                out.append(pattern)
        except re.error:
            out.append(pattern)
    return out


def teardown_only_patterns(spec: Dict, before_teardown: str, whole: str) -> List[str]:
    """Required patterns the lane met only with the unload's lines. Alone, the process exit
    writes other lines there, so such a pass is not evidence."""
    required = _contract_patterns(spec, ("required",))
    early = set(_matches(required, before_teardown))
    return [p for p in _matches(required, whole) if p not in early]


def earlier_forbidden_patterns(spec: Dict, earlier: str) -> List[str]:
    """Forbidden patterns an earlier lane of the boot already printed. A line written once
    per process would then be missing from this lane's own part, so its absence there proves
    nothing."""
    return _matches(_contract_patterns(spec, ("forbidden",)), earlier)


def provisional_reason(verdict: str, subkind: str, boundary_error: str,
                       teardown_only: Sequence[str], earlier_forbidden: Sequence[str]) -> str:
    """Why this shared verdict must be decided by a flight alone, or "" when it stands.
    Only a clean PASS stands: a red may be a leak from an earlier lane, and a leak must
    neither invent a verdict nor hide one."""
    if verdict != hlib.VERDICT_PASS:
        return "red in a shared boot: %s%s" % (verdict, "(%s)" % subkind if subkind else "")
    if boundary_error:
        return "lane end failed: " + boundary_error
    if teardown_only:
        return "required line only in the unload: " + teardown_only[0]
    if earlier_forbidden:
        return "forbidden line already printed by an earlier lane of the boot: " + earlier_forbidden[0]
    return ""


def outcome_line(scenario_id: str, provisional: Dict, solo_verdict: str) -> str:
    """The log line that closes a re-flight."""
    verdict = provisional.get("verdict")
    if solo_verdict == verdict:
        what = "same verdict alone"
    elif solo_verdict == hlib.VERDICT_PASS:
        what = "LEAK SUSPECT: red only in the shared boot"
    else:
        what = "the flight alone decides"
    return ("shared-boot re-flight scenario=%s shared=%s alone=%s boot=%s lane=%s after=%s: %s"
            % (scenario_id, verdict, solo_verdict, provisional.get("boot"),
               provisional.get("index"), ",".join(provisional.get("after") or []) or "-", what))
