using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.InGameTests;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lane RACE-42-saves-need-parsek (multiplayer R7-11) before it flies: the lines of the save lock, of the
    /// load rule, of the test commands and of the runner are written here by the code that writes them in the
    /// game, the cells' closing lines from the text in their source, and every pattern of the lane is matched
    /// against them.
    /// </summary>
    [Collection("Sequential")]
    public class Race42LaneLogTests : IDisposable
    {
        private const string Folder = "fresh-career-a";
        private readonly Race1LaneLogTests lane = new Race1LaneLogTests();

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            lane.Dispose();
        }

        private static void Batch(int passed, string scene) => ParsekLog.Info(InGameTestRunner.BatchCompleteLogTag,
            InGameTestRunner.FormatBatchCompleteLine(5, passed, 0, 5 - passed, "RaceSaveLock", scene));

        private static void Cell(params string[] parts)
            => Race9LaneLogTests.Line("RaceSaveLockInGameTests.cs", "RaceSaveLockInGame", parts);

        /// <summary>One save written and read again by the patches, and what the load rule says of it, if asked.</summary>
        private static void WriteAndRead(string slot, bool read = true, string rule = null, ConfigNode save = null)
        {
            ConfigNode root = RaceSaveLockTests.Save(RaceSaveLockTests.Mark());
            Assert.True(RaceSaveLockIo.TryLock(root, RaceSaveLockIo.FileKey(Folder, slot)));
            if (read)
                RaceSaveUnlockFilePatch.Postfix(slot, Folder, root);
            if (rule != null)
                RaceSaveLoadGuard.Allow(save, rule);
        }

        private string Fly()
        {
            lane.log.Clear();
            RecordingStore.ResetForTesting();
            lane.MainMenu();
            lane.Enter("fresh-career", null);
            Race1LaneLogTests.Player player = lane.Create();
            Func<GameScenes, ConfigNode> made = scene
                => RaceLoadRuleTests.File((int)scene, new RecordingTree[0], null, "isActive", player.Plan.Link);

            WriteAndRead("parsek-save-lock-open");
            Cell("ARaceSave_IsLockedOnTheDisk_AndParsekOpensIt: locked on disk, opened with version=", "1.12.5");
            WriteAndRead("parsek-save-lock-refused");
            Cell("WithoutParseksReaders_StockRefusesIt_AndLeavesTheFile: refused with ", "FormatException", ", by hand and with Parsek opened");
            WriteAndRead("parsek-save-lock-locked");
            Cell("SaveLoadSave_ChangesNothingThatStockDoesNotChange: same files, stock itself changes lines=", "3");
            WriteAndRead("parsek-save-lock-window", true, "space-center", made(GameScenes.SPACECENTER));
            Cell("TheSpaceCentersLoadWindow_ReadsALockedSave: read");
            Batch(4, "SPACECENTER");
            lane.Label("race42-center");

            Race9LaneLogTests.Line("InGameTestRunner.cs", "TestRunner", "batch dispatch: entry=", "RunCategory", " category=", "RaceSaveLock", " isolated=", "false");
            WriteAndRead("parsek-save-lock-f9", true, "flight", made(GameScenes.FLIGHT));
            Cell("F9_OpensTheLockedQuicksaveOfThisFlight: back in the flight");
            Batch(1, "FLIGHT");
            lane.Label("race42-flight");

            WriteAndRead("persistent", false);
            lane.MainMenu();
            ParsekLog.Info("Race", "Continue: save=" + Folder + " raceId=" + player.Plan.Link.RaceId);
            WriteAndRead("persistent");
            lane.Enter(Folder, player.Plan.Link);
            lane.Status(player);
            lane.Label("race42-done");
            return string.Join("\n", lane.log) + "\n";
        }

        private static string[] Patterns(string key) => SinglePlayerInertnessTests.Patterns(
            File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", "RACE-42-saves-need-parsek.toml")), key);

        [Fact]
        public void EveryPattern_ReadsTheLinesTheGameWrites()
        {
            string text = Fly();
            string[] required = Patterns("required");
            Assert.Equal(6, required.Length);
            Assert.All(required, p => Assert.Matches(p, text));
            Assert.All(Patterns("forbidden"), p => Assert.DoesNotMatch(p, text));
            // The line the lane reads is the one Continue writes.
            Assert.Contains("\"Continue: save=\" + save.Save + \" raceId=\" + save.RaceId", Race9LaneLogTests.Source("ParsekRaceMenu.cs"));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("a Space Center cell failed", "passed=4 failed=0", "passed=3 failed=1")]
        [InlineData("the F9 cell skipped", "passed=1 failed=0 skipped=4", "passed=0 failed=0 skipped=5")]
        [InlineData("the quicksave has no lock", ".*Save lock: set file=fresh-career-a/parsek-save-lock-f9\n", "")]
        [InlineData("the Load window did not read the lock", ".*Save lock: opened file=fresh-career-a/parsek-save-lock-window.*\n", "")]
        [InlineData("the main menu opened a save without the lock", "(Continue: save=fresh-career-a.*\n[\\s\\S]*)Save lock: opened file=fresh-career-a/persistent", "$1read ")]
        [InlineData("a reader patch is missing", "Save lock: set file=fresh-career-a/persistent", "Save lock: not set, the patch that opens a locked save did not apply")]
        [InlineData("a single-player save is locked", "file=fresh-career-a/parsek-save-lock-open", "file=fresh-career/persistent")]
        [InlineData("no race afterwards", "racecommand status: mark=true active=true", "racecommand status: mark=true active=false")]
        public void ADefect_TurnsTheLaneRed(string defect, string line, string instead)
        {
            string text = Fly();
            string changed = Regex.Replace(text, line, instead);
            Assert.True(changed != text, defect + ": nothing to change");
            Assert.True(Patterns("required").Any(p => !Regex.IsMatch(changed, p))
                || Patterns("forbidden").Any(p => Regex.IsMatch(changed, p)), defect + " passes the lane");
        }
    }
}
