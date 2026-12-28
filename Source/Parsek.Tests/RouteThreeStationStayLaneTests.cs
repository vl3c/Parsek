using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Lane LSD-18 (harness/scenarios/LSD-18-route-three-stations-docked-wait.toml) with no game:
    /// the supply route Station A -> Station B -> Station C over the recorded flight
    /// `station-trio-recorded` (lane STY-1), which stayed docked at B for three laps on rails. Each
    /// launch waits docked at B until C lines up for the recorded leg. Every number the lane pins
    /// is computed here from the fixture; the recordings are found by the docks' order, not by id.
    /// </summary>
    [Collection("Sequential")]
    public class RouteThreeStationStayLaneTests : IDisposable
    {
        internal const string Fixture = "station-trio-recorded";
        private const string RouteId = "18d0c4ed3a7e4b6c9f21e85a7c306b18";
        private const string RouteName = "LSD18 Ore Run";
        private const uint StationAPid = 2710512000u, StationBPid = 2710513000u, StationCPid = 2710514000u;
        private const double ActivateUT = 16870.0;
        // The lane moves Station B this far ahead and Station C this far back on their own orbits
        // before it creates the route: the first launch meets C with the shortest wait, the second
        // misses it by more than C's tolerance that way and flies one lap more on the way to C.
        private const double MoveBDeg = 1.0, MoveCDeg = -2.0;
        private readonly List<string> lines = new List<string>();
        private Numbers numbers;

        public RouteThreeStationStayLaneTests()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            ParsekLog.ResetTestOverrides();
            ResetStores();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ResetStores();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetStores()
        {
            ParsekLog.ResetRateLimitsForTesting();
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ResourceTransferability.ResetForTesting();
            RecordingStore.ResetForTesting();
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            MissionStore.ResetForTesting();
            Ledger.ResetForTesting();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteOrchestrator.PickupDebitApplierForTesting = null;
            RouteOrchestrator.InventoryPickupApplierForTesting = null;
        }

        /// <summary>What the lane pins, read or computed from the recorded round trip.</summary>
        private sealed class Numbers
        {
            // The recorded flight.
            public double DockAUT, UndockAUT, DockBUT, UndockBUT, DockCUT, UndockCUT, SpanS;
            public double StayStartUT, StayEndUT, StayLapS, PeriodA, PeriodB, PeriodC;
            public long RecordedLaps;
            public string StayRow, LegToBId, LegToCId, ShipName;
            // The route.
            public int StopCount;
            public string Origin, Stops;
            // The first run and the one after it.
            public double LaunchUT, DestErrorS, NextErrorS, RunS, DockBAtUT, DockedToUT, DockCAtUT;
            public double Launch2UT, Dest2ErrorS, Next2ErrorS, Run2S, DockB2AtUT, DockedTo2UT, DockC2AtUT;
            public byte Rung, Rung2;
            public string Waits, Waits2, Approach, ApproachC;
            // What the route did over the two runs, and what moving Station B or C would do.
            public string Moves, MoveScan;
            public int Completed, Skipped;
        }

        private sealed class OpenEnv : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = ""; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = ""; return true; }
            public bool OriginHasCargo(Route route, out string lacking, out double shortfall) { lacking = ""; shortfall = 0.0; return true; }
            public bool DestinationHasCapacity(Route route, out string full) { full = ""; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        internal static F.Loaded LoadLane()
        {
            string dir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), Fixture);
            Assert.True(Directory.Exists(dir), "fixture missing: " + dir);
            ConfigNode tree = Assert.Single(FixtureCorpus.ScenarioNode(dir).GetNodes("RECORDING_TREE"));
            return F.Load(Fixture, tree.GetValue("id"));
        }

        private static string N(double v) => v.ToString("F2", CultureInfo.InvariantCulture);

        private static double Period(double sma)
            => 2.0 * Math.PI * Math.Sqrt(sma * sma * sma / StationMeetingPointTests.KerbinMu);

        private static void Move(F.Loaded f, uint pid, double dDeg)
        {
            StationLiveOrbit from = f.Source.Live[pid];
            from.Elements.meanAnomalyAtEpoch += dDeg * Math.PI / 180.0;
            f.Source.Live[pid] = from;
        }

        private static void Install(F.Loaded f)
        {
            ResetStores();
            RouteOrchestrator.LoopUnitBodyInfoForTesting = f.Source;
            RouteOrchestrator.OriginDebitApplierForTesting = (route, ut, env, owed) =>
                new RouteOrchestrator.OriginDebitOutcome
                {
                    ActualDebited = new Dictionary<string, double>(owed.Resources),
                    OriginVesselPid = route.Origin.VesselPersistentId
                };
            RouteOrchestrator.DeliveryRowEmitterForTesting = (route, ut, env, cycleId, stop, completes) =>
                RouteEventLog.Add(new RouteEvent
                {
                    Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = route.Id,
                    RouteCycleId = cycleId, RouteStopIndex = stop
                });
            foreach (Recording rec in f.Committed)
                RecordingStore.AddCommittedInternal(rec);
            RecordingStore.CommittedTrees.Add(f.Tree);
        }

        // The ship's recording from one undock to the next dock.
        private static Recording Leg(F.Loaded f, BranchPoint undock, BranchPoint dock)
        {
            string id = undock.ChildRecordingIds.Single(dock.ParentRecordingIds.Contains);
            return f.Tree.Recordings[id];
        }

        // `RouteCommand create`, then `activate`.
        private static Route CreateAndActivate(F.Loaded f)
        {
            Install(f);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(f.Tree, RouteAnalysisLogMode.Quiet);
            Assert.True(analysis.IsEligible, "the round trip builds no route: " + analysis.Status);
            Route route = RouteBuilder.BuildRoute(analysis, f.Tree,
                new RouteBuilder.RouteCreationInputs { Name = RouteName, DispatchIntervalSeconds = 1.0 },
                Game.Modes.SANDBOX, () => RouteId, RouteStatus.Paused, allowIntervalBelowTransit: true).Route;
            Assert.NotNull(route);
            RouteStore.AddRoute(route);
            Assert.True(RouteOrchestrator.TryActivate(route, ActivateUT));
            return route;
        }

        private static GhostPlaybackLogic.LoopUnit Build(F.Loaded f, Route route, double ut)
            => Assert.Single(MissionLoopUnitBuilder.Build(
                new List<Mission> { RouteBackingMission.BuildMission(route, ut) },
                new[] { f.Tree }, f.Committed, 30.0, f.Source).UnitsByOwner.Values);

        private static LadderLaunch Launch(GhostPlaybackLogic.LoopUnit u, long cycle)
        {
            Assert.True(u.RelaunchSchedule.TryGetLadderLaunch(cycle, out LadderLaunch l), "no launch " + cycle);
            return l;
        }

        private static string Waits(in LadderLaunch l) => l.Later == null || l.Later.Length == 0 ? "none"
            : string.Join(" ", l.Later.Select(w => w.Kind + (w.Steps < 0 ? "" : "+") + w.Steps.ToString(CultureInfo.InvariantCulture)));

        private static double DockAt(GhostPlaybackLogic.LoopUnit u, double dockUT, long cycle, double launch)
        {
            Assert.True(RouteLoopClock.TryGetDockInstant(u, dockUT, cycle, launch, launch + 40000.0,
                out double at, out _, out DockInstantRefusal why), "no dock instant for " + N(dockUT) + ": " + why
                + " span=" + N(u.SpanStartUT) + ".." + N(u.SpanEndUT));
            return at;
        }

        private static double Extra(GhostPlaybackLogic.LoopUnit u, long cycle) => u.RelaunchSchedule.LadderExtraSeconds(cycle);

        private static void Tick(double from, double to, params double[] events)
        {
            double ut = from;
            while (ut < to)
            {
                ut += events.Any(e => Math.Abs(e - ut) < 25.0) ? 1.0 : 20.0;
                RouteOrchestrator.Tick(ut, new OpenEnv());
            }
        }

        private static string Moves() => string.Join(" ", RouteEventLog.Events
            .Where(e => e.Type == RouteEventType.RouteDispatched || e.Type == RouteEventType.RouteCargoDelivered)
            .Select(e => N(e.RunUT) + ":" + e.Type.ToString().Replace("Route", "") + "@" + e.RouteStopIndex));

        // What the first two runs do when Station B or Station C is moved along its own orbit.
        private static string Scan(Func<F.Loaded> load)
        {
            var text = new List<string>();
            foreach (double b in new[] { 0.0, 1.0 })
                foreach (double c in new[] { 0.0, -45.0, -10.0, -3.0, -2.2, -2.1, -2.0, -1.9, -1.8, 2.0, 5.0 })
                {
                    F.Loaded f = load();
                    Move(f, StationBPid, b);
                    Move(f, StationCPid, c);
                    GhostPlaybackLogic.LoopUnit u = Build(f, CreateAndActivate(f), ActivateUT);
                    text.Add("B" + N(b) + " C" + N(c) + ": " + One(u, 0) + " then " + One(u, 1));
                }
            return string.Join(" | ", text);
        }

        private static string One(GhostPlaybackLogic.LoopUnit u, long cycle)
            => !u.RelaunchSchedule.TryGetLadderLaunch(cycle, out LadderLaunch l) ? "no launch"
                : "rung" + l.Rung + "," + Waits(l) + "@" + N(l.LaunchUT)
                    + " B " + N(l.DestinationErrorSeconds) + " C " + N(l.NextErrorSeconds);

        private Numbers Compute(Func<F.Loaded> load)
        {
            ParsekLog.SuppressLogging = true;
            string scan = Scan(load);
            ParsekLog.SuppressLogging = false;
            F.Loaded f = load();
            Move(f, StationBPid, MoveBDeg);
            Move(f, StationCPid, MoveCDeg);
            List<BranchPoint> docks = f.Tree.BranchPoints.Where(b => b.Type == BranchPointType.Dock).OrderBy(b => b.UT).ToList();
            List<BranchPoint> undocks = f.Tree.BranchPoints.Where(b => b.Type == BranchPointType.Undock).OrderBy(b => b.UT).ToList();
            Assert.Equal(new[] { StationAPid, StationBPid, StationCPid }, docks.Select(b => b.TargetVesselPersistentId));
            Assert.Equal(3, undocks.Count);

            lines.Clear();
            Route route = CreateAndActivate(f);
            GhostPlaybackLogic.LoopUnit unit = Build(f, route, ActivateUT);
            Assert.True(unit.RelaunchSchedule != null && unit.RelaunchSchedule.IsStationLadder, "not on the station ladder");
            LadderLaunch run = Launch(unit, 0), next = Launch(unit, 1);
            RouteDockedStay stay = route.StayCutPlan?.NextStay;
            Assert.True(stay != null, "the wait at Station B is not read");
            Numbers n = numbers = new Numbers
            {
                MoveScan = scan,
                DockAUT = docks[0].UT, UndockAUT = undocks[0].UT, DockBUT = docks[1].UT, UndockBUT = undocks[1].UT,
                DockCUT = docks[2].UT, UndockCUT = undocks[2].UT, SpanS = unit.SpanEndUT - unit.SpanStartUT,
                StayStartUT = stay.OnRailsStartUT, StayEndUT = stay.OnRailsEndUT, StayLapS = stay.OnRailsLapSeconds, StayRow = stay.Row,
                RecordedLaps = (long)Math.Floor((stay.OnRailsEndUT - stay.OnRailsStartUT) / stay.OnRailsLapSeconds),
                PeriodA = Period(f.Source.Live[StationAPid].Elements.semiMajorAxis),
                PeriodB = Period(f.Source.Live[StationBPid].Elements.semiMajorAxis),
                PeriodC = Period(f.Source.Live[StationCPid].Elements.semiMajorAxis),
                LegToBId = Leg(f, undocks[0], docks[1]).RecordingId, LegToCId = Leg(f, undocks[1], docks[2]).RecordingId,
                ShipName = Leg(f, undocks[1], docks[2]).VesselName,
                StopCount = route.Stops.Count,
                Origin = route.Origin.VesselPersistentId + " " + Manifest(route.CostManifest),
                Stops = string.Join(" | ", route.Stops.Select(s => s.Endpoint.VesselPersistentId + "@" + N(s.RecordedDockUT)
                    + " deliver " + Manifest(s.DeliveryManifest) + " pickup " + Manifest(s.PickupManifest))),
                LaunchUT = run.LaunchUT, Rung = run.Rung, Waits = Waits(run),
                DestErrorS = run.DestinationErrorSeconds, NextErrorS = run.NextErrorSeconds,
                Launch2UT = next.LaunchUT, Rung2 = next.Rung, Waits2 = Waits(next),
                Dest2ErrorS = next.DestinationErrorSeconds, Next2ErrorS = next.NextErrorSeconds,
                Approach = unit.StationApproach == null ? "none"
                    : unit.StationApproach.Mode + " meeting=" + N(unit.StationApproach.MeetingUT),
                ApproachC = unit.StationApproach?.Next == null ? "none"
                    : unit.StationApproach.Next.Mode + " meeting=" + N(unit.StationApproach.Next.MeetingUT)
                        + " dock=" + N(unit.StationApproach.Next.DockUT) + " station=" + unit.StationApproach.Next.StationPid,
            };
            n.RunS = n.SpanS + Extra(unit, 0);
            n.Run2S = n.SpanS + Extra(unit, 1);
            n.DockBAtUT = DockAt(unit, n.DockBUT, 0, n.LaunchUT);
            n.DockedToUT = n.DockBAtUT + (n.UndockBUT - n.DockBUT) + Extra(unit, 0);
            n.DockCAtUT = DockAt(unit, n.DockCUT, 0, n.LaunchUT);
            n.DockB2AtUT = DockAt(unit, n.DockBUT, 1, n.Launch2UT);
            n.DockedTo2UT = n.DockB2AtUT + (n.UndockBUT - n.DockBUT) + Extra(unit, 1);
            n.DockC2AtUT = DockAt(unit, n.DockCUT, 1, n.Launch2UT);

            // The drive: both runs in one stretch.
            Tick(ActivateUT, n.DockC2AtUT + 5.0, n.LaunchUT, n.DockBAtUT, n.DockedToUT, n.DockCAtUT,
                n.Launch2UT, n.DockB2AtUT, n.DockC2AtUT);
            n.Moves = Moves();
            n.Completed = route.CompletedCycles;
            n.Skipped = route.SkippedCycles;
            return n;
        }

        private static string Manifest(Dictionary<string, double> m) => m == null || m.Count == 0 ? "-"
            : string.Join(",", m.OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => x.Key + ":" + x.Value.ToString("0.###", CultureInfo.InvariantCulture)));

        // PARSEK_LANE_LINE_DUMP=<folder> writes the numbers and every log line of the drive, to
        // pin the lane from.
        private void Dump(Numbers n)
        {
            string dir = Environment.GetEnvironmentVariable("PARSEK_LANE_LINE_DUMP");
            if (string.IsNullOrEmpty(dir))
                return;
            var text = typeof(Numbers).GetFields().OrderBy(x => x.Name, StringComparer.Ordinal).Select(x => x.Name + " = "
                + Convert.ToString(x.GetValue(n), CultureInfo.InvariantCulture)).ToList();
            text.Add("");
            text.AddRange(lines);
            File.WriteAllLines(Path.Combine(dir, "lsd18.txt"), text);
        }

        [Fact]
        public void LaneLsd18_ThreeStations_WaitsDockedAtB_UntilCLinesUp()
        {
            Numbers n;
            try { n = Compute(LoadLane); }
            finally { Dump(numbers ?? new Numbers()); }
            RouteRoundTripStayLaneTests.AssertTheLaneReadsTheLaunchLine("LSD-18-route-three-stations-docked-wait.toml", lines);

            // The recording: A at 465.09, B at 646.25 for just under three laps on rails, C at 8806.99.
            Assert.InRange(n.UndockAUT, 471.5, 471.7);
            Assert.InRange(n.DockBUT, 646.2, 646.3);
            Assert.InRange(n.UndockBUT, 6530.4, 6530.6);
            Assert.InRange(n.DockCUT, 8806.9, 8807.1);
            Assert.Equal(2L, n.RecordedLaps);
            Assert.Equal("LSD5 Tug", n.ShipName);

            // The route: 20 Ore out of A, 15 to B, 5 to C, closing on both live stations.
            Assert.Equal(2, n.StopCount);
            Assert.Equal("2710512000 Ore:20", n.Origin);
            Assert.Equal("2710513000@" + N(n.DockBUT) + " deliver Ore:15 pickup - | 2710514000@" + N(n.DockCUT)
                + " deliver Ore:5 pickup -", n.Stops);
            Assert.StartsWith("LiveApproach ", n.Approach);
            Assert.StartsWith("LiveApproach ", n.ApproachC);
            // Neither dock is taken for a dock back at its own station (the flight of 2026-12-26_0230).
            Assert.DoesNotContain(lines, l => l.Contains("no approach at the later dock"));

            // Both runs launch on Station A's lap with B and C inside their tolerances (5.63 s and
            // 16.31 s). The second would miss C with the first one's wait and flies one lap more.
            Assert.Equal((byte)1, n.Rung);
            Assert.Equal((byte)1, n.Rung2);
            Assert.Equal("DockedLaps-2", n.Waits);
            Assert.Equal("DockedLaps-2 CoastLaps+1", n.Waits2);
            Assert.InRange(n.DestErrorS, -5.63, 5.63);
            Assert.InRange(n.Dest2ErrorS, -5.63, 5.63);
            Assert.InRange(n.NextErrorS, -16.31, 16.31);
            Assert.InRange(n.Next2ErrorS, -16.31, 16.31);
            double laps = (n.LaunchUT - n.UndockAUT) / n.PeriodA;
            Assert.InRange(laps - Math.Round(laps), -0.005, 0.005);
            Assert.Equal(n.LaunchUT + n.DockBUT - n.UndockAUT, n.DockBAtUT, 1);
            Assert.Equal(n.DockedToUT + n.DockCUT - n.UndockBUT, n.DockCAtUT, 1);
            Assert.Equal(n.LaunchUT + n.RunS, n.DockCAtUT, 1);
            Assert.True(n.Launch2UT > n.DockCAtUT);
            Assert.Equal(n.Launch2UT + n.Run2S, n.DockC2AtUT, 1);

            // Each stop is served once per run, at its dock.
            Assert.Equal(string.Join(" ",
                N(n.DockBAtUT) + ":Dispatched@0", N(n.DockBAtUT) + ":CargoDelivered@0", N(n.DockCAtUT) + ":CargoDelivered@1",
                N(n.DockB2AtUT) + ":Dispatched@0", N(n.DockB2AtUT) + ":CargoDelivered@0", N(n.DockC2AtUT) + ":CargoDelivered@1"), n.Moves);
            Assert.Equal(2, n.Completed);
            Assert.Equal(0, n.Skipped);
        }
    }
}
