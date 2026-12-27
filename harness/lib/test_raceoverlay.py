"""`[fixture.raceOverlay]` (multiplayer T-48): the spec block, the pure splice and the
stage step. Boundary under test: only the race node and `Parsek/Race/` are added."""

import os
import shutil
import sys
import tempfile
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.dirname(HERE))

import hlib  # noqa: E402
import raceoverlay as ro  # noqa: E402
import run  # noqa: E402

COMMITTED_OVERLAYS = run.RACE_OVERLAYS_DIR

NODE = ("SCENARIO\n{\n\tname = ParsekRaceScenario\n\tscene = 7, 8, 5, 6\n\traceId = r1\n"
        "\tplayerId = p1\n\tsiteSlot = 1\n\tRACE_FACTS\n\t{\n\t\tn = 2\n\t}\n}\n")
SAVE = ("GAME\n{\n\tversion = 1.12.5\n\tpersistentTimestamp = 2026-06-12T22:09:56.1981610Z\n\tPARAMETERS\n\t{\n\t}\n"
        "\tSCENARIO\n\t{\n\t\tname = Funding\n\t\tfunds = 25000\n\t}\n"
        "\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n\t\tSCENARIO\n\t\t{\n\t\t\tname = inner\n\t\t}\n\t}\n"
        "\tFLIGHTSTATE\n\t{\n\t\tUT = 12.5\n\t}\n}\n")
FIXTURE = {"raceOverlay": {"from": "fixtures/race-overlay/duo", "slot": 1},
           "race": {"sharedFolder": "empty"}}


CORA = {"id": "p_" + "3" * 32, "name": "Cora", "look": 2}


class ValidateTests(unittest.TestCase):
    def test_absent_and_good(self):
        self.assertEqual([], ro.validate_race_overlay({}, False))
        self.assertEqual([], ro.validate_race_overlay(FIXTURE, True))
        self.assertEqual(("duo", 1), ro.declared_race_overlay(FIXTURE))
        self.assertIsNone(ro.declared_race_overlay({"race": {}}))
        self.assertIsNone(ro.declared_race_player(FIXTURE))
        joins = {"raceOverlay": dict(FIXTURE["raceOverlay"], player=CORA)}
        self.assertEqual([], ro.validate_race_overlay(joins, True))
        self.assertEqual(CORA, ro.declared_race_player(joins))

    def test_each_fault_is_named(self):
        for table, declared, word in (
                ("duo", True, "must be a table"),
                ({"from": "fixtures/race-overlay/duo", "slot": 1, "x": 1}, True, "unknown key"),
                ({"from": "fixtures/race-overlay/../saves", "slot": 1}, True, ".from"),
                ({"from": "fixtures/race-overlay/duo\n", "slot": 1}, True, ".from"),
                ({"from": "fixtures/race/duo", "slot": 1}, True, ".from"),
                ({"slot": 1}, True, ".from"),
                ({"from": "fixtures/race-overlay/duo", "slot": 4}, True, ".slot"),
                ({"from": "fixtures/race-overlay/duo", "slot": True}, True, ".slot"),
                ({"from": "fixtures/race-overlay/duo", "slot": "1"}, True, ".slot"),
                ({"from": "fixtures/race-overlay/duo"}, True, ".slot"),
                *(({"from": "fixtures/race-overlay/duo", "slot": 1, "player": bad}, True, ".player")
                  for bad in ("Cora", {"id": CORA["id"], "name": "Cora"}, dict(CORA, slot=1),
                              dict(CORA, id="p_1"), dict(CORA, name="a = b"), dict(CORA, look=4),
                              dict(CORA, look=True))),
                ({"from": "fixtures/race-overlay/duo", "slot": 1}, False, "[fixture.race]")):
            with self.subTest(table=table, declared=declared):
                errors = ro.validate_race_overlay({"raceOverlay": table}, declared)
                self.assertEqual(1, len(errors), errors)
                self.assertIn(word, errors[0])


class SpliceTests(unittest.TestCase):
    def test_the_node_goes_after_the_last_scenario_and_nothing_else_moves(self):
        node = ro.read_race_node(NODE, 1)
        for newline in ("\n", "\r\n"):
            save = SAVE.replace("\n", newline)
            out = ro.splice_race_node(save, node)
            block = newline.join("\t" + line for line in node) + newline
            self.assertEqual(1, out.count(block))
            self.assertEqual(save, out.replace(block, ""))
            self.assertLess(out.index("ParsekScenario"), out.index("ParsekRaceScenario"))
            self.assertLess(out.index("ParsekRaceScenario"), out.index("FLIGHTSTATE"))

    def test_an_indented_overlay_node_reads_the_same(self):
        indented = "\ufeff" + "".join("\t\t" + line + "\r\n" for line in NODE.splitlines())
        self.assertEqual(ro.read_race_node(NODE, 1), ro.read_race_node(indented, 1))

    def test_a_save_without_scenarios_takes_it_before_flightstate(self):
        save = "GAME\n{\n\tFLIGHTSTATE\n\t{\n\t}\n}\n"
        out = ro.splice_race_node(save, ro.read_race_node(NODE, 1))
        self.assertLess(out.index("ParsekRaceScenario"), out.index("FLIGHTSTATE"))

    def test_refusals(self):
        node = ro.read_race_node(NODE, 1)
        for call in (lambda: ro.read_race_node(NODE, 0),
                     lambda: ro.read_race_node("", 1),
                     lambda: ro.read_race_node(NODE + NODE, 1),
                     lambda: ro.read_race_node(NODE.replace("ParsekRaceScenario", "Funding"), 1),
                     lambda: ro.splice_race_node(ro.splice_race_node(SAVE, node), node),
                     lambda: ro.splice_race_node("", node),
                     lambda: ro.splice_race_node("GAME\n{\n}\n", node)):
            self.assertRaises(ro.RaceOverlayError, call)

    def test_the_token(self):
        self.assertEqual(("a = C:\\x\\rs\\0\n", 1),
                         ro.resolve_shared_folder("a = ${raceShared}\n", "C:\\x\\rs\\0"))
        self.assertEqual(("a = b\n", 0), ro.resolve_shared_folder("a = b\n", ""))
        for bad in ("", "/a{b", "/a//b", "/a\nb"):
            with self.subTest(path=bad):
                self.assertRaises(ro.RaceOverlayError, ro.resolve_shared_folder, "${raceShared}", bad)

    def test_the_token_is_the_harness_token(self):
        self.assertEqual(hlib.RACE_SHARED_TOKEN, ro.RACE_SHARED_TOKEN)


class StageTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek race overlay ")
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.instance = os.path.join(self.tmp, "instance")
        self.template = os.path.join(self.tmp, "campaign")
        self.overlays = os.path.join(self.tmp, "race-overlay")
        self._write(self.template, "persistent.sfs", SAVE)
        self._write(self.template, "Parsek/Recordings/a.prec", "row\n")
        self._write(self.overlays, "duo/slot1/race-scenario.cfg", NODE)
        self._write(self.overlays, "duo/slot1/Race/race.cfg", "raceId = r1\n")
        self._write(self.overlays, "duo/slot1/Race/local.cfg", "sharedFolderPath = ${raceShared}\nlook = 1\n")
        os.makedirs(self.instance)
        patches = (mock.patch.object(run, "RACE_OVERLAYS_DIR", self.overlays),
                   mock.patch.object(run, "RESULTS_DIR", os.path.join(self.tmp, "results")))
        for p in patches:
            p.start()
            self.addCleanup(p.stop)
        self.logger = run.HarnessLogger(os.path.join(self.tmp, "results", "h.log"))
        self.addCleanup(self.logger.close)

    def _write(self, root, rel, text):
        path = os.path.join(root, *rel.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="") as fh:
            fh.write(text)

    def _tree(self, root):
        return {rel: digest for rel, _size, digest in run._tree_rows(root)}

    def _stage(self, overlay=True, race=True):
        fixture = {"saveTemplate": self.template, "injectedRecordings": "none"}
        if race:
            fixture["race"] = {"sharedFolder": "empty"}
        if overlay:
            fixture["raceOverlay"] = dict(FIXTURE["raceOverlay"])
        ok, name, subkind = run.stage_fixture({"id": "T48", "fixture": fixture}, self.instance,
                                              run.Runtime(), self.logger)
        self.assertEqual("" if ok else "staging", subkind)
        return ok, os.path.join(self.instance, "saves", name)

    def _read(self, *parts):
        with open(os.path.join(*parts), encoding="utf-8", newline="") as fh:
            return fh.read()

    def test_the_staged_save_is_the_race_save_and_no_fixture_is_written(self):
        before = (self._tree(self.template), self._tree(self.overlays))
        for _ in range(2):  # a second attempt stages the same
            ok, save = self._stage()
            self.assertTrue(ok)
            self.assertEqual(ro.splice_race_node(SAVE, ro.read_race_node(NODE, 1)),
                             self._read(save, "persistent.sfs"))
            self.assertEqual("sharedFolderPath = %s\nlook = 1\n"
                             % os.path.abspath(os.path.join(self.instance, "rs", "0")),
                             self._read(save, "Parsek", "Race", "local.cfg"))
            self.assertEqual({"persistent.sfs", "Parsek/Recordings/a.prec", "Parsek/Race/race.cfg",
                              "Parsek/Race/local.cfg"}, set(self._tree(save)))
        self.assertEqual(before, (self._tree(self.template), self._tree(self.overlays)))

    def test_a_harvested_race_fixture_gets_the_folder_without_an_overlay(self):
        self._write(self.template, "Parsek/Race/local.cfg", "sharedFolderPath = ${raceShared}\n")
        ok, save = self._stage(overlay=False)
        self.assertTrue(ok)
        self.assertNotIn("raceShared", self._read(save, "Parsek", "Race", "local.cfg"))
        self.assertEqual(SAVE, self._read(save, "persistent.sfs"))

    def test_a_race_save_that_names_another_folder_is_refused(self):
        for line in ("sharedFolderPath = D:\\Dropbox\\Race\n", "\tsharedFolderPath=${raceshared}\n"):
            with self.subTest(line=line):
                self._write(self.template, "Parsek/Race/local.cfg", line)
                self.assertFalse(self._stage(overlay=False)[0])
        self._write(self.template, "Parsek/Race/local.cfg", "sharedFolderPath = \nlook = 1\n")
        self.assertTrue(self._stage(overlay=False)[0])

    def test_a_chained_stage_keeps_the_race_save_it_was_handed(self):
        ok, save = self._stage()
        self.assertTrue(ok)
        chained = os.path.join(self.tmp, "chain", "campaign")
        shutil.copytree(save, chained)
        self._write(chained, "Parsek/Race/local.cfg", "sharedFolderPath = ${raceShared}\n")
        self._write(chained, "Parsek/Race/race.cfg", "raceId = r1\nflown = 1\n")
        with mock.patch.object(run._CTX, "stage_from", chained):
            ok, save = self._stage()
            self.assertTrue(ok)
            self.assertIn("flown = 1", self._read(save, "Parsek", "Race", "race.cfg"))
            self.assertEqual(1, self._read(save, "persistent.sfs").count("ParsekRaceScenario"))
            self.assertNotIn("raceShared", self._read(save, "Parsek", "Race", "local.cfg"))
            for text in (SAVE, self._read(chained, "persistent.sfs").replace("siteSlot = 1", "siteSlot = 2")):
                self._write(chained, "persistent.sfs", text)
                self.assertFalse(self._stage()[0])

    def test_a_refused_load_is_told_from_one_that_changed_the_save(self):
        os.remove(os.path.join(self.template, "Parsek", "Recordings", "a.prec"))
        spec = {"fixture": {"saveTemplate": self.template, "race": {"sharedFolder": "empty"},
                            "raceOverlay": FIXTURE["raceOverlay"]}}
        step = {"harness": "raceSave", "args": {"op": "unchanged", "save": "${runSave}"}}

        def check():
            return run.run_harness_step(step, 3, "0004", self.instance, self.logger, spec=spec)

        _, save = self._stage()
        self.assertTrue(check()["met"], check())
        # Stock's Load button writes the rest of the save anew, with its own line ends.
        own = self._read(save, "persistent.sfs")
        self._write(save, "persistent.sfs", "\ufeff" + own.replace("GAME\n{\n", "GAME\n{\n\tseed = 1\n", 1)
                    .replace("\n", "\r\n"))
        self.assertTrue(check()["met"], check())
        for rel, text, named in (
                ("persistent.sfs", own.replace("siteSlot = 1", "siteSlot = 2"), "ParsekRaceScenario"),
                ("persistent.sfs", SAVE, "ParsekRaceScenario"),
                ("Parsek/Race/race.cfg", "raceId = r2\n", "Parsek/Race/race.cfg"),
                ("Parsek/Race/local.cfg", None, "Parsek/Race/local.cfg"),
                ("Parsek/Race/own/mirror.cfg", "x\n", "Parsek/Race/own/mirror.cfg"),
                ("Parsek/Recordings/b.prec", "x\n", "Parsek/Recordings/b.prec")):
            with self.subTest(rel=rel, named=named):
                _, save = self._stage()
                if text is None:
                    os.remove(os.path.join(save, *rel.split("/")))
                else:
                    self._write(save, rel, text)
                row = check()
                self.assertEqual((False, hlib.HARNESS_STEP_INVALID_SUBKIND), (row["met"], row["subkind"]))
                self.assertIn("the game changed", row["reason"])
                self.assertIn(named, row["reason"])

    def test_the_race_is_taken_out_again(self):
        """RACE-29: after the refused load the lane goes on from the same save, without its race."""
        shutil.rmtree(os.path.join(self.template, "Parsek"))
        spec = {"fixture": {"saveTemplate": self.template, "race": {"sharedFolder": "empty"},
                            "raceOverlay": FIXTURE["raceOverlay"]}}
        step = {"harness": "raceSave", "args": {"op": "single", "save": "${runSave}"}}
        _, save = self._stage()
        self._write(save, "persistent.sfs", "\ufeff" + self._read(save, "persistent.sfs"))
        row = run.run_harness_step(step, 3, "0004", self.instance, self.logger, spec=spec)
        self.assertTrue(row["met"], row)
        # Another timestamp, or KSPCommunityFixes loads the race save from memory.
        self._write(self.template, "persistent.sfs", SAVE.replace("56.1981610Z", "56.1981611Z"))
        self.assertEqual(self._tree(self.template), self._tree(save))
        again = run.run_harness_step(step, 3, "0004", self.instance, self.logger, spec=spec)
        self.assertFalse(again["met"])

    def test_the_timestamp_is_another_one_in_every_committed_save(self):
        saves = os.path.join(run.FIXTURES_DIR, "saves")
        for name in sorted(os.listdir(saves)):
            path = os.path.join(saves, name, "persistent.sfs")
            if not os.path.isfile(path):
                continue
            with open(path, "rb") as fh:
                text = fh.read(4096).decode("utf-8", "ignore")
            if "persistentTimestamp" in text:
                old, new = text.splitlines(), ro.with_other_timestamp(text).splitlines()
                changed = [(a, b) for a, b in zip(old, new) if a != b]
                self.assertEqual((len(old), 1), (len(new), len(changed)), name)
                self.assertIn("persistentTimestamp = ", changed[0][1])
        self.assertEqual("GAME\n{\n}\n", ro.with_other_timestamp("GAME\n{\n}\n"))

    def _stage_committed(self, player=None, slot=0, **race):
        """A lane of the committed campaign: its overlay and its start folder."""
        fixture = {"saveTemplate": self.template, "injectedRecordings": "none",
                   "race": {"sharedFolder": "fixtures/race/campaign-start", **race},
                   "raceOverlay": {"from": "fixtures/race-overlay/cs-career", "slot": slot}}
        if player:
            fixture["raceOverlay"]["player"] = player
        with mock.patch.object(run, "RACE_OVERLAYS_DIR", COMMITTED_OVERLAYS):
            ok = run.stage_fixture({"id": "T48", "fixture": fixture}, self.instance, run.Runtime(),
                                   self.logger)[0]
        return ok, os.path.join(self.instance, "saves", "campaign", "Parsek", "Race"), \
            os.path.join(self.instance, "rs", "0")

    def test_a_player_with_no_folder_joins_the_race_of_the_first_seat(self):
        ok, race, shared = self._stage_committed(CORA, slot=1)
        self.assertTrue(ok)
        node = self._read(os.path.dirname(os.path.dirname(race)), "persistent.sfs")
        for line in ("playerId = " + CORA["id"], "siteSlot = 1",
                     "raceId = race_0123456789abcdef0123456789abcdef"):
            self.assertIn("\t\t" + line + "\n", node)
        local = self._read(race, "local.cfg").splitlines()
        self.assertEqual(["displayName = Cora", "look = 2"], local[1:3])
        joined = self._read(race, "own", "player.cfg")
        self.assertEqual(joined, self._read(shared, "players", CORA["id"], "player.cfg"))
        lines = joined.splitlines()
        for line in ("playerId = " + CORA["id"], "displayName = Cora", "look = 2", "siteSlot = 1",
                     "kind = HUMAN"):
            self.assertIn(line, lines)
        self.assertEqual(3, len(os.listdir(os.path.join(shared, "players"))))
        # Nothing of the first seat's player is left in the save.
        for text in [node] + [self._read(race, *rel.split("/")) for rel in self._tree(race)]:
            self.assertNotIn("p_1111", text)
            self.assertNotIn("Ana", text)
        # A seat that has a folder, and a player who is in the race already.
        self.assertFalse(self._stage_committed(CORA, slot=2)[0])
        self.assertFalse(self._stage_committed(dict(CORA, id="p_" + "2" * 32), slot=1)[0])

    def test_the_end_date_stands_in_the_folder_and_in_the_save(self):
        ok, race, shared = self._stage_committed(endDate="2099-12-31T00:00:00Z")
        self.assertTrue(ok)
        before = self._read(COMMITTED_OVERLAYS, "cs-career", "slot0", "Race", "race.cfg").splitlines()
        for folder in (race, shared):
            lines = self._read(folder, "race.cfg").splitlines()
            at = lines.index("endRealTime = 2099-12-31T00:00:00Z")
            self.assertTrue(lines[at - 1].startswith("alternateSites = "))
            self.assertEqual(before, lines[:at] + lines[at + 1:])
        # "now" is the staging, and a date that is past stays: every lane after has the same one.
        for had, now, want in (("2099-12-31T00:00:00Z", "2026-12-26T20:00:00Z", "2026-12-26T20:00:00Z"),
                               ("2026-12-26T19:00:00Z", "2026-12-26T20:00:00Z", "2026-12-26T19:00:00Z")):
            handed = os.path.join(self.tmp, "handed")
            shutil.rmtree(handed, ignore_errors=True)
            shutil.copytree(shared, handed)
            text = self._read(handed, "race.cfg")
            self._write(handed, "race.cfg", ro.with_end_date(text, had))
            self.assertEqual(had, ro.end_date(self._read(handed, "race.cfg")))
            with mock.patch.object(run._CTX, "race_from", handed), \
                    mock.patch.object(run, "utcnow_iso", return_value=now):
                ok, race, folder = self._stage_committed(endDate="now", sharedFolder="handover")
            self.assertTrue(ok)
            for path in (race, folder):
                self.assertEqual(want, ro.end_date(self._read(path, "race.cfg")))
        # "now+<seconds>": the end is still ahead when the lane begins.
        before = run.utcnow_iso(300)
        ok, race, shared = self._stage_committed(endDate="now+300")
        self.assertTrue(ok)
        end = ro.end_date(self._read(race, "race.cfg"))
        self.assertEqual(end, ro.end_date(self._read(shared, "race.cfg")))
        self.assertTrue(before <= end <= run.utcnow_iso(300), end)
        self.assertIsNone(ro.end_date("noEnd = 1\n"))
        self.assertRaises(ro.RaceOverlayError, ro.with_end_date, "raceId = r\n", "x")

    def test_the_end_date_is_validated(self):
        def errors(**race):
            return hlib.validate_race_fixture({"race": race})

        for end in ("now", "now+300", "2099-12-31T00:00:00Z"):
            self.assertEqual([], errors(sharedFolder="handover", endDate=end))
        for end in ("later", "now+", "now+5", "now-300", "now+10000", "2099-12-31", "2099-12-31T00:00:00", 5, None):
            self.assertEqual(1, len(errors(sharedFolder="handover", endDate=end)), end)
        for folder in ("empty", "pair", "pair-synced"):
            self.assertEqual(1, len(errors(sharedFolder=folder, endDate="now")), folder)

    def test_a_plain_lane_is_untouched(self):
        for race in (False, True):
            ok, save = self._stage(overlay=False, race=race)
            self.assertTrue(ok)
            self.assertEqual(self._tree(self.template), self._tree(save))

    def test_faults_stop_the_run_before_the_game(self):
        slot = os.path.join(self.overlays, "duo", "slot1")

        def template_race():
            self._write(self.template, "Parsek/Race/race.cfg", "x\n")

        def no_token():
            self._write(slot, "Race/local.cfg", "sharedFolderPath = C:/mine\n")

        def bad_node():
            self._write(slot, "race-scenario.cfg", NODE.replace("siteSlot = 1", "siteSlot = 0"))

        def no_local():
            os.remove(os.path.join(slot, "Race", "local.cfg"))

        def no_slot():
            shutil.rmtree(slot)

        for fault in (template_race, no_token, bad_node, no_local, no_slot):
            with self.subTest(fault=fault.__name__):
                self.setUp()
                slot = os.path.join(self.overlays, "duo", "slot1")
                fault()
                self.assertFalse(self._stage()[0])

    @unittest.skipIf(os.name == "nt", "symlink creation needs privileges on Windows")
    def test_an_overlay_with_a_link_is_refused(self):
        os.symlink(self.template, os.path.join(self.overlays, "duo", "slot1", "Race", "link"))
        self.assertFalse(self._stage()[0])


class CommittedCorpusTests(unittest.TestCase):
    def test_validate_spec_reads_the_block_and_every_committed_overlay_exists(self):
        spec = {"id": "X", "fixture": {"raceOverlay": {"from": "x", "slot": 9}}}
        errors = hlib.validate_spec(spec, {}).errors
        self.assertEqual(3, len([e for e in errors if e.startswith("fixture.raceOverlay")]), errors)
        for committed in run.load_all_specs():
            declared = ro.declared_race_overlay(committed.get("fixture"))
            if declared is not None:
                with self.subTest(spec=committed.get("id")):
                    node, files = run._overlay_seat(committed)
                    self.assertIn("\tsiteSlot = %d" % declared[1], node)
                    self.assertEqual(1, ro.resolve_shared_folder(
                        files[ro.RACE_LOCAL_FILE].decode("utf-8"), "D:/x/rs/0")[1])


if __name__ == "__main__":
    unittest.main()
