#!/usr/bin/env python3
"""Derive the committed `eva2-lko-spectrometer` fixture from `eva2-lko-crewed` BY CONSTRUCTION:
the probe with a Station Science Spectrometron on its free end, saved while its lights come on.

WHY THIS FIXTURE EXISTS (PP-108, todo ANIMATED-LIGHT-COUNTS-AS-AN-ACTION). A Station Science lab
switches its own lights through a stock ModuleAnimateGeneric, which a recording stores as a part
unfolding or folding. The lane visits such a ship, touches nothing and leaves, and the visit must
be thrown away. No committed save holds a part of the mod.

THE DERIVATION. The source's persistent.sfs byte for byte, except:
  - the Title;
  - `Kerbal X Probe` gains a 14th PART, `StnSciSpectro`, stacked on the free top node of its root
    decoupler (part 0). Its header and its EVENTS / ACTIONS / PARTDATA are the probe core's (part
    1), with name, ids, parent, position, nodes, mass and rTrf rewritten. The node names are the
    part cfg's (`bottom4294744528`, `top4294744664`). The position is cosmetic;
  - that part carries ONE MODULE node, the ModuleAnimateGeneric of the lights, saved in the middle
    of coming on: `aniState = MOVING`, `animSwitch = False`, `animTime = 0`, `animSpeed = 0.1`.
    Stock plays a clip saved like that on from there (ModuleAnimateGeneric.OnStart, KSP 1.12.5
    decompiled), so the one-second clip ends LIGHTS_ON_S after the ship loads, when the recorder
    has long started. The mod's SampleAnalyzer (no node, so its defaults: lights on "Auto") finds
    them lit with no Kuarqs to collect and switches them off by itself within 2 s. Speed 0.1 is
    not a value a real save holds (the mod plays at 1); it only makes the moment certain.
    GUESSED, the first flight confirms: the pose, and the prefab defaults for the other modules.

Usage: `python harness/tools/build_eva2_lko_spectrometer.py` writes the fixture, `--check`
compares a fresh derivation with the committed files (run by
`harness/lib/test_eva2_lko_spectrometer.py`). Stdlib only; ASCII only.
"""
from __future__ import annotations

import argparse
import hashlib
import os
import sys
from typing import Dict, List

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import build_ast_klaw_fixtures as akf  # noqa: E402

SOURCE, LEAF = "eva2-lko-crewed", "eva2-lko-spectrometer"
PROBE, PROBE_PID = "Kerbal X Probe", 2614652043
PROBE_PARTS = 13
ROOT_PART, HEADER_PART = "Decoupler.2", "probeStackLarge"
SPECTRO = "StnSciSpectro"
SPECTRO_NODE_DOWN, SPECTRO_NODE_UP = "bottom4294744528", "top4294744664"
# The part's own node offset (1.92927) plus the decoupler's half height.
SPECTRO_POSITION = "0,2.03,0"
CLIP_LENGTH_S = 1.0
ANIM_SPEED = 0.1
LIGHTS_ON_S = CLIP_LENGTH_S / ANIM_SPEED
SEED = "eva2-lko-spectrometer/v1"

LIGHTS_MODULE = [
    "MODULE",
    "{",
    "\tname = ModuleAnimateGeneric",
    "\tisEnabled = True",
    "\taniState = MOVING",
    "\tanimSwitch = False",
    "\tanimTime = 0",
    "\tanimSpeed = %s" % ANIM_SPEED,
    "\tdeployPercent = 100",
    "\tanimationIsDisabled = False",
    "\tstagingEnabled = True",
    "\tEVENTS",
    "\t{",
    "\t}",
    "\tACTIONS",
    "\t{",
    "\t}",
    "\tUPGRADESAPPLIED",
    "\t{",
    "\t}",
    "}",
]


def _derive_uint(tag: str) -> str:
    return str(int(hashlib.sha256((SEED + "|" + tag).encode("ascii")).hexdigest()[:8], 16) or 1)


def part_ids() -> Dict[str, str]:
    return {key: _derive_uint(key) for key in ("cid", "uid", "persistentId")}


def _set(block: List[str], key: str, value: str) -> None:
    hits = [i for i, l in enumerate(block) if l.startswith(akf._P + key + " = ")]
    assert len(hits) == 1, (key, len(hits))
    block[hits[0]] = akf._P + key + " = " + value


def spectrometer_part(core: List[str]) -> List[str]:
    """The new PART block: the probe core's lines up to its first MODULE, plus the lights."""
    out = list(core[:core.index(akf._P + "MODULE")])
    _set(out, "name", SPECTRO)
    for key, value in part_ids().items():
        _set(out, key, value)
    _set(out, "parent", "0")
    _set(out, "position", SPECTRO_POSITION)
    _set(out, "mass", "15")
    _set(out, "rTrf", SPECTRO)
    nodes = [i for i, l in enumerate(out) if l.startswith(akf._P + "attN = ")]
    assert len(nodes) == 2 and nodes[1] == nodes[0] + 1
    out[nodes[0]] = akf._P + "attN = %s, 0" % SPECTRO_NODE_DOWN
    out[nodes[1]] = akf._P + "attN = %s, -1" % SPECTRO_NODE_UP
    return out + [akf._P + l for l in LIGHTS_MODULE] + [akf._VK + "}"]


def with_spectrometer(probe: List[str]) -> List[str]:
    out = list(probe)
    ranges = akf.part_ranges(out)
    assert len(ranges) == PROBE_PARTS, len(ranges)
    (root_at, root_end), (core_at, core_end) = ranges[0], ranges[1]
    assert akf._value(out[root_at:root_end], akf._P, "name") == ROOT_PART
    assert akf._value(out[core_at:core_end], akf._P, "name") == HEADER_PART
    free = out.index(akf._P + "attN = top, -1", root_at, root_end)
    out[free] = akf._P + "attN = top, %d" % PROBE_PARTS
    last = ranges[-1][1]
    out[last:last] = spectrometer_part(out[core_at:core_end])
    return out


def build_fixture() -> Dict[str, bytes]:
    lines = akf._read(os.path.join(akf.SAVES, SOURCE, "persistent.sfs")).split(akf.LF)
    (start, end), = [(s, e) for s, e, name in akf.vessel_blocks(lines) if name == PROBE]
    assert akf._value(lines[start:end], akf._VK, "persistentId") == str(PROBE_PID)
    taken = {l.split(" = ", 1)[1] for l in lines if " = " in l}
    assert not taken & set(part_ids().values()), "a derived id is already used in the save"
    out = lines[:start] + with_spectrometer(lines[start:end]) + lines[end:]
    out[out.index("\tTitle = %s (SANDBOX)" % SOURCE)] = "\tTitle = %s (SANDBOX)" % LEAF
    meta = akf._read_bytes(os.path.join(akf.SAVES, SOURCE, "persistent.loadmeta"))
    return {"persistent.sfs": akf.LF.join(out).encode("ascii"), "persistent.loadmeta": meta}


def check() -> List[str]:
    """Differences between a fresh derivation and the committed files (empty = OK)."""
    root = os.path.join(akf.SAVES, LEAF)
    expected = build_fixture()
    names = sorted(os.listdir(root)) if os.path.isdir(root) else []
    problems = ["unexpected or missing file: %s" % n for n in set(names) ^ set(expected)]
    return problems + ["%s differs from a fresh derivation" % n for n, data in expected.items()
                       if n in names and akf._read_bytes(os.path.join(root, n)) != data]


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n", 1)[0])
    parser.add_argument("--check", action="store_true",
                        help="compare a fresh derivation with the committed fixture; exit 1 on drift")
    if parser.parse_args(argv).check:
        problems = check()
        for p in problems:
            print("DRIFT: " + p)
        print("%s: %s" % (LEAF, "OK" if not problems else "%d problem(s)" % len(problems)))
        return 1 if problems else 0
    root = os.path.join(akf.SAVES, LEAF)
    os.makedirs(root, exist_ok=True)
    for name, data in build_fixture().items():
        with open(os.path.join(root, name), "wb") as fh:
            fh.write(data)
        print("wrote %s (%d bytes)" % (os.path.join(root, name), len(data)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
