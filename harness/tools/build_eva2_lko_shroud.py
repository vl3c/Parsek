#!/usr/bin/env python3
"""Build the `eva2-lko-shroud` fixture BY CONSTRUCTION (no KSP launch).

`eva2-lko-crewed` (Kerbal X in a 93 x 106 km orbit, the Kerbal X Probe 16 m beside it, clock
UT 421.19) with its Title restamped and one MODULE added to Kerbal X's TD-25: a Decoupler Shroud
of three shells around the heat shield and the pod's lower half (todo DECOUPLER-SHROUD-SUPPORT,
the host of PP-93 and PP-94).

The TD-25 sits under the pod's heat shield. Its explosive node is `top`, so a decouple leaves it
on the lower stage, and the mod throws the shells because the part above it changed.

The module node goes last in the part, where the mod's ModuleManager patch adds the module. The
values are the ones the mod saves (`isPersistant` fields); `segments` follows `segmentIndex`
(2 = three shells). `autoDetectSize` is off, so the mod keeps the sizes as they stand here.

Usage:
    python harness/tools/build_eva2_lko_shroud.py            # write it
    python harness/tools/build_eva2_lko_shroud.py --check    # verify only

`harness/lib/test_eva2_lko_shroud.py` rebuilds it from the current donor and compares the bytes.
Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import os
import sys
from typing import Dict, List, Optional

_HERE = os.path.dirname(os.path.abspath(__file__))
_SAVES = os.path.join(os.path.dirname(_HERE), "fixtures", "saves")

FIXTURE_NAME = "eva2-lko-shroud"
BASE_NAME = "eva2-lko-crewed"
BASE_TITLE = "eva2-lko-crewed (SANDBOX)"
TITLE = "eva2-lko-shroud (SANDBOX)"

SHIP_PID = 3620499050          # Kerbal X
DECOUPLER_PID = 2833781794     # its TD-25 (Decoupler.2)

SHROUD_FIELDS = (
    ("name", "ModuleDecouplerShroud"),
    ("isEnabled", "True"),
    ("shroudEnabled", "True"),
    ("autoDetectSize", "False"),
    ("topWidth", "2.2"),
    ("botWidth", "2.7"),
    ("thickness", "0.1"),
    ("height", "1.5"),
    ("vertOffset", "0"),
    ("segmentIndex", "2"),
    ("textureName", "Striped"),
    ("turdRecolor", "False"),
    ("shroudFlagURL", ""),
    ("segments", "3"),
    ("collPerSegment", "4"),
    ("jettisoned", "False"),
    ("invisibleShroud", "False"),
    ("stagingEnabled", "True"),
)

_CARRIED = ("persistent.loadmeta", os.path.join("AddOns", "DistantObject", "Settings.cfg"))


def read_text(path: str) -> str:
    with open(path, "r", encoding="utf-8", newline="") as fh:
        return fh.read()


def module_lines(indent: str) -> List[str]:
    inner = indent + "\t"
    lines = [indent + "MODULE", indent + "{"]
    lines += ["%s%s = %s" % (inner, k, v) for k, v in SHROUD_FIELDS]
    for name in ("EVENTS", "ACTIONS", "UPGRADESAPPLIED"):
        lines += [inner + name, inner + "{", inner + "}"]
    lines.append(indent + "}")
    return lines


def decoupler_span(lines: List[str]) -> "tuple[int, int]":
    """The `PART` header line and the closing brace line of Kerbal X's TD-25."""
    ship = [i for i, l in enumerate(lines) if l == "\t\t\tpersistentId = %d" % SHIP_PID]
    hits = [i for i, l in enumerate(lines) if l == "\t\t\t\tpersistentId = %d" % DECOUPLER_PID
            and ship and i > ship[0]]
    if len(ship) != 1 or not hits:
        raise SystemExit("the donor has no Kerbal X with that TD-25")
    start = hits[0]
    while lines[start] != "\t\t\tPART":
        start -= 1
    end = hits[0]
    while lines[end] != "\t\t\t}":
        end += 1
    if "\t\t\t\tname = Decoupler.2" not in lines[start:end]:
        raise SystemExit("the part is not a TD-25")
    return start, end


def build_save(base: str) -> str:
    if "\r" in base:
        raise SystemExit("the donor is committed LF")
    old = "\tTitle = %s\n" % BASE_TITLE
    if base.count(old) != 1:
        raise SystemExit("the donor's Title line is not the expected one")
    lines = base.replace(old, "\tTitle = %s\n" % TITLE).split("\n")
    _, end = decoupler_span(lines)
    lines[end:end] = module_lines("\t\t\t\t")
    return "\n".join(lines)


def build_files() -> Dict[str, bytes]:
    base_root = os.path.join(_SAVES, BASE_NAME)
    files = {"persistent.sfs": build_save(
        read_text(os.path.join(base_root, "persistent.sfs"))).encode("utf-8")}
    for rel in _CARRIED:
        with open(os.path.join(base_root, rel), "rb") as fh:
            files[rel] = fh.read()
    return files


def check(out_root: Optional[str] = None) -> List[str]:
    out_root = out_root or os.path.join(_SAVES, FIXTURE_NAME)
    files = build_files()
    problems = []
    for rel, data in files.items():
        path = os.path.join(out_root, rel)
        if not os.path.isfile(path):
            problems.append("missing committed file: " + rel)
            continue
        with open(path, "rb") as fh:
            if fh.read() != data:
                problems.append("committed file drifted from the builder: " + rel)
    committed = {os.path.relpath(os.path.join(root, n), out_root)
                 for root, _dirs, names in os.walk(out_root) for n in names}
    extra = sorted(committed - set(files))
    if extra:
        problems.append("unexpected committed files: %r" % extra)
    return problems


def main(argv: Optional[List[str]] = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--check", action="store_true",
                        help="verify the committed fixture without writing")
    args = parser.parse_args(argv)
    out_root = os.path.join(_SAVES, FIXTURE_NAME)
    if not args.check:
        for rel, data in build_files().items():
            path = os.path.join(out_root, rel)
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "wb") as fh:
                fh.write(data)
    problems = check(out_root)
    for problem in problems:
        sys.stderr.write("FAIL: %s\n" % problem)
    if not problems:
        sys.stdout.write("OK: %s\n" % out_root)
    return 1 if problems else 0


if __name__ == "__main__":
    raise SystemExit(main())
