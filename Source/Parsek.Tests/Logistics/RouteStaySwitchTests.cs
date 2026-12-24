using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;
using LoopUnit = Parsek.GhostPlaybackLogic.LoopUnit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// A supply route moving to the run without its docked wait (<see cref="RouteStaySwitch"/>,
    /// plan-route-instant-docks.md 9.2, rulings O1 and O8), on the committed ground relay
    /// <c>rover-relay-c-recorded</c> and the live loop unit: recorded run 162.74 s with docks 44.38
    /// and 162.74 s after a launch, cut run 116.02 s with docks 44.38 and 116.02 s after it.
    /// </summary>
    [Collection("Sequential")]
    public partial class RouteStaySwitchTests : IDisposable
    {
        private const double Recorded = 162.74;
        private const double Cut = 116.02;
        private const double FirstDock = 44.38;
        private const double Anchor = 5000.0;

        private readonly List<string> logLines = new List<string>();

        public RouteStaySwitchTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostPlaybackLogic.ResetForTesting();
            ResourceTransferability.ResetForTesting();
            RecordingStore.ResetForTesting();
            RouteStore.ResetForTesting();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            RouteEventLog.ResetForTesting();
            MissionStore.ResetForTesting();
            Ledger.ResetForTesting();
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = new Bodies();
            RouteOrchestrator.DeliveryRowEmitterForTesting = (route, ut, env, cycleId, stop, bump) =>
                RouteEventLog.Add(new RouteEvent
                {
                    Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = route.Id,
                    RouteCycleId = cycleId, RouteStopIndex = stop
                });
        }

        public void Dispose()
        {
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            Ledger.ResetForTesting();
            MissionStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            ResourceTransferability.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        internal sealed class Bodies : IBodyInfo
        {
            public double KerbinRadius = 600000.0;
            public bool RadiusThrows;
            public double RotationPeriod(string body) => body == "Kerbin" ? 21549.425 : double.NaN;
            public double OrbitPeriod(string body) => double.NaN;
            public bool MunOfKerbin;
            public string ReferenceBodyName(string body) =>
                !MunOfKerbin ? null : body == "Mun" ? "Kerbin" : body == "Kerbin" || body == "Duna" ? "Sun" : null;
            public double SoiRadius(string body) => 8.4e7;
            public double Radius(string body)
            {
                if (RadiusThrows)
                    throw new InvalidOperationException("no body list");
                return KerbinRadius;
            }
            public double OrbitalVelocity(string body) => 9285.0;
            public double GravParameter(string body) => 3.5316e12;
            public bool TryGetVesselOrbit(uint pid, string guid, out double period, out string body)
            {
                period = double.NaN;
                body = null;
                return false;
            }
        }

        private sealed class OpenEnv : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = ""; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = ""; return true; }
            public bool CargoAtOrigin = true;
            public bool OriginHasCargo(Route route, out string lacking, out double shortfall)
            {
                lacking = CargoAtOrigin ? "" : "LiquidFuel";
                shortfall = CargoAtOrigin ? 0.0 : 100.0;
                return CargoAtOrigin;
            }
            public bool DestinationHasCapacity(Route route, out string full) { full = ""; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        private static readonly OpenEnv Env = new OpenEnv();

        /// <summary>The relay's tree committed and its route stored, as a save written before the
        /// docked wait was left out holds it.</summary>
        private static Route StoreRelay(RouteStatus status, int cadence = 1, Action<RecordingTree> change = null)
        {
            RecordingTree tree = StructureListBdockFixtureTests.LoadFixtureTrees("rover-relay-c-recorded", -1)
                .Single(t => t.Id == RoverRelayCOracleTests.TreeId);
            change?.Invoke(tree);
            foreach (Recording rec in tree.Recordings.Values)
                RecordingStore.AddCommittedInternal(rec);
            RecordingStore.CommittedTrees.Add(tree);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Route route = RouteBuilder.BuildRoute(analysis, tree, RouteTrimTests.Inputs(cadence * Recorded),
                Game.Modes.SANDBOX, idFactory: () => "relay-c", initialStatus: status,
                allowIntervalBelowTransit: true).Route;
            Assert.NotNull(route);
            Assert.Equal(Recorded, route.TransitDuration, 3);
            Assert.False(route.HasCutRun);
            route.CadenceMultiplier = cadence;
            route.DispatchInterval = cadence * route.TransitDuration;
            route.LoopAnchorUT = Anchor;
            RouteStore.AddRoute(route);
            return route;
        }

        private static void Tick(double from, double to, double step = 1.0)
        {
            for (double ut = from; ut <= to + 1e-9; ut += step)
                RouteOrchestrator.Tick(ut, Env);
        }

        // The windows flown: a run is dispatched at its first dock (the pickup at B, stop 0) and
        // delivers at its second (A, stop 1).
        private static List<RouteEvent> Windows()
        {
            return RouteEventLog.Events.Where(e => e.Type == RouteEventType.RouteDispatched
                || e.Type == RouteEventType.RouteCargoDelivered).ToList();
        }

        private static int StopOf(RouteEvent e)
        {
            return e.Type == RouteEventType.RouteDispatched ? 0 : e.RouteStopIndex;
        }

        // The instants the flown windows belong to, rounded to 0.01 s.
        private static string Flown()
        {
            return string.Join(" ", Windows().Select(e =>
                StopOf(e) + "@" + e.RunUT.ToString("0.00", CultureInfo.InvariantCulture)));
        }

        private static string Expected(params double[] stopZeroThenOne)
        {
            return string.Join(" ", stopZeroThenOne.Select((ut, i) =>
                (i % 2) + "@" + ut.ToString("0.00", CultureInfo.InvariantCulture)));
        }

        // ------------------------------------------------------------------
        // A running route
        // ------------------------------------------------------------------

        // catches: the switch cutting short the run that was flying at the load, a delivery lost
        // or doubled around it, or the later runs still waiting docked. Loaded 10 s into a run:
        // that run docks at 44.38 and 162.74 s after its launch, every later one at 116.02 s.
        [Fact]
        public void RunningRoute_TheRunUnderWayEndsOnTheOldTiming_ThenEveryRunIsShorter()
        {
            Route route = StoreRelay(RouteStatus.Active);

            Tick(Anchor + 10.0, Anchor + 160.0);
            Assert.False(route.HasCutRun);
            Assert.Equal(Expected(Anchor + FirstDock), Flown());

            Tick(Anchor + 161.0, Anchor + 520.0);

            double launch = Anchor + Recorded;
            Assert.Equal(Cut, route.RunLengthSeconds, 3);
            Assert.Equal(Cut, route.RunSeconds, 3);
            Assert.Equal(Cut, route.DispatchInterval, 3);
            Assert.Equal(Recorded, route.TransitDuration, 3);
            Assert.Equal(launch, route.LoopAnchorUT, 3);
            Assert.Equal(Expected(
                Anchor + FirstDock, launch,
                launch + FirstDock, launch + Cut,
                launch + Cut + FirstDock, launch + 2 * Cut,
                launch + 2 * Cut + FirstDock, launch + 3 * Cut), Flown());
            Assert.Equal(4, route.CompletedCycles);
            Assert.Equal(0, route.SkippedCycles);
            Assert.Single(logLines, l => l.Contains("[Route]") && l.Contains("Route run length: route relay-c recorded=")
                && l.Contains("site=running"));
        }

        // The relay with its stop at B flown as two docks (RelayWithRedock): 14.18 s and 22.54 s docked,
        // 20 s flown between them. 10 s stay at the first dock and 0.5 s at the second.
        private const double RedockCut = Recorded - 4.18 - 22.04;
        private const double RedockCutEveryDock = Recorded - 4.18 - 12.54;

        // catches: the pause taken at every dock of one stop, the flight between two docks left out, or
        // the cargo of the stop off its first dock.
        [Fact]
        public void StopWithTwoDocks_PausesOnce_AndFliesBetweenThem()
        {
            Route route = StoreRelay(RouteStatus.Paused, change: RelayWithRedock.Apply);
            Tick(9000.0, 9000.0);

            Assert.Equal(RedockCut, route.RunLengthSeconds, 3);
            Assert.Equal("160.82..165 190.25..212.29", string.Join(" ", route.StayCutPlan.Cuts.Select(c =>
                c.StartUT.ToString("0.##", CultureInfo.InvariantCulture) + ".."
                + c.EndUT.ToString("0.##", CultureInfo.InvariantCulture))));
            LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, 9000.0).Value;
            // Dock 44.38 s after the launch, undock 10 s later, 20 s beside B, dock again for 0.5 s.
            foreach ((double after, double plays) in new[]
                { (44.38, 155.82), (54.38, 170.0), (64.38, 180.0), (74.38, 190.0), (74.88, 212.54), (RedockCut - 0.01, 274.17) })
            {
                Assert.True(RouteLoopClock.TryGetRouteLoopState(
                    unit, unit.PhaseAnchorUT + 2 * unit.CadenceSeconds + after, out double loopUT, out _, out _));
                Assert.Equal(plays, loopUT, 2);
            }

            route.Status = RouteStatus.Active;
            RouteOrchestrator.RestartLoopObservation(route, 9000.0);
            Tick(9001.0, 9000.0 + 2 * RedockCut + 1.0);
            Assert.Equal(Expected(9000.0 + FirstDock, 9000.0 + RedockCut,
                9000.0 + RedockCut + FirstDock, 9000.0 + 2 * RedockCut), Flown());
        }

        // catches: a route saved while it paused at every dock put on the shorter run in the middle of a
        // run, or one of its deliveries lost or doubled when it changes.
        [Fact]
        public void RouteThatPausedAtEveryDock_EndsItsRunThatWay_ThenPausesOnce()
        {
            Route route = StoreRelay(RouteStatus.Active, change: RelayWithRedock.Apply);
            route.RunLengthSeconds = route.DispatchInterval = RedockCutEveryDock;

            Tick(Anchor + 10.0, Anchor + 145.0);
            Assert.Equal(RedockCutEveryDock, route.RunLengthSeconds);
            LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, Anchor + 90.0).Value;
            // 90 s after the launch: 35.7 s after the first undock, so past the second one, 10 s docked.
            Assert.True(RouteLoopClock.TryGetRouteLoopState(unit, Anchor + 90.0, out double loopUT, out _, out _));
            Assert.Equal(111.44 + 90.0 + 16.72, loopUT, 1);

            Tick(Anchor + 146.0, Anchor + 450.0);
            double launch = Anchor + RedockCutEveryDock;
            Assert.Equal(RedockCut, route.RunLengthSeconds, 3);
            Assert.Equal(RedockCut, route.DispatchInterval, 3);
            Assert.Equal(Expected(Anchor + FirstDock, launch, launch + FirstDock, launch + RedockCut,
                launch + RedockCut + FirstDock, launch + 2 * RedockCut), Flown());
        }

        // catches: the ghost jumping at the switch: the clock reads the same recorded instant
        // just before and just after it.
        [Fact]
        public void RunningRoute_TheGhostDoesNotJumpAtTheSwitch()
        {
            Route route = StoreRelay(RouteStatus.Active);
            Tick(Anchor + 10.0, Anchor + 162.0);
            double ut = Anchor + 163.0;
            LoopUnit before = RouteOrchestrator.ResolveLoopUnit(route, ut).Value;
            if (route.HasCutRun)
                throw new InvalidOperationException("switched before the tick under test");
            RouteLoopClock.TryGetRouteLoopState(before, ut, out double was, out _, out _);

            RouteOrchestrator.Tick(ut, Env);

            Assert.True(route.HasCutRun);
            LoopUnit after = RouteOrchestrator.ResolveLoopUnit(route, ut).Value;
            Assert.True(GhostPlaybackLogic.CarriesStaticCuts(after));
            RouteLoopClock.TryGetRouteLoopState(after, ut, out double now, out long cycle, out _);
            Assert.Equal(was, now, 6);
            Assert.Equal(0, cycle);
        }

        // catches: a switch in the middle of a later run (its first dock already flown would fly
        // again), or one that drops the dock a coarse tick still owes. Ticks 70 s apart.
        [Theory]
        [InlineData(70.0)]
        [InlineData(97.0)]
        [InlineData(400.0)]
        public void CoarseTicks_NoDeliveryIsLostOrDoubled(double step)
        {
            Route route = StoreRelay(RouteStatus.Active);
            double end = Anchor + 6000.0;
            Tick(Anchor + 10.0, end, step);
            Tick(end, end);

            // Whatever tick the switch came at, the two docks alternate, every run is wholly on
            // one timing, and the next run starts where the last one ended.
            List<RouteEvent> rows = Windows();
            Assert.True(rows.Count > 60, "only " + rows.Count + " windows");
            double launch = Anchor;
            bool cut = false;
            for (int i = 0; i + 1 < rows.Count; i += 2)
            {
                Assert.Equal(0, StopOf(rows[i]));
                Assert.Equal(1, StopOf(rows[i + 1]));
                Assert.Equal(launch + FirstDock, rows[i].RunUT, 2);
                double run = rows[i + 1].RunUT - launch;
                Assert.True(!cut || Math.Abs(run - Cut) < 0.01, "back on the old timing at " + launch);
                cut |= Math.Abs(run - Cut) < 0.01;
                Assert.Equal(cut ? Cut : Recorded, run, 2);
                launch = rows[i + 1].RunUT;
            }
            Assert.True(cut && route.HasCutRun);
        }

        // catches: a switch in the middle of a run that holds nothing up. A run held at its first
        // dock is not under way, but its ghost is docked there: the shorter run would put it past
        // the time left out at once.
        [Fact]
        public void RunHeldAtItsFirstDock_KeepsItsTimingToItsEnd()
        {
            Route route = StoreRelay(RouteStatus.Active);
            var empty = new OpenEnv { CargoAtOrigin = false };
            RouteOrchestrator.Tick(Anchor + 10.0, empty);
            // 60 s into the second run: docked at B since 44.38, in the stretch left out later.
            double ut = Anchor + Recorded + 60.0;
            RouteOrchestrator.Tick(ut, empty);
            Assert.False(RouteOrchestrator.IsRunUnderWay(route));
            Assert.False(route.HasCutRun);
            LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, ut).Value;
            Assert.True(RouteLoopClock.TryGetRouteLoopState(unit, ut, out double loopUT, out _, out _));
            Assert.Equal(unit.SpanStartUT + 60.0, loopUT, 2);

            for (ut += 1.0; ut < Anchor + 2 * Recorded; ut += 1.0)
            {
                RouteOrchestrator.Tick(ut, empty);
                Assert.False(route.HasCutRun, "switched at " + ut);
            }
            RouteOrchestrator.Tick(ut, empty);
            Assert.True(route.HasCutRun);
            Assert.Equal(Anchor + 2 * Recorded, route.LoopAnchorUT, 2);
            Assert.Equal("", Flown());
        }

        // catches: a longer interval lost (ruling O8: the same multiple), or the wait between runs
        // not shortened with the run.
        [Fact]
        public void RunningRoute_KeepsItsMultiple()
        {
            Route route = StoreRelay(RouteStatus.Active, cadence: 3);
            // First seen parked between two runs: nothing is on the way, so it switches there.
            Tick(Anchor + 200.0, Anchor + 200.0);

            Assert.Equal(3, route.CadenceMultiplier);
            Assert.Equal(3 * Cut, route.DispatchInterval, 3);
            Assert.Equal(Anchor + 3 * Cut, route.LoopAnchorUT, 3);
            string before = Flown();
            Tick(Anchor + 201.0, Anchor + 3 * Cut + 130.0);
            Assert.Equal((before + " " + Expected(Anchor + 3 * Cut + FirstDock, Anchor + 4 * Cut)).Trim(), Flown());
        }

        // catches: an extra delivery at the load itself (ruling O8).
        [Fact]
        public void LoadedRoute_DeliversNothingAtTheLoad()
        {
            Route route = StoreRelay(RouteStatus.Active);
            for (int i = 0; i < route.Stops.Count; i++)
                route.Stops[i].LastFiredCycleIndex = 9;
            route.LastObservedLoopCycleIndex = 9;
            route.CompletedCycles = 10;
            // Twenty seconds into run 10.
            double ut = Anchor + 10 * Recorded + 20.0;
            Tick(ut, ut + 20.0);
            Assert.Equal("", Flown());
        }

        // ------------------------------------------------------------------
        // A route with no run on the way
        // ------------------------------------------------------------------

        // catches: a paused route keeping the long run until its first run after Activate, or its
        // status or cursors moved by the switch.
        [Fact]
        public void PausedRoute_SwitchesAtOnce_AndRunsShortFromItsActivation()
        {
            Route route = StoreRelay(RouteStatus.Paused);
            Tick(9000.0, 9001.0);
            Assert.Equal(Cut, route.RunLengthSeconds, 3);
            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.Equal(Anchor, route.LoopAnchorUT);
            Assert.Equal(-1, route.LastObservedLoopCycleIndex);
            Assert.Single(logLines, l => l.Contains("Route run length: route relay-c") && l.Contains("site=paused"));

            Assert.True(RouteOrchestrator.TryActivate(route, 9100.0));
            Tick(9101.0, 9100.0 + 2 * Cut + 1.0);
            Assert.Equal(Expected(9100.0 + FirstDock, 9100.0 + Cut, 9100.0 + Cut + FirstDock, 9100.0 + 2 * Cut), Flown());
        }

        // catches: Send once flying a run of the old length, or more than one run.
        [Fact]
        public void SendOnce_FliesOneShortRun()
        {
            Route route = StoreRelay(RouteStatus.Paused);
            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 9100.0));
            Assert.Equal(Cut, route.RunLengthSeconds, 3);
            Tick(9101.0, 9500.0);
            Assert.Equal(Expected(9100.0 + FirstDock, 9100.0 + Cut), Flown());
            Assert.Equal(RouteStatus.Paused, route.Status);
        }

        // catches: a send that was paused between its docks losing its second dock, or flying it
        // on the new timing.
        [Fact]
        public void PausedMidRun_WaitsForThatRunToEnd()
        {
            Route route = StoreRelay(RouteStatus.Active);
            Tick(Anchor + 10.0, Anchor + 60.0);
            Assert.True(RouteOrchestrator.IsRunUnderWay(route));
            route.Status = RouteStatus.Paused;
            Tick(Anchor + 61.0, Anchor + 70.0);
            Assert.False(route.HasCutRun);
        }

        // catches: the run length written while the loop cannot take the cuts: the game would show
        // 116 s and play 162.74 s. The dry build answers once per loop, not every tick.
        [Fact]
        public void LoopThatRefusesTheCuts_KeepsTheRecordedRun()
        {
            Route route = StoreRelay(RouteStatus.Active);
            LoopUnit plain = RouteOrchestrator.ResolveLoopUnit(route, Anchor + 1.0).Value;
            Assert.Null(plain.LoiterCuts);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => plain;
            Tick(Anchor + 10.0, Anchor + 700.0);
            Assert.False(route.HasCutRun);
            Assert.Equal(Recorded, route.DispatchInterval, 3);
            Assert.Single(logLines, l => l.Contains("dry loop build refuses the docked stay cuts"));
        }

        // catches: a route that keeps the short run after its loop stopped taking the cuts.
        [Fact]
        public void CutsRefusedLater_GoesBackToTheRecordedRun()
        {
            Route route = StoreRelay(RouteStatus.Paused);
            LoopUnit plain = RouteOrchestrator.ResolveLoopUnit(route, Anchor + 1.0).Value;
            Tick(9000.0, 9000.0);
            Assert.True(route.HasCutRun);

            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => plain;
            route.StaySwitch = null; // a load
            Tick(9001.0, 9001.0);
            Assert.False(route.HasCutRun);
            Assert.Equal(Recorded, route.DispatchInterval, 3);
        }

        // catches: a body that does not resolve yet read as "nothing to leave out" for good.
        [Fact]
        public void BodyNotLoadedYet_TriesAgain()
        {
            var bodies = new Bodies { KerbinRadius = double.NaN };
            RouteOrchestrator.LoopUnitBodyInfoForTesting = bodies;
            Route route = StoreRelay(RouteStatus.Paused);
            Tick(9000.0, 9000.0);
            Assert.Null(route.StayCutPlan);
            Assert.False(route.HasCutRun);
            bodies.KerbinRadius = 600000.0;
            Tick(9001.0, 9001.0);
            Assert.True(route.HasCutRun);
        }

        // catches: the whole stay read repeated every rendered frame for a body that never
        // resolves (a planet pack removed), or never repeated once it does.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void BodyThatNeverResolves_IsReadOnce_UntilItIsThere(bool lookupThrows)
        {
            var bodies = new Bodies { KerbinRadius = double.NaN, RadiusThrows = lookupThrows };
            RouteOrchestrator.LoopUnitBodyInfoForTesting = bodies;
            Route route = StoreRelay(RouteStatus.Active);
            for (int i = 0; i < 200; i++)
                RouteBackingMission.BuildMission(route, 9000.0 + i);
            Assert.Null(route.StayCutPlan);
            Assert.Single(logLines, l => l.Contains("Docked stay cuts: id=relay-c") && l.Contains("a body does not resolve"));

            // Another stop list is another question: read again, once.
            route.SpanStartFloorUT = 1.0;
            for (int i = 0; i < 5; i++)
                RouteBackingMission.BuildMission(route, 9300.0 + i);
            Assert.Equal(2, logLines.Count(l => l.Contains("a body does not resolve")));

            bodies.KerbinRadius = 600000.0;
            bodies.RadiusThrows = false;
            RouteBackingMission.BuildMission(route, 9400.0);
            Assert.Single(route.StayCutPlan.Cuts);
        }

        // catches: one unreadable source tree stopping the ghosts of every route after it, every
        // rendered frame. The route itself keeps its recorded run.
        [Fact]
        public void ReaderThatThrows_CutsNothing_AndStopsNoOtherRoute()
        {
            Route route = StoreRelay(RouteStatus.Active);
            Tick(Anchor + 10.0, Anchor + 520.0);
            Assert.True(route.HasCutRun);
            route.StayCutPlanSignature = null;
            logLines.Clear();
            // Everything else BuildMission reads from the tree is cached by now, so this is the
            // stay read alone.
            ParsekLog.TestSinkForTesting = line =>
            {
                if (line.Contains("BuildMissionStructure"))
                    throw new InvalidOperationException("unreadable tree");
                logLines.Add(line);
            };

            for (int i = 0; i < 50; i++)
            {
                IReadOnlyList<Mission> missions = RouteGhostDriverSelector.SelectGhostDrivingBackingMissions(
                    new List<Route> { route }, Anchor + 521.0 + i);
                Mission mission = Assert.Single(missions);
                Assert.Null(mission.DockedStayCuts);
                Assert.Equal(Recorded, mission.LoopIntervalSeconds, 3);
            }
            Assert.Empty(route.StayCutPlan.Cuts);
            Assert.Single(logLines, l => l.Contains("[WARN]") && l.Contains("Docked stay cuts: id=relay-c")
                && l.Contains("not read"));
        }

        // catches: an exception for one route ending the selection for the routes after it.
        [Fact]
        public void RouteWhoseMissionThrows_IsSkipped_AndTheOthersAreSelected()
        {
            Route good = StoreRelay(RouteStatus.Active);
            Route bad = Route.DeserializeFrom(Serialized(good));
            bad.Id = "bad";
            double clock = 1000.0;
            ParsekLog.ClockOverrideForTesting = () => clock;
            string badMission = RouteBackingMission.BuildMission(bad, 9000.0).Id;
            clock += 6.0;
            ParsekLog.TestSinkForTesting = line =>
            {
                if (line.Contains("BuildMission: id=" + badMission))
                    throw new InvalidOperationException("broken");
                logLines.Add(line);
            };
            for (int i = 0; i < 5; i++, clock += 6.0)
            {
                Mission mission = Assert.Single(RouteGhostDriverSelector.SelectGhostDrivingBackingMissions(
                    new List<Route> { bad, good }, 9000.0 + i));
                Assert.NotEqual(badMission, mission.Id);
            }
            Assert.Single(logLines, l => l.Contains("[WARN]") && l.Contains("[RouteGhost]") && l.Contains("route bad"));
        }

        // ------------------------------------------------------------------
        // A docked pair that drives
        // ------------------------------------------------------------------

        // catches: cutting a stay in which the docked pair drove, so the ghost jumps to where the
        // drive ended. The fixture's own pair settles half a metre and is cut (every cell above).
        [Fact]
        public void DockedPairThatDrives_KeepsItsStay()
        {
            Route route = StoreRelay(RouteStatus.Active, change: DriveWhileDocked);
            Tick(Anchor + 10.0, Anchor + 700.0);
            Assert.False(route.HasCutRun);
            Assert.Equal(Recorded, route.DispatchInterval, 3);
            RouteKeptStay kept = Assert.Single(route.StayCutPlan.Kept);
            Assert.Equal(RouteStayCuts.KeptMoved, kept.Reason);
            Assert.InRange(kept.Stay.MovedMeters, 4.4, 5.6);
            Assert.Single(logLines, l => l.Contains("Docked stay cuts: id=relay-c") && l.Contains("moved-while-docked moved="));
        }

        // catches: cutting a stay in which the docked pair turned on the spot, so the ghost's
        // heading snaps. A pair that turned less than the limit is cut like a parked one.
        [Theory]
        [InlineData(40f, true)]
        [InlineData(1f, false)]
        public void DockedPairThatTurnsOnTheSpot_KeepsItsStay(float degrees, bool kept)
        {
            Route route = StoreRelay(RouteStatus.Active, change: tree => TurnWhileDocked(tree, degrees));
            Tick(Anchor + 10.0, Anchor + 700.0);
            Assert.Equal(!kept, route.HasCutRun);
            if (!kept)
                return;
            RouteKeptStay stay = Assert.Single(route.StayCutPlan.Kept);
            Assert.Equal(RouteStayCuts.KeptMoved, stay.Reason);
            Assert.InRange(stay.Stay.MovedMeters, 0.0, 1.0);
            Assert.InRange(stay.Stay.TurnedDegrees, degrees - 3.0, degrees + 3.0);
            Assert.Single(logLines, l => l.Contains("Docked stay cuts: id=relay-c") && l.Contains("moved-while-docked moved=")
                && l.Contains(" turned="));
        }

        // catches: the limit sitting inside what a parked docked pair settles by.
        [Fact]
        public void ParkedPair_SettlesFarBelowTheTurnLimit()
        {
            Route route = StoreRelay(RouteStatus.Paused);
            RouteBackingMission.BuildMission(route, 9000.0);
            RouteDockedStay stay = Assert.Single(route.StayCutPlan.CutStays);
            Assert.InRange(stay.TurnedDegrees, 0.5, 2.5);
        }

        private static void TurnWhileDocked(RecordingTree tree, float degrees)
        {
            Recording docked = tree.Recordings[RoverRelayCOracleTests.PickupRecordingId];
            float half = degrees * (float)Math.PI / 360f;
            var turn = new UnityEngine.Quaternion(0f, (float)Math.Sin(half), 0f, (float)Math.Cos(half));
            foreach (TrackSection s in docked.TrackSections)
            {
                for (int i = 0; i < s.frames.Count; i++)
                {
                    TrajectoryPoint p = s.frames[i];
                    if (p.ut > 175.0)
                        p.rotation = p.rotation * turn;
                    s.frames[i] = p;
                }
            }
        }

        private static void DriveWhileDocked(RecordingTree tree)
        {
            Recording docked = tree.Recordings[RoverRelayCOracleTests.PickupRecordingId];
            foreach (TrackSection s in docked.TrackSections)
            {
                for (int i = 0; i < s.frames.Count; i++)
                {
                    TrajectoryPoint p = s.frames[i];
                    // 5 m north and back around the middle of the stay.
                    if (p.ut > 175.0 && p.ut < 190.0)
                        p.latitude += 5.0 / (600000.0 * Math.PI / 180.0);
                    s.frames[i] = p;
                }
            }
        }

        // ------------------------------------------------------------------
        // The Trim window
        // ------------------------------------------------------------------

        // The window's lines and its docked row for the untrimmed relay route: every leg ticked.
        private static RouteTrimPreview Window(Route route, out string line, out string warning, out RouteTrimRowView docked)
        {
            RecordingTree tree = RecordingStore.CommittedTrees.Single();
            string Name(RouteEndpoint e) => "Depot " + (e.VesselPersistentId == 90564594 ? "B" : "A");
            RouteTrimPreview preview = RouteTrimService.Preview(
                tree, RouteTrimService.CurrentChoice(route), route.CadenceMultiplier, Name);
            Assert.True(preview.Eligible, preview.Sentence);
            List<RouteTrimSection> rows = RouteTrimService.BuildSections(route).Rows;
            line = RouteTrimPresentation.SummaryLine(RouteTrimPresentation.NowPrefix, preview, null,
                RouteTrimPresentation.DockedClause(rows, preview, Name));
            warning = RouteTrimPresentation.KeptStayLine(rows, preview, Name);
            bool[] ticks = rows.Select(r => r.Kind == RouteTrimSectionKind.LaunchLeg
                || r.Kind == RouteTrimSectionKind.Flight).ToArray();
            docked = RouteTrimPresentation.BuildRows(rows, ticks, Name, null, null, preview)
                .Single(v => v.Label == "Docked at Depot B");
            return preview;
        }

        // catches: the window showing the recorded run, or the left-out wait as docked time, for a
        // route whose runs are shorter.
        [Fact]
        public void TrimWindow_ShowsTheRunAsItIsFlown()
        {
            Route route = StoreRelay(RouteStatus.Paused);
            RouteTrimPreview preview = Window(route, out string line, out string warning, out RouteTrimRowView docked);
            Tick(9000.0, 9000.0);
            Assert.Equal(route.RunSeconds, preview.TransitSeconds);
            Assert.Equal(Cut, preview.TransitSeconds, 3);
            Assert.EndsWith("One run takes 1m 56s.", line);
            Assert.Null(warning);
            Assert.Equal(RouteTrimPresentation.DockedCargo, docked.Cargo);
            Assert.EndsWith(" The route waits 10s here.", docked.Hover);

            // The same answer from the route that already runs it.
            Assert.Equal(Cut, Window(route, out string after, out _, out _).TransitSeconds, 3);
            Assert.Equal(line, after);
        }

        // catches: a wait kept, or left out, at a stop called by its place or its pid while a
        // recording names it.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TrimWindow_NamesTheStopOfAWaitByItsVessel(bool kept)
        {
            Route route = StoreRelay(RouteStatus.Paused, change: kept ? DriveWhileDocked : (Action<RecordingTree>)null);
            // A's name is in its own flight's recording: the dock window holds the pid it had before.
            foreach (RecordingTree other in StructureListBdockFixtureTests.LoadFixtureTrees("rover-relay-c-recorded", -1))
                if (other.Id != RoverRelayCOracleTests.TreeId)
                    foreach (Recording rec in other.Recordings.Values)
                        RecordingStore.AddCommittedInternal(rec);
            RouteTrimPreview preview = RouteTrimService.Preview(
                RecordingStore.CommittedTrees.Single(), RouteTrimService.CurrentChoice(route));
            List<RouteTrimSection> rows = RouteTrimService.BuildSections(route).Rows;
            Func<RouteEndpoint, string> name = e => RouteCreationFormatters.EndpointVesselName(e);
            string line = RouteTrimPresentation.SummaryLine(RouteTrimPresentation.NowPrefix, preview, null,
                RouteTrimPresentation.DockedClause(rows, preview, name));
            Assert.StartsWith("Now: KSC -> A. Picks up ", line);
            Assert.Contains(" at B, delivers ", line);
            Assert.EndsWith(kept ? "One run takes 2m 42s, 56s of it docked at B." : "One run takes 1m 56s.", line);
            Assert.Equal(kept ? "The route keeps the recorded wait at B (56s)." : null,
                RouteTrimPresentation.KeptStayLine(rows, preview, name));
            RouteTrimRowView docked = RouteTrimPresentation.BuildRows(rows, new[] { true, false, true, false }, name, null, null, preview)
                .Single(v => v.Label == "Docked at B");
            Assert.StartsWith("Docked at B for 56s. ", docked.Hover);
        }

        // catches: the dry build of a route timed to a station. It announces launches at the cut
        // spacing under the route's name, so the launches the live build kept are gone.
        [Fact]
        public void ScheduledRoute_IsNeverBuiltDry_AndKeepsItsAnnouncedLaunches()
        {
            Route route = StoreRelay(RouteStatus.Paused);
            double span = Recorded;
            int cutBuilds = 0;
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) =>
            {
                if (r.HasCutRun)
                    cutBuilds++;
                Mission mission = RouteBackingMission.BuildMission(r, ut);
                Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                    new List<PhaseConstraint>
                    {
                        Station(StationRole.Destination, 2100.0, 200u), Station(StationRole.Origin, 2000.0, 100u),
                    },
                    Support.Supported, 0.0, Anchor, null, out MissionRelaunchSchedule s, r.DispatchInterval,
                    committedLaunches: StationLaunchCommitment.For(mission.Id, r.DispatchInterval),
                    ladderTag: mission.Id, ladderBuildUT: ut));
                StationLaunchCommitment.Publish(mission.Id, r.DispatchInterval, s.ResolvedStationLaunches);
                return new LoopUnit(0, new[] { 0 }, 0.0, span, r.DispatchInterval, s.FirstLaunchUT, r.DispatchInterval, null, s);
            };
            try
            {
                Tick(9000.0, 9000.0);
                Assert.True(route.StayCutPlan.Cuts.Count > 0);
                Assert.True(route.StaySwitch.IdleChecked);
                Assert.False(route.HasCutRun);
                Assert.Equal(0, cutBuilds);
                Assert.Contains(logLines, l => l.Contains("launch schedule refuses (station-ladder) the docked stay cuts"));
                Assert.NotNull(StationLaunchCommitment.For(
                    RouteBackingMission.BuildMission(route, 9000.0).Id, route.DispatchInterval));
            }
            finally
            {
                StationLaunchCommitment.ResetForTesting();
            }
        }

        private static PhaseConstraint Station(StationRole role, double period, uint pid)
        {
            return new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin", PeriodSeconds = period,
                PhaseOffsetSeconds = 100.0, AnchorVesselPid = pid, StationLocked = true,
                LivePhaseBiasSeconds = 0.0, StationToleranceSeconds = 10.0, Role = role,
            };
        }

        // catches: the candidate row promising the recorded run while the Create Route window and
        // the route made from it fly the shorter one.
        [Fact]
        public void CandidateRow_ShowsTheRunTheRouteWillFly()
        {
            StoreRelay(RouteStatus.Paused);
            RecordingTree tree = RecordingStore.CommittedTrees.Single();
            var candidate = new RouteCandidate
            {
                Tree = tree, Analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet)
            };
            var runs = new CandidateRunLengths();
            runs.BeginSweep(1);
            Assert.Equal(Cut, LogisticsWindowUI.CandidateRunSeconds(runs, candidate), 3);
        }

        // catches: a flight offered only in part (its last stop cannot be told) showing the
        // recorded length of that part, docked time included.
        [Fact]
        public void OfferedPart_ShowsAndFliesTheRunWithoutItsDockedWait()
        {
            StoreRelay(RouteStatus.Paused);
            RouteStore.ResetForTesting();
            RecordingTree tree = RecordingStore.CommittedTrees.Single();
            AddStopThatCannotBeTold(tree);
            RouteAnalysisResult whole = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.False(whole.IsEligible);
            RouteTrimService.TrimOfferSearch search = RouteTrimService.SearchOffer(tree, whole);
            int choices = 60, builds = 4;
            search.Step(ref choices, ref builds);
            RouteCandidate offer = search.Offer;
            Assert.True(offer != null, whole.Status + " tried " + search.Tried);
            Assert.StartsWith("start=Default end=dock-274.18", RouteTrimChoice.Describe(offer.OfferedTrim));

            var runs = new CandidateRunLengths();
            runs.BeginSweep(1);
            Assert.Equal(Cut, LogisticsWindowUI.CandidateRunSeconds(runs, offer), 3);

            Route route = RouteCreationService.CreatePausedFromCandidate(offer, null,
                LogisticsWindowUI.ResolveWindowCreateInterval(offer), Game.Modes.SANDBOX, 9000.0, offer.OfferedTrim).Route;
            Assert.NotNull(route);
            Assert.Equal(Recorded, route.TransitDuration, 3);
            Assert.Equal(Cut, route.RunSeconds, 3);
            Assert.Equal(Cut, route.DispatchInterval, 3);
        }

        // A third dock 5 s after the undock at A, at a vessel nobody can name. It moves cargo: a
        // dock that moves none is no stop, and the search would not see it.
        private static void AddStopThatCannotBeTold(RecordingTree tree)
        {
            RouteConnectionWindow a = tree.Recordings.Values
                .SelectMany(r => r.RouteConnectionWindows ?? new List<RouteConnectionWindow>())
                .Single(w => w.WindowId.StartsWith("dock-274.18"));
            Recording tail = tree.Recordings["ec4bf428ea0048adbeaede46aa2f6b49"];
            RouteConnectionWindow w = a.DeepClone();
            w.WindowId = "w-unknown";
            w.DockUT = a.UndockUT + 5.0;
            w.UndockUT = a.UndockUT + 9.0;
            w.EndpointAtDock = null;
            w.TransferTargetVesselPid = 777u;
            tail.RouteConnectionWindows = new List<RouteConnectionWindow> { w };
        }

        // ------------------------------------------------------------------
        // The countdown and the arrival
        // ------------------------------------------------------------------

        // catches: the Next cell or the arrival naming the recorded timing on a route whose runs
        // leave out the docked wait, or naming the short timing for a run that still ends on the
        // old one.
        [Fact]
        public void CountdownAndArrival_FollowTheRunThatIsFlown()
        {
            Route route = StoreRelay(RouteStatus.Active);
            Tick(Anchor + 10.0, Anchor + 100.0);
            Assert.Equal(Recorded - 100.0, SecondsToDelivery(route, Anchor + 100.0), 3);
            Assert.Equal(Recorded, RouteOrchestrator.NextRunTransitSeconds(route, Anchor + 100.0), 3);

            Tick(Anchor + 101.0, Anchor + 170.0);
            double launch = Anchor + Recorded;
            Assert.Equal(launch + Cut - (Anchor + 170.0), SecondsToDelivery(route, Anchor + 170.0), 3);
            Assert.Equal(Cut, RouteOrchestrator.NextRunTransitSeconds(route, Anchor + 170.0), 3);
            // Inside the 10 s wait at B, and after the cut.
            Tick(Anchor + 171.0, launch + 60.0);
            Assert.Equal(Cut - 60.0, SecondsToDelivery(route, launch + 60.0), 3);
        }

        private static double SecondsToDelivery(Route route, double ut)
        {
            Assert.True(RouteOrchestrator.TryComputeSecondsToNextDockCrossing(route, ut, out double seconds));
            return seconds;
        }

        // catches (ruling O9): a wait the route has to keep shown like one it leaves out.
        [Fact]
        public void TrimWindow_SaysWhichWaitIsKept()
        {
            Route route = StoreRelay(RouteStatus.Paused, change: DriveWhileDocked);
            RouteTrimPreview preview = Window(route, out string line, out string warning, out RouteTrimRowView docked);
            Assert.Equal(Recorded, preview.TransitSeconds, 3);
            Assert.EndsWith("One run takes 2m 42s, 56s of it docked at Depot B.", line);
            Assert.Equal("The route keeps the recorded wait at Depot B (56s).", warning);
            Assert.Equal(RouteTrimPresentation.DockedCargoKept, docked.Cargo);
            Assert.EndsWith(" " + RouteTrimPresentation.DockedHoverKept, docked.Hover);
        }

        // catches: a loop that refuses the cuts previewed as the short run.
        [Fact]
        public void TrimWindow_WaitWhoseLoopRefusesTheCut_IsKept()
        {
            Route route = StoreRelay(RouteStatus.Paused);
            GhostPlaybackLogic.LoopUnit? whole = RouteOrchestrator.ResolveLoopUnit(route, 9000.0);
            Assert.True(whole.HasValue);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) =>
            {
                RouteBackingMission.BuildMission(r, 0.0);
                return whole;
            };
            RouteTrimPreview preview = Window(route, out _, out string warning, out RouteTrimRowView docked);
            Assert.Equal(Recorded, preview.TransitSeconds, 3);
            Assert.Equal("The route keeps the recorded wait at Depot B (56s).", warning);
            Assert.Equal(RouteTrimPresentation.DockedCargoKept, docked.Cargo);
        }

        // catches: a wait called kept, or left out, while the body is not loaded.
        [Fact]
        public void TrimWindow_WhileNothingIsKnown_ReadsTheRecordedRun()
        {
            Route route = StoreRelay(RouteStatus.Paused);
            RouteOrchestrator.LoopUnitBodyInfoForTesting = new Bodies { KerbinRadius = double.NaN };
            RouteTrimPreview preview = Window(route, out string line, out string warning, out RouteTrimRowView docked);
            Assert.Null(preview.KeptStays);
            Assert.Null(preview.LeftOut);
            Assert.EndsWith("One run takes 2m 42s, 56s of it docked at Depot B.", line);
            Assert.Null(warning);
            Assert.EndsWith(" " + RouteTrimPresentation.DockedHoverStillWaits, docked.Hover);
        }

        // ------------------------------------------------------------------
        // Saves
        // ------------------------------------------------------------------

        // catches: the run length not saved, written for a route that plays its recorded run, or
        // a damaged value taken as it is.
        [Fact]
        public void RunLength_IsSavedOnlyWhileARunIsCut()
        {
            Route route = StoreRelay(RouteStatus.Paused);
            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            Assert.False(node.HasValue("runLength"));
            Assert.False(Route.DeserializeFrom(node).HasCutRun);

            Tick(9000.0, 9000.0);
            node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            Route back = Route.DeserializeFrom(node);
            Assert.Equal(route.RunLengthSeconds, back.RunLengthSeconds);
            Assert.Equal(route.DispatchInterval, back.DispatchInterval);

            foreach (string bad in new[] { "-3", "0", "162.75", "NaN" })
            {
                node.SetValue("runLength", bad);
                back = Route.DeserializeFrom(node);
                Assert.False(back.HasCutRun, bad);
                if (bad != "NaN")
                    Assert.Equal(back.TransitDuration, back.DispatchInterval);
            }
        }

        private static ConfigNode Serialized(Route route)
        {
            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            return node;
        }

        // The route as an older 1.0.x build saves it back: that build keeps no runLength, and
        // drops the cursor clock it does not know.
        private static ConfigNode ResavedByAnOlderBuild(Route route)
        {
            ConfigNode node = Serialized(route);
            Assert.True(node.HasValue("runLength"));
            node.RemoveValue("runLength");
            node.RemoveValue("backingCadenceSeconds");
            node.RemoveValue("backingPhaseAnchorUT");
            return node;
        }

        // catches: an older build reading an interval shorter than the run it plays (it ignores
        // runLength), so its ghosts overlap.
        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public void SavedInterval_IsTheRecordedRunsForAnOlderBuild(int cadence)
        {
            Route route = StoreRelay(RouteStatus.Paused, cadence);
            Tick(9000.0, 9000.0);
            Assert.Equal(cadence * Cut, route.DispatchInterval, 3);
            ConfigNode node = Serialized(route);
            Assert.Equal(cadence * Recorded, double.Parse(node.GetValue("dispatchInterval"), CultureInfo.InvariantCulture), 3);
            Assert.Equal(route.DispatchInterval, Route.DeserializeFrom(node).DispatchInterval);
        }

        // catches: overlapping ghosts, a delivery at the load or a stall in a route that comes back
        // from an older build, with the interval this build saves or with the cut run's own.
        [Theory]
        [InlineData(1, false)]
        [InlineData(1, true)]
        [InlineData(2, false)]
        public void BackFromAnOlderBuild_RunsTheRecordedRunAtOnce_ThenSwitches(int cadence, bool shortInterval)
        {
            Route route = StoreRelay(RouteStatus.Paused, cadence);
            Assert.True(RouteOrchestrator.TryActivate(route, Anchor));
            double saveUT = Anchor + 20 * Cut + 30.0;
            Tick(Anchor + 1.0, saveUT);
            Assert.True(route.HasCutRun);
            ConfigNode node = ResavedByAnOlderBuild(route);
            if (shortInterval)
                node.SetValue("dispatchInterval", Cut.ToString("R", CultureInfo.InvariantCulture));
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            Route back = Route.DeserializeFrom(node);
            RouteStore.AddRoute(back);
            Assert.False(back.HasCutRun);
            Assert.Equal(cadence * Recorded, back.DispatchInterval, 3);
            Assert.False(RouteOrchestrator.ResolveLoopUnit(back, saveUT).Value.OverlapCadenceSeconds < Recorded - 1e-6);

            // Nothing at the load, whatever the older build's run is doing.
            RouteOrchestrator.Tick(saveUT + 0.02, Env);
            Assert.Equal("", Flown());
            Tick(saveUT + 1.0, saveUT + 2 * cadence * Recorded + 2 * Cut);
            Assert.True(back.HasCutRun);
            Assert.Equal(cadence * Cut, back.DispatchInterval, 3);
            Assert.NotEqual("", Flown());
        }

        // catches: going back in time to a save from before the switch leaving the loop on the
        // new timing with the save's cursors (they count the old one), so runs are lost or fly
        // twice. The kept route goes back to the recorded run, ends the run it was flying there
        // and moves again.
        [Fact]
        public void GoingBackBeforeTheSwitch_ReplaysTheSameRuns()
        {
            Route route = StoreRelay(RouteStatus.Active);
            Tick(Anchor + 10.0, Anchor + 60.0);
            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            Route saved = Route.DeserializeFrom(node);
            double saveUT = Anchor + 60.0;
            Tick(Anchor + 61.0, Anchor + 520.0);
            string first = Flown();
            Assert.True(route.HasCutRun);

            RouteEventLog.RetireFutureRouteActionsAtRewind(saveUT, out _);
            int restored = RouteLoadReconcile.RestoreLoopPositionFromSave(
                new List<Route> { route }, new List<Route> { saved }, saveUT, saveUT, out int changed, out _);

            Assert.Equal(1, restored);
            Assert.Equal(0, changed);
            Assert.False(route.HasCutRun);
            Assert.Equal(Recorded, route.DispatchInterval, 3);
            Assert.Equal(Anchor, route.LoopAnchorUT);
            Tick(Anchor + 61.0, Anchor + 520.0);
            Assert.Equal(first, Flown());
        }

        // catches: a route whose interval the player changed after the save losing that change.
        [Fact]
        public void GoingBack_KeepsAnEditMadeAfterTheSave()
        {
            Route route = StoreRelay(RouteStatus.Paused);
            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            Route saved = Route.DeserializeFrom(node);
            Tick(9000.0, 9000.0);
            Assert.True(RouteCadence.ApplyMultiplier(route, 2, 9000.0));
            Assert.Equal(2 * Cut, route.DispatchInterval, 3);

            RouteLoadReconcile.RestoreLoopPositionFromSave(
                new List<Route> { route }, new List<Route> { saved }, 8000.0, 8000.0, out int changed, out _);
            Assert.Equal(1, changed);
            Assert.Equal(Cut, route.RunLengthSeconds, 3);
            Assert.Equal(2 * Cut, route.DispatchInterval, 3);
        }

        // catches: warp catch-up timing the runs of a skipped stretch by the recorded length.
        [Fact]
        public void WarpOverManyRuns_FliesEachAtItsShortTiming()
        {
            Route route = StoreRelay(RouteStatus.Paused);
            Assert.True(RouteOrchestrator.TryActivate(route, 9100.0));
            Tick(9100.0 + 20 * Cut + 1.0, 9100.0 + 20 * Cut + 1.0);
            var expected = new List<double>();
            for (int k = 0; k < 20; k++)
            {
                expected.Add(9100.0 + k * Cut + FirstDock);
                expected.Add(9100.0 + (k + 1) * Cut);
            }
            Assert.Equal(Expected(expected.ToArray()), Flown());
        }
    }
}
