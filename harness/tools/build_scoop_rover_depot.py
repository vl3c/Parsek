#!/usr/bin/env python3
"""Build the committed `scoop-rover-depot` fixture BY CONSTRUCTION (a rover that scoops gas out of the air).

WHY THIS FIXTURE EXISTS. A gas scoop of SpaceDust gathers cargo without being a stock converter, and
a supply route whose cargo it gathered needs a recorded flight that scoops and delivers (todo
SPACEDUST-SCOOPS-NO-ROUTE, lane MINE-25). No save with such a ship exists.

WHAT IS EDITED in the committed `miner-rover-depot` save, and nothing else:
  * the miner (VESSEL index 0, active) loses its four MiniDrills (as the depot does in
    `build_miner_rover_depot.py`) and gets SpaceDust's 1.25 m atmosphere processor on top of its
    MiniISRU, as part 24. The processor weighs 1.25 t against the 1 t of the drills, in nearly the
    same place along the ship, so the rover stands and drives as MINE-5b's and stays the heavier
    ship of the dock;
  * every RadialOreTank of the miner and of the depot also holds LqdNitrogen and LqdOxygen,
    0 of GAS_PER_TANK each (two resources of the Community Resource Pack; KSP adds to a part every
    resource its saved node names);
  * `Title` and `Description`.

THE PROCESSOR'S PLACE. The rover's up is its local -z. `rotation` is 90 degrees about y, so the
part's +x points up and its surface attach node (-x, 0.625 m from the centre) sits on the MiniISRU.
The intake looks along the part's +x, so the 3 m ray with which SpaceDust looks for something in
front of it goes into the open sky.

THE PROCESSOR'S PART NODE is the miner's first ore tank's with its modules and resources taken out,
one `ModuleSpaceDustHarvester` put in, switched off, and every id derived (sha256 of SEED and a tag).
KSP gives the part its other modules (SystemHeat's loop, the mount switch) from the part file.

On an install without SpaceDust the miner does not load; the lane's profile, modded-nertea, has it.

`--check` re-derives and compares every file against the committed bytes;
`harness/lib/test_scoop_rover_depot.py` runs it in-process.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import hashlib
import os
import shutil
import sys
from typing import Dict, List

_HERE = os.path.dirname(os.path.abspath(__file__))
SAVES = os.path.join(os.path.dirname(_HERE), "fixtures", "saves")
BASE_DIR = os.path.join(SAVES, "miner-rover-depot")
OUT_DIR = os.path.join(SAVES, "scoop-rover-depot")

sys.path.insert(0, _HERE)
import build_miner_rover_depot as depot  # noqa: E402

landed = depot.landed
variants = depot.variants

LF = "\n"
SEED = "scoop-rover-depot/v1"
TITLE = "scoop-rover-depot (SANDBOX)"
DESCRIPTION = ("Parsek autotest fixture (file-constructed: the rover of miner-rover-depot with "
               "SpaceDust's atmosphere processor in place of its drills).")
SCOOP_NAME = "spacedust-atmosphere-processor-125-1"
SCOOP_INDEX = 24
SCOOP_PARENT = 2
PARENT_NAME = "MiniISRU"
SCOOP_POSITION = "0,-1.5,-1.19"
SCOOP_ROTATION = "0,0.707106781,0,0.707106781"
SCOOP_MASS = "1.25"
GASES = ("LqdNitrogen", "LqdOxygen")
GAS_PER_TANK = 200
SCOOP_MODULE = [
    "\t\t\t\tMODULE",
    "\t\t\t\t{",
    "\t\t\t\t\tname = ModuleSpaceDustHarvester",
    "\t\t\t\t\tisEnabled = True",
    "\t\t\t\t\tEnabled = False",
    "\t\t\t\t\tstagingEnabled = True",
    "\t\t\t\t\tEVENTS",
    "\t\t\t\t\t{",
    "\t\t\t\t\t}",
    "\t\t\t\t\tACTIONS",
    "\t\t\t\t\t{",
    "\t\t\t\t\t}",
    "\t\t\t\t\tUPGRADESAPPLIED",
    "\t\t\t\t\t{",
    "\t\t\t\t\t}",
    "\t\t\t\t}",
]


def derive_uint(tag: str) -> int:
    return int(hashlib.sha256((SEED + "|" + tag).encode("ascii")).hexdigest()[:8], 16) or 1


def _name(part: List[str]) -> str:
    return part[2].split(" = ", 1)[1]


def _without_nodes(part: List[str], names) -> List[str]:
    out, i = [], 0
    while i < len(part):
        if part[i] in ["\t\t\t\t" + n for n in names]:
            i = landed._block_end(part, i)
            continue
        out.append(part[i])
        i += 1
    return out


def build_scoop(tank: List[str], used: Dict[str, set]) -> List[str]:
    """The processor's PART node, from the ore tank on the same parent."""
    part = [l for l in _without_nodes(tank, ("MODULE", "RESOURCE"))
            if not l.startswith("\t\t\t\tsym = ")]
    ids = {key: str(derive_uint("scoop|" + key)) for key in ("persistentId", "uid", "cid")}
    for key in ("persistentId", "uid"):
        assert ids[key] not in used[key], key + " collides in the save"
    for key, value in dict(ids, name=SCOOP_NAME, parent=str(SCOOP_PARENT), position=SCOOP_POSITION,
                           rotation=SCOOP_ROTATION, symMethod="Radial", mass=SCOOP_MASS,
                           rTrf=SCOOP_NAME).items():
        depot._set_part(part, key, value)
    srf = depot._part_key(part, "srfN")
    assert part[srf] == "\t\t\t\tsrfN = srfAttach, %d,hex_COLLIDER" % SCOOP_PARENT, part[srf]
    part[srf + 1:srf + 1] = ["\t\t\t\tattN = top, -1", "\t\t\t\tattN = bottom, -1"]
    part[-1:-1] = SCOOP_MODULE
    return part


def with_gas_tanks(vessel: List[str]) -> List[str]:
    """Each ore tank's RESOURCE node again for every gas, empty."""
    out = list(vessel)
    tanks = 0
    for start, end in reversed(variants.part_blocks(vessel)):
        part = out[start:end]
        if _name(part) != depot.ORE_TANK_NAME:
            continue
        tanks += 1
        at = part.index("\t\t\t\tRESOURCE")
        stop = landed._block_end(part, at)
        ore = part[at:stop]
        assert ore[2:5] == ["\t\t\t\t\tname = Ore", "\t\t\t\t\tamount = 0", "\t\t\t\t\tmaxAmount = 75"], ore
        gases = []
        for gas in GASES:
            gases += ore[:2] + ["\t\t\t\t\tname = " + gas, ore[3],
                                "\t\t\t\t\tmaxAmount = %d" % GAS_PER_TANK] + ore[5:]
        out[start + stop:start + stop] = gases
    assert tanks == 2, "ore tanks: %d" % tanks
    return out


def build_miner(miner: List[str], used: Dict[str, set]) -> List[str]:
    out = depot._drop_drills(miner)
    parts = [out[s:e] for s, e in variants.part_blocks(out)]
    assert len(parts) == SCOOP_INDEX and _name(parts[SCOOP_PARENT]) == PARENT_NAME
    tank = next(p for p in parts if _name(p) == depot.ORE_TANK_NAME)
    end = variants.part_blocks(out)[-1][1]
    out[end:end] = build_scoop(tank, used)
    return with_gas_tanks(out)


def _replace_once(lines: List[str], old: str, new: str) -> None:
    hits = [i for i, l in enumerate(lines) if l == old]
    assert len(hits) == 1, "%r found %d times" % (old, len(hits))
    lines[hits[0]] = new


def build_sfs() -> str:
    text = landed._read(os.path.join(BASE_DIR, "persistent.sfs"))
    assert "\r" not in text, "miner-rover-depot is committed LF"
    lines = text.split(LF)
    used = {key: depot._ids(lines, key) for key in ("persistentId", "uid")}
    blocks = landed.vessel_blocks(lines)
    assert [b[2] for b in blocks] == [landed.ROVER_NAME, landed.PROBE_NAME, depot.DEPOT_NAME]
    (m_start, m_end, _), _probe, (d_start, d_end, _) = blocks
    lines[d_start:d_end] = with_gas_tanks(lines[d_start:d_end])
    lines[m_start:m_end] = build_miner(lines[m_start:m_end], used)
    _replace_once(lines, "\tTitle = " + depot.TITLE, "\tTitle = " + TITLE)
    _replace_once(lines, "\tDescription = " + depot.DESCRIPTION, "\tDescription = " + DESCRIPTION)
    return LF.join(lines)


def _files_under(root_dir: str) -> Dict[str, bytes]:
    files = {}
    for root, _dirs, names in os.walk(root_dir):
        for name in names:
            path = os.path.join(root, name)
            files[os.path.relpath(path, root_dir).replace(os.sep, "/")] = landed._read_bytes(path)
    return files


def expected_files() -> Dict[str, bytes]:
    return dict(_files_under(BASE_DIR), **{"persistent.sfs": build_sfs().encode("utf-8")})


def committed_problems() -> List[str]:
    want, have = expected_files(), _files_under(OUT_DIR)
    return [("missing " if rel not in have else "unexpected " if rel not in want else "drift in ") + rel
            for rel in sorted(set(want) | set(have)) if have.get(rel) != want.get(rel)]


def main(argv: List[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--check", action="store_true",
                    help="re-derive and compare against the committed fixture")
    if ap.parse_args(argv).check:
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
    print("scoop part persistentId %d" % derive_uint("scoop|persistentId"))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
