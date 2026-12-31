"""looplanes.py: the lane of a small mission (one ship, a lander that leaves it, a dropped stage), and what the dry check says of
a lane that would miss an event."""

import copy
import os
import re
import sys
import tempfile
import tomllib
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [_HERE, os.path.join(os.path.dirname(_HERE), "tools")]

import looplanes as ll  # noqa: E402
import make_loop_lane as tool  # noqa: E402

TREE = "0123456789abcdef0123456789abcdef"
SHIP, LANDER, STAGE = "a" * 32, "b" * 32, "c" * 32
T0 = 1000.0
EVENTS = [("Start", SHIP, 0), ("Liftoff", SHIP, 2), ("BurnStart", SHIP, 3000), ("BurnEnd", SHIP, 3060), ("Into", SHIP, 40000), ("Undock", SHIP, 41000),
          ("BurnStart", LANDER, 42000), ("Landing", LANDER, 42500), ("BurnStart", SHIP, 50000), ("End", SHIP, 60000)]


def rows(wait=5000.0):
    """The second launch waits ``wait`` seconds before the burn at 3000."""
    out = [{"kind": "mission", "mission": 3, "name": "Small", "refusal": None}]
    for rec, a, b in ((SHIP, 0, 60000), (LANDER, 41000, 60000), (STAGE, 100, 130)):
        out.append({"kind": "part", "mission": 3, "recording": rec, "recordedFrom": T0 + a, "recordedTo": T0 + b})
        out.append({"kind": "ship", "mission": 3, "ship": rec, "shipName": rec[:1], "kerbal": False, "droppedStage": rec == STAGE,
                    "recordedFrom": T0 + a, "recordedTo": T0 + b, "recordings": [rec]})
    for n, at, late in ((1, 1e6, 0.0), (2, 2e6, wait)):
        out.append({"kind": "launch", "mission": 3, "launch": n, "shipOfFlight": 0, "cycle": n - 1, "launchUT": at, "endUT": at + 60000 + late, "cuts": []})
        for kind, rec, t in EVENTS:
            live = at + t + (late if t >= 3000 else 0.0)
            out.append({"kind": "event", "mission": 3, "launch": n, "event": kind, "body": "Mun", "ship": rec, "recordedUT": T0 + t, "liveUT": live, "lastLiveUT": live})
    return out


def lane(own=None, **kw):
    of = dict(id="LANE-3", short="lane3", mission=ll.Mission(own or rows(), 3), tree=TREE, save="fixtures/saves/x", profile="stock-minimal", focus=77, launches=3, rewatch=True)
    return ll.Lane(**dict(of, **kw))


def waits(steps):
    return [(float(re.search(r"\+([0-9.]+)\}", s["args"]["ut"]).group(1)), int(s["args"]["maxRate"])) for s in steps if isinstance(s, dict) and s["cmd"] == "WarpToUT"]


class LoopLaneTests(unittest.TestCase):
    def test_the_lane_is_a_valid_spec_and_misses_nothing(self):
        ln = lane()
        self.assertEqual([], tool.check(ll.build(ln), ln))

    def test_every_event_is_flown_at_1x_and_the_rest_is_warped(self):
        ln = lane()
        w = waits(ll.pass_steps(ln.mission, "b", "x", "p")[0])
        self.assertIn((3000.0 - ll.BEFORE, 100), w)
        self.assertIn((3060.0 + ll.AFTER, 1), w)
        self.assertEqual([60000.0 - ll.REWATCH_ENDS, 60000.0 + ll.REWATCH_OVER], [t for t, _ in w[-2:]])
        self.assertEqual([t for t, _ in w], sorted({t for t, _ in w}))

    def test_a_launch_is_flown_at_its_own_times(self):
        ln = lane()
        second = waits(ll.pass_steps(ln.mission, "b", "x", "p", ln.mission.launches[1])[0])
        self.assertIn((8000.0 - ll.BEFORE, 1000), second)
        self.assertNotIn(3000.0 - ll.BEFORE, [t for t, _ in second])
        # The stage is dropped before the wait and has no event of its own.
        self.assertIn(100.0 + ll.AFTER, [t for t, _ in second])

    def test_an_event_the_launch_does_not_show_gets_no_stop(self):
        own = rows()
        for r in own:
            if r["kind"] == "event" and r["event"] == "Into" and r["launch"] == 1:
                r["liveUT"] = r["lastLiveUT"] = None
        ln = lane(own)
        self.assertNotIn(40000.0 + ll.AFTER, [t for t, _ in waits(ll.pass_steps(ln.mission, "b", "x", "p", ln.mission.launches[0])[0])])
        self.assertIn(40000.0 + ll.AFTER, [t for t, _ in waits(ll.pass_steps(ln.mission, "b", "x", "p")[0])])

    def test_an_event_that_lasts_is_flown_at_1x_at_both_its_ends_only(self):
        own = rows()
        for r in own:
            if r["kind"] == "event" and r["event"] == "Into" and r["launch"] == 1:
                r["lastLiveUT"] += 900.0
        ln = lane(own)
        steps, slow, _ = ll.pass_steps(ln.mission, "b", "x", "p", ln.mission.launches[0])
        self.assertTrue({40000.0 + ll.AFTER, 40900.0 - ll.BEFORE, 40900.0 + ll.AFTER} <= {t for t, _ in waits(steps)})
        self.assertLess(slow, 400.0)
        self.assertEqual([], ll.uncovered(ln))

    def test_a_launch_leaves_a_ship_before_it_ends_for_one_that_flies_on(self):
        own = rows()
        for r in own:
            if r["kind"] in ("ship", "part") and r.get("ship", r.get("recording")) == LANDER:
                r["recordedTo"] = T0 + 45000
        for n, at in ((1, 1e6), (2, 2e6 + 5000)):
            own.append(dict(next(r for r in own if r["kind"] == "event" and r["launch"] == n), event="End", ship=LANDER, recordedUT=T0 + 45000, liveUT=at + 45000, lastLiveUT=at + 45000))
        ln = lane(own, plan="short", launches=2)
        self.assertEqual([], ll.uncovered(ln))
        steps = ll.pass_steps(ln.mission, "b", "x", "p", ln.mission.launches[0], ll.JUMPED, TREE)[0]
        at = next(i for i, s in enumerate(steps) if s["cmd"] == "WarpToUT" and "+%.0f}" % (45000 - ll.LEAVE_BEFORE - ll.SETTLE) in s["args"]["ut"])
        self.assertEqual(LANDER, [s for s in steps[:at] if s["cmd"] == "FarWatch" and s["args"]["op"] == "start"][-1]["args"]["rec"])
        self.assertEqual(["FarWatch", "WarpToUT", "FarWatch"], [s["cmd"] for s in steps[at + 1:at + 4]])
        self.assertEqual(SHIP, steps[at + 3]["args"]["rec"])

    def test_the_watch_goes_to_the_ship_whose_events_come(self):
        steps = ll.pass_steps(lane().mission, "b", "x", "p")[0]
        self.assertEqual([LANDER, SHIP], [s["args"]["rec"] for s in steps if s["cmd"] == "FarWatch"])
        self.assertEqual({"recordings"}, {s["args"]["via"] for s in steps if s["cmd"] == "FarWatch"})
        self.assertEqual({True}, {s.get("okWhenWatched") for s in steps if s["cmd"] == "FarWatch"})

    def test_no_button_is_pressed_for_a_ship_that_is_docked_to_the_watched_one(self):
        own = [r for r in rows()]
        for r in own:
            if r["kind"] == "ship" and r["ship"] == LANDER:
                r["recordings"] = [SHIP]
        self.assertEqual([], [s for s in ll.pass_steps(ll.Mission(own, 3), "b", "x", "p")[0] if s["cmd"] == "FarWatch"])

    def test_the_watch_leaves_a_ship_before_it_ends(self):
        own = copy.deepcopy(rows())
        for r in own:
            if r["kind"] in ("ship", "part") and r.get("ship", r.get("recording")) == SHIP:
                r["recordedTo"] = T0 + 45000
        self.assertEqual([LANDER], [s["args"]["rec"] for s in ll.pass_steps(ll.Mission(own, 3), "b", "x", "p")[0] if s["cmd"] == "FarWatch"])

    def test_a_watch_starts_after_the_ghost_exists_and_ends_before_the_next_jump(self):
        steps = [s for s in ll.lane_steps(lane())[0] if isinstance(s, dict)]
        at = [i for i, s in enumerate(steps) if s["cmd"] == "StartLoopPlayback"]
        self.assertEqual(2, len(at))
        for n, i in enumerate(at):
            self.assertEqual("${s%d.relaunchUt+2}" % n, steps[i + 1]["args"]["ut"])
            self.assertEqual(("FarWatch", "start"), (steps[i + 2]["cmd"], steps[i + 2]["args"]["op"]))
        # Between a start and its stop there is no jump: a running watch refuses it.
        watching = False
        for s in steps:
            if s["cmd"] == "FarWatch" and s["args"]["op"] in ("start", "stop"):
                watching = s["args"]["op"] == "start" and "tree" in s["args"] or watching and s["args"]["op"] != "stop"
            self.assertFalse(watching and s["cmd"] in ("StartLoopPlayback", "TimeJump", "LoadGame"))

    def test_a_ship_in_focus_is_put_out_of_the_way_before_the_loop_is_switched_on(self):
        ln = lane(plan="short", launches=2, away=True, resumes=True)
        self.assertEqual([], tool.check(ll.build(ln), ln))
        steps = [s for s in ll.lane_steps(ln)[0] if isinstance(s, dict)]
        cmds = [s["cmd"] for s in steps]
        at = cmds.index("CheatTeleport")
        self.assertEqual({"op": "orbit-direct", "body": "Sun", "sma": "25000000000"}, steps[at]["args"])
        # Its recording is thrown away first, and it has time to settle.
        self.assertLess(cmds.index("DiscardTree"), at)
        self.assertEqual(("WarpToUT", "${away.ut+10}", "1"), (cmds[at + 1], steps[at + 1]["args"]["ut"], steps[at + 1]["args"]["maxRate"]))
        self.assertLess(at, cmds.index("MissionConfig"))
        self.assertNotIn("CheatTeleport", [s["cmd"] for s in ll.lane_steps(lane())[0] if isinstance(s, dict)])

    def test_a_ship_in_focus_on_the_ground_is_refused(self):
        # Second flights of CLG-2 and CLG-3: put down 1.7 m in the ground after a watch, and a watch that ended 150 km from the landing.
        def save(active=0):
            ships = "".join("VESSEL\n{\npersistentId = %d\nname = %s\nsit = %s\n}\n" % s for s in ((77, "Lander", "LANDED"), (78, "Relay", "ORBITING")))
            return "GAME\n{\nFLIGHTSTATE\n{\nactiveVessel = %d\n%s}\n}\n" % (active, ships)
        self.assertIn("Lander", tool.focus_in_the_way(save(), lane()))
        self.assertIn("Lander", tool.focus_in_the_way(save(), lane(focus=None)))
        self.assertIn("no ship 99", tool.focus_in_the_way(save(), lane(focus=99)))
        for fine in (lane(focus=78), lane(away=True)):
            self.assertIsNone(tool.focus_in_the_way(save(), fine))
        self.assertIsNone(tool.focus_in_the_way(save(1), lane(focus=None)))

    def test_nothing_takes_the_mouse_or_the_focus(self):
        cmds = {s["cmd"] for s in ll.lane_steps(lane())[0] if isinstance(s, dict)}
        self.assertEqual(set(), cmds - {"LoadGame", "SetSetting", "Rewatch", "WarpToUT", "CaptureScreenshot", "RecordingState", "MissionConfig", "StartLoopPlayback",
                                        "FarWatch", "EnterMapView", "ExitMapView", "MissionMark", "FlushAndQuit"})

    def test_a_jumped_launch_sees_every_event_and_the_middle_of_each_long_coast(self):
        ln = lane(plan="short", launches=2)
        self.assertEqual([], tool.check(ll.build(ln), ln))
        steps = ll.pass_steps(ln.mission, "b", "x", "p", ln.mission.launches[0], ll.JUMPED, TREE)[0]
        jumps = [float(s["args"]["ut"][3:-1]) for s in steps if s["cmd"] == "TimeJump"]
        self.assertIn(40000.0 - ll.BEFORE - ll.LEAD - ll.SETTLE, jumps)
        middle = 0.5 * (3060.0 + ll.AFTER + 40000.0 - ll.BEFORE)
        self.assertIn(middle - ll.LEAD - ll.SETTLE, jumps)
        self.assertIn((middle + ll.MIDDLE, 1), waits(steps))
        self.assertLessEqual(max(r for _, r in waits(steps)), ll.SEEN_UP_TO)
        self.assertLess(ll.pass_steps(ln.mission, "b", "x", "p", ln.mission.launches[0], ll.JUMPED, TREE)[2],
                        ll.pass_steps(ln.mission, "b", "x", "p", ln.mission.launches[0])[2])

    def test_no_jump_while_a_watch_runs_and_the_watch_is_back_on_the_right_ship_after_it(self):
        ln = lane(plan="short", launches=2)
        for launch, style in ll.passes(ln)[1:]:
            watching, started = True, []
            for s in ll.pass_steps(ln.mission, "b", "x", "p", launch, style, TREE)[0]:
                if s["cmd"] == "FarWatch":
                    watching = s["args"]["op"] == "start"
                    started += [s["args"].get("rec") or s["args"]["tree"]] if watching else []
                self.assertFalse(watching and s["cmd"] == "TimeJump")
                self.assertTrue(watching or s["cmd"] in ("TimeJump", "FarWatch") or s["cmd"] == "WarpToUT" and s["args"]["maxRate"] == "1")
            self.assertIn(LANDER, started)
            self.assertEqual({SHIP, LANDER}, set(started))

    def test_the_ship_has_time_to_settle_before_every_watch(self):
        # First flight of CLG-2: 0.05 s after a jump the ship still moved at 2.1 m/s on its legs, and the watch was refused.
        own = rows()
        for r in own:
            if r["kind"] in ("ship", "part") and r.get("ship", r.get("recording")) == LANDER:
                r["recordedTo"] = T0 + 45000
        for n, at in ((1, 1e6), (2, 2e6 + 5000)):
            own.append(dict(next(r for r in own if r["kind"] == "event" and r["launch"] == n), event="End", ship=LANDER, recordedUT=T0 + 45000, liveUT=at + 45000, lastLiveUT=at + 45000))
        starts = 0
        for kw in (dict(plan="short"), dict(plan="pilot"), dict(plan="warp"), dict(plan="short", route="Fuel Run", now=900000.0, rewatch=False)):
            ln = lane(own, launches=2, **kw)
            self.assertEqual([], ll.uncovered(ln))
            steps = [s for s in ll.lane_steps(ln)[0] if isinstance(s, dict)]
            clock = lambda s: float(re.search(r"([0-9.]+)\}?$", s["args"]["ut"]).group(1))
            for i, s in enumerate(steps):
                if s["cmd"] != "FarWatch" or s["args"]["op"] != "start" or s["args"].get("via") == "recordings":
                    continue
                before, wait = steps[i - 2], steps[i - 1]
                self.assertEqual(("WarpToUT", "1"), (wait["cmd"], wait["args"]["maxRate"]))
                self.assertIn(before["cmd"], ("TimeJump", "FarWatch", "StartLoopPlayback", "WarpToUT"))
                if before["cmd"] == "FarWatch":
                    self.assertEqual("stop", before["args"]["op"])
                    before = next(b for b in steps[i - 2::-1] if b["cmd"] in ("WarpToUT", "TimeJump"))
                if before["cmd"] != "StartLoopPlayback":
                    self.assertGreaterEqual(clock(wait) - clock(before), ll.SETTLE)
                starts += 1
        self.assertGreater(starts, 30)

    def ends_beside_a_new_recording(self):
        """The lander ends at 45000, and the ship it leaves behind goes on under a new recording from that moment."""
        own, new = rows(), "d" * 32
        for r in own:
            if r["kind"] in ("ship", "part") and r.get("ship", r.get("recording")) == LANDER:
                r["recordedTo"] = T0 + 45000
            elif r["kind"] == "ship" and r["ship"] == SHIP:
                r["recordings"] = [SHIP, new]
            elif r["kind"] == "part" and r["recording"] == SHIP:
                r["recordedTo"] = T0 + 45000
        own.append({"kind": "part", "mission": 3, "recording": new, "recordedFrom": T0 + 45000, "recordedTo": T0 + 60000})
        for n, at in ((1, 1e6), (2, 2e6 + 5000)):
            own.append(dict(next(r for r in own if r["kind"] == "event" and r["launch"] == n), event="End", ship=LANDER, recordedUT=T0 + 45000, liveUT=at + 45000, lastLiveUT=at + 45000))
        return own, new

    def test_a_watch_asks_for_the_recording_its_ship_has_at_that_moment(self):
        # First flight of CLG-4: the watch went over 3 s before the end, to the recording that began at the end, and was refused.
        own, new = self.ends_beside_a_new_recording()
        ln = lane(own, plan="short", launches=2)
        self.assertEqual([], ll.uncovered(ln))
        steps = ll.pass_steps(ln.mission, "b", "x", "p", ln.mission.launches[0], ll.JUMPED, TREE)[0]
        at = next(i for i, s in enumerate(steps) if s["cmd"] == "WarpToUT" and "+%.0f}" % (45000 - ll.LEAVE_BEFORE) in s["args"]["ut"])
        self.assertEqual(SHIP, steps[at + 1]["args"]["rec"])
        self.assertEqual(new, [s for s in steps if s["cmd"] == "FarWatch" and s["args"]["op"] == "start"][-1]["args"]["rec"])

    def test_a_look_at_the_middle_of_a_longer_wait_asks_for_the_recording_flown_by_then(self):
        # First flight of mission 55: a ship waited a lap longer for its burn, and the watch asked for its liftoff's recording.
        own, new = rows(wait=20000.0), "d" * 32
        for r in own:
            if r["kind"] == "ship" and r["ship"] == SHIP:
                r["recordings"] = [SHIP, new]
            elif r["kind"] == "part" and r["recording"] == SHIP:
                r["recordedTo"] = T0 + 300
        own.append({"kind": "part", "mission": 3, "recording": new, "recordedFrom": T0 + 300, "recordedTo": T0 + 60000})
        mission = ll.Mission(own, 3)
        steps = ll.pass_steps(mission, "b", "x", "p", mission.launches[1], ll.JUMPED, TREE)[0]
        first = next(i for i, s in enumerate(steps) if s["cmd"] == "TimeJump")
        self.assertEqual(new, next(s for s in steps[first:] if s["cmd"] == "FarWatch" and s["args"]["op"] == "start")["args"]["rec"])

    def test_a_wait_that_another_ship_has_ended_is_not_counted_again(self):
        # The lander waits 20000 s for its burn; the mother ship's next burn is as late, and before it she flies as recorded.
        own, new = self.ends_beside_a_new_recording()
        for r in own:
            if r["kind"] == "part" and r["recording"] == SHIP:
                r["recordedTo"] = T0 + 48000
            elif r["kind"] == "part" and r["recording"] == new:
                r["recordedFrom"] = T0 + 48000
            elif r["kind"] == "event" and r["recordedUT"] >= T0 + 42000:
                r["liveUT"] = r["lastLiveUT"] = r["liveUT"] + 20000
            elif r["kind"] == "launch":
                r["endUT"] += 20000
        ln = lane(own, plan="short", launches=2)
        steps = ll.pass_steps(ln.mission, "b", "x", "p", ln.mission.launches[0], ll.JUMPED, TREE)[0]
        at = next(i for i, s in enumerate(steps) if s["cmd"] == "WarpToUT" and 66000 < float(re.search(r"\+([0-9.]+)\}", s["args"]["ut"]).group(1)) < 68000)
        self.assertEqual(SHIP, steps[at + 1]["args"]["rec"])
        self.assertEqual([], [s for s in ll.uncovered(ln) if "not there then" in s])

    def test_the_dry_check_finds_a_watch_of_a_ship_that_is_not_there_yet(self):
        ln = lane(self.ends_beside_a_new_recording()[0], plan="short", launches=2)
        had = ll._Watch.after_jump
        try:
            ll._Watch.after_jump = lambda self, rut, lasts=None: had(self, rut if lasts is None else lasts)
            said = ll.uncovered(ln)
        finally:
            ll._Watch.after_jump = had
        self.assertTrue(said and all("dddddddd, which is not there then" in s for s in said), said)

    def test_the_settling_time_is_in_the_estimate(self):
        ln, before = lane(plan="short", launches=2), ll.SETTLE
        launch = ln.mission.launches[0]
        steps, _, cost = ll.pass_steps(ln.mission, "b", "x", "p", launch, ll.JUMPED, TREE)
        try:
            ll.SETTLE = 0.0
            without = ll.pass_steps(ln.mission, "b", "x", "p", launch, ll.JUMPED, TREE)[2]
        finally:
            ll.SETTLE = before
        self.assertAlmostEqual(before * sum(1 for s in steps if s["cmd"] == "TimeJump"), cost - without, delta=2 * before)

    def test_a_later_launch_stops_only_where_it_meets_something(self):
        ln = lane(plan="short", launches=2)
        steps = ll.pass_steps(ln.mission, "b", "x", "p", ln.mission.launches[1], ll.PLACES, TREE)[0]
        at = [t for t, _ in waits(steps)]
        for seen in (45000.0, 46000.0, 47500.0):
            self.assertIn(seen + ll.AFTER, at)
        for left in (8000.0, 8060.0, 55000.0):
            self.assertNotIn(left + ll.AFTER, at)

    def test_a_rewatch_never_jumps_and_leaves_out_the_burns_alone(self):
        ln = lane(plan="short", launches=2)
        steps = ll.pass_steps(ln.mission, "b", "x", "rw", None, ll.passes(ln)[0][1], TREE)[0]
        self.assertEqual([], [s for s in steps if s["cmd"] == "TimeJump"])
        at = [t for t, _ in waits(steps)]
        self.assertIn(40000.0 + ll.AFTER, at)
        self.assertNotIn(3060.0 + ll.AFTER, at)

    def test_several_missions_in_one_boot_start_from_the_same_save_each(self):
        own = rows() + [dict(r, mission=4) for r in rows()]
        other = "f" * 32
        ln = lane(own, plan="short", launches=2)._replace(others=(lane(own, plan="short", launches=2)._replace(short="lane4", tree=other, mission=ll.Mission(own, 4)),))
        text = ll.build(ln)
        self.assertEqual([], tool.check(text, ln))
        steps = [s for s in ll.lane_steps(ln)[0] if isinstance(s, dict)]
        self.assertEqual(["persistent"] + [ll.START_SAVE] * 4, [s["args"]["name"] for s in steps if s["cmd"] == "LoadGame"])
        labels = [s["label"] for s in steps if "label" in s]
        self.assertEqual(sorted(set(labels)), sorted(labels))
        self.assertEqual([(TREE, "true"), (TREE, "false"), (other, "true"), (other, "false")],
                         [(s["args"]["tree"], s["args"]["loop"]) for s in steps if s["cmd"] == "MissionConfig"])
        self.assertEqual(TREE + "," + other, tomllib.loads(text)["runtime"]["ghostSamples"])

    def test_missions_are_shared_out_to_boots(self):
        lanes = [lane(plan=p) for p in ("warp", "short", "short", "short")]
        cost = [ll.lane_steps(one)[2] for one in lanes]
        shared = ll.boots(lanes, cost[0] + 1.0)
        self.assertEqual(4, sum(len(own) for _, own in shared))
        self.assertTrue(all(c <= cost[0] + 1.0 for c, _ in shared))
        self.assertAlmostEqual(sum(cost), sum(c for c, _ in shared), delta=0.01)

    def test_a_wait_never_needs_more_than_a_step_may_take(self):
        self.assertEqual([200000.0], list(ll.chunks(0.0, 200000.0, ll.LONGEST_CHUNK, 1.0)))
        parts = list(ll.chunks(0.0, 100000.0))
        self.assertTrue(all((b - a) / 50.0 < ll.STEP_CAP for a, b in zip([0.0] + parts, parts)))
        # A coast of 66.3 million s: one step ran out of its 540 s at 100000x with 12.7 million left.
        parts = list(ll.chunks(10.0, 66.4e6))
        self.assertEqual(66.4e6, parts[-1])
        self.assertTrue(all((b - a) / ll.RATES[-1] + ll.RAMP[ll.RATES[-1]] < ll.STEP_CAP for a, b in zip([10.0] + parts, parts)))
        self.assertLess(ll.SLOW_CHUNK + 60, ll.slow_budget(ll.SLOW_CHUNK))

    def test_the_dry_check_finds_a_missed_event(self):
        ln, before = lane(), ll.BEFORE
        try:
            ll.BEFORE = -1.0
            self.assertTrue(any("is not in a 1x stretch" in w for w in ll.uncovered(ln)))
        finally:
            ll.BEFORE = before

    def ends_with(self, kind, before=0.0):
        own = rows()
        for n, at in ((1, 1e6), (2, 2e6 + 5000)):
            own.append(dict(next(r for r in own if r["kind"] == "event" and r["launch"] == n), event=kind, ship=SHIP, recordedUT=T0 + 60000 - before,
                            liveUT=at + 60000 - before, lastLiveUT=at + 60000 - before))
        return own

    def test_a_dock_that_is_the_end_of_the_flight_is_seen_until_just_after_it(self):
        # CLG-4 left its watch 3 s before its docks, the lanes after it 0.5 s before.
        for kind, before in (("Dock", 0.0), ("Landing", 4.5)):
            ln = lane(self.ends_with(kind, before), plan="pilot")
            self.assertEqual([], ll.uncovered(ln))
            steps = [s for s in ll.lane_steps(ln)[0] if isinstance(s, dict)]
            stops = [i for i, s in enumerate(steps) if s["cmd"] == "FarWatch" and s["args"]["op"] == "stop" and steps[i + 1]["cmd"] == "FarWatch" and steps[i + 1]["args"]["op"] == "status"]
            self.assertEqual(len(ln.mission.launches), len(stops))
            for i, launch in zip(stops, ln.mission.launches):
                self.assertEqual(("WarpToUT", "1"), (steps[i - 1]["cmd"], steps[i - 1]["args"]["maxRate"]))
                self.assertRegex(steps[i - 1]["args"]["ut"], r"\+%g\}$" % (ln.mission.length(launch) + ll.WATCH_OVER))

    @staticmethod
    def around(steps, length):
        """Whether a watched 1x stretch of these steps goes from 5 s before ``length`` to 1 s after it."""
        now, on, held = 0.0, True, []
        for s in steps:
            if s["cmd"] == "FarWatch" and s["args"]["op"] in ("start", "stop"):
                on = s["args"]["op"] == "start"
            elif s["cmd"] in ("WarpToUT", "TimeJump"):
                to = float(re.search(r"([0-9.]+)\}$", s["args"]["ut"]).group(1))
                if on and s["cmd"] == "WarpToUT" and s["args"]["maxRate"] == "1":
                    held = held[:-1] + [(held[-1][0], to)] if held and held[-1][1] == now else held + [(now, to)]
                now = to
        return any(a <= length - 5.0 and length + 1.0 <= b for a, b in held)

    def test_every_pass_is_watched_at_1x_from_before_its_end_to_after_it(self):
        for plan in sorted(ll.PLANS):
            ln = lane(plan=plan)
            for launch, style in ll.passes(ln):
                steps = ll.pass_steps(ln.mission, "b", "x", "p", launch, style, TREE)[0]
                self.assertTrue(self.around(steps, ln.mission.length(launch)), (plan, launch))
            self.assertEqual([], ll.uncovered(ln))

    def test_a_launch_is_left_while_the_watch_still_holds_its_end(self):
        # 3 s of game time (GhostPlayback.OverlapExplosionHoldSeconds); a stop after that is refused.
        self.assertTrue(0.5 < ll.WATCH_OVER < 3.0 - 1.0)
        steps = [s for s in ll.lane_steps(lane())[0] if isinstance(s, dict)]
        for i, s in enumerate(steps):
            if s["cmd"] == "MissionMark":
                self.assertEqual(["WarpToUT", "FarWatch", "FarWatch"], [b["cmd"] for b in steps[i - 3:i]])
                self.assertEqual(["stop", "status"], [b["args"]["op"] for b in steps[i - 2:i]])
                # And what is drawn after it is sampled without a watch.
                self.assertEqual(("WarpToUT", "1"), (steps[i + 1]["cmd"], steps[i + 1]["args"]["maxRate"]))

    def test_a_rewatch_ends_by_itself_and_is_not_asked_to_stop(self):
        # Its clock is the one of the Space Center afterwards, so only one wait may lie behind the end.
        steps = [s for s in ll.lane_steps(lane())[0] if isinstance(s, dict)]
        at = [s["args"].get("op") for s in steps if s["cmd"] == "Rewatch"]
        self.assertEqual(["start", "status"], at)
        i = next(i for i, s in enumerate(steps) if s["cmd"] == "Rewatch" and s["args"]["op"] == "status")
        self.assertEqual(["${rw.startUT+60020}", "LoadGame"], [steps[i - 1]["args"]["ut"], steps[i + 1]["cmd"]])
        self.assertLess(waits([steps[i - 2]])[0][0], 60000.0)

    def several_ships(self):
        """A flight with another ship under way: that one's launches lie between those of the recorded ship and overlap them."""
        own = rows()
        for r in [r for r in own if r["kind"] in ("launch", "event") and r["launch"] == 2]:
            r["launch"] = 3
        for r in [r for r in own if r["kind"] in ("launch", "event") and r["launch"] == 1]:
            other = dict(r, launch=2)
            for key in ("launchUT", "endUT", "liveUT", "lastLiveUT"):
                if key in other:
                    other[key] += 30000.0
            if other["kind"] == "launch":
                other["shipOfFlight"] = 1
            own.append(other)
        return own

    def test_the_end_is_seen_while_other_ships_of_the_flight_are_under_way(self):
        ln = lane(self.several_ships(), plan="pilot")
        self.assertEqual([1, 3], [la["launch"] for la in ln.mission.launches])
        self.assertEqual([], ll.uncovered(ln))
        for launch, style in ll.passes(ln)[1:]:
            self.assertTrue(self.around(ll.pass_steps(ln.mission, "b", "x", "p", launch, style, TREE)[0], ln.mission.length(launch)))

    def test_the_ends_plan_flies_the_last_seconds_of_each_launch_only(self):
        ln = lane(plan="ends", rewatch=False)
        self.assertEqual([], tool.check(ll.build(ln), ln))
        steps = [s for s in ll.lane_steps(ln)[0] if isinstance(s, dict)]
        self.assertEqual([], [s for s in steps if s["cmd"] == "Rewatch"])
        self.assertEqual({"1"}, {s["args"]["maxRate"] for s in steps if s["cmd"] == "WarpToUT"})
        jumps = [s["args"]["ut"] for s in steps if s["cmd"] == "TimeJump"]
        self.assertEqual(["${s%d.relaunchUt+%.0f}" % (i, ln.mission.length(la) - ll.LAST - ll.LEAD - ll.SETTLE) for i, la in enumerate(ln.mission.launches)], jumps)
        self.assertLess(ll.lane_steps(ln)[2], 180.0)

    def past_a_planet(self, end):
        """The flight goes on past its last recorded moment, along its predicted orbit: ``end`` seconds after its launch, or None."""
        own = rows()
        for r in own:
            if r["kind"] == "event" and r["event"] == "End":
                r["liveUT"] = r["lastLiveUT"] = None if end is None else (1e6 if r["launch"] == 1 else 2e6) + end
        return own

    def test_the_dry_check_tells_an_end_without_a_time(self):
        said = ll.uncovered(lane(self.past_a_planet(None)))
        self.assertEqual(["lane3: launch 1: the end has no time", "lane3: launch 2: the end has no time"], said)

    def test_an_end_long_after_the_last_recorded_moment_is_the_end_of_the_pass(self):
        ln = lane(self.past_a_planet(700000.0), plan="ends", rewatch=False)
        self.assertEqual([700000.0] * 2, [ln.mission.length(la) for la, _ in ll.passes(ln)])
        self.assertEqual([], ll.uncovered(ln))
        # No row says when the ship leaves after its last launch here, only that it does not before the last recorded moment.
        jumps = [s["args"]["ut"] for s in ll.lane_steps(ln)[0] if isinstance(s, dict) and s["cmd"] == "TimeJump"]
        self.assertEqual(["${s0.relaunchUt+%.0f}" % (700000 - ll.LAST - ll.LEAD - ll.SETTLE), "${s1.relaunchUt+%.0f}" % (65000 - ll.AGAIN - ll.LEAD - ll.SETTLE)], jumps)

    def test_an_end_after_the_next_launch_of_the_ship_is_warped_to_under_the_same_watch(self):
        # A watch started then would be of the new launch, and the lane goes on with the first launch after that end.
        ln = lane(self.past_a_planet(1100000.0), plan="ends", rewatch=False)
        self.assertEqual([1], [la["launch"] for la, _ in ll.passes(ln)])
        self.assertEqual([], ll.uncovered(ln))
        # The next launch leaves 1000000 s after this one; the only jump goes to shortly before it.
        self.assertEqual(["${s0.relaunchUt+%.0f}" % (1e6 - ll.AGAIN - ll.LEAD - ll.SETTLE)],
                         [s["args"]["ut"] for s in ll.lane_steps(ln)[0] if isinstance(s, dict) and s["cmd"] == "TimeJump"])
        had = ll.Mission.relaunch
        try:
            ll.Mission.relaunch = lambda self, launch: float("inf")
            made = ll.pass_steps(ln.mission, "x", "x", "x", ln.mission.launches[0], ll.ENDS, TREE)
        finally:
            ll.Mission.relaunch = had
        steps = ll.pass_steps
        try:
            ll.pass_steps = lambda *a, **kw: made
            self.assertTrue(any("is of the next launch" in s for s in ll.uncovered(ln)))
        finally:
            ll.pass_steps = steps

    def test_the_dry_check_finds_an_end_nobody_watches(self):
        steps = ll.pass_steps
        def said(change):
            try:
                ll.pass_steps = lambda *a, **kw: (change(steps(*a, **kw)[0]), 0.0, 0.0)
                return [s.split(": ", 2)[2] for s in ll.uncovered(lane())]
            finally:
                ll.pass_steps = steps
        def cut(made):
            last = max(i for i, s in enumerate(made) if s["cmd"] == "WarpToUT")
            return made[:last]
        def warped(made):
            return [dict(s, args=dict(s["args"], maxRate="50")) if s["cmd"] == "WarpToUT" and waits([s])[0][0] > 59990.0 else s for s in made]
        self.assertTrue(any(s.startswith("no watched stop at 1x just after its end") for s in said(cut)))
        self.assertEqual({"before", "after"}, {s.split("just ")[1].split()[0] for s in said(warped) if "no watched stop" in s})
        self.assertEqual([], said(lambda made: made))

    def test_the_dry_check_finds_an_event_that_is_jumped_over(self):
        steps = ll.pass_steps
        def jumped(*a, **kw):
            made = steps(*a, **kw)[0]
            i = next(i for i, s in enumerate(made) if s["cmd"] == "WarpToUT" and waits([s])[0][0] > 40000.0)
            made[i] = {"cmd": "TimeJump", "args": {"ut": made[i]["args"]["ut"]}}
            return made, 0.0, 0.0
        try:
            ll.pass_steps = jumped
            said = ll.uncovered(lane())
        finally:
            ll.pass_steps = steps
        self.assertTrue(any("Into Mun at 40000.0 is not in a 1x stretch" in s for s in said), said)

    def test_a_landing_whose_stop_ends_with_the_pass_gets_no_wait_of_nothing(self):
        # Its stop ended 0.04 s before the pass did: both waits were written with the same tenth of a second.
        ln = lane(self.ends_with("Landing", ll.REWATCH_ENDS + ll.AFTER + 0.04))
        w = [t for t, _ in waits(ll.pass_steps(ln.mission, "b", "x", "p")[0])]
        self.assertEqual(sorted(set(w)), w)
        self.assertEqual([], ll.uncovered(ln))

    def test_the_tenths_a_wait_is_written_in_do_not_refuse_a_lane(self):
        # The pass ends at 60000.03, its last wait is written as 60001.5.
        own = self.ends_with("Landing", 1.7)
        for r in own:
            if r["kind"] == "launch":
                r["endUT"] += 0.03
        self.assertEqual([], ll.uncovered(lane(own, plan="pilot")))

    def test_a_ship_that_lands_and_ends_soon_after_is_left_only_when_the_landing_was_seen(self):
        own = rows()
        for r in own:
            if r["kind"] in ("part", "ship") and r[{"part": "recording", "ship": "ship"}[r["kind"]]] == LANDER:
                r["recordedTo"] = T0 + 70000
            if r["kind"] == "launch":
                r["endUT"] += 10000
        for n, at in ((1, 1e6), (2, 2e6 + 5000)):
            like = next(r for r in own if r["kind"] == "event" and r["launch"] == n)
            for kind, ship, t in (("Landing", SHIP, 59990.3), ("End", LANDER, 70000)):
                own.append(dict(like, event=kind, ship=ship, recordedUT=T0 + t, liveUT=at + t, lastLiveUT=at + t))
        ln = lane(own, plan="pilot")
        self.assertEqual([], ll.uncovered(ln))
        steps = [s for s in ll.pass_steps(ln.mission, "b", "x", "p", ln.mission.launches[0], ll.PLANS["pilot"][1], TREE)[0] if isinstance(s, dict)]
        left = [waits([steps[i - 1]])[0][0] for i, s in enumerate(steps) if s["cmd"] == "FarWatch" and s["args"]["op"] == "stop" and steps[i - 1]["cmd"] == "WarpToUT"]
        self.assertTrue([t for t in left if 59990.3 + ll.SEEN_AFTER <= t <= 60000 - ll.LEAVE_BEFORE], left)

    @staticmethod
    def flies_home_after_a_dock():
        """The lander docks at 43500 and is left at 44000: one recording while they are docked, a new one of the ship after it."""
        own, docked, home = rows(), "d" * 32, "e" * 32
        for r in own:
            if r["kind"] == "part" and r["recording"] in (SHIP, LANDER):
                r["recordedTo"] = T0 + 43500
            elif r["kind"] == "ship" and r["ship"] in (SHIP, LANDER):
                r["recordings"] = [r["ship"], docked, home]
        for rec, a, b in ((docked, 43500, 44000), (home, 44000, 60000)):
            own.append({"kind": "part", "mission": 3, "recording": rec, "recordedFrom": T0 + a, "recordedTo": T0 + b})
        for n, at in ((1, 1e6), (2, 2e6 + 5000)):
            like = next(r for r in own if r["kind"] == "event" and r["launch"] == n)
            own += [dict(like, event=kind, ship=ship, recordedUT=T0 + t, liveUT=at + t, lastLiveUT=at + t)
                    for kind, ship, t in (("JointDock", LANDER, 43500), ("JointUndock", LANDER, 44000), ("OutOf", SHIP, 55000))]
        return own, home

    def test_the_watch_goes_on_with_the_ship_that_flies_home_after_an_undock(self):
        # First flight of mission 47: watched since its liftoff, the lander kept the watch at the undock, and the way home was not seen.
        own, home = self.flies_home_after_a_dock()
        for plan in ("pilot", "warp"):
            ln = lane(own, plan=plan, launches=1)
            self.assertEqual([], ll.uncovered(ln))
            steps = ll.pass_steps(ln.mission, "b", "x", "p", ln.mission.launches[0], ll.WARPED, TREE)[0]
            clock = [float(re.search(r"\+([0-9.]+)\}", s["args"]["ut"]).group(1)) if s["cmd"] == "WarpToUT" else None for s in steps]
            on = [i for i, s in enumerate(steps) if s["cmd"] == "FarWatch" and s["args"].get("rec") == home]
            self.assertEqual(1, len(on))
            at = next(c for c in reversed(clock[:on[0]]) if c is not None)
            self.assertTrue(44000 + ll.SEEN_AFTER < at < 44000 + 30.0, at)

    def test_the_dry_check_finds_a_watch_that_stays_behind_at_an_undock(self):
        ln, had = lane(self.flies_home_after_a_dock()[0], plan="pilot", launches=1), ll._Watch.after_undock
        try:
            ll._Watch.after_undock = lambda self, rut: None
            said = ll.uncovered(ln)
        finally:
            ll._Watch.after_undock = had
        self.assertTrue(any("may stay behind at the undock at 44000.0" in s for s in said), said)

    def test_the_plan_of_the_bodies_stops_only_there_and_at_the_end(self):
        ln = lane(self.flies_home_after_a_dock()[0], plan="bodies", launches=1, rewatch=False)
        self.assertEqual([], ll.uncovered(ln))
        steps = ll.pass_steps(ln.mission, "b", "x", "p", ln.mission.launches[0], ll.BODIES, TREE)[0]
        ones = [float(re.search(r"\+([0-9.]+)\}", s["args"]["ut"]).group(1)) for s in steps if s["cmd"] == "TimeJump"]
        self.assertEqual(4, len(ones), ones)       # into the space, the landing, out of the space, the end

    def test_no_plan_writes_a_line_for_every_ghost_and_frame(self):
        for plan in ll.PLANS:
            said = [s["args"]["value"] for s in ll.lane_steps(lane(plan=plan))[0] if not isinstance(s, str) and s["cmd"] == "SetSetting" and s["args"]["name"] == "ghostRenderTracing"]
            self.assertEqual({"false"}, set(said), plan)

    def test_the_dry_check_finds_a_dock_nobody_watches(self):
        ln, steps = lane(self.ends_with("Dock"), plan="pilot"), ll.pass_steps
        try:
            ll.pass_steps = lambda *a, **kw: self.left_early(steps(*a, **kw))
            said = ll.uncovered(ln)
        finally:
            ll.pass_steps = steps
        self.assertTrue(any("is not watched" in s for s in said), said)

    @staticmethod
    def left_early(made):
        out = [dict(s) if isinstance(s, dict) else s for s in made[0]]
        last = max(i for i, s in enumerate(out) if isinstance(s, dict) and s["cmd"] == "WarpToUT")
        return (out[:last] + [{"cmd": "FarWatch", "args": {"op": "stop"}}] + out[last:],) + tuple(made[1:])

    def test_the_log_patterns_read_the_lines_the_game_writes(self):
        ln = lane()
        required, forbidden = ll.log_contracts(ln)
        # Lines of a flown lane (CLG-1, 2026-12-27), with this tree and other names.
        log = "\n".join([
            "[LOG 17:42:22.553] [Parsek][INFO][GhostSamples] sampling follow=%s file=parsek-ghost-samples.jsonl" % TREE,
            "[LOG 17:42:22.283] [Parsek][INFO][Rewatch] Adopted drone=2590335455 member=" + SHIP,
            "[LOG 07:53:40.957] [Parsek][INFO][Rewatch] Leave reason=MissionEnded",
            "[LOG 17:50:17.501] [Parsek][INFO][Rewatch] Return restore folder=x restored=41 deleted=0 unchanged=5757 verified=True statOnly=5755 hashed=0",
            "[LOG 17:50:58.052] [Parsek][INFO][TestCommands] missionconfig applied: mission='Small' tree=%s loop=True intervalSeconds=10 anchorUt=1.5 unitBuilt=True phaseAnchorUt=2" % TREE,
            "MISSIONMARK label=lane3-loop-0-followed", "MISSIONMARK label=lane3-loop-1-followed"])
        self.assertEqual([True] * len(required), [bool(re.search(p, log)) for p in required])
        self.assertEqual([], [p for p in forbidden if re.search(p, log)])
        self.assertTrue(any(re.search(p, "[Parsek][WARN][TestCommands] farwatch rejected reason=unsafe:DockingCapture index=138") for p in forbidden))
        pressed = "[Parsek][WARN][TestCommands] farwatch rejected reason=button-entry-refused:%s via=recordings index=251"
        self.assertFalse(any(re.search(p, pressed % "already-watching") for p in forbidden))
        self.assertTrue(any(re.search(p, pressed % "disabled") for p in forbidden))
        self.assertTrue(any(re.search(p, pressed % "already-watching") for p in ll.log_contracts(lane(rewatch=False))[1]))
        self.assertIn(TREE, tomllib.loads(ll.build(ln))["runtime"]["ghostSamples"])

    def test_a_route_is_followed_at_its_calculated_launches(self):
        ln = lane(route="Fuel Run", now=900000.0, rewatch=False, live="[[fixture.liveState]]\npid = 5\npartResources = [ { part = \"x\", resources = { LiquidFuel = 1 } } ]")
        self.assertEqual([], tool.check(ll.build(ln), ln))
        steps = [s for s in ll.lane_steps(ln)[0] if isinstance(s, dict)]
        text = "LoopRoute: route r1 cycle=cycle-%d FIRED full cycle (dispatch+debit+delivered) at ut=1; "
        required, forbidden = ll.log_contracts(ln)
        self.assertEqual(2, sum(1 for p in required if re.search(p, text % 0) or re.search(p, text % 1)))
        self.assertTrue(any(re.search(p, "LoopRoute: route r1 cycle=cycle-1 BLOCKED") for p in forbidden))
        self.assertEqual(["SealSlot", "RouteCommand", "RouteCommand"], [s["cmd"] for s in steps if s["cmd"] in ("SealSlot", "RouteCommand", "MissionConfig", "StartLoopPlayback")])
        uts = [float(s["args"]["ut"]) for s in steps if s["cmd"] == "WarpToUT"]
        self.assertEqual(sorted(set(uts)), uts)
        for at in (1e6 + 2, 1e6 + 3000 - ll.BEFORE, 2e6 + 2, 2e6 + 8000 - ll.BEFORE):
            self.assertIn(at, uts)

    def test_the_wait_for_a_run_of_a_route_is_jumped_unless_all_is_warped(self):
        for plan, jumps in (("short", True), ("warp", False)):
            ln = lane(route="Fuel Run", now=900000.0, rewatch=False, plan=plan)
            to = ["%.0f" % float(s["args"]["ut"]) for s in ll.lane_steps(ln)[0] if isinstance(s, dict) and s["cmd"] == "TimeJump"]
            self.assertEqual(jumps, "%.0f" % (1e6 - ll.TO_LAUNCH) in to)

    def test_a_recording_that_goes_on_after_a_load_is_thrown_away(self):
        cmds = [s["cmd"] for s in ll.lane_steps(lane(resumes=True))[0] if isinstance(s, dict)]
        at = cmds.index("StopRecording")
        self.assertEqual(["LoadGame", "StopRecording", "DiscardTree"], cmds[at - 1:at + 2])

    def test_only_a_private_save_turns_the_analyzer_off(self):
        for save, off in (("fixtures/saves/x", False), ("fixtures/local-saves/x", True)):
            self.assertEqual(off, "analyzer" in tomllib.loads(ll.build(lane(save=save)))["expectations"])

    def test_what_a_lane_sees_is_read_off_its_steps(self):
        ln = lane(plan="short", launches=2)
        spec = tomllib.loads(ll.build(ln))
        seen = ll.watched(spec, TREE, T0, [la["launchUT"] for la in ln.mission.launches])
        def rate(ut, rewatch=False):
            return next((r for a, b, r, w in seen if a <= ut <= b and w == rewatch), None)
        self.assertEqual((1, 1, 1), (rate(T0 + 40000, True), rate(1e6 + 40000), rate(2e6 + 45000)))
        self.assertEqual(1000, rate(T0 + 30000, True))
        self.assertIsNone(rate(1e6 + 30000))                      # jumped over
        self.assertIsNone(rate(1e6 + 1.0))                        # before the watch starts
        self.assertEqual([], ll.watched(spec, "another", T0, [1e6]))

    def test_the_stretches_are_of_the_launches_the_lane_follows(self):
        # catches: the second pass read with the times of a launch that left while the first was still followed.
        own = rows()
        for r in own:
            if r["kind"] == "event" and r["event"] == "End" and r["launch"] == 1:
                r["liveUT"] = r["lastLiveUT"] = 2.1e6
        third = [dict(r, launch=3, **{k: r[k] + 1e6 for k in ("launchUT", "endUT", "liveUT", "lastLiveUT") if k in r}) for r in own if r.get("launch") == 2]
        ln = lane(own + third, rewatch=False)
        self.assertEqual([1e6, 3e6], [la["launchUT"] for la in ln.mission.flown(3)])
        seen = ll.watched(tomllib.loads(ll.build(ln)), TREE, T0, [la["launchUT"] for la in ln.mission.launches])
        self.assertEqual(seen, sorted(seen))
        self.assertGreater(seen[-1][1], 3e6)
        self.assertFalse([s for s in seen if 2.11e6 < s[0] < 3e6])

    def test_dry_samples_are_cut_to_what_the_lane_sees(self):
        samples = [{"k": "tree", "id": TREE}] + [dict(r, n=n, ut=ut) for n, ut, w in ((1, 5.0, 1), (2, 15.0, 1), (3, 5.0, 0), (4, 25.0, 1))
                                                 for r in ({"k": "f", "rewatch": w, "warp": 1.0}, {"k": "g", "on": 1})]
        said = [{"kind": "launch"}] + [{"k": "x", "n": n} for n in (1, 2, 3, 4)]
        rows_, left = ll.cut_to([(0.0, 10.0, 1, True), (10.0, 20.0, 1000, True)], samples, said)
        self.assertEqual([1, 1, 2, 2], [r["n"] for r in rows_ if "n" in r])
        self.assertEqual(([1.0, 1000.0], [1, 0]), ([r["warp"] for r in rows_ if r["k"] == "f"], [r["on"] for r in rows_ if r["k"] == "g"]))
        self.assertEqual([1, 2], [r["n"] for r in left if "n" in r])

    def test_the_tree_is_found_by_its_recordings(self):
        sfs = "GAME\n{\nSCENARIO\n{\nname = ParsekScenario\n%s}\n}\n" % "".join(
            "RECORDING_TREE\n{\nid = %s\nRECORDING\n{\nrecordingId = %s\n}\n}\n" % (t, r) for t, r in (("t1", STAGE), ("t2", SHIP)))
        self.assertEqual("t2", tool.tree_of(sfs, [SHIP]))
        with self.assertRaises(ValueError):
            tool.tree_of(sfs, [LANDER])
        # Of a mission that takes in another one's flight, neither tree is the one.
        with self.assertRaises(ValueError):
            tool.tree_of(sfs, [SHIP, STAGE])
        # The load cuts a recording of it in two: the second half is in no file.
        self.assertEqual("t2", tool.tree_of(sfs, [SHIP, LANDER]))

    def test_a_watch_on_a_recording_the_load_names_anew_is_told(self):
        sfs = "GAME\n{\nSCENARIO\n{\nname = ParsekScenario\nRECORDING_TREE\n{\nid = t\nRECORDING\n{\nrecordingId = %s\n}\n}\n}\n}\n" % SHIP
        spec = '[driver]\nsteps = [{ cmd = "FarWatch", args = { op = "start", rec = "%s" } }, { cmd = "FarWatch", args = { op = "stop" } }, { cmd = "StopRecording" }]\n'
        self.assertEqual([], tool.unnamed(sfs, spec % SHIP))
        self.assertEqual([LANDER], tool.unnamed(sfs, spec % LANDER))

    def test_a_mission_whose_launch_save_is_gone_gets_no_rewatch(self):
        sfs = "GAME\n{\nSCENARIO\n{\nname = ParsekScenario\n%s}\n}\n" % "".join(
            "RECORDING_TREE\n{\nid = %s\nRECORDING\n{\nrecordingId = r\nrewindSave = %s\n}\n}\n" % (t, rw) for t, rw in (("t1", "rw_1"), ("t2", "rw_2"), ("t3", "")))
        with tempfile.TemporaryDirectory() as d:
            os.makedirs(os.path.join(d, "Parsek", "Saves"))
            open(os.path.join(d, "Parsek", "Saves", "rw_1.sfs.gz"), "w").close()
            self.assertIsNone(tool.rewatch_refused(d, sfs, "t1"))
            self.assertIn("rw_2", tool.rewatch_refused(d, sfs, "t2"))
            self.assertIn("none named", tool.rewatch_refused(d, sfs, "t3"))

    def test_a_mission_a_supply_route_owns_gets_no_loop(self):
        sfs = "GAME\n{\nSCENARIO\n{\nname = ParsekScenario\nROUTES\n{\nROUTE\n{\nbackingMissionTreeId = t1\n}\n}\n}\n}\n"
        self.assertIn("--drop-routes", tool.loop_refused(sfs, "t1"))
        self.assertIsNone(tool.loop_refused(sfs, "t2"))

    def test_rows_of_another_mission_are_not_taken(self):
        with self.assertRaises(ValueError):
            ll.Mission(rows(), 4)


if __name__ == "__main__":
    unittest.main()
