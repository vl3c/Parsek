"""Unit tests for the B5 machine's aerocapture tail (lane B17A): the node
planners against two-body motion, the spec guards, every named give-up, and the
whole tail flown closed-loop through a drag model of the DD1 measured from the
committed ``duna-direct-landing-recorded`` descent.

    cd harness && python -m unittest discover -s missions/lib -q
"""

import math
import os
import tomllib
import unittest
from dataclasses import replace
from types import SimpleNamespace

import mlib
from mlib import Action, TelemetrySnapshot

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.dirname(
    os.path.abspath(__file__))))

MU, RADIUS, SOI = mlib.STOCK_BODY_GRAVITY["Duna"]
SPIN = 2.0 * math.pi / 65517.859
AIR_TOP = 50000.0

# Drag deceleration over surface speed squared (1/m) of the DD1, engine first and
# engine off, by altitude: read off the recorded descent of
# duna-direct-landing-recorded (about 1.05-1.1 km/s, 2.2 t).
DRAG = ((49887, 1.445e-9), (44625, 1.166e-8), (39279, 5.204e-8), (34033, 1.441e-7),
        (28903, 3.245e-7), (23911, 8.816e-7), (21480, 1.355e-6), (19100, 1.957e-6),
        (16782, 3.011e-6), (14538, 4.631e-6), (12386, 6.685e-6), (10340, 9.115e-6))
DRAG_MASS = 2.2


def drag_k(alt):
    if alt >= AIR_TOP:
        return 0.0
    pts = DRAG
    if alt >= pts[0][0]:
        return pts[0][1]
    for (a, ka), (b, kb) in zip(pts, pts[1:]):
        if alt >= b or b == pts[-1][0]:
            f = (a - alt) / (a - b)
            return math.exp(math.log(ka) + f * (math.log(kb) - math.log(ka)))


def spec_params(leaf):
    with open(os.path.join(HARNESS_ROOT, "scenarios", leaf + ".toml"), "rb") as fh:
        return tomllib.load(fh)["driver"]["missionParams"]


def mission_params(**over):
    """The committed B17A spec's own parameters, so what flies is what is tested."""
    return {**spec_params("B17A-duna-aerocapture-orbit"), **over}


class Craft:
    """A planar craft around Duna under gravity, drag and its own engine."""

    THRUST = 60000.0
    ISP = 345.0

    def __init__(self, vinf=1479.0, pe=800000.0, mass=2.71, drag=1.0,
                 start_alt=47000000.0):
        self.drag, self.mass = drag, mass
        self.ut, self.throttle, self.warp_to = 9128000.0, 0.0, None
        self.node, self.att, self.want = None, (0.0, 1.0), None
        self.max_drag = 0.0
        r = RADIUS + start_alt
        rp = RADIUS + pe
        v2 = vinf ** 2 + 2 * MU / r
        vt = rp * math.sqrt(vinf ** 2 + 2 * MU / rp) / r
        self.x, self.y = r, 0.0
        self.vx, self.vy = -math.sqrt(v2 - vt * vt), vt

    # -- orbit ------------------------------------------------------------
    def elements(self, x=None, y=None, vx=None, vy=None):
        if x is None:
            x, y, vx, vy = self.x, self.y, self.vx, self.vy
        r = math.hypot(x, y)
        energy = (vx * vx + vy * vy) / 2 - MU / r
        h = x * vy - y * vx
        a = -MU / (2 * energy)
        ecc = math.sqrt(max(0.0, 1 + 2 * energy * h * h / MU ** 2))
        pe, ap = a * (1 - ecc) - RADIUS, a * (1 + ecc) - RADIUS
        n = math.sqrt(MU / abs(a) ** 3)
        s = (x * vx + y * vy) / math.sqrt(MU * abs(a))
        if ecc > 1:
            e_anom = math.asinh(s / ecc)
            tt = -(ecc * math.sinh(e_anom) - e_anom) / n
        else:
            e_anom = math.atan2(s, 1 - r / a)
            tt = -(e_anom - ecc * math.sin(e_anom)) / n
            if tt < 0:
                tt += 2 * math.pi / n
        return ecc, pe, ap, tt

    def kepler(self, dt):
        """The state ``dt`` seconds ahead with no drag and no engine."""
        x, y, vx, vy = self.x, self.y, self.vx, self.vy
        while dt > 1e-9:
            r = math.hypot(x, y)
            step = min(dt, max(0.05, 0.002 * r / math.hypot(vx, vy)))
            x, y, vx, vy = _rk4(x, y, vx, vy, step, lambda *s: (0.0, 0.0))
            dt -= step
        return x, y, vx, vy

    def snapshot(self):
        ecc, pe, ap, tt = self.elements()
        kw = {}
        ap_error = float("nan")
        if self.node is not None:
            ut, dvx, dvy = self.node
            state = self.kepler(max(0.0, ut - self.ut))
            left = (dvx, dvy)
            after = self.elements(state[0], state[1], state[2] + dvx,
                                  state[3] + dvy)
            kw = dict(node_count=1, node_ut=ut, node_dv=math.hypot(*left),
                      node_next_pe=after[1])
        target = self.pointing()
        if target is not None:
            dot = max(-1.0, min(1.0, target[0] * self.att[0]
                                + target[1] * self.att[1]))
            ap_error = math.degrees(math.acos(dot))
        r = math.hypot(self.x, self.y)
        return TelemetrySnapshot(
            ut=self.ut, body="Duna", situation="ORBITING", altitude=r - RADIUS,
            vertical_speed=(self.x * self.vx + self.y * self.vy) / r,
            eccentricity=ecc, periapsis=pe, apoapsis=ap, time_to_periapsis=tt,
            throttle=self.throttle, available_thrust=self.THRUST,
            vessel_mass=self.mass * 1000.0, ap_error=ap_error,
            angular_velocity=0.0, part_count=14,
            warp_mode=mlib.WARP_NONE, warp_rate=1.0, **kw)

    def pointing(self):
        if self.want == "node" and self.node is not None:
            d = math.hypot(*self.node[1:])
            return (self.node[1] / d, self.node[2] / d) if d > 0 else self.att
        if self.want == "retro":
            v = math.hypot(self.vx, self.vy)
            return (-self.vx / v, -self.vy / v)
        return None

    # -- commands ---------------------------------------------------------
    def perform(self, action):
        kind = action.kind
        if kind == mlib.ACTION_ADD_MANEUVER_NODE:
            x, y, vx, vy = self.kepler(action.node_ut - self.ut)
            v, r = math.hypot(vx, vy), math.hypot(x, y)
            px, py = vx / v, vy / v
            ox, oy = py, -px                    # right of prograde
            if ox * x + oy * y < 0:
                ox, oy = -ox, -oy               # radial out
            self.node = (action.node_ut,
                         action.value * px + action.node_radial * ox,
                         action.value * py + action.node_radial * oy)
        elif kind == mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES:
            self.node = None
        elif kind in (mlib.ACTION_SET_THROTTLE, mlib.ACTION_CUT_THROTTLE):
            self.throttle = float(action.value or 0.0)
        elif kind == mlib.ACTION_AP_POINT_NODE:
            self.want = "node"
        elif kind == mlib.ACTION_AP_POINT_RETROGRADE:
            self.want = "retro"
        elif kind == mlib.ACTION_AP_DISENGAGE:
            self.want = None
        elif kind == mlib.ACTION_WARP_TO_UT:
            self.warp_to = action.value

    # -- motion -----------------------------------------------------------
    def advance(self, dt):
        if self.warp_to is not None:
            self.x, self.y, self.vx, self.vy = self.kepler(
                max(0.0, self.warp_to - self.ut))
            self.ut, self.warp_to = max(self.ut, self.warp_to), None
            return
        target = self.pointing()
        if target is not None:                  # 3 deg/s slew
            have = math.atan2(self.att[1], self.att[0])
            gap = math.remainder(math.atan2(target[1], target[0]) - have,
                                 2 * math.pi)
            have += max(-math.radians(3) * dt, min(math.radians(3) * dt, gap))
            self.att = (math.cos(have), math.sin(have))
        sub = 0.05
        for _ in range(int(round(dt / sub))):
            push = self.throttle * self.THRUST / (self.mass * 1000.0)

            def extra(x, y, vx, vy):
                ux, uy = vx + SPIN * y, vy - SPIN * x
                k = (self.drag * drag_k(math.hypot(x, y) - RADIUS)
                     * DRAG_MASS / self.mass)
                u = math.hypot(ux, uy)
                self.max_drag = max(self.max_drag, k * u * u)
                return (-k * u * ux + push * self.att[0],
                        -k * u * uy + push * self.att[1])
            self.x, self.y, self.vx, self.vy = _rk4(
                self.x, self.y, self.vx, self.vy, sub, extra)
            self.mass -= self.throttle * self.THRUST / (self.ISP * 9.80665) \
                * sub / 1000.0
            if self.node is not None and push:
                ut, dvx, dvy = self.node
                self.node = (ut, dvx - push * self.att[0] * sub,
                             dvy - push * self.att[1] * sub)
            self.ut += sub


def _rk4(x, y, vx, vy, dt, extra):
    def f(s):
        g = -MU / math.hypot(s[0], s[1]) ** 3
        ax, ay = extra(*s)
        return (s[2], s[3], g * s[0] + ax, g * s[1] + ay)
    s0 = (x, y, vx, vy)
    k1 = f(s0)
    k2 = f(tuple(a + dt / 2 * b for a, b in zip(s0, k1)))
    k3 = f(tuple(a + dt / 2 * b for a, b in zip(s0, k2)))
    k4 = f(tuple(a + dt * b for a, b in zip(s0, k3)))
    return tuple(a + dt / 6 * (p + 2 * q + 2 * r + t)
                 for a, p, q, r, t in zip(s0, k1, k2, k3, k4))


def start_state(**over):
    return replace(mlib.b5_initial_state(
        mlib.b5_params_from_dict(mission_params(**over))),
        phase=mlib.B5_TARGET_FLYBY, phase_entry_ut=9128000.0,
        phases_reached=(mlib.B5_ORBIT, mlib.B5_TARGET_FLYBY))


def fly(craft, state=None, stop=(mlib.B5_ORBIT_COMMIT,), frames=30000):
    state = state or start_state()
    for _ in range(frames):
        state, actions = mlib.b5_decide(state, craft.snapshot())
        for action in actions:
            craft.perform(action)
        if state.done or state.phase in stop:
            break
        craft.advance(0.5)
        if math.hypot(craft.x, craft.y) - RADIUS < 2000.0:
            raise AssertionError("the craft reached the ground")
    return state


class PlannerTests(unittest.TestCase):
    def test_a_hyperbola_state_matches_energy_and_periapsis(self):
        ecc = 1 + (RADIUS + 8e5) * 1479.0 ** 2 / MU
        r, vr, vt = mlib.aero_state_at(MU, RADIUS, ecc, 8e5, -20000.0)
        self.assertAlmostEqual(math.sqrt(vr * vr + vt * vt - 2 * MU / r), 1479.0, 3)
        self.assertLess(vr, 0.0)

    def test_the_aim_node_brakes_and_lands_on_the_periapsis(self):
        craft = Craft(start_alt=25000000.0)
        ecc, pe, _, tt = craft.elements()
        node = mlib.aero_aim_node(MU, RADIUS, ecc, pe, tt, craft.ut, craft.ut + 240,
                                  20500.0, 900.0)
        self.assertAlmostEqual(node.dv, 577.0, delta=8.0)
        craft.perform(Action(mlib.ACTION_ADD_MANEUVER_NODE, value=node.prograde,
                             node_ut=node.ut, node_radial=node.radial))
        self.assertAlmostEqual(craft.snapshot().node_next_pe, 20500.0, delta=200.0)

    def test_a_slow_enough_arrival_is_turned_and_not_braked(self):
        craft = Craft(vinf=910.0, start_alt=8000000.0)
        ecc, pe, _, tt = craft.elements()
        node = mlib.aero_aim_node(MU, RADIUS, ecc, pe, tt, craft.ut, craft.ut + 240,
                                  20500.0, 900.0)
        craft.perform(Action(mlib.ACTION_ADD_MANEUVER_NODE, value=node.prograde,
                             node_ut=node.ut, node_radial=node.radial))
        self.assertAlmostEqual(craft.snapshot().node_next_pe, 20500.0, delta=200.0)
        self.assertLess(node.dv, 200.0)

    def test_the_time_to_an_altitude_agrees_with_the_state_there(self):
        craft = Craft()
        ecc, pe, _, tt = craft.elements()
        wait = mlib.aero_seconds_to_altitude(MU, RADIUS, ecc, pe, tt, 8000000.0)
        r, _, _ = mlib.aero_state_at(MU, RADIUS, ecc, pe, wait - tt)
        self.assertAlmostEqual(r - RADIUS, 8000000.0, delta=50.0)

    def test_the_lift_node_raises_the_periapsis_at_apoapsis(self):
        rp, ra = RADIUS + 20000.0, RADIUS + 1500000.0
        ecc = (ra - rp) / (ra + rp)
        period = 2 * math.pi * math.sqrt(((ra + rp) / 2) ** 3 / MU)
        node = mlib.aero_lift_node(MU, RADIUS, ecc, 20000.0, period - 200.0, 0.0,
                                   100000.0)
        self.assertAlmostEqual(node.ut, period / 2 - 200.0, delta=1.0)
        self.assertAlmostEqual(node.radial, 0.0, delta=0.01)
        self.assertTrue(20.0 < node.prograde < 50.0, node)

    def test_the_throttle_falls_with_the_dv_left(self):
        full = mlib.aero_burn_throttle(500.0, 60000.0, 2700.0)
        low = mlib.aero_burn_throttle(1.0, 60000.0, 2700.0)
        self.assertEqual(full, 1.0)
        self.assertLess(low, 0.02)
        self.assertEqual(mlib.aero_burn_throttle(float("nan"), 60000.0, 2700.0), 0.05)


class SpecGuardTests(unittest.TestCase):
    def test_off_by_default_and_out_of_the_repr(self):
        off = mission_params()
        for key in list(off):
            if key.startswith("aerocapture"):
                del off[key]
        params = mlib.b5_params_from_dict(off)
        self.assertFalse(params.aero_enabled)
        self.assertNotIn("aero", repr(params))
        self.assertNotIn("node_radial", repr(Action(mlib.ACTION_ADD_MANEUVER_NODE)))

    def test_impossible_specs_are_refused(self):
        for over in ({"captureEnabled": False}, {"landingEnabled": True},
                     {"targetBodyName": "Dunna"},
                     {"aerocaptureMinPeriapsisMeters": 21000},
                     {"aerocaptureMaxPeriapsisMeters": 55000},
                     {"aerocaptureTrimAltitudesMeters": []},
                     {"aerocaptureTrimAltitudesMeters": [1500000, 8000000]},
                     {"aerocaptureTrimAltitudesMeters": [8000000, 90000]},
                     {"parkMinPeriapsisMeters": 40000},
                     {"parkMaxApoapsisMeters": 1600000}):
            with self.subTest(over=over), self.assertRaises(ValueError):
                mlib.b5_params_from_dict(mission_params(**over))


class ClosedLoopTests(unittest.TestCase):
    """The whole tail, from the SOI edge as B17's flights arrived there."""

    def check(self, craft, trim=None):
        state = fly(craft)
        self.assertFalse(state.done, state.flake_reason or state.loss_reason)
        self.assertEqual(state.phase, mlib.B5_ORBIT_COMMIT)
        self.assertTrue(60000 <= state.capture_periapsis, state.capture_periapsis)
        self.assertTrue(0 < state.capture_apoapsis <= 1700000,
                        state.capture_apoapsis)
        self.assertEqual(state.aero_max_air_throttle, 0.0)
        self.assertTrue(18000 < state.aero_min_altitude < 23000,
                        state.aero_min_altitude)
        if trim is not None:
            self.assertEqual(mlib.B5_AERO_TRIM in state.phases_reached, trim)
        rows = {r.name: r.met for r in mlib.evaluate_b5_assertions(
            [], state.params, state.phases_reached, state.min_target_altitude,
            state=state)}
        self.assertTrue(rows["aerocapturePass"])
        self.assertTrue(rows["capturedInTargetOrbit"])
        return state

    def test_the_measured_drag_captures(self):
        craft = Craft()
        self.check(craft)
        self.assertLess(craft.max_drag, 8.0)

    def test_half_and_less_drag_still_parks_after_a_trim_burn(self):
        self.check(Craft(drag=0.5), trim=True)

    def test_half_again_the_drag_still_comes_back_out(self):
        self.check(Craft(drag=1.5), trim=False)

    def test_the_other_arrival_periapses_and_speeds_seen_or_likely(self):
        for vinf, pe in ((1479.0, 90000.0), (1479.0, 1220000.0), (1300.0, 300000.0),
                         (880.0, 700000.0)):
            with self.subTest(vinf=vinf, pe=pe):
                self.check(Craft(vinf=vinf, pe=pe))


class GiveUpTests(unittest.TestCase):
    def approach(self, **snap):
        state = replace(start_state(), phase=mlib.B5_AERO_APPROACH, aero_round=1)
        base = dict(ut=9130000.0, body="Duna", altitude=7000000.0, eccentricity=2.0,
                    periapsis=20500.0, apoapsis=-1e6, time_to_periapsis=6000.0,
                    vertical_speed=-900.0)
        base.update(snap)
        for i in range(12):
            base["ut"] += 0.5
            state, actions = mlib.b5_decide(state, TelemetrySnapshot(**base))
            if state.done:
                return state, actions
        return state, actions

    def named(self, state, name):
        self.assertEqual(state.verdict, mlib.MISSION_FLAKE)
        self.assertIn(name, state.flake_reason)

    def test_a_moon_ahead_of_the_periapsis_ends_the_flight(self):
        state, _ = self.approach(time_to_soi=3000.0)
        self.named(state, mlib.AERO_GIVEUP_MOON)

    def test_a_periapsis_behind_ends_the_flight(self):
        state, _ = self.approach(time_to_periapsis=-5.0)
        self.named(state, mlib.AERO_GIVEUP_PAST_PE)

    def test_a_node_that_reads_the_wrong_periapsis_is_never_flown(self):
        state = replace(start_state(), phase=mlib.B5_AERO_APPROACH, aero_round=2)
        ut, nodes, throttles = 9130000.0, 0, []
        for _ in range(200):
            ut += 0.5
            state, actions = mlib.b5_decide(state, TelemetrySnapshot(
                ut=ut, body="Duna", altitude=1400000.0, eccentricity=2.0,
                periapsis=80000.0 + ut % 7, apoapsis=-1e6, time_to_periapsis=1400.0,
                vertical_speed=-900.0, node_count=nodes, node_ut=ut + 200,
                node_dv=40.0, node_next_pe=140000.0))
            for a in actions:
                if a.kind == mlib.ACTION_ADD_MANEUVER_NODE:
                    nodes = 1
                elif a.kind == mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES:
                    nodes = 0
                elif a.kind == mlib.ACTION_SET_THROTTLE:
                    throttles.append(a.value)
            if state.done:
                break
        self.named(state, mlib.AERO_GIVEUP_MISAIMED)
        self.assertEqual(throttles, [])

    def test_a_periapsis_outside_the_corridor_is_not_flown(self):
        state = replace(start_state(), phase=mlib.B5_AERO_APPROACH, aero_round=3)
        state, actions = mlib.b5_decide(state, TelemetrySnapshot(
            ut=9130000.0, body="Duna", altitude=900000.0, eccentricity=2.0,
            periapsis=12000.0, apoapsis=-1e6, time_to_periapsis=900.0,
            vertical_speed=-900.0))
        self.named(state, mlib.AERO_GIVEUP_CORRIDOR)
        self.assertIn(mlib.ACTION_CUT_THROTTLE, [a.kind for a in actions])

    def test_three_times_the_drag_falls_in_by_name(self):
        self.named(fly(Craft(drag=3.0)), mlib.AERO_GIVEUP_FELL)

    def test_a_dead_engine_after_the_pass_is_named(self):
        craft = Craft(drag=0.3)
        state = fly(craft, stop=(mlib.B5_AERO_TRIM,))
        self.assertEqual(state.phase, mlib.B5_AERO_TRIM)
        craft.THRUST = 1e-6
        self.named(fly(craft, state), mlib.AERO_GIVEUP_UNBOUND)

    def test_ikes_sphere_is_a_mission_failure(self):
        state = replace(start_state(), phase=mlib.B5_AERO_PASS)
        state, _ = mlib.b5_decide(state, TelemetrySnapshot(ut=1.0, body="Ike"))
        self.assertEqual(state.verdict, mlib.MISSION_ASSERT_FAIL)
        self.assertIn("Ike", state.loss_reason)


class RunnerNodeTests(unittest.TestCase):
    """The runner settles the sign KSP gives "radial" by reading the orbit back."""

    def add(self, sign):
        import mission_runner
        class Node:
            def __init__(self, prograde, radial):
                self.prograde, self.radial, self.ut = prograde, radial, 100.0

            @property
            def orbit(self):
                return SimpleNamespace(
                    periapsis_altitude=20500.0 + 1000.0 * (sign * self.radial - 30.0))
        control = SimpleNamespace(
            nodes=[], add_node=lambda ut, prograde, radial: Node(prograde, radial))
        return mission_runner.KrpcMissionControl._add_aimed_node(
            None, control, 100.0, -5.0, 30.0, 20500.0)

    def test_the_planned_sign_is_kept_when_it_reads_right(self):
        self.assertEqual(self.add(1.0).radial, 30.0)

    def test_the_mirrored_node_is_kept_when_that_reads_right(self):
        self.assertEqual(self.add(-1.0).radial, -30.0)


class LongParkTests(unittest.TestCase):
    def test_the_b17p_park_always_cuts_at_least_two_revolutions(self):
        # DestinationLoiterTrim keeps at most 10 (DefaultMaxKeepRevs), so 12 whole
        # revolutions of the highest park the gate accepts make the cut certain.
        params = mlib.b5_params_from_dict(
            spec_params("B17P-duna-long-park-landing"))
        period = 2 * math.pi * math.sqrt(
            (RADIUS + params.park_max_apoapsis) ** 3 / MU)
        self.assertGreaterEqual(params.park_dwell / period, 12.0)
        self.assertGreater(params.park_timeout, params.park_dwell)
        self.assertTrue(params.park_rails_dwell)


if __name__ == "__main__":
    unittest.main()
