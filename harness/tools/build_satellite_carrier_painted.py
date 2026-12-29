#!/usr/bin/env python3
"""Build the `satellite-carrier-painted` fixture BY CONSTRUCTION (no KSP launch).

`satellite-carrier-lko` (Kerbal X in low orbit with four probes on radial decouplers) with its
Title restamped and Kerbal X painted as a player paints it in the editor with Technicolor (todo
TECHNICOLOR-PAINT-ON-REPLAYS): the pod, both stack decouplers, the four big tanks, the four radial
decouplers and the probes' four tanks each get the module the mod saves, with two strong colours a
zone. The other parts stay as they come, in the colours of ReStockPBR's configs. The host of PP-114.

The module node goes last in the part; stock finds a saved module by its name when the order
differs. The zones are those ReStockPBR 0.0.6 gives the parts, the colours are Technicolor 1.3's.
ReStockPBR replaces the variants of three of these parts, so they are saved with one of its own.

Usage:
    python harness/tools/build_satellite_carrier_painted.py            # write it
    python harness/tools/build_satellite_carrier_painted.py --check    # verify only

`harness/lib/test_satellite_carrier_painted.py` rebuilds it from the current donor and compares the
bytes. Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import os
import sys
from typing import Dict, List, Optional

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import build_satellite_carrier_lko as donor  # noqa: E402

FIXTURE_NAME = "satellite-carrier-painted"
BASE_TITLE = "\tTitle = gs2-orbital-stack (SANDBOX)\n"
TITLE = "\tTitle = satellite-carrier-painted (SANDBOX)\n"
MODULE = "ModuleTechnicolor"

# Part name -> (saved variant or None, ((zone, first colour, second colour), ...)).
PAINT = {
    "mk1-3pod": (None, (("main", "intenseCyan", "intenseBlue"), ("hatches", "intenseRed", "intenseRed"))),
    "Decoupler.2": ("BlackAndWhite", (("main", "intenseRed", "intenseYellow"),)),
    "Rockomax16.BW": ("White", (("main", "intenseYellow", "intenseBlue"),
                                ("insulation", "intenseGreen", "intenseGreen"))),
    "Rockomax32.BW": ("White", (("main", "intenseYellow", "intenseBlue"),
                                ("insulation", "intenseGreen", "intenseGreen"))),
    "radialDecoupler1-2": (None, (("main", "intensePurple", "intenseCyan"),)),
    "fuelTank": (None, (("main", "intenseGreen", "intensePurple"),)),
}


def look(part_name: str) -> str:
    """The text `TechnicolorPaint` logs for a part's paint."""
    return "tc;" + ";".join("%s=%s/%s" % zone for zone in PAINT[part_name][1])


def module_text(part_name: str) -> str:
    lines: List[str] = ["MODULE", "{", "\tname = " + MODULE, "\tisEnabled = True", "\tstagingEnabled = True"]
    for name in ("EVENTS", "ACTIONS", "UPGRADESAPPLIED"):
        lines += ["\t" + name, "\t{", "\t}"]
    for zone, first, second in PAINT[part_name][1]:
        lines += ["\tCOLORZONE_DATA", "\t{", "\t\tName = " + zone, "\t\tPrimarySwatch = " + first,
                  "\t\tSecondarySwatch = " + second, "\t}"]
    lines.append("}")
    return "".join("\n\t\t\t\t" + line for line in lines)


def paint(part: str) -> str:
    """One PART block of Kerbal X, painted when PAINT names it."""
    name = donor.field(part, "name")
    if name not in PAINT:
        return part
    variant = PAINT[name][0]
    if variant is not None:
        part = donor._set(part, "moduleVariantName", variant)
    end = "\n\t\t\t}"
    if not part.endswith(end):
        raise SystemExit("a part block does not end as expected")
    return part[:-len(end)] + module_text(name) + end


def build_save(base: str) -> str:
    if base.count(BASE_TITLE) != 1:
        raise SystemExit("the donor's Title line is not the expected one")
    text = base.replace(BASE_TITLE, TITLE)
    start, end = donor.vessel_span(text, donor.VESSEL_NAME)
    ship = donor._PART.sub(lambda m: paint(m.group(0)), text[start:end])
    return text[:start] + ship + text[end:]


def build_files() -> Dict[str, bytes]:
    return {
        "persistent.sfs": build_save(donor._text(donor.LEAF)).encode("utf-8"),
        "persistent.loadmeta": donor._read(donor.LEAF, "persistent.loadmeta"),
    }


def check(out_root: Optional[str] = None) -> List[str]:
    out_root = out_root or os.path.join(donor.SAVES, FIXTURE_NAME)
    files = build_files()
    committed = sorted(os.listdir(out_root)) if os.path.isdir(out_root) else []
    problems = ["unexpected or missing file: " + n for n in sorted(set(committed) ^ set(files))]
    for name in sorted(set(committed) & set(files)):
        with open(os.path.join(out_root, name), "rb") as fh:
            if fh.read() != files[name]:
                problems.append("committed file drifted from the builder: " + name)
    return problems


def main(argv: Optional[List[str]] = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n", 1)[0])
    parser.add_argument("--check", action="store_true", help="verify the committed bytes only")
    out_root = os.path.join(donor.SAVES, FIXTURE_NAME)
    if parser.parse_args(argv).check:
        problems = check(out_root)
        print("\n".join(problems) or "OK: %s matches the builder" % FIXTURE_NAME)
        return 1 if problems else 0
    os.makedirs(out_root, exist_ok=True)
    for name, data in build_files().items():
        with open(os.path.join(out_root, name), "wb") as fh:
            fh.write(data)
    print("wrote " + out_root)
    return 0


if __name__ == "__main__":
    sys.exit(main())
