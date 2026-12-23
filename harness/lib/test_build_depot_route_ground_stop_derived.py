"""Drift and shape gates for `depot-route-ground-stop-derived`, the host of lane LSD-15.

`harness/tools/build_depot_route_ground_stop_derived.py` derives it from the flown fixture
`depot-route-recorded` by putting a stop at a depot beside the pad before the recorded liftoff. A
hand edit to the fixture, a change to a source save or to the builder reds here instead of in a
flight. What the mod reads off it is held by the C# suite (`RouteGroundStopFixtureTests`).

Stdlib only; ASCII only; no em dashes.
"""
import importlib.util
import math
import os
import re
import unittest

from _fixture_corpus import load_toml

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILDER = os.path.join(HARNESS_ROOT, "tools", "build_depot_route_ground_stop_derived.py")
SAVES = os.path.join(HARNESS_ROOT, "fixtures", "saves")
LANE = os.path.join(HARNESS_ROOT, "scenarios", "LSD-15-route-ground-stop-then-station.toml")


def _load_builder():
    spec = importlib.util.spec_from_file_location("build_depot_route_ground_stop_derived", BUILDER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _text(name, *rel):
    with open(os.path.join(SAVES, name, *rel), encoding="utf-8", newline="") as fh:
        return fh.read().replace("\r\n", "\n")


class GroundStopFixtureTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.b = _load_builder()

    def test_the_committed_fixture_is_byte_identical_to_a_fresh_build(self):
        self.assertEqual([], self.b.committed_problems(),
                         "re-run python harness/tools/build_depot_route_ground_stop_derived.py")

    def test_the_mirror_is_the_source_from_the_liftoff_on(self):
        # Independent of the builder: from the source's first frame the two mirrors are the same
        # text, and before it the edited one holds only copies of that frame.
        rel = ("Parsek", "Recordings", self.b.LAUNCH_ID + ".prec.txt")
        new, old = _text(self.b.TARGET, *rel), _text(self.b.SOURCE, *rel)
        liftoff = "\t\tut = %r\n" % self.b.LIFTOFF_UT
        self.assertEqual(old[old.index(liftoff):], new[new.index(liftoff):])
        section = new[new.index("TRACK_SECTION\n"):new.index(liftoff)]
        uts = [float(v) for v in re.findall(r"\t\tut = (\S+)", section)]
        self.assertEqual(30, len(uts))
        self.assertEqual(sorted(uts), uts)
        self.assertAlmostEqual(self.b.LIFTOFF_UT - 300.0, uts[0], 6)
        first = old[old.index(liftoff) + len(liftoff):]
        body = first[:first.index("\t}\n")]
        self.assertEqual(30, section.count(body))

    def test_the_engines_do_not_start_and_the_clamps_hold_until_the_liftoff(self):
        text = _text(self.b.TARGET, "Parsek", "Recordings", self.b.LAUNCH_ID + ".prec.txt")
        early = [int(kind) for ut, kind in
                 re.findall(r"PART_EVENT\n\{\n\tut = (\S+)\n\tpid = \d+\n\ttype = (\d+)", text)
                 if float(ut) < self.b.LIFTOFF_UT]
        self.assertTrue(early)
        self.assertLessEqual(set(early), {4, 6, 9})   # shroud gone, engine off, panel out

    def test_the_added_vessel_is_landed_beside_the_pad_with_ids_of_its_own(self):
        text = _text(self.b.TARGET, "persistent.sfs")
        lines = text.split("\n")
        rover = self.b._vessel(lines, self.b.ROVER_PID)
        value = {l.split(" = ")[0].strip(): l.split(" = ")[1] for l in rover[2:40] if " = " in l}
        self.assertEqual(("Ground Depot", "LANDED"), (value["name"], value["sit"]))
        north = math.radians(float(value["lat"]) - self.b.PAD_LAT) * 600000.0
        east = math.radians(float(value["lon"]) - self.b.PAD_LON) * 600000.0
        self.assertAlmostEqual(100.0, math.hypot(north, east), 3)
        self.assertEqual(1, lines.count("\t\t\tpid = " + value["pid"]))
        part_ids = re.findall(r"(?m)^\t{4}persistentId = (\d+)$", text)
        self.assertEqual(len(part_ids), len(set(part_ids)))

    def test_the_lane_flies_it_and_says_the_stop_is_edited_in(self):
        self.assertEqual("fixtures/saves/" + self.b.TARGET, load_toml(LANE)["fixture"]["saveTemplate"])
        with open(LANE, encoding="utf-8") as fh:
            self.assertIn("PARTLY EDITED, NOT FLOWN", fh.read())


if __name__ == "__main__":
    unittest.main()
