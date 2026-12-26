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
    /// The lane RACE-28-older-saves-refused (multiplayer R1-29) before it flies: the lines of the load rule, of
    /// the test commands and of the runner are written here by the code that writes them in the game, the
    /// cells' closing lines from the text in their source, and every pattern of the lane is matched against them.
    /// </summary>
    [Collection("Sequential")]
    public class Race28LaneLogTests : IDisposable
    {
        private readonly Race1LaneLogTests lane = new Race1LaneLogTests();

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            lane.Dispose();
        }

        private static void Refuse(ConfigNode save, string from) => Assert.False(RaceSaveLoadGuard.Allow(save, from));

        private static void Batch(string scene) => ParsekLog.Info(InGameTestRunner.BatchCompleteLogTag,
            InGameTestRunner.FormatBatchCompleteLine(2, 1, 0, 1, "RaceSaveLoad", scene));

        private static void Cell(params string[] parts)
            => Race9LaneLogTests.Line("RaceSaveLoadInGameTests.cs", "RaceSaveLoadInGame", parts);

        private static void Committed() => ParsekLog.Info("TestCommands", "listhandles kind=committed count="
            + RaceSaveLoadGuard.MergedNow().Count + " truncated=false");

        /// <summary>One build of the save state with stock's debris limit turned off, as the lane sets it.</summary>
        private static void Save()
        {
            int players = GameSettings.MAX_VESSELS_BUDGET;
            GameSettings.MAX_VESSELS_BUDGET = -1;
            FlightStateGhostBudgetPatch.Apply(0, RaceGate.HasRaceMark);
            GameSettings.MAX_VESSELS_BUDGET = players;
        }

        private string Fly()
        {
            lane.log.Clear();
            RecordingStore.ResetForTesting();
            lane.MainMenu();
            lane.Enter("fresh-career", null);
            Race1LaneLogTests.Player ana = lane.Create();
            Save();
            lane.Label("race28-on-pad");
            Refuse(RaceLoadRuleTests.File((int)GameScenes.SPACECENTER, new RecordingTree[0], null, "isActive", ana.Plan.Link), "flight");
            Cell("FlightLoadsOnlyItsOwnQuicksaves: own let in, other refused");
            Batch("FLIGHT");
            RecordingTree flight = RaceLoadRuleTests.Tree("a", 71.5);
            flight.Recordings["a"].VesselName = "Jumping Flea";
            RecordingStore.CommittedTrees.Add(flight);
            Committed();
            lane.Label("race28-merged");
            Refuse(RaceLoadRuleTests.File((int)GameScenes.FLIGHT, new RecordingTree[0], null, "isActive", ana.Plan.Link), "space-center");
            Refuse(RaceLoadRuleTests.File((int)GameScenes.SPACECENTER, new[] { flight }, null, "isActive", ana.Plan.Link), "space-center");
            Cell("SpaceCenterLoadsNothingOlderThanAMergedFlight: merged=", "1", " older and Space Center refused");
            Batch("SPACECENTER");
            Committed();
            lane.Status(ana);
            lane.Label("race28-done");
            return string.Join("\n", lane.log) + "\n";
        }

        private static string[] Patterns(string key)
            => SinglePlayerInertnessTests.Patterns(File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "harness", "scenarios", "RACE-28-older-saves-refused.toml")), key);

        [Fact]
        public void EveryPattern_ReadsTheLinesTheGameWrites()
        {
            string text = Fly();
            string[] required = Patterns("required");
            Assert.Equal(4, required.Length);
            Assert.All(required, p => Assert.Matches(p, text));
            Assert.All(Patterns("forbidden"), p => Assert.DoesNotMatch(p, text));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the flight's cell skipped", "total=2 passed=1 failed=0 skipped=1 category=RaceSaveLoad scene=FLIGHT",
            "total=2 passed=0 failed=0 skipped=2 category=RaceSaveLoad scene=FLIGHT")]
        [InlineData("the Space Center's cell failed", "passed=1 failed=0 skipped=1 category=RaceSaveLoad scene=SPACECENTER",
            "passed=0 failed=1 skipped=1 category=RaceSaveLoad scene=SPACECENTER")]
        [InlineData("another reason than the merged flight", "reason=lacks-flight:a", "reason=other-game")]
        [InlineData("the flight not named", "flight=Jumping Flea", "flight=none")]
        [InlineData("a save let in", "Load rule: save refused from=flight", "Load rule: save let in from=flight")]
        [InlineData("the merged flight lost", "(kind=committed count=)1( [\\s\\S]*race28-done)", "${1}0$2")]
        [InlineData("the debris limit not held", "race debris limit", "no limit")]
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
