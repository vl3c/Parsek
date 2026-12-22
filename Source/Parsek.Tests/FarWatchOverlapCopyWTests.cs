using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// W during a far watch on a plain overlap loop of one recording (design-far-watch.md 13 #30,
    /// todo FAR-WATCH-W-OVERLAP-COPIES): the per-cycle enumeration, the candidate step and the
    /// routing through the W buttons' decision.
    /// </summary>
    public class FarWatchOverlapCopyWTests
    {
        private static FarWatchLoopCopy Slot(long cycle) => new FarWatchLoopCopy(cycle, true, false, false);
        private static FarWatchLoopCopy Overlap(long cycle) => new FarWatchLoopCopy(cycle, false, false, false);

        // catches: the local hold cycle drifting from the watch mode's.
        [Fact]
        public void HoldCycle_IsTheEnginesWatchHoldCycle()
        {
            Assert.Equal(GhostPlaybackEngine.WatchHoldCycleIndex, FarWatchOverlapCopyW.HoldCycle);
        }

        // catches: the watched copy read from the slot while an older copy is watched, or a hold
        // between copies read as a watched cycle.
        [Theory]
        [InlineData(3L, 5L, 3L)]
        [InlineData(-1L, 5L, 5L)]
        [InlineData(-2L, 5L, -1L)]
        [InlineData(-1L, -1L, -1L)]
        [InlineData(0L, 5L, 0L)]
        public void WatchedCycle_OverlapCycleFirst_HoldIsNone(long watchedOverlap, long slot, long want)
        {
            Assert.Equal(want, FarWatchOverlapCopyW.ResolveWatchedCycle(watchedOverlap, slot));
        }

        // catches: ruling 13 #30, a copy launched during the far watch never offered by W (the
        // bug), or an older copy offered as "newer".
        [Fact]
        public void PickNewer_NewestCopyAfterTheWatchedOne()
        {
            var copies = new List<FarWatchLoopCopy> { Slot(7), Overlap(5), Overlap(6), Overlap(4) };
            Assert.True(FarWatchOverlapCopyW.TryPickNewerCopy(copies, 5, out FarWatchLoopCopy newer, out int live));
            Assert.Equal(7, newer.Cycle);
            Assert.True(newer.IsSlot);
            Assert.Equal(4, live);
        }

        // catches: W moving the camera to the watched copy itself or to an older one.
        [Fact]
        public void PickNewer_WatchingTheNewest_NoCandidate()
        {
            var copies = new List<FarWatchLoopCopy> { Slot(7), Overlap(5), Overlap(6) };
            Assert.False(FarWatchOverlapCopyW.TryPickNewerCopy(copies, 7, out _, out int live));
            Assert.Equal(3, live);
        }

        // catches: the boundary secondary (never a camera target), an ended held copy or a copy
        // with no cycle offered by W.
        [Fact]
        public void PickNewer_SkipsSecondaryEndedAndCyclelessCopies()
        {
            var copies = new List<FarWatchLoopCopy>
            {
                new FarWatchLoopCopy(9, false, true, false),
                new FarWatchLoopCopy(8, true, false, true),
                new FarWatchLoopCopy(-1, false, false, false),
                Overlap(6),
                Overlap(3),
            };
            Assert.True(FarWatchOverlapCopyW.TryPickNewerCopy(copies, 3, out FarWatchLoopCopy newer, out int live));
            Assert.Equal(6, newer.Cycle);
            Assert.False(newer.IsSlot);
            Assert.Equal(2, live);
        }

        // catches: an unknown watched cycle (a hold) treated as cycle 0, which would make every copy newer.
        [Fact]
        public void PickNewer_UnknownWatchedCycle_NoCandidate()
        {
            var copies = new List<FarWatchLoopCopy> { Slot(2), Overlap(1) };
            Assert.False(FarWatchOverlapCopyW.TryPickNewerCopy(copies, -1, out _, out _));
            Assert.False(FarWatchOverlapCopyW.TryPickNewerCopy(null, 1, out _, out int live));
            Assert.Equal(0, live);
        }

        // catches: the step taking W outside a settled far follow (13 #6), or for a mission unit
        // member, which the mission's own newest-copy step answers.
        [Theory]
        [InlineData(false, false, 3L, true, (int)FarWatchOverlapCopyStep.NotFollowing)]
        [InlineData(true, true, 3L, true, (int)FarWatchOverlapCopyStep.MissionUnit)]
        [InlineData(true, false, -1L, true, (int)FarWatchOverlapCopyStep.NoWatchedCycle)]
        [InlineData(true, false, 3L, false, (int)FarWatchOverlapCopyStep.NoNewerCopy)]
        [InlineData(true, false, 3L, true, (int)FarWatchOverlapCopyStep.Follow)]
        public void Candidate_OnlyInASettledFarFollowOfAPlainLoop(bool following, bool unit, long watched, bool found, int want)
        {
            Assert.Equal((FarWatchOverlapCopyStep)want,
                FarWatchOverlapCopyW.DecideCandidate(following, unit, watched, found));
        }

        // catches: a near copy followed by the drone instead of the hand-back (item 6), a far copy
        // handed back, a hand-back to a copy the near watch would not enter on, or a refusal
        // that lets W walk on to another ghost.
        [Theory]
        [InlineData((int)FarWatchWatchRequest.HandBackThenNearWatch, true, (int)FarWatchOverlapCopyStep.HandBack)]
        [InlineData((int)FarWatchWatchRequest.HandBackThenNearWatch, false, (int)FarWatchOverlapCopyStep.Refused)]
        [InlineData((int)FarWatchWatchRequest.FollowInFarWatch, true, (int)FarWatchOverlapCopyStep.Follow)]
        [InlineData((int)FarWatchWatchRequest.FollowInFarWatch, false, (int)FarWatchOverlapCopyStep.Follow)]
        [InlineData((int)FarWatchWatchRequest.RefusedNoReading, true, (int)FarWatchOverlapCopyStep.Refused)]
        [InlineData((int)FarWatchWatchRequest.RefusedWatchSettling, true, (int)FarWatchOverlapCopyStep.Refused)]
        [InlineData((int)FarWatchWatchRequest.NearWatch, true, (int)FarWatchOverlapCopyStep.Refused)]
        public void Routed_NearHandsBack_FarFollows(int routed, bool isSlot, int want)
        {
            Assert.Equal((FarWatchOverlapCopyStep)want,
                FarWatchOverlapCopyW.MapRoutedDecision((FarWatchWatchRequest)routed, isSlot));
        }

        // catches: the copy's range read from the drone instead of the ship: the far-watch decision
        // the step routes through hands back a copy within 200 km of the ship and follows a far one.
        [Theory]
        [InlineData(170000.0, true, (int)FarWatchOverlapCopyStep.HandBack)]
        [InlineData(260000.0, true, (int)FarWatchOverlapCopyStep.Follow)]
        [InlineData(170000.0, false, (int)FarWatchOverlapCopyStep.Follow)]
        [InlineData(double.NaN, true, (int)FarWatchOverlapCopyStep.Refused)]
        public void Routed_ThroughTheFarWatchDecision(double distToShip, bool onShipBody, int want)
        {
            FarWatchWatchRequest d = FarWatchDecisions.DecideWatchRequest(FarWatchState.Following, true, true,
                false, onShipBody, distToShip, false);
            Assert.Equal((FarWatchOverlapCopyStep)want, FarWatchOverlapCopyW.MapRoutedDecision(d, true));
        }

        // catches: the line the lane FW-30 reads reworded or culture-formatted.
        [Fact]
        public void StepLine_IsInvariantAndNamesTheDecision()
        {
            string line = FarWatchOverlapCopyW.FormatStepLine(FarWatchOverlapCopyStep.Follow,
                FarWatchWatchRequest.FollowInFarWatch, 8, "abc", 0, 1, 2, 261234.5, true);
            Assert.Equal("W in far watch: newer copy of the overlap loop rec=#8 id=abc watchedCycle=0 newerCycle=1 "
                + "liveCopies=2 distToShipKm=261.2 onShipBody=True decision=FollowInFarWatch step=Follow", line);
            Assert.Contains("distToShipKm=NaN", FarWatchOverlapCopyW.FormatStepLine(FarWatchOverlapCopyStep.Refused,
                FarWatchWatchRequest.RefusedNoReading, 8, null, 0, 1, 2, double.NaN, false));
        }

        // catches: the step wired before the mission step (a mission unit's newest copy must win),
        // after today's list walk (it would never run), or dropped from the W body.
        [Fact]
        public void CycleToNextWatchable_RunsTheStepAfterTheMissionStepBeforeTheList()
        {
            string root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, "Source", "Parsek", "Controllers", "WatchModeController.cs")));
            int body = src.IndexOf("internal void CycleToNextWatchable()", System.StringComparison.Ordinal);
            Assert.True(body >= 0);
            int mission = src.IndexOf("TryCycleToNewerMissionCopyInFarWatch()", body, System.StringComparison.Ordinal);
            int overlap = src.IndexOf("TryCycleToNewerOverlapCopyInFarWatch(", body, System.StringComparison.Ordinal);
            int list = src.IndexOf("ResolveCycleTarget(", body, System.StringComparison.Ordinal);
            Assert.True(mission > body && overlap > mission && list > overlap,
                $"order mission={mission} overlap={overlap} list={list}");
        }

        // catches: a re-key to another loop copy whose first drone write is sampled as a follow
        // error (FW-30 2026-12-01_2341: ghostDevM=600197 from the one frame the drone still stood
        // at the old copy), i.e. the re-key no longer arming the window or the write no longer
        // opening it.
        [Fact]
        public void LoopCopyRekey_OpensTheSampleWindowOnItsFirstWrite()
        {
            string root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));
            string dir = Path.Combine(root, "Source", "Parsek", "Controllers");
            string gaps = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(dir, "FarWatchController.Gaps.cs")));
            int rekey = gaps.IndexOf("follow re-keyed to another loop copy", System.StringComparison.Ordinal);
            int arm = gaps.IndexOf("loopCopyRekeyWritePending = true;", System.StringComparison.Ordinal);
            int close = gaps.IndexOf("if (cycle != FarWatchGapDecisions.HoldCycle)", System.StringComparison.Ordinal);
            Assert.True(rekey >= 0 && arm > rekey && close > arm, $"rekey={rekey} arm={arm} close={close}");

            string main = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(dir, "FarWatchController.cs")));
            int write = main.IndexOf("drone first follow write at the ghost jumpM=", System.StringComparison.Ordinal);
            int open = main.IndexOf("if (loopCopyRekeyWritePending)", write, System.StringComparison.Ordinal);
            int call = main.IndexOf("OpenRekeySampleWindow(index);", write, System.StringComparison.Ordinal);
            int clear = main.IndexOf("loopCopyRekeyWritePending = false;", write, System.StringComparison.Ordinal);
            Assert.True(write >= 0 && open > write && call > open && clear > call,
                $"write={write} open={open} call={call} clear={clear}");
            Assert.Equal("LoopCopyRekey", FarWatchDecisions.LoopCopyRekeyJumpKind);

            // The frame of the W press itself, before the follow tick re-keys (FW-30 2026-12-01_2351:
            // the write's window opened, and the 600 km sample came one frame earlier).
            int sample = main.IndexOf("internal void SampleGhostDeviation()", System.StringComparison.Ordinal);
            int pending = main.IndexOf("FarWatchGapDecisions.FollowCycleChanged(followedCycle", sample, System.StringComparison.Ordinal);
            int window = main.IndexOf("FarWatchDecisions.InFollowJumpSampleWindow(", sample, System.StringComparison.Ordinal);
            int count = main.IndexOf("ghostDevSamples++;", sample, System.StringComparison.Ordinal);
            Assert.True(sample >= 0 && pending > sample && window > pending && count > window,
                $"sample={sample} pending={pending} window={window} count={count}");
        }
    }
}
