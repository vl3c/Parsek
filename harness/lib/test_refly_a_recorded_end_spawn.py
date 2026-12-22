"""Drift gates for `refly-a-recorded-end-spawn` (the FW-16 host).

DERIVED from `refly-a-recorded` by `harness/tools/build_refly_a_recorded_end_spawn.py` (read
its docstring for why): the source minus the probe recording's `spawnedPid` line and the
vessel that pid names, plus one `PLAYBACK_REPLAY_SCOPE` node latching the probe into replay
scope and `vesselCount = 1` in the loadmeta, so the probe's ghost draws on a Cold load at
UT 700 and its recording ends in an end spawn. These cells keep the derivation mechanical
and re-check, from the committed bytes, the facts FW-16 relies on: the edits are exactly
those, the latch names only the probe, its window covers the lane's start UT 710 and ends
inside the lane, it ends Orbiting with a vessel snapshot on disk, no live vessel carries its
recorded or spawned pid, nothing supersedes it, and FW-16 names this fixture and that
recording.

Stdlib only; ASCII only; no em dashes.
"""
import importlib.util
import os
import re
import tomllib
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BUILDER = os.path.join(HARNESS_ROOT, "tools", "build_refly_a_recorded_end_spawn.py")
SAVES = os.path.join(HARNESS_ROOT, "fixtures", "saves")
FW16 = os.path.join(HARNESS_ROOT, "scenarios", "FW-16-far-watch-end-spawn-switch.toml")
# PlaybackScopeTracker.ActivationToleranceSeconds.
ACTIVATION_TOLERANCE = 2.0
LANE_START_UT = 710.0
# TerminalState.Orbiting.
TERMINAL_ORBITING = "0"


def _load_builder():
    spec = importlib.util.spec_from_file_location("build_refly_a_recorded_end_spawn", BUILDER)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _text(leaf, name="persistent.sfs"):
    with open(os.path.join(SAVES, leaf, name), encoding="utf-8", newline="") as fh:
        return fh.read()


def _recording_block(text, rec_id):
    for m in re.finditer(r"\n(\t+)RECORDING\n\1\{\n(.*?)\n\1\}", text, re.S):
        if re.search(r"\n\t+recordingId = " + re.escape(rec_id) + r"\n", "\n" + m.group(2) + "\n"):
            return m.group(2)
    raise AssertionError("recording %s not found" % rec_id)


def _value(block, key):
    m = re.search(r"(?:^|\n)\t+" + re.escape(key) + r" = ([^\n]*)", block)
    return m.group(1) if m else None


def _live_pids(text):
    return re.findall(r"\n\t\tVESSEL\n\t\t\{\n\t\t\tpid = [^\n]*\n\t\t\tpersistentId = ([^\n]*)\n", text)


def _lane_steps():
    with open(FW16, "rb") as fh:
        return tomllib.load(fh)


class EndSpawnFixtureTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.builder = _load_builder()
        cls.derived = _text(cls.builder.TARGET)
        cls.source = _text(cls.builder.SOURCE)

    def test_the_committed_fixture_matches_a_fresh_derivation(self):
        self.assertEqual([], self.builder.check(),
                         "re-run python harness/tools/build_refly_a_recorded_end_spawn.py")

    def test_the_only_changes_are_the_pid_line_the_vessel_and_the_latch(self):
        source_lines = self.source.splitlines(keepends=True)
        derived_lines = self.derived.replace(self.builder.LATCH_NODE, "", 1).splitlines(keepends=True)
        # The derived file minus the latch is the source minus a contiguous VESSEL block and
        # the one pid line.
        dropped = len(source_lines) - len(derived_lines)
        self.assertGreater(dropped, 1)
        pid_at = source_lines.index(self.builder.SPAWNED_PID_LINE)
        rest = source_lines[:pid_at] + source_lines[pid_at + 1:]
        v_at = next(i for i in range(len(rest))
                    if rest[i] == "\t\tVESSEL\n" and rest[i + 3] == "\t\t\tpersistentId = %s\n"
                    % self.builder.SPAWNED_PID)
        self.assertEqual(derived_lines, rest[:v_at] + rest[v_at + dropped - 1:])
        self.assertEqual("\t\t}\n", rest[v_at + dropped - 2])
        self.assertNotIn(self.builder.NODE_NAME, self.source)

    def test_the_loadmeta_counts_one_vessel(self):
        src = _text(self.builder.SOURCE, "persistent.loadmeta")
        der = _text(self.builder.TARGET, "persistent.loadmeta")
        self.assertEqual(src.replace(self.builder.VESSEL_COUNT_FROM, self.builder.VESSEL_COUNT_TO, 1), der)
        self.assertTrue(der.startswith("vesselCount = 1\r\n"))

    def test_the_latch_sits_in_the_parsek_scenario_node_and_names_only_the_probe(self):
        start, end = self.builder._parsek_span(self.derived)
        node = self.derived[start:end]
        m = re.search(r"\n\t\tPLAYBACK_REPLAY_SCOPE\n\t\t\{\n((?:\t\t\t[^\n]*\n)*)\t\t\}\n", node)
        self.assertIsNotNone(m)
        values = re.findall(r"\t\t\t(\w+) = ([^\n]*)\n", m.group(1))
        self.assertEqual([("inScope", self.builder.PROBE_ID)], values)

    def test_the_probe_window_covers_the_lane_start_and_ends_orbiting(self):
        block = _recording_block(self.derived, self.builder.PROBE_ID)
        start = float(_value(block, "explicitStartUT"))
        end = float(_value(block, "explicitEndUT"))
        save_ut = float(re.search(r"\n\tFLIGHTSTATE\n\t\{\n(?:\t\t[^\n]*\n)*?\t\tUT = ([^\n]*)\n",
                                  self.derived).group(1))
        # Without the latch the load would read the probe as historical.
        self.assertGreater(save_ut, start + ACTIVATION_TOLERANCE)
        self.assertTrue(start < save_ut < LANE_START_UT < end, (start, save_ut, end))
        self.assertEqual(TERMINAL_ORBITING, _value(block, "terminalState"))
        self.assertEqual("False", _value(block, "loopPlayback"))
        for key in ("spawnedPid", "mergeState", "chainId", "childBranchPointId", "isDebris"):
            self.assertIsNone(_value(block, key), key)
        self.assertTrue(os.path.isfile(os.path.join(
            SAVES, self.builder.TARGET, "Parsek", "Recordings",
            self.builder.PROBE_ID + "_vessel.craft")))

    def test_the_probe_is_the_parent_of_no_branch_point(self):
        parents = re.findall(r"\n\t+BRANCH_POINT\n\t+\{\n(?:\t+[^\n]*\n)*?\t+parentId = ([^\n]*)\n",
                             self.derived)
        self.assertTrue(parents)
        self.assertNotIn(self.builder.PROBE_ID, parents)

    def test_no_supersede_row_hides_the_probe(self):
        olds = re.findall(r"\n\t+oldRecordingId = ([^\n]*)\n", self.derived)
        self.assertNotIn(self.builder.PROBE_ID, olds)

    def test_no_live_vessel_carries_the_probe_pids(self):
        block = _recording_block(self.derived, self.builder.PROBE_ID)
        live = _live_pids(self.derived)
        self.assertTrue(live)
        self.assertNotIn(_value(block, "vesselPersistentId"), live)
        self.assertNotIn(self.builder.SPAWNED_PID, live)
        self.assertNotIn(self.builder.SPAWNED_PID, self.derived)
        self.assertEqual(len(_live_pids(self.source)) - 1, len(live))

    def test_the_active_vessel_is_still_the_flea(self):
        idx = int(re.search(r"\n\t\tactiveVessel = (\d+)\n", self.derived).group(1))
        self.assertEqual("2905720181", _live_pids(self.derived)[idx])
        self.assertEqual("2905720181", _live_pids(self.source)[idx])

    def test_fw16_flies_this_fixture_on_the_probe_across_its_end(self):
        spec = _lane_steps()
        self.assertEqual("fixtures/saves/" + self.builder.TARGET, spec["fixture"]["saveTemplate"])
        steps = spec["driver"]["steps"]
        starts = [i for i, s in enumerate(steps)
                  if s["cmd"] == "FarWatch" and s.get("args", {}).get("op") == "start"]
        # The 10x act runs first, then the 1x act on a reload of `fw16-start`.
        self.assertEqual(2, len(starts))
        end = float(_value(_recording_block(self.derived, self.builder.PROBE_ID), "explicitEndUT"))
        bounds = [starts[0], starts[1], len(steps)]
        for act, rate in ((0, "10"), (1, "1")):
            first, last = bounds[act], bounds[act + 1]
            self.assertEqual(self.builder.PROBE_ID, steps[first]["args"]["rec"])
            # The end is crossed by a WarpToUT leg that starts before it: at 1x the 1x
            # completion path arms the switch and activates the spawned vessel in the same
            # frame; at 10x the spawn is deferred and the ghost held until the warp ends.
            warps = [(i, s) for i, s in enumerate(steps)
                     if s["cmd"] == "WarpToUT" and first < i < last]
            crossing = [s for i, s in warps if float(s["args"]["ut"]) > end]
            self.assertTrue(crossing)
            self.assertEqual(rate, crossing[0]["args"].get("maxRate"))
            before = [float(s["args"]["ut"]) for i, s in warps if float(s["args"]["ut"]) < end]
            self.assertTrue(before and max(before) < end)
        # The 1x act's ship recording must exist for `tracked=background` at the switch; the
        # 10x act records nothing, so the reload finds no pending tree (no merge dialog).
        self.assertTrue(any(s["cmd"] == "StartRecording" for s in steps[starts[0]:starts[1]]))
        self.assertFalse(any(s["cmd"] == "StartRecording" for s in steps[:starts[0]]))
        # Act 2 reloads the save taken before act 1's recording and watch.
        saves = [i for i, s in enumerate(steps) if s["cmd"] == "SaveGame"]
        self.assertTrue(saves and saves[0] < starts[0])
        reload = [i for i, s in enumerate(steps) if s["cmd"] == "LoadGame"
                  and s.get("args", {}).get("name") == steps[saves[0]]["args"]["name"]]
        self.assertTrue(reload and starts[0] < reload[0] < starts[1])


if __name__ == "__main__":
    unittest.main()
