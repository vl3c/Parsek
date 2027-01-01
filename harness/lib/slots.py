"""Install slots for parallel harness runs (pure).

A SLOT is one KSP install copy the harness can fly a lane in. Copy 1 of a
profile is the profile's own ``instanceDir`` (``automation/<profile>``); copy
k >= 2 lives beside it as ``automation/<profile>-<k>``. The slot NAME is that
directory's basename, so ``stock-minimal`` is copy 1 and ``stock-minimal-2``
is copy 2. Copies 2..k are provisioned exactly like copy 1 (same stack, same
Parsek DLL) and differ only in their kRPC ports and their slot lock.

Every value here is derived, never read from disk, except ``discover_slots``
(which only lists directories handed to it by the caller). The shells
(``run.py``, ``provision.py``, ``tools/parallel_runner.py``) do the I/O.

Contract (plan: project file harness/parallel-runs-plan-2026-11-14.md):

- kRPC ports: ``PROFILE_PORT_BASE[profile] + 2 * (copy - 1)`` for the RPC port,
  plus one for the stream port. Copy 1 of stock-minimal keeps 50000/50001, the
  value every install carried before slots existed. Each profile owns a block of
  ``PORT_BLOCK`` ports, so no two slots of any profiles share a port.
- Slot lock: ``automation/.ksp-slot-<slot>.lock`` (the machinelock protocol).
  Every run.py that flies in an instance holds that instance's slot lock.
- Launch stamp: ``automation/.ksp-launch-stamp`` spaces KSP starts machine-wide.
- Unity prefs snapshot: ``automation/.unity-prefs-snapshot.json`` (crash-safe
  restore of the Screenmanager registry values every KSP on the PC shares).
"""

import os
import re
from typing import Dict, Iterable, List, Optional, Sequence, Tuple

AUTOMATION_DIR = "automation"

# Each profile owns PORT_BLOCK consecutive ports starting at its base.
PORT_BLOCK = 20
PROFILE_PORT_BASE: Dict[str, int] = {
    "stock-minimal": 50000,
    "stock-tree": 50020,
    "modded-compat": 50040,
    "modded-restock": 50060,
    "c1-career": 50080,
    "steam-mirror": 50100,
    "modded-realchute": 50120,
    "modded-parts": 50140,
    "modded-planets": 50160,
    "modded-sites": 50180,
    "modded-planes": 50200,
    "modded-rockets": 50220,
    "modded-bluedog": 50240,
    "modded-discovery": 50300,
    "modded-procedural": 50320,
    "modded-nertea": 50340,
    "modded-b9aero": 50360,
    "modded-stations": 50380,
    "modded-usi": 50400,
    "stock-nofixes": 50420,
    "modded-minor-planets": 50440,
    "modded-sterling": 50460,
    "modded-raidernick": 50480,
    "modded-terrain": 50500,
    "modded-strategia": 50520,
    "modded-starship": 50540,
    "modded-range": 50560,
    "modded-ferram": 50580,
    "modded-lights": 50600,
    "modded-background": 50620,
    "modded-realplume": 50640,
    "modded-funding": 50660,
    "modded-scrapyard": 50880,
    "modded-rescale": 50680,
    "modded-cryo": 50700,
    "modded-avalanche": 50720,
    "modded-krash": 50760,
    "modded-kiu": 50780,
    "modded-seamless": 50840,
    "modded-wildblue": 50800,
    "modded-paint": 50740,
    "modded-buffalo": 50820,
    "modded-pbr": 50900,
    "modded-jnsq": 50860,
    "modded-wheels": 50940,
    "modded-sunkworks": 50920,
}

# Copies a profile may have (ports for copy k must fit the profile's block).
MAX_COPIES = PORT_BLOCK // 2

SLOT_LOCK_PREFIX = ".ksp-slot-"
SLOT_LOCK_SUFFIX = ".lock"
LAUNCH_STAMP_NAME = ".ksp-launch-stamp"
LAUNCH_RECORD_NAME = ".ksp-launch-recent.json"
UNITY_PREFS_SNAPSHOT_NAME = ".unity-prefs-snapshot.json"

# Minimum wall seconds between two KSP starts on the machine (fewer
# simultaneous focus grabs on the owner's desktop, less boot contention).
DEFAULT_LAUNCH_SPACING_SECONDS = 15.0

# While it loads, every KSP rewrites <GameData>/Squad/KSPedia/squadcorefx.ksp and
# opens it for itself alone. Copies whose Squad folder is a junction to the dev
# install share that one file, and a second KSP at that step stands still for good
# (todo TWO-TEST-GAMES-WRITE-ONE-STOCK-FILE). The step begins with the first line
# and ends with the second, 0.2 to 1.2 s later, and a new game needs at least 7 s
# to get there, so either line frees the next start. The third, a few seconds on,
# is for a loader that words the first two differently.
BOOT_FILE_STEP_MARKERS = (b"AssetLoader: Loading bundle definitions",
                          b"AssetLoader: Finished loading",
                          b"PartLoader: Creating part database")
# The stock folders a copy may share with the dev install.
SHARED_STOCK_DIRS = ("Squad", "SquadExpansion")
# A start gets to the step 8 to 53 s after its log begins (417 runs). Past this
# age the next start no longer waits. Below run.py's LAUNCH_LOCK_STALE_SECONDS,
# because the wait holds the launch mini-lock.
BOOT_FILE_STEP_LIMIT_SECONDS = 90.0


class SlotError(ValueError):
    """A slot name or copy number the contract does not allow."""


def _check_profile(profile: str) -> None:
    if profile not in PROFILE_PORT_BASE:
        raise SlotError("unknown profile %r (known: %s)"
                        % (profile, ", ".join(sorted(PROFILE_PORT_BASE))))


def _check_copy(copy: int) -> None:
    if not isinstance(copy, int) or isinstance(copy, bool) or copy < 1 or copy > MAX_COPIES:
        raise SlotError("copy must be an int in 1..%d, got %r" % (MAX_COPIES, copy))


def slot_name(profile: str, copy: int = 1) -> str:
    """``stock-minimal`` for copy 1, ``stock-minimal-2`` for copy 2, ..."""
    _check_profile(profile)
    _check_copy(copy)
    return profile if copy == 1 else "%s-%d" % (profile, copy)


def parse_slot_name(name: str) -> Tuple[str, int]:
    """Inverse of ``slot_name``: (profile, copy). Raises SlotError otherwise.

    Profiles are matched longest-first so a profile whose name ends in
    ``-<digits>`` could never be mistaken for a copy suffix."""
    if not isinstance(name, str) or not name:
        raise SlotError("empty slot name")
    for profile in sorted(PROFILE_PORT_BASE, key=len, reverse=True):
        if name == profile:
            return profile, 1
        prefix = profile + "-"
        if name.startswith(prefix):
            tail = name[len(prefix):]
            if tail.isdigit() and not tail.startswith("0"):
                copy = int(tail)
                if copy >= 2:
                    _check_copy(copy)
                    return profile, copy
    raise SlotError("not a slot name: %r" % name)


# What a slot name looks like, known profile or not (``<profile>`` / ``<profile>-<k>``).
_SLOT_NAME_SHAPE = re.compile(r"[A-Za-z0-9]+(?:[-_.][A-Za-z0-9]+)*\Z")


def is_known_slot(name: Optional[str]) -> bool:
    """True when this checkout's profile table can parse ``name``."""
    try:
        parse_slot_name(name)
    except SlotError:
        return False
    return True


def slot_from_file_name(filename: str, prefix: str, suffix: str) -> Optional[str]:
    """The slot a per-slot file (lock, lease) in ``automation/`` belongs to, or None.

    A name this checkout cannot parse is still returned: the PC is shared by
    worktrees on different commits, and a profile only a newer one knows holds a
    real copy all the same. Ask ``is_known_slot`` before deriving ports or paths."""
    if not (filename.startswith(prefix) and filename.endswith(suffix)):
        return None
    slot = filename[len(prefix):-len(suffix)]
    return slot if _SLOT_NAME_SHAPE.match(slot) else None


def instance_relpath(profile: str, copy: int = 1) -> Tuple[str, str]:
    """Path parts of the slot's install dir, relative to the umbrella root."""
    return (AUTOMATION_DIR, slot_name(profile, copy))


def instance_dir(umbrella_root: str, slot: str) -> str:
    """Absolute install dir of a slot under ``umbrella_root``."""
    profile, copy = parse_slot_name(slot)
    return os.path.abspath(os.path.join(umbrella_root, *instance_relpath(profile, copy)))


def krpc_ports(profile: str, copy: int = 1) -> Tuple[int, int]:
    """(rpc_port, stream_port) the slot's kRPC server is stamped with."""
    _check_profile(profile)
    _check_copy(copy)
    rpc = PROFILE_PORT_BASE[profile] + 2 * (copy - 1)
    return rpc, rpc + 1


def krpc_ports_for_slot(slot: str) -> Tuple[int, int]:
    profile, copy = parse_slot_name(slot)
    return krpc_ports(profile, copy)


def slot_lock_relpath(slot: str) -> Tuple[str, str]:
    parse_slot_name(slot)
    return (AUTOMATION_DIR, SLOT_LOCK_PREFIX + slot + SLOT_LOCK_SUFFIX)


def slot_lock_path(umbrella_root: str, slot: str) -> str:
    return os.path.join(umbrella_root, *slot_lock_relpath(slot))


def slot_from_lock_name(filename: str) -> Optional[str]:
    """The slot a lock file name belongs to, or None when it is not a slot lock
    (``slot_from_file_name``: an unknown profile's lock counts)."""
    return slot_from_file_name(filename, SLOT_LOCK_PREFIX, SLOT_LOCK_SUFFIX)


def launch_stamp_path(umbrella_root: str) -> str:
    return os.path.join(umbrella_root, AUTOMATION_DIR, LAUNCH_STAMP_NAME)


def launch_record_path(umbrella_root: str) -> str:
    return os.path.join(umbrella_root, AUTOMATION_DIR, LAUNCH_RECORD_NAME)


def build_launch_record(epoch: float, instance: str, pid: Optional[int]) -> dict:
    """What the next start needs to know about this one (launch_record_path)."""
    return {"epoch": epoch, "instance": instance, "pid": pid}


def launch_records_to_wait_for(records: object, now_epoch: float,
                               limit_seconds: float = BOOT_FILE_STEP_LIMIT_SECONDS
                               ) -> List[dict]:
    """The starts in ``records`` whose game may still be short of the file step.
    Drops what is malformed, older than the limit, or from the future (a clock
    jump), so a bad record can never stall a run. All recent starts are kept, not
    the last alone: a copy with stock folders of its own may start in between."""
    kept = []
    for record in records if isinstance(records, list) else []:
        if not isinstance(record, dict):
            continue
        epoch, instance, pid = (record.get(k) for k in ("epoch", "instance", "pid"))
        if (isinstance(epoch, (int, float)) and isinstance(instance, str) and instance
                and isinstance(pid, int) and 0.0 <= now_epoch - epoch < limit_seconds):
            kept.append(record)
    return kept


def boot_reached_file_step(log_bytes: bytes) -> bool:
    """True when a booting KSP's own log shows the shared-file step."""
    return any(marker in log_bytes for marker in BOOT_FILE_STEP_MARKERS)


def unity_prefs_snapshot_path(umbrella_root: str) -> str:
    return os.path.join(umbrella_root, AUTOMATION_DIR, UNITY_PREFS_SNAPSHOT_NAME)


def launch_wait_seconds(last_launch_epoch: Optional[float], now_epoch: float,
                        spacing_seconds: float = DEFAULT_LAUNCH_SPACING_SECONDS) -> float:
    """Seconds to wait before the next KSP start, given the last start's time.

    None (no stamp) or a stamp in the future by more than the spacing (a clock
    jump) waits 0, so a bad stamp can never stall a run."""
    if last_launch_epoch is None:
        return 0.0
    elapsed = now_epoch - last_launch_epoch
    if elapsed < -spacing_seconds:
        return 0.0
    return max(0.0, spacing_seconds - elapsed)


def same_instance_dir(a: str, b: str) -> bool:
    """True when two paths name the SAME install dir. Equality of the
    normalized real paths, never a prefix test: ``automation/stock-minimal`` is
    a string prefix of ``automation/stock-minimal-2``."""
    if not a or not b:
        return False
    return (os.path.normcase(os.path.realpath(os.path.abspath(a)))
            == os.path.normcase(os.path.realpath(os.path.abspath(b))))


def exe_belongs_to_instance(exe_path: Optional[str], instance: str) -> bool:
    """True when a KSP process's executable lives directly in ``instance``.
    An unknown exe path (None / empty) returns True: callers treat a KSP whose
    path they cannot read as busy, never as somebody else's."""
    if not exe_path:
        return True
    return same_instance_dir(os.path.dirname(exe_path), instance)


def discover_slots(dir_names: Iterable[str],
                   profiles: Optional[Sequence[str]] = None) -> List[str]:
    """Slot names among ``dir_names`` (the basenames under ``automation/``),
    ordered by profile then copy. The caller passes only directories that hold
    a ``KSP_x64.exe``; this function only parses names."""
    wanted = set(profiles) if profiles is not None else None
    found = []
    for name in dir_names:
        try:
            profile, copy = parse_slot_name(name)
        except SlotError:
            continue
        if wanted is not None and profile not in wanted:
            continue
        found.append((profile, copy, name))
    order = {p: i for i, p in enumerate(sorted(PROFILE_PORT_BASE))}
    found.sort(key=lambda t: (order[t[0]], t[1]))
    return [name for _, _, name in found]
