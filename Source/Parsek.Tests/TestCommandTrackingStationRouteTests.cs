using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure half and dispatch rows of the Tracking Station route verbs
    /// <c>GoToTrackingStation</c> (the building click at the Space Center) and
    /// <c>LeaveTrackingStation</c> (the Tracking Station's Leave button).
    /// </summary>
    public class TestCommandTrackingStationRouteTests
    {
        private const string Go = "GoToTrackingStation";
        private const string Leave = "LeaveTrackingStation";

        private static DispatchState At(TestCommandScene scene) => new DispatchState
        {
            Scene = scene,
            GameLoaded = true,
            SettingsPresent = true,
        };

        private static ParsedCommand Cmd(string verb)
            => TestCommandParser.ParseLine("id=1 cmd=" + verb, 1);

        private static TsRoutePollAction Poll(
            TsRouteDirection dir, TsRoutePhase phase,
            TestCommandScene scene, bool gameLoaded = true, bool tsUp = false,
            int frames = 0, bool usable = true, bool intro = false, bool introPressed = false,
            bool expired = false)
            => TestCommandTrackingStationRoute.DecidePoll(
                dir, phase, scene, gameLoaded, tsUp, frames, usable, intro, introPressed, expired);

        // ----- table and dispatch -----

        [Theory]
        [InlineData(Go)]
        [InlineData(Leave)]
        public void Verb_IsImplementedTwoPhaseGameLoaded120s(string verb)
        {
            Assert.Equal(TestCommandVerbClass.Implemented, TestCommandVerbs.Classify(verb));
            Assert.True(TestCommandVerbs.IsStateMutatingVerb(verb));
            Assert.Equal(VerbSceneRequirement.RequiresGameLoaded, TestCommandDispatcher.RequirementFor(verb));
            Assert.Equal(120.0, DeferralBudget.BudgetSeconds(verb));
        }

        [Fact]
        public void VerbConstants_MatchTheTable()
        {
            Assert.Equal(Go, TestCommandTrackingStationRoute.GoVerb);
            Assert.Equal(Leave, TestCommandTrackingStationRoute.LeaveVerb);
            Assert.Equal(Go, TestCommandTrackingStationRoute.VerbFor(TsRouteDirection.Enter));
            Assert.Equal(Leave, TestCommandTrackingStationRoute.VerbFor(TsRouteDirection.Leave));
        }

        [Theory]
        [InlineData(Go, (int)TestCommandScene.SpaceCenter)]
        [InlineData(Go, (int)TestCommandScene.Flight)]
        [InlineData(Leave, (int)TestCommandScene.TrackingStation)]
        [InlineData(Leave, (int)TestCommandScene.SpaceCenter)]
        public void Dispatch_AnyGameScene_ExecutesSoTheVerbRefusesTyped(string verb, int scene)
        {
            var r = TestCommandDispatcher.DecideDispatch(Cmd(verb), At((TestCommandScene)scene));
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Theory]
        [InlineData(Go)]
        [InlineData(Leave)]
        public void Dispatch_LoadInFlight_RejectsAheadOfMergeJournal(string verb)
        {
            var st = At(TestCommandScene.SpaceCenter);
            st.LoadInFlight = true;
            st.MergeJournalInFlight = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd(verb), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("load-in-flight", r.Reason);
        }

        [Theory]
        [InlineData(Go)]
        [InlineData(Leave)]
        public void Dispatch_MergeJournalInFlight_Rejects(string verb)
        {
            var st = At(TestCommandScene.TrackingStation);
            st.MergeJournalInFlight = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd(verb), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("merge-journal-in-flight", r.Reason);
        }

        // ----- gates -----

        [Fact]
        public void EnterGate_OpenBuildingAtTheSpaceCenter_Proceeds()
        {
            Assert.Null(TestCommandTrackingStationRoute.DecideEnterGate(
                TestCommandScene.SpaceCenter, false, true, true, true, 0f));
        }

        [Theory]
        [InlineData((int)TestCommandScene.TrackingStation, false, true, true, true, 0f, "gototrackingstation-wrong-scene")]
        [InlineData((int)TestCommandScene.Flight, true, false, false, false, 99f, "gototrackingstation-wrong-scene")]
        [InlineData((int)TestCommandScene.SpaceCenter, true, false, true, true, 0f, "gototrackingstation-merge-dialog-pending")]
        [InlineData((int)TestCommandScene.SpaceCenter, false, false, true, true, 0f, "gototrackingstation-building-not-found")]
        [InlineData((int)TestCommandScene.SpaceCenter, false, true, false, true, 0f, "gototrackingstation-facility-closed")]
        [InlineData((int)TestCommandScene.SpaceCenter, false, true, true, false, 0f, "gototrackingstation-facility-closed")]
        [InlineData((int)TestCommandScene.SpaceCenter, false, true, true, true, 70f, "gototrackingstation-facility-closed")]
        public void EnterGate_RefusesInGateOrder(
            int scene, bool dialog, bool found, bool open, bool allowed, float damage, string expected)
        {
            Assert.Equal(expected, TestCommandTrackingStationRoute.DecideEnterGate(
                (TestCommandScene)scene, dialog, found, open, allowed, damage));
        }

        [Fact]
        public void EnterGate_DamageJustUnderTheRepairThreshold_Proceeds()
        {
            Assert.Null(TestCommandTrackingStationRoute.DecideEnterGate(
                TestCommandScene.SpaceCenter, false, true, true, true, 69.9f));
        }

        [Fact]
        public void LeaveGate_TrackingStationUp_Proceeds()
        {
            Assert.Null(TestCommandTrackingStationRoute.DecideLeaveGate(
                TestCommandScene.TrackingStation, true, false, true, false));
        }

        [Theory]
        [InlineData((int)TestCommandScene.SpaceCenter, true, false, true, false, "leavetrackingstation-wrong-scene")]
        [InlineData((int)TestCommandScene.TrackingStation, false, false, true, false, "leavetrackingstation-wrong-scene")]
        [InlineData((int)TestCommandScene.TrackingStation, true, true, false, true, "leavetrackingstation-merge-dialog-pending")]
        [InlineData((int)TestCommandScene.TrackingStation, true, false, false, false, "leavetrackingstation-not-allowed")]
        [InlineData((int)TestCommandScene.TrackingStation, true, false, true, true, "leavetrackingstation-not-allowed")]
        public void LeaveGate_RefusesInGateOrder(
            int scene, bool tsUp, bool dialog, bool canLeave, bool missionBuilder, string expected)
        {
            Assert.Equal(expected, TestCommandTrackingStationRoute.DecideLeaveGate(
                (TestCommandScene)scene, tsUp, dialog, canLeave, missionBuilder));
        }

        [Fact]
        public void Reasons_ListEveryGateAndPollRefusalOnce()
        {
            string[] r = TestCommandTrackingStationRoute.Reasons;
            Assert.Equal(r.Length, r.Distinct().Count());
            Assert.Contains(TestCommandTrackingStationRoute.GoFacilitiesLockedReason, r);
            Assert.Contains(TestCommandTrackingStationRoute.LeaveLockedReason, r);
            Assert.Contains(TestCommandTrackingStationRoute.ControlLockedReason(TsRouteDirection.Enter), r);
            Assert.Contains(TestCommandTrackingStationRoute.ControlLockedReason(TsRouteDirection.Leave), r);
            foreach (TsRouteDirection d in new[] { TsRouteDirection.Enter, TsRouteDirection.Leave })
            {
                Assert.Contains(TestCommandTrackingStationRoute.ReturnedToMenuReason(d), TestCommandTrackingStationRoute.ErrorReasons);
                Assert.Contains(TestCommandTrackingStationRoute.TimeoutReason(d), TestCommandTrackingStationRoute.ErrorReasons);
                Assert.Contains(TestCommandTrackingStationRoute.IntroNotDismissedReason(d), TestCommandTrackingStationRoute.ErrorReasons);
            }
            Assert.Empty(r.Intersect(TestCommandTrackingStationRoute.ErrorReasons));
        }

        // ----- Enter poll -----

        [Fact]
        public void EnterPoll_UnlockedAtTheSpaceCenter_Presses()
        {
            Assert.Equal(TsRoutePollAction.Press,
                Poll(TsRouteDirection.Enter, TsRoutePhase.AwaitingControl, TestCommandScene.SpaceCenter));
        }

        [Fact]
        public void EnterPoll_FacilitiesLocked_WaitsThenRefuses()
        {
            int w = TestCommandTrackingStationRoute.ControlWaitFrames;
            Assert.Equal(TsRoutePollAction.NotYet, Poll(TsRouteDirection.Enter, TsRoutePhase.AwaitingControl,
                TestCommandScene.SpaceCenter, frames: w - 1, usable: false));
            Assert.Equal(TsRoutePollAction.ControlLocked, Poll(TsRouteDirection.Enter, TsRoutePhase.AwaitingControl,
                TestCommandScene.SpaceCenter, frames: w, usable: false));
        }

        [Fact]
        public void EnterPoll_Transitioning_WaitsForTheSettledTrackingStation()
        {
            int s = TestCommandTrackingStationRoute.TrackingStationSettleFrames;
            Assert.Equal(TsRoutePollAction.NotYet, Poll(TsRouteDirection.Enter, TsRoutePhase.Transitioning,
                TestCommandScene.Loading, frames: 100));
            Assert.Equal(TsRoutePollAction.NotYet, Poll(TsRouteDirection.Enter, TsRoutePhase.Transitioning,
                TestCommandScene.TrackingStation, tsUp: false, frames: 100));
            Assert.Equal(TsRoutePollAction.NotYet, Poll(TsRouteDirection.Enter, TsRoutePhase.Transitioning,
                TestCommandScene.TrackingStation, gameLoaded: false, tsUp: true, frames: 100));
            Assert.Equal(TsRoutePollAction.NotYet, Poll(TsRouteDirection.Enter, TsRoutePhase.Transitioning,
                TestCommandScene.TrackingStation, tsUp: true, frames: s - 1));
            Assert.Equal(TsRoutePollAction.Ok, Poll(TsRouteDirection.Enter, TsRoutePhase.Transitioning,
                TestCommandScene.TrackingStation, tsUp: true, frames: s));
        }

        [Fact]
        public void EnterPoll_IntroLock_DismissesOnceThenGivesUp()
        {
            int s = TestCommandTrackingStationRoute.TrackingStationSettleFrames;
            int i = TestCommandTrackingStationRoute.IntroWaitFrames;
            Assert.Equal(TsRoutePollAction.DismissIntro, Poll(TsRouteDirection.Enter, TsRoutePhase.Transitioning,
                TestCommandScene.TrackingStation, tsUp: true, frames: s, intro: true));
            Assert.Equal(TsRoutePollAction.NotYet, Poll(TsRouteDirection.Enter, TsRoutePhase.Transitioning,
                TestCommandScene.TrackingStation, tsUp: true, frames: s + 1, intro: true, introPressed: true));
            Assert.Equal(TsRoutePollAction.IntroNotDismissed, Poll(TsRouteDirection.Enter, TsRoutePhase.Transitioning,
                TestCommandScene.TrackingStation, tsUp: true, frames: s + i, intro: true, introPressed: true));
            Assert.Equal(TsRoutePollAction.Ok, Poll(TsRouteDirection.Enter, TsRoutePhase.Transitioning,
                TestCommandScene.TrackingStation, tsUp: true, frames: s + 5, intro: false, introPressed: true));
        }

        // ----- Leave poll -----

        [Fact]
        public void LeavePoll_InteractableLeave_Presses()
        {
            Assert.Equal(TsRoutePollAction.Press, Poll(TsRouteDirection.Leave, TsRoutePhase.AwaitingControl,
                TestCommandScene.TrackingStation, tsUp: true));
        }

        [Fact]
        public void LeavePoll_GreyedLeave_WaitsThenRefuses()
        {
            int w = TestCommandTrackingStationRoute.ControlWaitFrames;
            Assert.Equal(TsRoutePollAction.NotYet, Poll(TsRouteDirection.Leave, TsRoutePhase.AwaitingControl,
                TestCommandScene.TrackingStation, tsUp: true, frames: w - 1, usable: false));
            Assert.Equal(TsRoutePollAction.ControlLocked, Poll(TsRouteDirection.Leave, TsRoutePhase.AwaitingControl,
                TestCommandScene.TrackingStation, tsUp: true, frames: w, usable: false));
        }

        [Fact]
        public void LeavePoll_IntroLock_DismissesBeforePressing()
        {
            int w = TestCommandTrackingStationRoute.ControlWaitFrames;
            Assert.Equal(TsRoutePollAction.DismissIntro, Poll(TsRouteDirection.Leave, TsRoutePhase.AwaitingControl,
                TestCommandScene.TrackingStation, tsUp: true, usable: false, intro: true));
            Assert.Equal(TsRoutePollAction.NotYet, Poll(TsRouteDirection.Leave, TsRoutePhase.AwaitingControl,
                TestCommandScene.TrackingStation, tsUp: true, frames: 3, usable: true, intro: true, introPressed: true));
            Assert.Equal(TsRoutePollAction.IntroNotDismissed, Poll(TsRouteDirection.Leave, TsRoutePhase.AwaitingControl,
                TestCommandScene.TrackingStation, tsUp: true, frames: w, intro: true, introPressed: true));
        }

        [Fact]
        public void LeavePoll_Transitioning_OkOnASettledSpaceCenter()
        {
            Assert.Equal(TsRoutePollAction.NotYet, Poll(TsRouteDirection.Leave, TsRoutePhase.Transitioning,
                TestCommandScene.TrackingStation, tsUp: true));
            Assert.Equal(TsRoutePollAction.NotYet, Poll(TsRouteDirection.Leave, TsRoutePhase.Transitioning,
                TestCommandScene.Loading));
            Assert.Equal(TsRoutePollAction.NotYet, Poll(TsRouteDirection.Leave, TsRoutePhase.Transitioning,
                TestCommandScene.SpaceCenter, gameLoaded: false));
            Assert.Equal(TsRoutePollAction.Ok, Poll(TsRouteDirection.Leave, TsRoutePhase.Transitioning,
                TestCommandScene.SpaceCenter));
        }

        [Theory]
        [InlineData((int)TsRouteDirection.Enter, (int)TsRoutePhase.AwaitingControl)]
        [InlineData((int)TsRouteDirection.Enter, (int)TsRoutePhase.Transitioning)]
        [InlineData((int)TsRouteDirection.Leave, (int)TsRoutePhase.AwaitingControl)]
        [InlineData((int)TsRouteDirection.Leave, (int)TsRoutePhase.Transitioning)]
        public void Poll_MainMenuThenBudget_AreTheTerminalFailures(int dirValue, int phaseValue)
        {
            var dir = (TsRouteDirection)dirValue;
            var phase = (TsRoutePhase)phaseValue;
            Assert.Equal(TsRoutePollAction.ReturnedToMenu, Poll(dir, phase, TestCommandScene.MainMenu, expired: true));
            Assert.Equal(TsRoutePollAction.Timeout, Poll(dir, phase, TestCommandScene.Loading, expired: true));
        }

        // ----- lines and payload -----

        [Fact]
        public void DrivingLine_NamesTheDestinationAndTheStockPersist_Invariant()
        {
            CultureInfo prior = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal(
                    "gototrackingstation driving scene change dest=TRACKSTATION "
                    + "persistBy=TrackingStationBuilding.OnClicked from=SPACECENTER waitedFrames=0 ut=1234.5",
                    TestCommandTrackingStationRoute.FormatDrivingLine(TsRouteDirection.Enter, "SPACECENTER", 0, 1234.5));
                Assert.Equal(
                    "leavetrackingstation driving scene change dest=SPACECENTER "
                    + "persistBy=SpaceTracking.BtnOnClick_LeaveTrackingStation from=TRACKSTATION waitedFrames=3 ut=10.0",
                    TestCommandTrackingStationRoute.FormatDrivingLine(TsRouteDirection.Leave, "TRACKSTATION", 3, 10.0));
                Assert.Equal("leavetrackingstation complete scene=SPACECENTER introDismissed=true elapsed=2.5s",
                    TestCommandTrackingStationRoute.FormatCompleteLine(TsRouteDirection.Leave, "SPACECENTER", true, 2.5));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prior;
            }
        }

        [Fact]
        public void OkPayload_IsSceneAndIntroDismissed()
        {
            List<KeyValuePair<string, string>> p = TestCommandTrackingStationRoute.BuildOkPayload("TRACKSTATION", false);
            Assert.Equal(new[] { "scene", "introDismissed" }, p.Select(kv => kv.Key).ToArray());
            Assert.Equal("TRACKSTATION", p[0].Value);
            Assert.Equal("false", p[1].Value);
        }

        [Fact]
        public void ControlLockBits_AreStockControlTypes()
        {
            // ControlTypes.KSC_FACILITIES / TRACKINGSTATION_UI, decompiled KSP 1.12.5.
            Assert.Equal(0x800000000000UL,
                TestCommandTrackingStationRoute.ControlLockBit(TsRouteDirection.Enter));
            Assert.Equal(0x400000000000UL,
                TestCommandTrackingStationRoute.ControlLockBit(TsRouteDirection.Leave));
            Assert.Equal((ulong)ControlTypes.KSC_FACILITIES, TestCommandTrackingStationRoute.KscFacilitiesLockBit);
            Assert.Equal((ulong)ControlTypes.TRACKINGSTATION_UI, TestCommandTrackingStationRoute.TrackingStationUiLockBit);
            Assert.Equal("lockHolders=SomeDialog:0x800000000000",
                TestCommandEditorRoute.FormatLockHolders(
                    new[] { new KeyValuePair<string, ulong>("SomeDialog", 0x800000000000UL),
                            new KeyValuePair<string, ulong>("Other", 0x1UL) },
                    TestCommandTrackingStationRoute.KscFacilitiesLockBit, 8));
        }
    

        [Fact]
        public void KscIntro_PressedOnlyWhileTheTutorialWindowAloneLocksTheBuilding()
        {
            // RLH-5 2026-12-11_2214: the new-game Space Center intro's pointer lock
            // (TutorialScenarioWindow, mask 0xB9FEDFFFC013202) was the only KSC_FACILITIES
            // holder for the whole 120-frame wait.
            var observed = new[] { new KeyValuePair<string, ulong>("TutorialScenarioWindow", 0xB9FEDFFFC013202UL) };
            bool only = TestCommandEditorRoute.LockHeldOnlyByTutorialWindow(
                observed, TestCommandTrackingStationRoute.KscFacilitiesLockBit);
            Assert.True(only);
            Assert.True(TestCommandTrackingStationRoute.ShouldPressKscIntro(
                TsRouteDirection.Enter, TsRoutePhase.AwaitingControl, TestCommandScene.SpaceCenter,
                controlUsable: false, lockHeldOnlyByTutorialWindow: only, alreadyPressed: false));
        }

        [Fact]
        public void KscIntro_NotPressedOutsideItsOneCase()
        {
            Func<TsRouteDirection, TsRoutePhase, TestCommandScene, bool, bool, bool, bool> f =
                TestCommandTrackingStationRoute.ShouldPressKscIntro;
            // Pressed once only.
            Assert.False(f(TsRouteDirection.Enter, TsRoutePhase.AwaitingControl, TestCommandScene.SpaceCenter, false, true, true));
            // The control is usable: the building click goes ahead, nothing else is pressed.
            Assert.False(f(TsRouteDirection.Enter, TsRoutePhase.AwaitingControl, TestCommandScene.SpaceCenter, true, true, false));
            // Another lock holds the building too: the wait runs out as before.
            Assert.False(f(TsRouteDirection.Enter, TsRoutePhase.AwaitingControl, TestCommandScene.SpaceCenter, false, false, false));
            // Past the click, in another scene, or on the Leave direction.
            Assert.False(f(TsRouteDirection.Enter, TsRoutePhase.Transitioning, TestCommandScene.SpaceCenter, false, true, false));
            Assert.False(f(TsRouteDirection.Enter, TsRoutePhase.AwaitingControl, TestCommandScene.TrackingStation, false, true, false));
            Assert.False(f(TsRouteDirection.Leave, TsRoutePhase.AwaitingControl, TestCommandScene.SpaceCenter, false, true, false));

            var mixed = new[]
            {
                new KeyValuePair<string, ulong>("TutorialScenarioWindow", 0xB9FEDFFFC013202UL),
                new KeyValuePair<string, ulong>("SpaceCenterBuilding_Repairs", 0x800000000000UL),
            };
            Assert.False(TestCommandEditorRoute.LockHeldOnlyByTutorialWindow(
                mixed, TestCommandTrackingStationRoute.KscFacilitiesLockBit));
        }
    }
}
