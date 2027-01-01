using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Logistics;
using Parsek.Reaim;
using Xunit;
using Kind = Parsek.Logistics.RouteDispatchEvaluator.EligibilityFailureKind;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// A supply route between planets sends a ship at every transfer window, several under way at once (owner
    /// 2026-12-24, docs/dev/done/plans/plan-ships-at-every-window.md part 2), flown through the production tick with
    /// production tank reads and writes.
    ///
    /// <para>The windows open at 1000, 1300, 1600, ...; a flight takes 700 s and docks 650 s after it leaves, so
    /// three ships are under way. One of them leaves every 900 s.</para>
    /// </summary>
    [Collection("Sequential")]
    public class RouteShipsTests : IDisposable
    {
        private const string LF = "LiquidFuel";
        private const uint S = 10u, B = 30u, C = 40u;
        private const double Window = 300.0, Length = 700.0, Dock = 650.0;

        private readonly List<string> logLines = new List<string>();
        private readonly RouteFillUntilFullTests.World world = new RouteFillUntilFullTests.World();
        private string ancestor = "Sun";
        private readonly Dictionary<string, double> length = new Dictionary<string, double>();

        public RouteShipsTests()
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
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => Flight(r);
            RouteOrchestrator.LoopUnitBodyInfoForTesting = new OptimizerBurnCutsPhase0Tests.StockBodies();
        }

        private static void Reset()
        {
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            Ledger.ResetForTesting();
        }

        // ------------------------------------------------------------------
        // The flight, as MissionLoopUnitBuilder builds it (LoopShipsTests holds the real one)
        // ------------------------------------------------------------------

        private GhostPlaybackLogic.LoopUnit Ship(int owner, double anchorUT, double cadence, double length)
        {
            var plan = new ReaimMissionPlan { Supported = true, TargetBody = "Duna", CommonAncestor = ancestor };
            var schedule = new ReaimWindowPlanner.ReaimWindowSchedule
            {
                Valid = true, FirstDepartureUT = anchorUT, SynodicPeriodSeconds = Window,
                PhaseAnchorUT = anchorUT, CadenceSeconds = cadence,
            };
            return new GhostPlaybackLogic.LoopUnit(
                ownerIndex: owner, memberIndices: new[] { owner }, spanStartUT: 1000.0, spanEndUT: 1000.0 + length,
                cadenceSeconds: cadence, phaseAnchorUT: anchorUT, overlapCadenceSeconds: cadence,
                memberWindows: null, relaunchSchedule: null, reaimPlan: plan, reaimSchedule: schedule);
        }

        private double LengthOf(Route route) => length.TryGetValue(route.Id, out double l) ? l : Length;

        /// <summary>The unit the live build gives the route: one ship until the route says from when the others
        /// count, then the whole flight.</summary>
        private GhostPlaybackLogic.LoopUnit Flight(Route route)
        {
            int windows = (int)Math.Ceiling(LengthOf(route) / Window);
            double anchor = 1000.0 + Window * Math.Ceiling(Math.Max(0.0, route.LoopAnchorUT - 1000.0) / Window);
            GhostPlaybackLogic.LoopUnit first = Ship(0, anchor, windows * Window, LengthOf(route));
            int ships = MissionLoopUnitBuilder.PlannedShips(first, out _, out int stride);
            if (ships <= 1 || double.IsNaN(route.ShipsFromUT))
                return first;
            var units = new List<GhostPlaybackLogic.LoopUnit> { first };
            var numbers = new List<long> { 0L };
            for (int s = 1; s < ships; s++)
            {
                double leaves = anchor + s * stride * Window;
                long turns = Math.Max(0L, (long)Math.Ceiling((route.ShipsFromUT - leaves) / (windows * Window)));
                units.Add(Ship(s, leaves + turns * windows * Window, windows * Window, LengthOf(route)));
                numbers.Add(s + turns * ships);
            }
            return first.OfFlight(new GhostPlaybackLogic.FlightShips(units.ToArray(), numbers.ToArray()));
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

        private Route Add(double anchorUT, params RouteStop[] stops)
        {
            var route = new Route
            {
                Id = "ships", Name = "ships", Status = RouteStatus.Active, CreatedUT = 900.0, IsKscOrigin = true,
                BackingMissionTreeId = "tree-1", RecordedDockUT = stops[stops.Length - 1].RecordedDockUT,
                DockMemberRecordingId = "rec-1", DispatchInterval = Length, TransitDuration = Length,
                CostManifest = new Dictionary<string, double>(), Stops = stops.ToList(),
                SourceRefs = new List<RouteSourceRef>
                {
                    new RouteSourceRef { RecordingId = "rec-1", TreeId = "tree-1", RouteProofHash = "deadbeef" },
                },
            };
            RouteStore.AddRoute(route);
            RouteOrchestrator.RestartLoopObservation(route, anchorUT);
            return route;
        }

        private Route AddOneStop(double drop = 100.0) => Add(1000.0, Stop(B, 1000.0 + Dock, drop: drop));

        private void Tick(double ut) => RouteOrchestrator.Tick(ut, world);

        private void TickTo(double from, double to, double step = 10.0)
        {
            for (double ut = from; ut <= to; ut += step)
                Tick(ut);
        }

        private static List<RouteEvent> Rows(RouteEventType type) =>
            RouteEventLog.Events.Where(e => e.Type == type).ToList();

        private static double[] DocksOf(RouteEventType type = RouteEventType.RouteCargoDelivered) =>
            Rows(type).Select(e => Math.Round(RunUT(e))).ToArray();

        private static double RunUT(RouteEvent e) => e.HistoryUT;

        // Asked a moment later: at the very instant of a launch the clock still names the ship's run before it.
        private static List<int> Hidden(GhostPlaybackLogic.LoopUnit flight, Route route, double ut)
        {
            var mission = new Mission("m", "tree-1", "m");
            RouteLaunchGate.HoldsBack(route, mission, ut += 0.01);
            var hidden = new List<int>();
            for (int s = 0; s < flight.Ships.Count; s++)
                if (flight.Ships[s].Launches.TryGetActive(ut, out long launch)
                    && mission.StayedHome(flight.Ships[s].Launches.LaunchUT(launch), 60.0))
                    hidden.Add(s);
            return hidden;
        }

        // ------------------------------------------------------------------
        // Every window
        // ------------------------------------------------------------------

        // catches: a ship at every third window only, two runs under one id, a run flown twice.
        [Theory]
        [InlineData(10.0)]
        [InlineData(5000.0)]
        public void AShipAtEveryWindow_EachDeliversOnce(double step)
        {
            world.Place(B, 0.0, 1e6);
            Route route = AddOneStop();
            Tick(1000.0);
            Assert.Equal(1000.0, route.ShipsFromUT);
            TickTo(1010.0, 6000.0, step);
            Tick(6000.0);

            double[] docks = Enumerable.Range(0, 15).Select(k => 1650.0 + 300.0 * k).TakeWhile(d => d <= 6000.0).ToArray();
            Assert.Equal(docks, DocksOf());
            Assert.Equal(docks, DocksOf(RouteEventType.RouteDispatched));
            Assert.Equal(docks.Length, Rows(RouteEventType.RouteCargoDelivered).Select(e => e.RouteCycleId).Distinct().Count());
            Assert.Equal(docks.Length, route.CompletedCycles);
            Assert.Equal(0, route.SkippedCycles);
            Assert.Equal(100.0 * docks.Length, world[B], 6);
        }

        // catches: a trip between two moons of one planet, which is aimed anew at each of its windows too, sending
        // a second ship.
        [Fact]
        public void BetweenTwoMoonsOfOnePlanet_OneShip()
        {
            ancestor = "Kerbin";
            world.Place(B, 0.0, 1e6);
            Route route = AddOneStop();
            TickTo(1000.0, 4000.0);
            Assert.True(double.IsNaN(route.ShipsFromUT));
            Assert.Equal(new[] { 1650.0, 2550.0, 3450.0 }, DocksOf());
        }

        // catches: the countdown naming the newest ship's dock or launch instead of the next one.
        [Fact]
        public void TheCountdownsNameTheNextShip()
        {
            world.Place(B, 0.0, 1e6);
            Route route = AddOneStop();
            TickTo(1000.0, 1700.0);
            Assert.True(RouteLoopClock.TryComputeSecondsToNextDockCrossing(
                Flight(route), 1700.0, route.RecordedDockUT, route.LastObservedLoopCycleIndex, out double dock));
            Assert.Equal(250.0, dock, 2);
            Assert.True(RouteOrchestrator.TryComputeSecondsToNextDispatchWindow(
                route, 1700.0, out double launch, out RouteWindowBasis basis, out string target));
            Assert.Equal(200.0, launch, 2);
            Assert.Equal(RouteWindowBasis.ReaimWindows, basis);
            Assert.Equal("Duna", target);
        }

        // catches: "every 2nd window" flying every 2nd ship's launch, or counting per ship.
        [Theory]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(5)]
        public void EveryNthWindow_CountsTheWindowsOfAllShips(int n)
        {
            world.Place(B, 0.0, 1e6);
            Route route = AddOneStop();
            route.CadenceMultiplier = n;
            TickTo(1000.0, 8000.0);
            Assert.Equal(
                Enumerable.Range(0, 40).Select(k => 1650.0 + 300.0 * n * k).TakeWhile(d => d <= 8000.0).ToArray(), DocksOf());
        }

        // ------------------------------------------------------------------
        // Room at the station
        // ------------------------------------------------------------------

        // catches: ships that leave for a station the ships before them fill, a held ship drawn, or drawn again
        // after its dock passed while others fly, and the ships that left hidden with it.
        [Fact]
        public void OnlyShipsWithRoomLeave_AndEachHeldOneIsNotDrawnUntilItLaunchesAgain()
        {
            world.Place(B, 800.0, 1000.0);
            Route route = AddOneStop();
            GhostPlaybackLogic.LoopUnit flight = default;
            for (double ut = 1000.0; ut <= 2790.0; ut += 10.0)
            {
                Tick(ut);
                flight = Flight(route);
                // Ships 0 and 1 (1000, 1300) fill it; ship 2 (1600) stays home, and so does ship 0 at 1900.
                string expected = ut < 1600.0 ? "" : ut < 1900.0 ? "2" : ut < 2200.0 ? "0,2" : "0,1,2";
                Assert.Equal("at " + ut + ": " + expected, "at " + ut + ": " + string.Join(",", Hidden(flight, route, ut)));
            }
            Assert.Equal(new[] { 1650.0, 1950.0 }, DocksOf());
            Assert.Equal(1000.0, world[B], 6);
            Assert.Equal(Kind.DestinationFull, route.LastHoldKind);

            // The player takes 150: ship 0 leaves again at 2800 and ship 1 at 3100 for what it leaves.
            world[B] = 850.0;
            TickTo(2800.0, 3390.0);
            Assert.Equal(new[] { 2 }, Hidden(Flight(route), route, 3390.0));
            TickTo(3400.0, 3760.0);
            Assert.Equal(new[] { 1650.0, 1950.0, 3450.0, 3750.0 }, DocksOf());
            Assert.Equal(1000.0, world[B], 6);
        }

        // catches: the same answers depending on how the time was passed, over random routes on which the player
        // changes the interval, burns and refills, and saves and loads.
        [Fact]
        public void AnyWarp_BringsWhatStepByStepBrings()
        {
            string Play(int seed, bool warp)
            {
                StartClean();
                var random = new Random(seed);
                world.Place(B, 600.0, 1000.0);
                world.Place(C, 2000.0, 1e6);
                RouteStop to = Stop(B, 1000.0 + Dock, drop: 40.0 + 30.0 * (seed % 9));
                Route route = seed % 2 == 0 ? Add(1000.0, to)
                    : Add(1000.0, Stop(C, 1000.0 + Dock - (seed % 4 == 1 ? 40.0 : 120.0) * (1 + seed % 5),
                        load: 40.0 + 30.0 * (seed % 9)), to);
                length[route.Id] = 660.0 + 90.0 * (seed % 11);
                route.CadenceMultiplier = 1 + seed % 3;
                double ut = 1000.0;
                Tick(ut);
                for (int leg = 0; leg < 12; leg++)
                {
                    double until = ut + random.Next(50, 1500);
                    while (ut < until)
                        Tick(ut = warp ? until : Math.Min(until, ut + 7.0));
                    // What the player does at one moment is the same in both.
                    world[B] = Math.Max(0.0, world[B] - random.Next(0, 400));
                    world[C] += random.Next(0, 300);
                    switch (random.Next(0, 6))
                    {
                        case 0:
                            RouteCadence.ApplyMultiplier(route, random.Next(1, 4), ut);
                            // A new interval counts from the tick after the click.
                            Tick(ut);
                            break;
                        case 1:
                            var node = new ConfigNode("ROUTE");
                            RouteCodec.SerializeInto(route, node);
                            RouteStore.RemoveRoute(route.Id);
                            RouteStore.AddRoute(route = RouteCodec.DeserializeFrom(node));
                            break;
                        case 2:
                            if (route.Status == RouteStatus.Paused)
                                RouteOrchestrator.TryActivate(route, ut);
                            else
                                RouteOrchestrator.TryPause(route, ut);
                            Tick(ut);
                            break;
                    }
                }
                // Every run starts at the route's first stop, under a number of its own.
                double firstDockUT = route.Stops[0].RecordedDockUT;
                Assert.All(Rows(RouteEventType.RouteDispatched), e =>
                    Assert.InRange(Math.IEEERemainder(RunUT(e) - firstDockUT, Window), -0.01, 0.01));
                Assert.Equal(Rows(RouteEventType.RouteDispatched).Count,
                    Rows(RouteEventType.RouteDispatched).Select(e => e.RouteCycleId).Distinct().Count());
                return "seed " + seed + "\n" + string.Join("\n", RouteEventLog.Events.Select(e =>
                    e.Type + " " + e.RouteCycleId + " " + RunUT(e).ToString("F1") + " "
                    + (e.RouteResourceManifest != null && e.RouteResourceManifest.TryGetValue(LF, out double v) ? v.ToString("F3") : "")))
                    + "\ntanks " + world[B].ToString("F3") + " " + world[C].ToString("F3")
                    + " done " + route.CompletedCycles + " held " + route.SkippedCycles;
            }
            int delivered = 0;
            for (int seed = 1; seed <= 60; seed++)
            {
                string stepped = Play(seed, warp: false);
                delivered += Rows(RouteEventType.RouteCargoDelivered).Count;
                Assert.Equal(stepped, Play(seed, warp: true));
                logLines.Clear();
            }
            Assert.True(delivered > 300, "delivered " + delivered);
        }

        // ------------------------------------------------------------------
        // Send once, pause
        // ------------------------------------------------------------------

        // catches: Send once sending a ship at every window until the first one docks.
        [Fact]
        public void SendOnce_SendsOneShip()
        {
            world.Place(B, 0.0, 1e6);
            Route route = AddOneStop();
            route.TransitionTo(RouteStatus.Paused, "test");
            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 1010.0));
            for (double ut = 1010.0; ut <= 1940.0; ut += 10.0)
            {
                Tick(ut);
                if (ut >= 1310.0)
                    Assert.Equal(ut < 1600.0 ? new int[0] : ut < 1900.0 ? new[] { 1 } : new[] { 1, 2 },
                        Hidden(Flight(route), route, ut));
            }
            TickTo(1950.0, 4000.0);
            Assert.Equal(new[] { 1950.0 }, DocksOf());
            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.Equal(0, route.SkippedCycles);
        }

        // catches: the ships that were not sent delivering, or counted as held, when the player takes the pause back.
        [Fact]
        public void PauseTakenBack_TheShipsNotSentBringNothing()
        {
            world.Place(B, 0.0, 1e6);
            Route route = AddOneStop();
            TickTo(1000.0, 1200.0);
            route.PauseAfterCurrentCycle = true;
            TickTo(1210.0, 1400.0);
            Assert.True(Assert.Single(route.HeldLaunches).NotSent);
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            Assert.True(Assert.Single(RouteCodec.DeserializeFrom(node).HeldLaunches).NotSent);
            route.PauseAfterCurrentCycle = false;
            TickTo(1410.0, 2600.0);
            Assert.Equal(new[] { 1650.0, 2250.0, 2550.0 }, DocksOf());
            Assert.Equal(0, route.SkippedCycles);
            Assert.Equal(3, Rows(RouteEventType.RouteCargoDelivered).Select(e => e.RouteCycleId).Distinct().Count());
        }

        // ------------------------------------------------------------------
        // Saves, and routes that ran before
        // ------------------------------------------------------------------

        // catches: ships under way lost, repeated or drawn again after a save and a load at any moment.
        [Fact]
        public void SaveAndLoadAtAnyMoment()
        {
            string Play(double saveUT)
            {
                StartClean();
                world.Place(B, 700.0, 1000.0);
                AddOneStop();
                for (double ut = 1000.0; ut <= 5000.0; ut += 10.0)
                {
                    if (ut == saveUT)
                    {
                        Route old = RouteStore.CommittedRoutes.Single();
                        var node = new ConfigNode("ROUTE");
                        RouteCodec.SerializeInto(old, node);
                        RouteStore.RemoveRoute(old.Id);
                        Route loaded = RouteCodec.DeserializeFrom(node);
                        RouteLoadReconcile.CountTodaysTimingFrom(new[] { loaded }, ut);
                        RouteStore.AddRoute(loaded);
                    }
                    if (ut == 3000.0)
                        world[B] = 500.0;
                    Tick(ut);
                }
                Route route = RouteStore.CommittedRoutes.Single();
                return string.Join(" ", DocksOf()) + " held " + string.Join(" ", DocksOf(RouteEventType.RouteHeld))
                    + " done " + route.CompletedCycles + " skipped " + route.SkippedCycles + " from " + route.ShipsFromUT
                    + " hidden " + string.Join(",", Hidden(Flight(route), route, 5000.0));
            }
            string expected = Play(double.NaN);
            for (double save = 1000.0; save <= 4000.0; save += 70.0)
                Assert.Equal("at " + save + " " + expected, "at " + save + " " + Play(save));
        }

        // catches: a route that flew one ship so far (a save of 1.0.5) finding two more in the middle of their
        // flight, losing the one it has in the air, or paying a delivered window again.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ARouteWithOneShipUntilNow_SendsTheOthersFromNowOn(bool loaded)
        {
            world.Place(B, 0.0, 1e6);
            Route route = AddOneStop();
            // Launches 1000, 1900 and 2800 of its own clock; the first two have docked.
            route.LastObservedLoopCycleIndex = 1;
            route.CompletedCycles = 2;
            route.ReaimWindowBasisEngaged = true;
            route.BackingCadenceSeconds = 900.0;
            route.BackingPhaseAnchorUT = 1000.0;
            route.LaunchesCheckedUT = 2800.0;
            if (loaded)
                route.TrueWindowsFromUT = 3000.0;
            Tick(3000.0);
            Assert.Equal(3000.0, route.ShipsFromUT);
            TickTo(3010.0, 5000.0);
            // Its ship of 2800, then 3100, 3400, ... in turn.
            Assert.Equal(new[] { 3450.0, 3750.0, 4050.0, 4350.0, 4650.0, 4950.0 }, DocksOf());
            Assert.Equal(8, route.CompletedCycles);
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]") || l.Contains("[ERROR]"));
        }

        // catches: the ship that is between its two docks, or that has both ahead, losing its cargo to the numbers
        // no ship flies when the further ships begin; a dock between the load and the first tick lost with it.
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void ARouteWithOneShipUntilNow_LosesAndRepeatsNothing_WheneverTheOthersBegin(int stops)
        {
            for (double begin = 1010.0; begin <= 3700.0; begin += 30.0)
                foreach (double firstTick in new[] { 0.0, 20.0 })
                {
                    StartClean();
                    world.Place(B, 0.0, 1e6);
                    world.Place(C, 1e5, 1e6);
                    Route route = stops == 1 ? AddOneStop()
                        : Add(1000.0, Stop(C, 1550.0, load: 100.0), Stop(B, 1650.0, drop: 100.0));
                    ancestor = "Kerbin";
                    TickTo(1000.0, begin - 10.0);
                    ancestor = "Sun";
                    TickTo(begin + firstTick, 6000.0);

                    GhostPlaybackLogic.LoopUnit flight = Flight(route);
                    double[] docks = Enumerable.Range(0, 40).Where(g => RouteLoopClock.HasShip(flight, g))
                        .Select(g => flight.Launches.LaunchUT(g) + 650.0).Where(d => d <= begin + firstTick + 4000.0 && d <= 5900.0)
                        .ToArray();
                    string at = $"stops {stops} begin {begin} first tick +{firstTick}: ";
                    Assert.Equal(at + string.Join(" ", docks), at + string.Join(" ", DocksOf().Where(d => d <= docks.Last())));
                    if (stops == 2)
                        foreach (IGrouping<string, RouteEvent> run in RouteEventLog.Events
                                     .Where(e => e.RouteCycleId != null).GroupBy(e => e.RouteCycleId))
                            Assert.True(run.Max(RunUT) - run.Min(RunUT) <= 101.0, at + run.Key);
                    logLines.Clear();
                }
        }

        // catches: ships that "every 2nd window" flies empty taking the room of one that delivers, before the
        // first dock has said which windows count.
        [Fact]
        public void EveryNthWindow_TheShipsBetweenClaimNoRoomBeforeTheFirstDock()
        {
            world.Place(B, 800.0, 1000.0);
            Route route = AddOneStop();
            route.CadenceMultiplier = 2;
            TickTo(1000.0, 3000.0);
            Assert.Equal(new[] { 1650.0, 2250.0 }, DocksOf());
        }

        // catches: the Create Route and Trim windows naming the time between the launches of one ship.
        [Fact]
        public void TheTrimWindow_NamesTheTimeBetweenTheLaunchesOfAllShips()
        {
            world.Place(B, 0.0, 1e6);
            Route route = AddOneStop();
            Tick(1000.0);
            Assert.True(RouteOrchestrator.TryGetRunGaps(route, 1000.0, out double running, out _));
            Assert.Equal(Window, running, 6);
            var scratch = new Route
            {
                Id = "scratch", RecordedDockUT = 1650.0, Stops = route.Stops, BackingMissionTreeId = "tree-1",
                TransitDuration = Length, CadenceMultiplier = 1,
            };
            var preview = new RouteTrimPreview { Eligible = true, Scratch = scratch, TransitSeconds = Length };
            RouteTrimService.FillRunGaps(preview, 1000.0);
            Assert.Equal(running, preview.RunGapSeconds, 6);
            Assert.True(double.IsNaN(scratch.ShipsFromUT));
        }

        // catches: a route trimmed and switched on in the future that a rewind took back keeping its further ships
        // at home until that future comes.
        [Fact]
        public void ARewindForgetsWhenTheShipsOfTheTakenBackFutureBegan()
        {
            world.Place(B, 0.0, 1e6);
            Route route = AddOneStop();
            Tick(1000.0);
            route.ShipsFromUT = 9000.0;
            RouteRewindClassifier.ResetCycleStateForRewind(route, 2000.0);
            TickTo(2000.0, 4000.0);
            Assert.Equal(route.LoopAnchorUT, route.ShipsFromUT);
            Assert.Equal(new[] { 2250.0, 2550.0, 2850.0, 3150.0, 3450.0, 3750.0 }, DocksOf().Skip(1));
        }

        // catches: the interval changed in the middle of several flights paying a dock twice or losing one.
        [Fact]
        public void ChangingTheInterval_KeepsTheShipsUnderWay()
        {
            world.Place(B, 0.0, 1e6);
            Route route = AddOneStop();
            TickTo(1000.0, 2000.0);
            Assert.Equal(new[] { 1650.0, 1950.0 }, DocksOf());
            Assert.True(RouteCadence.ApplyMultiplier(route, 2, 2000.0));
            TickTo(2010.0, 4000.0);
            Assert.Equal(new[] { 1650.0, 1950.0, 2250.0, 2850.0, 3450.0 }, DocksOf());
        }

        // ------------------------------------------------------------------
        // Several stops
        // ------------------------------------------------------------------

        // catches: runs of several stops mixed up while more than one ship is under way.
        [Theory]
        [InlineData(10.0)]
        [InlineData(5000.0)]
        public void TwoStopsWithinAWindow_AShipAtEveryWindow(double step)
        {
            world.Place(B, 0.0, 1e6);
            world.Place(C, 1e5, 1e6);
            Route route = Add(1000.0, Stop(C, 1550.0, load: 100.0), Stop(B, 1650.0, drop: 100.0));
            Tick(1000.0);
            TickTo(1010.0, 4000.0, step);
            Tick(4000.0);
            Assert.Equal(new[] { 1650.0, 1950.0, 2250.0, 2550.0, 2850.0, 3150.0, 3450.0, 3750.0 }, DocksOf());
            Assert.Equal(new[] { 1550.0, 1850.0, 2150.0, 2450.0, 2750.0, 3050.0, 3350.0, 3650.0, 3950.0 },
                DocksOf(RouteEventType.RouteCargoPickedUp));
            foreach (IGrouping<string, RouteEvent> run in RouteEventLog.Events.Where(e => e.RouteCycleId != null).GroupBy(e => e.RouteCycleId))
                Assert.InRange(run.Max(RunUT) - run.Min(RunUT), 0.0, 101.0);
            Assert.Equal(8, route.CompletedCycles);
        }

        private Route AddFarApart(double apart, double drop = 100.0) => Add(1000.0,
            Stop(C, 1000.0 + Dock - apart, load: drop), Stop(B, 1000.0 + Dock, drop: drop));

        // Every run loads once, delivers what it loaded, apart seconds later, under an id of its own.
        private static void AssertRunsAreWhole(double apart, string at = "")
        {
            foreach (IGrouping<string, RouteEvent> run in RouteEventLog.Events
                         .Where(e => e.RouteCycleId != null && e.Type != RouteEventType.RouteHeld).GroupBy(e => e.RouteCycleId))
            {
                List<RouteEvent> loads = run.Where(e => e.Type == RouteEventType.RouteCargoPickedUp).ToList();
                List<RouteEvent> drops = run.Where(e => e.Type == RouteEventType.RouteCargoDelivered).ToList();
                Assert.True(loads.Count == 1 && drops.Count <= 1
                    && run.Count(e => e.Type == RouteEventType.RouteDispatched) == 1, at + " " + run.Key);
                if (drops.Count == 1)
                    Assert.True(Math.Abs(RunUT(drops[0]) - RunUT(loads[0]) - apart) < 0.01,
                        at + " " + run.Key + ": " + RunUT(loads[0]) + " to " + RunUT(drops[0]));
            }
        }

        // catches: docks of two runs in turns, which the stops' cursors alone cannot tell apart: a run that ends
        // the one before it, brings its cargo or has its id, a launch left out.
        [Theory]
        [InlineData(200.0, 10.0)]
        [InlineData(290.0, 5000.0)]
        [InlineData(300.0, 10.0)]
        [InlineData(310.0, 10.0)]
        [InlineData(310.0, 5000.0)]
        [InlineData(600.0, 10.0)]
        [InlineData(640.0, 10.0)]
        [InlineData(640.0, 5000.0)]
        public void StopsFurtherApartThanAWindow_AShipAtEveryWindow(double apart, double step)
        {
            world.Place(B, 0.0, 1e6);
            world.Place(C, 1e5, 1e6);
            Route route = AddFarApart(apart);
            Tick(1000.0);
            TickTo(1010.0, 4000.0, step);
            Tick(4000.0);
            Assert.Equal(new[] { 1650.0, 1950.0, 2250.0, 2550.0, 2850.0, 3150.0, 3450.0, 3750.0 }, DocksOf());
            int loads = (int)Math.Floor((4000.0 - (1650.0 - apart)) / 300.0) + 1;
            Assert.Equal(Enumerable.Range(0, loads).Select(k => 1650.0 - apart + 300.0 * k),
                DocksOf(RouteEventType.RouteCargoPickedUp));
            AssertRunsAreWhole(apart);
            Assert.Equal(8, route.CompletedCycles);
            Assert.Equal(loads - 8, route.OpenRuns?.Count ?? 0);
            Assert.Equal(800.0, world[B], 6);
            Assert.Equal(1e5 - 100.0 * loads, world[C], 6);
        }

        // catches: a middle stop that ends or skips a run; one ship leaving out a stop of another.
        [Fact]
        public void ThreeStops_WithARunAtEach()
        {
            world.Place(B, 0.0, 1e6);
            world.Place(C, 1e5, 1e6);
            world.Place(S, 0.0, 1e6);
            Route route = Add(1000.0, Stop(C, 1020.0, load: 100.0), Stop(S, 1330.0, drop: 30.0), Stop(B, 1650.0, drop: 70.0));
            TickTo(1000.0, 5000.0);
            double[] at = Enumerable.Range(0, 12).Select(k => 1650.0 + 300.0 * k).ToArray();
            Assert.Equal(at, Rows(RouteEventType.RouteCargoDelivered).Where(e => e.RouteStopIndex == 2).Select(RunUT));
            Assert.Equal(at.Length, route.CompletedCycles);
            Assert.Equal(70.0 * at.Length, world[B], 6);
            Assert.Equal(30.0 * 13, world[S], 6);
            Assert.All(RouteEventLog.Events.Where(e => e.RouteCycleId != null).GroupBy(e => e.RouteCycleId),
                run => Assert.InRange(run.Max(RunUT) - run.Min(RunUT), 0.0, 630.01));
        }

        // catches: a load that forgets which runs are under way, or gives two of them one id.
        [Fact]
        public void StopsFarApart_SaveAndLoadAtAnyMoment()
        {
            string Play(double saveUT)
            {
                StartClean();
                world.Place(B, 700.0, 1000.0);
                world.Place(C, 1e5, 1e6);
                AddFarApart(500.0);
                for (double ut = 1000.0; ut <= 5000.0; ut += 10.0)
                {
                    if (ut == saveUT)
                    {
                        Route old = RouteStore.CommittedRoutes.Single();
                        var node = new ConfigNode("ROUTE");
                        RouteCodec.SerializeInto(old, node);
                        RouteStore.RemoveRoute(old.Id);
                        Route loaded = RouteCodec.DeserializeFrom(node);
                        RouteLoadReconcile.CountTodaysTimingFrom(new[] { loaded }, ut);
                        RouteStore.AddRoute(loaded);
                    }
                    if (ut == 3000.0)
                        world[B] = 100.0;
                    Tick(ut);
                }
                AssertRunsAreWhole(500.0, "saved at " + saveUT);
                Route route = RouteStore.CommittedRoutes.Single();
                return string.Join(" ", DocksOf()) + " loads " + string.Join(" ", DocksOf(RouteEventType.RouteCargoPickedUp))
                    + " held " + string.Join(" ", DocksOf(RouteEventType.RouteHeld)) + " done " + route.CompletedCycles
                    + " skipped " + route.SkippedCycles + " under way " + RouteOrchestrator.FormatOpenRuns(route)
                    + " tanks " + world[B] + " " + world[C];
            }
            string expected = Play(double.NaN);
            Assert.Contains(" held 2050", expected);
            for (double save = 1000.0; save <= 4600.0; save += 70.0)
                Assert.Equal("at " + save + " " + expected, "at " + save + " " + Play(save));
        }

        // catches: a full station refilled past its room by runs that had loaded when it was counted.
        [Fact]
        public void StopsFarApart_ShipsThatHaveLoadedKeepTheirRoom()
        {
            world.Place(B, 750.0, 1000.0);
            world.Place(C, 1e5, 1e6);
            Route route = AddFarApart(550.0);
            TickTo(1000.0, 4000.0);
            // 100 and 100 and the 50 that fit; the runs after them stay home.
            Assert.Equal(new[] { 1650.0, 1950.0, 2250.0 }, DocksOf());
            Assert.Equal(1000.0, world[B], 6);
            Assert.Equal(1e5 - 300.0, world[C], 6);
            Assert.True(route.SkippedCycles > 3);
            AssertRunsAreWhole(550.0);
        }

        // catches: a pause that drops the runs under way or sends another one; Send once with several.
        [Fact]
        public void StopsFarApart_APauseLetsEveryRunUnderWayFinish()
        {
            world.Place(B, 0.0, 1e6);
            world.Place(C, 1e5, 1e6);
            Route route = AddFarApart(600.0);
            TickTo(1000.0, 1640.0);
            Assert.Equal(2, route.OpenRuns.Count);
            Assert.True(RouteOrchestrator.TryPause(route, 1645.0));
            TickTo(1650.0, 1940.0);
            Assert.Equal(RouteStatus.Active, route.Status);
            TickTo(1950.0, 4000.0);
            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.Equal(new[] { 1650.0, 1950.0 }, DocksOf());
            Assert.Equal(new[] { 1050.0, 1350.0 }, DocksOf(RouteEventType.RouteCargoPickedUp));
            Assert.Null(route.OpenRuns);
            Assert.False(RouteOrchestrator.IsRunUnderWay(route));
            Assert.Equal(1950.0, Assert.Single(Rows(RouteEventType.RoutePaused)).UT);

            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 4010.0));
            TickTo(4010.0, 7000.0);
            Assert.Equal(new[] { 1650.0, 1950.0, 4950.0 }, DocksOf());
            Assert.Equal(RouteStatus.Paused, route.Status);
            AssertRunsAreWhole(600.0);
        }

        // catches: an interval changed at any moment that loses, repeats or mixes up a run between its stops.
        [Fact]
        public void StopsFarApart_TheIntervalChangesAtAnyMoment()
        {
            for (double at = 1010.0; at <= 3000.0; at += 30.0)
            {
                StartClean();
                world.Place(B, 0.0, 1e6);
                world.Place(C, 1e5, 1e6);
                Route route = AddFarApart(500.0);
                TickTo(1000.0, at);
                Assert.True(RouteCadence.ApplyMultiplier(route, 2, at));
                TickTo(at + 10.0, 5000.0);
                AssertRunsAreWhole(500.0, "changed at " + at);
                double[] loads = DocksOf(RouteEventType.RouteCargoPickedUp);
                Assert.Equal(loads.Select(l => l + 500.0).Where(d => d <= 5000.0), DocksOf());
                Assert.All(loads.Zip(loads.Skip(1), (a, b) => new { a, step = b - a }),
                    l => Assert.True(l.step == (l.a + 300.0 <= at ? 300.0 : 600.0) || (l.a <= at && l.step == 300.0),
                        "changed at " + at + ": " + string.Join(" ", loads)));
            }
        }

        // catches: the one run a route has between its stops when its further ships begin, or when they end again,
        // losing its cargo or paying twice; two runs on one number.
        [Fact]
        public void StopsFarApart_LosesNothing_WheneverTheOtherShipsBeginAndEnd()
        {
            for (double begin = 1010.0; begin <= 2800.0; begin += 70.0)
                for (double end = begin + 500.0; end <= begin + 1700.0; end += 130.0)
                {
                    StartClean();
                    world.Place(B, 0.0, 1e6);
                    world.Place(C, 1e5, 1e6);
                    Route route = AddFarApart(500.0);
                    ancestor = "Kerbin";
                    TickTo(1000.0, begin - 10.0);
                    ancestor = "Sun";
                    TickTo(begin, end - 10.0);
                    AssertRunsAreWhole(500.0, "begin " + begin);
                    ancestor = "Kerbin";
                    if (route.ShipsFromUT > 0.0)
                        route.ShipsFromUT = double.NaN;
                    TickTo(end, end + 6000.0);
                    // No cargo is lost: what was loaded has been delivered but for the run on its way now.
                    string at = "begin " + begin + " end " + end + ": ";
                    Assert.True(Rows(RouteEventType.RouteCargoPickedUp).Count - Rows(RouteEventType.RouteCargoDelivered).Count
                        == (route.OpenRuns?.Count ?? 0) && (route.OpenRuns?.Count ?? 0) <= 1, at + RouteOrchestrator.FormatOpenRuns(route));
                    Assert.Equal(1e5, world[C] + world[B] + 100.0 * (route.OpenRuns?.Count ?? 0), 6);
                    Assert.True(Rows(RouteEventType.RouteDispatched).Select(e => e.RouteCycleId).Distinct().Count()
                        == Rows(RouteEventType.RouteDispatched).Count, at);
                    logLines.Clear();
                }
        }

        // catches: runs under way that a changed interval no longer counts: a ship sent for room they will fill, or a
        // pause that ends the route with them still between their stops.
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void StopsFarApart_AChangedIntervalStillCountsTheRunsUnderWay(int every)
        {
            world.Place(B, 800.0, 1000.0);
            world.Place(C, 1e5, 1e6);
            Route route = AddFarApart(600.0);
            TickTo(1000.0, 1400.0);
            Assert.Equal(2, route.OpenRuns.Count);
            if (every > 1)
                Assert.True(RouteCadence.ApplyMultiplier(route, every, 1400.0));
            TickTo(1410.0, 1500.0);
            Assert.True(RouteOrchestrator.TryPause(route, 1500.0));
            TickTo(1510.0, 4000.0);
            Assert.Equal(new[] { 1650.0, 1950.0 }, DocksOf());
            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.True(RouteOrchestrator.TryActivate(route, 4000.0));
            TickTo(4010.0, 7000.0);
            Assert.Equal(1000.0, world[B], 6);
            Assert.Equal(1e5 - 200.0, world[C], 6);
        }

        // catches: a loop started over with a launch held among the runs under way: their cargo never comes, and the
        // held launch's id is given to a run.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StopsFarApart_ALostStationFoundAgain_GetsWhatTheRunsHadLoaded(bool held)
        {
            world.Place(B, 0.0, 1e6);
            world.Place(C, 1e5, 1e6);
            Route route = AddFarApart(640.0);
            TickTo(1000.0, 1320.0);
            if (held)
                world[C] = 0.0;
            TickTo(1330.0, 1640.0);
            if (held)
                world[C] = 99800.0;
            Assert.Equal(held ? 2 : 3, route.OpenRuns.Count);
            world.Lose(B);
            TickTo(1650.0, 1690.0);
            Assert.Equal(RouteStatus.EndpointLost, route.Status);
            world.Place(B, 0.0, 1e6);
            Assert.True(RouteOrchestrator.TryRecoverEndpointLostAfterRescan(route, 1700.0));
            Assert.Equal(held ? 1 : 2, route.DroppedRunIds.Count);
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            Assert.Equal(route.DroppedRunIds, RouteCodec.DeserializeFrom(node).DroppedRunIds);
            TickTo(1700.0, 6000.0);
            Assert.Null(route.DroppedRunIds);
            // The first run is lost with the station.
            Assert.Equal(1e5 - 100.0, world[C] + world[B] + 100.0 * route.OpenRuns.Count, 6);
            Assert.Empty(Rows(RouteEventType.RouteHeld).Select(e => e.RouteCycleId)
                .Intersect(Rows(RouteEventType.RouteDispatched).Select(e => e.RouteCycleId)));
        }

        // catches: any order of play that loads or brings a run's cargo twice, loses it, gives an id twice or leaves
        // a run under way for ever.
        [Fact]
        public void StopsFarApart_RandomPlay_EveryRunBringsWhatItLoaded()
        {
            for (int seed = 1; seed <= 60; seed++)
                RandomPlay(seed);
        }

        private void RandomPlay(int seed)
        {
            StartClean();
            logLines.Clear();
            ancestor = "Sun";
            var random = new Random(seed);
            world.Place(B, 0.0, 1e6);
            world.Place(C, 1e6, 1e7);
            Route route = AddFarApart(random.Next(10, 640));
            double ut = 1000.0;
            Tick(ut);
            var played = new List<string>();
            void Play(double seconds)
            {
                double until = ut + seconds, step = new[] { 10.0, 70.0, 1e6 }[random.Next(3)];
                while (ut < until)
                    Tick(ut = Math.Min(until, ut + step));
            }
            void Find()
            {
                world.Place(B, 0.0, 1e6);
                if (route.Status == RouteStatus.EndpointLost)
                    RouteOrchestrator.TryRecoverEndpointLostAfterRescan(route, ut);
            }
            for (int leg = 0; leg < 25; leg++)
            {
                Play(random.Next(5, 900));
                int what = random.Next(0, 9);
                played.Add(ut + ":" + what + " " + route.Status + RouteOrchestrator.FormatOpenRuns(route));
                switch (what)
                {
                    case 0:
                        RouteCadence.ApplyMultiplier(route, random.Next(1, 5), ut);
                        break;
                    case 1:
                        var node = new ConfigNode("ROUTE");
                        RouteCodec.SerializeInto(route, node);
                        RouteStore.RemoveRoute(route.Id);
                        route = RouteCodec.DeserializeFrom(node);
                        RouteLoadReconcile.CountTodaysTimingFrom(new[] { route }, ut);
                        RouteStore.AddRoute(route);
                        break;
                    case 2:
                        if (route.Status == RouteStatus.Paused)
                            RouteOrchestrator.TryActivate(route, ut);
                        else
                            RouteOrchestrator.TryPause(route, ut);
                        break;
                    case 3:
                        RouteOrchestrator.TrySendOneCycleNow(route, ut);
                        break;
                    case 4:
                        world[C] = random.Next(2) == 0 ? 1e6 : random.Next(0, 400);
                        break;
                    case 5:
                    case 6:
                        world.Lose(B);
                        Play(random.Next(5, 700));
                        Find();
                        break;
                    case 7:
                        ancestor = ancestor == "Sun" ? "Kerbin" : "Sun";
                        break;
                    case 8:
                        if (route.Status != RouteStatus.Active)
                            break;
                        route.TransitionTo(RouteStatus.MissingSourceRecording, "test");
                        Play(random.Next(5, 2000));
                        route.TransitionTo(RouteStatus.Active, "test");
                        RouteOrchestrator.MarkCursorSeedPending(route, "source-recovered");
                        break;
                }
                Tick(ut);
            }
            world[C] = 1e6;
            if (route.Status == RouteStatus.Paused)
                RouteOrchestrator.TryActivate(route, ut);
            while (route.DroppedRunIds != null && ut < 1e5)
                Tick(ut += 10.0);
            RouteOrchestrator.TryPause(route, ut);
            for (int i = 0; i < 400; i++)
                Tick(ut += 10.0);

            string at = "seed " + seed + " " + route.Status + RouteOrchestrator.FormatOpenRuns(route) + "\n" + string.Join("\n", played) + "\n";
            Assert.True(route.Status == RouteStatus.Paused && route.OpenRuns == null && route.DroppedRunIds == null, at);
            string[] Ids(RouteEventType type) => Rows(type).Select(e => e.RouteCycleId).ToArray();
            string[] sent = Ids(RouteEventType.RouteDispatched), loads = Ids(RouteEventType.RouteCargoPickedUp),
                drops = Ids(RouteEventType.RouteCargoDelivered);
            // A run whose station is gone when it docks is lost with it.
            string[] lost = logLines.Where(l => l.Contains(" lostUndelivered=1 "))
                .Select(l => Regex.Match(l, @" cycle=(\S+) ").Groups[1].Value).ToArray();
            Assert.True(sent.Distinct().Count() == sent.Length && loads.Distinct().Count() == loads.Length
                && drops.Distinct().Count() == drops.Length, at + "twice");
            Assert.True(!Ids(RouteEventType.RouteHeld).Intersect(sent).Any(), at + "a held launch's id flies");
            Assert.True(!loads.Except(drops).Except(lost).Any(), at + "never brought: " + string.Join(" ", loads.Except(drops).Except(lost)));
        }

        // catches: a part of a damaged list read, which gives two runs one id.
        [Fact]
        public void ADamagedListOfRuns_IsLeftOutWhole()
        {
            world.Place(B, 0.0, 1e6);
            world.Place(C, 1e5, 1e6);
            Route route = AddFarApart(600.0);
            TickTo(1000.0, 2000.0);
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            ConfigNode[] runs = node.GetNodes("OPEN_RUN");
            Assert.Equal(2, runs.Length);
            Assert.Equal(route.OpenRuns, RouteCodec.DeserializeFrom(node).OpenRuns);
            string first = runs[0].GetValue("cycle"), second = runs[1].GetValue("cycle");
            runs[0].SetValue("cycle", "x");
            Assert.Null(RouteCodec.DeserializeFrom(node).OpenRuns);
            runs[0].SetValue("cycle", second);
            Assert.Null(RouteCodec.DeserializeFrom(node).OpenRuns);
            runs[1].SetValue("cycle", first);
            Assert.Equal(route.OpenRuns.Select(r => r.Cycle), RouteCodec.DeserializeFrom(node).OpenRuns.Select(r => r.Cycle));
        }

        // catches: a dock of an older ship hiding why the newest one stayed home, or showing its own old reason.
        [Fact]
        public void TheReasonOfTheNewestHeldShip_StandsUntilTheNextLaunch()
        {
            world.Place(B, 800.0, 1000.0);
            Route route = AddOneStop();
            for (double ut = 1000.0; ut <= 4000.0; ut += 10.0)
            {
                Tick(ut);
                HeldLaunch? newest = route.HeldLaunches?.Last();
                bool home = newest.HasValue && !newest.Value.Passed && !newest.Value.Counted;
                if (home)
                    Assert.True(route.LastHoldKind == newest.Value.Hold.Kind && route.LastHoldDetail == newest.Value.Hold.Reason,
                        ut + ": " + route.LastHoldKind + "/" + route.LastHoldDetail);
            }
            Assert.Equal(1000.0, world[B], 6);
        }

        // catches: an interval changed between Activate and the first launch, which a warp then leaves out.
        [Theory]
        [InlineData(10.0)]
        [InlineData(3000.0)]
        public void IntervalChangedBeforeTheFirstLaunch_TheFirstShipStillLeaves(double step)
        {
            world.Place(B, 0.0, 1e6);
            Route route = AddOneStop();
            Assert.True(RouteOrchestrator.TryPause(route, 1000.0));
            Tick(1000.0);
            Assert.True(RouteOrchestrator.TryActivate(route, 6148.0));
            Tick(6148.0);
            Assert.True(RouteCadence.ApplyMultiplier(route, 2, 6250.0));
            TickTo(6250.0 + step, 9250.0, step);
            Assert.Equal(new[] { 7050.0, 7650.0, 8250.0, 8850.0 }, DocksOf());
        }

        // catches: "every Nth window" naming a launch that flies empty, before the first dock or after a change.
        [Theory]
        [InlineData(2, 1000.0)]
        [InlineData(3, 2000.0)]
        public void TheCountdownNamesALaunchThatDelivers(int every, double from)
        {
            world.Place(B, 0.0, 1e6);
            Route route = AddOneStop();
            TickTo(1000.0, from);
            RouteCadence.ApplyMultiplier(route, every, from);
            var named = new List<double>();
            for (double ut = from + 10.0; ut <= 5000.0; ut += 10.0)
            {
                Tick(ut);
                Assert.True(RouteOrchestrator.TryComputeSecondsToNextDispatchWindow(route, ut, out double seconds, out _, out _));
                named.Add(ut + seconds + Dock);
            }
            TickTo(5010.0, 9000.0);
            Assert.Empty(named.Distinct().Except(DocksOf()).Where(d => d <= 9000.0));
        }

        // catches: a ship that is not sent, with "Send once" flying, drawn until the first tick after its launch.
        [Fact]
        public void SendOnce_TheShipNotSentIsNeverDrawn()
        {
            world.Place(B, 0.0, 1e6);
            Route route = AddOneStop();
            route.PauseAfterCurrentCycle = true;
            for (double ut = 1000.0; ut < 1300.0; ut += 1.0)
                Tick(ut);
            Assert.Equal(new[] { 1 }, Hidden(Flight(route), route, 1300.4));
        }

        // catches: runs dropped by a restart of the loop losing the cargo they had loaded.
        [Fact]
        public void StopsFarApart_ARestartBringsWhatTheDroppedRunsHadLoaded()
        {
            world.Place(B, 0.0, 1e6);
            world.Place(C, 1e5, 1e6);
            Route route = AddFarApart(600.0);
            TickTo(1000.0, 1640.0);
            Assert.Equal(2, route.OpenRuns.Count);
            string removal = RouteStore.DescribeAbandonedCycle(route, RouteEventLog.Events);
            Assert.Contains("cycle=cycle-0 ", removal);
            Assert.Contains("cycle=cycle-1 ", removal);
            Assert.True(RouteStore.HasUndeliveredCargoInOpenCycle(route, RouteEventLog.Events));
            RouteOrchestrator.RestartLoopObservation(route, 1645.0);
            TickTo(1650.0, 6000.0);
            Assert.Equal(1e5, world[C] + world[B] + 100.0 * route.OpenRuns.Count, 6);
            Assert.Equal(Rows(RouteEventType.RouteDispatched).Count,
                Rows(RouteEventType.RouteDispatched).Select(e => e.RouteCycleId).Distinct().Count());
        }

        // catches: a save without the list of runs under way losing the one it has.
        [Fact]
        public void ASaveWithoutTheList_FinishesItsRun()
        {
            world.Place(B, 0.0, 1e6);
            world.Place(C, 1e5, 1e6);
            Route route = AddFarApart(600.0);
            TickTo(1000.0, 1340.0);
            route.OpenRuns = null;
            Assert.True(RouteOrchestrator.IsLoopCycleUnderWay(route));
            TickTo(1350.0, 4000.0);
            Assert.Equal(new[] { 1650.0, 1950.0, 2250.0, 2550.0, 2850.0, 3150.0, 3450.0, 3750.0 }, DocksOf());
            AssertRunsAreWhole(600.0);
        }

        // catches: a route field the ships' own build does not see.
        [Fact]
        public void AFurtherShipIsBuiltWithEveryFieldOfTheRoutesMission()
        {
            var mission = new Mission("route-x-backing", "tree", "m") { IsRouteOwned = true };
            var fields = typeof(Mission).GetFields(System.Reflection.BindingFlags.Instance
                    | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
                .Where(f => !f.IsInitOnly && !f.Name.Contains("<")).ToList();
            foreach (var f in fields)
                f.SetValue(mission, Sample(f.FieldType) ?? f.GetValue(mission));
            Mission ship = mission.ForShip(2);
            // FlightTreeId: a further ship has the flight it flies settled in its TreeId (Mission.ForShip).
            var lost = fields.Where(f => !(f.Name is "Id" or "Name" or "WaitsForLaunch" or "HeldLaunchUTs" or "HeldFromUT" or "FlightTreeId"))
                .Where(f => Sample(f.FieldType) != null && !Equals(f.GetValue(ship), f.GetValue(mission))).Select(f => f.Name).ToList();
            Assert.True(lost.Count == 0, "not on the ship's mission: " + string.Join(", ", lost));
        }

        private static object Sample(Type t) =>
            t == typeof(double) ? 12.5 : t == typeof(bool) ? true : t == typeof(int) ? 3 : t == typeof(string) ? "s" : (object)null;
    }
}
