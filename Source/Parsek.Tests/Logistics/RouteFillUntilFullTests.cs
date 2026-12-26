using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Owner rulings 2026-12-23, flown through the production tick with production tank reads and
    /// writes on unloaded vessels: "we should definitely deliver something until B is full", checked
    /// when the ship arrives; the origin pays at each stop, only what that stop takes; what a later
    /// stop still needs stays in the origin, held against other routes; and a route paused between
    /// two stops finishes its run (ruling 2026-12-16).
    ///
    /// <para>S is the origin depot, P a pickup source, B and C are stations. Runs start every
    /// 400 s from UT 1000; the first stop is reached 150 s into a run, the second 300 s.</para>
    /// </summary>
    [Collection("Sequential")]
    public class RouteFillUntilFullTests : IDisposable
    {
        private const string LF = "LiquidFuel";
        private const uint S = 10u, P = 20u, B = 30u, C = 40u;
        private const double AtFirst = 1150.0, AtSecond = 1300.0;

        private readonly List<string> logLines = new List<string>();
        private readonly World world = new World();

        public RouteFillUntilFullTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            StartClean();
        }

        private static void StartClean()
        {
            Reset();
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1400.0, cadenceSeconds: 400.0, phaseAnchorUT: 1000.0);
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        internal static void Reset()
        {
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.DeliveryApplierForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteOrchestrator.PickupDebitApplierForTesting = null;
            RouteOrchestrator.RunRoomForTesting = null;
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            Ledger.ResetForTesting();
        }

        // ------------------------------------------------------------------
        // The world: unloaded vessels with one open LiquidFuel tank each
        // ------------------------------------------------------------------

        internal sealed class World : IRouteRuntimeEnvironment
        {
            private readonly Dictionary<uint, Vessel> vessels = new Dictionary<uint, Vessel>();
            private readonly Dictionary<uint, ProtoPartResourceSnapshot> tanks =
                new Dictionary<uint, ProtoPartResourceSnapshot>();

            internal double this[uint pid]
            {
                get => tanks[pid].amount;
                set => tanks[pid].amount = value;
            }

            internal void Lose(uint pid) => vessels.Remove(pid);

            internal void Place(uint pid, double amount, double capacity)
            {
                var tank = (ProtoPartResourceSnapshot)FormatterServices.GetUninitializedObject(
                    typeof(ProtoPartResourceSnapshot));
                tank.resourceName = LF;
                tank.amount = amount;
                tank.maxAmount = capacity;
                tank.flowState = true;
                var part = (ProtoPartSnapshot)FormatterServices.GetUninitializedObject(typeof(ProtoPartSnapshot));
                part.resources = new List<ProtoPartResourceSnapshot> { tank };
                var pv = (ProtoVessel)FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
                pv.protoPartSnapshots = new List<ProtoPartSnapshot> { part };
                var vessel = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
                // Alive to Unity's == without native code.
                typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(vessel, new IntPtr(1));
                vessel.persistentId = pid;
                vessel.vesselName = "vessel " + pid;
                vessel.loaded = false;
                vessel.packed = true;
                vessel.protoVessel = pv;
                vessels[pid] = vessel;
                tanks[pid] = tank;
            }

            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) =>
                TryResolveEndpointVessel(endpoint, out _, out reason);

            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason)
            {
                bool ok = vessels.TryGetValue(endpoint.VesselPersistentId, out vessel);
                reason = ok ? string.Empty : "unknown-pid";
                return ok;
            }

            private RouteRunForecast NewRun(Route route) =>
                RouteRunRoomReader.Forecast(route, RouteRunCargo.NewRun(route), 0, this, "test-gate");

            private double NetStored(Route route, uint pid, string name) => RoutePickupSourceGate.NettedAvailable(
                name == LF ? this[pid] : 0.0, RouteStore.OtherRoutesReservedFor(route.Id, pid, name));

            // The live environment's gate, over this world's vessels.
            public bool OriginHasCargo(Route route, out string lackingResource, out double shortfall)
            {
                RouteRunForecast run = NewRun(route);
                lackingResource = string.Empty;
                shortfall = 0.0;
                uint pid = route.Origin.VesselPersistentId;
                string runId = RouteOrchestrator.RunIdOfCheck(route);
                if (RouteRunCargo.OriginPays(route) && !RoutePickupSourceGate.OriginCoversNetOfOtherRoutes(
                        run.OriginFrom(0).With(route.PendingCirclingFuel).Resources, name => name == LF ? this[pid] : 0.0,
                        name => RouteStore.OtherRoutesReservedFor(route.Id, pid, name, runId),
                        out lackingResource, out shortfall, out bool reserved, out _, out _))
                {
                    if (reserved && RouteStore.TryGetReservingRoute(pid, lackingResource, route.Id, out string by, out _, runId))
                        lackingResource = RoutePickupSourceGate.BuildReservedHoldToken(pid, "source", lackingResource, by);
                    return false;
                }
                if (route.JudgesLaunch)
                    return true;
                Assert.True(RoutePickupSourceGate.TryBuildSourceGroups(route, run,
                    endpoint => RoutePickupSourceGate.PickupSourceResolution.Ok(
                        endpoint.VesselPersistentId, "source",
                        name => NetStored(route, endpoint.VesselPersistentId, name), hash => 0),
                    out List<RoutePickupSourceGate.PickupSourceGroup> groups, out _));
                RoutePickupSourceGate.GateResult gate = RoutePickupSourceGate.Evaluate(groups);
                lackingResource = gate.Covered ? string.Empty : gate.ShortHoldToken;
                shortfall = 0.0;
                return gate.Covered;
            }

            public bool DestinationHasCapacity(Route route, out string fullResource) =>
                RouteDestinationCapacityCheck.HasRoom(NewRun(route), out fullResource, out _);

            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        private static RouteStop Stop(uint pid, double dockUT, double drop = 0.0, double load = 0.0) =>
            new RouteStop
            {
                Endpoint = new RouteEndpoint { VesselPersistentId = pid },
                DeliveryManifest = drop > 0.0 ? new Dictionary<string, double> { { LF, drop } } : null,
                PickupManifest = load > 0.0 ? new Dictionary<string, double> { { LF, load } } : null,
                RecordedDockUT = dockUT,
                LastFiredCycleIndex = -1,
            };

        /// <summary>A looping route from S (or the Space Center when <paramref name="cost"/> is
        /// null) in the route store.</summary>
        private static Route AddRoute(double? cost, params RouteStop[] stops)
        {
            for (int i = 0; i < stops.Length; i++)
                stops[i].SegmentIndexBefore = i;
            var route = new Route
            {
                Id = "route-fill", Name = "Fuel run", Status = RouteStatus.Active, CreatedUT = 900.0,
                IsKscOrigin = !cost.HasValue,
                Origin = cost.HasValue ? new RouteEndpoint { VesselPersistentId = S } : default(RouteEndpoint),
                BackingMissionTreeId = "tree-1", RecordedDockUT = stops[stops.Length - 1].RecordedDockUT,
                DockMemberRecordingId = "rec-1", LoopAnchorUT = 1000.0, LastObservedLoopCycleIndex = -1,
                DispatchInterval = 400.0, TransitDuration = 400.0,
                CostManifest = new Dictionary<string, double>(),
                Stops = stops.ToList(),
                SourceRefs = new List<RouteSourceRef>
                {
                    new RouteSourceRef { RecordingId = "rec-1", TreeId = "tree-1", RouteProofHash = "deadbeef" },
                },
            };
            if (cost.HasValue)
                route.CostManifest[LF] = cost.Value;
            RouteStore.AddRoute(route);
            return route;
        }

        private void Tick(double ut) => RouteOrchestrator.Tick(ut, world);

        private static List<RouteEvent> Rows(RouteEventType type) =>
            RouteEventLog.Events.Where(e => e.Type == type).ToList();

        private static double Moved(RouteEvent row) =>
            row.RouteResourceManifest != null && row.RouteResourceManifest.TryGetValue(LF, out double v) ? v : 0.0;

        private static double ReservedInS(string byRoute = "route-fill") => RouteStore.ReservedByRoute(byRoute, S, LF);

        // ------------------------------------------------------------------
        // One stop
        // ------------------------------------------------------------------

        // catches: a run held because the station cannot take the whole load, or S losing the
        // cargo B had no room for. The route brings 500, B has room for 100.
        [Fact]
        public void NearlyFullStation_IsFilled_OriginKeepsTheRest()
        {
            world.Place(S, 2000.0, 2000.0);
            world.Place(B, 900.0, 1000.0);
            Route route = AddRoute(500.0, Stop(B, AtFirst, drop: 500.0));

            Tick(AtFirst);

            Assert.Equal(1000.0, world[B], 6);
            Assert.Equal(1900.0, world[S], 6);
            Assert.Equal(1, route.CompletedCycles);
            Assert.Equal(RouteStatus.Active, route.Status);
            RouteEvent delivered = Assert.Single(Rows(RouteEventType.RouteCargoDelivered));
            Assert.Equal(100.0, Moved(delivered), 6);
            Assert.Equal(500.0, delivered.RouteRequestedResourceManifest[LF], 6);
            RouteEvent paid = Assert.Single(Rows(RouteEventType.RouteCargoDebited));
            Assert.Equal(100.0, Moved(paid), 6);
            Assert.Null(paid.RouteRequestedResourceManifest);

            // B is full now: the next run is held, and nothing leaves S.
            Tick(AtFirst + 400.0);
            Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.DestinationFull, route.LastHoldKind);
            Assert.Equal(1, route.SkippedCycles);
            Assert.Equal(1900.0, world[S], 6);

            // The player burns some of B's fuel: the route fills it again by itself.
            world[B] = 700.0;
            Tick(AtFirst + 800.0);
            Assert.Equal(1000.0, world[B], 6);
            Assert.Equal(1600.0, world[S], 6);
            Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.None, route.LastHoldKind);
        }

        // catches: a run held for cargo the station has no room for. S has 60 of the recorded
        // 500; B has room for 50 (it flies), then for 80 (it is held, nothing moves).
        [Theory]
        [InlineData(50.0, true)]
        [InlineData(80.0, false)]
        public void OriginNeedsOnlyWhatTheStationHasRoomFor(double room, bool flies)
        {
            world.Place(S, 60.0, 2000.0);
            world.Place(B, 1000.0 - room, 1000.0);
            Route route = AddRoute(500.0, Stop(B, AtFirst, drop: 500.0));

            Tick(AtFirst);

            Assert.Equal(flies ? 1 : 0, route.CompletedCycles);
            Assert.Equal(flies ? RouteDispatchEvaluator.EligibilityFailureKind.None
                : RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo, route.LastHoldKind);
            Assert.Equal(flies ? 10.0 : 60.0, world[S], 6);
        }

        // catches: a Space Center run no longer filling a nearly full station.
        [Fact]
        public void SpaceCenterRun_FillsTheStation()
        {
            world.Place(B, 900.0, 1000.0);
            Route route = AddRoute(null, Stop(B, AtFirst, drop: 500.0));

            Tick(AtFirst);

            Assert.Equal(1000.0, world[B], 6);
            Assert.Equal(1, route.CompletedCycles);
            Assert.Empty(Rows(RouteEventType.RouteCargoDebited));
        }

        // ------------------------------------------------------------------
        // S to B to C
        // ------------------------------------------------------------------

        private Route AddTwoStopRoute(double stockS, double roomB, double roomC)
        {
            world.Place(S, stockS, 5000.0);
            world.Place(B, 1000.0 - roomB, 1000.0);
            world.Place(C, 1000.0 - roomC, 1000.0);
            return AddRoute(500.0, Stop(B, AtFirst, drop: 200.0), Stop(C, AtSecond, drop: 300.0));
        }

        // catches: S paying the whole load at B, C's share not held against other routes while
        // the ship is on its way, or C decided by its room at departure. B takes 50 of its 200;
        // C had room for 1000 when the run left and for 120 when the ship arrives.
        [Fact]
        public void EachStopIsPaidForOnArrival_LaterShareHeldInTheOrigin()
        {
            Route route = AddTwoStopRoute(stockS: 1000.0, roomB: 50.0, roomC: 1000.0);

            Tick(AtFirst);

            Assert.Equal(1000.0, world[B], 6);
            Assert.Equal(950.0, world[S], 6);
            Assert.Equal(300.0, ReservedInS(), 6);
            Assert.Equal(300.0, RouteStore.OtherRoutesReservedFor("another-route", S, LF), 6);
            Assert.Equal(0, route.CompletedCycles);

            world[C] = 880.0;
            Tick(AtSecond);

            Assert.Equal(1000.0, world[C], 6);
            Assert.Equal(830.0, world[S], 6);
            Assert.Equal(1, route.CompletedCycles);
            Assert.False(RouteStore.HasEscrow(route.Id));
            Assert.Equal(new[] { 0, 1 }, Rows(RouteEventType.RouteCargoDebited).Select(r => r.RouteStopIndex));
            Assert.Equal(new[] { 50.0, 120.0 }, Rows(RouteEventType.RouteCargoDebited).Select(Moved));
            Assert.Equal(new[] { 50.0, 120.0 }, Rows(RouteEventType.RouteCargoDelivered).Select(Moved));
            Assert.Single(Rows(RouteEventType.RouteDispatched));
        }

        // catches: a full B holding a run C has room for.
        [Fact]
        public void FirstStopFull_TheRunStillServesTheSecond()
        {
            Route route = AddTwoStopRoute(stockS: 1000.0, roomB: 0.0, roomC: 1000.0);

            Tick(AtFirst);
            Tick(AtSecond);

            Assert.Equal(300.0, world[C], 6);
            Assert.Equal(700.0, world[S], 6);
            Assert.Equal(1, route.CompletedCycles);
        }

        // catches: cargo created at C when the player emptied S while the ship was between the
        // stops, or the run stuck for it.
        [Fact]
        public void OriginEmptiedBetweenTheStops_TheSecondGetsWhatIsLeft()
        {
            Route route = AddTwoStopRoute(stockS: 1000.0, roomB: 1000.0, roomC: 1000.0);

            Tick(AtFirst);
            Assert.Equal(800.0, world[S], 6);
            world[S] = 90.0;
            Tick(AtSecond);

            Assert.Equal(90.0, world[C], 6);
            Assert.Equal(0.0, world[S], 6);
            Assert.Equal(1, route.CompletedCycles);
            Assert.Contains(logLines, l => l.Contains("supply short this cycle - capping delivery to what is aboard"));
        }

        // catches: a run taking at C what another run in flight holds in S. C had no room when
        // the run left B, so nothing was held for it; then C is emptied while the other run
        // holds 700 of S's 800.
        [Fact]
        public void LaterStopMakesRoom_TheRunLeavesWhatOthersHold()
        {
            Route route = AddTwoStopRoute(stockS: 1000.0, roomB: 1000.0, roomC: 0.0);
            Tick(AtFirst);
            Assert.Equal(0.0, ReservedInS(), 6);

            RouteStore.ReserveCargo("another-route", S, LF, 700.0);
            world[C] = 0.0;
            Tick(AtSecond);

            Assert.Equal(100.0, world[C], 6);
            Assert.Equal(700.0, world[S], 6);
            Assert.Equal(1, route.CompletedCycles);
        }

        // catches: a save and load between the stops losing what B already took, paying twice
        // or dropping C's hold.
        [Fact]
        public void SaveAndLoadBetweenTheStops_ChangesNothing()
        {
            AddTwoStopRoute(stockS: 1000.0, roomB: 50.0, roomC: 1000.0);
            Tick(AtFirst);

            var save = new ConfigNode("SCENARIO");
            RouteStore.SaveRoutesTo(save);
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            RouteStore.LoadRoutesFrom(save);
            Assert.Equal(0.0, ReservedInS());

            // Before the next stop the hold is back.
            Tick(AtFirst + 50.0);
            Assert.Equal(300.0, ReservedInS(), 6);
            Tick(AtSecond);

            Assert.Equal(300.0, world[C], 6);
            Assert.Equal(650.0, world[S], 6);
            Assert.Equal(1, RouteStore.CommittedRoutes.Single().CompletedCycles);
        }

        // catches: a run an older build started, which took S's whole 500 at B, paying again
        // at C or delivering nothing there.
        [Fact]
        public void RunStartedByAnOlderBuild_DeliversWhatItPaidFor()
        {
            Route route = AddTwoStopRoute(stockS: 500.0, roomB: 1000.0, roomC: 1000.0);
            route.Stops[0].LastFiredCycleIndex = 0;
            foreach (RouteEventType type in new[]
                { RouteEventType.RouteDispatched, RouteEventType.RouteCargoDebited, RouteEventType.RouteCargoDelivered })
            {
                double moved = type == RouteEventType.RouteCargoDebited ? 500.0 : 200.0;
                RouteEventLog.Add(new RouteEvent
                {
                    Type = type, UT = AtFirst, RouteId = route.Id, RouteCycleId = "cycle-0", RouteStopIndex = 0,
                    Sequence = type == RouteEventType.RouteDispatched ? 0 : type == RouteEventType.RouteCargoDebited ? 1 : 3,
                    RouteResourceManifest = type == RouteEventType.RouteDispatched
                        ? null : new Dictionary<string, double> { { LF, moved } },
                });
            }

            Tick(AtSecond);

            Assert.Equal(300.0, world[C], 6);
            Assert.Equal(500.0, world[S], 6);
            Assert.Equal(1, route.CompletedCycles);
        }

        // ------------------------------------------------------------------
        // Back to the origin, and pickups
        // ------------------------------------------------------------------

        // catches: S to B and back to S (the last stop is the origin) held because S is full,
        // or S's own share counted twice. S gives 300, B takes 200, 100 comes back.
        [Fact]
        public void LastStopIsTheOrigin_BalancesOut()
        {
            world.Place(S, 1000.0, 1000.0);
            world.Place(B, 0.0, 1000.0);
            Route route = AddRoute(300.0, Stop(B, AtFirst, drop: 200.0), Stop(S, AtSecond, drop: 100.0));

            Tick(AtFirst);
            Tick(AtSecond);

            Assert.Equal(200.0, world[B], 6);
            Assert.Equal(800.0, world[S], 6);
            Assert.Equal(1, route.CompletedCycles);
        }

        // catches: a pickup source losing cargo C has no room for (P to C, 400 recorded).
        [Theory]
        [InlineData(1000.0, 400.0)]
        [InlineData(150.0, 150.0)]
        public void PickupSource_KeepsWhatTheStationHasNoRoomFor(double roomC, double moved)
        {
            world.Place(P, 1000.0, 1000.0);
            world.Place(C, 1000.0 - roomC, 1000.0);
            Route route = AddRoute(null, Stop(P, AtFirst, load: 400.0), Stop(C, AtSecond, drop: 400.0));

            Tick(AtFirst);
            Assert.Equal(1000.0 - moved, world[P], 6);
            Tick(AtSecond);

            Assert.Equal(1000.0 - roomC + moved, world[C], 6);
            Assert.Equal(1000.0 - moved, world[P], 6);
            Assert.Equal(1, route.CompletedCycles);
        }

        // catches: a run held because the first source lacks cargo a later source brings: P has
        // 40 and B has room for 30, the ship then loads 50 at C to take home.
        [Fact]
        public void LaterSourcesCargo_IsNotAskedOfTheFirst()
        {
            world.Place(P, 40.0, 1000.0);
            world.Place(B, 970.0, 1000.0);
            world.Place(C, 500.0, 1000.0);
            Route route = AddRoute(null, Stop(P, AtFirst, load: 100.0), Stop(B, AtFirst + 50.0, drop: 100.0),
                Stop(C, AtSecond, load: 50.0));

            Tick(AtFirst);
            Tick(AtFirst + 50.0);
            Tick(AtSecond);

            Assert.Equal(1, route.CompletedCycles);
            Assert.Equal(10.0, world[P], 6);
            Assert.Equal(1000.0, world[B], 6);
            Assert.Equal(450.0, world[C], 6);
        }

        // catches: a full delivery reported as partial because the amount aboard, a sum, lands a
        // hair under the recorded one (B, then a load at P, then C).
        [Fact]
        public void FullDeliveries_AreNeverReportedPartial()
        {
            var rng = new Random(1);
            for (int i = 0; i < 60; i++)
            {
                StartClean();
                double toB = rng.NextDouble() * 400.0, load = rng.NextDouble() * 300.0;
                double toC = load + rng.NextDouble() * 200.0;
                world.Place(S, 2000.0, 2000.0);
                world.Place(P, 1000.0, 1000.0);
                world.Place(B, 0.0, 1000.0);
                world.Place(C, 0.0, 1000.0);
                Route route = AddRoute(toB + toC - load, Stop(B, AtFirst, drop: toB),
                    Stop(P, AtFirst + 50.0, load: load), Stop(C, AtSecond, drop: toC));

                Tick(AtFirst);
                Tick(AtFirst + 50.0);
                Tick(AtSecond);

                Assert.Equal(1, route.CompletedCycles);
                Assert.Null(route.LastPartialDeliverySummary);
                Assert.All(Rows(RouteEventType.RouteCargoDelivered), r => Assert.Null(r.RouteRequestedResourceManifest));
            }
        }

        // ------------------------------------------------------------------
        // Pause between two stops
        // ------------------------------------------------------------------

        // catches: Pause pressed while the ship is between B and C stopping the run there: C
        // never got its cargo until the route was resumed. The run finishes, then the route is
        // paused and the next run does not leave.
        [Fact]
        public void PauseBetweenTheStops_TheRunFinishesFirst()
        {
            Route route = AddTwoStopRoute(stockS: 1000.0, roomB: 1000.0, roomC: 1000.0);
            Tick(AtFirst);

            Assert.True(RouteOrchestrator.TryPause(route, AtFirst + 10.0));
            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.True(route.PauseAfterCurrentCycle);
            Assert.Equal(300.0, ReservedInS(), 6);
            Tick(AtSecond);

            Assert.Equal(300.0, world[C], 6);
            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.False(route.PauseAfterCurrentCycle);
            Tick(AtFirst + 400.0);
            Assert.Equal(200.0, world[B], 6);
            Assert.Single(Rows(RouteEventType.RouteDispatched));

            // Between runs a pause takes effect at once.
            Assert.True(RouteOrchestrator.TryActivate(route, AtSecond + 400.0));
            Assert.True(RouteOrchestrator.TryPause(route, AtSecond + 410.0));
            Assert.Equal(RouteStatus.Paused, route.Status);
        }
    }
}
