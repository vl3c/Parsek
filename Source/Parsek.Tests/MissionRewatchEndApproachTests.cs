using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The end countdown starts before the mission's end (docs/dev/design-mission-rewatch.md 4,
    /// 11.21; owner 2026-12-02 18:57Z, todo REWATCH-END-COUNTDOWN-BEFORE-END): in Watching the
    /// session reads the end UT of the line the far watch follows, enters Ending 5 game seconds
    /// before it at 1x, lowers a player's warp on the way there (never raises it, never while a
    /// jump owns the warp), starts at once on an overshoot, and keeps today's path with no end UT;
    /// the far watch holds the drone when its target is gone during the countdown.
    /// </summary>
    [Collection("Sequential")]
    public class MissionRewatchEndApproachTests : IDisposable
    {
        private static readonly float[] Rails = { 1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f };
        private const double EndUT = 67101.8;

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();
        private readonly List<int> requests = new List<int>();
        private int warpIndex;
        private double ut;
        private bool paused;
        private float realNow;
        private int restoreCalls;
        private int coldReturns;
        private string watched = "rec-capsule";
        private double lineEnd = EndUT;
        private int lineEndCalls;

        public MissionRewatchEndApproachTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (m, d) => screenMessages.Add(m);
            RewatchSession.ResetForTesting();
            RewatchSession.InstallHooks();
            RewatchSession.RealtimeForTesting = () => realNow;
            RewatchSession.UniversalTimeForTesting = () => ut;
            RewatchSession.WarpRateIndexForTesting = () => warpIndex;
            RewatchSession.WarpRateForTesting = () => Rails[warpIndex];
            RewatchSession.PausedForTesting = () => paused;
            RewatchSession.WarpTo1xForTesting = () => warpIndex = 0;
            RewatchSession.WarpKeyPressedForTesting = () => false;
            RewatchSession.WarpRatesForTesting = () => Rails;
            RewatchSession.SetWarpRateForTesting = (i, instant) =>
            {
                requests.Add(i);
                warpIndex = i;
            };
            RewatchSession.JumpSeamsForTesting = () => new List<double>();
            RewatchSession.WatchedRecordingIdForTesting = () => watched;
            RewatchSession.WatchedLineEndForTesting = (tree, rec) =>
            {
                lineEndCalls++;
                return new RewatchLineEnd
                {
                    EndUT = lineEnd, LineId = "L-" + rec,
                    Why = double.IsNaN(lineEnd) ? "line-end-open" : "ends-recovered",
                };
            };
            RewatchSession.RestoreForTesting = () =>
            {
                restoreCalls++;
                return new RewatchReturnPoint.RestoreOutcome { Ok = true, Verified = true, Restored = 3 };
            };
            RewatchSession.ColdReturnForTesting = () => coldReturns++;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RewatchSession.ResetForTesting();
        }

        private static void Watching()
        {
            RewatchSession.SetStateForTesting(RewatchState.Watching, "tree-r1", "rec-root");
            RewatchSession.SetOverlayFactsForTesting("R1 - 2 Tourists", 66000.0);
        }

        /// <summary>One frame: the session's tick, then the clock advances at the current rate for a 0.02 s frame.</summary>
        private void Frame(double frameSeconds = 0.02)
        {
            RewatchSession.Tick();
            ut += Rails[warpIndex] * frameSeconds;
            realNow += (float)frameSeconds;
        }

        /// <summary>Frames until the session leaves Watching (or the bound); the UT and rate index at that tick.</summary>
        private void RunUntilEnding(out double utAtEnding, out int rateAtEnding, int maxFrames = 200000)
        {
            utAtEnding = double.NaN;
            rateAtEnding = -1;
            for (int f = 0; f < maxFrames; f++)
            {
                double before = ut;
                int rateBefore = warpIndex;
                RewatchSession.Tick();
                if (RewatchSession.State != RewatchState.Watching)
                {
                    utAtEnding = before;
                    rateAtEnding = rateBefore;
                    return;
                }
                ut += Rails[warpIndex] * 0.02;
                realNow += 0.02f;
            }
        }

        private static RewatchEndApproachInputs Inputs(double now, int rateIndex, double end = EndUT,
            bool jump = false, bool paused = false, bool low = false)
        {
            return new RewatchEndApproachInputs
            {
                EndUT = end, NowUT = now, JumpRunning = jump, Paused = paused, LowMode = low,
                CurrentRateIndex = rateIndex, CurrentRate = Rails[rateIndex], Rates = Rails,
            };
        }

        // ------------------------------------------------------------------ pure decisions

        // catches: a countdown that starts at the end (today's) instead of 5 s before it, or a NaN end starting one.
        [Theory]
        [InlineData(EndUT - 5.01, false)]
        [InlineData(EndUT - 5.0, true)]
        [InlineData(EndUT - 1.0, true)]
        [InlineData(EndUT + 2700.0, true)]
        public void StartsEarly_FiveGameSecondsBeforeTheEnd(double now, bool expected)
        {
            Assert.Equal(expected, RewatchEndApproach.ShouldStartEndingEarly(EndUT, now));
            Assert.False(RewatchEndApproach.ShouldStartEndingEarly(double.NaN, now));
            Assert.False(RewatchEndApproach.ShouldStartEndingEarly(double.PositiveInfinity, now));
        }

        // catches: a cap that raises a low rate, or a ladder that cannot step down in time.
        [Theory]
        [InlineData(5, 10000.0, 5)]    // 1000x, 400 s needed: plenty left, unchanged
        [InlineData(5, 300.0, 4)]      // 1000x needs 400 s: down to 100x (40 s)
        [InlineData(7, 30.0, 3)]       // 100000x: 50x (20 s) is the highest that fits
        [InlineData(5, 3.0, 1)]        // 5x bottom rung needs 2.5 s
        [InlineData(2, 2.0, 0)]        // under 2.5 s: 1x
        [InlineData(1, 1e9, 1)]        // never raised
        [InlineData(0, 1e9, 0)]
        public void CappedRate_IsTheLaddersPick_NeverRaised(int current, double remainingToCountdown, int expected)
        {
            double now = RewatchEndApproach.CountdownStartUT(EndUT) - remainingToCountdown;
            Assert.Equal(expected, RewatchEndApproach.CappedRateIndex(EndUT, now, Rails, current));
        }

        [Fact]
        public void Decide_NoEndOverShootJumpPauseAndPhysicsWarp()
        {
            Assert.Equal(RewatchEndApproachStep.None, RewatchEndApproach.Decide(Inputs(EndUT - 100, 5, end: double.NaN)).Step);
            RewatchEndApproachResult at1x = RewatchEndApproach.Decide(Inputs(EndUT - 5.0, 0));
            Assert.Equal(RewatchEndApproachStep.StartEnding, at1x.Step);
            Assert.False(at1x.Overshoot);
            RewatchEndApproachResult over = RewatchEndApproach.Decide(Inputs(EndUT - 2.0, 5));
            Assert.Equal(RewatchEndApproachStep.StartEnding, over.Step);
            Assert.True(over.Overshoot);
            // A running jump owns the warp: no cap, but the start still comes.
            Assert.Equal(RewatchEndApproachStep.Hold, RewatchEndApproach.Decide(Inputs(EndUT - 100, 7, jump: true)).Step);
            Assert.Equal(RewatchEndApproachStep.StartEnding, RewatchEndApproach.Decide(Inputs(EndUT - 4, 7, jump: true)).Step);
            Assert.Equal(RewatchEndApproachStep.Hold, RewatchEndApproach.Decide(Inputs(EndUT - 100, 7, paused: true)).Step);
            Assert.Equal(RewatchEndApproachStep.Hold, RewatchEndApproach.Decide(Inputs(EndUT - 6, 2, low: true)).Step);
            RewatchEndApproachResult cap = RewatchEndApproach.Decide(Inputs(EndUT - 100, 7));
            Assert.Equal(RewatchEndApproachStep.CapWarp, cap.Step);
            Assert.Equal(4, cap.RateIndex);
            Assert.Equal(RewatchEndApproachStep.Hold, RewatchEndApproach.Decide(Inputs(EndUT - 100, 4)).Step);
        }

        // ------------------------------------------------------------------ the watched line's end

        private static MissionProfile Profile(TerminalState? capsuleEnd, bool lineDrawn = true)
        {
            var profile = new MissionProfile();
            var root = new MissionProfileLine { LineId = "L-root", EndUT = 66500.0 };
            root.Pieces.Add(new Recording { RecordingId = "rec-root", TerminalStateValue = TerminalState.Destroyed });
            var capsule = new MissionProfileLine { LineId = "L-capsule", EndUT = EndUT, Hidden = !lineDrawn };
            capsule.Pieces.Add(new Recording { RecordingId = "rec-capsule-1", TerminalStateValue = null });
            capsule.Pieces.Add(new Recording { RecordingId = "rec-capsule", TerminalStateValue = capsuleEnd });
            root.Children.Add(capsule);
            profile.Lines.Add(root);
            return profile;
        }

        // catches: the first-drawn fallback naming another vessel's end, or an end read for a
        // line whose vessel goes on (docked, boarded) or is still flying.
        [Fact]
        public void LineEnd_IsTheHoldingLinesEnd_OnlyForAFinalEnding()
        {
            string line, why;
            Assert.Equal(EndUT, RewatchJumpRows.WatchedLineEndUT(Profile(TerminalState.Recovered), "rec-capsule", out line, out why));
            Assert.Equal("L-capsule", line);
            Assert.Equal("ends-recovered", why);
            // An earlier piece of the same line: the same line's end.
            Assert.Equal(EndUT, RewatchJumpRows.WatchedLineEndUT(Profile(TerminalState.Landed), "rec-capsule-1", out line, out why));
            Assert.Equal(66500.0, RewatchJumpRows.WatchedLineEndUT(Profile(TerminalState.Landed), "rec-root", out line, out why));
            Assert.True(double.IsNaN(RewatchJumpRows.WatchedLineEndUT(Profile(TerminalState.Landed), "debris", out line, out why)));
            Assert.Equal("watched-not-on-a-line", why);
            Assert.True(double.IsNaN(RewatchJumpRows.WatchedLineEndUT(Profile(TerminalState.Docked), "rec-capsule", out line, out why)));
            Assert.Equal("line-ends-docked", why);
            Assert.True(double.IsNaN(RewatchJumpRows.WatchedLineEndUT(Profile(TerminalState.Boarded), "rec-capsule", out line, out why)));
            Assert.Equal("line-ends-boarded", why);
            Assert.True(double.IsNaN(RewatchJumpRows.WatchedLineEndUT(Profile(null), "rec-capsule", out line, out why)));
            Assert.Equal("line-end-open", why);
            Assert.True(double.IsNaN(RewatchJumpRows.WatchedLineEndUT(Profile(TerminalState.Landed, lineDrawn: false), "rec-capsule", out line, out why)));
            Assert.Equal("line-not-drawn", why);
            Assert.True(double.IsNaN(RewatchJumpRows.WatchedLineEndUT(null, "rec-capsule", out line, out why)));
            Assert.Equal("no-profile", why);
        }

        // ------------------------------------------------------------------ the session

        // catches: the playtest's path (1000x through the end, the countdown only after the
        // far watch's end): the warp steps down and Ending starts at endUT - 5 at 1x.
        [Fact]
        public void Session_At1000x_StepsDownAndEndsAtFiveSecondsBefore_At1x()
        {
            Watching();
            ut = EndUT - 5000.0;
            warpIndex = 5;
            double at;
            int rate;
            RunUntilEnding(out at, out rate);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.Equal(0, rate);
            Assert.InRange(at, EndUT - 5.0, EndUT - 5.0 + 0.05);
            Assert.True(RewatchSession.EndingStartedByApproach);
            Assert.True(RewatchSession.EndApproachCaps >= 4, "caps=" + RewatchSession.EndApproachCaps);
            Assert.Equal(new[] { 4, 3, 2, 1, 0 }, requests.Distinct().ToArray());
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("End approach: time warp lowered rateIndex=5 -> 4"));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("End approach: the watched line ends at endUT=67101.8 line=L-rec-capsule watched=rec-capsule")
                && l.Contains("at 1x: Ending starts 5.0 s before the end"));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Ending reason=MissionEnded"));
            // One Profile read for the whole approach.
            Assert.Equal(1, lineEndCalls);
            Assert.Equal(1, RewatchSession.EndApproachBuilds);
        }

        // catches: a countdown that waits for the far watch's end when the clock runs at 1x.
        [Fact]
        public void Session_At1x_EndsAtFiveSecondsBefore_AndLeavesAboutAtTheEnd()
        {
            Watching();
            ut = EndUT - 30.0;
            double at;
            int rate;
            RunUntilEnding(out at, out rate);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.InRange(at, EndUT - 5.0, EndUT - 5.0 + 0.03);
            Assert.Empty(requests);
            // The far watch's end of the mission (its ghost gone) is ignored in Ending.
            RewatchSession.RequestEnd(RewatchLeaveReason.MissionEnded);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            // The countdown runs 5 real seconds at 1x: the leave comes at about the end.
            for (int f = 0; f < 400 && restoreCalls == 0; f++)
                Frame();
            Assert.Equal(1, restoreCalls);
            Assert.InRange(ut, EndUT - 0.1, EndUT + 0.5);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Ending countdown done:")
                && l.Contains("warpDrops=0; leaving reason=MissionEnded"));
        }

        // catches: a big frame or a paused jump past the countdown's start that never starts it.
        [Fact]
        public void Session_Overshoot_StartsEndingAtOnce_ThenDropsTo1x()
        {
            Watching();
            ut = EndUT - 1.0;
            warpIndex = 6;
            RewatchSession.Tick();
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.Contains(logLines, l => l.Contains("End approach: the watched line ends") && l.Contains("overshot at rateIndex=6 rate=10000"));
            RewatchSession.Tick();
            Assert.Equal(0, warpIndex);
            Assert.Contains(logLines, l => l.Contains("Ending: time warp to 1x from rateIndex=6"));
        }

        // catches: the cap fighting a jump's own ladder.
        [Fact]
        public void Session_RunningJump_SuppressesTheCap_TheStartStillComes()
        {
            Watching();
            ut = EndUT - 2000.0;
            Assert.Null(RewatchSession.RequestJump(new RewatchJumpRequest { RowKey = null, TargetUT = EndUT + 100.0, RowUT = EndUT + 100.0 }));
            double at;
            int rate;
            RunUntilEnding(out at, out rate);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.Equal(0, RewatchSession.EndApproachCaps);
            Assert.DoesNotContain(logLines, l => l.Contains("End approach: time warp lowered"));
            Assert.True(at >= EndUT - 5.0);
            Frame();
            Assert.Equal(RewatchJumpOutcome.Cancelled, RewatchSession.LastJumpOutcome);
            Assert.Equal("state-Ending", RewatchSession.LastJumpCancelReason);
        }

        // catches: a NaN end starting anything; today's path (the far watch's end) still works.
        [Fact]
        public void Session_NoLineEnd_KeepsTodaysPath()
        {
            lineEnd = double.NaN;
            Watching();
            ut = EndUT - 3000.0;
            warpIndex = 5;
            for (int f = 0; f < 500; f++)
                Frame();
            Assert.Equal(RewatchState.Watching, RewatchSession.State);
            Assert.Empty(requests);
            Assert.Contains(logLines, l => l.Contains("End approach: watched=rec-capsule") && l.Contains("endUT=none")
                && l.Contains("the far watch's end starts the countdown"));
            RewatchSession.RequestEnd(RewatchLeaveReason.MissionEnded);
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.False(RewatchSession.EndingStartedByApproach);
        }

        // catches: a player who warps back up being let through past the countdown.
        [Fact]
        public void Session_PlayerWarpsBackUp_IsCappedAgain()
        {
            Watching();
            ut = EndUT - 5.0 - 30.0;
            warpIndex = 7;
            RewatchSession.Tick();
            Assert.Equal(3, warpIndex);
            int caps = RewatchSession.EndApproachCaps;
            warpIndex = 6;
            RewatchSession.Tick();
            Assert.Equal(3, warpIndex);
            Assert.Equal(caps + 1, RewatchSession.EndApproachCaps);
            double at;
            int rate;
            RunUntilEnding(out at, out rate);
            Assert.Equal(0, rate);
            Assert.InRange(at, EndUT - 5.0, EndUT - 5.0 + 0.05);
        }

        // catches: the Profile rebuilt every frame, or never rebuilt for a new watched recording.
        [Fact]
        public void Session_LineEnd_IsCachedPerWatchedRecordingAndState()
        {
            Watching();
            ut = EndUT - 3000.0;
            for (int f = 0; f < 50; f++)
                Frame();
            Assert.Equal(1, lineEndCalls);
            watched = "rec-capsule-2";
            Frame();
            Assert.Equal(2, lineEndCalls);
            RecordingStore.BumpStateVersion();
            Frame();
            Assert.Equal(3, lineEndCalls);
            Frame();
            Assert.Equal(3, lineEndCalls);
        }

        // ------------------------------------------------------------------ the far watch's hold

        // catches: a drone left free (falling) while the countdown runs with its target gone.
        [Theory]
        [InlineData(true, true, true, false, (int)FarWatchLostTargetHold.WriteHold)]
        [InlineData(true, true, false, false, (int)FarWatchLostTargetHold.SetAndWriteHold)]
        [InlineData(true, true, false, true, (int)FarWatchLostTargetHold.None)]
        [InlineData(true, false, true, false, (int)FarWatchLostTargetHold.None)]
        [InlineData(false, true, true, false, (int)FarWatchLostTargetHold.None)]
        public void LostTargetHold_KeepsTheHoldInARewatch(bool rewatch, bool drone, bool held, bool inertial, int expected)
        {
            Assert.Equal((FarWatchLostTargetHold)expected,
                FarWatchGapDecisions.DecideRewatchLostTargetHold(rewatch, drone, held, inertial));
        }

        // catches: the hold dropped from the two no-target returns of the follow tick.
        [Fact]
        public void Wiring_TheFollowTicksNoTargetReturnsHoldTheDrone()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "Source", "Parsek", "Controllers", "FarWatchController.cs"));
            int lost = src.IndexOf("follow watch lost its watch-mode target", StringComparison.Ordinal);
            Assert.True(lost > 0);
            int hold = src.IndexOf("HoldRewatchDroneWithoutTarget(\"watch-target-lost\")", lost, StringComparison.Ordinal);
            int end = src.IndexOf("RequestEnd(FarWatchEndReason.WatchExit)", lost, StringComparison.Ordinal);
            Assert.True(hold > 0 && hold < end);
            int gone = src.IndexOf("watched ghost recording is gone; ending the watch", StringComparison.Ordinal);
            int hold2 = src.IndexOf("HoldRewatchDroneWithoutTarget(\"ghost-recording-gone\")", gone, StringComparison.Ordinal);
            int end2 = src.IndexOf("RequestEnd(FarWatchEndReason.GhostGone)", gone, StringComparison.Ordinal);
            Assert.True(gone > 0 && hold2 > 0 && hold2 < end2);
            string session = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "Source", "Parsek", "Controllers", "RewatchSession.cs"));
            Assert.Contains("TickEndApproach();", session);
        }
    }
}
