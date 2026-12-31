using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The end of the watched line of a one-copy mission loop unit (todo FAR-WATCH-CHAIN-LOOP-END-TRAP,
    /// V's owner watch 2026-11-29 on mun-landing-recorded): the watch held a hidden ghost through the
    /// whole wait between cycles, with no end hold, no mission-copy decision and no hand-back. The pure
    /// decisions and the watch-side wiring; the engine cells live in
    /// <see cref="UnitMemberPlaybackCharacterizationTests"/>.
    /// </summary>
    public class UnitLineEndTests
    {
        private static GhostPlaybackLogic.LoopUnit Unit()
            => new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0, 1, 2 },
                spanStartUT: 1000, spanEndUT: 1100, cadenceSeconds: 300, phaseAnchorUT: 1000);

        private static MockTrajectory Traj(string id, double start, double end, string vessel, string guid = null)
        {
            var t = new MockTrajectory().WithTimeRange(start, end);
            t.RecordingId = id;
            t.VesselName = vessel;
            t.RecordedVesselGuid = guid;
            return t;
        }

        // ---- IsWatchedUnitLineOver ----

        [Fact]
        public void LineOver_TheWaitBetweenCycles_IsAlwaysTheEnd()
        {
            Assert.True(GhostPlaybackLogic.IsWatchedUnitLineOver(
                GhostPlaybackLogic.UnitMemberRenderDecision.HiddenInterCycleTail, false, 1100, 1100, false));
            // Even with a later row: the whole copy is over in the wait.
            Assert.True(GhostPlaybackLogic.IsWatchedUnitLineOver(
                GhostPlaybackLogic.UnitMemberRenderDecision.HiddenInterCycleTail, false, 1100, 1050, true));
        }

        [Fact]
        public void LineOver_PastTheWindow_OnlyWithNoHandoffAndNoLaterRow()
        {
            var outside = GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow;
            Assert.True(GhostPlaybackLogic.IsWatchedUnitLineOver(outside, false, 1060, 1050, false));
            Assert.False(GhostPlaybackLogic.IsWatchedUnitLineOver(outside, true, 1060, 1050, false));
            Assert.False(GhostPlaybackLogic.IsWatchedUnitLineOver(outside, false, 1060, 1050, true));
            // Before the window (a new cycle's start) or at its end is not past it.
            Assert.False(GhostPlaybackLogic.IsWatchedUnitLineOver(outside, false, 1010, 1050, false));
            Assert.False(GhostPlaybackLogic.IsWatchedUnitLineOver(outside, false, 1050, 1050, false));
        }

        [Fact]
        public void LineOver_RenderingOrUnresolved_IsNotTheEnd()
        {
            Assert.False(GhostPlaybackLogic.IsWatchedUnitLineOver(
                GhostPlaybackLogic.UnitMemberRenderDecision.Render, false, 1060, 1050, false));
            Assert.False(GhostPlaybackLogic.IsWatchedUnitLineOver(
                GhostPlaybackLogic.UnitMemberRenderDecision.SpanClockUnresolved, false, 1060, 1050, false));
        }

        // ---- HasLaterSameVesselRow ----

        [Fact]
        public void LaterRow_SameVesselByNameOrGuid_EndingLater()
        {
            var unit = Unit();
            var byName = new List<IPlaybackTrajectory>
            {
                Traj("r0", 1000, 1050, "Lander"), Traj("r1", 1050, 1100, "Lander"), Traj("r2", 1000, 1100, "Booster"),
            };
            Assert.True(GhostPlaybackLogic.HasLaterSameVesselRow(unit, byName, 0, 1050));
            // The last row of the vessel has none after it.
            Assert.False(GhostPlaybackLogic.HasLaterSameVesselRow(unit, byName, 1, 1100));
            // Another vessel that ends later is not the watched line.
            Assert.False(GhostPlaybackLogic.HasLaterSameVesselRow(unit, byName, 2, 1050));

            string g = "0123456789abcdef0123456789abcdef";
            var byGuid = new List<IPlaybackTrajectory>
            {
                Traj("r0", 1000, 1050, "Lander", g), Traj("r1", 1050, 1100, "Renamed", g), Traj("r2", 1000, 1100, "Lander", "fedcba9876543210fedcba9876543210"),
            };
            Assert.True(GhostPlaybackLogic.HasLaterSameVesselRow(unit, byGuid, 0, 1050));
        }

        [Fact]
        public void LaterRow_NoTrajectoriesOrBadIndex_IsFalse()
        {
            var unit = Unit();
            Assert.False(GhostPlaybackLogic.HasLaterSameVesselRow(unit, null, 0, 1050));
            var one = new List<IPlaybackTrajectory> { Traj("r0", 1000, 1050, "Lander") };
            Assert.False(GhostPlaybackLogic.HasLaterSameVesselRow(unit, one, 5, 1050));
            Assert.False(GhostPlaybackLogic.HasLaterSameVesselRow(unit, one, -1, 1050));
        }

        // ---- DecideWatchedLineEnd ----

        [Theory]
        // lineOver, handoffPending, asked, holdSeen, watchHolding -> step
        [InlineData(false, false, false, false, false, "KeepAlive")]
        [InlineData(false, false, true, true, true, "KeepAlive")]
        [InlineData(true, true, false, false, false, "KeepAlive")]
        [InlineData(true, true, true, true, false, "KeepAlive")]
        [InlineData(true, false, false, false, false, "AskHold")]
        [InlineData(true, false, false, false, true, "AskHold")]
        [InlineData(true, false, true, false, true, "HoldVisible")]
        [InlineData(true, false, true, true, true, "HoldVisible")]
        [InlineData(true, false, true, true, false, "EndGhost")]
        [InlineData(true, false, true, false, false, "HoldRefused")]
        public void DecideWatchedLineEnd_Table(
            bool lineOver, bool handoff, bool asked, bool seen, bool holding, string expected)
        {
            Assert.Equal(expected,
                GhostPlaybackLogic.DecideWatchedLineEnd(lineOver, handoff, asked, seen, holding).ToString());
        }

        // ---- FormatWatchedLineEndLine ----

        [Fact]
        public void LineEndLine_IsInvariantAndNamesTheEnding()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal(
                    "unit watch: the watched line ended, holding at its end owner=0 member #3 id=ce21 cycle=2 terminal=Landed loopUT=23157.95 endUT=23157.95 wait=inter-cycle",
                    GhostPlaybackLogic.FormatWatchedLineEndLine(
                        0, 3, "ce21", 2, TerminalState.Landed, 23157.95, 23157.95, true, false));
                Assert.Equal(
                    "unit watch: the watched line ended, holding at its end owner=4 member #5 id=? cycle=0 terminal=none loopUT=1060.50 endUT=1050.00 wait=past-window anchor=unresolved",
                    GhostPlaybackLogic.FormatWatchedLineEndLine(
                        4, 5, null, 0, null, 1060.5, 1050, false, true));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        // ---- watch-side wiring ----

        private static string Read(params string[] parts)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, Path.Combine(parts))));
        }

        private static string MethodBody(string src, string signature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "method not found: " + signature);
            int open = src.IndexOf('{', start);
            int depth = 0;
            for (int i = open; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}' && --depth == 0)
                    return src.Substring(open, i - open + 1);
            }
            throw new InvalidOperationException("unbalanced body: " + signature);
        }

        [Fact]
        public void LoopChannel_TakesTheLineEndHold()
        {
            string watch = Read("Source", "Parsek", "Controllers", "WatchModeController.cs");
            string body = MethodBody(watch, "internal void HandleLoopCameraAction(");
            int c = body.IndexOf("case CameraActionType.EndHoldStart:", StringComparison.Ordinal);
            Assert.True(c >= 0, "the loop channel must take the engine's line-end hold");
            string tail = body.Substring(c);
            int brk = tail.IndexOf("break;", StringComparison.Ordinal);
            string arm = tail.Substring(0, brk);
            Assert.Contains("overlapRetargetAfterUT = evt.HoldUntilUT;", arm);
            Assert.Contains("watchedOverlapCycleIndex = GhostPlaybackEngine.WatchHoldCycleIndex;", arm);
            Assert.Contains("PlaceOverlapCameraAnchor(", arm);
            Assert.Contains("keepCameraPlace: evt.AnchorUnresolved", arm);
            int placed = arm.IndexOf("PlaceOverlapCameraAnchor(", StringComparison.Ordinal);
            Assert.True(arm.IndexOf("StartLineEndHold(evt.Index, evt.Trajectory, evt.NewCycleIndex);", StringComparison.Ordinal) > placed);
        }

        // catches: the end of a watched loop shown for 0.03 s at 100x, or the next liftoff missed for it.
        [Theory]
        [InlineData(true, 0f, false, true)]
        [InlineData(true, 2.9f, false, true)]
        [InlineData(true, 3f, false, false)]
        [InlineData(true, 0.1f, true, false)]
        [InlineData(false, 0f, false, false)]
        public void LineEndHold_ShowsThreeRealSeconds_UnlessTheNextLaunchFlies(
            bool lineEnd, float shown, bool nextFlies, bool keeps)
        {
            Assert.Equal(keeps, WatchModeController.KeepsLineEndHold(lineEnd, shown, nextFlies));
        }

        // catches: a dropped stage's end shown for 3 game seconds because its own launch's ship still flies.
        [Theory]
        [InlineData(true, 4, 4, false)]
        [InlineData(true, 5, 4, true)]
        [InlineData(false, 5, 4, false)]
        [InlineData(true, 3, 4, false)]
        public void OnlyALaterLaunch_CutsTheHoldShort(bool rootFlies, long rootCycle, long endedCycle, bool next)
        {
            Assert.Equal(next, WatchModeController.IsNextLaunch(rootFlies, rootCycle, endedCycle));
        }

        // catches: the camera's hold or the drone's not moving with the station the watched ship docked with, and the
        // drone sent back to the ended ship's clamped last point while no next copy is watched.
        [Fact]
        public void StationHold_IsFollowedByTheCameraAndTheDrone()
        {
            string body = MethodBody(
                Read("Source", "Parsek", "Controllers", "WatchModeController.cs"), "private bool TryResolveOverlapRetarget(");
            Assert.Contains("CurrentUTNow() >= overlapRetargetAfterUT && shownLongEnough", body);
            Assert.Contains("MoveHoldAnchorWithStation();", body);
            string follow = MethodBody(
                Read("Source", "Parsek", "Controllers", "FarWatchController.Gaps.cs"), "private bool TryResolveFollowTarget(");
            int hold = follow.IndexOf("case FarWatchFollowSource.HoldLast:", StringComparison.Ordinal);
            int station = follow.IndexOf("host.TryResolveStationHoldForFarWatch(index, out world)", StringComparison.Ordinal);
            int still = follow.IndexOf("HoldForLoopCopy(index, rec, holds);", StringComparison.Ordinal);
            Assert.True(hold > 0 && station > hold && still > station);
            Assert.Contains("|| loopEndHeldRecordingId != null", follow);
        }

        [Fact]
        public void HoldEnd_AUnitRootWhoseLineEnded_WaitsInsteadOfRebindingItsEndedGhost()
        {
            string body = MethodBody(
                Read("Source", "Parsek", "Controllers", "WatchModeController.cs"), "private bool TryResolveOverlapRetarget(");
            Assert.Contains("host.Engine.IsUnitLineEndHeld(watchedRecordingIndex)", body);
            Assert.Contains("(rootIndex != watchedRecordingIndex || unitLineEnded)", body);
            Assert.Contains("rootIndex != watchedRecordingIndex && TransferWatchToNextSegment(rootIndex)", body);
            // The wait branch still answers the far watch.
            Assert.Contains("host.NotifyFarWatchMissionCopyNotDrawn(rootIndex);", body);
        }

        [Fact]
        public void EngineReset_AndIndexShift_DropTheLineEndHolds()
        {
            string src = Read("Source", "Parsek", "Ghost", "GhostPlaybackEngine.SpawnDestroy.cs");
            Assert.Contains("unitLineEndHolds.Clear();", MethodBody(src, "private void ShiftIndexKeyedState("));
            int reset = src.IndexOf("currentLoopUnits = GhostPlaybackLogic.LoopUnitSet.Empty;", StringComparison.Ordinal);
            Assert.True(reset >= 0);
            Assert.True(src.IndexOf("unitLineEndHolds.Clear();", reset, StringComparison.Ordinal) > reset);
        }
    }
}
