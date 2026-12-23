"""Unit cells for mission `station_pair_dock` (lane LSD-5, fixture built by
harness/tools/build_station_pair_lko.py).

Three groups:

  1. THE PURE MACHINE (`mlib.spair_decide`): the start dwell, the first dock under
     B-DOCK's DOCK phase, the seam transfer and undock (each gated on its own tagged
     OK reply), the switch back to the tug, the back-off and coast, the second dock
     from a FRESH B-DOCK state, and a named give-up in each waiting phase.
  2. THE SHELL, driven end to end over a scripted flight with no krpc and no KSP.
  4. THE PHASING TRANSFER (`phasingTransfer`, lane PHC-0): the pure orbit helpers, the
     SP-XF-* phases over a scripted transfer, their give-ups, and the rails-warp
     predicate.
  5. THE THIRD LEG'S OTHER SHAPES: the re-dock at the first station (RDK-3), the round
     trip with its docked stay and one-lap return (STY-0), that return sent to a third
     station (STY-1), and the re-dock flown by the station (RDK-4).
  3. SPEC / SCHEMA SYNC for every lane flying it (LSD-5, RDK-0, RDK-2 to RDK-4, PHC-0,
     PHC-1, STY-0, STY-1):
     the mission name, the fixture, every required param present and none undeclared, one
     mission step after a load, and the first post-mission WarpToUT / TimeJump past the
     mission's game-time bound.

NO krpc, NO KSP, NO network.
"""

import dataclasses
import os
import sys
import tomllib
import unittest
from unittest import mock

_HERE = os.path.dirname(os.path.abspath(__file__))
_MISSIONS = os.path.dirname(_HERE)                       # harness/missions
_HARNESS = os.path.dirname(_MISSIONS)                    # harness/
if _MISSIONS not in sys.path:
    sys.path.insert(0, _MISSIONS)

import mission_runner              # noqa: E402
import mlib                        # noqa: E402
import station_pair_dock           # noqa: E402
from test_shells import (FakeClock, FakeMissionControl, ResultSink, run,  # noqa: E402
                         snap)

SCHEMA_PATH = os.path.join(_MISSIONS, "station_pair_dock.schema.toml")
SCENARIOS = os.path.join(_HARNESS, "scenarios")
LANE = "LSD-5-route-start-station-moved"
# Every lane that flies this mission; the re-dock lanes (todo ROUTES-FINISH-1-0-6 A7) turn
# `redockSecondTarget` on.
PHASING_LANE = "PHC-0-station-phasing-coast-record"
# The same transfer with no whole laps: half a lap of coast between the burns.
DIRECT_LANE = "PHC-1-station-direct-coast-record"
# The recording lanes of plan-routes-1-0-6 T6.1, T5.0c and T6.6.
ORIGIN_REDOCK_LANE = "RDK-3-origin-redock-record"
STAY_LANE = "STY-0-station-stay-round-trip-record"
FLIP_LANE = "RDK-4-station-flown-redock-record"
# T5.0b: STY-0's flight with a third station in place of the return to the first.
TRIO_LANE = "STY-1-three-station-stay-record"
LANES = (LANE, "RDK-0-redock-transfer-record", "RDK-2-redock-bounce-route-offered",
         PHASING_LANE, DIRECT_LANE, ORIGIN_REDOCK_LANE, STAY_LANE, FLIP_LANE,
         TRIO_LANE)
REDOCK_LANES = LANES[1:3]
FIXTURE = "station-pair-lko"
# The lanes that need Station B's RCS, Station A's one-tank store or Station C.
OTHER_FIXTURES = {STAY_LANE: "station-pair-rcs-lko", FLIP_LANE: "station-pair-rcs-lko",
                  TRIO_LANE: "station-trio-rcs-lko"}
# The fixture's game UT (harness/tools/build_station_pair_lko.py keeps lab-lko-sandbox's).
FIXTURE_UT = 355.83

PARAMS = mlib.spair_params_from_dict({
    "tugName": "LSD5 Tug", "firstTargetName": "Station A",
    "secondTargetName": "Station B", "transferPart": "RadialOreTank",
    "transferPartPid": "4242", "transferResource": "Ore"})
NO_TRANSFER = mlib.spair_params_from_dict({
    "tugName": "LSD5 Tug", "firstTargetName": "Station A",
    "secondTargetName": "Station B"})

# The phasing transfer (lane PHC-0's numbers): down from the start orbit's SMA 699745.83
# to 692245.83, two whole laps on rails, down again to 684745.83, and the station shifted
# onto the tug's orbit.
START_SMA = 699745.83
PHASING_SMA = 692245.83
ARRIVAL_SMA = 684745.83
PHASING = mlib.spair_params_from_dict({
    "tugName": "LSD5 Tug", "firstTargetName": "Station A",
    "secondTargetName": "Station B", "transferPart": "RadialOreTank",
    "transferPartPid": "4242", "transferResource": "Ore",
    "phasingTransfer": True, "phasingSmaMeters": PHASING_SMA,
    "arrivalSmaMeters": ARRIVAL_SMA, "phasingCoastLaps": 2,
    "secondStationPid": "2710513000", "secondStationSmaMeters": START_SMA})
# Lane PHC-1's direct transfer: the same flight with no whole laps.
DIRECT = dataclasses.replace(PHASING, xfer_laps=0.0)


def _s(ut, **kw):
    return snap(ut=ut, **kw)


def _approach(ut, dist, **kw):
    return _s(ut, docking_state="Ready", target_set=True, target_distance=dist, **kw)


def _docking(ut, dist, **kw):
    """A frame with the docking autopilot on; the altitude moves, so the telemetry never
    reads frozen."""
    return _approach(ut, dist, mj_docking_enabled=True, altitude=100000.0 + ut, **kw)


def _docked(ut):
    return _s(ut, docking_state="Docked", target_set=True, target_distance=0.3)


def _seam(ut, tag, result, **kw):
    return _s(ut, seam_command_tag=tag, seam_command_result=result, **kw)


# The whole flight: start dwell, dock A, transfer, undock (the station stays active),
# switch to the tug, back off, coast, dock B, settle.
FLIGHT = [
    _s(100.0),                                               # SP-START entry
    _s(105.0),                                               # -> SP-TARGET1
    _approach(106.0, 40.0),                                  # -> DOCK (leg 1)
    _approach(107.0, 39.0),
    _docked(200.0),                                          # -> SP-SETTLE1
    _s(205.0, docking_state="Docked"),                       # -> SP-SEAM (transfer)
    _seam(206.0, mlib.SPAIR_TAG_TRANSFER, "OK"),             # -> SP-SEAM (undock)
    _seam(207.0, mlib.SPAIR_TAG_UNDOCK, "OK", vessel_name="Station A"),  # -> SP-SWITCH
    _s(208.0, vessel_name="LSD5 Tug"),
    _s(209.0, vessel_name="LSD5 Tug"),
    _s(210.0, vessel_name="LSD5 Tug"),                       # -> SP-BACKOFF
    _s(220.0, vessel_name="LSD5 Tug"),                       # -> SP-COAST
    _s(230.0, vessel_name="LSD5 Tug"),                       # -> SP-TARGET2
    _approach(231.0, 50.0),                                  # -> DOCK (leg 2)
    _approach(232.0, 49.0),
    _docked(400.0),                                          # -> SP-SETTLE2
    _s(405.0, docking_state="Docked"),                       # -> SP-TERMINAL
]


def _walk(frames, params=PARAMS):
    st = mlib.spair_initial_state(params)
    log = []
    for f in frames:
        st, actions = mlib.spair_decide(st, f)
        log.append((st.phase, list(actions)))
        if st.done:
            break
    return st, log


class SPairParamsTests(unittest.TestCase):

    def test_defaults_and_keys(self):
        p = mlib.spair_params_from_dict({})
        self.assertEqual(p.craft_name, "LSD5 Tug")
        self.assertEqual(p.transfer_part, "")
        self.assertEqual(p.backoff_translation, 0.3)
        self.assertEqual(PARAMS.transfer_part_pid, "4242")
        self.assertEqual(PARAMS.transfer_resource, "Ore")

    def test_the_dock_keys_are_b_docks_own(self):
        p = mlib.spair_params_from_dict({"dockTimeoutSeconds": 99, "dockNoProgressSeconds": 33})
        self.assertEqual(p.bdock.dock_timeout, 99.0)
        self.assertEqual(p.bdock.dock_no_progress_seconds, 33.0)


class SPairMachineTests(unittest.TestCase):

    def test_the_whole_flight_reaches_terminal_with_every_assertion_met(self):
        st, log = _walk(FLIGHT)
        self.assertTrue(st.done)
        self.assertIsNone(st.verdict, st.flake_reason)
        self.assertEqual(st.phase, mlib.SPAIR_TERMINAL)
        out = mlib.evaluate_spair_assertions([], PARAMS, st.phases_reached, st)
        self.assertEqual([(o.name, o.met) for o in out], [
            ("firstDocked", True), ("transferred", True), ("undocked", True),
            ("switched", True), ("secondDocked", True)])
        self.assertEqual(st.phases_reached.count(mlib.BDOCK_DOCK), 2)

    def test_the_actions_in_order(self):
        _st, log = _walk(FLIGHT)
        by_phase = [(ph, [a.kind for a in acts]) for ph, acts in log if acts]
        target = [mlib.ACTION_SET_SAS, mlib.ACTION_SET_RCS,
                  mlib.ACTION_CONTROL_FROM_DOCKING_PORT,
                  mlib.ACTION_TARGET_NEAREST_NAMED_VESSEL]
        self.assertEqual(by_phase[0], (mlib.SPAIR_TARGET1, target))
        self.assertEqual(by_phase[1], (mlib.BDOCK_DOCK, [
            mlib.ACTION_SET_SAS, mlib.ACTION_SET_RCS, mlib.ACTION_SET_TARGET_DOCKING_PORT]))
        names = [ph for ph, _k in by_phase]
        self.assertIn(mlib.SPAIR_SETTLE1, names)
        self.assertIn(mlib.SPAIR_SWITCH, names)
        self.assertIn(mlib.SPAIR_TARGET2, names)

    def test_the_seam_commands_and_their_args(self):
        _st, log = _walk(FLIGHT)
        seam = [a for _ph, acts in log for a in acts
                if a.kind == mlib.ACTION_PARSEK_SEAM_COMMAND]
        self.assertEqual([(a.seam_verb, a.seam_tag) for a in seam], [
            ("PartAction", mlib.SPAIR_TAG_TRANSFER), ("PartAction", mlib.SPAIR_TAG_UNDOCK)])
        self.assertEqual(seam[0].seam_args, (
            ("button", "transfer"), ("part", "RadialOreTank"), ("partPid", "4242"),
            ("resource", "Ore")))
        self.assertEqual(seam[1].seam_args, (("button", "undock"),))

    def test_the_switch_names_the_tug_and_the_backoff_translates_backward(self):
        _st, log = _walk(FLIGHT)
        flat = [a for _ph, acts in log for a in acts]
        sw = [a for a in flat if a.kind == mlib.ACTION_SWITCH_TO_NEAREST_NAMED_VESSEL]
        self.assertEqual([a.text for a in sw], ["LSD5 Tug"])
        moves = [a.translation for a in flat if a.kind == mlib.ACTION_SET_TRANSLATION]
        self.assertEqual(moves[0], (0.0, -0.3, 0.0))
        self.assertEqual(moves[1], mlib.ZERO_TRANSLATION)
        targets = [a.text for a in flat if a.kind == mlib.ACTION_TARGET_NEAREST_NAMED_VESSEL]
        self.assertEqual(targets, ["Station A", "Station B"])

    def test_already_the_tug_after_the_undock_issues_no_switch(self):
        frames = list(FLIGHT)
        frames[7] = _seam(207.0, mlib.SPAIR_TAG_UNDOCK, "OK", vessel_name="LSD5 Tug")
        st, log = _walk(frames)
        self.assertIsNone(st.verdict, st.flake_reason)
        flat = [a.kind for _ph, acts in log for a in acts]
        self.assertNotIn(mlib.ACTION_SWITCH_TO_NEAREST_NAMED_VESSEL, flat)
        self.assertTrue(st.switched)

    def test_without_a_transfer_the_seam_undocks_first(self):
        st, log = _walk(FLIGHT[:6], NO_TRANSFER)
        self.assertEqual(st.phase, mlib.SPAIR_SEAM)
        self.assertEqual(st.seam_tag, mlib.SPAIR_TAG_UNDOCK)
        out = mlib.evaluate_spair_assertions([], NO_TRANSFER, st.phases_reached, st)
        self.assertNotIn("transferred", [o.name for o in out])

    def test_a_stale_reply_of_another_tag_does_not_advance_the_seam(self):
        frames = FLIGHT[:6] + [_seam(206.0, mlib.SPAIR_TAG_UNDOCK, "OK")]
        st, _log = _walk(frames)
        self.assertEqual(st.phase, mlib.SPAIR_SEAM)
        self.assertEqual(st.seam_tag, mlib.SPAIR_TAG_TRANSFER)
        self.assertFalse(st.transferred)

    def test_leg_two_starts_from_a_fresh_dock_state(self):
        st, _log = _walk(FLIGHT[:14])
        self.assertEqual(st.phase, mlib.BDOCK_DOCK)
        self.assertEqual(st.leg, 2)
        self.assertFalse(st.inner.docked_confirmed)
        self.assertFalse(st.second_docked)


REDOCK = mlib.spair_params_from_dict({
    "tugName": "LSD5 Tug", "firstTargetName": "Station A",
    "secondTargetName": "Station B", "transferPart": "RadialOreTank",
    "transferPartPid": "4242", "transferResource": "Ore",
    "redockSecondTarget": True, "secondTransferPart": "RadialOreTank",
    "secondTransferPartPid": "5353", "secondTransferResource": "Ore"})
BOUNCE = mlib.spair_params_from_dict({
    "tugName": "LSD5 Tug", "firstTargetName": "Station A",
    "secondTargetName": "Station B", "transferPart": "RadialOreTank",
    "transferPartPid": "4242", "transferResource": "Ore",
    "redockSecondTarget": True})

# The re-dock flight: FLIGHT up to the second settle, then leg 2's seam (transfer,
# undock; the station stays active), the switch, back-off, coast, the third dock (the
# second station again) and its settle.
REDOCK_FLIGHT = FLIGHT[:16] + [
    _s(405.0, docking_state="Docked"),                       # -> SP-SEAM (transfer 2)
    _seam(406.0, mlib.SPAIR_TAG_TRANSFER_2, "OK"),           # -> SP-SEAM (undock 2)
    _seam(407.0, mlib.SPAIR_TAG_UNDOCK_2, "OK", vessel_name="Station B"),  # -> SP-SWITCH
    _s(408.0, vessel_name="LSD5 Tug"),
    _s(409.0, vessel_name="LSD5 Tug"),
    _s(410.0, vessel_name="LSD5 Tug"),                       # -> SP-BACKOFF
    _s(420.0, vessel_name="LSD5 Tug"),                       # -> SP-COAST
    _s(430.0, vessel_name="LSD5 Tug"),                       # -> SP-TARGET3
    _approach(431.0, 50.0),                                  # -> DOCK (leg 3)
    _approach(432.0, 49.0),
    _docked(600.0),                                          # -> SP-SETTLE3
    _s(605.0, docking_state="Docked"),                       # -> SP-TERMINAL
]
# The bounce: no leg-2 transfer, so the leg-2 seam undocks at once.
BOUNCE_FLIGHT = REDOCK_FLIGHT[:17] + [
    _seam(406.0, mlib.SPAIR_TAG_UNDOCK_2, "OK", vessel_name="Station B"),
] + REDOCK_FLIGHT[19:]


class SPairRedockTests(unittest.TestCase):

    def test_the_redock_keys_default_off(self):
        self.assertFalse(PARAMS.redock_second)
        self.assertEqual(PARAMS.second_transfer_part, "")
        self.assertTrue(REDOCK.redock_second)
        self.assertEqual(REDOCK.second_transfer_part_pid, "5353")
        self.assertTrue(mlib.spair_params_from_dict({"redockSecondTarget": "true"}).redock_second)
        self.assertFalse(mlib.spair_params_from_dict({"redockSecondTarget": "no"}).redock_second)

    def test_off_the_flight_still_ends_at_the_second_settle(self):
        # Leg-2 seam keys without redockSecondTarget change nothing.
        st, _log = _walk(FLIGHT, dataclasses.replace(REDOCK, redock_second=False))
        self.assertTrue(st.done)
        self.assertIsNone(st.verdict, st.flake_reason)
        self.assertNotIn(mlib.SPAIR_TARGET3, st.phases_reached)

    def test_the_redock_flight_docks_three_times_and_meets_every_assertion(self):
        st, _log = _walk(REDOCK_FLIGHT, REDOCK)
        self.assertTrue(st.done)
        self.assertIsNone(st.verdict, st.flake_reason)
        self.assertEqual(st.phase, mlib.SPAIR_TERMINAL)
        self.assertEqual(st.phases_reached.count(mlib.BDOCK_DOCK), 3)
        self.assertEqual(st.leg, 3)
        out = mlib.evaluate_spair_assertions([], REDOCK, st.phases_reached, st)
        self.assertEqual([(o.name, o.met) for o in out], [
            ("firstDocked", True), ("transferred", True), ("undocked", True),
            ("switched", True), ("secondDocked", True), ("secondTransferred", True),
            ("secondUndocked", True), ("redocked", True)])

    def test_the_redock_seam_commands_carry_their_own_tags_and_args(self):
        _st, log = _walk(REDOCK_FLIGHT, REDOCK)
        seam = [a for _ph, acts in log for a in acts
                if a.kind == mlib.ACTION_PARSEK_SEAM_COMMAND]
        self.assertEqual([a.seam_tag for a in seam], [
            mlib.SPAIR_TAG_TRANSFER, mlib.SPAIR_TAG_UNDOCK,
            mlib.SPAIR_TAG_TRANSFER_2, mlib.SPAIR_TAG_UNDOCK_2])
        self.assertEqual(len(set(a.seam_tag for a in seam)), 4)
        self.assertEqual(seam[2].seam_args, (
            ("button", "transfer"), ("part", "RadialOreTank"), ("partPid", "5353"),
            ("resource", "Ore")))
        self.assertEqual(seam[3].seam_args, (("button", "undock"),))

    def test_the_redock_switches_twice_and_targets_the_second_station_again(self):
        _st, log = _walk(REDOCK_FLIGHT, REDOCK)
        flat = [a for _ph, acts in log for a in acts]
        sw = [a.text for a in flat if a.kind == mlib.ACTION_SWITCH_TO_NEAREST_NAMED_VESSEL]
        self.assertEqual(sw, ["LSD5 Tug", "LSD5 Tug"])
        targets = [a.text for a in flat if a.kind == mlib.ACTION_TARGET_NEAREST_NAMED_VESSEL]
        self.assertEqual(targets, ["Station A", "Station B", "Station B"])

    def test_the_bounce_undocks_at_once_and_reports_no_second_transfer(self):
        st, log = _walk(BOUNCE_FLIGHT, BOUNCE)
        self.assertTrue(st.done)
        self.assertIsNone(st.verdict, st.flake_reason)
        seam = [a.seam_tag for _ph, acts in log for a in acts
                if a.kind == mlib.ACTION_PARSEK_SEAM_COMMAND]
        self.assertEqual(seam, [mlib.SPAIR_TAG_TRANSFER, mlib.SPAIR_TAG_UNDOCK,
                                mlib.SPAIR_TAG_UNDOCK_2])
        out = mlib.evaluate_spair_assertions([], BOUNCE, st.phases_reached, st)
        names = [o.name for o in out]
        self.assertNotIn("secondTransferred", names)
        self.assertTrue(all(o.met for o in out), out)
        self.assertIn("redocked", names)

    def test_a_third_dock_that_never_targets_flakes_named(self):
        st, _log = _walk(REDOCK_FLIGHT[:24] + [_s(600.0, vessel_name="LSD5 Tug")], REDOCK)
        self.assertEqual(st.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(st.flake_phase, mlib.SPAIR_TARGET3)
        self.assertIn("Station B", st.flake_reason)

    def test_an_unmet_redock_is_reported_unmet(self):
        st, _log = _walk(REDOCK_FLIGHT[:20], REDOCK)
        out = {o.name: o.met for o in mlib.evaluate_spair_assertions(
            [], REDOCK, st.phases_reached, st)}
        self.assertTrue(out["secondUndocked"])
        self.assertFalse(out["redocked"])

    def test_the_game_time_bound_grows_with_the_redock(self):
        p = mlib.spair_params_from_dict({})
        r = mlib.spair_params_from_dict({"redockSecondTarget": True})
        one_turn = (p.target_timeout + p.bdock.dock_timeout + p.settle_seconds
                    + 2 * p.seam_timeout + p.switch_timeout + p.backoff_seconds
                    + p.coast_seconds)
        self.assertAlmostEqual(mlib.spair_game_time_bound(0.0, r)
                               - mlib.spair_game_time_bound(0.0, p), one_turn)


class SPairGiveUpTests(unittest.TestCase):

    def _assert_flake(self, frames, phase, needle):
        st, _log = _walk(frames)
        self.assertTrue(st.done)
        self.assertEqual(st.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(st.flake_phase, phase)
        self.assertIn(needle, st.flake_reason)

    def test_no_first_target_flakes_named(self):
        self._assert_flake(FLIGHT[:2] + [_s(170.0)], mlib.SPAIR_TARGET1, "Station A")

    def test_no_second_target_flakes_named_on_leg_two(self):
        st, _log = _walk(FLIGHT[:13] + [_s(300.0, vessel_name="LSD5 Tug")])
        self.assertEqual(st.verdict, mlib.MISSION_FLAKE)
        self.assertIn("Station B", st.flake_reason)
        self.assertIn("leg 2", st.flake_reason)

    def test_a_seam_error_flakes(self):
        self._assert_flake(FLIGHT[:6] + [_seam(206.0, mlib.SPAIR_TAG_TRANSFER, "ERROR")],
                           mlib.SPAIR_SEAM, "returned ERROR")

    def test_a_seam_never_answered_flakes(self):
        self._assert_flake(FLIGHT[:6] + [_s(300.0)], mlib.SPAIR_SEAM, "never answered")

    def test_a_switch_that_never_takes_flakes(self):
        frames = FLIGHT[:8] + [_s(208.0, vessel_name="Station A"),
                               _s(300.0, vessel_name="Station A")]
        self._assert_flake(frames, mlib.SPAIR_SWITCH, "switch did not take")

    def test_a_broken_switch_streak_restarts(self):
        frames = FLIGHT[:8] + [_s(208.0, vessel_name="LSD5 Tug"),
                               _s(209.0, vessel_name="Station A"),
                               _s(210.0, vessel_name="LSD5 Tug")]
        st, _log = _walk(frames)
        self.assertEqual(st.phase, mlib.SPAIR_SWITCH)
        self.assertEqual(st.switch_streak, 1)


STEADY_REDOCK = dataclasses.replace(REDOCK, stabilize=True)
TUG = "LSD5 Tug"
CALM = 0.01


def _tug(ut, w=CALM):
    return _s(ut, vessel_name=TUG, angular_velocity=w)


def _calm_run(t, name=TUG):
    return [_s(t + i, vessel_name=name, angular_velocity=CALM)
            for i in range(mlib.SPAIR_STEADY_FRAMES)]


def _turn(t, station, undock_tag, spin=0.25):
    """One stabilized turn from the undock's OK reply to the next target: SP-HOLD on
    the station (SAS on its first frame, then the calm run), SP-SWITCH to the tug, the
    SP-STEADY before the back-off, SP-BACKOFF, SP-COAST and the SP-STEADY before the
    target. The last frame enters SP-TARGET2 / SP-TARGET3."""
    f = [_seam(t, undock_tag, "OK", vessel_name=station)]          # -> SP-HOLD
    f += [_s(t + 1, vessel_name=station, angular_velocity=spin)]    # SAS asked
    f += _calm_run(t + 2, station)                                  # -> SP-SWITCH
    f += [_tug(t + 6, 0.4), _tug(t + 7, 0.4), _tug(t + 8, 0.4)]     # -> SP-STEADY
    f += _calm_run(t + 9)                                           # -> SP-BACKOFF
    f += [_tug(t + 23)]                                             # -> SP-COAST
    f += [_tug(t + 33)]                                             # -> SP-STEADY
    f += _calm_run(t + 34)                                          # -> SP-TARGET2/3
    return f


# The stabilized re-dock flight: FLIGHT up to the first transfer's OK, the A turn, the
# B dock and its transfer, the B turn, the third dock and its settle.
STEADY_FLIGHT = (
    FLIGHT[:7] + _turn(207.0, "Station A", mlib.SPAIR_TAG_UNDOCK)
    + [_approach(250.0, 50.0), _approach(251.0, 49.0), _docked(400.0),
       _s(405.0, docking_state="Docked"), _seam(406.0, mlib.SPAIR_TAG_TRANSFER_2, "OK")]
    + _turn(407.0, "Station B", mlib.SPAIR_TAG_UNDOCK_2)
    + [_approach(450.0, 50.0), _approach(451.0, 49.0), _docked(600.0),
       _s(605.0, docking_state="Docked")])


def _walk_with_gates(frames, params):
    """_walk plus the runner's gate lines (mlib.diff_machine_state) per frame."""
    st = mlib.spair_initial_state(params)
    log, gates = [], []
    for f in frames:
        prev = st
        st, actions = mlib.spair_decide(st, f)
        log.append((st.phase, list(actions)))
        gates.append((st.phase, mlib.diff_machine_state(prev, st)))
        if st.done:
            break
    return st, log, gates


class SPairSteadyTests(unittest.TestCase):
    """stabilizeAfterUndock: SP-HOLD on the undocked station, SP-STEADY on the tug
    before the back-off and before the target, each bounded."""

    def test_the_keys_default_off_and_parse(self):
        self.assertFalse(PARAMS.stabilize)
        self.assertFalse(REDOCK.stabilize)
        p = mlib.spair_params_from_dict({
            "stabilizeAfterUndock": True, "stabilizeMaxAngularVelocity": 0.05,
            "stabilizeTimeoutSeconds": 45})
        self.assertTrue(p.stabilize)
        self.assertEqual(p.steady_max_angv, 0.05)
        self.assertEqual(p.steady_timeout, 45.0)
        d = mlib.spair_params_from_dict({"stabilizeAfterUndock": "true"})
        self.assertTrue(d.stabilize)
        self.assertEqual(d.steady_max_angv, 0.03)
        self.assertEqual(d.steady_timeout, 30.0)

    def test_the_stabilized_redock_flight_meets_every_assertion(self):
        st, _log = _walk(STEADY_FLIGHT, STEADY_REDOCK)
        self.assertTrue(st.done)
        self.assertIsNone(st.verdict, st.flake_reason)
        self.assertEqual(st.phase, mlib.SPAIR_TERMINAL)
        self.assertEqual(st.phases_reached.count(mlib.SPAIR_HOLD), 2)
        self.assertEqual(st.phases_reached.count(mlib.SPAIR_STEADY), 4)
        self.assertEqual(st.phases_reached.count(mlib.BDOCK_DOCK), 3)
        self.assertEqual(st.holds_skipped, 0)
        out = mlib.evaluate_spair_assertions([], STEADY_REDOCK, st.phases_reached, st)
        self.assertTrue(all(o.met for o in out), out)

    def test_each_turn_holds_the_station_then_steadies_the_tug_twice(self):
        st, _log = _walk(STEADY_FLIGHT, STEADY_REDOCK)
        seq = [ph for ph in st.phases_reached
               if ph in (mlib.SPAIR_HOLD, mlib.SPAIR_SWITCH, mlib.SPAIR_STEADY,
                         mlib.SPAIR_BACKOFF, mlib.SPAIR_COAST, mlib.SPAIR_TARGET2,
                         mlib.SPAIR_TARGET3)]
        turn = [mlib.SPAIR_HOLD, mlib.SPAIR_SWITCH, mlib.SPAIR_STEADY, mlib.SPAIR_BACKOFF,
                mlib.SPAIR_COAST, mlib.SPAIR_STEADY]
        self.assertEqual(seq, turn + [mlib.SPAIR_TARGET2] + turn + [mlib.SPAIR_TARGET3])

    def test_the_actions_of_a_turn(self):
        _st, log = _walk(STEADY_FLIGHT, STEADY_REDOCK)
        acted = [(ph, [a.kind for a in acts]) for ph, acts in log if acts]
        i = acted.index((mlib.SPAIR_HOLD, [mlib.ACTION_SET_SAS]))
        self.assertEqual(acted[i + 1], (mlib.SPAIR_SWITCH,
                                        [mlib.ACTION_SWITCH_TO_NEAREST_NAMED_VESSEL]))
        self.assertEqual(acted[i + 2], (mlib.SPAIR_STEADY, [
            mlib.ACTION_CONTROL_FROM_DOCKING_PORT, mlib.ACTION_SET_SAS,
            mlib.ACTION_SET_RCS]))
        self.assertEqual(acted[i + 3], (mlib.SPAIR_BACKOFF, [
            mlib.ACTION_CONTROL_FROM_DOCKING_PORT, mlib.ACTION_SET_SAS,
            mlib.ACTION_SET_RCS, mlib.ACTION_SET_TRANSLATION]))
        self.assertEqual(acted[i + 4], (mlib.SPAIR_COAST, [mlib.ACTION_SET_TRANSLATION]))
        self.assertEqual(acted[i + 5], (mlib.SPAIR_STEADY, [mlib.ACTION_SET_SAS]))
        self.assertEqual(acted[i + 6][0], mlib.SPAIR_TARGET2)
        flat = [a for _ph, acts in log for a in acts]
        sw = [a.text for a in flat if a.kind == mlib.ACTION_SWITCH_TO_NEAREST_NAMED_VESSEL]
        self.assertEqual(sw, [TUG, TUG])
        targets = [a.text for a in flat if a.kind == mlib.ACTION_TARGET_NEAREST_NAMED_VESSEL]
        self.assertEqual(targets, ["Station A", "Station B", "Station B"])

    def test_the_gate_lines_carry_the_measured_spin(self):
        _st, _log, gates = _walk_with_gates(STEADY_FLIGHT, STEADY_REDOCK)
        lines = [g for _ph, gs in gates for g in gs]
        self.assertIn("holdStartAngV nan->0.250", lines)
        self.assertIn("holdStartAngV 0.250->0.400", lines)
        self.assertIn("holdCalmAngV nan->0.010", lines)
        hold_gates = [g for ph, gs in gates if ph == mlib.SPAIR_HOLD for g in gs]
        self.assertIn("holdStartAngV nan->0.250", hold_gates)

    def test_a_station_whose_spin_never_dies_flakes_named_within_the_hold_budget(self):
        frames = (FLIGHT[:7]
                  + [_seam(207.0, mlib.SPAIR_TAG_UNDOCK, "OK", vessel_name="Station A")]
                  + [_s(208.0 + i, vessel_name="Station A", angular_velocity=0.2)
                     for i in range(40)])
        st, log = _walk(frames, STEADY_REDOCK)
        self.assertEqual(st.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(st.flake_phase, mlib.SPAIR_HOLD)
        self.assertIn("'Station A' still turning at 0.200 rad/s", st.flake_reason)
        self.assertIn("SAS asked True", st.flake_reason)
        self.assertLessEqual(len(log), 7 + 1 + 32)
        flat = [a.kind for _ph, acts in log for a in acts]
        self.assertNotIn(mlib.ACTION_SWITCH_TO_NEAREST_NAMED_VESSEL, flat)

    def test_a_tug_whose_spin_never_dies_flakes_named(self):
        turn = _turn(207.0, "Station A", mlib.SPAIR_TAG_UNDOCK)
        frames = FLIGHT[:7] + turn[:9] + [_tug(216.0 + i, 0.5) for i in range(40)]
        st, _log = _walk(frames, STEADY_REDOCK)
        self.assertEqual(st.verdict, mlib.MISSION_FLAKE)
        self.assertEqual(st.flake_phase, mlib.SPAIR_STEADY)
        self.assertIn("the tug 'LSD5 Tug' still turning at 0.500 rad/s", st.flake_reason)
        self.assertIn("before the backoff", st.flake_reason)

    def test_an_unread_angular_velocity_is_never_calm(self):
        frames = (FLIGHT[:7]
                  + [_seam(207.0, mlib.SPAIR_TAG_UNDOCK, "OK", vessel_name="Station A")]
                  + [_s(208.0 + i, vessel_name="Station A") for i in range(40)])
        st, _log = _walk(frames, STEADY_REDOCK)
        self.assertEqual(st.flake_phase, mlib.SPAIR_HOLD)
        self.assertIn("at nan rad/s", st.flake_reason)

    def test_a_spike_restarts_the_calm_run(self):
        frames = (FLIGHT[:7]
                  + [_seam(207.0, mlib.SPAIR_TAG_UNDOCK, "OK", vessel_name="Station A"),
                     _s(208.0, vessel_name="Station A", angular_velocity=0.3)]
                  + _calm_run(209.0, "Station A")[:3]
                  + [_s(212.0, vessel_name="Station A", angular_velocity=0.031)])
        st, _log = _walk(frames, STEADY_REDOCK)
        self.assertEqual(st.phase, mlib.SPAIR_HOLD)
        self.assertEqual(st.steady_streak, 0)

    def test_the_tug_active_at_the_undock_skips_the_station_hold(self):
        frames = (FLIGHT[:7]
                  + [_seam(207.0, mlib.SPAIR_TAG_UNDOCK, "OK", vessel_name=TUG),
                     _tug(208.0), _tug(209.0), _tug(210.0), _tug(211.0)])
        st, log = _walk(frames, STEADY_REDOCK)
        self.assertIsNone(st.verdict, st.flake_reason)
        self.assertEqual(st.phase, mlib.SPAIR_STEADY)
        self.assertEqual(st.holds_skipped, 1)
        flat = [a.kind for _ph, acts in log for a in acts]
        self.assertNotIn(mlib.ACTION_SWITCH_TO_NEAREST_NAMED_VESSEL, flat)

    def test_off_the_backoff_asks_no_sas(self):
        _st, log = _walk(REDOCK_FLIGHT, REDOCK)
        backoff = [[a.kind for a in acts] for ph, acts in log
                   if ph == mlib.SPAIR_BACKOFF and acts]
        self.assertEqual(backoff, [[mlib.ACTION_CONTROL_FROM_DOCKING_PORT,
                                    mlib.ACTION_SET_RCS, mlib.ACTION_SET_TRANSLATION]] * 2)

    def test_the_game_time_bound_adds_three_holds_per_turn(self):
        for redock, turns in ((False, 1), (True, 2)):
            with self.subTest(redock=redock):
                off = mlib.spair_params_from_dict({"redockSecondTarget": redock})
                on = dataclasses.replace(off, stabilize=True)
                self.assertAlmostEqual(
                    mlib.spair_game_time_bound(0.0, on) - mlib.spair_game_time_bound(0.0, off),
                    3 * turns * on.steady_timeout)


class _FakeVessel:
    def __init__(self, av):
        self._av = av
        self.orbital_reference_frame = object()

    def angular_velocity(self, frame):
        if self._av is None:
            raise RuntimeError("read fault")
        return self._av


class _FakePart:
    def __init__(self, vessel):
        self.vessel = vessel


class _FakePort:
    def __init__(self, vessel):
        self.part = _FakePart(vessel)


class _FakeSpaceCenter:
    def __init__(self, target_vessel=None, target_docking_port=None):
        self.target_vessel = target_vessel
        self.target_docking_port = target_docking_port


class SPairTargetSpinTelemetryTests(unittest.TestCase):
    """The DOCK line's tgtAngVel: the target vessel's (or targeted port's vessel's)
    angular velocity, fail-closed NaN."""

    read = staticmethod(lambda sc: mission_runner.KrpcMissionControl
                        ._read_target_angular_velocity(None, sc))

    def test_a_targeted_vessel(self):
        self.assertAlmostEqual(self.read(_FakeSpaceCenter(_FakeVessel((0.0, 0.3, 0.4)))), 0.5)

    def test_a_targeted_port_reads_its_vessel(self):
        sc = _FakeSpaceCenter(None, _FakePort(_FakeVessel((0.25, 0.0, 0.0))))
        self.assertAlmostEqual(self.read(sc), 0.25)

    def test_no_target_or_a_fault_is_nan(self):
        import math
        self.assertTrue(math.isnan(self.read(_FakeSpaceCenter())))
        self.assertTrue(math.isnan(self.read(_FakeSpaceCenter(_FakeVessel(None)))))

    def test_the_dock_line_carries_it(self):
        lines = []
        clock = FakeClock()
        log = mission_runner.MissionLogger(sink=lines.append, clock=clock)
        frames = [dataclasses.replace(f, target_angular_velocity=0.255) for f in FLIGHT]
        control = FakeMissionControl(frames)
        params = {"tugName": TUG, "firstTargetName": "Station A",
                  "secondTargetName": "Station B"}
        mission_runner.run_mission(
            station_pair_dock.SPEC, params, "127.0.0.1", 50000, 50001,
            "unused/result.json", 9000.0, control=control, log=log, clock=clock,
            sleep=lambda _s: None, writer=ResultSink())
        dock = [l for l in lines if "] dock dist=" in l]
        self.assertTrue(any("tgtAngVel=0.255" in l for l in dock), dock)


class SPairShellTests(unittest.TestCase):

    def test_shell_flies_the_scripted_flight_to_mission_ok(self):
        control = FakeMissionControl(FLIGHT)
        params = {"tugName": "LSD5 Tug", "firstTargetName": "Station A",
                  "secondTargetName": "Station B", "transferPart": "RadialOreTank",
                  "transferPartPid": "4242", "transferResource": "Ore"}
        code, result = run(station_pair_dock.SPEC, params, control, budget=9000.0)
        self.assertEqual(result["mission"], "station_pair_dock")
        self.assertEqual(result["verdict"], mlib.MISSION_OK, result)
        self.assertEqual(code, 0)
        kinds = [a.kind for a in control.actions]
        self.assertIn(mlib.ACTION_PARSEK_SEAM_COMMAND, kinds)
        self.assertIn(mlib.ACTION_SWITCH_TO_NEAREST_NAMED_VESSEL, kinds)

    def test_the_shell_warps_only_in_the_phasing_coast(self):
        allow = station_pair_dock.SPEC.allow_rails_warp
        self.assertIs(allow, mlib.spair_rails_warp_permitted)
        with mock.patch.object(mlib, "spair_rails_warp_permitted", return_value=True):
            self.assertEqual(station_pair_dock.SPEC.max_physics_warp(object()), 4.0)
        self.assertEqual(station_pair_dock.SPEC.max_physics_warp(object()), 0.0)
        for phase in mlib.SPAIR_PHASES:
            with self.subTest(phase=phase):
                st = dataclasses.replace(mlib.spair_initial_state(PARAMS), phase=phase)
                self.assertFalse(allow(st))
                ph = dataclasses.replace(mlib.spair_initial_state(PHASING), phase=phase)
                self.assertEqual(allow(ph), phase in (mlib.SPAIR_XF_COAST,
                                                      mlib.SPAIR_XF_ALIGN))


# --- 4. THE PHASING TRANSFER ------------------------------------------------------

MU = 3.5316e12
RADIUS = 600000.0


def _orb(ut, sma, **kw):
    """A tug frame on a circular orbit of semi-major axis ``sma`` (apoapsis = periapsis)."""
    alt = sma - RADIUS
    kw.setdefault("vessel_name", "LSD5 Tug")
    return _s(ut, apoapsis=alt, periapsis=alt, eccentricity=0.0, **kw)


# Burn 2's start and warp target for the scripted burn 1 below (its midpoint at UT 240,
# 10 s long, the phasing orbit settled at 692240 m), by whole laps coasted.
def _schedule(laps):
    return mlib.spair_burn2_schedule(240.0, 10.0, 692240.0, laps, MU, 120.0)


BURN2_START, WARP_TARGET = _schedule(2.0)
# The scripted conjunction: the station 15 km above, passing at 72 m/s, closest at MEET_UT.
MEET_AFTER_BURN2 = 120.0
MEET_UT = BURN2_START + MEET_AFTER_BURN2
RADIAL_SEP = 15000.0
ALONG_SPEED = 72.0


def _meet_distance(ut, meet_ut=MEET_UT):
    return (RADIAL_SEP ** 2 + (ALONG_SPEED * (ut - meet_ut)) ** 2) ** 0.5


def _meet_frames(meet_ut=MEET_UT):
    """SP-XF-MEET frames every 0.5 s from 20 s before the closest approach to it."""
    frames = []
    ut = meet_ut - 20.0
    while ut <= meet_ut + 0.01:
        frames.append(_orb(ut, ARRIVAL_SMA, target_set=True,
                           target_distance=_meet_distance(ut, meet_ut),
                           time_to_periapsis=100.0))
        ut += 0.5
    return frames


def phasing_flight(laps=2.0):
    """FLIGHT up to leg 1's coast, then the transfer with ``laps`` whole laps coasted,
    then leg 2's dock."""
    burn2_start, warp_target = _schedule(laps)
    head = FLIGHT[:13]                     # ... through SP-COAST's last frame (230)
    tail = [
        _orb(232.0, START_SMA, target_distance=30.0),           # SP-XF-SEP waits
        _orb(233.0, START_SMA, target_distance=60.0),           # -> SP-XF-ALIGN (1)
        _orb(233.5, START_SMA, ap_error=1.0, target_distance=61.0),
        _orb(234.0, START_SMA, ap_error=1.0, target_distance=62.0),
        _orb(234.5, START_SMA, ap_error=1.0, target_distance=63.0),
        _orb(235.0, START_SMA, ap_error=1.0, target_distance=64.0),   # -> SP-XF-BURN (1)
        _orb(237.0, 699000.0, ap_error=1.0, target_distance=70.0),    # coarse
        _orb(240.0, 695000.0, ap_error=1.0, target_distance=90.0),    # the midpoint
        _orb(244.0, 692600.0, ap_error=1.0, target_distance=120.0),   # fine
        _orb(245.0, 692240.0, ap_error=1.0, target_distance=130.0),   # -> SP-XF-COAST
        _orb(246.0, 692240.0),                                        # settling
        _orb(247.5, 692240.0),                                        # -> warp issued
        _orb(0.5 * (247.5 + warp_target), 692240.0, warp_mode="RAILS", warp_rate=50.0, warping_to=warp_target),
        _orb(warp_target, 692240.0),                                  # -> SP-XF-ALIGN (2)
        _orb(warp_target + 1.0, 692240.0, ap_error=1.0),
        _orb(warp_target + 2.0, 692240.0, ap_error=1.0),
        _orb(warp_target + 3.0, 692240.0, ap_error=1.0),
        _orb(warp_target + 4.0, 692240.0, ap_error=1.0),              # aligned, not due
        _orb(burn2_start, 692240.0, ap_error=1.0),                    # -> SP-XF-BURN (2)
        _orb(burn2_start + 5.0, 688000.0, ap_error=1.0),
        _orb(burn2_start + 10.0, 684740.0, ap_error=1.0),             # -> SP-XF-MEET
    ] + _meet_frames(burn2_start + MEET_AFTER_BURN2)
    return head + tail


def _walk_phasing(frames, params=PHASING, shift_ok=True):
    """Walk the machine; the frame after the shift fires carries its seam reply."""
    st = mlib.spair_initial_state(params)
    log = []
    for f in frames:
        st, actions = mlib.spair_decide(st, f)
        log.append((st.phase, list(actions), f.ut))
        if st.done:
            break
    if st.phase == mlib.SPAIR_XF_SHIFT:
        ut = log[-1][2]
        tail = [_seam(ut + 0.5, mlib.SPAIR_TAG_SHIFT, "OK" if shift_ok else "ERROR"),
                _s(ut + 1.0), _s(ut + 3.0, vessel_name="LSD5 Tug"),
                _approach(ut + 4.0, 180.0), _approach(ut + 5.0, 179.0),
                _docked(ut + 600.0), _s(ut + 605.0, docking_state="Docked")]
        for f in tail:
            st, actions = mlib.spair_decide(st, f)
            log.append((st.phase, list(actions), f.ut))
            if st.done:
                break
    return st, log


class SPairOrbitHelperTests(unittest.TestCase):

    def test_the_period_is_keplers(self):
        self.assertAlmostEqual(mlib.spair_orbit_period(START_SMA, MU), 1957.06, places=1)
        self.assertTrue(mlib.math.isnan(mlib.spair_orbit_period(float("nan"), MU)))
        self.assertTrue(mlib.math.isnan(mlib.spair_orbit_period(-1.0, MU)))

    def test_the_sma_reads_the_apsis_altitudes_and_fails_closed_on_the_defaults(self):
        self.assertEqual(mlib.spair_snapshot_sma(
            _s(1.0, apoapsis=106990.0, periapsis=92500.0), RADIUS), 699745.0)
        self.assertTrue(mlib.math.isnan(mlib.spair_snapshot_sma(_s(1.0), RADIUS)))

    def test_the_radius_solves_keplers_equation(self):
        a, e = START_SMA, 0.01035
        lap = mlib.spair_orbit_period(a, MU)
        # At periapsis (the clock reads a whole lap or zero) and apoapsis (half a lap).
        self.assertAlmostEqual(mlib.spair_orbit_radius(a, e, lap, MU), a * (1 - e), places=3)
        self.assertAlmostEqual(mlib.spair_orbit_radius(a, e, lap / 2, MU), a * (1 + e),
                               places=3)
        # A quarter lap before periapsis: M = 1.5 pi, r = a (1 - e cos E).
        m = 1.5 * mlib.math.pi
        big_e = m
        for _ in range(60):
            big_e = m + e * mlib.math.sin(big_e)
        self.assertAlmostEqual(mlib.spair_orbit_radius(a, e, lap / 4, MU),
                               a * (1 - e * mlib.math.cos(big_e)), places=3)
        self.assertTrue(mlib.math.isnan(mlib.spair_orbit_radius(a, e, float("nan"), MU)))
        self.assertTrue(mlib.math.isnan(mlib.spair_orbit_radius(a, 1.2, 10.0, MU)))

    def test_the_fit_finds_the_closest_approach_of_straight_motion(self):
        # A miss vector off the radial: the closest approach is where the relative
        # position is square to the relative velocity, wherever it lies.
        def dist(t):
            x, y = 14000.0 + 2.0 * (t - 500.0), -900.0 + 72.0 * (t - 500.0)
            return (x * x + y * y) ** 0.5
        samples = [(t, dist(t)) for t in (500.0, 500.5, 501.0, 501.5, 502.0)]
        t0, dmin = mlib.spair_conjunction_fit(samples)
        ts = [500.0 + 0.001 * i for i in range(40000)]
        best = min(ts, key=dist)
        self.assertAlmostEqual(t0, best, places=2)
        self.assertAlmostEqual(dmin, dist(best), places=2)

    def test_the_fit_refuses_too_few_or_unordered_or_a_falling_parabola(self):
        self.assertIsNone(mlib.spair_conjunction_fit([(1.0, 5.0), (2.0, 4.0)]))
        self.assertIsNone(mlib.spair_conjunction_fit([(2.0, 5.0), (1.0, 4.0), (3.0, 3.0)]))
        self.assertIsNone(mlib.spair_conjunction_fit([(1.0, 1.0), (2.0, 3.0), (3.0, 3.5)]))

    def test_the_shift_lands_the_station_the_offset_above_the_tug(self):
        r_tug = 684000.0
        dsma = mlib.spair_shift_dsma(START_SMA, r_tug, RADIAL_SEP, 150.0)
        # The station's radius scales with its SMA: r_tug + 15000 becomes r_tug + 150.
        self.assertAlmostEqual((r_tug + RADIAL_SEP) * (START_SMA + dsma) / START_SMA,
                               r_tug + 150.0, places=6)
        self.assertLess(dsma, -14000.0)
        self.assertTrue(mlib.math.isnan(mlib.spair_shift_dsma(float("nan"), r_tug, 1.0, 0.0)))

    def test_burn_2_burns_half_a_lap_past_the_whole_laps(self):
        lap = mlib.spair_orbit_period(PHASING_SMA, MU)
        start, warp = mlib.spair_burn2_schedule(1000.0, 20.0, PHASING_SMA, 2.0, MU, 120.0)
        self.assertAlmostEqual(start, 1000.0 + 2.5 * lap - 10.0, places=6)
        self.assertAlmostEqual(warp, start - 120.0, places=6)
        self.assertTrue(mlib.math.isnan(mlib.spair_burn2_schedule(
            float("nan"), 20.0, PHASING_SMA, 2.0, MU, 120.0)[0]))

    def test_the_bound_adds_the_transfer(self):
        lap = mlib.spair_orbit_period(PHASING_SMA, MU)
        plain = mlib.spair_game_time_bound(0.0, dataclasses.replace(PHASING, phasing=False))
        self.assertAlmostEqual(mlib.spair_game_time_bound(0.0, PHASING) - plain,
                               mlib.spair_transfer_time_bound(PHASING), places=6)
        self.assertGreater(mlib.spair_transfer_time_bound(PHASING), 2.5 * lap)
        self.assertAlmostEqual(mlib.spair_transfer_time_bound(PHASING)
                               - mlib.spair_transfer_time_bound(DIRECT), 2.0 * lap, places=6)


class SPairPhasingMachineTests(unittest.TestCase):

    def test_the_transfer_flies_to_the_second_dock_with_every_assertion_met(self):
        st, log = _walk_phasing(phasing_flight())
        self.assertTrue(st.done)
        self.assertIsNone(st.verdict, st.flake_reason)
        self.assertEqual(st.phase, mlib.SPAIR_TERMINAL)
        out = mlib.evaluate_spair_assertions([], PHASING, st.phases_reached, st)
        self.assertEqual([(o.name, o.met) for o in out], [
            ("firstDocked", True), ("transferred", True), ("undocked", True),
            ("switched", True), ("secondDocked", True), ("transferBurned", True),
            ("stationShifted", True)])
        order = [ph for ph in st.phases_reached if ph.startswith("SP-XF-")
                 or ph in (mlib.SPAIR_COAST, mlib.SPAIR_TARGET2)]
        self.assertEqual(order, [
            mlib.SPAIR_COAST, mlib.SPAIR_XF_SEP, mlib.SPAIR_XF_ALIGN, mlib.SPAIR_XF_BURN,
            mlib.SPAIR_XF_COAST, mlib.SPAIR_XF_ALIGN, mlib.SPAIR_XF_BURN,
            mlib.SPAIR_XF_MEET, mlib.SPAIR_XF_SHIFT, mlib.SPAIR_XF_SETTLE,
            mlib.SPAIR_TARGET2])

    def test_burn_1s_numbers_schedule_burn_2(self):
        st, _log = _walk_phasing(phasing_flight())
        self.assertEqual(st.xfer_burn1_mid_ut, 240.0)
        self.assertEqual(st.xfer_burn1_seconds, 10.0)
        self.assertEqual(st.xfer_coast_sma, 692240.0)
        self.assertAlmostEqual(st.xfer_burn2_start_ut, BURN2_START, places=6)
        self.assertAlmostEqual(st.xfer_warp_target_ut, WARP_TARGET, places=6)
        self.assertEqual(st.xfer_warp_issues, 1)

    def test_the_burns_translate_backward_coarse_then_fine_and_cut(self):
        _st, log = _walk_phasing(phasing_flight())
        burns = [(ut, a.translation) for ph, acts, ut in log for a in acts
                 if a.kind == mlib.ACTION_SET_TRANSLATION]
        by_ut = dict(burns)
        self.assertEqual(by_ut[235.0], (0.0, -0.3, 0.0))     # burn 1 starts
        self.assertEqual(by_ut[237.0], (0.0, -0.3, 0.0))
        self.assertEqual(by_ut[244.0], (0.0, -0.1, 0.0))     # inside the fine band
        self.assertEqual(by_ut[245.0], mlib.ZERO_TRANSLATION)  # cut

    def test_the_align_turns_sas_off_and_points_prograde(self):
        _st, log = _walk_phasing(phasing_flight())
        align = [acts for ph, acts, ut in log if ut == 233.0][0]
        self.assertEqual([(a.kind, a.value) for a in align], [
            (mlib.ACTION_SET_SAS, 0.0), (mlib.ACTION_SET_RCS, 1.0),
            (mlib.ACTION_AP_POINT_PROGRADE, None)])

    def test_burn_2_waits_for_its_start_even_when_aligned(self):
        _st, log = _walk_phasing(phasing_flight())
        phase_at = {ut: ph for ph, _a, ut in log}
        self.assertEqual(phase_at[WARP_TARGET + 4.0], mlib.SPAIR_XF_ALIGN)
        self.assertEqual(phase_at[BURN2_START], mlib.SPAIR_XF_BURN)

    def test_the_coast_warps_once_to_burn_2s_align(self):
        _st, log = _walk_phasing(phasing_flight())
        warps = [a for _ph, acts, _ut in log for a in acts
                 if a.kind == mlib.ACTION_WARP_TO_UT]
        self.assertEqual(len(warps), 1)
        self.assertAlmostEqual(warps[0].value, WARP_TARGET, places=6)

    def test_no_whole_laps_coasts_half_a_lap_and_flies_every_phase(self):
        # Lane PHC-1: phasingCoastLaps = 0 is a number, not "unset" (the default is 2).
        self.assertEqual(mlib.spair_params_from_dict({"phasingCoastLaps": 0}).xfer_laps, 0.0)
        st, log = _walk_phasing(phasing_flight(laps=0.0), DIRECT)
        self.assertTrue(st.done)
        self.assertIsNone(st.verdict, st.flake_reason)
        self.assertEqual(st.phases_reached, _walk_phasing(phasing_flight())[0].phases_reached)
        self.assertTrue(all(o.met for o in mlib.evaluate_spair_assertions(
            [], DIRECT, st.phases_reached, st)))
        lap = mlib.spair_orbit_period(692240.0, MU)
        self.assertAlmostEqual(st.xfer_burn2_start_ut, 240.0 + 0.5 * lap - 5.0, places=6)
        warps = [(ut, a.value) for _ph, acts, ut in log for a in acts
                 if a.kind == mlib.ACTION_WARP_TO_UT]
        self.assertEqual([ut for ut, _v in warps], [247.5])
        self.assertAlmostEqual(warps[0][1], st.xfer_burn2_start_ut - 120.0, places=6)
        self.assertLess(warps[0][1] - warps[0][0], lap)

    def test_the_shift_fires_just_before_the_closest_approach(self):
        st, log = _walk_phasing(phasing_flight())
        fired = [(ut, a) for _ph, acts, ut in log for a in acts
                 if a.kind == mlib.ACTION_PARSEK_SEAM_COMMAND
                 and a.seam_verb == "SetVesselOrbit"]
        self.assertEqual(len(fired), 1)
        ut, action = fired[0]
        self.assertGreaterEqual(ut, MEET_UT - 0.3 - 1e-9)
        self.assertLess(ut, MEET_UT + 0.5)
        args = dict(action.seam_args)
        self.assertEqual(args["pid"], "2710513000")
        self.assertEqual(args["op"], "shift")
        expected = mlib.spair_shift_dsma(START_SMA, ARRIVAL_SMA, _meet_distance(ut), 150.0)
        self.assertEqual(args["dSma"], "%.1f" % expected)
        self.assertAlmostEqual(st.xfer_meet_dmin, RADIAL_SEP, places=3)
        self.assertEqual(st.xfer_tug_radius, ARRIVAL_SMA)

    def test_phasing_off_leaves_the_coast_handing_over_to_the_target(self):
        st, _log = _walk(FLIGHT)
        self.assertNotIn(mlib.SPAIR_XF_SEP, st.phases_reached)


class SPairPhasingGiveUpTests(unittest.TestCase):

    def _fly(self, frames):
        return _walk_phasing(FLIGHT[:13] + frames)[0]

    def test_the_tug_never_draws_clear(self):
        st = self._fly([_orb(232.0, START_SMA, target_distance=10.0),
                        _orb(600.0, START_SMA, target_distance=12.0)])
        self.assertEqual(st.verdict, mlib.MISSION_FLAKE)
        self.assertIn("never drew 50 m clear", st.flake_reason)

    def test_burn_1_closing_on_the_first_station(self):
        aligned = [_orb(233.0 + 0.5 * i, START_SMA, ap_error=1.0, target_distance=60.0)
                   for i in range(5)]
        st = self._fly([_orb(232.0, START_SMA, target_distance=60.0)] + aligned
                       + [_orb(240.0, 698000.0, ap_error=1.0, target_distance=15.0)])
        self.assertEqual(st.verdict, mlib.MISSION_FLAKE)
        self.assertIn("within 15.0 m of 'Station A'", st.flake_reason)

    def test_burn_1_never_aligns(self):
        st = self._fly([_orb(232.0, START_SMA, target_distance=60.0),
                        _orb(233.0, START_SMA, ap_error=40.0),
                        _orb(400.0, START_SMA, ap_error=40.0)])
        self.assertEqual(st.verdict, mlib.MISSION_FLAKE)
        self.assertIn("burn 1 never aligned", st.flake_reason)

    def _meet(self, frames, shift_ok=True):
        flight = phasing_flight()
        cut = next(i for i, f in enumerate(flight) if f.ut >= MEET_UT - 20.0)
        return _walk_phasing(flight[:cut] + frames, shift_ok=shift_ok)[0]

    def test_a_closest_approach_too_close_is_refused(self):
        frames = [_orb(MEET_UT - 2.0 + 0.5 * i, ARRIVAL_SMA, target_distance=(
            1000.0 ** 2 + (72.0 * (0.5 * i - 2.0)) ** 2) ** 0.5, time_to_periapsis=100.0)
            for i in range(6)]
        st = self._meet(frames)
        self.assertEqual(st.verdict, mlib.MISSION_FLAKE)
        self.assertIn("outside [5000, 30000] m", st.flake_reason)

    def test_a_closest_approach_already_passed_is_a_flake(self):
        frames = [_orb(MEET_UT + 10.0 + 0.5 * i, ARRIVAL_SMA,
                       target_distance=_meet_distance(MEET_UT + 10.0 + 0.5 * i),
                       time_to_periapsis=100.0) for i in range(4)]
        st = self._meet(frames)
        self.assertEqual(st.verdict, mlib.MISSION_FLAKE)
        self.assertIn("passed at ut=", st.flake_reason)

    def test_no_approach_within_the_meet_budget(self):
        frames = [_orb(MEET_UT - 20.0, ARRIVAL_SMA),
                  _orb(MEET_UT + 2000.0, ARRIVAL_SMA)]
        st = self._meet(frames)
        self.assertEqual(st.verdict, mlib.MISSION_FLAKE)
        self.assertIn("no closest approach", st.flake_reason)

    def test_a_refused_shift_is_a_flake(self):
        st = _walk_phasing(phasing_flight(), shift_ok=False)[0]
        self.assertEqual(st.verdict, mlib.MISSION_FLAKE)
        self.assertIn("sp-shift returned ERROR", st.flake_reason)


class SPairPhasingShellTests(unittest.TestCase):

    def test_shell_flies_the_scripted_transfer_to_mission_ok(self):
        flight = phasing_flight()
        st, log = _walk_phasing(flight)
        self.assertIsNone(st.verdict, st.flake_reason)
        # Replay the same frames, plus the seam reply and leg 2's dock, through the shell.
        shift_ut = next(ut for ph, acts, ut in log
                        if any(a.seam_verb == "SetVesselOrbit" for a in acts))
        frames = [f for f in flight if f.ut <= shift_ut]
        frames += [_seam(shift_ut + 0.5, mlib.SPAIR_TAG_SHIFT, "OK"), _s(shift_ut + 1.0),
                   _s(shift_ut + 3.0, vessel_name="LSD5 Tug"),
                   _approach(shift_ut + 4.0, 180.0), _approach(shift_ut + 5.0, 179.0),
                   _docked(shift_ut + 600.0), _s(shift_ut + 605.0, docking_state="Docked")]
        control = FakeMissionControl(frames)
        params = {"tugName": "LSD5 Tug", "firstTargetName": "Station A",
                  "secondTargetName": "Station B", "transferPart": "RadialOreTank",
                  "transferPartPid": "4242", "transferResource": "Ore",
                  "phasingTransfer": True, "phasingSmaMeters": PHASING_SMA,
                  "arrivalSmaMeters": ARRIVAL_SMA, "phasingCoastLaps": 2,
                  "secondStationPid": "2710513000", "secondStationSmaMeters": START_SMA}
        code, result = run(station_pair_dock.SPEC, params, control, budget=90000.0)
        self.assertEqual(result["verdict"], mlib.MISSION_OK, result)
        self.assertEqual(code, 0)
        kinds = [a.kind for a in control.actions]
        self.assertIn(mlib.ACTION_WARP_TO_UT, kinds)


# --- 5. THE THIRD LEG'S OTHER SHAPES ----------------------------------------------

_BASE = {"tugName": TUG, "firstTargetName": "Station A", "secondTargetName": "Station B",
         "transferPart": "RadialOreTank", "transferPartPid": "4242",
         "transferResource": "Ore", "secondTransferPart": "RadialOreTank",
         "secondTransferPartPid": "4343", "secondTransferResource": "Ore"}
ORIGIN_REDOCK_PARAMS = dict(_BASE, redockFirstTarget=True, transferAmount=50,
                            secondTransferAmount=25)
ORIGIN_REDOCK = mlib.spair_params_from_dict(ORIGIN_REDOCK_PARAMS)
STAY_PARAMS = dict(_BASE, returnToFirstTarget=True, stayLaps=5)
STAY = mlib.spair_params_from_dict(STAY_PARAMS)
TRIO = mlib.spair_params_from_dict(dict(STAY_PARAMS, thirdTargetName="Station C"))
FLIP = mlib.spair_params_from_dict(dict(_BASE, redockFromStation=True))
FLIP_STEADY = dataclasses.replace(FLIP, stabilize=True)

START_LAP = mlib.spair_orbit_period(START_SMA, MU)
STAY_END = 406.0 + 5 * START_LAP


def _third_leg_head():
    """FLIGHT up to leg 2's transfer OK (UT 406)."""
    return FLIGHT[:17] + [_seam(406.0, mlib.SPAIR_TAG_TRANSFER_2, "OK")]


def _unsteady_turn(t, station, tag):
    """The un-stabilized turn: the undock's OK, the switch, the back-off, the coast."""
    return [_seam(t, tag, "OK", vessel_name=station),
            _s(t + 1, vessel_name=TUG), _s(t + 2, vessel_name=TUG),
            _s(t + 3, vessel_name=TUG), _s(t + 13, vessel_name=TUG),
            _s(t + 23, vessel_name=TUG)]


def _stay_flight(lead=4000.0, station_sma=START_SMA + 60.0, cut_sma=None,
                 distance=None):
    """The round trip: the stay, the undock, the return lap and the third dock."""
    target = mlib.spair_return_target_sma(station_sma, lead)
    end = STAY_END
    f = _third_leg_head()[:-1]
    f += [_orb(406.0, START_SMA, seam_command_tag=mlib.SPAIR_TAG_TRANSFER_2,
               seam_command_result="OK", docking_state="Docked"),      # -> SP-STAY
          _orb(406.0, START_SMA, docking_state="Docked"),              # warp issued
          _orb(5000.0, START_SMA, docking_state="Docked", warp_mode="RAILS",
               warp_rate=50.0, warping_to=end),
          _orb(end, START_SMA, docking_state="Docked"),                # arrived
          _orb(end + 5.0, START_SMA, docking_state="Docked")]          # -> SP-SEAM (undock)
    t = end + 6.0
    f += _unsteady_turn(t, "Station B", mlib.SPAIR_TAG_UNDOCK_2)       # -> SP-RT-SEP
    t += 24.0
    kw = {"target_lead": lead, "target_sma": station_sma,
          "target_distance": abs(lead) if distance is None else distance}
    f += [_orb(t, START_SMA, target_distance=40.0),
          _orb(t + 1, START_SMA, target_distance=120.0)]               # -> SP-RT-ALIGN
    f += [_orb(t + 2 + i, START_SMA, ap_error=1.0, **kw) for i in range(4)]
    f += [_orb(t + 7, 0.5 * (START_SMA + target), ap_error=1.0, **kw),
          _orb(t + 8, target if cut_sma is None else cut_sma, ap_error=1.0, **kw),
          _orb(t + 9, target if cut_sma is None else cut_sma, **kw),
          _orb(t + 10, target if cut_sma is None else cut_sma, **kw)]  # -> the warp
    return f, t


# The tug on the front point: the port 50 m dead ahead, facing it, nothing moving.
AT_FRONT = {"target_port_position": (0.0, 50.0, 0.0), "target_port_axis": (0.0, -1.0, 0.0),
            "target_port_velocity": (0.0, 0.0, 0.0)}


def _fronted(ut):
    return [_approach(ut + i, 50.0, **AT_FRONT) for i in range(mlib.SPAIR_STEADY_FRAMES)]


def _return_tail(t, sma, distance=400.0):
    arrive = t + 10 + mlib.spair_orbit_period(sma, MU) - 20.0
    return ([_orb(t + 1000, sma, warp_mode="RAILS", warping_to=arrive),
             _orb(arrive, sma, target_distance=distance),              # -> SP-TARGET3
             _approach(arrive + 1, distance)]                          # -> SP-RT-FRONT
            + _fronted(arrive + 2)                                     # -> DOCK (leg 3)
            + [_approach(arrive + 6, 49.0),
               _docking(arrive + 7, 48.0), _docking(arrive + 100, 5.0),
               _docked(arrive + 300), _s(arrive + 305, docking_state="Docked")])


def _fly_stay(params=STAY, **kw):
    f, t = _stay_flight(**kw)
    sma = f[-1].apoapsis + RADIUS
    return _walk(f + _return_tail(t, sma), params)


class SPairItineraryTests(unittest.TestCase):

    def test_each_shapes_legs(self):
        a, b = "Station A", "Station B"
        self.assertEqual(mlib.spair_itinerary(PARAMS), (a, b))
        self.assertEqual(mlib.spair_itinerary(REDOCK), (a, b, b))
        self.assertEqual(mlib.spair_itinerary(ORIGIN_REDOCK), (a, a, b))
        self.assertEqual(mlib.spair_itinerary(STAY), (a, b, a))
        self.assertEqual(mlib.spair_itinerary(FLIP), (a, b, TUG))
        self.assertEqual(mlib.spair_itinerary(TRIO), (a, b, "Station C"))

    def test_two_shapes_or_a_stay_without_the_round_trip_are_refused(self):
        with self.assertRaises(ValueError):
            mlib.spair_params_from_dict({"redockFirstTarget": True, "redockSecondTarget": True})
        with self.assertRaises(ValueError):
            mlib.spair_params_from_dict({"stayLaps": 5})
        with self.assertRaises(ValueError):
            mlib.spair_params_from_dict({"stayLaps": 5, "redockSecondTarget": True})
        for shape in ({}, {"redockSecondTarget": True}):
            with self.assertRaises(ValueError):
                mlib.spair_params_from_dict(dict(shape, thirdTargetName="Station C"))

    def test_the_keys_default_off(self):
        p = mlib.spair_params_from_dict({})
        self.assertFalse(mlib.spair_has_third_leg(p))
        self.assertEqual(p.third_target_name, "")
        self.assertEqual((p.stay_laps, p.transfer_amount, p.second_transfer_amount),
                         (0.0, 0.0, 0.0))

    def test_the_amounts_cap_the_seam_transfers(self):
        self.assertEqual(mlib.spair_transfer_action(ORIGIN_REDOCK).seam_args[-1],
                         ("amount", "50"))
        self.assertEqual(mlib.spair_second_transfer_action(ORIGIN_REDOCK).seam_args[-1],
                         ("amount", "25"))
        self.assertEqual(mlib.spair_transfer_action(PARAMS).seam_args[-1],
                         ("resource", "Ore"))

    def test_the_bound_adds_each_shapes_own_give_ups(self):
        base = mlib.spair_game_time_bound(0.0, REDOCK)
        self.assertAlmostEqual(mlib.spair_game_time_bound(0.0, ORIGIN_REDOCK), base)
        self.assertAlmostEqual(
            mlib.spair_game_time_bound(0.0, STAY) - base,
            STAY.stay_timeout + STAY.xfer_separation_timeout + STAY.return_coast_timeout
            + mlib.SPAIR_RT_MAX_BURNS * (STAY.xfer_align_timeout + STAY.xfer_burn_timeout
                                         + STAY.xfer_settle_seconds)
            + mlib.SPAIR_RT_MAX_DOCKS * STAY.return_front_timeout
            + (mlib.SPAIR_RT_MAX_DOCKS - 1) * STAY.bdock.dock_timeout)
        self.assertAlmostEqual(mlib.spair_game_time_bound(0.0, FLIP) - base,
                               FLIP.switch_timeout)

    def test_rails_warp_only_in_the_stay_and_the_return_lap(self):
        allow = mlib.spair_rails_warp_permitted
        for params, phases in (
                (STAY, {mlib.SPAIR_STAY, mlib.SPAIR_RT_COAST, mlib.SPAIR_TARGET3}),
                (ORIGIN_REDOCK, set()), (FLIP, set())):
            got = {ph for ph in mlib.SPAIR_PHASES if allow(dataclasses.replace(
                mlib.spair_initial_state(params), phase=ph))}
            self.assertEqual(got, phases)


class SPairOriginRedockTests(unittest.TestCase):

    def test_the_first_station_twice_then_the_second(self):
        frames = (_third_leg_head()
                  + _unsteady_turn(407.0, "Station A", mlib.SPAIR_TAG_UNDOCK_2)
                  + [_approach(431.0, 50.0), _approach(432.0, 49.0), _docked(600.0),
                     _s(605.0, docking_state="Docked")])
        st, log = _walk(frames, ORIGIN_REDOCK)
        self.assertTrue(st.done)
        self.assertIsNone(st.verdict, st.flake_reason)
        flat = [a for _ph, acts in log for a in acts]
        self.assertEqual([a.text for a in flat
                          if a.kind == mlib.ACTION_TARGET_NEAREST_NAMED_VESSEL],
                         ["Station A", "Station A", "Station B"])
        out = mlib.evaluate_spair_assertions([], ORIGIN_REDOCK, st.phases_reached, st)
        self.assertTrue(all(o.met for o in out), out)
        self.assertEqual(out[-1].name, "redocked")

    def test_the_second_hold_is_on_the_first_station(self):
        frames = _third_leg_head() + [
            _seam(407.0, mlib.SPAIR_TAG_UNDOCK_2, "OK", vessel_name="Station A")]
        # The stabilized head: replay the A turn's holds from STEADY_FLIGHT.
        steady = dataclasses.replace(ORIGIN_REDOCK, stabilize=True)
        cut = next(i for i, f in enumerate(STEADY_FLIGHT)
                   if f.seam_command_tag == mlib.SPAIR_TAG_UNDOCK_2)
        st, _log = _walk(STEADY_FLIGHT[:cut] + frames[-1:], steady)
        self.assertEqual((st.phase, st.hold_name), (mlib.SPAIR_HOLD, "Station A"))


class SPairReturnMathTests(unittest.TestCase):

    def _at(self, sma, mean):
        """A point of an e = 0.0104 orbit in the plane, periapsis on +x."""
        e, big = 0.0104, mean
        for _ in range(40):
            big = mean + e * mlib.math.sin(big)
        return (sma * (mlib.math.cos(big) - e),
                0.0, sma * (1 - e * e) ** 0.5 * mlib.math.sin(big))

    def test_the_lead_is_signed_and_handedness_free(self):
        for sign in (1.0, -1.0):
            own = (START_SMA, 0.0, 0.0)
            ahead = (START_SMA, 0.0, sign * 20000.0)
            for metres in (3000.0, -3000.0):
                a = metres / START_SMA
                other = (START_SMA * mlib.math.cos(a), 0.0,
                         sign * START_SMA * mlib.math.sin(a))
                self.assertAlmostEqual(mlib.spair_along_track_lead(
                    own, ahead, other, START_SMA), metres, places=3)
        self.assertTrue(mlib.math.isnan(mlib.spair_along_track_lead(
            (1.0, 0.0, 0.0), (1.0, 0.0, 0.0), (0.0, 1.0, 0.0), 1.0)))
        self.assertTrue(mlib.math.isnan(mlib.spair_along_track_lead(
            (float("nan"), 0.0, 0.0), (1.0, 0.0, 0.0), (0.0, 1.0, 0.0), 1.0)))

    def test_one_lap_on_the_target_orbit_closes_the_lead_at_any_point(self):
        # Two-body truth: both orbits share the shape; the tug's SMA is the sized one.
        for lead_m in (5000.0, -5000.0):
            for mean in (0.3, 2.0, 4.5):
                station_mean = mean + lead_m / START_SMA
                own = self._at(START_SMA, mean)
                lead = mlib.spair_along_track_lead(
                    own, self._at(START_SMA, mean + 0.01), self._at(START_SMA, station_mean),
                    START_SMA)
                target = mlib.spair_return_target_sma(START_SMA, lead)
                self.assertEqual(target < START_SMA, lead_m > 0)
                lap = mlib.spair_orbit_period(target, MU)
                station_after = station_mean + 2 * mlib.math.pi * lap / START_LAP
                left = mlib.spair_along_track_lead(
                    own, self._at(START_SMA, mean + 0.01),
                    self._at(START_SMA, station_after), START_SMA)
                self.assertLess(abs(left), 60.0)
                self.assertAlmostEqual(mlib.spair_return_miss(target, START_SMA, lead), 0.0)

    def test_unread_inputs_are_nan(self):
        nan = float("nan")
        self.assertTrue(mlib.math.isnan(mlib.spair_return_target_sma(nan, 1.0)))
        self.assertTrue(mlib.math.isnan(mlib.spair_return_miss(1.0, nan, 1.0)))


class SPairStayTests(unittest.TestCase):

    def test_the_round_trip_meets_every_assertion(self):
        st, log = _fly_stay()
        self.assertTrue(st.done)
        self.assertIsNone(st.verdict, st.flake_reason)
        out = mlib.evaluate_spair_assertions([], STAY, st.phases_reached, st)
        self.assertTrue(all(o.met for o in out), out)
        self.assertTrue({"stayed", "returned", "secondUndocked", "redocked"}
                        <= {o.name for o in out})
        i = st.phases_reached.index(mlib.SPAIR_STAY)
        self.assertEqual([p for p in st.phases_reached[i:] if p.startswith("SP-RT-")],
                         [mlib.SPAIR_RT_SEP, mlib.SPAIR_RT_ALIGN, mlib.SPAIR_RT_BURN,
                          mlib.SPAIR_RT_COAST, mlib.SPAIR_RT_FRONT])

    def test_the_stay_warps_whole_laps_of_the_pairs_orbit_before_the_undock(self):
        st, log = _fly_stay()
        warps = [a.value for _ph, acts in log for a in acts
                 if a.kind == mlib.ACTION_WARP_TO_UT]
        self.assertEqual(len(warps), 2)
        self.assertAlmostEqual(warps[0], STAY_END, places=6)
        self.assertGreater(st.stay_seconds, 5 * START_LAP)
        tags = [a.seam_tag for _ph, acts in log for a in acts
                if a.kind == mlib.ACTION_PARSEK_SEAM_COMMAND]
        self.assertEqual(tags, [mlib.SPAIR_TAG_TRANSFER, mlib.SPAIR_TAG_UNDOCK,
                                mlib.SPAIR_TAG_TRANSFER_2, mlib.SPAIR_TAG_UNDOCK_2])

    def test_a_station_ahead_is_caught_from_below_and_one_behind_from_above(self):
        for lead, forward in ((4000.0, -0.1), (-4000.0, 0.1)):
            with self.subTest(lead=lead):
                st, log = _fly_stay(lead=lead)
                self.assertIsNone(st.verdict, st.flake_reason)
                burn = [a.translation for ph, acts in log if ph == mlib.SPAIR_RT_BURN
                        for a in acts if a.kind == mlib.ACTION_SET_TRANSLATION]
                self.assertEqual(burn, [(0.0, forward, 0.0)])
                self.assertAlmostEqual(st.rt_target_sma,
                                       START_SMA + 60.0 - lead / (3 * mlib.math.pi))

    def test_every_dock_runs_at_the_ordinary_speed(self):
        _st, log = _fly_stay()
        speeds = [a.value for _ph, acts in log for a in acts
                  if a.kind == mlib.ACTION_MJ_ENABLE_DOCKING]
        self.assertEqual(speeds, [0.5, 0.5, 0.5])

    def test_only_a_miss_past_what_the_front_flight_covers_burns_again(self):
        # One smallest burn moves the arrival by about 1,350 m: a miss that size is flown.
        self.assertGreater(STAY.return_tolerance, 1350.0)
        self.assertLessEqual(STAY.return_tolerance, STAY.return_max_miss)
        self.assertLess(STAY.return_max_miss / STAY.return_front_speed,
                        STAY.return_front_timeout)
        target = mlib.spair_return_target_sma(START_SMA + 60.0, 4000.0)
        for short, phase in ((1350.0, mlib.SPAIR_RT_COAST), (1450.0, mlib.SPAIR_RT_ALIGN)):
            with self.subTest(short=short):
                f, _t = _stay_flight(cut_sma=target - short / (3 * mlib.math.pi))
                st, _log = _walk(f, STAY)
                self.assertAlmostEqual(st.rt_miss, -short, places=3)
                self.assertEqual(st.phase, phase)
                self.assertEqual(st.rail_issues, 1 if phase == mlib.SPAIR_RT_COAST else 0)

    def test_a_miss_over_the_limit_after_the_last_burn_gives_up(self):
        f, t = _stay_flight()
        st = mlib.spair_initial_state(STAY)
        for frame in f[:-2]:
            st, _a = mlib.spair_decide(st, frame)
        self.assertEqual(st.phase, mlib.SPAIR_RT_COAST)
        st = dataclasses.replace(st, rt_burns=mlib.SPAIR_RT_MAX_BURNS)
        far = dataclasses.replace(f[-1], target_lead=9000.0)
        st, _a = mlib.spair_decide(st, far)
        self.assertEqual(st.verdict, mlib.MISSION_FLAKE)
        self.assertIn("after 3 burns", st.flake_reason)

    def test_a_station_still_beside_the_tug_is_docked_at_once(self):
        f, t = _stay_flight(lead=150.0, distance=200.0)
        st, _log = _walk(f[:-4], STAY)
        self.assertEqual(st.phase, mlib.SPAIR_TARGET3)
        self.assertTrue(st.returned)
        self.assertEqual(st.rt_burns, 0)

    def test_an_unread_station_orbit_never_sizes_a_burn(self):
        f, t = _stay_flight()
        blind = [dataclasses.replace(x, target_lead=float("nan")) for x in f[:-4]]
        st, _log = _walk(blind + [_orb(t + 400.0, START_SMA, ap_error=1.0)], STAY)
        self.assertEqual(st.flake_phase, mlib.SPAIR_RT_ALIGN)
        self.assertIn("lead of 'Station A'=", st.flake_reason)

    def test_a_pair_that_comes_apart_or_a_stay_that_never_ends_gives_up(self):
        f, _t = _stay_flight()
        cut = next(i for i, x in enumerate(f) if x.warp_mode == "RAILS")
        st, _log = _walk(f[:cut] + [_orb(5000.0, START_SMA, docking_state="Ready")], STAY)
        self.assertIn("came apart", st.flake_reason)
        st, _log = _walk(f[:cut] + [_orb(20000.0, START_SMA, docking_state="Docked",
                                         warp_mode="RAILS")], STAY)
        self.assertIn("docked stay did not end", st.flake_reason)

    def _until(self, frames, phase, params=STAY):
        """The state and the frame index at which ``phase`` is first entered."""
        st = mlib.spair_initial_state(params)
        for i, frame in enumerate(frames):
            st, _a = mlib.spair_decide(st, frame)
            if st.phase == phase:
                return st, i
        self.fail("never entered %s (%s)" % (phase, st.flake_reason))

    def test_the_mission_log_carries_the_stay_and_the_return_numbers(self):
        state_fields = {f.name for f in dataclasses.fields(mlib.SPairState)}
        shown = {name for name, _label in mlib.MACHINE_DIFF_FIELDS}
        for name in ("rail_target_ut", "rail_issues", "stay_start_ut", "stay_seconds",
                     "rt_burns", "rt_lead", "rt_target_sma", "rt_miss", "rt_front_leg",
                     "rt_docks"):
            self.assertIn(name, state_fields)
            self.assertIn(name, shown)

    def test_the_undock_waits_for_the_pair_to_settle_after_the_warp(self):
        f, _t = _stay_flight()
        i = next(i for i, x in enumerate(f) if x.ut == STAY_END)
        st, log = _walk(f[:i + 1] + [_orb(STAY_END + 1.0, START_SMA, docking_state="Docked")],
                        STAY)
        self.assertEqual(st.phase, mlib.SPAIR_STAY)
        self.assertFalse(st.stayed)

    def test_a_warp_that_never_starts_is_asked_for_again(self):
        f, _t = _stay_flight()
        cut = next(i for i, x in enumerate(f) if x.warp_mode == "RAILS")
        late = 406.0 + mlib.SPAIR_XF_WARP_REISSUE_SECONDS
        st, _log = _walk(f[:cut] + [_orb(late - 1.0, START_SMA, docking_state="Docked")], STAY)
        self.assertEqual(st.rail_issues, 1)
        st, _log = _walk(f[:cut] + [_orb(late, START_SMA, docking_state="Docked")], STAY)
        self.assertEqual(st.rail_issues, 2)

    def test_a_warp_past_its_target_is_cancelled_once(self):
        f, _t = _stay_flight()
        cut = next(i for i, x in enumerate(f) if x.warp_mode == "RAILS")
        over = [_orb(STAY_END + d, START_SMA, docking_state="Docked", warp_mode="RAILS")
                for d in (5.0, 10.0)]
        st, log = _walk(f[:cut] + over, STAY)
        self.assertEqual(sum(a.kind == mlib.ACTION_CANCEL_WARP
                             for _ph, acts in log for a in acts), 1)
        self.assertEqual(st.phase, mlib.SPAIR_STAY)

    def test_a_target_within_one_frame_of_thrust_is_not_burned_for(self):
        lead = 20.0 * 3 * mlib.math.pi
        f, _t = _stay_flight(lead=lead, station_sma=START_SMA, distance=400.0)
        st, _i = self._until(f[:-3], mlib.SPAIR_RT_COAST)
        self.assertNotIn(mlib.SPAIR_RT_BURN, st.phases_reached)
        self.assertEqual(st.rt_burns, 1)

    def test_the_cut_leads_by_the_measured_rate(self):
        f, t = _stay_flight()
        st, i = self._until(f, mlib.SPAIR_RT_BURN)
        # 40 m/s of semi-major axis, 0.5 s of lead: cut 20 m short, not 25 m short.
        ut, sma = st.rt_sample
        up = st.rt_direction
        for short, phase in ((25.0, mlib.SPAIR_RT_BURN), (19.0, mlib.SPAIR_RT_COAST)):
            with self.subTest(short=short):
                now = st.rt_target_sma - up * short
                got, _a = mlib.spair_decide(
                    dataclasses.replace(st, rt_sample=(ut, now - up * 40.0)),
                    _orb(ut + 1.0, now))
                self.assertEqual(got.phase, phase)

    def test_each_return_phase_gives_up_on_its_own_budget(self):
        f, _t = _stay_flight()
        for phase, params, frame, words in (
                (mlib.SPAIR_RT_SEP, STAY, {"target_distance": 40.0}, "never drew 100 m clear"),
                (mlib.SPAIR_RT_BURN, STAY, {}, "return burn 1 never brought"),
                (mlib.SPAIR_RT_COAST, STAY, {"warp_mode": "RAILS"},
                 "the return lap did not end")):
            with self.subTest(phase=phase):
                st, i = self._until(f, phase, params)
                got, _a = mlib.spair_decide(st, _orb(f[i].ut + 5000.0, START_SMA, **frame))
                self.assertEqual(got.verdict, mlib.MISSION_FLAKE)
                self.assertEqual(got.flake_phase, phase)
                self.assertIn(words, got.flake_reason)


def _dot(a, b):
    return sum(x * y for x, y in zip(a, b))


def _rotate(v, q):
    """``v`` turned by the unit quaternion ``q`` (w, x, y, z)."""
    w, u = q[0], q[1:]

    def cross(a, b):
        return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2],
                a[0] * b[1] - a[1] * b[0])

    t = tuple(2.0 * c for c in cross(u, v))
    return tuple(a + w * b + c for a, b, c in zip(v, t, cross(u, t)))


class SPairFrontTests(unittest.TestCase):
    """SP-RT-FRONT: the flight to the front of the port before the return dock, and the
    return dock's stall watch."""

    PORT = (0.0, 0.0, 1.0)                    # the port's axis in the simulated world
    ATTITUDES = ((1.0, 0.0, 0.0, 0.0), (0.5, 0.5, 0.5, 0.5), (0.6, 0.0, -0.8, 0.0))

    def _enter(self, ut=0.0):
        """The state on SP-TARGET3 of the return, handed over to SP-RT-FRONT."""
        st = dataclasses.replace(mlib.spair_initial_state(STAY), phase=mlib.SPAIR_TARGET3,
                                 phase_entry_ut=ut, leg=3, returned=True)
        return mlib.spair_decide(st, _approach(ut, 824.0))

    def _fly(self, st, start, velocity, attitude, ut=0.0):
        """A point tug under the emitted RCS translation, one poll of delay, in the tide
        of a 100 km orbit (x radial, z along the track). (state, end UT, closest pass to
        the port, last position)."""
        inverse = (attitude[0],) + tuple(-c for c in attitude[1:])
        r, v = list(start), list(velocity)
        n = 2 * mlib.math.pi / START_LAP
        pending, closest, dt = mlib.ZERO_TRANSLATION, float("inf"), 0.1
        end = ut + 1000.0
        while ut < end:
            frame = _approach(
                ut, _dot(r, r) ** 0.5,
                target_port_position=_rotate(tuple(-c for c in r), inverse),
                target_port_velocity=_rotate(tuple(-c for c in v), inverse),
                target_port_axis=_rotate(self.PORT, inverse))
            st, actions = mlib.spair_decide(st, frame)
            if st.phase != mlib.SPAIR_RT_FRONT:
                return st, ut, closest, r
            push, pending = pending, next(
                a.translation for a in actions if a.kind == mlib.ACTION_SET_TRANSLATION)
            # kRPC's up is -z; about 1.8 m/s^2 sideways and 3.6 along the axis at full.
            force = _rotate((1.8 * push[0], 3.6 * push[1], -1.8 * push[2]), attitude)
            for _ in range(5):
                tide = (3 * n * n * r[0] + 2 * n * v[2], -n * n * r[1], -2 * n * v[0])
                for i in range(3):
                    v[i] += (force[i] + tide[i]) * dt
                    r[i] += v[i] * dt
                closest = min(closest, _dot(r, r) ** 0.5)
            ut += 0.5
        self.fail("never reached the front point: %s at %r" % (st.rt_front_leg, r))

    def test_the_return_flies_to_the_front_before_the_autopilot(self):
        st, actions = self._enter()
        self.assertEqual(st.phase, mlib.SPAIR_RT_FRONT)
        self.assertEqual([a.kind for a in actions], [
            mlib.ACTION_SET_SAS, mlib.ACTION_SET_RCS,
            mlib.ACTION_TARGET_NEAREST_NAMED_VESSEL, mlib.ACTION_SET_TARGET_DOCKING_PORT])
        self.assertEqual((actions[2].text, actions[3].value), ("Station A", 1.0))

    def test_from_any_side_it_ends_in_front_and_never_near_the_station(self):
        for attitude in self.ATTITUDES:
            for start, velocity in (
                    ((0.0, 0.0, -824.0), (0.3, 0.0, 1.0)),     # attempt 3: behind the port
                    ((300.0, 0.0, -1400.0), (1.0, 0.0, 0.0)),  # the widest arrival
                    ((0.0, 0.0, 1500.0), (0.0, 0.0, -1.0)),
                    ((-400.0, 100.0, 10.0), (1.0, 0.0, 0.5)),
                    ((3.0, 0.0, -120.0), (0.0, 0.0, 0.0))):
                with self.subTest(attitude=attitude, start=start):
                    st, ut, closest, r = self._fly(self._enter()[0], start, velocity,
                                                   attitude)
                    self.assertEqual(st.phase, mlib.BDOCK_DOCK)
                    self.assertGreater(closest, 28.0)
                    self.assertLess(_dot((r[0], r[1], r[2] - 50.0),
                                         (r[0], r[1], r[2] - 50.0)) ** 0.5, 6.0)
                    self.assertLess(ut, STAY.return_front_timeout)

    def test_from_the_port_it_backs_out_along_the_axis(self):
        st, _ut, closest, _r = self._fly(self._enter()[0], (0.4, 0.0, 2.1),
                                         (0.0, 0.0, 0.0), self.ATTITUDES[1])
        self.assertEqual(st.phase, mlib.BDOCK_DOCK)
        self.assertGreater(closest, 2.0)

    def test_the_way_round(self):
        way = lambda r: mlib.spair_front_waypoint(  # noqa: E731
            tuple(-c for c in r), self.PORT, 50.0, 30.0)
        self.assertEqual(way((0.0, 0.0, 200.0))[1], "front")
        goal, leg = way((0.0, 0.0, -824.0))
        self.assertEqual(leg, "around")
        self.assertAlmostEqual(_dot(goal[:2], goal[:2]) ** 0.5, 60.0)
        self.assertAlmostEqual(goal[2], 874.0)
        goal, leg = way((0.0, 0.0, -20.0))                      # close behind: away first
        self.assertEqual((leg, goal[0], goal[1]), ("clear", 0.0, 0.0))
        self.assertLess(goal[2], 0.0)
        self.assertIsNone(mlib.spair_front_waypoint(mlib.NAN3, self.PORT, 50.0, 30.0))

    def test_the_translation_has_the_klaw_lanes_signs(self):
        # Right is +x, forward +y, up -z; the station drifting away is chased.
        still = (0.0, 0.0, 0.0)
        push = mlib.spair_front_translation
        for i, sign in ((0, 1), (1, 1), (2, -1)):
            to = tuple(100.0 if k == i else 0.0 for k in range(3))
            drift = tuple(1.0 if k == i else 0.0 for k in range(3))
            self.assertEqual([c * sign for c in push(to, still, 3.0)],
                             [0.4 if k == i else 0.0 for k in range(3)])
            self.assertAlmostEqual(push(still, drift, 3.0)[i] * sign, 0.25)
        self.assertEqual(push(mlib.NAN3, still, 3.0), mlib.ZERO_TRANSLATION)

    def test_a_drift_through_the_front_point_is_not_an_arrival(self):
        st, _a = self._enter()
        moving = dict(AT_FRONT, target_port_velocity=(0.0, -1.0, 0.0))
        for i in range(8):
            st, _a = mlib.spair_decide(st, _approach(1.0 + i, 50.0, **moving))
        self.assertEqual(st.phase, mlib.SPAIR_RT_FRONT)

    def test_an_unread_port_is_asked_for_again_and_never_flown_at(self):
        st, _a = self._enter()
        asks = 0
        for i in range(1, 25):
            st, actions = mlib.spair_decide(st, _approach(float(i), 824.0))
            self.assertEqual(actions[0].translation, mlib.ZERO_TRANSLATION)
            asks += any(a.kind == mlib.ACTION_SET_TARGET_DOCKING_PORT for a in actions)
        self.assertEqual(asks, 2)
        st, actions = mlib.spair_decide(st, _approach(901.0, 824.0))
        self.assertEqual((st.verdict, st.flake_phase),
                         (mlib.MISSION_FLAKE, mlib.SPAIR_RT_FRONT))
        self.assertIn("never reached the point 50 m in front of 'Station A'",
                      st.flake_reason)
        self.assertEqual(actions[0].translation, mlib.ZERO_TRANSLATION)

    def _to_dock(self, st, ut):
        for f in _fronted(ut) + [_approach(ut + 4, 50.0)]:
            st, actions = mlib.spair_decide(st, f)
        self.assertEqual(st.phase, mlib.BDOCK_DOCK)
        self.assertEqual([a.kind for a in actions], [mlib.ACTION_MJ_ENABLE_DOCKING])
        return st

    def _hold(self, st, ut, distance=2.1, seconds=40, wobble=0.02):
        """Hold the autopilot on at ``distance``, RCS burning; until the phase ends."""
        for i in range(seconds):
            st, actions = mlib.spair_decide(st, _docking(
                ut + i, distance + (wobble if i % 2 else 0.0), monopropellant=60.0 - i))
            if st.phase != mlib.BDOCK_DOCK or st.done:
                return st, actions, ut + i
        return st, [], ut + seconds

    def test_a_stalled_return_dock_backs_off_once_then_fails_named(self):
        st = self._to_dock(self._enter()[0], 1.0)
        st, actions, ut = self._hold(st, 100.0)
        self.assertEqual((st.phase, ut), (mlib.SPAIR_RT_FRONT, 130.0))
        self.assertIsNone(st.verdict)
        self.assertEqual(actions[0].kind, mlib.ACTION_MJ_DISABLE_DOCKING)
        st = self._to_dock(st, 200.0)
        self.assertEqual(st.rt_docks, 2)
        st, actions, ut = self._hold(st, 300.0)
        self.assertEqual(ut, 330.0)
        self.assertEqual((st.verdict, st.flake_phase), (mlib.MISSION_FLAKE, mlib.BDOCK_DOCK))
        self.assertIn("the return dock stalled: 2.1", st.flake_reason)
        self.assertIn("attempt 2 of 2", st.flake_reason)
        self.assertEqual([a.kind for a in actions], [mlib.ACTION_MJ_DISABLE_DOCKING])

    def test_a_closing_docked_or_unread_dock_is_no_stall(self):
        fresh = self._to_dock(self._enter()[0], 1.0)
        st = fresh
        for i in range(60):                                     # 1 cm/s
            st, _a = mlib.spair_decide(st, _docking(100.0 + i, 3.0 - 0.01 * i))
        self.assertEqual(st.phase, mlib.BDOCK_DOCK)
        st, _a, _ut = self._hold(fresh, 100.0, seconds=29)
        st, _a = mlib.spair_decide(st, _docking(129.0, float("nan")))
        st, _a, _ut = self._hold(st, 130.0, seconds=29)
        self.assertEqual(st.phase, mlib.BDOCK_DOCK)
        st, _a = mlib.spair_decide(st, dataclasses.replace(
            _docked(165.0), mj_docking_enabled=True, target_distance=2.1))
        self.assertEqual(st.phase, mlib.SPAIR_SETTLE3)

    def test_the_other_docks_have_no_stall_watch_and_no_front_flight(self):
        flight = [_docking(107.0 + i, 2.1, monopropellant=60.0 - i) for i in range(50)]
        st, _log = _walk(FLIGHT[:3] + flight, STAY)
        self.assertEqual((st.phase, st.leg), (mlib.BDOCK_DOCK, 1))
        for params in (REDOCK, STAY):
            st, log = _walk(FLIGHT[:14], params)
            self.assertEqual((st.phase, st.leg), (mlib.BDOCK_DOCK, 2))
            ports = [a for _ph, acts in log for a in acts
                     if a.kind == mlib.ACTION_SET_TARGET_DOCKING_PORT]
            self.assertEqual([a.value for a in ports], [None, None])


    def test_the_shell_flies_the_round_trip_and_logs_the_front_flight(self):
        f, t = _stay_flight()
        lines, clock = [], FakeClock()
        mission_runner.run_mission(
            station_pair_dock.SPEC, STAY_PARAMS, "127.0.0.1", 50000, 50001,
            "unused/result.json", 90000.0,
            control=FakeMissionControl(f + _return_tail(t, f[-1].apoapsis + RADIUS)),
            log=mission_runner.MissionLogger(sink=lines.append, clock=clock), clock=clock,
            sleep=lambda _s: None, writer=ResultSink())
        front = [line for line in lines if "] front leg=" in line]
        self.assertTrue(front, lines[-5:])
        self.assertTrue(any("MISSION-OK" in line for line in lines), lines[-5:])


class SPairThirdStationTests(unittest.TestCase):
    """thirdTargetName: the one-lap return, sent to a third station."""

    def test_only_the_returns_target_changes(self):
        # The same scripted flight decided with and without the third station.
        for lead in (4000.0, -8000.0):
            with self.subTest(lead=lead):
                st_a, log_a = _fly_stay(lead=lead)
                st_c, log_c = _fly_stay(params=TRIO, lead=lead)
                self.assertIsNone(st_c.verdict, st_c.flake_reason)
                self.assertTrue(st_c.done and st_c.redocked)
                self.assertEqual(st_c.phases_reached, st_a.phases_reached)
                self.assertEqual(len(log_c), len(log_a))
                changed = []
                for (ph, a), (_ph, c) in zip(log_a, log_c):
                    if a != c:
                        self.assertEqual([dataclasses.replace(x, text="") for x in a],
                                         [dataclasses.replace(x, text="") for x in c])
                        changed += [(x.kind, x.text, y.text) for x, y in zip(a, c) if x != y]
                self.assertEqual(set(changed), {(mlib.ACTION_TARGET_NEAREST_NAMED_VESSEL,
                                                 "Station A", "Station C")})
                # SP-RT-ALIGN, SP-TARGET3, SP-RT-FRONT and the port again for the dock.
                self.assertEqual(len(changed), 4)

    def test_the_first_leg_and_the_holds_stay_with_the_first_station(self):
        st, log = _fly_stay(params=TRIO)
        targets = [a.text for _ph, acts in log for a in acts
                   if a.kind == mlib.ACTION_TARGET_NEAREST_NAMED_VESSEL]
        self.assertEqual(targets, ["Station A", "Station B", "Station B", "Station C",
                                   "Station C", "Station C", "Station C"])
        steady = dataclasses.replace(TRIO, stabilize=True)
        st = dataclasses.replace(mlib.spair_initial_state(steady), phase=mlib.SPAIR_SEAM,
                                 seam_tag=mlib.SPAIR_TAG_UNDOCK, phase_entry_ut=100.0)
        st, _a = mlib.spair_decide(st, _seam(101.0, mlib.SPAIR_TAG_UNDOCK, "OK"))
        self.assertEqual((st.phase, st.hold_name), (mlib.SPAIR_HOLD, "Station A"))

    def test_the_give_ups_name_the_third_station(self):
        st = dataclasses.replace(mlib.spair_initial_state(TRIO), phase=mlib.SPAIR_TARGET3,
                                 phase_entry_ut=0.0, leg=3, returned=True)
        lost, _a = mlib.spair_decide(st, _s(61.0))
        self.assertIn("'Station C'", lost.flake_reason)
        front, _a = mlib.spair_decide(st, _approach(0.0, 1000.0))
        front, _a = mlib.spair_decide(front, _approach(901.0, 1000.0))
        self.assertIn("in front of 'Station C'", front.flake_reason)
        blind = dataclasses.replace(st, phase=mlib.SPAIR_RT_ALIGN)
        blind, _a = mlib.spair_decide(blind, _s(121.0))
        self.assertIn("lead of 'Station C'", blind.flake_reason)

    def test_the_hosts_place_for_c_is_reached_by_one_prograde_burn(self):
        # Station C sits 8,000 m behind; the docks leave the pair up to about 100 m of
        # semi-major axis off its orbit, over the three laps and the docks before them.
        p = mlib.spair_params_from_dict(_load_spec(TRIO_LANE)["driver"]["missionParams"])
        drift = 3 * mlib.math.pi * 100.0 * (p.stay_laps + 0.5)
        for lead in (-8000.0 - drift, -8000.0, -8000.0 + drift):
            with self.subTest(lead=lead):
                self.assertGreater(-lead, p.return_direct)
                target = mlib.spair_return_target_sma(START_SMA, lead)
                self.assertGreater(target - START_SMA, mlib.SPAIR_RT_MIN_BURN_METERS)
                # The speed the tug meets C with.
                self.assertLess(mlib.math.pi / START_LAP * (target - START_SMA), 2.0)
                self.assertAlmostEqual(
                    mlib.spair_return_miss(target, START_SMA, lead), 0.0)
                self.assertLess(mlib.spair_orbit_period(target, MU),
                                p.return_coast_timeout - p.xfer_settle_seconds)

    def test_the_front_flight_brakes_that_arrival(self):
        fly = SPairFrontTests()
        for attitude in SPairFrontTests.ATTITUDES:
            for start in ((300.0, 0.0, -1400.0), (300.0, 0.0, 1400.0)):
                for speed in (2.5, -2.5):
                    with self.subTest(attitude=attitude, start=start, speed=speed):
                        st, ut, closest, _r = fly._fly(fly._enter()[0], start,
                                                       (0.0, 0.0, speed), attitude)
                        self.assertEqual(st.phase, mlib.BDOCK_DOCK)
                        self.assertGreater(closest, 28.0)
                        self.assertLess(ut, STAY.return_front_timeout)


class SPairTargetPortReadTests(unittest.TestCase):

    def _control(self):
        return mission_runner.KrpcMissionControl(use_mechjeb=True, read_docking=True)

    def test_the_reads_start_with_the_returns_own_port_target(self):
        control = self._control()
        control._conn = type("C", (), {"space_center": type("S", (), {
            "active_vessel": mock.MagicMock(), "target_vessel": None})()})()
        with mock.patch.object(control, "_set_target_docking_port_live"), \
                mock.patch.object(control, "_capture_dock_side_parts"):
            control.perform(mlib.Action(mlib.ACTION_SET_TARGET_DOCKING_PORT))
            self.assertFalse(control._read_target_port_on)
            control.perform(mlib.Action(mlib.ACTION_SET_TARGET_DOCKING_PORT, value=1.0))
            self.assertTrue(control._read_target_port_on)

    def test_the_port_reads_in_the_tugs_axes_and_a_fault_is_unread(self):
        tug, port = mock.MagicMock(), mock.MagicMock()
        tug.velocity.return_value = (1.0, 2.0, 3.0)
        port.part.vessel.velocity.return_value = (1.5, 2.0, 2.0)
        port.position.return_value = (0.0, 50.0, 0.0)
        port.direction.return_value = (0.0, -1.0, 0.0)
        sc = type("S", (), {"target_docking_port": port,
                            "transform_direction": staticmethod(lambda d, _a, _b: d)})()
        control = self._control()
        self.assertEqual(control._read_target_port(sc, tug), (
            (0.0, 50.0, 0.0), (0.5, 0.0, -1.0), (0.0, -1.0, 0.0)))
        port.direction.side_effect = RuntimeError("gone")
        for target in (port, None):
            sc.target_docking_port = target
            got = control._read_target_port(sc, tug)
            self.assertTrue(all(mlib.math.isnan(c) for t in got for c in t))

    def test_a_port_target_stock_dropped_beyond_200_m_is_still_read(self):
        # STY-1's first flight: 456 m out the target was the station again a frame after the
        # port was set, and the tug drifted past it blind.
        tug, port = mock.MagicMock(), mock.MagicMock()
        tug.velocity.return_value = (0.0, 0.0, 0.0)
        port.state.name = "ready"
        port.part.vessel.velocity.return_value = (0.0, -3.4, 0.0)
        port.position.return_value = (0.0, 456.0, 0.0)
        port.direction.return_value = (0.0, -1.0, 0.0)
        station = mock.MagicMock()
        station.parts.docking_ports = [port]

        class Space:
            target_vessel = station
            target_docking_port = property(lambda self: None, lambda self, _port: None)
            transform_direction = staticmethod(lambda d, _a, _b: d)

        control = self._control()
        self.assertTrue(all(mlib.math.isnan(c) for t in control._read_target_port(Space(), tug) for c in t))
        control._set_target_docking_port_live(Space())
        self.assertEqual(control._read_target_port(Space(), tug), (
            (0.0, 456.0, 0.0), (0.0, -3.4, 0.0), (0.0, -1.0, 0.0)))


class _FakeOrbit:
    def __init__(self, sma, angle, body="Kerbin"):
        self.semi_major_axis = sma
        self._angle = angle
        self.body = type("B", (), {"name": body, "non_rotating_reference_frame": object()})()

    def position_at(self, ut, _frame):
        a = self._angle + ut * 0.0032
        return (self.semi_major_axis * mlib.math.cos(a), 0.0,
                self.semi_major_axis * mlib.math.sin(a))


class SPairTargetOrbitReadTests(unittest.TestCase):

    def _read(self, target):
        own = type("V", (), {"orbit": _FakeOrbit(700000.0, 0.0)})()
        sc = type("S", (), {"target_vessel": target, "ut": 100.0})()
        return mission_runner.KrpcMissionControl._read_target_orbit(None, sc, own)

    def test_the_station_ahead_reads_its_sma_and_a_positive_lead(self):
        sma, lead = self._read(type("V", (), {"orbit": _FakeOrbit(700100.0, 0.01)})())
        self.assertEqual(sma, 700100.0)
        self.assertAlmostEqual(lead, 7000.0, places=3)

    def test_no_target_or_another_body_is_unread(self):
        for target in (None, type("V", (), {"orbit": _FakeOrbit(1.0, 0.0, "Mun")})()):
            self.assertTrue(all(mlib.math.isnan(x) for x in self._read(target)))


class SPairFlipTests(unittest.TestCase):

    def _station(self, ut, w=CALM):
        return _s(ut, vessel_name="Station B", angular_velocity=w)

    def _tail(self, t):
        return [_approach(t, 30.0), _approach(t + 1, 29.0), _docked(t + 100),
                _s(t + 105, docking_state="Docked")]

    def test_the_station_flies_onto_the_tug(self):
        frames = (STEADY_FLIGHT[:next(i for i, f in enumerate(STEADY_FLIGHT)
                                      if f.ut == 450.0)]
                  + [self._station(446.0 + i, 0.2) for i in range(3)]      # -> SP-STEADY
                  + _calm_run(449.0, "Station B")                          # -> SP-TARGET3
                  + self._tail(454.0))
        st, log = _walk(frames, FLIP_STEADY)
        self.assertTrue(st.done)
        self.assertIsNone(st.verdict, st.flake_reason)
        flat = [a for _ph, acts in log for a in acts]
        self.assertEqual([a.text for a in flat
                          if a.kind == mlib.ACTION_SWITCH_TO_NEAREST_NAMED_VESSEL],
                         [TUG, TUG, "Station B"])
        self.assertEqual([a.text for a in flat
                          if a.kind == mlib.ACTION_TARGET_NEAREST_NAMED_VESSEL],
                         ["Station A", "Station B", TUG])
        out = mlib.evaluate_spair_assertions([], FLIP_STEADY, st.phases_reached, st)
        self.assertTrue(all(o.met for o in out), out)
        self.assertIn("flipped", [o.name for o in out])

    def test_a_switch_to_the_station_that_never_takes_flakes(self):
        frames = _third_leg_head() + _unsteady_turn(
            407.0, "Station B", mlib.SPAIR_TAG_UNDOCK_2) + [_s(500.0, vessel_name=TUG)]
        st, _log = _walk(frames, FLIP)
        self.assertEqual(st.flake_phase, mlib.SPAIR_FLIP)
        self.assertIn("never read 'Station B'", st.flake_reason)
        # And no number of the tug's own reads is taken for the station's.
        st, _log = _walk(frames[:-1] + [_s(431.0 + i, vessel_name=TUG) for i in range(5)], FLIP)
        self.assertEqual(st.phase, mlib.SPAIR_FLIP)
        self.assertFalse(st.flipped)

    def test_a_turning_station_is_named(self):
        frames = (STEADY_FLIGHT[:next(i for i, f in enumerate(STEADY_FLIGHT)
                                      if f.ut == 450.0)]
                  + [self._station(446.0 + i, 0.2) for i in range(40)])
        st, _log = _walk(frames, FLIP_STEADY)
        self.assertEqual(st.flake_phase, mlib.SPAIR_STEADY)
        self.assertIn("the station 'Station B' still turning", st.flake_reason)


def _load_spec(lane=LANE):
    with open(os.path.join(SCENARIOS, lane + ".toml"), "rb") as fh:
        return tomllib.load(fh)


def _schema():
    with open(SCHEMA_PATH, "rb") as fh:
        return tomllib.load(fh)["params"]


def _mission_bound(start_ut, p):
    """The latest game UT a MISSION-OK run can end at (mlib.spair_game_time_bound)."""
    return mlib.spair_game_time_bound(start_ut, p)


class SPairSpecSyncTests(unittest.TestCase):

    def test_the_lane_names_this_mission_its_fixture_and_satisfies_the_schema(self):
        schema = _schema()
        for lane in LANES:
            with self.subTest(lane=lane):
                spec = _load_spec(lane)
                self.assertEqual(spec["id"], lane)
                self.assertEqual(spec["driver"]["kind"], "autopilot")
                self.assertEqual(spec["driver"]["mission"], "station_pair_dock")
                fixture = OTHER_FIXTURES.get(lane, FIXTURE)
                self.assertEqual(spec["fixture"]["saveTemplate"], "fixtures/saves/" + fixture)
                params = spec["driver"]["missionParams"]
                for key, rule in schema.items():
                    if rule.get("required"):
                        self.assertIn(key, params, key)
                for key in params:
                    self.assertIn(key, schema, "undeclared mission param %s" % key)

    def test_the_redock_lanes_turn_the_redock_on_and_lsd5_does_not(self):
        self.assertFalse(mlib.spair_params_from_dict(
            _load_spec()["driver"]["missionParams"]).redock_second)
        for lane in REDOCK_LANES:
            with self.subTest(lane=lane):
                p = mlib.spair_params_from_dict(_load_spec(lane)["driver"]["missionParams"])
                self.assertTrue(p.redock_second)
        # RDK-0 fills Station B's first tank at the first B dock; RDK-2 bounces.
        rdk0 = mlib.spair_params_from_dict(_load_spec(REDOCK_LANES[0])["driver"]["missionParams"])
        self.assertEqual(rdk0.second_transfer_part_pid, "2710013003")
        rdk2 = mlib.spair_params_from_dict(_load_spec(REDOCK_LANES[1])["driver"]["missionParams"])
        self.assertEqual(rdk2.second_transfer_part, "")

    def test_the_redock_lanes_steady_after_every_undock_and_lsd5_does_not(self):
        self.assertFalse(mlib.spair_params_from_dict(
            _load_spec()["driver"]["missionParams"]).stabilize)
        for lane in REDOCK_LANES:
            with self.subTest(lane=lane):
                p = mlib.spair_params_from_dict(_load_spec(lane)["driver"]["missionParams"])
                self.assertTrue(p.stabilize)
                self.assertEqual(p.steady_max_angv, 0.03)
                self.assertEqual(p.steady_timeout, 30.0)

    def test_the_direct_lane_is_the_phasing_lane_with_no_whole_laps(self):
        phasing = _load_spec(PHASING_LANE)["driver"]["missionParams"]
        direct = _load_spec(DIRECT_LANE)["driver"]["missionParams"]
        self.assertEqual({k for k in phasing if phasing[k] != direct.get(k)},
                         {"phasingCoastLaps"})
        self.assertEqual(set(direct), set(phasing))
        self.assertEqual(direct["phasingCoastLaps"], 0)

    def test_the_recording_lanes_fly_their_own_third_leg(self):
        for lane, itinerary in ((ORIGIN_REDOCK_LANE, ("Station A", "Station A", "Station B")),
                                (STAY_LANE, ("Station A", "Station B", "Station A")),
                                (FLIP_LANE, ("Station A", "Station B", TUG)),
                                (TRIO_LANE, ("Station A", "Station B", "Station C"))):
            with self.subTest(lane=lane):
                p = mlib.spair_params_from_dict(_load_spec(lane)["driver"]["missionParams"])
                self.assertEqual(mlib.spair_itinerary(p), itinerary)
                self.assertTrue(p.stabilize)
                self.assertEqual(p.stay_laps, {STAY_LANE: 5.0, TRIO_LANE: 3.0}.get(lane, 0.0))

    def test_the_trio_lane_is_the_stay_lane_with_a_third_station_and_a_shorter_stay(self):
        stay = _load_spec(STAY_LANE)["driver"]["missionParams"]
        trio = _load_spec(TRIO_LANE)["driver"]["missionParams"]
        self.assertEqual({k for k in trio if trio[k] != stay.get(k)},
                         {"thirdTargetName", "stayLaps", "stayTimeoutSeconds"})
        self.assertEqual(set(trio) - set(stay), {"thirdTargetName"})
        self.assertLess(trio["stayLaps"] * START_LAP + 60.0, trio["stayTimeoutSeconds"])

    def test_exactly_one_mission_step_after_a_load(self):
        for lane in LANES:
            with self.subTest(lane=lane):
                steps = _load_spec(lane)["driver"]["steps"]
                missions = [i for i, s in enumerate(steps) if s.get("phase") == "mission"]
                self.assertEqual(len(missions), 1)
                self.assertEqual(steps[missions[0]]["expect"], "MISSION-OK")
                self.assertTrue(any(s.get("cmd") == "LoadGame" for s in steps[:missions[0]]))

    def test_the_first_post_mission_warp_is_past_the_mission_bound(self):
        for lane in LANES:
            with self.subTest(lane=lane):
                spec = _load_spec(lane)
                steps = spec["driver"]["steps"]
                m = next(i for i, s in enumerate(steps) if s.get("phase") == "mission")
                p = mlib.spair_params_from_dict(spec["driver"]["missionParams"])
                # The mission starts after the last pre-mission wait (or at the save's UT).
                start = max([FIXTURE_UT] + [float(s["args"]["ut"]) for s in steps[:m]
                                            if s.get("cmd") in ("WarpToUT", "TimeJump")
                                            and "ut" in s.get("args", {})])
                bound = _mission_bound(start, p)
                found = False
                for s in steps[m + 1:]:
                    if s.get("cmd") in ("WarpToUT", "TimeJump") and "ut" in s.get("args", {}):
                        self.assertGreater(float(s["args"]["ut"]), bound + 30.0)
                        found = True
                        break
                self.assertTrue(found)

    def test_the_lane_is_operator_until_flown_and_retries_once(self):
        for lane in LANES:
            with self.subTest(lane=lane):
                spec = _load_spec(lane)
                self.assertEqual(spec["tier"], "operator")
                self.assertEqual(spec["retry"]["policy"], "once")

if __name__ == "__main__":
    unittest.main()
