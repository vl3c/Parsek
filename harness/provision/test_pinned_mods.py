"""Unit tests for the pinned GameData-mod path (GT-8 closure, D17 persistent-rotation).

A profile ``[[optionalMods]]`` entry carrying ``pin = "<pins table>"`` is installed from
the shared artifact cache (content-addressed by the committed sha256, re-hashed on every
use) instead of being copied from the dev GameData. Pure cells over provlib, plus shell
cells over provision's INSTALL helper in a throwaway umbrella. Stdlib only, no network.
"""

import io
import os
import re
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
        for folders in ([], None, "PersistentRotation", ["a/b/c/d"], ["a\\b"], [".."], [""],
                        ["a/.."], ["/a"], ["a/"], ["C:/a"], [3]):
            self.assertIsNotNone(
                provlib.validate_pinned_mod_pin("x", dict(self.GOOD, gamedataFolders=folders)),
                folders)

    def test_a_bare_dll_name_is_a_valid_entry(self):
        self.assertIsNone(provlib.validate_pinned_mod_pin(
            "x", dict(self.GOOD, gamedataFolders=["TweakScale", "999_Scale_Redist.dll"])))

    def test_a_subfolder_entry_and_a_nested_root_are_valid(self):
        self.assertIsNone(provlib.validate_pinned_mod_pin(
            "x", dict(self.GOOD, gamedataFolders=["SpaceY/SpaceYExpanded"])))
        for root in ("Gamedata", "Mk2Expansion-1.9.1.4/GameData"):
            self.assertIsNone(provlib.validate_pinned_mod_pin("x", dict(self.GOOD, gamedataRoot=root)))
        for root in ("", "../GameData", "a//b", "a\\b", "/GameData", "C:/x", None, 3):
            self.assertIn("gamedataRoot", provlib.validate_pinned_mod_pin(
                "x", dict(self.GOOD, gamedataRoot=root)) or "", root)

    def test_a_root_that_is_the_folder_needs_a_root_and_one_folder(self):
        good = dict(self.GOOD, gamedataRoot="Mod-1.0", gamedataRootIsFolder=True)
        self.assertIsNone(provlib.validate_pinned_mod_pin("x", good))
        for bad in (dict(self.GOOD, gamedataRootIsFolder=True),
                    dict(good, gamedataFolders=["A", "B"]), dict(good, gamedataFolders=["A.dll"])):
            self.assertIn("gamedataRootIsFolder", provlib.validate_pinned_mod_pin("x", bad) or "", bad)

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

    def test_subfolders_side_by_side_do_not_clash_but_a_parent_does(self):
        self.assertEqual([], self._run({"a": ["S/Lifters", "S/Corp"], "b": ["S/Expanded"]}))
        self.assertEqual(1, len(self._run({"a": ["S/Lifters"], "b": ["s/lifters"]})))
        self.assertEqual(1, len(self._run({"a": ["S/Lifters"], "b": ["S"]})))
        self.assertEqual(1, len(self._run({"a": ["S"], "b": ["S/Lifters"]})))
        self.assertEqual(1, len(self._run({"a": ["Old/Sub"]}, dev=["Old"])))
        self.assertEqual(1, len(self._run({"a": ["Squad/Sub"]})))
        # A shared name prefix is not a shared folder.
        self.assertEqual([], self._run({"a": ["OPT"], "b": ["OPT_Legacy"]}))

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
        self.assertEqual(["SHED/PicoPort"], self.pins["picoport"]["gamedataFolders"])

    def test_the_realchute_pin_carries_the_ckan_meta_digest(self):
        # Pinned on 2026-12-20 from the one download of the zip, which hashed to the
        # CKAN-meta record's sha256 (RealChute-v1.4.10.1.ckan); the whole RealChute
        # folder is installed, Patches included (todo REALCHUTE-SUPPORT).
        self.assertEqual("8204d2f98e2e73a9f525b4b613f211be9e329cb4a89d0259557859f1f0292070",
                         self.pins["realchute"]["sha256"])
        self.assertEqual(["RealChute"], self.pins["realchute"]["gamedataFolders"])
        self.assertEqual("1.4.10.1", self.pins["realchute"]["version"])

    def test_the_two_installs_with_realchute_parachutes_pin_realchute(self):
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = [n for n in names
                   if any(o.get("pin") == "realchute"
                          for o in _load("profiles/" + n).get("optionalMods", []))]
        self.assertEqual(["modded-kiu.toml", "modded-realchute.toml"], holders)

    def test_the_kiu_pack_pin_is_one_commit_and_one_install_holds_it(self):
        # GitHub's archive of the commit, downloaded twice on 2026-12-28 with the same digest.
        pin = self.pins["kiupack"]
        self.assertEqual("99eb4b4f4841ae6248bfa5cf605c11dbf712e63c91b53e4b02c8f29633af7132", pin["sha256"])
        commit = pin["downloadUrl"].rsplit("/", 1)[1][:-len(".zip")]
        self.assertEqual(40, len(commit))
        self.assertTrue(commit.startswith(pin["version"]))
        self.assertEqual("KIU-Pack-" + commit, pin["gamedataRoot"])
        self.assertEqual(["KIU"], pin["gamedataFolders"])
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        self.assertEqual(["modded-kiu.toml"],
                         [n for n in names if any(o.get("pin") == "kiupack"
                                                  for o in _load("profiles/" + n).get("optionalMods", []))])

    def test_the_ferram_pins_leave_the_bundled_copies_out(self):
        pin = self.pins["ferram"]
        self.assertEqual("0.17.0.13", pin["version"])
        self.assertEqual("fc353995f27f745522999349d9f47c17fd864cf2c670d46e749d74bc8220e345",
                         pin["sha256"])
        self.assertEqual(["FerramAerospaceResearch"], pin["gamedataFolders"])
        # The same zip as TweakScale's pin, its loose assembly only.
        self.assertEqual(self.pins["tweakscale_rescaled"]["sha256"],
                         self.pins["scaleredist"]["sha256"])
        self.assertEqual(["999_Scale_Redist.dll"], self.pins["scaleredist"]["gamedataFolders"])
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        self.assertEqual(["modded-ferram.toml"],
                         [n for n in names if any(o.get("pin") == "ferram"
                                                  for o in _load("profiles/" + n).get("optionalMods", []))])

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
            "felineutilityrovers": ("1.3.6", "e52852ac862f3c80104cb1951f40111ca65572c2f3acef3439b546654f267df3",
                                    ["KerbetrotterLtd"]),
            "orbitalmaterialscience": ("0.10.0", "0fac420d7ccf3f1cf28af136514516a9eeeed5a2c69571d04f077d71abb5035d",
                                       ["NehemiahInc/OMS", "NehemiahInc/MultiPurposeParts",
                                        "NehemiahInc/KerbalLifeScience", "NehemiahInc/NE_Science_Common"]),
            "ksptextureloader": ("1.0.47", "e431912830f8aabf432c9f842fa08297946a50fa135242e65ff880ea1d8d22f9",
                                 ["KSPTextureLoader"]),
            "scansat": ("22.3", "103b4f4d2a9dc3a4840cf685d366a69440509caa78ab54a00194edde6efad1ca",
                        ["SCANsat"]),
            "kas": ("1.12", "364afce908d952be3db7e311e2f78ddcef98b06b4a4a4789fe344b64edd95eb6",
                    ["KAS"]),
            "ksptethers": ("1.1.0", "697cb62390d097a47987944e15b5254ddaf42de5b96bae97a164ce4a607e4227",
                           ["KSPTethers"]),
            "stationscience": ("2.6.2.1", "082ff48c7a1b5975396715df10522a967f84948b205165df734ebd2d4fb9c05b",
                               ["StationScience"]),
            "infernalroboticsnext": ("3.1.22", "7e5819e06909c86e7cc117fb89582727ee9b8dfe169882e12835fa1929c59052",
                                     ["MagicSmokeIndustries"]),
            "irconnectionsystem": ("1.0.13", "79f6ac19112c285860a6759586a69c222991cfda509d114581dc4ce107b72c8b",
                                   ["IRConnectionSystem"]),
            "dockingfunctions": ("1.0.11", "7eb519a54bb3998e357d2afe72baaceae7a2c50a681d3b8c21b328c0fe69d085",
                                 ["DockingFunctions"]),
            "ircanadarm": ("1.0.3", "ea370bd5fbfbd6f1cdad566dafdf6574deb858d9007f64861c566e70c97e0c69",
                           ["IRCanadarm"]),
            "irkinematics": ("1.0.307", "53bf047677181252c04a46dfee23d06542201d9d54e8e248b07092ffc0295a9e",
                             ["IRKinematics"]),
            "dockrotate": ("1.12.1.57", "bd8168fc57b02fd5664c373c4772fccca61db194745901b1fe70326787df5aff",
                           ["DockRotate"]),
            "commnetantennasextension": ("2.1.9", "6ec2c948da4928aee3d952477a99b5d805daaaf10852add8e3f96794af6fb05a",
                                         ["CommNetAntennasExtension"]),
            "remotetechredevantennas": ("0.1.1", "274561e3c3b34bca223d992ea594867bdad3e8caffbd713b8b71a17f3646000e",
                                        ["RemoteTechRedev"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = {n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                   if o.get("pin") in want}
        # modded-nertea takes SystemHeat alone, which Far Future Technologies needs, and
        # modded-terrain, modded-rescale and modded-jnsq KSPTextureLoader alone, which Kopernicus needs.
        self.assertEqual({"modded-jnsq.toml", "modded-nertea.toml", "modded-parts.toml", "modded-rescale.toml", "modded-sterling.toml",
                          "modded-terrain.toml"}, holders)
        self.assertEqual(["ksptextureloader"], [
            o["pin"] for o in _load("profiles/modded-terrain.toml")["optionalMods"] if o.get("pin") in want])
        self.assertEqual(["systemheat"], [
            o["pin"] for o in _load("profiles/modded-nertea.toml")["optionalMods"] if o.get("pin") in want])

    def test_the_burst_mod_pins_carry_ckans_digests_and_three_installs_hold_them(self):
        want = {
            "burstpqs": ("1.0.36", "5abd40cec2481e251b584de843cbe72f79dd3aefc842c08fcb1ece2025f00615"),
            "kspburst": ("1.7.4.15", "b9c69d8d5161a7856829dd2845a4be2bde9676764caec1da2d4e278db7b47e5d"),
            "kspburstcompiler": ("1.7.4.11",
                                 "7a478961733855c2e8bdca9a88e8abc2ed4e43a20c8fa911d76de2ae209e13a5"),
            "kopernicus": ("1.12.1-257", "d90708b45df0dc704fae806ec4117cceb1de3e5439776846fd1ac287924ed8fe"),
            # GitHub's digest, and the hash of the zip compared with its source on 2026-12-28.
            "spaceweatherdecay": ("3.1.0", "18d862a667064b80a43778bda812e25be3317557dcec0a10380d4ab7eed6bb53"),
            "backgroundresourceprocessing": (
                "0.3.4", "6be891d106e9be3e75b935a29a63f106fc73416a4caa9200c1d1e245cdc8c9c0"),
            "bonvoyage": ("1.5.1.4", "3ab72eabe281c2f181454534de1b58eaec6913c5786975a1772088945186c839"),
        }
        for key, (version, sha) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha), (pin["version"], pin["sha256"]), key)
            self.assertIsNone(provlib.validate_pinned_mod_pin(key, pin))
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        # Terrain and background take KSPBurst and its compiler, Ferram only KSPBurst, the larger planets Kopernicus; each has its own mod.
        holders = {pin: [n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                         if o.get("pin") == pin] for pin in want}
        terrain, background, ferram = "modded-terrain.toml", "modded-background.toml", "modded-ferram.toml"
        self.assertEqual({"burstpqs": [terrain], "kopernicus": ["modded-jnsq.toml", "modded-rescale.toml", terrain],
                          "kspburst": [background, ferram, terrain], "kspburstcompiler": [background, terrain],
                          "backgroundresourceprocessing": [background], "bonvoyage": [background],
                          "spaceweatherdecay": [terrain]}, holders)

    def test_the_rescale_pin_carries_ckans_digest_and_leaves_the_burst_helper_out(self):
        pin = self.pins["sigmadimensions"]
        self.assertEqual(("0.11.7", "84fd940dab5b3eeab757ddebdef5887d0ae90ade923cbdaff7ca31007f062588"),
                         (pin["version"], pin["sha256"]))
        self.assertIsNone(provlib.validate_pinned_mod_pin("sigmadimensions", pin))
        names = ["SigmaDimensions/License.txt", "SigmaDimensions/Settings.cfg",
                 "SigmaDimensions/Plugins/SigmaDimensions.dll",
                 "SigmaDimensions/Plugins/SigmaDimensions_BurstPQS.dll",
                 "SigmaDimensions/Configs/ReDimension/setDimensions.cfg"]
        plan = provlib.plan_pinned_mod_install(names, pin["gamedataFolders"])
        self.assertEqual([names[1], names[2], names[4]], [e for e, _ in plan])
        self.assertEqual([], provlib.pinned_mod_missing_entries(plan, pin["gamedataFolders"]))

    def test_the_part_pack_pins_carry_the_downloaded_digests(self):
        # Pinned on 2026-12-22 from one download of each zip, hashed beside it.
        want = {
            "mk2expansion": ("1.9.1.4", "0955475e62f7432ce6aa10053bf89b8d21f7346b56f377d689a31089948db000",
                             ["Mk2Expansion", "CommunityResourcePack"]),
            "mk3expansion": ("1.6.1.4", "b7bf72d2c0e8ba41924e74489afa16b79cd3336513a3def5e292a776470e7a3e",
                             ["Mk3Expansion"]),
            "markivsystem": ("3.2.1", "bf6c3a8bec25f14cd79e39de69c32db3b59e1676409f1251ec72f1c059663165",
                             ["MarkIVSystem", "NearFutureProps"]),
            "optreconfig": ("3.4.9.8", "24e513fd966f8c9a57746ef546828c496dd60167171509b240ddfd2e22befed7",
                            ["OPT_Reconfig"]),
            "optcontinued": ("3.4.9.8", "c81f716439de81b7e731c9b1d0c38b0cf00014d093d3e5bc004b2352562a1af5",
                             ["OPT"]),
            "optlegacy": ("3.4.9.8", "1f04b6837aaa66ceb80930e9b6294484c7363d0d5b1ca509bb520a8a3da09df1",
                          ["OPT_Legacy"]),
            "airplaneplus": ("26.6.2.5", "839c7b26fcbac145c4c74a16fb561f4f2da19cdb4d7c972e7cf8ae89d5a1e295",
                             ["AirplanePlus"]),
            "firespitter": ("7.17", "ce19d8abc5ef3343752146644f4f8baa25daae4f38124541399590d4156e87fc",
                            ["Firespitter"]),
            "interstellarfuelswitch": ("3.30.0", "ba748967ae434415fd3cbaffd76a2768ee95bbc4e561a3eb3e8db40584deb356",
                                       ["InterstellarFuelSwitch", "999_Scale_Redist.dll"]),
            "tantares": ("28.0", "0640fd75a6125469a86ac33c366b2c6896840ca582622bad4dace66297cfd51c",
                         ["Tantares"]),
            "tantareslv": ("16.2", "8190fa412a45d73a0051e5b4d2566212a8605a2e1b8e174866c462963809fd54",
                           ["TantaresLV"]),
            "tantaressp": ("6.0", "b885aec233e115ec853025ac28d51dd1e08f9092457b5f8daafe6218c87c7fe2",
                           ["TantaresSP"]),
            "tantaressaf": ("3.0", "8a9efc242f96d49a840f2d9f27a24e878dc140a125a05312bff88b9948d6f052",
                            ["TantaresSAF"]),
            "simpleadjustablefairings": ("1.12.0", "5ccdbc87785eaff8926750f74ecc70614ef5de5f84a6e2928639a02820ff127e",
                                         ["SimpleAdjustableFairings"]),
            "spaceylifters": ("2.0.3.1", "4e1a0f815ed59a77f3b03464a91ac64022c3c512913df45a599921476ae49182",
                              ["SpaceY/SpaceYLifters", "SpaceY/SpaceYCorp"]),
            "spaceyexpanded": ("2.0.2.2", "6e4c7a84b28408c6e8528e7f4d3bfc5d41160ffc681a1c681dce6f4b1a7ada2a",
                               ["SpaceY/SpaceYExpanded"]),
            "tundraexploration": ("7.2.0", "e08fd74e81bba431a64a204e42a7ce8778a1c1767b227575b69a228f23b1629a",
                                  ["TundraExploration", "TundraTechnologies"]),
            "kerbalreusabilityexpansion": ("2.9.3", "8a82dea6da0f1b4235cdf3e6acb10550f224b329389ade3e8557ff3c7956a0f0",
                                           ["KerbalReusabilityExpansion"]),
            "kspcommunitypartmodules": ("0.5.1", "609fc54396af08399a37f9126f3839e898e5cfed688a49e0cdb3c5ee52dba294",
                                        ["KSPCommunityPartModules"]),
            "bluedogdesignbureau": ("1.14.0", "ef30a528e7ce1b04e226f9b94f72ccd4461fbf6cac86d2d80294d20034613435",
                                    ["Bluedog_DB", "DMagicScienceAnimate", "SimpleAdjustableFairings", "DeployableEngines", "SystemHeat", "Waterfall", "CommunityResourcePack"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = {n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                   if o.get("pin") in want}
        # modded-b9aero holds one of them, Firespitter, which SXT Continued needs.
        # modded-usi takes it too, for the USI packs. modded-starship takes KSPCommunityPartModules,
        # and modded-wheels both.
        self.assertEqual({"modded-planes.toml", "modded-rockets.toml", "modded-bluedog.toml",
                          "modded-b9aero.toml", "modded-usi.toml", "modded-starship.toml",
                          "modded-wheels.toml"}, holders)

    def test_the_kerbal_aircraft_expansion_pin_goes_where_firespitter_is(self):
        # Downloaded 2026-12-28 from the GitHub release and compared with the tagged source.
        pin = self.pins["kerbalaircraftexpansion"]
        self.assertEqual(
            ("2.8.1.2", "48b783814cb3805a6c9dc871607dad3477574ad16539c36c73d59a09eeac47f2", ["KAX"]),
            (pin["version"], pin["sha256"], pin["gamedataFolders"]))
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        pinned = {n: [o.get("pin") for o in _load("profiles/" + n).get("optionalMods", [])]
                  for n in names}
        holders = [n for n in names if "kerbalaircraftexpansion" in pinned[n]]
        self.assertEqual(["modded-planes.toml"], holders)
        self.assertIn("firespitter", pinned["modded-planes.toml"])

    def test_the_firefly_pins_carry_ckans_digests(self):
        # Downloaded 2026-12-24, each hashing to CKAN's recorded digest (todo FIREFLY-ON-GHOSTS).
        want = {
            "firefly": ("1.0.6", "27dfac2da215f9f2a83571720e71eed6857c5af445d57a99fe9fd52a8943360b", ["Firefly"]),
            "fireflyapi": ("1.0.0.0", "e58136ad0d22c7c4427b35061151ec367ea429592e798b4b8dff56a52b5fe2b0", ["FireflyAPI"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)

    def test_the_procedural_part_pins_carry_ckans_digests(self):
        # Downloaded 2026-12-23, each hashing to CKAN's recorded digest.
        want = {
            "proceduralparts": ("2.8.0.0", "2a306673f3094f431f855ce8ad738061b7cfd85183492938b905ff32ee12b45e",
                                ["ProceduralParts"]),
            "proceduralfairings": ("6.8.1.0", "30d8378086d62153ef7e2daad9b5e5f47063e1055117bbb861cadee7d63457f4",
                                   ["ProceduralFairings"]),
            "b9proceduralwings": ("0.46.1", "a6e5c36b2f4b4f097ed2186b607ba261c6dbc276809ad1478d8bc7c0f998e458",
                                  ["B9_Aerospace_ProceduralWings"]),
            "routils": ("1.2.0.0", "3118abbe9cbf61cbaa6f395d3bf0786ed402a8eaa54833799869dd57fdc99d39",
                        ["ROUtils"]),
            "serializationfix": ("1.0.1", "8232add723a443545c729b5d48e36806ed90d70576030e29b2f7436dac2c9445",
                                 ["000_SerializationFix"]),
            # Downloaded 2026-12-28.
            "decouplershroud": ("0.9.2", "7208cd744b9f9d38f8685190ebcf839aaa2b6dca67730b010d7c8025b014c699",
                                ["DecouplerShroud"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = {n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                   if o.get("pin") in want}
        self.assertEqual({"modded-procedural.toml", "modded-paint.toml", "modded-wheels.toml"}, holders)

    def test_the_nertea_engine_and_tank_pins_carry_ckans_digests(self):
        # Downloaded 2026-12-24, each hashing to CKAN's recorded digest.
        want = {
            "kerbalatomics": ("1.3.4", "33fda9a71809fac42c99e7b621e27d929850bd9cf8c54e9bf801b91d84e29739",
                              ["KerbalAtomics"]),
            "cryoengines": ("2.0.8", "36e8458c1252c00aa25354e419a6e02a4c1c0989b652693dba362258f9e7d07d",
                            ["CryoEngines"]),
            "cryotanks": ("1.6.7", "3b708e3512a9f5f2a6885d0008dfde650eeca83b01eccb6e6829d2cc0d097024",
                          ["CryoTanks"]),
            "farfuturetechnologies": (
                "1.4.2", "034c88676b776f997c0d3d0c9c6982fe9cac16e6f2de15d658e1fa503ec215ac",
                ["FarFutureTechnologies", "CommunityResourcePack", "DeployableEngines",
                 "DynamicBatteryStorage"]),
            "spacedust": ("0.5.5", "a54f83cbb048cf666162febf5d330b74eae8a10154f811e324146c4abb654add",
                          ["SpaceDust"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
        # No release and not in CKAN with a digest: the archive of one commit, downloaded 2027-01-01.
        pin, commit = self.pins["spacedustnext"], "17050f066f5b02f2e2089ac0c47b86d87d59426c"
        self.assertEqual("https://codeload.github.com/NerdyBoy709/SpaceDustNext/zip/" + commit, pin["downloadUrl"])
        self.assertEqual("SpaceDustNext-" + commit, pin["gamedataRoot"])
        self.assertEqual("690b74e95c993917fe71f6ccb3e4bd26a03dd3b94193ee5ae3a651679c484c34", pin["sha256"])
        self.assertTrue(commit.startswith(pin["version"]))
        want["spacedustnext"] = None
        opts = {o["pin"] for o in _load("profiles/modded-nertea.toml")["optionalMods"] if "pin" in o}
        self.assertLessEqual(set(want), opts)

    def test_the_b9_sxt_and_ven_pins_carry_ckans_digests(self):
        # Downloaded 2026-12-24, each hashing to CKAN's recorded digest.
        want = {
            "b9aerospace": ("6.6.0", "1383d7112f6599f6948dc74f70d282d3b9006dd5b6341b0781e5cc7b58aca936",
                            ["B9_Aerospace"]),
            "b9aerospacehx": ("6.6.0", "4105c9983b732a232b00e3e36530aa441298b10ec6a57f6d49cd035ae6ea49d0",
                              ["B9_Aerospace_HX"]),
            "b9aerospacelegacy": ("6.6.0", "81b02cbda62266d13b022d2d9878864dd1ec451ad19dc61305ebf031edf0a7fb",
                                  ["B9_Aerospace_Legacy"]),
            "b9animationmodules": ("1.7.0", "965e7a3cd2df309367f1c3e8bcb172173213beee71645fe007b50ad07335a01f",
                                   ["B9AnimationModules"]),
            "smokescreen": ("2.9.1.0", "a10162ad87ec4b58846a6863921a97bf1d4c19aa09bbf016b9d30d890db61bb1",
                            ["SmokeScreen"]),
            "rasterpropmonitor": ("1.1.0.1", "a1f3b414e11afa9fef7f132c7ddaa45e2fe84f35fa5db93dbcc65b2fade8c897",
                                  ["JSI/RasterPropMonitor", "JSI/RPMPodPatches"]),
            "sxtcontinued": ("0.3.31.1", "9746f5a8e060c134cdcf487470e068b91e8e469a0ff596ded4df533e3f137790",
                             ["SXT"]),
            "retractableliftingsurface": ("0.2.1.2", "97fe391cfdedb26348a966ff0fb5564bf38b854e54bd67b923e51f0baa1102aa",
                                          ["RetractableLiftingSurface"]),
            "venstockrevamp": ("1.16.1", "d6501ec31ba2e110415bf1e7648c0781d2ee8afdcc8eb409e35d0dd58644df03",
                               ["VenStockRevamp"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = {n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                   if o.get("pin") in want}
        # RealPlume's plumes and Avalanche's smoke are SmokeScreen's too, and modded-wheels takes
        # Retractable Lifting Surface.
        self.assertEqual({"modded-b9aero.toml", "modded-realplume.toml", "modded-sterling.toml",
                          "modded-avalanche.toml", "modded-wheels.toml"},
                         holders)

    def test_the_realplume_pins_carry_their_digests(self):
        # Downloaded from KSP-RO's own releases 2026-12-28.
        want = {
            "realplume": ("13.3.2", "1b30da749575f8d8e010d3aa0d985f32da197e0941f562dad07606c47f679e1a",
                          ["RealPlume"]),
            "realplumestockconfigs": (
                "4.0.8", "e4a6ac1771c9d20efc0a0a8e430d33ea1d2794892f30386946499bae9257b469",
                ["RealPlume-Stock"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
            self.assertTrue(pin["downloadUrl"].startswith("https://github.com/KSP-RO/"), key)
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = {n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                   if o.get("pin") in want}
        self.assertEqual({"modded-realplume.toml"}, holders)

    def test_the_avalanche_and_pasiphae_pins_carry_ckans_digests(self):
        want = {
            "shabby": ("0.4.2", "65a1bc1763c973623e6aad1452db913fb3ef1fb92d2854a199b95fdc71ba0031",
                       ["Shabby"]),
            "avalanche": ("1.0.7", "8c339110f32d255f21c21f886efcf724b1900f2e05edd0216e81e051362de8fb",
                          ["Avalanche"]),
            "pasiphae": ("0.6.1", "e719f9eb42a2a724b61c680642c05e4e534221677fdeed442135992b09d2ba51",
                         ["PasiphaeLaunchSystems"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
            self.assertTrue(pin["downloadUrl"].startswith("https://github.com/"), key)
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = {n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                   if o.get("pin") in want}
        # Conformal Decals, on modded-parts, and Starship Expansion Project need Shabby too.
        # So do Deferred and Resurfaced.
        self.assertEqual({"modded-avalanche.toml", "modded-parts.toml", "modded-pbr.toml",
                          "modded-starship.toml"}, holders)

    def test_the_restockpbr_pins_leave_the_second_harmony_out(self):
        # Downloaded 2026-12-28 and 2026-12-29; Deferred hashes to CKAN's digest, ReStockPBR is not on CKAN.
        want = {
            "deferred": ("1.3.5.0", "2edeff1db6beee70b72d8a616e54f036bd49399867f908d0a575205b4f07365b"),
            "resurfaced": ("1.3", "293badec52d4f8205fa8dab43f5b392c958e1eafb713af815e331a543be6d20b"),
            "restockpbr": ("0.0.6", "e6166a3f70bbecff873fa3a6760f7f675b612e20c54d88eaa1ea048d0084f1be"),
        }
        for key, (version, sha) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha), (pin["version"], pin["sha256"]), key)
            self.assertTrue(pin["downloadUrl"].startswith("https://github.com/"), key)
        # Both zips carry a 0Harmony.dll in Technicolor's plugin folder, ReStockPBR's test builds beside it.
        self.assertEqual(["ReStockPBR", "ReStockPlusPBR"], self.pins["restockpbr"]["gamedataFolders"])
        taken = self.pins["resurfaced"]["gamedataFolders"]
        self.assertEqual(["Technicolor/Plugins/Technicolor.dll"], [f for f in taken if "Plugins" in f])
        self.assertNotIn("Technicolor", taken)
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = {n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                   if o.get("pin") in want}
        self.assertEqual({"modded-pbr.toml"}, holders)

    def test_the_station_pack_pins_carry_ckans_digests(self):
        # Downloaded 2026-12-24, each hashing to CKAN's recorded digest.
        want = {
            "habtech2": ("1.1.0", "e65ce8aae91d3ca276a5aff55a47ab15b8b75e1d4bc5b8eb52edc49b95e8a6da",
                         ["HabTech2", "htRobotics", "HabTechProps", "Benjee10_sharedAssets",
                          "CommunityResourcePack"]),
            "planetsideexploration": ("1.0.2", "8ad873b5fbea13c614a29249ed5563cf27fdac7259e70ad295a2e333ec7a3d29",
                                      ["Benjee10_MMSEV"]),
            "shuttleorbiterkit": ("1.1.8", "6193b8997b6adf581c90b423a04f6940fcb43e111be65734d5bcc2ba26a2062b",
                                  ["Benjee10_shuttleOrbiter"]),
            "universalstorage2": ("4.0.4", "2d738229c7d727305b0a853c0d79f659a1ffeb103186ac9e48680f6f6a34989c",
                                  ["UniversalStorage2"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = {n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                   if o.get("pin") in want}
        self.assertEqual({"modded-stations.toml"}, holders)

    def test_the_usi_and_kerbal_foundries_pins_carry_ckans_digests(self):
        # Downloaded 2026-12-24 (Konstruction and MKS 2026-12-28), each hashing to CKAN's recorded digest.
        usi = "UmbraSpaceIndustries/"
        want = {
            "usiexploration": ("112.0.1", "438bb531167116a14c74e394f231cae7f8064d0ba26c96c7b62012d91d0e551c",
                               [usi + "ExpPack", usi + "SrvPack", usi + "SubPack", usi + "FX",
                                "CommunityResourcePack", "CommunityCategoryKit"]),
            "freighttransport": ("112.0.1", "a8a202606cf662c580ba1172fae6a1a766498b8b5b1ee180ef34017c887e70d7",
                                 [usi + "FTT", usi + "Kontainers", usi + "ReactorPack", usi + "USICore"]),
            "karbonite": ("112.0.1", "42a8013962d95a6d888740477fcddb5d534d80c2204185b89a9ddac22b604030",
                          [usi + "Karbonite", usi + "KarbonitePlus"]),
            "konstruction": ("112.0.1", "2b18042bb826fdb5412e73df78c6c7c9b2c7df2d0168c86de05b388326ee0133",
                             [usi + "Konstruction", usi + "Akita"]),
            "mks": ("112.0.1", "ae27a4e88873cc9e8c3b31eb1bed9a4317b669841acfdfd3f3db214bacbd00dd",
                    [usi + "MKS", usi + "Karibou", usi + "WOLF"]),
            "usitools": ("112.0.1", "5c2c44fe7a840677982d12a3207c1f63d61501fdb03d3efd73ee31a1a7c87c24",
                         ["000_USITools"]),
            "kerbalfoundries": ("2.4.8.18", "9eee70f6e0175af4a3ba62430a2bc87ec30b079216192208b92589818e59debc",
                                ["KerbalFoundries"]),
            "kspwheel": ("0.16.14.33", "a43027382a9f4cf0179c2d9c3aac5bf718f8ec585a4a0b3f020113af5f774aeb",
                         ["KSPWheel"]),
            "texturesunlimited": ("1.6.4.30", "51d5c2c8207ce9118ddeb712bfca46b956e226ed4e73260d520d5f2332e9a726",
                                  ["000_TexturesUnlimited"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = {n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                   if o.get("pin") in want}
        # modded-raidernick and modded-paint hold one of them, Textures Unlimited, and modded-wheels KSPWheel.
        self.assertEqual({"modded-usi.toml", "modded-raidernick.toml", "modded-paint.toml",
                          "modded-wheels.toml"}, holders)

    def test_the_jadeofmaar_pins_carry_ckans_digests(self):
        # Downloaded 2026-12-28, each hashing to CKAN's recorded digest.
        want = {
            "mk2lobes": ("0.9.6", "91516ab50c89af3611bf775588e976143edb5969d2d45b84605095f12c9ebef0",
                ["Mk2Lobes"]),
            "moldavitemachines": ("1.5.1", "ad06acda6a16378e5d93b9cbb87f9fef093119dc1edb1c0f5e7fc43441bd8214",
                ["MoldaviteMachines"]),
            "teakettlercs": ("1.4", "33f2e9c2f04540a6d7c9c850586176761abd9ac6a4c0f52fd5ae8448fb28ba5f",
                ["TeaKettleRCS"]),
            "impulseparty": ("0.6.1", "c77b8a9e8608f26532ae8d54235c3fddd497c85cdfa26d7684afea15ee71e3b3",
                ["ImpulseParty"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
            self.assertIsNone(provlib.validate_pinned_mod_pin(key, pin))

    def test_the_sterling_and_small_pack_pins_carry_ckans_digests(self):
        # Downloaded 2026-12-28, each hashing to CKAN's recorded digest.
        want = {
            "sterlingcore": ("0.7", "a4b150d8253a02b62b718fe727ed5d4ab95cfde35d4732d99e357f5403b99038",
                ["SterlingSystems/Agency"]),
            "sterlingcommunication": ("0.7", "dc7e5ff54d75678780e676aefa7ce2da700ae909ed88341a9732b3f16b20e0dc",
                ["SterlingSystems/Communication"]),
            "sterlingelectrics": ("0.7", "fdca2d92807fd46037e8a5c8a0bba4fa1ac3d614ba89e1b3a48402e57bc9a1a5",
                ["SterlingSystems/Electrics",
                 "SterlingSystems/ElectricsFuelCell",
                 "SterlingSystems/ElectricsPhotoVoltaic"]),
            "sterlingengines": ("0.7", "f286e3691319510d62e08afd913b8980792a2f950a6e84da18a56e8b54a9fe4e",
                ["SterlingSystems/Engines",
                 "SterlingSystems/EnginesAntimatter",
                 "SterlingSystems/EnginesFission",
                 "SterlingSystems/EnginesFusion",
                 "SterlingSystems/EnginesThermalNozzle"]),
            "sterlingstructural": ("0.7", "779e9da210f9313ca21f0c1264814e03b6e96912f0a90ff3878d4ad23169f854",
                ["SterlingSystems/Structural"]),
            "sterlingtankage": ("0.7", "9192ba16e98010ad6db7c9f32220d16d2d62782f2570fdf71a66e46d9b51a823",
                ["SterlingSystems/Tankage"]),
            "sterlingthermals": ("0.7", "d78ae202fa18505dcc04e55ea79d31340b91df986db2be6cf0af832d6c9aae82",
                ["SterlingSystems/Thermals",
                 "SterlingSystems/ThermalsExotic",
                 "SterlingSystems/ThermalsPower"]),
            "sterlingutilities": ("0.7", "56ccb2e4efb9e90f7466523cced5be60048a9842f5bdcc3c489aaf5bbed6ccfd",
                ["SterlingSystems/Utilities", "SterlingSystems/UtilitiesConstruction"]),
            "sterlingworldpower": ("0.7", "df00a0ed669c8cd7158c868979d2bb7f3ac7f9bf4f86722c75b3c9823f72fb24",
                ["SterlingSystems/WorldPower"]),
            "communityresourcepack": ("112.0.1", "e6c264137c391bd96b2cdd996b163ec4d7f200eccee0b2555edaf8bae19db2ed",
                ["CommunityResourcePack"]),
            "modularlaunchpads": ("2.9.1", "ff7931a094437a661432ed4fc4998462b7157caa0c289e3086176247fc18a958",
                ["ModularLaunchPads", "StagedAnimation", "CommunityCategoryKit"]),
            "fueltanksplus": ("2.2.1.1", "7281d5f2d50af4b7c6caa53738ce6c695891a2b5e7f7629610abc69fe74c7aa7",
                ["FuelTanksPlus"]),
            "munarindustries": ("0.9.7.1", "71b41d1fecf08c7eb8e99b760471dd90e262dc209629fd7acece6b697c0de09f",
                ["MunarIndustries"]),
            "rationalresourcesparts": ("3.9", "edcc1fc28be81896274fada9ff8c14937d16fce3cf38341b78a52ae9b4367d5a",
                ["RationalResourcesParts"]),
            "knes": ("1.9.9", "e09033b94d93d36261b4ddc46095a9c370de5257a9143d775d594d541c242bbe",
                ["Knes"]),
            "heatcontrol": ("0.6.2", "dbe13f1492c825a9cc20c7c25c26ca30bfbe98f5ecf0098459281e4b5fce52b7",
                ["HeatControl"]),
            "kare": ("2.1.1", "320f1b990aa9a16b241783fcf6bfc6b756f205c1089bbc9f846f3a90a6414762",
                ["KARE"]),
            "nrap": ("1.6.1.1", "7e263307e7895fdbde00f7c5c356146d1170638e1a15302a75937665381e8ecf",
                ["NRAP"]),
            "kerbonov": ("2.0.4", "e068eafff29dc82aaaa153967ed65acf1eb3cec8181c70c0cb7834f15128b63d",
                ["Kerbonov"]),
            "lithobrake": ("0.6.2", "f348e6773bdc56ba9f19201c49301a436f248d7890459819049b7c62a2d830d8",
                ["LithobrakeExplorationTechnologies"]),
            "bdanimationmodules": ("0.6.7.1", "4373608bea817a26e9695cf04f2290e3aa4b2030cb615082ce40f5e79328b9ef",
                ["BahaSP/Plugins/BDAnimationModules.dll", "BahaSP/Plugins/RNModules.dll"]),
            "rnsovietrockets": ("3.11", "0bb5dea156339883d95d6f811a12abc9ea4971d92ba4afb2d83a28a19ccb3ddc",
                ["RN_Soviet_Rockets"]),
            "rnusrockets": ("1.5.0", "e66ba74b6348bfd03b4c2a1d6f28a632021ec4c278faf2da086125dbc3135ef0",
                ["RN_US_Rockets"]),
            "rnsovietspacecraft": ("1.8.9", "4ac9a376122ce243a4d821a1240dff8dd67f1ff205a2a63de4ccdbbaa3e0486d",
                ["RN_Soyuz"]),
            "rnsalyutstations": ("3.8", "35086234951855d639979a61a6b7bea3ced33ec5a563d1cbed791299f5032b50",
                ["RN_Salyut"]),
            "rnskylab": ("1.8.7", "ee853477752093610f0b1d699fecf024db78e463c2fbf2756b89313f6912010f",
                ["RN_Skylab"]),
            "rnsovietprobes": ("3.5", "d1d6d3e3e74c78000ac7dc082292c0570b699a414bdac43271657bb52b902fcb",
                ["RN_Soviet_Probes"]),
            "rnusprobes": ("0.88", "a964aecb118d8d83f549e11c3de3a113aaa1c0a1e60ffdcaef610c72028b71d4",
                ["RN_US_Probes"]),
            "fasa": ("7.2.7", "47474881ca5b643bc4495416f1be37ccf97cfb983eba05e39e3d4096380ac52c",
                ["FASA"]),
            "asteroidrecycling": ("112.0.1", "b1afe43f1ce36fcbf55819e64797238cafba903e31eecc0fdca037b373de42c8",
                ["UmbraSpaceIndustries/ART"]),
            "malemuterover": ("112.0.1", "ceb12e352b646b7bf9445fa9d2c17b5bfd0078426f519af085a0c4c73c0d96df",
                ["UmbraSpaceIndustries/Malemute"]),
            "usinuclearrockets": ("112.0.1", "56fcf81aa8a64f9553a60560b395745fb7c832495fbd99d812c51d9212f74090",
                ["UmbraSpaceIndustries/NuclearRockets"]),
            "soundingrockets": ("112.0.1", "7dc0e9cdf2df9fed0d157520c23241b122c9f5215ce2e86f56d0f05da01447c0",
                ["UmbraSpaceIndustries/SoundingRockets"]),
            "animateddecouplers": ("1.5.0", "41feed4ae9628a2170adf0185383417370d9828f915a3be34c4feb4e21805493",
                ["AnimatedDecouplers"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
            self.assertTrue(pin["downloadUrl"].startswith("https://github.com/"), key)
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = {n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                   if o.get("pin") in want}
        # modded-avalanche takes the community resource pack, for Pasiphae's liquid hydrogen, and
        # modded-wheels BDAnimationModules.
        self.assertEqual({"modded-sterling.toml", "modded-raidernick.toml", "modded-usi.toml",
                          "modded-starship.toml", "modded-avalanche.toml", "modded-wheels.toml"}, holders)

    def test_every_entry_that_names_a_file_is_one_the_installer_takes(self):
        # Another suffix is read as a folder, finds nothing in the zip and aborts the provision.
        for key, pin in self.pins.items():
            for entry in pin.get("gamedataFolders", []) if isinstance(pin, dict) else []:
                if re.search(r"\.(txt|md|png|dds|mu|version|cfg|dll|zip)$", entry, re.I):
                    self.assertTrue(provlib.is_bare_gamedata_file(entry), "%s: %s" % (key, entry))

    def test_the_kspwheel_pack_pins_are_the_ckan_builds(self):
        # Downloaded and hashed 2026-12-31 against CKAN's own checksums (todo KSPWHEEL-PACKS).
        want = {
            "rekt": ("0.4.9.1", "6ae9fa6ac53ec5e467c87fd2c6d20ea1d058b8316158c9b2eac4488d01bb56b1",
                ["SHED/REKT"]),
            "recycledparts": ("0.2.5.2", "f18899aba24d295e3a4693c22fe31fac9d282a42d6e0563b287aceaacc00de76",
                ["SpaceTuxIndustries"]),
            "retrofuture": ("0.3.1", "ae0611bbdaae3c5d027af7cfa70ad4bb52a3cfbae2ee0e9b24996136cd4c1e3d",
                ["RetroFuture"]),
            "plana": ("1.2.5", "d94044d3f65a868bac4b84df25b42e81aa769e809083427f30633afecf94307e",
                ["PROXI_Launchers"]),
            "crittercrawler": ("1.3.6.2", "ef1876654f504c567ef5420b692b5ead42d4775ef55affda3b869bb9f0712569",
                ["BahaSP/Parts", "BahaSP/Plugins/CritterCrawler.dll"]),
            "deployableengines": ("1.3.1", "3e47c135062a8f5f4d95f8514b83b4b3cc985c4baf48177eec378ea83280f375",
                ["DeployableEngines"]),
            # Hashed 2027-01-01, equal to CKAN's checksum (todo STOCKALIKE-MINING-EXTENSION).
            "stockalikeminingextension": ("2.0.0.2",
                "efbbd29c7ecbfc1bd02a0c17dbf1c0c3258f84e41c3e9ace6dc16429369e12c3", ["MiningExpansion"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
            self.assertTrue(pin["downloadUrl"].startswith("https://github.com/"), key)
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = {n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                   if o.get("pin") in want}
        self.assertEqual({"modded-wheels.toml"}, holders)

    def test_the_starship_tower_pin_is_the_archive_of_one_commit(self):
        # Downloaded 2026-12-28; GitHub has no release zip of it.
        pin = self.pins["starshiplaunchexpansion"]
        commit = "2ae58f0f9133c7ec56ee39ad0c074b859d44388c"
        self.assertTrue(pin["downloadUrl"].endswith("/SAMCG14/StarshipLaunchExpansion/zip/" + commit))
        self.assertEqual("StarshipLaunchExpansion-%s/GameData" % commit, pin["gamedataRoot"])
        self.assertEqual(["StarshipLaunchExpansion"], pin["gamedataFolders"])
        self.assertEqual("150de5147babb341d88b3397639362ff8219e61b2d5059ed2943bfced8a670ae", pin["sha256"])

    def test_the_starship_ship_pins_are_the_checked_downloads(self):
        # Downloaded 2026-12-28; each plugin was compared with its source at the tag.
        want = {
            "starshipexpansion": ("3.4.0", "0c3f862f5766e6032962d0a2f9540108c225f09565f935e3f2d5bcfa17142779",
                                  ["StarshipExpansionProject"]),
            "shabby": ("0.4.2", "65a1bc1763c973623e6aad1452db913fb3ef1fb92d2854a199b95fdc71ba0031",
                       ["Shabby"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)

    def test_the_tiled_heat_shield_pin_carries_ckans_digest(self):
        # Downloaded 2026-12-28, hashing to CKAN's recorded digest.
        pin = self.pins["proceduraltiledheatshield"]
        self.assertEqual(("2.0.0", "44f368ba50dd248bad4d479985163490556c80b0298dd3948da5f6e6205028f7",
                          ["AblatorDecals"]), (pin["version"], pin["sha256"], pin["gamedataFolders"]))
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = {n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                   if o.get("pin") == "proceduraltiledheatshield"}
        # One install without Textures Unlimited and one with it.
        self.assertEqual({"modded-procedural.toml", "modded-usi.toml"}, holders)

    def test_extraplanetary_launchpads_is_our_own_build_and_never_downloaded(self):
        # Built 2026-12-28 from the public source at the tag the URL names; the URL is not that zip.
        pin = self.pins["extraplanetarylaunchpads"]
        self.assertEqual(("6.99.3", "114cf452c03ca08f9c40d7a748e5fa7c1addffbdc18189fd42830238ad6208ea",
                          ["ExtraplanetaryLaunchpads"], True),
                         (pin["version"], pin["sha256"], pin["gamedataFolders"], pin["seedOnly"]))
        self.assertTrue(pin["downloadUrl"].startswith("https://github.com/taniwha/"))

    def test_contrails_is_our_own_build_and_never_downloaded(self):
        # Built 2026-12-30 from the public source at the commit the URL names; the URL is not that zip.
        pin = self.pins["contrails"]
        self.assertEqual(("1.5", "e23e2d8219e22fe595cd5489ec3280b3789be4fe8907dc20334249b45b786490",
                          ["Contrails"], True),
                         (pin["version"], pin["sha256"], pin["gamedataFolders"], pin["seedOnly"]))
        self.assertIn("/AMAYORI-git/Contrails/archive/fe279f151f5dc65e497475cf378f7d3a04aa8196", pin["downloadUrl"])
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        self.assertEqual(["modded-planes.toml"], [n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                                                  if o.get("pin") == "contrails"])

    def test_the_launch_site_pins_carry_ckans_digests(self):
        # Downloaded 2026-12-22, each hashing to CKAN's recorded digest.
        want = {
            "kerbalkonstructs": ("1.12.3.0", "13916136f1cbc8631021ade9097c1eae86e16e30d8e6da966da23f264dc1781f",
                                 ["KerbalKonstructs"]),
            "customprelaunchchecks": ("1.8.1.1", "1d2d355e59a6e32be4b551f90078090056638a30033258b1693a44a4ebf1cc04",
                                      ["CustomPreLaunchChecks"]),
            "kscswitcher": ("2.2.0.0", "8f0d506f6683a08ae590411d0d344c92d81ff0190009680ed38769813683e5c0",
                            ["KSCSwitcher"]),
            # 2026-12-28, hashed in the owner's CKAN download folder.
            "kscenhanced": ("2.0.0", "57ca03660dc9ce855d0e6a2b1b4e84c90c153b5a1f996ed8269da9c06a4144a5",
                            ["KSCEnhanced"]),
            "stockalikestructures": ("0.0.12", "98bcf208f05939ff5c2e5d0d49c26b8f9a7a308e495c9cfb05037e0e3127b8cf",
                                     ["OSSNTR"]),
            "ordinarykonstruction": ("0.1.4c", "a4e8c99b779d6d3a22589e55f5394e4a5920132dbf6cd8f73cf22bfd2783c380",
                                     ["OrdinaryKonstruction"]),
            "tundraspacecenter": ("2.0.2", "80c38009a505ef8ee2e07515cf9181f96e449e976d59a791a885dc03c84168b6",
                                  ["TundraSpaceCenter"]),
        }
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        holders = {n for n in names for o in _load("profiles/" + n).get("optionalMods", [])
                   if o.get("pin") in want}
        self.assertEqual({"modded-sites.toml"}, holders)

    def test_the_ksc_enhanced_packs_are_seeded_never_downloaded(self):
        seeded = {k for k, pin in self.pins.items() if isinstance(pin, dict) and pin.get("seedOnly")}
        packs = {"kscenhanced", "stockalikestructures", "ordinarykonstruction", "tundraspacecenter"}
        self.assertEqual(packs | {"extraplanetarylaunchpads", "contrails", "kaboom"}, seeded)
        self.assertEqual(seeded, {a.comp for a in provlib.all_pinned_artifacts(self.pins) if a.seed_only})
        self.assertEqual(packs, {a.comp for a in provlib.pinned_mod_artifacts(
            self.pins, _load("profiles/modded-sites.toml")) if a.seed_only})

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
        self.assertEqual({"modded-discovery.toml", "modded-strategia.toml"}, holders)
        self.assertEqual(["modded-discovery.toml"],
                         [n for n in names if any(o.get("pin") == "researchbodies"
                                                  for o in _load("profiles/" + n).get("optionalMods", []))])

    def test_the_funding_mod_pins_are_the_builds_whose_source_was_read(self):
        want = {
            "statefundingcontinued": ("0.6.19.1", "a0ed39fe6fb4e4b1fdfc8cbde922f8de7fe974e21012d32f2a279f772317901e",
                                      ["StateFunding"]),
            "bureaucracy": ("1.8.14", "82ebcb602be455900e7acd8701ec0533927b3e451a8536964acd605fd8a9bcda",
                            ["Bureaucracy"]),
            "missioncontroller": ("3.4.1", "c6b57e3f93d1d2c472e481d9f6201c4bf34fc14a0952b7f6a30f7a0470345a5f",
                                  ["Missioncontroller"]),
            "flighttracker": ("3.0.0.3", "0e1c9dc23eaee5b8fc11d142e7d1a18be76a65a6dc65bbfb332a8cd703dc09ae",
                              ["FlightTracker"]),
            "kerbalchangelog": ("1.4.2", "1b657e1618fc732ab607db03a8ab2769ef9ce63b31f2d75a4234f732e5b48b26",
                                ["KerbalChangelog"]),
        }
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
            self.assertEqual(["modded-funding.toml"],
                             [n for n in names if any(o.get("pin") == key
                                                      for o in _load("profiles/" + n).get("optionalMods", []))], key)

    def test_the_scrapyard_pin_is_the_build_whose_source_was_read(self):
        pin = self.pins["scrapyard"]
        self.assertEqual(("2.2.1.0-prerelease", ["ScrapYard"]), (pin["version"], pin["gamedataFolders"]))
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        self.assertEqual(["modded-scrapyard.toml"],
                         [n for n in names if any(o.get("pin") == "scrapyard"
                                                  for o in _load("profiles/" + n).get("optionalMods", []))])

    def test_the_strategia_pins_are_the_builds_whose_source_was_read(self):
        want = {
            "restrategia": ("2.0.0", "983e9635716d1fbd29e67843ea6dc7466b4016fda766190d2fdd1694d5ba23af",
                            ["ReStrategia"]),
            "custombarnkit": ("1.1.23.1", "50e8c1e785f6ad59976e1c632640e660ff03f1a679ffb764b31012da74662c0b",
                              ["CustomBarnKit"]),
        }
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
            users = ["modded-strategia.toml"]
            if key == "custombarnkit":  # Bureaucracy needs it too
                users.insert(0, "modded-funding.toml")
            self.assertEqual(users,
                             [n for n in names if any(o.get("pin") == key
                                                      for o in _load("profiles/" + n).get("optionalMods", []))], key)

    def test_the_krash_pin_is_the_build_whose_source_was_read(self):
        pin = self.pins["krash"]
        self.assertEqual(("0.5.34.2", "5644d64f3ef55b9659bef250020c666feaf1321b2728fd8dfb020dee32b5c239",
                          ["KRASH"]),
                         (pin["version"], pin["sha256"], pin["gamedataFolders"]))
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        self.assertEqual(["modded-krash.toml"],
                         [n for n in names if any(o.get("pin") == "krash"
                                                  for o in _load("profiles/" + n).get("optionalMods", []))])

    def test_the_seamless_pin_is_the_build_whose_source_was_read(self):
        pin = self.pins["seamless"]
        self.assertEqual(("1.4.0.0", "e685b6784ea21b98828d6a120fe61e7a09230c137878624f40162832c24d240c",
                          ["Seamless"]), (pin["version"], pin["sha256"], pin["gamedataFolders"]))
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        self.assertEqual(["modded-seamless.toml"],
                         [n for n in names if any(o.get("pin") == "seamless"
                                                  for o in _load("profiles/" + n).get("optionalMods", []))])

    def test_the_loading_screen_manager_pin_is_the_build_whose_source_was_read(self):
        pin = self.pins["loadingscreenmanager"]
        self.assertEqual(("1.2.8.3", "ae94f4fd4e22537ef42881ec83d3e65772a8d97fe641b57c8c34b4b65804d027",
                          ["LoadingScreenManager"]), (pin["version"], pin["sha256"], pin["gamedataFolders"]))
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        self.assertEqual(["modded-seamless.toml"],
                         [n for n in names if any(o.get("pin") == "loadingscreenmanager"
                                                  for o in _load("profiles/" + n).get("optionalMods", []))])

    def test_the_light_mod_pins_are_the_builds_whose_source_was_read(self):
        want = {
            "aviationlights": ("4.2.1.2", "b8c90cb293bdab0fb22671716c6705977e22f9fa09fd47f914f6e4e9f336f8d0",
                               ["AviationLights"]),
            # The zip's old ModuleManager stays out.
            "surfacelights": ("1.19", "918d83f055df172e6517f2fd74b0799b3d15eceb31f9be8c17b651e55c746ef1",
                              ["SurfaceLights"]),
            "enginelightrelit": ("1.6.4.1", "b4d14ca4dd5a36b556289c52df04ebf33c86c316ff090c860d7a7d9fa6008f88",
                                 ["EngineLightRelit"]),
        }
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
            self.assertEqual(["modded-lights.toml"],
                             [n for n in names if any(o.get("pin") == key
                                                      for o in _load("profiles/" + n).get("optionalMods", []))], key)

    def test_the_frozen_kerbal_pins_are_the_builds_whose_source_was_read(self):
        # Downloaded 2026-12-28; each hash equals CKAN's recorded digest.
        want = {
            "deepfreeze": ("1.33.0.3", "02dce49e33fbf10c92f490358a57927f40909e29f306737a80ca410c1d753893",
                           ["REPOSoftTech/DeepFreeze"]),
            "backgroundresources": ("0.18.0.0", "1a69554df40972b26f1bd39abc882e11bece2198a7f47b80313a37dea741d56b",
                                    ["REPOSoftTech/BackgroundResources"]),
            "usilifesupport": ("112.0.1", "2070bd2ecade35f11e45104d16da9af18175d8c3bd2cd04c099a5d6dff54df2b",
                               ["UmbraSpaceIndustries/LifeSupport", "000_USITools",
                                "CommunityResourcePack", "CommunityCategoryKit"]),
        }
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
            self.assertEqual(["modded-cryo.toml"],
                             [n for n in names if any(o.get("pin") == key
                                                      for o in _load("profiles/" + n).get("optionalMods", []))], key)

    def test_the_wild_blue_pins_are_the_builds_whose_source_was_read(self):
        want = {
            "mole": ("1.31.2", "881326d17ab0af489c49f45a9dd72fc3d9edaa9d8fb0f47302f80d791b19d220",
                     ["WildBlueIndustries/0WBIProps", "WildBlueIndustries/0WBIResources",
                      "WildBlueIndustries/0WBIScience", "WildBlueIndustries/0WBIWidgets",
                      "WildBlueIndustries/MOLE"]),
            "pathfinder": ("1.45.1", "708862312214f97dbe27ea3d91fb245baf495803663b0172c3a2ae561335b456",
                           ["WildBlueIndustries/001KerbalActuators", "WildBlueIndustries/Pathfinder"]),
            "mk33": ("1.3.2", "b4f4e72b291a41c3d51856f5755d1744df92b45859429bbcc89be8a28871eb30",
                     ["WildBlueIndustries/Mk-33"]),
            "decals": ("0.5.3", "a5c991c81e08f1118b8263b4b61996e519862d68bead4af22370a7519f97e773",
                       ["WildBlueIndustries/Decals"]),
        }
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, folders),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
            # Mk-33 is on modded-lights too, where no Wild Blue plugin is.
            self.assertEqual((["modded-lights.toml"] if key == "mk33" else []) + ["modded-wildblue.toml"],
                             [n for n in names if any(o.get("pin") == key
                                                      for o in _load("profiles/" + n).get("optionalMods", []))], key)
        self.assertEqual([], provlib.pinned_mod_conflicts(self.pins, _load("profiles/modded-wildblue.toml")))
        self.assertEqual([], provlib.pinned_mod_conflicts(self.pins, _load("profiles/modded-lights.toml")))

    def test_the_buffalo_pins_are_the_builds_whose_source_was_read(self):
        shared = "WildBlueIndustries/"
        want = {
            "buffalo2": ("1.12.1", "ebbf9e6904bed7b175d388577b26be955a768e66f155224bfbdb9b42c07a8c18",
                         ["001KerbalActuators", "00WildBlueCore", "Buffalo2"]),
            "dsev": ("3.35.2", "995914162bddff80e762028ff5667c0015dc27cfd16b044ede6f68ed44f8933a",
                     ["0WBIProps", "0WBIResources", "0WBIScience", "0WBIWidgets", "DSEV"]),
            "airships": ("2.22.0", "199509fa9b720508a36ab92e468f7787365bcd0d67f0456466372240ac36ad8c",
                         ["Heisenberg"]),
        }
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        for key, (version, sha, folders) in want.items():
            pin = self.pins[key]
            self.assertEqual((version, sha, [shared + f for f in folders]),
                             (pin["version"], pin["sha256"], pin["gamedataFolders"]), key)
            self.assertEqual(["modded-buffalo.toml"],
                             [n for n in names if any(o.get("pin") == key
                                                      for o in _load("profiles/" + n).get("optionalMods", []))], key)
        self.assertEqual([], provlib.pinned_mod_conflicts(self.pins, _load("profiles/modded-buffalo.toml")))

    def test_the_sunk_works_pin_is_the_build_whose_source_was_read(self):
        # Downloaded and hashed 2027-01-01.
        pin = self.pins["sunkworks"]
        self.assertEqual(
            ("1.4.4", "1f7fe232fdc851d2490f9378ceedf28ed465c2623018d854ce4924a1312e865a",
             ["WildBlueIndustries/00WildBlueCore", "WildBlueIndustries/SunkWorks"]),
            (pin["version"], pin["sha256"], pin["gamedataFolders"]))
        self.assertEqual([], provlib.pinned_mod_conflicts(self.pins, _load("profiles/modded-sunkworks.toml")))

    def test_the_kronometer_pin_carries_ckans_newest_1_12_build(self):
        # Downloaded and hashed on the owner's PC 2026-12-22, equal to CKAN's recorded digest.
        pin = self.pins["kronometer"]
        self.assertEqual("1.12.0.2", pin["version"])
        self.assertEqual("f9a18d3744cc52474029ad663a212ce038486e01ace66bb97842d49aaf8a96df",
                         pin["sha256"])
        self.assertEqual(["Kronometer"], pin["gamedataFolders"])

    def test_the_minor_planets_pin_is_the_release_zip(self):
        # Downloaded and hashed 2026-12-24. The zip spells its folder Gamedata.
        pin = self.pins["minorplanetsexpansion"]
        self.assertEqual("1.1.1", pin["version"])
        self.assertEqual("bfe744fc4cdb97ebdfa029298e9fdd21b20184046e6bf4da5e61584c9ca71207",
                         pin["sha256"])
        self.assertEqual("Minor-Planets-Expansion/Gamedata", pin["gamedataRoot"])
        self.assertEqual(["MPE"], pin["gamedataFolders"])
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        self.assertEqual(["modded-minor-planets.toml"],
                         [n for n in names if any(o.get("pin") == "minorplanetsexpansion"
                                                  for o in _load("profiles/" + n).get("optionalMods", []))])

    def test_only_the_planet_installs_pin_the_planet_pack_and_the_calendar_mod(self):
        names = sorted(f for f in os.listdir(os.path.join(HERE, "profiles")) if f.endswith(".toml"))
        # JNSQ sets its own days and years with the calendar mod too.
        for key, more in (("outerplanetsmod", []), ("kronometer", ["modded-jnsq.toml"])):
            holders = [n for n in names
                       if any(o.get("pin") == key
                              for o in _load("profiles/" + n).get("optionalMods", []))]
            self.assertEqual(more + ["modded-minor-planets.toml", "modded-planets.toml"], holders, key)

    def test_both_modded_profiles_pin_the_mod_parts(self):
        for prof in ("profiles/modded-compat.toml", "profiles/modded-restock.toml",
                     "profiles/modded-realchute.toml", "profiles/modded-parts.toml",
                     "profiles/modded-planets.toml", "profiles/modded-nertea.toml",
                     "profiles/modded-ferram.toml"):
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

    def test_a_root_that_is_the_folder_lands_in_the_declared_folder(self):
        names = ["Mod-1.0/", "Mod-1.0/Parts/a/part.cfg", "Mod-1.0/Mod.cfg", "Mod-1.0/../up.cfg", "Other/b.cfg"]
        self.assertEqual([("Mod-1.0/Parts/a/part.cfg", "GameData/Real/Parts/a/part.cfg"),
                          ("Mod-1.0/Mod.cfg", "GameData/Real/Mod.cfg")],
                         provlib.plan_pinned_mod_install(names, ["Real"], "Mod-1.0", True))
        self.assertEqual([], provlib.plan_pinned_mod_install(names, ["Real"], "Mod-1.0"))

    def test_a_nested_or_respelled_root_is_stripped_and_nothing_else_is_read(self):
        names = ["Pack-1.0/GameData/Pack/a.cfg", "Pack-1.0/GameData/B9PartSwitch/b.cfg",
                 "Pack-1.0/Extras/Pack/x.cfg", "Pack/bare.cfg", "GameData/Pack/g.cfg",
                 "Pack-1.0/GameData/../GameData/Pack/up.cfg", "Pack-1.0/Readme.txt"]
        self.assertEqual([("Pack-1.0/GameData/Pack/a.cfg", "GameData/Pack/a.cfg")],
                         provlib.plan_pinned_mod_install(names, ["Pack"], "Pack-1.0/GameData"))
        self.assertEqual([("Gamedata/Pack/a.cfg", "GameData/Pack/a.cfg")],
                         provlib.plan_pinned_mod_install(["Gamedata/Pack/a.cfg", "GAMEDATA/Pack/b.cfg"],
                                                         ["Pack"], "Gamedata"))

    def test_a_subfolder_entry_takes_only_that_subfolder(self):
        names = ["GameData/S/Expanded/a.cfg", "GameData/S/Lifters/b.cfg", "GameData/S/readme.txt",
                 "GameData/S/ExpandedX/c.cfg", "GameData/S/Expanded/../Lifters/d.cfg"]
        plan = provlib.plan_pinned_mod_install(names, ["S/Expanded"])
        self.assertEqual([(names[0], names[0])], plan)
        self.assertEqual([], provlib.pinned_mod_missing_entries(plan, ["S/Expanded"]))
        self.assertEqual(["S/Corp"], provlib.pinned_mod_missing_entries(plan, ["S/Expanded", "S/Corp"]))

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

    def test_a_seed_only_pin_comes_from_the_cache_and_is_never_downloaded(self):
        self.pins["pr"]["seedOnly"] = True
        art = provlib.pinned_mod_artifacts(self.pins, self.profile)[0]
        ctx = self._ctx()
        self.assertIsNone(self.provision._fetch_artifact(ctx, art)[0])
        self.assertTrue(ctx.aborted)
        self.assertIn("--seed-cache-from", ctx.abort_reason)
        self._seed(self.zip)
        ctx = self._ctx()
        self.assertEqual(self.zip, self.provision._fetch_artifact(ctx, art)[0])
        self.assertFalse(ctx.aborted)
        self.assertEqual([], self.downloads)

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

    def test_two_pins_share_a_folder_through_their_own_subfolders(self):
        # SpaceY Heavy Lifters and Expanded: installing the second must not clear the first.
        other = _zip([("Root/GameData/S/Expanded/e.cfg", b"exp"), ("Root/GameData/Other/o.cfg", b"no")])
        other_sha = self.provision.sha256_bytes(other)
        self.zip = _zip([("GameData/S/Lifters/l.cfg", b"lift")])
        self.sha = self.provision.sha256_bytes(self.zip)
        self.pins["pr"].update(sha256=self.sha, gamedataFolders=["S/Lifters"])
        self.pins["ex"] = dict(self.pins["pr"], sha256=other_sha, gamedataRoot="Root/GameData",
                               gamedataFolders=["S/Expanded"])
        self.profile["optionalMods"].append({"name": "EX", "required": True, "pin": "ex"})
        self._seed(self.zip)
        with open(os.path.join(self.um, "automation", ".artifact-cache", other_sha), "wb") as fh:
            fh.write(other)
        for _ in range(2):
            ctx = self._ctx()
            self.provision._install_pinned_mods(ctx)
            self.assertFalse(ctx.aborted, ctx.abort_reason)
            self.assertEqual(["S"], os.listdir(self._inst()))
            self.assertEqual(["Expanded", "Lifters"], sorted(os.listdir(self._inst("S"))))
        self.assertEqual(["S/Expanded", "S/Lifters"], sorted(ctx.pinned_mods))
        self.assertEqual(3, self.provision._pinned_mod_unpacked_bytes(ctx, "ex"))
        self.assertTrue(any("GameData/S/Expanded" in l and "files=1" in l for l in ctx.log_lines))
        drift = []
        manifest = {"pinnedMods": ctx.pinned_mods}
        self.provision._verify_pinned_mods(ctx, manifest, lambda *a: drift.append(a))
        self.assertEqual([], drift)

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

    def test_one_file_of_a_shared_folder_is_installed_beside_another_mods_files(self):
        # KSPBurst's compiler zip writes one file into the folder its plugins zip owns.
        self.zip = _zip([("GameData/PR/pack.zip", b"pack"), ("GameData/PR/pack.zip.txt", b"no"),
                               ("GameData/PR/other.cfg", b"no")])
        self.sha = self.provision.sha256_bytes(self.zip)
        self.pins["pr"].update(sha256=self.sha, gamedataFolders=["PR/pack.zip"])
        self._seed(self.zip)
        os.makedirs(self._inst("PR", "Plugins"))
        with open(self._inst("PR", "Plugins", "x.dll"), "wb") as fh:
            fh.write(b"neighbour")
        ctx = self._ctx()
        self.provision._install_pinned_mods(ctx)
        self.assertFalse(ctx.aborted, ctx.abort_reason)
        self.assertEqual(["Plugins", "pack.zip"], sorted(os.listdir(self._inst("PR"))))
        self.assertTrue(os.path.isfile(self._inst("PR", "Plugins", "x.dll")))
        drift = []
        manifest = {"pinnedMods": ctx.pinned_mods}
        self.provision._verify_pinned_mods(ctx, manifest, lambda *a: drift.append(a))
        self.assertEqual([], drift)
        with open(self._inst("PR", "pack.zip"), "wb") as fh:
            fh.write(b"changed")
        self.provision._verify_pinned_mods(ctx, manifest, lambda *a: drift.append(a))
        self.assertEqual(["pinnedMods.PR/pack.zip"], [d[0] for d in drift])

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
