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
    /// before it at 1x after about 3 real seconds of 1x settle (todo REWATCH-END-WARP-SETTLE): a
    /// warp above 1x is brought down silently within a few frames of the settle on any ladder,
    /// rails or physics, never earlier, never raised, never while a jump owns the warp; a warp
    /// raised inside the settle goes back to 1x with the hint; it starts at once on an
    /// overshoot, and keeps today's path with no end UT; the far watch holds the drone when its
    /// target is gone during the countdown and does not move it onto its end orbit while ending.
    /// </summary>
    [Collection("Sequential")]
    public class MissionRewatchEndApproachTests : IDisposable
    {
        private static readonly float[] Rails = { 1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f };
        // A BetterTimeWarp-style rails ladder: 10x bottom rung, 100000x top.
        private static readonly float[] Btw = { 1f, 10f, 100f, 1000f, 10000f, 100000f };
        private static readonly float[] Physics = { 1f, 2f, 3f, 4f };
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
        private float[] ladder = Rails;
        private bool lowMode;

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
            RewatchSession.WarpRateForTesting = () => ladder[warpIndex];
            RewatchSession.PausedForTesting = () => paused;
            RewatchSession.WarpTo1xForTesting = () => warpIndex = 0;
            RewatchSession.WarpKeyPressedForTesting = () => false;
            RewatchSession.WarpRatesForTesting = () => lowMode ? Rails : ladder;
            RewatchSession.PhysicsWarpRatesForTesting = () => lowMode ? ladder : Physics;
            RewatchSession.LowWarpModeForTesting = () => lowMode;
            RewatchSession.FrameBoundRealSForTesting = () => 0.02;
            ParsekLog.ClockOverrideForTesting = () => realNow;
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
            ut += ladder[warpIndex] * frameSeconds;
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
                ut += ladder[warpIndex] * 0.02;
                realNow += 0.02f;
            }
        }

        private static RewatchEndApproachInputs Inputs(double now, int rateIndex, double end = EndUT,
            bool jump = false, bool paused = false, bool low = false)
        {
            float[] rates = low ? Physics : Rails;
            return new RewatchEndApproachInputs
            {
                EndUT = end, NowUT = now, JumpRunning = jump, Paused = paused, LowMode = low,
                CurrentRateIndex = rateIndex, CurrentRate = rates[rateIndex], Rates = rates,
                TickRealS = 0.02, SettleRealS = RewatchDecisions.EndSettleRealSeconds,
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

        // catches: a cap that raises a low rate, one that binds long before the settle (the
        // playtest's 17 s ladder walk), or one that lets a frame carry the clock past the settle.
        [Theory]
        // stock ladder; remaining = game s to the countdown's start, the settle is its last 3 s
        [InlineData(5, 10000.0, 0.02, 5)]   // 1000x, far: untouched
        [InlineData(5, 43.0, 0.02, 5)]      // 1000x: one frame (20 s) is half the 40 s lead
        [InlineData(5, 42.9, 0.02, 4)]      // just under: 100x
        [InlineData(7, 4003.0, 0.02, 7)]    // 100000x: two frames to the settle, untouched
        [InlineData(7, 4002.0, 0.02, 6)]    // then 10000x
        [InlineData(7, 30.0, 0.02, 4)]      // 27 s lead: 100x (2 s a frame) is the highest under half
        [InlineData(1, 3.21, 0.02, 1)]      // 5x with 0.21 s of lead: 0.1 s a frame fits
        [InlineData(1, 3.19, 0.02, 0)]      // under it: 1x
        [InlineData(4, 3.0, 0.02, 0)]       // inside the settle: 1x from any rung
        [InlineData(7, -1.0, 0.02, 0)]      // past the countdown's start (the overshoot starts Ending)
        [InlineData(5, 43.0, 0.04, 4)]      // a 0.04 s frame halves what fits
        [InlineData(1, 1e9, 0.02, 1)]       // never raised
        [InlineData(0, 1.0, 0.02, 0)]
        public void EventWarpCap_StockLadder(int current, double remaining, double tick, int expected)
        {
            Assert.Equal(expected, RewatchEndApproach.EventWarpCap(remaining, Rails, current, tick,
                RewatchDecisions.EndSettleRealSeconds));
        }

        // catches: a cap that assumes stock's 5x bottom rung or 100000x as the top.
        [Theory]
        [InlineData(5, 4003.0, 5)]          // 100000x
        [InlineData(5, 4002.0, 4)]
        [InlineData(3, 42.9, 2)]            // 1000x -> 100x
        [InlineData(1, 3.41, 1)]            // 10x bottom rung: 0.2 s a frame fits a 0.41 s lead
        [InlineData(1, 3.39, 0)]
        [InlineData(2, 2.0, 0)]
        public void EventWarpCap_BetterTimeWarpLadder(int current, double remaining, int expected)
        {
            Assert.Equal(expected, RewatchEndApproach.EventWarpCap(remaining, Btw, current, 0.02,
                RewatchDecisions.EndSettleRealSeconds));
        }

        // catches: physics warp left above 1x through the settle (the old rule skipped it).
        [Theory]
        [InlineData(3, 100.0, 3)]
        [InlineData(3, 3.17, 3)]            // 4x: 0.08 s a frame fits a 0.17 s lead
        [InlineData(3, 3.15, 2)]
        [InlineData(3, 2.9, 0)]
        [InlineData(1, 3.05, 0)]
        public void EventWarpCap_PhysicsLadder(int current, double remaining, int expected)
        {
            Assert.Equal(expected, RewatchEndApproach.EventWarpCap(remaining, Physics, current, 0.02,
                RewatchDecisions.EndSettleRealSeconds));
        }

        // catches: an unknown ladder read as 1x before the settle, or a NaN clock dropping the warp.
        [Fact]
        public void EventWarpCap_UnknownLadderAndNaN()
        {
            Assert.Equal(5, RewatchEndApproach.EventWarpCap(100.0, null, 5, 0.02, 3.0));
            Assert.Equal(0, RewatchEndApproach.EventWarpCap(2.0, null, 5, 0.02, 3.0));
            Assert.Equal(5, RewatchEndApproach.EventWarpCap(double.NaN, Rails, 5, 0.02, 3.0));
            // A zero tick reads as stock's 0.02 s.
            Assert.Equal(5, RewatchEndApproach.EventWarpCap(43.0, Rails, 5, 0.0, 3.0));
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
            // Physics warp takes the same rule over its own ladder.
            RewatchEndApproachResult low = RewatchEndApproach.Decide(Inputs(EndUT - 6, 2, low: true));
            Assert.Equal(RewatchEndApproachStep.CapWarp, low.Step);
            Assert.Equal(0, low.RateIndex);
            Assert.True(low.InSettleWindow);
            Assert.Equal(RewatchEndApproachStep.Hold, RewatchEndApproach.Decide(Inputs(EndUT - 100, 3, low: true)).Step);
            // 100000x 95 s before the countdown: 1000x (20 s a frame) is the highest under half the 92 s lead.
            RewatchEndApproachResult cap = RewatchEndApproach.Decide(Inputs(EndUT - 100, 7));
            Assert.Equal(RewatchEndApproachStep.CapWarp, cap.Step);
            Assert.Equal(5, cap.RateIndex);
            Assert.False(cap.InSettleWindow);
            Assert.Equal(RewatchEndApproachStep.Hold, RewatchEndApproach.Decide(Inputs(EndUT - 100, 4)).Step);
            Assert.Equal(RewatchEndApproachStep.Hold, RewatchEndApproach.Decide(Inputs(EndUT - 3000, 6)).Step);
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

        /// <summary>
        /// Frames until Ending (as <see cref="RunUntilEnding"/>), noting the real time of the
        /// first warp request (the settle window's opening) and of the last one (the drop to 1x).
        /// </summary>
        private void RunApproach(out double utAtEnding, out int rateAtEnding, out float firstRequestReal,
            out float lastRequestReal, out float endingReal)
        {
            utAtEnding = double.NaN;
            rateAtEnding = -1;
            firstRequestReal = float.NaN;
            lastRequestReal = float.NaN;
            endingReal = float.NaN;
            int seen = 0;
            for (int f = 0; f < 400000; f++)
            {
                double before = ut;
                int rateBefore = warpIndex;
                RewatchSession.Tick();
                if (requests.Count > seen)
                {
                    if (seen == 0)
                        firstRequestReal = realNow;
                    lastRequestReal = realNow;
                    seen = requests.Count;
                }
                if (RewatchSession.State != RewatchState.Watching)
                {
                    utAtEnding = before;
                    rateAtEnding = rateBefore;
                    endingReal = realNow;
                    return;
                }
                ut += ladder[warpIndex] * 0.02;
                realNow += 0.02f;
            }
        }

        private void AssertSilentSettle(double at, int rate, float first, float last, float ending,
            double maxApproachRealS)
        {
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.Equal(0, rate);
            Assert.InRange(at, EndUT - 5.0, EndUT - 5.0 + 0.05);
            Assert.True(RewatchSession.EndingStartedByApproach);
            // About 3 real seconds at 1x before the countdown, never the old dead 5 s...
            Assert.InRange(ending - last, 3.0f, 3.5f);
            // ...and the whole approach, from the window's opening, a few seconds (the playtest: 17 s).
            Assert.InRange(ending - first, 3.0f, (float)maxApproachRealS);
            Assert.Equal(0, requests[requests.Count - 1]);
            // Strictly downward, never raised.
            for (int k = 1; k < requests.Count; k++)
                Assert.True(requests[k] < requests[k - 1], "requests=" + string.Join(",", requests));
            // Silent: no stock-like rate message, no Parsek message before the countdown's own.
            Assert.DoesNotContain(screenMessages, m => !m.StartsWith("Rewatch ending:", StringComparison.Ordinal));
            // Every clamp logged at Info, the window's opening once.
            Assert.Equal(RewatchSession.EndApproachCaps, logLines.Count(l => l.Contains("[INFO][Rewatch]") && l.Contains("End approach: warp held rateIndex=")));
            Assert.Equal(requests.Count, RewatchSession.EndApproachCaps);
            Assert.Equal(1, logLines.Count(l => l.Contains("[Rewatch]") && l.Contains("End approach: warp settle window opens")));
        }

        // catches: the playtest's path (1000x through the end): the old ladder walk (3.5 s a rung,
        // then 5 s of dead 1x) instead of a quick silent drop and about 3 s of 1x before Ending at
        // endUT - 5.
        [Fact]
        public void Session_At1000x_DropsSilentlyAndEndsAtFiveSecondsBefore_AfterAboutThreeSecondsAt1x()
        {
            Watching();
            ut = EndUT - 5000.0;
            warpIndex = 5;
            double at;
            int rate;
            float first, last, ending;
            RunApproach(out at, out rate, out first, out last, out ending);
            AssertSilentSettle(at, rate, first, last, ending, 4.5);
            Assert.Equal(new[] { 4, 3, 2, 1, 0 }, requests.ToArray());
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("End approach: warp settle window opens remainingS=")
                && l.Contains(" rate=1000 rateIndex=5 ladderTopRate=100000 settleRealS=3.0 tickS=0.020 mode=rails"));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("End approach: warp held rateIndex=5 -> 4 rate=1000") && l.Contains("inSettle=False"));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("End approach: the watched line ends at endUT=67101.8 line=L-rec-capsule watched=rec-capsule")
                && l.Contains("at 1x: Ending starts 5.0 s before the end") && l.Contains("(warp held 5 times on the way)"));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Ending reason=MissionEnded"));
            // One Profile read for the whole approach.
            Assert.Equal(1, lineEndCalls);
            Assert.Equal(1, RewatchSession.EndApproachBuilds);
        }

        // catches: a cap tied to stock's ladder (5x bottom): BetterTimeWarp's 10x bottom and 100000x top.
        [Fact]
        public void Session_BetterTimeWarpLadder_FromTheTop_DropsSilentlyToTheSettle()
        {
            ladder = Btw;
            Watching();
            ut = EndUT - 2e6;
            warpIndex = 5;
            double at;
            int rate;
            float first, last, ending;
            RunApproach(out at, out rate, out first, out last, out ending);
            AssertSilentSettle(at, rate, first, last, ending, 5.0);
            Assert.Equal(new[] { 4, 3, 2, 1, 0 }, requests.ToArray());
            Assert.Contains(logLines, l => l.Contains("End approach: warp settle window opens") && l.Contains("rate=100000 rateIndex=5 ladderTopRate=100000"));
        }

        // catches: physics warp left at 4x through the settle (the old rule left it alone).
        [Fact]
        public void Session_PhysicsWarp_TakesTheSameRule()
        {
            ladder = Physics;
            lowMode = true;
            Watching();
            ut = EndUT - 200.0;
            warpIndex = 3;
            double at;
            int rate;
            float first, last, ending;
            RunApproach(out at, out rate, out first, out last, out ending);
            AssertSilentSettle(at, rate, first, last, ending, 3.6);
            Assert.Contains(logLines, l => l.Contains("End approach: warp settle window opens") && l.Contains("ladderTopRate=4") && l.Contains("mode=physics"));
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
            Assert.DoesNotContain(logLines, l => l.Contains("End approach: warp held"));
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

        // catches: a warp raised inside the settle let through, or put back with stock's rate
        // message and no hint (the playtest: snapped back every Update with no word).
        [Fact]
        public void Session_PlayerRaisesWarpInsideTheSettle_BackTo1x_WithTheHint()
        {
            Watching();
            ut = EndUT - 5.0 - 2.0;
            RewatchSession.Tick();
            Assert.Empty(requests);
            Assert.True(RewatchSession.EndApproachHintActive);
            Assert.Equal("warp held: mission ends in 7 s  |  [ ] leave", RewatchSession.ReadOverlayFacts().HintText);
            warpIndex = 6;
            RewatchSession.Tick();
            Assert.Equal(0, warpIndex);
            Assert.Equal(new[] { 0 }, requests.ToArray());
            Assert.Contains(logLines, l => l.Contains("[INFO][Rewatch]") && l.Contains("End approach: warp held rateIndex=6 -> 0 rate=10000") && l.Contains("inSettle=True"));
            Assert.Contains(logLines, l => l.Contains("End approach: warp settle window opens remainingS=2.0 rate=10000 rateIndex=6"));
            // A second press: a second Info line (never rate-limited away).
            warpIndex = 2;
            RewatchSession.Tick();
            Assert.Equal(0, warpIndex);
            Assert.Equal(2, logLines.Count(l => l.Contains("End approach: warp held rateIndex=")));
            Assert.Equal(1, logLines.Count(l => l.Contains("End approach: warp settle window opens")));
            Assert.Empty(screenMessages);
            Assert.StartsWith("warp held: mission ends in", RewatchSession.ReadOverlayFacts().HintText);
        }

        // catches: an auto warp (harness WarpToUT, a stock warp-to) that re-raises the same rung
        // every Update inside the settle flooding the log at about 60 Info lines a second.
        [Fact]
        public void Session_AutoWarpReRaisingEveryFrame_ClampLogIsRateLimitedPerPair()
        {
            Watching();
            ut = EndUT - 5.0 - 2.5;
            RewatchSession.Tick();
            // Half a second of frames, each re-raising 1000x before the session's Update.
            for (int f = 0; f < 25; f++)
            {
                warpIndex = 5;
                RewatchSession.Tick();
                Assert.Equal(0, warpIndex);
                realNow += 0.02f;
            }
            Assert.Equal(25, RewatchSession.EndApproachCaps);
            Assert.Equal(1, logLines.Count(l => l.Contains("End approach: warp held rateIndex=5 -> 0")));
            // A different pair prints at once.
            warpIndex = 3;
            RewatchSession.Tick();
            Assert.Equal(1, logLines.Count(l => l.Contains("End approach: warp held rateIndex=3 -> 0")));
            // After a second the same pair prints again with the suppressed count.
            realNow += 1.0f;
            warpIndex = 5;
            RewatchSession.Tick();
            Assert.Contains(logLines, l => l.Contains("End approach: warp held rateIndex=5 -> 0") && l.Contains("| suppressed=24"));
        }

        // catches: a cap or a hint that binds long before the settle (the player warps freely there).
        [Fact]
        public void Session_PlayerRaisesWarpOutsideTheWindow_IsLeftAlone()
        {
            Watching();
            ut = EndUT - 5.0 - 3000.0;
            RewatchSession.Tick();
            warpIndex = 5;
            for (int f = 0; f < 50; f++)
                Frame();
            Assert.Equal(5, warpIndex);
            Assert.Empty(requests);
            Assert.False(RewatchSession.EndApproachHintActive);
            Assert.Equal(RewatchDecisions.OverlayHintText, RewatchSession.ReadOverlayFacts().HintText);
            Assert.DoesNotContain(logLines, l => l.Contains("End approach: warp held") || l.Contains("warp settle window"));
        }

        // catches: the hint's wording, its rounding, or a culture-dependent number.
        [Fact]
        public void OverlayHint_SaysWhyAndHowLong()
        {
            Assert.Equal(RewatchDecisions.OverlayHintText, RewatchDecisions.OverlayHint(false, 7.0));
            Assert.Equal(RewatchDecisions.OverlayHintText, RewatchDecisions.OverlayHint(true, double.NaN));
            Assert.Equal("warp held: mission ends in 8 s  |  [ ] leave", RewatchDecisions.OverlayHint(true, 7.2));
            Assert.Equal("warp held: mission ends in 5 s  |  [ ] leave", RewatchDecisions.OverlayHint(true, 5.0));
            Assert.Equal("warp held: mission ends in 0 s  |  [ ] leave", RewatchDecisions.OverlayHint(true, -1.0));
        }

        // catches: the approach's warp change posting stock's rate message (the 2-argument SetRate).
        [Fact]
        public void Wiring_TheApproachSetsTheRateSilently()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string dir = System.IO.Path.Combine(root, "Source", "Parsek", "Controllers");
            string approach = System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "RewatchSession.EndApproach.cs"));
            Assert.Contains("SetWarpRateSilent(result.RateIndex);", approach);
            Assert.DoesNotContain("SetWarpRate(result.RateIndex", approach);
            string jump = System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "RewatchSession.Jump.cs"));
            int core = jump.IndexOf("private static void SetWarpRateSilentCore(int index)", StringComparison.Ordinal);
            Assert.True(core > 0);
            Assert.True(jump.IndexOf("TimeWarp.SetRate(index, true, false);", core, StringComparison.Ordinal) > core);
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

        // catches: the drone moved onto its end orbit under the restore message (the playtest's
        // 1.7 km camera jump on the leave frame), or the placement lost outside a rewatch's Ending.
        [Theory]
        [InlineData(true, true, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        [InlineData(false, false, false)]
        public void KeepsDroneAtRewatchEnd_OnlyWhileARewatchEnds(bool rewatch, bool ending, bool expected)
        {
            Assert.Equal(expected, FarWatchGapDecisions.KeepsDroneAtRewatchEnd(rewatch, ending));
        }

        // catches: the keep decision dropped from the past-end hold's placement.
        [Fact]
        public void Wiring_ThePastEndPlacementIsSkippedWhileARewatchEnds()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "Source", "Parsek", "Controllers", "FarWatchController.Gaps.cs"));
            int keep = src.IndexOf("FarWatchGapDecisions.KeepsDroneAtRewatchEnd(rewatch, RewatchSession.State == RewatchState.Ending)", StringComparison.Ordinal);
            int place = src.IndexOf("PlaceDroneOnEndOrbit(\"past-end\"", StringComparison.Ordinal);
            Assert.True(keep > 0 && place > keep, "keep=" + keep + " place=" + place);
            Assert.True(src.IndexOf("else", keep, StringComparison.Ordinal) < place);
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
