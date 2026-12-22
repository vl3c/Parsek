"""Drift and shape gates for `rover-relay-c-trimmed-only`, the host of lane RVR-26.

`harness/tools/build_rover_relay_c_trimmed_only.py` derives it from the flown fixture
`rover-relay-c-recorded` by writing one dock with no recorded undock into the launch
recording. A hand edit to the fixture, a change to the source save or to the builder reds
here instead of in a flight. What the edit does to the route analysis is held by the C# suite
(`RoverRelayCTrimmedOnlyFixtureTests`).

Stdlib only; ASCII only; no em dashes.
"""
import importlib.util
import os
import re
import unittest

from _fixture_corpus import load_toml

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILDER = os.path.join(HARNESS_ROOT, "tools", "build_rover_relay_c_trimmed_only.py")
SAVES = os.path.join(HARNESS_ROOT, "fixtures", "saves")
LANE = os.path.join(HARNESS_ROOT, "scenarios", "RVR-26-rover-relay-c-trimmed-only.toml")


def _load_builder():
    spec = importlib.util.spec_from_file_location("build_rover_relay_c_trimmed_only", BUILDER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _sfs(name):
    with open(os.path.join(SAVES, name, "persistent.sfs"), encoding="utf-8", newline="") as fh:
        return fh.read()


class TrimmedOnlyFixtureTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.b = _load_builder()

    def test_the_committed_fixture_is_byte_identical_to_a_fresh_build(self):
        self.assertEqual([], self.b.committed_problems(),
                         "re-run python harness/tools/build_rover_relay_c_trimmed_only.py")

    def test_one_dock_with_no_undock_is_the_only_save_difference(self):
        # Independent of the builder: take the added window and the two header lines out
        # again and the source save must come back.
        text, source = _sfs(self.b.TARGET), _sfs(self.b.SOURCE)
        window = re.search(r"\t{4}ROUTE_CONNECTION_WINDOWS\n\t{4}\{\n\t{5}WINDOW\n\t{5}\{\n"
                           r"((?:\t{6}[^\n]*\n)+)\t{5}\}\n\t{4}\}\n", text)
        self.assertIsNotNone(window)
        keys = [line.split(" = ")[0].strip() for line in window.group(1).splitlines()]
        self.assertIn("dockUT", keys)
        self.assertNotIn("undockUT", keys)
        stripped = text[:window.start()] + text[window.end():]
        head = 5   # the GAME header lines, Title and Description last
        self.assertEqual(source.split("\n")[head:], stripped.split("\n")[head:])

    def test_the_dock_lies_on_the_drive_to_the_first_rover(self):
        text = _sfs(self.b.TARGET)
        rec = text[text.index("recordingId = " + self.b.LAUNCH_RECORDING_ID):]
        start = float(re.search(r"explicitStartUT = (\S+)", rec).group(1))
        end = float(re.search(r"explicitEndUT = (\S+)", rec).group(1))
        self.assertLess(start, self.b.OPEN_DOCK_UT)
        self.assertLess(self.b.OPEN_DOCK_UT, end)
        self.assertEqual(1, text.count("= %d\n" % self.b.OPEN_DOCK_PID))

    def test_the_lane_flies_it_and_says_the_dock_is_edited_in(self):
        self.assertEqual("fixtures/saves/" + self.b.TARGET, load_toml(LANE)["fixture"]["saveTemplate"])
        with open(LANE, encoding="utf-8") as fh:
            self.assertIn("PARTLY EDITED, NOT FLOWN", fh.read())


if __name__ == "__main__":
    unittest.main()
