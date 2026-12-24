"""Drift and shape gates for the `satellite-carrier-lko` fixture (SAT-1's host), derived
from `gs2-orbital-stack` by `harness/tools/build_satellite_carrier_lko.py` (read its
docstring for why)."""
import importlib.util
import os
import re
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILDER = os.path.join(HARNESS_ROOT, "tools", "build_satellite_carrier_lko.py")


def _load_builder():
    spec = importlib.util.spec_from_file_location("build_satellite_carrier_lko", BUILDER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class SatelliteCarrierTests(unittest.TestCase):

    def setUp(self):
        self.b = _load_builder()
        text = self.b._text(self.b.LEAF)
        start, end = self.b.vessel_span(text, self.b.VESSEL_NAME)
        self.text, self.vessel = text, text[start:end]
        self.parts = self.b.parts_of(self.vessel)

    def test_the_committed_fixture_is_byte_identical_to_a_fresh_derivation(self):
        self.assertEqual([], self.b.check())

    def test_one_stage_press_fires_the_four_decouplers_and_nothing_else(self):
        self.assertIn("\n\t\t\tstg = 4\n", self.vessel)
        fired = [self.b.field(p, "name") for p in self.parts
                 if self.b.field(p, "istg") == "3" and self.b.field(p, "sqor") != "-1"]
        self.assertEqual(["radialDecoupler1-2"] * 4, fired)

    def test_each_satellite_is_a_core_on_an_empty_tank_on_its_own_decoupler(self):
        base = len(self.parts) - 12
        for k in range(4):
            dec, tank, core = self.parts[base + 3 * k:base + 3 * k + 3]
            self.assertEqual("15", self.b.field(dec, "parent"))
            self.assertEqual("srfAttach, 15", self.b.field(dec, "srfN"))
            self.assertEqual(str(base + 3 * k), self.b.field(tank, "parent"))
            self.assertEqual(str(base + 3 * k + 1), self.b.field(core, "parent"))
            self.assertIn("name = ModuleCommand", core)
            self.assertEqual({"0"}, set(re.findall(r"\n\t{5}amount = ([^\n]*)", tank)))

    def test_every_part_and_vessel_id_is_unique(self):
        for key in ("uid", "persistentId", "cid"):
            ids = re.findall(r"\n\t\t\t\t" + key + r" = ([^\n]*)", self.text)
            self.assertEqual(len(ids), len(set(ids)), key)

    def test_the_half_turn_satellite_repeats_kerbal_x_own_opposite_booster(self):
        # The donor save's second booster of the pair (parts 25 / 26) sits at the half
        # turn, so the derived pose has a KSP-written answer to compare with.
        donor = self.b._text(self.b.DONOR_PAD[0])
        s, e = self.b.vessel_span(donor, self.b.DONOR_PAD[1])
        parts = self.b.parts_of(donor[s:e])
        ref = self.b._vec(self.b.field(parts[16], "position"))
        base = len(self.parts) - 12
        centre = self.b._vec(self.b.field(self.parts[15], "position"))
        for theirs, ours in ((parts[25], self.parts[base + 6]), (parts[26], self.parts[base + 7])):
            want = self.b._sub(self.b._vec(self.b.field(theirs, "position")), ref)
            got = self.b._sub(self.b._vec(self.b.field(ours, "position")), centre)
            for a, b in zip(want, got):
                self.assertAlmostEqual(a, b, delta=1e-3)
            qa = self.b._vec(self.b.field(theirs, "rotation"))
            qb = self.b._vec(self.b.field(ours, "rotation"))
            self.assertAlmostEqual(1.0, abs(sum(x * y for x, y in zip(qa, qb))), places=4)


if __name__ == "__main__":
    unittest.main()
