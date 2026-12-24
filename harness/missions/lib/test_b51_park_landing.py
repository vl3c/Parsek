"""Unit tests for startInPark (the B5 machine started in the park it would have captured
into) and lane DSL-1, which flies it through mission b51_park_landing.

    cd harness && python -m unittest discover -s missions/lib -q
"""

import math
import os
import re
import tomllib
import unittest

import mlib
from mlib import TelemetrySnapshot

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

SPEC_PATH = os.path.join(HARNESS_ROOT, "scenarios", "DSL-1-duna-station-landing-record.toml")
UT0 = 72353510.0
STATIC = dict(body="Duna", situation="ORBITING", apoapsis=244857.0, periapsis=234869.0,
              eccentricity=0.0089, angular_velocity=0.001, altitude=240000.0,
              node_executor_enabled=0)


def _spec():
    with open(SPEC_PATH, "rb") as fh:
        return tomllib.load(fh)


def _params(**over):
    base = dict(_spec()["driver"]["missionParams"])
    base.update(over)
    return base


def kinds(actions):
    return [a.kind for a in actions]


class StartInParkParamsTests(unittest.TestCase):

    def test_the_committed_spec_loads(self):
        p = mlib.b5_params_from_dict(_params())
        self.assertTrue(p.start_in_park and p.landing_enabled and p.park_rails_dwell)
        self.assertFalse(mlib.b5_params_from_dict({}).start_in_park)

    def test_a_gate_the_park_would_refuse_is_refused_at_load(self):
        for over in ({"startInOrbit": False}, {"captureEnabled": False, "landingEnabled": False},
                     {"homeBodyName": "Kerbin"}, {"startInOrbitMinPeriapsisMeters": 1000},
                     {"startInOrbitMaxApoapsisMeters": 0},
                     {"startInOrbitMaxApoapsisMeters": 900000},
                     {"startInOrbitMaxEccentricity": 0.5}):
            with self.subTest(over=over), self.assertRaises(ValueError):
                mlib.b5_params_from_dict(_params(**over))


class StartInParkMachineTests(unittest.TestCase):

    def _fly(self):
        """The committed spec's flight on made-up frames; returns (state, actions seen)."""
        p = mlib.b5_params_from_dict(_params())
        st, seen, ut = mlib.b5_initial_state(p), [], UT0

        def step(**kw):
            nonlocal st
            frame = dict(STATIC)
            frame.update(kw)
            st, actions = mlib.b5_decide(st, TelemetrySnapshot(ut=ut, **frame))
            seen.append((st.phase, kinds(actions)))
            return actions

        for _ in range(3):
            step()
            ut += 0.5
        self.assertEqual(mlib.B5_PARK, st.phase)
        self.assertNotIn(mlib.B5_ORBIT, st.phases_reached)
        warp = []
        while not warp:
            warp = [a for a in step() if a.kind == mlib.ACTION_WARP_TO_UT]
            ut += 0.5
        self.assertAlmostEqual(4900.0, warp[0].value - UT0, delta=40.0)
        ut = warp[0].value
        while st.phase == mlib.B5_PARK:
            step()
            ut += 5.0
        self.assertEqual(mlib.B5_DESCENT, st.phase)
        for _ in range(4):
            step(altitude=200000.0, periapsis=-30000.0, vertical_speed=-200.0,
                 landing_ap_enabled=1, situation="SUB_ORBITAL", atmosphere_depth=50000.0)
            ut += 1.0
        ut += 1500.0
        ground = dict(situation="LANDED", altitude=300.0, periapsis=-318000.0,
                      vertical_speed=0.0, horizontal_speed=0.0, landing_ap_enabled=0,
                      warp_mode=mlib.WARP_NONE, atmosphere_depth=50000.0)
        for _ in range(200):
            if st.done:
                break
            marked = st.phase == mlib.B5_SURFACE_COMMIT
            step(seam_command_tag=mlib.B5_TAG_SURFACE_CLASS_MARK if marked else "",
                 seam_command_result="OK" if marked else "",
                 seam_commit_result="OK" if st.phase == mlib.B5_SURFACE_COMMIT else "", **ground)
            ut += 1.0
        return p, st, seen

    def test_an_accepted_ship_waits_a_lap_lands_and_commits(self):
        p, st, seen = self._fly()
        sent = [k for _phase, ks in seen for k in ks]
        self.assertEqual(1, sent.count(mlib.ACTION_MJ_LAND_UNTARGETED))
        self.assertEqual(1, sent.count(mlib.ACTION_PARSEK_COMMIT_TREE))
        for unwanted in (mlib.ACTION_ACTIVATE_STAGE, mlib.ACTION_MJ_ENGAGE_ASCENT,
                         mlib.ACTION_MJ_PLAN_TRANSFER, mlib.ACTION_MJ_EXECUTE_NODES):
            self.assertNotIn(unwanted, sent)
        rows = mlib.evaluate_b5_assertions([], p, phases_reached=st.phases_reached, state=st)
        self.assertEqual([], [r.name for r in rows if not r.met])

    def test_the_rows_leave_out_the_transfer_and_hold_the_rest(self):
        p = mlib.b5_params_from_dict(_params())
        names = [r.name for r in mlib.evaluate_b5_assertions([], p, phases_reached=())]
        self.assertEqual(["capturedInTargetOrbit", "parkedStable", "landedOnTargetBody",
                          "landedStable", "treeCommitted", "surfaceClassMarked",
                          "startedInHomeOrbit"], names)
        orbit_only = mlib.b5_params_from_dict(_params(landingEnabled=False))
        self.assertEqual(["capturedInTargetOrbit", "parkedStable", "treeCommitted",
                          "startedInHomeOrbit"],
                         [r.name for r in mlib.evaluate_b5_assertions(
                             [], orbit_only, phases_reached=())])

    def test_a_ship_outside_the_gate_fails_by_name(self):
        p = mlib.b5_params_from_dict(_params())
        st, ut = mlib.b5_initial_state(p), UT0
        frame = dict(STATIC, body="Ike")
        while not st.done:
            st, actions = mlib.b5_decide(st, TelemetrySnapshot(ut=ut, **frame))
            self.assertEqual([], actions)
            ut += 10.0
        self.assertEqual(mlib.MISSION_ASSERT_FAIL, st.verdict)
        self.assertIn("orbit-start entry gate never met", st.loss_reason)


class Dsl1SpecTests(unittest.TestCase):
    """The lane against the host's bytes and the game's own log shapes."""

    @classmethod
    def setUpClass(cls):
        cls.spec = _spec()

    def test_the_required_patterns_match_the_lines_the_game_writes(self):
        # ParsekFlight.TreeRestore.cs, ParsekTestCommandAddon.StartRecordingImpl and
        # ParsekFlight.MergeFlow.cs (FormatCommitTerminalLine / ...SummaryLine).
        lines = [
            "[Parsek][INFO][Flight] TryRestoreCommittedTreeForSpawnedActiveVessel: restored "
            "tree 'Duna Supply 1' ",
            "[Parsek][INFO][TestCommands] startrecording recordingId=1331a21bddfb49418be6ebec"
            "99dabf98 already=true",
            "[Parsek][INFO][Flight] CommitTreeFlight: starting tree commit at UT=72360000.1",
            "[Parsek][INFO][Flight] CommitTreeFlight terminal: rec=1331a21bddfb49418be6ebec99"
            "dabf98 terminalState=Landed terminalOrbitBody=Duna"]
        required = self.spec["expectations"]["logContracts"]["required"]
        for pattern in required:
            self.assertTrue(any(re.search(pattern, l) for l in lines), pattern)
        capped = ("[Parsek][INFO][Flight] CommitTreeFlight terminal: rec=d23e terminalState="
                  "Docked terminalOrbitBody=Duna (root; summary of 24 recordings over the 20 "
                  "per-line cap)")
        self.assertTrue(re.search(required[-1], capped))
        self.assertFalse(re.search(required[-1], lines[-1].replace("Landed", "Destroyed")))

    @staticmethod
    def _ship(spec, pid):
        """(dry + monopropellant mass t, propellant t) of the host's ship."""
        path = os.path.join(HARNESS_ROOT, spec["fixture"]["saveTemplate"], "persistent.sfs")
        with open(path, encoding="utf-8") as fh:
            text = fh.read()
        ship = text[text.index("\n\t\t\tpersistentId = %d\n" % pid):]
        ship = ship[:ship.index("\n\tROSTER\n")]

        def held(name):
            return sum(float(m) for m in re.findall(
                r"name = %s\n\t+amount = (\S+)" % name, ship))
        dry = sum(float(m) for m in re.findall(r"\n\t\t\t\tmass = (\S+)", ship))
        return dry + held("MonoPropellant") * 0.004, \
            (held("LiquidFuel") + held("Oxidizer")) * 0.005

    def test_the_ship_has_the_fuel_to_land(self):
        entry, = self.spec["fixture"]["liveState"]
        dry, _ = self._ship(self.spec, entry["pid"])
        fuel = entry["partResources"][0]["resources"]
        load = (fuel["LiquidFuel"] + fuel["Oxidizer"]) * 0.005
        dv = 350.0 * 9.80665 * math.log(1.0 + load / dry)
        mu, radius, _soi = mlib._body_gravity("Duna")
        # Deorbit to a -32 km periapsis, then every metre per second left at the ground
        # with no air at all, plus 100 for gravity.
        ra, rp = radius + 244857.0, radius - 32000.0
        slow = math.sqrt(2.0 * mu * rp / (ra * (ra + rp)))
        deorbit = math.sqrt(mu / ra) - slow
        ground = math.sqrt(slow ** 2 + 2.0 * mu * (1.0 / radius - 1.0 / ra))
        self.assertGreater(dv, deorbit + ground + 100.0)

    def test_the_ship_has_the_fuel_for_ike(self):
        """DSI-1, as the owner saved the ship: the Hohmann hop, one correction at its cap."""
        with open(os.path.join(HARNESS_ROOT, "scenarios",
                               "DSI-1-duna-station-ike-orbit-record.toml"), "rb") as fh:
            spec = tomllib.load(fh)
        self.assertNotIn("liveState", spec["fixture"])
        p = mlib.b5_params_from_dict(spec["driver"]["missionParams"])
        mass, load = self._ship(spec, 1567898946)
        dv = 350.0 * 9.80665 * math.log(1.0 + load / mass)
        mu, radius, _soi = mlib._body_gravity("Duna")
        r0 = radius + 239863.0
        # lib/endingsq.py's Ike constants; orbit radius 3,200 km (B23's header).
        ri, mu_i, rp = 3.2e6, 1.8568369e10, 130000.0 + p.course_correct_periapsis
        leave = math.sqrt(2 * mu * ri / (r0 * (r0 + ri))) - math.sqrt(mu / r0)
        slow = math.sqrt(mu / ri) - math.sqrt(2 * mu * r0 / (ri * (r0 + ri)))
        close = math.sqrt(slow ** 2 + 2 * mu_i / rp) - math.sqrt(mu_i / rp)
        self.assertGreater(dv, 1.2 * (leave + close + p.max_correction_dv))


if __name__ == "__main__":
    unittest.main()
