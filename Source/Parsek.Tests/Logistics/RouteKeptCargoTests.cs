using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Kind = Parsek.Logistics.RouteDispatchEvaluator.EligibilityFailureKind;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Owner 2027-01-01: a depot always keeps one full load for the more important route, so that a frequent
    /// route cannot empty it before a rare one leaves (design 6.5 rule 9). Flown through the production tick with
    /// production tank reads and writes; the depots and their numbers are those of the simulator's tab "Shared
    /// depot" (tools/route-simulator/src/depot.js). A day is 1,000 s here.
    /// </summary>
    [Collection("Sequential")]
    public class RouteKeptCargoTests : IDisposable
    {
        private const string LF = "LiquidFuel";
        private const uint Depot = 10u, Mine = 20u, HopStation = 30u, DunaStation = 40u, OtherStation = 50u;
        private const double Day = 1000.0, Start = 200000.0;

        private readonly List<string> logLines = new List<string>();
        private RouteFillUntilFullTests.World world;
        private readonly Dictionary<string, GhostPlaybackLogic.LoopUnit> units =
            new Dictionary<string, GhostPlaybackLogic.LoopUnit>();

        public RouteKeptCargoTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => { if (line.Contains("KeptCargo:")) logLines.Add(line); };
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
            logLines.Clear();
            world = new RouteFillUntilFullTests.World();
            foreach (uint station in new[] { Mine, HopStation, DunaStation, OtherStation })
                world.Place(station, 0.0, 1e9);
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

        private static double At(double day) => Start + day * Day;

        private static RouteStop Stop(uint pid, double day, double drop = 0.0, double load = 0.0) => new RouteStop
        {
            Endpoint = new RouteEndpoint { VesselPersistentId = pid },
            DeliveryManifest = drop > 0.0 ? new Dictionary<string, double> { { LF, drop } } : null,
            PickupManifest = load > 0.0 ? new Dictionary<string, double> { { LF, load } } : null,
            RecordedDockUT = At(day),
            LastFiredCycleIndex = -1,
        };

        /// <summary>A loop route whose ships leave at day <paramref name="first"/> and every
        /// <paramref name="every"/> days; <paramref name="more"/> as the window shows it, + = more important.
        /// From the Space Center when <paramref name="load"/> is null, else from the depot.</summary>
        private Route Add(string name, int more, double first, double every, double? load, params RouteStop[] stops)
        {
            double flight = (stops[stops.Length - 1].RecordedDockUT - Start) / Day;
            for (int i = 0; i < stops.Length; i++)
                stops[i].SegmentIndexBefore = i;
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 }, spanStartUT: Start, spanEndUT: At(flight + 0.05),
                cadenceSeconds: every * Day, phaseAnchorUT: At(first));
            var route = new Route
            {
                Id = name, Name = name, Status = RouteStatus.Active, CreatedUT = Start, DispatchPriority = -more,
                IsKscOrigin = !load.HasValue,
                Origin = load.HasValue ? new RouteEndpoint { VesselPersistentId = Depot } : default(RouteEndpoint),
                BackingMissionTreeId = "tree-1", DockMemberRecordingId = "rec-1",
                RecordedDockUT = stops[stops.Length - 1].RecordedDockUT,
                DispatchInterval = unit.CadenceSeconds, TransitDuration = unit.SpanEndUT - unit.SpanStartUT,
                CostManifest = new Dictionary<string, double>(),
                Stops = stops.ToList(),
                SourceRefs = new List<RouteSourceRef>
                {
                    new RouteSourceRef { RecordingId = "rec-1", TreeId = "tree-1", RouteProofHash = "deadbeef" },
                },
            };
            if (load.HasValue)
                route.CostManifest[LF] = load.Value;
            units[name] = unit;
            RouteStore.AddRoute(route);
            RouteOrchestrator.RestartLoopObservation(route, unit.PhaseAnchorUT);
            return route;
        }

        private Route Hop(int more = 0) => Add("Mun hop", more, 1.0, 1.0, 300.0, Stop(HopStation, 0.2, drop: 300.0));

        private Route Duna(int more = 1, double load = 2000.0, double first = 400.0) =>
            Add("Duna supply", more, first, 400.0, load, Stop(DunaStation, 300.0, drop: load));

        private double lastDay;
        private double capacity;
        private readonly SortedDictionary<double, Action> events = new SortedDictionary<double, Action>();

        private void PlaceDepot(double amount, double size)
        {
            capacity = size;
            lastDay = 0.0;
            events.Clear();
            world.Place(Depot, amount, size);
        }

        private void On(double day, Action what)
        {
            day = Math.Round(day, 3);
            events[day] = events.TryGetValue(day, out Action before) ? before + what : what;
        }

        private void Fill(double amount, double first, double every, double endDay)
        {
            for (int n = 0; first + n * every <= endDay; n++)
                On(first + n * every, () => world[Depot] = Math.Min(capacity, world[Depot] + amount));
        }

        private void Tanker(double endDay = 4000.0) => Fill(500.0, 2.0, 3.0, endDay);

        /// <summary>Plays from the last moment to <paramref name="endDay"/>: what happens to the tanks, then a tick,
        /// at every moment something is due.</summary>
        private void Play(double endDay)
        {
            var moments = new SortedSet<double>(events.Keys) { endDay };
            foreach (Route route in RouteStore.CommittedRoutes)
            {
                GhostPlaybackLogic.LoopUnit unit = units[route.Id];
                double first = (unit.PhaseAnchorUT - Start) / Day, every = unit.CadenceSeconds / Day;
                for (double launch = first; launch <= endDay; launch += every)
                {
                    moments.Add(Math.Round(launch, 3));
                    foreach (RouteStop stop in route.Stops)
                        moments.Add(Math.Round(launch + (stop.RecordedDockUT - Start) / Day, 3));
                }
            }
            foreach (double day in moments.Where(d => d > lastDay && d <= endDay))
            {
                if (events.TryGetValue(day, out Action what))
                    what();
                // A moment later: a day that is no whole number of seconds rounds to either side of the launch.
                RouteOrchestrator.Tick(At(day) + 0.01, world);
            }
            lastDay = endDay;
        }

        /// <summary>The ships that left: the runs that delivered and the one still on its way.</summary>
        private int Left(Route route) => route.CompletedCycles
            + RouteOrchestrator.CyclesInTheAirForTesting(route, units[route.Id], At(lastDay)).Count;

        private string Kept(string cargo, string route) =>
            RouteKeptCargo.BuildToken(Depot, "vessel " + Depot, cargo, false, route);

        // ------------------------------------------------------------------
        // The depots of the plan (section 4), with the simulator's ship counts
        // ------------------------------------------------------------------

        // catches: any part of the rule that differs from what the owner was shown. more = 0 is the day before it.
        [Theory]
        [InlineData("the owner's case", 0, "2221/0")]
        [InlineData("the owner's case", 1, "2155/10")]
        [InlineData("tanks for 4,000", 1, "1706/10")]
        [InlineData("tanks for 2,000", 1, "347/10")]
        [InlineData("filled by hand", 0, "83/0")]
        [InlineData("filled by hand", 1, "16/10")]
        [InlineData("too little comes in", 0, "50/0")]
        [InlineData("too little comes in", 1, "16/5")]
        [InlineData("never filled again", 1, "2/1")]
        [InlineData("a load larger than the tanks", 1, "2221/0")]
        [InlineData("the same, the station needs 1,500", 1, "2171/10")]
        [InlineData("its station is always full", 1, "2216/0")]
        [InlineData("two routes round Kerbin", 0, "400/0")]
        [InlineData("two routes round Kerbin", 1, "279/40")]
        [InlineData("three routes", 0, "2221/0/0")]
        [InlineData("three routes", 1, "1718/130/10")]
        [InlineData("two routes to planets", 1, "9/10")]
        [InlineData("the less important one fills the depot", 1, "400/10")]
        public void TheDepotsOfTheSimulator_SendTheSameShips(string depot, int more, string expected)
        {
            double end = 4000.0;
            PlaceDepot(depot == "never filled again" ? 2800.0 : depot == "the less important one fills the depot" ? 1500.0 : 0.0,
                depot == "tanks for 4,000" ? 4000.0 : depot == "tanks for 2,000" ? 2000.0
                    : depot == "two routes to planets" ? 5000.0 : 6000.0);
            Route[] routes;
            switch (depot)
            {
                case "a load larger than the tanks":
                    routes = new[] { Hop(), Duna(more, load: 7000.0) };
                    break;
                case "the same, the station needs 1,500":
                    world.Place(DunaStation, 0.0, 1500.0);
                    for (int n = 0; n < 9; n++)
                        On(750.0 + 400.0 * n, () => world[DunaStation] = 0.0);
                    routes = new[] { Hop(), Duna(more, load: 7000.0) };
                    break;
                case "its station is always full":
                    world.Place(DunaStation, 1000.0, 1000.0);
                    routes = new[] { Hop(), Duna(more) };
                    break;
                case "two routes round Kerbin":
                    end = 400.0;
                    routes = new[] { Hop(), Add("Minmus supply", more, 10.0, 10.0, 900.0, Stop(OtherStation, 4.0, drop: 900.0)) };
                    break;
                case "three routes":
                    routes = new[]
                    {
                        Hop(), Add("Minmus supply", more, 30.0, 30.0, 1000.0, Stop(OtherStation, 5.0, drop: 1000.0)),
                        Duna(2 * more),
                    };
                    break;
                case "two routes to planets":
                    routes = new[]
                    {
                        Add("Eve supply", 0, 401.0, 400.0, 2000.0, Stop(OtherStation, 300.0, drop: 2000.0)), Duna(more),
                    };
                    break;
                case "the less important one fills the depot":
                    world.Place(Mine, 1e8, 1e9);
                    routes = new[]
                    {
                        Add("Mine run", 0, 10.0, 10.0, 100.0, Stop(Mine, 4.9, drop: 100.0, load: 3000.0), Stop(Depot, 5.0, drop: 3000.0)),
                        Duna(more),
                    };
                    break;
                default:
                    routes = new[] { Hop(), Duna(more) };
                    break;
            }
            if (depot == "filled by hand")
                Fill(2500.0, 20.0, 400.0, end);
            else if (depot == "too little comes in")
                Fill(37.5, 2.0, 10.0, end);
            else if (depot == "two routes round Kerbin")
                Fill(300.0, 0.5, 1.0, end);
            else if (depot != "never filled again" && depot != "the less important one fills the depot")
                Tanker(end);

            Play(end);
            Assert.Equal(expected, string.Join("/", routes.Select(r => Left(r).ToString())));
            if (more == 0)
                Assert.Empty(logLines);
        }

        // Made-up depots with the ships that the simulator sends, today and with the rule: tanks, in them, first
        // filling, every, amount; then per route its number, first launch, every, load, flight.
        // catches: a combination of numbers, loads and flights that the depots above do not have.
        [Theory]
        [InlineData("3300 2500 5.5 13 1100 | 0 3.1 10 2700 0.53 | -1 3.2 98 2200 65.06", "16/2", "19/0")]
        [InlineData("2100 600 3.5 9 500 | 0 3.1 4 1200 1.03 | 0 84.2 96 1700 17.06", "28/0", "28/0")]
        [InlineData("2100 1300 1.5 13 800 | 0 9.1 15 1200 7.03 | -1 19.2 32 1600 13.06 | 0 4.3 39 2400 7.09", "22/3/0", "26/0/0")]
        [InlineData("3200 1100 3.5 14 600 | 0 13.1 18 3000 4.03 | 0 13.2 31 2400 14.06 | 2 58.3 114 2800 39.09", "2/7/0", "0/0/5")]
        [InlineData("4600 3200 5.5 14 300 | 0 4.1 18 800 5.03 | -1 7.2 10 2500 2.06 | 0 13.3 69 1900 39.09", "17/1/0", "17/0/1")]
        [InlineData("3500 2700 2.5 1 1000 | 0 3.1 4 2400 2.03 | 2 5.2 10 1400 7.06 | -1 83.3 92 1000 8.09", "150/0/0", "29/31/0")]
        [InlineData("700 600 3.5 3 400 | 0 1.1 2 400 0.53 | 2 4.2 12 500 2.06 | 0 22.3 42 3000 26.09", "198/2/0", "100/50/0")]
        [InlineData("2800 1500 1.5 10 700 | 0 2.1 2 2300 0.53 | 0 4.2 18 800 10.06 | 2 38.3 69 2600 31.09", "10/24/0", "0/3/5")]
        [InlineData("5000 0 4.5 1 1200 | 0 9.1 13 2700 3.03 | 0 98.2 111 2900 93.06 | 1 4.3 105 2200 7.09", "31/2/3", "46/0/5")]
        [InlineData("4300 2300 3.5 2 700 | 0 1.1 1 400 0.53 | 0 3.2 10 1300 7.06 | 2 35.3 95 2500 46.09", "527/0/0", "483/0/6")]
        [InlineData("1800 1400 5.5 14 700 | 0 1.1 1 1000 0.53 | 2 36.2 66 1800 53.06", "31/0", "1/5")]
        [InlineData("2800 1400 4.5 9 1000 | 0 5.1 20 2100 17.03 | 1 80.2 116 1800 87.06", "11/2", "1/5")]
        [InlineData("4300 1900 3.5 2 200 | 0 10.1 11 2700 9.03 | 2 6.2 27 1400 7.06", "14/16", "8/22")]
        [InlineData("4300 600 4.5 6 1000 | 0 1.1 4 2800 3.03 | 2 37.2 60 2500 36.06", "30/2", "9/10")]
        [InlineData("5000 2400 4.5 14 900 | 0 6.1 19 500 5.03 | 1 27.2 70 2100 56.06", "32/9", "23/9")]
        [InlineData("4600 1900 2.5 14 700 | 0 3.1 9 400 2.03 | 2 55.2 92 2000 64.06", "65/2", "34/6")]
        [InlineData("1300 1200 2.5 15 400 | 0 13.1 13 2800 8.03 | 1 33.2 47 2000 29.06 | -1 5.3 89 100 31.09", "0/0/7", "0/0/7")]
        [InlineData("2000 1100 1.5 3 1000 | 0 2.1 4 1200 2.03 | 1 48.2 106 1000 89.06", "85/1", "7/6")]
        [InlineData("3800 1800 1.5 2 200 | 0 16.1 20 700 9.03 | 2 33.2 51 2500 1.06", "30/12", "18/12")]
        [InlineData("4100 1100 2.5 1 1000 | 0 7.1 16 1600 7.03 | -1 15.2 75 200 10.06 | 0 74.3 92 2100 42.09", "38/8/6", "38/7/6")]
        [InlineData("4200 2600 4.5 7 700 | 0 2.1 11 1800 2.03 | 2 38.2 70 1100 39.06", "31/5", "26/9")]
        [InlineData("4400 2800 1.5 7 1100 | 0 1.1 1 2600 0.53 | 2 43.2 88 1200 0.56", "35/5", "32/7")]
        [InlineData("4700 3000 4.5 6 1200 | 0 12.1 19 2900 3.03 | -1 94.2 115 2500 58.06 | 1 23.3 103 1200 76.09", "22/3/6", "23/0/6")]
        [InlineData("1000 0 1.5 1 400 | 0 3.1 4 2200 1.03 | 2 38.2 76 2400 10.06", "0/0", "0/0")]
        [InlineData("2300 1200 2.5 14 700 | 0 3.1 3 2300 1.03 | 2 100.2 120 1500 49.06 | 1 11.3 30 2300 14.09", "9/2/0", "0/5/0")]
        [InlineData("2700 2600 3.5 4 600 | 0 15.1 15 900 10.03 | 1 24.2 33 2600 13.06", "39/0", "4/14")]
        [InlineData("2500 1100 2.5 6 1100 | 0 1.1 12 1500 8.03 | 1 49.2 108 500 44.06 | 2 10.3 95 2000 11.09", "23/6/2", "9/5/7")]
        [InlineData("5000 4300 4.5 14 700 | 0 4.1 7 2200 5.03 | -1 63.2 97 2300 70.06 | 2 38.3 94 2800 55.09", "15/0/0", "7/0/4")]
        [InlineData("2300 1200 5.5 7 1000 | 0 7.1 14 2000 7.03 | 2 4.2 12 3000 5.06 | 2 3.3 11 200 4.09", "22/0/55", "20/0/55")]
        [InlineData("3500 3300 1.5 7 1200 | 0 18.1 19 300 5.03 | 0 5.2 5 1700 1.06", "29/56", "29/56")]
        public void MadeUpDepots_SendTheShipsOfTheSimulator(string depot, string today, string withTheRule)
        {
            foreach (bool equal in new[] { true, false })
            {
                StartClean();
                string[] parts = depot.Split('|');
                double[] Numbers(string text) => text.Trim().Split(' ').Select(
                    n => double.Parse(n, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                double[] tank = Numbers(parts[0]);
                PlaceDepot(tank[1], tank[0]);
                Fill(tank[4], tank[2], tank[3], 600.0);
                var routes = new List<Route>();
                foreach (double[] r in parts.Skip(1).Select(Numbers))
                    routes.Add(Add("route " + routes.Count, equal ? 3 : (int)r[0], r[1], r[2], r[3], Stop(OtherStation, r[4], drop: r[3])));
                // The page knows no day on which a route is made: its first wait is as long as every other one.
                foreach (Route route in routes)
                    route.CreatedUT = route.LoopAnchorUT - route.DispatchInterval;
                Play(600.0);
                Assert.Equal(equal ? today : withTheRule, string.Join("/", routes.Select(r => Left(r).ToString())));
                if (equal)
                    Assert.Empty(logLines);
            }
        }

        // ------------------------------------------------------------------
        // The other cases (section 5)
        // ------------------------------------------------------------------

        // catches: the wait told as an empty depot, a new history row for every day of it, and a load kept for a
        // route the player paused.
        [Fact]
        public void TheWaitingRouteSaysWhy_AndAPausedRouteKeepsNothing()
        {
            PlaceDepot(2200.0, 6000.0);
            Route hop = Hop(), duna = Duna();
            Play(10.0);
            Assert.Equal(0, Left(hop));
            Assert.Equal(Kind.OriginLacksCargo, hop.LastHoldKind);
            Assert.Equal(Kept(LF, "Duna supply"), hop.LastHoldDetail);
            Assert.Equal(100.0, hop.LastHoldShortfall, 6);
            Assert.Equal(Kept(LF, "Duna supply"), Assert.Single(
                RouteEventLog.Events.Where(e => e.Type == RouteEventType.RouteHeld).Select(e => e.RouteEndpointReason).Distinct()));

            duna.Status = RouteStatus.Paused;
            Play(13.5);
            Assert.Equal(3, Left(hop));
            Assert.Equal(1300.0, world[Depot], 6);

            duna.Status = RouteStatus.Active;
            Play(20.0);
            Assert.Equal(3, Left(hop));
            Assert.Equal(Kept(LF, "Duna supply"), hop.LastHoldDetail);
        }

        // catches: a load kept for a route that cannot fly, or that sends no further ship.
        [Fact]
        public void NothingIsKeptForARouteThatWillNotFly()
        {
            PlaceDepot(2200.0, 6000.0);
            Route hop = Hop(), duna = Duna();
            world.Lose(DunaStation);
            Play(3.0);
            Assert.Equal(3, Left(hop));

            // "Pause after this run" with no ship on its way: the next one still flies.
            world.Place(DunaStation, 0.0, 1e9);
            duna.PauseAfterCurrentCycle = true;
            world[Depot] = 2200.0;
            Play(5.0);
            Assert.Equal(3, Left(hop));

            // It leaves: what it takes stays promised, and no second load is kept.
            Play(399.0);
            world[Depot] = 2900.0;
            Play(402.5);
            Assert.Equal(new long[] { 0 }, RouteOrchestrator.CyclesInTheAirForTesting(duna, units[duna.Id], At(402.5)));
            Assert.Equal(6, Left(hop));
            Assert.Equal(2000.0, world[Depot], 6);
        }

        // catches: cargo the player left out still being kept.
        [Fact]
        public void CargoLeftOutIsNoPartOfTheLoad()
        {
            PlaceDepot(400.0, 6000.0);
            Route hop = Hop(), duna = Duna();
            RouteCargoSettings.SetDelivers(duna.Stops[0], LF, false, false);
            Play(1.5);
            Assert.Equal(1, Left(hop));
        }

        // catches: the kept load let go because another depot of the important route is dry: the ship needs both.
        [Fact]
        public void TheLoadIsKept_WhileAnotherDepotOfTheRouteIsDry()
        {
            PlaceDepot(2200.0, 6000.0);
            Route hop = Hop();
            Add("Duna supply", 1, 400.0, 400.0, 2000.0, Stop(Mine, 100.0, load: 500.0), Stop(DunaStation, 300.0, drop: 2500.0));
            Play(5.0);
            Assert.Equal(0, Left(hop));
            Assert.Equal(Kept(LF, "Duna supply"), hop.LastHoldDetail);
        }

        // catches: the first half of the wait ending at a launch the route leaves out. Tanks that hold one load only
        // are free after the ship of day 400 has loaded (day 405) for half of the wait to day 800, or to day 1,200
        // when only every second window is flown.
        [Theory]
        [InlineData(1, 602.5)]
        [InlineData(2, 802.5)]
        public void EverySecondWindow_TheNextLaunchThatIsFlownCounts(int cadence, double halfWay)
        {
            PlaceDepot(2100.0, 2100.0);
            Route hop = Hop();
            Route duna = Add("Duna supply", 1, 400.0, 400.0, 2000.0, Stop(DunaStation, 5.0, drop: 2000.0));
            units[duna.Id] = RouteWindowBasisTests.BuildReaimUnit(spanStartUT: Start, spanEndUT: At(5.05),
                synodicCadence: 400.0 * Day, phaseAnchorUT: At(400.0));
            duna.CadenceMultiplier = cadence;
            On(399.5, () => world[Depot] = 2100.0);
            Fill(2100.0, 406.0, 1.0, 1000.0);
            Play(406.5);
            Assert.Equal(1, duna.CompletedCycles);
            int before = Left(hop);
            Play(halfWay - 1.0);
            Assert.Equal((int)(halfWay - 1.0) - 406, Left(hop) - before);
            Play(halfWay + 1.0);
            before = Left(hop);
            Play(halfWay + 150.0);
            Assert.Equal(before, Left(hop));
            Assert.Equal(Kept(LF, "Duna supply"), hop.LastHoldDetail);
        }

        // catches: a changed priority that counts only from a load of the save on.
        [Fact]
        public void APriorityCountsFromTheNextLaunch()
        {
            PlaceDepot(2200.0, 6000.0);
            Route hop = Hop(), duna = Duna(more: 0);
            Play(2.0);
            Assert.Equal(2, Left(hop));
            world[Depot] = 2200.0;
            RoutePriority.Apply(duna, RoutePriority.Step(duna.DispatchPriority, 1));
            Play(4.0);
            Assert.Equal(2, Left(hop));
            RoutePriority.Apply(hop, RoutePriority.Step(hop.DispatchPriority, 1));
            Play(6.0);
            Assert.Equal(4, Left(hop));
        }

        // catches: the order of a warp deciding who gets the cargo. The tanker is a route here, so a warp over
        // ninety days has every filling in it.
        [Fact]
        public void TheSameShipsLeaveAtAnyWarp()
        {
            string Rows(double step)
            {
                StartClean();
                PlaceDepot(0.0, 6000.0);
                Hop();
                Duna();
                Add("Tanker", 0, 1.5, 3.0, null, Stop(Depot, 0.5, drop: 500.0));
                if (step <= 0.0)
                    Play(1300.0);
                else
                    for (double day = step; day <= 1300.0; day += step)
                        // A tick flies a limited number of runs, the next ones the rest.
                        for (int i = 0; i < 2 + 3 * step / RouteOrchestrator.CatchUpMaxWindowsPerTick; i++)
                            RouteOrchestrator.Tick(At(day), world);
                return string.Join("\n", RouteEventLog.Events.Where(e => e.Type == RouteEventType.RouteCargoDebited)
                    .Select(e => e.RouteId + " " + e.HistoryUT.ToString("F0"))) + "\n" + world[Depot].ToString("F0");
            }
            string live = Rows(0.0);
            Assert.Contains("Duna supply", live);
            Assert.Equal(live, Rows(100.0));
            Assert.Equal(live, Rows(1300.0));
        }

        // ------------------------------------------------------------------
        // Depots on the way
        // ------------------------------------------------------------------

        private Route Tour(int more, double first, double every, double dockDay, double load) => Add("Tour", more, first, every, null,
            Stop(Depot, dockDay, load: load), Stop(OtherStation, dockDay + 0.5, drop: load));

        // catches: a depot on the way not asked, and a ship on its way there holding the cargo against the more
        // important route before it has loaded.
        [Fact]
        public void AShipThatLoadsOnItsWay_IsAskedAtItsDock()
        {
            PlaceDepot(2100.0, 6000.0);
            Route tour = Tour(0, 1.0, 20.0, 10.0, 300.0), duna = Duna(first: 5.0);
            Play(4.0);
            Assert.Single(RouteOrchestrator.CyclesInTheAirForTesting(tour, units[tour.Id], At(4.0)));
            Play(6.0);
            Assert.Single(RouteOrchestrator.CyclesInTheAirForTesting(duna, units[duna.Id], At(6.0)));
            Play(12.0);
            Assert.Equal(0, tour.CompletedCycles);
            Assert.Equal(1, tour.SkippedCycles);

            // 300 above the two loads, the one on its way and the one that is kept: the next tour loads.
            world[Depot] = 4300.0;
            Play(32.0);
            Assert.Equal(1, tour.CompletedCycles);
            Assert.Equal(4000.0, world[Depot], 6);
        }

        // catches: at a depot on the way, cargo taken that a more important ship is coming for, because that one
        // left later.
        [Fact]
        public void AMoreImportantShipUnderWayComesFirst_AtADepotOnTheWay()
        {
            PlaceDepot(1000.0, 1000.0);
            Route tour = Tour(0, 1.0, 400.0, 20.0, 300.0);
            Route major = Add("Major", 1, 5.0, 400.0, null, Stop(Depot, 30.0, load: 900.0), Stop(DunaStation, 40.0, drop: 900.0));
            Play(22.0);
            Assert.Equal(0, tour.CompletedCycles);
            Assert.Equal(1, tour.SkippedCycles);
            Play(50.0);
            Assert.Equal(1, major.CompletedCycles);
            Assert.Equal(100.0, world[Depot], 6);
        }

        // catches: a less important ship on its way holding cargo against the more important one, which docks first.
        // The first half of the wait for the next important launch is free here, so the kept load does not hide it.
        [Fact]
        public void ALessImportantShipUnderWayHoldsNothing_AtADepotOnTheWay()
        {
            PlaceDepot(1000.0, 1000.0);
            Route tour = Tour(0, 1.0, 400.0, 40.0, 300.0);
            Route major = Add("Major", 1, 5.0, 400.0, null, Stop(Depot, 25.0, load: 900.0), Stop(DunaStation, 35.0, drop: 900.0));
            Play(60.0);
            Assert.Equal(1, major.CompletedCycles);
            Assert.Equal(0, tour.CompletedCycles);
            Assert.Equal(100.0, world[Depot], 6);
        }

        // catches: a ship that will find its depot's cargo kept still counted as filling its station, which keeps
        // another route at home for nothing.
        [Fact]
        public void AShipThatWillNotGetItsCargo_TakesNoRoomAtItsStation()
        {
            PlaceDepot(2100.0, 6000.0);
            world.Place(OtherStation, 0.0, 300.0);
            Duna(first: 100.0);
            Route tour = Tour(0, 1.0, 400.0, 10.0, 300.0);
            Route ferry = Add("Ferry", 0, 5.0, 400.0, null, Stop(OtherStation, 1.0, drop: 300.0));
            Play(12.0);
            Assert.Equal(1, ferry.CompletedCycles);
            Assert.Equal(0, tour.CompletedCycles);
        }

        // catches: a ship that loads again at its own start depot asked for only its first load at the launch, or
        // asked again on its way, when it must keep what it was promised.
        [Theory]
        [InlineData(2400.0, 0)]
        [InlineData(2500.0, 1)]
        public void ASecondLoadAtTheStartDepotIsAskedAtTheLaunch_AndNeverAgain(double stored, int leaves)
        {
            PlaceDepot(stored, 6000.0);
            Duna(first: 200.0);
            Route round = Add("Round", 0, 1.0, 400.0, 300.0, Stop(HopStation, 10.0, drop: 300.0),
                Stop(Depot, 20.0, load: 200.0), Stop(OtherStation, 30.0, drop: 200.0));
            Play(2.0);
            Assert.Equal(leaves, Left(round));
            world[Depot] = 2100.0;
            Play(40.0);
            Assert.Equal(leaves, round.CompletedCycles);
            Assert.Equal(2100.0 - 500.0 * leaves, world[Depot], 6);
        }

        // catches: a ship that left its start depot losing its cargo to a more important route at its dock.
        [Fact]
        public void AShipThatLeftKeepsItsCargo()
        {
            PlaceDepot(1000.0, 6000.0);
            Route slow = Add("Slow", 0, 1.0, 400.0, 900.0, Stop(OtherStation, 50.0, drop: 900.0));
            Play(2.0);
            Assert.Equal(1, Left(slow));
            Route duna = Duna(first: 10.0, load: 1000.0);
            Play(60.0);
            Assert.Equal(1, slow.CompletedCycles);
            Assert.Equal(0, Left(duna));
            Assert.Equal(100.0, world[Depot], 6);
        }

        // catches: a ship on its way losing what its start depot promised it, because a depot further on keeps its cargo
        // for a more important route at that moment. Taken by that route itself, or by one with the ship's own number.
        [Theory]
        [InlineData(0, false)]
        [InlineData(1, false)]
        [InlineData(0, true)]
        [InlineData(1, true)]
        public void AShipThatLeftKeepsItsCargo_WhileADepotOnItsWayKeepsALoad(int more, bool thirdRoute)
        {
            PlaceDepot(300.0, 6000.0);
            world.Place(Mine, 150.0, 6000.0);
            Route ship = Add("Ship", 0, 1.0, 400.0, 300.0, Stop(Mine, 10.0, load: 100.0), Stop(HopStation, 12.0, drop: 400.0));
            Play(1.5);
            Assert.Equal(1, Left(ship));
            Route major = Add("Major", more, 2.0, 400.0, thirdRoute ? (double?)null : 300.0,
                Stop(Mine, 3.0, load: 100.0), Stop(DunaStation, 4.0, drop: thirdRoute ? 100.0 : 400.0));
            Route other = thirdRoute ? Add("Other", 0, 2.5, 400.0, 300.0, Stop(OtherStation, 3.0, drop: 300.0)) : major;
            On(8.0, () => world[Mine] = 1000.0);
            Play(50.0);
            Assert.Equal(1, ship.CompletedCycles);
            Assert.Equal(0, other.CompletedCycles);
            Assert.Equal(0.0, world[Depot], 6);
        }

        // catches: the ship that asks counted as filling the important route's station, which frees the load kept for it.
        [Fact]
        public void TheShipThatAsksDoesNotFillTheImportantStation()
        {
            PlaceDepot(2000.0, 6000.0);
            world.Place(OtherStation, 1700.0, 2000.0);
            Route small = Add("Small", 0, 1.0, 100.0, 300.0, Stop(OtherStation, 0.5, drop: 300.0));
            Route major = Add("Major", 1, 400.5, 400.0, 2000.0, Stop(OtherStation, 5.0, drop: 2000.0));
            On(399.0, () => world[OtherStation] = 0.0);
            Play(410.0);
            Assert.Equal(1, major.CompletedCycles);
            Assert.Equal(0, small.CompletedCycles);
        }

        // catches: two routes that an older save links, which take turns, stopped for good: one waits for its partner's
        // run, and that one for the load kept for the first.
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void ALinkedPairKeepsTakingTurns(int more)
        {
            PlaceDepot(2200.0, 2200.0);
            Route a = Add("A", more, 1.0, 1.0, 2000.0, Stop(DunaStation, 0.1, drop: 2000.0));
            Route b = Add("B", 0, 1.7, 10.0, 300.0, Stop(HopStation, 0.2, drop: 300.0));
            a.CompletedCycles = b.CompletedCycles = 1;
            Assert.True(RouteStore.LinkRoutes("A", "B"));
            a.LastConsumedPartnerCycle = 1;
            b.LastConsumedPartnerCycle = 0;
            Fill(2200.0, 0.5, 1.0, 300.0);
            Play(300.0);
            Assert.Equal("31 / 31", a.CompletedCycles + " / " + b.CompletedCycles);
        }

        // catches: an F9 or a rewind forgetting that the important ship had to stay home. The depot's whole first half was
        // then free again, and the ship lost its next launch too, which it did not after a cold load of the same save.
        [Theory]
        [InlineData("no load")]
        [InlineData("F9")]
        [InlineData("rewind")]
        [InlineData("cold load")]
        public void AShortageIsStillKnownAfterALoad(string load)
        {
            PlaceDepot(0.0, 2000.0);
            Add("Tanker", 0, 1.5, 3.0, null, Stop(Depot, 0.5, drop: 30.0));
            Route hop = Hop();
            Add("Duna supply", 1, 100.0, 200.0, 2000.0, Stop(DunaStation, 50.0, drop: 2000.0));
            Play(110.0);
            if (load != "no load")
            {
                var save = new ConfigNode("SCENARIO");
                RouteStore.SaveRoutesTo(save);
                uint[] vessels = { Depot, HopStation, DunaStation };
                double[] tanks = vessels.Select(pid => world[pid]).ToArray();
                double ut = At(110.0) + 0.01;
                Play(310.0);
                for (int i = 0; i < vessels.Length; i++)
                    world[vessels[i]] = tanks[i];
                if (load == "F9")
                    RouteLoadReconcile.ReconcileAtInSessionLoad(LoadKind.QuickloadFlight, ut, ut, save);
                else if (load == "rewind")
                    RouteLoadReconcile.ReconcileAtGoBackRewind(ut - 1.0, RouteStore.ReadSavedCommittedRoutes(save), ut, ut,
                        RouteEventLog.ReadSavedEvents(save));
                else
                    RouteStore.LoadRoutesFrom(save);
                lastDay = 110.0;
            }
            Route Now(string id) => RouteStore.CommittedRoutes.First(route => route.Id == id);
            Assert.Equal(LF, Now("Duna supply").LastHoldDetail);
            int hops = Now(hop.Id).CompletedCycles;
            Play(299.0);
            Assert.Equal(hops, Now(hop.Id).CompletedCycles);
            Play(400.0);
            Assert.Equal(1, Now("Duna supply").CompletedCycles);
        }

        // catches: the shortage forgotten when the depot's vessel gets another id, as when a larger ship docks there.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AShortageIsStillKnownWhenTheDepotGetsAnotherId(bool docks)
        {
            PlaceDepot(2500.0, 3000.0);
            Route hop = Add("Mun hop", 0, 410.0, 1.0, 300.0, Stop(HopStation, 0.5, drop: 300.0));
            Route tour = Add("Tour", 1, 400.0, 400.0, null, Stop(Depot, 5.0, load: 3000.0), Stop(DunaStation, 6.0, drop: 3000.0));
            Play(409.0);
            Assert.Equal("source:10:source:LiquidFuel", tour.LastHoldDetail);
            world.TryResolveEndpointVessel(new RouteEndpoint { VesselPersistentId = Depot }, out Vessel vessel, out _);
            if (docks)
                vessel.persistentId = 11u;
            Play(415.0);
            Assert.Equal(0, hop.CompletedCycles);
        }

        // catches: each ship under way asking for each important route, and each of those for every ship again: thirty
        // routes that load at one depot on their way froze the game for half a second (77,000 forecasts, now 3,800).
        [Fact]
        public void ManyRoutesAtOneDepot_AreReadOnceForACheck()
        {
            const int Routes = 30;
            PlaceDepot(1e8, 1e9);
            for (int i = 0; i < Routes; i++)
                Add("r" + i, i, 1.0 + i * 0.01, 10.0, null, Stop(Depot, 8.0, load: 10.0), Stop(DunaStation, 9.0, drop: 10.0));
            Play(11.285);
            int forecasts = 0;
            RouteOrchestrator.RunRoomForTesting = (route, cargo, stop) => { forecasts++; return null; };
            try
            {
                Play(11.29);
            }
            finally
            {
                RouteOrchestrator.RunRoomForTesting = null;
            }
            Assert.InRange(forecasts, 1, 8000);
        }

        // ------------------------------------------------------------------
        // The rule alone: what the flown depots above have no tanks for
        // ------------------------------------------------------------------

        private static Dictionary<string, double> Load(params object[] pairs)
        {
            var load = new Dictionary<string, double>();
            for (int i = 0; i < pairs.Length; i += 2)
                load[(string)pairs[i]] = Convert.ToDouble(pairs[i + 1]);
            return load;
        }

        private static bool Holds(Dictionary<string, double> wants, Dictionary<string, double> kept,
            Dictionary<string, double> stored, double size, out RouteKeptCargo.KeptHold hold, double ut = 90.0) =>
            RouteKeptCargo.TryFindHold(ut, wants, wants, null,
                new[] { new RouteKeptCargo.ImportantLoad { RouteId = "d", RouteName = "D", Load = kept, CargoNow = kept, LoadNow = kept,
                    WaitFromUT = 0.0, NextLaunchUT = 100.0 } },
                new RouteKeptCargo.DepotCargo
                {
                    Stored = key => stored.TryGetValue(key, out double has) ? has : 0.0,
                    Capacity = key => size, Promised = key => 0.0,
                }, out hold);

        // catches: one cargo standing for another: each resource and each kind of stored part counts on its own.
        [Fact]
        public void EachCargoCountsOnItsOwn()
        {
            string drill = RouteOrchestrator.PartEscrowKey("drill"), chute = RouteOrchestrator.PartEscrowKey("chute");
            Dictionary<string, double> kept = Load(LF, 500, drill, 2);
            Dictionary<string, double> stored = Load(LF, 700, "Oxidizer", 100, drill, 3, chute, 1);
            Assert.False(Holds(Load(LF, 200, "Oxidizer", 100, drill, 1, chute, 1), kept, stored, 1000.0, out _));
            Assert.True(Holds(Load(LF, 200, "Oxidizer", 100, drill, 2), kept, stored, 1000.0, out RouteKeptCargo.KeptHold hold));
            Assert.Equal(drill, hold.Cargo);
            Assert.Equal(1.0, hold.Shortfall);
            Assert.True(Holds(Load(LF, 201), kept, stored, 1000.0, out hold));
            Assert.Equal(LF, hold.Cargo);
        }

        // catches: the free first half used when the tanks hold everything, or not used when they do not.
        [Theory]
        [InlineData(10.0, 1000.0, true)]
        [InlineData(10.0, 699.0, false)]
        [InlineData(50.0, 699.0, true)]
        public void TheFirstHalfOfTheWaitIsFree_OnlyInTanksTooSmallForAll(double ut, double size, bool held) =>
            Assert.Equal(held, Holds(Load(LF, 200), Load(LF, 500), Load(LF, 600), size, out _, ut));

        private static bool HoldsShort(string cargo, double wants, double lf, double ox, string shortOf) =>
            RouteKeptCargo.TryFindHold(10.0, Load(cargo, wants), Load(cargo, wants), null,
                new[] { new RouteKeptCargo.ImportantLoad { RouteId = "d", RouteName = "D", Load = Load(LF, 1000, "Oxidizer", 1000),
                    CargoNow = Load(LF, 1000, "Oxidizer", 1000), LoadNow = Load(LF, 1000, "Oxidizer", 1000),
                    WaitFromUT = 0.0, NextLaunchUT = 100.0, WasShort = true, WasShortOf = shortOf } },
                new RouteKeptCargo.DepotCargo
                {
                    Stored = key => key == LF ? lf : ox, Capacity = key => 1000.0, Promised = key => 0.0,
                }, out _);

        // catches: a shortage of Oxidizer that keeps the LiquidFuel for good, also from the ship that brings the Oxidizer;
        // and the two cargoes running short in turn, because a hold names only the first that was short.
        [Theory]
        [InlineData(LF, 1000.0, 200.0, "Oxidizer", false)]
        [InlineData(LF, 900.0, 200.0, "Oxidizer", true)]
        [InlineData("Oxidizer", 1000.0, 1000.0, "Oxidizer", true)]
        [InlineData(LF, 1000.0, 1000.0, null, true)]
        public void AShortageCountsForTheCargoThatWasShort(string cargo, double lf, double ox, string shortOf, bool held) =>
            Assert.Equal(held, HoldsShort(cargo, 100.0, lf, ox, shortOf));

        // catches: the propellant for circling given away because the route brings none of it, as if its stations were full.
        [Theory]
        [InlineData(true, 60.0, true)]
        [InlineData(true, 30.0, false)]
        [InlineData(false, 60.0, false)]
        public void TheFuelForCirclingIsKept_WhileTheRouteBringsAnything(bool brings, double wants, bool held) =>
            Assert.Equal(held, RouteKeptCargo.TryFindHold(10.0, Load(LF, wants), Load(LF, wants), null,
                new[] { new RouteKeptCargo.ImportantLoad { RouteId = "d", RouteName = "D", Load = Load("Oxidizer", 500, LF, 50),
                    CargoNow = brings ? Load("Oxidizer", 500) : Load(), LoadNow = brings ? Load("Oxidizer", 500, LF, 50) : Load(),
                    WaitFromUT = 0.0, NextLaunchUT = 100.0 } },
                new RouteKeptCargo.DepotCargo { Stored = key => 100.0, Capacity = key => 6000.0, Promised = key => 0.0 }, out _));

        [Theory]
        [InlineData("LiquidFuel", LF)]
        [InlineData("source:10:Oxidizer:LiquidFuel", LF)]
        [InlineData("source-reserved:10:Depot:Oxidizer:LiquidFuel", "Oxidizer")]
        [InlineData("source:10:Depot:inventory:drill", "key")]
        [InlineData("inventory:null-stored-counter", null)]
        [InlineData(null, null)]
        public void AHoldNamesItsCargo(string token, string cargo) => Assert.Equal(cargo, RouteKeptCargo.CargoNamed(token, new[]
        {
            new KeyValuePair<string, string>("Oxidizer", "Oxidizer"), new KeyValuePair<string, string>(LF, LF),
            new KeyValuePair<string, string>("key", "drill"),
        }));

        [Fact]
        public void TheTokenReadsBack()
        {
            string token = RouteKeptCargo.BuildToken(7u, "Depot: one", "drill", true, "Duna: supply");
            Assert.True(RouteKeptCargo.TryReadToken(token, out RouteKeptCargo.KeptToken told));
            Assert.Equal((7u, "Depot_ one", "drill", true, "Duna_ supply"), (told.DepotPid, told.Depot, told.Cargo, told.IsPart, told.Route));
            Assert.True(RouteKeptCargo.IsAbout(token, 7u, isStart: false, pid => pid == 7u));
            Assert.False(RouteKeptCargo.IsAbout(token, 8u, isStart: true, pid => pid == 7u));
            Assert.True(RouteKeptCargo.IsAbout("LiquidFuel", 7u, isStart: true, pid => pid == 7u));
            Assert.False(RouteKeptCargo.IsAbout("LiquidFuel", 7u, isStart: false, pid => pid == 7u));
            Assert.True(RouteKeptCargo.IsAbout(token, 8u, isStart: false, pid => pid == 8u));
        }
    }
}
