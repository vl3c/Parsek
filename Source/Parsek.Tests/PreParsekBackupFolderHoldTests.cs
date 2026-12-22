using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A pre-Parsek backup folder keeps Parsek off (owner ruling 2026-12-18): its sentinel arms
    /// the backup-folder hold, which shares the backup hold's gate and verbatim node write-back,
    /// and the load that arms it posts one screen message naming the save it was taken from.
    /// </summary>
    [Collection("Sequential")]
    public class PreParsekBackupFolderHoldTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> tempDirs = new List<string>();

        public PreParsekBackupFolderHoldTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekGameModeGate.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
        }

        public void Dispose()
        {
            ParsekGameModeGate.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            PreParsekBackup.ResetHoldForTesting();
            ParsekLog.ResetTestOverrides();
            foreach (string dir in tempDirs)
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
                catch { }
            }
        }

        private string MakeTempDir(string leaf)
        {
            string root = Path.Combine(Path.GetTempPath(), "parsek-bkfolder-" + Guid.NewGuid().ToString("N"));
            tempDirs.Add(root);
            string dir = Path.Combine(root, leaf);
            Directory.CreateDirectory(dir);
            return dir;
        }

        [Fact]
        public void ScreenMessage_NamesTheSourceSave_AndSaysParsekStaysOff()
        {
            Assert.Equal(
                "This is the pre-Parsek backup of My Career. Parsek stays off in it so it stays as it was.",
                PreParsekBackup.FormatBackupFolderScreenMessage("My Career"));
            Assert.Equal(
                "This is the pre-Parsek backup of My Career. Parsek stays off in it so it stays as it was.",
                PreParsekBackup.FormatBackupFolderScreenMessage("  My Career "));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void ScreenMessage_WithoutASourceName_StillSaysWhatTheSaveIs(string source)
        {
            Assert.Equal(
                "This is a pre-Parsek backup save. Parsek stays off in it so it stays as it was.",
                PreParsekBackup.FormatBackupFolderScreenMessage(source));
        }

        // catches: the source name read from anything but the sentinel line the backup writer
        // emits (CRLF), or a folder-name fallback that keeps the "(pre-Parsek" fragment.
        [Theory]
        [InlineData("My Career (pre-Parsek 2026-12-18 1200)",
            "This folder is a Parsek pre-installation backup of your save.\r\nSource save: Jeb's Career\r\nCreated: 2026-12-18 12:00\r\n",
            "Jeb's Career")]
        [InlineData("My Career (pre-Parsek 2026-12-18 1200)", "Source save:   \r\nCreated: x\r\n", "My Career")]
        [InlineData("My Career (pre-Parsek 2026-12-18 1200)", null, "My Career")]
        [InlineData("Renamed backup", "no source line", null)]
        [InlineData(null, null, null)]
        public void ResolveBackupSourceName_PrefersTheSentinelLine(string folder, string sentinel, string expected)
        {
            Assert.Equal(expected, PreParsekBackup.ResolveBackupSourceName(folder, sentinel));
        }

        // catches: the name fragment alone switching Parsek off (a player can name a live career
        // "(pre-Parsek"), or a missing sentinel read as a backup.
        [Fact]
        public void HasBackupSentinel_ReadsTheSentinelOnly_NotTheFolderName()
        {
            string named = MakeTempDir("Career (pre-Parsek 2026-12-18 1200)");
            Assert.False(PreParsekBackup.HasBackupSentinel(named));
            Assert.True(PreParsekBackup.IsParsekBackupFolder(named, Path.GetFileName(named)),
                "the backup attempt's skip still reads the name fragment");

            string marked = MakeTempDir("Renamed backup");
            File.WriteAllText(Path.Combine(marked, PreParsekBackup.SentinelName), "Source save: X\r\n");
            Assert.True(PreParsekBackup.HasBackupSentinel(marked));

            Assert.False(PreParsekBackup.HasBackupSentinel(null));
            Assert.False(PreParsekBackup.HasBackupSentinel(""));
        }

        [Theory]
        [InlineData(false, "Backup", null, true)]
        [InlineData(false, "Backup", "Backup", true)]
        [InlineData(true, "Backup", "Other", true)]
        [InlineData(true, "Backup", "Backup", false)]
        [InlineData(false, "", null, false)]
        [InlineData(false, null, null, false)]
        public void ShouldCheckForBackupFolder_OnlyWhenASaveSessionStarts(
            bool initialLoadDone, string saveFolder, string lastLoaded, bool expected)
        {
            Assert.Equal(expected, ParsekScenario.ShouldCheckForBackupFolder(initialLoadDone, saveFolder, lastLoaded));
        }

        // catches: a backup folder whose save already holds Parsek data switched off (a live
        // career frozen), or a sentinel-only check that ignores the save's own node.
        [Theory]
        [InlineData(false, false, "NotABackupFolder")]
        [InlineData(false, true, "NotABackupFolder")]
        [InlineData(true, false, "Hold")]
        [InlineData(true, true, "LoadNormallySaveHasParsekData")]
        public void DecideBackupFolderHold_HoldsOnlyASaveWithNoParsekData(
            bool sentinel, bool populated, string expected)
        {
            Assert.Equal(expected, ParsekScenario.DecideBackupFolderHold(sentinel, populated).ToString());
        }

        [Fact]
        public void BackupFolderLoadsNormallyLine_SaysWhy()
        {
            string line = ParsekScenario.FormatBackupFolderLoadsNormallyLogLine("Career (pre-Parsek 2026-12-18 1200)");
            Assert.Equal("Backup folder loads normally: save='Career (pre-Parsek 2026-12-18 1200)' has the pre-Parsek "
                + "backup sentinel (parsek_backup_source.txt) but its ParsekScenario node already holds Parsek data, "
                + "so it is no longer the backup as taken and Parsek runs in it", line);
        }

        [Fact]
        public void BackupFolderHold_MakesTheSaveInert_WithInfoLinesOnly()
        {
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
            ParsekGameModeGate.SceneOverrideForTesting = GameScenes.SPACECENTER;
            ParsekGameModeGate.SaveFolderOverrideForTesting = "Career (pre-Parsek 2026-12-18 1200)";
            PreParsekBackup.ArmHold("Career (pre-Parsek 2026-12-18 1200)",
                PreParsekBackup.BackupFolderHoldReason, PreParsekBackup.HoldKind.BackupFolder);

            Assert.True(ParsekGameModeGate.IsInertForCurrentGame);
            Assert.True(ParsekGameModeGate.CheckInert("ParsekKSC.Start"));
            Assert.Equal("Backup-folder hold", PreParsekBackup.HoldLabel(PreParsekBackup.HoldKind.BackupFolder));
            Assert.Equal("pre-Parsek backup folder", ParsekScenario.HeldSaveInertReason());

            Assert.Contains(logLines, l => l.Contains("[INFO][Backup]")
                && l.Contains("Backup-folder hold armed: save='Career (pre-Parsek 2026-12-18 1200)' reason=pre-parsek-backup-folder")
                && l.Contains("delete parsek_backup_source.txt from the folder to use Parsek in it"));
            string gate = logLines.Single(l => l.Contains("[GameModeGate]"));
            Assert.Contains("[INFO]", gate);
            Assert.Contains("save 'Career (pre-Parsek 2026-12-18 1200)' is a pre-Parsek backup (parsek_backup_source.txt)", gate);
            Assert.Contains("scene=SPACECENTER site=ParsekKSC.Start", gate);
            Assert.Contains("saves the save's Parsek node back as loaded", gate);
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]"));

            PreParsekBackup.ClearHold(ParsekScenario.HoldRetryReason(PreParsekBackup.HoldKind.BackupFolder));
            Assert.False(ParsekGameModeGate.IsInertForCurrentGame);
            Assert.Contains(logLines, l => l.Contains("[Backup]")
                && l.Contains("Backup-folder hold cleared: save='Career (pre-Parsek 2026-12-18 1200)' "
                    + "reason=fresh load from the main menu: checking the backup folder again"));
        }

        [Fact]
        public void HoldRetryReason_KeepsTheOlderKindsWording()
        {
            Assert.Equal("fresh load from the main menu: retrying the backup",
                ParsekScenario.HoldRetryReason(PreParsekBackup.HoldKind.BackupFailed));
            Assert.Equal("fresh load from the main menu: retrying the load",
                ParsekScenario.HoldRetryReason(PreParsekBackup.HoldKind.LoadFault));
        }

        // catches: a backup folder's save gaining Parsek data (a format stamp, stores) on save.
        [Fact]
        public void HeldBackupFolder_SavesItsNodeBackAsLoaded()
        {
            var loaded = new ConfigNode("SCENARIO");
            loaded.AddValue("name", "ParsekScenario");
            loaded.AddValue("scene", "7, 5, 8, 6");

            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
            ParsekGameModeGate.SaveFolderOverrideForTesting = "Backup";
            PreParsekBackup.ArmHold("Backup", PreParsekBackup.BackupFolderHoldReason,
                PreParsekBackup.HoldKind.BackupFolder);

            var scenario = new ParsekScenario();
            scenario.StashInertGameModeNode(loaded, ParsekScenario.HeldSaveInertReason());
            var saved = new ConfigNode("SCENARIO");
            saved.AddValue("name", "ParsekScenario");
            saved.AddValue("scene", "7, 5, 8, 6");
            Assert.True(ParsekGameModeGate.CheckInert("ParsekScenario.OnSave"));
            scenario.WriteInertGameModeNode(saved);

            Assert.Equal(2, saved.values.Count);
            Assert.Empty(saved.nodes.Cast<ConfigNode>());
            Assert.Contains(logLines, l => l.Contains("[Scenario]")
                && l.Contains("OnSave: pre-Parsek backup folder - wrote the loaded Parsek node back verbatim")
                && l.Contains("(0 entries)"));
        }

        // catches: the sentinel check moved after the game-mode gate's own reads, run on every
        // scene change, or a message posted for a load that did not arm the hold.
        [Fact]
        public void ShouldKeepBackupHold_EndsInTheBackupFolderCheck_AndTheMessageFollowsTheArm()
        {
            string path = Path.Combine(RepoRoot(), "Source", "Parsek", "Controllers", "ParsekScenario.InertPassthrough.cs");
            string prepared = SourceScanText.StripCommentsAndMaskLiterals(SourceTextCache.ReadAllText(path));

            int keepSig = prepared.IndexOf("private bool ShouldKeepBackupHold(ConfigNode loadedNode)", StringComparison.Ordinal);
            Assert.True(keepSig >= 0, "ShouldKeepBackupHold not found");
            string keep = SourceScanText.BraceMatchedBlock(prepared, prepared.IndexOf('{', keepSig));
            int held = keep.IndexOf("if (initialLoadDone)", StringComparison.Ordinal);
            int tryEnter = keep.IndexOf("return TryEnterBackupFolderHold(saveFolder, loadedNode);", StringComparison.Ordinal);
            Assert.True(held >= 0 && tryEnter > held,
                "a held save in session must return before the backup-folder check");

            int enterSig = prepared.IndexOf("private bool TryEnterBackupFolderHold(string saveFolder, ConfigNode loadedNode)", StringComparison.Ordinal);
            Assert.True(enterSig >= 0, "TryEnterBackupFolderHold not found");
            string enter = SourceScanText.BraceMatchedBlock(prepared, prepared.IndexOf('{', enterSig));
            int check = enter.IndexOf("ShouldCheckForBackupFolder(", StringComparison.Ordinal);
            int sentinel = enter.IndexOf("PreParsekBackup.IsCurrentSaveAPreParsekBackup(", StringComparison.Ordinal);
            int decide = enter.IndexOf("DecideBackupFolderHold(", StringComparison.Ordinal);
            int populated = enter.IndexOf("PreParsekBackup.IsPopulatedParsekScenarioNode(loadedNode)", StringComparison.Ordinal);
            int arm = enter.IndexOf("PreParsekBackup.ArmHold(", StringComparison.Ordinal);
            int notice = enter.IndexOf("ParsekHarmony.QueueNoticeForSettledScene(", StringComparison.Ordinal);
            Assert.True(check >= 0 && sentinel > check && decide > sentinel && populated > decide
                    && arm > populated && notice > arm,
                "check the session start, then the sentinel and the save's own node, then arm, then post the one message");
            Assert.Equal(1, CountOf(enter, "QueueNoticeForSettledScene("));
        }

        private static int CountOf(string text, string token)
        {
            int count = 0;
            for (int at = text.IndexOf(token, StringComparison.Ordinal); at >= 0;
                at = text.IndexOf(token, at + token.Length, StringComparison.Ordinal))
                count++;
            return count;
        }

        private static string RepoRoot()
        {
            return Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
        }
    }
}
