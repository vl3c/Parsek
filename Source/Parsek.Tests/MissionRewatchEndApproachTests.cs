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
    /// warp above 1x steps down one rung at a time, silently, each step eased like stock's over
    /// 1 s and each rung held 1 s, reaching 1x as the settle begins (owner 2026-12-03, todo
    /// REWATCH-WARP-STEPPED-SLOWDOWN) on any ladder, rails or physics, never earlier, never
    /// raised, never while a jump owns the warp; a warp raised inside the settle goes back to 1x
    /// at once with the hint; it starts at once on an overshoot, and keeps today's path with no
    /// end UT; the far watch holds the drone when its target is gone during the countdown and does
    /// not move it onto its end orbit while ending. The session simulation models stock's eased
    /// change: the rate lerps from the live rate to the new rung over 1 real second.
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
        private readonly List<bool> instants = new List<bool>();
        private readonly List<float> requestReals = new List<float>();
        private readonly List<double> requestLives = new List<double>();
        private int warpIndex;
        // Stock's eased change, simulated: the rate lerps from easeFrom to the rung over the ease.
        private int easeTo = -1;
        private double easeFrom;
        private float easeStart;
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
            RewatchSession.WarpRateForTesting = () => (float)LiveRate();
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
                // Stock's eased change starts from its previous TARGET rate (decompiled
                // assumeWarpRate: last_rate = tgt_rate), not the live one.
                double from = ladder[warpIndex];
                requestLives.Add(LiveRate());
                requests.Add(i);
                instants.Add(instant);
                requestReals.Add(realNow);
                if (instant)
                {
                    easeTo = -1;
                }
                else
                {
                    easeTo = i;
                    easeFrom = from;
                    easeStart = realNow;
                }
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

        /// <summary>
        /// The live rate: the rung's, or inside an eased change (instant=false) stock's linear lerp
        /// from the rate at the request to the rung over <see cref="RewatchDecisions.WarpStepEaseRealSeconds"/>.
        /// A rate index set directly by a test is its rung's rate.
        /// </summary>
        private double LiveRate()
        {
            if (easeTo >= 0 && easeTo == warpIndex)
            {
                double t = (realNow - easeStart) / RewatchDecisions.WarpStepEaseRealSeconds;
                if (t >= 0.0 && t < 1.0)
                    return easeFrom + (ladder[warpIndex] - easeFrom) * t;
            }
            return ladder[warpIndex];
        }

        /// <summary>One frame: the session's tick, then the clock advances at the live rate for a 0.02 s frame.</summary>
        private void Frame(double frameSeconds = 0.02)
        {
            RewatchSession.Tick();
            ut += LiveRate() * frameSeconds;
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
                ut += LiveRate() * 0.02;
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

        private static int Cap(double remaining, float[] rates, int current, double tick = 0.02)
        {
            return RewatchEndApproach.EventWarpCap(remaining, rates, current, tick,
                RewatchDecisions.EndSettleRealSeconds, RewatchDecisions.WarpStepSettleRealSeconds,
                RewatchDecisions.WarpStepEaseRealSeconds);
        }

        // catches: a cap that raises a low rate, one that binds long before the rungs below need the
        // time (the playtest's 17 s ladder walk), one that drops several rungs where the stepped
        // slowdown still fits, or one that lets the descent run into the settle.
        [Theory]
        // stock ladder; remaining = game s to the countdown's start, the settle is its last 3 s;
        // rung k holds while lead - rates[k] * tick >= the descent below it (each lower rung's
        // ramp (r[j+1] + r[j]) / 2 game s, plus a 1 s hold above 1x): 5x 3.0, 10x 15.5, 50x 55.5,
        // 100x 180.5, 1000x 830.5, 10000x 7330.5, 100000x 72330.5 game s.
        [InlineData(5, 10000.0, 0.02, 5)]   // 1000x, far: untouched
        [InlineData(5, 853.6, 0.02, 5)]     // 1000x: 830.5 + one 20 s Update fits a 850.6 s lead
        [InlineData(5, 853.4, 0.02, 4)]     // just under: one rung down, 100x
        [InlineData(7, 74334.0, 0.02, 7)]   // 100000x: untouched
        [InlineData(7, 74333.0, 0.02, 6)]   // then 10000x
        [InlineData(7, 30.0, 0.02, 2)]      // raised late, 27 s lead: 10x is the highest rung that still fits
        [InlineData(1, 6.11, 0.02, 1)]      // 5x: the 3 s ramp to 1x plus one 0.1 s Update fits a 3.11 s lead
        [InlineData(1, 6.09, 0.02, 0)]      // under it: the ramp to 1x starts
        [InlineData(4, 3.0, 0.02, 0)]       // inside the settle: 1x from any rung
        [InlineData(7, -1.0, 0.02, 0)]      // past the countdown's start (the overshoot starts Ending)
        [InlineData(5, 853.6, 0.04, 4)]     // a 0.04 s Update needs 40 s more at 1000x
        [InlineData(1, 1e9, 0.02, 1)]       // never raised
        [InlineData(0, 1.0, 0.02, 0)]
        public void EventWarpCap_StockLadder(int current, double remaining, double tick, int expected)
        {
            Assert.Equal(expected, Cap(remaining, Rails, current, tick));
        }

        // catches: a cap that assumes stock's 5x bottom rung or 100000x as the top.
        [Theory]
        // 10x 5.5, 100x 70.5, 1000x 720.5, 10000x 7220.5, 100000x 72220.5 game s below each rung.
        [InlineData(5, 74224.0, 5)]         // 100000x
        [InlineData(5, 74223.0, 4)]
        [InlineData(3, 743.6, 3)]           // 1000x
        [InlineData(3, 743.4, 2)]           // 1000x -> 100x
        [InlineData(1, 8.71, 1)]            // 10x bottom rung: the 5.5 s ramp plus 0.2 s fits a 5.71 s lead
        [InlineData(1, 8.69, 0)]
        [InlineData(2, 2.0, 0)]
        public void EventWarpCap_BetterTimeWarpLadder(int current, double remaining, int expected)
        {
            Assert.Equal(expected, Cap(remaining, Btw, current));
        }

        // catches: physics warp left above 1x through the settle (the old rule skipped it).
        [Theory]
        // 2x 1.5, 3x 6.0, 4x 12.5 game s below each rung.
        [InlineData(3, 100.0, 3)]
        [InlineData(3, 15.6, 3)]            // 4x: 12.5 + 0.08 fits a 12.6 s lead
        [InlineData(3, 15.56, 2)]
        [InlineData(3, 2.9, 0)]
        [InlineData(1, 4.55, 1)]
        [InlineData(1, 4.53, 0)]
        public void EventWarpCap_PhysicsLadder(int current, double remaining, int expected)
        {
            Assert.Equal(expected, Cap(remaining, Physics, current));
        }

        // catches: an unknown ladder read as 1x before the settle, or a NaN clock dropping the warp.
        [Fact]
        public void EventWarpCap_UnknownLadderAndNaN()
        {
            Assert.Equal(5, Cap(100.0, null, 5));
            Assert.Equal(0, Cap(2.0, null, 5));
            Assert.Equal(5, Cap(double.NaN, Rails, 5));
            // A zero tick reads as stock's 0.02 s.
            Assert.Equal(5, Cap(853.6, Rails, 5, 0.0));
            Assert.Equal(4, Cap(853.4, Rails, 5, 0.0));
        }

        // catches: the end approach planning its own descent instead of the shared stepped slowdown.
        [Theory]
        [InlineData(5, 900.0)]
        [InlineData(7, 80000.0)]
        [InlineData(7, 2000.0)]
        [InlineData(3, 40.0)]
        public void EventWarpCap_IsTheSteppedSlowdownToTheSettle(int current, double remaining)
        {
            Assert.Equal(WarpLadder.SteppedRateIndex(remaining - RewatchDecisions.EndSettleRealSeconds, Rails, current, 0,
                    RewatchDecisions.WarpStepSettleRealSeconds, RewatchDecisions.WarpStepEaseRealSeconds, 0.02),
                Cap(remaining, Rails, current));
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
            // 100000x 95 s before the countdown: 50x is the highest rung whose descent (55.5 s
            // below it plus one Update) fits the 92 s lead.
            RewatchEndApproachResult cap = RewatchEndApproach.Decide(Inputs(EndUT - 100, 7));
            Assert.Equal(RewatchEndApproachStep.CapWarp, cap.Step);
            Assert.Equal(3, cap.RateIndex);
            Assert.False(cap.InSettleWindow);
            // 100x 95 s out: one rung down (100x needs 182.5 s); 195 s out it holds.
            Assert.Equal(3, RewatchEndApproach.Decide(Inputs(EndUT - 100, 4)).RateIndex);
            Assert.Equal(RewatchEndApproachStep.Hold, RewatchEndApproach.Decide(Inputs(EndUT - 200, 4)).Step);
            // 10000x needs 7530.5 s: 2995 s out it steps to 1000x, 7995 s out it holds.
            Assert.Equal(5, RewatchEndApproach.Decide(Inputs(EndUT - 3000, 6)).RateIndex);
            Assert.Equal(RewatchEndApproachStep.Hold, RewatchEndApproach.Decide(Inputs(EndUT - 8000, 6)).Step);
        }

        // catches (design 14, owner item 1): a crash's end countdown starting before its explosion,
        // or the explosion watched at warp.
        [Fact]
        public void Session_LineEndingInAnExplosion_NoEarlyEnding_At1xForTheExplosion()
        {
            RewatchSession.WatchedLineEndForTesting = (tree, rec) => new RewatchLineEnd
            {
                EndUT = double.NaN, EndsInExplosion = true, ExplosionUT = EndUT, LineId = "L-" + rec,
                Why = RewatchJumpRows.WhyEndsDestroyedAfterExplosion,
            };
            RewatchSession.NextShipRowsForTesting = () => new List<RewatchNextShipCandidate>();
            Watching();
            ut = EndUT - 5000.0;
            warpIndex = 5;
            double rateAtExplosion = double.NaN;
            for (int f = 0; f < 400000 && ut < EndUT + 3.0; f++)
            {
                RewatchSession.Tick();
                Assert.Equal(RewatchState.Watching, RewatchSession.State);
                if (double.IsNaN(rateAtExplosion) && ut >= EndUT)
                    rateAtExplosion = LiveRate();
                ut += LiveRate() * 0.02;
                realNow += 0.02f;
            }
            Assert.True(rateAtExplosion <= RewatchDecisions.OneXRate);
            Assert.False(RewatchSession.EndingStartedByApproach);
            Assert.Equal(1, logLines.Count(l => l.Contains("[Rewatch]") && l.Contains("NextShip wait source=approach step=WaitForExplosion")));
            Assert.Contains(logLines, l => l.Contains("End approach: watched=rec-capsule") && l.Contains("explosionUT=67101.8"));
            Assert.DoesNotContain(screenMessages, m => m.StartsWith("Rewatch ending:", StringComparison.Ordinal));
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
            Assert.Equal(EndUT, RewatchLineEndReads.WatchedLineEndUT(Profile(TerminalState.Recovered), "rec-capsule", out line, out why));
            Assert.Equal("L-capsule", line);
            Assert.Equal("ends-recovered", why);
            // An earlier piece of the same line: the same line's end.
            Assert.Equal(EndUT, RewatchLineEndReads.WatchedLineEndUT(Profile(TerminalState.Landed), "rec-capsule-1", out line, out why));
            // The root line ends Destroyed with an explosion: no early countdown (design 14, owner item 1).
            double explosionUT;
            Assert.True(double.IsNaN(RewatchJumpRows.WatchedLineEndUT(Profile(TerminalState.Landed), "rec-root",
                null, out line, out why, out explosionUT)));
            Assert.Equal(RewatchJumpRows.WhyEndsDestroyedAfterExplosion, why);
            Assert.Equal(66500.0, explosionUT);
            Assert.True(double.IsNaN(RewatchLineEndReads.WatchedLineEndUT(Profile(TerminalState.Landed), "debris", out line, out why)));
            Assert.Equal("watched-not-on-a-line", why);
            Assert.True(double.IsNaN(RewatchLineEndReads.WatchedLineEndUT(Profile(TerminalState.Docked), "rec-capsule", out line, out why)));
            Assert.Equal("line-ends-docked", why);
            Assert.True(double.IsNaN(RewatchLineEndReads.WatchedLineEndUT(Profile(TerminalState.Boarded), "rec-capsule", out line, out why)));
            Assert.Equal("line-ends-boarded", why);
            Assert.True(double.IsNaN(RewatchLineEndReads.WatchedLineEndUT(Profile(null), "rec-capsule", out line, out why)));
            Assert.Equal("line-end-open", why);
            Assert.True(double.IsNaN(RewatchLineEndReads.WatchedLineEndUT(Profile(TerminalState.Landed, lineDrawn: false), "rec-capsule", out line, out why)));
            Assert.Equal("line-not-drawn", why);
            Assert.True(double.IsNaN(RewatchLineEndReads.WatchedLineEndUT(null, "rec-capsule", out line, out why)));
            Assert.Equal("no-profile", why);
        }

        // catches: a kerbal's line read as ending Landed because the boarded vessel's piece,
        // which starts at the Board branch point before the kerbal's recording ends, sorts last
        // on the person's line; the approach then ran a "Next:" countdown on a boarding
        // (todo WATCH-BOARD-FOLLOWS-AT-ONCE, lane MRW-12).
        [Fact]
        public void LineEnd_WatchedPieceEndsBoarded_NoEnd_EvenWhenTheLineGoesOnLanded()
        {
            var profile = new MissionProfile();
            var person = new MissionProfileLine { LineId = "L-kerbal", EndUT = 184.9 };
            person.Pieces.Add(new Recording { RecordingId = "rec-kerbal", TerminalStateValue = TerminalState.Boarded });
            person.Pieces.Add(new Recording { RecordingId = "rec-boarded", TerminalStateValue = TerminalState.Landed });
            profile.Lines.Add(person);
            string line, why;
            Assert.True(double.IsNaN(RewatchLineEndReads.WatchedLineEndUT(profile, "rec-kerbal", out line, out why)));
            Assert.Equal("L-kerbal", line);
            Assert.Equal("watched-ends-boarded", why);
            // Docked is the same rule.
            person.Pieces[0].TerminalStateValue = TerminalState.Docked;
            Assert.True(double.IsNaN(RewatchLineEndReads.WatchedLineEndUT(profile, "rec-kerbal", out line, out why)));
            Assert.Equal("watched-ends-docked", why);
            // The line's own last piece still reads its end.
            Assert.Equal(184.9, RewatchLineEndReads.WatchedLineEndUT(profile, "rec-boarded", out line, out why));
            Assert.Equal("ends-landed", why);
        }

        // ------------------------------------------------------------------ the session

        /// <summary>
        /// Frames until Ending (as <see cref="RunUntilEnding"/>), noting the real time of Ending
        /// and the UT at which the live rate first reached 1x after the step-down began.
        /// </summary>
        private void RunApproach(out double utAtEnding, out int rateAtEnding, out float endingReal,
            out double oneXUT)
        {
            utAtEnding = double.NaN;
            rateAtEnding = -1;
            endingReal = float.NaN;
            oneXUT = double.NaN;
            for (int f = 0; f < 400000; f++)
            {
                double before = ut;
                int rateBefore = warpIndex;
                RewatchSession.Tick();
                if (RewatchSession.State != RewatchState.Watching)
                {
                    utAtEnding = before;
                    rateAtEnding = rateBefore;
                    endingReal = realNow;
                    return;
                }
                if (double.IsNaN(oneXUT) && requests.Count > 0 && warpIndex == 0 && LiveRate() <= RewatchDecisions.OneXRate)
                    oneXUT = ut;
                ut += LiveRate() * 0.02;
                realNow += 0.02f;
            }
        }

        /// <summary>
        /// The planned stepped slowdown, read off a simulated approach: exactly
        /// <paramref name="expected"/> (strictly downward, every rung, ending at 1x), every step
        /// eased, every rung left above 1x held about the ease plus the hold (2 real s), the live
        /// rate at 1x about when the settle begins, about the ease plus the settle of real time from
        /// the last step to Ending at endUT - 5, silent, every step logged, the opening line once.
        /// </summary>
        private void AssertSteppedSettle(double at, int rate, float ending, double oneXUT, int[] expected)
        {
            double ease = RewatchDecisions.WarpStepEaseRealSeconds;
            double hold = RewatchDecisions.WarpStepSettleRealSeconds;
            double settle = RewatchDecisions.EndSettleRealSeconds;
            Assert.Equal(RewatchState.Ending, RewatchSession.State);
            Assert.Equal(0, rate);
            Assert.InRange(at, EndUT - 5.0, EndUT - 5.0 + 0.05);
            Assert.True(RewatchSession.EndingStartedByApproach);
            Assert.Equal(expected, requests.ToArray());
            for (int k = 1; k < requests.Count; k++)
                Assert.Equal(requests[k - 1] - 1, requests[k]);
            // Every planned step is stock's eased change.
            Assert.All(instants, instant => Assert.False(instant));
            // Each rung the descent passes through: the 1 s ease into it, then the 1 s hold.
            for (int k = 1; k < requestReals.Count; k++)
                Assert.InRange(requestReals[k] - requestReals[k - 1], ease + hold - 0.2, ease + hold + 0.25);
            // 1x reached about when the settle begins...
            Assert.InRange(RewatchEndApproach.CountdownStartUT(EndUT) - oneXUT, settle - 0.15, settle + 0.15);
            // ...so the last step's ease plus the settle run before the countdown.
            Assert.InRange(ending - requestReals[requestReals.Count - 1], ease + settle - 0.2, ease + settle + 0.3);
            // Silent: no stock-like rate message, no Parsek message before the countdown's own.
            Assert.DoesNotContain(screenMessages, m => !m.StartsWith("Rewatch ending:", StringComparison.Ordinal));
            // Every step logged at Info, eased, the step-down's opening once.
            Assert.Equal(RewatchSession.EndApproachCaps, logLines.Count(l => l.Contains("[INFO][Rewatch]") && l.Contains("End approach: warp held rateIndex=")));
            Assert.Equal(requests.Count, RewatchSession.EndApproachCaps);
            Assert.Equal(requests.Count, logLines.Count(l => l.Contains("End approach: warp held rateIndex=") && l.Contains("; silent, eased)")));
            Assert.Equal(1, logLines.Count(l => l.Contains("[Rewatch]") && l.Contains("End approach: warp step-down begins")));
        }

        // catches: the playtest's path (1000x through the end): the old ladder walk (3.5 s a rung,
        // then 5 s of dead 1x), or the few-frame drop the stepped slowdown replaced, instead of one
        // eased, held step per rung reaching 1x as the 3 s settle begins and Ending at endUT - 5.
        [Fact]
        public void Session_At1000x_StepsDownEveryRung_EasedAndHeld_ThenAboutThreeSecondsAt1x()
        {
            Watching();
            ut = EndUT - 5000.0;
            warpIndex = 5;
            double at, oneXUT;
            int rate;
            float ending;
            RunApproach(out at, out rate, out ending, out oneXUT);
            AssertSteppedSettle(at, rate, ending, oneXUT, new[] { 4, 3, 2, 1, 0 });
            string begins = logLines.Single(l => l.Contains("[Rewatch]") && l.Contains("End approach: warp step-down begins remainingS="));
            Assert.Contains(" rate=1000 rateIndex=5 ladderTopRate=100000 settleRealS=3.0 tickS=0.020 mode=rails", begins);
            Assert.Contains("holdS=1.0 easeS=1.0", begins);
            // The step-down begins when 1000x's descent (830.5 game s) plus one 20 s Update no
            // longer fits the lead (the settle's 3 s on top): inside one Update of 853.5 s.
            string remainingText = begins.Substring(begins.IndexOf("remainingS=", StringComparison.Ordinal) + "remainingS=".Length);
            remainingText = remainingText.Substring(0, remainingText.IndexOf(' '));
            Assert.InRange(double.Parse(remainingText, System.Globalization.CultureInfo.InvariantCulture), 833.4, 853.6);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("End approach: warp held rateIndex=5 -> 4 rate=1000")
                && l.Contains("inSettle=False") && l.Contains("(step 1; silent, eased)"));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("End approach: warp held rateIndex=1 -> 0")
                && l.Contains("(step 5; silent, eased)"));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("End approach: the watched line ends at endUT=67101.8 line=L-rec-capsule watched=rec-capsule")
                && l.Contains("at 1x: Ending starts 5.0 s before the end") && l.Contains("(warp held 5 times on the way)"));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Ending reason=MissionEnded"));
            // One Profile read for the whole approach.
            Assert.Equal(1, lineEndCalls);
            Assert.Equal(1, RewatchSession.EndApproachBuilds);
        }

        // catches: a slowdown tied to stock's ladder (5x bottom): BetterTimeWarp's 10x bottom and 100000x top.
        [Fact]
        public void Session_BetterTimeWarpLadder_FromTheTop_StepsDownEveryRungToTheSettle()
        {
            ladder = Btw;
            Watching();
            ut = EndUT - 2e6;
            warpIndex = 5;
            double at, oneXUT;
            int rate;
            float ending;
            RunApproach(out at, out rate, out ending, out oneXUT);
            AssertSteppedSettle(at, rate, ending, oneXUT, new[] { 4, 3, 2, 1, 0 });
            Assert.Contains(logLines, l => l.Contains("End approach: warp step-down begins") && l.Contains("rate=100000 rateIndex=5 ladderTopRate=100000"));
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
            double at, oneXUT;
            int rate;
            float ending;
            RunApproach(out at, out rate, out ending, out oneXUT);
            AssertSteppedSettle(at, rate, ending, oneXUT, new[] { 2, 1, 0 });
            Assert.Contains(logLines, l => l.Contains("End approach: warp step-down begins") && l.Contains("ladderTopRate=4") && l.Contains("mode=physics"));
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

        // catches: a warp raised inside the settle let through, put back with stock's rate message
        // and no hint (the playtest: snapped back every Update with no word), or put back eased
        // (the clock would run the raised rate through a second of the settle).
        [Fact]
        public void Session_PlayerRaisesWarpInsideTheSettle_BackTo1x_WithTheHint()
        {
            Watching();
            ut = EndUT - 5.0 - 2.0;
            RewatchSession.Tick();
            Assert.Empty(requests);
            Assert.True(RewatchSession.EndApproachHintActive);
            Assert.Equal("warp held: mission ends in 7 s  |  Esc leave", RewatchSession.ReadOverlayFacts().HintText);
            warpIndex = 6;
            RewatchSession.Tick();
            Assert.Equal(0, warpIndex);
            Assert.Equal(new[] { 0 }, requests.ToArray());
            Assert.Equal(new[] { true }, instants.ToArray());
            Assert.Contains(logLines, l => l.Contains("[INFO][Rewatch]") && l.Contains("End approach: warp held rateIndex=6 -> 0 rate=10000")
                && l.Contains("inSettle=True") && l.Contains("(step 1; silent, instant)"));
            Assert.Contains(logLines, l => l.Contains("End approach: warp step-down begins remainingS=2.0 rate=10000 rateIndex=6"));
            // A second press: a second Info line (never rate-limited away).
            warpIndex = 2;
            RewatchSession.Tick();
            Assert.Equal(0, warpIndex);
            Assert.Equal(new[] { true, true }, instants.ToArray());
            Assert.Equal(2, logLines.Count(l => l.Contains("End approach: warp held rateIndex=")));
            Assert.Equal(1, logLines.Count(l => l.Contains("End approach: warp step-down begins")));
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

        // catches: an eased clamp of a warp the player raised before the settle. Stock's eased
        // change starts from its previous TARGET rate (assumeWarpRate: last_rate = tgt_rate), so an
        // eased clamp from a raised 100000x ran up to a second near 100000x, a budget the stepped
        // slowdown never counted, and the clock overshot the countdown far from the end.
        [Theory]
        [InlineData(5, 1500.0)]
        [InlineData(6, 7000.0)]
        public void Session_PlayerRaisesWarpBeforeTheSettle_ClampedInstantly_NoOvershoot(int fromIndex, double leftS)
        {
            Watching();
            ut = EndUT - 5.0 - leftS;
            warpIndex = fromIndex;
            RewatchSession.Tick();
            int before = requests.Count;
            // The player's raise to the top rung: stock eases it from its previous target.
            easeFrom = ladder[warpIndex];
            easeTo = 7;
            easeStart = realNow;
            warpIndex = 7;
            double at;
            int rate;
            RunUntilEnding(out at, out rate);
            Assert.Equal(0, rate);
            Assert.InRange(at, EndUT - 5.0 - 0.05, EndUT - 5.0 + 0.05);
            Assert.True(requests.Count > before);
            // The first clamp after the raise (from the raised, still easing rung) is instant.
            Assert.True(instants[before]);
            Assert.DoesNotContain(logLines, l => l.Contains("overshot at rateIndex="));
        }

        // catches: an instant clamp above the live rate (V's Steam log 2026-12-03 19:22:05: live
        // 23x still easing toward 1000x, 124 s left, the cap set 100x instantly, so the clock
        // jumped UP before it slowed down).
        [Fact]
        public void Decide_InstantClampFromAClimbingWarp_NeverAboveTheLiveRate()
        {
            RewatchEndApproachInputs i = Inputs(EndUT - 5.0 - 124.0, 3);
            i.Rates = Btw;
            i.CurrentRate = 23.1f;
            RewatchEndApproachResult r = RewatchEndApproach.Decide(i);
            Assert.Equal(RewatchEndApproachStep.CapWarp, r.Step);
            Assert.True(r.Instant);
            Assert.Equal(1, r.RateIndex);
            // Settled on 1000x: the same cap is the planned one-rung eased step to 100x.
            i.CurrentRate = 1000f;
            r = RewatchEndApproach.Decide(i);
            Assert.False(r.Instant);
            Assert.Equal(2, r.RateIndex);
        }

        // catches: the same jump up end to end: the player raises warp while stock still eases it.
        [Fact]
        public void Session_PlayerRaisesWarpNearTheEnd_NeverJumpsUpBeforeSlowing()
        {
            ladder = Btw;
            Watching();
            ut = EndUT - 5.0 - 130.0;
            warpIndex = 1;
            RewatchSession.Tick();
            int before = requests.Count;
            easeFrom = ladder[warpIndex];
            easeTo = 3;
            easeStart = realNow;
            warpIndex = 3;
            double at;
            int rate;
            RunUntilEnding(out at, out rate);
            Assert.Equal(0, rate);
            Assert.InRange(at, EndUT - 5.0 - 0.05, EndUT - 5.0 + 0.05);
            Assert.True(requests.Count > before);
            for (int k = before; k < requests.Count; k++)
                Assert.True(ladder[requests[k]] <= requestLives[k] * 1.01,
                    "request " + k + " asked rung " + requests[k] + " above the live rate " + requestLives[k]);
            Assert.DoesNotContain(logLines, l => l.Contains("overshot at rateIndex="));
        }

        // catches: an eased clamp that is not a planned one-rung step from a settled rate.
        [Fact]
        public void Decide_EasesOnlyAPlannedOneRungStepFromASettledRate()
        {
            // A settled 1000x one rung above the cap: eased.
            RewatchEndApproachInputs i = Inputs(EndUT - 5.0 - 840.0, 5);
            RewatchEndApproachResult r = RewatchEndApproach.Decide(i);
            Assert.Equal(RewatchEndApproachStep.CapWarp, r.Step);
            Assert.Equal(4, r.RateIndex);
            Assert.False(r.Instant);
            // The same step while the rate still eases (stock would restart from 1000x): instant.
            i.CurrentRate = 700f;
            r = RewatchEndApproach.Decide(i);
            Assert.Equal(4, r.RateIndex);
            Assert.True(r.Instant);
            // Several rungs at once (a raised warp): instant.
            r = RewatchEndApproach.Decide(Inputs(EndUT - 5.0 - 840.0, 7));
            Assert.Equal(RewatchEndApproachStep.CapWarp, r.Step);
            Assert.True(r.RateIndex < 6);
            Assert.True(r.Instant);
            // Inside the settle: instant even for one rung.
            r = RewatchEndApproach.Decide(Inputs(EndUT - 5.0 - 2.0, 1));
            Assert.Equal(0, r.RateIndex);
            Assert.True(r.Instant);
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
            Assert.DoesNotContain(logLines, l => l.Contains("End approach: warp held") || l.Contains("warp step-down begins"));
        }

        // catches: the hint's wording, its rounding, or a culture-dependent number.
        [Fact]
        public void OverlayHint_SaysWhyAndHowLong()
        {
            Assert.Equal(RewatchDecisions.OverlayHintText, RewatchDecisions.OverlayHint(false, 7.0));
            Assert.Equal(RewatchDecisions.OverlayHintText, RewatchDecisions.OverlayHint(true, double.NaN));
            Assert.Equal("warp held: mission ends in 8 s  |  Esc leave", RewatchDecisions.OverlayHint(true, 7.2));
            Assert.Equal("warp held: mission ends in 5 s  |  Esc leave", RewatchDecisions.OverlayHint(true, 5.0));
            Assert.Equal("warp held: mission ends in 0 s  |  Esc leave", RewatchDecisions.OverlayHint(true, -1.0));
        }

        // catches: the approach's warp change posting stock's rate message (the 2-argument SetRate),
        // a planned step set instantly (no ease), or an in-settle re-raise set eased.
        [Fact]
        public void Wiring_TheApproachSetsTheRateSilently()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string dir = System.IO.Path.Combine(root, "Source", "Parsek", "Controllers");
            string approach = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(System.IO.Path.Combine(dir, "RewatchSession.EndApproach.cs")));
            Assert.Contains("SetWarpRateSilent(result.RateIndex, result.Instant);", approach);
            Assert.DoesNotContain("SetWarpRate(result.RateIndex", approach);
            string jump = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(System.IO.Path.Combine(dir, "RewatchSession.Jump.cs")));
            int core = jump.IndexOf("private static void SetWarpRateSilentCore(int index, bool instant)", StringComparison.Ordinal);
            Assert.True(core > 0);
            Assert.True(jump.IndexOf("TimeWarp.SetRate(index, instant, false);", core, StringComparison.Ordinal) > core);
            // The jump's own steps are silent too (the 3-argument form).
            int jumpCore = jump.IndexOf("private static void SetWarpRateCore(int index, bool instant)", StringComparison.Ordinal);
            Assert.True(jumpCore > 0);
            Assert.True(jump.IndexOf("TimeWarp.SetRate(index, instant, false);", jumpCore, StringComparison.Ordinal) > jumpCore);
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
            string src = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(System.IO.Path.Combine(root, "Source", "Parsek", "Controllers", "FarWatchController.Gaps.cs")));
            int keep = src.IndexOf("FarWatchGapDecisions.KeepsDroneAtRewatchEnd(rewatch, RewatchSession.State == RewatchState.Ending)", StringComparison.Ordinal);
            int place = src.IndexOf("PlaceDroneOnEndOrbit(\"past-end\"", StringComparison.Ordinal);
            Assert.True(keep > 0 && place > keep, "keep=" + keep + " place=" + place);
            int otherwise = src.IndexOf("else", keep, StringComparison.Ordinal);
            Assert.True(otherwise > keep && otherwise < place);
        }

        // catches: the hold dropped from the two no-target returns of the follow tick.
        [Fact]
        public void Wiring_TheFollowTicksNoTargetReturnsHoldTheDrone()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(System.IO.Path.Combine(root, "Source", "Parsek", "Controllers", "FarWatchController.cs")));
            int lost = src.IndexOf("follow watch lost its watch-mode target", StringComparison.Ordinal);
            Assert.True(lost > 0);
            int hold = src.IndexOf("HoldRewatchDroneWithoutTarget(\"watch-target-lost\")", lost, StringComparison.Ordinal);
            int end = src.IndexOf("RequestEnd(FarWatchEndReason.WatchExit)", lost, StringComparison.Ordinal);
            Assert.True(hold > 0 && hold < end);
            int gone = src.IndexOf("watched ghost recording is gone; ending the watch", StringComparison.Ordinal);
            int hold2 = src.IndexOf("HoldRewatchDroneWithoutTarget(\"ghost-recording-gone\")", gone, StringComparison.Ordinal);
            int end2 = src.IndexOf("RequestEnd(FarWatchEndReason.GhostGone)", gone, StringComparison.Ordinal);
            Assert.True(gone > 0 && hold2 > 0 && hold2 < end2);
            string session = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(System.IO.Path.Combine(root, "Source", "Parsek", "Controllers", "RewatchSession.cs")));
            Assert.Contains("TickEndApproach();", session);
        }
    }
}
