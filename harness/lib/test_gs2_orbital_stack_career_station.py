"""Drift and shape gates for the `gs2-orbital-stack-career-station` fixture (CT-6's host).

The fixture is DERIVED from `gs2-orbital-stack` by
`harness/tools/build_gs2_orbital_stack_career_station.py`: the career conversion of
`build_route_career` plus one Offered stock `StationContract` naming the orbiting ship. A hand
edit, or a change to either derivation, reds here instead of in a flight whose contract names a
ship that is not there.

Stdlib only; ASCII only; no em dashes.
"""
import importlib.util
import os
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILDER = os.path.join(HARNESS_ROOT, "tools", "build_gs2_orbital_stack_career_station.py")
FIXTURE = os.path.join(HARNESS_ROOT, "fixtures", "saves", "gs2-orbital-stack-career-station", "persistent.sfs")
SPEC = os.path.join(HARNESS_ROOT, "scenarios", "CT-6-station-contract-follows-ship-after-rewind.toml")


def _load_builder():
    spec = importlib.util.spec_from_file_location("build_gs2_orbital_stack_career_station", BUILDER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _read(path):
    with open(path, encoding="utf-8", newline="") as fh:
        return fh.read()


class Gs2OrbitalStackCareerStationTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.b = _load_builder()
        cls.sfs = _read(FIXTURE)

    def _problems(self, text):
        return self.b.verify(text.split("\n"))

    def test_the_committed_fixture_is_byte_identical_to_a_fresh_derivation(self):
        self.assertEqual([], self.b.check(),
                         "re-run python harness/tools/build_gs2_orbital_stack_career_station.py")

    def test_the_built_save_verifies(self):
        self.assertEqual([], self._problems(self.sfs))

    def test_verify_catches_a_contract_that_names_another_ship(self):
        guid, _ = self.b.ship_ids(self.sfs.split("\n"))
        broken = self.sfs.replace("targetVesselID = " + guid, "targetVesselID = " + "0" * 32)
        self.assertNotEqual(self.sfs, broken)
        self.assertIn("the contract does not name the ship's guid", self._problems(broken))

    def test_verify_catches_a_lost_part_id(self):
        _, parts = self.b.ship_ids(self.sfs.split("\n"))
        broken = self.sfs.replace("partIDs = " + parts[-1] + "|", "partIDs = ")
        self.assertNotEqual(self.sfs, broken)
        self.assertIn("the contract does not name the ship's parts", self._problems(broken))

    def test_the_lane_names_the_fixture_the_contract_and_the_ship(self):
        spec = _read(SPEC)
        guid, parts = self.b.ship_ids(self.sfs.split("\n"))
        self.assertIn('saveTemplate       = "fixtures/saves/%s"' % self.b.TARGET, spec)
        for text in (self.b.CONTRACT_GUID, "from=%s parts=%d " % (guid, len(parts)),
                     "guid=%s reason=" % guid):
            self.assertIn(text, spec)


if __name__ == "__main__":
    unittest.main()
