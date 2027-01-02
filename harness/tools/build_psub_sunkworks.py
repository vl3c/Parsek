#!/usr/bin/env python3
"""Build the `psub-sunkworks` fixture BY CONSTRUCTION: `psub-splashed` with two Sunk Works Maritime parts.

WHY. PP-193 (todo SUNK-WORKS-MARITIME) dives the stock submarine PSUB-1 with parts of the mod aboard, on the
install modded-sunkworks. The mod's own submarines need a launch and a pilot; the SUB kit's host and mission
already dive, so only the parts are added. The save names parts stock KSP lacks: no stock lane can load it.

WHAT IS ADDED to the one VESSEL named PSUB-1, after its 28 parts:
  28  wbiBallastControlValve on the hull (part 3, the empty FL-T200) at azimuth 0, low, between two ore tanks.
      Its model's attach node looks along local -Y, so local +Y is turned outward. Its module is saved as
      converted, which makes the hull its ballast tank.
  29  wbiEbbTide (the small radial water jet) on the hull at azimuth 180, same height. Its attach node looks
      along local +X, which is inward there, so it needs no turn.
WHAT IS CHANGED: the hull's two empty fuel RESOURCE nodes become one of the mod's ballast, 100 of 200 units.
  Half full, a vent empties it in 5 s (the valve's fullVentRate is 10 s for a full tank) and then closes by
  itself. The unit weighs 1 or 5 kg, by which of the mod's two resource files wins, so 0.1 or 0.5 t; the sub
  sinks with and without it (SUB-1: 1.6 m/s as delivered).
  The `Title`, to `psub-sunkworks (...)`.
Everything else is copied byte for byte. The parts carry only the module values that matter: KSP fills a
module the save leaves out from the part's config.

MODES: --write (re)writes the fixture; --check re-derives it and compares (`lib/test_psub_sunkworks.py`).

Stdlib only; ASCII only.
"""

from __future__ import annotations

import argparse
import importlib.util
import os
import shutil
import sys
from typing import Dict, List

_HERE = os.path.dirname(os.path.abspath(__file__))
SAVES = os.path.join(os.path.dirname(_HERE), "fixtures", "saves")
SOURCE_DIR = os.path.join(SAVES, "psub-splashed")
OUT_DIR = os.path.join(SAVES, "psub-sunkworks")

_spec = importlib.util.spec_from_file_location("build_psub_splashed",
                                               os.path.join(_HERE, "build_psub_splashed.py"))
_splashed = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(_splashed)

VESSEL_NAME = "PSUB-1"
HULL_INDEX, PART_COUNT = 3, 28
HULL_RADIUS = 0.625
ATTACH_Y = -1.25
BALLAST, BALLAST_AMOUNT, BALLAST_MAX = "IntakeLqd", 100, 200
# (name, x, rotation, mass, module lines, resource)
ADDED = (
    ("wbiBallastControlValve", HULL_RADIUS, "0,0,-0.707106769,0.707106769", "0.02",
     ("name = WBIBallastTank", "isEnabled = True", "tankType = Ballast", "ventState = Closed",
      "fluidTransferPercentage = 100", "isConverted = True", "buoyancyStateInitialized = False"), None),
    ("wbiEbbTide", -HULL_RADIUS, "0,0,0,1", "0.25",
     ("name = WBIAquaticEngine", "isEnabled = True", "isReverseThrust = False", "staged = False",
      "flameout = False", "EngineIgnited = False"), (BALLAST, 5, 5)),
)
IND = "\t\t\t"


def part_spans(lines: List[str], lo: int, hi: int) -> List[tuple]:
    """(header line, closing brace) of every PART of the vessel whose body is lines[lo:hi]."""
    spans = []
    i = lo
    while i < hi:
        if lines[i] == IND + "PART":
            j = lines.index(IND + "}", i)
            spans.append((i, j))
            i = j
        i += 1
    return spans


def resource_node(name: str, amount: int, maximum: int) -> List[str]:
    values = ("name = " + name, "amount = %d" % amount, "maxAmount = %d" % maximum, "flowState = True",
              "isTweakable = True", "hideFlow = False", "isVisible = True", "flowMode = Both")
    return ([IND + "\tRESOURCE", IND + "\t{"] + [IND + "\t\t" + v for v in values] + [IND + "\t}"])


def part_node(number: int, name: str, x: float, rotation: str, mass: str, module, resource) -> List[str]:
    values = (
        "name = " + name, "cid = %d" % (4251000100 + number), "uid = %d" % (2294975000 + number),
        "mid = 1710218333", "persistentId = %d" % (1700090000 + number), "launchID = 2",
        "parent = %d" % HULL_INDEX, "position = %r,%r,0" % (x, ATTACH_Y), "rotation = " + rotation,
        "mirror = 1,1,1", "symMethod = Radial", "istg = -1", "resPri = 0", "dstg = 0", "sqor = -1",
        "sepI = -1", "sidx = -1", "attm = 1", "sameVesselCollision = False", "srfN = srfAttach, %d" % HULL_INDEX,
        "mass = " + mass, "shielded = False", "temp = 309", "tempExt = 309", "tempExtUnexp = 309",
        "staticPressureAtm = 0.989", "expt = 0.5", "state = 0", "PreFailState = 0", "attached = True",
        "autostrutMode = Off", "rigidAttachment = False", "flag = ", "rTrf = " + name, "modCost = 0",
        "modMass = 0", "moduleVariantName = ", "moduleCargoStackableQuantity = 1")
    out = [IND + "PART", IND + "{"] + [IND + "\t" + v for v in values]
    for node in ("EVENTS", "ACTIONS", "PARTDATA"):
        out += [IND + "\t" + node, IND + "\t{", IND + "\t}"]
    out += [IND + "\tMODULE", IND + "\t{"] + [IND + "\t\t" + v for v in module] + [IND + "\t}"]
    if resource is not None:
        out += resource_node(*resource)
    return out + [IND + "}"]


def build_sfs_text(source: str) -> str:
    lines = source.split("\n")
    titles = [i for i, l in enumerate(lines) if l.startswith("\tTitle = psub-splashed (")]
    if len(titles) != 1:
        raise SystemExit("the source is not psub-splashed")
    lines[titles[0]] = lines[titles[0]].replace("psub-splashed", "psub-sunkworks")
    lo, hi = _splashed.vessel_span(lines, VESSEL_NAME)
    spans = part_spans(lines, lo, hi)
    if len(spans) != PART_COUNT or IND + "\tname = fuelTankSmall" not in lines[spans[HULL_INDEX][0]:spans[HULL_INDEX][1]]:
        raise SystemExit("PSUB-1 is not the sub this builder knows (%d parts)" % len(spans))
    added = [line for k, row in enumerate(ADDED) for line in part_node(PART_COUNT + k, *row)]
    end = spans[-1][1] + 1
    lines[end:end] = added
    a, b = spans[HULL_INDEX]
    tanks = [i for i in range(a, b) if lines[i] == IND + "\tRESOURCE"]
    if len(tanks) != 2 or lines[b - 1] != IND + "\t}":
        raise SystemExit("the hull holds %d resources, not 2" % len(tanks))
    lines[tanks[0]:b] = resource_node(BALLAST, BALLAST_AMOUNT, BALLAST_MAX)
    return "\n".join(lines)


def _files(folder: str) -> Dict[str, bytes]:
    found: Dict[str, bytes] = {}
    for root, _dirs, names in os.walk(folder):
        for name in names:
            path = os.path.join(root, name)
            with open(path, "rb") as fh:
                found[os.path.relpath(path, folder).replace(os.sep, "/")] = fh.read()
    return found


def expected_files(source_dir: str = SOURCE_DIR) -> Dict[str, bytes]:
    files = _files(source_dir)
    files["persistent.sfs"] = build_sfs_text(files["persistent.sfs"].decode("utf-8")).encode("utf-8")
    return files


def main(argv: List[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    mode = ap.add_mutually_exclusive_group(required=True)
    mode.add_argument("--check", action="store_true", help="re-derive and compare against the committed fixture")
    mode.add_argument("--write", action="store_true", help="(re)write the fixture")
    args = ap.parse_args(argv)
    want = expected_files()
    if args.write:
        if os.path.isdir(OUT_DIR):
            shutil.rmtree(OUT_DIR)
        for rel, data in want.items():
            path = os.path.join(OUT_DIR, rel.replace("/", os.sep))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "wb") as fh:
                fh.write(data)
        print("wrote " + OUT_DIR)
        return 0
    have = _files(OUT_DIR)
    bad = sorted(rel for rel in set(want) | set(have) if want.get(rel) != have.get(rel))
    for rel in bad:
        print("DRIFT: " + rel)
    print("FAIL" if bad else "OK")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
