using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Pins the pure cadence-stepper helper <see cref="RouteCadence"/> (plan
    /// Phase 6 task 3 / 5). The stepper logic is extracted from
    /// <c>LogisticsWindowUI</c> so the clamp + <c>DispatchInterval = N * span</c>
    /// recompute is testable without IMGUI. Runs Sequential because
    /// <see cref="RouteCadence.ApplyMultiplier"/> logs through the global static
    /// sink.
    /// </summary>
    [Collection("Sequential")]
    public class RouteCadenceTests : System.IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RouteCadenceTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekTimeFormat.KerbinTimeOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            ParsekTimeFormat.KerbinTimeOverrideForTesting = null;
        }

        private static Route RouteWithSpan(double span, int multiplier)
        {
            return new RouteFixtureBuilder()
                .WithId("cadence-test-route")
                .WithSchedule(transitDurationSeconds: span, dispatchIntervalSeconds: multiplier * span)
                .WithCadenceMultiplier(multiplier)
                .Build();
        }

        // ==================================================================
        // ClampCadenceMultiplier (the floor invariant)
        // ==================================================================

        [Theory]
        [InlineData(-5, 1)]
        [InlineData(0, 1)]
        [InlineData(1, 1)]
        [InlineData(2, 2)]
        [InlineData(7, 7)]
        public void ClampCadenceMultiplier_FloorsAtOne(int input, int expected)
        {
            Assert.Equal(expected, Route.ClampCadenceMultiplier(input));
        }

        // ==================================================================
        // StepMultiplier
        // ==================================================================

        // catches: the "-" button driving N below the 1x floor (the route cannot
        // dispatch faster than the run allows).
        [Fact]
        public void StepMultiplier_MinusAtFloor_StaysOne()
        {
            Assert.Equal(1, RouteCadence.StepMultiplier(1, -1));
        }

        [Fact]
        public void StepMultiplier_PlusAndMinus_AdjustByOne()
        {
            Assert.Equal(3, RouteCadence.StepMultiplier(2, +1));
            Assert.Equal(2, RouteCadence.StepMultiplier(3, -1));
        }

        // ==================================================================
        // DeriveDispatchInterval
        // ==================================================================

        // catches: the derived interval not being N x span (the v0 cadence model).
        [Fact]
        public void DeriveDispatchInterval_IsMultiplierTimesSpan()
        {
            Assert.Equal(840.0, RouteCadence.DeriveDispatchInterval(1, 840.0));
            Assert.Equal(1680.0, RouteCadence.DeriveDispatchInterval(2, 840.0));
            Assert.Equal(2520.0, RouteCadence.DeriveDispatchInterval(3, 840.0));
        }

        // catches: a sub-floor multiplier producing a sub-span interval instead of
        // being clamped up to the 1x floor first.
        [Fact]
        public void DeriveDispatchInterval_ClampsMultiplier()
        {
            Assert.Equal(840.0, RouteCadence.DeriveDispatchInterval(0, 840.0));
            Assert.Equal(840.0, RouteCadence.DeriveDispatchInterval(-3, 840.0));
        }

        // catches: a zero / NaN span producing a zero / NaN interval (the caller
        // would then never fire the loop clock). Falls back to the span value.
        [Fact]
        public void DeriveDispatchInterval_NonPositiveSpan_ReturnsSpan()
        {
            Assert.Equal(0.0, RouteCadence.DeriveDispatchInterval(3, 0.0));
            Assert.True(double.IsNaN(RouteCadence.DeriveDispatchInterval(3, double.NaN)));
        }

        // ==================================================================
        // ApplyMultiplier
        // ==================================================================

        // catches: an edit not recomputing DispatchInterval from the new N, so the
        // loop clock (which reads DispatchInterval) would stay on the old cadence.
        [Fact]
        public void ApplyMultiplier_RaisesN_RecomputesInterval_AndLogs()
        {
            Route route = RouteWithSpan(span: 600.0, multiplier: 1);
            Assert.Equal(600.0, route.DispatchInterval);

            bool changed = RouteCadence.ApplyMultiplier(route, 3);

            Assert.True(changed);
            Assert.Equal(3, route.CadenceMultiplier);
            Assert.Equal(1800.0, route.DispatchInterval);
            Assert.Contains(logLines, l =>
                l.Contains("[Route]") && l.Contains("RouteCadence") && l.Contains("1x->3x"));
        }

        // catches: the floor clamp being skipped on apply (a 0 lands a sub-floor N).
        [Fact]
        public void ApplyMultiplier_SubFloor_ClampsToOne()
        {
            Route route = RouteWithSpan(span: 600.0, multiplier: 4);

            bool changed = RouteCadence.ApplyMultiplier(route, 0);

            Assert.True(changed);
            Assert.Equal(1, route.CadenceMultiplier);
            Assert.Equal(600.0, route.DispatchInterval);
        }

        // catches: a no-op edit (same N) being treated as a change and re-logging /
        // re-deriving needlessly.
        [Fact]
        public void ApplyMultiplier_SameN_NoOp_ReturnsFalse()
        {
            Route route = RouteWithSpan(span: 600.0, multiplier: 2);

            bool changed = RouteCadence.ApplyMultiplier(route, 2);

            Assert.False(changed);
            Assert.Equal(2, route.CadenceMultiplier);
            Assert.Equal(1200.0, route.DispatchInterval);
        }

        [Fact]
        public void ApplyMultiplier_NullRoute_ReturnsFalse()
        {
            Assert.False(RouteCadence.ApplyMultiplier(null, 3));
        }

        // ==================================================================
        // LST-3: loop-clock rebase on a cadence change
        // ==================================================================

        // catches (LST-3): a cadence change recomputing DispatchInterval but leaving
        // LastObservedLoopCycleIndex stale. CadenceSeconds derives from
        // DispatchInterval, so the same UT resolves to a DIFFERENT span-clock
        // cycleIndex after the change; a stale lastObserved then stalls (N raised) or
        // snaps (N lowered) the next crossing. The fix resets it to -1 so the clock
        // re-anchors cleanly (mirrors RouteOrchestrator.TryActivate).
        [Fact]
        public void ApplyMultiplier_NChanges_RebasesLastObservedLoopCycleIndex()
        {
            Route route = RouteWithSpan(span: 300.0, multiplier: 1);
            route.LastObservedLoopCycleIndex = 7;

            bool changed = RouteCadence.ApplyMultiplier(route, 2);

            Assert.True(changed);
            Assert.Equal(2, route.CadenceMultiplier);
            Assert.Equal(600.0, route.DispatchInterval);
            Assert.Equal(-1L, route.LastObservedLoopCycleIndex);
            Assert.Contains(logLines, l =>
                l.Contains("[Route]")
                && l.Contains("RouteCadence")
                && l.Contains("lastObservedLoopCycleIndex 7->-1")
                && l.Contains("rebase"));
        }

        // catches: the no-op same-N path gratuitously resetting the clock. A same-N
        // apply returns false and must NOT touch LastObservedLoopCycleIndex (no
        // change == no rebase, so no spurious re-fire from a clean reset).
        [Fact]
        public void ApplyMultiplier_SameN_DoesNotRebase()
        {
            Route route = RouteWithSpan(span: 300.0, multiplier: 2);
            route.LastObservedLoopCycleIndex = 5;

            bool changed = RouteCadence.ApplyMultiplier(route, 2);

            Assert.False(changed);
            Assert.Equal(5L, route.LastObservedLoopCycleIndex);
        }

        // ==================================================================
        // M1: ParseAndSnapInterval (typed target seconds -> snapped N)
        // ==================================================================

        // catches: the snap not ceiling the typed seconds to the next whole run
        // multiple. A target just over one span (301 over a 300 span) must snap UP
        // to N=2, never round down to N=1, so the route never dispatches faster than
        // the run allows. 599 (just under two spans) still ceils to 2; an exact span
        // boundary (300, 600) lands on the lower multiple (1, 2).
        [Theory]
        [InlineData("301s", 300.0, 2)]
        [InlineData("599s", 300.0, 2)]
        [InlineData("600s", 300.0, 2)]
        [InlineData("300s", 300.0, 1)]
        [InlineData("900s", 300.0, 3)]
        [InlineData("700s", 300.0, 3)]
        public void ParseAndSnapInterval_CeilsToNextMultiple(string text, double span, int expectedN)
        {
            bool ok = RouteCadence.ParseAndSnapInterval(text, span, out int n);
            Assert.True(ok);
            Assert.Equal(expectedN, n);
            Assert.Contains(logLines, l =>
                l.Contains("[Route]") && l.Contains("ParseAndSnapInterval") && l.Contains("N=" + expectedN));
        }

        // M1 (units): the typed value may carry a trailing unit (s / m / min / h /
        // d = one calendar day, 21600 s on Kerbin time). The target in
        // seconds is number * unit, then ceiled to the next whole span multiple. The
        // older decimal display form (e.g. "14.0m") still parses.
        [Theory]
        [InlineData("600s", 300.0, 2)]    // 600 s = 2 x 300
        [InlineData("10m", 600.0, 1)]     // 10 min = 600 s = 1 x 600
        [InlineData("20m", 600.0, 2)]     // 20 min = 1200 s = 2 x 600
        [InlineData("20 min", 600.0, 2)]  // spelled-out unit + space
        [InlineData("2h", 3600.0, 2)]     // 2 h = 7200 s = 2 x 3600
        [InlineData("1d", 21600.0, 1)]    // 1 Kerbin day = 21600 s = 1 x 21600
        [InlineData("14.0m", 840.0, 1)]   // friendly-display round-trip: 14 min = 840 s
        public void ParseAndSnapInterval_ParsesUnitSuffix(string text, double span, int expectedN)
        {
            bool ok = RouteCadence.ParseAndSnapInterval(text, span, out int n);
            Assert.True(ok);
            Assert.Equal(expectedN, n);
        }

        // catches: "d" parsed as a fixed 21600 s on the Earth calendar too, where a day is
        // 86400 s. The day length follows ParsekTimeFormat.SecsPerDay on both calendars.
        [Theory]
        [InlineData(true, "1d", 21600.0, 1)]    // Kerbin: 1 d = 21600 s = 1 x 21600
        [InlineData(true, "2d", 21600.0, 2)]
        [InlineData(false, "1d", 21600.0, 4)]   // Earth: 1 d = 86400 s = 4 x 21600
        [InlineData(false, "1d", 86400.0, 1)]
        [InlineData(false, "0.5d", 21600.0, 2)] // Earth: 12 h = 2 x 6 h
        public void ParseAndSnapInterval_DayUnit_FollowsCalendarSetting(
            bool kerbinTime, string text, double span, int expectedN)
        {
            ParsekTimeFormat.KerbinTimeOverrideForTesting = kerbinTime;
            bool ok = RouteCadence.ParseAndSnapInterval(text, span, out int n);
            Assert.True(ok);
            Assert.Equal(expectedN, n);
        }

        // catches: a bare unit with no number ("m", "d") or a unit appended to garbage
        // being accepted; all reject (return false, N=0).
        [Theory]
        [InlineData("m")]
        [InlineData("d")]
        [InlineData("abcd")]
        public void ParseAndSnapInterval_UnitWithoutNumber_Rejects(string text)
        {
            bool ok = RouteCadence.ParseAndSnapInterval(text, 300.0, out int n);
            Assert.False(ok);
            Assert.Equal(0, n);
        }

        // catches: the window's own game-time text ("4m 42s", "1y 3d 2h") being rejected
        // when the player edits a value the field shows. Kerbin calendar (the fixture's
        // default): 6 h days, 426 d years.
        [Theory]
        [InlineData("4m 42s", 282.0)]
        [InlineData("1h 5s", 3605.0)]
        [InlineData("4d 1h 2m 3s", 4.0 * 21600.0 + 3723.0)]
        [InlineData("1y 3d", 429.0 * 21600.0)]
        [InlineData("1Y 3D", 429.0 * 21600.0)]
        [InlineData("  2m   30s ", 150.0)]
        [InlineData("1d 30 min", 21600.0 + 1800.0)]
        [InlineData("2 h", 7200.0)]
        [InlineData("20 min", 1200.0)]
        [InlineData("1.5h", 5400.0)]
        [InlineData("1h30m", 5400.0)]
        [InlineData("2y", 2.0 * 426.0 * 21600.0)]
        public void TryParseDurationText_ReadsHouseFormatAndSingleUnits(string text, double expectedSeconds)
        {
            Assert.True(RouteCadence.TryParseDurationText(text, out double seconds));
            Assert.Equal(expectedSeconds, seconds, 6);
        }

        // catches: a text in any other form being accepted (owner ruling 2027-01-01): a number with
        // no unit, an unknown unit, a unit twice or out of order, a sign, an exponent, a zero total.
        [Theory]
        [InlineData("90")]
        [InlineData("1m 1h")]
        [InlineData("1h 1h")]
        [InlineData("1e3s")]
        [InlineData("+5m")]
        [InlineData("5m!")]
        [InlineData("1.2.3h")]
        [InlineData(".h")]
        [InlineData("4m 42")]
        [InlineData("4 42s")]
        [InlineData("1 2")]
        [InlineData("3w")]
        [InlineData("4m -42s")]
        [InlineData("0m 0s")]
        [InlineData("4m,42s")]
        [InlineData("s m")]
        public void TryParseDurationText_RejectsMalformed(string text)
        {
            Assert.False(RouteCadence.TryParseDurationText(text, out double seconds));
            Assert.Equal(0.0, seconds);
        }

        // catches: a letter, sign, line break or control character reaching the field, a comma whose
        // loss turns 1,5h into 15h, or a pasted text of any length.
        [Theory]
        [InlineData("2h", "2h")]
        [InlineData("1D 6H", "1d 6h")]
        [InlineData("1,5h", "1.5h")]
        [InlineData("20 min", "20 m")]
        [InlineData("  2h\t<b>30m</b>\r\n", "2h30m")]
        [InlineData("-5m; x=1", "5m 1")]
        [InlineData("1d   6h", "1d 6h")]
        [InlineData("\u0662h", "h")]
        [InlineData("abc", "")]
        [InlineData(null, "")]
        public void SanitizeDurationText_KeepsOnlyATime(string typed, string kept)
        {
            Assert.Equal(kept, RouteCadence.SanitizeDurationText(typed));
            Assert.Equal(kept, RouteCadence.SanitizeDurationText(kept));
        }

        // catches: the cap or the filter cutting a time the field itself shows.
        [Fact]
        public void SanitizeDurationText_KeepsWhatTheFieldShows_AndCapsAPaste()
        {
            string longest = LogisticsRoutePresentation.StepperSampleLongestTime;
            Assert.Equal(longest, RouteCadence.SanitizeDurationText(longest));
            Assert.True(RouteCadence.TryParseDurationText(longest, out _));
            Assert.Equal(RouteCadence.DurationTextMaxLength,
                RouteCadence.SanitizeDurationText(new string('9', 5000)).Length);
        }

        // catches: a year that does not follow the calendar setting.
        [Fact]
        public void TryParseDurationText_EarthYear()
        {
            ParsekTimeFormat.KerbinTimeOverrideForTesting = false;
            Assert.True(RouteCadence.TryParseDurationText("1y 1d", out double seconds));
            Assert.Equal(366.0 * 86400.0, seconds);
        }

        // catches: a typed time below a single span snapping below the 1x floor. Any
        // positive target under one span (50, 0.5 over a 300 span) ceils to 1.
        [Theory]
        [InlineData("50s", 300.0)]
        [InlineData("0.5s", 300.0)]
        [InlineData("1s", 300.0)]
        public void ParseAndSnapInterval_BelowOneSpan_FloorsAtOne(string text, double span)
        {
            bool ok = RouteCadence.ParseAndSnapInterval(text, span, out int n);
            Assert.True(ok);
            Assert.Equal(1, n);
        }

        // catches: garbage / empty / non-positive input being accepted and then fed
        // to ApplyMultiplier (which would silently clamp 0 up to 1 and wrongly reset
        // an already-raised cadence). All reject: return false, N=0.
        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("abc")]
        [InlineData("NaN")]
        [InlineData("Infinity")]
        [InlineData("1000000000000000s")]     // more runs than an int holds: was read as 1x
        [InlineData("99999999999999999999y")]
        [InlineData("-100s")]
        [InlineData("0s")]
        public void ParseAndSnapInterval_Garbage_Rejects(string text)
        {
            bool ok = RouteCadence.ParseAndSnapInterval(text, 300.0, out int n);
            Assert.False(ok);
            Assert.Equal(0, n);
            Assert.Contains(logLines, l =>
                l.Contains("[Route]") && l.Contains("ParseAndSnapInterval") && l.Contains("reject"));
        }

        // catches: a comma being silently reinterpreted as a decimal point on a
        // comma-locale system. The parser takes a dot only; the field itself turns a typed
        // comma into a dot first (SanitizeDurationText), where the player sees it.
        [Fact]
        public void ParseAndSnapInterval_CommaNotTreatedAsDecimal_Rejects()
        {
            bool ok = RouteCadence.ParseAndSnapInterval("1,5s", 300.0, out int n);
            Assert.False(ok); // NOT parsed as 1.5
            Assert.Equal(0, n);
        }

        // catches: a non-positive / non-finite span being snapped against (a divide
        // that would yield 0 / NaN / Infinity). Reject regardless of the text.
        [Theory]
        [InlineData("600s", 0.0)]
        [InlineData("600s", -300.0)]
        [InlineData("600s", double.NaN)]
        [InlineData("600s", double.PositiveInfinity)]
        public void ParseAndSnapInterval_BadSpan_Rejects(string text, double span)
        {
            bool ok = RouteCadence.ParseAndSnapInterval(text, span, out int n);
            Assert.False(ok);
            Assert.Equal(0, n);
        }

        // catches: the snap not feeding ApplyMultiplier correctly end-to-end. A
        // typed 700 over a 300 span snaps to N=3; ApplyMultiplier then sets
        // DispatchInterval = 3 * 300 = 900 and logs the cadence change.
        [Fact]
        public void ParseAndSnapInterval_FeedsApplyMultiplier_RoundTrip()
        {
            Route route = RouteWithSpan(span: 300.0, multiplier: 1);

            bool ok = RouteCadence.ParseAndSnapInterval("700s", route.TransitDuration, out int n);
            Assert.True(ok);
            Assert.Equal(3, n);

            bool changed = RouteCadence.ApplyMultiplier(route, n);
            Assert.True(changed);
            Assert.Equal(3, route.CadenceMultiplier);
            Assert.Equal(900.0, route.DispatchInterval);
            Assert.Contains(logLines, l =>
                l.Contains("[Route]") && l.Contains("RouteCadence") && l.Contains("1x->3x"));
        }

        // catches (LST-3 end-to-end): after a cadence change the next in-span dock
        // crossing fires EXACTLY once. Without the -1 rebase a stale lastObserved
        // (here 3) would never be exceeded by the post-change cycleIndex (smaller
        // because the cadence grew), stalling delivery indefinitely. With the rebase,
        // the next crossing fires once and a same-cycle re-tick does not re-fire.
        [Fact]
        public void CadenceChangeThenNextCrossing_FiresExactlyOnce()
        {
            // span [1000,1300] (300s), dock at the span midpoint (1150).
            const double spanStart = 1000.0;
            const double spanEnd = 1300.0;
            const double dockUT = 1150.0;

            Route route = RouteWithSpan(span: 300.0, multiplier: 1);
            // Simulate a clock that has already delivered cycle 3 under the OLD
            // (N=1, cadence=300) cadence.
            route.LastObservedLoopCycleIndex = 3;

            // Raise cadence to 2x: DispatchInterval 300 -> 600, lastObserved -> -1.
            Assert.True(RouteCadence.ApplyMultiplier(route, 2));
            Assert.Equal(600.0, route.DispatchInterval);
            Assert.Equal(-1L, route.LastObservedLoopCycleIndex);

            // Build the post-change loop unit: cadence == DispatchInterval (600s),
            // anchored at the new cadence epoch. Pick a UT in the FIRST post-rebase
            // cycle, past the dock phase so the dock crossing is reachable.
            double cadence = route.DispatchInterval;
            double anchor = spanStart;
            GhostPlaybackLogic.LoopUnit unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0,
                memberIndices: new[] { 0 },
                spanStartUT: spanStart,
                spanEndUT: spanEnd,
                cadenceSeconds: cadence,
                phaseAnchorUT: anchor);

            // 200s into cycle 0 -> loopUT = 1200 (>= dock 1150), cycleIndex 0.
            double sampleUT = anchor + 200.0;
            Assert.True(RouteLoopClock.TryGetRouteLoopState(
                unit, sampleUT, out double loopUT, out long cycleIndex, out bool tail));
            Assert.False(tail);
            Assert.Equal(0L, cycleIndex);
            Assert.True(loopUT >= dockUT, "sample must be past the dock phase");

            // First tick: with lastObserved == -1 the fresh cycle 0 dock fires once.
            bool firstFire = RouteLoopClock.IsDockCrossing(
                unit, loopUT, cycleIndex, dockUT, route.LastObservedLoopCycleIndex,
                out long dockCycleIndex);
            Assert.True(firstFire);
            Assert.Equal(0L, dockCycleIndex);

            // Orchestrator snaps lastObserved forward to the dock cycle.
            route.LastObservedLoopCycleIndex = dockCycleIndex;

            // Second tick in the SAME cycle does NOT re-fire (no double-fire).
            bool reFire = RouteLoopClock.IsDockCrossing(
                unit, loopUT, cycleIndex, dockUT, route.LastObservedLoopCycleIndex,
                out _);
            Assert.False(reFire);
        }
    }
}
