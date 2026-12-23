"""Tests for `savepatch`'s `[fixture.rewindPointClock]` surface: the clock of one
staged rewind point quicksave moves later, and nothing else does.

Runnable with the stdlib runner only::

    cd harness && python -m unittest discover -s lib -q
"""

import os
import shutil
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(HERE)
for _p in (HARNESS_ROOT, HERE):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import hlib  # noqa: E402
import run  # noqa: E402
import savepatch  # noqa: E402
import _fixture_corpus as corpus  # noqa: E402
from _fixture_corpus import load_toml  # noqa: E402
from test_run_smoke import FakeRuntime, _make_spec, _write_manifest  # noqa: E402

_SAVE = "\n".join([
    "GAME", "{", "\tSCENARIO", "\t{", "\t\tUT = 7", "\t}",
    "\tFLIGHTSTATE", "\t{", "\t\tversion = 1.12.5", "\t\tUT = 131.5",
    "\t\tVESSEL", "\t\t{", "\t\t\tUT = 3", "\t\t}", "\t}", "}", ""])


class PureTests(unittest.TestCase):
    def test_validation(self):
        def errs(entry):
            return savepatch.validate_rewind_point_clock({"rewindPointClock": entry})
        self.assertEqual([], savepatch.validate_rewind_point_clock({}))
        self.assertEqual([], errs({"rp": "rp_a1", "laterSeconds": 1.25}))
        for bad in (True, {}, {"rp": "rp_a1"}, {"rp": "../x", "laterSeconds": 1},
                    {"rp": "rp_a1\n", "laterSeconds": 1},
                    {"rp": "rp_a1", "laterSeconds": 0}, {"rp": "rp_a1", "laterSeconds": -1},
                    {"rp": "rp_a1", "laterSeconds": 6}, {"rp": "rp_a1", "laterSeconds": True},
                    {"rp": "rp_a1", "laterSeconds": 1, "ut": 3}):
            with self.subTest(entry=bad):
                self.assertTrue(errs(bad))

    def test_hlib_spec_validation_calls_it(self):
        with open(hlib.__file__, "r", encoding="utf-8") as fh:
            self.assertIn("savepatch.validate_rewind_point_clock(fixture)", fh.read())

    def test_only_the_flightstate_clock_moves(self):
        for eol in ("\n", "\r\n"):
            text = _SAVE.replace("\n", eol)
            out, note = savepatch.apply_rewind_point_clock(text, 1.25)
            self.assertEqual(text.replace("UT = 131.5", "UT = 132.75"), out)
            self.assertEqual("UT 131.5->132.75", note)

    def test_a_save_without_one_readable_clock_fails_closed(self):
        for bad in (_SAVE.replace("UT = 131.5", "UT = x"),
                    _SAVE.replace("\t\tUT = 131.5\n", ""),
                    _SAVE.replace("FLIGHTSTATE", "OTHER"), ""):
            with self.assertRaises(savepatch.LiveStatePatchError):
                savepatch.apply_rewind_point_clock(bad, 1.0)


class StageTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-rpclock-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "rpclock-template")
        self.points = os.path.join("Parsek", "RewindPoints")
        os.makedirs(os.path.join(self.template, self.points))
        for rel in ("persistent.sfs", os.path.join(self.points, "rp_a1.sfs")):
            with open(os.path.join(self.template, rel), "wb") as fh:
                fh.write(_SAVE.encode("utf-8"))
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "x_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _stage(self, rp):
        spec = _make_spec(self.template, 30, 600)
        spec["fixture"]["rewindPointClock"] = {"rp": rp, "laterSeconds": 1.25}
        ok, name, subkind = run.stage_fixture(spec, self.instance, FakeRuntime("pass"),
                                              self.logger)
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            return ok, os.path.join(self.instance, "saves", name), subkind, fh.read()

    def _read(self, *parts):
        with open(os.path.join(*parts), "rb") as fh:
            return fh.read().decode("utf-8")

    def test_the_staged_point_moves_and_nothing_else(self):
        ok, save, _subkind, log = self._stage("rp_a1")
        self.assertTrue(ok)
        self.assertIn("UT = 132.75", self._read(save, self.points, "rp_a1.sfs"))
        self.assertEqual(_SAVE, self._read(save, "persistent.sfs"))
        self.assertEqual(_SAVE, self._read(self.template, self.points, "rp_a1.sfs"))
        self.assertIn("rewindPointClock patched rp=rp_a1 UT 131.5->132.75", log)

    def test_a_point_that_is_not_there_aborts_before_the_boot(self):
        ok, _save, subkind, log = self._stage("rp_zz")
        self.assertFalse(ok)
        self.assertEqual("staging", subkind)
        self.assertIn("rewindPointClock: staged save", log)


class CommittedSpecTests(unittest.TestCase):
    def test_each_declaring_spec_patches_its_own_point(self):
        found = 0
        for name in corpus.scenario_names():
            fixture = load_toml(os.path.join(HARNESS_ROOT, "scenarios", name)).get("fixture", {})
            declared = savepatch.declared_rewind_point_clock(fixture)
            if declared is None:
                continue
            found += 1
            with self.subTest(spec=name):
                path = os.path.join(HARNESS_ROOT, *fixture["saveTemplate"].split("/"))
                path = os.path.join(path, "Parsek", "RewindPoints", declared[0] + ".sfs")
                with open(path, "rb") as fh:
                    text = fh.read().decode("utf-8")
                out, note = savepatch.apply_rewind_point_clock(text, declared[1])
                self.assertNotEqual(text, out)
                self.assertEqual(text.count("\n"), out.count("\n"))
                self.assertTrue(note.startswith("UT "))
        self.assertGreater(found, 0, "no committed spec declares the key")


if __name__ == "__main__":
    unittest.main()
