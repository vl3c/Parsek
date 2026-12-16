"""Tests for `harness/tools/ghost_near_vessel.py` (todo GHOST-COAST-CHORD-BOB)."""

import os
import re
import sys
import tomllib
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
_HARNESS = os.path.dirname(_HERE)
sys.path.insert(0, os.path.join(_HARNESS, "tools"))

import ghost_near_vessel as gnv  # noqa: E402
import ghostbow  # noqa: E402
import hlib  # noqa: E402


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


class GhostPairBowTests(unittest.TestCase):
    """`logContracts.ghostPairBow`, as MRW-17 declares it."""

    START = 1000.0

    def setUp(self):
        path = os.path.join(_HARNESS, "scenarios", "MRW-17-rewatch-undock-no-bob-mun.toml")
        with open(path, "rb") as fh:
            self.spec = tomllib.load(fh)
        self.item = dict(self.spec["expectations"]["logContracts"][ghostbow.KEY][0], fromUT=self.START)

    def _log(self, dip, push=0.0, pairs=11, ghost="bce61cff83dd494ab21f6b6cb130b41d"):
        # 30 lines a second: a slow drift, an optional long push, and the chord's dip per pair.
        out = []
        for i in range(int(pairs * 3.0 * 30) + 1):
            u = i / 30.0
            x = (u % 3.0) / 3.0
            out.append(_line(self.START + u, 2.0 + 0.05 * u - 4.0 * dip * x * (1.0 - x)
                             + push * (u / (pairs * 3.0)) ** 2, ghost))
        return "\n".join(out)

    def _judge(self, text):
        return list(hlib.evaluate_expectations(
            {"logContracts": {ghostbow.KEY: [self.item]}}, 0, text).mismatches)

    def test_the_bob_is_red_and_the_curve_with_a_real_push_is_green(self):
        self.assertEqual([], self._judge(self._log(0.0, push=0.53)))
        red = self._judge(self._log(1.317))
        self.assertEqual(1, len(red), red)
        self.assertTrue(red[0].startswith(ghostbow.MISS_PREFIX) and "11 of 11 pairs" in red[0], red)
        # The bob of a gate that lets only part of the pairs through is red too.
        half = self._log(0.0).split("\n")
        half[:91] = self._log(1.317).split("\n")[:91]
        self.assertIn("1 of 11 pairs bow", self._judge("\n".join(half))[0])

    def test_a_log_that_cannot_say_is_red(self):
        for text in ("", self._log(0.0, ghost="1bcae28b4633"), self._log(0.0, pairs=5)):
            red = self._judge(text)
            self.assertEqual(1, len(red), red)
            self.assertIn("pairs measured, %d needed" % self.item["minMeasured"], red[0])

    def test_the_limit_is_clear_of_both_sides(self):
        # Flown: 1.28 to 1.30 m in every pair before the fix, 0.000 m after.
        self.assertTrue(0.1 <= self.item["maxRadialM"] <= 0.5, self.item)

    def test_a_malformed_item_is_refused_before_the_launch(self):
        good = self.item
        self.assertEqual([], ghostbow.validate([good]))
        for bad in ([], {}, [1], [dict(good, extra=1)], [{k: v for k, v in good.items() if k != "pairs"}],
                    [dict(good, ghost="bce6")], [dict(good, maxRadialM=0)], [dict(good, pairs=True)],
                    [dict(good, minMeasured=99)]):
            self.assertTrue(ghostbow.validate(bad), bad)
        spec = dict(self.spec, expectations={"logContracts": {ghostbow.KEY: [dict(good, pairs=0)]}})
        self.assertTrue(any(ghostbow.KEY in e for e in hlib.validate_spec(spec, {}).errors))


if __name__ == "__main__":
    unittest.main()
