#!/usr/bin/env python3
"""Offline ledger audit of one run: what the career economy did, from KSP.log.

Thin I/O shell over ``harness/lib/ledgeraudit.py`` (every decision lives there):
finds the run's KSP.log (plain or ``KSP.log.gz``) and any saved
``Parsek/GameState/ledger.pgld`` under the run folder, reads an optional per-lane
expectations file and an optional baseline log, writes ``audit.txt`` into the
run folder (or ``--out``) and prints it.

It only READS run artifacts; no flight, no provisioning, no KSP.

Usage::

    python harness/tools/ledger_audit.py <run-folder-or-KSP.log>
        [--expect FILE] [--baseline PATH] [--out FILE] [--no-write]

Expectations (TOML, or JSON when the file ends in ``.json``)::

    expected = ["take-back"]                # take-back | debt | not-affordable | refly-leftover
                                            # | guarded-one-sided
    expectedLines = ["NOT affordable"]      # literals; mark matching expectable lines EXPECTED
    maxStructuralPerMinute = 30             # arms recalc-rate
    mergeMustPass = true                    # arms merge-refused

Exit code: 0 when no check FAILs, 1 when one does, 2 on a usage error (no log,
an unreadable or invalid expectations file).

The report quotes KSP.log lines verbatim, and those can carry non-ASCII text (an
arrow, a dash), so stdout is switched to UTF-8 with ``errors="replace"`` before the
write (a Windows console or a redirect under cp1252 would otherwise raise
UnicodeEncodeError); a stream that cannot be reconfigured gets the text encoded in
its own encoding with replacement. ``audit.txt`` is always UTF-8.
"""

from __future__ import annotations

import argparse
import gzip
import json
import os
import sys
from typing import List, Optional, Tuple

_HERE = os.path.dirname(os.path.abspath(__file__))
_HARNESS_DIR = os.path.dirname(_HERE)
_LIB_DIR = os.path.join(_HARNESS_DIR, "lib")
if _LIB_DIR not in sys.path:
    sys.path.insert(0, _LIB_DIR)

import ledgeraudit  # noqa: E402
import slimrun  # noqa: E402  (finds the KSP.log a slim run kept elsewhere)

try:
    import tomllib  # Python 3.11+
except ImportError:  # pragma: no cover - the harness itself requires 3.11
    tomllib = None

LEDGER_RELPATH = os.path.join("Parsek", "GameState", "ledger.pgld")
# A run folder holds the log at its top or one level down (collect-logs output,
# a `_shots` dir); deeper hits are someone else's snapshot.
LOG_SEARCH_DEPTH = 2


class UsageError(Exception):
    pass


def read_log_lines(path: str) -> List[str]:
    opener = gzip.open if path.endswith(".gz") else open
    with opener(path, "rt", encoding="utf-8", errors="replace") as fh:
        return fh.read().splitlines()


def _depth(root: str, path: str) -> int:
    rel = os.path.relpath(path, root)
    return 0 if rel == "." else rel.count(os.sep) + 1


def find_log(target: str) -> str:
    """The run's log: plain, gzipped, or where a KSP.log.where.txt points."""
    if os.path.isfile(target):
        return target
    if not os.path.isdir(target):
        found = slimrun.resolve_log(target)
        if found:
            return found
        raise UsageError("no such run folder or log: %s" % target)
    hits = []
    for dirpath, dirnames, _files in os.walk(target):
        if _depth(target, dirpath) >= LOG_SEARCH_DEPTH:
            dirnames[:] = []
        found = slimrun.resolve_log(os.path.join(dirpath, "KSP.log"))
        if found and dirpath == target:
            return found
        if found:
            hits.append((os.path.join(dirpath, "KSP.log"), found))
        dirnames.sort()
    if not hits:
        raise UsageError("no KSP.log or KSP.log.gz in %s" % target)
    return sorted(hits)[0][1]


def find_ledgers(run_dir: Optional[str]) -> List[Tuple[str, str]]:
    if not run_dir or not os.path.isdir(run_dir):
        return []
    out = []
    for dirpath, dirnames, filenames in os.walk(run_dir):
        dirnames.sort()
        if "ledger.pgld" in filenames and dirpath.endswith(os.path.dirname(LEDGER_RELPATH)):
            p = os.path.join(dirpath, "ledger.pgld")
            try:
                with open(p, "r", encoding="utf-8", errors="replace") as fh:
                    out.append((os.path.relpath(p, run_dir), fh.read()))
            except OSError:
                continue
    return out


def load_expectations(path: Optional[str]) -> ledgeraudit.Expectations:
    if not path:
        return ledgeraudit.Expectations()
    try:
        if path.endswith(".json"):
            with open(path, "r", encoding="utf-8") as fh:
                obj = json.load(fh)
        else:
            if tomllib is None:
                raise UsageError("TOML expectations need Python 3.11+ (tomllib); use a .json file")
            with open(path, "rb") as fh:
                obj = tomllib.load(fh)
        return ledgeraudit.parse_expectations(obj, source=path)
    except (OSError, ValueError) as exc:
        raise UsageError("expectations %s: %s" % (path, exc))


def write_text_safely(text: str, stream=None) -> None:
    """Write ``text`` to ``stream`` (default ``sys.stdout``) without ever raising
    UnicodeEncodeError: reconfigure a TextIOWrapper to UTF-8 / replace when it allows
    it, else encode in the stream's own encoding with replacement."""
    stream = stream if stream is not None else sys.stdout
    reconfigure = getattr(stream, "reconfigure", None)
    if reconfigure is not None:
        try:
            reconfigure(encoding="utf-8", errors="replace")
        except (ValueError, OSError, AttributeError, TypeError):
            pass
    try:
        stream.write(text)
        return
    except UnicodeEncodeError:
        pass
    encoding = getattr(stream, "encoding", None) or "ascii"
    buffer = getattr(stream, "buffer", None)
    if buffer is not None:
        stream.flush()
        buffer.write(text.encode(encoding, errors="replace"))
        buffer.flush()
    else:
        stream.write(text.encode(encoding, errors="replace").decode(encoding, errors="replace"))


def run(argv: Optional[List[str]] = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("target", help="run folder or a KSP.log / KSP.log.gz")
    ap.add_argument("--expect", help="per-lane expectations file (TOML, or .json)")
    ap.add_argument("--baseline", help="another run folder or log to diff the WARN/ERROR keys against")
    ap.add_argument("--out", help="write the report here instead of <run folder>/audit.txt")
    ap.add_argument("--no-write", action="store_true", help="print only")
    args = ap.parse_args(argv)
    try:
        log_path = find_log(args.target)
        exp = load_expectations(args.expect)
        baseline = read_log_lines(find_log(args.baseline)) if args.baseline else None
        lines = read_log_lines(log_path)
    except (UsageError, OSError) as exc:
        write_text_safely("ledger_audit: %s\n" % exc, sys.stderr)
        return 2
    run_dir = args.target if os.path.isdir(args.target) else None
    result = ledgeraudit.audit(lines, exp, baseline, find_ledgers(run_dir), log_label=log_path)
    text = ledgeraudit.render(result)
    write_text_safely(text)
    if not args.no_write:
        out = args.out or os.path.join(run_dir or os.path.dirname(os.path.abspath(args.target)),
                                       "audit.txt")
        try:
            with open(out, "w", encoding="utf-8", newline="\n") as fh:
                fh.write(text)
        except OSError as exc:
            write_text_safely("ledger_audit: cannot write %s: %s\n" % (out, exc), sys.stderr)
            return 2
    return ledgeraudit.exit_code(result)


if __name__ == "__main__":
    sys.exit(run())
