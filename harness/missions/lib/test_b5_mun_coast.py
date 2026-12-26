"""Unit cells for mission `b5_mun_coast` (RACE-33): CS-5's machine, left on its way to the Mun.

NO krpc, NO KSP, NO network. Import path matches the sibling suites.
"""

import os
import sys
import tomllib
import unittest
from dataclasses import replace

_HERE = os.path.dirname(os.path.abspath(__file__))
_MISSIONS = os.path.dirname(_HERE)
_HARNESS = os.path.dirname(_MISSIONS)
for _path in (_MISSIONS, os.path.join(_HARNESS, "lib")):
    if _path not in sys.path:
        sys.path.insert(0, _path)

import b5_mun_coast  # noqa: E402
import b5_mun_flyby  # noqa: E402
import mlib  # noqa: E402
from mlib import Action  # noqa: E402
from test_b5_mun_flyby_return import PARAMS, _schema  # noqa: E402
from test_shells import snap  # noqa: E402

SPEC = os.path.join(_HARNESS, "scenarios", "RACE-33-flyby-outside-flight.toml")


def coasting(rounds_done=2, **changes):
    st = mlib.mfr_initial_state(mlib.mfr_params_from_dict(PARAMS))
    flight = replace(mlib._b5_enter(mlib._b5_enter(st.flight, mlib.B5_ORBIT, 100.0, None),
                                    mlib.B5_COAST_TO_TARGET, 5000.0, None),
                     correction_rounds_done=rounds_done, **changes)
    return replace(st, flight=flight, phase=flight.phase, phases_reached=flight.phases_reached)


ON_THE_WAY = dict(ut=5100.0, altitude=200000.0, body="Kerbin", next_body="Mun", time_to_soi=9000.0,
                  node_count=0, situation="ORBITING")


class LeaveTests(unittest.TestCase):
    def test_a_corrected_coast_into_the_mun_is_left(self):
        st, actions = b5_mun_coast.decide(coasting(), snap(**ON_THE_WAY))
        self.assertEqual((True, None, mlib.MUN_COAST_LEFT, []), (st.done, st.verdict, st.phase, actions))
        rows = b5_mun_coast.evaluate((), PARAMS, st)
        self.assertEqual([("reachedOrbit", True), ("coastLeadsToTarget", True)], [(r.name, r.met) for r in rows])
        self.assertEqual((st, []), b5_mun_coast.decide(st, snap(**ON_THE_WAY)))

    def test_a_running_warp_is_stopped(self):
        for changes, want in ((dict(warp_cmd=3), Action(mlib.ACTION_SET_RAILS_WARP, 0.0)),
                              (dict(), Action(mlib.ACTION_CANCEL_WARP))):
            frame = snap(**(ON_THE_WAY if changes else dict(ON_THE_WAY, warping_to=9000.0)))
            st, actions = b5_mun_coast.decide(coasting(**changes), frame)
            self.assertTrue(st.done)
            self.assertEqual([want], actions)

    def test_anything_else_flies_on_as_cs5_does(self):
        for what, start, frame in (
                ("a round is owed", coasting(rounds_done=1), ON_THE_WAY),
                ("a burn is planned", coasting(), dict(ON_THE_WAY, node_count=1)),
                ("no reading of the nodes", coasting(), dict(ON_THE_WAY, node_count=-1)),
                ("no encounter", coasting(), dict(ON_THE_WAY, next_body="", time_to_soi=float("nan"))),
                ("out of Kerbin's SOI next", coasting(), dict(ON_THE_WAY, next_body="Sun"))):
            with self.subTest(what=what):
                got = b5_mun_coast.decide(start, snap(**frame))
                self.assertEqual(repr(mlib.mfr_decide(start, snap(**frame))), repr(got))   # NaN is not NaN
                self.assertNotEqual(mlib.MUN_COAST_LEFT, got[0].phase)

    def test_a_craft_that_is_there_already_fails_the_mission(self):
        st, _ = b5_mun_coast.decide(coasting(rounds_done=1), snap(**dict(ON_THE_WAY, body="Mun", next_body="Kerbin")))
        self.assertEqual((True, mlib.MISSION_ASSERT_FAIL), (st.done, st.verdict))
        self.assertIn("in the SOI of Mun before", st.loss_reason)
        self.assertFalse(b5_mun_coast.evaluate((), PARAMS, st)[1].met)


class ShellAndSpecTests(unittest.TestCase):
    def test_the_control_and_the_policy_are_b5s(self):
        mine, b5 = vars(b5_mun_coast.make_control()), vars(b5_mun_flyby.make_control())
        self.assertEqual([], [k for k, v in b5.items() if isinstance(v, (bool, int, float, str, type(None)))
                              and mine[k] != v and k != "_client_name"])
        self.assertEqual(("b5_mun_coast", True, 4.0, 0), (b5_mun_coast.SPEC.name, b5_mun_coast.SPEC.allow_rails_warp,
                                                         b5_mun_coast.SPEC.max_physics_warp, b5_mun_coast.SPEC.settle_frames))

    def test_the_schema_is_cs5s(self):
        self.assertEqual(_schema("b5_mun_flyby_return"), _schema("b5_mun_coast"))

    def test_the_handoff_is_disclosed(self):
        self.assertIn("munPassage", mlib.handoff_ok_reason("b5_mun_coast", "ok"))
        self.assertEqual(mlib.MUN_COAST_LEFT, mlib.MISSION_HANDOFF_CONTRACTS["b5_mun_coast"]["terminal"])

    def test_the_lane_flies_cs5s_ship_with_cs5s_params_but_one_correction(self):
        import hlib
        with open(SPEC, "rb") as fh:
            spec = tomllib.load(fh)
        with open(os.path.join(_HARNESS, "scenarios", "CS-5-career-mun-flyby.toml"), "rb") as fh:
            cs5 = tomllib.load(fh)
        params = spec["driver"]["missionParams"]
        self.assertEqual(dict(cs5["driver"]["missionParams"], correctionTriggerAltsMeters=[0]), params)
        self.assertEqual([], hlib._validate_mission_params(params, _schema("b5_mun_coast")))
        self.assertEqual(1, len(mlib.mfr_params_from_dict(params).flyby.correction_trigger_alts))
        self.assertEqual(cs5["fixture"]["saveTemplate"], spec["fixture"]["saveTemplate"])


if __name__ == "__main__":
    unittest.main()
