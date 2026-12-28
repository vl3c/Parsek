#!/usr/bin/env python3
"""Build the committed `lab-lko-wildblue` fixture BY CONSTRUCTION (the WBI-1 host).

`lab-lko-science` (SCIENCE_SANDBOX, science 100, the LABX Orbital Lab in low Kerbin orbit, Bob in
its Mobile Processing Lab) as a save flown with MOLE or Pathfinder installed. Their
`0WBIScience/Patches/StockScienceParts.cfg` gives the stock lab part a `WBIExperimentLab` and 120
ResearchKits, so three edits, all in that part and the save's header:

  THE LABORATORY: a MODULE node `WBIExperimentLab` holding `scienceAdded = 12`, research on, its
  cycle counting from the save's own time. The science is what the mod's Transmit button pays, so
  a lane needs no research, whose yield is random. The node is appended: KSP finds a saved module
  by name when the index does not match (KSP 1.12.5 decompiled, `Part.LoadModule`).
  THE RESOURCE: 120 of 120 ResearchKits.
  THE HEADER: `Title` and `Description`.

The keys of the node are the mod's persistent fields (WBIScience source, `WBIBasicScienceLab`,
`WBIResourceConverter`). Everything else is copied. `--check` re-derives and compares;
`harness/lib/test_lab_lko_wildblue.py` runs it in-process.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import importlib.util
import os
import shutil
import sys
from typing import Dict, List

_HERE = os.path.dirname(os.path.abspath(__file__))
NAME = "lab-lko-wildblue"
TITLE = "lab-lko-wildblue (SCIENCE_SANDBOX)"
DESCRIPTION = ("Parsek autotest fixture (file-constructed: the LABX Orbital Lab in low Kerbin "
               "orbit with a Wild Blue laboratory that holds 12 science).")
SCIENCE = "12"
SAVE_UT = "355.83153320304433"

LAB_MODULE = [
    "MODULE", "{",
    "\tname = WBIExperimentLab",
    "\tisEnabled = True",
    "\tisGUIVisible = True",
    "\tscienceAdded = " + SCIENCE,
    "\treputationAdded = 0",
    "\tfundsAdded = 0",
    "\tcycleStartTime = " + SAVE_UT,
    "\tEfficiencyBonus = 1",
    "\tIsActivated = True",
    "\tstagingEnabled = True",
    "\tlastUpdateTime = " + SAVE_UT,
    "\tEVENTS", "\t{", "\t}",
    "\tACTIONS", "\t{", "\t}",
    "\tUPGRADESAPPLIED", "\t{", "\t}",
    "}",
]
KITS = [
    "RESOURCE", "{",
    "\tname = ResearchKits",
    "\tamount = 120",
    "\tmaxAmount = 120",
    "\tflowState = True",
    "\tisTweakable = True",
    "\thideFlow = False",
    "\tisVisible = True",
    "\tflowMode = Both",
    "}",
]


def _load_base_builder():
    path = os.path.join(_HERE, "build_lab_lko_transmit.py")
    spec = importlib.util.spec_from_file_location("build_lab_lko_transmit", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


_BASE = _load_base_builder()
BASE_NAME = _BASE.BASE_NAME
VESSEL_NAME = _BASE.VESSEL_NAME
vessel_blocks = _BASE.vessel_blocks
lab_module_range = _BASE.lab_module_range


def add_laboratory(vessel: List[str]) -> List[str]:
    _m_start, _m_end, p_start, p_end = lab_module_range(vessel)
    part = vessel[p_start:p_end]
    assert "\t\t\t\tcrew = Bob Kerman" in part, "a scientist sits in the lab"
    assert not any("WBI" in l or "ResearchKits" in l for l in part)
    assert "\t\t\t\tRESOURCE" not in part, "the base lab holds no resource"
    # The part's closing brace is its last line.
    close = p_end - 1
    assert vessel[close] == "\t\t\t}", repr(vessel[close])
    return vessel[:close] + ["\t\t\t\t" + l for l in LAB_MODULE + KITS] + vessel[close:]


def build_sfs() -> str:
    text = _BASE._read(os.path.join(_BASE.BASE_DIR, "persistent.sfs"))
    lines = text.replace("\r\n", "\n").split("\n")
    blocks = vessel_blocks(lines)
    assert [b[2] for b in blocks] == [VESSEL_NAME], [b[2] for b in blocks]
    start, end, _ = blocks[0]
    assert "\t\tUT = " + SAVE_UT in lines, "the cycle starts at the save's own time"
    lines[start:end] = add_laboratory(lines[start:end])
    lines[lines.index("\tTitle = " + _BASE.BASE_TITLE)] = "\tTitle = " + TITLE
    lines[lines.index("\tDescription = " + _BASE.BASE_DESCRIPTION)] = "\tDescription = " + DESCRIPTION
    return "\r\n".join(lines)


def expected_files() -> Dict[str, bytes]:
    files = {}
    for root, _dirs, names in os.walk(_BASE.BASE_DIR):
        for name in names:
            path = os.path.join(root, name)
            files[os.path.relpath(path, _BASE.BASE_DIR).replace(os.sep, "/")] = _BASE._read_bytes(path)
    files["persistent.sfs"] = build_sfs().encode("utf-8")
    return files


def out_dir() -> str:
    return os.path.join(_BASE.SAVES, NAME)


def committed_problems() -> List[str]:
    want = expected_files()
    have = {}
    for root, _dirs, names in os.walk(out_dir()):
        for name in names:
            path = os.path.join(root, name)
            have[os.path.relpath(path, out_dir()).replace(os.sep, "/")] = _BASE._read_bytes(path)
    return ["%s: %s" % (NAME, rel) for rel in sorted(set(want) | set(have))
            if want.get(rel) != have.get(rel)]


def main(argv: List[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--check", action="store_true",
                    help="re-derive and compare against the committed fixture")
    if ap.parse_args(argv).check:
        problems = committed_problems()
        for p in problems:
            print("DRIFT: " + p)
        print("OK" if not problems else "FAIL")
        return 0 if not problems else 1
    if os.path.isdir(out_dir()):
        shutil.rmtree(out_dir())
    for rel, data in expected_files().items():
        path = os.path.join(out_dir(), rel.replace("/", os.sep))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as fh:
            fh.write(data)
    print("wrote " + out_dir())
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
