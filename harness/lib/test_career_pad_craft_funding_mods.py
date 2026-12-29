"""Drift and shape gates for the `career-pad-craft-funding-mods` fixture (FMP-1's host).

The fixture is DERIVED from `career-pad-craft` by
`harness/tools/build_career_pad_craft_funding_mods.py`: the data State Funding would ask the player
for, and a nine-minute budget period for State Funding and Bureaucracy. A hand edit, or a change to
the derivation, reds here instead of in a flight whose periods end at another time.
"""
import importlib.util
import os
import re
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILDER = os.path.join(HARNESS_ROOT, "tools", "build_career_pad_craft_funding_mods.py")
SAVES = os.path.join(HARNESS_ROOT, "fixtures", "saves")
SPEC = os.path.join(HARNESS_ROOT, "scenarios", "FMP-1-funding-mods-paid-once-after-rewind.toml")


def _load_builder():
    spec = importlib.util.spec_from_file_location("build_career_pad_craft_funding_mods", BUILDER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _read(path):
    with open(path, encoding="utf-8", newline="") as fh:
        return fh.read()


class CareerPadCraftFundingModsDriftTests(unittest.TestCase):

    def test_the_committed_fixture_is_byte_identical_to_a_fresh_derivation(self):
        self.assertEqual([], _load_builder().check())

    def test_the_save_is_the_source_plus_the_two_nodes(self):
        b = _load_builder()
        out = _read(os.path.join(SAVES, "career-pad-craft-funding-mods", b.SAVE))
        for text, _ in b.INSERTIONS:
            self.assertEqual(1, out.count(text))
            out = out.replace(text, "")
        self.assertEqual(_read(os.path.join(SAVES, "career-pad-craft", b.SAVE)), out)

    def test_both_calendars_end_a_period_at_the_same_time(self):
        b = _load_builder()
        self.assertAlmostEqual(540.0, 9203544.6 / b.PERIODS_PER_YEAR, delta=0.1)
        self.assertAlmostEqual(540.0, 21600.0 * float(b.BUDGET_DAYS), delta=0.1)

    def test_the_hosted_lane_stages_this_fixture_and_flies_past_three_periods(self):
        text = _read(SPEC)
        self.assertRegex(text, r'(?m)^saveTemplate\s*=\s*"fixtures/saves/career-pad-craft-funding-mods"')
        targets = [float(u) for u in re.findall(r'cmd = "WarpToUT",\s*args = \{ ut = "([0-9.]+)"', text)]
        self.assertEqual(3, sum(1 for end in (540, 1080, 1620)
                                if any(a < end < z for a, z in zip([9.0] + targets, targets))))


if __name__ == "__main__":
    unittest.main()
