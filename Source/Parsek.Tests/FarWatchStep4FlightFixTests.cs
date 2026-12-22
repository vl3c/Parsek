using System;
using System.IO;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The two far watch defects the first step 4 flights found (design-far-watch.md 18.1,
    /// "Step 4 flights"): the far watch's watch-mode entry refused a ghost whose recording
    /// names another body than the SOI the drone was written into (FW-5), and a far watch
    /// started inside the ship's post-load physics hold kept stock's lock, and warp, set for
    /// the whole watch (FW-7).
    /// </summary>
    public class FarWatchStep4FlightFixTests
    {
        // ----- (a) the far watch's watch entry and the same-body term -----

        // catches: FW-5 (2026-11-28_1430). The drone was written at the ghost inside the Mun's
        // SOI (follow body=Mun) while the recording named Kerbin there, and the entry refused
        // with the drone on the ghost: ok=False, then HandoverBack reason=WatchExit.
        [Fact]
        public void FarWatchEntry_GoesPastAnOtherBodyTerm()
        {
            Assert.Equal(WatchModeController.WatchEntryBodyTerm.SkippedForFarWatch,
                WatchModeController.DecideWatchEntryBodyTerm(onSameBody: false, farWatchEntry: true));
        }

        // catches: the fix widening today's near watch: a ghost at another body must still
        // refuse the near watch's entry (design E5, the active vessel is the ship).
        [Fact]
        public void NearWatchEntry_StillRefusesAnotherBody()
        {
            Assert.Equal(WatchModeController.WatchEntryBodyTerm.Refuse,
                WatchModeController.DecideWatchEntryBodyTerm(onSameBody: false, farWatchEntry: false));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void SameBody_AdmitsBothEntries(bool farWatchEntry)
        {
            Assert.Equal(WatchModeController.WatchEntryBodyTerm.Admit,
                WatchModeController.DecideWatchEntryBodyTerm(onSameBody: true, farWatchEntry: farWatchEntry));
        }

        // catches: the gate reading the body term again by itself (an inline `return false`
        // on IsGhostOnSameBody) instead of through the decision, which is where the far
        // watch's entry refused.
        [Fact]
        public void TryResolveWatchEntryState_RoutesTheBodyTermThroughTheDecision()
        {
            string path = Path.Combine(RepoRoot(), "Source", "Parsek", "Controllers", "WatchModeController.cs");
            string text = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(path));
            int start = text.IndexOf("private bool TryResolveWatchEntryState(", StringComparison.Ordinal);
            Assert.True(start >= 0, "TryResolveWatchEntryState moved: " + path);
            int end = text.IndexOf("private static void ShowUnattendedFlightWarningIfNeeded", start, StringComparison.Ordinal);
            Assert.True(end > start);
            string body = text.Substring(start, end - start);
            Assert.Contains("DecideWatchEntryBodyTerm(IsGhostOnSameBody(index), farWatchEntryBypass)", body);
            Assert.DoesNotContain("if (!IsGhostOnSameBody(index))", body);
        }

        // ----- (b) the ship's post-load physics hold -----

        private static FarWatchEntryInputs Allowed()
        {
            return new FarWatchEntryInputs
            {
                InFlightScene = true,
                HasActiveVessel = true,
                GhostResolvable = true,
                FollowGhost = true,
            };
        }

        // catches: FW-7 (2026-11-28_1433). The far watch started on a Jumping Flea still in
        // stock's post-load physics hold; the watch keeps the ship packed every tick, so stock
        // never removed the lock and WarpToUT read warp-locked holders=physicsHold.
        [Fact]
        public void EntryRefusal_ShipInThePhysicsHold_IsAPendingWindow()
        {
            FarWatchEntryInputs i = Allowed();
            i.ShipPhysicsHold = true;
            string refusal = FarWatchTransitions.EvaluateEntryRefusal(i);
            Assert.Equal("pending-physics-hold", refusal);
            Assert.Equal(FarWatchTransitions.PhysicsHoldRefusal, refusal);
            // A pending window: the hover reads busy, the takeover retries once per second.
            Assert.True(FarWatchTransitions.IsPendingWindowRefusal(refusal));
            Assert.Equal(FarWatchShipSafety.BusyHoverText,
                FarWatchDecisions.StartRefusalHover(refusal, FarWatchRefusal.None, null));
        }

        [Fact]
        public void EntryRefusal_HoldCleared_Allowed()
        {
            FarWatchEntryInputs i = Allowed();
            i.ShipPhysicsHold = false;
            Assert.Null(FarWatchTransitions.EvaluateEntryRefusal(i));
        }

        // catches: the hold shadowing the scene, vessel and running-watch refusals (a running
        // watch's active vessel is the drone, never held, but the order must not depend on it).
        [Fact]
        public void EntryRefusal_PhysicsHold_ComesAfterTheSceneAndVesselRefusals()
        {
            FarWatchEntryInputs i = Allowed();
            i.ShipPhysicsHold = true;
            i.AlreadyActive = true;
            Assert.Equal("already-active", FarWatchTransitions.EvaluateEntryRefusal(i));
            i = Allowed();
            i.ShipPhysicsHold = true;
            i.ActiveVesselIsEva = true;
            Assert.Equal("active-is-eva", FarWatchTransitions.EvaluateEntryRefusal(i));
            i = Allowed();
            i.ShipPhysicsHold = true;
            i.RestoringActiveTree = true;
            Assert.Equal("restoring-active-tree", FarWatchTransitions.EvaluateEntryRefusal(i));
            i = Allowed();
            i.ShipPhysicsHold = true;
            i.ReFlyActive = true;
            Assert.Equal("pending-physics-hold", FarWatchTransitions.EvaluateEntryRefusal(i));
        }

        [Fact]
        public void SeamStart_DefersOnTheShipsPhysicsHold_InsideTheBound()
        {
            Assert.True(TestCommandFarWatch.ShouldDeferStartForPhysicsHold("start", true, 0.0));
            Assert.True(TestCommandFarWatch.ShouldDeferStartForPhysicsHold("start", true,
                TestCommandWarpToUT.PhysicsHoldDeferMaxSeconds - 0.001));
            Assert.False(TestCommandFarWatch.ShouldDeferStartForPhysicsHold("start", true,
                TestCommandWarpToUT.PhysicsHoldDeferMaxSeconds));
            Assert.False(TestCommandFarWatch.ShouldDeferStartForPhysicsHold("start", true, double.NaN));
            Assert.False(TestCommandFarWatch.ShouldDeferStartForPhysicsHold("start", false, 0.0));
            Assert.False(TestCommandFarWatch.ShouldDeferStartForPhysicsHold("stop", true, 0.0));
            Assert.False(TestCommandFarWatch.ShouldDeferStartForPhysicsHold("status", true, 0.0));
            Assert.False(TestCommandFarWatch.ShouldDeferStartForPhysicsHold(null, true, 0.0));
            Assert.True(TestCommandWarpToUT.PhysicsHoldDeferMaxSeconds < DeferralBudget.BudgetSeconds("FarWatch"));
        }

        private static DispatchState Flight() => new DispatchState
        {
            Scene = TestCommandScene.Flight,
            GameLoaded = true,
            SettingsPresent = true,
        };

        private static ParsedCommand CmdArgs(string verb, params string[] argTokens)
            => TestCommandParser.ParseLine("id=1 cmd=" + verb + " " + string.Join(" ", argTokens), 1);

        [Fact]
        public void Dispatch_FarWatchStart_DefersWhileTheShipHolds()
        {
            DispatchState st = Flight();
            st.FarWatchShipPhysicsHold = true;
            st.FarWatchShipPhysicsHoldSeconds = 0.5;
            DispatchResult r = TestCommandDispatcher.DecideDispatch(CmdArgs("FarWatch", "op=start", "tree=abc"), st);
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal("far-watch-physics-hold", r.Reason);
            Assert.Equal(TestCommandFarWatch.PhysicsHoldDeferReason, r.Reason);
        }

        [Fact]
        public void Dispatch_FarWatchStart_ExecutesWithoutTheHoldOrPastTheBound()
        {
            DispatchState st = Flight();
            Assert.Equal(DispatchDecision.Execute,
                TestCommandDispatcher.DecideDispatch(CmdArgs("FarWatch", "op=start", "tree=abc"), st).Decision);
            st.FarWatchShipPhysicsHold = true;
            st.FarWatchShipPhysicsHoldSeconds = TestCommandWarpToUT.PhysicsHoldDeferMaxSeconds;
            Assert.Equal(DispatchDecision.Execute,
                TestCommandDispatcher.DecideDispatch(CmdArgs("FarWatch", "op=start", "tree=abc"), st).Decision);
            st.FarWatchShipPhysicsHoldSeconds = 0.1;
            Assert.Equal(DispatchDecision.Execute,
                TestCommandDispatcher.DecideDispatch(CmdArgs("FarWatch", "op=status"), st).Decision);
            // The bits hold no other verb.
            Assert.Equal(DispatchDecision.Execute,
                TestCommandDispatcher.DecideDispatch(CmdArgs("TimeJump", "ut=400"), st).Decision);
        }

        private static string RepoRoot()
        {
            return Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
        }
    }
}
