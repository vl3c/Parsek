using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lane SITES-1-four-sites (multiplayer R2-12) before it flies: the lines it reads are written
    /// here by the code that writes them in the game, over the stock KSC's measured values turned by
    /// <see cref="SiteTable"/>, and every pattern of the lane is matched against them. A changed site or a
    /// reworded line is red here, not on a flight.
    /// </summary>
    [Collection("Sequential")]
    public class Sites1LaneLogTests : IDisposable
    {
        private const string Table = SitesLaneReadings.Table;
        private static readonly IReadOnlyList<SiteRow> Rows = SitesLaneReadings.Rows;
        private readonly List<string> log = new List<string>();

        public Sites1LaneLogTests()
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

        private string Fly()
        {
            log.Clear();
            foreach (SiteRow home in Rows)
            {
                string letter = "abcd".Substring(home.SiteSlot, 1);
                RaceSites.Reconcile(SitesState.Stock, "MAINMENU");
                var wanted = new SitesState(Table, home.SiteSlot);
                // The race's game starts before its first scene is asked for (ParsekRaceBoot.RefuseStart).
                RaceSites.Reconcile(wanted, "start-SPACECENTER");
                RaceSites.Reconcile(wanted, "SPACECENTER");
                SitesLaneReadings.Write(home, tolerance: 3.0);
                RaceSites.Reconcile(wanted, "EDITOR");
                RaceSites.Reconcile(wanted, "FLIGHT");
                ParsekLog.Info("TestCommands", TestCommandEditorRoute.FormatLaunchCompleteLine(
                    "Jumping Flea", 7, "LaunchPad", "PRELAUNCH", 8.0));
                if (home.SiteSlot == 1)
                {
                    ParsekLog.Info("TestCommands", TestCommandMissionMark.FormatMarkMessage("sites1-revert", 12.5));
                    RaceSites.Reconcile(wanted, "FLIGHT");
                    ParsekLog.Info("TestCommands", TestCommandRevertToLaunch.FormatCompleteLine(7, "Jumping Flea", "PRELAUNCH", 6.0));
                }
                SitesLaneReadings.Write(home, tolerance: 3.0);
                RaceSites.Reconcile(wanted, "SPACECENTER");
                // Stock's own line (VesselRecovery.OnVesselRecovered).
                log.Add("[VesselRecovery]: Jumping Flea recovered At LaunchPad. Recovery Value: 100.0% ");
                SitesLaneReadings.Write(home, tolerance: 3.0);
                ParsekLog.Info("TestCommands", TestCommandMissionMark.FormatMarkMessage("sites1-" + letter, 20.5));
            }
            return string.Join("\n", log) + "\n";
        }

        private static string[] Patterns(string key)
            => SinglePlayerInertnessTests.Patterns(File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "harness", "scenarios", "SITES-1-four-sites.toml")), key);

        [Fact]
        public void EveryPattern_ReadsTheLinesTheGameWrites()
        {
            string text = Fly();
            string[] required = Patterns("required"), forbidden = Patterns("forbidden");
            Assert.Equal(27, required.Length);
            Assert.All(required, p => Assert.Matches(p, text));
            Assert.All(forbidden, p => Assert.DoesNotMatch(p, text));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("home left at the stock KSC in one reading", "spaceCenter body=Kerbin lat=(\\S+) lon=18\\.8\\d+ alt=\\S+", "spaceCenter body=Kerbin lat=$1 lon=-74.6296850 alt=67.525")]
        [InlineData("recovery measured from the stock KSC", "recovery lat=(\\S+) lon=106\\.\\d+", "recovery lat=$1 lon=-74.6296850")]
        [InlineData("a pad one metre off", "name='LaunchPad' (.*) lon=106\\.78231\\d+", "name='LaunchPad' $1 lon=106.7824150")]
        [InlineData("a pad one metre high", "alt=717\\.700", "alt=718.700")]
        [InlineData("the runway of another site", "point='Runway' (.*) lon=-166\\.\\d+", "point='Runway' $1 lon=18.7155350")]
        [InlineData("natural ground at a site", "name=siteTwoPad (.*) height=\\S+", "name=siteTwoPad $1 height=531.204")]
        [InlineData("ground of the stock KSC gone", "name=pad (.*) height=\\S+", "name=pad $1 height=61.002")]
        [InlineData("a fact off the site's row", "result=ok", "result=mismatch")]
        [InlineData("a reading that compares nothing", "checked site=2 (.*)", "")]
        [InlineData("another player's site", "home=3 ", "home=2 ")]
        [InlineData("sites kept at the main menu", ".*Reconcile: scene=MAINMENU.*", "")]
        [InlineData("a recovery off the pad", "At LaunchPad", "4.1 km from KSC")]
        [InlineData("a recovery below full value", "100\\.0%", "98.0%")]
        public void ADefect_TurnsTheLaneRed(string defect, string line, string instead)
        {
            string text = Fly();
            string[] required = Patterns("required"), forbidden = Patterns("forbidden");
            MatchCollection places = Regex.Matches(text, line);
            Assert.True(places.Count > 0, defect + ": nothing to change");
            // Once is enough, wherever it happens.
            // The forbidden patterns first: a required one that asks for twelve readings is slow to say no.
            foreach (Match m in places)
            {
                string changed = text.Substring(0, m.Index) + Regex.Replace(m.Value, line, instead)
                    + text.Substring(m.Index + m.Length);
                Assert.True(forbidden.Any(p => Regex.IsMatch(changed, p)) || required.Any(p => !Regex.IsMatch(changed, p)),
                    defect + " passes the lane at " + m.Index);
            }
        }

        [Fact]
        public void ARevertThatMovesTheSites_TurnsTheLaneRed()
        {
            string text = Fly();
            string changed = text.Replace("MISSIONMARK label=sites1-revert ut=12.5",
                "MISSIONMARK label=sites1-revert ut=12.5\n[RaceSites] Sites applied: table=kerbin-equator-1 home=1 ");
            Assert.NotEqual(text, changed);
            Assert.Contains(Patterns("required"), p => !Regex.IsMatch(changed, p));
        }
    }
}
