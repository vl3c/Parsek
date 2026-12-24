"""The generator of the integration lanes (lib/raceintegration.py, tools/build_race_campaign.py)
and the files it wrote: they are what the table and the single-player lanes give today, byte for
byte. ``RaceIntegrationLaneLogTests`` holds their race patterns against the game's own lines."""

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
import hlib  # noqa: E402
import racecampaign as rc  # noqa: E402
import raceintegration as ri  # noqa: E402

NAME = "rival-campaign"
EARLIER, MERGE, SWITCH, ROUTE = ("RCI-1-earlier-milestone", "RCI-4-refly-merge",
                                 "RCI-8-save-switch", "RCI-9-route-rewind")


def _obj():
    return tool._load("campaigns", "integration", NAME + ".toml")


def _sources(obj=None):
    return tool._specs({lane["from"] for lane in (obj or _obj())["lane"]})


def _build(obj=None, sources=None):
    """(table, lane specs by id, the single-player specs)."""
    obj = obj or _obj()
    sources = sources or _sources(obj)
    table = ri.parse_table(obj, sources)
    return table, {l.lane_id: ri.build_lane(table, l, sources[l.source])
                   for l in table.lanes}, sources


def _logs(spec, key="required"):
    return spec["expectations"]["logContracts"][key]


class CommittedFilesTests(unittest.TestCase):

    def test_every_generated_file_is_the_committed_one_byte_for_byte(self):
        self.assertEqual([NAME], tool.integration_names())
        for path, text in tool.generated_integration(NAME).items():
            self.assertEqual(text, tool.committed(path),
                             "%s is old: run python tools/build_race_campaign.py" % path)

    def test_no_integration_lane_is_written_by_hand(self):
        there = {"scenarios/" + os.path.basename(p) for p in glob.glob(
            os.path.join(HARNESS_ROOT, "scenarios", "RCI-*.toml"))}
        self.assertEqual(there, set(tool.generated_integration(NAME)))

    def test_the_text_reads_back_as_what_was_built_and_is_a_valid_spec(self):
        registry = tool._load("coverage", "registry.toml")
        files = tool.generated_integration(NAME)
        for lane_id, spec in _build()[1].items():
            self.assertEqual(spec, tomllib.loads(files["scenarios/%s.toml" % lane_id]))
            found = hlib.validate_spec(spec, registry)
            self.assertTrue(found.ok, (lane_id, found.errors))


class FromTheSinglePlayerLanesTests(unittest.TestCase):

    def test_every_step_and_pin_of_the_lane_is_there_and_in_order(self):
        table, specs, sources = _build()
        for lane in table.lanes:
            spec, source = specs[lane.lane_id], sources[lane.source]
            steps = iter(spec["driver"]["steps"])
            self.assertEqual([], [s for s in source["driver"]["steps"] if s not in steps])
            self.assertEqual(source["expectations"]["recordings"],
                             spec["expectations"]["recordings"])
            self.assertEqual([], [p for p in _logs(source, "forbidden")
                                  if p not in _logs(spec, "forbidden")])
            batch = [p for p in _logs(source) if p not in _logs(spec)]
            self.assertTrue(all("BATCH_COMPLETE" in p for p in batch), batch)

    def test_a_pin_that_moves_moves_the_lane(self):
        sources = _sources()
        sources["RW-15-earlier-milestone"]["expectations"]["recordings"]["count"]["max"] = 43
        self.assertEqual(43, _build(sources=sources)[1][EARLIER]
                         ["expectations"]["recordings"]["count"]["max"])

    def test_the_newest_share_is_at_least_the_last_one_the_lane_asks_for(self):
        own = {i: s["expectations"]["race"]["structure"]["player"][0]
               for i, s in _build()[1].items()}
        self.assertEqual({"min": 4}, own[MERGE]["latestSeq"])
        self.assertEqual(0, own[MERGE]["brokenLinks"])
        # One share: no link to read.
        for lane in (SWITCH, ROUTE):
            self.assertEqual(({"min": 1}, 0, False), (own[lane]["latestSeq"], own[lane]["links"],
                                                      "brokenLinks" in own[lane]))

    def test_an_unflown_lane_arms_no_window_and_no_batch_split(self):
        obj = _obj()
        for row in obj["lane"]:
            row["status"] = "NEVER FLOWN"
        obj["lane"][3]["status"] = "GREEN 2026-12-24"
        table, specs, sources = _build(obj)
        flown = specs[MERGE]
        source = sources["RW-6-refly-science-discard-merge"]
        self.assertTrue(source["expectations"]["rewind"]["gating"])
        self.assertTrue(flown["expectations"]["rewind"]["gating"])
        self.assertEqual([], [p for p in _logs(source) if p not in _logs(flown)])
        for lane_id, spec in specs.items():
            if lane_id == MERGE:
                continue
            for block in ("rewind", "routes"):
                self.assertFalse(spec["expectations"].get(block, {}).get("gating", False), lane_id)
            for p in _logs(spec):
                if "BATCH_COMPLETE" in p:
                    self.assertIn("passed=[1-9][0-9]* failed=0 skipped=[0-9]+ ", p)


class ExchangeTests(unittest.TestCase):

    def test_an_exchange_follows_its_anchor_and_a_look_its_step(self):
        steps = _build()[1][EARLIER]["driver"]["steps"]
        labels = [s["args"]["label"] for s in steps if s.get("cmd") == "MissionMark"]
        self.assertEqual("rci1-load", labels[0])
        for mark, ours in (("rw15-f-committed", "rci1-f-committed"),
                           ("rw15-before-crossing", "rci1-before-crossing"),
                           ("rw15-crossed", "rci1-crossed")):
            self.assertEqual(labels.index(mark) + 1, labels.index(ours))
        look = next(i for i, s in enumerate(steps) if (s.get("args") or {}).get("label")
                    == "rci1-looked")
        self.assertEqual({"ut": "186030"}, steps[look - 2]["args"])

    def test_the_route_lane_first_exchanges_after_its_rewind(self):
        steps = _build()[1][ROUTE]["driver"]["steps"]
        sync = [i for i, s in enumerate(steps) if s.get("cmd") == "RaceCommand"]
        self.assertEqual(1, len(sync))
        self.assertEqual(("InvokeRewindToLaunch", "OK"),
                         (steps[sync[0] - 1]["cmd"], steps[sync[0] - 1]["expect"]))

    def test_the_boards_say_who_was_first_by_the_hosts_own_ledger(self):
        # Bob's dates are the folder's (RaceFixtureFolders.CampaignRival).
        bob = {"Kerbin/Orbit": 1200.0, "Mun/Landing": 70200.0, "Mun/SurfaceEVA": 70300.0}
        table, _, sources = _build()
        for lane in table.lanes:
            save = sources[lane.source]["fixture"]["saveTemplate"]
            path = os.path.join(HARNESS_ROOT, *save.split("/"), "Parsek", "GameState", "ledger.pgld")
            with open(path, encoding="utf-8") as fh:
                rows = re.findall(r"\n\tut = (\S+)\n(?:\t(?!ut = ).*\n)*?\tmilestoneId = (\S+)",
                                  fh.read())
            first = {}
            for ut, row in rows:
                if rc._ROW_RE.match(row):
                    first[row] = min(first.get(row, float("inf")), float(ut))
            want = {row: "Ana" for row in first}
            for row, ut in bob.items():
                if ut < first.get(row, float("inf")):
                    want[row] = "Bob"
            self.assertEqual(want, {row: p.name for row, p in lane.held.items()}, lane.lane_id)

    def test_nothing_is_shared_while_a_refly_runs(self):
        table, specs, _ = _build()
        lane = next(l for l in table.lanes if l.lane_id == MERGE)
        silent = ri.silent_patterns(lane)
        self.assertEqual(2, len(silent))
        self.assertEqual([], [p for p in silent if p not in _logs(specs[MERGE], "forbidden")])
        a, b = "MISSIONMARK label=rw6-refly1-started ut=1\n", "MISSIONMARK label=rw6-refly1-report ut=2\n"
        share = "[Parsek][INFO][RaceSync] exported seq=3 flights=1\n"
        self.assertTrue(re.search(silent[0], a + share + b))
        self.assertFalse(re.search(silent[0], share + a + b + share))

    def test_only_a_lane_that_merges_a_refly_looks_for_what_it_replaced(self):
        table, specs, _ = _build()
        with_it = {i for i, s in specs.items()
                   if "supersededShared" in s["expectations"]["race"]["structure"]["player"][0]}
        self.assertEqual({MERGE, "RCI-5-refly-debris-recovery", "RCI-6-refly-recover-pressed"},
                         with_it)

    def test_the_save_between_two_race_loads_is_no_race(self):
        gate = next(p for p in _logs(_build()[1][SWITCH]) if "no-mark" in p)
        race = "[Race] Gate: race save raceId=r playerId=p_%s slot=0 scene=SPACECENTER\n" % ("1" * 32)
        good = (race + "MISSIONMARK label=sws1-a-loaded ut=1\n[Race] Gate: cleared at main menu\n"
                "[Race] Gate: not a race save reason=no-mark scene=SPACECENTER\n"
                "MISSIONMARK label=sws1-b-started ut=1\n" + race
                + "MISSIONMARK label=sws1-a-back ut=1\n")
        self.assertTrue(re.search(gate, good))
        for gone in ("cleared at main menu", "reason=no-mark"):
            self.assertFalse(re.search(gate, good.replace(gone, "x")), gone)
        self.assertFalse(re.search(gate, race + good[len(race):].replace(race, "")))


class TableRefusalTests(unittest.TestCase):

    def test_each_problem_is_named(self):
        def lane(i, **keys):
            return lambda t: t["lane"][i].update(keys)

        for fragment, change in (
                ("schema must be 1", lambda t: t.update(schema=2)),
                ("unknown key 'nope'", lane(0, nope=1)),
                ("rival needs", lambda t: t["rival"].pop("files")),
                ("an id is its own", lane(1, id=EARLIER)),
                ("an id is its own", lane(1, id="RCA-1-x")),
                ("no committed spec 'RW-0'", lane(0, **{"from": "RW-0"})),
                ("is a race lane itself", lane(0, **{"from": "RCA-1-first-orbit"})),
                ("status is required", lane(0, status="")),
                ("no host 'cs-career-mun4'", lambda t: t["host"].pop("cs-career-mun4")),
                ("held says for each row", lambda t: t["host"]["cs-career-mun4"]["held"].update(
                    ReachedSpace="Eve")),
                ("exchange names 'rw15-nope'", lane(0, exchange=[{"after": "rw15-nope"}])),
                ("in the order of the lane", lane(0, exchange=[
                    {"after": "rw15-crossed"}, {"after": "load"}])),
                ("in the order of the lane", lane(0, exchange=[])),
                ("look names 'Nope'", lane(0, look={"after": "Nope", "rec": "x"})),
                ("the earlier first", lane(0, silent=[["rw15-crossed", "rw15-f-eva"]])),
                ("at least one [[lane]]", lambda t: t.update(lane=[]))):
            with self.subTest(fragment=fragment):
                obj = copy.deepcopy(_obj())
                change(obj)
                with self.assertRaises(rc.ScheduleError) as cm:
                    ri.parse_table(obj, _sources(obj))
                self.assertIn(fragment, str(cm.exception))


if __name__ == "__main__":
    unittest.main()
