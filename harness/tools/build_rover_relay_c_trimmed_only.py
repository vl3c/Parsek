#!/usr/bin/env python3
"""Build the committed `rover-relay-c-trimmed-only` fixture BY CONSTRUCTION (no KSP launch).

WHY THIS EXISTS. No committed recording is a flight that is refused as a supply route while a
part of it would qualify: of the 150 trees under `fixtures/saves`, 15 hold a completed dock on
the source path and all 15 are eligible whole (measured 2026-12-22). Lane RVR-26 needs one.

THE DOCK THAT MAKES THE FLIGHT REFUSED IS EDITED IN, NOT FLOWN. `rover-relay-c-recorded` is a
real drive (rover C: launch, load at B, deliver at A, `build_rover_relay_c_recorded.py`). This
tool copies it and adds ONE cargo window to the launch recording: a dock at UT 140, on the way
from the runway to B, whose undock was never recorded. A fuel gain inside a window with no end
has no recorded source, so the whole flight is refused (`UntrackedCargoGain`) and so is every
part that starts at the launch. The part from B to A does not contain that dock and still
qualifies.

THE EDITS, against the source (read, never modified):

  1. `persistent.sfs`: `Title` and `Description` name this fixture and this builder, and the
     launch recording 8604fbc7 of tree 88c012a6 gains a ROUTE_CONNECTION_WINDOWS node after
     its ROUTE_RUN_MANIFEST, with one WINDOW: windowId, dockUT, transferTargetPid,
     transferKind, transferEndpointSituation. No `undockUT` key: that is how the recorder
     writes a dock whose undock it never saw.
  2. Nothing else. Every other file is the source's byte for byte.

The window names a vessel pid that exists nowhere in the save, so it can never be read as a
visit to A or B.

Usage:
    python harness/tools/build_rover_relay_c_trimmed_only.py           # write the fixture
    python harness/tools/build_rover_relay_c_trimmed_only.py --check   # re-derive, compare bytes

`harness/lib/test_build_rover_relay_c_trimmed_only.py` runs the check in-process.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import os
import shutil
import sys
from typing import Dict, List

_HERE = os.path.dirname(os.path.abspath(__file__))
_SAVES = os.path.join(os.path.dirname(_HERE), "fixtures", "saves")

SOURCE = "rover-relay-c-recorded"
TARGET = "rover-relay-c-trimmed-only"
SFS = "persistent.sfs"

TREE_ID = "88c012a6eed94bf09ff73397a4a31410"
LAUNCH_RECORDING_ID = "8604fbc77d54482eae83424b7e401954"
OPEN_DOCK_UT = 140
OPEN_DOCK_PID = 555000555
WINDOW_ID = "dock-%d-target-%d" % (OPEN_DOCK_UT, OPEN_DOCK_PID)
DESCRIPTION = ("Parsek autotest fixture (rover-relay-c-recorded with one unfinished dock edited in "
               "by harness/tools/build_rover_relay_c_trimmed_only.py).")


def _window_lines(indent: str) -> List[str]:
    t = "\t"
    return [indent + line for line in (
        "ROUTE_CONNECTION_WINDOWS",
        "{",
        t + "WINDOW",
        t + "{",
        t + t + "windowId = %s" % WINDOW_ID,
        t + t + "dockUT = %d" % OPEN_DOCK_UT,
        t + t + "transferTargetPid = %d" % OPEN_DOCK_PID,
        t + t + "transferKind = DockingPort",
        t + t + "transferEndpointSituation = 1",
        t + "}",
        "}",
    )]


def _node_end(lines: List[str], start: int) -> int:
    """Index of the closing brace of the node whose header line is `start`."""
    indent = lines[start][:len(lines[start]) - len(lines[start].lstrip("\t"))]
    for i in range(start + 1, len(lines)):
        if lines[i] == indent + "}":
            return i
    raise SystemExit("unterminated node at line %d" % (start + 1))


def _replace_once(lines: List[str], old: str, new: str) -> None:
    if lines.count(old) != 1:
        raise SystemExit("expected exactly one line %r, found %d" % (old, lines.count(old)))
    lines[lines.index(old)] = new


def edit_sfs(data: bytes) -> bytes:
    if b"\r" in data:
        raise SystemExit("the source save is expected to be LF")
    lines = data.decode("utf-8").split("\n")
    _replace_once(lines, "\tTitle = %s (SANDBOX)" % SOURCE, "\tTitle = %s (SANDBOX)" % TARGET)
    _replace_once(lines, "\tDescription = No description available.", "\tDescription = " + DESCRIPTION)

    id_line = "\t\t\t\trecordingId = " + LAUNCH_RECORDING_ID
    if lines.count(id_line) != 1:
        raise SystemExit("launch recording %s not found exactly once" % LAUNCH_RECORDING_ID)
    header = lines.index(id_line) - 2
    if lines[header] != "\t\t\tRECORDING":
        raise SystemExit("unexpected layout above the launch recording")
    end = _node_end(lines, header)
    body = lines[header:end]
    if "\t\t\t\ttreeId = " + TREE_ID not in body:
        raise SystemExit("the launch recording is not of tree %s" % TREE_ID)
    if any(line.strip() == "ROUTE_CONNECTION_WINDOWS" for line in body):
        raise SystemExit("the launch recording already carries cargo windows")
    manifest = header + body.index("\t\t\t\tROUTE_RUN_MANIFEST")
    at = _node_end(lines, manifest) + 1
    lines[at:at] = _window_lines("\t\t\t\t")
    return "\n".join(lines).encode("utf-8")


def _files(root: str) -> List[str]:
    out = []
    for dirpath, _dirs, names in os.walk(root):
        for name in names:
            out.append(os.path.relpath(os.path.join(dirpath, name), root).replace(os.sep, "/"))
    return sorted(out)


def _read(*parts: str) -> bytes:
    with open(os.path.join(*parts), "rb") as fh:
        return fh.read()


def build_all() -> Dict[str, bytes]:
    """Relative path -> bytes of the whole fixture."""
    root = os.path.join(_SAVES, SOURCE)
    files = {rel: _read(root, rel) for rel in _files(root)}
    files[SFS] = edit_sfs(files[SFS])
    return files


def committed_problems() -> List[str]:
    """Differences between a fresh build and the committed fixture (empty = OK)."""
    target = os.path.join(_SAVES, TARGET)
    if not os.path.isdir(target):
        return ["missing fixture directory %s" % TARGET]
    want = build_all()
    have = set(_files(target))
    problems = ["unexpected file %s" % rel for rel in sorted(have - set(want))]
    problems += ["missing %s" % rel for rel in sorted(set(want) - have)]
    problems += ["drift in %s" % rel for rel in sorted(have & set(want)) if _read(target, rel) != want[rel]]
    return problems


def write() -> None:
    files = build_all()
    target = os.path.join(_SAVES, TARGET)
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
        print("DRIFT: %s" % p)
    print("%s: %s" % (TARGET, "OK" if not problems else "FAIL"))
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
