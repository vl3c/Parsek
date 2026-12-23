using System;
using Parsek;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Pins <see cref="LogisticsWindowUI.ShouldShowSendingButton"/>, the pure
    /// predicate that decides whether a route's action cell shows the disabled
    /// "Delivering..." affordance (armed one-shot / in-flight cycle) instead of a
    /// live action button. The predicate is Unity-free, so it is exercised here
    /// without IMGUI. Theories take the status as an <c>int</c> ordinal because
    /// <see cref="RouteStatus"/> is <c>internal</c> and cannot appear in a public
    /// test-method signature (mirrors <see cref="RouteStatusPolicyTests"/>).
    /// </summary>
    public class LogisticsWindowUISendingButtonTests
    {
        private static Route RouteWith(RouteStatus status, bool pauseAfter)
        {
            return new RouteFixtureBuilder()
                .WithId("sending-button-test")
                .WithStatus(status)
                .WithCycleCounters(completed: 0, skipped: 0, pauseAfter: pauseAfter)
                .Build();
        }

        // A committed one-shot / in-flight cycle (PauseAfterCurrentCycle) that has
        // not yet landed back in Paused and is in a dispatchable state shows
        // "Delivering...".
        [Theory]
        [InlineData((int)RouteStatus.Active)]
        [InlineData((int)RouteStatus.InTransit)]
        [InlineData((int)RouteStatus.WaitingForResources)]
        [InlineData((int)RouteStatus.DestinationFull)]
        public void ArmedAndDispatchable_ShowsSending(int statusOrdinal)
        {
            var route = RouteWith((RouteStatus)statusOrdinal, pauseAfter: true);
            Assert.True(LogisticsWindowUI.ShouldShowSendingButton(route));
        }

        // Armed but already landed back in Paused (cycle complete / idle): the
        // normal Send Once / Activate buttons should show, not "Delivering...".
        [Fact]
        public void ArmedButPaused_DoesNotShowSending()
        {
            var route = RouteWith(RouteStatus.Paused, pauseAfter: true);
            Assert.False(LogisticsWindowUI.ShouldShowSendingButton(route));
        }

        // Armed but in a hard-broken endpoint/source state that cannot send:
        // "Delivering..." would be misleading, so show the normal actions.
        [Theory]
        [InlineData((int)RouteStatus.EndpointLost)]
        [InlineData((int)RouteStatus.MissingSourceRecording)]
        [InlineData((int)RouteStatus.SourceChanged)]
        public void ArmedButBroken_DoesNotShowSending(int statusOrdinal)
        {
            var route = RouteWith((RouteStatus)statusOrdinal, pauseAfter: true);
            Assert.False(LogisticsWindowUI.ShouldShowSendingButton(route));
        }

        // Not armed: a periodic Active route (or a mid-cycle periodic route, or an
        // idle Paused route) is not a one-shot send, so it never shows "Delivering...".
        [Theory]
        [InlineData((int)RouteStatus.Active)]
        [InlineData((int)RouteStatus.InTransit)]
        [InlineData((int)RouteStatus.Paused)]
        public void NotArmed_DoesNotShowSending(int statusOrdinal)
        {
            var route = RouteWith((RouteStatus)statusOrdinal, pauseAfter: false);
            Assert.False(LogisticsWindowUI.ShouldShowSendingButton(route));
        }

        [Fact]
        public void NullRoute_DoesNotShowSending()
        {
            Assert.False(LogisticsWindowUI.ShouldShowSendingButton(null));
        }
    }

    /// <summary>
    /// Pins the M6 armed-state classifier and labels
    /// (<see cref="LogisticsWindowUI.ResolveArmedKind"/> /
    /// <see cref="LogisticsWindowUI.TooltipForArmedState"/>). Both arming paths set
    /// the same <see cref="Route.PauseAfterCurrentCycle"/> flag: a Pause arms it only
    /// while a run is under way, a Send Once at any other time.
    /// </summary>
    public class LogisticsWindowUIArmedStateTests
    {
        // catches: a Pause pressed while a run is under way reading as a Send Once, a
        // Send Once losing its own label once its run flies, and an armed route with no run
        // under way (after a load, when who armed it is no longer known) reading as a Pause.
        [Theory]
        [InlineData(false, true, (int)LogisticsWindowUI.ArmedSendKind.PauseAfterCycle)]
        [InlineData(true, true, (int)LogisticsWindowUI.ArmedSendKind.SendOnce)]
        [InlineData(true, false, (int)LogisticsWindowUI.ArmedSendKind.SendOnce)]
        [InlineData(false, false, (int)LogisticsWindowUI.ArmedSendKind.SendOnce)]
        public void ResolveArmedKind_PauseOnlyWhileARunIsUnderWay(
            bool sendOnceArmed, bool runUnderWay, int expected)
        {
            Assert.Equal((LogisticsWindowUI.ArmedSendKind)expected,
                LogisticsWindowUI.ResolveArmedKind(sendOnceArmed, runUnderWay));
        }

        // catches: empty or shared tooltips. Each armed state carries a distinct,
        // non-empty explanatory tooltip.
        [Fact]
        public void Tooltips_NonEmptyAndDistinct()
        {
            string pause = LogisticsWindowUI.TooltipForArmedState(
                LogisticsWindowUI.ArmedSendKind.PauseAfterCycle);
            string send = LogisticsWindowUI.TooltipForArmedState(
                LogisticsWindowUI.ArmedSendKind.SendOnce);

            Assert.False(string.IsNullOrEmpty(pause));
            Assert.False(string.IsNullOrEmpty(send));
            Assert.NotEqual(pause, send);
        }
    }

    /// <summary>
    /// Pins <see cref="LogisticsWindowUI.FormatIntervalFieldValue"/> and
    /// <see cref="LogisticsWindowUI.FormatDuration"/>: a route interval or transit reads in
    /// the house game-time format (every non-zero part of y d h m s, on the player's
    /// calendar), and the field's text round-trips through
    /// <see cref="RouteCadence.ParseAndSnapInterval"/>, with a "0" fallback for a
    /// non-positive / non-finite interval so the field is always editable. Unity-free,
    /// so exercised directly.
    /// </summary>
    [Collection("Sequential")]
    public class LogisticsWindowUIIntervalFieldTests : IDisposable
    {
        public LogisticsWindowUIIntervalFieldTests()
        {
            ParsekTimeFormat.KerbinTimeOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekTimeFormat.KerbinTimeOverrideForTesting = null;
        }

        // catches: the old decimal form ("4.7m", "1.6d") coming back. Kerbin calendar:
        // 6 h days, 426 d years; zero parts are left out.
        [Theory]
        [InlineData(45.0, "45s")]
        [InlineData(282.0, "4m 42s")]                 // the play-test's "every 4.7m"
        [InlineData(120.0, "2m")]                     // the play-test's "every 2.0m"
        [InlineData(3605.0, "1h 5s")]
        [InlineData(21600.0, "1d")]                   // exactly one Kerbin day
        [InlineData(86400.0 + 3723.0, "4d 1h 2m 3s")]
        [InlineData(426.0 * 21600.0 + 3.0 * 21600.0 + 60.0, "1y 3d 1m")]
        [InlineData(599.6, "9m 59s")]                 // whole seconds, never rounded up
        [InlineData(0.4, "0s")]
        public void FormatIntervalFieldValue_HouseGameTimeFormat(double seconds, string expected)
        {
            Assert.Equal(expected, LogisticsWindowUI.FormatIntervalFieldValue(seconds));
            Assert.Equal(expected, LogisticsWindowUI.FormatDuration(seconds));
        }

        // catches: a fixed Kerbin day / year on the Earth calendar (24 h days, 365 d years).
        [Theory]
        [InlineData(21600.0, "6h")]
        [InlineData(86400.0, "1d")]
        [InlineData(129600.0, "1d 12h")]
        [InlineData(365.0 * 86400.0 + 86400.0, "1y 1d")]
        public void FormatIntervalFieldValue_EarthCalendar_UsesTwentyFourHourDay(double seconds, string expected)
        {
            ParsekTimeFormat.KerbinTimeOverrideForTesting = false;
            Assert.Equal(expected, LogisticsWindowUI.FormatIntervalFieldValue(seconds));
        }

        // catches: a shown value that parses back to another multiplier, so pressing Enter
        // on an untouched field would change the route. The interval is N x span with a
        // fractional span; the shown text drops the fraction, which must still snap to N.
        [Theory]
        [InlineData(true, 141.2, 2)]
        [InlineData(true, 3917.37, 7)]
        [InlineData(true, 21600.0, 4)]
        [InlineData(true, 1234567.891, 3)]
        [InlineData(false, 86400.0, 2)]
        [InlineData(false, 9876543.21, 5)]
        public void FormatIntervalFieldValue_RoundTripsThroughParse(bool kerbinTime, double span, int n)
        {
            ParsekTimeFormat.KerbinTimeOverrideForTesting = kerbinTime;
            string shown = LogisticsWindowUI.FormatIntervalFieldValue(span * n);
            Assert.True(RouteCadence.ParseAndSnapInterval(shown, span, out int parsedN), shown);
            Assert.Equal(n, parsedN);
        }

        // catches: an unknown span reading as "0s" instead of a dash in a read-only cell.
        [Theory]
        [InlineData(0.0)]
        [InlineData(-5.0)]
        [InlineData(double.NaN)]
        public void FormatDuration_UnknownIsDash(double seconds)
        {
            Assert.Equal("-", LogisticsWindowUI.FormatDuration(seconds));
        }

        // catches: a zero / negative / NaN / Infinity interval rendering "-" or empty
        // (which a player cannot edit). Falls back to "0" so the field is editable.
        [Theory]
        [InlineData(0.0)]
        [InlineData(-300.0)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        public void FormatIntervalFieldValue_NonPositiveOrNonFinite_ReturnsZero(double seconds)
        {
            Assert.Equal("0", LogisticsWindowUI.FormatIntervalFieldValue(seconds));
        }
    }

    // The Logistics bottom tooltip echo box moved to the shared TooltipEchoBox
    // helper; its pure decisions are pinned by Parsek.Tests.TooltipEchoBoxTests.
}
