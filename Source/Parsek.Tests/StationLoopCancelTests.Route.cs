using System;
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
            // The window counts below decide where a tick stops, not a loaded machine's clock.
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            RouteOrchestrator.OriginDebitApplierForTesting = (r, ut, e, due) =>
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
            Assert.False(RouteStationOrbitGate.TryGetBlock(route, RouteBackingMission.MissionIdFor(route), out _, out _));
            Assert.True(RouteDispatchEvaluator.CheckEligibility(route, 1150.0, new EligibleEnv()).Eligible);
            Assert.Contains(logLines, l => l.Contains("Station route reading seeded")
                && l.Contains("class=Match") && l.Contains(" lock=Locked -> the route runs"));
        }

        // catches: a station off its recorded orbit not reaching the route as EndpointLost, the
        // reason missing its class, the backing mission's unit being cancelled (the route clock
        // needs it to consume the crossings), or a screen message from the backing mission's
        // build (the route's messages come from the route tick, RouteHold_* below).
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
            Assert.True(RouteStationOrbitGate.TryGetBlock(route, RouteBackingMission.MissionIdFor(route), out int stop, out _));
            Assert.Equal(0, stop);

            Route otherPid = StationRoute();
            otherPid.Stops[0].Endpoint.VesselPersistentId = D.StationPid + 1;
            otherPid.Stops[0].Endpoint.LaunchGuid = null;
            Assert.False(RouteStationOrbitGate.TryGetBlock(otherPid, RouteBackingMission.MissionIdFor(otherPid), out _, out _));

            Route otherLaunch = StationRoute();
            otherLaunch.Stops[0].Endpoint.LaunchGuid = "0123456789abcdef0123456789abcdef";
            Assert.False(RouteStationOrbitGate.TryGetBlock(otherLaunch, RouteBackingMission.MissionIdFor(otherLaunch), out _, out _));

            Route surface = StationRoute();
            surface.Stops[0].Endpoint.IsSurface = true;
            Assert.False(RouteStationOrbitGate.TryGetBlock(surface, RouteBackingMission.MissionIdFor(surface), out _, out _));

            Route notLoop = StationRoute();
            notLoop.BackingMissionTreeId = null;
            Assert.False(RouteStationOrbitGate.TryGetBlock(notLoop, RouteBackingMission.MissionIdFor(notLoop), out _, out _));

            Route twoStops = StationRoute();
            twoStops.Stops.Insert(0, new RouteStop { Endpoint = new RouteEndpoint { VesselPersistentId = 5u } });
            Assert.True(RouteStationOrbitGate.TryGetBlock(twoStops, RouteBackingMission.MissionIdFor(twoStops), out int second, out _));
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
            Assert.False(RouteStationOrbitGate.TryGetBlock(route, RouteBackingMission.MissionIdFor(route), out _, out _));
            Assert.True(RouteDispatchEvaluator.CheckEligibility(route, 1150.0, new EligibleEnv()).Eligible);
        }

        // catches: a reading surviving a load (it describes the station before the load; the
        // first build after it reads again).
        [Fact]
        public void RouteReading_ResetForLoad_DropsIt()
        {
            Route route = StationRoute();
            BuildBacking(DockFixture(MovedStation()), route);
            Assert.True(RouteStationOrbitGate.TryGetBlock(route, RouteBackingMission.MissionIdFor(route), out _, out _));
            StationLoopCancel.ResetForLoad();
            Assert.False(StationLoopCancel.TryGetRouteBackingReading(
                RouteBackingMission.MissionIdFor(route), out _));
            Assert.False(RouteStationOrbitGate.TryGetBlock(route, RouteBackingMission.MissionIdFor(route), out _, out _));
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
                Assert.True(RouteStationOrbitGate.TryGetBlock(route, RouteBackingMission.MissionIdFor(route), out _, out _), "not held before the load");
                string signature = route.LoopUnitBuilderSignature;
                RouteOrchestrator.Tick(160.0, env);
                Assert.Equal(signature, route.LoopUnitBuilderSignature);
                int epochBefore = route.LoopUnitStationReadingsEpoch;

                // An in-session load: the reading is gone, the route and its cache stay.
                StationLoopCancel.ResetForLoad();
                Assert.False(RouteStationOrbitGate.TryGetBlock(route, RouteBackingMission.MissionIdFor(route), out _, out _));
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
                Assert.True(RouteStationOrbitGate.TryGetBlock(route, RouteBackingMission.MissionIdFor(route), out _, out _), "not held after the ticks");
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
                Assert.False(RouteStationOrbitGate.TryGetBlock(route, RouteBackingMission.MissionIdFor(route), out _, out _));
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

        // --- The route's clock across the hold ---

        // The backing unit's clock follows the station reading, as in the LSD-6 flight: a locked
        // station times the loop to it (cadence 2000, anchor 4400, dock 1150 + 2000 n + 3400:
        // docks at 4550, 6550, 8550, 10550, 12550), a moved one drops the lock and the loop runs
        // on its plain clock (cadence 300, anchor 4200: docks at 4350 + 300 n). Same span [1000,
        // 1300] and recorded dock 1150 on both.
        private bool stationMoved;

        private void InstallStationClockSeams()
        {
            InstallLoopSeams();
            var locked = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1300.0,
                cadenceSeconds: 2000.0, phaseAnchorUT: 4400.0);
            var plain = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1300.0,
                cadenceSeconds: 300.0, phaseAnchorUT: 4200.0);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => stationMoved ? plain : locked;
        }

        private void SetStation(Fixture f, Route route, bool moved)
        {
            stationMoved = moved;
            f.Source.Station = moved ? MovedStation() : MatchStation();
            BuildBacking(f, route);
        }

        private static List<double> DeliveryUTsOf(Route route)
            => RowsOf(route, RouteEventType.RouteCargoDelivered).Select(e => e.UT).ToList();

        // catches (LSD-6, 2026-12-19): the cycle cursor a held crossing snapped on the moved
        // station's clock (window 12 of the 300 s clock) carried verbatim onto the locked clock
        // when the station is back, where window 12 is twenty days away: the route never runs
        // again. Carried over, the held windows stay unowed, the route runs at the next due
        // window of its own timing (8550), once per window after it, and a warp jump over one
        // window fires it once.
        [Fact]
        public void RouteHold_ClockChangesWithTheStation_ResumesAtTheNextDueWindowOnce()
        {
            Route route = StationRoute();
            RouteStore.AddRoute(route);
            InstallStationClockSeams();
            var env = new EligibleEnv();
            Fixture f = DockFixture(MatchStation());
            SetStation(f, route, moved: false);

            RouteOrchestrator.Tick(4210.0, env);           // locked clock, before its anchor
            SetStation(f, route, moved: true);
            RouteOrchestrator.Tick(4225.0, env);           // plain clock, before its first dock
            RouteOrchestrator.Tick(8000.0, env);           // plain windows 0..12 owed (warp catch-up), each held
            Assert.Equal(13, route.SkippedCycles);
            Assert.Single(RowsOf(route, RouteEventType.RouteHeld));
            Assert.Empty(DeliveryUTsOf(route));

            SetStation(f, route, moved: false);
            RouteOrchestrator.Tick(8004.0, env);           // window 1 (6550) passed in the hold: not owed
            RouteOrchestrator.Tick(8549.0, env);
            Assert.Empty(DeliveryUTsOf(route));
            Assert.Equal(1L, route.LastObservedLoopCycleIndex);

            RouteOrchestrator.Tick(8551.0, env);           // window 2's dock
            RouteOrchestrator.Tick(8600.0, env);
            Assert.Equal(new[] { 8551.0 }, DeliveryUTsOf(route));

            RouteOrchestrator.Tick(12000.0, env);          // a jump past window 3 (10550)
            RouteOrchestrator.Tick(12549.0, env);
            RouteOrchestrator.Tick(12551.0, env);          // window 4
            Assert.Equal(new[] { 8551.0, 12000.0, 12551.0 }, DeliveryUTsOf(route));
            Assert.Equal(3, route.CompletedCycles);
            Assert.Equal(13, route.SkippedCycles);
            Assert.Equal(3, deliveries);
            Assert.Equal(3, originDebits);
            Assert.Contains(logLines, l => l.Contains("Route cursor clock:")
                && l.Contains("cadence=300 anchor=4200 to cadence=2000 anchor=4400")
                && l.Contains("lastObserved 12->1"));
        }

        // catches the mirror: a window delivered on the locked clock (window 1, 6550) owed again
        // after the station moved and came back (the cursor carried verbatim onto the plain clock
        // and back, or converted on one side only), or the route stalling after the return. A
        // move and return between two ticks owes nothing; a longer hold holds the plain clock's
        // windows and the route resumes at window 2.
        [Fact]
        public void RouteHold_WindowDeliveredBeforeTheMove_NotOwedAgainAfterTheReturn()
        {
            Route route = StationRoute();
            RouteStore.AddRoute(route);
            InstallStationClockSeams();
            var env = new EligibleEnv();
            Fixture f = DockFixture(MatchStation());
            SetStation(f, route, moved: false);

            RouteOrchestrator.Tick(4560.0, env);           // window 0
            RouteOrchestrator.Tick(6560.0, env);           // window 1
            Assert.Equal(new[] { 4560.0, 6560.0 }, DeliveryUTsOf(route));

            // Moved and back between two ticks.
            SetStation(f, route, moved: true);
            RouteOrchestrator.Tick(6600.0, env);
            SetStation(f, route, moved: false);
            RouteOrchestrator.Tick(6610.0, env);
            Assert.Equal(1L, route.LastObservedLoopCycleIndex);

            // Moved across a plain-clock window, then back.
            SetStation(f, route, moved: true);
            RouteOrchestrator.Tick(6620.0, env);
            RouteOrchestrator.Tick(6760.0, env);           // plain window 8 (6750): held
            Assert.Equal(1, route.SkippedCycles);
            SetStation(f, route, moved: false);
            RouteOrchestrator.Tick(6800.0, env);
            RouteOrchestrator.Tick(8549.0, env);
            Assert.Equal(new[] { 4560.0, 6560.0 }, DeliveryUTsOf(route));

            RouteOrchestrator.Tick(8551.0, env);           // window 2
            Assert.Equal(new[] { 4560.0, 6560.0, 8551.0 }, DeliveryUTsOf(route));
            Assert.Equal(3, route.CompletedCycles);
            Assert.Equal(1, route.SkippedCycles);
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

        // --- The route's station hold messages (owner request 2026-12-12) ---

        private List<string> RouteHoldMessages()
            => screenMessages.FindAll(m => m.StartsWith("Supply route ", System.StringComparison.Ordinal));

        // catches: no message when a route stops delivering because its station moved (the
        // owner's request: the player must learn that moving the station paused the route), a
        // message per tick instead of per transition, a message for a change of cause while
        // still held, or no message when it resumes.
        [Fact]
        public void RouteHold_OneMessageIntoAndOutOfTheHold_NeverOnTheSeed()
        {
            Route route = StationRoute();
            RouteStore.AddRoute(route);
            InstallLoopSeams();
            var env = new EligibleEnv();
            Fixture f = DockFixture(MatchStation());
            BuildBacking(f, route);

            RouteOrchestrator.Tick(1100.0, env);           // seeds: running, no message
            RouteOrchestrator.Tick(1101.0, env);
            Assert.Empty(RouteHoldMessages());
            Assert.Contains(logLines, l => l.Contains("Station route hold seeded") && l.Contains("held=false"));

            f.Source.Station = MovedStation();
            BuildBacking(f, route);
            RouteOrchestrator.Tick(1102.0, env);
            RouteOrchestrator.Tick(1103.0, env);
            RouteOrchestrator.Tick(1104.0, env);
            Assert.Equal(new[]
            {
                "Supply route Station Supply paused: Station Alpha was moved off the orbit the route was"
                    + " recorded to (20.0 km off, the ship can follow it up to 6.5 km). Put it back to resume deliveries.",
            }, RouteHoldMessages());
            Assert.Contains(logLines, l => l.Contains("Station route hold screen message") && l.Contains(" held text='"));

            // Another cause while still held: noted, no message.
            clock += StationLoopCancel.MinMessageSpacingSeconds;
            f.Source.Station = OtherBodyStation();
            BuildBacking(f, route);
            RouteOrchestrator.Tick(1105.0, env);
            Assert.Single(RouteHoldMessages());
            Assert.Contains(logLines, l => l.Contains("Station route hold reading changed") && l.Contains("class=OtherBody"));

            clock += StationLoopCancel.MinMessageSpacingSeconds;
            f.Source.Station = MatchStation();
            BuildBacking(f, route);
            RouteOrchestrator.Tick(1106.0, env);
            RouteOrchestrator.Tick(1107.0, env);
            Assert.Equal(2, RouteHoldMessages().Count);
            Assert.Equal("Supply route Station Supply resumed: Station Alpha is back on its recorded orbit.",
                RouteHoldMessages()[1]);
        }

        // catches: GAP4-1, the standing hold written into a copy of the row's values, so the window
        // showed a healthy route until the next dock crossing recorded the held run.
        [Fact]
        public void LogisticsWindow_ShowsTheStandingStationHoldBeforeAnyRunIsHeld()
        {
            Route route = StationRoute();
            RouteStore.AddRoute(route);
            InstallLoopSeams();
            BuildBacking(DockFixture(MovedStation()), route);

            var leg = new LogisticsWindowUI.RouteLegibility();
            LogisticsWindowUI.ApplyStandingEndpointHold(route, ref leg, 1100.0,
                (RouteEndpoint e, out string reason) => { reason = string.Empty; return true; }, null);
            Assert.Equal("Held: " + LogisticsHoldClauses.CompactDestinationStationMoved, leg.HoldCellText);
            // How far off it is, inside the same clause (owner, 2026-12-29).
            Assert.Equal("Held: " + LogisticsHoldPresentation.WithHowFarOff(
                LogisticsHoldClauses.DestinationStationMovedOffOrbit, "20.0 km off, the ship can follow it up to 6.5 km") + ".", leg.HoldText);
            Assert.Contains("was recorded to (20.0 km off, the ship can follow it up to 6.5 km) - deliveries resume", leg.HoldText);
        }

        // catches: a load (or the first tick ever) announcing a hold the save already had, or a
        // route that stopped running (paused by the player) announcing on its return.
        [Fact]
        public void RouteHold_AfterALoadOrAPause_TheFirstTickSeedsWithoutAMessage()
        {
            Route route = StationRoute();
            RouteStore.AddRoute(route);
            InstallLoopSeams();
            var env = new EligibleEnv();
            Fixture f = DockFixture(MovedStation());
            BuildBacking(f, route);
            RouteOrchestrator.Tick(1100.0, env);           // held from the first reading: seed
            Assert.Empty(RouteHoldMessages());
            Assert.Contains(logLines, l => l.Contains("Station route hold seeded") && l.Contains("held=true")
                && l.Contains("class=Moved"));

            StationLoopCancel.ResetForLoad();              // a load: the memory and the reading go
            clock += StationLoopCancel.MinMessageSpacingSeconds;
            f.Source.Station = MatchStation();
            BuildBacking(f, route);
            RouteOrchestrator.Tick(1101.0, env);           // matched now: seeds again, no resume message
            Assert.Empty(RouteHoldMessages());

            // A paused route runs nothing and forgets; its return seeds.
            route.TransitionTo(RouteStatus.Paused, "test-pause");
            RouteOrchestrator.Tick(1102.0, env);
            Assert.Contains(logLines, l => l.Contains("Station route hold memory dropped"));
            f.Source.Station = MovedStation();
            BuildBacking(f, route);
            clock += StationLoopCancel.MinMessageSpacingSeconds;
            route.TransitionTo(RouteStatus.Active, "test-resume");
            RouteOrchestrator.Tick(1103.0, env);
            Assert.Empty(RouteHoldMessages());
            Assert.Equal(EndpointLost, RouteDispatchEvaluator.CheckEligibility(route, 1150.0, env).Kind);
        }

        // catches: a held route whose backing flight stops meeting a station (its reading is
        // dropped) posting "resumed" for a station that never came back (clean review of the
        // pause messages, 2026-12-12): the hold memory is forgotten without a message.
        [Fact]
        public void RouteHold_ReadingDropped_ForgetsWithoutAResumedMessage()
        {
            Route route = StationRoute();
            RouteStore.AddRoute(route);
            StationLoopCancel.ObserveRouteHold(route.Id, route.Name, true, new StationLoopReading
            {
                NotMatched = true, Class = StationOrbitClass.Moved, Miss100 = 20,
                StationPid = 1u, StationName = "Station Alpha",
            });
            Assert.Contains(logLines, l => l.Contains("Station route hold seeded") && l.Contains("held=true"));

            clock += StationLoopCancel.MinMessageSpacingSeconds;
            RouteStationOrbitGate.ObserveHold(route, route.Id + "-no-reading");

            Assert.Empty(RouteHoldMessages());
            Assert.Contains(logLines, l => l.Contains("Station route hold memory dropped") && l.Contains(route.Id));
        }

        // catches: a message for a route whose station is not one of its stops (it is never
        // held: the player did not set it up as a station dock), or for a matched station.
        [Fact]
        public void RouteHold_ARouteNotHeldForItsStation_NeverPosts()
        {
            Route route = StationRoute();
            route.Stops[0].Endpoint.VesselPersistentId = D.StationPid + 1;
            route.Stops[0].Endpoint.LaunchGuid = null;
            RouteStore.AddRoute(route);
            InstallLoopSeams();
            var env = new EligibleEnv();
            Fixture f = DockFixture(MatchStation());
            BuildBacking(f, route);
            RouteOrchestrator.Tick(1100.0, env);
            for (int i = 0; i < 3; i++)
            {
                clock += StationLoopCancel.MinMessageSpacingSeconds;
                f.Source.Station = i % 2 == 0 ? MovedStation() : MatchStation();
                BuildBacking(f, route);
                RouteOrchestrator.Tick(1101.0 + i, env);
            }
            Assert.Empty(RouteHoldMessages());
            Assert.DoesNotContain(logLines, l => l.Contains("Station route hold screen message"));
        }

        // catches: a station flickering across the limit posting a route message per flip, or
        // a transition the spacing blocked posting later.
        [Fact]
        public void RouteHold_FlickerInsideTheSpacing_SuppressedAndNeverPostedLater()
        {
            Route route = StationRoute();
            RouteStore.AddRoute(route);
            InstallLoopSeams();
            var env = new EligibleEnv();
            Fixture f = DockFixture(MatchStation());
            BuildBacking(f, route);
            RouteOrchestrator.Tick(1100.0, env);
            f.Source.Station = MovedStation();
            BuildBacking(f, route);
            RouteOrchestrator.Tick(1101.0, env);
            Assert.Single(RouteHoldMessages());

            clock += 1.0;
            f.Source.Station = MatchStation();
            BuildBacking(f, route);
            RouteOrchestrator.Tick(1102.0, env);           // the resume, inside the spacing
            Assert.Single(RouteHoldMessages());
            Assert.Contains(logLines, l => l.Contains("Station route hold screen message suppressed")
                && l.Contains("released") && l.Contains("not posted later"));
            for (int i = 0; i < 3; i++)
            {
                clock += StationLoopCancel.MinMessageSpacingSeconds;
                RouteOrchestrator.Tick(1103.0 + i, env);
            }
            Assert.Single(RouteHoldMessages());
        }

        // catches: the speed cause lost between the reading and the hold detail (the Logistics
        // text would name a distance move for a station that only changed speed), or the
        // detail's speed flag breaking the off-orbit token the presentation keys on.
        [Fact]
        public void RouteReading_SpeedOnlyMove_CarriedIntoTheDetailAndTheText()
        {
            Route route = StationRoute();
            string backing = RouteBackingMission.MissionIdFor(route);
            var result = new StationLockResult
            {
                State = StationLockState.NotMatched,
                HaveCandidate = true,
                LiveRead = true,
                StationName = "Station Alpha",
                Candidate = new StationMeetingCandidate
                {
                    Origin = StationMeetingOrigin.DockBranchPoint,
                    StationPid = D.StationPid,
                    StationGuid = D.StationGuid,
                },
                Match = new StationOrbitMatchResult
                {
                    Class = StationOrbitClass.Moved,
                    MovedBySpeed = true,
                    MissDistanceMeters = 3.0,
                    MoveLimitMeters = 500.0,
                    SpeedDeltaMetersPerSecond = 2.5,
                },
            };
            StationLoopCancel.ObserveRouteBacking(LoopMission(backing), result, new List<Recording>());
            Assert.True(StationLoopCancel.TryGetRouteBackingReading(backing, out StationLoopReading reading));
            Assert.True(reading.MovedBySpeed);
            Assert.True(RouteStationOrbitGate.TryGetBlock(route, RouteBackingMission.MissionIdFor(route), out int stop, out StationLoopReading blocked));
            string detail = RouteStationOrbitGate.FormatDetail(stop, blocked);
            Assert.Equal("stop-0-endpoint-station-off-orbit:Moved:speed", detail);
            Assert.Equal(detail, RouteDispatchEvaluator.CheckEligibility(route, 1150.0, new EligibleEnv()).Reason);
            Assert.Equal(LogisticsHoldClauses.DestinationStationAtDifferentSpeed,
                LogisticsHoldPresentation.DescribeHold(EndpointLost, detail, 0.0));

            // The speed flag clears when the same reading is a distance move.
            result.Match.MovedBySpeed = false;
            StationLoopCancel.ObserveRouteBacking(LoopMission(backing), result, new List<Recording>());
            Assert.True(RouteStationOrbitGate.TryGetBlock(route, RouteBackingMission.MissionIdFor(route), out stop, out blocked));
            Assert.Equal("stop-0-endpoint-station-off-orbit:Moved", RouteStationOrbitGate.FormatDetail(stop, blocked));
        }

        // catches: the hold text not naming what changed about the station (owner request
        // 2026-12-12), a cause word drifting between the long and the compact form, a detail
        // written by an older build (no speed flag) or a newer one (an unknown word) failing to
        // read, or the Route History row keeping the live-route advice.
        [Theory]
        [InlineData("stop-0-endpoint-station-off-orbit:Moved", "DestinationStationMovedOffOrbit", "CompactDestinationStationMoved")]
        [InlineData("stop-0-endpoint-station-off-orbit:Moved:speed", "DestinationStationAtDifferentSpeed", "CompactDestinationStationAtDifferentSpeed")]
        [InlineData("stop-2-endpoint-station-off-orbit:OtherBody", "DestinationStationOrbitsOtherBody", "CompactDestinationStationOrbitsOtherBody")]
        [InlineData("stop-0-endpoint-station-off-orbit:NotAnOrbit", "DestinationStationNotInStableOrbit", "CompactDestinationStationNotInStableOrbit")]
        [InlineData("stop-0-endpoint-station-off-orbit:Gone", "DestinationStationGone", "CompactDestinationStationGone")]
        [InlineData("stop-0-endpoint-station-off-orbit:Drifted", "DestinationStationOffOrbit", "CompactDestinationStationOffOrbit")]
        [InlineData("stop-0-endpoint-station-off-orbit", "DestinationStationOffOrbit", "CompactDestinationStationOffOrbit")]
        public void HoldText_NamesWhatChangedAboutTheStation(string detail, string longName, string compactName)
        {
            string Clause(string name) => LogisticsHoldClauses.All.Single(c => c.Name == name).Format;
            Assert.True(RouteStationOrbitGate.IsStationOffOrbitHold(detail));
            Assert.Equal(Clause(longName), LogisticsHoldPresentation.DescribeHold(EndpointLost, detail, 0.0));
            Assert.Equal(Clause(compactName), LogisticsHoldPresentation.CompactHold(EndpointLost, detail, 0.0));
            string history = LogisticsHoldPresentation.DescribeHoldForHistory(EndpointLost, detail, 0.0, null);
            Assert.DoesNotContain(" - ", history);
            Assert.StartsWith("destination station ", history);
        }

        // catches: the cause parse accepting a detail that is not a station hold, or a speed
        // flag on a class other than Moved.
        [Fact]
        public void TryParseStationCause_ReadsTheClassAndTheSpeedFlag()
        {
            Assert.True(RouteStationOrbitGate.TryParseStationCause(
                RouteStationOrbitGate.FormatDetail(1, StationOrbitClass.Moved, true), out StationOrbitClass cls, out bool bySpeed));
            Assert.Equal(StationOrbitClass.Moved, cls);
            Assert.True(bySpeed);
            Assert.Equal("stop-1-endpoint-station-off-orbit:Gone", RouteStationOrbitGate.FormatDetail(1, StationOrbitClass.Gone, true));
            Assert.True(RouteStationOrbitGate.TryParseStationCause("stop-1-endpoint-station-off-orbit:Gone", out cls, out bySpeed));
            Assert.Equal(StationOrbitClass.Gone, cls);
            Assert.False(bySpeed);
            Assert.False(RouteStationOrbitGate.TryParseStationCause("stop-1-pid-miss", out _, out _));
            Assert.False(RouteStationOrbitGate.TryParseStationCause(null, out _, out _));
            Assert.False(RouteStationOrbitGate.TryParseStationCause("stop-1-endpoint-station-off-orbit:Match", out _, out _));
        }

        // catches: the off-orbit hold reading as the generic "destination lost" text (which
        // points the player at Re-scan or Delete), or the token drifting from what the
        // presentation keys on.
        [Fact]
        public void HoldText_NamesTheStationOffItsOrbit()
        {
            string detail = RouteStationOrbitGate.FormatDetail(0, StationOrbitClass.Moved);
            Assert.True(RouteStationOrbitGate.IsStationOffOrbitHold(detail));
            Assert.Equal(LogisticsHoldClauses.DestinationStationMovedOffOrbit,
                LogisticsHoldPresentation.DescribeHold(EndpointLost, detail, 0.0));
            Assert.Equal(LogisticsHoldClauses.CompactDestinationStationMoved,
                LogisticsHoldPresentation.CompactHold(EndpointLost, detail, 0.0));
            Assert.Equal("Held: " + LogisticsHoldClauses.DestinationStationMovedOffOrbit + ".",
                LogisticsHoldPresentation.FormatStandingHoldLine(
                    LogisticsHoldPresentation.DescribeHold(EndpointLost, detail, 0.0)));
            // An origin token is not the station hold.
            Assert.NotEqual(LogisticsHoldClauses.DestinationStationMovedOffOrbit,
                LogisticsHoldPresentation.DescribeHold(EndpointLost, "origin-pid-miss", 0.0));
            Assert.NotEqual(LogisticsHoldClauses.DestinationStationMovedOffOrbit,
                LogisticsHoldPresentation.DescribeHold(EndpointLost, "stop-0-pid-miss", 0.0));
        }
    }
}
