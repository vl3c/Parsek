#!/usr/bin/env python3
"""Derive `duna-ike-recorded-replay-scope` from `duna-ike-recorded` BY CONSTRUCTION.

WHY THIS FIXTURE EXISTS. DUP-1 (todo CHAIN-HEAD-DUPLICATE-SPAWN-AFTER-F9) loads into FLIGHT,
and F9s, past the end of the DD1 probe's two-piece chain, so that the chain head's completion
first fires past the chain end. A committed recording's completion fires only once it is in
replay scope (BUG-B, `Source/Parsek/Ghost/PlaybackScopeTracker.cs`): the playhead must have
been seen at or before its activation start, or the save must carry the latch. The owner's
play reached it after a rewind; `duna-ike-recorded` loads at UT 9181510, past the head's start
(UT 4653504), carries no latch and no rewind save (no Rewind-to-Launch is possible on it), so
every recording loads `historical-not-replayed` and the head never completes (DUP-1's first
flight, 2026-12-05_1536).

THE ONE EDIT. The ParsekScenario node gains the latch node a save written while the head
replays carries (`PlaybackScopeTracker.SaveInto`, owner ruling 2026-11-01):

    PLAYBACK_REPLAY_SCOPE
    {
        inScope = 311d98e32547491e8dd37aec2526d25d
    }

placed last in the node (SaveInto appends it). A Cold load installs it (the `Replay scope
installed from the save (load Cold): inScope=1` line). Only the chain head (311d98e3, index 0,
chain 08b574e0, ends UT 4653681.9) is latched; the debris and the tip (0efa81df, whose spawn
is the live DD1) stay historical as in the source.

WHAT IS COPIED. Every other file of the source byte for byte: the recording sidecars under
`Parsek/` (the head's stale `_vessel.craft` included), `AddOns/`, `persistent.loadmeta`, and
every other line of `persistent.sfs`.

Run `python harness/tools/build_duna_ike_recorded_replay_scope.py` to (re)write the fixture
and `--check` to re-derive and compare against the committed bytes;
`harness/lib/test_duna_ike_recorded_replay_scope.py` runs the check in-process.

Stdlib only; ASCII only; no em dashes.
"""
from __future__ import annotations

import argparse
import os
import re
import shutil
import sys

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SAVES = os.path.join(HARNESS_ROOT, "fixtures", "saves")
SOURCE = "duna-ike-recorded"
SOURCE_DIR = os.path.join(SAVES, SOURCE)
TARGET = "duna-ike-recorded-replay-scope"
TARGET_DIR = os.path.join(SAVES, TARGET)

SFS = "persistent.sfs"
HEAD_ID = "311d98e32547491e8dd37aec2526d25d"
NODE_NAME = "PLAYBACK_REPLAY_SCOPE"
LATCH_NODE = "\t\t%s\n\t\t{\n\t\t\tinScope = %s\n\t\t}\n" % (NODE_NAME, HEAD_ID)
# The ParsekScenario node is the last SCENARIO before FLIGHTSTATE in the source, so the
# node closes with these lines.
SCENARIO_TAIL = "\t\t}\n\t}\n\tFLIGHTSTATE\n"


def _read(path: str) -> bytes:
    with open(path, "rb") as fh:
        return fh.read()


def _parsek_span(text: str):
    m = re.search(r"\n\tSCENARIO\n\t\{\n\t\tname = ParsekScenario\n", text)
    if m is None:
        raise SystemExit("no ParsekScenario node in %s/%s" % (SOURCE, SFS))
    end = text.index("\n\t}\n", m.start()) + len("\n\t}\n")
    return m.start(), end


def derive_sfs(source_bytes: bytes) -> bytes:
    text = source_bytes.decode("utf-8")
    start, end = _parsek_span(text)
    node = text[start:end]
    if NODE_NAME in node:
        raise SystemExit("the source already carries %s" % NODE_NAME)
    if ("recordingId = %s\n" % HEAD_ID) not in node:
        raise SystemExit("the source has no recording %s" % HEAD_ID)
    if text.count(SCENARIO_TAIL) != 1 \
            or text.index(SCENARIO_TAIL) + len("\t\t}\n\t}\n") != end:
        raise SystemExit("the ParsekScenario node does not close right before FLIGHTSTATE")
    at = end - len("\t}\n")
    text = text[:at] + LATCH_NODE + text[at:]
    return text.encode("utf-8")


def build_files() -> dict:
    files = {}
    for dirpath, _dirs, names in os.walk(SOURCE_DIR):
        for name in names:
            path = os.path.join(dirpath, name)
            rel = os.path.relpath(path, SOURCE_DIR).replace(os.sep, "/")
            data = _read(path)
            if rel == SFS:
                data = derive_sfs(data)
            files[rel] = data
    if SFS not in files:
        raise SystemExit("%s lacks persistent.sfs" % SOURCE)
    return dict(sorted(files.items()))


def check() -> list:
    """Differences between a fresh derivation and the committed bytes (empty = OK)."""
    problems = []
    files = build_files()
    for rel, data in files.items():
        path = os.path.join(TARGET_DIR, rel)
        if not os.path.isfile(path):
            problems.append("missing %s/%s" % (TARGET, rel))
        elif _read(path) != data:
            problems.append("%s/%s differs from a fresh derivation" % (TARGET, rel))
    committed = set()
    for root, _dirs, names in os.walk(TARGET_DIR):
        for n in names:
            committed.add(os.path.relpath(os.path.join(root, n), TARGET_DIR).replace(os.sep, "/"))
    for extra in sorted(committed - set(files)):
        problems.append("unexpected file in %s: %s" % (TARGET, extra))
    return problems


def _write(files: dict) -> None:
    if os.path.isdir(TARGET_DIR):
        shutil.rmtree(TARGET_DIR)
    for rel, data in files.items():
        path = os.path.join(TARGET_DIR, rel)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as fh:
            fh.write(data)
    print("wrote %d file(s) under %s" % (len(files), TARGET_DIR))


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n", 1)[0])
    parser.add_argument("--check", action="store_true",
                        help="re-derive and compare against the committed fixture; exit 1 on drift")
    args = parser.parse_args(argv)
    if args.check:
        problems = check()
        for p in problems:
            print("DRIFT: " + p)
        print("%s: %s" % (TARGET, "OK" if not problems else "%d problem(s)" % len(problems)))
        return 1 if problems else 0
    _write(build_files())
    return 0


if __name__ == "__main__":
    sys.exit(main())
