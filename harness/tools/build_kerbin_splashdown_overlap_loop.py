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

THE SECOND EDIT is the player's ship, the source's active vessel: the recorded Kerbal X's capsule
(pid 2708531065), landed about 1,200 km downrange. It is lifted onto a round orbit 82 km up,
turned and timed so that it flies 15 km behind coast copy 5 when FW-30 presses W on that copy
(SHIP_AT_UT = 1800). A newer copy is handed back to the near watch only within 30 km of the ship
(FarWatchDecisions.HandbackDistanceMeters, V 2027-01-01), and the coast flies 70 to 84 km up, so no
ship on the ground can have one: until then the ship was the debris on the pad, 80 km under copy 5.
The coast is nearly an orbit itself, so the two stay together until the lane ends. The orbit keeps
the capsule's own INC and LAN; lat, lon and alt are the conic's at the save's clock. It is above
FarWatchShipSafety's safe altitude (71 km), so the far watch may leave it.

WHAT THE LOOP DOES (read from FW-30's flights, 2026-12-01): the cold load's optimizer pass splits
the recording into three rows that each keep the loop values (`Split candidate
(PersistedPhaseChange): ... splitUT=212.20`, then 853.7): the ascent 28b6e543 [34.54, 212.2]
(177.7 s), the coast [212.2, 853.7] (641.5 s, a fresh id on every load, the committed list's
index 1) and the descent [853.7, 1276.4]. Each row's schedule starts at its own start, so the
coast's copy k launches at 212.2 + 300 k and lives 641.5 s: `GhostPlaybackLogic.IsOverlapLoop`
routes it to the overlap path (the slot holds the newest copy, `overlapGhosts` the older ones),
and two or three copies fly at once. The ascent (177.7 s) is shorter than the period and does
not overlap. A looping recording renders without the replay-scope latch. The save carries no MISSION node, so the tree's mission is created
unlooped at load and no loop unit exists. The coast neither lands nor
flies through air, so its body-fixed points are turned back with Kerbin's rotation (PR 3098): every copy
flies the one recorded arc in space, 300 s (about 670 km) behind the copy before it.

WHAT IS COPIED. Every other file of the source byte for byte: the recording sidecars under
`Parsek/`, `AddOns/`, `persistent.loadmeta`, and every other line of `persistent.sfs`.

Run `python harness/tools/build_kerbin_splashdown_overlap_loop.py` to (re)write the fixture
and `--check` to re-derive and compare against the committed bytes;
`harness/lib/test_kerbin_splashdown_overlap_loop.py` runs the check in-process.

Stdlib only; ASCII only; no em dashes.
"""
from __future__ import annotations

import argparse
import math
import os
import re
import shutil
import sys

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SAVES = os.path.join(HARNESS_ROOT, "fixtures", "saves")
sys.path.insert(0, os.path.join(HARNESS_ROOT, "tools"))

import build_far_watch_pod_fixtures as pod  # noqa: E402  (the same capsule, its conic helpers)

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
# The player's ship: the source's own active vessel, the capsule, on an orbit beside coast copy 5.
SHIP_PID = "2708531065"
SHIP_ALTITUDE = 82000.0
SHIP_ECC = 0.001
SHIP_AT_UT = 1800.0
# Copy 5 stands at 45.29 deg (inertial) then, 80.3 km up; the ship 1.26 deg, 15 km, behind it.
SHIP_INERTIAL_LONGITUDE_AT_UT = 44.03
SHIP_PERIAPSIS_INERTIAL_LONGITUDE = 44.03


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


def ship_elements():
    """(SMA, ECC, mean anomaly at SHIP_AT_UT) of the ship's orbit."""
    nu = math.radians(SHIP_INERTIAL_LONGITUDE_AT_UT - SHIP_PERIAPSIS_INERTIAL_LONGITUDE)
    e_anom = 2.0 * math.atan2(math.sqrt(1.0 - SHIP_ECC) * math.sin(nu / 2.0),
                              math.sqrt(1.0 + SHIP_ECC) * math.cos(nu / 2.0))
    return pod.KERBIN_RADIUS + SHIP_ALTITUDE, SHIP_ECC, e_anom - SHIP_ECC * math.sin(e_anom)


def _put_ship_in_orbit(text: str) -> str:
    """The active vessel's node (the capsule) from the ground to the orbit of ship_elements."""
    index = int(re.search(r"\n\t\tactiveVessel = ([0-9]+)\n", text).group(1))
    spans = [m.span() for m in _VESSEL_RE.finditer(text)]
    start, end = spans[index]
    vessel = text[start:end] + "\n"
    if pod._value(vessel, "persistentId", 3) != SHIP_PID:
        raise SystemExit("the active vessel of %s is not the capsule %s" % (SOURCE, SHIP_PID))
    save_ut = pod.source_save_ut(text)
    sma, ecc, mna_then = ship_elements()
    mna = (mna_then + pod.mean_motion(sma) * (save_ut - SHIP_AT_UT)) % (2.0 * math.pi)
    nu = pod.true_anomaly(mna, ecc)
    radius = sma * (1.0 - ecc * ecc) / (1.0 + ecc * math.cos(nu))
    lan = float(pod._value(vessel, "LAN", 4))
    lpe = (SHIP_PERIAPSIS_INERTIAL_LONGITUDE - lan) % 360.0
    lat = math.degrees(math.asin(math.sin(math.radians(float(pod._value(vessel, "INC", 4))))
                                 * math.sin(math.radians(lpe) + nu)))
    lon = (SHIP_PERIAPSIS_INERTIAL_LONGITUDE + math.degrees(nu) - pod.rotation_angle(save_ut)) % 360.0
    if lon > 180.0:
        lon -= 360.0
    for key, value, depth in (
            ("sit", "ORBITING", 3), ("landed", "False", 3), ("splashed", "False", 3), ("hgt", "-1", 3),
            ("lat", pod._fmt(lat), 3), ("lon", pod._fmt(lon), 3), ("alt", pod._fmt(radius - pod.KERBIN_RADIUS), 3),
            ("SMA", pod._fmt(sma), 4), ("ECC", pod._fmt(ecc), 4), ("LPE", pod._fmt(lpe), 4),
            ("MNA", pod._fmt(mna), 4)):
        vessel = pod._set(vessel, key, value, depth)
    return text[:start] + vessel[:-1] + text[end:]


def derive_sfs(source_bytes: bytes) -> bytes:
    text = source_bytes.decode("utf-8")
    start, end = recording_span(text, LOOPED_ID)
    body = text[start:end]
    if "loopTimeUnit" in body:
        raise SystemExit("the looped node carries a loopTimeUnit; the period would not read as seconds")
    body = _replace_value_line(body, SOURCE_LOOP_LINE, TARGET_LOOP_LINE)
    body = _replace_value_line(body, SOURCE_PERIOD_LINE, TARGET_PERIOD_LINE)
    return _put_ship_in_orbit(text[:start] + body + text[end:]).encode("utf-8")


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
