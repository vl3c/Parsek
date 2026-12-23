using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.InGameTests;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lane RACE-9-sc-batch (multiplayer T-29) before it flies. Its setup is RACE-1's, played by
    /// <see cref="Race1LaneLogTests"/>; the gate, the freeze and the tallies write their own lines
    /// here. The cells need the live game, so their closing lines are put together from the text in
    /// their source. Every pattern of the lane is matched against the result.
    /// </summary>
    [Collection("Sequential")]
    public class Race9LaneLogTests : IDisposable
    {
        private const string Categories = "RaceMode,RaceExchange,SpaceRace";

        private readonly Race1LaneLogTests lane = new Race1LaneLogTests();

        public void Dispose()
        {
            lane.Dispose();
        }

        // ------------------------------------------------------------------ the lane's steps

        private static string Source(string file)
        {
            return SourceTextCache.ReadAllText(Directory.GetFiles(
                Race1LaneLogTests.Repo("Source", "Parsek"), file, SearchOption.AllDirectories).Single());
        }

        /// <summary>
        /// A line of code that needs the live game: <paramref name="parts"/> are its texts, each
        /// checked to stand in <paramref name="file"/>, and what the code puts between them.
        /// </summary>
        private static void Line(string file, string tag, params string[] parts)
        {
            string source = Source(file);
            for (int i = 0; i < parts.Length; i += 2)
                Assert.Contains(parts[i], source);
            ParsekLog.Info(tag, string.Concat(parts));
        }

        private static void Batch(string category, int total, Action cells)
        {
            const string runner = "InGameTestRunner.cs";
            InGameTestRunner.BatchIsolationMode mode = InGameTestRunner.ClassifyBatchIsolationMode(
                GameScenes.SPACECENTER, true, true, false);
            Line(runner, "TestRunner", "Batch isolation captured: mode=", mode.ToString(), " slot='", "(disk-only)'");
            cells();
            Line(runner, "TestRunner", "Disk-only batch isolation torn down (", "batch-complete", ")");
            Tally(category, total);
        }

        private static void Tally(string category, int total)
        {
            ParsekLog.Info(InGameTestRunner.BatchCompleteLogTag,
                InGameTestRunner.FormatBatchCompleteLine(total, total, 0, 0, category, "SPACECENTER"));
        }

        private static void RaceMode(RaceLink link)
        {
            const string file = "RaceModeTests.cs", tag = "RaceModeInGame";
            Line(file, tag, "MarkSurvivesSaveLoad: live module instantiated and verbatim, raceId=", link.RaceId);
            Line(file, tag, "GateIsTrueInARaceSave: raceId=", link.RaceId);

            var node = new ConfigNode("SCENARIO");
            RaceLinkCodec.Write(node, link);
            var facts = new ParsekRaceBoot.GameFacts
            {
                HasGame = true, RaceNode = node, ActiveGameMode = true, ParsekInert = true, SaveFolder = "fresh-career-b",
            };
            Assert.Contains("\"RaceModeTests\");", Source(file));
            ParsekRaceBoot.ApplyAfterLoad(ParsekRaceBoot.DecideFor(facts), "RaceModeTests");
            Assert.False(RaceGate.IsRaceActive);
            facts.ParsekInert = false;
            ParsekRaceBoot.ApplyAfterLoad(ParsekRaceBoot.DecideFor(facts), "RaceModeTests");
            Line(file, tag, "InertKeepsTheMark: mark held while inert, active again after");

            Func<bool> live = RaceFreeze.Install(() => true);
            Assert.False(RaceFreeze.WritesAllowed(out _));
            RaceFreeze.Install(live);
            Assert.True(RaceFreeze.WritesAllowed(out _));
            Line(file, tag, "FrozenWhileRewatching: refused while rewatching, allowed after");
            Line(file, tag, "GateReadsTheGameBeingEntered: cached and current games told apart, own mark=", true.ToString());
        }

        private static void RaceExchange()
        {
            const string file = "RaceExchangeTests.cs", tag = "RaceExchangeInGame";
            var taken = new HashSet<string>();
            foreach (string end in new[] { "0000", "0001", "1000" })
                taken.Add(RaceIds.ShortId("p_abcdef" + new string('0', 22) + end, taken));
            Line(file, tag, "LocalFolderAndShortIds: short ids ", string.Join(", ", taken));
            Line(file, tag, "RescueShipsAreSharedWithoutTheKerbal: the last one is shared as '", "A kerbal's Heap", "'");
        }

        private static void SpaceRace()
        {
            Line("SpaceRaceInGameTests.cs", "SpaceRaceInGame", "LadderMembersExistInStock: rows=",
                LadderStandard1.Rows.Count.ToString(), " found=", LadderStandard1.Rows.Sum(r => r.StockIds.Count).ToString(),
                " wrong=", "0", " absentBodies=", "0");
        }

        /// <summary>The whole lane, in the order of its steps.</summary>
        private string Fly()
        {
            lane.log.Clear();
            lane.MainMenu();
            lane.Enter("fresh-career", null);
            lane.Create();
            Race1LaneLogTests.Player bob = lane.Joined(new RaceJoinRequest { DisplayName = "Bob" }, "fresh-career-b");
            lane.Status(bob);
            lane.Label("race9-race");
            Line("ParsekTestCommandAddon.cs", "TestCommands", "runtests start category=", Categories,
                " isolated=", "false", " ", "", "strict=", "false", " multi=", "3");
            Batch("RaceMode", 5, () => RaceMode(bob.Plan.Link));
            Batch("RaceExchange", 2, RaceExchange);
            Batch("SpaceRace", 1, SpaceRace);
            Tally("multi:3", 8);
            lane.Status(bob);
            lane.Label("race9-done");
            return string.Join("\n", lane.log) + "\n";
        }

        // ------------------------------------------------------------------ the lane's patterns

        private static string Spec()
        {
            return File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", "RACE-9-sc-batch.toml"));
        }

        private static string[] Patterns(string key)
        {
            return SinglePlayerInertnessTests.Patterns(Spec(), key);
        }

        [Fact]
        public void EveryPattern_ReadsTheLinesTheGameWrites()
        {
            string text = Fly();
            Assert.Contains("category = \"" + Categories + "\"", Spec());
            string[] required = Patterns("required");
            Assert.Equal(16, required.Length);
            Assert.All(required, p => Assert.Matches(p, text));
            Assert.All(Patterns("forbidden"), p => Assert.DoesNotMatch(p, text));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the creator's site", " slot=1 ", " slot=0 ")]
        [InlineData("not a test game", "testGame=true name=Bob", "testGame=false name=Bob")]
        [InlineData("the shared folder is out of reach", "folder=ok", "folder=unreachable")]
        [InlineData("a failed cell", "passed=5 failed=0", "passed=4 failed=1")]
        [InlineData("a category that runs nothing", "total=2 passed=2 failed=0 skipped=0", "total=2 passed=0 failed=0 skipped=2")]
        [InlineData("a cell nobody pinned", "total=5 passed=5", "total=6 passed=6")]
        [InlineData("a category left out", "multi=3", "multi=2")]
        [InlineData("no live module", ".*live module instantiated.*", "")]
        [InlineData("the gate of another race", "(GateIsTrueInARaceSave: raceId=race_).{32}", "${1}00000000000000000000000000000000")]
        [InlineData("skipped: the gate", ".*GateIsTrueInARaceSave.*", "")]
        [InlineData("skipped: inert", ".*InertKeepsTheMark.*", "")]
        [InlineData("skipped: the freeze", ".*FrozenWhileRewatching.*", "")]
        [InlineData("no mark in the entered game", "own mark=True", "own mark=False")]
        [InlineData("skipped: the local folder", ".*LocalFolderAndShortIds.*", "")]
        [InlineData("a misspelt milestone", "wrong=0", "wrong=1")]
        [InlineData("a missing body", "absentBodies=0", "absentBodies=1")]
        [InlineData("the save is not put back", ".*Disk-only batch isolation torn down.*", "")]
        public void ADefect_TurnsTheLaneRed(string defect, string line, string instead)
        {
            string text = Fly();
            string changed = Regex.Replace(text, line, instead);
            Assert.True(changed != text, defect + ": nothing to change");
            Assert.True(Patterns("required").Any(p => !Regex.IsMatch(changed, p)), defect + " passes the lane");
        }

        [Fact]
        public void ARaceTheCellsLeaveOff_TurnsTheLaneRed()
        {
            string text = Fly();
            int done = text.LastIndexOf("racecommand status: ", StringComparison.Ordinal);
            string changed = text.Substring(0, done)
                + text.Substring(done).Replace("active=true reason=race", "active=false reason=inert");
            Assert.NotEqual(text, changed);
            Assert.Contains(Patterns("required"), p => !Regex.IsMatch(changed, p));
        }

        /// <summary>Each forbidden pattern, against a line the code writes when that happens.</summary>
        [Fact]
        public void EveryForbiddenPattern_ReadsItsOwnLine()
        {
            RaceSavePlan plan = RaceCreatePlanTests.Plan();
            Assert.False(ParsekRaceSetup.Run(plan, new RaceSetupRunTests.FakeSave { FailAt = "mark" },
                new InMemoryRaceFolder(), out _));

            // A mark the scene request missed, and a race save Parsek is off in.
            var node = new ConfigNode("SCENARIO");
            RaceLinkCodec.Write(node, plan.Link);
            var facts = new ParsekRaceBoot.GameFacts
            {
                HasGame = true, RaceNode = node, ActiveGameMode = true, SaveFolder = "fresh-career-b",
            };
            lane.Enter("fresh-career", null);
            ParsekRaceBoot.ApplyAfterLoad(ParsekRaceBoot.DecideFor(facts), "SPACECENTER");
            facts.ParsekInert = true;
            new ParsekRaceBoot().DecideAtRequest(GameScenes.SPACECENTER, facts);

            // A race whose file is missing does not say what it is.
            lane.Enter("fresh-career-b", plan.Link);
            lane.Status(new Race1LaneLogTests.Player { Plan = plan, Save = new RaceSetupRunTests.FakeSave() });
            ParsekLog.Error("Race", "anything");

            Assert.All(Patterns("forbidden"), p => Assert.Contains(lane.log, l => Regex.IsMatch(l, p)));
        }
    }
}
