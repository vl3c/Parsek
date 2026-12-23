#!/usr/bin/env python3
"""Build the committed `Uncounted Flea.craft`: RACE-15's craft (multiplayer T-41).

The shared `Jumping Flea.craft` verbatim, and on its booster MechJeb's AR202 case, the one part
in it that no race counts: every harness install has MechJeb2 (`provision/pins.toml`) and no race
content table lists a part of it (`scripts/race/build_content_table.py`, `set_of`).

The part's name is as KSP wrote it into the technology lists of the committed careers. Its block
carries no MODULE: stock hands a craft's MODULE nodes to the part it has already made from its
config (decompiled `ShipConstruct.LoadShip`, KSP 1.12.5), so the case keeps its config's values,
and no line of another mod's file is copied here. Where it sits is made up, on the booster's skin
like the parts of `build_cs_flea_antenna_craft.py`, whose placing rules these are.

Usage:
    python harness/tools/build_uncounted_flea_craft.py --check
    python harness/tools/build_uncounted_flea_craft.py --write
"""

from __future__ import annotations

import argparse
import math
import os
import re
import sys

import build_cs_flea_antenna_craft as flea

OUT = os.path.join(flea.ROOT, "harness", "fixtures", "saves", "fresh-sandbox", "Ships", "VAB",
                   "Uncounted Flea.craft")
SHIP_NAME = "Uncounted Flea"
PART = "mumech.MJ2.AR202"
AZIMUTH, HEIGHT, UID = 30.0, 0.2, 4200600411
TAIL = "\tEVENTS\n\t{\n\t}\n\tACTIONS\n\t{\n\t}\n\tPARTDATA\n\t{\n\t}"


def build():
    with open(flea.BASE, encoding="utf-8") as fh:
        out = fh.read().replace("\r\n", "\n").rstrip("\n")
    host, at = flea._host(out, flea.HOST)
    out = re.sub(r"^ship = .*$", "ship = %s" % SHIP_NAME, out, count=1, flags=re.M)
    out = re.sub(r"^description = .*$",
                 "description = RACE-15 craft. The stock Jumping Flea with a MechJeb case on its "
                 "booster, a part no race counts. Built by "
                 "harness/tools/build_uncounted_flea_craft.py.", out, count=1, flags=re.M)
    a = math.radians(AZIMUTH)
    rel = (flea.RADIAL_RADIUS * math.cos(a), HEIGHT, flea.RADIAL_RADIUS * math.sin(a))
    block = flea._block(PART, UID, tuple(h + r for h, r in zip(at, rel)), rel,
                        flea.yaw_rotation(AZIMUTH), host, TAIL)
    return flea._add_links(out, host, ["%s_%d" % (PART, UID)]) + "\n" + block + "\n"


def check():
    """[] when the committed craft is byte-identical to a fresh derivation."""
    if not os.path.exists(OUT):
        return ["MISSING %s - run --write" % OUT]
    with open(OUT, encoding="utf-8", newline="") as fh:
        return [] if fh.read() == build() else ["DRIFT: %s differs from the derivation" % OUT]


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("--check", action="store_true")
    ap.add_argument("--write", action="store_true")
    if ap.parse_args(argv).write:
        os.makedirs(os.path.dirname(OUT), exist_ok=True)
        with open(OUT, "w", encoding="utf-8", newline="\n") as fh:
            fh.write(build())
    problems = check()
    print("\n".join(problems) or "OK committed craft matches the derivation")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
