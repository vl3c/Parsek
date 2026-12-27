#!/usr/bin/env python3
"""Regenerate, view and inventory the part ghost parity pictures: the module's one command.

    cd harness && python tools/parity_regen.py plan  [--profile P] [--ids A,B] [--armed-only]
    cd harness && python tools/parity_regen.py run   [--profile P] [--ids A,B] [--armed-only]
                                                     [--slots N] [--provision] [--dry-run]
    cd harness && python tools/parity_regen.py view  [--profile P] [--results DIR] [--all-worktrees]
    cd harness && python tools/parity_regen.py media [--verbose]

``plan`` lists every committed part parity lane (tag ``part-parity``) by install profile:
armed or report-only, the estimated wall time (last measured wall in
``coverage/duration.json``, else the spec budget) and what each sweep label regenerates.

``run`` flies them through the EXISTING runners, one profile at a time: optionally
``provision/provision.py --profile P`` (and ``--copy K`` for every extra slot) first, then
``tools/parallel_runner.py run --name parity-<profile>-<stamp> --ids <lanes> --slots N``.
After each profile it does what ``view`` does. A held machine lock or a live copy lease makes
the runner refuse (exit 3); nothing here bypasses that.

``view`` rebuilds one viewer site per profile at the fixed path
``<umbrella>/logs/partparity/current/<profile>/`` from the newest harvested sweep of every
label (``results/<runId>_partparity/<label>/``, the lane that owns the label, a complete sweep
first), images copied so the site stands alone, and runs ``part_parity_baseline.py check`` on
every armed label. A short summary per profile is printed.

``media`` is READ-ONLY: bytes of parity media per location (harvested sweeps in every
worktree's ``harness/results``, picture-lane shots, viewer sites, leftovers in KSP installs,
the results archive, the P9 picture store on git branch ``p9-y-flights``), which lane
regenerates each and whether it is safe to delete. There is no delete command (owner,
2026-12-11); ``harness/partparity/README.md`` says what may go and what must stay.

Pure decisions: ``lib/parityregen.py`` (cells ``lib/test_parityregen.py``). Stdlib only.
"""

from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
import tomllib
from datetime import datetime, timezone
from typing import Dict, List, Optional, Sequence, Tuple

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.abspath(os.path.join(HERE, ".."))
WORKTREE_ROOT = os.path.abspath(os.path.join(HARNESS_ROOT, ".."))
DEFAULT_UMBRELLA = os.path.abspath(os.path.join(WORKTREE_ROOT, ".."))
LIB_DIR = os.path.join(HARNESS_ROOT, "lib")
if LIB_DIR not in sys.path:
    sys.path.insert(0, LIB_DIR)

import parityregen as pr  # noqa: E402
import partparity as pp  # noqa: E402

SCENARIOS_DIR = os.path.join(HARNESS_ROOT, "scenarios")
DURATIONS_FILE = os.path.join(HARNESS_ROOT, "coverage", "duration.json")
RESULTS_DIR = os.path.join(HARNESS_ROOT, "results")


# ---------------------------------------------------------------------------
# Reads
# ---------------------------------------------------------------------------

def load_lanes() -> List[pr.ParityLane]:
    specs = []
    for name in sorted(os.listdir(SCENARIOS_DIR)):
        if not name.endswith(".toml"):
            continue
        try:
            with open(os.path.join(SCENARIOS_DIR, name), "rb") as fh:
                specs.append((name, tomllib.load(fh)))
        except (OSError, tomllib.TOMLDecodeError) as exc:
            print("parity_regen: skipped unreadable spec %s: %s" % (name, exc), file=sys.stderr)
    durations = None
    try:
        with open(DURATIONS_FILE, encoding="utf-8") as fh:
            durations = json.load(fh)
    except (OSError, ValueError):
        pass
    return pr.parity_lanes(specs, durations)


def _listdir(path: str) -> List[str]:
    try:
        return sorted(os.listdir(path))
    except OSError:
        return []


def results_roots(umbrella: str, extra: Sequence[str], all_worktrees: bool) -> List[str]:
    roots = [RESULTS_DIR]
    if all_worktrees:
        for name in _listdir(umbrella):
            cand = os.path.join(umbrella, name, "harness", "results")
            if os.path.isdir(cand):
                roots.append(cand)
    roots += [os.path.abspath(d) for d in extra]
    out = []
    for r in roots:
        r = os.path.abspath(r)
        if r not in out and os.path.isdir(r):
            out.append(r)
    return out


def read_json(path: str) -> Optional[dict]:
    try:
        with open(path, encoding="utf-8") as fh:
            return json.load(fh)
    except (OSError, ValueError):
        return None


def read_manifest(path: str) -> Optional[dict]:
    try:
        with open(os.path.join(path, pr.MANIFEST_FILE), encoding="utf-8") as fh:
            return json.load(fh)
    except (OSError, ValueError):
        return None


def sweep_candidates(roots: Sequence[str]) -> List[pr.SweepCandidate]:
    out = []
    for root in roots:
        for name in _listdir(root):
            run = pr.parse_partparity_dir(name)
            if run is None:
                continue
            run_dir = os.path.join(root, name)
            for label in _listdir(run_dir):
                path = os.path.join(run_dir, label)
                if not os.path.isfile(os.path.join(path, pr.MANIFEST_FILE)):
                    continue
                if os.path.isfile(os.path.join(path, pp.THINNED_MARKER)):
                    continue   # its green pictures are gone: a site from it would lose them
                out.append(pr.SweepCandidate(run, label, path,
                                             pr.manifest_complete(read_manifest(path))))
    return out


def walk_files(path: str) -> List[Tuple[str, int]]:
    files = []
    for dirpath, _dirs, names in os.walk(path):
        for n in names:
            try:
                files.append((n, os.path.getsize(os.path.join(dirpath, n))))
            except OSError:
                pass
    return files


# ---------------------------------------------------------------------------
# Commands
# ---------------------------------------------------------------------------

def _select(args, lanes: List[pr.ParityLane], sweeps_only: bool = False) -> List[pr.ParityLane]:
    ids = [i.strip() for i in (args.ids or "").split(",") if i.strip()]
    chosen, errors = pr.select_lanes(lanes, args.profile or [], ids, args.armed_only, sweeps_only)
    for e in errors:
        print("parity_regen: %s" % e, file=sys.stderr)
    if errors:
        raise SystemExit(2)
    return chosen


def cmd_plan(args) -> int:
    lanes = _select(args, load_lanes())
    for line in pr.plan_lines(lanes):
        print(line)
    print("regenerate: python tools/parity_regen.py run%s  (then: view, media)"
          % ("" if not args.profile else " " + " ".join("--profile " + p for p in args.profile)))
    return 0


def _run_capture(argv: List[str]) -> Tuple[int, str]:
    proc = subprocess.run(argv, cwd=HARNESS_ROOT, stdout=subprocess.PIPE,
                          stderr=subprocess.STDOUT, text=True)
    return proc.returncode, proc.stdout or ""


def build_site(profile: str, lanes: List[pr.ParityLane], umbrella: str,
               roots: Sequence[str], pinned: bool, dry_run: bool,
               rebuild: bool = False) -> List[str]:
    """Build one profile's site and check its armed labels; returns the summary lines."""
    group = [l for l in lanes if l.profile == profile and l.kind == pr.KIND_SWEEP]
    picked = pr.pick_newest_sweeps(group, sweep_candidates(roots))
    sweeps = [c for c in picked.values() if c is not None]
    site = None
    site_rc = None
    kept: List[str] = []
    if sweeps:
        site = os.path.join(umbrella, *pr.site_dir_parts(profile))
        record_path = os.path.join(site, pr.SITE_LABELS_FILE)
        dropped = [] if rebuild else pr.labels_a_rebuild_drops(read_json(record_path), picked)
        argv = pr.viewer_argv(sys.executable, profile, sweeps, site, pinned)
        if dropped:
            kept.append("  site %s kept as it is: a rebuild would drop %s (their sweeps were "
                        "pruned from results/); re-fly them or pass --rebuild"
                        % (site, ", ".join(dropped)))
        elif dry_run:
            print("would run: %s" % " ".join(argv))
        else:
            site_rc, out = _run_capture(argv)
            if site_rc != 0:
                print(out.rstrip())
            else:
                with open(record_path, "w", encoding="utf-8") as fh:
                    json.dump(pr.site_labels_record(picked), fh, indent=1, sort_keys=True)
    checks: Dict[str, Tuple[int, str]] = {}
    for label in pr.armed_labels(group):
        c = picked.get(label)
        if c is None:
            continue
        argv = pr.baseline_check_argv(sys.executable, c)
        if dry_run:
            print("would run: %s" % " ".join(argv))
            continue
        rc, out = _run_capture(argv)
        lines = [l for l in out.splitlines() if l.strip()]
        first = lines[0].split("check ", 1)[-1] if lines else ""
        checks[label] = (rc, first)
        if rc != 0:
            for l in lines[1:6]:
                print("    " + l)
    summary = pr.view_summary_lines(profile, group, picked, site, site_rc, checks) + kept
    for l in lanes:
        if l.profile == profile and l.kind == pr.KIND_PICTURES:
            newest = None
            for root in roots:
                for name in _listdir(root):
                    run = pr.parse_shots_dir(name)
                    if run and run.lane_id == l.lane_id and (newest is None or
                                                             run.stamp > newest[0].stamp):
                        newest = (run, os.path.join(root, name))
            summary.append("  %-10s %-34s %s" % ("pictures", l.lane_id,
                                                  newest[1] if newest else "no run found"))
    return summary


def cmd_view(args) -> int:
    lanes = _select(args, load_lanes())
    roots = results_roots(args.umbrella_root, args.results or [], args.all_worktrees)
    print("parity_regen: reading %s" % ", ".join(roots))
    for profile in pr.profiles_of(lanes):
        for line in build_site(profile, lanes, args.umbrella_root, roots, args.pinned,
                               args.dry_run, args.rebuild):
            print(line)
    return 0


def cmd_run(args) -> int:
    lanes = _select(args, load_lanes())
    stamp = datetime.now(timezone.utc).strftime("%Y%m%d-%H%M")
    worst = 0
    summary: List[str] = []
    for profile in pr.profiles_of(lanes):
        group = [l for l in lanes if l.profile == profile]
        slots = pr.profile_slots(args.slots, len(group))
        provisioned = True
        if args.provision:
            for copy in range(1, slots + 1):
                argv = pr.provision_argv(sys.executable, profile, copy)
                print("parity_regen: %s" % " ".join(argv), flush=True)
                if args.dry_run:
                    continue
                rc = subprocess.call(argv, cwd=HARNESS_ROOT)
                if rc != 0:
                    print("parity_regen: provisioning %s copy %d exited %d; %s not flown"
                          % (profile, copy, rc, profile), file=sys.stderr)
                    summary.append("%s: provisioning failed (exit %d), not flown" % (profile, rc))
                    worst = max(worst, 2)
                    provisioned = False
                    break
        if not provisioned:
            continue
        argv = pr.runner_argv(sys.executable, group, pr.run_name(profile, stamp), slots,
                              args.window, args.dry_run)
        print("parity_regen: %s" % " ".join(argv), flush=True)
        rc = subprocess.call(argv, cwd=HARNESS_ROOT)
        summary.append("%s: runner exit %d (%s)" % (profile, rc, ", ".join(l.lane_id for l in group)))
        worst = max(worst, rc)
        if args.dry_run:
            continue
        roots = results_roots(args.umbrella_root, [], False)
        summary += build_site(profile, lanes, args.umbrella_root, roots, False, False)
    print("parity_regen: summary")
    for line in summary:
        print(line)
    return worst


def cmd_media(args) -> int:
    lanes = load_lanes()
    umbrella = args.umbrella_root
    rows: List[pr.MediaRow] = []
    archive = os.path.join(umbrella, "automation", "results-archive")
    roots = results_roots(umbrella, args.results or [], True)
    for root in roots:
        for name in _listdir(root):
            path = os.path.join(root, name)
            run = pr.parse_partparity_dir(name)
            if run is not None:
                archived = os.path.isdir(os.path.join(archive, run.run_id,
                                                      pr.ARCHIVE_PARTPARITY_SUBDIR))
                rows.append(pr.results_row(lanes, path, run, walk_files(path), archived))
                continue
            run = pr.parse_shots_dir(name)
            if run is not None:
                row = pr.shots_row(lanes, path, run, walk_files(path))
                if row is not None:
                    rows.append(row)
    sites = os.path.join(umbrella, "logs", "partparity")
    for name in _listdir(sites):
        path = os.path.join(sites, name)
        if not os.path.isdir(path):
            continue
        if name == pr.SITE_ROOT_PARTS[-1]:
            for profile in _listdir(path):
                rows.append(pr.site_row(os.path.join(path, profile),
                                        walk_files(os.path.join(path, profile))))
        else:
            rows.append(pr.site_row(path, walk_files(path)))
    installs = [os.path.join(umbrella, "Kerbal Space Program")]
    installs += [os.path.join(umbrella, "automation", n)
                 for n in _listdir(os.path.join(umbrella, "automation"))]
    for inst in installs:
        path = os.path.join(inst, pr.INSTANCE_PARTPARITY_DIR)
        if os.path.isdir(path):
            rows.append(pr.instance_row(path, walk_files(path)))
    for run_id in _listdir(archive):
        path = os.path.join(archive, run_id, pr.ARCHIVE_PARTPARITY_SUBDIR)
        if os.path.isdir(path):
            rows.append(pr.archive_row(path, walk_files(path)))
    rows += p9_branch_rows()
    for line in pr.media_lines(rows, args.verbose):
        print(line)
    return 0


def p9_branch_rows() -> List[pr.MediaRow]:
    for ref in ("origin/" + pr.P9_BRANCH, pr.P9_BRANCH):
        try:
            proc = subprocess.run(["git", "ls-tree", "-r", "-l", ref, pr.P9_PATH],
                                  cwd=WORKTREE_ROOT, stdout=subprocess.PIPE,
                                  stderr=subprocess.DEVNULL, text=True)
        except OSError:
            break
        if proc.returncode != 0 or not proc.stdout.strip():
            continue
        entries = []
        for line in proc.stdout.splitlines():
            meta, _tab, path = line.partition("\t")
            parts = meta.split()
            if len(parts) == 4 and parts[3].isdigit():
                entries.append((path, int(parts[3])))
        return pr.p9_rows(entries, ref)
    print("parity_regen: git branch %s not found locally (git fetch origin %s); the P9 "
          "picture store is not counted" % (pr.P9_BRANCH, pr.P9_BRANCH), file=sys.stderr)
    return []


# ---------------------------------------------------------------------------

def main(argv: Optional[Sequence[str]] = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("--umbrella-root", default=DEFAULT_UMBRELLA,
                    help="the folder holding the worktrees, automation/ and logs/ "
                         "(default: the parent of this worktree)")
    sub = ap.add_subparsers(dest="cmd", required=True)

    def selection(p):
        p.add_argument("--profile", action="append", metavar="P",
                       help="only this install profile (repeatable)")
        p.add_argument("--ids", metavar="A,B", help="only these lanes (PP-1 names PP-1-...)")
        p.add_argument("--armed-only", action="store_true", help="only the armed lanes")

    p = sub.add_parser("plan", help="list the parity lanes, estimates and what they regenerate")
    selection(p)
    p = sub.add_parser("run", help="fly the lanes per profile, then build the sites")
    selection(p)
    p.add_argument("--slots", type=int, default=1, help="KSP copies per profile, capped at its lane count (default 1)")
    p.add_argument("--provision", action="store_true",
                   help="provision each profile (copies 1..slots) with this worktree's DLL first")
    p.add_argument("--window", choices=("desktop", "minimize", "normal"))
    p.add_argument("--dry-run", action="store_true",
                   help="print the commands and the runner's plan; fly nothing")
    p = sub.add_parser("view", help="rebuild the viewer sites from existing results")
    selection(p)
    p.add_argument("--results", action="append", metavar="DIR",
                   help="another harness/results directory to read (repeatable)")
    p.add_argument("--all-worktrees", action="store_true",
                   help="also read every <umbrella>/*/harness/results")
    p.add_argument("--pinned", action="store_true",
                   help="mark cases against the committed baseline (the armed gate's view)")
    p.add_argument("--rebuild", action="store_true",
                   help="rebuild a site even when that drops a label whose sweep was pruned")
    p.add_argument("--dry-run", action="store_true", help="print the commands only")
    p = sub.add_parser("media", help="read-only inventory of parity media and what is safe to delete")
    p.add_argument("--results", action="append", metavar="DIR",
                   help="another harness/results directory to count (repeatable)")
    p.add_argument("--verbose", action="store_true", help="list every directory, safe ones too")
    args = ap.parse_args(argv)
    args.umbrella_root = os.path.abspath(args.umbrella_root)
    return {"plan": cmd_plan, "run": cmd_run, "view": cmd_view, "media": cmd_media}[args.cmd](args)


if __name__ == "__main__":
    sys.exit(main())
