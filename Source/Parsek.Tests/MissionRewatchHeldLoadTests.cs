using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A Mission Rewatch whose own scene loads another mod holds back and repeats later, or never
    /// (docs/dev/design-mission-rewatch.md 6.1; todo REWATCH-HELD-SCENE-LOAD).
    /// </summary>
    [Collection("Sequential")]
    public class MissionRewatchHeldLoadTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> order = new List<string>();
        private float now;
        private bool restoreOk = true;

        public MissionRewatchHeldLoadTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (m, d) => { };
            CameraDroneIdentity.ResetForTesting();
            RewatchSession.ResetForTesting();
            RewatchSession.RealtimeForTesting = () => now;
            RewatchSession.RestoreForTesting = () =>
            {
                order.Add("restore");
                return new RewatchReturnPoint.RestoreOutcome { Ok = restoreOk, Verified = restoreOk, Restored = 1 };
            };
            RewatchSession.ColdReturnForTesting = () => order.Add("return");
            RewatchSession.MainMenuReturnForTesting = () => order.Add("menu");
            RewatchSession.ReassertFlightStartForTesting = () => order.Add("reassert");
            RewatchSession.DisarmFlightStartForTesting = () => order.Add("disarm");
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            CameraDroneIdentity.ResetForTesting();
            RewatchSession.ResetForTesting();
        }

        // Entering as BeginEnteringCore leaves it: the permission set, then the start asked for.
        private void AskFlightStart(bool held)
        {
            RewatchSession.SetStateForTesting(RewatchState.Entering, "t1", "r1");
            RewatchSession.SetFlightInitialSavePendingForTesting(true, ownFlightLoadExpected: true);
            if (!held)
                Assert.True(RewatchSession.AllowSceneLoad("FLIGHT"));
            RewatchSession.NoteFlightStartAsked(null, null);
        }

        private static void Ticks(int n)
        {
            for (int i = 0; i < n; i++)
                RewatchSession.Tick();
        }

        private void AssertNoHeldLines()
        {
            Assert.DoesNotContain(logLines, l => l.Contains("held") || l.Contains("after a hold")
                || l.Contains("permission taken back") || l.Contains("Scene load refused"));
        }

        [Fact]
        public void PlainStart_LeavesNoPermissionAndNoTrace()
        {
            AskFlightStart(held: false);
            Assert.False(RewatchSession.IsFlightStartHeld);
            Assert.False(RewatchSession.AllowSceneLoad("FLIGHT"));
            Assert.Empty(order);
            Assert.DoesNotContain(logLines, l => l.Contains("held") || l.Contains("after a hold"));
        }

        [Fact]
        public void PlainVisit_ReturnsWithOneAskAndNoDisarm()
        {
            AskFlightStart(held: false);
            RewatchSession.OnScenarioLoad(GameScenes.FLIGHT, null);
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            RewatchSession.SetFlightInitialSavePendingForTesting(false, false);
            RewatchSession.ColdReturnForTesting = () =>
            {
                order.Add("return");
                Assert.True(RewatchSession.AllowSceneLoad("SPACECENTER"));
            };
            RewatchSession.Leave(RewatchLeaveReason.Seam);
            Ticks(RewatchSession.RestoreQueueTicks);
            now = 500f;
            Ticks(3);
            Assert.Equal(new[] { "restore", "return" }, order);
            AssertNoHeldLines();
        }

        // catches: the permission dropped with the refused call, so the mod's own repeat of the
        // flight start is refused as a foreign load and the Rewatch never starts.
        [Fact]
        public void HeldStart_KeepsThePermissionForOneRepeat()
        {
            AskFlightStart(held: true);
            Assert.True(RewatchSession.IsFlightStartHeld);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Flight start held: another mod held"));
            now = 100f;
            Ticks(3);
            Assert.True(RewatchSession.AllowSceneLoad("FLIGHT"));
            Assert.Equal(new[] { "reassert" }, order);
            Assert.False(RewatchSession.AllowSceneLoad("FLIGHT"));
            RewatchSession.OnScenarioLoad(GameScenes.FLIGHT, null);
            Assert.False(RewatchSession.IsFlightStartHeld);
            Assert.Equal(RewatchState.Entering, RewatchSession.State);
            Assert.DoesNotContain(logLines, l => l.Contains("Aborted phase="));
        }

        // catches: a leave asked for while the flight start is held putting the save back before
        // the held flight loads and saves the rewound game over it.
        [Fact]
        public void HeldStart_ALeaveMeanwhileRestoresOnceAfterFlightReady()
        {
            AskFlightStart(held: true);
            Assert.False(RewatchSession.AllowSceneLoad("EDITOR"));
            Ticks(RewatchSession.RestoreQueueTicks + 2);
            Assert.Empty(order);
            Assert.True(RewatchSession.AllowSceneLoad("FLIGHT"));
            RewatchSession.OnScenarioLoad(GameScenes.FLIGHT, null);
            RewatchSession.OnFlightReady(null);
            Ticks(RewatchSession.RestoreQueueTicks);
            Assert.Equal(new[] { "reassert", "restore", "return" }, order);
        }

        // catches: the bound passing with the permission still set (the late repeat then starts the
        // rewound game over the restored save), or the prepared start left pointing at that game.
        [Fact]
        public void HeldStart_NeverRepeated_RevokesRestoresDisarmsThenReturns()
        {
            AskFlightStart(held: true);
            now = (float)RewatchDecisions.EnteringOuterTimeoutSeconds - 1f;
            RewatchSession.Tick();
            Assert.Empty(order);
            now = (float)RewatchDecisions.EnteringOuterTimeoutSeconds;
            RewatchSession.Tick();
            // The restore is queued, not run: a repeat landing here is already refused.
            Assert.Empty(order);
            Assert.False(RewatchSession.AllowSceneLoad("FLIGHT"));
            Ticks(RewatchSession.RestoreQueueTicks);
            Assert.Equal(new[] { "restore", "disarm", "return" }, order);
            Assert.Equal(RewatchState.Returning, RewatchSession.State);
            Assert.False(RewatchSession.AllowSceneLoad("FLIGHT"));
            Assert.Contains(logLines, l => l.Contains("Scene load refused dest=FLIGHT state=Returning"));
            Assert.True(RewatchSession.AllowSceneLoad("SPACECENTER"));
        }

        [Fact]
        public void HeldStart_AFailedRestoreKeepsTheStartToDisarmForTheNextLeave()
        {
            restoreOk = false;
            AskFlightStart(held: true);
            now = (float)RewatchDecisions.EnteringOuterTimeoutSeconds;
            Ticks(1 + RewatchSession.RestoreQueueTicks);
            Assert.DoesNotContain("disarm", order);
            Assert.DoesNotContain("return", order);
            Assert.Equal(RewatchState.Entering, RewatchSession.State);
            Assert.False(RewatchSession.AllowSceneLoad("FLIGHT"));
            restoreOk = true;
            order.Clear();
            now += (float)RewatchDecisions.RestoreRetryCooldownSeconds + 1f;
            Ticks(1 + RewatchSession.RestoreQueueTicks);
            Assert.Equal(new[] { "restore", "disarm", "return" }, order);
        }

        [Theory]
        [InlineData(false, "SPACECENTER", true)]
        [InlineData(false, "MAINMENU", true)]
        [InlineData(false, "FLIGHT", false)]
        [InlineData(false, "TRACKSTATION", false)]
        [InlineData(false, "EDITOR", false)]
        [InlineData(true, "SPACECENTER", false)]
        [InlineData(true, "MAINMENU", true)]
        [InlineData(true, "FLIGHT", false)]
        public void Returning_LetsOnlyTheReturnsOwnSceneThrough(bool toMainMenu, string dest, bool allowed)
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t1", "r1");
            RewatchSession.RequestPauseMenuExit(toMainMenu);
            RewatchSession.SetStateForTesting(RewatchState.Returning, "t1", "r1");
            Assert.Equal(allowed, RewatchSession.AllowSceneLoad(dest));
        }

        // catches: a return load a mod refuses and never repeats leaving the player in the rewound
        // flight for good, with the session in Returning and the save already put back.
        [Theory]
        [InlineData(false, "return", "SPACECENTER")]
        [InlineData(true, "menu", "MAINMENU")]
        public void HeldReturn_IsAskedForAgainUntilTheGateSeesIt(bool toMainMenu, string ask, string dest)
        {
            RewatchSession.SetStateForTesting(RewatchState.Ending, "t1", "r1");
            RewatchSession.RequestPauseMenuExit(toMainMenu);
            Ticks(1 + RewatchSession.RestoreQueueTicks);
            Assert.Equal(new[] { "restore", ask }, order);
            now = (float)RewatchDecisions.ReturnLoadRetrySeconds - 0.1f;
            Ticks(3);
            Assert.Equal(2, order.Count);
            now = (float)RewatchDecisions.ReturnLoadRetrySeconds;
            Ticks(3);
            Assert.Equal(new[] { "restore", ask, ask }, order);
            Assert.Single(logLines.Where(l => l.Contains("Return load held:")));
            Assert.True(RewatchSession.AllowSceneLoad(dest));
            now += 100f;
            Ticks(3);
            Assert.Equal(3, order.Count);
        }

        [Fact]
        public void ShouldAskReturnLoadAgain_OnlyWhileUnseenAndLate()
        {
            Assert.False(RewatchDecisions.ShouldAskReturnLoadAgain(false, 1000));
            Assert.False(RewatchDecisions.ShouldAskReturnLoadAgain(true, RewatchDecisions.ReturnLoadRetrySeconds - 0.01));
            Assert.True(RewatchDecisions.ShouldAskReturnLoadAgain(true, RewatchDecisions.ReturnLoadRetrySeconds));
        }

        // catches: a save while the return's load is held (stock saves "persistent" before a Space
        // Center building asks for its scene) writing the rewound game over the career just put back.
        [Theory]
        [InlineData((int)RewatchState.Idle, false)]
        [InlineData((int)RewatchState.Preparing, false)]
        [InlineData((int)RewatchState.Rewinding, false)]
        [InlineData((int)RewatchState.Entering, false)]
        [InlineData((int)RewatchState.Watching, false)]
        [InlineData((int)RewatchState.Ending, false)]
        [InlineData((int)RewatchState.Restoring, false)]
        [InlineData((int)RewatchState.Returning, true)]
        public void Saves_AreRefusedOnlyBetweenThePutBackAndTheReturnsLoad(int state, bool refused)
        {
            RewatchSession.SetStateForTesting((RewatchState)state, "t1", "r1");
            Assert.Equal(refused, RewatchHooks.CallRefusesSaves());
            var args = new object[] { "persistent", null };
            bool goesOn = (bool)typeof(RewatchReturnSavePatch).GetMethod("Prefix",
                BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args);
            Assert.Equal(!refused, goesOn);
            Assert.Equal(refused ? "" : null, (string)args[1]);
            Assert.Equal(refused, logLines.Any(l => l.Contains("[Rewatch]")
                && l.Contains("Save refused name=persistent state=Returning")));
        }

        [Fact]
        public void ReturnSavePatch_CoversEveryStockOverloadThatWritesAFile()
        {
            List<MethodBase> targets = RewatchReturnSavePatch.ResolveTargets();
            Assert.Equal(4, targets.Count);
            Assert.Contains(targets, m => m.GetParameters()[0].ParameterType == typeof(Game));
            Assert.Contains(targets, m => m.GetParameters()[0].ParameterType == typeof(GameBackup));
            Assert.All(targets, m => Assert.Contains(m.GetParameters(), p => p.Name == "saveFileName"));
        }

        // catches: stock's Game.Updated() alone (no SaveGame) writing the visit's recordings and sidecars
        // into the folder that was just put back.
        [Fact]
        public void ScenarioSave_WritesNothingWhileReturning()
        {
            RewatchSession.SetStateForTesting(RewatchState.Returning, "t1", "r1");
            var node = new ConfigNode("SCENARIO");
            Blank<ParsekScenario>().OnSave(node);
            Assert.Equal(0, node.CountValues + node.CountNodes);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Parsek's part of a save skipped"));
        }

        private static T Blank<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));

        // catches: a save made in the hold (stock Game.Updated builds a new FlightState) starting
        // the flight without the drone, on whatever vessel the save listed first.
        [Fact]
        public void ReassertAndDisarm_SetStocksPreparedStart()
        {
            Game cacheBefore = FlightDriver.FlightStateCache;
            var behaviourBefore = FlightDriver.StartupBehaviour;
            string fileBefore = FlightDriver.StateFileToLoad;
            int focusBefore = FlightDriver.FocusVesselAfterLoad;
            try
            {
                Game game = Blank<Game>();
                FlightState ours = Blank<FlightState>();
                ours.activeVesselIdx = 3;
                game.flightState = Blank<FlightState>();
                FlightDriver.FlightStateCache = Blank<Game>();
                FlightDriver.StartupBehaviour = FlightDriver.StartupBehaviours.RESUME_SAVED_FILE;
                FlightDriver.FocusVesselAfterLoad = 7;
                Assert.True(RewatchSession.ReassertFlightStartCore(game, ours));
                Assert.Same(ours, game.flightState);
                Assert.Same(game, FlightDriver.FlightStateCache);
                Assert.Equal(0, ours.activeVesselIdx);
                Assert.Equal(0, FlightDriver.FocusVesselAfterLoad);
                Assert.Equal(FlightDriver.StartupBehaviours.RESUME_SAVED_CACHE, FlightDriver.StartupBehaviour);
                Assert.False(RewatchSession.ReassertFlightStartCore(game, ours));

                RewatchSession.DisarmFlightStartCore();
                Assert.Null(FlightDriver.FlightStateCache);
                Assert.Equal(FlightDriver.StartupBehaviours.RESUME_SAVED_FILE, FlightDriver.StartupBehaviour);
                Assert.Equal("persistent", FlightDriver.StateFileToLoad);
                Assert.Equal(0, FlightDriver.FocusVesselAfterLoad);
            }
            finally
            {
                FlightDriver.FlightStateCache = cacheBefore;
                FlightDriver.StartupBehaviour = behaviourBefore;
                FlightDriver.StateFileToLoad = fileBefore;
                FlightDriver.FocusVesselAfterLoad = focusBefore;
            }
        }

        // ------------------------------------------------------------------ the automation's hold

        [Fact]
        public void HoldArgument_IsReadByStartAlone()
        {
            foreach (string value in TestCommandRewatch.HoldValues)
            {
                Assert.Null(TestCommandRewatch.TryParseHold(RewatchOp.Start, value, out HeldLoadMode mode));
                Assert.Equal(value, mode.ToString().ToLowerInvariant());
                Assert.Equal(TestCommandRewatch.ArgUnreadReason,
                    TestCommandRewatch.TryParseHold(RewatchOp.Stop, value, out _));
            }
            Assert.Null(TestCommandRewatch.TryParseHold(RewatchOp.Stop, null, out HeldLoadMode none));
            Assert.Equal(HeldLoadMode.None, none);
            Assert.Equal(TestCommandRewatch.HoldInvalidReason,
                TestCommandRewatch.TryParseHold(RewatchOp.Start, "Repeat", out _));
            Assert.Contains(TestCommandRewatch.HoldKey, TestCommandRewatch.ArgKeys);
        }

        [Fact]
        public void HeldLoadPatch_HoldsOnlyTheVisitsOwnLoadItWasArmedFor()
        {
            foreach (RewatchState s in Enum.GetValues(typeof(RewatchState)))
            {
                Assert.False(AutomationHeldLoadPatch.ShouldHold(HeldLoadMode.None, GameScenes.FLIGHT, s));
                Assert.Equal(s == RewatchState.Entering,
                    AutomationHeldLoadPatch.ShouldHold(HeldLoadMode.Repeat, GameScenes.FLIGHT, s));
                Assert.Equal(s == RewatchState.Returning,
                    AutomationHeldLoadPatch.ShouldHold(HeldLoadMode.Return, GameScenes.SPACECENTER, s));
            }
            Assert.False(AutomationHeldLoadPatch.ShouldHold(HeldLoadMode.Late, GameScenes.SPACECENTER, RewatchState.Entering));
        }
    }
}
