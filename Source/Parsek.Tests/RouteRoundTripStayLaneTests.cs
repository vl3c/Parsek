using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Logistics;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Lane LSD-14 (harness/scenarios/LSD-14-route-round-trip-docked-wait.toml) with no game: the
    /// supply route Station A -> Station B -> Station A over the recorded round trip
    /// `station-stay-recorded` (lane STY-0), which stayed docked at B for just under five laps on rails. Each
    /// launch picks how many of those laps it waits. Every number the lane pins is computed here
    /// from the fixture; the recordings are found by the docks' order, not by id.
    /// </summary>
    [Collection("Sequential")]
    public class RouteRoundTripStayLaneTests : IDisposable
    {
        internal const string Fixture = "station-stay-recorded";
        private const string RouteId = "14d0c4ed3a7e4b6c9f21e85a7c306b14";
        private const string RouteName = "LSD14 Ore Run";
        private const uint StationAPid = 2710512000u, StationBPid = 2710513000u;
        // The lane's activation; its save falls in the middle of the docked wait of the first run.
        private const double ActivateUT = 20760.0;
        // The lane moves Station B this far ahead on its own orbit before it creates the route. As
        // recorded B is 8 s off at the first launch, past its tolerance: the route would go on B's grid.
        private const double MoveBDeg = 1.5;
        private readonly List<string> lines = new List<string>();
        private Numbers numbers;

        public RouteRoundTripStayLaneTests()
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
            public double DockAUT, UndockAUT, DockBUT, UndockBUT, ReturnDockUT, ReturnUndockUT, SpanS;
            public double StayStartUT, StayEndUT, StayLapS, PeriodA, PeriodB;
            public long RecordedLaps;
            public string StayRow, OutLegId, ReturnLegId, ShipName;
            // The route.
            public int StopCount;
            public string Origin, Stops;
            // The first run and the one after it.
            public double LaunchUT, DestErrorS, ReturnErrorS, RunS, DockBAtUT, DockedToUT, SaveUT, ReturnDockAtUT;
            public double NextLaunchUT, NextReturnErrorS, NextRunS, NextDockBAtUT, NextDockedToUT, NextReturnDockAtUT;
            public byte Rung, NextRung;
            public string Waits, NextWaits, Approach;
            // After the save and the load inside the docked wait.
            public double LaunchAfterLoadUT, ReturnDockAfterLoadUT, NextLaunchAfterLoadUT;
            public string WaitsAfterLoad;
            // What the route did over the two runs, and what moving Station B would do.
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

        private static F.Loaded LoadLane()
        {
            string dir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), Fixture);
            Assert.True(Directory.Exists(dir), "fixture missing: " + dir);
            ConfigNode tree = Assert.Single(FixtureCorpus.ScenarioNode(dir).GetNodes("RECORDING_TREE"));
            return F.Load(Fixture, tree.GetValue("id"));
        }

        private static string N(double v) => v.ToString("F2", CultureInfo.InvariantCulture);

        private static double Period(double sma)
            => 2.0 * Math.PI * Math.Sqrt(sma * sma * sma / StationMeetingPointTests.KerbinMu);

        private static void MoveB(F.Loaded f, StationLiveOrbit from, double dDeg)
        {
            from.Elements.meanAnomalyAtEpoch += dDeg * Math.PI / 180.0;
            f.Source.Live[StationBPid] = from;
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
            Assert.True(RouteLoopClock.TryGetDockInstant(u, dockUT, cycle, launch, launch + 40000.0 + Math.Max(0.0, Extra(u, cycle)),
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

        // Both circlings of a run are paid by Station A at once, when the ship docks at B, out of
        // what the recorded tug weighs and flies with; a held run pays nothing.
        [Fact]
        public void WithCircling_StationAPaysTheFuelOnceARun()
        {
            StationLadder.CirclingEnabledForTesting = true;
            RouteCirclingFuel.DensityForTesting = name => name == "MonoPropellant" ? 0.004 : name == "ElectricCharge" ? 0.0 : 0.005;
            var asked = new HashSet<string>();
            RouteCirclingFuel.EngineForTesting = module =>
            {
                asked.Add(module.PartName + (module.Rcs ? " rcs" : ""));
                var engine = new RouteCirclingFuel.EngineFacts { VacuumIsp = 240.0, Thrust = 1.0 };
                engine.Propellants.Add(new RouteCirclingFuel.EnginePropellant { Name = "MonoPropellant", Ratio = 1.0, Density = 0.004 });
                return engine;
            };
            try
            {
                F.Loaded f = LoadLane();
                string sidecars = Path.Combine(FixtureCorpus.HarnessSavesRoot(), Fixture, "Parsek", "Recordings");
                foreach (Recording rec in f.Committed)
                    if (SnapshotSidecarCodec.TryLoad(Path.Combine(sidecars, rec.RecordingId + "_vessel.craft"), out ConfigNode craft, out _))
                        rec.VesselSnapshot = craft;
                MoveB(f, f.Source.Live[StationBPid], 50.0);
                Route route = CreateAndActivate(f);
                GhostPlaybackLogic.LoopUnit unit = Build(f, route, ActivateUT);
                double dockB = route.Stops[0].RecordedDockUT;
                LadderLaunch l = Launch(unit, 0);
                Assert.NotNull(l.Circling);
                Assert.NotNull(l.CirclingBack);

                Dictionary<string, double> fuel = RouteCirclingFuel.ForRun(route, unit, 0);
                Assert.Equal(new[] { "RCSBlock.v2 rcs" }, asked);
                double exhaust = 240.0 * RouteCirclingFuel.StandardGravity, expected = 0.0;
                foreach ((LadderCircling c, CirclingDeparture table) in new[]
                    { (l.Circling, unit.RelaunchSchedule.LadderCirclingTable), (l.CirclingBack, unit.RelaunchSchedule.LadderCirclingBackTable) })
                {
                    Assert.True(RouteCirclingFuel.TryReadShip(table, c.AtUT, out double mass, out var fired, out string why), why);
                    Assert.InRange(mass, 0.8, 1.1);
                    Assert.All(fired, m => Assert.True(m.Rcs));
                    expected += mass * (1.0 - Math.Exp(-c.DeltaV / exhaust)) / 0.004;
                }
                Assert.Equal(expected, Assert.Single(fuel, kv => kv.Key == "MonoPropellant").Value, 6);

                double dock = DockAt(unit, dockB, 0, l.LaunchUT);
                Tick(ActivateUT, dock - 5.0, dock);
                Assert.DoesNotContain(RouteEventLog.Events, e => e.Type == RouteEventType.RouteFuelDebited);
                Tick(dock - 5.0, dock + 60.0, dock);
                RouteEvent paid = Assert.Single(RouteEventLog.Events, e => e.Type == RouteEventType.RouteFuelDebited);
                Assert.Equal(expected, paid.RouteResourceManifest["MonoPropellant"], 6);
                Assert.Equal(StationAPid, paid.RouteOriginVesselPid);
                Assert.Equal(RouteEventLog.Events.Single(e => e.Type == RouteEventType.RouteDispatched).RouteCycleId, paid.RouteCycleId);
                Assert.Null(route.PendingCirclingFuel);
                Assert.False(route.CostManifest.ContainsKey("MonoPropellant")
                    && RouteEventLog.Events.Any(e => e.Type == RouteEventType.RouteCargoDebited
                        && e.RouteResourceManifest != null && e.RouteResourceManifest.ContainsKey("MonoPropellant")
                        && e.RouteResourceManifest["MonoPropellant"] > route.CostManifest["MonoPropellant"] + 1e-6));
            }
            finally
            {
                StationLadder.CirclingEnabledForTesting = null;
                RouteCirclingFuel.ResetForTesting();
            }
        }

        // Rung 3 (plan-route-catch-up-hop.md) on the recorded round trip: wherever Station B is, the
        // runs circle until it is in place, wait at it until Station A is, and meet both.
        [Theory]
        [InlineData(0.0)]
        [InlineData(10.0)]
        [InlineData(50.0)]
        [InlineData(180.0)]
        public void WithCircling_EveryRunMeetsBothStations(double degrees)
        {
            StationLadder.CirclingEnabledForTesting = true;
            try
            {
                F.Loaded f = LoadLane();
                MoveB(f, f.Source.Live[StationBPid], degrees);
                Route route = CreateAndActivate(f);
                GhostPlaybackLogic.LoopUnit unit = Build(f, route, ActivateUT);
                double dockB = route.Stops[0].RecordedDockUT, dockA = f.Tree.BranchPoints.Where(b => b.Type == BranchPointType.Dock).Max(b => b.UT);
                int circled = 0, back = 0;
                for (long c = 0; c < 4; c++)
                {
                    LadderLaunch l = Launch(unit, c);
                    string where = degrees + " cycle " + c + " " + One(l) + " [" + l.Circling + "] back [" + l.CirclingBack + "]";
                    if (l.CirclingBack != null)
                    {
                        back++;
                        Assert.InRange(l.CirclingBack.DeltaV, 0.0, 45.0);
                        Assert.True(Math.Abs(l.ReturnErrorSeconds) <= 1e-3, where);
                        Assert.True(unit.RelaunchSchedule.TryGetLaunchTiming(c, out var timing));
                        Assert.Contains(timing.Inserts, i => i.Circling && i.AtUT == l.CirclingBack.AtUT && i.Seconds == l.CirclingBack.Seconds);
                    }
                    Assert.True(l.Rung == 1 || l.Rung == 3, where);
                    circled += l.Circling != null ? 1 : 0;
                    Assert.True(Math.Abs(l.DestinationErrorSeconds) <= (l.Rung == 3 ? 1e-4 : 16.0), where);
                    Assert.True(Math.Abs(l.ReturnErrorSeconds) <= 16.5, where);
                    double circling = l.Circling?.Seconds ?? 0.0;
                    Assert.Equal(l.LaunchUT + dockB - unit.SpanStartUT + circling, DockAt(unit, dockB, c, l.LaunchUT), 1);
                    Assert.Equal(l.LaunchUT + dockA - unit.SpanStartUT + Extra(unit, c), DockAt(unit, dockA, c, l.LaunchUT), 1);
                }
                Assert.True(circled > 0);
            }
            finally
            {
                StationLadder.CirclingEnabledForTesting = null;
            }
        }

        // What the first run does when Station B is moved along its own orbit: past B's tolerance
        // the route goes on B's grid, rung 4, and past the return's its docked wait is either all
        // laps left out or hundreds more: why the lane moves B by no more than MoveBDeg.
        private static string Scan(Func<F.Loaded> load)
        {
            var text = new List<string>();
            foreach (double d in new[] { 0.0, -90.0, -45.0, -20.0, -10.0, -6.0, -4.0, -3.0, -2.0, -1.0, 0.5, 1.0, 1.5, 2.0, 2.5, 3.0, 4.0, 6.0, 10.0, 20.0, 45.0, 90.0 })
            {
                F.Loaded f = load();
                MoveB(f, f.Source.Live[StationBPid], d);
                GhostPlaybackLogic.LoopUnit u = Build(f, CreateAndActivate(f), ActivateUT);
                LadderLaunch l = Launch(u, 0), m = Launch(u, 1);
                text.Add(d.ToString("+0.#;-0.#;0", CultureInfo.InvariantCulture) + ":" + One(l) + " then " + One(m));
            }
            return string.Join(" | ", text);
        }

        private static string One(in LadderLaunch l) => "rung" + l.Rung + "," + Waits(l) + "@" + N(l.LaunchUT)
            + " B " + N(l.DestinationErrorSeconds) + " A " + N(l.ReturnErrorSeconds);

        private Numbers Compute(Func<F.Loaded> load)
        {
            ParsekLog.SuppressLogging = true;
            string scan = Scan(load);
            ParsekLog.SuppressLogging = false;
            F.Loaded f = load();
            MoveB(f, f.Source.Live[StationBPid], MoveBDeg);
            List<BranchPoint> docks = f.Tree.BranchPoints.Where(b => b.Type == BranchPointType.Dock).OrderBy(b => b.UT).ToList();
            List<BranchPoint> undocks = f.Tree.BranchPoints.Where(b => b.Type == BranchPointType.Undock).OrderBy(b => b.UT).ToList();
            Assert.Equal(new[] { StationAPid, StationBPid, StationAPid }, docks.Select(b => b.TargetVesselPersistentId));
            Assert.Equal(3, undocks.Count);

            lines.Clear();
            Route route = CreateAndActivate(f);
            GhostPlaybackLogic.LoopUnit unit = Build(f, route, ActivateUT);
            Assert.True(unit.RelaunchSchedule != null && unit.RelaunchSchedule.IsStationLadder, "not on the station ladder");
            LadderLaunch run = Launch(unit, 0), next = Launch(unit, 1);
            RouteDockedStay stay = route.StayCutPlan?.ReturnStay;
            Assert.True(stay != null, "the wait at Station B is not read");
            Numbers n = numbers = new Numbers
            {
                MoveScan = scan,
                DockAUT = docks[0].UT, UndockAUT = undocks[0].UT, DockBUT = docks[1].UT, UndockBUT = undocks[1].UT,
                ReturnDockUT = docks[2].UT, ReturnUndockUT = undocks[2].UT, SpanS = unit.SpanEndUT - unit.SpanStartUT,
                StayStartUT = stay.OnRailsStartUT, StayEndUT = stay.OnRailsEndUT, StayLapS = stay.OnRailsLapSeconds, StayRow = stay.Row,
                RecordedLaps = (long)Math.Floor((stay.OnRailsEndUT - stay.OnRailsStartUT) / stay.OnRailsLapSeconds),
                PeriodA = Period(f.Source.Live[StationAPid].Elements.semiMajorAxis),
                PeriodB = Period(f.Source.Live[StationBPid].Elements.semiMajorAxis),
                OutLegId = Leg(f, undocks[0], docks[1]).RecordingId, ReturnLegId = Leg(f, undocks[1], docks[2]).RecordingId,
                ShipName = Leg(f, undocks[1], docks[2]).VesselName,
                StopCount = route.Stops.Count,
                Origin = route.Origin.VesselPersistentId + " " + Manifest(route.CostManifest),
                Stops = string.Join(" | ", route.Stops.Select(s => s.Endpoint.VesselPersistentId + "@" + N(s.RecordedDockUT)
                    + " deliver " + Manifest(s.DeliveryManifest) + " pickup " + Manifest(s.PickupManifest))),
                LaunchUT = run.LaunchUT, Rung = run.Rung, Waits = Waits(run),
                DestErrorS = run.DestinationErrorSeconds, ReturnErrorS = run.ReturnErrorSeconds,
                NextLaunchUT = next.LaunchUT, NextRung = next.Rung, NextWaits = Waits(next), NextReturnErrorS = next.ReturnErrorSeconds,
                Approach = unit.StationApproach == null ? "none"
                    : unit.StationApproach.Mode + " meeting=" + N(unit.StationApproach.MeetingUT),
            };
            n.RunS = n.SpanS + Extra(unit, 0);
            n.NextRunS = n.SpanS + Extra(unit, 1);
            n.DockBAtUT = DockAt(unit, n.DockBUT, 0, n.LaunchUT);
            n.DockedToUT = n.DockBAtUT + (n.UndockBUT - n.DockBUT) + Extra(unit, 0);
            n.ReturnDockAtUT = DockAt(unit, n.ReturnDockUT, 0, n.LaunchUT);
            n.NextDockBAtUT = DockAt(unit, n.DockBUT, 1, n.NextLaunchUT);
            n.NextDockedToUT = n.NextDockBAtUT + (n.UndockBUT - n.DockBUT) + Extra(unit, 1);
            n.NextReturnDockAtUT = DockAt(unit, n.ReturnDockUT, 1, n.NextLaunchUT);

            // The drive: to the docked wait, a save and a player's load there, then both runs.
            double[] events = { n.LaunchUT, n.DockBAtUT, n.DockedToUT, n.ReturnDockAtUT, n.NextLaunchUT, n.NextDockBAtUT, n.NextReturnDockAtUT };
            n.SaveUT = n.DockBAtUT + 0.5 * (n.DockedToUT - n.DockBAtUT);
            Tick(ActivateUT, n.SaveUT, events);
            Assert.Equal(1, RouteEventLog.Events.Count(e => e.Type == RouteEventType.RouteCargoDelivered));
            var saved = new ConfigNode("SCENARIO");
            RouteStore.SaveRoutesTo(saved);
            F.Loaded g = load();
            MoveB(g, g.Source.Live[StationBPid], MoveBDeg);
            Install(g);
            RouteEventLog.LoadFrom(saved);
            RouteStore.LoadRoutesFrom(saved);
            Route loaded = Assert.Single(RouteStore.CommittedRoutes);
            lines.Add("---- loaded ----");
            GhostPlaybackLogic.LoopUnit again = Build(g, loaded, n.SaveUT + 1.0);
            LadderLaunch kept = Launch(again, 0);
            n.LaunchAfterLoadUT = kept.LaunchUT;
            n.WaitsAfterLoad = Waits(kept);
            n.ReturnDockAfterLoadUT = DockAt(again, n.ReturnDockUT, 0, n.SaveUT + 1.0);
            n.NextLaunchAfterLoadUT = Launch(again, 1).LaunchUT;
            Tick(n.SaveUT, n.NextReturnDockAtUT + 5.0, events);
            n.Moves = Moves();
            n.Completed = loaded.CompletedCycles;
            n.Skipped = loaded.SkippedCycles;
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
            File.WriteAllLines(Path.Combine(dir, "lsd14.txt"), text);
        }

        [Fact]
        public void LaneLsd14_RoundTrip_LeavesTheDockedLapsOut_AndKeepsItsWaitOverALoad()
        {
            Numbers n;
            try { n = Compute(LoadLane); }
            finally { Dump(numbers ?? new Numbers()); }
            AssertFlight(n);
            AssertRuns(n);
            AssertTheLaneReadsTheLaunchLine("LSD-14-route-round-trip-docked-wait.toml", lines);
        }

        /// <summary>The lane's pattern for the line of the first launch, less the marks round it, finds that line as the code writes it.</summary>
        internal static void AssertTheLaneReadsTheLaunchLine(string lane, List<string> lines)
        {
            const string launch = "Route station ladder: ";
            string pattern = Assert.Single(DepartureTurnLaneSyncTests.Patterns(DepartureTurnLaneSyncTests.ReadSpec(lane), "required"), p => p.Contains(launch));
            pattern = pattern.Substring(pattern.IndexOf(launch, StringComparison.Ordinal));
            Assert.True(lines.Any(l => Regex.IsMatch(l, pattern)), pattern + "\n" + string.Join("\n", lines.Where(l => l.Contains(launch))));
        }

        // STY-0's flight `2026-12-23_0128`, from its log.
        private static void AssertFlight(Numbers n)
        {
            Assert.InRange(n.DockAUT, 465.05, 465.25);
            Assert.InRange(n.UndockAUT, 471.4, 471.6);
            Assert.InRange(n.DockBUT, 646.93, 647.13);
            Assert.InRange(n.UndockBUT, 10445.4, 10445.6);
            Assert.InRange(n.ReturnDockUT, 12638.13, 12638.33);
            Assert.InRange(n.ReturnUndockUT, 12643.9, 12644.1);
            Assert.InRange(n.PeriodA, 1950.0, 1964.0);
            Assert.InRange(n.PeriodB, 1950.0, 1964.0);
            Assert.InRange(n.RecordedLaps, 4L, 5L);
        }

        private static void AssertRuns(Numbers n)
        {
            var ic = CultureInfo.InvariantCulture;
            // The route: 20 Ore a run out of Station A, 15 left at B, 5 brought back.
            Assert.Equal("station-return", n.StayRow);
            Assert.Equal(2, n.StopCount);
            Assert.Equal("2710512000 Ore:20", n.Origin);
            Assert.Equal("2710513000@" + N(n.DockBUT) + " deliver Ore:15 pickup - | 2710512000@" + N(n.ReturnDockUT)
                + " deliver Ore:5 pickup -", n.Stops);
            Assert.Equal(n.ReturnDockUT - n.UndockAUT, n.SpanS, 3);
            Assert.StartsWith("LiveApproach ", n.Approach);
            // The first run launches when Station A is back where the flight left it, meets both
            // stations and leaves every recorded whole lap out; so does the second.
            Assert.Equal((byte)1, n.Rung);
            Assert.Equal((byte)1, n.NextRung);
            Assert.StartsWith("DockedLaps-" + n.RecordedLaps.ToString(ic), n.Waits);
            Assert.InRange(n.DestErrorS, -6.0, 6.0);
            Assert.InRange(n.ReturnErrorS, -16.4, 16.4);
            double k = (n.LaunchUT - n.UndockAUT) / n.PeriodA;
            Assert.InRange(k - Math.Round(k), -0.005, 0.005);
            Assert.InRange(n.LaunchUT, ActivateUT, ActivateUT + n.PeriodA + 1.0);
            Assert.Equal(n.LaunchUT + n.DockBUT - n.UndockAUT, n.DockBAtUT, 1);
            Assert.True(n.DockedToUT - n.DockBAtUT > 8.0, "too short a docked wait to save in: " + N(n.DockedToUT - n.DockBAtUT));
            Assert.Equal(n.LaunchUT + n.RunS, n.ReturnDockAtUT, 1);
            // The next run has its own wait and starts after this one is back.
            Assert.StartsWith("DockedLaps-" + n.RecordedLaps.ToString(ic), n.NextWaits);
            Assert.True(n.NextLaunchUT > n.ReturnDockAtUT);
            // The save and the load inside the docked wait change nothing.
            Assert.Equal(n.Waits, n.WaitsAfterLoad);
            Assert.Equal(n.LaunchUT, n.LaunchAfterLoadUT, 6);
            Assert.Equal(n.ReturnDockAtUT, n.ReturnDockAfterLoadUT, 3);
            Assert.Equal(n.NextLaunchUT, n.NextLaunchAfterLoadUT, 3);
            // Both runs dispatch once and deliver at each of their two docks, on time.
            Assert.Equal(string.Join(" ",
                N(n.DockBAtUT) + ":Dispatched@0", N(n.DockBAtUT) + ":CargoDelivered@0", N(n.ReturnDockAtUT) + ":CargoDelivered@1",
                N(n.NextDockBAtUT) + ":Dispatched@0", N(n.NextDockBAtUT) + ":CargoDelivered@0", N(n.NextReturnDockAtUT) + ":CargoDelivered@1"), n.Moves);
            Assert.Equal(2, n.Completed);
            Assert.Equal(0, n.Skipped);
        }
    }
}
