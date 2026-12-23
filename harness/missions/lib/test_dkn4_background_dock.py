"""Unit cells for mission `dkn4_background_dock` (DKN-4: two background ships dock).

NO krpc, NO KSP, NO network.
"""

import os
import sys
import tomllib
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
_MISSIONS = os.path.dirname(_HERE)
_HARNESS = os.path.dirname(_MISSIONS)
if _MISSIONS not in sys.path:
    sys.path.insert(0, _MISSIONS)
if os.path.join(_HARNESS, "lib") not in sys.path:
    sys.path.insert(0, os.path.join(_HARNESS, "lib"))

import mlib                        # noqa: E402
import dkn4_background_dock        # noqa: E402
from mlib import Action            # noqa: E402
from test_shells import FakeMissionControl, run, snap  # noqa: E402

W, S, T = "DKN Watcher", "DKN Station", "DKN Tug"
PARAMS = {"watcherVesselName": W, "memberVesselNames": "%s|%s" % (S, T)}


def _f(ut, name=W, vessels=3, **kw):
    return snap(ut=ut, vessel_name=name, vessel_count=vessels, **kw)


def _members(ut, bg="3", result="OK", tag=mlib.BGD_TAG_MEMBERS, vessels=3):
    return _f(ut, vessels=vessels, seam_command_tag=tag, seam_command_result=result,
              seam_command_payload=(("kind", "active"), ("bg", bg)))


def _setup_frames():
    """From the handoff to the ListHandles request."""
    return [_f(370.0),                                  # switch to the station
            _f(370.2), _f(370.4, S), _f(371.5, S),      # read back, roll, roll off
            _f(373.1, S),                               # settled: switch to the tug
            _f(373.4, T), _f(374.5, T), _f(376.1, T),   # the same, then home
            _f(376.4)]                                  # the watcher: ListHandles


def _walk(frames, params=None):
    st = mlib.bgd_initial_state(mlib.bgd_params_from_dict(params or PARAMS))
    out = []
    for frame in frames:
        st, actions = mlib.bgd_decide(st, frame)
        out.append(actions)
    return st, out


def _switch(name):
    return Action(mlib.ACTION_SWITCH_TO_NEAREST_NAMED_VESSEL, text=name)


class WalkTests(unittest.TestCase):
    def test_each_ship_is_rolled_then_the_watcher_is_back_and_the_members_are_asked_for(self):
        st, acts = _walk(_setup_frames())
        roll = [Action(mlib.ACTION_SET_SAS, 0.0), Action(mlib.ACTION_SET_ROLL_INPUT, 0.05)]
        still = [Action(mlib.ACTION_SET_ROLL_INPUT, 0.0), Action(mlib.ACTION_SET_SAS)]
        self.assertEqual([[_switch(S)], [], roll, still, [_switch(T)], roll, still,
                          [_switch(W)]], acts[:-1])
        self.assertEqual(("ListHandles", (("kind", "active"),)),
                         (acts[-1][0].seam_verb, acts[-1][0].seam_args))
        self.assertEqual(mlib.BGD_MEMBERS, st.phase)
        self.assertEqual((S, T), st.rolled_members)

    def test_the_dock_is_read_off_the_vessel_count_then_the_run_ends(self):
        st, _ = _walk(_setup_frames() + [_members(376.6), _f(400.0), _f(405.0, vessels=2),
                                         _f(405.1, vessels=2)])
        self.assertIsNone(st.dock_ut)
        st, _ = mlib.bgd_decide(st, _f(405.2, vessels=2))
        self.assertEqual(405.2, st.dock_ut)
        st, _ = mlib.bgd_decide(st, _f(410.3, vessels=2))
        self.assertTrue(st.done)
        self.assertIsNone(st.verdict)
        self.assertTrue(all(r.met for r in mlib.evaluate_bgd_assertions(
            [], st.params, st)))

    def test_an_unread_vessel_count_is_no_dock(self):
        st, _ = _walk(_setup_frames() + [_members(376.6)]
                      + [_f(380.0 + i, vessels=0) for i in range(5)])
        self.assertIsNone(st.dock_ut)
        self.assertFalse(st.done)

    def test_a_switch_is_sent_again_until_the_name_reads_back(self):
        st, acts = _walk([_f(370.0), _f(371.0), _f(372.0), _f(373.0)])
        self.assertEqual([[_switch(S)], [], [_switch(S)], []], acts)
        self.assertEqual(mlib.BGD_SWITCH, st.phase)


class NamedEndTests(unittest.TestCase):
    def test_a_dock_before_the_watcher_is_back_fails(self):
        st, _ = _walk(_setup_frames()[:5] + [_f(405.0 + i, T, vessels=2) for i in range(3)])
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict)
        self.assertIn("docked too early", st.loss_reason)

    def test_a_ship_missing_from_the_live_tree_fails(self):
        for bg in ("1", ""):
            st, _ = _walk(_setup_frames() + [_members(376.6, bg=bg)])
            self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict, bg)
            self.assertIn("did not take its ship in", st.loss_reason)

    def test_the_seam_answer_must_be_this_command_s_own(self):
        st, _ = _walk(_setup_frames() + [_members(376.6, tag="other")])
        self.assertEqual(mlib.BGD_MEMBERS, st.phase)
        st, _ = mlib.bgd_decide(st, _members(376.8, result="TIMEOUT"))
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict)
        self.assertIn("answered TIMEOUT", st.loss_reason)

    def test_a_wrong_handoff_fails_and_a_lost_vessel_fails(self):
        st, acts = _walk([_f(370.0 + i, S) for i in range(60)])
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict)
        self.assertIn("vessel=DKN Station (want DKN Watcher)", st.loss_reason)
        self.assertTrue(all(a == [] for a in acts))
        st, _ = _walk([_f(370.0), snap(ut=371.0, vessel_lost=True)])
        self.assertIn("vessel-lost", st.loss_reason)

    def test_a_switch_and_a_dock_that_never_come_flake(self):
        st, _ = _walk([_f(370.0), _f(381.0)])
        self.assertEqual((mlib.MISSION_FLAKE, mlib.BGD_SWITCH), (st.verdict, st.flake_phase))
        st, _ = _walk(_setup_frames() + [_members(376.6), _f(467.0)])
        self.assertEqual((mlib.MISSION_FLAKE, mlib.BGD_WAIT_DOCK),
                         (st.verdict, st.flake_phase))

    def test_inconsistent_params_are_refused(self):
        for extra in ({"watcherVesselName": ""}, {"memberVesselNames": S},
                      {"memberVesselNames": "%s|%s" % (S, W)},
                      {"memberVesselNames": "%s|%s" % (S, S)}, {"rollInput": 0.01}):
            with self.assertRaises(ValueError, msg=extra):
                mlib.bgd_params_from_dict(dict(PARAMS, **extra))


class ShellAndSpecTests(unittest.TestCase):
    def test_a_background_dock_is_mission_ok(self):
        control = FakeMissionControl(
            _setup_frames() + [_members(376.6)]
            + [_f(405.0 + i, vessels=2) for i in range(12)])
        code, result = run(dkn4_background_dock.SPEC, PARAMS, control)
        self.assertEqual(mlib.MISSION_OK, result["verdict"], result)
        self.assertEqual(0, code)
        self.assertTrue(all(a["met"] for a in result["assertions"]), result["assertions"])

    def test_no_state_fails_every_row(self):
        rows = mlib.evaluate_bgd_assertions([], mlib.bgd_params_from_dict(PARAMS), None)
        self.assertEqual(["bothShipsInTheFlight", "dockedWithNobodyFlyingThem"],
                         [r.name for r in rows])
        self.assertFalse(any(r.met for r in rows))

    def test_the_control_reads_name_and_vessel_count_at_1x(self):
        control = dkn4_background_dock.make_control()
        self.assertTrue(control._read_vessel_name)
        self.assertTrue(control._read_docking)
        self.assertFalse(dkn4_background_dock.SPEC.allow_rails_warp)

    def test_the_spec_s_params_validate_and_name_the_host_s_ships(self):
        import hlib
        with open(os.path.join(_HARNESS, "scenarios",
                               "DKN-4-two-background-ships-dock.toml"), "rb") as fh:
            spec = tomllib.load(fh)
        with open(os.path.join(_MISSIONS, "dkn4_background_dock.schema.toml"), "rb") as fh:
            schema = tomllib.load(fh)
        params = spec["driver"]["missionParams"]
        self.assertEqual([], hlib._validate_mission_params(params, schema))
        p = mlib.bgd_params_from_dict(params)
        with open(os.path.join(_HARNESS, spec["fixture"]["saveTemplate"],
                               "persistent.sfs"), encoding="utf-8") as fh:
            sfs = fh.read()
        for name in (p.watcher,) + p.members:
            self.assertIn("name = %s\n" % name, sfs.replace("\r\n", "\n"))


if __name__ == "__main__":
    unittest.main()
