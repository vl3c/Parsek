using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Kind = Parsek.Logistics.RouteDispatchEvaluator.EligibilityFailureKind;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Owner 2026-12-24: "make sure that sending stops when the destination is full of delivered
    /// resources; the point of supply routes is to keep it topped up". A ship leaves only when some
    /// stop has room that the cargo already under way will not fill, flown through the production tick
    /// with production tank reads and writes.
    ///
    /// <para>The slow route leaves at 1000, 1400, ... and docks 350 s later. The fast one leaves at
    /// 1200, 1300, ... and docks 50 s later. S is a depot, B and C are stations.</para>
    /// </summary>
    [Collection("Sequential")]
    public class RouteCargoUnderWayTests : IDisposable
    {
        private const string LF = "LiquidFuel";
        private const uint S = 10u, P = 20u, B = 30u, C = 40u;

        private readonly List<string> logLines = new List<string>();
        private RouteFillUntilFullTests.World world = new RouteFillUntilFullTests.World();
        private readonly Dictionary<string, GhostPlaybackLogic.LoopUnit> units =
            new Dictionary<string, GhostPlaybackLogic.LoopUnit>();

        public RouteCargoUnderWayTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            StartClean();
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private void StartClean()
        {
            Reset();
            units.Clear();
            world = new RouteFillUntilFullTests.World();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => units[r.Id];
        }

        private static void Reset()
        {
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            Ledger.ResetForTesting();
        }

        private static GhostPlaybackLogic.LoopUnit Unit(double anchorUT, double length, double cadence) =>
            new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 }, spanStartUT: 1000.0, spanEndUT: 1000.0 + length,
                cadenceSeconds: cadence, phaseAnchorUT: anchorUT);

        private static RouteStop Stop(uint pid, double dockUT, double drop = 0.0, double load = 0.0) =>
            new RouteStop
            {
                Endpoint = new RouteEndpoint { VesselPersistentId = pid },
                DeliveryManifest = drop > 0.0 ? new Dictionary<string, double> { { LF, drop } } : null,
                PickupManifest = load > 0.0 ? new Dictionary<string, double> { { LF, load } } : null,
                RecordedDockUT = dockUT,
                LastFiredCycleIndex = -1,
            };

        /// <summary>A loop route, from the Space Center when <paramref name="cost"/> is null, else from
        /// S. Its launches are checked from its anchor on.</summary>
        private Route Add(string id, GhostPlaybackLogic.LoopUnit unit, double? cost, params RouteStop[] stops)
        {
            var route = new Route
            {
                Id = id, Name = id, Status = RouteStatus.Active, CreatedUT = 900.0,
                IsKscOrigin = !cost.HasValue,
                Origin = cost.HasValue ? new RouteEndpoint { VesselPersistentId = S } : default(RouteEndpoint),
                BackingMissionTreeId = "tree-1", RecordedDockUT = stops[stops.Length - 1].RecordedDockUT,
                DockMemberRecordingId = "rec-1",
                DispatchInterval = unit.CadenceSeconds, TransitDuration = unit.SpanEndUT - unit.SpanStartUT,
                CostManifest = new Dictionary<string, double>(),
                Stops = stops.ToList(),
                SourceRefs = new List<RouteSourceRef>
                {
                    new RouteSourceRef { RecordingId = "rec-1", TreeId = "tree-1", RouteProofHash = "deadbeef" },
                },
            };
            if (cost.HasValue)
                route.CostManifest[LF] = cost.Value;
            units[id] = unit;
            RouteStore.AddRoute(route);
            RouteOrchestrator.RestartLoopObservation(route, unit.PhaseAnchorUT);
            return route;
        }

        private Route AddSlow(double drop, double? cost = null) =>
            Add("slow", Unit(1000.0, 400.0, 400.0), cost, Stop(B, 1350.0, drop: drop));

        private Route AddFast(double drop, uint to = B, double? cost = null) =>
            Add("fast", Unit(1200.0, 100.0, 100.0), cost, Stop(to, 1050.0, drop: drop));

        private void Tick(params double[] uts)
        {
            foreach (double ut in uts)
                RouteOrchestrator.Tick(ut, world);
        }

        // ------------------------------------------------------------------
        // Two routes, one station
        // ------------------------------------------------------------------

        // catches: the fast route sending ships to a station the slow ship on its way will fill.
        [Fact]
        public void AShipUnderWayWillFillTheStation_TheOtherRouteWaits()
        {
            world.Place(B, 500.0, 1000.0);
            Route slow = AddSlow(500.0);
            Route fast = AddFast(200.0);

            Tick(1000.0, 1200.0);
            Assert.Equal(Kind.DestinationFull, fast.LastHoldKind);
            Assert.Equal("on-the-way:LiquidFuel", fast.LastHoldDetail);
            Assert.Equal(Kind.None, slow.LastHoldKind);

            Tick(1250.0);
            Assert.Equal(500.0, world[B], 6);
            Assert.Equal(1, fast.SkippedCycles);
            Assert.Equal(0, fast.CompletedCycles);
            RouteEvent row = Assert.Single(RouteEventLog.Events, e => e.Type == RouteEventType.RouteHeld);
            Assert.Equal(Kind.DestinationFull, row.RouteHoldKind);

            Tick(1350.0);
            Assert.Equal(1000.0, world[B], 6);
            Assert.Equal(1, slow.CompletedCycles);

            // The station burns 900: the next slow ship brings 500 of it and there is room for a fast one.
            world[B] = 100.0;
            Tick(1400.0, 1450.0);
            Assert.Equal(300.0, world[B], 6);
            Assert.Equal(1, fast.CompletedCycles);
            Assert.Equal(Kind.None, fast.LastHoldKind);
            Tick(1750.0);
            Assert.Equal(800.0 + 200.0, world[B], 6);
        }

        // catches: two routes that leave at one moment both counting the same room. The one that comes
        // first in the list leaves; the other leaves for what is left, or waits when nothing is.
        [Theory]
        [InlineData(400.0, false)]
        [InlineData(500.0, true)]
        public void TwoRoutesLaunchTogether_TheSecondSeesTheFirst(double room, bool bothLeave)
        {
            world.Place(B, 1000.0 - room, 1000.0);
            Route first = AddSlow(400.0);
            Route second = Add("twin", Unit(1000.0, 400.0, 400.0), null, Stop(B, 1360.0, drop: 400.0));

            Tick(1000.0);
            Assert.Equal(bothLeave ? Kind.None : Kind.DestinationFull, second.LastHoldKind);

            Tick(1399.0);
            Assert.Equal(1000.0, world[B], 6);
            Assert.Equal(1, first.CompletedCycles);
            Assert.Equal(bothLeave ? 1 : 0, second.CompletedCycles);
        }

        // catches: ships of one route in the air at once not counting each other (copies of a route
        // between planets): the count is by run, not by route.
        [Fact]
        public void EveryRunOfARouteInTheAirCounts()
        {
            GhostPlaybackLogic.LoopUnit unit = Unit(1000.0, 400.0, 150.0);
            Route route = Add("copies", unit, null, Stop(B, 1350.0, drop: 500.0));
            route.LaunchesCheckedUT = 1300.0;
            Assert.Equal(new long[] { 0, 1, 2 }, RouteOrchestrator.CyclesInTheAirForTesting(route, unit, 1300.0));

            route.HeldLaunches = new List<HeldLaunch> { new HeldLaunch { LaunchUT = 1150.0 } };
            Assert.Equal(new long[] { 0, 2 }, RouteOrchestrator.CyclesInTheAirForTesting(route, unit, 1300.0));
            // Not yet checked, and docked.
            Assert.Equal(new long[] { 0 }, RouteOrchestrator.CyclesInTheAirForTesting(route, unit, 1200.0));
            route.LastObservedLoopCycleIndex = 0;
            Assert.Equal(new long[] { 2 }, RouteOrchestrator.CyclesInTheAirForTesting(route, unit, 1300.0));
            // An armed pause ends the route at its next dock.
            route.HeldLaunches = null;
            route.PauseAfterCurrentCycle = true;
            Assert.Equal(new long[] { 1 }, RouteOrchestrator.CyclesInTheAirForTesting(route, unit, 1300.0));
        }

        // catches: a ship counted at its whole recorded load after a source gave less. P gives 100 of
        // the 300 recorded, so 200 of C's 300 stay open for the fast route.
        [Fact]
        public void AShipCountsWithWhatItHasAboard()
        {
            world.Place(B, 0.0, 1000.0);
            world.Place(P, 300.0, 1000.0);
            world.Place(C, 700.0, 1000.0);
            Add("slow", Unit(1000.0, 400.0, 400.0), null,
                Stop(B, 1050.0, drop: 100.0), Stop(P, 1100.0, load: 300.0), Stop(C, 1350.0, drop: 300.0));
            Route fast = AddFast(200.0, to: C);

            Tick(1000.0, 1050.0);
            world[P] = 100.0;
            Tick(1100.0, 1200.0);
            Assert.Equal(Kind.None, fast.LastHoldKind);

            Tick(1250.0, 1350.0);
            Assert.Equal(1000.0, world[C], 6);
        }

        // catches: a route whose source is dry, or that the player paused, keeping others away.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AShipThatWillNotDeliver_DoesNotCount(bool paused)
        {
            world.Place(S, paused ? 2000.0 : 0.0, 2000.0);
            world.Place(B, 500.0, 1000.0);
            Route slow = AddSlow(500.0, cost: 500.0);
            Route fast = AddFast(200.0);

            Tick(1000.0);
            if (paused)
                slow.TransitionTo(RouteStatus.Paused, "test");
            Tick(1200.0, 1250.0);

            Assert.Equal(1, fast.CompletedCycles);
            Assert.Equal(700.0, world[B], 6);
        }

        // ------------------------------------------------------------------
        // The launch itself
        // ------------------------------------------------------------------

        // catches: a ship sent to a full station because room appeared on the way there, or the next
        // one not leaving when there is room.
        [Fact]
        public void FullAtLaunch_StaysHome_TheNextOneLeavesWhenThereIsRoom()
        {
            world.Place(B, 1000.0, 1000.0);
            Route route = AddSlow(500.0);

            Tick(1000.0);
            Assert.Equal(Kind.DestinationFull, route.LastHoldKind);
            Assert.Equal(LF, route.LastHoldDetail);
            world[B] = 400.0;
            Tick(1350.0);
            Assert.Equal(400.0, world[B], 6);
            Assert.Equal(1, route.SkippedCycles);
            Assert.True(Assert.Single(route.HeldLaunches).Counted);

            Tick(1400.0, 1750.0);
            Assert.Null(route.HeldLaunches);
            // still known as never left: its ship would fly on after the dock
            Assert.Equal(new[] { 1000.0 }, route.LaunchesAtHome);
            var gated = new Mission("m", "tree", "m");
            RouteLaunchGate.HoldsBack(route, gated, 1750.0);
            Assert.Equal(new[] { 1000.0 }, gated.LaunchesAtHome);
            Assert.Equal(900.0, world[B], 6);
            Assert.Equal(1, route.CompletedCycles);
        }

        // catches: a held launch hiding that the station is gone since.
        [Fact]
        public void HeldAtLaunch_ALostStationIsStillTold()
        {
            world.Place(B, 1000.0, 1000.0);
            Route route = AddSlow(500.0);
            Tick(1000.0);
            Assert.Single(route.HeldLaunches);

            world = new RouteFillUntilFullTests.World();
            Tick(1350.0);
            Assert.Equal(Kind.EndpointLost, route.LastHoldKind);
            Assert.Equal(1, route.SkippedCycles);
            Assert.True(Assert.Single(route.HeldLaunches).Counted);
        }

        // catches: a held launch that flies after a save and load, or a ship in the air that is held
        // because the load checks its launch again.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void SaveAndLoadBetweenLaunchAndDock(bool held)
        {
            world.Place(B, held ? 1000.0 : 0.0, 1000.0);
            Route route = AddSlow(500.0);
            Tick(1000.0);
            world[B] = held ? 0.0 : 900.0;

            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            RouteStore.RemoveRoute(route.Id);
            Route loaded = RouteCodec.DeserializeFrom(node);
            Assert.Equal(1000.0, loaded.LaunchesCheckedUT);
            Assert.Equal(held ? new List<double> { 1000.0 } : null, loaded.LaunchesAtHome);
            node.RemoveValues("launchAtHome"); // as 1.0.6 wrote it
            Assert.Equal(held ? new List<double> { 1000.0 } : null, RouteCodec.DeserializeFrom(node).LaunchesAtHome);
            Assert.Equal(route.HeldLaunches?.Single().Hold.Kind, loaded.HeldLaunches?.Single().Hold.Kind);
            Assert.Equal(route.HeldLaunches?.Single().Hold.Reason, loaded.HeldLaunches?.Single().Hold.Reason);
            RouteStore.AddRoute(loaded);

            Tick(1350.0);
            Assert.Equal(held ? 0 : 1, loaded.CompletedCycles);
            Assert.Equal(held ? 0.0 : 1000.0, world[B], 6);
        }

        // catches: a route saved before the launch check writing its keys, or its ship in the air held.
        [Fact]
        public void ARouteWithoutTheKeys_KeepsItsShipInTheAir()
        {
            world.Place(B, 1000.0, 1000.0);
            Route route = AddSlow(500.0);
            route.ClearLaunchChecks();
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            Assert.False(node.HasValue("launchesCheckedUT"));
            Assert.False(node.HasNode("HELD_LAUNCH"));
            Assert.False(node.HasValue(RouteCodec.LaunchAtHomeKey));

            Tick(1200.0);
            Assert.Null(route.HeldLaunches);
            world[B] = 800.0;
            Tick(1350.0);
            Assert.Equal(1000.0, world[B], 6);
        }

        // catches: launches of the abandoned future kept after a rewind.
        [Fact]
        public void ARewindForgetsTheLaterLaunches()
        {
            world.Place(B, 1000.0, 1000.0);
            Route route = AddSlow(500.0);
            Tick(1000.0, 1350.0, 1400.0);
            Assert.Single(route.HeldLaunches);

            RouteRewindClassifier.ResetCycleStateForRewind(route, 1100.0);
            Assert.True(double.IsNaN(route.LaunchesCheckedUT));
            Assert.Null(route.HeldLaunches);
            Assert.Null(route.LaunchesAtHome);

            // The same through a clock that only went back.
            route.LaunchesCheckedUT = 1400.0;
            route.HeldLaunches = new List<HeldLaunch> { new HeldLaunch { LaunchUT = 1400.0 } };
            route.CursorSeedPending = false;
            Tick(1100.0);
            Assert.Null(route.HeldLaunches);
            Assert.Equal(1100.0, route.LaunchesCheckedUT);
        }

        // catches: a ship sent from a start station that has nothing for it, or held for cargo that the
        // room left by ships on the way does not ask for (rules file: start station empty, no ship leaves).
        [Theory]
        [InlineData(100.0, 0.0, false)]
        [InlineData(500.0, 0.0, true)]
        [InlineData(200.0, 800.0, true)]
        public void TheStartStationIsAskedAtTheLaunch(double stored, double filled, bool leaves)
        {
            world.Place(S, stored, 2000.0);
            world.Place(B, filled, 1000.0);
            Route route = AddSlow(500.0, cost: 500.0);

            Tick(1000.0);
            Assert.Equal(leaves ? Kind.None : Kind.OriginLacksCargo, route.LastHoldKind);
            Assert.Equal(!leaves, RouteLaunchGate.ShowsNoShip(route, 1000.0));
            if (!leaves)
                Assert.Equal(400.0, route.LastHoldShortfall, 6);

            // Filled up on the way: this ship had stayed home, so nothing is taken.
            world[S] = 2000.0;
            Tick(1350.0);
            Assert.Equal(leaves ? 1 : 0, route.CompletedCycles);
            Assert.Equal(leaves ? Kind.None : Kind.OriginLacksCargo, route.LastHoldKind);
            Assert.Equal(leaves ? Math.Min(1000.0, filled + 500.0) : filled, world[B], 6);
        }

        // catches: the start station asked for a whole load when ships on the way leave room for a part.
        [Fact]
        public void TheStartStationIsAskedOnlyForWhatStillFits()
        {
            world.Place(S, 150.0, 2000.0);
            world.Place(B, 400.0, 1000.0);
            AddSlow(500.0);
            Route fast = AddFast(300.0, cost: 300.0);

            Tick(1000.0, 1200.0);
            Assert.Equal(Kind.None, fast.LastHoldKind);
            Assert.False(RouteLaunchGate.ShowsNoShip(fast, 1200.0));
        }

        // catches: "Send once" to a full station keeping the route busy until its ship would have docked,
        // or two hold rows for one run.
        [Fact]
        public void SendOnceToAFullStation_PausesAtTheLaunch()
        {
            world.Place(B, 1000.0, 1000.0);
            Route route = AddSlow(500.0);
            route.PauseAfterCurrentCycle = route.SendOnceArmed = true;

            Tick(1000.0);
            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.False(route.SendOnceArmed);
            Assert.Equal(1, route.SkippedCycles);
            Assert.Equal(Kind.DestinationFull, route.LastHoldKind);
            Assert.Null(route.HeldLaunches);
            RouteEvent row = Assert.Single(RouteEventLog.Events, e => e.Type == RouteEventType.RouteHeld);
            Assert.Equal(1000.0, row.RunUT);
            Assert.Contains(logLines, l => l.Contains("BLOCKED kind=DestinationFull") && l.Contains("cycle=cycle-0"));

            Tick(1350.0);
            Assert.Equal(1, route.SkippedCycles);
        }

        // ------------------------------------------------------------------
        // What the scenes draw, and the countdown
        // ------------------------------------------------------------------

        // catches: the ship of a held launch drawn: for a tick at its start, after its dock, after a load;
        // or a ship that leaves drawn late.
        [Fact]
        public void AShipThatStayedHomeIsNotDrawn()
        {
            world.Place(B, 1000.0, 1000.0);
            Route route = AddSlow(500.0);
            Assert.True(RouteLaunchGate.ShowsNoShip(route, 1000.0));
            Tick(1000.0);
            Assert.True(RouteLaunchGate.ShowsNoShip(route, 1000.0));
            Tick(1350.0);
            Assert.True(RouteLaunchGate.ShowsNoShip(route, 1390.0));

            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            Assert.True(RouteLaunchGate.ShowsNoShip(RouteCodec.DeserializeFrom(node), 1390.0));

            // Room again: the next ship is there from its first moment, before the tick that sends it.
            world[B] = 0.0;
            Tick(1398.5);
            Assert.True(RouteLaunchGate.ShowsNoShip(route, 1399.9));
            Assert.False(RouteLaunchGate.ShowsNoShip(route, 1400.0));
            Assert.Equal(Kind.DestinationFull, route.LastHoldKind);
            Tick(1400.5);
            Assert.False(RouteLaunchGate.ShowsNoShip(route, 1400.5));
            Assert.Equal(Kind.None, route.LastHoldKind);

            // Full again: the ship on its way is drawn to its end, the next one not even for a moment.
            Tick(1750.0);
            world[B] = 1000.0;
            Tick(1799.0);
            Assert.False(RouteLaunchGate.ShowsNoShip(route, 1799.9));
            Assert.True(RouteLaunchGate.ShowsNoShip(route, 1800.0));
            Assert.Equal(Kind.None, route.LastHoldKind);
        }

        // catches: a ship on its way hidden after a rewind, a hand-over at its own launch, or by an old save.
        [Fact]
        public void AShipCountedAsSentIsDrawn()
        {
            world.Place(B, 1000.0, 1000.0);
            Route route = AddSlow(500.0);
            Tick(1000.0);
            RouteRewindClassifier.ResetCycleStateForRewind(route, 1100.0);
            Assert.False(RouteLaunchGate.ShowsNoShip(route, 1100.0));

            route = Add("other", Unit(1000.0, 400.0, 400.0), null, Stop(B, 1350.0, drop: 500.0));
            world[B] = 0.0;
            Tick(1000.0, 1100.0);
            RouteOrchestrator.RestartLoopObservation(route, 1000.0);
            Assert.False(RouteLaunchGate.ShowsNoShip(route, 1100.0));
            Assert.False(RouteLaunchGate.ShowsNoShip(null, 1100.0));
        }

        // catches: a new "every N" on transfer windows, or a source recording that is missing for a moment,
        // forgetting a held launch: its ship then appears on the way and delivers.
        [Theory]
        [InlineData("nothing")]
        [InlineData("every second")]
        [InlineData("source back")]
        public void AHeldLaunchStaysHeldWhenTheCursorsAreSeededOnItsWay(string change)
        {
            world.Place(B, 1000.0, 1000.0);
            Route route = Add("duna", RouteWindowBasisTests.BuildReaimUnit(), null, Stop(B, 1150.0, drop: 500.0));
            Tick(999.0, 1000.0, 1010.0);
            Assert.True(RouteLaunchGate.ShowsNoShip(route, 1010.0));
            if (change == "every second")
                Assert.True(RouteCadence.ApplyMultiplier(route, 2, 1020.0));
            else if (change == "source back")
                RouteOrchestrator.MarkCursorSeedPending(route, "source-recovered");
            Tick(1030.0);
            Assert.True(RouteLaunchGate.ShowsNoShip(route, 1030.0));
            world[B] = 0.0;
            Tick(1150.0);
            Assert.Equal(0.0, world[B], 6);
        }

        // catches: a ship that leaves at the very moment the held run before it docks being hidden for its
        // whole flight. Rounding decides which of the two the tick meets first.
        [Fact]
        public void BackToBackRuns_TheShipAfterAHeldOneIsDrawn()
        {
            for (int i = 0; i < 200; i++)
            {
                StartClean();
                double anchor = 5000.0 + i * 0.37, length = 333.3 + i * 0.013;
                world.Place(B, 1000.0, 1000.0);
                Route route = Add("r", Unit(anchor, length, length), null, Stop(B, 1000.0 + length, drop: 500.0));
                Tick(anchor + 0.1, anchor + length - 5.0);
                world[B] = 0.0;
                Tick(anchor + length + 0.5, anchor + length + 1.5, anchor + 2.0 * length - 5.0);
                bool hidden = RouteLaunchGate.ShowsNoShip(route, anchor + 2.0 * length - 5.0);
                Assert.True(hidden || route.LastHoldKind == Kind.None, $"run {i}: the reason stays");
                Tick(anchor + 2.0 * length + 0.5);
                Assert.True(hidden == (world[B] == 0.0), $"run {i}: hidden={hidden} landed={world[B]}");
            }
        }

        // Leaves at 1000, and the second run at 3500, before the first one's dock at 3800.
        private static GhostPlaybackLogic.LoopUnit EarlyLeavingUnit()
        {
            GhostPlaybackLogic.LoopUnit plain = RouteWindowBasisTests.BuildReaimUnit(
                spanStartUT: 0.0, spanEndUT: 2900.0, synodicCadence: 3000.0, phaseAnchorUT: 1000.0);
            return new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 }, spanStartUT: 0.0, spanEndUT: 2900.0,
                cadenceSeconds: 3000.0, phaseAnchorUT: 1000.0, overlapCadenceSeconds: 3000.0,
                memberWindows: null, relaunchSchedule: null,
                reaimPlan: plain.ReaimPlan, reaimSchedule: plain.ReaimSchedule,
                launchBodyRotationPeriodSeconds: 700.0, launchHoldEngaged: true, recordedSoiExitUT: 200.0);
        }

        // catches: a launch that counts on cargo the route's own run under way still has to take: 600 in the
        // depot, 300 of them for the first run's second stop, and the second run needs 400.
        [Fact]
        public void TheRoutesOwnRunUnderWayKeepsItsCargo()
        {
            world.Place(S, 700.0, 10000.0);
            world.Place(B, 0.0, 10000.0);
            world.Place(C, 0.0, 10000.0);
            Route route = Add("early", EarlyLeavingUnit(), 400.0, Stop(B, 1500.0, drop: 100.0), Stop(C, 2800.0, drop: 300.0));
            for (double ut = 999.0; ut < 3502.0; ut += 1.0)
                Tick(ut);
            Assert.Equal(600.0, world[S], 6);
            Assert.True(RouteLaunchGate.ShowsNoShip(route, 3501.0));
            Assert.Equal(Kind.OriginLacksCargo, route.LastHoldKind);
            Assert.Equal(100.0, route.LastHoldShortfall, 6);
        }

        // catches: the same for a ship that leaves early, before the held run ahead of it would have docked.
        [Fact]
        public void AShipThatLeavesBeforeTheHeldRunDocksIsDrawn()
        {
            GhostPlaybackLogic.LoopUnit unit = EarlyLeavingUnit();
            world.Place(B, 1000.0, 1000.0);
            Route route = Add("early", unit, null, Stop(B, 2800.0, drop: 500.0));
            Tick(999.0, 1000.0, 1001.0);
            Assert.True(RouteLaunchGate.ShowsNoShip(route, 1001.0));
            world[B] = 0.0;
            for (double ut = 3400.0; ut < 6950.0; ut += 1.0)
            {
                Tick(ut);
                Assert.False(ut > 3501.0 && RouteLaunchGate.ShowsNoShip(route, ut), "hidden at " + ut);
                Assert.False(ut > 3501.0 && ut < 6500.0 && route.LastHoldKind != Kind.None, "on hold at " + ut);
            }
            Assert.Equal(500.0, world[B], 6);
        }

        // Launches at an even step from 1000 on, found when the test says so.
        private sealed class SlowSearch : ISearchedLaunches
        {
            internal int Found = 1;
            internal double Step = 400.0;
            public string RootBody => "Kerbin";
            public int Count => Found;
            public double LaunchUTOf(int index) => 1000.0 + Step * index;
            public LaunchTimingEntry TimingOf(int index) =>
                new LaunchTimingEntry { WithinTolerance = true, EffectiveSpanSeconds = 300.0 };
            public int IndexAt(double liveUT) => Math.Min(Found - 1, (int)Math.Floor((liveUT - 1000.0) / Step));
            public bool IsKnownAfter(double liveUT) => LaunchUTOf(Found - 1) > liveUT;
            // Launches found by being asked: none unless the test says how many there are to find.
            internal int Findable;
            public bool WorkOut(double liveUT, Func<bool> mayGoOn)
            {
                if (Found >= Findable || IsKnownAfter(liveUT))
                    return false;
                Found++;
                return true;
            }
        }

        private static GhostPlaybackLogic.LoopUnit Searched(SlowSearch search, int owner = 0) => new GhostPlaybackLogic.LoopUnit(
            ownerIndex: owner, memberIndices: new[] { owner }, spanStartUT: 1000.0, spanEndUT: 1300.0,
            cadenceSeconds: search.Step, phaseAnchorUT: 1000.0, overlapCadenceSeconds: search.Step, memberWindows: null,
            relaunchSchedule: new MissionRelaunchSchedule(search, 1000.0, "slow"));

        // A route that flew launches 0 to 5 of its list, docking 200 s after each, up to 3450.
        private Route FlownSixTimes()
        {
            world.Place(B, 0.0, 10000.0);
            Route route = Add("searched", Searched(new SlowSearch { Found = 20 }), null, Stop(B, 1200.0, drop: 10.0));
            for (double ut = 1000.0; ut <= 3450.0; ut += 50.0)
                Tick(ut);
            Assert.Equal(60.0, world[B], 6);
            Assert.Equal(5, route.LastObservedLoopCycleIndex);
            return route;
        }

        // From here on nothing is paid until the search is done, then no run of before, and the next dock is.
        private void PaysNothingUntilFound(Route route, SlowSearch search, double nextDockUT)
        {
            units[route.Id] = Searched(search);
            Tick(3451.0, 3452.0, 3460.0);
            Assert.Equal(60.0, world[B], 6);
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("its launches are still being worked out"));
            search.Found = 30;
            for (double ut = 3461.0; ut < nextDockUT; ut += 10.0)
                Tick(ut);
            Assert.Equal(60.0, world[B], 6);
            Tick(nextDockUT + 1.0);
            Assert.Equal(70.0, world[B], 6);
        }

        // catches: runs of a changed launch list paid by the part of it found so far, though none of them flew.
        [Fact]
        public void AChangedList_IsPaidOnlyOnceItIsWorkedOut()
            => PaysNothingUntilFound(FlownSixTimes(), new SlowSearch { Step = 310.0, Found = 8 }, 3680.0);

        // catches: cursors set to the last dock found so far, and every launch found after it paid as one still owed.
        [Fact]
        public void CursorsToBeSetAnew_WaitForTheLaunchesUpToNow()
        {
            Route route = FlownSixTimes();
            route.LastObservedLoopCycleIndex = route.Stops[0].LastFiredCycleIndex = -1;
            RouteOrchestrator.MarkCursorSeedPending(route, "test");
            var search = new SlowSearch { Found = 2 };
            units[route.Id] = Searched(search);
            Tick(3451.0, 3452.0);
            Assert.Equal(60.0, world[B], 6);
            Assert.True(route.CursorSeedPending);
            search.Found = 30;
            // The newest dock that passed is the one such cursors owe.
            Tick(3453.0, 3454.0, 3500.0);
            Assert.Equal(70.0, world[B], 6);
        }

        // catches: the same for cursors that counted the plain clock.
        [Fact]
        public void CursorsOfThePlainClock_WaitForTheLaunchesUpToNow()
        {
            Route route = FlownSixTimes();
            route.ClearBackingClock();
            RouteOrchestrator.StampCursorClock(route, Unit(1000.0, 300.0, 400.0));
            Assert.True(route.HasBackingClock);
            PaysNothingUntilFound(route, new SlowSearch { Found = 2 }, 3600.0);
        }

        // catches: a route whose ship is held at home, so that no scene asks for its launches, waiting for them for ever.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheWaitItself_WorksTheLaunchesOut(bool seed)
        {
            Route route = FlownSixTimes();
            if (seed)
                RouteOrchestrator.MarkCursorSeedPending(route, "test");
            else
            {
                route.ClearBackingClock();
                RouteOrchestrator.StampCursorClock(route, Unit(1000.0, 300.0, 400.0));
            }
            var search = new SlowSearch { Found = 1, Findable = 500 };
            units[route.Id] = Searched(search);
            for (double ut = 3451.0; ut < 3600.0; ut += 10.0)
                Tick(ut);
            Assert.Equal(60.0, world[B], 6);
            Assert.False(search.Found < 8, "found " + search.Found);
            Tick(3601.0);
            Assert.Equal(70.0, world[B], 6);
        }

        // catches: a changed "every N runs" that sets the cursors by the launches found so far, and every later one paid as owed.
        [Fact]
        public void AChangedInterval_WaitsForTheLaunchesToo()
        {
            Route route = FlownSixTimes();
            RouteOrchestrator.MarkCursorSeedPending(route, "test");
            var search = new SlowSearch { Found = 2 };
            units[route.Id] = Searched(search);
            double interval = route.DispatchInterval;
            Assert.False(RouteIntervalSwitch.TryMove(route, 3451.0));
            Assert.True(route.CursorSeedPending);
            Assert.Equal(interval, route.DispatchInterval);
        }

        // catches: a route held back whenever its next launch is still being worked out.
        [Fact]
        public void TheListTheRouteCounts_IsPaidWhileTheNextLaunchIsWorkedOut()
        {
            Route route = FlownSixTimes();
            var search = new SlowSearch { Found = 7 };
            units[route.Id] = Searched(search);
            Tick(3500.0, 3601.0);
            Assert.True(units[route.Id].Launches.IsBeingWorkedOut(3601.0));
            Assert.Equal(70.0, world[B], 6);
        }

        // catches: a flight with several ships taken as worked out while the launches of all of them are searched.
        [Fact]
        public void SeveralShips_AreBeingWorkedOutUntilOneOfThemHasALaunchAhead()
        {
            SlowSearch one = new SlowSearch { Found = 1 }, two = new SlowSearch { Found = 1 };
            GhostPlaybackLogic.LoopUnit first = Searched(one);
            LaunchTimings launches = first.OfFlight(new GhostPlaybackLogic.FlightShips(
                new[] { first, Searched(two, 1) }, new[] { 0L, 1L })).Launches;
            Assert.True(launches.IsBeingWorkedOut(1100.0));
            two.Found = 2;
            Assert.False(launches.IsBeingWorkedOut(1100.0));
            Assert.True(launches.IsBeingWorkedOut(1500.0));
        }

        // catches: a launch that the search finds after its time (a big time warp) counting as sent unchecked.
        [Fact]
        public void ALaunchFoundLateIsStillChecked()
        {
            var search = new SlowSearch();
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 }, spanStartUT: 1000.0, spanEndUT: 1300.0,
                cadenceSeconds: 400.0, phaseAnchorUT: 1000.0, overlapCadenceSeconds: 400.0, memberWindows: null,
                relaunchSchedule: new MissionRelaunchSchedule(search, 1000.0, "slow"));
            world.Place(B, 0.0, 1000.0);
            Route route = Add("searched", unit, null, Stop(B, 1200.0, drop: 1000.0));
            Tick(1000.0, 1200.0);
            Assert.Equal(1000.0, world[B], 6);

            Tick(1390.0, 1450.0);
            search.Found = 3;
            Tick(1451.0);
            Assert.True(RouteLaunchGate.ShowsNoShip(route, 1451.0));
            Assert.Equal(Kind.DestinationFull, route.LastHoldKind);
        }

        // catches: a route saved before the launch check sending its first ship unchecked.
        [Fact]
        public void ARouteWithoutTheKeysHasItsFirstLaunchChecked()
        {
            world.Place(B, 1000.0, 1000.0);
            Route route = AddSlow(500.0);
            route.ClearLaunchChecks();
            Tick(900.0, 999.0, 1000.0, 1001.0);
            Assert.True(RouteLaunchGate.ShowsNoShip(route, 1001.0));
        }

        // catches: the countdown to the next delivery counting to the dock of a ship that stayed home.
        [Fact]
        public void TheCountdownPassesAHeldRun()
        {
            world.Place(B, 1000.0, 1000.0);
            Route route = AddSlow(500.0);
            Tick(1000.0);
            Assert.True(RouteOrchestrator.TryComputeSecondsToNextDockCrossing(route, 1100.0, out double seconds));
            Assert.Equal(650.0, seconds, 6);

            Tick(1350.0);
            Assert.True(RouteOrchestrator.TryComputeSecondsToNextDockCrossing(route, 1380.0, out seconds));
            Assert.Equal(370.0, seconds, 6);
        }

        // ------------------------------------------------------------------
        // Warp
        // ------------------------------------------------------------------

        // catches: a warp that checks its launches against the ships and tanks at its end.
        [Theory]
        [InlineData(5000.0)]
        [InlineData(700.0)]
        [InlineData(130.0)]
        public void OneBigTickIsTheSameAsManySmallOnes(double step)
        {
            string bySeconds = FlyTo5000(1.0);
            Assert.Contains("slow", bySeconds);
            Assert.Equal(bySeconds, FlyTo5000(step));
        }

        private string FlyTo5000(double step)
        {
            StartClean();
            world.Place(S, 3000.0, 3000.0);
            world.Place(B, 200.0, 2000.0);
            AddSlow(500.0, cost: 500.0);
            AddFast(130.0);
            Add("depot", Unit(1100.0, 300.0, 700.0), 200.0, Stop(B, 1290.0, drop: 200.0));
            Tick(1000.0);
            for (double ut = 1000.0 + step; ut < 5000.0; ut += step)
                Tick(ut);
            Tick(5000.0);
            Assert.Equal(2000.0, world[B], 6);
            return world[S].ToString("F3") + " " + string.Join(", ", RouteStore.CommittedRoutes.Select(r =>
                $"{r.Id} flown={r.CompletedCycles} held={r.SkippedCycles} last={r.LastHoldKind} {r.LastHoldDetail}"))
                + " | " + string.Join(", ", RouteEventLog.Events
                    .Where(e => e.Type == RouteEventType.RouteCargoDelivered)
                    .Select(e => $"{e.RouteId}@{e.RunUT:F0}={e.RouteResourceManifest?.Values.Sum() ?? 0.0:F0}"));
        }

        // ------------------------------------------------------------------
        // The source
        // ------------------------------------------------------------------

        // catches: a ship that left later and arrives first taking the cargo of one that left earlier.
        [Fact]
        public void TheEarlierShipsCargoStaysInTheSource()
        {
            world.Place(S, 600.0, 2000.0);
            world.Place(B, 0.0, 1000.0);
            world.Place(C, 0.0, 1000.0);
            Route slow = AddSlow(500.0, cost: 500.0);
            Route fast = AddFast(200.0, to: C, cost: 200.0);

            Tick(1000.0, 1200.0, 1250.0);
            Assert.Equal(Kind.OriginLacksCargo, fast.LastHoldKind);
            Assert.Equal(600.0, world[S], 6);
            Assert.False(RouteStore.HasEscrow(slow.Id));

            Tick(1350.0);
            Assert.Equal(1, slow.CompletedCycles);
            Assert.Equal(100.0, world[S], 6);
        }

        // catches: the same for a source on the way (a pickup).
        [Fact]
        public void TheEarlierShipsPickupStaysInTheSource()
        {
            world.Place(P, 600.0, 2000.0);
            world.Place(B, 0.0, 1000.0);
            world.Place(C, 0.0, 1000.0);
            Route slow = Add("slow", Unit(1000.0, 400.0, 400.0), null,
                Stop(P, 1300.0, load: 500.0), Stop(B, 1350.0, drop: 500.0));
            Route fast = Add("fast", Unit(1200.0, 100.0, 100.0), null,
                Stop(P, 1040.0, load: 200.0), Stop(C, 1050.0, drop: 200.0));

            Tick(1000.0, 1200.0, 1240.0);
            Assert.Equal(Kind.OriginLacksCargo, fast.LastHoldKind);
            Tick(1250.0, 1300.0, 1350.0);
            Assert.Equal(1, slow.CompletedCycles);
            Assert.Equal(500.0, world[B], 6);
        }

        // catches: two ships of one route sharing one reservation: a run sees what the other holds, and
        // dropping its own leaves the other's.
        [Fact]
        public void ReservationsAreKeptPerRun()
        {
            RouteStore.ReserveCargo("r", S, LF, 300.0, "cycle-0");
            RouteStore.ReserveCargo("r", S, LF, 200.0, "cycle-1");

            Assert.Equal(300.0, RouteStore.OtherRoutesReservedFor("r", S, LF, "cycle-1"));
            Assert.Equal(200.0, RouteStore.OtherRoutesReservedFor("r", S, LF, "cycle-0"));
            Assert.Equal(0.0, RouteStore.OtherRoutesReservedFor("r", S, LF));
            Assert.Equal(500.0, RouteStore.OtherRoutesReservedFor("other", S, LF));
            Assert.Equal(200.0, RouteOrchestrator.TakeableFrom("r", S, LF, 500.0, "cycle-1"));
            Assert.True(RouteStore.TryGetReservingRoute(S, LF, "r", out string by, out double held, "cycle-1"));
            Assert.Equal("r", by);
            Assert.Equal(300.0, held);

            RouteStore.DropRouteEscrow("r", runId: "cycle-0");
            Assert.Equal(200.0, RouteStore.ReservedByRoute("r", S, LF));
            Assert.True(RouteStore.HasOpenEscrow("r", "cycle-1"));
            Assert.False(RouteStore.HasOpenEscrow("r", "cycle-0"));
            RouteStore.DropRouteEscrow("r");
            Assert.False(RouteStore.HasOpenEscrow("r"));
        }

        // catches: a ship leaving although its start station keeps the cargo for one that left earlier. The
        // game names such a shortage "source-reserved:...", like one at a pickup source.
        [Fact]
        public void AStartStationReservedForAnEarlierShipHoldsTheLaunch()
        {
            world.Place(S, 600.0, 2000.0);
            world.Place(B, 0.0, 1000.0);
            world.Place(C, 0.0, 1000.0);
            AddSlow(500.0, cost: 500.0);
            Route fast = AddFast(200.0, to: C, cost: 200.0);
            Tick(1000.0, 1200.0);
            Assert.True(RouteLaunchGate.ShowsNoShip(fast, 1200.0));
            Assert.Equal(Kind.OriginLacksCargo, fast.LastHoldKind);
            Assert.StartsWith("source-reserved:", fast.LastHoldDetail);
        }

        // catches: a ship that left with a part load judged as if it needed a full one: 400 of the 500 units
        // of room come with the first ship, the other 100 with the second, whose depot has no more.
        [Fact]
        public void AShipWithAPartLoadCountsToo()
        {
            world.Place(S, 100.0, 2000.0);
            world.Place(B, 500.0, 1000.0);
            AddSlow(400.0);
            Route part = Add("part", Unit(1005.0, 400.0, 400.0), 500.0, Stop(B, 1360.0, drop: 500.0));
            Route third = Add("third", Unit(1200.0, 200.0, 400.0), null, Stop(B, 1190.0, drop: 100.0));
            Tick(1000.0, 1005.0, 1200.0);
            Assert.Equal(Kind.None, part.LastHoldKind);
            Assert.Equal(Kind.DestinationFull, third.LastHoldKind);
            Tick(1350.0, 1365.0);
            Assert.Equal(1, part.CompletedCycles);
            Assert.Equal(1000.0, world[B], 6);
        }

        // catches: more kept back for the ships under way than they will load. Two of them need 500 of the
        // 950 units in the depot, so there is enough for a third that takes 200.
        [Fact]
        public void OnlyWhatTheEarlierShipsWillLoadIsKeptBack()
        {
            world.Place(S, 950.0, 2000.0);
            world.Place(B, 500.0, 1000.0);
            world.Place(C, 0.0, 1000.0);
            AddSlow(400.0, cost: 400.0);
            Route part = Add("part", Unit(1005.0, 400.0, 400.0), 500.0, Stop(B, 1360.0, drop: 500.0));
            Route fast = AddFast(200.0, to: C, cost: 200.0);
            Tick(1000.0, 1005.0, 1200.0);
            Assert.Equal(Kind.None, fast.LastHoldKind);
            Tick(1250.0, 1350.0, 1365.0);
            Assert.Equal(Kind.None, fast.LastHoldKind);
            Assert.Equal(1, part.CompletedCycles);
        }

        // catches: a launch held for a full station hiding that the route has lost its start station, which is
        // what lets its linked route run alone; the two then wait for each other for good.
        [Theory]
        [InlineData(400.0)]
        [InlineData(1000.0)]
        public void ALinkedRouteDoesNotWaitForOneWithALostEnd(double inB)
        {
            world.Place(B, inB, 1000.0);
            world.Place(C, 0.0, 100000.0);
            Route lost = AddSlow(500.0, cost: 500.0);
            Route takes = Add("takes", Unit(1000.0, 400.0, 400.0), 200.0, Stop(C, 1100.0, drop: 200.0));
            takes.Origin = new RouteEndpoint { VesselPersistentId = B };
            lost.LinkedRouteId = takes.Id;
            takes.LinkedRouteId = lost.Id;
            lost.CompletedCycles = takes.CompletedCycles = 3;
            lost.LastConsumedPartnerCycle = 2;
            takes.LastConsumedPartnerCycle = 3;
            for (double ut = 1000.0; ut < 5000.0; ut += 10.0)
                Tick(ut);
            Assert.True(takes.CompletedCycles > 3, $"{takes.LastHoldKind}; {lost.LastHoldKind} {lost.LastHoldDetail}");
        }

        private sealed class ThrowsForOneRoute : IRouteRuntimeEnvironment
        {
            internal IRouteRuntimeEnvironment Inner;
            internal string RouteId;

            public bool TryResolveEndpoint(RouteEndpoint e, out string reason) => Inner.TryResolveEndpoint(e, out reason);
            public bool TryResolveEndpointVessel(RouteEndpoint e, out Vessel vessel, out string reason) =>
                Inner.TryResolveEndpointVessel(e, out vessel, out reason);
            public bool DestinationHasCapacity(Route route, out string full) =>
                Inner.DestinationHasCapacity(route, out full);
            public bool RouteHasValidSourcesInErs(Route route) =>
                route.Id != RouteId ? true : throw new InvalidOperationException("test");
            public bool OriginHasCargo(Route route, out string lacking, out double shortfall) =>
                Inner.OriginHasCargo(route, out lacking, out shortfall);
        }

        // catches: one route whose check throws stopping the others, or leaving their cargo reserved for good.
        [Fact]
        public void ARouteWhoseCheckThrowsStopsNoOther()
        {
            world.Place(S, 2000.0, 2000.0);
            world.Place(B, 0.0, 9000.0);
            world.Place(C, 0.0, 9000.0);
            Route slow = AddSlow(500.0, cost: 500.0);
            Add("throws", Unit(1000.0, 400.0, 400.0), 100.0, Stop(B, 1360.0, drop: 100.0));
            Route fast = AddFast(200.0, to: C, cost: 200.0);
            var env = new ThrowsForOneRoute { Inner = world, RouteId = "throws" };
            foreach (double ut in new[] { 1000.0, 1200.0, 1250.0, 1300.0, 1351.0, 1399.0 })
                RouteOrchestrator.Tick(ut, env);
            Assert.Equal(1, slow.CompletedCycles);
            Assert.Equal(2, fast.CompletedCycles);
            Assert.False(RouteStore.HasEscrow(slow.Id));
        }

        // A launch list whose first ship burns onto a circling orbit.
        private sealed class CirclingLaunches : LaunchTimings
        {
            internal LaunchTimings Inner;
            internal CirclingDeparture Departure;

            internal override bool TryGetActive(double ut, out long launch) => Inner.TryGetActive(ut, out launch);
            internal override double LaunchUT(long launch) => Inner.LaunchUT(launch);
            internal override double NextLaunchUT(double nowUT) => Inner.NextLaunchUT(nowUT);
            internal override double EndUT(long launch) => Inner.EndUT(launch);
            internal override bool TryGetGaps(out double shortest, out double longest) =>
                Inner.TryGetGaps(out shortest, out longest);
            internal override bool TryGetCircling(
                long launch, bool later, out LadderCircling circling, out CirclingDeparture departure)
            {
                circling = later ? null : new LadderCircling(1100.0, 1, 10.0, 100.0);
                departure = Departure;
                return !later;
            }
        }

        // catches: the propellant an earlier ship burns to circle left out of what is kept back for it: the
        // later ship takes 200 of 720 units, and the earlier one, 500 and 58 to circle, is held at its dock.
        [Fact]
        public void TheCirclingFuelOfAnEarlierShipIsKeptBackToo()
        {
            RouteCirclingFuel.DensityForTesting = name => 0.005;
            RouteCirclingFuel.EngineForTesting = module =>
            {
                var engine = new RouteCirclingFuel.EngineFacts { VacuumIsp = 345.0, Thrust = 60.0 };
                engine.Propellants.Add(new RouteCirclingFuel.EnginePropellant { Name = LF, Ratio = 1.0, Density = 0.005 });
                return engine;
            };
            try
            {
                var snapshot = new ConfigNode("VESSEL");
                ConfigNode part = snapshot.AddNode("PART");
                part.AddValue("name", "liquidEngine");
                part.AddValue("persistentId", "7");
                part.AddValue("mass", "10");
                var ship = new Recording
                {
                    VesselSnapshot = snapshot, StartResources = new Dictionary<string, ResourceAmount>(),
                    ExplicitStartUT = 1000.0, ExplicitEndUT = 1400.0,
                };
                ship.PartEvents.Add(new PartEvent
                    { ut = 1100.0, partPersistentId = 7, eventType = PartEventType.EngineIgnited, value = 1f });
                var departure = (CirclingDeparture)System.Runtime.Serialization.FormatterServices
                    .GetUninitializedObject(typeof(CirclingDeparture));
                typeof(CirclingDeparture).GetProperty("Ship").SetValue(departure, new List<Recording> { ship });
                typeof(CirclingDeparture).GetProperty("LegStartUT").SetValue(departure, 1010.0);
                typeof(CirclingDeparture).GetProperty("LegEndUT").SetValue(departure, 1300.0);
                object unit = Unit(1000.0, 400.0, 400.0);
                System.Reflection.FieldInfo launches = typeof(GhostPlaybackLogic.LoopUnit).GetField(
                    "<Launches>k__BackingField",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                launches.SetValue(unit, new CirclingLaunches
                    { Inner = (LaunchTimings)launches.GetValue(unit), Departure = departure });

                world.Place(S, 720.0, 2000.0);
                world.Place(B, 0.0, 1000.0);
                world.Place(C, 0.0, 1000.0);
                Route slow = Add("slow", (GhostPlaybackLogic.LoopUnit)unit, 500.0, Stop(B, 1350.0, drop: 500.0));
                Route fast = AddFast(200.0, to: C, cost: 200.0);
                Tick(1000.0, 1200.0, 1250.0);
                Assert.Equal(Kind.OriginLacksCargo, fast.LastHoldKind);
                Tick(1350.0);
                Assert.Equal(1, slow.CompletedCycles);
                Assert.True(world[S] < 170.0, "left in S: " + world[S]);
            }
            finally
            {
                RouteCirclingFuel.ResetForTesting();
            }
        }

        // ------------------------------------------------------------------
        // Stored parts and docked neighbours
        // ------------------------------------------------------------------

        // catches: stored parts on the way not using up slots, or counted on another vessel or in the
        // half of a docked composite that is not the stop's.
        [Fact]
        public void ClaimsTakeSlotsAndTanksOfTheSamePartsOnly()
        {
            var parts = new RouteCargoAmounts();
            parts.Resources[LF] = 60.0;
            parts.Parts.Add(new InventoryPayloadItem { PartName = "evaRepairKit", IdentityHash = "kit", Quantity = 2 });
            var station = new EndpointPartScope(new[] { true, false }, false, 1);
            var visitor = new EndpointPartScope(new[] { false, true }, false, 1);
            var claims = new RouteRoomClaims();
            claims.Add(B, station, parts);

            var probe = new SlotProbe { Slots = 3, Fuel = 100.0 };
            Assert.Equal(40.0, claims.Limit(B, station, probe).ProbeResourceFreeCapacity(LF));
            Assert.Equal(1, probe.Slots);
            probe = new SlotProbe { Slots = 3, Fuel = 100.0 };
            Assert.Equal(40.0, claims.Limit(B, null, probe).ProbeResourceFreeCapacity(LF));
            Assert.Equal(1, probe.Slots);
            foreach (var other in new[] { Tuple.Create(B, visitor), Tuple.Create(C, station) })
            {
                probe = new SlotProbe { Slots = 3, Fuel = 100.0 };
                Assert.Equal(100.0, claims.Limit(other.Item1, other.Item2, probe).ProbeResourceFreeCapacity(LF));
                Assert.Equal(3, probe.Slots);
            }
        }

        private sealed class SlotProbe : StoredPartsProbe, IDeliveryCapacityProbe
        {
            internal int Slots;
            internal double Fuel;

            public double ProbeResourceFreeCapacity(string resourceName) => resourceName == LF ? Fuel : 0.0;
            public InventorySlotAddress ProbeFirstEmptyInventorySlot() =>
                Slots > 0 ? new InventorySlotAddress(1, 0, Slots) : InventorySlotAddress.None;
            protected override void OnSlotTaken(InventorySlotAddress address) => Slots--;
            public int ProbeInventoryStackableQuantity(InventoryPayloadItem item) => 1;
            public int ProbeInventoryUnitsThatFit(InventoryPayloadItem item, int requestedUnits) => requestedUnits;
            public void ConsumeInventoryCapacity(InventoryPayloadItem item, int units) { }
        }
    }
}
