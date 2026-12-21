#!/usr/bin/env python3
"""Derive `refly-a-recorded-end-spawn` from `refly-a-recorded` BY CONSTRUCTION.

WHY THIS FIXTURE EXISTS. FW-16 (design-far-watch.md 13 #17) far-watches a ghost whose
recording ends as a real vessel, so the far watch ends by a switch from the drone to the
spawned vessel (item 17, owner ruling 2026-11-28 17:38Z). No committed fixture has a
watchable ghost far from the ship that ends in a spawnable state with its vessel not yet
spawned. `refly-a-recorded` comes closest: its probe recording
rec_d4b696b61b544c1e8013073c611c8477 (the Re-Fly attempt that superseded d096297d..., UT
[190.40, 1060.71], terminal Orbiting at about 540 km, a `_vessel.craft` snapshot with
`sit = ORBITING` and no crew) is a leaf, not debris, branch 0, and is past 450 km from the
Jumping Flea on the pad at UT 710. Three things stop its end spawn there:
  1. it already spawned when the fixture was harvested: `spawnedPid = 3049612057` in its
     RECORDING node (`GhostPlaybackLogic.ShouldSpawnAtRecordingEnd`: `already spawned`;
     `VesselSpawned` is derived from a nonzero pid on load);
  2. that spawned vessel is still in the save, the last VESSEL of FLIGHTSTATE
     (persistentId 3049612057, `Kerbal X With Probe`, a Probe, ORBITING, no crew, `lastUT`
     1066.63 although the save's clock is UT 700);
  3. it is out of replay scope (BUG-B): the save loads at UT 700, past its start 190.40, with
     no latch, so it draws no ghost and the far watch start would be refused
     `ghost-not-resolvable` (FW-15's first flight `2026-11-28_1741`).

THE FOUR EDITS.
  1. The `spawnedPid = 3049612057` line of that recording is dropped (the pid a save written
     before the end spawn carries: none).
  2. The spawned vessel's VESSEL block is dropped from FLIGHTSTATE. It is the last vessel,
     after the active one (index 1, the Flea), so `activeVessel = 1` still names the Flea.
     Nothing else in the save names it (its guid and pid occur once each).
  3. The ParsekScenario node gains the replay-scope latch a save written while the probe
     replays carries (`PlaybackScopeTracker.SaveInto`, appended last, after
     RECORDING_SUPERSEDES):

         PLAYBACK_REPLAY_SCOPE
         {
             inScope = rec_d4b696b61b544c1e8013073c611c8477
         }

     A Cold load installs it (`Replay scope installed from the save (load Cold):
     inScope=1`). Only the probe is latched; every other recording stays historical.
  4. `persistent.loadmeta` `vesselCount = 2` becomes 1 (the Flea; the asteroids are not
     counted there).

WHAT ELSE WAS CHECKED (read from the code, 2026-11-28): the probe is not superseded (the one
RECORDING_SUPERSEDES row hides d096297d...), it is the parent of no branch point (no
`non-leaf` reject), it has no mergeState key (Immutable), no chain, no loop, no rewind
spawn suppression, no recovery or termination ledger row; its recorded vessel pid
3950992018 is on no live vessel; the drone is skipped by the end spawn's collision walk
(`GhostMapPresence.IsGhostOrDroneVessel`).

WHAT IS COPIED. Every other file of the source byte for byte: the recording sidecars under
`Parsek/`, `AddOns/`, and every other line of `persistent.sfs` and `persistent.loadmeta`.

Run `python harness/tools/build_refly_a_recorded_end_spawn.py` to (re)write the fixture and
`--check` to re-derive and compare against the committed bytes;
`harness/lib/test_refly_a_recorded_end_spawn.py` runs the check in-process.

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
TARGET = "refly-a-recorded-end-spawn"
TARGET_DIR = os.path.join(SAVES, TARGET)

SFS = "persistent.sfs"
LOADMETA = "persistent.loadmeta"
PROBE_ID = "rec_d4b696b61b544c1e8013073c611c8477"
SPAWNED_PID = "3049612057"
SPAWNED_PID_LINE = "\t\t\t\tspawnedPid = %s\n" % SPAWNED_PID
NODE_NAME = "PLAYBACK_REPLAY_SCOPE"
LATCH_NODE = "\t\t%s\n\t\t{\n\t\t\tinScope = %s\n\t\t}\n" % (NODE_NAME, PROBE_ID)
# The ParsekScenario node is the last SCENARIO before FLIGHTSTATE in the source; its last
# child is RECORDING_SUPERSEDES, so the node closes with these lines.
SCENARIO_TAIL = "\t\t}\n\t}\n\tFLIGHTSTATE\n"
VESSEL_COUNT_FROM = "vesselCount = 2\r\n"
VESSEL_COUNT_TO = "vesselCount = 1\r\n"


def _read(path: str) -> bytes:
    with open(path, "rb") as fh:
        return fh.read()


def _parsek_span(text: str):
    m = re.search(r"\n\tSCENARIO\n\t\{\n\t\tname = ParsekScenario\n", text)
    if m is None:
        raise SystemExit("no ParsekScenario node in %s/%s" % (SOURCE, SFS))
    end = text.index("\n\t}\n", m.start()) + len("\n\t}\n")
    return m.start(), end


def _recording_span(text: str, rec_id: str):
    for m in re.finditer(r"\n(\t+)RECORDING\n\1\{\n(.*?)\n\1\}", text, re.S):
        if ("\n" + m.group(2) + "\n").find("\trecordingId = %s\n" % rec_id) >= 0:
            return m.start(2), m.end(2)
    raise SystemExit("the source has no recording %s" % rec_id)


def _vessel_spans(text: str):
    """(start, end, persistentId) of every FLIGHTSTATE VESSEL block, end past its close."""
    spans = []
    for m in re.finditer(r"\n\t\tVESSEL\n\t\t\{\n\t\t\tpid = [^\n]*\n\t\t\tpersistentId = ([^\n]*)\n",
                         text):
        close = text.index("\n\t\t}\n", m.start() + 1) + len("\n\t\t}")
        spans.append((m.start() + 1, close + 1, m.group(1)))
    return spans


def derive_sfs(source_bytes: bytes) -> bytes:
    text = source_bytes.decode("utf-8")
    start, end = _parsek_span(text)
    if NODE_NAME in text[start:end]:
        raise SystemExit("the source already carries %s" % NODE_NAME)
    if text.count(SPAWNED_PID) != 2:
        raise SystemExit("expected the spawned pid twice (recording + vessel), got %d"
                         % text.count(SPAWNED_PID))
    # 1. The recording's spawned pid.
    r0, r1 = _recording_span(text, PROBE_ID)
    block = text[r0:r1] + "\n"
    if block.count(SPAWNED_PID_LINE) != 1:
        raise SystemExit("recording %s does not carry %r once" % (PROBE_ID, SPAWNED_PID_LINE))
    text = text[:r0] + block.replace(SPAWNED_PID_LINE, "", 1)[:-1] + text[r1:]
    # 2. The spawned vessel, the last VESSEL of FLIGHTSTATE.
    spans = _vessel_spans(text)
    hits = [s for s in spans if s[2] == SPAWNED_PID]
    if len(hits) != 1 or hits[0] != spans[-1]:
        raise SystemExit("the spawned vessel is not the one last VESSEL of FLIGHTSTATE")
    active = re.search(r"\n\tFLIGHTSTATE\n\t\{\n(?:\t\t[^\n]*\n)*?\t\tactiveVessel = (\d+)\n", text)
    if active is None or int(active.group(1)) >= len(spans) - 1:
        raise SystemExit("activeVessel would move with the dropped vessel")
    v0, v1, _ = hits[0]
    text = text[:v0] + text[v1:]
    # 3. The replay-scope latch, last in the ParsekScenario node.
    start, end = _parsek_span(text)
    if text.count(SCENARIO_TAIL) != 1 \
            or text.index(SCENARIO_TAIL) + len("\t\t}\n\t}\n") != end:
        raise SystemExit("the ParsekScenario node does not close right before FLIGHTSTATE")
    at = end - len("\t}\n")
    text = text[:at] + LATCH_NODE + text[at:]
    return text.encode("utf-8")


def derive_loadmeta(source_bytes: bytes) -> bytes:
    text = source_bytes.decode("utf-8")
    if text.count(VESSEL_COUNT_FROM) != 1:
        raise SystemExit("%s/%s does not carry %r once" % (SOURCE, LOADMETA, VESSEL_COUNT_FROM))
    return text.replace(VESSEL_COUNT_FROM, VESSEL_COUNT_TO, 1).encode("utf-8")


def build_files() -> dict:
    files = {}
    for dirpath, _dirs, names in os.walk(SOURCE_DIR):
        for name in names:
            path = os.path.join(dirpath, name)
            rel = os.path.relpath(path, SOURCE_DIR).replace(os.sep, "/")
            data = _read(path)
            if rel == SFS:
                data = derive_sfs(data)
            elif rel == LOADMETA:
                data = derive_loadmeta(data)
            files[rel] = data
    for need in (SFS, LOADMETA):
        if need not in files:
            raise SystemExit("%s lacks %s" % (SOURCE, need))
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
