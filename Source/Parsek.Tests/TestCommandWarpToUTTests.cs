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
    /// Pure coverage for <see cref="TestCommandWarpToUT"/>, the decision core of the
    /// REAL rails-warp seam verb (RF-12 / re-fly phase 4).
    ///
    /// <para>The cells are shaped around the four things the verb can get wrong in a
    /// way no log line would reveal: it can accept a target it should refuse; it can
    /// pick a rate that overshoots; it can call a warp complete while the game is still
    /// warped; and it can hang instead of timing out. Each has its own cell, and the
    /// warp-still-raised case has TWO (the success predicate refuses it, and the
    /// timeout predicate still fires) because "never leave the game warped" is the
    /// mirror-direction obligation the design took on.</para>
    /// </summary>
    public class TestCommandWarpToUTTests
    {
        // The stock Kerbin-era rails ladder, verbatim in shape (8 entries, 1x .. 100000x).
        private static readonly float[] StockRates =
            { 1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f };

        private const int TopIndex = 7;

        // ----- a rewatch countdown -----

        // catches: the seam raising the rate every frame while a rewatch counts at 1x, so the
        // count never ends and the step runs out its budget (lane MRW-16).
        [Theory]
        [InlineData(true, 0, true)]
        [InlineData(true, 4, false)]
        [InlineData(false, 0, false)]
        [InlineData(false, 4, false)]
        public void YieldsToRewatchCountdown_OnlyWhileTheRaiseIsBlockedAndTheClockIsAt1x(bool blocks, int index, bool yields)
        {
            Assert.Equal(yields, TestCommandWarpToUT.YieldsToRewatchCountdown(blocks, index));
        }

        // ----- ShouldWaitForGroundRest: a ship still settling on the ground -----

        private const WarpLadderMode Auto = WarpLadderMode.Auto;

        [Fact]
        public void GroundRest_ARoverStillSettlingAfterItsLoadWaitsAt1x()
        {
            // RLH-9 `2026-12-29_2124`: 0.3 s after the unpack, stockMode=LOW, rung 3 wanted.
            Assert.True(TestCommandWarpToUT.ShouldWaitForGroundRest(Auto, true, 0, 3, false, 0.0, 0.0));
            // One hop off the ground does not open the gate.
            Assert.True(TestCommandWarpToUT.ShouldWaitForGroundRest(Auto, true, 0, 3, false, 0.5, 3.0));
        }

        [Fact]
        public void GroundRest_EveryOtherWarpGoesOnAsBefore()
        {
            // At rest: stock is back on rails.
            Assert.False(TestCommandWarpToUT.ShouldWaitForGroundRest(Auto, false, 0, 4, false, 0.0, 2.0));
            // ladder=phys asked for physics warp.
            Assert.False(TestCommandWarpToUT.ShouldWaitForGroundRest(
                WarpLadderMode.Physics, true, 0, 3, false, 0.0, 0.0));
            // Already above 1x (a landing under physics warp): the ladder keeps its way down.
            Assert.False(TestCommandWarpToUT.ShouldWaitForGroundRest(Auto, true, 3, 3, false, 0.0, 0.0));
            // A 1x wait asks for no rung.
            Assert.False(TestCommandWarpToUT.ShouldWaitForGroundRest(Auto, true, 0, 0, false, 0.0, 0.0));
            // A kerbal on foot.
            Assert.False(TestCommandWarpToUT.ShouldWaitForGroundRest(Auto, true, 0, 3, true, 0.0, 0.0));
            // In the air: never on the ground in this warp, and a launch that left it.
            Assert.False(TestCommandWarpToUT.ShouldWaitForGroundRest(
                Auto, true, 0, 3, false, double.PositiveInfinity, 0.0));
            Assert.False(TestCommandWarpToUT.ShouldWaitForGroundRest(
                Auto, true, 0, 3, false, TestCommandWarpToUT.GroundContactGraceSeconds + 0.01, 0.0));
        }

        [Fact]
        public void GroundRest_TheWaitIsBounded()
        {
            double max = TestCommandWarpToUT.GroundRestMaxWaitSeconds;
            Assert.True(TestCommandWarpToUT.ShouldWaitForGroundRest(Auto, true, 0, 3, false, 0.0, max - 0.01));
            Assert.False(TestCommandWarpToUT.ShouldWaitForGroundRest(Auto, true, 0, 3, false, 0.0, max));
            Assert.True(max < DeferralBudget.BudgetSeconds("WarpToUT") / 10.0);
        }

        // ----- ResolveTargetUt: parse -----

        [Fact]
        public void ResolveTargetUt_ParsesAnInvariantCultureAbsoluteTarget()
        {
            double target = TestCommandWarpToUT.ResolveTargetUt("1234.5", out string error);
            Assert.Null(error);
            Assert.Equal(1234.5, target, 9);
        }

        [Fact]
        public void ResolveTargetUt_AbsentIsMissingTarget()
        {
            double target = TestCommandWarpToUT.ResolveTargetUt(null, out string error);
            Assert.Equal(TestCommandWarpToUT.MissingTargetReason, error);
            Assert.True(double.IsNaN(target));

            TestCommandWarpToUT.ResolveTargetUt("", out string emptyError);
            Assert.Equal(TestCommandWarpToUT.MissingTargetReason, emptyError);
        }

        [Fact]
        public void ResolveTargetUt_LocaleCommaIsRefusedNotSilentlyReinterpreted()
        {
            // The InvariantCulture rule the whole seam is built on: `600,0` is what a
            // ro-RO / de-DE author's copy-paste produces, and parsing it as 6000 would be
            // a silently WRONG warp target rather than a refusal.
            TestCommandWarpToUT.ResolveTargetUt("600,0", out string error);
            Assert.Equal(TestCommandWarpToUT.MissingTargetReason, error);
        }

        [Fact]
        public void ResolveTargetUt_IsInvariantUnderAHostileThreadCulture()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                // de-DE reads "." as a group separator. Pinning the culture PROVES the
                // parse is invariant rather than making a culture-dependent site pass.
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                double target = TestCommandWarpToUT.ResolveTargetUt("1234.5", out string error);
                Assert.Null(error);
                Assert.Equal(1234.5, target, 9);

                List<KeyValuePair<string, string>> payload =
                    TestCommandWarpToUT.BuildCompletePayload(200.5, 200.0, 100.0, 50.0);
                Assert.Equal("200.5", payload.Single(kv => kv.Key == "ut").Value);
                Assert.Equal("100", payload.Single(kv => kv.Key == "delta").Value);
                Assert.Equal("50", payload.Single(kv => kv.Key == "maxRate").Value);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Theory]
        [InlineData("NaN")]
        [InlineData("Infinity")]
        [InlineData("1e300")]
        public void ResolveTargetUt_NonFiniteOrAbsurdIsOutOfRange(string raw)
        {
            TestCommandWarpToUT.ResolveTargetUt(raw, out string error);
            Assert.Equal(TestCommandWarpToUT.TargetOutOfRangeReason, error);
        }

        // ----- The forward gate: a target in the past is a refusal -----

        [Fact]
        public void IsForwardWarp_RefusesAPastOrEqualTarget()
        {
            Assert.False(TestCommandWarpToUT.IsForwardWarp(500.0, 499.9));
            Assert.False(TestCommandWarpToUT.IsForwardWarp(500.0, 500.0));
            Assert.True(TestCommandWarpToUT.IsForwardWarp(500.0, 500.1));
        }

        // ----- ResolveMaxRate -----

        [Fact]
        public void ResolveMaxRate_AbsentIsUncapped()
        {
            double cap = TestCommandWarpToUT.ResolveMaxRate(null, out string error);
            Assert.Null(error);
            Assert.Equal(TestCommandWarpToUT.UncappedMaxRate, cap);
        }

        [Fact]
        public void ResolveMaxRate_ParsesAValidCap()
        {
            double cap = TestCommandWarpToUT.ResolveMaxRate("100", out string error);
            Assert.Null(error);
            Assert.Equal(100.0, cap, 9);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("0.5")]
        [InlineData("-10")]
        [InlineData("fast")]
        [InlineData("NaN")]
        public void ResolveMaxRate_FailsClosedOnAnythingBelowOneOrUnparseable(string raw)
        {
            // Fail-closed, not ignored: a mis-typed cap must never read as an uncapped
            // warp, which is the direction that would silently blow past a lane's intent.
            TestCommandWarpToUT.ResolveMaxRate(raw, out string error);
            Assert.Equal(TestCommandWarpToUT.MaxRateInvalidReason, error);
        }

        // ----- ResolveWarpMode / physics-mode decisions (ladder=phys) -----

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void ResolveWarpMode_AbsentIsAuto_TheVerbsOriginalBehaviour(string raw)
        {
            WarpLadderMode mode = TestCommandWarpToUT.ResolveWarpMode(raw, out string error);
            Assert.Null(error);
            Assert.Equal(WarpLadderMode.Auto, mode);
        }

        [Fact]
        public void ResolveWarpMode_PhysSelectsThePhysicsLadder()
        {
            WarpLadderMode mode = TestCommandWarpToUT.ResolveWarpMode("phys", out string error);
            Assert.Null(error);
            Assert.Equal(WarpLadderMode.Physics, mode);
        }

        [Theory]
        [InlineData("PHYS")]
        [InlineData("physics")]
        [InlineData("rails")]
        [InlineData("auto")]
        [InlineData(" phys")]
        public void ResolveWarpMode_FailsClosedOnAnyOtherToken(string raw)
        {
            // Fail-closed like maxRate: a mis-typed ladder must never run a rails warp on a
            // lane whose claim is physics warp.
            TestCommandWarpToUT.ResolveWarpMode(raw, out string error);
            Assert.Equal(TestCommandWarpToUT.WarpModeInvalidReason, error);
        }

        [Fact]
        public void EvaluateModeFeasibility_RefusesPhysicsOnlyWhenTheGameForbidsIt()
        {
            Assert.Equal(TestCommandWarpToUT.PhysicsWarpDisallowedReason,
                TestCommandWarpToUT.EvaluateModeFeasibility(WarpLadderMode.Physics, physicsWarpAllowed: false));
            Assert.Null(TestCommandWarpToUT.EvaluateModeFeasibility(WarpLadderMode.Physics, physicsWarpAllowed: true));
            // An Auto warp never asked for physics, so the gate cannot refuse it.
            Assert.Null(TestCommandWarpToUT.EvaluateModeFeasibility(WarpLadderMode.Auto, physicsWarpAllowed: false));
        }

        [Fact]
        public void ShouldAssertPhysicsMode_OnlyForAPhysicsRequestOffPhysicsAboveOneX()
        {
            // The one case that must re-assert: physics requested, stock on rails, rung > 0.
            Assert.True(TestCommandWarpToUT.ShouldAssertPhysicsMode(WarpLadderMode.Physics, false, 3));
            Assert.True(TestCommandWarpToUT.ShouldAssertPhysicsMode(WarpLadderMode.Physics, false, 1));
            // Already in physics warp: nothing to do.
            Assert.False(TestCommandWarpToUT.ShouldAssertPhysicsMode(WarpLadderMode.Physics, true, 3));
            // Rung 0: stock's own low-rung switch back to rails is harmless at 1x, and
            // re-asserting there would flip the mode every frame.
            Assert.False(TestCommandWarpToUT.ShouldAssertPhysicsMode(WarpLadderMode.Physics, false, 0));
            // An Auto warp never touches the mode.
            Assert.False(TestCommandWarpToUT.ShouldAssertPhysicsMode(WarpLadderMode.Auto, false, 3));
        }

        [Fact]
        public void SelectRateIndex_OnThePhysicsLadderTopsOutAtFourX()
        {
            // Stock physicsWarpRates: 1x 2x 3x 4x. 4x needs 4 * 2.5 = 10 game-seconds left;
            // the bottom rung 2x needs only 2 * 0.5 = 1.
            float[] physics = { 1f, 2f, 3f, 4f };
            Assert.Equal(3, TestCommandWarpToUT.SelectRateIndex(80.0, physics, 3, TestCommandWarpToUT.UncappedMaxRate));
            Assert.Equal(2, TestCommandWarpToUT.SelectRateIndex(9.0, physics, 3, TestCommandWarpToUT.UncappedMaxRate));
            Assert.Equal(1, TestCommandWarpToUT.SelectRateIndex(2.0, physics, 3, TestCommandWarpToUT.UncappedMaxRate));
            Assert.Equal(0, TestCommandWarpToUT.SelectRateIndex(0.9, physics, 3, TestCommandWarpToUT.UncappedMaxRate));
        }

        // ----- Feasibility -----

        [Fact]
        public void EvaluateFeasibility_OrdersControllerBeforeLock_AndPassesWhenBothAreFine()
        {
            Assert.Equal(TestCommandWarpToUT.WarpUnavailableReason,
                TestCommandWarpToUT.EvaluateFeasibility(warpControllerPresent: false, warpLocked: true));
            Assert.Equal(TestCommandWarpToUT.WarpLockedReason,
                TestCommandWarpToUT.EvaluateFeasibility(warpControllerPresent: true, warpLocked: true));
            Assert.Null(
                TestCommandWarpToUT.EvaluateFeasibility(warpControllerPresent: true, warpLocked: false));
        }

        // ----- The warp-locked holder list (log-only detail) -----

        private static readonly ulong TimeWarpBit = (ulong)ControlTypes.TIMEWARP;

        [Fact]
        public void FormatTimeWarpLockHolders_EmptyOrNullStack_ReadsNone()
        {
            Assert.Equal("none", TestCommandWarpToUT.FormatTimeWarpLockHolders(
                new Dictionary<string, ulong>(), TimeWarpBit));
            Assert.Equal("none", TestCommandWarpToUT.FormatTimeWarpLockHolders(null, TimeWarpBit));
        }

        [Fact]
        public void FormatTimeWarpLockHolders_OneHolder_ReadsItsId()
        {
            var stack = new Dictionary<string, ulong> { { "ParsekMergeDialog", (ulong)ControlTypes.All } };
            Assert.Equal("ParsekMergeDialog",
                TestCommandWarpToUT.FormatTimeWarpLockHolders(stack, TimeWarpBit));
        }

        [Fact]
        public void FormatTimeWarpLockHolders_SeveralHolders_AllListedCommaJoined()
        {
            var stack = new Dictionary<string, ulong>
            {
                { "zeta", TimeWarpBit },
                { "alpha", (ulong)ControlTypes.All },
                { "mid", TimeWarpBit | (ulong)ControlTypes.CAMERACONTROLS },
            };
            Assert.Equal("alpha,mid,zeta",
                TestCommandWarpToUT.FormatTimeWarpLockHolders(stack, TimeWarpBit));
        }

        [Fact]
        public void FormatTimeWarpLockHolders_MasksWithoutTheTimeWarpBit_AreExcluded()
        {
            // The Parsek window locks are CAMERACONTROLS: present on the stack, not holders.
            var stack = new Dictionary<string, ulong>
            {
                { "ParsekWindowLock", (ulong)ControlTypes.CAMERACONTROLS },
                { "zeroMask", 0UL },
                { "holder", TimeWarpBit },
                { "", TimeWarpBit },
            };
            Assert.Equal("holder", TestCommandWarpToUT.FormatTimeWarpLockHolders(stack, TimeWarpBit));

            stack.Remove("holder");
            Assert.Equal("none", TestCommandWarpToUT.FormatTimeWarpLockHolders(stack, TimeWarpBit));

            // A zero query mask matches nothing, rather than every entry.
            Assert.Equal("none", TestCommandWarpToUT.FormatTimeWarpLockHolders(
                new Dictionary<string, ulong> { { "x", ulong.MaxValue } }, 0UL));
        }

        [Fact]
        public void FormatTimeWarpLockHolders_OrderIsOrdinalAndIndependentOfInsertionAndCulture()
        {
            var forward = new List<KeyValuePair<string, ulong>>
            {
                new KeyValuePair<string, ulong>("I-lock", TimeWarpBit),
                new KeyValuePair<string, ulong>("b-lock", TimeWarpBit),
                new KeyValuePair<string, ulong>("i-lock", TimeWarpBit),
                new KeyValuePair<string, ulong>("B-lock", TimeWarpBit),
            };
            var reversed = Enumerable.Reverse(forward).ToList();

            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                // tr-TR folds dotted/dotless i differently and sorts case-insensitively
                // under a culture comparer; the ordinal sort must not move.
                Thread.CurrentThread.CurrentCulture = new CultureInfo("tr-TR");
                string a = TestCommandWarpToUT.FormatTimeWarpLockHolders(forward, TimeWarpBit);
                string b = TestCommandWarpToUT.FormatTimeWarpLockHolders(reversed, TimeWarpBit);
                Assert.Equal("B-lock,I-lock,b-lock,i-lock", a);
                Assert.Equal(a, b);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        // ----- The rate ladder -----

        [Fact]
        public void SelectRateIndex_PicksTheHighestRateThatStillRunsForTheMinimumWindow()
        {
            // 100000x needs 250000 s of remaining span; 10000x needs 25000 s.
            Assert.Equal(TopIndex,
                TestCommandWarpToUT.SelectRateIndex(300000.0, StockRates, TopIndex,
                    TestCommandWarpToUT.UncappedMaxRate));
            Assert.Equal(6,
                TestCommandWarpToUT.SelectRateIndex(30000.0, StockRates, TopIndex,
                    TestCommandWarpToUT.UncappedMaxRate));
            // 1000x needs 2500 s.
            Assert.Equal(5,
                TestCommandWarpToUT.SelectRateIndex(2500.0, StockRates, TopIndex,
                    TestCommandWarpToUT.UncappedMaxRate));

            // THE SPAN THAT ACTUALLY DISCRIMINATES THE FACTOR, added after the review
            // panel mutation-tested this cell and found the three spans above answer the
            // SAME index with or without the `* MinRealSecondsAtRate` - so the cell's own
            // name promised coverage only the ladder-walk cell supplied. 2499 s is one
            // second short of 1000x's window: with the factor the answer steps down to
            // 100x, without it 1000x still qualifies.
            Assert.Equal(4,
                TestCommandWarpToUT.SelectRateIndex(2499.0, StockRates, TopIndex,
                    TestCommandWarpToUT.UncappedMaxRate));
        }

        [Fact]
        public void SelectRateIndex_WalksDownTheLadderAsTheTargetNears_AndReachesOneX()
        {
            // This is the mirror-direction property in its purest form: the SAME selector
            // that raised the warp lowers it, purely as a function of the shrinking span.
            // From 100000x, each span is exactly `rate * HoldMinRealSeconds` for one rung (the
            // bottom rung's 2.5 is `5 * BottomRungMinRealSeconds`), so the walk steps down the
            // whole ladder one rung at a time and lands on 1x.
            int current = 0;
            int[] observed = new[] { 300000.0, 5000.0, 500.0, 50.0, 25.0, 5.0, 2.5, 2.4, 0.0 }
                .Select(rem => current = TestCommandWarpToUT.SelectRateIndex(
                    rem, StockRates, TopIndex, TestCommandWarpToUT.UncappedMaxRate, current))
                .ToArray();

            Assert.Equal(new[] { 7, 6, 5, 4, 3, 2, 1, 0, 0 }, observed);
            // Monotone non-increasing: no step of the approach ever speeds back up.
            for (int i = 1; i < observed.Length; i++)
                Assert.True(observed[i] <= observed[i - 1],
                    $"ladder rose at step {i}: {observed[i - 1]} -> {observed[i]}");
        }

        // ----- The bottom-rung tail and instant downshifts -----

        [Fact]
        public void BottomRungIndex_IsTheLowestRungAboveOneX_OnEitherLadder()
        {
            Assert.Equal(1, TestCommandWarpToUT.BottomRungIndex(StockRates));
            Assert.Equal(1, TestCommandWarpToUT.BottomRungIndex(new[] { 1f, 2f, 3f, 4f }));
            // A rung that is still 1x is not the bottom rung.
            Assert.Equal(2, TestCommandWarpToUT.BottomRungIndex(new[] { 1f, 1f, 5f, 10f }));
            Assert.Equal(-1, TestCommandWarpToUT.BottomRungIndex(new[] { 1f }));
            Assert.Equal(-1, TestCommandWarpToUT.BottomRungIndex(new float[0]));
            Assert.Equal(-1, TestCommandWarpToUT.BottomRungIndex(null));
        }

        [Fact]
        public void MinRealSecondsForRung_LowersOnlyTheBottomRung()
        {
            Assert.Equal(0.5, TestCommandWarpToUT.BottomRungMinRealSeconds);
            Assert.Equal(TestCommandWarpToUT.BottomRungMinRealSeconds,
                TestCommandWarpToUT.MinRealSecondsForRung(1, 1, 0));
            Assert.Equal(TestCommandWarpToUT.MinRealSecondsAtRate,
                TestCommandWarpToUT.MinRealSecondsForRung(2, 1, 0));
            Assert.Equal(TestCommandWarpToUT.MinRealSecondsAtRate,
                TestCommandWarpToUT.MinRealSecondsForRung(7, 1, 6));
            // The bottom rung's margin is the same from every rung.
            Assert.Equal(TestCommandWarpToUT.BottomRungMinRealSeconds,
                TestCommandWarpToUT.MinRealSecondsForRung(1, 1, 7));
            // Rung 0 and a ladder with no bottom rung never take the short floor.
            Assert.Equal(TestCommandWarpToUT.MinRealSecondsAtRate,
                TestCommandWarpToUT.MinRealSecondsForRung(0, 0, 0));
            Assert.Equal(TestCommandWarpToUT.MinRealSecondsAtRate,
                TestCommandWarpToUT.MinRealSecondsForRung(1, -1, 0));
        }

        [Fact]
        public void SelectRateIndex_RailsTail_BottomRungRunsToTwoPointFiveGameSeconds()
        {
            // Rails 5x now runs until 5 * 0.5 = 2.5 game-seconds remain (was 12.5), so the
            // 1x tail is 2.5 game-seconds. 10x is entered at 10 * 2.5 = 25.
            Assert.Equal(2, TestCommandWarpToUT.SelectRateIndex(25.0, StockRates, TopIndex, 0.0));
            Assert.Equal(1, TestCommandWarpToUT.SelectRateIndex(24.9, StockRates, TopIndex, 0.0));
            Assert.Equal(1, TestCommandWarpToUT.SelectRateIndex(12.4, StockRates, TopIndex, 0.0));
            Assert.Equal(1, TestCommandWarpToUT.SelectRateIndex(2.5, StockRates, TopIndex, 0.0));
            // A span under the bottom rung's threshold still runs at 1x.
            Assert.Equal(0, TestCommandWarpToUT.SelectRateIndex(2.49, StockRates, TopIndex, 0.0));
            // The same under the caps the lanes pass: 10x and 50x.
            Assert.Equal(1, TestCommandWarpToUT.SelectRateIndex(2.5, StockRates, TopIndex, 10.0));
            Assert.Equal(0, TestCommandWarpToUT.SelectRateIndex(2.49, StockRates, TopIndex, 50.0));
            // Higher rungs are entered at 2.5 s: 50x needs 125, not 25.
            Assert.Equal(2, TestCommandWarpToUT.SelectRateIndex(124.9, StockRates, TopIndex, 50.0));
            Assert.Equal(3, TestCommandWarpToUT.SelectRateIndex(125.0, StockRates, TopIndex, 50.0));
        }

        [Fact]
        public void MinRealSecondsForRung_HoldsShorterThanItEnters()
        {
            Assert.Equal(0.5, TestCommandWarpToUT.HoldMinRealSeconds);
            Assert.Equal(2.5, TestCommandWarpToUT.MinRealSecondsAtRate);
            // Staying on the rung, or stepping down to a lower one.
            Assert.Equal(0.5, TestCommandWarpToUT.MinRealSecondsForRung(4, 1, 4));
            Assert.Equal(0.5, TestCommandWarpToUT.MinRealSecondsForRung(3, 1, 4));
            // Climbing one rung or more.
            Assert.Equal(2.5, TestCommandWarpToUT.MinRealSecondsForRung(5, 1, 4));
            Assert.Equal(2.5, TestCommandWarpToUT.MinRealSecondsForRung(2, 1, 0));
        }

        [Theory]
        // On 100x: stays to 50 game-seconds, then 50x to 25, 10x to 5, 5x to 2.5, 1x.
        [InlineData(249.9, 4, 4)]
        [InlineData(50.0, 4, 4)]
        [InlineData(49.9, 4, 3)]
        [InlineData(25.0, 3, 3)]
        [InlineData(24.9, 3, 2)]
        [InlineData(5.0, 2, 2)]
        [InlineData(4.9, 2, 1)]
        [InlineData(2.4, 1, 0)]
        // The same spans before the warp climbed: the entry margin picks the lower rung.
        [InlineData(249.9, 0, 3)]
        [InlineData(50.0, 0, 2)]
        [InlineData(24.9, 0, 1)]
        // On 10x (stock clamped the warp and let go): 50x needs its 125 again.
        [InlineData(124.9, 2, 2)]
        [InlineData(125.0, 2, 3)]
        public void SelectRateIndex_StaysOnARungLongerThanItWouldEnterIt(
            double remaining, int currentIndex, int expected)
        {
            Assert.Equal(expected, TestCommandWarpToUT.SelectRateIndex(
                remaining, StockRates, TopIndex, 0.0, currentIndex));
        }

        [Fact]
        public void SelectRateIndex_WholeWarp_NeverReachesTheTargetAboveOneX_AndKeepsThePeak()
        {
            // Drives the whole ladder the way the applier does (select, then one frame at the
            // selected rate) for every stock ladder, for spans around each rung's entry point and
            // for frames of one fixed step, two (the default frame cap) and six (0.12 s, twice
            // the longest advance ever read in an archived flight log).
            float[] physics = { 1f, 2f, 3f, 4f };
            foreach (float[] ladder in new[] { StockRates, physics })
            foreach (double frame in new[] { 0.02, 0.04, 0.12 })
            foreach (float entry in ladder)
            foreach (double factor in new[] { 0.6, 1.0, 2.49, 2.5, 2.7, 9.0 })
            {
                double span = entry * factor;
                int top = ladder.Length - 1;
                int first = TestCommandWarpToUT.SelectRateIndex(span, ladder, top, 0.0);
                int index = 0, peak = 0;
                double remaining = span, atOneX = 0.0;
                string where = "rate=" + entry.ToString(CultureInfo.InvariantCulture)
                    + " span=" + span.ToString(CultureInfo.InvariantCulture)
                    + " frame=" + frame.ToString(CultureInfo.InvariantCulture);
                while (!TestCommandWarpToUT.HasReached(-remaining, 0.0, TestCommandWarpToUT.UtToleranceSeconds))
                {
                    int next = TestCommandWarpToUT.SelectRateIndex(remaining, ladder, top, 0.0, index);
                    Assert.True(peak == 0 || next <= index, where + ": the warp rose again on approach");
                    index = next;
                    peak = Math.Max(peak, index);
                    remaining -= ladder[index] * frame;
                    if (index == 0) atOneX += frame;
                    Assert.True(index == 0 || remaining > TestCommandWarpToUT.UtToleranceSeconds,
                        where + ": reached the target at rung " + index.ToString(CultureInfo.InvariantCulture));
                }
                // The warp never lands past the target by more than one 1x frame.
                Assert.True(remaining > TestCommandWarpToUT.UtToleranceSeconds - frame - 1e-6, where);
                // The peak is the rung the entry margin picks: the hold margin raises nothing.
                Assert.Equal(first, peak);
                if (peak > 0) Assert.True(atOneX > 0.0, where + ": no 1x approach");
            }
        }

        [Fact]
        public void SelectRateIndex_TheApplierPassesTheRungStockIsOn()
        {
            // Without the live index every step down falls back to the entry margin, silently.
            string addon = FarWatchSource.Strip(
                FarWatchSource.Read("TestCommands", "ParsekTestCommandAddon.WarpToUT.cs"));
            int call = addon.IndexOf("TestCommandWarpToUT.SelectRateIndex(", StringComparison.Ordinal);
            Assert.True(call >= 0);
            string args = addon.Substring(call, addon.IndexOf(';', call) - call);
            Assert.EndsWith("SafeCurrentWarpRateIndex())", args);
        }

        [Fact]
        public void SelectRateIndex_PhysicsTail_BottomRungRunsToOneGameSecond()
        {
            float[] physics = { 1f, 2f, 3f, 4f };
            // 2x runs until 2 * 0.5 = 1.0 game-second remains (was 5.0); 3x keeps 7.5.
            Assert.Equal(2, TestCommandWarpToUT.SelectRateIndex(7.5, physics, 3, 0.0));
            Assert.Equal(1, TestCommandWarpToUT.SelectRateIndex(7.49, physics, 3, 0.0));
            Assert.Equal(1, TestCommandWarpToUT.SelectRateIndex(4.9, physics, 3, 0.0));
            Assert.Equal(1, TestCommandWarpToUT.SelectRateIndex(1.0, physics, 3, 0.0));
            Assert.Equal(0, TestCommandWarpToUT.SelectRateIndex(0.99, physics, 3, 0.0));
            // The `maxRate=2 ladder=phys` lanes: the cap leaves only the bottom rung.
            Assert.Equal(1, TestCommandWarpToUT.SelectRateIndex(1.0, physics, 3, 2.0));
            Assert.Equal(0, TestCommandWarpToUT.SelectRateIndex(0.99, physics, 3, 2.0));
        }

        [Fact]
        public void SelectRateIndex_MaxRateOne_NeverLeavesOneX_AtAnySpanOnEitherLadder()
        {
            // The spawn-crossing 1x waits: the bottom-rung floor must not let them warp, so
            // the one request they make is SetRate(0, instant: true), as before the change.
            float[] physics = { 1f, 2f, 3f, 4f };
            foreach (double rem in new[] { 1e9, 1000.0, 25.0, 12.5, 2.5, 1.0, 0.5, 0.25, 0.0 })
            {
                int railsIndex = TestCommandWarpToUT.SelectRateIndex(rem, StockRates, TopIndex, 1.0);
                int physIndex = TestCommandWarpToUT.SelectRateIndex(rem, physics, 3, 1.0);
                Assert.Equal(0, railsIndex);
                Assert.Equal(0, physIndex);
                Assert.True(TestCommandWarpToUT.ShouldSetRateInstantly(railsIndex, 0));
                Assert.True(TestCommandWarpToUT.ShouldSetRateInstantly(physIndex, 0));
            }
        }

        [Fact]
        public void ShouldSetRateInstantly_DownshiftsAreInstant_UpshiftsEase()
        {
            // A mid-ladder downshift (10x -> 5x) is instant: the eased ramp is what made
            // CN-3's 5x stretch read 9.9x.
            Assert.True(TestCommandWarpToUT.ShouldSetRateInstantly(1, 2));
            Assert.True(TestCommandWarpToUT.ShouldSetRateInstantly(3, 7));
            // 1x is always instant, from any rung or none.
            Assert.True(TestCommandWarpToUT.ShouldSetRateInstantly(0, 3));
            Assert.True(TestCommandWarpToUT.ShouldSetRateInstantly(0, 0));
            // Upshifts and a re-request of the same rung keep stock's ramp.
            Assert.False(TestCommandWarpToUT.ShouldSetRateInstantly(2, 1));
            Assert.False(TestCommandWarpToUT.ShouldSetRateInstantly(1, 0));
            Assert.False(TestCommandWarpToUT.ShouldSetRateInstantly(2, 2));
        }

        [Fact]
        public void BottomRungThreshold_LeavesTheArrivalLatchOutOfReachOfOneFrameAtThatRung()
        {
            // Pessimistic frame: 3x the stock PHYSICS_FRAME_DT_LIMIT default (0.04 s) that
            // Unity applies as Time.maximumDeltaTime (0.03 s on the harness instance).
            const double worstFrameSeconds = 0.12;
            float[] physics = { 1f, 2f, 3f, 4f };
            foreach (float[] ladder in new[] { StockRates, physics })
            {
                int bottom = TestCommandWarpToUT.BottomRungIndex(ladder);
                double rate = ladder[bottom];
                double threshold = rate * TestCommandWarpToUT.BottomRungMinRealSeconds;
                double target = 1000.0;

                // The last frame that may select the bottom rung sits exactly on the threshold.
                double ut = target - threshold;
                Assert.Equal(bottom, TestCommandWarpToUT.SelectRateIndex(
                    target - ut, ladder, ladder.Length - 1, 0.0));
                Assert.False(TestCommandWarpToUT.HasReached(ut, target, TestCommandWarpToUT.UtToleranceSeconds));

                // One worst-case frame at that rung leaves the clock short of the latch, so
                // the next step is the instant drop to 1x rather than an arrival at rate.
                ut += rate * worstFrameSeconds;
                Assert.False(TestCommandWarpToUT.HasReached(ut, target, TestCommandWarpToUT.UtToleranceSeconds));
                Assert.Equal(0, TestCommandWarpToUT.SelectRateIndex(
                    target - ut, ladder, ladder.Length - 1, 0.0));

                // The boundary: the frame that would carry the clock into the latch while
                // still at that rung is (threshold - tolerance) / rate long (0.45 s at 5x,
                // 0.375 s at 2x), at least three times any stock frame cap.
                double frameIntoLatch = (threshold - TestCommandWarpToUT.UtToleranceSeconds) / rate;
                Assert.True(frameIntoLatch > worstFrameSeconds * 3.0,
                    "rate=" + rate.ToString(CultureInfo.InvariantCulture)
                    + " frameIntoLatch=" + frameIntoLatch.ToString(CultureInfo.InvariantCulture));
                Assert.True(TestCommandWarpToUT.HasReached(
                    target - threshold + rate * frameIntoLatch, target,
                    TestCommandWarpToUT.UtToleranceSeconds + 1e-9));
            }
        }

        [Fact]
        public void SelectRateIndex_HonoursTheAltitudeCeilingAndTheMaxRateCap()
        {
            // A ceiling of 2 (stock's answer below a body's rails altitude limits) pins the
            // selection at 10x no matter how much span remains.
            Assert.Equal(2,
                TestCommandWarpToUT.SelectRateIndex(1e9, StockRates, 2,
                    TestCommandWarpToUT.UncappedMaxRate));
            // A ceiling of 0 is a hard 1x - the atmospheric-descent case the RF-12W lane
            // is built around, where the warp degrades into a real-time wait.
            Assert.Equal(0,
                TestCommandWarpToUT.SelectRateIndex(1e9, StockRates, 0,
                    TestCommandWarpToUT.UncappedMaxRate));
            // The caller's cap bites independently of the ceiling.
            Assert.Equal(3, TestCommandWarpToUT.SelectRateIndex(1e9, StockRates, TopIndex, 50.0));
            Assert.Equal(0, TestCommandWarpToUT.SelectRateIndex(1e9, StockRates, TopIndex, 1.0));
        }

        [Fact]
        public void SelectRateIndex_WorksOnThePhysicsLadderToo_WhoseRungsAreNotTheRailsOnes()
        {
            // MEASURED on RF-12W's reading run 2: inside the atmosphere the log read
            // `rateIndex=3 rate=4`, because stock was in PHYSICS warp
            // (TimeWarp.Modes.LOW) whose separate physicsWarpRates array shares the index
            // space with the rails one and has completely different values - rails index 3
            // is 50x, physics index 3 is 4x. The selector must be a pure function of the
            // rungs it is HANDED, never of a rails array it looks up itself, or a lane
            // inside an atmosphere is sized against rates it will never get.
            float[] physics = { 1f, 2f, 3f, 4f };
            int physTop = physics.Length - 1;

            // 4x needs 10 s of span; 3x needs 7.5; 2x (the bottom rung) needs 1.
            Assert.Equal(3, TestCommandWarpToUT.SelectRateIndex(
                1000.0, physics, physTop, TestCommandWarpToUT.UncappedMaxRate));
            Assert.Equal(3, TestCommandWarpToUT.SelectRateIndex(
                10.0, physics, physTop, TestCommandWarpToUT.UncappedMaxRate));
            Assert.Equal(2, TestCommandWarpToUT.SelectRateIndex(
                9.9, physics, physTop, TestCommandWarpToUT.UncappedMaxRate));
            Assert.Equal(1, TestCommandWarpToUT.SelectRateIndex(
                7.4, physics, physTop, TestCommandWarpToUT.UncappedMaxRate));
            Assert.Equal(1, TestCommandWarpToUT.SelectRateIndex(
                1.0, physics, physTop, TestCommandWarpToUT.UncappedMaxRate));
            Assert.Equal(0, TestCommandWarpToUT.SelectRateIndex(
                0.99, physics, physTop, TestCommandWarpToUT.UncappedMaxRate));

            // The SAME span picks a DIFFERENT rung on the two ladders, which is exactly
            // why the ladder is a parameter rather than a lookup: 30 s of remaining span
            // takes rails rung 2 (10x, needing 25 s) and physics rung 3 (4x, needing 10 s).
            // Reading the rails array while stock is in physics warp would therefore both
            // over-rate the rung and step down at the wrong distance.
            float[] rails = { 1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f };
            Assert.Equal(2, TestCommandWarpToUT.SelectRateIndex(
                30.0, rails, rails.Length - 1, TestCommandWarpToUT.UncappedMaxRate));
            Assert.Equal(3, TestCommandWarpToUT.SelectRateIndex(
                30.0, physics, physTop, TestCommandWarpToUT.UncappedMaxRate));
        }

        [Fact]
        public void SelectRateIndex_ClampsAnOutOfRangeCeilingRatherThanIndexingPastTheLadder()
        {
            // The UPPER clamp is the one that matters: without it a stale ceiling indexes
            // past the array and throws. Removing the clause reds exactly here.
            Assert.Equal(TopIndex,
                TestCommandWarpToUT.SelectRateIndex(1e9, StockRates, 99,
                    TestCommandWarpToUT.UncappedMaxRate));
            // A NEGATIVE ceiling answers 1x, and this cell claims nothing about HOW. The
            // review panel mutation-tested the lower clamp that used to sit beside the
            // upper one and found it dead - the descending loop runs zero times either
            // way - so the clause is gone and this assertion pins the OUTPUT, which is the
            // only thing that was ever observable.
            Assert.Equal(0,
                TestCommandWarpToUT.SelectRateIndex(1e9, StockRates, -5,
                    TestCommandWarpToUT.UncappedMaxRate));
        }

        [Fact]
        public void SelectRateIndex_MissingOrEmptyLadderAndNonPositiveSpanAreOneX()
        {
            Assert.Equal(0, TestCommandWarpToUT.SelectRateIndex(1e9, null, TopIndex, 0.0));
            Assert.Equal(0, TestCommandWarpToUT.SelectRateIndex(1e9, new float[0], TopIndex, 0.0));
            Assert.Equal(0, TestCommandWarpToUT.SelectRateIndex(0.0, StockRates, TopIndex, 0.0));
            Assert.Equal(0, TestCommandWarpToUT.SelectRateIndex(-50.0, StockRates, TopIndex, 0.0));
            Assert.Equal(0, TestCommandWarpToUT.SelectRateIndex(double.NaN, StockRates, TopIndex, 0.0));
        }

        // ----- HasReached -----

        [Fact]
        public void HasReached_IsOneSidedSoAnOvershootStaysLatched()
        {
            double target = 1000.0;
            double tol = TestCommandWarpToUT.UtToleranceSeconds;
            Assert.False(TestCommandWarpToUT.HasReached(999.0, target, tol));
            Assert.True(TestCommandWarpToUT.HasReached(target - tol, target, tol));
            Assert.True(TestCommandWarpToUT.HasReached(target, target, tol));
            // The whole reason the latch is one-sided: warp keeps the clock running well
            // past the target while the rate winds down.
            Assert.True(TestCommandWarpToUT.HasReached(target + 500.0, target, tol));
        }

        // ----- The completion predicate -----

        [Fact]
        public void DecideWarpCompletion_CompletesOnlyWhenReached_Unwarped_AndSettled()
        {
            Assert.Equal(WarpCompletionDecision.CompleteOk,
                TestCommandWarpToUT.DecideWarpCompletion(
                    elapsedSeconds: 10.0, currentUT: 1000.0, targetUT: 1000.0,
                    toleranceSeconds: TestCommandWarpToUT.UtToleranceSeconds,
                    currentRateIndex: 0, settleFramesRemaining: 0, budgetSeconds: 300.0));
        }

        [Fact]
        public void DecideWarpCompletion_StillWaitingWhileTheGameIsStillWarped()
        {
            // THE CELL THAT MATTERS MOST. The clock has landed and the settle has drained,
            // but warp is still at index 3. Completing here would hand a WARPED game to the
            // next step (an in-game batch, an ExitToSpaceCenter), which is exactly what the
            // "never leave the game warped" obligation forbids. Mutating `currentRateIndex
            // <= 0` out of the success condition reds here and nowhere else.
            Assert.Equal(WarpCompletionDecision.StillWaiting,
                TestCommandWarpToUT.DecideWarpCompletion(
                    elapsedSeconds: 10.0, currentUT: 1200.0, targetUT: 1000.0,
                    toleranceSeconds: TestCommandWarpToUT.UtToleranceSeconds,
                    currentRateIndex: 3, settleFramesRemaining: 0, budgetSeconds: 300.0));
        }

        [Fact]
        public void DecideWarpCompletion_StillWaitingWhileTheSettleWindowHasNotDrained()
        {
            Assert.Equal(WarpCompletionDecision.StillWaiting,
                TestCommandWarpToUT.DecideWarpCompletion(
                    elapsedSeconds: 10.0, currentUT: 1000.0, targetUT: 1000.0,
                    toleranceSeconds: TestCommandWarpToUT.UtToleranceSeconds,
                    currentRateIndex: 0, settleFramesRemaining: 2, budgetSeconds: 300.0));
        }

        [Fact]
        public void DecideWarpCompletion_StillWaitingWhileTheClockHasNotArrived()
        {
            Assert.Equal(WarpCompletionDecision.StillWaiting,
                TestCommandWarpToUT.DecideWarpCompletion(
                    elapsedSeconds: 10.0, currentUT: 400.0, targetUT: 1000.0,
                    toleranceSeconds: TestCommandWarpToUT.UtToleranceSeconds,
                    currentRateIndex: 0, settleFramesRemaining: 0, budgetSeconds: 300.0));
        }

        // ----- The timeout -----

        [Fact]
        public void DecideWarpCompletion_TimesOutWhenTheBudgetExpiresShortOfTheTarget()
        {
            // The clamped-to-1x case: a span stock will not let the ladder cover inside the
            // budget must produce a bounded ERROR, never an unbounded hold on the FIFO head.
            Assert.Equal(WarpCompletionDecision.WarpTimeout,
                TestCommandWarpToUT.DecideWarpCompletion(
                    elapsedSeconds: 300.0, currentUT: 400.0, targetUT: 1000.0,
                    toleranceSeconds: TestCommandWarpToUT.UtToleranceSeconds,
                    currentRateIndex: 0, settleFramesRemaining: 0, budgetSeconds: 300.0));
        }

        [Fact]
        public void DecideWarpCompletion_TimesOutEvenWhenTheClockArrivedButWarpNeverCameDown()
        {
            // The stuck-warp shape: the target is reached but the rate never returns to 0.
            // The verb must NOT hold forever - it must produce the ERROR whose applier path
            // forces rate 0 before the terminal.
            Assert.Equal(WarpCompletionDecision.WarpTimeout,
                TestCommandWarpToUT.DecideWarpCompletion(
                    elapsedSeconds: 301.0, currentUT: 5000.0, targetUT: 1000.0,
                    toleranceSeconds: TestCommandWarpToUT.UtToleranceSeconds,
                    currentRateIndex: 5, settleFramesRemaining: 0, budgetSeconds: 300.0));
        }

        [Fact]
        public void DecideWarpCompletion_SuccessWinsOverAnExactlyExpiredBudget()
        {
            // Ordering matters: a warp that landed and un-warped on the very frame the
            // budget expired is a SUCCESS, not a timeout.
            Assert.Equal(WarpCompletionDecision.CompleteOk,
                TestCommandWarpToUT.DecideWarpCompletion(
                    elapsedSeconds: 300.0, currentUT: 1000.0, targetUT: 1000.0,
                    toleranceSeconds: TestCommandWarpToUT.UtToleranceSeconds,
                    currentRateIndex: 0, settleFramesRemaining: 0, budgetSeconds: 300.0));
        }

        // ----- Payload -----

        [Fact]
        public void BuildCompletePayload_CarriesReachedTargetDeltaAndMaxRate()
        {
            List<KeyValuePair<string, string>> payload =
                TestCommandWarpToUT.BuildCompletePayload(
                    reachedUT: 1000.25, targetUT: 1000.0, startUT: 400.0, maxObservedRate: 1000.0);

            Assert.Equal(new[] { "ut", "target", "delta", "maxRate" },
                payload.Select(kv => kv.Key).ToArray());
            Assert.Equal("1000.25", payload[0].Value);
            Assert.Equal("1000", payload[1].Value);
            Assert.Equal("600", payload[2].Value);
            Assert.Equal("1000", payload[3].Value);
        }

        [Fact]
        public void BuildCompletePayload_MaxRateOfOneIsHowAReaderTellsARealTimeWaitApart()
        {
            // A fully-clamped warp still completes; `maxRate=1` is the only signal in the
            // terminal that the span was waited out rather than warped through.
            List<KeyValuePair<string, string>> payload =
                TestCommandWarpToUT.BuildCompletePayload(300.0, 300.0, 100.0, 1.0);
            Assert.Equal("1", payload.Single(kv => kv.Key == "maxRate").Value);
        }

        // ----- Scenes: the Space Center and the Tracking Station run the rails ladder only -----

        [Fact]
        public void EvaluateSceneFeasibility_NeverRefusesInFlight()
        {
            Assert.Null(TestCommandWarpToUT.EvaluateSceneFeasibility(WarpLadderMode.Auto, inFlight: true));
            Assert.Null(TestCommandWarpToUT.EvaluateSceneFeasibility(WarpLadderMode.Physics, inFlight: true));
        }

        [Fact]
        public void EvaluateSceneFeasibility_RefusesPhysicsOutsideFlight_AndAdmitsTheRailsWait()
        {
            Assert.Equal(TestCommandWarpToUT.PhysicsWarpNotInFlightReason,
                TestCommandWarpToUT.EvaluateSceneFeasibility(WarpLadderMode.Physics, inFlight: false));
            // The 1x wait a spec drives at the Space Center: no ladder arg, maxRate=1.
            Assert.Null(TestCommandWarpToUT.EvaluateSceneFeasibility(WarpLadderMode.Auto, inFlight: false));
        }

        [Fact]
        public void SelectRateIndex_WithACapOfOneIsAlwaysOneX_TheSceneAgnosticWait()
        {
            // maxRate=1 is what makes the verb a deterministic 1x wait in every scene: the
            // full rails ladder (the non-flight ceiling) still selects rung 0 for any span.
            foreach (double remaining in new[] { 0.5, 3.0, 30.0, 3000.0 })
                Assert.Equal(0, TestCommandWarpToUT.SelectRateIndex(remaining, StockRates, TopIndex, 1.0));
        }

        // ----- The 1x wait (maxRate=1) goes past any TIMEWARP lock -----

        [Fact]
        public void EvaluateFeasibility_OneXWait_ProceedsThroughATimeWarpLock()
        {
            // RF-7T `2026-10-07_2159`: stock's new-game tutorial lock `intro_TS` holds
            // TIMEWARP in the Tracking Station until a player dismisses the popup.
            Assert.Null(TestCommandWarpToUT.EvaluateFeasibility(true, true, 1.0));
            Assert.Null(TestCommandWarpToUT.EvaluateFeasibility(true, false, 1.0));
        }

        [Theory]
        [InlineData(2.0)]
        [InlineData(1.5)]
        [InlineData(50.0)]
        [InlineData(0.0)] // uncapped
        public void EvaluateFeasibility_AnyOtherCap_StillRefusesALock(double cap)
        {
            Assert.Equal(TestCommandWarpToUT.WarpLockedReason,
                TestCommandWarpToUT.EvaluateFeasibility(true, true, cap));
            Assert.Null(TestCommandWarpToUT.EvaluateFeasibility(true, false, cap));
            // Byte-identical to the two-argument gate for every non-1x cap.
            foreach (bool present in new[] { true, false })
                foreach (bool locked in new[] { true, false })
                    Assert.Equal(TestCommandWarpToUT.EvaluateFeasibility(present, locked),
                        TestCommandWarpToUT.EvaluateFeasibility(present, locked, cap));
        }

        [Fact]
        public void EvaluateFeasibility_OneXWait_StillNeedsAWarpController()
        {
            Assert.Equal(TestCommandWarpToUT.WarpUnavailableReason,
                TestCommandWarpToUT.EvaluateFeasibility(false, true, 1.0));
        }

        [Theory]
        [InlineData("1", true)]
        [InlineData("1.0", true)]
        [InlineData("1.5", false)]
        [InlineData("2", false)]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("0.5", false)] // invalid cap: refused later, never a 1x wait
        [InlineData("1,0", false)]
        public void IsOneXWaitArg_IsExactlyACapOfOne(string arg, bool expected)
        {
            Assert.Equal(expected, TestCommandWarpToUT.IsOneXWaitArg(arg));
        }

        [Fact]
        public void SelectRateIndex_OneXWait_NeverLeavesRungZero_EvenOnALadderWithAOneXRungAbove()
        {
            // The lock-free admission rests on this: a cap of 1 requests rung 0 whatever the
            // ladder holds above it.
            float[] oddLadder = { 1f, 1f, 5f };
            Assert.Equal(0, TestCommandWarpToUT.SelectRateIndex(1000.0, oddLadder, 2, 1.0));
            Assert.Equal(0, TestCommandWarpToUT.SelectRateIndex(1e6, StockRates, TopIndex, 1.0));
        }

        // ----- The post-load physics hold is a defer, a genuine lock is not -----

        [Fact]
        public void IsTransientPhysicsHoldOnly_TrueOnlyForTheSoleStockPhysicsHold()
        {
            Assert.True(TestCommandWarpToUT.IsTransientPhysicsHoldOnly(true, "physicsHold"));
            Assert.Equal("physicsHold", TestCommandWarpToUT.StockPhysicsHoldLockId);
        }

        [Theory]
        [InlineData(false, "physicsHold")]            // not locked at all: nothing to wait for
        [InlineData(true, "none")]                    // a bare lockMask write: a genuine lock
        [InlineData(true, null)]
        [InlineData(true, "")]
        [InlineData(true, "PopupDialogLock")]         // a modal dialog
        [InlineData(true, "PopupDialogLock,physicsHold")] // the hold plus a genuine lock
        [InlineData(true, "physicsHold2")]            // a lookalike id is not the stock hold
        [InlineData(true, "PhysicsHold")]             // ordinal, not case-insensitive
        public void IsTransientPhysicsHoldOnly_FalseForAnyGenuineLock(bool locked, string holders)
        {
            Assert.False(TestCommandWarpToUT.IsTransientPhysicsHoldOnly(locked, holders));
        }

        [Fact]
        public void IsTransientPhysicsHoldOnly_ReadsTheFormattedHoldersEndToEnd()
        {
            const ulong timeWarp = 1UL << 20;
            var holdOnly = new List<KeyValuePair<string, ulong>>
            {
                new KeyValuePair<string, ulong>("physicsHold", ~0UL),
                new KeyValuePair<string, ulong>("CameraLock", 1UL << 3), // no TIMEWARP bit
            };
            Assert.True(TestCommandWarpToUT.IsTransientPhysicsHoldOnly(
                true, TestCommandWarpToUT.FormatTimeWarpLockHolders(holdOnly, timeWarp)));

            holdOnly.Add(new KeyValuePair<string, ulong>("ModalDialog", timeWarp));
            Assert.False(TestCommandWarpToUT.IsTransientPhysicsHoldOnly(
                true, TestCommandWarpToUT.FormatTimeWarpLockHolders(holdOnly, timeWarp)));
        }

        [Fact]
        public void ShouldDeferForPhysicsHold_DefersUntilTheBound_ThenLetsTheGateRefuse()
        {
            Assert.True(TestCommandWarpToUT.ShouldDeferForPhysicsHold(true, 0.0));
            Assert.True(TestCommandWarpToUT.ShouldDeferForPhysicsHold(true, 1.2));
            Assert.True(TestCommandWarpToUT.ShouldDeferForPhysicsHold(
                true, TestCommandWarpToUT.PhysicsHoldDeferMaxSeconds - 0.001));
            // At the bound the verb executes and its feasibility gate answers warp-locked.
            Assert.False(TestCommandWarpToUT.ShouldDeferForPhysicsHold(
                true, TestCommandWarpToUT.PhysicsHoldDeferMaxSeconds));
            Assert.False(TestCommandWarpToUT.ShouldDeferForPhysicsHold(true, 1e6));
            Assert.False(TestCommandWarpToUT.ShouldDeferForPhysicsHold(true, double.NaN));
            Assert.False(TestCommandWarpToUT.ShouldDeferForPhysicsHold(false, 0.0));
        }

        [Fact]
        public void PhysicsHoldDeferBound_FitsInsideTheVerbsDeferralBudget()
        {
            // The defer is bounded by its own cap, never by a TIMEOUT: the cap must sit well
            // inside the per-verb budget so a stuck hold still ends in the typed refusal.
            Assert.True(TestCommandWarpToUT.PhysicsHoldDeferMaxSeconds
                        < DeferralBudget.BudgetSeconds("WarpToUT"));
            Assert.True(TestCommandWarpToUT.PhysicsHoldDeferMaxSeconds >= 5.0,
                "the measured hold lasts 1.0-1.2 s after OnFlightReady; the bound needs margin");
        }

        // ----- detach=true: the non-blocking warp -----

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void ResolveDetach_AbsentIsTheBlockingForm(string raw)
        {
            Assert.False(TestCommandWarpToUT.ResolveDetach(raw, out string error));
            Assert.Null(error);
        }

        [Fact]
        public void ResolveDetach_TrueDetaches()
        {
            Assert.True(TestCommandWarpToUT.ResolveDetach("true", out string error));
            Assert.Null(error);
            Assert.Equal("detach", TestCommandWarpToUT.DetachKey);
            ParsedCommand cmd = TestCommandParser.ParseLine("id=1 cmd=WarpToUT ut=900 detach=true", 1);
            Assert.True(cmd.ParseOk);
            Assert.Equal("true", cmd.Args["detach"]);
        }

        [Theory]
        [InlineData("True")]   // a TOML bool reaches the wire as str(True)
        [InlineData("TRUE")]
        [InlineData("false")]
        [InlineData("1")]
        [InlineData("yes")]
        public void ResolveDetach_FailsClosedOnAnyOtherValue(string raw)
        {
            Assert.False(TestCommandWarpToUT.ResolveDetach(raw, out string error));
            Assert.Equal(TestCommandWarpToUT.DetachInvalidReason, error);
            Assert.Equal("warp-detach-invalid", error);
        }

        [Fact]
        public void DecideDetachedWarp_ContinuesUntilTheClockArrives()
        {
            Assert.Equal(DetachedWarpDecision.Continue, TestCommandWarpToUT.DecideDetachedWarp(
                100.0, 4000.0, TestCommandWarpToUT.UtToleranceSeconds, 5.0, 540.0));
            Assert.Equal(DetachedWarpDecision.Continue, TestCommandWarpToUT.DecideDetachedWarp(
                3999.7, 4000.0, TestCommandWarpToUT.UtToleranceSeconds, 5.0, 540.0));
        }

        [Fact]
        public void DecideDetachedWarp_ArrivesInsideTheToleranceAndStaysArrivedOnAnOvershoot()
        {
            Assert.Equal(DetachedWarpDecision.Arrived, TestCommandWarpToUT.DecideDetachedWarp(
                3999.8, 4000.0, TestCommandWarpToUT.UtToleranceSeconds, 5.0, 540.0));
            Assert.Equal(DetachedWarpDecision.Arrived, TestCommandWarpToUT.DecideDetachedWarp(
                4012.0, 4000.0, TestCommandWarpToUT.UtToleranceSeconds, 5.0, 540.0));
        }

        [Fact]
        public void DecideDetachedWarp_TimesOutOnTheBudget_ButArrivalWins()
        {
            Assert.Equal(DetachedWarpDecision.Timeout, TestCommandWarpToUT.DecideDetachedWarp(
                1000.0, 4000.0, TestCommandWarpToUT.UtToleranceSeconds, 540.0, 540.0));
            Assert.Equal(DetachedWarpDecision.Arrived, TestCommandWarpToUT.DecideDetachedWarp(
                4000.0, 4000.0, TestCommandWarpToUT.UtToleranceSeconds, 600.0, 540.0));
        }

        [Theory]
        [InlineData("TimeJump", true)]
        [InlineData("StartLoopPlayback", true)]
        [InlineData("RealSpawn", true)]
        [InlineData("WarpToUT", false)]   // takes the warp over inside its own executor
        [InlineData("PartAction", false)]
        [InlineData("ReadVesselResources", false)]
        [InlineData("LoadGame", false)]   // ended by the scene-change handler instead
        [InlineData(null, false)]
        public void DetachedWarpYieldsTo_OnlyTheClockMovingVerbs(string verb, bool expected)
        {
            Assert.Equal(expected, TestCommandWarpToUT.DetachedWarpYieldsTo(verb));
        }

        [Fact]
        public void BuildDetachedPayload_IsInWireOrder_AndInvariant()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                List<KeyValuePair<string, string>> payload =
                    TestCommandWarpToUT.BuildDetachedPayload(4000.5, 120.25, 6, 5, 1.0);
                Assert.Equal(new[] { "detached", "target", "startUT", "requested", "applied", "rate" },
                    payload.Select(kv => kv.Key));
                Assert.Equal("true", payload.Single(kv => kv.Key == "detached").Value);
                Assert.Equal("4000.5", payload.Single(kv => kv.Key == "target").Value);
                Assert.Equal("120.25", payload.Single(kv => kv.Key == "startUT").Value);
                Assert.Equal("6", payload.Single(kv => kv.Key == "requested").Value);
                Assert.Equal("5", payload.Single(kv => kv.Key == "applied").Value);
                Assert.Equal("1", payload.Single(kv => kv.Key == "rate").Value);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void DetachedEndReasons_AreDistinctLogTokens()
        {
            string[] reasons =
            {
                TestCommandWarpToUT.DetachedEndSuperseded,
                TestCommandWarpToUT.DetachedEndSceneChange,
                TestCommandWarpToUT.DetachedEndYield,
            };
            Assert.Equal(reasons.Length, reasons.Distinct().Count());
            Assert.All(reasons, r => Assert.DoesNotContain(" ", r));
        }

        // ----- The refusal vocabulary is distinct -----

        [Fact]
        public void RefusalReasons_AreDistinctTokens()
        {
            string[] reasons =
            {
                TestCommandWarpToUT.MissingTargetReason,
                TestCommandWarpToUT.TargetOutOfRangeReason,
                TestCommandWarpToUT.BackwardWarpReason,
                TestCommandWarpToUT.MaxRateInvalidReason,
                TestCommandWarpToUT.WarpUnavailableReason,
                TestCommandWarpToUT.WarpLockedReason,
                TestCommandWarpToUT.WarpTimeoutReason,
                TestCommandWarpToUT.WarpModeInvalidReason,
                TestCommandWarpToUT.PhysicsWarpDisallowedReason,
                TestCommandWarpToUT.PhysicsWarpNotInFlightReason,
                TestCommandWarpToUT.DetachInvalidReason,
                // The physics-hold DEFER reason travels as a TIMEOUT msg if the bound is
                // ever reached by the budget, so it must not alias a refusal token either.
                TestCommandWarpToUT.PhysicsHoldDeferReason,
            };
            Assert.Equal(reasons.Length, reasons.Distinct().Count());
            // A reason token reaches the wire as the response `msg`, which the harness
            // splits on whitespace: a token with a space in it would be truncated.
            Assert.All(reasons, r => Assert.DoesNotContain(" ", r));
        }
    }
}
