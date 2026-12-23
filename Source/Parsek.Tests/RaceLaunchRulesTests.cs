using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A race's launch rules (multiplayer R2-08): the decision, the refusal's log line and message, the
    /// list, and the held option. Stock's own call, list and window are proved in game (RaceLaunchInGameTests).
    /// </summary>
    [Collection("Sequential")]
    public class RaceLaunchRulesTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> messages = new List<string>();

        public RaceLaunchRulesTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => messages.Add(text);
            RaceGate.Clear(out _);
        }

        public void Dispose()
        {
            FactCapture.ArmForLoadedSave(false, "test");
            RaceGate.Clear(out _);
            ParsekLog.ResetTestOverrides();
        }

        internal static RaceLink Link(bool alternateSites)
        {
            ConfigNode node = RaceLinkCodecTests.BuildLinkNode();
            node.SetValue(RaceLinkCodec.KeyAlternateSites, alternateSites ? "True" : "False");
            RaceLink link;
            string reason;
            Assert.True(RaceLinkCodec.TryRead(node, out link, out reason), reason);
            return link;
        }

        [Theory]
        [InlineData("LaunchPad", false, false, true, "home")]
        [InlineData("Runway", false, true, true, "home")]
        [InlineData("LaunchPad", true, true, true, "home")]
        [InlineData("Desert_Airfield", false, true, false, "alternate-off")]
        [InlineData("Desert_Airfield", false, false, false, "alternate-off")]
        [InlineData("Desert_Airfield", true, true, true, "alternate")]
        [InlineData("Desert_Airfield", true, false, false, "expansion-missing")]
        [InlineData("Cove_Launch_Site", true, true, false, "unknown-site")]
        [InlineData("KKSite", true, true, false, "unknown-site")]
        [InlineData("launchpad", true, true, false, "unknown-site")]
        [InlineData("", true, true, false, "unknown-site")]
        [InlineData(null, true, true, false, "unknown-site")]
        public void Decide_Table(string site, bool alternateSites, bool makingHistory, bool allowed, string expected)
        {
            string reason;
            Assert.Equal(allowed, RaceLaunchRules.Decide(alternateSites, makingHistory, site, out reason));
            Assert.Equal(expected, reason);
        }

        [Fact]
        public void AlternateSites_AreTheOnesTheSiteTableKnows()
        {
            Assert.Equal(LaunchSiteRegistry.StockNames.OrderBy(n => n, StringComparer.Ordinal),
                RaceLaunchRules.AlternateSiteNames.Concat(new[] { "LaunchPad", "Runway" })
                    .OrderBy(n => n, StringComparer.Ordinal));
        }

        [Theory]
        [InlineData(false, "LaunchPad", "Cove_Launch_Site,Desert_Launch_Site,KKSite")]
        [InlineData(true, "LaunchPad,Desert_Launch_Site", "Cove_Launch_Site,KKSite")]
        public void List_KeepsOnlyTheRacesSites(bool alternateSites, string left, string hidden)
        {
            var sites = new List<string> { "LaunchPad", "Cove_Launch_Site", "Desert_Launch_Site", "KKSite" };
            RaceLaunchSiteListPatch.Filter(Link(alternateSites), sites, true);
            Assert.Equal(left, string.Join(",", sites));
            Assert.Single(logLines, l => l.Contains("[Race]") && l.Contains("taken off the list=" + hidden + " left=" + left));

            logLines.Clear();
            RaceLaunchSiteListPatch.Filter(Link(alternateSites), sites, true);
            Assert.Equal(left, string.Join(",", sites));
            Assert.Empty(logLines);
        }

        [Fact]
        public void RefusedLaunch_LogsAndPostsOneMessage()
        {
            Assert.False(RaceLaunchGuardPatch.Allow(Link(false), "Desert_Airfield", true));
            Assert.Single(logLines, l => l.Contains("[WARN][Race]")
                && l.Contains("launch refused site=Desert_Airfield reason=alternate-off alternateSites=False"));
            Assert.Equal(new[] { RaceLaunchRules.RefusedMessage }, messages);
        }

        [Fact]
        public void AllowedLaunch_SaysNothing()
        {
            Assert.True(RaceLaunchGuardPatch.Allow(Link(false), "LaunchPad", false));
            Assert.True(RaceLaunchGuardPatch.Allow(Link(true), "Desert_Airfield", true));
            Assert.Empty(messages);
            Assert.DoesNotContain(logLines, l => l.Contains("Launch rules"));
        }

        [Theory]
        [InlineData(true, false, true, false)]   // the race holds it off
        [InlineData(true, false, false, false)]
        [InlineData(true, true, true, true)]     // the race uses the sites: the player's own choice
        [InlineData(true, true, false, false)]
        [InlineData(false, false, true, true)]   // no race
        public void Hold_Table(bool race, bool alternateSites, bool before, bool after)
        {
            var difficulty = new GameParameters.DifficultyParams { AllowOtherLaunchSites = before };
            if (race)
                // Inert on purpose: the rule holds while Parsek is off.
                RaceGate.Apply(new RaceGateDecision(Link(alternateSites), true, "inert"), out _);

            Assert.Equal(before != after, ParsekRaceLaunchHold.Hold(difficulty, "test"));

            Assert.Equal(after, difficulty.AllowOtherLaunchSites);
            Assert.Equal(before != after ? 1 : 0,
                logLines.Count(l => l.Contains("[Race]") && l.Contains("switched off again at=test")));
        }

        [Fact]
        public void RaceScenarioLoad_SwitchesTheOptionOff()
        {
            HighLogic previous = HighLogic.fetch;
            try
            {
                // HighLogic.CurrentGame lives on HighLogic.fetch, which is null without the game.
                HighLogic.fetch = BackgroundRecorderCharacterizationSupport.Alive<HighLogic>();
                var game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
                game.Parameters = (GameParameters)FormatterServices.GetUninitializedObject(typeof(GameParameters));
                game.Parameters.Difficulty = new GameParameters.DifficultyParams { AllowOtherLaunchSites = true };
                HighLogic.CurrentGame = game;
                ConfigNode node = RaceLinkCodecTests.BuildLinkNode();
                node.SetValue(RaceLinkCodec.KeyAlternateSites, "False");
                var scenario = new ParsekRaceScenario();
                scenario.OnAwake();
                scenario.OnLoad(node);
                scenario.OnDestroy();
                Assert.False(game.Parameters.Difficulty.AllowOtherLaunchSites);
                Assert.Single(logLines, l => l.Contains("switched off again at=load"));
            }
            finally
            {
                HighLogic.fetch = previous;
            }
        }

        [Fact]
        public void Hold_NoGame_DoesNothing()
        {
            RaceGate.Apply(new RaceGateDecision(Link(false), false, "race"), out _);
            Assert.False(ParsekRaceLaunchHold.Hold("test"));
        }
    }
}
