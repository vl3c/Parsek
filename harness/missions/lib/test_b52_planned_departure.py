"""Unit tests for plannedNodeUt / plannedNodeProgradeMps / correctionHoldUt (the B5 machine
leaving on a node computed in advance) and the two lanes that fly them, TOF-1 and TOF-2.

    cd harness && python -m unittest discover -s missions/lib -q
"""

import os
import tomllib
import unittest

import mlib
from mlib import TelemetrySnapshot

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SLOW, FAST = "TOF-1-slow-duna-trip-record", "TOF-2-fast-jool-trip-record"
PARK = dict(body="Kerbin", situation="ORBITING", apoapsis=700000.0, periapsis=700000.0,
            eccentricity=0.0, altitude=700000.0, angular_velocity=0.001, node_count=0)
SUN = dict(body="Sun", situation="ORBITING", apoapsis=21.6e9, periapsis=13.3e9,
           eccentricity=0.23, altitude=15.0e9, angular_velocity=0.001, node_count=0)


def _params(lane, **over):
    with open(os.path.join(HARNESS_ROOT, "scenarios", lane + ".toml"), "rb") as fh:
        base = dict(tomllib.load(fh)["driver"]["missionParams"])
    base.update(over)
    return base


def _start(lane):
    """The committed lane from its first frame until it adds its node."""
    params = mlib.b5_params_from_dict(_params(lane))
    state, ut = mlib.b5_initial_state(params), params.planned_node_ut - 1790.0
    for _ in range(20):
        state, actions = mlib.b5_decide(state, TelemetrySnapshot(ut=ut, **PARK))
        ut += 0.5
        if any(a.kind == mlib.ACTION_ADD_MANEUVER_NODE for a in actions):
            return params, state, actions
    raise AssertionError("no node after 20 frames, phase %s" % state.phase)


class PlannedDepartureTests(unittest.TestCase):

    def test_both_lanes_add_their_own_node_and_target_the_planet(self):
        for lane, body in ((SLOW, "Duna"), (FAST, "Jool")):
            params, state, actions = _start(lane)
            self.assertEqual(mlib.B5_PLAN_TRANSFER, state.phase)
            self.assertEqual([mlib.ACTION_SET_TARGET_BODY, mlib.ACTION_ADD_MANEUVER_NODE],
                             [a.kind for a in actions][-2:])
            self.assertEqual(body, actions[-2].text)
            self.assertEqual((params.planned_node_ut, params.planned_node_dv),
                             (actions[-1].node_ut, actions[-1].value))

    def test_absent_keys_keep_mechjebs_plan(self):
        params = mlib.b5_params_from_dict({"interplanetaryTransfer": True})
        self.assertEqual(mlib.ACTION_MJ_PLAN_INTERPLANETARY_TRANSFER,
                         mlib._b5_transfer_plan_action(params).kind)
        self.assertEqual(0.0, params.correction_hold_ut)

    def test_a_node_that_could_not_be_flown_is_refused_at_load(self):
        for over in ({"plannedNodeProgradeMps": 0}, {"plannedNodeUt": 0},
                     {"startInOrbit": False}, {"interplanetaryTransfer": False},
                     {"correctionTriggerTimeToSoiSeconds": []}):
            with self.subTest(over=over), self.assertRaises(ValueError):
                mlib.b5_params_from_dict(_params(SLOW, **over))


class CorrectionHoldTests(unittest.TestCase):

    def _coast(self, lane, ut, **frame):
        """Four frames round the Sun from `ut`; returns the phase it ends in."""
        params = mlib.b5_params_from_dict(_params(lane))
        state = mlib.b5_initial_state(params)
        state = mlib._b5_enter(state, mlib.B5_COAST_TO_TARGET, ut, 0.0)
        for _ in range(4):
            state, _ = mlib.b5_decide(state, TelemetrySnapshot(ut=ut, **dict(SUN, **frame)))
            ut += 2.0
        return state.phase

    def test_a_trip_of_more_than_a_turn_waits_for_its_last_turn(self):
        hold = _params(SLOW)["correctionHoldUt"]
        self.assertEqual(mlib.B5_COAST_TO_TARGET, self._coast(SLOW, hold - 5000000.0))
        self.assertEqual(mlib.B5_PLAN_CORRECTION, self._coast(SLOW, hold))

    def test_a_meeting_that_is_seen_is_corrected_at_once(self):
        hold = _params(SLOW)["correctionHoldUt"]
        self.assertEqual(mlib.B5_PLAN_CORRECTION,
                         self._coast(SLOW, hold - 1000000.0, next_body="Duna",
                                     time_to_soi=12000000.0))

    def test_without_the_key_the_first_frames_correct(self):
        self.assertEqual(mlib.B5_PLAN_CORRECTION, self._coast(FAST, 34600000.0))


if __name__ == "__main__":
    unittest.main()
