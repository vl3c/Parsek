using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A stock Fly click and the FLIGHT load it causes (todo FLY-INTENT-EXPIRES-ON-SLOW-LOAD):
    /// the click must outlive a load of any length and must never reach another flight. Each
    /// story runs the production steps in the game's order: arm, stock's save, the
    /// <c>HighLogic.LoadScene</c> postfix, the new scene's scenario load, <c>onFlightReady</c>,
    /// the consume decision.
    /// </summary>
    [Collection("Sequential")]
    public class StockActionIntentLoadTieTests : IDisposable
    {
        private const uint Target = 2614652043u;

        private readonly List<string> logLines = new List<string>();
        private readonly GameScenes priorScene = HighLogic.LoadedScene;
        private int frame = 500;
        private float realtime = 100f;
        private ParsekScenario scenario = new ParsekScenario();

        public StockActionIntentLoadTieTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            StockActionIntentLoadTie.ResetForTesting();
            StockActionIntentLoadTie.FrameForTesting = () => frame;
            StockActionIntentLoadTie.RealtimeForTesting = () => realtime;
            HighLogic.LoadedScene = GameScenes.TRACKSTATION;
        }

        public void Dispose()
        {
            HighLogic.LoadedScene = priorScene;
            StockActionIntentLoadTie.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private StockActionIntentMarker Click(
            StockActionType action = StockActionType.TrackingStationFly, uint target = Target)
        {
            var marker = new StockActionIntentMarker
            {
                IntentId = Guid.NewGuid(),
                Action = action,
                TargetVesselPersistentId = target,
                SourceScene = StockActionSourceScene.TrackingStation,
                CapturedRealtime = realtime,
                CapturedUT = 0.0,
                ProcessSessionId = ParsekProcess.ProcessSessionId,
            };
            scenario.ArmStockActionIntent(marker);
            return marker;
        }

        private ConfigNode Save()
        {
            var node = new ConfigNode("PARSEK");
            scenario.CurrentStockActionIntent?.SaveInto(node);
            return node;
        }

        private static void StartLoad(GameScenes destination, bool ran = true)
        {
            HighLogic_LoadScene_Outcome_Patch.Prefix(ran, out bool state);
            HighLogic_LoadScene_Outcome_Patch.Postfix(destination, state);
        }

        // The new scene's own scenario instance reads the file, `seconds` after the last step.
        private void Arrive(GameScenes scene, ConfigNode save, float seconds)
        {
            realtime += seconds;
            frame += 40;
            HighLogic.LoadedScene = scene;
            scenario = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(scenario);
            MethodInfo load = typeof(ParsekScenario).GetMethod(
                "LoadRewindStagingState", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(load);
            load.Invoke(scenario, new object[] { save });
        }

        private StockActionIntentConsumeDecision.Outcome Consume(uint activePid = Target)
        {
            return StockActionIntentConsumeDecision.Evaluate(
                scenario.CurrentStockActionIntent, activePid, ParsekProcess.ProcessSessionId,
                realtime, 0.0, missedSwitchRecoveryInProgress: false, activeSessionFocusedPid: 0u,
                targetIsOnSurface: false, load: StockActionIntentLoadTie.Current);
        }

        // ---------- the click outlives its own load ----------

        [Theory]
        [InlineData(StockActionType.TrackingStationFly, 2f, 1f, "2.0")]
        [InlineData(StockActionType.TrackingStationFly, 16.2f, 1f, "16.2")]
        [InlineData(StockActionType.KscMarkerFly, 16.2f, 1f, "16.2")]
        [InlineData(StockActionType.TrackingStationFly, 3f, 40f, "3.0")]
        [InlineData(StockActionType.KscMarkerFly, 300f, 120f, "300.0")]
        public void FlyClick_OutlivesItsOwnLoad_HoweverLong(
            object action, float toOnLoad, float toFlightReady, string ageText)
        {
            StockActionIntentMarker click = Click((StockActionType)action);
            ConfigNode save = Save();
            StartLoad(GameScenes.FLIGHT);
            Arrive(GameScenes.FLIGHT, save, toOnLoad);

            Assert.NotNull(scenario.CurrentStockActionIntent);
            Assert.Equal(click.IntentId, scenario.CurrentStockActionIntent.IntentId);
            Assert.Contains(logLines, l => l.Contains("[SwitchIntent]")
                && l.Contains("intent kept-armed on OnLoad") && l.Contains("ageS=" + ageText));

            realtime += toFlightReady;
            StockActionIntentLoadTie.NoteFlightReady(realtime);
            Assert.Equal(StockActionIntentConsumeDecision.Outcome.Authorized, Consume());
        }

        // catches: a mod that refuses the click's load and repeats it seconds later losing the click.
        [Fact]
        public void HeldLoad_TheClickWaitsForItsRepeat()
        {
            Click();
            ConfigNode save = Save();
            StartLoad(GameScenes.FLIGHT, ran: false);
            frame += 300;
            StartLoad(GameScenes.FLIGHT);
            Arrive(GameScenes.FLIGHT, save, 20f);
            Assert.Equal(StockActionIntentConsumeDecision.Outcome.Authorized, Consume());
            Assert.Equal(StockActionIntentConsumeDecision.Outcome.TargetMismatch, Consume(activePid: 7u));
        }

        [Fact]
        public void HeldLoad_AnotherSceneDropsTheClick()
        {
            Click();
            StartLoad(GameScenes.FLIGHT, ran: false);
            frame += 300;
            StartLoad(GameScenes.SPACECENTER);
            Assert.Equal(StockActionIntentLoadStage.None, StockActionIntentLoadTie.Current.Stage);
        }

        [Fact]
        public void SecondPressWhileTheOldSceneGoesAway_KeepsTheClick()
        {
            Click();
            ConfigNode save = Save();
            StartLoad(GameScenes.FLIGHT);
            frame++;
            StartLoad(GameScenes.FLIGHT);
            Arrive(GameScenes.FLIGHT, save, 20f);
            Assert.Equal(StockActionIntentConsumeDecision.Outcome.Authorized, Consume());
            Assert.Equal(StockActionIntentConsumeDecision.Outcome.TargetMismatch, Consume(activePid: 7u));
        }

        [Fact]
        public void SecondClickOnAnotherShip_OnlyTheSecondCounts()
        {
            StockActionIntentMarker first = Click();
            ConfigNode firstSave = Save();
            frame++;
            StockActionIntentMarker second = Click(target: 77u);
            ConfigNode save = Save();
            StartLoad(GameScenes.FLIGHT);

            Assert.False(StockActionIntentLoadTie.Current.IsLoadOf(first.IntentId));
            Assert.True(StockActionIntentLoadTie.Current.IsLoadOf(second.IntentId));
            Arrive(GameScenes.FLIGHT, save, 20f);
            Assert.Equal(StockActionIntentConsumeDecision.Outcome.Authorized, Consume(activePid: 77u));
            Arrive(GameScenes.FLIGHT, firstSave, 0f);
            Assert.Null(scenario.CurrentStockActionIntent);
        }

        // ---------- an old click never reaches another flight, also on a fast PC ----------

        // Stock's FlyVessel only posts a message for an object that is not Owned; the player then
        // leaves for the Space Center within a second.
        [Fact]
        public void RefusedFly_ThenTheSpaceCenter_DropsTheClick()
        {
            Click();
            ConfigNode save = Save();
            frame += 60;
            StartLoad(GameScenes.SPACECENTER);
            Arrive(GameScenes.SPACECENTER, save, 0.5f);

            Assert.Null(scenario.CurrentStockActionIntent);
            Assert.Contains(logLines, l => l.Contains("click no longer waits for a flight")
                && l.Contains("reason=other-scene-load"));
            Assert.Contains(logLines, l => l.Contains("reason=stale-intent-not-its-load"));
        }

        [Fact]
        public void RefusedFly_ThenAnotherFlightLoad_DropsTheClick()
        {
            Click();
            ConfigNode save = Save();
            frame++;
            StartLoad(GameScenes.FLIGHT);
            Arrive(GameScenes.FLIGHT, save, 0.5f);
            Assert.Null(scenario.CurrentStockActionIntent);
            Assert.Contains(logLines, l => l.Contains("reason=click-started-no-load"));
        }

        // A refused load in a later frame than the click is somebody else's.
        [Fact]
        public void LoadRefusedAfterTheClicksFrame_IsNotTheClicksLoad()
        {
            Click();
            frame += 10;
            StartLoad(GameScenes.FLIGHT, ran: false);
            Assert.Equal(StockActionIntentLoadStage.Clicked, StockActionIntentLoadTie.Current.Stage);
            StartLoad(GameScenes.FLIGHT);
            Assert.Equal(StockActionIntentLoadStage.None, StockActionIntentLoadTie.Current.Stage);
        }

        [Fact]
        public void FlightThatFailsToStart_AndFallsBackToTheSpaceCenter_DropsTheClick()
        {
            Click();
            ConfigNode save = Save();
            StartLoad(GameScenes.FLIGHT);
            frame += 30;
            StartLoad(GameScenes.SPACECENTER);
            Arrive(GameScenes.SPACECENTER, save, 1f);
            Assert.Null(scenario.CurrentStockActionIntent);
        }

        [Fact]
        public void AnotherSaveThroughTheMainMenu_DropsTheClick()
        {
            Click();
            ConfigNode save = Save();
            StartLoad(GameScenes.FLIGHT);
            frame += 30;
            StartLoad(GameScenes.MAINMENU);
            frame += 30;
            StartLoad(GameScenes.FLIGHT);
            Arrive(GameScenes.FLIGHT, save, 1f);
            Assert.Null(scenario.CurrentStockActionIntent);
        }

        [Fact]
        public void QuickloadBeforeTheConsume_DropsTheClick()
        {
            Click();
            ConfigNode save = Save();
            StartLoad(GameScenes.FLIGHT);
            Arrive(GameScenes.FLIGHT, save, 1f);
            Assert.NotNull(scenario.CurrentStockActionIntent);

            ConfigNode quicksave = Save();
            StartLoad(GameScenes.FLIGHT);
            Arrive(GameScenes.FLIGHT, quicksave, 1f);
            Assert.Null(scenario.CurrentStockActionIntent);
            Assert.Contains(logLines, l => l.Contains("reason=later-flight-load"));
        }

        // persistent.sfs keeps the marker stock saved at the click until the next save.
        [Fact]
        public void SpentClick_ReadBackFromTheFileItWasSavedIn_IsStale()
        {
            Click();
            ConfigNode save = Save();
            StartLoad(GameScenes.FLIGHT);
            Arrive(GameScenes.FLIGHT, save, 1f);
            scenario.ClearStockActionIntent("consumed-into-segment");

            Arrive(GameScenes.FLIGHT, save, 0.5f);
            Assert.Null(scenario.CurrentStockActionIntent);
        }

        [Fact]
        public void UnconsumedClick_ExpiresTenSecondsAfterFlightReady_AndASecondReadyDoesNotRestartIt()
        {
            Click();
            ConfigNode save = Save();
            StartLoad(GameScenes.FLIGHT);
            Arrive(GameScenes.FLIGHT, save, 60f);
            StockActionIntentLoadTie.NoteFlightReady(realtime);
            realtime += 9.5f;
            Assert.Equal(StockActionIntentConsumeDecision.Outcome.Authorized, Consume());
            StockActionIntentLoadTie.NoteFlightReady(realtime);
            realtime += 1f;
            Assert.Equal(StockActionIntentConsumeDecision.Outcome.StaleIntentTtlExpired, Consume());
        }

        // ---------- the map Switch-To is consumed inside its click ----------

        [Fact]
        public void MapSwitchTo_WaitsForNoLoad_AndKeepsItsTwoSecondLimit()
        {
            Click(StockActionType.MapSwitchTo);
            Assert.Equal(StockActionIntentLoadStage.None, StockActionIntentLoadTie.Current.Stage);
            Assert.Equal(StockActionIntentConsumeDecision.Outcome.Authorized, Consume());
            realtime += 2.5f;
            Assert.Equal(StockActionIntentConsumeDecision.Outcome.StaleIntentTtlExpired, Consume());
        }

        // ---------- pure stage moves ----------

        [Theory]
        [InlineData(StockActionIntentLoadStage.None, 5, 5, GameScenes.FLIGHT, StockActionIntentLoadStage.None, null)]
        [InlineData(StockActionIntentLoadStage.Clicked, 5, 5, GameScenes.FLIGHT, StockActionIntentLoadStage.Loading, null)]
        [InlineData(StockActionIntentLoadStage.Clicked, 5, 6, GameScenes.FLIGHT, StockActionIntentLoadStage.None, "click-started-no-load")]
        [InlineData(StockActionIntentLoadStage.Clicked, -1, -1, GameScenes.FLIGHT, StockActionIntentLoadStage.None, "click-started-no-load")]
        [InlineData(StockActionIntentLoadStage.Clicked, 5, 5, GameScenes.EDITOR, StockActionIntentLoadStage.None, "other-scene-load")]
        [InlineData(StockActionIntentLoadStage.Loading, 5, 9, GameScenes.FLIGHT, StockActionIntentLoadStage.Loading, null)]
        [InlineData(StockActionIntentLoadStage.Loading, 5, 9, GameScenes.SPACECENTER, StockActionIntentLoadStage.None, "other-scene-load")]
        [InlineData(StockActionIntentLoadStage.Loaded, 5, 9, GameScenes.FLIGHT, StockActionIntentLoadStage.None, "later-flight-load")]
        [InlineData(StockActionIntentLoadStage.FlightReady, 5, 9, GameScenes.FLIGHT, StockActionIntentLoadStage.None, "later-flight-load")]
        public void AfterSceneLoadStarted_Cases(object stage, int clickFrame, int nowFrame,
            GameScenes destination, object expected, string expectedReason)
        {
            Assert.Equal((StockActionIntentLoadStage)expected, StockActionIntentLoadTie.AfterSceneLoadStarted(
                (StockActionIntentLoadStage)stage, clickFrame, nowFrame, destination, out string reason));
            Assert.Equal(expectedReason, reason);
        }

        [Theory]
        [InlineData(StockActionIntentLoadStage.Loading, GameScenes.FLIGHT, StockActionIntentLoadStage.Loaded, null)]
        [InlineData(StockActionIntentLoadStage.FlightReady, GameScenes.FLIGHT, StockActionIntentLoadStage.FlightReady, null)]
        [InlineData(StockActionIntentLoadStage.Clicked, GameScenes.FLIGHT, StockActionIntentLoadStage.None, "click-started-no-load")]
        [InlineData(StockActionIntentLoadStage.Loading, GameScenes.SPACECENTER, StockActionIntentLoadStage.None, "loaded-other-scene")]
        public void AfterScenarioLoaded_Cases(object stage, GameScenes scene, object expected, string expectedReason)
        {
            Assert.Equal((StockActionIntentLoadStage)expected, StockActionIntentLoadTie.AfterScenarioLoaded(
                (StockActionIntentLoadStage)stage, scene, out string reason));
            Assert.Equal(expectedReason, reason);
        }

        // ---------- wiring the stories above cannot run ----------

        [Fact]
        public void OnFlightReady_StartsTheLimitBeforeItsFirstEarlyReturn()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string source = SourceScanText.StripCSharpComments(
                ParsekFlightSourceFiles.ReadAll(Path.Combine(root, "Source", "Parsek")));
            int method = source.IndexOf("void OnFlightReady()", StringComparison.Ordinal);
            Assert.True(method >= 0);
            int note = source.IndexOf("StockActionIntentLoadTie.NoteFlightReady(", method, StringComparison.Ordinal);
            int firstReturn = source.IndexOf("return;", method, StringComparison.Ordinal);
            Assert.True(note > method && note < firstReturn);
        }
    }
}
