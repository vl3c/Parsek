"""What a flight on an operator-local fixture keeps on the disk.

Cells over ``slimrun`` (the comparison with the template, the manifest, the rebuild, the
logs), over ``scripts/collect-logs.py`` with the switches a slim run passes, and fake-KSP
runs through the production loops, each beside the same run with PARSEK_HARNESS_KEEP_FULL.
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
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(HERE)
TOOLS_DIR = os.path.join(HARNESS_ROOT, "tools")
for _p in (HARNESS_ROOT, HERE, TOOLS_DIR):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import hlib  # noqa: E402
import run  # noqa: E402
import slimrun  # noqa: E402
import archive_results  # noqa: E402
import contact_sheet  # noqa: E402
import flight_efficiency  # noqa: E402
import gui_mirror  # noqa: E402
import ledger_audit  # noqa: E402
import rebuild_local_save  # noqa: E402
import test_run_smoke as smoke  # noqa: E402

LOCAL = "fixtures/local-saves/career"
COLLECT_LOGS = os.path.join(run.SCRIPTS_DIR, "collect-logs.py")


def _write(root, files):
    for rel, data in files.items():
        path = os.path.join(root, *rel.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as fh:
            fh.write(data)


def _tree(root):
    """{relative path: bytes} of a folder, folders without a file as None."""
    out = {}
    for folder, dirs, names in os.walk(root):
        rel = os.path.relpath(folder, root).replace("\\", "/")
        for name in names:
            with open(os.path.join(folder, name), "rb") as fh:
                out[name if rel == "." else rel + "/" + name] = fh.read()
        if not dirs and not names:
            out[rel] = None
    return out


TEMPLATE = {
    "persistent.sfs": b"GAME { }\n",
    "persistent.loadmeta": b"meta",
    "quicksave.sfs": b"GAME old\n",
    "Parsek/Recordings/a.prec": b"A" * 100,
    "Parsek/Recordings/b.prec": b"B" * 100,
    "Parsek/Recordings/moved.prec": b"M" * 100,
    "Ships/VAB/x.craft": b"craft",
}


class AppliesTests(unittest.TestCase):
    def test_only_a_local_fixture_and_not_with_the_switch(self):
        local = {"fixture": {"saveTemplate": LOCAL}}
        self.assertTrue(slimrun.applies(local, {}))
        self.assertTrue(slimrun.applies(local, {slimrun.KEEP_FULL_ENV: "0"}))
        for value in ("1", "yes", " true "):
            self.assertFalse(slimrun.applies(local, {slimrun.KEEP_FULL_ENV: value}))
        for other in ({"fixture": {"saveTemplate": "fixtures/saves/fresh-career"}},
                      {"fixture": {}}, {}, None):
            self.assertFalse(slimrun.applies(other, {}))


class _Box(unittest.TestCase):
    def setUp(self):
        self.box = tempfile.mkdtemp(prefix="parsek-slim-")
        self.addCleanup(shutil.rmtree, self.box, ignore_errors=True)
        self.template = os.path.join(self.box, "template")
        self.save = os.path.join(self.box, "saves", "career")
        self.slim = os.path.join(self.box, "slim")
        self.out = os.path.join(self.box, "out")
        _write(self.template, TEMPLATE)
        shutil.copytree(self.template, self.save)

    def _slim(self):
        slim = slimrun.compare_save(self.save, self.template)
        slimrun.write_slim_save(slim, self.slim, "RID", LOCAL)
        return slim


class SlimSaveTests(_Box):
    def _fly(self):
        """What a flight does to a save: writes, adds, moves, removes."""
        _write(self.save, {"Parsek/Recordings/b.prec": b"C" * 100, "Parsek/new.cache": b"new"})
        # Same size AND same time as the template's file, other content.
        stat = os.stat(os.path.join(self.template, "Parsek", "Recordings", "b.prec"))
        os.utime(os.path.join(self.save, "Parsek", "Recordings", "b.prec"),
                 ns=(stat.st_atime_ns, stat.st_mtime_ns))
        # Same content, another time.
        os.utime(os.path.join(self.save, "Parsek", "Recordings", "a.prec"), (1, 1))
        os.makedirs(os.path.join(self.save, "Parsek", "_quarantine"))
        os.replace(os.path.join(self.save, "Parsek", "Recordings", "moved.prec"),
                   os.path.join(self.save, "Parsek", "_quarantine", "moved.1.prec"))
        os.remove(os.path.join(self.save, "quicksave.sfs"))
        os.makedirs(os.path.join(self.save, "Parsek", "Empty"))

    def test_only_what_differs_is_kept_and_the_whole_save_comes_back(self):
        self._fly()
        before, template = _tree(self.save), _tree(self.template)
        slim = self._slim()
        self.assertEqual({"persistent.sfs", "Parsek/Recordings/b.prec", "Parsek/new.cache",
                          slimrun.MANIFEST_NAME}, set(_tree(self.slim)))
        manifest = slimrun.read_manifest(self.slim)
        self.assertEqual(LOCAL, manifest["template"])
        self.assertEqual("career", manifest["saveName"])
        self.assertEqual(["Parsek/Recordings/moved.prec", "quicksave.sfs"],
                         manifest["removedFromTemplate"])
        moved = [r for r in manifest["unchanged"] if r.get("template")]
        self.assertEqual([("Parsek/_quarantine/moved.1.prec", "Parsek/Recordings/moved.prec")],
                         [(r["path"], r["template"]) for r in moved])
        self.assertEqual(slim.kept_bytes + slim.unchanged_bytes,
                         sum(len(v) for v in before.values() if v is not None))
        done = slimrun.rebuild_save(self.slim, self.out)
        self.assertEqual(before, _tree(self.out))
        self.assertEqual(7, done["files"])
        self.assertEqual(template, _tree(self.template))

    def test_nothing_kept_is_a_link(self):
        self._slim()
        slimrun.rebuild_save(self.slim, self.out)
        for root in (self.template, self.slim, self.out):
            for folder, _dirs, names in os.walk(root):
                for name in names:
                    path = os.path.join(folder, name)
                    self.assertEqual(1, os.stat(path).st_nlink, path)
                    self.assertFalse(os.path.islink(path), path)

    def test_persistent_sfs_is_kept_even_when_the_flight_did_not_write_it(self):
        self._slim()
        self.assertIn("persistent.sfs", _tree(self.slim))

    def test_without_a_template_every_file_is_kept(self):
        slim = slimrun.compare_save(self.save, os.path.join(self.box, "gone"))
        self.assertEqual((), slim.unchanged)
        self.assertEqual(len(TEMPLATE), len(slim.kept))

    def test_a_template_staged_again_is_caught_and_another_folder_can_serve(self):
        spare = os.path.join(self.box, "spare")
        shutil.copytree(self.template, spare)
        self._slim()
        _write(self.template, {"Parsek/Recordings/a.prec": b"Z" * 100})
        with self.assertRaisesRegex(slimrun.SlimSaveError, "1 file.*a.prec"):
            slimrun.rebuild_save(self.slim, self.out)
        self.assertEqual([], [n for n in os.listdir(self.box) if n.startswith("out")])
        err = io.StringIO()
        with contextlib.redirect_stderr(err), contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(1, rebuild_local_save.main([self.slim, "--out", self.out]))
            self.assertEqual(0, rebuild_local_save.main(
                [self.slim, "--out", self.out, "--template", spare]))
        self.assertIn("a.prec", err.getvalue())
        self.assertEqual(_tree(self.save), _tree(self.out))

    def test_a_damaged_kept_file_is_caught(self):
        self._slim()
        _write(self.slim, {"persistent.sfs": b"GAME [ ]\n"})
        with self.assertRaisesRegex(slimrun.SlimSaveError, "persistent.sfs"):
            slimrun.rebuild_save(self.slim, self.out)

    def test_a_rebuild_writes_nowhere_it_should_not(self):
        self._slim()
        for out in (os.path.join(self.template, "x"), os.path.join(self.slim, "x"), self.save):
            with self.assertRaises(slimrun.SlimSaveError):
                slimrun.rebuild_save(self.slim, out)
        path = os.path.join(self.slim, slimrun.MANIFEST_NAME)
        manifest = slimrun.read_manifest(self.slim)
        for bad in ("../evil", "C:/evil", "a\\b", "/evil", ""):
            manifest["kept"][0]["path"] = bad
            with open(path, "w", encoding="utf-8") as fh:
                json.dump(manifest, fh)
            with self.assertRaisesRegex(slimrun.SlimSaveError, "unsafe path"):
                slimrun.rebuild_save(self.slim, self.out)
        self.assertEqual(TEMPLATE, _tree(self.template))
        self.assertFalse(os.path.exists(os.path.join(self.box, "evil")))

    def test_out_may_end_in_a_separator(self):
        self._slim()
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(0, rebuild_local_save.main([self.slim, "--out", self.out + os.sep]))
        self.assertEqual(TEMPLATE, _tree(self.out))

    def test_a_rename_refused_for_a_moment_is_tried_again(self):
        """A scanner holds a file of the folder that was just written."""
        real, refused = os.replace, []

        def replace(src, dst):
            if dst not in refused:
                refused.append(dst)
                raise PermissionError(13, "Access is denied")
            return real(src, dst)
        with mock.patch.object(slimrun.os, "replace", replace), \
                mock.patch.object(slimrun.time, "sleep"):
            self._slim()
            slimrun.rebuild_save(self.slim, self.out)
            slimrun.write_where(self.slim, self.out)
        self.assertEqual([self.slim, self.out, os.path.join(self.slim, "KSP.log.where.txt")],
                         refused)
        self.assertEqual(TEMPLATE, _tree(self.out))

    def test_a_rename_refused_for_good_leaves_nothing_behind(self):
        with mock.patch.object(slimrun.os, "replace", side_effect=PermissionError(13, "no")), \
                mock.patch.object(slimrun.time, "sleep"):
            with self.assertRaises(PermissionError):
                self._slim()
        self.assertEqual(["saves", "template"], sorted(os.listdir(self.box)))

    def test_a_copy_that_fails_leaves_nothing_behind(self):
        slim = slimrun.compare_save(self.save, self.template)
        with mock.patch.object(slimrun.shutil, "copy2", side_effect=OSError("disk full")):
            with self.assertRaises(OSError):
                slimrun.write_slim_save(slim, self.slim, "RID", LOCAL)
        self.assertEqual(["saves", "template"], sorted(os.listdir(self.box)))


class LogTests(_Box):
    def test_a_reader_finds_the_log_plain_gzipped_or_through_the_pointer(self):
        shots = os.path.join(self.box, "RID_shots")
        os.makedirs(shots)
        path = os.path.join(shots, "KSP.log")
        self.assertIsNone(slimrun.resolve_log(path))
        archived = os.path.join(self.box, "archive", "KSP.log.gz")
        slimrun.write_where(shots, archived)
        self.assertIsNone(slimrun.resolve_log(path), "a pointer to nothing is nothing")
        os.makedirs(os.path.dirname(archived))
        with gzip.open(archived, "wb") as fh:
            fh.write("one\r\ntwo \u00e9\n".encode("utf-8"))
        self.assertEqual(archived, slimrun.resolve_log(path))
        self.assertEqual("one\ntwo \u00e9\n", slimrun.read_log_text(archived))
        self.assertEqual("one\ntwo \u00e9\n", contact_sheet._read_log_text(path))
        shutil.copy(archived, path + ".gz")
        self.assertEqual(path + ".gz", slimrun.resolve_log(path))
        _write(shots, {"KSP.log": b"plain\n"})
        self.assertEqual(path, slimrun.resolve_log(path))
        self.assertEqual("plain\n", slimrun.read_log_text(path))
        self.assertEqual(len("one\r\ntwo \u00e9\n".encode("utf-8")), slimrun.gzip_text_bytes(archived))

    def test_a_reader_never_takes_more_than_the_plain_copy_would_hold(self):
        path = os.path.join(self.box, "KSP.log.gz")
        body = b"".join(b"%07d\n" % i for i in range(5000))
        with gzip.open(path, "wb") as fh:
            fh.write(body)
        with mock.patch.object(slimrun, "_CHUNK", 1000), \
                mock.patch.object(hlib, "ARTIFACT_LOG_CAP_BYTES", 10000), \
                mock.patch.object(hlib, "ARTIFACT_LOG_HEAD_BYTES", 2000):
            text = slimrun.read_log_text(path)
        self.assertTrue(text.startswith("0000000\n"))
        self.assertTrue(text.endswith("0004999\n"))
        self.assertIn("30000 bytes left out", text)
        self.assertLess(len(text), 10200)
        # Line by line nothing has to be left out.
        with mock.patch.object(hlib, "ARTIFACT_LOG_CAP_BYTES", 10000):
            self.assertEqual(["%07d" % i for i in range(5000)], list(slimrun.log_lines(path)))

    def test_the_gui_mirror_and_the_efficiency_tool_follow_the_pointer(self):
        rid = "2026-12-27_1556_GUI-1-census-ksc"
        shots = os.path.join(self.box, rid + "_shots")
        os.makedirs(shots)
        archived = os.path.join(self.box, "KSP.log.gz")
        with gzip.open(archived, "wb") as fh:
            fh.write(b"hello\n")
        slimrun.write_where(shots, archived)
        with mock.patch.object(gui_mirror, "parse_ksp_log",
                               return_value={"captures": {}, "tabs": {}, "windows": []}) as parse:
            gui_mirror.scan_shots_dir(shots, os.path.join(HARNESS_ROOT, "scenarios"))
        parse.assert_called_once_with("hello\n")
        (found,) = flight_efficiency.discover(self.box)
        self.assertEqual(archived, found["kspLog"])
        self.assertEqual("hello\n", flight_efficiency._read_log_text(found["kspLog"]))


    def test_the_ledger_audit_follows_the_pointer(self):
        run_dir = os.path.join(self.box, "logs", "stamp_LANE")
        os.makedirs(run_dir)
        archived = os.path.join(self.box, "archive", "KSP.log.gz")
        os.makedirs(os.path.dirname(archived))
        with gzip.open(archived, "wb") as fh:
            fh.write(b"hello\n")
        with self.assertRaises(ledger_audit.UsageError):
            ledger_audit.find_log(run_dir)
        slimrun.write_where(run_dir, archived)
        for target in (run_dir, os.path.dirname(run_dir), os.path.join(run_dir, "KSP.log")):
            self.assertEqual(archived, ledger_audit.find_log(target), target)
        with contextlib.redirect_stdout(io.StringIO()):
            ledger_audit.run([os.path.join(run_dir, "KSP.log")])
        self.assertTrue(os.path.isfile(os.path.join(run_dir, "audit.txt")))
        self.assertEqual(["KSP.log.gz"], os.listdir(os.path.dirname(archived)))


def _collect(ksp_dir, logs, *extra):
    return subprocess.run(
        [sys.executable, COLLECT_LOGS, "LANE", "--save", "career", "--ksp-dir", ksp_dir,
         "--player-log", os.path.join(ksp_dir, "Player.log"), "--skip-validation",
         "--output-dir", logs] + list(extra), capture_output=True, text=True, timeout=120)


class CollectLogsTests(_Box):
    def setUp(self):
        super().setUp()
        _write(self.box, {"KSP.log": b"ksp log\n" * 50, "Player.log": b"player log\n" * 50,
                          "parsek-test-results.txt": b"results"})

    def _names(self, *extra):
        logs = os.path.join(self.box, "logs")
        done = _collect(self.box, logs, *extra)
        self.assertEqual(0, done.returncode, done.stderr)
        folder = run._slim_collect_dir(done.stdout)
        self.assertEqual(os.path.join(logs, os.listdir(logs)[0]), folder)
        return folder, {n for n, v in _tree(folder).items() if v is not None}

    def test_without_the_switches_everything_is_copied_as_before(self):
        folder, names = self._names()
        self.assertEqual(
            {"KSP.log", "Player.log", "parsek-test-results.txt", "git-state.txt",
             "saves/career/persistent.sfs", "saves/career/persistent.loadmeta",
             "saves/career/quicksave.sfs"}
            | {p + "/Recordings/" + n for p in ("saves/career/Parsek", "parsek")
               for n in ("a.prec", "b.prec", "moved.prec")}, names)

    def test_the_switches_of_a_slim_run(self):
        folder, names = self._names("--compress-logs", "--skip-ksp-log", "--skip-save")
        self.assertEqual({"Player.log.gz", "parsek-test-results.txt", "git-state.txt"}, names)
        with gzip.open(os.path.join(folder, "Player.log.gz")) as fh:
            self.assertEqual(b"player log\n" * 50, fh.read())


class _RealCollect:
    """FakeRuntime with the real collect-logs script writing under the test's own folder."""
    logs = None

    def run_collect_logs(self, label, save_name, instance_dir, timeout, player_log=None,
                         slim=False):
        self.collect_slim = getattr(self, "collect_slim", []) + [slim]
        real = self._run
        self._run = lambda args, t, **k: real(
            args + ["--output-dir", self.logs, "--skip-validation"], t, **k)
        try:
            return run.Runtime.run_collect_logs(self, label, save_name, instance_dir, timeout,
                                                player_log=player_log, slim=slim)
        finally:
            del self._run


class _Runtime(_RealCollect, smoke.FakeRuntime):
    def run_analyzer(self, save_dir, fresh_gate, timeout):
        self.verified = _tree(save_dir)
        return super().run_analyzer(save_dir, fresh_gate, timeout)


class SlimFlightTests(unittest.TestCase):
    """A fake-KSP flight on a local fixture, through the retry loop, the artifact steps and
    the archive, compared with the same flight kept in full."""

    def setUp(self):
        self.box = tempfile.mkdtemp(prefix="parsek-slim-run-")
        self.addCleanup(shutil.rmtree, self.box, ignore_errors=True)
        self.template = os.path.join(self.box, "h", *LOCAL.split("/"))
        self.instance = os.path.join(self.box, "instance")
        os.makedirs(self.instance)
        smoke._write_manifest(self.instance, "stock-minimal")
        # The spec counts .prec files and allows none.
        _write(self.template, {("Parsek/Saves/%s.dat" % n.rsplit("/", 1)[-1]
                                if n.endswith(".prec") else n): d for n, d in TEMPLATE.items()})
        self.before = _tree(self.template)
        env = {k: v for k, v in os.environ.items()
               if k not in (hlib.RESULTS_ARCHIVE_OPT_OUT_ENV, slimrun.KEEP_FULL_ENV)}
        for patch in (mock.patch.object(run, "HARNESS_ROOT", os.path.join(self.box, "h")),
                      mock.patch.object(run, "RESULTS_DIR", os.path.join(self.box, "results")),
                      # The results folder of a flight here is in no worktree.
                      mock.patch.object(archive_results, "_worktree_of",
                                        lambda _dir: run.WORKTREE_ROOT),
                      mock.patch.dict(os.environ, env, clear=True)):
            patch.start()
            self.addCleanup(patch.stop)

    def _fly(self, red=False, full=False, template=LOCAL, archive=True):
        """(result, runtime, umbrella) of one flight in its own results folder."""
        umbrella = tempfile.mkdtemp(prefix="u-", dir=self.box)
        run.RESULTS_DIR = os.path.join(umbrella, "results")
        logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR,
                                                "2026-12-27_090000_harness.log"))
        self.addCleanup(logger.close)
        with open(os.path.join(self.instance, "Player.log"), "w") as fh:
            fh.write("player\n")
        spec = smoke._make_spec(template, 30, 600)
        rt = _Runtime("pass", analyzer_red=red)
        rt.logs = os.path.join(umbrella, "logs")
        env = {slimrun.KEEP_FULL_ENV: "1"} if full else {}
        if not archive:
            env[hlib.RESULTS_ARCHIVE_OPT_OUT_ENV] = "1"
        with mock.patch.dict(os.environ, env), contextlib.redirect_stdout(io.StringIO()):
            result = run._run_scenario_with_retry(spec, self.instance, umbrella, rt, logger)
        self.assertEqual(self.before, _tree(self.template), "the template is only read")
        return result, rt, umbrella

    def _produced(self):
        return _tree(os.path.join(self.instance, "saves", "career"))

    @staticmethod
    def _find(root, name):
        return sorted(os.path.relpath(os.path.join(folder, n), root).replace("\\", "/")
                      for folder, _d, names in os.walk(root) for n in names if n == name)

    def _rebuilt(self, slim_dir):
        out = os.path.join(tempfile.mkdtemp(dir=self.box), "out")
        slimrun.rebuild_save(slim_dir, out)
        return _tree(out)

    def test_a_pass_keeps_the_changes_once_and_one_log(self):
        full, _rt, _u = self._fly(full=True)
        result, rt, umbrella = self._fly()
        rid = result["runId"]
        self.assertEqual("PASS", result["verdict"])
        self.assertEqual(full["verifiers"].keys(), result["verifiers"].keys())
        self.assertLessEqual(set(self.before), set(rt.verified),
                             "the verifiers read the whole save")
        slim_dir = os.path.join(umbrella, "results", rid + "_save")
        self.assertNotIn("Ships/VAB/x.craft", _tree(slim_dir))
        self.assertIn("persistent.sfs", _tree(slim_dir))
        self.assertEqual(self._produced(), self._rebuilt(slim_dir))
        self.assertTrue(result["snapshot"]["ran"])
        self.assertEqual(LOCAL, result["snapshot"]["slim"]["template"])
        self.assertFalse(os.path.isdir(rt.logs))
        self.assertEqual([], self._find(umbrella, "KSP.log"))
        self.assertEqual(["automation/results-archive/%s/KSP.log.gz" % rid],
                         self._find(umbrella, "KSP.log.gz"))
        pointed = os.path.join(umbrella, "results", rid + "_shots", "KSP.log")
        with open(os.path.join(self.instance, "KSP.log"), encoding="utf-8") as fh:
            self.assertEqual(fh.read(), slimrun.read_log_text(slimrun.resolve_log(pointed)))
        # The contact sheet was written from it before it moved.
        with open(os.path.join(umbrella, "results", rid + "_contact.html"),
                  encoding="utf-8") as fh:
            self.assertNotIn("no collected KSP.log", fh.read())

    def test_a_run_that_did_not_pass_keeps_its_evidence_once_in_the_log_folder(self):
        full, _rt, _u = self._fly(red=True, full=True)
        result, rt, umbrella = self._fly(red=True)
        rid = result["runId"]
        self.assertEqual((full["verdict"], full["subkind"]),
                         (result["verdict"], result["subkind"]))
        self.assertEqual("PARSEK-FAIL", result["verdict"])
        self.assertEqual([True], rt.collect_slim)
        folder = result["collectLogs"]["path"]
        names = {n for n, v in _tree(folder).items() if v is not None}
        self.assertIn("Player.log.gz", names)
        self.assertIn("KSP.log.where.txt", names)
        self.assertFalse([n for n in names if n.startswith("parsek/")])
        slim_dir = os.path.join(folder, "saves", "career")
        self.assertEqual(self._produced(), self._rebuilt(slim_dir))
        self.assertTrue([n for n in names if n.startswith("saves/career/analysis/")])
        self.assertFalse(os.path.exists(os.path.join(umbrella, "results", rid + "_save")))
        self.assertEqual("kept-in-collect-logs verdict=PARSEK-FAIL",
                         result["snapshot"]["reason"])
        self.assertEqual(1, len(self._find(umbrella, "KSP.log.gz")))
        self.assertEqual(1, len(self._find(umbrella, "persistent.sfs")))
        self.assertIsNotNone(slimrun.resolve_log(os.path.join(folder, "KSP.log")))

    def test_the_switch_and_every_other_lane_keep_what_they_kept(self):
        committed = os.path.join(self.box, "career")
        shutil.copytree(self.template, committed)
        for kwargs in ({"full": True}, {"template": committed}):
            with self.subTest(**kwargs):
                result, rt, umbrella = self._fly(red=True, **kwargs)
                rid = result["runId"]
                self.assertEqual([False], rt.collect_slim)
                self.assertEqual(self._produced(),
                                 _tree(os.path.join(umbrella, "results", rid + "_save")))
                self.assertNotIn("slim", result["snapshot"])
                self.assertNotIn("kspLogGzip", result["artifacts"])
                self.assertEqual([], self._find(umbrella, "KSP.log.where.txt"))
                self.assertEqual(2, len(self._find(umbrella, "KSP.log")))

    def _log_text(self):
        with open(os.path.join(self.instance, "KSP.log"), encoding="utf-8") as fh:
            return fh.read()

    def _only_log(self, result, umbrella):
        """The run's one log, checked to be reachable from the shots folder."""
        (where,) = self._find(umbrella, "KSP.log.gz")
        path = os.path.join(umbrella, *where.split("/"))
        self.assertEqual(self._log_text(), slimrun.read_log_text(path))
        self.assertEqual(path, slimrun.resolve_log(os.path.join(
            umbrella, "results", result["runId"] + "_shots", "KSP.log")))
        return where

    def test_a_pass_without_the_archive_keeps_its_log_in_the_shots_folder(self):
        result, _rt, umbrella = self._fly(archive=False)
        self.assertEqual("results/%s_shots/KSP.log.gz" % result["runId"],
                         self._only_log(result, umbrella))

    def test_a_run_that_did_not_pass_and_was_not_archived_keeps_its_log_where_nothing_prunes(self):
        off = self._fly(red=True, archive=False)
        self._check_kept_in_the_log_folder(*off)
        with mock.patch.object(hlib, "plan_results_archive", side_effect=OSError("disk full")):
            failed = self._fly(red=True)
        self._check_kept_in_the_log_folder(*failed)

    def _check_kept_in_the_log_folder(self, result, _rt, umbrella):
        self.assertEqual("PARSEK-FAIL", result["verdict"])
        folder = result["collectLogs"]["path"]
        self.assertEqual(os.path.join(folder, "KSP.log.gz"),
                         os.path.join(umbrella, *self._only_log(result, umbrella).split("/")))
        shutil.rmtree(os.path.join(umbrella, "results", result["runId"] + "_shots"))
        self.assertEqual(self._log_text(), slimrun.read_log_text(
            slimrun.resolve_log(os.path.join(folder, "KSP.log"))))

    def test_a_refused_rename_of_the_log_does_not_lose_it(self):
        real = os.replace

        def replace(src, dst):
            if str(dst).endswith("KSP.log.gz"):
                raise PermissionError(13, "Access is denied")
            return real(src, dst)
        for red in (False, True):
            with self.subTest(red=red), mock.patch.object(run.os, "replace", replace), \
                    mock.patch.object(slimrun.time, "sleep"):
                result, _rt, umbrella = self._fly(red=red)
                self.assertTrue(result["artifacts"]["kspLog"])
                self.assertIn("results-archive", self._only_log(result, umbrella))

    def test_the_local_log_stays_unless_the_archive_holds_the_same_bytes(self):
        real = run.archive_run_results

        def spoil(*args, **kwargs):
            done = real(*args, **kwargs)
            log = os.path.join(done, "KSP.log.gz")
            size = os.path.getsize(log)
            with open(log, "r+b") as fh:
                fh.seek(size // 2)
                byte = fh.read(1)
                fh.seek(size // 2)
                fh.write(bytes([byte[0] ^ 255]))
            return done
        for red in (False, True):
            with self.subTest(red=red), mock.patch.object(run, "archive_run_results", spoil):
                result, _rt, umbrella = self._fly(red=red)
                shots = os.path.join(umbrella, "results", result["runId"] + "_shots")
                own = slimrun.resolve_log(os.path.join(shots, "KSP.log"))
                self.assertNotIn("results-archive", own)
                self.assertEqual(self._log_text(), slimrun.read_log_text(own))

    def test_the_local_log_stays_when_the_pointer_cannot_be_written(self):
        real = slimrun.write_where

        def refuse(folder, target, name="KSP.log"):
            if "results-archive" in target:
                raise PermissionError(13, "Access is denied")
            return real(folder, target, name)
        for red in (False, True):
            with self.subTest(red=red), mock.patch.object(slimrun, "write_where", refuse):
                result, _rt, umbrella = self._fly(red=red)
                shots = os.path.join(umbrella, "results", result["runId"] + "_shots")
                own = slimrun.resolve_log(os.path.join(shots, "KSP.log"))
                self.assertIsNotNone(own)
                self.assertNotIn("results-archive", own)
                self.assertEqual(self._log_text(), slimrun.read_log_text(own))

    def test_archiving_again_never_loses_the_only_log(self):
        result, _rt, umbrella = self._fly()
        rid = result["runId"]
        root = run.results_archive_root(umbrella)
        log = os.path.join(root, rid, "KSP.log.gz")
        text = slimrun.read_log_text(log)

        def again():
            with contextlib.redirect_stdout(io.StringIO()):
                return archive_results.main(["--from", run.RESULTS_DIR, "--archive-dir", root,
                                             "--overwrite"])
        self.assertEqual(0, again())
        self.assertEqual(text, slimrun.read_log_text(log))
        with open(os.path.join(root, rid, "manifest.json"), encoding="utf-8") as fh:
            (row,) = [r for r in json.load(fh)["files"] if r["name"] == "KSP.log.gz"]
        self.assertEqual(os.path.getsize(os.path.join(self.instance, "KSP.log")),
                         row["sourceBytes"])
        real = shutil.copyfile

        def refuse(src, dst, **kw):
            if str(src).endswith("KSP.log.gz"):
                raise PermissionError(13, "in use")
            return real(src, dst, **kw)
        with mock.patch.object(run.shutil, "copyfile", refuse):
            self.assertEqual(1, again())
        self.assertEqual(text, slimrun.read_log_text(log))

    def test_archiving_again_without_the_log_leaves_the_entry_that_has_it(self):
        result, _rt, umbrella = self._fly()
        rid = result["runId"]
        root = run.results_archive_root(umbrella)
        before = _tree(os.path.join(root, rid))
        shutil.rmtree(os.path.join(run.RESULTS_DIR, rid + "_shots"))
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            self.assertEqual(1, archive_results.main(
                ["--from", run.RESULTS_DIR, "--archive-dir", root, "--overwrite"]))
        self.assertIn("entry kept run=%s: it holds the run's KSP.log" % rid, out.getvalue())
        self.assertEqual(before, _tree(os.path.join(root, rid)))
        self.assertEqual([rid], [n for n in os.listdir(root) if n.startswith((rid, "." + rid))])

    def test_a_swap_that_fails_puts_the_old_entry_back(self):
        result, _rt, umbrella = self._fly()
        root = run.results_archive_root(umbrella)
        entry = os.path.join(root, result["runId"])
        before, real = _tree(entry), os.replace

        def replace(src, dst):
            if str(src).endswith(hlib.results_archive_tmp_name(result["runId"])):
                raise PermissionError(13, "Access is denied")
            return real(src, dst)
        with mock.patch.object(slimrun.os, "replace", replace), \
                mock.patch.object(slimrun.time, "sleep"), \
                contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(1, archive_results.main(
                ["--from", run.RESULTS_DIR, "--archive-dir", root, "--overwrite"]))
        self.assertEqual(before, _tree(entry))

    def test_two_worktrees_with_one_run_id_keep_both_logs(self):
        """The run id has a resolution of one minute."""
        for key in ("startedUtc", "worktree"):
            for red in (False, True):
                with self.subTest(key=key, red=red):
                    self._two_runs_with_one_id(key, red)

    def _two_runs_with_one_id(self, key, red):
        umbrella = tempfile.mkdtemp(prefix="two-", dir=self.box)
        rid = "2026-12-27_1556_LANE"
        logger = run.HarnessLogger(os.path.join(umbrella, "h.log"))
        self.addCleanup(logger.close)
        real, runs = run.archive_run_results, []
        for name in ("A", "B"):
            run.RESULTS_DIR = os.path.join(umbrella, name, "results")
            shots = os.path.join(run.RESULTS_DIR, rid + "_shots")
            home = os.path.join(umbrella, name, "logs") if red else shots
            os.makedirs(shots)
            os.makedirs(home, exist_ok=True)
            with gzip.open(os.path.join(home, "KSP.log.gz"), "wb") as fh:
                fh.write(name.encode() * 50)
            if red:
                slimrun.write_where(shots, os.path.join(home, "KSP.log.gz"))
            result = {"runId": rid, "artifacts": {"kspLogGzip": True},
                      "startedUtc": "T-" + (name if key == "startedUtc" else "same")}
            with open(os.path.join(run.RESULTS_DIR, rid + ".json"), "w") as fh:
                json.dump(result, fh)
            tree = os.path.join(umbrella, name if key == "worktree" else "same")
            with mock.patch.object(run, "archive_run_results", lambda *a, **k: real(
                    *a, **dict(k, worktree=tree))), contextlib.redirect_stdout(io.StringIO()):
                run._archive_attempt_results([result], umbrella, None, logger)
            runs.append((name, shots, home))
        for name, shots, home in runs:
            for folder in {shots, home}:
                self.assertEqual(name * 50, slimrun.read_log_text(
                    slimrun.resolve_log(os.path.join(folder, "KSP.log"))))
        self.assertEqual(2, len(self._find(umbrella, "KSP.log.gz")))

    def test_a_comparison_that_fails_keeps_the_whole_save(self):
        with mock.patch.object(slimrun, "compare_save", side_effect=OSError("in use")):
            result, _rt, umbrella = self._fly(red=True)
        self.assertEqual("PARSEK-FAIL", result["verdict"])
        self.assertEqual(self._produced(), _tree(
            os.path.join(umbrella, "results", result["runId"] + "_save")))


class PipelinedSlimTests(unittest.TestCase):
    """Two lanes verified on private copies while the next one stages: each keeps its own."""

    def test_each_lane_keeps_its_own_changes_and_the_same_verdict(self):
        host = smoke.PipelinedEdgeSmokeTests("test_a_failed_copy_verifies_in_place_with_the_same_verdict")
        host.setUp()
        self.addCleanup(host.tearDown)
        root = os.path.join(host.box, "h")
        template = os.path.join(root, *LOCAL.split("/"))
        _write(template, {"persistent.sfs": b"GAME { }\n", "Ships/VAB/x.craft": b"craft"})
        host.template = LOCAL
        logs = os.path.join(host.box, "logs")

        class Runtime(_RealCollect, smoke._SelectionRuntime):
            def run_analyzer(self, save_dir, fresh_gate, timeout):
                # <private copy>/<runId>/saves/career
                run_id = os.path.basename(os.path.dirname(os.path.dirname(save_dir)))
                with open(os.path.join(save_dir, "lane.txt"), "w") as fh:
                    fh.write(run_id)
                self.analyzer_red = run_id.endswith("PE-B")
                return super().run_analyzer(save_dir, fresh_gate, timeout)
        Runtime.logs = logs
        with mock.patch.object(run, "HARNESS_ROOT", root), \
                mock.patch.dict(os.environ, {slimrun.KEEP_FULL_ENV: ""}):
            code, results, rt, log = host._select(
                ["PE-A", "PE-B"], {}, runtime_cls=Runtime)
        (a,), (b,) = results["PE-A"], results["PE-B"]
        self.assertEqual("PASS", a["verdict"])
        self.assertEqual("PARSEK-FAIL", b["verdict"])
        self.assertIn("[Pipeline] post-quit copy", log)
        for result, folder in (
                (a, os.path.join(run.RESULTS_DIR, a["runId"] + "_save")),
                (b, os.path.join(b["collectLogs"]["path"], "saves", "career"))):
            kept = _tree(folder)
            self.assertNotIn("Ships/VAB/x.craft", kept)
            self.assertEqual(result["runId"].encode(), kept["lane.txt"])
            self.assertIn("Ships/VAB/x.craft",
                          [r["path"] for r in slimrun.read_manifest(folder)["unchanged"]])
            self.assertIsNotNone(slimrun.resolve_log(os.path.join(
                run.RESULTS_DIR, result["runId"] + "_shots", "KSP.log")))
        copies = os.path.join(run.RESULTS_DIR, run.POST_QUIT_COPY_DIRNAME)
        self.assertEqual([], os.listdir(copies) if os.path.isdir(copies) else [])


if __name__ == "__main__":
    unittest.main()
