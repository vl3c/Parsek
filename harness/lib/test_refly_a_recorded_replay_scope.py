"""Drift gates for `refly-a-recorded-replay-scope` (the FW-15 host).

DERIVED from `refly-a-recorded` by `harness/tools/build_refly_a_recorded_replay_scope.py`
(read its docstring for why): the source plus one `PLAYBACK_REPLAY_SCOPE` node latching the
Kerbal X pod tip into replay scope, so the plain (not looped) recording draws a ghost on a
Cold load at UT 700. These cells keep the derivation mechanical and re-check, from the
committed bytes, the facts FW-15 relies on: the latch names exactly the pod tip, the pod
tip's window covers the lane's start UT 710 past the scope tolerance, nothing supersedes it,
and FW-15 names this fixture and that recording.

Stdlib only; ASCII only; no em dashes.
"""
import importlib.util
import os
import re
import tomllib
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILDER = os.path.join(HARNESS_ROOT, "tools", "build_refly_a_recorded_replay_scope.py")
SAVES = os.path.join(HARNESS_ROOT, "fixtures", "saves")
FW15 = os.path.join(HARNESS_ROOT, "scenarios", "FW-15-far-watch-ghost-ends-no-loop.toml")
# PlaybackScopeTracker.ActivationToleranceSeconds.
ACTIVATION_TOLERANCE = 2.0
LANE_START_UT = 710.0


def _load_builder():
    spec = importlib.util.spec_from_file_location("build_refly_a_recorded_replay_scope", BUILDER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _text(leaf):
    with open(os.path.join(SAVES, leaf, "persistent.sfs"), encoding="utf-8") as fh:
        return fh.read()


def _recording_block(text, rec_id):
    for m in re.finditer(r"\n(\t+)RECORDING\n\1\{\n(.*?)\n\1\}", text, re.S):
        if re.search(r"\n\t+recordingId = " + re.escape(rec_id) + r"\n", "\n" + m.group(2) + "\n"):
            return m.group(2)
    raise AssertionError("recording %s not found" % rec_id)


def _value(block, key):
    m = re.search(r"(?:^|\n)\t+" + re.escape(key) + r" = ([^\n]*)", block)
    return m.group(1) if m else None


class ReplayScopeFixtureTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.builder = _load_builder()
        cls.derived = _text(cls.builder.TARGET)
        cls.source = _text(cls.builder.SOURCE)

    def test_the_committed_fixture_matches_a_fresh_derivation(self):
        self.assertEqual([], self.builder.check(),
                         "re-run python harness/tools/build_refly_a_recorded_replay_scope.py")

    def test_the_only_change_is_the_latch_node(self):
        self.assertEqual(self.source, self.derived.replace(self.builder.LATCH_NODE, "", 1))
        self.assertNotIn(self.builder.NODE_NAME, self.source)

    def test_the_latch_sits_in_the_parsek_scenario_node_and_names_only_the_pod_tip(self):
        start, end = self.builder._parsek_span(self.derived)
        node = self.derived[start:end]
        m = re.search(r"\n\t\tPLAYBACK_REPLAY_SCOPE\n\t\t\{\n((?:\t\t\t[^\n]*\n)*)\t\t\}\n", node)
        self.assertIsNotNone(m)
        values = re.findall(r"\t\t\t(\w+) = ([^\n]*)\n", m.group(1))
        self.assertEqual([("inScope", self.builder.POD_TIP_ID)], values)

    def test_the_pod_tip_window_covers_the_lane_start_past_the_tolerance(self):
        block = _recording_block(self.derived, self.builder.POD_TIP_ID)
        start = float(_value(block, "explicitStartUT"))
        end = float(_value(block, "explicitEndUT"))
        save_ut = float(re.search(r"\n\tFLIGHTSTATE\n\t\{\n(?:\t\t[^\n]*\n)*?\t\tUT = ([^\n]*)\n",
                                  self.derived).group(1))
        # Without the latch the load would read the pod tip as historical.
        self.assertGreater(save_ut, start + ACTIVATION_TOLERANCE)
        self.assertTrue(start < save_ut < LANE_START_UT < end, (start, save_ut, end))
        self.assertEqual("False", _value(block, "loopPlayback"))

    def test_no_supersede_row_hides_the_pod_tip(self):
        olds = re.findall(r"\n\t+oldRecordingId = ([^\n]*)\n", self.derived)
        self.assertNotIn(self.builder.POD_TIP_ID, olds)

    def test_no_live_vessel_carries_the_pod_tip_pid(self):
        block = _recording_block(self.derived, self.builder.POD_TIP_ID)
        pid = _value(block, "vesselPersistentId")
        live = re.findall(r"\n\t\tVESSEL\n\t\t\{\n\t\t\tpid = [^\n]*\n\t\t\tpersistentId = ([^\n]*)\n",
                          self.derived)
        self.assertTrue(live)
        self.assertNotIn(pid, live)

    def test_fw15_flies_this_fixture_on_the_pod_tip(self):
        with open(FW15, "rb") as fh:
            spec = tomllib.load(fh)
        self.assertEqual("fixtures/saves/" + self.builder.TARGET, spec["fixture"]["saveTemplate"])
        starts = [s for s in spec["driver"]["steps"]
                  if s["cmd"] == "FarWatch" and s.get("args", {}).get("op") == "start"]
        self.assertEqual(1, len(starts))
        self.assertEqual(self.builder.POD_TIP_ID, starts[0]["args"]["rec"])


if __name__ == "__main__":
    unittest.main()
