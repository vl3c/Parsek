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
    /// The lane SITES-3-launch-rules (multiplayer R2-14) before it flies: the lines of the test commands
    /// and of the sites are written here by the code that writes them in the game, and every pattern of the
    /// lane is matched against them.
    /// </summary>
    [Collection("Sequential")]
    public class Sites3LaneLogTests : IDisposable
    {
        private const string Desert = "Desert_Launch_Site";
        private readonly List<string> log = new List<string>();

        public Sites3LaneLogTests()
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

        private static void Enter(int slot)
        {
            RaceSites.Reconcile(SitesState.Stock, "MAINMENU");
            RaceSites.Reconcile(new SitesState(RaceFormat.SiteTableKerbinEquator1, slot), "SPACECENTER");
        }

        private string Fly()
        {
            log.Clear();
            Enter(0);
            Enter(1);
            Assert.False(Patches.RaceLaunchGuardPatch.Allow(RaceLaunchRulesTests.Link(false), Desert, true));
            ParsekLog.Info("RaceLaunchInGame", "OtherSitesOptionHeld: switch grey, tooltip set, value held");
            ParsekLog.Info("TestRunner", InGameTestRunner.FormatBatchCompleteLine(3, 2, 0, 1, "RaceLaunch", "SPACECENTER"));
            ParsekLog.Info("RaceLaunchInGame", "EditorListsOwnSitesOnly: sites=LaunchPad");
            ParsekLog.Info("TestRunner", InGameTestRunner.FormatBatchCompleteLine(3, 1, 0, 2, "RaceLaunch", "EDITOR"));
            Write("launchfromeditor refused reason=" + TestCommandEditorRoute.GateReason(LaunchFromEditorGate.SiteInvalid)
                + " gate=" + LaunchFromEditorGate.SiteInvalid + " scene=EDITOR parts=5 unlocked=true site=" + Desert + " obstructing=0");
            Write(TestCommandEditorRoute.FormatLaunchCompleteLine("Jumping Flea", 7, "LaunchPad", "PRELAUNCH", 8.0));
            ParsekLog.Info("RaceExchangeInGame", "ACraftInTheWorldCountsInTheEditor: ships=1 live=0 ownVessel=True");
            ParsekLog.Info("TestRunner", InGameTestRunner.FormatBatchCompleteLine(4, 2, 0, 2, "RaceEditor", "EDITOR"));
            Write(TestCommandLaunchSiteProbe.FormatStartLine(
                new LaunchSiteProbeRequest { Path = LaunchSiteProbePath.Editor, Press = LaunchSiteProbePress.Abort },
                "EDITOR", "LaunchPad", 1, "Jumping Flea"));
            Write(TestCommandLaunchSiteProbe.FormatCompleteLine(LaunchSiteProbePath.Editor, "LaunchPad", "TestWarning", 2,
                true, "1", "abort", "stayed", 1, 1, "Jumping Flea", false, 1.5));
            Write(TestCommandMissionMark.FormatMarkMessage("sites3-own-pads", 40.5));
            Enter(0);
            Write(TestCommandEditorRoute.FormatLaunchCompleteLine("Jumping Flea", 8, Desert, "PRELAUNCH", 9.0));
            Write(TestCommandMissionMark.FormatMarkMessage("sites3-open-sites", 12.5));
            return string.Join("\n", log) + "\n";
        }

        private static string[] Patterns(string key)
            => SinglePlayerInertnessTests.Patterns(File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "harness", "scenarios", "SITES-3-launch-rules.toml")), key);

        [Fact]
        public void EveryPattern_ReadsTheLinesTheGameWrites()
        {
            string text = Fly();
            string[] required = Patterns("required"), forbidden = Patterns("forbidden");
            Assert.Equal(8, required.Length);
            Assert.All(required, p => Assert.Matches(p, text));
            Assert.All(forbidden, p => Assert.DoesNotMatch(p, text));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("a cell that skipped", "total=3 passed=2 failed=0 skipped=1", "total=3 passed=1 failed=0 skipped=2")]
        [InlineData("no editor batch", "category=RaceLaunch scene=EDITOR", "category=RaceLaunch scene=SPACECENTER")]
        [InlineData("his rocket not seen from the editor", "ownVessel=True", "ownVessel=False")]
        [InlineData("another site in the editor's list", "sites=LaunchPad", "sites=LaunchPad,Island_Airfield")]
        [InlineData("the desert launch let through", "launchfromeditor refused reason=\\S+", "launchfromeditor start")]
        [InlineData("the desert launch refused for another reason", "gate=SiteInvalid", "gate=NoShip")]
        [InlineData("the first rocket not found on the moved pad", "obstructing=1 first=Jumping_Flea", "obstructing=0 first=-")]
        [InlineData("no window over the first rocket", "dialog=TestWarning", "dialog=-")]
        [InlineData("the own pads race at the stock place", "Sites applied: table=kerbin-equator-1 home=1", "Sites applied: table=kerbin-equator-1 home=0")]
        [InlineData("the race with the sites refuses one too", "MISSIONMARK label=sites3-open-sites",
            "Launch rules: launch refused site=Desert_Launch_Site\nMISSIONMARK label=sites3-open-sites")]
        [InlineData("the desert launch stands on the own pad", "site=Desert_Launch_Site situation", "site=LaunchPad situation")]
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
