"""Drift and shape gates for the `frozen-crew-lko` fixture (FRZ-1's host), derived from
`eva2-lko-crewed` by `harness/tools/build_frozen_crew_lko.py`."""
import os
import sys
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOOLS = os.path.join(HARNESS_ROOT, "tools")
if TOOLS not in sys.path:
    sys.path.insert(0, TOOLS)

import build_frozen_crew_lko as b  # noqa: E402
from _fixture_corpus import load_toml  # noqa: E402

akf = b.akf
SPEC = os.path.join(HARNESS_ROOT, "scenarios", "FRZ-1-frozen-crew-across-rewind.toml")


class FrozenCrewLkoTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.lines = akf._read(os.path.join(akf.SAVES, b.LEAF, "persistent.sfs")).split(akf.LF)
        (start, end, cls.name), = akf.vessel_blocks(cls.lines)
        cls.ship = cls.lines[start:end]
        cls.parts = [cls.ship[s:e] for s, e in akf.part_ranges(cls.ship)]
        cls.steps = load_toml(SPEC)["driver"]["steps"]

    def test_the_committed_fixture_is_a_fresh_derivation(self):
        self.assertEqual([], b.check())

    def test_one_ship_of_pod_freezer_and_cryo_tank_joined_node_to_node(self):
        self.assertEqual(b.SHIP, self.name)
        self.assertIn("\t\tactiveVessel = 0", self.lines)
        self.assertEqual([b.POD, b.FREEZER, b.TANK],
                         [akf._value(p, akf._P, "name") for p in self.parts])
        self.assertEqual(["0", "0", "1"], [akf._value(p, akf._P, "parent") for p in self.parts])
        nodes = [[l.strip() for l in p if l.startswith(akf._P + "attN = ")] for p in self.parts]
        self.assertEqual([["attN = bottom, 1", "attN = top, -1"], ["attN = top, 0", "attN = bottom, 2"],
                          ["attN = top, 1", "attN = bottom, -1"]], nodes)
        # Each part's top node stands on the bottom node of the one above it.
        self.assertAlmostEqual(b.POD_BOTTOM, b.FREEZER_Y + b.FREEZER_HALF)
        self.assertAlmostEqual(b.FREEZER_Y - b.FREEZER_HALF, b.TANK_Y + b.TANK_HALF)

    def test_the_crew_sit_where_the_lane_freezes_them(self):
        for part, name in zip(self.parts, (b.POD, b.FREEZER, b.TANK)):
            crew = tuple(l.split(" = ")[1] for l in part if l.startswith(akf._P + "crew = "))
            self.assertEqual(b.SEATS[name], crew)
            for seat, kerbal in enumerate(crew):
                at = self.lines.index(b._K + "name = " + kerbal)
                block = self.lines[at - 2:akf._block_end(self.lines, at - 2)]
                self.assertEqual(("Assigned", str(seat), "Crew"),
                                 tuple(akf._value(block, b._K, k) for k in ("state", "idx", "type")))
        # The scientist who works the cryo tank must stay awake outside it.
        at = self.lines.index(b._K + "name = Bob Kerman")
        self.assertEqual("Scientist", akf._value(
            self.lines[at - 2:akf._block_end(self.lines, at - 2)], b._K, "trait"))

    def test_the_lane_freezes_and_thaws_exactly_the_kerbals_in_the_freezers(self):
        presses = [(s["args"]["part"], s["args"]["event"]) for s in self.steps
                   if s["cmd"] == "PartAction"]
        freezer = [event for part, event in presses if part == b.FREEZER]
        self.assertEqual(["Freeze " + k for k in b.SEATS[b.FREEZER]]
                         + ["Thaw " + k for k in b.SEATS[b.FREEZER]], freezer)
        self.assertEqual(["CryoFreeze", "CryoFreeze"],
                         [event for part, event in presses if part == b.TANK])

    def test_the_battery_and_the_glykerol_last(self):
        self.assertGreater(b.CHARGE, 4 * 3000)
        self.assertIn("\t\t\t\t\tamount = %d" % b.CHARGE, self.parts[0])
        self.assertIn("\t\t\t\t\tamount = 15", self.parts[1])
        self.assertIn("\t\t\t\t\tamount = 500", self.parts[2])

    def test_deepfreeze_cannot_drain_the_cryotank(self):
        # ModuleCryoFreezer needs its full 500 units; DeepFreeze draws ship-wide.
        def glykerol(part):
            at = part.index("\t\t\t\t\tname = Glykerol")
            return part[at:at + 4]
        self.assertIn("\t\t\t\t\tflowState = True", glykerol(self.parts[1]))
        self.assertIn("\t\t\t\t\tflowState = False", glykerol(self.parts[2]))


if __name__ == "__main__":
    unittest.main()
