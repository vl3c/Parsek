"""Tests for `savepatch`'s `[[fixture.rewindPointDamage]]` surface: an old corrupted mark
on a rewind point, and a ship part in its quicksave that no install has.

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
    "GAME", "{", "\tSCENARIO", "\t{", "\t\tname = ParsekScenario",
    "\t\tBRANCH_POINT", "\t\t{", "\t\t\trewindPointId = rp_a1", "\t\t}",
    "\t\tREWIND_POINTS", "\t\t{",
    "\t\t\tPOINT", "\t\t\t{", "\t\t\t\trewindPointId = rp_a1", "\t\t\t\tut = 5", "\t\t\t}",
    "\t\t\tPOINT", "\t\t\t{", "\t\t\t\trewindPointId = rp_b2", "\t\t\t\tut = 6", "\t\t\t}",
    "\t\t}", "\t}", "}", ""])

_POINT = "\n".join([
    "GAME", "{", "\tFLIGHTSTATE", "\t{", "\t\tVESSEL", "\t\t{", "\t\t\tname = dish",
    "\t\t\tPART", "\t\t\t{", "\t\t\t\tname = dish", "\t\t\t\tSTOREDPART", "\t\t\t\t{",
    "\t\t\t\t\tPART", "\t\t\t\t\t{", "\t\t\t\t\t\tname = dish", "\t\t\t\t\t}",
    "\t\t\t\t}", "\t\t\t}",
    "\t\t\tPART", "\t\t\t{", "\t\t\t\tname = pod", "\t\t\t}",
    "\t\t}", "\t}", "}", ""])


class PureTests(unittest.TestCase):
    def test_validation(self):
        def errs(entries):
            return savepatch.validate_rewind_point_damage({"rewindPointDamage": entries})
        self.assertEqual([], savepatch.validate_rewind_point_damage({}))
        self.assertEqual([], errs([{"rp": "rp_a1", "corrupted": True, "missingPart": "a.b-c"},
                                   {"rp": "rp_b2", "corrupted": True}]))
        for bad in (True, [], {}, [3], [{"rp": "rp_a1"}], [{"corrupted": True}],
                    [{"rp": "../x", "corrupted": True}],
                    [{"rp": "rp_a1", "corrupted": False}],
                    [{"rp": "rp_a1", "missingPart": ""}],
                    [{"rp": "rp_a1", "missingPart": "a\nb"}],
                    [{"rp": "rp_a1", "corrupted": True, "why": 1}],
                    [{"rp": "rp_a1", "corrupted": True}, {"rp": "rp_a1", "corrupted": True}]):
            with self.subTest(entries=bad):
                self.assertTrue(errs(bad))

    def test_hlib_spec_validation_calls_it(self):
        with open(hlib.__file__, "r", encoding="utf-8") as fh:
            self.assertIn("savepatch.validate_rewind_point_damage(fixture)", fh.read())

    def test_the_mark_lands_on_the_named_point_only(self):
        for eol in ("\n", "\r\n"):
            text = _SAVE.replace("\n", eol)
            out, note = savepatch.apply_rewind_point_corrupted(text, "rp_b2")
            self.assertEqual(
                text.replace("rewindPointId = rp_b2",
                             "rewindPointId = rp_b2" + eol + "\t\t\t\tcorrupted = True"), out)
            self.assertEqual("corrupted = True", note)

    def test_only_ship_parts_are_renamed(self):
        out, note = savepatch.apply_rewind_point_missing_part(_POINT, "dish")
        self.assertEqual(
            _POINT.replace("\t\t\t{\n\t\t\t\tname = dish",
                           "\t\t\t{\n\t\t\t\tname = dish.modgone", 1), out)
        self.assertEqual("part dish->dish.modgone x1", note)

    def test_what_is_not_there_fails_closed(self):
        marked, _note = savepatch.apply_rewind_point_corrupted(_SAVE, "rp_a1")
        for text, rp in ((_SAVE, "rp_zz"), ("", "rp_a1"), (marked, "rp_a1")):
            with self.assertRaises(savepatch.LiveStatePatchError):
                savepatch.apply_rewind_point_corrupted(text, rp)
        for text, part in ((_POINT, "wing"), ("", "dish")):
            with self.assertRaises(savepatch.LiveStatePatchError):
                savepatch.apply_rewind_point_missing_part(text, part)


class StageTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-harness-rpdamage-")
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance)
        _write_manifest(self.instance, "stock-minimal")
        self.template = os.path.join(self.tmp, "rpdamage-template")
        self.points = os.path.join("Parsek", "RewindPoints")
        os.makedirs(os.path.join(self.template, self.points))
        for rel, text in (("persistent.sfs", _SAVE),
                          (os.path.join(self.points, "rp_a1.sfs"), _POINT)):
            with open(os.path.join(self.template, rel), "wb") as fh:
                fh.write(text.encode("utf-8"))
        self._orig_results = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "x_harness.log"))

    def tearDown(self):
        run.RESULTS_DIR = self._orig_results
        self.logger.close()
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _stage(self, entries):
        spec = _make_spec(self.template, 30, 600)
        spec["fixture"]["rewindPointDamage"] = entries
        ok, name, subkind = run.stage_fixture(spec, self.instance, FakeRuntime("pass"),
                                              self.logger)
        with open(self.logger.log_path, "r", encoding="utf-8") as fh:
            return ok, os.path.join(self.instance, "saves", name), subkind, fh.read()

    def _read(self, *parts):
        with open(os.path.join(*parts), "rb") as fh:
            return fh.read().decode("utf-8")

    def test_both_files_are_patched_in_the_staged_copy(self):
        ok, save, _subkind, log = self._stage(
            [{"rp": "rp_a1", "corrupted": True, "missingPart": "dish"},
             {"rp": "rp_b2", "corrupted": True}])
        self.assertTrue(ok)
        self.assertEqual(2, self._read(save, "persistent.sfs").count("corrupted = True"))
        self.assertIn("name = dish.modgone", self._read(save, self.points, "rp_a1.sfs"))
        self.assertEqual(_SAVE, self._read(self.template, "persistent.sfs"))
        self.assertIn("rewindPointDamage patched rp=rp_a1 part dish->dish.modgone x1", log)

    def test_a_point_that_is_not_there_aborts_before_the_boot(self):
        for entry in ({"rp": "rp_zz", "corrupted": True}, {"rp": "rp_b2", "missingPart": "dish"}):
            with self.subTest(entry=entry):
                ok, _save, subkind, log = self._stage([entry])
                self.assertFalse(ok)
                self.assertEqual("staging", subkind)
                self.assertIn("rewindPointDamage: ", log)


class CommittedSpecTests(unittest.TestCase):
    def test_each_declaring_spec_patches_its_own_points(self):
        found = 0
        for name in corpus.scenario_names():
            fixture = load_toml(os.path.join(HARNESS_ROOT, "scenarios", name)).get("fixture", {})
            for entry in savepatch.declared_rewind_point_damage(fixture):
                found += 1
                with self.subTest(spec=name, rp=entry["rp"]):
                    base = os.path.join(HARNESS_ROOT, *fixture["saveTemplate"].split("/"))
                    if entry.get("corrupted"):
                        with open(os.path.join(base, "persistent.sfs"), "rb") as fh:
                            savepatch.apply_rewind_point_corrupted(
                                fh.read().decode("utf-8"), entry["rp"])
                    if entry.get("missingPart"):
                        path = os.path.join(base, "Parsek", "RewindPoints", entry["rp"] + ".sfs")
                        with open(path, "rb") as fh:
                            savepatch.apply_rewind_point_missing_part(
                                fh.read().decode("utf-8"), entry["missingPart"])
        self.assertGreater(found, 0, "no committed spec declares the key")


if __name__ == "__main__":
    unittest.main()
