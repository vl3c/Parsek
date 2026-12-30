using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Which mods are gameplay mods, and which of them a game is open to (multiplayer R1-28).</summary>
    [Collection("Sequential")]
    public class RaceModsTests : IDisposable
    {
        private readonly string gameData = Path.Combine(Path.GetTempPath(), "parsek-mods-" + Guid.NewGuid().ToString("N"));
        private readonly List<string> log = new List<string>();

        public RaceModsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            if (Directory.Exists(gameData))
                Directory.Delete(gameData, true);
        }

        /// <summary>Two gameplay mods, one with a part, and one that is only for the eye.</summary>
        internal static List<RaceInstalledMod> Installed()
        {
            return new List<RaceInstalledMod>
            {
                new RaceInstalledMod { FolderName = "CommunityTechTree", Title = "Community Tech Tree", Version = "3.4.4", IsGameplay = true },
                new RaceInstalledMod { FolderName = "MechJeb2", Title = "MechJeb 2", Version = "2.14.3.0", IsGameplay = true, Parts = 1 },
                new RaceInstalledMod { FolderName = "Scatterer", Title = "Scatterer", Version = "?" },
            };
        }

        private static List<RaceGameMod> Ticked(params string[] folders)
        {
            return folders.Select(f => new RaceGameMod { FolderName = f, Title = RaceModCatalog.TitleOf(f), Version = "1.0" }).ToList();
        }

        [Theory]
        [InlineData("MechJeb2/Parts/a/part.cfg", "MechJeb2")]
        [InlineData("UmbraSpaceIndustries/LifeSupport/x.cfg", "UmbraSpaceIndustries/LifeSupport")]
        [InlineData("UmbraSpaceIndustries/readme.cfg", "UmbraSpaceIndustries")]
        [InlineData("ModuleManager.4.2.3.dll", "ModuleManager")]
        [InlineData("Tool-v1.2.dll", "Tool")]
        [InlineData("tweak.cfg", "tweak")]
        [InlineData("/Squad\\Parts/x", "Squad")]
        [InlineData("", null)]
        public void AModIsItsFolder(string path, string folder)
        {
            Assert.Equal(folder, RaceModCatalog.FolderOf(path));
        }

        [Theory]
        [InlineData("squad", "Stock")]
        [InlineData("Parsek", "Stock")]
        [InlineData("ModuleManager", "Library")]
        [InlineData("B9PartSwitch", "Library")]
        [InlineData("ReStockPlus", "Visual")]
        [InlineData("KSPCommunityFixes", "Helper")]
        [InlineData("mechjeb2", "Gameplay")]
        [InlineData("RemoteTech", "Gameplay")]
        [InlineData("Strategia", "Gameplay")]
        [InlineData("Trajectories", "Gameplay")]
        [InlineData("KerbalEngineer", "Helper")]
        [InlineData("Scatterer", "Visual")]
        [InlineData("EnvironmentalVisualEnhancements", "Visual")]
        [InlineData("AstronomersVisualPack", "Visual")]
        [InlineData("ParallaxContinued", "Visual")]
        [InlineData("REPOSoftTech/ResearchBodies", "Gameplay")]
        [InlineData("Nereid/FinalFrontier", "Helper")]
        [InlineData("BluedogDB", "Unknown")]
        [InlineData(null, "Unknown")]
        public void TheCatalogueKnowsTheOnesThatNeedNoLook(string folder, string kind)
        {
            Assert.Equal(kind, RaceModCatalog.KindOf(folder).ToString());
        }

        /// <summary>Mods that change a flight or a career, most of them without a part or a config that tells.</summary>
        [Theory]
        [InlineData("TRP-Hire", "TRP-Hire")]
        [InlineData("CrewManifest", "Crew Manifest")]
        [InlineData("ShipManifest", "Ship Manifest")]
        [InlineData("REPOSoftTech/DeepFreeze", "DeepFreeze")]
        [InlineData("UmbraSpaceIndustries/LifeSupport", "USI Life Support")]
        [InlineData("MonthlyBudgets", "Monthly Budgets")]
        [InlineData("Bureaucracy", "Bureaucracy")]
        [InlineData("StateFunding", "State Funding")]
        [InlineData("ReStrategia", "ReStrategia")]
        [InlineData("BonVoyage", "Bon Voyage")]
        [InlineData("BackgroundResourceProcessing", "Background Resource Processing")]
        [InlineData("SpaceWeatherAndAtmosphericOrbitalDecay", "Space Weather and Atmospheric Orbital Decay")]
        public void AModThatIsOnlyAPlugin_IsOnTheCreatorsPage(string folder, string title)
        {
            string plugins = Path.Combine(gameData, folder.Replace('/', Path.DirectorySeparatorChar), "Plugins");
            Directory.CreateDirectory(plugins);
            File.WriteAllText(Path.Combine(plugins, "Some.dll"), "");

            RaceInstalledMod mod = Assert.Single(RaceModProbe.ReadFolder(gameData, new Dictionary<string, int>(), new HashSet<string>(), false, f => null));

            Assert.True(mod.IsGameplay);
            Assert.Equal(folder, mod.FolderName);
            Assert.Equal(title, mod.Title);
        }

        [Theory]
        [InlineData("PART\n{\nname = a\n}", true)]
        [InlineData("@PART[*]:NEEDS[X]\n{\nMODULE { name = Glow }\n}", false)]
        [InlineData("+PART[fuelTank]:FINAL { }", true)]
        [InlineData("@TechTree:FOR[Mod]\n{\n}", true)]
        [InlineData("// PART\n// {\n// }\n", false)]
        [InlineData("SCATTER\n{\n PART { }\n}", false)]
        [InlineData("RESOURCE_DEFINITION{name=x}", true)]
        [InlineData("EXPERIMENT_DEFINITION\n\n{\n}", true)]
        [InlineData("@Kopernicus:AFTER[Kopernicus]\n{\n @Body[Kerbin] { }\n}", true)]
        [InlineData("Kopernicus\n{\n Cache = 1\n}", false)]
        [InlineData("PARTUPGRADE { } }}}", true)]
        [InlineData("", false)]
        public void AConfigSaysWhetherItsModIsOne(string text, bool gameplay)
        {
            Assert.Equal(gameplay, RaceModCatalog.HoldsGameplayConfig(text));
        }

        [Theory]
        [InlineData("{\"NAME\":\"Big Tanks\",\"VERSION\":\"1.4\"}", "Big Tanks", "1.4")]
        [InlineData("{ \"NAME\": \"A\", \"VERSION\": { \"MAJOR\": 2, \"MINOR\": 0, \"PATCH\": \"7\" }, \"KSP_VERSION\": \"1.12.5\" }", "A", "2.0.7")]
        [InlineData("{\"NAME\":\"A\",\"KSP_VERSION\":\"1.12.5\"}", "A", null)]
        public void AVersionFile(string text, string title, string version)
        {
            string foundTitle, foundVersion;
            Assert.Equal(version != null, RaceModCatalog.TryReadVersion(text, out foundTitle, out foundVersion));
            Assert.Equal(title, foundTitle);
            Assert.Equal(version, foundVersion);
        }

        private void Write(string path, string text = "")
        {
            string full = Path.Combine(gameData, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllText(full, text);
        }

        [Fact]
        public void TheInstallIsReadFromItsFolders()
        {
            Write("Squad/Parts/a.cfg", "PART { }");
            Write("ModuleManager.4.2.3.dll");
            Write("Scatterer/x.cfg", "PART { }");
            Write("NearFutureElectrical/NearFutureElectrical.version", "{\"NAME\":\"Near Future Electrical\",\"VERSION\":\"1.2.3\"}");
            Write("NearFutureElectrical/Bundled/Other.version", "{\"NAME\":\"Other\",\"VERSION\":\"9\"}");
            Write("PatchOnly/deep/tree.cfg", "@TechTree { }");
            Write("PluginOnly/Plugins/PluginOnly.dll");
            Write("PluginOnly/PluginData/a.cfg", "PART { }");
            Write("UmbraSpaceIndustries/LifeSupport/a.dll");
            Write("UmbraSpaceIndustries/Konstruction/a.cfg", "PART { }");
            Write("MechJeb2/Plugins/MechJeb2.dll");
            Write("loose.cfg", "RESOURCE_DEFINITION { }");
            Write("PluginData/x.cfg", "PART { }");
            Write("readme.txt");
            var parts = new Dictionary<string, int> { { "NearFutureElectrical", 40 }, { "MechJeb2", 1 } };
            List<RaceInstalledMod> mods = RaceModProbe.ReadFolder(gameData, parts, new string[0], false,
                folder => folder == "MechJeb2" ? "2.14.3.0" : null);

            Assert.Equal(new[]
            {
                "Konstruction ? 0", "loose ? 0", "MechJeb 2 2.14.3.0 1", "Near Future Electrical 1.2.3 40", "PatchOnly ? 0", "USI Life Support ? 0",
            }, mods.Where(m => m.IsGameplay).Select(m => m.Title + " " + m.Version + " " + m.Parts));
            Assert.Equal(new[] { "ModuleManager", "PluginOnly", "Scatterer" }, mods.Where(m => !m.IsGameplay).Select(m => m.FolderName));
            Assert.DoesNotContain(mods, m => m.IsTestTool);
            Assert.Contains(log, l => l.Contains("[Race] Mods read: mods=9 gameplay=6 unknown=1 filesRead=") && l.Contains(" filesUnread=0 "));

            // What the database holds decides without a file, and the automation has its own MechJeb.
            mods = RaceModProbe.ReadFolder(gameData, parts, new[] { "PluginOnly" }, true, folder => null);
            Assert.True(mods.Single(m => m.FolderName == "PluginOnly").IsGameplay);
            Assert.Equal("MechJeb2", mods.Single(m => m.IsTestTool).FolderName);
        }

        [Fact]
        public void AFileThatCannotBeRead_IsPassedOver()
        {
            Write("SomeMod/a.cfg", "PART { }");
            using (new FileStream(Path.Combine(gameData, "SomeMod/a.cfg"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                List<RaceInstalledMod> mods = RaceModProbe.ReadFolder(gameData, new Dictionary<string, int>(), new string[0], false, f => null);
                Assert.False(Assert.Single(mods).IsGameplay);
            }
            Assert.Contains(log, l => l.Contains("filesRead=1 filesUnread=1"));
        }

        [Fact]
        public void TheCheckIsTheGamesList()
        {
            List<RaceInstalledMod> here = Installed();
            Assert.Null(RaceModCheck.Check(Ticked("communitytechtree", "MECHJEB2"), here));
            Assert.Equal("mods-missing Kerbalism", RaceModCheck.Check(Ticked("Kerbalism"), here));
            Assert.Equal("mods-not-allowed MechJeb 2", RaceModCheck.Check(Ticked("CommunityTechTree"), here));
            Assert.Equal("mods-not-allowed Community Tech Tree, MechJeb 2", RaceModCheck.Check(Ticked(), here));
            Assert.Null(RaceModCheck.Check(Ticked(), here.FindAll(m => !m.IsGameplay)));
            // A visual mod the creator somehow named is still only asked for by its name.
            Assert.Null(RaceModCheck.Check(Ticked("CommunityTechTree", "MechJeb2", "Scatterer"), here));
            here[1].IsTestTool = true;
            Assert.Null(RaceModCheck.Check(Ticked("CommunityTechTree"), here));
            Assert.Equal("This game needs mods you do not have: Kerbalism. Install them and restart KSP.",
                RaceSetupText.ForReason("mods-missing Kerbalism"));
            Assert.Equal(new[] { "Community Tech Tree 1.0 (here 3.4.4)" }, RaceModCheck.OtherVersions(Ticked("CommunityTechTree", "Kerbalism"), here));
        }

        [Fact]
        public void ManyNames_AreCounted()
        {
            string reason = RaceModCheck.Check(Enumerable.Range(1, 30).Select(i => new RaceGameMod { FolderName = "m" + i, Title = "Mod<b> " + i, Version = "?" }).ToList(),
                new RaceInstalledMod[0]);
            Assert.StartsWith("mods-missing ", reason);
            Assert.EndsWith(" more", reason);
            Assert.DoesNotContain("<", reason);
            Assert.True(reason.Length < 200, reason);
        }
    }

    /// <summary>The content table a game with gameplay mods brings (multiplayer R1-28).</summary>
    [Collection("Sequential")]
    public class RaceGameTableTests : IDisposable
    {
        private readonly List<string> log = new List<string>();
        private readonly InMemoryRaceFolder shared = new InMemoryRaceFolder();
        private readonly RaceContentSeen seen = SyntheticRaceContent.Seen();

        public RaceGameTableTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = log.Add;
            RaceContentTables.ResetGamesForTesting();
        }

        public void Dispose()
        {
            RaceContentTables.ResetGamesForTesting();
            RaceContentTables.ExtraForTesting = null;
            ParsekLog.ResetTestOverrides();
        }

        internal static byte[] Bytes(RaceContentSeen seen, params string[] folders)
        {
            return RaceGameTable.Build(SyntheticRaceContent.Table(), seen, SyntheticRaceContent.World(),
                RaceModsTests.Installed().Where(m => folders.Contains(m.FolderName)).ToArray());
        }

        private static RaceContentTable Read(byte[] bytes)
        {
            RaceContentTable table;
            string reason, id = RaceGameTable.IdOf(bytes);
            Assert.True(RaceContentTables.AddGame(id, bytes, out reason), reason);
            Assert.True(RaceContentTables.IsKnown(id));
            Assert.True(RaceContentTables.TryGet(id, out table));
            Assert.Equal(id, table.Id);
            return table;
        }

        private static RaceSeenPart Part(string name, string folder, string node, string config, float cost = 100)
        {
            return new RaceSeenPart
            {
                Name = name, Title = "The " + name, FolderName = folder, Node = node, EntryCost = 10,
                Values = GameplayFingerprint.Read(SyntheticRaceContent.Cfg(config), cost),
            };
        }

        private RaceContentDiff Compare(RaceContentTable table, RaceContentSeen of)
        {
            return RaceContentCheck.Compare(table, of, "CAREER", false, new[] { "making-history", "breaking-ground" });
        }

        [Fact]
        public void TheCreatorsOwnKsp_IsTheGames()
        {
            // A mod moves a stock part, adds a node, and names a part and a node as no line can hold them.
            seen.Nodes.Add(new RaceTechNode { Id = "deep", Cost = "1000", HideEmpty = true, Parents = new[] { "heavy" } });
            seen.Parts.Single(p => p.Name == "rtg").Node = "deep";
            seen.Parts.Add(Part("big|tank", "MechJeb2", "deep", "mass = 2; RESOURCE { name = LiquidFuel; maxAmount = 999 }"));
            seen.Parts.Add(Part("tank.copy", "Squad", "general", "mass = 2"));
            seen.Parts.Add(Part("glow.lamp", "Scatterer", "general", "mass = 2"));

            RaceContentTable table = Read(Bytes(seen, "MechJeb2"));
            RaceContentDiff diff = Compare(table, seen);
            Assert.True(!diff.Any, string.Join("; ", diff.Differences.Select(d => d.What + ":" + d.Id)));
            Assert.Empty(diff.Changed);
            Assert.Equal("MechJeb2 MechJeb 2 2.14.3.0", string.Join(" ", table.Mods.Select(m => m.FolderName + " " + m.Title + " " + m.Version)));
            foreach (string name in new[] { "mumech.box", "big|tank", "tank.copy" })
                Assert.Equal(RaceContentTable.GameSet, table.CountedPart(name, new string[0]).Set);
            Assert.Null(table.CountedPart("glow.lamp", new string[0]));
            Assert.Null(table.CountedPart("rotor", new string[0]));
            Assert.NotNull(table.CountedPart("rotor", new[] { "breaking-ground" }));
            // The same KSP makes the same table.
            Assert.Equal(table.Id, RaceGameTable.IdOf(Bytes(seen, "MechJeb2")));
        }

        /// <summary>A rival with ReStock, whose stock parts are others than the creator's, and still count.</summary>
        [Theory]
        [InlineData("restock")]
        [InlineData("restock-plus")]
        public void VisualModsNeverMatter(string source)
        {
            RaceContentTable table = Read(Bytes(seen, "MechJeb2"));
            RaceContentDiff diff = Compare(table, SyntheticRaceContent.Seen(source));
            Assert.True(!diff.Any, string.Join("; ", diff.Differences.Select(d => d.What + ":" + d.Id)));
            // And the other way: the creator's glow is no one else's duty.
            diff = Compare(Read(Bytes(SyntheticRaceContent.Seen(source), "MechJeb2")), seen);
            Assert.True(!diff.Any, string.Join("; ", diff.Differences.Select(d => d.What + ":" + d.Id)));
        }

        /// <summary>
        /// The creator has no Breaking Ground, and one of the game's mods changes its parts. A rival with it plays the same
        /// game and scores with them: what the mod makes of them stands in no file (owner, 2026-12-30).
        /// </summary>
        [Fact]
        public void AnExpansionTheCreatorDoesNotHave_CountsAsItIs()
        {
            seen.Parts.RemoveAll(p => p.Name == "rotor");
            RaceContentTable table = Read(Bytes(seen, "MechJeb2"));
            Assert.Empty(table.Parts["rotor"].Versions);
            Assert.NotEmpty(table.Parts["liquidEngineT91"].Versions);
            RaceContentSeen rival = SyntheticRaceContent.Seen();
            RaceSeenPart rotor = rival.Parts.Single(p => p.Name == "rotor");
            rotor.Node = "start";
            rotor.EntryCost = 1;
            RaceContentDiff diff = Compare(table, rival);
            Assert.False(diff.Any, RaceSetupText.Describe(diff));
            Assert.Empty(diff.Changed);
            Assert.NotNull(table.CountedPart("rotor", RacePartSets.OfNewRace));
            // Any other part of the game is still held to the creator's.
            rival.Parts.Single(p => p.Name == "rtg").EntryCost = 1;
            Assert.Equal(new[] { "rtg" }, Compare(table, rival).Changed);
        }

        // catches: a part of the base game that a mod took off the creator's install, held to nothing for the others
        [Fact]
        public void ABasePartTheCreatorDoesNotHave_IsHeldToKspsOwnValues()
        {
            seen.Parts.RemoveAll(p => p.Name == "rtg");
            RaceContentTable table = Read(Bytes(seen, "MechJeb2"));
            Assert.Equal(RaceContentTable.BaseSet, table.Parts["rtg"].Set);
            RaceContentSeen rival = SyntheticRaceContent.Seen();
            Assert.Empty(Compare(table, rival).Changed);
            rival.Parts.Single(p => p.Name == "rtg").EntryCost = 1;
            Assert.Equal(new[] { "rtg" }, Compare(table, rival).Changed);
        }

        [Fact]
        public void AChangedCopyOfAMod_IsADifferenceFromTheGame()
        {
            RaceContentTable table = Read(Bytes(seen, "MechJeb2"));
            RaceContentSeen rival = SyntheticRaceContent.Seen();
            rival.Parts.RemoveAll(p => p.Name == "mumech.box");
            Assert.False(Compare(table, rival).Any);
            rival.Parts.Add(Part("mumech.box", "MechJeb2", "general", "mass = 0.5; MODULE { name = ModMechJeb }"));
            RaceContentDiff diff = Compare(table, rival);
            Assert.Equal("The mumech.box has other values than in this game.", RaceSetupText.Describe(diff));
            Assert.Equal(new[] { "mumech.box" }, diff.Changed);
        }

        [Fact]
        public void TheShippedTables_TakeNoModAndNoPartOfOne()
        {
            string text = File.ReadAllText(Path.Combine(SyntheticRaceContent.Folder, "synthetic", "table.cfg"));
            RaceContentTable table;
            string reason;
            Assert.False(RaceContentTable.TryParse(Encoding.UTF8.GetBytes(text + "\nmod = A|A|1\n"), out table, out reason));
            Assert.Equal("bad:mod=A|A|1", reason);
            Assert.False(RaceContentTable.TryParse(Encoding.UTF8.GetBytes(text + "\npart = x|game\n"), out table, out reason));
            Assert.Equal("bad:part=x|game", reason);

            // A made-up table can have as many mods as lines.
            string mods = string.Concat(Enumerable.Range(0, RaceContentTable.MostMods + 5).Select(i => "\nmod = A" + i + "|A|1"));
            Assert.False(RaceContentTable.TryParse(Encoding.UTF8.GetBytes(text + mods + "\n"), RaceGameTable.MaxLines, true, out table, out reason));
            Assert.Equal("bad:mod=A" + RaceContentTable.MostMods + "|A|1", reason);
        }

        [Fact]
        public void ATableThatIsNotTheOneItsIdNames_IsRefused()
        {
            byte[] bytes = Bytes(seen, "MechJeb2");
            string id = RaceGameTable.IdOf(bytes), reason;
            Assert.StartsWith("game-", id);
            byte[] more = bytes.Concat(Encoding.UTF8.GetBytes("mod = Cheat|Cheat|1\r\n")).ToArray();
            Assert.False(RaceContentTables.AddGame(id, more, out reason));
            Assert.Equal("other-bytes", reason);
            // The first line is behind no hash, so it has to say the same.
            byte[] renamed = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("id = " + id, "id = race-content-1"));
            Assert.False(RaceContentTables.AddGame(id, renamed, out reason));
            Assert.Equal("other-bytes", reason);
            Assert.False(RaceContentTables.AddGame(id, new byte[0], out reason));
            Assert.False(RaceContentTables.IsKnown(id));
        }

        /// <summary>What the parts window, the export and a rival's import all ask (<see cref="UncountedParts"/>).</summary>
        [Fact]
        public void APartOfATickedMod_Scores()
        {
            RaceContentTable table = Read(Bytes(seen, "MechJeb2")), shipped = SyntheticRaceContent.Table();
            var flown = new[] { new FlownPart { Name = "mumech.box" }, new FlownPart { Name = "probeCore" } };
            List<FlownPart> uncounted, changed;
            UncountedParts.Classify(flown, table, new string[0], new string[0], out uncounted, out changed);
            Assert.Empty(uncounted);
            Assert.Empty(changed);
            UncountedParts.Classify(flown, shipped, new string[0], new string[0], out uncounted, out changed);
            Assert.Equal("mumech.box", Assert.Single(uncounted).Name);
        }
    }

    /// <summary>A game with gameplay mods made, joined and refused (multiplayer R1-28).</summary>
    [Collection("Sequential")]
    public class RaceModdedGameTests : IDisposable
    {
        private readonly List<string> log = new List<string>();
        private readonly InMemoryRaceFolder shared = new InMemoryRaceFolder();

        public RaceModdedGameTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = log.Add;
            RaceContentTables.ResetGamesForTesting();
        }

        public void Dispose()
        {
            RaceContentTables.ExtraForTesting = null;
            RaceContentTables.ResetGamesForTesting();
            ParsekLog.ResetTestOverrides();
        }

        internal static RaceInstall Install()
        {
            RaceInstall install = RaceCreatePlanTests.Install();
            install.Mods = RaceModsTests.Installed();
            install.ReadContent = () => SyntheticRaceContent.Seen();
            install.ReadWorld = SyntheticRaceContent.World;
            return install;
        }

        /// <summary>As <see cref="ContentProbe.DiffFor(RaceLink, bool)"/> has it for an install like the creator's.</summary>
        private static RaceContentDiff Diff(RaceSavePlan plan, RaceInstall install)
        {
            return RaceContentCheck.WithMods(RaceContentDiff.None, RaceModCheck.ModsOf(plan.Link.ContentTableId), install.Mods);
        }

        private static string TryPlan(out RaceCreatePlan plan, RaceInstall install, bool allow, params string[] mods)
        {
            RaceCreateRequest request = RaceCreatePlanTests.Request();
            request.Mods = mods;
            request.AllowUnscoredPlay = allow;
            string reason;
            Assert.Equal(RaceCreatePlan.TryBuild(request, install, out plan, out reason), reason == null);
            return reason;
        }

        private RaceCreatePlan Create(bool allow = true)
        {
            RaceCreatePlan plan;
            Assert.Null(TryPlan(out plan, Install(), allow, "CommunityTechTree", "mechjeb2"));
            string reason;
            Assert.True(ParsekRaceSetup.Run(plan, new RaceSetupRunTests.FakeSave(), shared, out reason), reason);
            RaceContentTables.ResetGamesForTesting();
            shared.Writes.Clear();
            return plan;
        }

        private static string TryJoin(InMemoryRaceFolder shared, RaceInstall install, out RaceJoinPlan plan, string startOver = null, string name = "Eve")
        {
            plan = null;
            RaceJoinView view;
            string reason;
            RaceJoinRequest request = startOver == null ? RaceJoinPlanTests.Request(name)
                : new RaceJoinRequest { SharedFolderPath = "C:\\Sync\\Race", StartOverPlayerId = startOver };
            bool ok = RaceJoinView.TryRead(shared, out view, out reason)
                && RaceJoinPlan.TryBuild(request, view, install, name => false, out plan, out reason);
            Assert.Equal(ok, reason == null);
            return reason;
        }

        [Fact]
        public void TheTableGoesOutBeforeTheRaceFile_AndIntoTheSave()
        {
            RaceCreatePlan plan;
            Assert.Null(TryPlan(out plan, Install(), true, "CommunityTechTree", "MechJeb2"));
            var save = new RaceSetupRunTests.FakeSave();
            string reason;
            Assert.True(ParsekRaceSetup.Run(plan, save, shared, out reason), reason);
            Assert.Equal(new[] { plan.SharedPlayerPath, "content.cfg", "race.cfg" }, shared.Writes);
            Assert.Equal(shared.Files["content.cfg"], save.Folder.Files["content.cfg"]);
            string id = RaceGameTable.IdOf(plan.ContentFile);
            Assert.Equal(id, plan.Link.ContentTableId);
            Assert.Equal(id, RaceCreatePlanTests.Parse(plan.RaceFile).GetValue("contentTableId"));
            Assert.EndsWith(" mods=CommunityTechTree,MechJeb2", plan.LogTail);
        }

        [Fact]
        public void ACreateThatFails_TakesTheTableBack()
        {
            RaceCreatePlan plan;
            Assert.Null(TryPlan(out plan, Install(), true, "CommunityTechTree", "MechJeb2"));
            shared.FailWriteTo = "race.cfg";
            string reason;
            Assert.False(ParsekRaceSetup.Run(plan, new RaceSetupRunTests.FakeSave(), shared, out reason));
            Assert.True(shared.Undone);
        }

        /// <summary>Only the automation can leave mods out; a strict game holds for its creator too.</summary>
        [Fact]
        public void AModLeftOut_RefusesAStrictGame()
        {
            const bool allow = false;
            RaceCreatePlan plan;
            Assert.Equal("mods-not-allowed MechJeb 2", TryPlan(out plan, Install(), allow, "CommunityTechTree"));
            Assert.Equal("mods-not-allowed Community Tech Tree, MechJeb 2", TryPlan(out plan, Install(), allow));
        }

        /// <summary>He is asked, as every other player with a mod too many, and scores nothing meanwhile.</summary>
        [Fact]
        public void EveryModLeftOut_IsAskedInARelaxedGame()
        {
            RaceContentTables.ExtraForTesting = SyntheticRaceContent.Table(RaceContentTables.CurrentId);
            RaceCreatePlan plan;
            Assert.Null(TryPlan(out plan, Install(), true));
            string asked = null, reason;
            Assert.False(ParsekRaceSetup.Run(plan, new RaceSetupRunTests.FakeSave(), shared, out reason, Diff(plan, Install()), text =>
            {
                asked = text;
                return false;
            }));
            Assert.Equal("content-not-confirmed", reason);
            Assert.Empty(shared.Writes);
            Assert.Contains("You have gameplay mods that are not in this game: Community Tech Tree, MechJeb 2.", asked);
            Assert.Contains("none of your flights score until", asked);
        }

        /// <summary>
        /// Only the automation can name some of the mods. The table would hold what the others did, and nobody with exactly the named ones could score. A node it
        /// only adds is no difference to the shipped table, and what it did to a named mod's part shows nowhere.
        /// </summary>
        [Theory]
        [InlineData("moved part")]
        [InlineData("added node")]
        [InlineData("nothing seen")]
        public void AModLeftOutBesideANamedOne_CannotBeToldApart(string what)
        {
            RaceContentTables.ExtraForTesting = SyntheticRaceContent.Table(RaceContentTables.CurrentId);
            RaceInstall install = Install();
            RaceContentSeen seen = SyntheticRaceContent.Seen();
            if (what == "moved part")
                seen.Parts.Single(p => p.Name == "rtg").Node = "start";
            else if (what == "added node")
                seen.Nodes.Add(new RaceTechNode { Id = "deep", Cost = "1000", Parents = new[] { "heavy" } });
            install.ReadContent = () => seen;
            RaceCreatePlan plan;
            string reason = TryPlan(out plan, install, true, "CommunityTechTree");
            Assert.Equal("mods-not-allowed MechJeb 2", reason);
            Assert.Null(TryPlan(out plan, install, true, "CommunityTechTree", "MechJeb2"));
            // Without a named mod the game has the shipped table, which nothing here touches.
            Assert.Null(TryPlan(out plan, install, true));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void WhatKeepsAGameFromBeingMade(bool allow)
        {
            RaceCreatePlan plan;
            Assert.Equal("mods-missing Kerbalism", TryPlan(out plan, Install(), allow, "Kerbalism"));
            // A mod for the eye cannot be a game's.
            Assert.Equal("mods-missing Scatterer", TryPlan(out plan, Install(), allow, "CommunityTechTree", "MechJeb2", "Scatterer"));
            RaceInstall changed = Install();
            changed.KerbinDifference = "mod:KSCSwitcher";
            Assert.Equal("kerbin-changed mod:KSCSwitcher", TryPlan(out plan, changed, allow));
            RaceInstall unread = Install();
            unread.ReadContent = () => throw new FormatException();
            Assert.Equal("install-unreadable FormatException", TryPlan(out plan, unread, allow, "CommunityTechTree", "MechJeb2"));

            RaceInstall plain = Install();
            plain.Mods.RemoveAll(m => m.IsGameplay);
            Assert.Null(TryPlan(out plan, plain, allow));
            Assert.Null(plan.ContentFile);
            Assert.Equal(RaceContentTables.CurrentId, plan.Link.ContentTableId);
        }

        [Fact]
        public void NothingNamed_IsEveryGameplayModButTheTestTool()
        {
            RaceInstall install = Install();
            install.Mods[1].IsTestTool = true;
            RaceCreateRequest request = RaceCreatePlanTests.Request();
            RaceCreatePlan plan;
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(request, install, out plan, out reason), reason);
            Assert.EndsWith(" mods=CommunityTechTree", plan.LogTail);
            request.Mods = new[] { "CommunityTechTree", "MechJeb2" };
            Assert.True(RaceCreatePlan.TryBuild(request, install, out plan, out reason), reason);
            Assert.EndsWith(" mods=CommunityTechTree,MechJeb2", plan.LogTail);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AJoinWithOtherMods_IsRefused_OrDoesNotScore(bool allow)
        {
            RaceCreatePlan game = Create(allow);
            RaceInstall install = Install();
            RaceJoinPlan plan;
            Assert.Null(TryJoin(shared, install, out plan, name: "Dan"));
            Assert.Equal(game.ContentFile, plan.ContentFile);
            Assert.Equal(game.Link.ContentTableId, plan.Link.ContentTableId);
            var save = new RaceSetupRunTests.FakeSave();
            string reason;
            Assert.True(ParsekRaceSetup.Run(plan, save, shared, out reason), reason);
            Assert.Equal(game.ContentFile, save.Folder.Files["content.cfg"]);
            Assert.DoesNotContain("content.cfg", shared.Writes);

            install.Mods.RemoveAll(m => m.FolderName == "MechJeb2");
            JoinsOrNot(install, allow, "mods-missing MechJeb 2", "This game has gameplay mods that you do not have: MechJeb 2.");
            JoinsOrNot(install, allow, "mods-missing MechJeb 2", "This game has gameplay mods that you do not have: MechJeb 2.", game.Link.PlayerId);
            install = Install();
            install.Mods.Add(new RaceInstalledMod { FolderName = "Kerbalism", Title = "Kerbalism", Version = "3", IsGameplay = true });
            JoinsOrNot(install, allow, "mods-not-allowed Kerbalism", "You have gameplay mods that are not in this game: Kerbalism.");
            // Kerbal Engineer is no difference, and an install without it is none either.
            install = Install();
            install.Mods.Add(new RaceInstalledMod { FolderName = "KerbalEngineer", Title = "KerbalEngineer", Version = "1" });
            Assert.Null(TryJoin(shared, install, out plan));
            Assert.False(Diff(plan, install).Any);
            // Another version may join, and is named.
            install = Install();
            install.Mods[1].Version = "2.15";
            install.Mods.RemoveAll(m => !m.IsGameplay);
            Assert.Null(TryJoin(shared, install, out plan));
            Assert.Contains(" gameModsChanged=MechJeb 2 2.14.3.0 (here 2.15)", plan.LogTail);
        }

        /// <summary>A strict game refuses with <paramref name="refusal"/>; a relaxed one asks, and says why nothing scores.</summary>
        private void JoinsOrNot(RaceInstall install, bool allow, string refusal, string difference, string startOver = null)
        {
            RaceJoinPlan plan;
            Assert.Null(TryJoin(shared, install, out plan, startOver));
            string asked = null, reason;
            bool joined = ParsekRaceSetup.Run(plan, new RaceSetupRunTests.FakeSave(), new InMemoryRaceFolder(), out reason, Diff(plan, install), text =>
            {
                asked = text;
                return true;
            });
            Assert.Equal(allow, joined);
            Assert.Equal(allow ? null : refusal, reason);
            if (allow)
                Assert.Contains(difference + "\n\nYou can play, but none of your flights score until this KSP has exactly the gameplay mods of the game.", asked);
            else
                Assert.Null(asked);
        }

        [Fact]
        public void ATableThatIsStillArriving_OrChanged_IsSaid()
        {
            RaceCreatePlan game = Create();
            byte[] table = shared.Files["content.cfg"];
            shared.Files.Remove("content.cfg");
            RaceJoinPlan plan;
            string reason = TryJoin(shared, Install(), out plan);
            Assert.Equal("content-table-missing not-found", reason);
            Assert.StartsWith("The list of mods and parts of this game is not in the folder yet.", RaceSetupText.ForReason(reason));
            shared.Files["content.cfg"] = table.Concat(Encoding.UTF8.GetBytes("mod = Kerbalism|Kerbalism|1\r\n")).ToArray();
            Assert.Equal("content-table-missing other-bytes", TryJoin(shared, Install(), out plan));
            shared.Files["content.cfg"] = table;
            Assert.Null(TryJoin(shared, Install(), out plan));
            Assert.Equal(game.Link.ContentTableId, plan.Link.ContentTableId);
        }

        [Fact]
        public void TheJoinPageNamesTheMods()
        {
            Create();
            RaceInstall install = Install();
            install.Mods[0].Version = "3.0";
            RaceJoinView view;
            string reason;
            Assert.True(RaceJoinView.TryRead(shared, out view, out reason), reason);
            var form = new RaceJoinForm();
            form.Show(view, install);
            string rules = form.Rules(mode => mode);
            Assert.Contains("\nMods of this game: Community Tech Tree 3.4.4, MechJeb 2 2.14.3.0.", rules);
            Assert.Contains("\nParts that score: all of them.\n", rules);
            Assert.Contains("Other versions of this game's mods: Community Tech Tree 3.4.4 (here 3.0). You can play; parts with other values do not score.",
                form.Notes());
            Assert.Contains("You have exactly the gameplay mods of this game.", form.Notes());
            Assert.Contains("A KSP with other gameplay mods, another tech tree or changed parts can play, without scoring.", rules);

            install.Mods.RemoveAll(m => m.FolderName == "MechJeb2");
            install.Mods.Add(new RaceInstalledMod { FolderName = "Trajectories", Title = "Trajectories", Version = "2", IsGameplay = true });
            form.Show(view, install);
            Assert.Equal("You will not score. Gameplay mods of this game that you do not have: MechJeb 2. "
                + "Gameplay mods of yours that are not in it: Trajectories.", form.Notes()[0]);
            view.Race.AllowUnscoredPlay = false;
            Assert.StartsWith("You cannot join. Gameplay mods of this game that you do not have: MechJeb 2.", form.Notes()[0]);
        }
    }
}
