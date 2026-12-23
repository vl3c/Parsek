"""Unit cells for mission `b49g_moon_ground_planet` and its composed machine (mlib
`mkg_*`): the lane B49G (plan docs/dev/plans/plan-reaim-moon-launch.md section 11, "a
flight from Minmus's ground").

  1. THE PARAMS: the committed spec loads, carries B14's landing and B49's flight value for
     value, and every inconsistent flight is refused by name.
  2. THE GROUND: jump, settle, tilt, recording start, each give-up by name.
  3. THE COAST: one warp, the unbroken revolutions, drops out of warp early and late.
  4. THE WHOLE FLIGHT, closed loop, on B49's patched-conic world with a landing, a jump, a
     climb and a frame-by-frame warp in front.
  5. THE ROWS, the shell, the schema, and the spec's steps and log pins against lines in the
     form the mod writes them.

NO krpc, NO KSP, NO network. ASCII only.
"""

import dataclasses
import math
import os
import re
import sys
import tomllib
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
_MISSIONS = os.path.dirname(_HERE)                       # harness/missions
_HARNESS = os.path.dirname(_MISSIONS)                    # harness/
for _p in (_HERE, _MISSIONS, os.path.join(_HARNESS, "lib")):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import mlib                        # noqa: E402
import b14_minmus_landing          # noqa: E402
import b49g_moon_ground_planet     # noqa: E402
import test_b49_moon_kerbin_planet as b49  # noqa: E402
from test_shells import run, snap  # noqa: E402

B49G = "B49G-minmus-ground-duna-transfer"
JUMP = 5_280_000.0
COAST_END = 5_289_250.0
MU, RADIUS, _SOI = mlib._body_gravity("Minmus")


def _raw():
    return b49._raw(B49G)


def _params(**over):
    return mlib.mkg_params_from_dict(dict(_raw(), **over))


def _source(*parts):
    with open(os.path.join(os.path.dirname(_HARNESS), "Source", "Parsek", *parts),
              encoding="utf-8-sig") as fh:
        return fh.read()


def _kinds(actions):
    return [a.kind for a in actions]


def _seam(actions):
    return [(a.seam_verb, a.seam_args) for a in actions
            if a.kind == mlib.ACTION_PARSEK_SEAM_COMMAND]


# --------------------------------------------------------------------------------
# 1. THE PARAMS
# --------------------------------------------------------------------------------
class ParamTests(unittest.TestCase):

    def test_the_spec_loads(self):
        p = _params()
        self.assertEqual(("Minmus", "Kerbin"), (p.orbit.target_body, p.orbit.home_body))
        self.assertTrue(p.orbit.landing_enabled)
        self.assertEqual((JUMP, COAST_END), (p.jump_ut, p.coast_end_ut))
        self.assertEqual(2, p.autostage_limit)

    def test_the_landing_is_b14s(self):
        b14 = b49._spec("B14-minmus-landing")["driver"]["missionParams"]
        mine = _raw()
        keys = [k for k in b14 if k.startswith(("landing", "landed", "descent"))
                and k != "landingEnabled"] + ["parkMaxAngularVelocityRadPerSec"]
        self.assertGreater(len(keys), 12)
        for key in keys:
            self.assertEqual(b14[key], mine[key], key)

    def test_the_flight_after_the_coast_is_b49s(self):
        ours, theirs = _raw(), b49._raw(b49.B49)
        self.assertEqual(theirs["legs"], ours["legs"])
        for key, value in theirs.items():
            if key not in ("legs", "departNodeUtMin", "departNodeUtMax", "departParkMaxEccentricity"):
                self.assertEqual(value, ours[key], key)
        # The climb ends at 45.7 x 30.2 km; MechJeb's return planner refuses only above e 0.2.
        climbed = (45734.9 - 30247.5) / (45734.9 + 30247.5 + 2 * 60000.0)
        self.assertTrue(climbed < ours["departParkMaxEccentricity"] < 0.2)

    def test_the_burn_is_half_a_park_orbit_after_the_coast(self):
        p = _params()
        period = 2.0 * math.pi * math.sqrt((RADIUS + 38_000.0) ** 3 / MU)
        self.assertAlmostEqual(4590.0, period, delta=60.0)
        burn = _lane()["burn"]
        self.assertLess(p.flight.depart_node_ut_min, burn)
        self.assertGreater(p.flight.depart_node_ut_max, burn)
        # The next burn point after the coast is the wanted one, not the one after it.
        self.assertLess(burn - period, p.coast_end_ut)
        # One park orbit either side is another flight, and is refused.
        self.assertGreater(p.flight.depart_node_ut_min, burn - period)
        self.assertLess(p.flight.depart_node_ut_max, burn + period)

    def _refused(self, needle, **over):
        with self.assertRaises(ValueError) as cm:
            _params(**over)
        self.assertIn(needle, str(cm.exception))

    def test_inconsistent_flights_are_refused(self):
        self._refused("groundJumpUt", groundJumpUt=0)
        self._refused("groundJumpUt", groundJumpUt=COAST_END + 1)
        self._refused("departNodeUtMax", parkCoastEndUt=5_293_300)
        self._refused("one whole revolution", parkCoastMinRevolutions=0.9)
        self._refused("one whole revolution", parkCoastRevolutions=1.0)
        self._refused("inside the gate", ascentAltitudeMeters=150_000)
        self._refused("inside the gate", ascentMinPeriapsisMeters=5_000)
        self._refused("groundMaxTiltDeg", groundMaxTiltDeg=0)
        self._refused("positive", groundSettleFrames=0)
        self._refused("one leg", legs=b49._raw(b49.B49K)["legs"])


# --------------------------------------------------------------------------------
# 2. THE GROUND
# --------------------------------------------------------------------------------
STANDING = dict(body="Minmus", situation="LANDED", altitude=60.0, vertical_speed=0.0,
                horizontal_speed=0.01, angular_velocity=0.0005, surface_pitch=88.0,
                liquid_fuel=500.0)


def _at(block, **over):
    st = mlib.mkg_initial_state(_params())
    return dataclasses.replace(st, **dict(dict(block=block, phase=block), **over))


def _drive(state, frames):
    out = []
    for frame in frames:
        state, actions = mlib.mkg_decide(state, frame)
        out.append(actions)
    return state, out


def _settled_landing(ut=278_590.0):
    """LAND one frame before B5's settled dwell ends."""
    p = _params()
    landing = dataclasses.replace(
        mlib.b5_initial_state(p.orbit), phase=mlib.B5_LANDED_SETTLE, phase_entry_ut=ut,
        phases_reached=(mlib.B5_DESCENT, mlib.B5_LANDED_SETTLE), landed_body="Minmus",
        landed_situation="LANDED")
    return _at(mlib.MKG_LAND, phase=mlib.B5_LANDED_SETTLE, landing=landing, phase_entry_ut=ut)


class GroundTests(unittest.TestCase):

    def test_the_door_starts_b14s_descent(self):
        st, out = _drive(mlib.mkg_initial_state(_params()),
                         [snap(ut=277_205.0 + i, altitude=38_400.0, **b49.PARK)
                          for i in range(3)])
        self.assertEqual((mlib.MKG_LAND, mlib.B5_DESCENT), (st.block, st.phase))
        self.assertIn(mlib.ACTION_MJ_LAND_UNTARGETED, _kinds(out[-1]))
        self.assertEqual([[], []], out[:2])
        self.assertIs(st.landing, mlib.frozen_detector_holder(st))

    def test_a_host_off_the_gate_is_an_assert_fail(self):
        st, _ = _drive(mlib.mkg_initial_state(_params()),
                       [snap(ut=100.0 + 60 * i, **dict(b49.PARK, body="Mun"))
                        for i in range(4)])
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict)

    def _leave_the_dwell(self, ut=278_590.0, **over):
        return _drive(_settled_landing(ut), [snap(ut=ut + 31.0 + i, **dict(STANDING, **over))
                                             for i in range(3)])

    def test_the_settled_dwell_jumps_the_clock_and_commits_nothing(self):
        st, out = self._leave_the_dwell()
        self.assertEqual(mlib.MKG_JUMP, st.phase)
        self.assertEqual([("TimeJump", (("ut", "5280000.000"),))], _seam(out[-1]))
        for actions in out:
            self.assertNotIn(mlib.ACTION_PARSEK_COMMIT_TREE, _kinds(actions))

    def test_a_tipped_ship_ends_before_the_jump(self):
        st, out = self._leave_the_dwell(surface_pitch=20.0)
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertIn(mlib.MLR_LANDER_TIPPED, st.flake_reason)
        self.assertEqual([], _seam(out[-1]))

    def test_a_clock_past_the_jump_is_named(self):
        st, out = self._leave_the_dwell(ut=JUMP + 5.0)
        self.assertIn(mlib.MKG_JUMP_NOT_FORWARD_GIVEUP, st.flake_reason)
        self.assertEqual([], _seam(out[-1]))

    def test_the_landings_own_give_up_is_carried(self):
        st = _settled_landing()
        st, _ = mlib.mkg_decide(st, snap(ut=279_300.0, **dict(STANDING, horizontal_speed=2.0)))
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertIn(mlib.LANDING_GIVEUP_NEVER_STABLE, st.flake_reason)
        self.assertEqual(mlib.B5_LANDED_SETTLE, st.flake_phase)

    def _jumped(self, result, ut, payload=()):
        return mlib.mkg_decide(_at(mlib.MKG_JUMP), snap(
            ut=ut, seam_command_tag=mlib.MKG_TAG_JUMP, seam_command_result=result,
            seam_command_payload=payload, **STANDING))[0]

    def test_the_jump_needs_the_answer_and_the_clock(self):
        self.assertEqual(mlib.MKG_STAND, self._jumped("OK", JUMP + 0.3).phase)
        self.assertEqual(mlib.MKG_JUMP, self._jumped("OK", 278_700.0).phase)
        self.assertEqual(mlib.MKG_JUMP, self._jumped("", JUMP + 0.3).phase)
        refused = self._jumped("ERROR", 278_700.0, (("msg", "not%20now"),))
        self.assertIn(mlib.MKG_JUMP_GIVEUP, refused.flake_reason)
        self.assertIn("not now", refused.flake_reason)

    def test_another_commands_answer_is_never_the_jumps(self):
        st, _ = mlib.mkg_decide(_at(mlib.MKG_JUMP), snap(
            ut=JUMP + 1.0, seam_command_tag="other", seam_command_result="OK", **STANDING))
        self.assertEqual(mlib.MKG_JUMP, st.phase)

    def test_a_jump_that_never_arrives_is_named(self):
        st, _ = _drive(_at(mlib.MKG_JUMP), [
            snap(ut=278_700.0 + i, seam_command_tag=mlib.MKG_TAG_JUMP,
                 seam_command_result="OK", **STANDING) for i in range(mlib.MKG_SEAM_FRAMES)])
        self.assertIn(mlib.MKG_JUMP_SHORT_GIVEUP, st.flake_reason)

    def _stood(self, frames, **over):
        return _drive(_at(mlib.MKG_STAND, phase_entry_ut=JUMP),
                      [snap(ut=JUMP + i, **dict(STANDING, **over)) for i in frames])

    def test_the_recording_starts_only_on_a_settled_upright_ship(self):
        st, out = self._stood(range(5))
        self.assertEqual(mlib.MKG_RECORD, st.phase)
        self.assertEqual([[]] * 4, out[:4])
        self.assertEqual([("StartRecording", ())], _seam(out[-1]))
        self.assertAlmostEqual(2.0, st.stood_tilt)
        self.assertIn(mlib.MLR_LANDER_TIPPED,
                      self._stood(range(5), surface_pitch=55.0)[0].flake_reason)

    def test_a_bounce_after_the_jump_gets_its_time_and_no_more(self):
        for over in (dict(situation="FLYING"), dict(horizontal_speed=1.0),
                     dict(angular_velocity=0.2), dict(surface_pitch=float("nan"))):
            with self.subTest(over):
                st, out = self._stood(range(0, 300, 10), **over)
                self.assertEqual(mlib.MKG_STAND, st.phase)
                self.assertFalse(any(out))
                st, _ = mlib.mkg_decide(st, snap(ut=JUMP + 301.0, **dict(STANDING, **over)))
                self.assertIn(mlib.MKG_UNSETTLED_GIVEUP, st.flake_reason)

    def _record(self, result, uts, **over):
        return _drive(_at(mlib.MKG_RECORD, phase_entry_ut=JUMP), [
            snap(ut=JUMP + t, seam_command_tag=mlib.MKG_TAG_RECORD,
                 seam_command_result=result, **dict(STANDING, **over)) for t in uts])

    def test_the_ship_stands_recorded_before_it_climbs(self):
        st, out = self._record("OK", (0.0, 5.0, 14.0))
        self.assertEqual(mlib.MKG_RECORD, st.phase)
        self.assertFalse(any(out))
        st, actions = mlib.mkg_decide(st, snap(ut=JUMP + 15.0, **STANDING))
        self.assertEqual((mlib.MKG_ASCENT, mlib.MLR_ASCENT), (st.block, st.phase))
        # mlr's own engage, with the autostage limit after the rebind.
        self.assertEqual(mlib.mlr_ascent_actions(st.params), actions)
        self.assertEqual([mlib.ACTION_MJ_REBIND_ASCENT, mlib.ACTION_MJ_SET_AUTOSTAGE_LIMIT,
                          mlib.ACTION_MJ_SET_TARGET_APOAPSIS, mlib.ACTION_MJ_ENGAGE_ASCENT],
                         _kinds(actions))
        self.assertEqual([2.0, 38_000.0], [a.value for a in actions[1:3]])

    def test_a_refused_or_silent_recorder_is_named(self):
        for result in ("ERROR", "TIMEOUT"):
            self.assertIn(mlib.MKG_RECORD_GIVEUP, self._record(result, (0.0,))[0].flake_reason)
        st, _ = self._record("", range(mlib.MKG_SEAM_FRAMES))
        self.assertIn(mlib.MKG_RECORD_GIVEUP, st.flake_reason)

    def test_leaving_the_ground_early_is_named(self):
        st, _ = self._record("OK", (0.0, 1.0), situation="SUB_ORBITAL")
        self.assertIn(mlib.MKG_LEFT_GROUND_GIVEUP, st.flake_reason)

    def test_a_lost_vessel_ends_every_block(self):
        for block in mlib.MKG_BLOCKS:
            phase = {mlib.MKG_LAND: mlib.B5_DESCENT}.get(block, block)
            st = _at(block, phase=phase, coast_target_ut=COAST_END, coast_period=4600.0)
            if block == mlib.MKG_LAND:
                st = dataclasses.replace(st, landing=dataclasses.replace(
                    st.landing, phase=mlib.B5_DESCENT))
            st, _ = mlib.mkg_decide(st, snap(ut=1.0, vessel_lost=True))
            self.assertTrue(st.done, block)
            self.assertIsNotNone(st.verdict, block)
            again, actions = mlib.mkg_decide(st, snap(ut=2.0))
            self.assertIs(st, again)
            self.assertEqual([], actions)


# --------------------------------------------------------------------------------
# 3. THE COAST
# --------------------------------------------------------------------------------
class CoastTests(unittest.TestCase):

    ORBIT = dict(body="Minmus", situation="ORBITING", apoapsis=38_300.0, periapsis=37_900.0,
                 eccentricity=0.002)

    def _coasting(self, ut=5_280_560.0):
        return _drive(_at(mlib.MKG_PARK, phase_entry_ut=ut),
                      [snap(ut=ut + i, **self.ORBIT) for i in range(3)])

    def _on(self, ut, rails=True, **over):
        return snap(ut=ut, warp_mode=mlib.WARP_RAILS if rails else mlib.WARP_NONE,
                    warp_rate=1000.0 if rails else 1.0,
                    warping_to=COAST_END if rails else float("nan"),
                    **dict(self.ORBIT, **over))

    def test_one_warp_to_the_fixed_end(self):
        st, out = self._coasting()
        self.assertEqual(mlib.MKG_COAST, st.phase)
        self.assertEqual([(mlib.ACTION_WARP_TO_UT, COAST_END)],
                         [(a.kind, a.value) for a in out[-1]])
        self.assertAlmostEqual(4600.0, st.coast_period, delta=60.0)
        self.assertEqual(COAST_END, st.warp_to_cmd)
        self.assertGreater((COAST_END - 5_280_560.0) / st.coast_period, 1.8)

    def test_a_late_climb_still_gets_its_revolutions(self):
        late = COAST_END - 2_000.0
        st, _ = self._coasting(ut=late)
        self.assertAlmostEqual(late + 2.0 + 1.3 * st.coast_period, st.coast_target_ut, delta=0.1)

    def test_an_orbit_off_the_gate_is_not_coasted(self):
        st = _at(mlib.MKG_PARK, phase_entry_ut=5_280_560.0)
        for i in range(4):
            st, actions = mlib.mkg_decide(st, snap(
                ut=5_280_560.0 + 60 * i, **dict(self.ORBIT, periapsis=9_000.0)))
            self.assertEqual([], actions)
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict)

    def _whole(self, drops=()):
        """The coast at 100 s a frame, at 1x on the frames nearest ``drops``, to its end."""
        st, _ = self._coasting()
        issued = 0
        ut = 5_280_570.0
        while not st.done and st.block == mlib.MKG_COAST and ut < COAST_END + 200.0:
            rails = not any(abs(ut - d) < 50.0 for d in drops) and ut < COAST_END - 6.0
            st, actions = mlib.mkg_decide(st, self._on(min(ut, COAST_END - 2.0), rails))
            issued += _kinds(actions).count(mlib.ACTION_WARP_TO_UT)
            ut += 100.0
        return st, issued

    def test_an_unbroken_coast_hands_over_to_b49(self):
        st, issued = self._whole()
        self.assertEqual((mlib.MKG_FLIGHT, mlib.MKP_GATE), (st.block, st.phase))
        self.assertEqual(0, issued)
        self.assertGreater(mlib.mkg_rails_revolutions(st), 1.8)
        self.assertEqual(0, st.coast_breaks)

    def test_an_early_drop_starts_the_count_again(self):
        st, _ = self._whole(drops=(5_281_800.0,))
        self.assertEqual(mlib.MKG_FLIGHT, st.block)
        self.assertEqual(1, st.coast_breaks)
        self.assertGreater(st.rails_since_ut, 5_281_800.0)
        self.assertGreater(mlib.mkg_rails_revolutions(st), 1.3)

    def test_a_late_drop_ends_the_attempt(self):
        st, _ = self._whole(drops=(5_285_500.0,))
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertIn(mlib.MKG_COAST_BROKEN_GIVEUP, st.flake_reason)

    def test_the_last_seconds_at_1x_are_the_end_of_the_warp(self):
        st, _ = self._coasting()
        st, _ = mlib.mkg_decide(st, self._on(5_280_600.0))
        st, _ = mlib.mkg_decide(st, self._on(COAST_END - 40.0))
        st, actions = mlib.mkg_decide(st, self._on(COAST_END - 30.0, rails=False))
        self.assertFalse(st.done)
        self.assertEqual(0, st.coast_breaks)
        self.assertEqual([], actions)
        st, actions = mlib.mkg_decide(st, self._on(COAST_END - 4.0, rails=False))
        self.assertEqual(mlib.MKG_FLIGHT, st.block)
        self.assertEqual([mlib.ACTION_CANCEL_WARP], _kinds(actions))
        self.assertIsNone(st.warp_to_cmd)

    def test_a_clock_that_arrives_without_rails_is_named(self):
        st, _ = self._coasting()
        st, _ = mlib.mkg_decide(st, self._on(COAST_END, rails=False))
        self.assertIn(mlib.MKG_COAST_SHORT_GIVEUP, st.flake_reason)

    def test_a_warp_that_took_hold_too_late_is_named(self):
        st, _ = self._coasting()
        for ut in range(5_285_000, int(COAST_END) - 4, 50):
            st, _ = mlib.mkg_decide(st, self._on(float(ut)))
        self.assertLess(mlib.mkg_rails_revolutions(st), 1.0)
        st, _ = mlib.mkg_decide(st, self._on(COAST_END - 2.0, rails=False))
        self.assertIn(mlib.MKG_COAST_SHORT_GIVEUP, st.flake_reason)

    def test_a_warp_that_never_starts_is_issued_again_then_named(self):
        st, _ = self._coasting()
        issued = 1
        for i in range(400):
            st, actions = mlib.mkg_decide(st, self._on(5_280_570.0 + i, rails=False))
            issued += _kinds(actions).count(mlib.ACTION_WARP_TO_UT)
            if st.done:
                break
        self.assertEqual(mlib.MOR_COAST_REISSUE_LIMIT, issued)
        self.assertIn(mlib.MKG_COAST_STALLED_GIVEUP, st.flake_reason)

    def test_leaving_minmus_on_the_coast_fails(self):
        st, _ = self._coasting()
        st, _ = mlib.mkg_decide(st, self._on(5_280_600.0, body="Kerbin"))
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict)


# --------------------------------------------------------------------------------
# 4. THE WHOLE FLIGHT
# --------------------------------------------------------------------------------
def _lane():
    """B49's world with the spec header's numbers."""
    lane = b49._lane(b49.B49)
    return dict(lane, burn=5_291_567.0, return_dv=157.8, correction=38.0, node=7_608_000.0,
                entry=11_690_500.0, v_inf=1_000.0, jump=277_205.0 - 40.0)


class GroundWorld(b49.World):
    """B49's world behind a landing, a seam, a climb and a warp read frame by frame."""

    def __init__(self, lane, drop_at=None, climb=520.0):
        super().__init__(lane)
        self.stage, self.stage_ut = "park", self.ut
        self.seam = ("", "")
        self.verbs, self.drop_at, self.climb = [], drop_at, climb
        self.lifted_ut = None

    def perform(self, action):
        kind = action.kind
        if kind == mlib.ACTION_PARSEK_SEAM_COMMAND:
            self.actions.append(action)
            self.verbs.append((action.seam_verb, self.stage, self.ut))
            if action.seam_verb == "TimeJump":
                self.ut = float(dict(action.seam_args)["ut"])
            self.seam = (action.seam_tag, "OK")
        elif kind == mlib.ACTION_MJ_LAND_UNTARGETED:
            self.actions.append(action)
            self.stage, self.stage_ut = "descent", self.ut
        elif kind == mlib.ACTION_MJ_ENGAGE_ASCENT:
            self.actions.append(action)
            self.stage, self.stage_ut = "climb", self.ut
        elif kind == mlib.ACTION_WARP_TO_UT and self.stage != "flight":
            self.actions.append(action)
            if self.stage == "orbit":
                self.stage, self.end = "coast", action.value
        else:
            super().perform(action)

    def read_snapshot(self):
        if self.stage in ("park", "flight"):
            return super().read_snapshot()
        self.frames += 1
        tag, result = self.seam
        base = dict(body="Minmus", available_thrust=250_000.0, liquid_fuel=500.0,
                    seam_command_tag=tag, seam_command_result=result,
                    apoapsis=38_400.0, periapsis=-6_000.0, eccentricity=0.29)
        if self.stage == "descent":
            self.ut += 20.0
            flown = self.ut - self.stage_ut
            if flown < 1_381.0:
                return snap(ut=self.ut, altitude=38_400.0 * (1.0 - flown / 1_381.0) + 5.0,
                            situation="SUB_ORBITAL", vertical_speed=-28.0,
                            horizontal_speed=100.0 - flown / 14.0,
                            landing_ap_enabled=1, landing_ap_status="Descending", **base)
            self.stage = "ground"
        if self.stage == "ground":
            self.ut += 1.0
            return snap(ut=self.ut, landing_ap_enabled=0, **dict(base, **STANDING))
        if self.stage == "climb":
            self.ut += 5.0
            flown = self.ut - self.stage_ut
            if flown < self.climb:
                if self.lifted_ut is None and flown > 6.0:
                    self.lifted_ut = self.ut
                return snap(ut=self.ut, altitude=60.0 + 73.0 * flown,
                            situation="LANDED" if flown < 6.0 else "SUB_ORBITAL",
                            mj_autopilot_enabled=True, **base)
            self.stage = "orbit"
            self.sma, self.ecc = RADIUS + 38_100.0, 0.002
            self.t_pe = self.ut + 100.0
        rails = False
        if self.stage == "coast":
            left = self.end - self.ut
            rails = not (self.drop_at and abs(self.ut - self.drop_at) < 60.0) and left > 5.0
            self.ut += min(100.0, max(1.0, left - 3.0)) if left > 5.0 else 1.0
            if left <= 5.0:
                self.stage = "flight"
        else:
            self.ut += 1.0
        return snap(ut=self.ut, altitude=38_000.0 + self.ut % 97.0, situation="ORBITING",
                    warp_mode=mlib.WARP_RAILS if rails else mlib.WARP_NONE,
                    warp_rate=1000.0 if rails else 1.0,
                    **dict(base, apoapsis=38_300.0, periapsis=37_900.0, eccentricity=0.002))


def _fly(**over):
    world = GroundWorld(_lane(), **over)
    code, result = run(b49g_moon_ground_planet.SPEC, _raw(), world, budget=100_000.0)
    return world, code, result


class WholeFlightTests(unittest.TestCase):

    def test_from_the_park_to_the_commit(self):
        world, code, result = _fly()
        self.assertEqual(mlib.MISSION_OK, result["verdict"], result)
        self.assertEqual(0, code)
        self.assertEqual("Duna", world.body)
        self.assertTrue(all(a["met"] for a in result["assertions"]),
                        [a["name"] for a in result["assertions"] if not a["met"]])
        # Landed, jumped, stood recorded, and only then the engines.
        self.assertEqual([("TimeJump", "ground"), ("StartRecording", "ground")],
                         [v[:2] for v in world.verbs])
        self.assertLess(world.verbs[0][2], 279_000.0)
        self.assertGreaterEqual(world.verbs[1][2], JUMP)
        self.assertGreater(world.lifted_ut - world.verbs[1][2], 15.0)
        kinds = _kinds(world.actions)
        self.assertEqual(1, kinds.count(mlib.ACTION_PARSEK_COMMIT_TREE))
        # The climb's own hand-over plan is dropped: one departure plan, after the coast.
        self.assertEqual(1, kinds.count(mlib.ACTION_MJ_PLAN_MOON_RETURN))
        coast = next(i for i, a in enumerate(world.actions)
                     if a.kind == mlib.ACTION_WARP_TO_UT and a.value == COAST_END)
        self.assertLess(kinds.index(mlib.ACTION_MJ_ENGAGE_ASCENT), coast)
        self.assertLess(coast, kinds.index(mlib.ACTION_MJ_PLAN_MOON_RETURN))

    def test_the_burns_are_the_headers(self):
        world, _code, _result = _fly()
        kerbin = [b for b in world.burns if b[0] == "Kerbin"]
        duna = [b for b in world.burns if b[0] == "Duna"]
        self.assertEqual((1, 1), (len(kerbin), len(duna)))
        self.assertAlmostEqual(5_485_560.0, kerbin[0][1], delta=300.0)
        self.assertAlmostEqual(152.0, kerbin[0][2], delta=2.0)
        self.assertAlmostEqual(-553.0, duna[0][2], delta=4.0)

    def test_the_revolutions_are_reported(self):
        _world, _code, result = _fly()
        row = next(a for a in result["assertions"] if a["name"] == "parkRevolutionsOnRails")
        self.assertGreater(row["value"], 1.8)

    def test_a_drop_out_of_warp_late_in_the_coast_never_reaches_the_departure(self):
        world, _code, result = _fly(drop_at=5_286_000.0)
        self.assertEqual(mlib.MISSION_FLAKE, result["verdict"])
        self.assertIn(mlib.MKG_COAST_BROKEN_GIVEUP, result["reason"])
        self.assertEqual([], world.burns)

    def test_the_slowest_climb_the_header_allows_still_flies(self):
        _world, _code, result = _fly(climb=1_700.0)
        self.assertEqual(mlib.MISSION_OK, result["verdict"], result)


# --------------------------------------------------------------------------------
# 5. THE ROWS, THE SHELL, THE SPEC
# --------------------------------------------------------------------------------
class RowTests(unittest.TestCase):

    OWN = ("landedOnTargetBody", "landedStable", "jumpedOnTheGround",
           "recordingStartedStanding", "climbedToOrbit", "parkRevolutionsOnRails")

    def test_a_flight_that_never_left_reports_every_claim_unmet(self):
        p = _params()
        for state in (None, mlib.mkg_initial_state(p)):
            rows = {r.name: r for r in mlib.evaluate_mkg_assertions([], p, state)}
            self.assertFalse(any(r.met for r in rows.values()))
            for name in self.OWN + ("startedInMoonOrbit", "departedMoon", "flightCompleted"):
                self.assertIn(name, rows)
            for row in rows.values():
                row.to_dict()

    def test_under_one_revolution_on_rails_is_unmet(self):
        p = _params()
        st = _at(mlib.MKG_FLIGHT, coast_period=4600.0, coast_done_ut=COAST_END,
                 rails_since_ut=COAST_END - 4000.0, rails_last_ut=COAST_END)
        rows = {r.name: r for r in mlib.evaluate_mkg_assertions([], p, st)}
        self.assertFalse(rows["parkRevolutionsOnRails"].met)


class ShellAndSpecTests(unittest.TestCase):

    def test_the_shell_reads_what_b14_and_b49_read(self):
        mine = b49g_moon_ground_planet.SPEC
        self.assertEqual("b49g_moon_ground_planet", mine.name)
        for other in (b14_minmus_landing.SPEC, b49.b49_moon_kerbin_planet.SPEC):
            for key in ("allow_rails_warp", "max_physics_warp", "settle_frames"):
                self.assertEqual(getattr(other, key), getattr(mine, key), key)
        a, b = b49g_moon_ground_planet.make_control(), b14_minmus_landing.make_control()
        for key in ("_read_docking", "_read_node_executor", "_read_periapsis",
                    "_read_landing", "_use_mechjeb"):
            self.assertEqual(getattr(b, key), getattr(a, key), key)

    def test_flighteff_names_the_machine(self):
        import flighteff
        self.assertEqual("mkg_decide", flighteff.MISSION_MACHINES["b49g_moon_ground_planet"])

    def test_the_schema_holds_b49s_and_the_specs_keys(self):
        def schema(name):
            with open(os.path.join(_MISSIONS, name + ".schema.toml"), "rb") as fh:
                return tomllib.load(fh)["params"]
        mine = schema("b49g_moon_ground_planet")
        for key, row in schema("b49_moon_kerbin_planet").items():
            self.assertEqual(row, mine[key], key)
        self.assertLessEqual(set(_raw()), set(mine))

    def test_nothing_can_record_the_landing(self):
        steps = b49._spec(B49G)["driver"]["steps"]
        self.assertEqual(["LoadGame", "StopRecording", "DiscardTree", "SetSetting",
                          "SetSetting", "SetSetting", "mission", "FlushAndQuit"],
                         [s.get("cmd", s.get("phase")) for s in steps])
        settings = {s["args"]["name"]: s["args"]["value"] for s in steps
                    if s.get("cmd") == "SetSetting"}
        self.assertEqual({"autoRecordOnLaunch": "false",
                          "autoRecordOnFirstModificationAfterSwitch": "false",
                          "verboseLogging": "true"}, settings)

    def test_the_log_pins_read_the_lines_the_mod_writes(self):
        contracts = b49._spec(B49G)["expectations"]["logContracts"]
        # The format strings themselves, so a reworded line reds here and not in flight.
        jump = "Epoch shift skipped (surface): pid={0} name={1} situation={2}"
        organized = ("Organized: rows={0} (judged={1} eva-or-debris={2}) still-pending={3} "
                     "cuts placed={4} moved={5} dropped={6}")
        self.assertIn(jump, _source("Controllers", "TimeJumpManager.cs"))
        self.assertIn(organized, _source("Recording", "SplitRuleV4.Pass.cs"))
        good = [jump.format(2708531065, "Kerbal X", "LANDED"),
                # The flown line: `cuts placed` counts the orbit-kind cuts only, not the ground's and the climb's.
                organized.format(3, 3, 0, 0, 0, 0, 0)]
        for line in good:
            self.assertTrue(any(re.search(rx, line) for rx in contracts["required"]), line)
            self.assertFalse(any(re.search(rx, line) for rx in contracts["forbidden"]), line)
        for line in (jump.format(1, "Kerbal X", "ORBITING"),
                     organized.format(1, 1, 0, 0, 0, 0, 0), organized.format(3, 3, 0, 0, 2, 0, 0),
                     organized.format(3, 2, 1, 0, 2, 0, 0),
                     organized.format(2, 2, 0, 1, 1, 0, 0)):
            self.assertFalse(any(re.search(rx, line) for rx in contracts["required"]), line)

    def test_every_other_log_pin_is_b49s(self):
        mine = b49._spec(B49G)["expectations"]
        theirs = b49._spec(b49.B49)["expectations"]
        self.assertEqual(theirs["logContracts"]["forbidden"], mine["logContracts"]["forbidden"])
        own = {rx for rx in theirs["logContracts"]["required"] if "Organized" not in rx}
        self.assertLessEqual(own, set(mine["logContracts"]["required"]))
        self.assertEqual(theirs["rewind"], mine["rewind"])


if __name__ == "__main__":
    unittest.main()
