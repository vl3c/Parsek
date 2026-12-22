"""Unit tests for the pinned GameData-mod path (GT-8 closure, D17 persistent-rotation).

A profile ``[[optionalMods]]`` entry carrying ``pin = "<pins table>"`` is installed from
the shared artifact cache (content-addressed by the committed sha256, re-hashed on every
use) instead of being copied from the dev GameData. Pure cells over provlib, plus shell
cells over provision's INSTALL helper in a throwaway umbrella. Stdlib only, no network.
"""

import io
import os
import tempfile
import tomllib
import unittest
import zipfile

import provlib

HERE = os.path.dirname(os.path.abspath(__file__))


def _load(rel):
    with open(os.path.join(HERE, rel), "rb") as fh:
        return tomllib.load(fh)


def _zip(entries):
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w") as zf:
        for name, data in entries:
            if name.endswith("/"):
                zf.writestr(zipfile.ZipInfo(name), b"")
            else:
                zf.writestr(name, data)
    return buf.getvalue()


class OptionalModSourceDecisionTests(unittest.TestCase):

    def test_a_pin_wins_over_a_dev_copy_and_over_required(self):
        self.assertEqual(provlib.OPTIONAL_MOD_SOURCE_PINNED,
                         provlib.decide_optional_mod_source({"pin": "x", "required": True}, False))
        # A stale dev copy never shadows the pinned bytes.
        self.assertEqual(provlib.OPTIONAL_MOD_SOURCE_PINNED,
                         provlib.decide_optional_mod_source({"pin": "x"}, True))

    def test_unpinned_entries_keep_the_ec12_contract(self):
        self.assertEqual(provlib.OPTIONAL_MOD_SOURCE_DEV_COPY,
                         provlib.decide_optional_mod_source({"required": True}, True))
        self.assertEqual(provlib.OPTIONAL_MOD_SOURCE_ABORT,
                         provlib.decide_optional_mod_source({"required": True}, False))
        self.assertEqual(provlib.OPTIONAL_MOD_SOURCE_ABSENT,
                         provlib.decide_optional_mod_source({"required": False}, False))
        self.assertEqual(provlib.OPTIONAL_MOD_SOURCE_ABSENT,
                         provlib.decide_optional_mod_source({}, False))


class PinnedModPinTests(unittest.TestCase):

    GOOD = {"kind": "gamedata-mod", "gamedataFolders": ["PersistentRotation"],
            "downloadUrl": "https://host.invalid/x.zip", "sha256": "a" * 64}

    def test_a_good_pin_validates(self):
        self.assertIsNone(provlib.validate_pinned_mod_pin("x", self.GOOD))

    def test_missing_table_wrong_kind_and_bad_folders_are_refused(self):
        self.assertIn("no [x] table", provlib.validate_pinned_mod_pin("x", None))
        self.assertIn("kind", provlib.validate_pinned_mod_pin("x", dict(self.GOOD, kind="release")))
        for folders in ([], None, "PersistentRotation", ["a/b"], ["a\\b"], [".."], [""]):
            self.assertIsNotNone(
                provlib.validate_pinned_mod_pin("x", dict(self.GOOD, gamedataFolders=folders)),
                folders)

    def test_profile_pinned_mods_keeps_profile_order_and_skips_unpinned(self):
        prof = {"optionalMods": [
            {"name": "B", "pin": "b"}, {"name": "Dev", "required": False}, {"name": "A", "pin": "a"}]}
        self.assertEqual([("B", "b"), ("A", "a")], provlib.profile_pinned_mods(prof))
        self.assertEqual([], provlib.profile_pinned_mods({}))


class ProfilePinsAreFilledTests(unittest.TestCase):

    def test_no_profile_names_an_open_pin(self):
        # A profile whose zips have no URL or digest cannot be provisioned; this suite says
        # so before DOWNLOAD aborts EC-13.
        pins = _load("pins.toml")
        for name in sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml")):
            for _opt, key in provlib.profile_pinned_mods(_load("profiles/" + name)):
                pin = pins[key]
                with self.subTest(profile=name, pin=key):
                    for k in ("version", "downloadUrl", "sha256"):
                        self.assertFalse(provlib.is_open_pin(pin.get(k)), k)
                    self.assertFalse(any(provlib.is_open_pin(f) for f in pin["gamedataFolders"]))
                    self.assertIsNotNone(provlib.artifact_cache_key(pin["sha256"]))


class PinnedModArtifactTests(unittest.TestCase):

    def setUp(self):
        self.pins = _load("pins.toml")

    def test_modded_compat_fetches_every_pinned_zip_and_stock_minimal_none(self):
        mc = provlib.pinned_mod_artifacts(self.pins, _load("profiles/modded-compat.toml"))
        self.assertEqual(["persistentrotation", "spacetuxlibrary", "utilityweight", "picoport"],
                         [a.comp for a in mc])
        for a in mc:
            self.assertIsNotNone(provlib.artifact_cache_key(a.sha256), a.comp)
            self.assertTrue(a.url.startswith(("https://github.com/linuxgurugamer/",
                                              "https://github.com/yalov/")), a.url)
        self.assertEqual([], provlib.pinned_mod_artifacts(
            self.pins, _load("profiles/stock-minimal.toml")))

    def test_the_committed_pins_carry_the_operator_approved_digests(self):
        # Pinned on 2026-09-26 from the one approved download of each zip; a pin move
        # must be a deliberate edit of this cell too.
        self.assertEqual("f455e527cc3618cfd36c9fe1d80d0697edf8af45a9adf914f2c8e510e169121b",
                         self.pins["persistentrotation"]["sha256"])
        self.assertEqual("e916b6907e8310e08baa49532d04f92068864cb38b93afd664bf712b190197f1",
                         self.pins["spacetuxlibrary"]["sha256"])
        self.assertEqual(["PersistentRotation"], self.pins["persistentrotation"]["gamedataFolders"])
        self.assertEqual(["SpaceTuxLibrary"], self.pins["spacetuxlibrary"]["gamedataFolders"])

    def test_the_mod_part_pins_carry_the_ckan_meta_digests(self):
        # Pinned on 2026-11-26 from the one approved download of each zip, each hashing to
        # the CKAN-meta record's sha256 (UtilityWeight-2.0.0.ckan, PicoPort-0.1.6.4.ckan).
        self.assertEqual("868549f7c6b2a39bfa0a965879317ce0d67dd0c840e14e1d9356269dfbe8b96a",
                         self.pins["utilityweight"]["sha256"])
        self.assertEqual("e3f44c6c39229a16ef6a5d0a064cc45134b036dad3c1cd68502735e5939233d9",
                         self.pins["picoport"]["sha256"])
        self.assertEqual(["UtilityWeight"], self.pins["utilityweight"]["gamedataFolders"])
        self.assertEqual(["SHED"], self.pins["picoport"]["gamedataFolders"])

    def test_the_realchute_pin_carries_the_ckan_meta_digest(self):
        # Pinned on 2026-12-20 from the one download of the zip, which hashed to the
        # CKAN-meta record's sha256 (RealChute-v1.4.10.1.ckan); the whole RealChute
        # folder is installed, Patches included (todo REALCHUTE-SUPPORT).
        self.assertEqual("8204d2f98e2e73a9f525b4b613f211be9e329cb4a89d0259557859f1f0292070",
                         self.pins["realchute"]["sha256"])
        self.assertEqual(["RealChute"], self.pins["realchute"]["gamedataFolders"])
        self.assertEqual("1.4.10.1", self.pins["realchute"]["version"])

    def test_only_modded_realchute_pins_realchute(self):
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = [n for n in names
                   if any(o.get("pin") == "realchute"
                          for o in _load("profiles/" + n).get("optionalMods", []))]
        self.assertEqual(["modded-realchute.toml"], holders)

    def test_the_outer_planets_pin_carries_the_owners_download(self):
        # Pinned on 2026-12-21 from the download hashed on the owner's PC; one zip, three
        # folders, the texture pack CTTP bundled (so no pin of its own).
        pin = self.pins["outerplanetsmod"]
        self.assertEqual("2.2.12", pin["version"])
        self.assertEqual("092805fb869c9984e7c469b7a3fc432fff4e07f2e6d44615e49c4523afac561e",
                         pin["sha256"])
        self.assertEqual(["OPM", "CTTP", "Nereid"], pin["gamedataFolders"])
        self.assertNotIn("communityterraintexturepack", self.pins)

    def test_only_modded_planets_pins_the_planet_pack(self):
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = [n for n in names
                   if any(o.get("pin") == "outerplanetsmod"
                          for o in _load("profiles/" + n).get("optionalMods", []))]
        self.assertEqual(["modded-planets.toml"], holders)

    def test_both_modded_profiles_pin_the_mod_parts(self):
        for prof in ("profiles/modded-compat.toml", "profiles/modded-restock.toml",
                     "profiles/modded-realchute.toml", "profiles/modded-planets.toml"):
            opts = {o["name"]: o for o in _load(prof)["optionalMods"]}
            self.assertEqual("utilityweight", opts["UtilityWeight"]["pin"], prof)
            self.assertEqual("picoport", opts["PicoPort"]["pin"], prof)
            self.assertTrue(opts["UtilityWeight"]["required"], prof)
            self.assertTrue(opts["PicoPort"]["required"], prof)

    def test_every_profile_pin_resolves_to_a_valid_table(self):
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        self.assertIn("modded-restock.toml", names)
        for name in names:
            for opt_name, key in provlib.profile_pinned_mods(_load("profiles/" + name)):
                self.assertIsNone(provlib.validate_pinned_mod_pin(key, self.pins.get(key)),
                                  "%s: %s -> %s" % (name, opt_name, key))

    def test_modded_compat_persistent_rotation_is_required_and_pinned(self):
        opts = {o["name"]: o for o in _load("profiles/modded-compat.toml")["optionalMods"]}
        self.assertEqual(True, opts["PersistentRotation"]["required"])
        self.assertEqual("persistentrotation", opts["PersistentRotation"]["pin"])
        self.assertEqual(True, opts["SpaceTuxLibrary"]["required"])
        self.assertEqual("spacetuxlibrary", opts["SpaceTuxLibrary"]["pin"])

    def test_all_pinned_artifacts_adds_gamedata_mods_after_the_stack(self):
        comps = [a.comp for a in provlib.all_pinned_artifacts(self.pins)]
        self.assertEqual(["krpc", "krpc_mechjeb", "mechjeb2"], comps[:3])
        self.assertIn("persistentrotation", comps)
        self.assertIn("spacetuxlibrary", comps)

    def test_the_cache_seeder_takes_a_pinned_mod_zip(self):
        sha = self.pins["persistentrotation"]["sha256"]
        plan = provlib.plan_cache_seed(self.pins, {"x/whatever.zip": sha, "x/other": "b" * 64}, [])
        self.assertEqual([("x/whatever.zip", sha, "persistentrotation", "copy")],
                         [(e.source, e.sha256, e.comp, e.action) for e in plan])

    def test_the_action_plan_names_the_pinned_install_only_where_declared(self):
        mc = provlib.build_action_plan(self.pins, _load("profiles/modded-compat.toml"))
        pinned = [a.detail for a in mc if "pinned optional mod" in a.detail]
        self.assertEqual(4, len(pinned))
        self.assertTrue(any("GameData/PersistentRotation" in d for d in pinned))
        sm = provlib.build_action_plan(self.pins, _load("profiles/stock-minimal.toml"))
        self.assertFalse(any("pinned optional mod" in a.detail for a in sm))


class PinnedModZipPlanTests(unittest.TestCase):

    def test_declared_folders_land_as_is_and_everything_else_is_skipped(self):
        names = [
            "GameData/PersistentRotation/",
            "GameData/PersistentRotation/Plugins/PersistentRotationUpgraded.dll",
            "GameData/PersistentRotation/README.md",
            "GameData/Other/Plugins/x.dll",
            "README.md",
            "GameData/PersistentRotation",
        ]
        self.assertEqual(
            [("GameData/PersistentRotation/Plugins/PersistentRotationUpgraded.dll",
              "GameData/PersistentRotation/Plugins/PersistentRotationUpgraded.dll"),
             ("GameData/PersistentRotation/README.md", "GameData/PersistentRotation/README.md")],
            provlib.plan_pinned_mod_install(names, ["PersistentRotation"]))

    def test_a_bare_rooted_zip_is_wrapped_under_gamedata(self):
        self.assertEqual(
            [("SpaceTuxLibrary/Plugins/KSP_Log.dll", "GameData/SpaceTuxLibrary/Plugins/KSP_Log.dll")],
            provlib.plan_pinned_mod_install(["SpaceTuxLibrary/Plugins/KSP_Log.dll"], ["SpaceTuxLibrary"]))

    def test_folder_match_is_exact(self):
        self.assertEqual([], provlib.plan_pinned_mod_install(
            ["GameData/PersistentRotationX/a.dll", "GameData/persistentrotation/a.dll"],
            ["PersistentRotation"]))

    def test_an_entry_that_leaves_its_declared_folder_is_refused(self):
        names = [
            "GameData/PersistentRotation/../kRPC/x.dll",      # stays under GameData, wrong mod
            "GameData/PersistentRotation/../../evil.dll",     # escapes GameData
            "GameData/PersistentRotation/./Plugins/a.dll",
            "GameData/PersistentRotation//Plugins/a.dll",
            "PersistentRotation/Plugins/../../Squad/b.cfg",
            "GameData/PersistentRotation/Plugins/ok.dll",
        ]
        self.assertEqual(
            [("GameData/PersistentRotation/Plugins/ok.dll", "GameData/PersistentRotation/Plugins/ok.dll")],
            provlib.plan_pinned_mod_install(names, ["PersistentRotation"]))

    def test_the_folder_guard_cell_by_cell(self):
        ok = provlib.pinned_mod_entry_stays_in_folder
        self.assertTrue(ok("PR/Plugins/a.dll", ["PR"]))
        self.assertTrue(ok("PR/a..b.dll", ["PR"]))    # dots inside a name are fine
        for bad in ("PR/../kRPC/x", "PR/..", "../PR/a", "PR/./a", "PR//a", "/PR/a",
                    "C:/PR/a", "PR", "Other/a", "", None):
            self.assertFalse(ok(bad, ["PR"]), bad)


class PinnedModInstallShellTests(unittest.TestCase):
    """provision._install_pinned_mods and the DOWNLOAD / CLONE hooks, in a throwaway
    umbrella. Only the network (``provision._download``) and CACHE_DIR are redirected."""

    def setUp(self):
        import provision
        self.provision = provision
        self.tmp = tempfile.TemporaryDirectory()
        self.um = self.tmp.name
        os.makedirs(os.path.join(self.um, "Kerbal Space Program", "GameData"))
        self.saved_cache_dir = provision.CACHE_DIR
        self.saved_download = provision._download
        provision.CACHE_DIR = os.path.join(self.um, "wt-cache")
        self.downloads = []

        def no_download(ctx, url):
            self.downloads.append(url)
            return None

        provision._download = no_download
        self.zip = _zip([
            ("GameData/PR/", b""),
            ("GameData/PR/Plugins/PR.dll", b"dll-bytes"),
            ("GameData/PR/PR.version", b"{}"),
            ("README.txt", b"root file"),
        ])
        self.sha = provision.sha256_bytes(self.zip)
        self.pins = {"pr": {"kind": "gamedata-mod", "version": "1.0", "gamedataFolders": ["PR"],
                            "downloadUrl": "https://host.invalid/pr-1.0.zip", "sha256": self.sha}}
        self.profile = {"instanceDir": "automation/test", "baseInstall": "Kerbal Space Program",
                        "optionalMods": [{"name": "PR", "required": True, "pin": "pr"}]}

    def tearDown(self):
        self.provision.CACHE_DIR = self.saved_cache_dir
        self.provision._download = self.saved_download
        self.tmp.cleanup()

    def _ctx(self, dry_run=False):
        return self.provision.ProvisionContext(
            profile_name="t", pins=self.pins, profile=self.profile, umbrella_root=self.um,
            dry_run=dry_run, repair=False, parsek_dll_override=None)

    def _seed(self, data):
        d = os.path.join(self.um, "automation", ".artifact-cache")
        os.makedirs(d, exist_ok=True)
        with open(os.path.join(d, self.sha), "wb") as fh:
            fh.write(data)

    def _inst(self, *parts):
        return os.path.join(self.um, "automation", "test", "GameData", *parts)

    def test_extracts_the_declared_folder_from_the_cache_and_records_its_tree_hash(self):
        self._seed(self.zip)
        stale = self._inst("PR", "Plugins", "Stale.dll")
        os.makedirs(os.path.dirname(stale))
        with open(stale, "wb") as fh:
            fh.write(b"old")
        ctx = self._ctx()
        self.provision._install_pinned_mods(ctx)
        self.assertFalse(ctx.aborted, ctx.abort_reason)
        with open(self._inst("PR", "Plugins", "PR.dll"), "rb") as fh:
            self.assertEqual(b"dll-bytes", fh.read())
        self.assertFalse(os.path.exists(stale), "the stale folder must be cleared first")
        self.assertFalse(os.path.exists(self._inst("README.txt")))
        rec = ctx.pinned_mods["PR"]
        self.assertEqual(("pr", "1.0", self.sha), (rec["pin"], rec["version"], rec["sha256"]))
        self.assertEqual(self.provision._content_tree_hash(self._inst("PR"), ctx), rec["treeHash"])
        self.assertTrue(any("re-hash" in l and "OK" in l for l in ctx.log_lines))

    def test_one_zip_with_several_folders_installs_each_and_records_each(self):
        # Outer Planets Mod's shape: three declared folders beside bundled mods the profile
        # sources elsewhere, which stay in the zip.
        self.zip = _zip([
            ("GameData/OPM/OPM.cfg", b"opm"),
            ("GameData/CTTP/tex/a.dds", b"dds"),
            ("GameData/Nereid/n.cfg", b"nereid"),
            ("GameData/ModuleManager.4.2.2.dll", b"bundled mm"),
            ("GameData/Kopernicus/k.cfg", b"bundled kopernicus"),
        ])
        self.sha = self.provision.sha256_bytes(self.zip)
        self.pins["pr"].update(sha256=self.sha, gamedataFolders=["OPM", "CTTP", "Nereid"])
        self._seed(self.zip)
        ctx = self._ctx()
        self.provision._install_pinned_mods(ctx)
        self.assertFalse(ctx.aborted, ctx.abort_reason)
        self.assertEqual(["CTTP", "Nereid", "OPM"], sorted(os.listdir(self._inst())))
        self.assertEqual(["CTTP", "Nereid", "OPM"], sorted(ctx.pinned_mods))
        for folder, rec in ctx.pinned_mods.items():
            self.assertEqual(self.provision._content_tree_hash(self._inst(folder), ctx),
                             rec["treeHash"], folder)

    def test_a_corrupt_cache_entry_aborts_ec3_and_extracts_nothing(self):
        self._seed(b"not the pinned bytes")
        ctx = self._ctx()
        self.provision._install_pinned_mods(ctx)
        self.assertTrue(ctx.aborted)
        self.assertIn("EC-3", ctx.abort_reason)
        self.assertFalse(os.path.exists(self._inst("PR")))

    def test_an_absent_cache_entry_aborts_ec4(self):
        ctx = self._ctx()
        self.provision._install_pinned_mods(ctx)
        self.assertTrue(ctx.aborted)
        self.assertIn("EC-4", ctx.abort_reason)

    def test_dry_run_writes_nothing(self):
        ctx = self._ctx(dry_run=True)
        self.provision._install_pinned_mods(ctx)
        self.assertFalse(ctx.aborted)
        self.assertFalse(os.path.exists(self._inst("PR")))
        self.assertTrue(any("would extract pinned mod PR" in l for l in ctx.log_lines))

    def test_download_takes_the_pinned_zip_from_the_cache_without_a_download(self):
        self._seed(self.zip)
        self.pins.update({
            "krpc": {"releaseZipUrl": "OPEN", "releaseZipSha256": "OPEN"},
            "krpc_mechjeb": {"downloadUrl": "OPEN", "releaseZipSha256": "OPEN"},
            "mechjeb2": {"downloadUrl": "OPEN", "sha256": "OPEN"},
        })
        ctx = self._ctx(dry_run=True)
        self.provision.phase_download(ctx)
        self.assertTrue(any("pr release zip" in l and "cache-hit" in l for l in ctx.log_lines),
                        ctx.log_lines)
        self.assertEqual([], self.downloads)

    def test_download_refuses_an_unusable_pin_before_fetching(self):
        self.pins["pr"]["kind"] = "release"
        ctx = self._ctx()
        self.provision.phase_download(ctx)
        self.assertTrue(ctx.aborted)
        self.assertIn("EC-13", ctx.abort_reason)
        self.assertEqual([], self.downloads)

    def test_clone_never_looks_a_pinned_required_mod_up_in_the_dev_gamedata(self):
        ctx = self._ctx(dry_run=True)
        self.provision.phase_clone(ctx)
        self.assertFalse(ctx.aborted, ctx.abort_reason)
        self.assertTrue(any("optional mod PR pinned" in l for l in ctx.log_lines))


if __name__ == "__main__":
    unittest.main()
