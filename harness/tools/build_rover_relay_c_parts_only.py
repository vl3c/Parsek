#!/usr/bin/env python3
"""Build the committed `rover-relay-c-parts-only` fixture BY CONSTRUCTION (no KSP launch).

WHY THIS EXISTS. No committed recording is a supply flight that moves stored parts and no
resource: every recorded dock that moved a part moved LiquidFuel or Ore too. Lane RVR-33 needs
one, because the all-parts run takes paths of its own (a stop with an empty resource list, a
hold that can only name a part).

THE FUEL TRANSFERS ARE EDITED OUT, THE PARTS ARE AS FLOWN. `rover-relay-c-recorded` is a real
drive: rover C docks with B, takes 154.4 LiquidFuel and three stored parts, docks with A and
leaves 200 LiquidFuel and four stored parts. This tool copies it and writes the LiquidFuel
amounts a drive without the two fuel transfers would have recorded: C, B and A each hold 200 of
400 at the launch and the drives burn none (354.4 before and after B to A), so each half reads 200
before and after every dock, and each docked pair reads 400.

THE EDITS, against the source (read, never modified), all in `persistent.sfs`:

  1. `Title` and `Description` name this fixture and this builder.
  2. LiquidFuel in the three recordings of tree 88c012a6 that follow the first dock
     (39ac117a docked at B, 5c847692 the drive to A, b9df0ee0 docked at A): their
     RESOURCE_MANIFEST, ROUTE_ORIGIN_PROOF, ROUTE_RUN_MANIFEST and connection window values.
  3. Nothing else. Every stored part entry, every other line and every other file is the
     source's byte for byte. The ships in FLIGHTSTATE keep what they hold.

Usage:
    python harness/tools/build_rover_relay_c_parts_only.py           # write the fixture
    python harness/tools/build_rover_relay_c_parts_only.py --check   # re-derive, compare bytes

`harness/lib/test_build_rover_relay_c_parts_only.py` runs the check in-process.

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
TARGET = "rover-relay-c-parts-only"
SFS = "persistent.sfs"

TREE_ID = "88c012a6eed94bf09ff73397a4a31410"
RESOURCE = "LiquidFuel"
DESCRIPTION = ("Parsek autotest fixture (rover-relay-c-recorded with its two fuel transfers edited out "
               "by harness/tools/build_rover_relay_c_parts_only.py).")

# recording id -> {(enclosing node, key): (value in the source, value written)}. The enclosing
# node is the one that holds the RESOURCE entry. Each pair must be found exactly once.
_ONE = "354.3999999999952"
EDITS = {
    # Docked at B: 400 together, and C drives away with the 200 it came with.
    "39ac117a8a8b4d61b1296983e7d538a8": {
        ("RESOURCE_MANIFEST", "endAmount"): ("45.59999999999814", "200"),
        ("ROUTE_RUN_MANIFEST/END_TRANSPORT_RESOURCES", "amount"): ("45.59999999999814", "200"),
        ("UNDOCK_TRANSPORT_RESOURCES", "amount"): (_ONE, "200"),
        ("UNDOCK_ENDPOINT_RESOURCES", "amount"): ("45.59999999999814", "200"),
    },
    # The drive from B to A.
    "5c8476924adb4a1d8bf0215034b69e78": {
        ("RESOURCE_MANIFEST", "startAmount"): (_ONE, "200"),
        ("RESOURCE_MANIFEST", "endAmount"): (_ONE, "200"),
    },
    # Docked at A.
    "b9df0ee00fd84831a0d9619b4e34fc97": {
        ("RESOURCE_MANIFEST", "startAmount"): ("554.3999999999952", "400"),
        ("RESOURCE_MANIFEST", "endAmount"): ("154.39999999999196", "200"),
        ("ROUTE_ORIGIN_PROOF/START_TRANSPORT_RESOURCES", "amount"): (_ONE, "200"),
        ("ROUTE_ORIGIN_PROOF/END_TRANSPORT_RESOURCES", "amount"): (_ONE, "200"),
        ("ROUTE_RUN_MANIFEST/START_TRANSPORT_RESOURCES", "amount"): ("554.3999999999952", "400"),
        ("ROUTE_RUN_MANIFEST/END_TRANSPORT_RESOURCES", "amount"): ("154.39999999999196", "200"),
        ("DOCK_TRANSPORT_RESOURCES", "amount"): (_ONE, "200"),
        ("UNDOCK_TRANSPORT_RESOURCES", "amount"): ("154.39999999999196", "200"),
        ("UNDOCK_ENDPOINT_RESOURCES", "amount"): ("400", "200"),
    },
}


def _replace_once(lines: List[str], old: str, new: str) -> None:
    if lines.count(old) != 1:
        raise SystemExit("expected exactly one line %r, found %d" % (old, lines.count(old)))
    lines[lines.index(old)] = new


def _edit_recording(lines: List[str], recording_id: str, edits) -> None:
    id_line = "\t\t\t\trecordingId = " + recording_id
    if lines.count(id_line) != 1:
        raise SystemExit("recording %s not found exactly once" % recording_id)
    header = lines.index(id_line) - 2
    if lines[header] != "\t\t\tRECORDING":
        raise SystemExit("unexpected layout above recording %s" % recording_id)
    done = set()
    path: List[str] = []   # node names below the RECORDING, innermost last
    name = None
    tree_seen = False
    for i in range(header + 2, len(lines)):
        text = lines[i].strip()
        if text == "{":
            path.append(lines[i - 1].strip())
            name = None
        elif text == "}":
            if not path:
                break
            path.pop()
        elif not path:
            tree_seen = tree_seen or text == "treeId = " + TREE_ID
        elif path[-1] == "RESOURCE" and " = " in text:
            key, value = text.split(" = ", 1)
            if key == "name":
                name = value
            elif name == RESOURCE:
                parents = "/".join(path[:-1])
                for (where, want_key), (old, new) in edits.items():
                    if key != want_key or not ("/" + parents).endswith("/" + where):
                        continue
                    if (where, key) in done or value != old:
                        raise SystemExit("%s %s/%s: expected one %s, found %s"
                                         % (recording_id, where, key, old, value))
                    done.add((where, key))
                    lines[i] = lines[i][:-len(old)] + new
    if not tree_seen:
        raise SystemExit("recording %s is not of tree %s" % (recording_id, TREE_ID))
    if done != set(edits):
        raise SystemExit("%s: not found %s" % (recording_id, sorted(set(edits) - done)))


def edit_sfs(data: bytes) -> bytes:
    if b"\r" in data:
        raise SystemExit("the source save is expected to be LF")
    lines = data.decode("utf-8").split("\n")
    _replace_once(lines, "\tTitle = %s (SANDBOX)" % SOURCE, "\tTitle = %s (SANDBOX)" % TARGET)
    _replace_once(lines, "\tDescription = No description available.", "\tDescription = " + DESCRIPTION)
    for recording_id, edits in EDITS.items():
        _edit_recording(lines, recording_id, edits)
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
