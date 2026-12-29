"""Fixture gates for `lab-lko-wildblue` (the WBI-1 host).

DERIVED by `harness/tools/build_lab_lko_wildblue.py` from the committed `lab-lko-science`, so a
change to the base must re-run the builder. These cells pin what the lane depends on: the bytes are
the builder's, the lab part holds one Wild Blue laboratory with 12 science whose cycle starts at the
save's own time, and every other line of the ship is the base's.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import importlib.util
import os
import unittest

_HARNESS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SAVES = os.path.join(_HARNESS, "fixtures", "saves")


def _load():
    path = os.path.join(_HARNESS, "tools", "build_lab_lko_wildblue.py")
    spec = importlib.util.spec_from_file_location("build_lab_lko_wildblue", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _ship(builder, name):
    with open(os.path.join(SAVES, name, "persistent.sfs"), "r", encoding="utf-8", newline="") as fh:
        lines = fh.read().replace("\r\n", "\n").split("\n")
    start, end, _name = builder.vessel_blocks(lines)[0]
    return lines[start:end]


class LabLkoWildBlueTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.b = _load()
        cls.ship = _ship(cls.b, cls.b.NAME)

    def test_committed_bytes_match_the_builder(self):
        self.assertEqual([], self.b.committed_problems(),
                         "re-run python harness/tools/build_lab_lko_wildblue.py")

    def test_the_lab_part_holds_the_laboratory_and_its_kits(self):
        _s, _e, p_start, p_end = self.b.lab_module_range(self.ship)
        part = [l.strip() for l in self.ship[p_start:p_end]]
        self.assertIn("uid = 1270217782", part)
        self.assertIn("crew = Bob Kerman", part)
        self.assertEqual(1, part.count("name = WBIExperimentLab"))
        at = part.index("name = WBIExperimentLab")
        self.assertIn("scienceAdded = 12", part[at:])
        self.assertIn("cycleStartTime = " + self.b.SAVE_UT, part[at:])
        self.assertIn("name = ResearchKits", part[at:])

    def test_every_other_line_of_the_ship_is_the_base(self):
        added = ["\t\t\t\t" + l for l in self.b.LAB_MODULE + self.b.KITS]
        at = next(i for i in range(len(self.ship)) if self.ship[i:i + len(added)] == added)
        self.assertEqual(_ship(self.b, self.b.BASE_NAME), self.ship[:at] + self.ship[at + len(added):])


if __name__ == "__main__":
    unittest.main()
