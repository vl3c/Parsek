"""HARNESS-RESULTS-TRIM: which bulky files of old flights go, and that nothing else does.

Every cell works in a temp dir; none reads the real umbrella, archive or results.
"""

import contextlib
import gzip
import io
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time
import unittest
from datetime import datetime, timezone
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(HERE)
for _p in (HARNESS_ROOT, HERE, os.path.join(HARNESS_ROOT, "tools")):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import hlib  # noqa: E402
import partparity as pp  # noqa: E402
import resultstrim as rt  # noqa: E402
import run  # noqa: E402
import trim_results as tr  # noqa: E402
from test_results_archive import _MemLogger  # noqa: E402

NOW = datetime(2026, 12, 27, 12, 0, tzinfo=timezone.utc).timestamp()
OLD = "2026-12-20_1015_B11-mun-orbit"
OLD_FAIL = "2026-12-20_1030_B12-duna-orbit"
OLD_PP = "2026-12-20_1045_PP-1-part-parity-stock"
NEW = "2026-12-26_2359_B11-mun-orbit"


def _facts(run_id=OLD, newest=NOW - 7 * 86400, archived=True, verdict="PASS", keep=False):
    return rt.RunFacts(run_id, newest, archived, verdict, keep)


class DecideTests(unittest.TestCase):
    def test_old_archived_uncited_pass_goes(self):
        self.assertEqual(rt.decide_run(_facts(), (), NOW), rt.REASON_OK)

    def test_each_condition_alone_keeps_the_run(self):
        for facts, cited, want in (
                (_facts(run_id=NEW), (), rt.REASON_RECENT),
                (_facts(newest=NOW - 3600), (), rt.REASON_RECENT),
                (_facts(archived=False, verdict=None, newest=0, run_id="2026-11-01_1000_X-1"),
                 (), rt.REASON_NOT_ARCHIVED),
                (_facts(verdict="PARSEK-FAIL"), (), rt.REASON_RECENT),
                (_facts(verdict=None), (), rt.REASON_RECENT),
                (_facts(keep=True), (), rt.REASON_MARKED),
                (_facts(), {"2026-12-20_1015"}, rt.REASON_CITED),
                (_facts(run_id="not-a-run"), (), rt.REASON_NOT_ARCHIVED),
                (_facts(run_id="2026-99-99_9999_X-1"), (), rt.REASON_NOT_ARCHIVED)):
            with self.subTest(facts=facts):
                self.assertEqual(rt.decide_run(facts, cited, NOW), want)

    def test_a_failed_flight_goes_after_its_longer_window(self):
        facts = _facts(run_id="2026-12-01_1015_B-1", newest=NOW - 20 * 86400,
                       verdict="PARSEK-FAIL")
        self.assertEqual(rt.decide_run(facts, (), NOW), rt.REASON_OK)

    def test_citation_forms(self):
        self.assertEqual(
            rt.citation_stamps("`2026-12-20_1015_B11-mun-orbit`, 2026-12-20_1016, "
                               "2026-12-20 10:17, 2026-12-20T10:18:00Z and 2026-12-20"),
            {"2026-12-20_1015", "2026-12-20_1016", "2026-12-20_1017", "2026-12-20_1018"})

    def test_bulky_dir_names(self):
        self.assertEqual(rt.split_bulky_dir(OLD + "_save"), (OLD, "save"))
        self.assertEqual(rt.split_bulky_dir(OLD + "_a2_save-b"), (OLD + "_a2", "save"))
        self.assertEqual(rt.split_bulky_dir(OLD + "_shots"), (OLD, "shots"))
        self.assertEqual(rt.split_bulky_dir(OLD + "_run2_a2_save"), (OLD + "_run2_a2", "save"))
        self.assertEqual(rt.split_bulky_dir(OLD_PP + "_partparity"), (OLD_PP, "partparity"))
        for name in (OLD, OLD + ".json", OLD + "_race", OLD + "_save.harness-tmp", "parallel",
                     "tier-runs", "my_save"):
            self.assertIsNone(rt.split_bulky_dir(name), name)

    def test_shots_files(self):
        names = ["a.PNG", "b.jpg", "KSP.log", "w.gui.json"]
        self.assertEqual(rt.select_shots_files(OLD, names, True), ["KSP.log", "a.PNG", "b.jpg"])
        self.assertEqual(rt.select_shots_files(OLD, names, False), ["a.PNG", "b.jpg"])
        self.assertEqual(rt.select_shots_files(OLD_PP, names, True), ["KSP.log"])

    def test_switch_and_interval(self):
        self.assertTrue(rt.switch_is_on(" On\n"))
        for text in (None, "", "off", "one", "on off"):
            self.assertFalse(rt.switch_is_on(text), text)
        self.assertTrue(rt.auto_due(None, NOW))
        self.assertFalse(rt.auto_due(NOW - 3600, NOW))
        self.assertTrue(rt.auto_due(NOW - 13 * 3600, NOW))
        self.assertTrue(rt.auto_due(NOW + 3600, NOW))


def _case(cid, part, verdict="pass", reasons=()):
    return {"caseId": cid, "part": part, "verdict": verdict, "reasons": list(reasons)}


class _Cites:
    """``tr.Citations`` with canned answers."""

    def __init__(self, stamps=(), saves=("mun-recorded",)):
        self._stamps, self._saves = set(stamps), set(saves)

    def __call__(self):
        return self._stamps

    def saves(self):
        return self._saves


STAGED = "[Harness][Info][Stage] stage save=x template=%s inject=none craft=0\n"


class _Box(unittest.TestCase):
    """A temp umbrella with one results dir and an archive."""

    def setUp(self):
        self.box = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.box, True)
        self.results = os.path.join(self.box, "wt", "harness", "results")
        self.archive = os.path.join(self.box, *hlib.RESULTS_ARCHIVE_RELPATH)
        os.makedirs(self.results)
        self.specs = os.path.join(self.box, "wt", "harness", "scenarios")
        self._run(OLD, "PASS")
        self._run(OLD_FAIL, "PARSEK-FAIL")
        self._run(NEW, "PASS", when=NOW - 3600)

    def _write(self, path, data=b"x", when=NOW - 7 * 86400):
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as fh:
            fh.write(data)
        os.utime(path, (when, when))

    def _run(self, rid, verdict, when=NOW - 7 * 86400):
        r = self.results
        self._write(os.path.join(r, rid + ".json"), b"{}", when)
        self._write(os.path.join(r, rid + "_save", "Parsek", "Recordings", "a.prec"), b"abc", when)
        self._write(os.path.join(r, rid + "_shots", "one.png"), b"abcd", when)
        self._write(os.path.join(r, rid + "_shots", "KSP.log"), b"log text", when)
        self._write(os.path.join(r, rid + "_shots", "w.gui.json"), b"{}", when)
        a = os.path.join(self.archive, rid)
        self._write(os.path.join(a, rid + ".json"),
                    json.dumps({"runId": rid, "verdict": verdict}).encode())
        self._log(rid, STAGED % "fixtures/saves/mun-recorded")
        self._write(os.path.join(a, "KSP.log.gz"), b"gz")
        self._write(os.path.join(a, "manifest.json"), json.dumps(
            {"files": [{"name": "KSP.log.gz", "bytes": 2, "sourceBytes": 8}]}).encode())
        self._age_dirs()

    def _log(self, rid, text):
        self._write(os.path.join(self.archive, rid, "2026-12-20_101500_harness.log.gz"),
                    gzip.compress(text.encode()))

    def _age_dirs(self):
        for d, _s, fs in os.walk(self.results, topdown=False):
            newest = max([os.path.getmtime(os.path.join(d, f)) for f in fs] or [NOW - 7 * 86400])
            os.utime(d, (newest, newest))

    def _tree(self):
        return sorted(os.path.relpath(os.path.join(d, f), self.results).replace(os.sep, "/")
                      for d, _s, fs in os.walk(self.results) for f in fs)

    def _switch(self, text):
        self._write(os.path.join(self.box, *rt.SWITCH_RELPATH), text.encode())

    def _plan(self, cited=()):
        return tr.build_plan(self.results, self.box, _Cites(cited), NOW)


class PlanAndDeleteTests(_Box):
    def test_plan_reads_only_and_apply_removes_exactly_the_plan(self):
        before = self._tree()
        plan = self._plan()
        self.assertEqual(self._tree(), before)
        self.assertEqual({i.run_id for i in plan.items}, {OLD})
        self.assertEqual(tr.apply_plan(plan, NOW), (3, 3 + 4 + 8, 0))
        gone = set(before) - set(self._tree())
        self.assertEqual(gone, {OLD + "_save/Parsek/Recordings/a.prec", OLD + "_shots/one.png",
                                OLD + "_shots/KSP.log"})
        with open(os.path.join(self.results, tr.LOG_FILE), encoding="utf-8") as fh:
            self.assertEqual(json.loads(fh.read())["runId"], OLD)

    def test_a_cited_run_stays(self):
        self.assertEqual(self._plan({rt.run_stamp(OLD)}).items, [])

    def test_a_log_the_archive_does_not_hold_whole_stays(self):
        self._write(os.path.join(self.results, OLD + "_shots", "KSP.log"), b"longer log text")
        self._age_dirs()
        self.assertNotIn("KSP.log", [os.path.basename(i.path) for i in self._plan().items])

    def test_citations_are_not_read_when_every_run_is_recent(self):
        class Boom:
            def __call__(self):
                raise AssertionError("read")
            saves = __call__
        shutil.rmtree(os.path.join(self.archive, OLD))
        self.assertEqual(tr.build_plan(self.results, self.box, Boom(), NOW).items, [])

    def test_an_item_written_after_the_plan_stays(self):
        plan = self._plan()
        path = os.path.join(self.results, OLD + "_shots", "one.png")
        self._write(path, b"abcd", NOW)
        save = os.path.join(self.results, OLD + "_save", "new.txt")
        self._write(save, b"", NOW)
        self.assertEqual(tr.apply_plan(plan, NOW)[2], 2)
        self.assertTrue(os.path.isfile(path) and os.path.isfile(save))

    def test_an_item_outside_the_results_dir_is_refused(self):
        other = os.path.join(self.box, "saves", "mine")
        self._write(os.path.join(other, "persistent.sfs"))
        plan = tr.Plan(self.results, self.box, [tr.Item(OLD, other, 1, True)])
        self.assertEqual(tr.apply_plan(plan, NOW), (0, 0, 1))
        self.assertTrue(os.path.isdir(other))

    def _link(self, link, target):
        if os.name != "nt":
            os.symlink(target, link)
        elif subprocess.run(["cmd", "/c", "mklink", "/J", link, target],
                            capture_output=True).returncode:
            self.skipTest("no junction")

    def test_a_results_dir_behind_a_link_or_outside_the_umbrella_is_refused(self):
        away = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, away, True)
        plan = self._plan()
        real = os.path.join(away, "harness", "results")
        shutil.copytree(self.results, real)
        moved = self.results + "-moved"
        os.rename(self.results, moved)
        self._link(self.results, real)
        self.addCleanup(lambda: os.path.lexists(self.results) and (
            os.rmdir if os.name == "nt" else os.unlink)(self.results))
        count = sum(len(fs) for _d, _s, fs in os.walk(away))
        for path in (self.results, real, moved):
            with self.subTest(path=path), self.assertRaises(ValueError):
                tr.build_plan(path, self.box, _Cites(), NOW)
        self.assertEqual(tr.apply_plan(plan, NOW), (0, 0, len(plan.items)))
        self._switch("on")
        log = _MemLogger()
        self.assertIsNone(tr.auto_trim(self.results, self.box, log, now=NOW))
        self.assertTrue(any("refused" in l for l in log.lines), log.lines)
        self.assertEqual(sum(len(fs) for _d, _s, fs in os.walk(away)), count)

    def test_a_link_inside_the_umbrella_is_refused_too(self):
        self._link(os.path.join(self.box, "wt2"), os.path.join(self.box, "wt"))
        self.addCleanup(os.rmdir if os.name == "nt" else os.unlink, os.path.join(self.box, "wt2"))
        path = os.path.join(self.box, "wt2", "harness", "results")
        self.assertEqual(tr.results_dir_problem(path, self.box), "reached through a link")
        self.assertIsNone(tr.results_dir_problem(self.results, self.box))

    def test_a_link_inside_a_save_is_removed_not_followed(self):
        other = os.path.join(self.box, "saves", "mine")
        self._write(os.path.join(other, "persistent.sfs"))
        link = os.path.join(self.results, OLD + "_save", "lnk")
        self._link(link, other)
        later = time.time() + 30 * 86400
        tr.apply_plan(tr.build_plan(self.results, self.box, _Cites(), later), later)
        self.assertFalse(os.path.exists(os.path.join(self.results, OLD + "_save")))
        self.assertTrue(os.path.isfile(os.path.join(other, "persistent.sfs")))

    def test_a_flight_on_a_save_that_is_not_committed_stays(self):
        good = STAGED % "fixtures/saves/mun-recorded"
        for name, log in (("local", STAGED % "fixtures/local-saves/mine"),
                          ("uncommitted", STAGED % "fixtures/saves/PRIVATE-mine"),
                          ("elsewhere", STAGED % "C:/saves/mun-recorded"),
                          ("second save", good + good.replace("stage save", "stage second save")
                           .replace("fixtures/saves", "fixtures/local-saves")),
                          ("no template", STAGED % ""), ("no stage line", "text\n")):
            with self.subTest(name):
                self._log(OLD, log)
                plan = self._plan()
                self.assertEqual((plan.items, rt.REASON_PRIVATE in plan.kept), ([], True))
        os.remove(os.path.join(self.archive, OLD, "2026-12-20_101500_harness.log.gz"))
        self.assertEqual(self._plan().items, [])
        self._log(OLD, good + good.replace("stage save", "stage second save"))
        self.assertEqual(len(self._plan().items), 3)
        self._write(os.path.join(self.specs, OLD[16:] + ".toml"), b'x = "fixtures/local-saves/m"')
        self.assertEqual(self._plan().items, [])

    def test_a_linked_save_dir_is_never_followed(self):
        other = os.path.join(self.box, "saves", "mine")
        self._write(os.path.join(other, "persistent.sfs"))
        link = os.path.join(self.results, OLD + "_a2_save")
        if os.name == "nt":
            if subprocess.run(["cmd", "/c", "mklink", "/J", link, other],
                              capture_output=True).returncode:
                self.skipTest("no junction")
        else:
            os.symlink(other, link)
        self.assertNotIn(link, [i.path for i in self._plan().items])

    def _part_pictures(self, other_run, other_doc):
        """What goes of an old all-green sweep of parts A and B beside another sweep."""
        green = {"cases": [_case("a--1", "A"), _case("b--1", "B")]}
        for rid, doc in ((OLD_PP, green), (other_run, other_doc)):
            d = os.path.join(self.results, rid + "_partparity", "pp1")
            if doc is not None:
                self._write(os.path.join(d, pp.VERDICTS_FILE), json.dumps(doc).encode())
            self._write(os.path.join(d, "a--1.png"))
            self._write(os.path.join(d, "b--1.png"))
        self._write(os.path.join(self.archive, OLD_PP, OLD_PP + ".json"),
                    json.dumps({"runId": OLD_PP, "verdict": "PASS"}).encode())
        self._log(OLD_PP, STAGED % "fixtures/saves/mun-recorded")
        self._age_dirs()
        return [os.path.basename(i.path) for i in self._plan().items if "_partparity" in i.path]

    def test_red_part_in_another_sweep_keeps_the_pictures(self):
        red = {"cases": [_case("a--1", "A", "fail"), _case("b--1", "B")]}
        for rid, doc in (("2026-12-26_1045_PP-1-part-parity-stock", red),
                         (OLD_PP + "_run2", red), ("odd name", red),
                         (OLD_PP + "_a2", dict(red, invalidSubkind="parity-controls"))):
            with self.subTest(rid=rid):
                self.assertEqual(self._part_pictures(rid, doc), ["b--1.png"])
                shutil.rmtree(os.path.join(self.results, rid + "_partparity"))

    def test_a_thinned_sweep_is_marked_for_the_viewer(self):
        self._part_pictures("odd name", {"cases": [_case("a--1", "A", "fail")]})
        plan = self._plan()
        plan.items = [i for i in plan.items if "_partparity" in i.path]
        self.assertEqual(tr.apply_plan(plan, NOW)[0], 1)
        d = os.path.join(self.results, OLD_PP + "_partparity", "pp1")
        self.assertEqual(sorted(os.listdir(d)),
                         sorted(["a--1.png", pp.THINNED_MARKER, pp.VERDICTS_FILE]))

    def test_a_sweep_without_readable_verdicts_keeps_every_part_picture(self):
        self.assertEqual(self._part_pictures(OLD_PP + "_a2", None), [])


class SourcesTests(unittest.TestCase):
    def test_notes_of_every_worktree_and_the_committed_saves_are_read(self):
        box = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, box, True)
        a, b = os.path.join(box, "a"), os.path.join(box, "b")

        def git(cwd, *args):
            subprocess.run(["git", "-c", "user.name=t", "-c", "user.email=t@t", "-C", cwd, *args],
                           check=True, capture_output=True)

        def write(root, rel, text):
            path = os.path.join(root, *rel.split("/"))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "w", encoding="utf-8") as fh:
                fh.write(text)
        os.makedirs(a)
        git(a, "init", "-q")
        write(a, "docs/one.md", "2026-12-01_0101_X-1")
        write(a, "harness/fixtures/saves/kept/persistent.sfs", "x")
        git(a, "add", "-A")
        git(a, "commit", "-qm", "x")
        git(a, "update-ref", "refs/remotes/origin/main", "HEAD")
        git(a, "worktree", "add", "-q", "-b", "other", b)
        write(b, "docs/new note.md", "2026-12-01_0202")
        write(b, "docs/one.md", "2026-12-01_0303")
        write(b, "harness/fixtures/saves/mine/persistent.sfs", "x")
        write(box, "docs/handoff/s.md", "2026-12-01 04:04")
        self.assertEqual(tr.collect_citations(a, box),
                         {"2026-12-01_0%d0%d" % (n, n) for n in (1, 2, 3, 4)})
        self.assertEqual(tr.committed_saves(b), {"kept"})


class AutoTests(_Box):
    def _auto(self, cites=None):
        log = _MemLogger()
        with mock.patch.object(tr, "collect_citations",
                               cites or (lambda *_a: set())), \
                mock.patch.object(tr, "committed_saves", lambda *_a: {"mun-recorded"}):
            return tr.auto_trim(self.results, self.box, log, now=NOW), log.lines

    def test_off_without_the_switch_file(self):
        before = self._tree()
        for text in (None, "off", ""):
            if text is not None:
                self._switch(text)
            self.assertIsNone(self._auto()[0])
        self.assertEqual(self._tree(), before)

    def test_on_trims_once_per_interval(self):
        self._switch("on\n")
        self.assertEqual(self._auto()[0], (3, 15, 0))
        self.assertIsNone(self._auto()[0])

    def test_unreadable_citations_delete_nothing(self):
        def boom(*_a):
            raise tr.CitationError("git")
        self._switch("on")
        before = self._tree()
        result, lines = self._auto(boom)
        self.assertIsNone(result)
        self.assertTrue(any("[Warn][Trim]" in l for l in lines), lines)
        self.assertEqual([t for t in self._tree() if t != tr.LAST_FILE], before)

    def test_run_py_calls_it_and_never_in_a_slot_child(self):
        self._switch("on")
        calls = []
        with mock.patch.object(run, "RESULTS_DIR", self.results), \
                mock.patch.object(tr.time, "time", lambda: NOW):
            log = _MemLogger()
            with mock.patch.object(run, "_CTX", mock.Mock(slot_mode=True)):
                run._trim_old_results(self.box, log)
            self.assertEqual(log.lines, calls)
            shutil.rmtree(os.path.join(self.archive, OLD))
            with mock.patch.object(run, "_CTX", mock.Mock(slot_mode=False)):
                run._trim_old_results(self.box, log)
            self.assertTrue(any("items=0" in l for l in log.lines), log.lines)


class CountBudgetTests(_Box):
    """run.py's passes that bound ``_save`` and ``_shots`` by count keep a cited flight."""

    def setUp(self):
        super().setUp()
        shutil.rmtree(self.results)
        os.makedirs(self.results)
        self.log = _MemLogger()
        for patch in (mock.patch.object(run, "RESULTS_DIR", self.results),
                      mock.patch.object(run, "_CTX",
                                        mock.Mock(slot_mode=False, umbrella_root=self.box)),
                      mock.patch.object(run, "_citations_cache", None),
                      mock.patch.object(run.hlib, "ARTIFACT_SHOTS_KEEP_DIRS", 1),
                      mock.patch.object(run.hlib, "SAVE_SNAPSHOT_KEEP_PER_SCENARIO", 1)):
            patch.start()
            self.addCleanup(patch.stop)
        # Four flights of one lane, oldest first; each pass keeps the newest by its budget.
        self.runs = ["2026-12-0%d_1000_L-1-lane" % d for d in (1, 2, 3, 4)]
        for i, rid in enumerate(self.runs):
            self._write(os.path.join(self.results, rid + ".json"), b'{"scenarioId": "L-1-lane"}')
            for kind in ("_save", "_shots"):
                path = os.path.join(self.results, rid + kind)
                self._write(os.path.join(path, "persistent.sfs"))
                os.utime(path, (1000 + i, 1000 + i))

    def _sweep(self, citations):
        """The runs left per kind after both passes; ``citations`` stands for the documents."""
        module = mock.Mock()
        module.collect_citations.side_effect = citations
        with mock.patch.object(run, "_load_trim_results_module", lambda: module):
            run._prune_shots_dirs("", self.log)
            run._prune_save_snapshot_dirs("", self.log)
        names = os.listdir(self.results)
        return [[r for r in self.runs if r + kind in names] for kind in ("_shots", "_save")], module

    def test_cited_and_marked_flights_stay_past_the_budget_and_the_others_go(self):
        self._write(os.path.join(self.results, self.runs[1] + rt.KEEP_MARKER_SUFFIX))
        left, module = self._sweep(lambda *_a: {"2026-12-01_1000"})
        self.assertEqual([[self.runs[0], self.runs[1], self.runs[3]]] * 2, left)
        # One reading of the documents serves both passes.
        module.collect_citations.assert_called_once_with(run.WORKTREE_ROOT, self.box)

    def test_nothing_cited_goes_by_the_budget_as_before(self):
        self.assertEqual([[self.runs[3]]] * 2, self._sweep(lambda *_a: set())[0])

    def test_unreadable_documents_keep_every_flight(self):
        left, module = self._sweep(tr.CitationError("git grep: exit 128"))
        self.assertEqual([self.runs] * 2, left)
        self.assertEqual(1, module.collect_citations.call_count)
        self.assertTrue(any("could not be read" in l for l in self.log.lines), self.log.lines)

    def test_the_documents_are_not_read_within_the_budget(self):
        with mock.patch.object(run.hlib, "ARTIFACT_SHOTS_KEEP_DIRS", 4), \
                mock.patch.object(run.hlib, "SAVE_SNAPSHOT_KEEP_PER_SCENARIO", 4):
            left, module = self._sweep(AssertionError("read"))
        self.assertEqual([self.runs] * 2, left)
        module.collect_citations.assert_not_called()

    def test_the_documents_are_read_again_after_a_while(self):
        self._sweep(lambda *_a: {"2026-12-01_1000", "2026-12-02_1000"})
        with mock.patch.object(run, "CITATIONS_MAX_AGE_SECONDS", 0.0):
            left, _module = self._sweep(lambda *_a: {"2026-12-02_1000"})
        self.assertEqual([[self.runs[1], self.runs[3]]] * 2, left)


class CommandLineTests(_Box):
    def _main(self, *args, answer=""):
        out = io.StringIO()
        with mock.patch.object(tr, "collect_citations", lambda *_a: set()), \
                mock.patch.object(tr, "committed_saves", lambda *_a: {"mun-recorded"}), \
                mock.patch.object(tr.time, "time", lambda: NOW), \
                mock.patch("builtins.input", lambda *_a: answer), \
                contextlib.redirect_stdout(out):
            code = tr.main(["--umbrella-root", self.box, "--from", self.results, *args])
        return code, out.getvalue()

    def test_lists_by_default_and_deletes_only_after_yes(self):
        before = self._tree()
        self.assertIn("nothing deleted", self._main()[1])
        self.assertIn("nothing deleted", self._main("--delete", answer="y")[1])
        self.assertEqual(self._tree(), before)
        self.assertEqual(self._main("--delete", answer="yes")[0], 0)
        self.assertLess(len(self._tree()), len(before))

    def test_the_window_cannot_be_shortened(self):
        with self.assertRaises(SystemExit), contextlib.redirect_stderr(io.StringIO()):
            self._main("--days", "1")
        with self.assertRaises(SystemExit), contextlib.redirect_stderr(io.StringIO()):
            self._main("--days", "nan")


class CitationSourceTests(unittest.TestCase):
    def test_git_and_umbrella_text_and_a_missing_main(self):
        box = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, box, True)
        wt = os.path.join(box, "wt")

        def git(*a):
            subprocess.run(["git", "-C", wt, "-c", "user.name=t", "-c", "user.email=t@t", *a],
                           check=True, capture_output=True)

        def put(rel, text, root=wt):
            path = os.path.join(root, *rel.split("/"))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "w", encoding="utf-8") as fh:
                fh.write(text)

        put("docs/a.md", "run `2026-12-20_1015_B11`")
        put("harness/coverage/duration.json", "2026-12-20_1111_X-1")
        git("init", "-q")
        git("add", ".")
        git("commit", "-qm", "x")
        with self.assertRaises(tr.CitationError):
            tr.collect_citations(wt, box)
        git("update-ref", "refs/remotes/origin/main", "HEAD")
        put("docs/new.md", "2026-12-20 10:16")
        put("docs/handoff/s.md", "2026-12-20_1017", box)
        put("logs/flights/2026-12-20_1018_X/r.txt", "", box)
        self.assertEqual(tr.collect_citations(wt, box), {
            "2026-12-20_1015", "2026-12-20_1016", "2026-12-20_1017", "2026-12-20_1018"})


if __name__ == "__main__":
    unittest.main()
