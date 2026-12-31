"""Drift, shape and pattern gates for `depot-route-two-missions`, the host of lane MINE-21.

`harness/tools/build_depot_route_two_missions.py` derives it from the flown fixture
`depot-route-recorded` by saving its one flight as two missions. What the mod reads off it is held by
the C# suite (`JoinedFlightReplayTests`). The pattern cell runs the lane's new patterns against lines
that suite wrote for this fixture.

Stdlib only; ASCII only; no em dashes.
"""
import importlib.util
import os
import re
import unittest

from _fixture_corpus import load_toml

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILDER = os.path.join(HARNESS_ROOT, "tools", "build_depot_route_two_missions.py")
SAVES = os.path.join(HARNESS_ROOT, "fixtures", "saves")
LANE = os.path.join(HARNESS_ROOT, "scenarios", "MINE-21-route-of-a-flight-saved-as-two-missions.toml")


def _load_builder():
    spec = importlib.util.spec_from_file_location("build_depot_route_two_missions", BUILDER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _trees(name):
    with open(os.path.join(SAVES, name, "persistent.sfs"), encoding="utf-8", newline="") as fh:
        text = fh.read()
    out = {}
    for tree in re.findall(r"\n\t\tRECORDING_TREE\n\t\t\{\n(.*?)\n\t\t\}", text, re.S):
        out[re.search(r"^\t\t\tid = (\S+)", tree, re.M).group(1)] = tree
    return out


def _recordings(tree):
    return {re.search(r"recordingId = (\S+)", r).group(1): r
            for r in re.findall(r"\n\t\t\tRECORDING\n\t\t\t\{\n(.*?)\n\t\t\t\}", tree, re.S)}


class TwoMissionsFixtureTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.b = _load_builder()
        cls.trees = _trees(cls.b.TARGET)
        cls.lane = load_toml(LANE)
        cls.required = cls.lane["expectations"]["logContracts"]["required"]

    def test_the_committed_fixture_is_byte_identical_to_a_fresh_build(self):
        self.assertEqual([], self.b.committed_problems(),
                         "re-run python harness/tools/build_depot_route_two_missions.py")

    def test_the_two_missions_hold_the_recordings_of_the_one(self):
        one = _recordings(_trees(self.b.SOURCE)[self.b.LAUNCH_TREE])
        first, later = (_recordings(self.trees[t]) for t in (self.b.LAUNCH_TREE, self.b.LATER_TREE))
        self.assertEqual(set(one), set(first) | set(later))
        self.assertEqual((7, 6), (len(first), len(later)))
        self.assertIn(self.b.LAUNCH_ID, first)
        self.assertIn(self.b.ROOT_ID, later)
        for tree, recs in ((self.b.LAUNCH_TREE, first), (self.b.LATER_TREE, later)):
            for rec in recs.values():
                self.assertIn("treeId = " + tree, rec)

    def test_nothing_links_the_missions_but_the_launch_id(self):
        self.assertNotIn(self.b.LAUNCH_ID, self.trees[self.b.LATER_TREE])
        self.assertNotIn(self.b.ROOT_ID, self.trees[self.b.LAUNCH_TREE])
        tip = _recordings(self.trees[self.b.LAUNCH_TREE])[self.b.LAUNCH_ID]
        root = _recordings(self.trees[self.b.LATER_TREE])[self.b.ROOT_ID]
        for rec in (tip, root):
            self.assertNotIn("chainId", rec)
        self.assertNotIn("parentBranchPointId", root)
        self.assertNotIn("childBranchPointId", tip)
        # The game has to read the tanks from the stored ship: a cut recording has no end amounts.
        self.assertNotIn("endAmount", tip)
        guid = re.compile(r"recordedVesselGuid = (\S+)")
        self.assertEqual(guid.search(tip).group(1), guid.search(root).group(1))

    def test_no_route_is_stored(self):
        with open(os.path.join(SAVES, self.b.TARGET, "persistent.sfs"), encoding="utf-8") as fh:
            self.assertNotIn("\n\t\tROUTES\n", fh.read())

    def test_the_lane_makes_the_route_from_the_later_mission(self):
        create = next(s for s in self.lane["driver"]["steps"] if s.get("args", {}).get("action") == "create")
        self.assertEqual(self.b.LATER_TREE, create["args"]["tree"])

    def test_the_new_patterns(self):
        both = self.b.LAUNCH_TREE + "+" + self.b.LATER_TREE
        lines = (
            "[JoinedFlight] Whole flight of tree=%s: joined=%s recordings=13" % (self.b.LATER_TREE, both),
            "[Route] Built route id=25968f8e origin=ksc originSurface=1 originLat=0 originLon=0 originAlt=0 "
            "tree=%s spanStartUT=1420.246738452149 undockUT=17594.508634214824 dockUT=17478.248634212287 "
            "span=16058.001895760137 interval=16058.001895760137 cadenceN=1 members=3 excluded=3 stops=1 "
            "stop-resources=2 stop-inventory=0 " % self.b.LATER_TREE,
            "[TestCommands] routecommand complete action=create tree=%s route=25968f8e name='MINE21 Fuel Run' "
            "status=Paused intervalSeconds=16058" % self.b.LATER_TREE,
            "[MissionPeriodicity] MissionLoopUnit: mission='MINE21 Fuel Run' tree=%s turns with Kerbin: every "
            "orbit firstLaunch=37087.66 spacing=16058.00s cadence=16461.88s" % both,
        )
        for line, part in zip(lines, ("Whole flight of", "Built route id", "action=create", "turns with Kerbin")):
            pattern = [p for p in self.required if part in p]
            self.assertEqual(1, len(pattern), part)
            self.assertRegex(line, pattern[0])


if __name__ == "__main__":
    unittest.main()
