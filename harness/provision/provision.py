#!/usr/bin/env python3
"""M-A6 automation-stack provisioner.

Provisions a byte-for-byte reproducible KSP automation instance for the mission
harness: a pinned kRPC + built TestingTools shim + MechJeb2 + KRPC.MechJeb
stack, a cloned KSP instance, the Parsek DLL under test deployed via a hashed
staging copy, and a manifest the harness reads to REFUSE running against a
drifted instance.

Entry point:
    python harness/provision/provision.py --profile stock-minimal [--repair] [--dry-run]
    python harness/provision/provision.py --profile stock-minimal --copy 2   # slot copy
    python harness/provision/provision.py --profile stock-minimal --copy 2 --remove

--copy K (default 1) provisions the parallel-run slot copy K (harness/lib/slots.py):
copy 1 is the profile's own instanceDir, copy K >= 2 is automation/<profile>-<K>,
provisioned identically except for its kRPC ports. --remove deletes copy K >= 2,
unlinking its junctions without following them. A profile's own instance goes only
with --remove-finished-profile, which the owner's cleanup command passes; no test
session uses it.

Behavior phases (design docs/dev/design-autotest-stack-setup.md), each a
function, each idempotent and logged:
    PREFLIGHT -> PIN -> DOWNLOAD -> BUILD-TT -> PAIR -> CLONE -> SETTINGS
      -> DEPLOY -> INSTALL -> MM-CACHE -> MANIFEST -> VERIFY

--dry-run prints the full action plan and computes drift where the instance
already exists, but performs NO network access, downloads, builds, clones,
junction creation, or writes outside harness/provision/. All pure decisions
live in provlib.py so they are unit-tested without side effects.

Status (v1): this module is the dry-run PLANNER plus the pure decision library
(provlib.py). Live execution of the heavy provisioning phases (BUILD-TT, CLONE,
INSTALL -- and by extension the SETTINGS/DEPLOY/MM-CACHE/MANIFEST writes that
follow them) is NOT yet implemented: a non-dry-run invocation aborts loudly at
the first unimplemented phase rather than half-provisioning an instance or
writing a manifest that claims a completeness the run cannot back. --repair is
likewise unimplemented and aborts. Live execution lands with the coordinated
smoke-run task (design doc, "Test Plan" / "Deferred to live execution").

stdlib only; ASCII only.
"""

from __future__ import annotations

import argparse
import datetime
import hashlib
import json
import os
import subprocess
import sys
import tomllib
from dataclasses import dataclass, field
from typing import Dict, List, Optional, Sequence, Tuple

import machinelock  # shared lock I/O with run.py; pure decisions live in provlib
import provlib

_LIB_DIR = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), os.pardir, "lib"))
if _LIB_DIR not in sys.path:
    sys.path.append(_LIB_DIR)  # appended: nothing in harness/lib may shadow this dir

import slots  # noqa: E402  (the shared slots contract: names, dirs, ports, lock paths)
import leases  # noqa: E402  (the copy-lease contract: one thread owns one install copy)

import krpcdocs  # noqa: E402  (run.py hides kRPC's doc XML for a boot; INSTALL undoes a leftover)
import leaseio  # noqa: E402  (copy-lease file I/O, shared with run.py and tools/ksp_lease.py)
import outsidelinks  # noqa: E402  (what in a copy leads outside the umbrella, shared with run.py)

# ---------------------------------------------------------------------------
# Paths + context
# ---------------------------------------------------------------------------

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))          # harness/provision
WORKTREE_ROOT = os.path.abspath(os.path.join(SCRIPT_DIR, "..", ".."))
PINS_PATH = os.path.join(SCRIPT_DIR, "pins.toml")
PROFILES_DIR = os.path.join(SCRIPT_DIR, "profiles")
CACHE_DIR = os.path.join(SCRIPT_DIR, ".cache")
STAGE_DIR = os.path.join(SCRIPT_DIR, ".stage")

# Distinctive Parsek UTF-16 signature strings for the DLL-identity grep
# (.claude/CLAUDE.md recipe). Pinned so the check survives ordinary builds; the
# counts are recorded (not asserted equal to a fixed number) so a rename shows
# as drift rather than a spurious abort. A missing signature (count 0) fails.
PARSEK_SIGNATURE_STRINGS = ("ParsekFlight", "GhostPlaybackEngine")


@dataclass
class ProvisionContext:
    profile_name: str
    pins: Dict
    profile: Dict
    umbrella_root: str
    dry_run: bool
    repair: bool
    parsek_dll_override: Optional[str]
    # Optional --krpc-src override: a dev-supplied kRPC git clone (e.g. the
    # umbrella mods/krpc) used instead of the module-owned .cache/krpc-src clone.
    krpc_src_override: Optional[str] = None
    log_lines: List[str] = field(default_factory=list)
    aborted: bool = False
    abort_reason: str = ""
    # SF2: live-run log lines are buffered in log_lines and NOT written to the
    # instance provision-log.txt until the EC-16 alias gate passes, so no file is
    # ever created at the alias target (a mis-configured instanceDir that nests
    # in / equals the read-only dev install). Flipped True + flushed in PREFLIGHT.
    log_file_enabled: bool = False
    # SF9: the prior provision-manifest.json (if any) + whether it describes a
    # COMPLETE provision (manifest present AND no .provision-incomplete marker).
    # Populated once after PREFLIGHT on a live run; the idempotent skip fast path
    # trusts on-disk state only when prior_complete is True.
    prior_manifest: Optional[Dict] = None
    prior_complete: bool = False
    # Parallel-run slot copy (harness/lib/slots.py). 1 = the profile's own
    # instanceDir, exactly as before slots existed; k >= 2 = automation/<profile>-<k>.
    copy: int = 1
    # --lease: this worktree's live copy lease (harness/lib/leases.py). The
    # provision then takes only that copy's slot lock (never the machine lock),
    # touches only that copy, and re-pins the lease to the DLL it deployed.
    lease: Optional[Dict] = None
    # --without-parsek: the leased copy as a player's KSP without the mod. Never
    # admitted for a lane; a plain provision puts Parsek back.
    without_parsek: bool = False

    @property
    def dev_install(self) -> str:
        # The clone source. Relative (every profile but steam-mirror): under the
        # umbrella root, as always. Absolute: an install outside the umbrella the
        # harness only reads (provlib.resolve_base_install).
        return provlib.resolve_base_install(self.umbrella_root, self.profile.get("baseInstall"))[0]

    @property
    def stock_install(self) -> str:
        """Where Squad / SquadExpansion are junctioned to: the dev install, also for
        a read-only base (provlib.stock_payload_install)."""
        return provlib.stock_payload_install(self.umbrella_root, self.profile)

    @property
    def base_read_only(self) -> bool:
        """``baseInstallReadOnly``: the base install is never written and shares no
        file with the instance, so everything taken from it is a real copy, and no
        file attribute is ever cleared through a link (_unlink_existing_file)."""
        return bool(self.profile.get("baseInstallReadOnly"))

    @property
    def links_shared_assets(self) -> bool:
        """CLONE hard-links the KSP data dir's shared asset files from the dev install
        (provlib.profile_links_shared_assets): every profile but a read-only base's."""
        return provlib.profile_links_shared_assets(self.profile)

    @property
    def clone_skip_toplevel(self) -> tuple:
        """The profile's extra top-level CLONE skips (``cloneSkipTopLevel``)."""
        return tuple(self.profile.get("cloneSkipTopLevel") or ())

    @property
    def instance_rel(self) -> str:
        """The instance dir relative to the umbrella root, forward slashes."""
        if self.copy >= 2:
            return "/".join(slots.instance_relpath(self.profile_name, self.copy))
        return self.profile.get("instanceDir", "automation/instance")

    @property
    def instance_dir(self) -> str:
        return os.path.join(self.umbrella_root, self.instance_rel)

    @property
    def slot(self) -> str:
        """The slot name: the instance dir's basename (the key run.py and the
        parallel runner use for the slot lock and the kRPC ports)."""
        return (self.instance_rel or "").replace("\\", "/").rstrip("/").split("/")[-1]

    @property
    def krpc_ports(self) -> tuple:
        """(rpc, stream) this instance's kRPC settings are stamped with. An
        instance whose basename is not a slot name keeps the legacy default."""
        try:
            return slots.krpc_ports_for_slot(self.slot)
        except slots.SlotError:
            return (provlib.KRPC_DEFAULT_RPC_PORT, provlib.KRPC_DEFAULT_STREAM_PORT)

    @property
    def parsek_gamedata(self) -> str:
        return os.path.join(self.instance_dir, "GameData", "Parsek")

    def log_path(self) -> str:
        return os.path.join(self.parsek_gamedata, "provision-log.txt")


# ---------------------------------------------------------------------------
# Logging
# ---------------------------------------------------------------------------


def log(ctx: ProvisionContext, level: str, step: str, message: str) -> None:
    """Emit one provisioning-log line to stdout, buffer it, and (live runs, ONLY
    after the EC-16 alias gate opened the log file) append it to
    provision-log.txt. Before the gate the line stays buffered so nothing is ever
    written at a mis-aliased instance target (SF2)."""
    line = provlib.format_log_line(level, step, message)
    ctx.log_lines.append(line)
    print(line)
    if not ctx.dry_run and ctx.log_file_enabled:
        _append_log_file(ctx, line)


def _append_log_file(ctx: ProvisionContext, line: str) -> None:
    try:
        os.makedirs(ctx.parsek_gamedata, exist_ok=True)
        with open(ctx.log_path(), "a", encoding="utf-8") as fh:
            fh.write(line + "\n")
    except OSError:
        pass  # never let logging failure mask the real work


def _enable_and_flush_log_file(ctx: ProvisionContext) -> None:
    """Open the instance provision-log.txt and flush every buffered line to it
    (SF2). Called ONLY after the EC-16 alias gate passes; a no-op under dry-run."""
    if ctx.dry_run or ctx.log_file_enabled:
        return
    ctx.log_file_enabled = True
    for line in ctx.log_lines:
        _append_log_file(ctx, line)


def abort(ctx: ProvisionContext, step: str, ec: str, detail: str) -> None:
    ctx.aborted = True
    ctx.abort_reason = "%s %s" % (ec, detail)
    log(ctx, "Error", step, "%s %s" % (ec, detail))


# ---------------------------------------------------------------------------
# Small I/O helpers (skipped entirely under --dry-run by their callers)
# ---------------------------------------------------------------------------


def sha256_file(path: str) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


# Variables that point a git command at a repository other than the one its
# -C folder holds. `git bisect run` started in a linked worktree exports
# GIT_DIR=<repo>/.git/worktrees/<name> to the step it runs, so a provision run
# from a bisect step would otherwise read and write the shared Parsek repository
# for every `git -C <cache>` call (todo PROVISION-GIT-CACHE-WALKS-UP).
_GIT_REPO_ENV_KEYS = ("GIT_DIR", "GIT_WORK_TREE", "GIT_COMMON_DIR", "GIT_INDEX_FILE",
                      "GIT_OBJECT_DIRECTORY", "GIT_ALTERNATE_OBJECT_DIRECTORIES",
                      "GIT_NAMESPACE", "GIT_PREFIX", "GIT_CONFIG")


def _git_env_without_repo_overrides() -> Dict[str, str]:
    """os.environ minus every variable that redirects git to another repository,
    so a git command acts on the folder it names."""
    env = dict(os.environ)
    for key in _GIT_REPO_ENV_KEYS:
        env.pop(key, None)
    return env


def _git_isolated_env(repo_dir: str) -> Dict[str, str]:
    """Environment for a git command aimed at a cache or override clone
    ``repo_dir``: no inherited repository override (see _GIT_REPO_ENV_KEYS),
    and GIT_CEILING_DIRECTORIES at ``repo_dir``'s parent, so a folder whose
    ``.git`` is missing, empty or broken makes the command FAIL instead of git
    walking up into the enclosing Parsek worktree (the cache lives under
    ``harness/provision/.cache``)."""
    env = _git_env_without_repo_overrides()
    env["GIT_CEILING_DIRECTORIES"] = os.path.dirname(os.path.abspath(repo_dir))
    return env


def _git_in(repo_dir: str, args: Sequence[str], **kwargs) -> subprocess.CompletedProcess:
    """Run ``git -C repo_dir <args>`` confined to ``repo_dir``'s own repository."""
    return subprocess.run(["git", "-C", repo_dir] + list(args),
                          env=_git_isolated_env(repo_dir), **kwargs)


def _git_is_own_repo(repo_dir: str) -> bool:
    """Read-only: True only when ``repo_dir`` is itself the root of a git work
    tree with its own ``.git`` directory. A ``.git`` folder left empty by an
    interrupted clone or a partial copy is NOT a repository: the caller then
    re-clones instead of running git there."""
    if not os.path.isdir(os.path.join(repo_dir, ".git")):
        return False
    out = _git_in(repo_dir, ["rev-parse", "--show-toplevel"], capture_output=True, text=True)
    if out.returncode != 0:
        return False
    top = (out.stdout or "").strip()
    if not top:
        return False
    norm = lambda p: os.path.normcase(os.path.realpath(p))
    if norm(top) != norm(repo_dir):
        return False
    # A ``.git`` directory may still borrow another repository's config and refs
    # through a ``commondir`` file (a copied linked-worktree admin folder); a
    # write would then land in that repository, so its common dir must be its own.
    common = _git_in(repo_dir, ["rev-parse", "--path-format=absolute", "--git-common-dir"],
                     capture_output=True, text=True)
    if common.returncode != 0:
        return False
    common_dir = (common.stdout or "").strip()
    return bool(common_dir) and norm(common_dir) == norm(os.path.join(repo_dir, ".git"))


def git_peel_commit(clone_dir: str, tag: str) -> str:
    """Return the commit sha an (possibly annotated) tag peels to, read-only.

    Uses ``git rev-parse <tag>^{commit}`` so an ANNOTATED tag (kRPC v0.5.4)
    resolves to the underlying commit, not the tag object (GT-1). Never checks
    the clone out to a different ref.
    """
    out = _git_in(
        clone_dir, ["rev-parse", "%s^{commit}" % tag],
        capture_output=True, text=True,
    )
    return (out.stdout or "").strip()


# ---------------------------------------------------------------------------
# Self-contained git-source resolution (module boundary). BUILD-TT + PIN read
# git-pinned components from a MODULE-OWNED clone under .cache/<comp>-src, never
# the umbrella mods/ clone (submodule readiness). The pure decision lives in
# provlib.resolve_git_source; the I/O (read-only probe + clone/fetch) is here.
# ---------------------------------------------------------------------------


def _git_source_cache_dir(comp: str) -> str:
    return os.path.join(CACHE_DIR, provlib.GIT_SOURCE_CACHE_DIRNAME.get(comp, "%s-src" % comp))


def _git_has_commit(clone_dir: str, commit: str) -> bool:
    """Read-only: True if ``clone_dir`` already has the pinned commit OBJECT (a
    blobless clone keeps every commit; only blobs are fetched lazily)."""
    if not commit:
        return False
    out = _git_in(
        clone_dir, ["rev-parse", "--verify", "--quiet", "%s^{commit}" % commit],
        capture_output=True, text=True,
    )
    return out.returncode == 0


def _normalize_repo_url(url: str) -> str:
    """Case-insensitive compare form for git remote URLs: trailing slashes and a
    trailing .git are cosmetic."""
    u = (url or "").strip().rstrip("/")
    if u.lower().endswith(".git"):
        u = u[:-4]
    return u.lower()


def _git_origin_matches(clone_dir: str, repo_url: str) -> bool:
    """Read-only: True if ``clone_dir``'s origin URL matches the pinned
    sourceRepo. A mismatch means the pin's fork moved since the cache was
    cloned (e.g. KRPC.MechJeb genhis -> darchambault); fetching from the stale
    origin can never deliver the new tag/commit. An unreadable origin also
    counts as a mismatch; the refetch path re-points a WRONG origin, while a
    clone with NO origin remote at all fails the subsequent set-url and aborts
    EC-4 fail-loud (delete the cache dir to recover)."""
    if not repo_url:
        return True  # no pin to compare against; EC-4 aborts later anyway
    out = _git_in(
        clone_dir, ["config", "--get", "remote.origin.url"],
        capture_output=True, text=True,
    )
    if out.returncode != 0:
        return False
    return _normalize_repo_url(out.stdout) == _normalize_repo_url(repo_url)


def _shallow_clone_source(ctx: ProvisionContext, comp: str, repo_url: str,
                          cache_dir: str, commit: str) -> bool:
    """Blobless clone the pinned repo into ``cache_dir`` (all refs, no blobs, no
    checkout); fetch the pinned commit explicitly if the initial clone lacks it."""
    import shutil
    os.makedirs(CACHE_DIR, exist_ok=True)
    if os.path.isdir(cache_dir):
        # A leftover dir without a usable .git: remove and reclone.
        shutil.rmtree(_long(cache_dir), ignore_errors=True)
    cmd = ["git", "clone", "--filter=blob:none", "--no-checkout", repo_url, cache_dir]
    log(ctx, "Info", "Source", "%s clone %s -> %s" % (comp, repo_url, cache_dir))
    res = subprocess.run(cmd, capture_output=True, text=True,
                         env=_git_isolated_env(cache_dir))
    if res.returncode != 0:
        abort(ctx, "Source", "EC-4",
              "git clone %s failed: %s" % (repo_url, (res.stderr or "").strip()[:200]))
        return False
    if not _git_has_commit(cache_dir, commit):
        return _fetch_source_commit(ctx, comp, cache_dir, commit)
    return True


def _fetch_source_commit(ctx: ProvisionContext, comp: str, cache_dir: str,
                         commit: str, repo_url: str = "") -> bool:
    """Refetch a stale cache clone (moved pin / interrupted earlier fetch / a
    fork re-pin), then assert the pinned commit is present. When ``repo_url``
    is given and the clone's origin differs (cached-wrong-origin), origin is
    re-pointed FIRST - fetching from a stale fork can never deliver the new
    pin's tag/commit."""
    if repo_url and not _git_origin_matches(cache_dir, repo_url):
        log(ctx, "Info", "Source",
            "%s origin re-pointed to %s (fork re-pin; stale cache origin)" % (comp, repo_url))
        res = _git_in(
            cache_dir, ["remote", "set-url", "origin", repo_url],
            capture_output=True, text=True,
        )
        if res.returncode != 0:
            abort(ctx, "Source", "EC-4",
                  "git remote set-url in %s failed: %s"
                  % (cache_dir, (res.stderr or "").strip()[:200]))
            return False
    # Not always "commit missing": cached-wrong-origin refetches even with the
    # commit present, because only the pinned remote carries the PIN tag.
    log(ctx, "Info", "Source", "%s fetch in %s (pin not satisfied by cache)" % (comp, cache_dir))
    # --force on tags: after a fork re-pin a SAME-NAMED tag can exist on both
    # remotes and a non-forced fetch refuses to clobber the cached one,
    # aborting a repair that should converge (Fable review NIT-8). Forcing is
    # safe here: the pinned remote is the identity authority and PIN
    # peel-verifies the tag afterwards.
    res = _git_in(
        cache_dir, ["fetch", "--filter=blob:none", "--tags", "--force", "origin"],
        capture_output=True, text=True,
    )
    if res.returncode != 0:
        abort(ctx, "Source", "EC-4",
              "git fetch in %s failed: %s" % (cache_dir, (res.stderr or "").strip()[:200]))
        return False
    if not _git_has_commit(cache_dir, commit):
        abort(ctx, "Source", "EC-4",
              "%s pinned commit %s absent after fetch (%s)" % (comp, commit, cache_dir))
        return False
    return True


def _ensure_git_source(ctx: ProvisionContext, comp: str,
                       override: Optional[str] = None) -> Optional[str]:
    """Resolve (and, on a live run, materialize) the module-owned git source
    clone for a git-pinned component, replacing the umbrella mods/ read. Returns
    the source dir to peel / git-show from, or None (aborted / unmaterialized).

    Memoized on ``ctx`` so PIN and BUILD-TT share one resolution (no double
    clone). Under --dry-run nothing is cloned: an already-present cache clone is
    reused for the read-only peel, otherwise the source is unmaterialized and the
    logged plan line states the clone/fetch a live run would do.
    """
    memo = getattr(ctx, "git_source_dirs", None)
    if memo is None:
        memo = {}
        ctx.git_source_dirs = memo
    if comp in memo:
        return memo[comp]

    pin = ctx.pins.get(comp, {})
    commit = pin.get("commit", "")
    repo_url = pin.get("sourceRepo", "")
    cache_dir = _git_source_cache_dir(comp)
    override_present = bool(override) and os.path.isdir(os.path.join(override, ".git"))
    cache_has_git = _git_is_own_repo(cache_dir)
    cache_has_commit = cache_has_git and _git_has_commit(cache_dir, commit)
    cache_origin_matches = (not cache_has_git) or _git_origin_matches(cache_dir, repo_url)
    decision = provlib.resolve_git_source(
        cache_dir, commit, override, override_present, cache_has_git,
        cache_has_commit, cache_origin_matches)
    log(ctx, "Info", "Source",
        "%s source-resolution action=%s reason=%s dir=%s (repo=%s commit=%s)"
        % (comp, decision.action, decision.reason, decision.source_dir,
           repo_url or "-", commit or "-"))

    if decision.action == "use-override":
        if not override_present:
            abort(ctx, "Source", "EC-4",
                  "--krpc-src %s is not a git clone (no .git)" % override)
            memo[comp] = None
            return None
        memo[comp] = decision.source_dir
        return decision.source_dir

    if ctx.dry_run:
        result = decision.source_dir if decision.action == "reuse-cache" else None
        memo[comp] = result
        return result

    # Live: materialize the module-owned cache clone.
    if not repo_url or provlib.is_open_pin(repo_url):
        abort(ctx, "Source", "EC-4", "%s has no sourceRepo pin to clone" % comp)
        memo[comp] = None
        return None
    if decision.action == "reuse-cache":
        # fetch=False: the cache clone already carries the pinned commit, so
        # source resolution makes no network round-trip (no clone, no refetch).
        # Trade-off: a same-origin cache holding the commit but missing the
        # pinned TAG no longer self-heals via the old always-fetch; PIN then
        # aborts EC-PIN - delete .cache/<comp>-src to recover.
        memo[comp] = decision.source_dir
        return decision.source_dir
    if decision.action == "clone":
        ok = _shallow_clone_source(ctx, comp, repo_url, cache_dir, commit)
    else:  # refetch-cache (incl. cached-wrong-origin: fetch re-points origin first)
        ok = _fetch_source_commit(ctx, comp, cache_dir, commit, repo_url)
    memo[comp] = cache_dir if ok else None
    return cache_dir if ok else None


# ---------------------------------------------------------------------------
# Phase functions
# ---------------------------------------------------------------------------


def phase_preflight(ctx: ProvisionContext) -> None:
    log(ctx, "Info", "Preflight", "umbrella-root=%s" % ctx.umbrella_root)
    log(ctx, "Info", "Preflight", "dev-install=%s" % ctx.dev_install)
    log(ctx, "Info", "Preflight", "instance-dir=%s" % ctx.instance_dir)
    log(ctx, "Info", "Preflight", "mode=%s repair=%s" % ("dry-run" if ctx.dry_run else "live", ctx.repair))
    log(ctx, "Info", "Preflight", "slot=%s copy=%d krpc-ports=%d/%d"
        % (ctx.slot, ctx.copy, ctx.krpc_ports[0], ctx.krpc_ports[1]))

    if not os.path.isdir(ctx.dev_install):
        abort(ctx, "Preflight", "EC-PRE", "dev install missing at %s" % ctx.dev_install)
        return
    if not os.path.isfile(PINS_PATH):
        abort(ctx, "Preflight", "EC-PRE", "pins.toml missing at %s" % PINS_PATH)
        return

    # Path-length guard (EC-7).
    if provlib.is_path_too_long(ctx.instance_dir):
        abort(ctx, "Preflight", "EC-7", "instance dir path too long: %s" % ctx.instance_dir)
        return

    # Dev-install aliasing guard (EC-16). The live primitives overwrite
    # settings.cfg, copy the DLL, and DELETE the MM cache; an instance dir that
    # equals, nests inside, or contains the read-only dev install (or is not
    # under automation/) would corrupt the clone source. ABORT before any write.
    inst_norm = os.path.normcase(os.path.normpath(ctx.instance_dir))
    dev_norm = os.path.normcase(os.path.normpath(ctx.dev_install))
    alias = provlib.check_instance_dir_alias(inst_norm, dev_norm, ctx.instance_rel)
    if not alias.ok:
        abort(ctx, "Preflight", "EC-16",
              "instance dir aliases the dev install (%s): instance=%s dev=%s"
              % (alias.reason, ctx.instance_dir, ctx.dev_install))
        return

    # The same guard by where the folders REALLY lead: with the instance dir, a folder
    # above it, or its GameData linked out of the umbrella, every write below (the log
    # file first) would land in another game. CLONE and VERIFY judge the entries.
    for folder in (ctx.instance_dir, os.path.join(ctx.instance_dir, "GameData"), ctx.parsek_gamedata):
        if os.path.lexists(folder) and not outsidelinks.stays_inside(folder, _allowed_roots(ctx)):
            abort(ctx, "Preflight", "EC-16", "%s leads out of the umbrella to %s"
                  % (folder, os.path.realpath(folder)))
            return

    # SF2: EC-16 passed -- the instance target is safe. Open the provision-log
    # file and flush every buffered PREFLIGHT line into it now.
    _enable_and_flush_log_file(ctx)

    # Lock decision (EC-10) -- pure logic; live acquisition writes the lockfile.
    #
    # THE SAME MACHINE LOCK run.py TAKES. This used to be a per-instance
    # `.provision.lock` that run.py's `.harness-run.lock` never read (and vice
    # versa), so a routine `provision.py --profile stock-minimal` could run its
    # DEPLOY phase -- overwriting Parsek.dll, settings, and the MM cache -- while
    # a sibling harness run held its own lock and was between KSP boots. The only
    # thing that ever stopped it was the coarse EC-1 "any KSP alive" probe below,
    # which passes during the harness's entire pre-launch and post-exit windows.
    # One shared file makes provisioning and running mutually exclusive.
    if ctx.lease is not None:
        _preflight_leased_lock(ctx)
        return
    lock_path = machinelock.lock_path_for(ctx.umbrella_root)
    if ctx.dry_run:
        # DECIDE ONLY: a dry-run reports whether it COULD acquire and writes
        # nothing. Refusing here keeps `--dry-run` an honest preview of the real
        # run's admission.
        live_lease = leaseio.first_live_lease(ctx.umbrella_root, _now(), _pid_alive)
        if live_lease is not None:
            abort(ctx, "Preflight", "EC-10",
                  "a copy lease is live (%s); a plain provision needs the whole machine. "
                  "Provision a leased copy with --lease from the worktree that holds it"
                  % leases.describe_lease(live_lease, _now()))
            return
        existing = machinelock.read_lock(lock_path)
        decision = provlib.acquire_lock(existing, os.getpid(), _now(), _pid_alive,
                                        lease_seconds=provlib.DEFAULT_LEASE_SECONDS)
        log(ctx, "Info", "Preflight", "lock decision=%s holder=%s path=%s (dry-run: not written)"
            % (decision.reason, decision.holder_pid, lock_path))
        if not decision.acquired:
            abort(ctx, "Preflight", "EC-10",
                  "machine locked by live %s; a harness run or another provision is active"
                  % machinelock.describe_holder(existing))
            return
    else:
        # THE SHARED PROTOCOL (machinelock.acquire), identical to the one run.py
        # takes. This was previously a second, weaker implementation inline here
        # whose FileExistsError branch unconditionally os.replace'd the lockfile
        # -- reachable with no stale lock at all, and it overwrote a live harness
        # run's lock and then DEPLOYed over its instance.
        # leaseio.acquire_machine also refuses (giving the lock back) while any
        # copy lease is live: a leased copy is provisioned only under its lease.
        acquired, reason, holder = leaseio.acquire_machine(
            lock_path, ctx.umbrella_root,
            payload_fn=lambda: {"pid": os.getpid(), "timestamp": _now(),
                                "worktree": WORKTREE_ROOT,
                                "selection": "provision:%s" % ctx.profile_name,
                                "startedIso": _utcnow_iso()},
            now_fn=_now,
            pid_alive_fn=_pid_alive,
            lease_seconds=provlib.DEFAULT_LEASE_SECONDS,
            log_fn=lambda level, msg: log(ctx, level, "Preflight", msg))
        log(ctx, "Info", "Preflight", "lock decision=%s path=%s" % (reason, lock_path))
        if acquired is None:
            if reason == leaseio.REFUSED_SLOT_HELD:
                _refuse_on_live_slot_locks(ctx, "Preflight")
                if ctx.aborted:
                    return
            abort(ctx, "Preflight", "EC-10",
                  "machine locked by live %s; a harness run or another provision is active"
                  % machinelock.describe_holder(holder))
            return
        # Record ownership so _finish removes ONLY a lock this run created (never
        # a lock a concurrent live run holds, which we would have refused above).
        ctx.lock_path = lock_path  # type: ignore[attr-defined]
        ctx.lock_acquired = True  # type: ignore[attr-defined]

    # Slot locks (parallel runs). Checked AFTER the machine lock so no new
    # runner can start in between; a live one left means a KSP may still be
    # flying in some instance under a runner that lost its machine lock.
    if not _refuse_on_live_slot_locks(ctx, "Preflight"):
        return

    # KSP-running check (EC-1). Best-effort: on a live run, refuse if the
    # instance exe is held open. Under dry-run we only log the intent.
    if not ctx.dry_run and _ksp_running_against(ctx.instance_dir):
        abort(ctx, "Preflight", "EC-1", "close KSP for instance %s" % ctx.profile_name)
        return
    log(ctx, "Info", "Preflight", "profile loaded name=%s devSourcedMods=%d"
        % (ctx.profile_name, len(ctx.profile.get("devSourcedMods", []) or [])))


def _preflight_leased_lock(ctx: ProvisionContext) -> None:
    """The lock half of PREFLIGHT under ``--lease``: no machine lock (a sibling
    lease may be flying its own copy right now), this copy's slot lock instead
    (so no leased run starts in it mid-provision, and a run already in it
    refuses this provision), and a PATH-SCOPED KSP check (a KSP in another copy
    is expected)."""
    lease = ctx.lease or {}
    decision, current = leaseio.resolve(WORKTREE_ROOT, ctx.umbrella_root, _now())
    if not decision.ok or decision.slot != ctx.slot:
        abort(ctx, "Preflight", "EC-10", "copy lease not usable (%s: %s)"
              % (decision.reason, decision.detail))
        return
    log(ctx, "Info", "Preflight", "lease mode %s (machine lock not taken)"
        % leases.describe_lease(current or lease, _now()))
    if ctx.dry_run:
        if not _refuse_on_live_slot_locks(ctx, "Preflight", only_slot=ctx.slot):
            return
    else:
        slot_lock = slots.slot_lock_path(ctx.umbrella_root, ctx.slot)
        acquired, reason, holder = machinelock.acquire(
            slot_lock,
            payload_fn=lambda: {"pid": os.getpid(), "timestamp": _now(),
                                "worktree": WORKTREE_ROOT, "slot": ctx.slot,
                                "selection": "provision:%s (lease)" % ctx.slot,
                                "startedIso": _utcnow_iso()},
            now_fn=_now, pid_alive_fn=_pid_alive,
            lease_seconds=provlib.DEFAULT_LEASE_SECONDS,
            log_fn=lambda level, msg: log(ctx, level, "Preflight", msg))
        log(ctx, "Info", "Preflight", "slot-lock decision=%s path=%s" % (reason, slot_lock))
        if acquired is None:
            abort(ctx, "Preflight", "EC-10",
                  "slot %s locked by live %s; a run is flying in the leased copy"
                  % (ctx.slot, machinelock.describe_holder(holder)))
            return
        ctx.lock_path = slot_lock  # type: ignore[attr-defined]
        ctx.lock_acquired = True  # type: ignore[attr-defined]
    if not ctx.dry_run:
        running = _ksp_running_in_dir(ctx.instance_dir)
        if running:
            abort(ctx, "Preflight", "EC-1", "close KSP for the leased copy %s (pid=%s)"
                  % (ctx.slot, ", ".join(str(pid) for pid, _exe in running)))
            return
    log(ctx, "Info", "Preflight", "profile loaded name=%s devSourcedMods=%d"
        % (ctx.profile_name, len(ctx.profile.get("devSourcedMods", []) or [])))


def _refuse_on_live_slot_locks(ctx: ProvisionContext, step: str,
                               only_slot: Optional[str] = None) -> bool:
    """Abort EC-10 while a live slot lock exists (every slot, or ``only_slot``).
    Returns True when nothing blocks. Dry-run decides the same and writes nothing."""
    states = machinelock.read_slot_locks(ctx.umbrella_root)
    if only_slot is not None:
        states = [st for st in states if st.slot == only_slot]
    live = provlib.live_slot_locks(states, os.getpid(), _now(), _pid_alive,
                                   lease_seconds=provlib.DEFAULT_LEASE_SECONDS)
    log(ctx, "Info", step, "slot locks found=%d live=%d%s"
        % (len(states), len(live), (" (scope=%s)" % only_slot) if only_slot else ""))
    if live:
        abort(ctx, step, "EC-10",
              "slot locked by live %s; a harness run is flying in that instance "
              "(wait for it, or stop its runner)"
              % "; ".join(provlib.describe_slot_lock(st) for st in live))
        return False
    return True


def _find_gamedata_leftovers(ctx: ProvisionContext) -> List[str]:
    """The mods in the instance's GameData that the profile does not name
    (provlib.leftover_gamedata_entries). Reads only."""
    gd = os.path.join(ctx.instance_dir, "GameData")
    try:
        entries = sorted(os.listdir(_long(gd)))
    except FileNotFoundError:
        return []

    def _loaded(rel: str) -> bool:
        path = _long(os.path.join(gd, *rel.split("/")))
        if os.path.isfile(path):
            return path.lower().endswith(provlib.LEFTOVER_LOADED_SUFFIXES)
        for _root, dirs, files in os.walk(path):
            dirs[:] = [d for d in dirs if d.lower() != "plugindata"]
            if any(f.lower().endswith(provlib.LEFTOVER_LOADED_SUFFIXES) for f in files):
                return True
        return False

    return provlib.leftover_gamedata_entries(
        ctx.pins, ctx.profile, entries,
        lambda rel: os.path.lexists(_long(os.path.join(gd, *rel.split("/")))), _loaded)


def _refuse_gamedata_leftovers(ctx: ProvisionContext) -> bool:
    """Refuse (EC-17) a copy that holds a mod the profile does not name: KSP would load it
    and a lane would fly another mod set than its profile says. Before the first write to the
    game, and nothing is moved or deleted here: the folder may be another branch's."""
    found = _find_gamedata_leftovers(ctx)
    if not found:
        log(ctx, "Info", "Preflight", "no mod in GameData that profile %s does not name" % ctx.profile_name)
        return True
    abort(ctx, "Preflight", "EC-17",
          "%s holds %d mod(s) that profile %s does not name, left by an earlier provision: %s. "
          "KSP would load them. Move them out of GameData (for example to %s), or provision "
          "from the branch whose profile names them; this script moves and deletes nothing"
          % (ctx.instance_dir, len(found), ctx.profile_name,
             ", ".join("GameData/%s" % f for f in found),
             os.path.join(ctx.umbrella_root, "logs", "provision-leftovers", ctx.slot)))
    return False


def check_leftovers(umbrella_root: str, pins: Dict, profiles_dir: str,
                    only_profile: Optional[str] = None) -> int:
    """``--check-leftovers``: name the leftover mods of every copy on disk (or of one
    profile's copies). Reads only and takes no lock, so it may run beside flights. 1 when
    any copy has one. A copy whose profile is not in this worktree cannot be judged and is
    named as such."""
    automation = os.path.join(umbrella_root, "automation")
    known = {os.path.splitext(f)[0] for f in os.listdir(profiles_dir) if f.endswith(".toml")}
    dirty = checked = 0
    for name in sorted(os.listdir(automation)) if os.path.isdir(automation) else []:
        if not os.path.isdir(os.path.join(automation, name, "GameData")):
            continue
        try:
            profile_name, copy = slots.parse_slot_name(name)
        except slots.SlotError:
            profile_name, copy = name, 1
        if only_profile and profile_name != only_profile:
            continue
        if profile_name not in known:
            print("[Provision][Warn][Leftovers] %s: not checked, this worktree has no profile %s"
                  % (name, profile_name))
            continue
        ctx = ProvisionContext(
            profile_name=profile_name, pins=pins,
            profile=load_toml(os.path.join(profiles_dir, "%s.toml" % profile_name)),
            umbrella_root=umbrella_root, dry_run=True, repair=False,
            parsek_dll_override=None, copy=copy)
        if ctx.profile.get("baseGameDataCopy") == provlib.BASE_GAMEDATA_COPY_ALL:
            if _enumerate_base_gamedata(ctx, ()) is None:
                print("[Provision][Warn][Leftovers] %s: not checked, its base install %s cannot be "
                      "listed" % (name, ctx.dev_install))
                continue
            _expand_base_gamedata(ctx)
        found = _find_gamedata_leftovers(ctx)
        checked += 1
        dirty += bool(found)
        print("[Provision][%s][Leftovers] %s: %s"
              % ("Warn" if found else "Info", name,
                 ", ".join("GameData/%s" % f for f in found) if found else "none"))
    print("[Provision][Info][Leftovers] checked=%d with-leftovers=%d" % (checked, dirty))
    return 1 if dirty else 0


def phase_pin(ctx: ProvisionContext) -> Dict[str, str]:
    """Resolve git-pinned components read-only and assert against pins.toml."""
    resolved: Dict[str, str] = {}
    for comp in ("krpc", "krpc_mechjeb"):
        pin = ctx.pins.get(comp, {})
        override = ctx.krpc_src_override if comp == "krpc" else None
        clone = _ensure_git_source(ctx, comp, override)
        if ctx.aborted:
            return resolved
        tag = pin.get("tag", "")
        expected = pin.get("commit", "")
        if not clone or not os.path.isdir(os.path.join(clone, ".git")):
            # No source clone materialized (dry-run without a pre-existing cache
            # clone): report the intended assertion instead of peeling.
            log(ctx, "Info", "Pin", "%s tag=%s expected-commit=%s (source not materialized%s)"
                % (comp, tag, expected, " in dry-run" if ctx.dry_run else ""))
            resolved[comp] = expected
            continue
        peeled = git_peel_commit(clone, tag)
        res = provlib.resolve_pin(peeled, expected)
        resolved[comp] = res.resolved or expected
        level = "Info" if res.ok else "Error"
        log(ctx, level, "Pin", "%s tag=%s -> %s %s"
            % (comp, tag, res.resolved or "(missing)", res.reason.upper()))
        if not res.ok:
            abort(ctx, "Pin", "EC-PIN", "%s pin %s does not match recorded commit %s"
                  % (comp, res.reason, expected))
            return resolved

    # GT-2 capability warning: v0.5.4 TestingTools has no auto-load / Quit /
    # SetLanded. Boot goes through the M-A2 LoadGame verb, quit via FlushAndQuit,
    # landed fixtures via SetOrbit.
    krpc_tag = ctx.pins.get("krpc", {}).get("tag", "")
    if krpc_tag == "v0.5.4":
        log(ctx, "Info", "Pin",
            "GT-2: kRPC v0.5.4 TestingTools lacks %s; boot via M-A2 LoadGame, "
            "quit via FlushAndQuit, land via SetOrbit (bootChannel=%s)"
            % (", ".join(provlib.MISSING_VS_MASTER),
               ctx.pins.get("testingtools", {}).get("bootChannel", "parsek-seam-LoadGame")))
    else:
        log(ctx, "Amber", "Pin",
            "kRPC pinned to non-v0.5.4 ref %s: auto-load flags come with an "
            "unreleased ABI and force the PAIR re-decision (darchambault 0.8.1)."
            % krpc_tag)
    return resolved


def _artifact_cache_entry(ctx: ProvisionContext, sha: Optional[str]) -> Optional[str]:
    """Absolute path of the shared cache entry for a pinned sha256, or None when the
    pin has no usable digest (``provlib.artifact_cache_key``)."""
    key = provlib.artifact_cache_key(sha)
    if key is None:
        return None
    return os.path.normpath(os.path.join(provlib.artifact_cache_dir(ctx.umbrella_root), key))


def _hash_cache_entry(path: Optional[str]) -> Optional[str]:
    """Fresh sha256 of a cache entry, None when absent or unreadable. Every use of
    a cached file re-hashes it here; nothing trusts a stored hash."""
    if path is None or not os.path.isfile(path):
        return None
    try:
        return sha256_file(path)
    except OSError:
        return None


def _write_cache_entry(ctx: ProvisionContext, path: str, data: bytes) -> None:
    """Atomically place verified bytes at ``path`` (tmp + os.replace, so a
    concurrent reader in another worktree sees the old entry or the new one, never
    a torn file). A failure is a Warn, never an abort: the cache is an optimisation
    and the verified bytes are already in hand."""
    tmp = "%s.tmp-%d" % (path, os.getpid())
    try:
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(tmp, "wb") as fh:
            fh.write(data)
        os.replace(tmp, path)
        log(ctx, "Info", "Download", "artifact cache populated %s (%d bytes)" % (path, len(data)))
    except OSError as exc:
        log(ctx, "Warn", "Download", "artifact cache write failed %s: %s" % (path, exc))
        try:
            if os.path.exists(tmp):
                os.remove(tmp)
        except OSError:
            pass


def _fetch_artifact(ctx: ProvisionContext, art: "provlib.PinnedArtifact"
                    ) -> "tuple[Optional[bytes], provlib.ArtifactFetchDecision]":
    """Bytes for one pinned artifact: the shared cache when its entry re-hashes to
    the committed sha256, else a download. Returns (None, decision) after an abort.
    The caller re-verifies the returned bytes against the pin either way."""
    entry = _artifact_cache_entry(ctx, art.sha256)
    # Read the entry ONCE and hash those bytes in memory: the bytes judged are the bytes
    # used, so a writer replacing the file between a hash and a second read cannot slip
    # unverified bytes through.
    cached: Optional[bytes] = None
    present = entry is not None and os.path.isfile(entry)
    if present:
        try:
            with open(entry, "rb") as fh:
                cached = fh.read()
        except OSError as exc:
            log(ctx, "Warn", "Download", "%s cache read failed %s: %s" % (art.name, entry, exc))
    decision = provlib.decide_artifact_fetch(
        art.sha256, present, sha256_bytes(cached) if cached is not None else None)
    if decision.action == provlib.FETCH_USE_CACHE:
        log(ctx, "Info", "Download", "%s %s %s (no download)" % (art.name, decision.reason, entry))
        return cached, decision
    if art.seed_only:
        abort(ctx, "Download", "EC-6", "%s %s %s, and its pin is seedOnly: never downloaded. Seed the "
              "cache from a folder that holds the zip (provision.py --seed-cache-from <folder>)"
              % (art.name, decision.reason, entry))
        return None, decision
    if decision.reason == provlib.FETCH_REASON_CORRUPT:
        log(ctx, "Warn", "Download", "%s %s: %s does not hash to the pinned sha256; "
            "ignoring it and downloading" % (art.name, decision.reason, entry))
    elif decision.reason == provlib.FETCH_REASON_MISS:
        log(ctx, "Info", "Download", "%s %s %s; downloading %s"
            % (art.name, decision.reason, entry, art.url))
    return _download(ctx, art.url), decision


def phase_download(ctx: ProvisionContext) -> None:
    """Fetch + verify the pinned release zips (live only), consulting the shared
    umbrella artifact cache (``provlib.ARTIFACT_CACHE_RELDIR``) by committed sha256
    before any download and populating it from every verified download. The profile's
    pinned optional mods (``provlib.pinned_mod_artifacts``) ride the same path."""
    for opt_name, key in provlib.profile_pinned_mods(ctx.profile):
        reason = provlib.validate_pinned_mod_pin(key, ctx.pins.get(key))
        if reason is not None:
            log(ctx, "Error", "Download", "pinned mod %s: %s (EC-13)" % (opt_name, reason))
            if not ctx.dry_run:
                abort(ctx, "Download", "EC-13", "pinned mod %s pin unusable" % opt_name)
                return
    if not _pinned_mods_coexist(ctx, "Download"):
        return
    pinned_mod_keys = {key for _name, key in provlib.profile_pinned_mods(ctx.profile)}
    for art in (provlib.pinned_release_artifacts(ctx.pins)
                + provlib.pinned_mod_artifacts(ctx.pins, ctx.profile)):
        comp, url, sha, name = art.comp, art.url, art.sha256, art.name
        if provlib.is_open_pin(sha):
            if ctx.dry_run:
                log(ctx, "Amber", "Download",
                    "%s sha256 is OPEN -- a live run would download, print the hash, and ABORT (EC-13). "
                    "url=%s" % (name, url))
                continue
            # If the URL itself is still OPEN (e.g. mechjeb2 has no download URL
            # yet), we cannot fetch anything to compute a hash. Fire EC-13
            # directly instead of calling _download("OPEN") and aborting with a
            # bogus EC-6 download-failed error.
            if provlib.is_open_pin(url):
                log(ctx, "Error", "Download",
                    "%s downloadUrl is OPEN (EC-13): record both the URL and its sha256 "
                    "in pins.toml and re-run." % name)
                abort(ctx, "Download", "EC-13", "%s url+sha256 OPEN" % comp)
                return
            # Live: download, compute, print, ABORT (never trust unverified bytes).
            data = _download(ctx, url)
            if data is None:
                return
            actual = sha256_bytes(data)
            log(ctx, "Error", "Download",
                "%s sha256 unrecorded (EC-13). computed=%s -- record it in pins.toml and re-run."
                % (name, actual))
            abort(ctx, "Download", "EC-13", "%s sha256 OPEN" % comp)
            return
        if ctx.dry_run:
            entry = _artifact_cache_entry(ctx, sha)
            dec = provlib.decide_artifact_fetch(
                sha, entry is not None and os.path.isfile(entry), _hash_cache_entry(entry))
            log(ctx, "Info", "Download", "%s url=%s expected-sha256=%s artifact-cache=%s "
                "(a live run would %s; no fetch in dry-run)"
                % (name, url, sha, dec.reason,
                   "use %s" % entry if dec.action == provlib.FETCH_USE_CACHE else "download"))
            continue
        # Live path.
        data, decision = _fetch_artifact(ctx, art)
        if data is None:
            return
        actual = sha256_bytes(data)
        ok = actual.lower() == str(sha).lower()
        log(ctx, "Info" if ok else "Error", "Download",
            "%s bytes=%d sha256 expected=%s actual=%s %s"
            % (name, len(data), sha, actual, "OK" if ok else "FAIL"))
        if not ok:
            abort(ctx, "Download", "EC-3", "%s sha256 mismatch" % comp)
            return
        if comp == "krpc" and not _assert_krpc_zip_layout(ctx, data):
            return  # SF4: wrong layout -> abort, never cache/install this zip
        if decision.populate:
            _write_cache_entry(ctx, _artifact_cache_entry(ctx, sha), data)
        if comp in pinned_mod_keys:
            # INSTALL reads a pinned mod from the shared artifact cache only, so a second
            # copy per worktree would just eat the disk (modded-parts pins about 0.9 GB).
            continue
        os.makedirs(CACHE_DIR, exist_ok=True)
        with open(os.path.join(CACHE_DIR, os.path.basename(url)), "wb") as fh:
            fh.write(data)


def _pinned_mods_coexist(ctx: ProvisionContext, phase: str) -> bool:
    """Log every clash between this profile's pinned mods and whatever else fills its
    GameData (``provlib.pinned_mod_conflicts``); a live run then aborts EC-13. True ==
    nothing clashes, or a dry run (which only reports)."""
    conflicts = provlib.pinned_mod_conflicts(ctx.pins, ctx.profile)
    for line in conflicts:
        log(ctx, "Error", phase, "pinned mod conflict: %s (EC-13)" % line)
    if conflicts and not ctx.dry_run:
        abort(ctx, phase, "EC-13", "pinned mods clash: %s" % "; ".join(conflicts))
        return False
    return True


def phase_build_tt(ctx: ProvisionContext, resolved: Dict[str, str]) -> None:
    """Build the 2-file TestingTools shim from the pinned kRPC ref (design BUILD-TT).

    Exports OrbitTools.cs + TestingTools.cs via ``git show`` at the PEEL-VERIFIED
    kRPC commit (``resolved['krpc']``, N12 -- not the mutable tag name, so a
    retagged ref cannot silently change the shim source), NEVER a working-tree
    build (GT-1); AutoLoadGame.cs / AutoSwitchVessel.cs deliberately dropped
    (GT-4). Authors a standalone SDK-style net472 shim csproj + minimal
    AssemblyInfo (GT-9 HintPaths into the dev Managed dir + the extracted release
    kRPC binaries), ``dotnet build -c Release``, asserts the AutoLoadGame type is
    ABSENT and the six control-capability RPCs are PRESENT in the built assembly
    (S-4 / N17), then hashes + caches TestingTools.dll.
    """
    tt = ctx.pins.get("testingtools", {})
    full = list(tt.get("fullSourceSetAtTag", provlib.TESTINGTOOLS_SHIM_SOURCES
                        + provlib.TESTINGTOOLS_DROPPED_SOURCES))
    sel = provlib.select_testingtools_sources(full)
    if not sel.ok:
        abort(ctx, "Build-TT", "EC-4", "shim source selection failed: %s" % sel.reason)
        return
    # N12: build from the peeled commit, not the tag. Falls back to the tag only
    # when a dry-run without the clone left resolved['krpc'] unpopulated.
    build_ref = resolved.get("krpc") or tt.get("sourceRepoRef", "v0.5.4")
    # Module-owned source (.cache/krpc-src or --krpc-src); PIN already resolved +
    # memoized it, so this reuses that decision without a second clone/log.
    krpc_src = _ensure_git_source(ctx, "krpc", ctx.krpc_src_override)
    if ctx.aborted:
        return
    log(ctx, "Info", "Build-TT",
        "shim sources=%s dropped=%s autoloader-excluded=%s build-ref=%s src=%s"
        % (",".join(sel.included), ",".join(sel.dropped), sel.autoloader_excluded,
           build_ref, krpc_src or "(unmaterialized)"))
    if ctx.dry_run:
        log(ctx, "Info", "Build-TT",
            "would git-show %s from %s@%s, author TestingTools.shim.csproj "
            "(net472, HintPaths into devInstall Managed + release kRPC), dotnet build -c Release, "
            "hash + cache; assert AutoLoadGame type ABSENT + six capability RPCs PRESENT (S-4)"
            % (",".join(sel.included), krpc_src or _git_source_cache_dir("krpc"), build_ref))
        return
    # SF9: skip the dotnet build only when a prior COMPLETE provision built the
    # shim from an UNCHANGED set of inputs and the cached TestingTools.dll still
    # matches the recorded hash. The shim is built with HintPaths into the release
    # kRPC binaries (from the kRPC release zip) AND the dev install's Managed
    # reference DLLs (the KSP version), so the cached hash alone is NOT proof the
    # dll is still fresh (reviewer S1). Every fresh input must be re-checked:
    #   - the peeled kRPC SOURCE commit (a retagged ref changes the shim source);
    #   - the kRPC RELEASE-ZIP pin (a moved releaseZipSha256 changes the linked
    #     compile refs even with the same commit) via _install_pin_stable;
    #   - the dev KSP buildID64 (a version bump changes the Managed reference
    #     DLLs the shim links against).
    cached = os.path.join(CACHE_DIR, "TestingTools.dll")
    recorded_tt = _prior_component(ctx, "testingtools").get("dllSha256")
    prior_krpc_commit = _prior_component(ctx, "krpc").get("commit")
    current_tt = sha256_file(cached) if os.path.isfile(cached) else None
    commit_stable = bool(build_ref) and build_ref == prior_krpc_commit
    krpc_pin_stable = _install_pin_stable(ctx, "krpc")
    recorded_b64 = (ctx.prior_manifest or {}).get("buildId64Sha256")
    dev_b64 = _dev_buildid64_sha(ctx)
    buildid_stable = bool(recorded_b64) and dev_b64 is not None and dev_b64 == recorded_b64
    inputs_stable = commit_stable and krpc_pin_stable and buildid_stable
    decision = provlib.decide_idempotent_skip(
        ctx.prior_complete and inputs_stable, recorded_tt, current_tt)
    if decision.skip:
        ctx.testingtools_dll = cached  # type: ignore[attr-defined]
        ctx.testingtools_sha = current_tt  # type: ignore[attr-defined]
        log(ctx, "Info", "Build-TT",
            "SF9 skip dotnet build (hash-match; cached TestingTools.dll sha256=%s; "
            "krpc-commit+releaseZip-pin+dev-buildID64 all stable)" % current_tt)
        return
    if ctx.prior_complete and not decision.skip:
        log(ctx, "Info", "Build-TT",
            "SF9 rebuild TestingTools (no skip): commit_stable=%s krpc_pin_stable=%s "
            "buildid_stable=%s hash-reason=%s"
            % (commit_stable, krpc_pin_stable, buildid_stable, decision.reason))
    _build_testingtools(ctx, sel, tt, build_ref, krpc_src)


def phase_pair(ctx: ProvisionContext) -> None:
    """Resolve KRPC.MechJeb against the pinned kRPC (GT-6 / EC-14)."""
    krpc_tag = ctx.pins.get("krpc", {}).get("tag", "")
    kmj = ctx.pins.get("krpc_mechjeb", {})
    decision = provlib.evaluate_krpc_mechjeb_pair(
        krpc_tag, kmj.get("fork", ""), kmj.get("tag", ""), kmj.get("pairedKrpcTag", ""))
    if not decision.requires_web_verify:
        log(ctx, "Info" if decision.ok else "Error", "Pair",
            "krpc_mechjeb fork=%s tag=%s pairedKrpcTag=%s vs krpc %s %s"
            % (kmj.get("fork"), kmj.get("tag"), kmj.get("pairedKrpcTag"), krpc_tag,
               "OK" if decision.ok else "MISMATCH"))
        if not decision.ok:
            abort(ctx, "Pair", "EC-14",
                  "krpc_mechjeb (fork=%s, tag=%s) is not a web-verified pair for kRPC v0.5.4 "
                  "(see provlib.PROVEN_KRPC_MECHJEB_PAIRS_V054)" % (kmj.get("fork"), kmj.get("tag")))
    else:
        log(ctx, "Amber", "Pair",
            "non-v0.5.4 kRPC pinned: pairing UNVERIFIED locally. Web-verify at "
            "github.com/Genhis/KRPC.MechJeb/releases and "
            "github.com/darchambault/KRPC.MechJeb/releases for the fork+tag whose "
            "'Updated for kRPC <ver>' matches the pin, then re-run.")
        abort(ctx, "Pair", "EC-14", "non-v0.5.4 pairing must be web-verified, not guessed")


def phase_clone(ctx: ProvisionContext):
    """Copy the mutable surface and junction the stock asset trees (design CLONE).

    Returns ``(junctionTargets, devSourcedMods_status)`` for the manifest. In a
    live run this writes the ``.provision-incomplete`` marker FIRST, pre-checks
    free space (EC-6), copies the mutable surface (exe, KSP data dir minus the
    junctioned ``StreamingAssets``, Internals, top-level files -- extended-length
    paths for deep trees, EC-7), junctions the stock asset payloads
    (``StreamingAssets`` + ``Squad`` + ``SquadExpansion``, mklink /J), and copies
    each dev-sourced mod folder recording its content tree-hash (EC-3). The marker
    is cleared LAST, only on VERIFY success. The dry-run plan records
    ``planned-copy`` for present mods and ``absent-source`` for an absent optional
    mod (EC-12).
    """
    junctions: Dict[str, str] = {}
    dev_status: Dict[str, str] = {}
    for tree in provlib.STOCK_JUNCTION_TREES:
        junctions[tree] = os.path.join(ctx.dev_install, tree)
    for name in provlib.STOCK_JUNCTION_GAMEDATA:
        junctions["GameData/%s" % name] = os.path.join(ctx.stock_install, "GameData", name)

    dev = ctx.profile.get("devSourcedMods", []) or []
    log(ctx, "Info", "Clone",
        "junction-targets=%d dev-sourced-copies=%d" % (len(junctions), len(dev)))
    for link, target in junctions.items():
        # Only GameData entries carry a copy-vs-junction classification; the bulk
        # asset trees (StreamingAssets) are always junctioned stock payloads.
        kind = (provlib.classify_gamedata_entry(os.path.basename(link), dev)
                if link.startswith("GameData/") else "junction-stock-tree")
        log(ctx, "Info", "Clone", "junction %s -> %s (%s)" % (link, target, kind))
    if not _check_clone_sources(ctx, junctions):
        return junctions, dev_status

    # EC-12: optional mods may be absent from the dev GameData. required=false ->
    # record absent-source + WARN; required=true and absent -> ABORT. Present ones join
    # the copy set. A PINNED entry (``pin = "<pins table>"``, e.g. PersistentRotation)
    # is never looked up here: INSTALL extracts it from the shared artifact cache.
    copy_mods: List[str] = list(dev)
    for opt in ctx.profile.get("optionalMods", []) or []:
        oname = opt.get("name", "")
        src = os.path.join(ctx.dev_install, "GameData", oname)
        source = provlib.decide_optional_mod_source(opt, os.path.isdir(src))
        if source == provlib.OPTIONAL_MOD_SOURCE_PINNED:
            log(ctx, "Info", "Clone",
                "optional mod %s pinned (pin=%s) -> INSTALL extracts it from the artifact cache"
                % (oname, opt.get("pin")))
        elif source == provlib.OPTIONAL_MOD_SOURCE_REPO:
            log(ctx, "Info", "Clone",
                "optional mod %s from this repository (%s) -> INSTALL copies it"
                % (oname, opt.get("repoFolder")))
        elif source == provlib.OPTIONAL_MOD_SOURCE_DEV_COPY:
            log(ctx, "Info", "Clone", "optional mod %s present -> copy" % oname)
            copy_mods.append(oname)
        elif source == provlib.OPTIONAL_MOD_SOURCE_ABORT:
            abort(ctx, "Clone", "EC-12", "required mod %s absent from dev GameData" % oname)
            return junctions, dev_status
        else:
            log(ctx, "Warn", "Clone",
                "EC-12 optional mod %s absent-source (required=false): %s"
                % (oname, opt.get("reason", "")))
            dev_status[oname] = "absent-source"

    if ctx.dry_run:
        for name in copy_mods:
            log(ctx, "Info", "Clone", "copy GameData/%s (%s)"
                % (name, provlib.classify_gamedata_entry(name, dev)))
            # "planned-copy": a dry-run plan preview. The real content tree-hash is
            # computed only by the live CLONE; do not record a forward-looking
            # "pending-hash" the run cannot fill.
            dev_status[name] = "planned-copy"
        log(ctx, "Info", "Clone",
            "would copy mutable surface (exe, KSP data dir, Internals, top-level) "
            "and create %d junctions via mklink /J" % len(junctions))
        if ctx.profile.get("baseGameDataResolved") is not None or ctx.base_read_only:
            _log_dry_run_copy_estimate(ctx, copy_mods)
        return junctions, dev_status

    # LIVE. SF6(a): re-run the EC-16 alias guard on the REALPATH-resolved instance
    # paths before the first instance write -- a junction/symlink could resolve a
    # string-clean path INTO the read-only dev install.
    if not _recheck_alias_resolved(ctx):
        return junctions, dev_status
    # Marker first (EC-6): any abort past this point leaves a half-provision the
    # harness refuses to admit; VERIFY clears it only on success.
    _write_incomplete_marker(ctx)
    # SF9: skip the bulk mutable-surface copy + junction (re)creation when a prior
    # COMPLETE provision left an instance whose buildID64 already matches AND whose
    # junctions still resolve (VERIFY re-checks buildID/settings/DLLs/junctions in
    # full afterward, so nothing this elides goes unverified).
    # A shared file hashes the same as a copy of it, so the hash gates below would
    # keep one: whatever leads outside the umbrella is placed again.
    leads_out = _outside_entries(ctx)
    if leads_out:
        log(ctx, "Info", "Clone", "placing again, they lead outside the umbrella: %s"
            % ", ".join(sorted(leads_out)))
    if not any(e.partition("/")[0] != "GameData" for e in leads_out) \
            and _clone_surface_skips(ctx, junctions):
        log(ctx, "Info", "Clone",
            "SF9 skip mutable-surface copy + junctions (hash-match; prior complete instance)")
        if not ctx.links_shared_assets:
            log(ctx, "Info", "Clone", "shared asset relink skipped: read-only base install")
        else:
            _relink_shared_assets(ctx)
    else:
        if not _precheck_free_space(ctx):
            return junctions, dev_status
        _clone_mutable_surface(ctx)
        if ctx.aborted:
            return junctions, dev_status
        _create_junctions(ctx, junctions)
        if ctx.aborted:
            return junctions, dev_status
    gd_instance = os.path.join(ctx.instance_dir, "GameData")
    os.makedirs(_long(gd_instance), exist_ok=True)
    _remove_outside_leftovers(ctx, leads_out, copy_mods, junctions)
    prior_dev = (ctx.prior_manifest or {}).get("devSourcedMods", {}) or {}
    skipped_mods = 0
    for name in copy_mods:
        src = os.path.join(ctx.dev_install, "GameData", name)
        dst = os.path.join(gd_instance, name)
        if not os.path.exists(src):
            abort(ctx, "Clone", "EC-3", "dev-sourced mod %s vanished mid-run: %s" % (name, src))
            return junctions, dev_status
        # SF9/S3: skip re-copying a dev-sourced mod ONLY when the fresh DEV-SOURCE
        # tree-hash equals BOTH the recorded manifest hash AND the instance
        # tree-hash (dev-source == recorded == instance). Comparing instance vs
        # manifest alone is a proxy that never notices a dev-side mod UPDATE: the
        # instance still matches the old recorded hash so the skip fires and the
        # update never propagates (pre-SF9 re-copied every run). Gating on the
        # fresh source (mirror of the DEPLOY Parsek.dll pattern) re-copies the
        # instant the dev source changes.
        recorded = prior_dev.get(name)
        recorded_hash = recorded if recorded not in ("absent-source", "planned-copy") else None
        src_hash = _content_tree_hash(src, ctx)
        current = _content_tree_hash(dst, ctx) if os.path.isdir(dst) or os.path.isfile(dst) else None
        source_matches_recorded = recorded_hash is not None and recorded_hash == src_hash
        decision = provlib.decide_idempotent_skip(
            ctx.prior_complete and source_matches_recorded
            and "GameData/%s" % name not in leads_out,
            src_hash, current)
        if decision.skip:
            dev_status[name] = current
            skipped_mods += 1
            continue
        dst_hash = _copy_and_verify_dev_mod(ctx, name, src, dst)
        if ctx.aborted:
            return junctions, dev_status
        dev_status[name] = dst_hash
        log(ctx, "Info", "Clone",
            "copied GameData/%s tree-hash=%s (instance-verified reason=%s)"
            % (name, dst_hash, decision.reason))
    if skipped_mods:
        log(ctx, "Info", "Clone",
            "SF9 skipped %d/%d dev-sourced mod copies (hash-match)" % (skipped_mods, len(copy_mods)))
    return junctions, dev_status


def _allowed_roots(ctx: ProvisionContext) -> List[str]:
    """The folders a copy may share files with: the umbrella, and nothing else."""
    return [ctx.umbrella_root]


def _check_clone_sources(ctx: ProvisionContext, junctions: Dict[str, str]) -> bool:
    """Before the first instance write, for every profile: refuse (EC-16) a junction
    target that lies outside the umbrella or itself leads out of it, because
    everything KSP writes below the junction lands there; and for a read-only base
    refuse (EC-3) a stock payload of another KSP build than the base's."""
    for link, target in junctions.items():
        out = outsidelinks.leads_outside(target, _allowed_roots(ctx))
        if out:
            abort(ctx, "Clone", "EC-16", "junction %s -> %s refused: %s"
                  % (link, target, outsidelinks.describe(out)))
            return False
    if not ctx.base_read_only:
        return True
    base_id = _dev_buildid64_sha(ctx)
    stock_id_path = os.path.join(ctx.stock_install, "buildID64.txt")
    stock_id = sha256_file(stock_id_path) if os.path.isfile(stock_id_path) else None
    if base_id != stock_id:
        abort(ctx, "Clone", "EC-3",
              "stock payload at %s is another KSP build than the read-only base %s (buildID64 %s vs %s)"
              % (ctx.stock_install, ctx.dev_install, stock_id, base_id))
        return False
    log(ctx, "Info", "Clone", "stock payload junctioned from %s, none into the read-only base %s"
        % (ctx.stock_install, ctx.dev_install))
    return True


def _outside_entries(ctx: ProvisionContext) -> set:
    """The instance entries (``GameData/<name>`` or a top-level name) that hold a path
    leading outside the umbrella. Links are not followed into other installs' entries:
    CLONE replaces those of the instance alone."""
    entries = set()
    for link in outsidelinks.find(ctx.instance_dir, _allowed_roots(ctx), limit=None):
        rel = os.path.relpath(link.path, ctx.instance_dir).replace(os.sep, "/")
        if rel.startswith(".."):
            continue
        segs = rel.split("/")
        entries.add("/".join(segs[:2]) if segs[0] == "GameData" else segs[0])
    return entries


def _remove_outside_leftovers(ctx: ProvisionContext, leads_out: set, copy_mods: Sequence[str],
                              junctions: Dict[str, str]) -> None:
    """Remove a GameData entry that leads outside the umbrella and that CLONE does not
    place again (a mod the base install no longer has). Only the instance's name goes;
    VERIFY refuses the copy when one could not be removed."""
    placed = {"GameData/%s" % n for n in copy_mods} | set(junctions)
    for entry in sorted(e for e in leads_out if e.startswith("GameData/") and e not in placed):
        path = os.path.join(ctx.instance_dir, *entry.split("/"))
        if _is_link_entry(path):
            _unlink_reparse_point(path)
        elif os.path.isdir(path):
            _scoped_delete_instance_subtree(ctx, path)
        else:
            _unlink_existing_file(path)
        log(ctx, "Info", "Clone", "removed %s: it led outside the umbrella and is not part of "
            "this install any more (gone=%s)" % (entry, not os.path.lexists(path)))


def _clone_surface_skips(ctx: ProvisionContext, junctions: Dict[str, str]) -> bool:
    """SF9 gate for the bulk mutable-surface copy + junction creation. True only
    when a prior COMPLETE provision left this instance's buildID64.txt matching
    the recorded manifest hash, every recorded junction still resolves to its
    target, AND the instance's KSP_x64_Data/Managed stat (fileCount + bytes) still
    matches the recorded stat. buildID64 is the version fingerprint of the copied
    KSP install, but it is a SINGLE-FILE proxy: it cannot detect a
    partially-deleted instance or a swapped stock Managed DLL (reviewer S2), and
    VERIFY never re-hashes the stock Managed tree, so a false skip would go
    uncaught. The Managed-stat re-scan is the cheap fresh integrity check that
    closes that gap.

    FRESH-SOURCE rule (item 10, mirror of the BUILD-TT gate + the dev-sourced-mod copy):
    the mutable surface is COPIED FROM the dev install, so the skip must also gate on the
    DEV install's CURRENT buildID64 -- not just instance-vs-recorded. A dev-side KSP
    version bump changes the source buildID64 while the instance still matches the OLD
    recorded hash, so an instance-vs-recorded-only gate would SKIP and the new KSP version
    would never re-propagate into the instance (the exact dev-UPDATE blind spot the
    dev-sourced-mod copy calls out). Require dev-source == recorded == instance. RESIDUAL
    GAP (noted honestly in design-autotest-stack-setup.md): buildID64 fingerprints the
    version, not the copied exe / top-level files; a same-version dev change to those is
    still not caught here (VERIFY does not re-hash them either)."""
    recorded_b64 = (ctx.prior_manifest or {}).get("buildId64Sha256")
    b64_path = os.path.join(ctx.instance_dir, "buildID64.txt")
    current_b64 = sha256_file(b64_path) if os.path.isfile(b64_path) else None
    dev_b64 = _dev_buildid64_sha(ctx)
    # Gate on the FRESH source: skip only when the dev install's current buildID64 still
    # equals the recorded hash (else a KSP version bump must re-copy). decide_idempotent_skip
    # then confirms the instance matches that same fresh id.
    source_matches_recorded = recorded_b64 is not None and dev_b64 == recorded_b64
    decision = provlib.decide_idempotent_skip(
        ctx.prior_complete and source_matches_recorded, dev_b64, current_b64)
    if not decision.skip:
        if ctx.prior_complete and recorded_b64 is not None and not source_matches_recorded:
            log(ctx, "Info", "Clone",
                "SF9 no mutable-surface skip: dev buildID64 changed (fresh-source rule; a KSP version bump must re-copy)")
        return False

    def _resolve_link(link_key: str) -> Optional[str]:
        link_abs = os.path.join(ctx.instance_dir, link_key)
        try:
            os.lstat(link_abs)
        except OSError:
            return None
        if not os.path.exists(link_abs):
            return None
        return os.path.realpath(link_abs)
    dangling = provlib.verify_junctions({"junctionTargets": junctions}, _resolve_link)
    if dangling:
        log(ctx, "Info", "Clone",
            "SF9 no mutable-surface skip: %d junction(s) need (re)creation" % len(dangling))
        return False

    # S2 fresh integrity check: re-stat the copied Managed surface and refuse to
    # skip if it drifted from the recorded stat (a deleted / resized stock DLL).
    recorded_stat = (ctx.prior_manifest or {}).get("mutableSurfaceManagedStat")
    cur_count, cur_bytes = _managed_dir_stat(ctx)
    if not provlib.mutable_surface_stat_matches(recorded_stat, cur_count, cur_bytes):
        rec = recorded_stat or {}
        log(ctx, "Info", "Clone",
            "SF9 no mutable-surface skip: Managed stat drift recorded=%s/%s current=%d/%d"
            % (rec.get("fileCount"), rec.get("bytes"), cur_count, cur_bytes))
        return False
    return True


def _copy_and_verify_dev_mod(ctx: ProvisionContext, name: str, src: str, dst: str) -> Optional[str]:
    """Copy one dev-sourced mod into the instance and return its INSTANCE
    content-tree hash (BLOCKER 1).

    Hashes the SOURCE (canonical expectation) AND the just-written instance copy;
    a mismatch means a partial / failed copy, so it ABORTS (EC-3) and returns None
    rather than record a hash the instance does not actually carry. The recorded
    hash is the instance's (now == source's), so VERIFY re-hashes the same bytes
    it will read back.

    A pre-existing instance copy is scoped-deleted first (same rationale as
    _repair_dev_mods: a merge-copy cannot remove a file injected into the
    instance copy -- e.g. runtime caches from a prior game launch -- so the
    post-copy hash check would abort forever)."""
    # Only a DIRECTORY needs the pre-clear: a single-file mod is exactly
    # replaced by the copy (and rmtree cannot delete a file anyway).
    if os.path.isdir(dst) and not _scoped_delete_instance_subtree(ctx, dst):
        abort(ctx, "Clone", "EC-3",
              "dev-sourced mod %s: stale instance copy could not be cleared: %s" % (name, dst))
        return None
    _copy_dev_mod_payload(ctx, name, src, dst)
    src_hash = _content_tree_hash(src, ctx)
    dst_hash = _content_tree_hash(dst, ctx)
    if src_hash != dst_hash:
        abort(ctx, "Clone", "EC-3",
              "dev-sourced mod %s partial copy: source-hash=%s instance-hash=%s"
              % (name, src_hash, dst_hash))
        return None
    return dst_hash


def _copy_dev_mod_payload(ctx: ProvisionContext, name: str, src: str, dst: str) -> None:
    """Place one dev-sourced mod (a folder or a loose file) into the instance.
    Always a real copy: the game and its mods write below GameData."""
    if os.path.isdir(src):
        _copy_dir(ctx, src, dst)
    else:
        _copy_one(src, dst)


def _clear_screen_restore_marker(ctx) -> None:
    """Delete the harness's KSP screen restore marker after SETTINGS wrote a fresh
    settings.cfg. Provisioning owns that file, so a marker left by a harness run
    that died before teardown describes a file that no longer exists; keeping it
    would make the next run "restore" old values over the profile's. Clearing it
    here also makes re-provisioning the operator's way to drop a leaked marker."""
    for label, name in (("screen", provlib.KSP_SCREEN_RESTORE_MARKER),
                        ("gameplay", provlib.KSP_GAMEPLAY_RESTORE_MARKER)):
        marker = os.path.join(ctx.instance_dir, name)
        if not os.path.exists(marker):
            continue
        try:
            os.remove(marker)
        except OSError as exc:
            log(ctx, "Warn", "Settings", "could not delete the leftover %s restore marker %s (%s)"
                % (label, marker, exc))
            continue
        log(ctx, "Info", "Settings", "deleted the leftover %s restore marker %s" % (label, marker))


def phase_settings(ctx: ProvisionContext) -> Dict[str, str]:
    """Apply the profile settings deltas over the dev settings.cfg."""
    deltas = {k: str(v) for k, v in (ctx.profile.get("settings", {}) or {}).items()}
    dev_settings = os.path.join(ctx.dev_install, "settings.cfg")

    if not os.path.isfile(dev_settings):
        if ctx.dry_run:
            log(ctx, "Amber", "Settings",
                "dev settings.cfg not found at %s (dry-run: cannot preview delta application)"
                % dev_settings)
            log(ctx, "Info", "Settings", "would apply %d delta(s): %s"
                % (len(deltas), ", ".join(sorted(deltas))))
            return deltas
        abort(ctx, "Settings", "EC-SET", "dev settings.cfg missing at %s" % dev_settings)
        return deltas

    # settingsBaseSha256 is over the RAW dev-file bytes exactly as read (line
    # endings included), NOT a "\n"-rejoin of the split lines: it records what
    # the dev settings.cfg actually was on disk, so a re-hash by any tool
    # matches. splitlines() is only used to drive the line-oriented delta apply.
    with open(dev_settings, "rb") as fh:
        base_bytes = fh.read()
    base_sha = sha256_bytes(base_bytes)
    base_lines = base_bytes.decode("utf-8").splitlines()
    present = provlib.keys_present(base_lines, list(deltas))
    appended = [k for k in deltas if k not in present]
    log(ctx, "Info", "Settings", "settingsBaseSha256=%s" % base_sha)
    for k in deltas:
        kind = "replace" if k in present else "append"
        log(ctx, "Info" if k in present else "Warn", "Settings",
            "delta %s=%s (%s)" % (k, deltas[k], kind))
    if appended:
        log(ctx, "Warn", "Settings", "EC-15 appended keys absent from dev cfg: %s"
            % ", ".join(appended))

    new_lines = provlib.apply_settings(base_lines, deltas)
    final_text = "\n".join(new_lines) + "\n"
    # Dry-run preview hash over the text we WOULD write.
    final_sha = sha256_bytes(final_text.encode("utf-8"))

    if not ctx.dry_run:
        os.makedirs(ctx.instance_dir, exist_ok=True)
        out_path = os.path.join(ctx.instance_dir, "settings.cfg")
        _unlink_existing_file(out_path)  # never write through a link an older rule made
        # newline="\n": suppress the platform CRLF translation Python's text mode
        # applies by default on Windows, so the on-disk bytes match final_text.
        with open(out_path, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(final_text)
        _clear_screen_restore_marker(ctx)
        # Record settingsFinalSha256 over the bytes ACTUALLY on disk, not the
        # in-memory text: VERIFY (and the harness) re-hash the raw file, so the
        # recorded value must be that same raw-byte hash or every live run would
        # exit 3 DRIFT on a platform that rewrote the line endings.
        final_sha = sha256_file(out_path)
    log(ctx, "Info", "Settings", "settingsFinalSha256=%s" % final_sha)
    ctx.settings_base_sha = base_sha  # type: ignore[attr-defined]
    ctx.settings_final_sha = final_sha  # type: ignore[attr-defined]
    return deltas


def _resolve_aux_payload(ctx: ProvisionContext) -> "provlib.ParsekAuxPayload":
    """Resolve the Parsek DEPLOY aux payload (version + toolbar textures) for
    this instance: worktree GameData/Parsek first, repo img/ next, dev install
    GameData/Parsek last."""
    return provlib.resolve_parsek_aux_payload(
        os.path.join(WORKTREE_ROOT, "GameData", "Parsek"),
        os.path.join(WORKTREE_ROOT, "img"),
        os.path.join(ctx.dev_install, "GameData", "Parsek"),
        os.path.isfile)


def phase_deploy(ctx: ProvisionContext) -> Dict[str, object]:
    """Stage-then-install Parsek.dll with hash + UTF-16 grep (design DEPLOY)."""
    if ctx.without_parsek:
        return _take_parsek_out(ctx)
    # SF8: no hardcoded sibling-worktree default. The override wins, else this
    # worktree's own bin/Debug build; absent both, DEPLOY aborts demanding
    # --parsek-dll rather than deploying an unrelated worktree's DLL.
    worktree_dll = os.path.join(WORKTREE_ROOT, "Source", "Parsek", "bin", "Debug", "Parsek.dll")
    sel = provlib.select_parsek_dll_source(
        ctx.parsek_dll_override, worktree_dll, os.path.isfile(worktree_dll))
    source = sel.source
    log(ctx, "Info", "Deploy", "parsek dll source=%s (%s)" % (source, sel.reason))

    info: Dict[str, object] = {"kind": "staged-build", "stagedFrom": source}
    if ctx.dry_run:
        if not sel.ok:
            log(ctx, "Amber", "Deploy",
                "no worktree bin/Debug Parsek.dll at %s and no --parsek-dll: a live run would ABORT "
                "(EC-9) demanding --parsek-dll (build this worktree: cd Source/Parsek && dotnet build)"
                % worktree_dll)
            return info
        log(ctx, "Info", "Deploy",
            "would copy %s -> .stage (hash) -> %s/GameData/Parsek/Plugins/Parsek.dll, "
            "re-hash + assert equal, UTF-16 grep %s"
            % (source, ctx.instance_dir, "/".join(PARSEK_SIGNATURE_STRINGS)))
        payload = _resolve_aux_payload(ctx)
        for f in payload.files:
            log(ctx, "Info", "Deploy", "would install aux %s <- %s (%s), hash into manifest"
                % (f.dest_rel, f.source, f.origin))
        for dest in payload.missing_required:
            log(ctx, "Amber", "Deploy", "required aux payload %s: NO source (a live run would ABORT EC-9)" % dest)
        for dest in payload.missing_optional:
            log(ctx, "Info", "Deploy", "optional aux payload %s: no source, skipped" % dest)
        return info

    if not sel.ok:
        abort(ctx, "Deploy", "EC-9",
              "no Parsek.dll to deploy: build this worktree (cd Source/Parsek && dotnet build) "
              "or pass --parsek-dll")
        return info
    if not os.path.isfile(source):
        abort(ctx, "Deploy", "EC-9", "Parsek.dll source not found: %s (use --parsek-dll)" % source)
        return info
    plugins = os.path.join(ctx.parsek_gamedata, "Plugins")
    installed = os.path.join(plugins, "Parsek.dll")
    # SF9: skip staging + install-copy when a prior COMPLETE provision left an
    # instance DLL whose hash already equals the SOURCE we would deploy (the
    # worktree build has not changed). Comparing SOURCE vs installed -- not the
    # manifest -- means a rebuilt Parsek.dll still redeploys.
    src_sha = sha256_file(source)
    current_installed = sha256_file(installed) if os.path.isfile(installed) else None
    dll_skip = provlib.decide_idempotent_skip(ctx.prior_complete, src_sha, current_installed)
    if dll_skip.skip:
        installed_sha = current_installed
        log(ctx, "Info", "Deploy",
            "SF9 skip stage+install-copy (hash-match; installed-sha256=%s == source)" % installed_sha)
    else:
        os.makedirs(STAGE_DIR, exist_ok=True)
        stage = os.path.join(STAGE_DIR, "Parsek.dll")
        _copy_file(source, stage)
        stage_sha = sha256_file(stage)
        log(ctx, "Info", "Deploy", "stage-sha256=%s (skip-reason=%s)" % (stage_sha, dll_skip.reason))
        if src_sha != stage_sha:
            log(ctx, "Amber", "Deploy", "EC-11 source changed after stage copy (informational): src=%s stage=%s"
                % (src_sha, stage_sha))
        os.makedirs(plugins, exist_ok=True)
        _copy_file(stage, installed)
        installed_sha = sha256_file(installed)
        match = installed_sha == stage_sha
        log(ctx, "Info" if match else "Error", "Deploy",
            "installed-sha256=%s hashMatch %s" % (installed_sha, "OK" if match else "FAIL"))
        if not match:
            abort(ctx, "Deploy", "EC-9", "installed Parsek.dll hash != stage")
            return info

    with open(installed, "rb") as fh:
        dll_bytes = fh.read()
    sigs: Dict[str, int] = {}
    for s in PARSEK_SIGNATURE_STRINGS:
        n = provlib.count_utf16(dll_bytes, s)
        sigs[s] = n
        log(ctx, "Info" if n > 0 else "Error", "Deploy",
            "UTF-16 grep string=%s count=%d %s" % (s, n, "OK" if n > 0 else "FAIL(absent)"))
        if n == 0:
            abort(ctx, "Deploy", "EC-9", "Parsek signature %s absent from installed DLL" % s)
            return info
    info["dllSha256"] = installed_sha
    info["signatureStrings"] = sigs

    # DEPLOY is not just the DLL: install the version file + toolbar textures in
    # the same GameData/Parsek payload (their absence floods ToolbarControl.OnGUI
    # with per-frame NREs). Hash each into the manifest so VERIFY re-hashes and
    # --repair reconverges (field components.parsek.auxFiles.<dest>).
    payload = _resolve_aux_payload(ctx)
    for dest in payload.missing_required:
        abort(ctx, "Deploy", "EC-9",
              "required Parsek aux payload %s has no source (worktree GameData/Parsek, "
              "repo img/, or dev install GameData/Parsek)" % dest)
        return info
    aux_hashes: Dict[str, str] = {}
    aux_skipped = 0
    for f in payload.files:
        dst = os.path.join(ctx.parsek_gamedata, *f.dest_rel.split("/"))
        # SF9: skip the aux copy when the installed file already equals the source.
        src_aux_sha = sha256_file(f.source) if os.path.isfile(f.source) else None
        cur_aux_sha = sha256_file(dst) if os.path.isfile(dst) else None
        aux_skip = provlib.decide_idempotent_skip(ctx.prior_complete, src_aux_sha, cur_aux_sha)
        if aux_skip.skip:
            aux_hashes[f.dest_rel] = cur_aux_sha
            aux_skipped += 1
            continue
        # B2: _copy_one is long-path-safe (extended-length prefix on both src+dst
        # and the makedirs), matching the DLL / mutable-surface copies; a bare
        # shutil.copyfile overflows MAX_PATH for a deep aux path under a long
        # umbrella root.
        _copy_one(f.source, dst)
        sha = sha256_file(dst)
        aux_hashes[f.dest_rel] = sha
        log(ctx, "Info", "Deploy", "aux %s <- %s (%s) sha256=%s" % (f.dest_rel, f.source, f.origin, sha))
    if aux_skipped:
        log(ctx, "Info", "Deploy", "SF9 skipped %d aux copies (hash-match)" % aux_skipped)
    for dest in payload.missing_optional:
        log(ctx, "Warn", "Deploy", "optional Parsek aux payload %s absent from all sources; skipped" % dest)
    info["auxFiles"] = aux_hashes
    return info


WITHOUT_PARSEK_DIR = ".without-parsek"


def _take_parsek_out(ctx: ProvisionContext) -> Dict[str, object]:
    """--without-parsek: everything a game would load from GameData/Parsek goes to
    ``<instance>/.without-parsek``, which KSP does not read. The provisioner's own
    manifest, log and marker stay."""
    own = ("provision-manifest.json", "provision-log.txt", provlib.PROVISION_INCOMPLETE_MARKER)
    moved = 0
    for folder, _dirs, names in os.walk(ctx.parsek_gamedata):
        for name in names:
            source = os.path.join(folder, name)
            rel = os.path.relpath(source, ctx.parsek_gamedata)
            if rel in own:
                continue
            moved += 1
            if ctx.dry_run:
                continue
            target = os.path.join(ctx.instance_dir, WITHOUT_PARSEK_DIR, rel)
            os.makedirs(os.path.dirname(target), exist_ok=True)
            os.replace(source, target)
    log(ctx, "Info", "Deploy", "WITHOUT PARSEK: %s %d file(s) of GameData/Parsek to %s"
        % ("would move" if ctx.dry_run else "moved", moved, WITHOUT_PARSEK_DIR))
    return {"kind": "absent"}


def parsek_dlls(instance_dir: str) -> List[str]:
    """Every Parsek.dll a game started from this copy would load."""
    return [os.path.join(folder, name)
            for folder, _dirs, names in os.walk(os.path.join(instance_dir, "GameData"))
            for name in names if name.lower() == "parsek.dll"]


def phase_install(ctx: ProvisionContext) -> None:
    """Extract the stack payloads into the instance GameData and hash every
    installed DLL into the manifest (design INSTALL)."""
    stack = ctx.profile.get("stackComponents", []) or []
    if not stack:
        # An empty stack list is almost always a profile-TOML bug (a
        # stackComponents key misplaced under a [[table]] header binds to that
        # table and leaves the top-level list empty -- BLOCKER 1). Warn loudly
        # rather than silently installing nothing.
        log(ctx, "Warn", "Install",
            "profile '%s' has NO stackComponents -- no stack payloads would be installed. "
            "Check the profile TOML: a bare key placed after a [[table]] header silently "
            "binds to that table and empties the top-level list." % ctx.profile_name)
        return
    for name in stack:
        if name == "parsek":
            continue
        log(ctx, "Info", "Install", "stack component %s -> %s (hash into manifest)"
            % (name, provlib.stack_component_install_folder(name)))
    if ctx.dry_run:
        log(ctx, "Info", "Install",
            "would extract kRPC into GameData/kRPC, drop TestingTools.dll + KRPC.MechJeb.dll "
            "alongside, extract MechJeb2 into GameData/MechJeb2, hash every DLL, "
            "record a per-component installed-file inventory (SF10), and on a re-run "
            "hash-short-circuit any component already installed identically (SF9)")
        if "krpc" in stack:
            log(ctx, "Info", "Install",
                "would stamp GameData/kRPC/PluginData/settings.cfg "
                "(autoStartServers=True/autoAcceptConnections=True/confirmRemoveClient=False) "
                "and record krpcSettingsSha256")
        _install_pinned_mods(ctx)
        _install_repo_mods(ctx)
        return
    _install_stack(ctx, stack)
    if ctx.aborted:
        return
    _install_pinned_mods(ctx)
    _install_repo_mods(ctx)


def phase_mm_cache(ctx: ProvisionContext) -> None:
    for cache in provlib.MM_CACHE_FILES:
        target = os.path.join(ctx.instance_dir, "GameData", cache)
        log(ctx, "Info", "MM-Cache", "delete %s (regenerate on first boot, EC-2)" % cache)
        if not ctx.dry_run and os.path.exists(target):
            try:
                os.remove(target)
            except OSError as exc:
                log(ctx, "Warn", "MM-Cache", "could not delete %s: %s" % (target, exc))


def phase_manifest(ctx: ProvisionContext, resolved: Dict[str, str],
                   junctions: Dict[str, str], deltas: Dict[str, str],
                   parsek_info: Dict[str, object], dev_status: Dict[str, str]) -> Dict:
    krpc = ctx.pins.get("krpc", {})
    tt = ctx.pins.get("testingtools", {})
    mj = ctx.pins.get("mechjeb2", {})
    kmj = ctx.pins.get("krpc_mechjeb", {})
    manifest = {
        "schema": 1,
        "profile": ctx.profile_name,
        "generatedUtc": _utcnow_iso(),
        "provisionScriptCommit": _git_head(WORKTREE_ROOT),
        "kspVersion": ctx.pins.get("kspVersion", "1.12.5"),
        "instanceDir": ctx.instance_rel,
        # Parallel-run slot identity (harness/lib/slots.py): the slot name, the
        # copy number and the kRPC ports the settings were stamped with. Not
        # admission keys: every copy of a profile admits on the same projection.
        "slot": ctx.slot,
        "copy": ctx.copy,
        "krpcRpcPort": ctx.krpc_ports[0],
        "krpcStreamPort": ctx.krpc_ports[1],
        "components": {
            "krpc": {"kind": "release-zip", "tag": krpc.get("tag"),
                     "commit": resolved.get("krpc", krpc.get("commit")),
                     "sha256": krpc.get("releaseZipSha256")},
            # NOTE: autoLoaderAbsent is deliberately NOT recorded here. It is a
            # claim only the BUILD-TT reflection smoke over the ACTUAL built
            # assembly can back (S-4 -- AutoLoadGame absent + the six capability
            # RPCs present); a dry-run planner has no built bytes to assert it.
            "testingtools": {"kind": "built-shim", "krpcRef": tt.get("sourceRepoRef"),
                             "sourceFiles": list(tt.get("sourceFiles", [])),
                             "capabilities": list(tt.get("capabilities", [])),
                             "bootChannel": tt.get("bootChannel"),
                             "missing": list(tt.get("missingVsMaster", []))},
            "mechjeb2": {"kind": "release", "buildNumber": mj.get("buildNumber"),
                         "sha256": mj.get("sha256")},
            "krpc_mechjeb": {"kind": "git", "fork": kmj.get("fork"), "tag": kmj.get("tag"),
                             "commit": resolved.get("krpc_mechjeb", kmj.get("commit")),
                             "pairedKrpc": kmj.get("pairedKrpcTag")},
            "parsek": parsek_info,
        },
        "devSourcedMods": dev_status,
        # Pinned optional mods, keyed by the GameData folder each installs: the pin, the
        # zip sha256 re-verified from the artifact cache, and the instance tree-hash
        # VERIFY re-hashes. Not an admission key (the harness admits on the self-projected
        # manifest either way); VERIFY is the check.
        "pinnedMods": getattr(ctx, "pinned_mods", None) or {},
        # SF10: per-stack-component installed-file inventory (relpath + sha256).
        # Top-level (NOT under "components", an admission key) so the harness admit
        # path is unaffected; VERIFY does the inventory-vs-disk added/missing diff.
        "componentInventories": getattr(ctx, "component_inventories", {}),
        "junctionTargets": junctions,
        "settingsDeltasApplied": deltas,
        "settingsBaseSha256": getattr(ctx, "settings_base_sha", None),
        "settingsFinalSha256": getattr(ctx, "settings_final_sha", None),
        # F3: hash of the stamped kRPC PluginData/settings.cfg, re-hashed in VERIFY
        # (mirrors settingsFinalSha256) so a later manual kRPC settings edit drifts.
        "krpcSettingsSha256": getattr(ctx, "krpc_settings_sha", None),
        "buildId64Sha256": _buildid64_sha(ctx),
        # SF9/S2: instance KSP_x64_Data/Managed (fileCount, bytes). The CLONE
        # mutable-surface skip re-stats this and refuses to skip on a drift that
        # buildID64 alone would miss (a deleted / resized stock Managed DLL).
        "mutableSurfaceManagedStat": _managed_stat_dict(ctx),
    }
    # A baseGameDataCopy = "all" profile records the copy set it enumerated from
    # the base install (and what it left out, and why), so VERIFY re-enumerates the
    # base and a mod added to or removed from it since reads as drift. Absent on
    # every other profile, whose manifest is unchanged. Not an admission key.
    if ctx.profile.get("baseGameDataResolved") is not None:
        manifest["baseGameData"] = ctx.profile["baseGameDataResolved"]
    # Merge the live per-component installed-DLL hashes INSTALL/BUILD-TT computed
    # (installedDlls per kRPC/MechJeb2, dllSha256 per TestingTools/KRPC.MechJeb).
    # These are the "real hashes replace the planned-copy markers" (design
    # MANIFEST); the field names (dllSha256, installedDlls) match what
    # hlib.admit_instance / build_expected_admission diff.
    for comp, fields in getattr(ctx, "component_extra", {}).items():
        if comp in manifest["components"]:
            manifest["components"][comp].update({k: v for k, v in fields.items() if v is not None})
    if ctx.dry_run:
        log(ctx, "Info", "Manifest",
            "would atomically write provision-manifest.json (components=%d, junctions=%d, deltas=%d)"
            % (len(manifest["components"]), len(junctions), len(deltas)))
        return manifest
    os.makedirs(ctx.parsek_gamedata, exist_ok=True)
    path = os.path.join(ctx.parsek_gamedata, "provision-manifest.json")
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as fh:
        json.dump(manifest, fh, indent=2, sort_keys=True)
    os.replace(tmp, path)
    log(ctx, "Info", "Manifest", "wrote %s" % path)
    return manifest


def _verify_pinned_mods(ctx: ProvisionContext, manifest: Dict, drift) -> None:
    """Re-hash each installed pinned-mod folder (or bare DLL) against the tree-hash INSTALL
    recorded (same PluginData-pruned digest as the dev-sourced mods); ``drift(field,
    expected, actual)`` takes each mismatch."""
    for folder, rec in (manifest.get("pinnedMods", {}) or {}).items():
        recorded = (rec or {}).get("treeHash")
        if not recorded:
            continue
        modpath = os.path.join(ctx.instance_dir, "GameData", folder)
        if not os.path.exists(modpath):
            log(ctx, "Error", "Verify", "pinned mod %s MISSING from instance GameData" % folder)
            drift("pinnedMods.%s" % folder, recorded, None)
            continue
        cur = _content_tree_hash(modpath, ctx)
        match = cur == recorded
        log(ctx, "Info" if match else "Error", "Verify",
            "pinned mod %s content-hash %s manifest" % (folder, "==" if match else "!="))
        if not match:
            drift("pinnedMods.%s" % folder, recorded, cur)


def phase_verify(ctx: ProvisionContext, manifest: Dict) -> bool:
    """Re-read the instance from scratch and cross-check the just-written manifest.

    Checks (design VERIFY): junction realpath resolution (EC-8), every recorded
    component DLL hash vs on-disk (EC-9/EC-10 mid-run clobber), the Parsek UTF-16
    signature re-grep, settingsFinalSha256 (N-4), and buildId64Sha256 (N-5). Each
    mismatch is recorded as a structured drift field on ``ctx.verify_drift`` so
    --repair can converge only the drifted component. Returns True == no drift;
    on success the .provision-incomplete marker is cleared LAST.
    """
    if ctx.dry_run:
        log(ctx, "Info", "Verify",
            "would re-read instance: per-component DLL hashes vs manifest, Parsek "
            "UTF-16 grep, junction resolution, settingsFinalSha256 re-hash, "
            "krpcSettingsSha256 re-hash, buildId64Sha256 re-hash, per-component "
            "installed-file inventory diff (added-file detection, PluginData-tolerant, SF10)")
        return True

    drift: List[provlib.ManifestDiff] = []

    def _drift(field: str, expected, actual) -> None:
        drift.append(provlib.ManifestDiff(field, expected, actual, "changed"))

    # Junction resolution (EC-8). Probe the LINK (realpath), not just the
    # target's existence: a junction reports islink()==False, and a deleted or
    # repointed junction must fail even when the old target still exists.
    def _resolve_link(link_key: str) -> Optional[str]:
        link_abs = os.path.join(ctx.instance_dir, link_key)
        # CORRECTED (second live smoke): the earlier "exists() lies about
        # junctions" reading was wrong - exists() was CORRECTLY reporting a
        # junction whose target does not exist (the StreamingAssets entry
        # pointed at a dir KSP 1.12.5 does not ship). Proper probe: lstat for
        # LINK presence (deleted link -> None), then exists() for TARGET
        # reachability (dangling junction -> None), then realpath for the
        # repointed-target compare.
        try:
            os.lstat(link_abs)
        except OSError:
            return None
        if not os.path.exists(link_abs):
            return None
        return os.path.realpath(link_abs)
    dangling = provlib.verify_junctions(manifest, _resolve_link)
    if dangling:
        for link in dangling:
            log(ctx, "Error", "Verify", "junction DANGLING %s (EC-8)" % link)
            _drift("junctionTargets.%s" % link, manifest.get("junctionTargets", {}).get(link), None)
    else:
        log(ctx, "Info", "Verify", "junctions resolve OK (%d)" % len(manifest.get("junctionTargets", {})))

    # Parsek DLL hash + UTF-16 grep (EC-9/EC-10 mid-run clobber).
    parsek = manifest["components"].get("parsek", {})
    installed = os.path.join(ctx.parsek_gamedata, "Plugins", "Parsek.dll")
    if parsek.get("dllSha256") and os.path.isfile(installed):
        with open(installed, "rb") as fh:
            dll_bytes = fh.read()
        cur = sha256_bytes(dll_bytes)
        match = cur == parsek["dllSha256"]
        log(ctx, "Info" if match else "Error", "Verify",
            "parsek dll on-disk sha256 %s manifest" % ("==" if match else "!="))
        if not match:
            _drift("components.parsek.dllSha256", parsek["dllSha256"], cur)
        for s, exp in (parsek.get("signatureStrings", {}) or {}).items():
            n = provlib.count_utf16(dll_bytes, s)
            ok_sig = n == exp
            log(ctx, "Info" if ok_sig else "Error", "Verify",
                "parsek UTF-16 grep string=%s count=%d expected=%d %s"
                % (s, n, exp, "OK" if ok_sig else "DRIFT"))
            if not ok_sig:
                _drift("components.parsek.signatureStrings.%s" % s, exp, n)

    # Parsek aux payload (version + toolbar textures) re-hash. These live in the
    # GameData/Parsek payload independent of the DLL; a missing texture is what
    # floods ToolbarControl.OnGUI, so a dropped/edited aux file must drift.
    for dest_rel, exp in (parsek.get("auxFiles", {}) or {}).items():
        aux_path = os.path.join(ctx.parsek_gamedata, *dest_rel.split("/"))
        if not os.path.isfile(aux_path):
            log(ctx, "Error", "Verify", "parsek aux %s MISSING" % dest_rel)
            _drift("components.parsek.auxFiles.%s" % dest_rel, exp, None)
            continue
        cur = sha256_file(aux_path)
        ok_aux = cur == exp
        log(ctx, "Info" if ok_aux else "Error", "Verify",
            "parsek aux %s on-disk sha256 %s manifest" % (dest_rel, "==" if ok_aux else "!="))
        if not ok_aux:
            _drift("components.parsek.auxFiles.%s" % dest_rel, exp, cur)

    # Per-component installed DLL hashes (INSTALL / BUILD-TT).
    for comp in ("krpc", "testingtools", "krpc_mechjeb", "mechjeb2"):
        cdata = manifest["components"].get(comp, {})
        for dll_name, exp_sha in (cdata.get("installedDlls", {}) or {}).items():
            _verify_component_dll(ctx, comp, dll_name, exp_sha, _drift)
        if cdata.get("dllSha256"):
            _verify_component_named_dll(ctx, comp, cdata["dllSha256"], _drift)

    # settingsFinalSha256 re-hash (N-4).
    final = manifest.get("settingsFinalSha256")
    inst_settings = os.path.join(ctx.instance_dir, "settings.cfg")
    if final and os.path.isfile(inst_settings):
        cur = sha256_file(inst_settings)
        match = cur == final
        log(ctx, "Info" if match else "Error", "Verify",
            "settingsFinalSha256 re-hash %s" % ("OK" if match else "DRIFT"))
        if not match:
            _drift("settingsDeltasApplied", final, cur)

    # krpcSettingsSha256 re-hash (F3): the stamped kRPC PluginData/settings.cfg
    # must still carry the hands-free keys; a manual kRPC settings change drifts.
    # The expected bytes are the SLOT's stamp (ctx.krpc_ports): a file carrying
    # another slot's ports drifts even when the manifest agrees with it.
    krpc_settings = manifest.get("krpcSettingsSha256")
    krpc_settings_path = _krpc_settings_path(ctx)
    if krpc_settings:
        cur = sha256_file(krpc_settings_path) if os.path.isfile(krpc_settings_path) else None
        slot_sha = _slot_krpc_stamp_sha(ctx)
        reason = provlib.krpc_settings_verify_reason(cur, krpc_settings, slot_sha)
        match = reason in provlib.KRPC_SETTINGS_VERIFY_PASS
        log(ctx, "Info" if match else "Error", "Verify",
            "krpcSettingsSha256 re-hash %s reason=%s slot=%s ports=%d/%d"
            % ("OK" if match else "DRIFT", reason, ctx.slot, ctx.krpc_ports[0], ctx.krpc_ports[1]))
        if not match:
            _drift("krpcSettingsSha256", slot_sha if reason == "not-slot-stamp" else krpc_settings, cur)

    # buildId64Sha256 re-hash (N-5): pins the ACTUAL instance KSP version.
    b64 = manifest.get("buildId64Sha256")
    b64_path = os.path.join(ctx.instance_dir, "buildID64.txt")
    if b64 and os.path.isfile(b64_path):
        cur = sha256_file(b64_path)
        match = cur == b64
        log(ctx, "Info" if match else "Error", "Verify",
            "buildId64Sha256 re-hash %s" % ("OK" if match else "DRIFT"))
        if not match:
            _drift("buildId64Sha256", b64, cur)

    # Dev-sourced mod content-tree hashes (BLOCKER 1). Re-hash each recorded
    # instance GameData/<mod> and compare to the manifest: this is the ONLY
    # instance-side check on a dev-sourced copy, catching a swapped DLL or an
    # injected extra file that a plain re-copy would miss. Non-hash statuses
    # ("absent-source", the dry-run "planned-copy") are skipped.
    for name, recorded in (manifest.get("devSourcedMods", {}) or {}).items():
        if not recorded or recorded in ("absent-source", "planned-copy"):
            continue
        modpath = os.path.join(ctx.instance_dir, "GameData", name)
        if not os.path.exists(modpath):
            log(ctx, "Error", "Verify", "dev-sourced mod %s MISSING from instance GameData" % name)
            _drift("devSourcedMods.%s" % name, recorded, None)
            continue
        cur = _content_tree_hash(modpath, ctx)
        match = cur == recorded
        log(ctx, "Info" if match else "Error", "Verify",
            "dev-sourced mod %s content-hash %s manifest" % (name, "==" if match else "!="))
        if not match:
            _drift("devSourcedMods.%s" % name, recorded, cur)

    # baseGameDataCopy = "all": re-enumerate the base install's GameData with the
    # recorded exclusions and compare the copy set with the recorded one (the
    # per-folder hashes above cover what was copied; this covers what the base
    # holds now). A difference needs a full re-provision, not a targeted repair.
    base_rec = manifest.get("baseGameData")
    if base_rec:
        current = _enumerate_base_gamedata(ctx, base_rec.get("profileExclude") or [])
        if current is None:
            log(ctx, "Error", "Verify", "base GameData unreadable at %s"
                % os.path.join(ctx.dev_install, "GameData"))
            _drift("baseGameData.folders", base_rec.get("folders"), None)
        else:
            added, removed = provlib.base_gamedata_enumeration_drift(
                base_rec.get("folders") or [], current[0])
            ok_base = not added and not removed
            log(ctx, "Info" if ok_base else "Error", "Verify",
                "base GameData enumeration %s (folders=%d added=%s removed=%s)"
                % ("OK" if ok_base else "DRIFT", len(current[0]),
                   ",".join(added) or "-", ",".join(removed) or "-"))
            if not ok_base:
                _drift("baseGameData.folders", base_rec.get("folders"), current[0])

    out = outsidelinks.find(ctx.instance_dir, _allowed_roots(ctx))
    for link in out:
        log(ctx, "Error", "Verify", "%s %s leads outside the umbrella to %s (a write there "
            "would change another install)" % (link.kind, link.path, link.target))
        _drift("outsideLink.%s" % os.path.relpath(link.path, ctx.instance_dir).replace(os.sep, "/"),
               None, link.target)
    if not out:
        log(ctx, "Info", "Verify", "no junction or hard link leads outside the umbrella")

    _verify_pinned_mods(ctx, manifest, _drift)

    # SF10: per-stack-component installed-file inventory diff. Re-scan each install
    # folder and diff it against the recorded inventory: a recorded file missing or
    # changed drifts, and a file the inventory never recorded is an ADDED drift
    # (the gap this closes -- a DLL dropped into GameData/kRPC beside the hashed
    # ones). PluginData paths are tolerated (runtime-writable). An OLD manifest
    # with no inventories is amber-tolerated (verifies as before -- re-provision to
    # arm the added-file check).
    _verify_inventories(ctx, manifest, drift)

    if ctx.without_parsek:
        for path in parsek_dlls(ctx.instance_dir):
            log(ctx, "Error", "Verify", "WITHOUT PARSEK, but %s is there" % path)
            _drift("components.parsek.absent", None, path)

    ctx.verify_drift = drift  # type: ignore[attr-defined]
    ok = not drift
    if ok and not ctx.without_parsek:
        # Marker cleared LAST: a present manifest + no marker == a completed,
        # verified provision the harness may admit (design EC-6).
        _clear_incomplete_marker(ctx)
    log(ctx, "Info" if ok else "Error", "Verify",
        "instance=%s slot=%s result=%s drift=%d" % (ctx.profile_name, ctx.slot, "OK" if ok else "DRIFT", len(drift)))
    return ok


def _dll_install_path(ctx: ProvisionContext, comp: str, dll_name: str) -> str:
    """Resolve where a stack component's DLL lives in the instance GameData.
    kRPC / TestingTools / KRPC.MechJeb share GameData/kRPC; MechJeb2 its own.
    Layouts differ per component (kRPC ships DLLs flat; MechJeb2 under
    Plugins/ - the first live smoke false-drifted all four MechJeb2 DLLs
    when this resolver assumed flat), so probe flat, then Plugins/, then a
    bounded recursive search of the component subtree."""
    sub = "MechJeb2" if comp == "mechjeb2" else "kRPC"
    root = os.path.join(ctx.instance_dir, "GameData", sub)
    flat = os.path.join(root, dll_name)
    if os.path.isfile(flat):
        return flat
    plugins = os.path.join(root, "Plugins", dll_name)
    if os.path.isfile(plugins):
        return plugins
    for walk_root, _dirs, files in os.walk(root):
        if dll_name in files:
            return os.path.join(walk_root, dll_name)
    return flat  # missing: caller reports None-hash drift against this path


def _verify_component_dll(ctx, comp, dll_name, exp_sha, drift_fn) -> None:
    path = _dll_install_path(ctx, comp, dll_name)
    cur = sha256_file(path) if os.path.isfile(path) else None
    match = cur == exp_sha
    log(ctx, "Info" if match else "Error", "Verify",
        "%s %s on-disk sha256 %s manifest" % (comp, dll_name, "==" if match else "!="))
    if not match:
        drift_fn("components.%s.installedDlls.%s" % (comp, dll_name), exp_sha, cur)


def _scan_folder_hashes(ctx: ProvisionContext, folder_rel: str, folder_abs: str) -> Dict[str, str]:
    """SF10: instance-relative path -> sha256 for every file under an install
    folder, skipping reparse-point (junction) subdirs. Keys match the recorded
    inventory's instance-relative form (``GameData/kRPC/...``)."""
    out: Dict[str, str] = {}
    if not os.path.isdir(folder_abs):
        return out
    for r, dirs, names in os.walk(folder_abs):
        _prune_reparse_dirs(ctx, r, dirs)
        for n in names:
            p = os.path.join(r, n)
            rel_in = os.path.relpath(p, folder_abs).replace("\\", "/")
            out["%s/%s" % (folder_rel, rel_in)] = sha256_file(p)
    return out


def _verify_inventories(ctx: ProvisionContext, manifest: Dict,
                        drift: List["provlib.ManifestDiff"]) -> None:
    """SF10 VERIFY step: diff each install folder's on-disk file set against the
    recorded per-component inventory (grouped by shared folder). Missing/changed
    authored files and added non-PluginData files drift, attributed to the
    folder's primary component so ``--repair`` re-installs it, each carrying its
    real diff kind (missing / changed / added). An old manifest without
    inventories is amber-tolerated (batch-summary logging)."""
    inventories = manifest.get("componentInventories")
    if inventories is None:
        log(ctx, "Amber", "Verify",
            "component inventory absent from manifest - re-provision to arm the added-file check (SF10)")
        return
    folders = provlib.group_inventory_by_folder(inventories)
    for folder_rel, (owners, recorded_map) in folders.items():
        folder_abs = os.path.join(ctx.instance_dir, *folder_rel.split("/"))
        current_map = _scan_folder_hashes(ctx, folder_rel, folder_abs)
        diffs = provlib.diff_inventory(recorded_map, current_map)
        owner = owners[0] if owners else "unknown"
        if not diffs:
            log(ctx, "Info", "Verify",
                "inventory %s OK (%d recorded files, owners=%s)"
                % (folder_rel, len(recorded_map), ",".join(owners) or "-"))
            continue
        n_missing = sum(1 for d in diffs if d.kind == "missing")
        n_changed = sum(1 for d in diffs if d.kind == "changed")
        n_added = sum(1 for d in diffs if d.kind == "added")
        log(ctx, "Error", "Verify",
            "inventory %s DRIFT missing=%d changed=%d added=%d (owner=%s)"
            % (folder_rel, n_missing, n_changed, n_added, owner))
        # B3: cap the per-file Error lines so a wholesale folder drift (every file
        # missing / changed) cannot flood the log; the summary line above already
        # carries the totals, and every diff still lands in the drift list below so
        # --repair convergence is unaffected.
        drift_log_cap = 10
        for i, d in enumerate(diffs):
            recorded_hash = recorded_map.get(d.rel)
            actual_hash = current_map.get(d.rel)
            if i < drift_log_cap:
                log(ctx, "Error", "Verify", "inventory %s %s %s" % (folder_rel, d.kind, d.rel))
            elif i == drift_log_cap:
                log(ctx, "Error", "Verify",
                    "inventory %s ... and %d more drift line(s) suppressed (see summary above)"
                    % (folder_rel, len(diffs) - drift_log_cap))
            drift.append(provlib.ManifestDiff(
                "components.%s.inventory.%s" % (owner, d.rel),
                recorded_hash if d.kind != "added" else None,
                actual_hash if d.kind != "missing" else None,
                d.kind))


def _verify_component_named_dll(ctx, comp, exp_sha, drift_fn) -> None:
    dll_name = {"testingtools": "TestingTools.dll", "krpc_mechjeb": "KRPC.MechJeb.dll"}.get(comp)
    if not dll_name:
        return
    path = _dll_install_path(ctx, comp, dll_name)
    cur = sha256_file(path) if os.path.isfile(path) else None
    match = cur == exp_sha
    log(ctx, "Info" if match else "Error", "Verify",
        "%s %s on-disk sha256 %s manifest" % (comp, dll_name, "==" if match else "!="))
    if not match:
        drift_fn("components.%s.dllSha256" % comp, exp_sha, cur)


# ---------------------------------------------------------------------------
# Live-only OS helpers (never exercised under --dry-run)
# ---------------------------------------------------------------------------


def _now() -> float:
    import time
    return time.time()


def _utcnow_iso() -> str:
    return datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def _pid_alive(pid: int) -> bool:
    try:
        out = subprocess.run(["tasklist", "/FI", "PID eq %d" % pid],
                             capture_output=True, text=True)
        return str(pid) in (out.stdout or "")
    except OSError:
        return False


def _ksp_running_against(instance_dir: str) -> bool:
    try:
        out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq KSP_x64.exe"],
                             capture_output=True, text=True)
        return "KSP_x64.exe" in (out.stdout or "")
    except OSError:
        return False


KSP_IMAGE_NAME = "KSP_x64.exe"


def _process_image_path(pid: int) -> Optional[str]:
    """Full exe path of ``pid`` (Windows: QueryFullProcessImageNameW with
    PROCESS_QUERY_LIMITED_INFORMATION), None when unreadable. Imported lazily so
    the module loads on every platform."""
    if os.name != "nt":
        return None
    try:
        import ctypes
        from ctypes import wintypes
        k32 = ctypes.WinDLL("kernel32", use_last_error=True)
        k32.OpenProcess.restype = wintypes.HANDLE
        k32.OpenProcess.argtypes = (wintypes.DWORD, wintypes.BOOL, wintypes.DWORD)
        k32.QueryFullProcessImageNameW.restype = wintypes.BOOL
        k32.QueryFullProcessImageNameW.argtypes = (
            wintypes.HANDLE, wintypes.DWORD, wintypes.LPWSTR, ctypes.POINTER(wintypes.DWORD))
        k32.CloseHandle.argtypes = (wintypes.HANDLE,)
        handle = k32.OpenProcess(0x1000, False, int(pid))
        if not handle:
            return None
        try:
            size = wintypes.DWORD(32768)
            buf = ctypes.create_unicode_buffer(size.value)
            if not k32.QueryFullProcessImageNameW(handle, 0, buf, ctypes.byref(size)):
                return None
            return buf.value or None
        finally:
            k32.CloseHandle(handle)
    except (OSError, AttributeError, ValueError):
        return None


def _list_ksp_processes() -> List[tuple]:
    """``[(pid, exe_path_or_None), ...]`` for every running KSP_x64.exe. Empty
    off Windows (no KSP runs there) and when tasklist is unavailable."""
    if os.name != "nt":
        return []
    try:
        out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq %s" % KSP_IMAGE_NAME,
                              "/FO", "CSV", "/NH"], capture_output=True, text=True)
    except OSError:
        return []
    return [(pid, _process_image_path(pid))
            for pid in provlib.parse_tasklist_csv_pids(out.stdout, KSP_IMAGE_NAME)]


def _ksp_running_in_dir(instance_dir: str, lister=None) -> List[tuple]:
    """The KSP processes that run from ``instance_dir`` (path-scoped, equality of
    the exe's directory; an unreadable exe path counts, slots.exe_belongs_to_instance)."""
    procs = (lister or _list_ksp_processes)()
    return [(pid, exe) for pid, exe in procs if slots.exe_belongs_to_instance(exe, instance_dir)]


def _download(ctx: ProvisionContext, url: str) -> Optional[bytes]:
    import urllib.request
    try:
        with urllib.request.urlopen(url) as resp:  # noqa: S310 (pinned URLs)
            return resp.read()
    except Exception as exc:  # noqa: BLE001
        abort(ctx, "Download", "EC-6", "download failed %s: %s" % (url, exc))
        return None


def _assert_krpc_zip_layout(ctx: ProvisionContext, data: bytes) -> bool:
    """GT-5: assert the kRPC release zip carries the compile DLLs and does NOT
    ship TestingTools.dll. SF4: a failure ABORTS (EC-3) so DOWNLOAD never
    proceeds to cache + install a zip with the wrong layout. Returns True on a
    clean layout, False after aborting."""
    import io
    import zipfile
    krpc = ctx.pins.get("krpc", {})
    with zipfile.ZipFile(io.BytesIO(data)) as zf:
        names = [n.lower() for n in zf.namelist()]
    missing: List[str] = []
    for must in krpc.get("releaseCompileDlls", []):
        present = any(must.lower() in n for n in names)
        log(ctx, "Info" if present else "Error", "Download",
            "GT-5 zip contains %s %s" % (must, "OK" if present else "MISSING"))
        if not present:
            missing.append(must)
    forbidden_present: List[str] = []
    for forbidden in krpc.get("mustNotContain", []):
        present = any(forbidden.lower() in n for n in names)
        log(ctx, "Error" if present else "Info", "Download",
            "GT-5 zip must-not-contain %s %s" % (forbidden, "FAIL" if present else "OK"))
        if present:
            forbidden_present.append(forbidden)
    if missing or forbidden_present:
        abort(ctx, "Download", "EC-3",
              "kRPC zip layout wrong (GT-5): missing=%s forbidden-present=%s"
              % (",".join(missing) or "-", ",".join(forbidden_present) or "-"))
        return False
    return True


def _copy_file(src: str, dst: str) -> None:
    import shutil
    shutil.copyfile(src, dst)


# --- CLONE live helpers (design CLONE / EC-6 / EC-7). Never run under dry-run. ---


def _long(path: str) -> str:
    """Windows extended-length form of an absolute path (EC-7); a no-op elsewhere
    or when the path is already prefixed. Deep KSP asset trees under a long
    umbrella root overflow MAX_PATH without it."""
    if os.name == "nt":
        return provlib.to_extended_length_path(os.path.abspath(path))
    return path


def _find_ksp_data_dir(dev_install: str) -> str:
    for cand in ("KSP_x64_Data", "KSP_Data"):
        if os.path.isdir(os.path.join(dev_install, cand)):
            return cand
    return "KSP_x64_Data"


# Set for a ``baseInstallReadOnly`` profile's run (run()): a file with more than
# one name may be a hard link into that base, so its attributes are never
# changed from here (the read-only attribute belongs to the file, not the name).
_NEVER_CLEAR_ATTR_ON_SHARED_FILES = {"on": False}


def _unlink_existing_file(dst: str) -> None:
    """Remove an existing FILE at ``dst`` before it is rewritten. A copy that
    opened ``dst`` for writing would write THROUGH a hard link into every name
    sharing that file (the dev install's shared asset files included, design
    CLONE "Shared asset files"), and shutil.copyfile refuses outright when the
    two names are one file; unlinking first drops only this name."""
    import stat as _stat
    ldst = _long(dst)
    if os.path.lexists(ldst) and not os.path.isdir(ldst):
        try:
            os.unlink(ldst)
        except PermissionError:
            if _NEVER_CLEAR_ATTR_ON_SHARED_FILES["on"] and os.lstat(ldst).st_nlink > 1:
                # Possibly a link into a read-only base install: never clear an
                # attribute of the base's file; let the refusal surface.
                raise
            # A read-only attribute is shared by every name of a hard-linked
            # file; clear it and retry (a file held open still refuses).
            os.chmod(ldst, _stat.S_IWRITE | _stat.S_IREAD)
            os.unlink(ldst)


def _copy_one(src: str, dst: str) -> None:
    import shutil
    os.makedirs(_long(os.path.dirname(dst)), exist_ok=True)
    _unlink_existing_file(dst)
    shutil.copyfile(_long(src), _long(dst))


def _link_or_copy(src: str, dst: str) -> bool:
    """Hard-link ``dst`` to ``src`` (design CLONE "Shared asset files"), or copy
    when no link can be made (another volume, a filesystem without hard links,
    the per-file link limit). Returns True when linked."""
    os.makedirs(_long(os.path.dirname(dst)), exist_ok=True)
    _unlink_existing_file(dst)
    try:
        os.link(_long(src), _long(dst))
        return True
    except OSError:
        _copy_one(src, dst)
        return False


def _is_reparse_point(path: str) -> bool:
    """SF6(b): True if ``path`` is a reparse point -- a junction or symlink dir
    that a copy / size / hash walk must NOT descend into (it points at a stock
    tree junctioned separately, or could form a loop). Uses the Windows
    ``st_reparse_tag`` when available, else a symlink / realpath-differs
    fallback."""
    import stat as _stat
    try:
        st = os.lstat(path)
    except OSError:
        return False
    if getattr(st, "st_reparse_tag", 0):
        return True
    if _stat.S_ISLNK(st.st_mode):
        return True
    try:
        return os.path.isdir(path) and os.path.realpath(path) != os.path.abspath(path)
    except OSError:
        return False


def _prune_reparse_dirs(ctx: Optional[ProvisionContext], root: str, dirs: List[str]) -> None:
    """Remove reparse-point (junction / symlink) subdirs from an os.walk ``dirs``
    list IN PLACE (SF6b), logging each skip when a ctx is available."""
    keep: List[str] = []
    for d in dirs:
        full = os.path.join(root, d)
        if _is_reparse_point(full):
            if ctx is not None:
                log(ctx, "Verbose", "Clone", "skip reparse-point dir %s" % full)
        else:
            keep.append(d)
    dirs[:] = keep


def _copy_dir(ctx: ProvisionContext, src: str, dst: str, skip_top=None, link_top_file=None):
    """Recursive tree copy honoring extended-length paths, optionally skipping
    top-level child names (used to junction StreamingAssets instead of copying
    it), optionally hard-linking the top-level FILES a predicate names instead
    of copying them (the KSP data dir's shared asset files, design CLONE),
    and always skipping reparse-point subdirs (SF6b). Returns (files, bytes) of what
    was copied; linked files are counted in their own log line."""
    files = 0
    total = 0
    linked = 0
    linked_bytes = 0
    for root, dirs, names in os.walk(src):
        rel = os.path.relpath(root, src)
        if rel == "." and skip_top is not None:
            dirs[:] = [d for d in dirs if not skip_top(d)]
        _prune_reparse_dirs(ctx, root, dirs)
        target_root = dst if rel == "." else os.path.join(dst, rel)
        os.makedirs(_long(target_root), exist_ok=True)
        for n in names:
            s_path = os.path.join(root, n)
            size = _safe_size(s_path)
            if rel == "." and link_top_file is not None and link_top_file(n):
                if _link_or_copy(s_path, os.path.join(target_root, n)):
                    linked += 1
                    linked_bytes += size
                    continue
            else:
                _copy_one(s_path, os.path.join(target_root, n))
            files += 1
            total += size
    if link_top_file is not None:
        log(ctx, "Info", "Clone", "shared asset files hard-linked=%d bytes=%d under %s"
            % (linked, linked_bytes, dst))
    return files, total


def _dir_bytes(root: str, skip_top=None, ctx: Optional[ProvisionContext] = None) -> int:
    total = 0
    for r, dirs, names in os.walk(root):
        if skip_top is not None and os.path.relpath(r, root) == ".":
            dirs[:] = [d for d in dirs if not skip_top(d)]
        _prune_reparse_dirs(ctx, r, dirs)
        for n in names:
            try:
                total += os.path.getsize(os.path.join(r, n))
            except OSError:
                pass
    return total


def _measure_copy_bytes(ctx: ProvisionContext, copy_mods: List[str]) -> int:
    """Sum the bytes CLONE will actually copy (mirrors the copy plan): the
    top-level copy set minus the junctioned StreamingAssets, plus each
    dev-sourced mod folder. Junctioned stock trees cost ~0."""
    dev = ctx.dev_install
    ksp_data = _find_ksp_data_dir(dev)
    total = 0
    for name in os.listdir(dev):
        disp = provlib.clone_toplevel_disposition(name, ksp_data, ctx.clone_skip_toplevel)
        src = os.path.join(dev, name)
        if disp == "copy-tree-except-junction":
            total += _dir_bytes(src, skip_top=provlib.ksp_data_entry_is_junction, ctx=ctx)
            # Shared asset files are hard-linked, not copied (design CLONE),
            # except from a read-only base that does not link assets.
            if ctx.links_shared_assets:
                total -= _shared_asset_bytes(src)
        elif disp == "copy":
            total += _dir_bytes(src, ctx=ctx) if os.path.isdir(src) else _safe_size(src)
    for name in copy_mods:
        src = os.path.join(dev, "GameData", name)
        if os.path.isdir(src):
            total += _dir_bytes(src, ctx=ctx)
        elif os.path.isfile(src):
            total += _safe_size(src)
    return total


def _shared_asset_bytes(ksp_data_dir: str) -> int:
    total = 0
    try:
        names = os.listdir(ksp_data_dir)
    except OSError:
        return 0
    for n in names:
        p = os.path.join(ksp_data_dir, n)
        if provlib.ksp_data_file_is_shared_asset(n) and os.path.isfile(p):
            total += _safe_size(p)
    return total


def _relink_shared_assets(ctx: ProvisionContext) -> Dict[str, int]:
    """Turn an instance's copied shared asset files into hard links to the dev
    install's (design CLONE "Shared asset files"). Runs when SF9 skips the bulk
    copy, so a copy cloned before the links existed converts on its next
    provision. A file becomes a link only when it is byte-identical to the dev
    file (sha256); the link is made under a temporary name and then replaces
    the copy, so a failure leaves the copy as it was."""
    ksp_data = _find_ksp_data_dir(ctx.dev_install)
    dev_dir = os.path.join(ctx.dev_install, ksp_data)
    inst_dir = os.path.join(ctx.instance_dir, ksp_data)
    counts = {"already-linked": 0, "differs": 0, "link": 0, "missing": 0, "failed": 0,
              "bytes-freed": 0}
    try:
        names = sorted(os.listdir(dev_dir))
    except OSError as exc:
        log(ctx, "Warn", "Clone", "shared asset relink skipped: cannot list %s: %s" % (dev_dir, exc))
        return counts
    for n in names:
        if not provlib.ksp_data_file_is_shared_asset(n):
            continue
        src = os.path.join(dev_dir, n)
        dst = os.path.join(inst_dir, n)
        if not os.path.isfile(src):
            continue
        if not os.path.isfile(_long(dst)):
            counts["missing"] += 1
            continue
        tmp = dst + ".parsek-link-tmp"
        try:
            same = os.path.samefile(_long(src), _long(dst))
            size_equal = same or _safe_size(src) == _safe_size(_long(dst))
            hash_equal = None
            if not same and size_equal:
                hash_equal = sha256_file(_long(src)) == sha256_file(_long(dst))
            decision = provlib.decide_shared_asset_relink(same, size_equal, hash_equal)
            if decision == "link":
                _unlink_existing_file(tmp)
                os.link(_long(src), _long(tmp))
                os.replace(_long(tmp), _long(dst))
                counts["bytes-freed"] += _safe_size(src)
            counts[decision] += 1
        except OSError as exc:
            counts["failed"] += 1
            log(ctx, "Warn", "Clone", "shared asset relink failed for %s: %s" % (n, exc))
            try:
                _unlink_existing_file(tmp)
            except OSError:
                pass
    log(ctx, "Info", "Clone",
        "shared asset relink: linked=%d already=%d differs=%d missing=%d failed=%d bytes-freed=%d"
        % (counts["link"], counts["already-linked"], counts["differs"], counts["missing"],
           counts["failed"], counts["bytes-freed"]))
    return counts


def _enumerate_base_gamedata(ctx: ProvisionContext, profile_excludes: Sequence[str]):
    """List the base install's GameData (read only) and split it with
    provlib.enumerate_base_gamedata. None when the directory cannot be listed."""
    gd = os.path.join(ctx.dev_install, "GameData")
    try:
        entries = sorted(os.listdir(gd))
    except OSError:
        return None
    return provlib.enumerate_base_gamedata(entries, profile_excludes)


def _expand_base_gamedata(ctx: ProvisionContext) -> None:
    """For a ``baseGameDataCopy = "all"`` profile, replace ctx.profile with the
    expansion whose ``devSourcedMods`` is every base GameData entry minus the
    exclusions (provlib.expand_base_gamedata_profile), so CLONE, VERIFY and
    --repair treat each folder as a dev-sourced mod. A no-op for every other
    profile. An unreadable base leaves the profile as it is: PREFLIGHT then
    aborts EC-PRE on the missing install."""
    if ctx.profile.get("baseGameDataCopy") != provlib.BASE_GAMEDATA_COPY_ALL:
        return
    gd = os.path.join(ctx.dev_install, "GameData")
    try:
        entries = sorted(os.listdir(gd))
    except OSError as exc:
        log(ctx, "Warn", "Preflight", "base GameData not listable at %s: %s" % (gd, exc))
        return
    ctx.profile = provlib.expand_base_gamedata_profile(ctx.profile, entries, ctx.dev_install)
    resolved = ctx.profile["baseGameDataResolved"]
    log(ctx, "Info", "Preflight",
        "base GameData enumerated at %s: copy=%d excluded=%d"
        % (gd, len(resolved["folders"]), len(resolved["excluded"])))
    for name, reason in resolved["excluded"].items():
        log(ctx, "Info", "Preflight", "base GameData exclude %s (%s)" % (name, reason))


def _log_dry_run_copy_estimate(ctx: ProvisionContext, copy_mods: Sequence[str]) -> None:
    """Dry-run only, for a base-install profile: the bytes CLONE would copy (read
    only walks of the base), the GameData share per entry and the free space."""
    import shutil
    total = _measure_copy_bytes(ctx, list(copy_mods))
    gd_copy = 0
    for name in copy_mods:
        src = os.path.join(ctx.dev_install, "GameData", name)
        size = _dir_bytes(src, ctx=None) if os.path.isdir(src) else _safe_size(src)
        gd_copy += size
        log(ctx, "Info", "Clone", "dry-run size GameData/%s copy=%d" % (name, size))
    parent = os.path.dirname(os.path.abspath(ctx.instance_dir)) or ctx.instance_dir
    probe = parent if os.path.isdir(parent) else ctx.umbrella_root
    try:
        free = shutil.disk_usage(probe).free
    except OSError:
        free = -1
    log(ctx, "Info", "Clone",
        "dry-run estimate copy=%d (GameData=%d, surface=%d) free=%d margin=%d"
        % (total, gd_copy, total - gd_copy, free, provlib.free_space_margin_bytes(ctx.copy)))


def _safe_size(path: str) -> int:
    try:
        return os.path.getsize(path)
    except OSError:
        return 0


def _precheck_free_space(ctx: ProvisionContext) -> bool:
    """EC-6: refuse before CLONE if the intended copy would not fit."""
    import shutil
    copy_mods = list(ctx.profile.get("devSourcedMods", []) or [])
    for opt in ctx.profile.get("optionalMods", []) or []:
        if opt.get("pin") or opt.get("repoFolder"):
            continue
        if os.path.isdir(os.path.join(ctx.dev_install, "GameData", opt.get("name", ""))):
            copy_mods.append(opt.get("name", ""))
    est = _measure_copy_bytes(ctx, copy_mods)
    # INSTALL unpacks the pinned mods onto the same volume; DOWNLOAD has already put
    # their zips in the artifact cache, so their size is known here.
    pinned = sum(_pinned_mod_unpacked_bytes(ctx, key) or 0
                 for _name, key in provlib.profile_pinned_mods(ctx.profile))
    est += pinned
    parent = os.path.dirname(os.path.abspath(ctx.instance_dir)) or ctx.instance_dir
    os.makedirs(parent, exist_ok=True)
    free = shutil.disk_usage(parent).free
    margin = provlib.free_space_margin_bytes(ctx.copy)
    if provlib.is_over_budget(est, free, margin):
        abort(ctx, "Clone", "EC-6",
              "insufficient free space for slot %s: estimate=%d (pinned mods %d) margin=%d free=%d"
              % (ctx.slot, est, pinned, margin, free))
        return False
    log(ctx, "Info", "Clone",
        "free-space pre-check slot=%s estimate=%d (pinned mods %d) margin=%d free=%d OK"
        % (ctx.slot, est, pinned, margin, free))
    return True


def _pinned_mod_unpacked_bytes(ctx: ProvisionContext, key: str) -> Optional[int]:
    """The bytes INSTALL will write for one pinned mod, read from its cached zip's own
    directory; None when the zip is not cached or not readable (INSTALL judges that)."""
    import zipfile
    pin = ctx.pins.get(key, {}) or {}
    entry = _artifact_cache_entry(ctx, pin.get("sha256"))
    if entry is None or not os.path.isfile(entry):
        return None
    try:
        with zipfile.ZipFile(entry) as zf:
            sizes = {i.filename: i.file_size for i in zf.infolist()}
    except (OSError, zipfile.BadZipFile):
        return None
    return sum(sizes[e] for e, _dest in provlib.plan_pinned_mod_install(
        list(sizes), pin.get("gamedataFolders") or [], pin.get("gamedataRoot"),
        bool(pin.get("gamedataRootIsFolder"))))


def _clone_mutable_surface(ctx: ProvisionContext) -> None:
    dev = ctx.dev_install
    inst = ctx.instance_dir
    ksp_data = _find_ksp_data_dir(dev)
    os.makedirs(_long(inst), exist_ok=True)
    files = 0
    total = 0
    if not ctx.links_shared_assets:
        link_top_file = None
        log(ctx, "Info", "Clone",
            "read-only base install: shared asset files are copied, never hard-linked")
    else:
        link_top_file = provlib.ksp_data_file_is_shared_asset
    for name in sorted(os.listdir(dev)):
        disp = provlib.clone_toplevel_disposition(name, ksp_data, ctx.clone_skip_toplevel)
        if disp in ("skip", "build-gamedata"):
            continue
        src = os.path.join(dev, name)
        dst = os.path.join(inst, name)
        if disp == "copy-tree-except-junction":
            f, b = _copy_dir(ctx, src, dst, skip_top=provlib.ksp_data_entry_is_junction,
                             link_top_file=link_top_file)
        elif os.path.isdir(src):
            f, b = _copy_dir(ctx, src, dst)
        else:
            _copy_one(src, dst)
            f, b = 1, _safe_size(src)
        files += f
        total += b
    log(ctx, "Info", "Clone", "mutable surface copied files=%d bytes=%d" % (files, total))


def _make_junction(link_abs: str, target_abs: str) -> subprocess.CompletedProcess:
    # Directory junctions need no admin. Remove any pre-existing link first for
    # idempotency (rmdir on a junction removes the link, never the target).
    # NOTE: os.path.exists/isdir/islink can ALL report False for an existing
    # junction (observed on the second live smoke: lstat showed reparse tag
    # 0xA0000003 while exists() was False, so the conditional pre-clear
    # skipped and mklink failed with "already exists"). rmdir unconditionally
    # and ignore absence.
    try:
        os.rmdir(link_abs)
    except OSError:
        pass
    # cmd parses forward slashes in the link/target as switches ("Invalid
    # switch" seen on the first live smoke when mixed separators reached
    # mklink), so normalize both to backslashes before invoking it.
    return subprocess.run(
        ["cmd", "/c", "mklink", "/J",
         os.path.normpath(link_abs), os.path.normpath(target_abs)],
        capture_output=True, text=True,
    )


def _create_junctions(ctx: ProvisionContext, junctions: Dict[str, str]) -> None:
    for link_rel, target in junctions.items():
        link_abs = os.path.join(ctx.instance_dir, link_rel)
        os.makedirs(_long(os.path.dirname(link_abs)), exist_ok=True)
        res = _make_junction(link_abs, target)
        if res.returncode != 0:
            abort(ctx, "Clone", "EC-8",
                  "junction failed %s -> %s: %s" % (link_rel, target, (res.stderr or res.stdout).strip()))
            return
        log(ctx, "Info", "Clone", "junctioned %s -> %s" % (link_rel, target))


def _content_tree_hash(root: str, ctx: Optional[ProvisionContext] = None) -> str:
    """Deterministic content hash of a dev-sourced mod (folder or single file),
    via the pure canonical digest input (EC-3). Reparse-point subdirs are pruned
    (SF6b) so a junction inside a dev-sourced mod cannot pull a stock tree into
    the hash. Runtime-writable dirs (the PluginData convention) are pruned too:
    the drift contract covers the authored payload, and the game writes caches
    there on every launch (provlib.is_runtime_writable_dir)."""
    entries: List[tuple] = []
    if os.path.isfile(root):
        entries.append((os.path.basename(root), sha256_file(root)))
    else:
        for r, dirs, names in os.walk(root):
            _prune_reparse_dirs(ctx, r, dirs)
            dirs[:] = [d for d in dirs if not provlib.is_runtime_writable_dir(d)]
            for n in names:
                p = os.path.join(r, n)
                entries.append((os.path.relpath(p, root), sha256_file(p)))
    return sha256_bytes(provlib.canonical_tree_digest_input(entries).encode("utf-8"))


def _recheck_alias_resolved(ctx: ProvisionContext) -> bool:
    """SF6(a): re-run the EC-16 alias guard on the REALPATH-resolved instance dir
    (and its GameData child, when present) versus the resolved dev install. The
    PREFLIGHT check is string-level; a junction/symlink could make a clean-looking
    instanceDir actually resolve INTO the read-only dev install. Aborts EC-16 and
    returns False on any equality/nesting relationship, else True."""
    dev_real = os.path.normcase(os.path.normpath(os.path.realpath(ctx.dev_install)))
    targets = [ctx.instance_dir]
    gd = os.path.join(ctx.instance_dir, "GameData")
    if os.path.exists(gd):
        targets.append(gd)
    for t in targets:
        real = os.path.normcase(os.path.normpath(os.path.realpath(t)))
        alias = provlib.check_instance_dir_alias(real, dev_real, ctx.instance_rel)
        if alias.reason in ("equals-dev-install", "nested-in-dev-install",
                            "dev-install-nested-in-instance"):
            abort(ctx, "Clone", "EC-16",
                  "resolved instance path aliases dev install (%s): resolved=%s dev=%s"
                  % (alias.reason, real, dev_real))
            return False
    log(ctx, "Info", "Clone", "EC-16 resolved-path alias re-check OK (dev=%s)" % dev_real)
    return True


def _incomplete_marker_path(ctx: ProvisionContext) -> str:
    return os.path.join(ctx.parsek_gamedata, provlib.PROVISION_INCOMPLETE_MARKER)


def _write_incomplete_marker(ctx: ProvisionContext) -> None:
    os.makedirs(ctx.parsek_gamedata, exist_ok=True)
    with open(_incomplete_marker_path(ctx), "w", encoding="utf-8") as fh:
        fh.write("provisioning in progress pid=%d %s\n" % (os.getpid(), _utcnow_iso()))
    log(ctx, "Info", "Clone", "wrote %s (cleared on VERIFY success)" % provlib.PROVISION_INCOMPLETE_MARKER)


def _clear_incomplete_marker(ctx: ProvisionContext) -> None:
    path = _incomplete_marker_path(ctx)
    if os.path.isfile(path):
        try:
            os.remove(path)
            log(ctx, "Info", "Verify", "cleared %s" % provlib.PROVISION_INCOMPLETE_MARKER)
        except OSError as exc:
            log(ctx, "Warn", "Verify", "could not clear incomplete marker: %s" % exc)


# --- BUILD-TT live helpers (design BUILD-TT). Never run under dry-run. ---


def _cached_zip_path(ctx: ProvisionContext, comp: str, url_key: str) -> Optional[str]:
    url = ctx.pins.get(comp, {}).get(url_key)
    if not url or provlib.is_open_pin(url):
        return None
    return os.path.join(CACHE_DIR, os.path.basename(url))


def _git_show_file(clone_dir: str, ref: str, repo_path: str) -> Optional[bytes]:
    """Read one file's bytes at a git ref, read-only (never checks the clone
    out). ``git show <ref>:<path>``; returns None on failure."""
    out = _git_in(
        clone_dir, ["show", "%s:%s" % (ref, repo_path)],
        capture_output=True,
    )
    if out.returncode != 0:
        return None
    return out.stdout


def _extract_krpc_refs(ctx: ProvisionContext, dest: str) -> bool:
    """Extract the kRPC compile-reference DLLs from the cached release zip into
    ``dest`` so BUILD-TT can HintPath them. Returns False (and aborts) if the
    cached zip is missing (DOWNLOAD must run first)."""
    import zipfile
    zip_path = _cached_zip_path(ctx, "krpc", "releaseZipUrl")
    if not zip_path or not os.path.isfile(zip_path):
        abort(ctx, "Build-TT", "EC-4",
              "kRPC release zip not cached at %s (DOWNLOAD must run first)" % zip_path)
        return False
    os.makedirs(dest, exist_ok=True)
    refs = provlib.TESTINGTOOLS_KRPC_REFS
    with zipfile.ZipFile(zip_path) as zf:
        for name in zf.namelist():
            base = name.rsplit("/", 1)[-1]
            if base.endswith(".dll") and any(base == "%s.dll" % r for r in refs):
                with zf.open(name) as src, open(os.path.join(dest, base), "wb") as dst:
                    dst.write(src.read())
    missing = [r for r in refs if not os.path.isfile(os.path.join(dest, "%s.dll" % r))]
    if missing:
        abort(ctx, "Build-TT", "EC-4",
              "kRPC zip missing compile refs: %s" % ", ".join(missing))
        return False
    return True


def _build_testingtools(ctx: ProvisionContext, sel, tt: Dict, ref: str,
                        krpc_clone: Optional[str] = None) -> None:
    # Module-owned kRPC source clone (.cache/krpc-src or --krpc-src), resolved by
    # phase_build_tt via _ensure_git_source. Never the umbrella mods/ clone.
    if krpc_clone is None:
        krpc_clone = _ensure_git_source(ctx, "krpc", ctx.krpc_src_override)
    if not krpc_clone:
        abort(ctx, "Build-TT", "EC-4", "kRPC source clone not resolved (see Source phase)")
        return
    subdir = tt.get("sourceSubdir", "tools/TestingTools/src")
    build_dir = os.path.join(CACHE_DIR, "testingtools-build")
    src_dir = os.path.join(build_dir, "src")
    refs_dir = os.path.join(CACHE_DIR, "krpc-refs", "GameData", "kRPC")
    os.makedirs(src_dir, exist_ok=True)

    # Export the 2 shim sources at the pin (git show, never a working-tree read).
    for fname in sel.included:
        data = _git_show_file(krpc_clone, ref, "%s/%s" % (subdir, fname))
        if data is None:
            abort(ctx, "Build-TT", "EC-4", "git show %s:%s/%s failed" % (ref, subdir, fname))
            return
        with open(os.path.join(src_dir, fname), "wb") as fh:
            fh.write(data)
    log(ctx, "Info", "Build-TT", "exported %s from %s@%s" % (",".join(sel.included), krpc_clone, ref))

    if not _extract_krpc_refs(ctx, refs_dir):
        return

    managed = os.path.join(ctx.dev_install, _find_ksp_data_dir(ctx.dev_install), "Managed")
    csproj = provlib.render_testingtools_shim_csproj(
        managed, refs_dir, list(sel.included),
        target_framework=tt.get("targetFramework", "net472"))
    with open(os.path.join(src_dir, "TestingTools.shim.csproj"), "w", encoding="utf-8") as fh:
        fh.write(csproj)
    with open(os.path.join(src_dir, "AssemblyInfo.cs"), "w", encoding="utf-8") as fh:
        fh.write(provlib.render_testingtools_assemblyinfo())

    out_dir = os.path.join(build_dir, "out")
    cmd = ["dotnet", "build", os.path.join(src_dir, "TestingTools.shim.csproj"),
           "-c", "Release", "-o", out_dir, "--nologo", "-v", "minimal"]
    log(ctx, "Info", "Build-TT", "build: %s" % " ".join(cmd))
    res = subprocess.run(cmd, capture_output=True, text=True)
    if res.returncode != 0:
        tail = "\n".join((res.stdout or "").splitlines()[-25:])
        abort(ctx, "Build-TT", "EC-4", "dotnet build failed:\n%s" % tail)
        return

    built = os.path.join(out_dir, "TestingTools.dll")
    if not os.path.isfile(built):
        abort(ctx, "Build-TT", "EC-4", "build reported success but TestingTools.dll absent")
        return
    with open(built, "rb") as fh:
        dll_bytes = fh.read()
    assertion = provlib.evaluate_build_tt_assembly(dll_bytes)
    log(ctx, "Info" if assertion.ok else "Error", "Build-TT",
        "AutoLoadGame-absent %s (autoloadGame=%d testingToolsType=%s)"
        % ("OK" if assertion.ok else "FAIL", assertion.autoloadgame_count, assertion.has_testingtools_type))
    if not assertion.ok:
        abort(ctx, "Build-TT", "EC-4", "S-4 assertion failed: %s" % assertion.reason)
        return

    # N17: assert the six control-capability RPC method names are PRESENT in the
    # built assembly (UTF-8 metadata grep, same dependency-free reflection proxy).
    # A shim that compiled but exposes none of the capabilities the harness boots
    # against is as useless as one carrying AutoLoadGame.
    missing_caps = [c for c in provlib.TESTINGTOOLS_CAPABILITIES
                    if provlib.count_utf8(dll_bytes, c) == 0]
    log(ctx, "Info" if not missing_caps else "Error", "Build-TT",
        "capability RPCs present=%d/%d%s"
        % (len(provlib.TESTINGTOOLS_CAPABILITIES) - len(missing_caps),
           len(provlib.TESTINGTOOLS_CAPABILITIES),
           "" if not missing_caps else " MISSING=%s" % ",".join(missing_caps)))
    if missing_caps:
        abort(ctx, "Build-TT", "EC-4",
              "S-4 capability RPCs absent from built assembly: %s" % ",".join(missing_caps))
        return

    cached = os.path.join(CACHE_DIR, "TestingTools.dll")
    _copy_file(built, cached)
    tt_sha = sha256_bytes(dll_bytes)
    ctx.testingtools_dll = cached  # type: ignore[attr-defined]
    ctx.testingtools_sha = tt_sha  # type: ignore[attr-defined]
    log(ctx, "Info", "Build-TT", "build OK dll-sha256=%s cached=%s" % (tt_sha, cached))


# --- INSTALL live helpers (design INSTALL). Never run under dry-run. ---


def _extra(ctx: ProvisionContext) -> Dict[str, Dict]:
    """Per-component manifest fields (installed DLL hashes) populated by INSTALL
    and merged into the manifest by phase_manifest."""
    if not hasattr(ctx, "component_extra"):
        ctx.component_extra = {}  # type: ignore[attr-defined]
    return ctx.component_extra  # type: ignore[attr-defined]


def _inventories(ctx: ProvisionContext) -> Dict[str, List[Dict[str, str]]]:
    """SF10: the per-stack-component installed-file inventory populated by INSTALL
    and written to the manifest's top-level ``componentInventories`` by
    phase_manifest (deliberately OUTSIDE the admission projection, so the harness
    admit path is unchanged; VERIFY does the inventory-vs-disk diff)."""
    if not hasattr(ctx, "component_inventories"):
        ctx.component_inventories = {}  # type: ignore[attr-defined]
    return ctx.component_inventories  # type: ignore[attr-defined]


def _inventory_of(ctx: ProvisionContext, rel_paths: Sequence[str]) -> List[Dict[str, str]]:
    """SF10: build an installed-file inventory (instance-relative path + sha256)
    for the given written paths, sorted + deduped. A path whose file is absent is
    skipped (it will surface as a VERIFY 'missing' against the recorded set)."""
    seen: Dict[str, str] = {}
    for rel in rel_paths:
        norm = rel.replace("\\", "/")
        p = os.path.join(ctx.instance_dir, *norm.split("/"))
        if os.path.isfile(p):
            seen[norm] = sha256_file(p)
    return [{"rel": rel, "sha256": seen[rel]} for rel in sorted(seen)]


def _current_component_dll_map(ctx: ProvisionContext, comp: str,
                               names: Sequence[str]) -> Dict[str, Optional[str]]:
    """The current on-disk sha256 of each named installed DLL for a component
    (None when the DLL is absent), resolved through the layout-aware probe."""
    out: Dict[str, Optional[str]] = {}
    for n in names:
        p = _dll_install_path(ctx, comp, n)
        out[n] = sha256_file(p) if os.path.isfile(p) else None
    return out


def _install_pin_stable(ctx: ProvisionContext, comp: str) -> bool:
    """SF9 footgun gate: only skip a stack component's extraction when the prior
    manifest's pin identity for that component still equals the current pins.toml
    value -- a moved release pin (new sha256 / tag) must re-extract, never skip on
    a stale on-disk-equals-old-manifest match. TestingTools is gated by its
    source hash (the built shim), not a release pin, so it returns True here."""
    prior = _prior_component(ctx, comp)
    pin = ctx.pins.get(comp, {}) or {}
    if comp == "krpc":
        return bool(prior.get("sha256")) and prior.get("sha256") == pin.get("releaseZipSha256")
    if comp == "mechjeb2":
        return bool(prior.get("sha256")) and prior.get("sha256") == pin.get("sha256")
    if comp == "krpc_mechjeb":
        # N1: gate on BOTH the tag and the pinned commit. The tag is mutable (it
        # can be re-pointed to a new commit); requiring the peeled commit too
        # means a moved KRPC.MechJeb pin re-extracts, never skips on a stale tag.
        return (bool(prior.get("tag")) and prior.get("tag") == pin.get("tag")
                and bool(prior.get("commit")) and prior.get("commit") == pin.get("commit"))
    return True


def _extract_zip_plan(ctx: ProvisionContext, comp: str, zip_path: str) -> List[str]:
    """Extract a component's release zip into the instance per plan_zip_install;
    returns the list of instance-relative destinations written."""
    import zipfile
    written: List[str] = []
    with zipfile.ZipFile(zip_path) as zf:
        plan = provlib.plan_zip_install(comp, zf.namelist())
        for entry, dest_rel in plan:
            # SF5 zip-slip guard: a destination that escapes the instance
            # GameData/ (a ``../`` entry) ABORTS before any write.
            if provlib.gamedata_dest_escapes(dest_rel):
                abort(ctx, "Install", "EC-3",
                      "zip-slip: %s entry %s -> dest %s escapes instance GameData"
                      % (comp, entry, dest_rel))
                return written
            dest_abs = os.path.join(ctx.instance_dir, dest_rel.replace("/", os.sep))
            os.makedirs(_long(os.path.dirname(dest_abs)), exist_ok=True)
            with zf.open(entry) as src, open(_long(dest_abs), "wb") as dst:
                dst.write(src.read())
            written.append(dest_rel)
    return written


def _hash_installed_dlls(ctx: ProvisionContext, rel_paths: Sequence[str]) -> Dict[str, str]:
    out: Dict[str, str] = {}
    for rel in rel_paths:
        if not rel.lower().endswith(".dll"):
            continue
        p = os.path.join(ctx.instance_dir, rel.replace("/", os.sep))
        if os.path.isfile(p):
            out[os.path.basename(rel)] = sha256_file(p)
    return out


def _prior_inventory(ctx: ProvisionContext, comp: str) -> List[Dict[str, str]]:
    """The prior manifest's recorded installed-file inventory for a component
    (SF10), reused verbatim when SF9 skips that component's re-extraction."""
    return list(((ctx.prior_manifest or {}).get("componentInventories", {}) or {}).get(comp, []) or [])


def _inventory_of_folder(ctx: ProvisionContext, comp: str) -> List[Dict[str, str]]:
    """SF10 FALLBACK (item 2): build a component's installed-file inventory by SCANNING
    its on-disk install folder, sorted ``[{"rel","sha256"}]``. Used only when the prior
    manifest predates componentInventories (``_prior_inventory`` returns []): a hash-match
    SKIP that carried the empty prior forward would stamp the inventory present-but-EMPTY,
    the amber path (keyed on the whole map being None) would never fire, and the next real
    VERIFY over the live instance would red EVERY on-disk file as an ADDED-file drift storm.
    Scanning the folder ARMS a real inventory instead. For a component sharing a folder
    (kRPC), this records the folder SUPERSET; the VERIFY diff is folder-UNION so a superset
    causes no missing/added drift (the union already covers every on-disk file)."""
    folder_rel = provlib.stack_component_install_folder(comp)
    folder_abs = os.path.join(ctx.instance_dir, *folder_rel.split("/"))
    hashes = _scan_folder_hashes(ctx, folder_rel, folder_abs)
    return [{"rel": rel, "sha256": hashes[rel]} for rel in sorted(hashes)]


def _install_stack(ctx: ProvisionContext, stack: Sequence[str]) -> None:
    extra = _extra(ctx)
    inv = _inventories(ctx)

    # kRPC release zip -> GameData/kRPC/ (subtree as-is, GT-5).
    if "krpc" in stack:
        # A runner killed mid-flight leaves kRPC's doc XML parked (run.py
        # park_krpc_docs), which the inventory diff would read as drift.
        restored = krpcdocs.restore(ctx.instance_dir)
        if restored:
            log(ctx, "Info", "Install", "kRPC docs restored files=%d (left parked by a run)"
                % restored)
        recorded_map = _prior_component(ctx, "krpc").get("installedDlls", {}) or {}
        expected = provlib.installed_map_digest(recorded_map) if recorded_map else None
        current = provlib.installed_map_digest(
            {k: v for k, v in _current_component_dll_map(ctx, "krpc", list(recorded_map)).items() if v})
        skip = provlib.decide_idempotent_skip(
            ctx.prior_complete and _install_pin_stable(ctx, "krpc"), expected, current)
        if skip.skip:
            extra["krpc"] = {"installedDlls": recorded_map}
            # item 2: arm the inventory from disk when the prior manifest predates it,
            # so the first post-M-A6.2 skip does not stamp an empty inventory (drift storm).
            inv["krpc"] = _prior_inventory(ctx, "krpc") or _inventory_of_folder(ctx, "krpc")
            # kRPC settings.cfg (PluginData): RE-STAMP rather than re-hash. The
            # stamp is idempotent, so a healthy file is byte-identical; a stale
            # or hand-edited file CONVERGES back to the provisioner contract
            # (hands-free keys + the default server node) instead of being
            # silently absorbed into the manifest. Absorbing the on-disk hash
            # here previously made the settings surface unrepairable through
            # the SF9 skip (first live B1 run, 2026-07-19: a pre-server-node
            # config could never be repaired without forcing a full re-extract).
            _stamp_krpc_settings(ctx)
            log(ctx, "Info", "Install", "SF9 skip kRPC extraction (hash-match, pin stable)")
        else:
            zip_path = _cached_zip_path(ctx, "krpc", "releaseZipUrl")
            if not zip_path or not os.path.isfile(zip_path):
                abort(ctx, "Install", "EC-4", "kRPC zip not cached: %s" % zip_path)
                return
            written = _extract_zip_plan(ctx, "krpc", zip_path)
            want = provlib.krpc_installed_dll_names(ctx.pins.get("krpc", {}))
            hashes = _hash_installed_dlls(ctx, [w for w in written if os.path.basename(w) in want])
            extra["krpc"] = {"installedDlls": hashes}
            log(ctx, "Info", "Install", "kRPC extracted files=%d hashed-dlls=%d" % (len(written), len(hashes)))
            # F3: stamp GameData/kRPC/PluginData/settings.cfg for unattended operation
            # (autoStartServers/autoAcceptConnections/confirmRemoveClient) so every
            # provisioned instance is hands-free. Recorded as krpcSettingsSha256 +
            # re-hashed in VERIFY so a later manual kRPC settings change is caught as drift.
            _stamp_krpc_settings(ctx)
            # SF10: record the full extracted file set (incl. the stamped
            # PluginData/settings.cfg) so VERIFY catches an ADDED file in GameData/kRPC.
            inv["krpc"] = _inventory_of(ctx, list(written) + ["GameData/kRPC/PluginData/settings.cfg"])

    # Built TestingTools.dll dropped alongside kRPC.
    if "testingtools" in stack:
        cached = getattr(ctx, "testingtools_dll", None)
        if not cached or not os.path.isfile(cached):
            abort(ctx, "Install", "EC-4", "TestingTools.dll not built/cached (BUILD-TT must run first)")
            return
        dest_rel = "GameData/kRPC/TestingTools.dll"
        dest = os.path.join(ctx.instance_dir, *dest_rel.split("/"))
        expected = getattr(ctx, "testingtools_sha", None)  # source (built shim) hash
        current = sha256_file(dest) if os.path.isfile(dest) else None
        skip = provlib.decide_idempotent_skip(ctx.prior_complete, expected, current)
        if skip.skip:
            extra["testingtools"] = {"dllSha256": current}
            inv["testingtools"] = _prior_inventory(ctx, "testingtools") or _inventory_of(ctx, [dest_rel])
            log(ctx, "Info", "Install", "SF9 skip TestingTools.dll install (hash-match source)")
        else:
            os.makedirs(_long(os.path.dirname(dest)), exist_ok=True)
            _copy_file(cached, _long(dest))
            extra["testingtools"] = {"dllSha256": sha256_file(dest)}
            inv["testingtools"] = _inventory_of(ctx, [dest_rel])
            log(ctx, "Info", "Install", "TestingTools.dll installed sha256=%s" % extra["testingtools"]["dllSha256"])

    # KRPC.MechJeb prebuilt DLL (+ json) from its release zip -> GameData/kRPC/.
    if "krpc_mechjeb" in stack:
        recorded = _prior_component(ctx, "krpc_mechjeb").get("dllSha256")
        dest = _dll_install_path(ctx, "krpc_mechjeb", "KRPC.MechJeb.dll")
        current = sha256_file(dest) if os.path.isfile(dest) else None
        skip = provlib.decide_idempotent_skip(
            ctx.prior_complete and _install_pin_stable(ctx, "krpc_mechjeb"), recorded, current)
        if skip.skip:
            extra["krpc_mechjeb"] = {"dllSha256": recorded}
            # item 2: arm the inventory from disk when the prior manifest predates it.
            inv["krpc_mechjeb"] = _prior_inventory(ctx, "krpc_mechjeb") or _inventory_of_folder(ctx, "krpc_mechjeb")
            log(ctx, "Info", "Install", "SF9 skip KRPC.MechJeb extraction (hash-match, pin stable)")
        else:
            zip_path = _cached_zip_path(ctx, "krpc_mechjeb", "downloadUrl")
            if not zip_path or not os.path.isfile(zip_path):
                abort(ctx, "Install", "EC-4", "KRPC.MechJeb zip not cached: %s" % zip_path)
                return
            written = _extract_zip_plan(ctx, "krpc_mechjeb", zip_path)
            hashes = _hash_installed_dlls(ctx, written)
            extra["krpc_mechjeb"] = {"dllSha256": hashes.get("KRPC.MechJeb.dll")}
            inv["krpc_mechjeb"] = _inventory_of(ctx, written)
            log(ctx, "Info", "Install", "KRPC.MechJeb installed dll-sha256=%s" % extra["krpc_mechjeb"]["dllSha256"])

    # MechJeb2 release zip -> GameData/MechJeb2/ (pin OPEN today; guarded above by
    # DOWNLOAD's EC-13, so this only runs once a durable build is pinned).
    if "mechjeb2" in stack:
        recorded_map = _prior_component(ctx, "mechjeb2").get("installedDlls", {}) or {}
        expected = provlib.installed_map_digest(recorded_map) if recorded_map else None
        current = provlib.installed_map_digest(
            {k: v for k, v in _current_component_dll_map(ctx, "mechjeb2", list(recorded_map)).items() if v})
        skip = provlib.decide_idempotent_skip(
            ctx.prior_complete and _install_pin_stable(ctx, "mechjeb2"), expected, current)
        if skip.skip:
            extra["mechjeb2"] = {"installedDlls": recorded_map}
            # item 2: arm the inventory from disk when the prior manifest predates it.
            inv["mechjeb2"] = _prior_inventory(ctx, "mechjeb2") or _inventory_of_folder(ctx, "mechjeb2")
            log(ctx, "Info", "Install", "SF9 skip MechJeb2 extraction (hash-match, pin stable)")
            return
        zip_path = _cached_zip_path(ctx, "mechjeb2", "downloadUrl")
        if zip_path and os.path.isfile(zip_path):
            written = _extract_zip_plan(ctx, "mechjeb2", zip_path)
            extra["mechjeb2"] = {"installedDlls": _hash_installed_dlls(ctx, written)}
            inv["mechjeb2"] = _inventory_of(ctx, written)
            log(ctx, "Info", "Install", "MechJeb2 extracted files=%d" % len(written))
        else:
            log(ctx, "Warn", "Install", "MechJeb2 zip not cached (pin OPEN); skipped")


def _install_pinned_mods(ctx: ProvisionContext) -> None:
    """Extract each pinned optional mod (``provlib.profile_pinned_mods``) into the
    instance GameData from the SHARED ARTIFACT CACHE entry named by its committed
    sha256. The entry is read once and re-hashed in memory on this use (DOWNLOAD already
    verified or populated it; nothing trusts that), so the bytes judged are the bytes
    extracted. A declared entry the zip does not carry aborts before anything is deleted.
    Every declared folder is scoped-deleted first (no stale file, and the
    mod's runtime PluginData from earlier flights is dropped) and always re-extracted:
    the extraction is the proof. A declared bare DLL lands directly in GameData.
    Records ``ctx.pinned_mods``."""
    import io
    import zipfile
    status: Dict[str, Dict[str, object]] = {}
    ctx.pinned_mods = status  # type: ignore[attr-defined]
    if not _pinned_mods_coexist(ctx, "Install"):
        return
    dry_run_bytes: List[int] = []
    for name, key in provlib.profile_pinned_mods(ctx.profile):
        pin = ctx.pins.get(key, {}) or {}
        reason = provlib.validate_pinned_mod_pin(key, pin)
        if reason is not None:
            abort(ctx, "Install", "EC-13", "pinned mod %s: %s" % (name, reason))
            return
        folders = list(pin.get("gamedataFolders") or [])
        sha = str(pin.get("sha256") or "").strip().lower()
        if ctx.dry_run:
            size = _pinned_mod_unpacked_bytes(ctx, key)
            if size is not None:
                dry_run_bytes.append(size)
            log(ctx, "Info", "Install",
                "would extract pinned mod %s (pin=%s version=%s sha256=%s) from the artifact "
                "cache into %s, unpacked bytes=%s"
                % (name, key, pin.get("version"), sha,
                   ", ".join("GameData/%s" % f for f in folders),
                   "unknown (zip not cached)" if size is None else size))
            continue
        entry = _artifact_cache_entry(ctx, sha)
        data: Optional[bytes] = None
        if entry is not None and os.path.isfile(entry):
            try:
                with open(entry, "rb") as fh:
                    data = fh.read()
            except OSError as exc:
                log(ctx, "Warn", "Install", "pinned mod %s cache read failed %s: %s" % (name, entry, exc))
        actual = sha256_bytes(data) if data is not None else None
        ok = actual is not None and actual == sha
        log(ctx, "Info" if ok else "Error", "Install",
            "pinned mod %s artifact-cache %s re-hash expected=%s actual=%s %s"
            % (name, entry, sha, actual, "OK" if ok else "FAIL"))
        if not ok:
            abort(ctx, "Install", "EC-3" if data is not None else "EC-4",
                  "pinned mod %s cache entry %s"
                  % (name, "does not hash to the pin" if data is not None else "absent"))
            return
        gd_instance = os.path.join(ctx.instance_dir, "GameData")
        with zipfile.ZipFile(io.BytesIO(data)) as zf:
            names = zf.namelist()
        plan = provlib.plan_pinned_mod_install(
            names, folders, pin.get("gamedataRoot"), bool(pin.get("gamedataRootIsFolder")))
        missing = provlib.pinned_mod_missing_entries(plan, folders)
        if missing:
            abort(ctx, "Install", "EC-3", "pinned mod %s: zip carries nothing for the declared %s "
                  "(it holds: %s)" % (name, ",".join(missing), ", ".join(sorted(
                      {"/".join(n.replace("\\", "/").split("/")[:2]) for n in names})[:20])))
            return
        for folder in folders:
            dst = os.path.join(gd_instance, folder)
            if os.path.isdir(dst) and not _scoped_delete_instance_subtree(ctx, dst):
                abort(ctx, "Install", "EC-3",
                      "pinned mod %s: stale %s could not be cleared" % (name, dst))
                return
        written: List[str] = []
        with zipfile.ZipFile(io.BytesIO(data)) as zf:
            for zentry, dest_rel in plan:
                if provlib.gamedata_dest_escapes(dest_rel):
                    abort(ctx, "Install", "EC-3",
                          "zip-slip: pinned mod %s entry %s -> dest %s escapes instance GameData"
                          % (name, zentry, dest_rel))
                    return
                dest_abs = os.path.join(ctx.instance_dir, dest_rel.replace("/", os.sep))
                os.makedirs(_long(os.path.dirname(dest_abs)), exist_ok=True)
                with zf.open(zentry) as src, open(_long(dest_abs), "wb") as out:
                    out.write(src.read())
                written.append(dest_rel)
        for folder in folders:
            tree = _content_tree_hash(os.path.join(gd_instance, folder), ctx)
            status[folder] = {"pin": key, "version": pin.get("version"), "sha256": sha,
                              "treeHash": tree}
            log(ctx, "Info", "Install", "pinned mod %s installed GameData/%s tree-hash=%s (files=%d)"
                % (name, folder, tree,
                   sum(1 for w in written if provlib.pinned_mod_dest_in_entry(w, folder))))
    if dry_run_bytes:
        log(ctx, "Info", "Install", "pinned mods unpacked bytes=%d over %d cached zip(s)"
            % (sum(dry_run_bytes), len(dry_run_bytes)))


def _install_repo_mods(ctx: ProvisionContext) -> None:
    """Copy each optional mod committed in this repository (``provlib.profile_repo_mods``)
    into the instance GameData, replacing what an earlier provision left. Recorded beside the
    pinned mods, so VERIFY re-hashes it the same way."""
    import shutil
    if ctx.aborted:
        return
    for name, rel in provlib.profile_repo_mods(ctx.profile):
        src = os.path.join(SCRIPT_DIR, *rel.replace("\\", "/").split("/"))
        reason = provlib.validate_repo_mod(name, rel)
        if reason is None and not os.path.isdir(src):
            reason = "%s does not exist" % src
        if reason is not None:
            abort(ctx, "Install", "EC-13", "repository mod %s: %s" % (name, reason))
            return
        if ctx.dry_run:
            log(ctx, "Info", "Install", "would copy repository mod %s from %s" % (name, rel))
            continue
        dst = os.path.join(ctx.instance_dir, "GameData", name)
        if os.path.isdir(dst) and not _scoped_delete_instance_subtree(ctx, dst):
            abort(ctx, "Install", "EC-3",
                  "repository mod %s: stale %s could not be cleared" % (name, dst))
            return
        shutil.copytree(src, _long(dst))
        tree = _content_tree_hash(dst, ctx)
        ctx.pinned_mods[name] = {"repoFolder": rel, "treeHash": tree}  # type: ignore[attr-defined]
        log(ctx, "Info", "Install", "repository mod %s installed GameData/%s tree-hash=%s"
            % (name, name, tree))


def _krpc_settings_path(ctx: ProvisionContext) -> str:
    return os.path.join(ctx.instance_dir, "GameData", "kRPC", "PluginData", "settings.cfg")


def _slot_krpc_stamp_sha(ctx: ProvisionContext) -> str:
    """sha256 of the exact bytes _stamp_krpc_settings writes for this slot."""
    return sha256_bytes(provlib.stamp_krpc_settings(None, *ctx.krpc_ports).encode("utf-8"))


def _stamp_krpc_settings(ctx: ProvisionContext) -> None:
    """F3: rewrite the kRPC PluginData/settings.cfg with the COMPLETE golden
    template (provlib.stamp_krpc_settings ignores the prior contents by design:
    a partial file zero-defaults every omitted key and maxTimePerUpdate=0 kills
    all RPC execution). Records ctx.krpc_settings_sha over the ACTUAL on-disk
    bytes (LF-written) so VERIFY re-hashes the same bytes."""
    path = _krpc_settings_path(ctx)
    shipped = None
    if os.path.isfile(path):
        with open(path, "r", encoding="utf-8") as fh:
            shipped = fh.read()
    rpc_port, stream_port = ctx.krpc_ports
    stamped = provlib.stamp_krpc_settings(shipped, rpc_port, stream_port)
    os.makedirs(_long(os.path.dirname(path)), exist_ok=True)
    # newline="\n": no CRLF translation, so the on-disk bytes match the hash.
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        fh.write(stamped)
    sha = sha256_file(path)
    ctx.krpc_settings_sha = sha  # type: ignore[attr-defined]
    log(ctx, "Info", "Install",
        "kRPC settings stamped golden-template (full key set + Item-wrapped server; slot=%s "
        "rpc=%d stream=%d; prior file %s) sha256=%s"
        % (ctx.slot, rpc_port, stream_port, "replaced" if shipped is not None else "absent", sha))


def _git_head(repo: str) -> str:
    out = subprocess.run(["git", "-C", repo, "rev-parse", "HEAD"],
                         capture_output=True, text=True,
                         env=_git_env_without_repo_overrides())
    return (out.stdout or "").strip()


def _buildid64_sha(ctx: ProvisionContext) -> Optional[str]:
    path = os.path.join(ctx.instance_dir, "buildID64.txt")
    if os.path.isfile(path):
        return sha256_file(path)
    dev = os.path.join(ctx.dev_install, "buildID64.txt")
    if ctx.dry_run and os.path.isfile(dev):
        return sha256_file(dev)  # dry-run preview against the dev install's id
    return None


def _dev_buildid64_sha(ctx: ProvisionContext) -> Optional[str]:
    """Hash the DEV install's buildID64.txt -- the KSP version whose Managed
    reference DLLs the BUILD-TT shim HintPaths against. Compared to the recorded
    manifest buildId64Sha256 to detect a KSP version bump that would leave the
    cached TestingTools.dll linked against stale reference DLLs (reviewer S1)."""
    dev = os.path.join(ctx.dev_install, "buildID64.txt")
    return sha256_file(dev) if os.path.isfile(dev) else None


def _managed_dir_stat(ctx: ProvisionContext) -> tuple:
    """SF9/S2: (file_count, total_bytes) of the instance's KSP_x64_Data/Managed
    dir -- the stock / reference DLL surface. A partially-deleted instance (a
    stock Managed DLL removed) or a swapped DLL of a different size drops the
    count / size, so the CLONE mutable-surface skip gate re-stats and refuses to
    skip when it differs from the recorded stat (which buildID64 alone cannot
    catch). Reparse-point subdirs are pruned so no junctioned tree is pulled in.
    Returns (0, 0) when the dir is absent (e.g. a fixture install without it)."""
    data = _find_ksp_data_dir(ctx.dev_install)
    managed = os.path.join(ctx.instance_dir, data, "Managed")
    count = 0
    total = 0
    if not os.path.isdir(managed):
        return (0, 0)
    for r, dirs, names in os.walk(managed):
        _prune_reparse_dirs(ctx, r, dirs)
        for n in names:
            count += 1
            total += _safe_size(os.path.join(r, n))
    return (count, total)


def _managed_stat_dict(ctx: ProvisionContext) -> Dict[str, int]:
    """Manifest-shaped form of _managed_dir_stat (SF9/S2)."""
    count, total = _managed_dir_stat(ctx)
    return {"fileCount": count, "bytes": total}


# ---------------------------------------------------------------------------
# Driver
# ---------------------------------------------------------------------------


def load_toml(path: str) -> Dict:
    with open(path, "rb") as fh:
        return tomllib.load(fh)


def print_action_plan(ctx: ProvisionContext) -> None:
    # The plan names the instance through the profile's instanceDir; a slot copy
    # plans against its own dir.
    profile = dict(ctx.profile, instanceDir=ctx.instance_rel)
    plan = provlib.build_action_plan(ctx.pins, profile)
    print("")
    print("=== DRY-RUN ACTION PLAN: profile=%s slot=%s ===" % (ctx.profile_name, ctx.slot))
    for a in plan:
        print("  [%-9s] %-8s %s" % (a.step, a.verb, a.detail))
    print("=== %d planned actions ===" % len(plan))
    print("")


def run(ctx: ProvisionContext) -> int:
    _expand_base_gamedata(ctx)
    _NEVER_CLEAR_ATTR_ON_SHARED_FILES["on"] = ctx.base_read_only
    if ctx.dry_run:
        print_action_plan(ctx)
    # SF3: any OSError / subprocess failure / missing tool (dotnet, git) raised by
    # a live phase is caught here, converted to a clean EC abort + exit 2 with the
    # lock released via _finish. The .provision-incomplete marker is deliberately
    # NOT cleared (only VERIFY success clears it), so a crashed live run stays
    # un-admittable. FileNotFoundError (a missing dotnet/git) is an OSError
    # subclass, so it is caught first for a toolchain-specific EC.
    try:
        return _run_phases(ctx)
    except FileNotFoundError as exc:
        abort(ctx, "Live", "EC-4", "required tool not found (dotnet / git?): %s" % exc)
        return _finish(ctx, 2)
    except (OSError, subprocess.SubprocessError) as exc:
        abort(ctx, "Live", "EC-6", "live provisioning I/O / subprocess failure: %s" % exc)
        return _finish(ctx, 2)


def _load_prior_provision_state(ctx: ProvisionContext) -> None:
    """SF9: read the prior provision-manifest.json (if any) and decide whether it
    describes a COMPLETE provision (manifest present AND no .provision-incomplete
    marker). Only then may the heavy phases hash-short-circuit. Live runs only:
    under dry-run nothing is skipped (the phases already collapse to plan lines).
    A parse failure or a present incomplete-marker leaves prior_complete False."""
    if ctx.dry_run:
        return
    manifest_path = os.path.join(ctx.parsek_gamedata, "provision-manifest.json")
    marker_present = os.path.isfile(_incomplete_marker_path(ctx))
    prior = None
    if os.path.isfile(manifest_path):
        try:
            with open(manifest_path, "r", encoding="utf-8") as fh:
                prior = json.load(fh)
        except (OSError, ValueError) as exc:
            log(ctx, "Warn", "Preflight", "prior manifest unreadable (%s); full re-provision" % exc)
            prior = None
    ctx.prior_manifest = prior
    ctx.prior_complete = bool(prior) and not marker_present
    log(ctx, "Info", "Preflight",
        "SF9 idempotency prior-manifest=%s incomplete-marker=%s prior-complete=%s"
        % ("present" if prior else "absent", marker_present, ctx.prior_complete))


def _prior_component(ctx: ProvisionContext, comp: str) -> Dict:
    return ((ctx.prior_manifest or {}).get("components", {}) or {}).get(comp, {}) or {}


def _run_phases(ctx: ProvisionContext) -> int:
    phase_preflight(ctx)
    if ctx.aborted or not _refuse_gamedata_leftovers(ctx):
        return _finish(ctx, 2)
    _load_prior_provision_state(ctx)

    resolved = phase_pin(ctx)
    if ctx.aborted:
        return _finish(ctx, 2)

    phase_download(ctx)
    if ctx.aborted:
        return _finish(ctx, 2)

    phase_build_tt(ctx, resolved)
    if ctx.aborted:
        return _finish(ctx, 2)

    phase_pair(ctx)
    if ctx.aborted:
        return _finish(ctx, 2)

    junctions, dev_status = phase_clone(ctx)
    if ctx.aborted:
        return _finish(ctx, 2)
    deltas = phase_settings(ctx)
    if ctx.aborted:
        return _finish(ctx, 2)

    parsek_info = phase_deploy(ctx)
    if ctx.aborted:
        return _finish(ctx, 2)

    phase_install(ctx)
    if ctx.aborted:
        return _finish(ctx, 2)
    phase_mm_cache(ctx)
    manifest = phase_manifest(ctx, resolved, junctions, deltas, parsek_info, dev_status)
    verified = phase_verify(ctx, manifest)
    if not verified and ctx.repair and not ctx.dry_run:
        verified = _repair_and_reverify(ctx, manifest, resolved, deltas, parsek_info)
    return _finish(ctx, 0 if verified else 3)


def _repair_and_reverify(ctx: ProvisionContext, manifest: Dict, resolved: Dict,
                         deltas: Dict, parsek_info: Dict) -> bool:
    """--repair: converge ONLY the drifted components (design VERIFY --repair),
    then re-VERIFY once. The drift set comes from the pure plan_repair over the
    VERIFY diff; an unrepairable field is logged (a targeted re-install cannot fix
    it) and the run stays non-zero."""
    drift = getattr(ctx, "verify_drift", [])
    plan = provlib.plan_repair(drift)
    log(ctx, "Info", "Repair",
        "drift=%d -> components=%s devMods=%s settings=%s krpcSettings=%s unrepairable=%s"
        % (len(drift), ",".join(plan.components) or "-", ",".join(plan.dev_mods) or "-",
           plan.settings, plan.krpc_settings, ",".join(plan.unrepairable) or "-"))
    for f in plan.unrepairable:
        log(ctx, "Warn", "Repair", "field %s has no targeted repair (needs a full re-provision)" % f)

    stack_repair = [c for c in plan.components if c in provlib.STACK_COMPONENT_NAMES and c != "parsek"]
    if stack_repair:
        _repair_stack_folders(ctx, stack_repair)
    if "parsek" in plan.components:
        log(ctx, "Info", "Repair", "re-deploying Parsek.dll")
        parsek_info = phase_deploy(ctx)
    if plan.dev_mods:
        _repair_dev_mods(ctx, plan.dev_mods)
    if plan.settings:
        log(ctx, "Info", "Repair", "re-applying settings deltas")
        phase_settings(ctx)
    if plan.krpc_settings and "krpc" not in stack_repair:
        log(ctx, "Info", "Repair", "re-stamping kRPC settings for slot %s" % ctx.slot)
        _stamp_krpc_settings(ctx)
    if ctx.aborted:
        return False
    # Re-stamp the manifest with any refreshed component hashes, then re-VERIFY.
    manifest = phase_manifest(ctx, resolved, manifest.get("junctionTargets", {}),
                              deltas, parsek_info, manifest.get("devSourcedMods", {}))
    return phase_verify(ctx, manifest)


def _repair_stack_folders(ctx: ProvisionContext, stack_repair: Sequence[str]) -> None:
    """--repair convergence for stack components, including SF10 inventory
    added-file drift. Expands the drifted components to every sibling sharing an
    install folder, scoped-deletes each affected folder behind the EC-16 fence
    (so an INJECTED extra file is REMOVED, not merely overwritten by a re-extract),
    then re-installs the full sibling set. The scoped delete forces the SF9 skip
    off (the DLLs are absent), so every sibling genuinely re-extracts."""
    profile_stack = set(ctx.profile.get("stackComponents", []) or [])
    folders = {provlib.stack_component_install_folder(c) for c in stack_repair}
    siblings = [c for c in provlib.STACK_COMPONENT_NAMES
                if c != "parsek"
                and provlib.stack_component_install_folder(c) in folders
                and c in profile_stack]
    # B1: mark the instance un-admittable BEFORE the scoped delete (defense in
    # depth). A crash between the delete and the re-install would otherwise leave a
    # component folder half-emptied yet still admissible; the post-repair VERIFY
    # clears the marker on success, exactly as the CLONE-time marker does.
    _write_incomplete_marker(ctx)
    for folder_rel in sorted(folders):
        folder_abs = os.path.join(ctx.instance_dir, *folder_rel.split("/"))
        if os.path.isdir(folder_abs):
            _scoped_delete_instance_subtree(ctx, folder_abs)
    log(ctx, "Info", "Repair",
        "re-installing stack folders=%s components=%s" % (",".join(sorted(folders)), ",".join(siblings)))
    _install_stack(ctx, siblings)


def _repair_dev_mods(ctx: ProvisionContext, names: Sequence[str]) -> None:
    for name in names:
        src = os.path.join(ctx.dev_install, "GameData", name)
        dst = os.path.join(ctx.instance_dir, "GameData", name)
        if not os.path.exists(src):
            log(ctx, "Warn", "Repair", "dev-sourced mod %s absent at source; skip" % name)
            continue
        # A plain re-copy overwrites same-named files but CANNOT remove a file
        # injected into the instance copy, so drift from an injected extra file
        # would never converge. Scoped-delete the instance mod dir first (fenced
        # behind the EC-16 alias guard + strict instance-GameData containment),
        # then re-copy from the dev source.
        if not _scoped_delete_instance_subtree(ctx, dst):
            continue
        _copy_dev_mod_payload(ctx, name, src, dst)
        log(ctx, "Info", "Repair", "re-copied GameData/%s (scoped-delete + copy)" % name)


def _scoped_delete_instance_subtree(ctx: ProvisionContext, target: str) -> bool:
    """Delete a subtree that MUST live strictly inside the instance GameData,
    behind the EC-16 dev-install alias fence. Returns False (and logs) without
    deleting if either guard trips, so a misconfigured instanceDir can never
    rmtree into the read-only dev install."""
    import shutil
    gd_instance = os.path.join(ctx.instance_dir, "GameData")
    inst_norm = os.path.normcase(os.path.normpath(ctx.instance_dir))
    dev_norm = os.path.normcase(os.path.normpath(ctx.dev_install))
    alias = provlib.check_instance_dir_alias(inst_norm, dev_norm, ctx.instance_rel)
    if not alias.ok:
        log(ctx, "Error", "Repair",
            "EC-16 refuse scoped delete: instance aliases dev install (%s)" % alias.reason)
        return False
    # Strict containment: target must be nested UNDER instance GameData, never
    # equal to it and never outside it.
    strictly_inside = (provlib.is_path_within(target, gd_instance)
                       and not provlib.is_path_within(gd_instance, target))
    if not strictly_inside:
        log(ctx, "Error", "Repair",
            "refuse scoped delete of %s: not strictly inside instance GameData %s"
            % (target, gd_instance))
        return False
    if os.path.exists(target):
        try:
            shutil.rmtree(_long(target))
        except OSError as exc:
            log(ctx, "Warn", "Repair", "scoped delete failed %s: %s" % (target, exc))
            return False
    return True


# ---------------------------------------------------------------------------
# --remove: delete an extra slot copy (k >= 2) without following its junctions.
# --remove-finished-profile: the same for a profile's own instance (copy 1).
# ---------------------------------------------------------------------------


def _is_link_entry(path: str) -> bool:
    """True when ``path`` ITSELF is a symlink or a Windows reparse point
    (junction), from lstat alone. Unlike _is_reparse_point this never compares
    realpath with abspath, so a real directory under a linked umbrella path is
    not mistaken for a link."""
    import stat as _stat
    try:
        st = os.lstat(path)
    except OSError:
        return False
    if _stat.S_ISLNK(st.st_mode) or getattr(st, "st_reparse_tag", 0):
        return True
    isjunction = getattr(os.path, "isjunction", None)
    return bool(isjunction and isjunction(path))


def _unlink_reparse_point(path: str) -> None:
    """Remove a link / junction ITSELF, never its target. os.unlink removes a
    POSIX symlink and, on Windows, a file symlink; a directory junction or
    directory symlink on Windows needs os.rmdir, which removes only the link."""
    try:
        os.unlink(path)
    except OSError:
        os.rmdir(path)


def _find_reparse_points(root: str) -> List[str]:
    """Every link / junction under ``root``, found without descending into one
    (os.walk follows junctions on some Windows Pythons, so this walks by hand)."""
    found: List[str] = []
    stack = [root]
    while stack:
        cur = stack.pop()
        try:
            entries = list(os.scandir(cur))
        except OSError:
            continue
        for entry in entries:
            full = entry.path
            if _is_link_entry(full):
                found.append(full)
            elif entry.is_dir(follow_symlinks=False):
                stack.append(full)
    return sorted(found)


def _remove_instance_tree(ctx: ProvisionContext, root: str) -> bool:
    """Unlink every reparse point under ``root`` first, prove none remain, then
    delete the tree. Never deletes through a junction: the stock trees
    (StreamingAssets, GameData/Squad, GameData/SquadExpansion) are the DEV
    install's own folders."""
    import shutil
    links = _find_reparse_points(root)
    for link in links:
        if not _is_link_entry(link):
            abort(ctx, "Remove", "EC-16", "refuse: %s is no longer a link; nothing deleted past it" % link)
            return False
        try:
            _unlink_reparse_point(link)
        except OSError as exc:
            abort(ctx, "Remove", "EC-6", "could not unlink %s: %s" % (link, exc))
            return False
        log(ctx, "Info", "Remove", "unlinked %s (target untouched)" % link)
    left = _find_reparse_points(root)
    if left:
        abort(ctx, "Remove", "EC-16", "refuse tree delete: links remain after unlink: %s" % ", ".join(left))
        return False
    try:
        shutil.rmtree(_long(root))
    except OSError as exc:
        abort(ctx, "Remove", "EC-6", "tree delete of %s failed: %s" % (root, exc))
        return False
    log(ctx, "Info", "Remove", "deleted %s (links=%d)" % (root, len(links)))
    return True


def remove_copy(ctx: ProvisionContext, lister=None) -> int:
    """``--copy <k> --remove``: delete slot copy k >= 2 of the profile, or with
    ``--remove-finished-profile`` the profile's own instance.

    Takes the machine lock like a provision (a runner holding it may dispatch to
    this slot at any moment), refuses while the slot's own lock is live or a KSP
    runs from the dir, unlinks every junction / link before the tree delete.
    Logs to stdout only: the instance provision-log.txt is being deleted."""
    log(ctx, "Info", "Remove", "slot=%s copy=%d instance-dir=%s mode=%s"
        % (ctx.slot, ctx.copy, ctx.instance_dir, "dry-run" if ctx.dry_run else "live"))
    inst_norm = os.path.normcase(os.path.normpath(ctx.instance_dir))
    dev_norm = os.path.normcase(os.path.normpath(ctx.dev_install))
    alias = provlib.check_instance_dir_alias(inst_norm, dev_norm, ctx.instance_rel)
    if alias.ok and os.path.lexists(ctx.instance_dir):
        real = os.path.normcase(os.path.realpath(ctx.instance_dir))
        dev_real = os.path.normcase(os.path.realpath(ctx.dev_install))
        alias = provlib.check_instance_dir_alias(real, dev_real, ctx.instance_rel)
    is_link = _is_link_entry(ctx.instance_dir)
    finished = ctx.profile_name if getattr(ctx, "remove_finished", False) else None
    early = provlib.decide_copy_removal(ctx.copy, alias.ok, is_link, False, False, finished)
    if not early.ok:
        abort(ctx, "Remove",
              "EC-PRE" if early.reason in ("copy-1-never-removed", "profile-always-kept") else "EC-16",
              "refuse --remove of %s: %s" % (ctx.slot, early.reason))
        return _finish(ctx, 2)

    lock_path = machinelock.lock_path_for(ctx.umbrella_root)
    if ctx.dry_run:
        existing = machinelock.read_lock(lock_path)
        decision = provlib.acquire_lock(existing, os.getpid(), _now(), _pid_alive,
                                        lease_seconds=provlib.DEFAULT_LEASE_SECONDS)
        log(ctx, "Info", "Remove", "lock decision=%s (dry-run: not written)" % decision.reason)
        live_lease = leaseio.first_live_lease(ctx.umbrella_root, _now(), _pid_alive)
        if live_lease is not None:
            abort(ctx, "Remove", "EC-10", "a copy lease is live (%s)"
                  % leases.describe_lease(live_lease, _now()))
            return _finish(ctx, 2)
        if not decision.acquired:
            abort(ctx, "Remove", "EC-10", "machine locked by live %s" % machinelock.describe_holder(existing))
            return _finish(ctx, 2)
    else:
        acquired, reason, holder = leaseio.acquire_machine(
            lock_path, ctx.umbrella_root,
            payload_fn=lambda: {"pid": os.getpid(), "timestamp": _now(),
                                "worktree": WORKTREE_ROOT,
                                "selection": "provision-remove:%s" % ctx.slot,
                                "startedIso": _utcnow_iso()},
            now_fn=_now, pid_alive_fn=_pid_alive,
            lease_seconds=provlib.DEFAULT_LEASE_SECONDS,
            log_fn=lambda level, msg: log(ctx, level, "Remove", msg))
        log(ctx, "Info", "Remove", "lock decision=%s path=%s" % (reason, lock_path))
        if acquired is None:
            if reason == leaseio.REFUSED_SLOT_HELD:
                _refuse_on_live_slot_locks(ctx, "Remove")
                if ctx.aborted:
                    return _finish(ctx, 2)
            abort(ctx, "Remove", "EC-10", "machine locked by live %s" % machinelock.describe_holder(holder))
            return _finish(ctx, 2)
        ctx.lock_path = lock_path  # type: ignore[attr-defined]
        ctx.lock_acquired = True  # type: ignore[attr-defined]

    if not _refuse_on_live_slot_locks(ctx, "Remove", only_slot=ctx.slot):
        return _finish(ctx, 2)
    running = _ksp_running_in_dir(ctx.instance_dir, lister)
    decision = provlib.decide_copy_removal(ctx.copy, True, False, False, bool(running), finished)
    if not decision.ok:
        abort(ctx, "Remove", "EC-1", "refuse --remove of %s: KSP running from it (%s)"
              % (ctx.slot, ", ".join("pid=%s exe=%s" % (pid, exe or "unreadable") for pid, exe in running)))
        return _finish(ctx, 2)

    if not os.path.lexists(ctx.instance_dir):
        log(ctx, "Info", "Remove", "slot %s already absent; nothing to do" % ctx.slot)
        return _finish(ctx, 0)
    if ctx.dry_run:
        links = _find_reparse_points(ctx.instance_dir)
        log(ctx, "Info", "Remove", "would unlink %d links (%s) then delete %s"
            % (len(links), ", ".join(links) or "-", ctx.instance_dir))
        return _finish(ctx, 0)
    if not _remove_instance_tree(ctx, ctx.instance_dir):
        return _finish(ctx, 2)
    return _finish(ctx, 0)


def _repin_lease(ctx: ProvisionContext) -> None:
    """After a successful provision under ``--lease``: pin the lease to the DLL now
    deployed in the copy, so every later leased run admits exactly this build."""
    deployed = os.path.join(ctx.instance_dir, "GameData", "Parsek", "Plugins", "Parsek.dll")
    try:
        sha = sha256_file(deployed)
    except OSError as exc:
        log(ctx, "Warn", "Summary", "lease pin skipped: cannot hash %s (%s)" % (deployed, exc))
        return
    updated = leaseio.renew_if_ours(ctx.umbrella_root, str((ctx.lease or {}).get("token")),
                                    ctx.slot, _now(),
                                    pin=(sha, leases.DLL_SOURCE_PROVISION, _utcnow_iso()),
                                    holding_slot_lock=bool(getattr(ctx, "lock_acquired", False)))
    if updated is None:
        log(ctx, "Warn", "Summary", "lease pin NOT written: the lease of %s is no longer this "
                                    "worktree's" % ctx.slot)
        return
    log(ctx, "Info", "Summary", "lease pinned slot=%s dll=%s" % (ctx.slot, sha[:16]))


def _finish(ctx: ProvisionContext, code: int) -> int:
    if code == 0 and ctx.lease is not None and not ctx.without_parsek and not ctx.dry_run and not ctx.aborted \
            and not getattr(ctx, "remove", False):
        _repin_lease(ctx)
    # Release the instance lock this run acquired (live only). Only remove a lock
    # we own; a lock held by another live run was refused, not written, here.
    if getattr(ctx, "lock_acquired", False) and not ctx.dry_run:
        lock_path = getattr(ctx, "lock_path", None)
        if lock_path and os.path.isfile(lock_path):
            # Shared ownership-checked release: re-reads and deletes ONLY a lock
            # still carrying our pid. A provision that stalled long enough to be
            # reclaimed as stale must not remove the lock a different LIVE holder
            # now owns.
            machinelock.release(
                lock_path,
                log_fn=lambda level, msg: log(ctx, level, "Summary", msg))
    if ctx.aborted:
        log(ctx, "Error", "Summary", "ABORT: %s (exit=2)" % ctx.abort_reason)
        return 2
    if getattr(ctx, "remove", False):
        done = "remove plan complete" if ctx.dry_run else "removed"
    else:
        done = "dry-run plan complete" if ctx.dry_run else "provisioned"
    log(ctx, "Info", "Summary", "instance=%s slot=%s %s exit=%d"
        % (ctx.profile_name, ctx.slot, done, code))
    return code


def seed_artifact_cache(pins: Dict, umbrella_root: str, source_dirs: Sequence[str],
                        dry_run: bool = False) -> int:
    """Seed the shared artifact cache from existing zips (e.g. another worktree's
    ``harness/provision/.cache``), no network. Hashes every regular file directly in
    each source dir; ``provlib.plan_cache_seed`` keeps only files whose hash equals a
    pinned sha256, and each copy is re-hashed at its destination. An entry already
    present is re-hashed too and replaced when it does not match. Returns 0 when
    every pinned artifact ends up cached and verified, else 1."""
    ctx = ProvisionContext(profile_name="seed-cache", pins=pins, profile={},
                           umbrella_root=umbrella_root, dry_run=dry_run, repair=False,
                           parsek_dll_override=None)
    cache_dir = os.path.normpath(provlib.artifact_cache_dir(umbrella_root))
    candidates: Dict[str, str] = {}
    for src in source_dirs:
        if not os.path.isdir(src):
            log(ctx, "Warn", "Seed", "source dir missing: %s" % src)
            continue
        for name in sorted(os.listdir(src)):
            path = os.path.join(src, name)
            if os.path.isfile(path) and not os.path.islink(path):
                try:
                    candidates[path] = sha256_file(path)
                except OSError as exc:
                    log(ctx, "Warn", "Seed", "unreadable, skipped: %s (%s)" % (path, exc))
    if not dry_run and os.path.isdir(cache_dir):
        import time
        now = time.time()
        for name in sorted(os.listdir(cache_dir)):
            path = os.path.join(cache_dir, name)
            try:
                if os.path.isfile(path) and provlib.is_stale_cache_tmp(
                        name, now - os.path.getmtime(path)):
                    os.remove(path)
                    log(ctx, "Info", "Seed", "removed stale temp file %s" % path)
            except OSError as exc:
                log(ctx, "Warn", "Seed", "could not remove stale temp file %s: %s" % (path, exc))
    cached_keys = [n for n in (os.listdir(cache_dir) if os.path.isdir(cache_dir) else [])
                   if provlib.artifact_cache_key(n) == n]
    plan = provlib.plan_cache_seed(pins, candidates, cached_keys)
    copied = 0
    for entry in plan:
        dest = os.path.join(cache_dir, entry.sha256)
        if entry.action == "already-cached" and _hash_cache_entry(dest) == entry.sha256:
            log(ctx, "Info", "Seed", "%s already cached and verified %s" % (entry.comp, dest))
            continue
        if dry_run:
            log(ctx, "Info", "Seed", "%s would copy %s -> %s" % (entry.comp, entry.source, dest))
            continue
        with open(entry.source, "rb") as fh:
            data = fh.read()
        if sha256_bytes(data) != entry.sha256:
            log(ctx, "Warn", "Seed", "%s changed while seeding, skipped: %s" % (entry.comp, entry.source))
            continue
        _write_cache_entry(ctx, dest, data)
        if _hash_cache_entry(dest) == entry.sha256:
            copied += 1
            log(ctx, "Info", "Seed", "%s seeded from %s" % (entry.comp, entry.source))
        else:
            log(ctx, "Warn", "Seed", "%s seed did not verify at %s" % (entry.comp, dest))
    # The exit code reads the CACHE, not this run's copies: a pinned artifact seeded
    # earlier (and not among these candidates) still counts once it re-verifies.
    wanted = {provlib.artifact_cache_key(a.sha256) for a in provlib.pinned_release_artifacts(pins)}
    wanted.discard(None)
    cached_ok = sum(1 for k in wanted if _hash_cache_entry(os.path.join(cache_dir, k)) == k)
    log(ctx, "Info", "Seed", "cache=%s candidates=%d matched=%d copied=%d cached-verified=%d "
        "of %d pinned" % (cache_dir, len(candidates), len(plan), copied, cached_ok, len(wanted)))
    return 0 if cached_ok == len(wanted) else 1


def validate_copy_args(profile: str, copy: int, remove: bool, repair: bool) -> Optional[str]:
    """CLI error text for a bad --copy / --remove combination, or None."""
    if copy != 1:
        try:
            slots.slot_name(profile, copy)
        except slots.SlotError as exc:
            return "--copy %s: %s" % (copy, exc)
    if remove:
        if copy < 2:
            return "--remove needs --copy K >= 2 (copy 1 is the profile's own instance and is never removed)"
        if repair:
            return "--remove and --repair are exclusive"
    return None


def main(argv: Optional[List[str]] = None) -> int:
    p = argparse.ArgumentParser(description="M-A6 automation-stack provisioner")
    p.add_argument("--profile", help="profile name under profiles/ (e.g. stock-minimal); "
                   "required unless --seed-cache-from or --check-leftovers is given")
    p.add_argument("--seed-cache-from", action="append", metavar="DIR",
                   help="seed the shared artifact cache (<umbrella>/%s) from the zips in DIR "
                   "(repeatable; only files whose sha256 matches a pin are taken) and exit; "
                   "no network, no instance touched" % provlib.ARTIFACT_CACHE_RELDIR)
    p.add_argument("--repair", action="store_true", help="re-install any drifted component then re-verify")
    p.add_argument("--dry-run", action="store_true",
                   help="print the action plan + drift; no network, downloads, builds, or writes outside harness/")
    p.add_argument("--parsek-dll", help="explicit path to the Parsek.dll to deploy (else the current worktree bin/Debug)")
    p.add_argument("--krpc-src", help="explicit path to a kRPC git clone for BUILD-TT/PIN "
                   "(else a module-owned shallow clone under harness/provision/.cache/krpc-src)")
    p.add_argument("--umbrella-root", help="override the umbrella root (default: parent of this worktree)")
    p.add_argument("--lease", action="store_true",
                   help="provision this worktree's leased copy (tools/ksp_lease.py claim): "
                   "takes that copy's slot lock instead of the machine lock, so another "
                   "thread's leased copy keeps flying; re-pins the lease to the deployed DLL")
    p.add_argument("--copy", type=int, default=None, metavar="K",
                   help="slot copy to provision (default 1 = the profile's own instanceDir); "
                   "K >= 2 provisions automation/<profile>-<K> with that slot's kRPC ports "
                   "(harness/lib/slots.py)")
    p.add_argument("--remove", action="store_true",
                   help="with --copy K >= 2: delete that copy (refused for copy 1, while its slot "
                   "lock is live, or while a KSP runs from it); junctions are unlinked, never followed")
    p.add_argument("--without-parsek", action="store_true",
                   help="with --lease: take Parsek out of the leased copy, for a check of what a KSP "
                   "without the mod does (tools/save_without_parsek.py). No lane is admitted to it "
                   "until a plain --lease provision puts Parsek back")
    p.add_argument("--remove-finished-profile", action="store_true",
                   help="delete the profile's OWN instance; only for the owner's cleanup command, "
                   "never for a test session. Same guards as --remove; refused for %s"
                   % ", ".join(sorted(provlib.ALWAYS_KEPT_PROFILES)))
    p.add_argument("--check-leftovers", action="store_true",
                   help="list the mods each copy under automation/ holds that its profile does not "
                   "name (all copies, or --profile's) and exit; reads only, takes no lock")
    args = p.parse_args(argv)
    if args.without_parsek and (not args.lease or args.repair or args.remove or args.parsek_dll):
        p.error("--without-parsek goes with --lease alone")

    if args.check_leftovers:
        return check_leftovers(
            args.umbrella_root or os.path.abspath(os.path.join(WORKTREE_ROOT, "..")),
            load_toml(PINS_PATH), PROFILES_DIR, args.profile)
    if args.seed_cache_from:
        umbrella = args.umbrella_root or os.path.abspath(os.path.join(WORKTREE_ROOT, ".."))
        return seed_artifact_cache(load_toml(PINS_PATH), umbrella, args.seed_cache_from,
                                   dry_run=args.dry_run)
    if not args.profile:
        p.error("--profile is required (unless --seed-cache-from is given)")
    umbrella = args.umbrella_root or os.path.abspath(os.path.join(WORKTREE_ROOT, ".."))
    if args.remove_finished_profile and (args.lease or args.repair or args.remove
                                         or args.copy is not None):
        p.error("--remove-finished-profile goes with --profile and --dry-run only")
    lease = None
    if args.lease:
        if args.remove:
            p.error("--lease and --remove are exclusive (removing a copy needs the machine)")
        decision, lease = leaseio.resolve(WORKTREE_ROOT, umbrella, _now())
        if not decision.ok:
            print("[Provision][Error][Preflight] EC-10 copy lease not usable (%s): %s"
                  % (decision.reason, decision.detail))
            return 2
        lease_profile, lease_copy = slots.parse_slot_name(decision.slot)
        if lease_profile != args.profile:
            p.error("the leased copy %s is profile %s, not %s"
                    % (decision.slot, lease_profile, args.profile))
        if args.copy is not None and args.copy != lease_copy:
            p.error("the leased copy is %s (copy %d), not copy %d"
                    % (decision.slot, lease_copy, args.copy))
        args.copy = lease_copy
    if args.copy is None:
        args.copy = 1
    copy_error = validate_copy_args(args.profile, args.copy, args.remove, args.repair)
    if copy_error:
        p.error(copy_error)
    profile_path = os.path.join(PROFILES_DIR, "%s.toml" % args.profile)
    if not os.path.isfile(profile_path):
        print("[Provision][Error][Preflight] profile not found: %s" % profile_path)
        return 2
    pins = load_toml(PINS_PATH)
    profile = load_toml(profile_path)
    profile_error = provlib.validate_base_install_profile(profile)
    if profile_error:
        print("[Provision][Error][Preflight] profile %s invalid: %s" % (args.profile, profile_error))
        return 2

    ctx = ProvisionContext(
        profile_name=args.profile,
        pins=pins,
        profile=profile,
        umbrella_root=umbrella,
        dry_run=args.dry_run,
        repair=args.repair,
        parsek_dll_override=args.parsek_dll,
        krpc_src_override=args.krpc_src,
        copy=args.copy,
        lease=lease,
        without_parsek=args.without_parsek,
    )
    if args.remove or args.remove_finished_profile:
        ctx.remove = True  # type: ignore[attr-defined]
        ctx.remove_finished = args.remove_finished_profile  # type: ignore[attr-defined]
        return remove_copy(ctx)
    return run(ctx)


if __name__ == "__main__":
    sys.exit(main())
