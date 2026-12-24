"""The lunar return machines' node-wait hold (mlib ``_return_node_hold_begin`` /
``_return_node_hold_step``, spec key ``returnNodeWaitWarpPhases``): the b5 machine's
rails hold in front of MechJeb's executor, for the burns CS-6c and CS-7 idled about
600 s at 1x on (LOWER-BURN-PE, LOWER-BURN-AP, DEPART-BURN).

NO krpc, NO KSP, NO network.
"""

import dataclasses
import os
import sys
import tomllib
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
_HARNESS = os.path.dirname(os.path.dirname(_HERE))
if os.path.join(_HARNESS, "lib") not in sys.path:
    sys.path.insert(0, os.path.join(_HARNESS, "lib"))

import mlib                        # noqa: E402
from test_shells import snap       # noqa: E402
import test_b11_mun_orbit_return as t11    # noqa: E402
import test_b11_mun_science_return as t6c  # noqa: E402
import test_b13_mun_landing_return as t13  # noqa: E402

KEY = "returnNodeWaitWarpPhases"
NODE_UT = 53000.0
# dv 280 m/s, 60 kN, 4 t: half burn 9.333 s.
HALF = 280.0 * 4000.0 / (2.0 * 60000.0)
TARGET = NODE_UT - HALF - mlib.NODE_WAIT_ORIENT_LEAD_SECONDS


def _frame(ut, **over):
    fields = dict(ut=ut, body="Mun", situation="ORBITING", altitude=140_000.0,
                  apoapsis=145_000.0, periapsis=140_000.0, eccentricity=0.01,
                  node_count=1, node_ut=NODE_UT, node_dv=280.0, available_thrust=60_000.0,
                  vessel_mass=4_000.0, atmosphere_depth=0.0, node_executor_enabled=0,
                  electric_charge=40.0, liquid_fuel=200.0)
    fields.update(over)
    return snap(**fields)


def _kinds(actions):
    return [a.kind for a in actions]


def _depart(module, decide, phases=("DEPART-BURN",)):
    """(state in DEPART-PLAN with the node due, decide) for one of the machines."""
    params = module._params(**{KEY: list(phases)})
    fields = dict(depart_plan_attempts=1, depart_last_plan_ut=50000.0)
    if module is t11:
        return module._at(mlib.MOR_DEPART_PLAN, params, phase_entry_ut=50000.0, **fields)
    return module._at(mlib.MOR_DEPART, mlib.MOR_DEPART_PLAN, params, **fields)


MACHINES = ((t11, mlib.mor_decide), (t13, mlib.mlr_decide), (t6c, mlib.msc_decide))


def _lower(leg, phases=("LOWER-BURN-PE", "LOWER-BURN-AP")):
    params = t6c._params(**{KEY: list(phases)})
    phase = mlib.MSC_LOWER_PLAN_PE if leg == "PE" else mlib.MSC_LOWER_PLAN_AP
    return t6c._at(mlib.MSC_LOWER, phase, params, lower_plan_attempts=1,
                   lower_node_ut=NODE_UT, lower_node_dv=280.0)


def _enter(state, decide, **over):
    return decide(state, _frame(50010.0, **over))


class HoldTests(unittest.TestCase):

    def _all_held(self):
        for module, decide in MACHINES:
            yield module.__name__, decide, _depart(module, decide)
        for leg in ("PE", "AP"):
            yield "lower " + leg, mlib.msc_decide, _lower(leg)

    def test_every_named_burn_warps_before_the_executor_is_engaged(self):
        for name, decide, state in self._all_held():
            with self.subTest(name):
                st, a = _enter(state, decide)
                self.assertEqual([mlib.ACTION_WARP_TO_UT], _kinds(a))
                self.assertAlmostEqual(TARGET, a[0].value, places=6)
                self.assertIn("node-wait: nodeUt=53000.0", a[0].text)
                self.assertEqual(st.node_hold_ut, st.warp_to_cmd)

    def test_without_the_key_the_hand_off_is_the_old_action(self):
        for module, decide in MACHINES:
            st, a = _enter(_depart(module, decide, ()), decide)
            self.assertEqual([mlib.Action(mlib.ACTION_MJ_EXECUTE_NODES)], a)
            self.assertIsNone(st.node_hold_ut)
        for leg in ("PE", "AP"):
            _st, a = _enter(_lower(leg, ()), mlib.msc_decide)
            self.assertEqual([mlib.Action(mlib.ACTION_MJ_EXECUTE_NODES)], a)

    def test_only_the_named_phase_is_held(self):
        # CS-6c: the departure settles in 15 s there, so its hand-off is untouched.
        st = _depart(t6c, mlib.msc_decide, ("LOWER-BURN-PE", "LOWER-BURN-AP"))
        _st, a = _enter(st, mlib.msc_decide)
        self.assertEqual([mlib.Action(mlib.ACTION_MJ_EXECUTE_NODES)], a)
        _st, a = _enter(_lower("AP", ("LOWER-BURN-PE",)), mlib.msc_decide)
        self.assertEqual([mlib.Action(mlib.ACTION_MJ_EXECUTE_NODES)], a)

    def test_the_hold_owns_the_frame_and_releases_at_the_lead(self):
        for name, decide, state in self._all_held():
            with self.subTest(name):
                st, _ = _enter(state, decide)
                # The executor reads disabled for longer than the supervision allows.
                for i in range(2 * mlib.MOR_EXEC_DOWN_FRAMES * mlib.MOR_EXEC_REISSUE_LIMIT):
                    st, a = decide(st, _frame(50020.0 + i, warping_to=TARGET,
                                              warp_mode="RAILS", warp_rate=100.0))
                    self.assertEqual([], a)
                st, a = decide(st, _frame(
                    TARGET - mlib.NODE_WAIT_ARRIVAL_TOLERANCE_SECONDS - 0.5,
                    warping_to=TARGET))
                self.assertEqual([], a)
                st, a = decide(st, _frame(
                    TARGET - mlib.NODE_WAIT_ARRIVAL_TOLERANCE_SECONDS, warping_to=TARGET))
                self.assertEqual([mlib.ACTION_CANCEL_WARP, mlib.ACTION_MJ_EXECUTE_NODES],
                                 _kinds(a))
                self.assertIsNone(st.node_hold_ut)
                self.assertIsNone(st.warp_to_cmd)
                self.assertFalse(st.done)
                # Supervision is back: a dead executor is re-issued.
                issued = 0
                for i in range(mlib.MOR_EXEC_DOWN_FRAMES):
                    st, a = decide(st, _frame(TARGET + i))
                    issued += _kinds(a).count(mlib.ACTION_MJ_EXECUTE_NODES)
                self.assertEqual(1, issued)

    def test_a_warp_that_never_takes_falls_back_to_the_executor(self):
        for name, decide, state in self._all_held():
            with self.subTest(name):
                st, first = _enter(state, decide)
                kinds = _kinds(first)
                for i in range(mlib.MOR_COAST_STALL_FRAMES * mlib.MOR_COAST_REISSUE_LIMIT):
                    st, a = decide(st, _frame(50020.0 + i))
                    kinds += _kinds(a)
                self.assertEqual([mlib.ACTION_WARP_TO_UT] * mlib.MOR_COAST_REISSUE_LIMIT
                                 + [mlib.ACTION_MJ_EXECUTE_NODES], kinds)
                self.assertIsNone(st.node_hold_ut)

    def test_a_vanished_node_releases_without_a_hand_off(self):
        for name, decide, state in self._all_held():
            with self.subTest(name):
                st, _ = _enter(state, decide)
                st, a = decide(st, _frame(50100.0, node_count=0, warping_to=TARGET))
                self.assertEqual([mlib.ACTION_CANCEL_WARP], _kinds(a))
                self.assertIsNone(st.node_hold_ut)

    def test_a_loss_during_the_hold_drops_the_warp(self):
        for name, decide, state in self._all_held():
            with self.subTest(name):
                st, _ = _enter(state, decide)
                st, a = decide(st, _frame(50100.0, vessel_lost=True, warping_to=TARGET))
                self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict)
                self.assertEqual([mlib.ACTION_CANCEL_WARP], _kinds(a))
                self.assertIsNone(st.warp_to_cmd)


class DeclineTests(unittest.TestCase):

    def test_each_refusal_is_named_and_hands_straight_off(self):
        for over, why in (
                (dict(node_executor_enabled=1), "executor not observed idle (nodeExec=1)"),
                (dict(node_executor_enabled=-1), "executor not observed idle (nodeExec=-1)"),
                (dict(altitude=6_000.0, periapsis=4_000.0), "rails-illegal"),
                (dict(vessel_mass=float("nan")), "burn time unknown"),
                (dict(atmosphere_depth=float("nan")), "atmosphere depth unread"),
                (dict(node_ut=50010.0 + HALF + 150.0), "warp window")):
            for module, decide in MACHINES:
                with self.subTest(why, machine=module.__name__):
                    st, a = _enter(_depart(module, decide), decide, **over)
                    self.assertEqual([mlib.ACTION_MJ_EXECUTE_NODES], _kinds(a))
                    self.assertIn("node-wait declined: ", a[0].text)
                    self.assertIn(why, a[0].text)
                    self.assertIsNone(st.node_hold_ut)

    def test_an_unknown_phase_name_is_refused(self):
        for module in (t11, t13):
            with self.assertRaises(ValueError):
                module._params(**{KEY: ["LOWER-BURN-PE"]})
        with self.assertRaises(ValueError):
            t6c._params(**{KEY: ["DEPART"]})


class ArmedLaneTests(unittest.TestCase):

    def test_the_armed_lanes(self):
        scen = os.path.join(_HARNESS, "scenarios")
        armed = {}
        for name in sorted(os.listdir(scen)):
            # RCA-k and RCB-k are written from these lanes and carry their parameters.
            if name.endswith(".toml") and not name.startswith(("RCA-", "RCB-")):
                with open(os.path.join(scen, name), "rb") as fh:
                    mp = tomllib.load(fh).get("driver", {}).get("missionParams", {})
                if KEY in mp:
                    armed[name] = mp[KEY]
        self.assertEqual({
            "CS-6c-career-mun-science.toml": ["LOWER-BURN-PE", "LOWER-BURN-AP"],
            "CS-7-career-mun-landing.toml": ["DEPART-BURN"]}, armed)

    def test_every_composer_state_carries_the_hold_fields(self):
        for cls in (mlib.MorState, mlib.MlrState, mlib.MscState):
            names = {f.name for f in dataclasses.fields(cls)}
            self.assertLessEqual({"node_hold_ut", "node_hold_issues",
                                  "node_hold_stall_frames", "warp_to_cmd"}, names)


if __name__ == "__main__":
    unittest.main()
