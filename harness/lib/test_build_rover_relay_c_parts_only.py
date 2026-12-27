"""Drift and shape gates for `rover-relay-c-parts-only`, the host of lane RVR-33.

`harness/tools/build_rover_relay_c_parts_only.py` derives it from the flown fixture
`rover-relay-c-recorded` by editing the two fuel transfers out of the recorded amounts. A hand
edit to the fixture, a change to the source save or to the builder reds here instead of in a
flight. What the edit does to the route is held by the C# suite
(`RoverRelayCPartsOnlyFixtureTests`).

Stdlib only; ASCII only; no em dashes.
"""
import importlib.util
import os
import re
import unittest

from _fixture_corpus import load_toml

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILDER = os.path.join(HARNESS_ROOT, "tools", "build_rover_relay_c_parts_only.py")
SAVES = os.path.join(HARNESS_ROOT, "fixtures", "saves")
LANE = os.path.join(HARNESS_ROOT, "scenarios", "RVR-33-parts-only-route.toml")


def _load_builder():
    spec = importlib.util.spec_from_file_location("build_rover_relay_c_parts_only", BUILDER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _sfs(name):
    with open(os.path.join(SAVES, name, "persistent.sfs"), encoding="utf-8", newline="") as fh:
        return fh.read()


class PartsOnlyFixtureTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.b = _load_builder()

    def test_the_committed_fixture_is_byte_identical_to_a_fresh_build(self):
        self.assertEqual([], self.b.committed_problems(),
                         "re-run python harness/tools/build_rover_relay_c_parts_only.py")

    def test_only_liquid_fuel_amounts_differ(self):
        # Independent of the builder: line by line against the source save.
        text, source = _sfs(self.b.TARGET).split("\n"), _sfs(self.b.SOURCE).split("\n")
        self.assertEqual(len(source), len(text))
        moved = [i for i in range(len(text)) if text[i] != source[i]]
        self.assertEqual([3, 4], moved[:2])
        for i in moved[2:]:
            self.assertRegex(text[i], r"^\t+(amount|startAmount|endAmount) = (200|400)$")
            above = [t.strip() for t in text[i - 3:i]]
            self.assertIn("name = LiquidFuel", above)

    def test_no_recorded_fuel_change_is_left_in_the_tree(self):
        # Every LiquidFuel amount of a recorded dock or run is 200 a ship, 400 for two.
        text = _sfs(self.b.TARGET)
        tree = text[text.index("id = " + self.b.TREE_ID):text.index("\n\tFLIGHTSTATE")
                    if "\n\tFLIGHTSTATE" in text else None]
        for value, most in re.findall(
                r"name = LiquidFuel\n\t+amount = (\S+)\n\t+maxAmount = (\S+)", tree):
            if most in ("400", "800"):
                self.assertEqual(int(most) // 2, float(value))

    def test_the_lane_flies_it_and_says_the_fuel_is_edited_out(self):
        self.assertEqual("fixtures/saves/" + self.b.TARGET, load_toml(LANE)["fixture"]["saveTemplate"])
        with open(LANE, encoding="utf-8") as fh:
            self.assertIn("PARTLY EDITED, NOT FLOWN", fh.read())


if __name__ == "__main__":
    unittest.main()
