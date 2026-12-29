using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.UI.Gallery;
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
        private const string Categories = "RaceMode,RaceSites,RaceExchange,SpaceRace,RaceLooks";

        private readonly Race1LaneLogTests lane = new Race1LaneLogTests();

        public void Dispose()
        {
            lane.Dispose();
        }

        // ------------------------------------------------------------------ the lane's steps

        internal static string Source(string file)
        {
            return SourceTextCache.ReadAllText(Directory.GetFiles(
                Race1LaneLogTests.Repo("Source", "Parsek"), file, SearchOption.AllDirectories).Single());
        }

        /// <summary>
        /// A line of code that needs the live game: <paramref name="parts"/> are its texts, each
        /// checked to stand in <paramref name="file"/>, and what the code puts between them.
        /// </summary>
        internal static void Line(string file, string tag, params string[] parts)
        {
            string source = Source(file);
            for (int i = 0; i < parts.Length; i += 2)
                Assert.Contains(parts[i], source);
            ParsekLog.Info(tag, string.Concat(parts));
        }

        private static void Batch(string category, int total, Action cells, int skipped = 0)
        {
            const string runner = "InGameTestRunner.cs";
            InGameTestRunner.BatchIsolationMode mode = InGameTestRunner.ClassifyBatchIsolationMode(
                GameScenes.SPACECENTER, true, true, false);
            Line(runner, "TestRunner", "Batch isolation captured: mode=", mode.ToString(), " slot='", "(disk-only)'");
            cells();
            Line(runner, "TestRunner", "Disk-only batch isolation torn down (", "batch-complete", ")");
            Tally(category, total, skipped);
        }

        private static void Tally(string category, int total, int skipped)
        {
            ParsekLog.Info(InGameTestRunner.BatchCompleteLogTag,
                InGameTestRunner.FormatBatchCompleteLine(total, total - skipped, 0, skipped, category, "SPACECENTER"));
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
            Line(file, tag, "SettingsPagesOpenAndClose: folder=", RaceStatus.FolderOk);
            Line("RaceDifficultyInGameTests.cs", tag, "ProgressionSettingsHeld: controls grey, nine values held mode=", link.GameMode.ToString());
            Line(file, tag, "ContentProbeMatchesRnD: nodes=", "62", " parts=", "500", " physics=",
                RaceWorldValues.PhysicsNames.Count.ToString(), " planets=", "17", " table=", RaceContentTables.CurrentId);
            Line(file, tag, "PhysicsChangeIsNamed: ", "KSP's physics settings (DragMultiplier 4, stock 8).");
        }

        private static void Sites(RaceLink link)
        {
            const string file = "RaceSitesInGameTests.cs", tag = "RaceSitesInGame";
            string home = link.SiteSlot.ToString();
            foreach (SiteRow site in SiteTable.Get(link.SiteTableId))
                Line(file, tag, "PatchHeights: slot=", site.SiteSlot.ToString(), " ", "70.00(0.00)");
            Line(file, tag, "CheckHome: slot=", home, " cameraAboveSpaceCenter=", "459.00", " altitudeInitial=", "70.00");
            Line(file, tag, "Copies: ", RaceScenery.NamePrefix + "0", "'s launch point is ", "0.02", " m from the real one's, turned");
            foreach (SiteRow site in SiteTable.Get(link.SiteTableId))
                Line("RaceSitesInGameTests.Grass.cs", tag, "Grass: slot=", site.SiteSlot.ToString(), " on ",
                    site.SiteSlot == link.SiteSlot ? "KSC" : RaceScenery.NamePrefix + site.SiteSlot, " plates=", "27", " last=",
                    site.HasGrassTint ? "RGBA(0.329, 0.443, 0.226, 1.000)" : "RGBA(0.000, 0.000, 0.000, 0.000)");
        }

        private static void Looks(RaceLink link)
        {
            Assert.Equal(1, link.SiteSlot);
            Line("RaceLooksInGameTests.cs", "InGameTest", "RaceLooks: looks=", RaceLookTable.LookCount.ToString(),
                " crewDressed=", "16", " joined=", (2 * RaceLookTable.LookCount).ToString(), " raceLook=", "1", " dyed=", "3");
            Line("RaceSuitPickerInGameTests.cs", "InGameTest", "RaceSuitPicker: suits=", "4", " choices=", "4", " labelWidth=", "150");
        }

        private static void RaceExchange(RaceLink link)
        {
            const string file = "RaceExchangeTests.cs", tag = "RaceExchangeInGame";
            var taken = new HashSet<string>();
            foreach (string end in new[] { "0000", "0001", "1000" })
                taken.Add(RaceIds.ShortId("p_abcdef" + new string('0', 22) + end, taken));
            Line(file, tag, "LocalFolderAndShortIds: short ids ", string.Join(", ", taken));
            Line(file, tag, "RescueShipsAreSharedWithoutTheKerbal: the last one is shared as '", "A kerbal's Heap", "'");
            SitesDecision due = RaceSitesPlan.Decide(new SitesState(link.SiteTableId, link.SiteSlot), new SitesState(link.SiteTableId, 3));
            Line(file, tag, "AMoveCountsFromTheNextScene: from=", link.SiteSlot.ToString(), " to=", due.Result.ToString(), " action=",
                due.Action.ToString(), " ownVessel=", false.ToString());
            // Bob has flown nothing, so an empty standing goes out.
            Line(file, tag, "WhatIsSharedIsWholeForItsReader: seq=", "1", " flights=", "0", " files=", "0", " ghosts=", "0");
        }

        private static void SpaceRace()
        {
            Line("SpaceRaceInGameTests.cs", "SpaceRaceInGame", "LadderMembersExistInStock: rows=",
                LadderStandard1.Rows.Count.ToString(), " found=", LadderStandard1.Rows.Sum(r => r.StockIds.Count).ToString(),
                " wrong=", "0", " absentBodies=", "0", " paid=", LadderStandard1.Rows.Sum(r => r.StockIds.Count).ToString(),
                " otherPay=", "0", " stockPay=", "true", " added=", "0", " changedBodies=", "0");
            Line("SpaceRaceInGameTests.cs", "SpaceRaceInGame", "WindowDraws: scene=", "SPACECENTER",
                " tabs=", "3", " boards=", GuiMockCatalogue.ForWindow(GuiMockSession.SpaceRaceWindow).Count.ToString(), " dates=", "40", " closed=true");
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
                " isolated=", "false", " ", "", "strict=", "false", " multi=", "5");
            Batch("RaceMode", 9, () => RaceMode(bob.Plan.Link));
            Batch("RaceSites", 4, () => Sites(bob.Plan.Link));
            // SharedFilesAreDerivedInSteps has no committed flight here.
            Batch("RaceExchange", 5, () => RaceExchange(bob.Plan.Link), skipped: 1);
            Batch("SpaceRace", 2, SpaceRace);
            Batch("RaceLooks", 2, () => Looks(bob.Plan.Link));
            Tally("multi:5", 22, 1);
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
            Assert.Equal(31, required.Length);
            Assert.All(required, p => Assert.Matches(p, text));
            Assert.All(Patterns("forbidden"), p => Assert.DoesNotMatch(p, text));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the creator's site", " slot=1 ", " slot=0 ")]
        [InlineData("not a test game", "testGame=true name=Bob", "testGame=false name=Bob")]
        [InlineData("the shared folder is out of reach", "folder=ok", "folder=unreachable")]
        [InlineData("a failed cell", "passed=9 failed=0", "passed=8 failed=1")]
        [InlineData("a category that runs nothing", "total=5 passed=4 failed=0 skipped=1", "total=5 passed=0 failed=0 skipped=5")]
        [InlineData("a cell nobody pinned", "total=9 passed=9", "total=10 passed=10")]
        [InlineData("a category left out", "multi=5", "multi=4")]
        [InlineData("no live module", ".*live module instantiated.*", "")]
        [InlineData("the gate of another race", "(GateIsTrueInARaceSave: raceId=race_).{32}", "${1}00000000000000000000000000000000")]
        [InlineData("skipped: the gate", ".*GateIsTrueInARaceSave.*", "")]
        [InlineData("skipped: inert", ".*InertKeepsTheMark.*", "")]
        [InlineData("skipped: the freeze", ".*FrozenWhileRewatching.*", "")]
        [InlineData("no mark in the entered game", "own mark=True", "own mark=False")]
        [InlineData("skipped: the local folder", ".*LocalFolderAndShortIds.*", "")]
        [InlineData("skipped: the move", ".*AMoveCountsFromTheNextScene.*", "")]
        [InlineData("skipped: the exchange into another folder", ".*WhatIsSharedIsWholeForItsReader.*", "")]
        [InlineData("a move that needs no new sites", "action=RestoreThenApply ownVessel", "action=Nothing ownVessel")]
        [InlineData("a craft of his in a new save", "ownVessel=False", "ownVessel=True")]
        [InlineData("skipped: the settings pages", ".*SettingsPagesOpenAndClose.*", "")]
        [InlineData("the settings pages without the folder", "AndClose: folder=ok", "AndClose: folder=folder-missing")]
        [InlineData("skipped: the held settings", ".*ProgressionSettingsHeld.*", "")]
        [InlineData("skipped: the content check's reads", ".*ContentProbeMatchesRnD.*", "")]
        [InlineData("skipped: the changed physics", ".*PhysicsChangeIsNamed.*", "")]
        [InlineData("skipped: the ground", ".*PatchHeights.*", "")]
        [InlineData("the space center of another site", "CheckHome: slot=1", "CheckHome: slot=0")]
        [InlineData("skipped: the copies", ".*Copies: .*", "")]
        [InlineData("skipped: the grass", ".*Grass: slot=.*", "")]
        [InlineData("the player's own grass left as stock's", "(Grass: slot=1 on KSC plates=27 last=RGBA\\()0\\.329", "${1}1.329")]
        [InlineData("not the player's own look", "raceLook=1", "raceLook=0")]
        [InlineData("a look left out", "looks=4", "looks=3")]
        [InlineData("a misspelt milestone", "wrong=0", "wrong=1")]
        [InlineData("a missing body", "absentBodies=0", "absentBodies=1")]
        [InlineData("skipped: the window", ".*WindowDraws.*", "")]
        [InlineData("a sample board not drawn", "boards=24", "boards=20")]
        [InlineData("a tab not opened", "tabs=3", "tabs=2")]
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
