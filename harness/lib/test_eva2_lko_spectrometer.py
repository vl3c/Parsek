"""Drift and shape gates for the `eva2-lko-spectrometer` fixture (PP-108's host), derived from
`eva2-lko-crewed` by `harness/tools/build_eva2_lko_spectrometer.py`."""
import os
import sys
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TOOLS = os.path.join(HARNESS_ROOT, "tools")
if TOOLS not in sys.path:
    sys.path.insert(0, TOOLS)

import build_eva2_lko_spectrometer as b  # noqa: E402
from _fixture_corpus import load_toml  # noqa: E402

akf = b.akf
SPEC = os.path.join(HARNESS_ROOT, "scenarios", "PP-108-lab-lights-visit-discarded.toml")


class Eva2LkoSpectrometerTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.lines = akf._read(os.path.join(akf.SAVES, b.LEAF, "persistent.sfs")).split(akf.LF)
        (s, e), = [(s, e) for s, e, n in akf.vessel_blocks(cls.lines) if n == b.PROBE]
        cls.probe = cls.lines[s:e]
        cls.parts = [cls.probe[a:z] for a, z in akf.part_ranges(cls.probe)]

    def test_the_committed_fixture_is_a_fresh_derivation(self):
        self.assertEqual([], b.check())

    def test_the_save_holds_no_recording(self):
        self.assertNotIn("RECORDING_TREE", "\n".join(self.lines))

    def test_the_spectrometer_is_the_last_part_on_the_free_node(self):
        self.assertEqual(b.PROBE_PARTS + 1, len(self.parts))
        part = self.parts[-1]
        self.assertEqual(b.SPECTRO, akf._value(part, akf._P, "name"))
        self.assertEqual("0", akf._value(part, akf._P, "parent"))
        self.assertIn(akf._P + "attN = top, %d" % b.PROBE_PARTS, self.parts[0])
        self.assertIn(akf._P + "attN = %s, 0" % b.SPECTRO_NODE_DOWN, part)

    def test_its_lights_are_saved_while_they_come_on(self):
        part = self.parts[-1]
        self.assertEqual(1, part.count(akf._P + "MODULE"))
        for line in ("name = ModuleAnimateGeneric", "aniState = MOVING", "animSwitch = False",
                     "animTime = 0", "animSpeed = 0.1"):
            self.assertIn(akf._P + "\t" + line, part)

    def test_the_visit_outlasts_both_switches(self):
        steps = load_toml(SPEC)["driver"]["steps"]
        (wait,) = [float(s["args"]["ut"]) for s in steps if s["cmd"] == "WarpToUT"]
        ut0 = float(akf._value(self.lines, "\t\t", "UT"))
        # On after LIGHTS_ON_S, found by the mod within 2 s, off after the clip's length. The
        # rest is for the Tracking Station and the flight load before the ship exists.
        self.assertGreaterEqual(wait - ut0, b.LIGHTS_ON_S + 2.0 + b.CLIP_LENGTH_S + 15.0)


if __name__ == "__main__":
    unittest.main()
