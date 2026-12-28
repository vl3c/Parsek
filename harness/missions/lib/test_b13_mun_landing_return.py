"""Unit cells for mission `b13_mun_landing_return` (CS-7) and its composed machine.

The mission's claim is "B5's machine verbatim with captureEnabled and landingEnabled
to its landed-dwell exit, the seam's EvaExit / PlantFlag / EvaBoard from inside the
flight, a Mun ascent, then mor's departure and mfr's return tail verbatim". Each class
pins one part:

  1. THE DELEGATES ARE VERBATIM. Over B13's own landing fixture the landing leg emits
     exactly what b5_decide emits until the landed-dwell exit frame, where only the
     mid-mission CommitTree is replaced by the EvaExit. The departure and the tail are
     mor's and mfr's own functions, run on MlrState because it carries every MorState
     field.
  2. THE PARAMS: the modes the surface visit cannot follow are refused.
  3. THE SURFACE VISIT: each verb gated on its own tag, each refusal by name.
  4. THE ASCENT: the engage gate, the liftoff window, the orbit read, the
     circularization fallback, each give-up by name.
  5. THE ELECTRIC-CHARGE WATCHDOG: where it reads and where it does not.
  6. THE WHOLE FLIGHT over the fake seam, the rows, the shell, the schema, the spec,
     the runner's rebind action and the seam poll windows.
  7. THE ASCENT-COAST WHEEL RELEASE: its verdicts, its one release, B5's actions kept,
     the runner's wheel action, and the other machines pinned frame for frame by trace
     digests taken on the base commit 2d0bc512e (before the release existed).

NO krpc, NO KSP, NO network. Import path matches the sibling suites.
"""

import dataclasses
import hashlib
import inspect
import math
import os
import re
import sys
import tomllib
import types
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
_MISSIONS = os.path.dirname(_HERE)                       # harness/missions
_HARNESS = os.path.dirname(_MISSIONS)                    # harness/
if _MISSIONS not in sys.path:
    sys.path.insert(0, _MISSIONS)
if os.path.join(_HARNESS, "lib") not in sys.path:
    sys.path.insert(0, os.path.join(_HARNESS, "lib"))

import mlib                        # noqa: E402
import mission_runner              # noqa: E402
import b11_mun_orbit_return        # noqa: E402
import b13_mun_landing             # noqa: E402
import b13_mun_landing_return      # noqa: E402
from mlib import Action            # noqa: E402
from test_shells import (B13_PARAMS, B13LandingShellTests,  # noqa: E402
                         FakeMissionControl, run, snap)
from test_b11_mun_orbit_return import (CAREER_PARAMS, DEPART_PARAMS,  # noqa: E402
                                       _return_tail_frames, state_text)
from test_b5_mun_flyby_return import RETURN_PARAMS  # noqa: E402

CS7_SPEC = "CS-7-career-mun-landing"
CS6B_SPEC = "CS-6b-career-astronaut-complex"
CS6C_SPEC = "CS-6c-career-mun-science"

SURFACE_PARAMS = {
    "evaSettleSeconds": 5,
    "evaSettleFrames": 3,
    "evaPhaseTimeoutSeconds": 900,
    "munAscentAltitudeMeters": 20000,
    "munAscentMinPeriapsisMeters": 10000,
    "munAscentEngageConfirmFrames": 3,
    "munAscentLiftoffWindowSeconds": 60,
    "munAscentTimeoutSeconds": 900,
    "munCircularizeTimeoutSeconds": 900,
    "electricChargeFloor": 0.5,
    "electricChargeDebounceFrames": 4,
}
# parkDwellSeconds stays 180 here (the B-lane specs moved to 60 on 2026-11-06): the
# frame fixtures and the pinned trace digests below were built around a 180 s park.
# landedSurfaceClassMark is B13's alone (the return lanes leave LANDED-SETTLE for
# EVA, not for a surface commit), so it is pinned OFF here.
PLAIN_PARAMS = dict(B13_PARAMS, **RETURN_PARAMS, **DEPART_PARAMS, **SURFACE_PARAMS, parkDwellSeconds=180,
                    landedDwellSeconds=120,
                    landedSurfaceClassMark=False)
PARAMS = dict(PLAIN_PARAMS, **CAREER_PARAMS)

_SURFACE_UT = 48_200.0 + 200.0 * 6 + 130.0     # B13's landed-dwell exit frame


def _params(**over):
    return mlib.mlr_params_from_dict(dict(PARAMS, **over))


def _kinds(actions):
    return [a.kind for a in actions]


def _schema(name):
    with open(os.path.join(_MISSIONS, name + ".schema.toml"), "rb") as fh:
        return tomllib.load(fh)


def _spec(name):
    with open(os.path.join(_HARNESS, "scenarios", name + ".toml"), "rb") as fh:
        return tomllib.load(fh)


def _landing_frames():
    """B13's own ascent, transfer, capture, park, descent and landed dwell, up to and
    including the dwell-exit frame (B13's last frame, the seam's OK answer, belongs
    to a commit this lane drops)."""
    shell = B13LandingShellTests()
    return (shell._transfer_frames() + shell._capture_frames_to_park()
            + shell._landing_frames()[:-1])


def _at(block, phase, params=None, **over):
    """A machine state in ``block`` at ``phase``, entered at UT 50000."""
    p = params or _params()
    st = mlib.mlr_initial_state(p)
    st = dataclasses.replace(st, block=block, phase=phase, phase_entry_ut=50000.0)
    return dataclasses.replace(st, **over)


def _answer(tag, result="OK", payload=(), **kw):
    fields = dict(ut=50001.0, body="Mun", situation="LANDED", liquid_fuel=0.0,
                  electric_charge=float("nan"), seam_command_tag=tag,
                  seam_command_result=result, seam_command_payload=tuple(payload))
    fields.update(kw)
    return snap(**fields)


_EXIT_PAYLOAD = (("kerbal", "Jebediah Kerman"), ("evaPid", "4242"), ("released", "true"),
                 ("standoff", "off"))
_FLAG_PAYLOAD = (("flagSite", "Jebediah Kerman's Flag"), ("body", "Mun"),
                 ("lat", "0.77"), ("lon", "-124.69"))
_BOARD_PAYLOAD = (("kerbal", "Jebediah Kerman"), ("boardedPid", "1700000000"))


def _lander(ut, **kw):
    fields = dict(ut=ut, body="Mun", situation="LANDED", liquid_fuel=300.0,
                  electric_charge=45.0, altitude=3.0)
    fields.update(kw)
    return snap(**fields)


def _surface_frames(t0):
    """The three seam answers and the settle on the lander, from the EvaExit sent at
    ``t0``: EVA-EXIT -> EVA-FLAG -> EVA-BOARD -> EVA-SETTLE -> MUN-ASCENT."""
    return [
        _answer(mlib.MLR_TAG_EVA_EXIT, payload=_EXIT_PAYLOAD, ut=t0 + 20.0),
        _answer(mlib.MLR_TAG_FLAG, payload=_FLAG_PAYLOAD, ut=t0 + 60.0),
        _answer(mlib.MLR_TAG_BOARD, payload=_BOARD_PAYLOAD, ut=t0 + 80.0),
        _lander(t0 + 81.0, seam_command_tag=mlib.MLR_TAG_BOARD, seam_command_result="OK"),
        _lander(t0 + 82.0),
        _lander(t0 + 83.0),
        _lander(t0 + 86.0),                                   # streak 3, 5 s -> ASCENT
    ]


def _ascent_frames(t0):
    """Engage read back, liftoff, climb, MechJeb's release in a 20 km orbit."""
    return [
        _lander(t0 + 1.0, mj_autopilot_enabled=True),           # engaged
        _lander(t0 + 3.0, mj_autopilot_enabled=True, situation="FLYING",
                altitude=50.0, vertical_speed=12.0),            # lifted
        _lander(t0 + 120.0, mj_autopilot_enabled=True, situation="SUB_ORBITAL",
                altitude=15000.0, apoapsis=20000.0, periapsis=-150000.0),
        _lander(t0 + 300.0, mj_autopilot_enabled=False, situation="ORBITING",
                altitude=20000.0, apoapsis=20300.0, periapsis=19500.0,
                eccentricity=0.002),                            # -> DEPART-PLAN
    ]


def _depart_frames(t0):
    """Plan -> burn -> coast warp -> the Kerbin SOI (mor's shape, shifted to t0)."""
    bound = dict(apoapsis=20300.0, periapsis=19500.0, eccentricity=0.002,
                 situation="ORBITING", body="Mun", electric_charge=40.0,
                 liquid_fuel=120.0)
    node_ut = t0 + 800.0
    target = t0 + 810.0 + 9000.0 - 30.0
    return [
        snap(ut=t0 + 10.0, altitude=20000.0, node_count=1, node_dv=280.0,
             node_ut=node_ut, **bound),                                 # -> BURN
        snap(ut=t0 + 700.0, altitude=20010.0, node_count=1, node_dv=280.0,
             node_ut=node_ut, node_executor_enabled=1, **bound),        # holds
        snap(ut=t0 + 810.0, altitude=25000.0, apoapsis=-3_000_000.0, periapsis=19_000.0,
             eccentricity=1.3, situation="ESCAPING", body="Mun", node_count=0,
             next_body="Kerbin", next_pe=31_000.0, time_to_soi=9_000.0,
             electric_charge=39.0),                                     # -> COAST
        snap(ut=t0 + 811.0, altitude=26000.0, apoapsis=-3_000_000.0, eccentricity=1.3,
             situation="ESCAPING", body="Mun", next_body="Kerbin", next_pe=31_000.0,
             time_to_soi=8_999.0, electric_charge=39.0),                # warp
        snap(ut=t0 + 4000.0, altitude=1_800_000.0, apoapsis=-3_000_000.0,
             eccentricity=1.3, situation="ESCAPING", body="Mun", next_body="Kerbin",
             next_pe=31_000.0, time_to_soi=5_810.0, warping_to=target,
             electric_charge=39.0),                                     # warping
        snap(ut=target - 2.0, altitude=2_400_000.0, apoapsis=-3_000_000.0,
             eccentricity=1.3, situation="ESCAPING", body="Mun", next_body="Kerbin",
             next_pe=31_000.0, time_to_soi=32.0, electric_charge=39.0),  # arrived
        snap(ut=target + 30.0, altitude=11_300_000.0, apoapsis=11_900_000.0,
             periapsis=31_000.0, eccentricity=0.9, situation="ORBITING",
             body="Kerbin", electric_charge=39.0),                      # -> TRIM
    ]


def _whole_flight():
    frames = _landing_frames()
    t_surface = frames[-1].ut
    frames += _surface_frames(t_surface)
    t_ascent = frames[-1].ut
    frames += _ascent_frames(t_ascent)
    t_depart = frames[-1].ut
    frames += _depart_frames(t_depart)
    t_home = frames[-1].ut
    # At the SOI frame the trim reads 31 km, inside the window, and skips; the tail's
    # stage-drop and fall frames follow (mor's FullFlightTests shape).
    frames += [snap(ut=t_home + 1.0, altitude=11_290_000.0, periapsis=31_000.0,
                    body="Kerbin")]
    frames += _return_tail_frames(t_home - 14.0, periapsis=31_000.0,
                                  stowed=mlib.CHUTE_STATE_STOWED,
                                  deployed=mlib.CHUTE_STATE_DEPLOYED)[6:]
    return frames


class DelegatesAreVerbatimTests(unittest.TestCase):
    def test_the_landing_leg_is_b5_until_the_landed_dwell_exit_frame(self):
        p = mlib.mlr_params_from_dict(PLAIN_PARAMS)
        st = mlib.mlr_initial_state(p)
        b5 = mlib.b5_initial_state(p.orbit)
        frames = _landing_frames()
        for frame in frames[:-1]:
            st, got = mlib.mlr_decide(st, frame)
            b5, want = mlib.b5_decide(b5, frame)
            self.assertEqual(want, got)
            self.assertEqual(b5, st.flight)
            self.assertEqual(b5.phase, st.phase)
        self.assertEqual(mlib.B5_LANDED_SETTLE, st.phase)
        # The dwell exit frame: B5 asks for the commit; the composer sends the EvaExit
        # in its place and keeps everything else B5 emitted.
        st, got = mlib.mlr_decide(st, frames[-1])
        b5, want = mlib.b5_decide(b5, frames[-1])
        self.assertEqual(mlib.B5_SURFACE_COMMIT, b5.phase)
        self.assertIn(mlib.ACTION_PARSEK_COMMIT_TREE, _kinds(want))
        self.assertEqual([a for a in want if a.kind != mlib.ACTION_PARSEK_COMMIT_TREE]
                         + mlib.mlr_eva_actions("EvaExit", p), got)
        self.assertEqual(b5, st.flight)
        self.assertEqual((mlib.MLR_EVA, mlib.MLR_EVA_EXIT), (st.block, st.phase))
        self.assertNotIn(mlib.B5_SURFACE_COMMIT, st.phases_reached)
        self.assertEqual(frames[-1].ut, st.surface_ut)

    def test_the_departure_and_tail_blocks_run_on_mlr_state(self):
        mor_state = {f.name for f in dataclasses.fields(mlib.MorState)}
        mlr_state = {f.name for f in dataclasses.fields(mlib.MlrState)}
        self.assertEqual(set(), mor_state - mlr_state)
        mor_params = {f.name for f in dataclasses.fields(mlib.MorParams)}
        mlr_params = {f.name for f in dataclasses.fields(mlib.MlrParams)}
        self.assertEqual(set(), mor_params - mlr_params)

    def test_the_departure_is_mors_own(self):
        # The same plan frame from the same DEPART-PLAN entry gives the same actions.
        frame = snap(ut=50002.0, body="Mun", node_count=1, node_dv=280.0, node_ut=51000.0)
        mor = dataclasses.replace(
            mlib.mor_initial_state(mlib.mor_params_from_dict(
                dict(PARAMS, landingEnabled=False))),
            block=mlib.MOR_DEPART, phase=mlib.MOR_DEPART_PLAN, phase_entry_ut=50000.0,
            depart_plan_attempts=1, depart_last_plan_ut=50000.0)
        mlr = _at(mlib.MOR_DEPART, mlib.MOR_DEPART_PLAN, depart_plan_attempts=1,
                  depart_last_plan_ut=50000.0)
        mor, a = mlib.mor_decide(mor, frame)
        mlr, b = mlib.mlr_decide(mlr, frame)
        self.assertEqual(a, b)
        self.assertEqual(mor.phase, mlr.phase)

    def test_no_private_b4_b5_helper_is_called(self):
        src = "".join(inspect.getsource(f) for f in (
            mlib._mlr_land, mlib._mlr_eva, mlib._mlr_ascent, mlib._mlr_enter_depart,
            mlib.mlr_decide))
        self.assertIn("b5_decide(", src)
        self.assertEqual([], re.findall(r"(?<![A-Za-z0-9])_b[45]_\w+", src))

    def test_the_launch_gate_is_the_career_one(self):
        st, actions = mlib.mlr_decide(mlib.mlr_initial_state(_params()),
                                      snap(ut=5.0, situation="PRE_LAUNCH", body="Kerbin"))
        self.assertEqual([mlib.ACTION_MJ_SET_TARGET_APOAPSIS, mlib.ACTION_MJ_ENABLE_AUTOSTAGE,
                          mlib.ACTION_MJ_SET_ASCENT_TYPE, mlib.ACTION_MJ_SET_AUTOSTAGE_LIMIT,
                          mlib.ACTION_MJ_ENGAGE_ASCENT], _kinds(actions))
        self.assertTrue(st.stage_held)
        st, actions = mlib.mlr_decide(st, snap(ut=7.0, mj_autopilot_enabled=True))
        self.assertEqual([mlib.ACTION_ACTIVATE_STAGE], _kinds(actions))


class ParamsTests(unittest.TestCase):
    def test_the_keys_are_read(self):
        p = _params(munAscentAltitudeMeters=25000, evaKerbalName="Bill Kerman",
                    electricChargeFloor=1.5)
        self.assertEqual(25000.0, p.ascent_altitude)
        self.assertEqual("Bill Kerman", p.eva_kerbal)
        self.assertEqual(1.5, p.ec_floor)
        self.assertTrue(p.orbit.landing_enabled)
        self.assertEqual(30000.0, p.depart_periapsis)
        src = inspect.getsource(mlib.mlr_params_from_dict)
        for key in list(SURFACE_PARAMS) + list(DEPART_PARAMS) + ["evaKerbalName"]:
            self.assertIn('"%s"' % key, src)

    def test_refusals(self):
        bad = ({"landingEnabled": False}, {"captureEnabled": False, "landingEnabled": False},
               {"interplanetaryTransfer": True}, {"targetBodyName": "Kerbin"},
               {"departPeriapsisMeters": 60000}, {"departMaxDvMps": 0},
               {"munAscentMinPeriapsisMeters": 20000},
               {"munAscentEngageConfirmFrames": 0}, {"evaSettleFrames": 0},
               {"electricChargeDebounceFrames": 0},
               {"returnPeriapsisMinMeters": 35000}, {"returnTrimFineThrottle": 0.5})
        for over in bad:
            with self.subTest(over=over):
                with self.assertRaises(ValueError):
                    _params(**over)
        with self.assertRaises(ValueError):
            mlib.mlr_params_from_dict(dict(PLAIN_PARAMS, autostageLimit=2))


class SurfaceVisitTests(unittest.TestCase):
    def test_exit_flag_board_settle_then_the_ascent(self):
        st = _at(mlib.MLR_EVA, mlib.MLR_EVA_EXIT)
        st, a = mlib.mlr_decide(st, _answer(mlib.MLR_TAG_EVA_EXIT, payload=_EXIT_PAYLOAD))
        self.assertEqual(mlib.mlr_eva_actions("PlantFlag", st.params), a)
        self.assertEqual((mlib.MLR_EVA_FLAG, "OK", "Jebediah Kerman", "4242"),
                         (st.phase, st.eva_exit_result, st.eva_kerbal_name, st.eva_pid))
        st, a = mlib.mlr_decide(st, _answer(mlib.MLR_TAG_FLAG, payload=_FLAG_PAYLOAD,
                                            ut=50040.0))
        self.assertEqual(mlib.mlr_eva_actions("EvaBoard", st.params), a)
        self.assertEqual(("Mun", "OK"), (st.flag_body, st.flag_result))
        st, a = mlib.mlr_decide(st, _answer(mlib.MLR_TAG_BOARD, payload=_BOARD_PAYLOAD,
                                            ut=50060.0))
        self.assertEqual([], a)
        self.assertEqual((mlib.MLR_EVA_SETTLE, "1700000000"), (st.phase, st.boarded_pid))
        for ut in (50061.0, 50062.0, 50063.0):
            st, a = mlib.mlr_decide(st, _lander(ut))
            self.assertEqual([], a)
        st, a = mlib.mlr_decide(st, _lander(50066.0))
        self.assertEqual(mlib.mlr_ascent_actions(st.params), a)
        self.assertEqual((mlib.MLR_ASCENT, mlib.MLR_ASCENT), (st.block, st.phase))
        self.assertEqual(50066.0, st.eva_aboard_ut)

    def test_the_exit_carries_release_and_the_named_kerbal(self):
        a = mlib.mlr_eva_actions("EvaExit", _params(evaKerbalName="Bill Kerman"))[0]
        self.assertEqual(("EvaExit", (("release", "true"), ("kerbal", "Bill Kerman")),
                          mlib.MLR_TAG_EVA_EXIT), (a.seam_verb, a.seam_args, a.seam_tag))
        a = mlib.mlr_eva_actions("EvaExit", _params())[0]
        self.assertEqual((("release", "true"),), a.seam_args)
        self.assertEqual(3, len({mlib.MLR_TAG_EVA_EXIT, mlib.MLR_TAG_FLAG,
                                 mlib.MLR_TAG_BOARD}))

    def test_another_commands_answer_is_never_read(self):
        # The previous verb's OK still rides the snapshot: the phase must wait.
        st, a = mlib.mlr_decide(_at(mlib.MLR_EVA, mlib.MLR_EVA_FLAG),
                                _answer(mlib.MLR_TAG_EVA_EXIT, payload=_EXIT_PAYLOAD))
        self.assertEqual([], a)
        self.assertEqual(mlib.MLR_EVA_FLAG, st.phase)
        self.assertFalse(st.done)

    def test_each_refusal_is_named(self):
        for phase, tag, giveup in ((mlib.MLR_EVA_EXIT, mlib.MLR_TAG_EVA_EXIT,
                                    mlib.MLR_EVA_EXIT_REFUSED),
                                   (mlib.MLR_EVA_FLAG, mlib.MLR_TAG_FLAG,
                                    mlib.MLR_FLAG_REFUSED),
                                   (mlib.MLR_EVA_BOARD, mlib.MLR_TAG_BOARD,
                                    mlib.MLR_BOARD_REFUSED)):
            for result in ("ERROR", "TIMEOUT"):
                with self.subTest(phase=phase, result=result):
                    st, a = mlib.mlr_decide(
                        _at(mlib.MLR_EVA, phase),
                        _answer(tag, result=result, payload=(("msg", "flag-lock-stable"),)))
                    self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
                    self.assertIn(giveup, st.flake_reason)
                    self.assertIn("flag-lock-stable", st.flake_reason)
                    self.assertEqual([], a)

    def test_a_kerbal_never_back_aboard_is_named(self):
        st = _at(mlib.MLR_EVA, mlib.MLR_EVA_SETTLE)
        st, _ = mlib.mlr_decide(st, _lander(50010.0, liquid_fuel=0.0))
        self.assertEqual(0, st.eva_settle_streak)
        st, _ = mlib.mlr_decide(st, _lander(50000.0 + 901.0, liquid_fuel=0.0))
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertIn(mlib.MLR_BOARD_NOT_ABOARD, st.flake_reason)

    def _settle(self, frames, params=None):
        st = _at(mlib.MLR_EVA, mlib.MLR_EVA_SETTLE, params=params)
        actions = []
        for f in frames:
            st, actions = mlib.mlr_decide(st, f)
            if st.done:
                break
        return st, actions

    def test_a_rocking_or_sliding_lander_does_not_settle(self):
        # CS-7 2026-11-04_0447_a2: right after the board the lander read angV=0.322
        # and hspd=1.044; neither frame may count toward the settle streak.
        st, _ = self._settle([_lander(50001.0, angular_velocity=0.322)])
        self.assertEqual(0, st.eva_settle_streak)
        st, _ = self._settle([_lander(50001.0, horizontal_speed=1.044)])
        self.assertEqual(0, st.eva_settle_streak)
        st, _ = self._settle([_lander(50001.0, angular_velocity=0.005,
                                      horizontal_speed=0.0)])
        self.assertEqual(1, st.eva_settle_streak)

    def test_a_still_rocking_lander_at_the_budget_is_named(self):
        st, _ = self._settle([_lander(50001.0, angular_velocity=0.3),
                              _lander(50000.0 + 901.0, angular_velocity=0.3,
                                      surface_pitch=40.0)])
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertIn("never came to rest", st.flake_reason)
        self.assertIn("pitch=40", st.flake_reason)

    def test_a_tipped_lander_flakes_instead_of_engaging_the_ascent(self):
        frames = [_lander(50000.0 + t, angular_velocity=0.004, horizontal_speed=0.0,
                          surface_pitch=8.0) for t in (2.0, 4.0, 6.0)]
        st, actions = self._settle(frames, params=_params(munAscentMaxTiltDeg=30))
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertIn(mlib.MLR_LANDER_TIPPED, st.flake_reason)
        self.assertIn("82.0 deg off vertical", st.flake_reason)
        self.assertEqual([], actions)

    def test_the_tilt_gate_is_report_only_by_default(self):
        self.assertIsNone(_params().ascent_max_tilt_deg)
        frames = [_lander(50000.0 + t, angular_velocity=0.004, horizontal_speed=0.0,
                          surface_pitch=-77.0) for t in (2.0, 4.0, 6.0)]
        st, actions = self._settle(frames)
        self.assertFalse(st.done)
        self.assertEqual(mlib.MLR_ASCENT, st.phase)
        self.assertTrue(actions)

    def test_an_upright_or_unread_lander_engages_the_ascent(self):
        for pitch in (89.5, 65.0, float("nan")):
            with self.subTest(pitch=pitch):
                frames = [_lander(50000.0 + t, angular_velocity=0.004,
                                  horizontal_speed=0.0, surface_pitch=pitch)
                          for t in (2.0, 4.0, 6.0)]
                st, actions = self._settle(frames, params=_params(munAscentMaxTiltDeg=30))
                self.assertFalse(st.done)
                self.assertEqual(mlib.MLR_ASCENT, st.phase)
                self.assertTrue(actions)

    def test_the_tilt_limit_is_a_param(self):
        p = _params(munAscentMaxTiltDeg=10)
        self.assertEqual(10.0, p.ascent_max_tilt_deg)
        frames = [_lander(50000.0 + t, surface_pitch=65.0) for t in (2.0, 4.0, 6.0)]
        st, _ = self._settle(frames, params=p)
        self.assertIn(mlib.MLR_LANDER_TIPPED, st.flake_reason)
        for bad in (0, 91):
            with self.subTest(bad=bad):
                with self.assertRaises(ValueError):
                    _params(munAscentMaxTiltDeg=bad)

    def test_the_tilt_reads_off_the_pitch(self):
        self.assertEqual(0.0, mlib.mlr_lander_tilt_deg(snap(surface_pitch=90.0)))
        self.assertEqual(90.0, mlib.mlr_lander_tilt_deg(snap(surface_pitch=0.0)))
        self.assertEqual(180.0, mlib.mlr_lander_tilt_deg(snap(surface_pitch=-90.0)))
        self.assertTrue(math.isnan(mlib.mlr_lander_tilt_deg(snap())))

    def test_the_telemetry_row_carries_the_pitch_only_when_read(self):
        self.assertIn(" pitch=12.5", mlib.format_snapshot_compact(snap(surface_pitch=12.5)))
        self.assertNotIn("pitch=", mlib.format_snapshot_compact(snap()))

    def test_aboard_needs_fuel_the_target_and_a_landed_situation(self):
        p = _params()
        self.assertTrue(mlib.mlr_aboard_lander(_lander(1.0), p))
        self.assertFalse(mlib.mlr_aboard_lander(_lander(1.0, liquid_fuel=0.0), p))
        self.assertFalse(mlib.mlr_aboard_lander(_lander(1.0, liquid_fuel=float("nan")), p))
        self.assertFalse(mlib.mlr_aboard_lander(_lander(1.0, body="Kerbin"), p))
        self.assertFalse(mlib.mlr_aboard_lander(_lander(1.0, situation="FLYING"), p))

    def test_a_lost_kerbal_fails(self):
        st, _ = mlib.mlr_decide(_at(mlib.MLR_EVA, mlib.MLR_EVA_FLAG),
                                snap(ut=50001.0, vessel_lost=True))
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict)

    def test_the_phase_budget_flakes(self):
        st, _ = mlib.mlr_decide(_at(mlib.MLR_EVA, mlib.MLR_EVA_FLAG),
                                _answer("other", ut=50000.0 + 901.0))
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertIn("timed out", st.flake_reason)


class AscentTests(unittest.TestCase):
    def _ascent(self, **over):
        return _at(mlib.MLR_ASCENT, mlib.MLR_ASCENT, **over)

    def test_engaged_lifted_released_in_orbit_plans_the_departure(self):
        st = self._ascent()
        for frame in _ascent_frames(50000.0)[:-1]:
            st, a = mlib.mlr_decide(st, frame)
            self.assertEqual([], a)
        self.assertTrue(st.ascent_engaged and st.ascent_lifted)
        st, a = mlib.mlr_decide(st, _ascent_frames(50000.0)[-1])
        self.assertEqual([Action(mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES),
                          Action(mlib.ACTION_MJ_PLAN_MOON_RETURN, 30000.0)], a)
        self.assertEqual((mlib.MOR_DEPART, mlib.MOR_DEPART_PLAN), (st.block, st.phase))
        self.assertEqual(19500.0, st.ascent_periapsis)

    def test_a_dead_engage_is_re_issued_then_named(self):
        st = self._ascent()
        issued = 0
        for i in range(3 * (mlib.MLR_ASCENT_REISSUE_LIMIT + 1)):
            st, a = mlib.mlr_decide(st, _lander(50001.0 + i))
            issued += _kinds(a).count(mlib.ACTION_MJ_ENGAGE_ASCENT)
            if st.done:
                break
        self.assertEqual(mlib.MLR_ASCENT_REISSUE_LIMIT, issued)
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertIn(mlib.MLR_ASCENT_NOT_ENABLED, st.flake_reason)

    def test_a_re_engage_rebinds_first(self):
        # The autostage limit is re-applied after the rebind (the re-bound handle reads 0).
        self.assertEqual([mlib.ACTION_MJ_REBIND_ASCENT, mlib.ACTION_MJ_SET_AUTOSTAGE_LIMIT,
                          mlib.ACTION_MJ_SET_TARGET_APOAPSIS, mlib.ACTION_MJ_ENGAGE_ASCENT],
                         _kinds(mlib.mlr_ascent_actions(_params())))
        actions = mlib.mlr_ascent_actions(_params())
        self.assertEqual(float(_params().autostage_limit), actions[1].value)
        self.assertEqual(20000.0, actions[2].value)

    def test_no_autostage_limit_means_no_limit_action(self):
        import dataclasses
        params = dataclasses.replace(_params(), autostage_limit=None)
        self.assertEqual([mlib.ACTION_MJ_REBIND_ASCENT, mlib.ACTION_MJ_SET_TARGET_APOAPSIS,
                          mlib.ACTION_MJ_ENGAGE_ASCENT],
                         _kinds(mlib.mlr_ascent_actions(params)))

    def test_an_engaged_autopilot_that_never_lifts_is_named(self):
        st = self._ascent(ascent_engaged=True, ascent_engaged_ut=50001.0)
        st, a = mlib.mlr_decide(st, _lander(50001.0 + 61.0, mj_autopilot_enabled=True))
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertIn(mlib.MLR_ASCENT_NEVER_LIFTED, st.flake_reason)
        self.assertEqual([mlib.ACTION_CUT_THROTTLE], _kinds(a))

    def test_a_release_before_liftoff_goes_back_through_the_gate(self):
        st = self._ascent(ascent_engaged=True, ascent_engaged_ut=50001.0)
        st, a = mlib.mlr_decide(st, _lander(50002.0))
        self.assertFalse(st.ascent_engaged)
        self.assertFalse(st.done)

    def test_a_release_with_a_node_circularizes_then_departs(self):
        st = self._ascent(ascent_engaged=True, ascent_engaged_ut=50001.0,
                          ascent_lifted=True)
        st, a = mlib.mlr_decide(st, _lander(50200.0, situation="SUB_ORBITAL",
                                            apoapsis=20000.0, periapsis=-50000.0,
                                            node_count=1))
        self.assertEqual([mlib.ACTION_MJ_EXECUTE_CIRCULARIZATION], _kinds(a))
        self.assertEqual(mlib.MLR_ASCENT_CIRCULARIZE, st.phase)
        st, a = mlib.mlr_decide(st, _lander(50300.0, situation="ORBITING",
                                            apoapsis=20100.0, periapsis=19800.0,
                                            node_count=1))
        self.assertEqual([], a)
        st, a = mlib.mlr_decide(st, _lander(50301.0, situation="ORBITING",
                                            apoapsis=20100.0, periapsis=19800.0))
        self.assertEqual(mlib.MOR_DEPART_PLAN, st.phase)

    def test_a_release_short_of_orbit_is_named_after_the_debounce(self):
        st = self._ascent(ascent_engaged=True, ascent_engaged_ut=50001.0,
                          ascent_lifted=True)
        for i in range(mlib.MLR_ASCENT_RELEASE_FRAMES):
            st, a = mlib.mlr_decide(st, _lander(50200.0 + i, situation="SUB_ORBITAL",
                                                apoapsis=20000.0, periapsis=-5000.0))
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertIn(mlib.MLR_ASCENT_NOT_IN_ORBIT, st.flake_reason)

    def test_an_orbit_under_the_floor_is_not_an_orbit(self):
        p = _params()
        self.assertFalse(mlib.mlr_in_target_orbit(
            _lander(1.0, situation="ORBITING", periapsis=9000.0), p))
        self.assertTrue(mlib.mlr_in_target_orbit(
            _lander(1.0, situation="ORBITING", periapsis=10000.0), p))
        self.assertFalse(mlib.mlr_in_target_orbit(
            _lander(1.0, situation="ORBITING", periapsis=float("nan")), p))

    def test_leaving_the_mun_during_the_ascent_fails(self):
        st, _ = mlib.mlr_decide(self._ascent(), _lander(50001.0, body="Kerbin"))
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict)

    def test_the_ascent_budget_flakes(self):
        st, a = mlib.mlr_decide(self._ascent(ascent_engaged=True),
                                _lander(50000.0 + 901.0, mj_autopilot_enabled=True))
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertIn("timed out", st.flake_reason)


class ElectricChargeTests(unittest.TestCase):
    def test_a_sustained_low_reading_ends_the_flight_by_name(self):
        st = _at(mlib.MLR_ASCENT, mlib.MLR_ASCENT, ascent_engaged=True,
                 ascent_engaged_ut=50000.0, ascent_lifted=True)
        for i in range(4):
            st, a = mlib.mlr_decide(st, _lander(50001.0 + i, electric_charge=0.1,
                                                mj_autopilot_enabled=True,
                                                situation="FLYING"))
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertIn(mlib.MLR_EC_EXHAUSTED, st.flake_reason)
        self.assertEqual([mlib.ACTION_CUT_THROTTLE, mlib.ACTION_CANCEL_WARP], _kinds(a))

    def test_a_recovery_resets_the_streak_and_the_minimum_is_kept(self):
        st = _at(mlib.MOR_DEPART, mlib.MOR_DEPART_PLAN)
        for ec in (0.1, 0.1, 0.1, 5.0):
            st, _ = mlib.mlr_ec_step(st, snap(electric_charge=ec))
        self.assertEqual(0, st.ec_low_frames)
        self.assertEqual(0.1, st.ec_min)

    def test_the_eva_and_home_blocks_are_not_read(self):
        for block in (mlib.MLR_EVA, mlib.MFR_HOME, mlib.MFR_FALL):
            st = _at(block, block)
            for _ in range(10):
                st, tripped = mlib.mlr_ec_step(st, snap(electric_charge=0.0))
                self.assertFalse(tripped)
            self.assertEqual(0, st.ec_low_frames)

    def test_an_unread_value_and_a_zero_floor_never_trip(self):
        st = _at(mlib.MLR_ASCENT, mlib.MLR_ASCENT)
        st, tripped = mlib.mlr_ec_step(st, snap(electric_charge=float("nan")))
        self.assertFalse(tripped)
        st = _at(mlib.MLR_ASCENT, mlib.MLR_ASCENT, params=_params(electricChargeFloor=0))
        for _ in range(10):
            st, tripped = mlib.mlr_ec_step(st, snap(electric_charge=0.0))
            self.assertFalse(tripped)
        self.assertEqual(0.0, st.ec_min)


class FullFlightTests(unittest.TestCase):
    def test_the_whole_flight_is_mission_ok_with_every_row_met(self):
        control = FakeMissionControl(_whole_flight())
        code, result = run(b13_mun_landing_return.SPEC, PLAIN_PARAMS, control,
                           budget=900.0)
        self.assertEqual(mlib.MISSION_OK, result["verdict"], result)
        self.assertEqual(0, code)
        self.assertEqual("b13_mun_landing_return", result["mission"])
        kinds = _kinds(control.actions)
        self.assertNotIn(mlib.ACTION_PARSEK_COMMIT_TREE, kinds)
        seam = [a.seam_verb for a in control.actions
                if a.kind == mlib.ACTION_PARSEK_SEAM_COMMAND]
        self.assertEqual(["EvaExit", "PlantFlag", "EvaBoard"], seam)
        self.assertEqual(1, kinds.count(mlib.ACTION_MJ_LAND_UNTARGETED))
        self.assertEqual(1, kinds.count(mlib.ACTION_MJ_REBIND_ASCENT))
        self.assertEqual(1, kinds.count(mlib.ACTION_MJ_PLAN_MOON_RETURN))
        # TLI, capture, departure.
        self.assertEqual(3, kinds.count(mlib.ACTION_MJ_EXECUTE_NODES))
        phases = result["phasesReached"]
        for phase in (mlib.B5_PARK, mlib.B5_DESCENT, mlib.B5_LANDED_SETTLE,
                      mlib.MLR_EVA_EXIT, mlib.MLR_EVA_FLAG, mlib.MLR_EVA_BOARD,
                      mlib.MLR_EVA_SETTLE, mlib.MLR_ASCENT, mlib.MOR_DEPART_PLAN,
                      mlib.MOR_DEPART_BURN, mlib.MOR_DEPART_COAST, mlib.MFR_TRIM,
                      mlib.MLR_TERMINAL_PHASE):
            self.assertIn(phase, phases)
        self.assertNotIn(mlib.B5_SURFACE_COMMIT, phases)
        names = [a["name"] for a in result["assertions"]]
        self.assertEqual(["reachedOrbit", "reachedTargetSoi", "flybyPeriapsisFloor",
                          "capturedInTargetOrbit", "parkedStable", "landedOnTargetBody",
                          "landedStable", "evaExited", "flagPlanted", "kerbalBoarded",
                          "ascendedToTargetOrbit", "departedTargetOrbit",
                          "returnPeriapsisInWindow", "landedSituation",
                          "craftCanopyObserved"], names)
        self.assertTrue(all(a["met"] for a in result["assertions"]), result["assertions"])

    def test_rows_fail_closed_on_a_flight_that_never_landed(self):
        p = _params()
        rows = {r.name: r for r in mlib.evaluate_mlr_assertions(
            [], p, mlib.mlr_initial_state(p))}
        for name in ("landedOnTargetBody", "landedStable", "evaExited", "flagPlanted",
                     "kerbalBoarded", "ascendedToTargetOrbit", "departedTargetOrbit",
                     "returnPeriapsisInWindow", "landedSituation", "craftCanopyObserved"):
            self.assertFalse(rows[name].met, name)
        self.assertNotIn("treeCommitted", rows)

    def test_a_flag_on_another_body_is_not_the_mun_flag(self):
        p = _params()
        st = dataclasses.replace(mlib.mlr_initial_state(p), flag_result="OK",
                                 flag_body="Kerbin")
        rows = {r.name: r for r in mlib.evaluate_mlr_assertions([], p, st)}
        self.assertFalse(rows["flagPlanted"].met)


class RagdollRecoverTests(unittest.TestCase):
    """EVA-RECOVER: off by default; with evaRagdollRecoverSeconds the kerbal is left
    inactive (stock CanRecover stands an INACTIVE ragdolled kerbal up on its own) and
    PlantFlag goes out only once the active vessel's name reads as the kerbal."""

    def _recover(self, **over):
        return _params(evaRagdollRecoverSeconds=20, evaRecoverConfirmFrames=2, **over)

    def _exit_ok(self, p):
        st = _at(mlib.MLR_EVA, mlib.MLR_EVA_EXIT, params=p)
        return mlib.mlr_decide(st, _answer(mlib.MLR_TAG_EVA_EXIT, payload=_EXIT_PAYLOAD))

    def test_off_by_default_goes_straight_to_the_flag(self):
        st, a = self._exit_ok(_params())
        self.assertIsNone(_params().eva_recover_seconds)
        self.assertEqual(mlib.MLR_EVA_FLAG, st.phase)
        self.assertEqual([mlib.MLR_TAG_FLAG], [x.seam_tag for x in a])

    def test_exit_switches_away_skipping_the_kerbal(self):
        st, a = self._exit_ok(self._recover())
        self.assertEqual((mlib.MLR_EVA_RECOVER, mlib.MLR_RECOVER_AWAY, 1),
                         (st.phase, st.eva_recover_step, st.eva_recover_runs))
        # The kerbal's own handle is captured FIRST, while he is still active.
        self.assertEqual([Action(mlib.ACTION_CAPTURE_HOME_VESSEL),
                          Action(mlib.ACTION_SWITCH_TO_NEAREST_OTHER_VESSEL,
                                 text="Jebediah Kerman")], a)

    def test_the_seam_name_is_percent_decoded(self):
        p = self._recover()
        st = _at(mlib.MLR_EVA, mlib.MLR_EVA_EXIT, params=p)
        payload = (("kerbal", "Jebediah%20Kerman"),) + _EXIT_PAYLOAD[1:]
        st, a = mlib.mlr_decide(st, _answer(mlib.MLR_TAG_EVA_EXIT, payload=payload))
        self.assertEqual("Jebediah Kerman", a[1].text)

    def test_the_spec_name_wins(self):
        st, a = self._exit_ok(self._recover(evaKerbalName="Bill Kerman"))
        self.assertEqual("Bill Kerman", a[1].text)

    def test_away_holds_until_the_lander_reads_and_the_dwell_passes(self):
        p = self._recover()
        st = _at(mlib.MLR_EVA, mlib.MLR_EVA_RECOVER, params=p,
                 eva_recover_step=mlib.MLR_RECOVER_AWAY, eva_kerbal_name="Jebediah Kerman")
        # Still the kerbal (no fuel): hold.
        st, a = mlib.mlr_decide(st, _answer("", ut=50030.0, seam_command_result=""))
        self.assertEqual(([], mlib.MLR_RECOVER_AWAY), (a, st.eva_recover_step))
        # The lander, but inside the dwell: hold.
        st, a = mlib.mlr_decide(st, _lander(50010.0))
        self.assertEqual(([], mlib.MLR_RECOVER_AWAY), (a, st.eva_recover_step))
        # The lander past the dwell: switch back by name.
        st, a = mlib.mlr_decide(st, _lander(50020.0))
        self.assertEqual(mlib.MLR_RECOVER_BACK, st.eva_recover_step)
        self.assertEqual([Action(mlib.ACTION_SWITCH_TO_HOME_VESSEL),
                          Action(mlib.ACTION_SWITCH_TO_EVA_KERBAL,
                                 text="Jebediah Kerman")], a)

    def test_back_sends_the_flag_after_the_name_confirms(self):
        p = self._recover()
        st = _at(mlib.MLR_EVA, mlib.MLR_EVA_RECOVER, params=p,
                 eva_recover_step=mlib.MLR_RECOVER_BACK, eva_kerbal_name="Jebediah Kerman")
        st, a = mlib.mlr_decide(st, _lander(50021.0, vessel_name="CS Mun Lander"))
        self.assertEqual(([], 0), (a, st.eva_recover_streak))
        st, a = mlib.mlr_decide(st, _lander(50022.0, vessel_name="Jebediah Kerman"))
        self.assertEqual(([], 1), (a, st.eva_recover_streak))
        # An unread name ("") resets the streak: fail-closed.
        st, a = mlib.mlr_decide(st, _lander(50023.0, vessel_name=""))
        self.assertEqual(([], 0), (a, st.eva_recover_streak))
        st, _ = mlib.mlr_decide(st, _lander(50024.0, vessel_name="Jebediah Kerman"))
        st, a = mlib.mlr_decide(st, _lander(50025.0, vessel_name="Jebediah Kerman"))
        self.assertEqual(mlib.MLR_EVA_FLAG, st.phase)
        self.assertEqual([mlib.MLR_TAG_FLAG], [x.seam_tag for x in a])
        self.assertEqual("PlantFlag", a[0].seam_verb)

    def test_a_gate_timeout_reruns_the_recovery_once_under_a_new_tag(self):
        p = self._recover()
        st = _at(mlib.MLR_EVA, mlib.MLR_EVA_FLAG, params=p, eva_kerbal_name="Jebediah Kerman")
        st, a = mlib.mlr_decide(st, _answer(mlib.MLR_TAG_FLAG, result="ERROR",
                                            payload=(("msg", "flag-gate-timeout"),)))
        self.assertIsNone(st.verdict)
        self.assertEqual((mlib.MLR_EVA_RECOVER, mlib.MLR_RECOVER_AWAY, 1, 1),
                         (st.phase, st.eva_recover_step, st.flag_tries, st.eva_recover_runs))
        self.assertEqual([mlib.ACTION_CAPTURE_HOME_VESSEL,
                          mlib.ACTION_SWITCH_TO_NEAREST_OTHER_VESSEL], _kinds(a))
        # Back on the kerbal, the re-send carries the retry tag...
        st = dataclasses.replace(st, eva_recover_step=mlib.MLR_RECOVER_BACK)
        for ut in (50101.0, 50102.0):
            st, a = mlib.mlr_decide(st, _lander(ut, vessel_name="Jebediah Kerman"))
        self.assertEqual([mlib.MLR_TAG_FLAG_RETRY], [x.seam_tag for x in a])
        # ...a stale answer under the FIRST tag is not this one's...
        st, a = mlib.mlr_decide(st, _answer(mlib.MLR_TAG_FLAG, result="ERROR",
                                            payload=(("msg", "flag-gate-timeout"),)))
        self.assertEqual((mlib.MLR_EVA_FLAG, None, []), (st.phase, st.verdict, a))
        # ...and OK under the retry tag reads the flag and boards.
        st, a = mlib.mlr_decide(st, _answer(mlib.MLR_TAG_FLAG_RETRY, payload=_FLAG_PAYLOAD))
        self.assertEqual((mlib.MLR_EVA_BOARD, "OK", "Mun"),
                         (st.phase, st.flag_result, st.flag_body))
        self.assertEqual([mlib.MLR_TAG_BOARD], [x.seam_tag for x in a])

    def test_a_second_gate_timeout_gives_up_by_name(self):
        p = self._recover()
        st = _at(mlib.MLR_EVA, mlib.MLR_EVA_FLAG, params=p, flag_tries=1,
                 eva_kerbal_name="Jebediah Kerman")
        st, a = mlib.mlr_decide(st, _answer(mlib.MLR_TAG_FLAG_RETRY, result="ERROR",
                                            payload=(("msg", "flag-gate-timeout"),)))
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertIn(mlib.MLR_FLAG_REFUSED, st.flake_reason)

    def test_any_other_flag_error_gives_up_at_once(self):
        p = self._recover()
        st = _at(mlib.MLR_EVA, mlib.MLR_EVA_FLAG, params=p, eva_kerbal_name="Jebediah Kerman")
        st, a = mlib.mlr_decide(st, _answer(mlib.MLR_TAG_FLAG, result="REJECTED",
                                            payload=(("msg", "not-eva"),)))
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertEqual(0, st.flag_tries)

    def test_without_the_knob_a_gate_timeout_gives_up_as_before(self):
        st = _at(mlib.MLR_EVA, mlib.MLR_EVA_FLAG, eva_kerbal_name="Jebediah Kerman")
        st, a = mlib.mlr_decide(st, _answer(mlib.MLR_TAG_FLAG, result="ERROR",
                                            payload=(("msg", "flag-gate-timeout"),)))
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)

    def test_a_recovery_that_never_comes_back_times_out_by_name(self):
        p = self._recover()
        st = _at(mlib.MLR_EVA, mlib.MLR_EVA_RECOVER, params=p,
                 eva_recover_step=mlib.MLR_RECOVER_BACK, eva_kerbal_name="Jebediah Kerman")
        st, a = mlib.mlr_decide(st, _lander(50000.0 + p.eva_timeout + 1.0,
                                            vessel_name="CS Mun Lander"))
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertIn("EVA-RECOVER", st.flake_reason)
        self.assertIn("step back", st.flake_reason)

    def test_the_shell_reads_the_vessel_name(self):
        self.assertTrue(b13_mun_landing_return.make_control()._read_vessel_name)

    def test_cs7_turns_the_recovery_on(self):
        p = mlib.mlr_params_from_dict(_spec(CS7_SPEC)["driver"]["missionParams"])
        self.assertEqual(20.0, p.eva_recover_seconds)
        self.assertEqual(3, p.eva_recover_frames)


class SwitchBackAndExitRetryTests(unittest.TestCase):
    """The switch-back pick (by name, else unplaced name, else nearest EVA vessel), its
    bounded re-send, the no-fuel read-back, and the once-only eva-refused EvaExit retry."""

    def _back(self, **over):
        p = _params(evaRagdollRecoverSeconds=20, evaRecoverConfirmFrames=2,
                    evaRecoverReissueSeconds=15)
        return p, _at(mlib.MLR_EVA, mlib.MLR_EVA_RECOVER, params=p,
                      eva_recover_step=mlib.MLR_RECOVER_BACK, eva_recover_back_ut=50000.0,
                      eva_recover_back_issues=1, eva_kerbal_name="Jebediah Kerman", **over)

    def test_the_pick_prefers_the_name_then_unplaced_then_eva_type(self):
        pick = mlib.pick_switch_back_kerbal
        jeb = "Jebediah Kerman"
        self.assertEqual((1, mlib.SWITCH_BACK_BY_NAME), pick(
            [("Lander", False, 0.0, True), (jeb, True, 2.4, False),
             ("Bill Kerman", True, 1.0, False)], jeb))
        self.assertEqual((1, mlib.SWITCH_BACK_BY_NAME_UNPLACED), pick(
            [("Lander", False, 0.0, True), (jeb, True, float("nan"), False),
             ("Bill Kerman", True, 1.0, False)], jeb))
        self.assertEqual((2, mlib.SWITCH_BACK_BY_EVA_TYPE), pick(
            [("Lander", False, 0.0, True), ("Debris", False, 1.0, False),
             ("?", True, 2.4, False), ("?", True, 9.0, False)], jeb))
        self.assertEqual((None, mlib.SWITCH_BACK_NONE), pick(
            [(jeb, True, 0.0, True), ("Debris", False, 1.0, False)], jeb))
        self.assertEqual((None, mlib.SWITCH_BACK_NONE), pick([], jeb))

    def test_the_candidate_log_names_every_vessel_and_error(self):
        line = mlib.format_switch_candidates([
            ("CS Mun Solar Lander", "lander", float("nan"), True, ""),
            ("Jebediah Kerman", "eva", 2.44, False, ""),
            ("?", "", float("nan"), False, "name RuntimeError")])
        self.assertEqual("'CS Mun Solar Lander'/lander@nan*active;"
                         "'Jebediah Kerman'/eva@2.4m;'?'/?@nan!name RuntimeError", line)
        self.assertEqual("none", mlib.format_switch_candidates([]))

    def test_the_back_step_switches_to_the_eva_kerbal(self):
        self.assertEqual([Action(mlib.ACTION_SWITCH_TO_HOME_VESSEL),
                          Action(mlib.ACTION_SWITCH_TO_EVA_KERBAL, text="Jebediah Kerman")],
                         mlib.mlr_recover_actions(mlib.MLR_RECOVER_BACK, "Jebediah Kerman"))

    def test_a_kerbal_that_reads_back_without_fuel_confirms(self):
        p, st = self._back()
        for ut in (50001.0, 50002.0):
            st, a = mlib.mlr_decide(st, _answer("", ut=ut, seam_command_result="",
                                                vessel_name="Jeb (kRPC name)"))
        self.assertEqual(mlib.MLR_EVA_FLAG, st.phase)
        self.assertEqual("PlantFlag", a[0].seam_verb)

    def test_an_unread_fuel_never_confirms(self):
        p, st = self._back()
        for ut in (50001.0, 50002.0, 50003.0):
            st, a = mlib.mlr_decide(st, _answer("", ut=ut, seam_command_result="",
                                                liquid_fuel=float("nan")))
        self.assertEqual((mlib.MLR_EVA_RECOVER, []), (st.phase, a))

    def test_the_switch_back_is_resent_on_a_period_and_bounded(self):
        p, st = self._back()
        st, a = mlib.mlr_decide(st, _lander(50014.0))
        self.assertEqual([], a)
        st, a = mlib.mlr_decide(st, _lander(50015.0))
        self.assertEqual([mlib.ACTION_SWITCH_TO_HOME_VESSEL,
                          mlib.ACTION_SWITCH_TO_EVA_KERBAL], _kinds(a))
        self.assertEqual((2, 50015.0), (st.eva_recover_back_issues, st.eva_recover_back_ut))
        st, a = mlib.mlr_decide(st, _lander(50030.0))
        self.assertEqual(3, st.eva_recover_back_issues)
        st, a = mlib.mlr_decide(st, _lander(50060.0))
        self.assertEqual(([], 3), (a, st.eva_recover_back_issues))
        self.assertIsNone(st.verdict)

    def _exit(self, **over):
        p = _params(evaExitRetrySeconds=5, **over)
        return p, _at(mlib.MLR_EVA, mlib.MLR_EVA_EXIT, params=p)

    def test_an_eva_refused_exit_is_retried_once_after_the_settle(self):
        p, st = self._exit()
        refused = (("msg", "eva-refused"),)
        st, a = mlib.mlr_decide(st, _answer(mlib.MLR_TAG_EVA_EXIT, result="ERROR",
                                            payload=refused, ut=50001.0))
        self.assertEqual(([], 1, 50006.0, None),
                         (a, st.eva_exit_tries, st.eva_exit_retry_ut, st.verdict))
        st, a = mlib.mlr_decide(st, _answer(mlib.MLR_TAG_EVA_EXIT, result="ERROR",
                                            payload=refused, ut=50005.0))
        self.assertEqual(([], None), (a, st.verdict))
        st, a = mlib.mlr_decide(st, _answer(mlib.MLR_TAG_EVA_EXIT, result="ERROR",
                                            payload=refused, ut=50006.0))
        self.assertEqual([mlib.MLR_TAG_EVA_EXIT_RETRY], [x.seam_tag for x in a])
        self.assertEqual("EvaExit", a[0].seam_verb)
        self.assertIsNone(st.eva_exit_retry_ut)
        # The first tag's stale ERROR is not the retry's answer.
        st, a = mlib.mlr_decide(st, _answer(mlib.MLR_TAG_EVA_EXIT, result="ERROR",
                                            payload=refused, ut=50007.0))
        self.assertEqual(([], None), (a, st.verdict))
        st, a = mlib.mlr_decide(st, _answer(mlib.MLR_TAG_EVA_EXIT_RETRY,
                                            payload=_EXIT_PAYLOAD, ut=50008.0))
        self.assertEqual((mlib.MLR_EVA_FLAG, "OK", "4242"),
                         (st.phase, st.eva_exit_result, st.eva_pid))

    def test_a_second_refusal_gives_up_by_name(self):
        p, st = self._exit()
        st = dataclasses.replace(st, eva_exit_tries=1)
        st, a = mlib.mlr_decide(st, _answer(mlib.MLR_TAG_EVA_EXIT_RETRY, result="ERROR",
                                            payload=(("msg", "eva-refused"),)))
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertIn(mlib.MLR_EVA_EXIT_REFUSED, st.flake_reason)

    def test_another_exit_error_or_the_knob_off_gives_up_at_once(self):
        p, st = self._exit()
        st2, _ = mlib.mlr_decide(st, _answer(mlib.MLR_TAG_EVA_EXIT, result="ERROR",
                                             payload=(("msg", "not-crewed"),)))
        self.assertEqual(mlib.MISSION_FLAKE, st2.verdict)
        st3 = _at(mlib.MLR_EVA, mlib.MLR_EVA_EXIT)
        st3, _ = mlib.mlr_decide(st3, _answer(mlib.MLR_TAG_EVA_EXIT, result="ERROR",
                                              payload=(("msg", "eva-refused"),)))
        self.assertEqual(mlib.MISSION_FLAKE, st3.verdict)

    def test_cs7_turns_both_on(self):
        p = mlib.mlr_params_from_dict(_spec(CS7_SPEC)["driver"]["missionParams"])
        self.assertEqual((5.0, 15.0), (p.eva_exit_retry_seconds, p.eva_recover_reissue))


class _SwVessel:
    def __init__(self, name, vtype="VesselType.ship", pos=(1.0, 0.0, 0.0),
                 name_raises=False, pos_raises=False):
        self._name, self.type, self._pos = name, vtype, pos
        self._name_raises, self._pos_raises = name_raises, pos_raises
        self.reference_frame = object()

    @property
    def name(self):
        if self._name_raises:
            raise RuntimeError("dead handle")
        return self._name

    def position(self, frame):
        if self._pos_raises:
            raise RuntimeError("no position")
        return self._pos


class _SwSc:
    def __init__(self, vessels):
        self.vessels = vessels
        self.active_vessel = None


class SwitchBackRunnerTests(unittest.TestCase):
    def setUp(self):
        self.lines = []
        self._sink = mission_runner._stdout_sink
        mission_runner._stdout_sink = self.lines.append

    def tearDown(self):
        mission_runner._stdout_sink = self._sink

    def _run(self, vessels, active, name="Jebediah Kerman"):
        sc = _SwSc(vessels)
        mission_runner.KrpcMissionControl(client_name="t")._switch_to_eva_kerbal(
            sc, active, name)
        return sc

    def test_a_kerbal_whose_position_raises_is_still_picked_by_name_and_logged(self):
        lander = _SwVessel("CS Mun Solar Lander")
        jeb = _SwVessel("Jebediah Kerman", "VesselType.eva", pos_raises=True)
        sc = self._run([lander, _SwVessel("Debris", pos=(9e6, 0, 0)), jeb], lander)
        self.assertIs(jeb, sc.active_vessel)
        log = "\n".join(self.lines)
        self.assertIn("pick=name-unplaced", log)
        self.assertIn("'Jebediah Kerman'/eva@nan!position RuntimeError", log)

    def test_a_kerbal_under_another_name_is_picked_by_eva_type(self):
        lander = _SwVessel("CS Mun Solar Lander")
        jeb = _SwVessel("Jeb", "VesselType.eva", pos=(2.0, 0.0, 0.0))
        sc = self._run([lander, _SwVessel("Debris", pos=(1.0, 0, 0)), jeb], lander)
        self.assertIs(jeb, sc.active_vessel)
        self.assertIn("pick=eva-type", "\n".join(self.lines))

    def test_a_name_read_error_keeps_the_candidate_and_logs_it(self):
        lander = _SwVessel("CS Mun Solar Lander")
        ghost = _SwVessel("x", name_raises=True)
        sc = self._run([lander, ghost], lander)
        self.assertIsNone(sc.active_vessel)
        log = "\n".join(self.lines)
        self.assertIn("!name RuntimeError", log)
        self.assertIn("(2 vessel(s) scanned)", log)

    def test_the_named_switch_logs_every_candidate(self):
        lander = _SwVessel("CS Mun Solar Lander")
        jeb = _SwVessel("Jebediah Kerman", "VesselType.eva", pos_raises=True)
        sc = _SwSc([lander, jeb])
        mission_runner.KrpcMissionControl(client_name="t")._switch_to_nearest_named_vessel(
            sc, lander, "Jebediah Kerman")
        log = "\n".join(self.lines)
        self.assertIn("candidates: 'CS Mun Solar Lander'/?@nan*active;"
                      "'Jebediah Kerman'/?@nan!RuntimeError: no position", log)
        self.assertIn("(2 vessel(s) scanned)", log)


class ShellTests(unittest.TestCase):
    def test_the_control_is_cs6s_plus_b13s_reads(self):
        mine = b13_mun_landing_return.make_control()
        cs6 = b11_mun_orbit_return.make_control()
        b13 = b13_mun_landing.make_control()
        for key in ("_read_docking", "_read_node_executor", "_read_periapsis",
                    "_read_chute", "_read_landing", "_use_mechjeb"):
            self.assertTrue(getattr(mine, key), key)
            self.assertTrue(getattr(cs6, key) or getattr(b13, key), key)

    def test_the_spec_shape(self):
        spec = b13_mun_landing_return.SPEC
        self.assertEqual("b13_mun_landing_return", spec.name)
        self.assertTrue(spec.allow_rails_warp)
        self.assertEqual(4.0, spec.max_physics_warp)
        state = spec.build_state(PARAMS)
        self.assertIsInstance(state, mlib.MlrState)
        self.assertIs(state.flight, mlib.frozen_detector_holder(state))

    def test_flighteff_names_the_machine(self):
        import flighteff
        self.assertEqual("mlr_decide",
                         flighteff.MISSION_MACHINES["b13_mun_landing_return"])

    def test_each_eva_verb_polls_at_twice_its_seam_budget(self):
        import hlib
        for verb in ("EvaExit", "PlantFlag", "EvaBoard"):
            with self.subTest(verb=verb):
                self.assertEqual(2.0 * hlib.DISPATCH_DEFERRAL_BUDGET_SECONDS[verb],
                                 mlib.seam_command_poll_seconds(verb))


class SchemaAndSpecTests(unittest.TestCase):
    # B13 ends at its landing; the return lanes leave LANDED-SETTLE for their own moonwalk.
    B13_ONLY_KEYS = {"surfaceCommitEnabled"}
    OWN_KEYS = set(SURFACE_PARAMS) | {"evaKerbalName", "ascentCoastWheelRelease",
                                      "evaRagdollRecoverSeconds",
                                      "evaRecoverConfirmFrames",
                                      "evaRecoverReissueSeconds",
                                      "evaExitRetrySeconds",
                                      "ascentCoastWheelFloorMeters",
                                      "ascentCoastWheelCeilingMeters",
                                      "munAscentMaxTiltDeg"} | {
                                          k for k, _ in mlib.MJ_CLASSIC_PATH_KEYS}

    def test_mor_and_b13_keys_are_declared_identically(self):
        mine = _schema("b13_mun_landing_return")["params"]
        mor = _schema("b11_mun_orbit_return")["params"]
        b13 = _schema("b13_mun_landing")["params"]
        for source in (mor, b13):
            for key, decl in source.items():
                if key in self.B13_ONLY_KEYS:
                    self.assertNotIn(key, mine)
                    continue
                self.assertEqual(decl, mine.get(key), key)
        self.assertEqual(self.OWN_KEYS, set(mine) - set(mor) - set(b13))

    def test_the_cs7_params_validate_and_build(self):
        import hlib
        spec = _spec(CS7_SPEC)
        self.assertEqual("b13_mun_landing_return", spec["driver"]["mission"])
        params = spec["driver"]["missionParams"]
        self.assertEqual([], hlib._validate_mission_params(
            params, _schema("b13_mun_landing_return")))
        p = mlib.mlr_params_from_dict(params)
        self.assertGreater(p.mj_engage_confirm_frames, 0)
        self.assertTrue(p.orbit.capture_enabled and p.orbit.landing_enabled)
        self.assertTrue(p.orbit.landing_deploy_gears)
        self.assertEqual(p.return_periapsis, p.depart_periapsis)
        self.assertLess(p.return_periapsis_max, p.home.warp_above_alt)
        self.assertLess(p.home.chute_deploy_alt, p.return_periapsis_min)
        self.assertGreater(p.ec_floor, 0.0)
        # The first flight's charge went on the Kerbin ascent coast: the release is on,
        # inside the atmosphere and below the apoapsis MechJeb circularizes at.
        self.assertTrue(p.wheel_release)
        self.assertLess(p.wheel_release_floor, p.wheel_release_ceiling)
        self.assertLess(p.wheel_release_ceiling, p.orbit.target_apoapsis)
        self.assertEqual(70000.0, p.wheel_release_ceiling)
        # The park dwell fits its budget with the stabilization slack B11 keeps.
        self.assertGreaterEqual(p.orbit.park_timeout - p.orbit.park_dwell, 420.0)
        self.assertGreater(p.orbit.landed_timeout, p.orbit.landed_dwell)

    def test_the_spec_buys_the_walk_then_flies_once_and_recovers_the_flyer(self):
        spec = _spec(CS7_SPEC)
        self.assertEqual("fixtures/saves/cs-career-mun4", spec["fixture"]["saveTemplate"])
        steps = spec["driver"]["steps"]
        self.assertEqual(1, sum(1 for s in steps if s.get("phase") == "mission"))
        mission = next(i for i, s in enumerate(steps) if s.get("phase") == "mission")
        launch = steps[mission - 1]
        self.assertEqual("LaunchFromEditor", launch["cmd"])
        recover = steps[mission + 1]
        self.assertEqual("Recover", recover["cmd"])
        self.assertEqual("${%s.pid}" % launch["label"], recover["args"]["pid"])
        self.assertEqual("CS Mun Solar Lander", steps[mission - 2]["args"]["craft"])
        # The ladder is a chain: CS-6b buys the walk on CS-6's save, CS-6c the power's
        # research on CS-6b's; CS-7 flies from CS-6c's produced save and runs no KSC
        # step of its own.
        self.assertFalse(any(s.get("cmd") == "KscAction" for s in steps[:mission]))
        walk = [s["args"] for s in _spec(CS6B_SPEC)["driver"]["steps"]
                if s.get("cmd") == "KscAction"]
        self.assertEqual([{"action": "upgrade-facility",
                           "facility": "SpaceCenter/AstronautComplex"},
                          {"action": "research-node", "node": "advRocketry"}], walk)
        power = [s["args"] for s in _spec(CS6C_SPEC)["driver"]["steps"]
                 if s.get("cmd") == "KscAction"]
        self.assertEqual([{"action": "research-node", "node": "basicScience"},
                          {"action": "research-node", "node": "electrics"}], power)
        self.assertFalse(any(s.get("cmd") == "CommitTree" and s.get("expect") == "OK"
                             for s in steps))

    def test_the_milestone_pins(self):
        contracts = _spec(CS7_SPEC)["expectations"]["logContracts"]
        required = contracts["required"]
        lines = [r for r in required if r.startswith("Milestone enriched: ")]
        for mid in ("Mun/Landing", "Mun/SurfaceEVA", "Mun/FlagPlant",
                    "Mun/ReturnFromSurface"):
            self.assertTrue(any(l.startswith("Milestone enriched: '%s' " % mid)
                                for l in lines), mid)
        for line in lines:
            self.assertRegex(line, r"^Milestone enriched: '[A-Z][A-Za-z]+/[A-Za-z]+'")
        forbidden = contracts["forbidden"]
        bare = re.compile(forbidden[0])
        self.assertTrue(bare.search("Milestone enriched: 'FlagPlant' funds=1 rep=1 sci=1"))
        self.assertFalse(bare.search("Milestone enriched: 'Mun/FlagPlant' funds=1"))
        for mid in ("Spacewalk", "Science"):
            self.assertTrue(bare.search("Milestone enriched: '%s' funds=1" % mid), mid)
        repaid = re.compile(forbidden[1])
        # CS-5's and CS-6's, and CS-6c's in-space EVA and first Mun science.
        for mid in ("Mun/Flyby", "Mun/Orbit", "Mun/ReturnFromOrbit", "Mun/ReturnFromFlyBy",
                    "Mun/Spacewalk", "Mun/Science", "Kerbin/Science"):
            self.assertTrue(repaid.search("Milestone enriched: '%s' funds=0" % mid), mid)
        for mid in ("Mun/Landing", "Mun/SurfaceEVA", "Mun/FlagPlant",
                    "Mun/ReturnFromSurface"):
            self.assertFalse(repaid.search("Milestone enriched: '%s' funds=0" % mid), mid)
        # The rollout regex is the craft's, never the ground-truth Flea's.
        rollout = re.compile(next(r for r in required if "VesselRollout" in r
                                  and "2932" not in r))
        self.assertFalse(rollout.search("Game state: FundsChanged -2932 (VesselRollout)"))
        # The staging cut's predicted 14327 (builder 14292 + the +35 every CS craft
        # measured); never the fuel cut's 13127, the outrigger cut's 13302 nor the first
        # solar cut's 13452.
        self.assertTrue(rollout.search("Game state: FundsChanged -14327 (VesselRollout)"))
        self.assertFalse(rollout.search("Game state: FundsChanged -13127 (VesselRollout)"))
        self.assertFalse(rollout.search("Game state: FundsChanged -13302 (VesselRollout)"))
        self.assertFalse(rollout.search("Game state: FundsChanged -13452 (VesselRollout)"))
        # The seam's own completion lines, as the C# writes them.
        exit_re = re.compile(next(r for r in required if r.startswith("evaexit complete")))
        self.assertTrue(exit_re.search("evaexit complete kerbal=Jebediah Kerman "
                                       "evaPid=123 released=true standoff=off"))


class RunnerRebindTests(unittest.TestCase):
    class _MechJeb:
        def __init__(self, raise_on_read=False):
            self._raise = raise_on_read
            self.reads = 0

        @property
        def ascent_autopilot(self):
            self.reads += 1
            if self._raise:
                raise RuntimeError("no MechJeb core on the active vessel")
            return "fresh-handle"

    class _Vessel:
        control = object()

    class _Conn:
        class _Sc:
            pass
        space_center = _Sc()

    def setUp(self):
        self._Conn.space_center.active_vessel = self._Vessel()

    def _perform(self, mj):
        ctrl = mission_runner.KrpcMissionControl(use_mechjeb=True)
        ctrl._mechjeb = mj
        ctrl._ascent = "launch-handle"
        ctrl._conn = self._Conn()
        lines = []
        orig = mission_runner._stdout_sink
        mission_runner._stdout_sink = lines.append
        try:
            ctrl.perform(Action(mlib.ACTION_MJ_REBIND_ASCENT))
        finally:
            mission_runner._stdout_sink = orig
        return ctrl, lines

    def test_the_handle_is_re_read(self):
        ctrl, lines = self._perform(self._MechJeb())
        self.assertEqual("fresh-handle", ctrl._ascent)
        self.assertTrue(any("re-bound" in l for l in lines), lines)

    def test_a_failed_read_keeps_the_launch_handle(self):
        ctrl, lines = self._perform(self._MechJeb(raise_on_read=True))
        self.assertEqual("launch-handle", ctrl._ascent)
        self.assertTrue(any("rebind failed" in l for l in lines), lines)


# The base commit 2d0bc512e's trace digests (before the ascent-coast wheel release):
# B5 over B13's landing fixture, mor over CS-6's full flight, msc over CS-6c's, and the
# composed mlr machine's ACTION stream over CS-7's with the release off. A change to
# any of those machines moves its digest; re-pin only for a deliberate change to it.
# Re-pinned 2026-11-06 for new fields only (B5Params transfer_node_wait_warp,
# correction_coarse_throttle, correction_fine_dv; B5State corr_coarse): the traces with
# those fields' default reprs removed hash to the old pins.
# Re-pinned 2026-11-10 for new fields only (B5Params landed_surface_class_mark; B5State
# landed_speed_window, landed_surface_class, landed_class_min_speed,
# landed_class_max_speed, surface_class_mark_result): with those fields' default reprs
# removed, the three traces hash to the previous pins (2d7b786a..., 5ee53bde...,
# 3858f43d...).
# Re-pinned 2026-11-15 for one new field only (B5Params escape_extra_park_orbits): with
# its default repr removed the trace hashes to the previous pin fbf99b5c...b65c.
# Re-pinned 2026-12-21 for new fields only (B5Params descent_air_floor, park_rails_dwell): with their
# default repr removed the trace hashes to the previous pin fd4d3260...7acb.
B5_LANDING_TRACE_DIGEST = "bf0df79b3ddc4f1f43c8fdd0f176b8b6bfc7ad6fd5facdcecdb56397be3383b0"
# Re-pinned 2026-11-15 for one new field only (B5Params escape_extra_park_orbits): with
# its default repr removed the trace hashes to the previous pin 9bae0487...78e8.
# Re-pinned 2026-11-17 for new fields only (B4Params start_in_orbit, start_body,
# start_min_periapsis, start_debounce_frames, start_gate_max_frames, landing_body; B4State
# start_streak, start_gate_frames, start_entry_body / _situation / _periapsis / _apoapsis,
# LAY-1's orbit-start opt-in): with those fields' default reprs removed the trace hashes
# to the previous pin 5ddd95e5...8c75.
# Re-pinned 2026-12-21 for new fields only (B5Params descent_air_floor, park_rails_dwell): with their
# default repr removed the trace hashes to the previous pin dc848442...e34b.
# Re-pinned 2026-12-24 for the reentry turn (B4Params.shield_forward, set on every Mun
# return): with it off and its fields' reprs removed the trace hashes to the previous pin
# 8227a4eb...0d4a.
MOR_TRACE_DIGEST = "7d6a142434f53914256c84c123ba2519080833ab74b3b0114b6ea90ee1a7b64e"
# Re-pinned 2026-11-15 for one new field only (B5Params escape_extra_park_orbits): with
# its default repr removed the trace hashes to the previous pin 048c388f...90ae.
# Re-pinned 2026-11-17 for new fields only (B4Params start_in_orbit, start_body,
# start_min_periapsis, start_debounce_frames, start_gate_max_frames, landing_body; B4State
# start_streak, start_gate_frames, start_entry_body / _situation / _periapsis / _apoapsis,
# LAY-1's orbit-start opt-in): with those fields' default reprs removed the trace hashes
# to the previous pin e6849f99...2221.
# Re-pinned 2026-12-21 for new fields only (B5Params descent_air_floor, park_rails_dwell): with their
# default repr removed the trace hashes to the previous pin dc49c7fc...c258.
# Re-pinned 2026-12-24 for the reentry turn (B4Params.shield_forward, set on every Mun
# return): with it off and its fields' reprs removed the trace hashes to the previous pin
# 2400a0f8...abd9.
MSC_TRACE_DIGEST = "5c21993c10f4c942a2cd1760bc23c8c6d90f53050fa6df1f45acc2506fbb4b16"
# Re-pinned 2026-12-24 for the reentry turn (B4Params.shield_forward, set on every Mun
# return): with it off and its fields' reprs removed the trace hashes to the previous pin
# 19c29a55...2f67.
MLR_RELEASE_OFF_ACTIONS_DIGEST = (
    "a6073a99fa2b14a28e32db58ee24675e4a7cd5828dd85331404a04c4f4c90dac")

_COAST_TARGET = 80000.0
RELEASE_PARAMS = {"ascentCoastWheelRelease": True, "ascentCoastWheelFloorMeters": 40000,
                  "ascentCoastWheelCeilingMeters": 70000,
                  "targetApoapsisMeters": _COAST_TARGET, "apoErrorMeters": 5000}


def _release_params(**over):
    return mlib.mlr_params_from_dict(dict(PARAMS, **dict(RELEASE_PARAMS, **over)))


def _coast(ut, altitude, apoapsis=_COAST_TARGET + 44.0, **kw):
    fields = dict(ut=ut, body="Kerbin", situation="SUB_ORBITAL", altitude=altitude,
                  apoapsis=apoapsis, periapsis=-90000.0, electric_charge=140.0,
                  liquid_fuel=520.0, mj_autopilot_enabled=True)
    fields.update(kw)
    return snap(**fields)


def _in_mj_ascent(params):
    """An mlr state whose delegated B5 machine is in MJ-ASCENT since UT 1000."""
    st = mlib.mlr_initial_state(params)
    flight = dataclasses.replace(st.flight, phase=mlib.B5_MJ_ASCENT,
                                 phase_entry_ut=1000.0,
                                 phases_reached=(mlib.B5_PRELAUNCH, mlib.B5_MJ_ASCENT))
    return dataclasses.replace(st, flight=flight, phase=mlib.B5_MJ_ASCENT,
                               phase_entry_ut=1000.0,
                               phases_reached=(mlib.B5_PRELAUNCH, mlib.B5_MJ_ASCENT))


def _wheel_actions(actions):
    return [a for a in actions if a.kind == mlib.ACTION_SET_REACTION_WHEELS]


class AscentCoastWheelReleaseTests(unittest.TestCase):
    def _verdict(self, frame, released=False, used=False, phase=mlib.B5_MJ_ASCENT,
                 params=None):
        return mlib.mlr_wheel_release_verdict(params or _release_params(), phase,
                                              released, used, frame)

    def test_off_by_default(self):
        p = _params()
        self.assertFalse(p.wheel_release)
        self.assertEqual("", mlib.mlr_wheel_release_verdict(
            p, mlib.B5_MJ_ASCENT, False, False, _coast(1100.0, 55000.0)))

    def test_the_first_coasting_frame_releases(self):
        self.assertEqual(mlib.MLR_WHEELS_RELEASE, self._verdict(_coast(1100.0, 55000.0)))
        # At the floor exactly, and at the target apoapsis exactly.
        self.assertEqual(mlib.MLR_WHEELS_RELEASE, self._verdict(_coast(1100.0, 40000.0)))
        self.assertEqual(mlib.MLR_WHEELS_RELEASE,
                         self._verdict(_coast(1100.0, 55000.0, apoapsis=_COAST_TARGET)))

    def test_nothing_releases_outside_the_coast_window(self):
        for frame, why in (
                (_coast(1100.0, 39999.0), "under the floor"),
                (_coast(1100.0, 70000.0), "at the ceiling"),
                (_coast(1100.0, 55000.0, apoapsis=_COAST_TARGET - 1.0), "still burning"),
                (_coast(1100.0, 55000.0, node_count=1), "a node is planned"),
                (_coast(1100.0, float("nan")), "altitude unreadable"),
                (_coast(1100.0, 55000.0, apoapsis=float("nan")), "apoapsis unreadable")):
            with self.subTest(why=why):
                self.assertEqual("", self._verdict(frame))
        self.assertEqual("", self._verdict(_coast(1100.0, 55000.0),
                                           phase=mlib.B5_CIRCULARIZE))

    def test_one_release_per_flight(self):
        self.assertEqual("", self._verdict(_coast(1100.0, 55000.0), used=True))

    def test_each_restore_by_name(self):
        for frame, phase, want in (
                (_coast(1200.0, 70000.0), mlib.B5_MJ_ASCENT, mlib.MLR_WHEELS_RESTORE_CEILING),
                (_coast(1200.0, 60000.0, node_count=1), mlib.B5_MJ_ASCENT,
                 mlib.MLR_WHEELS_RESTORE_NODE),
                (_coast(1200.0, 60000.0, apoapsis=74999.0), mlib.B5_MJ_ASCENT,
                 mlib.MLR_WHEELS_RESTORE_APOAPSIS),
                (_coast(1200.0, 60000.0), mlib.B5_CIRCULARIZE, mlib.MLR_WHEELS_RESTORE_PHASE)):
            with self.subTest(want=want):
                self.assertEqual(want, self._verdict(frame, released=True, used=True,
                                                     phase=phase))

    def test_a_released_coast_holds_through_a_drag_dip_and_a_blank_frame(self):
        for frame in (_coast(1200.0, 60000.0, apoapsis=75000.0),
                      _coast(1200.0, float("nan"), apoapsis=float("nan"))):
            self.assertEqual("", self._verdict(frame, released=True, used=True))

    def test_the_params_refuse_a_window_above_the_apoapsis(self):
        for over in ({"ascentCoastWheelCeilingMeters": 80000},
                     {"ascentCoastWheelFloorMeters": 70000},
                     {"ascentCoastWheelFloorMeters": 0}):
            with self.subTest(over=over):
                with self.assertRaises(ValueError):
                    _release_params(**over)
        # Off, the window is never read.
        mlib.mlr_params_from_dict(dict(PARAMS, ascentCoastWheelCeilingMeters=90000))

    def test_the_composer_keeps_b5s_actions_and_adds_one_off_one_on(self):
        p = _release_params()
        st = _in_mj_ascent(p)
        b5 = st.flight
        frames = [_coast(1100.0, 30000.0, apoapsis=60000.0),     # burning: nothing
                  _coast(1150.0, 53000.0),                       # coast: released
                  _coast(1160.0, 60000.0),                       # held
                  _coast(1190.0, 70400.0),                       # ceiling: back on
                  _coast(1200.0, 72000.0),                       # nothing (latched)
                  _coast(1210.0, 55000.0)]                       # never a second release
        wheels = []
        for frame in frames:
            st, got = mlib.mlr_decide(st, frame)
            b5, want = mlib.b5_decide(b5, frame)
            self.assertEqual(want, [a for a in got
                                    if a.kind != mlib.ACTION_SET_REACTION_WHEELS])
            self.assertEqual(b5, st.flight)
            wheels.append([a.value for a in _wheel_actions(got)])
        self.assertEqual([[], [0.0], [], [1.0], [], []], wheels)
        self.assertEqual(1150.0, st.wheels_release_ut)
        self.assertEqual(1190.0, st.wheels_restore_ut)
        self.assertEqual(mlib.MLR_WHEELS_RESTORE_CEILING, st.wheels_restore_reason)
        self.assertFalse(st.wheels_released)
        row = {r.name: r for r in mlib.evaluate_mlr_assertions([], p, st)}[
            "ascendedToTargetOrbit"]
        self.assertEqual(1150.0, row.detail["kerbinCoastWheelsReleasedUt"])
        self.assertEqual(1190.0, row.detail["kerbinCoastWheelsRestoredUt"])
        self.assertEqual("ceiling", row.detail["kerbinCoastWheelsRestoreReason"])

    def test_b5_leaving_the_ascent_brings_the_wheels_back_on_that_frame(self):
        p = _release_params()
        st = _in_mj_ascent(p)
        st, got = mlib.mlr_decide(st, _coast(1150.0, 53000.0))
        self.assertEqual([0.0], [a.value for a in _wheel_actions(got)])
        # MechJeb reports its ascent complete with the apoapsis in the window: B5 hands
        # to CIRCULARIZE and the composer restores on the same frame.
        st, got = mlib.mlr_decide(st, _coast(1160.0, 60000.0, mj_ascent_complete=True))
        self.assertEqual(mlib.B5_CIRCULARIZE, st.flight.phase)
        self.assertIn(mlib.ACTION_MJ_EXECUTE_CIRCULARIZATION, _kinds(got))
        self.assertEqual([1.0], [a.value for a in _wheel_actions(got)])
        self.assertEqual(mlib.MLR_WHEELS_RESTORE_PHASE, st.wheels_restore_reason)

    def test_the_release_never_fires_on_the_mun(self):
        # The Mun ascent is mlr's own block, never B5's MJ-ASCENT: no wheel action there.
        p = _release_params()
        st = _at(mlib.MLR_ASCENT, mlib.MLR_ASCENT, params=p, ascent_engaged=True,
                 ascent_lifted=True)
        _, got = mlib.mlr_decide(st, _lander(50100.0, mj_autopilot_enabled=True,
                                             situation="SUB_ORBITAL", altitude=50000.0,
                                             apoapsis=90000.0))
        self.assertEqual([], _wheel_actions(got))

    def test_the_whole_flight_with_the_release_on_is_b13s_with_two_wheel_actions_at_most(self):
        off = mlib.mlr_initial_state(mlib.mlr_params_from_dict(PLAIN_PARAMS))
        on = mlib.mlr_initial_state(mlib.mlr_params_from_dict(dict(PLAIN_PARAMS,
                                                                    **RELEASE_PARAMS)))
        count = 0
        for frame in _whole_flight():
            off, want = mlib.mlr_decide(off, frame)
            on, got = mlib.mlr_decide(on, frame)
            count += len(_wheel_actions(got))
            self.assertEqual(want, [a for a in got
                                    if a.kind != mlib.ACTION_SET_REACTION_WHEELS])
        self.assertLessEqual(count, 2)
        self.assertTrue(on.done)
        self.assertIsNone(on.verdict)


def _actions_digest(decide, state, frames):
    out = []
    for f in frames:
        state, acts = decide(state, f)
        out.append(repr(acts))
    return hashlib.sha256("\n".join(out).encode("utf-8")).hexdigest()


def _trace_digest(decide, state, frames, evaluate):
    out = []
    for f in frames:
        state, acts = decide(state, f)
        out.append(repr(acts))
        out.append(state_text(state))
    out.append(repr(evaluate([], state.params, state)))
    return hashlib.sha256("\n".join(out).encode("utf-8")).hexdigest()


CLASSIC_PATH = {"mjClassicTurnStartAltitudeMeters": 1000,
                "mjClassicTurnStartVelocityMps": 90,
                "mjClassicTurnEndAltitudeMeters": 80000,
                "mjClassicTurnShapeExponent": 0.55,
                "mjClassicTurnEndAngleDeg": 0}


class ClassicPathTests(unittest.TestCase):
    """CS-7's loft: the classic-path setters, written after the career setters and
    before the engage, only when the keys are set."""

    def _launch(self, p):
        return mlib.mlr_decide(mlib.mlr_initial_state(p),
                               snap(ut=5.0, situation="PRE_LAUNCH", body="Kerbin"))[1]

    def test_absent_keys_set_nothing(self):
        p = _params()
        self.assertIsNone(p.classic_path)
        self.assertNotIn(mlib.ACTION_MJ_SET_AUTO_PATH, _kinds(self._launch(p)))

    def test_the_setters_go_in_order_before_the_engage(self):
        actions = self._launch(_params(**CLASSIC_PATH))
        self.assertEqual([mlib.ACTION_MJ_SET_TARGET_APOAPSIS, mlib.ACTION_MJ_ENABLE_AUTOSTAGE,
                          mlib.ACTION_MJ_SET_ASCENT_TYPE, mlib.ACTION_MJ_SET_AUTOSTAGE_LIMIT,
                          mlib.ACTION_MJ_SET_AUTO_PATH,
                          mlib.ACTION_MJ_SET_TURN_START_ALTITUDE,
                          mlib.ACTION_MJ_SET_TURN_START_VELOCITY,
                          mlib.ACTION_MJ_SET_TURN_END_ALTITUDE,
                          mlib.ACTION_MJ_SET_TURN_SHAPE_EXPONENT,
                          mlib.ACTION_MJ_SET_TURN_END_ANGLE,
                          mlib.ACTION_MJ_ENGAGE_ASCENT], _kinds(actions))
        values = [a.value for a in actions if a.kind in (
            mlib.ACTION_MJ_SET_AUTO_PATH,) + tuple(k for _, k in mlib.MJ_CLASSIC_PATH_KEYS)]
        self.assertEqual([0.0, 1000.0, 90.0, 80000.0, 0.55, 0.0], values)

    def test_the_cs7_spec_sets_the_loft(self):
        p = mlib.mlr_params_from_dict(_spec(CS7_SPEC)["driver"]["missionParams"])
        self.assertEqual((1000.0, 90.0, 80000.0, 0.55, 0.0), p.classic_path)

    def test_refusals(self):
        partial = dict(CLASSIC_PATH)
        del partial["mjClassicTurnEndAngleDeg"]
        bad = (partial,
               dict(CLASSIC_PATH, ascentType=None),
               dict(CLASSIC_PATH, ascentType=1),
               dict(CLASSIC_PATH, mjEngageConfirmFrames=0),
               dict(CLASSIC_PATH, mjClassicTurnShapeExponent=0.0),
               dict(CLASSIC_PATH, mjClassicTurnShapeExponent=1.2),
               dict(CLASSIC_PATH, mjClassicTurnStartAltitudeMeters=80000),
               dict(CLASSIC_PATH, mjClassicTurnEndAngleDeg=90),
               dict(CLASSIC_PATH, mjClassicTurnStartVelocityMps=-1))
        for over in bad:
            with self.assertRaises(ValueError, msg=over):
                _params(**over)

    def test_the_path_is_restored_once_past_the_kerbin_ascent(self):
        st = mlib.mlr_initial_state(_params(**CLASSIC_PATH))
        for phase in mlib.MLR_CLASSIC_PATH_PHASES:
            at = dataclasses.replace(st, flight=dataclasses.replace(st.flight, phase=phase))
            self.assertEqual((at, []), mlib.mlr_classic_path_restore_step(at))
        past = dataclasses.replace(st, flight=dataclasses.replace(
            st.flight, phase=mlib.B5_ORBIT))
        done, actions = mlib.mlr_classic_path_restore_step(past)
        self.assertEqual([mlib.ACTION_MJ_RESTORE_CLASSIC_PATH], _kinds(actions))
        self.assertTrue(done.classic_path_restored)
        self.assertEqual([], mlib.mlr_classic_path_restore_step(done)[1])
        plain = mlib.mlr_initial_state(_params())
        plain = dataclasses.replace(plain, flight=dataclasses.replace(
            plain.flight, phase=mlib.B5_ORBIT))
        self.assertEqual([], mlib.mlr_classic_path_restore_step(plain)[1])

    def test_only_mlr_carries_the_path(self):
        for cls in (mlib.MfrParams, mlib.MorParams, mlib.MscParams):
            self.assertNotIn("classic_path", {f.name for f in dataclasses.fields(cls)})
        self.assertEqual([], mlib.mj_classic_path_actions(None))


class _ClassicAscent(object):
    """A fake AscentAutopilot for the classic-path setters: sticky (or not) values,
    the two get-only auto altitudes, and an optional raise on one property."""

    def __init__(self, sticky=True, raises_on=None):
        object.__setattr__(self, "_sticky", sticky)
        object.__setattr__(self, "_raises_on", raises_on)
        object.__setattr__(self, "enabled", False)
        object.__setattr__(self, "auto_path", True)
        object.__setattr__(self, "auto_turn_start_altitude", 3500.0)
        object.__setattr__(self, "auto_turn_end_altitude", 59500.0)
        for name in ("turn_start_altitude", "turn_start_velocity", "turn_end_altitude",
                     "turn_shape_exponent", "turn_end_angle"):
            object.__setattr__(self, name, 0.4 if name == "turn_shape_exponent" else 0.0)

    def __setattr__(self, name, value):
        if name == self._raises_on:
            raise RuntimeError("no such property")
        if self._sticky or name == "enabled":
            object.__setattr__(self, name, value)


class RunnerClassicPathTests(unittest.TestCase):
    def setUp(self):
        self.lines = []
        self._saved = mission_runner._stdout_sink
        mission_runner._stdout_sink = self.lines.append
        self.control = mission_runner.KrpcMissionControl(use_mechjeb=True, client_name="t")
        self.control._conn = types.SimpleNamespace(space_center=types.SimpleNamespace(
            active_vessel=types.SimpleNamespace(control=types.SimpleNamespace())))

    def tearDown(self):
        mission_runner._stdout_sink = self._saved

    def _fly(self, ascent):
        self.control._ascent = ascent
        for a in mlib.mj_classic_path_actions((1000.0, 90.0, 80000.0, 0.55, 0.0)):
            self.control.perform(a)
        self.control.perform(Action(mlib.ACTION_MJ_ENGAGE_ASCENT))

    def test_the_values_read_back_and_the_engage_runs(self):
        ascent = _ClassicAscent()
        self._fly(ascent)
        self.assertEqual("", self.control._mj_config_refusal)
        self.assertFalse(ascent.auto_path)
        self.assertEqual((1000.0, 90.0, 80000.0, 0.55, 0.0),
                         (ascent.turn_start_altitude, ascent.turn_start_velocity,
                          ascent.turn_end_altitude, ascent.turn_shape_exponent,
                          ascent.turn_end_angle))
        self.assertTrue(ascent.enabled)
        self.assertTrue(any("auto_turn_start_altitude=3500.0 auto_turn_end_altitude=59500.0"
                            in l for l in self.lines), self.lines)
        self.assertTrue(any("turn_shape_exponent=0.55 (read back confirmed)" in l
                            for l in self.lines), self.lines)

    def test_the_restore_writes_the_originals_back(self):
        ascent = _ClassicAscent()
        self._fly(ascent)
        self.control.perform(Action(mlib.ACTION_MJ_RESTORE_CLASSIC_PATH))
        self.assertTrue(ascent.auto_path)
        self.assertEqual((0.0, 0.0, 0.0, 0.4, 0.0),
                         (ascent.turn_start_altitude, ascent.turn_start_velocity,
                          ascent.turn_end_altitude, ascent.turn_shape_exponent,
                          ascent.turn_end_angle))
        self.assertTrue(any("classic path restored for ascent done" in l
                            for l in self.lines), self.lines)
        self.assertEqual({}, self.control._mj_classic_restore)

    def test_close_restores_a_loft_the_flight_never_undid(self):
        ascent = _ClassicAscent()
        self._fly(ascent)
        self.control._conn.close = lambda: None
        self.control.close()
        self.assertTrue(ascent.auto_path)
        self.assertTrue(any("classic path restored for mission end" in l
                            for l in self.lines), self.lines)

    def test_a_value_that_does_not_stick_withholds_the_engage(self):
        ascent = _ClassicAscent(sticky=False)
        self._fly(ascent)
        self.assertIn("auto_path READ BACK as True, not False",
                      self.control._mj_config_refusal)
        self.assertFalse(ascent.enabled)
        self.assertTrue(any("REFUSING to engage" in l for l in self.lines), self.lines)

    def test_a_setter_that_raises_withholds_the_engage(self):
        ascent = _ClassicAscent(raises_on="turn_shape_exponent")
        self._fly(ascent)
        self.assertIn("mj_set_turn_shape_exponent set FAILED",
                      self.control._mj_config_refusal)
        self.assertFalse(ascent.enabled)


class OtherMachinesAreUnchangedTests(unittest.TestCase):
    """The release lives in the composer only: B5, mor and msc trace frame for frame as
    on the base commit, and mlr's own action stream is unchanged with the flag off."""

    def test_b5_over_b13s_landing_fixture(self):
        p = mlib.mlr_params_from_dict(PLAIN_PARAMS)

        def rows(frames, params, state):
            return mlib.evaluate_b5_assertions(
                frames, params, phases_reached=tuple(state.phases_reached),
                min_target_altitude=state.min_target_altitude, state=state)
        self.assertEqual(B5_LANDING_TRACE_DIGEST, _trace_digest(
            mlib.b5_decide, mlib.b5_initial_state(p.orbit), _landing_frames(), rows))

    def test_mor_and_msc_over_their_full_flights(self):
        import test_b11_mun_orbit_return as t11
        import test_b11_mun_science_return as tsc
        st = mlib.mor_initial_state(mlib.mor_params_from_dict(t11.PLAIN_PARAMS))
        self.assertEqual(MOR_TRACE_DIGEST, _trace_digest(
            mlib.mor_decide, st, t11.FullFlightTests()._frames(),
            mlib.evaluate_mor_assertions))
        st = mlib.msc_initial_state(mlib.msc_params_from_dict(tsc.PLAIN_PARAMS))
        self.assertEqual(MSC_TRACE_DIGEST, _trace_digest(
            mlib.msc_decide, st, tsc._whole_flight(), mlib.evaluate_msc_assertions))

    def test_mlr_with_the_release_off_emits_what_it_emitted(self):
        st = mlib.mlr_initial_state(mlib.mlr_params_from_dict(PLAIN_PARAMS))
        self.assertEqual(MLR_RELEASE_OFF_ACTIONS_DIGEST,
                         _actions_digest(mlib.mlr_decide, st, _whole_flight()))


class RunnerReactionWheelTests(unittest.TestCase):
    class _Wheel:
        def __init__(self, raise_on_set=False):
            self._raise = raise_on_set
            self._active = True

        @property
        def active(self):
            return self._active

        @active.setter
        def active(self, value):
            if self._raise:
                raise RuntimeError("wheel is broken")
            self._active = value

    def _perform(self, wheels, value):
        class _Parts:
            reaction_wheels = wheels

        class _Vessel:
            control = object()
            parts = _Parts()

        class _Sc:
            active_vessel = _Vessel()

        class _Conn:
            space_center = _Sc()

        ctrl = mission_runner.KrpcMissionControl(use_mechjeb=True)
        ctrl._conn = _Conn()
        lines = []
        orig = mission_runner._stdout_sink
        mission_runner._stdout_sink = lines.append
        try:
            ctrl.perform(Action(mlib.ACTION_SET_REACTION_WHEELS, value,
                                text="ascent coast: wheels released"))
        finally:
            mission_runner._stdout_sink = orig
        return lines

    def test_every_wheel_is_set_and_read_back(self):
        wheels = [self._Wheel(), self._Wheel()]
        lines = self._perform(wheels, 0.0)
        self.assertEqual([False, False], [w.active for w in wheels])
        self.assertTrue(any("set active=False on 2 of 2 reaction wheel(s), 2 read back"
                            in l for l in lines), lines)

    def test_a_wheel_that_refuses_does_not_cost_the_others(self):
        wheels = [self._Wheel(raise_on_set=True), self._Wheel()]
        lines = self._perform(wheels, 0.0)
        self.assertFalse(wheels[1].active)
        self.assertTrue(any("on 1 of 2 reaction wheel(s), 1 read back" in l
                            for l in lines), lines)

    def test_the_action_needs_a_vessel(self):
        self.assertNotIn(mlib.ACTION_SET_REACTION_WHEELS, mlib.VESSEL_FREE_ACTION_KINDS)


if __name__ == "__main__":
    unittest.main()
