#!/usr/bin/env python3
"""Build the committed `miner-rover-near` fixture BY CONSTRUCTION (a miner with a neighbour in Warp reach).

`miner-rover-watched` with one change: `Miner Watcher` stands 80 m north of the miner, not 120 m.
Real Spawn Control's Warp needs the player within 100 m of the ghost (owner, 2026-12-31), so the
lanes that warp to the real rover (MINE-7, MINE-8, MINE-9, MINE-13, PP-155) fly from here; every
other lane of the base keeps its 120 m. EDITED: the watcher's `lat`, the `Title`.

`--check` re-derives and compares every file against the committed bytes;
`harness/lib/test_miner_rover_near.py` runs it in-process.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import os
import sys
from typing import Dict, List

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, _HERE)
import build_miner_rover_watched as watched  # noqa: E402

BASE_DIR = watched.OUT_DIR
OUT_DIR = os.path.join(watched.SAVES, "miner-rover-near")
# The miner stands at lat 0.0296162; 80 m due north of it on Kerbin's 600 km radius.
WATCHER_LAT = "0.037255600"
TITLE = "miner-rover-near (SANDBOX)"


def _replace_once(text: str, old: str, new: str) -> str:
    assert text.count(old) == 1, (old, text.count(old))
    return text.replace(old, new)


def expected_files() -> Dict[str, bytes]:
    files = {}
    for root, _dirs, names in os.walk(BASE_DIR):
        for name in names:
            path = os.path.join(root, name)
            files[os.path.relpath(path, BASE_DIR).replace(os.sep, "/")] = \
                watched.landed._read_bytes(path)
    sfs = files["persistent.sfs"].decode("utf-8")
    sfs = _replace_once(sfs, "\t\t\tlat = " + watched.WATCHER_LAT + "\n",
                        "\t\t\tlat = " + WATCHER_LAT + "\n")
    sfs = _replace_once(sfs, "\tTitle = " + watched.TITLE + "\n", "\tTitle = " + TITLE + "\n")
    files["persistent.sfs"] = sfs.encode("utf-8")
    return files


def committed_problems() -> List[str]:
    want = expected_files()
    have = {}
    for root, _dirs, names in os.walk(OUT_DIR):
        for name in names:
            path = os.path.join(root, name)
            have[os.path.relpath(path, OUT_DIR).replace(os.sep, "/")] = \
                watched.landed._read_bytes(path)
    return sorted(["missing " + r for r in want if r not in have]
                  + ["unexpected " + r for r in have if r not in want]
                  + ["drift in " + r for r in want if r in have and have[r] != want[r]])


def main(argv: List[str]) -> int:
    if argv == ["--check"]:
        problems = committed_problems()
        for p in problems:
            print("DRIFT: " + p)
        print("OK" if not problems else "FAIL")
        return 0 if not problems else 1
    for rel, data in expected_files().items():
        path = os.path.join(OUT_DIR, rel.replace("/", os.sep))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as fh:
            fh.write(data)
    print("wrote " + OUT_DIR)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
