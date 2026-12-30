using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Supply routes that dock at stations of a planet and end at a base on it (rules file section 5; todo
    /// ROUTE-ENDS-AT-A-BASE-AFTER-TWO-STATIONS): the ship waits docked at each station for the next one, and in its last orbit
    /// for the base.</summary>
    [Collection("Sequential")]
    public class RouteToABaseAfterStationsTests : IDisposable
    {
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();
        private readonly Env env = new Env();

        public RouteToABaseAfterStationsTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            MissionRelaunchSchedule.SearchesAtOnceForTesting = false;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            RouteOrchestrator.SetClockRate(1.0);
            world.Dispose();
            LoopFlight.ResetProduct();
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private sealed class Env : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = ""; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = ""; return true; }
            public bool OriginHasCargo(Route route, out string lacking, out double shortfall) { lacking = ""; shortfall = 0.0; return true; }
            public bool DestinationHasCapacity(Route route, out string full) { full = ""; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        private static Stop Pad => Stop.Ground("Kerbin", -0.0972, -74.5577);
        private static Stop K => Stop.Station("K", "Kerbin", 200e3);
        private static Stop L => Stop.Station("L", "Kerbin", 350e3);
        private static Stop C => Stop.Station("C", "Kerbin", 600e3);
        private static Stop G => Stop.AtBase("G", "Kerbin", 0.0, 60.0);

        private static readonly Dictionary<string, Func<Stop[]>> Flights = new Dictionary<string, Func<Stop[]>>
        {
            ["from a station"] = () => new[] { K, L, G },
            ["from a station, three stations"] = () => new[] { K, L, C, G },
            ["from a station, back at the first one"] = () => new[] { K, L, Stop.Again("K"), G },
            ["from a station, tilted stations"] = () => new[] { Stop.Station("K", "Kerbin", 200e3, 5.0), Stop.Station("L", "Kerbin", 350e3, 5.0), G },
            ["from a station, stretched orbits"] = () => new[] { Stop.Station("K", "Kerbin", 200e3, 0.0, 0.02), Stop.Station("L", "Kerbin", 350e3, 0.0, 0.02), G },
            ["from a station, two bases"] = () => new[] { K, L, G, Stop.AtBase("H", "Kerbin", 5.0, 90.0) },
            ["from the ground"] = () => new[] { Pad, K, L, G },
            ["from the ground, three stations"] = () => new[] { Pad, K, L, C, G },
            ["from the ground, two bases"] = () => new[] { Pad, K, L, G, Stop.AtBase("H", "Kerbin", 5.0, 90.0) },
        };

        // On to a station again from the base: no wait brings that station yet (todo LOOP-STATIONS-GROUND-STATION).
        private static readonly Dictionary<string, Func<Stop[]>> UpAgain = new Dictionary<string, Func<Stop[]>>
        {
            ["to a third station"] = () => new[] { K, L, G, C },
            ["to the first one"] = () => new[] { K, L, G, Stop.Again("K") },
            ["to the second one"] = () => new[] { K, L, G, Stop.Again("L") },
        };

        public static IEnumerable<object[]> FlightNames => Flights.Keys.Select(k => new object[] { k });

        private LoopFlight Play(string flight)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, (Flights.TryGetValue(flight, out Func<Stop[]> stops) ? stops : UpAgain[flight])());
            f.Name = "stations-then-a-base";
            MissionLoopUnitBuilder.SuppressLogging = false;
            LoopFlight l = ForgedFlights.Play(world, f, true);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        // catches: a route timed to its base alone, which missed its second station by up to 1,890 km; one from a station that was
        // timed to none and left every 1.1 million seconds with a jump of 1,590 km on the way down; and one that finds its docks and
        // then comes down beside the base; one that left its last station by what it had docked early or late, and jumped by up to 61 km.
        [Theory]
        [MemberData(nameof(FlightNames))]
        public void EveryDockAndTheBaseAreMet_NothingJumps_AndItLeavesOften(string flight)
        {
            AuditResult audit = RuleAudit.Run(Play(flight), 4);
            Assert.Equal(4, audit.Launches.Count);
            Assert.NotEmpty(audit.Of(LoopEventKind.Landing));
            Assert.All(audit.Of(LoopEventKind.Dock).Concat(audit.Of(LoopEventKind.Landing)), r => Assert.InRange(r.MissMeters, 0.0, 5.0));
            // A launch from the ground that circles from its first station on leaves it with a step (todo ROUTE-CIRCLING-DEPARTURE-STEPS).
            Assert.InRange(audit.WorstJump, 0.0, flight.StartsWith("from the ground", StringComparison.Ordinal) ? 2500.0 : 20.0);
            double every = (audit.Launches[3].LaunchUT - audit.Launches[0].LaunchUT) / 3.0;
            Assert.InRange(every, 0.0, 5.0 * 21549.4);
        }

        // catches: a route that goes up to a station again from its base timed to its stations and its base alone: it left up to 51 times
        // as often, and on every launch missed the station it brings its last cargo to by up to 2,159 km.
        [Theory]
        [InlineData("to a third station", 0.0, 0.0)]
        [InlineData("to the first one", 0.0, 0.0)]
        [InlineData("to the second one", 0.0, 0.0)]
        public void UpToAStationAgain_LeavesAsBefore(string flight, double first, double every)
        {
            LoopFlight l = Play(flight);
            double one = GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, l.NowUT), two = GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, one + 1.0);
            Assert.DoesNotContain(log, x => x.Contains("landing after its stations: [landingWait="));
            Assert.Equal(first, one, 0);
            Assert.Equal(every, two - one, 0);
        }

        // Where the ship of the route is in its recording, not a number for none.
        private static double PlaceAt(in GhostPlaybackLogic.LoopUnit route, IReadOnlyList<Recording> rows, double ut)
        {
            GhostPlaybackLogic.LoopUnit unit = route.At(ut);
            double place = double.NaN;
            foreach (int i in unit.MemberIndices)
            {
                double from = unit.MemberStartUT(i, rows[i].StartUT), to = unit.MemberEndUT(i, rows[i].EndUT);
                if (to > from && GhostPlaybackLogic.DecideUnitMemberRenderAt(unit, ut, from, to, out double at, out _, out _)
                    == GhostPlaybackLogic.UnitMemberRenderDecision.Render)
                    place = at;
            }
            return place;
        }

        private sealed class Flown
        {
            public readonly List<string> Paid = new List<string>();
            public readonly List<double> Places = new List<double>();
            public double LeftUT, Lasts, NextUT;
        }

        // The route's first run and the time of a few more, ticked as in the game; saved by 1.0.6 and loaded by this build
        // `updatedAt` of the way through the first run, or never for 0.
        private Flown Fly(string flight, double updatedAt)
        {
            LoopFlight.ResetProduct();
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            MissionRelaunchSchedule.SearchesAtOnceForTesting = true;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
            RouteOrchestrator.OriginDebitApplierForTesting = (r, at, e, due) => new RouteOrchestrator.OriginDebitOutcome
                { ActualDebited = new Dictionary<string, double> { { "LiquidFuel", 10.0 } }, OriginVesselPid = 77u };
            RouteOrchestrator.DeliveryRowEmitterForTesting = (r, at, e, cycleId, stop, bump) =>
                RouteEventLog.Add(new RouteEvent
                    { Type = RouteEventType.RouteCargoDelivered, UT = at, RouteId = r.Id, RouteCycleId = cycleId, RouteStopIndex = stop });
            LoopFlight l = Play(flight);
            Route route = l.Route;
            route.LoopRules107FromUT = double.NaN; // as saved by 1.0.6
            route.CachedLoopUnit = null;
            RouteOrchestrator.SetClockRate(100.0);
            GhostPlaybackLogic.LoopUnit Unit(double ut) => RouteOrchestrator.ResolveLoopUnit(route, ut).Value;
            GhostPlaybackLogic.LoopUnit first = Unit(l.NowUT);
            var flown = new Flown { Lasts = first.SpanEndUT - first.SpanStartUT, LeftUT = GhostPlaybackLogic.NextLoopLaunchUT(first, l.NowUT) };
            bool updated = !(updatedAt > 0.0);
            double endUT = flown.LeftUT + flown.Lasts;
            for (double ut = flown.LeftUT - 50.0; ut < endUT + 60000.0; ut += flown.Lasts / 60.0)
            {
                if (!updated && ut >= flown.LeftUT + updatedAt * flown.Lasts)
                {
                    var node = new ConfigNode("PARSEK");
                    RouteStore.SaveRoutesTo(node);
                    LoopFlight.ForgetBuilds();
                    LoopFlight.ForgetSearches();
                    RouteStore.LoadRoutesFrom(node);
                    RouteLoadReconcile.CountTodaysTimingFrom(RouteStore.CommittedRoutes, ut);
                    route = RouteStore.CommittedRoutes.Single();
                    updated = true;
                }
                RouteOrchestrator.Tick(ut, env);
                if (ut < endUT)
                    flown.Places.Add(PlaceAt(Unit(ut), l.Committed, ut));
                else if (!(flown.NextUT > 0.0))
                    flown.NextUT = GhostPlaybackLogic.NextLoopLaunchUT(Unit(ut), endUT);
            }
            flown.Paid.AddRange(RouteEventLog.Events.Where(e => e.Type == RouteEventType.RouteCargoDelivered)
                .Select(e => string.Format(CultureInfo.InvariantCulture, "{0}@{1:F0}", e.RouteStopIndex, e.HistoryUT - flown.LeftUT)));
            return flown;
        }

        // catches: the ship of a route that ran at the update made to wait, or put elsewhere, in the middle of its run; a stop paid
        // twice or not at all; and a route that never takes the new timing.
        [Theory]
        [InlineData("from a station", 0.45)]
        [InlineData("from a station, three stations", 0.8)]
        [InlineData("from the ground", 0.1)]
        [InlineData("from the ground", 0.8)]
        public void TheRunUnderWayAtTheUpdate_EndsAsItLeft_IsPaidOnce_AndTheNextOnesWait(string flight, double updatedAt)
        {
            Flown was = Fly(flight, 0.0), now = Fly(flight, updatedAt);
            Assert.Equal(was.LeftUT, now.LeftUT, 3);
            Assert.True(was.Places.Count(p => !double.IsNaN(p)) > 50);
            Assert.Equal(was.Places, now.Places);
            int stops = was.Paid.Select(p => p.Split('@')[0]).Distinct().Count();
            Assert.True(stops >= 2, string.Join(" ", was.Paid));
            Assert.Equal(was.Paid.Take(stops), now.Paid.Take(stops));
            Assert.True(now.NextUT >= now.LeftUT + now.Lasts - 1.0);
            // Every stop of the later runs is served, in its order.
            Assert.True(now.Paid.Count >= 3 * stops, string.Join(" ", now.Paid));
            Assert.All(now.Paid.Select((p, i) => p.Split('@')[0] == (i % stops).ToString(CultureInfo.InvariantCulture)), Assert.True);
            Assert.NotEqual(was.Paid.Skip(stops), now.Paid.Skip(stops));
        }
    }
}
