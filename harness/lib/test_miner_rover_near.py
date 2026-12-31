"""Fixture gates for `miner-rover-near` (`miner-rover-watched` with the watcher in Warp reach).

DERIVED by `harness/tools/build_miner_rover_near.py`; these cells pin what its lanes depend on: the
bytes are the builder's, and the watcher stands inside Real Spawn Control's 100 m Warp limit with a
margin, clear of the miner's spawn.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import math
import os
import sys
import unittest

_HARNESS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, os.path.join(_HARNESS, "tools"))
import build_miner_rover_near as builder  # noqa: E402


class MinerRoverNearFixtureTests(unittest.TestCase):

    def test_committed_fixture_is_the_builder_output(self):
        self.assertEqual([], builder.committed_problems(),
                         "re-run python harness/tools/build_miner_rover_near.py")

    def test_the_watcher_is_within_the_warp_limit(self):
        landed = builder.watched.landed
        lines = landed._read(os.path.join(builder.OUT_DIR, "persistent.sfs")).split("\n")
        spots = []
        for start, end, _name in landed.vessel_blocks(lines):
            top = {}
            for line in lines[start:end]:
                for key in ("lat", "lon"):
                    if line.startswith("\t\t\t%s = " % key):
                        top.setdefault(key, float(line.split(" = ")[1]))
            spots.append(top)
        self.assertEqual(2, len(spots))
        dist = 600000.0 * math.hypot(math.radians(spots[0]["lat"] - spots[1]["lat"]),
                                     math.radians(spots[0]["lon"] - spots[1]["lon"]))
        self.assertGreater(dist, 70.0)
        self.assertLess(dist, 90.0)


if __name__ == "__main__":
    unittest.main()
