using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A supply route that ran on 1.0.6 when the loop rules of 1.0.7 came (owner ruling 2026-12-23: "A run already under way is
    /// finished as it was started"), through the real save reader, loop builder and route tick; todo
    /// ROUTE-SHIP-JUMPS-AT-THE-UPDATE-PAST-A-MOON.
    /// </summary>
    [Collection("Sequential")]
    public class RouteRules107HandOverTests : IDisposable
    {
        private const string Duna3 = "duna3-landing-stock", PastIke = "kerbin-past-ike-duna-landing";
        // Past Ike to a base on Duna and 1.6e7 s there: a run of 2.2e7 s, with a launch window every 1.96e7 s. So the next ship
        // leaves about 2.7e6 s before the one before it is done.
        private const string LongPastIke = "kerbin-past-ike-duna-base-long";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly LoopWorld world;
        private readonly Env env = new Env();

        public RouteRules107HandOverTests()
        {
            ParsekLog.ResetTestOverrides();
            Reset();
            world = LoopWorld.Stock();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            Arm();
        }

        private void Arm()
        {
            MissionRelaunchSchedule.SearchesAtOnceForTesting = true;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
            RouteOrchestrator.OriginDebitApplierForTesting = (r, ut, e, due) => new RouteOrchestrator.OriginDebitOutcome
                { ActualDebited = new Dictionary<string, double> { { "LiquidFuel", 10.0 } }, OriginVesselPid = 77u };
            RouteOrchestrator.DeliveryRowEmitterForTesting = (r, ut, e, cycleId, stop, bump) =>
                RouteEventLog.Add(new RouteEvent
                    { Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = r.Id, RouteCycleId = cycleId, RouteStopIndex = stop });
        }

        public void Dispose()
        {
            Reset();
            world.Dispose();
            ParsekLog.ResetTestOverrides();
        }

        private static void Reset()
        {
            MissionRelaunchSchedule.SearchesAtOnceForTesting = false;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            RouteOrchestrator.SetClockRate(1.0);
            LoopFlight.ResetProduct();
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
        }

        private sealed class Env : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = ""; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = ""; return true; }
            public bool OriginHasCargo(Route route, out string lacking, out double shortfall) { lacking = ""; shortfall = 0.0; return true; }
            public bool DestinationHasCapacity(Route route, out string full) { full = ""; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        // A route over the flight, with its one dock shortly before the flight ends.
        private Route Over(string name, double waitSeconds = 1.6e7)
        {
            LoopFlight f;
            if (name.Contains("-past-"))
            {
                ForgedFlight forged = name == LongPastIke
                    ? FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.FlyBy("Ike", 20e3),
                        Stop.AtBase("Duna Base", "Duna", waitSeconds: waitSeconds))
                    : ForgedFlights.Make(world, name);
                forged.PutInStore();
                f = LoopFlight.FromStore(world, forged.Name);
            }
            else
                f = LoopFlight.Fixture(world, name);
            return Of(f);
        }

        private static Route Of(LoopFlight f)
        {
            var route = new Route
            {
                Id = "route-107", Name = f.Name, Status = RouteStatus.Active, IsKscOrigin = true,
                Origin = new RouteEndpoint { BodyName = "Kerbin", IsSurface = true },
                BackingMissionTreeId = f.Tree.Id, LoopAnchorUT = 1.0, CadenceMultiplier = 1, DispatchInterval = 1000.0, TransitDuration = 1000.0,
                CostManifest = new Dictionary<string, double> { { "LiquidFuel", 10.0 } },
                SourceRefs = new List<RouteSourceRef> { new RouteSourceRef { RecordingId = f.Tree.Recordings.Keys.First(), TreeId = f.Tree.Id } },
            };
            GhostPlaybackLogic.LoopUnit u = RouteOrchestrator.ResolveLoopUnit(route, 1.0).Value;
            route.DispatchInterval = route.TransitDuration = u.SpanEndUT - u.SpanStartUT;
            route.RecordedDockUT = u.SpanEndUT - 50.0;
            route.Stops = new List<RouteStop>
            {
                new RouteStop
                {
                    RecordedDockUT = -1.0, Endpoint = new RouteEndpoint { VesselPersistentId = 42u, IsSurface = true, BodyName = "Duna" },
                    DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 5.0 } },
                },
            };
            return route;
        }

        // The route's launches as 1.0.6 has them: the rules of 1.0.7 begin long after any time looked at.
        private GhostPlaybackLogic.LoopUnit Of106(Route route)
        {
            Mission mission = RouteBackingMission.BuildMission(route, 1.0);
            mission.LoopRules107FromUT = 1e10;
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, RecordingStore.CommittedTrees, RecordingStore.CommittedRecordings,
                30.0, world.Bodies, ParsekSettings.LandingBodyAlignmentMode, false, out GhostPlaybackLogic.LoopUnit unit));
            LoopFlight.ForgetBuilds();
            return unit.EarlierRun.Unit;
        }

        // Saved by 1.0.6 at that time, every dock passed by then counted, and loaded by this build.
        private static Route SaveAt106AndLoad(Route route, in GhostPlaybackLogic.LoopUnit old, double ut)
        {
            route.LastObservedLoopCycleIndex = RouteLoopClock.DockCycleIndexAt(old, route.RecordedDockUT, ut);
            route.RunsTodaysTiming = true;
            route.BackingCadenceSeconds = old.CadenceSeconds;
            route.BackingPhaseAnchorUT = old.PhaseAnchorUT;
            route.ReaimWindowBasisEngaged = RouteLoopClock.DeriveWindowBasis(old) == RouteWindowBasis.ReaimWindows;
            RouteStore.AddRoute(route);
            var node = new ConfigNode("PARSEK");
            RouteStore.SaveRoutesTo(node);
            RouteStore.LoadRoutesFrom(node);
            RouteLoadReconcile.CountTodaysTimingFrom(RouteStore.CommittedRoutes, ut);
            return RouteStore.CommittedRoutes.Single();
        }

        private static List<double> Delivered() => RouteEventLog.Events
            .Where(e => e.Type == RouteEventType.RouteCargoDelivered).Select(e => e.HistoryUT).ToList();

        // catches: the ship under way moved to the new path at the update, paid twice or not at all, and a route that never
        // takes the new path.
        [Theory]
        [InlineData(Duna3)]
        [InlineData(PastIke)]
        public void TheRunUnderWay_EndsOnItsOwnPath_IsPaidOnce_ThenTheRouteTurns(string name)
        {
            Route route = Over(name);
            GhostPlaybackLogic.LoopUnit old = Of106(route);
            Assert.False(old.ReaimPlan.Value.LandingTurnEligible);
            double launchUT = GhostPlaybackLogic.NextLoopLaunchUT(old, old.SpanEndUT);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(old, launchUT + 1.0, out _, out double endUT));
            double loadUT = launchUT + 0.6 * (endUT - launchUT);
            route = SaveAt106AndLoad(route, old, loadUT);

            GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value;
            Assert.False(unit.At(loadUT).ReaimPlan.Value.LandingTurnEligible, "the ship under way is on another path");
            Assert.Equal(launchUT, GhostPlaybackLogic.LastLoopLaunchUT(unit.At(loadUT), loadUT), 1);
            Assert.Equal(endUT, unit.EarlierRun.UntilUT, 1);
            Assert.True(unit.At(endUT + 1.0).ReaimPlan.Value.LandingTurnEligible);

            RouteOrchestrator.SetClockRate(1000.0);
            for (int i = 0; i <= 60; i++)
                RouteOrchestrator.Tick(loadUT + i / 60.0 * (endUT + 100.0 - loadUT), env);
            Assert.Equal(1, Delivered().Count);
            unit = RouteOrchestrator.ResolveLoopUnit(route, endUT + 100.0).Value;
            Assert.Null(unit.EarlierRun);
            Assert.True(unit.ReaimPlan.Value.LandingTurnEligible);
            double nextUT = GhostPlaybackLogic.NextLoopLaunchUT(unit, endUT);
            Assert.True(nextUT >= endUT, nextUT.ToString("F0", IC));
        }

        private static double LaunchUT(GhostPlaybackLogic.FlightShips ships, long launch, out GhostPlaybackLogic.LoopUnit unit)
        {
            Assert.True(ships.TryGetShip(launch, out int ship, out long cycle), "no ship flies launch " + launch);
            unit = ships[ship];
            return unit.Launches.LaunchUT(cycle);
        }

        // catches: the ships under way on the new path at the update; a dock of either lost or paid twice; a window with two ships or
        // none; ships that never take the new path; another count of the launches after a load, and so docks paid again.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TwoShipsUnderWay_EndTheirRunsAsTheyLeft_AndEveryLaterOneTurns(bool reloads)
        {
            GhostPlaybackLogic.FlightShips before = null, after = null;
            double updateUT = 0.0;
            // The docks of four flights' time, by a route saved by 1.0.6 and loaded with two ships under way, or by one left alone.
            List<double> Docks(bool update)
            {
                Reset();
                Arm();
                Route route = Over(LongPastIke);
                RouteStore.AddRoute(route);
                RouteOrchestrator.SetClockRate(1000.0);
                double firstUT = GhostPlaybackLogic.NextLoopLaunchUT(RouteOrchestrator.ResolveLoopUnit(route, 1.0).Value, 1.0), clock = firstUT - 1e6;
                int ticks = 0;
                void Fly(double toUT)
                {
                    for (; clock < toUT; clock += 5e5)
                    {
                        RouteOrchestrator.Tick(clock, env);
                        if (reloads && after != null && ++ticks % 40 == 0)
                            route = Load(Saved(), clock);
                    }
                }
                Fly(firstUT + 2e6);
                GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, clock).Value;
                Assert.Equal(2, unit.Ships.Count);
                double secondUT = unit.Ships.NextLaunchUT(clock);
                Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(unit.Ships[0], clock, out _, out double firstEndUT));
                Assert.True(secondUT + 2e6 < firstEndUT, string.Format(IC,
                    "the two ships are never under way together: {0:F0}..{1:F0}, next {2:F0}", firstUT, firstEndUT, secondUT));
                Fly(secondUT + 1e6);
                for (int ship = 0; ship < 2; ship++)
                    Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(unit.Ships[ship], clock, out _, out _), "ship " + ship + " is not under way");
                before = before ?? RouteOrchestrator.ResolveLoopUnit(route, clock).Value.Ships;
                if (update)
                {
                    Assert.True(double.IsNaN(route.LoopRules107FromUT) && !double.IsNaN(route.ShipsFromUT), "no save of 1.0.6 with several ships");
                    updateUT = clock;
                    route = Load(Saved(), clock);
                    Assert.Equal(clock, route.LoopRules107FromUT);
                    after = RouteOrchestrator.ResolveLoopUnit(route, clock).Value.Ships;
                }
                Fly(firstUT + 4.0 * (firstEndUT - firstUT));
                Assert.Equal(update ? updateUT : double.NaN, route.LoopRules107FromUT);
                return Delivered();
            }

            List<double> alone = Docks(false), updated = Docks(true);
            Assert.Equal(2, after.Count);
            Assert.Equal(4, after.Clocks);
            double window = LaunchUT(before, 1, out _) - LaunchUT(before, 0, out _);
            for (long launch = 0; launch < 8; launch++)
            {
                double was = LaunchUT(before, launch, out _), now = LaunchUT(after, launch, out GhostPlaybackLogic.LoopUnit flies);
                bool left = was <= updateUT;
                Assert.Equal(!left, flies.ReaimPlan.Value.LandingTurnEligible);
                Assert.True(left ? was == now : Math.Abs(now - was) < 0.2 * window, string.Format(IC, "launch {0}: {1:F0} was {2:F0}", launch, now, was));
                // What the scenes draw: the ship in the air is the one that left, on its own path.
                GhostPlaybackLogic.LoopUnit drawn = after[(int)(launch % 2)].At(now + 1.0);
                Assert.Equal(now, GhostPlaybackLogic.LastLoopLaunchUT(drawn, now + 1.0), 1);
                Assert.Equal(!left, drawn.ReaimPlan.Value.LandingTurnEligible);
            }
            string Text(List<double> docks) => string.Join(" ", docks.Select(d => d.ToString("F0", IC)));
            Assert.True(alone.Count >= 4, Text(alone));
            Assert.True(alone.Count == updated.Count, Text(alone) + " | " + Text(updated));
            Assert.Equal(alone.Take(2), updated.Take(2));
            for (int i = 2; i < alone.Count; i++)
                Assert.InRange(updated[i] - alone[i], -0.3 * window, 0.3 * window);
        }

        // A wait of 400 laps round Kerbin that begins with an orbit the ship left again at once: a lap counted there is a
        // millisecond longer than those it flew.
        private Route AfterALongWait(params Stop[] then)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, new[] { Stop.Orbit("Kerbin", 100e3, 400) }.Concat(then).ToArray());
            f.Name = "waits long";
            RetouchedFlights.LeaveTheFirstOrbitAtOnce(f);
            f.PutInStore();
            return Of(LoopFlight.FromStore(world, f.Name));
        }

        // catches: a ship that jumps by the third of a second its laps were counted too long; a route that counts them so for good.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ARouteThatWaitedLong_EndsItsRunAsItLeft_ThenCountsItsLapsAsFlown(bool andHome)
        {
            Route route = andHome ? AfterALongWait(Stop.Orbit("Duna", 80e3, 3), Stop.Orbit("Kerbin", 100e3, 2)) : AfterALongWait(Stop.Orbit("Duna", 80e3, 2));
            GhostPlaybackLogic.LoopUnit old = RouteOrchestrator.ResolveLoopUnit(route, 1.0).Value;
            double lasts = old.SpanEndUT - old.SpanStartUT, launchUT = GhostPlaybackLogic.NextLoopLaunchUT(old, 3.0 * lasts), loadUT = launchUT + 0.02 * lasts;
            route = SaveAt106AndLoad(route, old, loadUT);
            GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value;
            Assert.Equal(launchUT, GhostPlaybackLogic.LastLoopLaunchUT(unit.At(loadUT), loadUT), 6);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(unit.At(loadUT), loadUT, out _, out double endUT));
            RouteOrchestrator.SetClockRate(1000.0);
            RouteOrchestrator.Tick(loadUT, env);
            RouteOrchestrator.Tick(endUT + 1.0, env);
            Assert.Equal(1, Delivered().Count);
            unit = RouteOrchestrator.ResolveLoopUnit(route, endUT + 1.0).Value;
            double nextUT = GhostPlaybackLogic.NextLoopLaunchUT(unit, endUT), wasUT = GhostPlaybackLogic.NextLoopLaunchUT(old, endUT - 10.0);
            Assert.True(Math.Abs(nextUT - wasUT) > 0.05 && Math.Abs(nextUT - wasUT) < 2.0, string.Format(IC, "{0:F3} was {1:F3}", nextUT, wasUT));
        }

        // catches: a ship on its way to Jool that is gone or somewhere else after the update; a window with no ship, or with two;
        // later ones that keep the old laps; a dock lost or paid twice.
        [Theory]
        [InlineData(0.002)]
        [InlineData(0.5)]
        [InlineData(0.998)]
        public void FourShipsUnderWay_EndTheirRunsAsTheyLeft_AndTheNextOnesCountTheirLapsAsFlown(double into)
        {
            Route route = AfterALongWait(Stop.Orbit("Jool", 2000e3, 2));
            route.ShipsFromUT = route.LoopAnchorUT;
            route.CachedLoopUnit = null;
            GhostPlaybackLogic.LoopUnit oldFlight = RouteOrchestrator.ResolveLoopUnit(route, 1.0).Value;
            GhostPlaybackLogic.FlightShips old = oldFlight.Ships;
            Assert.Equal(4, old.Count);
            double window = LaunchUT(old, 1, out _) - LaunchUT(old, 0, out _), loadUT = LaunchUT(old, 7, out _) + into * window;
            route = SaveAt106AndLoad(route, oldFlight, loadUT);
            GhostPlaybackLogic.LoopUnit flight = RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value;
            GhostPlaybackLogic.FlightShips now = flight.Ships;
            Assert.Equal(oldFlight.PhaseAnchorUT, flight.PhaseAnchorUT, 3);
            // The ship of a window where either timing has it off already is as the player saw it announced.
            for (long launch = 0; launch < 20; launch++)
            {
                double was = LaunchUT(old, launch, out _), isNow = LaunchUT(now, launch, out _), off = Math.Abs(isNow - was);
                Assert.True(was <= loadUT ? off == 0.0 : off > 0.05 && off < 2.0, string.Format(IC, "launch {0}: {1:F3} was {2:F3}", launch, isNow, was));
            }
            List<double> UnderWay(GhostPlaybackLogic.FlightShips ships, double ut) => Enumerable.Range(0, ships.Count)
                .Where(s => GhostPlaybackLogic.TryGetRunUnderWay(ships[s].At(ut), ut, out _, out _))
                .Select(s => GhostPlaybackLogic.LastLoopLaunchUT(ships[s].At(ut), ut)).OrderBy(l => l).ToList();
            Assert.True(UnderWay(now, loadUT).Count >= 3, "too few ships");
            for (double ut = loadUT; ut < loadUT + 6.0 * window; ut += window / 7.0)
            {
                List<double> was = UnderWay(old, ut), are = UnderWay(now, ut);
                Assert.True(was.Count == are.Count && was.Zip(are, (x, y) => Math.Abs(x - y)).All(d => d < 2.0), string.Format(IC, "at {0:F0} [{1}] are [{2}]", ut,
                    string.Join(", ", was.Select(x => x.ToString("F1", IC))), string.Join(", ", are.Select(x => x.ToString("F1", IC)))));
            }
            RouteOrchestrator.SetClockRate(1000.0);
            long docked = RouteLoopClock.DockCycleIndexAt(oldFlight, route.RecordedDockUT, loadUT);
            double untilUT = loadUT + 5.5 * window;
            for (double ut = loadUT; ut < untilUT; ut += window / 7.0)
            {
                RouteOrchestrator.Tick(ut, env);
                RouteOrchestrator.Tick(ut, env);
            }
            RouteOrchestrator.Tick(untilUT, env);
            Assert.Equal(RouteLoopClock.DockCycleIndexAt(oldFlight, route.RecordedDockUT, untilUT) - docked, Delivered().Count);
            Assert.Equal(Delivered().Count, Delivered().Distinct().Count());
        }

        // catches: later and later launches after the update of a run so long that a ship leaves every second window only: 21 windows
        // for 11 ships, whose last one leaves one window before the first ship's next turn.
        [Fact]
        public void ElevenShipsOneEverySecondWindow_GoOnAtTheWindowsTheyHad()
        {
            Route route = Over(LongPastIke, 3.97e8);
            route.ShipsFromUT = route.LoopAnchorUT;
            route.CachedLoopUnit = null;
            GhostPlaybackLogic.LoopUnit oldFlight = RouteOrchestrator.ResolveLoopUnit(route, 1.0).Value;
            GhostPlaybackLogic.FlightShips old = oldFlight.Ships;
            Assert.Equal(11, old.Count);
            Assert.Equal(11, MissionLoopUnitBuilder.PlannedShips(old[0], out int windows, out int stride));
            Assert.Equal(21, windows);
            Assert.Equal(2, stride);
            double loadUT = LaunchUT(old, 13, out _) + 1e6;
            route = SaveAt106AndLoad(route, oldFlight, loadUT);
            GhostPlaybackLogic.FlightShips now = RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value.Ships;
            double window = oldFlight.ReaimSchedule.Value.SynodicPeriodSeconds;
            for (long launch = 3; launch < 36; launch++)
            {
                double was = LaunchUT(old, launch, out _), isNow = LaunchUT(now, launch, out GhostPlaybackLogic.LoopUnit flies);
                Assert.Equal(launch > 13, flies.ReaimPlan.Value.LandingTurnEligible);
                Assert.True(launch > 13 ? Math.Abs(isNow - was) < 0.2 * window : isNow == was, string.Format(IC, "launch {0}: {1:F3} was {2:F3}", launch, isNow, was));
            }
        }

        // A loop over this flight has one ship at a time since 1.0.7 (LoopRules.ShipsThatPartTests); a supply route is one ship's and never timed with those that part.
        // catches: the rule for loops taken for a route too, whose second ship and whose count of launches would be gone at the update.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ARouteToABaseAndBackThatLetsAProbeGo_LaunchesAsBefore(bool onTheWayOut)
        {
            ForgedFlight f = ForgedFlights.Make(world, "kerbin-duna-base-and-back");
            f.PutInStore();
            OrbitSegment[] coasts = f.Committed.SelectMany(r => r.OrbitSegments).Where(s => s.bodyName == "Sun").OrderBy(s => s.startUT).ToArray();
            OrbitSegment coast = onTheWayOut ? coasts.First() : coasts.Last();
            ProbeLetGo.Add(world, f, 0.5 * (coast.startUT + coast.endUT), 0.0, ProbeLetGo.Faster(100.0), 2e6);
            Route route = Of(LoopFlight.FromStore(world, "parts"));
            route.ShipsFromUT = route.LoopAnchorUT;
            route.CachedLoopUnit = null;
            GhostPlaybackLogic.LoopUnit oldFlight = RouteOrchestrator.ResolveLoopUnit(route, 1.0).Value;
            GhostPlaybackLogic.FlightShips old = oldFlight.Ships;
            Assert.Equal(2, old.Count);
            double loadUT = LaunchUT(old, 5, out _) + 1e6;
            route = SaveAt106AndLoad(route, oldFlight, loadUT);

            GhostPlaybackLogic.LoopUnit flight = RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value;
            Assert.True(flight.Ships?.Count == 2, "ships: " + (flight.Ships?.Count ?? 1));
            for (long launch = 0; launch < 12; launch++)
                Assert.Equal(LaunchUT(old, launch, out _), LaunchUT(flight.Ships, launch, out _));
            GhostPlaybackLogic.LoopUnitSet drawn = MissionLoopUnitBuilder.Build(new[] { RouteBackingMission.BuildMission(route, loadUT) }, RecordingStore.CommittedTrees,
                RecordingStore.CommittedRecordings, 30.0, world.Bodies, ParsekSettings.LandingBodyAlignmentMode).LiveAt(loadUT);
            Assert.Equal(new[] { LaunchUT(old, 4, out _), LaunchUT(old, 5, out _) },
                drawn.UnitsByOwner.Values.Select(u => GhostPlaybackLogic.LastLoopLaunchUT(u, loadUT)).Distinct().OrderBy(ut => ut));
            // Every recording of the flight, on each of its two ships.
            Assert.Equal(2 * (f.Tree.Recordings.Count), drawn.OwnerByIndex.Count);
        }

        // catches: a time jump over the update's last old run, an F9, a pause or a restart that loses a dock of a route with several
        // ships, pays one twice, or puts a ship on the other path.
        [Theory]
        [InlineData("jump")]
        [InlineData("back")]
        [InlineData("pause")]
        [InlineData("restart")]
        public void FourShips_KeepTheirCount_WhateverThePlayerDoes(string what)
        {
            Route route = AfterALongWait(Stop.Orbit("Jool", 2000e3, 2));
            route.ShipsFromUT = route.LoopAnchorUT;
            route.CachedLoopUnit = null;
            GhostPlaybackLogic.LoopUnit oldFlight = RouteOrchestrator.ResolveLoopUnit(route, 1.0).Value;
            double window = LaunchUT(oldFlight.Ships, 1, out _) - LaunchUT(oldFlight.Ships, 0, out _), loadUT = LaunchUT(oldFlight.Ships, 7, out _) + 0.5 * window;
            route = SaveAt106AndLoad(route, oldFlight, loadUT);
            RouteOrchestrator.SetClockRate(1000.0);
            long At(double ut) => RouteLoopClock.DockCycleIndexAt(RouteOrchestrator.ResolveLoopUnit(route, ut).Value, route.RecordedDockUT, ut);
            long before = At(loadUT);
            void Fly(double from, double until)
            {
                for (double ut = from; ut < until; ut += window / 7.0)
                    RouteOrchestrator.Tick(ut, env);
                RouteOrchestrator.Tick(until, env);
            }
            Fly(loadUT, loadUT + 1.2 * window);
            double endUT = loadUT + 9.0 * window;
            switch (what)
            {
                case "jump":
                    for (int i = 0; i < 20; i++)
                        RouteOrchestrator.Tick(endUT, env);
                    break;
                case "back":
                    ConfigNode save = Saved();
                    Fly(loadUT + 1.2 * window, loadUT + 4.0 * window);
                    route = Load(save, loadUT + 1.2 * window);
                    RouteEventLog.ResetForTesting();
                    before = At(loadUT + 1.2 * window);
                    Fly(loadUT + 1.2 * window, endUT);
                    break;
                case "pause":
                    Assert.True(RouteOrchestrator.TryPause(route, loadUT + 1.2 * window));
                    Fly(loadUT + 1.2 * window, loadUT + 3.0 * window);
                    int whilePaused = Delivered().Count;
                    Assert.True(RouteOrchestrator.TryActivate(route, loadUT + 3.0 * window));
                    RouteEventLog.ResetForTesting();
                    before = At(loadUT + 3.0 * window);
                    Assert.True(whilePaused <= 2, whilePaused.ToString(IC));
                    Fly(loadUT + 3.0 * window, endUT);
                    break;
                default:
                    RouteEventLog.ResetForTesting();
                    RouteOrchestrator.RestartLoopObservation(route, loadUT + 1.2 * window);
                    before = -1;
                    Fly(loadUT + 1.2 * window, endUT);
                    break;
            }
            Assert.Equal(At(endUT) - before, Delivered().Count);
            Assert.True(Delivered().Count >= 2);
            GhostPlaybackLogic.FlightShips ships = RouteOrchestrator.ResolveLoopUnit(route, endUT).Value.Ships;
            Assert.Equal(4, ships.Count);
            Assert.Equal(what == "restart" || what == "pause", double.IsNaN(ships.PhaseAnchorBeforeUT)); // started again: no older run is left
        }

        // catches: the big burn round the Sun left out for good on a route from before the update; one that has it under way.
        [Fact]
        public void ARoutePastEve_MakesTheBigBurnRoundTheSun_FromItsNextLaunchOn()
        {
            ForgedFlights.Make(world, "kerbin-past-eve-burn-moho").PutInStore();
            LoopFlight l = LoopFlight.FromStore(world, "kerbin-past-eve-burn-moho");
            Route route = Of(l);
            LoopFlight Built(double ut)
            {
                LoopFlight.ForgetBuilds();
                l.NowUT = ut;
                l.Mission = RouteBackingMission.BuildMission(route, ut);
                l.Build();
                Assert.True(l.Refusal == null, l.Refusal);
                return l;
            }
            LaunchTable.Launch old = LaunchTable.First(Built(1.0).Unit, 1)[0];
            double loadUT = old.UT + 0.4 * (l.Unit.SpanEndUT - l.Unit.SpanStartUT);
            route = SaveAt106AndLoad(route, l.Unit, loadUT);
            LoopCheckReport report = LoopCheck.Run(Built(loadUT), 3);
            Assert.Equal(old.UT, report.Launches.Single(x => x.Launch == 1).LaunchUT, 3);
            string Told(int launch) => string.Join("; ", report.Of("A2").Where(x => x.Launch == launch && x.Verdict == CheckVerdict.Fault).Select(x => x.What));
            Assert.Contains("is not made", Told(1));
            Assert.Equal("", Told(2) + Told(3));
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(l.Unit, loadUT, out _, out double endUT));
            Assert.True(report.Launches.Single(x => x.Launch == 2).LaunchUT >= endUT);
        }

        // Under way on the launch after the first, at that part of it, on 1.0.6.
        private Route UnderWay(string name, double part, out GhostPlaybackLogic.LoopUnit old, out double launchUT, out double endUT, out double loadUT)
        {
            Route route = Over(name);
            old = Of106(route);
            launchUT = GhostPlaybackLogic.NextLoopLaunchUT(old, old.SpanEndUT);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(old, launchUT + 1.0, out _, out endUT));
            loadUT = launchUT + part * (endUT - launchUT);
            return SaveAt106AndLoad(route, old, loadUT);
        }

        private static ConfigNode Saved()
        {
            var node = new ConfigNode("PARSEK");
            RouteStore.SaveRoutesTo(node);
            return node;
        }

        private static Route Load(ConfigNode node, double ut)
        {
            RouteStore.ResetForTesting();
            RouteStore.LoadRoutesFrom(node);
            RouteLoadReconcile.CountTodaysTimingFrom(RouteStore.CommittedRoutes, ut);
            LoopFlight.ForgetBuilds();
            return RouteStore.CommittedRoutes.Single();
        }

        // catches: a dock paid twice or lost when the time jumps over the end of the old run, or when the game is saved and
        // loaded on the way; a loaded route that takes a later date and finishes a run on the old path again.
        [Theory]
        [InlineData(Duna3, false)]
        [InlineData(Duna3, true)]
        [InlineData(PastIke, false)]
        [InlineData(PastIke, true)]
        public void EveryDockIsPaidOnce_OverAJumpOrReloads(string name, bool reloads)
        {
            Route route = UnderWay(name, 0.6, out _, out _, out double endUT, out double loadUT);
            Assert.Equal(loadUT, route.LoopRules107FromUT);
            RouteOrchestrator.SetClockRate(1000.0);
            RouteOrchestrator.Tick(loadUT, env);
            if (reloads)
            {
                double midUT = 0.5 * (loadUT + endUT);
                RouteOrchestrator.Tick(midUT, env);
                route = Load(Saved(), midUT);
                Assert.Equal(loadUT, route.LoopRules107FromUT);
                Assert.Equal(endUT, RouteOrchestrator.ResolveLoopUnit(route, midUT).Value.EarlierRun.UntilUT, 1);
                RouteOrchestrator.Tick(endUT + 100.0, env);
                Assert.Equal(1, Delivered().Count);
                route = Load(Saved(), endUT + 100.0);
                Assert.Null(RouteOrchestrator.ResolveLoopUnit(route, endUT + 100.0).Value.EarlierRun);
            }
            GhostPlaybackLogic.LoopUnit turned = RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value;
            double nextUT = GhostPlaybackLogic.NextLoopLaunchUT(turned, endUT);
            // The ship may wait at Duna's edge, so the run is longer than the recorded one.
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(turned, nextUT + 1.0, out _, out double landedUT));
            double docksUT = landedUT + 1.0;
            for (int i = 0; i < 20; i++)
                RouteOrchestrator.Tick(docksUT, env);
            Assert.Equal(2, Delivered().Count);
            Assert.Equal(route.LoopAnchorUT, route.LoopRules107FromUT);
        }

        // catches: a load that goes back to a save of 1.0.6 and leaves the date ahead of the clock, or behind on the kept route.
        [Fact]
        public void BackInASaveFromBeforeTheUpdate_TheRunIsFinishedAgain()
        {
            Route route = UnderWay(Duna3, 0.6, out _, out double launchUT, out double endUT, out double loadUT);
            Route saved = RouteCodecCopy(route);
            saved.LoopRules107FromUT = double.NaN;
            RouteOrchestrator.SetClockRate(1000.0);
            RouteOrchestrator.Tick(loadUT, env);
            RouteOrchestrator.Tick(endUT + 100.0, env);
            Assert.True(route.LoopRules107FromUT >= endUT);

            RouteRewindClassifier.ResetCycleStateForRewind(route, loadUT);
            RouteLoadReconcile.RestoreLoopPositionFromSave(new[] { route }, new[] { saved }, loadUT, loadUT, out _, out _);
            Assert.Equal(loadUT, route.LoopRules107FromUT);
            GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, loadUT).Value;
            Assert.Equal(endUT, unit.EarlierRun.UntilUT, 1);
            Assert.False(unit.At(loadUT).ReaimPlan.Value.LandingTurnEligible);
        }

        private static Route RouteCodecCopy(Route route)
        {
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            return RouteCodec.DeserializeFrom(node);
        }

        // catches: a route made or started again on this build that first flies a run by the rules of 1.0.6.
        [Fact]
        public void ARouteStartedOnThisBuild_TurnsFromItsFirstLaunch_AlsoAfterALoad()
        {
            Route route = Over(Duna3);
            RouteStore.AddRoute(route);
            double startUT = 1e7;
            RouteOrchestrator.RestartLoopObservation(route, startUT);
            for (int i = 0; i < 2; i++)
            {
                GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, startUT + 1.0).Value;
                Assert.Null(unit.EarlierRun);
                Assert.True(unit.ReaimPlan.Value.LandingTurnEligible);
                Assert.Equal(startUT, route.LoopRules107FromUT);
                route = Load(Saved(), startUT + 5e7);
            }
        }

        // catches: the date of a save without one, ahead of the clock, or before the route's start.
        [Theory]
        [InlineData(100.0, double.NaN, 500.0, 500.0)]
        [InlineData(100.0, 300.0, 500.0, 300.0)]
        [InlineData(100.0, 100.0, 500.0, 100.0)]
        [InlineData(100.0, 900.0, 500.0, 500.0)]
        [InlineData(900.0, 900.0, 500.0, 900.0)]
        [InlineData(900.0, double.NaN, 500.0, 900.0)]
        [InlineData(400.0, 300.0, 500.0, 500.0)]
        public void TheDate_IsTheSaves_OrTheLoadedClock(double anchorUT, double savedUT, double clockUT, double expected)
            => Assert.Equal(expected, RouteLoadReconcile.RulesOf107From(
                new Route { LoopAnchorUT = anchorUT, LoopRules107FromUT = savedUT }, clockUT));

        // catches: several ships under way read as a reason to give a route no date.
        [Theory]
        [InlineData(double.NaN, 500.0)]
        [InlineData(300.0, 300.0)]
        public void WithSeveralShips_TheDateIsTheSame(double savedUT, double expected)
            => Assert.Equal(expected, RouteLoadReconcile.RulesOf107From(
                new Route { LoopAnchorUT = 100.0, LoopRules107FromUT = savedUT, ShipsFromUT = 200.0 }, 500.0));

        // catches: a changed interval that puts the ship under way of a route without a date on another path.
        [Theory]
        [InlineData(double.NaN, double.NaN)]
        [InlineData(100.0, 300.0)]
        [InlineData(200.0, 300.0)]
        [InlineData(400.0, 400.0)]
        public void AMovedAnchor_TakesTheDateAlong_ExceptOneAheadOfIt_AndGivesNone(double fromUT, double expected)
        {
            var route = new Route { LoopAnchorUT = 100.0, LoopRules107FromUT = fromUT };
            route.MoveLoopAnchor(300.0);
            Assert.Equal(300.0, route.LoopAnchorUT);
            Assert.Equal(expected, route.LoopRules107FromUT);
        }

        // catches: a flight past several planets whose old launches meet Ike at the update, or whose new ones do not; launches
        // counted anew, so that a dock is paid twice or not at all.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFlightPastIkeAndAnotherPlanet_KeepsTheLaunchesItHad_AndMeetsIkeAfterThem(bool lands)
        {
            Stop pad = Stop.Ground("Kerbin", -0.0972, -74.5577), ike = Stop.FlyBy("Ike", 20e3);
            ForgedFlight f = lands ? FlightForge.Forge(world, 1e5, false, pad, ike, Stop.Ground("Duna"), Stop.Ground("Kerbin"))
                : FlightForge.Forge(world, 1e5, false, pad, ike, Stop.Orbit("Dres", 50e3));
            f.Name = "past-ike";
            f.PutInStore();
            LoopFlight l = LoopFlight.FromStore(world, f.Name);
            Route route = Of(l);
            LoopFlight Built(double ut)
            {
                LoopFlight.ForgetBuilds();
                l.NowUT = ut;
                l.Mission = RouteBackingMission.BuildMission(route, ut);
                l.Build();
                Assert.True(l.Refusal == null, l.Refusal);
                return l;
            }
            // As a route of 1.0.6. A date far ahead would have every launch before it searched for.
            route.LoopRules107FromUT = double.NaN;
            List<LaunchTable.Launch> old = LaunchTable.First(Built(1.0).Unit, 2);
            double loadUT = old[1].UT + 0.1 * (l.Unit.SpanEndUT - l.Unit.SpanStartUT);
            route.LastObservedLoopCycleIndex = RouteLoopClock.DockCycleIndexAt(l.Unit, route.RecordedDockUT, loadUT);
            route.RunsTodaysTiming = true;
            RouteStore.AddRoute(route);
            route = Load(Saved(), loadUT);
            Assert.Equal(loadUT, route.LoopRules107FromUT);

            AuditResult audit = RuleAudit.Run(Built(loadUT), 4);
            Assert.Equal(old.Select(x => x.UT), audit.Launches.Take(2).Select(x => x.LaunchUT));
            double Edge(AuditLaunch launch) => audit.Of(LoopEventKind.Edge).Where(r => r.Launch == launch.Cycle).Max(r => r.SphereFraction);
            Assert.True(Edge(audit.Launches[1]) > 0.01, audit.Table());
            Assert.True(audit.Launches.Skip(2).All(x => Edge(x) < 0.001), audit.Table());

            RouteOrchestrator.SetClockRate(1000.0);
            // A launch that waits for its next window at Duna takes longer than the recorded flight.
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(l.Unit, audit.Launches[2].LaunchUT + 1.0, out _, out double homeUT));
            for (int i = 0; i <= 40; i++)
                RouteOrchestrator.Tick(loadUT + i / 40.0 * (homeUT + 1.0 - loadUT), env);
            Assert.Equal(2, Delivered().Count);
            Assert.Equal(loadUT, route.LoopRules107FromUT);
        }
    }
}
