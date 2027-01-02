#!/usr/bin/env python3
"""Build the committed `miner-launch-lost-record` fixture BY CONSTRUCTION (no KSP launch).

WHY THIS EXISTS. Up to 1.0.6 the recorder dropped its record of the mining when the player left the
ship while it was recorded (todo MINER-ROUTE-NOT-OFFERED). Flights saved that way stay as they are;
the game tells the mining start from the rest of the recording instead
(`Source/Parsek/Logistics/LostMiningRecord.cs`, todo MINER-ROUTE-HAS-NO-MINING-SECTION). No build
from now on writes such a save, so it is made here. Lane MINE-23 reads it.

THE EDIT, against the source (read, never modified): `miner-launch-recorded` without the one
`ROUTE_HARVEST_WINDOWS` node of its launch recording, under a title of its own. The drill events,
the tanks at the launch and at the dock, and every sidecar are the flown ones.

Usage:
    python harness/tools/build_miner_launch_lost_record.py           # write the fixture
    python harness/tools/build_miner_launch_lost_record.py --check   # re-derive, compare

`harness/lib/test_build_miner_launch_lost_record.py` runs the check in-process.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import os
import shutil
import sys
from typing import Dict, List

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import build_depot_route_ground_stop_derived as base  # noqa: E402  (file and node helpers only)

SOURCE = "miner-launch-recorded"
TARGET = "miner-launch-lost-record"
NODE = "\t\t\t\tROUTE_HARVEST_WINDOWS"
DESCRIPTION = ("Parsek autotest fixture (miner-launch-recorded without its mining record, made by "
               "harness/tools/build_miner_launch_lost_record.py).")


def edit_sfs(data: bytes) -> bytes:
    if b"\r" in data:
        raise SystemExit("the source save is expected to be LF")
    lines = data.decode("utf-8").split("\n")
    base._set(lines, 0, 20, "\tTitle = ", "%s (SANDBOX)" % TARGET)
    base._set(lines, 0, 20, "\tDescription = ", DESCRIPTION)
    if lines.count(NODE) != 1:
        raise SystemExit("the source is expected to hold one mining record")
    at = lines.index(NODE)
    del lines[at:base._node_end(lines, at) + 1]
    return "\n".join(lines).encode("utf-8")


def build_all() -> Dict[str, bytes]:
    """Relative path -> bytes of the whole fixture."""
    root = os.path.join(base._SAVES, SOURCE)
    files = {rel: base._read(root, rel) for rel in base._files(root)}
    files[base.SFS] = edit_sfs(files[base.SFS])
    return files


def committed_problems() -> List[str]:
    """Differences between a fresh build and the committed fixture (empty = OK)."""
    target = os.path.join(base._SAVES, TARGET)
    if not os.path.isdir(target):
        return ["missing fixture directory %s" % TARGET]
    want = build_all()
    have = set(base._files(target))
    problems = ["unexpected file %s" % rel for rel in sorted(have - set(want))]
    problems += ["missing %s" % rel for rel in sorted(set(want) - have)]
    problems += ["drift in %s" % rel for rel in sorted(have & set(want))
                 if base._read(target, rel) != want[rel]]
    return problems


def write() -> None:
    files = build_all()
    target = os.path.join(base._SAVES, TARGET)
    if os.path.isdir(target):
        shutil.rmtree(target)
    for rel, data in sorted(files.items()):
        path = os.path.join(target, rel)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as fh:
            fh.write(data)


def main(argv: List[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--check", action="store_true", help="re-derive and compare against the committed fixture")
    args = ap.parse_args(argv)
    if not args.check:
        write()
        print("wrote %s" % TARGET)
        return 0
    problems = committed_problems()
    for p in problems:
        print(p)
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
