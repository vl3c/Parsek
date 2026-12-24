#!/usr/bin/env python3
"""Derive the committed `gs1-low-chute-drop` fixture from `gs1-two-stage-pad` BY CONSTRUCTION.

WHY THIS FIXTURE EXISTS. Lane ASR-10 (todo ABANDONED-STAGE-LANES-OWED) needs a stage whose
fall Parsek commits as a crash while the player flies on, and which stock then brings down
in one piece inside physics range. A stage with an OPEN canopy at the commit is a predicted
touchdown (ASR-7), so its chutes must still be stowed at the commit and be opened after it;
that takes a craft already in the air, low enough that both halves stay in physics range
(2.2 km) all the way down, and high enough that the load, the split and the commit fit in
the fall. `gs1-armed-chute-drop` (62 km) is far too high for that.

THE DERIVATION. `build_gs1_armed_chute_drop.py`'s own lift (read its docstring: the pad
craft at rest relative to the air at the top of a near-vertical arc, situation fields and
SMA / ECC only), with two differences:
  - `LIFT_METERS` = 1500. At rest at the save's UT 25.34 the craft reaches the ground no
    earlier than UT 42.8 (drag-free); the lane decouples at about UT 26, commits at about
    UT 31 (still above 1300 m) and presses the chutes right after.
  - `rot` is turned a quarter turn about the craft's own z axis, so the craft lies on its
    side, nose west. The decoupler then throws the two halves apart sideways and neither
    comes down on the other's canopy.

Run `python harness/tools/build_gs1_low_chute_drop.py` to (re)write the fixture and
`--check` to re-derive and compare against the committed bytes;
`harness/lib/test_gs1_low_chute_drop.py` runs the check in-process.
"""
from __future__ import annotations

import argparse
import math
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import build_gs1_armed_chute_drop as high_drop  # noqa: E402

TARGET_DIR = os.path.join(high_drop.HARNESS_ROOT, "fixtures", "saves", "gs1-low-chute-drop")
LIFT_METERS = 1500.0


def multiply(a, b):
    """Unity quaternion product (x, y, z, w): apply `b` in the frame `a` gives."""
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return (aw * bx + ax * bw + ay * bz - az * by,
            aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw,
            aw * bw - ax * bx - ay * by - az * bz)


def rotate(q, v):
    x, y, z, w = q
    vx, vy, vz = v
    tx, ty, tz = 2 * (y * vz - z * vy), 2 * (z * vx - x * vz), 2 * (x * vy - y * vx)
    return (vx + w * tx + y * tz - z * ty,
            vy + w * ty + z * tx - x * tz,
            vz + w * tz + x * ty - y * tx)


def read_rotation(vessel_text: str):
    raw = re.search(r"\n\t\t\trot = ([^\n]*)\n", vessel_text).group(1)
    return tuple(float(part) for part in raw.split(","))


def derive_persistent_sfs(source_bytes: bytes) -> bytes:
    text = high_drop.derive_persistent_sfs(source_bytes, LIFT_METERS).decode("utf-8")
    start, end = high_drop._vessel_span(text, high_drop.VESSEL_NAME)
    vessel = text[start:end]
    half = math.sqrt(0.5)
    turned = multiply(read_rotation(vessel), (0.0, 0.0, half, half))
    vessel = high_drop._replace_one(
        vessel, r"\n\t\t\trot = [^\n]*\n",
        "\n\t\t\trot = %s\n" % ",".join("%.9g" % part for part in turned))
    return (text[:start] + vessel + text[end:]).encode("utf-8")


def derive_all() -> dict:
    files = {}
    for name in high_drop.COPIED_FILES:
        src = high_drop._read(os.path.join(high_drop.SOURCE_DIR, name))
        files[name] = derive_persistent_sfs(src) if name == "persistent.sfs" else src
    return files


def check() -> list:
    """Differences between a fresh derivation and the committed bytes (empty = OK)."""
    problems = []
    for name, data in derive_all().items():
        path = os.path.join(TARGET_DIR, name)
        if not os.path.isfile(path):
            problems.append("missing %s" % path)
        elif high_drop._read(path) != data:
            problems.append("%s differs from a fresh derivation" % path)
    for name in sorted(os.listdir(TARGET_DIR)) if os.path.isdir(TARGET_DIR) else []:
        if name not in high_drop.COPIED_FILES:
            problems.append("unexpected file in fixture: %s" % name)
    return problems


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n", 1)[0])
    parser.add_argument("--check", action="store_true",
                        help="re-derive and compare against the committed fixture; exit 1 on drift")
    args = parser.parse_args(argv)
    if args.check:
        problems = check()
        for p in problems:
            print("DRIFT: " + p)
        print("gs1-low-chute-drop: %s" % ("OK" if not problems else "%d problem(s)" % len(problems)))
        return 1 if problems else 0
    os.makedirs(TARGET_DIR, exist_ok=True)
    for name, data in derive_all().items():
        with open(os.path.join(TARGET_DIR, name), "wb") as fh:
            fh.write(data)
        print("wrote %s (%d bytes)" % (os.path.join(TARGET_DIR, name), len(data)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
