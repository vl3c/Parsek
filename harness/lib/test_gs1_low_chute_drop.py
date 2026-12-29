"""Drift, shape and timeline gates for the `gs1-low-chute-drop` fixture (host of ASR-10,
ASR-11 and FERR-2).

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
REALCHUTE_SPEC = os.path.join(HARNESS_ROOT, "scenarios", "ASR-11-realchute-stage-ends-landed.toml")
FERRAM_SPEC = os.path.join(HARNESS_ROOT, "scenarios", "FERR-2-ferram-stage-ends-landed.toml")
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
        # Down by here at 2.9 m/s from the full-deploy line, plus 12.5 s of real time at 2x.
        # Run 2026-12-25_1516: 250 m up at UT 290, so 750 m in at most 249 s (3.0 m/s).
        slowest_touchdown_ut = commit_ut + 10.0 + 1000.0 / 2.9
        self.assertGreater(end_ut, slowest_touchdown_ut + 2.0 * 12.5)
        self.assertGreater(slowest_touchdown_ut, crash_ut + 10.0)

    # RealChute 1.4.10.1: Parachute.cs (DragDeployment, UpdateParachute) and
    # RealChuteModule.DragCalculation, with the diameters, opening times and 1000 m of
    # RC_ReStockPatches.cfg and Nylon's drag coefficient of 1. No body drag: the fall is the
    # fastest it can be. Returns (half-open UT, full-open UT, height, speed) at `until`.
    # With `even_seconds` it is Ferram's law instead (RealChuteFAR.DragDeployment, 0.17.0.13): the
    # diameter grows evenly, and the full opening waits for the half one.
    @staticmethod
    def _realchute_fall(save_ut, height, mass_t, canopies, half_d, full_d, press_ut, until,
                        even_seconds=None):
        def area(d):
            return math.pi * d * d / 4.0

        def grown(since, seconds):
            return 1.0 if since > seconds else math.exp(since - seconds) * since / seconds

        t, v, dt, half_ut, full_ut = save_ut, 0.0, 0.02, None, None
        while t < until:
            canopy = 0.0
            if even_seconds is not None:
                if full_ut is not None:
                    canopy = area(half_d + (full_d - half_d) * min(1.0, (t - full_ut) / even_seconds))
                elif half_ut is not None:
                    canopy = area(half_d * min(1.0, (t - half_ut) / 2.0))
                    if height <= 1000.0 and t - half_ut >= 2.0:
                        full_ut = t
                elif t >= press_ut + 1.0:
                    half_ut = t
            elif full_ut is not None:
                canopy = area(half_d) + (area(full_d) - area(half_d)) * grown(t - full_ut, 6.0)
            elif half_ut is not None:
                canopy = area(half_d) * grown(t - half_ut, 2.0)
                if height <= 1000.0:
                    full_ut = t
            elif t >= press_ut + 1.0:  # randomTime: up to a second
                half_ut = t
            rho = 1.225 * math.exp(-(height + 75.0) / 7300.0)
            drag_kn = rho * v * v * canopy * canopies / 2000.0
            v += (9.81 - drag_kn / mass_t) * dt
            height -= v * dt
            t += dt
        return half_ut, full_ut, height, v

    def test_asr11_commits_the_booster_hanging_under_full_realchute_canopies(self):
        save_ut = float(re.search(r"\n\t\tUT = ([^\n]+)\n", self.text).group(1))
        (commit_ut,) = [float(m) for m in re.findall(
            r'cmd = "WarpToUT",\s+args = \{ ut = "([0-9.]+)"', _read(REALCHUTE_SPEC))]
        self.assertEqual(6, self.vessel.count("name = parachuteRadial\n"))
        self.assertEqual(1, self.vessel.count("name = parachuteSingle\n"))
        # The presses land at about UT 28; 6 s later still commits under full canopies.
        for press_ut in (27.0, 28.0, 34.0):
            _, full_ut, height, speed = self._realchute_fall(
                save_ut, self.builder.LIFT_METERS, 2.8, 6, 1.6, 41.3, press_ut, commit_ut)
            _, pod_full_ut, pod_height, pod_speed = self._realchute_fall(
                save_ut, self.builder.LIFT_METERS, 1.1, 1, 0.8, 20.7, press_ut, commit_ut)
            # Filled (6 s) and settled before the commit; falling faster than the 1 m/s the
            # planner needs to measure a rate, slower than the 12 m/s a stage survives.
            self.assertGreater(commit_ut - full_ut, 6.0 + 3.0)
            self.assertTrue(1.5 < speed < 6.0, speed)
            self.assertGreater(height, 500.0)
            self.assertGreater(commit_ut - pod_full_ut, 6.0 + 3.0)
            self.assertTrue(1.5 < pod_speed < 12.0, pod_speed)
            self.assertGreater(pod_height, 300.0)

    def test_ferr2_commits_the_booster_hanging_under_full_ferram_chutes(self):
        save_ut = float(re.search(r"\n\t\tUT = ([^\n]+)\n", self.text).group(1))
        (commit_ut,) = [float(m) for m in re.findall(
            r'cmd = "WarpToUT",\s+args = \{ ut = "([0-9.]+)"', _read(FERRAM_SPEC))]
        # Ferram works the diameters out in the game: a range, read off the first flight.
        for half_d, full_d in ((1.0, 20.0), (1.6, 41.3), (2.5, 30.0)):
            for seconds in (6.0, 8.4):
                for press_ut in (28.0, 34.0):
                    _, full_ut, height, speed = self._realchute_fall(
                        save_ut, self.builder.LIFT_METERS, 2.8, 6, half_d, full_d, press_ut,
                        commit_ut, seconds)
                    self.assertGreater(commit_ut - full_ut, seconds + 3.0)
                    self.assertTrue(1.5 < speed < 12.0, speed)
                    self.assertGreater(height, 300.0)


if __name__ == "__main__":
    unittest.main()
