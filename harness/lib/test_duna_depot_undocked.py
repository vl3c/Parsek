"""Drift gate for `duna-depot-undocked` (the host of DSL-1 and DSI-1).

DERIVED from `interbody-route-recorded` by `harness/tools/build_duna_depot_undocked.py`
(read its docstring for why and for what changes). These cells keep the derivation
mechanical and check, from the committed bytes, the facts the lanes rest on.

Stdlib only; ASCII only; no em dashes.
"""
import importlib.util
import math
import os
import re
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def _load_builder():
    path = os.path.join(HARNESS_ROOT, "tools", "build_duna_depot_undocked.py")
    spec = importlib.util.spec_from_file_location("build_duna_depot_undocked", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _position(orbit, mu):
    """Body-centred position (m) of an ORBIT dict at its own epoch."""
    e, mna = orbit["ECC"], orbit["MNA"]
    big = mna
    for _ in range(50):
        big -= (big - e * math.sin(big) - mna) / (1.0 - e * math.cos(big))
    r = orbit["SMA"] * (1.0 - e * math.cos(big))
    u = (2.0 * math.atan2(math.sqrt(1 + e) * math.sin(big / 2),
                          math.sqrt(1 - e) * math.cos(big / 2)) + math.radians(orbit["LPE"]))
    inc, lan = math.radians(orbit["INC"]), math.radians(orbit["LAN"])
    return (r * (math.cos(lan) * math.cos(u) - math.sin(lan) * math.sin(u) * math.cos(inc)),
            r * (math.sin(lan) * math.cos(u) + math.cos(lan) * math.sin(u) * math.cos(inc)),
            r * math.sin(u) * math.sin(inc))


class DunaDepotUndockedFixtureTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.builder = _load_builder()
        with open(os.path.join(cls.builder.TARGET_DIR, "persistent.sfs"),
                  encoding="utf-8") as fh:
            cls.text = fh.read()
        flight = cls.text[cls.text.index("\n\tFLIGHTSTATE\n"):cls.text.index("\n\tROSTER\n")]
        cls.vessels = {}
        for block in flight.split("\n\t\tVESSEL\n")[1:]:
            pid = re.search(r"\n\t\t\tpersistentId = (\d+)", block).group(1)
            orbit = {k: float(v) for k, v in re.findall(
                r"\n\t\t\t\t([A-Z]+) = ([-\d.E+]+)(?=\n)",
                block[block.index("\n\t\t\tORBIT\n"):block.index("\n\t\t\tPART\n")])}
            cls.vessels[pid] = (block, orbit)

    def test_the_committed_fixture_matches_a_fresh_derivation(self):
        self.assertEqual([], self.builder.check())

    def test_the_ship_is_active_and_the_station_is_beside_it(self):
        b = self.builder
        self.assertEqual(sorted(b.KEPT_PIDS), sorted(self.vessels))
        active = int(re.search(r"\n\t\tactiveVessel = (\d+)", self.text).group(1))
        self.assertEqual(b.SHIP_PID, list(self.vessels)[active])
        ship, station = (self.vessels[p][1] for p in (b.SHIP_PID, b.STATION_PID))
        self.assertEqual(b.HOST_UT, ship["EPH"])
        self.assertEqual(b.HOST_UT, station["EPH"])
        apart = math.dist(_position(ship, b.MU["6"]), _position(station, b.MU["6"]))
        self.assertAlmostEqual(116.6, apart, delta=3.0)

    def test_every_recording_ended_before_the_host_ut(self):
        ends = [float(x) for x in re.findall(r"\n\t+explicitEndUT = (\S+)", self.text)]
        self.assertEqual(13, len(ends))
        self.assertLess(max(ends), self.builder.HOST_UT)

    def test_the_last_recording_is_the_live_ship(self):
        """The committed-spawned restore matches the vessel by these two values."""
        b = self.builder
        tree = self.text[self.text.index("\tactiveRecordingId = "):]
        leaf = re.match(r"\tactiveRecordingId = (\S+)", tree).group(1)
        row = self.text[self.text.index("\trecordingId = %s\n" % leaf):]
        row = row[:row.index("\n\t\t\tRECORDING\n")]
        self.assertIn("\tspawnedPid = %s\n" % b.SHIP_PID, row)
        guid = re.search(r"\n\t+recordedVesselGuid = (\S+)", row).group(1)
        self.assertIn("\t\t\tpid = %s\n" % guid, "\n" + self.vessels[b.SHIP_PID][0])

    def test_no_action_group_is_locked_past_the_host_ut(self):
        """Stock refuses to switch a group before the UT behind its state; SAS stuck on holds a burn off."""
        until = [float(x) for x in re.findall(r"\n\t+\w+ = (?:True|False), (\S+)", self.text)]
        self.assertGreater(len(until), 0)
        self.assertLessEqual(max(until), self.builder.HOST_UT)

    def test_nobody_is_aboard_a_ship_that_is_not_there(self):
        roster = self.text[self.text.index("\n\tROSTER\n"):]
        assigned = [re.search(r"\n\t\t\tname = (.*)", k).group(1)
                    for k in roster.split("\n\t\tKERBAL\n")[1:]
                    if "\n\t\t\tstate = Assigned\n" in k]
        self.assertEqual(sorted(self.builder.KEPT_CREW), sorted(assigned))


if __name__ == "__main__":
    unittest.main()
