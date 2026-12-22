#!/usr/bin/env python3
"""Derive `kerbin-splashdown-overlap-loop` from `kerbin-splashdown-recorded` BY CONSTRUCTION.

WHY THIS FIXTURE EXISTS. FW-30 (design-far-watch.md 13 #30, todo FAR-WATCH-W-OVERLAP-COPIES)
presses W during a far watch on a PLAIN overlap loop of one recording: a recording that loops
on its own (not a mission loop unit) with a launch period shorter than its duration, so a new
copy launches while the watched copy still flies. No committed host has one: every far-watch
host loops a mission, whose cadence is a multiple of one Kerbin day, and no committed
recording carries `loopPlayback = True` with a short period.

THE EDITS. W1's Kerbal X 28b6e543d67c4d1c9e4763b451c01df5 (UT [34.54, 1274.68], launched
from the pad, about 1,200 km downrange at its end) loops on its own, a launch every
LOOP_PERIOD_SECONDS (300 s). In its RECORDING node only two values change:
`loopPlayback = False` -> `True` and `loopIntervalSeconds = 10` -> `300` (`loopTimeUnit`
stays absent, which reads Sec). These are
the player's loop settings (the Recordings table's loop toggle and period), not recorded
data: every sidecar stays byte for byte. The recording is loopable
(`Recording.IsLoopableRecording`: it names a launch site), so the load-time sweep
`RecordingStore.SanitizeNonLoopableLoopPlayback` keeps the flag (a pure orbital coast such as
`refly-a-recorded`'s pod tip loses it; FW-30's first flight, `2026-12-01_2108`, INVALID
`ghost-not-resolvable`, was on that host).

THE SECOND EDIT is the player's ship: `FLIGHTSTATE activeVessel = 1` -> `2`, the Kerbal X debris
LANDED on the pad (pid 1013365558) instead of the recorded Kerbal X itself, splashed down about
1,200 km downrange (FW-30 `2026-12-01_2341` read every coast copy over 1,100 km from that ship,
so no copy could fly near it). That vessel's `type = Debris` becomes `type = Ship`: stock removes a
Debris-type vessel parked at KSC as soon as it is not the active vessel (FW-30 `2026-12-01_2351`:
`Vessel Kerbal X Debris was removed from the game: it was debris cluttering up KSC` the moment
the drone took the focus, todo FAR-WATCH-SHIP-REMOVED-AS-KSC-DEBRIS).

WHAT THE LOOP DOES (read from FW-30's flights, 2026-12-01): the cold load's optimizer pass splits
the recording into three rows that each keep the loop values (`Split candidate
(PersistedPhaseChange): ... splitUT=212.20`, then 853.7): the ascent 28b6e543 [34.54, 212.2]
(177.7 s), the coast [212.2, 853.7] (641.5 s, a fresh id on every load, the committed list's
index 1) and the descent [853.7, 1276.4]. Each row's schedule starts at its own start, so the
coast's copy k launches at 212.2 + 300 k and lives 641.5 s: `GhostPlaybackLogic.IsOverlapLoop`
routes it to the overlap path (the slot holds the newest copy, `overlapGhosts` the older ones),
and two or three copies fly at once. The ascent (177.7 s) is shorter than the period and does
not overlap. A looping recording renders without the replay-scope latch. The save carries no MISSION node, so the tree's mission is created
unlooped at load and no loop unit exists. The player's ship is the active vessel, the Kerbal
X debris LANDED on the pad (pid 1013365558, the second edit). The flight is recorded
body-fixed, and since PR 3098 a loop turns those points back with Kerbin's rotation, 5 deg more
for every copy: a copy starts further west than the one before and flies over the pad, so its
distance from the pad depends on its number as well as its age (the table in FW-30's header).

WHAT IS COPIED. Every other file of the source byte for byte: the recording sidecars under
`Parsek/`, `AddOns/`, `persistent.loadmeta`, and every other line of `persistent.sfs`.

Run `python harness/tools/build_kerbin_splashdown_overlap_loop.py` to (re)write the fixture
and `--check` to re-derive and compare against the committed bytes;
`harness/lib/test_kerbin_splashdown_overlap_loop.py` runs the check in-process.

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
SOURCE = "kerbin-splashdown-recorded"
SOURCE_DIR = os.path.join(SAVES, SOURCE)
TARGET = "kerbin-splashdown-overlap-loop"
TARGET_DIR = os.path.join(SAVES, TARGET)

SFS = "persistent.sfs"
LOOPED_ID = "28b6e543d67c4d1c9e4763b451c01df5"
LOOP_PERIOD_SECONDS = 300
SOURCE_LOOP_LINE = "loopPlayback = False"
TARGET_LOOP_LINE = "loopPlayback = True"
SOURCE_PERIOD_LINE = "loopIntervalSeconds = 10"
TARGET_PERIOD_LINE = "loopIntervalSeconds = %d" % LOOP_PERIOD_SECONDS
# The player's ship: the pad debris, not the source's active vessel (the recorded Kerbal X,
# splashed down about 1,200 km downrange, too far for any coast copy to fly near it).
SHIP_PID = "1013365558"
SOURCE_ACTIVE_LINE = "activeVessel = 1"
TARGET_ACTIVE_LINE = "activeVessel = 2"
# Stock removes a Debris-type vessel parked at KSC once it is not the active vessel ("it was
# debris cluttering up KSC"), which the far watch's drone makes it: the ship is typed a Ship.
SOURCE_SHIP_TYPE_LINE = "type = Debris"
TARGET_SHIP_TYPE_LINE = "type = Ship"


def _read(path: str) -> bytes:
    with open(path, "rb") as fh:
        return fh.read()


def recording_span(text: str, rec_id: str):
    """(start, end) of the body of the RECORDING node whose recordingId is rec_id."""
    found = []
    for m in re.finditer(r"\n(\t+)RECORDING\n\1\{\n(.*?)\n\1\}", text, re.S):
        if re.search(r"(?:^|\n)\t+recordingId = " + re.escape(rec_id) + r"\n", m.group(2) + "\n"):
            found.append((m.start(2), m.end(2)))
    if len(found) != 1:
        raise SystemExit("expected one RECORDING %s in %s/%s, found %d" % (rec_id, SOURCE, SFS, len(found)))
    return found[0]


def _replace_value_line(body: str, old: str, new: str) -> str:
    pattern = r"(\n\t+)" + re.escape(old) + r"\n"
    hits = re.findall(pattern, "\n" + body + "\n")
    if len(hits) != 1:
        raise SystemExit("the looped node carries %d '%s' line(s), expected one" % (len(hits), old))
    return ("\n" + body + "\n").replace(hits[0] + old + "\n", hits[0] + new + "\n", 1)[1:-1]


_VESSEL_RE = re.compile(r"\n\t\tVESSEL\n\t\t\{\n(.*?)\n\t\t\}(?=\n)", re.S)


def flight_vessels(text: str) -> list:
    """The bodies of the FLIGHTSTATE VESSEL nodes, in save order (activeVessel indexes them)."""
    return _VESSEL_RE.findall(text)


def _set_active_vessel(text: str) -> str:
    index = int(TARGET_ACTIVE_LINE.rsplit(" ", 1)[1])
    spans = [m.span(1) for m in _VESSEL_RE.finditer(text)]
    if index >= len(spans):
        raise SystemExit("%s has %d vessels, no vessel %d" % (SOURCE, len(spans), index))
    start, end = spans[index]
    body = text[start:end]
    pid = re.search(r"(?:^|\n)\t\t\tpersistentId = ([^\n]*)", body)
    if pid is None or pid.group(1) != SHIP_PID:
        raise SystemExit("vessel %d of %s is not the pad debris %s" % (index, SOURCE, SHIP_PID))
    body = _replace_value_line(body, SOURCE_SHIP_TYPE_LINE, TARGET_SHIP_TYPE_LINE)
    text = text[:start] + body + text[end:]
    old = "\n\t\t" + SOURCE_ACTIVE_LINE + "\n"
    if text.count(old) != 1:
        raise SystemExit("%s carries %d '%s' line(s), expected one" % (SOURCE, text.count(old), SOURCE_ACTIVE_LINE))
    return text.replace(old, "\n\t\t" + TARGET_ACTIVE_LINE + "\n", 1)


def derive_sfs(source_bytes: bytes) -> bytes:
    text = source_bytes.decode("utf-8")
    start, end = recording_span(text, LOOPED_ID)
    body = text[start:end]
    if "loopTimeUnit" in body:
        raise SystemExit("the looped node carries a loopTimeUnit; the period would not read as seconds")
    body = _replace_value_line(body, SOURCE_LOOP_LINE, TARGET_LOOP_LINE)
    body = _replace_value_line(body, SOURCE_PERIOD_LINE, TARGET_PERIOD_LINE)
    return _set_active_vessel(text[:start] + body + text[end:]).encode("utf-8")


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
