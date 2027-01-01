"""Fixture and pattern gates for `miner-rover-mining-extension` and its lane MINE-24.

DERIVED by `harness/tools/build_miner_rover_mining_extension.py` from the committed
`miner-rover-depot`, so a change to that save must re-run the builder. The lane is MINE-5b's flight
with the mod's drill: a cell holds the two step lists together.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import importlib.util
import json
import os
import sys
import tomllib
import unittest

_HARNESS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DRILL = "SMX.0mStackDrill"


def _builder():
    path = os.path.join(_HARNESS, "tools", "build_miner_rover_mining_extension.py")
    sys.path.insert(0, os.path.dirname(path))
    spec = importlib.util.spec_from_file_location("build_miner_rover_mining_extension", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _lane(name):
    with open(os.path.join(_HARNESS, "scenarios", name), "rb") as fh:
        return tomllib.load(fh)


class MinerRoverMiningExtensionTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.builder = _builder()
        cls.spec = _lane("MINE-24-mining-extension-drills-route.toml")
        cls.required = cls.spec["expectations"]["logContracts"]["required"]

    def test_committed_fixture_is_the_builder_output(self):
        self.assertEqual([], self.builder.committed_problems())

    def test_the_miner_hangs_four_mod_drills_by_their_top_node(self):
        lines = self.builder.build_sfs().split("\n")
        start, end, _ = self.builder.landed.vessel_blocks(lines)[0]
        miner = lines[start:end]
        drills = [i for i, l in enumerate(miner) if l == "\t\t\t\tname = " + DRILL]
        self.assertEqual(4, len(drills))
        for i in drills:
            part = miner[i:self.builder._closing(miner, i, "\t\t\t")]
            parent = next(l for l in part if l.startswith("\t\t\t\tparent = ")).split(" = ")[1]
            self.assertIn("\t\t\t\tattN = top, " + parent, part)
            self.assertIn("\t\t\t\tattm = 0", part)
            self.assertIn("\t\t\t\tsrfN = , -1", part)
            modules = [l.split(" = ")[1] for l in part if l.startswith("\t\t\t\t\tname = Module")]
            self.assertEqual(["ModuleOverheatDisplay", "ModuleResourceHarvester", "ModuleAsteroidDrill",
                              "ModuleCometDrill", "ModuleAnimationGroup", "ModuleCoreHeat"], modules)
        self.assertNotIn("MiniDrill", "\n".join(lines))

    def test_the_lane_is_mine_5b_with_the_mod_drill(self):
        base = json.dumps(_lane("MINE-5b-rover-dock-depot-harvest-route.toml")["driver"]["steps"])
        want = base.replace("MiniDrill", DRILL).replace("mine5b", "mine24").replace("MINE5b", "MINE24")
        self.assertEqual(json.loads(want), self.spec["driver"]["steps"])
        self.assertEqual("fixtures/saves/miner-rover-mining-extension", self.spec["fixture"]["saveTemplate"])
        self.assertEqual("modded-wheels", self.spec["instanceProfile"])

    def test_the_press_patterns_want_four_mod_drills(self):
        # TestCommandPartAction.cs, the "partaction applied" line.
        for button, more in (("deploy", "module=ModuleAnimationGroup"),
                             ("startconverter", "converter='Surface Harvester'")):
            line = ("partaction applied button=%s pid=110406740 part='%%s' partId=1 %s count=%%d"
                    % (button, more))
            hits = [p for p in self.required if "button=%s " % button in p]
            self.assertEqual(1, len(hits), button)
            self.assertRegex(line % (DRILL, 4), hits[0])
            self.assertNotRegex(line % (DRILL, 3), hits[0])
            self.assertNotRegex(line % ("MiniDrill", 4), hits[0])


if __name__ == "__main__":
    unittest.main()
