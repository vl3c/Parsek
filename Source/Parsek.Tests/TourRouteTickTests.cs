using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Parsek.Tests.LoopRules;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// A supply route from a station round the Mun to one round Minmus (<c>MoonTour.StationClock</c>) through the real
    /// route tick: its cargo moves at the docks of the flights that are drawn, and only while the station is there.
    /// </summary>
    [Collection("Sequential")]
    public class TourRouteTickTests : IDisposable
    {
        private const uint MunStation = 2710512000u, MinmusStation = 2710513000u;
        private const double TickSeconds = 997.0;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();
        private readonly LoopWorld world;
        private readonly RouteLaneCargo cargo = new RouteLaneCargo { Resource = "LiquidFuel" };
        private readonly LoopFlight flight;
        private readonly double[] launches, docks;

        private static Route Only => RouteStore.CommittedRoutes.Single();

        public TourRouteTickTests(ITestOutputHelper output)
        {
            this.output = output;
            RouteWarpLaneFixtureTests.ResetAll();
            LoopFlight.ResetProduct();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            world = LoopWorld.Stock();
            flight = ForgedFlights.Play(world, "mun-station-minmus-station", true);
            Assert.True(flight.Refusal == null, flight.Refusal);
            AuditResult audit = RuleAudit.Run(flight, 4);
            launches = audit.Launches.Select(l => l.LaunchUT).ToArray();
            AuditRow[] rows = audit.Of(LoopEventKind.Dock).ToArray();
            Assert.Equal(4, rows.Length);
            Assert.All(rows, r => Assert.Equal(MinmusStation, r.Event.StationPid));
            Assert.All(rows, r => Assert.InRange(r.MissMeters, 0.0, 1.0));
            docks = rows.Select(r => r.LiveUT).ToArray();
            output.WriteLine(audit.Table());

            // The player switches the route on: the audit's own route had no tick yet.
            Only.Status = RouteStatus.Paused;
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            cargo.Stage(MunStation, 660.0, 720.0);
            cargo.Stage(MinmusStation, 660.0, 720.0);
            cargo.Install();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            Assert.True(RouteOrchestrator.TryActivate(Only, flight.NowUT));
        }

        public void Dispose()
        {
            world.Dispose();
            RouteWarpLaneFixtureTests.ResetAll();
            LoopFlight.ResetProduct();
        }

        private void Pass(double fromUT, double toUT) => RouteWarpLaneFixtureTests.TickTo(fromUT, toUT, TickSeconds, 1000.0, cargo);

        private double[] Delivered() => RouteEventLog.Events
            .Where(e => e.Type == RouteEventType.RouteCargoDelivered).Select(e => e.HistoryUT).ToArray();

        private void Holds(int runs)
        {
            Assert.Equal(runs, Only.CompletedCycles);
            Assert.Equal(0, Only.SkippedCycles);
            Assert.Equal(660.0 - 10.0 * runs, cargo.Amount[MunStation], 6);
            Assert.Equal(660.0 + 10.0 * runs, cargo.Amount[MinmusStation], 6);
            double[] at = Delivered();
            Assert.True(at.Length == runs && at.Zip(docks, (a, b) => Math.Abs(a - b)).All(d => d < 1.0),
                "delivered " + string.Join(" ", at.Select(u => u.ToString("F2", IC))) + ", docks " + string.Join(" ", docks.Select(u => u.ToString("F2", IC))));
        }

        private void SaveAndLoad(double ut)
        {
            var saved = new ConfigNode("PARSEK");
            RouteStore.SaveRoutesTo(saved);
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            LoopFlight.ForgetBuilds();
            world.TellStationsAnewAt(ut);
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            RouteStore.LoadRoutesFrom(saved);
        }

        // catches: a run paid at another instant than the dock the player sees, before it, or twice.
        [Fact]
        public void TheFirstTwoRuns_DeliverAtTheComputedDocks()
        {
            Pass(flight.NowUT, docks[0] - 5.0);
            Holds(0);
            Pass(docks[0] - 4.0, docks[0] + 5.0);
            Holds(1);
            Pass(docks[0] + 6.0, docks[1] - 5.0);
            Holds(1);
            Pass(docks[1] - 4.0, docks[1] + 5.0);
            Holds(2);
        }

        // catches: a route between two moons that pays into a station which is no longer where the ship comes to, and one
        // that holds for good when the station is back.
        [Fact]
        public void AStationMovedToAnotherOrbit_HoldsTheRoute()
        {
            Pass(flight.NowUT, docks[0] + 5.0);
            Holds(1);
            OrbitSegment was = world.StationOrbit(MinmusStation), moved = was;
            moved.semiMajorAxis += 40e3;
            string guid = ((IStationGeometrySource)world.Bodies).ReadStationOrbit(MinmusStation, null).LaunchGuid;
            world.AddStation(MinmusStation, guid, "Forged Station B", moved);
            lines.Clear();
            Pass(docks[0] + 6.0, docks[2] + 5.0);
            Holds(1);
            Assert.Contains(lines, l => l.Contains("Station route reading changed: ") && l.Contains(" station=2710513000 ")
                && l.Contains(" notMatched=true class=Moved "));

            // Back on its orbit: the same launches as before.
            world.AddStation(MinmusStation, guid, "Forged Station B", was);
            Pass(docks[2] + 6.0, docks[3] + 5.0);
            Assert.Equal(2, Only.CompletedCycles);
            Assert.Equal(680.0, cargo.Amount[MinmusStation], 6);
            double[] at = Delivered();
            Assert.Equal(2, at.Length);
            Assert.Equal(docks[3], at[1], 0);
        }

        // catches: a run that is paid at another time, twice or not at all because the ship under way is drawn on the path it left
        // on, and one drawn so past its own run. What it left by is not saved: after a load it flies by the stations as they are.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStationPushedOnTheWay_ChangesNoDeliveryOfThatRun(bool load)
        {
            double pushed = 0.5 * (launches[1] + docks[1]);
            Pass(flight.NowUT, pushed);
            Holds(1);
            world.DriftStation(MinmusStation, 60.0);
            Pass(pushed + 1.0, pushed + 5000.0);
            Assert.NotNull(Only.CachedLoopUnit.Value.ShipOnItsWay);
            Assert.Single(lines.Where(l => l.Contains("flies on as it left")));
            if (load)
                SaveAndLoad(pushed + 5000.0);
            Pass(pushed + 5001.0, docks[1] - 5.0);
            Holds(1);
            Assert.Equal(load, Only.CachedLoopUnit.Value.ShipOnItsWay == null);
            Pass(docks[1] - 4.0, docks[1] + 5.0);
            Holds(2);
            GhostPlaybackLogic.LoopUnit unit = Only.CachedLoopUnit.Value;
            double next = GhostPlaybackLogic.NextLoopLaunchUT(unit, docks[1] + 5.0);
            Pass(docks[1] + 6.0, next + 1.0);
            Holds(2);
            Assert.Null(Only.CachedLoopUnit.Value.EarlierRunAt(next + 1.0));
        }

        // catches: a save on the way that loses the ship in the air, pays it twice or counts its launches from one again.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AfterASaveAndReload_ItGoesOnCountingItsLaunches(bool underWay)
        {
            double saved = underWay ? 0.5 * (launches[1] + docks[1]) : 0.5 * (docks[0] + launches[1]);
            Pass(flight.NowUT, saved);
            Holds(1);
            SaveAndLoad(saved);
            Holds(1);
            Pass(saved + 1.0, docks[2] + 5.0);
            Holds(3);
            Assert.Equal(new[] { "cycle-1", "cycle-2" }, RouteEventLog.Events.Where(e => e.Type == RouteEventType.RouteCargoDelivered)
                .Select(e => e.RouteCycleId).Skip(1));
        }
    }
}
