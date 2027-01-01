#!/usr/bin/env python3
"""Build the committed `depot-route-two-missions` fixture BY CONSTRUCTION (no KSP launch).

WHY THIS EXISTS. Up to 1.0.6 a look at another ship in the scene of the launch, and back, saved one
flight as two missions: the launch in the first, the dock in the second, and neither was a supply
route (todo MINER-ROUTE-NOT-OFFERED). Such saves exist and stay as they are; the game reads the two
as one flight (`Source/Parsek/Recording/JoinedFlight.cs`). No build from now on writes one, so the
save is made here. Lane MINE-21 flies it.

THE FLIGHT IS REAL, THE CUT IS NOT. `depot-route-recorded` is one mission: pad to the orbiting
`Depot`, docked at UT 17478.25. Its launch ship has two recordings, cut at 1734.52 where it left the
atmosphere. Here the second one starts a mission of its own.

THE EDITS, against the source (read, never modified):

  1. `persistent.sfs`, the first mission keeps the launch recording and the six boosters. The
     recording is on no chain any more and ends `Orbiting` (its stored ship says so).
  2. `persistent.sfs`, the second mission is new: the rest of the flight, its root the second
     recording, which starts `Orbiting` with the tanks of the first one's stored ship. The other
     recordings name that root where they named the first piece of the chain.
  3. `<depot>` and `<upper stage>` `.prec` / `.prec.txt`: what they were recorded beside is the
     second mission's root (an id of the same length, replaced in place).
  4. `persistent.sfs`, the orbiting `Depot`: room in its tank for a delivery.
  5. `persistent.sfs`, the stored route is dropped: the lane has the game make it.

Usage:
    python harness/tools/build_depot_route_two_missions.py           # write the fixture
    python harness/tools/build_depot_route_two_missions.py --check   # re-derive, compare

`harness/lib/test_build_depot_route_two_missions.py` runs the check in-process; what the mod reads
off the result is held by the C# suite (`JoinedFlightFixtureTests`).

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import os
import re
import shutil
import sys
from typing import Dict, List, Tuple

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import build_depot_route_ground_stop_derived as base  # noqa: E402  (the same source and station)

SOURCE = base.SOURCE
TARGET = "depot-route-two-missions"
SFS = base.SFS
LAUNCH_TREE = base.TREE_ID
LAUNCH_ID = base.LAUNCH_ID
ROOT_ID = "a85a7ae00da043c28e13fe221630ce85"
DEPOT_ID = "0c8ec58d618246e38eafedc116a262c8"
UPPER_STAGE_ID = "8b036c83624b44e6b531f03990d31b5e"
LATER_TREE = "2b7c1d5e90f34a6c8d1e4f7a0b3c6d92"
LATER_GROUP = "Kerbal X #3"
CUT_UT = 1734.5198414792137
DESCRIPTION = ("Parsek autotest fixture (depot-route-recorded with its flight saved as two missions, "
               "made by harness/tools/build_depot_route_two_missions.py).")
RESOURCES = ("MonoPropellant", "Ablator", "LiquidFuel", "Oxidizer")


def _refuse(message: str) -> None:
    raise SystemExit(message)


def _blocks(lines: List[str]) -> Tuple[List[str], List[List[str]]]:
    """(value lines, child nodes) of a node body."""
    values, nodes, i = [], [], 0
    while i < len(lines):
        if i + 1 < len(lines) and lines[i + 1].strip() == "{":
            end = base._node_end(lines, i)
            nodes.append(lines[i:end + 1])
            i = end + 1
        else:
            values.append(lines[i])
            i += 1
    return values, nodes


def _value(node: List[str], key: str) -> str:
    prefix = "\t\t\t\t%s = " % key
    return next((line[len(prefix):] for line in node if line.startswith(prefix)), "")


def tanks(vessel: bytes) -> List[Tuple[str, float, float]]:
    """The totals of the ship the launch recording ended as."""
    _header, text = base.stocklandingcopy.decode_snapshot(vessel, "the launch recording's ended ship")
    if not re.search(r"\n\s*sit = ORBITING\n", text):
        _refuse("the launch recording's stored ship is not in orbit")
    out = []
    for wanted in RESOURCES:
        rows = re.findall(r"\n\s*name = %s\n\s*amount = (\S+)\n\s*maxAmount = (\S+)" % wanted, text)
        if not rows:
            _refuse("the stored ship holds no %s" % wanted)
        out.append((wanted, sum(float(a) for a, _ in rows), sum(float(m) for _, m in rows)))
    return out


def _manifest_start(node: List[str], held: List[Tuple[str, float, float]]) -> List[str]:
    """The root's manifest, which has the end amounts, with the start amounts put in."""
    text = "\n".join(node)
    for name, amount, maximum in held:
        head = "\t\t\t\t\t\tname = %s\n" % name
        if text.count(head + "\t\t\t\t\t\tendAmount") != 1:
            _refuse("the root's manifest has no %s row with an end amount only" % name)
        text = text.replace(head, head + "\t\t\t\t\t\tstartAmount = %s\n\t\t\t\t\t\tstartMax = %s\n"
                            % (base._num(amount), base._num(maximum)), 1)
    return text.split("\n")


def _to_later(node: List[str], order: int) -> List[str]:
    out = []
    for line in node:
        if line.startswith("\t\t\t\ttreeOrder = "):
            line = "\t\t\t\ttreeOrder = %d" % order
        elif line.startswith("\t\t\t\trecordingGroup = "):
            line = "\t\t\t\trecordingGroup = " + LATER_GROUP
        out.append(line.replace(LAUNCH_TREE, LATER_TREE).replace(LAUNCH_ID, ROOT_ID))
    return out


def split_tree(tree: List[str], held: List[Tuple[str, float, float]]) -> List[str]:
    """The RECORDING_TREE node of the flight as the two nodes of two missions."""
    values, nodes = _blocks(tree[2:-1])
    first, later = [], []
    for node in nodes:
        kind = node[0].strip()
        if kind == "BRANCH_POINT":
            (later if float(_value(node, "ut")) > CUT_UT else first).append(node)
            continue
        if kind != "RECORDING":
            _refuse("unexpected node %s in the tree" % kind)
        rec = _value(node, "recordingId")
        if rec == LAUNCH_ID:
            if any(line.startswith("\t\t\t\tterminalState = ") for line in node):
                _refuse("the launch recording has an end already")
            node = [line for line in node if not line.startswith(("\t\t\t\tchainId = ", "\t\t\t\tchainIndex = "))]
            at = next(i for i, line in enumerate(node) if line.startswith("\t\t\t\texplicitEndUT = "))
            node.insert(at + 1, "\t\t\t\tterminalState = 0")
            first.append(node)
        elif float(_value(node, "explicitStartUT")) < CUT_UT:
            first.append(node)
        else:
            if rec == ROOT_ID:
                node = [line for line in node if not line.startswith(("\t\t\t\tchainId = ", "\t\t\t\tchainIndex = "))]
                at = next(i for i, line in enumerate(node) if line.startswith("\t\t\t\tstartBiome = "))
                node.insert(at + 1, "\t\t\t\tstartSituation = Orbiting")
                node = _manifest_start(node, held)
            later.append(node)
    # The root is the first recording of its mission, as the recorder writes it.
    recs = [n for n in later if n[0].strip() == "RECORDING"]
    recs.sort(key=lambda n: _value(n, "recordingId") != ROOT_ID)
    later = [_to_later(n, i) for i, n in enumerate(recs)] + [
        _to_later(n, 0) for n in later if n[0].strip() == "BRANCH_POINT"]

    def values_of(changes: Dict[str, str], dropped: Tuple[str, ...] = ()) -> List[str]:
        out = []
        for line in values:
            key = line.strip().split(" = ")[0]
            if key not in dropped:
                out.append("\t\t\t%s = %s" % (key, changes[key]) if key in changes else line)
        return out

    head, tail = tree[:2], [tree[-1]]
    return (head + values_of({"activeRecordingId": LAUNCH_ID}) + sum(first, []) + tail
            + head + values_of({"id": LATER_TREE, "rootRecordingId": ROOT_ID,
                                "autoGeneratedRootGroupName": LATER_GROUP},
                               ("autoGeneratedDebrisGroupName",)) + sum(later, []) + tail)


def edit_sfs(data: bytes, held: List[Tuple[str, float, float]]) -> bytes:
    if b"\r" in data:
        _refuse("the source save is expected to be LF")
    if LATER_TREE.encode() in data or LATER_GROUP.encode() in data:
        _refuse("the source already uses the second mission's id or folder")
    lines = data.decode("utf-8").split("\n")
    base._set(lines, 0, 20, "\tTitle = ", "%s (SANDBOX)" % TARGET)
    base._set(lines, 0, 20, "\tDescription = ", DESCRIPTION)
    start = lines.index("\t\t\tid = " + LAUNCH_TREE) - 2
    end = base._node_end(lines, start) + 1
    lines[start:end] = split_tree(lines[start:end], held)
    base._drain_station(lines)
    routes = lines.index("\t\tROUTES")
    del lines[routes:base._node_end(lines, routes) + 1]
    return "\n".join(lines).encode("utf-8")


def build_all() -> Dict[str, bytes]:
    """Relative path -> bytes of the whole fixture."""
    root = os.path.join(base._SAVES, SOURCE)
    files = {rel: base._read(root, rel) for rel in base._files(root)}
    stem = "Parsek/Recordings/"
    files[SFS] = edit_sfs(files[SFS], tanks(files[stem + LAUNCH_ID + "_vessel.craft"]))
    for rec in (DEPOT_ID, UPPER_STAGE_ID):
        for suffix in (".prec", ".prec.txt"):
            blob = files[stem + rec + suffix]
            if LAUNCH_ID.encode() not in blob:
                _refuse("%s%s was not recorded beside the launch ship" % (rec, suffix))
            files[stem + rec + suffix] = blob.replace(LAUNCH_ID.encode(), ROOT_ID.encode())
        # Derived from the .prec it no longer matches; the game makes it again.
        files.pop(stem + rec + ".pann", None)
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
