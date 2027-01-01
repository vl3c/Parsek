"""Drift gates for `kerbin-splashdown-overlap-loop` (the FW-30 host).

DERIVED from `kerbin-splashdown-recorded` by `harness/tools/build_kerbin_splashdown_overlap_loop.py`
(read its docstring for why): the source with W1's Kerbal X looping alone every 300 s, a plain
one-recording overlap loop once the load splits it (its coast row overlaps). These cells keep the derivation mechanical and re-check, from the
committed bytes, the facts FW-30 relies on: only the looped recording's two loop values change,
it is loopable (it names a launch site, so the load-time sweep keeps the flag), the period is
in seconds and shorter than the recording (an overlap loop) with the launches FW-30's timeline
names, no mission is looped, the player's ship is the recorded capsule on an orbit beside coast
copy 5 and far from the others, and FW-30 names this fixture and that recording.

Stdlib only; ASCII only; no em dashes.
"""
import importlib.util
import math
import os
import re
import unittest

from _fixture_corpus import load_toml

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILDER = os.path.join(HARNESS_ROOT, "tools", "build_kerbin_splashdown_overlap_loop.py")
SAVES = os.path.join(HARNESS_ROOT, "fixtures", "saves")
FW30 = os.path.join(HARNESS_ROOT, "scenarios", "FW-30-far-watch-w-overlap-copies.toml")
CAM3 = os.path.join(HARNESS_ROOT, "scenarios", "CAM-3-camera-tools-path-and-next-lap.toml")
SHIP_PID = "2708531065"
# FarWatchDecisions: the near watch's range, and the distance within which a far watch hands back.
NEAR_RANGE_KM = 50.0
HANDBACK_KM = 30.0
# FW-30's timeline: the far start, the far-case W and the near-case W.
FAR_START_UT = 1340.0
FAR_W_UT = 1632.0
NEAR_W_UT = 1800.0
END_UT = 1810.0
# The cold load's optimizer splits the looped recording at these UTs (FW-30 `2026-12-01_2317`:
# `Split candidate (PersistedPhaseChange): ... splitUT=212.20`, the descent row from 853.7);
# FW-30 watches the coast row between them, each row keeping the loop values.
COAST_START_UT = 212.2
COAST_END_UT = 853.7


def _load_builder():
    spec = importlib.util.spec_from_file_location("build_kerbin_splashdown_overlap_loop", BUILDER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _text(leaf):
    with open(os.path.join(SAVES, leaf, "persistent.sfs"), encoding="utf-8") as fh:
        return fh.read()


def _cartesian(lat, lon, r):
    la, lo = math.radians(lat), math.radians(lon)
    return (r * math.cos(la) * math.cos(lo), r * math.cos(la) * math.sin(lo), r * math.sin(la))


def _value(block, key):
    m = re.search(r"(?:^|\n)\t+" + re.escape(key) + r" = ([^\n]*)", block)
    return m.group(1) if m else None


class OverlapLoopFixtureTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.builder = _load_builder()
        cls.derived = _text(cls.builder.TARGET)
        cls.source = _text(cls.builder.SOURCE)
        start, end = cls.builder.recording_span(cls.derived, cls.builder.LOOPED_ID)
        cls.rec = cls.derived[start:end]

    def test_the_committed_fixture_matches_a_fresh_derivation(self):
        self.assertEqual([], self.builder.check(),
                         "re-run python harness/tools/build_kerbin_splashdown_overlap_loop.py")

    def test_the_only_changes_are_the_two_loop_values_and_the_ships_orbit(self):
        src_lines = self.source.split("\n")
        der_lines = self.derived.split("\n")
        self.assertEqual(len(src_lines), len(der_lines))
        changed = [(a.strip(), b.strip()) for a, b in zip(src_lines, der_lines) if a != b]
        loop = [(self.builder.SOURCE_LOOP_LINE, self.builder.TARGET_LOOP_LINE),
                (self.builder.SOURCE_PERIOD_LINE, self.builder.TARGET_PERIOD_LINE)]
        self.assertEqual(sorted(loop), sorted(c for c in changed if c in loop))
        # The rest is the ship's node alone: its situation, its place and its conic.
        self.assertEqual(["ECC", "LPE", "MNA", "SMA", "alt", "hgt", "landed", "lat", "lon", "sit"],
                         sorted(b.split(" = ")[0] for a, b in changed if (a, b) not in loop))
        self.assertEqual(1, self.derived.count("loopPlayback = True"))
        self.assertEqual(0, self.source.count("loopPlayback = True"))

    def test_the_recording_is_loopable_and_not_debris(self):
        # Recording.IsLoopableRecording: a launch site keeps the flag through the load sweep.
        self.assertTrue(_value(self.rec, "launchSiteName"))
        self.assertNotEqual("True", _value(self.rec, "isDebris"))

    def test_it_is_an_overlap_loop_with_fw30s_launches(self):
        self.assertEqual("True", _value(self.rec, "loopPlayback"))
        self.assertIsNone(_value(self.rec, "loopTimeUnit"))
        period = float(_value(self.rec, "loopIntervalSeconds"))
        start = float(_value(self.rec, "explicitStartUT"))
        end = float(_value(self.rec, "explicitEndUT"))
        self.assertTrue(start < COAST_START_UT < COAST_END_UT < end)
        # The ascent row is shorter than the period (no overlap); the coast row overlaps.
        self.assertGreater(period, COAST_START_UT - start)
        duration = COAST_END_UT - COAST_START_UT
        self.assertLess(period, duration)
        launch = lambda k: COAST_START_UT + k * period
        # The far start: copy 3 flies, copy 4 is not launched yet.
        self.assertTrue(launch(3) + 200 < FAR_START_UT < launch(4))
        # The far-case W: copy 4 past 200 s old, copy 3 still flying.
        self.assertTrue(launch(4) + 200 < FAR_W_UT < launch(3) + duration)
        self.assertLess(FAR_W_UT, launch(5))
        # The near-case W: copy 5 past its climb, beside the ship, copy 4 still flying.
        self.assertTrue(launch(5) + 60 < NEAR_W_UT < launch(5) + 110)
        self.assertLess(NEAR_W_UT, launch(4) + duration)

    def _ship(self, ut):
        pod = self.builder.pod
        start, end = [m.span() for m in self.builder._VESSEL_RE.finditer(self.derived)][1]
        v = self.derived[start:end] + "\n"
        sma, ecc, inc, lpe, lan, mna, eph = (float(pod._value(v, k, 4))
                                             for k in ("SMA", "ECC", "INC", "LPE", "LAN", "MNA", "EPH"))
        nu = pod.true_anomaly(mna + pod.mean_motion(sma) * (ut - eph), ecc)
        r = sma * (1.0 - ecc * ecc) / (1.0 + ecc * math.cos(nu))
        u = math.radians(lpe) + nu
        return _cartesian(math.degrees(math.asin(math.sin(math.radians(inc)) * math.sin(u))),
                          lan + math.degrees(u), r), v

    def _coast_points(self):
        with open(os.path.join(SAVES, self.builder.TARGET, "Parsek", "Recordings",
                               self.builder.LOOPED_ID + ".prec.txt"), encoding="utf-8") as fh:
            text = fh.read()
        return sorted({tuple(float(x) for x in m.groups()) for m in re.finditer(
            r"\tPOINT\n\t\{\n\t\tut = ([^\n]*)\n\t\tlat = ([^\n]*)\n\t\tlon = ([^\n]*)\n\t\talt = ([^\n]*)\n", text)})

    def _copy_km(self, points, copy, ut):
        """Ship to coast copy, km. The coast is turned back with the planet, so every copy flies the
        recorded arc in space: the recorded place at the copy's age, turned by the recorded clock."""
        pod = self.builder.pod
        rec = COAST_START_UT + ut - (COAST_START_UT + copy * self.builder.LOOP_PERIOD_SECONDS)
        i = next(k for k in range(1, len(points)) if points[k][0] >= rec)
        a, b = points[i - 1], points[i]
        f = (rec - a[0]) / (b[0] - a[0])
        lat, lon, alt = (a[n] + (b[n] - a[n]) * f for n in (1, 2, 3))
        ghost = _cartesian(lat, lon + pod.rotation_angle(rec), pod.KERBIN_RADIUS + alt)
        return math.dist(ghost, self._ship(ut)[0]) / 1000.0

    def test_the_ship_flies_beside_the_near_copy_and_far_from_the_others(self):
        points = self._coast_points()
        # The far start on copy 3 and the far-case W on copy 4 (the lane pins 200 to 999 km).
        self.assertGreater(self._copy_km(points, 3, FAR_START_UT), 1000.0)
        self.assertTrue(600.0 < self._copy_km(points, 4, FAR_W_UT) < 750.0)
        # The watched copy never comes near the ship, so nothing hands back by itself.
        for copy, start, end in ((3, FAR_START_UT, FAR_W_UT), (4, FAR_W_UT, END_UT)):
            ut = start
            while ut <= end:
                self.assertGreater(self._copy_km(points, copy, ut), 10.0 * NEAR_RANGE_KM, (copy, ut))
                ut += 10.0
        # The near-case W on copy 5: handed back, and near until the lanes end; never beside the ship.
        for ut in (NEAR_W_UT - 5.0, NEAR_W_UT, NEAR_W_UT + 5.0, END_UT, END_UT + 30.0):
            km = self._copy_km(points, 5, ut)
            self.assertTrue(10.0 < km < HANDBACK_KM - 8.0, (ut, km))

    def test_no_mission_is_looped(self):
        # The fixture holds no MISSION row at all, so nothing but the recording loops.
        self.assertNotRegex(self.derived, r"(?m)^\t*MISSION\r?$")

    def test_the_ship_is_the_capsule_in_a_safe_orbit(self):
        pod = self.builder.pod
        # Every FLIGHTSTATE vessel: a pattern that consumed the closing newline skipped every
        # other one.
        self.assertEqual(6, len(self.builder.flight_vessels(self.derived)))
        self.assertEqual("1", re.search(r"\n\t\tactiveVessel = ([0-9]+)\n", self.derived).group(1))
        save_ut = pod.source_save_ut(self.derived)
        place, v = self._ship(save_ut)
        self.assertEqual(SHIP_PID, pod._value(v, "persistentId", 3))
        self.assertEqual("ORBITING", pod._value(v, "sit", 3))
        self.assertEqual(save_ut, float(pod._value(v, "EPH", 4)))
        sma, ecc = float(pod._value(v, "SMA", 4)), float(pod._value(v, "ECC", 4))
        self.assertGreater(sma * (1.0 - ecc) - pod.KERBIN_RADIUS, pod.KERBIN_SAFE_ALTITUDE + 5000.0)
        # The saved place is the conic's at the save's clock.
        lat, lon, alt = (float(pod._value(v, k, 3)) for k in ("lat", "lon", "alt"))
        saved = _cartesian(lat, lon + pod.rotation_angle(save_ut), pod.KERBIN_RADIUS + alt)
        self.assertLess(math.dist(saved, place), 1.0)

    def test_fw30_flies_this_fixture_on_the_recording(self):
        spec = load_toml(FW30)
        self.assertEqual("fixtures/saves/" + self.builder.TARGET, spec["fixture"]["saveTemplate"])
        steps = spec["driver"]["steps"]
        starts = [s for s in steps if s["cmd"] == "FarWatch" and s.get("args", {}).get("op") == "start"]
        self.assertEqual(1, len(starts))
        # The coast row: the committed list's index 1 after the load split (a fresh id, so by
        # index: ListHandles orders a tree's rows by id).
        self.assertEqual("1", starts[0]["args"]["index"])
        self.assertNotIn("rec", starts[0]["args"])
        self.assertFalse([s for s in steps if s["cmd"] == "MissionConfig"])
        warps = [float(s["args"]["ut"]) for s in steps if s["cmd"] == "WarpToUT"]
        for ut in (FAR_START_UT, FAR_W_UT, NEAR_W_UT, END_UT):
            self.assertIn(ut, warps)

    def test_cam3_flies_this_fixture_at_the_same_times(self):
        spec = load_toml(CAM3)
        self.assertEqual("fixtures/saves/" + self.builder.TARGET, spec["fixture"]["saveTemplate"])
        warps = [float(s["args"]["ut"]) for s in spec["driver"]["steps"] if s["cmd"] == "WarpToUT"]
        for ut in (FAR_START_UT, FAR_W_UT, NEAR_W_UT):
            self.assertIn(ut, warps)
        self.assertLessEqual(max(warps), END_UT)


if __name__ == "__main__":
    unittest.main()
