"""Fixture and pattern gates for `scoop-rover-depot` and its lane MINE-25.

DERIVED by `harness/tools/build_scoop_rover_depot.py` from the committed `miner-rover-depot`, so a
change to that save must re-run the builder. The pattern cells run each new required pattern of the
lane against a line built from the C# format string named beside it, and against what the line says
when the scoop is not seen.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import importlib.util
import os
import sys
import tomllib
import unittest

_HARNESS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LANE = os.path.join(_HARNESS, "scenarios", "MINE-25-scooped-gas-depot-route.toml")
R = "e6b3a0d2c1f24d6f8a0b1c2d3e4f5a6b"


def _builder():
    path = os.path.join(_HARNESS, "tools", "build_scoop_rover_depot.py")
    sys.path.insert(0, os.path.dirname(path))
    spec = importlib.util.spec_from_file_location("build_scoop_rover_depot", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class ScoopRoverDepotTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.b = _builder()
        lines = cls.b.build_sfs().split("\n")
        cls.miner, cls.probe, cls.depot = [
            lines[s:e] for s, e, _ in cls.b.landed.vessel_blocks(lines)]
        cls.miner_parts, cls.depot_parts = [
            [v[s:e] for s, e in cls.b.variants.part_blocks(v)] for v in (cls.miner, cls.depot)]
        with open(LANE, "rb") as fh:
            cls.spec = tomllib.load(fh)
        cls.steps = cls.spec["driver"]["steps"]
        cls.required = cls.spec["expectations"]["logContracts"]["required"]

    def _one(self, part):
        hits = [p for p in self.required if part in p]
        self.assertEqual(1, len(hits), part)
        return hits[0]

    def _mass(self, parts):
        return sum(float(l.split(" = ")[1]) for p in parts for l in p if l.startswith("\t\t\t\tmass = "))

    def test_committed_fixture_is_the_builder_output(self):
        self.assertEqual([], self.b.committed_problems())

    def test_the_scoop_took_the_drills_place(self):
        names = [self.b._name(p) for p in self.miner_parts]
        self.assertEqual(25, len(names))
        self.assertNotIn(self.b.depot.DRILL_NAME, names)
        self.assertEqual(self.b.SCOOP_INDEX, names.index(self.b.SCOOP_NAME))
        self.assertEqual(self.b.PARENT_NAME, names[self.b.SCOOP_PARENT])
        scoop = self.miner_parts[-1]
        self.assertEqual(1, scoop.count("\t\t\t\tMODULE"))
        self.assertIn("\t\t\t\t\tEnabled = False", scoop)
        self.assertNotIn("\t\t\t\tRESOURCE", scoop)
        self.assertEqual(24, len(self.depot_parts))

    def test_the_scoop_looks_at_the_sky(self):
        depot, top = self.b.depot, self.b.depot._top
        intake = depot._qrot(depot._parse_quat(self.b.SCOOP_ROTATION), (1.0, 0.0, 0.0))
        world = depot._qrot(depot._parse_quat(top(self.miner, "rot")), intake)
        normal = depot._surface_normal(float(top(self.miner, "lat")), float(top(self.miner, "lon")))
        self.assertGreater(sum(a * b for a, b in zip(world, normal)), 0.999)

    def test_the_rover_stays_the_heavier_ship(self):
        # Vessel.GetDominantVessel: the same type, so the larger mass keeps its name in the dock.
        self.assertGreater(self._mass(self.miner_parts), self._mass(self.depot_parts) + 1.0)

    def test_every_ore_tank_has_room_for_both_gases(self):
        for parts in (self.miner_parts, self.depot_parts):
            tanks = [p for p in parts if self.b._name(p) == self.b.depot.ORE_TANK_NAME]
            self.assertEqual(2, len(tanks))
            for tank in tanks:
                self.assertEqual(3, tank.count("\t\t\t\tRESOURCE"))
                for gas in self.b.GASES:
                    at = tank.index("\t\t\t\t\tname = " + gas)
                    self.assertEqual(["\t\t\t\t\tamount = 0", "\t\t\t\t\tmaxAmount = 200"],
                                     tank[at + 1:at + 3])

    def test_the_lane_names_the_fixtures_ids(self):
        ids = self.b.depot.depot_ids()
        self.assertIn("\t\t\t\tpersistentId = %d" % ids["depotOreTankPersistentId"],
                      [l for p in self.depot_parts for l in p])
        moves = [s["args"] for s in self.steps if s.get("args", {}).get("button") == "transfer"]
        self.assertEqual([(str(ids["depotOreTankPersistentId"]), g) for g in self.b.GASES],
                         [(m["partPid"], m["resource"]) for m in moves])
        presses = [s["args"] for s in self.steps if s.get("args", {}).get("button") == "menu"]
        self.assertEqual(["EnableHarvester", "DisableHarvester", "EnableHarvester"],
                         [p["event"] for p in presses])
        self.assertEqual({self.b.SCOOP_NAME}, {p["part"] for p in presses})
        full = next(s for s in self.steps if "400" in s.get("args", {}).get("expect", ""))
        self.assertEqual("LqdNitrogen:%d;LqdOxygen:%d" % ((2 * self.b.GAS_PER_TANK,) * 2),
                         full["args"]["expect"])

    def test_the_window_pattern(self):
        # FlightRecorder.cs "Harvest window opened", FormatPlausibleRates, FormatUncappedRates
        pattern = self._one("Harvest window opened")
        line = ("Harvest window opened: window=w1 ut=32.14 converters=[%s] res=8 atStart=0 "
                "trigger=toggle plausibleRates=%s converterInputs=[]%s")
        scoop = "%d:ModuleSpaceDustHarvester:" % self.b.derive_uint("scoop|persistentId")
        rates = " uncappedRates=[LqdNitrogen:2.4163568773234201,LqdOxygen:0.50877192982456143]"
        endless = "[LqdNitrogen:Infinity,LqdOxygen:Infinity]"
        self.assertRegex(line % (scoop, endless, rates), pattern)
        self.assertRegex(line % (scoop, "[LqdCO2:Infinity,LqdNitrogen:Infinity,LqdOxygen:Infinity]",
                                 rates.replace("=[", "=[LqdCO2:0.0006,")), pattern)
        self.assertNotRegex(line % (scoop, endless, ""), pattern)
        # 2027-01-01_2139: the mod had read no map of gases
        self.assertNotRegex(line % (scoop, endless, " uncappedRates=[LqdNitrogen:0,LqdOxygen:0]"), pattern)
        self.assertEqual(["spacecenter", None], [s["args"].get("scene") for s in self.steps if s["cmd"] == "LoadGame"])
        self.assertNotRegex(line % (scoop, "unbounded", rates), pattern)

    def test_the_press_pattern_names_the_scoop(self):
        # ParsekTestCommandAddon.PartAction.cs: partId is the part's flightID, the saved uid.
        self.assertRegex("partaction applied button=menu pid=110406740 part='%s' partId=%d "
                         "event=EnableHarvester newPid=0" % (self.b.SCOOP_NAME, self.b.derive_uint("scoop|uid")),
                         self._one("event=EnableHarvester"))

    def test_the_jump_pattern(self):
        # ConverterJumpPolicy.cs Apply
        pattern = self._one("Converter jump policy")
        line = ("MISSIONMARK label=mine25-jump ut=121.00\n[Parsek][INFO][TimeJump] Converter jump "
                "policy (forward): pre=121.5 post=8000.0 working time for every ship here, "
                "loadedModLabs=0 modScenarios=0 spans=1 backgroundShips=0 gasScoops=%d")
        self.assertRegex(line % 1, pattern)
        self.assertNotRegex(line % 0, pattern)

    def test_the_analysis_patterns(self):
        # RouteAnalysisEngine.cs "RouteAnalysis eligible" and the undocked-start verdict
        self.assertRegex("RouteAnalysis eligible: source=%s window=w2 stops=1 resources=2 load=0 "
                         "inventory=0 inventoryLoad=0 harvestData=1 harvestOrigin=1 midTreeOrigin=0" % R,
                         self._one("RouteAnalysis eligible"))
        origin = self._one("fully harvest-covered")
        line = "RouteAnalysis: undocked start fully harvest-covered -> harvest origin originRec=%s resources=%d"
        self.assertRegex(line % (R, 2), origin)
        self.assertNotRegex(line % (R, 1), origin)

    def test_the_cargo_patterns(self):
        # TestCommandPartAction.cs FormatTransferTail; LiveDeliveryWriters.cs "Delivery write"
        for gas, amount in (("LqdNitrogen", "96.4512"), ("LqdOxygen", "20.3105")):
            moved = next(p for p in self.required if "button=transfer" in p and gas in p)
            line = ("partaction applied button=transfer pid=110406740 part='RadialOreTank' partId=864846284 "
                    "event= newPid=0 count=1 resource=%s moved=%s sources=2 destBefore=0.0000 "
                    "destAfter=%s destMax=200.0000")
            self.assertRegex(line % (gas, amount, amount), moved)
            self.assertNotRegex(line % (gas, "0.0004", "0.0004"), moved)
            write = next(p for p in self.required if p.startswith("Delivery write") and gas in p)
            self.assertRegex("Delivery write: route=%s dest=Ore Depot pid=77 resource=%s requested=%s "
                             "written=%s tankBefore=1 tankAfter=2 capacity=400 path=loaded parts=all"
                             % (R, gas, amount, amount), write)


if __name__ == "__main__":
    unittest.main()
