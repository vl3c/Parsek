#!/usr/bin/env python3
"""List, and only when told delete, the bulky files of old test flights.

What may go and what always stays is decided in ``lib/resultstrim.py`` (read its header).
In short: saves and pictures of flights older than 3 days (14 when the flight did not pass)
that the results archive holds and no document cites. Pictures of red and yellow parts stay.

    python tools/trim_results.py                      # list this worktree's results dir
    python tools/trim_results.py --from <results-dir> # another one (repeatable)
    python tools/trim_results.py --salvage            # every logs/worktree-salvage one
    python tools/trim_results.py --delete             # list, ask for a typed yes, delete

run.py calls ``auto_trim`` after a selection, for its OWN worktree only, and only while
``<umbrella>/automation/results-trim.txt`` holds the word ``on``. Without that file it
does nothing.
"""

from __future__ import annotations

import argparse
import gzip
import json
import os
import shutil
import subprocess
import sys
import time
import zlib
from concurrent.futures import ThreadPoolExecutor
from dataclasses import dataclass, field
from typing import Dict, List, Optional, Sequence, Set, Tuple

_HERE = os.path.dirname(os.path.abspath(__file__))
_HARNESS_DIR = os.path.dirname(_HERE)
_WORKTREE = os.path.dirname(_HARNESS_DIR)
_LIB_DIR = os.path.join(_HARNESS_DIR, "lib")
if _LIB_DIR not in sys.path:
    sys.path.insert(0, _LIB_DIR)

import hlib  # noqa: E402
import partparity as pp  # noqa: E402
import resultstrim as rt  # noqa: E402

LAST_FILE = ".trim-last"
LOG_FILE = "trim-log.jsonl"
# Tracked text that can cite a run. harness/coverage is left out: duration.json lists the
# run ids of every lane's timings, which is data and not a citation.
GIT_PATHS = ("docs", "harness", "scripts", "Source", "CHANGELOG.md", ":!harness/coverage")
# Umbrella folders (outside git) with notes and evidence, and how deep to read them.
UMBRELLA_TEXT = (("docs", 6), ("logs/flights", 3), ("logs/for-threads", 3))
TEXT_SUFFIXES = (".md", ".txt", ".tsv", ".csv", ".json", ".html")
NOTE_SUFFIXES = TEXT_SUFFIXES + (".toml", ".py", ".cs", ".ps1", ".sh", ".yml")
TEXT_MAX_BYTES = 5 * 1024 * 1024
GIT_TIMEOUT_SECONDS = 120


class CitationError(Exception):
    """The citations could not be read in full, so nothing may be trimmed."""


def _is_link(path: str) -> bool:
    return os.path.islink(path) or getattr(os.path, "isjunction", lambda _p: False)(path)


def _read_json(path: str):
    try:
        with open(path, "r", encoding="utf-8") as fh:
            return json.load(fh)
    except (OSError, ValueError):
        return None


def _git(worktree: str, *args: str, ok: Tuple[int, ...] = (0,)) -> str:
    try:
        proc = subprocess.run(["git", "-C", worktree, *args], capture_output=True,
                              text=True, encoding="utf-8", errors="replace",
                              timeout=GIT_TIMEOUT_SECONDS)
    except (OSError, subprocess.SubprocessError) as exc:
        raise CitationError("git %s: %s" % (args[0], type(exc).__name__))
    if proc.returncode not in ok:
        raise CitationError("git %s: exit %d" % (args[0], proc.returncode))
    return proc.stdout or ""


def _text_stamps(root: str, depth: int) -> Set[str]:
    """Stamps in the names and the small text files below ``root``."""
    out: Set[str] = set()
    stack = [(root, 0)]
    while stack:
        path, level = stack.pop()
        try:
            with os.scandir(path) as it:
                entries = list(it)
        except OSError as exc:
            raise CitationError("cannot list %s: %s" % (path, type(exc).__name__))
        for e in entries:
            out |= rt.citation_stamps(e.name)
            if e.is_dir(follow_symlinks=False):
                if level + 1 < depth and not _is_link(e.path):
                    stack.append((e.path, level + 1))
            elif e.name.lower().endswith(TEXT_SUFFIXES):
                try:
                    if e.stat().st_size > TEXT_MAX_BYTES:
                        continue
                    with open(e.path, "r", encoding="utf-8", errors="replace") as fh:
                        out |= rt.citation_stamps(fh.read())
                except OSError as exc:
                    raise CitationError("cannot read %s: %s" % (e.path, type(exc).__name__))
    return out


def _uncommitted_stamps(worktree: str) -> Set[str]:
    """Stamps in the changed and untracked text files of one worktree."""
    if not os.path.isdir(worktree):
        return set()      # listed by git, but its folder is gone
    out: Set[str] = set()
    for rel in set(_git(worktree, "ls-files", "-z", "-m", "-o", "--exclude-standard", "--",
                        *GIT_PATHS).split("\0")):
        path = os.path.join(worktree, rel)
        if not rel.lower().endswith(NOTE_SUFFIXES) or not os.path.isfile(path):
            continue
        try:
            if os.path.getsize(path) <= TEXT_MAX_BYTES:
                with open(path, "r", encoding="utf-8", errors="replace") as fh:
                    out |= rt.citation_stamps(fh.read())
        except OSError as exc:
            raise CitationError("cannot read %s: %s" % (path, type(exc).__name__))
    return out


def committed_saves(worktree: str) -> Set[str]:
    """Names below ``harness/fixtures/saves`` on main, on multiplayer and at this worktree's
    head. Raises ``CitationError``."""
    out: Set[str] = set()
    for rev in ["HEAD"] + _git(worktree, "for-each-ref", "--format=%(objectname)",
                               "refs/remotes/origin/main",
                               "refs/remotes/origin/multiplayer").split():
        out |= {line.rsplit("/", 1)[-1] for line in
                _git(worktree, "ls-tree", "--name-only", rev, "--", ":/harness/fixtures/saves/"
                     ).splitlines()}
    return out


def collect_citations(worktree: str, umbrella_root: str) -> Set[str]:
    """Every run minute cited by main, by the head or an uncommitted file of any
    worktree on this PC or by the umbrella's notes. Raises ``CitationError``."""
    listed = _git(worktree, "worktree", "list", "--porcelain").splitlines()
    heads = {line.split()[1] for line in listed
             if line.startswith("HEAD ") and set(line.split()[1]) != {"0"}}
    paths = [line[len("worktree "):] for line in listed if line.startswith("worktree ")]
    refs = _git(worktree, "for-each-ref", "--format=%(objectname)",
                "refs/remotes/origin/main", "refs/remotes/origin/multiplayer").split()
    if not refs:
        raise CitationError("no origin/main in this repository")
    out: Set[str] = set()
    revs = sorted(heads | set(refs))
    # Exit 1 is "no match". Batches keep the Windows command line short.
    for i in range(0, len(revs), 20):
        out |= rt.citation_stamps(_git(worktree, "grep", "-hoE", rt.CITATION_GREP,
                                       *revs[i:i + 20], "--", *GIT_PATHS, ok=(0, 1)))
    with ThreadPoolExecutor(max_workers=4) as pool:
        for stamps in pool.map(_uncommitted_stamps, paths):
            out |= stamps
    for rel, depth in UMBRELLA_TEXT:
        path = os.path.join(umbrella_root, *rel.split("/"))
        if os.path.isdir(path):
            out |= _text_stamps(path, depth)
    return out


def _tree_facts(path: str) -> Tuple[int, float]:
    """``(bytes, newest write)`` of a tree; raises OSError when it cannot be read."""
    total, newest, stack = 0, os.path.getmtime(path), [path]
    while stack:
        with os.scandir(stack.pop()) as it:
            for e in it:
                st = e.stat(follow_symlinks=False)
                newest = max(newest, st.st_mtime)
                if e.is_dir(follow_symlinks=False):
                    if not _is_link(e.path):
                        stack.append(e.path)
                else:
                    total += st.st_size
    return total, newest


@dataclass
class Item:
    run_id: str
    path: str            # absolute; a whole dir (a save) or one file
    bytes: int
    is_dir: bool


@dataclass
class Plan:
    results_dir: str
    umbrella_root: str
    items: List[Item] = field(default_factory=list)
    kept: Dict[str, List[int]] = field(default_factory=dict)   # reason -> [runs, bytes]

    @property
    def bytes(self) -> int:
        return sum(i.bytes for i in self.items)


def _log_archived(results_dir: str, archive_root: str, run_id: str) -> bool:
    """The archive holds this run's KSP.log whole: its manifest records the source size."""
    adir = os.path.join(archive_root, run_id)
    manifest = _read_json(os.path.join(adir, hlib.RESULTS_ARCHIVE_MANIFEST_NAME))
    rows = manifest.get("files") if isinstance(manifest, dict) else None
    try:
        size = os.path.getsize(os.path.join(results_dir, run_id + "_shots", "KSP.log"))
        gz = os.path.getsize(os.path.join(adir, hlib.RESULTS_ARCHIVE_KSP_LOG_NAME))
    except OSError:
        return False
    return any(isinstance(r, dict) and r.get("name") == hlib.RESULTS_ARCHIVE_KSP_LOG_NAME
               and r.get("bytes") == gz and r.get("sourceBytes") == size for r in rows or ())


def results_dir_problem(results_dir: str, umbrella_root: str) -> Optional[str]:
    """Why nothing below ``results_dir`` may be trimmed, None when it may: it must be a
    ``harness/results`` folder inside the umbrella, reached through no link."""
    path = os.path.normcase(os.path.abspath(results_dir))
    root = os.path.normcase(os.path.realpath(umbrella_root))
    if not path.endswith(os.path.join(os.sep + "harness", "results")):
        return "not a harness results folder"
    real = os.path.normcase(os.path.realpath(results_dir))
    if not real.startswith(root.rstrip(os.sep) + os.sep):
        return "outside the Parsek folder"
    # The umbrella itself may be reached by another spelling; below it nothing may be a link.
    named = os.path.normcase(os.path.abspath(umbrella_root))
    if real != os.path.join(root, os.path.relpath(path, named if path.startswith(named)
                                                  else root)):
        return "reached through a link"
    return None


def _spec_text(results_dir: str, scenario: Optional[str]) -> Optional[str]:
    """The run's scenario spec: from the worktree that holds the results, or from this one
    when only the results are left of it (``--salvage``)."""
    specs = os.path.join(os.path.dirname(results_dir), "scenarios")
    if not os.path.isdir(specs):
        specs = os.path.join(_HARNESS_DIR, "scenarios")
    try:
        with open(os.path.join(specs, "%s.toml" % scenario), "r", encoding="utf-8") as fh:
            return fh.read()
    except (OSError, UnicodeDecodeError):
        return None


def _harness_log(archive_root: str, run_id: str) -> Optional[str]:
    """The run's archived harness log; None when missing or unreadable."""
    adir = os.path.join(archive_root, run_id)
    try:
        text = ""
        for name in sorted(os.listdir(adir)):
            if name.endswith("_harness.log.gz"):
                with gzip.open(os.path.join(adir, name), "rt", encoding="utf-8",
                               errors="replace") as fh:
                    text += fh.read()
        return text or None
    except (OSError, EOFError, zlib.error):
        return None


class Citations:
    """What only git and the documents know, each read once and only when an old enough run
    needs it (most runs are recent): the cited minutes (call it) and ``saves()``."""

    def __init__(self, worktree: str, umbrella_root: str):
        self._where = (worktree, umbrella_root)
        self._stamps: Optional[Set[str]] = None
        self._saves: Optional[Set[str]] = None

    def saves(self) -> Set[str]:
        if self._saves is None:
            self._saves = committed_saves(self._where[0])
        return self._saves

    def __call__(self) -> Set[str]:
        if self._stamps is None:
            self._stamps = collect_citations(*self._where)
        return self._stamps


def build_plan(results_dir: str, umbrella_root: str, citations: "Citations",
               now: float, keep_days: float = rt.KEEP_DAYS) -> Plan:
    """What would go from one results dir. Reads only. Raises ``CitationError``, and
    ``ValueError`` for a folder that may not be trimmed (``results_dir_problem``)."""
    problem = results_dir_problem(results_dir, umbrella_root)
    if problem:
        raise ValueError("%s: %s" % (results_dir, problem))
    archive_root = os.path.join(umbrella_root, *hlib.RESULTS_ARCHIVE_RELPATH)
    plan = Plan(results_dir, umbrella_root)
    runs: Dict[str, List[Tuple[str, str]]] = {}
    names = set(os.listdir(results_dir))
    for name in sorted(names):
        parts = rt.split_bulky_dir(name)
        path = os.path.join(results_dir, name)
        if parts and os.path.isdir(path) and not _is_link(path):
            runs.setdefault(parts[0], []).append((name, parts[1]))

    sweeps: Dict[str, Optional[pp.SweepPictures]] = {}
    flagged: Set[str] = set()
    # Every sweep dir counts here, whatever its name: a flag nobody read is a red part lost.
    for name in sorted(names):
        sweep_dir = os.path.join(results_dir, name)
        if not name.endswith(hlib.PARTPARITY_RESULTS_DIR_SUFFIX) or not os.path.isdir(sweep_dir):
            continue
        for label in sorted(os.listdir(sweep_dir)):
            label_dir = os.path.join(sweep_dir, label)
            if os.path.isdir(label_dir):
                v = pp.read_sweep_pictures(_read_json(os.path.join(label_dir, pp.VERDICTS_FILE)))
                sweeps[label_dir] = v
                if v is not None:
                    flagged |= v.flagged_parts
    flags_known = all(v is not None for v in sweeps.values())

    for run_id, dirs in runs.items():
        total, newest = 0, 0.0
        sizes: Dict[str, int] = {}
        try:
            for name, _kind in dirs:
                sizes[name], when = _tree_facts(os.path.join(results_dir, name))
                total, newest = total + sizes[name], max(newest, when)
        except OSError:
            newest = now     # unreadable: treated as in use
        archived = _read_json(os.path.join(archive_root, run_id, run_id + ".json"))
        ok = isinstance(archived, dict) and archived.get("runId") == run_id
        facts = rt.RunFacts(run_id, newest, ok, archived.get("verdict") if ok else None,
                            run_id + rt.KEEP_MARKER_SUFFIX in names)
        reason = rt.decide_run(facts, (), now, keep_days)
        if reason == rt.REASON_OK and not rt.flew_committed_saves(
                _harness_log(archive_root, run_id),
                _spec_text(results_dir, rt.run_scenario(run_id)), citations.saves()):
            reason = rt.REASON_PRIVATE
        if reason == rt.REASON_OK:
            reason = rt.decide_run(facts, citations(), now, keep_days)
        before = plan.bytes
        if reason == rt.REASON_OK:
            for name, kind in dirs:
                path = os.path.join(results_dir, name)
                if kind == "save":
                    plan.items.append(Item(run_id, path, sizes[name], True))
                    continue
                if kind == "shots":
                    chosen = [(path, f) for f in rt.select_shots_files(
                        run_id, os.listdir(path), _log_archived(results_dir, archive_root, run_id))]
                else:
                    chosen = [(d, f) for d, v in sweeps.items()
                              if flags_known and os.path.dirname(d) == path
                              for f in pp.select_green_pictures(os.listdir(d), v, flagged)]
                for d, f in chosen:
                    p = os.path.join(d, f)
                    plan.items.append(Item(run_id, p, os.path.getsize(p), False))
        kept = total - (plan.bytes - before)
        if kept > 0:
            row = plan.kept.setdefault(
                "never trimmed (red, yellow, other files)" if reason == rt.REASON_OK else reason,
                [0, 0])
            row[0] += 1
            row[1] += kept
    return plan


def apply_plan(plan: Plan, now: float, keep_days: float = rt.KEEP_DAYS) -> Tuple[int, int, int]:
    """Delete the plan's items; ``(items, bytes, failed)``. Each is checked again right
    before: in this results dir, which is inside the umbrella, reached through no link and
    unchanged since the cut."""
    root = os.path.realpath(plan.results_dir)
    cutoff = now - keep_days * 86400.0
    done, freed, failed = 0, 0, 0
    per_run: Dict[str, List[int]] = {}
    for item in plan.items:
        try:
            if results_dir_problem(plan.results_dir, plan.umbrella_root):
                raise OSError("outside the Parsek folder")
            rel = os.path.relpath(os.path.realpath(item.path), root)
            top = rt.split_bulky_dir(rel.split(os.sep)[0])
            if rel.startswith("..") or os.path.isabs(rel) or top is None \
                    or top[0] != item.run_id or _is_link(item.path) \
                    or rel != os.path.relpath(item.path, plan.results_dir):
                raise OSError("outside the results dir")
            size, newest = (_tree_facts(item.path) if item.is_dir else
                            (os.path.getsize(item.path), os.path.getmtime(item.path)))
            if size != item.bytes or newest > cutoff:
                raise OSError("changed since the plan")
            if top[1] == "partparity":
                # First, so no viewer site is built from a half-thinned sweep.
                with open(os.path.join(os.path.dirname(item.path), pp.THINNED_MARKER), "w",
                          encoding="utf-8") as fh:
                    fh.write("The pictures of green parts were removed by tools/trim_results.py.\n")
            if item.is_dir:
                shutil.rmtree(item.path)
            else:
                os.remove(item.path)
        except (OSError, ValueError):   # ValueError: relpath across two drives
            failed += 1
            continue
        done, freed = done + 1, freed + item.bytes
        row = per_run.setdefault(item.run_id, [0, 0])
        row[0] += 1
        row[1] += item.bytes
    if per_run:
        stamp = time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime(now))
        with open(os.path.join(plan.results_dir, LOG_FILE), "a", encoding="utf-8",
                  newline="\n") as fh:
            for run_id, (n, size) in sorted(per_run.items()):
                fh.write(json.dumps({"trimmedUtc": stamp, "runId": run_id, "items": n,
                                     "bytes": size}, sort_keys=True) + "\n")
    return done, freed, failed


def auto_trim(results_dir: str, umbrella_root: str, logger, worktree: str = _WORKTREE,
              now: Optional[float] = None) -> Optional[Tuple[int, int, int]]:
    """run.py's call after a selection. None when it did nothing. Never raises."""
    try:
        now = time.time() if now is None else now
        try:
            with open(os.path.join(umbrella_root, *rt.SWITCH_RELPATH), "r",
                      encoding="utf-8-sig") as fh:
                text: Optional[str] = fh.read(64)
        except (OSError, UnicodeDecodeError):
            text = None
        if not rt.switch_is_on(text):
            logger.verbose("Trim", "old-result trim is off (%s)" % "/".join(rt.SWITCH_RELPATH))
            return None
        if not os.path.isdir(results_dir):
            return None
        problem = results_dir_problem(results_dir, umbrella_root)
        if problem:
            logger.warn("Trim", "old-result trim refused: %s dir=%s" % (problem, results_dir))
            return None
        last = os.path.join(results_dir, LAST_FILE)
        if not rt.auto_due(os.path.getmtime(last) if os.path.isfile(last) else None, now):
            logger.verbose("Trim", "old-result trim not due yet")
            return None
        with open(last, "w", encoding="utf-8") as fh:
            fh.write("%d\n" % now)
        os.utime(last, (now, now))
        plan = build_plan(results_dir, umbrella_root,
                          Citations(worktree, umbrella_root), now)
        done, freed, failed = apply_plan(plan, now)
        logger.info("Trim", "old-result trim items=%d bytes=%d failed=%d dir=%s"
                    % (done, freed, failed, results_dir))
        return done, freed, failed
    except Exception as exc:  # noqa: BLE001 - verdict-neutral by contract
        logger.warn("Trim", "old-result trim stopped (%s: %s); verdict unaffected"
                    % (type(exc).__name__, exc))
        return None


def salvage_results_dirs(umbrella_root: str) -> List[str]:
    """``logs/worktree-salvage/[<date>/]<worktree>/harness/results``."""
    root = os.path.join(umbrella_root, "logs", "worktree-salvage")
    out = []
    for a in sorted(os.listdir(root)) if os.path.isdir(root) else ():
        base = os.path.join(root, a)
        subs = [base] + ([os.path.join(base, b) for b in sorted(os.listdir(base))]
                         if os.path.isdir(base) else [])
        out += [r for r in (os.path.join(s, "harness", "results") for s in subs)
                if os.path.isdir(r)]
    return out


def main(argv: Optional[Sequence[str]] = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__,
                                 formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--from", dest="dirs", action="append", default=[], metavar="DIR")
    ap.add_argument("--salvage", action="store_true")
    ap.add_argument("--umbrella-root", default=os.path.dirname(_WORKTREE))
    ap.add_argument("--days", type=float, default=rt.KEEP_DAYS,
                    help="keep flights this recent whole (default and least: %d)" % rt.KEEP_DAYS)
    ap.add_argument("--verbose", action="store_true", help="print every item")
    ap.add_argument("--delete", action="store_true", help="delete after a typed yes")
    args = ap.parse_args(argv)
    if not args.days >= rt.KEEP_DAYS:   # also refuses nan
        ap.error("--days: at least %d" % rt.KEEP_DAYS)
    dirs = [os.path.abspath(d) for d in args.dirs]
    if args.salvage:
        dirs += salvage_results_dirs(args.umbrella_root)
    if not dirs:
        dirs = [os.path.join(_HARNESS_DIR, "results")]
    now = time.time()
    citations = Citations(_WORKTREE, args.umbrella_root)
    try:
        plans = [build_plan(d, args.umbrella_root, citations, now, args.days)
                 for d in dirs if os.path.isdir(d)]
    except CitationError as exc:
        print("STOPPED: could not read every document that may cite a flight (%s)" % exc)
        return 2
    except ValueError as exc:
        print("STOPPED: %s" % exc)
        return 2
    for p in plans:
        print("%8.2f GB  %5d items  %s" % (p.bytes / 2**30, len(p.items), p.results_dir))
        for reason, (n, size) in sorted(p.kept.items()):
            print("             stays: %-42s %5d runs %8.2f GB" % (reason, n, size / 2**30))
        if args.verbose:
            for i in p.items:
                print("             %10d  %s" % (i.bytes, os.path.relpath(i.path, p.results_dir)))
    total = sum(p.bytes for p in plans)
    print("TOTAL %.2f GB" % (total / 2**30))
    if not args.delete or not total:
        print("List only, nothing deleted.")
        return 0
    if input("Type yes to delete these files, anything else stops: ").strip() != "yes":
        print("Stopped, nothing deleted.")
        return 0
    failed = 0
    for p in plans:
        done, freed, bad = apply_plan(p, now, args.days)
        failed += bad
        print("deleted %d items, %.2f GB, %d kept: %s" % (done, freed / 2**30, bad, p.results_dir))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
