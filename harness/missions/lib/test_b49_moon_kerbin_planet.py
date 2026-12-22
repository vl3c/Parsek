"""Unit cells for mission `b49_moon_kerbin_planet` and its composed machine (mlib
`mkp_*`): the lanes B49, B49K and B50 (plan docs/dev/plans/plan-reaim-moon-launch.md).

  1. THE PARAMS: the three committed specs load, share one planet leg, and every
     malformed flight is refused by name.
  2. THE DEPARTURE: the moon-park gate, the date window, the two periapsis checks, and
     mor's hand-over taken before its atmosphere trim.
  3. THE WHOLE FLIGHT, closed loop: a small patched-conic world answers the machine's own
     actions through the runner's fake seam, from the committed park to the commit, on all
     three specs. The burns mlib sizes there are the ones the spec headers state.
  4. THE ROWS on a flight that stopped early.
  5. THE SHELL, the flight-efficiency map, and each spec's steps and log pins.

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
import b49_moon_kerbin_planet      # noqa: E402
import b47_jool_moon_tour          # noqa: E402
from test_shells import FakeMissionControl, run, snap  # noqa: E402

B49, B49K, B50 = ("B49-minmus-duna-transfer", "B49K-minmus-kerbin-park-duna-transfer",
                  "B50-mun-duna-transfer")
LANES = (B49, B49K, B50)
SUN_MU = 1.1723328e18
# Each body's parent: what MechJeb compares a target's orbit with.
PARENT = {"Mun": "Kerbin", "Minmus": "Kerbin", "Kerbin": "Sun", "Duna": "Sun"}


def _spec(name):
    with open(os.path.join(_HARNESS, "scenarios", name + ".toml"), "rb") as fh:
        return tomllib.load(fh)


def _raw(name=B49):
    p = _spec(name)["driver"]["missionParams"]
    return dict(p, legs=[dict(leg) for leg in p["legs"]])


def _params(name=B49, **over):
    return mlib.mkp_params_from_dict(dict(_raw(name), **over))


def _jump_ut(name):
    return float(next(s["args"]["ut"] for s in _spec(name)["driver"]["steps"]
                      if s.get("cmd") == "TimeJump"))


# --------------------------------------------------------------------------------
# 1. THE PARAMS
# --------------------------------------------------------------------------------
class SpecParamTests(unittest.TestCase):

    def test_the_three_specs_load(self):
        want = {B49: ("Minmus", [("Kerbin", "Duna")]),
                B49K: ("Minmus", [("Minmus", "Kerbin"), ("Kerbin", "Duna")]),
                B50: ("Mun", [("Kerbin", "Duna")])}
        for name, (moon, legs) in want.items():
            p = _params(name)
            self.assertEqual(moon, p.orbit.target_body)
            self.assertEqual("Kerbin", p.orbit.home_body)
            self.assertEqual(legs, [(x.home_body, x.target_body) for x in p.legs.legs])
        self.assertEqual(2, _params(B49K).legs.legs[-1].escape_extra_park_orbits)

    def test_the_planet_legs_differ_only_in_the_door_and_the_escape(self):
        base = _raw(B49)["legs"][-1]
        for name in (B49K, B50):
            leg = _raw(name)["legs"][-1]
            moved = {k for k in set(base) | set(leg) if base.get(k) != leg.get(k)}
            self.assertLessEqual(moved, {
                "startInOrbitMaxApoapsisMeters", "startInOrbitMaxEccentricity",
                "escapeSoiSpeedMps", "escapeMaxDeltaVMps", "escapeExtraParkOrbits",
                "transferBurnTimeoutSeconds"}, name)

    def test_the_planet_leg_keeps_b17s_tuning(self):
        with open(os.path.join(_HARNESS, "scenarios", "B17-duna-direct-orbit.toml"), "rb") as fh:
            b17 = tomllib.load(fh)["driver"]["missionParams"]
        leg = _raw(B49)["legs"][-1]
        for key in ("courseCorrectPeriapsisMeters", "maxCorrectionDvMps",
                    "coastTimeoutSeconds",
                    "coastWarpFactor", "soiLeadSeconds", "correctionThrottle",
                    "parkMinPeriapsisMeters", "targetPeriapsisFloorMeters"):
            self.assertEqual(b17[key], leg[key], key)
        # B17's two rounds plus one close to Duna: up to 2 m/s left over at 500,000 s moves
        # this arrival's periapsis under the ground (the B49 header has the numbers).
        self.assertEqual(b17["correctionTriggerTimeToSoiSeconds"] + [20000],
                         leg["correctionTriggerTimeToSoiSeconds"])

    def test_the_duna_park_stays_under_ike(self):
        # Ike: SMA 3,200,000 m, ecc 0.03, SOI 1,049,599 m; Duna radius 320,000 m.
        ike_floor = 3_200_000 * 0.97 - 1_049_599 - 320_000
        for name in LANES:
            self.assertLess(_params(name).legs.legs[-1].park_max_apoapsis, ike_floor)

    def test_the_kerbin_park_stays_under_the_mun(self):
        self.assertLess(_params(B49K).parent_park.park_max_apoapsis,
                        12_000_000 - 2_429_559 - 600_000)

    def _refused(self, needle, name=B49, leg=None, **over):
        raw = _raw(name)
        if leg:
            index, changes = leg
            raw["legs"][index].update(changes)
        raw.update(over)
        with self.assertRaises(ValueError) as cm:
            mlib.mkp_params_from_dict(raw)
        self.assertIn(needle, str(cm.exception))

    def test_malformed_departures_are_refused(self):
        self._refused("departBodyName", departBodyName="Kerbin")
        self._refused("departPeriapsisMeters", departPeriapsisMeters=60000)
        self._refused("date window", departNodeUtMin=0)
        self._refused("date window", departNodeUtMax=1000)
        self._refused("departMaxDvMps", departMaxDvMps=0)
        self._refused("next door", departPeriapsisMinMeters=70000)
        self._refused("never be parked", name=B49K, departPeriapsisMinMeters=81000)

    def test_malformed_legs_are_refused(self):
        self._refused("one or two leg tables", legs=[])
        self._refused("one or two leg tables", legs=_raw(B49)["legs"] * 3)
        self._refused("legs[0] must be a table", legs=["Duna"])
        self._refused("legs[0]: ", leg=(0, {"captureEllipticalApoapsisMeters": 2_000_000}))
        self._refused("must depart 'Kerbin'", leg=(0, {"homeBodyName": "Mun"}))
        self._refused("not a planet", leg=(0, {"targetBodyName": "Minmus"}))
        self._refused("no-stage-2", leg=(0, {"relayParkAtParent": False,
                                             "transferMinApoapsisMeters": 1}))
        self._refused("no correction round", leg=(0, {"viaBodyNames": []}))
        self._refused("second visit", leg=(0, {"viaBodyNames": ["Sun", "Minmus"]}))
        self._refused("the first of two legs", name=B49K, leg=(0, {"homeBodyName": "Mun"}))
        self._refused("captureEllipticalApoapsisMeters is required", name=B49K,
                      leg=(0, {"captureEllipticalApoapsisMeters": 0}))
        self._refused("do not apply", name=B49K, leg=(0, {"startInOrbit": True}))
        self._refused("hand-off", name=B49K, leg=(1, {"startInOrbitMaxApoapsisMeters": 5e6}))


# --------------------------------------------------------------------------------
# 2. THE DEPARTURE
# --------------------------------------------------------------------------------
PARK = dict(body="Minmus", situation="ORBITING", apoapsis=38492.0, periapsis=38435.0,
            eccentricity=0.0003)


def _drive(state, frames):
    out = []
    for frame in frames:
        state, actions = mlib.mkp_decide(state, frame)
        out.append([a.kind for a in actions])
    return state, out


def _planned(ut=5_278_560.0):
    st, _ = _drive(mlib.mkp_initial_state(_params()), [snap(ut=ut + i, **PARK) for i in range(4)])
    return st


class DepartureTests(unittest.TestCase):

    def test_the_gate_debounces_then_asks_mechjeb_for_the_return(self):
        st, out = _drive(mlib.mkp_initial_state(_params()),
                         [snap(ut=100.0 + i, **PARK) for i in range(4)])
        self.assertEqual([[], [], [], [mlib.ACTION_MJ_PLAN_MOON_RETURN]], out)
        self.assertTrue(st.gate_met)
        self.assertEqual(mlib.MOR_DEPART_PLAN, st.phase)

    def test_the_plan_is_aimed_at_the_spec_periapsis(self):
        st, _ = _drive(mlib.mkp_initial_state(_params()),
                       [snap(ut=100.0 + i, **PARK) for i in range(3)])
        _, actions = mlib.mkp_decide(st, snap(ut=103.0, **PARK))
        self.assertEqual(150000.0, actions[0].value)

    def test_a_fixture_off_the_gate_is_an_assert_fail(self):
        st, _ = _drive(mlib.mkp_initial_state(_params()),
                       [snap(ut=100.0 + 60 * i, **dict(PARK, body="Mun")) for i in range(4)])
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict)
        self.assertIn("moon-park gate never met", st.loss_reason)

    def test_an_unreadable_park_is_a_flake(self):
        st, _ = _drive(mlib.mkp_initial_state(_params()),
                       [snap(ut=100.0 + 60 * i, **dict(PARK, body="")) for i in range(4)])
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)

    def _with_node(self, node_ut, node_dv=157.5):
        return mlib.mkp_decide(_planned(), snap(ut=5_278_570.0, node_count=1, node_ut=node_ut,
                                                node_dv=node_dv, **PARK))

    def test_a_node_on_its_date_is_flown(self):
        st, actions = self._with_node(5_281_193.0)
        self.assertEqual(mlib.MOR_DEPART_BURN, st.phase)
        self.assertEqual([mlib.ACTION_MJ_EXECUTE_NODES], [a.kind for a in actions])

    def test_a_node_one_park_orbit_off_is_refused_and_cleared(self):
        for node_ut in (5_281_193.0 + 4620.0, 5_281_193.0 - 4620.0, float("nan")):
            st, actions = self._with_node(node_ut)
            self.assertEqual(mlib.MISSION_FLAKE, st.verdict)
            self.assertIn(mlib.MKP_NODE_OFF_DATE_GIVEUP, st.flake_reason)
            self.assertEqual([mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES], [a.kind for a in actions])

    def test_an_over_cap_plan_is_mors_refusal(self):
        st, _ = self._with_node(5_281_193.0, node_dv=230.0)
        self.assertIn(mlib.MOR_PLAN_OVER_CAP_GIVEUP, st.flake_reason)

    def _after_burn(self, next_pe):
        st, _ = self._with_node(5_281_193.0)
        return mlib.mkp_decide(st, snap(ut=5_281_210.0, body="Minmus", apoapsis=-2e5,
                                        periapsis=38000.0, eccentricity=1.5,
                                        next_body="Kerbin", next_pe=next_pe))[0]

    def test_a_bad_predicted_periapsis_ends_the_attempt_at_the_burn(self):
        for bad in (20_000.0, 900_000.0):
            self.assertIn(mlib.MKP_PERIAPSIS_GIVEUP, self._after_burn(bad).flake_reason)
        for ok in (151_000.0, float("nan")):
            self.assertFalse(self._after_burn(ok).done)

    def _arrived(self, periapsis):
        st = self._after_burn(150_000.0)
        frame = dict(body="Kerbin", situation="ORBITING", apoapsis=46.4e6, eccentricity=0.968)
        st, out = _drive(st, [snap(ut=5_290_911.0, periapsis=periapsis, **frame)])
        self.assertEqual(mlib.MKP_ARRIVAL, st.phase)
        self.assertNotIn(mlib.MFR_TRIM, st.phases_reached)
        st, _ = _drive(st, [snap(ut=5_290_912.0, periapsis=periapsis, **frame)])
        return st

    def test_the_real_periapsis_is_judged_again_at_the_soi(self):
        self.assertIn(mlib.MKP_PERIAPSIS_GIVEUP, self._arrived(40_000.0).flake_reason)
        st = self._arrived(150_000.0)
        self.assertEqual(mlib.MKP_LEGS, st.block)
        self.assertEqual(mlib.B5_PRELAUNCH, st.phase)
        self.assertIs(st.flight, mlib.frozen_detector_holder(st))

    def test_an_unreadable_arrival_is_bounded(self):
        st = dataclasses.replace(self._after_burn(150_000.0), block=mlib.MKP_ARRIVAL,
                                 phase=mlib.MKP_ARRIVAL, phase_frames=0)
        st, _ = _drive(st, [snap(ut=5_290_911.0 + i, body="Kerbin", periapsis=float("nan"))
                            for i in range(mlib.MKP_ARRIVAL_UNREAD_FRAMES)])
        self.assertEqual(mlib.MISSION_FLAKE, st.verdict)

    def test_a_lost_vessel_ends_every_block(self):
        for block, phase in ((mlib.MKP_GATE, mlib.MKP_GATE),
                             (mlib.MKP_DEPART, mlib.MOR_DEPART_PLAN),
                             (mlib.MKP_ARRIVAL, mlib.MKP_ARRIVAL)):
            st = dataclasses.replace(mlib.mkp_initial_state(_params()), block=block, phase=phase)
            st, _ = mlib.mkp_decide(st, snap(ut=1.0, vessel_lost=True))
            self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict, block)
            again, actions = mlib.mkp_decide(st, snap(ut=2.0))
            self.assertIs(st, again)
            self.assertEqual([], actions)


# --------------------------------------------------------------------------------
# 3. THE WHOLE FLIGHT
# --------------------------------------------------------------------------------
class World(FakeMissionControl):
    """A scalar patched-conic world: one conic at a time (body, SMA, eccentricity, a
    periapsis UT), a node list, MechJeb's executor and the warp service. A burn is an
    impulse along the velocity. What scalars cannot give (where the next sphere is) is
    the lane's own headless reading: the return plan, the Sun leg's corrections, when it
    meets Duna and its excess speed there.

    THE TARGET is the save's own (the moon the ship was flown to) until the mission sets
    another. MechJeb's course correction refuses a target that does not orbit the body of
    one of the ship's coming conics, and the runner logs that and leaves no node."""

    def __init__(self, lane):
        super().__init__([snap()])
        c = lane
        self.c, self.ut, self.body = c, c["jump"] + 40.0, c["moon"]
        mu, _r, _s = mlib._body_gravity(self.body)
        self.sma, self.ecc = c["sma"], c["ecc"]
        self.t_pe = self.ut + 0.37 * self.period(mu)
        self.nodes, self.executor, self.warp = [], False, None
        self.target_soi_ut = None
        self.target, self.refused, self.corrections = c["moon"], [], 0
        self.rails, self.exited_ut = 0, None
        self.throttle, self.pointing, self.commit = 0.0, False, ""
        self.burns, self.frames = [], 0

    # -- the conic
    def period(self, mu):
        return 2.0 * math.pi * math.sqrt(self.sma ** 3 / mu)

    def mu(self):
        return SUN_MU if self.body == "Sun" else mlib._body_gravity(self.body)[0]

    def radius(self):
        return 261_600_000.0 if self.body == "Sun" else mlib._body_gravity(self.body)[1]

    def soi(self):
        return float("inf") if self.body == "Sun" else mlib._body_gravity(self.body)[2]

    def set_conic(self, r, v, inbound_from=None):
        """A conic with speed v at its own periapsis r, periapsis now; or, with
        inbound_from, one that has just crossed that radius inward."""
        mu = self.mu()
        self.sma = 1.0 / (2.0 / r - v * v / mu)
        self.ecc = 1.0 - r / self.sma
        self.t_pe = self.ut
        if inbound_from is not None:
            self.t_pe = self.ut + self.climb_time(inbound_from)

    def climb_time(self, r):
        a, e, mu = self.sma, self.ecc, self.mu()
        if a > 0:
            big = math.acos((1.0 - r / a) / e)
            return (big - e * math.sin(big)) * math.sqrt(a ** 3 / mu)
        big = math.acosh((1.0 - r / a) / e)
        return (e * math.sinh(big) - big) * math.sqrt(-a ** 3 / mu)

    def exit_ut(self):
        if self.body == "Sun":
            return self.target_soi_ut
        if self.sma > 0 and self.sma * (1.0 + self.ecc) < self.soi():
            return None
        return self.t_pe + self.climb_time(self.soi())

    # -- time
    def advance(self, target):
        while True:
            events = [(target, "stop")]
            if self.executor and self.nodes:
                events.append((self.nodes[0]["ut"], "burn"))
            if self.exit_ut() is not None:
                events.append((self.exit_ut(), "soi"))
            ut, kind = min(events)
            self.ut = max(self.ut, ut)
            if self.sma > 0 and self.body != "Sun":
                while self.t_pe < self.ut:
                    self.t_pe += self.period(self.mu())
            if kind == "stop":
                return
            if kind == "burn":
                self.burn(self.nodes.pop(0))
                self.executor = bool(self.nodes)
            else:
                self.cross()
                self.warp = None
                return

    def burn(self, node):
        self.burns.append((self.body, node["ut"], node["dv"]))
        if node.get("moon_return"):
            r = self.sma                         # a round park: any point is the apsis
            mu, rad, soi = mlib._body_gravity(self.body)
            self.set_conic(r, math.sqrt(mu / r) + node["dv"])
            return
        peri = self.sma * (1.0 - self.ecc)
        speed = math.sqrt(self.mu() * (2.0 / peri - 1.0 / self.sma)) + node["dv"]
        self.set_conic(peri, speed)

    def cross(self):
        c = self.c
        if self.body == c["moon"]:
            self.body = "Kerbin"
            pe = 600_000.0 + c.get("pe", 150_000.0)
            self.set_conic(pe, math.sqrt(self.mu() * (2.0 / pe - 2.0 / (pe + c["fall_top"]))),
                           inbound_from=c["fall_from"])
        elif self.body == "Kerbin":
            self.exit_speed = math.sqrt(self.mu() * (2.0 / self.soi() - 1.0 / self.sma))
            self.body, self.sma, self.ecc, self.t_pe = "Sun", 1.7e10, 0.2, self.ut - 1e6
            self.exited_ut = self.ut
            if c["meets_duna"]:
                self.target_soi_ut = c["entry"]
        elif self.body == "Sun":
            self.body, self.target_soi_ut = "Duna", None
            peri = 620_000.0
            self.set_conic(peri, math.sqrt(c["v_inf"] ** 2 + 2.0 * self.mu() / peri),
                           inbound_from=self.soi())
        else:
            raise AssertionError("left " + self.body)

    # -- the seam
    def read_snapshot(self):
        self.frames += 1
        if self.frames > 4000:
            raise EOFError("the machine never finished: %s at %s" % (self.body, self.ut))
        if self.warp is not None:
            self.advance(self.warp)
            self.warp = None
        elif self.executor and self.nodes:
            self.advance(self.nodes[0]["ut"] + 1.0)
        else:
            self.advance(self.ut + max(5.0, 0.5 * mlib.RAILS_WARP_RATES[self.rails]
                                       if self.rails else 0.0))
        if self.throttle > 0 and self.nodes:
            node = self.nodes[0]
            node["dv"] = max(0.0, node["dv"] - 3.0)
            if self.c["corrections_work"]:
                self.target_soi_ut = self.c["entry"]
        node = self.nodes[0] if self.nodes else None
        ap = self.sma * (1.0 + self.ecc) - self.radius()
        exit_ut = self.exit_ut()
        nxt = {self.c["moon"]: "Kerbin", "Kerbin": "Sun", "Sun": "Duna"}.get(self.body, "")
        # Never the same reading twice: the frozen-telemetry detector watches it.
        alt = self.sma * (1.0 - self.ecc) - self.radius() + 1e5 + self.ut % 9973.0
        return snap(
            ut=self.ut, body=self.body, situation="ORBITING", altitude=alt,
            apoapsis=ap, periapsis=self.sma * (1.0 - self.ecc) - self.radius(),
            eccentricity=self.ecc, time_to_periapsis=self.t_pe - self.ut,
            time_to_soi=(exit_ut - self.ut) if exit_ut else float("nan"),
            next_body=nxt if exit_ut else "",
            next_pe=(self.c.get("pe", 150_000.0) if nxt == "Kerbin" else 300_000.0)
            if exit_ut else float("nan"),
            node_count=len(self.nodes), node_ut=node["ut"] if node else float("nan"),
            node_dv=abs(node["dv"]) if node else float("nan"),
            node_executor_enabled=1 if self.executor else 0,
            ap_error=1.0 if self.pointing else 90.0, throttle=self.throttle,
            warp_mode=mlib.WARP_RAILS if self.rails else mlib.WARP_NONE,
            warp_rate=float(mlib.RAILS_WARP_RATES[self.rails]) if self.rails else 1.0,
            available_thrust=250_000.0, vessel_mass=13_000.0, liquid_fuel=400.0,
            angular_velocity=0.001, seam_commit_result=self.commit)

    def perform(self, action):
        super().perform(action)
        kind = action.kind
        if kind == mlib.ACTION_MJ_PLAN_MOON_RETURN:
            self.nodes.append({"ut": self.c["burn"], "dv": self.c["return_dv"],
                               "moon_return": True})
        elif kind == mlib.ACTION_ADD_MANEUVER_NODE:
            self.nodes.append({"ut": action.node_ut, "dv": action.value})
        elif kind == mlib.ACTION_MJ_PLAN_COURSE_CORRECT:
            coming = {self.body} | ({"Duna"} if self.target_soi_ut else set())
            if PARENT[self.target] not in coming:
                self.refused.append((self.ut, self.target))
                return
            # The cheapest burn on the way: far ahead for the first, now for the later ones.
            ut, dv = ((self.c["node"], self.c["correction"]) if not self.corrections
                      else (self.ut + 20.0, 12.0))
            self.corrections += 1
            self.nodes.append({"ut": max(ut, self.ut + 20.0), "dv": dv})
        elif kind == mlib.ACTION_SET_TARGET_BODY:
            if not self.c["deaf"]:
                self.target = action.text
        elif kind == mlib.ACTION_SET_RAILS_WARP:
            self.rails = int(action.value)
        elif kind in (mlib.ACTION_SET_PHYSICS_WARP, mlib.ACTION_CANCEL_WARP):
            self.rails = 0
        elif kind == mlib.ACTION_MJ_EXECUTE_NODES:
            self.executor = True
        elif kind == mlib.ACTION_MJ_ABORT_AND_CLEAR_NODES:
            self.nodes, self.executor = [], False
        elif kind == mlib.ACTION_WARP_TO_UT:
            self.warp = action.value
        elif kind == mlib.ACTION_AP_POINT_NODE:
            self.pointing = True
        elif kind == mlib.ACTION_SET_THROTTLE:
            self.throttle = action.value
        elif kind == mlib.ACTION_CUT_THROTTLE:
            self.throttle = 0.0
        elif kind == mlib.ACTION_PARSEK_COMMIT_TREE:
            self.commit = "OK"


def _lane(name):
    """The world's inputs: the fixture's park and the spec header's numbers."""
    mun = name == B50
    return {
        B49: dict(burn=5_281_193.0, return_dv=157.5, correction=15.0, node=7_258_396.0,
                  entry=11_555_429.0, v_inf=959.0, meets_duna=False),
        # B49K's escape already passes 18,000 km from Duna, inside its sphere.
        B49K: dict(burn=5_278_281.0, return_dv=157.5, correction=2.5, node=7_361_840.0,
                   entry=11_679_237.0, v_inf=972.0, meets_duna=True),
        B50: dict(burn=5_292_373.0, return_dv=224.3, correction=21.4, node=7_304_673.0,
                  entry=11_091_430.0, v_inf=887.0, meets_duna=False)}[name] | dict(
        jump=_jump_ut(name), deaf=False, corrections_work=True, moon="Mun" if mun else "Minmus",
        sma=339_568.969 if mun else 98_463.595, ecc=0.00013 if mun else 0.00029,
        # The fall to Kerbin: its apoapsis and the radius it starts at (the moon's SOI edge).
        fall_top=11_238_573.0 if mun else 46_871_909.0,
        fall_from=10_887_388.0 if mun else 46_797_065.0)


def _fly(name, **over):
    world = World(dict(_lane(name), **over))
    code, result = run(b49_moon_kerbin_planet.SPEC, _raw(name), world, budget=100_000.0)
    return world, code, result


class WholeFlightTests(unittest.TestCase):
    # (first Kerbin burn UT, escape m/s, Duna capture m/s) as the spec headers state them.
    HEADER = {B49: (5_475_344.0, 152.0, 524.0), B49K: (5_472_432.0, 264.0, 533.0),
              B50: (5_317_927.0, 213.0, 475.0)}

    def test_every_lane_flies_to_the_commit(self):
        for name in LANES:
            with self.subTest(name):
                world, code, result = _fly(name)
                self.assertEqual(mlib.MISSION_OK, result["verdict"], result)
                self.assertEqual(0, code)
                self.assertEqual("Duna", world.body)
                self.assertEqual("OK", world.commit)
                kinds = [a.kind for a in world.actions]
                self.assertEqual(1, kinds.count(mlib.ACTION_PARSEK_COMMIT_TREE))
                self.assertEqual(1, kinds.count(mlib.ACTION_MJ_PLAN_MOON_RETURN))
                self.assertEqual(3, kinds.count(mlib.ACTION_MJ_PLAN_COURSE_CORRECT))
                for refused in (mlib.ACTION_MJ_PLAN_TRANSFER,
                                mlib.ACTION_MJ_PLAN_INTERPLANETARY_TRANSFER,
                                mlib.ACTION_MJ_PLAN_CAPTURE):
                    self.assertNotIn(refused, kinds)
                self.assertTrue(all(a["met"] for a in result["assertions"]))
                names = [a["name"] for a in result["assertions"]]
                self.assertEqual(name == B49K, "parentParkRevolutions" in names)
                self.assertIn("flightCompleted", names)

    def test_the_burns_are_the_headers(self):
        for name in LANES:
            with self.subTest(name):
                world, _code, _result = _fly(name)
                first_ut, escape, capture = self.HEADER[name]
                kerbin = [b for b in world.burns if b[0] == "Kerbin"]
                duna = [b for b in world.burns if b[0] == "Duna"]
                self.assertAlmostEqual(first_ut, kerbin[0][1], delta=60.0)
                self.assertAlmostEqual(escape, kerbin[-1][2], delta=2.0)
                self.assertEqual(1, len(duna))
                self.assertAlmostEqual(-capture, duna[0][2], delta=2.0)
                planet = _params(name).legs.legs[-1]
                self.assertAlmostEqual(planet.escape_soi_speed, world.exit_speed, delta=0.5)
                if name == B49K:
                    self.assertEqual(2, len(kerbin))
                    self.assertAlmostEqual(-101.0, kerbin[0][2], delta=2.0)
                    self.assertAlmostEqual(3 * 33_796.0, kerbin[1][1] - kerbin[0][1], delta=50.0)
                else:
                    self.assertEqual(1, len(kerbin))

    def test_the_accepted_periapsis_window_stays_flyable(self):
        for name in LANES:
            p = _params(name)
            for pe in (p.depart_periapsis_min + 1.0, p.depart_periapsis_max - 1.0):
                with self.subTest("%s pe=%.0f" % (name, pe)):
                    _world, _code, result = _fly(name, pe=pe)
                    self.assertEqual(mlib.MISSION_OK, result["verdict"], result)

    def test_a_missed_periapsis_never_reaches_the_escape(self):
        world, _code, result = _fly(B49, pe=500_000.0)
        self.assertNotEqual(mlib.MISSION_OK, result["verdict"])
        self.assertEqual(1, len(world.burns))

    def test_the_planet_is_targeted_before_every_correction_plan(self):
        for name in LANES:
            with self.subTest(name):
                world, _code, _result = _fly(name)
                self.assertEqual("Duna", world.target)
                self.assertEqual([], world.refused)
                seen = [a for a in world.actions
                        if a.kind in (mlib.ACTION_SET_TARGET_BODY,
                                      mlib.ACTION_MJ_PLAN_COURSE_CORRECT)]
                self.assertTrue(all(a.text == "Duna" for a in seen
                                    if a.kind == mlib.ACTION_SET_TARGET_BODY))
                kinds = [a.kind for a in seen]
                # Once when the planet leg starts, then once with each plan.
                self.assertEqual([mlib.ACTION_SET_TARGET_BODY]
                                 + [mlib.ACTION_SET_TARGET_BODY,
                                    mlib.ACTION_MJ_PLAN_COURSE_CORRECT] * 3, kinds)

    def test_a_correction_with_no_node_and_no_encounter_ends_the_flight_at_once(self):
        # Flight 1 (2026-12-22_1232): the target stays the save's moon, MechJeb refuses.
        for name in (B49, B50):
            with self.subTest(name):
                world, _code, result = _fly(name, deaf=True)
                self.assertEqual(mlib.MISSION_FLAKE, result["verdict"])
                self.assertIn(mlib.MKP_NO_CORRECTION_GIVEUP, result["reason"])
                self.assertEqual(mlib.PLAN_MAX_ATTEMPTS, len(world.refused))
                self.assertEqual({_lane(name)["moon"]}, {t for _ut, t in world.refused})
                self.assertLess(world.ut - world.refused[0][0], 60.0)
                self.assertLess(world.ut - world.exited_ut, 200_000.0)

    def test_a_refused_correction_does_not_end_a_flight_that_meets_the_planet(self):
        world, _code, result = _fly(B49K, deaf=True)
        self.assertTrue(world.refused)
        self.assertEqual(mlib.MISSION_OK, result["verdict"], result)

    def test_corrections_that_never_meet_the_planet_end_the_flight(self):
        world, _code, result = _fly(B49, corrections_work=False)
        self.assertEqual(mlib.MISSION_FLAKE, result["verdict"])
        self.assertIn(mlib.MKP_NO_ENCOUNTER_GIVEUP, result["reason"])
        self.assertEqual(3, world.corrections)
        self.assertEqual("Sun", world.body)
        self.assertLess(world.ut, _lane(B49)["entry"])

    def test_the_escape_report_names_the_sun_as_the_frame(self):
        _world, _code, result = _fly(B49)
        row = next(a for a in result["assertions"] if a["name"] == "leg1Duna.escapedHomeSoi")
        self.assertEqual("Sun", row["parentBody"])


# --------------------------------------------------------------------------------
# 4. THE ROWS
# --------------------------------------------------------------------------------
class RowTests(unittest.TestCase):

    def test_a_flight_that_never_left_reports_every_claim_unmet(self):
        for name in LANES:
            p = _params(name)
            for state in (None, mlib.mkp_initial_state(p)):
                rows = {r.name: r for r in mlib.evaluate_mkp_assertions([], p, state)}
                self.assertFalse(any(r.met for r in rows.values()))
                self.assertIn("departedMoon", rows)
                self.assertIn("flightCompleted", rows)
                self.assertEqual(name == B49K, "parentParkRevolutions" in rows)
                for row in rows.values():
                    row.to_dict()

    def test_too_few_kerbin_revolutions_are_unmet(self):
        p = _params(B49K)
        park = dataclasses.replace(mlib.b5_initial_state(p.legs.legs[0]),
                                   capture_apoapsis=8e6, capture_periapsis=150e3)
        flight = dataclasses.replace(mlib.b5_initial_state(p.legs.legs[1]),
                                     escape_node_ut=1000.0 + 33_796.0 * 1.2)
        tour = dataclasses.replace(mlib.mtour_initial_state(p.legs), flight=flight, leg_index=1,
                                   finished_legs=(park,), leg_exit_uts=(1000.0,))
        st = dataclasses.replace(mlib.mkp_initial_state(p), tour=tour, block=mlib.MKP_LEGS)
        self.assertAlmostEqual(1.2, mlib.mkp_park_revolutions(p, st), places=2)
        rows = {r.name: r for r in mlib.evaluate_mkp_assertions([], p, st)}
        self.assertFalse(rows["parentParkRevolutions"].met)


# --------------------------------------------------------------------------------
# 5. THE SHELL AND THE SPECS
# --------------------------------------------------------------------------------
class ShellAndSpecTests(unittest.TestCase):

    def test_the_shell_is_b47s(self):
        mine, b47 = b49_moon_kerbin_planet.SPEC, b47_jool_moon_tour.SPEC
        self.assertEqual("b49_moon_kerbin_planet", mine.name)
        for key in ("allow_rails_warp", "max_physics_warp", "settle_frames"):
            self.assertEqual(getattr(b47, key), getattr(mine, key), key)
        a, b = b49_moon_kerbin_planet.make_control(), b47_jool_moon_tour.make_control()
        for key in ("_read_docking", "_read_node_executor", "_read_periapsis", "_use_mechjeb"):
            self.assertEqual(getattr(b, key), getattr(a, key), key)

    def test_flighteff_names_the_machine(self):
        import flighteff
        self.assertEqual("mkp_decide", flighteff.MISSION_MACHINES["b49_moon_kerbin_planet"])

    def test_the_wait_is_jumped_before_the_recording_starts(self):
        for name in LANES:
            cmds = [s.get("cmd", s.get("phase")) for s in _spec(name)["driver"]["steps"]]
            self.assertEqual(["LoadGame", "StopRecording", "DiscardTree", "SetSetting",
                              "SetSetting", "TimeJump", "StartRecording", "mission",
                              "FlushAndQuit"], cmds)

    def test_the_date_window_brackets_the_first_burn_after_the_jump(self):
        for name in LANES:
            p, lane = _params(name), _lane(name)
            mu, _r, _s = mlib._body_gravity(lane["moon"])
            period = 2.0 * math.pi * math.sqrt(lane["sma"] ** 3 / mu)
            self.assertLess(lane["burn"] - lane["jump"], period)
            self.assertLess(p.depart_node_ut_min, lane["burn"])
            self.assertGreater(p.depart_node_ut_max, lane["burn"])
            self.assertLess(p.depart_node_ut_max, lane["burn"] + period)
            self.assertGreater(p.depart_node_ut_min, lane["burn"] - period)

    def test_the_park_is_the_fixtures(self):
        for name in LANES:
            spec, lane = _spec(name), _lane(name)
            path = os.path.join(_HARNESS, spec["fixture"]["saveTemplate"], "persistent.sfs")
            with open(path, encoding="utf-8") as fh:
                text = fh.read()
            smas = [float(x) for x in re.findall(r"\bSMA = ([0-9.Ee+-]+)", text)]
            self.assertTrue(any(abs(x - lane["sma"]) < 1.0 for x in smas), name)
            # The target the ship starts with, and the mission must replace.
            self.assertEqual([lane["moon"]], re.findall(
                r"TARGET\s*\{\s*type = CelestialBody\s*tgtId = (\w+)", text), name)

    def test_the_log_pins(self):
        for name in LANES:
            contracts = _spec(name)["expectations"]["logContracts"]
            moon = _lane(name)["moon"]
            lines = ["SOI change boundary suppressed in tree mode: %s to %s" % pair
                     for pair in ((moon, "Kerbin"), ("Kerbin", "Sun"), ("Sun", "Duna"))]
            for line in lines:
                self.assertIn(line, contracts["required"])
                self.assertFalse(any(re.search(rx, line) for rx in contracts["forbidden"]), line)
            for bad in ("Kerbin to Mun", "Kerbin to Minmus", "Duna to Ike", "Ike to Duna",
                        "Duna to Sun"):
                line = "SOI change boundary suppressed in tree mode: " + bad
                self.assertTrue(any(re.search(rx, line) for rx in contracts["forbidden"]), bad)


if __name__ == "__main__":
    unittest.main()
