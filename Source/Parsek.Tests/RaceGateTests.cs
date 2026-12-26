using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The race gate and its host (multiplayer R1-04 with R1-24): the decision table and its two
    /// answers, which game a scene request reads, the transitions, the correction after the load,
    /// and the log lines. What the live game hands the host is proved in game (RaceModeTests).
    /// </summary>
    [Collection("Sequential")]
    public class RaceGateTests : IDisposable
    {
        private const string Folder = "race save";
        private readonly List<string> logLines = new List<string>();

        public RaceGateTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekGameModeGate.ResetForTesting();
            RaceGate.Clear(out _);
            RaceSites.WorldForTesting = new FakeRaceSitesWorld();
            RaceSites.Reconcile(SitesState.Stock, "test");
        }

        public void Dispose()
        {
            RaceSession.Current?.Detach();
            RaceGate.Clear(out _);
            RaceSites.Reconcile(SitesState.Stock, "test");
            RaceSites.WorldForTesting = null;
            ParsekGameModeGate.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static ConfigNode Mark(string raceId = "race_a", string slot = "2")
        {
            ConfigNode node = RaceLinkCodecTests.BuildLinkNode();
            node.SetValue(RaceLinkCodec.KeyRaceId, raceId);
            node.SetValue(RaceLinkCodec.KeySiteSlot, slot);
            return node;
        }

        private static ParsekRaceBoot.GameFacts Facts(ConfigNode node, bool active = true, bool inert = false,
            string folder = Folder)
        {
            return new ParsekRaceBoot.GameFacts
            {
                HasGame = true, RaceNode = node, ActiveGameMode = active, ParsekInert = inert, SaveFolder = folder,
            };
        }

        private string[] GateLines(string containing)
        {
            return logLines.Where(l => l.Contains("[Race]") && l.Contains(containing)).ToArray();
        }

        // ------------------------------------------------------------------ the decision

        [Theory]
        [InlineData("none", true, false, false, false, "no-mark")]
        [InlineData("none", false, true, false, false, "no-mark")]
        [InlineData("valid", true, false, true, true, "race")]
        [InlineData("valid", true, true, true, false, "inert")]
        [InlineData("valid", false, true, false, false, "inactive-mode")]
        [InlineData("newer", true, false, false, false, "link-newer")]
        [InlineData("newer", true, true, false, false, "link-newer")]
        [InlineData("invalid", true, false, false, false, "link-invalid:bad-value:siteSlot")]
        [InlineData("empty", true, false, false, false, "link-invalid:missing:raceLinkFormat")]
        public void Decide_Table(string mark, bool activeMode, bool inert, bool hasMark, bool active, string reason)
        {
            ConfigNode node = mark == "none" ? null
                : mark == "empty" ? new ConfigNode("SCENARIO")
                : mark == "newer" ? RaceLinkCodecTests.BuildLinkNode("2")
                : Mark(slot: mark == "invalid" ? "4" : "2");
            RaceGateDecision d = RaceGate.Decide(node, activeMode, inert);
            Assert.Equal(hasMark, d.HasRaceMark);
            Assert.Equal(active, d.IsRaceActive);
            Assert.Equal(hasMark, d.Link != null);
            Assert.Equal(reason, d.Reason);
        }

        [Theory]
        [InlineData("BackupFailed")]
        [InlineData("LoadFault")]
        [InlineData("BackupFolder")]
        [InlineData("OffTimeline")]
        public void EveryInertStateOfAnActiveMode_KeepsTheMark_AndPausesTheRace(string state)
        {
            ParsekGameModeGate.SaveFolderOverrideForTesting = Folder;
            Assert.False(ParsekGameModeGate.IsInertInMode(Game.Modes.CAREER));
            if (state == "OffTimeline")
                OffTimelineMode.Enter(Folder, "back", 1.0, "test");
            else
                PreParsekBackup.ArmHold(Folder, "test",
                    (PreParsekBackup.HoldKind)Enum.Parse(typeof(PreParsekBackup.HoldKind), state));

            bool inert = ParsekGameModeGate.IsInertInMode(Game.Modes.CAREER);
            Assert.True(inert);
            RaceGateDecision d = RaceGate.Decide(Mark(), ParsekGameModeGate.IsActiveMode(Game.Modes.CAREER), inert);
            Assert.True(d.HasRaceMark);
            Assert.False(d.IsRaceActive);
            Assert.Equal("race_a", d.Link.RaceId);
        }

        [Fact]
        public void IsInertInMode_AgreesWithTheCurrentGameRead()
        {
            foreach (Game.Modes mode in Enum.GetValues(typeof(Game.Modes)))
            {
                ParsekGameModeGate.ModeOverrideForTesting = mode;
                Assert.Equal(ParsekGameModeGate.IsInertForCurrentGame, ParsekGameModeGate.IsInertInMode(mode));
                Assert.Equal(!ParsekGameModeGate.IsActiveMode(mode), ParsekGameModeGate.IsInertInMode(mode));
            }
        }

        [Fact]
        public void EntersFlightCache_OnlyForFlightResumedFromTheCache()
        {
            foreach (GameScenes scene in Enum.GetValues(typeof(GameScenes)))
                foreach (FlightDriver.StartupBehaviours startup in Enum.GetValues(typeof(FlightDriver.StartupBehaviours)))
                    Assert.Equal(
                        scene == GameScenes.FLIGHT && startup == FlightDriver.StartupBehaviours.RESUME_SAVED_CACHE,
                        ParsekRaceBoot.EntersFlightCache(scene, startup));
        }

        [Fact]
        public void Entered_TheGameAnnouncedInTheSameFrame_ExceptForAFlight()
        {
            ParsekRaceBoot.GameFacts read = Facts(Mark("race_a"));
            var announced = new ParsekRaceBoot.AnnouncedGame
                { HasGame = true, RaceNode = Mark("race_b"), Mode = Game.Modes.CAREER };
            foreach (GameScenes scene in Enum.GetValues(typeof(GameScenes)))
            {
                Assert.Same(scene == GameScenes.FLIGHT ? read.RaceNode : announced.RaceNode,
                    ParsekRaceBoot.Entered(scene, announced, true, read).RaceNode);
                Assert.Same(read.RaceNode, ParsekRaceBoot.Entered(scene, announced, false, read).RaceNode);
                Assert.Same(read.RaceNode,
                    ParsekRaceBoot.Entered(scene, default(ParsekRaceBoot.AnnouncedGame), true, read).RaceNode);
            }
        }

        [Fact]
        public void ReadAnnouncedGame_TakesTheGameNodeOrARootThatHoldsIt()
        {
            ConfigNode mark = Mark("race_a");
            var root = new ConfigNode("root");
            ConfigNode game = root.AddNode("GAME");
            game.AddValue("Mode", "CAREER");
            game.AddNode(mark);
            foreach (ConfigNode node in new[] { root, game })
            {
                ParsekRaceBoot.AnnouncedGame said = ParsekRaceBoot.ReadAnnouncedGame(node);
                Assert.True(said.HasGame);
                Assert.Equal(Game.Modes.CAREER, said.Mode);
                Assert.Equal(mark.ToString(), said.RaceNode.ToString());
            }
            game.SetValue("Mode", "MISSION");
            Assert.Equal(Game.Modes.MISSION, ParsekRaceBoot.ReadAnnouncedGame(root).Mode);

            Assert.False(ParsekRaceBoot.ReadAnnouncedGame(null).HasGame);
            Assert.False(ParsekRaceBoot.ReadAnnouncedGame(new ConfigNode("root")).HasGame);
        }

        // ------------------------------------------------------------------ apply and clear

        [Fact]
        public void Apply_ReturnsTheTransition_AndClearLeaves()
        {
            RaceGateDecision a = RaceGate.Decide(Mark("race_a"), true, false);
            RaceGateDecision previous;
            Assert.False(RaceGate.HasRaceMark);
            Assert.Null(RaceGate.CurrentLink);
            Assert.Equal(RaceGateTransition.Entered, RaceGate.Apply(a, out previous));
            Assert.Equal("no-mark", previous.Reason);
            Assert.True(RaceGate.HasRaceMark);
            Assert.True(RaceGate.IsRaceActive);
            Assert.Equal("race_a", RaceGate.CurrentLink.RaceId);

            // The next scene of the same race, and the same race with Parsek off: no transition.
            Assert.Equal(RaceGateTransition.None, RaceGate.Apply(RaceGate.Decide(Mark("race_a"), true, false), out previous));
            Assert.Equal(RaceGateTransition.None, RaceGate.Apply(RaceGate.Decide(Mark("race_a"), true, true), out previous));
            Assert.True(RaceGate.HasRaceMark);
            Assert.False(RaceGate.IsRaceActive);

            Assert.Equal(RaceGateTransition.Switched, RaceGate.Apply(RaceGate.Decide(Mark("race_b"), true, false), out previous));
            Assert.Equal("race_a", previous.Link.RaceId);
            Assert.Equal(RaceGateTransition.Switched, RaceGate.Apply(RaceGate.Decide(Mark("race_b", "3"), true, false), out previous));

            Assert.Equal(RaceGateTransition.LeftRace, RaceGate.Clear(out previous));
            Assert.Equal("race_b", previous.Link.RaceId);
            Assert.False(RaceGate.HasRaceMark);
            Assert.False(RaceGate.IsRaceActive);
            Assert.Null(RaceGate.CurrentLink);
            Assert.Equal(RaceGateTransition.None, RaceGate.Clear(out previous));
        }

        [Fact]
        public void SameLink_ComparesEveryFieldOfTheMark()
        {
            RaceLink link = RaceGate.Decide(Mark(), true, false).Link;
            Assert.True(RaceGate.SameLink(link, RaceGate.Decide(Mark(), true, false).Link));
            var other = new Dictionary<string, string>
            {
                [RaceLinkCodec.KeySiteSlot] = "1",
                [RaceLinkCodec.KeyAlternateSites] = "False",
            };
            int compared = 0;
            foreach (string key in RaceLinkCodecTests.RequiredKeys)
            {
                if (key == RaceLinkCodec.KeyRaceLinkFormat) continue;   // one readable value while current is 1
                ConfigNode node = Mark();
                string value;
                node.SetValue(key, other.TryGetValue(key, out value) ? value : "different");
                RaceLink changed = RaceGate.Decide(node, true, false).Link;
                Assert.NotNull(changed);
                Assert.False(RaceGate.SameLink(link, changed), key + " is not compared");
                compared++;
            }
            // The optional keys, absent from the first marks.
            foreach (string[] optional in new[]
            {
                new[] { RaceLinkCodec.KeyPartSets, "breaking-ground" },
                new[] { RaceLinkCodec.KeyContentTableId, "race-content-1" },
                new[] { RaceLinkCodec.KeyAllowUnscoredPlay, "False" },
                new[] { RaceLinkCodec.KeyAllowTeleportTest, "False" },
            })
            {
                ConfigNode node = Mark();
                node.SetValue(optional[0], optional[1], true);
                RaceLink changed = RaceGate.Decide(node, true, false).Link;
                Assert.False(RaceGate.SameLink(link, changed), optional[0] + " is not compared");
                Assert.True(RaceGate.SameLink(changed, RaceGate.Decide(node, true, false).Link));
                compared++;
            }
            Assert.Equal(typeof(RaceLink).GetFields(System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic).Length - 1, compared);
        }

        // ------------------------------------------------------------------ the host

        [Fact]
        public void Host_RaceSave_LogsBothAnswers_AndTheMainMenuClears()
        {
            var boot = new ParsekRaceBoot();
            boot.DecideAtRequest(GameScenes.SPACECENTER, Facts(Mark()));
            Assert.Single(GateLines("Gate: race save raceId=race_a "));
            Assert.Contains(logLines, l => l.Contains("slot=2 scene=SPACECENTER mark=True active=True reason=race"));
            Assert.Single(GateLines("Gate: transition entered from=none (no-mark) to=race_a/"));

            boot.DecideAtRequest(GameScenes.FLIGHT, Facts(Mark(), inert: true));
            Assert.Contains(logLines, l => l.Contains("slot=2 scene=FLIGHT mark=True active=False reason=inert"));
            Assert.Single(GateLines("Gate: transition"));

            boot.DecideAtRequest(GameScenes.MAINMENU, default(ParsekRaceBoot.GameFacts));
            Assert.False(RaceGate.HasRaceMark);
            Assert.Single(GateLines("Gate: cleared at main menu"));
            Assert.Single(GateLines("Gate: transition left from=race_a/"));
        }

        [Fact]
        public void Host_RaceToSinglePlayer_WithoutTheMainMenu_Leaves_AndRaceAToRaceBSwitches()
        {
            var boot = new ParsekRaceBoot();
            boot.DecideAtRequest(GameScenes.SPACECENTER, Facts(Mark("race_a")));
            boot.DecideAtRequest(GameScenes.SPACECENTER, Facts(Mark("race_b"), folder: "other"));
            Assert.Single(GateLines("Gate: transition switched from=race_a/"));
            Assert.Equal("race_b", RaceGate.CurrentLink.RaceId);

            boot.DecideAtRequest(GameScenes.SPACECENTER, Facts(null, folder: "career"));
            Assert.False(RaceGate.HasRaceMark);
            Assert.Single(GateLines("Gate: transition left from=race_b/"));
            Assert.Single(GateLines("Gate: not a race save reason=no-mark scene=SPACECENTER"));
        }

        [Fact]
        public void ASecondDecisionThatDiffers_ReplacesTheFirst_AndIsLogged()
        {
            var boot = new ParsekRaceBoot();
            boot.DecideAtRequest(GameScenes.SPACECENTER, Facts(Mark("race_a")));

            ParsekRaceBoot.ApplyAfterLoad(RaceGate.Decide(Mark("race_a"), true, false), "SPACECENTER");
            Assert.Empty(GateLines("Gate: corrected after load"));

            // The load turned Parsek off: the mark stays, no transition.
            ParsekRaceBoot.ApplyAfterLoad(RaceGate.Decide(Mark("race_a"), true, true), "SPACECENTER");
            Assert.True(RaceGate.HasRaceMark);
            Assert.False(RaceGate.IsRaceActive);
            string corrected = Assert.Single(GateLines("Gate: corrected after load"));
            Assert.Contains("(race) to=race_a/", corrected);
            Assert.Contains("(inert) site=SPACECENTER", corrected);
            Assert.Single(GateLines("Gate: transition"));

            // The loaded game carries no mark after all.
            ParsekRaceBoot.ApplyAfterLoad(ParsekRaceBoot.DecideFor(Facts(null)), "SPACECENTER");
            Assert.False(RaceGate.HasRaceMark);
            Assert.Equal(2, GateLines("Gate: corrected after load").Length);
            Assert.Single(GateLines("Gate: transition left"));
        }

        // ------------------------------------------------------------------ the race scenario's half

        private static ParsekRaceScenario Load(ConfigNode node)
        {
            var scenario = new ParsekRaceScenario();
            scenario.OnAwake();
            scenario.OnLoad(node);
            return scenario;
        }

        [Fact]
        public void TheLoadedNodeWins_AndAnotherMarkIsWarnedAbout()
        {
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
            var boot = new ParsekRaceBoot();
            boot.DecideAtRequest(GameScenes.SPACECENTER, Facts(Mark("race_a")));

            Load(Mark("race_a"));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]"));
            Assert.Empty(GateLines("Gate: corrected after load"));

            Load(Mark("race_b"));
            Assert.Equal("race_b", RaceGate.CurrentLink.RaceId);
            Assert.Single(logLines, l => l.Contains("[WARN]")
                && l.Contains("the loaded race mark is not the one of the scene request, loaded=race_b/"));
            Assert.Single(GateLines("Gate: transition switched from=race_a/"));
        }

        [Fact]
        public void AnInertLoad_KeepsTheMark_ThoughTheScenarioReadsNoLink()
        {
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
            ParsekGameModeGate.SaveFolderOverrideForTesting = Folder;
            OffTimelineMode.Enter(Folder, "back", 1.0, "test");
            ParsekRaceScenario scenario = Load(Mark("race_a"));
            Assert.Null(scenario.Link);
            Assert.True(RaceGate.HasRaceMark);
            Assert.False(RaceGate.IsRaceActive);
            Assert.Equal("race_a", RaceGate.CurrentLink.RaceId);
        }

        [Fact]
        public void AMissionGameWithAMark_IsNoRace()
        {
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.MISSION;
            Load(Mark("race_a"));
            Assert.False(RaceGate.HasRaceMark);
            Assert.False(RaceGate.IsRaceActive);
        }
    }
}
