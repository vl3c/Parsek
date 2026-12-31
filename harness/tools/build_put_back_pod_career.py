#!/usr/bin/env python3
"""Build the committed `put-back-pod-career` fixture BY CONSTRUCTION (the RLH-11 host).

WHY THIS FIXTURE EXISTS. A ship Parsek put back stands in the world under its own vessel pid
and launch guid. Its recording knows it by `spawnedPid`; when that is lost while the ship
stands on (a rewind onto a save that holds an EARLIER end spawn than memory's stamp clears
the stamp and keeps the ship, `RewindSpawnScope.ScopeSaveStampedEarlierSpawns` "keep earlier
spawn ... as committed history", then `ParsekScenario.ReconcileSpawnStateAfterStrip`), only
the VESSEL_NAMES link row its spawn wrote still ties the two together. The owner's career
save of 2026-12-12 went through that rewind. Builds since then latch a replayed recording in
its save, so no driven rewind reaches the shape, and it is authored here.

THE SOURCE IS `kerbin-splashdown-recorded` (B4's Kerbal X flight, its mk1-3pod capsule with
Jebediah LANDED 1,690 km east of the pad, so stock pays for its recovery), converted to
CAREER by `build_tourist_splashdown_career.convert_to_career` and `build_route_career`'s
ledger and loadmeta recipes, without the tourist.

THE FOUR EDITS after the conversion:
  1. The capsule's VESSEL `pid` (its launch guid) is COPY_GUID, as KSP gives every spawn.
  2. The capsule's VESSEL `persistentId` is COPY_PID, likewise.
  3. The Kerbal X recording's `spawnedPid` line is dropped.
  4. The ParsekScenario node gains the row the spawn writes (`VesselNameStore.EncodeLinks`):
     VESSEL_NAMES { nextSeq = 1  LINK { guid = COPY_GUID  to = RECORDED_GUID  kind = Spawn } }

WHAT IS NOT TOUCHED: every recording sidecar, baseline, milestone and event file, and every
other line of the ParsekScenario node.

`--check` re-derives every file and compares it with the committed bytes;
`harness/lib/test_put_back_pod_career.py` runs it in-process.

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

import build_career_pad_craft as _recipe  # noqa: E402
import build_route_career as _career  # noqa: E402
import build_tourist_splashdown_career as _tourist  # noqa: E402

SAVES = _tourist.SAVES
SOURCE = _tourist.SOURCE
TARGET = "put-back-pod-career"
OUT_DIR = os.path.join(SAVES, TARGET)

TITLE = "%s (CAREER)" % TARGET
DESCRIPTION = ("Parsek autotest fixture (file-constructed: %s converted to CAREER, its capsule "
               "re-keyed as a ship Parsek put back whose recording lost the spawn pid, by "
               "harness/tools/build_put_back_pod_career.py)." % SOURCE)

RECORDING_ID = "28b6e543d67c4d1c9e4763b451c01df5"
RECORDED_GUID = "5493223fe49b42b181998849a9a2aefa"
RECORDED_PID = "2708531065"
COPY_GUID = "b7c41f0e6d2a4c5f9a3e81d05c7f2b64"
COPY_PID = "3414213562"

SFS = _tourist.SFS
LOADMETA = _tourist.LOADMETA
LEDGER = _tourist.LEDGER

LINK_NODE = [
    "\t\tVESSEL_NAMES",
    "\t\t{",
    "\t\t\tnextSeq = 1",
    "\t\t\tLINK",
    "\t\t\t{",
    "\t\t\t\tguid = " + COPY_GUID,
    "\t\t\t\tto = " + RECORDED_GUID,
    "\t\t\t\tkind = Spawn",
    "\t\t\t}",
    "\t\t}",
]


def _replace_once(lines: List[str], old: str, new: List[str]) -> None:
    hits = [i for i, line in enumerate(lines) if line == old]
    if len(hits) != 1:
        raise SystemExit("expected exactly one %r line, found %d" % (old, len(hits)))
    lines[hits[0]:hits[0] + 1] = new


def build_sfs(src: List[str], base: List[str]) -> List[str]:
    out = _tourist.convert_to_career(src, base)
    _recipe.set_top_value(out, "Title", TITLE)
    _recipe.set_top_value(out, "Description", DESCRIPTION)
    if any(COPY_GUID in line or COPY_PID in line for line in out):
        raise SystemExit("the copy's guid or pid is already in the save")
    _replace_once(out, "\t\t\tpid = " + RECORDED_GUID, ["\t\t\tpid = " + COPY_GUID])
    _replace_once(out, "\t\t\tpersistentId = " + RECORDED_PID, ["\t\t\tpersistentId = " + COPY_PID])
    _replace_once(out, "\t\t\t\tspawnedPid = " + RECORDED_PID, [])
    if "\t\tVESSEL_NAMES" in out:
        raise SystemExit("the source already carries VESSEL_NAMES")
    node = _recipe._scenario_node(out, "ParsekScenario")
    if node is None:
        raise SystemExit("no ParsekScenario node")
    out[node[1] - 1:node[1] - 1] = LINK_NODE
    return out


def build_files() -> Dict[str, bytes]:
    base_sfs, _ = _career.read_text(os.path.join(SAVES, _career.BASE_NAME, SFS))
    base_meta, _ = _career.read_text(os.path.join(SAVES, _career.BASE_NAME, LOADMETA))
    root = os.path.join(SAVES, SOURCE)
    files: Dict[str, bytes] = {}
    for dirpath, _dirs, names in os.walk(root):
        for name in names:
            path = os.path.join(dirpath, name)
            rel = os.path.relpath(path, root)
            if rel in (SFS, LOADMETA, LEDGER):
                lines, nl = _career.read_text(path)
                if rel == SFS:
                    lines = build_sfs(lines, base_sfs)
                elif rel == LOADMETA:
                    lines = _career.build_loadmeta(lines, base_meta)
                else:
                    lines, _counts = _career.build_ledger(lines)
                files[rel] = _career.render_text(lines, nl)
            else:
                with open(path, "rb") as fh:
                    files[rel] = fh.read()
    if SFS not in files or LOADMETA not in files or LEDGER not in files:
        raise SystemExit("%s lacks persistent.sfs, persistent.loadmeta or the ledger" % SOURCE)
    return dict(sorted(files.items()))


def verify(files: Dict[str, bytes]) -> List[str]:
    """Post-conditions the RLH-11 lane depends on."""
    lines = files[SFS].decode("utf-8").replace("\r\n", "\n").split("\n")
    problems = list(_career.verify_sfs(lines))
    flight = _career._top_node(lines, "FLIGHTSTATE")
    copies = [v for v in _recipe.child_nodes(lines, flight, "VESSEL")
              if _recipe.get_value(lines, v, "persistentId") == COPY_PID]
    if len(copies) != 1:
        return problems + ["FLIGHTSTATE holds %d vessel(s) with the copy's pid" % len(copies)]
    for key, want in (("pid", COPY_GUID), ("sit", "LANDED"), ("name", _tourist.CAPSULE_NAME)):
        got = _recipe.get_value(lines, copies[0], key)
        if got != want:
            problems.append("the capsule's %s is %r, expected %r" % (key, got, want))
    if "\t\t\t\tcrew = " + _tourist.PILOT not in lines[copies[0][0]:copies[0][1]]:
        problems.append("%s is not in the capsule" % _tourist.PILOT)
    if any(line.strip().startswith("spawnedPid = ") for line in lines):
        problems.append("a recording still knows a spawn pid")
    return problems


def check() -> List[str]:
    files = build_files()
    problems = verify(files)
    for rel, data in files.items():
        path = os.path.join(OUT_DIR, rel)
        if not os.path.isfile(path):
            problems.append("missing committed file: " + rel.replace(os.sep, "/"))
            continue
        with open(path, "rb") as fh:
            if fh.read() != data:
                problems.append("committed file drifted from the builder: " + rel.replace(os.sep, "/"))
    committed = {os.path.relpath(os.path.join(root, n), OUT_DIR)
                 for root, _dirs, names in os.walk(OUT_DIR) for n in names}
    extra = sorted(committed - set(files))
    if extra:
        problems.append("unexpected committed files: %r" % extra)
    return problems


def main(argv: List[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    g = ap.add_mutually_exclusive_group(required=True)
    g.add_argument("--check", action="store_true")
    g.add_argument("--write", action="store_true")
    args = ap.parse_args(argv)
    if args.write:
        files = build_files()
        problems = verify(files)
        if not problems:
            if os.path.isdir(OUT_DIR):
                shutil.rmtree(OUT_DIR)
            for rel, data in files.items():
                path = os.path.join(OUT_DIR, rel)
                os.makedirs(os.path.dirname(path), exist_ok=True)
                with open(path, "wb") as fh:
                    fh.write(data)
            print("wrote %d file(s) under %s" % (len(files), OUT_DIR))
            return 0
    else:
        problems = check()
    for p in problems:
        print("PROBLEM: " + p)
    print("OK" if not problems else "FAIL")
    return 0 if not problems else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
