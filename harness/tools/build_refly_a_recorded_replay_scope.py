#!/usr/bin/env python3
"""Derive `refly-a-recorded-replay-scope` from `refly-a-recorded` BY CONSTRUCTION.

WHY THIS FIXTURE EXISTS. FW-15 (design-far-watch.md 13 #28) follows the ghost of a PLAIN
(not looped) committed recording to its end. A plain committed recording draws a ghost only
once it is in replay scope (BUG-B, `Source/Parsek/Ghost/PlaybackScopeTracker.cs`): the live
playhead must have been seen at or before its activation start (plus 2 s), or the save must
carry the latch. `refly-a-recorded` loads at UT 700, past the pod tip's activation start
(UT 191.04), and carries no latch, so `ParsekFlightPlaybackHost.ComputePlaybackFlags`
resolves `HistoricalNotReplayed`, the engine never builds the ghost, and the far watch start
is refused `ghost-not-resolvable` (flight 2026-11-28_1741, INVALID). No committed fixture has
a plain recording longer than 600 s in replay scope.

THE ONE EDIT. The ParsekScenario node gains the latch node a save written while the pod tip
replays carries (`PlaybackScopeTracker.SaveInto`, owner ruling 2026-11-01):

    PLAYBACK_REPLAY_SCOPE
    {
        inScope = 8da7c2c2a6d84505b4bc121fdb9f528f
    }

placed last in the node, after RECORDING_SUPERSEDES (SaveInto appends it). A Cold load
installs it (`ParsekScenario.LoadPlaybackReplayScope` ->
`PlaybackScopeTracker.InstallFromSave`, the `Replay scope installed from the save (load
Cold): inScope=1` line). No `seenBeforeActivation` value: only the Ghost Chain Rule's
stale-vessel test reads it, never the render gate. Only the pod tip is latched, so every
other recording of the tree stays historical as in the source.

WHAT ELSE WAS CHECKED (read from the code, 2026-11-28): the pod tip is not superseded (the
one RECORDING_SUPERSEDES row hides d096297d..., and
`EffectiveState.ComputeSupersededRecordingIdsByRelation` hides only a row's old id, no
cascade), no rewind retirement or Re-Fly marker exists, no live vessel carries its
persistentId 2708531065 (so neither the external-vessel suppression nor the predicted-tail
hide applies), it is the last member of its chain (no chain shadow), its mission is not
looped, and its ending is Destroyed (no end spawn). The engine creates the ghost state on
first spawn whatever the distance zone (`GhostPlaybackEngine.TryFirstSpawn`), which is what
`ParsekFlight.BuildFarWatchEntryInputs` needs.

WHAT IS COPIED. Every other file of the source byte for byte: the recording sidecars under
`Parsek/`, `AddOns/`, `persistent.loadmeta`, and every other line of `persistent.sfs`.

Run `python harness/tools/build_refly_a_recorded_replay_scope.py` to (re)write the fixture
and `--check` to re-derive and compare against the committed bytes;
`harness/lib/test_refly_a_recorded_replay_scope.py` runs the check in-process.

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
SOURCE = "refly-a-recorded"
SOURCE_DIR = os.path.join(SAVES, SOURCE)
TARGET = "refly-a-recorded-replay-scope"
TARGET_DIR = os.path.join(SAVES, TARGET)

SFS = "persistent.sfs"
POD_TIP_ID = "8da7c2c2a6d84505b4bc121fdb9f528f"
NODE_NAME = "PLAYBACK_REPLAY_SCOPE"
LATCH_NODE = "\t\t%s\n\t\t{\n\t\t\tinScope = %s\n\t\t}\n" % (NODE_NAME, POD_TIP_ID)
# The ParsekScenario node is the last SCENARIO before FLIGHTSTATE in the source; its last
# child is RECORDING_SUPERSEDES, so the node closes with these lines.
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
    if ("recordingId = %s\n" % POD_TIP_ID) not in node:
        raise SystemExit("the source has no recording %s" % POD_TIP_ID)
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
