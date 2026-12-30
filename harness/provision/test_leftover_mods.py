"""Mods an instance still holds after they were taken out of its profile (EC-17).

Pure cells pin which GameData entries count; shell cells drive the refusal and
``--check-leftovers`` over a temp umbrella. Nothing here runs KSP or touches a real install.

    python -m unittest discover -s harness/provision
"""

import os
import tempfile
import tomllib
import unittest
from unittest import mock

import provision  # first: it puts harness/lib on the path
import provlib

HERE = os.path.dirname(os.path.abspath(__file__))
PROFILES_DIR = os.path.join(HERE, "profiles")

PINS = {
    "spacey_lifters": {"gamedataFolders": ["SpaceY/SpaceYLifters", "SpaceY/SpaceYCorp"]},
    "spacey_expanded": {"gamedataFolders": ["SpaceY/SpaceYExpanded"]},
    "spec": {"gamedataFolders": ["Spec", "SpecLib.dll"]},
}


def _load(path):
    with open(path, "rb") as fh:
        return tomllib.load(fh)


def _leftovers(profile, tree, pins=PINS):
    """``tree``: the paths on disk that hold something KSP loads."""
    tops = sorted({p.split("/")[0] for p in tree})
    on_disk = lambda rel: any(p == rel or p.startswith(rel + "/") for p in tree)
    return provlib.leftover_gamedata_entries(pins, profile, tops, on_disk, on_disk)


class LeftoverEntryTests(unittest.TestCase):

    PROFILE = {"devSourcedMods": ["000_Harmony", "ModuleManager.4.2.3.dll"],
               "optionalMods": [{"name": "Spec", "pin": "spec"}, {"name": "FromDev"},
                                {"name": "OwnFolder", "repoFolder": "gamedata/OwnFolder"},
                                {"name": "SpaceY", "pin": "spacey_lifters"}]}

    def test_everything_the_profile_places_is_named(self):
        tree = ["000_Harmony", "ModuleManager.4.2.3.dll", "spec", "SpecLib.dll", "FromDev", "OwnFolder",
                "SpaceY/SpaceYLifters", "SpaceY/SpaceYCorp", "Squad", "SquadExpansion",
                "kRPC", "MechJeb2", "Parsek"]
        self.assertEqual(_leftovers(self.PROFILE, tree), [])

    def test_a_mod_taken_out_and_an_older_module_manager_are_left_over(self):
        self.assertEqual(
            _leftovers(self.PROFILE, ["000_Harmony", "ProbesBeforeCrew", "ModuleManager.4.2.1.dll"]),
            ["ModuleManager.4.2.1.dll", "ProbesBeforeCrew"])

    def test_a_pin_taken_out_of_a_shared_folder_is_left_over(self):
        self.assertEqual(_leftovers(self.PROFILE, ["SpaceY/SpaceYLifters", "SpaceY/SpaceYExpanded"]),
                         ["SpaceY/SpaceYExpanded"])

    def test_what_a_mod_writes_into_a_shared_folder_is_not(self):
        self.assertEqual(_leftovers(self.PROFILE, ["SpaceY/SpaceYLifters", "SpaceY/Unpacked"]), [])

    def test_a_shared_folder_nobody_names_any_more_is_left_over_whole(self):
        self.assertEqual(_leftovers({"devSourcedMods": []}, ["SpaceY/SpaceYExpanded"]), ["SpaceY"])

    def test_no_committed_profile_calls_its_own_mods_left_over(self):
        pins = _load(os.path.join(HERE, "pins.toml"))
        for name in sorted(os.listdir(PROFILES_DIR)):
            if name.endswith(".toml"):
                profile = _load(os.path.join(PROFILES_DIR, name))
                tree = sorted(provlib.profile_gamedata_entries(pins, profile))
                self.assertEqual(_leftovers(profile, tree, pins), [], name)

    def test_a_stock_minimal_copy_turned_stock_tree_is_caught(self):
        pins = _load(os.path.join(HERE, "pins.toml"))
        before, after = (_load(os.path.join(PROFILES_DIR, n + ".toml"))
                         for n in ("stock-minimal", "stock-tree"))
        tree = sorted(provlib.profile_gamedata_entries(pins, before))
        self.assertIn("probesbeforecrew", _leftovers(after, tree, pins))


class LeftoverShellTests(unittest.TestCase):

    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self._tmp.cleanup)
        self.um = self._tmp.name
        self.profiles = os.path.join(self.um, "profiles")
        os.makedirs(self.profiles)
        with open(os.path.join(self.profiles, "stock-minimal.toml"), "w") as fh:
            fh.write('name = "stock-minimal"\ninstanceDir = "automation/stock-minimal"\n'
                     'devSourcedMods = ["000_Harmony"]\n')
        patcher = mock.patch("builtins.print")
        self.printed = patcher.start()
        self.addCleanup(patcher.stop)

    def _file(self, slot, rel):
        path = os.path.join(self.um, "automation", slot, "GameData", *rel.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as fh:
            fh.write(b"x")
        return path

    def _ctx(self, **kw):
        return provision.ProvisionContext(
            profile_name="stock-minimal", pins=PINS,
            profile=_load(os.path.join(self.profiles, "stock-minimal.toml")), umbrella_root=self.um,
            dry_run=kw.pop("dry_run", True), repair=False, parsek_dll_override=None, **kw)

    def _lines(self):
        return [str(c.args[0]) for c in self.printed.call_args_list if c.args]

    def test_the_run_stops_before_any_other_phase_and_deletes_nothing(self):
        for dry_run in (True, False):
            left = self._file("stock-minimal", "ProbesBeforeCrew/tree.cfg")
            ctx = self._ctx(dry_run=dry_run)
            with mock.patch.object(provision, "phase_preflight"), \
                    mock.patch.object(provision, "phase_pin") as pin:
                self.assertEqual(provision._run_phases(ctx), 2)
            pin.assert_not_called()
            self.assertTrue(ctx.abort_reason.startswith("EC-17 "), ctx.abort_reason)
            self.assertIn("GameData/ProbesBeforeCrew", ctx.abort_reason)
            self.assertTrue(os.path.isfile(left))

    def test_folders_without_anything_ksp_loads_do_not_stop_it(self):
        self._file("stock-minimal", "000_Harmony/0Harmony.dll")
        self._file("stock-minimal", "ScattererAtmosphereCache/a.half")
        self._file("stock-minimal", "Gone/PluginData/settings.cfg")
        self._file("stock-minimal", "ModuleManager.ConfigCache")
        ctx = self._ctx()
        self.assertTrue(provision._refuse_gamedata_leftovers(ctx))
        self.assertFalse(ctx.aborted)

    def test_a_copy_that_does_not_exist_yet_has_none(self):
        self.assertTrue(provision._refuse_gamedata_leftovers(self._ctx()))

    def test_check_leftovers_names_every_copy_and_what_it_cannot_judge(self):
        self._file("stock-minimal", "000_Harmony/0Harmony.dll")
        self._file("stock-minimal-2", "CommunityTechTree/tree.cfg")
        self._file("modded-elsewhere", "X/x.dll")
        self.assertEqual(provision.check_leftovers(self.um, PINS, self.profiles), 1)
        text = "\n".join(self._lines())
        self.assertIn("stock-minimal: none", text)
        self.assertIn("stock-minimal-2: GameData/CommunityTechTree", text)
        self.assertIn("modded-elsewhere: not checked", text)
        self.assertIn("checked=2 with-leftovers=1", text)
        self.assertEqual(provision.check_leftovers(self.um, PINS, self.profiles, "stock-tree"), 0)


if __name__ == "__main__":
    unittest.main()
