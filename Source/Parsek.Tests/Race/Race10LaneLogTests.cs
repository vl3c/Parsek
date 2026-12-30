using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.InGameTests;
using Parsek.UI.Gallery;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lane RACE-10-flight-batch (multiplayer T-35, T-36) before it flies: its setup as
    /// <see cref="Race9LaneLogTests"/>'s, and the closing lines of its cells from the text in their
    /// source. The leftover cells' lines on RACE-20, the single-player host, are read here too.
    /// </summary>
    [Collection("Sequential")]
    public class Race10LaneLogTests : IDisposable
    {
        private readonly Race1LaneLogTests lane = new Race1LaneLogTests();
        private int total;

        public void Dispose()
        {
            lane.Dispose();
        }

        // ------------------------------------------------------------------ the lane's steps

        /// <summary>One batch of <paramref name="count"/> cells; its tally counts the boot's earlier ones too.</summary>
        private void Batch(string category, int count, GameScenes scene, Action cells)
        {
            total += count;
            Assert.Equal(InGameTestRunner.BatchIsolationMode.InMemoryAndDisk,
                InGameTestRunner.ClassifyBatchIsolationMode(scene, true, true, true));
            cells();
            Assert.Contains("$\"kept Parsek/Race/ ({files} files)\"", Race9LaneLogTests.Source("RaceDirectoryKeep.cs"));
            ParsekLog.Info("TestBatch", "kept Parsek/Race/ (7 files)");
            ParsekLog.Info(InGameTestRunner.BatchCompleteLogTag,
                InGameTestRunner.FormatBatchCompleteLine(total, total, 0, 0, category, scene.ToString()));
        }

        private static void Window()
        {
            Race9LaneLogTests.Line("SpaceRaceInGameTests.cs", "SpaceRaceInGame", "WindowDraws: scene=", "FLIGHT",
                " tabs=", "3", " boards=", GuiMockCatalogue.ForWindow(GuiMockSession.SpaceRaceWindow).Count.ToString(), " dates=", "40",
                " closed=true");
        }

        private static void Leftover(string how, string armed, int destroyed, int terminated)
        {
            Assert.Contains("Report(\"" + how + "\"", Race9LaneLogTests.Source("RaceVesselEndTests.cs"));
            Race9LaneLogTests.Line("RaceVesselEndTests.cs", "TestRunner", "RaceFactsInGame", "", ": leftover ", how, " armed=", armed,
                " destroyed=", destroyed.ToString(), " ended=", "0", " terminated=", terminated.ToString());
        }

        private static void Facts()
        {
            const string file = "RaceFactsTests.cs";
            Race9LaneLogTests.Line(file, "TestRunner", "RaceFactsInGame", "", ": armed=", "1", " uses=",
                ToolKind.TestTooling + "/-@61," + ToolKind.CheatTeleport + "/-@61.5");
            Race9LaneLogTests.Line("ParsekRaceCheatHold.cs", "Race", "Cheat ends the scoring: control=", ParsekRaceCheatHold.FundsControl, " fromUT=", "75.5");
            Race9LaneLogTests.Line(file, "TestRunner", "RaceFactsInGame", "", ": funds armed=", "1", " uses=",
                ToolKind.TestTooling + "/-@75," + ToolKind.CheatCurrency + "/funds@75.5");
            Race9LaneLogTests.Line(file, "TestRunner", "RaceFactsInGame", "", ": switch armed=", "1", " uses=",
                ToolKind.TestTooling + "/-@81," + ToolKind.CheatOption + "/UnbreakableJoints@81.5");
            Race9LaneLogTests.Line(file, "TestRunner", "RaceFactsInGame", "", ": progression armed=", "1", " open=", "4", " kept=", "4", " uses=",
                ToolKind.TestTooling + "/-@90," + ToolKind.DebugAction + "/" + DebugActions.MaxProgression + "@90.5");
            Cheats("1", "off");
            Leftover("destroyed", "1", 1, 0);
            Leftover("unloaded", "1", 0, 0);
        }

        private static void Cheats(string race, string found)
        {
            Race9LaneLogTests.Line("RaceFactsTests.cs", "TestRunner", "RaceFactsInGame", "", ": cheats race=", race, " pressed=", found,
                " left=", found);
        }

        private static void Sites(int home)
        {
            const string tag = "RaceSitesInGame", cells = "RaceSitesInGameTests.cs", homeCells = "RaceSitesInGameTests.Home.cs",
                science = "RaceSitesInGameTests.Science.cs";
            string slot = home.ToString();
            int[] others = new[] { 0, 1, 2, 3 }.Where(s => s != home).ToArray();
            foreach (int site in others)
                Race9LaneLogTests.Line(cells, tag, "Copies: ", RaceScenery.NamePrefix + site, "'s launch point is ", "0.02",
                    " m from the real one's, turned");
            foreach (int site in others)
                Race9LaneLogTests.Line(cells, tag, "CraftStandsOnEachCopy: slot=", site.ToString(), " situation=", "LANDED",
                    " overPad=", "0.41", " parts=", "9", "/", "9", " landedAt='", "", "' drawn=", true.ToString(), " biome=", "Shores");
            for (int pad = 0; pad < 4; pad++)
                Race9LaneLogTests.Line(homeCells, tag, "RecoveryDistance: home=", slot, " pad=", pad.ToString(), " meters=", "602.11",
                    " fromCentre=", "590.02");
            Race9LaneLogTests.Line(homeCells, tag, "RetirementCirclesAtHome: slot=", slot, " version=", "2", " pad=", "-0.1,105.4",
                " launchPoint=", "-0.1,105.4");
            Race9LaneLogTests.Line(homeCells, tag, "HomeGroundStation: home=", slot, " station=", "KSC", " offCentre=", "310.20",
                " altitude=", "120.00");
            foreach (string[] place in new[] { new[] { "pad", "KSC_LaunchPad_Platform", "LaunchPad" }, new[] { "grounds", "", "KSC" } })
            {
                Assert.Contains("\"" + place[0] + "\"", Race9LaneLogTests.Source(science));
                Race9LaneLogTests.Line(science, tag, "HomeMiniBiomes: home=", slot, " ", place[0], " landedAt='", place[1],
                    "' biome='", place[2], "' map='", "Shores", "' parts=", "9");
            }
        }

        /// <summary>The whole lane, in the order of its steps.</summary>
        private string Fly()
        {
            lane.log.Clear();
            total = 0;
            lane.MainMenu();
            lane.Enter("fresh-career", null);
            lane.Create();
            Race1LaneLogTests.Player bob = lane.Joined(new RaceJoinRequest { DisplayName = "Bob" }, "fresh-career-b");
            lane.Status(bob);
            lane.Label("race10-race");
            var teleport = new TeleportEntryFacts
            {
                InFlightWithVessel = true, ClearToSave = true,
                OffInARace = RaceGate.HasRaceMark,
            };
            CheatTeleportTestMode.OnPlayerTeleportIntercepted(
                CapturedTeleport.ForSetOrbit("CheatTeleport seam", 1, 0, 900000, 0, 0, 0, 0, 0), teleport);
            Batch("SpaceRaceFlight", 1, GameScenes.FLIGHT, Window);
            Batch("RaceFacts", 7, GameScenes.FLIGHT, Facts);
            Batch("RaceSitesFlight", 6, GameScenes.FLIGHT, () => Sites(bob.Plan.Link.SiteSlot));
            lane.Label("race10-flown");
            Batch("RaceSitesTrackingStation", 1, GameScenes.TRACKSTATION, () =>
                Race9LaneLogTests.Line("RaceSitesInGameTests.Home.cs", "RaceSitesInGame", "MapKscNode: slot=",
                    bob.Plan.Link.SiteSlot.ToString(), " at=", "-0.05,105.6", " waypoint=", "-0.05,105.6"));
            Batch("RaceFactsTrackingStation", 1, GameScenes.TRACKSTATION, () => Leftover("deleted", "1", 0, 1));
            lane.Status(bob);
            lane.Label("race10-done");
            return string.Join("\n", lane.log) + "\n";
        }

        // ------------------------------------------------------------------ the lane's patterns

        private static string[] Patterns(string key, string spec = "RACE-10-flight-batch.toml")
        {
            return SinglePlayerInertnessTests.Patterns(
                File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", spec)), key);
        }

        [Fact]
        public void EveryPattern_ReadsTheLinesTheGameWrites()
        {
            string text = Fly();
            string[] required = Patterns("required");
            Assert.Equal(22, required.Length);
            Assert.All(required, p => Assert.Matches(p, text));
            Assert.All(Patterns("forbidden"), p => Assert.DoesNotMatch(p, text));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the creator's site", " slot=1 session", " slot=0 session")]
        [InlineData("not a test game", "testGame=true name=Bob", "testGame=false name=Bob")]
        [InlineData("a failed cell", "total=14 passed=14 failed=0", "total=14 passed=13 failed=1")]
        [InlineData("a cell nobody pinned", "total=8 passed=8", "total=9 passed=9")]
        [InlineData("a category that runs nothing", "total=1 passed=1 failed=0 skipped=0", "total=1 passed=0 failed=0 skipped=1")]
        [InlineData("the wrong scene", "scene=TRACKSTATION", "scene=SPACECENTER")]
        [InlineData("skipped: the window", ".*WindowDraws.*", "")]
        [InlineData("a sample board not drawn", "boards=24", "boards=20")]
        [InlineData("a tab not opened", "tabs=3", "tabs=2")]
        [InlineData("the race's facts are off", "(RaceFactsInGame: )armed=1", "${1}armed=0")]
        [InlineData("no mark for the test tools", "TestTooling/-@61,", "")]
        [InlineData("no mark for the teleport", "CheatTeleport/-@61.5", "")]
        [InlineData("no mark for cheated funds", ",CheatCurrency/funds@75.5", "")]
        [InlineData("the player not told that he scores no more", "Cheat ends the scoring: .*", "")]
        [InlineData("no mark for a cheat switch", ",CheatOption/UnbreakableJoints@81.5", "")]
        [InlineData("no mark for Max Progression", ",DebugAction/max-progression@90.5", "")]
        [InlineData("a milestone of Max Progression not kept", "open=4 kept=4", "open=4 kept=3")]
        [InlineData("a cheat switch that goes on", "pressed=off", "pressed=on")]
        [InlineData("a cheat left on", "left=off", "left=on")]
        [InlineData("a teleport the game allows", "reason=OffInARace", "reason=NotInFlight")]
        [InlineData("a destroyed leftover filed twice", "destroyed=1 ended=0", "destroyed=2 ended=0")]
        [InlineData("a race row for a destroyed leftover", "destroyed=1 ended=0", "destroyed=1 ended=1")]
        [InlineData("an unloaded leftover ends", "(unloaded armed=1 destroyed=0) ended=0", "${1} ended=1")]
        [InlineData("a deleted leftover without its row", "(deleted armed=1 .*) terminated=1", "${1} terminated=0")]
        [InlineData("skipped: the copies", ".*Copies: .*", "")]
        [InlineData("one copy without the ship", ".*CraftStandsOnEachCopy: slot=2.*", "")]
        [InlineData("a copy that is not drawn", "(slot=3 .*) drawn=True", "${1} drawn=False")]
        [InlineData("a copy that counts as the space center", "(slot=0 .*landedAt=')'", "${1}LaunchPad'")]
        [InlineData("skipped: the recovery", ".*RecoveryDistance.*", "")]
        [InlineData("skipped: the circles", ".*RetirementCirclesAtHome.*", "")]
        [InlineData("skipped: the ground station", ".*HomeGroundStation.*", "")]
        [InlineData("the pad is not a launch pad", "biome='LaunchPad'", "biome='Shores'")]
        [InlineData("skipped: the grounds", ".*HomeMiniBiomes: home=1 grounds.*", "")]
        [InlineData("the marker of another site", "MapKscNode: slot=1", "MapKscNode: slot=0")]
        [InlineData("the race's files are not kept", ".*kept Parsek/Race/.*", "")]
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

        /// <summary>The forbidden lines are RACE-9's, whose test reads each, and the one about the race's folder.</summary>
        [Fact]
        public void EveryForbiddenPattern_ReadsItsOwnLine()
        {
            const string folder = "the live race folder stays at ";
            string[] forbidden = Patterns("forbidden");
            Assert.Contains(folder, forbidden);
            Assert.Contains(folder, Race9LaneLogTests.Source("RaceDirectoryKeep.cs"));
            Assert.All(forbidden.Where(p => p != folder),
                p => Assert.Contains(p, Patterns("forbidden", "RACE-9-sc-batch.toml")));
        }

        /// <summary>RACE-20 runs the leftover cells in a single-player save and requires their lines too.</summary>
        [Fact]
        public void Race20_ReadsTheLeftoverCells()
        {
            string[] leftovers = Patterns("required", "RACE-20-single-player-hosts.toml")
                .Where(p => p.Contains(": leftover ")).ToArray();
            Assert.Equal(3, leftovers.Length);
            lane.log.Clear();
            Cheats("0", "on");
            Assert.Matches(Patterns("required", "RACE-20-single-player-hosts.toml").Single(p => p.Contains(": cheats ")), string.Join("\n", lane.log));
            Leftover("destroyed", "0", 1, 0);
            Leftover("unloaded", "0", 0, 0);
            Leftover("deleted", "0", 0, 1);
            string text = string.Join("\n", lane.log);
            Assert.All(leftovers, p => Assert.Matches(p, text));
        }
    }
}
