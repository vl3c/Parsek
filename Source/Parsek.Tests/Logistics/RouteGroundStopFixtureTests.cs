using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using L = Parsek.Tests.LoopedDockFlightFixTests;
using LoopUnit = Parsek.GhostPlaybackLogic.LoopUnit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The harness fixture <c>depot-route-ground-stop-derived</c> (lane LSD-15): the pad-to-station
    /// flight of <c>depot-route-recorded</c> with a stop at a depot beside the pad edited in
    /// (<c>harness/tools/build_depot_route_ground_stop_derived.py</c>). These cells hold what the
    /// lane's header predicts.
    /// </summary>
    [Collection("Sequential")]
    public class RouteGroundStopFixtureTests : IDisposable
    {
        private const string Leaf = "depot-route-ground-stop-derived";
        private const string TreeId = "c9ef80ee91b34de2b3717a4fb8bd1226";

        private readonly List<string> logLines = new List<string>();
        private readonly L.LoadedFixture fixture;

        public RouteGroundStopFixtureTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            fixture = L.Load(Leaf, TreeId);
            foreach (Recording rec in fixture.Committed)
                RecordingStore.AddCommittedInternal(rec);
            RecordingStore.CommittedTrees.Add(fixture.Tree);
            RouteOrchestrator.LoopUnitBodyInfoForTesting = fixture.Source;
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

        private const double ActivatedUT = 36200.0;
        private const double GroundDockUT = 1180.246738452149;
        private const double GroundUndockUT = 1380.246738452149;
        private const double LiftoffUT = 1420.246738452149;
        private const double StationDockUT = 17478.248634212287;
        private const uint GroundDepotPid = 90564594u;
        private const uint StationPid = 3620499050u;

        // The route as the lane makes it: the seam's create (whole flight, shortest interval), then
        // Activate.
        private Route CreateAndActivate()
        {
            RouteAnalysisResult whole = RouteAnalysisEngine.AnalyzeTree(fixture.Tree, RouteAnalysisLogMode.Quiet);
            Assert.Equal(RouteAnalysisStatus.Eligible, whole.Status);
            Route route = RouteCreationService.CreatePausedFromCandidate(
                new RouteCandidate { Tree = fixture.Tree, Analysis = whole }, "LSD15 Fuel Run",
                RouteCreationDialog.ComputeRootToUndockSpan(whole, fixture.Tree),
                Game.Modes.SANDBOX, ActivatedUT - 5.0, null).Route;
            Assert.NotNull(route);
            Assert.True(RouteOrchestrator.TryActivate(route, ActivatedUT));
            return route;
        }

        private void AssertLine(params string[] parts)
        {
            Assert.True(logLines.Any(l => parts.All(l.Contains)), "no line with: " + string.Join(" | ", parts)
                + "\n" + string.Join("\n", logLines.Where(l => l.Contains("[Route]") || l.Contains("[StationApproach]"))));
        }

        // catches: the edited ground stop not read by the route builder (one stop, or an amount or
        // a depot that is not the live rover's), which would leave lane LSD-15 without its subject.
        [Fact]
        public void EditedFlight_IsARouteOfTwoStops_TheDepotBesideThePadAndTheStation()
        {
            Route route = CreateAndActivate();
            Assert.Equal(2, route.Stops.Count);
            Assert.True(route.IsKscOrigin);
            Assert.Equal(GroundDepotPid, route.Stops[0].Endpoint.VesselPersistentId);
            Assert.True(route.Stops[0].Endpoint.IsSurface);
            Assert.Equal(100.0, route.Stops[0].DeliveryManifest["LiquidFuel"], 6);
            Assert.Equal(StationPid, route.Stops[1].Endpoint.VesselPersistentId);
            Assert.False(route.Stops[1].Endpoint.IsSurface);
            Assert.Equal(80.280352, route.Stops[1].DeliveryManifest["LiquidFuel"], 5);
            Assert.Equal(98.120435, route.Stops[1].DeliveryManifest["Oxidizer"], 5);
            Assert.True(fixture.Source.Live.ContainsKey(GroundDepotPid));
            Assert.True(fixture.Source.Live.ContainsKey(StationPid));
        }

        // catches: lane LSD-15 pinning numbers the code no longer gives. The route is created with
        // the 190 s left out, its launch is the launch of the recorded run plus 190 s, the ground
        // delivery falls 60 s into the run and the station dock at the instant of the recorded run.
        [Fact]
        public void LaneLsd15_LaunchGroundStopAndStationDock()
        {
            MissionPeriodicity.SuppressLogging = false;
            Route route = CreateAndActivate();
            Assert.True(route.HasCutRun);
            Assert.Equal(16358.002, route.TransitDuration, 3);
            Assert.Equal(16168.002, route.RunLengthSeconds, 3);
            AssertLine("Docked stay cuts: id=", " run=16358.002 cuts=1 cut=190 shortRun=16168.002 lead=1 startsLater=190 [1185.247..1375.247] kept=0");
            AssertLine("launch schedule takes the docked stay cuts (leadCuts=1 startsLater=190s recorded run 16358.002s)");
            AssertLine("Route run length: route ", " recorded=16358.00", " -> cut=16168.00", " cadence=1 site=create ");

            LoopUnit cut = RouteOrchestrator.ResolveLoopUnit(route, ActivatedUT).Value;
            Assert.True(cut.RelaunchSchedule.IsStationLocked);
            Assert.True(cut.RelaunchSchedule.CarriesStayCuts);
            double launch = cut.RelaunchSchedule.NextLaunchAfter(ActivatedUT);
            Assert.Equal(44409.10, launch, 2);
            Assert.Equal(44469.10, CrossesAt(cut, launch, GroundDockUT), 2);
            Assert.Equal(44479.10, CrossesAt(cut, launch, GroundUndockUT), 2);
            Assert.Equal(44519.10, CrossesAt(cut, launch, LiftoffUT), 2);
            Assert.Equal(66158.98, CrossesAt(cut, launch, StationDockUT), 2);
            Assert.Equal(87507.95, cut.RelaunchSchedule.NextLaunchAfter(launch), 2);

            // The same route with nothing left out.
            Mission recorded = RouteBackingMission.BuildMission(route, ActivatedUT);
            recorded.DockedStayCuts = null;
            recorded.DockedStayLeadCuts = 0;
            StationLaunchCommitment.ResetForTesting();
            LoopUnit whole = Build(recorded);
            double wasLaunch = whole.RelaunchSchedule.NextLaunchAfter(ActivatedUT);
            Assert.Equal(launch - 190.0, wasLaunch, 4);
            Assert.Equal(CrossesAt(cut, launch, StationDockUT), CrossesAt(whole, wasLaunch, StationDockUT), 3);

            // What the flight scene logs of the run's approach.
            StationLaunchCommitment.ResetForTesting();
            logLines.Clear();
            ParsekLog.ResetRateLimitsForTesting();
            LoopUnit drawn = Build(RouteBackingMission.BuildMission(route, ActivatedUT));
            Assert.Equal(StationApproachMode.LiveApproach, drawn.StationApproach.Mode);
            string dir = Environment.GetEnvironmentVariable("PARSEK_LANE_LINE_DUMP");
            if (!string.IsNullOrEmpty(dir))
                File.WriteAllLines(Path.Combine(dir, "lsd15.txt"), logLines);
            AssertLine("station approach plan: mode=LiveApproach station=3620499050 ", " dock=17478.25 ", " reanchoredFrom=station recording ", " turned round from ");
        }

        private LoopUnit Build(Mission mission)
            => MissionLoopUnitBuilder.Build(new List<Mission> { mission }, new[] { fixture.Tree },
                fixture.Committed, LoopTiming.DefaultLoopIntervalSeconds, fixture.Source,
                ParsekSettings.LandingBodyAlignmentMode, false).UnitsByOwner.Values.Single();
    }
}
