"""Fixture gates for the seven `dkn-*` hosts (the DKN lanes).

DERIVED by `harness/tools/build_dock_neighbours_fixtures.py` from the committed
`lab-lko-sandbox` plus donor part texts (`bdock-recorded`, `miner-rover-full`), so a change
to any of them must re-run the builder. These cells pin what the lanes read: the vessel set
and the active vessel, the persistentIds the specs name, the ranks that decide who absorbs
whom, the drift that makes two ports meet with nobody flying, and the descent's crossing time.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import importlib.util
import math
import os
import re
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
_HARNESS = os.path.dirname(_HERE)


def _load():
    path = os.path.join(_HARNESS, "tools", "build_dock_neighbours_fixtures.py")
    spec = importlib.util.spec_from_file_location("build_dock_neighbours_fixtures", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


P = "\t\t\t\t"
VK = "\t\t\t"


class DockNeighboursFixtureTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.b = _load()
        cls.saves = {}
        for name in cls.b.FIXTURES:
            lines = cls.b.akf._lines(name)
            blocks = cls.b.akf.vessel_blocks(lines)
            cls.saves[name] = (lines, {n: lines[s:e] for s, e, n in blocks},
                               [n for _s, _e, n in blocks])

    def _key(self, fixture, vessel, key):
        return self.b.akf._value(self.saves[fixture][1][vessel], VK, key)

    def _parts(self, fixture, vessel):
        v = self.saves[fixture][1][vessel]
        return [v[s:e] for s, e in self.b.akf.part_ranges(v)]

    def _offset(self, fixture, lower, upper, dt):
        by = self.saves[fixture][1]
        (ra, va), (rb, vb) = (self.b.state_from_elements(self.b.read_orbit(by[n]), dt)
                              for n in (lower, upper))
        return [q - p for p, q in zip(ra, rb)], [q - p for p, q in zip(va, vb)]

    def test_committed_bytes_match_the_builder(self):
        for name in self.b.FIXTURES:
            self.assertEqual([], self.b.committed_problems(name),
                             "re-run python harness/tools/build_dock_neighbours_fixtures.py")

    def test_only_the_last_digits_of_an_orbit_element_may_differ(self):
        same = self.b.same_but_for_rounding
        base = b"\t\t\t\tECC = 0.010354146214026444\n\t\t\ttype = Ship"
        self.assertTrue(same(base, base))
        self.assertTrue(same(base, base.replace(b"026444", b"026591")))
        self.assertFalse(same(base, base.replace(b"0.01035414", b"0.01035415")))
        self.assertFalse(same(base, base.replace(b"Ship", b"Probe")))
        self.assertFalse(same(base, base.replace(b"ECC", b"EPH")))
        self.assertFalse(same(base, base + b"\n"))

    def test_vessel_sets_ranks_and_the_active_vessel(self):
        b = self.b
        expected = {
            b.CLAW: ([(b.DERELICT, "Ship"), (b.KLAW_NAME, "Probe")], b.KLAW_NAME, "ORBITING"),
            b.DRIFT_LKO: ([(b.STATION, "Ship"), (b.TUG, "Probe"), (b.WATCHER, "Probe")],
                          b.WATCHER, "ORBITING"),
            b.DRIFT_DESCENT: ([(b.STATION, "Ship"), (b.TUG, "Probe")], b.TUG, "SUB_ORBITAL"),
            b.DRIFT_DEPOT: ([(b.DEPOT, "Ship"), (b.TUG, "Probe")], b.TUG, "ORBITING"),
            b.DEAD_BASE: ([(b.LANDER, "Lander")], b.LANDER, "ORBITING"),
            b.TUG_KEEPS: ([(b.DEPOT, "Probe"), (b.TUG, "Probe"), (b.WATCHER, "Probe")], b.TUG,
                          "ORBITING"),
            b.BLOCKED: ([(b.STATION, "Ship"), (b.TUG, "Probe"), (b.WATCHER, "Probe")],
                        b.WATCHER, "ORBITING"),
        }
        for name, (vessels, active, sit) in expected.items():
            with self.subTest(fixture=name):
                lines, _by, names = self.saves[name]
                self.assertEqual([v for v, _t in vessels], names)
                for vessel, vtype in vessels:
                    self.assertEqual(vtype, self._key(name, vessel, "type"))
                    self.assertEqual(sit, self._key(name, vessel, "sit"))
                self.assertIn("\t\tactiveVessel = %d" % names.index(active), lines)
                self.assertIn("\tMode = SANDBOX", lines)
                self.assertIn("\tTitle = %s (SANDBOX)" % name, lines)
                self.assertIn("\t\t\tEnableCommNet = False", lines)

    def test_spec_named_persistent_ids(self):
        b = self.b
        for fixture, vessel, pid in ((b.CLAW, b.KLAW_NAME, "2710401000"),
                                     (b.CLAW, b.DERELICT, "2710521000"),
                                     (b.DRIFT_LKO, b.WATCHER, "2710522000"),
                                     (b.DRIFT_LKO, b.STATION, "2710523000"),
                                     (b.DRIFT_LKO, b.TUG, "2710524000"),
                                     (b.DRIFT_DESCENT, b.STATION, "2710523000"),
                                     (b.DRIFT_DESCENT, b.TUG, "2710524000"),
                                     (b.DRIFT_DEPOT, b.DEPOT, "2710525000"),
                                     (b.DRIFT_DEPOT, b.TUG, "2710524000"),
                                     (b.DEAD_BASE, b.LANDER, "2710526000"),
                                     (b.TUG_KEEPS, b.DEPOT, "2710525000"),
                                     (b.TUG_KEEPS, b.TUG, "2710524000"),
                                     (b.TUG_KEEPS, b.WATCHER, "2710522000"),
                                     (b.BLOCKED, b.STATION, "2710523000"),
                                     (b.BLOCKED, b.TUG, "2710524000")):
            self.assertEqual(pid, self._key(fixture, vessel, "persistentId"))

    def test_the_derelict_outweighs_the_klaw_and_stands_upright(self):
        b = self.b
        mass = {v: sum(float(b.akf._value(p[2:], P, "mass")) for p in self._parts(b.CLAW, v))
                for v in (b.KLAW_NAME, b.DERELICT)}
        self.assertGreater(mass[b.DERELICT], 2 * mass[b.KLAW_NAME])
        self.assertEqual(b.UPRIGHT, self._key(b.CLAW, b.DERELICT, "rot"))
        root = self._parts(b.CLAW, b.DERELICT)[0]
        self.assertEqual("Rockomax16.BW", b.akf._value(root[2:], P, "name"))

    def test_the_tug_drifts_straight_onto_the_station_port(self):
        b = self.b
        for fixture in (b.DRIFT_LKO, b.DRIFT_DESCENT):
            for vessel, port_y in ((b.STATION, "0,0.187,0"), (b.TUG, "0,-0.187,0")):
                self.assertEqual(b.UPRIGHT, self._key(fixture, vessel, "rot"))
                port = self._parts(fixture, vessel)[1]
                self.assertEqual("dockingPort3", b.akf._value(port[2:], P, "name"))
                self.assertEqual(port_y, b.akf._value(port[2:], P, "position"))
                self.assertIn(P + "\tstate = Ready", port)
            pos, vel = self._offset(fixture, b.STATION, b.TUG, 0.0)
            self.assertAlmostEqual(pos[2], b.DRIFT_START_M, places=3)
            self.assertAlmostEqual(vel[2], -b.DRIFT_SPEED, places=5)
            # When the ports meet: on the axis to a centimetre, under stock's 0.3 m/s.
            pos, vel = self._offset(fixture, b.STATION, b.TUG, 49.0)
            self.assertLess(pos[2], b.DOCKED_ROOT_M)
            self.assertGreater(pos[2], b.DOCKED_ROOT_M - 0.3)
            self.assertLess(max(abs(pos[0]), abs(pos[1])), 0.01)
            self.assertLess(abs(vel[2]), 0.3)

    def test_the_blocked_ports_pull_and_can_never_dock(self):
        b = self.b
        half = b.akf.PORT_TO_PORT / 2
        depth = []
        for vessel, up in ((b.STATION, 1), (b.TUG, -1)):
            core, port = self._parts(b.BLOCKED, vessel)[:2]
            self.assertEqual("probeCoreOcto.v2", b.akf._value(core[2:], P, "name"))
            self.assertIn(P + "\tstate = Ready", port)
            self.assertIn(P + "\tacquireForceTweak = 100", port)
            root = float(b.akf._value(port[2:], P, "position").split(",")[1]) * up
            depth.append(b.akf.OKTO_TO_PORT - (root + half))
        # Inside the core's hull, and the nearest the two can come: pulled, never captured, with
        # more room than the ships cross in one physics step of 0.04 s (2x warp) at 5 m/s.
        for d in depth:
            self.assertLess(d, b.akf.OKTO_TO_PORT)
        self.assertLess(sum(depth), b.ACQUIRE_RANGE_M - 0.1)
        self.assertGreater(sum(depth), b.CAPTURE_RANGE_M + 5.0 * 0.04)
        # They meet on the axis at about UT 405, and half the speed is a change of orbit.
        meet, _vel = self._offset(b.BLOCKED, b.STATION, b.TUG, 49.0)
        past, vel = self._offset(b.BLOCKED, b.STATION, b.TUG, 50.0)
        self.assertGreater(meet[2], 2 * b.akf.OKTO_TO_PORT)
        self.assertLess(past[2], 2 * b.akf.OKTO_TO_PORT)
        self.assertLess(max(abs(past[0]), abs(past[1])), 0.01)
        _r, v = b.state_from_elements(
            b.read_orbit(self.saves[b.BLOCKED][1][b.STATION]), 50.0)
        self.assertGreater(math.degrees(abs(vel[2]) / 2 / b._norm(v)), 0.014)

    def test_the_depot_has_no_command_part_and_the_tug_meets_its_port(self):
        b = self.b
        names = [b.akf._value(p[2:], P, "name") for p in self._parts(b.DRIFT_DEPOT, b.DEPOT)]
        self.assertEqual(["batteryBankMini", "dockingPort3"], names)
        self.assertEqual("0,%s,0" % b.Z200_TO_PORT,
                         b.akf._value(self._parts(b.DRIFT_DEPOT, b.DEPOT)[1][2:], P, "position"))
        pos, vel = self._offset(b.DRIFT_DEPOT, b.DEPOT, b.TUG, 50.0)
        meet = b.Z200_TO_PORT + b.akf.PORT_TO_PORT + b.akf.OKTO_TO_PORT
        self.assertLess(pos[2], meet)
        self.assertGreater(pos[2], meet - 0.3)
        self.assertLess(max(abs(pos[0]), abs(pos[1])), 0.01)
        self.assertLess(abs(vel[2]), 0.3)

    def test_the_tug_absorbs_the_dead_depot_of_its_own_rank(self):
        b = self.b
        mass = {v: sum(float(b.akf._value(p[2:], P, "mass")) for p in self._parts(b.TUG_KEEPS, v))
                for v in (b.DEPOT, b.TUG)}
        # Stock compares masses only when they differ by 0.01 t or more.
        self.assertGreater(mass[b.TUG], mass[b.DEPOT] + 0.05)
        self.assertEqual(self._parts(b.DRIFT_DEPOT, b.DEPOT), self._parts(b.TUG_KEEPS, b.DEPOT))
        self.assertEqual(self._offset(b.DRIFT_DEPOT, b.DEPOT, b.TUG, 50.0),
                         self._offset(b.TUG_KEEPS, b.DEPOT, b.TUG, 50.0))

    def test_the_lander_splits_into_a_base_without_command_and_a_probe(self):
        b = self.b
        parts = self._parts(b.DEAD_BASE, b.LANDER)
        value = b.akf._value
        self.assertEqual(["batteryBankMini", "dockingPort3", "dockingPort3", "probeCoreOcto.v2",
                          "batteryBankMini"], [value(p[2:], P, "name") for p in parts])
        self.assertEqual(["0", "0", "1", "2", "3"], [value(p[2:], P, "parent") for p in parts])
        # The one pair is joined as an editor joins it, and its upper port is the child, so
        # the undock leaves the root's two parts the old vessel id.
        for port, other in ((1, 2), (2, 1)):
            self.assertIn(P + "\tstate = PreAttached", parts[port])
            self.assertIn(P + "attN = top, %d" % other, parts[port])
        self.assertIn(P + "srfN = srfAttach, -1", parts[1])
        self.assertEqual(b.UPRIGHT, self._key(b.DEAD_BASE, b.LANDER, "rot"))

    def test_the_descent_crosses_seventy_kilometres_between_the_undock_and_the_exit(self):
        b = self.b
        el = b.read_orbit(self.saves[b.DRIFT_DESCENT][1][b.STATION])

        def altitude(ut):
            return b._norm(b.state_from_elements(el, ut - el["EPH"])[0]) - b.KERBIN_RADIUS

        with open(os.path.join(_HARNESS, "scenarios",
                               "DKN-3-undocked-half-enters-atmosphere.toml"),
                  encoding="utf-8") as fh:
            spec = fh.read()
        waits = [float(u) for u in re.findall(r'cmd = "WarpToUT",\s+args = \{ ut = "(\d+)"',
                                              spec)]
        self.assertEqual(2, len(waits))
        undock, leave = waits
        self.assertGreater(altitude(undock), b.ATMOSPHERE_M + 3000)
        self.assertLess(altitude(leave), b.ATMOSPHERE_M - 1500)
        self.assertGreater(altitude(leave), 60000)
        self.assertGreater(undock, el["EPH"] + 49 + 30)


if __name__ == "__main__":
    unittest.main()
