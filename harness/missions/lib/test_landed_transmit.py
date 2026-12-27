"""Unit cells for mission `landed_transmit` (CS-8: science sent from a ship long at rest).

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
import landed_transmit             # noqa: E402
from mlib import Action            # noqa: E402
from test_shells import FakeMissionControl, run, snap  # noqa: E402

PARAMS = {"transmitMinScienceGain": 0.75}
SEND = [Action(mlib.ACTION_TRANSMIT_SCIENCE, 1.0)]


def _f(ut, science=20.17, data=1, situation="LANDED", **kw):
    return snap(ut=ut, situation=situation, science_data_count=data, career_science=science, **kw)


def _walk(frames, params=None):
    st = mlib.ltx_initial_state(mlib.ltx_params_from_dict(params or PARAMS))
    out = []
    for frame in frames:
        st, actions = mlib.ltx_decide(st, frame)
        out.append(actions)
    return st, out


class WalkTests(unittest.TestCase):
    def test_a_landed_ship_with_data_sends_once_and_ends_on_the_credit(self):
        st, acts = _walk([_f(100.0), _f(100.5), _f(101.0), _f(104.0, 21.67, 0),
                          _f(104.5, 21.67, 0)])
        self.assertEqual([[], SEND, [], [], []], acts)
        self.assertTrue(st.done)
        self.assertIsNone(st.verdict)
        self.assertEqual((100.5, 104.5), (st.sent_ut, st.credited_ut))

    def test_nothing_is_sent_in_flight_without_data_or_with_an_unread_pool(self):
        for frame in (dict(situation="FLYING"), dict(data=0), dict(data=-1),
                      dict(science=float("nan"))):
            with self.subTest(frame=frame):
                st, acts = _walk([_f(100.0 + i, **frame) for i in range(32)])
                self.assertEqual([], [a for a in acts if a])
                self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict)
                self.assertIn("never ready to transmit", st.loss_reason)

    def test_a_send_that_credits_nothing_is_retried_then_an_assert_fail(self):
        st, acts = _walk([_f(100.0 + i) for i in range(100)])
        self.assertEqual(mlib.LTX_RESEND_LIMIT, len([a for a in acts if a]))
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict)
        self.assertIn("transmit-credited-no-science", st.loss_reason)

    def test_a_rise_under_the_floor_is_no_credit(self):
        st, _ = _walk([_f(100.0), _f(100.5), _f(101.0, 20.5), _f(101.5, 20.5)])
        self.assertFalse(st.done)

    def test_a_lost_ship_is_an_assert_fail(self):
        st, _ = _walk([_f(100.0), _f(100.5, vessel_lost=True)])
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict)

    def test_bad_params_are_refused(self):
        for bad in ({"transmitMinScienceGain": 0.0}, {"transmitMaxExperiments": 0}):
            with self.assertRaises(ValueError):
                mlib.ltx_params_from_dict(bad)


class ShellTests(unittest.TestCase):
    def test_a_landed_transmission_is_mission_ok(self):
        control = FakeMissionControl([_f(100.0), _f(100.5)]
                                     + [_f(104.0 + i, 21.67, 0) for i in range(6)])
        code, result = run(landed_transmit.SPEC, PARAMS, control)
        self.assertEqual(mlib.MISSION_OK, result["verdict"], result)
        self.assertEqual(0, code)

    def test_no_state_fails_the_row(self):
        rows = mlib.evaluate_ltx_assertions([], mlib.ltx_params_from_dict(PARAMS), None)
        self.assertEqual([("landedShipTransmitted", False)], [(r.name, r.met) for r in rows])

    def test_the_control_reads_the_science_channels(self):
        control = landed_transmit.make_control()
        self.assertTrue(control._read_science)
        self.assertTrue(control._tolerate_unreadable_nodes)

    def test_the_lane_s_params_validate(self):
        import hlib
        with open(os.path.join(_HARNESS, "scenarios",
                               "CS-8-science-after-the-landing-rest.toml"), "rb") as fh:
            spec = tomllib.load(fh)
        with open(os.path.join(_MISSIONS, "landed_transmit.schema.toml"), "rb") as fh:
            schema = tomllib.load(fh)
        params = spec["driver"]["missionParams"]
        self.assertEqual([], hlib._validate_mission_params(params, schema))
        self.assertEqual(1, mlib.ltx_params_from_dict(params).max_experiments)


if __name__ == "__main__":
    unittest.main()
