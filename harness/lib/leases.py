"""Copy leases: one agent thread owns one KSP install copy across many calls (pure).

A LEASE gives one worktree (one agent thread) a single install copy (a slot,
``lib/slots.py``) for as long as its work takes: several ``provision.py`` and
``run.py`` calls, with gaps between them. Two threads holding leases on two
copies fly at the same time, each on its own Parsek.dll, and neither can
provision over the other's copy.

How the pieces fit (I/O lives in ``provision/leaseio.py`` and
``tools/ksp_lease.py``; this module only decides):

- A lease file ``automation/.ksp-lease-<slot>.json`` (the REGISTRY entry) holds
  the slot, a random token, the owner label, the worktree, when it was claimed
  and last renewed, its time to live, and the Parsek.dll sha256 the owner
  pinned. The worktree keeps its half in ``harness/.ksp-lease.json`` (gitignored):
  the slot and the token. ``run.py --lease`` and ``provision.py --lease`` read
  that file, so a thread never has to carry the token across shell calls.
- A lease is LIVE until ``renewedAt + ttlSeconds``. Holder pids are NOT used:
  a lease spans processes on purpose (it covers the gaps between calls), so
  only the time to live, an explicit release or a renew decides. Every leased
  run.py renews it at each attempt boundary.
- A claim is made while holding the machine lock, and every machine-lock
  holder (a serial run.py, a plain provision.py, the parallel runner) refuses
  while any live lease exists, checked AFTER it took the machine lock. So a
  lease and a machine owner can never both hold the PC.
- At most ``cap`` copies in use at once (default 2: the owner's "two KSPs while I
  use the PC" rule; 3 when the owner is away). A copy is in use when it has a
  live lease OR a KSP is running from it, so a game no lease accounts for still
  takes its place. Only installs under ``automation/`` count: a KSP anywhere
  else (the owner's own Steam game) is never counted.
- Refused claims wait in turn. A claim refused because the copies are taken puts
  its worktree on the waiting list (``automation/.ksp-copy-waiting.json``), and a
  place that frees up goes to the worktree that has waited longest among those
  that could take it (``decide_turn``). A worktree that stops asking for
  ``WAIT_TTL_SECONDS`` drops out. The list only orders claims: it never frees,
  shortens or takes a lease, and it never lifts the cap.
- A lane that moves the cursor or takes the foreground (``parallel.exclusive_reason``)
  cannot fly under a lease; it needs the machine (no live lease).
- The DLL pin: a claim pins the copy's deployed Parsek.dll (when it has one),
  and a provision under the lease re-pins what it deployed. A leased run admits
  an instance only when its deployed DLL equals the pin, so a clobbered copy is
  refused before boot instead of flying somebody else's build.
"""

import math
import os
import secrets
from dataclasses import dataclass
from typing import Dict, Iterable, List, Mapping, Optional, Tuple

import slots

LEASE_SCHEMA = "parsek-ksp-lease/1"
LEASE_PREFIX = ".ksp-lease-"
LEASE_SUFFIX = ".json"

# The worktree half: harness/.ksp-lease.json, relative to the worktree root.
WORKTREE_LEASE_RELPATH = ("harness", ".ksp-lease.json")

DEFAULT_TTL_SECONDS = 3 * 3600
MAX_TTL_SECONDS = 12 * 3600
DEFAULT_CAP = 2
MAX_CAP = 3

# The admission diff field a leased run reports when the deployed DLL is not the pin.
LEASE_DLL_DIFF_FIELD = "parsek.dllSha256 (lease pin)"

DLL_SOURCE_CLAIM = "claim"
DLL_SOURCE_PROVISION = "provision"

# decide_claim reasons
CLAIM_NEW = "claimed"
CLAIM_ALREADY_HELD = "already-held"
CLAIM_CAP_REACHED = "cap-reached"
CLAIM_SLOT_LEASED = "slot-leased"
CLAIM_SLOT_FLYING = "slot-flying"
CLAIM_NO_FREE_COPY = "no-free-copy"
CLAIM_HOLDS_OTHER_SLOT = "holds-another-slot"
CLAIM_SLOT_LOCKED = "slot-locked"
CLAIM_NOT_YOUR_TURN = "waiting-turn"

# Refusals that end by themselves when a copy frees up: these wait in turn.
WAITABLE_REASONS = frozenset({CLAIM_CAP_REACHED, CLAIM_SLOT_LEASED, CLAIM_SLOT_FLYING,
                              CLAIM_NO_FREE_COPY, CLAIM_SLOT_LOCKED, CLAIM_NOT_YOUR_TURN})

# The waiting list: one entry per worktree. The name must not start with
# LEASE_PREFIX, or every checkout would read the file as a lease.
WAITING_FILE_NAME = ".ksp-copy-waiting.json"
WAITING_SCHEMA = "parsek-ksp-copy-waiting/1"
WAIT_TTL_SECONDS = 300

# decide_use reasons
USE_OK = "ok"
USE_NO_WORKTREE_LEASE = "no-worktree-lease"
USE_LEASE_MISSING = "lease-missing"
USE_TOKEN_MISMATCH = "token-mismatch"
USE_EXPIRED = "lease-expired"


class LeaseError(ValueError):
    """A lease argument the contract does not allow."""


# ---------------------------------------------------------------------------
# Paths and names
# ---------------------------------------------------------------------------


def lease_file_name(slot: str) -> str:
    slots.parse_slot_name(slot)
    return LEASE_PREFIX + slot + LEASE_SUFFIX


def lease_path(umbrella_root: str, slot: str) -> str:
    return os.path.join(umbrella_root, slots.AUTOMATION_DIR, lease_file_name(slot))


def slot_from_lease_name(filename: str) -> Optional[str]:
    """The slot a registry file name belongs to, or None (temp files, other names).
    A lease on a profile this checkout does not know counts like any other
    (``slots.slot_from_file_name``)."""
    return slots.slot_from_file_name(filename, LEASE_PREFIX, LEASE_SUFFIX)


def worktree_lease_path(worktree_root: str) -> str:
    return os.path.join(worktree_root, *WORKTREE_LEASE_RELPATH)


def _path_key(path: Optional[str]) -> str:
    if not path:
        return ""
    return os.path.normcase(os.path.normpath(os.path.abspath(path)))


def same_worktree(a: Optional[str], b: Optional[str]) -> bool:
    return bool(a) and bool(b) and _path_key(a) == _path_key(b)


def new_token() -> str:
    return secrets.token_hex(16)


def clamp_ttl(seconds) -> int:
    try:
        value = int(float(seconds))
    except (TypeError, ValueError):
        raise LeaseError("ttl must be a number of seconds, got %r" % (seconds,))
    if value < 60 or value > MAX_TTL_SECONDS:
        raise LeaseError("ttl must be 60..%d seconds, got %d" % (MAX_TTL_SECONDS, value))
    return value


def clamp_cap(value) -> int:
    if not isinstance(value, int) or isinstance(value, bool) or value < 1 or value > MAX_CAP:
        raise LeaseError("cap must be an int in 1..%d, got %r" % (MAX_CAP, value))
    return value


# ---------------------------------------------------------------------------
# Lease payloads
# ---------------------------------------------------------------------------


def _num(value) -> Optional[float]:
    if isinstance(value, bool):
        return None
    if isinstance(value, (int, float)):
        return float(value)
    return None


def expires_at(lease: Optional[Mapping]) -> Optional[float]:
    """Epoch seconds the lease ends at, or None for a malformed payload."""
    if not isinstance(lease, Mapping):
        return None
    renewed = _num(lease.get("renewedAt"))
    ttl = _num(lease.get("ttlSeconds"))
    if renewed is None or ttl is None or ttl <= 0:
        return None
    return renewed + ttl


def is_live(lease: Optional[Mapping], now: float) -> bool:
    """A well-formed lease before its expiry. A malformed or expired one is stale
    and blocks nobody (the next claim of that slot replaces it)."""
    end = expires_at(lease)
    if end is None:
        return False
    if not lease.get("token") or not lease.get("slot"):
        return False
    return now < end


def renew_due(lease: Optional[Mapping], now: float) -> bool:
    """Less than half the time to live is left. A runner that watches a flying lane
    renews only then: run.py renews at every attempt boundary by itself, so this is
    for a single attempt that outlasts the lease."""
    end = expires_at(lease)
    return end is None or end - now < float(lease["ttlSeconds"]) / 2.0


def live_leases(leases: Mapping[str, Optional[Mapping]], now: float) -> Dict[str, Mapping]:
    """slot -> lease for every live lease, keyed by the FILE's slot (a payload
    whose slot disagrees with its file name is treated as stale)."""
    out: Dict[str, Mapping] = {}
    for slot, lease in leases.items():
        if lease is not None and lease.get("slot") == slot and is_live(lease, now):
            out[slot] = lease
    return out


def build_lease(slot: str, token: str, owner: str, worktree: str, now: float, now_iso: str,
                ttl_seconds: int = DEFAULT_TTL_SECONDS, dll_sha256: Optional[str] = None,
                ) -> Dict:
    slots.parse_slot_name(slot)
    if not owner or not owner.strip():
        raise LeaseError("a lease needs an owner label (the thread or task name)")
    lease = {
        "schema": LEASE_SCHEMA,
        "slot": slot,
        "token": token,
        "owner": owner.strip(),
        "worktree": worktree,
        "claimedAt": float(now),
        "claimedIso": now_iso,
        "renewedAt": float(now),
        "ttlSeconds": int(ttl_seconds),
        "dllSha256": dll_sha256.lower() if dll_sha256 else None,
        "dllSource": DLL_SOURCE_CLAIM if dll_sha256 else None,
        "pinnedIso": now_iso if dll_sha256 else None,
    }
    return lease


def renewed(lease: Mapping, now: float, ttl_seconds: Optional[int] = None) -> Dict:
    """A copy renewed at ``now`` (optionally with a new time to live)."""
    out = dict(lease)
    out["renewedAt"] = float(now)
    if ttl_seconds is not None:
        out["ttlSeconds"] = int(ttl_seconds)
    return out


def with_pin(lease: Mapping, dll_sha256: Optional[str], source: str, now_iso: str) -> Dict:
    out = dict(lease)
    out["dllSha256"] = dll_sha256.lower() if dll_sha256 else None
    out["dllSource"] = source if dll_sha256 else None
    out["pinnedIso"] = now_iso if dll_sha256 else None
    return out


def worktree_ref(lease: Mapping) -> Dict:
    """The worktree half of a lease: what ``harness/.ksp-lease.json`` holds."""
    return {"schema": LEASE_SCHEMA, "slot": lease.get("slot"), "token": lease.get("token"),
            "owner": lease.get("owner")}


def holder_for_lease(lease: Mapping) -> Dict:
    """A machine-lock-shaped holder dict, so a refusal that a lease caused reads
    like every other holder line (machinelock.describe_holder)."""
    return {"pid": "lease", "worktree": lease.get("worktree") or "?",
            "selection": "lease:%s owner=%s" % (lease.get("slot"), lease.get("owner") or "?"),
            "startedIso": lease.get("claimedIso") or "?"}


def describe_lease(lease: Mapping, now: float) -> str:
    end = expires_at(lease)
    left = "?" if end is None else ("%dm" % max(0, int((end - now) // 60)))
    pin = lease.get("dllSha256")
    return "slot=%s owner=%s worktree=%s since=%s expiresIn=%s dll=%s%s%s" % (
        lease.get("slot"), lease.get("owner") or "?", lease.get("worktree") or "?",
        lease.get("claimedIso") or "?", left, (pin[:12] if pin else "unpinned"),
        (" (%s)" % lease.get("dllSource")) if pin and lease.get("dllSource") else "",
        "" if slots.is_known_slot(lease.get("slot")) else " (profile unknown to this checkout)")


# ---------------------------------------------------------------------------
# Decisions
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class ClaimDecision:
    ok: bool
    reason: str
    slot: Optional[str] = None
    detail: str = ""


def decide_claim(leases: Mapping[str, Optional[Mapping]], now: float, profile: str,
                 worktree: str, cap: int = DEFAULT_CAP, copy: Optional[int] = None,
                 provisioned_slots: Iterable[str] = (),
                 flying_slots: Iterable[str] = ()) -> ClaimDecision:
    """Which slot this worktree gets, or why not.

    - A worktree holds at most one lease: claiming again returns the slot it
      already holds (the shell renews it), unless ``copy`` names another slot.
    - ``copy`` asks for one copy; without it the lowest-numbered free copy of
      ``profile`` is chosen, provisioned copies first (so a thread that wants to
      provision its own may still pass ``--copy``).
    - At most ``cap`` copies in use machine-wide: live leases plus
      ``flying_slots``, the ``automation/`` copies a KSP is running from now
      (``slotrun.automation_slots_flying``)."""
    live = live_leases(leases, now)
    unleased = sorted(set(flying_slots) - set(live))
    wanted = slots.slot_name(profile, copy) if copy is not None else None
    for slot, lease in sorted(live.items()):
        if same_worktree(lease.get("worktree"), worktree):
            if not slots.is_known_slot(slot):
                return ClaimDecision(False, CLAIM_HOLDS_OTHER_SLOT, slot,
                                     "this worktree already leases %s, a profile unknown to this "
                                     "checkout; release it from the branch that claimed it, or "
                                     "wait until it expires" % slot)
            if wanted is not None and wanted != slot:
                return ClaimDecision(False, CLAIM_HOLDS_OTHER_SLOT, slot,
                                     "this worktree already leases %s; release it first" % slot)
            return ClaimDecision(True, CLAIM_ALREADY_HELD, slot,
                                 "this worktree already leases %s" % slot)
    if wanted is not None and wanted in live:
        return ClaimDecision(False, CLAIM_SLOT_LEASED, wanted,
                             describe_lease(live[wanted], now))
    if wanted is not None and wanted in unleased:
        return ClaimDecision(False, CLAIM_SLOT_FLYING, wanted,
                             "a KSP is running from %s with no live lease" % wanted)
    if len(live) + len(unleased) >= cap:
        return ClaimDecision(False, CLAIM_CAP_REACHED, None,
                             "%d copies in use (%d live lease(s), %d running KSP(s) with no "
                             "lease), cap %d: %s" % (
                                 len(live) + len(unleased), len(live), len(unleased), cap,
                                 "; ".join([describe_lease(l, now) for _s, l in sorted(live.items())]
                                           + ["slot=%s KSP running, no lease" % s
                                              for s in unleased])))
    if wanted is not None:
        return ClaimDecision(True, CLAIM_NEW, wanted, "requested copy %d" % copy)
    provisioned = set(provisioned_slots)
    candidates = [slots.slot_name(profile, k) for k in range(1, slots.MAX_COPIES + 1)]
    free = [s for s in candidates if s not in live and s not in unleased]
    ready = [s for s in free if s in provisioned]
    if ready:
        return ClaimDecision(True, CLAIM_NEW, ready[0], "lowest free provisioned copy")
    if free:
        return ClaimDecision(True, CLAIM_NEW, free[0],
                             "no free provisioned copy; %s must be provisioned under the lease"
                             % free[0])
    return ClaimDecision(False, CLAIM_NO_FREE_COPY, None, "every copy of %s is leased" % profile)


# ---------------------------------------------------------------------------
# The waiting list
# ---------------------------------------------------------------------------


def waiting_path(umbrella_root: str) -> str:
    return os.path.join(umbrella_root, slots.AUTOMATION_DIR, WAITING_FILE_NAME)


def live_waiting(entries: Iterable, now: float) -> List[Dict]:
    """The well-formed entries that asked within ``WAIT_TTL_SECONDS``, longest
    waiting first, one per worktree. Anything else is dropped."""
    out: List[Dict] = []
    for entry in entries:
        if not isinstance(entry, Mapping):
            continue
        first, last = _num(entry.get("firstAskedAt")), _num(entry.get("lastAskedAt"))
        worktree, profile = entry.get("worktree"), entry.get("profile")
        cap, copy = entry.get("cap"), entry.get("copy")
        if (first is None or last is None or not math.isfinite(first)
                or not math.isfinite(last) or abs(now - last) > WAIT_TTL_SECONDS
                or not isinstance(worktree, str) or not worktree
                or not isinstance(profile, str) or not profile
                or not isinstance(cap, int) or not (copy is None or isinstance(copy, int))):
            continue
        out.append(dict(entry))
    out.sort(key=lambda e: float(e["firstAskedAt"]))
    seen, unique = set(), []
    for entry in out:
        key = _path_key(entry["worktree"])
        if key not in seen:
            seen.add(key)
            unique.append(entry)
    return unique


def with_waiting(entries: Iterable, now: float, worktree: str, owner: str, profile: str,
                 copy: Optional[int], cap: int) -> List[Dict]:
    """The list after ``worktree`` asked again: it keeps the place it has (and
    may ask for something else), or joins at the end."""
    live = live_waiting(entries, now)
    first = next((e["firstAskedAt"] for e in live if same_worktree(e["worktree"], worktree)), now)
    mine = {"worktree": worktree, "owner": owner, "profile": profile, "copy": copy, "cap": cap,
            "firstAskedAt": float(first), "lastAskedAt": float(now)}
    return live_waiting([e for e in live if not same_worktree(e["worktree"], worktree)] + [mine],
                        now)


def without_waiting(entries: Iterable, now: float, worktree: str) -> List[Dict]:
    return [e for e in live_waiting(entries, now) if not same_worktree(e["worktree"], worktree)]


def describe_waiting(entry: Mapping, now: float) -> str:
    copy = entry.get("copy")
    return "owner=%s wants=%s%s cap=%s waiting=%dm lastAsked=%ds ago worktree=%s" % (
        entry.get("owner") or "?", entry.get("profile"), "" if copy is None else " copy %d" % copy,
        entry.get("cap"), max(0, int((now - entry["firstAskedAt"]) // 60)),
        max(0, int(now - entry["lastAskedAt"])), entry.get("worktree"))


def _slot_for_waiting(entry: Mapping, leases: Mapping[str, Optional[Mapping]], now: float,
                      provisioned_slots: Iterable[str], flying_slots: Iterable[str],
                      locked_slots: Iterable[str]) -> Optional[str]:
    """The copy ``entry`` would get now, or None when it could not take one."""
    profile, copy, cap = entry["profile"], entry.get("copy"), entry["cap"]
    if profile in slots.PROFILE_PORT_BASE:
        try:
            decision = decide_claim(leases, now, profile, entry["worktree"], cap=cap, copy=copy,
                                    provisioned_slots=provisioned_slots,
                                    flying_slots=flying_slots)
        except slots.SlotError:
            return None
        if not decision.ok or decision.reason == CLAIM_ALREADY_HELD:
            return None
        return None if decision.slot in set(locked_slots) else decision.slot
    # A profile only a newer checkout knows: it waits its turn like any other,
    # judged by the cap and, when it asked for one copy, by that copy's name.
    live = live_leases(leases, now)
    if any(same_worktree(l.get("worktree"), entry["worktree"]) for l in live.values()):
        return None
    used = set(live) | set(flying_slots)
    name = profile if copy in (None, 1) else "%s-%d" % (profile, copy)
    if len(used) >= cap or (copy is not None and name in used):
        return None
    while name in used:
        name += "+"   # any free copy will do; only the place it takes matters here
    return None if name in set(locked_slots) else name


def decide_turn(leases: Mapping[str, Optional[Mapping]], now: float, profile: str,
                worktree: str, waiting: Iterable, cap: int = DEFAULT_CAP,
                copy: Optional[int] = None, provisioned_slots: Iterable[str] = (),
                flying_slots: Iterable[str] = (), locked_slots: Iterable[str] = (),
                ) -> ClaimDecision:
    """``decide_claim``, then first come first served.

    Every worktree that has waited longer and could take a copy now gets one set
    aside; the claim passes only when it still fits beside them. One that could
    not take a copy anyway (its lower cap, its copy in use) holds nobody up.
    ``provisioned_slots`` spans every profile."""
    provisioned = list(provisioned_slots)
    decision = decide_claim(leases, now, profile, worktree, cap=cap, copy=copy,
                            provisioned_slots=provisioned, flying_slots=flying_slots)
    if not decision.ok or decision.reason == CLAIM_ALREADY_HELD:
        return decision
    aside: Dict[str, Optional[Mapping]] = dict(leases)
    ahead: List[Mapping] = []
    for entry in live_waiting(waiting, now):
        if same_worktree(entry["worktree"], worktree):
            break
        slot = _slot_for_waiting(entry, aside, now, provisioned, flying_slots, locked_slots)
        if slot is None:
            continue
        aside[slot] = {"slot": slot, "token": "set-aside", "owner": entry.get("owner"),
                       "worktree": entry["worktree"], "renewedAt": float(now),
                       "ttlSeconds": WAIT_TTL_SECONDS}
        ahead.append(entry)
    if not ahead:
        return decision
    beside = decide_claim(aside, now, profile, worktree, cap=cap, copy=copy,
                          provisioned_slots=provisioned, flying_slots=flying_slots)
    if beside.ok:
        return beside
    return ClaimDecision(False, CLAIM_NOT_YOUR_TURN, None,
                         "a copy is free, but %d waited longer: %s" % (
                             len(ahead), "; ".join(describe_waiting(e, now) for e in ahead)))


@dataclass(frozen=True)
class UseDecision:
    ok: bool
    reason: str
    slot: Optional[str] = None
    detail: str = ""


def decide_use(ref: Optional[Mapping], lease: Optional[Mapping], now: float) -> UseDecision:
    """May this worktree (its ``harness/.ksp-lease.json`` = ``ref``) act under the
    lease registered for ``ref``'s slot (``lease``)?"""
    if not isinstance(ref, Mapping) or not ref.get("slot") or not ref.get("token"):
        return UseDecision(False, USE_NO_WORKTREE_LEASE, None,
                           "this worktree holds no lease (python tools/ksp_lease.py claim "
                           "--owner <thread>)")
    slot = str(ref.get("slot"))
    if not isinstance(lease, Mapping):
        return UseDecision(False, USE_LEASE_MISSING, slot,
                           "no lease file for %s (released, or never claimed); claim again"
                           % slot)
    if lease.get("token") != ref.get("token") or lease.get("slot") != slot:
        return UseDecision(False, USE_TOKEN_MISMATCH, slot,
                           "the lease of %s now belongs to %s" % (slot, describe_lease(lease, now)))
    if not is_live(lease, now):
        return UseDecision(False, USE_EXPIRED, slot,
                           "the lease of %s expired; claim again" % slot)
    return UseDecision(True, USE_OK, slot, describe_lease(lease, now))


def decide_dll_pin(lease: Mapping, deployed_sha256: Optional[str]) -> Optional[Tuple[str, str]]:
    """(expected, actual) when the deployed DLL is not the lease's pin, else None.
    An unpinned lease refuses too: a leased run flies only a DLL its owner chose."""
    pin = lease.get("dllSha256")
    actual = (deployed_sha256 or "").lower() or "missing"
    if not pin:
        return ("unpinned (provision the copy under the lease)", actual)
    if actual != str(pin).lower():
        return (str(pin).lower(), actual)
    return None


def others_live(leases: Mapping[str, Optional[Mapping]], now: float, slot: str) -> List[str]:
    """Live leased slots other than ``slot`` (who still needs the Unity prefs snapshot)."""
    return sorted(s for s in live_leases(leases, now) if s != slot)


def parse_ksp_lease_ref(obj) -> Optional[Dict]:
    """The worktree file's payload, or None when it is not a lease reference."""
    if not isinstance(obj, Mapping):
        return None
    slot = obj.get("slot")
    token = obj.get("token")
    if not isinstance(slot, str) or not isinstance(token, str) or not token:
        return None
    try:
        slots.parse_slot_name(slot)
    except slots.SlotError:
        return None
    return dict(obj)
