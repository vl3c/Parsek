"""Fixture and pattern gates for `miner-pad-neighbour` and its lane MINE-20.

DERIVED by `harness/tools/build_miner_pad_neighbour.py` from the committed
`rover-crash-watched`, `psub-pad` (the pad's spawn point) and the mining rover's craft file. The
pattern cells run each new required pattern of the lane against a line built from the C# format
string named beside it.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import importlib.util
import math
import os
import sys
import tomllib
import unittest

_HARNESS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LANE = os.path.join(_HARNESS, "scenarios", "MINE-20-launched-miner-looks-at-another-ship.toml")
T = "e6b3a0d2c1f24d6f8a0b1c2d3e4f5a6b"


def _builder():
    path = os.path.join(_HARNESS, "tools", "build_miner_pad_neighbour.py")
    sys.path.insert(0, os.path.dirname(path))
    spec = importlib.util.spec_from_file_location("build_miner_pad_neighbour", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class MinerPadNeighbourTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.b = _builder()
        with open(LANE, "rb") as fh:
            cls.spec = tomllib.load(fh)
        cls.required = cls.spec["expectations"]["logContracts"]["required"]
        lines = cls.b.build_sfs().split("\n")
        cls.sfs = lines
        cls.blocks = {n: lines[s:e] for s, e, n in cls.b.landed.vessel_blocks(lines)}
        cls.craft = cls.b.build_craft()

    def _one(self, part):
        hits = [p for p in self.required if part in p]
        self.assertEqual(1, len(hits), part)
        return hits[0]

    def _top(self, name, key):
        return self.b.depot._top(self.blocks[name], key)

    def test_committed_fixture_is_the_builder_output(self):
        self.assertEqual([], self.b.committed_problems())

    def test_the_neighbour_is_loaded_and_packed_seen_from_the_pad(self):
        self.assertEqual(["Miner Watcher", "Ore Depot"], list(self.blocks))
        self.assertIn("\t\tactiveVessel = 0", self.sfs)
        n = [self.b.depot._surface_normal(float(self._top(v, "lat")), float(self._top(v, "lon")))
             for v in self.blocks]
        meters = math.dist(n[0], n[1]) * self.b.depot.KERBIN_RADIUS
        # Stock's landed ranges: unpacked under 350 m, loaded within 2250 m.
        self.assertTrue(350 < meters < 2250, meters)

    def test_nothing_in_the_save_blocks_the_pad(self):
        # ShipConstruction.FindVesselsLandedAt recovers every landedAt that contains the site.
        for name in self.blocks:
            self.assertEqual("", self._top(name, "landedAt"))

    def test_the_craft_is_the_empty_miner_with_a_port(self):
        self.assertEqual(28, self.craft.count("\nPART\n"))
        self.assertEqual(4, self.craft.count("\tpart = MiniDrill_"))
        self.assertNotIn("Restock", self.craft)
        cargo = self.b.cargo_aboard(self.craft)
        self.assertEqual(0.0, sum(v for k, v in cargo.items() if k != "ElectricCharge"))
        self.assertGreater(cargo["ElectricCharge"], 0)
        # It stands where it rolls out, and DriveVessel brakes it again after a drive.
        self.assertEqual(4, self.craft.count("\t\tbrakeInput = 1\n"))
        self.assertNotIn("brakeInput = 0", self.craft)
        # Both ends of the port's joint, or KSP drops the part at load.
        self.assertIn("\tlink = " + self.b.PORT, self.craft)
        self.assertIn("\tattN = top," + self.b.PORT + "_0|", self.craft)
        self.assertIn("\tattN = bottom," + self.b.ADAPTER + "_0|", self.craft)

    def test_the_lane_names_the_fixtures_ids(self):
        steps = self.spec["driver"]["steps"]
        away = next(s for s in steps if s["cmd"] == "SimulateStockSwitchClick")
        self.assertEqual(self._top("Miner Watcher", "persistentId"), away["args"]["pid"])
        tank = next(s for s in steps if s.get("label") == "tr")["args"]["partPid"]
        self.assertIn("\t\t\t\tpersistentId = " + tank, self.blocks["Ore Depot"])
        depot_pid = self._top("Ore Depot", "persistentId")
        self.assertTrue(any(s["cmd"] == "ReadVesselResources"
                            and s["args"]["pid"] == depot_pid for s in steps))
        launch = next(s for s in steps if s["cmd"] == "GoToEditor")
        self.assertEqual(self.b.CRAFT_NAME, launch["args"]["craft"])

    def test_the_switch_patterns(self):
        # MapFocusObjectOnSelectPatch.cs "pre-switch auto-resolve"
        head = "MISSIONMARK label=mine20-switch-away ut=1300.02\n"
        self.assertRegex(head + "pre-switch auto-resolve: resolution=Merge "
                         "case=C-loaded-separate-committed autoMerge=True tree=x",
                         self._one("pre-switch auto-resolve"))
        # FlightRecorder.cs CaptureLogisticsAtForcedStop
        kept = self._one("Route bookkeeping kept")
        line = "Route bookkeeping kept at forced-stop: pid=2658259379 harvestWindows=%d runManifest=%s"
        self.assertRegex(head + line % (1, "complete"), kept)
        self.assertNotRegex(head + line % (0, "complete"), kept)
        self.assertNotRegex(head + line % (1, "start-only"), kept)

    def test_the_switch_back_patterns(self):
        back = "MISSIONMARK label=mine20-switch-back ut=1900.02\n"
        # ParsekFlight.TreeRestore.cs NoteSwitchBackToFreshRollout and the restore
        self.assertRegex(back + "FreshRollout: switched back to 'Pad Miner' pid=2658259379 "
                         "whose flight is saved (rec=a tree=b)", self._one("switched back to"))
        self.assertRegex(back + "TryRestoreCommittedTreeForSpawnedActiveVessel: restored tree "
                         "'Pad Miner' for vessel 'Pad Miner' pid=2658259379 via "
                         "ResumeActiveRecording (continues in new segment 'c')",
                         self._one("restored tree"))
        trees = self._one("mine20-trees-")
        self.assertRegex("MISSIONMARK label=mine20-trees-%s-%s ut=1915" % (T, T), trees)
        self.assertNotRegex("MISSIONMARK label=mine20-trees-%s-%s ut=1915" % (T, "0" * 32), trees)
        # FlightRecorder.cs "Harvest window opened"
        window = "Harvest window opened: window=w2 ut=%s converters=[Surface Harvester] res=2 " \
                 "atStart=%d trigger=recording-start plausibleRates=[]"
        self.assertRegex(back + window % ("1900.80", 1), self._one("atStart=1"))
        self.assertRegex(back + window % ("1899.9834637451079", 1), self._one("atStart=1"))
        for ut in ("129.87999999999317", "130.04"):
            self.assertRegex(window.replace("recording-start", "toggle") % (ut, 0),
                             self._one("atStart=0"))
        # FlightRecorder.StartRecording.cs CaptureRunCargoManifestAtStart
        self.assertRegex(back + "RouteRunManifest start written to tree recording: "
                         "recording=ee9e6e00-301c-45cc-80a7-4b7b3a85c117 parts=28 res=5",
                         self._one("RouteRunManifest start written"))

    def test_the_radiators_are_switched_on_before_the_drills(self):
        # A craft file carries them off, and a hot drill makes next to nothing.
        self.assertEqual(4, self.craft.count("\t\tIsCooling = False"))
        buttons = [s["args"]["button"] for s in self.spec["driver"]["steps"]
                   if s["cmd"] == "PartAction"]
        self.assertLess(buttons.index("radiatoron"), buttons.index("startconverter"))
        self.assertRegex("partaction applied button=radiatoron pid=2658259379 part='radPanelSm' "
                         "partPid=1 state='radiator:cooling=1' count=4 packed=0",
                         self._one("button=radiatoron"))


if __name__ == "__main__":
    unittest.main()
