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
  3. SPEC / SCHEMA SYNC for every lane flying it (LSD-5, RDK-0, RDK-2, PHC-0, PHC-1):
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
LANES = (LANE, "RDK-0-redock-transfer-record", "RDK-2-redock-bounce-route-offered",
         PHASING_LANE, DIRECT_LANE)
REDOCK_LANES = LANES[1:3]
FIXTURE = "station-pair-lko"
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


def _approach(ut, dist):
    return _s(ut, docking_state="Ready", target_set=True, target_distance=dist)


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
        self.assertEqual(station_pair_dock.SPEC.max_physics_warp, 0.0)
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
                self.assertEqual(spec["fixture"]["saveTemplate"], "fixtures/saves/" + FIXTURE)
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
