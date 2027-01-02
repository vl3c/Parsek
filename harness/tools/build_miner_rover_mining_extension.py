#!/usr/bin/env python3
"""Build the committed `miner-rover-mining-extension` fixture BY CONSTRUCTION (a miner with a mod's drills).

WHY THIS FIXTURE EXISTS. Stockalike Mining Extension is a parts pack (todo STOCKALIKE-MINING-EXTENSION):
its drills carry stock's modules under their own names and clips. A route from a mining site has to work
with them as it does with stock's drills (MINE-5b), and every committed miner carries stock's.

WHAT IS EDITED in the committed `miner-rover-depot` save, and nothing else:
  * the miner's four `MiniDrill` parts become the mod's 0.625 m drill `SMX.0mStackDrill`: `name`, `rTrf`,
    and no `ModuleCargoPart`, the one module the mod's drill does not have. Identity, place, rotation,
    mass (0.25 t for both) and the stock modules with their state are the base's;
  * their attachment: the mod's drill has a top stack node and no surface attachment, so `attm` is 0,
    `srfN` is empty and `attN = top, 2` names the part they hang on;
  * `Title` and `Description`.
The save names a part of the mod and carries nothing of it. It loads only on the `modded-wheels` install.

STOCK (decompiled KSP 1.12.5): `ProtoPartSnapshot` finds `attN` by node id, and `PartJoint.Create` accepts
a joint whose parent has no node for the child. `ModuleResourceHarvester.CheckForImpact` casts a ray of
`ImpactRange` (5 m here) from the drill's impact transform along its forward axis, which on both drills
points down the drill.

`--check` re-derives and compares every file against the committed bytes;
`harness/lib/test_miner_rover_mining_extension.py` runs it in-process.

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
OUT_DIR = os.path.join(SAVES, "miner-rover-mining-extension")

sys.path.insert(0, _HERE)
import build_miner_rover_depot as depot  # noqa: E402

landed = depot.landed

LF = "\n"
TITLE = "miner-rover-mining-extension (SANDBOX)"
DESCRIPTION = ("Parsek autotest fixture (file-constructed: the mining rover of miner-rover-depot "
               "with the small drills of Stockalike Mining Extension).")
STOCK_DRILL = "MiniDrill"
MOD_DRILL = "SMX.0mStackDrill"
DRILLS = 4
T3, T4, T5 = "\t" * 3, "\t" * 4, "\t" * 5


def _replace_once(block: List[str], old: str, new: str) -> int:
    hits = [i for i, l in enumerate(block) if l == old]
    assert len(hits) == 1, "%r found %d times" % (old, len(hits))
    block[hits[0]] = new
    return hits[0]


def _closing(lines: List[str], start: int, brace: str) -> int:
    """The index after the closing brace of the node whose name line is `start`."""
    return lines.index(brace + "}", start) + 1


def swap_drill(part: List[str]) -> List[str]:
    out = list(part)
    _replace_once(out, T4 + "name = " + STOCK_DRILL, T4 + "name = " + MOD_DRILL)
    _replace_once(out, T4 + "rTrf = " + STOCK_DRILL, T4 + "rTrf = " + MOD_DRILL)
    _replace_once(out, T4 + "attm = 1", T4 + "attm = 0")
    parent = [l for l in out if l.startswith(T4 + "parent = ")]
    srf = [l for l in out if l.startswith(T4 + "srfN = srfAttach, ")]
    assert len(parent) == 1 and len(srf) == 1, (parent, srf)
    at = _replace_once(out, srf[0], T4 + "srfN = , -1")
    out.insert(at + 1, T4 + "attN = top, " + parent[0].split(" = ")[1])
    cargo = [i for i, l in enumerate(out) if l == T5 + "name = ModuleCargoPart"]
    assert len(cargo) == 1, cargo
    start = cargo[0] - 2
    assert out[start] == T4 + "MODULE", out[start]
    del out[start:_closing(out, start, T4)]
    return out


def build_miner(miner: List[str]) -> List[str]:
    out: List[str] = []
    i = swapped = 0
    while i < len(miner):
        if miner[i] != T3 + "PART":
            out.append(miner[i])
            i += 1
            continue
        end = _closing(miner, i, T3)
        part = miner[i:end]
        if T4 + "name = " + STOCK_DRILL in part:
            part = swap_drill(part)
            swapped += 1
        out.extend(part)
        i = end
    assert swapped == DRILLS, swapped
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
