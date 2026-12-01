"""CLONE's shared asset files (design CLONE "Shared asset files").

Pure cells pin which KSP data dir files are shared and the relink decision;
shell cells drive the copy and the relink pass over a temp umbrella. Nothing
here runs KSP or touches a real install.

    python -m unittest discover -s harness/provision
"""

import os
import tempfile
import unittest
from unittest import mock

import provision
import provlib


class SharedAssetPredicateTests(unittest.TestCase):

    def test_unity_asset_files_are_shared(self):
        for name in ("sharedassets0.assets", "sharedassets9.assets.resS", "sharedassets5.resource",
                     "resources.assets", "resources.assets.resS", "resources.resource",
                     "level0", "level12.resS", "globalgamemanagers", "globalgamemanagers.assets"):
            self.assertTrue(provlib.ksp_data_file_is_shared_asset(name), name)

    def test_mutable_or_small_entries_stay_copies(self):
        for name in ("boot.config", "app.info", "Managed", "Plugins", "Resources",
                     "sharedassets0.assets.parsek-link-tmp", "level", "levelX", "mylevel0",
                     "Managed/Assembly-CSharp.dll", "Managed\\level0", ""):
            self.assertFalse(provlib.ksp_data_file_is_shared_asset(name), name)

    def test_relink_decision(self):
        self.assertEqual(provlib.decide_shared_asset_relink(True, True, None), "already-linked")
        self.assertEqual(provlib.decide_shared_asset_relink(False, False, None), "differs")
        self.assertEqual(provlib.decide_shared_asset_relink(False, True, False), "differs")
        self.assertEqual(provlib.decide_shared_asset_relink(False, True, None), "differs")
        self.assertEqual(provlib.decide_shared_asset_relink(False, True, True), "link")


def _write(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as fh:
        fh.write(data)


def _read(path):
    with open(path, "rb") as fh:
        return fh.read()


def _ctx(um):
    return provision.ProvisionContext(
        profile_name="stock-minimal", pins={}, profile={"instanceDir": "automation/stock-minimal"},
        umbrella_root=um, dry_run=False, repair=False, parsek_dll_override=None, copy=1)


@unittest.skipUnless(hasattr(os, "link"), "needs os.link")
class SharedAssetShellTests(unittest.TestCase):

    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.um = self._tmp.name
        self.dev = os.path.join(self.um, "Kerbal Space Program")
        self.dev_data = os.path.join(self.dev, "KSP_x64_Data")
        _write(os.path.join(self.dev_data, "sharedassets0.assets"), b"A" * 64)
        _write(os.path.join(self.dev_data, "level0"), b"L" * 32)
        _write(os.path.join(self.dev_data, "boot.config"), b"cfg")
        _write(os.path.join(self.dev_data, "Managed", "Assembly-CSharp.dll"), b"dll")
        self.ctx = _ctx(self.um)
        self.inst_data = os.path.join(self.ctx.instance_dir, "KSP_x64_Data")
        self._print = mock.patch("builtins.print")
        self._print.start()

    def tearDown(self):
        self._print.stop()
        self._tmp.cleanup()

    def _clone(self):
        return provision._copy_dir(self.ctx, self.dev_data, self.inst_data,
                                   skip_top=provlib.ksp_data_entry_is_junction,
                                   link_top_file=provlib.ksp_data_file_is_shared_asset)

    def _same(self, name):
        return os.path.samefile(os.path.join(self.dev_data, name), os.path.join(self.inst_data, name))

    def test_clone_links_shared_assets_and_copies_the_rest(self):
        files, total = self._clone()
        self.assertTrue(self._same("sharedassets0.assets"))
        self.assertTrue(self._same("level0"))
        self.assertFalse(self._same("boot.config"))
        self.assertFalse(os.path.samefile(os.path.join(self.dev_data, "Managed", "Assembly-CSharp.dll"),
                                          os.path.join(self.inst_data, "Managed", "Assembly-CSharp.dll")))
        self.assertEqual((files, total), (2, 6))
        self.assertTrue(any("hard-linked=2 bytes=96" in l for l in self.ctx.log_lines), self.ctx.log_lines)

    def test_a_second_clone_over_links_never_writes_into_the_dev_install(self):
        self._clone()
        _write(os.path.join(self.dev_data, "boot.config"), b"cfg2")
        self._clone()
        self.assertEqual(_read(os.path.join(self.dev_data, "sharedassets0.assets")), b"A" * 64)
        self.assertTrue(self._same("sharedassets0.assets"))
        self.assertEqual(_read(os.path.join(self.inst_data, "boot.config")), b"cfg2")

    def test_copy_one_over_a_link_replaces_the_name_not_the_shared_file(self):
        self._clone()
        other = os.path.join(self.um, "other.bin")
        _write(other, b"Z" * 8)
        provision._copy_one(other, os.path.join(self.inst_data, "sharedassets0.assets"))
        self.assertEqual(_read(os.path.join(self.dev_data, "sharedassets0.assets")), b"A" * 64)
        self.assertEqual(_read(os.path.join(self.inst_data, "sharedassets0.assets")), b"Z" * 8)

    def test_a_read_only_linked_name_is_still_replaced(self):
        import stat
        self._clone()
        linked = os.path.join(self.inst_data, "level0")
        os.chmod(linked, stat.S_IREAD)
        try:
            self._clone()
            self.assertTrue(self._same("level0"))
            self.assertEqual(_read(os.path.join(self.dev_data, "level0")), b"L" * 32)
        finally:
            os.chmod(os.path.join(self.dev_data, "level0"), stat.S_IWRITE | stat.S_IREAD)

    def test_link_failure_falls_back_to_a_copy(self):
        with mock.patch.object(provision.os, "link", side_effect=OSError("cross-device")):
            self._clone()
        self.assertFalse(self._same("sharedassets0.assets"))
        self.assertEqual(_read(os.path.join(self.inst_data, "sharedassets0.assets")), b"A" * 64)

    def _old_style_copy(self):
        for name in ("sharedassets0.assets", "level0", "boot.config"):
            _write(os.path.join(self.inst_data, name), _read(os.path.join(self.dev_data, name)))

    def test_relink_converts_identical_copies(self):
        self._old_style_copy()
        counts = provision._relink_shared_assets(self.ctx)
        self.assertEqual((counts["link"], counts["already-linked"], counts["failed"]), (2, 0, 0))
        self.assertEqual(counts["bytes-freed"], 96)
        self.assertTrue(self._same("sharedassets0.assets"))
        self.assertTrue(self._same("level0"))
        self.assertFalse(self._same("boot.config"))
        self.assertFalse(os.path.exists(os.path.join(self.inst_data, "level0.parsek-link-tmp")))
        again = provision._relink_shared_assets(self.ctx)
        self.assertEqual((again["link"], again["already-linked"]), (0, 2))

    def test_relink_leaves_a_differing_copy_alone(self):
        self._old_style_copy()
        _write(os.path.join(self.inst_data, "level0"), b"M" * 32)
        counts = provision._relink_shared_assets(self.ctx)
        self.assertEqual((counts["link"], counts["differs"]), (1, 1))
        self.assertFalse(self._same("level0"))
        self.assertEqual(_read(os.path.join(self.inst_data, "level0")), b"M" * 32)

    def test_relink_failure_keeps_the_copy(self):
        self._old_style_copy()
        with mock.patch.object(provision.os, "replace", side_effect=PermissionError("in use")):
            counts = provision._relink_shared_assets(self.ctx)
        self.assertEqual(counts["failed"], 2)
        self.assertEqual(_read(os.path.join(self.inst_data, "level0")), b"L" * 32)
        self.assertFalse(self._same("level0"))
        self.assertFalse(os.path.exists(os.path.join(self.inst_data, "level0.parsek-link-tmp")))

    def test_relink_counts_a_missing_instance_file(self):
        counts = provision._relink_shared_assets(self.ctx)
        self.assertEqual(counts["missing"], 2)

    def test_free_space_estimate_excludes_linked_files(self):
        self.assertEqual(provision._shared_asset_bytes(self.dev_data), 96)


if __name__ == "__main__":
    unittest.main()
