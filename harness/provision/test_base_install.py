"""External, read-only base installs (profile steam-mirror).

Pure cells pin the base-install keys (absolute ``baseInstall``,
``baseInstallReadOnly``, ``baseGameDataCopy = "all"``,
``baseGameDataExclude``, ``cloneSkipTopLevel``); shell cells drive the
enumeration, the clone (every file a real copy, nothing shared with the base), the
refusal of a copy that leads out of the umbrella, the manifest record and the VERIFY re-enumeration over a temp base install. Nothing here runs
KSP or touches a real install.

    python -m unittest discover -s harness/provision
"""

import os
import stat
import tempfile
import tomllib
import unittest
from unittest import mock

import provision  # first: it puts harness/lib on the path
import outsidelinks
import provlib
import slots

HERE = os.path.dirname(os.path.abspath(__file__))
PROFILES_DIR = os.path.join(HERE, "profiles")
MAKE_JUNCTION = provision._make_junction
BASE_KEYS = ("baseInstallReadOnly", "baseGameDataCopy",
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
            "profileExclude": ["Chatterer"]})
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
            {"baseInstallReadOnly": True, "baseInstallLinkAssets": True},
        ]
        for prof in bad:
            self.assertIsNotNone(provlib.validate_base_install_profile(prof), prof)

    def test_a_read_only_base_is_never_linked(self):
        self.assertTrue(provlib.profile_links_shared_assets({}))
        self.assertTrue(provlib.profile_links_shared_assets({"baseInstallReadOnly": False}))
        self.assertFalse(provlib.profile_links_shared_assets({"baseInstallReadOnly": True}))

    def test_clone_skip_toplevel_is_extra_and_case_insensitive(self):
        self.assertEqual(provlib.clone_toplevel_disposition("CKAN"), "copy")
        self.assertEqual(provlib.clone_toplevel_disposition("ckan", extra_skip=["CKAN"]), "skip")
        self.assertEqual(provlib.clone_toplevel_disposition("PartDatabase.cfg", extra_skip=["PartDatabase.cfg"]),
                         "skip")
        self.assertEqual(provlib.clone_toplevel_disposition("GameData", extra_skip=["GameData"]),
                         "build-gamedata")
        self.assertEqual(provlib.clone_toplevel_disposition("KSP_x64_Data", extra_skip=["KSP_x64_Data"]),
                         "copy-tree-except-junction")

    def test_plan_names_the_read_only_copy_and_the_enumeration(self):
        base = {"baseGameDataCopy": "all", "baseInstall": "B:/ksp", "baseInstallReadOnly": True,
                "cloneSkipTopLevel": ["CKAN"], "instanceDir": "automation/steam-mirror"}
        prof = provlib.expand_base_gamedata_profile(base, ["Squad", "Scatterer"], "B:/ksp")
        plan = provlib.build_action_plan({}, prof)
        details = [a.detail for a in plan]
        self.assertTrue(any("every file is a real copy, never hard-linked" in d for d in details), details)
        self.assertFalse([a for a in plan if a.verb == "LINK"], details)
        self.assertTrue(any("cloneSkipTopLevel" in d for d in details), details)
        self.assertTrue(any("copy 1, exclude Squad (stock-junction)" in d for d in details), details)
        self.assertTrue(any("GameData/Scatterer (dev-sourced" in d for d in details), details)
        legacy = [a.detail for a in provlib.build_action_plan({}, {"devSourcedMods": ["A"]})]
        self.assertFalse(any("never hard-linked" in d or "enumerated" in d for d in legacy))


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
        self.assertFalse(provlib.profile_links_shared_assets(p))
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

    @staticmethod
    def _tree(root):
        """Every folder and file below ``root``, a file with its date and bytes."""
        out = {}
        for r, dirs, names in os.walk(root):
            out.update({os.path.join(r, d): None for d in dirs})
            for n in names:
                with open(os.path.join(r, n), "rb") as fh:
                    out[os.path.join(r, n)] = (os.stat(fh.name).st_mtime_ns, fh.read())
        return out

    def _base(self, *parts):
        return os.path.join(self.base, *parts)

    def test_clone_surface_copies_everything_and_honours_the_skips(self):
        ctx = self._ctx()
        provision._clone_mutable_surface(ctx)
        inst = ctx.instance_dir
        for rel in ("KSP_x64_Data/sharedassets0.assets", "KSP_x64_Data/Managed/Assembly-CSharp.dll",
                    "KSP_x64.exe"):
            base = self._base(*rel.split("/"))
            self.assertFalse(os.path.samefile(base, os.path.join(inst, *rel.split("/"))), rel)
            self.assertEqual(os.stat(base).st_nlink, 1, rel)
        for skipped in ("CKAN", "PartDatabase.cfg", "saves", "GameData"):
            self.assertFalse(os.path.exists(os.path.join(inst, skipped)), skipped)
        self.assertTrue(any("never hard-linked" in l for l in ctx.log_lines))

    def _place_mods(self, ctx):
        provision._expand_base_gamedata(ctx)
        gd_inst = os.path.join(ctx.instance_dir, "GameData")
        hashes = {}
        for name in ctx.profile["devSourcedMods"]:
            hashes[name] = provision._copy_and_verify_dev_mod(
                ctx, name, self._base("GameData", name), os.path.join(gd_inst, name))
        return gd_inst, hashes

    def _same_file_names(self, path):
        """outsidelinks.hard_link_names for any system: every file of the temp tree that
        is the same file."""
        st = os.stat(path)
        out = []
        for r, _, names in os.walk(self._tmp.name):
            for n in names:
                p = os.path.join(r, n)
                o = os.lstat(p)
                if (o.st_dev, o.st_ino) == (st.st_dev, st.st_ino):
                    out.append(os.path.realpath(p))
        return out

    @staticmethod
    def _make_link(link, target):
        """provision._make_junction where mklink does not exist."""
        if os.name == "nt":
            return MAKE_JUNCTION(link, target)
        if os.path.lexists(link):
            os.unlink(link)
        os.symlink(target, link, target_is_directory=True)
        return mock.Mock(returncode=0)

    def _names(self):
        return mock.patch.object(outsidelinks, "hard_link_names", self._same_file_names)

    def test_dev_mods_are_real_copies(self):
        ctx = self._ctx()
        gd_inst, hashes = self._place_mods(ctx)
        self.assertFalse(ctx.aborted, ctx.log_lines)
        self.assertTrue(all(hashes.values()), hashes)
        for rel in ("Scatterer/Scatterer.unity3d", "ModuleManager.4.3.0.dll",
                    "StockVolumetricClouds/Textures/PluginData/k.dds", "Scatterer/config/Settings.cfg"):
            b = self._base("GameData", *rel.split("/"))
            self.assertFalse(os.path.samefile(b, os.path.join(gd_inst, *rel.split("/"))), rel)
            self.assertEqual(os.stat(b).st_nlink, 1, rel)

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
            self.assertFalse(provision._check_clone_sources(ctx, {"GameData/Squad": target}))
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
        self.assertFalse(provision._check_clone_sources(ctx, {}))
        self._stock(build=b"1")
        ctx = self._ctx()
        self.assertTrue(provision._check_clone_sources(ctx, {}), ctx.log_lines)

    def _link_dir(self, target, link):
        os.makedirs(os.path.dirname(link), exist_ok=True)
        if os.name == "nt":
            self.assertEqual(provision._make_junction(link, target).returncode, 0)
        else:
            os.symlink(target, link, target_is_directory=True)
        self.addCleanup(lambda: os.path.lexists(link) and provision._unlink_reparse_point(link))

    def test_clone_refuses_a_stock_payload_that_leads_out_of_the_umbrella(self):
        """Every profile: the junction target is the dev install, but a file or a folder
        in it is shared with a game elsewhere."""
        dev = self._stock()
        self.profile = {"instanceDir": "automation/stock-minimal", "baseInstall": "Kerbal Space Program"}
        target = os.path.join(dev, "GameData", "Squad")
        with self._names():
            self.assertTrue(provision._check_clone_sources(self._ctx(), {"GameData/Squad": target}))
            os.link(self._base("GameData", "Squad", "a.cfg"), os.path.join(target, "a.cfg"))
            ctx = self._ctx()
            self.assertFalse(provision._check_clone_sources(ctx, {"GameData/Squad": target}))
        self.assertIn("a.cfg", ctx.abort_reason)

    def test_preflight_refuses_a_copy_that_is_a_link_out_before_any_write(self):
        """Every profile, and also when only its GameData is the link: the provision log
        is the first write and lies below it."""
        self._stock()
        self.profile = {"instanceDir": "automation/stock-minimal", "baseInstall": "Kerbal Space Program"}
        before = self._tree(self.base)
        for name, rel, target in (("a", "", self.base), ("b", "GameData", os.path.join(self.base, "GameData"))):
            self.profile["instanceDir"] = "automation/" + name
            ctx = self._ctx()
            self._link_dir(target, os.path.normpath(os.path.join(ctx.instance_dir, rel)))
            provision.phase_preflight(ctx)
            self.assertTrue(ctx.aborted)
            self.assertIn("EC-16", ctx.abort_reason)
            self.assertIn("leads out of the umbrella", ctx.abort_reason)
        self.assertEqual(self._tree(self.base), before)

    def test_settings_are_never_written_through_a_link(self):
        _write(self._base("settings.cfg"), b"OWNER = 1\n")
        ctx = self._ctx()
        os.makedirs(ctx.instance_dir)
        out = os.path.join(ctx.instance_dir, "settings.cfg")
        os.link(self._base("settings.cfg"), out)
        ctx.profile["settings"] = {"SCREEN": "0"}
        provision.phase_settings(ctx)
        self.assertFalse(ctx.aborted, ctx.abort_reason)
        with open(self._base("settings.cfg"), "rb") as fh:
            self.assertEqual(fh.read(), b"OWNER = 1\n")
        with open(out, "rb") as fh:
            self.assertIn(b"SCREEN = 0", fh.read())

    def test_verify_sees_a_junction_and_a_hard_link_out_of_the_umbrella(self):
        ctx = self._ctx()
        gd_inst, _ = self._place_mods(ctx)
        self._link_dir(os.path.join(self._stock(), "GameData", "Squad"), os.path.join(gd_inst, "Squad"))
        with self._names():
            self.assertTrue(provision.phase_verify(ctx, {"components": {}}), ctx.log_lines)
        self._link_dir(self._base("GameData", "SquadExpansion"), os.path.join(gd_inst, "SquadExpansion"))
        # Another name than the base's, and outside GameData: still the base's file.
        os.link(self._base("GameData", "Scatterer", "Scatterer.unity3d"),
                os.path.join(ctx.instance_dir, "other.dll"))
        with self._names():
            self.assertFalse(provision.phase_verify(ctx, {"components": {}}))
        self.assertEqual(sorted(d.field for d in ctx.verify_drift),
                         ["outsideLink.GameData/SquadExpansion", "outsideLink.other.dll"])
        self.assertEqual(len(provlib.plan_repair(ctx.verify_drift).unrepairable), 2)

    def test_a_reprovision_replaces_every_link_an_older_rule_made(self):
        dev = self._stock()
        ctx = self._ctx()
        gd_inst, hashes = self._place_mods(ctx)
        provision._clone_mutable_surface(ctx)
        # In a PluginData folder, which the mod's content hash does not cover.
        rels = ("GameData/StockVolumetricClouds/Textures/PluginData/k.dds",
                "KSP_x64_Data/sharedassets0.assets")
        for rel in rels:
            inst = os.path.join(ctx.instance_dir, *rel.split("/"))
            os.remove(inst)
            os.link(self._base(*rel.split("/")), inst)
        for name in ("Squad", "SquadExpansion"):
            self._link_dir(self._base("GameData", name), os.path.join(gd_inst, name))
        # Entries of an older provision that the base no longer has.
        os.link(self._base("GameData", "Squad", "a.cfg"), os.path.join(gd_inst, "Old.dll"))
        os.makedirs(os.path.join(gd_inst, "OldMod"))
        os.link(self._base("GameData", "Squad", "a.cfg"), os.path.join(gd_inst, "OldMod", "a.cfg"))
        ctx.prior_complete = True
        ctx.prior_manifest = {"devSourcedMods": hashes}
        with self._names(), mock.patch.object(provision, "_clone_surface_skips", return_value=True), \
                mock.patch.object(provision, "_precheck_free_space", return_value=True), \
                mock.patch.object(provision, "_make_junction", self._make_link):
            _, status = provision.phase_clone(ctx)
            self.assertFalse(ctx.aborted, ctx.log_lines)
            self.assertEqual(outsidelinks.find(ctx.instance_dir, [self.um]), [])
        self.assertEqual(status, hashes)
        self.assertFalse(os.path.exists(os.path.join(gd_inst, "Old.dll")))
        self.assertFalse(os.path.exists(os.path.join(gd_inst, "OldMod")))
        for rel in rels:
            self.assertEqual(os.stat(self._base(*rel.split("/"))).st_nlink, 1, rel)
        self.assertEqual(os.path.realpath(os.path.join(gd_inst, "Squad")),
                         os.path.realpath(os.path.join(dev, "GameData", "Squad")))
        self.assertTrue(os.path.isfile(self._base("GameData", "Squad", "a.cfg")), "only the link went")
        replaced = [l for l in ctx.log_lines if "copied GameData/" in l]
        self.assertEqual(len(replaced), 1, replaced)

    def test_a_recopy_over_a_linked_file_unlinks_first(self):
        ctx = self._ctx()
        gd_inst, _ = self._place_mods(ctx)
        base, inst = (os.path.join(d, "Scatterer", "Scatterer.unity3d")
                      for d in (self._base("GameData"), gd_inst))
        os.remove(inst)
        os.link(base, inst)
        _write(self._base("KSP_x64.exe"), b"other")
        provision._copy_one(self._base("KSP_x64.exe"), inst)
        with open(base, "rb") as fh:
            self.assertEqual(fh.read(), b"x")
        self.assertEqual(os.stat(base).st_nlink, 1)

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

    def test_measured_copy_counts_the_shared_assets(self):
        ctx = self._ctx()
        provision._expand_base_gamedata(ctx)
        mods = ctx.profile["devSourcedMods"]
        whole = provision._measure_copy_bytes(ctx, mods)
        del self.profile["baseInstallReadOnly"]
        ctx = self._ctx()
        provision._expand_base_gamedata(ctx)
        self.assertEqual(whole - provision._measure_copy_bytes(ctx, mods), 16)

    def test_dry_run_clone_logs_the_copy_estimate(self):
        self._stock()
        ctx = self._ctx(dry_run=True)
        provision._expand_base_gamedata(ctx)
        provision.phase_clone(ctx)
        self.assertTrue(any("dry-run size GameData/Scatterer copy=2" in l
                            for l in ctx.log_lines), ctx.log_lines)
        self.assertTrue(any("dry-run estimate copy=" in l and "(GameData=6, " in l
                            for l in ctx.log_lines), ctx.log_lines)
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
