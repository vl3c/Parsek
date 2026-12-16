"""Tests for `harness/tools/ghost_near_vessel.py` (todo GHOST-COAST-CHORD-BOB)."""

import os
import re
import sys
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
_HARNESS = os.path.dirname(_HERE)
sys.path.insert(0, os.path.join(_HARNESS, "tools"))

import ghost_near_vessel as gnv  # noqa: E402


def _line(ut, radial, ghost="bce6"):
    return ("[LOG 01:02:03.123] [Parsek][VERBOSE][GhostNearVessel] sample ghostRec=%s vesselPid=7 "
            "packed=False ut=%.4f frame=3 radialM=%.4f alongM=%.4f crossM=0.0000"
            % (ghost, ut, radial, 4.0 + 0.1 * ut))


class GhostNearVesselTests(unittest.TestCase):
    def _measure(self, dip):
        # Chords between 3 s samples: a parabola of depth `dip` under a slow drift.
        uts = [i / 30.0 for i in range(30 * 20)]
        lines = [_line(u, 2.0 + 0.05 * u - 0.001 * u * u
                       - 4.0 * dip * ((u % 3.0) / 3.0) * (1.0 - (u % 3.0) / 3.0)) for u in uts]
        return gnv.measure(gnv.parse(lines + ["[LOG] noise"])[("bce6", "7")])

    def test_the_chord_bob_reads_at_its_depth_and_the_drift_does_not(self):
        radial, along, cross = self._measure(1.317)
        self.assertAlmostEqual(radial, 1.317, delta=0.15)
        self.assertLess(along, 0.001)
        self.assertLess(cross, 0.001)
        self.assertLess(self._measure(0.0)[0], 0.001)

    def test_a_short_stretch_is_not_measured(self):
        self.assertIsNone(gnv.measure([(i / 30.0, 0.0, 0.0, 0.0) for i in range(60)]))

    def test_the_line_is_the_one_the_mod_writes(self):
        path = os.path.join(os.path.dirname(_HARNESS), "Source", "Parsek", "Controllers",
                            "GhostNearVesselTrace.cs")
        with open(path, encoding="utf-8-sig") as fh:
            source = fh.read()
        self.assertIn('Tag = "GhostNearVessel"', source)
        fmt = re.search(r'"(sample ghostRec=\{0\}[^"]*)"', source).group(1)
        fill = re.sub(r"\{2\}", "False", fmt)
        fill = re.sub(r"\{\d(?::F4)?\}", "1", fill)
        self.assertIsNotNone(gnv.LINE_RE.search("[GhostNearVessel] " + fill), fill)


if __name__ == "__main__":
    unittest.main()
