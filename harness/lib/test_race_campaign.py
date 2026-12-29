"""The race campaign's generator (lib/racecampaign.py, tools/build_race_campaign.py) and the
files it wrote: they are what the schedule and the CS specs give today, byte for byte."""

import contextlib
import copy
import glob
import io
import os
import re
import shutil
import sys
import tempfile
import tomllib
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(HERE)
for _p in (HERE, HARNESS_ROOT, os.path.join(HARNESS_ROOT, "tools")):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import build_race_campaign as tool  # noqa: E402
import campaign  # noqa: E402
import campaign_runner  # noqa: E402
import hlib  # noqa: E402
import raceboard  # noqa: E402
import racecampaign as rc  # noqa: E402
import raceoverlay  # noqa: E402
import run  # noqa: E402

FIRST, EARLIER, FLYBY = "RCA-1-first-orbit", "RCB-1-earlier-orbit", "RCA-2-mun-flyby"
LATER, ORBIT, SCIENCE, LANDING, LAST = (
    "RCB-2-later-mun-flyby", "RCA-3-mun-orbit", "RCA-4-mun-science", "RCA-5-mun-landing",
    "RCB-5-last-look")
CS4, CS4B, CS5 = ("CS-4-career-orbit-return", "CS-4b-career-tracking-station",
                  "CS-5-career-mun-flyby")
CS6, CS6B, CS6C, CS7 = ("CS-6-career-mun-orbit", "CS-6b-career-astronaut-complex",
                        "CS-6c-career-mun-science", "CS-7-career-mun-landing")
STAGES = (CS4, CS4B, CS5, CS6, CS6B, CS6C, CS7, "CS-1-science-first-hop", "CS-2-science-engineering101")
GAMES = ("game-three", "game-four", "science-two")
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
        self.assertEqual(["game-four", "game-three", "race-mun", "science-two"], tool.schedule_names())
        for name in tool.schedule_names():
            for path, text in tool.generated(name).items():
                self.assertEqual(text, tool.committed(path),
                                 "%s is old: run python tools/build_race_campaign.py" % path)

    def test_no_campaign_lane_is_written_by_hand(self):
        ours = {p for n in tool.schedule_names() for p in tool.generated(n)}
        there = {"scenarios/" + os.path.basename(p) for names in (
            "RC[A-D]-*.toml", "RACE-34[a-d]*.toml", "RACE-35[a-d]*.toml", "RACE-52[a-d]*.toml")
            for p in glob.glob(os.path.join(HARNESS_ROOT, "scenarios", names))}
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
        self.assertEqual(dict(zip(lanes, [()] + [(l,) for l in lanes])),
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

    def test_the_leak_scan_is_armed_once_a_rival_is_in_the_race(self):
        for name in tool.schedule_names():
            schedule = rc.parse_schedule(tool._load("campaigns", "schedules", name + ".toml"), _cs())
            for lane in schedule.lanes:
                with self.subTest(lane=lane.lane_id):
                    spec = tool._load("scenarios", lane.lane_id + ".toml")
                    self.assertEqual(len(schedule.players_with(lane)) > 1, spec["expectations"]["race"]["gating"])
                    self.assertEqual(lane.lane_id != "RACE-52a1-first-hop", spec["expectations"]["race"]["gating"])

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


class GameTests(unittest.TestCase):
    """The games of three and four players (`game-three`, `game-four`): who meets whom, who holds
    what, and each lane's race patterns and board oracle over the lines the game writes."""

    @staticmethod
    def _load(name):
        table = tool._load("campaigns", "schedules", name + ".toml")
        specs = _cs()
        schedule = rc.parse_schedule(table, specs)
        views = rc.board_views(schedule)
        counts = rc.recording_counts(schedule, specs, tool.host_counts(_cs()))
        return schedule, views, {l.lane_id: rc.build_lane(schedule, l, views[l.lane_id], specs,
                                                          counts[l.lane_id]) for l in schedule.lanes}

    def test_every_seat_and_look_of_the_four_is_another_one(self):
        schedule = self._load("game-four")[0]
        self.assertEqual({0, 1, 2, 3}, {p.slot for p in schedule.players})
        there = {}
        start = os.path.join(HARNESS_ROOT, *schedule.start_folder.split("/"), "players")
        for name in os.listdir(start):
            with open(os.path.join(start, name, "player.cfg"), encoding="utf-8") as fh:
                there[name] = int(re.search(r"look = (\d)", fh.read()).group(1))
        looks = [there.get(p.player_id, p.join_look) for p in schedule.players]
        self.assertEqual([0, 1, 2, 3], sorted(looks))
        self.assertEqual({p.player_id for p in schedule.players if p.join_look is None}, set(there))

    def test_who_has_whose_files(self):
        schedule = self._load("game-four")[0]
        met = {l.short[-2:]: "".join(sorted({b.player.name[0] for b in schedule.before(l)}))
               for l in schedule.lanes}
        self.assertEqual({"a1": "", "b1": "A", "c1": "A", "d1": "ABC", "c2": "AC", "a2": "ABCD",
                          "b2": "ABCD", "c3": "ABCD", "d2": "ABCD"}, met)
        players = {l.short[-2:]: len(schedule.players_with(l)) for l in schedule.lanes}
        self.assertEqual({"a1": 2, "b1": 2, "c1": 3, "d1": 4, "c2": 3, "a2": 4, "b2": 4, "c3": 4,
                          "d2": 4}, players)
        three = self._load("game-three")[0]
        self.assertEqual([2, 2, 3, 3, 3, 3], [len(three.players_with(l)) for l in three.lanes])

    def test_who_holds_what_at_the_end(self):
        for name, held in (("game-three", {"ReachedSpace": "Cora", "Kerbin/Orbit": "Cora"}),
                           ("game-four", {"ReachedSpace": "Dan", "Kerbin/Orbit": "Dan",
                                          "Mun/Flyby": "Cora"})):
            schedule, views, _ = self._load(name)
            looks = [l for l in schedule.lanes if not l.flies]
            self.assertEqual({p.name for p in schedule.players}, {l.player.name for l in looks})
            for lane in looks:
                now = {row: p.name for row, p in views[lane.lane_id].synced.items()}
                self.assertEqual(held, {row: now.get(row) for row in held}, lane.lane_id)
                self.assertEqual([held["ReachedSpace"]], [
                    p.name for p in rc.final_winners(views[lane.lane_id])])

    def test_only_the_looks_of_a_game_with_an_end_are_after_it(self):
        for name in ("game-three", "game-four"):
            schedule, _, specs = self._load(name)
            for lane in schedule.lanes:
                spec = specs[lane.lane_id]
                self.assertEqual(None if not schedule.ends else rc.END_FAR_OFF if lane.flies
                                 else "now", spec["fixture"]["race"].get("endDate"))
                self.assertEqual(schedule.ends and not lane.flies,
                                 spec["expectations"]["race"]["board"].get("final", False))
                self.assertEqual(schedule.ends and lane.flies, any(
                    "Final board" in p for p in _patterns(spec, "forbidden")))

    # -------------------------------------------------------------- a flown game, as its logs

    def _logs(self, name, change=lambda lane_id, text: text):
        """(schedule, specs, by lane its race patterns, its log, and the oracle's result)."""
        schedule, views, specs = self._load(name)
        results, logs, told = {}, {}, {}
        for lane in schedule.lanes:
            view = views[lane.lane_id]
            handed = [a for l in schedule.before(lane) for a in results[l.lane_id].to_dict()["awards"]]
            handed = [a for i, a in enumerate(handed) if a not in handed[:i]]
            had = [l for l in schedule.before(lane)]
            me, clock = lane.player, 9 * rc.KERBIN_DAY_SECONDS
            lines = ["[Race] Gate: race save raceId=race_0 playerId=%s slot=%d x" % (me.player_id, me.slot),
                     "[RaceSites] Sites applied: table=kerbin-equator-1 home=%d x" % me.slot]
            rivals = [p for p in schedule.players if p != me and p.name in {l.player.name for l in had}]
            sync = "racecommand sync: lastSync=ok rivals=%d %s " % (len(rivals), " ".join(
                "rival%d=%s,2,1,3/3" % (i, p.player_id) for i, p in enumerate(rivals)))
            who = schedule.players_with(lane)
            lines += self._changes(view.synced_changes)
            if schedule.ends and not lane.flies:
                sums = rc.final_winners(view)
                lines.append("[RaceBoard] Final board: winners=%s cutoffs=%s held %s" % (
                    ",".join(p.player_id for p in sums), ",".join(p.player_id + ":2" for p in who),
                    "".join("%s=%s@%d " % (row, p.player_id, min(
                        a["ut"] for a in handed if a["milestone"] == row))
                        for row, p in view.synced.items())))
                lines.append("[RaceSync] Message posted: The game has ended: %s" % (
                    "you win" if sums[0] == me else "so far %s leads" % sums[0].name))
            lines += [sync] + self._board(view.synced_places, who)
            lines.append("MISSIONMARK label=%s-synced ut=%d" % (
                lane.mark, 300 if lane.flies and me.name not in told else clock))
            told[me.name] = True
            if lane.flies:
                for i, row in enumerate(lane.takes):
                    ut = lane.launch_ut + 200.0 + 50 * i
                    lines += ["[GameStateStore] AddEvent: MilestoneAchieved key='%s' tag='r' ut=%.1f x"
                              % (row, ut),
                              "[Parsek][INFO][GameStateRecorder] Milestone enriched: '%s' funds=16000 "
                              "rep=3.0 sci=2.0" % row]
                lines += self._changes(view.shared_changes)
                lines += ["[RaceSync] exported seq=2 flights=1 x", "[RaceSync] copied out seq=2 files=3 of=3",
                          "[RaceSync] shared folder: state=UpToDate left=0", sync]
                lines += self._board(view.shared_places, who)
                lines.append("MISSIONMARK label=%s-shared ut=%d" % (lane.mark, clock))
                if lane.look_lane:
                    rival = schedule.lane(lane.look_lane).player
                    lines += ["listhandles kind=rivals count=1 lane=on ghosts=1 ",
                              "listhandles rivalGhost index=0 rec=r player=%s body=Kerbin alt=80112 "
                              "vessel=false colliders=0 commNet=false" % rival.short,
                              "MISSIONMARK label=%s-looked ut=%d" % (lane.mark, clock)]
            logs[lane.lane_id] = change(lane.lane_id, "\n".join(lines) + "\n")
            results[lane.lane_id] = raceboard.board_oracle(
                specs[lane.lane_id]["expectations"]["race"], logs[lane.lane_id], handed)
        patterns = {l.lane_id: [p for part in rc.race_patterns(schedule, l, views[l.lane_id]).values()
                                for p in part] if l.flies
                    else rc.race_patterns(schedule, l, views[l.lane_id])[rc.GATE_SYNCED]
                    for l in schedule.lanes}
        return schedule, specs, patterns, logs, results

    @staticmethod
    def _changes(changes):
        return ["[RaceBoard] Holder changed: milestone=%s from=%s to=%s ut=22100.5 "
                % (row, had.player_id if had else "none", has.player_id) for row, had, has in changes]

    @staticmethod
    def _board(rows, players):
        out = ["listhandles kind=board count=%d truncated=false ladder=standard-1 testGame=true "
               "players=%d held=%d firsts=-" % (len(rows), len(players), len(rows))]
        for i, p in enumerate(players):
            mine = [row for row, by in rows.items() if by[0] == p]
            points = sum(raceboard.row_points(row, by.index(p) + 1) for row, by in rows.items() if p in by)
            out.append("listhandles board player index=%d id=%s name='%s' seq=2 points=%.2f held=%d "
                       % (i, p.player_id, p.name, points, len(mine)))
        return out + ["listhandles board row index=%d id=%s holders=%s names='%s' ut=22000 points=%.2f "
                      "marks='' later=%s" % (
                          i, row, by[0].player_id, by[0].name, raceboard.row_points(row), ",".join(
                              "%s:%d:%.2f" % (p.player_id, n, raceboard.row_points(row, n))
                              for n, p in enumerate(by, 1) if n > 1) or "none")
                      for i, (row, by) in enumerate(rows.items())]

    def test_a_good_game_is_green_from_the_first_lane_to_the_last(self):
        for name in GAMES:
            schedule, specs, patterns, logs, results = self._logs(name)
            for lane in schedule.lanes:
                with self.subTest(lane=lane.lane_id):
                    log, result = logs[lane.lane_id], results[lane.lane_id]
                    self.assertEqual([], [p for p in patterns[lane.lane_id] if not re.search(p, log)])
                    self.assertEqual([], [p for p in _patterns(specs[lane.lane_id], "forbidden")
                                          if re.search(p, log)])
                    self.assertEqual((raceboard.STATUS_PASS, (), ()),
                                     (result.status, result.mismatches, result.errors))
                    self.assertTrue(set(patterns[lane.lane_id]) <= set(_patterns(specs[lane.lane_id])))

    def test_one_save_with_another_final_board_reds_its_lane(self):
        good = self._logs("game-four")[3]
        ana, dan = "p_" + "1" * 32, "p_" + "4" * 32
        for lane_id, old, new in (
                ("RACE-35c3-final-board", "winners=" + dan, "winners=" + ana),
                ("RACE-35a2-final-board", "held ReachedSpace=" + dan, "held ReachedSpace=" + ana),
                ("RACE-35d2-final-board", "Final board: ", "Board computed: "),
                ("RACE-35b2-final-board", ana + ":2,", "")):
            with self.subTest(lane=lane_id):
                self.assertEqual(1, good[lane_id].count(old))
                results = self._logs("game-four", lambda i, text: text.replace(old, new)
                                     if i == lane_id else text)[4]
                self.assertEqual({lane_id}, {i for i, r in results.items() if r.failed},
                                 {i: r.errors for i, r in results.items() if r.errors})

    def test_a_player_who_never_heard_of_the_others_reds_the_merged_look(self):
        _, _, patterns, logs, _ = self._logs("game-three")
        lane_id = "RACE-34b2-all-together"
        alone = logs[lane_id].replace("rival1=p_" + "3" * 32, "rival1=p_" + "9" * 32)
        self.assertNotEqual(alone, logs[lane_id])
        self.assertEqual(1, sum(1 for p in patterns[lane_id] if not re.search(p, alone)))

    def test_the_rows_of_a_flight_are_read_from_its_cs_spec(self):
        self.assertIn("Kerbin/Orbit", self._load("game-four")[0].lane("RACE-35a1-first-orbit").takes)
        self.assertEqual(("Mun/Flyby",), self._load("game-four")[0].lane("RACE-35c2-mun-flyby").takes)
        specs = _cs()
        _patterns(specs[CS4])[:] = [p for p in _patterns(specs[CS4]) if "'Kerbin/Orbit'" not in p]
        self.assertNotIn("Kerbin/Orbit", rc._rows_taken([CS4], specs))

    def test_a_science_game_has_an_empty_board_and_says_its_mode(self):
        schedule, views, specs = self._load("science-two")
        registry = tool._load("coverage", "registry.toml")
        self.assertEqual([("Ana", 0), ("Bob", 1), ("Ana", 2), ("Bob", 3)],
                         [(l.player.name, len(schedule.before(l))) for l in schedule.lanes])
        for lane in schedule.lanes:
            spec, view = specs[lane.lane_id], views[lane.lane_id]
            self.assertEqual(({}, {}), (view.synced, view.shared))
            self.assertIn("nobody has a first", spec["description"])
            self.assertTrue(spec["expectations"]["race"]["board"]["empty"])
            self.assertIn("science-mode", spec["dimensionsCovered"]["D14"])
            self.assertNotIn("career", spec["dimensionsCovered"]["D14"])
            self.assertIn("science-game", spec["dimensionsCovered"]["D19"])
            found = hlib.validate_spec(spec, registry)
            self.assertTrue(found.ok, found.errors)
        same = [specs[l]["driver"]["missionParams"] for l in ("RACE-52a1-first-hop", "RACE-52b1-same-hop")]
        self.assertEqual(same[0], same[1])
        # Bob's site is in another biome, so with her readings counted as his he would still earn 7.33 of the 21.5.
        self.assertEqual(21.0, same[1]["recoverMinScienceGain"])

    def test_both_players_keep_the_same_science_after_the_node(self):
        _, _, specs = self._load("science-two")
        for lane_id in ("RACE-52a2-engineering", "RACE-52b2-engineering"):
            pins = [p for p in specs[lane_id]["expectations"]["logContracts"]["required"] if "observedAfter=science=" in p]
            self.assertEqual(1, len(pins))
            self.assertTrue(re.search(pins[0].split(" ")[-1] + "$", "observedAfter=science=16.5"))
            self.assertFalse(re.search(pins[0].split(" ")[-1], "observedAfter=science=13.5"))

    def test_a_first_that_turns_up_in_a_science_game_reds_its_lane(self):
        _, _, patterns, logs, _ = self._logs("science-two")
        lane_id = "RACE-52b1-same-hop"
        one = logs[lane_id].replace("board count=0 ", "board count=1 ")
        self.assertNotEqual(one, logs[lane_id])
        self.assertEqual(2, sum(1 for p in patterns[lane_id] if not re.search(p, one)))

    def test_a_level_end_is_refused(self):
        players = [rc.Player(n, "p_" + str(i) * 32, i) for i, n in enumerate(("Ana", "Bob"))]
        with self.assertRaises(rc.ScheduleError):
            rc.end_text(players, players[0])
        self.assertEqual("(?:so far you lead|you win)", rc.end_text(players[:1], players[0]))


class GameStagingTests(unittest.TestCase):
    """run.py's own staging and the runner's own hand-over, lane by lane through both games, with a
    "flight" that adds one standing to the player's folder."""

    def test_every_lane_starts_as_the_right_player_with_the_right_folder(self):
        for name in GAMES:
            with self.subTest(game=name), tempfile.TemporaryDirectory(prefix="games-") as tmp:
                self._play(name, tmp)

    def _play(self, name, tmp):
        # Closed before the caller removes tmp: Windows deletes no file that is open.
        with contextlib.closing(run.HarnessLogger(os.path.join(tmp, "h.log"))) as logger:
            return self._play_with(name, tmp, logger)

    def _play_with(self, name, tmp, logger):
        schedule, _, specs = GameTests._load(name)
        instance, ends = os.path.join(tmp, "instance"), {}
        os.makedirs(instance)
        clock = iter("2026-12-26T%02d:00:00Z" % h for h in range(24))
        for lane in schedule.lanes:
            handed = None
            if lane.folders:
                handed = os.path.join(tmp, lane.lane_id, "race")
                campaign_runner.copy_race_folders(
                    [os.path.join(tmp, f, "left") for f in lane.folders], handed)
            before = [l for l in schedule.before(lane) if l.player == lane.player]
            saved = os.path.join(tmp, before[-1].lane_id, "save") if before else None
            now = next(clock)
            with contextlib.redirect_stdout(io.StringIO()) as said, \
                    mock.patch.object(run._CTX, "race_from", handed), \
                    mock.patch.object(run._CTX, "stage_from", saved), \
                    mock.patch.object(run, "utcnow_iso", return_value=now):
                ok, leaf, _ = run.stage_fixture(specs[lane.lane_id], instance, run.Runtime(), logger)
            self.assertTrue(ok, said.getvalue()[-2000:])
            save, shared = os.path.join(instance, "saves", leaf), os.path.join(instance, "rs", "0")
            race = os.path.join(save, "Parsek", "Race")
            with open(os.path.join(save, "persistent.sfs"), encoding="utf-8", errors="replace") as fh:
                text = fh.read()
            self.assertEqual(1, text.count("name = ParsekRaceScenario"))
            self.assertIn("playerId = %s\n" % lane.player.player_id, text)
            self.assertIn("siteSlot = %d\n" % lane.player.slot, text)
            standings = {p: len(os.listdir(os.path.join(shared, "players", p, "standings")))
                         if os.path.isdir(os.path.join(shared, "players", p, "standings")) else 0
                         for p in os.listdir(os.path.join(shared, "players"))}
            self.assertEqual({p.player_id: sum(1 for l in schedule.before(lane) if l.player == p and l.flies)
                              for p in schedule.players_with(lane)}, standings, lane.lane_id)
            end = []
            for folder in (race, shared):
                with open(os.path.join(folder, "race.cfg"), encoding="utf-8") as fh:
                    end.append(raceoverlay.end_date(fh.read()))
            self.assertEqual(end[0], end[1])
            if not schedule.ends:
                self.assertIsNone(end[0])
            elif lane.flies:
                self.assertGreater(end[0], now)
            else:
                ends[lane.lane_id] = end[0]
                self.assertLessEqual(end[0], now)
            if lane.flies:
                own = os.path.join(shared, "players", lane.player.player_id, "standings")
                os.makedirs(own, exist_ok=True)
                with open(os.path.join(own, "%06d.pstd" % (len(os.listdir(own)) + 1)), "w") as fh:
                    fh.write(lane.lane_id)
            shutil.copytree(shared, os.path.join(tmp, lane.lane_id, "left"))
            shutil.copytree(save, os.path.join(tmp, lane.lane_id, "save"))
            # As the harvest does: no library craft, and no machine path, in a handed save.
            shutil.rmtree(os.path.join(tmp, lane.lane_id, "save", "Ships"), ignore_errors=True)
            local = os.path.join(tmp, lane.lane_id, "save", "Parsek", "Race", "local.cfg")
            with open(local, encoding="utf-8") as fh:
                text = re.sub(r"(?m)^sharedFolderPath = .*$", "sharedFolderPath = ${raceShared}", fh.read())
            with open(local, "w", encoding="utf-8") as fh:
                fh.write(text)
        self.assertEqual(1 if schedule.ends else 0, len(set(ends.values())), ends)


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
                ("harvest.expectMode is one of", lambda t: t["harvest"].update(expectMode="SANDBOX")),
                ("unknown key 'nope'", lane(0, nope=1)),
                ("no player 'Eve'", lane(0, player="Eve")),
                ("begins RCB-<turn>-", lane(1, id="RCA-9-x")),
                ("a seat 0 to 3", lambda t: t["player"][1].update(slot=0)),
                ("no committed spec 'CS-99'", lane(0, **{"from": ["CS-99"]})),
                ("does not fly; the last stage flies", lane(0, **{"from": [CS4B]})),
                ("flies; the last stage flies", lane(2, **{"from": [CS4, CS5]})),
                ("day counts from 1", lane(0, day=0)),
                ("a time of that day", lane(0, second=21600)),
                ("starts from a folder without " + FIRST, lane(2, folder="start")),
                ("look names a lane its folder does not have", lane(1, folder="start")),
                ("an earlier lane or a list", lane(1, folder=FLYBY)),
                ("an earlier lane or a list", lane(1, folder=[])),
                ("an earlier lane or a list", lane(2, folder=[EARLIER, "start"])),
                ("joinLook is 0 to 3", lambda t: t["player"][1].update(joinLook=4)),
                ("prefix is RACE-<number>", lambda t: t.update(prefix="RC")),
                ("begins RACE-40a<turn>-", lambda t: t.update(prefix="RACE-40")),
                ("ends is true or false", lambda t: t.update(ends=1)),
                ("looks at the final board without " + LANDING,
                 lambda t: (t.update(ends=True), t["lane"][9].update(folder="RCB-4-mun-science"))),
                ("flies after a lane that looks at the final board",
                 lambda t: (t.update(ends=True), t["lane"].append(dict(
                     t["lane"][8], id="RCA-6-too-late", day=25, takes=[], folder=LAST)))),
                ("rows of the ladder", lane(0, takes=["Mun/ReturnFromFlyBy"])),
                ("gate is one of", lane(0, gate="all")),
                ("status is required", lane(0, status="")),
                ("has ReachedSpace already", lane(2, takes=["ReachedSpace"])),
                ("launches before " + FIRST, lane(2, day=1)),
                ("less than a day from " + FIRST, lane(1, second=361)),
                ("countSlack is a number", lane(1, status=UNFLOWN, countSlack=-1)),
                ("goes with the first flight", lane(1, countSlack=1)),
                ("needs a stage that pins the science left once", lane(1, scienceLeft=16)),
                ("recoverScience is a number", lane(1, recoverScience=21.0)),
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
