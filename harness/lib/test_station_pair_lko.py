"""Fixture gates for `station-pair-lko` (the LSD-5 host), `station-pair-rcs-lko` (the STY-0
and RDK-4 host) and `station-trio-rcs-lko` (the STY-1 host).

DERIVED by `harness/tools/build_station_pair_lko.py` from the committed `lab-lko-sandbox`
plus donor part texts (`bdock-recorded`, `miner-rover-full`, `b18-dres-pad`), through
`build_ast_klaw_fixtures.py`'s writer, so a change to any of them must re-run the builder.
These cells pin what LSD-5 reads: the vessel set and the active tug, the persistentIds and
part pids the spec names, the Ore each tank starts with (Station A 3 x 75, Station B and
the tug empty), Station A's one Sepratron with 1 unit of SolidFuel and every heavy part of
Station A on the stack axis, the three Ready Jr ports, the stations' along-track places
(A ahead, B behind) on the tug's own orbit, and well-formed part trees. The variant runs the
same cells with its own Ore (Station A's 75 in one tank) and adds Station B's RCS ring;
the trio runs the variant's cells and adds Station C, with the other three vessels unchanged.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import importlib.util
import os
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
_HARNESS = os.path.dirname(_HERE)


def _load():
    path = os.path.join(_HARNESS, "tools", "build_station_pair_lko.py")
    spec = importlib.util.spec_from_file_location("build_station_pair_lko", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


P = "\t\t\t\t"
VK = "\t\t\t"


class StationPairFixtureTests(unittest.TestCase):

    NAME = "station-pair-lko"
    ORE_A = [75.0, 75.0, 75.0]
    STATIONS = ("Station A", "Station B")

    @classmethod
    def setUpClass(cls):
        cls.b = _load()
        cls.akf = cls.b.akf
        cls.lines = cls.akf._lines(cls.NAME)
        blocks = cls.akf.vessel_blocks(cls.lines)
        cls.order = [n for _s, _e, n in blocks]
        cls.vessels = {n: cls.lines[s:e] for s, e, n in blocks}

    def _parts(self, vessel):
        v = self.vessels[vessel]
        return [v[s:e] for s, e in self.akf.part_ranges(v)]

    def _hv(self, part, key):
        return self.akf._value(part[2:], P, key)

    def _res(self, part, name):
        at = part.index(P + "\tname = " + name)
        return float(part[at + 1].split(" = ")[1]), float(part[at + 2].split(" = ")[1])

    def _mna(self, vessel):
        v = self.vessels[vessel]
        at = v.index(VK + "ORBIT")
        orbit = v[at:self.akf._block_end(v, at)]
        return (float(self.akf._value(orbit, P, "MNA")), float(self.akf._value(orbit, P, "SMA")),
                [l for l in orbit if not l.startswith(P + "MNA = ")])

    def test_committed_bytes_match_the_builder(self):
        self.assertEqual([], self.b.committed_problems(self.NAME),
                         "re-run python harness/tools/build_station_pair_lko.py")

    def test_vessel_set_types_pids_and_the_active_tug(self):
        b = self.b
        self.assertEqual(self.order, [b.TUG_NAME] + list(self.STATIONS))
        self.assertIn("\t\tactiveVessel = 0", self.lines)
        for name, vtype in [(b.TUG_NAME, "Probe")] + [(n, "Station") for n in self.STATIONS]:
            v = self.vessels[name]
            self.assertEqual(self.akf._value(v, VK, "type"), vtype)
            self.assertEqual(self.akf._value(v, VK, "persistentId"), str(b.VESSEL_PIDS[name]))
            self.assertEqual(self.akf._value(v, VK, "sit"), "ORBITING")
        self.assertEqual(b.VESSEL_PIDS, {"LSD5 Tug": 2710511000, "Station A": 2710512000,
                                         "Station B": 2710513000, "Station C": 2710514000})

    def test_the_part_pids_the_spec_names(self):
        b = self.b
        named = ((b.TUG_NAME, b.TUG_ORE_TANK, "RadialOreTank", "2710011007"),
                 (b.STATION_A, b.A_SEPRATRON, "sepMotor1", "2710012006"),
                 (b.STATION_B, b.B_FIRST_TANK, "RadialOreTank", "2710013003"))
        for vessel, index, part_name, pid in named:
            with self.subTest(vessel=vessel):
                part = self._parts(vessel)[index]
                self.assertEqual(self._hv(part, "name"), part_name)
                self.assertEqual(self._hv(part, "persistentId"), pid)
                self.assertEqual(b.part_pid(vessel, index), pid)

    def test_the_ore_each_tank_starts_with(self):
        expected = {self.b.TUG_NAME: [0.0], self.b.STATION_A: self.ORE_A,
                    self.b.STATION_B: [0.0, 0.0, 0.0]}
        for vessel, amounts in expected.items():
            with self.subTest(vessel=vessel):
                tanks = [p for p in self._parts(vessel)
                         if self._hv(p, "name") == "RadialOreTank"]
                self.assertEqual([self._res(p, "Ore") for p in tanks],
                                 [(a, 75.0) for a in amounts])

    def test_station_a_carries_one_sepratron_with_one_unit_on_the_axis(self):
        parts = self._parts(self.b.STATION_A)
        seps = [p for p in parts if self._hv(p, "name") == "sepMotor1"]
        self.assertEqual(len(seps), 1)
        self.assertEqual(self._res(seps[0], "SolidFuel"), (1.0, 8.0))
        self.assertIn(P + "\tEngineIgnited = False", seps[0])
        # Every heavy part (the cargo and the motor) at one point on the axis, above the
        # OKTO and so behind the port (at the origin they blocked the dock).
        for p in parts:
            if self._hv(p, "name") in ("sepMotor1", "RadialOreTank"):
                self.assertEqual(self._hv(p, "position"), self.b.CARGO_POS)
        self.assertEqual(self.b.CARGO_POS, "0,1,0")
        self.assertFalse(any(self._hv(p, "name") == "sepMotor1"
                             for v in (self.b.TUG_NAME, self.b.STATION_B)
                             for p in self._parts(v)))

    def test_three_ready_jr_ports_on_the_stack_axis(self):
        expected = {self.b.TUG_NAME: "0,0.187,0", self.b.STATION_A: "0,-0.187,0",
                    self.b.STATION_B: "0,0.187,0"}
        for vessel, pos in expected.items():
            with self.subTest(vessel=vessel):
                ports = [p for p in self._parts(vessel)
                         if self._hv(p, "name") == "dockingPort3"]
                self.assertEqual(len(ports), 1)
                self.assertEqual(self._hv(ports[0], "position"), pos)
                states = [l for l in ports[0] if l == P + "\tstate = Ready"]
                self.assertEqual(len(states), 1)

    def test_the_stations_ride_the_tugs_orbit_ahead_and_behind(self):
        tug_mna, sma, tug_rest = self._mna(self.b.TUG_NAME)
        for vessel, metres in ((self.b.STATION_A, self.b.A_AHEAD_M),
                               (self.b.STATION_B, -self.b.B_BEHIND_M)):
            with self.subTest(vessel=vessel):
                mna, _sma, rest = self._mna(vessel)
                self.assertEqual(rest, tug_rest)
                self.assertAlmostEqual((mna - tug_mna) * sma, metres, places=3)

    def test_part_trees_are_well_formed(self):
        for vessel in self.order:
            parts = self._parts(vessel)
            with self.subTest(vessel=vessel):
                for i, p in enumerate(parts):
                    parent = int(self._hv(p, "parent"))
                    self.assertTrue(0 <= parent < len(parts))
                    self.assertTrue(i == 0 or parent < i, (i, parent))
                    for l in p:
                        if l.startswith(P + "attN = ") or l.startswith(P + "srfN = "):
                            idx = int(l.rsplit(",", 1)[1])
                            self.assertTrue(-1 <= idx < len(parts), l)
                        if l.startswith(P + "sym = "):
                            self.assertTrue(0 <= int(l.split(" = ")[1]) < len(parts), l)

    def test_save_edits(self):
        self.assertIn("\t\t\tEnableCommNet = False", self.lines)
        self.assertIn("\t\t\tEnableFullSASInSandbox = True", self.lines)
        self.assertIn("\tTitle = %s (SANDBOX)" % self.NAME, self.lines)

    def test_station_b_has_no_rcs(self):
        self.assertFalse(any(self._hv(p, "name") in ("RCSBlock.v2", "radialRCSTank")
                             for p in self._parts(self.b.STATION_B)))


class StationPairRcsFixtureTests(StationPairFixtureTests):
    """The variant: every cell above, Station A's Ore in one tank, and an RCS ring with
    monopropellant on Station B."""

    NAME = "station-pair-rcs-lko"
    ORE_A = [75.0, 0.0, 0.0]

    def test_station_b_has_no_rcs(self):
        """Here it has: four blocks and 40 MonoPropellant at the height of its centre of
        mass, after the six parts the other lanes name."""
        parts = self._parts(self.b.STATION_B)
        self.assertEqual(len(parts), 12)
        self.assertEqual([self._hv(p, "name") for p in parts[6:]],
                         ["RCSBlock.v2"] * 4 + ["radialRCSTank"] * 2)
        for p in parts[6:]:
            self.assertEqual(self._hv(p, "position").split(",")[1], self.b.RCS_RING_B_Y)
        self.assertEqual([self._res(p, "MonoPropellant") for p in parts[10:]],
                         [(20.0, 20.0)] * 2)

    def test_station_as_ore_sits_in_the_tank_the_hand_back_names(self):
        part = self._parts(self.b.STATION_A)[self.b.A_FIRST_TANK]
        self.assertEqual(self._hv(part, "persistentId"), "2710012003")
        self.assertEqual(self._res(part, "Ore"), (75.0, 75.0))

    def test_the_tug_is_the_other_fixtures_tug(self):
        lines = self.akf._lines(self.b.NAME)
        s, e = next((s, e) for s, e, n in self.akf.vessel_blocks(lines)
                    if n == self.b.TUG_NAME)
        self.assertEqual(self.vessels[self.b.TUG_NAME], lines[s:e])


class StationTrioFixtureTests(StationPairRcsFixtureTests):
    """The variant with a third station: every cell above, plus Station C."""

    NAME = "station-trio-rcs-lko"
    STATIONS = ("Station A", "Station B", "Station C")

    def test_the_other_three_vessels_are_the_variants(self):
        lines = self.akf._lines(self.b.RCS_NAME)
        for s, e, n in self.akf.vessel_blocks(lines):
            with self.subTest(vessel=n):
                self.assertEqual(self.vessels[n], lines[s:e])

    def test_station_c_is_empty_stock_and_has_a_ready_port(self):
        parts = self._parts(self.b.STATION_C)
        self.assertEqual([self._hv(p, "name") for p in parts],
                         ["probeCoreOcto.v2", "dockingPort3", "batteryBankMini"]
                         + ["RadialOreTank"] * 3)
        self.assertEqual([self._res(p, "Ore") for p in parts[3:]], [(0.0, 75.0)] * 3)
        self.assertEqual(self._hv(parts[self.b.C_FIRST_TANK], "persistentId"), "2710014003")
        self.assertEqual(self._hv(parts[1], "position"), "0,0.187,0")
        self.assertIn(P + "\tstate = Ready", parts[1])

    def test_station_c_rides_the_same_orbit_eight_kilometres_behind(self):
        tug_mna, sma, tug_rest = self._mna(self.b.TUG_NAME)
        mna, _sma, rest = self._mna(self.b.STATION_C)
        self.assertEqual(rest, tug_rest)
        self.assertAlmostEqual((mna - tug_mna) * sma, -8000.0, places=3)

    def test_no_identity_is_shared_between_the_vessels(self):
        for key in ("uid", "cid", "persistentId"):
            ids = [self._hv(p, key) for v in self.order for p in self._parts(v)]
            self.assertEqual(len(ids), len(set(ids)), key)


if __name__ == "__main__":
    unittest.main()
