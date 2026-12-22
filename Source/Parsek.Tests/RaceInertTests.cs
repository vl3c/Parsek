using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A single-player save stays a single-player save (multiplayer R1-04): the race gate answers
    /// "no" for it, adds nothing to it and writes at most one log line per game and scene.
    /// </summary>
    [Collection("Sequential")]
    public class RaceInertTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RaceInertTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RaceGate.Clear(out _);
        }

        public void Dispose()
        {
            RaceSession.Current?.Detach();
            RaceGate.Clear(out _);
            ParsekLog.ResetTestOverrides();
        }

        private static ParsekRaceBoot.GameFacts SinglePlayer(ConfigNode game, string folder)
        {
            return new ParsekRaceBoot.GameFacts
            {
                HasGame = true,
                RaceNode = ScenarioNodeLookup.FindInGameNode(game, RaceFormat.ScenarioModuleName),
                ActiveGameMode = true,
                SaveFolder = folder,
            };
        }

        [Fact]
        public void TheGoldenSinglePlayerSave_DecidesNoMark_AndIsNotTouched()
        {
            ConfigNode root = FixtureCorpus.LoadTextNode(Path.Combine(FormatGolden.VersionDir(1), "persistent.sfs"));
            ConfigNode game = root.GetNode("GAME");
            Assert.NotNull(game);
            int scenarios = game.GetNodes("SCENARIO").Length;
            Assert.True(scenarios > 0, "the golden save has no SCENARIO node, so this proves nothing");
            Assert.NotNull(ScenarioNodeLookup.FindInGameNode(game, ScenarioNodeLookup.ParsekScenarioName));
            string before = game.ToString();

            RaceGateDecision d = ParsekRaceBoot.DecideFor(SinglePlayer(game, "career"));
            Assert.False(d.HasRaceMark);
            Assert.False(d.IsRaceActive);
            Assert.Equal("no-mark", d.Reason);
            Assert.Equal(before, game.ToString());
            Assert.Equal(scenarios, game.GetNodes("SCENARIO").Length);
        }

        [Fact]
        public void ASinglePlayerSave_OpensNoSession_ReadsNoFile_AndLogsNothing()
        {
            ParsekRaceBoot.ApplyAfterLoad(ParsekRaceBoot.DecideFor(SinglePlayer(null, "career")), "FLIGHT");
            logLines.Clear();
            Assert.Null(ParsekRaceBoot.ReconcileSession(false));
            Assert.Null(ParsekRaceBoot.ReconcileSession(true));
            Assert.Null(RaceSession.Current);
            Assert.Null(RaceRuntime.Current);
            Assert.Empty(logLines);
        }

        [Fact]
        public void StockAddsTheRaceScenarioToNoGame()
        {
            var attribute = (KSPScenario)Assert.Single(
                typeof(ParsekRaceScenario).GetCustomAttributes(typeof(KSPScenario), false));
            Assert.Equal(ScenarioCreationOptions.None, attribute.createOptions);
        }

        [Fact]
        public void OneLogLinePerGameAndScene()
        {
            var boot = new ParsekRaceBoot();
            GameScenes[] session =
            {
                GameScenes.SPACECENTER, GameScenes.EDITOR, GameScenes.FLIGHT, GameScenes.FLIGHT,
                GameScenes.SPACECENTER, GameScenes.TRACKSTATION, GameScenes.SPACECENTER,
            };
            Action play = () =>
            {
                foreach (GameScenes scene in session)
                {
                    boot.DecideAtRequest(scene, SinglePlayer(null, "career"));
                    ParsekRaceBoot.ApplyAfterLoad(ParsekRaceBoot.DecideFor(SinglePlayer(null, "career")), "x");
                }
            };
            play();
            string[] race = logLines.Where(l => l.Contains("[Race]")).ToArray();
            Assert.Equal(4, race.Length);
            Assert.All(race, l => Assert.Contains("Gate: not a race save reason=no-mark", l));
            Assert.Equal(4, race.Distinct().Count());

            // The menu itself, and its settings and credits scenes, say nothing.
            boot.DecideAtRequest(GameScenes.MAINMENU, default(ParsekRaceBoot.GameFacts));
            boot.DecideAtRequest(GameScenes.SETTINGS, default(ParsekRaceBoot.GameFacts));
            Assert.Equal(4, logLines.Count(l => l.Contains("[Race]")));

            play();
            Assert.Equal(8, logLines.Count(l => l.Contains("[Race]")));
        }
    }
}
