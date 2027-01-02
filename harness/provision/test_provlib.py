"""Unit tests for provlib.py, the pure decision logic of the M-A6 provisioner.

Runnable with the stdlib runner only::

    python -m unittest discover -s harness/provision

Each test names the regression it guards (design Test Plan). No pytest, no KSP,
no network, no filesystem writes.
"""

import inspect
import os
import re
import tomllib
import unittest

import provlib
import tempfile


PROFILES_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "profiles")


def _every_profile_file():
    """Every committed profile file, so a new profile is held to the cross-profile
    contracts the moment it is added (no hand-kept list to forget)."""
    names = sorted(f for f in os.listdir(PROFILES_DIR) if f.endswith(".toml"))
    assert names, "no profile files under %s" % PROFILES_DIR
    return names


class RealProfileFileTests(unittest.TestCase):
    """Guards BLOCKER 1: a bare `stackComponents` key placed AFTER a
    `[[optionalMods]]` array-of-tables header binds to that table entry (not the
    top level), silently leaving the profile with NO stack components -- a live
    run would then install nothing while still writing a manifest. Loads the two
    REAL on-disk profile files (not inline dicts, which cannot catch a TOML
    placement bug) and asserts the top-level stack list + a non-empty
    devSourcedMods for both."""

    EXPECTED_STACK = ["krpc", "testingtools", "mechjeb2", "krpc_mechjeb", "parsek"]

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_stock_minimal_stack_and_devmods(self):
        p = self._load("stock-minimal.toml")
        self.assertEqual(p.get("stackComponents"), self.EXPECTED_STACK)
        self.assertTrue(p.get("devSourcedMods"), "stock-minimal devSourcedMods must be non-empty")

    def test_modded_compat_stack_and_devmods(self):
        p = self._load("modded-compat.toml")
        self.assertEqual(p.get("stackComponents"), self.EXPECTED_STACK)
        self.assertTrue(p.get("devSourcedMods"), "modded-compat devSourcedMods must be non-empty")

    def test_every_profile_stack_and_devmods(self):
        # A profile names its GameData copy set either as a non-empty devSourcedMods
        # list or as baseGameDataCopy = "all" (enumerated from the base install at
        # provision time, steam-mirror), never both.
        for name in _every_profile_file():
            p = self._load(name)
            self.assertEqual(p.get("stackComponents"), self.EXPECTED_STACK, name)
            self.assertIsNone(provlib.validate_base_install_profile(p), name)
            if p.get("baseGameDataCopy") == provlib.BASE_GAMEDATA_COPY_ALL:
                self.assertNotIn("devSourcedMods", p, name)
            else:
                self.assertTrue(p.get("devSourcedMods"), "%s devSourcedMods must be non-empty" % name)
            for entry in p.get("optionalMods", []):
                self.assertNotIn("stackComponents", entry, name)

    def test_modded_compat_stack_not_swallowed_by_optionalmods(self):
        # The precise BLOCKER 1 regression: the stack list must be top-level, and
        # the optionalMods entry must NOT carry a stackComponents key.
        p = self._load("modded-compat.toml")
        for entry in p.get("optionalMods", []):
            self.assertNotIn("stackComponents", entry)

    # Keys every unattended automation instance must pin identically. The audio
    # zeros exist so an unattended run is silent (operator request 2026-07-19);
    # modded-compat initially shipped without them and the gap was only caught
    # by inspection after the first live provision (2026-08-04).
    # SHIP_VOLUME is pinned "1", not "0" (W2-SHIP-VOLUME-ZERO, 2026-08-05):
    # MASTER_VOLUME = "0" alone owns audible silence via the AudioListener, while
    # a zero SHIP_VOLUME zeroes Parsek's ComputeGhostAudioVolume product and made
    # the ghost-audio START path (StartLoopedGhostAudio) structurally
    # unreachable on every harness instance - H30's reanchor cell hard-failed on
    # it. Do not "fix" this back to "0" for symmetry; silence is not the job of
    # this key.
    UNATTENDED_SETTINGS = {
        "MASTER_VOLUME": "0", "SHIP_VOLUME": "1", "AMBIENCE_VOLUME": "0",
        "MUSIC_VOLUME": "0", "UI_VOLUME": "0", "VOICE_VOLUME": "0",
        "SIMULATE_IN_BACKGROUND": "True", "FULLSCREEN": "False",
        "CHECK_FOR_UPDATES": "False",
    }

    def test_every_profile_pins_the_unattended_settings(self):
        for name in _every_profile_file():
            settings = self._load(name).get("settings", {})
            for key, want in self.UNATTENDED_SETTINGS.items():
                self.assertEqual(
                    settings.get(key), want,
                    "%s must pin %s=%s for unattended runs" % (name, key, want))

    # Owner ruling S6 (KSP-SETTINGS-AUDIT-2026-09-26): the harness runs the stock
    # vessel budget and KSC declutter at PLAYER defaults, not the dev instance's
    # 10000 / False, so a defect that only shows under the save-time debris prune
    # (ghost map vessels counting toward the budget) is reachable by a lane.
    PLAYER_DEFAULT_SETTINGS = {
        "MAX_VESSELS_BUDGET": "250", "DECLUTTER_KSC": "True",
    }

    def test_every_profile_pins_the_player_default_vessel_budget(self):
        for name in _every_profile_file():
            settings = self._load(name).get("settings", {})
            for key, want in self.PLAYER_DEFAULT_SETTINGS.items():
                self.assertEqual(
                    settings.get(key), want,
                    "%s must pin %s=%s (player default)" % (name, key, want))


class StockTreeProfileTests(unittest.TestCase):
    """stock-tree (the scripted campaign program's host, docs/dev/autotest-roadmap.md
    "The scripted campaign program") is stock-minimal minus EXACTLY the two tech-tree
    mods. Any other difference would make a campaign finding unreproducible on the
    instance every other lane flies, so the profiles are compared key for key."""

    TECH_TREE_MODS = {"CommunityTechTree", "ProbesBeforeCrew"}

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_stock_tree_drops_exactly_the_tech_tree_mods(self):
        sm = self._load("stock-minimal.toml")
        st = self._load("stock-tree.toml")
        self.assertTrue(self.TECH_TREE_MODS <= set(sm["devSourcedMods"]),
                        "stock-minimal no longer carries both tech-tree mods; re-derive stock-tree")
        self.assertEqual([m for m in sm["devSourcedMods"] if m not in self.TECH_TREE_MODS],
                         st["devSourcedMods"])
        self.assertFalse(self.TECH_TREE_MODS & set(st["devSourcedMods"]))

    def test_stock_tree_matches_stock_minimal_everywhere_else(self):
        sm = self._load("stock-minimal.toml")
        st = self._load("stock-tree.toml")
        self.assertEqual("stock-tree", st["name"])
        self.assertEqual("automation/stock-tree", st["instanceDir"])
        self.assertNotEqual(sm["instanceDir"], st["instanceDir"])
        for key in set(sm) | set(st):
            if key in ("name", "instanceDir", "devSourcedMods"):
                continue
            self.assertEqual(sm.get(key), st.get(key), "stock-tree differs from stock-minimal at %r" % key)


class StockNoFixesProfileTests(unittest.TestCase):
    """stock-nofixes (todo NEXT-TESTS-TO-BUILD-2026-11-11, lanes NCF-1 to NCF-4) carries only
    what Parsek needs and the test stack, so a build that works only beside KSPCommunityFixes
    reds on it. Every other key is stock-minimal's."""

    REQUIRED = ["000_Harmony", "ModuleManager.4.2.3.dll", "000_ClickThroughBlocker",
                "001_ToolbarControl"]

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_it_carries_only_the_libraries_parsek_needs(self):
        nf = self._load("stock-nofixes.toml")
        self.assertEqual(self.REQUIRED, nf["devSourcedMods"])
        self.assertNotIn("optionalMods", nf)

    def test_every_other_profile_still_carries_the_fixes(self):
        # The reason the profile exists; a second one without them would make it redundant.
        for name in sorted(os.listdir(PROFILES_DIR)):
            if not name.endswith(".toml") or name == "stock-nofixes.toml":
                continue
            with self.subTest(profile=name):
                prof = self._load(name)
                if prof.get("baseGameDataCopy"):
                    continue
                self.assertIn("KSPCommunityFixes", prof["devSourcedMods"])

    def test_every_other_key_is_stock_minimals(self):
        sm = self._load("stock-minimal.toml")
        nf = self._load("stock-nofixes.toml")
        self.assertEqual("stock-nofixes", nf["name"])
        self.assertEqual("automation/stock-nofixes", nf["instanceDir"])
        for key in set(sm) | set(nf):
            if key not in ("name", "instanceDir", "devSourcedMods"):
                self.assertEqual(sm.get(key), nf.get(key), key)


class ModdedRestockProfileTests(unittest.TestCase):
    """modded-restock (part ghost parity P8, design-part-ghost-parity.md E.6, owner
    ruling R6) is modded-compat minus EXACTLY the four Waterfall folders, so ReStock's
    own particle plumes are judged on ReStock parts. Any other difference would make a
    plume verdict on it say nothing about the modded-compat install it stands beside,
    so the profiles are compared key for key and can only drift on purpose."""

    WATERFALL_FOLDERS = ["Waterfall", "WaterfallRestock", "RestockWaterfallExpansion",
                         "StockWaterfallEffects"]

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_modded_restock_drops_exactly_the_waterfall_folders(self):
        mc = self._load("modded-compat.toml")
        mr = self._load("modded-restock.toml")
        self.assertTrue(set(self.WATERFALL_FOLDERS) <= set(mc["devSourcedMods"]),
                        "modded-compat no longer carries all four Waterfall folders; "
                        "re-derive modded-restock")
        self.assertEqual([m for m in mc["devSourcedMods"] if m not in self.WATERFALL_FOLDERS],
                         mr["devSourcedMods"])
        self.assertFalse(set(self.WATERFALL_FOLDERS) & set(mr["devSourcedMods"]))
        self.assertFalse([m for m in mr["devSourcedMods"] if "waterfall" in m.lower()],
                         "a Waterfall-named folder rides modded-restock")
        self.assertTrue({"ReStock", "ReStockPlus", "B9PartSwitch"} <= set(mr["devSourcedMods"]))

    def test_modded_restock_matches_modded_compat_everywhere_else(self):
        mc = self._load("modded-compat.toml")
        mr = self._load("modded-restock.toml")
        self.assertEqual("modded-restock", mr["name"])
        self.assertEqual("automation/modded-restock", mr["instanceDir"])
        self.assertNotEqual(mc["instanceDir"], mr["instanceDir"])
        for key in set(mc) | set(mr):
            if key in ("name", "instanceDir", "devSourcedMods"):
                continue
            self.assertEqual(mc.get(key), mr.get(key),
                             "modded-restock differs from modded-compat at %r" % key)


class ModdedRealchuteProfileTests(unittest.TestCase):
    """modded-realchute (todo REALCHUTE-SUPPORT, lane PP-16) is modded-restock plus
    EXACTLY the pinned RealChute and Losket optional mods, appended after
    modded-restock's own optional mods. Any other difference would make a RealChute parity verdict say
    something about another install change, so the profiles are compared key for key
    and can only drift on purpose."""

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_modded_realchute_adds_exactly_its_two_pins(self):
        mr = self._load("modded-restock.toml")
        rc = self._load("modded-realchute.toml")
        self.assertEqual(mr["optionalMods"], rc["optionalMods"][:-2])
        added = rc["optionalMods"][-2:]
        self.assertEqual([("RealChute", "realchute"), ("Losket", "losket")],
                         [(o["name"], o["pin"]) for o in added])
        self.assertTrue(all(o["required"] for o in added))
        self.assertNotIn("RealChute", rc["devSourcedMods"])

    def test_modded_realchute_matches_modded_restock_everywhere_else(self):
        mr = self._load("modded-restock.toml")
        rc = self._load("modded-realchute.toml")
        self.assertEqual("modded-realchute", rc["name"])
        self.assertEqual("automation/modded-realchute", rc["instanceDir"])
        for key in set(mr) | set(rc):
            if key in ("name", "instanceDir", "optionalMods"):
                continue
            self.assertEqual(mr.get(key), rc.get(key),
                             "modded-realchute differs from modded-restock at %r" % key)


class ModdedFerramProfileTests(unittest.TestCase):
    """modded-ferram (todo FERRAM-CHUTES-AND-FLAPS, lanes FERR-1, FERR-2, PP-88, PP-90) is
    modded-restock plus EXACTLY Ferram's pin and the two it needs, appended after
    modded-restock's own optional mods, and never beside RealChute."""

    ADDED = ["kspburst", "scaleredist", "ferram"]

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_modded_ferram_adds_exactly_ferram_and_its_dependencies(self):
        mr = self._load("modded-restock.toml")
        mf = self._load("modded-ferram.toml")
        n = len(mr["optionalMods"])
        self.assertEqual(mr["optionalMods"], mf["optionalMods"][:n])
        self.assertEqual(self.ADDED, [o["pin"] for o in mf["optionalMods"][n:]])
        self.assertTrue(all(o["required"] for o in mf["optionalMods"][n:]))
        for name in ("ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll"):
            self.assertIn(name, mf["devSourcedMods"])

    def test_modded_ferram_matches_modded_restock_everywhere_else(self):
        mr = self._load("modded-restock.toml")
        mf = self._load("modded-ferram.toml")
        self.assertEqual("modded-ferram", mf["name"])
        self.assertEqual("automation/modded-ferram", mf["instanceDir"])
        for key in set(mr) | set(mf):
            if key in ("name", "instanceDir", "optionalMods"):
                continue
            self.assertEqual(mr.get(key), mf.get(key),
                             "modded-ferram differs from modded-restock at %r" % key)


class ModdedPartsProfileTests(unittest.TestCase):
    """modded-parts (todo PART-MOD-SUPPORT-PRIORITY, lanes PP-20 to PP-29, PP-46 to PP-48, PP-51, PP-52, PP-91, PP-92,
    PP-100, PP-101, PP-105, PP-116, PP-120, PP-124 to PP-126, SCN-1, TRJ-1, KER-1, EVS-1, KAC-1, KAC-2, EVA-33, BLN-1, PP-117, PP-118,
    PP-132, PP-133, PP-187, CRM-1 to CRM-3) is modded-restock
    plus EXACTLY the pinned part mods, appended after modded-restock's own optional mods."""

    ADDED = ["tweakscale_rescaled", "stationpartsexpansionredux", "systemheat",
             "nearfutureelectrical", "nearfuturesolar", "nearfuturepropulsion",
             "nearfuturespacecraft", "nearfutureconstruction", "nearfuturelaunchvehicles",
             "nearfutureaeronautics", "nearfutureexploration", "dmagicorbitalscience",
             "kerbalplanetarybasesystems", "ksptextureloader", "scansat", "kas", "stationscience",
             "infernalroboticsnext", "irconnectionsystem", "dockingfunctions",
             "ircanadarm", "irkinematics",
             "hullcamvds", "trajectories", "cameratools", "kerbalengineer",
             "easyvesselswitch",
             "impact", "crewmanifest", "freeiva", "shipmanifest", "trphire", "shabby", "conformaldecals", "flexibledocking", "dockrotate",
             "kerballoons",
             "ksptethers", "felineutilityrovers", "orbitalmaterialscience",
             "haystack", "trackingstationevolved", "kerbalalarmclock", "g3magnetboots",
             "commnetantennasextension", "remotetechredevantennas"]

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_modded_parts_adds_exactly_the_part_mod_pins(self):
        mr = self._load("modded-restock.toml")
        mp = self._load("modded-parts.toml")
        n = len(mr["optionalMods"])
        self.assertEqual(mr["optionalMods"], mp["optionalMods"][:n])
        added = mp["optionalMods"][n:]
        self.assertEqual(self.ADDED, [o["pin"] for o in added])
        self.assertTrue(all(o["required"] for o in added))
        # What the packs need from the dev install.
        for name in ("B9PartSwitch", "KSPCommunityFixes", "ModuleManager.4.2.3.dll"):
            self.assertIn(name, mp["devSourcedMods"])

    def test_modded_parts_matches_modded_restock_everywhere_else(self):
        mr = self._load("modded-restock.toml")
        mp = self._load("modded-parts.toml")
        self.assertEqual("modded-parts", mp["name"])
        self.assertEqual("automation/modded-parts", mp["instanceDir"])
        for key in set(mr) | set(mp):
            if key in ("name", "instanceDir", "optionalMods"):
                continue
            want = mr.get(key)
            if key == "devSourcedMods":
                # Pinned here: SCANsat needs a newer one than the dev install has.
                want = [m for m in want if m != "KSPTextureLoader"]
            self.assertEqual(want, mp.get(key),
                             "modded-parts differs from modded-restock at %r" % key)


class PartPackProfileTests(unittest.TestCase):
    """modded-planes, modded-rockets and modded-bluedog (todo PART-PACK-SUPPORT, lanes PP-30 to
    PP-35), modded-procedural (todos PROCEDURAL-PART-SUPPORT and DECOUPLER-SHROUD-SUPPORT, PP-49, PP-50,
    PP-93 and PP-94),
    modded-pbr (todo TECHNICOLOR-PAINT-ON-REPLAYS, PP-113 and PP-114),
    modded-stations (todo STATION-PACKS, PP-62 to PP-65) and modded-usi
    (todo USI-FOUNDRIES-PARTS, PP-66 to PP-69, USI-KONSTRUCTION-AND-MKS, PP-147, and
    KABOOM-GLUE-HIDES-HALF-THE-SHIP, PP-195), modded-raidernick (todo
    STERLING-AND-SMALL-PACKS, PP-82 to PP-85), modded-starship
    (todo STARSHIP-EXPANSION-REPLAY, PP-121 and PP-122), modded-kiu (todo KIU-PACK-SUPPORT, PP-144 to PP-146),
    modded-wheels (todos KSPWHEEL-PACKS, PP-181 to PP-184, and STOCKALIKE-MINING-EXTENSION, PP-188 and MINE-24) and modded-paint
    (todo TEXTURES-UNLIMITED-SUPPORT, PP-142, PP-143, PP-157 and PP-158) are each modded-restock plus EXACTLY
    their own part packs and the plugins those need,
    appended after modded-restock's own optional mods."""

    ADDED = {
        "modded-planes": ["mk2expansion", "mk3expansion", "markivsystem", "optreconfig",
                          "optcontinued", "optlegacy", "airplaneplus", "firespitter",
                          "interstellarfuelswitch", "kerbalaircraftexpansion", "contrails"],
        "modded-rockets": ["tantares", "tantareslv", "tantaressp", "tantaressaf",
                           "simpleadjustablefairings", "spaceylifters", "spaceyexpanded",
                           "firespitter", "tundraexploration", "kerbalreusabilityexpansion",
                           "kspcommunitypartmodules"],
        "modded-bluedog": ["bluedogdesignbureau", "fireflyapi", "firefly"],
        "modded-procedural": ["proceduralparts", "proceduralfairings", "b9proceduralwings",
                              "routils", "serializationfix", "proceduraltiledheatshield",
                              "decouplershroud"],
        "modded-stations": ["habtech2", "planetsideexploration", "shuttleorbiterkit",
                            "universalstorage2", None],
        "modded-usi": ["usiexploration", "freighttransport", "karbonite", "usitools",
                       "firespitter", "kerbalfoundries", "kspwheel", "texturesunlimited",
                       "proceduraltiledheatshield", "asteroidrecycling", "malemuterover",
                       "usinuclearrockets", "soundingrockets", "animateddecouplers", "konstruction", "mks",
                       "extraplanetarylaunchpads", "kaboom"],
        "modded-raidernick": ["bdanimationmodules", "rnsovietrockets", "rnusrockets",
                              "rnsovietspacecraft", "rnsalyutstations", "rnskylab", "rnsovietprobes",
                              "rnusprobes", "texturesunlimited", "fasa"],
        "modded-starship": ["starshiplaunchexpansion", "starshipexpansion",
                            "kspcommunitypartmodules", "communityresourcepack", "shabby", None],
        "modded-kiu": ["realchute", "kiupack", None],
        "modded-wheels": ["kspwheel", "retractableliftingsurface", "bdanimationmodules", "firespitter",
                          "b9proceduralwings", "kspcommunitypartmodules", "deployableengines", "rekt",
                          "recycledparts", "retrofuture", "plana", "crittercrawler",
                          "stockalikeminingextension", None],
        "modded-paint": ["texturesunlimited", "restockrecolour", "proceduralparts", "proceduralfairings",
                         "b9proceduralwings", "routils", "serializationfix", "decouplershroud", None],
        "modded-pbr": ["shabby", "deferred", "resurfaced", "restockpbr"],
    }
    # GameData entries the packs need beside their own part folders.
    NEEDED = {
        "modded-planes": {"CommunityResourcePack", "NearFutureProps", "OPT_Reconfig",
                          "Firespitter", "999_Scale_Redist.dll", "Contrails"},
        "modded-rockets": {"SimpleAdjustableFairings", "SpaceY/SpaceYLifters", "SpaceY/SpaceYCorp",
                           "Firespitter", "KerbalReusabilityExpansion", "KSPCommunityPartModules"},
        "modded-bluedog": {"DMagicScienceAnimate", "SimpleAdjustableFairings",
                           "DeployableEngines", "SystemHeat", "Waterfall",
                           "CommunityResourcePack", "Firefly", "FireflyAPI"},
        "modded-procedural": {"ROUtils", "000_SerializationFix", "SpaceTuxLibrary"},
        "modded-stations": {"htRobotics", "HabTechProps", "Benjee10_sharedAssets",
                            "CommunityResourcePack"},
        "modded-usi": {"000_USITools", "Firespitter", "CommunityResourcePack",
                       "CommunityCategoryKit", "UmbraSpaceIndustries/USICore", "KSPWheel",
                       "000_TexturesUnlimited", "AnimatedDecouplers"},
        "modded-raidernick": {"BahaSP/Plugins/BDAnimationModules.dll", "BahaSP/Plugins/RNModules.dll", "000_TexturesUnlimited", "FASA"},
        "modded-starship": {"StarshipLaunchExpansion", "StarshipExpansionProject",
                            "KSPCommunityPartModules", "CommunityResourcePack", "Shabby"},
        "modded-kiu": {"RealChute"},
        "modded-wheels": {"KSPWheel", "RetractableLiftingSurface", "BahaSP/Plugins/BDAnimationModules.dll",
                          "BahaSP/Plugins/CritterCrawler.dll", "Firespitter", "B9_Aerospace_ProceduralWings",
                          "KSPCommunityPartModules", "DeployableEngines", "SHED/REKT", "SpaceTuxIndustries",
                          "MiningExpansion"},
        "modded-paint": {"000_TexturesUnlimited", "TURD/TU_Restock", "ROUtils", "000_SerializationFix",
                         "SpaceTuxLibrary"},
        "modded-pbr": {"Shabby", "zzz_Deferred", "Resurfaced", "Technicolor/Plugins/Technicolor.dll",
                       "Technicolor/TechnicolorZones.cfg", "ReStockPBR", "ReStockPlusPBR"},
    }

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_each_adds_exactly_its_part_pack_pins(self):
        mr = self._load("modded-restock.toml")
        n = len(mr["optionalMods"])
        for name, want in self.ADDED.items():
            with self.subTest(profile=name):
                prof = self._load(name + ".toml")
                self.assertEqual(mr["optionalMods"], prof["optionalMods"][:n])
                added = prof["optionalMods"][n:]
                self.assertEqual(want, [o.get("pin") for o in added])
                self.assertTrue(all(o["required"] for o in added))
                # What the packs need from the dev install.
                for dep in ("B9PartSwitch", "ReStock", "ModuleManager.4.2.3.dll",
                            "CommunityTechTree", "000_Harmony"):
                    self.assertIn(dep, prof["devSourcedMods"])

    def test_each_matches_modded_restock_everywhere_else(self):
        mr = self._load("modded-restock.toml")
        for name in self.ADDED:
            prof = self._load(name + ".toml")
            self.assertEqual(name, prof["name"])
            self.assertEqual("automation/" + name, prof["instanceDir"])
            for key in set(mr) | set(prof):
                if key in ("name", "instanceDir", "optionalMods"):
                    continue
                self.assertEqual(mr.get(key), prof.get(key),
                                 "%s differs from modded-restock at %r" % (name, key))

    def test_each_installs_what_its_packs_need_and_no_tweakscale(self):
        with open(os.path.join(os.path.dirname(PROFILES_DIR), "pins.toml"), "rb") as fh:
            pins = tomllib.load(fh)
        for name, want in self.NEEDED.items():
            folders = {f for _n, key in provlib.profile_pinned_mods(self._load(name + ".toml"))
                       for f in pins[key]["gamedataFolders"]}
            self.assertEqual(set(), want - folders, name)
            self.assertNotIn("TweakScale", folders)


class ModdedRealPlumeProfileTests(unittest.TestCase):
    """modded-realplume (todo REALPLUME-SUPPORT, lanes PP-86 and PP-87) is stock-minimal plus
    EXACTLY SmokeScreen, RealPlume and its stock configs."""

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_it_is_stock_minimal_plus_its_three_pins(self):
        base, prof = self._load("stock-minimal.toml"), self._load("modded-realplume.toml")
        self.assertEqual("modded-realplume", prof["name"])
        self.assertEqual("automation/modded-realplume", prof["instanceDir"])
        n = len(base.get("optionalMods", []))
        self.assertEqual(base.get("optionalMods", []), prof["optionalMods"][:n])
        added = prof["optionalMods"][n:]
        self.assertEqual(["smokescreen", "realplume", "realplumestockconfigs"],
                         [o["pin"] for o in added])
        self.assertTrue(all(o["required"] for o in added))
        for key in set(base) | set(prof):
            if key not in ("name", "instanceDir", "optionalMods"):
                self.assertEqual(base.get(key), prof.get(key), key)


class ModdedAvalancheProfileTests(unittest.TestCase):
    """modded-avalanche (todo PASIPHAE-AVALANCHE, lane PP-141) is stock-minimal plus the dev
    install's B9PartSwitch and Waterfall and EXACTLY five pinned mods."""

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_it_is_stock_minimal_plus_the_two_mods_and_what_they_need(self):
        base, prof = self._load("stock-minimal.toml"), self._load("modded-avalanche.toml")
        self.assertEqual("modded-avalanche", prof["name"])
        self.assertEqual("automation/modded-avalanche", prof["instanceDir"])
        self.assertEqual(base["devSourcedMods"] + ["B9PartSwitch", "Waterfall"],
                         prof["devSourcedMods"])
        n = len(base.get("optionalMods", []))
        self.assertEqual(base.get("optionalMods", []), prof["optionalMods"][:n])
        added = prof["optionalMods"][n:]
        self.assertEqual(["smokescreen", "shabby", "communityresourcepack", "avalanche", "pasiphae"],
                         [o["pin"] for o in added])
        self.assertTrue(all(o["required"] for o in added))
        for key in set(base) | set(prof):
            if key not in ("name", "instanceDir", "devSourcedMods", "optionalMods"):
                self.assertEqual(base.get(key), prof.get(key), key)


class ModdedB9AeroProfileTests(unittest.TestCase):
    """modded-b9aero (todo B9-SXT-VEN-PARTS, lanes PP-58 to PP-61) is modded-restock without
    ReStock and ReStockPlus, which Ven's Stock Revamp conflicts with, plus EXACTLY the three part
    packs and the plugins they need, appended after modded-restock's own optional mods."""

    ADDED = ["b9aerospace", "b9aerospacehx", "b9aerospacelegacy", "b9animationmodules",
             "smokescreen", "rasterpropmonitor", "sxtcontinued", "firespitter",
             "retractableliftingsurface", "venstockrevamp"]
    REMOVED = ["ReStock", "ReStockPlus"]

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_it_adds_exactly_its_pins_and_drops_restock(self):
        mr, b9 = self._load("modded-restock.toml"), self._load("modded-b9aero.toml")
        n = len(mr["optionalMods"])
        self.assertEqual(mr["optionalMods"], b9["optionalMods"][:n])
        added = b9["optionalMods"][n:]
        self.assertEqual(self.ADDED, [o["pin"] for o in added])
        self.assertTrue(all(o["required"] for o in added))
        self.assertEqual([m for m in mr["devSourcedMods"] if m not in self.REMOVED],
                         b9["devSourcedMods"])
        self.assertIn("B9PartSwitch", b9["devSourcedMods"])

    def test_it_matches_modded_restock_everywhere_else(self):
        mr, b9 = self._load("modded-restock.toml"), self._load("modded-b9aero.toml")
        self.assertEqual("modded-b9aero", b9["name"])
        self.assertEqual("automation/modded-b9aero", b9["instanceDir"])
        for key in set(mr) | set(b9):
            if key in ("name", "instanceDir", "optionalMods", "devSourcedMods"):
                continue
            self.assertEqual(mr.get(key), b9.get(key), key)


class ModdedMinorPlanetsProfileTests(unittest.TestCase):
    """modded-minor-planets (todo PLANET-MOD-SUPPORT-PRIORITY, lanes OPM-10 to OPM-13) is
    modded-planets plus EXACTLY Minor Planets Expansion and the right names of three of its rock
    textures, appended last, so a red lane there can only be about its bodies."""

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_it_adds_exactly_the_minor_planets_pin(self):
        pl = self._load("modded-planets.toml")
        mp = self._load("modded-minor-planets.toml")
        n = len(pl["optionalMods"])
        self.assertEqual(pl["optionalMods"], mp["optionalMods"][:n])
        self.assertEqual([("MinorPlanetsExpansion", "minorplanetsexpansion", None, True),
                          ("ParsekTestMinorPlanetsTextures", None, "gamedata/ParsekTestMinorPlanetsTextures", True)],
                         [(o["name"], o.get("pin"), o.get("repoFolder"), o["required"]) for o in mp["optionalMods"][n:]])

    def test_the_rock_textures_have_the_names_of_the_game(self):
        with open(os.path.join(os.path.dirname(PROFILES_DIR), "gamedata", "ParsekTestMinorPlanetsTextures",
                               "BoulderTextures.cfg"), encoding="utf-8") as fh:
            text = fh.read()
        self.assertEqual(["Flake", "Havous", "Kal"], re.findall(r"@Body\[(\w+)\]", text))
        names = re.findall(r"BUILTIN/(.*)", text)
        self.assertEqual(12, len(names))
        self.assertTrue(all(n.endswith("Boulder [Diffuse]") for n in names), names)
        self.assertEqual(text.count("{"), text.count("}"))

    def test_it_matches_modded_planets_everywhere_else(self):
        pl = self._load("modded-planets.toml")
        mp = self._load("modded-minor-planets.toml")
        self.assertEqual("modded-minor-planets", mp["name"])
        self.assertEqual("automation/modded-minor-planets", mp["instanceDir"])
        for key in (set(pl) | set(mp)) - {"name", "instanceDir", "optionalMods"}:
            self.assertEqual(pl.get(key), mp.get(key), key)


class ModdedPlanetsProfileTests(unittest.TestCase):
    """modded-planets (todo PLANET-MOD-SUPPORT-PRIORITY, lane OPM-1) is modded-compat plus
    EXACTLY the pinned planet pack and calendar mod, appended after modded-compat's own optional mods, so a
    red lane there can only be about those two."""

    ADDED = [("OuterPlanetsMod", "outerplanetsmod"), ("Kronometer", "kronometer")]

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_modded_planets_adds_exactly_the_planet_pack_and_calendar_pins(self):
        mc = self._load("modded-compat.toml")
        pl = self._load("modded-planets.toml")
        n = len(mc["optionalMods"])
        self.assertEqual(mc["optionalMods"], pl["optionalMods"][:n])
        added = pl["optionalMods"][n:]
        self.assertEqual(self.ADDED, [(o["name"], o["pin"]) for o in added])
        self.assertTrue(all(o["required"] for o in added))
        self.assertIn("Kopernicus", pl["devSourcedMods"])

    def test_modded_planets_matches_modded_compat_everywhere_else(self):
        mc = self._load("modded-compat.toml")
        pl = self._load("modded-planets.toml")
        self.assertEqual("modded-planets", pl["name"])
        self.assertEqual("automation/modded-planets", pl["instanceDir"])
        for key in set(mc) | set(pl):
            if key in ("name", "instanceDir", "optionalMods"):
                continue
            self.assertEqual(mc.get(key), pl.get(key),
                             "modded-planets differs from modded-compat at %r" % key)


class ModdedNerteaProfileTests(unittest.TestCase):
    """modded-nertea (todo NERTEA-PARTS-2, lanes PP-53 to PP-56 and MINE-25) is modded-compat plus
    EXACTLY Nertea's engine and tank packs, what they need and SpaceDustNext, each folder owned by one pin."""

    ADDED = [("KerbalAtomics", "kerbalatomics"), ("CryoEngines", "cryoengines"),
             ("CryoTanks", "cryotanks"), ("FarFutureTechnologies", "farfuturetechnologies"),
             ("SpaceDust", "spacedust"), ("SystemHeat", "systemheat"),
             ("SpaceDustNext", "spacedustnext")]

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_modded_nertea_is_modded_compat_plus_exactly_these_pins(self):
        mc, ne = self._load("modded-compat.toml"), self._load("modded-nertea.toml")
        n = len(mc["optionalMods"])
        self.assertEqual(mc["optionalMods"], ne["optionalMods"][:n])
        self.assertEqual(self.ADDED, [(o["name"], o["pin"]) for o in ne["optionalMods"][n:]])
        self.assertTrue(all(o["required"] for o in ne["optionalMods"][n:]))
        self.assertEqual("automation/modded-nertea", ne["instanceDir"])
        for key in set(mc) | set(ne):
            if key not in ("name", "instanceDir", "optionalMods"):
                self.assertEqual(mc.get(key), ne.get(key), key)

    def test_every_folder_has_one_owner_and_what_the_packs_need_is_there(self):
        ne = self._load("modded-nertea.toml")
        with open(os.path.join(os.path.dirname(PROFILES_DIR), "pins.toml"), "rb") as fh:
            pins = tomllib.load(fh)
        folders = list(ne["devSourcedMods"])
        for opt in ne["optionalMods"]:
            folders += pins[opt["pin"]]["gamedataFolders"]
        self.assertEqual(len(folders), len(set(folders)))
        self.assertLessEqual({"CommunityResourcePack", "DeployableEngines", "DynamicBatteryStorage",
                              "SystemHeat", "SpaceDust", "CryoTanks", "B9PartSwitch", "Waterfall"},
                             set(folders))


class ModdedSterlingProfileTests(unittest.TestCase):
    """modded-sterling (todos STERLING-AND-SMALL-PACKS, JADEOFMAAR-PACKS and
    HEAT-CONTROL-AND-FOUR-PACKS, lanes PP-78 to PP-81, PP-109 to PP-111 and PP-95 to PP-97) is
    modded-compat plus EXACTLY Sterling Systems, Modular Launch Pads, four smaller packs, four packs
    of JadeOfMaar, the five of the third todo and what they need, each folder owned by one pin."""

    ADDED = ["communityresourcepack", "systemheat", "sterlingcore", "sterlingcommunication",
             "sterlingelectrics", "sterlingengines", "sterlingstructural", "sterlingtankage",
             "sterlingthermals", "sterlingutilities", "sterlingworldpower", "modularlaunchpads",
             "fueltanksplus", "munarindustries", "rationalresourcesparts", "knes", "mk2lobes",
             "moldavitemachines", "teakettlercs", "impulseparty", "b9animationmodules",
             "retractableliftingsurface", "heatcontrol", "kare", "nrap", "kerbonov", "lithobrake"]

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_it_is_modded_compat_plus_exactly_these_pins(self):
        mc, st = self._load("modded-compat.toml"), self._load("modded-sterling.toml")
        n = len(mc["optionalMods"])
        self.assertEqual(mc["optionalMods"], st["optionalMods"][:n])
        self.assertEqual(self.ADDED, [o["pin"] for o in st["optionalMods"][n:]])
        self.assertTrue(all(o["required"] for o in st["optionalMods"][n:]))
        self.assertEqual("modded-sterling", st["name"])
        self.assertEqual("automation/modded-sterling", st["instanceDir"])
        for key in set(mc) | set(st):
            if key not in ("name", "instanceDir", "optionalMods"):
                self.assertEqual(mc.get(key), st.get(key), key)

    def test_every_folder_has_one_owner_and_what_the_packs_need_is_there(self):
        st = self._load("modded-sterling.toml")
        with open(os.path.join(os.path.dirname(PROFILES_DIR), "pins.toml"), "rb") as fh:
            pins = tomllib.load(fh)
        folders = list(st["devSourcedMods"])
        for opt in st["optionalMods"]:
            folders += pins[opt["pin"]]["gamedataFolders"]
        self.assertEqual(len(folders), len(set(folders)))
        self.assertLessEqual({"SterlingSystems/Agency", "StagedAnimation", "CommunityCategoryKit",
                              "CommunityResourcePack", "SystemHeat", "B9PartSwitch", "Waterfall",
                              "ReStock", "StockWaterfallEffects", "000_ClickThroughBlocker",
                              "SpaceTuxLibrary", "B9AnimationModules",
                              "RetractableLiftingSurface"}, set(folders))


class ModdedSitesProfileTests(unittest.TestCase):
    """modded-sites (todo LAUNCH-SITE-MOD-SUPPORT-PRIORITY, lanes KKS-1 / KSW-1) is stock-minimal
    plus EXACTLY the two launch-site mods, the library one of them needs, KSC Enhanced with its
    three model packs (lanes KSCE-1 / KSCE-2) and this repository's test sites."""

    ADDED = [("KerbalKonstructs", "kerbalkonstructs"),
             ("CustomPreLaunchChecks", "customprelaunchchecks"),
             ("KSCSwitcher", "kscswitcher"),
             ("KSCEnhanced", "kscenhanced"), ("OSSNTR", "stockalikestructures"),
             ("OrdinaryKonstruction", "ordinarykonstruction"),
             ("TundraSpaceCenter", "tundraspacecenter"), ("ParsekTestLaunchSites", None)]

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_it_adds_exactly_the_launch_site_mods_to_stock_minimal(self):
        sm, ms = self._load("stock-minimal.toml"), self._load("modded-sites.toml")
        self.assertEqual(self.ADDED, [(o["name"], o.get("pin")) for o in ms["optionalMods"]])
        self.assertTrue(all(o["required"] for o in ms["optionalMods"]))
        self.assertEqual("automation/modded-sites", ms["instanceDir"])
        for key in set(sm) | set(ms):
            if key not in ("name", "instanceDir", "optionalMods"):
                self.assertEqual(sm.get(key), ms.get(key), key)

    def test_the_repository_folder_is_valid_and_committed(self):
        ms = self._load("modded-sites.toml")
        self.assertEqual([("ParsekTestLaunchSites", "gamedata/ParsekTestLaunchSites")],
                         provlib.profile_repo_mods(ms))
        for name, rel in provlib.profile_repo_mods(ms):
            self.assertIsNone(provlib.validate_repo_mod(name, rel))
            self.assertTrue(os.path.isdir(os.path.join(os.path.dirname(PROFILES_DIR), rel)))

    def test_a_repository_folder_outside_gamedata_is_refused(self):
        for name, rel in (("A", "../x"), ("A", "gamedata"), ("A", "gamedata/../x"),
                          ("A/B", "gamedata/A"), ("", "gamedata/A"), ("A", "profiles/A")):
            self.assertIsNotNone(provlib.validate_repo_mod(name, rel), (name, rel))

    def test_the_source_rule_puts_a_pin_before_the_repository_and_that_before_the_dev_copy(self):
        d = provlib.decide_optional_mod_source
        self.assertEqual("repo-folder", d({"name": "A", "repoFolder": "gamedata/A"}, True))
        self.assertEqual("pinned", d({"name": "A", "pin": "a", "repoFolder": "gamedata/A"}, True))


class ModdedTerrainProfileTests(unittest.TestCase):
    """modded-terrain (todo BURSTPQS-SUPPORT, lanes BPQ-1 and BPQ-2) is stock-minimal plus EXACTLY
    BurstPQS and what it needs (four pinned mods and the dev install's ModularFlightIntegrator) and
    the orbit decay mod of lane PP-134."""

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_it_adds_exactly_burstpqs_and_its_dependencies_to_stock_minimal(self):
        sm, mt = self._load("stock-minimal.toml"), self._load("modded-terrain.toml")
        self.assertEqual(["burstpqs", "kspburst", "kspburstcompiler", "kopernicus",
                          "ksptextureloader", "spaceweatherdecay"],
                         [o.get("pin") for o in mt["optionalMods"]])
        self.assertTrue(all(o["required"] for o in mt["optionalMods"]))
        self.assertEqual(sm["devSourcedMods"] + ["ModularFlightIntegrator"], mt["devSourcedMods"])
        self.assertEqual("modded-terrain", mt["name"])
        self.assertEqual("automation/modded-terrain", mt["instanceDir"])
        for key in set(sm) | set(mt):
            if key not in ("name", "instanceDir", "optionalMods", "devSourcedMods"):
                self.assertEqual(sm.get(key), mt.get(key), key)

    def test_the_two_zips_that_share_the_kspburst_folder_have_no_common_entry(self):
        with open(os.path.join(os.path.dirname(PROFILES_DIR), "pins.toml"), "rb") as fh:
            pins = tomllib.load(fh)
        mt = self._load("modded-terrain.toml")
        self.assertEqual([], provlib.pinned_mod_conflicts(pins, mt))
        plugins, compiler = (pins[k]["gamedataFolders"] for k in ("kspburst", "kspburstcompiler"))
        names = ["GameData/000_KSPBurst/Plugins/KSPBurst.dll", "GameData/000_KSPBurst/KSPBurst.cfg",
                 "GameData/000_KSPBurst/DependencyCompat.cfg", "GameData/000_KSPBurst/KSPBurst.version",
                 "GameData/000_KSPBurst/ReadMe.md", "GameData/000_KSPBurst/com.unity.burst@1.7.4.zip"]
        got = [e for e, _ in provlib.plan_pinned_mod_install(names, plugins)]
        self.assertEqual(names[:4], got)
        self.assertEqual([(names[5], names[5])], provlib.plan_pinned_mod_install(names, compiler))
        self.assertEqual([], provlib.pinned_mod_missing_entries(
            provlib.plan_pinned_mod_install(names, plugins), plugins))
        self.assertEqual(["000_KSPBurst/com.unity.burst@1.7.4.zip"], provlib.pinned_mod_missing_entries(
            provlib.plan_pinned_mod_install(names[:5], compiler), compiler))


class ModdedRescaleProfileTests(unittest.TestCase):
    """modded-rescale (todo RESCALED-SYSTEMS-SUPPORT, lanes PP-135 and PP-136) is stock-minimal plus
    EXACTLY Sigma Dimensions, what it needs and the 2.5x settings of this repository."""

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_it_adds_exactly_sigma_dimensions_and_its_settings_to_stock_minimal(self):
        sm, mr = self._load("stock-minimal.toml"), self._load("modded-rescale.toml")
        self.assertEqual([("kopernicus", None), ("ksptextureloader", None), ("sigmadimensions", None),
                          (None, "gamedata/ParsekTestRescale")],
                         [(o.get("pin"), o.get("repoFolder")) for o in mr["optionalMods"]])
        self.assertTrue(all(o["required"] for o in mr["optionalMods"]))
        self.assertEqual(sm["devSourcedMods"] + ["ModularFlightIntegrator"], mr["devSourcedMods"])
        self.assertEqual("modded-rescale", mr["name"])
        self.assertEqual("automation/modded-rescale", mr["instanceDir"])
        for key in set(sm) | set(mr):
            if key not in ("name", "instanceDir", "optionalMods", "devSourcedMods"):
                self.assertEqual(sm.get(key), mr.get(key), key)

    def test_the_settings_are_the_numbers_the_made_up_flights_are_computed_with(self):
        root = os.path.dirname(PROFILES_DIR)
        with open(os.path.join(root, "gamedata", "ParsekTestRescale", "Rescale25.cfg"), encoding="utf-8") as fh:
            cfg = dict(re.findall(r"(?m)^\s*@(\w+) = ([0-9.]+)\s*$", fh.read()))
        table = os.path.join(os.path.dirname(os.path.dirname(root)), "Source", "Parsek.Tests", "LoopRules",
                             "RescaledTable.cs")
        with open(table, encoding="utf-8") as fh:
            m = re.search(r"TwoAndAHalf = new Scale \{ Resize = ([0-9.]+), Rescale = ([0-9.]+), "
                          r"Air = ([0-9.]+) \* ([0-9.]+), Day = ([0-9.]+) \}", fh.read())
        self.assertIsNotNone(m)
        self.assertEqual(tuple(cfg[k] for k in ("Resize", "Rescale", "Atmosphere", "atmoTopLayer",
                                                "dayLengthMultiplier")), m.groups())


class ModdedJnsqProfileTests(unittest.TestCase):
    """modded-jnsq (todo RESCALED-SYSTEMS-SUPPORT, lanes PP-165 to PP-168) is stock-minimal plus EXACTLY
    JNSQ and what it needs."""

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_it_adds_exactly_jnsq_and_its_dependencies_to_stock_minimal(self):
        sm, mj = self._load("stock-minimal.toml"), self._load("modded-jnsq.toml")
        self.assertEqual(["kopernicus", "ksptextureloader", "kronometer", "jnsq"],
                         [o.get("pin") for o in mj["optionalMods"]])
        self.assertTrue(all(o["required"] for o in mj["optionalMods"]))
        self.assertEqual(sm["devSourcedMods"] + ["ModularFlightIntegrator"], mj["devSourcedMods"])
        self.assertEqual("modded-jnsq", mj["name"])
        self.assertEqual("automation/modded-jnsq", mj["instanceDir"])
        for key in set(sm) | set(mj):
            if key not in ("name", "instanceDir", "optionalMods", "devSourcedMods"):
                self.assertEqual(sm.get(key), mj.get(key), key)

    def test_the_pin_leaves_out_every_dll_the_clouds_and_the_sky(self):
        with open(os.path.join(os.path.dirname(PROFILES_DIR), "pins.toml"), "rb") as fh:
            pin = tomllib.load(fh)["jnsq"]
        self.assertIsNone(provlib.validate_pinned_mod_pin("jnsq", pin))
        # One file of each folder of the zip.
        zip_names = ["GameData/JNSQ/" + n for n in (
            "AntennaRange.png", "Cache/Dak.bin", "JNSQ_Bodies/Kerbin.cfg", "JNSQ_Configs/Kronometer.cfg",
            "JNSQ_Localization/en-us.cfg", "JNSQ_Plugins/Sigma/TweakChutes/Plugins/SigmaTweakChutes.dll",
            "JNSQ_Skybox/a.dds", "JNSQ_Textures/EVE/a.dds", "JNSQ_Textures/Flare/a.dds",
            "JNSQ_Textures/Icons/a.png", "JNSQ_Textures/KK/a.dds", "JNSQ_Textures/PluginData/a.dds",
            "JNSQ_Textures/scatterer/a.cfg", "LoadingScreens/Sigma88LoadingScreens.dll", "Meshes/a.obj",
            "Terrain/a.dds", "Version/JNSQ.version")] + ["Optional Mods/JNSQ_Rescale/a.cfg"]
        plan = provlib.plan_pinned_mod_install(zip_names, pin["gamedataFolders"], pin.get("gamedataRoot"))
        self.assertEqual([], list(provlib.pinned_mod_missing_entries(plan, pin["gamedataFolders"])))
        self.assertEqual(["Cache", "JNSQ_Bodies", "JNSQ_Configs", "JNSQ_Localization", "JNSQ_Textures/Icons",
                          "JNSQ_Textures/PluginData", "Meshes", "Terrain", "Version"],
                         sorted(dest[len("GameData/JNSQ/"):].rpartition("/")[0] for _, dest in plan))


class ModdedRangeProfileTests(unittest.TestCase):
    """modded-range (todo PHYSICS-RANGE-EXTENDER-SUPPORT, lanes PP-98 and PP-99) is stock-minimal plus
    EXACTLY Physics Range Extender."""

    def test_it_adds_exactly_physics_range_extender_to_stock_minimal(self):
        def load(name):
            with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
                return tomllib.load(fh)
        sm, mr = load("stock-minimal.toml"), load("modded-range.toml")
        self.assertEqual(["physicsrangeextender"], [o.get("pin") for o in mr["optionalMods"]])
        self.assertTrue(mr["optionalMods"][0]["required"])
        self.assertEqual("modded-range", mr["name"])
        self.assertEqual("automation/modded-range", mr["instanceDir"])
        for key in set(sm) | set(mr):
            if key not in ("name", "instanceDir", "optionalMods"):
                self.assertEqual(sm.get(key), mr.get(key), key)

    def test_the_pin_carries_ckans_digest_and_one_install_holds_it(self):
        with open(os.path.join(os.path.dirname(PROFILES_DIR), "pins.toml"), "rb") as fh:
            pin = tomllib.load(fh)["physicsrangeextender"]
        self.assertEqual(("1.22.0", "96cfacac37cddcd188ca1018d463941e769268168082ac514833a8bf1801d5f6"),
                         (pin["version"], pin["sha256"]))
        self.assertIsNone(provlib.validate_pinned_mod_pin("physicsrangeextender", pin))


class ModdedDiscoveryProfileTests(unittest.TestCase):
    """modded-discovery (todo RESEARCHBODIES-SUPPORT, lane RBD-1) is stock-minimal plus EXACTLY
    ResearchBodies, the Contract Configurator it needs and the test contracts of lane CCR-1."""

    def test_it_adds_exactly_the_mod_and_its_dependency_to_stock_minimal(self):
        loaded = []
        for name in ("stock-minimal.toml", "modded-discovery.toml"):
            with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
                loaded.append(tomllib.load(fh))
        sm, md = loaded
        self.assertEqual([("ContractConfigurator", "contractconfigurator", None),
                          ("ResearchBodies", "researchbodies", None),
                          ("ParsekTestContractPack", None, "gamedata/ParsekTestContractPack")],
                         [(o["name"], o.get("pin"), o.get("repoFolder")) for o in md["optionalMods"]])
        self.assertTrue(all(o["required"] for o in md["optionalMods"]))
        self.assertEqual("modded-discovery", md["name"])
        self.assertEqual("automation/modded-discovery", md["instanceDir"])
        for key in set(sm) | set(md):
            if key not in ("name", "instanceDir", "optionalMods"):
                self.assertEqual(sm.get(key), md.get(key), key)


class ModdedStrategiaProfileTests(unittest.TestCase):
    """modded-strategia (todo STRATEGIA-SUPPORT) is stock-minimal plus EXACTLY ReStrategia and the
    two mods it needs."""

    def test_it_adds_exactly_the_mod_and_its_dependencies_to_stock_minimal(self):
        loaded = []
        for name in ("stock-minimal.toml", "modded-strategia.toml"):
            with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
                loaded.append(tomllib.load(fh))
        sm, ms = loaded
        self.assertEqual([("ContractConfigurator", "contractconfigurator"),
                          ("CustomBarnKit", "custombarnkit"), ("ReStrategia", "restrategia")],
                         [(o["name"], o.get("pin")) for o in ms["optionalMods"]])
        self.assertTrue(all(o["required"] for o in ms["optionalMods"]))
        self.assertEqual("modded-strategia", ms["name"])
        self.assertEqual("automation/modded-strategia", ms["instanceDir"])
        for key in set(sm) | set(ms):
            if key not in ("name", "instanceDir", "optionalMods"):
                self.assertEqual(sm.get(key), ms.get(key), key)


class ModdedFundingProfileTests(unittest.TestCase):
    """modded-funding (todo CALENDAR-MODS-MONEY) is stock-minimal plus EXACTLY the three mods that
    pay on their own calendar and what they need."""

    def test_it_adds_exactly_the_mods_and_their_dependencies_to_stock_minimal(self):
        loaded = []
        for name in ("stock-minimal.toml", "modded-funding.toml"):
            with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
                loaded.append(tomllib.load(fh))
        sm, mf = loaded
        self.assertEqual([("SpaceTuxLibrary", "spacetuxlibrary"), ("KerbalChangelog", "kerbalchangelog"),
                          ("FlightTracker", "flighttracker"), ("CustomBarnKit", "custombarnkit"),
                          ("StateFunding", "statefundingcontinued"), ("Bureaucracy", "bureaucracy"),
                          ("Missioncontroller", "missioncontroller")],
                         [(o["name"], o.get("pin")) for o in mf["optionalMods"]])
        self.assertTrue(all(o["required"] for o in mf["optionalMods"]))
        self.assertEqual("modded-funding", mf["name"])
        self.assertEqual("automation/modded-funding", mf["instanceDir"])
        for key in set(sm) | set(mf):
            if key not in ("name", "instanceDir", "optionalMods"):
                self.assertEqual(sm.get(key), mf.get(key), key)


class ModdedScrapYardProfileTests(unittest.TestCase):
    """modded-scrapyard (todo SCRAPYARD-PARTS-LOST-AFTER-A-REWIND) is stock-tree plus ScrapYard."""

    def test_it_adds_exactly_scrapyard_to_stock_tree(self):
        loaded = []
        for name in ("stock-tree.toml", "modded-scrapyard.toml"):
            with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
                loaded.append(tomllib.load(fh))
        st, sy = loaded
        self.assertEqual([("ScrapYard", "scrapyard", True)],
                         [(o["name"], o.get("pin"), o["required"]) for o in sy["optionalMods"]])
        self.assertEqual("modded-scrapyard", sy["name"])
        self.assertEqual("automation/modded-scrapyard", sy["instanceDir"])
        for key in set(st) | set(sy):
            if key not in ("name", "instanceDir", "optionalMods"):
                self.assertEqual(st.get(key), sy.get(key), key)


class ModdedLightsProfileTests(unittest.TestCase):
    """modded-lights (todo MOD-LIGHTS-ON-REPLAYS) is stock-minimal plus EXACTLY three light mods and Mk-33."""

    def test_it_adds_exactly_the_three_light_mods_and_mk33_to_stock_minimal(self):
        loaded = []
        for name in ("stock-minimal.toml", "modded-lights.toml"):
            with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
                loaded.append(tomllib.load(fh))
        sm, ml = loaded
        self.assertEqual([("AviationLights", "aviationlights"),
                          ("EngineLightRelit", "enginelightrelit"),
                          ("SurfaceLights", "surfacelights"), ("Mk-33", "mk33")],
                         [(o["name"], o.get("pin")) for o in ml["optionalMods"]])
        self.assertTrue(all(o["required"] for o in ml["optionalMods"]))
        self.assertEqual("modded-lights", ml["name"])
        self.assertEqual("automation/modded-lights", ml["instanceDir"])
        for key in set(sm) | set(ml):
            if key not in ("name", "instanceDir", "optionalMods"):
                self.assertEqual(sm.get(key), ml.get(key), key)


class ModdedBackgroundProfileTests(unittest.TestCase):
    """modded-background (todos BACKGROUND-RESOURCE-PROCESSING and BONVOYAGE-DRIVES-NOT-RECORDED,
    lanes PP-130 and PP-131) is stock-minimal plus EXACTLY Background Resource Processing, the
    KSPBurst it needs, and BonVoyage."""

    def test_it_adds_exactly_the_mods_and_their_dependency_to_stock_minimal(self):
        loaded = []
        for name in ("stock-minimal.toml", "modded-background.toml"):
            with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
                loaded.append(tomllib.load(fh))
        sm, mb = loaded
        self.assertEqual(["backgroundresourceprocessing", "kspburst", "kspburstcompiler", "bonvoyage"],
                         [o.get("pin") for o in mb["optionalMods"]])
        self.assertTrue(all(o["required"] for o in mb["optionalMods"]))
        self.assertEqual("modded-background", mb["name"])
        self.assertEqual("automation/modded-background", mb["instanceDir"])
        for key in set(sm) | set(mb):
            if key not in ("name", "instanceDir", "optionalMods"):
                self.assertEqual(sm.get(key), mb.get(key), key)


class ModdedKrashProfileTests(unittest.TestCase):
    """modded-krash (todo KRASH-PRACTICE-JOINS-THE-TIMELINE, lane KRASH-1) is stock-minimal plus
    EXACTLY KRASH; the two libraries it needs are already in stock-minimal."""

    def test_it_adds_exactly_the_mod_to_stock_minimal(self):
        loaded = []
        for name in ("stock-minimal.toml", "modded-krash.toml"):
            with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
                loaded.append(tomllib.load(fh))
        sm, mk = loaded
        self.assertEqual([("KRASH", "krash", True)],
                         [(o["name"], o.get("pin"), o["required"]) for o in mk["optionalMods"]])
        self.assertEqual("modded-krash", mk["name"])
        self.assertEqual("automation/modded-krash", mk["instanceDir"])
        for needed in ("000_ClickThroughBlocker", "001_ToolbarControl"):
            self.assertIn(needed, mk["devSourcedMods"])
        for key in set(sm) | set(mk):
            if key not in ("name", "instanceDir", "optionalMods"):
                self.assertEqual(sm.get(key), mk.get(key), key)


class ModdedSeamlessProfileTests(unittest.TestCase):
    """modded-seamless (todo SEAMLESS-HELD-SCENE-LOADS) is stock-minimal plus EXACTLY Seamless and
    Loading Screen Manager."""

    def test_it_adds_exactly_the_two_mods_to_stock_minimal(self):
        loaded = []
        for name in ("stock-minimal.toml", "modded-seamless.toml"):
            with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
                loaded.append(tomllib.load(fh))
        sm, ms = loaded
        self.assertEqual([("Seamless", "seamless", True),
                          ("LoadingScreenManager", "loadingscreenmanager", True)],
                         [(o["name"], o.get("pin"), o["required"]) for o in ms["optionalMods"]])
        self.assertEqual("modded-seamless", ms["name"])
        self.assertEqual("automation/modded-seamless", ms["instanceDir"])
        for key in set(sm) | set(ms):
            if key not in ("name", "instanceDir", "optionalMods"):
                self.assertEqual(sm.get(key), ms.get(key), key)


class ModdedCryoProfileTests(unittest.TestCase):
    """modded-cryo (todo DEEPFREEZE-FROZEN-KERBAL-READS-AS-DEAD) is stock-minimal plus EXACTLY the two
    mods that freeze kerbals and what they need."""

    def test_it_adds_exactly_the_mods_and_their_dependencies_to_stock_minimal(self):
        loaded = []
        for name in ("stock-minimal.toml", "modded-cryo.toml"):
            with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
                loaded.append(tomllib.load(fh))
        sm, mc = loaded
        self.assertEqual([("USILifeSupport", "usilifesupport"),
                          ("BackgroundResources", "backgroundresources"), ("DeepFreeze", "deepfreeze")],
                         [(o["name"], o.get("pin")) for o in mc["optionalMods"]])
        self.assertTrue(all(o["required"] for o in mc["optionalMods"]))
        self.assertEqual("modded-cryo", mc["name"])
        self.assertEqual("automation/modded-cryo", mc["instanceDir"])
        for key in set(sm) | set(mc):
            if key not in ("name", "instanceDir", "optionalMods"):
                self.assertEqual(sm.get(key), mc.get(key), key)


class ModdedWildBlueProfileTests(unittest.TestCase):
    """modded-wildblue (todos WILD-BLUE-LAB-SCIENCE-TWICE and WILD-BLUE-LOOKS-ON-REPLAYS) is
    stock-minimal plus EXACTLY MOLE, Pathfinder, Mk-33 and Decals."""

    def test_it_adds_exactly_the_four_mods_to_stock_minimal(self):
        loaded = []
        for name in ("stock-minimal.toml", "modded-wildblue.toml"):
            with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
                loaded.append(tomllib.load(fh))
        sm, mw = loaded
        self.assertEqual(["mole", "pathfinder", "mk33", "decals"], [o.get("pin") for o in mw["optionalMods"]])
        self.assertTrue(all(o["required"] for o in mw["optionalMods"]))
        self.assertEqual("modded-wildblue", mw["name"])
        self.assertEqual("automation/modded-wildblue", mw["instanceDir"])
        for key in set(sm) | set(mw):
            if key not in ("name", "instanceDir", "optionalMods"):
                self.assertEqual(sm.get(key), mw.get(key), key)


class ModdedBuffaloProfileTests(unittest.TestCase):
    """modded-buffalo (todo WILD-BLUE-MOTIONS) is stock-minimal plus EXACTLY Buffalo 2, DSEV and Airships."""

    def test_it_adds_exactly_the_three_mods_to_stock_minimal(self):
        loaded = []
        for name in ("stock-minimal.toml", "modded-buffalo.toml"):
            with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
                loaded.append(tomllib.load(fh))
        sm, mb = loaded
        self.assertEqual(["buffalo2", "dsev", "airships"], [o.get("pin") for o in mb["optionalMods"]])
        self.assertTrue(all(o["required"] for o in mb["optionalMods"]))
        self.assertEqual("modded-buffalo", mb["name"])
        self.assertEqual("automation/modded-buffalo", mb["instanceDir"])
        for key in set(sm) | set(mb):
            if key not in ("name", "instanceDir", "optionalMods"):
                self.assertEqual(sm.get(key), mb.get(key), key)


class ModdedSunkWorksProfileTests(unittest.TestCase):
    """modded-sunkworks (todo SUNK-WORKS-MARITIME) is stock-minimal plus EXACTLY Sunk Works Maritime."""

    def test_it_adds_exactly_the_mod_to_stock_minimal(self):
        loaded = []
        for name in ("stock-minimal.toml", "modded-sunkworks.toml"):
            with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
                loaded.append(tomllib.load(fh))
        sm, sw = loaded
        self.assertEqual(["sunkworks"], [o.get("pin") for o in sw["optionalMods"]])
        self.assertTrue(all(o["required"] for o in sw["optionalMods"]))
        self.assertEqual("modded-sunkworks", sw["name"])
        self.assertEqual("automation/modded-sunkworks", sw["instanceDir"])
        for key in set(sm) | set(sw):
            if key not in ("name", "instanceDir", "optionalMods"):
                self.assertEqual(sm.get(key), sw.get(key), key)


class C1CareerProfileTests(unittest.TestCase):
    """c1-career mirrors V's play install for the lanes that replay his career
    (RFF-1 / RFF-2 on the operator-local fixture parsek-c1): modded-compat minus
    EXACTLY ProbesBeforeCrew, which V does not run and which moves parts between tech
    nodes. Every other key is modded-compat's (and so modded-restock's), so a career
    save compared on it differs from V's own only where his install has mods the dev
    install lacks (listed in the profile header)."""

    def _load(self, name):
        with open(os.path.join(PROFILES_DIR, name), "rb") as fh:
            return tomllib.load(fh)

    def test_c1_career_drops_exactly_probes_before_crew(self):
        mc = self._load("modded-compat.toml")
        c1 = self._load("c1-career.toml")
        self.assertIn("ProbesBeforeCrew", mc["devSourcedMods"],
                      "modded-compat no longer carries ProbesBeforeCrew; re-derive c1-career")
        self.assertEqual([m for m in mc["devSourcedMods"] if m != "ProbesBeforeCrew"],
                         c1["devSourcedMods"])
        self.assertNotIn("ProbesBeforeCrew", c1["devSourcedMods"])
        self.assertTrue({"CommunityTechTree", "ReStock", "ReStockPlus", "B9PartSwitch"}
                        <= set(c1["devSourcedMods"]))

    def test_c1_career_matches_modded_compat_and_modded_restock_everywhere_else(self):
        c1 = self._load("c1-career.toml")
        self.assertEqual("c1-career", c1["name"])
        self.assertEqual("automation/c1-career", c1["instanceDir"])
        for other in ("modded-compat.toml", "modded-restock.toml"):
            o = self._load(other)
            self.assertNotEqual(o["instanceDir"], c1["instanceDir"])
            for key in set(o) | set(c1):
                if key in ("name", "instanceDir", "devSourcedMods"):
                    continue
                self.assertEqual(o.get(key), c1.get(key),
                                 "c1-career differs from %s at %r" % (other, key))


class PhaseInstallEmptyStackTests(unittest.TestCase):
    """Guards reviewer 14 (the mask that hid BLOCKER 1): phase_install must WARN
    loudly when a profile has no stackComponents instead of silently doing
    nothing."""

    def test_empty_stack_warns(self):
        import provision
        ctx = provision.ProvisionContext(
            profile_name="broken", pins={}, profile={"stackComponents": []},
            umbrella_root=".", dry_run=True, repair=False, parsek_dll_override=None)
        provision.phase_install(ctx)
        self.assertTrue(any("NO stackComponents" in l for l in ctx.log_lines),
                        "empty stackComponents must produce a WARN")
        self.assertTrue(any(l.startswith("[Provision][Warn][Install]") for l in ctx.log_lines))

    def test_nonempty_stack_no_warn(self):
        import provision
        ctx = provision.ProvisionContext(
            profile_name="ok", pins={},
            profile={"stackComponents": ["krpc", "parsek"]},
            umbrella_root=".", dry_run=True, repair=False, parsek_dll_override=None)
        provision.phase_install(ctx)
        self.assertFalse(any("NO stackComponents" in l for l in ctx.log_lines))


class LivePhasesImplementedTests(unittest.TestCase):
    """M-A6.1: the heavy live phases are implemented, so the old EC-LIVE guard is
    gone. A live run now genuinely provisions; it aborts at DOWNLOAD when a
    consumed sha256 is still OPEN (the mechjeb2 pin, EC-13, no-network guard), and
    a live --repair is no longer blocked up front.

    Live-mode ctxs use a throwaway umbrella tempdir: a non-dry-run abort() logs
    through log(), which writes provision-log.txt under the instance dir, and that
    must never land in the repo tree."""

    def test_ec_live_guard_removed(self):
        import provision
        self.assertFalse(hasattr(provision, "_guard_live_unimplemented"),
                         "the EC-LIVE unimplemented-phase guard must be gone once live phases land")

    def test_live_download_open_pin_aborts_ec13_no_network(self):
        import tempfile
        import provision
        with tempfile.TemporaryDirectory() as umbrella:
            ctx = provision.ProvisionContext(
                profile_name="x",
                pins={"krpc": {"releaseZipUrl": "OPEN", "releaseZipSha256": "OPEN"},
                      "krpc_mechjeb": {}, "mechjeb2": {"downloadUrl": "OPEN", "sha256": "OPEN"}},
                profile={}, umbrella_root=umbrella, dry_run=False, repair=False,
                parsek_dll_override=None)
            provision.phase_download(ctx)  # must not touch the network
            self.assertTrue(ctx.aborted)
            self.assertIn("EC-13", ctx.abort_reason)


class DevSourcedModVerifyTests(unittest.TestCase):
    """BLOCKER 1: dev-sourced mods are verified INSTANCE-side. phase_clone hashes
    the instance copy (partial-copy detection), phase_verify re-hashes the
    instance GameData/<mod> against the manifest (swapped-DLL / injected-file
    drift), and --repair scoped-deletes + re-copies so an INJECTED extra file --
    which a plain overwrite-only re-copy can never remove -- converges.

    Live-mode ctxs use a throwaway umbrella tempdir under automation/ (so the
    EC-16 fence + provision-log writes stay out of the repo)."""

    def _ctx(self, umbrella):
        import provision
        os.makedirs(os.path.join(umbrella, "Kerbal Space Program", "GameData"), exist_ok=True)
        profile = {"instanceDir": "automation/test", "baseInstall": "Kerbal Space Program",
                   "devSourcedMods": ["MyMod"]}
        return provision.ProvisionContext(
            profile_name="t", pins={}, profile=profile, umbrella_root=umbrella,
            dry_run=False, repair=False, parsek_dll_override=None)

    def _make_src_mod(self, ctx, files):
        src = os.path.join(ctx.dev_install, "GameData", "MyMod")
        for rel, data in files.items():
            p = os.path.join(src, rel.replace("/", os.sep))
            os.makedirs(os.path.dirname(p), exist_ok=True)
            with open(p, "wb") as fh:
                fh.write(data)
        return src

    def _manifest(self, dev_status):
        return {"components": {}, "junctionTargets": {}, "devSourcedMods": dev_status}

    def _full_copy(self, ctx):
        import provision
        src = self._make_src_mod(ctx, {"a.dll": b"aaaa", "sub/b.cfg": b"bbbb"})
        dst = os.path.join(ctx.instance_dir, "GameData", "MyMod")
        h = provision._copy_and_verify_dev_mod(ctx, "MyMod", src, dst)
        return src, dst, h

    def test_partial_copy_aborts_ec3(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            src = self._make_src_mod(ctx, {"a.dll": b"aaaa", "sub/b.cfg": b"bbbb"})
            dst = os.path.join(ctx.instance_dir, "GameData", "MyMod")
            orig = provision._copy_dir

            def partial(c, s, d, skip_top=None):
                os.makedirs(d, exist_ok=True)
                with open(os.path.join(d, "a.dll"), "wb") as fh:
                    fh.write(b"aaaa")  # only ONE of the two source files
                return 1, 4

            provision._copy_dir = partial
            try:
                res = provision._copy_and_verify_dev_mod(ctx, "MyMod", src, dst)
            finally:
                provision._copy_dir = orig
            self.assertIsNone(res)
            self.assertTrue(ctx.aborted)
            self.assertIn("EC-3", ctx.abort_reason)
            self.assertTrue(any("partial copy" in l for l in ctx.log_lines))

    def test_full_copy_verifies_clean(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            _src, _dst, h = self._full_copy(ctx)
            self.assertTrue(h)
            self.assertFalse(ctx.aborted)
            ok = provision.phase_verify(ctx, self._manifest({"MyMod": h}))
            self.assertTrue(ok)
            self.assertEqual(getattr(ctx, "verify_drift", []), [])

    def test_swapped_dll_detected_and_repaired(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            _src, dst, h = self._full_copy(ctx)
            # Swap the installed DLL for different bytes (post-clone clobber).
            with open(os.path.join(dst, "a.dll"), "wb") as fh:
                fh.write(b"EVIL")
            ok = provision.phase_verify(ctx, self._manifest({"MyMod": h}))
            self.assertFalse(ok)
            self.assertTrue(any(d.field == "devSourcedMods.MyMod" for d in ctx.verify_drift))
            # Repair -> re-copy from source -> converges.
            provision._repair_dev_mods(ctx, ["MyMod"])
            ok2 = provision.phase_verify(ctx, self._manifest({"MyMod": h}))
            self.assertTrue(ok2)

    def test_injected_extra_file_removed_by_repair(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            _src, dst, h = self._full_copy(ctx)
            injected = os.path.join(dst, "sub", "evil.dll")
            with open(injected, "wb") as fh:
                fh.write(b"injected")
            ok = provision.phase_verify(ctx, self._manifest({"MyMod": h}))
            self.assertFalse(ok, "an injected extra file must drift")
            provision._repair_dev_mods(ctx, ["MyMod"])
            self.assertFalse(os.path.exists(injected),
                             "scoped-delete + re-copy must remove the injected file")
            ok2 = provision.phase_verify(ctx, self._manifest({"MyMod": h}))
            self.assertTrue(ok2)

    def test_missing_instance_mod_drifts(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            _src, dst, h = self._full_copy(ctx)
            import shutil
            shutil.rmtree(dst)
            ok = provision.phase_verify(ctx, self._manifest({"MyMod": h}))
            self.assertFalse(ok)
            self.assertTrue(any(d.field == "devSourcedMods.MyMod" and d.actual is None
                                for d in ctx.verify_drift))

    def test_scoped_delete_refuses_outside_instance_gamedata(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            # A target OUTSIDE the instance GameData must never be deleted.
            outside = os.path.join(ctx.dev_install, "GameData", "MyMod")
            self._make_src_mod(ctx, {"a.dll": b"aaaa"})
            self.assertTrue(os.path.isdir(outside))
            ok = provision._scoped_delete_instance_subtree(ctx, outside)
            self.assertFalse(ok)
            self.assertTrue(os.path.isdir(outside), "dev-install path must survive")


class DeployAbortTests(unittest.TestCase):
    """SF8: with no --parsek-dll override and no worktree bin/Debug build, a LIVE
    DEPLOY aborts EC-9 demanding --parsek-dll (never deploys an unrelated
    worktree's DLL); a dry-run only warns and exits cleanly."""

    def _ctx(self, um, dry_run):
        import provision
        return provision.ProvisionContext(
            profile_name="t", pins={}, profile={"instanceDir": "automation/test"},
            umbrella_root=um, dry_run=dry_run, repair=False, parsek_dll_override=None)

    def test_live_deploy_aborts_when_no_source(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            saved = provision.WORKTREE_ROOT
            provision.WORKTREE_ROOT = os.path.join(um, "empty-worktree")
            try:
                ctx = self._ctx(um, dry_run=False)
                provision.phase_deploy(ctx)
            finally:
                provision.WORKTREE_ROOT = saved
            self.assertTrue(ctx.aborted)
            self.assertIn("EC-9", ctx.abort_reason)
            self.assertTrue(any("--parsek-dll" in l for l in ctx.log_lines))

    def test_dry_run_no_source_warns_not_abort(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            saved = provision.WORKTREE_ROOT
            provision.WORKTREE_ROOT = os.path.join(um, "empty-worktree")
            try:
                ctx = self._ctx(um, dry_run=True)
                provision.phase_deploy(ctx)
            finally:
                provision.WORKTREE_ROOT = saved
            self.assertFalse(ctx.aborted)
            self.assertTrue(any("would ABORT" in l for l in ctx.log_lines))


class BufferedLogTests(unittest.TestCase):
    """SF2: a live run whose instanceDir aliases the dev install aborts EC-16 in
    PREFLIGHT WITHOUT creating provision-log.txt at the alias target -- log lines
    stay buffered until the gate opens the file."""

    def test_mis_aliased_profile_writes_no_log_before_gate(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            dev = os.path.join(um, "Kerbal Space Program")
            os.makedirs(dev, exist_ok=True)
            ctx = provision.ProvisionContext(
                profile_name="t", pins={},
                profile={"instanceDir": "Kerbal Space Program",
                         "baseInstall": "Kerbal Space Program"},
                umbrella_root=um, dry_run=False, repair=False, parsek_dll_override=None)
            provision.phase_preflight(ctx)
            self.assertTrue(ctx.aborted)
            self.assertIn("EC-16", ctx.abort_reason)
            self.assertFalse(ctx.log_file_enabled)
            self.assertFalse(os.path.exists(
                os.path.join(dev, "GameData", "Parsek", "provision-log.txt")),
                "no provision-log.txt may be written at the alias target before the gate")


class LivePhaseExceptionTests(unittest.TestCase):
    """SF3: an OSError / subprocess failure / missing dotnet mid-live-run is
    caught by run(), converted to a clean EC abort + exit 2 with the lock
    released; the .provision-incomplete marker is left in place."""

    def _live_ctx(self, um):
        import provision
        os.makedirs(os.path.join(um, "Kerbal Space Program"), exist_ok=True)
        return provision.ProvisionContext(
            profile_name="t", pins={},
            profile={"instanceDir": "automation/test", "baseInstall": "Kerbal Space Program"},
            umbrella_root=um, dry_run=False, repair=False, parsek_dll_override=None)

    def test_dotnet_missing_filenotfound_aborts_ec4(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._live_ctx(um)
            saved = {n: getattr(provision, n) for n in
                     ("phase_preflight", "phase_pin", "phase_download", "phase_build_tt")}
            provision.phase_preflight = lambda c: None
            provision.phase_pin = lambda c: {}
            provision.phase_download = lambda c: None

            def boom(c, resolved):
                raise FileNotFoundError("dotnet")

            provision.phase_build_tt = boom
            try:
                code = provision.run(ctx)
            finally:
                for n, f in saved.items():
                    setattr(provision, n, f)
            self.assertEqual(code, 2)
            self.assertTrue(ctx.aborted)
            self.assertIn("EC-4", ctx.abort_reason)

    def test_copy_oserror_aborts_ec6_marker_stays_lock_released(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._live_ctx(um)
            provision._write_incomplete_marker(ctx)
            marker = provision._incomplete_marker_path(ctx)
            lock_path = os.path.join(ctx.parsek_gamedata, ".ksp-machine.lock")
            # Production-shaped payload: release re-reads the file and confirms
            # the pid is ours before deleting (an empty {} is not an owned lock).
            with open(lock_path, "w", encoding="utf-8") as fh:
                fh.write('{"pid": %d}' % os.getpid())
            ctx.lock_path = lock_path
            ctx.lock_acquired = True
            saved = {n: getattr(provision, n) for n in
                     ("phase_preflight", "phase_pin", "phase_download",
                      "phase_build_tt", "phase_pair", "phase_clone")}
            provision.phase_preflight = lambda c: None
            provision.phase_pin = lambda c: {}
            provision.phase_download = lambda c: None
            provision.phase_build_tt = lambda c, r: None
            provision.phase_pair = lambda c: None

            def boom(c):
                raise OSError("disk gone")

            provision.phase_clone = boom
            try:
                code = provision.run(ctx)
            finally:
                for n, f in saved.items():
                    setattr(provision, n, f)
            self.assertEqual(code, 2)
            self.assertIn("EC-6", ctx.abort_reason)
            self.assertTrue(os.path.isfile(marker), "marker must stay after a failed live run")
            self.assertFalse(os.path.isfile(lock_path), "owned lock must be released")



class ArtifactCachePureTests(unittest.TestCase):
    """The shared umbrella artifact cache's pure half: content-addressed keys, the
    consult-before-download decision (never trusting an entry that does not re-hash
    to the pin), and the seed plan."""

    SHA_A = "a" * 64
    SHA_B = "b" * 64

    def _pins(self, krpc=None, kmj=None, mj=None):
        return {"krpc": {"releaseZipUrl": "https://x/krpc.zip", "releaseZipSha256": krpc},
                "krpc_mechjeb": {"downloadUrl": "https://x/kmj.zip", "releaseZipSha256": kmj},
                "mechjeb2": {"downloadUrl": "https://x/mj.zip", "sha256": mj}}

    def test_cache_key_is_the_lowercase_digest_or_nothing(self):
        self.assertEqual(self.SHA_A, provlib.artifact_cache_key(self.SHA_A))
        self.assertEqual(self.SHA_A, provlib.artifact_cache_key(" " + "A" * 64 + " "))
        for bad in (None, "", "OPEN", "OPEN-fill-at-first-download", "a" * 63, "a" * 65,
                    "g" * 64, "../" + "a" * 61, "a" * 60 + "/..."):
            with self.subTest(bad=bad):
                self.assertIsNone(provlib.artifact_cache_key(bad))

    def test_cache_dir_is_under_the_umbrella_automation_dir(self):
        self.assertEqual("C:/um/automation/.artifact-cache",
                         provlib.artifact_cache_dir("C:\\um\\"))
        self.assertEqual("/um/automation/.artifact-cache", provlib.artifact_cache_dir("/um"))

    def test_decision_hit_miss_corrupt_and_no_key(self):
        d = provlib.decide_artifact_fetch
        self.assertEqual(provlib.ArtifactFetchDecision("use-cache", "cache-hit", False),
                         d(self.SHA_A, True, self.SHA_A))
        self.assertEqual(provlib.ArtifactFetchDecision("use-cache", "cache-hit", False),
                         d("A" * 64, True, self.SHA_A.upper()))
        self.assertEqual(provlib.ArtifactFetchDecision("download", "cache-miss", True),
                         d(self.SHA_A, False, None))
        # Present but unreadable (hash None) or hashing to anything else: never used.
        for got in (self.SHA_B, None, ""):
            with self.subTest(got=got):
                self.assertEqual(provlib.ArtifactFetchDecision("download", "cache-corrupt", True),
                                 d(self.SHA_A, True, got))
        self.assertEqual(provlib.ArtifactFetchDecision("download", "no-cache-key", False),
                         d("OPEN", True, "OPEN"))

    def test_pinned_artifacts_follow_download_order_and_the_real_pins(self):
        arts = provlib.pinned_release_artifacts(self._pins(self.SHA_A, self.SHA_B, "OPEN"))
        self.assertEqual(["krpc", "krpc_mechjeb", "mechjeb2"], [a.comp for a in arts])
        self.assertEqual([self.SHA_A, self.SHA_B, "OPEN"], [a.sha256 for a in arts])
        with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "pins.toml"), "rb") as fh:
            real = tomllib.load(fh)
        # Every committed pin carries a URL and a usable cache key, so every pinned
        # artifact is cacheable (an OPEN pin would silently bypass the cache).
        for art in provlib.pinned_release_artifacts(real):
            with self.subTest(comp=art.comp):
                self.assertTrue(art.url and not provlib.is_open_pin(art.url))
                self.assertIsNotNone(provlib.artifact_cache_key(art.sha256))

    def test_seed_plan_takes_only_pinned_hashes_once_each(self):
        pins = self._pins(self.SHA_A, self.SHA_B, "OPEN")
        candidates = {"/w1/.cache/krpc-0.5.4.zip": self.SHA_A,
                      "/w0/.cache/renamed.bin": self.SHA_A,        # same hash, sorts first
                      "/w1/.cache/TestingTools.dll": "c" * 64,     # not pinned
                      "/w1/.cache/kmj.zip": self.SHA_B.upper()}
        plan = provlib.plan_cache_seed(pins, candidates, cached_keys=[self.SHA_B])
        self.assertEqual(
            [("/w0/.cache/renamed.bin", self.SHA_A, "krpc", "copy"),
             ("/w1/.cache/kmj.zip", self.SHA_B, "krpc_mechjeb", "already-cached")],
            [(e.source, e.sha256, e.comp, e.action) for e in plan])
        self.assertEqual([], provlib.plan_cache_seed({}, candidates, []))

    def test_stale_temp_file_predicate(self):
        stale = provlib.is_stale_cache_tmp
        name = self.SHA_A + ".tmp-4242"
        self.assertTrue(stale(name, 3600))
        self.assertTrue(stale(name, 10 ** 6))
        self.assertFalse(stale(name, 3599))                     # may be mid-copy
        for other in (self.SHA_A, self.SHA_A + ".tmp-", self.SHA_A + ".tmp-12x",
                      "junk.tmp-1", "A" * 64 + ".tmp-1", "notes.txt"):
            with self.subTest(name=other):
                self.assertFalse(stale(other, 10 ** 6))

    def test_action_plan_names_the_shared_cache(self):
        plan = provlib.build_action_plan({}, {})
        self.assertTrue(any(provlib.ARTIFACT_CACHE_RELDIR in a.detail for a in plan))


class ArtifactCacheShellTests(unittest.TestCase):
    """phase_download and seed_artifact_cache over temp dirs: the real code path,
    with only the network (``provision._download``) and the per-worktree CACHE_DIR
    redirected. No instance, no umbrella outside the temp dir."""

    def setUp(self):
        import io
        import provision
        import zipfile
        self.provision = provision
        self.tmp = tempfile.TemporaryDirectory()
        self.um = os.path.join(self.tmp.name, "umbrella")
        os.makedirs(self.um)
        self.saved_cache_dir = provision.CACHE_DIR
        self.saved_download = provision._download
        provision.CACHE_DIR = os.path.join(self.tmp.name, "wt-cache")
        self.zips = {}
        for comp in ("krpc", "krpc_mechjeb", "mechjeb2"):
            buf = io.BytesIO()
            with zipfile.ZipFile(buf, "w") as zf:
                zf.writestr("GameData/%s/x.dll" % comp, comp.encode())
            self.zips[comp] = buf.getvalue()
        self.sha = {c: provision.sha256_bytes(b) for c, b in self.zips.items()}
        self.url = {c: "https://host.invalid/%s-1.0.zip" % c for c in self.zips}
        self.pins = {
            "krpc": {"releaseZipUrl": self.url["krpc"], "releaseZipSha256": self.sha["krpc"],
                     "releaseCompileDlls": [], "mustNotContain": []},
            "krpc_mechjeb": {"downloadUrl": self.url["krpc_mechjeb"],
                             "releaseZipSha256": self.sha["krpc_mechjeb"]},
            "mechjeb2": {"downloadUrl": self.url["mechjeb2"], "sha256": self.sha["mechjeb2"]},
        }
        self.calls = []
        by_url = {self.url[c]: c for c in self.zips}

        def fake_download(ctx, url):
            self.calls.append(url)
            return self.served.get(by_url[url])

        self.served = dict(self.zips)
        provision._download = fake_download

    def tearDown(self):
        self.provision.CACHE_DIR = self.saved_cache_dir
        self.provision._download = self.saved_download
        self.tmp.cleanup()

    def _ctx(self, dry_run=False):
        return self.provision.ProvisionContext(
            profile_name="t", pins=self.pins, profile={}, umbrella_root=self.um,
            dry_run=dry_run, repair=False, parsek_dll_override=None)

    def _entry(self, comp):
        return os.path.join(self.um, "automation", ".artifact-cache", self.sha[comp])

    def _read(self, path):
        with open(path, "rb") as fh:
            return fh.read()

    def test_miss_downloads_and_populates_then_hit_skips_the_download(self):
        ctx = self._ctx()
        self.provision.phase_download(ctx)
        self.assertFalse(ctx.aborted, ctx.abort_reason)
        self.assertEqual(3, len(self.calls))
        for comp in self.zips:
            self.assertEqual(self.zips[comp], self._read(self._entry(comp)))
            # The per-worktree copy INSTALL reads is still written, by URL basename.
            self.assertEqual(self.zips[comp], self._read(os.path.join(
                self.provision.CACHE_DIR, os.path.basename(self.url[comp]))))
        self.assertTrue(any("cache-miss" in l for l in ctx.log_lines))
        # Second run (a fresh worktree): nothing is downloaded at all.
        self.calls.clear()
        self.served = {}
        ctx2 = self._ctx()
        self.provision.phase_download(ctx2)
        self.assertFalse(ctx2.aborted, ctx2.abort_reason)
        self.assertEqual([], self.calls)
        self.assertEqual(3, sum("cache-hit" in l for l in ctx2.log_lines))

    def test_a_hit_reads_the_entry_once_and_hashes_those_bytes(self):
        # The live fetch must not hash the file and then re-read it (a swap between the
        # two would slip unverified bytes through): with every file-hashing helper
        # disabled, a hit still succeeds, so the hash came from the bytes it returned.
        os.makedirs(os.path.dirname(self._entry("krpc")))
        for comp in self.zips:
            with open(self._entry(comp), "wb") as fh:
                fh.write(self.zips[comp])
        saved = (self.provision._hash_cache_entry, self.provision.sha256_file)

        def forbidden(*_a, **_k):
            raise AssertionError("the live fetch hashed the cache file on disk")

        self.provision._hash_cache_entry = forbidden
        self.provision.sha256_file = forbidden
        try:
            ctx = self._ctx()
            self.provision.phase_download(ctx)
        finally:
            self.provision._hash_cache_entry, self.provision.sha256_file = saved
        self.assertFalse(ctx.aborted, ctx.abort_reason)
        self.assertEqual([], self.calls)
        self.assertEqual(3, sum("cache-hit" in l for l in ctx.log_lines))

    def test_corrupt_entry_is_never_used_and_is_replaced(self):
        os.makedirs(os.path.dirname(self._entry("mechjeb2")))
        for comp in self.zips:
            with open(self._entry(comp), "wb") as fh:
                fh.write(self.zips[comp] if comp != "mechjeb2" else b"torn")
        ctx = self._ctx()
        self.provision.phase_download(ctx)
        self.assertFalse(ctx.aborted, ctx.abort_reason)
        self.assertEqual([self.url["mechjeb2"]], self.calls)
        self.assertEqual(self.zips["mechjeb2"], self._read(self._entry("mechjeb2")))
        self.assertTrue(any("cache-corrupt" in l for l in ctx.log_lines))

    def test_a_bad_download_aborts_and_populates_nothing(self):
        self.served["krpc"] = b"not the pinned bytes"
        ctx = self._ctx()
        self.provision.phase_download(ctx)
        self.assertTrue(ctx.aborted)
        self.assertIn("EC-3", ctx.abort_reason)
        self.assertFalse(os.path.exists(self._entry("krpc")))

    def test_a_wrong_layout_krpc_zip_is_never_cached(self):
        self.pins["krpc"]["releaseCompileDlls"] = ["KRPC.Core.dll"]
        ctx = self._ctx()
        self.provision.phase_download(ctx)
        self.assertTrue(ctx.aborted)
        self.assertFalse(os.path.exists(self._entry("krpc")))

    def test_dry_run_reports_the_cache_and_touches_nothing(self):
        os.makedirs(os.path.dirname(self._entry("krpc")))
        with open(self._entry("krpc"), "wb") as fh:
            fh.write(self.zips["krpc"])
        ctx = self._ctx(dry_run=True)
        self.provision.phase_download(ctx)
        self.assertEqual([], self.calls)
        self.assertFalse(os.path.exists(self.provision.CACHE_DIR))
        self.assertEqual(["cache-hit", "cache-miss", "cache-miss"],
                         [l.split("artifact-cache=")[1].split()[0]
                          for l in ctx.log_lines if "artifact-cache=" in l])

    def _seed_src(self):
        src = os.path.join(self.tmp.name, "other-worktree-cache")
        os.makedirs(os.path.join(src, "krpc-src"))           # a clone dir: skipped
        with open(os.path.join(src, "renamed-krpc.zip"), "wb") as fh:
            fh.write(self.zips["krpc"])
        with open(os.path.join(src, "krpc-mechjeb-1.0.zip"), "wb") as fh:
            fh.write(self.zips["krpc_mechjeb"])
        with open(os.path.join(src, "TestingTools.dll"), "wb") as fh:
            fh.write(b"not pinned")
        return src

    def test_seed_copies_only_pinned_hashes_and_reports_completeness(self):
        src = self._seed_src()
        code = self.provision.seed_artifact_cache(self.pins, self.um, [src])
        self.assertEqual(1, code, "mechjeb2 is still missing from the cache")
        self.assertEqual(sorted([self.sha["krpc"], self.sha["krpc_mechjeb"]]),
                         sorted(os.listdir(os.path.dirname(self._entry("krpc")))))
        with open(os.path.join(src, "mj.zip"), "wb") as fh:
            fh.write(self.zips["mechjeb2"])
        self.assertEqual(0, self.provision.seed_artifact_cache(self.pins, self.um, [src]))
        self.assertEqual(self.zips["mechjeb2"], self._read(self._entry("mechjeb2")))
        self.assertEqual([], self.calls, "seeding never downloads")

    def test_seed_replaces_a_corrupt_entry_and_dry_run_writes_nothing(self):
        src = self._seed_src()
        self.assertEqual(1, self.provision.seed_artifact_cache(self.pins, self.um, [src],
                                                               dry_run=True))
        self.assertFalse(os.path.exists(os.path.dirname(self._entry("krpc"))))
        os.makedirs(os.path.dirname(self._entry("krpc")))
        with open(self._entry("krpc"), "wb") as fh:
            fh.write(b"torn")
        self.provision.seed_artifact_cache(self.pins, self.um, [src])
        self.assertEqual(self.zips["krpc"], self._read(self._entry("krpc")))

    def test_seed_skips_an_unreadable_file_with_a_warning(self):
        src = self._seed_src()
        bad = os.path.join(src, "renamed-krpc.zip")
        real = self.provision.sha256_file

        def flaky(path):
            if os.path.normcase(path) == os.path.normcase(bad):
                raise OSError("sharing violation")
            return real(path)

        self.provision.sha256_file = flaky
        try:
            ctx_lines = []
            saved_log = self.provision.log

            def capture(ctx, level, step, message):
                ctx_lines.append((level, message))
                saved_log(ctx, level, step, message)

            self.provision.log = capture
            try:
                code = self.provision.seed_artifact_cache(self.pins, self.um, [src])
            finally:
                self.provision.log = saved_log
        finally:
            self.provision.sha256_file = real
        self.assertEqual(1, code)
        self.assertTrue(any(lv == "Warn" and "unreadable, skipped" in m and bad in m
                            for lv, m in ctx_lines))
        # The readable pinned file was still seeded; the unreadable one was not.
        self.assertTrue(os.path.isfile(self._entry("krpc_mechjeb")))
        self.assertFalse(os.path.exists(self._entry("krpc")))

    def test_seed_sweeps_only_stale_temp_files(self):
        import time
        cache = os.path.dirname(self._entry("krpc"))
        os.makedirs(cache)
        old_tmp = os.path.join(cache, self.sha["krpc"] + ".tmp-111")
        young_tmp = os.path.join(cache, self.sha["krpc"] + ".tmp-222")
        foreign = os.path.join(cache, "README.txt")
        for path in (old_tmp, young_tmp, foreign):
            with open(path, "wb") as fh:
                fh.write(b"x")
        past = time.time() - 2 * provlib.CACHE_TMP_STALE_SECONDS
        os.utime(old_tmp, (past, past))
        os.utime(foreign, (past, past))
        # A dry run sweeps nothing.
        self.provision.seed_artifact_cache(self.pins, self.um, [self._seed_src()], dry_run=True)
        self.assertTrue(os.path.exists(old_tmp))
        self.provision.seed_artifact_cache(self.pins, self.um, [self._seed_src_again()])
        self.assertFalse(os.path.exists(old_tmp))
        self.assertTrue(os.path.exists(young_tmp))
        self.assertTrue(os.path.exists(foreign))

    def _seed_src_again(self):
        return os.path.join(self.tmp.name, "other-worktree-cache")

    def test_cli_seed_needs_no_profile_and_a_bare_call_still_needs_one(self):
        src = os.path.join(self.tmp.name, "empty")
        os.makedirs(src)
        # Real pins.toml, empty source: nothing matches, so exit 1 and no cache dir.
        self.assertEqual(1, self.provision.main(["--seed-cache-from", src,
                                                 "--umbrella-root", self.um]))
        self.assertFalse(os.path.exists(os.path.join(self.um, "automation")))
        import contextlib
        import io
        with contextlib.redirect_stderr(io.StringIO()):
            with self.assertRaises(SystemExit):
                self.provision.main([])


class KrpcZipLayoutTests(unittest.TestCase):
    """SF4: a kRPC release zip missing a compile DLL or shipping TestingTools.dll
    ABORTS DOWNLOAD (EC-3/GT-5) instead of logging and proceeding to cache it."""

    def _ctx(self):
        import provision
        return provision.ProvisionContext(
            profile_name="t",
            pins={"krpc": {"releaseCompileDlls": ["KRPC.Core.dll", "KRPC.SpaceCenter.dll"],
                           "mustNotContain": ["TestingTools.dll"]}},
            profile={}, umbrella_root=".", dry_run=True, repair=False, parsek_dll_override=None)

    def _zip_bytes(self, names):
        import io
        import zipfile
        buf = io.BytesIO()
        with zipfile.ZipFile(buf, "w") as zf:
            for n in names:
                zf.writestr(n, b"x")
        return buf.getvalue()

    def test_good_layout_passes(self):
        import provision
        ctx = self._ctx()
        data = self._zip_bytes(["GameData/kRPC/KRPC.Core.dll", "GameData/kRPC/KRPC.SpaceCenter.dll"])
        self.assertTrue(provision._assert_krpc_zip_layout(ctx, data))
        self.assertFalse(ctx.aborted)

    def test_missing_compile_dll_aborts(self):
        import provision
        ctx = self._ctx()
        data = self._zip_bytes(["GameData/kRPC/KRPC.Core.dll"])
        self.assertFalse(provision._assert_krpc_zip_layout(ctx, data))
        self.assertTrue(ctx.aborted)
        self.assertIn("EC-3", ctx.abort_reason)

    def test_forbidden_testingtools_aborts(self):
        import provision
        ctx = self._ctx()
        data = self._zip_bytes(["GameData/kRPC/KRPC.Core.dll", "GameData/kRPC/KRPC.SpaceCenter.dll",
                                "GameData/kRPC/TestingTools.dll"])
        self.assertFalse(provision._assert_krpc_zip_layout(ctx, data))
        self.assertTrue(ctx.aborted)
        self.assertIn("EC-3", ctx.abort_reason)


class ZipSlipGuardTests(unittest.TestCase):
    """SF5: gamedata_dest_escapes rejects any extraction dest that, once
    posixpath-normalized, escapes the instance GameData/ root."""

    def test_normal_dests_safe(self):
        self.assertFalse(provlib.gamedata_dest_escapes("GameData/kRPC/KRPC.dll"))
        self.assertFalse(provlib.gamedata_dest_escapes("GameData/MechJeb2/Plugins/MechJeb2.dll"))

    def test_krpc_traversal_escapes(self):
        self.assertTrue(provlib.gamedata_dest_escapes("GameData/kRPC/../../evil"))

    def test_mechjeb_traversal_escapes(self):
        self.assertTrue(provlib.gamedata_dest_escapes("GameData/../../evil"))

    def test_absolute_escapes(self):
        self.assertTrue(provlib.gamedata_dest_escapes("/etc/passwd"))

    def test_outside_gamedata_escapes(self):
        self.assertTrue(provlib.gamedata_dest_escapes("Plugins/x.dll"))


class ZipSlipExtractTests(unittest.TestCase):
    """SF5 orchestrator: _extract_zip_plan aborts (never writes) on a traversal
    entry that escapes the instance GameData."""

    def test_extract_aborts_on_traversal_entry(self):
        import zipfile
        import tempfile
        import provision
        with tempfile.TemporaryDirectory() as um:
            os.makedirs(os.path.join(um, "automation", "test"), exist_ok=True)
            zpath = os.path.join(um, "evil.zip")
            with zipfile.ZipFile(zpath, "w") as zf:
                zf.writestr("../../evil.dll", b"pwned")
            ctx = provision.ProvisionContext(
                profile_name="t", pins={}, profile={"instanceDir": "automation/test"},
                umbrella_root=um, dry_run=False, repair=False, parsek_dll_override=None)
            provision._extract_zip_plan(ctx, "mechjeb2", zpath)
            self.assertTrue(ctx.aborted)
            self.assertIn("EC-3", ctx.abort_reason)
            self.assertFalse(os.path.exists(os.path.join(um, "automation", "evil.dll")))
            self.assertFalse(os.path.exists(os.path.join(um, "evil.dll")))


def _make_junction_or_skip(test, link, target):
    import subprocess
    if os.name != "nt":
        test.skipTest("junctions are Windows-only")
    os.makedirs(target, exist_ok=True)
    res = subprocess.run(["cmd", "/c", "mklink", "/J", link, target],
                         capture_output=True, text=True)
    if res.returncode != 0:
        test.skipTest("could not create junction: %s" % (res.stderr or res.stdout).strip())


class ResolvedAliasRecheckTests(unittest.TestCase):
    """SF6(a): the EC-16 alias guard is re-run on REALPATH-resolved instance
    paths before the marker write, catching a junction that resolves a
    string-clean instanceDir/GameData into the read-only dev install."""

    def _ctx(self, um):
        import provision
        return provision.ProvisionContext(
            profile_name="t", pins={},
            profile={"instanceDir": "automation/test", "baseInstall": "Kerbal Space Program"},
            umbrella_root=um, dry_run=False, repair=False, parsek_dll_override=None)

    def test_junctioned_gamedata_into_dev_install_aborts(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            dev = os.path.join(um, "Kerbal Space Program")
            os.makedirs(os.path.join(dev, "GameData"), exist_ok=True)
            inst = os.path.join(um, "automation", "test")
            os.makedirs(inst, exist_ok=True)
            _make_junction_or_skip(self, os.path.join(inst, "GameData"), dev)
            ctx = self._ctx(um)
            ok = provision._recheck_alias_resolved(ctx)
            self.assertFalse(ok)
            self.assertTrue(ctx.aborted)
            self.assertIn("EC-16", ctx.abort_reason)

    def test_clean_instance_passes(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            os.makedirs(os.path.join(um, "Kerbal Space Program"), exist_ok=True)
            os.makedirs(os.path.join(um, "automation", "test", "GameData"), exist_ok=True)
            ctx = self._ctx(um)
            self.assertTrue(provision._recheck_alias_resolved(ctx))
            self.assertFalse(ctx.aborted)


class ReparsePointSkipTests(unittest.TestCase):
    """SF6(b): copy / hash walks skip reparse-point (junction) subdirs so a
    junction inside a copied tree cannot pull a stock payload in or loop."""

    def test_content_hash_ignores_junctioned_subdir(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            mod = os.path.join(um, "Mod")
            os.makedirs(mod, exist_ok=True)
            with open(os.path.join(mod, "real.dll"), "wb") as fh:
                fh.write(b"real")
            ext = os.path.join(um, "external")
            os.makedirs(ext, exist_ok=True)
            with open(os.path.join(ext, "huge.bin"), "wb") as fh:
                fh.write(b"x" * 1000)
            _make_junction_or_skip(self, os.path.join(mod, "linked"), ext)
            h_with = provision._content_tree_hash(mod)
            os.rmdir(os.path.join(mod, "linked"))  # remove link, not target
            h_without = provision._content_tree_hash(mod)
            self.assertEqual(h_with, h_without,
                             "a junctioned subdir must not contribute to the content hash")

    def test_copy_dir_skips_junctioned_subdir(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            src = os.path.join(um, "src")
            os.makedirs(src, exist_ok=True)
            with open(os.path.join(src, "real.dll"), "wb") as fh:
                fh.write(b"real")
            ext = os.path.join(um, "external")
            os.makedirs(ext, exist_ok=True)
            with open(os.path.join(ext, "huge.bin"), "wb") as fh:
                fh.write(b"x" * 1000)
            _make_junction_or_skip(self, os.path.join(src, "linked"), ext)
            ctx = provision.ProvisionContext(
                profile_name="t", pins={}, profile={}, umbrella_root=um,
                dry_run=False, repair=False, parsek_dll_override=None)
            dst = os.path.join(um, "dst")
            files, _b = provision._copy_dir(ctx, src, dst)
            self.assertEqual(files, 1)
            self.assertTrue(os.path.isfile(os.path.join(dst, "real.dll")))
            self.assertFalse(os.path.exists(os.path.join(dst, "linked")),
                             "a junctioned subdir must not be copied")


class ResolvePinTests(unittest.TestCase):
    """Design: resolve_pin -- guards GT-1 retag/move. A moved tag (tag resolves
    to a commit != recorded) must be rejected."""

    RECORDED = "11f1f1366fa4301049f6eac6640604127a9d763b"

    def test_match(self):
        r = provlib.resolve_pin(self.RECORDED + "\n", self.RECORDED)
        self.assertTrue(r.ok)
        self.assertEqual(r.reason, "match")

    def test_match_case_insensitive_and_trimmed(self):
        r = provlib.resolve_pin("  " + self.RECORDED.upper() + "  ", self.RECORDED)
        self.assertTrue(r.ok)

    def test_mismatch_moved_tag(self):
        # The annotated-tag OBJECT sha (4e9dfbed) is NOT the commit; a caller
        # that forgot to peel with ^{commit} must be reported as a mismatch,
        # never silently accepted.
        r = provlib.resolve_pin("4e9dfbedd21409fb75c19f55f839d68520e752c1", self.RECORDED)
        self.assertFalse(r.ok)
        self.assertEqual(r.reason, "mismatch")

    def test_missing_tag(self):
        r = provlib.resolve_pin("", self.RECORDED)
        self.assertFalse(r.ok)
        self.assertEqual(r.reason, "missing")


class SettingsDeltaTests(unittest.TestCase):
    """Design: apply_settings -- guards EC-15 and non-determinism. Existing keys
    replaced, order/comments preserved, absent keys appended, unrelated keys
    untouched."""

    def test_replace_existing_preserves_order_and_unrelated(self):
        base = [
            "// header comment",
            "FULLSCREEN = True",
            "",
            "FRAMERATE_LIMIT = 120",
            "UI_SCALE = 1.2",
        ]
        out = provlib.apply_settings(base, {"FRAMERATE_LIMIT": "60", "FULLSCREEN": "False"})
        self.assertEqual(out[0], "// header comment")
        self.assertEqual(out[1], "FULLSCREEN = False")
        self.assertEqual(out[2], "")
        self.assertEqual(out[3], "FRAMERATE_LIMIT = 60")
        self.assertEqual(out[4], "UI_SCALE = 1.2")  # unrelated key untouched

    def test_append_missing_key(self):
        base = ["FULLSCREEN = True"]
        out = provlib.apply_settings(base, {"SCREEN_RESOLUTION_WIDTH": "1280"})
        self.assertIn("SCREEN_RESOLUTION_WIDTH = 1280", out)
        self.assertEqual(len(out), 2)

    def test_noop_when_equal_value_still_rewrites_same_text(self):
        base = ["QUALITY_PRESET = 0"]
        out = provlib.apply_settings(base, {"QUALITY_PRESET": "0"})
        self.assertEqual(out, ["QUALITY_PRESET = 0"])

    def test_braces_and_comments_are_not_keys(self):
        self.assertIsNone(provlib.settings_key_of("{"))
        self.assertIsNone(provlib.settings_key_of("}"))
        self.assertIsNone(provlib.settings_key_of("// FRAMERATE_LIMIT = 1"))
        self.assertIsNone(provlib.settings_key_of(""))
        self.assertEqual(provlib.settings_key_of("  FRAMERATE_LIMIT = 60"), "FRAMERATE_LIMIT")

    def test_keys_present_classifies_replaced_vs_appended(self):
        base = ["FULLSCREEN = True", "UI_SCALE = 1.2"]
        present = provlib.keys_present(base, ["FULLSCREEN", "NEW_KEY"])
        self.assertEqual(present, {"FULLSCREEN"})


class KrpcSettingsStampTests(unittest.TestCase):
    """F3 (golden-template semantics, post first-live-B1-run rewrite): the stamp
    returns the COMPLETE golden settings.cfg regardless of input. Partial
    edit-in-place was retired because kRPC's ConfigurationFile fields are
    uninitialized (any omitted key loads as zero/false; maxTimePerUpdate=0
    starves RPC execution while handshakes still succeed) and because kRPC
    rewrites the file at exit anyway. These cells pin the golden shape."""

    def _keys(self, text):
        out = {}
        for line in text.splitlines():
            k = provlib.settings_key_of(line)
            if k is not None:
                out[k] = line.split("=", 1)[1].strip()
        return out

    def test_input_ignored_full_replace(self):
        golden = provlib.stamp_krpc_settings(None)
        partial = "KRPCConfiguration\n{\n\tautoStartServers = False\n}\n"
        for shipped in (None, "", partial, "totally mangled { not a config"):
            self.assertEqual(golden, provlib.stamp_krpc_settings(shipped))

    def test_idempotent(self):
        once = provlib.stamp_krpc_settings(None)
        self.assertEqual(once, provlib.stamp_krpc_settings(once))

    def test_hands_free_keys(self):
        keys = self._keys(provlib.stamp_krpc_settings(None))
        self.assertEqual(keys["autoStartServers"], "True")
        self.assertEqual(keys["autoAcceptConnections"], "True")
        self.assertEqual(keys["confirmRemoveClient"], "False")

    def test_server_window_hidden(self):
        # The window covers the top-left of every census capture; the servers
        # start from autoStartServers alone, so hiding it costs no RPC.
        keys = self._keys(provlib.stamp_krpc_settings(None))
        self.assertEqual(keys["mainWindowVisible"], "False")
        self.assertEqual(keys["infoWindowVisible"], "False")

    def test_every_executor_key_at_healthy_default(self):
        # The load-bearing cells: these four zeroed out in the pre-golden partial
        # file and killed ALL RPC execution (maxTimePerUpdate=0 budget).
        keys = self._keys(provlib.stamp_krpc_settings(None))
        self.assertEqual(keys["maxTimePerUpdate"], "5000")
        self.assertEqual(keys["adaptiveRateControl"], "True")
        self.assertEqual(keys["blockingRecv"], "True")
        self.assertEqual(keys["recvTimeout"], "1000")
        self.assertEqual(keys["pauseServerWithGame"], "False")
        self.assertEqual(keys["logLevel"], "Info")

    def test_server_node_item_wrapped_fixed_id(self):
        out = provlib.stamp_krpc_settings(None)
        lines = [l.strip() for l in out.splitlines()]
        # ConfigurationStorage convention: servers { Item { ... settings { Item {...} } } }
        si = lines.index("servers")
        self.assertEqual(lines[si + 1], "{")
        self.assertEqual(lines[si + 2], "Item")
        self.assertIn("id = %s" % provlib.KRPC_DEFAULT_SERVER_ID, lines)
        self.assertIn("protocol = ProtocolBuffersOverTCP", lines)
        for key, value in (("address", "127.0.0.1"),
                           ("rpc_port", "50000"),
                           ("stream_port", "50001")):
            ki = lines.index("key = %s" % key)
            self.assertEqual(lines[ki + 1], "value = %s" % value)
        self.assertEqual(out.count("name = Default Server"), 1)

    def test_lf_terminated_single_node(self):
        out = provlib.stamp_krpc_settings(None)
        self.assertTrue(out.startswith("KRPCConfiguration\n{"))
        self.assertTrue(out.endswith("}\n"))
        self.assertNotIn("\r", out)
        self.assertEqual(out.count("KRPCConfiguration"), 1)


class KrpcSettingsStampShellTests(unittest.TestCase):
    """F3 shell wiring: _stamp_krpc_settings edits the on-disk kRPC settings.cfg,
    records krpcSettingsSha256 over the LF-written bytes, and VERIFY re-hashes it
    (drift on a later manual edit), mirroring settingsFinalSha256."""

    def _ctx(self, um):
        import provision
        return provision.ProvisionContext(
            profile_name="t", pins={}, profile={"instanceDir": "automation/test"},
            umbrella_root=um, dry_run=False, repair=False, parsek_dll_override=None)

    def test_stamp_writes_lf_and_records_matching_sha(self):
        import hashlib
        import tempfile
        import provision
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            path = provision._krpc_settings_path(ctx)
            os.makedirs(os.path.dirname(path))
            # Shipped default (CRLF) with the three hands-blocking values.
            with open(path, "wb") as fh:
                fh.write(b"KRPCConfiguration\r\n{\r\n\tautoStartServers = False\r\n"
                         b"\tautoAcceptConnections = False\r\n\tconfirmRemoveClient = True\r\n}\r\n")
            provision._stamp_krpc_settings(ctx)
            with open(path, "rb") as fh:
                raw = fh.read()
            self.assertNotIn(b"\r\n", raw, "stamped kRPC settings.cfg must be LF-only")
            text = raw.decode("utf-8")
            self.assertIn("autoStartServers = True", text)
            self.assertIn("autoAcceptConnections = True", text)
            self.assertIn("confirmRemoveClient = False", text)
            self.assertEqual(hashlib.sha256(raw).hexdigest(), ctx.krpc_settings_sha)

    def test_stamp_synths_when_zip_shipped_no_settings(self):
        import tempfile
        import provision
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            provision._stamp_krpc_settings(ctx)  # no file present -> synth
            path = provision._krpc_settings_path(ctx)
            self.assertTrue(os.path.isfile(path))
            with open(path, "r", encoding="utf-8") as fh:
                text = fh.read()
            self.assertIn("autoStartServers = True", text)
            self.assertTrue(ctx.krpc_settings_sha)

    def test_verify_drifts_on_later_manual_krpc_settings_edit(self):
        import tempfile
        import provision
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            provision._stamp_krpc_settings(ctx)
            manifest = {"components": {}, "junctionTargets": {}, "devSourcedMods": {},
                        "krpcSettingsSha256": ctx.krpc_settings_sha}
            self.assertTrue(provision.phase_verify(ctx, manifest))
            self.assertEqual(getattr(ctx, "verify_drift", []), [])
            # A manual kRPC settings change AFTER provisioning must drift.
            with open(provision._krpc_settings_path(ctx), "a", encoding="utf-8") as fh:
                fh.write("\tmanualEdit = True\n")
            self.assertFalse(provision.phase_verify(ctx, manifest))
            self.assertTrue(any(d.field == "krpcSettingsSha256" for d in ctx.verify_drift))


class ManifestDiffTests(unittest.TestCase):
    """Design: compare_manifest -- guards EC-3/EC-5 silent admission of a
    drifted instance. A changed hash, changed tag/commit, missing component, or
    changed settings delta MUST be reported."""

    def _manifest(self):
        return {
            "profile": "stock-minimal",
            "kspVersion": "1.12.5",
            "components": {
                "krpc": {"tag": "v0.5.4", "commit": "11f1f13"},
                "parsek": {"dllSha256": "aaaa", "signatureStrings": {"ParsekFlight": 3}},
            },
            "settingsDeltasApplied": {"FRAMERATE_LIMIT": "60"},
            "devSourcedMods": {"000_Harmony": "treehash1"},
            # non-admission fields must be ignored:
            "generatedUtc": "2026-07-11T00:00:00Z",
        }

    def test_identical_is_empty(self):
        m = self._manifest()
        self.assertEqual(provlib.compare_manifest(m, dict(m)), [])

    def test_ignores_nonadmission_fields(self):
        a = self._manifest()
        b = self._manifest()
        b["generatedUtc"] = "different-timestamp"
        self.assertEqual(provlib.compare_manifest(a, b), [])

    def test_hash_drift_reported(self):
        a = self._manifest()
        b = self._manifest()
        b["components"]["parsek"]["dllSha256"] = "bbbb"
        diffs = provlib.compare_manifest(a, b)
        self.assertTrue(any(d.field == "components.parsek.dllSha256" and d.kind == "changed" for d in diffs))

    def test_pin_bump_reported(self):
        a = self._manifest()
        b = self._manifest()
        b["components"]["krpc"]["tag"] = "v0.5.5"
        diffs = provlib.compare_manifest(a, b)
        self.assertTrue(any(d.field == "components.krpc.tag" and d.kind == "changed" for d in diffs))

    def test_missing_component_reported(self):
        a = self._manifest()
        b = self._manifest()
        del b["components"]["krpc"]
        diffs = provlib.compare_manifest(a, b)
        self.assertTrue(any(d.field.startswith("components.krpc") and d.kind == "missing" for d in diffs))

    def test_added_component_reported(self):
        a = self._manifest()
        b = self._manifest()
        b["components"]["extra"] = {"tag": "x"}
        diffs = provlib.compare_manifest(a, b)
        self.assertTrue(any(d.field.startswith("components.extra") and d.kind == "added" for d in diffs))

    def test_settings_delta_change_reported(self):
        a = self._manifest()
        b = self._manifest()
        b["settingsDeltasApplied"]["FRAMERATE_LIMIT"] = "120"
        diffs = provlib.compare_manifest(a, b)
        self.assertTrue(any(d.field == "settingsDeltasApplied.FRAMERATE_LIMIT" and d.kind == "changed" for d in diffs))

    def test_signature_count_change_reported(self):
        a = self._manifest()
        b = self._manifest()
        b["components"]["parsek"]["signatureStrings"]["ParsekFlight"] = 1
        diffs = provlib.compare_manifest(a, b)
        self.assertTrue(any("signatureStrings.ParsekFlight" in d.field for d in diffs))


class TestingToolsSourceTests(unittest.TestCase):
    """Design: BUILD-TT source set EXCLUDES AutoLoadGame (S-4). The 2-file shim
    keeps only OrbitTools.cs + TestingTools.cs and asserts the auto-loader is
    dropped so it cannot race the seam's LoadGame boot."""

    ALL_FIVE = ["AutoLoadGame.cs", "AutoSwitchVessel.cs", "OrbitTools.cs",
                "TestingTools.cs", "TestingTools.csproj"]

    def test_selects_only_two_and_excludes_autoloader(self):
        sel = provlib.select_testingtools_sources(self.ALL_FIVE)
        self.assertTrue(sel.ok)
        self.assertEqual(sorted(sel.included), ["OrbitTools.cs", "TestingTools.cs"])
        self.assertNotIn("AutoLoadGame.cs", sel.included)
        self.assertNotIn("AutoSwitchVessel.cs", sel.included)
        self.assertTrue(sel.autoloader_excluded)

    def test_drops_the_two_racing_sources(self):
        sel = provlib.select_testingtools_sources(self.ALL_FIVE)
        self.assertEqual(sorted(sel.dropped), ["AutoLoadGame.cs", "AutoSwitchVessel.cs"])

    def test_missing_shim_source_fails(self):
        sel = provlib.select_testingtools_sources(["OrbitTools.cs"])  # no TestingTools.cs
        self.assertFalse(sel.ok)
        self.assertIn("missing-shim-source", sel.reason)

    def test_capability_table_matches_design(self):
        self.assertEqual(
            provlib.TESTINGTOOLS_CAPABILITIES,
            ("LoadSave", "RemoveOtherVessels", "SetCircularOrbit", "SetOrbit",
             "ClearRotation", "ApplyRotation"),
        )
        self.assertEqual(provlib.MISSING_VS_MASTER, ("autoLoadFlags", "Quit", "SetLanded"))


class GitSourceResolutionTests(unittest.TestCase):
    """Module boundary: BUILD-TT + PIN read the git-pinned source from a
    module-owned clone under .cache/<comp>-src (never the umbrella mods/ clone),
    so harness/ is submodule-ready. provlib.resolve_git_source is the pure
    picker; cases = cached-and-has-commit / cached-stale / absent / override."""

    CACHE = "/harness/.cache/krpc-src"
    COMMIT = "11f1f1366fa4301049f6eac6640604127a9d763b"

    def test_cached_and_has_commit_reuses_no_fetch(self):
        d = provlib.resolve_git_source(
            self.CACHE, self.COMMIT, cache_has_git=True, cache_has_commit=True)
        self.assertEqual(d.action, "reuse-cache")
        self.assertEqual(d.reason, "cached-and-has-commit")
        self.assertEqual(d.source_dir, self.CACHE)
        self.assertFalse(d.fetch)

    def test_cached_stale_refetches(self):
        d = provlib.resolve_git_source(
            self.CACHE, self.COMMIT, cache_has_git=True, cache_has_commit=False)
        self.assertEqual(d.action, "refetch-cache")
        self.assertEqual(d.reason, "cached-stale")
        self.assertEqual(d.source_dir, self.CACHE)
        self.assertTrue(d.fetch)

    def test_absent_clones(self):
        d = provlib.resolve_git_source(
            self.CACHE, self.COMMIT, cache_has_git=False, cache_has_commit=False)
        self.assertEqual(d.action, "clone")
        self.assertEqual(d.reason, "absent")
        self.assertEqual(d.source_dir, self.CACHE)
        self.assertTrue(d.fetch)

    # ----- cached-wrong-origin (fork re-pin; KRPC.MechJeb genhis -> darchambault,
    # 2026-07-20). A stale-origin cache refetches EVEN when the commit is present:
    # PIN peel-verifies the TAG, which only the pinned remote carries. -----

    def test_wrong_origin_refetches_even_with_commit_present(self):
        d = provlib.resolve_git_source(
            self.CACHE, self.COMMIT, cache_has_git=True, cache_has_commit=True,
            cache_origin_matches=False)
        self.assertEqual(d.action, "refetch-cache")
        self.assertEqual(d.reason, "cached-wrong-origin")
        self.assertTrue(d.fetch)

    def test_wrong_origin_refetches_without_commit(self):
        d = provlib.resolve_git_source(
            self.CACHE, self.COMMIT, cache_has_git=True, cache_has_commit=False,
            cache_origin_matches=False)
        self.assertEqual(d.action, "refetch-cache")
        self.assertEqual(d.reason, "cached-wrong-origin")

    def test_wrong_origin_irrelevant_without_cache(self):
        # No cache clone at all: absent wins regardless of the origin flag.
        d = provlib.resolve_git_source(
            self.CACHE, self.COMMIT, cache_has_git=False, cache_has_commit=False,
            cache_origin_matches=False)
        self.assertEqual(d.action, "clone")
        self.assertEqual(d.reason, "absent")

    def test_override_wins_over_wrong_origin(self):
        d = provlib.resolve_git_source(
            self.CACHE, self.COMMIT, override_path="/dev/mods/krpc",
            override_present=True, cache_has_git=True, cache_has_commit=True,
            cache_origin_matches=False)
        self.assertEqual(d.action, "use-override")

    def test_override_present_wins_over_cache(self):
        # An explicit --krpc-src clone beats the cache even when the cache is good.
        d = provlib.resolve_git_source(
            self.CACHE, self.COMMIT, override_path="/dev/mods/krpc",
            override_present=True, cache_has_git=True, cache_has_commit=True)
        self.assertEqual(d.action, "use-override")
        self.assertEqual(d.reason, "override-present")
        self.assertEqual(d.source_dir, "/dev/mods/krpc")
        self.assertFalse(d.fetch)

    def test_override_missing_is_flagged(self):
        # Override given but not a git clone: the shell aborts on override-missing.
        d = provlib.resolve_git_source(
            self.CACHE, self.COMMIT, override_path="/nope",
            override_present=False)
        self.assertEqual(d.action, "use-override")
        self.assertEqual(d.reason, "override-missing")
        self.assertEqual(d.source_dir, "/nope")

    def test_cache_dirname_table(self):
        self.assertEqual(provlib.GIT_SOURCE_CACHE_DIRNAME["krpc"], "krpc-src")
        self.assertEqual(provlib.GIT_SOURCE_CACHE_DIRNAME["krpc_mechjeb"], "krpc_mechjeb-src")


class EnsureGitSourceShellTests(unittest.TestCase):
    """Shell wiring for _ensure_git_source (no network / no writes): a dry-run
    with no cache clone emits the source-resolution plan line + leaves the source
    unmaterialized; an override that is not a git clone aborts EC-4."""

    def _ctx(self, dry_run, override=None):
        import provision
        pins = {"krpc": {"commit": "abc123", "sourceRepo": "https://example/krpc"}}
        return provision.ProvisionContext(
            profile_name="t", pins=pins, profile={}, umbrella_root="/um",
            dry_run=dry_run, repair=False, parsek_dll_override=None,
            krpc_src_override=override)

    def test_dry_run_absent_is_unmaterialized_and_logs_plan(self):
        import provision, tempfile
        with tempfile.TemporaryDirectory() as tmp:
            saved = provision.CACHE_DIR
            provision.CACHE_DIR = os.path.join(tmp, ".cache")  # never created here
            try:
                ctx = self._ctx(dry_run=True)
                src = provision._ensure_git_source(ctx, "krpc")
            finally:
                provision.CACHE_DIR = saved
        self.assertIsNone(src)
        self.assertFalse(ctx.aborted)
        self.assertTrue(any("source-resolution action=clone reason=absent" in l
                            for l in ctx.log_lines))

    def test_memoized_second_call_does_not_relog(self):
        import provision, tempfile
        with tempfile.TemporaryDirectory() as tmp:
            saved = provision.CACHE_DIR
            provision.CACHE_DIR = os.path.join(tmp, ".cache")
            try:
                ctx = self._ctx(dry_run=True)
                provision._ensure_git_source(ctx, "krpc")
                n_after_first = sum("source-resolution" in l for l in ctx.log_lines)
                provision._ensure_git_source(ctx, "krpc")
                n_after_second = sum("source-resolution" in l for l in ctx.log_lines)
            finally:
                provision.CACHE_DIR = saved
        self.assertEqual(n_after_first, 1)
        self.assertEqual(n_after_second, 1)

    def test_live_warm_cache_reuses_without_network(self):
        # Live path, warm cache (pinned commit present, origin matches):
        # _ensure_git_source must return the cache clone WITHOUT invoking the
        # clone/fetch primitives -- the offline guarantee decision.fetch=False
        # promises. Regression: reuse-cache used to fall into the refetch else
        # and hit the network on every live provision.
        import provision, tempfile, subprocess, shutil
        if shutil.which("git") is None:
            self.skipTest("git not on PATH")
        # ignore_cleanup_errors: git object files are read-only on Windows.
        with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as tmp:
            saved_cache = provision.CACHE_DIR
            saved_clone = provision._shallow_clone_source
            saved_fetch = provision._fetch_source_commit
            try:
                provision.CACHE_DIR = os.path.join(tmp, ".cache")
                cache_dir = os.path.join(provision.CACHE_DIR, "krpc-src")
                os.makedirs(cache_dir)

                # Isolate the fixture from the developer's global/system git
                # config (commit.gpgsign, core.hooksPath, init.templateDir
                # would all red the cell on an environment quirk).
                empty_cfg = os.path.join(tmp, "gitconfig-empty")
                open(empty_cfg, "w").close()
                git_env = {**os.environ,
                           "GIT_CONFIG_GLOBAL": empty_cfg,
                           "GIT_CONFIG_SYSTEM": empty_cfg,
                           "GIT_CONFIG_NOSYSTEM": "1"}

                def git(*args):
                    res = subprocess.run(["git", "-C", cache_dir] + list(args),
                                         capture_output=True, text=True,
                                         env=git_env)
                    self.assertEqual(res.returncode, 0, res.stderr)
                    return (res.stdout or "").strip()

                git("init", "-q")
                git("-c", "user.name=t", "-c", "user.email=t@t",
                    "commit", "--allow-empty", "-q", "-m", "pin")
                commit = git("rev-parse", "HEAD")
                git("remote", "add", "origin", "https://example/krpc")

                def _no_network(*a, **k):
                    raise AssertionError("network primitive invoked on warm-cache reuse")

                provision._shallow_clone_source = _no_network
                provision._fetch_source_commit = _no_network
                ctx = provision.ProvisionContext(
                    profile_name="t",
                    pins={"krpc": {"commit": commit,
                                   "sourceRepo": "https://example/krpc"}},
                    profile={}, umbrella_root="/um", dry_run=False, repair=False,
                    parsek_dll_override=None, krpc_src_override=None)
                src = provision._ensure_git_source(ctx, "krpc")
            finally:
                provision.CACHE_DIR = saved_cache
                provision._shallow_clone_source = saved_clone
                provision._fetch_source_commit = saved_fetch
        self.assertEqual(src, cache_dir)
        self.assertFalse(ctx.aborted)
        self.assertTrue(any("action=reuse-cache reason=cached-and-has-commit" in l
                            for l in ctx.log_lines))

    def test_override_not_a_clone_aborts(self):
        import provision, tempfile
        with tempfile.TemporaryDirectory() as tmp:
            saved = provision.CACHE_DIR
            provision.CACHE_DIR = os.path.join(tmp, ".cache")
            try:
                # override path exists but has no .git -> override-missing -> abort
                ctx = self._ctx(dry_run=False, override=tmp)
                src = provision._ensure_git_source(ctx, "krpc", override=tmp)
            finally:
                provision.CACHE_DIR = saved
        self.assertIsNone(src)
        self.assertTrue(ctx.aborted)
        self.assertIn("EC-4", ctx.abort_reason)


class JunctionTests(unittest.TestCase):
    """Design: verify_junctions -- guards EC-8. A dangling junction target must
    not be reported OK. Plus junction-vs-copy classification (design CLONE)."""

    def test_dangling_junction_reported(self):
        # The SquadExpansion LINK does not resolve (realpath returns None).
        manifest = {"junctionTargets": {
            "GameData/Squad": "/dev/Squad",
            "GameData/SquadExpansion": "/dev/SquadExpansion",
        }}
        resolved = {"GameData/Squad": "/dev/Squad"}
        dangling = provlib.verify_junctions(manifest, lambda link: resolved.get(link))
        self.assertEqual(dangling, ["GameData/SquadExpansion"])

    def test_all_resolve_is_empty(self):
        manifest = {"junctionTargets": {"GameData/Squad": "/dev/Squad"}}
        self.assertEqual(provlib.verify_junctions(manifest, lambda link: "/dev/Squad"), [])

    def test_repointed_junction_reported(self):
        # The LINK exists but its realpath points somewhere other than the
        # recorded target: must fail even though a target may still exist.
        manifest = {"junctionTargets": {"GameData/Squad": "/dev/Squad"}}
        dangling = provlib.verify_junctions(manifest, lambda link: "/other/Squad")
        self.assertEqual(dangling, ["GameData/Squad"])

    def test_classify_stock_vs_devsourced_vs_stack(self):
        dev = ["000_Harmony", "CommunityTechTree"]
        self.assertEqual(provlib.classify_gamedata_entry("Squad", dev), "junction-stock")
        self.assertEqual(provlib.classify_gamedata_entry("SquadExpansion", dev), "junction-stock")
        self.assertEqual(provlib.classify_gamedata_entry("000_Harmony", dev), "copy-devsourced")
        self.assertEqual(provlib.classify_gamedata_entry("kRPC", dev), "stack-install")
        self.assertEqual(provlib.classify_gamedata_entry("Parsek", dev), "stack-install")
        self.assertEqual(provlib.classify_gamedata_entry("MysteryMod", dev), "unknown")


class Utf16Tests(unittest.TestCase):
    """Design: count_utf16 -- guards the DLL-identity check and EC-9/EC-11. A
    present signature must count > 0; an absent one must count 0."""

    def test_present_signature_counts(self):
        buf = "xx".encode("utf-16-le") + "ParsekFlight".encode("utf-16-le") \
            + "yy".encode("utf-16-le") + "ParsekFlight".encode("utf-16-le")
        self.assertEqual(provlib.count_utf16(buf, "ParsekFlight"), 2)

    def test_absent_signature_zero(self):
        buf = "nothing here".encode("utf-16-le")
        self.assertEqual(provlib.count_utf16(buf, "MissingLabel"), 0)

    def test_ascii_bytes_do_not_match_utf16(self):
        # An ASCII-encoded copy must NOT satisfy the UTF-16-LE grep.
        buf = "ParsekFlight".encode("ascii")
        self.assertEqual(provlib.count_utf16(buf, "ParsekFlight"), 0)

    def test_check_signatures_flags_wrong_count(self):
        buf = "ParsekFlight".encode("utf-16-le")
        res = provlib.check_signatures(buf, {"ParsekFlight": 1, "Absent": 0, "Wrong": 2})
        self.assertTrue(res["ParsekFlight"][2])
        self.assertTrue(res["Absent"][2])
        self.assertFalse(res["Wrong"][2])


class DiskAndPathGuardTests(unittest.TestCase):
    """Design: estimate_instance_bytes / is_path_too_long -- guards EC-6/EC-7."""

    def test_estimate_sums_copied_surface_only(self):
        profile = {"devSourcedMods": ["A", "B"], "stackComponents": ["krpc", "parsek"]}
        sizes = {"A": 100, "B": 200, "krpc": 50, "parsek": 10}
        est = provlib.estimate_instance_bytes(profile, sizes, base_copy_bytes=1000)
        self.assertEqual(est, 1000 + 100 + 200 + 50 + 10)

    def test_over_budget_flagged(self):
        self.assertTrue(provlib.is_over_budget(900, 1000, safety_margin_bytes=200))
        self.assertFalse(provlib.is_over_budget(700, 1000, safety_margin_bytes=200))

    def test_path_too_long_flagged(self):
        self.assertTrue(provlib.is_path_too_long("C:/" + "a" * 300))
        self.assertFalse(provlib.is_path_too_long("C:/short/path"))

    def test_extended_length_prefix_exempt(self):
        self.assertFalse(provlib.is_path_too_long("\\\\?\\C:/" + "a" * 300))


class InstanceDirAliasTests(unittest.TestCase):
    """Design EC-16 / reviewer 4: an instance dir that equals, nests inside, or
    contains the read-only dev install (or is not under automation/) must be
    rejected before any destructive live primitive runs."""

    DEV = "C:/Code/Parsek/Kerbal Space Program"
    GOOD = "C:/Code/Parsek/automation/stock-minimal"

    def test_good_instance_dir(self):
        d = provlib.check_instance_dir_alias(self.GOOD, self.DEV, "automation/stock-minimal")
        self.assertTrue(d.ok)
        self.assertEqual(d.reason, "ok")

    def test_equal_rejected(self):
        d = provlib.check_instance_dir_alias(self.DEV, self.DEV, "automation/x")
        self.assertFalse(d.ok)
        self.assertEqual(d.reason, "equals-dev-install")

    def test_equal_rejected_case_and_sep_insensitive(self):
        d = provlib.check_instance_dir_alias(
            "c:\\code\\parsek\\kerbal space program", self.DEV, "automation/x")
        self.assertFalse(d.ok)
        self.assertEqual(d.reason, "equals-dev-install")

    def test_nested_in_dev_install_rejected(self):
        d = provlib.check_instance_dir_alias(
            self.DEV + "/GameData/instance", self.DEV, "automation/x")
        self.assertFalse(d.ok)
        self.assertEqual(d.reason, "nested-in-dev-install")

    def test_dev_install_nested_in_instance_rejected(self):
        parent = "C:/Code/Parsek"
        d = provlib.check_instance_dir_alias(parent, self.DEV, "automation/x")
        self.assertFalse(d.ok)
        self.assertEqual(d.reason, "dev-install-nested-in-instance")

    def test_not_under_automation_rejected(self):
        d = provlib.check_instance_dir_alias(
            "C:/Code/Parsek/instances/x", self.DEV, "instances/x")
        self.assertFalse(d.ok)
        self.assertEqual(d.reason, "not-under-automation")

    def test_prefix_sibling_is_not_nested(self):
        # "automation" must not be treated as nested under "auto".
        self.assertFalse(provlib.is_path_within("C:/x/automation", "C:/x/auto"))
        self.assertTrue(provlib.is_path_within("C:/x/auto/child", "C:/x/auto"))


class SettingsHashRoundTripTests(unittest.TestCase):
    """Guards BLOCKER 2: settingsFinalSha256 must equal the hash of the bytes
    actually written. Writing with newline='\\n' and recording the re-read hash
    means a live VERIFY re-hash can never spuriously exit 3 DRIFT (the old code
    hashed '\\n' text but wrote CRLF on Windows)."""

    def test_written_settings_hash_matches_recorded_and_uses_lf(self):
        import hashlib
        import tempfile
        import provision
        with tempfile.TemporaryDirectory() as umbrella:
            dev = os.path.join(umbrella, "Kerbal Space Program")
            os.makedirs(dev)
            # Dev file deliberately CRLF: proves the platform-translation trap.
            with open(os.path.join(dev, "settings.cfg"), "wb") as fh:
                fh.write(b"FRAMERATE_LIMIT = 120\r\nUI_SCALE = 1.2\r\n")
            profile = {"baseInstall": "Kerbal Space Program",
                       "instanceDir": "automation/x",
                       "settings": {"FRAMERATE_LIMIT": "60", "NEW_KEY": "1"}}
            ctx = provision.ProvisionContext(
                profile_name="x", pins={}, profile=profile,
                umbrella_root=umbrella, dry_run=False, repair=False,
                parsek_dll_override=None)
            provision.phase_settings(ctx)
            written = os.path.join(ctx.instance_dir, "settings.cfg")
            with open(written, "rb") as fh:
                raw = fh.read()
            self.assertNotIn(b"\r\n", raw, "instance settings.cfg must be LF-only")
            on_disk = hashlib.sha256(raw).hexdigest()
            self.assertEqual(on_disk, ctx.settings_final_sha,
                             "recorded settingsFinalSha256 must equal the on-disk byte hash")


class ScreenRestoreMarkerProvisionTests(unittest.TestCase):
    """SETTINGS rewrites the instance settings.cfg, so a harness screen restore
    marker left by a killed run describes a file that no longer exists: keeping it
    would make the next run restore stale values over the profile's. SETTINGS
    deletes it, which also makes re-provisioning the way to drop a leaked one."""

    def _ctx(self, umbrella, dry_run=False):
        import provision
        dev = os.path.join(umbrella, "Kerbal Space Program")
        os.makedirs(dev, exist_ok=True)
        with open(os.path.join(dev, "settings.cfg"), "wb") as fh:
            fh.write(b"SCREEN_RESOLUTION_WIDTH = 1280\r\nSCREEN_RESOLUTION_HEIGHT = 720\r\n")
        profile = {"baseInstall": "Kerbal Space Program", "instanceDir": "automation/x",
                   "settings": {"SCREEN_RESOLUTION_WIDTH": "1280"}}
        return provision.ProvisionContext(
            profile_name="x", pins={}, profile=profile, umbrella_root=umbrella,
            dry_run=dry_run, repair=False, parsek_dll_override=None)

    def _plant_marker(self, ctx):
        os.makedirs(ctx.instance_dir, exist_ok=True)
        marker = os.path.join(ctx.instance_dir, provlib.KSP_SCREEN_RESTORE_MARKER)
        with open(marker, "w", encoding="utf-8") as fh:
            fh.write("SCREEN_RESOLUTION_WIDTH = 1024\n")
        return marker

    def test_settings_deletes_a_leftover_marker(self):
        import tempfile
        import provision
        with tempfile.TemporaryDirectory() as umbrella:
            ctx = self._ctx(umbrella)
            marker = self._plant_marker(ctx)
            provision.phase_settings(ctx)
            self.assertTrue(os.path.isfile(os.path.join(ctx.instance_dir, "settings.cfg")))
            self.assertFalse(os.path.exists(marker))

    def test_a_dry_run_leaves_the_marker(self):
        import tempfile
        import provision
        with tempfile.TemporaryDirectory() as umbrella:
            ctx = self._ctx(umbrella, dry_run=True)
            marker = self._plant_marker(ctx)
            provision.phase_settings(ctx)
            self.assertTrue(os.path.exists(marker))

    def test_the_harness_reads_the_same_marker_name(self):
        import sys
        sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(
            os.path.abspath(__file__))), "lib"))
        import hlib
        self.assertEqual(provlib.KSP_SCREEN_RESTORE_MARKER, hlib.KSP_SCREEN_RESTORE_MARKER)
        self.assertEqual(provlib.KSP_GAMEPLAY_RESTORE_MARKER, hlib.KSP_GAMEPLAY_RESTORE_MARKER)

    def test_settings_deletes_a_leftover_gameplay_marker(self):
        import tempfile
        import provision
        with tempfile.TemporaryDirectory() as umbrella:
            ctx = self._ctx(umbrella)
            os.makedirs(ctx.instance_dir, exist_ok=True)
            marker = os.path.join(ctx.instance_dir, provlib.KSP_GAMEPLAY_RESTORE_MARKER)
            with open(marker, "w", encoding="utf-8") as fh:
                fh.write("MAX_VESSELS_BUDGET = 250\n")
            provision.phase_settings(ctx)
            self.assertFalse(os.path.exists(marker))


class LockTests(unittest.TestCase):
    """Design: acquire_lock -- guards EC-10. A live lock must not be stolen; a
    stale (dead-pid) lock must be reclaimed."""

    def test_no_lock_acquires(self):
        d = provlib.acquire_lock(None, pid=42, now=1.0, is_alive_fn=lambda p: True)
        self.assertTrue(d.acquired)
        self.assertEqual(d.reason, "acquired-free")

    def test_live_other_pid_refused(self):
        lock = {"pid": 99, "timestamp": 1.0}
        d = provlib.acquire_lock(lock, pid=42, now=2.0, is_alive_fn=lambda p: True)
        self.assertFalse(d.acquired)
        self.assertEqual(d.reason, "refused-live")
        self.assertEqual(d.holder_pid, 99)

    def test_dead_pid_reclaimed(self):
        lock = {"pid": 99, "timestamp": 1.0}
        d = provlib.acquire_lock(lock, pid=42, now=2.0, is_alive_fn=lambda p: False)
        self.assertTrue(d.acquired)
        self.assertEqual(d.reason, "reclaimed-stale")

    def test_same_pid_reentrant(self):
        lock = {"pid": 42, "timestamp": 1.0}
        d = provlib.acquire_lock(lock, pid=42, now=2.0, is_alive_fn=lambda p: True)
        self.assertTrue(d.acquired)

    def test_malformed_holder_reclaimed_not_crash(self):
        # A lockfile carrying an unparseable pid (None / non-integer) is stale,
        # reclaimed, never a crash. (An entirely empty {} is a no-lock, handled
        # by test_no_lock_acquires.)
        for bad in ({"pid": "notapid"}, {"pid": None}):
            d = provlib.acquire_lock(bad, pid=42, now=1.0, is_alive_fn=lambda p: True)
            self.assertTrue(d.acquired, bad)
            self.assertEqual(d.reason, "reclaimed-stale")


class LockLeaseTests(unittest.TestCase):
    """Leak L4: pid-liveness alone has no escape from a RECYCLED pid. Windows
    reuses pids, so a hard-killed holder whose number lands on any long-lived
    process would refuse every future run forever. The lease is the backstop; a
    live selection heartbeats its timestamp so expiry can never fire on it."""

    ALIVE = staticmethod(lambda p: True)

    def test_live_holder_within_lease_still_refused(self):
        d = provlib.acquire_lock({"pid": 99, "timestamp": 1000.0}, pid=42,
                                 now=1000.0 + 60, is_alive_fn=self.ALIVE,
                                 lease_seconds=3600.0)
        self.assertFalse(d.acquired)
        self.assertEqual(d.reason, "refused-live")

    def test_live_holder_past_lease_reclaimed(self):
        d = provlib.acquire_lock({"pid": 99, "timestamp": 1000.0}, pid=42,
                                 now=1000.0 + 3601, is_alive_fn=self.ALIVE,
                                 lease_seconds=3600.0)
        self.assertTrue(d.acquired)
        self.assertEqual(d.reason, "reclaimed-stale")
        self.assertEqual(d.holder_pid, 99)

    def test_no_lease_preserves_original_pid_only_contract(self):
        # lease_seconds=None is the pre-existing behavior: an ancient timestamp
        # on a live pid is still a refusal.
        d = provlib.acquire_lock({"pid": 99, "timestamp": 0.0}, pid=42,
                                 now=10 ** 9, is_alive_fn=self.ALIVE)
        self.assertFalse(d.acquired)

    def test_dead_holder_reclaimed_regardless_of_lease(self):
        d = provlib.acquire_lock({"pid": 99, "timestamp": 1000.0}, pid=42,
                                 now=1000.0 + 1, is_alive_fn=lambda p: False,
                                 lease_seconds=3600.0)
        self.assertTrue(d.acquired)
        self.assertEqual(d.reason, "reclaimed-stale")

    def test_reentrant_holder_never_expires(self):
        # Our OWN lock is re-entrant even if we somehow blew past the lease.
        d = provlib.acquire_lock({"pid": 42, "timestamp": 0.0}, pid=42,
                                 now=10 ** 9, is_alive_fn=self.ALIVE,
                                 lease_seconds=1.0)
        self.assertTrue(d.acquired)
        self.assertEqual(d.reason, "acquired-free")

    def test_untrustworthy_timestamp_is_expired(self):
        # Missing / non-numeric / NaN: we cannot prove the holder is live, and a
        # lockfile we cannot trust must not wedge every future run (same
        # philosophy as the malformed-PID branch).
        for bad in ({"pid": 99}, {"pid": 99, "timestamp": "soon"},
                    {"pid": 99, "timestamp": None},
                    {"pid": 99, "timestamp": float("nan")}):
            d = provlib.acquire_lock(bad, pid=42, now=1000.0,
                                     is_alive_fn=self.ALIVE, lease_seconds=3600.0)
            self.assertTrue(d.acquired, bad)
            self.assertEqual(d.reason, "reclaimed-stale", bad)

    def test_future_timestamp_is_not_expired(self):
        # Clock skew must not hand a live holder's lock away.
        self.assertFalse(provlib.lock_lease_expired(
            {"pid": 99, "timestamp": 10 ** 9}, now=1000.0, lease_seconds=1.0))

    def test_lease_boundary_is_strict(self):
        exactly = {"pid": 99, "timestamp": 0.0}
        self.assertFalse(provlib.lock_lease_expired(exactly, now=3600.0, lease_seconds=3600.0))
        self.assertTrue(provlib.lock_lease_expired(exactly, now=3600.1, lease_seconds=3600.0))


class LockOwnershipTests(unittest.TestCase):
    """Leak L2: release must re-read and confirm ownership, never delete blind."""

    def test_own_lock_releasable(self):
        self.assertTrue(provlib.should_release({"pid": 42}, 42))

    def test_foreign_lock_not_releasable(self):
        self.assertFalse(provlib.should_release({"pid": 43}, 42))

    def test_absent_or_malformed_lock_not_releasable(self):
        for bad in (None, {}, {"pid": None}, {"pid": "x"}):
            self.assertFalse(provlib.should_release(bad, 42), bad)

    def test_string_pid_compares_numerically(self):
        # A hand-edited lockfile carrying "42" is still ours.
        self.assertTrue(provlib.should_release({"pid": "42"}, 42))


class MachineLockPathTests(unittest.TestCase):
    """The machine lock is keyed on the machine, not the instance dir: it is the
    one PC-owner token (GPU, desktop, Unity registry prefs, DEPLOY). Parallel
    flights run under ONE holder with per-slot locks (test_provision_slots)."""

    def test_relpath_is_umbrella_scoped_not_instance_scoped(self):
        self.assertEqual(provlib.MACHINE_LOCK_RELPATH, ("automation", ".ksp-machine.lock"))
        # Must NOT sit inside automation/<profile>/, which would be per-profile
        # by construction -- the exact bug this replaces.
        self.assertNotIn("stock-minimal", provlib.MACHINE_LOCK_RELPATH)
        self.assertNotIn("GameData", provlib.MACHINE_LOCK_RELPATH)

    def test_provisioner_resolves_the_shared_path_from_the_umbrella_root(self):
        # The provisioner must key off umbrella_root, NOT ctx.parsek_gamedata
        # (which is per-instance), and must resolve it through the SAME helper
        # run.py uses. run.py's half is pinned by MachineLockPathAgreementTests
        # in lib/test_run_smoke.py.
        import machinelock
        import provision
        source = inspect.getsource(provision.phase_preflight)
        self.assertIn("machinelock.lock_path_for(ctx.umbrella_root)", source)
        # The old per-instance path must no longer be CONSTRUCTED (a mention in
        # the rationale comment is fine, hence matching the join, not the name).
        self.assertNotIn('ctx.parsek_gamedata, ".provision.lock"', source)
        # And the helper must resolve exactly the documented relpath.
        umbrella = os.path.join("C:", os.sep, "umb")
        self.assertEqual(machinelock.lock_path_for(umbrella),
                         os.path.join(umbrella, *provlib.MACHINE_LOCK_RELPATH))


class PairDecisionTests(unittest.TestCase):
    """Reviewer 7: extracted PAIR assertion (GT-6 / EC-14)."""

    def test_v054_genhis_071_matches(self):
        d = provlib.evaluate_krpc_mechjeb_pair("v0.5.4", "genhis", "v0.7.1", "v0.5.4")
        self.assertTrue(d.ok)
        self.assertEqual(d.reason, "match")
        self.assertFalse(d.requires_web_verify)

    def test_v054_darchambault_081_matches(self):
        # Web-verified 2026-07-20 during the fork re-pin (MechJeb 2.15.x compat).
        d = provlib.evaluate_krpc_mechjeb_pair("v0.5.4", "darchambault", "v0.8.1", "v0.5.4")
        self.assertTrue(d.ok)
        self.assertEqual(d.reason, "match")
        self.assertFalse(d.requires_web_verify)

    def test_v054_cross_fork_tag_mismatch(self):
        # A fork/tag combination NOT in the proven table stays a mismatch, even
        # when the fork and the tag each appear in other rows.
        d = provlib.evaluate_krpc_mechjeb_pair("v0.5.4", "darchambault", "v0.7.1", "v0.5.4")
        self.assertFalse(d.ok)
        self.assertEqual(d.reason, "mismatch")
        d2 = provlib.evaluate_krpc_mechjeb_pair("v0.5.4", "genhis", "v0.8.1", "v0.5.4")
        self.assertFalse(d2.ok)

    def test_v054_wrong_paired_tag_mismatch(self):
        d = provlib.evaluate_krpc_mechjeb_pair("v0.5.4", "genhis", "v0.7.1", "v0.5.3")
        self.assertFalse(d.ok)
        self.assertEqual(d.reason, "mismatch")

    def test_nonv054_requires_web_verify(self):
        d = provlib.evaluate_krpc_mechjeb_pair("master-abc123", "genhis", "v0.7.1", "v0.5.4")
        self.assertFalse(d.ok)
        self.assertTrue(d.requires_web_verify)
        self.assertEqual(d.reason, "verify-required-nonv054")


class DeploySourceTests(unittest.TestCase):
    """Reviewer 7: extracted DEPLOY source selection. SF8: no hardcoded
    sibling-worktree default -- absent an override AND a worktree build, the
    selection is not-ok so DEPLOY aborts demanding --parsek-dll."""

    def test_override_always_wins(self):
        d = provlib.select_parsek_dll_source("/x/over.dll", "/wt/Parsek.dll", True)
        self.assertEqual(d.source, "/x/over.dll")
        self.assertEqual(d.reason, "override")
        self.assertTrue(d.ok)

    def test_worktree_build_when_present(self):
        d = provlib.select_parsek_dll_source(None, "/wt/Parsek.dll", True)
        self.assertEqual(d.source, "/wt/Parsek.dll")
        self.assertEqual(d.reason, "worktree-build")
        self.assertTrue(d.ok)

    def test_no_source_when_worktree_absent_and_no_override(self):
        d = provlib.select_parsek_dll_source(None, "/wt/Parsek.dll", False)
        self.assertIsNone(d.source)
        self.assertEqual(d.reason, "missing-no-source")
        self.assertFalse(d.ok)

    def test_override_wins_even_without_worktree_build(self):
        d = provlib.select_parsek_dll_source("/x/over.dll", "/wt/Parsek.dll", False)
        self.assertEqual(d.source, "/x/over.dll")
        self.assertTrue(d.ok)


class ParsekAuxPayloadTests(unittest.TestCase):
    """DEPLOY aux payload (version + toolbar textures) source-set decision.

    The deployed GameData/Parsek must carry Parsek.version + Textures/
    parsek_{24,32,38,64}.png alongside the DLL; a missing toolbar icon
    (parsek_32/64) is what floods ToolbarControl.OnGUI with per-frame NREs.
    Priority per dest: worktree GameData/Parsek -> repo img/ -> dev install."""

    WT_GD = "/wt/GameData/Parsek"
    WT_IMG = "/wt/img"
    DEV_GD = "/dev/GameData/Parsek"

    def _payload(self, present):
        present_set = set(present)
        return provlib.resolve_parsek_aux_payload(
            self.WT_GD, self.WT_IMG, self.DEV_GD, lambda p: p in present_set)

    def test_all_from_worktree_gamedata_when_present(self):
        present = [
            self.WT_GD + "/Parsek.version",
            self.WT_GD + "/Textures/parsek_24.png",
            self.WT_GD + "/Textures/parsek_32.png",
            self.WT_GD + "/Textures/parsek_38.png",
            self.WT_GD + "/Textures/parsek_64.png",
        ]
        pl = self._payload(present)
        self.assertEqual(pl.missing_required, ())
        self.assertEqual(pl.missing_optional, ())
        dests = {f.dest_rel for f in pl.files}
        self.assertEqual(dests, {
            "Parsek.version", "Textures/parsek_24.png", "Textures/parsek_32.png",
            "Textures/parsek_38.png", "Textures/parsek_64.png"})
        self.assertTrue(all(f.origin == "worktree-gamedata" for f in pl.files))

    def test_real_instance_layout_img_and_dev_fallback(self):
        # The actual repo shape: version only in worktree GameData/Parsek, the two
        # toolbar textures only in img/, 24/38 only in the dev install.
        present = [
            self.WT_GD + "/Parsek.version",
            self.WT_IMG + "/parsek logo - 32.png",
            self.WT_IMG + "/parsek logo - 64.png",
            self.DEV_GD + "/Textures/parsek_24.png",
            self.DEV_GD + "/Textures/parsek_38.png",
        ]
        pl = self._payload(present)
        self.assertEqual(pl.missing_required, ())
        self.assertEqual(pl.missing_optional, ())
        by_dest = {f.dest_rel: f for f in pl.files}
        self.assertEqual(by_dest["Parsek.version"].origin, "worktree-gamedata")
        self.assertEqual(by_dest["Textures/parsek_32.png"].origin, "worktree-img")
        self.assertEqual(by_dest["Textures/parsek_32.png"].source, self.WT_IMG + "/parsek logo - 32.png")
        self.assertEqual(by_dest["Textures/parsek_64.png"].origin, "worktree-img")
        self.assertEqual(by_dest["Textures/parsek_24.png"].origin, "dev-install")
        self.assertEqual(by_dest["Textures/parsek_38.png"].origin, "dev-install")

    def test_worktree_gamedata_wins_over_img_and_dev(self):
        present = [
            self.WT_GD + "/Textures/parsek_32.png",
            self.WT_IMG + "/parsek logo - 32.png",
            self.DEV_GD + "/Textures/parsek_32.png",
            self.WT_GD + "/Parsek.version",
            self.WT_IMG + "/parsek logo - 64.png",
        ]
        pl = self._payload(present)
        by_dest = {f.dest_rel: f for f in pl.files}
        self.assertEqual(by_dest["Textures/parsek_32.png"].origin, "worktree-gamedata")

    def test_missing_required_vs_optional_split(self):
        # Only 24/38 available (optional); no version, no 32/64 (required).
        present = [
            self.DEV_GD + "/Textures/parsek_24.png",
            self.DEV_GD + "/Textures/parsek_38.png",
        ]
        pl = self._payload(present)
        self.assertIn("Parsek.version", pl.missing_required)
        self.assertIn("Textures/parsek_32.png", pl.missing_required)
        self.assertIn("Textures/parsek_64.png", pl.missing_required)
        self.assertEqual(pl.missing_optional, ())
        self.assertEqual({f.dest_rel for f in pl.files},
                         {"Textures/parsek_24.png", "Textures/parsek_38.png"})

    def test_optional_missing_when_24_38_absent_everywhere(self):
        present = [
            self.WT_GD + "/Parsek.version",
            self.WT_IMG + "/parsek logo - 32.png",
            self.WT_IMG + "/parsek logo - 64.png",
        ]
        pl = self._payload(present)
        self.assertEqual(pl.missing_required, ())
        self.assertEqual(set(pl.missing_optional),
                         {"Textures/parsek_24.png", "Textures/parsek_38.png"})

    def test_aux_diff_field_routes_to_parsek_repair(self):
        # A drifted aux file must map to the parsek component so --repair
        # re-deploys it (component_of_diff_field takes parts[1]).
        self.assertEqual(
            provlib.component_of_diff_field("components.parsek.auxFiles.Textures/parsek_32.png"),
            "parsek")


class LockfileReleaseTests(unittest.TestCase):
    """Reviewer 10: a run removes ONLY a lockfile it created, on completion."""

    def _ctx(self, umbrella):
        import provision
        return provision.ProvisionContext(
            profile_name="x", pins={}, profile={}, umbrella_root=umbrella,
            dry_run=False, repair=False, parsek_dll_override=None)

    def test_owned_lock_removed_on_finish(self):
        import json
        import tempfile
        import provision
        with tempfile.TemporaryDirectory() as umbrella:
            lock = os.path.join(umbrella, ".ksp-machine.lock")
            # Production-shaped: a live acquire always stamps os.getpid(). The
            # fixture used to seed {"pid": 1} while asserting release, which only
            # passed because release trusted the in-process lock_acquired flag
            # and never re-read the file.
            with open(lock, "w") as fh:
                json.dump({"pid": os.getpid()}, fh)
            ctx = self._ctx(umbrella)
            ctx.lock_path = lock
            ctx.lock_acquired = True
            provision._finish(ctx, 0)
            self.assertFalse(os.path.exists(lock))

    def test_reclaimed_lock_not_removed_even_when_we_think_we_own_it(self):
        """Leak L2: in-process ownership bookkeeping can be STALE relative to
        disk. A provision that stalled long enough to be reclaimed as stale must
        not delete the lock a different LIVE holder now owns -- doing so converts
        one refusal into two concurrent writers of the same instance."""
        import json
        import tempfile
        import provision
        with tempfile.TemporaryDirectory() as umbrella:
            lock = os.path.join(umbrella, ".ksp-machine.lock")
            with open(lock, "w") as fh:
                json.dump({"pid": os.getpid() + 1}, fh)   # someone else reclaimed it
            ctx = self._ctx(umbrella)
            ctx.lock_path = lock
            ctx.lock_acquired = True                       # we still believe we hold it
            provision._finish(ctx, 0)
            self.assertTrue(os.path.exists(lock),
                            "a reclaimed lock belongs to its new live holder")

    def test_unowned_lock_not_removed(self):
        import json
        import tempfile
        import provision
        with tempfile.TemporaryDirectory() as umbrella:
            lock = os.path.join(umbrella, ".provision.lock")
            with open(lock, "w") as fh:
                json.dump({"pid": 999}, fh)
            ctx = self._ctx(umbrella)  # lock_acquired never set: we do not own it
            provision._finish(ctx, 0)
            self.assertTrue(os.path.exists(lock))


class OpenPinTests(unittest.TestCase):
    """Design: is_open_pin -- guards EC-13. An OPEN sha256 placeholder must be
    detected so DOWNLOAD aborts instead of installing unverified bytes."""

    def test_open_variants_detected(self):
        for v in ["OPEN", "OPEN-fill-at-first-download", "OPEN-something", "", None, "  "]:
            self.assertTrue(provlib.is_open_pin(v), v)

    def test_real_hash_not_open(self):
        self.assertFalse(provlib.is_open_pin("a" * 64))


class LogFormatTests(unittest.TestCase):
    """Design: Diagnostic Logging -- the provision-log line shape."""

    def test_format(self):
        line = provlib.format_log_line("Info", "PIN", "krpc match")
        self.assertEqual(line, "[Provision][Info][PIN] krpc match")


class ActionPlanTests(unittest.TestCase):
    """Design: --dry-run action plan coherence."""

    PINS = {
        "krpc": {"tag": "v0.5.4", "commit": "11f1f13", "releaseZipUrl": "u", "releaseZipSha256": "OPEN"},
        "mechjeb2": {"buildNumber": "2.15.x.x", "downloadUrl": "OPEN", "sha256": "OPEN"},
        "krpc_mechjeb": {"fork": "genhis", "tag": "v0.7.1", "commit": "398bc33", "pairedKrpcTag": "v0.5.4"},
    }
    PROFILE = {
        "instanceDir": "automation/stock-minimal",
        "devSourcedMods": ["000_Harmony", "CommunityTechTree"],
        "stackComponents": ["krpc", "testingtools", "mechjeb2", "krpc_mechjeb", "parsek"],
        "settings": {"FRAMERATE_LIMIT": "60", "QUALITY_PRESET": "0"},
    }

    def test_plan_covers_all_phases(self):
        plan = provlib.build_action_plan(self.PINS, self.PROFILE)
        steps = {a.step for a in plan}
        for expected in ("PIN", "FETCH", "BUILD-TT", "PAIR", "CLONE", "SETTINGS",
                         "DEPLOY", "INSTALL", "MM-CACHE", "MANIFEST", "VERIFY"):
            self.assertIn(expected, steps)

    def test_plan_junctions_stock_and_copies_devsourced(self):
        plan = provlib.build_action_plan(self.PINS, self.PROFILE)
        junctions = [a.detail for a in plan if a.verb == "JUNCTION"]
        self.assertTrue(any("Squad" in d for d in junctions))
        copies = [a.detail for a in plan if a.verb == "COPY"]
        self.assertTrue(any("000_Harmony" in d for d in copies))

    def test_plan_deletes_mm_cache(self):
        plan = provlib.build_action_plan(self.PINS, self.PROFILE)
        deletes = [a.detail for a in plan if a.verb == "DELETE"]
        self.assertTrue(any("ConfigCache" in d for d in deletes))

    def test_parsek_not_double_installed(self):
        plan = provlib.build_action_plan(self.PINS, self.PROFILE)
        installs = [a.detail for a in plan if a.step == "INSTALL"]
        self.assertFalse(any("GameData/parsek" in d for d in installs))

    def test_plan_stamps_krpc_settings_hands_free(self):
        # F3: the plan must include the kRPC settings hands-free stamp WRITE.
        plan = provlib.build_action_plan(self.PINS, self.PROFILE)
        writes = [a.detail for a in plan if a.step == "INSTALL" and a.verb == "WRITE"]
        self.assertTrue(any("PluginData/settings.cfg" in d and "autoStartServers=True" in d
                            for d in writes))
        # A profile without kRPC in the stack must NOT emit the stamp line.
        plan2 = provlib.build_action_plan({}, {"stackComponents": ["parsek"]})
        self.assertFalse(any("PluginData/settings.cfg" in a.detail for a in plan2))

    def test_install_labels_use_real_gamedata_folders(self):
        # N11: INSTALL plan labels name the real on-disk folder, not the pin id.
        plan = provlib.build_action_plan({}, {"stackComponents": ["krpc", "mechjeb2", "parsek"]})
        joined = " ".join(a.detail for a in plan if a.step == "INSTALL")
        self.assertIn("GameData/kRPC", joined)
        self.assertIn("GameData/MechJeb2", joined)
        self.assertEqual(provlib.stack_component_install_folder("testingtools"), "GameData/kRPC")
        self.assertEqual(provlib.stack_component_install_folder("krpc_mechjeb"), "GameData/kRPC")


class CloneToplevelTests(unittest.TestCase):
    """Design CLONE: the mutable surface is copied, GameData is built
    selectively, the KSP data dir is copied-except-junction, and mutable /
    harness-owned trees (saves/Logs/settings.cfg) are skipped so no dev state
    leaks into an automation instance."""

    def test_gamedata_is_built(self):
        self.assertEqual(provlib.clone_toplevel_disposition("GameData"), "build-gamedata")

    def test_ksp_data_dir_copy_except_junction(self):
        self.assertEqual(provlib.clone_toplevel_disposition("KSP_x64_Data"),
                         "copy-tree-except-junction")

    def test_settings_and_saves_skipped(self):
        self.assertEqual(provlib.clone_toplevel_disposition("settings.cfg"), "skip")
        self.assertEqual(provlib.clone_toplevel_disposition("saves"), "skip")
        self.assertEqual(provlib.clone_toplevel_disposition("Logs"), "skip")

    def test_exe_and_files_copied(self):
        self.assertEqual(provlib.clone_toplevel_disposition("KSP_x64.exe"), "copy")
        self.assertEqual(provlib.clone_toplevel_disposition("buildID64.txt"), "copy")
        self.assertEqual(provlib.clone_toplevel_disposition("Internals"), "copy")

    def test_ksp_log_and_crash_dumps_skipped(self):
        # N20: dev-run logs + timestamped crash dumps never leak into an instance.
        self.assertEqual(provlib.clone_toplevel_disposition("KSP.log"), "skip")
        self.assertEqual(provlib.clone_toplevel_disposition("Player.log"), "skip")
        self.assertEqual(provlib.clone_toplevel_disposition("crash_2024-01-01_120000"), "skip")
        self.assertEqual(provlib.clone_toplevel_disposition("Crash-report"), "skip")
        # A real payload with a "crash"-ish infix is still copied (prefix-only).
        self.assertEqual(provlib.clone_toplevel_disposition("KSP_x64.exe"), "copy")

    def test_streamingassets_is_the_only_junctioned_ksp_data_entry(self):
        self.assertTrue(provlib.ksp_data_entry_is_junction("StreamingAssets"))
        self.assertFalse(provlib.ksp_data_entry_is_junction("Managed"))
        self.assertFalse(provlib.ksp_data_entry_is_junction("Resources"))


class ExtendedLengthPathTests(unittest.TestCase):
    """Design EC-7 / R13: the live CLONE copy/junction must use the \\\\?\\
    extended-length prefix on Windows so deep KSP asset trees under a long
    umbrella root do not overflow MAX_PATH."""

    def test_local_path_prefixed(self):
        self.assertEqual(provlib.to_extended_length_path("C:/a/b"), "\\\\?\\C:\\a\\b")

    def test_backslash_input_prefixed(self):
        self.assertEqual(provlib.to_extended_length_path("C:\\a\\b"), "\\\\?\\C:\\a\\b")

    def test_unc_path_prefixed(self):
        self.assertEqual(provlib.to_extended_length_path("\\\\srv\\share\\x"),
                         "\\\\?\\UNC\\srv\\share\\x")

    def test_already_prefixed_unchanged(self):
        p = "\\\\?\\C:\\a"
        self.assertEqual(provlib.to_extended_length_path(p), p)


class TreeDigestTests(unittest.TestCase):
    """Design EC-3: a dev-sourced mod's content tree-hash must be deterministic
    regardless of walk order or OS separator so a re-run does not false-drift."""

    def test_order_and_separator_independent(self):
        a = provlib.canonical_tree_digest_input([("b/c.dll", "h2"), ("a.txt", "h1")])
        b = provlib.canonical_tree_digest_input([("a.txt", "h1"), ("b\\c.dll", "h2")])
        self.assertEqual(a, b)

    def test_content_change_changes_digest(self):
        a = provlib.canonical_tree_digest_input([("a.txt", "h1")])
        b = provlib.canonical_tree_digest_input([("a.txt", "h2")])
        self.assertNotEqual(a, b)

    def test_added_file_changes_digest(self):
        a = provlib.canonical_tree_digest_input([("a.txt", "h1")])
        b = provlib.canonical_tree_digest_input([("a.txt", "h1"), ("b.txt", "h1")])
        self.assertNotEqual(a, b)

    def test_runtime_writable_dir_convention(self):
        # EC-3 hash stability across game launches: PluginData is the KSP
        # runtime-writable convention (KSPCommunityFixes/PluginData/TextureCache
        # re-drifted the instance on every launch before this prune).
        self.assertTrue(provlib.is_runtime_writable_dir("PluginData"))
        self.assertTrue(provlib.is_runtime_writable_dir("plugindata"))
        self.assertFalse(provlib.is_runtime_writable_dir("Plugins"))
        self.assertFalse(provlib.is_runtime_writable_dir("PluginDataX"))


class ShimCsprojTests(unittest.TestCase):
    """Design BUILD-TT / GT-4 / GT-9 / S-4: the shim csproj compiles ONLY the two
    shim sources (default globbing off so a stray AutoLoadGame.cs cannot slip in),
    targets net472, and HintPaths the KSP + kRPC references."""

    def _render(self):
        return provlib.render_testingtools_shim_csproj(
            "C:/dev/KSP_x64_Data/Managed", "C:/cache/GameData/kRPC",
            ["OrbitTools.cs", "TestingTools.cs"])

    def test_net472_and_defaultcompile_off(self):
        xml = self._render()
        self.assertIn("<TargetFramework>net472</TargetFramework>", xml)
        self.assertIn("<EnableDefaultCompileItems>false</EnableDefaultCompileItems>", xml)

    def test_only_two_sources_plus_assemblyinfo(self):
        xml = self._render()
        self.assertIn('<Compile Include="OrbitTools.cs" />', xml)
        self.assertIn('<Compile Include="TestingTools.cs" />', xml)
        self.assertIn('<Compile Include="AssemblyInfo.cs" />', xml)
        self.assertNotIn("AutoLoadGame.cs", xml)
        self.assertNotIn("AutoSwitchVessel.cs", xml)

    def test_references_ksp_and_krpc(self):
        xml = self._render()
        self.assertIn("Assembly-CSharp.dll", xml)
        self.assertIn("UnityEngine.CoreModule.dll", xml)
        self.assertIn("KRPC.Core.dll", xml)
        self.assertIn("KRPC.SpaceCenter.dll", xml)
        self.assertIn("Google.Protobuf.dll", xml)

    def test_assemblyinfo_names_the_assembly(self):
        info = provlib.render_testingtools_assemblyinfo()
        self.assertIn("TestingTools", info)


class BuildTtAssemblyTests(unittest.TestCase):
    """Design S-4: the AutoLoadGame type must be ABSENT from the built shim (it
    would race the seam's LoadGame boot) and a TestingTools type must be present
    (a real build). Proxy is a UTF-8 metadata grep over the assembly bytes."""

    def test_shim_assembly_passes(self):
        # Simulate #Strings heap bytes: TestingTools present, AutoLoadGame absent.
        buf = b"...OrbitTools.TestingTools.SetOrbit..."
        r = provlib.evaluate_build_tt_assembly(buf)
        self.assertTrue(r.ok)
        self.assertEqual(r.autoloadgame_count, 0)
        self.assertTrue(r.has_testingtools_type)

    def test_autoloadgame_present_fails(self):
        buf = b"...TestingTools.AutoLoadGame..."
        r = provlib.evaluate_build_tt_assembly(buf)
        self.assertFalse(r.ok)
        self.assertEqual(r.reason, "autoloadgame-present")

    def test_empty_build_fails(self):
        r = provlib.evaluate_build_tt_assembly(b"nothing relevant here")
        self.assertFalse(r.ok)
        self.assertEqual(r.reason, "testingtools-type-absent")

    def test_count_utf8(self):
        self.assertEqual(provlib.count_utf8(b"abcabc", "abc"), 2)
        self.assertEqual(provlib.count_utf8(b"abc", ""), 0)


class ZipInstallPlanTests(unittest.TestCase):
    """Design INSTALL / GT-5: the kRPC GameData/kRPC subtree lands as-is; only
    the prebuilt KRPC.MechJeb.dll (+ .json) is taken from the KRPC.MechJeb release
    root; directory entries and out-of-footprint files are skipped."""

    def test_krpc_subtree_as_is(self):
        names = ["GameData/kRPC/", "GameData/kRPC/KRPC.dll",
                 "GameData/kRPC/KRPC.Core.dll", "other/thing.txt"]
        plan = provlib.plan_zip_install("krpc", names)
        dests = dict(plan)
        self.assertEqual(dests["GameData/kRPC/KRPC.dll"], "GameData/kRPC/KRPC.dll")
        self.assertNotIn("other/thing.txt", dests)
        self.assertNotIn("GameData/kRPC/", dests)  # directory skipped

    def test_krpc_mechjeb_only_dll_and_json(self):
        names = ["KRPC.MechJeb.dll", "KRPC.MechJeb.json", "README.md",
                 "C#/MechJeb.cs", "LICENSE"]
        plan = dict(provlib.plan_zip_install("krpc_mechjeb", names))
        self.assertEqual(plan["KRPC.MechJeb.dll"], "GameData/kRPC/KRPC.MechJeb.dll")
        self.assertEqual(plan["KRPC.MechJeb.json"], "GameData/kRPC/KRPC.MechJeb.json")
        self.assertNotIn("README.md", plan)
        self.assertNotIn("C#/MechJeb.cs", plan)

    def test_mechjeb2_gamedata_as_is_else_wrapped(self):
        plan = dict(provlib.plan_zip_install(
            "mechjeb2", ["GameData/MechJeb2/MechJeb2.dll", "bareroot.dll"]))
        self.assertEqual(plan["GameData/MechJeb2/MechJeb2.dll"],
                         "GameData/MechJeb2/MechJeb2.dll")
        self.assertEqual(plan["bareroot.dll"], "GameData/bareroot.dll")

    def test_krpc_installed_dll_names(self):
        pin = {"releaseRuntimeDlls": ["KRPC.dll", "KRPC.Core.dll"]}
        self.assertEqual(provlib.krpc_installed_dll_names(pin), ["KRPC.dll", "KRPC.Core.dll"])
        self.assertEqual(provlib.krpc_installed_dll_names(
            {"releaseCompileDlls": ["KRPC.Core.dll"]}), ["KRPC.Core.dll"])


class RepairPlanTests(unittest.TestCase):
    """Design --repair / EC-3: a VERIFY drift diff converges to the MINIMAL
    targeted work set -- only the drifted component / dev mod / settings, and an
    unmappable field is surfaced (never silently converged to nothing)."""

    def _diff(self, field, kind="changed"):
        return provlib.ManifestDiff(field, "e", "a", kind)

    def test_component_of_field(self):
        self.assertEqual(provlib.component_of_diff_field(
            "components.krpc.installedDlls.KRPC.dll"), "krpc")
        self.assertEqual(provlib.component_of_diff_field(
            "components.parsek.dllSha256"), "parsek")
        self.assertEqual(provlib.component_of_diff_field(
            "settingsDeltasApplied.FRAMERATE_LIMIT"), provlib.SETTINGS_REPAIR_TOKEN)
        self.assertEqual(provlib.component_of_diff_field(
            "devSourcedMods.000_Harmony"), "devmod:000_Harmony")
        self.assertIsNone(provlib.component_of_diff_field("kspVersion"))

    def test_plan_targets_only_drifted(self):
        plan = provlib.plan_repair([
            self._diff("components.krpc.installedDlls.KRPC.dll"),
            self._diff("components.parsek.dllSha256"),
            self._diff("devSourcedMods.000_Harmony"),
            self._diff("settingsDeltasApplied.UI_SCALE"),
        ])
        self.assertEqual(plan.components, ("krpc", "parsek"))
        self.assertEqual(plan.dev_mods, ("000_Harmony",))
        self.assertTrue(plan.settings)
        self.assertEqual(plan.unrepairable, ())

    def test_unrepairable_field_surfaced(self):
        plan = provlib.plan_repair([self._diff("kspVersion")])
        self.assertEqual(plan.unrepairable, ("kspVersion",))
        self.assertEqual(plan.components, ())


if __name__ == "__main__":
    unittest.main()


class IdempotentSkipTests(unittest.TestCase):
    """SF9: decide_idempotent_skip is the pure per-component skip classifier. A
    heavy phase may hash-short-circuit ONLY when a prior COMPLETE provision left
    an instance whose on-disk hash already equals what would be installed; every
    other case (no prior, nothing recorded, absent on disk, drift) re-does the
    work so a drifted/absent component still re-provisions exactly as today.
    Regression guard: a first run or half-provision must never trust on-disk."""

    H = "a" * 64
    H2 = "b" * 64

    def test_hash_match_skips(self):
        d = provlib.decide_idempotent_skip(True, self.H, self.H)
        self.assertTrue(d.skip)
        self.assertEqual(d.reason, provlib.SKIP_HASH_MATCH)

    def test_no_prior_never_skips(self):
        # A first provision / a half-provision (prior_complete False) always works.
        d = provlib.decide_idempotent_skip(False, self.H, self.H)
        self.assertFalse(d.skip)
        self.assertEqual(d.reason, provlib.SKIP_NO_PRIOR)

    def test_drift_redoes(self):
        d = provlib.decide_idempotent_skip(True, self.H, self.H2)
        self.assertFalse(d.skip)
        self.assertEqual(d.reason, provlib.SKIP_HASH_DRIFT)

    def test_absent_on_disk_redoes(self):
        d = provlib.decide_idempotent_skip(True, self.H, None)
        self.assertFalse(d.skip)
        self.assertEqual(d.reason, provlib.SKIP_ABSENT_ON_DISK)

    def test_nothing_recorded_redoes(self):
        for expected in (None, ""):
            d = provlib.decide_idempotent_skip(True, expected, self.H)
            self.assertFalse(d.skip)
            self.assertEqual(d.reason, provlib.SKIP_NOT_RECORDED)

    def test_installed_map_digest_stable_and_discriminating(self):
        a = provlib.installed_map_digest({"KRPC.dll": "h1", "KRPC.Core.dll": "h2"})
        b = provlib.installed_map_digest({"KRPC.Core.dll": "h2", "KRPC.dll": "h1"})
        self.assertEqual(a, b, "digest is order-independent")
        c = provlib.installed_map_digest({"KRPC.dll": "h1", "KRPC.Core.dll": "hX"})
        self.assertNotEqual(a, c, "a changed member changes the digest")
        # A missing member (empty-filtered) yields a DIFFERENT digest than the full
        # set, so an absent DLL forces the skip decision off.
        partial = provlib.installed_map_digest({"KRPC.dll": "h1"})
        self.assertNotEqual(a, partial)


class InventoryDiffTests(unittest.TestCase):
    """SF10: diff_inventory is the pure installed-file inventory diff. A recorded
    file gone/changed drifts; an on-disk file the inventory never recorded is an
    ADDED drift (the gap this closes -- an injected DLL beside the hashed ones).
    PluginData paths are tolerated on ALL axes (runtime-writable, rewritten per
    launch). Regression: a clean folder yields no diff; an injected non-PluginData
    file drifts; an injected PluginData file does NOT."""

    def test_clean_folder_no_diff(self):
        rec = {"GameData/kRPC/KRPC.dll": "h1", "GameData/kRPC/KRPC.Core.dll": "h2"}
        self.assertEqual(provlib.diff_inventory(rec, dict(rec)), [])

    def test_added_file_outside_pluginfata_drifts(self):
        rec = {"GameData/kRPC/KRPC.dll": "h1"}
        cur = {"GameData/kRPC/KRPC.dll": "h1", "GameData/kRPC/evil.dll": "hX"}
        diffs = provlib.diff_inventory(rec, cur)
        self.assertEqual([(d.rel, d.kind) for d in diffs],
                         [("GameData/kRPC/evil.dll", "added")])

    def test_missing_authored_file_drifts(self):
        rec = {"GameData/kRPC/KRPC.dll": "h1", "GameData/kRPC/KRPC.Core.dll": "h2"}
        cur = {"GameData/kRPC/KRPC.dll": "h1"}
        diffs = provlib.diff_inventory(rec, cur)
        self.assertEqual([(d.rel, d.kind) for d in diffs],
                         [("GameData/kRPC/KRPC.Core.dll", "missing")])

    def test_changed_authored_file_drifts(self):
        rec = {"GameData/kRPC/KRPC.dll": "h1"}
        cur = {"GameData/kRPC/KRPC.dll": "hX"}
        diffs = provlib.diff_inventory(rec, cur)
        self.assertEqual([(d.rel, d.kind) for d in diffs],
                         [("GameData/kRPC/KRPC.dll", "changed")])

    def test_pluginfata_addition_tolerated(self):
        # LG4 blind spot: a file injected/written under PluginData is invisible to
        # the drift hash by design (runtime-writable) and must NOT red.
        rec = {"GameData/kRPC/KRPC.dll": "h1"}
        cur = {"GameData/kRPC/KRPC.dll": "h1",
               "GameData/kRPC/PluginData/TextureCache/x.bin": "hX",
               "GameData/kRPC/PluginData/settings.cfg": "hS"}
        self.assertEqual(provlib.diff_inventory(rec, cur), [])

    def test_pluginfata_change_and_removal_tolerated(self):
        rec = {"GameData/kRPC/PluginData/settings.cfg": "h1"}
        cur = {"GameData/kRPC/PluginData/settings.cfg": "hX"}  # rewritten at launch
        self.assertEqual(provlib.diff_inventory(rec, cur), [])
        self.assertEqual(provlib.diff_inventory(rec, {}), [])  # removed, tolerated

    def test_case_insensitive_path_compare(self):
        # Item 10: KSP GameData lives on a case-insensitive Windows FS, so a recorded
        # path and an on-disk scan that differ ONLY in case are the SAME file -- no
        # missing/added drift (mirrors the PluginData name.lower() handling).
        rec = {"GameData/kRPC/KRPC.dll": "h1"}
        cur = {"GameData/krpc/KRPC.dll": "h1"}  # folder cased differently by the scan
        self.assertEqual(provlib.diff_inventory(rec, cur), [])
        # A genuine content change is still caught despite the case difference.
        cur_changed = {"GameData/krpc/KRPC.dll": "hX"}
        diffs = provlib.diff_inventory(rec, cur_changed)
        self.assertEqual([d.kind for d in diffs], ["changed"])

    def test_path_has_runtime_writable_segment(self):
        self.assertTrue(provlib.path_has_runtime_writable_segment("GameData/kRPC/PluginData/x"))
        self.assertTrue(provlib.path_has_runtime_writable_segment("PluginData/x"))
        self.assertTrue(provlib.path_has_runtime_writable_segment("a\\plugindata\\b"))
        self.assertFalse(provlib.path_has_runtime_writable_segment("GameData/kRPC/KRPC.dll"))
        self.assertFalse(provlib.path_has_runtime_writable_segment("GameData/kRPC/PluginDataX/x"))

    def test_group_inventory_by_folder_unions_shared_krpc_folder(self):
        inventories = {
            "krpc": [{"rel": "GameData/kRPC/KRPC.dll", "sha256": "h1"}],
            "testingtools": [{"rel": "GameData/kRPC/TestingTools.dll", "sha256": "h2"}],
            "krpc_mechjeb": [{"rel": "GameData/kRPC/KRPC.MechJeb.dll", "sha256": "h3"}],
            "mechjeb2": [{"rel": "GameData/MechJeb2/MechJeb2.dll", "sha256": "h4"}],
        }
        groups = provlib.group_inventory_by_folder(inventories)
        owners, merged = groups["GameData/kRPC"]
        self.assertEqual(owners, ("krpc", "krpc_mechjeb", "testingtools"))
        self.assertEqual(set(merged), {
            "GameData/kRPC/KRPC.dll", "GameData/kRPC/TestingTools.dll",
            "GameData/kRPC/KRPC.MechJeb.dll"})
        mj_owners, mj_merged = groups["GameData/MechJeb2"]
        self.assertEqual(mj_owners, ("mechjeb2",))
        self.assertEqual(set(mj_merged), {"GameData/MechJeb2/MechJeb2.dll"})

    def test_group_inventory_empty_is_empty(self):
        # Old manifest without inventories tolerated at the grouping layer.
        self.assertEqual(provlib.group_inventory_by_folder({}), {})
        self.assertEqual(provlib.group_inventory_by_folder(None), {})


class DllInstallPathLayoutTests(unittest.TestCase):
    """Regression: the first live smoke false-drifted all four MechJeb2 DLLs
    because the verify resolver assumed flat component layouts; MechJeb2
    ships its DLLs under Plugins/. Fails if the resolver loses the
    flat-then-Plugins-then-recursive probe order."""

    def test_flat_then_plugins_then_recursive(self):
        import provision as prov
        with tempfile.TemporaryDirectory() as td:
            import types
            ctx = types.SimpleNamespace(instance_dir=td)
            gd = os.path.join(td, "GameData")
            os.makedirs(os.path.join(gd, "kRPC"))
            os.makedirs(os.path.join(gd, "MechJeb2", "Plugins"))
            os.makedirs(os.path.join(gd, "MechJeb2", "Parts", "Deep"))
            open(os.path.join(gd, "kRPC", "KRPC.dll"), "wb").write(b"a")
            open(os.path.join(gd, "MechJeb2", "Plugins", "MechJeb2.dll"), "wb").write(b"b")
            open(os.path.join(gd, "MechJeb2", "Parts", "Deep", "Odd.dll"), "wb").write(b"c")
            self.assertTrue(prov._dll_install_path(ctx, "krpc", "KRPC.dll").endswith(
                os.path.join("kRPC", "KRPC.dll")))
            self.assertTrue(prov._dll_install_path(ctx, "mechjeb2", "MechJeb2.dll").endswith(
                os.path.join("Plugins", "MechJeb2.dll")))
            self.assertTrue(prov._dll_install_path(ctx, "mechjeb2", "Odd.dll").endswith(
                os.path.join("Deep", "Odd.dll")))
            # missing file resolves to the flat path for None-hash drift reporting
            self.assertTrue(prov._dll_install_path(ctx, "mechjeb2", "Absent.dll").endswith(
                os.path.join("MechJeb2", "Absent.dll")))


def _live_dev_ctx(um, profile=None, pins=None, dry_run=False):
    """A live-mode ctx over a throwaway umbrella with a dev install present, so an
    abort's provision-log write stays out of the repo (mirrors the existing
    live-mode shell tests)."""
    import provision
    os.makedirs(os.path.join(um, "Kerbal Space Program", "GameData"), exist_ok=True)
    prof = profile or {"instanceDir": "automation/test", "baseInstall": "Kerbal Space Program"}
    return provision.ProvisionContext(
        profile_name="t", pins=pins or {}, profile=prof, umbrella_root=um,
        dry_run=dry_run, repair=False, parsek_dll_override=None)


class ClonePreClearAbortShellTests(unittest.TestCase):
    """LG-round gap: the CLONE-path pre-clear abort branch of
    _copy_and_verify_dev_mod (a pre-existing instance mod DIRECTORY that the
    scoped delete cannot clear -> abort EC-3, never a merge-copy over stale
    files) was exercised only by the live run. Direct shell test."""

    def test_scoped_delete_failure_aborts_ec3(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = _live_dev_ctx(um)
            src = os.path.join(ctx.dev_install, "GameData", "MyMod")
            os.makedirs(src)
            with open(os.path.join(src, "a.dll"), "wb") as fh:
                fh.write(b"aaaa")
            dst = os.path.join(ctx.instance_dir, "GameData", "MyMod")
            os.makedirs(dst)  # a stale instance DIRECTORY forces the pre-clear branch
            saved = provision._scoped_delete_instance_subtree
            provision._scoped_delete_instance_subtree = lambda c, t: False  # cannot clear
            try:
                res = provision._copy_and_verify_dev_mod(ctx, "MyMod", src, dst)
            finally:
                provision._scoped_delete_instance_subtree = saved
            self.assertIsNone(res)
            self.assertTrue(ctx.aborted)
            self.assertIn("EC-3", ctx.abort_reason)
            self.assertTrue(any("stale instance copy could not be cleared" in l for l in ctx.log_lines))

    def test_single_file_mod_skips_preclear(self):
        # A single-file mod dst is exactly replaced by the copy; the pre-clear
        # (rmtree) branch must NOT run for it (rmtree cannot delete a file anyway).
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = _live_dev_ctx(um)
            src = os.path.join(ctx.dev_install, "GameData", "Solo.dll")
            os.makedirs(os.path.dirname(src), exist_ok=True)
            with open(src, "wb") as fh:
                fh.write(b"solo")
            dst = os.path.join(ctx.instance_dir, "GameData", "Solo.dll")
            os.makedirs(os.path.dirname(dst), exist_ok=True)
            with open(dst, "wb") as fh:
                fh.write(b"old")  # pre-existing FILE, not a dir
            called = []
            saved = provision._scoped_delete_instance_subtree
            provision._scoped_delete_instance_subtree = lambda c, t: called.append(t) or True
            try:
                h = provision._copy_and_verify_dev_mod(ctx, "Solo.dll", src, dst)
            finally:
                provision._scoped_delete_instance_subtree = saved
            self.assertTrue(h)
            self.assertFalse(ctx.aborted)
            self.assertEqual(called, [], "single-file mod must not invoke the dir pre-clear")


class VerifyAuxFilesRehashShellTests(unittest.TestCase):
    """LG-round gap: the VERIFY auxFiles re-hash loop (a dropped/edited toolbar
    texture or version file drifts) was exercised only by the live run. Direct
    shell test: a clean payload verifies; a modified or missing aux drifts.

    (An old manifest with no componentInventories is amber-tolerated here, so the
    aux check is isolated.)"""

    def _ctx(self, um):
        return _live_dev_ctx(um)

    def _write_aux(self, ctx, name, data):
        p = os.path.join(ctx.parsek_gamedata, *name.split("/"))
        os.makedirs(os.path.dirname(p), exist_ok=True)
        with open(p, "wb") as fh:
            fh.write(data)
        return p

    def _manifest(self, aux):
        return {"components": {"parsek": {"auxFiles": aux}},
                "junctionTargets": {}, "devSourcedMods": {}}

    def test_clean_aux_payload_verifies(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            pv = self._write_aux(ctx, "Parsek.version", b"1.2.3")
            px = self._write_aux(ctx, "Textures/parsek_32.png", b"PNG32")
            aux = {"Parsek.version": provision.sha256_file(pv),
                   "Textures/parsek_32.png": provision.sha256_file(px)}
            self.assertTrue(provision.phase_verify(ctx, self._manifest(aux)))
            self.assertEqual(getattr(ctx, "verify_drift", []), [])

    def test_edited_aux_drifts(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            pv = self._write_aux(ctx, "Parsek.version", b"1.2.3")
            px = self._write_aux(ctx, "Textures/parsek_32.png", b"PNG32")
            aux = {"Parsek.version": provision.sha256_file(pv),
                   "Textures/parsek_32.png": provision.sha256_file(px)}
            with open(px, "wb") as fh:
                fh.write(b"TAMPERED")
            self.assertFalse(provision.phase_verify(ctx, self._manifest(aux)))
            self.assertTrue(any(d.field == "components.parsek.auxFiles.Textures/parsek_32.png"
                                for d in ctx.verify_drift))

    def test_missing_aux_drifts_with_none_actual(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            pv = self._write_aux(ctx, "Parsek.version", b"1.2.3")
            aux = {"Parsek.version": provision.sha256_file(pv),
                   "Textures/parsek_64.png": "deadbeef"}  # never written
            self.assertFalse(provision.phase_verify(ctx, self._manifest(aux)))
            self.assertTrue(any(d.field == "components.parsek.auxFiles.Textures/parsek_64.png"
                                and d.actual is None for d in ctx.verify_drift))


class Sf10InventoryVerifyShellTests(unittest.TestCase):
    """SF10 shell wiring: phase_verify diffs each install folder against the
    recorded componentInventories. An injected file in GameData/kRPC drifts; a
    PluginData injection does NOT; and an OLD manifest with no inventories is
    amber-tolerated (verifies as before)."""

    def _ctx(self, um):
        return _live_dev_ctx(um)

    def _install_file(self, ctx, rel, data):
        p = os.path.join(ctx.instance_dir, *rel.split("/"))
        os.makedirs(os.path.dirname(p), exist_ok=True)
        with open(p, "wb") as fh:
            fh.write(data)
        return p

    def _manifest(self, inventories):
        return {"components": {}, "junctionTargets": {}, "devSourcedMods": {},
                "componentInventories": inventories}

    def test_clean_inventory_verifies(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            p = self._install_file(ctx, "GameData/kRPC/KRPC.dll", b"krpc")
            inv = {"krpc": [{"rel": "GameData/kRPC/KRPC.dll", "sha256": provision.sha256_file(p)}]}
            self.assertTrue(provision.phase_verify(ctx, self._manifest(inv)))
            self.assertEqual(getattr(ctx, "verify_drift", []), [])

    def test_injected_file_in_krpc_folder_drifts(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            p = self._install_file(ctx, "GameData/kRPC/KRPC.dll", b"krpc")
            inv = {"krpc": [{"rel": "GameData/kRPC/KRPC.dll", "sha256": provision.sha256_file(p)}]}
            self._install_file(ctx, "GameData/kRPC/evil.dll", b"pwned")  # the SF10 gap
            self.assertFalse(provision.phase_verify(ctx, self._manifest(inv)))
            self.assertTrue(any(d.field == "components.krpc.inventory.GameData/kRPC/evil.dll"
                                and d.kind == "added" for d in ctx.verify_drift))

    def test_injected_plugindata_file_tolerated(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            p = self._install_file(ctx, "GameData/kRPC/KRPC.dll", b"krpc")
            inv = {"krpc": [{"rel": "GameData/kRPC/KRPC.dll", "sha256": provision.sha256_file(p)}]}
            # A runtime write under PluginData is invisible by design (LG4 blind spot).
            self._install_file(ctx, "GameData/kRPC/PluginData/TextureCache/x.bin", b"cache")
            self.assertTrue(provision.phase_verify(ctx, self._manifest(inv)))
            self.assertEqual(getattr(ctx, "verify_drift", []), [])

    def test_old_manifest_without_inventories_amber_tolerated(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            self._install_file(ctx, "GameData/kRPC/KRPC.dll", b"krpc")
            manifest = {"components": {}, "junctionTargets": {}, "devSourcedMods": {}}  # no inventories key
            self.assertTrue(provision.phase_verify(ctx, manifest))
            self.assertTrue(any("inventory absent" in l and "[Amber]" in l for l in ctx.log_lines))

    def test_folder_fallback_arms_inventory_from_disk(self):
        # Item 2: when the prior manifest predates componentInventories (_prior_inventory
        # returns []), a hash-match SKIP must ARM the inventory by SCANNING the on-disk
        # folder, not stamp it empty. An empty inventory would make the NEXT VERIFY red
        # EVERY on-disk file as an added-file drift storm.
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            self._install_file(ctx, "GameData/kRPC/KRPC.dll", b"krpc")
            self._install_file(ctx, "GameData/kRPC/KRPC.Core.dll", b"core")
            ctx.prior_manifest = {"componentInventories": {}}  # pre-M-A6.2 manifest
            self.assertEqual(provision._prior_inventory(ctx, "krpc"), [])
            # The testingtools-style fallback scans the folder and records both files.
            armed = (provision._prior_inventory(ctx, "krpc")
                     or provision._inventory_of_folder(ctx, "krpc"))
            self.assertEqual(sorted(e["rel"] for e in armed),
                             ["GameData/kRPC/KRPC.Core.dll", "GameData/kRPC/KRPC.dll"])
            # Feeding the armed inventory to VERIFY passes green (no added-file drift storm).
            self.assertTrue(provision.phase_verify(ctx, self._manifest({"krpc": armed})))
            self.assertEqual(getattr(ctx, "verify_drift", []), [])

    def test_missing_authored_file_drifts(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            p = self._install_file(ctx, "GameData/kRPC/KRPC.dll", b"krpc")
            inv = {"krpc": [
                {"rel": "GameData/kRPC/KRPC.dll", "sha256": provision.sha256_file(p)},
                {"rel": "GameData/kRPC/KRPC.Core.dll", "sha256": "deadbeef"}]}  # never written
            self.assertFalse(provision.phase_verify(ctx, self._manifest(inv)))
            self.assertTrue(any(d.field == "components.krpc.inventory.GameData/kRPC/KRPC.Core.dll"
                                and d.kind == "missing" for d in ctx.verify_drift))


class Sf9InstallSkipShellTests(unittest.TestCase):
    """SF9 shell wiring for INSTALL: a prior COMPLETE provision whose installed
    DLLs already match the manifest (and whose pin is unchanged) hash-short-
    circuits the extraction; a moved pin or a drifted/absent DLL re-extracts."""

    def _ctx(self, um):
        import provision
        os.makedirs(os.path.join(um, "Kerbal Space Program"), exist_ok=True)
        return provision.ProvisionContext(
            profile_name="t",
            pins={"krpc": {"releaseZipUrl": "http://x/krpc.zip", "releaseZipSha256": "SHA_KRPC",
                           "releaseCompileDlls": ["KRPC.Core.dll"]}},
            profile={"instanceDir": "automation/test", "baseInstall": "Kerbal Space Program",
                     "stackComponents": ["krpc"]},
            umbrella_root=um, dry_run=False, repair=False, parsek_dll_override=None)

    def test_krpc_extraction_skipped_when_hash_and_pin_match(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            # An already-installed kRPC DLL whose hash the prior manifest records.
            p = os.path.join(ctx.instance_dir, "GameData", "kRPC", "KRPC.Core.dll")
            os.makedirs(os.path.dirname(p), exist_ok=True)
            with open(p, "wb") as fh:
                fh.write(b"krpc-core")
            sha = provision.sha256_file(p)
            ctx.prior_complete = True
            ctx.prior_manifest = {
                "components": {"krpc": {"sha256": "SHA_KRPC", "installedDlls": {"KRPC.Core.dll": sha}}},
                "componentInventories": {"krpc": [{"rel": "GameData/kRPC/KRPC.Core.dll", "sha256": sha}]}}
            provision._install_stack(ctx, ["krpc"])
            self.assertFalse(ctx.aborted, "must not touch the (absent) cached zip on a skip")
            self.assertTrue(any("SF9 skip kRPC extraction" in l for l in ctx.log_lines))
            self.assertEqual(ctx.component_extra["krpc"]["installedDlls"], {"KRPC.Core.dll": sha})
            self.assertEqual(ctx.component_inventories["krpc"],
                             [{"rel": "GameData/kRPC/KRPC.Core.dll", "sha256": sha}])

    def test_doc_files_a_killed_run_left_parked_are_restored_not_drift(self):
        import provision  # puts harness/lib on the path
        import krpcdocs
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            folder = os.path.join(ctx.instance_dir, "GameData", "kRPC")
            os.makedirs(folder, exist_ok=True)
            rels, shas = [], {}
            for name, data in (("KRPC.Core.dll", b"krpc-core"), ("KRPC.Core.xml", b"<doc/>")):
                with open(os.path.join(folder, name), "wb") as fh:
                    fh.write(data)
                shas[name] = provision.sha256_file(os.path.join(folder, name))
                rels.append({"rel": "GameData/kRPC/" + name, "sha256": shas[name]})
            ctx.prior_complete = True
            ctx.prior_manifest = {
                "components": {"krpc": {"sha256": "SHA_KRPC", "installedDlls": {
                    "KRPC.Core.dll": shas["KRPC.Core.dll"]}}},
                "componentInventories": {"krpc": rels}}
            self.assertEqual(1, krpcdocs.park(ctx.instance_dir))
            drift = []
            provision._verify_inventories(ctx, {"componentInventories": {"krpc": rels}}, drift)
            self.assertTrue(drift, "a parked doc file is drift until INSTALL restores it")
            provision._install_stack(ctx, ["krpc"])
            drift = []
            provision._verify_inventories(ctx, {"componentInventories": {"krpc": rels}}, drift)
            # PluginData/settings.cfg is the stamp INSTALL re-writes, tolerated either way.
            self.assertEqual([], drift)

    def test_moved_pin_forces_reextract_not_skip(self):
        import provision
        import tempfile
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            p = os.path.join(ctx.instance_dir, "GameData", "kRPC", "KRPC.Core.dll")
            os.makedirs(os.path.dirname(p), exist_ok=True)
            with open(p, "wb") as fh:
                fh.write(b"krpc-core")
            sha = provision.sha256_file(p)
            ctx.prior_complete = True
            # Prior manifest recorded a DIFFERENT release sha256 (the pin moved).
            ctx.prior_manifest = {
                "components": {"krpc": {"sha256": "OLD_DIFFERENT", "installedDlls": {"KRPC.Core.dll": sha}}}}
            provision._install_stack(ctx, ["krpc"])
            # No cached zip present -> the re-extract attempt aborts EC-4 (proving it
            # did NOT skip). SF9 skip would have returned cleanly.
            self.assertTrue(ctx.aborted)
            self.assertIn("EC-4", ctx.abort_reason)
            self.assertFalse(any("SF9 skip kRPC extraction" in l for l in ctx.log_lines))


class IdempotentSecondRunE2ETests(unittest.TestCase):
    """SF9 end-to-end: provision the skippable phases (CLONE / DEPLOY / INSTALL /
    VERIFY + MANIFEST) twice into a temp instance fixture with fakes, no network
    and no dotnet/git. The SECOND run must hash-short-circuit every heavy phase
    (mutable surface, dev-mod copy, Parsek DLL + aux, every stack component) yet
    still VERIFY clean -- and SF10 records + re-verifies the installed-file
    inventory across both runs. Windows-only (directory junctions)."""

    def _dll_bytes(self):
        return (b"\x00\x00" + "ParsekFlight".encode("utf-16-le")
                + b"\x00\x00" + "GhostPlaybackEngine".encode("utf-16-le"))

    def _zip(self, path, entries):
        import zipfile
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with zipfile.ZipFile(path, "w") as zf:
            for name, data in entries.items():
                zf.writestr(name, data)

    def _setup(self, um):
        import provision
        dev = os.path.join(um, "Kerbal Space Program")
        os.makedirs(os.path.join(dev, "GameData", "Squad"), exist_ok=True)
        os.makedirs(os.path.join(dev, "GameData", "SquadExpansion"), exist_ok=True)
        with open(os.path.join(dev, "buildID64.txt"), "wb") as fh:
            fh.write(b"build 12345")
        with open(os.path.join(dev, "KSP_x64.exe"), "wb") as fh:
            fh.write(b"MZfakeexe")
        with open(os.path.join(dev, "settings.cfg"), "wb") as fh:
            fh.write(b"FRAMERATE_LIMIT = 120\nUI_SCALE = 1.0\n")
        # A dev-sourced mod (content-hashed + SF9-skippable).
        modsrc = os.path.join(dev, "GameData", "MyMod")
        os.makedirs(modsrc, exist_ok=True)
        with open(os.path.join(modsrc, "MyMod.dll"), "wb") as fh:
            fh.write(b"mymod-bytes")
        # Fake worktree carrying the Parsek.dll source + aux payload.
        wt = os.path.join(um, "worktree")
        dllpath = os.path.join(wt, "Source", "Parsek", "bin", "Debug", "Parsek.dll")
        os.makedirs(os.path.dirname(dllpath), exist_ok=True)
        with open(dllpath, "wb") as fh:
            fh.write(self._dll_bytes())
        gd_parsek = os.path.join(wt, "GameData", "Parsek")
        os.makedirs(os.path.join(gd_parsek, "Textures"), exist_ok=True)
        with open(os.path.join(gd_parsek, "Parsek.version"), "wb") as fh:
            fh.write(b'{"VERSION":{"MAJOR":1}}')
        for size in (32, 64):
            with open(os.path.join(gd_parsek, "Textures", "parsek_%d.png" % size), "wb") as fh:
                fh.write(b"PNG%d" % size)
        # Cached release zips + a "built" TestingTools.dll.
        cache = os.path.join(um, ".cache")
        self._zip(os.path.join(cache, "krpc.zip"), {
            "GameData/kRPC/KRPC.dll": b"krpc-main",
            "GameData/kRPC/KRPC.Core.dll": b"krpc-core"})
        self._zip(os.path.join(cache, "kmj.zip"), {
            "KRPC.MechJeb.dll": b"kmj-dll", "KRPC.MechJeb.json": b"{}"})
        tt = os.path.join(cache, "TestingTools.dll")
        with open(tt, "wb") as fh:
            fh.write(b"testingtools-shim")
        pins = {
            "krpc": {"releaseZipUrl": "http://x/krpc.zip", "releaseZipSha256": "SHA_KRPC",
                     "releaseCompileDlls": ["KRPC.Core.dll", "KRPC.dll"]},
            "krpc_mechjeb": {"downloadUrl": "http://x/kmj.zip", "tag": "v0.7.1",
                             "commit": "KMJCOMMIT"},
            "mechjeb2": {}, "kspVersion": "1.12.5"}
        profile = {
            "instanceDir": "automation/test", "baseInstall": "Kerbal Space Program",
            "stackComponents": ["krpc", "testingtools", "krpc_mechjeb", "parsek"],
            "devSourcedMods": ["MyMod"], "settings": {"FRAMERATE_LIMIT": "60"}}
        return dev, wt, cache, tt, pins, profile

    def _run_phases(self, provision, ctx, tt_path):
        junctions, dev_status = provision.phase_clone(ctx)
        deltas = provision.phase_settings(ctx)
        parsek_info = provision.phase_deploy(ctx)
        ctx.testingtools_dll = tt_path
        ctx.testingtools_sha = provision.sha256_file(tt_path)
        provision.phase_install(ctx)
        provision.phase_mm_cache(ctx)
        manifest = provision.phase_manifest(ctx, {}, junctions, deltas, parsek_info, dev_status)
        verified = provision.phase_verify(ctx, manifest)
        return verified

    def test_second_run_short_circuits_and_verifies(self):
        import json
        import provision
        import tempfile
        if os.name != "nt":
            self.skipTest("directory junctions are Windows-only")
        with tempfile.TemporaryDirectory() as um:
            dev, wt, cache, tt, pins, profile = self._setup(um)
            saved = (provision.WORKTREE_ROOT, provision.CACHE_DIR, provision.STAGE_DIR)
            provision.WORKTREE_ROOT = wt
            provision.CACHE_DIR = cache
            provision.STAGE_DIR = os.path.join(um, ".stage")
            try:
                # --- Run 1: full provision (no prior manifest -> nothing skips). ---
                ctx1 = provision.ProvisionContext(
                    profile_name="stock", pins=pins, profile=profile, umbrella_root=um,
                    dry_run=False, repair=False, parsek_dll_override=None)
                provision._load_prior_provision_state(ctx1)
                self.assertFalse(ctx1.prior_complete)
                if any("could not create junction" in l for l in ctx1.log_lines):
                    self.skipTest("junctions unavailable")
                v1 = self._run_phases(provision, ctx1, tt)
                if ctx1.aborted and "EC-8" in ctx1.abort_reason:
                    self.skipTest("junction creation failed in this environment")
                self.assertTrue(v1, "first provision must VERIFY clean: %s"
                                % getattr(ctx1, "verify_drift", None))
                self.assertFalse(any("SF9 skip" in l for l in ctx1.log_lines),
                                 "a first run has no prior manifest to skip against")
                # The manifest carries the SF10 inventories, out of the admission keys.
                manifest_path = os.path.join(ctx1.parsek_gamedata, "provision-manifest.json")
                with open(manifest_path, "r", encoding="utf-8") as fh:
                    m = json.load(fh)
                self.assertIn("componentInventories", m)
                self.assertNotIn("componentInventories", provlib.ADMISSION_KEYS)
                self.assertTrue(m["componentInventories"].get("krpc"))

                # --- Run 2: re-provision the same clean instance -> hash-short-circuit. ---
                ctx2 = provision.ProvisionContext(
                    profile_name="stock", pins=pins, profile=profile, umbrella_root=um,
                    dry_run=False, repair=False, parsek_dll_override=None)
                provision._load_prior_provision_state(ctx2)
                self.assertTrue(ctx2.prior_complete, "run 1 cleared the incomplete marker")
                v2 = self._run_phases(provision, ctx2, tt)
                self.assertTrue(v2, "idempotent re-run must VERIFY clean: %s"
                                % getattr(ctx2, "verify_drift", None))
                joined = "\n".join(ctx2.log_lines)
                self.assertIn("SF9 skip mutable-surface", joined)
                self.assertIn("SF9 skipped", joined)  # dev-mod + aux batch skips
                self.assertIn("SF9 skip stage+install-copy", joined)  # Parsek DLL
                self.assertIn("SF9 skip kRPC extraction", joined)
                self.assertIn("SF9 skip TestingTools.dll install", joined)
                self.assertIn("SF9 skip KRPC.MechJeb extraction", joined)

                # --- SF10 --repair convergence: an injected file in GameData/kRPC
                # drifts, and _repair_stack_folders scoped-deletes + re-extracts the
                # folder so the injection is REMOVED (a merge-copy could not). ---
                evil = os.path.join(ctx2.instance_dir, "GameData", "kRPC", "evil.dll")
                with open(evil, "wb") as fh:
                    fh.write(b"pwned")
                ctx3 = provision.ProvisionContext(
                    profile_name="stock", pins=pins, profile=profile, umbrella_root=um,
                    dry_run=False, repair=False, parsek_dll_override=None)
                provision._load_prior_provision_state(ctx3)
                ctx3.testingtools_dll = tt
                ctx3.testingtools_sha = provision.sha256_file(tt)
                with open(manifest_path, "r", encoding="utf-8") as fh:
                    m2 = json.load(fh)
                self.assertFalse(provision.phase_verify(ctx3, m2),
                                 "an injected file in GameData/kRPC must drift (SF10)")
                self.assertTrue(any(d.field.startswith("components.krpc.inventory") and d.kind == "added"
                                    for d in ctx3.verify_drift))
                provision._repair_stack_folders(ctx3, ["krpc"])
                self.assertFalse(os.path.exists(evil),
                                 "scoped-delete + re-extract must remove the injected file")
                self.assertTrue(os.path.isfile(
                    os.path.join(ctx3.instance_dir, "GameData", "kRPC", "KRPC.dll")))
                self.assertTrue(os.path.isfile(
                    os.path.join(ctx3.instance_dir, "GameData", "kRPC", "TestingTools.dll")),
                    "folder-sibling components re-install after the scoped delete")
            finally:
                provision.WORKTREE_ROOT, provision.CACHE_DIR, provision.STAGE_DIR = saved


class Sf9BuildTtSkipShellTests(unittest.TestCase):
    """SF9/S1: the BUILD-TT skip must gate on EVERY fresh input the shim links
    against, not just the cached-dll hash + kRPC source commit. The shim HintPaths
    into the kRPC release binaries (release-zip pin) AND the dev install's Managed
    reference DLLs (KSP version / buildID64), so a moved releaseZipSha256 pin OR a
    KSP version bump leaves the cached TestingTools.dll linked against stale refs
    and MUST rebuild. _build_testingtools is stubbed so no dotnet/git runs."""

    def _make(self, um, provision, *, prior_commit="KRPCCOMMIT", prior_zip="SHA_ZIP",
              prior_b64_matches=True):
        dev = os.path.join(um, "Kerbal Space Program")
        os.makedirs(dev, exist_ok=True)
        with open(os.path.join(dev, "buildID64.txt"), "wb") as fh:
            fh.write(b"build 777")
        # Module-owned git-source override: a dir carrying a .git subdir so
        # _ensure_git_source returns use-override WITHOUT any git clone/fetch.
        override = os.path.join(um, "krpc-src")
        os.makedirs(os.path.join(override, ".git"), exist_ok=True)
        cache = os.path.join(um, ".cache")
        os.makedirs(cache, exist_ok=True)
        tt_path = os.path.join(cache, "TestingTools.dll")
        with open(tt_path, "wb") as fh:
            fh.write(b"testingtools-shim-bytes")
        tt_sha = provision.sha256_file(tt_path)
        dev_b64 = provision.sha256_file(os.path.join(dev, "buildID64.txt"))
        pins = {"krpc": {"commit": "KRPCCOMMIT", "releaseZipSha256": "SHA_ZIP"},
                "testingtools": {}}
        ctx = provision.ProvisionContext(
            profile_name="t", pins=pins,
            profile={"instanceDir": "automation/test", "baseInstall": "Kerbal Space Program"},
            umbrella_root=um, dry_run=False, repair=False, parsek_dll_override=None,
            krpc_src_override=override)
        ctx.prior_complete = True
        ctx.prior_manifest = {
            "buildId64Sha256": dev_b64 if prior_b64_matches else "OLD_B64",
            "components": {
                "krpc": {"commit": prior_commit, "sha256": prior_zip},
                "testingtools": {"dllSha256": tt_sha}}}
        return ctx, cache

    def _run(self, provision, ctx, cache):
        built = {"called": False}
        saved_cache = provision.CACHE_DIR
        saved_build = provision._build_testingtools
        provision.CACHE_DIR = cache

        def _stub(*a, **k):
            built["called"] = True
        provision._build_testingtools = _stub
        try:
            provision.phase_build_tt(ctx, {"krpc": "KRPCCOMMIT"})
        finally:
            provision.CACHE_DIR = saved_cache
            provision._build_testingtools = saved_build
        return built["called"]

    def test_all_inputs_stable_skips_build(self):
        import provision
        with tempfile.TemporaryDirectory() as um:
            ctx, cache = self._make(um, provision)
            called = self._run(provision, ctx, cache)
            self.assertFalse(called, "stable inputs must SKIP the dotnet build")
            self.assertTrue(any("SF9 skip dotnet build" in l for l in ctx.log_lines))
            self.assertFalse(ctx.aborted)

    def test_moved_krpc_release_pin_forces_rebuild(self):
        import provision
        with tempfile.TemporaryDirectory() as um:
            ctx, cache = self._make(um, provision, prior_zip="OLD_ZIP_SHA")
            called = self._run(provision, ctx, cache)
            self.assertTrue(called, "a moved kRPC release-zip pin must rebuild")
            self.assertFalse(any("SF9 skip dotnet build" in l for l in ctx.log_lines))

    def test_bumped_dev_buildid64_forces_rebuild(self):
        import provision
        with tempfile.TemporaryDirectory() as um:
            ctx, cache = self._make(um, provision, prior_b64_matches=False)
            called = self._run(provision, ctx, cache)
            self.assertTrue(called, "a bumped dev buildID64 must rebuild")
            self.assertFalse(any("SF9 skip dotnet build" in l for l in ctx.log_lines))

    def test_moved_krpc_source_commit_forces_rebuild(self):
        import provision
        with tempfile.TemporaryDirectory() as um:
            ctx, cache = self._make(um, provision, prior_commit="OLDCOMMIT")
            called = self._run(provision, ctx, cache)
            self.assertTrue(called, "a retagged kRPC source commit must rebuild")
            self.assertFalse(any("SF9 skip dotnet build" in l for l in ctx.log_lines))


class Sf9MutableSurfaceStatTests(unittest.TestCase):
    """SF9/S2: the CLONE mutable-surface skip cannot trust buildID64.txt alone --
    a partially-deleted instance or a swapped stock Managed DLL leaves buildID64
    intact yet the copied surface corrupt, and VERIFY never re-hashes the stock
    Managed tree. The skip gate re-stats KSP_x64_Data/Managed (fileCount + bytes)
    and refuses to skip on any drift."""

    def test_stat_matches_pure(self):
        self.assertTrue(provlib.mutable_surface_stat_matches({"fileCount": 3, "bytes": 100}, 3, 100))

    def test_missing_recorded_stat_no_match(self):
        self.assertFalse(provlib.mutable_surface_stat_matches(None, 0, 0))
        self.assertFalse(provlib.mutable_surface_stat_matches({}, 0, 0))

    def test_count_or_size_drift_no_match(self):
        rec = {"fileCount": 3, "bytes": 100}
        self.assertFalse(provlib.mutable_surface_stat_matches(rec, 2, 100))  # deleted file
        self.assertFalse(provlib.mutable_surface_stat_matches(rec, 3, 99))   # resized file

    def _ctx(self, um):
        import provision
        os.makedirs(os.path.join(um, "Kerbal Space Program"), exist_ok=True)
        return provision.ProvisionContext(
            profile_name="t", pins={},
            profile={"instanceDir": "automation/test", "baseInstall": "Kerbal Space Program"},
            umbrella_root=um, dry_run=False, repair=False, parsek_dll_override=None)

    def _setup_instance(self, provision, ctx):
        b64 = os.path.join(ctx.instance_dir, "buildID64.txt")
        os.makedirs(os.path.dirname(b64), exist_ok=True)
        with open(b64, "wb") as fh:
            fh.write(b"build 999")
        # Fresh-source rule (item 10): the mutable-surface skip also gates on the DEV
        # install's current buildID64 (the surface is copied FROM there). Seed it equal
        # to the instance/recorded so the clean case still skips.
        dev_b64 = os.path.join(ctx.dev_install, "buildID64.txt")
        os.makedirs(os.path.dirname(dev_b64), exist_ok=True)
        with open(dev_b64, "wb") as fh:
            fh.write(b"build 999")
        managed = os.path.join(ctx.instance_dir, "KSP_x64_Data", "Managed")
        os.makedirs(managed, exist_ok=True)
        for n, data in (("Assembly-CSharp.dll", b"asmcs"), ("UnityEngine.dll", b"unity-bytes")):
            with open(os.path.join(managed, n), "wb") as fh:
                fh.write(data)
        ctx.prior_complete = True
        ctx.prior_manifest = {
            "buildId64Sha256": provision.sha256_file(b64),
            "mutableSurfaceManagedStat": provision._managed_stat_dict(ctx),
            "junctionTargets": {}}
        return managed

    def test_clean_instance_skips(self):
        import provision
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            self._setup_instance(provision, ctx)
            self.assertTrue(provision._clone_surface_skips(ctx, {}))

    def test_partial_deletion_forces_recopy(self):
        # The required S2 case: delete a Managed DLL, rerun -> must NOT skip.
        import provision
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            managed = self._setup_instance(provision, ctx)
            os.remove(os.path.join(managed, "UnityEngine.dll"))
            self.assertFalse(provision._clone_surface_skips(ctx, {}),
                             "a deleted Managed DLL must refuse the mutable-surface skip")
            self.assertTrue(any("Managed stat drift" in l for l in ctx.log_lines))

    def test_old_manifest_without_stat_no_skip(self):
        import provision
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            self._setup_instance(provision, ctx)
            del ctx.prior_manifest["mutableSurfaceManagedStat"]  # pre-S2 manifest
            self.assertFalse(provision._clone_surface_skips(ctx, {}),
                             "a manifest without the Managed stat must re-copy to arm the check")

    def test_dev_buildid64_bump_forces_recopy(self):
        # Item 10 fresh-source rule: a dev-side KSP version bump changes the dev
        # buildID64 while the instance still matches the OLD recorded hash. An
        # instance-vs-recorded-only gate would wrongly skip and never re-propagate the
        # new KSP; the fresh-source gate must refuse the skip.
        import provision
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            self._setup_instance(provision, ctx)
            # Bump ONLY the dev install's buildID64 (instance + recorded stay "build 999").
            with open(os.path.join(ctx.dev_install, "buildID64.txt"), "wb") as fh:
                fh.write(b"build 1000")
            self.assertFalse(provision._clone_surface_skips(ctx, {}),
                             "a bumped dev buildID64 must refuse the mutable-surface skip")
            self.assertTrue(any("dev buildID64 changed" in l for l in ctx.log_lines))


class Sf9DevModSourceGateTests(unittest.TestCase):
    """SF9/S3: the dev-sourced-mod skip must gate on the FRESH dev-source tree-hash
    (dev-source == recorded == instance), not instance-vs-manifest alone. A
    dev-side mod update must re-copy; an unchanged one must skip. Drives the real
    phase_clone (junctions are Windows-only)."""

    def _setup(self, um, provision):
        dev = os.path.join(um, "Kerbal Space Program")
        os.makedirs(os.path.join(dev, "GameData", "Squad"), exist_ok=True)
        os.makedirs(os.path.join(dev, "GameData", "SquadExpansion"), exist_ok=True)
        with open(os.path.join(dev, "buildID64.txt"), "wb") as fh:
            fh.write(b"build 12345")
        with open(os.path.join(dev, "KSP_x64.exe"), "wb") as fh:
            fh.write(b"MZfakeexe")
        modsrc = os.path.join(dev, "GameData", "MyMod")
        os.makedirs(modsrc, exist_ok=True)
        with open(os.path.join(modsrc, "MyMod.dll"), "wb") as fh:
            fh.write(b"mymod-v1")
        pins = {"kspVersion": "1.12.5"}
        profile = {"instanceDir": "automation/test", "baseInstall": "Kerbal Space Program",
                   "stackComponents": ["parsek"], "devSourcedMods": ["MyMod"]}
        return dev, modsrc, pins, profile

    def _ctx(self, provision, um, pins, profile):
        return provision.ProvisionContext(
            profile_name="stock", pins=pins, profile=profile, umbrella_root=um,
            dry_run=False, repair=False, parsek_dll_override=None)

    def _prior_from(self, provision, ctx, dev_status):
        b64 = os.path.join(ctx.instance_dir, "buildID64.txt")
        return {"buildId64Sha256": provision.sha256_file(b64),
                "mutableSurfaceManagedStat": provision._managed_stat_dict(ctx),
                "junctionTargets": {}, "devSourcedMods": dict(dev_status),
                "components": {}}

    def test_touched_source_recopies_untouched_skips(self):
        import provision
        if os.name != "nt":
            self.skipTest("directory junctions are Windows-only")
        with tempfile.TemporaryDirectory() as um:
            dev, modsrc, pins, profile = self._setup(um, provision)
            saved = provision.CACHE_DIR
            provision.CACHE_DIR = os.path.join(um, ".cache")
            try:
                # Run 1: seed (no prior manifest -> full copy).
                ctx1 = self._ctx(provision, um, pins, profile)
                _, dev_status1 = provision.phase_clone(ctx1)
                if ctx1.aborted and "EC-8" in ctx1.abort_reason:
                    self.skipTest("junction creation unavailable in this environment")
                self.assertFalse(ctx1.aborted, ctx1.abort_reason)
                v1 = dev_status1["MyMod"]

                # Touch the DEV source -> the fresh-source gate must RE-COPY even
                # though the instance still matches the old recorded hash.
                with open(os.path.join(modsrc, "MyMod.dll"), "wb") as fh:
                    fh.write(b"mymod-v2-CHANGED")
                ctx2 = self._ctx(provision, um, pins, profile)
                ctx2.prior_complete = True
                ctx2.prior_manifest = self._prior_from(provision, ctx2, dev_status1)
                _, dev_status2 = provision.phase_clone(ctx2)
                self.assertFalse(ctx2.aborted, ctx2.abort_reason)
                self.assertNotEqual(dev_status2["MyMod"], v1,
                                    "a touched dev source must re-copy the new bytes")
                self.assertFalse(any("SF9 skipped" in l and "dev-sourced" in l
                                     for l in ctx2.log_lines),
                                 "a touched dev source must NOT log a dev-mod skip")

                # Re-run with the source now unchanged -> skip.
                ctx3 = self._ctx(provision, um, pins, profile)
                ctx3.prior_complete = True
                ctx3.prior_manifest = self._prior_from(provision, ctx3, dev_status2)
                _, dev_status3 = provision.phase_clone(ctx3)
                self.assertFalse(ctx3.aborted, ctx3.abort_reason)
                self.assertEqual(dev_status3["MyMod"], dev_status2["MyMod"])
                self.assertTrue(any("SF9 skipped" in l and "dev-sourced" in l
                                    for l in ctx3.log_lines),
                                "an unchanged dev source must skip the re-copy")
            finally:
                provision.CACHE_DIR = saved


class Sf9PriorProvisionFenceTests(unittest.TestCase):
    """N2: the abort-then-rerun fence. _load_prior_provision_state must only trust
    on-disk state (prior_complete=True) when a manifest is present AND there is no
    .provision-incomplete marker; a present marker or an unreadable manifest leaves
    prior_complete False so the heavy phases re-provision from scratch."""

    def _ctx(self, um):
        import provision
        os.makedirs(os.path.join(um, "Kerbal Space Program"), exist_ok=True)
        return provision.ProvisionContext(
            profile_name="t", pins={},
            profile={"instanceDir": "automation/test", "baseInstall": "Kerbal Space Program"},
            umbrella_root=um, dry_run=False, repair=False, parsek_dll_override=None)

    def _write_manifest(self, provision, ctx, text):
        os.makedirs(ctx.parsek_gamedata, exist_ok=True)
        with open(os.path.join(ctx.parsek_gamedata, "provision-manifest.json"),
                  "w", encoding="utf-8") as fh:
            fh.write(text)

    def test_clean_manifest_no_marker_is_complete(self):
        import provision
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            self._write_manifest(provision, ctx, '{"schema": 1}')
            provision._load_prior_provision_state(ctx)
            self.assertTrue(ctx.prior_complete)
            self.assertEqual(ctx.prior_manifest, {"schema": 1})

    def test_marker_present_forces_incomplete(self):
        import provision
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            self._write_manifest(provision, ctx, '{"schema": 1}')
            with open(provision._incomplete_marker_path(ctx), "w", encoding="utf-8") as fh:
                fh.write("provisioning in progress\n")
            provision._load_prior_provision_state(ctx)
            self.assertFalse(ctx.prior_complete,
                             "a present .provision-incomplete marker must force a full re-provision")
            self.assertEqual(ctx.prior_manifest, {"schema": 1},
                             "the manifest is still parsed even when incomplete")

    def test_unreadable_manifest_forces_incomplete(self):
        import provision
        with tempfile.TemporaryDirectory() as um:
            ctx = self._ctx(um)
            self._write_manifest(provision, ctx, "{not valid json")
            provision._load_prior_provision_state(ctx)
            self.assertFalse(ctx.prior_complete)
            self.assertIsNone(ctx.prior_manifest)
            self.assertTrue(any("prior manifest unreadable" in l for l in ctx.log_lines),
                            "the unreadable-manifest except branch must warn")


class PinStableKrpcMechjebCommitTests(unittest.TestCase):
    """N1: _install_pin_stable for krpc_mechjeb gates on BOTH the tag and the
    pinned commit (the tag is mutable). A tag-only match is no longer stable."""

    def _ctx(self, prior, pin):
        import provision
        ctx = provision.ProvisionContext(
            profile_name="t", pins={"krpc_mechjeb": pin},
            profile={}, umbrella_root=".", dry_run=True, repair=False, parsek_dll_override=None)
        ctx.prior_manifest = {"components": {"krpc_mechjeb": prior}}
        return ctx

    def test_tag_and_commit_match_stable(self):
        import provision
        ctx = self._ctx({"tag": "v0.7.1", "commit": "C1"}, {"tag": "v0.7.1", "commit": "C1"})
        self.assertTrue(provision._install_pin_stable(ctx, "krpc_mechjeb"))

    def test_moved_commit_not_stable(self):
        import provision
        ctx = self._ctx({"tag": "v0.7.1", "commit": "OLD"}, {"tag": "v0.7.1", "commit": "NEW"})
        self.assertFalse(provision._install_pin_stable(ctx, "krpc_mechjeb"))

    def test_tag_match_but_no_commit_not_stable(self):
        import provision
        ctx = self._ctx({"tag": "v0.7.1"}, {"tag": "v0.7.1"})
        self.assertFalse(provision._install_pin_stable(ctx, "krpc_mechjeb"))


if __name__ == "__main__":
    unittest.main()
