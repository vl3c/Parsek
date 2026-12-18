using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A save with no Parsek data in it, loaded in a save folder that has Parsek data on disk
    /// (a quicksave or named save made before Parsek was installed, KSP's own backup of one):
    /// the cold load starts Parsek as on a first install from that save and reads none of the
    /// folder's <c>Parsek/GameState</c> files (owner ruling 2026-12-18, "a load restores Parsek
    /// exactly as saved"; design-load-restores-the-save.md 4.3). The older-build fallback (a
    /// save whose Parsek node carries data but no <c>GAME_STATE</c>) still reads the files.
    /// </summary>
    [Collection("Sequential")]
    public class ColdLoadFreshStartTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> tempDirs = new List<string>();

        public ColdLoadFreshStartTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ResetStores();
        }

        public void Dispose()
        {
            RecordingPaths.SaveRootOverrideForTesting = null;
            ResetStores();
            ParsekLog.ResetTestOverrides();
            foreach (string dir in tempDirs)
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void ResetStores()
        {
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
        }

        private string StageFixtureRoot(string fixture)
        {
            string source = Path.Combine(SyntheticRecordingTests.ResolveProjectRoot(),
                "Source", "Parsek.Tests", "Fixtures", fixture, "Parsek", "GameState");
            Assert.True(Directory.Exists(source), "fixture GameState dir not found at " + source);
            string root = Path.Combine(Path.GetTempPath(), "parsek-fresh-start-" + Guid.NewGuid().ToString("N"));
            tempDirs.Add(root);
            string dest = Path.Combine(root, "Parsek", "GameState");
            Directory.CreateDirectory(dest);
            foreach (string file in Directory.GetFiles(source))
                File.Copy(file, Path.Combine(dest, Path.GetFileName(file)));
            return root;
        }

        /// <summary>The node KSP hands a save that never had Parsek: its injected empty node.</summary>
        private static ConfigNode EmptyInjectedNode()
        {
            var node = new ConfigNode("SCENARIO");
            node.AddValue("name", "ParsekScenario");
            node.AddValue("scene", "7, 5, 8, 6");
            return node;
        }

        private static Dictionary<string, string> FolderContents(string root)
        {
            return Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .ToDictionary(p => p, p => Convert.ToBase64String(File.ReadAllBytes(p)));
        }

        // ---- the decision ----

        // catches: the cold load keying the file fallback on GAME_STATE alone (a save with no
        // Parsek data in it would replay the folder's later career), or the fresh start
        // swallowing an older build's save (populated node, no GAME_STATE), which must keep
        // reading the files.
        [Theory]
        [InlineData("null", "FreshStart")]
        [InlineData("bare", "FreshStart")]
        [InlineData("injected", "FreshStart")]
        [InlineData("older-build-child", "ExternalFiles")]
        [InlineData("older-build-value", "ExternalFiles")]
        [InlineData("game-state", "SaveNode")]
        [InlineData("game-state-only", "SaveNode")]
        public void DecideColdGameStateSource_KeysOnTheSavesOwnFootprint(
            string shape, string expected)
        {
            ConfigNode node;
            switch (shape)
            {
                case "null":
                    node = null;
                    break;
                case "bare":
                    node = new ConfigNode("SCENARIO");
                    break;
                case "injected":
                    node = EmptyInjectedNode();
                    break;
                case "older-build-child":
                    node = EmptyInjectedNode();
                    node.AddNode("RECORDING_TREE");
                    break;
                case "older-build-value":
                    node = EmptyInjectedNode();
                    node.AddValue("gameStateEventCount", "3");
                    break;
                case "game-state":
                    node = EmptyInjectedNode();
                    node.AddNode("RECORDING_TREE");
                    node.AddNode(ParsekScenario.GameStateNodeName);
                    break;
                default:
                    node = new ConfigNode("SCENARIO");
                    node.AddNode(ParsekScenario.GameStateNodeName);
                    break;
            }
            Assert.Equal(expected, ParsekScenario.DecideColdGameStateSource(node).ToString());
        }

        // catches: the shared footprint predicate drifting from what the backup decision and
        // the settings layer read (name + scene is KSP's own injection, anything more is data).
        [Fact]
        public void IsPopulatedParsekScenarioNode_NameAndSceneAreNotData()
        {
            Assert.False(PreParsekBackup.IsPopulatedParsekScenarioNode(null));
            Assert.False(PreParsekBackup.IsPopulatedParsekScenarioNode(EmptyInjectedNode()));
            var withValue = EmptyInjectedNode();
            withValue.AddValue("parsekSaveFormat", "2");
            Assert.True(PreParsekBackup.IsPopulatedParsekScenarioNode(withValue));
            var withChild = EmptyInjectedNode();
            withChild.AddNode("MISSIONS");
            Assert.True(PreParsekBackup.IsPopulatedParsekScenarioNode(withChild));

            // The backup decision reads the same predicate over the on-disk save.
            var root = new ConfigNode();
            root.AddNode("GAME").AddNode(withChild.CreateCopy());
            Assert.True(PreParsekBackup.HasParsekGameplayFootprint(root, parsekSubdirExists: false));
            var pristine = new ConfigNode();
            pristine.AddNode("GAME").AddNode(EmptyInjectedNode());
            Assert.False(PreParsekBackup.HasParsekGameplayFootprint(pristine, parsekSubdirExists: false));
        }

        // catches: the pre-Parsek backup running for a save with no Parsek data in a folder that
        // already has Parsek data: the folder's Parsek/ subdir is a footprint, so the backup skips.
        [Fact]
        public void PreParsekBackup_SkipsAFolderWithParsekData_EvenWhenTheSaveHasNone()
        {
            var root = new ConfigNode();
            root.AddNode("GAME").AddNode(EmptyInjectedNode());
            bool footprint = PreParsekBackup.HasParsekGameplayFootprint(root, parsekSubdirExists: true);
            Assert.True(footprint);
            Assert.False(PreParsekBackup.ShouldBackup(
                isColdLoad: true, markerExists: false, footprintPresent: footprint,
                isBackupFolder: false, isBrandNewEmpty: false, out string reason));
            Assert.Equal("already-parsek-footprint", reason);
        }

        // ---- the load ----

        // catches: a save made before Parsek was installed, cold-loaded in a folder whose
        // Parsek/GameState files hold a later career, replaying that career (ledger rows,
        // events, milestones, baselines) into the old save; and the fresh start writing to or
        // deleting the folder's files, which later saves in the folder may still need.
        [Fact]
        public void NoParsekData_InAFolderWithParsekFiles_StartsEmpty_AndLeavesTheFilesAlone()
        {
            string root = StageFixtureRoot("C2CareerPostFix");
            RecordingPaths.SaveRootOverrideForTesting = root;
            // Memory first holds what the folder's files hold, as after a load of a later save
            // in the same session: the fresh start must empty it by itself.
            GameStateStore.LoadEventFile();
            GameStateStore.LoadBaselines();
            MilestoneStore.LoadMilestoneFile();
            LedgerOrchestrator.OnLoad();
            Assert.NotEmpty(Ledger.Actions);
            Assert.True(GameStateStore.EventCount > 0);
            Assert.True(MilestoneStore.MilestoneCount > 0);
            Assert.True(GameStateStore.BaselineCount > 0);
            GameStateRecorder.PendingScienceSubjects.Add(new PendingScienceSubject { subjectId = "crewReport@KerbinSrfLandedLaunchPad" });
            var before = FolderContents(root);
            logLines.Clear();

            ParsekScenario.LoadGameStateFromNodeOrFiles(EmptyInjectedNode());

            Assert.Empty(Ledger.Actions);
            Assert.False(Ledger.IsHeldUnreadable);
            Assert.Same(PreLedgerProgressSeed.NotCaptured, Ledger.ProgressSeed);
            Assert.Equal(0, GameStateStore.EventCount);
            Assert.Equal(0, MilestoneStore.MilestoneCount);
            Assert.Equal(0, GameStateStore.BaselineCount);
            Assert.Empty(GameStateRecorder.PendingScienceSubjects);

            Assert.Contains(logLines, l => l.Contains("[INFO][LoadPolicy]")
                && l.Contains("Cold load starts Parsek fresh: reason=save-has-no-parsek-data")
                && l.Contains("parsekFolder=present"));
            Assert.Contains(logLines, l => l.Contains("[LedgerOrchestrator]")
                && l.Contains("ledger loaded from nothing (the save has no Parsek data"));
            Assert.DoesNotContain(logLines, l => l.Contains("OnLoad game state from files"));
            // A fresh start is not a failed load: the clear and its dependents say so.
            Assert.Contains(logLines, l => l.Contains("[Ledger]") && l.Contains("Ledger cleared for a fresh start"));
            Assert.Contains(logLines, l => l.Contains("Loaded career settings lock from 'fresh-start'"));
            Assert.DoesNotContain(logLines, l => l.Contains("failed-load"));

            // Nothing in the folder was read into memory, written or removed.
            var after = FolderContents(root);
            Assert.Equal(before.Keys.OrderBy(k => k), after.Keys.OrderBy(k => k));
            foreach (var kv in before)
                Assert.Equal(kv.Value, after[kv.Key]);
        }

        // catches: a later file read in the same session (the once-per-folder guard) replacing
        // the empty stores a fresh start set up with the folder's files.
        [Fact]
        public void FreshStart_MarksTheOncePerFolderLoadsDone()
        {
            RecordingPaths.SaveRootOverrideForTesting = StageFixtureRoot("C2CareerPostFix");
            ParsekScenario.LoadGameStateFromNodeOrFiles(EmptyInjectedNode());
            logLines.Clear();

            GameStateStore.LoadEventFile();
            MilestoneStore.LoadMilestoneFile();

            Assert.Equal(0, GameStateStore.EventCount);
            Assert.Equal(0, MilestoneStore.MilestoneCount);
            Assert.Contains(logLines, l => l.Contains("[GameStateStore]") && l.Contains("LoadEventFile: already loaded, skipping"));
            Assert.Contains(logLines, l => l.Contains("[MilestoneStore]") && l.Contains("LoadMilestoneFile: already loaded, skipping"));
        }

        // catches: an older build's save (its Parsek node carries data, no GAME_STATE) losing
        // the file fallback, its only source of game state.
        [Fact]
        public void OlderBuildSave_WithoutGameState_StillReadsTheFiles()
        {
            RecordingPaths.SaveRootOverrideForTesting = StageFixtureRoot("C2CareerPostFix");
            var node = EmptyInjectedNode();
            node.AddNode("RECORDING_TREE");
            logLines.Clear();

            ParsekScenario.LoadGameStateFromNodeOrFiles(node);

            Assert.NotEmpty(Ledger.Actions);
            Assert.True(GameStateStore.EventCount > 0);
            Assert.True(MilestoneStore.MilestoneCount > 0);
            Assert.Contains(logLines, l => l.Contains("OnLoad game state from files (no GAME_STATE node)"));
            Assert.DoesNotContain(logLines, l => l.Contains("Cold load starts Parsek fresh"));
        }

        // catches: the fresh-start line losing its reason or folder state (the one line a
        // reader greps for this decision).
        [Theory]
        [InlineData("present")]
        [InlineData("absent")]
        [InlineData(null)]
        public void FormatColdFreshStartLogLine_NamesTheReasonAndTheFolder(string folder)
        {
            string line = ParsekScenario.FormatColdFreshStartLogLine(folder);
            Assert.StartsWith("Cold load starts Parsek fresh: reason=save-has-no-parsek-data", line);
            Assert.Contains("parsekFolder=" + (folder ?? "unknown"), line);
            Assert.Contains("Parsek/GameState files are not read", line);
        }
    }
}
