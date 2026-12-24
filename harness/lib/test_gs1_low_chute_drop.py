"""Drift, shape and timeline gates for the `gs1-low-chute-drop` fixture (ASR-10's host).

It is DERIVED from `gs1-two-stage-pad` by `harness/tools/build_gs1_low_chute_drop.py`: the
GS1 Auto-Chute Booster at rest 1500 m above the pad, on its side. These cells keep the
derivation mechanical and re-derive the times the lane's waits rely on.
"""
import importlib.util
import math
import os
import re
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILDER = os.path.join(HARNESS_ROOT, "tools", "build_gs1_low_chute_drop.py")
SOURCE = os.path.join(HARNESS_ROOT, "fixtures", "saves", "gs1-two-stage-pad", "persistent.sfs")
FIXTURE = os.path.join(HARNESS_ROOT, "fixtures", "saves", "gs1-low-chute-drop", "persistent.sfs")
SPEC = os.path.join(HARNESS_ROOT, "scenarios", "ASR-10-stock-lands-a-predicted-crash.toml")


def _load_builder():
    spec = importlib.util.spec_from_file_location("build_gs1_low_chute_drop", BUILDER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _read(path):
    with open(path, encoding="utf-8") as fh:
        return fh.read()


class Gs1LowChuteDropTests(unittest.TestCase):

    def setUp(self):
        self.builder = _load_builder()
        self.text = _read(FIXTURE)
        start, end = self.builder.high_drop._vessel_span(
            self.text, self.builder.high_drop.VESSEL_NAME)
        self.vessel = self.text[start:end]

    def test_the_committed_fixture_is_byte_identical_to_a_fresh_derivation(self):
        self.assertEqual([], self.builder.check())

    def test_the_derivation_changes_only_the_situation_the_attitude_and_two_elements(self):
        source, derived = _read(SOURCE).split("\n"), self.text.split("\n")
        self.assertEqual(len(source), len(derived))
        changed = sorted({b.strip().split(" =")[0]
                          for a, b in zip(source, derived) if a != b})
        self.assertEqual(["ECC", "SMA", "alt", "displaylandedAt", "hgt", "landed",
                          "landedAt", "rot", "sit"], changed)

    def test_the_craft_lies_on_its_side_with_its_nose_west(self):
        nose = self.builder.rotate(self.builder.read_rotation(self.vessel), (0.0, 1.0, 0.0))
        lat, lon = (math.radians(float(re.search(r"\n\t\t\t%s = ([^\n]*)\n" % key,
                                                 self.vessel).group(1)))
                    for key in ("lat", "lon"))
        up = (math.cos(lat) * math.cos(lon), math.sin(lat), math.cos(lat) * math.sin(lon))
        west = (math.sin(lon), 0.0, -math.cos(lon))
        self.assertAlmostEqual(0.0, sum(a * b for a, b in zip(nose, up)), delta=0.01)
        self.assertGreater(sum(a * b for a, b in zip(nose, west)), 0.99)

    def test_the_commit_happens_high_and_the_wait_ends_long_after_the_predicted_crash(self):
        save_ut = float(re.search(r"\n\t\tUT = ([^\n]+)\n", self.text).group(1))
        waits = [float(m) for m in re.findall(
            r'cmd = "WarpToUT",\s+args = \{ ut = "([0-9.]+)"', _read(SPEC))]
        commit_ut, _, end_ut = waits
        g = 9.8
        lift = self.builder.LIFT_METERS
        fallen = 0.5 * g * (commit_ut - save_ut) ** 2
        # Even 4 s late the commit still has the 1000 m full-deploy line below it.
        self.assertGreater(lift - 0.5 * g * (commit_ut + 4.0 - save_ut) ** 2, 1000.0)
        speed = g * (commit_ut - save_ut)
        height = lift - fallen
        crash_ut = commit_ut + (-speed + math.sqrt(speed ** 2 + 2.0 * g * height)) / g
        self.assertAlmostEqual(crash_ut, save_ut + math.sqrt(2.0 * lift / g), delta=0.1)
        # Down by here at 5 m/s from the full-deploy line, plus 12.5 s of real time at 2x.
        slowest_touchdown_ut = commit_ut + 10.0 + 1000.0 / 5.0
        self.assertGreater(end_ut, slowest_touchdown_ut + 2.0 * 12.5)
        self.assertGreater(slowest_touchdown_ut, crash_ut + 10.0)


if __name__ == "__main__":
    unittest.main()
