"""Drift and shape gates for `Uncounted Flea.craft`, the craft of RACE-15 (multiplayer T-41),
derived by `harness/tools/build_uncounted_flea_craft.py`."""

import os
import re
import sys
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path[:0] = [os.path.dirname(os.path.abspath(__file__)), os.path.join(HARNESS_ROOT, "tools")]

import build_uncounted_flea_craft as builder  # noqa: E402
from _fixture_corpus import load_toml  # noqa: E402

PART_RE = re.compile(r"(?m)^\tpart = (\S+)_\d+$")
SPEC = os.path.join(HARNESS_ROOT, "scenarios", "RACE-15-content-check-launch-warning.toml")


class UncountedFleaCraftTests(unittest.TestCase):
    def test_the_committed_craft_is_the_flea_and_one_linked_mechjeb_part(self):
        self.assertEqual([], builder.check())
        with open(builder.flea.BASE, encoding="utf-8") as fh:
            stock = PART_RE.findall(fh.read())
        with open(builder.OUT, encoding="utf-8") as fh:
            text = fh.read()
        self.assertEqual(stock + ["mumech.MJ2.AR202"], PART_RE.findall(text))
        # A child its host does not link is dropped at craft load, silently.
        self.assertEqual(1, text.count("\tlink = mumech.MJ2.AR202_%d\n" % builder.UID))

    def test_race_15_launches_it_from_the_save_it_lies_in_and_names_its_part(self):
        spec = load_toml(SPEC)
        self.assertEqual("fresh-sandbox", os.path.basename(spec["fixture"]["saveTemplate"]))
        self.assertIn(builder.SHIP_NAME, [s.get("args", {}).get("craft") for s in spec["driver"]["steps"]])
        self.assertTrue(any("parts=%s changed=none" % re.escape(builder.PART) in p
                            for p in spec["expectations"]["logContracts"]["required"]))


if __name__ == "__main__":
    unittest.main()
