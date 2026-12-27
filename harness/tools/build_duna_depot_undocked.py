#!/usr/bin/env python3
"""Derive `duna-depot-undocked` from `interbody-route-recorded` BY CONSTRUCTION.

WHY THIS FIXTURE EXISTS. Plan row T5.0d (docs/dev/done/plans/plan-routes-1-0-6.md) needs one
recorded flight that leaves the pad at Kerbin, docks with a station round Duna, moves
cargo, undocks and GOES ON. The first four parts are already recorded: the tree
`Duna Supply 1` of the owner's save `interbody-route-recorded` (launch UT 63825684.6, dock
with `Depot Station Duna I` UT 72353218.8, undock UT 72353267.2). In that save the clock
stands 15 million seconds later, with three other flights in it. This fixture is the same
save at UT 72353500, just after the recorded undock, with that one flight in it, so a lane
that flies the ship on (lanes DSL-1 and DSI-1) appends a short last part to a whole trip.

WHY UT 72353500. Every recording of the kept tree has ended (the last, the spent booster's,
ends at 72353497.08), so the tree is a finished flight to Parsek. The two live orbits are
the source's own, untouched by the player since the undock: propagated back they put the
ship 14 m from the station at the recorded undock and 117 m at this UT.

WHAT CHANGES, and nothing else does:
  - FLIGHTSTATE: the UT, the active vessel, and only the three vessels the kept tree
    spawned stay (ship, station, spent booster in Kerbin orbit). Each gets lastUT = the
    host UT, met = UT - lct, and its ORBIT re-epoched to the host UT (same conic). An action
    group whose cooldown ends after the host UT gets none: stock refuses to switch such a
    group until then, and SAS stuck on keeps MechJeb from turning the ship to its burn.
  - ROSTER: a kerbal assigned to a dropped vessel reads Available.
  - ParsekScenario: the kept tree, its MISSION and folder rows, and the two kerbal slots of
    the kept crews. Dropped: the three other trees, every ROUTES / DISMISSED row, the stale
    SWITCH_SEGMENT_SESSION and the milestone states (all of dropped or later flying).
  - Parsek/Recordings: the kept tree's sidecars, byte for byte.
  - Parsek/GameState: baseline_0, the ledger rows up to the host UT that belong to the kept
    tree or to no flight, and empty event and milestone files.

Run `python harness/tools/build_duna_depot_undocked.py` to (re)write the fixture and
`--check` to compare it with a fresh derivation; `harness/lib/test_duna_depot_undocked.py`
runs the check in-process.

Stdlib only; ASCII only; no em dashes.
"""
from __future__ import annotations

import argparse
import math
import os
import re
import shutil
import sys
from typing import Dict, List, Tuple

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SAVES = os.path.join(HARNESS_ROOT, "fixtures", "saves")
SOURCE = "interbody-route-recorded"
TARGET = "duna-depot-undocked"
SOURCE_DIR = os.path.join(SAVES, SOURCE)
TARGET_DIR = os.path.join(SAVES, TARGET)

HOST_UT = 72353500.0
TREE_ID = "3daf0cff159d413794c626137cd81002"
TREE_NAME = "Duna Supply 1"
SHIP_PID = "1567898946"
STATION_PID = "1413036399"
BOOSTER_PID = "2848577602"
KEPT_PIDS = (STATION_PID, BOOSTER_PID, SHIP_PID)
KEPT_CREW = ("Franson Kerman", "Grapond Kerman")
KEPT_SLOT_OWNERS = ("Elnard Kerman", "Hayfal Kerman")
# Stock gravitational parameters, as mlib's body table carries them (by ORBIT REF).
MU = {"1": 3.5316e12, "6": 3.0136321e11}

Node = Tuple[str, int, int]


def _read(path: str) -> bytes:
    with open(path, "rb") as fh:
        return fh.read()


def children(lines: List[str], start: int, end: int) -> List[Node]:
    """(name, first line, one past the last) of each child node in lines[start:end)."""
    out: List[Node] = []
    i = start
    while i < end - 1:
        if lines[i + 1].strip() == "{" and "=" not in lines[i]:
            close = lines[i + 1].replace("{", "}")
            j = lines.index(close, i + 2)
            out.append((lines[i].strip(), i, j + 1))
            i = j + 1
        else:
            i += 1
    return out


def value(block: List[str], key: str) -> str:
    hits = [l for l in block if l.strip().startswith(key + " = ")]
    if not hits:
        raise SystemExit("no %s in %r" % (key, block[0].strip()))
    return hits[0].split(" = ", 1)[1]


def set_line(block: List[str], key: str, new: str) -> None:
    """Rewrite the block's FIRST ``key``, which is the node's own one."""
    for i, l in enumerate(block):
        if l.strip().startswith(key + " = "):
            block[i] = l[:l.index(key)] + key + " = " + new
            return
    raise SystemExit("no %s in %r" % (key, block[0].strip()))


def _filter(lines: List[str], node: Node, keep) -> List[str]:
    """The node with each child ``keep(name, block)`` returns no block for dropped."""
    _name, start, end = node
    out = lines[start:start + 2]
    i = start + 2
    for name, a, b in children(lines, start + 2, end - 1):
        out += lines[i:a]
        block = keep(name, lines[a:b])
        out += block or []
        i = b
    return out + lines[i:end]


def _no_later_cooldowns(block: List[str]) -> None:
    """Zero every action group cooldown (`SAS = True, <UT it may be switched again>`) after the host UT."""
    at = next(i for i, l in enumerate(block) if l.strip() == "ACTIONGROUPS")
    for i in range(at + 2, block.index(block[at + 1].replace("{", "}"), at + 2)):
        state, until = block[i].rsplit(", ", 1)
        if float(until) > HOST_UT:
            block[i] = state + ", 0"


def _vessel(block: List[str]) -> List[str]:
    out = list(block)
    _no_later_cooldowns(out)
    lct = float(value(out, "lct"))
    set_line(out, "lastUT", "%r" % HOST_UT)
    set_line(out, "met", "%r" % (HOST_UT - lct))
    at = next(i for i, l in enumerate(out) if l.strip() == "ORBIT")
    orbit = out[at:out.index("\t\t\t}", at)]
    mu = MU[value(orbit, "REF")]
    n = math.sqrt(mu / float(value(orbit, "SMA")) ** 3)
    mna = float(value(orbit, "MNA")) + n * (HOST_UT - float(value(orbit, "EPH")))
    # Printed to a micro-radian (0.6 m here), so the bytes do not depend on the libm.
    set_line(orbit, "MNA", "%.6f" % (mna % (2.0 * math.pi)))
    set_line(orbit, "EPH", "%r" % HOST_UT)
    out[at:at + len(orbit)] = orbit
    return out


def _keep_vessel(name: str, block: List[str]):
    if name != "VESSEL":
        return block
    return _vessel(block) if value(block, "persistentId") in KEPT_PIDS else None


def _keep_kerbal(name: str, block: List[str]):
    out = list(block)
    if (name == "KERBAL" and value(out, "state") == "Assigned"
            and value(out, "name") not in KEPT_CREW):
        set_line(out, "state", "Available")
        set_line(out, "idx", "-1")
    return out


def _keep_parsek(name: str, block: List[str]):
    if name == "RECORDING_TREE":
        return block if value(block, "id") == TREE_ID else None
    if name == "MISSION":
        return block if value(block, "treeId") == TREE_ID else None
    whole: Node = (name, 0, len(block))
    if name == "KERBAL_SLOTS":
        return _filter(block, whole, lambda _n, b: b if value(b, "owner")
                       in KEPT_SLOT_OWNERS else None)
    if name == "CREW_REPLACEMENTS":
        return _filter(block, whole, lambda _n, b: b if value(b, "original")
                       in KEPT_SLOT_OWNERS else None)
    if name == "GROUP_HIERARCHY":
        return _filter(block, whole, lambda _n, b: b if value(b, "parent")
                       == TREE_NAME else None)
    return None


def derive_sfs(source: bytes) -> Tuple[bytes, List[str]]:
    """(the target persistent.sfs, the kept recording ids)."""
    lines = source.decode("utf-8").split("\n")
    end = len(lines) - 1
    while lines[end] != "}":
        end -= 1
    ids: List[str] = []

    def keep(name: str, block: List[str]):
        if name == "SCENARIO" and value(block, "name") == "ParsekScenario":
            out = _filter(block, (name, 0, len(block)), _keep_parsek)
            set_line(out, "gameStateEventCount", "0")
            ids.extend(l.split(" = ")[1] for l in out
                       if l.startswith("\t\t\t\trecordingId = "))
            return out
        if name == "FLIGHTSTATE":
            out = _filter(block, (name, 0, len(block)), _keep_vessel)
            set_line(out, "UT", "%r" % HOST_UT)
            pids = [l.split(" = ")[1] for l in out if l.startswith("\t\t\tpersistentId = ")]
            if sorted(pids) != sorted(KEPT_PIDS):
                raise SystemExit("kept vessels %s" % pids)
            set_line(out, "activeVessel", str(pids.index(SHIP_PID)))
            return out
        if name == "ROSTER":
            return _filter(block, (name, 0, len(block)), _keep_kerbal)
        return block

    out = _filter(lines, ("GAME", 0, end + 1), keep) + lines[end + 1:]
    set_line(out, "Title", "%s (SANDBOX)" % TARGET)
    set_line(out, "Description",
             "Parsek autotest fixture (derived by build_duna_depot_undocked.py: a ship that "
             "has just undocked from a station round Duna).")
    return "\n".join(out).encode("utf-8"), ids


def derive_ledger(source: bytes, ids: List[str]) -> bytes:
    lines = source.decode("ascii").split("\r\n")

    def keep(_name: str, block: List[str]):
        rec = [l.split(" = ")[1] for l in block if l.strip().startswith("recordingId = ")]
        ut = float(value(block, "ut"))
        return block if (rec and rec[0] in ids) or (not rec and ut == 0.0) else None

    # The file has no root braces: wrap it for the walker, then unwrap.
    wrapped = ["ROOT", "{"] + lines + ["}"]
    return "\r\n".join(_filter(wrapped, ("ROOT", 0, len(wrapped)), keep)[2:-1]).encode("ascii")


def derive_loadmeta(source: bytes) -> bytes:
    text = source.decode("ascii")
    for key, new in (("vesselCount", str(len(KEPT_PIDS))), ("UT", "%r" % HOST_UT)):
        text, n = re.subn(r"(?m)^%s = [^\r\n]*" % key, "%s = %s" % (key, new), text)
        if n != 1:
            raise SystemExit("loadmeta %s: %d lines" % (key, n))
    return text.encode("ascii")


def build_files() -> Dict[str, bytes]:
    sfs, ids = derive_sfs(_read(os.path.join(SOURCE_DIR, "persistent.sfs")))
    files: Dict[str, bytes] = {
        "persistent.sfs": sfs,
        "persistent.loadmeta": derive_loadmeta(
            _read(os.path.join(SOURCE_DIR, "persistent.loadmeta")))}
    for dirpath, _dirs, names in os.walk(SOURCE_DIR):
        for name in names:
            rel = os.path.relpath(os.path.join(dirpath, name), SOURCE_DIR).replace(os.sep, "/")
            data = _read(os.path.join(dirpath, name))
            if rel.startswith("Parsek/Recordings/"):
                if re.split(r"[._]", name, maxsplit=1)[0] in ids:
                    files[rel] = data
            elif rel == "Parsek/GameState/ledger.pgld":
                files[rel] = derive_ledger(data, ids)
            elif rel in ("Parsek/GameState/events.pgse", "Parsek/GameState/milestones.pgsm"):
                files[rel] = b"version = 1\r\n"
            elif rel == "Parsek/GameState/baseline_0.pgsb" or rel.startswith("AddOns/"):
                files[rel] = data
    return dict(sorted(files.items()))


def check() -> List[str]:
    """Differences between a fresh derivation and the committed bytes (empty = OK)."""
    problems = []
    files = build_files()
    committed = {}
    for root, _dirs, names in os.walk(TARGET_DIR):
        for n in names:
            path = os.path.join(root, n)
            committed[os.path.relpath(path, TARGET_DIR).replace(os.sep, "/")] = _read(path)
    for rel in sorted(set(files) | set(committed)):
        if rel not in committed:
            problems.append("missing %s/%s" % (TARGET, rel))
        elif rel not in files:
            problems.append("unexpected file in %s: %s" % (TARGET, rel))
        elif files[rel] != committed[rel]:
            problems.append("%s/%s differs from a fresh derivation" % (TARGET, rel))
    return problems


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n", 1)[0])
    parser.add_argument("--check", action="store_true",
                        help="compare the committed fixture with a fresh derivation")
    if parser.parse_args(argv).check:
        problems = check()
        for p in problems:
            print("DRIFT: " + p)
        print("%s: %s" % (TARGET, "OK" if not problems else "%d problem(s)" % len(problems)))
        return 1 if problems else 0
    files = build_files()
    if os.path.isdir(TARGET_DIR):
        shutil.rmtree(TARGET_DIR)
    for rel, data in files.items():
        path = os.path.join(TARGET_DIR, rel)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as fh:
            fh.write(data)
    print("wrote %d file(s) under %s" % (len(files), TARGET_DIR))
    return 0


if __name__ == "__main__":
    sys.exit(main())
