"""Drift gates for `kerbin-splashdown-overlap-loop` (the FW-30 host).

DERIVED from `kerbin-splashdown-recorded` by `harness/tools/build_kerbin_splashdown_overlap_loop.py`
(read its docstring for why): the source with W1's Kerbal X looping alone every 300 s, a plain
one-recording overlap loop once the load splits it (its coast row overlaps). These cells keep the derivation mechanical and re-check, from the
committed bytes, the facts FW-30 relies on: only the looped recording's two loop values change,
it is loopable (it names a launch site, so the load-time sweep keeps the flag), the period is
in seconds and shorter than the recording (an overlap loop) with the launches FW-30's timeline
names, no mission is looped, the player's ship is the pad debris, and FW-30 names this
fixture and that recording.

Stdlib only; ASCII only; no em dashes.
"""
import importlib.util
import os
import re
import tomllib
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILDER = os.path.join(HARNESS_ROOT, "tools", "build_kerbin_splashdown_overlap_loop.py")
SAVES = os.path.join(HARNESS_ROOT, "fixtures", "saves")
FW30 = os.path.join(HARNESS_ROOT, "scenarios", "FW-30-far-watch-w-overlap-copies.toml")
SHIP_PID = "1013365558"
# FW-30's timeline: the far start, the far-case W and the near-case W.
FAR_START_UT = 1535.0
FAR_W_UT = 1815.0
NEAR_W_UT = 2017.0
END_UT = 2027.0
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

    def test_the_only_change_is_the_two_loop_values(self):
        src_lines = self.source.split("\n")
        der_lines = self.derived.split("\n")
        self.assertEqual(len(src_lines), len(der_lines))
        changed = [(a.strip(), b.strip()) for a, b in zip(src_lines, der_lines) if a != b]
        self.assertEqual(sorted([(self.builder.SOURCE_LOOP_LINE, self.builder.TARGET_LOOP_LINE),
                                 (self.builder.SOURCE_PERIOD_LINE, self.builder.TARGET_PERIOD_LINE),
                                 (self.builder.SOURCE_ACTIVE_LINE, self.builder.TARGET_ACTIVE_LINE),
                                 (self.builder.SOURCE_SHIP_TYPE_LINE, self.builder.TARGET_SHIP_TYPE_LINE)]),
                         sorted(changed))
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
        # The far start: copy 4 past 100 s old (about 300 km), copy 5 not launched yet.
        self.assertTrue(launch(4) + 100 < FAR_START_UT < launch(5))
        # The far-case W: copy 5 past 100 s old (about 300 km), copy 4 still flying.
        self.assertTrue(launch(5) + 100 < FAR_W_UT < launch(4) + duration)
        self.assertLess(FAR_W_UT, launch(6))
        # The near-case W: copy 6 under 15 s old (under 200 km), copy 5 still flying.
        self.assertTrue(launch(6) < NEAR_W_UT < launch(6) + 15)
        self.assertLess(NEAR_W_UT, launch(5) + duration)
        # The lane ends before copy 6 is 20 s old (past 200 km a takeover would follow).
        self.assertLess(END_UT, launch(6) + 20)

    def test_no_mission_is_looped(self):
        for _indent, body in re.findall(r"\n(\t+)MISSION\n\1\{\n(.*?)\n\1\}", self.derived, re.S):
            self.assertNotEqual("True", _value(body, "loopPlayback"))

    def test_the_ship_is_the_pad_debris(self):
        # Every FLIGHTSTATE vessel: a pattern that consumed the closing newline skipped every
        # other one and read the recorded Kerbal X at index 1 as the pad debris.
        vessels = self.builder.flight_vessels(self.derived)
        self.assertEqual(6, len(vessels))
        active = int(re.search(r"\n\t\tactiveVessel = ([0-9]+)\n", self.derived).group(1))
        ship = vessels[active]
        self.assertEqual(SHIP_PID, re.search(r"\n\t\t\tpersistentId = ([^\n]*)", ship).group(1))
        self.assertEqual("LANDED", re.search(r"\n\t\t\tsit = ([^\n]*)", ship).group(1))
        # Stock removes a Debris-type vessel parked at KSC once the drone takes the focus.
        self.assertEqual("Ship", re.search(r"(?:^|\n)\t\t\ttype = ([^\n]*)", ship).group(1))

    def test_fw30_flies_this_fixture_on_the_recording(self):
        with open(FW30, "rb") as fh:
            spec = tomllib.load(fh)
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


if __name__ == "__main__":
    unittest.main()
