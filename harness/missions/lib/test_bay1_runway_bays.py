"""Unit cells for the BAY-1 lane (mission `bay1_runway_bays`, D7 `bays`).

Guards the machine's five ways of being silently wrong:
  1. staging anything before the rolled-out craft reads back as the active vessel;
  2. firing the stage click (the auto-record trigger) without brakes and zero
     throttle, or opening a bay before the plane stopped outside the 50 m launch-site
     circle (a flight that never leaves it replays with no ghost);
  3. treating a mid-cycle vessel loss as anything but a failure;
  4. a taxi that does not start, veers off, is too slow or does not stop passing on;
  5. a schema / params / shell drift (every param the machine reads must be a key
     the schema declares, derived by an AST walk, not a hand-copied list).

NO krpc, NO KSP, NO network.
"""

import ast
import math
import os
import sys
import tomllib
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
_MISSIONS = os.path.dirname(_HERE)
if _MISSIONS not in sys.path:
    sys.path.insert(0, _MISSIONS)
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import mlib  # noqa: E402

SCHEMA = os.path.join(_MISSIONS, "bay1_runway_bays.schema.toml")
SHELL = os.path.join(_MISSIONS, "bay1_runway_bays.py")


def params(**kw):
    base = {"craftName": "Mallard", "recordSettleFrames": 3, "bayHoldFrames": 4,
            "rolloutFrames": 20}
    base.update(kw)
    return mlib.bay1_params_from_dict(base)


START_LAT, START_LON = -0.048685, -74.724506
M_PER_DEG = math.pi * 600000.0 / 180.0


def snap(**kw):
    return mlib.TelemetrySnapshot(**kw)


def pad(ut=100.0, name="Mallard", east=0.0, north=0.0, speed=0.0, heading=90.0,
        situation="PRE_LAUNCH"):
    return snap(ut=ut, situation=situation, vessel_name=name, heading=heading,
                latitude=START_LAT + north / M_PER_DEG,
                longitude=START_LON + east / M_PER_DEG, surface_speed=speed)


def kinds(actions):
    return [a.kind for a in actions]


def run_to_arm(st):
    st, acts = mlib.bay1_decide(st, snap(vessel_lost=True))
    assert kinds(acts) == [mlib.ACTION_LAUNCH_VESSEL]
    st, _ = mlib.bay1_decide(st, pad())
    st, _ = mlib.bay1_decide(st, pad())
    assert st.phase == mlib.BAY1_ARM
    return st


def run_to_roll(st, ut=110.0):
    """Stage at ``ut``; the brake release falls 1.5 s later (3 settle frames)."""
    st = run_to_arm(st)
    st, _ = mlib.bay1_decide(st, pad(ut=ut))
    acts = []
    while st.phase == mlib.BAY1_RECORD_SETTLE:
        ut += 0.5
        st, acts = mlib.bay1_decide(st, pad(ut=ut))
    assert st.phase == mlib.BAY1_ROLL
    return st, acts


class Plane:
    """A crude Mallard on wheels: thrust follows the throttle with a lag, the brakes
    stop it, the nose wheel turns it (kRPC: +1 steers left)."""

    def __init__(self, drift=0.0):
        self.ut, self.east, self.north, self.v = 100.0, 0.0, 0.0, 0.0
        self.heading, self.drift = 90.0, drift
        self.throttle = self.thrust = self.steer = 0.0
        self.brakes = True
        self.bays = []

    def apply(self, actions):
        for a in actions:
            if a.kind in (mlib.ACTION_SET_THROTTLE, mlib.ACTION_CUT_THROTTLE):
                self.throttle = a.value
            elif a.kind == mlib.ACTION_SET_BRAKES:
                self.brakes = a.value != 0.0
            elif a.kind == mlib.ACTION_SET_WHEEL_STEERING:
                self.steer = a.value
            elif a.kind == mlib.ACTION_SET_CARGO_BAYS:
                self.bays.append((self.ut, a.value, self.v, self.east))

    def step(self, dt=0.5):
        self.ut += dt
        self.thrust += (self.throttle - self.thrust) * dt / 3.0
        acc = 3.9 * self.thrust - (4.0 if self.brakes else 0.1)
        self.v = max(0.0, self.v + acc * dt)
        if self.v > 0.0:
            self.heading += (self.drift - 10.0 * self.steer) * dt
        h = math.radians(self.heading)
        self.east += self.v * math.sin(h) * dt
        self.north += self.v * math.cos(h) * dt

    def snapshot(self):
        return pad(ut=self.ut, east=self.east, north=self.north, speed=self.v,
                   heading=self.heading,
                   situation="PRE_LAUNCH" if self.v == 0.0 and self.east == 0.0 else "LANDED")


def fly(plane, **kw):
    st = mlib.bay1_initial_state(params(**kw))
    st, acts = mlib.bay1_decide(st, snap(vessel_lost=True))
    for _ in range(600):
        st, acts = mlib.bay1_decide(st, plane.snapshot())
        plane.apply(acts)
        if st.done:
            break
        plane.step()
    return st


class RolloutGateTests(unittest.TestCase):
    def test_first_frame_launches_the_craft_on_the_runway(self):
        st = mlib.bay1_initial_state(params())
        st, acts = mlib.bay1_decide(st, snap(vessel_lost=True))
        self.assertEqual([mlib.ACTION_LAUNCH_VESSEL], kinds(acts))
        self.assertEqual("Mallard", acts[0].text)
        self.assertEqual("Runway", acts[0].launch_site)

    def test_empty_craft_name_flakes_before_launching(self):
        st = mlib.bay1_initial_state(params(craftName=""))
        st, acts = mlib.bay1_decide(st, snap())
        self.assertEqual([], acts)
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)

    def test_reload_frames_and_a_wrong_vessel_never_settle(self):
        st = mlib.bay1_initial_state(params())
        st, _ = mlib.bay1_decide(st, snap(vessel_lost=True))
        for s in (snap(vessel_lost=True), pad(name="GS1 Auto-Chute Booster"),
                  snap(situation="LANDED", vessel_name="Mallard"), pad(name="")):
            st, acts = mlib.bay1_decide(st, s)
            self.assertEqual([], acts)
            self.assertEqual(mlib.BAY1_ROLLOUT, st.phase)
            self.assertIsNone(st.verdict)

    def test_debounce_needs_consecutive_settled_frames(self):
        st = mlib.bay1_initial_state(params())
        st, _ = mlib.bay1_decide(st, snap(vessel_lost=True))
        st, _ = mlib.bay1_decide(st, pad())
        st, _ = mlib.bay1_decide(st, snap(vessel_lost=True))  # streak reset
        self.assertEqual(mlib.BAY1_ROLLOUT, st.phase)
        st, _ = mlib.bay1_decide(st, pad())
        st, _ = mlib.bay1_decide(st, pad())
        self.assertEqual(mlib.BAY1_ARM, st.phase)
        self.assertTrue(st.rollout_ready_observed)

    def test_rollout_give_up_is_a_named_flake(self):
        st = mlib.bay1_initial_state(params(rolloutFrames=3))
        st, _ = mlib.bay1_decide(st, snap(vessel_lost=True))
        for _ in range(5):
            st, _ = mlib.bay1_decide(st, snap(vessel_lost=True))
            if st.done:
                break
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertEqual(mlib.BAY1_ROLLOUT, st.flake_phase)
        self.assertIn("never read back", st.flake_reason)


class CycleTests(unittest.TestCase):
    def test_arm_brakes_and_zeroes_throttle_before_the_stage_click(self):
        st = run_to_arm(mlib.bay1_initial_state(params()))
        st, acts = mlib.bay1_decide(st, pad(ut=110.0))
        self.assertEqual([mlib.ACTION_SET_BRAKES, mlib.ACTION_SET_THROTTLE,
                          mlib.ACTION_ACTIVATE_STAGE], kinds(acts))
        self.assertEqual(1.0, acts[0].value)
        self.assertEqual(0.0, acts[1].value)
        self.assertEqual("PRE_LAUNCH", st.stage_situation)
        self.assertEqual(mlib.BAY1_RECORD_SETTLE, st.phase)

    def test_full_cycle_taxies_out_stops_then_opens_and_closes(self):
        for drift in (0.0, -1.0, 1.0):
            with self.subTest(drift=drift):
                plane = Plane(drift)
                st = fly(plane)
                self.assertIsNone(st.verdict, st.flake_reason)
                self.assertEqual(mlib.BAY1_DONE, st.phase)
                self.assertEqual(mlib.BAY1_PHASES, st.phases_reached)
                self.assertEqual([1.0, 0.0], [b[1] for b in plane.bays])
                for ut, _, speed, east in plane.bays:
                    self.assertLess(speed, 0.5)
                    self.assertGreater(east, 140.0)
                self.assertAlmostEqual(2.0, plane.bays[1][0] - plane.bays[0][0])
                self.assertTrue(plane.brakes)
                self.assertLess(st.max_speed_seen, 16.0)
                outcomes = mlib.evaluate_bay1_assertions([], st.params, st)
                self.assertTrue(all(o.met for o in outcomes), [o.to_dict() for o in outcomes])
                self.assertEqual(mlib.MISSION_OK, mlib.resolve_flight_verdict(st, outcomes)[0])

    def test_dark_channel_at_arm_never_stages(self):
        st = run_to_arm(mlib.bay1_initial_state(params()))
        dark = snap(ut=110.0, situation="PRE_LAUNCH", vessel_name="Mallard")
        for _ in range(mlib.BAY1_CHANNEL_FRAMES + 1):
            st, acts = mlib.bay1_decide(st, dark)
            self.assertEqual([], acts)
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertIn("read_aircraft", st.flake_reason)

    def test_vessel_loss_mid_cycle_is_an_assert_fail(self):
        st = run_to_arm(mlib.bay1_initial_state(params()))
        st, _ = mlib.bay1_decide(st, pad())
        st, acts = mlib.bay1_decide(st, snap(vessel_lost=True))
        self.assertEqual([], acts)
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict)
        self.assertIn(mlib.BAY1_RECORD_SETTLE, st.loss_reason)

    def test_staging_off_prelaunch_fails_the_assertion_row(self):
        st = run_to_arm(mlib.bay1_initial_state(params()))
        st, _ = mlib.bay1_decide(st, snap(ut=110.0, situation="LANDED", vessel_name="Mallard"))
        outcomes = {o.name: o for o in mlib.evaluate_bay1_assertions([], st.params, st)}
        self.assertFalse(outcomes["stagedAtPrelaunch"].met)

    def test_unfinished_machine_fails_bays_cycled(self):
        outcomes = {o.name: o for o in mlib.evaluate_bay1_assertions([], params(), None)}
        self.assertFalse(outcomes["baysCycled"].met)
        self.assertFalse(outcomes["rolloutObserved"].met)

    def test_done_is_idempotent(self):
        st = run_to_arm(mlib.bay1_initial_state(params()))
        st = st.__class__(**{**st.__dict__, "done": True})
        st2, acts = mlib.bay1_decide(st, pad())
        self.assertIs(st, st2)
        self.assertEqual([], acts)


class TaxiGuardTests(unittest.TestCase):
    STOPPED = [mlib.ACTION_CUT_THROTTLE, mlib.ACTION_SET_BRAKES,
               mlib.ACTION_SET_WHEEL_STEERING]

    def assert_gave_up(self, st, acts, phase, text):
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
        self.assertEqual(phase, st.flake_phase)
        self.assertIn(text, st.flake_reason)
        self.assertEqual(self.STOPPED, kinds(acts))
        self.assertEqual([0.0, 1.0, 0.0], [a.value for a in acts])

    def test_release_takes_the_brakes_off_under_the_throttle_cap(self):
        st, acts = run_to_roll(mlib.bay1_initial_state(params()))
        self.assertEqual([mlib.ACTION_SET_BRAKES, mlib.ACTION_SET_WHEEL_STEERING,
                          mlib.ACTION_SET_THROTTLE], kinds(acts))
        self.assertEqual([0.0, 0.0, 0.4], [a.value for a in acts])

    def test_governor(self):
        p = params()
        self.assertEqual(0.4, mlib.bay1_throttle_command(p, 0.0))
        self.assertAlmostEqual(0.18, mlib.bay1_throttle_command(p, 9.0))
        self.assertEqual(0.0, mlib.bay1_throttle_command(p, 13.0))
        self.assertEqual(0.0, mlib.bay1_throttle_command(p, float("nan")))

    def test_a_roll_that_does_not_start_is_named(self):
        st, _ = run_to_roll(mlib.bay1_initial_state(params()))
        st, acts = mlib.bay1_decide(st, pad(ut=st.release_ut + 20.0, east=1.0))
        self.assertIsNone(st.verdict)
        st, acts = mlib.bay1_decide(st, pad(ut=st.release_ut + 20.5, east=1.0))
        self.assert_gave_up(st, acts, mlib.BAY1_ROLL, "did not start")

    def test_heading_and_sideways_limits_are_named(self):
        for kw, text in ((dict(heading=98.5), "heading error -8.5"),
                         (dict(heading=81.5), "heading error +8.5"),
                         (dict(north=16.0), "-16.0 m sideways"),
                         (dict(north=-16.0), "+16.0 m sideways")):
            with self.subTest(**kw):
                st, _ = run_to_roll(mlib.bay1_initial_state(params()))
                st, acts = mlib.bay1_decide(
                    st, pad(ut=st.release_ut + 5.0, east=60.0, speed=10.0, **kw))
                self.assert_gave_up(st, acts, mlib.BAY1_ROLL, "veered off")
                self.assertIn(text, st.flake_reason)

    def test_steering_is_against_the_drift(self):
        for heading, sign in ((87.0, -1.0), (93.0, 1.0)):  # kRPC: +1 steers left
            st, _ = run_to_roll(mlib.bay1_initial_state(params()))
            st, acts = mlib.bay1_decide(
                st, pad(ut=st.release_ut + 5.0, east=30.0, speed=8.0, heading=heading))
            steer = [a.value for a in acts if a.kind == mlib.ACTION_SET_WHEEL_STEERING]
            self.assertEqual(1, len(steer))
            self.assertGreater(steer[0] * sign, 0.0)

    def test_a_roll_out_of_time_is_named(self):
        st, _ = run_to_roll(mlib.bay1_initial_state(params()))
        st, acts = mlib.bay1_decide(st, pad(ut=st.release_ut + 45.5, east=100.0, speed=2.0))
        self.assert_gave_up(st, acts, mlib.BAY1_ROLL, "did not reach 150 m")

    def test_a_plane_that_does_not_stop_is_named(self):
        st, _ = run_to_roll(mlib.bay1_initial_state(params()))
        st, acts = mlib.bay1_decide(st, pad(ut=st.release_ut + 20.0, east=151.0, speed=11.0))
        self.assertEqual(mlib.BAY1_STOP, st.phase)
        self.assertEqual(self.STOPPED, kinds(acts))
        st, acts = mlib.bay1_decide(st, pad(ut=st.cut_ut + 20.5, east=300.0, speed=3.0))
        self.assert_gave_up(st, acts, mlib.BAY1_STOP, "still moving")

    def test_a_rest_inside_the_circle_fails_the_assertion(self):
        st = mlib.bay1_initial_state(params(rollDistanceMeters=40.0))
        st = st.__class__(**{**st.__dict__, "rest_distance": 45.0})
        row = {o.name: o for o in mlib.evaluate_bay1_assertions([], st.params, st)}
        self.assertFalse(row["leftTheStartCircle"].met)


class SchemaSyncTests(unittest.TestCase):
    def test_every_param_the_machine_reads_is_declared(self):
        with open(SCHEMA, "rb") as fh:
            declared = set(tomllib.load(fh)["params"])
        with open(os.path.join(_HERE, "mlib.py"), encoding="utf-8") as fh:
            src = fh.read()
        tree = ast.parse(src)
        fn = next(n for n in ast.walk(tree)
                  if isinstance(n, ast.FunctionDef) and n.name == "bay1_params_from_dict")
        read = set()
        for node in ast.walk(fn):
            if (isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute)
                    and node.func.attr == "get" and node.args
                    and isinstance(node.args[0], ast.Constant)):
                read.add(node.args[0].value)
        self.assertTrue(read)
        self.assertEqual(set(), read - declared)
        self.assertEqual(set(), declared - read)

    def test_the_schema_floor_is_outside_the_circle(self):
        with open(SCHEMA, "rb") as fh:
            row = tomllib.load(fh)["params"]["rollDistanceMeters"]
        self.assertGreater(row["min"], mlib.BAY1_START_CIRCLE_METERS)

    def test_shell_opts_into_the_vessel_name_and_aircraft_reads(self):
        with open(SHELL, encoding="utf-8") as fh:
            tree = ast.parse(fh.read())
        kws = {kw.arg: kw.value for node in ast.walk(tree) if isinstance(node, ast.Call)
               and getattr(node.func, "attr", "") == "KrpcMissionControl"
               for kw in node.keywords}
        for name in ("read_vessel_name", "read_aircraft"):
            self.assertIn(name, kws)
            self.assertIs(True, kws[name].value)


if __name__ == "__main__":
    unittest.main()
