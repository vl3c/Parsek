using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using F = Parsek.Tests.DockBranchStationConstraintTests;
using L = Parsek.Tests.LoopedDockFlightFixTests;
using LoopUnit = Parsek.GhostPlaybackLogic.LoopUnit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// A supply route that waits docked at a depot on the ground and then flies to an orbiting
    /// station (plan-one-wait-schedule.md 4.5): the committed <c>depot-route-recorded</c> run (pad to
    /// Depot, timed to it) with 300 s on the pad put before its liftoff, 200 s of them docked.
    /// </summary>
    [Collection("Sequential")]
    public class RouteLeadStayTests : IDisposable
    {
        private const string Leaf = "depot-route-recorded";
        private const string TreeId = "c9ef80ee91b34de2b3717a4fb8bd1226";
        private const string LaunchId = "44129e52aec64f08b25cdd3ca22ea34d";
        private const double Stay = 200.0;
        private const double Left = Stay - RouteStayCuts.GroundPauseSecondsPerStop;

        private readonly List<string> logLines = new List<string>();
        private readonly L.LoadedFixture fixture;
        private readonly Route route;
        private readonly double groundDockUT;
        private readonly double depotDockUT;

        public RouteLeadStayTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            fixture = L.Load(Leaf, TreeId);
            ConfigNode root = ConfigNode.Load(Path.Combine(F.FixtureDir(Leaf), "persistent.sfs"));
            route = Route.DeserializeFrom(
                F.FindNodeWithChild(root, "ROUTES").GetNode("ROUTES").GetNode("ROUTE"));
            foreach (Recording rec in fixture.Committed)
                RecordingStore.AddCommittedInternal(rec);
            RecordingStore.CommittedTrees.Add(fixture.Tree);
            RouteOrchestrator.LoopUnitBodyInfoForTesting = fixture.Source;
            depotDockUT = route.RecordedDockUT;
            groundDockUT = PutTheGroundStopBeforeTheLaunch();
            RouteStore.AddRoute(route);
        }

        public void Dispose()
        {
            Reset();
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            GhostPlaybackLogic.ResetForTesting();
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            MissionStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            StationLockMemo.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        private double PutTheGroundStopBeforeTheLaunch()
        {
            const double before = 300.0;
            Recording launch = fixture.Tree.Recordings[LaunchId];
            double from = launch.StartUT - before;
            double to = launch.StartUT;
            TrajectoryPoint first = launch.Points[0];
            var frames = new List<TrajectoryPoint>();
            for (double ut = from; ut < to - 0.5; ut += 10.0)
            {
                TrajectoryPoint p = first;
                p.ut = ut;
                frames.Add(p);
            }
            launch.Points.InsertRange(0, frames);
            launch.TrackSections.Insert(0, new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary, referenceFrame = ReferenceFrame.Absolute,
                startUT = from, endUT = to, frames = new List<TrajectoryPoint>(frames),
            });
            launch.ExplicitStartUT = from;
            var depot = new RouteEndpoint
            {
                VesselPersistentId = 4242u, RootPartUId = 4243u, BodyName = "Kerbin", IsSurface = true,
            };
            launch.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                new RouteConnectionWindow
                {
                    WindowId = "ground-depot", DockUT = from + 60.0, UndockUT = from + 60.0 + Stay,
                    TransferKind = RouteConnectionKind.DockingPort, EndpointAtDock = depot,
                },
            };
            route.TransitDuration += before;
            route.DispatchInterval = route.TransitDuration;
            route.DispatchWindowEpochUT -= before;
            route.Stops[0].RecordedDockUT = depotDockUT;
            route.Stops.Insert(0, new RouteStop { Endpoint = depot, RecordedDockUT = from + 60.0 });
            route.PauseAfterCurrentCycle = false;
            return from + 60.0;
        }

        private LoopUnit Unit(double ut)
        {
            LoopUnit? unit = RouteOrchestrator.ResolveLoopUnit(route, ut);
            if (!unit.HasValue)
                throw new InvalidOperationException("no loop unit:\n" + string.Join("\n",
                    logLines.Where(l => l.Contains("[Route]") || l.Contains("[Mission]") || l.Contains("[MissionPeriodicity]"))));
            return unit.Value;
        }

        private void AssertSwitched()
        {
            if (!route.HasCutRun)
                throw new InvalidOperationException("not switched:\n" + string.Join("\n",
                    logLines.Where(l => l.Contains("[Route]") || l.Contains("[Mission]") || l.Contains("[MissionPeriodicity]"))));
        }

        // The UT the clock crosses the recorded instant `eventUT` of the run launched at `launch`.
        private static double CrossesAt(LoopUnit unit, double launch, double eventUT)
        {
            double lo = launch;
            double hi = launch + (unit.SpanEndUT - unit.SpanStartUT) * 3.0;
            for (int i = 0; i < 80; i++)
            {
                double mid = 0.5 * (lo + hi);
                RouteLoopClock.TryGetRouteLoopState(unit, mid, out double loopUT, out _, out bool parked);
                if (parked || loopUT >= eventUT)
                    hi = mid;
                else
                    lo = mid;
            }
            return hi;
        }

        // catches: the wait at a depot on the ground kept because the run then flies to a station,
        // the flight or the meeting moved by leaving it out, or the run length, the interval and the
        // next launch not following.
        [Fact]
        public void PausedRoute_LeavesTheGroundWaitOut_AndMeetsTheStationAtTheSameInstant()
        {
            route.Status = RouteStatus.Paused;
            double ut = fixture.SaveUT;
            LoopUnit whole = Unit(ut);
            Assert.NotNull(whole.RelaunchSchedule);
            Assert.True(whole.RelaunchSchedule.IsStationLocked);
            RouteDockedStay stay = Assert.Single(route.StayCutPlan.CutStays);
            Assert.Equal(RouteDockedStays.RowLandedLead, stay.Row);
            Assert.Equal(1, route.StayCutPlan.LeadCuts);

            RouteStaySwitch.AfterTick(new[] { route }, ut);

            AssertSwitched();
            Assert.Equal(route.TransitDuration - Left, route.RunLengthSeconds, 6);
            Assert.Equal(route.RunLengthSeconds, route.DispatchInterval, 6);
            Assert.Contains(logLines, l => l.Contains("launch schedule takes the docked stay cuts (leadCuts=1"));
            LoopUnit cut = Unit(ut);
            Assert.True(cut.RelaunchSchedule.CarriesStayCuts);
            Assert.Null(cut.LoiterCuts);
            double wasLaunch = 0.0, launch = 0.0;
            for (int i = 0; i < 10; i++)
            {
                wasLaunch = whole.RelaunchSchedule.NextLaunchAfter(wasLaunch);
                launch = cut.RelaunchSchedule.NextLaunchAfter(launch);
                Assert.Equal(wasLaunch + Left, launch, 5);
                Assert.Equal(60.0, CrossesAt(cut, launch, groundDockUT) - launch, 5);
                Assert.Equal(CrossesAt(whole, wasLaunch, depotDockUT), CrossesAt(cut, launch, depotDockUT), 4);
                Assert.Equal(CrossesAt(whole, wasLaunch, depotDockUT - 9000.0),
                    CrossesAt(cut, launch, depotDockUT - 9000.0), 4);
            }
        }

        // catches: a loaded paused route whose row shows N times its run length until it is activated, or the
        // gap of the old "every N loops" after a new one.
        [Fact]
        public void PausedRoute_ShowsItsWindowsAfterATick_AndTheGapOfItsNewCadence()
        {
            route.Status = RouteStatus.Paused;
            double ut = fixture.SaveUT;
            RouteStaySwitch.AfterTick(new[] { route }, ut);
            Assert.False(RouteOrchestrator.TryComputeSecondsToNextDispatchWindow(
                route, ut, out _, out RouteWindowBasis basis, out _));
            Assert.True(RouteWindowBasisPresentation.IsWindowedBasis(basis));
            Assert.True(RouteOrchestrator.TryGetRunGaps(route, ut, out double once, out _));

            // No tick in between: the player reads the line right after the click.
            Assert.True(RouteCadence.ApplyMultiplier(route, 40, ut));
            Assert.True(RouteOrchestrator.TryGetRunGaps(route, ut, out double fortieth, out _));
            Assert.True(fortieth > 2.0 * once, $"{once} {fortieth}");
            route.Status = RouteStatus.Active;
            Assert.True(RouteOrchestrator.TryGetRunGaps(route, ut, out double active, out _));
            Assert.Equal(active, fortieth);
        }

        // catches: the unit asked for once more per tick (a whole signature each time), above all on the
        // many routes that leave nothing out.
        [Fact]
        public void ATick_AsksForTheUnitOnceAtMost()
        {
            route.Status = RouteStatus.Active;
            LoopUnit unit = Unit(fixture.SaveUT);
            int asked = 0;
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => { asked++; return unit; };

            RouteStaySwitch.AfterTick(new[] { route }, unit.RelaunchSchedule.FirstLaunchUT + 10.0);
            Assert.Equal(1, asked);
            Assert.False(route.HasCutRun);

            route.StayCutPlan = new RouteStayCutPlan();
            RouteStaySwitch.AfterTick(new[] { route }, unit.RelaunchSchedule.FirstLaunchUT + 10.0);
            Assert.Equal(1, asked);
        }

        // catches: a route timed to a launch window switched in the middle of a run (the run under
        // way would vanish), or not once it is parked, or its next launch lost.
        [Fact]
        public void RunningRoute_SwitchesOnlyParkedBetweenRuns()
        {
            route.Status = RouteStatus.Active;
            LoopUnit whole = Unit(fixture.SaveUT);
            double launch = whole.RelaunchSchedule.FirstLaunchUT;
            double next = whole.RelaunchSchedule.NextLaunchAfter(launch);
            Assert.True(next > launch + route.TransitDuration + 100.0);
            RouteStaySwitch.AfterTick(new[] { route }, launch + 10.0);
            Assert.False(route.HasCutRun);
            RouteStaySwitch.AfterTick(new[] { route }, launch + 5000.0);
            Assert.False(route.HasCutRun);
            Assert.Contains(logLines, l => l.Contains("waits (") && l.Contains("to move from recorded="));

            // The run's windows are flown: nothing is owed.
            foreach (RouteStop stop in route.Stops)
                stop.LastFiredCycleIndex = 0;
            route.LastObservedLoopCycleIndex = 0;
            RouteStaySwitch.AfterTick(new[] { route }, launch + 5000.0);
            Assert.False(route.HasCutRun);
            // Just before the next launch: this launch flies more laps than the recording.
            double parked = next - 50.0;
            RouteStaySwitch.AfterTick(new[] { route }, parked);
            AssertSwitched();
            Assert.Equal(next + Left, Unit(parked).RelaunchSchedule.FirstLaunchUT, 5);
        }

        // catches: the route that has not flown yet losing the launch it announced.
        [Fact]
        public void RouteBeforeItsFirstRun_Switches_AndKeepsItsWindow()
        {
            route.Status = RouteStatus.Active;
            route.LastObservedLoopCycleIndex = -1;
            LoopUnit whole = Unit(fixture.SaveUT);
            double launch = whole.RelaunchSchedule.FirstLaunchUT;
            RouteStaySwitch.AfterTick(new[] { route }, launch - 100.0);
            AssertSwitched();
            Assert.Equal(launch + Left, Unit(launch - 100.0).RelaunchSchedule.FirstLaunchUT, 5);
        }

        // catches: the Trim window promising the recorded wait of a route that will leave it out, a
        // station reading or an announced launch left behind by the window, or a run to another planet
        // or one that starts at a station shown as cut.
        [Theory]
        [InlineData("Kerbin", true, true)]
        [InlineData("Mun", true, true)]
        [InlineData("Duna", true, false)]
        [InlineData("Kerbin", false, false)]
        public void TrimWindow_ReadsATimedRunOffThePlan(string stationBody, bool startsOnTheGround, bool cut)
        {
            Unit(fixture.SaveUT);
            route.Status = RouteStatus.Paused;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = new RouteStaySwitchTests.Bodies { MunOfKerbin = true };
            route.IsKscOrigin = startsOnTheGround;
            RouteEndpoint origin = route.Origin;
            origin.IsSurface = startsOnTheGround;
            route.Origin = origin;
            RouteEndpoint station = route.Stops[1].Endpoint;
            station.BodyName = stationBody;
            route.Stops[1].Endpoint = station;
            Assert.Equal(cut, RouteTrimService.TimedRunTakesCuts(route, route.StayCutPlan));
        }

        // catches: a switched route whose station can no longer be read, whose clock then runs
        // without a pause, counting the short run for ever.
        [Fact]
        public void SwitchedRoute_WhoseStationIsUnread_CountsTheRecordedRunAgain()
        {
            route.Status = RouteStatus.Paused;
            RouteStaySwitch.AfterTick(new[] { route }, fixture.SaveUT);
            AssertSwitched();
            route.Status = RouteStatus.Active;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = new RouteStaySwitchTests.Bodies { MunOfKerbin = true };
            LoopUnit flat = Unit(fixture.SaveUT);
            Assert.Null(flat.RelaunchSchedule);
            Assert.False(GhostPlaybackLogic.CarriesStaticCuts(flat));
            // Seen in one run, it goes back at the start of the next.
            foreach (double ut in new[] { flat.PhaseAnchorUT + 500.0, flat.PhaseAnchorUT + flat.CadenceSeconds + 10.0 })
            {
                RouteLoopClock.TryGetRouteLoopState(Unit(ut), ut, out _, out long cycle, out _);
                foreach (RouteStop stop in route.Stops)
                    stop.LastFiredCycleIndex = cycle;
                route.LastObservedLoopCycleIndex = cycle;
                RouteStaySwitch.AfterTick(new[] { route }, ut);
            }
            Assert.False(route.HasCutRun);
            Assert.Equal(route.TransitDuration, route.DispatchInterval, 6);
        }

        // catches: the cuts given up between two loads, or a route whose wait is not left out any
        // more still counting the short run.
        [Fact]
        public void SwitchedRoute_WhoseWaitIsReadAsMoved_PlaysTheRecordedRunAgain()
        {
            route.Status = RouteStatus.Paused;
            RouteStaySwitch.AfterTick(new[] { route }, fixture.SaveUT);
            Assert.True(route.HasCutRun);
            Recording launch = fixture.Tree.Recordings[LaunchId];
            launch.RouteConnectionWindows[0].EndpointAtDock = null;
            RouteBackingMission.ClearStayCutPlan(route);
            route.StaySwitch = null;
            RouteStaySwitch.AfterTick(new[] { route }, fixture.SaveUT + 1.0);
            Assert.False(route.HasCutRun);
            Assert.Equal(route.TransitDuration, route.DispatchInterval, 6);
            Assert.False(Unit(fixture.SaveUT + 1.0).RelaunchSchedule.CarriesStayCuts);
        }
    }
}
