using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.InGameTests;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lane SITES-2-sites-restore (multiplayer R2-13) before it flies: its steps are played through the
    /// code that writes the lines in the game (the site owner, the content check, the seam's formatters), and
    /// every pattern of the lane is matched against them.
    /// </summary>
    [Collection("Sequential")]
    public class Sites2LaneLogTests : IDisposable
    {
        private readonly List<string> log = new List<string>();

        public Sites2LaneLogTests()
        {
            ParsekLog.ResetTestOverrides();
            RaceSites.WorldForTesting = new FakeRaceSitesWorld();
            ParsekLog.TestSinkForTesting = log.Add;
            RaceSites.Reconcile(SitesState.Stock, "test");
        }

        public void Dispose()
        {
            RaceSites.Reconcile(SitesState.Stock, "test");
            RaceSites.WorldForTesting = null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void Write(string line) => ParsekLog.Info("TestCommands", line);
        private static void Mark(string label) => Write(TestCommandMissionMark.FormatMarkMessage("sites2-" + label, 12.5));
        private static SitesState Home(int slot) => new SitesState(SitesLaneReadings.Table, slot);

        // As this install differs: a node of the race's tree is not there.
        private static string Ask(bool goOn)
        {
            var diff = new RaceContentDiff { TreeDiffers = true, ModsDiffer = true };
            diff.Differences.Add(new RaceContentDifference(RaceContentDifferenceKind.NodeRules, "start", "Start"));
            return RaceContentCheck.Ask("race-content-1", diff, true, text =>
            {
                RaceContentCheck.LogChoice(goOn, ParsekRaceContentGate.SourceSeam);
                return goOn;
            });
        }

        private static void Rejected(string reason) => ParsekLog.Warn("TestCommands", "racesetup rejected reason=" + reason);

        // A race made or joined: asked before the loaded game is left and at the main menu.
        private static void Setup(int slot)
        {
            Assert.Null(Ask(true));
            RaceSites.Reconcile(SitesState.Stock, "MAINMENU");
            Assert.Null(Ask(true));
            EnterRace(slot);
        }

        private static void EnterRace(int slot)
        {
            // The race's game starts before its first scene is asked for (ParsekRaceBoot.RefuseStart).
            RaceSites.Reconcile(Home(slot), "start-SPACECENTER");
            RaceSites.Reconcile(Home(slot), "SPACECENTER");
        }

        private static void Loaded(string letter)
            => Write("loadgame complete scene=SPACECENTER save=fresh-career-" + letter + " game-loaded=true expected=SpaceCenter");

        private static void Load(int slot, string letter)
        {
            Assert.Null(Ask(true));
            EnterRace(slot);
            Loaded(letter);
        }

        private string Fly()
        {
            IReadOnlyList<SiteRow> rows = SitesLaneReadings.Rows;
            log.Clear();
            SitesLaneReadings.Write(rows[0], race: false, fullyBuilt: true);
            Mark("before");
            Rejected("mods-not-allowed Community Tech Tree, Probes Before Crew");
            Rejected(Ask(false));
            Mark("refused");
            Setup(0);
            Setup(1);
            Setup(2);
            SitesLaneReadings.Write(rows[2]);
            Mark("cleo");
            RaceSites.Reconcile(SitesState.Stock, "MAINMENU");
            RaceSites.Reconcile(SitesState.Stock, "SPACECENTER");
            SitesLaneReadings.Write(rows[0], race: false);
            Mark("sandbox");
            Load(2, "c");
            SitesLaneReadings.Write(rows[2], fullyBuilt: true);
            Mark("cleo-again");
            Load(1, "b");
            SitesLaneReadings.Write(rows[1]);
            Mark("bob-again");
            EnterRace(1);
            Loaded("b");
            Mark("bob-reloaded");
            RaceSites.Reconcile(SitesState.Stock, "MAINMENU");
            ParsekLog.Warn("Race", "Race load refused: reason=" + Ask(false)
                + " path=MAINMENU->SPACECENTER save=fresh-career-c");
            Load(1, "b");
            Mark("after-cancel");
            RaceSites.Reconcile(SitesState.Stock, "SPACECENTER");
            Loaded("d");
            SitesLaneReadings.Write(rows[0], race: false);
            Mark("stock");
            ParsekLog.Info("TestRunner", InGameTestRunner.FormatBatchCompleteLine(5, 5, 0, 0, "RaceSitesStock", "SPACECENTER"));
            return string.Join("\n", log) + "\n";
        }

        private static string[] Patterns(string key)
            => SinglePlayerInertnessTests.Patterns(SpecText(), key);

        private static string SpecText()
            => File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "harness", "scenarios", "SITES-2-sites-restore.toml"));

        [Fact]
        public void EveryPattern_ReadsTheLinesTheGameWrites()
        {
            string text = Fly();
            string[] required = Patterns("required"), forbidden = Patterns("forbidden");
            // NewGame names the loaded game, Cleo's, which the verb compares (TestCommandNewGame.DecideGate).
            Assert.Contains("save = \"fresh-career-c\", as = \"fresh-career-d\"", SpecText());
            Assert.Equal(17, required.Length);
            Assert.All(required, p => Assert.Matches(p, text));
            Assert.All(forbidden, p => Assert.DoesNotMatch(p, text));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red, wherever it happens.</summary>
        [Theory]
        [InlineData("the stock space center still at a race's site", "spaceCenter body=Kerbin lat=(\\S+) lon=-74\\.6\\d+ alt=\\S+", "spaceCenter body=Kerbin lat=$1 lon=106.7102915 alt=136.525")]
        [InlineData("recovery measured from the last game's place", "recovery lat=(\\S+) lon=\\S+", "recovery lat=$1 lon=12.3456789")]
        [InlineData("a pad one metre off", "name='LaunchPad' (.*) lon=-74\\.55768\\d+", "name='LaunchPad' $1 lon=-74.5575800")]
        [InlineData("race ground left in single player", "name=siteOnePad (.*) height=99\\.860", "name=siteOnePad $1 height=133.785")]
        [InlineData("natural ground in a race", "name=siteThreePad (.*) height=714\\.785", "name=siteThreePad $1 height=744.205")]
        [InlineData("another player's site", "Sites applied: (.*) home=1 ", "Sites applied: $1 home=2 ")]
        [InlineData("a race over the other's sites", "action=RestoreThenApply", "action=Apply")]
        [InlineData("sites kept in single player", ".*Reconcile: scene=(?:MAINMENU|SPACECENTER) (.*) action=Restore\\n.*Sites restored.*", "")]
        [InlineData("no question", ".*Content check: result=warn.*\\n.*Content warning: choice=continue.*", "")]
        [InlineData("asked twice", "(.*Content check: result=warn.*\\n.*Content warning: choice=.*)", "$1\n$1")]
        [InlineData("a table that finds nothing", "result=warn (.*) differences=1 first=\\S+ tree=differs", "result=pass $1 differences=0 first=none tree=same")]
        [InlineData("a game started on a no", ".*Race load refused: .*", "")]
        [InlineData("a strict game made without this install's mods", ".*rejected reason=mods-not-allowed.*", "")]
        [InlineData("the mods passed over", " mods=differ", " mods=same")]
        [InlineData("a race made without a yes", ".*rejected reason=content-not-confirmed.*", "")]
        [InlineData("a failed cell", "passed=5 failed=0", "passed=4 failed=1")]
        public void ADefect_TurnsTheLaneRed(string defect, string line, string instead)
        {
            string text = Fly();
            string[] required = Patterns("required"), forbidden = Patterns("forbidden");
            MatchCollection places = Regex.Matches(text, line);
            Assert.True(places.Count > 0, defect + ": nothing to change");
            foreach (Match m in places)
            {
                string changed = text.Substring(0, m.Index) + Regex.Replace(m.Value, line, instead)
                    + text.Substring(m.Index + m.Length);
                Assert.True(required.Any(p => !Regex.IsMatch(changed, p)) || forbidden.Any(p => Regex.IsMatch(changed, p)),
                    defect + " passes the lane at " + m.Index);
            }
        }

        [Theory]
        [InlineData("[Race] Content check: result=warn ")]
        [InlineData("[RaceSites] Sites applied: ")]
        public void AReloadOfTheRunningGameThatAsksOrMoves_TurnsTheLaneRed(string line)
        {
            string text = Fly();
            string changed = Regex.Replace(text, "label=sites2-bob-again .*", m => m.Value + "\n" + line);
            Assert.NotEqual(text, changed);
            Assert.Contains(Patterns("required"), p => !Regex.IsMatch(changed, p));
        }
    }
}
