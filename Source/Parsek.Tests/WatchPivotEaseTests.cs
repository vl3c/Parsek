using System;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The watched ghost's camera centre at a staging (todo WATCH-PIVOT-JUMPS-AT-STAGING): the
    /// centre jumps by metres when a stage goes, the camera follows it over half a second.
    /// </summary>
    public class WatchPivotEaseTests
    {
        // The owner's log, 2026-12-14: -10.99 to -4.05 along the stack at a decouple.
        private static readonly Vector3 Whole = new Vector3(0f, -10.99f, 0f);
        private static readonly Vector3 Upper = new Vector3(0f, -4.05f, 0f);

        private static WatchPivotEaseState On(Vector3 centre)
        {
            var ease = new WatchPivotEaseState();
            Assert.Equal(centre, WatchPivotEase.Step(ref ease, false, centre, 0f, out _));
            return ease;
        }

        [Fact]
        public void Staging_MovesTheCentreInSmallSteps_AndArrives()
        {
            WatchPivotEaseState ease = On(Whole);
            Vector3 shown = Whole;
            float worst = 0f;
            bool ended = false;
            for (int frame = 0; frame <= 32; frame++)
            {
                Vector3 next = WatchPivotEase.Step(ref ease, true, Upper, 5f + frame / 60f, out WatchPivotEaseEvent happened);
                Assert.Equal(frame == 0, happened == WatchPivotEaseEvent.Started);
                ended |= happened == WatchPivotEaseEvent.Ended;
                worst = Math.Max(worst, (next - shown).magnitude);
                shown = next;
            }
            Assert.True(worst < 0.4f, "worst step " + worst);
            Assert.True(ended);
            Assert.False(ease.Active);
            Assert.Equal(Upper, shown);
        }

        [Fact]
        public void ASecondStagingDuringTheEase_GoesOnFromThePointOnScreen()
        {
            WatchPivotEaseState ease = On(Whole);
            WatchPivotEase.Step(ref ease, true, Upper, 1f, out _);
            Vector3 mid = WatchPivotEase.Step(ref ease, true, Upper, 1.25f, out _);
            Assert.InRange(mid.y, -8f, -7f);
            Vector3 next = WatchPivotEase.Step(ref ease, true, Vector3.zero, 1.26f, out WatchPivotEaseEvent happened);
            Assert.Equal(WatchPivotEaseEvent.Started, happened);
            Assert.True((next - mid).magnitude < 0.01f);
            Assert.Equal(Vector3.zero, WatchPivotEase.Step(ref ease, true, Vector3.zero, 1.8f, out _));
        }

        [Fact]
        public void AnotherGhost_OrTheNextLoop_TakesItsCentreAtOnce()
        {
            WatchPivotEaseState ease = On(Upper);
            Assert.Equal(Whole, WatchPivotEase.Step(ref ease, false, Whole, 1f, out WatchPivotEaseEvent happened));
            Assert.Equal(WatchPivotEaseEvent.None, happened);
            Assert.False(ease.Active);
        }

        [Fact]
        public void ARoundingDifference_IsNoMove_AndDoesNotDrift()
        {
            WatchPivotEaseState ease = On(Upper);
            for (int i = 1; i <= 5; i++)
                Assert.Equal(Upper, WatchPivotEase.Step(ref ease, true, Upper + new Vector3(0f, 0.0015f * i, 0f), i, out _));
            // The steps add up against the centre taken, not against the last one seen.
            WatchPivotEase.Step(ref ease, true, Upper + new Vector3(0f, 0.02f, 0f), 6f, out WatchPivotEaseEvent happened);
            Assert.Equal(WatchPivotEaseEvent.Started, happened);
        }

        /// <summary>
        /// The watch eases before it reads the pivot for the camera, on the end hold's frame too,
        /// and lets go when the watch ends; playback itself puts every pivot in place at once.
        /// </summary>
        [Fact]
        public void TheWatchCamera_EasesThePivotItHangsOn()
        {
            string watch = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs"));
            string update = FarWatchSource.Body(watch, "internal void UpdateWatchCamera()");
            int end = update.IndexOf("EndWatchPivotEase();", StringComparison.Ordinal);
            int tick = update.IndexOf("TickWatchPivotEase(state);", StringComparison.Ordinal);
            int read = update.IndexOf("cameraParent.position = state.cameraPivot.position;", StringComparison.Ordinal);
            Assert.True(end >= 0 && tick > end && read > tick);
            Assert.Contains("TickWatchPivotEase(", FarWatchSource.Body(watch, "private void TickNearCameraDuringEndHold()"));

            string logic = FarWatchSource.Strip(FarWatchSource.Read("Ghost", "GhostPlaybackLogic.PartEvents.cs"));
            Assert.Contains("state.cameraPivot.localPosition = state.cameraPivotCentre;",
                FarWatchSource.Body(logic, "internal static void RecalculateCameraPivot("));
        }

        /// <summary>A loop's next cycle shows every stage again, so its centre is the whole ship's.</summary>
        [Fact]
        public void ALoopsNextCycle_RecomputesTheCentreAfterItsPartsAreBack()
        {
            string engine = FarWatchSource.Strip(FarWatchSource.Read("Ghost", "GhostPlaybackEngine.SpawnDestroy.cs"));
            int reset = engine.IndexOf("GhostPlaybackLogic.ResetForLoopCycle(state, newCycleIndex);", StringComparison.Ordinal);
            int parts = engine.IndexOf("ReactivateGhostPartHierarchyForLoopRewind(state);", reset, StringComparison.Ordinal);
            int pivot = engine.IndexOf("GhostPlaybackLogic.RecalculateCameraPivot(state);", parts, StringComparison.Ordinal);
            int prime = engine.IndexOf("PrimeLoadedGhostForPlaybackUT(", parts, StringComparison.Ordinal);
            Assert.True(reset >= 0 && parts > reset && pivot > parts && prime > pivot, $"{reset} {parts} {pivot} {prime}");
        }
    }
}
