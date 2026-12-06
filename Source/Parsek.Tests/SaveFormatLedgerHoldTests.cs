using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The 1.0 save-format rule "never destroy data this build does not understand" for the
    /// ledger: a LEDGER node of a newer version (or an Upgradable one with no upgrade path) is
    /// held verbatim, written back unchanged to the save node and ledger.pgld, and blocks every
    /// KSP state patch while held; a pre-1.0 ledger still starts empty, at Info.
    /// </summary>
    [Collection("Sequential")]
    public class SaveFormatLedgerHoldTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;

        public SaveFormatLedgerHoldTests()
        {
            SaveFormat.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            MilestoneStore.ResetForTesting();
            MissionStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            Ledger.ResetForTesting();
            tempDir = Path.Combine(Path.GetTempPath(), "parsek-saveformat-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            SaveFormat.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            Ledger.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            MilestoneStore.ResetForTesting();
            MissionStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            try { Directory.Delete(tempDir, true); } catch { }
        }

        // ---------------------------------------------------------------- ledger

        private static ConfigNode LedgerNodeWithVersion(string version)
        {
            Ledger.ResetForTesting();
            Ledger.AddAction(new GameAction
            {
                UT = 100.0,
                Type = GameActionType.FacilityUpgrade,
                FacilityId = "SpaceCenter/MissionControl",
                ToLevel = 1,
                FacilityCost = 75000f,
            });
            Ledger.AddAction(new GameAction { UT = 0.0, Type = GameActionType.FundsInitial, InitialFunds = 25000f });
            ConfigNode node = Ledger.BuildSaveNode();
            if (version == null)
                node.RemoveValue("version");
            else
                node.SetValue("version", version, true);
            Ledger.ResetForTesting();
            return node;
        }

        [Fact]
        public void Ledger_NewerVersion_IsHeld_AndReEmittedByteIdentical()
        {
            ConfigNode readable = LedgerNodeWithVersion("0");
            ConfigNode original = LedgerNodeWithVersion("1");
            original.AddValue("futureLedgerKey", "kept as written");
            original.AddNode("FUTURE_CHILD").AddValue("x", "1");
            string originalText = original.ToString();

            Assert.False(Ledger.LoadFromNode(original));

            Assert.Empty(Ledger.Actions);
            Assert.True(Ledger.IsHeldUnreadable);
            Assert.Single(logLines, l => l.Contains("[WARN][Ledger]")
                && l.Contains("written by a newer Parsek: version=1 > current=0")
                && l.Contains("held verbatim (2 row(s))"));
            Assert.Equal(originalText, Ledger.BuildSaveNode().ToString());
            Assert.Equal(originalText, original.ToString());

            // The mirror file gets the held node too, never an empty ledger.
            string path = Path.Combine(tempDir, "ledger.pgld");
            Assert.True(Ledger.SaveToFile(path));
            ConfigNode reread = ConfigNode.Load(path);
            Assert.Equal("1", reread.GetValue("version"));
            Assert.Equal(2, reread.GetNodes("GAME_ACTION").Length);
            Assert.Equal("kept as written", reread.GetValue("futureLedgerKey"));

            // The next load of a readable ledger (built before the hold, so no reset ran in
            // between) releases the hold, and the next save writes that ledger, not the held one.
            Assert.True(Ledger.LoadFromNode(readable));
            Assert.False(Ledger.IsHeldUnreadable);
            Assert.Equal(2, Ledger.Actions.Count);
            Assert.Equal("0", Ledger.BuildSaveNode().GetValue("version"));
            Assert.Null(Ledger.BuildSaveNode().GetValue("futureLedgerKey"));
        }

        [Fact]
        public void Ledger_NewerVersionFile_IsNotOverwrittenByTheNextSave()
        {
            string path = Path.Combine(tempDir, "ledger.pgld");
            ConfigNode original = LedgerNodeWithVersion("3");
            original.Save(path);
            Assert.False(Ledger.LoadFromFile(path));
            Assert.True(Ledger.IsHeldUnreadable);

            // A session row (not a seed) is reported, not written.
            Ledger.AddAction(new GameAction { UT = 50.0, Type = GameActionType.FundsSpending, FundsSpent = 10f });
            Assert.True(Ledger.SaveToFile(path));

            ConfigNode reread = ConfigNode.Load(path);
            Assert.Equal("3", reread.GetValue("version"));
            Assert.Equal(2, reread.GetNodes("GAME_ACTION").Length);
            Assert.Contains(logLines, l => l.Contains("[WARN][Ledger]")
                && l.Contains("1 row(s) made this session are not saved"));
        }

        [Fact]
        public void Ledger_PreBaselineVersion_StartsEmpty_WithAnInfoLine()
        {
            Assert.False(Ledger.LoadFromNode(LedgerNodeWithVersion("-1")));

            Assert.Empty(Ledger.Actions);
            Assert.False(Ledger.IsHeldUnreadable);
            Assert.Contains(logLines, l => l.Contains("[INFO][Ledger]")
                && l.Contains("pre-1.0 version='-1'")
                && l.Contains("starting with empty ledger"));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN][Ledger]"));
            Assert.Empty(Ledger.BuildSaveNode().GetNodes("GAME_ACTION"));
        }

        // catches: rows under a missing or unparseable version wiped as a "pre-1.0" ledger.
        // Every writer stamps a version (the alpha number is the baseline, 0), so such rows are a
        // damaged node and the next save must write them back, not an empty ledger.
        [Theory]
        [InlineData(null)]
        [InlineData("zero")]
        public void Ledger_MissingVersionWithRows_IsHeld_AndReEmittedUnchanged(string version)
        {
            ConfigNode original = LedgerNodeWithVersion(version);
            string originalText = original.ToString();

            Assert.False(Ledger.LoadFromNode(original));

            Assert.Empty(Ledger.Actions);
            Assert.True(Ledger.IsHeldUnreadable);
            Assert.Single(logLines, l => l.Contains("[WARN][Ledger]")
                && l.Contains("has rows but a missing or unreadable version='" + (version ?? "(missing)") + "'")
                && l.Contains("held verbatim (2 row(s))"));
            Assert.DoesNotContain(logLines, l => l.Contains("starting with empty ledger"));
            Assert.Equal(originalText, Ledger.BuildSaveNode().ToString());
        }

        [Fact]
        public void Ledger_MissingVersionWithoutRows_StartsEmpty()
        {
            var node = new ConfigNode("LEDGER");
            node.AddValue("recordingSchemaGeneration", "4");

            Assert.False(Ledger.LoadFromNode(node));

            Assert.False(Ledger.IsHeldUnreadable);
            Assert.Contains(logLines, l => l.Contains("[INFO][Ledger]")
                && l.Contains("pre-1.0 version='(missing)'") && l.Contains("starting with empty ledger"));
        }

        // catches: a node whose read throws partway being cleared (the next save then writes an
        // empty ledger over the save's rows) instead of held like a newer one.
        [Fact]
        public void Ledger_NodeWhoseReadThrowsPartway_IsHeld_AndReEmittedUnchanged()
        {
            ConfigNode original = LedgerNodeWithVersion("0");
            string originalText = original.ToString();
            Ledger.LoadFaultAfterRowsForTesting = _ => throw new InvalidOperationException("injected read fault");

            Assert.False(Ledger.LoadFromNode(original));

            Assert.Empty(Ledger.Actions);
            Assert.True(Ledger.IsHeldUnreadable);
            Assert.Single(logLines, l => l.Contains("[WARN][Ledger]")
                && l.Contains("could not be read (InvalidOperationException: injected read fault)")
                && l.Contains("held verbatim (2 row(s))"));
            Assert.Equal(originalText, Ledger.BuildSaveNode().ToString());

            // The held node also reaches the mirror file, never an empty ledger.
            string path = Path.Combine(tempDir, "ledger.pgld");
            Assert.True(Ledger.SaveToFile(path));
            Assert.Equal(2, ConfigNode.Load(path).GetNodes("GAME_ACTION").Length);
        }

        [Fact]
        public void Ledger_FileWhoseReadThrowsPartway_IsHeld()
        {
            string path = Path.Combine(tempDir, "ledger.pgld");
            LedgerNodeWithVersion("0").Save(path);
            Ledger.LoadFaultAfterRowsForTesting = _ => throw new InvalidOperationException("injected read fault");

            Assert.False(Ledger.LoadFromFile(path));

            Assert.True(Ledger.IsHeldUnreadable);
            Assert.Equal(2, Ledger.BuildSaveNode().GetNodes("GAME_ACTION").Length);
            Assert.Contains(logLines, l => l.Contains("[WARN][Ledger]")
                && l.Contains("Ledger file '" + path + "' could not be read"));
        }

        [Fact]
        public void Ledger_Upgradable_RunsTheSteps_ThenLoads()
        {
            SaveFormat.SetCurrentForTesting(SaveFormat.Ledger, Ledger.CurrentLedgerVersion + 1);
            int stepRuns = 0;
            SaveFormat.RegisterStepForTesting(SaveFormat.Ledger, new SaveFormatUpgradeStep
            {
                From = Ledger.CurrentLedgerVersion,
                UpgradeNode = n => { stepRuns++; return n.GetNodes("GAME_ACTION").Length == 2; },
            });

            Assert.True(Ledger.LoadFromNode(LedgerNodeWithVersion("0")));

            Assert.Equal(1, stepRuns);
            Assert.Equal(2, Ledger.Actions.Count);
            Assert.False(Ledger.IsHeldUnreadable);
        }

        [Fact]
        public void Ledger_UpgradableWithoutAPath_IsHeld()
        {
            SaveFormat.SetCurrentForTesting(SaveFormat.Ledger, Ledger.CurrentLedgerVersion + 1);
            ConfigNode original = LedgerNodeWithVersion("0");

            Assert.False(Ledger.LoadFromNode(original));

            Assert.True(Ledger.IsHeldUnreadable);
            Assert.Empty(Ledger.Actions);
            Assert.Contains(logLines, l => l.Contains("[WARN][Ledger]") && l.Contains("could not be upgraded to 1 (no-upgrade-path)"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void HeldLedger_BlocksEveryKspStatePatch(bool cutoffWalk)
        {
            Assert.False(Ledger.LoadFromNode(LedgerNodeWithVersion("1")));
            LedgerOrchestrator.Initialize();
            logLines.Clear();

            if (cutoffWalk)
                LedgerOrchestrator.RecalculateAndPatch(100.0);
            else
                LedgerOrchestrator.RecalculateAndPatch();

            Assert.Contains(logLines, l => l.Contains("[LedgerOrchestrator]")
                && l.Contains("deferred KSP state patch (ledger held unreadable)"));
            Assert.Contains(logLines, l => l.Contains("[INFO][LedgerOrchestrator]")
                && l.Contains("KSP state patch skipped (ledger held unreadable)"));
            Assert.DoesNotContain(logLines, l => l.Contains("[KspStatePatcher]") && l.Contains("PatchAll complete"));
        }

        [Fact]
        public void ReadableLedger_StillPatches()
        {
            Assert.True(Ledger.LoadFromNode(LedgerNodeWithVersion("0")));
            LedgerOrchestrator.Initialize();
            logLines.Clear();

            LedgerOrchestrator.RecalculateAndPatch();

            Assert.Contains(logLines, l => l.Contains("[KspStatePatcher]") && l.Contains("PatchAll complete"));
            Assert.DoesNotContain(logLines, l => l.Contains("ledger held unreadable"));
        }
    }
}
