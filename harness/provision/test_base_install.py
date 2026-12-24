"""External, read-only base installs (profile steam-mirror).

Pure cells pin the base-install keys (absolute ``baseInstall``,
``baseInstallReadOnly``, ``baseInstallLinkAssets``, ``baseGameDataCopy = "all"``,
``baseGameDataExclude``, ``cloneSkipTopLevel``) and the per-file link decision;
shell cells drive the enumeration, the clone (read-only asset files hard-linked,
everything a mod may write copied, nothing in the base written), the manifest
record and the VERIFY re-enumeration over a temp base install. Nothing here runs
KSP or touches a real install.

    python -m unittest discover -s harness/provision
"""

import os
import stat
import tempfile
import tomllib
import unittest
from unittest import mock

import provision
import provlib
import slots

HERE = os.path.dirname(os.path.abspath(__file__))
PROFILES_DIR = os.path.join(HERE, "profiles")
BASE_KEYS = ("baseInstallReadOnly", "baseInstallLinkAssets", "baseGameDataCopy",
             "baseGameDataExclude", "cloneSkipTopLevel")


def _load(name):
    with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
        return tomllib.load(fh)


class BaseInstallPathTests(unittest.TestCase):

    def test_relative_base_joins_the_umbrella_root_as_before(self):
        path, absolute = provlib.resolve_base_install("/um", "Kerbal Space Program")
        self.assertEqual(path, os.path.join("/um", "Kerbal Space Program"))
        self.assertFalse(absolute)
        self.assertEqual(provlib.resolve_base_install("/um", None)[0],
                         os.path.join("/um", "Kerbal Space Program"))

    def test_absolute_base_is_taken_as_given_on_every_host(self):
        for value in ("C:/Program Files (x86)/Steam/steamapps/common/Kerbal Space Program",
                      "D:\\Games\\KSP", "/opt/ksp", "\\\\server\\share\\KSP"):
            self.assertEqual(provlib.resolve_base_install("/um", value), (value, True), value)

    def test_absolute_detection(self):
        self.assertTrue(provlib.is_absolute_install_path("C:/x"))
        self.assertTrue(provlib.is_absolute_install_path("/x"))
        self.assertFalse(provlib.is_absolute_install_path("Kerbal Space Program"))
        self.assertFalse(provlib.is_absolute_install_path(""))

    def test_context_dev_install_follows_the_base(self):
        ctx = provision.ProvisionContext(
            profile_name="steam-mirror", pins={},
            profile={"baseInstall": "C:/Steam/KSP", "instanceDir": "automation/steam-mirror"},
            umbrella_root="/um", dry_run=True, repair=False, parsek_dll_override=None)
        self.assertEqual(ctx.dev_install, "C:/Steam/KSP")
        legacy = provision.ProvisionContext(
            profile_name="stock-minimal", pins={}, profile={"instanceDir": "automation/stock-minimal"},
            umbrella_root="/um", dry_run=True, repair=False, parsek_dll_override=None)
        self.assertEqual(legacy.dev_install, os.path.join("/um", "Kerbal Space Program"))
        self.assertFalse(legacy.base_read_only)
        self.assertEqual(legacy.clone_skip_toplevel, ())


class BaseGameDataEnumerationTests(unittest.TestCase):

    STEAM_LIKE = ["000_Harmony", "Blackrack_TUFX.cfg", "EnvironmentalVisualEnhancements",
                  "ModuleManager.4.3.0.dll", "ModuleManager.ConfigCache", "ModuleManager.ConfigSHA",
                  "ModuleManager.Physics", "ModuleManager.TechTree", "Parsek", "Scatterer",
                  "ScattererAtmosphereCache", "Squad", "SquadExpansion", "StockVolumetricClouds",
                  "kRPC", "MechJeb2", "zzz_Deferred"]

    def test_stock_stack_and_mm_cache_are_always_excluded(self):
        copied, excluded = provlib.enumerate_base_gamedata(self.STEAM_LIKE)
        self.assertEqual(excluded["Squad"], provlib.BASE_EXCLUDE_STOCK_JUNCTION)
        self.assertEqual(excluded["SquadExpansion"], provlib.BASE_EXCLUDE_STOCK_JUNCTION)
        for stack in ("Parsek", "kRPC", "MechJeb2"):
            self.assertEqual(excluded[stack], provlib.BASE_EXCLUDE_STACK, stack)
        for cache in provlib.MM_CACHE_FILES:
            self.assertEqual(excluded[cache], provlib.BASE_EXCLUDE_MM_CACHE, cache)
        self.assertEqual(copied, sorted(["000_Harmony", "Blackrack_TUFX.cfg",
                                         "EnvironmentalVisualEnhancements", "ModuleManager.4.3.0.dll",
                                         "Scatterer", "ScattererAtmosphereCache",
                                         "StockVolumetricClouds", "zzz_Deferred"]))

    def test_stack_names_match_case_insensitively(self):
        for name in ("KRPC", "krpc.mechjeb", "KRPC.MechJeb", "TestingTools", "parsek", "MECHJEB2"):
            self.assertEqual(provlib.base_gamedata_exclusion_reason(name), provlib.BASE_EXCLUDE_STACK, name)

    def test_profile_excludes_match_case_insensitively(self):
        copied, excluded = provlib.enumerate_base_gamedata(["Chatterer", "Scatterer"], ["chatterer"])
        self.assertEqual(copied, ["Scatterer"])
        self.assertEqual(excluded, {"Chatterer": provlib.BASE_EXCLUDE_PROFILE})

    def test_stack_folder_names_cover_every_stack_install_folder(self):
        folders = {f.split("/", 1)[1].lower() for f in provlib.STACK_COMPONENT_INSTALL_FOLDER.values()}
        self.assertTrue(folders <= set(provlib.STACK_GAMEDATA_FOLDER_NAMES))
        for name in provlib.STACK_GAMEDATA_FOLDER_NAMES:
            self.assertEqual(provlib.classify_gamedata_entry(name, []), "stack-install", name)

    def test_expansion_replaces_devsourcedmods_and_records_the_enumeration(self):
        prof = {"name": "x", "baseGameDataCopy": "all", "baseGameDataExclude": ["Chatterer"]}
        out = provlib.expand_base_gamedata_profile(prof, ["Squad", "Scatterer", "Chatterer", "Parsek"], "B:/ksp")
        self.assertEqual(out["devSourcedMods"], ["Scatterer"])
        self.assertEqual(out["baseGameDataResolved"], {
            "baseInstall": "B:/ksp", "folders": ["Scatterer"],
            "excluded": {"Chatterer": "profile-exclude", "Parsek": "stack-install",
                         "Squad": "stock-junction"},
            "profileExclude": ["Chatterer"], "linkAssets": False})
        self.assertNotIn("devSourcedMods", prof, "the loaded profile is not mutated")

    def test_expansion_is_a_no_op_without_the_key(self):
        prof = {"name": "stock-minimal", "devSourcedMods": ["000_Harmony"]}
        self.assertIs(provlib.expand_base_gamedata_profile(prof, ["Scatterer"], "B:/ksp"), prof)

    def test_enumeration_drift(self):
        self.assertEqual(provlib.base_gamedata_enumeration_drift(["A", "B"], ["A", "B"]), ([], []))
        self.assertEqual(provlib.base_gamedata_enumeration_drift(["A", "B"], ["B", "C"]), (["C"], ["A"]))


class BaseInstallValidationTests(unittest.TestCase):

    def test_valid_and_legacy_profiles_pass(self):
        self.assertIsNone(provlib.validate_base_install_profile({"devSourcedMods": ["A"]}))
        self.assertIsNone(provlib.validate_base_install_profile(
            {"baseGameDataCopy": "all", "baseGameDataExclude": ["Parsek"],
             "cloneSkipTopLevel": ["CKAN"], "baseInstallReadOnly": True}))

    def test_refusals(self):
        bad = [
            {"baseGameDataCopy": "some"},
            {"baseGameDataCopy": "all", "devSourcedMods": ["A"]},
            {"baseGameDataExclude": ["A"]},
            {"baseGameDataCopy": "all", "baseGameDataExclude": "Parsek"},
            {"cloneSkipTopLevel": [""]},
            {"baseInstallReadOnly": "yes"},
            {"baseInstallReadOnly": True, "baseInstallLinkAssets": "yes"},
            {"baseInstallLinkAssets": True},
            {"baseInstallReadOnly": False, "baseInstallLinkAssets": True},
        ]
        for prof in bad:
            self.assertIsNotNone(provlib.validate_base_install_profile(prof), prof)

    def test_read_only_links_only_with_link_assets(self):
        self.assertTrue(provlib.profile_links_shared_assets({}))
        self.assertTrue(provlib.profile_links_shared_assets({"baseInstallReadOnly": False}))
        self.assertFalse(provlib.profile_links_shared_assets({"baseInstallReadOnly": True}))
        linked = {"baseInstallReadOnly": True, "baseInstallLinkAssets": True}
        self.assertTrue(provlib.profile_links_shared_assets(linked))
        self.assertTrue(provlib.profile_links_base_gamedata_assets(linked))
        for prof in ({}, {"devSourcedMods": ["A"]}, {"baseInstallReadOnly": True},
                     {"baseInstallLinkAssets": True}):
            self.assertFalse(provlib.profile_links_base_gamedata_assets(prof), prof)

    def test_clone_skip_toplevel_is_extra_and_case_insensitive(self):
        self.assertEqual(provlib.clone_toplevel_disposition("CKAN"), "copy")
        self.assertEqual(provlib.clone_toplevel_disposition("ckan", extra_skip=["CKAN"]), "skip")
        self.assertEqual(provlib.clone_toplevel_disposition("PartDatabase.cfg", extra_skip=["PartDatabase.cfg"]),
                         "skip")
        self.assertEqual(provlib.clone_toplevel_disposition("GameData", extra_skip=["GameData"]),
                         "build-gamedata")
        self.assertEqual(provlib.clone_toplevel_disposition("KSP_x64_Data", extra_skip=["KSP_x64_Data"]),
                         "copy-tree-except-junction")

    def test_plan_names_the_read_only_links_and_the_enumeration(self):
        base = {"baseGameDataCopy": "all", "baseInstall": "B:/ksp", "baseInstallReadOnly": True,
                "cloneSkipTopLevel": ["CKAN"], "instanceDir": "automation/steam-mirror"}
        unlinked = [a.detail for a in provlib.build_action_plan(
            {}, provlib.expand_base_gamedata_profile(base, ["Squad", "Scatterer"], "B:/ksp"))]
        self.assertTrue(any("never hard-linked" in d for d in unlinked), unlinked)
        prof = provlib.expand_base_gamedata_profile(
            dict(base, baseInstallLinkAssets=True), ["Squad", "Scatterer"], "B:/ksp")
        self.assertIs(prof["baseGameDataResolved"]["linkAssets"], True)
        plan = provlib.build_action_plan({}, prof)
        details = [a.detail for a in plan]
        self.assertFalse(any("never hard-linked" in d for d in details), details)
        link = [a for a in plan if a.verb == "LINK"]
        self.assertEqual(len(link), 1, details)
        self.assertIn(".unity3d", link[0].detail)
        self.assertIn("nothing in the base is written", link[0].detail)
        self.assertTrue(any("cloneSkipTopLevel" in d for d in details), details)
        self.assertTrue(any("copy 1, exclude Squad (stock-junction)" in d for d in details), details)
        self.assertTrue(any("GameData/Scatterer (dev-sourced" in d for d in details), details)
        legacy = [a.detail for a in provlib.build_action_plan({}, {"devSourcedMods": ["A"]})]
        self.assertFalse(any("never hard-linked" in d or "enumerated" in d for d in legacy))


class BaseLinkDecisionTests(unittest.TestCase):
    """Which file of a read-only base is hard-linked: Unity asset bundles only;
    caches, PluginData, the read-only attribute and every other type (every .cfg) are copies,
    so nothing the game or a mod writes at runtime shares a file with the base."""

    def test_only_asset_bundles_link(self):
        for rel in ("TUFX/Shaders/tufx.unity3d", "Parallax_StockTerrainTextures/a.UNITY3D",
                    "Mod\\Assets\\a.bundle", "Shabby/Shaders/a.shab"):
            self.assertEqual(provlib.base_gamedata_file_link_decision(rel), provlib.BASE_LINK, rel)
        # A loose picture, sound, model, plugin or archive is a file a mod or KSP can
        # save again (the editor writes Parts/@thumbs/*.png).
        for rel in ("ReStockPlus/Parts/@thumbs/restock-antenna_icon0.png", "Mod/a.dds", "Mod/a.wav",
                    "Mod/a.mu", "Mod/a.dll", "000_KSPBurst/KSPBurst.zip", "Mod/a.truecolor"):
            self.assertEqual(provlib.base_gamedata_file_link_decision(rel),
                             provlib.BASE_LINK_COPY_TYPE, rel)

    def test_caches_are_copied_whatever_their_type(self):
        for rel in ("KSPCommunityFixes/PluginData/TextureCache/abc",
                    "KSPCommunityFixes/PluginData/TextureCache/a.png", "Kopernicus/Cache/k.bin",
                    "ScattererAtmosphereCache/PluginData/a.half", "Mod/x.dllcache",
                    "Mod/MyCACHE/a.dds"):
            self.assertEqual(provlib.base_gamedata_file_link_decision(rel),
                             provlib.BASE_LINK_COPY_CACHE, rel)

    def test_a_folder_the_game_writes_at_runtime_is_copied_whatever_the_type(self):
        for rel in ("StockVolumetricClouds/Clouds/Textures/PluginData/Kerbin/base/x.dds",
                    "WaypointManager/PluginData/Icons/a.png", "Mod/plugindata/a.dll",
                    "Mod/PluginData/a.unity3d", "Mod\\PluginData\\settings.xml"):
            self.assertEqual(provlib.base_gamedata_file_link_decision(rel),
                             provlib.BASE_LINK_COPY_RUNTIME_DIR, rel)

    def test_every_other_type_is_copied(self):
        for rel in ("Squad/Parts/a/part.cfg", "Scatterer/config/Settings.cfg",
                    "EnvironmentalVisualEnhancements/x.cfg",
                    "Mod/readme.txt", "Scatterer/shaders/scatterershaders-windows",
                    "Mod/a.json", "Blackrack_TUFX.cfg", "Mod/x.bin", "Mod/x.sdf", ""):
            self.assertEqual(provlib.base_gamedata_file_link_decision(rel),
                             provlib.BASE_LINK_COPY_TYPE, rel)

    def test_a_read_only_attribute_file_is_copied(self):
        self.assertEqual(provlib.base_gamedata_file_link_decision("Mod/a.unity3d", read_only_attr=True),
                         provlib.BASE_LINK_COPY_READONLY_ATTR)

    def test_no_writable_text_type_is_in_the_link_list(self):
        for ext in (".cfg", ".txt", ".xml", ".json", ".bin", ".half", ".dat", ".csv", ".log",
                    ".version", ".configcache", ".sfs", ".craft",
                    ".png", ".dds", ".dll"):
            self.assertNotIn(ext, provlib.BASE_LINK_FILE_EXTENSIONS, ext)


class SteamMirrorProfileTests(unittest.TestCase):
    """steam-mirror is the owner's Steam install with all its mods, for the render
    lanes of todo RENDER-PROBE-WHITE-MASK (Scatterer, EVE). The base keys belong to
    it alone, so every other profile keeps its exact behaviour."""

    def test_the_profile(self):
        p = _load("steam-mirror.toml")
        self.assertEqual(p["name"], "steam-mirror")
        self.assertEqual(p["instanceDir"], "automation/steam-mirror")
        self.assertEqual(p["baseInstall"],
                         "C:/Program Files (x86)/Steam/steamapps/common/Kerbal Space Program")
        self.assertTrue(provlib.is_absolute_install_path(p["baseInstall"]))
        self.assertIs(p["baseInstallReadOnly"], True)
        self.assertIs(p["baseInstallLinkAssets"], True)
        self.assertTrue(provlib.profile_links_base_gamedata_assets(p))
        self.assertEqual(p["baseGameDataCopy"], "all")
        self.assertNotIn("devSourcedMods", p)
        self.assertNotIn("optionalMods", p)
        for name in ("Parsek", "kRPC", "MechJeb2", "KRPC.MechJeb", "TestingTools"):
            self.assertIn(name, p["baseGameDataExclude"])
            self.assertIsNotNone(provlib.base_gamedata_exclusion_reason(name, p["baseGameDataExclude"]))
        self.assertIn("PartDatabase.cfg", p["cloneSkipTopLevel"])
        self.assertIsNone(provlib.validate_base_install_profile(p))

    def test_it_keeps_the_owner_graphics_settings(self):
        settings = _load("steam-mirror.toml")["settings"]
        for key in ("QUALITY_PRESET", "TEXTURE_QUALITY", "SHADOWS_QUALITY", "TERRAIN_SHADER_QUALITY"):
            self.assertNotIn(key, settings, key)
        mc = _load("modded-compat.toml")["settings"]
        for key, value in settings.items():
            self.assertEqual(mc.get(key), value, "steam-mirror differs from modded-compat at %r" % key)

    def test_its_port_block_and_tier_lists(self):
        self.assertEqual(slots.PROFILE_PORT_BASE["steam-mirror"], 50100)
        self.assertEqual(slots.krpc_ports("steam-mirror", 1), (50100, 50101))

    def test_no_other_profile_carries_a_base_key(self):
        others = sorted(f for f in os.listdir(PROFILES_DIR)
                        if f.endswith(".toml") and f != "steam-mirror.toml")
        self.assertTrue(others)
        for name in others:
            p = _load(name)
            self.assertFalse(provlib.is_absolute_install_path(p.get("baseInstall", "")), name)
            for key in BASE_KEYS:
                self.assertNotIn(key, p, "%s: %s" % (name, key))


def _write(path, data=b"x"):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as fh:
        fh.write(data)


class BaseInstallShellTests(unittest.TestCase):
    """The shell over a temp base install OUTSIDE the temp umbrella root."""

    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        root = self._tmp.name
        self.um = os.path.join(root, "umbrella")
        self.base = os.path.join(root, "steam", "Kerbal Space Program")
        gd = os.path.join(self.base, "GameData")
        for name in ("Scatterer/Scatterer.unity3d", "Scatterer/config/Settings.cfg",
                     "StockVolumetricClouds/x.cfg", "StockVolumetricClouds/Textures/PluginData/k.dds",
                     "KSPCommunityFixes/PluginData/TextureCache/t.png", "Squad/a.cfg",
                     "SquadExpansion/b.cfg", "Parsek/Plugins/Parsek.dll", "kRPC/KRPC.dll"):
            _write(os.path.join(gd, *name.split("/")))
        _write(os.path.join(gd, "ModuleManager.4.3.0.dll"))
        _write(os.path.join(gd, "ModuleManager.ConfigCache"))
        data = os.path.join(self.base, "KSP_x64_Data")
        _write(os.path.join(data, "sharedassets0.assets"), b"A" * 16)
        _write(os.path.join(data, "Managed", "Assembly-CSharp.dll"))
        _write(os.path.join(self.base, "KSP_x64.exe"))
        _write(os.path.join(self.base, "PartDatabase.cfg"))
        _write(os.path.join(self.base, "CKAN", "registry.json"))
        _write(os.path.join(self.base, "saves", "s", "persistent.sfs"))
        os.makedirs(self.um)
        self.profile = {"name": "steam-mirror", "baseInstall": self.base, "baseInstallReadOnly": True,
                        "baseInstallLinkAssets": True,
                        "instanceDir": "automation/steam-mirror", "baseGameDataCopy": "all",
                        "baseGameDataExclude": ["Parsek", "kRPC"],
                        "cloneSkipTopLevel": ["CKAN", "PartDatabase.cfg"]}
        self._print = mock.patch("builtins.print")
        self._print.start()

    def tearDown(self):
        self._print.stop()
        provision._NEVER_CLEAR_ATTR_ON_SHARED_FILES["on"] = False
        for r, _, names in os.walk(self._tmp.name):
            for n in names:
                os.chmod(os.path.join(r, n), stat.S_IWRITE | stat.S_IREAD)
        self._tmp.cleanup()

    def _ctx(self, dry_run=False):
        return provision.ProvisionContext(
            profile_name="steam-mirror", pins={}, profile=dict(self.profile), umbrella_root=self.um,
            dry_run=dry_run, repair=False, parsek_dll_override=None, copy=1)

    def test_expand_enumerates_the_base_gamedata(self):
        ctx = self._ctx()
        provision._expand_base_gamedata(ctx)
        self.assertEqual(ctx.profile["devSourcedMods"],
                         ["KSPCommunityFixes", "ModuleManager.4.3.0.dll", "Scatterer",
                          "StockVolumetricClouds"])
        self.assertEqual(ctx.profile["baseGameDataResolved"]["excluded"]["ModuleManager.ConfigCache"],
                         "mm-cache")
        self.assertTrue(any("copy=4 excluded=5" in l for l in ctx.log_lines), ctx.log_lines)

    def test_expand_leaves_a_legacy_profile_alone(self):
        ctx = provision.ProvisionContext(
            profile_name="stock-minimal", pins={}, profile={"devSourcedMods": ["A"]},
            umbrella_root=self.um, dry_run=True, repair=False, parsek_dll_override=None)
        before = ctx.profile
        provision._expand_base_gamedata(ctx)
        self.assertIs(ctx.profile, before)
        self.assertEqual(ctx.log_lines, [])

    def _base(self, *parts):
        return os.path.join(self.base, *parts)

    def test_clone_surface_links_shared_assets_and_honours_the_skips(self):
        ctx = self._ctx()
        provision._clone_mutable_surface(ctx)
        inst = ctx.instance_dir
        a_base = self._base("KSP_x64_Data", "sharedassets0.assets")
        a_inst = os.path.join(inst, "KSP_x64_Data", "sharedassets0.assets")
        self.assertTrue(os.path.samefile(a_base, a_inst), "shared assets are hard-linked")
        m_base = self._base("KSP_x64_Data", "Managed", "Assembly-CSharp.dll")
        m_inst = os.path.join(inst, "KSP_x64_Data", "Managed", "Assembly-CSharp.dll")
        self.assertFalse(os.path.samefile(m_base, m_inst), "the rest of the surface is copied")
        self.assertTrue(os.path.isfile(os.path.join(inst, "KSP_x64.exe")))
        for skipped in ("CKAN", "PartDatabase.cfg", "saves", "GameData"):
            self.assertFalse(os.path.exists(os.path.join(inst, skipped)), skipped)
        self.assertTrue(any("shared asset files hard-linked, the base is never written" in l
                            for l in ctx.log_lines), ctx.log_lines)

    def test_clone_surface_copies_a_read_only_attribute_shared_asset(self):
        a_base = self._base("KSP_x64_Data", "sharedassets0.assets")
        os.chmod(a_base, stat.S_IREAD)
        ctx = self._ctx()
        provision._clone_mutable_surface(ctx)
        a_inst = os.path.join(ctx.instance_dir, "KSP_x64_Data", "sharedassets0.assets")
        self.assertFalse(os.path.samefile(a_base, a_inst))
        self.assertEqual(os.stat(a_base).st_nlink, 1)
        self.assertFalse(os.stat(a_base).st_mode & stat.S_IWUSR, "the base attribute is untouched")

    def test_clone_surface_without_link_assets_copies_everything(self):
        del self.profile["baseInstallLinkAssets"]
        ctx = self._ctx()
        provision._clone_mutable_surface(ctx)
        a_base = self._base("KSP_x64_Data", "sharedassets0.assets")
        a_inst = os.path.join(ctx.instance_dir, "KSP_x64_Data", "sharedassets0.assets")
        self.assertFalse(os.path.samefile(a_base, a_inst), "a read-only base is never hard-linked")
        self.assertEqual(os.stat(a_base).st_nlink, 1)
        self.assertTrue(any("never hard-linked" in l for l in ctx.log_lines))

    def _place_mods(self, ctx):
        provision._expand_base_gamedata(ctx)
        gd_inst = os.path.join(ctx.instance_dir, "GameData")
        hashes = {}
        for name in ctx.profile["devSourcedMods"]:
            hashes[name] = provision._copy_and_verify_dev_mod(
                ctx, name, self._base("GameData", name), os.path.join(gd_inst, name))
        return gd_inst, hashes

    def test_dev_mods_link_assets_and_copy_what_may_be_written(self):
        ctx = self._ctx()
        gd_inst, hashes = self._place_mods(ctx)
        self.assertFalse(ctx.aborted, ctx.log_lines)
        self.assertTrue(all(hashes.values()), hashes)
        linked = ("Scatterer/Scatterer.unity3d",)
        copied = ("ModuleManager.4.3.0.dll", "StockVolumetricClouds/Textures/PluginData/k.dds", "Scatterer/config/Settings.cfg", "StockVolumetricClouds/x.cfg",
                  "KSPCommunityFixes/PluginData/TextureCache/t.png")
        for rel in linked:
            self.assertTrue(os.path.samefile(self._base("GameData", *rel.split("/")),
                                             os.path.join(gd_inst, *rel.split("/"))), rel)
        for rel in copied:
            b = self._base("GameData", *rel.split("/"))
            self.assertFalse(os.path.samefile(b, os.path.join(gd_inst, *rel.split("/"))), rel)
            self.assertEqual(os.stat(b).st_nlink, 1, rel)
        self.assertEqual(ctx.base_link_totals["linked"], 1)
        self.assertEqual(ctx.base_link_totals["copied"], 5)

    def test_a_runtime_write_to_a_copied_file_never_reaches_the_base(self):
        ctx = self._ctx()
        gd_inst, _ = self._place_mods(ctx)
        with open(os.path.join(gd_inst, "Scatterer", "config", "Settings.cfg"), "wb") as fh:
            fh.write(b"edited in game")
        with open(self._base("GameData", "Scatterer", "config", "Settings.cfg"), "rb") as fh:
            self.assertEqual(fh.read(), b"x")

    def _stock(self, build=None):
        """The umbrella's dev install, the home of the stock payload."""
        dev = os.path.join(self.um, "Kerbal Space Program")
        for name in ("Squad/squadcorefx.ksp", "SquadExpansion/b.cfg"):
            _write(os.path.join(dev, "GameData", *name.split("/")))
        if build is not None:
            _write(os.path.join(dev, "buildID64.txt"), build)
        return dev

    def test_the_stock_payload_comes_from_the_dev_install_never_from_the_base(self):
        dev = self._stock()
        ctx = self._ctx(dry_run=True)
        provision._expand_base_gamedata(ctx)
        junctions, _ = provision.phase_clone(ctx)
        self.assertFalse(ctx.aborted, ctx.log_lines)
        self.assertEqual(junctions, {
            "GameData/Squad": os.path.join(dev, "GameData", "Squad"),
            "GameData/SquadExpansion": os.path.join(dev, "GameData", "SquadExpansion")})

    def test_clone_refuses_a_junction_into_the_base_before_any_write(self):
        for target in (self._base("GameData", "Squad"), self.base):
            ctx = self._ctx()
            self.assertFalse(provision._check_stock_payload(ctx, {"GameData/Squad": target}))
            self.assertTrue(ctx.aborted)
            self.assertIn("EC-16", ctx.abort_reason + "\n".join(ctx.log_lines))
        ctx = self._ctx()
        with mock.patch.object(provision.ProvisionContext, "stock_install",
                               new_callable=mock.PropertyMock, return_value=self.base):
            provision.phase_clone(ctx)
        self.assertTrue(ctx.aborted)
        self.assertFalse(os.path.lexists(os.path.join(ctx.instance_dir, "GameData")))

    def test_clone_refuses_a_stock_payload_of_another_ksp_build(self):
        _write(self._base("buildID64.txt"), b"1")
        self._stock(build=b"2")
        ctx = self._ctx()
        self.assertFalse(provision._check_stock_payload(ctx, {}))
        self._stock(build=b"1")
        ctx = self._ctx()
        self.assertTrue(provision._check_stock_payload(ctx, {}), ctx.log_lines)

    def _link_dir(self, target, link):
        os.makedirs(os.path.dirname(link), exist_ok=True)
        if os.name == "nt":
            self.assertEqual(provision._make_junction(link, target).returncode, 0)
        else:
            os.symlink(target, link, target_is_directory=True)
        self.addCleanup(lambda: os.path.lexists(link) and provision._unlink_reparse_point(link))

    def test_verify_sees_a_junction_and_a_writable_link_into_the_base(self):
        ctx = self._ctx()
        gd_inst, _ = self._place_mods(ctx)
        self.assertEqual(provision._paths_shared_with_base(ctx), ([], 1))
        self._link_dir(os.path.join(self._stock(), "GameData", "Squad"), os.path.join(gd_inst, "Squad"))
        self.assertEqual(provision._paths_shared_with_base(ctx), ([], 1))
        self._link_dir(self._base("GameData", "SquadExpansion"), os.path.join(gd_inst, "SquadExpansion"))
        cfg = os.path.join(gd_inst, "Scatterer", "config", "Settings.cfg")
        os.remove(cfg)
        os.link(self._base("GameData", "Scatterer", "config", "Settings.cfg"), cfg)
        # Another name than the base's, and outside GameData: still the base's file.
        os.link(self._base("GameData", "Scatterer", "Scatterer.unity3d"),
                os.path.join(ctx.instance_dir, "other.dll"))
        bad, linked = provision._paths_shared_with_base(ctx)
        self.assertEqual(bad, ["GameData/Scatterer/config/Settings.cfg", "GameData/SquadExpansion",
                               "other.dll"])
        self.assertEqual(linked, 1)
        self.assertFalse(provision.phase_verify(ctx, {"components": {}}))
        self.assertEqual([d.field for d in ctx.verify_drift],
                         ["baseInstall.shared." + rel for rel in bad])
        self.assertEqual(len(provlib.plan_repair(ctx.verify_drift).unrepairable), 3)

    def test_a_reprovision_replaces_a_link_an_older_rule_made(self):
        self._stock()
        ctx = self._ctx()
        gd_inst, hashes = self._place_mods(ctx)
        k = ("StockVolumetricClouds", "Textures", "PluginData", "k.dds")
        inst = os.path.join(gd_inst, *k)
        os.remove(inst)
        os.link(self._base("GameData", *k), inst)
        ctx.prior_complete = True
        ctx.prior_manifest = {"devSourcedMods": hashes}
        with mock.patch.object(provision, "_create_junctions"):
            _, status = provision.phase_clone(ctx)
        self.assertFalse(ctx.aborted, ctx.log_lines)
        self.assertEqual(status, hashes)
        self.assertFalse(os.path.samefile(self._base("GameData", *k), inst))
        self.assertEqual(os.stat(self._base("GameData", *k)).st_nlink, 1)
        replaced = [l for l in ctx.log_lines if "copied GameData/" in l]
        self.assertEqual(len(replaced), 1, replaced)

    def test_a_recopy_over_a_linked_file_unlinks_first(self):
        ctx = self._ctx()
        gd_inst, _ = self._place_mods(ctx)
        provision._copy_one(self._base("KSP_x64.exe"), os.path.join(gd_inst, "Scatterer", "Scatterer.unity3d"))
        with open(self._base("GameData", "Scatterer", "Scatterer.unity3d"), "rb") as fh:
            self.assertEqual(fh.read(), b"x")
        self.assertEqual(os.stat(self._base("GameData", "Scatterer", "Scatterer.unity3d")).st_nlink, 1)

    def test_repair_relinks_through_the_same_rule(self):
        ctx = self._ctx()
        gd_inst, _ = self._place_mods(ctx)
        dll = os.path.join(gd_inst, "Scatterer", "Scatterer.unity3d")
        os.remove(dll)
        provision._repair_dev_mods(ctx, ["Scatterer"])
        self.assertTrue(os.path.samefile(self._base("GameData", "Scatterer", "Scatterer.unity3d"), dll))
        cfg = os.path.join(gd_inst, "Scatterer", "config", "Settings.cfg")
        self.assertFalse(os.path.samefile(self._base("GameData", "Scatterer", "config", "Settings.cfg"), cfg))

    def test_a_legacy_profile_still_copies_its_dev_mods(self):
        ctx = provision.ProvisionContext(
            profile_name="stock-minimal", pins={}, profile={"devSourcedMods": ["Scatterer"],
                                                           "baseInstall": self.base,
                                                           "instanceDir": "automation/stock-minimal"},
            umbrella_root=self.um, dry_run=False, repair=False, parsek_dll_override=None)
        dst = os.path.join(ctx.instance_dir, "GameData", "Scatterer")
        self.assertTrue(provision._copy_and_verify_dev_mod(ctx, "Scatterer",
                                                           self._base("GameData", "Scatterer"), dst))
        self.assertFalse(os.path.samefile(self._base("GameData", "Scatterer", "Scatterer.unity3d"),
                                          os.path.join(dst, "Scatterer.unity3d")))

    def test_unlink_never_clears_an_attribute_of_a_shared_file_on_a_read_only_base(self):
        a = os.path.join(self._tmp.name, "a.dds")
        b = os.path.join(self._tmp.name, "b.dds")
        _write(a)
        os.link(a, b)
        provision._NEVER_CLEAR_ATTR_ON_SHARED_FILES["on"] = True
        with mock.patch.object(provision.os, "unlink", side_effect=PermissionError("held")), \
                mock.patch.object(provision.os, "chmod") as chmod:
            with self.assertRaises(PermissionError):
                provision._unlink_existing_file(b)
            chmod.assert_not_called()
        provision._NEVER_CLEAR_ATTR_ON_SHARED_FILES["on"] = False
        with mock.patch.object(provision.os, "unlink", side_effect=PermissionError("held")), \
                mock.patch.object(provision.os, "chmod") as chmod:
            with self.assertRaises(PermissionError):
                provision._unlink_existing_file(b)
            chmod.assert_called_once()

    def test_measured_copy_leaves_out_what_is_linked(self):
        ctx = self._ctx()
        provision._expand_base_gamedata(ctx)
        mods = ctx.profile["devSourcedMods"]
        bytes_linked = provision._measure_copy_bytes(ctx, mods)
        del self.profile["baseInstallLinkAssets"]
        ctx_copy = self._ctx()
        provision._expand_base_gamedata(ctx_copy)
        bytes_copied = provision._measure_copy_bytes(ctx_copy, mods)
        # 16 shared-asset bytes + the 1-byte linked GameData file.
        self.assertEqual(bytes_copied - bytes_linked, 17)

    def test_dry_run_clone_logs_the_copy_and_link_estimate(self):
        ctx = self._ctx(dry_run=True)
        provision._expand_base_gamedata(ctx)
        provision.phase_clone(ctx)
        self.assertTrue(any("dry-run size GameData/Scatterer copy=1 link=1" in l
                            for l in ctx.log_lines), ctx.log_lines)
        self.assertTrue(any("dry-run estimate copy=" in l and "hard-link=17 (GameData=1, "
                            "KSP data shared assets=16)" in l for l in ctx.log_lines), ctx.log_lines)
        self.assertFalse(os.path.exists(ctx.instance_dir), "a dry run writes nothing")

    def test_manifest_records_the_enumeration_and_verify_rechecks_it(self):
        ctx = self._ctx(dry_run=True)
        provision._expand_base_gamedata(ctx)
        with mock.patch.object(provision, "_git_head", return_value="h"), \
                mock.patch.object(provision, "_buildid64_sha", return_value=None), \
                mock.patch.object(provision, "_managed_stat_dict", return_value={}):
            manifest = provision.phase_manifest(ctx, {}, {}, {}, {}, {})
        self.assertEqual(manifest["baseGameData"]["folders"],
                         ["KSPCommunityFixes", "ModuleManager.4.3.0.dll", "Scatterer",
                          "StockVolumetricClouds"])
        self.assertIs(manifest["baseGameData"]["linkAssets"], True)
        self.assertNotIn("baseGameData", provlib.project_admission(manifest).keys())

        ctx.dry_run = False
        os.makedirs(ctx.instance_dir, exist_ok=True)
        manifest = {"components": {}, "baseGameData": manifest["baseGameData"]}
        self.assertTrue(provision.phase_verify(ctx, manifest), ctx.log_lines)
        self.assertTrue(any("base GameData enumeration OK" in l for l in ctx.log_lines))
        _write(os.path.join(self.base, "GameData", "Trajectories", "t.dll"))
        self.assertFalse(provision.phase_verify(ctx, manifest))
        fields = [d.field for d in ctx.verify_drift]
        self.assertEqual(fields, ["baseGameData.folders"])
        self.assertEqual(provlib.plan_repair(ctx.verify_drift).unrepairable, ("baseGameData.folders",))

    def test_legacy_manifest_has_no_base_record(self):
        ctx = provision.ProvisionContext(
            profile_name="stock-minimal", pins={}, profile={"devSourcedMods": []},
            umbrella_root=self.um, dry_run=True, repair=False, parsek_dll_override=None)
        with mock.patch.object(provision, "_git_head", return_value="h"), \
                mock.patch.object(provision, "_buildid64_sha", return_value=None), \
                mock.patch.object(provision, "_managed_stat_dict", return_value={}):
            manifest = provision.phase_manifest(ctx, {}, {}, {}, {}, {})
        self.assertNotIn("baseGameData", manifest)

    def test_main_refuses_an_invalid_base_profile(self):
        with mock.patch.object(provision, "load_toml",
                               side_effect=[{}, {"baseGameDataCopy": "all", "devSourcedMods": ["A"]}]), \
                mock.patch.object(provision.os.path, "isfile", return_value=True):
            rc = provision.main(["--profile", "steam-mirror", "--dry-run", "--umbrella-root", self.um])
        self.assertEqual(rc, 2)


if __name__ == "__main__":
    unittest.main()
