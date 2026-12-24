"""Fixture and pattern gates for `miner-rover-pad` and its lane MINE-17.

DERIVED by `harness/tools/build_miner_rover_pad.py` from the committed `miner-rover-depot`, so
a change to that save must re-run the builder. The pattern cells run each new required pattern
of the lane against a line built from the C# format string named beside it, and the clamp's own
patterns against the line a missing clamp would print.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import importlib.util
import os
import re
import sys
import tomllib
import unittest

_HARNESS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LANE = os.path.join(_HARNESS, "scenarios", "MINE-17-launched-miner-mining-start-clamp.toml")
R = "e6b3a0d2c1f24d6f8a0b1c2d3e4f5a6b"


def _builder():
    path = os.path.join(_HARNESS, "tools", "build_miner_rover_pad.py")
    sys.path.insert(0, os.path.dirname(path))
    spec = importlib.util.spec_from_file_location("build_miner_rover_pad", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _verdict(reduced, ore):
    # RouteAnalysisEngine.HarvestStart.cs, "eligible harvestStart"
    return ("[Parsek][INFO][Route] RouteAnalysis trim eligible harvestStart window=w1 "
            "spanStartUT=60.02 body=Kerbin contributing=1 needed=[Ore] cheatSkipped=0 "
            "dockedSkipped=0 openStays=0 bridges=0 carrierLine=2 windowsBeforeStart=0 stops=1 "
            "droppedStops=0 clampReduced=%d clampDropped=0 harvest=[Ore:%s] caps=0 "
            "tree=%s start=Harvest" % (reduced, ore, R))


def _delivery(ore):
    # LiveDeliveryWriters.cs, "Delivery write"
    return ("[Parsek][INFO][Route] Delivery write: route=%s dest=Ore Depot pid=77 resource=Ore "
            "requested=%s written=%s tankBefore=43.06 tankAfter=46.12 capacity=150 path=loaded "
            "parts=all" % (R, ore, ore))


class MinerRoverPadTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.builder = _builder()
        with open(LANE, "rb") as fh:
            cls.spec = tomllib.load(fh)
        cls.required = cls.spec["expectations"]["logContracts"]["required"]

    def _one(self, start):
        hits = [p for p in self.required if p.startswith(start)]
        self.assertEqual(1, len(hits), start)
        return hits[0]

    def test_committed_fixture_is_the_builder_output(self):
        self.assertEqual([], self.builder.committed_problems())

    def test_the_miner_is_a_launch_with_ore_and_the_depot_is_not(self):
        lines = self.builder.build_sfs().split("\n")
        blocks = self.builder.landed.vessel_blocks(lines)
        miner, _probe, depot = [lines[s:e] for s, e, _ in blocks]
        self.assertIn("\t\t\tsit = PRELAUNCH", miner)
        self.assertIn("\t\t\tsit = LANDED", depot)
        self.assertEqual(2, miner.count("\t\t\t\t\tamount = %d" % self.builder.ORE_PER_TANK))
        self.assertIn("\t\tactiveVessel = 0", lines)

    def test_the_lane_reads_the_ore_the_fixture_holds(self):
        first = next(s for s in self.spec["driver"]["steps"] if s.get("label") == "r0")
        self.assertEqual("Ore:%d" % self.builder.ORE_ABOARD, first["args"]["expect"])
        self.assertEqual("fixtures/saves/miner-rover-pad", self.spec["fixture"]["saveTemplate"])

    def test_the_launch_start_pattern(self):
        # FlightRecorder.StartRecording.cs CaptureStartLocation
        line = ("[Parsek][VERBOSE][Recorder] Start location captured: body=Kerbin, "
                "biome=Grasslands, situation=%s, launchSite=%s, launchSiteGate=%s")
        pattern = self._one("Start location captured")
        self.assertRegex(line % ("Prelaunch", "Launch Pad", "prelaunch"), pattern)
        self.assertNotRegex(line % ("Landed", "(null)", "not-a-launch-start"), pattern)

    def test_the_clamp_patterns_red_without_the_clamp(self):
        verdict = self._one("RouteAnalysis trim eligible harvestStart")
        self.assertRegex(_verdict(1, "3.0634875677206495"), verdict)
        self.assertNotRegex(_verdict(0, "3.0634875677206495"), verdict)
        write = self._one("Delivery write")
        self.assertRegex(_delivery("3.0634523481529912"), write)
        self.assertNotRegex(_delivery("43.063487567720649"), write)

    def test_the_trim_patterns(self):
        # RouteTrimService.Apply.cs "Trim applied"; ParsekTestCommandAddon.RouteCommand.cs
        self.assertRegex(
            "Trim applied: route=e6b3a0d2 old=[start=Default] new=[start=Harvest] "
            "oldSpan=31.64..1839.02 newSpan=60.02..1839.02 transit=1779 interval=1779 cadence=1 "
            "stops=1->1 adoptionsKept=0 adoptionsDropped=0 holdCleared=none status=Paused",
            self._one("Trim applied"))
        self.assertRegex(
            "routecommand complete action=trim route=%s name='MINE17 Ore Run' match=name "
            "start=mining end=1 spanStartUT=60.02" % R, self._one("routecommand complete action=trim"))

    def test_the_last_reading_wants_the_mined_ore_alone(self):
        tail = ("cmd=ReadVesselResources start\nreadvesselresources expect resource=Ore "
                "expected=43.0635 actual=%s diff=%s tolerance=0.0100 match=false")
        head = "MISSIONMARK label=mine17-delivered ut=8000\n"
        pattern = next(p for p in self.required if "label=mine17-delivered" in p)
        self.assertTrue(re.search(pattern, head + tail % ("46.1269", "3.0634")))
        self.assertFalse(re.search(pattern, head + tail % ("86.1270", "43.0635")))


if __name__ == "__main__":
    unittest.main()
