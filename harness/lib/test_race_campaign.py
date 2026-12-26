"""The race campaign's generator (lib/racecampaign.py, tools/build_race_campaign.py) and the
files it wrote: they are what the schedule and the CS specs give today, byte for byte."""

import copy
import glob
import os
import re
import sys
import tomllib
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(HERE)
for _p in (HERE, HARNESS_ROOT, os.path.join(HARNESS_ROOT, "tools")):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import build_race_campaign as tool  # noqa: E402
import campaign  # noqa: E402
import hlib  # noqa: E402
import racecampaign as rc  # noqa: E402

FIRST, EARLIER, FLYBY = "RCA-1-first-orbit", "RCB-1-earlier-orbit", "RCA-2-mun-flyby"
LATER, ORBIT, SCIENCE, LANDING, LAST = (
    "RCB-2-later-mun-flyby", "RCA-3-mun-orbit", "RCA-4-mun-science", "RCA-5-mun-landing",
    "RCB-5-last-look")
CS4, CS4B, CS5 = ("CS-4-career-orbit-return", "CS-4b-career-tracking-station",
                  "CS-5-career-mun-flyby")
CS6, CS6B, CS6C, CS7 = ("CS-6-career-mun-orbit", "CS-6b-career-astronaut-complex",
                        "CS-6c-career-mun-science", "CS-7-career-mun-landing")
STAGES = (CS4, CS4B, CS5, CS6, CS6B, CS6C, CS7)
UNFLOWN = "AUTHORED 2026-12-23, NEVER FLOWN"
# What the flight of the first two lanes reaches.
KERBIN = ("ReachedSpace", "Kerbin/Orbit", "Kerbin/ReturnFromOrbit")


def _table():
    return tool._load("campaigns", "schedules", "race-mun.toml")


def _cs():
    return {i: tool._load("scenarios", i + ".toml") for i in STAGES}


def _build(table=None, specs=None):
    """(schedule, views, lane specs by id) of a possibly changed schedule or CS spec."""
    specs = specs or _cs()
    schedule = rc.parse_schedule(table or _table(), specs)
    views = rc.board_views(schedule)
    counts = rc.recording_counts(schedule, specs, tool.host_counts(_cs()))
    return schedule, views, {
        l.lane_id: rc.build_lane(schedule, l, views[l.lane_id], specs, counts[l.lane_id])
        for l in schedule.lanes}


def _patterns(spec, key="required"):
    return spec["expectations"]["logContracts"][key]


class CommittedFilesTests(unittest.TestCase):

    def test_every_generated_file_is_the_committed_one_byte_for_byte(self):
        self.assertEqual(["race-mun"], tool.schedule_names())
        for name in tool.schedule_names():
            for path, text in tool.generated(name).items():
                self.assertEqual(text, tool.committed(path),
                                 "%s is old: run python tools/build_race_campaign.py" % path)

    def test_no_campaign_lane_is_written_by_hand(self):
        ours = {p for n in tool.schedule_names() for p in tool.generated(n)}
        there = {"scenarios/" + os.path.basename(p) for p in glob.glob(
            os.path.join(HARNESS_ROOT, "scenarios", "RC[A-D]-*.toml"))}
        self.assertEqual(there, {p for p in ours if p.startswith("scenarios/")})

    def test_the_text_reads_back_as_what_was_built(self):
        _, _, specs = _build()
        files = tool.generated("race-mun")
        for lane_id, spec in specs.items():
            self.assertEqual(spec, tomllib.loads(files["scenarios/%s.toml" % lane_id]))

    def test_each_lane_is_a_valid_spec(self):
        registry = tool._load("coverage", "registry.toml")
        for lane_id, spec in _build()[2].items():
            found = hlib.validate_spec(spec, registry)
            self.assertTrue(found.ok, found.errors)

    def test_the_ladder_flies_them_in_turn(self):
        files = tool.generated("race-mun")
        ladder = campaign.parse_ladder(tomllib.loads(files["campaigns/race-mun.toml"]), _build()[2])
        lanes = [l["id"] for l in _table()["lane"]]
        self.assertEqual(dict(zip(lanes, [""] + lanes)),
                         {s.spec_id: s.race_from for s in ladder.stages()})
        self.assertEqual([("ana", lanes[0::2]), ("bob", lanes[1::2])],
                         [(c.name, [s.spec_id for s in c.stages]) for c in ladder.chains])
        self.assertEqual(("CS Mun Flyby",), ladder.stage(FLYBY).carry_craft)


class StructureFacetTests(unittest.TestCase):
    def test_a_player_has_a_standing_from_the_start_and_one_per_flight(self):
        lanes = _build()[2]

        def standings(lane_id):
            block = lanes[lane_id]["expectations"]["race"]["structure"]
            self.assertTrue(all(p["latestSeq"] == p["latestComplete"] for p in block["player"]))
            return {p["slot"]: p["latestSeq"]["min"] for p in block["player"]}
        self.assertEqual({0: 2}, standings(FIRST))
        self.assertEqual({0: 2, 2: 2}, standings(EARLIER))
        self.assertEqual({0: 3, 2: 2}, standings(FLYBY))
        # Bob's last turn has no flight, so it writes nothing new.
        self.assertEqual({0: 6, 2: 5}, standings("RCB-5-last-look"))

    def test_the_facets_gate_only_where_the_schedule_arms_them(self):
        table = _table()
        for row in table["lane"]:
            row.pop("armStructure", None)
        table["lane"][1]["armStructure"] = True
        armed = [lane_id for lane_id, spec in _build(table)[2].items()
                 if spec["expectations"]["race"]["structure"]["gating"]]
        self.assertEqual([EARLIER], armed)


class FromTheCsSpecsTests(unittest.TestCase):
    """A change of a CS spec is a change of the lane: nothing of it is written down twice."""

    def test_a_pin_or_a_step_that_moves_moves_the_lane(self):
        before = _build()[2]
        specs = _cs()
        self.assertIn("TechResearched", _patterns(specs[CS4])[2])
        _patterns(specs[CS4])[2] += "MOVED"
        specs[CS4]["expectations"]["recordings"]["count"] = {"min": 9, "max": 9}
        specs[CS5]["driver"]["missionParams"]["ascentTimeoutSeconds"] = 1
        table = _table()
        table["lane"][1].update(status=UNFLOWN, countSlack=1, armStructure=False)
        after = _build(table, specs)[2]
        for lane_id, count in ((FIRST, {"min": 9, "max": 9}), (EARLIER, {"min": 8, "max": 10})):
            self.assertIn(_patterns(specs[CS4])[2], _patterns(after[lane_id]))
            self.assertEqual(count,
                             after[lane_id]["expectations"]["recordings"]["count"])
            self.assertNotEqual(before[lane_id], after[lane_id])
        self.assertEqual(1, after[FLYBY]["driver"]["missionParams"]["ascentTimeoutSeconds"])

    def test_the_cs_steps_are_all_there_and_in_order(self):
        for lane_id, source in ((FIRST, CS4), (EARLIER, CS4), (FLYBY, CS5)):
            steps = iter(_build()[2][lane_id]["driver"]["steps"])
            missing = [s for s in _cs()[source]["driver"]["steps"] if s not in steps]
            self.assertEqual([], missing, lane_id)

    def test_the_flyby_lane_does_the_tracking_station_stage_on_the_way(self):
        spec = _build()[2][FLYBY]
        steps = spec["driver"]["steps"]
        upgrades = [s for s in _cs()[CS4B]["driver"]["steps"] if s.get("cmd") == "KscAction"]
        self.assertTrue(upgrades)
        for s in upgrades:
            self.assertIn(s, steps)
        self.assertLess(steps.index(upgrades[-1]),
                        next(i for i, s in enumerate(steps) if s.get("cmd") == "GoToEditor"))
        self.assertEqual(1, sum(1 for s in steps if s.get("cmd") == "SaveGame"))

    def test_a_count_is_what_the_stages_add_to_the_lane_before(self):
        hosts = tool.host_counts(_cs())
        self.assertEqual((1, 7), (hosts[CS4], hosts[CS5]))
        own = {i: s["expectations"]["recordings"]["count"] for i, s in _cs().items()}
        lanes = {i: s["expectations"]["recordings"]["count"] for i, s in _build()[2].items()}
        self.assertEqual(own[CS5], lanes[FLYBY])
        for side in ("min", "max"):
            self.assertEqual(lanes[FLYBY][side] + own[CS6][side] - hosts[CS6], lanes[ORBIT][side])
            self.assertEqual(lanes[ORBIT][side] + own[CS6C][side] - hosts[CS6C],
                             lanes[SCIENCE][side])
        self.assertEqual(lanes["RCB-4-mun-science"], lanes[LAST])

    def test_the_last_turn_only_looks(self):
        spec = _build()[2][LAST]
        self.assertEqual("seam", spec["driver"]["kind"])
        self.assertFalse(hlib.spec_expects_live_recording(spec))
        self.assertTrue(all(hlib.spec_expects_live_recording(s)
                            for i, s in _build()[2].items() if i != LAST))
        self.assertEqual(["LoadGame", "SetSetting", "SetSetting", "RaceCommand",
                          "ListHandles", "ListHandles", "MissionMark", "RaceCommand", "SaveGame",
                          "FlushAndQuit"], [s["cmd"] for s in spec["driver"]["steps"]])
        self.assertEqual(["rcb5-synced"], spec["expectations"]["race"]["board"]["readings"])
        self.assertTrue(all("Race" in p or "listhandles" in p or "racecommand" in p
                            for p in _patterns(spec)))

    def test_a_splashdown_is_free_in_a_later_flight_and_the_first_science_too(self):
        table = _table()
        next(l for l in table["lane"] if l["id"] == SCIENCE)["status"] = UNFLOWN
        lanes = _build(table)[2]
        for lane_id in (ORBIT, SCIENCE, LANDING):
            self.assertFalse(any("Kerbin/Splashdown" in p
                                 for p in _patterns(lanes[lane_id], "forbidden")), lane_id)
        self.assertTrue(any("Kerbin/Splashdown" in p for p in _patterns(_cs()[CS6], "forbidden")))
        exact = "observedAfter=science=5\\.5"
        self.assertTrue(any(exact in p for p in _patterns(_cs()[CS6B])))
        left = [p for p in _patterns(lanes[SCIENCE]) if "target=advRocketry" in p]
        self.assertEqual([True], [p.endswith("observedAfter=science=[0-9.]+") for p in left])
        self.assertTrue(any("science=18\\.5" in p for p in _patterns(lanes[FIRST])))

    def test_a_wet_landing_after_an_earlier_one_is_no_defect_at_another_site(self):
        lanes = _build()[2]
        wet = "recover pressed pid=1 vessel=CS Mun Flyby situation=SPLASHED "
        for lane_id, passes in ((FLYBY, False), (LATER, True)):
            landing = [p for p in _patterns(lanes[lane_id]) if "recover pressed" in p]
            self.assertEqual(1, len(landing))
            self.assertEqual(passes, bool(re.search(landing[0], wet)), lane_id)
            self.assertTrue(re.search(landing[0], wet.replace("SPLASHED", "LANDED")))

    def test_the_launch_day_is_an_exact_warp_right_before_the_flight(self):
        for lane_id, ut in ((FIRST, "43560"), (EARLIER, "21960"), (FLYBY, "87800")):
            steps = _build()[2][lane_id]["driver"]["steps"]
            first = next(i for i, s in enumerate(steps) if s.get("cmd") == "GoToEditor")
            self.assertEqual(("WarpToUT", {"ut": ut}),
                             (steps[first - 1]["cmd"], steps[first - 1]["args"]), lane_id)

    def test_only_a_lane_that_has_not_flown_leaves_the_batch_split_open(self):
        table = _table()
        for lane in table["lane"][1:3]:
            lane.update(status=UNFLOWN, armStructure=False)
        lanes = _build(table)[2]
        batch = {i: [p for p in _patterns(s) if "BATCH_COMPLETE" in p] for i, s in lanes.items()}
        self.assertEqual([p for p in _patterns(_cs()[CS4]) if "BATCH_COMPLETE" in p], batch[FIRST])
        for lane_id in (EARLIER, FLYBY):
            self.assertTrue(batch[lane_id])
            for p in batch[lane_id]:
                self.assertIn("passed=[1-9][0-9]* failed=0 skipped=[0-9]+ ", p)
                self.assertRegex(p, r"total=\d+ ")


class BoardTests(unittest.TestCase):

    def _held(self, rows):
        return {row: p.name for row, p in rows.items()}

    def test_the_earlier_day_takes_the_row_and_the_change_is_told_once(self):
        _, views, _ = _build()
        orbit = set(KERBIN)
        first, earlier, flyby = views[FIRST], views[EARLIER], views[FLYBY]
        self.assertEqual({}, first.synced)
        self.assertEqual(dict.fromkeys(orbit, "Ana"), self._held(first.shared))
        self.assertEqual({(r, None, "Ana") for r in orbit},
                         {(r, had, has.name) for r, had, has in first.shared_changes})
        # Bob's save was told nothing before its first board, so that one is no change.
        self.assertEqual((dict.fromkeys(orbit, "Ana"), ()),
                         (self._held(earlier.synced), earlier.synced_changes))
        self.assertEqual(dict.fromkeys(orbit, "Bob"), self._held(earlier.shared))
        # Ana's save was told her own, so her next load tells her she lost them.
        self.assertEqual({(r, "Ana", "Bob") for r in orbit},
                         {(r, had.name, has.name) for r, had, has in flyby.synced_changes})
        self.assertEqual({**dict.fromkeys(KERBIN, "Bob"), "Mun/Flyby": "Ana"},
                         self._held(flyby.shared))
        # Bob comes to the Mun after her: his next load tells him that it is taken.
        self.assertEqual((("Mun/Flyby", None, "Ana"),),
                         tuple((r, had, has.name) for r, had, has in views[LATER].synced_changes))
        self.assertEqual((), views[LATER].shared_changes)
        self.assertEqual({"Bob": 3, "Ana": 6}, {
            n: list(self._held(views[LAST].synced).values()).count(n) for n in ("Ana", "Bob")})

    def test_a_later_day_takes_nothing(self):
        table = _table()
        table["lane"][1]["day"] = 4
        del table["lane"][1]["look"]
        _, views, _ = _build(table)
        self.assertEqual({"Ana"}, set(self._held(views[EARLIER].shared).values()))
        self.assertEqual((), views[EARLIER].shared_changes)

    def test_the_gate_leaves_out_what_follows_the_first_board(self):
        table = _table()
        table["lane"][2]["gate"] = "synced"
        armed, synced = _build()[2][FLYBY], _build(table)[2][FLYBY]
        extra = [p for p in _patterns(armed) if p not in _patterns(synced)]
        self.assertTrue(any("id=Mun/Flyby holders=" in p for p in extra), extra)
        self.assertTrue(all(p.startswith("MISSIONMARK label=rca2-synced") for p in extra), extra)
        self.assertEqual([], [p for p in _patterns(synced) if p not in _patterns(armed)])


class PatternTests(unittest.TestCase):
    """The race patterns against the lines the game writes."""

    ANA, BOB = "p_" + "1" * 32, "p_" + "2" * 32

    def _board(self, names):
        ids = {"Ana": self.ANA, "Bob": self.BOB}
        return ["listhandles kind=board count=%d truncated=false ladder=standard-1 testGame=true "
                "players=2 held=%d firsts=-" % (len(names), len(names))] + [
            "listhandles board row index=%d id=%s holders=%s names='%s' ut=22000 "
            % (i, row, ids[n], n) for i, (row, n) in enumerate(names.items())]

    def _log(self, after="Bob", told=1):
        both = lambda n: dict.fromkeys(KERBIN, n)  # noqa: E731
        lines = [
            "[Parsek][INFO][Race] Gate: race save raceId=race_0 playerId=%s slot=2 x" % self.BOB,
            "[Parsek][INFO][RaceSites] Sites applied: table=kerbin-equator-1 home=2 x",
            "racecommand sync: lastSync=ok rivals=%s,1,1,3/3 " % self.ANA]
        lines += self._board(both("Ana")) + ["MISSIONMARK label=rcb1-synced ut=130"]
        lines += ["[Parsek][INFO][RaceBoard] Holder changed: milestone=%s from=%s to=%s ut=22100.5 "
                  % (r, self.ANA, self.BOB) for r in both("") for _ in range(told)]
        lines += ["[Parsek][INFO][RaceSync] exported seq=1 flights=1 x",
                  "[Parsek][INFO][RaceSync] shared folder: state=Sending left=1",
                  # A share after the first copies the new files alone (RaceSyncCopyOutTests).
                  "[Parsek][INFO][RaceSync] copied out seq=1 files=3 of=9",
                  "[Parsek][INFO][RaceSync] shared folder: state=UpToDate left=0"]
        lines += self._board(both(after)) + ["MISSIONMARK label=rcb1-shared ut=24000"]
        lines += ["listhandles kind=rivals count=1 lane=on ghosts=1 ",
                  "listhandles rivalGhost index=0 rec=r1 player=p_111111 body=Kerbin alt=80112 "
                  "vessel=false colliders=0 commNet=false",
                  "MISSIONMARK label=rcb1-looked ut=43960"]
        return "\n".join(lines) + "\n"

    def _race(self, key):
        schedule, views, specs = _build()
        lane = schedule.lane(EARLIER)
        parts = rc.race_patterns(schedule, lane, views[EARLIER])
        if key == "required":
            return parts[rc.GATE_SYNCED] + parts[rc.GATE_SHARED]
        return [p for p in _patterns(specs[EARLIER], key) if "RaceBoard" in p or "listh" in p]

    def test_a_good_log_meets_every_pattern_and_no_forbidden_one(self):
        self.assertEqual([], [p for p in self._race("required") if not re.search(p, self._log())])
        self.assertEqual([], [p for p in self._race("forbidden") if re.search(p, self._log())])

    def test_a_share_that_leaves_something_behind_is_missed(self):
        for good, bad in (("state=UpToDate left=0", "state=Sending left=1"),
                          ("state=UpToDate left=0",
                           "state=UpToDate left=0\nshared folder: state=Held reason=own-files left=0"),
                          ("files=3 of=9", "files=0 of=9")):
            log = self._log()
            self.assertEqual(1, log.count(good))
            log = log.replace(good, bad)
            self.assertEqual(1, sum(1 for p in self._race("required") if not re.search(p, log)), bad)

    def test_a_board_that_did_not_change_hands_is_missed(self):
        missed = [p for p in self._race("required") if not re.search(p, self._log(after="Ana"))]
        self.assertEqual(len(KERBIN), len(missed), missed)

    def test_a_change_told_twice_and_a_solid_ghost_are_forbidden(self):
        self.assertEqual(len(KERBIN), sum(1 for p in self._race("forbidden")
                                          if re.search(p, self._log(told=2))))
        solid = self._log().replace("colliders=0", "colliders=3")
        self.assertEqual(1, sum(1 for p in self._race("forbidden") if re.search(p, solid)))

    def test_every_pattern_compiles(self):
        for spec in _build()[2].values():
            for p in _patterns(spec) + _patterns(spec, "forbidden"):
                re.compile(p)


class ScheduleRefusalTests(unittest.TestCase):

    def _refused(self, fragment, change, specs=None):
        table = copy.deepcopy(_table())
        change(table)
        with self.assertRaises(rc.ScheduleError) as cm:
            rc.parse_schedule(table, specs or _cs())
        self.assertIn(fragment, str(cm.exception))

    def test_each_problem_is_named(self):
        def lane(i, **keys):
            return lambda t: t["lane"][i].update(keys)

        for fragment, change in (
                ("schema must be 1", lambda t: t.update(schema=2)),
                ("unknown key 'nope'", lane(0, nope=1)),
                ("no player 'Eve'", lane(0, player="Eve")),
                ("begins RCB-", lane(1, id="RCA-9-x")),
                ("a seat 0 to 3", lambda t: t["player"][1].update(slot=0)),
                ("no committed spec 'CS-99'", lane(0, **{"from": ["CS-99"]})),
                ("does not fly; the last stage flies", lane(0, **{"from": [CS4B]})),
                ("flies; the last stage flies", lane(2, **{"from": [CS4, CS5]})),
                ("day counts from 1", lane(0, day=0)),
                ("a time of that day", lane(0, second=21600)),
                ("the first lane starts from 'start'", lane(1, folder="start")),
                ("or an earlier lane", lane(1, folder=FLYBY)),
                ("rows of the ladder", lane(0, takes=["Mun/ReturnFromFlyBy"])),
                ("gate is one of", lane(0, gate="all")),
                ("status is required", lane(0, status="")),
                ("has ReachedSpace already", lane(2, takes=["ReachedSpace"])),
                ("launches before " + FIRST, lane(2, day=1)),
                ("less than a day from " + FIRST, lane(1, second=361)),
                ("countSlack is a number", lane(1, status=UNFLOWN, countSlack=-1)),
                ("goes with the first flight", lane(1, countSlack=1)),
                ("needs two flights read", lane(1, status=UNFLOWN)),
                ("armStructure is true or false", lane(3, armStructure="yes")),
                ("look names an earlier lane", lane(1, look={"lane": FLYBY, "after": 1})),
                ("a turn without a flight has", lane(9, day=20)),
                ("a turn without a flight has", lane(9, gate="shared")),
                ("a turn without a flight has", lane(9, takes=["Mun/Flyby"])),
                ("flies is true or false", lane(9, flies="no")),
                ("look needs a rival's launch after its own",
                 lane(1, look={"lane": FIRST, "after": 400}, day=5))):
            with self.subTest(fragment=fragment):
                self._refused(fragment, change)

    def test_a_race_lane_is_no_source(self):
        specs = _cs()
        specs[CS4]["fixture"]["race"] = {"sharedFolder": "empty"}
        self._refused("is a race lane itself", lambda t: None, specs)


if __name__ == "__main__":
    unittest.main()
