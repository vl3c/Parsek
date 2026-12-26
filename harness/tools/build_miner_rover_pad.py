#!/usr/bin/env python3
"""Build the committed `miner-rover-pad` fixture BY CONSTRUCTION (a miner that starts as a launch).

WHY THIS FIXTURE EXISTS. The clamp half of the mining start (todo ROUTES-FINISH-1-0-6 B11,
`docs/dev/done/plans/plan-routes-1-0-6.md` T5.0e and T5.11) needs a flight that starts at the space
center with cargo aboard, mines more of it and delivers both: its route starts at the KSC, and
trimmed to the mining site it may deliver only what the drills brought up. Every committed miner
starts LANDED with empty tanks, so its route has a harvest origin from the start.

WHAT IS EDITED in the committed `miner-rover-depot` save, and nothing else:
  * the miner (VESSEL index 0, active): `sit` LANDED -> PRELAUNCH and `launchedFrom` Runway ->
    LaunchPad. A recording started on a PRELAUNCH vessel takes its launch site from
    `FlightDriver.LaunchSiteName` (`FlightRecorder.ShouldCaptureLaunchSite`), whose default in a
    fresh process is LaunchPad, and a launch site is the whole KSC-origin proof
    (`RouteAnalysisEngine.IsKscOriginRecording`);
  * the miner's two RadialOreTanks: Ore 0 -> ORE_PER_TANK each;
  * `Title` and `Description`.
The rover keeps its place, about 1.9 km north-west of the pad: the drills are proven there
(MINE-5b, MINE-16), and nothing says that a drill reaches ore through the pad's own model.

STOCK (decompiled KSP 1.12.5): a drill runs in PRELAUNCH, because
`ModuleResourceHarvester.IsSituationValid` answers true below 500 m of altitude and
`CheckForImpact` asks for scenery alone; and `Vessel.updateSituation` keeps PRELAUNCH until the
vessel moves faster than 2.5 m/s, which MINE-5b's 0.25 m/s drive into the depot never does.

`--check` re-derives and compares every file against the committed bytes;
`harness/lib/test_miner_rover_pad.py` runs it in-process.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import os
import shutil
import sys
from typing import Dict, List

_HERE = os.path.dirname(os.path.abspath(__file__))
SAVES = os.path.join(os.path.dirname(_HERE), "fixtures", "saves")
BASE_DIR = os.path.join(SAVES, "miner-rover-depot")
OUT_DIR = os.path.join(SAVES, "miner-rover-pad")

sys.path.insert(0, _HERE)
import build_miner_rover_depot as depot  # noqa: E402

landed = depot.landed
variants = depot.variants

LF = "\n"
TITLE = "miner-rover-pad (SANDBOX)"
DESCRIPTION = ("Parsek autotest fixture (file-constructed: the mining rover of miner-rover-depot "
               "standing as a launch, with some ore aboard).")
ORE_PER_TANK = 20
ORE_ABOARD = 2 * ORE_PER_TANK


def _replace_once(block: List[str], old: str, new: str) -> None:
    hits = [i for i, l in enumerate(block) if l == old]
    assert len(hits) == 1, "%r found %d times" % (old, len(hits))
    block[hits[0]] = new


def build_miner(miner: List[str]) -> List[str]:
    out = list(miner)
    _replace_once(out, "\t\t\tsit = LANDED", "\t\t\tsit = PRELAUNCH")
    _replace_once(out, "\t\t\tlaunchedFrom = Runway", "\t\t\tlaunchedFrom = LaunchPad")
    ore = [i for i, l in enumerate(out) if l == "\t\t\t\t\tname = Ore"]
    assert len(ore) == 2, "ore tanks: %d" % len(ore)
    for i in ore:
        assert out[i + 1] == "\t\t\t\t\tamount = 0", out[i + 1]
        out[i + 1] = "\t\t\t\t\tamount = %d" % ORE_PER_TANK
    return out


def build_sfs() -> str:
    text = landed._read(os.path.join(BASE_DIR, "persistent.sfs"))
    assert "\r" not in text, "miner-rover-depot is committed LF"
    lines = text.split(LF)
    blocks = landed.vessel_blocks(lines)
    assert [b[2] for b in blocks] == [landed.ROVER_NAME, landed.PROBE_NAME, depot.DEPOT_NAME]
    start, end, _ = blocks[0]
    lines[start:end] = build_miner(lines[start:end])
    _replace_once(lines, "\tTitle = " + depot.TITLE, "\tTitle = " + TITLE)
    _replace_once(lines, "\tDescription = " + depot.DESCRIPTION, "\tDescription = " + DESCRIPTION)
    return LF.join(lines)


def expected_files() -> Dict[str, bytes]:
    files = {}
    for root, _dirs, names in os.walk(BASE_DIR):
        for name in names:
            path = os.path.join(root, name)
            rel = os.path.relpath(path, BASE_DIR).replace(os.sep, "/")
            files[rel] = landed._read_bytes(path)
    files["persistent.sfs"] = build_sfs().encode("utf-8")
    return files


def committed_problems() -> List[str]:
    want = expected_files()
    have = {}
    for root, _dirs, names in os.walk(OUT_DIR):
        for name in names:
            path = os.path.join(root, name)
            have[os.path.relpath(path, OUT_DIR).replace(os.sep, "/")] = landed._read_bytes(path)
    return [("missing " if rel not in have else "unexpected " if rel not in want else "drift in ") + rel
            for rel in sorted(set(want) | set(have)) if have.get(rel) != want.get(rel)]


def main(argv: List[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--check", action="store_true",
                    help="re-derive and compare against the committed fixture")
    args = ap.parse_args(argv)
    if args.check:
        problems = committed_problems()
        for p in problems:
            print("DRIFT: " + p)
        print("OK" if not problems else "FAIL")
        return 1 if problems else 0
    if os.path.isdir(OUT_DIR):
        shutil.rmtree(OUT_DIR)
    for rel, data in expected_files().items():
        path = os.path.join(OUT_DIR, rel.replace("/", os.sep))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as fh:
            fh.write(data)
    print("wrote " + OUT_DIR)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
