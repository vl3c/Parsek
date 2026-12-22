"""Unit tests for the PARACHUTE DESCENT WARP (mlib section of that name): 2x physics
warp while a craft hangs under a fully open canopy at a steady sink rate, 1x for the
opening, the last 100 m, every other phase and every unread input.

    cd harness && python -m unittest discover -s missions/lib -q
"""

import glob
import os
import sys
import tomllib
import unittest
from dataclasses import replace

_HARNESS = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.join(_HARNESS, "missions"))
sys.path.insert(0, os.path.join(_HARNESS, "missions", "lib"))

import mlib
from mlib import (ACTION_SET_PHYSICS_WARP, CHUTE_STATE_DEPLOYED,
                  CHUTE_STATE_SEMI_DEPLOYED, ChuteDescentWarp)
from test_mlib import snap

_SCENARIOS = os.path.join(_HARNESS, "scenarios")

# Shells whose machine is, or delegates to, B1 / GS-1 / B4.
RAW_SHELLS = ("b1_pad_hop", "b1_pad_hop_career", "science_bench_recover",
              "gs1_auto_chute_booster", "gs1_auto_chute_booster_career",
              "record_climb_rewind")
B4_SHELLS = ("b4_reentry", "b4_reentry_career", "b5_mun_flyby_return",
             "b11_mun_orbit_return", "b11_mun_science_return", "b13_mun_landing_return")

# (ut, altitude, vertical speed, chute) from GS-1's archived flight
# 2026-11-24_0427, one row per poll: the canopy opens, swings the sink rate
# through 50 m/s, and settles.
GS1_OPENING = (
    (43.0, 604.4, -28.734, CHUTE_STATE_SEMI_DEPLOYED),
    (44.0, 571.1, -37.575, CHUTE_STATE_DEPLOYED),
    (45.02, 528.5, -45.452, CHUTE_STATE_DEPLOYED),
    (46.04, 479.2, -50.167, CHUTE_STATE_DEPLOYED),
    (47.04, 433.0, -40.249, CHUTE_STATE_DEPLOYED),
    (48.08, 399.1, -25.603, CHUTE_STATE_DEPLOYED),
    (49.12, 378.5, -15.141, CHUTE_STATE_DEPLOYED),
    (50.16, 365.7, -10.025, CHUTE_STATE_DEPLOYED),
    (51.2, 356.9, -6.703, CHUTE_STATE_DEPLOYED),
    (52.22, 350.8, -5.725, CHUTE_STATE_DEPLOYED),
    (53.24, 345.3, -5.550, CHUTE_STATE_DEPLOYED),
    (54.24, 339.8, -5.470, CHUTE_STATE_DEPLOYED),
)


def hang(ut, alt, vspd=-5.4, **over):
    f = dict(ut=ut, altitude=alt, vertical_speed=vspd, throttle=0.0,
             craft_chute_state=CHUTE_STATE_DEPLOYED, chute_read_on=True,
             situation="FLYING", body="Kerbin")
    f.update(over)
    return snap(**f)


def step(warp, frames):
    out = []
    for f in frames:
        warp, why = mlib.chute_descent_warp_step(warp, f)
        out.append((warp.cmd, why))
    return warp, out


def settled(alt=339.8):
    """The state after GS-1's archived opening: warp on, one start."""
    warp, _ = step(ChuteDescentWarp(), [hang(u, a, v, craft_chute_state=c)
                                        for u, a, v, c in GS1_OPENING])
    return replace(warp, prev_altitude=alt + 5.0)


def warp_actions(actions):
    return [a.value for a in actions if a.kind == ACTION_SET_PHYSICS_WARP]


class StepTests(unittest.TestCase):

    def test_the_archived_opening_starts_only_once_settled(self):
        _, out = step(ChuteDescentWarp(), [hang(u, a, v, craft_chute_state=c)
                                           for u, a, v, c in GS1_OPENING])
        self.assertEqual([0] * 11 + [1], [c for c, _ in out])
        self.assertEqual("canopy still opening", out[7][1])
        self.assertEqual("sink rate not settled", out[9][1])

    def test_two_times_never_four(self):
        self.assertEqual(1, mlib.CHUTE_DESCENT_WARP_INDEX)
        self.assertEqual(2.0, mlib.CHUTE_DESCENT_WARP_RATE)

    def test_a_steady_drogue_descent_stays_at_1x(self):
        # LAY-1's drogues read Deployed at 25 m/s for a minute.
        _, out = step(ChuteDescentWarp(), [hang(100.0 + i, 1900.0 - 25.0 * i, -25.0)
                                           for i in range(30)])
        self.assertEqual({0}, {c for c, _ in out})

    def test_the_floor_ends_it(self):
        warp, _ = mlib.chute_descent_warp_step(settled(105.4), hang(100.0, 100.1))
        self.assertEqual(1, warp.cmd)
        warp, why = mlib.chute_descent_warp_step(settled(105.4), hang(100.0, 100.0))
        self.assertEqual((0, "at the 100 m floor"), (warp.cmd, why))

    def test_each_gate_ends_it(self):
        nan = float("nan")
        good = hang(100.0, 250.0)
        self.assertEqual(1, mlib.chute_descent_warp_step(settled(), good)[0].cmd)
        for name, over in (
                ("canopy torn", dict(craft_chute_state="Cut")),
                ("canopy unread", dict(craft_chute_state="")),
                ("burning", dict(throttle=0.1)),
                ("throttle unread", dict(throttle=nan)),
                ("altitude unread", dict(altitude=nan)),
                ("rate unread", dict(vertical_speed=nan)),
                ("clock unread", dict(ut=nan)),
                ("rising", dict(vertical_speed=0.5)),
                ("falling too fast", dict(vertical_speed=-15.1)),
                ("vessel lost", dict(vessel_lost=True))):
            with self.subTest(name):
                warp, _ = mlib.chute_descent_warp_step(settled(), replace(good, **over))
                self.assertEqual(0, warp.cmd)

    def test_frozen_telemetry_drops_to_1x_so_the_loss_detector_counts(self):
        held = settled()
        frame = hang(100.0, 250.0)
        held, _ = mlib.chute_descent_warp_step(held, frame)
        self.assertEqual(1, held.cmd)
        held, why = mlib.chute_descent_warp_step(held, replace(frame, ut=102.0))
        self.assertEqual((0, "altitude is not falling"), (held.cmd, why))
        held, _ = step(held, [replace(frame, ut=103.0 + i) for i in range(20)])
        self.assertEqual(0, held.cmd)

    def test_a_repeated_poll_changes_nothing(self):
        held, _ = mlib.chute_descent_warp_step(settled(), hang(100.0, 250.0))
        self.assertEqual(held, mlib.chute_descent_warp_step(held, hang(100.0, 250.0))[0])

    def test_it_starts_twice_at_most(self):
        warp, starts = ChuteDescentWarp(), 0
        ut, alt = 100.0, 2000.0
        for _ in range(6):
            for i in range(14):
                ut, alt = ut + 1.0, alt - 5.4
                before = warp.cmd
                warp, _why = mlib.chute_descent_warp_step(
                    warp, hang(ut, alt, throttle=0.5 if i == 0 else 0.0))
                starts += warp.cmd and not before
        self.assertEqual(mlib.CHUTE_DESCENT_WARP_MAX_STARTS, starts)


class MachineTests(unittest.TestCase):
    """The same descent through each of the three machines."""

    CASES = (
        ("b1", mlib.b1_decide, mlib.b1_params_from_dict, mlib.B1State, mlib.B1_DESCENT),
        ("gs1", mlib.gs1_decide, mlib.gs1_params_from_dict, mlib.Gs1State, mlib.GS1_DESCENT),
        ("b4", mlib.b4_decide, mlib.b4_params_from_dict, mlib.B4State, mlib.B4_SPLASHDOWN),
    )

    def _fly(self, decide, state, last_situation="LANDED"):
        """From the opening to the ground at 1 s (1x) or 2 s (2x) a poll; returns
        the final state and [(altitude, warp value)] of every warp action."""
        issued, rate = [], 1.0
        ut, alt = 100.0, 600.0
        while alt > 0.0 and not state.done:
            state, actions = decide(state, hang(ut, alt))
            for value in warp_actions(actions):
                issued.append((alt, value))
                rate = 2.0 if value else 1.0
            ut, alt = ut + rate, alt - 5.4 * rate
        state, actions = decide(state, hang(ut, 1.0, situation=last_situation))
        issued += [(1.0, v) for v in warp_actions(actions)]
        return state, issued

    def _state(self, build, cls, phase, **over):
        state = cls(params=build(over), phase=phase, phase_entry_ut=100.0)
        if cls is mlib.Gs1State:
            return replace(state, chute_commanded=True, airborne_seen=True,
                           stage_commanded=True, separation_seen=True)
        return replace(state, chute_deployed=True)

    def test_on_by_default_and_1x_from_100_m_to_the_ground(self):
        for name, decide, build, cls, phase in self.CASES:
            with self.subTest(name):
                state, issued = self._fly(decide, self._state(build, cls, phase))
                self.assertEqual([1.0, 0.0], [v for _, v in issued])
                self.assertLess(550.0, issued[0][0])
                self.assertTrue(89.0 <= issued[1][0] <= 100.0, issued)
                self.assertTrue(state.phase != phase or state.done)
                self.assertEqual(0, state.chute_warp.cmd)

    def test_the_key_turns_it_off(self):
        for name, decide, build, cls, phase in self.CASES:
            with self.subTest(name):
                state, issued = self._fly(
                    decide, self._state(build, cls, phase, chuteDescentPhysicsWarp=False))
                self.assertEqual([], issued)
                self.assertEqual(ChuteDescentWarp(), state.chute_warp)

    def test_a_terminal_under_warp_drops_it_first(self):
        for name, decide, build, cls, phase in self.CASES:
            for what, frame in (("landed", hang(140.0, 200.0, situation="LANDED")),
                                ("lost", hang(140.0, 200.0, vessel_lost=True))):
                with self.subTest("%s %s" % (name, what)):
                    state = replace(self._state(build, cls, phase), chute_warp=settled())
                    state, actions = decide(state, frame)
                    if state.phase == phase and not state.done:
                        continue        # a machine that debounces its landed read
                    self.assertEqual([0.0], warp_actions(actions))
                    self.assertEqual(ACTION_SET_PHYSICS_WARP, actions[0].kind)

    def test_a_destroyed_craft_under_warp_still_trips_the_frozen_detector(self):
        for name, decide, build, cls, phase in self.CASES:
            with self.subTest(name):
                state = replace(self._state(build, cls, phase), chute_warp=settled(900.0))
                # Above downMaxAltMeters, so B1's DOWN success terminal cannot take it.
                state, _ = decide(state, hang(138.0, 900.0, warp_mode="PHYSICS",
                                              warp_rate=2.0))
                self.assertEqual(1, state.chute_warp.cmd)
                for i in range(40):
                    rate = 2.0 if state.chute_warp.cmd else 1.0
                    state, _ = decide(state, hang(
                        140.0 + 2 * i, 900.0,
                        warp_mode="PHYSICS" if rate > 1 else "NONE", warp_rate=rate))
                self.assertTrue(state.done)
                self.assertIn("frozen", state.loss_reason or "")


class CeilingTests(unittest.TestCase):

    def test_only_a_started_descent_permits_2x(self):
        ceiling = mlib.chute_descent_max_physics_warp
        params = mlib.b1_params_from_dict({})
        started = replace(ChuteDescentWarp(), starts=1)
        b1 = mlib.B1State(params=params, phase=mlib.B1_DESCENT, chute_warp=started)
        self.assertEqual(2.0, ceiling(b1))
        self.assertEqual(0.0, ceiling(replace(b1, chute_warp=ChuteDescentWarp())))
        self.assertEqual(0.0, ceiling(replace(b1, phase=mlib.B1_COAST)))
        self.assertEqual(0.0, ceiling(replace(
            b1, params=replace(params, chute_descent_warp=False))))
        self.assertEqual(0.0, ceiling(object()))
        # A stray 4x is still a flake inside the window.
        self.assertTrue(mlib.is_unexpected_warp("PHYSICS", 4.0, False, ceiling(b1)))
        self.assertFalse(mlib.is_unexpected_warp("PHYSICS", 2.0, False, ceiling(b1)))

    def test_it_reads_through_the_delegating_machines(self):
        b1 = mlib.B1State(params=mlib.b1_params_from_dict({}), phase=mlib.B1_DESCENT,
                          chute_warp=replace(ChuteDescentWarp(), starts=1))
        sbr = mlib.sbr_initial_state(mlib.sbr_params_from_dict({}))
        self.assertEqual(0.0, mlib.chute_descent_max_physics_warp(sbr))
        sbr = replace(sbr, flight=b1)
        self.assertEqual(2.0, mlib.chute_descent_max_physics_warp(sbr))

        class Rcr:
            block, hop1, hop2 = mlib.RCR_HOP1, sbr, None
        self.assertEqual(2.0, mlib.chute_descent_max_physics_warp(Rcr()))
        Rcr.block = "HOLD"
        self.assertEqual(0.0, mlib.chute_descent_max_physics_warp(Rcr()))


class WiringTests(unittest.TestCase):

    def test_every_shell_permits_and_declares_it(self):
        import importlib
        for name in RAW_SHELLS + B4_SHELLS:
            with self.subTest(name):
                shell = importlib.import_module(name)
                if name in RAW_SHELLS:
                    self.assertIs(mlib.chute_descent_max_physics_warp,
                                  shell.SPEC.max_physics_warp)
                else:
                    self.assertEqual(4.0, shell.SPEC.max_physics_warp)
                with open(os.path.join(_HARNESS, "missions", name + ".schema.toml"),
                          "rb") as fh:
                    self.assertIn("chuteDescentPhysicsWarp", tomllib.load(fh)["params"])

    def test_the_return_machines_pass_the_key_to_b4(self):
        for value in (True, False):
            home = mlib.mfr_home_param_dict({"chuteDescentPhysicsWarp": value})
            self.assertIs(value, mlib.b4_params_from_dict(home).chute_descent_warp)

    def test_only_the_two_controls_opt_out(self):
        off = []
        for path in glob.glob(os.path.join(_SCENARIOS, "*.toml")):
            with open(path, "rb") as fh:
                params = tomllib.load(fh).get("driver", {}).get("missionParams", {})
            if params.get("chuteDescentPhysicsWarp") is False:
                off.append(os.path.basename(path)[:-5])
        self.assertEqual(["B1-pad-hop", "GS-1-auto-chute-booster"], sorted(off))


if __name__ == "__main__":
    unittest.main()
