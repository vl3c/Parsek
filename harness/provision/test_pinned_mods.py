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

    def test_a_bare_dll_name_is_a_valid_entry(self):
        self.assertIsNone(provlib.validate_pinned_mod_pin(
            "x", dict(self.GOOD, gamedataFolders=["TweakScale", "999_Scale_Redist.dll"])))

    def test_profile_pinned_mods_keeps_profile_order_and_skips_unpinned(self):
        prof = {"optionalMods": [
            {"name": "B", "pin": "b"}, {"name": "Dev", "required": False}, {"name": "A", "pin": "a"}]}
        self.assertEqual([("B", "b"), ("A", "a")], provlib.profile_pinned_mods(prof))
        self.assertEqual([], provlib.profile_pinned_mods({}))


class PinnedModConflictTests(unittest.TestCase):
    """Every GameData entry has one owner: a folder bundled in two zips is installed from
    one pin only, and no pin replaces a dev-sourced mod, the stack or the stock payload."""

    @staticmethod
    def _run(folders_by_pin, dev=(), opts=()):
        pins = {k: {"kind": "gamedata-mod", "gamedataFolders": v} for k, v in folders_by_pin.items()}
        prof = {"devSourcedMods": list(dev),
                "optionalMods": list(opts) + [{"name": k, "pin": k} for k in folders_by_pin]}
        return provlib.pinned_mod_conflicts(pins, prof)

    def test_disjoint_pins_do_not_clash(self):
        self.assertEqual([], self._run({"a": ["A", "x.dll"], "b": ["B"]}, dev=["C"]))

    def test_a_folder_declared_by_two_pins_is_named_with_both(self):
        got = self._run({"a": ["A", "SystemHeat"], "b": ["systemheat"]})
        self.assertEqual(1, len(got))
        self.assertIn("GameData/systemheat of pin [b]", got[0])
        self.assertIn("pin [a]", got[0])

    def test_a_dev_sourced_copy_is_never_overwritten(self):
        got = self._run({"a": ["B9PartSwitch"]}, dev=["B9PartSwitch"])
        self.assertEqual(1, len(got))
        self.assertIn("devSourcedMods", got[0])
        self.assertEqual(1, len(self._run({"a": ["Old"]}, opts=[{"name": "Old", "required": False}])))

    def test_the_stack_and_the_stock_payload_are_never_overwritten(self):
        for folder in ("Squad", "SquadExpansion", "kRPC", "MechJeb2", "Parsek"):
            self.assertEqual(1, len(self._run({"a": [folder]})), folder)

    def test_no_committed_profile_clashes(self):
        pins = _load("pins.toml")
        for name in sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml")):
            self.assertEqual([], provlib.pinned_mod_conflicts(pins, _load("profiles/" + name)), name)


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
        self.assertEqual(["OPM", "CTTP"], pin["gamedataFolders"])
        self.assertNotIn("communityterraintexturepack", self.pins)

    def test_the_part_mod_pins_carry_the_owners_downloads(self):
        # Pinned on 2026-12-21 from the downloads hashed on the owner's PC, each hashing to
        # CKAN's recorded digest. Shared folders the packs bundle belong to one pin each.
        want = {
            "tweakscale_rescaled": ("3.3.2.1", "669199d6ec88eab5335ee96fc0066c6ac035edc332e079c627c636078847d38d",
                                    ["TweakScale", "TSSafetyNet", "999_Scale_Redist.dll"]),
            "stationpartsexpansionredux": ("2.0.11", "280645b70c3a93dd62ec8874608904e16fc5e2a3309452a096f1a88b103962c3",
                                           ["StationPartsExpansionRedux"]),
            "systemheat": ("0.9.1", "0f1698b53664dc77ec4d8f63e34c6aa9249432955a652e987d5031145a7a878d",
                           ["SystemHeat"]),
            "nearfutureelectrical": ("2.0.1", "f57098df49448d130b1500a8f0eeae4117cfc3510796b1d1a44e16a7466a5aa1",
                                     ["NearFutureElectrical", "CommunityResourcePack", "DynamicBatteryStorage"]),
            "nearfuturesolar": ("1.3.3", "4dab8ed0b69bad969a75e89668a95ddc912b7618c7de5f6e87fe570adba6c4df",
                                ["NearFutureSolar"]),
            "nearfuturepropulsion": ("1.3.6", "fa2248d698032dbcebce31a00cdd23833950ba378485369b569bcebc033763f8",
                                     ["NearFuturePropulsion"]),
            "nearfuturespacecraft": ("1.4.6", "d187b4cca119d7e6a1e8afa37e1644c4ea529d51c3672241e5b697a487afaa5c",
                                     ["NearFutureSpacecraft", "NearFutureProps"]),
            "nearfutureconstruction": ("1.3.3", "306bbfabe7aaa93bfc35b99c2a997bf9c45f6b268cacc8fdb862f7b224b789c2",
                                       ["NearFutureConstruction"]),
            "nearfuturelaunchvehicles": ("2.2.2", "c1787124ba17e9aa04d0a33cd328f4bab893d29b30c2f2dff0ad7037cf481894",
                                         ["NearFutureLaunchVehicles", "DeployableEngines"]),
            "nearfutureaeronautics": ("2.1.2", "af96cbe643a2039819eb0a650ff55f972869fa20548d34450631114c954fbc24",
                                      ["NearFutureAeronautics", "WildBlueIndustries"]),
            "nearfutureexploration": ("1.1.3", "b4560cbeb7b9e2695bde45f5e27b193af066a82f155857e85948d2ffb60a03b1",
                                      ["NearFutureExploration"]),
            "dmagicorbitalscience": ("1.4.3", "a648deee718e84cab673f8b9b8db0a65f90aeceeaa9954f40de0da0eebbadbe9",
                                     ["DMagicOrbitalScience"]),
            "kerbalplanetarybasesystems": ("1.6.16", "0799a3c538a779abe7505359e577d7cfe94fd63f9f2be53de5e4a78ac70cd058",
                                           ["PlanetaryBaseInc", "CommunityCategoryKit"]),
            "ksptextureloader": ("1.0.47", "e431912830f8aabf432c9f842fa08297946a50fa135242e65ff880ea1d8d22f9",
                                 ["KSPTextureLoader"]),
            "scansat": ("22.3", "103b4f4d2a9dc3a4840cf685d366a69440509caa78ab54a00194edde6efad1ca",
                        ["SCANsat"]),
            "kas": ("1.12", "364afce908d952be3db7e311e2f78ddcef98b06b4a4a4789fe344b64edd95eb6",
                    ["KAS"]),
            "stationscience": ("2.6.2.1", "082ff48c7a1b5975396715df10522a967f84948b205165df734ebd2d4fb9c05b",
                               ["StationScience"]),
            "infernalroboticsnext": ("3.1.22", "7e5819e06909c86e7cc117fb89582727ee9b8dfe169882e12835fa1929c59052",
                                     ["MagicSmokeIndustries"]),
            "irconnectionsystem": ("1.0.13", "79f6ac19112c285860a6759586a69c222991cfda509d114581dc4ce107b72c8b",
                                   ["IRConnectionSystem"]),
            "dockingfunctions": ("1.0.11", "7eb519a54bb3998e357d2afe72baaceae7a2c50a681d3b8c21b328c0fe69d085",
                                 ["DockingFunctions"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = {n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                   if o.get("pin") in want}
        self.assertEqual({"modded-parts.toml"}, holders)

    def test_the_launch_site_pins_carry_ckans_digests(self):
        # Downloaded 2026-12-22, each hashing to CKAN's recorded digest.
        want = {
            "kerbalkonstructs": ("1.12.3.0", "13916136f1cbc8631021ade9097c1eae86e16e30d8e6da966da23f264dc1781f",
                                 ["KerbalKonstructs"]),
            "customprelaunchchecks": ("1.8.1.1", "1d2d355e59a6e32be4b551f90078090056638a30033258b1693a44a4ebf1cc04",
                                      ["CustomPreLaunchChecks"]),
            "kscswitcher": ("2.2.0.0", "8f0d506f6683a08ae590411d0d344c92d81ff0190009680ed38769813683e5c0",
                            ["KSCSwitcher"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = {n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                   if o.get("pin") in want}
        self.assertEqual({"modded-sites.toml"}, holders)

    def test_the_hidden_planet_pins_carry_ckans_digests(self):
        # Downloaded 2026-12-23, each hashing to CKAN's recorded digest.
        want = {
            "contractconfigurator": ("2.14.0.0", "2bd4bcdc4e22d0d309cd26f6731b4a86151a589e906d5dd64145b63fa5f0b39d",
                                     ["ContractConfigurator"]),
            "researchbodies": ("1.13.0", "164484b41e61ed4e1451a696e677c41b25c0eab52bb97bbf071f317d965b633c",
                               ["REPOSoftTech"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = {n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                   if o.get("pin") in want}
        self.assertEqual({"modded-discovery.toml"}, holders)

    def test_the_kronometer_pin_carries_ckans_newest_1_12_build(self):
        # Downloaded and hashed on the owner's PC 2026-12-22, equal to CKAN's recorded digest.
        pin = self.pins["kronometer"]
        self.assertEqual("1.12.0.2", pin["version"])
        self.assertEqual("f9a18d3744cc52474029ad663a212ce038486e01ace66bb97842d49aaf8a96df",
                         pin["sha256"])
        self.assertEqual(["Kronometer"], pin["gamedataFolders"])

    def test_only_modded_planets_pins_the_planet_pack_and_the_calendar_mod(self):
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        for key in ("outerplanetsmod", "kronometer"):
            holders = [n for n in names
                       if any(o.get("pin") == key
                              for o in _load("profiles/" + n).get("optionalMods", []))]
            self.assertEqual(["modded-planets.toml"], holders, key)

    def test_both_modded_profiles_pin_the_mod_parts(self):
        for prof in ("profiles/modded-compat.toml", "profiles/modded-restock.toml",
                     "profiles/modded-realchute.toml", "profiles/modded-parts.toml",
                     "profiles/modded-planets.toml"):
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

    def test_a_declared_bare_dll_lands_directly_in_gamedata(self):
        names = ["GameData/TweakScale/Scale.dll", "GameData/999_Scale_Redist.dll",
                 "GameData/ModuleManager.4.2.3.dll", "GameData/999_Scale_Redist.dll.txt",
                 "GameData/999_Scale_Redist.dll/x.cfg", "LICENSE"]
        folders = ["TweakScale", "999_Scale_Redist.dll"]
        plan = provlib.plan_pinned_mod_install(names, folders)
        self.assertEqual([(n, n) for n in names[:2]], plan)
        self.assertEqual([], provlib.pinned_mod_missing_entries(plan, folders))
        self.assertEqual(["TSSafetyNet"], provlib.pinned_mod_missing_entries(
            plan, folders + ["TSSafetyNet"]))
        # Rooted without GameData/, the same file is wrapped.
        self.assertEqual([("999_Scale_Redist.dll", "GameData/999_Scale_Redist.dll")],
                         provlib.plan_pinned_mod_install(["999_Scale_Redist.dll"], folders))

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

    def test_a_repository_folder_is_copied_fresh_and_recorded_beside_the_pins(self):
        self.profile["optionalMods"] = [{"name": "ParsekTestLaunchSites", "required": True,
                                         "repoFolder": "gamedata/ParsekTestLaunchSites"}]
        stale = self._inst("ParsekTestLaunchSites", "Stale.cfg")
        os.makedirs(os.path.dirname(stale))
        with open(stale, "wb") as fh:
            fh.write(b"old")
        ctx = self._ctx()
        self.provision._install_pinned_mods(ctx)
        self.provision._install_repo_mods(ctx)
        self.assertFalse(ctx.aborted, ctx.abort_reason)
        self.assertTrue(os.path.isfile(self._inst("ParsekTestLaunchSites", "TestPads.cfg")))
        self.assertFalse(os.path.exists(stale))
        rec = ctx.pinned_mods["ParsekTestLaunchSites"]
        self.assertEqual(self.provision._content_tree_hash(self._inst("ParsekTestLaunchSites"), ctx),
                         rec["treeHash"])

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

    def _tweakscale_shape(self):
        self.zip = _zip([
            ("GameData/PR/Scale.dll", b"scale"),
            ("GameData/999_Redist.dll", b"redist"),
            ("GameData/ModuleManager.4.2.3.dll", b"bundled mm"),
        ])
        self.sha = self.provision.sha256_bytes(self.zip)
        self.pins["pr"].update(sha256=self.sha, gamedataFolders=["PR", "999_Redist.dll"])
        self._seed(self.zip)

    def test_a_bare_dll_is_installed_recorded_and_verified(self):
        self._tweakscale_shape()
        ctx = self._ctx()
        self.provision._install_pinned_mods(ctx)
        self.assertFalse(ctx.aborted, ctx.abort_reason)
        self.assertEqual(["999_Redist.dll", "PR"], sorted(os.listdir(self._inst())))
        dll = self._inst("999_Redist.dll")
        self.assertTrue(os.path.isfile(dll))
        self.assertTrue(ctx.pinned_mods["999_Redist.dll"]["treeHash"])
        manifest = {"pinnedMods": ctx.pinned_mods}
        drift = []
        self.provision._verify_pinned_mods(ctx, manifest, lambda *a: drift.append(a))
        self.assertEqual([], drift)
        with open(dll, "wb") as fh:
            fh.write(b"changed")
        self.provision._verify_pinned_mods(ctx, manifest, lambda *a: drift.append(a))
        self.assertEqual(["pinnedMods.999_Redist.dll"], [d[0] for d in drift])
        os.remove(dll)
        self.provision._verify_pinned_mods(ctx, manifest, lambda *a: drift.append(a))
        self.assertIsNone(drift[-1][2])
        # A second install replaces the file and the folder.
        self.provision._install_pinned_mods(ctx)
        with open(dll, "rb") as fh:
            self.assertEqual(b"redist", fh.read())

    def test_a_declared_name_the_zip_lacks_aborts_before_anything_is_deleted(self):
        self._tweakscale_shape()
        ctx = self._ctx()
        self.provision._install_pinned_mods(ctx)
        self.pins["pr"]["gamedataFolders"] = ["PR", "TSSafetyNet"]
        ctx = self._ctx()
        self.provision._install_pinned_mods(ctx)
        self.assertTrue(ctx.aborted)
        self.assertIn("TSSafetyNet", ctx.abort_reason)
        self.assertIn("GameData/999_Redist.dll", ctx.abort_reason)
        self.assertTrue(os.path.isfile(self._inst("PR", "Scale.dll")))

    def test_a_clash_with_a_dev_sourced_mod_aborts_download_and_install(self):
        self._seed(self.zip)
        self.profile["devSourcedMods"] = ["PR"]
        for phase in (self.provision.phase_download, self.provision._install_pinned_mods):
            ctx = self._ctx()
            phase(ctx)
            self.assertTrue(ctx.aborted)
            self.assertIn("EC-13", ctx.abort_reason)
        self.assertEqual([], self.downloads)
        self.assertFalse(os.path.exists(self._inst("PR")))

    def test_the_unpacked_size_is_read_from_the_cached_zip_for_the_declared_names_only(self):
        self._tweakscale_shape()
        ctx = self._ctx(dry_run=True)
        self.assertEqual(len(b"scale") + len(b"redist"),
                         self.provision._pinned_mod_unpacked_bytes(ctx, "pr"))
        self.provision._install_pinned_mods(ctx)
        self.assertTrue(any("unpacked bytes=11" in l for l in ctx.log_lines), ctx.log_lines)
        self.pins["pr"]["sha256"] = "a" * 64
        self.assertIsNone(self.provision._pinned_mod_unpacked_bytes(ctx, "pr"))

    def test_the_free_space_check_counts_the_pinned_mods(self):
        self._tweakscale_shape()
        saved = self.provision._measure_copy_bytes
        self.provision._measure_copy_bytes = lambda ctx, mods: 100
        try:
            ctx = self._ctx()
            self.assertTrue(self.provision._precheck_free_space(ctx))
        finally:
            self.provision._measure_copy_bytes = saved
        self.assertTrue(any("estimate=111 (pinned mods 11)" in l for l in ctx.log_lines),
                        ctx.log_lines)

    def test_download_keeps_a_pinned_mod_zip_in_the_shared_cache_only(self):
        self._seed(self.zip)
        self.provision._download = lambda ctx, url: self.fail("downloaded " + url)
        saved = provlib.pinned_release_artifacts
        provlib.pinned_release_artifacts = lambda pins: []
        try:
            ctx = self._ctx()
            self.provision.phase_download(ctx)
        finally:
            provlib.pinned_release_artifacts = saved
        self.assertFalse(ctx.aborted, ctx.abort_reason)
        self.assertFalse(os.path.exists(os.path.join(self.provision.CACHE_DIR, "pr-1.0.zip")))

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
