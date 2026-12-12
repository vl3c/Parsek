using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using D = Parsek.Tests.StationMeetingDiagnosticTests;

namespace Parsek.Tests
{
    // Step 7 of the looped station dock (todo LOOPED-DOCK-LIVE-STATION, plan section 2.5): the
    // Logistics read side. A loop route whose backing flight docked with a station outside its
    // tree keeps its clock unit (the backing mission is exempt from the step 6 cancel), but while
    // the live station does not pass the recorded meeting point every dock crossing is a held run
    // with the existing EndpointLost kind (no dispatch, no debit, no delivery, no RouteEndpointLost
    // row, no status change), its ghost is hidden, and the status text names the reason. The route
    // runs again at the first crossing after the station matches (owner ruling Q2). The reading
    // comes from the backing mission's own loop-unit build (Missions); Logistics does no orbit math.
    public partial class StationLoopCancelTests
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const RouteDispatchEvaluator.EligibilityFailureKind EndpointLost =
            RouteDispatchEvaluator.EligibilityFailureKind.EndpointLost;

        private int originDebits;
        private int deliveries;

        private static void ResetRouteState()
        {
            RouteStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RouteOrchestrator.DeliveryApplierForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
        }

        // A loop route to the fixture's station (pid D.StationPid, guid D.StationGuid) from a
        // vessel origin: span [1000, 1300], cadence 300, dock crossing at 1150 + 300 k.
        private static Route StationRoute(string id = "route-st")
        {
            return new Route
            {
                Id = id, Name = "Station Supply", Status = RouteStatus.Active,
                IsKscOrigin = false,
                Origin = new RouteEndpoint { VesselPersistentId = 7u },
                BackingMissionTreeId = "t1",
                RecordedDockUT = 1150.0, DockMemberRecordingId = "a",
                LoopAnchorUT = 1000.0, LastObservedLoopCycleIndex = -1,
                DispatchInterval = 300.0, TransitDuration = 300.0, CadenceMultiplier = 1,
                CostManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                Stops = new List<RouteStop>
                {
                    new RouteStop
                    {
                        Endpoint = new RouteEndpoint
                        {
                            VesselPersistentId = D.StationPid,
                            LaunchGuid = D.StationGuid,
                        },
                        DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                    },
                },
                SourceRefs = new List<RouteSourceRef>
                {
                    new RouteSourceRef { RecordingId = "a", TreeId = "t1", RouteProofHash = "deadbeef" },
                },
            };
        }

        private sealed class EligibleEnv : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = string.Empty; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = string.Empty; return true; }
            public bool OriginHasCargo(Route route, out string lackingResource, out double shortfall) { lackingResource = string.Empty; shortfall = 0.0; return true; }
            public bool DestinationHasCapacity(Route route, out string fullResource) { fullResource = string.Empty; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        // The backing mission's loop-unit build over the dock fixture, as the route tick and the
        // render hosts run it: this is what records the reading the route reads.
        private GhostPlaybackLogic.LoopUnitSet BuildBacking(Fixture f, Route route)
            => Build(f, LoopMission(RouteBackingMission.MissionIdFor(route)));

        // Drives the real loop crossing with a fixed unit; the origin debit and the delivery are
        // counted fakes (no live vessel), so a held run is provably one that moved nothing.
        private void InstallLoopSeams()
        {
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1300.0,
                cadenceSeconds: 300.0, phaseAnchorUT: 1000.0);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => unit;
            RouteOrchestrator.OriginDebitApplierForTesting = (r, ut, e) =>
            {
                originDebits++;
                return new RouteOrchestrator.OriginDebitOutcome
                {
                    ActualDebited = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                    OriginVesselPid = 7u,
                };
            };
            RouteOrchestrator.DeliveryApplierForTesting = (r, ut, e) =>
            {
                deliveries++;
                RouteEventLog.Add(new RouteEvent
                {
                    Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = r.Id,
                    RouteCycleId = "cycle-" + (r.CompletedCycles + r.SkippedCycles).ToString(IC),
                    RouteStopIndex = 0,
                });
                r.CompletedCycles += 1;
                r.PendingDeliveryUT = null;
                r.PendingStopIndex = -1;
                r.TransitionTo(RouteStatus.Active, "delivered-loop-fake");
            };
        }

        private static List<RouteEvent> RowsOf(Route route, RouteEventType type)
            => RouteEventLog.Events.Where(a => a.RouteId == route.Id && a.Type == type).ToList();

        // --- The reading ---

        // catches: the backing mission's build not keeping a reading (the route would never be
        // held), or a matching station read as not matched.
        [Fact]
        public void RouteReading_MatchingStation_IsKeptAsMatchedAndDoesNotBlock()
        {
            Route route = StationRoute();
            Fixture f = DockFixture(MatchStation());
            Assert.Equal(1, BuildBacking(f, route).Count);

            Assert.True(StationLoopCancel.TryGetRouteBackingReading(
                RouteBackingMission.MissionIdFor(route), out StationLoopReading reading));
            Assert.False(reading.NotMatched);
            Assert.Equal(StationOrbitClass.Match, reading.Class);
            Assert.Equal(D.StationPid, reading.StationPid);
            Assert.False(RouteStationOrbitGate.TryGetBlock(route, out _, out _));
            Assert.True(RouteDispatchEvaluator.CheckEligibility(route, 1150.0, new EligibleEnv()).Eligible);
            Assert.Contains(logLines, l => l.Contains("Station route reading seeded"));
        }

        // catches: a station off its recorded orbit not reaching the route as EndpointLost, the
        // reason missing its class, the backing mission's unit being cancelled (the route clock
        // needs it to consume the crossings), or a screen message for the route (the route's
        // own status text carries it).
        [Theory]
        [MemberData(nameof(NonMatchingStations))]
        public void RouteEligibility_StationDoesNotMatch_EndpointLostWithTheReason(string kind)
        {
            Route route = StationRoute();
            Fixture f = DockFixture(StationFor(kind));
            Assert.Equal(1, BuildBacking(f, route).Count);
            Assert.Empty(screenMessages);

            RouteDispatchEvaluator.EligibilityResult result =
                RouteDispatchEvaluator.CheckEligibility(route, 1150.0, new EligibleEnv());
            Assert.False(result.Eligible);
            Assert.Equal(EndpointLost, result.Kind);
            Assert.Equal("stop-0-endpoint-station-off-orbit:" + kind, result.Reason);
            Assert.Equal(0.0, result.Shortfall);
        }

        // catches: the gate reaching a stop that is not the station (another vessel, a surface
        // base, a station of another launch), a route that is not a loop route, or a ground
        // meeting (a rover docking with a base reads NotAnOrbit by construction).
        [Fact]
        public void RouteGate_OnlyTheStationStopOfALoopRoute_IsHeld()
        {
            Route route = StationRoute();
            Fixture f = DockFixture(MovedStation());
            BuildBacking(f, route);
            Assert.True(RouteStationOrbitGate.TryGetBlock(route, out int stop, out _));
            Assert.Equal(0, stop);

            Route otherPid = StationRoute();
            otherPid.Stops[0].Endpoint.VesselPersistentId = D.StationPid + 1;
            otherPid.Stops[0].Endpoint.LaunchGuid = null;
            Assert.False(RouteStationOrbitGate.TryGetBlock(otherPid, out _, out _));

            Route otherLaunch = StationRoute();
            otherLaunch.Stops[0].Endpoint.LaunchGuid = "0123456789abcdef0123456789abcdef";
            Assert.False(RouteStationOrbitGate.TryGetBlock(otherLaunch, out _, out _));

            Route surface = StationRoute();
            surface.Stops[0].Endpoint.IsSurface = true;
            Assert.False(RouteStationOrbitGate.TryGetBlock(surface, out _, out _));

            Route notLoop = StationRoute();
            notLoop.BackingMissionTreeId = null;
            Assert.False(RouteStationOrbitGate.TryGetBlock(notLoop, out _, out _));

            Route twoStops = StationRoute();
            twoStops.Stops.Insert(0, new RouteStop { Endpoint = new RouteEndpoint { VesselPersistentId = 5u } });
            Assert.True(RouteStationOrbitGate.TryGetBlock(twoStops, out int second, out _));
            Assert.Equal(1, second);
            Assert.Equal("stop-1-endpoint-station-off-orbit:Moved",
                RouteDispatchEvaluator.CheckEligibility(twoStops, 1150.0, new EligibleEnv()).Reason);
        }

        [Fact]
        public void RouteGate_GroundMeeting_NeverHeld()
        {
            Route route = StationRoute();
            Fixture f = DockFixture(LandedStation());
            TrackSection sec = f.Committed[0].TrackSections[0];
            sec.environment = SegmentEnvironment.SurfaceStationary;
            f.Committed[0].TrackSections[0] = sec;
            BuildBacking(f, route);
            Assert.False(RouteStationOrbitGate.TryGetBlock(route, out _, out _));
            Assert.True(RouteDispatchEvaluator.CheckEligibility(route, 1150.0, new EligibleEnv()).Eligible);
        }

        // catches: a reading surviving a load (it describes the station before the load; the
        // first build after it reads again).
        [Fact]
        public void RouteReading_ResetForLoad_DropsIt()
        {
            Route route = StationRoute();
            BuildBacking(DockFixture(MovedStation()), route);
            Assert.True(RouteStationOrbitGate.TryGetBlock(route, out _, out _));
            StationLoopCancel.ResetForLoad();
            Assert.False(StationLoopCancel.TryGetRouteBackingReading(
                RouteBackingMission.MissionIdFor(route), out _));
            Assert.False(RouteStationOrbitGate.TryGetBlock(route, out _, out _));
        }

        // --- Through the real loop crossing ---

        // catches (fable review E4): an in-session load clearing the route's station reading
        // while the route keeps its cached loop unit (only a Cold load reloads routes), so the
        // route tick's cache hit left the gate with no reading and a dock crossing in that window
        // dispatched and delivered to a station that no longer passes the meeting point. The
        // route's loop clock rebuilds once per load (station-readings-reset), and that build reads
        // the station again before the crossing check. Drives the live cached resolve over the
        // dock fixture's committed tree, not the resolver seam.
        [Fact]
        public void LoopCrossing_AfterAnInSessionLoad_TheCachedResolveReadsTheStationAgain()
        {
            Route route = StationRoute("route-load");
            route.LoopAnchorUT = 100.0;
            route.RecordedDockUT = D.DockUT;
            RouteStore.AddRoute(route);
            InstallLoopSeams();
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            Fixture f = DockFixture(MovedStation());
            RecordingStore.ResetForTesting();
            try
            {
                foreach (Recording r in f.Committed)
                    RecordingStore.AddCommittedInternal(r);
                RecordingStore.CommittedTrees.Add(f.Tree);
                RouteOrchestrator.LoopUnitBodyInfoForTesting = f.Source;
                var env = new EligibleEnv();

                // The route tick builds the unit (the live resolve) and reads the station: held.
                // The second tick rebuilds once (the signature folds the station the first build
                // read, StationLockMemo); from then on the cache holds.
                RouteOrchestrator.Tick(150.0, env);
                RouteOrchestrator.Tick(155.0, env);
                Assert.True(route.LoopUnitBuilderSignature != null && route.CachedLoopUnit.HasValue, "no unit");
                Assert.True(RouteStationOrbitGate.TryGetBlock(route, out _, out _), "not held before the load");
                string signature = route.LoopUnitBuilderSignature;
                RouteOrchestrator.Tick(160.0, env);
                Assert.Equal(signature, route.LoopUnitBuilderSignature);
                int epochBefore = route.LoopUnitStationReadingsEpoch;

                // An in-session load: the reading is gone, the route and its cache stay.
                StationLoopCancel.ResetForLoad();
                Assert.False(RouteStationOrbitGate.TryGetBlock(route, out _, out _));
                Assert.NotNull(route.LoopUnitBuilderSignature);

                // Every crossing of the next cycles is held: the first resolve after the load
                // rebuilt (it read the station again) before the crossing check.
                for (double ut = 165.0; ut <= 1500.0; ut += 5.0)
                    RouteOrchestrator.Tick(ut, env);
                Assert.Equal(0, originDebits);
                Assert.Equal(0, deliveries);
                Assert.True(route.SkippedCycles >= 1, "no crossing was reached");
                Assert.Contains(logLines, l => l.Contains("loop-unit cache rebuilt reason=station-readings-reset"));
                Assert.NotEqual(epochBefore, route.LoopUnitStationReadingsEpoch);
                Assert.Equal(StationLoopCancel.ReadingsEpoch, route.LoopUnitStationReadingsEpoch);
                Assert.True(RouteStationOrbitGate.TryGetBlock(route, out _, out _), "not held after the ticks");
                Assert.Equal(0, route.CompletedCycles);
                Assert.Empty(RowsOf(route, RouteEventType.RouteDispatched));
                Assert.Empty(RowsOf(route, RouteEventType.RouteCargoDelivered));
                Assert.Equal("stop-0-endpoint-station-off-orbit:Moved", RowsOf(route, RouteEventType.RouteHeld)[0].RouteEndpointReason);

                // The control: after another load with the station back, the first tick reads
                // it again as matched, so the route is not held (it then runs at its next
                // crossing, LoopCrossing_StationMatches_Dispatches).
                f.Source.Station = MatchStation();
                StationLoopCancel.ResetForLoad();
                RouteOrchestrator.Tick(1505.0, env);
                Assert.True(StationLoopCancel.TryGetRouteBackingReading(
                    RouteBackingMission.MissionIdFor(route), out StationLoopReading back));
                Assert.False(back.NotMatched);
                Assert.False(RouteStationOrbitGate.TryGetBlock(route, out _, out _));
            }
            finally
            {
                RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
                RecordingStore.ResetForTesting();
            }
        }

        // catches: the cache-hit decision ignoring the readings epoch (the review E4 window) or
        // reporting it ahead of a real input change.
        [Fact]
        public void LoopUnitCache_RebuildReason_ReadsTheStationReadingsEpochLast()
        {
            Assert.Equal("first-build", RouteOrchestrator.DecideLoopUnitRebuildReason(false, false, false, false));
            Assert.Equal("builder-inputs-changed", RouteOrchestrator.DecideLoopUnitRebuildReason(true, false, true, false));
            Assert.Equal("tree-topology-changed", RouteOrchestrator.DecideLoopUnitRebuildReason(true, true, false, false));
            Assert.Equal("station-readings-reset", RouteOrchestrator.DecideLoopUnitRebuildReason(true, true, true, false));
            Assert.Null(RouteOrchestrator.DecideLoopUnitRebuildReason(true, true, true, true));

            int e0 = StationLoopCancel.ReadingsEpoch;
            StationLoopCancel.ResetForLoad();
            Assert.NotEqual(e0, StationLoopCancel.ReadingsEpoch);
        }


        // catches: a held run that still dispatches, debits the origin or delivers; a RouteHeld
        // row per crossing or per flicker instead of one per hold episode and reason; a
        // RouteEndpointLost row or a status change for a standing station condition (the route
        // must resume by itself); the route not resuming at the first crossing after the station
        // is back; any ledger row (Logistics has no money).
        [Fact]
        public void LoopCrossings_HeldWhileOffOrbit_OneRowPerReason_ResumesOnMatch()
        {
            Route route = StationRoute();
            RouteStore.AddRoute(route);
            InstallLoopSeams();
            var env = new EligibleEnv();
            Fixture f = DockFixture(MovedStation());
            BuildBacking(f, route);

            RouteOrchestrator.Tick(1150.0, env);           // cycle 0: held, Moved
            f.Source.Station = MatchStation();
            BuildBacking(f, route);                        // flicker between crossings
            f.Source.Station = MovedStation(25000.0);
            BuildBacking(f, route);
            RouteOrchestrator.Tick(1450.0, env);           // cycle 1: held, same reason
            f.Source.Station = default(StationLiveOrbit);
            BuildBacking(f, route);
            RouteOrchestrator.Tick(1750.0, env);           // cycle 2: held, Gone (new reason)

            Assert.Equal(3, route.SkippedCycles);
            Assert.Equal(0, route.CompletedCycles);
            Assert.Equal(0, originDebits);
            Assert.Equal(0, deliveries);
            Assert.Empty(RowsOf(route, RouteEventType.RouteDispatched));
            Assert.Empty(RowsOf(route, RouteEventType.RouteCargoDebited));
            Assert.Empty(RowsOf(route, RouteEventType.RouteCargoDelivered));
            Assert.Empty(RowsOf(route, RouteEventType.RouteEndpointLost));
            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.Empty(Ledger.Actions);

            List<RouteEvent> held = RowsOf(route, RouteEventType.RouteHeld);
            Assert.Equal(2, held.Count);
            Assert.Equal(EndpointLost, held[0].RouteHoldKind);
            Assert.Equal("stop-0-endpoint-station-off-orbit:Moved", held[0].RouteEndpointReason);
            Assert.Equal(1150.0, held[0].UT);
            Assert.Equal("stop-0-endpoint-station-off-orbit:Gone", held[1].RouteEndpointReason);
            Assert.Equal(EndpointLost, route.LastHoldKind);
            Assert.Equal("stop-0-endpoint-station-off-orbit:Gone", route.LastHoldDetail);

            // The station is back: the next crossing runs, by itself.
            f.Source.Station = MatchStation();
            BuildBacking(f, route);
            RouteOrchestrator.Tick(2050.0, env);
            Assert.Equal(1, originDebits);
            Assert.Equal(1, deliveries);
            Assert.Equal(1, route.CompletedCycles);
            Assert.Single(RowsOf(route, RouteEventType.RouteDispatched));
            Assert.Single(RowsOf(route, RouteEventType.RouteCargoDelivered));
            Assert.Equal(2, RowsOf(route, RouteEventType.RouteHeld).Count);
            Assert.Empty(RowsOf(route, RouteEventType.RouteEndpointLost));
            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.Empty(Ledger.Actions);
        }

        // catches: the station gate holding a run the station allows (a matched station must
        // dispatch exactly as before step 7).
        [Fact]
        public void LoopCrossing_StationMatches_Dispatches()
        {
            Route route = StationRoute();
            RouteStore.AddRoute(route);
            InstallLoopSeams();
            BuildBacking(DockFixture(MatchStation()), route);

            RouteOrchestrator.Tick(1150.0, new EligibleEnv());

            Assert.Equal(1, originDebits);
            Assert.Equal(1, deliveries);
            Assert.Equal(0, route.SkippedCycles);
            Assert.Empty(RowsOf(route, RouteEventType.RouteHeld));
        }

        // --- The ghost and the text ---

        // catches: a held route still drawing its ghost (it would replay a docking to a station
        // that is not there), or a matched route's ghost hidden.
        [Fact]
        public void GhostSelector_HidesTheRouteWhileOffOrbit_ShowsItOnMatch()
        {
            Route route = StationRoute();
            RouteStore.AddRoute(route);
            Fixture f = DockFixture(MovedStation());
            BuildBacking(f, route);
            Assert.Empty(RouteGhostDriverSelector.SelectGhostDrivingBackingMissions(
                RouteStore.CommittedRoutes, 1100.0));

            f.Source.Station = MatchStation();
            BuildBacking(f, route);
            IReadOnlyList<Mission> shown = RouteGhostDriverSelector.SelectGhostDrivingBackingMissions(
                RouteStore.CommittedRoutes, 1100.0);
            Assert.Single(shown);
            Assert.Equal(RouteBackingMission.MissionIdFor(route), shown[0].Id);
        }

        // catches: the off-orbit hold reading as the generic "destination lost" text (which
        // points the player at Re-scan or Delete), or the token drifting from what the
        // presentation keys on.
        [Fact]
        public void HoldText_NamesTheStationOffItsOrbit()
        {
            string detail = RouteStationOrbitGate.FormatDetail(0, StationOrbitClass.Moved);
            Assert.True(RouteStationOrbitGate.IsStationOffOrbitHold(detail));
            Assert.Equal(LogisticsHoldClauses.DestinationStationOffOrbit,
                LogisticsHoldPresentation.DescribeHold(EndpointLost, detail, 0.0));
            Assert.Equal(LogisticsHoldClauses.CompactDestinationStationOffOrbit,
                LogisticsHoldPresentation.CompactHold(EndpointLost, detail, 0.0));
            Assert.Equal("Held: " + LogisticsHoldClauses.DestinationStationOffOrbit + ".",
                LogisticsHoldPresentation.FormatStandingHoldLine(
                    LogisticsHoldPresentation.DescribeHold(EndpointLost, detail, 0.0)));
            // An origin token is not the station hold.
            Assert.NotEqual(LogisticsHoldClauses.DestinationStationOffOrbit,
                LogisticsHoldPresentation.DescribeHold(EndpointLost, "origin-pid-miss", 0.0));
            Assert.NotEqual(LogisticsHoldClauses.DestinationStationOffOrbit,
                LogisticsHoldPresentation.DescribeHold(EndpointLost, "stop-0-pid-miss", 0.0));
        }
    }
}
