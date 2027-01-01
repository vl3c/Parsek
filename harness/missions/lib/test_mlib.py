"""Unit tests for mlib.py, the pure mission-side decision library of M-B1.

Runnable with the stdlib runner only (NO pytest, NO kRPC, NO KSP, NO network)::

    cd harness && python -m unittest discover -s missions/lib -q

Each test names the regression it guards (design Test Plan "Pure unit tests").
The phase machines are driven over SCRIPTED telemetry snapshots; the assertion
evaluators over hand-built frame sequences; nothing here imports krpc or touches
the venv, so the whole suite runs on the base interpreter.
"""

import math
import os
import re
import tomllib
import unittest
from dataclasses import dataclass, fields, replace
from typing import Optional

import mlib
from mlib import Action, TelemetrySnapshot

# harness/ root: this file lives at harness/missions/lib/test_mlib.py, so three
# parents up. Used by the one cell that cross-checks a declared handoff contract
# against the REAL scenario spec's step list (a contract naming a step the harness
# does not drive would be a disclosure nobody can act on).
HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))


def snap(**kw):
    """Terse TelemetrySnapshot builder (defaults are benign: fuel present, not
    descending, 1x warp)."""
    return TelemetrySnapshot(**kw)


B1_PARAMS = mlib.B1Params(
    throttle=1.0,
    chute_arm_max_rate=30.0,
    chute_full_deploy_alt=2500.0,
    ascent_timeout=90.0,
    coast_timeout=180.0,
    descent_timeout=240.0,
    landed_situations=("LANDED", "SPLASHED"),
    apoapsis_window=(6000.0, 30000.0),
)

B2_PARAMS = mlib.B2Params(
    target_apoapsis=80000.0,
    target_periapsis=80000.0,
    apo_error=5000.0,
    peri_error=5000.0,
    eccentricity_max=0.02,
    inclination_error=2.0,
    ascent_timeout=420.0,
    circularize_timeout=300.0,
    launch_site_latitude=0.0,
)


def drive_b1(state, frames):
    """Feed a list of snapshots through b1_decide, returning
    (final_state, [actions_per_frame])."""
    per_frame = []
    for f in frames:
        state, actions = mlib.b1_decide(state, f)
        per_frame.append(actions)
    return state, per_frame


def drive_b2(state, frames):
    per_frame = []
    for f in frames:
        state, actions = mlib.b2_decide(state, f)
        per_frame.append(actions)
    return state, per_frame


def _b1_params_with_limit(limit):
    """B1_PARAMS with a custom frozen_sample_limit (frozen dataclasses expose
    __dict__, the spread pattern the existing tests use)."""
    return B1_PARAMS.__class__(**{**B1_PARAMS.__dict__, "frozen_sample_limit": limit})


def _b2_params_with_limit(limit):
    return B2_PARAMS.__class__(**{**B2_PARAMS.__dict__, "frozen_sample_limit": limit})


def _b1_descent_state(params, **overrides):
    """A B1State pinned in DESCENT for the frozen-telemetry tests."""
    base = mlib.b1_initial_state(params)
    fields = {**base.__dict__, "phase": mlib.B1_DESCENT, "phase_entry_ut": 0.0}
    fields.update(overrides)
    return base.__class__(**fields)


# Bit-identical (dead/stale-vessel) fields a frozen run repeats while UT advances.
_FROZEN_FIELDS = dict(altitude=1000.0, vertical_speed=-5.0, apoapsis=14000.0, periapsis=500.0)


def _frozen_frames(n, start_ut=1.0, **field_overrides):
    """``n`` snapshots with advancing UT and IDENTICAL other fields -- the stalled
    dead-vessel telemetry the detector must catch."""
    fields = {**_FROZEN_FIELDS, **field_overrides}
    return [snap(ut=start_ut + i, **fields) for i in range(n)]


# ---------------------------------------------------------------------------
# B1 phase state machine.
# ---------------------------------------------------------------------------


class B1MachineTests(unittest.TestCase):
    """Guards the B1 pad-hop machine (design "Mission B1"): the machine must
    throttle+stage at start, cut throttle only when fuel is spent, arm the chute at
    the apoapsis crossing WHILE STILL SLOW, and detect landing -- a mis-wired
    transition (early throttle cut, chute during ascent, missed landing) would
    hang a real mission to its budget and flake."""

    def test_prelaunch_emits_throttle_and_stage_then_ascent(self):
        # Regression: the FIRST decision must throttle up and activate the stage
        # (the launch transition auto-record hangs off), and enter ASCENT.
        state = mlib.b1_initial_state(B1_PARAMS)
        new, actions = mlib.b1_decide(state, snap(ut=0.0))
        self.assertEqual(new.phase, mlib.B1_ASCENT)
        self.assertEqual(actions, [Action(mlib.ACTION_SET_THROTTLE, 1.0),
                                   Action(mlib.ACTION_ACTIVATE_STAGE)])
        self.assertEqual(new.phase_entry_ut, 0.0)

    def test_ascent_holds_until_fuel_exhausted_then_cuts_throttle(self):
        # Regression: throttle must NOT be cut while fuel is burning (an early cut
        # would abort the hop short of the apoapsis window).
        state = mlib.b1_initial_state(B1_PARAMS)
        state, _ = mlib.b1_decide(state, snap(ut=0.0))
        # fuel still present -> stay in ASCENT, no actions
        state, actions = mlib.b1_decide(state, snap(ut=1.0, stage_solid_fuel=50.0))
        self.assertEqual(state.phase, mlib.B1_ASCENT)
        self.assertEqual(actions, [])
        # fuel exhausted -> cut throttle, enter COAST
        state, actions = mlib.b1_decide(state, snap(ut=5.0, stage_solid_fuel=0.0))
        self.assertEqual(state.phase, mlib.B1_COAST)
        self.assertEqual(actions, [Action(mlib.ACTION_CUT_THROTTLE, 0.0)])

    def test_full_happy_path_transitions_and_chute(self):
        # Regression: the whole PRELAUNCH->...->LANDED walk with the chute armed
        # exactly once, at the apoapsis crossing, on the SAME frame COAST ends.
        state = mlib.b1_initial_state(B1_PARAMS)
        frames = [
            snap(ut=0.0),                                          # PRELAUNCH->ASCENT
            snap(ut=2.0, stage_solid_fuel=10.0, apoapsis=5000.0),   # ASCENT
            snap(ut=6.0, stage_solid_fuel=0.0, apoapsis=14000.0),   # ASCENT->COAST
            snap(ut=10.0, vertical_speed=20.0, apoapsis=14200.0),   # COAST (rising)
            # COAST->DESCENT and, on the SAME frame, the arm (|vs| 5 <= 30).
            snap(ut=20.0, altitude=11900.0, vertical_speed=-5.0, apoapsis=14210.0),
            snap(ut=30.0, altitude=5000.0, vertical_speed=-40.0,
                 craft_chute_state=mlib.CHUTE_STATE_SEMI_DEPLOYED),
            snap(ut=40.0, altitude=900.0, vertical_speed=-9.0,
                 craft_chute_state=mlib.CHUTE_STATE_DEPLOYED),
            snap(ut=55.0, altitude=0.0, situation="LANDED",
                 craft_chute_state=mlib.CHUTE_STATE_DEPLOYED),   # DESCENT->LANDED
        ]
        state, per_frame = drive_b1(state, frames)
        self.assertTrue(state.done)
        self.assertEqual(state.phase, mlib.B1_LANDED)
        self.assertIsNone(state.verdict)
        self.assertEqual(state.peak_apoapsis, 14210.0)
        # Armed exactly once, on the apoapsis-crossing frame, and the full-deploy
        # altitude rides the SAME frame so the module's first ACTIVE FixedUpdate
        # already sees it.
        self.assertEqual(per_frame[4],
                         [Action(mlib.ACTION_SET_CHUTE_DEPLOY_ALTITUDE, 2500.0),
                          Action(mlib.ACTION_DEPLOY_CHUTE)])
        chute_frames = [i for i, acts in enumerate(per_frame)
                        if Action(mlib.ACTION_DEPLOY_CHUTE) in acts]
        self.assertEqual(chute_frames, [4])
        # Arm evidence, and the OBSERVED canopy latch (never the commanded one).
        self.assertEqual(state.chute_armed_altitude, 11900.0)
        self.assertEqual(state.chute_armed_rate, -5.0)
        self.assertTrue(state.craft_chute_full_seen)
        self.assertEqual(state.phases_reached,
                         (mlib.B1_PRELAUNCH, mlib.B1_ASCENT, mlib.B1_COAST,
                          mlib.B1_DESCENT, mlib.B1_LANDED))

    def test_chute_not_armed_once_falling_faster_than_bound(self):
        # Regression + THE root-cause guard (2026-07-25): the arm is RATE-gated, not
        # altitude-gated. A craft already falling faster than chuteArmMaxRateMps has
        # missed its window -- arming there is what produced a chute that sat inert in
        # ARMED all the way to a 300 m/s impact, because stock refuses
        # ACTIVE -> SEMIDEPLOYED while automateSafeDeploy = 0 and DeploySafe reads
        # unsafe. Altitude must NOT resurrect the arm: this frame is low AND fast.
        state = mlib.b1_initial_state(B1_PARAMS)
        state = state.__class__(**{**state.__dict__, "phase": mlib.B1_DESCENT,
                                   "phase_entry_ut": 0.0})
        new, actions = mlib.b1_decide(
            state, snap(ut=1.0, altitude=900.0, vertical_speed=-301.0))
        self.assertEqual(actions, [])
        self.assertFalse(new.chute_deployed)
        # NOTE: this frame is also below chuteFullDeployAltMeters, so it starts the
        # arm-window-missed streak. The rate gate is what this test guards; the streak
        # is asserted here only so the frame's full behaviour is visible to a reader.
        self.assertEqual(new.below_floor_streak, 1)

    def test_arm_rides_the_same_frame_as_the_coast_to_descent_transition(self):
        # Regression: COAST->DESCENT must FALL THROUGH into the DESCENT body, not
        # return. The rate only ever worsens (~10 m/s per poll on Kerbin), so
        # deferring the arm by one poll eats the arming bound for no reason.
        state = mlib.b1_initial_state(B1_PARAMS)
        state = state.__class__(**{**state.__dict__, "phase": mlib.B1_COAST,
                                   "phase_entry_ut": 0.0})
        new, actions = mlib.b1_decide(
            state, snap(ut=10.0, altitude=11900.0, vertical_speed=-0.4))
        self.assertEqual(new.phase, mlib.B1_DESCENT)
        self.assertEqual(actions,
                         [Action(mlib.ACTION_SET_CHUTE_DEPLOY_ALTITUDE, 2500.0),
                          Action(mlib.ACTION_DEPLOY_CHUTE)])

    def test_chute_by_staging_fires_the_next_stage_once(self):
        # kRPC's Parachute.Deploy does nothing on a RealChute part (RCH-1 2026-12-25_0129).
        params = mlib.b1_params_from_dict({"chuteByStaging": True})
        self.assertFalse(mlib.b1_params_from_dict({}).chute_by_staging)
        state = replace(mlib.b1_initial_state(params), phase=mlib.B1_COAST)
        state, actions = mlib.b1_decide(
            state, snap(ut=10.0, altitude=15000.0, vertical_speed=-0.4))
        self.assertEqual([a.kind for a in actions],
                         [mlib.ACTION_SET_CHUTE_DEPLOY_ALTITUDE, mlib.ACTION_ACTIVATE_STAGE])
        self.assertTrue(state.chute_deployed)
        _, actions = mlib.b1_decide(
            state, snap(ut=10.5, altitude=14998.0, vertical_speed=-5.0))
        self.assertEqual(actions, [])

    def test_observed_canopy_latch_debounces_then_sticks(self):
        # Regression: craft_chute_full_seen needs B1_CANOPY_DEBOUNCE_K CONSECUTIVE
        # Deployed reads (stock flips ParachuteState at the START of the ~8 s canopy
        # animation), and once earned it survives a later Cut -- a chute cut at
        # touchdown must not erase a descent that really happened.
        state = mlib.b1_initial_state(B1_PARAMS)
        state = state.__class__(**{**state.__dict__, "phase": mlib.B1_DESCENT,
                                   "phase_entry_ut": 0.0, "chute_deployed": True})
        state, _ = mlib.b1_decide(
            state, snap(ut=1.0, altitude=2400.0, vertical_speed=-40.0,
                        craft_chute_state=mlib.CHUTE_STATE_DEPLOYED))
        self.assertFalse(state.craft_chute_full_seen)   # one frame is not enough
        self.assertEqual(state.canopy_seen_streak, 1)
        state, _ = mlib.b1_decide(
            state, snap(ut=1.5, altitude=2000.0, vertical_speed=-30.0,
                        craft_chute_state=mlib.CHUTE_STATE_DEPLOYED))
        self.assertTrue(state.craft_chute_full_seen)
        state, _ = mlib.b1_decide(
            state, snap(ut=2.0, altitude=100.0, vertical_speed=-9.0,
                        craft_chute_state=mlib.CHUTE_STATE_CUT))
        self.assertTrue(state.craft_chute_full_seen)
        self.assertEqual(state.last_chute_state, mlib.CHUTE_STATE_CUT)

    def test_single_glitched_deployed_frame_never_earns_the_latch(self):
        # The debounce's reason for existing: one Deployed read bracketed by non-open
        # frames is a glitch, not a canopy, and must reset the streak.
        state = mlib.b1_initial_state(B1_PARAMS)
        state = state.__class__(**{**state.__dict__, "phase": mlib.B1_DESCENT,
                                   "phase_entry_ut": 0.0, "chute_deployed": True})
        for i, chute in enumerate((mlib.CHUTE_STATE_SEMI_DEPLOYED,
                                   mlib.CHUTE_STATE_DEPLOYED,      # lone glitch
                                   mlib.CHUTE_STATE_SEMI_DEPLOYED,
                                   mlib.CHUTE_STATE_ARMED)):
            state, _ = mlib.b1_decide(
                state, snap(ut=float(i + 1), altitude=2000.0 - 100.0 * i,
                            vertical_speed=-200.0, craft_chute_state=chute))
        self.assertFalse(state.craft_chute_full_seen)
        self.assertEqual(state.canopy_seen_streak, 0)

    def test_vessel_lost_frame_never_supplies_the_second_canopy_read(self):
        # Guards the `not snapshot.vessel_lost` leg of the latch. The FIRST version of
        # this test drove two vessel_lost frames, which was tautological: the first is
        # a terminal, so `done` short-circuits the second, and one frame can never earn
        # a K=2 latch whether the guard is there or not. Removing the guard left the
        # whole suite green.
        #
        # The sequence that actually exercises it: a LIVE Deployed frame takes the
        # streak to 1, then a vessel_lost snapshot ALSO carrying Deployed. Without the
        # guard that benign-default frame supplies the second qualifying read and hands
        # DOWN a canopy that was never observed alive - MISSION-OK on a craft whose
        # chute may never have opened, which is this PR's entire bug class.
        state = mlib.b1_initial_state(B1_PARAMS)
        state = state.__class__(**{**state.__dict__, "phase": mlib.B1_DESCENT,
                                   "phase_entry_ut": 0.0, "chute_deployed": True})
        state, _ = mlib.b1_decide(
            state, snap(ut=1.0, altitude=120.0, vertical_speed=-9.0,
                        craft_chute_state=mlib.CHUTE_STATE_DEPLOYED))
        self.assertEqual(state.canopy_seen_streak, 1)
        self.assertFalse(state.craft_chute_full_seen)
        state, _ = mlib.b1_decide(
            state, snap(ut=2.0, vessel_lost=True,
                        craft_chute_state=mlib.CHUTE_STATE_DEPLOYED))
        self.assertFalse(state.craft_chute_full_seen)
        self.assertNotEqual(state.phase, mlib.B1_DOWN)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)

    def test_landing_between_the_two_canopy_reads_still_earns_the_latch(self):
        # The debounce must not fail a REAL canopy closed: if the craft touches down on
        # the very frame that supplies the second Deployed read, the latch is still
        # earned (the latch runs before the phase dispatch, so the LANDED frame counts).
        # Guards a future refactor that moved the latch after the dispatch.
        state = mlib.b1_initial_state(B1_PARAMS)
        state = state.__class__(**{**state.__dict__, "phase": mlib.B1_DESCENT,
                                   "phase_entry_ut": 0.0, "chute_deployed": True})
        state, _ = mlib.b1_decide(
            state, snap(ut=1.0, altitude=40.0, vertical_speed=-8.0,
                        craft_chute_state=mlib.CHUTE_STATE_DEPLOYED))
        state, _ = mlib.b1_decide(
            state, snap(ut=1.5, altitude=0.0, situation="LANDED",
                        craft_chute_state=mlib.CHUTE_STATE_DEPLOYED))
        self.assertTrue(state.craft_chute_full_seen)
        self.assertEqual(state.phase, mlib.B1_LANDED)

    def test_arm_window_missed_pre_empts_the_frozen_terminal_and_says_so(self):
        # Ordering pin: a craft below the full-deploy floor with the chute unarmed
        # whose telemetry then freezes hits the arm-window-missed branch BEFORE the
        # frozen counter reaches its limit. Same verdict class either way, but the
        # forensic reason differs, so pin which one wins.
        state = mlib.b1_initial_state(B1_PARAMS)
        state = state.__class__(**{**state.__dict__, "phase": mlib.B1_DESCENT,
                                   "phase_entry_ut": 0.0})
        frozen = dict(altitude=800.0, vertical_speed=-250.0, apoapsis=14000.0,
                      periapsis=500.0)
        for i in range(6):
            state, _ = mlib.b1_decide(state, snap(ut=float(i + 1), **frozen))
            if state.done:
                break
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("chute-arm-window-missed", state.loss_reason)
        self.assertNotIn("frozen", state.loss_reason)

    def test_canopy_latch_is_descent_scoped(self):
        # THE F1 regression (Opus review panel 2026-07-25). The latch used to run
        # before the phase dispatch, so a stray Deployed read in ANY phase permanently
        # certified the canopy: a spurious PRE_LAUNCH read followed by an
        # Armed-all-the-way 300 m/s impact resolved MISSION-OK. The chute is STOWED
        # until the apoapsis-crossing arm, so a pre-DESCENT Deployed read is never real.
        state = mlib.b1_initial_state(B1_PARAMS)
        frames = [
            snap(ut=0.0, altitude=70.0, situation="PRE_LAUNCH",
                 craft_chute_state=mlib.CHUTE_STATE_DEPLOYED),          # spurious x2
            snap(ut=0.5, altitude=70.0, situation="PRE_LAUNCH",
                 craft_chute_state=mlib.CHUTE_STATE_DEPLOYED),
            snap(ut=1.0, stage_solid_fuel=0.0, vertical_speed=200.0, apoapsis=14000.0),
            snap(ut=2.0, altitude=11900.0, vertical_speed=-8.0, apoapsis=14000.0,
                 craft_chute_state=mlib.CHUTE_STATE_ARMED),             # DESCENT + arm
            snap(ut=3.0, altitude=300.0, vertical_speed=-300.0, apoapsis=14000.0,
                 craft_chute_state=mlib.CHUTE_STATE_ARMED),             # never opens
            snap(ut=4.0, vessel_lost=True),
        ]
        state, _ = drive_b1(state, frames)
        self.assertFalse(state.craft_chute_full_seen)
        self.assertNotEqual(state.phase, mlib.B1_DOWN)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        # Assert the ROW directly: resolve_flight_verdict short-circuits on loss_reason,
        # so routing through it here would pass even with the canopy wrongly certified.
        outs = mlib.evaluate_b1_assertions(frames, B1_PARAMS,
                                           craft_canopy_observed=state.craft_chute_full_seen)
        canopy = {o.name: o for o in outs}["craftCanopyObserved"]
        self.assertFalse(canopy.met)

    def test_missed_arm_window_fails_fast_and_names_the_chute(self):
        # THE F2 regression: the arm gate is one-shot and unreachable once missed (the
        # fall rate only grows), so a single skipped poll across apoapsis used to leave
        # the craft falling to the descent budget and reporting MISSION-FLAKE "phase
        # DESCENT timed out" -- a DETERMINISTIC failure filed in the retryable
        # autopilot-flake bucket, naming nothing about the chute.
        state = mlib.b1_initial_state(B1_PARAMS)
        state = state.__class__(**{**state.__dict__, "phase": mlib.B1_DESCENT,
                                   "phase_entry_ut": 0.0})
        # Enters DESCENT already outside the 30 m/s arming bound: no arm is emitted.
        state, actions = mlib.b1_decide(
            state, snap(ut=1.0, altitude=8000.0, vertical_speed=-80.0))
        self.assertEqual(actions, [])
        self.assertFalse(state.done)
        # ONE sub-floor frame is not enough: the terminal is debounced like the canopy
        # latch, so a lone glitched altitude read cannot condemn a healthy flight.
        state, _ = mlib.b1_decide(
            state, snap(ut=2.0, altitude=2400.0, vertical_speed=-230.0))
        self.assertFalse(state.done)
        self.assertEqual(state.below_floor_streak, 1)
        # The second consecutive sub-floor frame fires the named fail.
        state, _ = mlib.b1_decide(
            state, snap(ut=2.5, altitude=2300.0, vertical_speed=-235.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("chute-arm-window-missed", state.loss_reason)
        self.assertIn("craftChute=", state.loss_reason)   # carries the observed evidence
        self.assertNotEqual(state.verdict, mlib.MISSION_FLAKE)

    def test_single_glitched_altitude_read_does_not_condemn_the_flight(self):
        # Review round 3, F1. The arm-window-missed terminal was undebounced, so ONE
        # bogus surface_altitude sample ASSERT-FAILed a healthy craft that had simply
        # not reached its arming window yet - with a reason confidently asserting the
        # arm frame "was never sampled". Reproduced then, guarded now.
        state = mlib.b1_initial_state(B1_PARAMS)
        state = state.__class__(**{**state.__dict__, "phase": mlib.B1_DESCENT,
                                   "phase_entry_ut": 0.0})
        state, _ = mlib.b1_decide(
            state, snap(ut=1.0, altitude=11500.0, vertical_speed=-45.0))
        state, _ = mlib.b1_decide(          # one bogus 0 m read
            state, snap(ut=2.0, altitude=0.0, vertical_speed=-46.0))
        self.assertFalse(state.done)
        state, _ = mlib.b1_decide(          # back to reality, streak resets
            state, snap(ut=3.0, altitude=11000.0, vertical_speed=-45.0))
        self.assertEqual(state.below_floor_streak, 0)
        self.assertIsNone(state.verdict)
        # ...and the craft still arms if it re-enters the rate window.
        state, actions = mlib.b1_decide(
            state, snap(ut=3.5, altitude=10800.0, vertical_speed=-12.0))
        self.assertIn(Action(mlib.ACTION_DEPLOY_CHUTE), actions)

    def test_armed_but_never_open_chute_never_sets_the_observed_latch(self):
        # THE regression this whole change exists for: a chute that reads Armed for
        # the entire descent (stock refusing to open it) must leave the OBSERVED latch
        # False, so nothing downstream can mistake "we commanded it" for a canopy.
        state = mlib.b1_initial_state(B1_PARAMS)
        state = state.__class__(**{**state.__dict__, "phase": mlib.B1_DESCENT,
                                   "phase_entry_ut": 0.0, "chute_deployed": True})
        for i, alt in enumerate((2382.0, 1800.0, 1200.0, 855.0)):
            state, _ = mlib.b1_decide(
                state, snap(ut=float(i + 1), altitude=alt, vertical_speed=-301.0,
                            craft_chute_state=mlib.CHUTE_STATE_ARMED))
        self.assertFalse(state.craft_chute_full_seen)
        self.assertTrue(state.chute_deployed)   # commanded, and worthless as evidence
        self.assertEqual(state.last_chute_state, mlib.CHUTE_STATE_ARMED)

    def test_ascent_budget_overrun_flakes_naming_phase(self):
        # Regression: a stuck ASCENT must FLAKE (naming the phase), never hang.
        state = mlib.b1_initial_state(B1_PARAMS)
        state, _ = mlib.b1_decide(state, snap(ut=0.0))
        # fuel never depletes; ut passes the 90 s ascent budget
        state, actions = mlib.b1_decide(state, snap(ut=200.0, stage_solid_fuel=50.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(state.flake_phase, mlib.B1_ASCENT)
        self.assertEqual(actions, [])

    def test_done_state_is_idempotent(self):
        # Regression: once LANDED the machine must be inert (no repeated actions).
        state = mlib.b1_initial_state(B1_PARAMS)
        landed = state.__class__(**{**state.__dict__, "phase": mlib.B1_LANDED, "done": True})
        new, actions = mlib.b1_decide(landed, snap(ut=999.0))
        self.assertIs(new, landed)
        self.assertEqual(actions, [])

    def test_nan_ut_does_not_trip_budget(self):
        # Regression: a NaN UT frame must not spuriously flake a phase (the outer
        # watchdog is the backstop, not a NaN clock).
        state = mlib.b1_initial_state(B1_PARAMS)
        state, _ = mlib.b1_decide(state, snap(ut=0.0))
        state, _ = mlib.b1_decide(state, snap(ut=float("nan"), stage_solid_fuel=50.0))
        self.assertEqual(state.phase, mlib.B1_ASCENT)
        self.assertIsNone(state.verdict)


# ---------------------------------------------------------------------------
# EVA-4 phase state machine (mission eva4_atmo_chute).
# ---------------------------------------------------------------------------


EVA4_PARAMS = mlib.Eva4Params(
    throttle=1.0,
    craft_chute_arm_max_rate=30.0,
    craft_chute_full_deploy_alt=2500.0,
    eva_window_max_alt=2100.0,
    eva_window_min_alt=700.0,
    eva_max_descent_rate=25.0,
    ascent_timeout=90.0,
    coast_timeout=180.0,
    descent_timeout=240.0,
    apoapsis_window=(6000.0, 30000.0),
)

# The observed full-canopy state the window gates on (kRPC ParachuteState, normalized).
_CHUTE_FULL = mlib.CHUTE_STATE_DEPLOYED
_CHUTE_ARMED = mlib.CHUTE_STATE_ARMED


def drive_eva4(state, frames):
    """Feed a list of snapshots through eva4_decide, returning
    (final_state, [actions_per_frame])."""
    per_frame = []
    for f in frames:
        state, actions = mlib.eva4_decide(state, f)
        per_frame.append(actions)
    return state, per_frame


def _eva4_descent_state(params=EVA4_PARAMS, **overrides):
    """An Eva4State pinned in DESCENT with the craft chute already COMMANDED (armed)."""
    base = mlib.eva4_initial_state(params)
    fields = {**base.__dict__, "phase": mlib.EVA4_DESCENT, "phase_entry_ut": 0.0,
              "chute_armed": True}
    fields.update(overrides)
    return base.__class__(**fields)


class Eva4WindowGateTests(unittest.TestCase):
    """Guards ``eva4_window_open`` -- the single decision the whole mission exists to
    make. The seam's IRREVERSIBLE EvaExit fires on its say-so, so every conjunct must
    fail CLOSED: a window that opens one frame too early puts a kerbal out of the hatch
    at terminal velocity, and one that opens too low leaves it no sky for its canopy.

    The first conjunct is the FLIGHT-1 REGRESSION GUARD: it reads the craft's OBSERVED
    parachute state, never the machine's own "we commanded it" latch. Flight 1 armed the
    chute at 2382 m / -301 m/s, the canopy never opened (stock refuses ACTIVE ->
    SEMIDEPLOYED while automateSafeDeploy = 0 and DeploySafe reads unsafe at that speed),
    and the commanded latch was true the whole time."""

    def test_open_when_every_conjunct_holds(self):
        self.assertTrue(mlib.eva4_window_open(
            EVA4_PARAMS,
            snap(altitude=1800.0, vertical_speed=-9.0, situation="FLYING",
                 craft_chute_state=_CHUTE_FULL)))

    def test_shut_when_chute_only_armed(self):
        # THE flight-1 regression cell: commanded but never opened must NEVER open the
        # window, no matter how good every other conjunct looks.
        self.assertFalse(mlib.eva4_window_open(
            EVA4_PARAMS,
            snap(altitude=1800.0, vertical_speed=-9.0, situation="FLYING",
                 craft_chute_state=_CHUTE_ARMED)))

    def test_shut_when_chute_only_semi_deployed(self):
        # A streamer is not a full canopy: the craft is still fast.
        self.assertFalse(mlib.eva4_window_open(
            EVA4_PARAMS,
            snap(altitude=1800.0, vertical_speed=-9.0, situation="FLYING",
                 craft_chute_state=mlib.CHUTE_STATE_SEMI_DEPLOYED)))

    def test_shut_on_unread_chute_state(self):
        # "" is the unread sentinel (a runner that did not opt into read_chute, or a
        # faulted read): fail CLOSED, never EVA on a blind frame.
        self.assertFalse(mlib.eva4_window_open(
            EVA4_PARAMS,
            snap(altitude=1800.0, vertical_speed=-9.0, situation="FLYING")))

    def test_shut_above_ceiling(self):
        self.assertFalse(mlib.eva4_window_open(
            EVA4_PARAMS,
            snap(altitude=2100.1, vertical_speed=-9.0, situation="FLYING",
                 craft_chute_state=_CHUTE_FULL)))

    def test_shut_below_floor(self):
        self.assertFalse(mlib.eva4_window_open(
            EVA4_PARAMS,
            snap(altitude=699.9, vertical_speed=-9.0, situation="FLYING",
                 craft_chute_state=_CHUTE_FULL)))

    def test_shut_while_falling_too_fast(self):
        # Cross-check that the observed canopy is actually doing work.
        self.assertFalse(mlib.eva4_window_open(
            EVA4_PARAMS,
            snap(altitude=1800.0, vertical_speed=-95.0, situation="FLYING",
                 craft_chute_state=_CHUTE_FULL)))

    def test_open_at_inclusive_bounds(self):
        # The bounds are inclusive on all three axes.
        self.assertTrue(mlib.eva4_window_open(
            EVA4_PARAMS,
            snap(altitude=2100.0, vertical_speed=-25.0, situation="FLYING",
                 craft_chute_state=_CHUTE_FULL)))
        self.assertTrue(mlib.eva4_window_open(
            EVA4_PARAMS,
            snap(altitude=700.0, vertical_speed=-25.0, situation="FLYING",
                 craft_chute_state=_CHUTE_FULL)))

    def test_shut_when_already_landed(self):
        # A landed craft is the EVA-1 ground case, not this scenario's surface.
        self.assertFalse(mlib.eva4_window_open(
            EVA4_PARAMS,
            snap(altitude=1000.0, vertical_speed=0.0, situation="LANDED",
                 craft_chute_state=_CHUTE_FULL)))

    def test_shut_on_unreadable_telemetry(self):
        # NaN altitude / vertical speed fail CLOSED.
        nan = float("nan")
        self.assertFalse(mlib.eva4_window_open(
            EVA4_PARAMS,
            snap(altitude=nan, vertical_speed=-9.0, situation="FLYING",
                 craft_chute_state=_CHUTE_FULL)))
        self.assertFalse(mlib.eva4_window_open(
            EVA4_PARAMS,
            snap(altitude=1800.0, vertical_speed=nan, situation="FLYING",
                 craft_chute_state=_CHUTE_FULL)))

    def test_shut_on_blank_situation(self):
        self.assertFalse(mlib.eva4_window_open(
            EVA4_PARAMS,
            snap(altitude=1800.0, vertical_speed=-9.0,
                 craft_chute_state=_CHUTE_FULL)))


class Eva4ParachuteStateNormalizationTests(unittest.TestCase):
    """The window compares against PascalCase constants, so the kRPC lower_snake
    enum names must normalize onto them exactly -- a mismatch would silently shut the
    window forever."""

    def test_krpc_names_normalize_onto_the_gate_constants(self):
        self.assertEqual(mlib.normalize_parachute_state("stowed"),
                         mlib.CHUTE_STATE_STOWED)
        self.assertEqual(mlib.normalize_parachute_state("armed"),
                         mlib.CHUTE_STATE_ARMED)
        self.assertEqual(mlib.normalize_parachute_state("semi_deployed"),
                         mlib.CHUTE_STATE_SEMI_DEPLOYED)
        self.assertEqual(mlib.normalize_parachute_state("deployed"),
                         mlib.CHUTE_STATE_DEPLOYED)
        self.assertEqual(mlib.normalize_parachute_state("cut"),
                         mlib.CHUTE_STATE_CUT)

    def test_empty_and_none_fail_closed(self):
        self.assertEqual(mlib.normalize_parachute_state(""), "")
        self.assertEqual(mlib.normalize_parachute_state(None), "")


class Eva4MachineTests(unittest.TestCase):
    """Guards the EVA-4 machine: the B1 hop shape up to DESCENT, but terminating
    AIRBORNE at EVA-WINDOW so the seam can EVA. A mis-wired terminal here either hands
    the seam a landed craft (wrong scenario entirely) or burns the descent budget."""

    def test_prelaunch_emits_throttle_and_stage_then_ascent(self):
        state = mlib.eva4_initial_state(EVA4_PARAMS)
        new, actions = mlib.eva4_decide(state, snap(ut=0.0))
        self.assertEqual(new.phase, mlib.EVA4_ASCENT)
        self.assertEqual(actions, [Action(mlib.ACTION_SET_THROTTLE, 1.0),
                                   Action(mlib.ACTION_ACTIVATE_STAGE)])

    def test_full_happy_path_ends_airborne_under_observed_canopy(self):
        # The whole PRELAUNCH -> EVA-WINDOW walk, shaped by the flight-1 measurements:
        # the craft is armed at the APOAPSIS CROSSING (~11.9 km, -7.4 m/s - the measured
        # first DESCENT frame), the canopy is observed open on the way down, and the
        # window opens once the craft has been inside the band under a FULL canopy for
        # EVA4_WINDOW_DEBOUNCE_K consecutive frames (one open frame is NOT enough).
        state = mlib.eva4_initial_state(EVA4_PARAMS)
        frames = [
            snap(ut=0.0),                                            # PRELAUNCH->ASCENT
            snap(ut=2.0, stage_solid_fuel=10.0, apoapsis=5000.0),    # ASCENT
            snap(ut=19.9, stage_solid_fuel=0.0, apoapsis=19879.0),   # ASCENT->COAST
            snap(ut=40.0, vertical_speed=200.0, apoapsis=19879.0),   # COAST (rising)
            snap(ut=60.6, vertical_speed=2.2, apoapsis=19879.0,
                 altitude=11965.0),                                  # COAST (apoapsis)
            snap(ut=61.6, vertical_speed=-7.4, altitude=11961.0,
                 situation="FLYING", craft_chute_state=mlib.CHUTE_STATE_STOWED),
            # ^ COAST->DESCENT transition frame: the machine falls through into the
            #   DESCENT body on this SAME frame and ARMS here (|vs| 7.4 <= 30), at the
            #   apoapsis crossing, exactly where DeploySafe is trivially SAFE.
            snap(ut=70.0, vertical_speed=-60.0, altitude=11500.0,
                 situation="FLYING",
                 craft_chute_state=mlib.CHUTE_STATE_SEMI_DEPLOYED),  # streamer, too fast
            snap(ut=200.0, vertical_speed=-40.0, altitude=2400.0,
                 situation="FLYING",
                 craft_chute_state=mlib.CHUTE_STATE_SEMI_DEPLOYED),  # above ceiling
            snap(ut=229.5, vertical_speed=-9.5, altitude=1910.0,
                 situation="FLYING", craft_chute_state=_CHUTE_FULL),  # streak 1 of K
            snap(ut=230.0, vertical_speed=-9.0, altitude=1900.0,
                 situation="FLYING", craft_chute_state=_CHUTE_FULL),  # streak K: OPENS
        ]
        state, per_frame = drive_eva4(state, frames)
        self.assertTrue(state.done)
        self.assertEqual(state.phase, mlib.EVA4_EVA_WINDOW)
        self.assertIsNone(state.verdict)
        self.assertIsNone(state.loss_reason)
        self.assertEqual(state.peak_apoapsis, 19879.0)
        self.assertEqual(state.eva_window_altitude, 1900.0)
        self.assertEqual(state.eva_window_vertical_speed, -9.0)
        self.assertTrue(state.craft_chute_full_seen)
        # The terminal hands a still-descending craft to the seam: skip the settle tail.
        self.assertTrue(state.skip_settle_tail)
        # The arm fires ONCE, at DESCENT entry, and carries its evidence.
        arm_frames = [i for i, acts in enumerate(per_frame)
                      if Action(mlib.ACTION_DEPLOY_CHUTE) in acts]
        self.assertEqual(arm_frames, [5])
        self.assertEqual(state.phases_reached.count(mlib.EVA4_DESCENT), 1)
        self.assertEqual(
            per_frame[5],
            [Action(mlib.ACTION_SET_CHUTE_DEPLOY_ALTITUDE, 2500.0),
             Action(mlib.ACTION_DEPLOY_CHUTE)])
        self.assertEqual(state.chute_armed_altitude, 11961.0)
        self.assertEqual(state.chute_armed_rate, -7.4)
        self.assertEqual(state.phases_reached,
                         (mlib.EVA4_PRELAUNCH, mlib.EVA4_ASCENT, mlib.EVA4_COAST,
                          mlib.EVA4_DESCENT, mlib.EVA4_EVA_WINDOW))

    def test_coast_to_descent_arms_on_the_transition_frame(self):
        # Regression guard on the one-poll delay: the COAST -> DESCENT transition frame
        # must RUN the descent body, so the arm lands at the apoapsis crossing (-7.4 m/s
        # measured) rather than a poll later (-16.9 m/s) and, worse, drifting outside the
        # bound entirely on a coarse poll.
        state = mlib.eva4_initial_state(EVA4_PARAMS)
        state = state.__class__(**{**state.__dict__, "phase": mlib.EVA4_COAST,
                                   "phase_entry_ut": 0.0})
        state, actions = mlib.eva4_decide(
            state, snap(ut=61.6, altitude=11961.0, vertical_speed=-7.4,
                        situation="FLYING"))
        self.assertEqual(state.phase, mlib.EVA4_DESCENT)
        self.assertTrue(state.chute_armed)
        self.assertEqual([a.kind for a in actions],
                         [mlib.ACTION_SET_CHUTE_DEPLOY_ALTITUDE,
                          mlib.ACTION_DEPLOY_CHUTE])
        self.assertEqual(state.chute_armed_rate, -7.4)

    def test_arm_waits_until_inside_the_rate_bound(self):
        # Regression on the flight-1 root cause from the other side: if the machine ever
        # finds itself in DESCENT already fast, it must NOT arm (an arm at 300 m/s is
        # inert), and it must keep waiting rather than pretending it armed.
        state = mlib.eva4_initial_state(EVA4_PARAMS)
        state = state.__class__(**{**state.__dict__, "phase": mlib.EVA4_DESCENT,
                                   "phase_entry_ut": 0.0})
        state, actions = mlib.eva4_decide(
            state, snap(ut=1.0, altitude=5000.0, vertical_speed=-301.0,
                        situation="FLYING"))
        self.assertEqual(actions, [])
        self.assertFalse(state.chute_armed)

    def test_arm_sets_deploy_altitude_before_arming(self):
        # Order matters for the module's first ACTIVE FixedUpdate: the raised altitude
        # must be in place on the same frame the chute is armed.
        state = mlib.eva4_initial_state(EVA4_PARAMS)
        state = state.__class__(**{**state.__dict__, "phase": mlib.EVA4_DESCENT,
                                   "phase_entry_ut": 0.0})
        _, actions = mlib.eva4_decide(
            state, snap(ut=1.0, altitude=11961.0, vertical_speed=-7.4,
                        situation="FLYING"))
        self.assertEqual([a.kind for a in actions],
                         [mlib.ACTION_SET_CHUTE_DEPLOY_ALTITUDE,
                          mlib.ACTION_DEPLOY_CHUTE])
        self.assertEqual(actions[0].value, 2500.0)

    def test_arm_fires_exactly_once(self):
        state = _eva4_descent_state()
        _, actions = mlib.eva4_decide(
            state, snap(ut=5.0, altitude=8000.0, vertical_speed=-5.0,
                        situation="FLYING"))
        self.assertEqual(actions, [])

    def test_window_missed_below_floor_names_the_observed_chute_state(self):
        # THE flight-1 failure mode, now self-naming: the chute was commanded but only
        # ever read Armed, so the reason must say craftChute=Armed (not "armed" from the
        # machine's own latch).
        state = _eva4_descent_state()
        state, _ = mlib.eva4_decide(
            state, snap(ut=10.0, altitude=600.0, vertical_speed=-295.0,
                        situation="FLYING", craft_chute_state=_CHUTE_ARMED))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("eva-window-missed", state.loss_reason)
        self.assertIn("craftChute=Armed", state.loss_reason)
        self.assertIn("armCommanded=yes", state.loss_reason)
        self.assertIn("700", state.loss_reason)
        self.assertNotEqual(state.phase, mlib.EVA4_EVA_WINDOW)

    def test_window_missed_names_an_unread_chute(self):
        state = _eva4_descent_state()
        state, _ = mlib.eva4_decide(
            state, snap(ut=10.0, altitude=600.0, vertical_speed=-20.0,
                        situation="FLYING"))
        self.assertIn("craftChute=UNREAD", state.loss_reason)

    def test_window_wins_over_floor_on_the_same_frame(self):
        # A frame that is inside the window is never also "below the floor": the
        # window check runs FIRST so an exactly-at-floor frame succeeds. With the
        # debounce that takes K such frames; the first one must NOT trip the floor
        # either (700 is inside, not below), so the run survives to the second.
        state = _eva4_descent_state()
        for _ in range(mlib.EVA4_WINDOW_DEBOUNCE_K):
            state, _ = mlib.eva4_decide(
                state, snap(ut=10.0, altitude=700.0, vertical_speed=-8.0,
                            situation="FLYING", craft_chute_state=_CHUTE_FULL))
        self.assertEqual(state.phase, mlib.EVA4_EVA_WINDOW)
        self.assertIsNone(state.verdict)

    def test_window_needs_k_consecutive_open_frames(self):
        # A SINGLE open frame must never hand a kerbal out of a hatch: stock flips
        # ParachuteState to DEPLOYED at the START of the ~8 s canopy animation, so one
        # glitched / stale kRPC frame could otherwise certify a terminal-velocity EVA.
        state = _eva4_descent_state()
        good = dict(altitude=1800.0, vertical_speed=-9.0, situation="FLYING",
                    craft_chute_state=_CHUTE_FULL)
        state, _ = mlib.eva4_decide(state, snap(ut=10.0, **good))
        self.assertEqual(state.phase, mlib.EVA4_DESCENT)
        self.assertEqual(state.window_open_streak, 1)
        state, _ = mlib.eva4_decide(state, snap(ut=11.0, **good))
        self.assertEqual(state.phase, mlib.EVA4_EVA_WINDOW)
        self.assertEqual(state.eva_window_altitude, 1800.0)

    def test_window_streak_resets_on_a_disagreeing_frame(self):
        # Fail-closed: the run of agreement must be UNBROKEN. One frame that reads the
        # chute merely Armed (or is otherwise outside the envelope) sends the streak back
        # to 0, so the handoff needs K fresh agreeing frames again.
        state = _eva4_descent_state()
        good = dict(altitude=1800.0, vertical_speed=-9.0, situation="FLYING",
                    craft_chute_state=_CHUTE_FULL)
        state, _ = mlib.eva4_decide(state, snap(ut=10.0, **good))
        self.assertEqual(state.window_open_streak, 1)
        state, _ = mlib.eva4_decide(
            state, snap(ut=11.0, altitude=1800.0, vertical_speed=-9.0,
                        situation="FLYING", craft_chute_state=_CHUTE_ARMED))
        self.assertEqual(state.window_open_streak, 0)
        self.assertEqual(state.phase, mlib.EVA4_DESCENT)
        state, _ = mlib.eva4_decide(state, snap(ut=12.0, **good))
        self.assertEqual(state.phase, mlib.EVA4_DESCENT)
        state, _ = mlib.eva4_decide(state, snap(ut=13.0, **good))
        self.assertEqual(state.phase, mlib.EVA4_EVA_WINDOW)

    def test_window_missed_still_reds_when_the_craft_sinks_mid_streak(self):
        # The debounce must not convert a real miss into a late handoff: a craft that
        # drops below the floor while the streak is still short reds by NAME (the floor
        # check is unchanged and runs on the same frame the streak resets).
        state = _eva4_descent_state()
        state, _ = mlib.eva4_decide(
            state, snap(ut=10.0, altitude=705.0, vertical_speed=-9.0,
                        situation="FLYING", craft_chute_state=_CHUTE_FULL))
        self.assertEqual(state.window_open_streak, 1)
        self.assertEqual(state.phase, mlib.EVA4_DESCENT)
        state, _ = mlib.eva4_decide(
            state, snap(ut=11.0, altitude=690.0, vertical_speed=-9.0,
                        situation="FLYING", craft_chute_state=_CHUTE_FULL))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("eva-window-missed", state.loss_reason)

    def test_vessel_lost_is_assert_fail_not_a_down_success(self):
        # Unlike B1 there is NO chute-deployed-impact success terminal: the craft
        # reaching the ground at all means the EVA never happened.
        state = _eva4_descent_state()
        state, _ = mlib.eva4_decide(state, snap(ut=10.0, vessel_lost=True))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("vessel-lost", state.loss_reason)

    def test_descent_budget_overrun_flakes_naming_phase(self):
        state = _eva4_descent_state()
        state, _ = mlib.eva4_decide(
            state, snap(ut=900.0, altitude=1500.0, vertical_speed=-95.0,
                        situation="FLYING"))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(state.flake_phase, mlib.EVA4_DESCENT)

    def test_frozen_telemetry_trips_assert_fail(self):
        params = EVA4_PARAMS.__class__(**{**EVA4_PARAMS.__dict__,
                                          "frozen_sample_limit": 3})
        state = _eva4_descent_state(params)
        for f in _frozen_frames(4, altitude=1500.0, vertical_speed=-95.0):
            state, _ = mlib.eva4_decide(state, f)
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("frozen", state.loss_reason)

    def test_done_state_is_idempotent(self):
        state = mlib.eva4_initial_state(EVA4_PARAMS)
        term = state.__class__(**{**state.__dict__, "phase": mlib.EVA4_EVA_WINDOW,
                                  "done": True})
        new, actions = mlib.eva4_decide(term, snap(ut=999.0))
        self.assertIs(new, term)
        self.assertEqual(actions, [])

    def test_nan_ut_does_not_trip_budget(self):
        state = mlib.eva4_initial_state(EVA4_PARAMS)
        state, _ = mlib.eva4_decide(state, snap(ut=0.0))
        state, _ = mlib.eva4_decide(state, snap(ut=float("nan"),
                                                stage_solid_fuel=50.0))
        self.assertEqual(state.phase, mlib.EVA4_ASCENT)
        self.assertIsNone(state.verdict)


class Eva4ParamTests(unittest.TestCase):
    """Guards eva4_params_from_dict: the spec's missionParams are the ONLY source of
    the arming rule and the EVA envelope, so a dropped / mistyped key must not silently
    widen them."""

    def test_reads_every_declared_key(self):
        p = mlib.eva4_params_from_dict({
            "throttle": 1.0,
            "apoapsisWindowMeters": {"min": 6000, "max": 30000},
            "craftChuteArmMaxRateMps": 30,
            "craftChuteFullDeployAltMeters": 2500,
            "evaWindowMaxAltMeters": 2100,
            "evaWindowMinAltMeters": 700,
            "evaMaxDescentRateMps": 25,
            "ascentTimeoutSeconds": 90,
            "coastTimeoutSeconds": 180,
            "descentTimeoutSeconds": 480,
            "frozenTelemetrySamples": 7,
            "airborneSituations": ["FLYING"],
        })
        self.assertEqual(p.apoapsis_window, (6000.0, 30000.0))
        self.assertEqual(p.craft_chute_arm_max_rate, 30.0)
        self.assertEqual(p.craft_chute_full_deploy_alt, 2500.0)
        self.assertEqual(p.eva_window_max_alt, 2100.0)
        self.assertEqual(p.eva_window_min_alt, 700.0)
        self.assertEqual(p.eva_max_descent_rate, 25.0)
        self.assertEqual(p.descent_timeout, 480.0)
        self.assertEqual(p.frozen_sample_limit, 7)
        self.assertEqual(p.airborne_situations, ("FLYING",))

    def test_defaults_are_conservative(self):
        p = mlib.eva4_params_from_dict({})
        self.assertEqual(p.frozen_sample_limit, 10)
        self.assertEqual(p.airborne_situations, ("FLYING", "SUB_ORBITAL"))


class Eva4AssertionTests(unittest.TestCase):
    """Guards the EVA-4 assertion evaluator: it re-states the handoff contract in the
    RESULT JSON, so a future window re-tune cannot move the exit envelope invisibly."""

    def _terminal_state(self, alt=1900.0, vs=-9.0, full_seen=True):
        base = mlib.eva4_initial_state(EVA4_PARAMS)
        return base.__class__(**{**base.__dict__, "phase": mlib.EVA4_EVA_WINDOW,
                                 "done": True, "eva_window_altitude": alt,
                                 "eva_window_vertical_speed": vs,
                                 "chute_armed": True,
                                 "chute_armed_altitude": 11961.0,
                                 "chute_armed_rate": -7.4,
                                 "craft_chute_full_seen": full_seen})

    def test_all_four_met_on_a_good_handoff(self):
        frames = [snap(apoapsis=19879.0), snap(apoapsis=8000.0)]
        outs = mlib.evaluate_eva4_assertions(frames, EVA4_PARAMS,
                                             self._terminal_state())
        by_name = {o.name: o for o in outs}
        self.assertEqual(set(by_name), {"apoapsisWindow", "evaWindowReached",
                                        "evaWindowDescentRate", "craftCanopyObserved"})
        self.assertTrue(all(o.met for o in outs))
        self.assertEqual(by_name["evaWindowReached"].value, 1900.0)
        self.assertEqual(by_name["evaWindowDescentRate"].value, -9.0)
        # The canopy row carries the COMMANDED altitude/rate alongside the OBSERVED bit,
        # so the result JSON shows both halves of the flight-1 distinction.
        self.assertEqual(by_name["craftCanopyObserved"].value, 11961.0)
        self.assertEqual(by_name["craftCanopyObserved"].detail["armCommandedRate"], -7.4)

    def test_commanded_but_never_observed_canopy_is_unmet(self):
        # The flight-1 shape: armed, believed, never opened.
        outs = mlib.evaluate_eva4_assertions([snap(apoapsis=19879.0)], EVA4_PARAMS,
                                             self._terminal_state(full_seen=False))
        by_name = {o.name: o for o in outs}
        self.assertFalse(by_name["craftCanopyObserved"].met)
        self.assertTrue(by_name["craftCanopyObserved"].detail["armCommanded"])

    def test_window_not_reached_is_unmet(self):
        base = mlib.eva4_initial_state(EVA4_PARAMS)
        stuck = base.__class__(**{**base.__dict__, "phase": mlib.EVA4_DESCENT})
        outs = mlib.evaluate_eva4_assertions([snap(apoapsis=19879.0)], EVA4_PARAMS,
                                             stuck)
        by_name = {o.name: o for o in outs}
        self.assertFalse(by_name["evaWindowReached"].met)
        self.assertFalse(by_name["evaWindowDescentRate"].met)
        self.assertEqual(by_name["evaWindowReached"].detail["terminalPhase"],
                         mlib.EVA4_DESCENT)

    def test_out_of_window_apoapsis_is_unmet(self):
        outs = mlib.evaluate_eva4_assertions([snap(apoapsis=45000.0)], EVA4_PARAMS,
                                             self._terminal_state())
        by_name = {o.name: o for o in outs}
        self.assertFalse(by_name["apoapsisWindow"].met)
        self.assertEqual(by_name["apoapsisWindow"].value, 45000.0)

    def test_too_fast_handoff_fails_the_rate_assertion(self):
        outs = mlib.evaluate_eva4_assertions([snap(apoapsis=19879.0)], EVA4_PARAMS,
                                             self._terminal_state(vs=-95.0))
        by_name = {o.name: o for o in outs}
        self.assertFalse(by_name["evaWindowDescentRate"].met)

    def test_rows_serialize_json_safe(self):
        outs = mlib.evaluate_eva4_assertions([], EVA4_PARAMS, None)
        for o in outs:
            row = o.to_dict()
            self.assertIn("name", row)
            self.assertIn("met", row)
            # NaN evidence is scrubbed to JSON null.
            self.assertTrue(row["value"] is None
                            or isinstance(row["value"], (float, int, str)))


class Eva4HandoffContractTests(unittest.TestCase):
    """Guards the mission-side half of the EVA-4 fail-open closure (2026-07-25).

    THE DEFECT. `eva4_atmo_chute` returned `MISSION-OK reason=all telemetry
    assertions met` on the flight where the kerbal's canopy was cut at 1,650 m and
    the kerbal hit the ground at 109 m/s. Its four assertions are all about the
    CRAFT and the EVA WINDOW; none is about the kerbal surviving. That is not an
    oversight in the assertion list - it is structural. The machine's success
    terminal is EVA-WINDOW, the mission subprocess exits there, and the kerbal EVA
    vessel is created afterwards by the seam step EvaExit. There is no frame on
    which a kerbal-survival assertion could be evaluated, so the bug entry's
    proposed fix ("add a kerbal-survival assertion to the mission machine") is not
    implementable. What IS implementable is refusing to let MISSION-OK read as
    end-to-end success.

    These cells fail if the disclosure is dropped, if it starts naming the wrong
    owning step, or if it leaks onto a mission that terminates on its own outcome."""

    def _ok_result(self, mission="eva4_atmo_chute"):
        return mlib.build_mission_result(
            mission, mlib.MISSION_OK, "all telemetry assertions met",
            [mlib.EVA4_PRELAUNCH, mlib.EVA4_EVA_WINDOW], 1, 0.2, 50000, [], 112.98,
            "0.5.4", "0.5.4")

    def test_eva4_declares_what_it_did_not_verify_and_who_owns_it(self):
        row = self._ok_result()["handoff"]
        self.assertEqual(mlib.EVA4_EVA_WINDOW, row["terminal"])
        self.assertEqual(["kerbalSurvival"], row["unverifiedByMission"])
        # BOTH seam steps: EvaExit's verified ladder release is what puts the kerbal
        # in an FSM state its chute can open from, so a silent EvaExit failure is
        # equally fatal to the contract.
        self.assertEqual(["EvaExit", "EvaChuteDeploy"], row["verifiedBy"])

    def test_the_ok_reason_can_no_longer_be_read_as_end_to_end_success(self):
        # The reason extension is applied by the CALLER (mission_runner, immediately
        # before the `[Verdict]` log emit) rather than by build_mission_result, because
        # that log line is the channel `harness/status.py` and a watching human read -
        # extending only the JSON would leave the operator-facing line unchanged. The
        # emit-site wiring is pinned by test_shells.Eva4HandoffDisclosureEmitTests.
        reason = mlib.handoff_ok_reason("eva4_atmo_chute", "all telemetry assertions met")
        self.assertIn("all telemetry assertions met", reason)
        self.assertIn("handoff mission", reason)
        self.assertIn("kerbalSurvival", reason)
        self.assertIn("EvaChuteDeploy", reason)
        # The builder must NOT re-apply it (that would double the clause).
        self.assertEqual("all telemetry assertions met", self._ok_result()["reason"])

    def test_a_failed_eva4_keeps_its_own_reason_verbatim(self):
        # A specific failure reason must not be buried under the disclaimer.
        res = mlib.build_mission_result(
            "eva4_atmo_chute", mlib.MISSION_ASSERT_FAIL,
            "eva-window-missed: altitude 702m fell below the window floor 700m",
            [], 1, 0.2, 50000, [], 107.0, "0.5.4", "0.5.4")
        self.assertEqual(
            "eva-window-missed: altitude 702m fell below the window floor 700m",
            res["reason"])
        # The contract block is still disclosed (a reader of a failed run still
        # needs to know which step owned the rest of the contract).
        self.assertIn("handoff", res)

    def test_every_other_mission_result_is_byte_identical(self):
        # B1 terminates ON its outcome (the craft on the ground), so it declares
        # nothing and its result must not grow a key or move a string.
        res = mlib.build_mission_result(
            "b1_pad_hop", mlib.MISSION_OK, "all telemetry assertions met",
            ["PRELAUNCH"], 1, 0.2, 50000, [], 60.0, "0.5.4", "0.5.4")
        self.assertNotIn("handoff", res)
        self.assertEqual("all telemetry assertions met", res["reason"])
        self.assertIsNone(mlib.mission_handoff_contract("b1_pad_hop"))
        self.assertEqual("x", mlib.handoff_ok_reason("b1_pad_hop", "x"))
        self.assertIsNone(mlib.mission_handoff_contract(""))
        self.assertIsNone(mlib.mission_handoff_contract(None))

    def test_the_declared_owner_steps_are_real_seam_verbs(self):
        # A contract naming a step the harness cannot drive would be a disclosure
        # nobody can act on. Cross-checked against the spec's own step list.
        spec_path = os.path.join(HARNESS_ROOT, "scenarios", "EVA-4-atmo-chute.toml")
        with open(spec_path, "rb") as fh:
            spec = tomllib.load(fh)
        driven = [s.get("cmd") for s in spec["driver"]["steps"] if s.get("cmd")]
        for verb in mlib.mission_handoff_contract("eva4_atmo_chute")["verifiedBy"]:
            self.assertIn(verb, driven, verb)

    def test_the_declared_contract_is_serializable(self):
        text = mlib.serialize_mission_result(self._ok_result())
        self.assertEqual(["kerbalSurvival"],
                         mlib.parse_mission_result(text)["handoff"]["unverifiedByMission"])
        ok, errors = mlib.validate_mission_result(mlib.parse_mission_result(text))
        self.assertTrue(ok, errors)


# ---------------------------------------------------------------------------
# B2 phase state machine.
# ---------------------------------------------------------------------------


class B2MachineTests(unittest.TestCase):
    """Guards the B2 LKO-ascent machine (design "Mission B2"): engage MechJeb at
    start, leave MJ-ASCENT only when apoapsis reaches target, and reach ORBIT only
    when periapsis is raised -- asserting orbit before circularization, or never
    leaving MJ-ASCENT, would false-flake or false-pass."""

    def test_prelaunch_engages_mechjeb_and_launches(self):
        # The trailing ACTIVATE_STAGE is load-bearing: MechJeb's AscentAutopilot
        # engaged via kRPC does NOT ignite the first stage itself (first live B2
        # run 2026-07-20 sat in PRE_LAUNCH for the whole ascent budget).
        state = mlib.b2_initial_state(B2_PARAMS)
        new, actions = mlib.b2_decide(state, snap(ut=0.0))
        self.assertEqual(new.phase, mlib.B2_MJ_ASCENT)
        self.assertEqual(actions, [
            Action(mlib.ACTION_MJ_SET_TARGET_APOAPSIS, 80000.0),
            Action(mlib.ACTION_MJ_ENABLE_AUTOSTAGE),
            Action(mlib.ACTION_MJ_ENGAGE_ASCENT),
            Action(mlib.ACTION_ACTIVATE_STAGE),
        ])

    def test_full_happy_path(self):
        # Regression: MJ-ASCENT holds until the autopilot LATCHES complete AND
        # apoapsis is at target (apoapsis alone fired mid-burn on the first live
        # B2 run and executed an empty node list), CIRCULARIZE holds until
        # periapsis at target, then ORBIT.
        state = mlib.b2_initial_state(B2_PARAMS)
        frames = [
            snap(ut=0.0),                                       # PRELAUNCH->MJ-ASCENT
            snap(ut=60.0, apoapsis=40000.0),                    # MJ-ASCENT (climbing)
            snap(ut=180.0, apoapsis=78000.0, mj_ascent_complete=True),  # ->CIRCULARIZE (latched + >=75000)
            snap(ut=200.0, apoapsis=80000.0, periapsis=20000.0),  # CIRCULARIZE (pe rising)
            snap(ut=260.0, apoapsis=80000.0, periapsis=79000.0),  # CIRCULARIZE->ORBIT (>=75000)
        ]
        state, per_frame = drive_b2(state, frames)
        self.assertTrue(state.done)
        self.assertEqual(state.phase, mlib.B2_ORBIT)
        self.assertIsNone(state.verdict)
        self.assertEqual(per_frame[2], [Action(mlib.ACTION_MJ_EXECUTE_CIRCULARIZATION)])
        self.assertEqual(state.phases_reached,
                         (mlib.B2_PRELAUNCH, mlib.B2_MJ_ASCENT,
                          mlib.B2_CIRCULARIZE, mlib.B2_ORBIT))

    def test_does_not_leave_mj_ascent_before_apoapsis(self):
        # Regression: must not enter CIRCULARIZE while apoapsis is short of target.
        state = mlib.b2_initial_state(B2_PARAMS)
        state, _ = mlib.b2_decide(state, snap(ut=0.0))
        state, actions = mlib.b2_decide(state, snap(ut=60.0, apoapsis=60000.0))
        self.assertEqual(state.phase, mlib.B2_MJ_ASCENT)
        self.assertEqual(actions, [])

    def test_mechjeb_stall_flakes_naming_phase(self):
        # Regression: a MechJeb node stall (catalog 5.5) must FLAKE, not hang.
        state = mlib.b2_initial_state(B2_PARAMS)
        state, _ = mlib.b2_decide(state, snap(ut=0.0))
        state, actions = mlib.b2_decide(state, snap(ut=500.0, apoapsis=40000.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(state.flake_phase, mlib.B2_MJ_ASCENT)


# ---------------------------------------------------------------------------
# Assertion evaluators: met / unmet / boundary / NaN.
# ---------------------------------------------------------------------------


class B1AssertionTests(unittest.TestCase):
    """Guards B1 assertions (design): a WINDOW (not golden) apoapsis, inclusive
    boundaries, NaN never a passing compare, and the final-situation check."""

    def _apo_frames(self, ap):
        return [snap(apoapsis=ap) for _ in range(4)]

    def test_apoapsis_in_window_met(self):
        outs = mlib.evaluate_b1_assertions(self._apo_frames(14000.0), B1_PARAMS)
        apo = outs[0]
        self.assertEqual(apo.name, "apoapsisWindow")
        self.assertTrue(apo.met)
        self.assertEqual(apo.value, 14000.0)
        self.assertEqual(apo.detail["window"], [6000.0, 30000.0])

    def test_apoapsis_outside_window_unmet(self):
        # Just above the max -> UNMET (a near-miss must not silently pass).
        outs = mlib.evaluate_b1_assertions(self._apo_frames(35000.0), B1_PARAMS)
        self.assertFalse(outs[0].met)
        self.assertEqual(outs[0].value, 35000.0)

    def test_apoapsis_boundary_inclusive(self):
        # Exactly on the max boundary -> MET (inclusive).
        outs = mlib.evaluate_b1_assertions(self._apo_frames(30000.0), B1_PARAMS)
        self.assertTrue(outs[0].met)
        # Exactly on the min boundary -> MET.
        outs = mlib.evaluate_b1_assertions(self._apo_frames(6000.0), B1_PARAMS)
        self.assertTrue(outs[0].met)

    def test_apoapsis_all_nan_unmet_value_none(self):
        # Regression: a phase producing only NaN never passes; value scrubs to
        # JSON null (never emitted as NaN).
        frames = [snap(apoapsis=float("nan")) for _ in range(4)]
        outs = mlib.evaluate_b1_assertions(frames, B1_PARAMS)
        self.assertFalse(outs[0].met)
        self.assertIsNone(outs[0].to_dict()["value"])

    def test_peak_apoapsis_in_window_met(self):
        # BLOCKER-2: the PEAK apoapsis (running max) inside the window -> MET, with
        # the peak reported as the value. The apoapsis climbs then eases back but
        # never exceeds the window's max.
        frames = [snap(apoapsis=a) for a in (7000.0, 12000.0, 15000.0, 14000.0)]
        outs = mlib.evaluate_b1_assertions(frames, B1_PARAMS)
        self.assertTrue(outs[0].met)
        self.assertEqual(outs[0].value, 15000.0)  # the peak, not the last reading

    def test_climb_through_window_but_peak_overshoots_is_unmet(self):
        # BLOCKER-2 regression (the self-contradictory row the old frames-in-window
        # debounce produced): a hop that climbs THROUGH the 6-30 km window (frames at
        # 7/15/25 km, K-consecutive in-window on the way UP) but PEAKS at 45 km must
        # be UNMET -- the peak (45 km) lies outside the window. The reported value is
        # that peak, so met=True with value=45000 can never happen.
        frames = [snap(apoapsis=a) for a in (7000.0, 15000.0, 25000.0,
                                             45000.0, 45000.0, 45000.0)]
        outs = mlib.evaluate_b1_assertions(frames, B1_PARAMS)
        self.assertFalse(outs[0].met, "a hop peaking above the window must be UNMET")
        self.assertEqual(outs[0].value, 45000.0, "the reported value is the peak")

    def test_peak_ignores_nan_frames(self):
        # A transient NaN apoapsis frame is filtered out of the running max (never
        # inflates or passes the peak); the finite peak still decides the window.
        frames = [snap(apoapsis=7000.0), snap(apoapsis=float("nan")),
                  snap(apoapsis=15000.0), snap(apoapsis=float("inf"))]
        outs = mlib.evaluate_b1_assertions(frames, B1_PARAMS)
        self.assertTrue(outs[0].met)
        self.assertEqual(outs[0].value, 15000.0)

    def test_landed_situation_final_frame(self):
        frames = [snap(situation="FLYING"), snap(situation="LANDED")]
        outs = mlib.evaluate_b1_assertions(frames, B1_PARAMS)
        sit = outs[1]
        self.assertEqual(sit.name, "landedSituation")
        self.assertTrue(sit.met)
        self.assertEqual(sit.value, "LANDED")
        self.assertEqual(sit.detail["accepted"], ["LANDED", "SPLASHED"])

    def test_landed_situation_wrong_unmet(self):
        frames = [snap(situation="FLYING")]
        outs = mlib.evaluate_b1_assertions(frames, B1_PARAMS)
        self.assertFalse(outs[1].met)


class B2AssertionTests(unittest.TestCase):
    """Guards B2 orbit assertions (design): all tolerance bands (never golden),
    inclusive, NaN never passes, and eccentricity <= max."""

    def _orbit_frames(self, **kw):
        base = dict(apoapsis=80000.0, periapsis=80000.0, eccentricity=0.0, inclination=0.0)
        base.update(kw)
        return [snap(**base) for _ in range(4)]

    def test_all_met(self):
        outs = mlib.evaluate_b2_assertions(self._orbit_frames(), B2_PARAMS)
        self.assertTrue(mlib.all_assertions_met(outs))
        names = [o.name for o in outs]
        self.assertEqual(names, ["apoapsisError", "periapsisError",
                                 "eccentricity", "inclinationError"])

    def test_apoapsis_boundary_inclusive(self):
        # target 80000 +/- 5000: exactly 85000 -> MET; 85001 -> UNMET.
        outs = mlib.evaluate_b2_assertions(self._orbit_frames(apoapsis=85000.0), B2_PARAMS)
        self.assertTrue(outs[0].met)
        outs = mlib.evaluate_b2_assertions(self._orbit_frames(apoapsis=85001.0), B2_PARAMS)
        self.assertFalse(outs[0].met)

    def test_eccentricity_boundary_inclusive(self):
        outs = mlib.evaluate_b2_assertions(self._orbit_frames(eccentricity=0.02), B2_PARAMS)
        self.assertTrue(outs[2].met)
        outs = mlib.evaluate_b2_assertions(self._orbit_frames(eccentricity=0.03), B2_PARAMS)
        self.assertFalse(outs[2].met)

    def test_inclination_uses_launch_site_latitude(self):
        # |inc - 0| <= 2 -> 1.5 met, 3.0 unmet.
        outs = mlib.evaluate_b2_assertions(self._orbit_frames(inclination=1.5), B2_PARAMS)
        self.assertTrue(outs[3].met)
        outs = mlib.evaluate_b2_assertions(self._orbit_frames(inclination=3.0), B2_PARAMS)
        self.assertFalse(outs[3].met)

    def test_nan_periapsis_unmet(self):
        outs = mlib.evaluate_b2_assertions(self._orbit_frames(periapsis=float("inf")), B2_PARAMS)
        self.assertFalse(outs[1].met)
        self.assertIsNone(outs[1].to_dict()["value"])


# ---------------------------------------------------------------------------
# Debounce over noisy telemetry.
# ---------------------------------------------------------------------------


class DebounceTests(unittest.TestCase):
    """Guards the K-consecutive debounce (design "Determinism guardrails" / edge
    11): a single warp-edge outlier / NaN frame among in-tolerance frames must NOT
    fail an otherwise-met assertion, and a persistent out-of-tolerance run MUST
    fail. A regression here either false-fails a good flight (MechJeb stutter) or
    masks a real miss.

    These exercise the debounce through B2's ``apoapsisError`` (outs[0]) -- a B2
    orbit param IS a per-frame terminal-state window that keeps the K-consecutive
    debounce. B1's apoapsisWindow is NO LONGER a debounced per-frame check (it is
    the running-PEAK gate, BLOCKER-2), so a B1 apoapsis "outlier" is a real overshoot
    and is covered by B1AssertionTests, not here. B2's apoapsis window is
    target +/- apo_error = [75000, 85000]."""

    def test_single_outlier_tolerated(self):
        # One out-of-window frame between good frames -> still MET (a later run of
        # K=3 in-window frames settles it).
        frames = [snap(apoapsis=80000.0), snap(apoapsis=80000.0),
                  snap(apoapsis=999999.0),  # warp-edge outlier
                  snap(apoapsis=80000.0), snap(apoapsis=80000.0), snap(apoapsis=80000.0)]
        outs = mlib.evaluate_b2_assertions(frames, B2_PARAMS)
        self.assertTrue(outs[0].met)

    def test_single_nan_frame_tolerated(self):
        frames = [snap(apoapsis=80000.0), snap(apoapsis=80000.0),
                  snap(apoapsis=float("nan")),
                  snap(apoapsis=80000.0), snap(apoapsis=80000.0), snap(apoapsis=80000.0)]
        outs = mlib.evaluate_b2_assertions(frames, B2_PARAMS)
        self.assertTrue(outs[0].met)

    def test_persistent_out_of_tolerance_fails(self):
        # A sustained out-of-window run never reaches K consecutive in-window.
        frames = [snap(apoapsis=40000.0) for _ in range(6)]
        outs = mlib.evaluate_b2_assertions(frames, B2_PARAMS)
        self.assertFalse(outs[0].met)

    def test_scattered_good_frames_never_settle(self):
        # Alternating in/out never yields K=3 consecutive -> UNMET (a real miss
        # peeking through warp noise must not be masked).
        frames = [snap(apoapsis=80000.0), snap(apoapsis=40000.0),
                  snap(apoapsis=80000.0), snap(apoapsis=40000.0),
                  snap(apoapsis=80000.0), snap(apoapsis=40000.0)]
        outs = mlib.evaluate_b2_assertions(frames, B2_PARAMS)
        self.assertFalse(outs[0].met)

    def test_has_k_consecutive_primitive(self):
        self.assertTrue(mlib._has_k_consecutive_true([False, True, True, True], 3))
        self.assertFalse(mlib._has_k_consecutive_true([True, True, False, True], 3))
        # k<=0 clamps to 1 (an empty sequence still fails).
        self.assertFalse(mlib._has_k_consecutive_true([], 0))
        self.assertTrue(mlib._has_k_consecutive_true([True], 0))

    def test_custom_k_of_one(self):
        # With k=1 a single in-window frame suffices.
        outs = mlib.evaluate_b2_assertions([snap(apoapsis=80000.0)], B2_PARAMS, k=1)
        self.assertTrue(outs[0].met)


# ---------------------------------------------------------------------------
# Connect-retry decision.
# ---------------------------------------------------------------------------


class ConnectRetryTests(unittest.TestCase):
    """Guards decide_connect_retry (design edge 1): RETRY only while BOTH bounds
    have room, TIMEOUT past EITHER -- a slow bind must be retried (no spurious
    connect-timeout), an unreachable server must not retry forever (no unbounded
    wait)."""

    def test_retry_within_both_bounds(self):
        self.assertEqual(mlib.decide_connect_retry(5.0, 2, 30.0, 10), mlib.CONNECT_RETRY)

    def test_timeout_past_budget(self):
        self.assertEqual(mlib.decide_connect_retry(30.0, 2, 30.0, 10), mlib.CONNECT_TIMEOUT)
        self.assertEqual(mlib.decide_connect_retry(31.0, 2, 30.0, 10), mlib.CONNECT_TIMEOUT)

    def test_timeout_past_attempts(self):
        self.assertEqual(mlib.decide_connect_retry(5.0, 10, 30.0, 10), mlib.CONNECT_TIMEOUT)
        self.assertEqual(mlib.decide_connect_retry(5.0, 11, 30.0, 10), mlib.CONNECT_TIMEOUT)

    def test_boundary_just_under_budget_retries(self):
        self.assertEqual(mlib.decide_connect_retry(29.999, 9, 30.0, 10), mlib.CONNECT_RETRY)

    def test_non_finite_elapsed_times_out(self):
        self.assertEqual(mlib.decide_connect_retry(float("nan"), 1, 30.0, 10),
                         mlib.CONNECT_TIMEOUT)


# ---------------------------------------------------------------------------
# Flight verdict resolution (machine + assertions -> verdict).
# ---------------------------------------------------------------------------


class FlightVerdictTests(unittest.TestCase):
    """Guards resolve_flight_verdict: all met -> MISSION-OK, any unmet ->
    MISSION-ASSERT-FAIL, a phase timeout -> MISSION-FLAKE (design)."""

    def test_all_met_is_ok(self):
        outs = mlib.evaluate_b2_assertions(
            [snap(apoapsis=80000.0, periapsis=80000.0, eccentricity=0.0, inclination=0.0)
             for _ in range(4)], B2_PARAMS)
        state = mlib.b2_initial_state(B2_PARAMS)
        verdict, _ = mlib.resolve_flight_verdict(state, outs)
        self.assertEqual(verdict, mlib.MISSION_OK)

    def test_unmet_is_assert_fail(self):
        outs = mlib.evaluate_b1_assertions([snap(apoapsis=40000.0, situation="LANDED")
                                            for _ in range(4)], B1_PARAMS)
        state = mlib.b1_initial_state(B1_PARAMS)
        verdict, reason = mlib.resolve_flight_verdict(state, outs)
        self.assertEqual(verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("apoapsisWindow", reason)

    def test_flake_wins(self):
        state = mlib.b1_initial_state(B1_PARAMS)
        flaked = state.__class__(**{**state.__dict__, "verdict": mlib.MISSION_FLAKE,
                                    "flake_phase": mlib.B1_ASCENT, "done": True})
        verdict, reason = mlib.resolve_flight_verdict(flaked, [])
        self.assertEqual(verdict, mlib.MISSION_FLAKE)
        self.assertIn("ASCENT", reason)


# ---------------------------------------------------------------------------
# Physics-warp guard (design edge 7).
# ---------------------------------------------------------------------------


class WarpGuardTests(unittest.TestCase):
    """Guards is_unexpected_warp (design edge 7): PHYSICS warp is never permitted;
    RAILS warp only when allow_rails (B2 exo coast); 1x is always fine. A regression
    here either false-flakes a clean 1x run or lets a physics-warped (distorted)
    flight record silently."""

    def test_one_x_is_never_unexpected(self):
        # rate<=1 -> fine regardless of mode / allow_rails (clean run unaffected).
        self.assertFalse(mlib.is_unexpected_warp(mlib.WARP_NONE, 1.0, False))
        self.assertFalse(mlib.is_unexpected_warp(mlib.WARP_RAILS, 1.0, False))
        self.assertFalse(mlib.is_unexpected_warp(mlib.WARP_PHYSICS, 0.5, True))

    def test_physics_warp_unexpected_by_default(self):
        # PHYSICS warp above 1x is a determinism violation at the default
        # max_physics_warp=0.0 (B1's contract).
        self.assertTrue(mlib.is_unexpected_warp(mlib.WARP_PHYSICS, 4.0, False))
        self.assertTrue(mlib.is_unexpected_warp(mlib.WARP_PHYSICS, 4.0, True))
        self.assertTrue(mlib.is_unexpected_warp(mlib.WARP_PHYSICS, 1.2, False))

    def test_physics_warp_permitted_up_to_bound(self):
        # B2 (max_physics_warp=2.0): MechJeb's own ascent warp (ramping 1.1-2.0x,
        # observed live 2026-07-20) is permitted, including the continuous ramp
        # slightly above the step rate; clearly above the bound still flakes.
        self.assertFalse(mlib.is_unexpected_warp(
            mlib.WARP_PHYSICS, 1.486, False, max_physics_warp=2.0))
        self.assertFalse(mlib.is_unexpected_warp(
            mlib.WARP_PHYSICS, 2.0 + mlib.PHYSICS_WARP_RAMP_ALLOWANCE, False,
            max_physics_warp=2.0))
        self.assertTrue(mlib.is_unexpected_warp(
            mlib.WARP_PHYSICS, 3.0, False, max_physics_warp=2.0))
        # A non-finite bound fails closed (never permits).
        self.assertTrue(mlib.is_unexpected_warp(
            mlib.WARP_PHYSICS, 1.5, False, max_physics_warp=float("nan")))

    def test_rails_decay_physics_label_not_unexpected_when_rails_allowed(self):
        # B7 review MAJOR-1 (the finding-19b insight applied to this guard):
        # commanding a physics flip mid-rails-ramp flips TimeWarp.Mode to LOW
        # immediately while CurrentRate still decays from 100,000x -- kRPC
        # truthfully reports PHYSICS at 4.4-5.3x (flight 7 logged SIX
        # near-flake strikes). Stock physics warp cannot exceed 4x, so a
        # rails-allowed mission treats the over-ceiling PHYSICS label as the
        # rails-decay artifact it is.
        for rate in (4.36, 4.76, 5.32, 48_000.0):
            self.assertFalse(mlib.is_unexpected_warp(
                mlib.WARP_PHYSICS, rate, True, max_physics_warp=4.0))
            self.assertFalse(mlib.is_unexpected_warp(
                mlib.WARP_PHYSICS, rate, True))  # even with no physics grant
        # A rails-FORBIDDEN mission (B1) still flakes the artifact: rails
        # decay implies rails ran, which its contract forbids outright.
        self.assertTrue(mlib.is_unexpected_warp(
            mlib.WARP_PHYSICS, 5.32, False, max_physics_warp=4.0))
        # In-ceiling PHYSICS rates are still judged by the physics bound
        # alone (a genuine 4x flip under a 2.0 grant remains a violation).
        self.assertTrue(mlib.is_unexpected_warp(
            mlib.WARP_PHYSICS, 3.9, True, max_physics_warp=2.0))

    def test_rails_warp_gated_by_allow_rails(self):
        # B1 (allow_rails=False) forbids RAILS warp; B2 (True) permits it.
        self.assertTrue(mlib.is_unexpected_warp(mlib.WARP_RAILS, 50.0, False))
        self.assertFalse(mlib.is_unexpected_warp(mlib.WARP_RAILS, 50.0, True))

    def test_unknown_mode_above_1x_is_unexpected(self):
        # Above 1x with a NONE/unknown mode is an inconsistent, unexpected state.
        self.assertTrue(mlib.is_unexpected_warp(mlib.WARP_NONE, 4.0, True))
        self.assertTrue(mlib.is_unexpected_warp("WEIRD", 4.0, True))

    def test_non_finite_rate_is_not_unexpected(self):
        # A NaN rate reading never trips the guard (a transient, not a violation).
        self.assertFalse(mlib.is_unexpected_warp(mlib.WARP_PHYSICS, float("nan"), False))


# ---------------------------------------------------------------------------
# Post-connect exception origin classification (design edges 5 / 8 vs 9).
# ---------------------------------------------------------------------------


class PostConnectExceptionTests(unittest.TestCase):
    """Guards classify_post_connect_exception (design edge 5/8 vs 9): a kRPC-origin
    or connection-drop exception raised AFTER connect is MISSION-FLAKE (retryable
    autopilot-flake), while an internal non-kRPC exception stays MISSION-ERROR. A
    regression either buries a real mission-script bug as a flake, or poisons the
    Parsek-defect bucket by mis-filing a transient drop."""

    def test_krpc_package_exception_is_flake(self):
        self.assertEqual(mlib.MISSION_FLAKE,
                         mlib.classify_post_connect_exception("krpc.error", "RPCError"))
        self.assertEqual(mlib.MISSION_FLAKE,
                         mlib.classify_post_connect_exception("krpc", "ConnectionError"))

    def test_stdlib_connection_drop_name_is_flake(self):
        # A torn socket surfaces as a builtin ConnectionResetError (module builtins).
        self.assertEqual(mlib.MISSION_FLAKE,
                         mlib.classify_post_connect_exception("builtins", "ConnectionResetError"))
        self.assertEqual(mlib.MISSION_FLAKE,
                         mlib.classify_post_connect_exception("builtins", "BrokenPipeError"))

    def test_internal_non_krpc_exception_is_error(self):
        # A None dereference / bad param (edge 9) is a genuine mission-script bug.
        self.assertEqual(mlib.MISSION_ERROR,
                         mlib.classify_post_connect_exception("builtins", "AttributeError"))
        self.assertEqual(mlib.MISSION_ERROR,
                         mlib.classify_post_connect_exception("builtins", "ValueError"))

    def test_none_origin_defaults_to_error(self):
        self.assertEqual(mlib.MISSION_ERROR,
                         mlib.classify_post_connect_exception(None, None))


# ---------------------------------------------------------------------------
# Mission-result round-trip + determinism.
# ---------------------------------------------------------------------------


class MissionResultTests(unittest.TestCase):
    """Guards mission-result serialize/parse/validate (design Data Model): a
    round-trip yields an equal object, identical inputs produce byte-identical
    JSON (stable key order), and a field run.py reads that is dropped/mistyped is
    caught by validate -- a result-diff churn or a silently dropped verdict would
    break the harness handoff."""

    def _sample_result(self):
        apo = mlib.AssertionOutcome("apoapsisWindow", True, 14210.4, {"window": [6000, 30000]})
        sit = mlib.AssertionOutcome("landedSituation", True, "LANDED",
                                    {"accepted": ["LANDED", "SPLASHED"]})
        return mlib.build_mission_result(
            mission="b1_pad_hop",
            verdict=mlib.MISSION_OK,
            reason="landed within apoapsis window",
            phases_reached=[mlib.B1_PRELAUNCH, mlib.B1_ASCENT, mlib.B1_COAST,
                            mlib.B1_DESCENT, mlib.B1_LANDED],
            connect_attempts=2,
            connected_seconds=3.1,
            rpc_port=50000,
            assertions=[apo, sit],
            wall_seconds=71,
            krpc_client_version="0.5.4",
            krpc_server_version="0.5.4",
            error=None,
        )

    def test_round_trip_equal(self):
        result = self._sample_result()
        text = mlib.serialize_mission_result(result)
        parsed = mlib.parse_mission_result(text)
        self.assertEqual(parsed, result)

    def test_validate_accepts_well_formed(self):
        ok, errors = mlib.validate_mission_result(self._sample_result())
        self.assertTrue(ok, errors)
        self.assertEqual(errors, ())

    def test_byte_identical_for_identical_inputs(self):
        a = mlib.serialize_mission_result(self._sample_result())
        b = mlib.serialize_mission_result(self._sample_result())
        self.assertEqual(a, b)
        # Trailing newline + LF endings (no CRLF) so cross-OS output matches.
        self.assertTrue(a.endswith("\n"))
        self.assertNotIn("\r", a)

    def test_key_order_stable(self):
        # sort_keys makes the top-level key order deterministic regardless of the
        # dict insertion order.
        text = mlib.serialize_mission_result(self._sample_result())
        keys = [ln.strip().split('"')[1] for ln in text.splitlines()
                if ln.startswith("  \"")]
        self.assertEqual(keys, sorted(keys))

    def test_validate_rejects_bad_verdict(self):
        result = self._sample_result()
        result["verdict"] = "NOPE"
        ok, errors = mlib.validate_mission_result(result)
        self.assertFalse(ok)
        self.assertTrue(any("verdict" in e for e in errors))

    def test_validate_rejects_wrong_schema(self):
        result = self._sample_result()
        result["schema"] = 2
        ok, errors = mlib.validate_mission_result(result)
        self.assertFalse(ok)
        self.assertTrue(any("schema" in e for e in errors))

    def test_validate_rejects_missing_connect_fields(self):
        result = self._sample_result()
        del result["connect"]["rpcPort"]
        ok, errors = mlib.validate_mission_result(result)
        self.assertFalse(ok)
        self.assertTrue(any("rpcPort" in e for e in errors))

    def test_connect_timeout_result_scrubs_non_finite_seconds(self):
        # A never-connected result carries connectedSeconds=inf -> scrubbed to null
        # so the JSON stays valid + serializable (allow_nan=False).
        result = mlib.build_mission_result(
            mission="b1_pad_hop", verdict=mlib.MISSION_CONNECT_TIMEOUT,
            reason="connect budget exhausted", phases_reached=[],
            connect_attempts=10, connected_seconds=float("inf"), rpc_port=50000,
            assertions=[], wall_seconds=30, krpc_client_version="0.5.4",
            krpc_server_version="", error=None)
        self.assertIsNone(result["connect"]["connectedSeconds"])
        text = mlib.serialize_mission_result(result)  # must not raise
        self.assertEqual(mlib.parse_mission_result(text), result)

    def test_serialize_raises_on_unscrubbed_nan(self):
        # allow_nan=False is the safety net: a raw NaN that slipped past the
        # scrubbers raises instead of emitting invalid JSON.
        result = self._sample_result()
        result["wallSeconds"] = float("nan")
        with self.assertRaises(ValueError):
            mlib.serialize_mission_result(result)

    def test_params_from_dict_round_trip(self):
        # The spec missionParams block parses into the typed params objects.
        p = mlib.b1_params_from_dict({
            "throttle": 1.0,
            "apoapsisWindowMeters": {"min": 6000, "max": 30000},
            "chuteArmMaxRateMps": 30, "chuteFullDeployAltMeters": 1000,
            "landedSituations": ["LANDED", "SPLASHED"],
            "ascentTimeoutSeconds": 90,
            "coastTimeoutSeconds": 180,
            "descentTimeoutSeconds": 240,
        })
        self.assertEqual(p.apoapsis_window, (6000.0, 30000.0))
        self.assertEqual(p.landed_situations, ("LANDED", "SPLASHED"))
        q = mlib.b2_params_from_dict({
            "targetApoapsisMeters": 80000, "targetPeriapsisMeters": 80000,
            "apoErrorMeters": 5000, "periErrorMeters": 5000,
            "eccentricityMax": 0.02, "inclinationErrorDeg": 2.0,
            "ascentTimeoutSeconds": 420, "circularizeTimeoutSeconds": 300,
        })
        self.assertEqual(q.target_apoapsis, 80000.0)
        self.assertEqual(q.launch_site_latitude, 0.0)


# ---------------------------------------------------------------------------
# Vessel-lost / frozen-telemetry terminal (design "First live B1 flown-mission
# run": vessel-destroyed terminal).
# ---------------------------------------------------------------------------


class FrozenTelemetryPrimitiveTests(unittest.TestCase):
    """Guards the pure frozen-telemetry primitives: a frozen ADVANCE needs UT to
    strictly increase while the other four fields stay bit-identical; a frozen UT
    (paused game) or any field change is NOT an advance."""

    def _sig(self, **kw):
        return mlib.frozen_signature(snap(**kw))

    def test_advance_requires_ut_strictly_greater(self):
        a = self._sig(ut=1.0, **_FROZEN_FIELDS)
        b = self._sig(ut=2.0, **_FROZEN_FIELDS)
        self.assertTrue(mlib.advances_frozen(a, b))
        # Frozen UT (identical full signature, a paused sim) is NOT an advance.
        self.assertFalse(mlib.advances_frozen(a, a))
        # UT going backwards is not an advance either.
        self.assertFalse(mlib.advances_frozen(b, a))

    def test_advance_requires_other_fields_bit_identical(self):
        a = self._sig(ut=1.0, **_FROZEN_FIELDS)
        changed = dict(_FROZEN_FIELDS, apoapsis=14000.0001)
        b = mlib.frozen_signature(snap(ut=2.0, **changed))
        self.assertFalse(mlib.advances_frozen(a, b))

    def test_none_and_nan_never_advance(self):
        a = self._sig(ut=1.0, **_FROZEN_FIELDS)
        self.assertFalse(mlib.advances_frozen(None, a))
        self.assertFalse(mlib.advances_frozen(a, None))
        nan = self._sig(ut=float("nan"), **_FROZEN_FIELDS)
        self.assertFalse(mlib.advances_frozen(a, nan))
        self.assertFalse(mlib.advances_frozen(nan, a))


class VesselLostTerminalTests(unittest.TestCase):
    """Guards the runner-signaled vessel-lost terminal (design vessel-destroyed
    terminal): a ``vessel_lost`` snapshot terminates ANY phase as MISSION-ASSERT-FAIL
    with a loss_reason, and the machine is inert afterwards."""

    def test_vessel_lost_in_descent_terminates_assert_fail_and_is_idempotent(self):
        state = _b1_descent_state(B1_PARAMS)
        new, actions = mlib.b1_decide(state, snap(ut=10.0, vessel_lost=True))
        self.assertTrue(new.done)
        self.assertEqual(new.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIsNotNone(new.loss_reason)
        self.assertIn("vessel-lost", new.loss_reason)
        self.assertEqual(actions, [])
        # Once done the machine is inert (no repeated actions, state unchanged).
        again, acts2 = mlib.b1_decide(new, snap(ut=11.0))
        self.assertIs(again, new)
        self.assertEqual(acts2, [])

    def test_vessel_lost_in_prelaunch_also_terminates(self):
        # Runner-signaled loss is PHASE-INDEPENDENT: it fires even in PRELAUNCH,
        # where the frozen-telemetry detector is deliberately gated off.
        state = mlib.b1_initial_state(B1_PARAMS)
        new, actions = mlib.b1_decide(state, snap(ut=0.0, vessel_lost=True))
        self.assertTrue(new.done)
        self.assertEqual(new.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("vessel-lost", new.loss_reason)
        self.assertEqual(actions, [])
        self.assertEqual(new.phase, mlib.B1_PRELAUNCH)  # never left prelaunch

    def test_vessel_lost_terminates_b2(self):
        state = mlib.b2_initial_state(B2_PARAMS)
        state, _ = mlib.b2_decide(state, snap(ut=0.0))  # -> MJ-ASCENT
        new, actions = mlib.b2_decide(state, snap(ut=1.0, vessel_lost=True))
        self.assertTrue(new.done)
        self.assertEqual(new.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("vessel-lost", new.loss_reason)
        self.assertEqual(actions, [])


class FrozenTelemetryTerminalTests(unittest.TestCase):
    """Guards the airborne frozen-telemetry terminal (design vessel-destroyed
    terminal): N consecutive frozen samples terminate as MISSION-ASSERT-FAIL, a
    field change resets the run, a frozen UT holds it, and PRELAUNCH is exempt."""

    def _seed_sig(self, **kw):
        # A prior sample matching the frozen run's fields with a LOWER ut, so the
        # first frozen frame already registers as advance #1 (the Nth frozen frame
        # then trips the terminal at exactly the limit).
        return mlib.frozen_signature(snap(ut=0.0, **dict(_FROZEN_FIELDS, **kw)))

    def test_frozen_descent_terminates_at_exactly_the_limit(self):
        # The freeze sits ABOVE the chute-deploy altitude (5000 m > 2500 m) so
        # the chute never deploys mid-freeze: with the chute deployed the same
        # trip is now the DOWN success terminal (option A, B1DownTerminalTests);
        # this cell guards the chute-less ASSERT-FAIL path at the exact limit.
        limit = 4
        params = _b1_params_with_limit(limit)
        seed = self._seed_sig(altitude=5000.0)
        # N-1 frozen samples: counter climbs but still running.
        before, _ = drive_b1(_b1_descent_state(params, frozen_sig=seed),
                             _frozen_frames(limit - 1, altitude=5000.0))
        self.assertFalse(before.done)
        self.assertIsNone(before.loss_reason)
        self.assertEqual(before.frozen_count, limit - 1)
        # The Nth frozen sample trips the terminal.
        after, _ = drive_b1(_b1_descent_state(params, frozen_sig=seed),
                            _frozen_frames(limit, altitude=5000.0))
        self.assertTrue(after.done)
        self.assertEqual(after.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("frozen", after.loss_reason)
        self.assertIn(str(limit), after.loss_reason)

    def test_change_in_any_single_field_resets_the_counter(self):
        limit = 5
        params = _b1_params_with_limit(limit)
        for field_name in ("altitude", "vertical_speed", "apoapsis", "periapsis"):
            state = _b1_descent_state(params, frozen_sig=self._seed_sig())
            frames = _frozen_frames(limit - 1)  # count -> limit-1
            # A live sample changing ONE field (UT still advancing) breaks the run.
            changed = dict(_FROZEN_FIELDS)
            changed[field_name] = _FROZEN_FIELDS[field_name] + 1.0
            frames.append(snap(ut=float(limit), **changed))
            state, _ = drive_b1(state, frames)
            self.assertEqual(state.frozen_count, 0,
                             "changing %s must reset the counter" % field_name)
            self.assertFalse(state.done, "changing %s must not terminate" % field_name)

    def test_frozen_ut_does_not_increment_counter(self):
        # A paused game repeats the FULL signature (UT included). UT never advances,
        # so no frame is a frozen ADVANCE -> the counter stays 0, never terminal.
        limit = 4
        params = _b1_params_with_limit(limit)
        seed = self._seed_sig()
        paused = [snap(ut=0.0, **_FROZEN_FIELDS) for _ in range(2 * limit)]
        state, _ = drive_b1(_b1_descent_state(params, frozen_sig=seed), paused)
        self.assertEqual(state.frozen_count, 0)
        self.assertFalse(state.done)
        self.assertIsNone(state.loss_reason)

    def test_prelaunch_static_telemetry_never_trips(self):
        # PRELAUNCH pad telemetry is legitimately static; the detector is gated off
        # there. Prime the counter to limit-1 with a matching signature and feed a
        # frozen-advance-looking frame: it must NOT terminate -- it just enters ASCENT.
        limit = 2
        params = _b1_params_with_limit(limit)
        state = mlib.b1_initial_state(params)  # PRELAUNCH
        state = state.__class__(**{**state.__dict__,
                                   "frozen_sig": self._seed_sig(),
                                   "frozen_count": limit - 1})
        new, _ = mlib.b1_decide(state, snap(ut=1.0, **_FROZEN_FIELDS))
        self.assertEqual(new.phase, mlib.B1_ASCENT)
        self.assertIsNone(new.loss_reason)
        self.assertFalse(new.done)

    def test_frozen_mj_ascent_terminates_b2(self):
        # B2 sibling: the same frozen-telemetry terminal fires in MJ-ASCENT.
        limit = 4
        params = _b2_params_with_limit(limit)
        base = mlib.b2_initial_state(params)
        # Airborne-but-short-of-target orbit fields, so MJ-ASCENT does not transition
        # (apoapsis 50000 < target 75000 threshold) while the freeze accumulates.
        fields = dict(altitude=30000.0, vertical_speed=100.0, apoapsis=50000.0, periapsis=-100000.0)
        seed = mlib.frozen_signature(snap(ut=0.0, **fields))
        state = base.__class__(**{**base.__dict__, "phase": mlib.B2_MJ_ASCENT,
                                  "phase_entry_ut": 0.0, "frozen_sig": seed})
        frames = [snap(ut=1.0 + i, **fields) for i in range(limit)]
        state, _ = drive_b2(state, frames)
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("frozen", state.loss_reason)


class LossReasonVerdictTests(unittest.TestCase):
    """Guards resolve_flight_verdict's loss_reason branch (design vessel-destroyed
    terminal): a non-None loss_reason maps to MISSION-ASSERT-FAIL and is returned
    VERBATIM, BEFORE any assertion evaluation."""

    def test_loss_reason_returned_verbatim_before_assertions(self):
        state = mlib.b1_initial_state(B1_PARAMS)
        reason = "vessel-lost (custom terminal reason)"
        lost = state.__class__(**{**state.__dict__,
                                  "verdict": mlib.MISSION_ASSERT_FAIL,
                                  "loss_reason": reason, "done": True})
        # Assertions that WOULD all be met: proves the loss_reason path short-circuits
        # BEFORE assertion evaluation (a destroyed craft's residual telemetry, which
        # could spuriously satisfy the window, must never certify the flight OK).
        all_met = mlib.evaluate_b1_assertions(
            [snap(apoapsis=14000.0, situation="LANDED") for _ in range(4)], B1_PARAMS,
            craft_canopy_observed=True)
        self.assertTrue(mlib.all_assertions_met(all_met))
        verdict, out_reason = mlib.resolve_flight_verdict(lost, all_met)
        self.assertEqual(verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertEqual(out_reason, reason)  # verbatim, not "all telemetry assertions met"


class FrozenSampleLimitParamTests(unittest.TestCase):
    """Guards the frozenTelemetrySamples missionParam: absent -> default 10,
    present -> parsed int, for both B1 and B2."""

    _B1 = {
        "throttle": 1.0, "apoapsisWindowMeters": {"min": 6000, "max": 30000},
        "chuteArmMaxRateMps": 30, "chuteFullDeployAltMeters": 1000, "landedSituations": ["LANDED", "SPLASHED"],
        "ascentTimeoutSeconds": 90, "coastTimeoutSeconds": 180, "descentTimeoutSeconds": 240,
    }
    _B2 = {
        "targetApoapsisMeters": 80000, "targetPeriapsisMeters": 80000,
        "apoErrorMeters": 5000, "periErrorMeters": 5000, "eccentricityMax": 0.02,
        "inclinationErrorDeg": 2.0, "ascentTimeoutSeconds": 420, "circularizeTimeoutSeconds": 300,
    }

    def test_b1_default_and_parsed(self):
        self.assertEqual(mlib.b1_params_from_dict(self._B1).frozen_sample_limit, 10)
        p = mlib.b1_params_from_dict({**self._B1, "frozenTelemetrySamples": 25})
        self.assertEqual(p.frozen_sample_limit, 25)
        self.assertIsInstance(p.frozen_sample_limit, int)

    def test_b2_default_and_parsed(self):
        self.assertEqual(mlib.b2_params_from_dict(self._B2).frozen_sample_limit, 10)
        q = mlib.b2_params_from_dict({**self._B2, "frozenTelemetrySamples": 7})
        self.assertEqual(q.frozen_sample_limit, 7)
        self.assertIsInstance(q.frozen_sample_limit, int)


# ---------------------------------------------------------------------------
# B1 DOWN success terminal (operator decision 2026-07-20, option A): a
# canopy-borne impact at touchdown is a SUCCESSFUL end; B4 owns survival.
# Re-gated 2026-07-25 onto the OBSERVED canopy latch.
# ---------------------------------------------------------------------------


class ChuteUnobservableTerminalTests(unittest.TestCase):
    """The chute-unobservable terminal (RB-1 2026-09-27_1353): a pad hop whose runner
    READS the craft's parachutes but has never seen a parachute state by the DESCENT
    entry is watching the wrong parts (the fixture had kRPC read a clone). The machine
    must end there as MISSION-ASSERT-FAIL (INVALID(mission) at the harness, the
    vessel-lost terminal's class) BEFORE the arm, instead of commanding nothing and
    flying the Flea into the ground at 230 m/s. A Stowed read, a read that was never
    switched on, and a single faulted read after a readable pad must all leave the
    arm exactly where it was."""

    @staticmethod
    def _pad_hop(chute, read_on=True, entry_chute=None):
        """PRELAUNCH -> ASCENT -> COAST -> DESCENT entry; ``chute`` is the read on
        every pre-entry frame, ``entry_chute`` (default ``chute``) the entry frame's."""
        entry = chute if entry_chute is None else entry_chute
        kw = dict(chute_read_on=read_on)
        return [
            snap(ut=0.0, craft_chute_state=chute, **kw),
            snap(ut=2.0, stage_solid_fuel=10.0, apoapsis=5000.0, craft_chute_state=chute, **kw),
            snap(ut=6.0, stage_solid_fuel=0.0, apoapsis=14000.0, craft_chute_state=chute, **kw),
            snap(ut=10.0, vertical_speed=20.0, apoapsis=14200.0, craft_chute_state=chute, **kw),
            snap(ut=20.0, altitude=11900.0, vertical_speed=-5.0, apoapsis=14210.0,
                 craft_chute_state=entry, **kw),
        ]

    ARM = [Action(mlib.ACTION_SET_CHUTE_DEPLOY_ALTITUDE, 2500.0),
           Action(mlib.ACTION_DEPLOY_CHUTE)]

    def test_b1_unreadable_chute_at_descent_entry_ends_before_the_arm(self):
        state, per_frame = drive_b1(mlib.b1_initial_state(B1_PARAMS), self._pad_hop(""))
        self.assertTrue(state.done)
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, state.verdict)
        self.assertEqual(mlib.B1_DESCENT, state.phase)
        self.assertEqual([], per_frame[-1], "nothing may be commanded on unowned parts")
        self.assertFalse(state.chute_deployed)
        self.assertTrue(state.loss_reason.startswith(mlib.CHUTE_UNOBSERVABLE_REASON),
                        state.loss_reason)
        self.assertIn("craftChute=UNREAD", state.loss_reason)
        verdict, reason = mlib.resolve_flight_verdict(state, [])
        self.assertEqual((mlib.MISSION_ASSERT_FAIL, state.loss_reason), (verdict, reason))
        # Idempotent once done: a later recovery-style frame changes nothing.
        after, actions = mlib.b1_decide(state, snap(ut=30.0, altitude=0.0,
                                                    situation="LANDED",
                                                    chute_read_on=True))
        self.assertIs(state, after)
        self.assertEqual([], actions)

    def test_b1_stowed_chute_arms_unchanged(self):
        state, per_frame = drive_b1(mlib.b1_initial_state(B1_PARAMS),
                                    self._pad_hop(mlib.CHUTE_STATE_STOWED))
        self.assertFalse(state.done)
        self.assertIsNone(state.verdict)
        self.assertEqual(self.ARM, per_frame[-1])
        self.assertTrue(state.chute_deployed)

    def test_b1_one_faulted_read_after_a_readable_pad_does_not_trip(self):
        state, per_frame = drive_b1(mlib.b1_initial_state(B1_PARAMS),
                                    self._pad_hop(mlib.CHUTE_STATE_STOWED, entry_chute=""))
        self.assertFalse(state.done)
        self.assertEqual(self.ARM, per_frame[-1])

    def test_b1_without_the_chute_read_nothing_changes(self):
        state, per_frame = drive_b1(mlib.b1_initial_state(B1_PARAMS),
                                    self._pad_hop("", read_on=False))
        self.assertFalse(state.done)
        self.assertEqual(self.ARM, per_frame[-1])

    def test_b1_recovery_frame_after_a_landing_does_not_trip(self):
        # The benign "-" at alt=0 on recovery: the craft is down and gone, the chute
        # read is "" on the read-on runner. The machine is already LANDED and done.
        frames = self._pad_hop(mlib.CHUTE_STATE_STOWED) + [
            snap(ut=40.0, altitude=900.0, vertical_speed=-9.0, chute_read_on=True,
                 craft_chute_state=mlib.CHUTE_STATE_DEPLOYED),
            snap(ut=55.0, altitude=0.0, situation="LANDED", chute_read_on=True,
                 craft_chute_state=mlib.CHUTE_STATE_DEPLOYED),
            snap(ut=56.0, altitude=0.0, situation="LANDED", chute_read_on=True,
                 craft_chute_state=""),
        ]
        state, _ = drive_b1(mlib.b1_initial_state(B1_PARAMS), frames)
        self.assertEqual(mlib.B1_LANDED, state.phase)
        self.assertIsNone(state.verdict)
        self.assertIsNone(state.loss_reason)

    def test_b1_rb1_shape_readable_ascent_then_dark_trips(self):
        # RB-1 2026-09-27_1353 verbatim in shape: the chute read Stowed on the first
        # ascent polls, then "" on every poll after, through the DESCENT entry.
        frames = self._pad_hop("")
        frames[0] = replace(frames[0], craft_chute_state=mlib.CHUTE_STATE_STOWED)
        frames[1] = replace(frames[1], craft_chute_state=mlib.CHUTE_STATE_STOWED)
        state, per_frame = drive_b1(mlib.b1_initial_state(B1_PARAMS), frames)
        self.assertTrue(state.done)
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, state.verdict)
        self.assertEqual([], per_frame[-1])
        self.assertIn("on the last 3 frame(s)", state.loss_reason)
        self.assertIn("craftChute=Stowed", state.loss_reason)

    def test_the_streak_and_predicate(self):
        k = mlib.CHUTE_UNOBSERVABLE_DEBOUNCE_K
        on = snap(chute_read_on=True)
        self.assertEqual(3, mlib.advance_chute_unread_streak(2, on))
        self.assertEqual(0, mlib.advance_chute_unread_streak(
            2, snap(chute_read_on=True, craft_chute_state=mlib.CHUTE_STATE_STOWED)))
        self.assertEqual(0, mlib.advance_chute_unread_streak(2, snap()))
        self.assertEqual(0, mlib.advance_chute_unread_streak(
            2, snap(chute_read_on=True, vessel_lost=True)))
        self.assertTrue(mlib.chute_unobservable_at_descent(on, k))
        self.assertFalse(mlib.chute_unobservable_at_descent(on, k - 1))
        self.assertFalse(mlib.chute_unobservable_at_descent(
            snap(vessel_lost=True, chute_read_on=True), k))
        self.assertFalse(mlib.chute_unobservable_at_descent(snap(), k))
        self.assertFalse(mlib.chute_unobservable_at_descent(
            snap(chute_read_on=True, craft_chute_state=mlib.CHUTE_STATE_STOWED), k))

    def test_eva4_unreadable_chute_at_descent_entry_ends_before_the_arm(self):
        state, per_frame = drive_eva4(mlib.eva4_initial_state(EVA4_PARAMS),
                                      self._pad_hop(""))
        self.assertTrue(state.done)
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, state.verdict)
        self.assertEqual(mlib.EVA4_DESCENT, state.phase)
        self.assertEqual([], per_frame[-1])
        self.assertFalse(state.chute_armed)
        self.assertTrue(state.loss_reason.startswith(mlib.CHUTE_UNOBSERVABLE_REASON),
                        state.loss_reason)

    def test_eva4_stowed_chute_arms_unchanged(self):
        state, per_frame = drive_eva4(mlib.eva4_initial_state(EVA4_PARAMS),
                                      self._pad_hop(mlib.CHUTE_STATE_STOWED))
        self.assertFalse(state.done)
        self.assertEqual(self.ARM, per_frame[-1])
        self.assertEqual(0, state.chute_unread_streak)


class B1DownTerminalTests(unittest.TestCase):
    """Guards the DOWN terminal: vessel-lost / frozen in DESCENT with the canopy
    OBSERVED open ends DOWN (done, NO loss_reason, verdict None so assertions decide,
    settle tail skipped); without an observed canopy -- and in every other phase --
    the loss stays the ASSERT-FAIL loss_reason terminal. A regression here either
    fails a live B1 run that legitimately broke up at a canopy touchdown, or
    silently passes a terminal-velocity impact as a chuted landing."""

    def test_vessel_lost_in_descent_with_observed_canopy_is_down(self):
        state = _b1_descent_state(B1_PARAMS, chute_deployed=True,
                                  craft_chute_full_seen=True)
        # Establish the "reached the ground" leg: last finite altitude below
        # downMaxAltMeters (default 500) before the loss frame.
        state, _ = mlib.b1_decide(state, snap(ut=9.0, altitude=120.0))
        new, actions = mlib.b1_decide(state, snap(ut=10.0, vessel_lost=True))
        self.assertTrue(new.done)
        self.assertEqual(new.phase, mlib.B1_DOWN)
        self.assertIsNone(new.verdict)          # assertions decide, not the loss path
        self.assertIsNone(new.loss_reason)
        self.assertTrue(new.skip_settle_tail)   # vessel gone: no settle tail
        self.assertEqual(new.phases_reached[-1], mlib.B1_DOWN)
        self.assertEqual(actions, [])
        # Idempotent once done.
        again, acts2 = mlib.b1_decide(new, snap(ut=11.0))
        self.assertIs(again, new)
        self.assertEqual(acts2, [])

    def test_vessel_lost_in_descent_without_chute_stays_assert_fail(self):
        # No chute at all: the craft was destroyed mid-air, not a DOWN success.
        state = _b1_descent_state(B1_PARAMS)  # both latches default False
        new, _ = mlib.b1_decide(state, snap(ut=10.0, vessel_lost=True))
        self.assertTrue(new.done)
        self.assertEqual(new.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("vessel-lost", new.loss_reason)
        self.assertNotEqual(new.phase, mlib.B1_DOWN)
        self.assertFalse(new.skip_settle_tail)

    def test_commanded_but_never_open_chute_is_not_down(self):
        # THE regression (2026-07-25). This is the exact shape of every B1 run flown
        # before the fix: the machine ARMED the chute (chute_deployed=True), stock
        # never opened it (automateSafeDeploy = 0 + DeploySafe unsafe at terminal
        # velocity), the craft hit the ground at ~300 m/s and broke up. The old gate
        # read the COMMANDED latch and awarded that impact the "chute-deployed
        # impact" success terminal. It must now ASSERT-FAIL, and the reason must NAME
        # the inert chute so the failure explains itself.
        state = _b1_descent_state(B1_PARAMS, chute_deployed=True)
        state, _ = mlib.b1_decide(
            state, snap(ut=9.0, altitude=120.0, vertical_speed=-301.0,
                        craft_chute_state=mlib.CHUTE_STATE_ARMED))
        new, _ = mlib.b1_decide(state, snap(ut=10.0, vessel_lost=True))
        self.assertTrue(new.done)
        self.assertNotEqual(new.phase, mlib.B1_DOWN)
        self.assertEqual(new.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("craftChute=Armed", new.loss_reason)
        self.assertIn("canopyObserved=no", new.loss_reason)
        self.assertIn("armCommanded=yes", new.loss_reason)

    def test_unread_chute_state_fails_down_closed(self):
        # Fail-closed: a runner that never opted into the chute read (or whose every
        # read faulted) leaves craft_chute_state "" forever. That must NOT be
        # treated as a canopy -- the DOWN gate stays shut and the reason says UNREAD.
        state = _b1_descent_state(B1_PARAMS, chute_deployed=True)
        state, _ = mlib.b1_decide(state, snap(ut=9.0, altitude=120.0))
        new, _ = mlib.b1_decide(state, snap(ut=10.0, vessel_lost=True))
        self.assertNotEqual(new.phase, mlib.B1_DOWN)
        self.assertEqual(new.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("craftChute=UNREAD", new.loss_reason)

    def test_frozen_limit_in_descent_with_observed_canopy_is_down(self):
        # The frozen-telemetry variant of the same signal: N frozen samples with
        # the canopy OBSERVED open end DOWN, not ASSERT-FAIL. The freeze altitude
        # sits BELOW downMaxAltMeters (a freeze at altitude is the chute-ripped case
        # and stays ASSERT-FAIL - see the at-altitude sibling test).
        limit = 4
        params = _b1_params_with_limit(limit)
        low = dict(_FROZEN_FIELDS, altitude=150.0)
        seed = mlib.frozen_signature(snap(ut=0.0, **low))
        state = _b1_descent_state(params, chute_deployed=True,
                                  craft_chute_full_seen=True, frozen_sig=seed)
        state, _ = drive_b1(state, _frozen_frames(limit, altitude=150.0))
        self.assertTrue(state.done)
        self.assertEqual(state.phase, mlib.B1_DOWN)
        self.assertIsNone(state.verdict)
        self.assertIsNone(state.loss_reason)
        self.assertTrue(state.skip_settle_tail)

    def test_post_canopy_loss_at_altitude_stays_assert_fail(self):
        # Fable review of PR #1335, SF-1 (the masking scenario): canopy observed
        # open, craft destroyed at ~1800m (chute ripped / mid-air breakup).
        # "Reached the ground" is NOT satisfied, so DOWN must NOT be awarded.
        state = _b1_descent_state(B1_PARAMS, chute_deployed=True,
                                  craft_chute_full_seen=True)
        state, _ = mlib.b1_decide(state, snap(ut=9.0, altitude=1800.0))
        new, _ = mlib.b1_decide(state, snap(ut=10.0, vessel_lost=True))
        self.assertTrue(new.done)
        self.assertNotEqual(new.phase, mlib.B1_DOWN)
        self.assertEqual(new.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("last altitude 1800m", new.loss_reason)

    def test_frozen_limit_in_descent_without_canopy_stays_assert_fail(self):
        # A frozen DESCENT with no observed canopy is a mid-air destruction, not a
        # DOWN success. The freeze sits at 5000 m so the craft is nowhere near the
        # ground either.
        limit = 4
        params = _b1_params_with_limit(limit)
        seed = mlib.frozen_signature(snap(ut=0.0, **dict(_FROZEN_FIELDS, altitude=5000.0)))
        state = _b1_descent_state(params, frozen_sig=seed)
        state, _ = drive_b1(state, _frozen_frames(limit, altitude=5000.0))
        self.assertTrue(state.done)
        self.assertFalse(state.craft_chute_full_seen)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("frozen", state.loss_reason)
        self.assertNotEqual(state.phase, mlib.B1_DOWN)

    def test_earlier_phase_loss_still_fails_even_with_canopy_flag(self):
        # DOWN is DESCENT-scoped: a loss in COAST fails even if the canopy latch
        # were somehow set (an open chute does not make an ascent loss OK).
        base = mlib.b1_initial_state(B1_PARAMS)
        state = base.__class__(**{**base.__dict__, "phase": mlib.B1_COAST,
                                  "phase_entry_ut": 0.0, "chute_deployed": True,
                                  "craft_chute_full_seen": True})
        new, _ = mlib.b1_decide(state, snap(ut=5.0, vessel_lost=True))
        self.assertTrue(new.done)
        self.assertEqual(new.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("vessel-lost", new.loss_reason)
        self.assertNotEqual(new.phase, mlib.B1_DOWN)

    def test_down_state_with_met_assertions_resolves_mission_ok(self):
        # End-to-end verdict: DOWN (no loss_reason, verdict None) + met
        # assertions -> MISSION-OK.
        state = _b1_descent_state(B1_PARAMS, chute_deployed=True,
                                  craft_chute_full_seen=True)
        state, _ = mlib.b1_decide(state, snap(ut=9.0, altitude=80.0))
        state, _ = mlib.b1_decide(state, snap(ut=10.0, vessel_lost=True))
        outs = mlib.evaluate_b1_assertions(
            [snap(apoapsis=14000.0) for _ in range(4)], B1_PARAMS, down_terminal=True,
            craft_canopy_observed=True)
        verdict, reason = mlib.resolve_flight_verdict(state, outs)
        self.assertEqual(verdict, mlib.MISSION_OK, reason)

    def test_landed_situation_assertion_accepts_down(self):
        # The final frames of a DOWN flight carry no landed situation (the craft
        # is debris); down_terminal=True satisfies landedSituation and NAMES the
        # end in the value so the result JSON says which end it was.
        frames = [snap(apoapsis=14000.0, situation="FLYING"),
                  snap(ut=1.0, vessel_lost=True)]
        outs = mlib.evaluate_b1_assertions(frames, B1_PARAMS, down_terminal=True)
        sit = outs[1]
        self.assertEqual(sit.name, "landedSituation")
        self.assertTrue(sit.met)
        self.assertEqual(sit.value, "DOWN(canopy-borne impact)")
        self.assertTrue(sit.detail["downTerminal"])
        # Without the flag the same frames stay UNMET (the plain path unchanged).
        outs = mlib.evaluate_b1_assertions(frames, B1_PARAMS)
        self.assertFalse(outs[1].met)
        self.assertFalse(outs[1].detail["downTerminal"])

    def test_canopy_assertion_is_independent_of_the_terminal(self):
        # craftCanopyObserved is a THIRD assertion, deliberately not folded into
        # landedSituation: a craft that genuinely LANDED (not DOWN) with a chute that
        # never opened is still a failed B1, because a terminal-velocity impact is not
        # the surface this scenario claims. Both ends have to satisfy it.
        frames = [snap(apoapsis=14000.0, situation="LANDED")]
        outs = mlib.evaluate_b1_assertions(frames, B1_PARAMS,
                                           craft_canopy_observed=False)
        self.assertEqual([o.name for o in outs],
                         ["apoapsisWindow", "landedSituation", "craftCanopyObserved"])
        self.assertTrue(outs[1].met)        # it really did land
        self.assertFalse(outs[2].met)       # but never under a canopy
        canopy = outs[2]
        self.assertEqual(canopy.detail["required"], mlib.CHUTE_STATE_DEPLOYED)
        # And a met canopy flips it (and only it).
        outs = mlib.evaluate_b1_assertions(frames, B1_PARAMS,
                                           craft_canopy_observed=True)
        self.assertTrue(outs[2].met)

    def test_landed_with_unopened_chute_resolves_assert_fail(self):
        # End-to-end: the LANDED counterpart of the DOWN regression above. A flight
        # that reached a landed situation with no observed canopy must NOT be
        # MISSION-OK -- before 2026-07-25 nothing in the machine could tell the two
        # apart.
        base = mlib.b1_initial_state(B1_PARAMS)
        state = base.__class__(**{**base.__dict__, "phase": mlib.B1_LANDED,
                                  "done": True, "chute_deployed": True})
        outs = mlib.evaluate_b1_assertions(
            [snap(apoapsis=14000.0, situation="LANDED") for _ in range(4)],
            B1_PARAMS, craft_canopy_observed=False)
        verdict, reason = mlib.resolve_flight_verdict(state, outs)
        self.assertEqual(verdict, mlib.MISSION_ASSERT_FAIL, reason)
        self.assertIn("craftCanopyObserved", reason)


# ---------------------------------------------------------------------------
# B4 reentry+splashdown machine, params, and assertions.
# ---------------------------------------------------------------------------


B4_PARAMS = mlib.B4Params(
    target_apoapsis=80000.0,
    target_periapsis=80000.0,
    apo_error=5000.0,
    peri_error=5000.0,
    ascent_timeout=420.0,
    circularize_timeout=300.0,
    deorbit_periapsis=25000.0,
    retro_settle_seconds=10.0,
    warp_above_alt=45000.0,
    warp_hop_seconds=120.0,
    chute_deploy_alt=3000.0,
    deorbit_timeout=300.0,
    reentry_timeout=3600.0,
    descent_timeout=600.0,
    landed_situations=("LANDED", "SPLASHED"),
)


def drive_b4(state, frames):
    per_frame = []
    for f in frames:
        state, actions = mlib.b4_decide(state, f)
        per_frame.append(actions)
    return state, per_frame


def _b4_state(phase, **overrides):
    """A B4State pinned in ``phase`` with phase_entry_ut=0."""
    base = mlib.b4_initial_state(B4_PARAMS)
    fields = {**base.__dict__, "phase": phase, "phase_entry_ut": 0.0}
    fields.update(overrides)
    return base.__class__(**fields)


class B4MachineTests(unittest.TestCase):
    """Guards the B4 machine: the ascent half must behave exactly like B2 (latch
    AND window, staged launch, guarded circularize), ORBIT must NOT be terminal,
    the deorbit burn must wait out the attitude settle and stop at the periapsis
    target, warp hops must fire only above the altitude threshold while
    descending, and the splashdown situation is the only success terminal."""

    def test_full_happy_path_walk(self):
        state = mlib.b4_initial_state(B4_PARAMS)
        frames = [
            snap(ut=0.0),                                               # 0 PRELAUNCH->MJ-ASCENT
            snap(ut=60.0, apoapsis=40000.0),                            # 1 climbing
            snap(ut=180.0, apoapsis=78000.0, mj_ascent_complete=True),  # 2 ->CIRCULARIZE
            snap(ut=200.0, apoapsis=80000.0, periapsis=20000.0),        # 3 pe rising
            snap(ut=260.0, apoapsis=80000.0, periapsis=79000.0),        # 4 ->ORBIT (not done!)
            snap(ut=261.0, apoapsis=80000.0, periapsis=79000.0,
                 altitude=80000.0),                                     # 5 ORBIT->DEORBIT (retro AP)
            snap(ut=265.0, apoapsis=80001.0, periapsis=79000.0,
                 altitude=80001.0),                                     # 6 settle wait (4s < 10s)
            snap(ut=272.0, apoapsis=80002.0, periapsis=79000.5,
                 altitude=80002.0, ap_error=1.5),                       # 7 settled + aligned -> throttle
            snap(ut=280.0, apoapsis=80002.0, periapsis=60000.0,
                 altitude=80000.0),                                     # 8 burning
            snap(ut=300.0, apoapsis=80002.0, periapsis=24000.0,
                 altitude=79000.0),                                     # 9 ->REENTRY (cut+release+stage)
            snap(ut=310.0, altitude=70000.0, vertical_speed=50.0,
                 periapsis=24000.0),                                    # 10 ascending: NO warp
            snap(ut=320.0, altitude=71000.0, vertical_speed=-10.0,
                 periapsis=24000.0),                                    # 11 descending high -> hop
            snap(ut=440.0, altitude=75000.0, vertical_speed=-200.0,
                 periapsis=24000.0),                                    # 12 still exo -> hop (70km floor, SF-3)
            snap(ut=560.0, altitude=40000.0, vertical_speed=-300.0,
                 periapsis=24000.0),                                    # 13 below threshold: no warp
            snap(ut=600.0, altitude=2500.0, vertical_speed=-200.0),     # 14 ->SPLASHDOWN + chute
            snap(ut=650.0, altitude=1000.0, vertical_speed=-8.0,
                 situation="FLYING",
                 craft_chute_state=mlib.CHUTE_STATE_DEPLOYED),          # 15 descending on chute
            snap(ut=700.0, altitude=0.0, situation="SPLASHED",
                 craft_chute_state=mlib.CHUTE_STATE_DEPLOYED),          # 16 terminal
        ]
        state, per_frame = drive_b4(state, frames)
        self.assertTrue(state.done)
        self.assertEqual(state.phase, mlib.B4_SPLASHDOWN)
        self.assertIsNone(state.verdict)
        self.assertIsNone(state.loss_reason)
        self.assertTrue(state.chute_deployed)
        self.assertTrue(state.craft_chute_full_seen)
        self.assertEqual(state.phases_reached,
                         (mlib.B4_PRELAUNCH, mlib.B4_MJ_ASCENT, mlib.B4_CIRCULARIZE,
                          mlib.B4_ORBIT, mlib.B4_DEORBIT, mlib.B4_REENTRY,
                          mlib.B4_SPLASHDOWN))
        # Frame-by-frame actions: launch, circularize, retro AP, settle silence,
        # throttle, burn-end triple, warp hops only on 11/12, chute on 14.
        self.assertEqual(per_frame[0], [
            Action(mlib.ACTION_MJ_SET_TARGET_APOAPSIS, 80000.0),
            Action(mlib.ACTION_MJ_ENABLE_AUTOSTAGE),
            Action(mlib.ACTION_MJ_ENGAGE_ASCENT),
            Action(mlib.ACTION_ACTIVATE_STAGE)])
        self.assertEqual(per_frame[2], [Action(mlib.ACTION_MJ_EXECUTE_CIRCULARIZATION)])
        self.assertEqual(per_frame[4], [])
        self.assertEqual(per_frame[5], [Action(mlib.ACTION_AP_POINT_RETROGRADE)])
        self.assertEqual(per_frame[6], [])   # attitude still settling: no throttle
        self.assertEqual(per_frame[7], [Action(mlib.ACTION_SET_THROTTLE, 1.0)])
        self.assertEqual(per_frame[8], [])   # burn latch: throttle issued ONCE
        # The cut and the stage never share a frame (2026-09-24_1657: a same-frame
        # stage fired at full throttle and blew up the pod).
        self.assertEqual(per_frame[9], [Action(mlib.ACTION_CUT_THROTTLE, 0.0),
                                        Action(mlib.ACTION_AP_DISENGAGE)])
        # 10 s after the cutoff (> stageSettleSeconds): the owed stage, and
        # nothing else on that frame.
        self.assertEqual(per_frame[10], [Action(mlib.ACTION_ACTIVATE_STAGE)])
        self.assertEqual(per_frame[11], [Action(mlib.ACTION_WARP_TO, 320.0 + 120.0)])
        self.assertEqual(per_frame[12], [Action(mlib.ACTION_WARP_TO, 440.0 + 120.0)])
        self.assertEqual(per_frame[13], [])  # below warpAboveAltMeters: no hop
        self.assertEqual(per_frame[14], [Action(mlib.ACTION_DEPLOY_CHUTE)])
        self.assertEqual(per_frame[16], [])

    def test_orbit_is_not_terminal(self):
        # Regression vs B2 (where ORBIT sets done): B4 must keep flying.
        state = _b4_state(mlib.B4_CIRCULARIZE)
        state, _ = mlib.b4_decide(state, snap(ut=10.0, periapsis=79000.0))
        self.assertEqual(state.phase, mlib.B4_ORBIT)
        self.assertFalse(state.done)

    def test_mj_ascent_needs_latch_and_window(self):
        # VERBATIM the B2 gate: window alone (no latch) must not advance.
        state = _b4_state(mlib.B4_MJ_ASCENT)
        state, actions = mlib.b4_decide(state, snap(ut=60.0, apoapsis=78000.0))
        self.assertEqual(state.phase, mlib.B4_MJ_ASCENT)
        self.assertEqual(actions, [])
        # Latch alone (apoapsis short) must not advance either.
        state, actions = mlib.b4_decide(
            state, snap(ut=61.0, apoapsis=60000.0, mj_ascent_complete=True))
        self.assertEqual(state.phase, mlib.B4_MJ_ASCENT)
        self.assertEqual(actions, [])

    def test_deorbit_burn_waits_out_settle_then_throttles_once(self):
        state = _b4_state(mlib.B4_DEORBIT)
        # Before the 10 s settle: no throttle even when aligned (the snapshot
        # ap_error default is NaN = not aligned per SF-2, so aligned frames set
        # it explicitly).
        state, actions = mlib.b4_decide(state, snap(ut=4.0, periapsis=79000.0, ap_error=0.0))
        self.assertEqual(actions, [])
        self.assertFalse(state.burn_started)
        # Past the settle AND aligned: exactly one throttle-up.
        state, actions = mlib.b4_decide(state, snap(ut=11.0, periapsis=79000.0, ap_error=0.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_THROTTLE, 1.0)])
        self.assertTrue(state.burn_started)
        state, actions = mlib.b4_decide(state, snap(ut=12.0, periapsis=70000.0, ap_error=0.0))
        self.assertEqual(actions, [])

    def test_service_stage_waits_for_the_throttle_cut_to_land(self):
        state = _b4_state(mlib.B4_DEORBIT, burn_started=True)
        # Periapsis target met: cut + release, stage OWED, no stage this frame.
        state, actions = mlib.b4_decide(
            state, snap(ut=100.0, periapsis=20000.0, altitude=83000.0))
        self.assertEqual(state.phase, mlib.B4_REENTRY)
        self.assertEqual(actions, [Action(mlib.ACTION_CUT_THROTTLE, 0.0),
                                   Action(mlib.ACTION_AP_DISENGAGE)])
        self.assertEqual(state.stages_owed, 1)
        self.assertEqual(state.last_stage_ut, 100.0)
        # Inside the settle: nothing, not even a warp hop on a descending exo frame.
        state, actions = mlib.b4_decide(
            state, snap(ut=101.0, altitude=83000.0, vertical_speed=-5.0))
        self.assertEqual(actions, [])
        self.assertEqual(state.stages_owed, 1)
        # A non-finite UT never pays the stage (fails closed to the budget).
        state, actions = mlib.b4_decide(
            state, snap(ut=float("nan"), altitude=83000.0, vertical_speed=-5.0))
        self.assertEqual(actions, [])
        self.assertEqual(state.stages_owed, 1)
        # Settle elapsed (inclusive): exactly one stage, and nothing else that frame.
        state, actions = mlib.b4_decide(
            state, snap(ut=102.0, altitude=83000.0, vertical_speed=-5.0))
        self.assertEqual(actions, [Action(mlib.ACTION_ACTIVATE_STAGE)])
        self.assertEqual(state.stages_owed, 0)
        # Next frame: ordinary REENTRY (the warp hop resumes), no second stage.
        state, actions = mlib.b4_decide(
            state, snap(ut=103.0, altitude=83000.0, vertical_speed=-5.0))
        self.assertEqual(actions, [Action(mlib.ACTION_WARP_TO, 103.0 + 120.0)])

    def test_multiple_owed_stages_are_spaced_by_the_settle(self):
        params = B4_PARAMS.__class__(**{**B4_PARAMS.__dict__, "reentry_stage_count": 3})
        base = mlib.b4_initial_state(params)
        state = base.__class__(**{**base.__dict__, "phase": mlib.B4_DEORBIT,
                                  "burn_started": True})
        state, actions = mlib.b4_decide(state, snap(ut=100.0, periapsis=20000.0))
        self.assertEqual(state.stages_owed, 3)
        self.assertNotIn(Action(mlib.ACTION_ACTIVATE_STAGE), actions)
        stages_at = []
        for ut in (101.0, 102.0, 103.0, 104.0, 104.5, 106.0, 107.0):
            state, actions = mlib.b4_decide(
                state, snap(ut=ut, altitude=83000.0, vertical_speed=5.0))
            if Action(mlib.ACTION_ACTIVATE_STAGE) in actions:
                self.assertEqual(actions, [Action(mlib.ACTION_ACTIVATE_STAGE)])
                stages_at.append(ut)
        # 2 s after the cutoff, then 2 s after each activation; never more than owed.
        self.assertEqual(stages_at, [102.0, 104.0, 106.0])
        self.assertEqual(state.stages_owed, 0)

    def test_params_parse_the_stage_shed_keys(self):
        p = mlib.b4_params_from_dict({"stageSettleSeconds": 3, "reentryStageCount": 3})
        self.assertEqual(p.stage_settle_seconds, 3.0)
        self.assertEqual(p.reentry_stage_count, 3)
        self.assertIsInstance(p.reentry_stage_count, int)
        d = mlib.b4_params_from_dict({})
        self.assertEqual((d.stage_settle_seconds, d.reentry_stage_count), (2.0, 1))

    def test_pending_stage_still_flakes_on_the_reentry_budget(self):
        state = _b4_state(mlib.B4_REENTRY, stages_owed=1, last_stage_ut=0.0)
        state, actions = mlib.b4_decide(state, snap(ut=4000.0, altitude=83000.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(actions, [])

    def test_deorbit_burn_gated_on_attitude_error(self):
        # First live B4 flight (2026-07-20): a time-only settle burned mid-flip
        # (ship pointing radial, apoapsis 84km -> 382km). The burn must wait
        # for BOTH the settle time AND AutoPilot alignment.
        state = _b4_state(mlib.B4_DEORBIT)
        # Settled but still flipping (90 deg off): no throttle.
        state, actions = mlib.b4_decide(
            state, snap(ut=20.0, periapsis=79000.0, ap_error=90.0))
        self.assertEqual(actions, [])
        self.assertFalse(state.burn_started)
        # Still misaligned above the 5 deg default: no throttle.
        state, actions = mlib.b4_decide(
            state, snap(ut=30.0, periapsis=79000.0, ap_error=5.1))
        self.assertEqual(actions, [])
        self.assertFalse(state.burn_started)
        # Aligned: throttle up.
        state, actions = mlib.b4_decide(
            state, snap(ut=40.0, periapsis=79000.0, ap_error=3.2))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_THROTTLE, 1.0)])
        self.assertTrue(state.burn_started)

    def test_deorbit_nan_attitude_error_never_burns(self):
        # NaN = AP unreadable/not engaged: the gate fails closed and the phase
        # ends as the bounded deorbit-budget flake, never a blind burn.
        state = _b4_state(mlib.B4_DEORBIT)
        state, actions = mlib.b4_decide(
            state, snap(ut=50.0, periapsis=79000.0, ap_error=float("nan")))
        self.assertEqual(actions, [])
        self.assertFalse(state.burn_started)
        # Budget expiry (deorbit_timeout default 300) -> MISSION-FLAKE.
        state, actions = mlib.b4_decide(
            state, snap(ut=400.0, periapsis=79000.0, ap_error=float("nan")))
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertTrue(state.done)

    def test_vessel_lost_in_deorbit_is_assert_fail(self):
        state = _b4_state(mlib.B4_DEORBIT, burn_started=True)
        new, actions = mlib.b4_decide(state, snap(ut=20.0, vessel_lost=True))
        self.assertTrue(new.done)
        self.assertEqual(new.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("vessel-lost", new.loss_reason)
        self.assertEqual(actions, [])

    def test_vessel_lost_in_splashdown_with_chute_is_still_assert_fail(self):
        # B4 has NO DOWN equivalent: even chute-deployed, a lost vessel in the
        # descent is a failed survival contract (the reentry burned it up or the
        # splashdown destroyed it).
        state = _b4_state(mlib.B4_SPLASHDOWN, chute_deployed=True)
        new, _ = mlib.b4_decide(state, snap(ut=20.0, vessel_lost=True))
        self.assertTrue(new.done)
        self.assertEqual(new.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("vessel-lost", new.loss_reason)
        self.assertFalse(getattr(new, "skip_settle_tail", False))

    def test_frozen_telemetry_in_reentry_is_assert_fail(self):
        limit = 4
        params = B4_PARAMS.__class__(**{**B4_PARAMS.__dict__, "frozen_sample_limit": limit})
        fields = dict(altitude=60000.0, vertical_speed=-200.0,
                      apoapsis=80000.0, periapsis=24000.0)
        seed = mlib.frozen_signature(snap(ut=0.0, **fields))
        base = mlib.b4_initial_state(params)
        state = base.__class__(**{**base.__dict__, "phase": mlib.B4_REENTRY,
                                  "phase_entry_ut": 0.0, "frozen_sig": seed})
        frames = [snap(ut=1.0 + i, **fields) for i in range(limit)]
        state, _ = drive_b4(state, frames)
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("frozen", state.loss_reason)

    def test_budget_flakes_name_their_phase(self):
        # Every timed phase must flake past its budget, naming itself.
        cells = [
            (mlib.B4_MJ_ASCENT, snap(ut=500.0, apoapsis=40000.0)),          # > 420
            (mlib.B4_CIRCULARIZE, snap(ut=400.0, periapsis=20000.0)),       # > 300
            (mlib.B4_DEORBIT, snap(ut=400.0, periapsis=79000.0)),           # > 300
            (mlib.B4_REENTRY, snap(ut=4000.0, altitude=60000.0,
                                   vertical_speed=-10.0)),                  # > 3600
            (mlib.B4_SPLASHDOWN, snap(ut=700.0, altitude=500.0,
                                      situation="FLYING")),                 # > 600
        ]
        for phase, frame in cells:
            with self.subTest(phase=phase):
                overrides = {"burn_started": True} if phase == mlib.B4_DEORBIT else {}
                state = _b4_state(phase, **overrides)
                state, actions = mlib.b4_decide(state, frame)
                self.assertTrue(state.done)
                self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
                self.assertEqual(state.flake_phase, phase)
                self.assertEqual(actions, [], "a flaked frame must emit no actions")

    def test_no_warp_hop_on_flaked_reentry_frame(self):
        # The frame that flakes REENTRY must not ALSO command a warp hop.
        state = _b4_state(mlib.B4_REENTRY)
        state, actions = mlib.b4_decide(
            state, snap(ut=4000.0, altitude=60000.0, vertical_speed=-100.0))
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(actions, [])

    def test_done_state_is_idempotent(self):
        state = _b4_state(mlib.B4_SPLASHDOWN, done=True)
        new, actions = mlib.b4_decide(state, snap(ut=999.0))
        self.assertIs(new, state)
        self.assertEqual(actions, [])


class B4ParamTests(unittest.TestCase):
    """Guards b4_params_from_dict: spec keys parse into the typed params, and the
    deorbit-side defaults hold when the optional keys are absent."""

    _REQUIRED = {
        "targetApoapsisMeters": 80000, "targetPeriapsisMeters": 80000,
        "apoErrorMeters": 5000, "periErrorMeters": 5000,
        "ascentTimeoutSeconds": 420, "circularizeTimeoutSeconds": 300,
        "deorbitPeriapsisMeters": 25000, "retroSettleSeconds": 10,
        "warpAboveAltMeters": 45000, "warpHopSeconds": 120,
        "chuteDeployAltMeters": 3000, "deorbitTimeoutSeconds": 300,
        "reentryTimeoutSeconds": 3600, "descentTimeoutSeconds": 600,
        "landedSituations": ["LANDED", "SPLASHED"],
    }

    def test_full_spec_dict_round_trip(self):
        p = mlib.b4_params_from_dict(dict(self._REQUIRED))
        self.assertEqual(p.target_apoapsis, 80000.0)
        self.assertEqual(p.deorbit_periapsis, 25000.0)
        self.assertEqual(p.retro_settle_seconds, 10.0)
        self.assertEqual(p.warp_above_alt, 45000.0)
        self.assertEqual(p.warp_hop_seconds, 120.0)
        self.assertEqual(p.chute_deploy_alt, 3000.0)
        self.assertEqual(p.landed_situations, ("LANDED", "SPLASHED"))
        self.assertEqual(p.frozen_sample_limit, 10)  # default when absent

    def test_defaults_when_keys_absent(self):
        p = mlib.b4_params_from_dict({})
        self.assertEqual(p.deorbit_periapsis, 25000.0)
        self.assertEqual(p.retro_settle_seconds, 10.0)
        self.assertEqual(p.warp_above_alt, 70000.0)
  # exo-only hops (SF-3)
        self.assertEqual(p.warp_hop_seconds, 120.0)
        self.assertEqual(p.chute_deploy_alt, 3000.0)
        self.assertEqual(p.deorbit_timeout, 300.0)
        self.assertEqual(p.reentry_timeout, 3600.0)
        self.assertEqual(p.descent_timeout, 600.0)
        self.assertEqual(p.frozen_sample_limit, 10)

    def test_frozen_limit_parsed(self):
        p = mlib.b4_params_from_dict({**self._REQUIRED, "frozenTelemetrySamples": 7})
        self.assertEqual(p.frozen_sample_limit, 7)
        self.assertIsInstance(p.frozen_sample_limit, int)


class B4CanopyLatchTests(unittest.TestCase):
    """Guards B4's OBSERVED canopy latch (known-gate 7): SPLASHDOWN-scoped,
    debounced over B4_CANOPY_DEBOUNCE_K live Deployed reads, sticky once earned,
    never fed by a vessel_lost frame, and never earned by the commanded latch."""

    DEP = mlib.CHUTE_STATE_DEPLOYED

    def _drive(self, state, frames):
        for f in frames:
            state, _ = mlib.b4_decide(state, f)
        return state

    def test_reentry_entry_frame_commands_but_does_not_observe(self):
        state = _b4_state(mlib.B4_REENTRY)
        state, actions = mlib.b4_decide(
            state, snap(ut=10.0, altitude=2900.0, vertical_speed=-200.0,
                        craft_chute_state=self.DEP))
        self.assertEqual(state.phase, mlib.B4_SPLASHDOWN)
        self.assertEqual(actions, [Action(mlib.ACTION_DEPLOY_CHUTE)])
        self.assertTrue(state.chute_deployed)
        # The read on the REENTRY frame predates the deploy: phase-scoped out.
        self.assertEqual(state.canopy_seen_streak, 0)
        self.assertFalse(state.craft_chute_full_seen)

    def test_debounce_needs_consecutive_deployed_reads(self):
        state = _b4_state(mlib.B4_SPLASHDOWN, chute_deployed=True)
        state = self._drive(state, [
            snap(ut=1.0, altitude=2000.0, situation="FLYING", craft_chute_state=self.DEP),
            snap(ut=2.0, altitude=1900.0, situation="FLYING", craft_chute_state="Armed"),
        ])
        self.assertEqual(state.canopy_seen_streak, 0)
        self.assertFalse(state.craft_chute_full_seen)
        state = self._drive(state, [
            snap(ut=3.0, altitude=1800.0, situation="FLYING", craft_chute_state=self.DEP),
            snap(ut=4.0, altitude=1700.0, situation="FLYING", craft_chute_state=self.DEP),
        ])
        self.assertTrue(state.craft_chute_full_seen)

    def test_latch_is_sticky_after_a_cut(self):
        state = _b4_state(mlib.B4_SPLASHDOWN, chute_deployed=True)
        state = self._drive(state, [
            snap(ut=1.0, altitude=900.0, situation="FLYING", craft_chute_state=self.DEP),
            snap(ut=2.0, altitude=800.0, situation="FLYING", craft_chute_state=self.DEP),
            snap(ut=3.0, altitude=0.0, situation="SPLASHED", craft_chute_state="Cut"),
        ])
        self.assertTrue(state.done)
        self.assertTrue(state.craft_chute_full_seen)
        self.assertEqual(state.last_chute_state, "Cut")

    def test_deployed_reads_before_splashdown_never_count(self):
        # A stale / handoff Deployed read during REENTRY must not pre-load the
        # streak: the latch only runs on SPLASHDOWN frames.
        state = _b4_state(mlib.B4_REENTRY)
        state = self._drive(state, [
            snap(ut=1.0, altitude=40000.0, vertical_speed=-300.0,
                 craft_chute_state=self.DEP),
            snap(ut=2.0, altitude=30000.0, vertical_speed=-300.0,
                 craft_chute_state=self.DEP),
        ])
        self.assertEqual(state.phase, mlib.B4_REENTRY)
        self.assertEqual(state.canopy_seen_streak, 0)
        self.assertFalse(state.craft_chute_full_seen)
        self.assertEqual(state.last_chute_state, self.DEP)   # diagnostic still tracks

    def test_vessel_lost_frame_never_feeds_the_latch(self):
        state = _b4_state(mlib.B4_SPLASHDOWN, chute_deployed=True, canopy_seen_streak=1)
        new, _ = mlib.b4_decide(state, snap(ut=5.0, vessel_lost=True,
                                            craft_chute_state=self.DEP))
        self.assertFalse(new.craft_chute_full_seen)
        self.assertEqual(new.verdict, mlib.MISSION_ASSERT_FAIL)

    def test_inert_chute_splashdown_reds_through_the_assertion(self):
        # B1's old failure shape on B4: the deploy is commanded, the chute stays
        # Armed all the way down, and the craft still reaches SPLASHED. The machine
        # terminal is reached (verdict None), and the OBSERVED row must red it.
        state = _b4_state(mlib.B4_REENTRY)
        state = self._drive(state, [
            snap(ut=1.0, altitude=2900.0, vertical_speed=-200.0, situation="FLYING"),
            snap(ut=2.0, altitude=2000.0, vertical_speed=-200.0, situation="FLYING",
                 craft_chute_state="Armed"),
            snap(ut=3.0, altitude=0.0, situation="SPLASHED", craft_chute_state="Armed"),
        ])
        self.assertTrue(state.done)
        self.assertIsNone(state.verdict)
        self.assertTrue(state.chute_deployed)
        self.assertFalse(state.craft_chute_full_seen)
        frames = [snap(apoapsis=80000.0, situation="FLYING"),
                  snap(apoapsis=79900.0, situation="SPLASHED")]
        outs = mlib.evaluate_b4_assertions(
            frames, B4_PARAMS,
            phases_reached=(mlib.B4_PRELAUNCH, mlib.B4_MJ_ASCENT, mlib.B4_CIRCULARIZE,
                            mlib.B4_ORBIT, mlib.B4_DEORBIT, mlib.B4_REENTRY,
                            mlib.B4_SPLASHDOWN),
            craft_canopy_observed=state.craft_chute_full_seen,
            arm_commanded=state.chute_deployed,
            last_chute_state=state.last_chute_state)
        verdict, _ = mlib.resolve_flight_verdict(state, outs)
        self.assertEqual(verdict, mlib.MISSION_ASSERT_FAIL)

    def test_loss_after_deploy_names_the_observed_chute(self):
        state = _b4_state(mlib.B4_SPLASHDOWN, chute_deployed=True,
                          last_chute_state="Armed")
        new, _ = mlib.b4_decide(state, snap(ut=5.0, vessel_lost=True))
        self.assertIn("vessel-lost", new.loss_reason)
        self.assertIn("craftChute=Armed", new.loss_reason)
        self.assertIn("canopyObserved=no", new.loss_reason)
        self.assertIn("armCommanded=yes", new.loss_reason)

    def test_loss_before_deploy_reason_is_unchanged(self):
        state = _b4_state(mlib.B4_REENTRY)
        new, _ = mlib.b4_decide(state, snap(ut=5.0, vessel_lost=True))
        self.assertEqual(new.loss_reason,
                         "vessel-lost (unreadable after repeated telemetry failures)")


class B4AssertionTests(unittest.TestCase):
    """Guards evaluate_b4_assertions: terminal-focused, derivable from frames +
    phase evidence, no orbital precision post-deorbit."""

    def _phases(self, through_orbit=True):
        if through_orbit:
            return (mlib.B4_PRELAUNCH, mlib.B4_MJ_ASCENT, mlib.B4_CIRCULARIZE,
                    mlib.B4_ORBIT, mlib.B4_DEORBIT, mlib.B4_REENTRY, mlib.B4_SPLASHDOWN)
        return (mlib.B4_PRELAUNCH, mlib.B4_MJ_ASCENT)

    def _frames(self, peak=80000.0, final="SPLASHED"):
        return [snap(apoapsis=peak, situation="FLYING"),
                snap(apoapsis=peak - 100.0, situation=final)]

    def test_all_met(self):
        outs = mlib.evaluate_b4_assertions(self._frames(), B4_PARAMS,
                                           phases_reached=self._phases(),
                                           craft_canopy_observed=True)
        self.assertEqual([o.name for o in outs],
                         ["reachedOrbit", "apoapsisFloor", "landedSituation",
                          "craftCanopyObserved"])
        self.assertTrue(mlib.all_assertions_met(outs))
        self.assertEqual(outs[0].value, mlib.B4_SPLASHDOWN)  # deepest phase
        self.assertEqual(outs[1].value, 80000.0)             # the peak
        self.assertEqual(outs[2].value, "SPLASHED")

    def test_orbit_never_reached_unmet(self):
        outs = mlib.evaluate_b4_assertions(self._frames(), B4_PARAMS,
                                           phases_reached=self._phases(False),
                                           craft_canopy_observed=True)
        self.assertFalse(outs[0].met)
        self.assertEqual(outs[0].value, mlib.B4_MJ_ASCENT)

    def test_apoapsis_floor_boundary_inclusive(self):
        # floor = 80000 - 5000 = 75000: exactly 75000 met, just below unmet.
        outs = mlib.evaluate_b4_assertions(self._frames(peak=75000.0), B4_PARAMS,
                                           phases_reached=self._phases(),
                                           craft_canopy_observed=True)
        self.assertTrue(outs[1].met)
        outs = mlib.evaluate_b4_assertions(self._frames(peak=74999.0), B4_PARAMS,
                                           phases_reached=self._phases(),
                                           craft_canopy_observed=True)
        self.assertFalse(outs[1].met)

    def test_all_nan_apoapsis_unmet_value_null(self):
        frames = [snap(apoapsis=float("nan"), situation="SPLASHED") for _ in range(3)]
        outs = mlib.evaluate_b4_assertions(frames, B4_PARAMS,
                                           phases_reached=self._phases(),
                                           craft_canopy_observed=True)
        self.assertFalse(outs[1].met)
        self.assertIsNone(outs[1].to_dict()["value"])

    def test_final_situation_and_chute(self):
        outs = mlib.evaluate_b4_assertions(self._frames(final="FLYING"), B4_PARAMS,
                                           phases_reached=self._phases(),
                                           craft_canopy_observed=False)
        self.assertFalse(outs[2].met)   # never landed
        self.assertFalse(outs[3].met)   # canopy never observed
        self.assertIs(outs[3].value, False)
        self.assertEqual(outs[3].detail["lastChuteState"], "UNREAD")

    def test_commanded_chute_without_observed_canopy_is_unmet(self):
        # Known-gate 7: the old chuteDeployed row read the COMMANDED latch and was
        # met by any run that emitted the deploy action. A splashed craft whose
        # chute was commanded but never read Deployed must red this row.
        outs = mlib.evaluate_b4_assertions(self._frames(), B4_PARAMS,
                                           phases_reached=self._phases(),
                                           craft_canopy_observed=False,
                                           arm_commanded=True,
                                           last_chute_state="Armed")
        self.assertTrue(outs[2].met)    # SPLASHED
        self.assertFalse(outs[3].met)
        self.assertFalse(mlib.all_assertions_met(outs))
        self.assertTrue(outs[3].detail["armCommanded"])
        self.assertEqual(outs[3].detail["lastChuteState"], "Armed")
        self.assertEqual(outs[3].detail["required"], mlib.CHUTE_STATE_DEPLOYED)

    def test_loss_reason_short_circuits_before_assertions(self):
        # A B4 vessel-lost terminal must fail even with all-met assertions (the
        # survival contract; mirrors the B1 LossReasonVerdictTests cell).
        state = _b4_state(mlib.B4_REENTRY)
        state, _ = mlib.b4_decide(state, snap(ut=20.0, vessel_lost=True))
        outs = mlib.evaluate_b4_assertions(self._frames(), B4_PARAMS,
                                           phases_reached=self._phases(),
                                           craft_canopy_observed=True)
        self.assertTrue(mlib.all_assertions_met(outs))
        verdict, reason = mlib.resolve_flight_verdict(state, outs)
        self.assertEqual(verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("vessel-lost", reason)


B5_PARAMS = mlib.B5Params(
    target_apoapsis=80000.0,
    target_periapsis=80000.0,
    apo_error=5000.0,
    peri_error=5000.0,
    ascent_timeout=420.0,
    circularize_timeout=300.0,
    target_body="Mun",
    home_body="Kerbin",
    transfer_min_apoapsis=10_000_000.0,
    course_correct_periapsis=60000.0,
    plan_timeout=300.0,
    plan_retry_seconds=30.0,
    transfer_burn_timeout=4000.0,
    coast_timeout=400_000.0,
    flyby_timeout=300_000.0,
    coast_warp_factor=6,
    flyby_warp_factor=5,
    target_periapsis_floor=10000.0,
)


def drive_b5(state, frames):
    per_frame = []
    for f in frames:
        state, actions = mlib.b5_decide(state, f)
        per_frame.append(actions)
    return state, per_frame


def _b5_state(phase, **overrides):
    """A B5State pinned in ``phase`` with phase_entry_ut=0."""
    base = mlib.b5_initial_state(B5_PARAMS)
    fields = {**base.__dict__, "phase": phase, "phase_entry_ut": 0.0}
    fields.update(overrides)
    return base.__class__(**fields)


class B5MachineTests(unittest.TestCase):
    """Guards the B5 machine: the ascent half must behave exactly like B4/B2,
    the plan phases must hand a node to the executor exactly once and re-plan
    only while no node exists, the TLI-burn exit needs BOTH an empty node list
    AND the apoapsis floor, the coast/flyby SOI gates dispatch on body name
    (with "" staying in phase), and RETURN entry is the only success terminal."""

    def test_full_happy_path_walk(self):
        state = mlib.b5_initial_state(B5_PARAMS)
        frames = [
            snap(ut=0.0, body="Kerbin"),                                # 0 PRELAUNCH->MJ-ASCENT
            snap(ut=180.0, apoapsis=78000.0, mj_ascent_complete=True,
                 body="Kerbin"),                                        # 1 ->CIRCULARIZE
            snap(ut=260.0, apoapsis=80000.0, periapsis=79000.0,
                 body="Kerbin"),                                        # 2 ->ORBIT
            snap(ut=261.0, apoapsis=80000.0, periapsis=79000.0,
                 body="Kerbin"),                                        # 3 ORBIT->PLAN-TRANSFER (target+plan)
            snap(ut=265.0, apoapsis=80000.0, periapsis=79000.0,
                 body="Kerbin", node_count=1),                          # 4 node -> TRANSFER-BURN (execute)
            snap(ut=300.0, apoapsis=80000.0, periapsis=79000.0,
                 body="Kerbin", node_count=1),                          # 5 executor warping/burning
            snap(ut=2200.0, apoapsis=11_500_000.0, periapsis=79000.0,
                 body="Kerbin", node_count=0,
                 altitude=90_000.0),                                    # 6 burn done -> COAST
            snap(ut=2210.0, apoapsis=11_500_000.0, body="Kerbin",
                 altitude=95_000.0),                                    # 7 trigger 0 -> PLAN-CORRECTION (round 1)
            snap(ut=2230.0, apoapsis=11_500_000.0, body="Kerbin",
                 node_count=1),                                         # 8 node -> CORRECTION-BURN (AP point)
            snap(ut=2235.0, apoapsis=11_500_000.0, body="Kerbin",
                 node_count=1, node_dv=110.0, ap_error=1.4),            # 9 settling (streak 1) -> flip phys warp
            snap(ut=2245.0, apoapsis=11_500_000.0, body="Kerbin",
                 node_count=1, node_dv=110.0, ap_error=1.2,
                 warp_mode="PHYSICS", warp_rate=2.0),                   # 10 settled + streak 2 -> drop phys warp
            snap(ut=2247.0, apoapsis=11_500_000.0, body="Kerbin",
                 node_count=1, node_dv=110.0, ap_error=1.1),            # 11 warp NONE -> throttle
            snap(ut=2260.0, apoapsis=11_400_000.0, body="Kerbin",
                 node_count=1, node_dv=40.0, ap_error=1.0),             # 12 burning
            snap(ut=2270.0, apoapsis=11_350_000.0, body="Kerbin",
                 node_count=1, node_dv=1.5, ap_error=1.0),              # 13 dv <= cut -> cut triple
            snap(ut=2400.0, apoapsis=11_350_000.0, body="Kerbin",
                 altitude=200_000.0),                                   # 14 coast: stair capped by ALTITUDE limits
            snap(ut=8000.0, apoapsis=11_350_000.0, body="Kerbin",
                 altitude=6_500_000.0),                                 # 15 trigger 6M -> PLAN-CORRECTION (round 2)
            snap(ut=8010.0, apoapsis=11_350_000.0, body="Kerbin",
                 altitude=6_510_000.0, node_count=1),                   # 16 node -> CORRECTION-BURN (AP point)
            snap(ut=8018.0, apoapsis=11_350_000.0, body="Kerbin",
                 altitude=6_515_000.0, node_count=1, node_dv=4.0,
                 ap_error=0.9),                                         # 17 settling (streak 1) -> flip phys warp
            snap(ut=8025.0, apoapsis=11_350_000.0, body="Kerbin",
                 altitude=6_520_000.0, node_count=1, node_dv=4.0,
                 ap_error=0.8, warp_mode="PHYSICS", warp_rate=2.0),     # 18 settled + streak 2 -> drop phys warp
            snap(ut=8030.0, apoapsis=11_350_000.0, body="Kerbin",
                 altitude=6_525_000.0, node_count=0),                   # 19 node consumed -> cut pair
            snap(ut=9000.0, apoapsis=11_350_000.0, body="Kerbin",
                 altitude=7_000_000.0),                                 # 20 coast (rounds spent) -> full warp
            snap(ut=40_000.0, altitude=2_000_000.0, body="Mun"),        # 21 SOI! -> TARGET-FLYBY
            snap(ut=40_100.0, altitude=800_000.0, body="Mun",
                 periapsis=61_000.0),                                   # 22 outer leg -> flyby stair above floor
            snap(ut=40_700.0, altitude=61_000.0, body="Mun",
                 periapsis=61_000.0, warp_mode="RAILS",
                 warp_rate=1000.0),                                     # 23 periapsis area -> flyby floor
            snap(ut=80_000.0, altitude=3_000_000.0, body="Kerbin"),     # 24 home SOI -> RETURN terminal
        ]
        state, per_frame = drive_b5(state, frames)
        self.assertTrue(state.done)
        self.assertEqual(state.phase, mlib.B5_RETURN)
        self.assertIsNone(state.verdict)
        self.assertIsNone(state.loss_reason)
        self.assertEqual(state.min_target_altitude, 61_000.0)
        self.assertEqual(state.correction_rounds_done, 2)
        self.assertEqual(state.phases_reached,
                         (mlib.B5_PRELAUNCH, mlib.B5_MJ_ASCENT, mlib.B5_CIRCULARIZE,
                          mlib.B5_ORBIT, mlib.B5_PLAN_TRANSFER, mlib.B5_TRANSFER_BURN,
                          mlib.B5_COAST_TO_TARGET,
                          mlib.B5_PLAN_CORRECTION, mlib.B5_CORRECTION_BURN,
                          mlib.B5_COAST_TO_TARGET,
                          mlib.B5_PLAN_CORRECTION, mlib.B5_CORRECTION_BURN,
                          mlib.B5_COAST_TO_TARGET, mlib.B5_TARGET_FLYBY,
                          mlib.B5_RETURN))
        self.assertEqual(per_frame[0], [
            Action(mlib.ACTION_MJ_SET_TARGET_APOAPSIS, 80000.0),
            Action(mlib.ACTION_MJ_ENABLE_AUTOSTAGE),
            Action(mlib.ACTION_MJ_ENGAGE_ASCENT),
            Action(mlib.ACTION_ACTIVATE_STAGE)])
        self.assertEqual(per_frame[1], [Action(mlib.ACTION_MJ_EXECUTE_CIRCULARIZATION)])
        self.assertEqual(per_frame[3], [
            Action(mlib.ACTION_SET_TARGET_BODY, text="Mun"),
            Action(mlib.ACTION_MJ_PLAN_TRANSFER)])
        self.assertEqual(per_frame[4], [Action(mlib.ACTION_MJ_EXECUTE_NODES)])
        self.assertEqual(per_frame[5], [])   # executor owns the TLI: machine silent
        self.assertEqual(per_frame[6], [])   # TRANSFER-BURN -> COAST transition frame
        # Trigger prelude steps straight to the PLAN rails hold (10x --
        # operator PR gate: plan phases never idle at 1x).
        self.assertEqual(per_frame[7], [Action(mlib.ACTION_SET_RAILS_WARP, 2.0),
                                        Action(mlib.ACTION_MJ_PLAN_COURSE_CORRECT, 60000.0,
                                               limit=150.0)])
        self.assertEqual(per_frame[8], [Action(mlib.ACTION_AP_POINT_NODE)])
        # Flip under mild physics warp (streak 1, still settling), dropped on
        # the gate-open frame, throttle only on the following warp-NONE frame.
        self.assertEqual(per_frame[9], [Action(mlib.ACTION_SET_PHYSICS_WARP, 1.0)])
        self.assertEqual(per_frame[10], [Action(mlib.ACTION_SET_PHYSICS_WARP, 0.0)])
        self.assertEqual(per_frame[11], [Action(mlib.ACTION_SET_THROTTLE, 0.25)])
        self.assertEqual(per_frame[12], [])  # burn latch: throttle issued ONCE
        self.assertEqual(per_frame[13], [Action(mlib.ACTION_CUT_THROTTLE, 0.0),
                                         Action(mlib.ACTION_AP_DISENGAGE),
                                         Action(mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES)])
        # 200 km Kerbin: the trigger stair wants 6 (10,000x) but the stock
        # altitude table only legalizes 100x there -- command the ACHIEVABLE 4
        # (the old commanded-6 ran the whole leg silently clamped to 50x).
        self.assertEqual(per_frame[14], [Action(mlib.ACTION_SET_RAILS_WARP, 4.0)])
        self.assertEqual(per_frame[15], [Action(mlib.ACTION_SET_RAILS_WARP, 2.0),
                                         Action(mlib.ACTION_MJ_PLAN_COURSE_CORRECT, 60000.0,
                                                limit=150.0)])
        self.assertEqual(per_frame[16], [Action(mlib.ACTION_AP_POINT_NODE)])
        self.assertEqual(per_frame[17], [Action(mlib.ACTION_SET_PHYSICS_WARP, 1.0)])
        self.assertEqual(per_frame[18], [Action(mlib.ACTION_SET_PHYSICS_WARP, 0.0)])
        self.assertEqual(per_frame[19], [Action(mlib.ACTION_CUT_THROTTLE, 0.0),
                                         Action(mlib.ACTION_AP_DISENGAGE)])
        self.assertEqual(per_frame[20], [Action(mlib.ACTION_SET_RAILS_WARP, 6.0)])
        self.assertEqual(per_frame[21], [])  # SOI-entry transition frame
        # Outer flyby leg: the stair runs ABOVE the 100x floor (self-healing
        # re-emit: the game reads warp NONE despite the held command).
        self.assertEqual(per_frame[22], [Action(mlib.ACTION_SET_RAILS_WARP, 6.0)])
        # Periapsis area: back down to the flyby floor, altitude-legal at 61 km.
        self.assertEqual(per_frame[23], [Action(mlib.ACTION_SET_RAILS_WARP, 5.0)])
        self.assertEqual(per_frame[24], [Action(mlib.ACTION_SET_RAILS_WARP, 0.0)])  # RETURN: drop warp

    def test_plan_transfer_replans_only_while_no_node(self):
        # A failed plan (server-side OperationException -> no node) re-issues on
        # the bounded cadence; a node appearing hands off EXACTLY once.
        state = _b5_state(mlib.B5_PLAN_TRANSFER, last_plan_ut=0.0)
        # 10s after the last plan: below the 30s cadence, no re-plan.
        state, actions = mlib.b5_decide(state, snap(ut=10.0, body="Kerbin"))
        self.assertEqual(actions, [])
        # 35s: cadence reached, re-plan (still no node).
        state, actions = mlib.b5_decide(state, snap(ut=35.0, body="Kerbin"))
        self.assertEqual(actions, [Action(mlib.ACTION_MJ_PLAN_TRANSFER)])
        self.assertEqual(state.last_plan_ut, 35.0)
        # Node appeared: execute + transition; NEVER another plan (stacking guard).
        state, actions = mlib.b5_decide(state, snap(ut=40.0, body="Kerbin", node_count=1))
        self.assertEqual(actions, [Action(mlib.ACTION_MJ_EXECUTE_NODES)])
        self.assertEqual(state.phase, mlib.B5_TRANSFER_BURN)

    def test_plan_transfer_timeout_flakes(self):
        # PLAN-TRANSFER expiry is a FLAKE (no transfer = no mission), unlike
        # PLAN-CORRECTION's fall-through.
        state = _b5_state(mlib.B5_PLAN_TRANSFER, last_plan_ut=0.0)
        state, _ = mlib.b5_decide(state, snap(ut=301.0, body="Kerbin"))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(state.flake_phase, mlib.B5_PLAN_TRANSFER)

    def test_plan_correction_timeout_falls_through_to_coast(self):
        # The correction is best-effort: budget expiry proceeds to the coast
        # instead of flaking (MechJeb may transiently see no encounter), and
        # CONSUMES the round so a disqualified plan can never re-trigger
        # immediately (the next trigger altitude owns any further refinement).
        state = _b5_state(mlib.B5_PLAN_CORRECTION, last_plan_ut=0.0)
        state, actions = mlib.b5_decide(state, snap(ut=301.0, body="Kerbin"))
        self.assertFalse(state.done)
        self.assertIsNone(state.verdict)
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(state.correction_rounds_done, 1)
        self.assertEqual(actions, [])

    def test_transfer_burn_needs_empty_nodes_and_apoapsis_floor(self):
        state = _b5_state(mlib.B5_TRANSFER_BURN)
        # Nodes empty but apoapsis still low (executor aborted without burning):
        # stay -- the budget owns the outcome.
        state, _ = mlib.b5_decide(state, snap(ut=10.0, apoapsis=90000.0,
                                              body="Kerbin", node_count=0))
        self.assertEqual(state.phase, mlib.B5_TRANSFER_BURN)
        # Apoapsis high but a node still pending: stay (mid-burn).
        state, _ = mlib.b5_decide(state, snap(ut=20.0, apoapsis=11_000_000.0,
                                              body="Kerbin", node_count=1))
        self.assertEqual(state.phase, mlib.B5_TRANSFER_BURN)
        # Both: advance into the coast (the correction rounds are
        # COAST-triggered now, never a direct TRANSFER-BURN branch).
        state, actions = mlib.b5_decide(state, snap(ut=30.0, apoapsis=11_000_000.0,
                                                    body="Kerbin", node_count=0))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(actions, [])
        # The first COAST frame crosses trigger 0 -> PLAN-CORRECTION (round 1).
        state, actions = mlib.b5_decide(state, snap(ut=40.0, apoapsis=11_000_000.0,
                                                    altitude=90_000.0, body="Kerbin"))
        self.assertEqual(state.phase, mlib.B5_PLAN_CORRECTION)
        # The prelude steps straight to the PLAN rails hold (operator PR
        # gate: plan phases never idle at 1x).
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 2.0),
                                   Action(mlib.ACTION_MJ_PLAN_COURSE_CORRECT, 60000.0,
                                          limit=150.0)])

    def test_transfer_burn_capture_stray_node_cleared_on_exit(self):
        # First live B5 flight (2026-07-21, both attempts): OperationTransfer
        # planned a capture/arrival burn as a SECOND node; the executor consumed
        # the TLI node (2 -> 1) and autowarped toward the arrival node while the
        # old node_count==0 exit parked the machine until the burn budget
        # flaked. The exit is now "node_count fell below the planned handoff
        # count AND the apoapsis floor", with the stray aborted+cleared.
        state = _b5_state(mlib.B5_PLAN_TRANSFER, last_plan_ut=0.0)
        # Plan produced TWO nodes: handoff records planned_node_count=2.
        state, actions = mlib.b5_decide(state, snap(ut=10.0, body="Kerbin", node_count=2))
        self.assertEqual(actions, [Action(mlib.ACTION_MJ_EXECUTE_NODES)])
        self.assertEqual(state.planned_node_count, 2)
        # Mid-TLI: apoapsis crosses the floor but BOTH nodes still pending --
        # must NOT exit (the burn is still flying).
        state, actions = mlib.b5_decide(state, snap(ut=100.0, apoapsis=10_500_000.0,
                                                    body="Kerbin", node_count=2))
        self.assertEqual(state.phase, mlib.B5_TRANSFER_BURN)
        self.assertEqual(actions, [])
        # TLI consumed (2 -> 1) + floor: exit into the coast, clearing the
        # stray arrival node on the way out.
        state, actions = mlib.b5_decide(state, snap(ut=200.0, apoapsis=11_300_000.0,
                                                    body="Kerbin", node_count=1))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(actions, [Action(mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES)])

    def test_correction_burn_diy_cut_on_threshold(self):
        # DIY burner happy flow: AP-point handoff, settle+align gate, ONE
        # throttle, cut when remaining dv reaches the threshold (round
        # consumed, full cleanup incl. clearing the sub-threshold node).
        state = _b5_state(mlib.B5_PLAN_CORRECTION, last_plan_ut=0.0)
        state, actions = mlib.b5_decide(state, snap(ut=10.0, body="Kerbin", node_count=1))
        self.assertEqual(actions, [Action(mlib.ACTION_AP_POINT_NODE)])
        self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN)
        # Aligned but not settled (5 s < 10 s): no throttle; the flip engages
        # mild physics warp (on-change).
        state, actions = mlib.b5_decide(state, snap(ut=15.0, body="Kerbin",
                                                    node_count=1, node_dv=100.0,
                                                    ap_error=1.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_PHYSICS_WARP, 1.0)])
        # Settled but misaligned (|error| beyond the rough 30-degree start
        # gate; the sign is irrelevant -- live kRPC readings go negative): no
        # throttle; physics warp HELD (no re-emission while the game reads
        # PHYSICS).
        state, actions = mlib.b5_decide(state, snap(ut=21.0, body="Kerbin",
                                                    node_count=1, node_dv=100.0,
                                                    ap_error=-178.0,
                                                    warp_mode="PHYSICS",
                                                    warp_rate=2.0))
        self.assertEqual(actions, [])
        # First aligned frame after the misalign reset: streak 1 of 2, no fire.
        state, actions = mlib.b5_decide(state, snap(ut=23.0, body="Kerbin",
                                                    node_count=1, node_dv=100.0,
                                                    ap_error=1.0,
                                                    warp_mode="PHYSICS",
                                                    warp_rate=2.0))
        self.assertEqual(actions, [])
        # Settled AND aligned for the debounce depth: the gate opens, but the
        # burn must start at 1x -- the physics warp is dropped FIRST.
        state, actions = mlib.b5_decide(state, snap(ut=25.0, body="Kerbin",
                                                    node_count=1, node_dv=100.0,
                                                    ap_error=1.0,
                                                    warp_mode="PHYSICS",
                                                    warp_rate=2.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_PHYSICS_WARP, 0.0)])
        self.assertFalse(state.corr_burn_started)
        # Next frame reads warp NONE: exactly one throttle-up.
        state, actions = mlib.b5_decide(state, snap(ut=26.0, body="Kerbin",
                                                    node_count=1, node_dv=100.0,
                                                    ap_error=1.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_THROTTLE, 0.25)])
        self.assertTrue(state.corr_burn_started)
        # Cut at/below the threshold.
        state, actions = mlib.b5_decide(state, snap(ut=40.0, body="Kerbin",
                                                    node_count=1, node_dv=1.8,
                                                    ap_error=1.0))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(state.correction_rounds_done, 1)
        self.assertEqual(actions, [Action(mlib.ACTION_CUT_THROTTLE, 0.0),
                                   Action(mlib.ACTION_AP_DISENGAGE),
                                   Action(mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES)])

    def test_transfer_burn_stagnation_watchdog_unwedges_executor(self):
        """Fifth live flight (2026-07-22): the executor BURNED a node then held
        it forever (orbit changed, then static at 1x, node pending) until the
        phase budget flaked. In TRANSFER-BURN the watchdog treats
        changed-since-entry + static-at-1x for burnStagnantSeconds as burn
        complete (with the apoapsis floor met): abort+clear the stale node and
        coast."""
        state = _b5_state(mlib.B5_PLAN_TRANSFER, last_plan_ut=0.0)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, apoapsis=84_000.0,
                                              periapsis=79_000.0, body="Kerbin",
                                              node_count=1))
        self.assertEqual(state.phase, mlib.B5_TRANSFER_BURN)
        # The burn: apsides moving frame to frame (never static).
        state, _ = mlib.b5_decide(state, snap(ut=20.0, apoapsis=5_000_000.0,
                                              periapsis=76_000.0, body="Kerbin",
                                              node_count=1))
        # Post-burn wedge ABOVE the floor: orbit static at 1x, node pending.
        wedged = dict(apoapsis=11_322_716.568, periapsis=76_555.0,
                      body="Kerbin", node_count=1)
        state, _ = mlib.b5_decide(state, snap(ut=30.0, **wedged))
        state, _ = mlib.b5_decide(state, snap(ut=40.0, **wedged))   # static run starts
        state, actions = mlib.b5_decide(state, snap(ut=100.0, **wedged))
        self.assertEqual(state.phase, mlib.B5_TRANSFER_BURN)        # < 120s: wait
        self.assertEqual(actions, [])
        state, actions = mlib.b5_decide(state, snap(ut=161.0, **wedged))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)      # unwedge + coast
        self.assertEqual(actions, [Action(mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES)])

    def test_transfer_burn_autowarp_never_counts_as_stagnant(self):
        """RAILS autowarp toward the node (static orbit, warp != NONE) never
        counts toward the TRANSFER-BURN watchdog, no matter how long."""
        state = _b5_state(mlib.B5_PLAN_TRANSFER, last_plan_ut=0.0)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, apoapsis=84_000.0,
                                              periapsis=79_000.0, body="Kerbin",
                                              node_count=1))
        warped = dict(apoapsis=84_000.0, periapsis=79_000.0, body="Kerbin",
                      node_count=1, warp_mode="RAILS", warp_rate=100.0)
        for ut in (900.0, 1200.0, 1500.0, 2500.0):
            state, actions = mlib.b5_decide(state, snap(ut=ut, **warped))
            self.assertEqual(state.phase, mlib.B5_TRANSFER_BURN)
            self.assertEqual(actions, [])

    def _transfer_burn_that_never_starts(self, until, **kw):
        """A transfer planned at UT 10 for UT 2000, then frames every 100 s of a
        ship at 1x whose orbit never changes; the last state."""
        still = dict(apoapsis=244_900.0, periapsis=234_900.0, body="Kerbin",
                     node_count=1, node_ut=2000.0)
        state = _b5_state(mlib.B5_PLAN_TRANSFER, last_plan_ut=0.0)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, **still))
        self.assertEqual(state.phase, mlib.B5_TRANSFER_BURN)
        ut = 100.0
        while ut <= until and not state.done:
            state, _ = mlib.b5_decide(state, snap(
                ut=ut, altitude=235_000.0 + ut, **{**still, **kw}))
            ut += 100.0
        return state

    def test_transfer_burn_that_never_starts_is_named_soon_after_its_time(self):
        """DSI-1 flight 1 (2026-12-24): the ship could not turn to its burn, and
        the flight sat at 1x 2280 s past the node inside a 40,000 s budget."""
        state = self._transfer_burn_that_never_starts(4280.0)
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("transfer-executor-no-start", state.flake_reason)
        self.assertIn("ut=2100", state.flake_reason)  # the first frame past the 90 s of grace

    def test_transfer_burn_waiting_at_1x_before_its_time_goes_on(self):
        """MechJeb parks at 1x up to 600 s before it lights the engine, and a
        node may be further off than that: its own clock decides."""
        self.assertFalse(self._transfer_burn_that_never_starts(2050.0).done)

    def test_transfer_burn_that_never_starts_at_warp_is_not_counted(self):
        self.assertFalse(self._transfer_burn_that_never_starts(
            3900.0, warp_mode="RAILS", warp_rate=100.0).done)

    def test_correction_burn_alignment_giveup_consumes_round(self):
        """DIY burner: if the attitude gate never opens (AP wedged / never
        aligned), the round is given up cleanly at burnNoStartSeconds -- cut +
        disengage + clear -- instead of flaking the mission."""
        state = _b5_state(mlib.B5_PLAN_CORRECTION, last_plan_ut=0.0)
        state, actions = mlib.b5_decide(state, snap(ut=10.0, apoapsis=11_480_000.0,
                                                    periapsis=76_000.0, body="Kerbin",
                                                    node_count=1))
        self.assertEqual(actions, [Action(mlib.ACTION_AP_POINT_NODE)])
        self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN)
        # Never aligned (ap_error NaN default fails closed): tolerated up to
        # the give-up bound; the flip engages physics warp once and holds it.
        pre = dict(apoapsis=11_480_000.0, periapsis=76_000.0, body="Kerbin",
                   node_count=1)
        state, actions = mlib.b5_decide(state, snap(ut=20.0, **pre))
        self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN)
        self.assertEqual(actions, [Action(mlib.ACTION_SET_PHYSICS_WARP, 1.0)])
        for ut in (400.0, 600.0):
            state, actions = mlib.b5_decide(state, snap(
                ut=ut, warp_mode="PHYSICS", warp_rate=2.0, **pre))
            self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN)
            self.assertEqual(actions, [])
        # ...then given up: round consumed, full cleanup INCLUDING dropping
        # the flip's physics warp on the way out.
        state, actions = mlib.b5_decide(state, snap(
            ut=611.0, warp_mode="PHYSICS", warp_rate=2.0, **pre))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(state.correction_rounds_done, 1)
        self.assertEqual(state.phys_warp_cmd, 0)
        self.assertEqual(actions, [Action(mlib.ACTION_CUT_THROTTLE, 0.0),
                                   Action(mlib.ACTION_AP_DISENGAGE),
                                   Action(mlib.ACTION_SET_PHYSICS_WARP, 0.0),
                                   Action(mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES)])

    def test_correction_burn_overshoot_cuts(self):
        """DIY burner: a RISING remaining node dv (burning past the vector)
        cuts immediately even though the cut threshold was never reached."""
        state = _b5_state(mlib.B5_PLAN_CORRECTION, last_plan_ut=0.0)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, body="Kerbin", node_count=1))
        state, _ = mlib.b5_decide(state, snap(ut=20.0, body="Kerbin",
                                              node_count=1, node_dv=50.0,
                                              ap_error=1.0))     # streak 1 of 2 (flip phys warp)
        state, actions = mlib.b5_decide(state, snap(ut=25.0, body="Kerbin",
                                                    node_count=1, node_dv=50.0,
                                                    ap_error=1.0,
                                                    warp_mode="PHYSICS",
                                                    warp_rate=2.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_PHYSICS_WARP, 0.0)])
        state, actions = mlib.b5_decide(state, snap(ut=26.0, body="Kerbin",
                                                    node_count=1, node_dv=50.0,
                                                    ap_error=1.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_THROTTLE, 0.25)])
        state, actions = mlib.b5_decide(state, snap(ut=30.0, body="Kerbin",
                                                    node_count=1, node_dv=8.0,
                                                    ap_error=1.0))
        self.assertEqual(actions, [])
        # dv rising well past the observed minimum: overshoot -> cut.
        state, actions = mlib.b5_decide(state, snap(ut=35.0, body="Kerbin",
                                                    node_count=1, node_dv=9.0,
                                                    ap_error=1.0))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(state.correction_rounds_done, 1)
        self.assertEqual(actions, [Action(mlib.ACTION_CUT_THROTTLE, 0.0),
                                   Action(mlib.ACTION_AP_DISENGAGE),
                                   Action(mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES)])

    def test_correction_burn_aim_then_warp_happy_path(self):
        """OPERATOR PR GATE (no-1x-coast): the correction burn AIMS first
        (2x-physics flip + aligned debounce), then natively warps to
        node_ut - nodeArrivalMarginSeconds (rails freezes orientation),
        re-verifies the streak on arrival, and throttles -- the old 1x wait
        to the node is gone."""
        state = _b5_state(mlib.B5_PLAN_CORRECTION, last_plan_ut=0.0)
        state, actions = mlib.b5_decide(state, snap(ut=10.0, body="Kerbin",
                                                    node_count=1, node_ut=2000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_AP_POINT_NODE)])
        # Flip at 2x physics while settling (streak 1).
        state, actions = mlib.b5_decide(state, snap(ut=15.0, body="Kerbin",
                                                    node_count=1, node_ut=2000.0,
                                                    node_dv=50.0, ap_error=1.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_PHYSICS_WARP, 1.0)])
        # Gate opens: physics warp dropped first.
        state, actions = mlib.b5_decide(state, snap(ut=25.0, body="Kerbin",
                                                    node_count=1, node_ut=2000.0,
                                                    node_dv=50.0, ap_error=1.0,
                                                    warp_mode="PHYSICS",
                                                    warp_rate=2.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_PHYSICS_WARP, 0.0)])
        # AIM DONE at 1x: warp natively to node_ut - 15; streak resets so the
        # arrival re-earns the debounce.
        state, actions = mlib.b5_decide(state, snap(ut=26.0, body="Kerbin",
                                                    node_count=1, node_ut=2000.0,
                                                    node_dv=50.0, ap_error=1.0))
        self.assertEqual(actions, [Action(mlib.ACTION_WARP_TO_UT, 1985.0)])
        self.assertEqual(state.warp_to_cmd, 1985.0)
        self.assertEqual(state.aligned_streak, 0)
        # Mid-warp: silent hold (no flip, no rails, no give-up ticking).
        state, actions = mlib.b5_decide(state, snap(ut=1000.0, body="Kerbin",
                                                    node_count=1, node_ut=2000.0,
                                                    node_dv=50.0, ap_error=1.0,
                                                    warping_to=1985.0,
                                                    warp_mode="RAILS",
                                                    warp_rate=1000.0))
        self.assertEqual(actions, [])
        # ARRIVAL: command clears, no-start clock re-anchors, and the
        # re-verify runs the flip machinery for the fresh debounce (rails
        # held the attitude, so this is the documented 2-frame churn).
        state, actions = mlib.b5_decide(state, snap(ut=1990.0, body="Kerbin",
                                                    node_count=1, node_ut=2000.0,
                                                    node_dv=50.0, ap_error=1.0))
        self.assertIsNone(state.warp_to_cmd)
        self.assertEqual(state.corr_nostart_anchor_ut, 1990.0)
        self.assertEqual(state.aligned_streak, 1)
        self.assertEqual(actions, [Action(mlib.ACTION_SET_PHYSICS_WARP, 1.0)])
        state, actions = mlib.b5_decide(state, snap(ut=1991.0, body="Kerbin",
                                                    node_count=1, node_ut=2000.0,
                                                    node_dv=50.0, ap_error=1.0,
                                                    warp_mode="PHYSICS",
                                                    warp_rate=2.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_PHYSICS_WARP, 0.0)])
        # Re-verified at 1x inside the margin: throttle (no re-warp -- the
        # node is within the arrival margin now).
        state, actions = mlib.b5_decide(state, snap(ut=1992.0, body="Kerbin",
                                                    node_count=1, node_ut=2000.0,
                                                    node_dv=50.0, ap_error=1.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_THROTTLE, 0.25)])
        self.assertTrue(state.corr_burn_started)

    def test_correction_burn_aim_warp_nostart_anchor_and_drift_reflip(self):
        """The no-start give-up must NOT fire on arrival after a long warp
        (warp time is not alignment time), and a drifted attitude on arrival
        re-enters the 2x-physics flip bounded by the re-anchored give-up."""
        state = _b5_state(mlib.B5_CORRECTION_BURN,
                          warp_to_cmd=3000.0, last_warp_issue_ut=20.0,
                          phase_entry_ut=0.0)
        # Arrival 3010 game-s after phase entry (5x burnNoStartSeconds):
        # DRIFTED attitude -> no give-up, the flip re-engages instead.
        state, actions = mlib.b5_decide(state, snap(ut=3010.0, body="Kerbin",
                                                    node_count=1, node_ut=3015.0,
                                                    node_dv=50.0, ap_error=100.0))
        self.assertFalse(state.done)
        self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN)
        self.assertIsNone(state.warp_to_cmd)
        self.assertEqual(state.corr_nostart_anchor_ut, 3010.0)
        self.assertEqual(actions, [Action(mlib.ACTION_SET_PHYSICS_WARP, 1.0)])
        # Still misaligned 590 s after the ARRIVAL anchor: not yet.
        state, actions = mlib.b5_decide(state, snap(ut=3600.0, body="Kerbin",
                                                    node_count=1, node_ut=3015.0,
                                                    node_dv=50.0, ap_error=100.0,
                                                    warp_mode="PHYSICS",
                                                    warp_rate=2.0))
        self.assertFalse(state.done)
        # 601 s after the anchor: the give-up fires (round consumed).
        state, actions = mlib.b5_decide(state, snap(ut=3611.0, body="Kerbin",
                                                    node_count=1, node_ut=3015.0,
                                                    node_dv=50.0, ap_error=100.0,
                                                    warp_mode="PHYSICS",
                                                    warp_rate=2.0))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(state.correction_rounds_done, 1)

    def test_correction_burn_node_vanish_mid_warp_cancels(self):
        """A node that vanishes while the aim-warp is in flight exits the
        round cleanly AND cancels the native warp."""
        state = _b5_state(mlib.B5_CORRECTION_BURN,
                          warp_to_cmd=5000.0, last_warp_issue_ut=20.0)
        state, actions = mlib.b5_decide(state, snap(ut=1000.0, body="Kerbin",
                                                    node_count=0,
                                                    warping_to=5000.0,
                                                    warp_mode="RAILS",
                                                    warp_rate=1000.0))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(state.correction_rounds_done, 1)
        self.assertIsNone(state.warp_to_cmd)
        self.assertEqual(actions, [Action(mlib.ACTION_CUT_THROTTLE, 0.0),
                                   Action(mlib.ACTION_AP_DISENGAGE),
                                   Action(mlib.ACTION_CANCEL_WARP)])

    def test_b12_flight1_long_aim_warp_no_longer_times_out(self):
        """THE B12 flight-1 regression cell, replayed from
        harness/results/b12-flight1.out. Entry ut 475.3, MechJeb put the
        Minmus correction node at ut 74,208.3, so the aim-warp target is
        74,193.3 and the wait is 73,733 game seconds against a 4,000 s
        budget. Flight 1 flaked mid-warp with the GENERIC "phase
        CORRECTION-BURN timed out"; the fixed machine must hold and keep
        driving the warp."""
        state = _b5_state(mlib.B5_CORRECTION_BURN, phase_entry_ut=475.337,
                          warp_to_cmd=74193.288, last_warp_issue_ut=492.668)
        # The exact frame flight 1 died on: 7,952 game-s into a 4,000 s budget.
        state, actions = mlib.b5_decide(
            state, snap(ut=8427.354, body="Kerbin", altitude=8_385_964.0,
                        node_count=1, node_ut=74208.288, node_dv=13.301,
                        ap_error=18.461, warping_to=74193.288,
                        warp_mode="RAILS", warp_rate=10000.0))
        self.assertFalse(state.done)
        self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN)
        self.assertEqual(state.warp_to_cmd, 74193.288)
        self.assertNotIn(Action(mlib.ACTION_CANCEL_WARP), actions)

    def test_budget_re_anchors_at_the_aim_warp_arrival(self):
        """The budget bounds the BURN: it restarts at the warp ARRIVAL, the
        same seam that re-anchors the no-start clock and the aligned streak."""
        state = _b5_state(mlib.B5_CORRECTION_BURN, phase_entry_ut=475.337,
                          warp_to_cmd=74193.288, last_warp_issue_ut=492.668)
        state, _ = mlib.b5_decide(
            state, snap(ut=74193.5, body="Kerbin", node_count=1,
                        node_ut=74208.288, node_dv=13.301, ap_error=100.0))
        self.assertFalse(state.done)
        self.assertEqual(state.corr_budget_anchor_ut, 74193.5)
        self.assertEqual(state.corr_nostart_anchor_ut, 74193.5)
        # 73,718 game-s past PHASE ENTRY but only 0.5 s past the anchor: the
        # pre-fix machine flaked here on the very first post-arrival frame.
        self.assertFalse(mlib.correction_budget_expired(
            74194.0, 475.337, 74193.5, 4000.0, None))

    def test_plan_phase_holds_rails_warp_between_attempts(self):
        """OPERATOR PR GATE: plan phases ride the legality-clamped
        planWarpFactor (10x) between attempts -- never 1x."""
        state = _b5_state(mlib.B5_PLAN_CORRECTION, last_plan_ut=100.0,
                          phase_entry_ut=100.0)
        # First frame after entry (no cadence due): the hold is commanded.
        state, actions = mlib.b5_decide(state, snap(ut=105.0, altitude=90_000.0,
                                                    body="Kerbin"))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 2.0)])
        # Held silently while the game rails at 10x.
        state, actions = mlib.b5_decide(state, snap(ut=107.0, altitude=95_000.0,
                                                    body="Kerbin",
                                                    warp_mode="RAILS",
                                                    warp_rate=10.0))
        self.assertEqual(actions, [])

    def test_no_1x_coast_invariant(self):
        """OPERATOR PR GATE INVARIANT: in COAST-TO-TARGET and TARGET-FLYBY
        the machine never COMMANDS rails factor 0 or 1 except when (a) the
        impact guard is active, (b) a pending node is inside the arrival
        margin or its UT is unknown (fail closed), or (c) the body/altitude
        reading is blank (fail closed). The altitude-legality clamp is a
        hard game constraint and the grid stays at exo altitudes where it
        never binds below 2. Native warp_to_ut emissions are always legal."""
        coast_grid = [
            # rounds pending: trigger stair across the whole approach band
            dict(rounds=0, kw=dict(ut=10.0, altitude=90_000.0, body="Kerbin",
                                   vertical_speed=800.0)),
            dict(rounds=1, kw=dict(ut=10.0, altitude=4_500_000.0, body="Kerbin",
                                   vertical_speed=800.0)),
            dict(rounds=1, kw=dict(ut=10.0, altitude=5_900_000.0, body="Kerbin",
                                   vertical_speed=800.0)),
            dict(rounds=1, kw=dict(ut=10.0, altitude=5_995_000.0, body="Kerbin",
                                   vertical_speed=800.0)),
            dict(rounds=1, kw=dict(ut=10.0, altitude=5_999_900.0, body="Kerbin",
                                   vertical_speed=800.0)),
            # rounds spent: no encounter / far encounter / inside SOI lead
            dict(rounds=2, kw=dict(ut=10.0, altitude=8_000_000.0, body="Kerbin")),
            dict(rounds=2, kw=dict(ut=10.0, altitude=8_000_000.0, body="Kerbin",
                                   time_to_soi=200_000.0)),
            dict(rounds=2, kw=dict(ut=10.0, altitude=10_000_000.0, body="Kerbin",
                                   time_to_soi=25.0)),
            dict(rounds=2, kw=dict(ut=10.0, altitude=10_000_000.0, body="Kerbin",
                                   time_to_soi=5.0)),
            # pending node far out (native warp, no rails)
            dict(rounds=2, kw=dict(ut=10.0, altitude=8_000_000.0, body="Kerbin",
                                   node_count=1, node_ut=50_000.0)),
        ]
        for case in coast_grid:
            state = _b5_state(mlib.B5_COAST_TO_TARGET,
                              correction_rounds_done=case["rounds"])
            state, actions = mlib.b5_decide(state, snap(**case["kw"]))
            if state.phase != mlib.B5_COAST_TO_TARGET:
                continue  # trigger crossings enter PLAN (its own hold)
            for a in actions:
                if a.kind == mlib.ACTION_SET_RAILS_WARP:
                    self.assertGreaterEqual(a.value, 2.0, case)
        flyby_grid = [
            dict(kw=dict(ut=10.0, altitude=2_000_000.0, periapsis=60_000.0,
                         body="Mun")),
            dict(kw=dict(ut=10.0, altitude=61_000.0, periapsis=56_000.0,
                         body="Mun")),
            dict(kw=dict(ut=10.0, altitude=20_000.0, periapsis=15_000.0,
                         body="Mun")),
            dict(kw=dict(ut=10.0, altitude=2_300_000.0, periapsis=60_000.0,
                         body="Mun", time_to_soi=20.0)),
            dict(kw=dict(ut=10.0, altitude=2_000_000.0, periapsis=60_000.0,
                         body="Mun", time_to_soi=8_000.0)),
        ]
        for case in flyby_grid:
            state = _b5_state(mlib.B5_TARGET_FLYBY)
            state, actions = mlib.b5_decide(state, snap(**case["kw"]))
            for a in actions:
                if a.kind == mlib.ACTION_SET_RAILS_WARP:
                    self.assertGreaterEqual(a.value, 2.0, case)
        # The allowed-0 cases stay 0: impact guard...
        state = _b5_state(mlib.B5_TARGET_FLYBY, warp_cmd=5)
        state, actions = mlib.b5_decide(state, snap(
            ut=10.0, altitude=300_000.0, periapsis=-28_000.0, body="Mun"))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 0.0)])
        # ...and a pending node with an unknown UT (fail closed).
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2,
                          warp_cmd=6)
        state, actions = mlib.b5_decide(state, snap(
            ut=10.0, altitude=8_000_000.0, body="Kerbin", node_count=1))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 0.0)])

    def test_correction_burn_no_progress_gives_up(self):
        """BLOCKER-1 (review): the finding-9b NO-PROGRESS give-up. A started
        burn whose remaining node dv FREEZES (zero thrust despite the throttle
        command -- tenth live flight) is given up after burnStagnantSeconds of
        no progress: exit to COAST, round consumed, full cleanup."""
        state = _b5_state(mlib.B5_PLAN_CORRECTION, last_plan_ut=0.0)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, body="Kerbin", node_count=1))
        self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN)
        # Flip + gate open + throttle-up (phys warp raised then dropped).
        state, _ = mlib.b5_decide(state, snap(ut=15.0, body="Kerbin", node_count=1,
                                              node_dv=50.0, ap_error=1.0))
        state, _ = mlib.b5_decide(state, snap(ut=25.0, body="Kerbin", node_count=1,
                                              node_dv=50.0, ap_error=1.0,
                                              warp_mode="PHYSICS", warp_rate=2.0))
        state, actions = mlib.b5_decide(state, snap(ut=26.0, body="Kerbin",
                                                    node_count=1, node_dv=50.0,
                                                    ap_error=1.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_THROTTLE, 0.25)])
        # One frame of real progress re-stamps the anchor (ut=30).
        state, actions = mlib.b5_decide(state, snap(ut=30.0, body="Kerbin",
                                                    node_count=1, node_dv=49.0,
                                                    ap_error=1.0))
        self.assertEqual(actions, [])
        # dv FROZEN at 49: under the 120 s bound, still tolerated...
        state, actions = mlib.b5_decide(state, snap(ut=149.0, body="Kerbin",
                                                    node_count=1, node_dv=49.0,
                                                    ap_error=1.0))
        self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN)
        self.assertEqual(actions, [])
        # ...and given up once 120 s pass with no progress since the anchor.
        state, actions = mlib.b5_decide(state, snap(ut=151.0, body="Kerbin",
                                                    node_count=1, node_dv=49.0,
                                                    ap_error=1.0))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(state.correction_rounds_done, 1)
        self.assertEqual(actions, [Action(mlib.ACTION_CUT_THROTTLE, 0.0),
                                   Action(mlib.ACTION_AP_DISENGAGE),
                                   Action(mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES)])

    def test_correction_burn_steady_progress_never_gives_up(self):
        """BLOCKER-1 contrast: a strictly-dropping remaining dv re-stamps the
        progress anchor every frame, so the no-progress give-up NEVER fires
        across a span far beyond burnStagnantSeconds; the burn ends at the
        normal cut threshold."""
        state = _b5_state(mlib.B5_PLAN_CORRECTION, last_plan_ut=0.0)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, body="Kerbin", node_count=1))
        state, _ = mlib.b5_decide(state, snap(ut=15.0, body="Kerbin", node_count=1,
                                              node_dv=400.0, ap_error=1.0))
        state, _ = mlib.b5_decide(state, snap(ut=25.0, body="Kerbin", node_count=1,
                                              node_dv=400.0, ap_error=1.0,
                                              warp_mode="PHYSICS", warp_rate=2.0))
        state, actions = mlib.b5_decide(state, snap(ut=26.0, body="Kerbin",
                                                    node_count=1, node_dv=400.0,
                                                    ap_error=1.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_THROTTLE, 0.25)])
        # 400 game-s of slow but STEADY progress (dv drops ~1 m/s per frame,
        # frames 40 s apart -- each drop re-stamps the anchor). The apoapsis
        # moves per frame (a live burn moves the apsides), so the separate
        # frozen-telemetry detector never counts these frames.
        dv = 400.0
        for i in range(1, 11):
            dv -= 1.0
            state, actions = mlib.b5_decide(state, snap(
                ut=26.0 + 40.0 * i, body="Kerbin", node_count=1,
                node_dv=dv, ap_error=1.0,
                apoapsis=11_000_000.0 + 10_000.0 * i))
            self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN, i)
            self.assertEqual(actions, [], i)
        # Normal cut still owns the exit.
        state, actions = mlib.b5_decide(state, snap(ut=500.0, body="Kerbin",
                                                    node_count=1, node_dv=1.5,
                                                    ap_error=1.0,
                                                    apoapsis=11_500_000.0))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(actions, [Action(mlib.ACTION_CUT_THROTTLE, 0.0),
                                   Action(mlib.ACTION_AP_DISENGAGE),
                                   Action(mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES)])

    def test_plan_attempt_giveup_correction_falls_through(self):
        """Finding 14: three disqualified/failed plans (node_count stays 0 --
        the machine cannot tell over-cap removal from a no-encounter throw)
        end PLAN-CORRECTION at the NEXT cadence check instead of 1x-idling
        out the 300 s plan budget; the round is consumed."""
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=0)
        state, actions = mlib.b5_decide(state, snap(ut=10.0, altitude=90_000.0,
                                                    body="Kerbin"))
        self.assertEqual(state.phase, mlib.B5_PLAN_CORRECTION)
        self.assertEqual(state.plan_attempts, 1)   # entry emission = attempt 1
        self.assertEqual(actions[-1].kind, mlib.ACTION_MJ_PLAN_COURSE_CORRECT)
        # Cadence re-plans: attempts 2 and 3 (the plan phase HOLDS its 10x
        # rails factor between attempts -- operator PR gate; the RAILS
        # fixture keeps the emission discipline silent).
        state, actions = mlib.b5_decide(state, snap(ut=41.0, altitude=95_000.0,
                                                    body="Kerbin",
                                                    warp_mode="RAILS",
                                                    warp_rate=10.0))
        self.assertEqual(actions, [Action(mlib.ACTION_MJ_PLAN_COURSE_CORRECT,
                                          60000.0, limit=150.0)])
        self.assertEqual(state.plan_attempts, 2)
        state, actions = mlib.b5_decide(state, snap(ut=72.0, altitude=100_000.0,
                                                    body="Kerbin",
                                                    warp_mode="RAILS",
                                                    warp_rate=10.0))
        self.assertEqual(state.plan_attempts, 3)
        self.assertEqual(actions, [Action(mlib.ACTION_MJ_PLAN_COURSE_CORRECT,
                                          60000.0, limit=150.0)])
        # Next cadence with still no node: give up EARLY (~90 s, not 300).
        state, actions = mlib.b5_decide(state, snap(ut=103.0, altitude=105_000.0,
                                                    body="Kerbin",
                                                    warp_mode="RAILS",
                                                    warp_rate=10.0))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(state.correction_rounds_done, 1)
        self.assertEqual(actions, [])

    def test_plan_attempt_giveup_transfer_flakes(self):
        """Finding 14: PLAN-TRANSFER takes the same early give-up as a FLAKE
        (no transfer = no mission), not a silent fall-through."""
        state = _b5_state(mlib.B5_ORBIT)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, body="Kerbin"))
        self.assertEqual(state.phase, mlib.B5_PLAN_TRANSFER)
        self.assertEqual(state.plan_attempts, 1)
        state, _ = mlib.b5_decide(state, snap(ut=41.0, altitude=80_000.0,
                                              body="Kerbin"))
        state, _ = mlib.b5_decide(state, snap(ut=72.0, altitude=80_000.0,
                                              body="Kerbin", warp_mode="RAILS",
                                              warp_rate=10.0))
        self.assertEqual(state.plan_attempts, 3)
        state, _ = mlib.b5_decide(state, snap(ut=103.0, altitude=80_000.0,
                                              body="Kerbin", warp_mode="RAILS",
                                              warp_rate=10.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(state.flake_phase, mlib.B5_PLAN_TRANSFER)

    def test_plan_attempt_three_with_node_still_hands_off(self):
        """Finding 14: a node appearing on (or after) attempt 3 still hands
        off to the burner normally -- the give-up only fires while
        node_count is 0 at a cadence check."""
        state = _b5_state(mlib.B5_ORBIT)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, body="Kerbin"))
        state, _ = mlib.b5_decide(state, snap(ut=41.0, altitude=80_000.0,
                                              body="Kerbin"))
        state, _ = mlib.b5_decide(state, snap(ut=72.0, altitude=80_000.0,
                                              body="Kerbin", warp_mode="RAILS",
                                              warp_rate=10.0))
        self.assertEqual(state.plan_attempts, 3)
        state, actions = mlib.b5_decide(state, snap(ut=90.0, body="Kerbin",
                                                    node_count=1))
        self.assertEqual(state.phase, mlib.B5_TRANSFER_BURN)
        self.assertEqual(actions, [Action(mlib.ACTION_MJ_EXECUTE_NODES)])

    def test_transfer_burn_stagnation_under_floor_flakes(self):
        """A wedged executor after an UNDER-FLOOR TLI (no transfer to coast on)
        is a bounded flake, never a silent coast to nowhere."""
        state = _b5_state(mlib.B5_PLAN_TRANSFER, last_plan_ut=0.0)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, apoapsis=84_000.0,
                                              periapsis=79_000.0, body="Kerbin",
                                              node_count=1))
        self.assertEqual(state.phase, mlib.B5_TRANSFER_BURN)
        # Partial burn to 5M (under the 10M floor), then wedged static.
        wedged = dict(apoapsis=5_000_000.0, periapsis=76_000.0, body="Kerbin",
                      node_count=1)
        state, _ = mlib.b5_decide(state, snap(ut=20.0, **wedged))
        state, _ = mlib.b5_decide(state, snap(ut=30.0, **wedged))
        state, _ = mlib.b5_decide(state, snap(ut=160.0, **wedged))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(state.flake_phase, mlib.B5_TRANSFER_BURN)
        # NAMED, not generic (B15 flights 1-2). This branch used to surface as
        # "phase TRANSFER-BURN timed out" while only ~66% of the budget had
        # been spent, pointing the investigation at the budget when the
        # stagnation watchdog was what fired.
        self.assertIsNotNone(state.flake_reason)
        self.assertIn("burn-stagnation watchdog", state.flake_reason)
        self.assertIn("NOT the phase budget", state.flake_reason)
        self.assertIn("apoapsis floor", state.flake_reason)

    def test_transfer_burn_underburn_names_the_ejection_floor_on_b7_lanes(self):
        """The same give-up on an INTERPLANETARY lane must name the ejection
        ECCENTRICITY floor, not the apoapsis floor -- an escape burn drives the
        home-frame apoapsis negative, so the apoapsis number is meaningless
        there and quoting it is what made B15 flight 1 hard to read."""
        params = replace(B5_PARAMS, ejection_ecc_floor=1.001,
                         interplanetary_transfer=True)
        base = mlib.b5_initial_state(params)
        state = base.__class__(**{**base.__dict__,
                                  "phase": mlib.B5_PLAN_TRANSFER,
                                  "phase_entry_ut": 0.0, "last_plan_ut": 0.0})
        state, _ = mlib.b5_decide(state, snap(ut=10.0, apoapsis=84_000.0,
                                              periapsis=79_000.0, body="Kerbin",
                                              node_count=1))
        self.assertEqual(state.phase, mlib.B5_TRANSFER_BURN)
        # Burned, but only to a still-BOUND orbit: ecc 0.9 is under the 1.001
        # escape floor, so no transfer exists to coast on. Then wedged static.
        wedged = dict(apoapsis=900_000.0, eccentricity=0.9, periapsis=76_000.0,
                      body="Kerbin", node_count=1)
        for ut in (20.0, 30.0, 160.0):
            state, _ = mlib.b5_decide(state, snap(ut=ut, **wedged))
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("ejection eccentricity floor 1.0010",
                      state.flake_reason)
        self.assertNotIn("apoapsis floor", state.flake_reason)

    def test_coast_skips_correction_when_disabled(self):
        # courseCorrectPeriapsisMeters=0 disables the rounds entirely: the first
        # coast frame warps instead of entering PLAN-CORRECTION. At 90 km over
        # Kerbin the stock altitude table legalizes only 50x (factor 3): the
        # command is pre-clamped to the ACHIEVABLE factor, never the raw cap.
        params = mlib.B5Params(**{**B5_PARAMS.__dict__, "course_correct_periapsis": 0.0})
        base = mlib.b5_initial_state(params)
        state = base.__class__(**{**base.__dict__, "phase": mlib.B5_COAST_TO_TARGET,
                                  "phase_entry_ut": 0.0})
        state, actions = mlib.b5_decide(state, snap(ut=30.0, apoapsis=11_000_000.0,
                                                    altitude=90_000.0, body="Kerbin"))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 3.0)])
        # High over Kerbin (>= 600 km) everything is legal: the full cap flows.
        state, actions = mlib.b5_decide(state, snap(ut=40.0, apoapsis=11_000_000.0,
                                                    altitude=8_000_000.0,
                                                    body="Kerbin", warp_mode="RAILS",
                                                    warp_rate=50.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 6.0)])

    def test_coast_correction_rounds_trigger_by_altitude(self):
        # Round 1 (trigger 0) fires on the first coast frame; after it is done,
        # the coast warps BELOW trigger 2's slow-down band and enters round 2
        # at/above the trigger (dropping warp first); with both rounds spent,
        # the coast holds full warp with NO re-emission.
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=1)
        # 200 km: the trigger stair wants the full cap but the stock Kerbin
        # table legalizes only 100x (factor 4) there -- command the achievable.
        state, actions = mlib.b5_decide(state, snap(ut=10.0, altitude=200_000.0,
                                                    body="Kerbin"))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 4.0)])
        state, actions = mlib.b5_decide(state, snap(ut=20.0, altitude=6_200_000.0,
                                                    body="Kerbin"))
        self.assertEqual(state.phase, mlib.B5_PLAN_CORRECTION)
        # Prelude steps the held factor straight to the PLAN rails hold
        # (never 1x -- operator PR gate).
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 2.0),
                                   Action(mlib.ACTION_MJ_PLAN_COURSE_CORRECT, 60000.0,
                                          limit=150.0)])
        # Both rounds spent: full warp emitted once, then held silently.
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2)
        state, actions = mlib.b5_decide(state, snap(ut=30.0, altitude=8_000_000.0,
                                                    body="Kerbin"))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 6.0)])
        state, actions = mlib.b5_decide(state, snap(ut=40.0, altitude=8_400_000.0,
                                                    body="Kerbin", warp_mode="RAILS",
                                                    warp_rate=1000.0))
        self.assertEqual(actions, [])   # factor held AND game warping: NO emission

    def test_coast_reasserts_warp_when_game_dropped_it(self):
        # Fifteenth flight: manual warp changes (or KSP's own drops) override
        # the held factor; the on-change discipline must re-assert whenever the
        # game is not rails-warping despite a nonzero command.
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2,
                          warp_cmd=6)
        state, actions = mlib.b5_decide(state, snap(ut=10.0, altitude=8_000_000.0,
                                                    body="Kerbin"))  # warp NONE
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 6.0)])

    def test_coast_stairs_warp_down_toward_trigger(self):
        """Operator-reported bug (sixteenth flight round): the old binary
        slow-down band held 1x for its ENTIRE 2,000 km (~40 real minutes at
        coast speeds). The factor now STAIRS DOWN with remaining distance:
        1000x far out, reduced factors approaching, 1x only in the last
        moments."""
        # Far below the 6M trigger at 800 m/s: 1000x (index 5) fits; the full
        # 10,000x cap would overshoot the remaining 1.5M in one safety window.
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=1,
                          warp_cmd=0)
        state, actions = mlib.b5_decide(state, snap(
            ut=10.0, altitude=4_500_000.0, vertical_speed=800.0, body="Kerbin"))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 5.0)])
        # ~100 km out: 1000x would overshoot; 100x fits.
        state, actions = mlib.b5_decide(state, snap(
            ut=20.0, altitude=5_900_000.0, vertical_speed=800.0, body="Kerbin",
            warp_mode="RAILS", warp_rate=1000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 4.0)])
        # ~5 km out: the raw stair says 5x, but the no-1x-coast FLOOR keeps
        # 10x (operator PR gate: a trigger is a refinement point, not a
        # wall; overshoot at 10x is <= ~5 game-s per poll).
        state, actions = mlib.b5_decide(state, snap(
            ut=30.0, altitude=5_995_000.0, vertical_speed=800.0, body="Kerbin",
            warp_mode="RAILS", warp_rate=100.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 2.0)])
        # A few hundred metres out: still the factor-2 floor, held silently.
        state, actions = mlib.b5_decide(state, snap(
            ut=40.0, altitude=5_999_600.0, vertical_speed=800.0, body="Kerbin",
            warp_mode="RAILS", warp_rate=10.0))
        self.assertEqual(actions, [])

    def test_rails_factor_for_distance_pure(self):
        # Index map: 5 = 1000x, 6 = 10,000x (RAILS_WARP_RATES).
        self.assertEqual(mlib.rails_factor_for_distance(9_000_000, 800.0, 6), 6)
        self.assertEqual(mlib.rails_factor_for_distance(5_800_000, 800.0, 6), 5)
        self.assertEqual(mlib.rails_factor_for_distance(100_000, 800.0, 6), 4)
        self.assertEqual(mlib.rails_factor_for_distance(5_000, 800.0, 6), 1)
        self.assertEqual(mlib.rails_factor_for_distance(500, 800.0, 6), 0)
        self.assertEqual(mlib.rails_factor_for_distance(-100, 800.0, 6), 0)
        self.assertEqual(mlib.rails_factor_for_distance(float("nan"), 800.0, 6), 0)
        # Tiny/zero closure speed floors at 10 m/s (conservative).
        self.assertEqual(mlib.rails_factor_for_distance(50_000, 0.0, 6), 5)
        # The cap is honored.
        self.assertEqual(mlib.rails_factor_for_distance(5_800_000, 800.0, 3), 3)

    def test_rails_factor_for_time_pure(self):
        # Highest factor whose rate * 1 s safety window fits the remaining
        # game time. Index map: 5 = 1000x, 6 = 10,000x, 7 = 100,000x.
        self.assertEqual(mlib.rails_factor_for_time(2_000_000.0, 7), 7)
        self.assertEqual(mlib.rails_factor_for_time(50_000.0, 7), 6)
        self.assertEqual(mlib.rails_factor_for_time(50_000.0, 6), 6)
        self.assertEqual(mlib.rails_factor_for_time(5_000.0, 6), 5)
        self.assertEqual(mlib.rails_factor_for_time(30.0, 6), 2)
        self.assertEqual(mlib.rails_factor_for_time(3.0, 6), 0)
        # Fail closed: unknown / non-positive remaining time never warps.
        self.assertEqual(mlib.rails_factor_for_time(0.0, 6), 0)
        self.assertEqual(mlib.rails_factor_for_time(-10.0, 6), 0)
        self.assertEqual(mlib.rails_factor_for_time(float("nan"), 6), 0)
        # The cap is honored.
        self.assertEqual(mlib.rails_factor_for_time(2_000_000.0, 5), 5)

    def test_max_legal_rails_factor_pure(self):
        # Ground-truth stock tables (extracted from the dev install's
        # serialized CelestialBody.timeWarpAltitudeLimits; see mlib).
        # Kerbin: 80 km parking orbit legalizes only 50x (factor 3) -- the
        # live-observed clamp that silently ran a commanded 10,000x at 50x.
        self.assertEqual(mlib.max_legal_rails_factor("Kerbin", 80_000.0), 3)
        self.assertEqual(mlib.max_legal_rails_factor("Kerbin", 119_999.0), 3)
        self.assertEqual(mlib.max_legal_rails_factor("Kerbin", 120_000.0), 4)
        self.assertEqual(mlib.max_legal_rails_factor("Kerbin", 240_000.0), 5)
        self.assertEqual(mlib.max_legal_rails_factor("Kerbin", 480_000.0), 6)
        self.assertEqual(mlib.max_legal_rails_factor("Kerbin", 600_000.0), 7)
        self.assertEqual(mlib.max_legal_rails_factor("Kerbin", 8_000_000.0), 7)
        # Legality is altitude >= limit (kRPC CanRailsWarpAt rejects strictly
        # below), so the boundary value itself is legal.
        self.assertEqual(mlib.max_legal_rails_factor("Mun", 25_000.0), 4)
        self.assertEqual(mlib.max_legal_rails_factor("Mun", 24_999.0), 3)
        self.assertEqual(mlib.max_legal_rails_factor("Minmus", 60_000.0), 7)
        self.assertEqual(mlib.max_legal_rails_factor("Minmus", 5_000.0), 2)
        self.assertEqual(mlib.max_legal_rails_factor("Duna", 100_000.0), 4)
        self.assertEqual(mlib.max_legal_rails_factor("Sun", 13_500_000_000.0), 7)
        # Fail OPEN (top factor) for unknown bodies / non-finite altitude: the
        # server clamp is the backstop, and a one-frame altitude blip must not
        # sawtooth a held warp down to 1x.
        self.assertEqual(mlib.max_legal_rails_factor("ModdedBody", 1_000.0), 7)
        self.assertEqual(mlib.max_legal_rails_factor("", 1_000.0), 7)
        self.assertEqual(mlib.max_legal_rails_factor("Kerbin", float("nan")), 7)

    def test_coast_warp_gated_on_home_body_and_no_nodes(self):
        # rounds_done=2: both correction rounds spent, pure warp management.
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2)
        # A pending node with an UNKNOWN UT (NaN, fail closed) keeps warp DOWN
        # (never warp past a maneuver on no evidence); factor already 0 -> no
        # emission.
        state, actions = mlib.b5_decide(state, snap(ut=10.0, body="Kerbin",
                                                    altitude=8_000_000.0,
                                                    node_count=1))
        self.assertEqual(actions, [])
        # Clean coast: full factor emitted on change.
        state, actions = mlib.b5_decide(state, snap(ut=20.0, body="Kerbin",
                                                    altitude=8_000_000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 6.0)])

    def test_coast_native_warps_toward_pending_node(self):
        """Path A: a pending node issues ONE native warp_to_ut toward
        node_ut - nodeWarpLeadSeconds; while the game reports the warp active
        the machine emits nothing (and never a rails factor); past the target
        the command clears with no action; a NaN node_ut never warps."""
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2)
        # Node 40,000 s out: one native warp to node_ut - 15 (the arrival
        # margin; nodeWarpLeadSeconds is retired -- operator PR gate: the
        # burn phase aims BEFORE warping, so no flip window is needed).
        state, actions = mlib.b5_decide(state, snap(
            ut=1000.0, body="Kerbin", altitude=8_000_000.0,
            node_count=1, node_ut=41_000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_WARP_TO_UT, 40_985.0)])
        self.assertEqual(state.warp_to_cmd, 40_985.0)
        self.assertEqual(state.warp_cmd, 0)
        # Warp active (warping_to = target): silent hold, no rails emission.
        state, actions = mlib.b5_decide(state, snap(
            ut=20_000.0, body="Kerbin", altitude=8_000_000.0,
            node_count=1, node_ut=41_000.0, warping_to=40_985.0,
            warp_mode="RAILS", warp_rate=10_000.0))
        self.assertEqual(actions, [])
        # Past the target (inside the arrival margin): command clears, no
        # action needed (the server stepper zeroed the factor on arrival).
        state, actions = mlib.b5_decide(state, snap(
            ut=40_990.0, body="Kerbin", altitude=8_000_000.0,
            node_count=1, node_ut=41_000.0))
        self.assertEqual(actions, [])
        self.assertIsNone(state.warp_to_cmd)
        # NaN node_ut (fail closed): no warp of any kind.
        fresh = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2)
        fresh, actions = mlib.b5_decide(fresh, snap(
            ut=10.0, body="Kerbin", altitude=8_000_000.0, node_count=1))
        self.assertEqual(actions, [])
        self.assertIsNone(fresh.warp_to_cmd)

    def test_coast_native_warp_self_heal_is_bounded(self):
        """Self-healing: warping_to NaN while the commanded target is still
        ahead re-issues the SAME warp, at most once per 30 game-s."""
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2,
                          warp_to_cmd=40_985.0, last_warp_issue_ut=1000.0)
        # 10 game-s after the issue: inside the re-issue bound, no spam.
        state, actions = mlib.b5_decide(state, snap(
            ut=1010.0, body="Kerbin", altitude=8_000_000.0,
            node_count=1, node_ut=41_000.0))
        self.assertEqual(actions, [])
        # 35 game-s after the issue and still no active warp: re-issue once.
        state, actions = mlib.b5_decide(state, snap(
            ut=1035.0, body="Kerbin", altitude=8_000_000.0,
            node_count=1, node_ut=41_000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_WARP_TO_UT, 40_985.0)])
        self.assertEqual(state.last_warp_issue_ut, 1035.0)

    def test_coast_soi_native_warp_and_retarget_threshold(self):
        """Path A (b): the post-correction coast issues a native warp to
        now + time_to_soi - soiLeadSeconds; small SOI-estimate drift holds,
        a shift beyond 120 s re-issues; inside the lead window the rails
        fallback (time stair floored at the flyby factor) takes over."""
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2)
        # Encounter 200,000 s out: one native warp to boundary minus 30 s.
        state, actions = mlib.b5_decide(state, snap(
            ut=10.0, body="Kerbin", altitude=8_000_000.0, time_to_soi=200_000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_WARP_TO_UT, 199_980.0)])
        # Estimate drift under the 120 s threshold: hold (warp active).
        state, actions = mlib.b5_decide(state, snap(
            ut=5_000.0, body="Kerbin", altitude=9_000_000.0,
            time_to_soi=195_010.0, warping_to=199_980.0,
            warp_mode="RAILS", warp_rate=10_000.0))
        self.assertEqual(actions, [])
        # Estimate shifted ~460 s: re-issue at the fresh target.
        state, actions = mlib.b5_decide(state, snap(
            ut=6_000.0, body="Kerbin", altitude=9_000_000.0,
            time_to_soi=193_550.0, warping_to=199_980.0,
            warp_mode="RAILS", warp_rate=10_000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_WARP_TO_UT, 199_520.0)])
        self.assertEqual(state.warp_to_cmd, 199_520.0)
        # Inside the 30 s lead window: rails fallback -- time stair floored
        # at the flyby factor (never a 1x cliff at the boundary). Fresh state
        # so the emission is observable without a preceding cancel.
        fresh = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2)
        fresh, actions = mlib.b5_decide(fresh, snap(
            ut=30.0, body="Kerbin", altitude=10_000_000.0, time_to_soi=25.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 5.0)])

    def test_coast_rails_intent_cancels_active_native_warp_first(self):
        """Never two warp writers: when the machine wants a rails factor but
        a native warp is still (expected) active, it emits CANCEL first and
        the rails command follows on the next poll.

        The blind frame here is NOT warping (warp NONE, warping_to NaN) --
        that is the HONEST "the encounter really is gone" observation. A blind
        read WHILE warping is the warp's own artifact and now holds instead
        (test_coast_blind_soi_read_under_warp_holds_the_command, B12 flight
        2)."""
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2,
                          warp_to_cmd=500_000.0, last_warp_issue_ut=10.0)
        state, actions = mlib.b5_decide(state, snap(
            ut=20.0, body="Kerbin", altitude=8_000_000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_CANCEL_WARP)])
        self.assertIsNone(state.warp_to_cmd)
        self.assertEqual(state.warp_cmd, 0)
        # Next poll (warp idle): the rails coast factor flows.
        state, actions = mlib.b5_decide(state, snap(
            ut=21.0, body="Kerbin", altitude=8_000_000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 6.0)])

    def test_coast_blind_soi_read_under_warp_holds_the_command(self):
        """THE B12 flight-2 regression cell. A NaN time_to_soi read while the
        game IS warping is the warp's own artifact, not a lost encounter:
        cancelling on it produced 3,602 cancel/re-arm cycles and a 2.7x
        coast. The armed target is an absolute UT -- HOLD it, emit nothing."""
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2,
                          warp_to_cmd=267_644.669, last_warp_issue_ut=10.0)
        state, actions = mlib.b5_decide(state, snap(
            ut=220_940.094, body="Kerbin", altitude=49_098_338.639,
            warping_to=267_644.669, warp_mode="RAILS", warp_rate=2.68))
        self.assertEqual(actions, [])
        self.assertEqual(state.warp_to_cmd, 267_644.669)
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)

    def test_coast_trigger_prelude_cancels_native_warp(self):
        """Crossing a correction trigger with a native warp active cancels
        it in the prelude (instead of the rails-0 prelude) before planning."""
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=1,
                          warp_to_cmd=777_777.0)
        state, actions = mlib.b5_decide(state, snap(
            ut=100.0, body="Kerbin", altitude=6_200_000.0,
            warping_to=777_777.0, warp_mode="RAILS", warp_rate=1000.0))
        self.assertEqual(state.phase, mlib.B5_PLAN_CORRECTION)
        self.assertIsNone(state.warp_to_cmd)
        self.assertEqual(actions, [Action(mlib.ACTION_CANCEL_WARP),
                                   Action(mlib.ACTION_MJ_PLAN_COURSE_CORRECT, 60000.0,
                                          limit=150.0)])

    def test_coast_empty_body_stays_without_hop(self):
        # "" = no reading this frame: NOT the ejected terminal, NOT a hop.
        state = _b5_state(mlib.B5_COAST_TO_TARGET)
        state, actions = mlib.b5_decide(state, snap(ut=10.0, body=""))
        self.assertFalse(state.done)
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(actions, [])

    def test_coast_blank_body_dwell_is_bounded(self):
        """Review SF-2: a PERSISTENT body=="" hold is bounded -- at
        frozen_sample_limit consecutive blanks the vessel is declared lost
        (the old unbounded 1x hold could idle ~111 wall-hours against the
        GAME-time coast budget). A real body reading resets the dwell."""
        limit = B5_PARAMS.frozen_sample_limit
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2)
        # 5 blanks, then a real reading: the dwell resets.
        for i in range(5):
            state, _ = mlib.b5_decide(state, snap(
                ut=10.0 + i, altitude=100_000.0 + i, body=""))
        self.assertEqual(state.body_blank_count, 5)
        state, _ = mlib.b5_decide(state, snap(ut=20.0, altitude=8_000_000.0,
                                              body="Kerbin"))
        self.assertEqual(state.body_blank_count, 0)
        self.assertFalse(state.done)
        # limit consecutive blanks: vessel-lost terminal. Altitudes vary per
        # frame so the (1x-gated) frozen detector is not the tripping party.
        for i in range(limit - 1):
            state, _ = mlib.b5_decide(state, snap(
                ut=30.0 + i, altitude=200_000.0 + i, body=""))
            self.assertFalse(state.done, i)
        state, _ = mlib.b5_decide(state, snap(
            ut=30.0 + limit, altitude=300_000.0, body=""))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("unreadable", state.loss_reason)

    def test_flyby_blank_body_dwell_is_bounded(self):
        """Review SF-2, the FLYBY side of the blank-body dwell bound."""
        limit = B5_PARAMS.frozen_sample_limit
        state = _b5_state(mlib.B5_TARGET_FLYBY)
        for i in range(limit - 1):
            state, _ = mlib.b5_decide(state, snap(
                ut=10.0 + i, altitude=500_000.0 + i, body=""))
            self.assertFalse(state.done, i)
        state, _ = mlib.b5_decide(state, snap(
            ut=10.0 + limit, altitude=600_000.0, body=""))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("unreadable", state.loss_reason)

    def test_rails_over_warp_pull_down(self):
        """Review SF-1: the self-heal is now bidirectional. The game rails-
        warping FASTER than the desired factor (manual warp-up / stale rate)
        re-commands the desired factor -- including desired 0."""
        # Held factor 4 (100x legal ceiling at 200 km) but the game reads
        # RAILS x1000: re-command 4.
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=1,
                          warp_cmd=4)
        state, actions = mlib.b5_decide(state, snap(
            ut=10.0, altitude=200_000.0, body="Kerbin",
            warp_mode="RAILS", warp_rate=1000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 4.0)])
        # Desired 0 (pending node, unknown UT) while the game rails at 50x:
        # pull down to 1x even though warp_cmd is already 0.
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2)
        state, actions = mlib.b5_decide(state, snap(
            ut=20.0, altitude=8_000_000.0, body="Kerbin", node_count=1,
            warp_mode="RAILS", warp_rate=50.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 0.0)])
        # In-tolerance rate at the commanded factor: NO emission (the 1%
        # allowance ignores ramp jitter).
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2,
                          warp_cmd=6)
        state, actions = mlib.b5_decide(state, snap(
            ut=30.0, altitude=8_000_000.0, body="Kerbin",
            warp_mode="RAILS", warp_rate=10_000.0))
        self.assertEqual(actions, [])

    def test_native_warp_exempt_from_over_warp_pull_down(self):
        """Review SF-1: while a native warp_to_ut is commanded/active the
        game legitimately runs rates the rails stair never commanded -- the
        pull-down must NOT fire (no rails emission at all)."""
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2,
                          warp_to_cmd=150_000.0, last_warp_issue_ut=10.0)
        state, actions = mlib.b5_decide(state, snap(
            ut=20.0, altitude=8_000_000.0, body="Kerbin",
            time_to_soi=150_040.0, warping_to=150_000.0,
            warp_mode="RAILS", warp_rate=10_000.0))
        self.assertEqual(actions, [])
        self.assertEqual(state.warp_to_cmd, 150_000.0)

    def test_frozen_detector_ignores_warped_frames(self):
        """Review N-A4: the frozen-telemetry detector only advances at 1x. A
        (near-)circular orbit on RAILS can legitimately report bit-identical
        apsides while UT advances -- 12 constant-orbit frames under RAILS
        must NOT trip the vessel-lost terminal."""
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2,
                          warp_cmd=6)
        fields = dict(altitude=8_000_000.0, vertical_speed=100.0,
                      apoapsis=11_000_000.0, periapsis=79_000.0, body="Kerbin",
                      warp_mode="RAILS", warp_rate=10_000.0)
        for i in range(B5_PARAMS.frozen_sample_limit + 2):
            state, _ = mlib.b5_decide(state, snap(ut=10.0 + i, **fields))
            self.assertFalse(state.done, i)
        self.assertEqual(state.frozen_count, 0)

    def test_flyby_non_finite_altitude_forces_1x(self):
        """Review N-A5: fail-closed symmetry -- with no altitude reading the
        flyby stair and legality clamp are both blind, so the factor drops
        to 1x instead of riding the floor."""
        state = _b5_state(mlib.B5_TARGET_FLYBY, warp_cmd=5)
        state, actions = mlib.b5_decide(state, snap(
            ut=10.0, altitude=float("nan"), periapsis=60_000.0, body="Mun",
            warp_mode="RAILS", warp_rate=100.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 0.0)])
        self.assertFalse(state.done)

    def test_coast_foreign_body_is_ejected_assert_fail(self):
        state = _b5_state(mlib.B5_COAST_TO_TARGET)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, body="Sun"))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("left home SOI", state.loss_reason)
        self.assertIn("Sun", state.loss_reason)

    def test_flyby_tracks_min_altitude_and_returns_home(self):
        state = _b5_state(mlib.B5_TARGET_FLYBY)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, altitude=500_000.0, body="Mun"))
        state, _ = mlib.b5_decide(state, snap(ut=20.0, altitude=65_000.0, body="Mun"))
        state, _ = mlib.b5_decide(state, snap(ut=30.0, altitude=200_000.0, body="Mun"))
        self.assertEqual(state.min_target_altitude, 65_000.0)
        state, actions = mlib.b5_decide(state, snap(ut=40.0, altitude=3_000_000.0,
                                                    body="Kerbin"))
        self.assertTrue(state.done)
        self.assertEqual(state.phase, mlib.B5_RETURN)
        self.assertIsNone(state.verdict)
        # RETURN entry drops warp for the settle tail (a factor was held).
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 0.0)])

    def test_flyby_never_warps_toward_a_known_impact(self):
        # Flight 4 (2026-07-21): warping into a sub-surface-periapsis crash
        # wedges the blocking warp_to under the paused Flight Results dialog
        # for the rest of the mission budget. Low + impact-bound -> poll at 1x
        # (the vessel-lost detectors then end the crash cleanly in seconds).
        state = _b5_state(mlib.B5_TARGET_FLYBY)
        # High altitude, impact periapsis: still warp (plenty of room); far
        # from periapsis the stair runs ABOVE the 100x floor.
        state, actions = mlib.b5_decide(state, snap(
            ut=10.0, altitude=800_000.0, periapsis=-28_000.0, body="Mun"))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 6.0)])
        # Below the guard altitude with a sub-surface periapsis: drop to 1x.
        state, actions = mlib.b5_decide(state, snap(
            ut=20.0, altitude=300_000.0, periapsis=-28_000.0, body="Mun"))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 0.0)])
        self.assertFalse(state.done)
        # Same altitude with a POSITIVE periapsis: warp again (239 km above
        # the periapsis still fits the 10,000x stair at the floored speed).
        state, actions = mlib.b5_decide(state, snap(
            ut=30.0, altitude=300_000.0, periapsis=61_000.0, body="Mun"))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 6.0)])

    def test_flyby_stair_floors_at_flyby_factor_and_altitude_clamps(self):
        """TARGET-FLYBY factor policy: stair up toward flybyMaxWarpFactor far
        above periapsis, hold the proven flybyWarpFactor (100x evidence
        cadence) near periapsis, and never command over the stock Mun
        altitude-limit table (100x needs >= 25 km, 1000x >= 50 km)."""
        state = _b5_state(mlib.B5_TARGET_FLYBY)
        # Near periapsis (5 km above it): stair collapses, the 100x floor
        # holds, and 61 km altitude legalizes exactly factor 5 on the Mun.
        state, actions = mlib.b5_decide(state, snap(
            ut=10.0, altitude=61_000.0, periapsis=56_000.0, body="Mun"))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 5.0)])
        # Descending at 20 km altitude: 100x is NOT legal below 25 km on the
        # Mun -- command the achievable 50x instead of fighting the clamp.
        state, actions = mlib.b5_decide(state, snap(
            ut=20.0, altitude=20_000.0, periapsis=15_000.0, body="Mun",
            warp_mode="RAILS", warp_rate=100.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 3.0)])

    def test_flyby_outer_leg_native_warps_to_soi_exit(self):
        """Path A (c): the flyby outer legs issue one native warp_to_ut to
        the SOI EXIT minus soiLeadSeconds; the game's own altitude limits
        shape the periapsis passage. Inside the lead window the rails stair
        fallback takes over."""
        state = _b5_state(mlib.B5_TARGET_FLYBY)
        state, actions = mlib.b5_decide(state, snap(
            ut=100.0, altitude=2_000_000.0, periapsis=60_000.0, body="Mun",
            time_to_soi=8_000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_WARP_TO_UT, 8_070.0)])
        self.assertEqual(state.warp_to_cmd, 8_070.0)
        # Active warp: silent hold (never a rails emission alongside).
        state, actions = mlib.b5_decide(state, snap(
            ut=2_000.0, altitude=500_000.0, periapsis=60_000.0, body="Mun",
            time_to_soi=6_090.0, warping_to=8_070.0,
            warp_mode="RAILS", warp_rate=1000.0))
        self.assertEqual(actions, [])
        # Near the exit (tts <= lead): fallback rails stair. Fresh state so
        # the emission is observable without a preceding cancel frame.
        fresh = _b5_state(mlib.B5_TARGET_FLYBY)
        fresh, actions = mlib.b5_decide(fresh, snap(
            ut=9_000.0, altitude=2_300_000.0, periapsis=60_000.0, body="Mun",
            time_to_soi=20.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 6.0)])

    def test_flyby_impact_guard_cancels_native_warp(self):
        """The impact guard stays AUTHORITATIVE over the native warp: a
        sub-surface periapsis below the guard altitude cancels an active
        warp_to_ut immediately, then holds 1x under live telemetry."""
        state = _b5_state(mlib.B5_TARGET_FLYBY, warp_to_cmd=99_999.0,
                          last_warp_issue_ut=10.0)
        state, actions = mlib.b5_decide(state, snap(
            ut=20.0, altitude=300_000.0, periapsis=-28_000.0, body="Mun",
            time_to_soi=5_000.0, warping_to=99_999.0,
            warp_mode="RAILS", warp_rate=1000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_CANCEL_WARP)])
        self.assertIsNone(state.warp_to_cmd)
        self.assertFalse(state.done)
        # Warp idle next poll: 1x holds silently (warp_cmd already 0).
        state, actions = mlib.b5_decide(state, snap(
            ut=21.0, altitude=299_000.0, periapsis=-28_000.0, body="Mun",
            time_to_soi=5_000.0))
        self.assertEqual(actions, [])

    def test_return_entry_cancels_native_warp(self):
        """Terminal RETURN entry cancels an active native warp (the settle
        tail must run at the game's own 1x, not inside a leftover warp)."""
        state = _b5_state(mlib.B5_TARGET_FLYBY, warp_to_cmd=90_000.0,
                          last_warp_issue_ut=10.0)
        state, actions = mlib.b5_decide(state, snap(
            ut=80_000.0, altitude=3_000_000.0, body="Kerbin",
            warping_to=90_000.0, warp_mode="RAILS", warp_rate=1000.0))
        self.assertTrue(state.done)
        self.assertEqual(state.phase, mlib.B5_RETURN)
        self.assertIsNone(state.warp_to_cmd)
        self.assertEqual(actions, [Action(mlib.ACTION_CANCEL_WARP)])

    def test_flyby_ejection_to_sun_is_assert_fail(self):
        state = _b5_state(mlib.B5_TARGET_FLYBY)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, body="Sun"))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("ejected", state.loss_reason)

    def test_vessel_lost_any_phase_is_assert_fail(self):
        for phase in (mlib.B5_TRANSFER_BURN, mlib.B5_COAST_TO_TARGET,
                      mlib.B5_TARGET_FLYBY):
            state = _b5_state(phase)
            state, _ = mlib.b5_decide(state, snap(ut=10.0, vessel_lost=True))
            self.assertTrue(state.done)
            self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
            self.assertIn("vessel-lost", state.loss_reason)

    def test_frozen_telemetry_terminal(self):
        # Bit-identical orbit fields while UT advances, limit frames -> loss.
        state = _b5_state(mlib.B5_COAST_TO_TARGET)
        fields = dict(altitude=500_000.0, vertical_speed=100.0,
                      apoapsis=11_000_000.0, periapsis=79_000.0, body="Kerbin")
        state, _ = mlib.b5_decide(state, snap(ut=1.0, **fields))
        for i in range(B5_PARAMS.frozen_sample_limit):
            state, _ = mlib.b5_decide(state, snap(ut=2.0 + i, **fields))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("frozen", state.loss_reason)

    def test_done_machine_is_idempotent(self):
        state = _b5_state(mlib.B5_RETURN, done=True)
        state2, actions = mlib.b5_decide(state, snap(ut=99.0, body="Kerbin"))
        self.assertIs(state2, state)
        self.assertEqual(actions, [])


class B5ParamTests(unittest.TestCase):
    def test_params_from_dict_full(self):
        p = mlib.b5_params_from_dict({
            "targetApoapsisMeters": 90000, "targetPeriapsisMeters": 85000,
            "apoErrorMeters": 4000, "periErrorMeters": 3000,
            "ascentTimeoutSeconds": 500, "circularizeTimeoutSeconds": 200,
            "targetBodyName": "Minmus", "homeBodyName": "Kerbin",
            "transferMinApoapsisMeters": 40_000_000,
            "courseCorrectPeriapsisMeters": 30000,
            "planTimeoutSeconds": 200, "planRetrySeconds": 15,
            "transferBurnTimeoutSeconds": 5000,
            "coastTimeoutSeconds": 900_000, "flybyTimeoutSeconds": 400_000,
            "coastWarpFactor": 7, "flybyWarpFactor": 4,
            "flybyMaxWarpFactor": 7, "nodeArrivalMarginSeconds": 20,
            "planWarpFactor": 3,
            "flipPhysicsWarpFactor": 2,
            "targetPeriapsisFloorMeters": 20000,
            "frozenTelemetrySamples": 5,
        })
        self.assertEqual(p.target_body, "Minmus")
        self.assertEqual(p.transfer_min_apoapsis, 40_000_000.0)
        self.assertEqual(p.course_correct_periapsis, 30000.0)
        self.assertEqual(p.plan_retry_seconds, 15.0)
        self.assertEqual(p.coast_warp_factor, 7)
        self.assertEqual(p.flyby_warp_factor, 4)
        self.assertEqual(p.flyby_max_warp_factor, 7)
        self.assertEqual(p.node_arrival_margin, 20.0)
        self.assertEqual(p.plan_warp_factor, 3)
        self.assertEqual(p.flip_physics_warp, 2)
        self.assertEqual(p.target_periapsis_floor, 20000.0)
        self.assertEqual(p.frozen_sample_limit, 5)

    def test_params_defaults(self):
        p = mlib.b5_params_from_dict({})
        self.assertEqual(p.target_body, "Mun")
        self.assertEqual(p.home_body, "Kerbin")
        self.assertEqual(p.course_correct_periapsis, 60000.0)
        self.assertEqual(p.target_periapsis_floor, 10000.0)
        self.assertEqual(p.max_correction_dv, 150.0)
        self.assertEqual(p.correction_trigger_alts, (0.0, 6_000_000.0))
        self.assertEqual(p.flyby_max_warp_factor, 6)
        self.assertEqual(p.node_arrival_margin, 15.0)
        self.assertEqual(p.plan_warp_factor, 2)
        self.assertEqual(p.soi_lead, 30.0)
        self.assertEqual(p.plan_retry_seconds, 10.0)
        self.assertEqual(p.flip_physics_warp, 1)

    def test_params_correction_dv_cap_from_dict(self):
        p = mlib.b5_params_from_dict({"maxCorrectionDvMps": 40,
                                      "correctionTriggerAltsMeters": [0, 3_000_000]})
        self.assertEqual(p.max_correction_dv, 40.0)
        self.assertEqual(p.correction_trigger_alts, (0.0, 3_000_000.0))

    def test_max_attitude_error_default_pinned(self):
        # Review N-C3: the 30-degree DIY-burner gate default is deliberate
        # (finding 9c: demanding 5 starves the round; the burn self-corrects
        # from a rough start) -- pin it so a drive-by "tighten the tolerance"
        # edit trips a test.
        self.assertEqual(mlib.b5_params_from_dict({}).max_attitude_error_deg, 30.0)

    def test_attitude_gate_boundary_is_inclusive(self):
        """Review N-C3: the aligned gate is |error| <= max_attitude_error_deg,
        INCLUSIVE at the boundary: 29.9 and exactly 30.0 count toward the
        streak, 30.1 resets it."""
        state = _b5_state(mlib.B5_PLAN_CORRECTION, last_plan_ut=0.0)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, body="Kerbin", node_count=1))
        self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN)
        state, _ = mlib.b5_decide(state, snap(ut=15.0, body="Kerbin", node_count=1,
                                              node_dv=50.0, ap_error=-29.9))
        self.assertEqual(state.aligned_streak, 1)
        state, _ = mlib.b5_decide(state, snap(ut=16.0, body="Kerbin", node_count=1,
                                              node_dv=50.0, ap_error=30.0,
                                              warp_mode="PHYSICS", warp_rate=2.0))
        self.assertEqual(state.aligned_streak, 2)
        state, _ = mlib.b5_decide(state, snap(ut=17.0, body="Kerbin", node_count=1,
                                              node_dv=50.0, ap_error=30.1,
                                              warp_mode="PHYSICS", warp_rate=2.0))
        self.assertEqual(state.aligned_streak, 0)


B15_TRIM_PARAMS = replace(B5_PARAMS, park_trim_ecc_max=0.02,
                          target_periapsis=700000.0, peri_error=150000.0,
                          circularize_timeout=12000.0,
                          interplanetary_transfer=True, target_body="Eve",
                          via_bodies=("Sun", "Mun"), return_body="Sun")


def _trim_state(**overrides):
    """A B5State pinned in CIRCULARIZE with the park trim armed."""
    base = mlib.b5_initial_state(B15_TRIM_PARAMS)
    fields = {**base.__dict__, "phase": mlib.B5_CIRCULARIZE,
              "phase_entry_ut": 0.0}
    fields.update(overrides)
    return base.__class__(**fields)


class ParkTrimVerdictTests(unittest.TestCase):
    """The pure park round-out decision. B15 flights 1-3 died because MechJeb's
    interplanetary ejection planner sizes its burn at the parking orbit's
    semi-major axis and applies it elsewhere, so an eccentric park under-ejects.
    MEASURED, both ends from the archive: flight 3's ecc-0.08495 park had the
    ejection priced at 652.843 m/s, and flight 5's ROUND park had the same
    planner price the same ejection at 775.873 m/s - a 123.0 m/s shortfall.
    (The at-infinity v_inf figures that shortfall implies, 128.9 achieved
    against 723.1 wanted, are DERIVED under a burn-at-periapsis assumption; see
    `mlib.park_trim_verdict`.) These cells pin the ladder that fixes it and,
    just as importantly, that it is INERT when unarmed."""

    def test_unarmed_is_off_so_every_flown_lane_is_unchanged(self):
        for ecc_max in (0.0, -1.0, float("nan")):
            self.assertEqual(
                mlib.park_trim_verdict(ecc_max, 0.9, 0, 0, 0),
                mlib.PARK_TRIM_OFF)

    def test_a_round_enough_park_proceeds(self):
        self.assertEqual(mlib.park_trim_verdict(0.02, 0.001, 0, 0, 0),
                         mlib.PARK_TRIM_OK)
        # INCLUSIVE at the threshold: ecc == ecc_max is round enough.
        self.assertEqual(mlib.park_trim_verdict(0.02, 0.02, 0, 0, 0),
                         mlib.PARK_TRIM_OK)

    def test_an_out_of_round_park_plans_then_executes_then_stops(self):
        # Flight 3's measured park eccentricity.
        self.assertEqual(mlib.park_trim_verdict(0.02, 0.085, 0, 0, 0),
                         mlib.PARK_TRIM_PLAN)
        # Node on the board, this attempt not yet handed over -> execute.
        self.assertEqual(mlib.park_trim_verdict(0.02, 0.085, 1, 1, 0),
                         mlib.PARK_TRIM_EXECUTE)
        # Already handed over: the executor owns it, do NOT re-command it every
        # frame (that is the shape that wedged earlier lanes).
        self.assertEqual(mlib.park_trim_verdict(0.02, 0.085, 1, 1, 1),
                         mlib.PARK_TRIM_WAIT)

    def test_attempts_are_bounded_and_give_up_is_named(self):
        self.assertEqual(
            mlib.park_trim_verdict(0.02, 0.085, 0,
                                   mlib.PARK_TRIM_MAX_ATTEMPTS,
                                   mlib.PARK_TRIM_MAX_ATTEMPTS),
            mlib.PARK_TRIM_GIVEUP)

    def test_an_unread_eccentricity_never_certifies_a_round_park(self):
        """Fail closed: a NaN orbit read must route to the same ladder as an
        openly bad one, never be accepted as ok."""
        self.assertEqual(mlib.park_trim_verdict(0.02, float("nan"), 0, 0, 0),
                         mlib.PARK_TRIM_PLAN)

    def test_a_round_reading_mid_burn_is_never_ok(self):
        """B15 FLIGHT 4 REGRESSION, and the reason the node test comes first.
        A circularize burn sweeps the orbit continuously down through the
        window, so an eccentricity polled mid-burn can read round while the
        burn is still running. The first shape of this function tested
        eccentricity first, fired ok on such a frame, and left CIRCULARIZE with
        a live node that TRANSFER-BURN then re-burned -- driving the park to
        778 x 1,014 km, WORSE than the eccentric park the trim exists to fix.
        A pending node means the orbit is still being written."""
        self.assertEqual(mlib.park_trim_verdict(0.02, 0.0004, 1, 1, 1),
                         mlib.PARK_TRIM_WAIT)
        self.assertEqual(mlib.park_trim_verdict(0.02, 0.0, 1, 1, 1),
                         mlib.PARK_TRIM_WAIT)

    def test_an_unconsumed_ascent_node_holds_the_phase(self):
        """CIRCULARIZE entry with MechJeb's own circularization node still on
        the board (attempts and execs both 0): hold rather than read an orbit
        that node is about to change."""
        self.assertEqual(mlib.park_trim_verdict(0.02, 0.085, 1, 0, 0),
                         mlib.PARK_TRIM_WAIT)


class ParkTrimWiringTests(unittest.TestCase):
    """The CIRCULARIZE wiring: the trim runs only AFTER the periapsis window is
    met, emits the right actions, and is a no-op when unarmed."""

    def test_unarmed_circularize_is_byte_identical(self):
        """The pre-trim behaviour every flown lane proved: pe window met ->
        straight into ORBIT, no actions."""
        base = mlib.b5_initial_state(B5_PARAMS)
        state = base.__class__(**{**base.__dict__,
                                  "phase": mlib.B5_CIRCULARIZE,
                                  "phase_entry_ut": 0.0})
        state, actions = mlib.b5_decide(
            state, snap(ut=260.0, apoapsis=80000.0, periapsis=79000.0,
                        eccentricity=0.9, body="Kerbin"))
        self.assertEqual(state.phase, mlib.B5_ORBIT)
        self.assertEqual(actions, [])

    def test_the_trim_holds_circularize_and_plans_then_burns(self):
        state = _trim_state()
        # pe window met but the park is flight-3 eccentric: hold + plan.
        state, actions = mlib.b5_decide(
            state, snap(ut=1476.0, apoapsis=778181.0, periapsis=562352.0,
                        eccentricity=0.085, body="Kerbin"))
        self.assertEqual(state.phase, mlib.B5_CIRCULARIZE)
        self.assertEqual([a.kind for a in actions],
                         [mlib.ACTION_MJ_PLAN_PARK_TRIM])
        self.assertEqual(state.park_trim_attempts, 1)
        # MechJeb planned it: hand it over exactly once.
        state, actions = mlib.b5_decide(
            state, snap(ut=1480.0, apoapsis=778181.0, periapsis=562352.0,
                        eccentricity=0.085, body="Kerbin", node_count=1))
        self.assertEqual([a.kind for a in actions],
                         [mlib.ACTION_MJ_EXECUTE_NODES])
        self.assertEqual(state.park_trim_execs, 1)
        state, actions = mlib.b5_decide(
            state, snap(ut=1490.0, apoapsis=778181.0, periapsis=562352.0,
                        eccentricity=0.085, body="Kerbin", node_count=1))
        self.assertEqual(actions, [])
        # Round now -> ORBIT, which fires the transfer plan.
        state, actions = mlib.b5_decide(
            state, snap(ut=3000.0, apoapsis=778500.0, periapsis=777900.0,
                        eccentricity=0.0004, body="Kerbin"))
        self.assertEqual(state.phase, mlib.B5_ORBIT)

    def test_the_trim_never_runs_before_the_periapsis_window(self):
        state = _trim_state()
        state, actions = mlib.b5_decide(
            state, snap(ut=100.0, apoapsis=700000.0, periapsis=100.0,
                        eccentricity=0.9, body="Kerbin"))
        self.assertEqual(state.phase, mlib.B5_CIRCULARIZE)
        self.assertEqual(actions, [])
        self.assertEqual(state.park_trim_attempts, 0)

    def test_circularize_is_never_left_with_a_live_node(self):
        """B15 FLIGHT 4 REGRESSION at the wiring level: the phase must not hand
        off to ORBIT while a node is pending, however round the orbit reads.
        That handoff is what let TRANSFER-BURN re-burn the trim node."""
        state = _trim_state(park_trim_attempts=1, park_trim_execs=1)
        state, actions = mlib.b5_decide(
            state, snap(ut=2485.0, apoapsis=778183.0, periapsis=777900.0,
                        eccentricity=0.0002, body="Kerbin", node_count=1))
        self.assertEqual(state.phase, mlib.B5_CIRCULARIZE)
        self.assertEqual(actions, [])

    def test_a_node_nobody_burns_gives_up_by_name(self):
        """The WAIT path's own bound. A budget expiry here means a node nobody
        is consuming, which must say so rather than surface as the generic
        'phase CIRCULARIZE timed out'."""
        state = _trim_state(park_trim_attempts=1, park_trim_execs=1)
        state, actions = mlib.b5_decide(
            state, snap(ut=99999.0, apoapsis=778183.0, periapsis=562354.0,
                        eccentricity=0.085, body="Kerbin", node_count=1))
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("never cleared", state.flake_reason)
        self.assertEqual(actions, [])

    def test_exhausted_attempts_flake_with_a_named_reason(self):
        state = _trim_state(park_trim_attempts=mlib.PARK_TRIM_MAX_ATTEMPTS,
                            park_trim_execs=mlib.PARK_TRIM_MAX_ATTEMPTS)
        state, actions = mlib.b5_decide(
            state, snap(ut=2000.0, apoapsis=778181.0, periapsis=562352.0,
                        eccentricity=0.085, body="Kerbin"))
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(state.flake_phase, mlib.B5_CIRCULARIZE)
        self.assertIn("park round-out", state.flake_reason)
        self.assertIn("aimed at nothing", state.flake_reason)
        self.assertEqual(actions, [])


class TransferReachClassifierTests(unittest.TestCase):
    """The PLAN-TRANSFER diagnostic's pure core. Direction-free by design: the
    same annulus-overlap expression has to read correctly for B7's OUTWARD
    Duna transfer and B15's INWARD Eve one."""

    # Stock heliocentric radii (metres), the numbers the live reads produce.
    EVE_PE, EVE_AP = 9_734_357_699.0, 9_931_011_389.0
    EVE_SOI = 85_109_365.0
    DUNA_PE, DUNA_AP = 19_669_121_365.0, 21_783_189_163.0

    def test_flight_3s_measured_eve_leg_reads_beyond(self):
        """The actual telemetry: a heliocentric leg whose PERIHELION sat above
        Eve's APHELION. No coast of any length could have encountered Eve, and
        this is the verdict that says so at plan time. 28.9 SOI radii out, so
        the SOI term does not rescue it."""
        verdict, gap = mlib.classify_transfer_reach(
            12_389_067_761.0, 13_615_196_295.0, self.EVE_PE, self.EVE_AP,
            self.EVE_SOI)
        self.assertEqual(verdict, mlib.TRANSFER_REACH_BEYOND)
        self.assertAlmostEqual(gap, 2_458_056_372.0 - self.EVE_SOI, delta=1.0)

    def test_flight_5s_measured_eve_leg_reads_reaches(self):
        """The SAME lane after the park round-out: perihelion 9.93797e9 m
        against Eve's 9.93101e9 m aphelion. A bare band comparison calls that
        6.96e6 m 'beyond' in the same word it used for flight 3's 2.46e9 m,
        which is why the SOI belongs in the test -- 6.96e6 m is 0.082 of Eve's
        SOI radius, an intercept by any reading."""
        verdict, gap = mlib.classify_transfer_reach(
            9_937_970_000.0, 13_596_000_000.0, self.EVE_PE, self.EVE_AP,
            self.EVE_SOI)
        self.assertEqual(verdict, mlib.TRANSFER_REACH_REACHES)
        self.assertEqual(gap, 0.0)

    def test_without_an_soi_reading_the_verdict_only_gets_stricter(self):
        """A failed SOI read degrades to 0.0, i.e. the bare band comparison.
        That can be harsher than the truth but never softer, so a fault here
        cannot turn a bad transfer into a passing verdict."""
        verdict, gap = mlib.classify_transfer_reach(
            9_937_970_000.0, 13_596_000_000.0, self.EVE_PE, self.EVE_AP)
        self.assertEqual(verdict, mlib.TRANSFER_REACH_BEYOND)
        self.assertAlmostEqual(gap, 6_958_611.0, delta=1000.0)
        # A non-finite SOI takes the same degrade path, never "unknown".
        for bad in (float("nan"), float("inf"), -1.0):
            self.assertEqual(
                mlib.classify_transfer_reach(9_937_970_000.0,
                                             13_596_000_000.0, self.EVE_PE,
                                             self.EVE_AP, bad)[0],
                mlib.TRANSFER_REACH_BEYOND)

    def test_a_correct_inward_eve_transfer_reaches(self):
        verdict, gap = mlib.classify_transfer_reach(
            9_800_000_000.0, 13_615_196_295.0, self.EVE_PE, self.EVE_AP,
            self.EVE_SOI)
        self.assertEqual(verdict, mlib.TRANSFER_REACH_REACHES)
        self.assertEqual(gap, 0.0)

    def test_an_outward_duna_leg_reads_short_when_it_under_ejects(self):
        """The SAME expression, the other direction: an under-ejected outward
        transfer stays inside the target's orbit."""
        verdict, gap = mlib.classify_transfer_reach(
            13_600_000_000.0, 18_000_000_000.0, self.DUNA_PE, self.DUNA_AP)
        self.assertEqual(verdict, mlib.TRANSFER_REACH_SHORT)
        self.assertAlmostEqual(gap, 1_669_121_365.0, delta=1.0)

    def test_a_correct_outward_duna_transfer_reaches(self):
        verdict, _ = mlib.classify_transfer_reach(
            13_600_000_000.0, 20_800_000_000.0, self.DUNA_PE, self.DUNA_AP)
        self.assertEqual(verdict, mlib.TRANSFER_REACH_REACHES)

    def test_any_unread_radius_is_unknown_not_a_verdict(self):
        """An unread conic must not be reported as either a good plan or a bad
        one -- the diagnostic exists to end guessing, not to add to it."""
        for args in ((float("nan"), 1.0, 2.0, 3.0),
                     (1.0, float("inf"), 2.0, 3.0),
                     (1.0, 2.0, float("nan"), 3.0),
                     (1.0, 2.0, 3.0, float("nan"))):
            verdict, gap = mlib.classify_transfer_reach(*args)
            self.assertEqual(verdict, mlib.TRANSFER_REACH_UNKNOWN)
            self.assertTrue(math.isnan(gap))


class CorrectionPlanClassifierTests(unittest.TestCase):
    """Review SF-3: the runner's plan accept/remove decision is the pure
    mlib.classify_correction_plan; thresholds pinned here."""

    def test_fly_band(self):
        self.assertEqual(mlib.classify_correction_plan(50.0, 150.0, 0.5),
                         mlib.PLAN_FLY)
        # Cap boundary is INCLUSIVE-fly (dv == cap flies; only strictly
        # greater disqualifies -- the live comparison this extracts).
        self.assertEqual(mlib.classify_correction_plan(150.0, 150.0, 0.5),
                         mlib.PLAN_FLY)
        # Floor boundary is EXCLUSIVE-negligible (dv == floor flies).
        self.assertEqual(mlib.classify_correction_plan(0.5, 150.0, 0.5),
                         mlib.PLAN_FLY)

    def test_over_cap(self):
        self.assertEqual(mlib.classify_correction_plan(150.01, 150.0, 0.5),
                         mlib.PLAN_OVER_CAP)
        self.assertEqual(mlib.classify_correction_plan(15_930.0, 150.0, 0.5),
                         mlib.PLAN_OVER_CAP)

    def test_negligible(self):
        self.assertEqual(mlib.classify_correction_plan(0.49, 150.0, 0.5),
                         mlib.PLAN_NEGLIGIBLE)
        self.assertEqual(mlib.classify_correction_plan(0.0, 150.0, 0.5),
                         mlib.PLAN_NEGLIGIBLE)

    def test_nan_dv_fails_closed_to_over_cap(self):
        # An unquantifiable plan never flies; removal is safe (the round
        # falls through and the coast keeps the raw intercept).
        self.assertEqual(mlib.classify_correction_plan(float("nan"), 150.0, 0.5),
                         mlib.PLAN_OVER_CAP)
        self.assertEqual(mlib.classify_correction_plan(float("inf"), 150.0, 0.5),
                         mlib.PLAN_OVER_CAP)

    def test_cap_zero_disables_cap(self):
        self.assertEqual(mlib.classify_correction_plan(9_999.0, 0.0, 0.5),
                         mlib.PLAN_FLY)
        self.assertEqual(mlib.classify_correction_plan(9_999.0, -1.0, 0.5),
                         mlib.PLAN_FLY)


class B5AssertionTests(unittest.TestCase):
    def test_all_met_on_full_flight(self):
        phases = (mlib.B5_PRELAUNCH, mlib.B5_MJ_ASCENT, mlib.B5_CIRCULARIZE,
                  mlib.B5_ORBIT, mlib.B5_PLAN_TRANSFER, mlib.B5_TRANSFER_BURN,
                  mlib.B5_COAST_TO_TARGET, mlib.B5_TARGET_FLYBY, mlib.B5_RETURN)
        outcomes = mlib.evaluate_b5_assertions(
            [], B5_PARAMS, phases_reached=phases, min_target_altitude=61_000.0)
        self.assertEqual([o.name for o in outcomes],
                         ["reachedOrbit", "reachedTargetSoi",
                          "flybyPeriapsisFloor", "returnedToHome"])
        self.assertTrue(mlib.all_assertions_met(outcomes))
        by_name = {o.name: o for o in outcomes}
        self.assertEqual(by_name["reachedTargetSoi"].value, "Mun")
        self.assertEqual(by_name["flybyPeriapsisFloor"].value, 61_000.0)
        self.assertEqual(by_name["returnedToHome"].value, "Kerbin")

    def test_flyby_floor_unmet_below_floor(self):
        phases = (mlib.B5_ORBIT, mlib.B5_TARGET_FLYBY, mlib.B5_RETURN)
        outcomes = mlib.evaluate_b5_assertions(
            [], B5_PARAMS, phases_reached=phases, min_target_altitude=8_000.0)
        by_name = {o.name: o for o in outcomes}
        self.assertFalse(by_name["flybyPeriapsisFloor"].met)

    def test_flyby_floor_unmet_when_never_sampled(self):
        # None (never inside the target SOI, or no finite altitude) is UNMET,
        # never a silent pass; the serialized value scrubs to JSON null.
        outcomes = mlib.evaluate_b5_assertions(
            [], B5_PARAMS, phases_reached=(mlib.B5_ORBIT,), min_target_altitude=None)
        by_name = {o.name: o for o in outcomes}
        self.assertFalse(by_name["flybyPeriapsisFloor"].met)
        self.assertIsNone(by_name["flybyPeriapsisFloor"].to_dict()["value"])

    def test_missing_phases_unmet(self):
        outcomes = mlib.evaluate_b5_assertions(
            [], B5_PARAMS, phases_reached=(mlib.B5_PRELAUNCH, mlib.B5_MJ_ASCENT),
            min_target_altitude=None)
        by_name = {o.name: o for o in outcomes}
        self.assertFalse(by_name["reachedOrbit"].met)
        self.assertFalse(by_name["reachedTargetSoi"].met)
        self.assertFalse(by_name["returnedToHome"].met)


class B5FlameoutStagingTests(unittest.TestCase):
    """Twenty-second live flight (2026-07-22): the Kerbal X core ran dry
    mid-correction (LiquidFuel froze at exactly 720.0 -- the full X200-16
    upper tank behind its decoupler) and both correction rounds burned
    NOTHING against a flamed-out engine. The machine must pop the next stage
    when a COMMANDED burn reads zero available thrust, debounced and bounded,
    and must never pop on a missing reading."""

    def _burning_state(self, **overrides):
        return _b5_state(mlib.B5_CORRECTION_BURN, corr_burn_started=True,
                         min_node_dv=39.0, burn_static_since=100.0,
                         **overrides)

    def _flamed_snap(self, ut, **kw):
        kw.setdefault("body", "Kerbin")
        kw.setdefault("node_count", 1)
        kw.setdefault("node_dv", 39.0)
        kw.setdefault("throttle", 0.25)
        kw.setdefault("available_thrust", 0.0)
        return snap(ut=ut, **kw)

    def test_flameout_stages_after_debounce_and_restamps_progress_anchor(self):
        state = self._burning_state()
        # Frame 1: streak builds, no stage yet (debounce).
        state, actions = mlib.b5_decide(state, self._flamed_snap(200.0))
        self.assertEqual(actions, [])
        self.assertEqual(state.flameout_streak, 1)
        self.assertEqual(state.flameout_stages_done, 0)
        # Frame 2: debounce met -> exactly one ACTIVATE_STAGE; the
        # no-progress anchor re-stamps so the fresh stage earns a full
        # progress window.
        state, actions = mlib.b5_decide(state, self._flamed_snap(201.0))
        self.assertEqual(actions, [Action(mlib.ACTION_ACTIVATE_STAGE)])
        self.assertEqual(state.flameout_stages_done, 1)
        self.assertEqual(state.flameout_streak, 0)
        self.assertEqual(state.burn_static_since, 201.0)
        self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN)
        self.assertFalse(state.done)

    def test_single_flamed_frame_never_stages(self):
        state = self._burning_state()
        state, actions = mlib.b5_decide(state, self._flamed_snap(200.0))
        self.assertEqual(actions, [])
        # Thrust back (transient reading): streak resets, still no stage.
        state, actions = mlib.b5_decide(state, self._flamed_snap(
            201.0, available_thrust=215_000.0))
        self.assertEqual(actions, [])
        self.assertEqual(state.flameout_streak, 0)
        self.assertEqual(state.flameout_stages_done, 0)

    def test_nan_available_thrust_or_throttle_fails_closed(self):
        state = self._burning_state()
        for _ in range(4):
            state, actions = mlib.b5_decide(state, self._flamed_snap(
                200.0, available_thrust=float("nan")))
            self.assertEqual(actions, [])
        self.assertEqual(state.flameout_stages_done, 0)
        state = self._burning_state()
        for _ in range(4):
            state, actions = mlib.b5_decide(state, self._flamed_snap(
                200.0, throttle=float("nan")))
            self.assertEqual(actions, [])
        self.assertEqual(state.flameout_stages_done, 0)

    def test_zero_throttle_never_stages(self):
        # TRANSFER-BURN autowarp coast: the executor holds throttle 0 between
        # the handoff and the burn -- available_thrust 0 there must not pop.
        state = _b5_state(mlib.B5_TRANSFER_BURN, planned_node_count=1)
        for ut in (10.0, 11.0, 12.0):
            state, actions = mlib.b5_decide(state, snap(
                ut=ut, body="Kerbin", node_count=1, apoapsis=84_000.0,
                periapsis=79_000.0, throttle=0.0, available_thrust=0.0))
            self.assertEqual(actions, [])
        self.assertEqual(state.flameout_stages_done, 0)

    def test_stage_budget_is_bounded(self):
        state = self._burning_state(
            flameout_stages_done=mlib.MAX_FLAMEOUT_STAGES)
        for ut in (200.0, 201.0, 202.0, 203.0):
            state, actions = mlib.b5_decide(state, self._flamed_snap(ut))
            self.assertEqual(actions, [])
        self.assertEqual(state.flameout_stages_done, mlib.MAX_FLAMEOUT_STAGES)
        # The no-progress give-up still owns the outcome past the budget.
        state, _ = mlib.b5_decide(state, self._flamed_snap(
            100.0 + B5_PARAMS.burn_stagnant_seconds))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)

    def test_transfer_burn_flameout_with_collapsed_throttle_stages(self):
        # Finding 17 (B7 third flight): the MechJeb executor COLLAPSES the
        # throttle to zero when the engine dies mid-burn (ejection flamed
        # out at 476.9 of 797.6 m/s remaining, thr readback 0.000), so the
        # commanded-throttle evidence is blind under it. A burn that
        # demonstrably ran (orbit changed since entry) with the node still
        # pending + zero available thrust stages anyway.
        state = _b5_state(mlib.B5_TRANSFER_BURN, planned_node_count=1,
                          burn_entry_ap=778_000.0, burn_entry_pe=560_000.0)
        state, actions = mlib.b5_decide(state, snap(
            ut=10.0, body="Kerbin", node_count=1, node_dv=476.9,
            apoapsis=2_541_000.0, periapsis=562_000.0,
            throttle=0.0, available_thrust=0.0))
        self.assertEqual(actions, [])
        state, actions = mlib.b5_decide(state, snap(
            ut=11.0, body="Kerbin", node_count=1, node_dv=476.9,
            apoapsis=2_541_000.0, periapsis=562_000.0,
            throttle=0.0, available_thrust=0.0))
        self.assertEqual(actions, [Action(mlib.ACTION_ACTIVATE_STAGE)])
        self.assertEqual(state.flameout_stages_done, 1)

    def test_transfer_burn_preburn_zero_thrust_never_stages(self):
        # Pre-burn (orbit UNCHANGED since entry): zero available thrust with
        # a collapsed throttle must not pop -- no burn evidence exists.
        state = _b5_state(mlib.B5_TRANSFER_BURN, planned_node_count=1,
                          burn_entry_ap=778_000.0, burn_entry_pe=560_000.0)
        for ut in (10.0, 11.0, 12.0, 13.0):
            state, actions = mlib.b5_decide(state, snap(
                ut=ut, body="Kerbin", node_count=1, node_dv=797.6,
                apoapsis=778_000.0, periapsis=560_000.0,
                throttle=0.0, available_thrust=0.0))
            self.assertEqual(actions, [])
        self.assertEqual(state.flameout_stages_done, 0)

    def test_transfer_burn_consumed_node_never_stages_mid_burn_path(self):
        # Node consumed (count fell below the handoff): the mid-burn
        # evidence is gone; a zero-thrust frame must not pop.
        state = _b5_state(mlib.B5_TRANSFER_BURN, planned_node_count=1,
                          burn_entry_ap=778_000.0, burn_entry_pe=560_000.0)
        for ut in (10.0, 11.0, 12.0):
            state, actions = mlib.b5_decide(state, snap(
                ut=ut, body="Kerbin", node_count=0,
                apoapsis=2_541_000.0, periapsis=562_000.0,
                throttle=0.0, available_thrust=0.0))
            self.assertNotIn(Action(mlib.ACTION_ACTIVATE_STAGE), actions)
        self.assertEqual(state.flameout_stages_done, 0)

    def test_transfer_burn_flameout_stages_under_executor_throttle(self):
        # The MechJeb executor holds the throttle but never stages: a dry
        # stage mid-TLI pops here too.
        state = _b5_state(mlib.B5_TRANSFER_BURN, planned_node_count=1)
        state, actions = mlib.b5_decide(state, snap(
            ut=10.0, body="Kerbin", node_count=1, apoapsis=2_000_000.0,
            periapsis=79_000.0, throttle=1.0, available_thrust=0.0))
        self.assertEqual(actions, [])
        state, actions = mlib.b5_decide(state, snap(
            ut=11.0, body="Kerbin", node_count=1, apoapsis=2_000_000.0,
            periapsis=79_000.0, throttle=1.0, available_thrust=0.0))
        self.assertEqual(actions, [Action(mlib.ACTION_ACTIVATE_STAGE)])
        self.assertEqual(state.flameout_stages_done, 1)

    def test_stale_streak_is_reset_on_burn_entry(self):
        # Delta-review A2: a streak of 1 left behind by a prior burn's exit
        # frame must not weaken the next burn's debounce to a single frame.
        state = _b5_state(mlib.B5_PLAN_CORRECTION, last_plan_ut=0.0,
                          flameout_streak=1)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, body="Kerbin",
                                              node_count=1))
        self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN)
        self.assertEqual(state.flameout_streak, 0)

    def test_exit_frame_never_consumes_a_stage_slot(self):
        # Delta-review A1: the pop debounce completing on the same frame the
        # cut threshold is crossed must exit WITHOUT burning a budget slot.
        state = self._burning_state(flameout_streak=1)
        state, actions = mlib.b5_decide(state, self._flamed_snap(
            200.0, node_dv=1.5))  # dv <= cut: exit wins
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(state.flameout_stages_done, 0)
        self.assertNotIn(Action(mlib.ACTION_ACTIVATE_STAGE), actions)

    def test_flameout_fields_ride_machine_state_and_diff(self):
        before = self._burning_state()
        after = before.__class__(**{**before.__dict__,
                                    "flameout_stages_done": 1})
        line = mlib.format_machine_state(after, 100.0)
        self.assertIn("flameoutStages=1", line)
        changes = mlib.diff_machine_state(before, after)
        self.assertTrue(any("flameoutStages 0->1" in c for c in changes))


class B5ArrivalRecorrectTests(unittest.TestCase):
    """Finding 16 (twenty-third flight): both altitude-triggered rounds
    executed to <1 m/s residual and the arrival was STILL pe -31.8 km. Once
    the altitude rounds are exhausted, a debounced sub-floor PREDICTED
    arrival periapsis (patched-conic next_orbit at the target body) grants a
    bounded extra PLAN-CORRECTION round while enough coast remains; every
    term fails closed."""

    def _coast_state(self, **overrides):
        # Both altitude rounds consumed (B5_PARAMS default triggers = [0, 6M]).
        overrides.setdefault("correction_rounds_done", 2)
        return _b5_state(mlib.B5_COAST_TO_TARGET, **overrides)

    def _bad_snap(self, ut, **kw):
        kw.setdefault("body", "Kerbin")
        kw.setdefault("altitude", 8_000_000.0)
        kw.setdefault("next_body", "Mun")
        kw.setdefault("next_pe", -30_000.0)
        # Inside the high-precision window (twenty-fourth flight: far-out
        # extras moved the arrival only ~2-4 km each and were wasted).
        kw.setdefault("time_to_soi", 3_000.0)
        return snap(ut=ut, **kw)

    def test_sustained_sub_floor_arrival_grants_extra_round(self):
        state = self._coast_state()
        for i in range(mlib.ARRIVAL_BAD_DEBOUNCE_FRAMES - 1):
            state, actions = mlib.b5_decide(state, self._bad_snap(10.0 + i))
            self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(state.arrival_bad_streak,
                         mlib.ARRIVAL_BAD_DEBOUNCE_FRAMES - 1)
        state, actions = mlib.b5_decide(state, self._bad_snap(20.0))
        self.assertEqual(state.phase, mlib.B5_PLAN_CORRECTION)
        self.assertEqual(state.extra_rounds_done, 1)
        self.assertEqual(state.arrival_bad_streak, 0)
        self.assertEqual(state.plan_attempts, 1)
        self.assertIn(Action(mlib.ACTION_MJ_PLAN_COURSE_CORRECT,
                             B5_PARAMS.course_correct_periapsis,
                             limit=B5_PARAMS.max_correction_dv), actions)

    def test_fail_closed_terms_never_fire(self):
        cases = (
            dict(next_body="Sun"),                    # wrong arrival body
            dict(next_body=""),                       # no reading
            dict(next_pe=float("nan")),               # unreadable pe
            dict(next_pe=61_000.0),                   # healthy arrival
            dict(time_to_soi=float("nan")),           # unknown crossing
            dict(time_to_soi=300.0),                  # too close to fly it
            dict(time_to_soi=9_000.0),                # too FAR: hold for the
                                                      # high-precision window
            dict(node_count=1, node_ut=100_000.0,
                 next_pe=-30_000.0),                  # a node is pending
        )
        for kw in cases:
            state = self._coast_state()
            for i in range(mlib.ARRIVAL_BAD_DEBOUNCE_FRAMES + 2):
                state, _ = mlib.b5_decide(state, self._bad_snap(10.0 + i, **kw))
            self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET,
                             "gate fired for %r" % (kw,))
            self.assertEqual(state.extra_rounds_done, 0)

    def test_never_fires_while_altitude_rounds_pending(self):
        # Below the round-2 trigger with round 1 consumed: the altitude
        # machinery owns the next round; the arrival gate must stay quiet.
        state = self._coast_state(correction_rounds_done=1)
        for i in range(mlib.ARRIVAL_BAD_DEBOUNCE_FRAMES + 2):
            state, _ = mlib.b5_decide(state, self._bad_snap(
                10.0 + i, altitude=2_000_000.0))
        self.assertEqual(state.extra_rounds_done, 0)
        self.assertEqual(state.arrival_bad_streak, 0)

    def test_extra_rounds_are_bounded(self):
        state = self._coast_state(
            extra_rounds_done=mlib.MAX_ARRIVAL_EXTRA_ROUNDS)
        for i in range(mlib.ARRIVAL_BAD_DEBOUNCE_FRAMES + 2):
            state, _ = mlib.b5_decide(state, self._bad_snap(10.0 + i))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(state.extra_rounds_done, mlib.MAX_ARRIVAL_EXTRA_ROUNDS)

    def test_healthy_frame_resets_the_streak(self):
        state = self._coast_state()
        state, _ = mlib.b5_decide(state, self._bad_snap(10.0))
        state, _ = mlib.b5_decide(state, self._bad_snap(11.0))
        self.assertEqual(state.arrival_bad_streak, 2)
        state, _ = mlib.b5_decide(state, self._bad_snap(12.0, next_pe=61_000.0))
        self.assertEqual(state.arrival_bad_streak, 0)
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)

    def test_granted_round_flows_into_the_burn_machinery(self):
        # The extra round is a REAL round: node arrives -> CORRECTION-BURN
        # via the standard plan handoff, and its exit bumps rounds to 3.
        state = self._coast_state()
        for i in range(mlib.ARRIVAL_BAD_DEBOUNCE_FRAMES):
            state, _ = mlib.b5_decide(state, self._bad_snap(10.0 + i))
        self.assertEqual(state.phase, mlib.B5_PLAN_CORRECTION)
        state, actions = mlib.b5_decide(state, self._bad_snap(
            20.0, node_count=1, node_dv=12.0))
        self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN)
        self.assertIn(Action(mlib.ACTION_AP_POINT_NODE), actions)


class B5ImpactTerminalTests(unittest.TestCase):
    """Twenty-second live flight: an under-corrected arrival put the flyby on
    a sub-surface periapsis and the mission rode the descent 589 wall-seconds
    at 1x to physical destruction (the certification audit's only 1x-coast
    violation). Sustained impact-bound frames now terminate ASSERT-FAIL
    early; a short transient still only costs 1x polls."""

    def _impact_snap(self, ut, **kw):
        kw.setdefault("body", "Mun")
        kw.setdefault("altitude", 300_000.0)
        kw.setdefault("periapsis", -28_000.0)
        return snap(ut=ut, **kw)

    def test_sustained_impact_bound_terminates_assert_fail(self):
        state = _b5_state(mlib.B5_TARGET_FLYBY)
        for i in range(mlib.IMPACT_TERMINAL_DEBOUNCE_FRAMES - 1):
            state, _ = mlib.b5_decide(state, self._impact_snap(10.0 + i))
            self.assertFalse(state.done)
        self.assertEqual(state.impact_certain_streak,
                         mlib.IMPACT_TERMINAL_DEBOUNCE_FRAMES - 1)
        state, actions = mlib.b5_decide(state, self._impact_snap(20.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("impact certain", state.loss_reason)
        self.assertIn("early terminal", state.loss_reason)
        # No warp was held (the guard zeroed it on frame 1): silent exit.
        self.assertEqual(actions, [])

    def test_terminal_cancels_active_native_warp(self):
        state = _b5_state(mlib.B5_TARGET_FLYBY,
                          impact_certain_streak=mlib.IMPACT_TERMINAL_DEBOUNCE_FRAMES - 1,
                          warp_to_cmd=99_999.0, last_warp_issue_ut=5.0)
        state, actions = mlib.b5_decide(state, self._impact_snap(
            20.0, warping_to=99_999.0, warp_mode="RAILS", warp_rate=1000.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIsNone(state.warp_to_cmd)
        self.assertEqual(actions, [Action(mlib.ACTION_CANCEL_WARP)])

    def test_transient_impact_reading_resets_the_streak(self):
        state = _b5_state(mlib.B5_TARGET_FLYBY)
        state, _ = mlib.b5_decide(state, self._impact_snap(10.0))
        state, _ = mlib.b5_decide(state, self._impact_snap(11.0))
        self.assertEqual(state.impact_certain_streak, 2)
        # One healthy frame (positive periapsis) resets the countdown.
        state, _ = mlib.b5_decide(state, self._impact_snap(
            12.0, periapsis=61_000.0))
        self.assertEqual(state.impact_certain_streak, 0)
        self.assertFalse(state.done)
        # Streak re-earns from zero.
        state, _ = mlib.b5_decide(state, self._impact_snap(13.0))
        self.assertEqual(state.impact_certain_streak, 1)
        self.assertFalse(state.done)

    def test_high_altitude_impact_periapsis_never_counts(self):
        # Above the guard altitude the outcome is NOT decided (corrections /
        # SOI exit may still change it): no streak, no terminal.
        state = _b5_state(mlib.B5_TARGET_FLYBY)
        for i in range(mlib.IMPACT_TERMINAL_DEBOUNCE_FRAMES + 2):
            state, _ = mlib.b5_decide(state, self._impact_snap(
                10.0 + i, altitude=800_000.0))
            self.assertFalse(state.done)
        self.assertEqual(state.impact_certain_streak, 0)


# B7 interplanetary fixture (design docs/dev/design-autotest-b7-duna.md 5.8):
# the shared B5 machine with the five B7 params ON, the 700 km park, the Duna
# target, and the spec-shaped budgets (the ejection-window autowarp spans up
# to ~1 synodic ~= 20M game s; the heliocentric coast ~7M game s).
B7_PARAMS = mlib.B5Params(**{
    **B5_PARAMS.__dict__,
    "target_apoapsis": 700_000.0,
    "target_periapsis": 700_000.0,
    "apo_error": 15_000.0,
    "peri_error": 15_000.0,
    "target_body": "Duna",
    "transfer_min_apoapsis": 0.0,
    "course_correct_periapsis": 50_000.0,
    "max_correction_dv": 200.0,
    "correction_trigger_alts": (),
    "correction_trigger_time_to_soi": (20_000_000.0, 500_000.0),
    "via_bodies": ("Sun",),
    "return_body": "Sun",
    "interplanetary_transfer": True,
    "ejection_ecc_floor": 1.05,
    "transfer_burn_timeout": 25_000_000.0,
    "coast_timeout": 12_000_000.0,
    "flyby_timeout": 500_000.0,
    "coast_warp_factor": 7,
    "target_periapsis_floor": 15_000.0,
})


def _b7_state(phase, **overrides):
    """A B5State carrying the B7 params, pinned in ``phase`` with
    phase_entry_ut=0 (mirror of ``_b5_state``)."""
    base = mlib.b5_initial_state(B7_PARAMS)
    fields = {**base.__dict__, "phase": phase, "phase_entry_ut": 0.0}
    fields.update(overrides)
    return base.__class__(**fields)


class B7InterplanetaryTests(unittest.TestCase):
    """Guards the B7 interplanetary extensions of the shared B5 machine
    (design section 5.8, adapted to the native-warp architecture): the
    param-selected interplanetary plan action, the hyperbolic ejection
    burn-done gate, via-body coast legality + warp, the time-to-SOI
    correction triggers with the native-first trigger approach, the
    return-body flyby terminal, the exit-body assertion report, a full B7
    happy-path walk, and the defaults-preserve-B5 contract."""

    def test_rails_frames_do_not_consume_the_nostart_budget(self):
        # Finding 19 (fifth flight): a round granted from a 100,000x coast
        # enters CORRECTION-BURN mid-ramp-down and the GAME-time no-start
        # budget evaporated in two polls -- both rounds consumed with the
        # plan unburned and apErr frozen. Rails frames must re-anchor the
        # clock; it counts only from the first non-rails frame.
        state = _b7_state(mlib.B5_CORRECTION_BURN, planned_node_count=1)
        # Two rails ramp-down polls spanning 40,000 game-s: NO give-up.
        state, _ = mlib.b5_decide(state, snap(
            ut=10_000.0, body="Sun", node_count=1, node_dv=108.7,
            warp_mode="RAILS", warp_rate=100_000.0))
        self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN)
        state, _ = mlib.b5_decide(state, snap(
            ut=50_000.0, body="Sun", node_count=1, node_dv=108.7,
            warp_mode="RAILS", warp_rate=48_000.0))
        self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN)
        self.assertEqual(state.corr_nostart_anchor_ut, 50_000.0)
        # 19b: the decay TAIL reads mode PHYSICS at >4x (KSP flips
        # TimeWarp.Mode to LOW immediately while CurrentRate still decays
        # from 100,000) -- high-RATE frames re-anchor regardless of label.
        state, _ = mlib.b5_decide(state, snap(
            ut=55_000.0, body="Sun", node_count=1, node_dv=108.7,
            warp_mode="PHYSICS", warp_rate=5.32))
        self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN)
        self.assertEqual(state.corr_nostart_anchor_ut, 55_000.0)
        # Ramp done: genuine flip frames (<= 4x) COUNT. Inside the budget
        # stays; past it gives the round up (bounded).
        state, _ = mlib.b5_decide(state, snap(
            ut=55_100.0, body="Sun", node_count=1, node_dv=108.7,
            warp_mode="PHYSICS", warp_rate=2.0))
        self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN)
        state, _ = mlib.b5_decide(state, snap(
            ut=55_000.0 + B7_PARAMS.burn_nostart_seconds + 1.0,
            body="Sun", node_count=1, node_dv=108.7,
            warp_mode="PHYSICS", warp_rate=2.0))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(state.correction_rounds_done, 1)

    def test_native_warp_retarget_is_asymmetric(self):
        # B7 review MINOR-4: a LATER fresh target within 2% of the remaining
        # span holds (proportional SOI-estimate jitter must not churn the
        # warp socket), while an EARLIER shift beyond the 120 s floor still
        # retargets promptly (a stale later target would carry the warp past
        # the boundary at speed).
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2)
        state, actions = mlib.b5_decide(state, snap(
            ut=10.0, body="Kerbin", altitude=8_000_000.0,
            time_to_soi=200_000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_WARP_TO_UT, 199_980.0)])
        # LATER by 460 s on a ~194k span (2% = ~3,880): HOLD.
        state, actions = mlib.b5_decide(state, snap(
            ut=6_000.0, body="Kerbin", altitude=9_000_000.0,
            time_to_soi=194_470.0, warping_to=199_980.0,
            warp_mode="RAILS", warp_rate=10_000.0))
        self.assertEqual(actions, [])
        # LATER beyond 2%: re-issue.
        state, actions = mlib.b5_decide(state, snap(
            ut=6_010.0, body="Kerbin", altitude=9_000_000.0,
            time_to_soi=198_470.0, warping_to=199_980.0,
            warp_mode="RAILS", warp_rate=10_000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_WARP_TO_UT, 204_450.0)])

    def test_no_encounter_coast_fires_the_round_early(self):
        # Finding 18 (fourth flight): the phase-angle ejection produced NO
        # Duna encounter -- tts NaN across the whole heliocentric coast --
        # so the time triggers never fired and the coast flaked past Duna's
        # orbit. A debounced encounter-less time-mode coast over a via body
        # now fires the pending round early so the course-correct plan can
        # CREATE the encounter.
        state = _b7_state(mlib.B5_COAST_TO_TARGET)
        for i in range(mlib.NO_ENCOUNTER_DEBOUNCE_FRAMES - 1):
            state, _ = mlib.b5_decide(state, snap(
                ut=10.0 + i, body="Sun", altitude=13_500_000_000.0))
            self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(state.no_encounter_streak,
                         mlib.NO_ENCOUNTER_DEBOUNCE_FRAMES - 1)
        state, actions = mlib.b5_decide(state, snap(
            ut=20.0, body="Sun", altitude=13_500_000_000.0))
        self.assertEqual(state.phase, mlib.B5_PLAN_CORRECTION)
        self.assertEqual(state.no_encounter_streak, 0)
        self.assertIn(Action(mlib.ACTION_MJ_PLAN_COURSE_CORRECT,
                             B7_PARAMS.course_correct_periapsis,
                             limit=B7_PARAMS.max_correction_dv), actions)

    def test_no_encounter_gate_fail_closed_terms(self):
        cases = (
            dict(time_to_soi=25_000_000.0),  # encounter EXISTS (above the round-0
                                             # threshold): the time trigger owns
                                             # the eventual fire, not this gate
            dict(body="Kerbin"),             # home SOI escape: not a via body
            dict(node_count=1,
                 node_ut=100_000.0),         # a node is pending
        )
        for kw in cases:
            state = _b7_state(mlib.B5_COAST_TO_TARGET)
            fired = False
            for i in range(mlib.NO_ENCOUNTER_DEBOUNCE_FRAMES + 2):
                s = dict(ut=10.0 + i, body="Sun", altitude=13_500_000_000.0)
                s.update(kw)
                state, _ = mlib.b5_decide(state, snap(**s))
                fired = fired or state.phase == mlib.B5_PLAN_CORRECTION
            self.assertFalse(fired, "gate fired for %r" % (kw,))
            self.assertEqual(state.no_encounter_streak, 0)
        # Rounds exhausted: never fires (bounded).
        state = _b7_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2)
        for i in range(mlib.NO_ENCOUNTER_DEBOUNCE_FRAMES + 2):
            state, _ = mlib.b5_decide(state, snap(
                ut=10.0 + i, body="Sun", altitude=13_500_000_000.0))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)

    def test_no_encounter_gate_is_time_mode_only(self):
        # B5/B6 (altitude mode): a NaN-tts home coast must never fire it.
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=1)
        for i in range(mlib.NO_ENCOUNTER_DEBOUNCE_FRAMES + 2):
            state, _ = mlib.b5_decide(state, snap(
                ut=10.0 + i, body="Kerbin", altitude=2_000_000.0))
        self.assertEqual(state.no_encounter_streak, 0)
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)

    def test_orbit_emits_interplanetary_plan(self):
        # B7: ORBIT plans via OperationInterplanetaryTransfer...
        state = _b7_state(mlib.B5_ORBIT)
        state, actions = mlib.b5_decide(state, snap(ut=10.0, body="Kerbin"))
        self.assertEqual(state.phase, mlib.B5_PLAN_TRANSFER)
        self.assertEqual(actions, [
            Action(mlib.ACTION_SET_TARGET_BODY, text="Duna"),
            Action(mlib.ACTION_MJ_PLAN_INTERPLANETARY_TRANSFER)])
        # ...and the bounded cadence RE-plans with the same interplanetary
        # action (plus the PLAN rails hold on the first cadence frame).
        state, actions = mlib.b5_decide(state, snap(ut=45.0, body="Kerbin",
                                                    altitude=700_000.0))
        self.assertEqual(actions, [
            Action(mlib.ACTION_SET_RAILS_WARP, 2.0),
            Action(mlib.ACTION_MJ_PLAN_INTERPLANETARY_TRANSFER)])
        # B5 params still emit the moon Hohmann plan, never the interplanetary.
        b5s = _b5_state(mlib.B5_ORBIT)
        _, b5a = mlib.b5_decide(b5s, snap(ut=10.0, body="Kerbin"))
        self.assertIn(Action(mlib.ACTION_MJ_PLAN_TRANSFER), b5a)
        self.assertNotIn(Action(mlib.ACTION_MJ_PLAN_INTERPLANETARY_TRANSFER), b5a)

    def test_hyperbolic_burn_done_gate(self):
        # ecc >= floor in home SOI (node consumed): exit to COAST -- the
        # escape drove the home-frame apoapsis negative, which the old
        # apoapsis floor could never certify.
        state = _b7_state(mlib.B5_TRANSFER_BURN, planned_node_count=1)
        state, _ = mlib.b5_decide(state, snap(
            ut=10.0, body="Kerbin", node_count=0, eccentricity=1.2,
            apoapsis=-40_000_000.0, periapsis=695_000.0))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        # Sub-hyperbolic ecc: stay (the ejection has not escaped yet).
        state = _b7_state(mlib.B5_TRANSFER_BURN, planned_node_count=1)
        state, _ = mlib.b5_decide(state, snap(
            ut=10.0, body="Kerbin", node_count=0, eccentricity=0.9,
            apoapsis=80_000.0))
        self.assertEqual(state.phase, mlib.B5_TRANSFER_BURN)
        # Already left home SOI (body is a via body): exit regardless of the
        # heliocentric-frame ecc (< 1, which would falsely fail the ecc leg).
        state = _b7_state(mlib.B5_TRANSFER_BURN, planned_node_count=1)
        state, _ = mlib.b5_decide(state, snap(
            ut=10.0, body="Sun", node_count=0, eccentricity=0.2))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        # NaN ecc in home SOI fails CLOSED: never an exit on no evidence.
        state = _b7_state(mlib.B5_TRANSFER_BURN, planned_node_count=1)
        state, _ = mlib.b5_decide(state, snap(
            ut=10.0, body="Kerbin", node_count=0,
            eccentricity=float("nan")))
        self.assertEqual(state.phase, mlib.B5_TRANSFER_BURN)
        # B5 params (ecc floor 0): the apoapsis floor still owns the exit --
        # a hyperbolic ecc reading alone must NOT exit under the floor...
        state = _b5_state(mlib.B5_TRANSFER_BURN, planned_node_count=1)
        state, _ = mlib.b5_decide(state, snap(
            ut=10.0, body="Kerbin", node_count=0, eccentricity=1.5,
            apoapsis=90_000.0))
        self.assertEqual(state.phase, mlib.B5_TRANSFER_BURN)
        # ...and the floor alone still does.
        state, _ = mlib.b5_decide(state, snap(
            ut=20.0, body="Kerbin", node_count=0, eccentricity=0.0,
            apoapsis=11_000_000.0))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)

    def test_via_body_is_not_ejection(self):
        # body="Sun" (a via body) stays in the coast: a legal intermediate SOI.
        state = _b7_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, body="Sun",
                                              altitude=13_000_000_000.0))
        self.assertFalse(state.done)
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        # A truly foreign body still ASSERT-FAILs.
        state = _b7_state(mlib.B5_COAST_TO_TARGET)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, body="Eve"))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("left home SOI", state.loss_reason)
        self.assertIn("Eve", state.loss_reason)

    def test_coast_warps_over_via_body(self):
        # Heliocentric coast (rounds spent, no encounter): the held factor-7
        # coast flows -- the Sun legality row (factor 7 >= 65,400 km) must
        # NOT clamp a distant heliocentric craft down.
        state = _b7_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2)
        state, actions = mlib.b5_decide(state, snap(
            ut=10.0, body="Sun", altitude=13_000_000_000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 7.0)])
        # Close to the Sun the same row DOES clamp (30,000 km legalizes
        # exactly factor 5) -- the table is live, not a fail-open bypass.
        state = _b7_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2)
        state, actions = mlib.b5_decide(state, snap(
            ut=10.0, body="Sun", altitude=30_000_000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 5.0)])
        # body="" still HOLDS with no warp change (blank dwell counted).
        state = _b7_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2)
        state, actions = mlib.b5_decide(state, snap(ut=10.0, body=""))
        self.assertEqual(actions, [])
        self.assertEqual(state.body_blank_count, 1)

    def test_time_to_soi_correction_trigger(self):
        # Round 0 (threshold 20M) fires on the first heliocentric frame with
        # an encounter (tof ~7M is already below it).
        state = _b7_state(mlib.B5_COAST_TO_TARGET)
        state, actions = mlib.b5_decide(state, snap(
            ut=10.0, body="Sun", altitude=13_000_000_000.0,
            time_to_soi=6_000_000.0))
        self.assertEqual(state.phase, mlib.B5_PLAN_CORRECTION)
        self.assertEqual(actions[-1], Action(mlib.ACTION_MJ_PLAN_COURSE_CORRECT,
                                             50_000.0, limit=200.0))
        # The home-SOI escape: a small time_to_soi there is the KERBIN SOI
        # edge, never a correction trigger -- the coast natively warps to the
        # exit instead (soi_lead short of the boundary).
        state = _b7_state(mlib.B5_COAST_TO_TARGET)
        state, actions = mlib.b5_decide(state, snap(
            ut=10.0, body="Kerbin", altitude=1_000_000.0,
            time_to_soi=50_000.0))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(actions, [Action(mlib.ACTION_WARP_TO_UT, 49_980.0)])
        # Round 1 (threshold 500k) does NOT fire while tts is above it...
        state = _b7_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=1)
        state, _ = mlib.b5_decide(state, snap(
            ut=10.0, body="Sun", altitude=13_000_000_000.0,
            time_to_soi=6_000_000.0))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        # ...and fires once tts falls at/below it.
        state = _b7_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=1)
        state, _ = mlib.b5_decide(state, snap(
            ut=10.0, body="Sun", altitude=13_000_000_000.0,
            time_to_soi=400_000.0))
        self.assertEqual(state.phase, mlib.B5_PLAN_CORRECTION)
        # NaN tts (no encounter) NEVER triggers -- fail closed; the doomed
        # OperationCourseCorrection (which needs an encounter) is never asked.
        state = _b7_state(mlib.B5_COAST_TO_TARGET)
        state, _ = mlib.b5_decide(state, snap(
            ut=10.0, body="Sun", altitude=13_000_000_000.0,
            time_to_soi=float("nan")))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(state.correction_rounds_done, 0)

    def test_time_mode_trigger_approach_native_then_stair(self):
        # FAR from the trigger: ONE native warp straight to the trigger UT
        # (time_to_soi falls 1:1 with UT, so trigger UT = now + tts -
        # threshold). The target IS the trigger instant -- arrival is
        # followed by a poll that fires the round, never a warp PAST it.
        state = _b7_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=1)
        state, actions = mlib.b5_decide(state, snap(
            ut=1_000.0, body="Sun", altitude=13_000_000_000.0,
            time_to_soi=2_000_000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_WARP_TO_UT, 1_501_000.0)])
        self.assertEqual(state.warp_to_cmd, 1_501_000.0)
        self.assertEqual(state.warp_cmd, 0)
        # Arrival poll: tts is now at the threshold -> the round fires (the
        # trigger prelude cancels the completed/expected native warp).
        state, actions = mlib.b5_decide(state, snap(
            ut=1_501_000.0, body="Sun", altitude=13_000_000_000.0,
            time_to_soi=499_999.0))
        self.assertEqual(state.phase, mlib.B5_PLAN_CORRECTION)
        self.assertEqual(actions[0], Action(mlib.ACTION_CANCEL_WARP))
        # NEAR the trigger (inside soi_lead): the rails time stair floored at
        # factor 2 (the altitude mode's no-1x floor -- a trigger is a
        # refinement point, not a wall).
        fresh = _b7_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=1)
        fresh, actions = mlib.b5_decide(fresh, snap(
            ut=10.0, body="Sun", altitude=13_000_000_000.0,
            time_to_soi=500_020.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 2.0)])
        self.assertIsNone(fresh.warp_to_cmd)
        # NaN tts fails closed: no native warp to a bogus target -- the held
        # coast factor flows instead (the no-encounter fallback).
        fresh = _b7_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=1)
        fresh, actions = mlib.b5_decide(fresh, snap(
            ut=10.0, body="Sun", altitude=13_000_000_000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 7.0)])
        self.assertIsNone(fresh.warp_to_cmd)

    def test_flyby_returns_to_exit_body(self):
        # body == return_body (Sun) after the flyby: the RETURN terminal.
        state = _b7_state(mlib.B5_TARGET_FLYBY, warp_cmd=5)
        state, actions = mlib.b5_decide(state, snap(
            ut=10.0, body="Sun", altitude=13_000_000_000.0))
        self.assertTrue(state.done)
        self.assertEqual(state.phase, mlib.B5_RETURN)
        self.assertIsNone(state.verdict)
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 0.0)])
        # body == Kerbin (home, but NOT the exit) is off-course for B7.
        state = _b7_state(mlib.B5_TARGET_FLYBY)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, body="Kerbin"))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("ejected", state.loss_reason)
        # B5 params: the free-return into Kerbin SOI still RETURNs.
        state = _b5_state(mlib.B5_TARGET_FLYBY)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, body="Kerbin",
                                              altitude=3_000_000.0))
        self.assertEqual(state.phase, mlib.B5_RETURN)

    def test_returned_assertion_reports_exit_body(self):
        phases = (mlib.B5_ORBIT, mlib.B5_TARGET_FLYBY, mlib.B5_RETURN)
        outs = mlib.evaluate_b5_assertions(
            [], B7_PARAMS, phases_reached=phases, min_target_altitude=60_000.0)
        by_name = {o.name: o for o in outs}
        # Name kept (schema stability); value + detail carry the EXIT body.
        self.assertEqual(by_name["returnedToHome"].value, "Sun")
        self.assertEqual(by_name["returnedToHome"].detail["returnBody"], "Sun")
        self.assertTrue(by_name["returnedToHome"].met)
        b5 = {o.name: o for o in mlib.evaluate_b5_assertions(
            [], B5_PARAMS, phases_reached=phases, min_target_altitude=60_000.0)}
        self.assertEqual(b5["returnedToHome"].value, "Kerbin")
        self.assertEqual(b5["returnedToHome"].detail["returnBody"], "Kerbin")

    def test_full_happy_path_walk_b7(self):
        state = mlib.b5_initial_state(B7_PARAMS)
        frames = [
            snap(ut=0.0, body="Kerbin"),                                 # 0 PRELAUNCH->MJ-ASCENT
            snap(ut=300.0, apoapsis=690_000.0, mj_ascent_complete=True,
                 body="Kerbin"),                                         # 1 ->CIRCULARIZE
            snap(ut=400.0, apoapsis=700_000.0, periapsis=690_000.0,
                 body="Kerbin"),                                         # 2 ->ORBIT
            snap(ut=401.0, apoapsis=700_000.0, periapsis=690_000.0,
                 body="Kerbin"),                                         # 3 ORBIT->PLAN (target+interplanetary plan)
            snap(ut=405.0, apoapsis=700_000.0, periapsis=690_000.0,
                 body="Kerbin", node_count=1),                           # 4 node -> TRANSFER-BURN (execute)
            snap(ut=10_000_000.0, apoapsis=705_000.0, periapsis=690_000.0,
                 body="Kerbin", node_count=1),                           # 5 window autowarp (executor owns it)
            snap(ut=10_000_600.0, apoapsis=-40_000_000.0,
                 periapsis=695_000.0, eccentricity=1.4,
                 altitude=800_000.0, body="Kerbin", node_count=0),       # 6 hyperbolic -> COAST
            snap(ut=10_000_700.0, eccentricity=1.4, altitude=1_200_000.0,
                 body="Kerbin", time_to_soi=50_000.0),                   # 7 escape leg: native warp to Kerbin SOI exit
            snap(ut=10_060_000.0, body="Sun",
                 altitude=13_000_000_000.0, time_to_soi=7_000_000.0),    # 8 helio + encounter: round 0 (20M) fires
            snap(ut=10_060_010.0, body="Sun",
                 altitude=13_000_000_100.0, node_count=1),               # 9 node -> CORRECTION-BURN (AP point)
            snap(ut=10_060_020.0, body="Sun", altitude=13_000_000_200.0,
                 node_count=1, node_dv=80.0, ap_error=1.5),              # 10 settling (streak 1) -> flip phys warp
            snap(ut=10_060_040.0, body="Sun", altitude=13_000_000_300.0,
                 node_count=1, node_dv=80.0, ap_error=1.2,
                 warp_mode="PHYSICS", warp_rate=2.0),                    # 11 settled + streak 2 -> drop phys warp
            snap(ut=10_060_042.0, body="Sun", altitude=13_000_000_400.0,
                 node_count=1, node_dv=80.0, ap_error=1.1),              # 12 warp NONE -> throttle
            snap(ut=10_060_060.0, body="Sun", altitude=13_000_000_500.0,
                 node_count=1, node_dv=40.0, ap_error=1.0),              # 13 burning
            snap(ut=10_060_070.0, body="Sun", altitude=13_000_000_600.0,
                 node_count=1, node_dv=1.5, ap_error=1.0),               # 14 dv <= cut -> cut triple, COAST
            snap(ut=10_100_000.0, body="Sun", altitude=13_000_001_000.0,
                 time_to_soi=6_900_000.0, next_body="Duna",
                 next_pe=100_000.0),                                     # 15 round-1 approach: native to the trigger
            snap(ut=16_500_000.0, body="Sun", altitude=13_000_002_000.0,
                 time_to_soi=499_995.0, next_body="Duna",
                 next_pe=100_000.0),                                     # 16 trigger 500k -> round 1
            snap(ut=16_500_010.0, body="Sun", altitude=13_000_003_000.0,
                 node_count=1),                                          # 17 node -> CORRECTION-BURN (AP point)
            snap(ut=16_500_020.0, body="Sun", altitude=13_000_004_000.0,
                 node_count=1, node_dv=10.0, ap_error=1.4),              # 18 settling (streak 1) -> flip phys warp
            snap(ut=16_500_040.0, body="Sun", altitude=13_000_005_000.0,
                 node_count=1, node_dv=10.0, ap_error=1.2,
                 warp_mode="PHYSICS", warp_rate=2.0),                    # 19 settled + streak 2 -> drop phys warp
            snap(ut=16_500_042.0, body="Sun", altitude=13_000_006_000.0,
                 node_count=1, node_dv=10.0, ap_error=1.1),              # 20 warp NONE -> throttle
            snap(ut=16_500_060.0, body="Sun",
                 altitude=13_000_007_000.0, node_count=0),               # 21 node consumed -> cut pair, COAST
            snap(ut=16_600_000.0, body="Sun", altitude=13_000_008_000.0,
                 time_to_soi=380_000.0, next_body="Duna",
                 next_pe=40_000.0),                                      # 22 rounds spent; HEALTHY predicted arrival
                                                                         #    (finding-16 gate stays quiet) -> native to Duna SOI
            snap(ut=17_000_000.0, body="Duna", altitude=40_000_000.0),   # 23 Duna SOI -> TARGET-FLYBY
            snap(ut=17_010_000.0, body="Duna", altitude=20_000_000.0,
                 periapsis=60_000.0),                                    # 24 outer leg: rails stair (no exit estimate)
            snap(ut=17_050_000.0, body="Duna", altitude=60_000.0,
                 periapsis=55_000.0, warp_mode="RAILS",
                 warp_rate=10_000.0),                                    # 25 periapsis area: floor + Duna legality clamp
            snap(ut=17_200_000.0, body="Sun",
                 altitude=13_000_010_000.0),                             # 26 exit SOI (Sun) -> RETURN terminal
        ]
        state, per_frame = drive_b5(state, frames)
        self.assertTrue(state.done)
        self.assertEqual(state.phase, mlib.B5_RETURN)
        self.assertIsNone(state.verdict)
        self.assertIsNone(state.loss_reason)
        self.assertEqual(state.min_target_altitude, 60_000.0)
        self.assertEqual(state.correction_rounds_done, 2)
        # Finding-16 coexistence: the healthy predicted arrival (frame 22,
        # next_pe 40 km >= the 15 km floor) never armed the extra-round gate.
        self.assertEqual(state.extra_rounds_done, 0)
        self.assertEqual(state.arrival_bad_streak, 0)
        self.assertEqual(state.phases_reached,
                         (mlib.B5_PRELAUNCH, mlib.B5_MJ_ASCENT, mlib.B5_CIRCULARIZE,
                          mlib.B5_ORBIT, mlib.B5_PLAN_TRANSFER, mlib.B5_TRANSFER_BURN,
                          mlib.B5_COAST_TO_TARGET,
                          mlib.B5_PLAN_CORRECTION, mlib.B5_CORRECTION_BURN,
                          mlib.B5_COAST_TO_TARGET,
                          mlib.B5_PLAN_CORRECTION, mlib.B5_CORRECTION_BURN,
                          mlib.B5_COAST_TO_TARGET, mlib.B5_TARGET_FLYBY,
                          mlib.B5_RETURN))
        self.assertEqual(per_frame[3], [
            Action(mlib.ACTION_SET_TARGET_BODY, text="Duna"),
            Action(mlib.ACTION_MJ_PLAN_INTERPLANETARY_TRANSFER)])
        self.assertEqual(per_frame[4], [Action(mlib.ACTION_MJ_EXECUTE_NODES)])
        self.assertEqual(per_frame[5], [])   # executor owns the window autowarp
        self.assertEqual(per_frame[6], [])   # hyperbolic exit transition frame
        # Kerbin escape leg: native warp to the home SOI exit minus soi_lead.
        self.assertEqual(per_frame[7],
                         [Action(mlib.ACTION_WARP_TO_UT, 10_050_670.0)])
        # Round 0 entry cancels the (expected-)active native warp in the
        # prelude, then plans the 50 km correction under the 200 m/s cap.
        self.assertEqual(per_frame[8], [
            Action(mlib.ACTION_CANCEL_WARP),
            Action(mlib.ACTION_MJ_PLAN_COURSE_CORRECT, 50_000.0, limit=200.0)])
        self.assertEqual(per_frame[9], [Action(mlib.ACTION_AP_POINT_NODE)])
        self.assertEqual(per_frame[10], [Action(mlib.ACTION_SET_PHYSICS_WARP, 1.0)])
        self.assertEqual(per_frame[11], [Action(mlib.ACTION_SET_PHYSICS_WARP, 0.0)])
        self.assertEqual(per_frame[12], [Action(mlib.ACTION_SET_THROTTLE, 0.25)])
        self.assertEqual(per_frame[13], [])
        self.assertEqual(per_frame[14], [Action(mlib.ACTION_CUT_THROTTLE, 0.0),
                                         Action(mlib.ACTION_AP_DISENGAGE),
                                         Action(mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES)])
        # Round-1 approach: native warp straight to the trigger UT
        # (tts 6.9M - threshold 500k = 6.4M ahead).
        self.assertEqual(per_frame[15],
                         [Action(mlib.ACTION_WARP_TO_UT, 16_500_000.0)])
        self.assertEqual(per_frame[16], [
            Action(mlib.ACTION_CANCEL_WARP),
            Action(mlib.ACTION_MJ_PLAN_COURSE_CORRECT, 50_000.0, limit=200.0)])
        self.assertEqual(per_frame[17], [Action(mlib.ACTION_AP_POINT_NODE)])
        self.assertEqual(per_frame[20], [Action(mlib.ACTION_SET_THROTTLE, 0.25)])
        self.assertEqual(per_frame[21], [Action(mlib.ACTION_CUT_THROTTLE, 0.0),
                                         Action(mlib.ACTION_AP_DISENGAGE)])
        # Post-rounds coast: native warp to the Duna SOI boundary minus lead.
        self.assertEqual(per_frame[22],
                         [Action(mlib.ACTION_WARP_TO_UT, 16_979_970.0)])
        self.assertEqual(per_frame[23], [])  # SOI-entry transition frame
        self.assertEqual(per_frame[24], [Action(mlib.ACTION_SET_RAILS_WARP, 6.0)])
        # Periapsis area: the flyby floor wants 100x but the Duna table only
        # legalizes 50x at 60 km -- command the ACHIEVABLE factor 3.
        self.assertEqual(per_frame[25], [Action(mlib.ACTION_SET_RAILS_WARP, 3.0)])
        self.assertEqual(per_frame[26], [Action(mlib.ACTION_SET_RAILS_WARP, 0.0)])
        # All four assertions met; the flight resolves MISSION-OK.
        outs = mlib.evaluate_b5_assertions(
            [], B7_PARAMS, phases_reached=state.phases_reached,
            min_target_altitude=state.min_target_altitude)
        self.assertTrue(mlib.all_assertions_met(outs))
        verdict, reason = mlib.resolve_flight_verdict(state, outs)
        self.assertEqual(verdict, mlib.MISSION_OK)

    def test_b5_paths_unchanged_with_b7_defaults(self):
        # The five new params default OFF...
        p = mlib.b5_params_from_dict({})
        self.assertEqual(p.via_bodies, ())
        self.assertEqual(p.return_body, "")
        self.assertFalse(p.interplanetary_transfer)
        self.assertEqual(p.ejection_ecc_floor, 0.0)
        self.assertEqual(p.correction_trigger_time_to_soi, ())
        # ...and every helper collapses to the pre-B7 B5 value.
        self.assertEqual(mlib._b5_coast_bodies(B5_PARAMS), ("", "Kerbin"))
        self.assertEqual(mlib._b5_warp_bodies(B5_PARAMS), ("Kerbin",))
        self.assertEqual(mlib._b5_return_body(B5_PARAMS), "Kerbin")
        self.assertEqual(mlib._b5_transfer_plan_action(B5_PARAMS),
                         Action(mlib.ACTION_MJ_PLAN_TRANSFER))
        self.assertEqual(mlib._b5_correction_triggers(B5_PARAMS),
                         B5_PARAMS.correction_trigger_alts)
        # Representative B5 transitions re-run byte-identical:
        # (a) a foreign body (Sun) in the coast is still the ejected terminal;
        state = _b5_state(mlib.B5_COAST_TO_TARGET)
        state, actions = mlib.b5_decide(state, snap(ut=10.0, body="Sun"))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertEqual(actions, [])
        # (b) the altitude trigger still enters PLAN-CORRECTION with the same
        # prelude + plan action;
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=1)
        state, actions = mlib.b5_decide(state, snap(
            ut=20.0, altitude=6_200_000.0, body="Kerbin"))
        self.assertEqual(state.phase, mlib.B5_PLAN_CORRECTION)
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 2.0),
                                   Action(mlib.ACTION_MJ_PLAN_COURSE_CORRECT,
                                          60000.0, limit=150.0)])
        # (c) TRANSFER-BURN still holds under the apoapsis floor.
        state = _b5_state(mlib.B5_TRANSFER_BURN)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, apoapsis=90_000.0,
                                              body="Kerbin", node_count=0))
        self.assertEqual(state.phase, mlib.B5_TRANSFER_BURN)


# ===========================================================================
# FORGE (fixture-forge) machine + assertions.
# ===========================================================================


FORGE_PARAMS = mlib.ForgeParams(
    craft_name="Kerbal X",
    launch_site="LaunchPad",
    launch_timeout=120.0,
    settle_debounce=3,
)


def drive_forge(state, frames):
    per_frame = []
    for f in frames:
        state, actions = mlib.forge_decide(state, f)
        per_frame.append(actions)
    return state, per_frame


class ForgeMachineTests(unittest.TestCase):
    """Guards the FIXTURE-FORGE machine: launch the craft, settle PRELAUNCH, done
    MISSION-OK. A premature done or a vessel_lost false-terminal during the reload
    would forge no fixture or red a good stamp."""

    def test_prelaunch_emits_launch_vessel(self):
        state = mlib.forge_initial_state(FORGE_PARAMS)
        new, actions = mlib.forge_decide(state, snap(ut=0.0))
        self.assertEqual(new.phase, mlib.FORGE_LAUNCH)
        self.assertEqual(actions, [Action(mlib.ACTION_LAUNCH_VESSEL,
                                           text="Kerbal X",
                                           launch_site="LaunchPad", crew=None)])

    def test_full_happy_path_settles_prelaunch(self):
        state = mlib.forge_initial_state(FORGE_PARAMS)
        frames = [
            snap(ut=0.0),                                   # PRELAUNCH->LAUNCH
            snap(ut=5.0, situation="PRE_LAUNCH"),           # settle 1
            snap(ut=10.0, situation="PRE_LAUNCH"),          # settle 2
            snap(ut=15.0, situation="PRE_LAUNCH"),          # settle 3 -> SETTLED (done)
        ]
        state, _ = drive_forge(state, frames)
        self.assertTrue(state.done)
        self.assertEqual(state.phase, mlib.FORGE_SETTLED)
        self.assertIsNone(state.verdict)
        self.assertEqual(state.phases_reached,
                         (mlib.FORGE_PRELAUNCH, mlib.FORGE_LAUNCH, mlib.FORGE_SETTLED))

    def test_settle_debounce_resets_on_non_settled_frame(self):
        # A transient non-settle frame mid-reload resets the streak (no premature done).
        state = mlib.forge_initial_state(FORGE_PARAMS)
        state, _ = mlib.forge_decide(state, snap(ut=0.0))
        state, _ = mlib.forge_decide(state, snap(ut=5.0, situation="PRE_LAUNCH"))
        state, _ = mlib.forge_decide(state, snap(ut=6.0, situation="FLYING"))  # reset
        self.assertEqual(state.settle_streak, 0)
        self.assertEqual(state.phase, mlib.FORGE_LAUNCH)

    def test_vessel_lost_during_launch_is_transient_not_terminal(self):
        # launch_vessel is a scene reload; a vessel_lost snapshot mid-reload must NOT
        # terminate -- the settle debounce + launch budget own the outcome.
        state = mlib.forge_initial_state(FORGE_PARAMS)
        state, _ = mlib.forge_decide(state, snap(ut=0.0))
        state, _ = mlib.forge_decide(state, snap(ut=2.0, vessel_lost=True))
        self.assertFalse(state.done)
        self.assertEqual(state.phase, mlib.FORGE_LAUNCH)
        self.assertEqual(state.settle_streak, 0)

    def test_vessel_lost_before_launch_is_terminal(self):
        state = mlib.forge_initial_state(FORGE_PARAMS)
        state, _ = mlib.forge_decide(state, snap(ut=0.0, vessel_lost=True))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("vessel-lost", state.loss_reason)

    def test_launch_timeout_flakes(self):
        state = mlib.forge_initial_state(FORGE_PARAMS)
        state, _ = mlib.forge_decide(state, snap(ut=0.0))
        # No settle situation ever; past launch_timeout -> FLAKE naming LAUNCH.
        state, _ = mlib.forge_decide(state, snap(ut=200.0, situation="FLYING"))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(state.flake_phase, mlib.FORGE_LAUNCH)


class ForgeAssertionTests(unittest.TestCase):
    def test_all_assertions_met(self):
        frames = [snap(situation="PRE_LAUNCH")]
        outs = mlib.evaluate_forge_assertions(
            frames, FORGE_PARAMS,
            phases_reached=(mlib.FORGE_PRELAUNCH, mlib.FORGE_LAUNCH, mlib.FORGE_SETTLED))
        self.assertEqual([o.name for o in outs],
                         ["launched", "crewAboard", "settledOnPad"])
        self.assertTrue(all(o.met for o in outs))

    def test_settled_unmet_without_settled_phase(self):
        # Launched but never settled (no FORGE_SETTLED) -> settledOnPad unmet.
        outs = mlib.evaluate_forge_assertions(
            [snap(situation="FLYING")], FORGE_PARAMS,
            phases_reached=(mlib.FORGE_PRELAUNCH, mlib.FORGE_LAUNCH))
        self.assertTrue(outs[0].met)      # launched
        self.assertFalse(outs[2].met)     # settledOnPad

    def test_settled_unmet_with_wrong_final_situation(self):
        # Reached SETTLED but the final frame situation is not a settle situation
        # (fail-closed: the persisted state would not be a clean PRELAUNCH pad).
        outs = mlib.evaluate_forge_assertions(
            [snap(situation="FLYING")], FORGE_PARAMS,
            phases_reached=(mlib.FORGE_PRELAUNCH, mlib.FORGE_LAUNCH, mlib.FORGE_SETTLED))
        self.assertFalse(outs[2].met)

    def test_crew_aboard_auto_met_when_gate_off(self):
        # minCrew=0 (every pre-guard spec): the row is met even though no crew
        # read ever happened (crew_count stays the -1 sentinel).
        outs = mlib.evaluate_forge_assertions(
            [snap(situation="PRE_LAUNCH")], FORGE_PARAMS,
            phases_reached=(mlib.FORGE_PRELAUNCH, mlib.FORGE_LAUNCH, mlib.FORGE_SETTLED))
        crew = outs[1]
        self.assertEqual(crew.name, "crewAboard")
        self.assertTrue(crew.met)
        self.assertIsNone(crew.value)

    def test_crew_aboard_unmet_on_unread_sentinel_with_floor(self):
        # minCrew=1 and no finite post-launch crew read -> UNMET (fail closed):
        # an uncrewed stamp can never read green off the -1 sentinel.
        params = replace(FORGE_PARAMS, min_crew=1)
        outs = mlib.evaluate_forge_assertions(
            [snap(), snap(situation="PRE_LAUNCH")], params,
            phases_reached=(mlib.FORGE_PRELAUNCH, mlib.FORGE_LAUNCH, mlib.FORGE_SETTLED))
        self.assertFalse(outs[1].met)

    def test_crew_aboard_unmet_when_pod_is_empty(self):
        # The original gs1-two-stage-pad stamp: launch_vessel seated nobody, the
        # pad settles fine, crew_count reads a real 0 -> crewAboard UNMET.
        params = replace(FORGE_PARAMS, min_crew=1)
        outs = mlib.evaluate_forge_assertions(
            [snap(), snap(situation="PRE_LAUNCH", crew_count=0)], params,
            phases_reached=(mlib.FORGE_PRELAUNCH, mlib.FORGE_LAUNCH, mlib.FORGE_SETTLED))
        self.assertFalse(outs[1].met)
        self.assertEqual(outs[1].value, 0)

    def test_crew_aboard_met_with_crew_at_floor(self):
        params = replace(FORGE_PARAMS, min_crew=1)
        outs = mlib.evaluate_forge_assertions(
            [snap(), snap(situation="PRE_LAUNCH", crew_count=1)], params,
            phases_reached=(mlib.FORGE_PRELAUNCH, mlib.FORGE_LAUNCH, mlib.FORGE_SETTLED))
        self.assertTrue(outs[1].met)
        self.assertEqual(outs[1].value, 1)

    def test_crew_aboard_ignores_the_boot_base_frame(self):
        # Frame 0 is read BEFORE launch_vessel fires, while the active vessel is
        # still the (crewed) forge base. A finite frame-0 read must never
        # certify the forged craft: with every post-launch read faulted to the
        # -1 sentinel, the row stays UNMET despite the base's crew=3.
        params = replace(FORGE_PARAMS, min_crew=1)
        outs = mlib.evaluate_forge_assertions(
            [snap(crew_count=3),
             snap(situation="PRE_LAUNCH", crew_count=-1),
             snap(situation="PRE_LAUNCH", crew_count=-1)], params,
            phases_reached=(mlib.FORGE_PRELAUNCH, mlib.FORGE_LAUNCH))
        self.assertFalse(outs[1].met)
        self.assertIsNone(outs[1].value)


class ForgeCrewGateMachineTests(unittest.TestCase):
    """Guards the pad-forge minCrew gate (the FORGE-LKO gate, ported): kRPC
    launch_vessel silently seats NOBODY when a requested name is unseatable
    (Jebediah `Assigned` in bdock-forge-base -> the committed gs1-two-stage-pad
    fixture's empty pod). With the gate armed, that run must flake ON THE PAD
    naming the crew -- never settle into an uncrewed SaveGame stamp."""

    PARAMS = mlib.ForgeParams(
        craft_name="GS1 Auto-Chute Booster",
        launch_site="LaunchPad",
        crew_names=("Valentina Kerman",),
        min_crew=1,
        launch_timeout=120.0,
        settle_debounce=3,
    )

    def test_empty_pod_never_settles_and_flake_names_the_crew(self):
        # The exact gs1 failure shape: the craft settles PRE_LAUNCH every frame
        # but crew_count reads a real 0 the whole time.
        state = mlib.forge_initial_state(self.PARAMS)
        state, _ = mlib.forge_decide(state, snap(ut=0.0))
        for ut in (5.0, 10.0, 15.0, 20.0):
            state, _ = mlib.forge_decide(
                state, snap(ut=ut, situation="PRE_LAUNCH", crew_count=0))
            self.assertEqual(state.settle_streak, 0)
            self.assertFalse(state.done)
        self.assertTrue(state.launch_crew_short_seen)
        state, _ = mlib.forge_decide(
            state, snap(ut=125.0, situation="PRE_LAUNCH", crew_count=0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(state.flake_phase, mlib.FORGE_LAUNCH)
        self.assertIn("crew_count=0", state.flake_reason)
        self.assertIn("minCrew=1", state.flake_reason)
        self.assertIn("UNCREWED", state.flake_reason)
        # resolve_flight_verdict surfaces the named reason, not the generic line.
        verdict, reason = mlib.resolve_flight_verdict(state, [])
        self.assertEqual(verdict, mlib.MISSION_FLAKE)
        self.assertIn("crew seeding", reason)

    def test_unread_sentinel_fails_closed(self):
        # crew_count -1 (shell forgot read_crew / read faulted): the streak may
        # never advance -- fail closed, exactly like the flko gate.
        state = mlib.forge_initial_state(self.PARAMS)
        state, _ = mlib.forge_decide(state, snap(ut=0.0))
        state, _ = mlib.forge_decide(
            state, snap(ut=5.0, situation="PRE_LAUNCH", crew_count=-1))
        self.assertEqual(state.settle_streak, 0)

    def test_crewed_pad_settles_normally(self):
        state = mlib.forge_initial_state(self.PARAMS)
        frames = [
            snap(ut=0.0),
            snap(ut=5.0, situation="PRE_LAUNCH", crew_count=1),
            snap(ut=10.0, situation="PRE_LAUNCH", crew_count=1),
            snap(ut=15.0, situation="PRE_LAUNCH", crew_count=1),
        ]
        state, _ = drive_forge(state, frames)
        self.assertTrue(state.done)
        self.assertEqual(state.phase, mlib.FORGE_SETTLED)
        self.assertIsNone(state.verdict)

    def test_never_settled_flake_names_the_settle_not_the_crew(self):
        # The craft never reads PRE_LAUNCH at all: a settle failure, not a crew
        # failure -- the flake names the accepted situations (the flko wording)
        # and must NOT blame the crew.
        state = mlib.forge_initial_state(self.PARAMS)
        state, _ = mlib.forge_decide(state, snap(ut=0.0))
        state, _ = mlib.forge_decide(
            state, snap(ut=125.0, situation="FLYING", crew_count=0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("never settled", state.flake_reason)
        self.assertNotIn("crew", state.flake_reason)

    def test_crew_read_fault_flake_names_the_unread_sentinel(self):
        # A persistent crew-telemetry fault (every read degrades to -1) latches
        # the same crew-short flake a seeding failure would; the message must
        # say the give-up read was the UNREAD sentinel so the operator does not
        # hunt a seating bug when the read never succeeded.
        state = mlib.forge_initial_state(self.PARAMS)
        state, _ = mlib.forge_decide(state, snap(ut=0.0))
        state, _ = mlib.forge_decide(
            state, snap(ut=5.0, situation="PRE_LAUNCH", crew_count=-1))
        state, _ = mlib.forge_decide(
            state, snap(ut=125.0, situation="PRE_LAUNCH", crew_count=-1))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("crew_count=-1", state.flake_reason)
        self.assertIn("UNREAD sentinel", state.flake_reason)

    def test_min_crew_parsed_explicit_derived_and_disabled(self):
        # Explicit minCrew wins.
        parsed = mlib.forge_params_from_dict(
            {"craftName": "X", "launchTimeoutSeconds": 60, "minCrew": 1})
        self.assertEqual(parsed.min_crew, 1)
        # No crewNames, no minCrew -> gate off.
        defaulted = mlib.forge_params_from_dict(
            {"craftName": "X", "launchTimeoutSeconds": 60})
        self.assertEqual(defaulted.min_crew, 0)
        # crewNames WITHOUT minCrew -> floor derives to len(crewNames): a spec
        # that requests names and forgets the floor is gated by default (the
        # recurrence route the hand-maintained floor left open).
        derived = mlib.forge_params_from_dict(
            {"craftName": "X", "launchTimeoutSeconds": 60,
             "crewNames": ["Valentina Kerman", "Bob Kerman"]})
        self.assertEqual(derived.min_crew, 2)
        # An explicit 0 still disables the gate even with crewNames present.
        disabled = mlib.forge_params_from_dict(
            {"craftName": "X", "launchTimeoutSeconds": 60,
             "crewNames": ["Valentina Kerman"], "minCrew": 0})
        self.assertEqual(disabled.min_crew, 0)
        # The FORGE-LKO parser resolves the floor through the same helper.
        flko_derived = mlib.forge_lko_params_from_dict(
            {"craftName": "X", "crewNames": ["Valentina Kerman"]})
        self.assertEqual(flko_derived.min_crew, 1)
        flko_disabled = mlib.forge_lko_params_from_dict(
            {"craftName": "X", "crewNames": ["Valentina Kerman"], "minCrew": 0})
        self.assertEqual(flko_disabled.min_crew, 0)


# ===========================================================================
# FORGE-LKO (orbital fixture-forge) machine + assertions.
# ===========================================================================


FLKO_PARAMS = mlib.ForgeLkoParams(
    craft_name="Kerbal X",
    launch_site="LaunchPad",
    crew_names=("Valentina Kerman", "Bob Kerman"),
    min_crew=2,
    launch_timeout=300.0,
    launch_settle_debounce=2,
    target_apoapsis=100000.0,
    target_periapsis=100000.0,
    apo_error=10000.0,
    peri_error=10000.0,
    ascent_timeout=900.0,
    circularize_timeout=2400.0,
    separation_timeout=120.0,
    park_dwell=60.0,
    park_timeout=600.0,
    park_debounce=2,
    max_angular_velocity=0.05,
    min_safe_periapsis=75000.0,
)


def _flko_params(**overrides):
    return FLKO_PARAMS.__class__(**{**FLKO_PARAMS.__dict__, **overrides})


def drive_flko(state, frames):
    per_frame = []
    for f in frames:
        state, actions = mlib.forge_lko_decide(state, f)
        per_frame.append(actions)
    return state, per_frame


def _flko_parked(ut, **kw):
    """A snapshot that satisfies every PARK stability conjunct."""
    fields = dict(ut=ut, situation="ORBITING", apoapsis=100000.0,
                  periapsis=99000.0, angular_velocity=0.001, crew_count=2)
    fields.update(kw)
    return snap(**fields)


def _flko_to_park(params=None):
    """Drive the machine from PRELAUNCH to the head of PARK and return the state."""
    state = mlib.forge_lko_initial_state(params or FLKO_PARAMS)
    frames = [
        snap(ut=0.0, situation="FLYING"),                                  # -> LAUNCH
        snap(ut=5.0, situation="PRE_LAUNCH", crew_count=2),                # settle 1
        snap(ut=10.0, situation="PRE_LAUNCH", crew_count=2),               # settle 2 -> ASCENT
        snap(ut=300.0, apoapsis=99000.0, mj_ascent_complete=True),         # -> CIRCULARIZE
        snap(ut=400.0, periapsis=99000.0, vessel_count=1),                 # -> SEPARATE (baseline 1)
        snap(ut=401.0, vessel_count=2, available_thrust=0.0),              # split 1
        snap(ut=402.0, vessel_count=2, available_thrust=0.0),              # split 2
        snap(ut=403.0, vessel_count=2, available_thrust=0.0),              # split 3 -> ignite
        snap(ut=404.0, vessel_count=2, available_thrust=200000.0),         # thrust 1
        snap(ut=405.0, vessel_count=2, available_thrust=200000.0),         # thrust 2
        snap(ut=406.0, vessel_count=2, available_thrust=200000.0),         # thrust 3 -> PARK
    ]
    state, per_frame = drive_flko(state, frames)
    return state, per_frame


class SeparationEvidenceTests(unittest.TestCase):
    """Guards the SHARED two-step separation counter (B-DOCK + FORGE-LKO). A
    regression here certifies a separation that never happened (a full stack
    docking / an uncontrollable fixture) or an ignition that never lit."""

    def test_split_needs_debounce_then_latches(self):
        settle, thrust, confirmed, ignited = mlib.separation_evidence(
            2, float("nan"), 1, 0, 0, False, debounce=3)
        self.assertEqual((settle, confirmed, ignited), (1, False, False))
        settle, thrust, confirmed, ignited = mlib.separation_evidence(
            2, float("nan"), 1, 2, 0, False, debounce=3)
        self.assertTrue(confirmed)
        # Latched: a later frame whose count dips back never un-confirms.
        _, _, confirmed2, _ = mlib.separation_evidence(
            1, float("nan"), 1, 0, 0, True, debounce=3)
        self.assertTrue(confirmed2)

    def test_unread_count_never_bumps_the_baseline(self):
        # vessel_count defaults 0 (unread): it can never exceed a real baseline.
        settle, _, confirmed, _ = mlib.separation_evidence(
            0, 1.0, 1, 5, 0, False, debounce=3)
        self.assertEqual(settle, 0)
        self.assertFalse(confirmed)

    # -- the part-count channel (BDOCK-1-STATION-SEPARATE-NOT-OBSERVED) --------
    # Flight 2026-09-29_2135: baseline 4 vessels, the decouple made it 5, and
    # 0.7 s later the rewind-point quicksave's stock KSC declutter removed three
    # launch-clamp debris vessels, so the count read 5 for one frame and 2 after.
    # The active vessel went 40 -> 28 parts and stayed there.

    def _run(self, frames, base_vessels, base_parts, debounce=3):
        settle, confirmed = 0, False
        for vessels, parts in frames:
            settle, _, confirmed, _ = mlib.separation_evidence(
                vessels, 0.0, base_vessels, settle, 0, confirmed,
                debounce=debounce, part_count=parts,
                baseline_part_count=base_parts)
        return settle, confirmed

    def test_the_measured_declutter_sequence_confirms_the_split(self):
        frames = [(5, 28), (2, 28), (2, 28), (2, 28)]
        _, confirmed = self._run(frames, base_vessels=4, base_parts=40)
        self.assertTrue(confirmed)

    def test_the_measured_sequence_without_the_part_channel_never_confirms(self):
        # The pre-fix reading: same vessel counts, part channel unread.
        frames = [(5, 0), (2, 0), (2, 0), (2, 0)]
        settle, confirmed = self._run(frames, base_vessels=4, base_parts=0)
        self.assertFalse(confirmed)
        self.assertEqual(settle, 0)

    def test_flat_vessels_and_flat_parts_never_confirm(self):
        settle, confirmed = self._run([(4, 40)] * 10, 4, 40)
        self.assertEqual((settle, confirmed), (0, False))

    def test_an_unread_part_count_never_certifies(self):
        # Current count unread (0) against a real baseline: 0 is NOT "fewer".
        settle, confirmed = self._run([(4, 0)] * 10, 4, 40)
        self.assertEqual((settle, confirmed), (0, False))

    def test_an_unread_part_baseline_never_certifies(self):
        settle, confirmed = self._run([(4, 28)] * 10, 4, 0)
        self.assertEqual((settle, confirmed), (0, False))

    def test_a_part_count_increase_is_not_a_split(self):
        # A dock: the active vessel GAINS parts and the vessel count falls.
        settle, confirmed = self._run([(3, 52)] * 10, 4, 40)
        self.assertEqual((settle, confirmed), (0, False))

    def test_a_vessel_removal_alone_is_not_a_split(self):
        # The declutter with no decouple: count falls, parts flat.
        settle, confirmed = self._run([(1, 40)] * 10, 4, 40)
        self.assertEqual((settle, confirmed), (0, False))

    def test_the_part_channel_still_needs_the_debounce(self):
        settle, confirmed = self._run([(2, 28), (2, 28)], 4, 40, debounce=3)
        self.assertEqual((settle, confirmed), (2, False))
        # ...and a frame on which neither channel holds resets the streak.
        settle, confirmed = self._run([(2, 28), (2, 28), (4, 40)], 4, 40)
        self.assertEqual((settle, confirmed), (0, False))

    def test_split_bump_observed_truth_table(self):
        f = mlib.split_bump_observed
        self.assertTrue(f(5, 4))                 # vessel channel, parts unread
        self.assertTrue(f(2, 4, 28, 40))         # part channel alone
        self.assertFalse(f(4, 4, 40, 40))
        self.assertFalse(f(0, 4, 0, 40))         # both unread
        self.assertFalse(f(4, 4, 28, 0))         # baseline unread
        self.assertFalse(f(4, 4, 52, 40))        # dock
        self.assertFalse(f(4, 4, -1, 40))        # a negative read is not a count

    def test_format_split_channels_is_empty_when_unread(self):
        self.assertEqual("", mlib.format_split_channels(snap()))
        self.assertEqual(" vessels=5 parts=28", mlib.format_split_channels(
            snap(vessel_count=5, part_count=28)))
        self.assertEqual(" vessels=0 parts=28", mlib.format_split_channels(
            snap(part_count=28)))

    def test_forge_separate_confirms_on_the_part_channel(self):
        state = mlib.forge_lko_initial_state(FLKO_PARAMS)
        frames = [
            snap(ut=0.0, situation="FLYING"),
            snap(ut=5.0, situation="PRE_LAUNCH", crew_count=2),
            snap(ut=10.0, situation="PRE_LAUNCH", crew_count=2),
            snap(ut=300.0, apoapsis=99000.0, mj_ascent_complete=True),
            snap(ut=400.0, periapsis=99000.0, vessel_count=4, part_count=40),
            snap(ut=401.0, vessel_count=5, part_count=28, available_thrust=0.0),
        ] + [snap(ut=402.0 + i, vessel_count=2, part_count=28,
                  available_thrust=0.0) for i in range(4)]
        state, _ = drive_flko(state, frames)
        self.assertEqual(state.separate_baseline_part_count, 40)
        self.assertTrue(state.split_ever_confirmed)

    def test_forge_separate_flake_names_both_channels(self):
        state = mlib.forge_lko_initial_state(FLKO_PARAMS)
        frames = [
            snap(ut=0.0, situation="FLYING"),
            snap(ut=5.0, situation="PRE_LAUNCH", crew_count=2),
            snap(ut=10.0, situation="PRE_LAUNCH", crew_count=2),
            snap(ut=300.0, apoapsis=99000.0, mj_ascent_complete=True),
            snap(ut=400.0, periapsis=99000.0, vessel_count=4, part_count=40),
            snap(ut=401.0, vessel_count=2, part_count=40),
            snap(ut=4000.0, vessel_count=2, part_count=40),
        ]
        state, _ = drive_flko(state, frames)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("no separation observed", state.flake_reason)
        self.assertIn("vessel_count 2", state.flake_reason)
        self.assertIn("part_count 40", state.flake_reason)

    def test_nan_thrust_is_never_ignited(self):
        _, thrust, _, ignited = mlib.separation_evidence(
            2, float("nan"), 1, 0, 5, True, debounce=3)
        self.assertEqual(thrust, 0)
        self.assertFalse(ignited)

    def test_thrust_debounce_ignites(self):
        _, thrust, _, ignited = mlib.separation_evidence(
            2, 200000.0, 1, 3, 2, True, debounce=3)
        self.assertEqual(thrust, 3)
        self.assertTrue(ignited)


class ForgeLkoMachineTests(unittest.TestCase):
    """Guards the ORBITAL fixture forge: a bad stamp is worse than a flake -- every
    consumer of the fixture inherits it."""

    def test_prelaunch_emits_launch_vessel_with_named_crew(self):
        state = mlib.forge_lko_initial_state(FLKO_PARAMS)
        new, actions = mlib.forge_lko_decide(state, snap(ut=0.0))
        self.assertEqual(new.phase, mlib.FLKO_LAUNCH)
        self.assertEqual(actions, [Action(mlib.ACTION_LAUNCH_VESSEL,
                                          text="Kerbal X", launch_site="LaunchPad",
                                          crew=("Valentina Kerman", "Bob Kerman"))])

    def test_launch_settle_requires_the_crew_gate(self):
        # On the pad with NO crew read (the -1 unread sentinel) the settle streak
        # never advances: an uncrewed stamp must never reach the ascent.
        state = mlib.forge_lko_initial_state(FLKO_PARAMS)
        state, _ = mlib.forge_lko_decide(state, snap(ut=0.0))
        for ut in (5.0, 10.0, 15.0):
            state, _ = mlib.forge_lko_decide(
                state, snap(ut=ut, situation="PRE_LAUNCH"))
        self.assertEqual(state.phase, mlib.FLKO_LAUNCH)
        self.assertEqual(state.launch_settle_streak, 0)

    def test_launch_crew_short_flake_names_the_crew(self):
        state = mlib.forge_lko_initial_state(FLKO_PARAMS)
        state, _ = mlib.forge_lko_decide(state, snap(ut=0.0))
        state, _ = mlib.forge_lko_decide(
            state, snap(ut=5.0, situation="PRE_LAUNCH", crew_count=0))
        state, _ = mlib.forge_lko_decide(
            state, snap(ut=1000.0, situation="PRE_LAUNCH", crew_count=0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(state.flake_phase, mlib.FLKO_LAUNCH)
        self.assertIn("crew", state.flake_reason)
        self.assertIn("UNCREWED", state.flake_reason)

    def test_min_crew_zero_disables_the_gate(self):
        params = _flko_params(min_crew=0)
        state = mlib.forge_lko_initial_state(params)
        state, _ = mlib.forge_lko_decide(state, snap(ut=0.0))
        state, _ = mlib.forge_lko_decide(state, snap(ut=5.0, situation="PRE_LAUNCH"))
        state, actions = mlib.forge_lko_decide(
            state, snap(ut=10.0, situation="PRE_LAUNCH"))
        self.assertEqual(state.phase, mlib.FLKO_ASCENT)
        self.assertIn(mlib.ACTION_MJ_ENGAGE_ASCENT, [a.kind for a in actions])

    def _ascending(self, **kwargs):
        params = _flko_params(min_crew=0, launch_settle_debounce=1, **kwargs)
        state = mlib.forge_lko_initial_state(params)
        state, _ = mlib.forge_lko_decide(state, snap(ut=0.0))
        return mlib.forge_lko_decide(state, snap(ut=5.0, situation="PRE_LAUNCH"))

    def test_a_craft_without_a_fairing_height_never_touches_the_autostage_limit(self):
        state, actions = self._ascending()
        self.assertEqual(mlib.FLKO_ASCENT, state.phase)
        self.assertNotIn(mlib.ACTION_MJ_SET_AUTOSTAGE_LIMIT, [a.kind for a in actions])
        _, actions = mlib.forge_lko_decide(state, snap(ut=200.0, altitude=69000.0))
        self.assertEqual([], actions)

    def test_a_fairing_height_holds_autostaging_above_stage_0_before_the_engage(self):
        _, actions = self._ascending(open_fairing_altitude=65000.0)
        kinds = [a.kind for a in actions]
        self.assertEqual(1.0, actions[kinds.index(
            mlib.ACTION_MJ_SET_AUTOSTAGE_LIMIT)].value)
        self.assertLess(kinds.index(mlib.ACTION_MJ_SET_AUTOSTAGE_LIMIT),
                        kinds.index(mlib.ACTION_MJ_ENGAGE_ASCENT))

    def test_the_fairing_is_opened_once_above_its_height_and_never_on_rails(self):
        state, _ = self._ascending(open_fairing_altitude=65000.0)
        seen = []
        for ut, alt, warp in ((150.0, 22000.0, "NONE"), (174.0, 64900.0, "PHYSICS"),
                              (175.0, 65100.0, "RAILS"), (177.0, 66000.0, "PHYSICS"),
                              (179.0, 67000.0, "PHYSICS")):
            state, actions = mlib.forge_lko_decide(
                state, snap(ut=ut, altitude=alt, warp_mode=warp))
            seen.append([a.kind for a in actions])
        self.assertEqual([[], [], [], [mlib.ACTION_ACTIVATE_STAGE], []], seen)
        self.assertEqual(mlib.FLKO_ASCENT, state.phase)

    def test_ascent_completion_executes_nodes_with_autowarp_action(self):
        # ACTION_MJ_EXECUTE_NODES (not the bare circularization action) is what
        # sets node_executor autowarp explicitly (B-DOCK flight-12 lesson).
        state, per_frame = _flko_to_park()
        kinds = [a.kind for frame in per_frame for a in frame]
        self.assertIn(mlib.ACTION_MJ_EXECUTE_NODES, kinds)

    def test_happy_path_reaches_park_with_the_park_contract_actions(self):
        state, per_frame = _flko_to_park()
        self.assertEqual(state.phase, mlib.FLKO_PARK)
        self.assertTrue(state.split_ever_confirmed)
        self.assertTrue(state.ignition_ever_confirmed)
        park_actions = [a.kind for a in per_frame[-1]]
        # Throttle cut + nodes cleared + attitude held: the SAVED configuration.
        self.assertEqual(park_actions, [mlib.ACTION_CUT_THROTTLE,
                                        mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES,
                                        mlib.ACTION_SET_SAS,
                                        mlib.ACTION_SET_RCS])

    def test_park_requires_debounce_and_dwell(self):
        state, _ = _flko_to_park()
        entry = state.phase_entry_ut
        # Stable immediately, but the dwell has not elapsed -> still PARK.
        state, _ = mlib.forge_lko_decide(state, _flko_parked(entry + 1.0))
        state, _ = mlib.forge_lko_decide(state, _flko_parked(entry + 2.0))
        self.assertEqual(state.phase, mlib.FLKO_PARK)
        self.assertFalse(state.done)
        # Past the 60 s dwell with the streak held -> ORBIT (done, MISSION-OK).
        state, _ = mlib.forge_lko_decide(state, _flko_parked(entry + 61.0))
        self.assertEqual(state.phase, mlib.FLKO_ORBIT)
        self.assertTrue(state.done)
        self.assertIsNone(state.verdict)

    def test_park_rejects_a_tumbling_or_low_or_unread_orbit(self):
        for kw in ({"angular_velocity": 0.5},          # tumbling
                   {"angular_velocity": float("nan")},  # unread -> fail closed
                   {"periapsis": 60000.0},              # inside the atmosphere
                   {"apoapsis": 400000.0},              # outside the tolerance
                   {"situation": "FLYING"}):            # not a park situation
            state, _ = _flko_to_park()
            entry = state.phase_entry_ut
            state, _ = mlib.forge_lko_decide(state, _flko_parked(entry + 1.0, **kw))
            state, _ = mlib.forge_lko_decide(state, _flko_parked(entry + 61.0, **kw))
            self.assertEqual(state.park_stable_streak, 0, kw)
            self.assertEqual(state.phase, mlib.FLKO_PARK, kw)

    def test_park_timeout_flakes_with_a_named_reason(self):
        state, _ = _flko_to_park()
        entry = state.phase_entry_ut
        state, _ = mlib.forge_lko_decide(
            state, _flko_parked(entry + 1000.0, situation="FLYING"))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(state.flake_phase, mlib.FLKO_PARK)
        self.assertIn("never reached a stable park", state.flake_reason)

    def test_separation_without_split_flakes_named(self):
        state = mlib.forge_lko_initial_state(FLKO_PARAMS)
        frames = [
            snap(ut=0.0, situation="FLYING"),
            snap(ut=5.0, situation="PRE_LAUNCH", crew_count=2),
            snap(ut=10.0, situation="PRE_LAUNCH", crew_count=2),
            snap(ut=300.0, apoapsis=99000.0, mj_ascent_complete=True),
            snap(ut=400.0, periapsis=99000.0, vessel_count=1),   # -> SEPARATE
            snap(ut=600.0, vessel_count=1),                      # no split, past budget
        ]
        state, _ = drive_flko(state, frames)
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("no separation observed", state.flake_reason)

    def test_separation_caps_activations_at_two(self):
        # HARD CAP: at most TWO stage activations from the circularize->SEPARATE
        # transition onward (drop the spent core, then ignite the orbital stage).
        # A THIRD would fire the istg=0 heat-shield decoupler. A split that never
        # ignites must flake, NOT keep staging the craft apart.
        state = mlib.forge_lko_initial_state(FLKO_PARAMS)
        frames = [
            snap(ut=0.0, situation="FLYING"),
            snap(ut=5.0, situation="PRE_LAUNCH", crew_count=2),
            snap(ut=10.0, situation="PRE_LAUNCH", crew_count=2),
            snap(ut=300.0, apoapsis=99000.0, mj_ascent_complete=True),
            snap(ut=400.0, periapsis=99000.0, vessel_count=1),   # SEPARATE entry
        ] + [snap(ut=401.0 + i, vessel_count=2, available_thrust=0.0)
             for i in range(20)
             ] + [snap(ut=600.0, vessel_count=2, available_thrust=0.0)]
        state, per_frame = drive_flko(state, frames)
        # Frame 3 (the ascent entry) carries the LAUNCH ignition activation, which
        # is not part of the separation cap; frames 4.. are the separation.
        launch_stages = [a for frame in per_frame[:4] for a in frame
                         if a.kind == mlib.ACTION_ACTIVATE_STAGE]
        sep_stages = [a for frame in per_frame[4:] for a in frame
                      if a.kind == mlib.ACTION_ACTIVATE_STAGE]
        self.assertEqual(len(launch_stages), 1)
        self.assertEqual(len(sep_stages), 2)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("no ignition", state.flake_reason)

    def test_vessel_lost_during_launch_is_transient_not_terminal(self):
        state = mlib.forge_lko_initial_state(FLKO_PARAMS)
        state, _ = mlib.forge_lko_decide(state, snap(ut=0.0))
        state, _ = mlib.forge_lko_decide(state, snap(ut=2.0, vessel_lost=True))
        self.assertFalse(state.done)
        self.assertEqual(state.phase, mlib.FLKO_LAUNCH)

    def test_vessel_lost_in_flight_is_terminal(self):
        state, _ = _flko_to_park()
        state, _ = mlib.forge_lko_decide(state, snap(ut=500.0, vessel_lost=True))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("vessel-lost", state.loss_reason)

    def test_params_from_dict_parses_the_spec_block(self):
        p = mlib.forge_lko_params_from_dict({
            "craftName": "Kerbal X",
            "launchSite": "LaunchPad",
            "crewNames": ["Valentina Kerman", "Bob Kerman"],
            "minCrew": 2,
            "targetApoapsisMeters": 100000,
            "targetPeriapsisMeters": 100000,
            "apoErrorMeters": 10000,
            "periErrorMeters": 10000,
            "ascentTimeoutSeconds": 900,
            "circularizeTimeoutSeconds": 2400,
            "separationTimeoutSeconds": 120,
            "parkSituations": ["ORBITING"],
            "parkDwellSeconds": 60,
            "parkTimeoutSeconds": 600,
            "minSafePeriapsisMeters": 75000,
        })
        self.assertEqual(p.crew_names, ("Valentina Kerman", "Bob Kerman"))
        self.assertEqual(p.min_crew, 2)
        self.assertEqual(p.park_situations, ("ORBITING",))
        self.assertEqual(p.circularize_timeout, 2400.0)
        # Omitted crewNames -> None (KSP default manifest), never an empty tuple.
        self.assertIsNone(mlib.forge_lko_params_from_dict({}).crew_names)

    def test_b2_projection_carries_the_orbit_tolerances(self):
        b2 = mlib.forge_lko_b2_params(FLKO_PARAMS)
        self.assertEqual(b2.target_apoapsis, 100000.0)
        self.assertEqual(b2.peri_error, 10000.0)
        self.assertEqual(b2.eccentricity_max, FLKO_PARAMS.eccentricity_max)


class ForgeLkoAssertionTests(unittest.TestCase):
    def _good_state(self):
        state, _ = _flko_to_park()
        entry = state.phase_entry_ut
        state, _ = mlib.forge_lko_decide(state, _flko_parked(entry + 1.0))
        state, _ = mlib.forge_lko_decide(state, _flko_parked(entry + 2.0))
        state, _ = mlib.forge_lko_decide(state, _flko_parked(entry + 61.0))
        return state

    def _good_frames(self):
        return [snap(situation="ORBITING", apoapsis=100000.0, periapsis=99500.0,
                     eccentricity=0.001, inclination=0.1, crew_count=2)
                for _ in range(5)]

    def test_all_rows_met_on_a_clean_forge(self):
        state = self._good_state()
        outs = mlib.evaluate_forge_lko_assertions(
            self._good_frames(), FLKO_PARAMS,
            phases_reached=state.phases_reached, state=state)
        names = [o.name for o in outs]
        self.assertEqual(names[:4], ["launched", "crewAboard", "separated",
                                     "parkedStable"])
        # The B2 orbit rows ride verbatim after the forge-specific ones.
        self.assertEqual(names[4:], ["apoapsisError", "periapsisError",
                                     "eccentricity", "inclinationError"])
        self.assertTrue(all(o.met for o in outs), [(o.name, o.value) for o in outs])

    def test_uncrewed_stamp_is_unmet(self):
        state = self._good_state()
        frames = [snap(situation="ORBITING", apoapsis=100000.0, periapsis=99500.0,
                       eccentricity=0.001, inclination=0.1)  # crew_count -1 unread
                  for _ in range(5)]
        outs = {o.name: o for o in mlib.evaluate_forge_lko_assertions(
            frames, FLKO_PARAMS, phases_reached=state.phases_reached, state=state)}
        self.assertFalse(outs["crewAboard"].met)
        self.assertIsNone(outs["crewAboard"].value)

    def test_separated_unmet_without_the_ignition_evidence(self):
        state = self._good_state()
        state = state.__class__(**{**state.__dict__,
                                   "ignition_ever_confirmed": False})
        outs = {o.name: o for o in mlib.evaluate_forge_lko_assertions(
            self._good_frames(), FLKO_PARAMS,
            phases_reached=state.phases_reached, state=state)}
        self.assertFalse(outs["separated"].met)

    def test_parked_unmet_when_the_final_situation_is_not_a_park(self):
        state = self._good_state()
        frames = self._good_frames() + [snap(situation="FLYING", crew_count=2)]
        outs = {o.name: o for o in mlib.evaluate_forge_lko_assertions(
            frames, FLKO_PARAMS, phases_reached=state.phases_reached, state=state)}
        self.assertFalse(outs["parkedStable"].met)


# ===========================================================================
# B-DOCK machine + assertions.
# ===========================================================================


BDOCK_PARAMS = mlib.BDockParams(
    station_apoapsis=110000.0,
    station_periapsis=110000.0,
    interceptor_apoapsis=90000.0,
    interceptor_periapsis=90000.0,
    apo_error=5000.0,
    peri_error=5000.0,
    ascent_timeout=1200.0,
    circularize_timeout=600.0,
    craft_name="Kerbal X",
    launch_settle_debounce=2,
    launch_timeout=300.0,
    approach_distance=100.0,
    max_phasing_orbits=5.0,
    match_speed=1.0,
    dock_speed=0.5,
    transfer_amount_lf=40.0,
    transfer_amount_mp=15.0,
    station_commit_timeout=300.0,
    rendezvous_timeout=30000.0,
    dock_timeout=600.0,
    transfer_timeout=120.0,
    undock_timeout=120.0,
    rendezvous_noprogress_frames=5,
)


def _bdock(**overrides):
    return mlib.bdock_initial_state(mlib.replace(BDOCK_PARAMS, **overrides)
                                    if overrides else BDOCK_PARAMS)


def _bdock_walk_to(phase, params=BDOCK_PARAMS):
    """Drive a fresh B-DOCK machine to the given phase over a scripted happy path,
    returning (state, per_frame_actions_up_to_entry). Only phases up to and INTO
    ``phase`` are walked; used so a per-phase test starts from a realistic state."""
    state = mlib.bdock_initial_state(params)
    frames = [
        snap(ut=0.0),                                              # PRELAUNCH->STATION-ASCENT
        snap(ut=100.0, apoapsis=108000.0, mj_ascent_complete=True),  # ->STATION-CIRCULARIZE
        snap(ut=150.0, periapsis=109000.0, vessel_count=1),       # ->STATION-SEPARATE (baseline=1, drop core)
        snap(ut=151.0, vessel_count=2, available_thrust=0.0),     # split settle 1 (engine unlit)
        snap(ut=152.0, vessel_count=2, available_thrust=0.0),     # split settle 2
        snap(ut=153.0, vessel_count=2, available_thrust=0.0),     # split settle 3 -> confirmed, ignite
        snap(ut=154.0, vessel_count=2, available_thrust=200000.0),   # thrust settle 1
        snap(ut=155.0, vessel_count=2, available_thrust=200000.0),   # thrust settle 2
        snap(ut=156.0, vessel_count=2, available_thrust=200000.0),   # thrust settle 3 -> STATION-ORBIT
        snap(ut=160.0),                                           # ->STATION-COMMIT (capture+commit)
        snap(ut=161.0, seam_commit_result="OK"),                 # ->INT-LAUNCH
        snap(ut=170.0, situation="PRE_LAUNCH"),                  # settle 1
        snap(ut=175.0, situation="PRE_LAUNCH"),                  # settle 2 -> INT-ASCENT
        snap(ut=400.0, apoapsis=88000.0, mj_ascent_complete=True),  # ->INT-CIRCULARIZE
        snap(ut=450.0, periapsis=89000.0, vessel_count=2),       # ->INT-SEPARATE (baseline=2, drop core)
        snap(ut=451.0, vessel_count=3, available_thrust=0.0),    # split settle 1 (engine unlit)
        snap(ut=452.0, vessel_count=3, available_thrust=0.0),    # split settle 2
        snap(ut=453.0, vessel_count=3, available_thrust=0.0),    # split settle 3 -> confirmed, ignite
        snap(ut=454.0, vessel_count=3, available_thrust=180000.0),   # thrust settle 1
        snap(ut=455.0, vessel_count=3, available_thrust=180000.0),   # thrust settle 2
        snap(ut=456.0, vessel_count=3, available_thrust=180000.0),   # thrust settle 3 -> INT-PHASING-ORBIT
        snap(ut=460.0),                                          # ->SET-TARGET
        snap(ut=470.0, target_set=True),                        # ->RENDEZVOUS
        snap(ut=480.0, mj_rendezvous_enabled=True, target_distance=5000.0),  # AP running
        snap(ut=490.0, mj_rendezvous_enabled=False, target_distance=80.0,
            target_rel_speed=0.3),   # ->MATCH-VELOCITY
        snap(ut=500.0, target_rel_speed=0.5),                   # ->DOCK (entry: abort+set-target, enable pending)
        snap(ut=505.0, target_distance=90.0),                   # deferred enable -> MJ_ENABLE_DOCKING
        snap(ut=510.0, mj_docking_enabled=True, docking_state="Docking", target_distance=50.0),  # AP running
        snap(ut=520.0, mj_docking_enabled=False, docking_state="Docked"),    # ->TRANSFER (T1)
        snap(ut=525.0, transfer_complete=True, vessel_count=3),  # T1 done -> T2
        snap(ut=530.0, transfer_complete=True, vessel_count=3),  # T2 done -> UNDOCK (baseline=3)
        snap(ut=540.0, vessel_count=4, docking_state="Ready"),   # split -> TERMINAL
    ]
    reached = state
    per = []
    for f in frames:
        reached, actions = mlib.bdock_decide(reached, f)
        per.append((reached.phase, actions))
        if reached.phase == phase or reached.done:
            break
    return reached, per


class BDockHappyPathTests(unittest.TestCase):
    """The full two-vessel walk: Station ascent+commit, Interceptor launch+ascent,
    rendezvous, dock, two transfers, undock, terminal."""

    def test_full_happy_path_reaches_terminal(self):
        state, per = _bdock_walk_to(mlib.BDOCK_TERMINAL)
        self.assertTrue(state.done)
        self.assertEqual(state.phase, mlib.BDOCK_TERMINAL)
        self.assertIsNone(state.verdict)
        self.assertTrue(state.docked_confirmed)
        self.assertEqual(state.transfers_done, 2)
        self.assertTrue(state.undock_confirmed)
        # Every phase visited in order, INCLUDING the two stage-separation phases.
        for want in (mlib.BDOCK_STATION_CIRCULARIZE, mlib.BDOCK_STATION_SEPARATE,
                     mlib.BDOCK_STATION_ORBIT, mlib.BDOCK_STATION_COMMIT,
                     mlib.BDOCK_INT_LAUNCH, mlib.BDOCK_INT_CIRCULARIZE,
                     mlib.BDOCK_INT_SEPARATE, mlib.BDOCK_INT_PHASING_ORBIT,
                     mlib.BDOCK_RENDEZVOUS, mlib.BDOCK_DOCK, mlib.BDOCK_TRANSFER,
                     mlib.BDOCK_UNDOCK, mlib.BDOCK_TERMINAL):
            self.assertIn(want, state.phases_reached)
        # SEPARATE precedes its park in phases_reached order.
        pr = list(state.phases_reached)
        self.assertLess(pr.index(mlib.BDOCK_STATION_SEPARATE),
                        pr.index(mlib.BDOCK_STATION_ORBIT))
        self.assertLess(pr.index(mlib.BDOCK_INT_SEPARATE),
                        pr.index(mlib.BDOCK_INT_PHASING_ORBIT))

    def test_prelaunch_emits_station_ascent_at_station_apoapsis(self):
        state = _bdock()
        new, actions = mlib.bdock_decide(state, snap(ut=0.0))
        self.assertEqual(new.phase, mlib.BDOCK_STATION_ASCENT)
        self.assertEqual(actions[0], Action(mlib.ACTION_MJ_SET_TARGET_APOAPSIS, 110000.0))
        self.assertIn(Action(mlib.ACTION_ACTIVATE_STAGE), actions)

    def test_station_orbit_captures_and_commits(self):
        state, _ = _bdock_walk_to(mlib.BDOCK_STATION_COMMIT)
        # The entry to STATION-COMMIT emits capture + commit.
        state2 = mlib.bdock_initial_state(BDOCK_PARAMS)
        # Drive through STATION-SEPARATE (drop core + ignite) to STATION-ORBIT,
        # then step into STATION-COMMIT to read the actions.
        for f in (snap(ut=0.0),
                  snap(ut=100.0, apoapsis=108000.0, mj_ascent_complete=True),
                  snap(ut=150.0, periapsis=109000.0, vessel_count=1),  # ->STATION-SEPARATE
                  snap(ut=151.0, vessel_count=2, available_thrust=0.0),  # split settle 1
                  snap(ut=152.0, vessel_count=2, available_thrust=0.0),  # split settle 2
                  snap(ut=153.0, vessel_count=2, available_thrust=0.0),  # split settle 3 -> ignite
                  snap(ut=154.0, vessel_count=2, available_thrust=2e5),  # thrust settle 1
                  snap(ut=155.0, vessel_count=2, available_thrust=2e5),  # thrust settle 2
                  snap(ut=156.0, vessel_count=2, available_thrust=2e5)): # thrust settle 3 -> STATION-ORBIT
            state2, actions = mlib.bdock_decide(state2, f)
        self.assertEqual(state2.phase, mlib.BDOCK_STATION_ORBIT)
        state2, actions = mlib.bdock_decide(state2, snap(ut=160.0))
        self.assertEqual(state2.phase, mlib.BDOCK_STATION_COMMIT)
        self.assertEqual(actions, [Action(mlib.ACTION_CAPTURE_STATION),
                                   Action(mlib.ACTION_PARSEK_COMMIT_TREE)])

    def test_int_launch_emits_launch_vessel(self):
        # From STATION-COMMIT, an OK seam result launches the Interceptor.
        state, _ = _bdock_walk_to(mlib.BDOCK_STATION_COMMIT)
        state, actions = mlib.bdock_decide(state, snap(ut=161.0, seam_commit_result="OK"))
        self.assertEqual(state.phase, mlib.BDOCK_INT_LAUNCH)
        self.assertEqual(actions, [Action(mlib.ACTION_LAUNCH_VESSEL, text="Kerbal X")])

    def test_station_commit_error_flakes_with_named_reason(self):
        # Review follow-up 5: a seam ERROR/TIMEOUT flake names the seam outcome
        # (not the generic phase-timeout wording).
        for result in ("ERROR", "TIMEOUT"):
            state, _ = _bdock_walk_to(mlib.BDOCK_STATION_COMMIT)
            state, _ = mlib.bdock_decide(
                state, snap(ut=161.0, seam_commit_result=result))
            self.assertTrue(state.done)
            self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
            self.assertIsNotNone(state.flake_reason)
            self.assertIn("tree-commit seam returned %s" % result,
                          state.flake_reason)
            self.assertIn(mlib.BDOCK_STATION_COMMIT, state.flake_reason)


class BDockSeparateTests(unittest.TestCase):
    """Post-circularize two-step stage separation (flight-3 + flight-4 lessons):
    STATION-CIRCULARIZE -> STATION-SEPARATE emits ONE entry ACTIVATE_STAGE (drop
    core), confirms the split on a debounced vessel_count bump, then IGNITES the
    orbital engine (one more activation UNLESS thrust is already up), and completes
    on debounced available_thrust > 0. HARD CAP: 2 activations. INT-SEPARATE
    mirrors it. Give-up distinguishes no-split from split-but-no-ignition."""

    K = mlib.BDOCK_SEPARATION_DEBOUNCE

    def _at_station_separate(self, entry_count=1):
        # Drive to STATION-CIRCULARIZE, then complete circularize to enter
        # STATION-SEPARATE (baseline captured from the entry frame's count).
        state, _ = _bdock_walk_to(mlib.BDOCK_STATION_CIRCULARIZE)
        state, actions = mlib.bdock_decide(
            state, snap(ut=150.0, periapsis=109000.0, vessel_count=entry_count))
        return state, actions

    def _confirm_split(self, state, base=1, start_ut=151.0):
        # Feed K vessel-count-bump frames (thrust still 0) to confirm the split;
        # the K-th frame emits the ignition activation. Returns (state, actions_on
        # _the_ignition_frame).
        actions = []
        for i in range(self.K):
            state, actions = mlib.bdock_decide(
                state, snap(ut=start_ut + i, vessel_count=base + 1,
                            available_thrust=0.0))
        return state, actions

    def test_circularize_enters_separate_and_activates_stage_once(self):
        state, actions = self._at_station_separate(entry_count=1)
        self.assertEqual(state.phase, mlib.BDOCK_STATION_SEPARATE)
        # EXACTLY ONE stage activation on entry (drop the spent core).
        self.assertEqual(actions, [Action(mlib.ACTION_ACTIVATE_STAGE)])
        self.assertEqual(state.separate_baseline_vessel_count, 1)
        self.assertEqual(state.separate_activations, 1)
        # A subsequent split-settle frame (before confirm) does NOT re-activate.
        state, actions2 = mlib.bdock_decide(
            state, snap(ut=151.0, vessel_count=2, available_thrust=0.0))
        self.assertEqual(state.phase, mlib.BDOCK_STATION_SEPARATE)
        self.assertEqual(actions2, [])
        self.assertEqual(state.separate_activations, 1)

    def test_split_then_ignition_then_completes(self):
        # Realistic Kerbal X: core drops (thrust 0), then the ignition activation
        # lights the orbital LV-T45 -> thrust up -> complete.
        state, _ = self._at_station_separate(entry_count=1)
        state, ign_actions = self._confirm_split(state, base=1)
        # The split-confirming frame emits EXACTLY ONE ignition activation.
        self.assertTrue(state.separate_split_confirmed)
        self.assertEqual(ign_actions, [Action(mlib.ACTION_ACTIVATE_STAGE)])
        self.assertEqual(state.separate_activations, 2)
        self.assertEqual(state.phase, mlib.BDOCK_STATION_SEPARATE)
        # Two thrust frames are not enough; the K-th completes -> STATION-ORBIT.
        for i in range(self.K - 1):
            state, a = mlib.bdock_decide(
                state, snap(ut=160.0 + i, vessel_count=2, available_thrust=2e5))
            self.assertEqual(state.phase, mlib.BDOCK_STATION_SEPARATE)
            self.assertEqual(a, [])
        state, _ = mlib.bdock_decide(
            state, snap(ut=170.0, vessel_count=2, available_thrust=2e5))
        self.assertEqual(state.phase, mlib.BDOCK_STATION_ORBIT)
        self.assertEqual(state.separate_activations, 0)  # reset on completion

    def test_thrust_already_up_skips_second_activation(self):
        # A craft whose decoupler + engine share a stage: thrust is up throughout
        # the split debounce, so the split confirms with thrust ALREADY debounced
        # and the phase completes with NO ignition activation (only 1 total).
        state, _ = self._at_station_separate(entry_count=1)
        actions_seen = []
        for i in range(self.K):
            state, a = mlib.bdock_decide(
                state, snap(ut=151.0 + i, vessel_count=2, available_thrust=2e5))
            actions_seen.append(a)
        self.assertEqual(state.phase, mlib.BDOCK_STATION_ORBIT)
        # Never a second activation: exactly the one entry activation happened.
        for a in actions_seen:
            self.assertNotIn(Action(mlib.ACTION_ACTIVATE_STAGE), a)
        # The completing frame emits the attitude hold (SAS + RCS) into the next
        # phase (flight-10 tumble fix); every earlier frame emits nothing.
        self.assertEqual(actions_seen[-1], [
            Action(mlib.ACTION_SET_SAS), Action(mlib.ACTION_SET_RCS, value=1.0)])
        for a in actions_seen[:-1]:
            self.assertEqual(a, [])
        # separate_activations was 1 (entry) and reset to 0 on completion.
        self.assertEqual(state.separate_activations, 0)

    def test_activations_hard_capped_at_two(self):
        # Split confirms but thrust never comes up: the ignition activation fires
        # once, then NEVER a third (which would drop the heat shield).
        state, _ = self._at_station_separate(entry_count=1)
        state, _ = self._confirm_split(state, base=1)
        self.assertEqual(state.separate_activations, 2)
        activate = Action(mlib.ACTION_ACTIVATE_STAGE)
        for i in range(20):
            state, a = mlib.bdock_decide(
                state, snap(ut=160.0 + i, vessel_count=2, available_thrust=0.0))
            if state.done:
                break
            self.assertNotIn(activate, a)  # cap 2 -> never a third
        self.assertEqual(state.separate_activations, 2)

    def test_int_separate_two_step_completes_to_phasing_orbit(self):
        state, _ = _bdock_walk_to(mlib.BDOCK_INT_CIRCULARIZE)
        state, actions = mlib.bdock_decide(
            state, snap(ut=450.0, periapsis=89000.0, vessel_count=2))
        self.assertEqual(state.phase, mlib.BDOCK_INT_SEPARATE)
        self.assertEqual(actions, [Action(mlib.ACTION_ACTIVATE_STAGE)])
        self.assertEqual(state.separate_baseline_vessel_count, 2)
        # Confirm split (thrust 0) then ignite + thrust up -> INT-PHASING-ORBIT.
        for i in range(self.K):
            state, _ = mlib.bdock_decide(
                state, snap(ut=451.0 + i, vessel_count=3, available_thrust=0.0))
        for i in range(self.K):
            state, _ = mlib.bdock_decide(
                state, snap(ut=460.0 + i, vessel_count=3, available_thrust=1.8e5))
        self.assertEqual(state.phase, mlib.BDOCK_INT_PHASING_ORBIT)

    def _at_station_separate_measured(self):
        # The measured phase entry: 4 vessels (the craft, an asteroid and the
        # launch-clamp debris), 40 parts on the active vessel.
        state, _ = _bdock_walk_to(mlib.BDOCK_STATION_CIRCULARIZE)
        return mlib.bdock_decide(state, snap(
            ut=382.134, periapsis=109000.0, vessel_count=4, part_count=40))

    def test_the_measured_declutter_sequence_completes_station_separate(self):
        # BDOCK-1-STATION-SEPARATE-NOT-OBSERVED, flight 2026-09-29_2135: the
        # decouple bumped 4 -> 5, the rewind-point save's KSC declutter removed
        # three debris vessels 0.7 s later (-> 2), and the vessel-count channel
        # never held K frames. The active vessel's 40 -> 28 parts must carry it.
        state, actions = self._at_station_separate_measured()
        self.assertEqual(state.phase, mlib.BDOCK_STATION_SEPARATE)
        self.assertEqual(state.separate_baseline_vessel_count, 4)
        self.assertEqual(state.separate_baseline_part_count, 40)
        state, _ = mlib.bdock_decide(state, snap(
            ut=382.6, vessel_count=5, part_count=28, available_thrust=0.0))
        ut = 383.1
        while not state.separate_split_confirmed and ut < 390.0:
            state, actions = mlib.bdock_decide(state, snap(
                ut=ut, vessel_count=2, part_count=28, available_thrust=0.0))
            ut += 0.5
        self.assertTrue(state.separate_split_confirmed)
        # The confirming frame lights the orbital stage: activation 2, never 3.
        self.assertEqual(actions, [Action(mlib.ACTION_ACTIVATE_STAGE)])
        self.assertEqual(state.separate_activations, 2)
        for i in range(self.K):
            state, _ = mlib.bdock_decide(state, snap(
                ut=ut + i, vessel_count=2, part_count=28, available_thrust=6.0e4))
        self.assertEqual(state.phase, mlib.BDOCK_STATION_ORBIT)

    def test_a_declutter_without_a_decouple_never_certifies(self):
        # Vessels fall, the active vessel keeps every part: no split, and the
        # give-up reason prints both channels against both baselines.
        state, _ = self._at_station_separate_measured()
        for i in range(10):
            state, actions = mlib.bdock_decide(state, snap(
                ut=383.0 + i, vessel_count=1, part_count=40, available_thrust=0.0))
            self.assertFalse(state.separate_split_confirmed)
            self.assertEqual(actions, [])
        state, _ = mlib.bdock_decide(state, snap(
            ut=382.134 + 121.0, vessel_count=1, part_count=40))
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        _, reason = mlib.resolve_flight_verdict(state, [])
        self.assertIn("no separation observed", reason)
        self.assertIn("vessel_count 1", reason)
        self.assertIn("baseline 4", reason)
        self.assertIn("part_count 40", reason)
        self.assertIn("baseline 40", reason)

    def test_an_unread_part_channel_never_certifies_in_the_machine(self):
        # part_count left at its 0 sentinel on every frame (baseline included).
        state, _ = _bdock_walk_to(mlib.BDOCK_STATION_CIRCULARIZE)
        state, _ = mlib.bdock_decide(state, snap(
            ut=382.0, periapsis=109000.0, vessel_count=4))
        self.assertEqual(state.separate_baseline_part_count, 0)
        for i in range(10):
            state, _ = mlib.bdock_decide(state, snap(
                ut=383.0 + i, vessel_count=2, available_thrust=0.0))
        self.assertFalse(state.separate_split_confirmed)
        # Baseline read, current frames unread: still nothing.
        state, _ = self._at_station_separate_measured()
        for i in range(10):
            state, _ = mlib.bdock_decide(state, snap(
                ut=383.0 + i, vessel_count=2, available_thrust=0.0))
        self.assertFalse(state.separate_split_confirmed)

    def test_int_separate_baselines_and_reads_the_part_channel(self):
        state, _ = _bdock_walk_to(mlib.BDOCK_INT_CIRCULARIZE)
        state, _ = mlib.bdock_decide(state, snap(
            ut=450.0, periapsis=89000.0, vessel_count=5, part_count=40))
        self.assertEqual(state.phase, mlib.BDOCK_INT_SEPARATE)
        self.assertEqual(state.separate_baseline_part_count, 40)
        for i in range(self.K):
            state, _ = mlib.bdock_decide(state, snap(
                ut=451.0 + i, vessel_count=3, part_count=28, available_thrust=0.0))
        self.assertTrue(state.separate_split_confirmed)

    def test_the_machine_state_line_carries_both_baselines(self):
        state, _ = self._at_station_separate_measured()
        line = mlib.format_machine_state(state, 383.0)
        self.assertIn("sepBaseVessels=4", line)
        self.assertIn("sepBaseParts=40", line)

    def test_no_separation_within_budget_flakes_with_named_reason(self):
        state, _ = self._at_station_separate(entry_count=1)
        # No bump ever; the SEPARATE budget (separation_timeout=120) elapses.
        state, actions = mlib.bdock_decide(
            state, snap(ut=150.0 + 121.0, vessel_count=1))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(state.flake_phase, mlib.BDOCK_STATION_SEPARATE)
        verdict, reason = mlib.resolve_flight_verdict(state, [])
        self.assertEqual(verdict, mlib.MISSION_FLAKE)
        self.assertIn("STATION-SEPARATE", reason)
        self.assertIn("no separation observed", reason)
        self.assertEqual(actions, [])

    def test_split_but_no_ignition_flakes_with_distinct_reason(self):
        # Split confirmed, ignition activation fired, but thrust stays 0 past the
        # budget -> a DISTINCT give-up reason (not the no-split one).
        state, _ = self._at_station_separate(entry_count=1)
        state, _ = self._confirm_split(state, base=1)
        self.assertTrue(state.separate_split_confirmed)
        state, actions = mlib.bdock_decide(
            state, snap(ut=150.0 + 121.0, vessel_count=2, available_thrust=0.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        verdict, reason = mlib.resolve_flight_verdict(state, [])
        self.assertEqual(verdict, mlib.MISSION_FLAKE)
        self.assertIn("separated but no ignition", reason)
        self.assertNotIn("no separation observed", reason)

    def test_vessel_count_stuck_at_baseline_does_not_complete(self):
        state, _ = self._at_station_separate(entry_count=1)
        # vessel_count never exceeds the baseline: never confirms the split, never
        # ignites, never advances.
        for ut in (152.0, 154.0, 156.0, 158.0):
            state, _ = mlib.bdock_decide(
                state, snap(ut=ut, vessel_count=1, available_thrust=0.0))
            self.assertEqual(state.phase, mlib.BDOCK_STATION_SEPARATE)
            self.assertFalse(state.separate_split_confirmed)
            self.assertEqual(state.separate_settle_streak, 0)
        self.assertFalse(state.done)

    def test_nan_thrust_never_completes_fail_closed(self):
        # Fail-closed: after the split, an unread (NaN) available_thrust is never
        # treated as ignited, so the phase does not complete on it.
        state, _ = self._at_station_separate(entry_count=1)
        state, _ = self._confirm_split(state, base=1)
        for i in range(self.K + 2):
            state, _ = mlib.bdock_decide(
                state, snap(ut=160.0 + i, vessel_count=2))  # available_thrust NaN
            self.assertEqual(state.phase, mlib.BDOCK_STATION_SEPARATE)
        self.assertFalse(state.done)


class BDockSeamCommitTests(unittest.TestCase):
    """The mid-mission command-seam commit (route 1): OK advances, ERROR/TIMEOUT
    flakes, "" waits (bounded)."""

    def _at_commit(self):
        state, _ = _bdock_walk_to(mlib.BDOCK_STATION_COMMIT)
        return state

    def test_ok_advances_to_int_launch(self):
        state = self._at_commit()
        state, _ = mlib.bdock_decide(state, snap(ut=162.0, seam_commit_result="OK"))
        self.assertEqual(state.phase, mlib.BDOCK_INT_LAUNCH)

    def test_error_flakes(self):
        state = self._at_commit()
        state, _ = mlib.bdock_decide(state, snap(ut=162.0, seam_commit_result="ERROR"))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(state.flake_phase, mlib.BDOCK_STATION_COMMIT)

    def test_timeout_flakes(self):
        state = self._at_commit()
        state, _ = mlib.bdock_decide(state, snap(ut=162.0, seam_commit_result="TIMEOUT"))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)

    def test_empty_result_waits_then_budget_flakes(self):
        state = self._at_commit()
        # "" keeps waiting...
        state, _ = mlib.bdock_decide(state, snap(ut=200.0, seam_commit_result=""))
        self.assertEqual(state.phase, mlib.BDOCK_STATION_COMMIT)
        # ...until the station_commit_timeout (300 s) elapses -> FLAKE.
        state, _ = mlib.bdock_decide(state, snap(ut=500.0, seam_commit_result=""))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)


class BDockRendezvousTests(unittest.TestCase):
    def _at_rendezvous(self):
        state, _ = _bdock_walk_to(mlib.BDOCK_RENDEZVOUS)
        return state

    def test_latch_and_distance_advance_to_match_velocity(self):
        state = self._at_rendezvous()
        state, _ = mlib.bdock_decide(state, snap(
            ut=480.0, mj_rendezvous_enabled=True, target_distance=5000.0))
        self.assertTrue(state.rendezvous_ever_enabled)
        # Latch flips off + within approach distance -> MATCH-VELOCITY.
        state, actions = mlib.bdock_decide(state, snap(
            ut=490.0, mj_rendezvous_enabled=False, target_distance=80.0,
            target_rel_speed=0.3))
        self.assertEqual(state.phase, mlib.BDOCK_MATCH_VELOCITY)
        self.assertEqual(actions, [Action(mlib.ACTION_MJ_KILL_REL_VEL)])

    def test_latch_off_but_far_does_not_advance(self):
        # NIT-15: the AP disabling while still FAR is not a rendezvous completion.
        state = self._at_rendezvous()
        state, _ = mlib.bdock_decide(state, snap(
            ut=480.0, mj_rendezvous_enabled=True, target_distance=5000.0))
        state, _ = mlib.bdock_decide(state, snap(
            ut=490.0, mj_rendezvous_enabled=False, target_distance=800.0))
        self.assertEqual(state.phase, mlib.BDOCK_RENDEZVOUS)

    def test_nan_distance_fails_closed(self):
        state = self._at_rendezvous()
        state, _ = mlib.bdock_decide(state, snap(
            ut=480.0, mj_rendezvous_enabled=True, target_distance=5000.0))
        state, _ = mlib.bdock_decide(state, snap(
            ut=490.0, mj_rendezvous_enabled=False, target_distance=float("nan")))
        self.assertEqual(state.phase, mlib.BDOCK_RENDEZVOUS)

    def test_no_progress_gives_up(self):
        # Distance never beats the running minimum for rendezvous_noprogress_frames
        # (5) consecutive frames -> FLAKE.
        state = self._at_rendezvous()
        state, _ = mlib.bdock_decide(state, snap(
            ut=475.0, mj_rendezvous_enabled=True, target_distance=3000.0))  # min=3000
        for i in range(5):
            state, _ = mlib.bdock_decide(state, snap(
                ut=476.0 + i, mj_rendezvous_enabled=True, target_distance=3000.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(state.flake_phase, mlib.BDOCK_RENDEZVOUS)

    def test_no_progress_paused_while_node_pending(self):
        # Review follow-up 1 (flight-11): the no-progress detector is PAUSED
        # (counter reset each poll) while a maneuver node is pending -- the
        # rendezvous AP legitimately waits minutes for a burn window with the
        # distance flat. A flat distance WITH node_count > 0 must NEVER flake, even
        # across far more than rendezvous_noprogress_frames (5) polls; the phase
        # budget bounds slow-but-alive, not this watchdog.
        state = self._at_rendezvous()
        # altitude varies each poll (a live orbiting vessel) so the shared
        # frozen-telemetry detector never trips; only target_distance is flat.
        state, _ = mlib.bdock_decide(state, snap(
            ut=475.0, altitude=100000.0, mj_rendezvous_enabled=True,
            target_distance=3000.0, node_count=1))  # min=3000, node pending
        for i in range(5 * 4):  # 20 polls >> rendezvous_noprogress_frames=5
            state, _ = mlib.bdock_decide(state, snap(
                ut=476.0 + i, altitude=100000.0 + i, mj_rendezvous_enabled=True,
                target_distance=3000.0, node_count=1))
            self.assertFalse(state.done, "flaked at poll %d with a node pending" % i)
        self.assertEqual(state.phase, mlib.BDOCK_RENDEZVOUS)
        self.assertEqual(state.rendezvous_noprogress_count, 0)

    def test_no_progress_flakes_after_node_consumed(self):
        # Review follow-up 1: once the node is CONSUMED (node_count back to 0), the
        # no-progress watchdog resumes -- a flat distance then flakes at exactly
        # rendezvous_noprogress_frames (5) consecutive non-improving polls.
        state = self._at_rendezvous()
        # altitude varies each poll (a live vessel) so only the no-progress
        # watchdog can flake, never the frozen-telemetry detector.
        # Node pending, distance flat: counter stays 0 (paused).
        state, _ = mlib.bdock_decide(state, snap(
            ut=475.0, altitude=100000.0, mj_rendezvous_enabled=True,
            target_distance=3000.0, node_count=1))
        self.assertEqual(state.rendezvous_noprogress_count, 0)
        # Node consumed; establish the running minimum on the first no-node poll.
        state, _ = mlib.bdock_decide(state, snap(
            ut=476.0, altitude=100001.0, mj_rendezvous_enabled=True,
            target_distance=3000.0,
            node_count=0))  # min=3000, count=0 (first flat, not yet non-improving)
        self.assertFalse(state.done)
        # Five consecutive non-improving no-node polls -> FLAKE at the threshold.
        for i in range(5):
            self.assertFalse(state.done)
            state, _ = mlib.bdock_decide(state, snap(
                ut=477.0 + i, altitude=100002.0 + i, mj_rendezvous_enabled=True,
                target_distance=3000.0, node_count=0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(state.flake_phase, mlib.BDOCK_RENDEZVOUS)

    def test_rendezvous_budget_flakes(self):
        state = self._at_rendezvous()
        state, _ = mlib.bdock_decide(state, snap(
            ut=470.0 + 40000.0, mj_rendezvous_enabled=True, target_distance=5000.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)


class BDockMatchVelocityTests(unittest.TestCase):
    """MATCH-VELOCITY (flight-5): a bounded give-up (matchTimeoutSeconds), NaN
    rel-speed fail-closed, and a one-shot dropped-target re-acquire."""

    def _at_match(self):
        # Reach MATCH-VELOCITY (entered at ut 490 in the walk).
        state, _ = _bdock_walk_to(mlib.BDOCK_MATCH_VELOCITY)
        self.assertEqual(state.phase, mlib.BDOCK_MATCH_VELOCITY)
        return state

    def test_finite_rel_speed_below_floor_advances_to_dock(self):
        state = self._at_match()
        state, actions = mlib.bdock_decide(state, snap(ut=495.0, target_rel_speed=0.5))
        self.assertEqual(state.phase, mlib.BDOCK_DOCK)
        # Flight-9 stagger: entry abort + set-target only; the enable is deferred.
        self.assertIn(Action(mlib.ACTION_MJ_ABORT_NODE_EXEC), actions)
        self.assertIn(Action(mlib.ACTION_SET_TARGET_DOCKING_PORT), actions)
        self.assertNotIn(Action(mlib.ACTION_MJ_ENABLE_DOCKING, value=0.5), actions)
        self.assertTrue(state.dock_enable_pending)

    def test_rel_speed_above_floor_stays(self):
        state = self._at_match()
        state, actions = mlib.bdock_decide(state, snap(ut=495.0, target_rel_speed=8.0))
        self.assertEqual(state.phase, mlib.BDOCK_MATCH_VELOCITY)
        self.assertEqual(actions, [])

    def test_budget_flakes_with_named_reason(self):
        state = self._at_match()
        # Rel-speed stuck above the floor past matchTimeoutSeconds (600) -> FLAKE.
        state, actions = mlib.bdock_decide(
            state, snap(ut=490.0 + 601.0, target_rel_speed=8.5))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(state.flake_phase, mlib.BDOCK_MATCH_VELOCITY)
        verdict, reason = mlib.resolve_flight_verdict(state, [])
        self.assertEqual(verdict, mlib.MISSION_FLAKE)
        self.assertIn("MATCH-VELOCITY", reason)
        self.assertIn("did not reach rel-speed floor", reason)
        self.assertIn("8.5", reason)  # the last value rides the reason
        self.assertEqual(actions, [])

    def test_nan_rel_speed_never_completes_fail_closed(self):
        state = self._at_match()
        # NaN rel-speed for a couple frames must not complete (below-floor NaN
        # would falsely satisfy <= match_speed without the finite guard).
        for i in range(2):
            state, _ = mlib.bdock_decide(
                state, snap(ut=491.0 + i, target_rel_speed=float("nan")))
            self.assertEqual(state.phase, mlib.BDOCK_MATCH_VELOCITY)
        self.assertFalse(state.done)

    def test_dropped_target_reacquired_exactly_once(self):
        state = self._at_match()
        # K consecutive NaN frames -> one SET_TARGET re-acquire, latch set.
        actions_seen = []
        for i in range(mlib.DEFAULT_DEBOUNCE_K):
            state, a = mlib.bdock_decide(
                state, snap(ut=491.0 + i, target_rel_speed=float("nan")))
            actions_seen.append(a)
        self.assertTrue(state.match_retarget_done)
        self.assertEqual(actions_seen[-1], [Action(mlib.ACTION_SET_TARGET_VESSEL)])
        self.assertEqual(state.match_nan_streak, 0)  # reset after re-target
        # Further NaN frames NEVER re-target again (one-shot latch).
        for i in range(mlib.DEFAULT_DEBOUNCE_K + 1):
            state, a = mlib.bdock_decide(
                state, snap(ut=500.0 + i, target_rel_speed=float("nan")))
            self.assertNotIn(Action(mlib.ACTION_SET_TARGET_VESSEL), a)
        self.assertEqual(state.phase, mlib.BDOCK_MATCH_VELOCITY)

    def test_reacquire_then_finite_completes(self):
        state = self._at_match()
        for i in range(mlib.DEFAULT_DEBOUNCE_K):
            state, _ = mlib.bdock_decide(
                state, snap(ut=491.0 + i, target_rel_speed=float("nan")))
        self.assertTrue(state.match_retarget_done)
        # Target re-acquired -> a finite below-floor reading completes to DOCK.
        state, actions = mlib.bdock_decide(state, snap(ut=510.0, target_rel_speed=0.4))
        self.assertEqual(state.phase, mlib.BDOCK_DOCK)


class BDockDockTests(unittest.TestCase):
    def _at_dock(self):
        state, _ = _bdock_walk_to(mlib.BDOCK_DOCK)
        # Consume the flight-9 deferred-enable poll: DOCK entry armed
        # dock_enable_pending (port target set on the entry batch); the next DOCK
        # poll emits MJ_ENABLE_DOCKING once core.target has synced. Tests below
        # start from the docking-ready state (pending cleared).
        self.assertTrue(state.dock_enable_pending)
        state, enable_actions = mlib.bdock_decide(
            state, snap(ut=502.0, target_distance=90.0))
        self.assertEqual(enable_actions,
                         [Action(mlib.ACTION_MJ_ENABLE_DOCKING, value=0.5)])
        self.assertFalse(state.dock_enable_pending)
        return state

    # ---- the far-leg speed (dockFarSpeedMetersPerSec) ----

    def _far_dock(self, distance):
        state, _ = _bdock_walk_to(mlib.BDOCK_DOCK)
        state = replace(state, params=replace(state.params, dock_far_speed=1.0))
        return mlib.bdock_decide(state, snap(ut=502.0, target_distance=distance))

    def test_far_leg_enables_fast_then_drops_once_for_good(self):
        state, actions = self._far_dock(90.0)
        self.assertEqual([Action(mlib.ACTION_MJ_ENABLE_DOCKING, value=1.0)], actions)
        drop = Action(mlib.ACTION_MJ_SET_DOCKING_SPEED, value=0.5)
        seen = []
        for i, d in enumerate((60.0, 30.1, 30.0, 20.0, 35.0, 5.0)):
            state, actions = mlib.bdock_decide(state, snap(
                ut=503.0 + i, target_distance=d, mj_docking_enabled=True,
                docking_state="Ready"))
            seen.append(actions)
        self.assertEqual([[], [], [drop], [], [], []], seen)

    def test_far_leg_drops_on_an_unread_distance(self):
        state, _ = self._far_dock(90.0)
        _state, actions = mlib.bdock_decide(state, snap(
            ut=503.0, target_distance=float("nan"), mj_docking_enabled=True,
            docking_state="Ready"))
        self.assertEqual([Action(mlib.ACTION_MJ_SET_DOCKING_SPEED, value=0.5)], actions)

    def test_far_leg_starting_near_or_blind_uses_the_contact_speed(self):
        for d in (30.0, 12.0, float("nan")):
            _state, actions = self._far_dock(d)
            self.assertEqual([Action(mlib.ACTION_MJ_ENABLE_DOCKING, value=0.5)],
                             actions, d)

    def test_without_the_far_key_the_speed_never_changes(self):
        state = self._at_dock()
        for i, d in enumerate((60.0, 29.0, 5.0)):
            state, actions = mlib.bdock_decide(state, snap(
                ut=503.0 + i, target_distance=d, mj_docking_enabled=True,
                docking_state="Ready"))
            self.assertEqual([], actions)

    def test_the_lanes_that_arm_the_far_leg_keep_the_contact_speed(self):
        # Not armed: AST-3, LSD-5, RDK-0 (each has run its dock out of monopropellant
        # or budget), nor the lanes that dock from inside the far distance.
        found = []
        root = os.path.join(HARNESS_ROOT, "scenarios")
        for name in sorted(os.listdir(root)):
            if not name.endswith(".toml"):
                continue
            with open(os.path.join(root, name), "rb") as fh:
                p = (tomllib.load(fh).get("driver") or {}).get("missionParams") or {}
            if "dockFarSpeedMetersPerSec" in p:
                found.append(name)
                self.assertEqual((1.0, 0.5), (p["dockFarSpeedMetersPerSec"],
                                              p["dockSpeedMetersPerSec"]), name)
        self.assertEqual(["BDOCK-1-station-interceptor.toml",
                          "BDOCK-2-second-dock-harvest.toml",
                          "CI-9-chain-tip-dock.toml",
                          "RSC-15-dock-after-a-warp-of-40-days.toml",
                          "VN-10-dock-undock-dominant-rename.toml",
                          "VN-4-dock-undock-rename.toml"], found)

    def test_docked_and_latch_advances_to_transfer_with_t1(self):
        state = self._at_dock()
        state, _ = mlib.bdock_decide(state, snap(
            ut=510.0, mj_docking_enabled=True, docking_state="Docking"))
        self.assertTrue(state.docking_ever_enabled)
        state, actions = mlib.bdock_decide(state, snap(
            ut=520.0, mj_docking_enabled=False, docking_state="Docked"))
        self.assertEqual(state.phase, mlib.BDOCK_TRANSFER)
        self.assertTrue(state.docked_confirmed)
        self.assertTrue(state.current_transfer_started)
        self.assertIn(Action(mlib.ACTION_START_RESOURCE_TRANSFER, value=40.0,
                             text="LiquidFuel", limit=mlib.TRANSFER_DIR_DELIVER),
                      actions)

    def test_docked_without_latch_still_advances(self):
        # Review follow-up 4: the docked short-circuit completes on `docked` ALONE
        # (not docked AND latched_off). A docked pair whose AP never latched off
        # (docking_ever_enabled still False) must NOT be misrouted into the E1a
        # "enable never took" flake -- the pair IS mated, so complete to TRANSFER.
        state = self._at_dock()
        self.assertFalse(state.docking_ever_enabled)
        state, actions = mlib.bdock_decide(state, snap(
            ut=510.0, mj_docking_enabled=False, docking_state="Docked"))
        self.assertEqual(state.phase, mlib.BDOCK_TRANSFER)
        self.assertTrue(state.docked_confirmed)
        self.assertIn(Action(mlib.ACTION_MJ_DISABLE_DOCKING), actions)

    def test_docked_on_pending_enable_poll_does_not_reenable_ap(self):
        # Review follow-up 4 (the race the fix targets): a hard dock can land on
        # the SAME poll a retarget armed dock_enable_pending. The docked
        # short-circuit sits AHEAD of the pending-enable branch, so the pending
        # enable is DISCARDED (no ACTION_MJ_ENABLE_DOCKING re-issued onto a mated
        # pair -- an unguarded runner enable could throw and flake a won mission)
        # and the phase completes to TRANSFER.
        state = self._at_dock()
        # Arm dock_enable_pending exactly as a DOCK retarget would (flight-11
        # dropped-target recovery re-arms it), then read Docked on the same poll.
        state = mlib.replace(state, dock_enable_pending=True)
        state, actions = mlib.bdock_decide(state, snap(
            ut=512.0, mj_docking_enabled=True, docking_state="Docked"))
        self.assertEqual(state.phase, mlib.BDOCK_TRANSFER)
        self.assertFalse(state.dock_enable_pending)
        self.assertTrue(state.docked_confirmed)
        # No re-enable onto the docked pair; the AP is DISABLED and T1 starts.
        kinds = [a.kind for a in actions]
        self.assertNotIn(mlib.ACTION_MJ_ENABLE_DOCKING, kinds)
        self.assertIn(mlib.ACTION_MJ_DISABLE_DOCKING, kinds)
        self.assertIn(Action(mlib.ACTION_START_RESOURCE_TRANSFER, value=40.0,
                             text="LiquidFuel", limit=mlib.TRANSFER_DIR_DELIVER),
                      actions)

    def _at_dock_entry_docked(self):
        """DOCK entered by a craft that ALREADY read Docked (an already-mated
        internal pair): walk to MATCH-VELOCITY, then take the transition poll with
        docking_state="Docked" so dock_entry_docked latches True."""
        state, _ = _bdock_walk_to(mlib.BDOCK_MATCH_VELOCITY)
        state, _ = mlib.bdock_decide(state, snap(
            ut=500.0, target_rel_speed=0.5, docking_state="Docked",
            target_distance=90.0))
        self.assertEqual(state.phase, mlib.BDOCK_DOCK)
        self.assertTrue(state.dock_entry_docked)
        return state

    def test_docked_at_phase_entry_with_far_target_does_not_complete(self):
        # MINOR-5: _read_docking_state returns Docked when ANY port on the ACTIVE
        # vessel reads docked, so a craft carrying an already-mated internal pair
        # reads Docked from the first DOCK poll. Completing on `docked` alone would
        # finish BDOCK_DOCK instantly without ever meeting the Station. Entry-docked
        # + a far target port is NOT corroboration: the phase must keep flying.
        state = self._at_dock_entry_docked()
        state, actions = mlib.bdock_decide(state, snap(
            ut=502.0, mj_docking_enabled=False, docking_state="Docked",
            target_distance=90.0))
        self.assertEqual(state.phase, mlib.BDOCK_DOCK)
        self.assertFalse(state.docked_confirmed)
        # It falls through to the normal flow: the deferred enable is issued, so the
        # AP has to actually close on the target.
        self.assertIn(Action(mlib.ACTION_MJ_ENABLE_DOCKING, value=0.5), actions)

    def test_docked_at_phase_entry_with_target_at_zero_completes(self):
        # The other side of the same gate: a hard dock that landed on the very poll
        # that entered DOCK reads entry-docked, but the TARGET port is right there -
        # that IS a dock to the target, so the short-circuit completes.
        state = self._at_dock_entry_docked()
        state, actions = mlib.bdock_decide(state, snap(
            ut=502.0, mj_docking_enabled=False, docking_state="Docked",
            target_distance=0.4))
        self.assertEqual(state.phase, mlib.BDOCK_TRANSFER)
        self.assertTrue(state.docked_confirmed)
        self.assertIn(Action(mlib.ACTION_MJ_DISABLE_DOCKING), actions)

    def test_entry_docked_does_not_complete_merely_because_the_ap_ran(self):
        # docking_ever_enabled is deliberately NOT a corroboration disjunct:
        # enabling the AP latches it after one poll whether or not the AP achieved
        # anything, so an entry-docked craft would false-complete two polls later.
        state = self._at_dock_entry_docked()
        state, _ = mlib.bdock_decide(state, snap(
            ut=502.0, mj_docking_enabled=False, docking_state="Docked",
            target_distance=90.0))
        state, _ = mlib.bdock_decide(state, snap(
            ut=504.0, mj_docking_enabled=True, docking_state="Docked",
            target_distance=90.0, monopropellant=100.0))
        self.assertTrue(state.docking_ever_enabled)
        self.assertEqual(state.phase, mlib.BDOCK_DOCK)
        self.assertFalse(state.docked_confirmed)

    def test_monoprop_out_gives_up(self):
        state = self._at_dock()
        state, actions = mlib.bdock_decide(state, snap(
            ut=515.0, mj_docking_enabled=True, docking_state="Docking",
            monopropellant=0.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn(Action(mlib.ACTION_MJ_DISABLE_DOCKING), actions)

    def test_dock_budget_flakes_and_disables_ap(self):
        state = self._at_dock()
        state, actions = mlib.bdock_decide(state, snap(
            ut=500.0 + 700.0, mj_docking_enabled=True, docking_state="Docking",
            monopropellant=100.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn(Action(mlib.ACTION_MJ_DISABLE_DOCKING), actions)

    def test_dock_entry_aborts_node_exec_first(self):
        # Flight-8 prox-ops rule: MATCH-VELOCITY completion enters DOCK with the
        # node-exec abort as the FIRST action. Flight-9 stagger: no same-batch
        # enable. Flight-10: attitude hold (SAS + RCS) before the AP takes over.
        state, _ = _bdock_walk_to(mlib.BDOCK_MATCH_VELOCITY)
        state, actions = mlib.bdock_decide(state, snap(ut=495.0, target_rel_speed=0.5))
        self.assertEqual(state.phase, mlib.BDOCK_DOCK)
        self.assertEqual(actions, [
            Action(mlib.ACTION_MJ_ABORT_NODE_EXEC),
            Action(mlib.ACTION_SET_SAS),
            Action(mlib.ACTION_SET_RCS, value=1.0),
            Action(mlib.ACTION_SET_TARGET_DOCKING_PORT)])
        self.assertNotIn(Action(mlib.ACTION_MJ_ENABLE_DOCKING, value=0.5), actions)

    def test_dock_entry_then_next_step_enables(self):
        # Flight-9 stagger contract: DOCK entry sets the port target + arms the
        # deferred enable (MechJeb's core.target syncs on its NEXT Update, so a
        # same-batch enable makes the AP's first Drive tick see the OLD vessel
        # target and NRE). The enable arrives as the SOLE action on the FOLLOWING
        # step, pending cleared.
        state, _ = _bdock_walk_to(mlib.BDOCK_MATCH_VELOCITY)
        state, entry = mlib.bdock_decide(state, snap(ut=495.0, target_rel_speed=0.5))
        self.assertEqual(state.phase, mlib.BDOCK_DOCK)
        self.assertEqual(entry, [
            Action(mlib.ACTION_MJ_ABORT_NODE_EXEC),
            Action(mlib.ACTION_SET_SAS),
            Action(mlib.ACTION_SET_RCS, value=1.0),
            Action(mlib.ACTION_SET_TARGET_DOCKING_PORT)])
        self.assertTrue(state.dock_enable_pending)
        # Next poll: the enable is the SOLE action; no re-target, no double enable.
        state, nxt = mlib.bdock_decide(state, snap(ut=496.0, target_distance=90.0))
        self.assertEqual(nxt, [Action(mlib.ACTION_MJ_ENABLE_DOCKING, value=0.5)])
        self.assertFalse(state.dock_enable_pending)
        self.assertEqual(state.phase, mlib.BDOCK_DOCK)

    def test_dropped_target_first_reacquire_staggers_enable(self):
        state = self._at_dock()
        # Engage the docking AP (sets docking_ever_enabled), target still readable.
        state, _ = mlib.bdock_decide(state, snap(
            ut=505.0, mj_docking_enabled=True, docking_state="Docking",
            target_distance=50.0))
        self.assertTrue(state.docking_ever_enabled)
        # Target goes null: K consecutive NaN-distance frames -> a re-target that
        # SETS the port only (flight-9 stagger) + arms the deferred enable.
        actions_seen = []
        for i in range(mlib.DEFAULT_DEBOUNCE_K):
            state, a = mlib.bdock_decide(state, snap(
                ut=510.0 + i, mj_docking_enabled=True, docking_state="Docking",
                target_distance=float("nan"), monopropellant=100.0))
            actions_seen.append(a)
        self.assertEqual(state.dock_retarget_count, 1)
        self.assertEqual(actions_seen[-1], [Action(mlib.ACTION_SET_TARGET_DOCKING_PORT)])
        self.assertTrue(state.dock_enable_pending)
        self.assertEqual(state.dock_nan_streak, 0)  # reset after re-target
        # The deferred enable lands on the next poll as the SOLE action.
        state, enable = mlib.bdock_decide(state, snap(
            ut=515.0, mj_docking_enabled=True, docking_state="Docking",
            target_distance=float("nan"), monopropellant=100.0))
        self.assertEqual(enable, [Action(mlib.ACTION_MJ_ENABLE_DOCKING, value=0.5)])
        self.assertFalse(state.dock_enable_pending)

    def test_dropped_target_rearm_bounded_at_max(self):
        # Flight-11: the retarget is RE-ARMABLE, bounded at BDOCK_DOCK_MAX_RETARGETS
        # (one-shot was too stingy if KSP clears the port repeatedly).
        state = self._at_dock()
        state, _ = mlib.bdock_decide(state, snap(
            ut=505.0, mj_docking_enabled=True, docking_state="Docking",
            target_distance=50.0))
        retargets = 0
        ut = 510.0
        for _ in range((mlib.BDOCK_DOCK_MAX_RETARGETS + 2) * (mlib.DEFAULT_DEBOUNCE_K + 1)):
            state, a = mlib.bdock_decide(state, snap(
                ut=ut, altitude=ut, mj_docking_enabled=True, docking_state="Docking",
                target_distance=float("nan"), monopropellant=100.0))
            ut += 1.0
            if Action(mlib.ACTION_SET_TARGET_DOCKING_PORT) in a:
                retargets += 1
                # Consume the staggered deferred enable.
                state, _ = mlib.bdock_decide(state, snap(
                    ut=ut, altitude=ut, mj_docking_enabled=True, docking_state="Docking",
                    target_distance=float("nan"), monopropellant=100.0))
                ut += 1.0
            if state.done:
                break
        self.assertEqual(retargets, mlib.BDOCK_DOCK_MAX_RETARGETS)
        self.assertEqual(state.dock_retarget_count, mlib.BDOCK_DOCK_MAX_RETARGETS)

    def test_nan_distance_never_docks_fail_closed(self):
        state = self._at_dock()
        state, _ = mlib.bdock_decide(state, snap(
            ut=505.0, mj_docking_enabled=True, docking_state="Docking",
            target_distance=float("nan")))
        # NaN distance + not Docked -> never completes (docked gate reads state).
        state, _ = mlib.bdock_decide(state, snap(
            ut=506.0, mj_docking_enabled=False, docking_state="Ready",
            target_distance=float("nan"), monopropellant=100.0))
        self.assertEqual(state.phase, mlib.BDOCK_DOCK)
        self.assertFalse(state.done)

    # ---- Liveness watchdogs (flight-11 centerpiece): a dead AP never rides the
    # budget; it fails in seconds-to-minutes with a named reason. ----

    def test_enable_never_took_reissues_once_then_flakes(self):
        # E1a: the deferred enable was emitted (consumed by _at_dock) but
        # mj_docking_enabled never becomes True. After K polls re-emit ONCE; after
        # another K still not enabled -> fast FLAKE, distinctly named.
        state = self._at_dock()
        ut = 505.0
        reissued = False
        # altitude=ut keeps the frozen-telemetry signature advancing (a live craft
        # jitters its orbit every frame; a constant sig would trip vessel-lost).
        for _ in range(mlib.BDOCK_DOCK_LIVENESS_K):
            state, a = mlib.bdock_decide(state, snap(
                ut=ut, altitude=ut, mj_docking_enabled=False))
            ut += 1.0
            if Action(mlib.ACTION_MJ_ENABLE_DOCKING, value=0.5) in a:
                reissued = True
        self.assertTrue(reissued)
        self.assertTrue(state.dock_enable_reissued)
        self.assertFalse(state.done)
        for _ in range(mlib.BDOCK_DOCK_LIVENESS_K):
            state, a = mlib.bdock_decide(state, snap(
                ut=ut, altitude=ut, mj_docking_enabled=False))
            ut += 1.0
            if state.done:
                break
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        _, reason = mlib.resolve_flight_verdict(state, [])
        self.assertIn("enable did not take", reason)
        self.assertIn(Action(mlib.ACTION_MJ_DISABLE_DOCKING), a)

    def test_died_mid_approach_reenables_once_then_flakes(self):
        # E1b: the AP ran (docking_ever_enabled) then went disabled without
        # docking. After K polls re-enable ONCE (re-target first); if it dies
        # again -> fast FLAKE, distinctly named ("benched/NRE?").
        state = self._at_dock()
        state, _ = mlib.bdock_decide(state, snap(
            ut=505.0, mj_docking_enabled=True, docking_state="Docking",
            target_distance=50.0))
        self.assertTrue(state.docking_ever_enabled)
        ut = 506.0
        reenabled = False
        for _ in range(mlib.BDOCK_DOCK_LIVENESS_K):
            state, a = mlib.bdock_decide(state, snap(
                ut=ut, altitude=ut, mj_docking_enabled=False, docking_state="Docking",
                target_distance=50.0, monopropellant=100.0))
            ut += 1.0
            if Action(mlib.ACTION_SET_TARGET_DOCKING_PORT) in a:
                reenabled = True
        self.assertTrue(reenabled)
        self.assertTrue(state.dock_reenabled_after_death)
        # Consume the staggered deferred enable.
        state, _ = mlib.bdock_decide(state, snap(
            ut=ut, altitude=ut, mj_docking_enabled=False, docking_state="Docking",
            target_distance=50.0, monopropellant=100.0))
        ut += 1.0
        for _ in range(mlib.BDOCK_DOCK_LIVENESS_K):
            state, a = mlib.bdock_decide(state, snap(
                ut=ut, altitude=ut, mj_docking_enabled=False, docking_state="Docking",
                target_distance=50.0, monopropellant=100.0))
            ut += 1.0
            if state.done:
                break
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        _, reason = mlib.resolve_flight_verdict(state, [])
        self.assertIn("benched/NRE", reason)

    def test_progress_watchdog_flakes_when_all_flat(self):
        # E2: the AP is ENABLED but distance/monoprop/angvel are all flat for
        # dock_no_progress_seconds -> a dead/inert AP -> fast FLAKE, named.
        state = self._at_dock()
        p = state.params
        # First frame establishes the minima (improves from inf) + starts the clock.
        state, _ = mlib.bdock_decide(state, snap(
            ut=505.0, mj_docking_enabled=True, docking_state="Docking",
            target_distance=80.0, monopropellant=50.0, angular_velocity=0.5))
        self.assertFalse(state.done)
        # Everything flat past the window -> flake (well inside the dock budget).
        state, a = mlib.bdock_decide(state, snap(
            ut=505.0 + p.dock_no_progress_seconds + 2.0, mj_docking_enabled=True,
            docking_state="Docking", target_distance=80.0, monopropellant=50.0,
            angular_velocity=0.5))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        _, reason = mlib.resolve_flight_verdict(state, [])
        self.assertIn("no observable progress", reason)
        self.assertIn(Action(mlib.ACTION_MJ_DISABLE_DOCKING), a)

    def test_progress_watchdog_resets_on_closing_distance(self):
        # A closing distance is progress: the watchdog never fires while the AP is
        # actually approaching, even well past dock_no_progress_seconds.
        state = self._at_dock()
        p = state.params
        dist = 400.0
        ut = 505.0
        for _ in range(int(p.dock_no_progress_seconds) + 40):
            state, _ = mlib.bdock_decide(state, snap(
                ut=ut, altitude=ut, mj_docking_enabled=True, docking_state="Docking",
                target_distance=dist, monopropellant=50.0, angular_velocity=0.5))
            self.assertFalse(state.done, "closing distance must not flake")
            dist -= 2.0  # closing
            ut += 1.0
        self.assertEqual(state.phase, mlib.BDOCK_DOCK)


class BDockTransferUndockTests(unittest.TestCase):
    def _at_transfer(self):
        state, _ = _bdock_walk_to(mlib.BDOCK_TRANSFER)
        return state

    def test_t1_completion_starts_t2(self):
        state = self._at_transfer()
        self.assertEqual(state.transfers_done, 0)
        state, actions = mlib.bdock_decide(state, snap(
            ut=525.0, transfer_complete=True, vessel_count=1))
        self.assertEqual(state.transfers_done, 1)
        self.assertEqual(state.phase, mlib.BDOCK_TRANSFER)
        self.assertEqual(actions, [Action(mlib.ACTION_START_RESOURCE_TRANSFER,
                                          value=15.0, text="MonoPropellant",
                                          limit=mlib.TRANSFER_DIR_PICKUP)])

    def test_t2_completion_undocks(self):
        state = self._at_transfer()
        state, _ = mlib.bdock_decide(state, snap(ut=525.0, transfer_complete=True,
                                                 vessel_count=1))
        state, actions = mlib.bdock_decide(state, snap(
            ut=530.0, transfer_complete=True, vessel_count=1))
        self.assertEqual(state.transfers_done, 2)
        self.assertEqual(state.phase, mlib.BDOCK_UNDOCK)
        self.assertEqual(state.undock_baseline_vessel_count, 1)
        self.assertEqual(actions, [Action(mlib.ACTION_UNDOCK)])

    def test_transfer_budget_flakes(self):
        state = self._at_transfer()
        # transfer never completes; TRANSFER budget = 2 * transfer_timeout = 240 s.
        state, _ = mlib.bdock_decide(state, snap(ut=520.0 + 250.0, transfer_complete=False))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)

    def test_transfer_stall_flakes_fast_with_named_reason(self):
        # Flight-11 liveness: transfer_amount flat for BDOCK_TRANSFER_STALL_FRAMES
        # (dry source / full dest) flakes FAST -- well inside the 240 s budget --
        # with a distinctly named reason.
        state = self._at_transfer()
        ut = 521.0
        for _ in range(mlib.BDOCK_TRANSFER_STALL_FRAMES + 2):
            state, _ = mlib.bdock_decide(state, snap(
                ut=ut, transfer_complete=False, transfer_amount=0.0))
            ut += 1.0
            if state.done:
                break
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        # Fast: flaked far below the 240 s transfer budget.
        self.assertLess(ut - 520.0, 100.0)
        _, reason = mlib.resolve_flight_verdict(state, [])
        self.assertIn("transfer stalled", reason)

    def test_undock_split_requires_vessel_count_increase_and_not_docked(self):
        state = self._at_transfer()
        state, _ = mlib.bdock_decide(state, snap(ut=525.0, transfer_complete=True,
                                                 vessel_count=1))
        state, _ = mlib.bdock_decide(state, snap(ut=530.0, transfer_complete=True,
                                                 vessel_count=1))
        self.assertEqual(state.phase, mlib.BDOCK_UNDOCK)
        # MINOR 10: vessel_count increase AND state != Docked. Count same + still
        # Docked -> no split.
        state, _ = mlib.bdock_decide(state, snap(ut=531.0, vessel_count=1,
                                                 docking_state="Docked"))
        self.assertEqual(state.phase, mlib.BDOCK_UNDOCK)
        # Count increased + not Docked -> TERMINAL.
        state, actions = mlib.bdock_decide(state, snap(ut=532.0, vessel_count=2,
                                                       docking_state="Ready"))
        self.assertEqual(state.phase, mlib.BDOCK_TERMINAL)
        self.assertTrue(state.undock_confirmed)
        self.assertEqual(actions, [Action(mlib.ACTION_CANCEL_WARP)])

    def test_undock_split_is_confirmed_by_the_part_channel(self):
        # An unrelated vessel vanishing on the undock frame cancels the count
        # bump; the active vessel's own part count still fell.
        state = self._at_transfer()
        state, _ = mlib.bdock_decide(state, snap(
            ut=525.0, transfer_complete=True, vessel_count=3, part_count=56))
        state, _ = mlib.bdock_decide(state, snap(
            ut=530.0, transfer_complete=True, vessel_count=3, part_count=56))
        self.assertEqual(state.phase, mlib.BDOCK_UNDOCK)
        self.assertEqual(state.undock_baseline_part_count, 56)
        # Fewer parts but the port still reads Docked -> not yet.
        state, _ = mlib.bdock_decide(state, snap(
            ut=531.0, vessel_count=3, part_count=28, docking_state="Docked"))
        self.assertEqual(state.phase, mlib.BDOCK_UNDOCK)
        # Parts flat, port Ready -> the soft-evidence rule is unchanged.
        state, _ = mlib.bdock_decide(state, snap(
            ut=532.0, vessel_count=3, part_count=56, docking_state="Ready"))
        self.assertEqual(state.phase, mlib.BDOCK_UNDOCK)
        # Unread part count -> never.
        state, _ = mlib.bdock_decide(state, snap(
            ut=533.0, vessel_count=3, docking_state="Ready"))
        self.assertEqual(state.phase, mlib.BDOCK_UNDOCK)
        state, _ = mlib.bdock_decide(state, snap(
            ut=534.0, vessel_count=3, part_count=28, docking_state="Ready"))
        self.assertEqual(state.phase, mlib.BDOCK_TERMINAL)
        self.assertTrue(state.undock_confirmed)

    def test_undock_ready_alone_is_soft_evidence(self):
        # Ready with NO count increase is soft evidence only (the port lingers
        # Undocking inside ReengageDistance) -> no split.
        state = self._at_transfer()
        state, _ = mlib.bdock_decide(state, snap(ut=525.0, transfer_complete=True,
                                                 vessel_count=1))
        state, _ = mlib.bdock_decide(state, snap(ut=530.0, transfer_complete=True,
                                                 vessel_count=1))
        state, _ = mlib.bdock_decide(state, snap(ut=531.0, vessel_count=1,
                                                 docking_state="Ready"))
        self.assertEqual(state.phase, mlib.BDOCK_UNDOCK)


class BDockLossTests(unittest.TestCase):
    def test_vessel_lost_terminal_outside_int_launch(self):
        state, _ = _bdock_walk_to(mlib.BDOCK_STATION_ASCENT)
        state, _ = mlib.bdock_decide(state, snap(ut=50.0, vessel_lost=True))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("vessel-lost", state.loss_reason)

    def test_vessel_lost_during_int_launch_is_transient(self):
        # Reach INT-LAUNCH, then a vessel_lost mid-reload must NOT terminate.
        state, _ = _bdock_walk_to(mlib.BDOCK_STATION_COMMIT)
        state, _ = mlib.bdock_decide(state, snap(ut=161.0, seam_commit_result="OK"))
        self.assertEqual(state.phase, mlib.BDOCK_INT_LAUNCH)
        state, _ = mlib.bdock_decide(state, snap(ut=165.0, vessel_lost=True))
        self.assertFalse(state.done)
        self.assertEqual(state.phase, mlib.BDOCK_INT_LAUNCH)

    def test_frozen_telemetry_terminal_in_flight_phase(self):
        state, _ = _bdock_walk_to(mlib.BDOCK_STATION_ASCENT)
        # Feed frozen_sample_limit (10) bit-identical airborne frames at 1x.
        for i in range(12):
            state, _ = mlib.bdock_decide(state, snap(
                ut=200.0 + i, altitude=5000.0, apoapsis=50000.0, periapsis=1000.0,
                vertical_speed=100.0))
            if state.done:
                break
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)


class BDockAssertionTests(unittest.TestCase):
    def test_all_met_on_full_terminal(self):
        state, _ = _bdock_walk_to(mlib.BDOCK_TERMINAL)
        outs = mlib.evaluate_bdock_assertions(
            [], BDOCK_PARAMS,
            phases_reached=state.phases_reached, state=state)
        self.assertEqual([o.name for o in outs],
                         ["reachedStationOrbit", "stationSeparated",
                          "reachedInterceptorOrbit", "interceptorSeparated",
                          "docked", "transfersComplete", "undocked"])
        self.assertTrue(mlib.all_assertions_met(outs))

    def test_docked_unmet_without_evidence(self):
        # Phase reached but docked_confirmed False (fail-closed) -> unmet.
        class _S:
            docked_confirmed = False
            transfers_done = 0
            undock_confirmed = False
        outs = mlib.evaluate_bdock_assertions(
            [], BDOCK_PARAMS,
            phases_reached=(mlib.BDOCK_DOCK,), state=_S())
        docked = next(o for o in outs if o.name == "docked")
        self.assertFalse(docked.met)

    def test_transfers_unmet_with_one(self):
        class _S:
            docked_confirmed = True
            transfers_done = 1
            undock_confirmed = False
        outs = mlib.evaluate_bdock_assertions(
            [], BDOCK_PARAMS,
            phases_reached=(mlib.BDOCK_DOCK, mlib.BDOCK_TRANSFER), state=_S())
        transfers = next(o for o in outs if o.name == "transfersComplete")
        self.assertFalse(transfers.met)
        self.assertEqual(transfers.value, 1)


class BDockParamTests(unittest.TestCase):
    def test_params_from_dict_reads_all_keys(self):
        p = mlib.bdock_params_from_dict({
            "stationApoapsisMeters": 111000, "interceptorApoapsisMeters": 91000,
            "approachDistanceMeters": 120, "transferAmountLf": 42,
            "transferAmountMp": 16, "maxPhasingOrbits": 6,
        })
        self.assertEqual(p.station_apoapsis, 111000.0)
        self.assertEqual(p.interceptor_apoapsis, 91000.0)
        self.assertEqual(p.approach_distance, 120.0)
        self.assertEqual(p.transfer_amount_lf, 42.0)
        self.assertEqual(p.transfer_amount_mp, 16.0)
        self.assertEqual(p.max_phasing_orbits, 6.0)

    def test_forge_params_from_dict_defaults_crew_none(self):
        p = mlib.forge_params_from_dict({"craftName": "Kerbal X"})
        self.assertEqual(p.craft_name, "Kerbal X")
        self.assertIsNone(p.crew_names)
        self.assertEqual(p.launch_site, "LaunchPad")

    def test_forge_params_from_dict_parses_named_crew(self):
        # The EVA-3 3-crew pad fixture passes crewNames (a list of kerbal names);
        # forge_params_from_dict must carry it as a tuple onto the launch Action.
        p = mlib.forge_params_from_dict({
            "craftName": "Kerbal X",
            "crewNames": ["Valentina Kerman", "Bob Kerman", "Bill Kerman"],
        })
        self.assertEqual(p.crew_names,
                         ("Valentina Kerman", "Bob Kerman", "Bill Kerman"))

    def test_forge_decide_threads_launch_site_and_named_crew(self):
        # The launch Action must carry launch_site + crew (by NAME) so the runner
        # threads both into sc.launch_vessel; an empty/None crewNames stays None
        # (runner sends crew=[] = default manifest).
        params = mlib.ForgeParams(
            craft_name="Kerbal X", launch_site="LaunchPad",
            crew_names=("Valentina Kerman", "Bob Kerman", "Bill Kerman"),
            launch_timeout=120.0, settle_debounce=3)
        state = mlib.forge_initial_state(params)
        _, actions = mlib.forge_decide(state, snap(ut=0.0))
        self.assertEqual(actions, [Action(
            mlib.ACTION_LAUNCH_VESSEL, text="Kerbal X",
            launch_site="LaunchPad",
            crew=("Valentina Kerman", "Bob Kerman", "Bill Kerman"))])


class BDockPortResolutionTests(unittest.TestCase):
    """Pure helpers behind the flight-13 LIVE port/state resolution (the runner
    reads the live kRPC states and applies these)."""

    def test_pick_ready_port_prefers_first_ready(self):
        self.assertEqual(mlib.pick_ready_port_index(["docked", "ready", "ready"]), 1)

    def test_pick_ready_port_case_insensitive(self):
        self.assertEqual(mlib.pick_ready_port_index(["Docked", "READY"]), 1)

    def test_pick_ready_port_falls_back_to_first_when_none_ready(self):
        self.assertEqual(mlib.pick_ready_port_index(["docked", "docking"]), 0)

    def test_pick_ready_port_none_when_empty(self):
        self.assertIsNone(mlib.pick_ready_port_index([]))
        self.assertIsNone(mlib.pick_ready_port_index(None))

    def test_normalize_docking_state_pascalcases(self):
        self.assertEqual(mlib.normalize_docking_state("docked"), "Docked")
        self.assertEqual(mlib.normalize_docking_state("pre_attached"), "PreAttached")
        self.assertEqual(mlib.normalize_docking_state("ready"), mlib.DOCKING_STATE_READY)

    def test_normalize_docking_state_empty_is_failclosed(self):
        self.assertEqual(mlib.normalize_docking_state(""), "")
        self.assertEqual(mlib.normalize_docking_state(None), "")


# ---------------------------------------------------------------------------
# ORBIT-mission tail (B11 Mun / B12 Minmus): capture -> park -> commit-in-
# foreign-SOI. The SAME B5 machine with captureEnabled on, so the first test
# below is the byte-identical-flyby proof and everything after it exercises a
# branch that is unreachable without the flag.
# ---------------------------------------------------------------------------

B11_PARAMS = mlib.B5Params(
    target_apoapsis=80000.0,
    target_periapsis=80000.0,
    apo_error=5000.0,
    peri_error=5000.0,
    ascent_timeout=420.0,
    circularize_timeout=300.0,
    target_body="Mun",
    home_body="Kerbin",
    transfer_min_apoapsis=10_000_000.0,
    course_correct_periapsis=250000.0,
    plan_timeout=300.0,
    plan_retry_seconds=10.0,
    transfer_burn_timeout=4000.0,
    coast_timeout=400_000.0,
    flyby_timeout=300_000.0,
    coast_warp_factor=6,
    flyby_warp_factor=5,
    target_periapsis_floor=10000.0,
    capture_enabled=True,
    capture_plan_timeout=300.0,
    capture_burn_timeout=60000.0,
    park_min_periapsis=15000.0,
    park_max_apoapsis=2_000_000.0,
    park_max_eccentricity=0.25,
    park_max_angular_velocity=0.05,
    park_situations=("ORBITING",),
    park_dwell=180.0,
    park_debounce=3,
    park_timeout=600.0,
    commit_timeout=300.0,
    # Pre-policy shape: the mission warp policy (2026-10-01) is pinned by its
    # own cells (MissionWarpPolicy*Tests), so these fixtures keep the 1x park.
    park_physics_warp=False,
)


def _b11_state(phase, **overrides):
    """A capture-enabled B5State pinned in ``phase`` with phase_entry_ut=0."""
    base = mlib.b5_initial_state(B11_PARAMS)
    fields = {**base.__dict__, "phase": phase, "phase_entry_ut": 0.0}
    fields.update(overrides)
    return base.__class__(**fields)


def _parked(**kw):
    """A snapshot that satisfies every PARK conjunct unless overridden."""
    base = dict(ut=100.0, body="Mun", situation="ORBITING", altitude=1_000_000.0,
                apoapsis=1_010_000.0, periapsis=990_000.0, eccentricity=0.01,
                angular_velocity=0.001)
    base.update(kw)
    return snap(**base)


class B5CaptureDefaultsPreserveFlybyTests(unittest.TestCase):
    """The whole ORBIT tail is param-gated: with the flyby defaults NONE of it
    is reachable, so B5/B6/B7 keep their proven behavior. Guards a capture
    branch leaking into the live-proven flyby machine."""

    def test_capture_params_default_off(self):
        p = mlib.b5_params_from_dict({})
        self.assertFalse(p.capture_enabled)
        self.assertEqual(p.park_max_apoapsis, 0.0)
        self.assertEqual(p.park_min_periapsis, 0.0)

    def test_flyby_return_terminal_unchanged_when_capture_off(self):
        """B5's TARGET-FLYBY -> RETURN success terminal still fires on the home
        body with capture off (the capture branch must not steal it)."""
        state = _b5_state(mlib.B5_TARGET_FLYBY)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, body="Kerbin",
                                              altitude=4_000_000.0))
        self.assertEqual(state.phase, mlib.B5_RETURN)
        self.assertTrue(state.done)
        self.assertIsNone(state.verdict)

    def test_flyby_assertions_unchanged_when_capture_off(self):
        """The flyby evaluator still returns exactly its four rows (including
        returnedToHome) when capture is off, whatever state is passed."""
        outcomes = mlib.evaluate_b5_assertions(
            [], B5_PARAMS,
            phases_reached=(mlib.B5_ORBIT, mlib.B5_TARGET_FLYBY, mlib.B5_RETURN),
            min_target_altitude=60000.0, state=_b5_state(mlib.B5_RETURN))
        self.assertEqual([o.name for o in outcomes],
                         ["reachedOrbit", "reachedTargetSoi",
                          "flybyPeriapsisFloor", "returnedToHome"])
        self.assertTrue(all(o.met for o in outcomes))


class B5CaptureArmingTests(unittest.TestCase):
    """TARGET-FLYBY in capture mode: arm PLAN-CAPTURE on a debounced run of
    in-SOI frames with an ABOVE-SURFACE periapsis, never warp toward the SOI
    exit, and treat a return-body reading as the deterministic failure."""

    def test_debounced_arming_enters_plan_capture_with_the_plan_action(self):
        state = _b11_state(mlib.B5_TARGET_FLYBY)
        frame = snap(ut=10.0, body="Mun", altitude=2_000_000.0,
                     periapsis=900_000.0, time_to_periapsis=5000.0)
        for i in range(mlib.CAPTURE_ARM_DEBOUNCE_FRAMES - 1):
            state, actions = mlib.b5_decide(state, frame)
            self.assertEqual(state.phase, mlib.B5_TARGET_FLYBY, i)
            self.assertEqual(state.capture_arm_streak, i + 1)
            self.assertEqual(state.capture_unarmed_streak, 0)
        state, actions = mlib.b5_decide(state, frame)
        self.assertEqual(state.phase, mlib.B5_PLAN_CAPTURE)
        self.assertIn(mlib.ACTION_MJ_PLAN_CAPTURE, [a.kind for a in actions])
        # The arming streak is cleared on entry so a later re-entry re-earns it.
        self.assertEqual(state.capture_arm_streak, 0)

    def test_sub_surface_periapsis_never_arms_the_capture(self):
        """An impact trajectory must NOT arm a capture: the impact-certain
        terminal owns that outcome. Guards a capture plan being issued for an
        arrival that is going to hit the ground."""
        state = _b11_state(mlib.B5_TARGET_FLYBY)
        for _ in range(mlib.CAPTURE_ARM_DEBOUNCE_FRAMES + 3):
            state, actions = mlib.b5_decide(
                state, snap(ut=10.0, body="Mun", altitude=2_000_000.0,
                            periapsis=-20000.0, time_to_periapsis=5000.0))
            self.assertNotIn(mlib.ACTION_MJ_PLAN_CAPTURE, [a.kind for a in actions])
        self.assertEqual(state.phase, mlib.B5_TARGET_FLYBY)
        self.assertEqual(state.capture_arm_streak, 0)

    def test_nan_periapsis_fails_closed(self):
        state = _b11_state(mlib.B5_TARGET_FLYBY)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, body="Mun",
                                              altitude=2_000_000.0,
                                              periapsis=float("nan"),
                                              time_to_periapsis=5000.0))
        self.assertEqual(state.capture_arm_streak, 0)

    def test_arming_requires_periapsis_still_ahead(self):
        """B12 flight 3 armed AFTER periapsis (alt 41,609 m, vspeed +92 m/s,
        already climbing away) and produced a 325 x 5.3 km graze. An
        above-surface periapsis reading alone cannot see which SIDE of
        periapsis the craft is on; the clock can."""
        state = _b11_state(mlib.B5_TARGET_FLYBY)
        for _ in range(mlib.CAPTURE_ARM_DEBOUNCE_FRAMES + 2):
            state, actions = mlib.b5_decide(
                state, snap(ut=10.0, body="Mun", altitude=41_609.0,
                            vertical_speed=92.0, periapsis=41_000.0,
                            time_to_periapsis=-120.0))
            self.assertNotIn(mlib.ACTION_MJ_PLAN_CAPTURE,
                             [a.kind for a in actions])
        self.assertEqual(state.phase, mlib.B5_TARGET_FLYBY)
        self.assertEqual(state.capture_arm_streak, 0)


class CaptureArmFailureClassifierTests(unittest.TestCase):
    """mlib.classify_capture_arm_failure: the three shapes need three DIFFERENT
    operator responses, so 'capture-never-armed' alone is not enough."""

    def test_non_finite_reads_are_a_dark_clock_not_a_bad_trajectory(self):
        for pe, ttpe in ((float("nan"), 500.0), (900_000.0, float("nan")),
                         (float("nan"), float("nan")),
                         (float("inf"), 500.0)):
            self.assertEqual(mlib.classify_capture_arm_failure(pe, ttpe),
                             mlib.CAPTURE_ARM_BLIND, (pe, ttpe))

    def test_sub_surface_periapsis(self):
        self.assertEqual(mlib.classify_capture_arm_failure(-20_000.0, 500.0),
                         mlib.CAPTURE_ARM_SUBSURFACE)
        # A grazing zero is sub-surface too (the arming gate wants pe > 0).
        self.assertEqual(mlib.classify_capture_arm_failure(0.0, 500.0),
                         mlib.CAPTURE_ARM_SUBSURFACE)

    def test_past_periapsis(self):
        self.assertEqual(mlib.classify_capture_arm_failure(41_000.0, -120.0),
                         mlib.CAPTURE_ARM_PAST_PERIAPSIS)
        self.assertEqual(mlib.classify_capture_arm_failure(41_000.0, 0.0),
                         mlib.CAPTURE_ARM_PAST_PERIAPSIS)

    def test_a_ready_frame_classifies_ready(self):
        """The classifier and the arming gate must agree: a frame the gate
        would ACCEPT must not classify as a failure shape."""
        self.assertEqual(mlib.classify_capture_arm_failure(900_000.0, 5000.0),
                         mlib.CAPTURE_ARM_READY)

    def test_every_verdict_has_an_operator_hint(self):
        for verdict in (mlib.CAPTURE_ARM_BLIND, mlib.CAPTURE_ARM_SUBSURFACE,
                        mlib.CAPTURE_ARM_PAST_PERIAPSIS,
                        mlib.CAPTURE_ARM_READY):
            self.assertTrue(mlib._CAPTURE_ARM_FAILURE_HINT.get(verdict),
                            verdict)


class CaptureNeverArmedLivenessTests(unittest.TestCase):
    """LIVENESS: with the periapsis clock dark, capture-mode TARGET-FLYBY had
    NO bound short of the wall reaper -- the warp refuses to arm (correctly),
    the arming gate fails closed, the impact terminal needs a FINITE
    sub-surface periapsis, and flybyTimeoutSeconds is 300,000+ GAME seconds."""

    def _dark(self, **kw):
        """The reviewer's replayed shape: a descending in-SOI arrival whose
        periapsis clock reads NaN."""
        base = dict(ut=10.0, body="Mun", altitude=1_500_000.0,
                    vertical_speed=-300.0, periapsis=float("nan"),
                    time_to_periapsis=float("nan"))
        base.update(kw)
        return snap(**base)

    def test_a_dark_clock_no_longer_idles_to_the_wall(self):
        state = _b11_state(mlib.B5_TARGET_FLYBY)
        for i in range(mlib.CAPTURE_NEVER_ARMED_FRAMES - 1):
            state, actions = mlib.b5_decide(state, self._dark(ut=10.0 + i))
            self.assertFalse(state.done, i)
            self.assertEqual(state.capture_unarmed_streak, i + 1)
        state, actions = mlib.b5_decide(state, self._dark(ut=9000.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("capture-never-armed", state.flake_reason)
        self.assertIn(mlib.CAPTURE_ARM_BLIND, state.flake_reason)
        self.assertIn("read_periapsis=True", state.flake_reason)
        verdict, reason = mlib.resolve_flight_verdict(state, [])
        self.assertIn("capture-never-armed", reason)

    def test_the_message_distinguishes_a_bad_trajectory_from_a_dark_clock(self):
        """Sub-surface and past-periapsis are FLIGHT outcomes; a dark clock is
        a MACHINE fault. Naming them identically would send an operator to the
        wrong half of the system.

        Sub-surface additionally differs in VERDICT CLASS -- it is deterministic
        so it reds as ASSERT-FAIL and carries loss_reason, not flake_reason --
        which is why that half reads a different field here."""
        state = _b11_state(mlib.B5_TARGET_FLYBY)
        # Sub-surface at HIGH altitude: the impact-certain terminal cannot fire
        # (it needs altitude < IMPACT_WARP_GUARD_ALT), so this run really was
        # unbounded before the give-up.
        for _ in range(mlib.CAPTURE_NEVER_ARMED_FRAMES):
            state, _ = mlib.b5_decide(
                state, self._dark(periapsis=-31_800.0, time_to_periapsis=400.0,
                                  altitude=3 * mlib.IMPACT_WARP_GUARD_ALT))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn(mlib.CAPTURE_ARM_SUBSURFACE, state.loss_reason)
        self.assertNotIn(mlib.CAPTURE_ARM_BLIND, state.loss_reason)

        state = _b11_state(mlib.B5_TARGET_FLYBY)
        for _ in range(mlib.CAPTURE_NEVER_ARMED_FRAMES):
            state, _ = mlib.b5_decide(
                state, self._dark(periapsis=41_000.0, time_to_periapsis=-120.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn(mlib.CAPTURE_ARM_PAST_PERIAPSIS, state.flake_reason)

    def test_the_give_up_leaves_nothing_warped_behind(self):
        """Every other terminal in the file cancels on the way out; this one
        shipped returning actions=[] with warp_to_cmd still armed, so the
        runner drove StopRecording / CommitTree / FlushAndQuit against a
        warping game. A periapsis clock still ahead of the capture lead is
        enough to arm the capture warp, so this shape really did leave one
        running."""
        state = _b11_state(mlib.B5_TARGET_FLYBY)
        actions = []
        for _ in range(mlib.CAPTURE_NEVER_ARMED_FRAMES):
            state, actions = mlib.b5_decide(
                state, self._dark(
                    periapsis=-31_800.0,
                    time_to_periapsis=(
                        3 * mlib.CAPTURE_PERIAPSIS_WARP_LEAD_SECONDS),
                    altitude=3 * mlib.IMPACT_WARP_GUARD_ALT))
            if not state.done:
                self.assertIsNotNone(state.warp_to_cmd)
        self.assertTrue(state.done)
        self.assertEqual([a.kind for a in actions], [mlib.ACTION_CANCEL_WARP])
        self.assertIsNone(state.warp_to_cmd)
        self.assertEqual(state.warp_cmd, 0)

    def test_one_ready_frame_resets_the_run(self):
        """A merely jittery clock must not end a live mission: the run is
        CONSECUTIVE."""
        state = _b11_state(mlib.B5_TARGET_FLYBY)
        for _ in range(mlib.CAPTURE_NEVER_ARMED_FRAMES - 1):
            state, _ = mlib.b5_decide(state, self._dark())
        state, _ = mlib.b5_decide(
            state, self._dark(periapsis=900_000.0, time_to_periapsis=5000.0))
        self.assertEqual(state.capture_unarmed_streak, 0)
        self.assertEqual(state.capture_arm_streak, 1)
        for _ in range(mlib.CAPTURE_NEVER_ARMED_FRAMES - 1):
            state, _ = mlib.b5_decide(state, self._dark())
        self.assertFalse(state.done)

    def test_never_fires_in_flyby_mode(self):
        """B5/B6/B7 do not read the periapsis clock at all, so a give-up that
        keyed on it would kill the whole LIVE-PROVEN flyby family. The branch
        is gated on capture_enabled."""
        state = _b5_state(mlib.B5_TARGET_FLYBY)
        for i in range(mlib.CAPTURE_NEVER_ARMED_FRAMES * 3):
            state, _ = mlib.b5_decide(
                state, snap(ut=10.0 + i, body="Mun", altitude=1_500_000.0,
                            periapsis=float("nan"),
                            time_to_periapsis=float("nan")))
            self.assertFalse(state.done, i)
        self.assertEqual(state.capture_unarmed_streak, 0)

    def test_the_bound_has_real_margin_over_the_healthy_arm(self):
        """A healthy arrival arms in CAPTURE_ARM_DEBOUNCE_FRAMES consecutive
        polls; the give-up must be many times that, and frozen_sample_limit
        scale (the same order as the blank-body dwell)."""
        self.assertGreaterEqual(mlib.CAPTURE_NEVER_ARMED_FRAMES,
                                10 * mlib.CAPTURE_ARM_DEBOUNCE_FRAMES)
        self.assertLessEqual(mlib.CAPTURE_NEVER_ARMED_FRAMES, 100)

    def _descending_subsurface(self, polls=200):
        """A PHYSICAL sub-surface arrival: SOI entry high and descending, so
        the altitude falls frame over frame exactly as it does in flight. The
        sibling tests pin altitude CONSTANT above the impact guard, which
        cannot happen with a sub-surface periapsis -- they prove the message,
        not the ordering. This one steps the real thing."""
        state = _b11_state(mlib.B5_TARGET_FLYBY)
        ut, alt, vspd = 20_000.0, 2_400_000.0, -700.0
        for _ in range(polls):
            state, actions = mlib.b5_decide(state, snap(
                ut=ut, body="Mun", altitude=alt, vertical_speed=vspd,
                periapsis=-31_800.0,
                time_to_periapsis=3_000.0 - (ut - 20_000.0)))
            if state.done:
                return state, actions, alt
            ut += 25.0
            alt += vspd * 25.0
            vspd -= 2.0
        self.fail("a descending sub-surface arrival never terminated")

    def test_a_descending_subsurface_arrival_reds_it_does_not_flake(self):
        """THE ORDERING BUG (2026-07-26 review). This gate runs BEFORE the
        IMPACT-CERTAIN EARLY TERMINAL in the same branch and on a sub-surface
        arrival it ALWAYS wins: the arming verdict is False from the FIRST
        in-SOI frame so this counter starts immediately, while the impact
        terminal cannot arm until altitude < IMPACT_WARP_GUARD_ALT plus its own
        debounce. Shipping it as a FLAKE contradicted the policy the same
        branch states fifteen lines above the arming gate, and mis-classified a
        FLIGHT outcome as a MACHINE fault (`autopilot-flake` instead of
        `mission`). It does not change the retry: hlib retries both."""
        state, _, alt = self._descending_subsurface()
        # It really did pre-empt: still far above the impact guard's altitude.
        self.assertGreater(alt, mlib.IMPACT_WARP_GUARD_ALT)
        self.assertEqual(state.impact_certain_streak, 0)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIsNone(state.flake_reason)
        verdict, reason = mlib.resolve_flight_verdict(state, [])
        self.assertEqual(verdict, mlib.MISSION_ASSERT_FAIL)
        # The operator must read the same diagnosis the impact terminal gives.
        self.assertIn("impact certain", reason)
        self.assertIn(mlib.CAPTURE_ARM_SUBSURFACE, reason)
        self.assertIn("capture-never-armed", reason)

    def test_the_dark_clock_stays_a_retryable_flake(self):
        """The half that must NOT change class. A dark periapsis clock is a
        MACHINE fault, not a decided flight outcome, and it is the one shape
        nothing else in capture mode can end -- so it keeps the fast FLAKE the
        bound was designed as."""
        state = _b11_state(mlib.B5_TARGET_FLYBY)
        for i in range(mlib.CAPTURE_NEVER_ARMED_FRAMES):
            state, _ = mlib.b5_decide(state, self._dark(ut=10.0 + i))
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIsNone(state.loss_reason)
        verdict, reason = mlib.resolve_flight_verdict(state, [])
        self.assertEqual(verdict, mlib.MISSION_FLAKE)
        self.assertIn(mlib.CAPTURE_ARM_BLIND, reason)

    def test_the_impact_terminal_still_owns_a_late_subsurface_turn(self):
        """The give-up is NOT the impact terminal relocated. A run reset by a
        ready frame hands the outcome back to the impact terminal, whose
        5-frame debounce beats this 30-frame one whenever the arrival has
        already fallen below the impact guard altitude."""
        state = _b11_state(mlib.B5_TARGET_FLYBY)
        # Healthy above-surface reads keep the unarmed run at zero...
        state, _ = mlib.b5_decide(state, snap(
            ut=10.0, body="Mun", altitude=300_000.0, vertical_speed=-400.0,
            periapsis=90_000.0, time_to_periapsis=600.0))
        self.assertEqual(state.capture_unarmed_streak, 0)
        # ...then the periapsis turns sub-surface at low altitude.
        for i in range(mlib.IMPACT_TERMINAL_DEBOUNCE_FRAMES):
            state, actions = mlib.b5_decide(state, snap(
                ut=20.0 + i, body="Mun", altitude=280_000.0 - 1_000.0 * i,
                vertical_speed=-400.0, periapsis=-5_000.0,
                time_to_periapsis=500.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("flyby impact certain", state.loss_reason)
        self.assertLess(state.capture_unarmed_streak,
                        mlib.CAPTURE_NEVER_ARMED_FRAMES)

    def test_capture_mode_warps_only_to_the_periapsis_bound(self):
        """The SOI-EXIT native warp is suppressed in capture mode (warping
        toward the exit is warping toward the failure terminal), and since B12
        flight 3 the ONLY warp target here is periapsis_ut - the capture lead:
        the rails stair floored at flybyWarpFactor knew nothing about the
        periapsis CLOCK and sailed straight past the capture point."""
        state = _b11_state(mlib.B5_TARGET_FLYBY)
        _, actions = mlib.b5_decide(
            state, snap(ut=10.0, body="Mun", altitude=2_000_000.0,
                        periapsis=900_000.0, time_to_soi=8000.0,
                        time_to_periapsis=5000.0))
        self.assertEqual(
            actions,
            [Action(mlib.ACTION_WARP_TO_UT,
                    10.0 + 5000.0 - mlib.CAPTURE_PERIAPSIS_WARP_LEAD_SECONDS)])

    def test_capture_mode_does_not_warp_at_all_without_a_periapsis_clock(self):
        """FAIL CLOSED, deliberately breaking the no-1x-coast preference: with
        no periapsis clock there is no way to prove a warp would not sail past
        the only capture point on the pass, so the machine does not warp. 1x is
        slow but correct and the flyby budget bounds it."""
        state = _b11_state(mlib.B5_TARGET_FLYBY)
        _, actions = mlib.b5_decide(
            state, snap(ut=10.0, body="Mun", altitude=2_000_000.0,
                        periapsis=900_000.0, time_to_soi=8000.0))
        self.assertNotIn(mlib.ACTION_WARP_TO_UT, [a.kind for a in actions])
        rails = [a.value for a in actions if a.kind == mlib.ACTION_SET_RAILS_WARP]
        self.assertTrue(all(v == 0.0 for v in rails), actions)

    def test_capture_mode_stops_warping_once_the_bound_has_passed(self):
        """Past periapsis - lead there is nothing left to capture on this pass:
        no warp, and an inherited native warp is cancelled."""
        state = _b11_state(mlib.B5_TARGET_FLYBY, warp_to_cmd=99_000.0,
                           last_warp_issue_ut=0.0)
        _, actions = mlib.b5_decide(
            state, snap(ut=10.0, body="Mun", altitude=100_000.0,
                        periapsis=90_000.0, time_to_periapsis=10.0,
                        warping_to=99_000.0, warp_mode="RAILS",
                        warp_rate=1000.0))
        self.assertEqual(actions, [Action(mlib.ACTION_CANCEL_WARP)])

    def test_return_body_in_capture_mode_is_assert_fail(self):
        """Reading Kerbin again in capture mode is the FAILURE (B5's success
        terminal). Guards the free-return silently passing an orbit mission."""
        state = _b11_state(mlib.B5_TARGET_FLYBY)
        state, _ = mlib.b5_decide(state, snap(ut=10.0, body="Kerbin",
                                              altitude=4_000_000.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("without capturing", state.loss_reason)
        self.assertNotIn(mlib.B5_RETURN, state.phases_reached)


class B5PlanCaptureTests(unittest.TestCase):
    """PLAN-CAPTURE: hand the node to the AUTOWARPING executor (never the DIY
    burner -- a capture node sits hours ahead at periapsis), and fail with a
    NAMED reason rather than idling out the budget."""

    def test_node_hands_off_to_the_node_executor(self):
        state = _b11_state(mlib.B5_PLAN_CAPTURE, plan_attempts=1)
        state, actions = mlib.b5_decide(
            state, snap(ut=20.0, body="Mun", altitude=1_500_000.0,
                        periapsis=900_000.0, node_count=1,
                        time_to_periapsis=5000.0, node_ut=5020.0))
        self.assertEqual(state.phase, mlib.B5_CAPTURE_BURN)
        self.assertEqual([a.kind for a in actions], [mlib.ACTION_MJ_EXECUTE_NODES])
        self.assertEqual(state.planned_node_count, 1)

    def test_attempt_bound_flakes_with_a_named_reason(self):
        """PLAN_MAX_ATTEMPTS plans in with no node -> named flake, not the
        generic phase-timeout wording, and not an idle to the plan budget."""
        state = _b11_state(mlib.B5_PLAN_CAPTURE,
                           plan_attempts=mlib.PLAN_MAX_ATTEMPTS,
                           last_plan_ut=0.0)
        state, _ = mlib.b5_decide(
            state, snap(ut=100.0, body="Mun", altitude=1_500_000.0,
                        periapsis=900_000.0, node_count=0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("no capture node", state.flake_reason)
        verdict, reason = mlib.resolve_flight_verdict(state, [])
        self.assertEqual(verdict, mlib.MISSION_FLAKE)
        self.assertIn("no capture node", reason)

    def test_leaving_the_soi_mid_plan_is_assert_fail(self):
        state = _b11_state(mlib.B5_PLAN_CAPTURE)
        state, _ = mlib.b5_decide(state, snap(ut=20.0, body="Kerbin",
                                              altitude=4_000_000.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("left the target SOI", state.loss_reason)

    def test_blank_body_does_not_trip_the_soi_guard(self):
        """"" is NOT a departure (the blank-body / vessel-lost detectors own
        it): a transient unreadable SOI must not fail a live mission."""
        state = _b11_state(mlib.B5_PLAN_CAPTURE, plan_attempts=1)
        state, _ = mlib.b5_decide(state, snap(ut=20.0, body="",
                                              altitude=1_500_000.0))
        self.assertFalse(state.done)
        self.assertEqual(state.phase, mlib.B5_PLAN_CAPTURE)


class CaptureNodeAtPeriapsisTests(unittest.TestCase):
    """mlib.capture_node_at_periapsis: the machine-side half of the swallowed
    time-selector defect. The runner's circularize planner sets
    TimeReference.Periapsis on a SHARED, PERSISTED MechJeb TimeSelector whose
    setter THROWS on a disallowed reference; a swallowed throw used to leave
    MechJeb's INHERITED currentTimeRef in place and plan anyway, and the
    handoff accepted any node_count >= 1 with no gate on WHEN the node was."""

    def test_a_node_at_periapsis_is_accepted(self):
        self.assertTrue(mlib.capture_node_at_periapsis(
            node_ut=48_000.0, ut=40_100.0, time_to_periapsis=7_900.0))

    def test_drift_inside_the_tolerance_is_accepted(self):
        """The node UT and the clock are read on the same frame but some polls
        AFTER the plan; under the 10x plan hold that is tens of game seconds of
        conic re-solve noise, an order of magnitude inside the tolerance."""
        tol = mlib.CAPTURE_NODE_PERIAPSIS_TOLERANCE_SECONDS
        self.assertTrue(mlib.capture_node_at_periapsis(
            48_000.0 + tol, 40_100.0, 7_900.0))
        self.assertTrue(mlib.capture_node_at_periapsis(
            48_000.0 - tol, 40_100.0, 7_900.0))

    def test_an_apoapsis_referenced_node_is_refused(self):
        """The plausible WRONG references (apoapsis, an altitude crossing, an
        X-from-now offset) land tens of minutes to hours away on a Mun/Minmus
        capture orbit -- an order of magnitude outside the tolerance."""
        self.assertFalse(mlib.capture_node_at_periapsis(
            node_ut=52_000.0, ut=40_100.0, time_to_periapsis=7_900.0))

    def test_non_finite_inputs_fail_closed(self):
        nan = float("nan")
        self.assertFalse(mlib.capture_node_at_periapsis(nan, 40_100.0, 7_900.0))
        self.assertFalse(mlib.capture_node_at_periapsis(48_000.0, nan, 7_900.0))
        self.assertFalse(mlib.capture_node_at_periapsis(48_000.0, 40_100.0, nan))

    def test_the_tolerance_separates_drift_from_a_wrong_reference(self):
        tol = mlib.CAPTURE_NODE_PERIAPSIS_TOLERANCE_SECONDS
        self.assertGreaterEqual(tol, 100.0)   # >> the plan-hold read drift
        self.assertLessEqual(tol, 1800.0)     # << any wrong time reference


class CaptureNodeSanityGateTests(unittest.TestCase):
    """The PLAN-CAPTURE branch wiring of the predicate above: a node planned
    against MechJeb's inherited time reference must be REFUSED, not flown."""

    def _planning(self, **kw):
        base = dict(ut=40_100.0, body="Mun", altitude=1_500_000.0,
                    periapsis=900_000.0, node_count=1, node_ut=48_000.0,
                    time_to_periapsis=7_900.0)
        base.update(kw)
        return snap(**base)

    def _drive(self, state, frame, frames):
        for _ in range(frames):
            state, actions = mlib.b5_decide(state, frame)
        return state, actions

    def test_an_off_periapsis_node_is_refused_and_cleared(self):
        state = _b11_state(mlib.B5_PLAN_CAPTURE, plan_attempts=1)
        frame = self._planning(node_ut=52_000.0)
        # DEBOUNCED: the suspect node is HELD (never handed to the executor)
        # while the run builds.
        for i in range(mlib.CAPTURE_NODE_SANITY_DEBOUNCE_FRAMES - 1):
            state, actions = mlib.b5_decide(state, frame)
            self.assertFalse(state.done, i)
            self.assertEqual(state.phase, mlib.B5_PLAN_CAPTURE)
            self.assertEqual(actions, [])
            self.assertEqual(state.capture_node_bad_streak, i + 1)
        state, actions = mlib.b5_decide(state, frame)
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("capture-node-off-periapsis", state.flake_reason)
        self.assertNotEqual(state.phase, mlib.B5_CAPTURE_BURN)
        # The bad node is CLEARED on the way out: nothing may fly it later.
        self.assertEqual([a.kind for a in actions],
                         [mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES])

    def test_one_sane_frame_resets_the_run(self):
        """A transient node/clock read must not end a live mission."""
        state = _b11_state(mlib.B5_PLAN_CAPTURE, plan_attempts=1)
        for _ in range(mlib.CAPTURE_NODE_SANITY_DEBOUNCE_FRAMES - 1):
            state, _ = mlib.b5_decide(state, self._planning(node_ut=52_000.0))
        state, actions = mlib.b5_decide(state, self._planning())
        self.assertFalse(state.done)
        self.assertEqual(state.phase, mlib.B5_CAPTURE_BURN)
        self.assertEqual([a.kind for a in actions],
                         [mlib.ACTION_MJ_EXECUTE_NODES])

    def test_a_dark_periapsis_clock_refuses_the_node(self):
        """FAIL CLOSED: with no periapsis clock there is no evidence the node
        is where the capture needs it, and a capture IS the mission."""
        state = _b11_state(mlib.B5_PLAN_CAPTURE, plan_attempts=1)
        state, _ = self._drive(state,
                               self._planning(time_to_periapsis=float("nan")),
                               mlib.CAPTURE_NODE_SANITY_DEBOUNCE_FRAMES)
        self.assertTrue(state.done)
        self.assertIn("capture-node-off-periapsis", state.flake_reason)

    def test_a_good_node_still_hands_off(self):
        state = _b11_state(mlib.B5_PLAN_CAPTURE, plan_attempts=1)
        state, actions = mlib.b5_decide(state, self._planning())
        self.assertEqual(state.phase, mlib.B5_CAPTURE_BURN)
        self.assertEqual([a.kind for a in actions],
                         [mlib.ACTION_MJ_EXECUTE_NODES])

    def test_no_node_yet_is_untouched_by_the_gate(self):
        """The gate only judges a node that EXISTS: a planning frame with
        node_count 0 must keep its bounded re-plan cadence."""
        state = _b11_state(mlib.B5_PLAN_CAPTURE, plan_attempts=1,
                           last_plan_ut=0.0)
        state, _ = mlib.b5_decide(
            state, self._planning(ut=20.0, node_count=0,
                                  node_ut=float("nan"),
                                  time_to_periapsis=float("nan")))
        self.assertFalse(state.done)
        self.assertEqual(state.phase, mlib.B5_PLAN_CAPTURE)


class B5CaptureBurnTests(unittest.TestCase):
    """CAPTURE-BURN: the exit needs a BOUND orbit, and both wedge watchdogs
    fail fast with their own names."""

    def _burning(self, **kw):
        base = dict(ut=200.0, body="Mun", altitude=1_000_000.0,
                    apoapsis=1_010_000.0, periapsis=990_000.0,
                    eccentricity=0.01, node_count=0)
        base.update(kw)
        return snap(**base)

    def test_consumed_node_plus_bound_orbit_enters_park_with_the_park_config(self):
        state = _b11_state(mlib.B5_CAPTURE_BURN, planned_node_count=1,
                           burn_entry_ap=-5_000_000.0, burn_entry_pe=900_000.0)
        state, actions = mlib.b5_decide(state, self._burning())
        self.assertEqual(state.phase, mlib.B5_PARK)
        kinds = [a.kind for a in actions]
        # The written vehicle-configuration contract for the parked, committed
        # recording: rails to 1x, throttle cut, nodes cleared, attitude held.
        self.assertEqual(kinds[0], mlib.ACTION_SET_RAILS_WARP)
        self.assertEqual(actions[0].value, 0.0)
        self.assertIn(mlib.ACTION_CUT_THROTTLE, kinds)
        self.assertIn(mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES, kinds)
        self.assertIn(mlib.ACTION_SET_SAS, kinds)
        self.assertIn(mlib.ACTION_SET_RCS, kinds)
        # The captured orbit is CARRIED (the frames are discarded by evaluate).
        self.assertAlmostEqual(state.capture_apoapsis, 1_010_000.0)
        self.assertAlmostEqual(state.capture_periapsis, 990_000.0)
        self.assertAlmostEqual(state.capture_eccentricity, 0.01)

    def test_hyperbolic_orbit_is_not_a_capture(self):
        """A still-hyperbolic approach reads a NEGATIVE apoapsis in the target
        frame: the exit gate must reject it even with the node consumed.
        Guards a fly-past being certified as a capture."""
        state = _b11_state(mlib.B5_CAPTURE_BURN, planned_node_count=1)
        state, _ = mlib.b5_decide(state, self._burning(apoapsis=-4_000_000.0,
                                                       eccentricity=1.4))
        self.assertEqual(state.phase, mlib.B5_CAPTURE_BURN)
        self.assertFalse(state.done)

    def test_orbit_outside_the_window_is_not_a_capture(self):
        state = _b11_state(mlib.B5_CAPTURE_BURN, planned_node_count=1)
        # Bound, but apoapsis above the ceiling (a grazing SOI-edge ellipse).
        state, _ = mlib.b5_decide(state, self._burning(apoapsis=2_200_000.0,
                                                       periapsis=100_000.0,
                                                       eccentricity=0.9))
        self.assertEqual(state.phase, mlib.B5_CAPTURE_BURN)

    def test_nan_orbit_reads_fail_closed(self):
        self.assertFalse(mlib._b5_capture_achieved(
            B11_PARAMS, snap(apoapsis=float("nan"), periapsis=900_000.0,
                             eccentricity=0.01)))
        self.assertFalse(mlib._b5_capture_achieved(
            B11_PARAMS, snap(apoapsis=1_000_000.0, periapsis=900_000.0,
                             eccentricity=float("nan"))))

    def test_no_start_watchdog_flakes_fast_with_its_own_name(self):
        """LIVENESS: the executor never began (orbit unchanged, static at 1x
        past burnNoStartSeconds) -> named fast-fail instead of idling the
        (hours-long) capture budget while the actor is provably dead."""
        state = _b11_state(mlib.B5_CAPTURE_BURN, planned_node_count=1,
                           burn_entry_ap=-4_000_000.0, burn_entry_pe=900_000.0,
                           burn_prev_ap=-4_000_000.0, burn_prev_pe=900_000.0,
                           burn_static_since=0.0)
        state, _ = mlib.b5_decide(
            state, self._burning(ut=B11_PARAMS.burn_nostart_seconds + 1.0,
                                 apoapsis=-4_000_000.0, periapsis=900_000.0,
                                 eccentricity=1.3, node_count=1))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("capture-executor-no-start", state.flake_reason)

    def test_under_burn_watchdog_flakes_with_its_own_name(self):
        """A burn demonstrably ran (orbit changed since entry), the executor
        wedged holding the node, and the orbit is still not bound inside the
        window -> the under-burn name, not the generic timeout."""
        state = _b11_state(mlib.B5_CAPTURE_BURN, planned_node_count=1,
                           burn_entry_ap=-9_000_000.0, burn_entry_pe=900_000.0,
                           burn_prev_ap=-4_000_000.0, burn_prev_pe=900_000.0,
                           burn_static_since=0.0)
        state, _ = mlib.b5_decide(
            state, self._burning(ut=B11_PARAMS.burn_stagnant_seconds + 1.0,
                                 apoapsis=-4_000_000.0, periapsis=900_000.0,
                                 eccentricity=1.1, node_count=1))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("capture under-burn", state.flake_reason)

    def test_budget_expiry_flakes_with_a_named_reason(self):
        state = _b11_state(mlib.B5_CAPTURE_BURN, planned_node_count=1)
        state, _ = mlib.b5_decide(
            state, self._burning(ut=B11_PARAMS.capture_burn_timeout + 10.0,
                                 apoapsis=-4_000_000.0, eccentricity=1.2,
                                 node_count=1))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("capture burn did not complete", state.flake_reason)


class CaptureFlybyPeriapsisBoundTests(unittest.TestCase):
    """mlib.capture_flyby_warp_target: the PURE core of the B12 flight-3 fix.
    Inside the target SOI in capture mode the ONLY legitimate warp target is
    periapsis_ut - the capture lead; past it there is nothing to capture."""

    def test_target_is_periapsis_minus_the_lead(self):
        self.assertAlmostEqual(
            mlib.capture_flyby_warp_target(time_to_periapsis=5000.0, ut=100.0),
            100.0 + 5000.0 - mlib.CAPTURE_PERIAPSIS_WARP_LEAD_SECONDS)

    def test_no_warp_once_inside_the_lead(self):
        lead = mlib.CAPTURE_PERIAPSIS_WARP_LEAD_SECONDS
        self.assertIsNone(mlib.capture_flyby_warp_target(lead, 100.0))
        self.assertIsNone(mlib.capture_flyby_warp_target(lead - 1.0, 100.0))

    def test_no_warp_after_periapsis(self):
        """B12 flight 3 armed PLAN-CAPTURE while CLIMBING at +92 m/s. Past
        periapsis the arrived-late re-plan / capture-window-missed backstop
        owns the outcome, never more warp."""
        self.assertIsNone(mlib.capture_flyby_warp_target(-500.0, 100.0))

    def test_unreadable_clock_fails_closed_to_no_warp(self):
        self.assertIsNone(mlib.capture_flyby_warp_target(float("nan"), 100.0))
        self.assertIsNone(mlib.capture_flyby_warp_target(5000.0, float("nan")))

    def test_lead_covers_mechjebs_own_pre_ignition_hold(self):
        """The lead must at least cover MechJeb's 600 s WARPALIGN hold plus the
        plan + ignition lead, or the capture arms with no time to burn."""
        self.assertGreater(mlib.CAPTURE_PERIAPSIS_WARP_LEAD_SECONDS,
                           mlib.MJ_EXECUTOR_WARPALIGN_HOLD_SECONDS)


class CaptureApproachWarpOwnershipTests(unittest.TestCase):
    """WHO ACTUALLY FLIES Mun-SOI-entry -> circularization node, pinned because an
    operator note (B11-CAPTURE-APPROACH-WARP, 2026-07-30) proposed tuning that
    stretch through two knobs this walk shows are INERT on a healthy capture.

    WHAT IS MEASURED vs WHAT THIS WALK SHOWS - keep them apart. An earlier version
    of this docstring did not, and said the walk "reproduces" numbers that were in
    fact its own inputs.

    MEASURED, from flight 1's mission log
    (`2026-07-24_2334_B11-mun-orbit_mission.stdout.log`):

        COAST-TO-TARGET -> TARGET-FLYBY   ut 16,419.836   <- SOI ENTRY
        TARGET-FLYBY    -> PLAN-CAPTURE   ut 16,497.836   (+78.0 s)
        PLAN-CAPTURE    -> CAPTURE-BURN   ut 16,518.635   (+98.8 s)  <- handoff
        node                              ut 21,549.027

    so SOI entry -> node is 5,129.2 game s, of which the MACHINE owns 98.8 (1.9%)
    and MechJeb's NodeExecutor owns the remaining 5,030.4, its last 600 s being
    MechJeb's own 1x WARPALIGN hold. NOTE 16,518.6 is the CAPTURE-BURN phase entry,
    NOT SOI entry - B11's spec pins it under `captureBurnTimeoutSeconds`, and this
    class once mislabelled it, which put the denominator's start ~99 s late, inside
    the very window the machine owns.

    WHAT THE WALK ESTABLISHES, none of which needs timing fidelity: the phase
    SEQUENCE, that the capture warp is issued exactly once and aimed at node_ut
    minus the lead, that PLAN-CAPTURE is ONE poll, and that CAPTURE-BURN never
    emits a warp of its own. Its cadence is SYNTHETIC - see POLL.

    WHY THAT SETTLES THE TUNING QUESTION. Neither named knob can buy what the note
    wanted: CAPTURE_PERIAPSIS_WARP_LEAD_SECONDS is a bound the healthy approach
    never gets near (the warp is cancelled thousands of game s short of it), and
    planWarpFactor governs a single PLAN-CAPTURE poll. Anything that makes either
    knob matter has changed WHO OWNS THE COAST, and should red here first."""

    # MEASURED, B11 flight 1 (the log extract above).
    SOI_ENTRY_UT = 16419.836
    NODE_UT = 21549.027
    FLOWN_HANDOFF_UT = 16518.635   # PLAN-CAPTURE -> CAPTURE-BURN
    # SYNTHETIC, NOT MEASURED: a round cadence chosen so the walk stays short and
    # deterministic. The flown cadence is nothing like it and varies by phase
    # (flight 1's TARGET-FLYBY spanned 78 s; flight 3's PLAN-CAPTURE was one poll of
    # 0.583 game s). Nothing here may assert a DURATION derived from it - the
    # ownership arithmetic uses the FLOWN constants above instead.
    POLL = 9.0
    ALT_ENTRY = 2_229_559.0    # Mun SOI edge above the surface
    ALT_PERIAPSIS = 250_000.0  # B11's courseCorrectPeriapsisMeters

    def _state(self):
        base = mlib.b5_initial_state(B11_PARAMS)
        return base.__class__(**{**base.__dict__,
                                 "phase": mlib.B5_TARGET_FLYBY,
                                 "phase_entry_ut": self.SOI_ENTRY_UT})

    def _frame(self, i, node_count, node_ut, exec_enabled, warping_to):
        ut = self.SOI_ENTRY_UT + i * self.POLL
        frac = min(1.0, (ut - self.SOI_ENTRY_UT) / (self.NODE_UT - self.SOI_ENTRY_UT))
        return snap(ut=ut, body="Mun",
                    altitude=self.ALT_ENTRY + (self.ALT_PERIAPSIS - self.ALT_ENTRY) * frac,
                    periapsis=self.ALT_PERIAPSIS, apoapsis=-1_560_099.0,
                    time_to_periapsis=max(1.0, self.NODE_UT - ut),
                    time_to_soi=float("nan"), vertical_speed=-500.0,
                    node_count=node_count, node_ut=node_ut,
                    node_executor_enabled=exec_enabled, warping_to=warping_to,
                    eccentricity=1.4)

    def _walk(self, frames):
        """Drive the in-SOI approach, standing in for the actors the machine hands
        off to: MechJeb answers the plan on the next poll, then runs the executor.
        Returns (per-frame actions, per-frame phase)."""
        state = self._state()
        node_count, node_ut, exec_on, warping_to = 0, float("nan"), 0, float("nan")
        emitted, phases = [], []
        for i in range(frames):
            state, actions = mlib.b5_decide(
                state, self._frame(i, node_count, node_ut, exec_on, warping_to))
            emitted.append(actions)
            phases.append(state.phase)
            for a in actions:
                if a.kind == mlib.ACTION_WARP_TO_UT:
                    warping_to = a.value
                elif a.kind == mlib.ACTION_CANCEL_WARP:
                    warping_to = float("nan")
            if state.phase == mlib.B5_PLAN_CAPTURE and node_count == 0:
                node_count, node_ut = 1, self.NODE_UT
            if state.phase == mlib.B5_CAPTURE_BURN:
                exec_on = 1
        return emitted, phases

    def test_capture_lead_bound_is_never_reached_on_a_healthy_approach(self):
        """The lead is a BOUND, not a stop-point: PLAN-CAPTURE cancels the native
        warp thousands of game seconds before it could arrive. Lowering the lead
        therefore cannot shorten a healthy flight - it only widens the window in
        which B12 flight 3's sail-past becomes possible again."""
        emitted, phases = self._walk(6)
        targets = [a.value for acts in emitted for a in acts
                   if a.kind == mlib.ACTION_WARP_TO_UT]
        self.assertEqual(len(targets), 1, "the capture warp is issued exactly once")
        self.assertAlmostEqual(
            targets[0], self.NODE_UT - mlib.CAPTURE_PERIAPSIS_WARP_LEAD_SECONDS, places=3)

        cancel_frame = next(i for i, acts in enumerate(emitted)
                            if any(a.kind == mlib.ACTION_CANCEL_WARP for a in acts))
        cancel_ut = self.SOI_ENTRY_UT + cancel_frame * self.POLL
        self.assertEqual(phases[cancel_frame], mlib.B5_PLAN_CAPTURE)
        self.assertGreater(targets[0] - cancel_ut, 3000.0,
                           "the warp dies thousands of game seconds short of its target")

    def test_the_machine_leaves_the_coast_to_mechjeb_within_one_poll_of_arming(self):
        """PLAN-CAPTURE is ONE poll, so planWarpFactor governs one poll and cannot be
        the lever on this stretch. Asserted STRUCTURALLY (a poll count), never as a
        duration: a duration here would just be POLL times an integer, i.e. the walk
        restating its own synthetic input."""
        _, phases = self._walk(6)
        self.assertEqual(phases[:4], [mlib.B5_TARGET_FLYBY, mlib.B5_TARGET_FLYBY,
                                      mlib.B5_PLAN_CAPTURE, mlib.B5_CAPTURE_BURN])
        self.assertEqual(1, phases.count(mlib.B5_PLAN_CAPTURE),
                         "PLAN-CAPTURE must occupy exactly one poll")

    def test_the_flown_record_puts_the_machine_at_under_2_percent_of_the_approach(self):
        """The ownership claim, checked against the FLOWN numbers rather than the walk.

        This is the arithmetic the operator note turns on, so it must not be derived
        from the synthetic cadence: SOI entry -> handoff is what the machine owns, SOI
        entry -> node is the stretch the note wanted shortened."""
        machine = self.FLOWN_HANDOFF_UT - self.SOI_ENTRY_UT
        approach = self.NODE_UT - self.SOI_ENTRY_UT
        self.assertAlmostEqual(98.799, machine, places=2)
        self.assertAlmostEqual(5129.191, approach, places=2)
        self.assertLess(machine / approach, 0.02,
                        "the machine owns under 2% of the in-SOI approach; the rest is "
                        "MechJeb's NodeExecutor and is not ours to tune")

    def test_capture_burn_emits_no_warp_of_its_own(self):
        """The rest of the coast is the executor's. A warp action appearing here is
        the machine fighting MechJeb for the wheel, which is how B-DOCK flight 12
        lost a burn - so this stays at exactly zero."""
        emitted, phases = self._walk(14)
        burn_actions = [a for i, acts in enumerate(emitted)
                        if phases[i] == mlib.B5_CAPTURE_BURN for a in acts]
        warp_kinds = (mlib.ACTION_WARP_TO_UT, mlib.ACTION_CANCEL_WARP,
                      mlib.ACTION_SET_RAILS_WARP)
        self.assertEqual([a.kind for a in burn_actions if a.kind in warp_kinds], [])


class CaptureFlybyEntryHandoffTests(unittest.TestCase):
    """COAST -> TARGET-FLYBY must not carry the coast's runaway warp into the
    target SOI in capture mode (B12 flight 3 crossed at RAILSx10000 and its
    FIRST flyby poll advanced 3,907 game seconds)."""

    def test_capture_mode_stops_the_inherited_native_warp(self):
        state = _b11_state(mlib.B5_COAST_TO_TARGET, warp_to_cmd=280_000.0,
                           last_warp_issue_ut=1000.0)
        state, actions = mlib.b5_decide(
            state, snap(ut=268_934.5, body="Mun", altitude=1_902_524.0,
                        warping_to=280_000.0, warp_mode="RAILS",
                        warp_rate=10_000.0))
        self.assertEqual(state.phase, mlib.B5_TARGET_FLYBY)
        self.assertEqual(actions, [Action(mlib.ACTION_CANCEL_WARP)])
        self.assertIsNone(state.warp_to_cmd)

    def test_capture_mode_drops_a_held_rails_factor(self):
        state = _b11_state(mlib.B5_COAST_TO_TARGET, warp_cmd=6)
        state, actions = mlib.b5_decide(
            state, snap(ut=268_934.5, body="Mun", altitude=1_902_524.0,
                        warp_mode="RAILS", warp_rate=1000.0))
        self.assertEqual(state.phase, mlib.B5_TARGET_FLYBY)
        self.assertEqual(actions, [Action(mlib.ACTION_SET_RAILS_WARP, 0.0)])

    def test_flyby_missions_keep_the_byte_identical_handoff(self):
        """B5/B6/B7 pass THROUGH periapsis by design: their transition still
        emits nothing and the inherited coast warp rides on."""
        state = _b5_state(mlib.B5_COAST_TO_TARGET, warp_to_cmd=280_000.0,
                          warp_cmd=6, last_warp_issue_ut=1000.0)
        state, actions = mlib.b5_decide(
            state, snap(ut=268_934.5, body="Mun", altitude=1_902_524.0,
                        warping_to=280_000.0, warp_mode="RAILS",
                        warp_rate=10_000.0))
        self.assertEqual(state.phase, mlib.B5_TARGET_FLYBY)
        self.assertEqual(actions, [])
        self.assertEqual(state.warp_to_cmd, 280_000.0)


class CoastNativeWarpLatchTests(unittest.TestCase):
    """mlib.coast_native_warp_hold: the PURE core of the B12 flight-2 fix.
    The native coast target is an absolute UT; a BLIND time_to_soi read while
    the game is warping must not revoke it."""

    def _hold(self, **kw):
        base = dict(time_to_soi=float("nan"), warp_to_cmd=267_644.669,
                    ut=220_940.0, warp_mode="RAILS", warp_rate=2.68,
                    warping_to=267_644.669)
        base.update(kw)
        return mlib.coast_native_warp_hold(**base)

    def test_blind_read_under_rails_warp_holds(self):
        self.assertTrue(self._hold())

    def test_blind_read_holds_on_a_live_native_warp_even_before_the_ramp(self):
        """The frame between warp_to_ut and the rails ramp reads mode NONE at
        1x while warping_to is already live; that is still a warp frame."""
        self.assertTrue(self._hold(warp_mode="NONE", warp_rate=1.0))

    def test_blind_read_holds_on_any_rate_above_1x(self):
        self.assertTrue(self._hold(warp_mode="NONE", warp_rate=2.68,
                                   warping_to=float("nan")))

    def test_blind_read_while_NOT_warping_does_not_hold(self):
        """The honest "the encounter really is gone" frame: the existing
        cancel / no-encounter paths must still own it."""
        self.assertFalse(self._hold(warp_mode="NONE", warp_rate=1.0,
                                    warping_to=float("nan")))

    def test_readable_soi_never_holds(self):
        """A readable frame belongs to the normal policy (retarget through
        the existing hysteresis, or the inside-the-lead rails handover)."""
        self.assertFalse(self._hold(time_to_soi=41_650.0))

    def test_no_command_armed_never_holds(self):
        self.assertFalse(self._hold(warp_to_cmd=None))

    def test_target_reached_never_holds(self):
        """Arrival owns that frame (_b5_clear_arrived_warp)."""
        self.assertFalse(self._hold(ut=267_645.0))

    def test_non_finite_ut_fails_closed(self):
        self.assertFalse(self._hold(ut=float("nan")))


class CoastWarpThrashWatchdogTests(unittest.TestCase):
    """LIVENESS: a warp that cancels and re-arms itself must fast-fail with its
    own name, not crawl to the wall budget (B12 flight 2 issued warp_to_ut
    3,603 times and died on the mission budget with no result). Counted at
    EVERY _b5_native_warp call site since the 2026-07-25 review, and bounded
    PER PHASE (one warp episode), not per mission."""

    def test_issue_count_accumulates_and_rides_the_machine_line(self):
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2)
        state, actions = mlib.b5_decide(state, snap(
            ut=100.0, body="Kerbin", altitude=8_000_000.0,
            time_to_soi=50_000.0))
        self.assertEqual([a.kind for a in actions], [mlib.ACTION_WARP_TO_UT])
        self.assertEqual(state.phase_warp_issues, 1)
        self.assertIn("phaseWarpIssues=1",
                      mlib.format_machine_state(state, 100.0))

    def test_cap_flakes_with_its_own_name(self):
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2,
                          phase_warp_issues=mlib.MAX_PHASE_WARP_ISSUES)
        state, actions = mlib.b5_decide(state, snap(
            ut=100.0, body="Kerbin", altitude=8_000_000.0,
            time_to_soi=50_000.0))
        # "Leave nothing warped behind": the frame's own warp_to_ut is
        # DISCARDED and cancelled instead. The shipped version returned []
        # with warp_to_cmd still armed, so the runner drove StopRecording /
        # CommitTree / FlushAndQuit against a warping game.
        self.assertEqual([a.kind for a in actions], [mlib.ACTION_CANCEL_WARP])
        self.assertIsNone(state.warp_to_cmd)
        self.assertEqual(state.warp_cmd, 0)
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn(mlib.WARP_THRASH_COAST, state.flake_reason)
        verdict, reason = mlib.resolve_flight_verdict(state, [])
        self.assertIn("coast-warp-thrash", reason)

    def test_the_counter_resets_on_phase_entry(self):
        """THE fix for the per-mission counter: the failure is ONE warp episode
        fighting itself. A coast legitimately re-arms once per re-entry (once
        per correction round), and B7's heliocentric coast runs an asymmetric
        retarget hysteresis over multi-million-second spans across 2+ rounds
        whose healthy issue count has never been measured. For COAST this is
        strictly a RELAXATION of the shipped per-mission bound."""
        state = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2,
                          phase_warp_issues=mlib.MAX_PHASE_WARP_ISSUES - 1)
        # Enter a correction round: the coast counter must not follow it.
        entered = mlib._b5_enter(state, mlib.B5_PLAN_CORRECTION, 100.0, None)
        self.assertEqual(entered.phase_warp_issues, 0)
        back = mlib._b5_enter(entered, mlib.B5_COAST_TO_TARGET, 200.0, None)
        self.assertEqual(back.phase_warp_issues, 0)

    def test_the_correction_aim_warp_is_counted_with_its_own_name(self):
        """UNCOUNTED before the review: the aim-then-warp has TWO call sites,
        the CORRECTION-BURN budget is SUPPRESSED while it is in flight, the
        runner's stall watchdog only fires when UT FREEZES (a crawling warp
        advances UT), and a 73,733 game-second aim-warp had no bound but the
        generic wall reaper."""
        state = _b5_state(mlib.B5_CORRECTION_BURN,
                          warp_to_cmd=74_193.288,
                          phase_warp_issues=mlib.MAX_PHASE_WARP_ISSUES,
                          last_warp_issue_ut=0.0)
        # A self-heal frame (the game reports no active warp) re-issues.
        state, actions = mlib.b5_decide(state, snap(
            ut=8_427.354, body="Kerbin", altitude=8_000_000.0, node_count=1,
            node_dv=50.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn(mlib.WARP_THRASH_CORRECTION_AIM, state.flake_reason)
        self.assertEqual([a.kind for a in actions], [mlib.ACTION_CANCEL_WARP])
        self.assertIsNone(state.warp_to_cmd)

    def test_the_flyby_capture_warp_is_counted_with_its_own_name(self):
        state = _b11_state(mlib.B5_TARGET_FLYBY,
                           phase_warp_issues=mlib.MAX_PHASE_WARP_ISSUES)
        state, actions = mlib.b5_decide(state, snap(
            ut=10.0, body="Mun", altitude=2_000_000.0, periapsis=900_000.0,
            time_to_periapsis=5_000.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn(mlib.WARP_THRASH_FLYBY, state.flake_reason)
        self.assertEqual([a.kind for a in actions], [mlib.ACTION_CANCEL_WARP])
        self.assertIsNone(state.warp_to_cmd)

    def test_every_thrash_terminal_leaves_nothing_warped(self):
        """The standing terminal rule, asserted at all three call sites at
        once: a give-up frame never hands the runner a live warp. A held RAILS
        factor with no native command is dropped with set_rails_warp 0 instead
        (never two warp writers in one frame)."""
        coast = _b5_state(mlib.B5_COAST_TO_TARGET, correction_rounds_done=2,
                          phase_warp_issues=mlib.MAX_PHASE_WARP_ISSUES,
                          warp_cmd=6)
        coast, coast_actions = mlib.b5_decide(coast, snap(
            ut=100.0, body="Kerbin", altitude=8_000_000.0,
            time_to_soi=50_000.0))
        flyby = _b11_state(mlib.B5_TARGET_FLYBY,
                           phase_warp_issues=mlib.MAX_PHASE_WARP_ISSUES,
                           warp_cmd=5)
        flyby, flyby_actions = mlib.b5_decide(flyby, snap(
            ut=10.0, body="Mun", altitude=2_000_000.0, periapsis=900_000.0,
            time_to_periapsis=5_000.0))
        for state, actions in ((coast, coast_actions), (flyby, flyby_actions)):
            self.assertTrue(state.done)
            self.assertIsNone(state.warp_to_cmd)
            self.assertEqual(state.warp_cmd, 0)
            self.assertTrue(
                actions and actions[-1].kind in (mlib.ACTION_CANCEL_WARP,
                                                 mlib.ACTION_SET_RAILS_WARP),
                actions)

    def test_stop_all_warp_drops_a_held_rails_factor(self):
        """The second half of the teardown: with NO native command armed and
        no warp reported active, a held rails factor still has to come down."""
        state = _b5_state(mlib.B5_COAST_TO_TARGET, warp_cmd=6,
                          warp_to_cmd=None)
        stopped, actions = mlib._b5_stop_all_warp(
            state, snap(ut=10.0, body="Kerbin", warping_to=float("nan")))
        self.assertEqual([(a.kind, a.value) for a in actions],
                         [(mlib.ACTION_SET_RAILS_WARP, 0.0)])
        self.assertEqual(stopped.warp_cmd, 0)
        # Nothing armed and nothing held: emit nothing at all.
        idle, idle_actions = mlib._b5_stop_all_warp(
            _b5_state(mlib.B5_COAST_TO_TARGET, warp_cmd=0, warp_to_cmd=None),
            snap(ut=10.0, body="Kerbin", warping_to=float("nan")))
        self.assertEqual(idle_actions, [])

    def test_the_three_names_are_distinct(self):
        """'which warp thrashed' is the first question an operator asks."""
        names = {mlib.WARP_THRASH_COAST, mlib.WARP_THRASH_CORRECTION_AIM,
                 mlib.WARP_THRASH_FLYBY}
        self.assertEqual(len(names), 3)

    def test_cap_is_far_above_every_healthy_call_site(self):
        """Measured healthy baselines, `action warp_to_ut` counted PER PHASE
        over the four HEAD flyby logs re-flown 2026-07-25 (B11 / B12 / B5 /
        B6): COAST-TO-TARGET 1/1/1/1, CORRECTION-BURN 1/1/1/1, TARGET-FLYBY
        1/1/1/1. That measurement -- not the per-phase reset, which only
        RELAXES the COAST site and says nothing about the three where the
        guard is NEW -- is what makes the cap safe for the live-proven lane.
        The thrash that motivated it issued 3,603 in ONE phase."""
        self.assertGreaterEqual(mlib.MAX_PHASE_WARP_ISSUES, 100)
        self.assertLess(mlib.MAX_PHASE_WARP_ISSUES, 3603)


class WarpLivenessFloorTests(unittest.TestCase):
    """mlib.warp_liveness_starved: the complement of the thrash counter. That
    one bounds a warp being RE-ISSUED; this one bounds a warp armed ONCE that
    crawls. gameSecondsPerWallSecond was already computed for exactly this
    shape and nothing consumed it as a give-up."""

    # MEASURED 2026-07-26 from B12 flight 2's own stdout log
    # (results/2026-07-25_0103_B12-minmus-orbit_mission.stdout.log): the
    # MACHINE-STATE lines are emitted on a >= 5.0 wall-second cadence
    # (MACHINE_STATE_INTERVAL_SECONDS) and consecutive lines through the final
    # coast advanced a MEDIAN 7.105 game seconds each (mean 7.071 over 723
    # deltas, full span 3.813-7.381; the earlier "7.05 to 7.13" wording was the
    # modal band, not the range, and covers only 275 of the 723). 1.41 is
    # median/cadence and holds on the mean too. This is the EPISODE ratio,
    # which is what the floor judges -- NOT the ~39 PER-PHASE average the
    # warpUtilisation row reports for the same coast (that mean is dominated by
    # the one successful 146,070 game-second warp burst earlier in the phase).
    MEASURED_THRASH_RATIO = 1.41
    MEASURED_THRASH_PHASE_RATIO = 39.0

    # MEASURED 2026-07-26 over all 118 archived per-phase warpUtilisation rows
    # that issued a warp command in a NATIVE-arming phase: the longest healthy
    # armed episode in the whole archive.
    MEASURED_HEALTHY_MAX_WALL = 76.4

    def test_the_measured_thrash_ratio_is_starved(self):
        """B12 flight 2's thrashing EPISODE read 1.41 game-s per wall-s, and the
        floor judges it with 3.5x of margin."""
        self.assertTrue(mlib.warp_liveness_starved(
            game_seconds=self.MEASURED_THRASH_RATIO * 600.0, wall_seconds=600.0))
        self.assertLess(self.MEASURED_THRASH_RATIO, mlib.WARP_LIVENESS_MIN_RATIO)

    def test_the_per_phase_average_could_never_have_named_the_defect(self):
        """WHY this floor computes its own episode-local ratio instead of
        reading the warpUtilisation row, pinned so nobody "simplifies" it into
        doing the latter.

        The SAME coast that thrashed at 1.41 reports a per-phase
        gameSecondsPerWallSecond of ~39, because one successful 146,070
        game-second warp burst earlier in the phase dominates the mean. Fed the
        phase number, the floor is silent on the defect it exists for. That is
        the difference between the phase METRIC (a marker) and this GIVE-UP."""
        self.assertFalse(mlib.warp_liveness_starved(
            game_seconds=self.MEASURED_THRASH_PHASE_RATIO * 600.0,
            wall_seconds=600.0))
        self.assertGreater(self.MEASURED_THRASH_PHASE_RATIO,
                           mlib.WARP_LIVENESS_MIN_RATIO)

    def test_every_measured_healthy_armed_episode_is_too_short_to_judge(self):
        """The window's real job. Across the archive the longest episode a
        NATIVE-arming phase ever ran is 76.4 wall-seconds (COAST-TO-TARGET, B7);
        the rest of the measured maxima are far shorter. None is judged."""
        for phase, wall in (("COAST-TO-TARGET", self.MEASURED_HEALTHY_MAX_WALL),
                            ("CORRECTION-BURN", 69.6),
                            ("TARGET-FLYBY", 30.2),
                            ("PLAN-CORRECTION", 3.7),
                            ("PLAN-CAPTURE", 0.6)):
            # Judged as if it had advanced NO game time at all: still not
            # starved, because the window refuses to judge it.
            self.assertFalse(mlib.warp_liveness_starved(0.0, wall), phase)

    def test_the_window_is_anchored_above_the_measured_healthy_maximum(self):
        """180.0 is 2.36x the measured healthy maximum. Pinned as a BAND, not a
        value, so re-tuning stays honest: never at or below what we have flown
        healthily, never so high it stops bounding anything."""
        self.assertGreater(mlib.WARP_LIVENESS_MIN_WALL_SECONDS,
                           2.0 * self.MEASURED_HEALTHY_MAX_WALL)
        self.assertLess(mlib.WARP_LIVENESS_MIN_WALL_SECONDS, 600.0)

    def test_the_disarm_not_the_window_is_what_saves_the_long_1x_holds(self):
        """The load-bearing safety fact, measured and pinned so it cannot rot.

        Every one of these is a real archived phase row, and every one WOULD be
        judged starved if `warp_to_cmd` were ever left armed across it -- past
        the 180 s window AND under the 5.0 ratio floor. Neither bound protects
        them. The DISARM does: `_b5_enter_plan_capture` clears the command and
        the PARK entry clears it again, which is why CAPTURE-BURN reads
        warpCommands=0 on all ten archived captures. CAPTURE-BURN's own
        138.0 s @ 1.10 row is the near-miss that shows how little slack there
        is: 42 seconds short of being judged."""
        would_fire = (
            ("REENTRY", 428.4, 1.447),
            ("DEORBIT", 349.8, 1.000),
            ("DOCK", 247.1, 0.999),
            ("MJ-ASCENT", 199.3, 1.330),
            ("INT-ASCENT", 194.6, 1.547),
            ("STATION-ASCENT", 194.3, 1.827),
            ("PARK", 180.4, 0.999),
        )
        for phase, wall, ratio in would_fire:
            self.assertTrue(mlib.warp_liveness_starved(ratio * wall, wall),
                            "%s no longer models the disarm hazard" % (phase,))
        # The near-miss: under the window today, and nothing but its length
        # keeps it there.
        self.assertFalse(mlib.warp_liveness_starved(1.102 * 138.0, 138.0))

    def test_plan_capture_entry_disarms_the_native_warp(self):
        """Half of the safety the test above says is load-bearing. If this entry
        ever stopped clearing the command, CAPTURE-BURN would run its ~642 s
        pre-ignition hold with the floor ARMED."""
        state = _b11_state(mlib.B5_TARGET_FLYBY, warp_to_cmd=99_999.0)
        entered, actions = mlib._b5_enter_plan_capture(
            state, snap(ut=100.0, body="Mun", altitude=1_000_000.0), None)
        self.assertEqual(entered.phase, mlib.B5_PLAN_CAPTURE)
        self.assertIsNone(entered.warp_to_cmd)
        self.assertIn(Action(mlib.ACTION_CANCEL_WARP), actions)

    def test_park_entry_disarms_the_native_warp(self):
        """The other half: PARK's ~180 s dwell reads ratio 0.999 and sits 0.4 s
        PAST the judging window, so an armed command carried into it would land
        squarely inside both bounds."""
        state = _b11_state(mlib.B5_CAPTURE_BURN, planned_node_count=1,
                           burn_entry_ap=-5_000_000.0, burn_entry_pe=900_000.0,
                           warp_to_cmd=99_999.0)
        parked, _ = mlib.b5_decide(
            state, snap(ut=200.0, body="Mun", altitude=1_000_000.0,
                        apoapsis=1_010_000.0, periapsis=990_000.0,
                        eccentricity=0.01, node_count=0,
                        node_executor_enabled=0))
        self.assertEqual(parked.phase, mlib.B5_PARK)
        self.assertIsNone(parked.warp_to_cmd)

    def test_a_genuinely_warping_phase_is_never_starved(self):
        """A warping phase reads hundreds to thousands."""
        self.assertFalse(mlib.warp_liveness_starved(
            game_seconds=1000.0 * 600.0, wall_seconds=600.0))
        # Even the cheapest legitimate rails factor clears the floor.
        self.assertFalse(mlib.warp_liveness_starved(
            game_seconds=10.0 * 600.0, wall_seconds=600.0))

    def test_a_short_episode_is_never_judged(self):
        """A rails ramp is legitimately slow at the start, and a warp whose
        whole episode completes inside the window must not be judged at all."""
        self.assertFalse(mlib.warp_liveness_starved(
            game_seconds=1.0, wall_seconds=mlib.WARP_LIVENESS_MIN_WALL_SECONDS - 0.001))

    def test_non_finite_and_non_positive_spans_fail_closed(self):
        nan = float("nan")
        self.assertFalse(mlib.warp_liveness_starved(nan, 600.0))
        self.assertFalse(mlib.warp_liveness_starved(600.0, nan))
        self.assertFalse(mlib.warp_liveness_starved(600.0, 0.0))
        self.assertFalse(mlib.warp_liveness_starved(600.0, -5.0))

    def test_the_floor_sits_between_the_measured_defect_and_healthy_warp(self):
        self.assertGreater(mlib.WARP_LIVENESS_MIN_RATIO, 2.7)  # the B12 rails rate
        self.assertLess(mlib.WARP_LIVENESS_MIN_RATIO, 10.0)    # cheapest real warp


class MjWarpalignHoldConstantTests(unittest.TestCase):
    """MJ_EXECUTOR_WARPALIGN_HOLD_SECONDS is a DOCUMENTATION constant, and the
    forensics it records must stay honest even though no code reads it."""

    def test_the_hold_matches_the_decompiled_branch(self):
        self.assertEqual(mlib.MJ_EXECUTOR_WARPALIGN_HOLD_SECONDS, 600.0)

    def test_the_node_clock_guard_does_not_depend_on_the_numeric_relation(self):
        """THE reason this is not wired as a param-build assertion: the
        disambiguation uses the NODE's own clock, so it is correct for EVERY
        burn_nostart_seconds -- including the schema's 60 s floor, far below
        the 600 s hold. A pre-node frame is never evidence of a dead actor."""
        for nostart in (60.0, 600.0, 3600.0):
            params = mlib.b5_params_from_dict({"burnNoStartSeconds": nostart})
            self.assertEqual(params.burn_nostart_seconds, nostart)
        # A frame INSIDE MechJeb's own pre-ignition hold classifies HOLD, not
        # a dead executor, at any nostart bound.
        self.assertEqual(
            mlib.classify_capture_nostart(node_ut=21_549.027, ut=21_539.434,
                                          node_count=1, replans_done=0),
            mlib.CAPTURE_NOSTART_HOLD)


class CorrectionBudgetTests(unittest.TestCase):
    """mlib.correction_budget_expired + classify_correction_timeout: the PURE
    core of the B12 flight-1 fix. The CORRECTION-BURN budget bounds the BURN,
    never the ballistic wait for the node."""

    def test_suppressed_while_the_aim_warp_is_in_flight(self):
        # B12 flight 1's exact numbers: 7,952 game-s of a 4,000 s budget spent
        # warping toward a node 73,733 s ahead.
        self.assertFalse(mlib.correction_budget_expired(
            ut=8427.354, phase_entry_ut=475.337, budget_anchor_ut=None,
            budget=4000.0, aim_warp_target=74193.288))

    def test_expires_normally_with_no_aim_warp(self):
        """A round that never aim-warped is UNCHANGED: the clock runs from
        phase entry exactly as it always did (the B5/B6/B7 close-node path)."""
        self.assertFalse(mlib.correction_budget_expired(
            ut=4000.0, phase_entry_ut=0.0, budget_anchor_ut=None,
            budget=4000.0, aim_warp_target=None))
        self.assertTrue(mlib.correction_budget_expired(
            ut=4000.1, phase_entry_ut=0.0, budget_anchor_ut=None,
            budget=4000.0, aim_warp_target=None))

    def test_clock_runs_again_once_the_warp_target_is_reached(self):
        # Target reached but no anchor stamped yet (same frame): the budget is
        # live again, measured from phase entry.
        self.assertTrue(mlib.correction_budget_expired(
            ut=74193.5, phase_entry_ut=475.337, budget_anchor_ut=None,
            budget=4000.0, aim_warp_target=74193.288))

    def test_anchor_wins_over_phase_entry(self):
        self.assertFalse(mlib.correction_budget_expired(
            ut=74300.0, phase_entry_ut=475.337, budget_anchor_ut=74193.5,
            budget=4000.0, aim_warp_target=None))
        self.assertTrue(mlib.correction_budget_expired(
            ut=78200.0, phase_entry_ut=475.337, budget_anchor_ut=74193.5,
            budget=4000.0, aim_warp_target=None))

    def test_non_finite_ut_never_expires_the_budget(self):
        self.assertFalse(mlib.correction_budget_expired(
            ut=float("nan"), phase_entry_ut=0.0, budget_anchor_ut=None,
            budget=4000.0, aim_warp_target=None))

    def test_timeout_names_the_dead_actor(self):
        """The naming gap B12 flight 1 rode: node pending, burner never
        started, orbit unchanged."""
        self.assertEqual(
            mlib.classify_correction_timeout(False, 1, False),
            mlib.CORR_TIMEOUT_NO_START)
        self.assertEqual(
            mlib.classify_correction_timeout(True, 1, False),
            mlib.CORR_TIMEOUT_INCOMPLETE)
        self.assertEqual(
            mlib.classify_correction_timeout(False, 1, True),
            mlib.CORR_TIMEOUT_INCOMPLETE)
        # No node pending is not a dead burner (the node-gone exit owns it).
        self.assertEqual(
            mlib.classify_correction_timeout(False, 0, False),
            mlib.CORR_TIMEOUT_INCOMPLETE)


class CorrectionCoarseThrottleTests(unittest.TestCase):
    """correctionCoarseThrottle (owner ruling 2026-11-06): the DIY correction
    burn starts coarse above correctionFineDvMps and finishes at the low
    correctionThrottle, so the cut runs exactly as before."""

    def _ready(self, coarse=1.0, **kw):
        params = replace(B5_PARAMS, correction_coarse_throttle=coarse,
                         correction_fine_dv=30.0)
        base = _b5_state(mlib.B5_CORRECTION_BURN,
                         aligned_streak=mlib.ALIGNED_DEBOUNCE_FRAMES - 1, **kw)
        return replace(base, params=params)

    def _frame(self, ut, dv, **kw):
        base = dict(ut=ut, body="Kerbin", node_count=1, node_dv=dv, node_ut=ut,
                    ap_error=0.0, warp_mode=mlib.WARP_NONE)
        base.update(kw)
        return snap(**base)

    def test_default_off_starts_at_the_low_throttle(self):
        state, actions = mlib.b5_decide(self._ready(coarse=0.0), self._frame(100.0, 500.0))
        self.assertEqual([Action(mlib.ACTION_SET_THROTTLE, B5_PARAMS.correction_throttle)],
                         actions)
        self.assertTrue(state.corr_burn_started)
        self.assertFalse(state.corr_coarse)
        self.assertEqual(0.0, mlib.b5_params_from_dict({}).correction_coarse_throttle)
        self.assertEqual(30.0, mlib.b5_params_from_dict({}).correction_fine_dv)

    def test_coarse_start_then_one_step_down_then_the_same_cut(self):
        state, actions = mlib.b5_decide(self._ready(), self._frame(100.0, 500.0))
        self.assertEqual([mlib.ACTION_SET_THROTTLE], [a.kind for a in actions])
        self.assertEqual(1.0, actions[0].value)
        self.assertIn("coarse throttle: nodeDv=500.0 > 30.0", actions[0].text)
        self.assertTrue(state.corr_coarse)
        # Above the fine band: no throttle change.
        state, actions = mlib.b5_decide(state, self._frame(101.0, 200.0))
        self.assertEqual([], [a for a in actions if a.kind == mlib.ACTION_SET_THROTTLE])
        self.assertTrue(state.corr_coarse)
        # Into the band: exactly one step down to correctionThrottle.
        state, actions = mlib.b5_decide(state, self._frame(102.0, 30.0))
        self.assertEqual([Action(mlib.ACTION_SET_THROTTLE, B5_PARAMS.correction_throttle,
                                 text="correction fine throttle: nodeDv=30.0 <= 30.0")],
                         actions)
        self.assertFalse(state.corr_coarse)
        self.assertEqual(mlib.B5_CORRECTION_BURN, state.phase)
        state, actions = mlib.b5_decide(state, self._frame(103.0, 20.0))
        self.assertEqual([], [a for a in actions if a.kind == mlib.ACTION_SET_THROTTLE])
        # The cut gate is unchanged.
        state, _ = mlib.b5_decide(state, self._frame(104.0, 1.5))
        self.assertEqual(mlib.B5_COAST_TO_TARGET, state.phase)
        self.assertEqual(mlib.CORR_GIVEUP_CUT, state.corr_giveup)
        self.assertFalse(state.corr_coarse)

    def test_a_small_correction_never_goes_coarse(self):
        state, actions = mlib.b5_decide(self._ready(), self._frame(100.0, 25.0))
        self.assertEqual([Action(mlib.ACTION_SET_THROTTLE, B5_PARAMS.correction_throttle)],
                         actions)
        self.assertFalse(state.corr_coarse)

    def test_a_cut_reading_wins_over_the_step_down(self):
        """A coarse poll that jumps straight under the cut exits the round
        (the cut runs first), never only throttles down."""
        state, _ = mlib.b5_decide(self._ready(), self._frame(100.0, 500.0))
        state, actions = mlib.b5_decide(state, self._frame(101.0, 1.0))
        self.assertEqual(mlib.B5_COAST_TO_TARGET, state.phase)
        self.assertEqual(mlib.CORR_GIVEUP_CUT, state.corr_giveup)
        self.assertIn(mlib.ACTION_CUT_THROTTLE, [a.kind for a in actions])

    def test_the_specs_that_opt_in(self):
        here = os.path.dirname(os.path.abspath(__file__))
        scen = os.path.join(os.path.dirname(os.path.dirname(here)), "scenarios")
        armed = []
        for name in sorted(os.listdir(scen)):
            if not name.endswith(".toml"):
                continue
            with open(os.path.join(scen, name), "rb") as fh:
                spec = tomllib.load(fh)
            mp = spec.get("driver", {}).get("missionParams", {})
            if "correctionCoarseThrottle" in mp:
                armed.append((name, mp["correctionCoarseThrottle"]))
        self.assertEqual([("B19-dres-orbit.toml", 1.0), ("B20-moho-orbit.toml", 1.0),
                          # Never flown; both fly B19's ship.
                          ("TOF-1-slow-duna-trip-record.toml", 1.0),
                          ("TOF-2-fast-jool-trip-record.toml", 1.0)], armed)


class CorrectionGiveupNamingTests(unittest.TestCase):
    """Every correction ROUND give-up carries its own name on the machine
    state (and the machine-diff line), so a round exit is never again
    indistinguishable from a clean cut in the log."""

    def _burning(self, **kw):
        base = dict(corr_burn_started=True, min_node_dv=39.0,
                    burn_static_since=100.0)
        base.update(kw)
        return _b5_state(mlib.B5_CORRECTION_BURN, **base)

    def test_cut_reached(self):
        state, _ = mlib.b5_decide(self._burning(), snap(
            ut=200.0, body="Kerbin", node_count=1, node_dv=1.0))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(state.corr_giveup, mlib.CORR_GIVEUP_CUT)

    def test_node_gone(self):
        state, _ = mlib.b5_decide(self._burning(), snap(
            ut=200.0, body="Kerbin", node_count=0))
        self.assertEqual(state.corr_giveup, mlib.CORR_GIVEUP_NODE_GONE)

    def test_overshoot(self):
        state, _ = mlib.b5_decide(self._burning(), snap(
            ut=200.0, body="Kerbin", node_count=1, node_dv=45.0))
        self.assertEqual(state.corr_giveup, mlib.CORR_GIVEUP_OVERSHOOT)

    def test_no_progress(self):
        state, _ = mlib.b5_decide(self._burning(), snap(
            ut=100.0 + B5_PARAMS.burn_stagnant_seconds + 1.0, body="Kerbin",
            node_count=1, node_dv=39.0))
        self.assertEqual(state.corr_giveup, mlib.CORR_GIVEUP_NO_PROGRESS)

    def test_alignment_no_start(self):
        state = _b5_state(mlib.B5_CORRECTION_BURN, phase_entry_ut=0.0)
        state, _ = mlib.b5_decide(state, snap(
            ut=B5_PARAMS.burn_nostart_seconds + 1.0, body="Kerbin",
            node_count=1, node_ut=10.0, node_dv=39.0, ap_error=120.0))
        self.assertEqual(state.phase, mlib.B5_COAST_TO_TARGET)
        self.assertEqual(state.corr_giveup, mlib.CORR_GIVEUP_ALIGN_NO_START)

    def test_a_fresh_round_clears_the_latch(self):
        """The latch is per-ROUND, so the next handoff starts clean (else the
        diff line would not flip on a repeat give-up)."""
        state = _b5_state(mlib.B5_PLAN_CORRECTION,
                          corr_giveup=mlib.CORR_GIVEUP_CUT,
                          corr_budget_anchor_ut=123.0)
        state, _ = mlib.b5_decide(state, snap(
            ut=20.0, body="Kerbin", node_count=1, node_dv=12.0))
        self.assertEqual(state.phase, mlib.B5_CORRECTION_BURN)
        self.assertEqual(state.corr_giveup, mlib.CORR_GIVEUP_NONE)
        self.assertIsNone(state.corr_budget_anchor_ut)

    def test_named_budget_flake_replaces_the_generic_timeout(self):
        state = self._burning(phase_entry_ut=0.0, burn_static_since=None)
        state, _ = mlib.b5_decide(state, snap(
            ut=B5_PARAMS.transfer_burn_timeout + 10.0, body="Kerbin",
            node_count=1, node_dv=39.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn(mlib.CORR_TIMEOUT_INCOMPLETE, state.flake_reason)
        verdict, reason = mlib.resolve_flight_verdict(state, [])
        self.assertEqual(verdict, mlib.MISSION_FLAKE)
        self.assertIn(mlib.CORR_TIMEOUT_INCOMPLETE, reason)

    def test_never_started_budget_flake_names_the_dead_burner(self):
        state = _b5_state(mlib.B5_CORRECTION_BURN, phase_entry_ut=0.0,
                          corr_budget_anchor_ut=0.0,
                          corr_nostart_anchor_ut=0.0,
                          burn_entry_ap=1_000_000.0)
        # Past the phase budget but INSIDE burnNoStartSeconds is impossible
        # here (600 < 4000), so drive the budget with the no-start clock
        # re-anchored by a rails frame each poll.
        state, _ = mlib.b5_decide(state, snap(
            ut=B5_PARAMS.transfer_burn_timeout + 10.0, body="Kerbin",
            apoapsis=1_000_000.0, node_count=1, node_ut=99_999.0, node_dv=13.3,
            ap_error=120.0, warp_mode="RAILS", warp_rate=50.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn(mlib.CORR_TIMEOUT_NO_START, state.flake_reason)


class CaptureNoStartClassifierTests(unittest.TestCase):
    """mlib.classify_capture_nostart: the PURE core of the B11 flight-1 fix.

    The static-at-1x "no-start" signature is AMBIGUOUS, because MechJeb's own
    NodeExecutor.StateWarpAlign holds at 1x with an UNCHANGED orbit for up to
    600 game-seconds BEFORE ignition when the craft is not AlignedAndSettled.
    The node's own clock disambiguates it."""

    def test_pre_node_frame_holds_instead_of_flaking(self):
        """THE flight-1 regression cell. Node at 21549.027, the give-up frame
        at 21539.4 (burnStaticAge 600.18): MechJeb had not reached ignition
        yet, so this must HOLD, not flake."""
        self.assertEqual(
            mlib.classify_capture_nostart(node_ut=21549.027, ut=21539.434,
                                          node_count=1, replans_done=0),
            mlib.CAPTURE_NOSTART_HOLD)

    def test_hold_extends_through_the_grace_past_the_node(self):
        grace = mlib.CAPTURE_BURN_WINDOW_GRACE_SECONDS
        self.assertEqual(
            mlib.classify_capture_nostart(node_ut=1000.0, ut=1000.0 + grace,
                                          node_count=1, replans_done=0),
            mlib.CAPTURE_NOSTART_HOLD)

    def test_passed_window_replans_once_then_flakes(self):
        grace = mlib.CAPTURE_BURN_WINDOW_GRACE_SECONDS
        late = 1000.0 + grace + 1.0
        self.assertEqual(
            mlib.classify_capture_nostart(node_ut=1000.0, ut=late,
                                          node_count=1, replans_done=0),
            mlib.CAPTURE_NOSTART_REPLAN)
        self.assertEqual(
            mlib.classify_capture_nostart(
                node_ut=1000.0, ut=late, node_count=1,
                replans_done=mlib.MAX_CAPTURE_REPLANS),
            mlib.CAPTURE_NOSTART_FLAKE)

    def test_no_node_and_unreadable_node_clock_fail_closed_to_the_flake(self):
        """An unreadable clock is neither "still ahead" nor "window passed":
        it must burn NO re-plan budget and keep the original no-start name."""
        self.assertEqual(
            mlib.classify_capture_nostart(node_ut=1000.0, ut=2000.0,
                                          node_count=0, replans_done=0),
            mlib.CAPTURE_NOSTART_FLAKE)
        self.assertEqual(
            mlib.classify_capture_nostart(node_ut=float("nan"), ut=2000.0,
                                          node_count=1, replans_done=0),
            mlib.CAPTURE_NOSTART_FLAKE)
        self.assertEqual(
            mlib.classify_capture_nostart(node_ut=1000.0, ut=float("nan"),
                                          node_count=1, replans_done=0),
            mlib.CAPTURE_NOSTART_FLAKE)

    def test_mechjeb_hold_constant_matches_the_default_nostart_bound(self):
        """The collision that CAUSED flight-1's false positive, pinned so a
        future bound change cannot silently re-create it: MechJeb's WARPALIGN
        hold is 600 s and burnNoStartSeconds defaults to 600 s, so the static
        clock expires at the exact ignition instant."""
        self.assertEqual(mlib.MJ_EXECUTOR_WARPALIGN_HOLD_SECONDS, 600.0)
        self.assertEqual(mlib.b5_params_from_dict({}).burn_nostart_seconds,
                         mlib.MJ_EXECUTOR_WARPALIGN_HOLD_SECONDS)


class CaptureExecutorClassifierTests(unittest.TestCase):
    """mlib.classify_capture_executor: the OBSERVED (not commanded) executor
    channel. Returns (verdict, new_disabled_streak)."""

    def test_unread_channel_grants_no_verdict(self):
        self.assertEqual(
            mlib.classify_capture_executor(-1, 0, 0, node_count=1),
            (mlib.CAPTURE_EXEC_UNKNOWN, 0))
        # An unread channel never accumulates a streak either.
        self.assertEqual(
            mlib.classify_capture_executor(-1, 2, 0, node_count=1),
            (mlib.CAPTURE_EXEC_UNKNOWN, 0))

    def test_observed_enabled_is_running_and_clears_the_streak(self):
        self.assertEqual(
            mlib.classify_capture_executor(1, 2, 0, node_count=1),
            (mlib.CAPTURE_EXEC_RUNNING, 0))

    def test_no_pending_node_is_never_an_executor_fault(self):
        """The executor legitimately self-disables once it consumes the node
        (decompiled OnFixedUpdate: !_hasNodes -> Abort()); the consumed /
        under-burn paths own that frame."""
        self.assertEqual(
            mlib.classify_capture_executor(0, 2, 0, node_count=0),
            (mlib.CAPTURE_EXEC_RUNNING, 0))

    def test_observed_down_debounces_then_reissues_then_dies(self):
        debounce = mlib.CAPTURE_EXECUTOR_DISABLED_DEBOUNCE_FRAMES
        streak = 0
        for i in range(debounce - 1):
            verdict, streak = mlib.classify_capture_executor(0, streak, 0,
                                                             node_count=1)
            self.assertEqual(verdict, mlib.CAPTURE_EXEC_RUNNING, i)
            self.assertEqual(streak, i + 1)
        verdict, streak = mlib.classify_capture_executor(0, streak, 0,
                                                         node_count=1)
        self.assertEqual(verdict, mlib.CAPTURE_EXEC_REISSUE)
        self.assertEqual(streak, 0)
        # Past the re-issue cap the same debounced observation is terminal,
        # and the streak is CAPPED (no unbounded gate-line storm).
        verdict, streak = mlib.classify_capture_executor(
            0, debounce - 1, mlib.MAX_CAPTURE_EXECUTOR_REISSUES, node_count=1)
        self.assertEqual(verdict, mlib.CAPTURE_EXEC_DEAD)
        self.assertEqual(streak, debounce)


class B5CaptureExecutorSupervisionTests(unittest.TestCase):
    """The CAPTURE-BURN branch wiring of the two classifiers above (B11
    flight 1, 2026-07-24)."""

    def _static(self, ut, **kw):
        """A static-at-1x, still-hyperbolic capture frame: the exact shape
        that trips the no-start watchdog."""
        base = dict(body="Mun", altitude=1_000_000.0, apoapsis=-4_000_000.0,
                    periapsis=900_000.0, eccentricity=1.3, node_count=1,
                    node_dv=277.016)
        base.update(kw)
        return snap(ut=ut, **base)

    def _armed(self, **kw):
        """A CAPTURE-BURN state whose static-at-1x clock is already expired."""
        base = dict(planned_node_count=1, burn_entry_ap=-4_000_000.0,
                    burn_entry_pe=900_000.0, burn_prev_ap=-4_000_000.0,
                    burn_prev_pe=900_000.0, burn_static_since=0.0)
        base.update(kw)
        return _b11_state(mlib.B5_CAPTURE_BURN, **base)

    def test_flight1_signature_no_longer_flakes(self):
        """THE regression cell, replayed from harness/results/b11-flight1.out:
        the executor is OBSERVED armed, the orbit has been static at 1x for
        600.18 s, and the node is 9.6 s away. Flight 1 flaked here; the fixed
        machine must stay in CAPTURE-BURN."""
        state = self._armed(burn_static_since=20939.25)
        state, actions = mlib.b5_decide(
            state, self._static(21539.434, node_ut=21549.027,
                                node_executor_enabled=1))
        self.assertFalse(state.done)
        self.assertEqual(state.phase, mlib.B5_CAPTURE_BURN)
        self.assertEqual(actions, [])

    def test_hold_applies_even_with_the_channel_unread(self):
        """The node-clock guard does not DEPEND on the new channel: a run that
        never opted into the read is still protected from the false positive."""
        state = self._armed(burn_static_since=20939.25)
        state, _ = mlib.b5_decide(
            state, self._static(21539.434, node_ut=21549.027))
        self.assertFalse(state.done)
        self.assertEqual(state.phase, mlib.B5_CAPTURE_BURN)

    def test_observed_down_executor_is_reissued_then_named(self):
        state = self._armed()
        debounce = mlib.CAPTURE_EXECUTOR_DISABLED_DEBOUNCE_FRAMES
        reissues = 0
        for _ in range(mlib.MAX_CAPTURE_EXECUTOR_REISSUES):
            for _ in range(debounce):
                state, actions = mlib.b5_decide(
                    state, self._static(100.0, node_ut=9_000.0,
                                        node_executor_enabled=0))
            reissues += 1
            self.assertEqual([a.kind for a in actions],
                             [mlib.ACTION_MJ_EXECUTE_NODES])
            self.assertEqual(state.capture_exec_reissues, reissues)
            self.assertFalse(state.done)
        for _ in range(debounce):
            state, actions = mlib.b5_decide(
                state, self._static(100.0, node_ut=9_000.0,
                                    node_executor_enabled=0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("capture-executor-not-enabled", state.flake_reason)

    def test_reissue_restamps_the_progress_anchor(self):
        """A fresh executor attempt earns a FULL static window (the
        flameout-stage re-anchor discipline), never the expired one."""
        state = self._armed()
        for _ in range(mlib.CAPTURE_EXECUTOR_DISABLED_DEBOUNCE_FRAMES):
            state, _ = mlib.b5_decide(
                state, self._static(4_242.0, node_ut=9_000.0,
                                    node_executor_enabled=0))
        self.assertAlmostEqual(state.burn_static_since, 4_242.0)

    def test_late_arrival_replans_once_then_names_the_missed_window(self):
        """The craft coasted through the node's window with the node UNBURNED:
        never fly a stale node -- clear it and re-solve, bounded."""
        grace = mlib.CAPTURE_BURN_WINDOW_GRACE_SECONDS
        state = self._armed()
        state, actions = mlib.b5_decide(
            state, self._static(1_000.0 + grace + 1.0, node_ut=1_000.0,
                                node_executor_enabled=1))
        self.assertEqual(state.phase, mlib.B5_PLAN_CAPTURE)
        self.assertEqual(state.capture_replans_done, 1)
        kinds = [a.kind for a in actions]
        self.assertEqual(kinds[0], mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES)
        # ONLY the clear on the transition frame: MechJeb's NodeExecutor
        # self-aborts on the next physics frame ONLY once it OBSERVES an empty
        # node list, and remove_nodes() + make_nodes() in one fly-loop frame
        # are two RPCs that can land inside a single 20 ms physics frame -- so
        # the precondition may never hold, the executor stays engaged across
        # the re-plan and the next handoff calls execute_all_nodes() on an
        # already-enabled module (the flights 6-7 poisoned-re-engage family).
        self.assertNotIn(mlib.ACTION_MJ_PLAN_CAPTURE, kinds)
        # The plan follows on the NEXT poll through PLAN-CAPTURE's own cadence,
        # and the skipped emission does NOT consume an attempt.
        self.assertEqual(state.plan_attempts, 0)
        state, actions = mlib.b5_decide(
            state, snap(ut=1_000.0 + grace + 2.0, body="Mun",
                        altitude=1_000_000.0, periapsis=900_000.0,
                        node_count=0))
        self.assertIn(mlib.ACTION_MJ_PLAN_CAPTURE, [a.kind for a in actions])
        self.assertEqual(state.plan_attempts, 1)
        # A SECOND missed window has no budget left -> the named fast-fail.
        state = self._armed(capture_replans_done=mlib.MAX_CAPTURE_REPLANS)
        state, _ = mlib.b5_decide(
            state, self._static(1_000.0 + grace + 1.0, node_ut=1_000.0,
                                node_executor_enabled=1))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("capture-window-missed", state.flake_reason)

    def test_a_real_burn_still_exits_to_park(self):
        """The supervisor must not intercept the SUCCESS path: an executor
        that consumed the node into a bound orbit still parks."""
        state = _b11_state(mlib.B5_CAPTURE_BURN, planned_node_count=1,
                           burn_entry_ap=-5_000_000.0, burn_entry_pe=900_000.0)
        state, _ = mlib.b5_decide(
            state, snap(ut=200.0, body="Mun", altitude=1_000_000.0,
                        apoapsis=1_010_000.0, periapsis=990_000.0,
                        eccentricity=0.01, node_count=0,
                        node_executor_enabled=0))
        self.assertEqual(state.phase, mlib.B5_PARK)


class B5ParkTests(unittest.TestCase):
    """PARK: the held-dwell gate (the forge_lko pattern re-pointed at a foreign
    body), the 1x warp self-heal that protects the recorded coverage, and the
    two distinguishable give-ups."""

    def test_requires_both_the_debounce_and_the_dwell(self):
        state = _b11_state(mlib.B5_PARK)
        # In-gate immediately, but the dwell has not elapsed.
        for _ in range(B11_PARAMS.park_debounce):
            state, _ = mlib.b5_decide(state, _parked(ut=10.0))
        self.assertEqual(state.phase, mlib.B5_PARK)
        self.assertTrue(state.park_ever_stable)
        # Dwell elapsed AND still in-gate -> commit.
        state, actions = mlib.b5_decide(
            state, _parked(ut=B11_PARAMS.park_dwell + 1.0))
        self.assertEqual(state.phase, mlib.B5_ORBIT_COMMIT)
        self.assertEqual([a.kind for a in actions],
                         [mlib.ACTION_PARSEK_COMMIT_TREE])

    def test_a_dropped_frame_resets_the_debounce(self):
        state = _b11_state(mlib.B5_PARK)
        state, _ = mlib.b5_decide(state, _parked(ut=10.0))
        state, _ = mlib.b5_decide(state, _parked(ut=20.0, situation="FLYING"))
        self.assertEqual(state.park_stable_streak, 0)

    def test_park_gate_fails_closed_on_unread_tumble(self):
        """angular_velocity NaN (the runner not opting into the read) must
        never certify a stabilized ship. Guards a park gate that greens on
        evidence it does not have."""
        self.assertFalse(mlib._b5_park_stable(
            B11_PARAMS, _parked(angular_velocity=float("nan"))))

    def test_park_gate_requires_the_target_body(self):
        self.assertFalse(mlib._b5_park_stable(B11_PARAMS, _parked(body="Kerbin")))

    def test_park_self_heals_rails_warp_back_to_1x(self):
        """The park dwell IS the recorded in-foreign-SOI coverage, so a
        leftover executor rails warp is pulled back to 1x (on change only)."""
        state = _b11_state(mlib.B5_PARK, warp_cmd=0)
        state, actions = mlib.b5_decide(
            state, _parked(ut=10.0, warp_mode=mlib.WARP_RAILS, warp_rate=1000.0))
        self.assertEqual([(a.kind, a.value) for a in actions],
                         [(mlib.ACTION_SET_RAILS_WARP, 0.0)])
        # Settled at 1x: nothing emitted.
        state, actions = mlib.b5_decide(state, _parked(ut=20.0))
        self.assertEqual(actions, [])

    def test_park_cancels_a_leftover_native_warp(self):
        state = _b11_state(mlib.B5_PARK, warp_to_cmd=9999.0)
        _, actions = mlib.b5_decide(state, _parked(ut=10.0, warping_to=9999.0))
        self.assertEqual([a.kind for a in actions], [mlib.ACTION_CANCEL_WARP])

    def test_never_stabilized_give_up_names_the_readings(self):
        state = _b11_state(mlib.B5_PARK)
        state, _ = mlib.b5_decide(
            state, _parked(ut=B11_PARAMS.park_timeout + 1.0, situation="FLYING"))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("never reached a stable park", state.flake_reason)

    def test_stabilized_but_not_held_give_up_is_distinct(self):
        state = _b11_state(mlib.B5_PARK)
        for _ in range(B11_PARAMS.park_debounce):
            state, _ = mlib.b5_decide(state, _parked(ut=10.0))
        state, _ = mlib.b5_decide(
            state, _parked(ut=B11_PARAMS.park_timeout + 1.0, situation="FLYING"))
        self.assertTrue(state.done)
        self.assertIn("reached the park gate at least once", state.flake_reason)
        # The wording must say what the code ENFORCES: the dwell is measured
        # from PHASE ENTRY, not from first stability, so the give-up may not
        # claim the park "HELD" (or failed to hold) across the whole dwell.
        self.assertNotIn("HELD", state.flake_reason)
        self.assertIn("measured from phase entry", state.flake_reason)

    def test_never_stabilized_give_up_still_cancels_an_active_native_warp(self):
        """A PARK that times out on the SAME frame a stray native warp is seen
        must carry the cancel out with the give-up. The give-up used to return
        [] while the self-heal had already set warp_to_cmd=None, so the state
        claimed a teardown that never reached the runner -- and the runner
        drives StopRecording / CommitTree / FlushAndQuit next, against a game
        that is still warping."""
        state = _b11_state(mlib.B5_PARK, warp_to_cmd=9999.0)
        state, actions = mlib.b5_decide(
            state, _parked(ut=B11_PARAMS.park_timeout + 1.0,
                           situation="FLYING", warping_to=9999.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("never reached a stable park", state.flake_reason)
        self.assertEqual([a.kind for a in actions], [mlib.ACTION_CANCEL_WARP])
        # The state and the emitted actions must agree: no state that says the
        # warp is down without the action that puts it down.
        self.assertIsNone(state.warp_to_cmd)
        self.assertEqual(state.warp_cmd, 0)

    def test_stabilized_give_up_still_drops_a_held_rails_warp(self):
        """Same teardown obligation on the other give-up, via the rails leg."""
        state = _b11_state(mlib.B5_PARK)
        for _ in range(B11_PARAMS.park_debounce):
            state, _ = mlib.b5_decide(state, _parked(ut=10.0))
        state, actions = mlib.b5_decide(
            state, _parked(ut=B11_PARAMS.park_timeout + 1.0, situation="FLYING",
                           warp_mode=mlib.WARP_RAILS, warp_rate=1000.0))
        self.assertTrue(state.done)
        self.assertIn("reached the park gate at least once", state.flake_reason)
        self.assertEqual([(a.kind, a.value) for a in actions],
                         [(mlib.ACTION_SET_RAILS_WARP, 0.0)])
        self.assertEqual(state.warp_cmd, 0)

    def test_a_settled_1x_park_give_up_emits_nothing(self):
        """Negative control: the common case is a park that was never warping,
        and it must still time out silently -- the teardown rides the give-up
        only when there is a warp to tear down."""
        state = _b11_state(mlib.B5_PARK)
        state, actions = mlib.b5_decide(
            state, _parked(ut=B11_PARAMS.park_timeout + 1.0, situation="FLYING"))
        self.assertTrue(state.done)
        self.assertEqual(actions, [])

    def test_park_stable_streak_is_capped_at_the_debounce_depth(self):
        """park_stable_streak is a DIFFED field: an uncapped counter emits one
        gate line + one 21-line window dump per frame of the whole dwell. The
        cap is behaviour-identical (every gate tests only >= park_debounce)."""
        state = _b11_state(mlib.B5_PARK)
        for i in range(B11_PARAMS.park_debounce + 20):
            prev = state
            state, _ = mlib.b5_decide(state, _parked(ut=10.0 + i))
            self.assertLessEqual(state.park_stable_streak,
                                 B11_PARAMS.park_debounce)
            if i >= B11_PARAMS.park_debounce:
                # Past the cap the field stops changing, so it stops emitting.
                self.assertEqual(
                    [c for c in mlib.diff_machine_state(prev, state)
                     if c.startswith("parkStableStreak")], [])
        self.assertTrue(state.park_ever_stable)

    def test_flake_reason_rides_the_machine_state_line_and_dict(self):
        """A live status read must be able to show WHY the machine is about to
        end. The reason reached the RESULT but never the periodic machine-state
        line, so an operator watching a run saw done/verdict with no cause."""
        state = _b11_state(mlib.B5_PARK)
        state, _ = mlib.b5_decide(
            state, _parked(ut=B11_PARAMS.park_timeout + 1.0, situation="FLYING"))
        self.assertTrue(state.done)
        line = mlib.format_machine_state(state, 700.0)
        self.assertIn("flakeReason=", line)
        self.assertIn("never_reached_a_stable_park", line)
        # ONE token: the reason is a whole sentence carrying '=' characters, and
        # status.py's parse_kv_tokens splits on whitespace and partitions on
        # '=' -- an unsanitized reason would inject bogus keys (ut=, nodes=).
        tokens = [t for t in line.split() if "=" in t]
        self.assertEqual(len(tokens), len(mlib.MACHINE_STATE_FIELDS) + 1)
        self.assertEqual(mlib.machine_state_dict(state, 700.0)["flakeReason"],
                         state.flake_reason)

    def test_machine_state_line_has_no_reason_before_a_give_up(self):
        state = _b11_state(mlib.B5_PARK)
        self.assertIn("flakeReason=none", mlib.format_machine_state(state, 10.0))

    def test_leaving_the_soi_during_park_is_assert_fail(self):
        state = _b11_state(mlib.B5_PARK)
        state, _ = mlib.b5_decide(state, _parked(ut=10.0, body="Kerbin"))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("left the target SOI", state.loss_reason)


def _status_kv(line):
    """The `k=v` pairs `harness/status.py` would parse out of a machine line -
    the REAL consumer, imported here rather than re-implemented, so this cell
    cannot drift from the parser it is guarding."""
    import status
    return status.parse_kv_tokens(line)


class MachineStateFreeTextTokenTests(unittest.TestCase):
    """Every FREE-TEXT field on the machine-state line must survive
    `status.py::parse_kv_tokens` as ONE token.

    THE REGRESSION THIS EXISTS FOR, found in review rather than in a flight:
    `start_in_orbit_last_reason` was added to `MACHINE_STATE_FIELDS` - so an
    operator watching a lane sit in PRELAUNCH could see WHICH entry-gate
    conjunct was failing - without being added to `_MACHINE_TOKEN_FIELDS`. The
    reasons are whole sentences, `parse_kv_tokens` splits on whitespace, and the
    result is not a garbled reading but a CONFIDENT WRONG one:
    `startInOrbitGate=SOI body is 'Kerbin', ...` parses to the three-character
    string `'SOI'`. The field would have been silently useless at exactly the
    moment it was written to serve.

    WHY THE EXISTING flake-reason CELL DID NOT CATCH IT: it builds a B11 state
    where `start_in_orbit_last_reason` is None, which renders `none` - a clean
    single token. Only a frame that FAILS the gate produces the free text, so
    this cell drives one deliberately.

    Written over BOTH squeezed fields rather than just the new one, because the
    invariant is "every free-text field", not "this field"."""

    def _orbit_start_params(self, **over):
        base = {
            "startInOrbit": True,
            "homeBodyName": "Duna",
            "targetBodyName": "Ike",
            "startInOrbitMinPeriapsisMeters": 300000,
            "startInOrbitMaxApoapsisMeters": 1500000,
            "startInOrbitMaxEccentricity": 0.05,
            "captureEnabled": True,
        }
        base.update(over)
        return mlib.b5_params_from_dict(base)

    def _out_of_gate_state(self):
        """One PRELAUNCH frame that FAILS the gate (wrong SOI body), so the
        reason is non-None free text."""
        state = mlib.b5_initial_state(self._orbit_start_params())
        state, _ = mlib.b5_decide(state, TelemetrySnapshot(
            ut=9160396.0, body="Kerbin", situation="ORBITING",
            apoapsis=719680.0, periapsis=717047.0, eccentricity=0.0013,
            altitude=718363.0))
        return state

    def test_the_gate_reason_is_multi_word_free_text(self):
        # The PREMISE. If these reasons ever became single tokens the rest of
        # this cell would be vacuous, so assert the shape the squeeze is for.
        state = self._out_of_gate_state()
        self.assertIsNotNone(state.start_in_orbit_last_reason)
        self.assertIn(" ", state.start_in_orbit_last_reason)

    def test_the_gate_reason_round_trips_through_parse_kv_tokens(self):
        state = self._out_of_gate_state()
        line = mlib.format_machine_state(state, 9160396.0)
        value = _status_kv(line).get("startInOrbitGate")
        self.assertIsNotNone(value, "startInOrbitGate absent from the line")
        # NOT truncated: the pre-fix value was exactly 'SOI'. The squeeze
        # collapses whitespace rather than cutting, so the whole reason survives
        # as one token. Checked by CONTENT, not by length, so re-wording a gate
        # reason does not oblige an edit here.
        self.assertNotEqual(value, "SOI")
        self.assertIn("Kerbin", value)
        self.assertIn("Duna", value)
        self.assertNotIn(" ", value)

    def test_every_squeezed_field_keeps_the_line_token_count_exact(self):
        # The line carries EXACTLY one `k=v` token per declared field (plus
        # burnStaticAge). A field leaking spaces ADDS tokens; one leaking '='
        # adds bogus KEYS - both are checked, since the tuple guards both.
        state = self._out_of_gate_state()
        line = mlib.format_machine_state(state, 9160396.0)
        tokens = [t for t in line.split() if "=" in t]
        self.assertEqual(len(tokens), len(mlib.MACHINE_STATE_FIELDS) + 1)
        known = set(dict(mlib.MACHINE_STATE_FIELDS).values()) | {"burnStaticAge"}
        self.assertEqual(
            [], sorted(k for k in _status_kv(line) if k not in known),
            "a free-text field injected a bogus key into the machine line")

    def test_the_status_file_keeps_the_untruncated_reason(self):
        # The LINE is deliberately lossy; the DICT is not. An operator who needs
        # the whole sentence reads the status file.
        state = self._out_of_gate_state()
        self.assertEqual(
            mlib.machine_state_dict(state, 9160396.0)["startInOrbitGate"],
            state.start_in_orbit_last_reason)

    def test_both_free_text_fields_are_declared_squeezed(self):
        # The invariant itself, so a THIRD free-text field added to the line
        # without an entry here reds on this cell rather than in a live status
        # read - and so a squeezed name that is not ON the line reds too.
        self.assertIn("flake_reason", mlib._MACHINE_TOKEN_FIELDS)
        self.assertIn("start_in_orbit_last_reason", mlib._MACHINE_TOKEN_FIELDS)
        declared = dict(mlib.MACHINE_STATE_FIELDS)
        for attr in mlib._MACHINE_TOKEN_FIELDS:
            self.assertIn(attr, declared,
                          "%s is squeezed but not on the line" % attr)


class B5OrbitCommitTests(unittest.TestCase):
    """ORBIT-COMMIT: the mid-mission command-seam CommitTree is the terminal,
    and each of its failure tokens names itself."""

    def test_ok_terminates_the_machine(self):
        state = _b11_state(mlib.B5_ORBIT_COMMIT)
        state, actions = mlib.b5_decide(
            state, _parked(ut=10.0, seam_commit_result="OK"))
        self.assertEqual(state.phase, mlib.B5_ORBIT_COMMITTED)
        self.assertTrue(state.done)
        self.assertIsNone(state.verdict)
        self.assertEqual(state.commit_result, "OK")
        self.assertEqual(actions, [])

    def test_empty_result_holds_the_phase(self):
        """"" = not issued / still polling: fail closed, stay in phase until a
        terminal token or the commit budget."""
        state = _b11_state(mlib.B5_ORBIT_COMMIT)
        state, _ = mlib.b5_decide(state, _parked(ut=10.0))
        self.assertEqual(state.phase, mlib.B5_ORBIT_COMMIT)
        self.assertFalse(state.done)

    def test_seam_error_flakes_with_the_seam_outcome_named(self):
        for token in ("ERROR", "TIMEOUT"):
            state = _b11_state(mlib.B5_ORBIT_COMMIT)
            state, _ = mlib.b5_decide(
                state, _parked(ut=10.0, seam_commit_result=token))
            self.assertTrue(state.done, token)
            self.assertEqual(state.verdict, mlib.MISSION_FLAKE, token)
            self.assertIn("tree-commit seam returned %s" % token,
                          state.flake_reason)
            self.assertEqual(state.commit_result, token)

    def test_commit_budget_expiry_is_named(self):
        state = _b11_state(mlib.B5_ORBIT_COMMIT)
        state, _ = mlib.b5_decide(
            state, _parked(ut=B11_PARAMS.commit_timeout + 1.0))
        self.assertTrue(state.done)
        self.assertIn("never answered", state.flake_reason)


class B5CaptureEvidenceTests(unittest.TestCase):
    """The carried evidence the capture assertions read: min-altitude tracking
    across the whole in-SOI stay, and the six-row capture evaluator."""

    def test_min_altitude_tracks_through_the_capture_phases(self):
        """For a flyby the closest-approach evidence is TARGET-FLYBY only; for
        a capture mission it spans the whole in-SOI stay, so the same floor
        assertion also certifies the PARKED orbit's periapsis."""
        state = _b11_state(mlib.B5_PARK, min_target_altitude=None)
        state, _ = mlib.b5_decide(state, _parked(ut=10.0, altitude=980_000.0))
        self.assertAlmostEqual(state.min_target_altitude, 980_000.0)
        state, _ = mlib.b5_decide(state, _parked(ut=20.0, altitude=940_000.0))
        self.assertAlmostEqual(state.min_target_altitude, 940_000.0)
        state, _ = mlib.b5_decide(state, _parked(ut=30.0, altitude=990_000.0))
        self.assertAlmostEqual(state.min_target_altitude, 940_000.0)

    def _happy_state(self):
        return _b11_state(
            mlib.B5_ORBIT_COMMITTED,
            phases_reached=(mlib.B5_PRELAUNCH, mlib.B5_ORBIT,
                            mlib.B5_TARGET_FLYBY, mlib.B5_PLAN_CAPTURE,
                            mlib.B5_CAPTURE_BURN, mlib.B5_PARK,
                            mlib.B5_ORBIT_COMMIT, mlib.B5_ORBIT_COMMITTED),
            capture_apoapsis=1_010_000.0, capture_periapsis=990_000.0,
            capture_eccentricity=0.01, park_ever_stable=True,
            commit_result="OK", min_target_altitude=940_000.0)

    def test_capture_mode_returns_six_rows_all_met_on_a_good_flight(self):
        st = self._happy_state()
        outcomes = mlib.evaluate_b5_assertions(
            [], B11_PARAMS, phases_reached=st.phases_reached,
            min_target_altitude=st.min_target_altitude, state=st)
        self.assertEqual([o.name for o in outcomes],
                         ["reachedOrbit", "reachedTargetSoi",
                          "flybyPeriapsisFloor", "capturedInTargetOrbit",
                          "parkedStable", "treeCommitted"])
        self.assertTrue(all(o.met for o in outcomes), outcomes)
        # returnedToHome is GONE in capture mode: the mission must not return.
        self.assertNotIn("returnedToHome", [o.name for o in outcomes])

    def test_captured_row_unmet_without_a_bound_orbit(self):
        st = self._happy_state()
        st = st.__class__(**{**st.__dict__, "capture_apoapsis": -4_000_000.0})
        by_name = {o.name: o for o in mlib.evaluate_b5_assertions(
            [], B11_PARAMS, phases_reached=st.phases_reached,
            min_target_altitude=st.min_target_altitude, state=st)}
        self.assertFalse(by_name["capturedInTargetOrbit"].met)

    def test_committed_row_unmet_without_an_ok_seam_verdict(self):
        st = self._happy_state()
        st = st.__class__(**{**st.__dict__, "commit_result": ""})
        by_name = {o.name: o for o in mlib.evaluate_b5_assertions(
            [], B11_PARAMS, phases_reached=st.phases_reached,
            min_target_altitude=st.min_target_altitude, state=st)}
        self.assertFalse(by_name["treeCommitted"].met)

    def test_capture_rows_degrade_unmet_without_a_state(self):
        """The shells pass the terminated machine state; a caller that does not
        must read UNMET, never a fabricated pass (SF-2 fail-closed discipline)."""
        outcomes = mlib.evaluate_b5_assertions(
            [], B11_PARAMS,
            phases_reached=(mlib.B5_ORBIT, mlib.B5_TARGET_FLYBY, mlib.B5_PARK,
                            mlib.B5_ORBIT_COMMIT, mlib.B5_ORBIT_COMMITTED),
            min_target_altitude=940_000.0)
        by_name = {o.name: o.met for o in outcomes}
        self.assertFalse(by_name["capturedInTargetOrbit"])
        self.assertFalse(by_name["parkedStable"])
        self.assertFalse(by_name["treeCommitted"])

    def test_unmet_capture_rows_serialize_as_valid_json(self):
        """AssertionOutcome.to_dict scrubs a non-finite VALUE but NOT the detail
        dict, and serialize_mission_result renders with allow_nan=False -- so a
        mission that never captured (carried readings all None) must still
        produce a writable result. Guards the exact crash a NaN-filled detail
        caused on the ASSERT-FAIL path."""
        outcomes = mlib.evaluate_b5_assertions(
            [], B11_PARAMS,
            phases_reached=(mlib.B5_ORBIT, mlib.B5_TARGET_FLYBY),
            min_target_altitude=None, state=_b11_state(mlib.B5_TARGET_FLYBY))
        result = mlib.build_mission_result(
            "b11_mun_orbit", mlib.MISSION_ASSERT_FAIL, "left the target SOI",
            (mlib.B5_ORBIT, mlib.B5_TARGET_FLYBY), 1, 1.0, 50000, outcomes,
            12.0, "0.5.4", "0.5.4")
        text = mlib.serialize_mission_result(result)
        self.assertNotIn("NaN", text)
        parsed = mlib.parse_mission_result(text)
        ok, errs = mlib.validate_mission_result(parsed)
        self.assertTrue(ok, errs)

    def test_orbit_committed_is_a_terminal_phase(self):
        self.assertIn(mlib.B5_ORBIT_COMMITTED, mlib.B5_PHASES)
        self.assertIn(mlib.B5_PARK, mlib.B5_PHASES)
        st = mlib.b5_initial_state(B11_PARAMS)
        entered = mlib._b5_enter(st, mlib.B5_ORBIT_COMMITTED, 10.0, None)
        self.assertTrue(entered.done)


class B5CaptureParamParseTests(unittest.TestCase):
    """The spec -> params round trip for the ORBIT-tail keys (the scenario
    specs are the only place they are set)."""

    def test_orbit_tail_keys_parse(self):
        p = mlib.b5_params_from_dict({
            "captureEnabled": True,
            "capturePlanTimeoutSeconds": 111,
            "captureBurnTimeoutSeconds": 60000,
            "parkMinPeriapsisMeters": 15000,
            "parkMaxApoapsisMeters": 2000000,
            "parkMaxEccentricity": 0.25,
            "parkMaxAngularVelocityRadPerSec": 0.04,
            "parkSituations": ["ORBITING", "SUB_ORBITAL"],
            "parkDwellSeconds": 180,
            "parkDebounceFrames": 4,
            "parkTimeoutSeconds": 600,
            "commitTimeoutSeconds": 240,
        })
        self.assertTrue(p.capture_enabled)
        self.assertEqual(p.capture_plan_timeout, 111.0)
        self.assertEqual(p.capture_burn_timeout, 60000.0)
        self.assertEqual(p.park_min_periapsis, 15000.0)
        self.assertEqual(p.park_max_apoapsis, 2_000_000.0)
        self.assertEqual(p.park_max_eccentricity, 0.25)
        self.assertEqual(p.park_max_angular_velocity, 0.04)
        self.assertEqual(p.park_situations, ("ORBITING", "SUB_ORBITAL"))
        self.assertEqual(p.park_dwell, 180.0)
        self.assertEqual(p.park_debounce, 4)
        self.assertEqual(p.park_timeout, 600.0)
        self.assertEqual(p.commit_timeout, 240.0)

    def test_phase_budgets_route_to_the_orbit_tail_params(self):
        self.assertEqual(mlib._b5_phase_budget(B11_PARAMS, mlib.B5_PLAN_CAPTURE),
                         B11_PARAMS.capture_plan_timeout)
        self.assertEqual(mlib._b5_phase_budget(B11_PARAMS, mlib.B5_CAPTURE_BURN),
                         B11_PARAMS.capture_burn_timeout)
        self.assertEqual(mlib._b5_phase_budget(B11_PARAMS, mlib.B5_PARK),
                         B11_PARAMS.park_timeout)
        self.assertEqual(mlib._b5_phase_budget(B11_PARAMS, mlib.B5_ORBIT_COMMIT),
                         B11_PARAMS.commit_timeout)
        self.assertIsNone(mlib._b5_phase_budget(B11_PARAMS,
                                                mlib.B5_ORBIT_COMMITTED))

    def test_orbit_tail_state_is_observable(self):
        """The capture / park / commit decision state rides the machine-state
        line + status file (the operator's only live window into a phase that
        can sit for minutes)."""
        st = _b11_state(mlib.B5_PARK, park_stable_streak=2, park_ever_stable=True,
                        capture_apoapsis=1_010_000.0, commit_result="")
        d = mlib.machine_state_dict(st, ut=100.0)
        self.assertEqual(d["parkStableStreak"], 2)
        self.assertTrue(d["parkEverStable"])
        self.assertEqual(d["captureAp"], 1_010_000.0)
        self.assertIn("captureArmStreak", d)
        line = mlib.format_machine_state(st, ut=100.0)
        self.assertIn("parkStableStreak=2", line)


# ---------------------------------------------------------------------------
# LANDING-mission tail (b13_mun_landing / b14_minmus_landing): the DESCENT
# supervisor, the two independent liveness channels, the settled-touchdown gate,
# the commit-on-the-surface terminal, and the proof that NONE of it is reachable
# for the flyby / orbit families.
# ---------------------------------------------------------------------------

B13_PARAMS = mlib.B5Params(
    target_apoapsis=80000.0,
    target_periapsis=80000.0,
    apo_error=5000.0,
    peri_error=5000.0,
    ascent_timeout=420.0,
    circularize_timeout=300.0,
    target_body="Mun",
    home_body="Kerbin",
    transfer_min_apoapsis=10_000_000.0,
    course_correct_periapsis=250000.0,
    plan_timeout=300.0,
    plan_retry_seconds=10.0,
    transfer_burn_timeout=4000.0,
    coast_timeout=400_000.0,
    flyby_timeout=300_000.0,
    coast_warp_factor=6,
    flyby_warp_factor=5,
    target_periapsis_floor=10000.0,
    capture_enabled=True,
    capture_plan_timeout=300.0,
    capture_burn_timeout=60000.0,
    park_min_periapsis=15000.0,
    park_max_apoapsis=2_000_000.0,
    park_max_eccentricity=0.25,
    park_max_angular_velocity=0.05,
    park_situations=("ORBITING",),
    park_dwell=180.0,
    park_debounce=3,
    park_timeout=600.0,
    commit_timeout=300.0,
    landing_enabled=True,
    descent_timeout=3000.0,
    landing_touchdown_speed=0.5,
    landing_deploy_gears=True,
    landing_deploy_chutes=False,
    landing_rcs_adjustment=False,
    landing_progress_window=900.0,
    landing_progress_min_drop=500.0,
    landed_situations=("LANDED", "SPLASHED"),
    landed_max_vertical_speed=1.0,
    landed_max_horizontal_speed=1.0,
    landed_dwell=120.0,
    landed_debounce=3,
    landed_timeout=600.0,
    # Pre-policy shape (see B11_PARAMS); the policy cells flip these on.
    park_physics_warp=False,
    descent_coast_warp=False,
)


def _b13_state(phase, **overrides):
    """A capture+landing-enabled B5State pinned in ``phase`` with entry ut=0."""
    base = mlib.b5_initial_state(B13_PARAMS)
    fields = {**base.__dict__, "phase": phase, "phase_entry_ut": 0.0}
    fields.update(overrides)
    return base.__class__(**fields)


def _descending(**kw):
    """A DESCENT snapshot with the autopilot OBSERVED enabled and the craft
    falling, unless overridden."""
    base = dict(ut=100.0, body="Mun", situation="SUB_ORBITAL",
                altitude=100_000.0, vertical_speed=-120.0,
                horizontal_speed=200.0, landing_ap_enabled=1,
                landing_ap_status="Doing deorbit burn.")
    base.update(kw)
    return snap(**base)


def _landed(**kw):
    """A snapshot that satisfies every settled-touchdown conjunct unless
    overridden."""
    base = dict(ut=100.0, body="Mun", situation="LANDED", altitude=12.0,
                vertical_speed=0.0, horizontal_speed=0.02,
                landing_ap_enabled=0, landing_ap_status="")
    base.update(kw)
    return snap(**base)


class LandedSurfaceClassMarkTests(unittest.TestCase):
    """The SURFACE-CLASS MARK (todo B13-LANDER-NEVER-STATIONARY): the mission
    judges, from its own speed reads, which surface class Parsek's recorder must
    be reading at the commit, and stamps it into KSP.log so B13's logContract can
    cross-check the recorder against it. A sliding lander passes; a recorder
    whose class disagrees with the measured motion reds."""

    MARKED = replace(B13_PARAMS, landed_surface_class_mark=True)

    def _settle_state(self, params, window=()):
        base = mlib.b5_initial_state(params)
        fields = {**base.__dict__, "phase": mlib.B5_LANDED_SETTLE,
                  "phase_entry_ut": 0.0, "landed_stable_streak": 2,
                  "landed_speed_window": window}
        return base.__class__(**fields)

    @staticmethod
    def _window(speeds, start=200.0, step=0.5):
        return tuple((start + step * i, sp) for i, sp in enumerate(speeds))

    # --- pure helpers -----------------------------------------------------

    def test_surface_speed_is_the_magnitude_and_fails_to_nan(self):
        self.assertAlmostEqual(
            0.5, mlib.landed_surface_speed(_landed(horizontal_speed=0.3,
                                                   vertical_speed=-0.4)))
        self.assertTrue(math.isnan(mlib.landed_surface_speed(
            _landed(horizontal_speed=float("nan")))))
        self.assertTrue(math.isnan(mlib.landed_surface_speed(
            _landed(vertical_speed=float("nan")))))

    def test_the_window_keeps_six_seconds_and_ignores_a_timeless_sample(self):
        w = ()
        for i in range(20):
            w = mlib.landed_speed_window_push(w, 100.0 + 0.5 * i, 0.3)
        self.assertEqual(109.5, w[-1][0])
        self.assertEqual(109.5 - mlib.LANDED_SURFACE_CLASS_WINDOW_SECONDS, w[0][0])
        self.assertEqual(w, mlib.landed_speed_window_push(w, float("nan"), 0.3))

    def test_the_class_bands(self):
        cls = lambda speeds: mlib.landed_surface_class(self._window(speeds))[0]
        twelve = 12  # 11 steps of 0.5 s = a 5.5 s span, over the 5 s minimum
        self.assertEqual(mlib.LANDED_SURFACE_CLASS_STATIONARY, cls([0.0] * twelve))
        self.assertEqual(mlib.LANDED_SURFACE_CLASS_STATIONARY,
                         cls([mlib.LANDED_SURFACE_PARKED_MAX_MPS] * twelve))
        self.assertEqual(mlib.LANDED_SURFACE_CLASS_MOBILE, cls([0.6] * twelve))
        self.assertEqual(mlib.LANDED_SURFACE_CLASS_MOBILE,
                         cls([mlib.LANDED_SURFACE_SLIDING_MIN_MPS] * twelve))
        # Settling through the recorder's 0.1 m/s threshold: no judgement.
        self.assertEqual(mlib.LANDED_SURFACE_CLASS_EITHER, cls([0.1] * twelve))
        self.assertEqual(mlib.LANDED_SURFACE_CLASS_EITHER,
                         cls([0.6] * 11 + [0.04]))
        self.assertEqual(mlib.LANDED_SURFACE_CLASS_EITHER,
                         cls([0.0] * 11 + [0.06]))
        # A non-finite read, or a window shorter than the recorder's debounce
        # plus margin, cannot judge either.
        self.assertEqual(mlib.LANDED_SURFACE_CLASS_EITHER,
                         cls([0.6] * 11 + [float("nan")]))
        self.assertEqual(mlib.LANDED_SURFACE_CLASS_EITHER, cls([0.6] * 10))
        self.assertEqual((mlib.LANDED_SURFACE_CLASS_EITHER, None, None),
                         mlib.landed_surface_class(()))
        self.assertEqual((mlib.LANDED_SURFACE_CLASS_MOBILE, 0.55, 0.65),
                         mlib.landed_surface_class(self._window([0.65] + [0.55] * 11)))

    def test_the_window_outspans_the_recorder_debounce(self):
        # A class held for the whole window must have been CONFIRMED by the
        # recorder (EnvironmentHysteresis.SurfaceSpeedDebounceSeconds = 3.0).
        self.assertGreater(mlib.LANDED_SURFACE_CLASS_WINDOW_MIN_SPAN, 3.0)
        self.assertGreaterEqual(mlib.LANDED_SURFACE_CLASS_WINDOW_SECONDS,
                                mlib.LANDED_SURFACE_CLASS_WINDOW_MIN_SPAN)
        # Banded around the recorder's 0.1 m/s rule (EnvironmentDetector).
        self.assertLess(mlib.LANDED_SURFACE_PARKED_MAX_MPS, 0.1)
        self.assertGreater(mlib.LANDED_SURFACE_SLIDING_MIN_MPS, 0.1)

    # --- the machine ------------------------------------------------------

    def test_off_the_commit_frame_emits_exactly_the_commit(self):
        st = self._settle_state(B13_PARAMS)
        st2, acts = mlib.b5_decide(st, _landed(ut=130.0))
        self.assertEqual(mlib.B5_SURFACE_COMMIT, st2.phase)
        self.assertEqual([mlib.Action(mlib.ACTION_PARSEK_COMMIT_TREE)], acts)
        self.assertEqual((), st2.landed_speed_window)
        self.assertEqual("", st2.landed_surface_class)

    def test_a_sliding_lander_marks_surface_mobile_before_the_commit(self):
        # The B13 shape: creeping downhill at ~0.6 m/s, just under the 0.5 m/s
        # horizontal settle floor, with a steady vertical component.
        window = self._window([0.6] * 11, start=124.0)
        st = self._settle_state(self.MARKED, window)
        st2, acts = mlib.b5_decide(
            st, _landed(ut=129.5, horizontal_speed=0.45, vertical_speed=-0.3))
        self.assertEqual(mlib.B5_SURFACE_COMMIT, st2.phase)
        self.assertEqual(2, len(acts), acts)
        mark, commit = acts
        self.assertEqual(mlib.ACTION_PARSEK_SEAM_COMMAND, mark.kind)
        self.assertEqual("MissionMark", mark.seam_verb)
        self.assertEqual((("label", "b5-landed-expect-SurfaceMobile"),),
                         mark.seam_args)
        self.assertEqual(mlib.B5_TAG_SURFACE_CLASS_MARK, mark.seam_tag)
        self.assertEqual(mlib.ACTION_PARSEK_COMMIT_TREE, commit.kind)
        self.assertEqual(mlib.LANDED_SURFACE_CLASS_MOBILE, st2.landed_surface_class)

    def test_a_parked_lander_marks_surface_stationary(self):
        window = self._window([0.0] * 11, start=124.0)
        st = self._settle_state(self.MARKED, window)
        st2, acts = mlib.b5_decide(st, _landed(ut=129.5, horizontal_speed=0.0))
        self.assertEqual((("label", "b5-landed-expect-SurfaceStationary"),),
                         acts[0].seam_args)

    def test_the_window_fills_during_the_dwell(self):
        st = self._settle_state(self.MARKED)
        st = replace(st, landed_stable_streak=0)
        st2, acts = mlib.b5_decide(st, _landed(ut=10.0, horizontal_speed=0.3,
                                               vertical_speed=-0.4))
        self.assertEqual(mlib.B5_LANDED_SETTLE, st2.phase)
        self.assertEqual(((10.0, 0.5),), tuple(
            (u, round(sp, 6)) for u, sp in st2.landed_speed_window))

    def _committing(self, **snap_kw):
        st = replace(self._settle_state(self.MARKED),
                     phase=mlib.B5_SURFACE_COMMIT, phase_entry_ut=130.0,
                     phases_reached=(mlib.B5_LANDED_SETTLE, mlib.B5_SURFACE_COMMIT))
        return mlib.b5_decide(st, _landed(ut=131.0, seam_commit_result="OK",
                                          **snap_kw))[0]

    def test_surface_commit_carries_the_mark_verdict_for_its_own_tag_only(self):
        done = self._committing(seam_command_result="OK",
                                seam_command_tag=mlib.B5_TAG_SURFACE_CLASS_MARK)
        self.assertEqual(mlib.B5_SURFACE_COMMITTED, done.phase)
        self.assertEqual("OK", done.surface_class_mark_result)
        other = self._committing(seam_command_result="OK", seam_command_tag="x")
        self.assertEqual("", other.surface_class_mark_result)

    def test_the_mark_assertion_makes_a_missing_mark_a_mission_failure(self):
        def row(state):
            rows = mlib.evaluate_b5_assertions(
                [], state.params, phases_reached=tuple(state.phases_reached),
                min_target_altitude=None, state=state)
            return {r.name: r for r in rows}
        ok = self._committing(seam_command_result="OK",
                              seam_command_tag=mlib.B5_TAG_SURFACE_CLASS_MARK)
        self.assertTrue(row(ok)["surfaceClassMarked"].met)
        bad = self._committing(seam_command_result="TIMEOUT",
                               seam_command_tag=mlib.B5_TAG_SURFACE_CLASS_MARK)
        self.assertFalse(row(bad)["surfaceClassMarked"].met)
        unmarked = replace(ok, params=B13_PARAMS)
        self.assertNotIn("surfaceClassMarked", row(unmarked))

    # --- the B13 spec's agreement token ------------------------------------

    @classmethod
    def _contract(cls):
        path = os.path.join(HARNESS_ROOT, "scenarios", "B13-mun-landing.toml")
        with open(path, "rb") as fh:
            spec = tomllib.load(fh)
        assert spec["driver"]["missionParams"]["landedSurfaceClassMark"] is True
        pats = [p for p in spec["expectations"]["logContracts"]["required"]
                if "MISSIONMARK" in p]
        assert len(pats) == 1, pats
        return pats[0]

    @staticmethod
    def _log(*lines):
        return "".join("[LOG 00:00:00.000] [Parsek][INFO]" + l + "\r\n"
                       for l in lines)

    def _mark(self, cls):
        return ("[TestCommands] MISSIONMARK label=%s%s ut=23571.06"
                % (mlib.LANDED_SURFACE_CLASS_MARK_PREFIX, cls))

    def test_the_contract_accepts_agreement_and_reds_disagreement(self):
        pat = self._contract()
        touch = "[Environment] Environment transition: Approach -> %s at UT=23005.90 (debounce=3.0s)"
        settle = "[Environment] Environment transition: SurfaceMobile -> SurfaceStationary at UT=23100.00 (debounce=3.0s)"
        other = "[Recorder] TrackSection started: env=SurfaceMobile ref=Absolute"
        cases = [
            # (lines, matches)
            ((touch % "SurfaceMobile", other, self._mark("SurfaceMobile")), True),
            ((touch % "SurfaceMobile", settle, self._mark("SurfaceStationary")), True),
            ((touch % "SurfaceStationary", self._mark("SurfaceStationary")), True),
            ((touch % "SurfaceMobile", self._mark("either")), True),
            ((touch % "SurfaceStationary", self._mark("either")), True),
            # The recorder stuck on Mobile under a parked lander.
            ((touch % "SurfaceMobile", other, self._mark("SurfaceStationary")), False),
            # The recorder reading Stationary under a sliding lander.
            ((touch % "SurfaceMobile", settle, self._mark("SurfaceMobile")), False),
            ((touch % "SurfaceStationary", self._mark("SurfaceMobile")), False),
            # No mark at all.
            ((touch % "SurfaceMobile", other), False),
        ]
        for lines, want in cases:
            with self.subTest(lines=lines):
                self.assertEqual(want, re.search(pat, self._log(*lines)) is not None)

    def test_the_contract_names_the_mlib_label_and_the_csharp_line(self):
        pat = self._contract()
        self.assertIn("MISSIONMARK label=" + mlib.LANDED_SURFACE_CLASS_MARK_PREFIX, pat)
        self.assertIn(mlib.LANDED_SURFACE_CLASS_EITHER, pat)
        # The MISSIONMARK literal is TestCommandMissionMark.FormatMarkMessage's.
        cs = os.path.join(os.path.dirname(HARNESS_ROOT), "Source", "Parsek",
                          "TestCommands", "TestCommandMissionMark.cs")
        with open(cs, encoding="utf-8") as fh:
            self.assertIn('"MISSIONMARK label="', fh.read())


class LandingDefaultsPreserveOrbitAndFlybyTests(unittest.TestCase):
    """THE REGRESSION THIS WHOLE LANE MUST NOT CAUSE: with landingEnabled off,
    the LIVE-PROVEN flyby (B5/B6/B7) and orbit (B11/B12) machines must behave
    exactly as before. Every place the landing change touched SHARED code is
    pinned here, one cell per touch point, so a leak is named rather than
    discovered on a re-flight."""

    def test_landing_params_default_off(self):
        p = mlib.b5_params_from_dict({})
        self.assertFalse(p.landing_enabled)
        self.assertFalse(p.landing_deploy_chutes)
        self.assertFalse(p.landing_rcs_adjustment)
        self.assertTrue(p.landing_deploy_gears)

    def test_park_exit_still_commits_in_orbit_when_landing_off(self):
        """TOUCH POINT 1 (the PARK fork). B11/B12's PARK -> ORBIT-COMMIT
        handoff, with its single CommitTree action, is unchanged."""
        state = _b11_state(mlib.B5_PARK)
        for _ in range(B11_PARAMS.park_debounce):
            state, _ = mlib.b5_decide(state, _parked(ut=10.0))
        state, actions = mlib.b5_decide(
            state, _parked(ut=B11_PARAMS.park_dwell + 1.0))
        self.assertEqual(state.phase, mlib.B5_ORBIT_COMMIT)
        self.assertEqual([a.kind for a in actions],
                         [mlib.ACTION_PARSEK_COMMIT_TREE])
        self.assertNotIn(mlib.B5_DESCENT, state.phases_reached)

    def test_vessel_lost_reason_is_byte_identical_outside_the_landing_tail(self):
        """TOUCH POINT 2 (the named landing loss reason). The generic
        vessel-lost wording every other mission produces must not move."""
        for params, helper in ((B5_PARAMS, _b5_state), (B11_PARAMS, _b11_state)):
            for phase in (mlib.B5_TARGET_FLYBY, mlib.B5_CAPTURE_BURN,
                          mlib.B5_PARK):
                state = helper(phase)
                state, _ = mlib.b5_decide(state, snap(ut=5.0, vessel_lost=True))
                self.assertEqual(
                    state.loss_reason,
                    "vessel-lost (unreadable after repeated telemetry failures)",
                    "%s/%s" % (params.target_body, phase))
                self.assertNotIn("landing-vessel-lost", state.loss_reason)

    def test_frozen_detector_still_trips_in_every_non_landing_phase(self):
        """TOUCH POINT 3 (the frozen-telemetry exemption). The exemption covers
        ONLY the landed dwell; a stale vessel in any inherited phase must still
        be caught."""
        for phase in (mlib.B5_TARGET_FLYBY, mlib.B5_CAPTURE_BURN, mlib.B5_PARK,
                      mlib.B5_ORBIT_COMMIT, mlib.B5_DESCENT):
            state = _b13_state(phase)
            # Periapsis is ABOVE the surface: a sub-surface one would hand the
            # frame to the impact-certain terminal instead, which is a different
            # (also correct) give-up and would not exercise this detector.
            frozen = dict(altitude=1000.0, vertical_speed=-1.0,
                          apoapsis=5000.0, periapsis=900.0, body="Mun",
                          situation="SUB_ORBITAL")
            for i in range(B13_PARAMS.frozen_sample_limit + 2):
                state, _ = mlib.b5_decide(state, snap(ut=float(i), **frozen))
                if state.done:
                    break
            self.assertTrue(state.done, phase)
            self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL, phase)
            self.assertIn("telemetry frozen", state.loss_reason, phase)

    def test_flyby_and_orbit_assertion_rows_are_unchanged(self):
        """TOUCH POINT 4 (the evaluator fork). Four rows for a flyby, six for an
        orbit mission -- the landing rows appear ONLY with landingEnabled."""
        flyby = mlib.evaluate_b5_assertions(
            [], B5_PARAMS,
            phases_reached=(mlib.B5_ORBIT, mlib.B5_TARGET_FLYBY, mlib.B5_RETURN),
            min_target_altitude=60000.0, state=_b5_state(mlib.B5_RETURN))
        self.assertEqual([o.name for o in flyby],
                         ["reachedOrbit", "reachedTargetSoi",
                          "flybyPeriapsisFloor", "returnedToHome"])
        orbit = mlib.evaluate_b5_assertions(
            [], B11_PARAMS,
            phases_reached=(mlib.B5_ORBIT, mlib.B5_TARGET_FLYBY, mlib.B5_PARK,
                            mlib.B5_ORBIT_COMMIT, mlib.B5_ORBIT_COMMITTED),
            min_target_altitude=60000.0,
            state=_b11_state(mlib.B5_ORBIT_COMMITTED))
        self.assertEqual([o.name for o in orbit],
                         ["reachedOrbit", "reachedTargetSoi",
                          "flybyPeriapsisFloor", "capturedInTargetOrbit",
                          "parkedStable", "treeCommitted"])

    def test_orbit_phase_budget_table_is_unchanged(self):
        """TOUCH POINT 5 (the budget table). ORBIT-COMMIT still reads
        commitTimeoutSeconds and the landing phases are untimed for B11."""
        self.assertEqual(mlib._b5_phase_budget(B11_PARAMS, mlib.B5_ORBIT_COMMIT),
                         B11_PARAMS.commit_timeout)
        self.assertEqual(mlib._b5_phase_budget(B11_PARAMS, mlib.B5_DESCENT),
                         B11_PARAMS.descent_timeout)

    def test_compact_snapshot_line_unchanged_when_the_channel_is_unread(self):
        """TOUCH POINT 6 (the ring-buffer line). landAP= / hspd= are appended
        ONLY when their opt-in channel was read, so every pre-landing mission's
        event-window dump is byte-identical."""
        line = mlib.format_snapshot_compact(snap(ut=1.0, body="Mun"))
        self.assertNotIn("landAP=", line)
        self.assertNotIn("hspd=", line)
        opted = mlib.format_snapshot_compact(
            snap(ut=1.0, body="Mun", landing_ap_enabled=0, horizontal_speed=3.0))
        self.assertIn(" landAP=0", opted)
        self.assertIn(" hspd=3.000", opted)

    def test_landing_phases_are_unreachable_without_the_flag(self):
        """The tuple is the vocabulary; the FLAG is the gate. Nothing outside
        the PARK fork can enter the landing tail."""
        # Repeated ut on the debounce frames (the B5ParkTests pattern): a
        # settled park reports bit-identical orbit fields, so ADVANCING ut on
        # every frame would trip the frozen-telemetry detector instead of
        # reaching the dwell.
        state = _b11_state(mlib.B5_PARK)
        for _ in range(B11_PARAMS.park_debounce):
            state, _ = mlib.b5_decide(state, _parked(ut=10.0))
        state, _ = mlib.b5_decide(
            state, _parked(ut=B11_PARAMS.park_dwell + 1.0))
        self.assertEqual(state.phase, mlib.B5_ORBIT_COMMIT)
        for landing_phase in (mlib.B5_DESCENT, mlib.B5_LANDED_SETTLE,
                              mlib.B5_SURFACE_COMMIT, mlib.B5_SURFACE_COMMITTED):
            self.assertNotIn(landing_phase, state.phases_reached)


class LandingAutopilotClassifierTests(unittest.TestCase):
    """classify_landing_autopilot: the COMMANDED-vs-OBSERVED core. Guards the
    exact defect family that produced the CAPTURE-BURN executor bug, B1's chute
    latch and EVA-4's ladder release."""

    def test_observed_enabled_is_running(self):
        self.assertEqual(
            mlib.classify_landing_autopilot(1, 0, 0, touched_down=False),
            (mlib.LANDING_AP_RUNNING, 0))

    def test_unread_channel_grants_no_verdict(self):
        """-1 is UNREAD: it never proves the module alive AND never proves it
        dead, so it must not arm the fast-fail."""
        self.assertEqual(
            mlib.classify_landing_autopilot(-1, 2, 0, touched_down=False),
            (mlib.LANDING_AP_UNKNOWN, 0))

    def test_touchdown_reads_as_success_for_an_out_of_order_caller(self):
        """MechJeb's FinalDescent calls StopLanding on the landed frame, so an
        OBSERVED False after touchdown is the module reporting success.

        THIS CELL IS THE BACKSTOP, NOT THE LIVE GUARANTEE. `b5_decide` tests
        touchdown FIRST and leaves DESCENT, so the live path only ever passes
        touched_down=False and this branch never executes in flight; the live
        ordering is pinned by
        LandingDescentTests.test_a_landed_frame_exits_whatever_the_autopilot_reads.
        What is covered here is the pure function staying correct for a caller
        that does NOT own that ordering."""
        self.assertEqual(
            mlib.classify_landing_autopilot(
                0, mlib.LANDING_AP_DISABLED_DEBOUNCE_FRAMES, 0,
                touched_down=True),
            (mlib.LANDING_AP_RUNNING, 0))
        # Even past the re-issue budget, where the next verdict would be DEAD.
        self.assertEqual(
            mlib.classify_landing_autopilot(
                0, mlib.LANDING_AP_DISABLED_DEBOUNCE_FRAMES - 1,
                mlib.MAX_LANDING_AP_REISSUES, touched_down=True),
            (mlib.LANDING_AP_RUNNING, 0))

    def test_debounced_down_reissues_then_fast_fails(self):
        streak = 0
        for _ in range(mlib.LANDING_AP_DISABLED_DEBOUNCE_FRAMES - 1):
            verdict, streak = mlib.classify_landing_autopilot(
                0, streak, 0, touched_down=False)
            self.assertEqual(verdict, mlib.LANDING_AP_RUNNING)
        verdict, streak = mlib.classify_landing_autopilot(
            0, streak, 0, touched_down=False)
        self.assertEqual(verdict, mlib.LANDING_AP_REISSUE)
        verdict, streak = mlib.classify_landing_autopilot(
            0, mlib.LANDING_AP_DISABLED_DEBOUNCE_FRAMES - 1,
            mlib.MAX_LANDING_AP_REISSUES, touched_down=False)
        self.assertEqual(verdict, mlib.LANDING_AP_DEAD)

    def test_dead_streak_is_capped_at_the_debounce_depth(self):
        """An uncapped streak past the re-issue budget emits one Info gate line
        plus a 21-line window dump per frame (the parkStableStreak lesson)."""
        _, streak = mlib.classify_landing_autopilot(
            0, 900, mlib.MAX_LANDING_AP_REISSUES, touched_down=False)
        self.assertEqual(streak, mlib.LANDING_AP_DISABLED_DEBOUNCE_FRAMES)


class LandingProgressVerdictTests(unittest.TestCase):
    """landing_progress_verdict: the SECOND, independent liveness channel. An
    autopilot holding a useless attitude reads ENABLED forever, so the observed
    channel alone cannot bound it."""

    W = 900.0
    D = 500.0

    def test_window_not_elapsed_decides_nothing(self):
        self.assertEqual(
            mlib.landing_progress_verdict(90_000.0, 100_000.0, 100.0,
                                          self.W, self.D),
            mlib.LANDING_PROGRESS_PENDING)

    def test_delivered_drop_is_progress(self):
        self.assertEqual(
            mlib.landing_progress_verdict(90_000.0, 100_000.0, 901.0,
                                          self.W, self.D),
            mlib.LANDING_PROGRESS_OK)

    def test_flat_altitude_over_a_full_window_is_named(self):
        self.assertEqual(
            mlib.landing_progress_verdict(99_900.0, 100_000.0, 901.0,
                                          self.W, self.D),
            mlib.LANDING_STALL_FLAT)

    def test_rising_altitude_is_a_stall_not_progress(self):
        self.assertEqual(
            mlib.landing_progress_verdict(110_000.0, 100_000.0, 901.0,
                                          self.W, self.D),
            mlib.LANDING_STALL_FLAT)

    def test_non_finite_altitude_fails_closed_with_its_own_name(self):
        """FAIL CLOSED: an unreadable altitude is NOT evidence of descent, so it
        must never buy the descent another window. It gets a DISTINCT name
        because the operator response is 'fix the channel', not 'fix the
        trajectory'."""
        for alt, ref in ((float("nan"), 100_000.0),
                         (90_000.0, float("nan")),
                         (90_000.0, None)):
            self.assertEqual(
                mlib.landing_progress_verdict(alt, ref, 901.0, self.W, self.D),
                mlib.LANDING_STALL_BLIND, (alt, ref))

    def test_unreadable_clock_is_pending_not_a_stall(self):
        """A NaN elapsed cannot prove a window ran out; the descent budget owns
        that case."""
        self.assertEqual(
            mlib.landing_progress_verdict(90_000.0, 100_000.0, float("nan"),
                                          self.W, self.D),
            mlib.LANDING_PROGRESS_PENDING)

    # --- The near-ground band, DISARMED (review round 2, 2026-07-26) ---------

    def test_an_anchor_below_min_drop_disarms_the_window(self):
        """THE UNSATISFIABLE-WINDOW CASE. Below `min_drop` metres AGL there is
        not `min_drop` left to shed, so the window cannot be met by any craft
        that is above the surface. Nothing it reports there carries information,
        so it is DISARMED and `descentTimeoutSeconds` owns the phase."""
        self.assertEqual(
            mlib.landing_progress_verdict(150.0, 450.0, 901.0, self.W, self.D,
                                          -0.4),
            mlib.LANDING_PROGRESS_UNSATISFIABLE)

    def test_the_band_is_disarmed_WHATEVER_the_vertical_speed_reads(self):
        """THE CORRECTION THE FLIGHT DATA FORCED. The first cut covered this
        band with the vertical-speed channel, which requires vspd < 0. B14
        flight 1's Minmus final descent has 23 frames reading vspd >= 0 (peak
        +1.305 m/s, runs of up to five), so a rescue conditioned on a negative
        reading is ABSENT exactly when the hop happens. The band must not depend
        on that channel at all."""
        for vspd in (-25.0, -0.4, 0.0, 0.146, 1.305, float("nan"),
                     float("inf")):
            self.assertEqual(
                mlib.landing_progress_verdict(150.0, 450.0, 901.0, self.W,
                                              self.D, vspd),
                mlib.LANDING_PROGRESS_UNSATISFIABLE, vspd)

    def test_a_delivered_drop_still_wins_over_the_band(self):
        """ORDERING PIN, deliberately contrived: the OK test runs BEFORE the
        band test, so a window that DID deliver its drop is never re-labelled as
        disarmed. Only reachable with a below-datum altitude, which is why no
        flight will ever produce it -- the cell exists to stop a future reorder
        from silently turning a delivered drop into a hold."""
        self.assertEqual(
            mlib.landing_progress_verdict(-60.0, 450.0, 901.0, self.W, self.D,
                                          -0.4),
            mlib.LANDING_PROGRESS_OK)

    # --- The vertical-speed channel, ABOVE the band --------------------------

    def test_descending_under_the_drop_from_a_high_anchor_is_not_a_stall(self):
        """What the vertical-speed channel actually is: CORROBORATION above the
        band. The anchor is high enough that the drop was possible, the window
        under-delivered anyway, and the craft's own channel says it is
        descending -- so the give-up is withheld and the operator gets the
        'these knobs are mis-sized for this body' counter instead."""
        self.assertEqual(
            mlib.landing_progress_verdict(99_900.0, 100_000.0, 901.0, self.W,
                                          self.D, -0.4),
            mlib.LANDING_PROGRESS_VSPEED)

    def test_a_genuinely_static_craft_still_flakes(self):
        """Neither hold may disarm the watchdog ABOVE the band: zero and
        POSITIVE vertical speeds are not descents, so the FLAT verdict still
        comes back (and b5_decide then debounces it)."""
        for vspd in (0.0, 0.5, 12.0):
            self.assertEqual(
                mlib.landing_progress_verdict(99_900.0, 100_000.0, 901.0,
                                              self.W, self.D, vspd),
                mlib.LANDING_STALL_FLAT, vspd)

    def test_non_finite_vertical_speed_falls_back_to_the_altitude_evidence(self):
        """An UNREAD vertical speed grants nothing (the -1 / NaN sentinel
        discipline): the altitude evidence alone decides, exactly as before."""
        for vspd in (float("nan"), float("inf"), float("-inf")):
            self.assertEqual(
                mlib.landing_progress_verdict(99_900.0, 100_000.0, 901.0,
                                              self.W, self.D, vspd),
                mlib.LANDING_STALL_FLAT, vspd)
        # ... and a delivered drop is still OK regardless of the channel.
        self.assertEqual(
            mlib.landing_progress_verdict(90_000.0, 100_000.0, 901.0,
                                          self.W, self.D, float("nan")),
            mlib.LANDING_PROGRESS_OK)

    def test_the_default_vertical_speed_preserves_the_original_behaviour(self):
        """The parameter is trailing-defaulted, so every pre-existing caller and
        cell keeps the altitude-only contract: leaving it out reads exactly as an
        unreadable channel does."""
        for alt in (99_900.0, 90_000.0, 110_000.0):
            self.assertEqual(
                mlib.landing_progress_verdict(alt, 100_000.0, 901.0,
                                              self.W, self.D),
                mlib.landing_progress_verdict(alt, 100_000.0, 901.0,
                                              self.W, self.D, float("nan")), alt)

    def test_blind_beats_both_holds(self):
        """An unreadable ALTITUDE is a CHANNEL fault and keeps its own name even
        while the craft is measurably descending: the operator response is 'fix
        the channel', and a descending craft on a dark altitude channel is still
        a dark altitude channel. It also beats the near-ground band, because an
        anchor that cannot be read cannot be tested against the band."""
        for alt, ref in ((float("nan"), 100_000.0),
                         (90_000.0, float("nan")),
                         (90_000.0, None),
                         (float("nan"), 450.0),
                         (150.0, None)):
            self.assertEqual(
                mlib.landing_progress_verdict(alt, ref, 901.0, self.W, self.D,
                                              -25.0),
                mlib.LANDING_STALL_BLIND, (alt, ref))


class LandedStableGateTests(unittest.TestCase):
    """landed_stable: every conjunct fails CLOSED, and the HORIZONTAL one is
    why the lane pays for an extra telemetry read."""

    def test_settled_landing_passes(self):
        self.assertTrue(mlib.landed_stable(B13_PARAMS, _landed()))

    def test_wrong_body_fails(self):
        self.assertFalse(mlib.landed_stable(B13_PARAMS, _landed(body="Kerbin")))

    def test_airborne_situation_fails(self):
        self.assertFalse(mlib.landed_stable(B13_PARAMS,
                                            _landed(situation="FLYING")))

    def test_splashed_is_accepted_because_it_is_in_the_param(self):
        self.assertTrue(mlib.landed_stable(B13_PARAMS,
                                           _landed(situation="SPLASHED")))

    def test_sliding_lander_fails_on_the_horizontal_conjunct(self):
        """THE reason the horizontal read exists: a lander on a slope reads
        situation=LANDED with a vertical speed of ~0 while still moving."""
        self.assertFalse(mlib.landed_stable(B13_PARAMS,
                                            _landed(horizontal_speed=4.0)))

    def test_unread_horizontal_speed_fails_closed(self):
        self.assertFalse(mlib.landed_stable(
            B13_PARAMS, _landed(horizontal_speed=float("nan"))))

    def test_unread_vertical_speed_fails_closed(self):
        self.assertFalse(mlib.landed_stable(
            B13_PARAMS, _landed(vertical_speed=float("nan"))))

    def test_bouncing_lander_fails_on_the_vertical_conjunct(self):
        self.assertFalse(mlib.landed_stable(B13_PARAMS,
                                            _landed(vertical_speed=-3.0)))


# The five MEASURED consecutive climbing frames from B14 flight 1's Minmus
# FinalDescent, read off
# harness/results/2026-07-25_1543_B14-minmus-landing_mission.stdout.log
# (the longest such run in the flight's 1,330 DESCENT frames). (ut, alt, vspd).
B14_MEASURED_HOP_FRAMES = (
    (278_489.7, 92.711, +0.146),
    (278_490.7, 93.110, +0.603),
    (278_491.8, 93.984, +1.057),
    (278_492.8, 95.266, +1.305),
    (278_493.8, 96.370, +0.697),
)


class LandingStallDebounceDepthTests(unittest.TestCase):
    """THE DEPTH ITSELF, pinned against measured flight data (review round 2,
    2026-07-26).

    A debounce whose cells only ever loop `range(DEPTH)` proves the counter
    exists and says NOTHING about whether the number is big enough - it stays
    green at depth 1, which is the bug the debounce was added to fix. These
    cells fix the number instead: a HEALTHY MechJeb final descent was MEASURED
    producing five consecutive non-descending frames, so the depth must exceed
    five or the give-up can still fire on a good landing."""

    def test_the_depth_clears_the_measured_healthy_run(self):
        self.assertGreater(
            mlib.LANDING_STALL_DEBOUNCE_FRAMES, len(B14_MEASURED_HOP_FRAMES),
            "LANDING_STALL_DEBOUNCE_FRAMES must exceed the LONGEST MEASURED run "
            "of non-descending frames on a HEALTHY landing (%d, B14 flight 1 ut "
            "278,489.7-278,493.8), or `landing-no-progress` can still fire on a "
            "good descent" % (len(B14_MEASURED_HOP_FRAMES),))

    def test_the_measured_hop_does_not_flake_above_the_disarm_band(self):
        """THE REGIME THE BAND DISARM DOES NOT COVER: an anchor just above
        min_drop, so the window is armed, while the craft hops near the ground.
        Replays the five MEASURED frames verbatim and requires the machine to
        survive them. Reds at any depth <= 5."""
        # 550 m anchor against this fixture's 500 m min_drop: ABOVE the band
        # (so the window is ARMED), and 550 - 96 is under the 500 m drop (so no
        # re-anchor rescues it either). That narrow strip - min_drop <= ref <
        # min_drop + alt - is exactly the geometry the band disarm cannot cover,
        # and the only thing standing in it is the debounce.
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=550.0,
                           landing_alt_ref_ut=0.0)
        base = B14_MEASURED_HOP_FRAMES[0][0]
        for ut, alt, vspd in B14_MEASURED_HOP_FRAMES:
            snapshot = _descending(
                ut=B13_PARAMS.landing_progress_window + (ut - base) + 1.0,
                altitude=alt, vertical_speed=vspd)
            state, _ = mlib.b5_decide(state, snapshot)
            self.assertFalse(
                state.done,
                "flaked a MEASURED healthy hop frame: ut=%s alt=%s vspd=%s"
                % (ut, alt, vspd))
        # The frames DID register as proof-of-no-progress - the cell is not
        # green because the verdict path was never reached.
        self.assertEqual(state.landing_stall_streak,
                         len(B14_MEASURED_HOP_FRAMES))

    def test_the_debounce_is_not_a_free_pass_for_a_real_stall(self):
        """The depth is a delay, not an exemption: keep feeding proof and the
        NAMED give-up still arrives."""
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=550.0,
                           landing_alt_ref_ut=0.0)
        ut = B13_PARAMS.landing_progress_window
        for i in range(mlib.LANDING_STALL_DEBOUNCE_FRAMES):
            ut += 1.0
            state, _ = mlib.b5_decide(
                state, _descending(ut=ut, altitude=96.37 + 0.01 * i,
                                   vertical_speed=0.0))
        self.assertTrue(state.done)
        self.assertIn(mlib.LANDING_GIVEUP_NO_PROGRESS, state.flake_reason)


class LandingParkHandoffTests(unittest.TestCase):
    """PARK -> DESCENT: the ONLY door into the landing tail, and the vehicle
    configuration handed to MechJeb on the way through."""

    def test_park_dwell_hands_off_to_descent_not_to_the_orbit_commit(self):
        state = _b13_state(mlib.B5_PARK)
        for _ in range(B13_PARAMS.park_debounce):
            state, _ = mlib.b5_decide(state, _parked(ut=10.0))
        self.assertEqual(state.phase, mlib.B5_PARK)
        state, actions = mlib.b5_decide(
            state, _parked(ut=B13_PARAMS.park_dwell + 1.0))
        self.assertEqual(state.phase, mlib.B5_DESCENT)
        self.assertNotIn(mlib.B5_ORBIT_COMMIT, state.phases_reached)
        self.assertTrue(state.park_ever_stable)
        self.assertTrue(state.landing_engaged)
        self.assertEqual([a.kind for a in actions],
                         [mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES,
                          mlib.ACTION_MJ_LAND_UNTARGETED])
        # The configuration the runner writes and reads back, in order.
        self.assertEqual(actions[1].landing_config,
                         (0.5, True, False, False))

    def test_no_progress_window_is_anchored_at_the_park_altitude(self):
        state = _b13_state(mlib.B5_PARK)
        for _ in range(B13_PARAMS.park_debounce):
            state, _ = mlib.b5_decide(state, _parked(ut=10.0))
        state, _ = mlib.b5_decide(
            state, _parked(ut=B13_PARAMS.park_dwell + 1.0, altitude=141_000.0))
        self.assertEqual(state.landing_alt_ref, 141_000.0)
        self.assertEqual(state.landing_alt_ref_ut, B13_PARAMS.park_dwell + 1.0)

    def test_chutes_are_never_armed_for_an_airless_body(self):
        """Mun and Minmus are AIRLESS. A parachute cannot deploy there, so
        arming one would be an untrue statement about the vehicle
        configuration. Guards a default flipping back to MechJeb's own True."""
        cfg = mlib._b5_landing_config(B13_PARAMS)
        self.assertFalse(cfg[2])
        self.assertFalse(mlib.b5_params_from_dict(
            {"landingEnabled": True,
             "captureEnabled": True}).landing_deploy_chutes)


class LandingDescentTests(unittest.TestCase):
    """DESCENT: the touchdown exit, the four named give-ups, and the deliberate
    absence of any warp / attitude action."""

    def test_touchdown_is_observed_and_exits_first(self):
        """The exit is evaluated BEFORE the autopilot supervisor, because
        MechJeb disables its own module on the landed frame."""
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=100_000.0,
                           landing_alt_ref_ut=0.0)
        state, actions = mlib.b5_decide(state, _landed(ut=50.0))
        self.assertEqual(state.phase, mlib.B5_LANDED_SETTLE)
        self.assertEqual([a.kind for a in actions],
                         [mlib.ACTION_SET_RAILS_WARP, mlib.ACTION_CUT_THROTTLE,
                          mlib.ACTION_MJ_STOP_LANDING, mlib.ACTION_SET_SAS])
        # The touchdown reading is FROZEN as the assertion's carried evidence.
        self.assertEqual(state.landed_body, "Mun")
        self.assertEqual(state.landed_situation, "LANDED")
        self.assertEqual(state.landed_horizontal_speed, 0.02)

    def test_descent_emits_no_warp_or_attitude_actions(self):
        """MechJeb's landing states own BOTH. A second writer on either is the
        cancel/re-arm thrash class that cost B12 flight 2 its wall budget."""
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=100_000.0,
                           landing_alt_ref_ut=0.0)
        state, actions = mlib.b5_decide(
            state, _descending(ut=30.0, warp_mode=mlib.WARP_RAILS,
                               warp_rate=100.0))
        self.assertEqual(actions, [])
        self.assertEqual(state.phase, mlib.B5_DESCENT)

    def test_observed_dead_autopilot_reissues_then_names_itself(self):
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=100_000.0,
                           landing_alt_ref_ut=0.0)
        emitted = []
        for i in range(1, 30):
            state, actions = mlib.b5_decide(
                state, _descending(ut=float(i), landing_ap_enabled=0,
                                   altitude=100_000.0, vertical_speed=0.0))
            emitted.extend(a.kind for a in actions)
            if state.done:
                break
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn(mlib.LANDING_GIVEUP_AP_NOT_ENABLED, state.flake_reason)
        self.assertIn("COMMANDED and never OBSERVED", state.flake_reason)
        # Bounded re-issues, then the fast-fail; never an unbounded loop.
        self.assertEqual(emitted.count(mlib.ACTION_MJ_LAND_UNTARGETED),
                         mlib.MAX_LANDING_AP_REISSUES)
        self.assertEqual(state.landing_ap_reissues,
                         mlib.MAX_LANDING_AP_REISSUES)

    def test_a_landed_frame_exits_whatever_the_autopilot_reads(self):
        """THE LIVE GUARANTEE the classifier's touchdown carve-out only
        BACKSTOPS. `classify_landing_autopilot` is called with a hardcoded
        touched_down=False, so nothing inside it can save a perfect landing --
        the ordering of these two blocks in b5_decide is what does, and the
        ordering is what a future edit could silently break.

        Seeded ONE frame short of DEAD (debounce all but spent, re-issue budget
        exhausted) so that if the supervisor ran first, this exact frame would
        fast-fail `landing-autopilot-not-enabled` on a craft that had just
        landed. Every reading of the channel must exit instead, including the 0
        that MechJeb itself writes on the touchdown frame."""
        seed_streak = mlib.LANDING_AP_DISABLED_DEBOUNCE_FRAMES - 1
        # The seed is honest: fed to the supervisor, this state + a 0 reading
        # IS the fast-fail. Without this line the cell could pass against a
        # state that was never one frame from DEAD in the first place.
        self.assertEqual(
            mlib.classify_landing_autopilot(
                0, seed_streak, mlib.MAX_LANDING_AP_REISSUES,
                touched_down=False)[0],
            mlib.LANDING_AP_DEAD)
        for ap_enabled in (-1, 0, 1):
            state = _b13_state(
                mlib.B5_DESCENT, landing_alt_ref=100_000.0,
                landing_alt_ref_ut=0.0, landing_engaged=True,
                landing_ap_down_streak=seed_streak,
                landing_ap_reissues=mlib.MAX_LANDING_AP_REISSUES)
            state, _ = mlib.b5_decide(
                state, _landed(ut=50.0, landing_ap_enabled=ap_enabled))
            self.assertEqual(state.phase, mlib.B5_LANDED_SETTLE, ap_enabled)
            self.assertFalse(state.done, ap_enabled)
            self.assertIsNone(state.flake_reason, ap_enabled)

    def test_a_reissue_reanchors_the_no_progress_window(self):
        """A fresh attempt must earn a FULL no-progress window rather than
        inheriting the dead one's clock (the capture-executor re-issue
        discipline). Without the re-anchor a re-issue landing late in a window
        that the dead autopilot had already spent would be judged on the DEAD
        module's lack of progress and flake `landing-no-progress` before the
        recovered descent had a chance to shed anything."""
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=100_000.0,
                           landing_alt_ref_ut=0.0, landing_engaged=True)
        # One frame short of the debounce: the window clock is nearly spent and
        # the anchor is still the stale one.
        for i in range(1, mlib.LANDING_AP_DISABLED_DEBOUNCE_FRAMES):
            state, actions = mlib.b5_decide(
                state, _descending(ut=B13_PARAMS.landing_progress_window - 10.0,
                                   landing_ap_enabled=0, altitude=99_950.0))
            self.assertEqual(actions, [])
            self.assertEqual(state.landing_alt_ref, 100_000.0)
            self.assertEqual(state.landing_alt_ref_ut, 0.0)
        # The re-issue frame: the engage goes out AND the window re-anchors on
        # THIS frame's reading.
        reissue_ut = B13_PARAMS.landing_progress_window - 5.0
        state, actions = mlib.b5_decide(
            state, _descending(ut=reissue_ut, landing_ap_enabled=0,
                               altitude=99_900.0))
        self.assertEqual([a.kind for a in actions],
                         [mlib.ACTION_MJ_LAND_UNTARGETED])
        self.assertEqual(state.landing_ap_reissues, 1)
        self.assertEqual(state.landing_alt_ref, 99_900.0)
        self.assertEqual(state.landing_alt_ref_ut, reissue_ut)
        # ... so the frame that WOULD have closed the stale window decides
        # nothing: the re-anchored one has barely started.
        state, _ = mlib.b5_decide(
            state, _descending(ut=reissue_ut + 20.0, landing_ap_enabled=1,
                               altitude=99_880.0, vertical_speed=-2.0))
        self.assertFalse(state.done)

    def test_a_reissue_that_cannot_read_the_frame_keeps_the_old_anchor(self):
        """FAIL CLOSED on the re-anchor itself: a re-issue frame with an
        unreadable altitude or UT must KEEP the previous anchor rather than
        write None/NaN into it, or the named `altitude-unreadable` give-up
        would be disarmed by the very recovery that is meant to be watched."""
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=100_000.0,
                           landing_alt_ref_ut=0.0, landing_engaged=True)
        for _ in range(mlib.LANDING_AP_DISABLED_DEBOUNCE_FRAMES - 1):
            state, _ = mlib.b5_decide(
                state, _descending(ut=10.0, landing_ap_enabled=0))
        state, actions = mlib.b5_decide(
            state, _descending(ut=float("nan"), landing_ap_enabled=0,
                               altitude=float("nan")))
        self.assertEqual([a.kind for a in actions],
                         [mlib.ACTION_MJ_LAND_UNTARGETED])
        self.assertEqual(state.landing_alt_ref, 100_000.0)
        self.assertEqual(state.landing_alt_ref_ut, 0.0)

    def test_unread_autopilot_channel_never_fires_the_fast_fail(self):
        """A run that forgot read_landing must NOT be fast-failed by the
        supervisor -- the altitude watchdog and the budget own it instead."""
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=100_000.0,
                           landing_alt_ref_ut=0.0)
        for i in range(1, 20):
            state, actions = mlib.b5_decide(
                state, _descending(ut=float(i), landing_ap_enabled=-1,
                                   altitude=100_000.0 - 100.0 * i))
            self.assertEqual(actions, [])
        self.assertFalse(state.done)
        self.assertEqual(state.landing_ap_reissues, 0)

    def _stall_frames(self, state, snapshot_factory):
        """Feed frames until the give-up fires, asserting it does NOT fire early.
        Returns the terminal state. Fails if the depth is never reached."""
        for i in range(1, mlib.LANDING_STALL_DEBOUNCE_FRAMES + 1):
            state, _ = mlib.b5_decide(state, snapshot_factory(i))
            self.assertEqual(state.landing_stall_streak, i, "frame %d" % i)
            if i < mlib.LANDING_STALL_DEBOUNCE_FRAMES:
                self.assertFalse(state.done,
                                 "flaked on frame %d of %d"
                                 % (i, mlib.LANDING_STALL_DEBOUNCE_FRAMES))
        self.assertTrue(state.done)
        return state

    def test_stalled_altitude_names_landing_no_progress(self):
        """DEBOUNCED (review round 2, 2026-07-26): the give-up used to fire on
        the FIRST frame past the window, alone among this machine's liveness
        gates. It now needs LANDING_STALL_DEBOUNCE_FRAMES consecutive frames of
        proof, and this cell fails if that depth is ever cut."""
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=100_000.0,
                           landing_alt_ref_ut=0.0)
        state = self._stall_frames(
            state,
            lambda i: _descending(
                ut=B13_PARAMS.landing_progress_window + float(i),
                altitude=99_900.0, vertical_speed=0.0))
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn(mlib.LANDING_GIVEUP_NO_PROGRESS, state.flake_reason)
        self.assertIn(mlib.LANDING_STALL_FLAT, state.flake_reason)
        # The give-up CARRIES its own debounce depth, so a log reader never has
        # to guess whether one frame or five produced it.
        self.assertIn("on %d consecutive frames"
                      % mlib.LANDING_STALL_DEBOUNCE_FRAMES, state.flake_reason)

    def test_one_recovered_frame_resets_the_give_up_countdown(self):
        """THE POINT OF A DEBOUNCE. MechJeb's final descent hops: B14 flight 1
        read vspd >= 0 on 23 frames in runs of up to five. A run that stops
        short of the depth must cost NOTHING, so the next window starts the
        count from zero rather than inheriting it."""
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=100_000.0,
                           landing_alt_ref_ut=0.0)
        w = B13_PARAMS.landing_progress_window
        for i in range(1, mlib.LANDING_STALL_DEBOUNCE_FRAMES):
            state, _ = mlib.b5_decide(
                state, _descending(ut=w + float(i), altitude=99_900.0,
                                   vertical_speed=0.0))
        self.assertEqual(state.landing_stall_streak,
                         mlib.LANDING_STALL_DEBOUNCE_FRAMES - 1)
        self.assertFalse(state.done)
        # One frame that DELIVERS the drop: the window re-anchors and the
        # countdown resets.
        state, _ = mlib.b5_decide(
            state, _descending(ut=w + 10.0, altitude=90_000.0,
                               vertical_speed=-30.0))
        self.assertEqual(state.landing_stall_streak, 0)
        self.assertEqual(state.landing_alt_ref, 90_000.0)
        # ... so proving a stall from here costs a FULL fresh run of frames.
        state = self._stall_frames(
            state,
            lambda i: _descending(ut=w + 10.0 + w + float(i),
                                  altitude=89_900.0, vertical_speed=0.0))
        self.assertIn(mlib.LANDING_GIVEUP_NO_PROGRESS, state.flake_reason)

    def test_blind_altitude_names_the_channel_not_the_trajectory(self):
        """Same debounce, same reason: one unreadable sample is a blip, a dark
        channel is five in a row. The NAME still separates the two failures."""
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=100_000.0,
                           landing_alt_ref_ut=0.0)
        state = self._stall_frames(
            state,
            lambda i: _descending(
                ut=B13_PARAMS.landing_progress_window + float(i),
                altitude=float("nan")))
        self.assertIn(mlib.LANDING_STALL_BLIND, state.flake_reason)

    def test_a_hopping_final_descent_does_not_flake_the_no_progress_window(self):
        """THE UNSATISFIABLE-WINDOW CASE, end to end through the machine, WITH
        THE REAL VERTICAL-SPEED PROFILE (review round 2, 2026-07-26). A window
        anchored at 450 m AGL cannot deliver B13's 5,000 m of drop by
        construction. The first fix covered that with a vertical-speed rescue,
        and this cell replays the shape that breaks it: MechJeb's Minmus final
        descent HOPS, so the craft climbs on some frames (B14 flight 1: 23 such
        frames, peak +1.305 m/s, runs of up to five). Frames alternating a
        descent with a hop must cost NOTHING here."""
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=450.0,
                           landing_alt_ref_ut=0.0)
        # Ten frames past the window, half of them CLIMBING - the exact reading
        # a vspeed-conditioned rescue does not cover. Polled ~1 s apart, as the
        # real loop does, so the descent BUDGET is not what keeps this green.
        ut = B13_PARAMS.landing_progress_window
        for i in range(10):
            ut += 1.0
            vspd = 1.305 if i % 2 else -0.4
            state, _ = mlib.b5_decide(
                state, _descending(ut=ut, altitude=96.37 + 0.1 * i,
                                   vertical_speed=vspd))
            self.assertFalse(state.done, "flaked at ut=%s vspd=%s" % (ut, vspd))
        # The disarm is COUNTED, so the log says what actually bounded the tail.
        self.assertEqual(state.landing_unsat_holds, 10)
        self.assertEqual(state.landing_vspeed_holds, 0)
        self.assertEqual(state.landing_stall_streak, 0)
        # And the anchor was NOT re-stamped, so a craft that climbs back above
        # the band resumes the same window rather than earning a fresh one.
        self.assertEqual(state.landing_alt_ref, 450.0)
        self.assertEqual(state.landing_alt_ref_ut, 0.0)

    def test_the_disarmed_band_is_still_bounded_by_the_descent_budget(self):
        """THE BOUND WAS REPLACED, NOT REMOVED. A craft that hangs below the
        band forever is not watched by the drop window any more - so prove the
        NAMED landing-touchdown-timeout is what ends it, on the budget, rather
        than the phase running to the generic mission wall reaper."""
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=450.0,
                           landing_alt_ref_ut=0.0)
        ut = 0.0
        # A creep of 5 cm per poll: below the band, never delivering the drop,
        # and never twice identical (the frozen-telemetry vessel-lost detector
        # owns a REALLY dead craft, and this cell is about the live-but-stuck
        # one the budget is supposed to catch).
        for i in range(400):
            ut += 30.0
            state, _ = mlib.b5_decide(
                state, _descending(ut=ut, altitude=300.0 - 0.05 * i,
                                   vertical_speed=-0.002))
            if state.done:
                break
        self.assertTrue(state.done, "the disarmed band never terminated")
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn(mlib.LANDING_GIVEUP_TOUCHDOWN_TIMEOUT, state.flake_reason)
        self.assertNotIn(mlib.LANDING_GIVEUP_NO_PROGRESS, state.flake_reason)
        self.assertGreaterEqual(ut, B13_PARAMS.descent_timeout)

    def test_a_static_craft_above_the_band_still_flakes(self):
        """The watchdog is not disarmed where it CAN decide: an anchor high
        enough to deliver the drop, a craft that is not descending, and the
        named give-up still arrives - just debounced."""
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=140_000.0,
                           landing_alt_ref_ut=0.0)
        state = self._stall_frames(
            state,
            lambda i: _descending(
                ut=B13_PARAMS.landing_progress_window + float(i),
                altitude=139_900.0, vertical_speed=0.0))
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn(mlib.LANDING_GIVEUP_NO_PROGRESS, state.flake_reason)
        self.assertIn("vspeedHolds=0", state.flake_reason)
        self.assertIn("unsatHolds=0", state.flake_reason)

    def test_a_descent_entered_on_one_bad_altitude_frame_heals_its_anchor(self):
        """The lazy re-anchor used to be gated on landing_alt_ref_ut ALONE, so a
        DESCENT whose entry frame carried a non-finite altitude kept
        landing_alt_ref = None FOREVER and flaked `altitude-unreadable` a full
        window later -- on a channel that recovered on frame two."""
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=None,
                           landing_alt_ref_ut=0.0)
        state, _ = mlib.b5_decide(
            state, _descending(ut=1.0, altitude=120_000.0))
        self.assertEqual(state.landing_alt_ref, 120_000.0)
        # The CLOCK is deliberately NOT re-stamped by the heal.
        self.assertEqual(state.landing_alt_ref_ut, 0.0)
        state, _ = mlib.b5_decide(
            state, _descending(ut=B13_PARAMS.landing_progress_window + 2.0,
                               altitude=40_000.0))
        self.assertFalse(state.done)

    def test_a_permanently_dark_altitude_channel_still_reaches_blind(self):
        """The heal must NOT re-stamp the window clock: doing so would hold
        `elapsed` at ~0 forever and make the NAMED altitude-unreadable give-up
        unreachable, which is the fail-closed property BLIND exists for."""
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=None,
                           landing_alt_ref_ut=0.0)
        # Straight to the far side of the window, then poll: the debounce makes
        # fail-closed SLOWER (LANDING_STALL_DEBOUNCE_FRAMES polls, ~8 game
        # seconds) but it must still arrive, and still arrive NAMED.
        ut = B13_PARAMS.landing_progress_window
        for _ in range(mlib.LANDING_STALL_DEBOUNCE_FRAMES + 2):
            ut += 1.0
            state, _ = mlib.b5_decide(
                state, _descending(ut=ut, altitude=float("nan")))
            if state.done:
                break
        self.assertTrue(state.done)
        self.assertIn(mlib.LANDING_STALL_BLIND, state.flake_reason)
        # Well inside the descent budget: the NAMED channel give-up wins the
        # race against landing-touchdown-timeout, which is the whole reason it
        # has its own name.
        self.assertLess(ut, B13_PARAMS.descent_timeout)

    def test_a_healthy_descent_rolls_the_window_forward_forever(self):
        """The window is measured from the ANCHOR, so a real descent re-anchors
        every time it delivers and never runs one out."""
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=140_000.0,
                           landing_alt_ref_ut=0.0)
        ut = 0.0
        alt = 140_000.0
        # THREE windows, deliberately kept inside descentTimeoutSeconds: this
        # cell proves the window re-anchors, not that the budget is generous.
        for _ in range(3):
            ut += B13_PARAMS.landing_progress_window + 5.0
            alt -= 10_000.0
            state, _ = mlib.b5_decide(state, _descending(ut=ut, altitude=alt))
            self.assertFalse(state.done, ut)
            self.assertEqual(state.landing_alt_ref, alt)
            self.assertEqual(state.landing_alt_ref_ut, ut)

    def test_budget_expiry_names_landing_touchdown_timeout(self):
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=140_000.0,
                           landing_alt_ref_ut=0.0)
        # Descend honestly (so the no-progress watchdog never fires) past the
        # descent budget.
        ut = 0.0
        alt = 140_000.0
        for _ in range(20):
            ut += 300.0
            alt -= 2_000.0
            state, _ = mlib.b5_decide(state, _descending(ut=ut, altitude=alt))
            if state.done:
                break
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn(mlib.LANDING_GIVEUP_TOUCHDOWN_TIMEOUT, state.flake_reason)

    def test_a_crash_is_named_landing_vessel_lost_and_assert_fails(self):
        """A CRASHED landing must read as neither a timeout nor a success."""
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=100_000.0,
                           landing_alt_ref_ut=0.0)
        state, _ = mlib.b5_decide(state, snap(ut=42.0, vessel_lost=True,
                                              body="Mun", altitude=120.0,
                                              vertical_speed=-180.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn(mlib.LANDING_GIVEUP_VESSEL_LOST, state.loss_reason)
        self.assertIn("FAILED landing", state.loss_reason)
        self.assertIsNone(state.flake_reason)

    def test_leaving_the_target_soi_mid_descent_is_assert_fail(self):
        state = _b13_state(mlib.B5_DESCENT, landing_alt_ref=100_000.0,
                           landing_alt_ref_ut=0.0)
        state, _ = mlib.b5_decide(state, _descending(ut=5.0, body="Kerbin"))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("left the target SOI", state.loss_reason)


class LandedSettleTests(unittest.TestCase):
    """LANDED-SETTLE: the held settled dwell that IS the recorded surface
    coverage, its 1x self-heal, and its two distinguishable give-ups."""

    def test_requires_both_the_debounce_and_the_dwell(self):
        state = _b13_state(mlib.B5_LANDED_SETTLE)
        for _ in range(B13_PARAMS.landed_debounce):
            state, _ = mlib.b5_decide(state, _landed(ut=10.0))
        self.assertEqual(state.phase, mlib.B5_LANDED_SETTLE)
        self.assertTrue(state.landed_ever_stable)
        state, actions = mlib.b5_decide(
            state, _landed(ut=B13_PARAMS.landed_dwell + 1.0))
        self.assertEqual(state.phase, mlib.B5_SURFACE_COMMIT)
        self.assertEqual([a.kind for a in actions],
                         [mlib.ACTION_PARSEK_COMMIT_TREE])

    def test_a_bounce_resets_the_debounce(self):
        state = _b13_state(mlib.B5_LANDED_SETTLE)
        state, _ = mlib.b5_decide(state, _landed(ut=10.0))
        state, _ = mlib.b5_decide(state, _landed(ut=20.0, situation="FLYING"))
        self.assertEqual(state.landed_stable_streak, 0)

    def test_streak_is_capped_at_the_debounce_depth(self):
        state = _b13_state(mlib.B5_LANDED_SETTLE)
        for i in range(20):
            state, _ = mlib.b5_decide(state, _landed(ut=1.0 + i))
        self.assertEqual(state.landed_stable_streak, B13_PARAMS.landed_debounce)

    def test_settle_self_heals_rails_warp_back_to_1x(self):
        """The landed dwell IS the recorded surface coverage, so a warp MechJeb
        left running is pulled back to 1x (on change only)."""
        state = _b13_state(mlib.B5_LANDED_SETTLE, warp_cmd=0)
        state, actions = mlib.b5_decide(
            state, _landed(ut=10.0, warp_mode=mlib.WARP_RAILS, warp_rate=50.0))
        self.assertEqual([(a.kind, a.value) for a in actions],
                         [(mlib.ACTION_SET_RAILS_WARP, 0.0)])
        state, actions = mlib.b5_decide(state, _landed(ut=20.0))
        self.assertEqual(actions, [])

    def test_never_settled_give_up_names_the_readings(self):
        state = _b13_state(mlib.B5_LANDED_SETTLE)
        state, _ = mlib.b5_decide(
            state, _landed(ut=B13_PARAMS.landed_timeout + 1.0,
                           horizontal_speed=9.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn(mlib.LANDING_GIVEUP_NEVER_STABLE, state.flake_reason)
        self.assertIn("never settled after touchdown", state.flake_reason)

    def test_settled_then_lost_give_up_says_so(self):
        state = _b13_state(mlib.B5_LANDED_SETTLE)
        for _ in range(B13_PARAMS.landed_debounce):
            state, _ = mlib.b5_decide(state, _landed(ut=10.0))
        state, _ = mlib.b5_decide(
            state, _landed(ut=B13_PARAMS.landed_timeout + 1.0,
                           horizontal_speed=9.0))
        self.assertTrue(state.done)
        self.assertIn(mlib.LANDING_GIVEUP_NEVER_STABLE, state.flake_reason)
        self.assertIn("at least once", state.flake_reason)

    def test_never_settled_give_up_still_cancels_an_active_native_warp(self):
        """The PARK teardown obligation, on PARK's verbatim copy. This branch
        inherited the bug along with the code: the self-heal records
        warp_to_cmd=None while the give-up dropped the cancel, so the machine
        flaked claiming a teardown the runner never received."""
        state = _b13_state(mlib.B5_LANDED_SETTLE, warp_to_cmd=9999.0)
        state, actions = mlib.b5_decide(
            state, _landed(ut=B13_PARAMS.landed_timeout + 1.0,
                           horizontal_speed=9.0, warping_to=9999.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("never settled after touchdown", state.flake_reason)
        self.assertEqual([a.kind for a in actions], [mlib.ACTION_CANCEL_WARP])
        self.assertIsNone(state.warp_to_cmd)
        self.assertEqual(state.warp_cmd, 0)

    def test_settled_then_lost_give_up_still_drops_a_held_rails_warp(self):
        state = _b13_state(mlib.B5_LANDED_SETTLE)
        for _ in range(B13_PARAMS.landed_debounce):
            state, _ = mlib.b5_decide(state, _landed(ut=10.0))
        state, actions = mlib.b5_decide(
            state, _landed(ut=B13_PARAMS.landed_timeout + 1.0,
                           horizontal_speed=9.0, warp_mode=mlib.WARP_RAILS,
                           warp_rate=50.0))
        self.assertTrue(state.done)
        self.assertIn("at least once", state.flake_reason)
        self.assertEqual([(a.kind, a.value) for a in actions],
                         [(mlib.ACTION_SET_RAILS_WARP, 0.0)])
        self.assertEqual(state.warp_cmd, 0)

    def test_a_settled_1x_dwell_give_up_emits_nothing(self):
        """Negative control, as for PARK: no warp, no teardown action."""
        state = _b13_state(mlib.B5_LANDED_SETTLE)
        state, actions = mlib.b5_decide(
            state, _landed(ut=B13_PARAMS.landed_timeout + 1.0,
                           horizontal_speed=9.0))
        self.assertTrue(state.done)
        self.assertEqual(actions, [])

    def test_frozen_telemetry_does_not_kill_a_settled_dwell(self):
        """A settled rigidbody can report BIT-IDENTICAL telemetry while UT
        ticks -- the exact dead-vessel signature. LANDED-SETTLE is exempt, and
        this is the ONLY scenario in the suite that polls a stationary craft for
        minutes, so nothing else has ever been exposed to it."""
        state = _b13_state(mlib.B5_LANDED_SETTLE)
        for i in range(B13_PARAMS.frozen_sample_limit + 5):
            state, _ = mlib.b5_decide(state, _landed(ut=float(i + 1)))
            self.assertFalse(state.done, i)


class SurfaceCommitTests(unittest.TestCase):
    """SURFACE-COMMIT: the SAME route-1 seam B11/B12 use, fired while LANDED."""

    def test_ok_reaches_the_surface_committed_terminal(self):
        state = _b13_state(mlib.B5_SURFACE_COMMIT)
        state, actions = mlib.b5_decide(
            state, _landed(ut=5.0, seam_commit_result="OK"))
        self.assertEqual(state.phase, mlib.B5_SURFACE_COMMITTED)
        self.assertTrue(state.done)
        self.assertIsNone(state.verdict)
        self.assertEqual(state.commit_result, "OK")
        self.assertEqual(actions, [])

    def test_seam_error_flakes_naming_the_body(self):
        state = _b13_state(mlib.B5_SURFACE_COMMIT)
        state, _ = mlib.b5_decide(
            state, _landed(ut=5.0, seam_commit_result="ERROR"))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("landed-on-Mun commit did not happen", state.flake_reason)

    def test_a_silent_seam_flakes_on_its_own_budget(self):
        state = _b13_state(mlib.B5_SURFACE_COMMIT)
        state, _ = mlib.b5_decide(
            state, _landed(ut=B13_PARAMS.commit_timeout + 1.0))
        self.assertTrue(state.done)
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn("never answered", state.flake_reason)


class LandingAssertionTests(unittest.TestCase):
    """The EIGHT landing rows, and the EVA-4 lesson: a mission must not be able
    to report every assertion met while its actual objective failed."""

    FULL = (mlib.B5_ORBIT, mlib.B5_TARGET_FLYBY, mlib.B5_PLAN_CAPTURE,
            mlib.B5_CAPTURE_BURN, mlib.B5_PARK, mlib.B5_DESCENT,
            mlib.B5_LANDED_SETTLE, mlib.B5_SURFACE_COMMIT,
            mlib.B5_SURFACE_COMMITTED)

    def _state(self, **kw):
        base = dict(capture_apoapsis=1_010_000.0, capture_periapsis=990_000.0,
                    capture_eccentricity=0.01, park_ever_stable=True,
                    landed_body="Mun", landed_situation="LANDED",
                    landed_ever_stable=True, landed_vertical_speed=0.0,
                    landed_horizontal_speed=0.02, commit_result="OK")
        base.update(kw)
        return _b13_state(mlib.B5_SURFACE_COMMITTED, **base)

    def _rows(self, phases=None, **kw):
        return {o.name: o.met for o in mlib.evaluate_b5_assertions(
            [], B13_PARAMS,
            phases_reached=(self.FULL if phases is None else phases),
            min_target_altitude=60000.0, state=self._state(**kw))}

    def test_a_complete_landing_meets_all_eight_rows(self):
        rows = self._rows()
        self.assertEqual(
            list(rows),
            ["reachedOrbit", "reachedTargetSoi", "flybyPeriapsisFloor",
             "capturedInTargetOrbit", "parkedStable", "landedOnTargetBody",
             "landedStable", "treeCommitted"])
        self.assertTrue(all(rows.values()), rows)

    def test_landing_on_the_wrong_body_cannot_report_ok(self):
        rows = self._rows(landed_body="Kerbin")
        self.assertFalse(rows["landedOnTargetBody"])

    def test_never_landing_cannot_report_ok(self):
        """The machine flaked in DESCENT: LANDED-SETTLE, SURFACE-COMMIT and
        SURFACE-COMMITTED were never entered, so three rows are unmet."""
        rows = self._rows(phases=(mlib.B5_ORBIT, mlib.B5_TARGET_FLYBY,
                                  mlib.B5_PARK, mlib.B5_DESCENT))
        self.assertFalse(rows["landedOnTargetBody"])
        self.assertFalse(rows["landedStable"])
        self.assertFalse(rows["treeCommitted"])

    def test_landed_but_never_settled_cannot_report_ok(self):
        rows = self._rows(phases=self.FULL[:-2], landed_ever_stable=False)
        self.assertTrue(rows["landedOnTargetBody"])
        self.assertFalse(rows["landedStable"])
        self.assertFalse(rows["treeCommitted"])

    def test_a_refused_commit_cannot_report_ok(self):
        rows = self._rows(commit_result="ERROR")
        self.assertFalse(rows["treeCommitted"])

    def test_parked_stable_requires_descent_not_orbit_commit(self):
        """In landing mode the ORBIT terminal is never entered, so the row that
        proves the park dwell completed is DESCENT."""
        rows = self._rows(phases=(mlib.B5_ORBIT, mlib.B5_TARGET_FLYBY,
                                  mlib.B5_PARK))
        self.assertFalse(rows["parkedStable"])
        rows = self._rows(phases=(mlib.B5_ORBIT, mlib.B5_TARGET_FLYBY,
                                  mlib.B5_PARK, mlib.B5_DESCENT))
        self.assertTrue(rows["parkedStable"])

    def test_landing_rows_carry_the_observed_touchdown_readings(self):
        outcomes = {o.name: o for o in mlib.evaluate_b5_assertions(
            [], B13_PARAMS, phases_reached=self.FULL,
            min_target_altitude=60000.0, state=self._state())}
        on_body = outcomes["landedOnTargetBody"]
        self.assertEqual(on_body.value, "Mun")
        self.assertEqual(on_body.detail["situation"], "LANDED")
        settled = outcomes["landedStable"]
        self.assertEqual(settled.detail["touchdownHorizontalSpeed"], 0.02)
        self.assertEqual(settled.detail["maxHorizontalSpeed"], 1.0)

    def test_the_approach_floor_is_not_broken_by_the_landing(self):
        """flybyPeriapsisFloor certifies the ARRIVAL and the PARKED orbit only:
        _B5_IN_TARGET_SOI_PHASES excludes the landing tail, because a landing
        drives the altitude to ~0 ON PURPOSE."""
        self.assertNotIn(mlib.B5_DESCENT, mlib._B5_IN_TARGET_SOI_PHASES)
        self.assertNotIn(mlib.B5_LANDED_SETTLE, mlib._B5_IN_TARGET_SOI_PHASES)
        state = _b13_state(mlib.B5_DESCENT, min_target_altitude=60000.0)
        state, _ = mlib.b5_decide(state, _descending(ut=5.0, altitude=12.0))
        self.assertEqual(state.min_target_altitude, 60000.0)


class LandingParamParseTests(unittest.TestCase):
    """The spec-key -> param mapping, and the phase-budget table."""

    def test_spec_keys_map_to_params(self):
        p = mlib.b5_params_from_dict({
            "captureEnabled": True,
            "landingEnabled": True,
            "descentTimeoutSeconds": 2500,
            "landingTouchdownSpeedMps": 0.8,
            "landingDeployGears": False,
            "landingDeployChutes": True,
            "landingRcsAdjustment": True,
            "landingProgressWindowSeconds": 600,
            "landingProgressMinDropMeters": 250,
            "landedSituations": ["LANDED"],
            "landedMaxVerticalSpeedMps": 0.4,
            "landedMaxHorizontalSpeedMps": 0.6,
            "landedDwellSeconds": 90,
            "landedDebounceFrames": 4,
            "landedTimeoutSeconds": 500,
        })
        self.assertTrue(p.landing_enabled)
        self.assertEqual(p.descent_timeout, 2500.0)
        self.assertEqual(p.landing_touchdown_speed, 0.8)
        self.assertFalse(p.landing_deploy_gears)
        self.assertTrue(p.landing_deploy_chutes)
        self.assertTrue(p.landing_rcs_adjustment)
        self.assertEqual(p.landing_progress_window, 600.0)
        self.assertEqual(p.landing_progress_min_drop, 250.0)
        self.assertEqual(p.landed_situations, ("LANDED",))
        self.assertEqual(p.landed_max_vertical_speed, 0.4)
        self.assertEqual(p.landed_max_horizontal_speed, 0.6)
        self.assertEqual(p.landed_dwell, 90.0)
        self.assertEqual(p.landed_debounce, 4)
        self.assertEqual(p.landed_timeout, 500.0)

    def test_landing_without_capture_is_rejected_at_spec_load(self):
        """The whole lane rests on 'landingEnabled implies captureEnabled': the
        ONLY edge into DESCENT is the capture lane's PARK dwell. Without the
        assert, `landingEnabled = true, captureEnabled = false` silently
        degrades to the FLYBY machine -- it flies a fly-past, evaluates the four
        FLYBY assertion rows and reports MISSION-OK for a scenario whose whole
        objective is a landing. An implication a design rests on gets asserted,
        not documented."""
        with self.assertRaises(ValueError) as ctx:
            mlib.b5_params_from_dict({"landingEnabled": True})
        self.assertIn("landingEnabled requires captureEnabled", str(ctx.exception))
        with self.assertRaises(ValueError):
            mlib.b5_params_from_dict({"landingEnabled": True,
                                      "captureEnabled": False})
        # The three legal combinations still load.
        self.assertTrue(mlib.b5_params_from_dict(
            {"landingEnabled": True, "captureEnabled": True}).landing_enabled)
        self.assertTrue(mlib.b5_params_from_dict(
            {"captureEnabled": True}).capture_enabled)
        self.assertFalse(mlib.b5_params_from_dict({}).landing_enabled)

    def test_phase_budgets_route_to_the_landing_tail_params(self):
        self.assertEqual(mlib._b5_phase_budget(B13_PARAMS, mlib.B5_DESCENT),
                         B13_PARAMS.descent_timeout)
        self.assertEqual(mlib._b5_phase_budget(B13_PARAMS, mlib.B5_LANDED_SETTLE),
                         B13_PARAMS.landed_timeout)
        self.assertEqual(mlib._b5_phase_budget(B13_PARAMS, mlib.B5_SURFACE_COMMIT),
                         B13_PARAMS.commit_timeout)
        self.assertIsNone(mlib._b5_phase_budget(B13_PARAMS,
                                                mlib.B5_SURFACE_COMMITTED))

    def test_named_giveups_are_all_distinct(self):
        """The standing rule: every give-up gets a DISTINCT NAME, so an
        operator never has to do post-hoc archaeology to learn which actor
        died."""
        names = (mlib.LANDING_GIVEUP_AP_NOT_ENABLED,
                 mlib.LANDING_GIVEUP_NO_PROGRESS,
                 mlib.LANDING_GIVEUP_TOUCHDOWN_TIMEOUT,
                 mlib.LANDING_GIVEUP_NEVER_STABLE,
                 mlib.LANDING_GIVEUP_VESSEL_LOST)
        self.assertEqual(len(set(names)), len(names))

    def test_landing_state_is_observable(self):
        """The landing decision state rides the machine-state line + status
        file: an operator watching a descent must be able to see COMMANDED and
        OBSERVED side by side."""
        st = _b13_state(mlib.B5_DESCENT, landing_engaged=True,
                        landing_ap_down_streak=2, landed_body="Mun")
        d = mlib.machine_state_dict(st, ut=100.0)
        self.assertTrue(d["landingEngaged"])
        self.assertEqual(d["landingApDownStreak"], 2)
        self.assertIn("landedEverStable", d)
        line = mlib.format_machine_state(st, ut=100.0)
        self.assertIn("landingEngaged=True", line)
        self.assertIn("landingApDownStreak=2", line)
        changes = mlib.diff_machine_state(
            _b13_state(mlib.B5_DESCENT), st)
        self.assertTrue(any("landingEngaged" in c for c in changes), changes)


# ---------------------------------------------------------------------------
# Pre-transfer JETTISON (B19). The phase is ARMED by jettisonActivations > 0 and
# ABSENT otherwise, so the first cell here is the one that protects every other
# lane in the suite.
# ---------------------------------------------------------------------------

B19_JETTISON_PARAMS = replace(
    B11_PARAMS,
    target_body="Dres",
    interplanetary_transfer=True,
    jettison_activations=4,   # a CAP, not a plan
    jettison_timeout=600.0,
    jettison_max_live_thrust=120000.0,
    jettison_min_splits=1,
)


class ApproachWarpClampTests(unittest.TestCase):
    """The TARGET-SOI approach clamp (B19 flight 4). No I/O. Every cell here is
    pure-predicate or pure arithmetic EXCEPT
    `test_decide_holds_the_ceiling_across_a_blink_and_releases_on_arrival`,
    which builds snapshots and drives `b5_decide`; that asymmetry is the point of
    that cell.

    Sizing mirrors B19's armed values -- soi_lead 100,000 game s, window 200,000,
    cap factor 5 -- EXCEPT the decide-level cell, which runs on B20's (cap factor
    4, because Moho's SOI-entry -> periapsis coast is ~8x shorter). The numbers in
    the names are the MEASURED ones from run 2026-08-11_2352."""

    LEAD, WINDOW, CAP = 100000.0, 200000.0, 5

    def clamp(self, tts, desired=7, native=None, ut=1000.0,
              lead=None, window=None, cap=None):
        return mlib.approach_warp_clamp(
            tts, ut,
            self.LEAD if lead is None else lead,
            self.WINDOW if window is None else window,
            self.CAP if cap is None else cap,
            desired, native)

    def test_off_by_default_is_byte_identical(self):
        """window = 0 is the state every other lane is in; the inputs must come
        back untouched, which is what keeps B5/B7/B11/B12/B16 unchanged."""
        self.assertEqual((7, 12345.0),
                         self.clamp(50.0, desired=7, native=12345.0, window=0.0))

    def test_far_from_the_boundary_nothing_is_clamped(self):
        """Outside the window the coast keeps its full factor -- the clamp must
        not tax the 13M game-second heliocentric leg."""
        self.assertEqual((7, 9e9), self.clamp(5_000_000.0, desired=7, native=9e9))

    def test_inside_the_window_the_factor_is_capped(self):
        desired, _ = self.clamp(150000.0, desired=7)
        self.assertEqual(self.CAP, desired)

    def test_the_clamp_only_ever_lowers(self):
        """A factor already below the cap is left alone -- the clamp is a
        ceiling, never a floor, so it can never speed a lane up."""
        desired, _ = self.clamp(150000.0, desired=3)
        self.assertEqual(3, desired)

    def test_native_target_is_pulled_back_to_the_lead_point(self):
        """A native warp aimed past the lead point is the frame that overshot;
        it must be pulled back to ut + tts - lead."""
        _, native = self.clamp(150000.0, native=1e12, ut=1000.0)
        self.assertAlmostEqual(1000.0 + 150000.0 - self.LEAD, native)

    def test_inside_the_lead_window_the_native_warp_is_dropped_entirely(self):
        """THE MEASURED FRAME. At tts=29.904 the old code still had a native
        warp armed and the next poll advanced 27,596 game seconds across the
        boundary. Inside the lead there is no valid native target left, so it is
        dropped and the frame falls back to the capped rails intent."""
        desired, native = self.clamp(29.904, desired=0, native=1e12)
        self.assertIsNone(native)
        self.assertEqual(self.CAP, desired)

    def test_a_dropped_native_target_does_not_raise_an_existing_factor(self):
        desired, native = self.clamp(29.904, desired=2, native=1e12)
        self.assertIsNone(native)
        self.assertEqual(2, desired)

    def test_unread_or_nonpositive_time_to_soi_fails_open(self):
        """An unread clock must never trigger a clamp (fail OPEN), because the
        heliocentric leg legitimately reads tts=nan for most of its length."""
        self.assertEqual((7, 5.0), self.clamp(float("nan"), desired=7, native=5.0))
        self.assertEqual((7, 5.0), self.clamp(-3.0, desired=7, native=5.0))

    # --- THE LATCH (B20 flight 3, 2026-08-12) -----------------------------
    # The clamp is pure and stateless, so it fails OPEN on an unread tts. That
    # is right on the heliocentric leg and wrong once the approach is entered:
    # B20 measured the stair-down halt at tts=100000.353, then a read blink to
    # nan, then ONE unclamped frame advance 55,041 game s through the lead, the
    # boundary and the whole coast, landing past periapsis.

    def test_an_unread_clock_still_fails_open_when_unlatched(self):
        """THE REGRESSION GUARD FOR THE HELIOCENTRIC LEG: unlatched, a nan tts
        must still leave the inputs untouched, or the clamp would tax the whole
        2.7M game-second coast."""
        self.assertEqual((7, 5.0),
                         self.clamp(float("nan"), desired=7, native=5.0))

    def test_a_blinking_clock_cannot_reopen_the_ceiling_once_latched(self):
        """THE MEASURED FRAME. Latched, an unread tts holds the cap instead of
        returning the caller's x100,000 intent -- the single frame that cost
        B20 flight 3 its capture."""
        desired, native = mlib.approach_warp_clamp(
            float("nan"), 1000.0, self.LEAD, self.WINDOW, self.CAP,
            7, 1e12, True)
        self.assertEqual(self.CAP, desired)
        self.assertIsNone(native, "a stale native target must not survive the blink")

    def test_the_latched_hold_only_ever_lowers(self):
        """A factor already under the cap is left alone: the latch is a
        ceiling, never a floor, so it can never speed a lane up."""
        desired, _ = mlib.approach_warp_clamp(
            float("nan"), 1000.0, self.LEAD, self.WINDOW, self.CAP, 2, None, True)
        self.assertEqual(2, desired)

    def test_the_latch_engages_only_inside_the_window(self):
        latch = lambda tts, prev=False, body="Sun", nxt="Moho": (
            mlib.approach_latch_state(tts, nxt, self.WINDOW, body, "Moho", prev))
        self.assertFalse(latch(5_000_000.0), "far out must not latch")
        self.assertFalse(latch(float("nan")), "an unread clock must not latch")
        self.assertTrue(latch(150000.0), "inside the window latches")
        self.assertTrue(latch(float("nan"), prev=True), "and then HOLDS")

    def test_the_latch_does_not_engage_on_a_non_target_boundary(self):
        """THE BUG THIS PREDICATE SHIPPED WITH, caught in review before it flew,
        pinned on B20's OWN MEASURED escape frames. `time_to_soi` is time to the
        NEXT SOI transition of ANY kind:

            body=Kerbin tts=45901.038  nextBody=Mun    <- a via-body transit
            body=Kerbin tts=309757.221 nextBody=Sun
            body=Sun    tts=1255575.618 nextBody=Moho  <- the real approach

        Both Kerbin frames sit inside a 200,000 s window, so a latch keyed on
        tts alone engaged on the MUN transit and -- since release requires
        arrival at the target -- held the ceiling across the whole heliocentric
        coast, taxing the exact leg the clamp exists to leave alone."""
        latch = lambda tts, nxt, body: mlib.approach_latch_state(
            tts, nxt, self.WINDOW, body, "Moho", False)
        self.assertFalse(latch(45901.038, "Mun", "Kerbin"),
                         "a via-body transit must NOT latch the target ceiling")
        self.assertFalse(latch(150000.0, "Sun", "Kerbin"),
                         "the heliocentric handoff must NOT latch it either")
        self.assertTrue(latch(150000.0, "Moho", "Sun"),
                        "only an approach to the TARGET latches")

    def test_a_blank_next_body_never_engages(self):
        """Fail CLOSED on an unread discriminator, the `arrival_bad` discipline:
        a blank next_body is not evidence of an approach to anything."""
        self.assertFalse(mlib.approach_latch_state(
            150000.0, "", self.WINDOW, "Sun", "Moho", False))

    def test_the_latch_releases_on_arrival(self):
        """It must not outlive the approach it describes: once the craft is in
        the target SOI the in-SOI flyby factors govern."""
        self.assertFalse(mlib.approach_latch_state(
            float("nan"), "", self.WINDOW, "Moho", "Moho", True))

    def test_an_unarmed_lane_never_latches(self):
        """window = 0 is every lane that does not arm the clamp."""
        self.assertFalse(mlib.approach_latch_state(
            150000.0, "Moho", 0.0, "Sun", "Moho", False))

    # --- DECIDE-LEVEL (the follow-up to PR #1472) -------------------------
    # Everything above is pure-predicate. That is the coverage shape that MISSED
    # this latch's own shipped bug, so the cell below drives the real machine.

    def test_decide_holds_the_ceiling_across_a_blink_and_releases_on_arrival(self):
        """Drives the REAL `b5_decide` through B20's measured approach shape:
        via-body transit, heliocentric coast, target approach, THE BLINK,
        arrival.

        THE ASSERTION THE PREDICATE CELLS STRUCTURALLY CANNOT MAKE is the f2/f4
        PAIR. Both frames are `tts=nan` on `body=Sun`, so a stateless clamp
        cannot tell them apart; the unlatched one emits the raw coastWarpFactor
        7 (x100,000) and the latched one emits the cap 4 (x100). That one-digit
        difference IS the latch, and it is the frame that cost B20 flight 3 its
        capture -- one x100,000 poll covered 55,041 game s through the remaining
        lead, the SOI boundary and the whole 2,168-4,119 s approach coast.
        Verified independently that the ut/apsides deltas between f2 and f4 are
        decision-inert, so the latch is the SOLE discriminator.

        WHAT THIS CELL CATCHES THAT NOTHING ELSE DOES, stated precisely because
        the first draft of this docstring overclaimed it: mutating the clamp to
        fail open when latched, or dropping the `next_body` condition, ALSO reds
        the predicate cells above. The breakages only this cell catches are the
        RELEASE on the COAST -> TARGET-FLYBY hop and the CALL-SITE WIRING (pass
        a literal False instead of the threaded state and every predicate cell
        still passes). Those two are the reason it exists.

        THE FIXTURE IS THE REAL LANE'S, deliberately: `via_bodies`,
        `coast_timeout` and the correction triggers are B20-moho-orbit.toml's
        own values, with `correction_rounds_done=2` putting the state where a
        real flight is by tts ~ 100k. An earlier draft emptied the trigger list
        instead, which reaches the coast branch by DISARMING the thing a real
        flight has merely finished -- and with the real triggers restored, f3
        would hop to PLAN-CORRECTION and the latch would never engage at all.

        `via_bodies` is load-bearing in a non-obvious way: `_b5_coast_bodies`
        (mlib.py) allows only `("", home) + via_bodies`, so without "Sun" the
        first heliocentric frame is rejected as "left home SOI without reaching
        the target", sets done=True, and the idempotence guard then swallows
        every later frame -- the arrival hop becomes UNREACHABLE with no
        diagnostic pointing at it.
        """
        params = replace(B19_JETTISON_PARAMS, target_body="Moho",
                         soi_lead=100000.0, approach_window=200000.0,
                         approach_max_warp_factor=4, coast_warp_factor=7,
                         flyby_warp_factor=3, correction_trigger_alts=(),
                         # B20-moho-orbit.toml's own values, not a disarmed list.
                         correction_trigger_time_to_soi=(2000000.0, 150000.0),
                         via_bodies=("Sun", "Mun"), coast_timeout=1.6e7)
        st = replace(mlib.b5_initial_state(params),
                     phase=mlib.B5_COAST_TO_TARGET, phase_entry_ut=100.0,
                     # where a real B20 flight is by the time tts ~ 100k.
                     correction_rounds_done=2)

        # (ut, time_to_soi, next_body, body)
        frames = ((400000.0, 45901.038, "Mun", "Kerbin"),   # via-body transit
                  (1000000.0, float("nan"), "", "Sun"),     # heliocentric, no encounter
                  (2780694.0, 100001.413, "Moho", "Sun"),   # the target approach
                  (2780709.0, float("nan"), "", "Sun"),     # THE BLINK
                  (2880658.0, float("nan"), "", "Moho"))    # arrival
        seen = []
        for i, (ut, tts, nb, body) in enumerate(frames):
            st, actions = mlib.b5_decide(st, snap(
                ut=ut, time_to_soi=tts, next_body=nb, body=body,
                altitude=1.0e10 + i * 1e6, apoapsis=1.0e10 + i * 1e6,
                periapsis=4.7e9 + i * 1e5, situation="ORBITING"))
            seen.append((st.phase, st.approach_latched, actions))

        # No frame tripped a give-up (f5 leaves the coast branch BY DESIGN, so
        # this asserts liveness, not that every frame stayed in COAST).
        self.assertFalse(st.done, "no frame may end the mission")

        # f1: inside the window, but the boundary is the MUN's -- no latch. The
        # clamp caps it anyway (stateless, it caps any finite tts <= window),
        # which is precisely why a capped factor ALONE is not latch evidence.
        self.assertFalse(seen[0][1],
                         "a via-body transit must not latch the target ceiling")
        self.assertIn(Action(mlib.ACTION_SET_RAILS_WARP, 4.0), seen[0][2],
                      "the stateless clamp caps f1 without any latch")

        # THE PAIR. Same nan-tts frame either side of the engage.
        self.assertFalse(seen[1][1])
        self.assertIn(Action(mlib.ACTION_SET_RAILS_WARP, 7.0), seen[1][2],
                      "unlatched, a blind frame keeps the raw coast factor")
        self.assertTrue(seen[3][1], "the blink must not drop the ceiling")
        self.assertIn(Action(mlib.ACTION_SET_RAILS_WARP, 4.0), seen[3][2],
                      "latched, the same blind frame is capped -- THE FIX")

        self.assertTrue(seen[2][1], "an approach to the TARGET latches")

        # Arrival hops and RELEASES: the latch cannot outlive its approach.
        self.assertEqual(mlib.B5_TARGET_FLYBY, seen[4][0])
        self.assertFalse(seen[4][1], "arrival must release the latch")

    def test_one_frame_cannot_swallow_the_moho_approach(self):
        """B20's sibling of the Dres sizing claim, as arithmetic. Moho's
        SOI-entry -> periapsis coast is 2,168-4,119 game s (measured band; the
        lane sizes against a pessimistic 2,000 floor), so the Dres cap of 5
        FAILS here and 4 passes."""
        self.assertGreater(mlib.RAILS_WARP_RATES[5] * 1.0, 2000.0 / 5.0)
        self.assertLessEqual(mlib.RAILS_WARP_RATES[4] * 1.0, 2000.0 / 5.0)

    def test_one_frame_cannot_swallow_the_dres_approach(self):
        """The sizing claim, stated as arithmetic rather than prose. Dres's
        SOI-entry -> periapsis coast measured ~25,000 game s (the flight-4 frame
        crossed 27,596). A poll is ~0.5-1.0 s wall, so the capped factor must
        advance well under a fifth of that per frame."""
        rate = mlib.RAILS_WARP_RATES[self.CAP]
        self.assertLessEqual(rate * 1.0, 25000.0 / 5.0)


def _scenario_mission_params(name):
    with open(os.path.join(HARNESS_ROOT, "scenarios", name), "rb") as fh:
        return dict(tomllib.load(fh)["driver"]["missionParams"])


class CoastNativeLeadTests(unittest.TestCase):
    """soiNativeLeadSeconds / triggerNativeLeadSeconds (COAST-TO-TARGET wall
    time). Both default 0 = off; B22 and B26 opt into both, B21, B20 and the
    short b5 lanes into soiNativeLeadSeconds only.

    The decide-level cells drive the REAL B26 spec params in its stage-2 Jool
    frame (target Vall, soi_lead 3,000, approach window 10,000, cap 3 = x50,
    coast factor 5), with the two keys popped for the OFF cells, so the OFF
    expectations are the pre-change formulas written out by hand
    (``ut + tts - soi_lead`` and ``dt > soi_lead``). Frames advance UT and
    time_to_soi 1:1, the way a real coast reads them."""

    UT0 = 28_900_000.0
    B26 = "B26-laythe-vall-transfer.toml"
    B22 = "B22-jool-orbit.toml"
    KEYS = ("soiNativeLeadSeconds", "triggerNativeLeadSeconds")

    def _params(self, **keys):
        mp = _scenario_mission_params(self.B26)
        for k in self.KEYS:
            mp.pop(k, None)
        mp.update(keys)
        return mlib.b5_params_from_dict(mp)

    def _state(self, params, rounds_done=2):
        # Arrival extras EXHAUSTED, so the soiNativeLeadSeconds cells read the
        # armed lead itself; the arrival-window rule that applies while an
        # extra round is left is pinned by ArrivalWindowLeadTests.
        st = mlib._b5_enter(mlib.b5_initial_state(params),
                            mlib.B5_COAST_TO_TARGET, self.UT0 - 100.0, None)
        return replace(st, relay_stage=mlib.RELAY_STAGE_TRANSFER,
                       correction_rounds_done=rounds_done,
                       extra_rounds_done=mlib.MAX_ARRIVAL_EXTRA_ROUNDS)

    def _snap(self, ut, tts, **kw):
        base = dict(ut=ut, body="Jool", next_body="Vall", time_to_soi=tts,
                    situation="ORBITING", altitude=2.1e7, apoapsis=4.3e7,
                    periapsis=2.1e7, eccentricity=0.3, node_count=0)
        base.update(kw)
        return snap(**base)

    def _drive(self, params, frames, rounds_done=2):
        """Run ``frames`` [(ut, tts, extra-snapshot-kwargs)] through b5_decide;
        returns [(actions, gate changes, state)] per frame."""
        st = self._state(params, rounds_done)
        out = []
        for ut, tts, kw in frames:
            prev = st
            st, actions = mlib.b5_decide(st, self._snap(ut, tts, **kw))
            self.assertFalse(st.done, (ut, tts, st.loss_reason, st.flake_reason))
            out.append((actions, mlib.diff_machine_state(prev, st), st))
        return out

    # --- the floor and the lead resolution -------------------------------

    def test_the_floor_is_retarget_drift_plus_one_pessimistic_frame_at_the_ceiling(self):
        self.assertEqual(120.0 + 4.0 * 50.0, mlib.soi_native_lead_floor(3, 5))
        self.assertEqual(120.0 + 4.0 * 1000.0, mlib.soi_native_lead_floor(5, 7))
        # No approach cap: the rails fallback's own ceiling is the coast factor.
        self.assertEqual(120.0 + 4.0 * 10000.0, mlib.soi_native_lead_floor(0, 6))

    def test_the_soi_lead_resolves_default_armed_and_clamped(self):
        off = self._params()
        self.assertEqual((3000.0, "default"), mlib.coast_soi_native_lead(off))
        self.assertEqual((400.0, "soi-native"),
                         mlib.coast_soi_native_lead(replace(off, soi_native_lead=400.0)))
        self.assertEqual((320.0, "soi-native"),
                         mlib.coast_soi_native_lead(replace(off, soi_native_lead=320.0)))
        # Built in code under the floor: raised TO the floor, never below it.
        self.assertEqual((320.0, "clamped-to-floor"),
                         mlib.coast_soi_native_lead(replace(off, soi_native_lead=100.0)))

    def test_the_trigger_lead_resolves_default_and_armed(self):
        off = self._params()
        self.assertEqual((3000.0, "default"), mlib.coast_trigger_native_lead(off))
        self.assertEqual((30.0, "trigger-native"), mlib.coast_trigger_native_lead(
            replace(off, trigger_native_lead=30.0)))

    def test_spec_load_rejects_a_lead_under_the_floor(self):
        with self.assertRaisesRegex(ValueError,
                                    r"soiNativeLeadSeconds 319\.9 is under its floor 320\.0"):
            self._params(soiNativeLeadSeconds=319.9)
        self.assertEqual(320.0, self._params(soiNativeLeadSeconds=320.0).soi_native_lead)

    def test_the_keys_default_off(self):
        p = self._params()
        self.assertEqual((0.0, 0.0), (p.soi_native_lead, p.trigger_native_lead))
        p = mlib.b5_params_from_dict({})
        self.assertEqual((0.0, 0.0), (p.soi_native_lead, p.trigger_native_lead))

    def test_the_two_opt_in_specs_arm_a_shorter_lead_above_the_floor(self):
        for name, soi_native in ((self.B26, 400.0), (self.B22, 10000.0)):
            p = mlib.b5_params_from_dict(_scenario_mission_params(name))
            lead, reason = mlib.coast_soi_native_lead(p)
            self.assertEqual((soi_native, "soi-native"), (lead, reason), name)
            self.assertGreaterEqual(lead, mlib.soi_native_lead_floor(
                p.approach_max_warp_factor, p.coast_warp_factor), name)
            self.assertLess(lead, p.soi_lead, name)
            self.assertEqual((30.0, "trigger-native"),
                             mlib.coast_trigger_native_lead(p), name)

    # --- approach_warp_clamp with the new lead ---------------------------

    def test_the_clamp_keeps_a_native_target_at_the_new_lead(self):
        ut, tts = 1000.0, 9000.0
        target = ut + tts - 400.0
        self.assertEqual((0, target), mlib.approach_warp_clamp(
            tts, ut, 400.0, 10000.0, 3, 0, target, True))
        # Handed the raw soi_lead instead, the clamp pulls it straight back.
        self.assertEqual((0, ut + tts - 3000.0), mlib.approach_warp_clamp(
            tts, ut, 3000.0, 10000.0, 3, 0, target, True))

    def test_between_the_leads_the_native_target_survives_only_with_the_new_lead(self):
        ut, tts = 1000.0, 2000.0
        target = ut + tts - 400.0
        self.assertEqual((0, target), mlib.approach_warp_clamp(
            tts, ut, 400.0, 10000.0, 3, 0, target, True))
        self.assertEqual((3, None), mlib.approach_warp_clamp(
            tts, ut, 3000.0, 10000.0, 3, 0, target, True))

    def test_inside_the_new_lead_the_native_target_is_dropped_to_the_cap(self):
        self.assertEqual((3, None), mlib.approach_warp_clamp(
            399.0, 1000.0, 400.0, 10000.0, 3, 0, 1000.0 + 1.0, True))

    # --- the SOI-approach branch -----------------------------------------

    def test_soi_off_is_byte_identical_to_the_soi_lead_contract(self):
        """DEFAULT-OFF IDENTITY (soiNativeLeadSeconds). The sequence a real coast
        reads, against the pre-change contract written out: arm at
        ut + tts - soi_lead, hold while warping, arrive at tts = soi_lead, hand
        to the capped rails last-mile; and no coastLead gate line anywhere."""
        n = mlib.ACTION_WARP_TO_UT
        frames = ((self.UT0, 9000.0, {}),
                  (self.UT0 + 3000.0, 6000.0, dict(warping_to=self.UT0 + 6000.0)),
                  (self.UT0 + 6000.0, 3000.0, {}),
                  (self.UT0 + 6100.0, 2900.0, dict(warp_mode="RAILS", warp_rate=50.0)))
        expected = ([Action(n, self.UT0 + 9000.0 - 3000.0)], [],
                    [Action(mlib.ACTION_SET_RAILS_WARP, 3.0)], [])
        for params in (self._params(), self._params(soiNativeLeadSeconds=0)):
            out = self._drive(params, frames)
            self.assertEqual(list(expected), [o[0] for o in out])
            for _, changes, st in out:
                self.assertEqual("", st.coast_lead_decision)
                self.assertFalse([c for c in changes if c.startswith("coastLead")])

    def test_soi_off_cancels_the_native_warp_once_inside_soi_lead(self):
        """The crawl the key removes: with the key off, a frame inside soi_lead
        hands to rails (cancel, then x50) even though the native warp could
        have carried the craft on."""
        out = self._drive(self._params(), (
            (self.UT0, 9000.0, {}),
            (self.UT0 + 6500.0, 2500.0, dict(warping_to=self.UT0 + 6000.0))))
        self.assertEqual([Action(mlib.ACTION_CANCEL_WARP)], out[1][0])

    def test_soi_armed_warps_natively_to_the_shorter_lead(self):
        out = self._drive(self._params(soiNativeLeadSeconds=400), (
            (self.UT0, 9000.0, {}),
            (self.UT0 + 3000.0, 6000.0, dict(warping_to=self.UT0 + 8600.0)),
            (self.UT0 + 6500.0, 2500.0, dict(warping_to=self.UT0 + 8600.0)),
            (self.UT0 + 8600.0, 400.0, {}),
            (self.UT0 + 8604.0, 396.0, dict(warp_mode="RAILS", warp_rate=50.0))))
        self.assertEqual([Action(mlib.ACTION_WARP_TO_UT, self.UT0 + 8600.0)], out[0][0])
        # Inside soi_lead but outside the native lead: HELD, not cancelled.
        self.assertEqual([], out[1][0])
        self.assertEqual([], out[2][0])
        self.assertEqual(self.UT0 + 8600.0, out[2][2].warp_to_cmd)
        # Arrival at the native lead: the unchanged rails last-mile at the cap.
        self.assertEqual([Action(mlib.ACTION_SET_RAILS_WARP, 3.0)], out[3][0])
        self.assertIsNone(out[3][2].warp_to_cmd)
        self.assertEqual([], out[4][0])
        # One gate line per decision, each naming the lead and its reason.
        gates = [c for o in out for c in o[1] if c.startswith("coastLead")]
        self.assertEqual(2, len(gates), gates)
        self.assertIn("soi:native:Jool lead=400.000 (soi-native)", gates[0])
        self.assertIn("soi:rails:Jool lead=400.000 (soi-native)", gates[1])

    def test_soi_armed_never_runs_two_warp_writers_in_one_frame(self):
        """A frame inside the native lead with the native warp still reported
        active cancels first; the rails factor follows on the next poll."""
        out = self._drive(self._params(soiNativeLeadSeconds=400), (
            (self.UT0, 9000.0, {}),
            (self.UT0 + 8700.0, 300.0, dict(warping_to=self.UT0 + 8600.0)),
            (self.UT0 + 8701.0, 299.0, {})))
        self.assertEqual([Action(mlib.ACTION_CANCEL_WARP)], out[1][0])
        self.assertEqual([Action(mlib.ACTION_SET_RAILS_WARP, 3.0)], out[2][0])

    def test_soi_clamped_lead_targets_the_floor(self):
        params = replace(self._params(), soi_native_lead=100.0)
        out = self._drive(params, ((self.UT0, 9000.0, {}),))
        self.assertEqual([Action(mlib.ACTION_WARP_TO_UT, self.UT0 + 9000.0 - 320.0)],
                         out[0][0])
        self.assertIn("(clamped-to-floor)", out[0][2].coast_lead_decision)

    def test_the_flyby_exit_warp_keeps_soi_lead(self):
        """TARGET-FLYBY's outer-leg warp to the SOI EXIT is not a coast warp
        and keeps soi_lead with the key armed."""
        params = replace(B7_PARAMS, soi_native_lead=500000.0)
        st = _b7_state(mlib.B5_TARGET_FLYBY)
        st = replace(st, params=params)
        _, actions = mlib.b5_decide(st, snap(
            ut=1000.0, body="Duna", altitude=4.0e7, periapsis=1.0e6,
            apoapsis=-1.0, situation="ESCAPING", time_to_soi=1.0e6))
        self.assertEqual([Action(mlib.ACTION_WARP_TO_UT,
                                 1000.0 + 1.0e6 - params.soi_lead)], actions)

    # --- the correction-trigger branch -----------------------------------
    # Round 1's threshold on B26 is 8,000 s, so dt = tts - 8,000.

    def test_trigger_off_is_byte_identical_to_the_soi_lead_contract(self):
        """DEFAULT-OFF IDENTITY (triggerNativeLeadSeconds): native to the trigger
        UT while dt > soi_lead, cancelled at dt == soi_lead, then the
        factor-2-floored rails stair (x1,000 above the approach window, the x50
        cap inside it); no coastLead gate line."""
        frames = ((self.UT0, 20000.0, {}),
                  (self.UT0 + 9000.0, 11000.0, dict(warping_to=self.UT0 + 12000.0)),
                  (self.UT0 + 9001.0, 10999.0, {}),
                  (self.UT0 + 10000.0, 10000.0, dict(warp_mode="RAILS", warp_rate=1000.0)))
        expected = ([Action(mlib.ACTION_WARP_TO_UT, self.UT0 + 12000.0)],
                    [Action(mlib.ACTION_CANCEL_WARP)],
                    [Action(mlib.ACTION_SET_RAILS_WARP, 5.0)],
                    [Action(mlib.ACTION_SET_RAILS_WARP, 3.0)])
        for params in (self._params(), self._params(triggerNativeLeadSeconds=0)):
            out = self._drive(params, frames, rounds_done=1)
            self.assertEqual(list(expected), [o[0] for o in out])
            for _, changes, st in out:
                self.assertEqual("", st.coast_lead_decision)
                self.assertFalse([c for c in changes if c.startswith("coastLead")])

    def test_trigger_off_boundary_is_strictly_greater_than_soi_lead(self):
        p = self._params()
        out = self._drive(p, ((self.UT0, 8000.0 + 3000.5, {}),), rounds_done=1)
        self.assertEqual([Action(mlib.ACTION_WARP_TO_UT, self.UT0 + 3000.5)], out[0][0])
        out = self._drive(p, ((self.UT0, 8000.0 + 3000.0, {}),), rounds_done=1)
        self.assertEqual([Action(mlib.ACTION_SET_RAILS_WARP, 5.0)], out[0][0])

    def test_trigger_armed_boundary_is_strictly_greater_than_the_trigger_lead(self):
        p = self._params(triggerNativeLeadSeconds=30)
        out = self._drive(p, ((self.UT0, 8000.0 + 30.5, {}),), rounds_done=1)
        self.assertEqual([Action(mlib.ACTION_WARP_TO_UT, self.UT0 + 30.5)], out[0][0])
        self.assertIn("trigger:native:r1 lead=30.000 (trigger-native)",
                      out[0][2].coast_lead_decision)
        out = self._drive(p, ((self.UT0, 8000.0 + 30.0, {}),), rounds_done=1)
        # dt 30 -> the floored rails stair: rails_factor_for_time(30) = 2.
        self.assertEqual([Action(mlib.ACTION_SET_RAILS_WARP, 2.0)], out[0][0])
        self.assertIn("trigger:rails:r1", out[0][2].coast_lead_decision)

    def test_trigger_armed_holds_the_native_warp_to_the_trigger(self):
        out = self._drive(self._params(triggerNativeLeadSeconds=30), (
            (self.UT0, 20000.0, {}),
            (self.UT0 + 9000.0, 11000.0, dict(warping_to=self.UT0 + 12000.0)),
            (self.UT0 + 11970.0, 8030.0, dict(warping_to=self.UT0 + 12000.0)),
            (self.UT0 + 11971.0, 8029.0, {})), rounds_done=1)
        self.assertEqual([Action(mlib.ACTION_WARP_TO_UT, self.UT0 + 12000.0)], out[0][0])
        # dt == soi_lead: the OFF lane cancels here; armed, the warp is held.
        self.assertEqual([], out[1][0])
        # dt == the trigger lead: cancel first, the rails stair next poll.
        self.assertEqual([Action(mlib.ACTION_CANCEL_WARP)], out[2][0])
        self.assertEqual([Action(mlib.ACTION_SET_RAILS_WARP, 2.0)], out[3][0])


class ArrivalWindowLeadTests(unittest.TestCase):
    """The arrival-window rule on an armed soiNativeLeadSeconds: while the
    ARRIVAL-QUALITY RE-CORRECTION can still fire, the native warp stops inside
    its window, never at the short lead.

    The decide cells drive the REAL B25 spec params with the lead it flew red
    (2026-10-14_1726: soiNativeLeadSeconds 400, Jool frame, target Laythe, the
    one altitude round flown, tts=473305.727), where the warp ran straight to
    tts=400 and the extra round never looked."""

    UT0 = 28_340_794.162
    TTS = 473_305.727
    B25 = "B25-laythe-orbit.toml"

    def _params(self, lead=400.0):
        mp = _scenario_mission_params(self.B25)
        mp["soiNativeLeadSeconds"] = lead
        return mlib.b5_params_from_dict(mp)

    def _state(self, params, extras=0, rounds_done=1):
        st = mlib._b5_enter(mlib.b5_initial_state(params),
                            mlib.B5_COAST_TO_TARGET, self.UT0 - 100.0, None)
        return replace(st, correction_rounds_done=rounds_done,
                       extra_rounds_done=extras)

    def _snap(self, ut, tts, next_body="Laythe", **kw):
        base = dict(ut=ut, body="Jool", next_body=next_body, time_to_soi=tts,
                    situation="ORBITING", altitude=2.0e7, apoapsis=2.8e7,
                    periapsis=5.8e8, eccentricity=0.9, node_count=0)
        base.update(kw)
        return snap(**base)

    def _drive(self, st, frames):
        out = []
        for ut, tts, kw in frames:
            st, actions = mlib.b5_decide(st, self._snap(ut, tts, **kw))
            out.append((actions, st))
        return out

    # --- the pure rule ----------------------------------------------------

    def test_the_window_lead_is_the_window_top_less_the_retarget_drift(self):
        self.assertEqual(3480.0, mlib.ARRIVAL_WINDOW_NATIVE_LEAD_SECONDS)
        self.assertEqual(mlib.ARRIVAL_RECORRECT_MAX_TTS_SECONDS
                         - mlib.WARP_RETARGET_THRESHOLD_SECONDS,
                         mlib.ARRIVAL_WINDOW_NATIVE_LEAD_SECONDS)
        # The landing band [3,360, 3,600] keeps the debounce + 1 pessimistic
        # frames above the window floor at caps 3 and 4.
        low = (mlib.ARRIVAL_WINDOW_NATIVE_LEAD_SECONDS
               - mlib.WARP_RETARGET_THRESHOLD_SECONDS)
        for cap in (3, 4):
            frame = mlib.COAST_NATIVE_LEAD_FRAME_SECONDS * mlib.RAILS_WARP_RATES[cap]
            self.assertGreater(low - mlib.ARRIVAL_RECORRECT_MIN_TTS_SECONDS,
                               (mlib.ARRIVAL_BAD_DEBOUNCE_FRAMES + 1) * frame, cap)

    def test_the_open_predicate(self):
        p = self._params()
        self.assertTrue(mlib.arrival_recorrect_open(p, False, 0, "Laythe"))
        self.assertTrue(mlib.arrival_recorrect_open(p, False, 1, ""))
        self.assertFalse(mlib.arrival_recorrect_open(p, True, 0, "Laythe"))
        self.assertFalse(mlib.arrival_recorrect_open(
            p, False, mlib.MAX_ARRIVAL_EXTRA_ROUNDS, "Laythe"))
        self.assertFalse(mlib.arrival_recorrect_open(p, False, 0, "Tylo"))
        self.assertFalse(mlib.arrival_recorrect_open(
            replace(p, course_correct_periapsis=0.0), False, 0, "Laythe"))

    def test_the_lead_resolution(self):
        p = self._params()
        # Open: soi_lead 3,000 already sits inside the window.
        self.assertEqual((3000.0, "arrival-window"),
                         mlib.coast_soi_arrival_lead(p, 400.0, "soi-native", True))
        # Closed: the armed lead.
        self.assertEqual((400.0, "soi-native"),
                         mlib.coast_soi_arrival_lead(p, 400.0, "soi-native", False))
        # Unarmed: untouched whatever the window.
        self.assertEqual((3000.0, "default"),
                         mlib.coast_soi_arrival_lead(p, 3000.0, "default", True))
        # A long soi_lead (B20 100,000): the window top.
        b20 = mlib.b5_params_from_dict(_scenario_mission_params("B20-moho-orbit.toml"))
        self.assertEqual((3480.0, "arrival-window"), mlib.coast_soi_arrival_lead(
            b20, *mlib.coast_soi_native_lead(b20), True))
        # A lead already past the window (B21 4,200, B22 10,000): unchanged.
        for spec, lead in (("B21-eeloo-orbit.toml", 4200.0),
                           ("B22-jool-orbit.toml", 10000.0)):
            q = mlib.b5_params_from_dict(_scenario_mission_params(spec))
            self.assertEqual((lead, "soi-native"), mlib.coast_soi_arrival_lead(
                q, *mlib.coast_soi_native_lead(q), True), spec)

    # --- the B25 red shape ------------------------------------------------

    def test_the_b25_red_shape_warps_to_the_window_and_the_extra_round_fires(self):
        bad = -152320.536
        rails = dict(warp_mode="RAILS", warp_rate=50.0)
        out = self._drive(self._state(self._params()), [
            (self.UT0, self.TTS, {}),
            (self.UT0 + self.TTS - 3000.0, 3000.0, dict(next_pe=bad)),
            (self.UT0 + self.TTS - 2800.0, 2800.0, dict(next_pe=bad, **rails)),
            (self.UT0 + self.TTS - 2600.0, 2600.0, dict(next_pe=bad, **rails))])
        # Native warp to tts 3,000 (inside the window), NOT to tts 400.
        self.assertEqual([Action(mlib.ACTION_WARP_TO_UT, self.UT0 + self.TTS - 3000.0)],
                         out[0][0])
        self.assertIn("soi:native:Jool:arrival-window lead=3000.000 (arrival-window)",
                      out[0][1].coast_lead_decision)
        # Inside the window: the arrival look holds 1x (B33's conic goes blind on the
        # first rails frame), and the debounced sub-floor arrival grants the extra
        # round on the third frame.
        self.assertEqual([], out[1][0])
        self.assertEqual(1, out[1][1].arrival_look_frames)
        self.assertEqual(mlib.B5_COAST_TO_TARGET, out[2][1].phase)
        self.assertEqual(mlib.B5_PLAN_CORRECTION, out[3][1].phase)
        self.assertEqual(1, out[3][1].extra_rounds_done)

    def test_extras_exhausted_keeps_the_armed_lead(self):
        """Extras exhausted reads the armed 400 -- exactly the target the red
        run issued (target=28814099.889 at tts=473305.727)."""
        ut = self.UT0 + 400.0
        out = self._drive(self._state(self._params(), extras=mlib.MAX_ARRIVAL_EXTRA_ROUNDS),
                          [(ut, self.TTS, {})])
        self.assertEqual([Action(mlib.ACTION_WARP_TO_UT, ut + self.TTS - 400.0)],
                         out[0][0])
        self.assertAlmostEqual(28814099.889, ut + self.TTS - 400.0, places=3)
        self.assertIn("soi:native:Jool lead=400.000 (soi-native)",
                      out[0][1].coast_lead_decision)

    def test_rounds_pending_keeps_the_armed_lead(self):
        out = self._drive(self._state(self._params(), rounds_done=0),
                          [(self.UT0, self.TTS, dict(altitude=float("nan")))])
        self.assertEqual([Action(mlib.ACTION_WARP_TO_UT, self.UT0 + self.TTS - 400.0)],
                         out[0][0])

    def test_unarmed_is_byte_identical(self):
        out = self._drive(self._state(self._params(lead=0.0)), [(self.UT0, self.TTS, {})])
        self.assertEqual([Action(mlib.ACTION_WARP_TO_UT, self.UT0 + self.TTS - 3000.0)],
                         out[0][0])
        self.assertEqual("", out[0][1].coast_lead_decision)

    def test_an_in_flight_window_warp_is_held_to_the_landing(self):
        """Branch condition, target and clamp read one lead: frames between
        the old 400 and the window lead do not cancel or retarget the warp."""
        target = self.UT0 + self.TTS - 3000.0
        out = self._drive(self._state(self._params()), [
            (self.UT0, self.TTS, {}),
            (self.UT0 + 100000.0, self.TTS - 100000.0, dict(warping_to=target)),
            (target - 50.0, 3050.0, dict(warping_to=target)),
            (target, 3000.0, {})])
        self.assertEqual([], out[1][0])
        self.assertEqual([], out[2][0])
        self.assertEqual(target, out[2][1].warp_to_cmd)
        self.assertEqual([], out[3][0])

    # --- the arrival look ---------------------------------------------------

    def _landed_in_the_window(self, frames, lead=400.0):
        """Frames at 1x from tts 3,000 on, after the window warp landed."""
        ut0 = self.UT0 + self.TTS - 3000.0
        return ut0, self._drive(self._state(self._params(lead)), [
            (self.UT0, self.TTS, {})] + [
            # The altitude moves, or the frozen-telemetry detector ends the walk.
            (ut0 + 0.5 * i, 3000.0 - 0.5 * i, dict(altitude=2.0e7 + 900.0 * i, **kw))
            for i, kw in enumerate(frames)])[1:]

    def test_a_good_arrival_settles_the_window_and_the_warp_resumes_to_the_lead(self):
        """MUTATION: drop the good-streak term from the open test and the approach
        rides the x50 cap for the whole window again."""
        good = dict(next_pe=114_095.5)
        ut0, out = self._landed_in_the_window([good] * 3)
        self.assertEqual([], out[0][0])
        self.assertEqual([], out[1][0])
        self.assertEqual([Action(mlib.ACTION_WARP_TO_UT, ut0 + 3000.0 - 400.0)], out[2][0])
        self.assertIn("soi:native:Jool lead=400.000 (soi-native)",
                      out[2][1].coast_lead_decision)

    def test_a_blind_conic_under_the_resumed_warp_is_held(self):
        good = dict(next_pe=114_095.5)
        ut0, out = self._landed_in_the_window([good] * 3)
        st = out[2][1]
        target = ut0 + 2600.0
        for ut in (ut0 + 100.0, ut0 + 1500.0, target - 5.0):
            st, actions = mlib.b5_decide(st, self._snap(
                ut, float("nan"), next_body="", warping_to=target, warp_mode="RAILS",
                warp_rate=100.0))
            self.assertEqual([], actions)
            self.assertEqual(mlib.ARRIVAL_BAD_DEBOUNCE_FRAMES, st.arrival_good_streak)
        # Landed 400 s out: the capped rails last mile.
        st, actions = mlib.b5_decide(st, self._snap(target, 400.0, next_pe=114_095.5))
        self.assertEqual(mlib.ACTION_SET_RAILS_WARP, actions[0].kind)
        self.assertGreater(actions[0].value, 0.0)

    def test_two_good_frames_and_a_bad_one_start_the_look_again(self):
        good, bad = dict(next_pe=114_095.5), dict(next_pe=-152_320.5)
        _ut0, out = self._landed_in_the_window([good, good, bad, good, good])
        self.assertEqual([[]] * 5, [a for a, _ in out])
        self.assertEqual(2, out[4][1].arrival_good_streak)

    def test_an_arrival_that_never_settles_stops_holding(self):
        """MUTATION: drop the ARRIVAL_LOOK_MAX_FRAMES bound and the coast sits at 1x
        for the whole window."""
        n = mlib.ARRIVAL_LOOK_MAX_FRAMES
        _ut0, out = self._landed_in_the_window([{}] * (n + 1))
        self.assertEqual([[]] * n, [a for a, _ in out[:n]])
        self.assertEqual([Action(mlib.ACTION_SET_RAILS_WARP, 3.0)], out[n][0])

    def test_a_bad_arrival_after_the_settle_still_fires_the_extra_round(self):
        good, bad = dict(next_pe=114_095.5), dict(next_pe=-152_320.5)
        _ut0, out = self._landed_in_the_window([good] * 3 + [bad] * 3)
        self.assertEqual(mlib.B5_PLAN_CORRECTION, out[5][1].phase)
        self.assertEqual((0, 0), (out[5][1].arrival_good_streak,
                                  out[5][1].arrival_look_frames))

    def test_an_unarmed_lane_never_looks(self):
        _ut0, out = self._landed_in_the_window([dict(next_pe=114_095.5)] * 3, lead=0.0)
        self.assertEqual([Action(mlib.ACTION_SET_RAILS_WARP, 3.0)], out[0][0])
        self.assertEqual(0, out[2][1].arrival_good_streak)


class ApproachLatchNativeWarpTests(unittest.TestCase):
    """approachLatchNativeWarp (COAST-TO-TARGET wall time; default off, B20 opts
    in). Once the approach clamp has latched, a blind time_to_soi used to hold
    the rails cap to the boundary; armed, the remembered absolute entry UT
    (ut + tts from the last latched reading of the TARGET's clock) supplies a
    native target instead.

    The decide-level cells drive the REAL B20 spec params (window 200,000, cap
    4 = x100, soiNativeLeadSeconds 600) through the measured shape of the
    2026-10-12_1259 / 2026-10-13_1713 runs: `tts=100001.413 nextBody=Moho` read
    ONCE at UT ~2,780,694, then `tts=nan nextBody=?` for the rest of the
    approach, then the Moho SOI entry at UT ~2,880,722 (21 s after the
    estimate, the slightly-early side)."""

    B20 = "B20-moho-orbit.toml"
    LATCH_UT = 2780694.0
    TTS = 100001.413
    ENTRY = LATCH_UT + TTS          # 2,880,695.413, the remembered estimate
    SOI_UT = 2880722.0              # the measured crossing
    LEAD = 600.0
    CAP = 4

    def _params(self, armed=True):
        # B20's own params (soiNativeLeadSeconds 600 armed since the 2026-10-14
        # ruling) plus the latch it flew with on 2026-10-13/14; the spec leaves the
        # latch unarmed (it never fired), the measured shape is still B20's.
        mp = _scenario_mission_params(self.B20)
        mp["soiNativeLeadSeconds"] = self.LEAD
        mp.pop("approachLatchNativeWarp", None)
        if armed:
            mp["approachLatchNativeWarp"] = True
        return mlib.b5_params_from_dict(mp)

    def _state(self, params):
        st = mlib._b5_enter(mlib.b5_initial_state(params),
                            mlib.B5_COAST_TO_TARGET, self.LATCH_UT - 1000.0, None)
        # Where a real B20 flight is by tts ~ 100k: both trigger rounds flown.
        # Arrival extras EXHAUSTED so the latch cells keep reading the 600 s
        # lead; with an extra left the arrival-window rule lifts it to 3,480
        # (ArrivalWindowLeadTests).
        return replace(st, correction_rounds_done=2,
                       extra_rounds_done=mlib.MAX_ARRIVAL_EXTRA_ROUNDS)

    def _snap(self, i, ut, tts=float("nan"), next_body="", body="Sun", **kw):
        base = dict(ut=ut, time_to_soi=tts, next_body=next_body, body=body,
                    situation="ORBITING", altitude=1.0e10 + i * 1e3,
                    apoapsis=1.0e10 + i * 1e3, periapsis=4.7e9 + i * 1e2,
                    node_count=0)
        base.update(kw)
        return snap(**base)

    def _drive(self, params, frames):
        """``frames`` = [(ut, tts, next_body, body, extra-kwargs)]; returns
        [(actions, state)] per frame."""
        st = self._state(params)
        out = []
        for i, (ut, tts, nb, body, kw) in enumerate(frames):
            st, actions = mlib.b5_decide(st, self._snap(i, ut, tts, nb, body, **kw))
            self.assertFalse(st.done, (ut, st.loss_reason, st.flake_reason))
            out.append((actions, st))
        return out

    def _warping(self, target):
        return dict(warping_to=target, warp_mode="RAILS", warp_rate=100000.0)

    # --- the key, the spec and the pins ----------------------------------

    def test_the_key_defaults_off(self):
        self.assertFalse(mlib.B5Params.__dataclass_fields__[
            "approach_latch_native_warp"].default)
        self.assertFalse(mlib.b5_params_from_dict({}).approach_latch_native_warp)
        self.assertTrue(mlib.b5_params_from_dict(
            {"approachLatchNativeWarp": True}).approach_latch_native_warp)
        self.assertIsNone(mlib.b5_initial_state(self._params()).approach_entry_ut)

    def test_no_spec_arms_the_key(self):
        armed = []
        for name in sorted(os.listdir(os.path.join(HARNESS_ROOT, "scenarios"))):
            if not name.endswith(".toml"):
                continue
            with open(os.path.join(HARNESS_ROOT, "scenarios", name), "rb") as fh:
                mp = tomllib.load(fh).get("driver", {}).get("missionParams", {})
            if mp.get("approachLatchNativeWarp"):
                armed.append(name)
        self.assertEqual([], armed)

    def test_the_specs_that_arm_a_soi_native_lead(self):
        armed = []
        for name in sorted(os.listdir(os.path.join(HARNESS_ROOT, "scenarios"))):
            if not name.endswith(".toml"):
                continue
            with open(os.path.join(HARNESS_ROOT, "scenarios", name), "rb") as fh:
                mp = tomllib.load(fh).get("driver", {}).get("missionParams", {})
            if mp.get("soiNativeLeadSeconds"):
                armed.append(name)
        # B21 / B22 / B26 by measurement; B20, B28 and B30 by the owner ruling of
        # 2026-10-14 ("tests pass and we still catch bugs"). B48 carries B26's
        # relay params verbatim apart from its target (never flown). B47's legs
        # carry it too, one level down (`legs`), which this top-level read skips.
        # The moon-pair forges
        # (2026-11-14) copy their relay source's coast leads verbatim: B43 / B44 /
        # B45 B26's (400 s plus the 30 s trigger lead), B46 B30's (400 s). The lanes that
        # start in the target parent's orbit (B24 / B25 and the lanes that fly their
        # machines) joined on 2026-12-21, once the arrival look let the warp resume on
        # the target approach, their only crossing (TARGET_APPROACH_ONLY).
        # B19 and B29, dropped in 2026-10 for an arrival outside two plain flights, were
        # re-armed on 2026-12-22: flights without it have since moved about as far.
        # SUN-1 flies B25's machine from a Sun orbit, TOF-2 B22's Jool approach (never flown).
        self.assertEqual(["B19-dres-orbit.toml", "B20-moho-orbit.toml",
                          "B21-eeloo-orbit.toml",
                          "B22-jool-orbit.toml", "B24-gilly-orbit.toml",
                          "B25-laythe-orbit.toml", "B26-laythe-vall-transfer.toml",
                          "B28-laythe-jool-return.toml",
                          "B29-jool-kerbin-return.toml",
                          "B30-mun-minmus-transfer.toml",
                          "B33-tylo-orbit.toml", "B34-bop-orbit.toml",
                          "B35-pol-orbit.toml", "B37-eve-gilly-continuation.toml",
                          "B38-jool-laythe-continuation.toml",
                          "B39-jool-vall-continuation.toml",
                          "B40-jool-tylo-continuation.toml",
                          "B41-jool-bop-continuation.toml",
                          "B42-jool-pol-continuation.toml",
                          "B43-vall-tylo-transfer.toml", "B44-laythe-tylo-transfer.toml",
                          "B45-tylo-bop-transfer.toml",
                          "B46-minmus-mun-transfer.toml",
                          "B48-jool-laythe-bop-continuation.toml",
                          "SUN-1-sun-orbit-dres-record.toml",
                          "TOF-2-fast-jool-trip-record.toml"], armed)
        for spec in ("B43-vall-tylo-transfer.toml", "B44-laythe-tylo-transfer.toml",
                     "B45-tylo-bop-transfer.toml"):
            mp = _scenario_mission_params(spec)
            src = _scenario_mission_params("B26-laythe-vall-transfer.toml")
            for key in ("soiNativeLeadSeconds", "triggerNativeLeadSeconds",
                        "soiLeadSeconds", "coastWarpFactor", "approachMaxWarpFactor"):
                self.assertEqual(src[key], mp[key], (spec, key))

    # spec -> (soiNativeLeadSeconds, its mlib floor, the TARGET-approach lead
    # while an arrival extra round is left) under the 2026-10-14 ruling. B28
    # flies no corrections, so its window never opens and the armed lead holds.
    RULING_2026_10_14 = {
        "B20-moho-orbit.toml": (600.0, 520.0, 3480.0),
        "B28-laythe-jool-return.toml": (400.0, 320.0, 400.0),
        "B30-mun-minmus-transfer.toml": (400.0, 320.0, 3000.0),
        # B30 reversed (2026-11-14): the same machine and the same coast leads.
        "B46-minmus-mun-transfer.toml": (400.0, 320.0, 3000.0),
    }

    # Lanes that start in orbit of the target's parent, so their ONLY crossing is the
    # target approach. The 2026-10-14 ruling dropped them: the window lifted the lead
    # back to soiLeadSeconds and left nothing to save. Since the arrival look
    # (2026-12-21) the warp resumes to the armed lead once the arrival reads good.
    TARGET_APPROACH_ONLY = {
        "B24-gilly-orbit.toml": 200.0,
        "B25-laythe-orbit.toml": 400.0,
        "B33-tylo-orbit.toml": 400.0,
        "B34-bop-orbit.toml": 400.0,
        "B35-pol-orbit.toml": 400.0,
        "B37-eve-gilly-continuation.toml": 200.0,
        "B38-jool-laythe-continuation.toml": 400.0,
        "B39-jool-vall-continuation.toml": 400.0,
        "B40-jool-tylo-continuation.toml": 400.0,
        "B41-jool-bop-continuation.toml": 400.0,
        "B42-jool-pol-continuation.toml": 400.0,
    }

    # continuation forge -> the source lane whose machine it flies unchanged
    # (only the fixture, the preamble and the expectations differ).
    CONTINUATION_SOURCES = {
        "B36-duna-ike-continuation.toml": "B23-ike-orbit.toml",
        "B37-eve-gilly-continuation.toml": "B24-gilly-orbit.toml",
        "B38-jool-laythe-continuation.toml": "B25-laythe-orbit.toml",
    }

    def test_the_continuation_forges_fly_their_source_machine_verbatim(self):
        for spec, source in self.CONTINUATION_SOURCES.items():
            with open(os.path.join(HARNESS_ROOT, "scenarios", spec), "rb") as fh:
                forge = tomllib.load(fh)
            with open(os.path.join(HARNESS_ROOT, "scenarios", source), "rb") as fh:
                src = tomllib.load(fh)
            self.assertEqual(src["driver"]["mission"], forge["driver"]["mission"], spec)
            self.assertEqual(_scenario_mission_params(source),
                             _scenario_mission_params(spec), spec)
            mission = [s for s in forge["driver"]["steps"] if s.get("phase") == "mission"]
            src_mission = [s for s in src["driver"]["steps"] if s.get("phase") == "mission"]
            self.assertEqual(src_mission, mission, spec)
            # The resume IS the lane: a DiscardTree would suppress the committed-spawned
            # restore and StartRecording would open a fresh standalone tree.
            cmds = [s.get("cmd") for s in forge["driver"]["steps"]]
            self.assertNotIn("DiscardTree", cmds, spec)
            self.assertNotIn("StopRecording", cmds, spec)
            self.assertIn("StartRecording", cmds, spec)

    def test_the_target_approach_lanes_look_first_then_warp_to_the_lead(self):
        for spec, lead in self.TARGET_APPROACH_ONLY.items():
            p = mlib.b5_params_from_dict(_scenario_mission_params(spec))
            self.assertTrue(p.start_in_orbit, spec)
            self.assertGreater(p.course_correct_periapsis, 0, spec)
            armed = mlib.coast_soi_native_lead(p)
            self.assertEqual((lead, "soi-native"), armed, spec)
            # The arrival still open: the warp stops at soi_lead, inside the window.
            self.assertEqual((p.soi_lead, "arrival-window"),
                             mlib.coast_soi_arrival_lead(p, *armed, True), spec)
            self.assertGreater(p.soi_lead, mlib.ARRIVAL_RECORRECT_MIN_TTS_SECONDS)
            self.assertLess(p.soi_lead, mlib.ARRIVAL_RECORRECT_MAX_TTS_SECONDS)
            # Settled: the armed lead.
            self.assertEqual(armed, mlib.coast_soi_arrival_lead(p, *armed, False), spec)

    def test_the_ruling_lanes_arm_only_the_soi_lead_between_floor_and_soi_lead(self):
        for spec, (lead, floor, target_lead) in self.RULING_2026_10_14.items():
            p = mlib.b5_params_from_dict(_scenario_mission_params(spec))
            self.assertEqual((lead, "soi-native"), mlib.coast_soi_native_lead(p), spec)
            self.assertEqual(target_lead, mlib.coast_soi_arrival_lead(
                p, lead, "soi-native", mlib.arrival_recorrect_open(
                    p, False, 0, p.target_body))[0], spec)
            self.assertLessEqual(target_lead, p.soi_lead, spec)
            self.assertEqual(floor, mlib.soi_native_lead_floor(
                p.approach_max_warp_factor, p.coast_warp_factor), spec)
            self.assertLess(floor, lead, spec)
            self.assertLess(lead, p.soi_lead, spec)
            self.assertEqual((p.soi_lead, "default"),
                             mlib.coast_trigger_native_lead(p), spec)
            self.assertFalse(p.approach_latch_native_warp, spec)
            # B20's round-out hold opted in on 2026-11-06 (owner ruling); the
            # other ruling lanes keep it off.
            self.assertEqual(spec == "B20-moho-orbit.toml",
                             p.circularize_node_wait_warp, spec)

    def test_b21_arms_a_soi_native_lead_above_its_floor_and_no_trigger_lead(self):
        p = mlib.b5_params_from_dict(_scenario_mission_params("B21-eeloo-orbit.toml"))
        self.assertEqual((4200.0, "soi-native"), mlib.coast_soi_native_lead(p))
        self.assertEqual(4120.0, mlib.soi_native_lead_floor(
            p.approach_max_warp_factor, p.coast_warp_factor))
        self.assertLess(4200.0, p.soi_lead)
        self.assertEqual((p.soi_lead, "default"), mlib.coast_trigger_native_lead(p))
        self.assertFalse(p.approach_latch_native_warp)

    def test_b20_arms_the_coast_lead_and_no_latch(self):
        p = mlib.b5_params_from_dict(_scenario_mission_params(self.B20))
        self.assertFalse(p.approach_latch_native_warp)
        self.assertEqual((self.LEAD, "soi-native"), mlib.coast_soi_native_lead(p))

    def test_the_b20_family_schemas_declare_the_keys(self):
        for mission in ("b19_dres_orbit", "b20_moho_orbit", "b21_eeloo_orbit"):
            with open(os.path.join(HARNESS_ROOT, "missions",
                                   mission + ".schema.toml"), "rb") as fh:
                params = tomllib.load(fh)["params"]
            self.assertEqual("bool", params["approachLatchNativeWarp"]["type"], mission)
            for key in ("soiNativeLeadSeconds", "triggerNativeLeadSeconds"):
                self.assertEqual("number", params[key]["type"], (mission, key))
            for key in ("approachLatchNativeWarp", "soiNativeLeadSeconds",
                        "triggerNativeLeadSeconds"):
                self.assertFalse(params[key]["required"], (mission, key))

    # --- (a)-(c) the clamp -----------------------------------------------

    def test_off_latched_blind_frame_is_the_cap_with_no_native_target(self):
        nan = float("nan")
        for entry in ((), (None,)):
            self.assertEqual((self.CAP, None), mlib.approach_warp_clamp(
                nan, self.LATCH_UT + 15.0, self.LEAD, 200000.0, self.CAP, 7,
                None, True, *entry))
            # An existing native target is dropped exactly as before.
            self.assertEqual((self.CAP, None), mlib.approach_warp_clamp(
                nan, self.LATCH_UT + 15.0, self.LEAD, 200000.0, self.CAP, 0,
                self.ENTRY - self.LEAD, True, *entry))

    def test_armed_latched_blind_frame_targets_the_entry_minus_the_lead(self):
        nan = float("nan")
        target = self.ENTRY - self.LEAD
        self.assertEqual((self.CAP, target), mlib.approach_warp_clamp(
            nan, self.LATCH_UT + 15.0, self.LEAD, 200000.0, self.CAP, 7,
            None, True, self.ENTRY))
        # Never LATER than a native target another branch already chose ...
        self.assertEqual((self.CAP, target - 5000.0), mlib.approach_warp_clamp(
            nan, self.LATCH_UT + 15.0, self.LEAD, 200000.0, self.CAP, 0,
            target - 5000.0, True, self.ENTRY))
        # ... and pulled back to it from a later one.
        self.assertEqual((self.CAP, target), mlib.approach_warp_clamp(
            nan, self.LATCH_UT + 15.0, self.LEAD, 200000.0, self.CAP, 0,
            target + 5000.0, True, self.ENTRY))

    def test_armed_inside_the_lead_is_the_cap_with_no_native_target(self):
        nan = float("nan")
        for ut in (self.ENTRY - self.LEAD, self.ENTRY - 1.0, self.ENTRY + 30.0):
            self.assertEqual((self.CAP, None), mlib.approach_warp_clamp(
                nan, ut, self.LEAD, 200000.0, self.CAP, 7, None, True,
                self.ENTRY), ut)

    def test_the_entry_ut_never_acts_on_an_unlatched_or_unarmed_clamp(self):
        nan = float("nan")
        # Unlatched blind frame: fails open, untouched.
        self.assertEqual((7, None), mlib.approach_warp_clamp(
            nan, self.LATCH_UT, self.LEAD, 200000.0, self.CAP, 7, None, False,
            self.ENTRY))
        # Window off: untouched.
        self.assertEqual((7, None), mlib.approach_warp_clamp(
            nan, self.LATCH_UT, self.LEAD, 0.0, self.CAP, 7, None, True,
            self.ENTRY))
        # A readable clock: the entry UT plays no part.
        self.assertEqual(mlib.approach_warp_clamp(
            50000.0, self.LATCH_UT, self.LEAD, 200000.0, self.CAP, 0,
            self.LATCH_UT + 49400.0, True),
            mlib.approach_warp_clamp(
            50000.0, self.LATCH_UT, self.LEAD, 200000.0, self.CAP, 0,
            self.LATCH_UT + 49400.0, True, self.ENTRY))

    # --- (d) remembering, refreshing and clearing the entry UT -----------

    def test_the_entry_ut_state_predicate(self):
        f = mlib.approach_entry_ut_state
        nan = float("nan")
        self.assertEqual(self.ENTRY, f(True, True, self.TTS, "Moho", "Moho",
                                       self.LATCH_UT, None))
        # A fresher reading of the target's clock wins.
        self.assertEqual(self.LATCH_UT + 50.0 + 99990.0, f(
            True, True, 99990.0, "Moho", "Moho", self.LATCH_UT + 50.0, self.ENTRY))
        # Blind, foreign, unread-ut and non-positive readings keep the last one.
        for tts, nb, ut in ((nan, "", self.LATCH_UT), (45901.0, "Mun", self.LATCH_UT),
                            (self.TTS, "Moho", nan), (0.0, "Moho", self.LATCH_UT)):
            self.assertEqual(self.ENTRY, f(True, True, tts, nb, "Moho", ut,
                                           self.ENTRY), (tts, nb, ut))
        # A released latch or an unarmed key holds nothing.
        self.assertIsNone(f(True, False, self.TTS, "Moho", "Moho", self.LATCH_UT,
                            self.ENTRY))
        self.assertIsNone(f(False, True, self.TTS, "Moho", "Moho", self.LATCH_UT,
                            self.ENTRY))

    def test_decide_refreshes_the_entry_ut_and_clears_it_on_arrival(self):
        target = self.ENTRY - self.LEAD
        out = self._drive(self._params(), (
            (self.LATCH_UT, self.TTS, "Moho", "Sun", {}),
            (self.LATCH_UT + 15.0, float("nan"), "", "Sun", self._warping(target)),
            # A fresh reading 50 s later moves the estimate by +20 s (under the
            # 120 s retarget floor, so the running warp is not re-issued).
            (self.LATCH_UT + 5000.0, self.TTS - 5000.0 + 20.0, "Moho", "Sun",
             self._warping(target)),
            (self.LATCH_UT + 6000.0, float("nan"), "", "Sun", self._warping(target)),
            (self.SOI_UT, float("nan"), "", "Moho", {})))
        self.assertEqual(self.ENTRY, out[0][1].approach_entry_ut)
        self.assertEqual(self.ENTRY, out[1][1].approach_entry_ut)
        self.assertAlmostEqual(self.ENTRY + 20.0, out[2][1].approach_entry_ut, places=6)
        self.assertEqual(out[2][1].approach_entry_ut, out[3][1].approach_entry_ut)
        self.assertEqual([], out[2][0])
        self.assertEqual([], out[3][0])
        # The arrival hop releases the latch AND drops the estimate.
        self.assertEqual(mlib.B5_TARGET_FLYBY, out[4][1].phase)
        self.assertFalse(out[4][1].approach_latched)
        self.assertIsNone(out[4][1].approach_entry_ut)

    def test_a_phase_entry_drops_the_entry_ut(self):
        st = replace(self._state(self._params()), approach_latched=True,
                     approach_entry_ut=self.ENTRY)
        entered = mlib._b5_enter(st, mlib.B5_PLAN_CORRECTION, self.LATCH_UT, None)
        self.assertIsNone(entered.approach_entry_ut)

    def test_off_the_entry_ut_is_never_written(self):
        out = self._drive(self._params(armed=False), (
            (self.LATCH_UT, self.TTS, "Moho", "Sun", {}),
            (self.LATCH_UT + 15.0, float("nan"), "", "Sun",
             self._warping(self.ENTRY - self.LEAD))))
        for _, st in out:
            self.assertTrue(st.approach_latched)
            self.assertIsNone(st.approach_entry_ut)

    # --- (e) the measured B20 shape through b5_decide --------------------

    def _b20_shape(self):
        """The measured approach: one finite target reading, then a long blind
        native warp, ONE dropped-warp frame (the game stops warping with the
        clock still blind), the warp resumed, arrival at the native target,
        the capped rails last-mile, the SOI crossing."""
        target = self.ENTRY - self.LEAD
        frames = [(self.LATCH_UT, self.TTS, "Moho", "Sun", {})]
        for i in range(1, 61):
            frames.append((self.LATCH_UT + 15.0 + i * 1500.0, float("nan"), "",
                           "Sun", self._warping(target)))
        drop = len(frames)
        frames.append((self.LATCH_UT + 92000.0, float("nan"), "", "Sun",
                       dict(warp_mode="NONE", warp_rate=1.0)))
        for i in range(1, 41):
            frames.append((self.LATCH_UT + 92000.0 + i * 150.0, float("nan"), "",
                           "Sun", self._warping(target)))
        arrive = len(frames)
        frames.append((target + 0.5, float("nan"), "", "Sun", {}))
        ut = target + 0.5
        while ut + 50.0 < self.SOI_UT:
            ut += 50.0
            frames.append((ut, float("nan"), "", "Sun",
                           dict(warp_mode="RAILS", warp_rate=100.0)))
        frames.append((self.SOI_UT, float("nan"), "", "Moho",
                       dict(warp_mode="RAILS", warp_rate=100.0)))
        return frames, drop, arrive

    def test_the_b20_shape_holds_one_native_warp_and_hands_to_the_cap_in_the_lead(self):
        frames, drop, arrive = self._b20_shape()
        target = self.ENTRY - self.LEAD
        out = self._drive(self._params(), frames)
        warp_to = [Action(mlib.ACTION_WARP_TO_UT, target)]
        # The latch frame arms the native warp at entry - lead.
        self.assertEqual(warp_to, out[0][0])
        self.assertTrue(out[0][1].approach_latched)
        # Every blind frame while warping: HELD, nothing emitted.
        for i in list(range(1, drop)) + list(range(drop + 1, arrive)):
            self.assertEqual([], out[i][0], (i, frames[i][0]))
            self.assertEqual(target, out[i][1].warp_to_cmd, i)
        # The dropped-warp frame RE-ARMS the same absolute target (the bounded
        # self-heal), never a cancel.
        self.assertEqual(warp_to, out[drop][0])
        # Arrival: the native warp is done; the x100 cap flies the lead.
        self.assertEqual([Action(mlib.ACTION_SET_RAILS_WARP, float(self.CAP))],
                         out[arrive][0])
        self.assertIsNone(out[arrive][1].warp_to_cmd)
        self.assertGreaterEqual(frames[arrive][0], self.ENTRY - self.LEAD)
        for i in range(arrive + 1, len(frames) - 1):
            self.assertEqual([], out[i][0], (i, frames[i][0]))
            self.assertEqual(self.CAP, out[i][1].warp_cmd)
        # No thrash: two warp_to_ut issues in the whole approach, no cancel.
        coast = [a for acts, _ in out[:-1] for a in acts]
        self.assertEqual(2, sum(1 for a in coast if a.kind == mlib.ACTION_WARP_TO_UT))
        self.assertFalse([a for a in coast if a.kind == mlib.ACTION_CANCEL_WARP])
        self.assertEqual(2, out[-2][1].phase_warp_issues)
        self.assertLess(out[-2][1].phase_warp_issues, mlib.MAX_PHASE_WARP_ISSUES)
        # The crossing hops to TARGET-FLYBY with the approach state released.
        self.assertEqual(mlib.B5_TARGET_FLYBY, out[-1][1].phase)
        self.assertFalse(out[-1][1].approach_latched)
        self.assertIsNone(out[-1][1].approach_entry_ut)
        # One gate line names the held decision.
        self.assertTrue(any("approach:native-held:Sun" in st.coast_lead_decision
                            for _, st in out))

    def test_the_b20_shape_with_the_key_off_cancels_on_the_dropped_warp(self):
        """The contrast: unarmed, the same dropped-warp frame cancels the warp
        and the latched cap then rails the remaining ~89,000 game s at x100."""
        frames, drop, _ = self._b20_shape()
        out = self._drive(self._params(armed=False), frames[:drop + 2])
        self.assertEqual([Action(mlib.ACTION_WARP_TO_UT, self.ENTRY - self.LEAD)],
                         out[0][0])
        for i in range(1, drop):
            self.assertEqual([], out[i][0], i)
        self.assertEqual([Action(mlib.ACTION_CANCEL_WARP)], out[drop][0])
        self.assertIsNone(out[drop][1].warp_to_cmd)


class B5PreTransferJettisonTests(unittest.TestCase):
    """The optional pre-transfer jettison: armed, it pops an EXACT number of
    stages thrust-safe and then certifies BOTH that a stack separated and that
    the engine now live is the intended one. Unarmed, it does not exist."""

    def _at_orbit(self, params):
        st = mlib.b5_initial_state(params)
        return replace(st, phase=mlib.B5_ORBIT, phase_entry_ut=100.0)

    def test_unarmed_orbit_hands_straight_to_plan_transfer(self):
        """THE REGRESSION GUARD FOR EVERY OTHER LANE: with the default
        jettison_activations = 0 the ORBIT waypoint must behave exactly as it
        did before the phase existed -- straight to PLAN-TRANSFER, emitting the
        target + plan actions, never entering JETTISON."""
        st = self._at_orbit(B11_PARAMS)
        out, actions = mlib.b5_decide(st, snap(ut=200.0, vessel_count=3))
        self.assertEqual(mlib.B5_PLAN_TRANSFER, out.phase)
        self.assertNotIn(mlib.B5_JETTISON, out.phases_reached)
        kinds = [a.kind for a in actions]
        self.assertIn(mlib.ACTION_SET_TARGET_BODY, kinds)

    def test_armed_orbit_enters_jettison_and_cuts_throttle(self):
        """Armed, ORBIT hands to JETTISON instead, baselines the vessel count,
        and the ENTRY action is the thrust-safe throttle cut."""
        st = self._at_orbit(B19_JETTISON_PARAMS)
        out, actions = mlib.b5_decide(st, snap(ut=200.0, vessel_count=3))
        self.assertEqual(mlib.B5_JETTISON, out.phase)
        self.assertEqual(3, out.jettison_baseline_vessel_count)
        self.assertEqual([mlib.ACTION_CUT_THROTTLE], [a.kind for a in actions])

    def test_armed_orbit_baselines_the_part_count_too(self):
        st = self._at_orbit(B19_JETTISON_PARAMS)
        out, _ = mlib.b5_decide(st, snap(ut=200.0, vessel_count=3, part_count=90))
        self.assertEqual(90, out.jettison_baseline_part_count)

    def _jettison_split(self, st, frames):
        for i, (vessels, parts) in enumerate(frames):
            st, _ = mlib.b5_decide(st, snap(
                ut=200.0 + i, vessel_count=vessels, part_count=parts,
                throttle=0.0, apoapsis=700000.0 + i, periapsis=690000.0 + i,
                available_thrust=0.0))
        return st

    def test_jettison_split_is_confirmed_by_the_part_channel(self):
        # The same exposure as BDOCK-1: the pop's own save declutters other
        # vessels, so the count never holds above the baseline.
        k = mlib.BDOCK_SEPARATION_DEBOUNCE
        st = self._in_jettison(baseline=4, jettison_baseline_part_count=90)
        st = self._jettison_split(st, [(5, 60)] + [(2, 60)] * k)
        self.assertTrue(st.jettison_split_confirmed)

    def test_jettison_part_channel_fails_closed(self):
        k = mlib.BDOCK_SEPARATION_DEBOUNCE
        for label, base_parts, parts in (("flat", 90, 90), ("unread", 90, 0),
                                         ("no-baseline", 0, 60),
                                         ("grew", 90, 120)):
            with self.subTest(label):
                st = self._in_jettison(baseline=4,
                                       jettison_baseline_part_count=base_parts)
                st = self._jettison_split(st, [(2, parts)] * (k + 3))
                self.assertFalse(st.jettison_split_confirmed)

    def test_jettison_part_channel_is_off_when_more_than_one_split_is_asked(self):
        # A part drop proves ONE split; it cannot count two.
        k = mlib.BDOCK_SEPARATION_DEBOUNCE
        st = self._in_jettison(baseline=4, jettison_baseline_part_count=90)
        st = replace(st, params=replace(st.params, jettison_min_splits=2))
        st = self._jettison_split(st, [(5, 60)] * (k + 3))
        self.assertFalse(st.jettison_split_confirmed)
        st = self._jettison_split(st, [(6, 60)] * k)
        self.assertTrue(st.jettison_split_confirmed)

    def _in_jettison(self, baseline=3, done=0, **over):
        st = mlib.b5_initial_state(B19_JETTISON_PARAMS)
        return replace(st, phase=mlib.B5_JETTISON, phase_entry_ut=100.0,
                       jettison_baseline_vessel_count=baseline,
                       jettison_activations_done=done,
                       # mirrors the primed entry value in b5_decide
                       jettison_frames_since_pop=mlib.DEFAULT_DEBOUNCE_K, **over)

    def _drive(self, thrust_by_pop, vessel_count_by_pop=None, frames=60):
        """Drive the phase with a thrust reading that DEPENDS on how many pops
        have happened -- i.e. a fake staging stack. Returns (state, pops)."""
        st = self._in_jettison()
        pops = 0
        for i in range(frames):
            thr = thrust_by_pop[min(pops, len(thrust_by_pop) - 1)]
            vc = 3
            if vessel_count_by_pop is not None:
                vc = vessel_count_by_pop[min(pops, len(vessel_count_by_pop) - 1)]
            # apoapsis VARIES per frame on purpose: bit-identical orbit fields
            # across 10 frames trip the frozen-telemetry vessel-lost watchdog,
            # which would end the phase for a reason that has nothing to do with
            # the jettison.
            st, actions = mlib.b5_decide(
                st, snap(ut=200.0 + i, vessel_count=vc, throttle=0.0,
                         apoapsis=700000.0 + i, periapsis=690000.0 + i,
                         available_thrust=thr))
            pops += sum(1 for a in actions if a.kind == mlib.ACTION_ACTIVATE_STAGE)
            if st.done or st.phase == mlib.B5_PLAN_TRANSFER:
                return st, pops
        # Trailing frame past the 600 s phase budget so a phase that can never
        # certify reaches its bounded give-up instead of idling (the budget is
        # GAME seconds; the frames above advance it one second at a time).
        thr = thrust_by_pop[min(pops, len(thrust_by_pop) - 1)]
        vc = 3 if vessel_count_by_pop is None else vessel_count_by_pop[
            min(pops, len(vessel_count_by_pop) - 1)]
        st, _ = mlib.b5_decide(
            st, snap(ut=100.0 + 700.0, vessel_count=vc, throttle=0.0,
                     apoapsis=700500.0, periapsis=690500.0,
                     available_thrust=thr))
        return st, pops

    def test_stops_at_two_pops_when_the_skipper_is_already_live(self):
        """THE REGRESSION THIS PHASE WAS REWRITTEN FOR (B19 flight 1,
        2026-08-11_2215). The 700 km ascent ran the core dry, so autostage had
        already popped it and the park was reached with the SKIPPER live -- only
        TWO stages from the Nerv. The old fixed-count phase would have popped
        four, shedding the transfer stage's own drop tanks and firing the pod
        decoupler. Evidence-driven, it must stop at two.

        Stack, by pops taken: 0 -> Skipper 650 kN (lit, too strong), 1 -> 0 N
        (Skipper dropped), 2 -> Nerv 60 kN (in signature -> STOP)."""
        st, pops = self._drive([650000.0, 0.0, 60000.0],
                               vessel_count_by_pop=[3, 4, 4])
        self.assertEqual(2, pops)
        self.assertEqual(mlib.B5_PLAN_TRANSFER, st.phase)
        self.assertFalse(st.done)

    def test_takes_four_pops_when_the_mainsail_is_still_live(self):
        """The OTHER measured state (B18's 80 km park): the core Mainsail is
        live and four stages separate it from the Nerv. The SAME evidence-driven
        phase must walk all four -- 0 -> Mainsail 1,500 kN, 1 -> 0, 2 -> Skipper
        650 kN, 3 -> 0, 4 -> Nerv 60 kN."""
        st, pops = self._drive([1500000.0, 0.0, 650000.0, 0.0, 60000.0],
                               vessel_count_by_pop=[3, 4, 4, 5, 5])
        self.assertEqual(4, pops)
        self.assertEqual(mlib.B5_PLAN_TRANSFER, st.phase)

    def test_never_pops_past_the_cap(self):
        """The safety rail: a stack that never reaches its signature stops at
        the cap and flakes, rather than walking the whole staging list."""
        st, pops = self._drive([650000.0], vessel_count_by_pop=[4])
        self.assertEqual(4, pops)
        self.assertTrue(st.done)
        self.assertIn("WRONG ONE", st.loss_reason)

    def test_pops_are_spaced_so_the_post_pop_state_is_observed(self):
        """Without the observe-between-pops gate the whole cap would fire in
        consecutive frames and overshoot the intended stage."""
        st = self._in_jettison()
        st, a0 = mlib.b5_decide(st, snap(ut=200.0, vessel_count=3, throttle=0.0,
                                         apoapsis=700000.0, periapsis=690000.0,
                                         available_thrust=650000.0))
        self.assertEqual(1, sum(1 for a in a0 if a.kind == mlib.ACTION_ACTIVATE_STAGE))
        st, a1 = mlib.b5_decide(st, snap(ut=201.0, vessel_count=3, throttle=0.0,
                                         apoapsis=700001.0, periapsis=690001.0,
                                         available_thrust=650000.0))
        self.assertEqual([], [a.kind for a in a1])

    def test_a_pop_is_never_issued_under_thrust_or_with_a_node_pending(self):
        """Thrust-safe gate (the B-DOCK prox-ops rule applied to staging)."""
        st = self._in_jettison()
        out, actions = mlib.b5_decide(
            st, snap(ut=200.0, vessel_count=3, throttle=0.6))
        self.assertEqual([], [a.kind for a in actions])
        self.assertEqual(0, out.jettison_activations_done)
        out2, actions2 = mlib.b5_decide(
            st, snap(ut=200.0, vessel_count=3, throttle=0.0, node_count=1))
        self.assertEqual([], [a.kind for a in actions2])
        self.assertEqual(0, out2.jettison_activations_done)

    def _certify(self, thrust, vessel_count=4, frames=8):
        """Drive a fully-popped JETTISON to its conclusion. The trailing frame
        jumps GAME time past `jettison_timeout` (600 s from the 100.0 entry) so
        a phase that CANNOT certify actually reaches its bounded give-up -- the
        budget is game seconds, and eight one-second frames never reach it."""
        last = self._in_jettison(done=4, jettison_split_confirmed=False)
        for i in range(frames):
            last, _ = mlib.b5_decide(
                last, snap(ut=200.0 + i, vessel_count=vessel_count,
                           apoapsis=700000.0 + i, periapsis=690000.0 + i,
                           throttle=0.0, available_thrust=thrust))
            if last.done or last.phase == mlib.B5_PLAN_TRANSFER:
                return last
        last, _ = mlib.b5_decide(
            last, snap(ut=100.0 + 700.0, vessel_count=vessel_count,
                       apoapsis=700099.0, periapsis=690099.0,
                       throttle=0.0, available_thrust=thrust))
        return last

    def test_certifies_and_advances_when_split_and_the_right_engine_is_lit(self):
        """60 kN (the Nerv) is under the 120 kN signature ceiling -> advance."""
        out = self._certify(60000.0)
        self.assertEqual(mlib.B5_PLAN_TRANSFER, out.phase)
        self.assertFalse(out.done)

    def test_a_heavier_engine_still_lit_is_a_named_failure(self):
        """650 kN (the Skipper) is POSITIVE thrust and would satisfy a naive
        'an engine is lit' check -- the signature ceiling is what catches it,
        and the reason names the actual fault."""
        out = self._certify(650000.0)
        self.assertTrue(out.done)
        self.assertEqual(mlib.MISSION_FLAKE, out.verdict)
        self.assertIn("WRONG ONE", out.loss_reason)

    def test_no_split_is_a_named_failure_distinct_from_no_ignition(self):
        no_split = self._certify(60000.0, vessel_count=3)
        self.assertTrue(no_split.done)
        self.assertIn("no separation observed", no_split.loss_reason)
        no_ign = self._certify(0.0, vessel_count=4)
        self.assertTrue(no_ign.done)
        self.assertIn("nothing is lit", no_ign.loss_reason)

    def test_unread_channels_fail_closed(self):
        """vessel_count defaults 0 and available_thrust defaults NaN; neither
        may ever certify a step."""
        out = self._certify(float("nan"), vessel_count=0)
        self.assertTrue(out.done)
        self.assertFalse(out.jettison_split_confirmed)


class NonFiniteDetailScrubTests(unittest.TestCase):
    """KXRW-RESULT-NAN-DETAIL. AssertionOutcome.to_dict scrubs a non-finite float
    anywhere in the detail (not only the value) to None, the representation the
    value scrub already uses, so every shell's result serializes under
    allow_nan=False; and the failsafe serializer never raises."""

    def test_nested_non_finite_detail_is_scrubbed_to_none(self):
        row = mlib.AssertionOutcome(
            "r", False, float("nan"),
            {"top": float("nan"), "ok": 2.5, "flag": True, "count": 3,
             "nested": {"inf": float("inf"), "list": [1.0, float("-inf"), "x"],
                        "tup": (float("nan"), 4.0)}}).to_dict()
        self.assertIsNone(row["value"])
        self.assertIsNone(row["top"])
        self.assertEqual(2.5, row["ok"])
        self.assertIs(True, row["flag"])
        self.assertEqual(3, row["count"])
        self.assertIsNone(row["nested"]["inf"])
        self.assertEqual([1.0, None, "x"], row["nested"]["list"])
        self.assertEqual((None, 4.0), row["nested"]["tup"])
        # MUTATION: row.update(self.detail) unscrubbed and this raises ValueError.
        text = mlib.serialize_mission_result({"assertions": [row]})
        self.assertNotIn("NaN", text)
        self.assertNotIn("Infinity", text)

    def test_a_clean_detail_is_returned_unchanged_and_not_mutated(self):
        nested = {"window": [1.0, 2.0], "pair": (3.0, 4.0)}
        detail = {"a": 1.0, "nested": nested}
        self.assertIs(detail, mlib.scrub_non_finite(detail))
        dirty = {"a": float("nan"), "nested": nested}
        out = mlib.scrub_non_finite(dirty)
        self.assertIsNot(dirty, out)
        self.assertTrue(math.isnan(dirty["a"]), "the input must not be mutated")
        self.assertIs(nested, out["nested"], "a clean sub-container is shared")

    def test_a_pre_shaped_dict_row_is_scrubbed_too(self):
        result = mlib.build_mission_result(
            mission="m", verdict=mlib.MISSION_ASSERT_FAIL, reason="r",
            phases_reached=[], connect_attempts=1, connected_seconds=1.0,
            rpc_port=50000, assertions=[{"name": "d", "met": False,
                                         "value": None, "ut": float("nan")}],
            wall_seconds=1.0, krpc_client_version="", krpc_server_version="")
        self.assertIsNone(result["assertions"][0]["ut"])
        mlib.serialize_mission_result(result)

    def test_failsafe_is_the_plain_serializer_on_a_clean_result(self):
        result = {"schema": mlib.MISSION_RESULT_SCHEMA, "verdict": mlib.MISSION_OK}
        text, failure = mlib.serialize_mission_result_failsafe(result)
        self.assertIsNone(failure)
        self.assertEqual(mlib.serialize_mission_result(result), text)

    def test_failsafe_writes_the_minimal_result_keeping_verdict_and_ids(self):
        result = {
            "schema": mlib.MISSION_RESULT_SCHEMA, "mission": "kx_rewind_watch",
            "verdict": mlib.MISSION_ASSERT_FAIL, "reason": "vessel lost",
            "phasesReached": ["ROLLOUT", "ASCENT"],
            "connect": {"attempts": 2, "connectedSeconds": float("nan"),
                        "rpcPort": 50000},
            "assertions": [{"name": "a", "met": True, "value": object()},
                           {"name": "b", "met": False, "value": float("nan")}],
            "wallSeconds": float("inf"), "krpcClientVersion": "0.5.4",
            "krpcServerVersion": "0.5.4", "error": "earlier error",
        }
        text, failure = mlib.serialize_mission_result_failsafe(result)
        self.assertIsNotNone(failure)
        self.assertIn("result serialization failed", failure)
        obj = mlib.parse_mission_result(text)
        self.assertEqual(mlib.MISSION_RESULT_SCHEMA, obj["schema"])
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, obj["verdict"])
        self.assertEqual("vessel lost", obj["reason"])
        self.assertEqual(["ROLLOUT", "ASCENT"], obj["phasesReached"])
        self.assertEqual([{"name": "a", "met": True, "value": None},
                          {"name": "b", "met": False, "value": None}],
                         obj["assertions"])
        self.assertIsNone(obj["wallSeconds"])
        self.assertEqual({"attempts": 2, "connectedSeconds": None, "rpcPort": 50000},
                         obj["connect"])
        self.assertTrue(obj["serializationFallback"])
        self.assertTrue(obj["error"].startswith("earlier error\n"))
        self.assertIn(failure, obj["error"])


class PausedClockWatchdogTests(unittest.TestCase):
    """The always-on paused-clock watchdog (todo HARNESS-POST-FLIGHT-DIALOG-STALLS):
    a game reading PAUSED with UT frozen for PAUSED_CLOCK_WALL_SECONDS of wall time
    ends the mission as a vessel loss instead of riding a FlightResultsDialog pause
    to the wall budget (RB-1 2026-09-27_1353 lost about 1,100 s that way)."""

    W = mlib.PAUSED_CLOCK_WALL_SECONDS

    def _drive(self, polls, exempt_at=()):
        """Feed ``polls`` = [(wall, ut, paused), ...] through the pure step the way
        the shell does (the pause read only on a frozen-UT poll, the wall only on
        a paused one). Returns the list of readings."""
        watch = mlib.PausedClockWatch()
        readings = []
        for i, (wall, ut, paused) in enumerate(polls):
            exempt = i in exempt_at
            probed = (paused if not exempt
                      and mlib.paused_clock_needs_probe(watch, ut) else None)
            wall_in = wall if probed is True else float("nan")
            watch, reading = mlib.paused_clock_step(watch, ut, probed, wall_in,
                                                    exempt=exempt)
            readings.append(reading)
        return readings

    @staticmethod
    def _frozen(start_wall, end_wall, ut, paused=True, step=0.5):
        out = []
        t = start_wall
        while t <= end_wall + 1e-9:
            out.append((t, ut, paused))
            t += step
        return out

    def test_trips_after_the_window_paused_with_ut_frozen(self):
        # UT advances to 157.86, then the game pauses: frozen + paused from t=10.
        polls = [(0.0, 150.0, False), (5.0, 155.0, False), (9.5, 157.86, False)]
        polls += self._frozen(10.0, 10.0 + self.W + 1.0, 157.86)
        readings = self._drive(polls)
        tripped = [i for i, r in enumerate(readings) if r.tripped]
        self.assertTrue(tripped, "a 16 s paused frozen run must trip")
        first = readings[tripped[0]]
        self.assertGreaterEqual(first.paused_seconds, self.W)
        self.assertLess(first.paused_seconds, self.W + 0.5)
        self.assertEqual(157.86, first.frozen_ut)
        # Every poll before the window filled stayed quiet.
        self.assertFalse(any(r.tripped for r in readings[:tripped[0]]))

    def test_no_trip_while_ut_advances_even_if_paused_reads_true(self):
        # A paused read with a moving clock is contradictory evidence: never trips.
        polls = [(i * 0.5, 100.0 + i * 0.5, True) for i in range(200)]
        self.assertFalse(any(r.tripped for r in self._drive(polls)))

    def test_no_trip_when_not_paused_even_with_ut_frozen(self):
        # Frozen UT with a running game is the frozen-TELEMETRY class, which the
        # machines' own detector owns; this watchdog keeps out of it.
        polls = self._frozen(0.0, 4 * self.W, 42.0, paused=False)
        self.assertFalse(any(r.tripped for r in self._drive(polls)))

    def test_unread_pause_state_never_trips(self):
        polls = self._frozen(0.0, 4 * self.W, 42.0, paused=None)
        self.assertFalse(any(r.tripped for r in self._drive(polls)))

    def test_one_poll_blip_never_trips_and_a_broken_run_restarts(self):
        # A long frozen stretch whose pause read drops out once every 10 s: no
        # unbroken paused run ever reaches the window.
        polls = []
        t = 0.0
        while t < 4 * self.W:
            dropout = (int(t * 2) % 20) == 19
            polls.append((t, 42.0, not dropout))
            t += 0.5
        self.assertFalse(any(r.tripped for r in self._drive(polls)))
        # A single paused poll alone measures zero seconds.
        watch = mlib.PausedClockWatch(last_ut=42.0)
        _, reading = mlib.paused_clock_step(watch, 42.0, True, 100.0)
        self.assertFalse(reading.tripped)
        self.assertEqual(0.0, reading.paused_seconds)

    def test_the_first_poll_at_a_new_ut_cannot_start_a_run(self):
        # The run starts on the SECOND poll at the frozen UT, so a pause read on
        # the poll that first sees the value buys nothing.
        watch = mlib.PausedClockWatch(last_ut=10.0)
        watch, reading = mlib.paused_clock_step(watch, 11.0, True, 0.0)
        self.assertIsNone(watch.paused_since)
        self.assertEqual(0.0, reading.paused_seconds)
        self.assertFalse(mlib.paused_clock_needs_probe(mlib.PausedClockWatch(), 11.0))
        self.assertTrue(mlib.paused_clock_needs_probe(watch, 11.0))
        self.assertFalse(mlib.paused_clock_needs_probe(watch, 11.5))
        self.assertFalse(mlib.paused_clock_needs_probe(watch, float("nan")))

    def test_ut_moving_backwards_rearms(self):
        polls = self._frozen(0.0, self.W - 1.0, 500.0)
        polls += self._frozen(self.W - 0.5, 2 * self.W - 2.0, 20.0)  # a rewind
        self.assertFalse(any(r.tripped for r in self._drive(polls)))

    def test_seam_in_flight_exemption_rearms_the_watch(self):
        # Exempt every 20th poll (the shell re-arms after each seam step and
        # exempts while it owns the pause): the window never fills.
        polls = self._frozen(0.0, 4 * self.W, 42.0)
        exempt = set(range(0, len(polls), 20))
        self.assertFalse(any(r.tripped for r in self._drive(polls, exempt_at=exempt)))
        # An exempt poll returns a fresh watch and a non-tripping reading even
        # when the window would otherwise be full.
        full = mlib.PausedClockWatch(last_ut=42.0, paused_since=0.0)
        watch, reading = mlib.paused_clock_step(full, 42.0, True, 100.0, exempt=True)
        self.assertEqual(mlib.PausedClockWatch(), watch)
        self.assertFalse(reading.tripped)
        _, reading = mlib.paused_clock_step(full, 42.0, True, 100.0)
        self.assertTrue(reading.tripped)

    def test_rearm_kinds_are_the_two_seam_actions(self):
        self.assertEqual(
            frozenset((mlib.ACTION_PARSEK_COMMIT_TREE, mlib.ACTION_PARSEK_SEAM_COMMAND)),
            mlib.PAUSED_CLOCK_REARM_ACTION_KINDS)

    def test_non_finite_inputs_are_no_evidence(self):
        full = mlib.PausedClockWatch(last_ut=42.0, paused_since=0.0)
        watch, reading = mlib.paused_clock_step(full, float("nan"), True, 100.0)
        self.assertFalse(reading.tripped)
        self.assertEqual(mlib.PausedClockWatch(), watch)
        watch, reading = mlib.paused_clock_step(full, 42.0, True, float("nan"))
        self.assertFalse(reading.tripped)
        self.assertIsNone(watch.paused_since)

    def test_reason_names_the_pause_and_leads_with_vessel_lost(self):
        reading = mlib.PausedClockReading(tripped=True, frozen_ut=157.86,
                                          paused_seconds=15.2)
        reason = mlib.format_paused_clock_reason("DESCENT", reading)
        self.assertTrue(reason.startswith("vessel-lost (paused-clock: "))
        for token in ("PAUSED", "157.860", "15 wall-s", "limit 15",
                      "FlightResultsDialog", "in phase DESCENT"):
            self.assertIn(token, reason)

    def test_terminal_is_the_vessel_lost_assert_fail(self):
        # A machine with a loss channel ends like its own vessel-lost terminal,
        # and resolve_flight_verdict returns the reason verbatim even over
        # assertions the frozen telemetry would satisfy.
        state = mlib.b1_initial_state(B1_PARAMS)
        reason = "vessel-lost (paused-clock: test)"
        end = mlib.paused_clock_terminal(state, reason)
        self.assertTrue(end.done)
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, end.verdict)
        self.assertEqual(reason, end.loss_reason)
        met = [mlib.AssertionOutcome(name="x", met=True, value=1.0)]
        self.assertEqual((mlib.MISSION_ASSERT_FAIL, reason),
                         mlib.resolve_flight_verdict(end, met))

    def test_terminal_without_a_loss_channel_is_a_named_flake(self):
        # M3 is the one machine state with no loss_reason; it must never fall
        # through to assertion grading.
        self.assertNotIn("loss_reason", {f.name for f in fields(mlib.M3State)})

        @dataclass(frozen=True)
        class _NoLoss:
            phase: str = "HOLD"
            verdict: Optional[str] = None
            flake_phase: Optional[str] = None
            flake_reason: Optional[str] = None
            done: bool = False

        end = mlib.paused_clock_terminal(_NoLoss(), "vessel-lost (paused-clock: t)")
        self.assertTrue(end.done)
        self.assertEqual(mlib.MISSION_FLAKE, end.verdict)
        self.assertEqual("HOLD", end.flake_phase)
        met = [mlib.AssertionOutcome(name="x", met=True, value=1.0)]
        self.assertEqual((mlib.MISSION_FLAKE, "vessel-lost (paused-clock: t)"),
                         mlib.resolve_flight_verdict(end, met))


class FlameoutCorrectedAvailableThrustTests(unittest.TestCase):
    """HARNESS-KRPC-FLAMEOUT-BLIND-BAND: kRPC 0.5.4 keeps reporting the full
    available thrust of an engine KSP has flamed out while its propellant
    residual sits between ModuleEngines' 10%-of-a-frame flameout threshold and
    kRPC's 0.02 HasFuel threshold (B16 2026-10-12: Mainsail flamed out with
    0.052 LF left, avThr stayed 1500000, the watchdog never staged). The
    corrected measurement must read 0.0 there, and must fall back to the raw
    reading (never to 0.0) whenever the evidence is missing."""

    MAINSAIL = 1_500_000.0

    def test_status_parse_matches_the_stock_flameout_string(self):
        self.assertTrue(mlib.engine_status_is_flameout("Flame-Out!"))
        self.assertTrue(mlib.engine_status_is_flameout(" flame out "))
        for other in ("Nominal", "Off", "Occluded", "", None, 0,
                      "LiquidFuel deprived"):
            self.assertFalse(mlib.engine_status_is_flameout(other), other)

    def test_flamed_out_core_reads_exactly_zero(self):
        thrust, excluded = mlib.corrected_available_thrust(
            self.MAINSAIL, 0.0,
            [("RE-M3 Mainsail", True, self.MAINSAIL, True)])
        self.assertEqual(thrust, 0.0)
        self.assertEqual(excluded, ["RE-M3 Mainsail"])

    def test_only_flamed_engines_are_removed(self):
        thrust, excluded = mlib.corrected_available_thrust(
            self.MAINSAIL + 60_000.0, 0.0,
            [("Mainsail", True, self.MAINSAIL, True),
             ("Terrier", True, 60_000.0, False),
             ("Poodle", False, 250_000.0, False)])
        self.assertEqual(thrust, 60_000.0)
        self.assertEqual(excluded, ["Mainsail"])

    def test_inactive_flamed_engine_is_ignored(self):
        # kRPC's vessel total sums ACTIVE engines only; an inactive one is
        # not in the raw reading, so it is never "removed" from it.
        raw = 60_000.0
        self.assertEqual(
            mlib.corrected_available_thrust(
                raw, 0.0, [("Mainsail", False, self.MAINSAIL, True),
                           ("Terrier", True, raw, False)]),
            (raw, []))

    def test_no_flameout_returns_the_raw_reading_unchanged(self):
        raw = 1_499_999.75
        self.assertEqual(
            mlib.corrected_available_thrust(
                raw, 0.0, [("Mainsail", True, 1_500_000.0, False)]),
            (raw, []))

    def test_a_thrusting_vessel_is_never_corrected(self):
        self.assertEqual(
            mlib.corrected_available_thrust(
                self.MAINSAIL, 1_200_000.0,
                [("Mainsail", True, self.MAINSAIL, True)]),
            (self.MAINSAIL, []))

    def test_missing_evidence_falls_back_to_raw_never_zero(self):
        engines = [("Mainsail", True, self.MAINSAIL, True)]
        nan = float("nan")
        for raw, vthr, eng in (
                (self.MAINSAIL, 0.0, None),          # probe failed
                (self.MAINSAIL, nan, engines),       # thrust unread
                (self.MAINSAIL, 0.0,                 # per-engine NaN
                 [("Mainsail", True, nan, True)]),
                (self.MAINSAIL, 0.0, [("bad",)])):   # malformed tuple
            thrust, excluded = mlib.corrected_available_thrust(raw, vthr, eng)
            self.assertEqual(thrust, raw)
            self.assertEqual(excluded, [])
        thrust, excluded = mlib.corrected_available_thrust(nan, 0.0, engines)
        self.assertTrue(math.isnan(thrust))
        self.assertEqual(mlib.corrected_available_thrust(0.0, 0.0, engines),
                         (0.0, []))

    def test_corrected_reading_drives_the_mid_burn_watchdog(self):
        # The B16 shape: TRANSFER-BURN, executor throttle collapsed to 0,
        # node still pending after a burn ran (mid_burn). With the corrected
        # 0.0 the watchdog stages; with the raw 1.5 MN it never did.
        corrected, _ = mlib.corrected_available_thrust(
            self.MAINSAIL, 0.0, [("Mainsail", True, self.MAINSAIL, True)])
        state = _b5_state(mlib.B5_TRANSFER_BURN, planned_node_count=1)
        frame = snap(ut=10.0, body="Kerbin", node_count=1, node_dv=527.4,
                     throttle=0.0, available_thrust=corrected)
        actions = []
        for _ in range(mlib.FLAMEOUT_DEBOUNCE_FRAMES):
            state, actions = mlib._b5_flameout_stage(state, frame, mid_burn=True)
        self.assertEqual(actions, [Action(mlib.ACTION_ACTIVATE_STAGE)])
        state = _b5_state(mlib.B5_TRANSFER_BURN, planned_node_count=1)
        raw_frame = replace(frame, available_thrust=self.MAINSAIL)
        for _ in range(mlib.FLAMEOUT_DEBOUNCE_FRAMES + 2):
            state, actions = mlib._b5_flameout_stage(
                state, raw_frame, mid_burn=True)
            self.assertEqual(actions, [])


class DockTransferSideTests(unittest.TestCase):
    """BDOCK-FIXTURE-TRANSFER-INVERTED: the transfer sides come from the part lists
    read before the merge, and the direction names the source side."""

    S = mlib.DOCK_SIDE_STATION
    T = mlib.DOCK_SIDE_TRANSPORT

    def test_classify_dock_side(self):
        self.assertEqual(mlib.classify_dock_side(True, False), self.S)
        self.assertEqual(mlib.classify_dock_side(False, True), self.T)
        self.assertIsNone(mlib.classify_dock_side(True, True))
        self.assertIsNone(mlib.classify_dock_side(False, False))

    # bdock-recorded at the dock: station LF 720/720, transport LF 704.23/720. The
    # station rows come FIRST in the merged part list, the order that hid the bug.
    BDOCK_LF = [(S, 720.0, 720.0), (T, 704.23, 720.0)]

    def test_deliver_takes_from_the_transport_into_the_station(self):
        self.assertEqual(
            mlib.pick_dock_transfer_parts(self.BDOCK_LF, mlib.TRANSFER_DIR_DELIVER),
            (0, 1))

    def test_pickup_takes_from_the_station_into_the_transport(self):
        self.assertEqual(
            mlib.pick_dock_transfer_parts(self.BDOCK_LF, mlib.TRANSFER_DIR_PICKUP),
            (0, 1))

    def test_row_order_does_not_flip_the_sides(self):
        rows = list(reversed(self.BDOCK_LF))
        for direction in (mlib.TRANSFER_DIR_DELIVER, mlib.TRANSFER_DIR_PICKUP):
            with self.subTest(direction=direction):
                self.assertEqual(mlib.pick_dock_transfer_parts(rows, direction), (1, 0))

    def test_destination_prefers_a_part_with_room(self):
        rows = [(self.S, 720.0, 720.0), (self.S, 10.0, 360.0), (self.T, 704.23, 720.0)]
        self.assertEqual(
            mlib.pick_dock_transfer_parts(rows, mlib.TRANSFER_DIR_DELIVER), (1, 2))

    def test_a_full_destination_is_still_picked_never_the_other_side(self):
        rows = [(self.S, 720.0, 720.0), (self.T, 704.23, 720.0), (self.T, 0.0, 360.0)]
        self.assertEqual(
            mlib.pick_dock_transfer_parts(rows, mlib.TRANSFER_DIR_DELIVER), (0, 1))

    def test_an_empty_source_or_missing_side_resolves_nothing(self):
        self.assertIsNone(mlib.pick_dock_transfer_parts(
            [(self.S, 720.0, 720.0), (self.T, 0.0, 720.0)], mlib.TRANSFER_DIR_DELIVER))
        self.assertIsNone(mlib.pick_dock_transfer_parts(
            [(self.T, 704.23, 720.0)], mlib.TRANSFER_DIR_DELIVER))
        self.assertIsNone(mlib.pick_dock_transfer_parts([], mlib.TRANSFER_DIR_PICKUP))

    def test_unknown_side_parts_are_never_picked(self):
        rows = [(None, 720.0, 720.0), (self.T, 704.23, 720.0)]
        self.assertIsNone(
            mlib.pick_dock_transfer_parts(rows, mlib.TRANSFER_DIR_DELIVER))


if __name__ == "__main__":
    unittest.main()
