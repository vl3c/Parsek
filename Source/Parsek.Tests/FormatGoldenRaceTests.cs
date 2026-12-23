using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CommNet;
using Parsek.Tests.Generators;
using Xunit;
using V1 = Parsek.Tests.FormatGoldenV1Tests;

namespace Parsek.Tests
{
    /// <summary>
    /// The one-shot writer of <c>Fixtures/FormatGolden/v4/</c>, the first race save (multiplayer
    /// R1-12). Skipped unless <c>PARSEK_WRITE_FORMAT_GOLDEN=v4</c>; the folder is frozen once written.
    /// </summary>
    [Collection("Sequential")]
    public class FormatGoldenRaceGeneratorTests : IDisposable
    {
        private readonly string staging =
            Path.Combine(Path.GetTempPath(), "parsek-format-golden-" + Guid.NewGuid().ToString("N"));
        private readonly GameScenes originalScene = HighLogic.LoadedScene;

        public FormatGoldenRaceGeneratorTests()
        {
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            SaveWriterDriver.ResetAllStores();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            RecordingPaths.SaveRootOverrideForTesting = null;
            SaveWriterDriver.ResetAllStores();
            HighLogic.LoadedScene = originalScene;
            try { Directory.Delete(staging, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        internal sealed class WriteFormatGoldenV4FactAttribute : FactAttribute
        {
            public WriteFormatGoldenV4FactAttribute()
            {
                if (Environment.GetEnvironmentVariable(FormatGolden.WriteEnvVar) != "v4")
                    Skip = "set " + FormatGolden.WriteEnvVar + "=v4 to write Fixtures/FormatGolden/v4 "
                           + "(frozen once written; a format bump adds a new vN folder instead)";
            }
        }

        [Trait("Category", "Manual")]
        [WriteFormatGoldenV4Fact]
        public void WriteV4()
        {
            Directory.CreateDirectory(staging);
            RecordingPaths.SaveRootOverrideForTesting = staging;

            RaceCreatePlan plan = Plan();
            WriteRaceFiles(staging, plan);
            ConfigNode parsek = SaveWriterDriver.RunSaveWriters(new ParsekScenario());
            FormatGoldenV1GeneratorTests.WriteSave(staging, parsek, MarkNode(plan.Link));
            File.WriteAllText(Path.Combine(staging, FormatGolden.ManifestFileName), FormatGolden.BuildManifestText(
                new[] { SaveFormat.Save, SaveFormat.RaceMarkFormat, SaveFormat.RaceExchangeFormat }));
            FormatGoldenV1GeneratorTests.Freeze(staging, 4);
        }

        /// <summary>A new race with every optional key.</summary>
        internal static RaceCreatePlan Plan()
        {
            RaceCreateRequest request = RaceCreatePlanTests.Request();
            request.AlternateSites = true;
            request.NoRetakes = true;
            request.EndRealTime = new DateTime(2027, 6, 30, 20, 0, 0, DateTimeKind.Utc);
            RaceInstall install = RaceCreatePlanTests.Install();
            install.PartSets = RacePartSets.All.ToArray();
            install.Difficulty = RaceInstallFacts.ReadDifficulty(new GameParameters.FlightParams(),
                new GameParameters.DifficultyParams { AllowOtherLaunchSites = true }, new GameParameters.CareerParams(),
                new GameParameters.AdvancedParams(), new CommNetParams());
            RaceCreatePlan plan;
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(request, install, out plan, out reason), reason);
            return plan;
        }

        internal static void WriteRaceFiles(string save, RaceCreatePlan plan)
        {
            string reason;
            // The three files, in the order and through the writer of ParsekRaceSetup.Run.
            IRaceFolder folder = RaceFolder.ForSave(save);
            Assert.True(folder.SafeWriteNew(RaceManifestCodec.LocalFileName, plan.LocalFile, out reason), reason);
            Assert.True(folder.SafeWriteNew(RaceManifestCodec.RaceFileName, plan.RaceFile, out reason), reason);
            Assert.True(folder.SafeWriteNew(RaceSession.OwnPlayerPath, plan.PlayerFile, out reason), reason);
        }

        internal static ConfigNode MarkNode(RaceLink link)
        {
            // Decompiled KSP 1.12.5: ProtoScenarioModule writes the module's name and its scenes
            // ("8, 7, ...") ahead of the module's own keys.
            var attribute = (KSPScenario)Attribute.GetCustomAttribute(typeof(ParsekRaceScenario), typeof(KSPScenario));
            var mark = new ConfigNode("SCENARIO");
            mark.AddValue("name", RaceFormat.ScenarioModuleName);
            mark.AddValue("scene", string.Join(", ", attribute.TargetScenes.Select(s => ((int)s).ToString()).ToArray()));
            RaceLinkCodec.Write(mark, link);
            return mark;
        }
    }

    /// <summary>
    /// Loads the first race save (<c>Fixtures/FormatGolden/v4/</c>) through the production readers. A red
    /// cell means a race somebody is in no longer loads; fix the reader or add an upgrade step, never
    /// the golden.
    /// </summary>
    [Collection("Sequential")]
    public class FormatGoldenRaceTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly GameScenes originalScene = HighLogic.LoadedScene;
        private readonly string saveDir =
            Path.Combine(Path.GetTempPath(), "parsek-golden-v4-" + Guid.NewGuid().ToString("N"));

        public FormatGoldenRaceTests()
        {
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            SaveWriterDriver.ResetAllStores();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = logLines.Add;
            Directory.CreateDirectory(saveDir);
            V1.StageFrom(4, "", saveDir);
        }

        public void Dispose()
        {
            RecordingPaths.SaveRootOverrideForTesting = null;
            SaveWriterDriver.ResetAllStores();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            HighLogic.LoadedScene = originalScene;
            try { Directory.Delete(saveDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private ConfigNode MarkNode()
        {
            ConfigNode root = ConfigNode.Load(Path.Combine(saveDir, "persistent.sfs"));
            ConfigNode node = ScenarioNodeLookup.FindInGameNode(root.GetNode("GAME"), RaceFormat.ScenarioModuleName);
            Assert.NotNull(node);
            return node;
        }

        private RaceLink Link()
        {
            RaceLink link;
            string reason;
            Assert.True(RaceLinkCodec.TryRead(MarkNode(), out link, out reason), reason);
            return link;
        }

        private ConfigNode FileNode(string relativePath)
        {
            byte[] bytes;
            string reason;
            Assert.True(RaceFolder.ForSave(saveDir).TryRead(relativePath, RaceCfgText.MaxBytes, out bytes, out reason), reason);
            return RaceCreatePlanTests.Parse(bytes);
        }

        [Fact]
        public void EveryStamp_IsTheManifests()
        {
            Dictionary<string, int> manifest = FormatGolden.ReadManifest(Path.Combine(saveDir, FormatGolden.ManifestFileName));
            Assert.Equal(new[] { "race-exchange", "race-link", "save" }, manifest.Keys.OrderBy(k => k, StringComparer.Ordinal));
            Assert.Equal(manifest["save"].ToString(), V1.ScenarioOf(saveDir).GetValue(SaveFormat.SaveFormatKey));
            Assert.Equal(manifest["race-link"].ToString(), MarkNode().GetValue(RaceLinkCodec.KeyRaceLinkFormat));
            foreach (string file in new[] { RaceManifestCodec.RaceFileName, RaceSession.OwnPlayerPath })
                Assert.Equal(manifest["race-exchange"].ToString(), FileNode(file).GetValue(RaceManifestCodec.KeyRaceFormat));
            // This PC's own settings are never exchanged and were written without a number.
            Assert.False(FileNode(RaceManifestCodec.LocalFileName).HasValue(RaceManifestCodec.KeyRaceFormat));
        }

        [Fact]
        public void TheMarkReads()
        {
            RaceLink link = Link();
            Assert.True(RaceIds.IsPlayerId(link.PlayerId));
            Assert.Equal(0, link.SiteSlot);
            Assert.Equal("kerbin-equator-1", link.SiteTableId);
            Assert.Equal("standard-1", link.LadderId);
            Assert.Equal("SECOND", link.DateUnit);
            Assert.True(link.AlternateSites);
            Assert.Equal("CAREER", link.GameMode);
            Assert.Equal(new[] { "making-history", "breaking-ground", "restock-plus" }, link.PartSets);
            // Made before the race content table: compared with none, for good.
            Assert.Null(link.ContentTableId);
            Assert.True(link.AllowUnscoredPlay);
        }

        [Fact]
        public void TheSessionOpensWithEveryFile()
        {
            RaceLink link = Link();
            RaceSession session = RaceSession.Open(link, RaceFolder.ForSave(saveDir));
            Assert.DoesNotContain(logLines, l => l.Contains("not used"));
            Assert.Equal("Vera", session.DisplayName);
            Assert.Equal(2, session.Look);
            Assert.Equal("C:\\Sync\\Race", session.Local.SharedFolderPath);
            // A creator has nothing to read first, so his file has no such key.
            Assert.Null(session.Local.FirstImportDone);

            RaceManifest race = session.Manifest;
            Assert.Equal("Mun or Bust", race.Name);
            // Written before the key was.
            Assert.False(race.TestGame);
            Assert.Equal(link.DifficultyDigest, race.DifficultyDigest);
            Assert.Equal(new DateTime(2027, 6, 30, 20, 0, 0, DateTimeKind.Utc), race.EndRealTime);
            Assert.True(race.NoRetakes);
            Assert.Equal(link.PartSets, race.PartSets);

            PlayerManifest player;
            string reason;
            Assert.True(RaceManifestCodec.TryReadPlayer(FileNode(RaceSession.OwnPlayerPath), out player, out reason), reason);
            Assert.Equal(link.RaceId, player.RaceId);
            Assert.Equal(link.PlayerId, player.PlayerId);
            Assert.Equal(link.SiteSlot, player.SiteSlot);
        }

        // Somebody joins this race years later: its rules must still be known and its difficulty apply.
        [Fact]
        public void ALaterBuildCanStillJoinIt()
        {
            byte[] race, player;
            string reason;
            IRaceFolder own = RaceFolder.ForSave(saveDir);
            Assert.True(own.TryRead(RaceManifestCodec.RaceFileName, RaceCfgText.MaxBytes, out race, out reason), reason);
            Assert.True(own.TryRead(RaceSession.OwnPlayerPath, RaceCfgText.MaxBytes, out player, out reason), reason);
            var shared = new InMemoryRaceFolder();
            shared.Files["race.cfg"] = race;
            shared.Files["players/" + Link().PlayerId + "/player.cfg"] = player;

            RaceJoinView view;
            RaceJoinPlan plan;
            Assert.True(RaceJoinView.TryRead(shared, out view, out reason), reason);
            RaceInstall install = RaceJoinPlanTests.Install();
            install.PartSets = RacePartSets.All.ToArray();
            Assert.True(RaceJoinPlan.TryBuild(RaceJoinPlanTests.Request(), view, install, name => false, out plan, out reason), reason);
            Assert.Equal(1, plan.Link.SiteSlot);
            Assert.Null(RaceInstallFacts.ApplyDifficulty(view.Race.Difficulty, view.Race.DifficultyDigest,
                new GameParameters.FlightParams(), new GameParameters.DifficultyParams(), new GameParameters.CareerParams(),
                new GameParameters.AdvancedParams(), new CommNetParams()));
        }

        [Fact]
        public void TheParsekNodeLoads()
        {
            V1.LoadSave(saveDir, V1.ScenarioOf(saveDir), SaveWriterDriver.SaveUT);
            Assert.Empty(RecordingStore.CommittedRecordings);
            Assert.False(Ledger.IsHeldUnreadable);
        }
    }
}
