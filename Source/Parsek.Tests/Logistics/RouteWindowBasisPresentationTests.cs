using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// (M5 P3) Pins the display-only windowed-basis surfaces: the basis label,
    /// the OQ2 windowed cadence-stepper wording, the D8 basis-aware
    /// next-dispatch-window countdown accessor (field-source pinned to
    /// <c>unit.PhaseAnchorUT</c> / <c>unit.CadenceSeconds</c>), and the
    /// countdown-branch precedence. All InvariantCulture-formatted.
    /// </summary>
    [Collection("Sequential")]
    public class RouteWindowBasisPresentationTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly List<string> logLines = new List<string>();

        public RouteWindowBasisPresentationTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RouteStore.ResetForTesting();
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            logLines.Clear();
        }

        public void Dispose()
        {
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteStore.ResetForTesting();
            ParsekTimeFormat.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Route BuildRoute(
            int cadenceMultiplier = 1, long windowAnchor = -1,
            RouteStatus status = RouteStatus.Active)
        {
            return new Route
            {
                Id = "route-presentation",
                Status = status,
                BackingMissionTreeId = "tree-1",
                RecordedDockUT = 1150.0,
                CadenceMultiplier = cadenceMultiplier,
                WindowAnchorCycleIndex = windowAnchor,
                TransitDuration = 300.0,
                DispatchInterval = 300.0 * cadenceMultiplier,
                Stops = new List<RouteStop>
                {
                    new RouteStop
                    {
                        Endpoint = new RouteEndpoint { VesselPersistentId = 42u },
                        DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 10.0 } },
                    },
                },
            };
        }

        // ==================================================================
        // D8 countdown accessor
        // ==================================================================

        // catches: the ReaimWindows countdown missing the residual modulo (a
        // skipped window's launch shown as "next dispatch") or reading raw
        // ReaimSchedule fields instead of the unit anchor/cadence.
        [Fact]
        public void CountdownPresentation_ReaimWindows_NextDeliverableWindowLaunch()
        {
            // Unit anchor 1000 / cadence 3000; the schedule's OWN PhaseAnchorUT
            // field is deliberately shifted inside BuildReaimUnit's fixture via
            // FirstDepartureUT (+50) - the accessor must key on the UNIT fields.
            var unit = RouteWindowBasisTests.BuildReaimUnit(
                spanStartUT: 1000.0, spanEndUT: 1300.0,
                synodicCadence: 3000.0, phaseAnchorUT: 1000.0, targetBody: "Duna");
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => unit;

            // N=1: next window after now(2000) is window 1, launch 4000.
            var routeN1 = BuildRoute(cadenceMultiplier: 1);
            RouteStore.AddRoute(routeN1);
            bool ok = RouteOrchestrator.TryComputeSecondsToNextDispatchWindow(
                routeN1, 2000.0, out double seconds, out RouteWindowBasis basis, out string target);
            Assert.True(ok);
            Assert.Equal(2000.0, seconds, 6);
            Assert.Equal(RouteWindowBasis.ReaimWindows, basis);
            Assert.Equal("Duna", target);

            // N=2 anchored at window 0: window 1 (launch 4000) is SKIPPED by the
            // modulo, so the countdown targets window 2's launch (7000).
            var routeN2 = BuildRoute(cadenceMultiplier: 2, windowAnchor: 0);
            ok = RouteOrchestrator.TryComputeSecondsToNextDispatchWindow(
                routeN2, 2000.0, out seconds, out basis, out target);
            Assert.True(ok);
            Assert.Equal(5000.0, seconds, 6);

            // N=2 with the anchor UNSET (-1): the next crossing adopts and
            // delivers (D3), so the very next window (1, launch 4000) counts.
            var routeUnanchored = BuildRoute(cadenceMultiplier: 2, windowAnchor: -1);
            ok = RouteOrchestrator.TryComputeSecondsToNextDispatchWindow(
                routeUnanchored, 2000.0, out seconds, out basis, out target);
            Assert.True(ok);
            Assert.Equal(2000.0, seconds, 6);

            Assert.Contains(logLines, l => l.Contains("NextDispatchWindow")
                && l.Contains("basis=ReaimWindows"));
        }

        // catches: the Runs every line of a paused route on launch windows naming N times its run length, not
        // the windows it runs on once it is active.
        [Fact]
        public void APausedRoute_NamesTheWindowsItWillRunOn_AndCountsToNone()
        {
            var unit = RouteWindowBasisTests.BuildReaimUnit(
                spanStartUT: 1000.0, spanEndUT: 1300.0,
                synodicCadence: 3000.0, phaseAnchorUT: 1000.0, targetBody: "Duna");
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => unit;
            var route = BuildRoute(cadenceMultiplier: 2);
            RouteStore.AddRoute(route);
            Assert.True(RouteOrchestrator.TryGetRunGaps(route, 2000.0, out double activeGap, out double activeLongest));
            route.Status = RouteStatus.Paused;
            // Its row reads the unit it was last looked at with, and builds none.
            route.CachedLoopUnit = unit;
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => throw new InvalidOperationException("built for a row");

            Assert.False(RouteOrchestrator.TryComputeSecondsToNextDispatchWindow(
                route, 2000.0, out double seconds, out RouteWindowBasis basis, out string target, out double recheck));
            Assert.Equal(RouteWindowBasis.ReaimWindows, basis);
            Assert.Equal("Duna", target);
            Assert.Equal(0.0, seconds);
            Assert.Equal(0.0, recheck);
            Assert.True(RouteOrchestrator.TryGetRunGaps(route, 2000.0, out double gap, out double longest));
            Assert.Equal(activeGap, gap);
            Assert.Equal(activeLongest, longest);
        }

        // catches: a re-aimed ship that leaves the pad before its window (up to one turn of the
        // launch body) counted down to the window, so the row named a launch already under way.
        [Theory]
        [InlineData(2000.0, 1, -1L, 1)]      // before the early launch of window 1
        [InlineData(3900.0, 1, -1L, 2)]      // window 1 (4000) launched at 3800: window 2 is next
        [InlineData(3900.0, 2, 0L, 2)]
        [InlineData(3900.0, 2, 1L, 3)]
        [InlineData(500.0, 1, -1L, 0)]       // the first launch
        public void CountdownPresentation_ReaimWindows_CountsToTheEarlyLaunch(
            double now, int multiplier, long windowAnchor, long window)
        {
            // Turn 700 s, launch 0 at the recorded UT 0: window k (1000 + 3000 k) launches
            // (1000 + 3000 k) mod 700 early. The span ends at 300, so window 0 has room too.
            var plain = RouteWindowBasisTests.BuildReaimUnit(
                spanStartUT: 0.0, spanEndUT: 300.0, synodicCadence: 3000.0, phaseAnchorUT: 1000.0);
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 0.0, spanEndUT: 300.0,
                cadenceSeconds: 3000.0, phaseAnchorUT: 1000.0, overlapCadenceSeconds: 3000.0,
                memberWindows: null, relaunchSchedule: null,
                reaimPlan: plain.ReaimPlan, reaimSchedule: plain.ReaimSchedule,
                launchBodyRotationPeriodSeconds: 700.0, launchHoldEngaged: true, recordedSoiExitUT: 200.0);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => unit;
            var route = BuildRoute(cadenceMultiplier: multiplier, windowAnchor: windowAnchor);
            RouteStore.AddRoute(route);
            double windowUT = 1000.0 + 3000.0 * window;
            double launchUT = windowUT - windowUT % 700.0;

            Assert.True(RouteOrchestrator.TryComputeSecondsToNextDispatchWindow(
                route, now, out double seconds, out _, out _));

            Assert.Equal(launchUT, now + seconds, 6);
            if (multiplier == 1)
                Assert.Equal(MissionsWindowUI.ComputeNextRelaunchUT(unit, now), now + seconds, 6);
            // The early part is waited out on the way: the arrival keeps its date.
            Assert.Equal(windowUT + route.TransitDuration,
                launchUT + RouteOrchestrator.NextRunTransitSeconds(route, now), 6);
        }

        // catches: the zero-drift countdown approximating with the uniform
        // formula instead of resolving through the schedule's non-uniform
        // launch list.
        [Fact]
        public void CountdownPresentation_ZeroDrift_NextLaunchAfter()
        {
            // Real schedule: launches 1000, 2000, 3000 (minSpacing 600 thins the
            // 500s faithful grid) - the uniform cadence-1000 formula from anchor
            // 1000 happens to coincide at these, so pin against a mid-gap UT.
            var sched = new MissionRelaunchSchedule(
                ut0: 0.0, anchorPeriod: 500.0,
                otherPeriods: null, otherTolerances: null,
                floorUT: 1000.0, lookaheadMultiples: 100000,
                minSpacingSeconds: 600.0);
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1300.0,
                cadenceSeconds: 1000.0, phaseAnchorUT: sched.FirstLaunchUT,
                overlapCadenceSeconds: 1000.0, memberWindows: null,
                relaunchSchedule: sched);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => unit;

            var route = BuildRoute(cadenceMultiplier: 2);
            RouteStore.AddRoute(route);
            bool ok = RouteOrchestrator.TryComputeSecondsToNextDispatchWindow(
                route, 1500.0, out double seconds, out RouteWindowBasis basis, out string target);

            Assert.True(ok);
            Assert.Equal(500.0, seconds, 6); // next launch 2000
            Assert.Equal(RouteWindowBasis.ZeroDriftSchedule, basis);
            Assert.Null(target);
            Assert.Contains(logLines, l => l.Contains("NextDispatchWindow")
                && l.Contains("basis=ZeroDriftSchedule"));
        }

        // catches: a flat route being served by the window accessor (its
        // countdown must stay the existing flat dock formula, unchanged).
        [Fact]
        public void CountdownPresentation_Flat_UsesExistingDockCountdown()
        {
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1300.0,
                cadenceSeconds: 300.0, phaseAnchorUT: 1000.0);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => unit;

            var route = BuildRoute(cadenceMultiplier: 1);
            RouteStore.AddRoute(route);

            // Window accessor refuses flat...
            bool hasWindow = RouteOrchestrator.TryComputeSecondsToNextDispatchWindow(
                route, 1100.0, out double windowSeconds, out RouteWindowBasis basis, out _);
            Assert.False(hasWindow);
            Assert.Equal(RouteWindowBasis.FlatInterval, basis);

            // ...and the existing dock countdown still owns the branch.
            bool hasCrossing = RouteOrchestrator.TryComputeSecondsToNextDockCrossing(
                route, 1100.0, out double dockSeconds);
            Assert.True(hasCrossing);
            Assert.Equal(50.0, dockSeconds, 6); // dock 1150

            var decision = LogisticsCountdownPresentation.ResolveDetailCountdown(
                route.Status, null, hasCrossing, dockSeconds,
                hasWindow, windowSeconds, 1100.0);
            Assert.Equal(LogisticsCountdownPresentation.CountdownBranch.NextDelivery,
                decision.Branch);
        }

        // ==================================================================
        // Branch precedence + wording
        // ==================================================================

        [Fact]
        public void ResolveDetailCountdown_NextWindow_PrecedenceAndFallback()
        {
            // Window beats the flat crossing when both are offered.
            var d = LogisticsCountdownPresentation.ResolveDetailCountdown(
                RouteStatus.Active, null, true, 100.0, true, 5000.0, 0.0);
            Assert.Equal(LogisticsCountdownPresentation.CountdownBranch.NextWindow, d.Branch);
            Assert.Equal(5000.0, d.Seconds, 6);

            // Wait-state retry still wins over the window countdown.
            d = LogisticsCountdownPresentation.ResolveDetailCountdown(
                RouteStatus.WaitingForResources, 50.0, false, 0.0, true, 5000.0, 0.0);
            Assert.Equal(LogisticsCountdownPresentation.CountdownBranch.RechecksIn, d.Branch);

            // The 5-arg overload is byte-identical to hasNextWindow=false.
            d = LogisticsCountdownPresentation.ResolveDetailCountdown(
                RouteStatus.Active, null, true, 100.0, 0.0);
            Assert.Equal(LogisticsCountdownPresentation.CountdownBranch.NextDelivery, d.Branch);
        }

        // catches: an active pad + station route whose station-locked schedule has found no
        // launch yet reading "No run scheduled" (lock plan gap 7). The accessor still returns
        // false (no window), but hands back when the schedule scans again, and the Next cell
        // shows that on the existing recheck branch.
        [Fact]
        public void CountdownAccessor_PendingStationSchedule_ReportsTheRecheck()
        {
            // Anchor 100 s, station 1000 s, 1 s tolerance, look-ahead 8: the window [1, 9)
            // holds no admissible k (the first is k = 10), so the schedule is pending and scans
            // again at UT 200 (StationPhaseBiasTests.StrictSchedule's shape).
            var input = new StationLockScheduleInput
            {
                AnchorBiasSeconds = 0.0,
                StationPeriodSeconds = 1000.0,
                StationRelativeBiasSeconds = 0.0,
                StationGroup = StationScheduleGroup.Other,
                StationIndex = 0,
            };
            var sched = new MissionRelaunchSchedule(
                0.0, 100.0, new[] { 1000.0 }, new[] { 1.0 }, 0.0, 8, 0.0, null, input);
            Assert.True(sched.IsPendingNoLaunch);
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 0.0, spanEndUT: 50.0,
                cadenceSeconds: 100.0, phaseAnchorUT: 0.0,
                overlapCadenceSeconds: 100.0, memberWindows: null,
                relaunchSchedule: sched);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => unit;
            var route = BuildRoute();
            RouteStore.AddRoute(route);

            bool ok = RouteOrchestrator.TryComputeSecondsToNextDispatchWindow(
                route, 0.0, out double seconds, out RouteWindowBasis basis, out _,
                out double secondsToRecheck);
            Assert.False(ok);
            Assert.Equal(RouteWindowBasis.ZeroDriftSchedule, basis);
            Assert.Equal(0.0, seconds, 9);
            Assert.Equal(200.0, secondsToRecheck, 9);
            Assert.Contains(logLines, l => l.Contains("NextDispatchWindow")
                && l.Contains("no launch scheduled yet") && l.Contains("rechecks at 200"));

            var d = LogisticsCountdownPresentation.ResolveDetailCountdown(
                route.Status, route.NextEligibilityCheckUT, false, 0.0,
                ok, seconds, secondsToRecheck, 0.0);
            Assert.Equal(LogisticsCountdownPresentation.CountdownBranch.RechecksIn, d.Branch);
            Assert.Equal(200.0, d.Seconds, 9);
            Assert.Equal("Tries the held run again on Y1, D1, 00:03:20.",
                LogisticsRoutePresentation.FormatNextTooltip(
                    d.Branch, 0.0 + d.Seconds, true, false, ut => "Y1, D1, 00:03:20"));

            // Characterization: without the recheck the same route reads "No run scheduled".
            var before = LogisticsCountdownPresentation.ResolveDetailCountdown(
                route.Status, route.NextEligibilityCheckUT, false, 0.0, ok, seconds, 0.0);
            Assert.Equal(LogisticsCountdownPresentation.CountdownBranch.None, before.Branch);
            Assert.StartsWith("No run scheduled.",
                LogisticsRoutePresentation.FormatNextTooltip(
                    before.Branch, double.NaN, true, false, ut => "x"));

            // The window found: the accessor counts down to it and reports no recheck.
            ok = RouteOrchestrator.TryComputeSecondsToNextDispatchWindow(
                route, 500.0, out seconds, out basis, out _, out secondsToRecheck);
            Assert.True(ok);
            Assert.Equal(500.0, seconds, 9);
            Assert.Equal(0.0, secondsToRecheck, 9);
        }

        // The recheck branch ranks after the wait-state retry and the window, before the
        // flat dock crossing; 0 leaves every other branch as the seven-argument overload.
        [Fact]
        public void ResolveDetailCountdown_ScheduleRecheck_Precedence()
        {
            var d = LogisticsCountdownPresentation.ResolveDetailCountdown(
                RouteStatus.WaitingForResources, 50.0, false, 0.0, false, 0.0, 300.0, 0.0);
            Assert.Equal(LogisticsCountdownPresentation.CountdownBranch.RechecksIn, d.Branch);
            Assert.Equal(50.0, d.Seconds, 9);
            d = LogisticsCountdownPresentation.ResolveDetailCountdown(
                RouteStatus.Active, null, false, 0.0, true, 5000.0, 300.0, 0.0);
            Assert.Equal(LogisticsCountdownPresentation.CountdownBranch.NextWindow, d.Branch);
            d = LogisticsCountdownPresentation.ResolveDetailCountdown(
                RouteStatus.Active, null, true, 100.0, false, 0.0, 300.0, 0.0);
            Assert.Equal(LogisticsCountdownPresentation.CountdownBranch.RechecksIn, d.Branch);
            Assert.Equal(300.0, d.Seconds, 9);
            d = LogisticsCountdownPresentation.ResolveDetailCountdown(
                RouteStatus.Active, null, true, 100.0, false, 0.0, 0.0, 0.0);
            Assert.Equal(LogisticsCountdownPresentation.CountdownBranch.NextDelivery, d.Branch);
        }

        [Fact]
        public void FormatCountdownSurfaces_NextWindow()
        {
            Assert.Equal("Next launch window on Y2, D110, 03:12; arrives 1y 29d later.",
                LogisticsRoutePresentation.FormatNextLine(
                    LogisticsCountdownPresentation.CountdownBranch.NextWindow, 3720.0, true,
                    "1y 29d", ut => "Y2, D110, 03:12"));
            Assert.Equal("T- 1h 2m",
                LogisticsRoutePresentation.FormatNextCell(
                    LogisticsCountdownPresentation.CountdownBranch.NextWindow, 3720.0, true, false));
        }

        // ==================================================================
        // The Runs every line's words + basis label
        // ==================================================================

        [Fact]
        public void RunsEveryWindow_CountsWindowsOnlyOnTransfers()
        {
            Assert.Equal("window", LogisticsRoutePresentation.FormatEveryWindow(RouteWindowBasis.ReaimWindows, 1));
            Assert.Equal("2nd window", LogisticsRoutePresentation.FormatEveryWindow(RouteWindowBasis.ReaimWindows, 2));
            Assert.Equal("3rd window", LogisticsRoutePresentation.FormatEveryWindow(RouteWindowBasis.ReaimWindows, 3));
            // Sub-floor clamps to the floor.
            Assert.Equal("window", LogisticsRoutePresentation.FormatEveryWindow(RouteWindowBasis.ReaimWindows, 0));
            // On a list of launch windows N is the least time between runs: 2 can still take every window.
            Assert.Equal("window", LogisticsRoutePresentation.FormatEveryWindow(RouteWindowBasis.ZeroDriftSchedule, 2));
            // Ordinal exceptions (11th-13th, 21st).
            Assert.Equal("11th", RouteWindowBasisPresentation.Ordinal(11));
            Assert.Equal("12th", RouteWindowBasisPresentation.Ordinal(12));
            Assert.Equal("13th", RouteWindowBasisPresentation.Ordinal(13));
            Assert.Equal("21st", RouteWindowBasisPresentation.Ordinal(21));
        }

        [Fact]
        public void BasisLabel_PerBasis()
        {
            Assert.Null(RouteWindowBasisPresentation.BasisLabel(
                RouteWindowBasis.FlatInterval, "Duna"));
            Assert.Equal("(launch window schedule)", RouteWindowBasisPresentation.BasisLabel(
                RouteWindowBasis.ZeroDriftSchedule, null));
            Assert.Equal("(Duna transfer)", RouteWindowBasisPresentation.BasisLabel(
                RouteWindowBasis.ReaimWindows, "Duna"));
            Assert.Equal("(transfer windows)", RouteWindowBasisPresentation.BasisLabel(
                RouteWindowBasis.ReaimWindows, null));

            Assert.False(RouteWindowBasisPresentation.IsWindowedBasis(RouteWindowBasis.FlatInterval));
            Assert.True(RouteWindowBasisPresentation.IsWindowedBasis(RouteWindowBasis.ZeroDriftSchedule));
            Assert.True(RouteWindowBasisPresentation.IsWindowedBasis(RouteWindowBasis.ReaimWindows));
        }

        // catches: the shown time between two runs that leaves out the windows a route skips, or that
        // builds a route nobody is flying.
        [Theory]
        [InlineData(1, 3000.0)]
        [InlineData(3, 9000.0)]
        public void RunGaps_OfATransferRoute_CountTheWindowsItSkips(int multiplier, double expected)
        {
            int resolves = 0;
            var unit = RouteWindowBasisTests.BuildReaimUnit(
                spanStartUT: 0.0, spanEndUT: 300.0, synodicCadence: 3000.0, phaseAnchorUT: 1000.0);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => { resolves++; return unit; };

            Assert.True(RouteOrchestrator.TryGetRunGaps(
                BuildRoute(cadenceMultiplier: multiplier), 2000.0, out double typical, out double longest));
            Assert.Equal((expected, expected), (typical, longest));
            Assert.Equal(1, resolves);
            Assert.False(RouteOrchestrator.TryGetRunGaps(
                BuildRoute(status: RouteStatus.Paused), 2000.0, out typical, out longest));
            Assert.True(double.IsNaN(typical) && double.IsNaN(longest));
            Assert.Equal(1, resolves);
        }

        [Fact]
        public void RunGapText_SaysTheLongestOnlyWhenItIsMuchLonger()
        {
            ParsekTimeFormat.KerbinTimeOverrideForTesting = true;
            Assert.Equal("about every 2d", LogisticsRoutePresentation.FormatRunGap(43200.0, 43200.0));
            Assert.Equal("about every 2d", LogisticsRoutePresentation.FormatRunGap(43200.0, 64800.0));
            Assert.Equal("about every 2d, at times only after 5d", LogisticsRoutePresentation.FormatRunGap(43200.0, 108000.0));
            Assert.Equal("about every 2d", LogisticsRoutePresentation.FormatRunGap(43200.0, double.NaN));
            Assert.Equal("about every 2d, when its stations are in place", LogisticsRoutePresentation.FormatRunGap(43200.0, 43200.0, true));
            Assert.Null(LogisticsRoutePresentation.FormatRunGap(double.NaN, double.NaN));
            Assert.Null(LogisticsRoutePresentation.FormatRunGap(0.0, 10.0));

            Assert.Equal("about 2d, at times only after 5d", LogisticsRoutePresentation.FormatRunGap(43200.0, 108000.0, every: false));
        }

        // catches: a multiple ("2x") back in the line, which reads as twice as often (owner, 2027-01-01:
        // "Show the time only"), or the least time of a window list left out.
        [Fact]
        public void RunsEveryNote_NamesTimesOnly()
        {
            ParsekTimeFormat.KerbinTimeOverrideForTesting = true;
            Assert.Equal("(fastest: 2h 5m 10s)",
                LogisticsRoutePresentation.EveryNote(RouteWindowBasis.FlatInterval, 3, 7510.0, 22530.0, null));
            Assert.Equal(string.Empty,
                LogisticsRoutePresentation.EveryNote(RouteWindowBasis.FlatInterval, 3, double.NaN, 0.0, null));
            Assert.Equal("(about 4y 84d)",
                LogisticsRoutePresentation.EveryNote(RouteWindowBasis.ReaimWindows, 2, 7200.0, 14400.0, "about 4y 84d"));
            Assert.Equal(string.Empty,
                LogisticsRoutePresentation.EveryNote(RouteWindowBasis.ReaimWindows, 2, 7200.0, 14400.0, null));
            Assert.Equal("(about 1d)",
                LogisticsRoutePresentation.EveryNote(RouteWindowBasis.ZeroDriftSchedule, 1, 7200.0, 7200.0, "about 1d"));
            Assert.Equal("(about 1d, at least 4h 0m apart)",
                LogisticsRoutePresentation.EveryNote(RouteWindowBasis.ZeroDriftSchedule, 2, 7200.0, 14400.0, "about 1d"));
            Assert.Equal("(at least 4h 0m apart)",
                LogisticsRoutePresentation.EveryNote(RouteWindowBasis.ZeroDriftSchedule, 2, 7200.0, 14400.0, null));
        }

        [Fact]
        public void RunsEveryHover_SaysWhatAPressDoes()
        {
            ParsekTimeFormat.KerbinTimeOverrideForTesting = true;
            Assert.Equal("Time between two runs. Type numbers with y, d, h, m or s, like 2h or 1d 6h, rounded up to whole runs; anything else is not taken. - / + moves it by one run, 2h.",
                LogisticsRoutePresentation.EveryTooltip(RouteWindowBasis.FlatInterval, null, null, 7200.0));
            Assert.Equal("Runs on launch windows (Duna transfer), about every 2y. Press + to skip more windows between runs, - to skip fewer.",
                LogisticsRoutePresentation.EveryTooltip(RouteWindowBasis.ReaimWindows, "(Duna transfer)", "about every 2y", 7200.0));
            Assert.Equal("Runs on launch windows (launch window schedule). Press + for more time between runs, - for less.",
                LogisticsRoutePresentation.EveryTooltip(RouteWindowBasis.ZeroDriftSchedule, "(launch window schedule)", null, 7200.0));
        }

        // catches: a non-ghost-driving route reaching the LoopUnit resolve (the
        // accessor must gate on status like the H1 helper).
        [Fact]
        public void CountdownAccessor_NotGhostDriving_RefusesWithoutResolve()
        {
            int resolves = 0;
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => { resolves++; return null; };
            var route = BuildRoute(status: RouteStatus.Paused);
            RouteStore.AddRoute(route);

            bool ok = RouteOrchestrator.TryComputeSecondsToNextDispatchWindow(
                route, 2000.0, out _, out RouteWindowBasis basis, out _);

            Assert.False(ok);
            Assert.Equal(RouteWindowBasis.FlatInterval, basis);
            Assert.Equal(0, resolves);
        }
    }
}
