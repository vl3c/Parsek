"""Drift, shape and pattern gates for `miner-launch-lost-record`, the host of lane MINE-23.

`harness/tools/build_miner_launch_lost_record.py` derives it from the flown fixture
`miner-launch-recorded` by taking out its mining record. What the mod reads off it is held by the C#
suite (`LostMiningFixtureTests`). The pattern cell runs the lane's route patterns against lines that
suite wrote for this fixture.

Stdlib only; ASCII only; no em dashes.
"""
import importlib.util
import os
import re
import unittest

from _fixture_corpus import load_toml

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILDER = os.path.join(HARNESS_ROOT, "tools", "build_miner_launch_lost_record.py")
LANE = os.path.join(HARNESS_ROOT, "scenarios", "MINE-23-mining-site-start-of-a-lost-mining-record.toml")

TREE = "e7f855565a644118b4ba71f36f23bf99"
LINES = [
    "[Parsek][VERBOSE][Route] RouteAnalysis mining record lost, rebuilt from the flight: tree=" + TREE
    + " rec=30f79907f66749e48e5c3d50505996bf window=rebuilt-30f79907f66749e48e5c3d50505996bf-60"
      " startUT=60.040000000004341 endUT=1799.9161644744902 body=Kerbin made=[Ore:3.0637618627476968]",
    "[Parsek][INFO][Route] Trim offer: tree=e7f85556 default=UntrackedCargoGain offered=[start=Harvest]"
    " tried=1 builds=1 ms=96.2",
    "[Parsek][INFO][Route] Trim sections: tree=e7f85556 mining row startUT=60.040000000004341"
    " departureUT=1799.9161644744902 body=Kerbin cutRow=0 kind=LaunchLeg",
    "[Parsek][INFO][Route] CreatePausedFromCandidate trimmed tree=e7f85556 start=Harvest"
    " requestedInterval=1759.1761644744684s builderInterval=1759.1761644744684s",
    "[Parsek][INFO][Route] Built route id=8437dc40 origin=harvest originSurface=1"
    " originLat=0.029616050555459877 originLon=-74.724750614757824 originAlt=65.7302732928656 tree=" + TREE
    + " spanStartUT=60.040000000004341 undockUT=1840.1161644744536 dockUT=1819.2161644744726"
      " span=1759.1761644744684 interval=1759.1761644744684 cadenceN=1 members=2 excluded=3 stops=1"
      " stop-resources=1 stop-inventory=0 stop-pickup=0 stop-inventory-pickup=0 mode=SANDBOX",
]


class LostMiningRecordFixtureTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        spec = importlib.util.spec_from_file_location("build_miner_launch_lost_record", BUILDER)
        cls.b = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(cls.b)
        cls.lane = load_toml(LANE)
        cls.required = cls.lane["expectations"]["logContracts"]["required"]

    def test_the_committed_fixture_is_byte_identical_to_a_fresh_build(self):
        self.assertEqual([], self.b.committed_problems(),
                         "re-run python harness/tools/build_miner_launch_lost_record.py")

    def test_only_the_mining_record_is_gone(self):
        root = os.path.join(self.b.base._SAVES, self.b.SOURCE)
        source = self.b.base._read(root, self.b.base.SFS).decode("utf-8")
        built = self.b.build_all()[self.b.base.SFS].decode("utf-8")
        self.assertIn("ROUTE_HARVEST_WINDOWS", source)
        self.assertNotIn("ROUTE_HARVEST_WINDOWS", built)
        self.assertEqual(source.count("{") - built.count("{"), source.count("}") - built.count("}"))

        def body(text):
            return "\n".join(line for line in text.split("\n")
                             if not line.startswith(("\tTitle = ", "\tDescription = ")))
        node = re.search(r"\n\t{4}ROUTE_HARVEST_WINDOWS\n\t{4}\{\n.*?\n\t{4}\}", source, re.S).group(0)
        self.assertEqual(body(source.replace(node, "")), body(built))

    def test_the_route_patterns_match_the_lines_the_game_code_writes(self):
        for line in LINES:
            self.assertEqual(1, len([p for p in self.required if re.search(p, line)]), line)

    def test_the_lane_loads_this_fixture(self):
        self.assertEqual("fixtures/saves/" + self.b.TARGET, self.lane["fixture"]["saveTemplate"])


if __name__ == "__main__":
    unittest.main()
