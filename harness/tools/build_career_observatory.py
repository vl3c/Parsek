#!/usr/bin/env python3
"""Build the committed `career-observatory` fixture BY CONSTRUCTION (the RBD-1 host).

`fixtures/saves/fresh-career` verbatim, plus the facility node a career STARTED with ResearchBodies
has: `SpaceCenter/Observatory` at level 0, what stock's `ScenarioUpgradeableFacilities.getInitialState`
writes for every facility on `PSystemSetup.SpaceCenterFacilities`, where the mod puts its own. Without
the node stock sets the building to its top level (`UpgradeableFacility.RegisterInstance` returns
false, `Reset` takes `MaxLevel`), as for a career the mod was added to later, and there is nothing
left to upgrade (RBD-1's first flight, `2026-12-23_0151`).

`--check` compares the committed bytes; `harness/lib/test_modded_discovery_fixture.py` runs it.
Stdlib only; ASCII only.
"""

from __future__ import annotations

import argparse
import os
import sys
from typing import Dict, List

_HERE = os.path.dirname(os.path.abspath(__file__))
_SAVES = os.path.join(os.path.dirname(_HERE), "fixtures", "saves")
BASE = os.path.join(_SAVES, "fresh-career")
OUT = os.path.join(_SAVES, "career-observatory")

_ANCHOR = "\t\tSpaceCenter/FlagPole\n\t\t{\n\t\t\tlvl = 0\n\t\t}\n"
_NODE = _ANCHOR.replace("FlagPole", "Observatory")
_TITLE_OLD = "\tTitle = fresh-career (CAREER)\n"
_TITLE_NEW = "\tTitle = career-observatory (CAREER)\n"


def build_files() -> Dict[str, bytes]:
    files: Dict[str, bytes] = {}
    for name in ("persistent.sfs", "persistent.loadmeta"):
        with open(os.path.join(BASE, name), "rb") as fh:
            files[name] = fh.read()
    text = files["persistent.sfs"].decode("utf-8")
    eol = "\r\n" if "\r\n" in text else "\n"
    text = text.replace("\r\n", "\n")
    for needle in (_ANCHOR, _TITLE_OLD):
        if text.count(needle) != 1:
            raise ValueError("fresh-career: expected exactly one %r" % needle)
    text = text.replace(_TITLE_OLD, _TITLE_NEW).replace(_ANCHOR, _ANCHOR + _NODE)
    files["persistent.sfs"] = text.replace("\n", eol).encode("utf-8")
    return files


def check() -> List[str]:
    out = []
    for name, data in build_files().items():
        path = os.path.join(OUT, name)
        if not os.path.isfile(path):
            out.append("%s is missing" % name)
            continue
        with open(path, "rb") as fh:
            if fh.read().replace(b"\r\n", b"\n") != data.replace(b"\r\n", b"\n"):
                out.append("%s differs from the builder" % name)
    return out


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--check", action="store_true", help="compare, write nothing")
    if ap.parse_args().check:
        problems = check()
        print("\n".join(problems) or "OK")
        return 1 if problems else 0
    os.makedirs(OUT, exist_ok=True)
    for name, data in build_files().items():
        with open(os.path.join(OUT, name), "wb") as fh:
            fh.write(data)
        print("wrote %s (%d bytes)" % (name, len(data)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
