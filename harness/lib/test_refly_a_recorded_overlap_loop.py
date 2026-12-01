"""Drift gates for `refly-a-recorded-overlap-loop` (the FW-30 host).

DERIVED from `refly-a-recorded` by `harness/tools/build_refly_a_recorded_overlap_loop.py`
(read its docstring for why): the source with the Kerbal X pod tip looping alone every 600 s,
a plain one-recording overlap loop. These cells keep the derivation mechanical and re-check,
from the committed bytes, the facts FW-30 relies on: only the pod tip's two loop values
change, the period is in seconds and shorter than the recording (an overlap loop) with the
launches FW-30's timeline names, the mission stays unlooped, nothing supersedes the pod tip,
and FW-30 names this fixture and that recording.

Stdlib only; ASCII only; no em dashes.
"""
import importlib.util
import os
import re
import tomllib
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILDER = os.path.join(HARNESS_ROOT, "tools", "build_refly_a_recorded_overlap_loop.py")
SAVES = os.path.join(HARNESS_ROOT, "fixtures", "saves")
FW30 = os.path.join(HARNESS_ROOT, "scenarios", "FW-30-far-watch-w-overlap-copies.toml")


def _load_builder():
    spec = importlib.util.spec_from_file_location("build_refly_a_recorded_overlap_loop", BUILDER)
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
        start, end = cls.builder.recording_span(cls.derived, cls.builder.POD_TIP_ID)
        cls.pod = cls.derived[start:end]

    def test_the_committed_fixture_matches_a_fresh_derivation(self):
        self.assertEqual([], self.builder.check(),
                         "re-run python harness/tools/build_refly_a_recorded_overlap_loop.py")

    def test_the_only_change_is_the_pod_tips_two_loop_values(self):
        src_lines = self.source.split("\n")
        der_lines = self.derived.split("\n")
        self.assertEqual(len(src_lines), len(der_lines))
        changed = [(a.strip(), b.strip()) for a, b in zip(src_lines, der_lines) if a != b]
        self.assertEqual([(self.builder.SOURCE_LOOP_LINE, self.builder.TARGET_LOOP_LINE),
                          (self.builder.SOURCE_PERIOD_LINE, self.builder.TARGET_PERIOD_LINE)], changed)
        # The one loopPlayback = True in the save is the pod tip's.
        self.assertEqual(1, self.derived.count("loopPlayback = True"))
        self.assertEqual(0, self.source.count("loopPlayback = True"))

    def test_the_pod_tip_is_an_overlap_loop_in_seconds(self):
        self.assertEqual("True", _value(self.pod, "loopPlayback"))
        self.assertIsNone(_value(self.pod, "loopTimeUnit"))
        period = float(_value(self.pod, "loopIntervalSeconds"))
        start = float(_value(self.pod, "explicitStartUT"))
        end = float(_value(self.pod, "explicitEndUT"))
        duration = end - start
        # GhostPlaybackLogic.IsOverlapLoop: period < duration; at most 20 copies (no cadence raise).
        self.assertLess(period, duration)
        self.assertLessEqual(-(-duration // period), 20)
        # FW-30's timeline: copy 1 launches before its first W (UT 851), copy 2 after its
        # 10x leg ends (UT 1385) and before its second W (UT 1392).
        self.assertTrue(710 < start + period < 851, start + period)
        self.assertTrue(1385 < start + 2 * period < 1392, start + 2 * period)
        # Copy 0 still flies at the second W, so three copies are live there.
        self.assertGreater(end, 1392)

    def test_the_mission_stays_unlooped(self):
        tree = _value(self.pod, "treeId")
        missions = re.findall(r"\n(\t+)MISSION\n\1\{\n(.*?)\n\1\}", self.derived, re.S)
        mine = [body for _indent, body in missions if _value(body, "treeId") == tree]
        self.assertEqual(1, len(mine))
        self.assertEqual("False", _value(mine[0], "loopPlayback"))

    def test_no_supersede_row_hides_the_pod_tip(self):
        olds = re.findall(r"\n\t+oldRecordingId = ([^\n]*)\n", self.derived)
        self.assertNotIn(self.builder.POD_TIP_ID, olds)

    def test_fw30_flies_this_fixture_on_the_pod_tip(self):
        with open(FW30, "rb") as fh:
            spec = tomllib.load(fh)
        self.assertEqual("fixtures/saves/" + self.builder.TARGET, spec["fixture"]["saveTemplate"])
        starts = [s for s in spec["driver"]["steps"]
                  if s["cmd"] == "FarWatch" and s.get("args", {}).get("op") == "start"]
        self.assertEqual(1, len(starts))
        self.assertEqual(self.builder.POD_TIP_ID, starts[0]["args"]["rec"])
        self.assertFalse([s for s in spec["driver"]["steps"] if s["cmd"] == "MissionConfig"])


if __name__ == "__main__":
    unittest.main()
