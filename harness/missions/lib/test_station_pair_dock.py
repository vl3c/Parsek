"""Unit cells for mission `station_pair_dock` (lane LSD-5, fixture built by
harness/tools/build_station_pair_lko.py).

Three groups:

  1. THE PURE MACHINE (`mlib.spair_decide`): the start dwell, the first dock under
     B-DOCK's DOCK phase, the seam transfer and undock (each gated on its own tagged
     OK reply), the switch back to the tug, the back-off and coast, the second dock
     from a FRESH B-DOCK state, and a named give-up in each waiting phase.
  2. THE SHELL, driven end to end over a scripted flight with no krpc and no KSP.
  3. SPEC / SCHEMA SYNC for every lane flying it (LSD-5, RDK-0, RDK-2): the mission
     name, the fixture, every required param present and none undeclared, one mission
     step after a load, and the first post-mission WarpToUT / TimeJump past the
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

import mlib                        # noqa: E402
import station_pair_dock           # noqa: E402
from test_shells import FakeMissionControl, run, snap  # noqa: E402

SCHEMA_PATH = os.path.join(_MISSIONS, "station_pair_dock.schema.toml")
SCENARIOS = os.path.join(_HARNESS, "scenarios")
LANE = "LSD-5-route-start-station-moved"
# Every lane that flies this mission; the re-dock lanes (todo ROUTES-FINISH-1-0-6 A7) turn
# `redockSecondTarget` on.
LANES = (LANE, "RDK-0-redock-transfer-record", "RDK-2-redock-bounce-route-offered")
REDOCK_LANES = LANES[1:]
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

    def test_the_shell_never_warps(self):
        self.assertFalse(station_pair_dock.SPEC.allow_rails_warp)
        self.assertEqual(station_pair_dock.SPEC.max_physics_warp, 0.0)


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
