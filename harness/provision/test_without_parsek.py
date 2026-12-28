"""The copy without Parsek (provision.py --without-parsek) and the verdict of tools/save_without_parsek.py."""

import os
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(os.path.dirname(HERE), "tools"))
import provision  # noqa: E402
import save_without_parsek as check  # noqa: E402

THREW = "error=Exception: FormatException: Input string was not in a correct format."


def _window(step, scene):
    return ["%s %s" % (step, s) for s in (
        "row=a compatible=False kspVersion=0.0.0.Parsek", "picked=True loadButton=True",
        "afterLoad popup=Confirmation Needed | Save is incompatible", "confirmed=True", "afterConfirm " + THREW,
        "afterConfirm scene=%s x" % scene)]


REFUSED = (["parsekLoaded=False"] + _window("menu1", "MAINMENU") + _window("menu2", "MAINMENU")
           + ["loadGame game=null", "spaceCenter scene=SPACECENTER x"] + _window("spaceCenterLoad", "SPACECENTER")
           + ["flight scene=FLIGHT x", "flightF9 " + THREW, "flightF9 scene=FLIGHT x", "done"])


class TakeParsekOutTests(unittest.TestCase):
    def test_everything_of_the_mod_leaves_gamedata_and_the_provisioners_files_stay(self):
        with tempfile.TemporaryDirectory() as root:
            ctx = provision.ProvisionContext(profile_name="p", pins={}, profile={"instanceDir": "automation/p"},
                                             umbrella_root=root, dry_run=False, repair=False,
                                             parsek_dll_override=None, without_parsek=True)
            for rel in ("Plugins/Parsek.dll", "Textures/a.png", "Parsek.version", "provision-manifest.json"):
                path = os.path.join(ctx.parsek_gamedata, *rel.split("/"))
                os.makedirs(os.path.dirname(path), exist_ok=True)
                open(path, "w").close()
            self.assertEqual(1, len(provision.parsek_dlls(ctx.instance_dir)))
            self.assertEqual({"kind": "absent"}, provision.phase_deploy(ctx))
            self.assertEqual([], provision.parsek_dlls(ctx.instance_dir))
            left = [n for _f, _d, names in os.walk(ctx.parsek_gamedata) for n in names]
            self.assertEqual(["provision-manifest.json"], left)
            self.assertTrue(os.path.isfile(os.path.join(ctx.instance_dir, ".without-parsek", "Plugins", "Parsek.dll")))

    def test_only_with_a_lease(self):
        with self.assertRaises(SystemExit):
            provision.main(["--profile", "stock-tree", "--without-parsek"])


class JudgeTests(unittest.TestCase):
    def test_refused_and_unchanged(self):
        self.assertEqual((0, []), check.judge(REFUSED, {"a": [], "b": ["changed persistent.loadmeta"]}, "b"))

    def test_a_list_file_rewritten_in_the_copy_that_kept_its_dates_is_wrong(self):
        self.assertEqual(1, check.judge(REFUSED, {"a": ["changed persistent.loadmeta"]}, "b")[0])

    def test_a_changed_save_is_wrong(self):
        self.assertEqual(1, check.judge(REFUSED, {"b": ["changed persistent.sfs"]}, "b")[0])

    def test_an_opened_save_is_wrong(self):
        for was, now in (("loadGame game=null", "loadGame game=LOADED"),
                         ("menu1 afterConfirm scene=MAINMENU x", "menu1 afterConfirm scene=SPACECENTER x")):
            self.assertEqual(1, check.judge([now if ln == was else ln for ln in REFUSED], {}, "b")[0], now)

    def test_a_step_that_is_missing_is_no_answer(self):
        for gone in REFUSED:
            if gone != "loadGame game=null" and THREW not in gone:
                self.assertEqual(2, check.judge([ln for ln in REFUSED if ln != gone], {}, "b")[0], gone)

    def test_a_window_that_never_came_is_no_answer(self):
        for step, scene in check.WINDOW_STEPS:
            for said in ("NO DIALOG", "ROW MISSING"):
                lines = [ln for ln in REFUSED if not ln.startswith(step + " ")]
                lines[-1:] = ["%s %s" % (step, said), "%s closed scene=%s x" % (step, scene), "done"]
                self.assertEqual(2, check.judge(lines, {}, "b")[0], step)

    def test_a_load_that_ends_in_its_own_scene_is_wrong(self):
        # Quickload ends in flight again, and the Load of the Space Center at the Space Center.
        for step in ("menu1", "menu2", "spaceCenterLoad", "flightF9"):
            lines = [ln for ln in REFUSED if not (ln.startswith(step + " ") and THREW in ln)]
            self.assertEqual(1, check.judge(lines, {}, "b")[0], step)

    def test_changes(self):
        self.assertEqual(["added c", "changed b", "gone a"], check.changes({"a": "1", "b": "1"}, {"b": "2", "c": "1"}))


if __name__ == "__main__":
    unittest.main()
