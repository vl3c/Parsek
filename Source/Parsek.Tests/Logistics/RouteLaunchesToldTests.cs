using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// What a friend is told of a supply route's launches (multiplayer R7-12, step 4), flown through the production tick: the
    /// ships that left, those that may leave while the route sends them, and none while it waits, is paused or is gone.
    /// </summary>
    [Collection("Sequential")]
    public class RouteLaunchesToldTests : IDisposable
    {
        private const string LF = "LiquidFuel";
        private const uint B = 30u;
        private const double Flies = 400.0, Every = 500.0, DocksAfter = 350.0;

        private readonly ITestOutputHelper output;
        private readonly RouteFillUntilFullTests.World world = new RouteFillUntilFullTests.World();
        private readonly Dictionary<string, string> treeOf = new Dictionary<string, string> { { "rec-1", "tree-1" } };
        private List<StandingLoop> rows = new List<StandingLoop>();
        private Route route;
        private double now = 1000.0;

        public RouteLaunchesToldTests(ITestOutputHelper output)
        {
            this.output = output;
            Reset();
            ParsekLog.SuppressLogging = true;
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => UnitOf(r);
            world.Place(B, 0.0, 1000.0);
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            Ledger.ResetForTesting();
        }

        private static GhostPlaybackLogic.LoopUnit UnitOf(Route of) => new GhostPlaybackLogic.LoopUnit(
            ownerIndex: 0, memberIndices: new[] { 0 }, spanStartUT: 1000.0, spanEndUT: 1000.0 + Flies, cadenceSeconds: Every, phaseAnchorUT: of.LoopAnchorUT);

        private void Create()
        {
            route = new Route
            {
                Id = "r", Name = "r", Status = RouteStatus.Active, CreatedUT = now, IsKscOrigin = true, BackingMissionTreeId = "tree-1",
                RecordedDockUT = 1000.0 + DocksAfter, DockMemberRecordingId = "rec-1", DispatchInterval = Every, TransitDuration = Flies,
                CostManifest = new Dictionary<string, double>(),
                Stops = new List<RouteStop>
                {
                    new RouteStop
                    {
                        Endpoint = new RouteEndpoint { VesselPersistentId = B }, DeliveryManifest = new Dictionary<string, double> { { LF, 500.0 } },
                        RecordedDockUT = 1000.0 + DocksAfter, LastFiredCycleIndex = -1,
                    },
                },
                SourceRefs = new List<RouteSourceRef> { new RouteSourceRef { RecordingId = "rec-1", TreeId = "tree-1", RouteProofHash = "deadbeef" } },
            };
            RouteStore.AddRoute(route);
            RouteOrchestrator.RestartLoopObservation(route, now);
            sceneSince = now;
        }

        // The exporter's list begins with the launch under way when the plan was made.
        private double sceneSince;

        private PublicLoops Known()
        {
            var home = new Dictionary<string, LoopDepartures>();
            var planned = new List<StandingLoop>();
            var nothing = new List<string>();
            if (route != null)
            {
                LoopDepartures of = home["tree-1"] = new LoopDepartures(RouteDepartures.SendsOn(route, now));
                foreach (LaunchAtHome held in RouteDepartures.StayedHome(route, now))
                    of.Add(held.LaunchUT, Math.Min(held.LastLaunchUT, now), held.WithinSeconds);
                if (RouteStatusPolicy.GhostDriving(route.Status))
                {
                    var plan = new StandingLoop { TreeId = "tree-1" };
                    long first = Math.Max(0L, (long)Math.Floor((sceneSince - route.LoopAnchorUT) / Every)), newest = (long)Math.Floor((now - route.LoopAnchorUT) / Every);
                    for (long n = Math.Max(first, newest - 40); n <= newest + 12; n++)
                    {
                        var way = new StandingLoopWay();
                        var ship = new StandingLoopWayShip { RecordingId = "rec-1" };
                        ship.Parts.Add(new StandingLoopPart { RecordedUT = 1000.0, Seconds = Flies, Orbit = -1 });
                        way.Ships.Add(ship);
                        LoopLaunches.Add(plan, way, new StandingLoopLaunch { UT = route.LoopAnchorUT + n * Every });
                    }
                    plan = of.Without(plan, now);
                    if (plan != null)
                        planned.Add(plan);
                    else
                        nothing.Add("tree-1");
                }
            }
            return new PublicLoops(now, planned, null, nothing, home);
        }

        private void Share() => rows = LoopRows.Next(rows, Known(), treeOf, new string[0]);

        /// <summary>The launch whose ship a reader of the rows draws at a date; NaN for none.</summary>
        private double Told(double ut)
        {
            var there = rows.Where(r => r.FromUT <= ut && !(r.UntilUT <= ut)).SelectMany(r => r.Launches).Where(l => ut >= l.UT && ut <= l.UT + Flies).ToList();
            Assert.True(there.Count < 2, "two ships at " + ut);
            return there.Count == 0 ? double.NaN : there[0].UT;
        }

        /// <summary>The one the own scenes draw now.</summary>
        private double Drawn()
        {
            if (route == null || !RouteStatusPolicy.GhostDriving(route.Status) || RouteLaunchGate.ShowsNoShip(route, now) || now < route.LoopAnchorUT)
                return double.NaN;
            double launch = route.LoopAnchorUT + Math.Floor((now - route.LoopAnchorUT) / Every) * Every;
            return now <= launch + Flies ? launch : double.NaN;
        }

        private int Ahead => rows.Where(r => !r.UntilUT.HasValue).Sum(r => LoopLaunches.Ahead(r, now));

        private void Tick(double ut)
        {
            now = ut;
            RouteOrchestrator.Tick(ut, world);
        }

        /// <summary>
        /// 1,000 random days of a route: room comes and goes at its station, the player pauses it, switches it on again, deletes
        /// it and makes it anew, warps over several launches between two shares and changes scenes. Whatever date a friend is at,
        /// the rows show him the ship that the own scenes drew then, and ships to come only while the route sends them.
        /// </summary>
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void OverAThousandDays_AFriendSeesTheShipsThatLeft(int seed)
        {
            var random = new Random(seed);
            var drawn = new List<KeyValuePair<double, double>>();
            int held = 0, pauses = 0, deletes = 0, texts = 0, waits = 0;
            string text = "";
            Create();
            for (int day = 0; day < 1000; day++)
            {
                double until = now + random.NextDouble() * (random.Next(8) == 0 ? 12 : 2) * Every;
                // The own game ticks once a second or, in fast warp, once for some launches.
                while (now < until)
                {
                    double next = double.PositiveInfinity;
                    if (route != null)
                        next = route.LoopAnchorUT + (Math.Floor((now - route.LoopAnchorUT) / Every) + 1.0) * Every;
                    double step = Math.Min(until, now + 90.0);
                    // At a launch it looks a moment ahead.
                    if (now < next - 1.0 && step > next - 1.0)
                        step = next - 1.0;
                    else if (now < next && step > next)
                        step = next;
                    Tick(step);
                    drawn.Add(new KeyValuePair<double, double>(now, Drawn()));
                    if (route != null && now == next && double.IsNaN(Drawn()))
                        held++;
                    if (random.Next(6) == 0)
                        world[B] = random.Next(2) == 0 ? 1000.0 : 0.0;
                }
                // The game looks once a second of the player's own time: nothing he presses comes before that.
                Share();
                // At the very date of what he does both are true.
                drawn.RemoveAt(drawn.Count - 1);
                switch (random.Next(14))
                {
                    case 0:
                        if (route != null && RouteOrchestrator.TryPause(route, now)) pauses++;
                        break;
                    case 1:
                    case 2:
                        if (route != null && RouteOrchestrator.TryActivate(route, now)) sceneSince = now;
                        break;
                    case 3:
                        if (route != null && random.Next(3) == 0)
                        {
                            RouteStore.RemoveRoute(route.Id);
                            route = null;
                            deletes++;
                        }
                        break;
                    case 4:
                        sceneSince = now;
                        break;
                    default:
                        if (route == null && random.Next(3) == 0) Create();
                        break;
                }
                Share();
                string after = StandingCodec.LoopsText(rows);
                texts += after != text ? 1 : 0;
                text = after;
                Share();
                Assert.Equal(text, StandingCodec.LoopsText(rows));

                bool sends = route != null && RouteDepartures.SendsOn(route, now);
                Assert.InRange(Ahead, sends ? LoopLaunches.FewAhead + 1 : 0, sends ? LoopLaunches.MostAhead : 0);
                waits += route != null && RouteStatusPolicy.GhostDriving(route.Status) && !sends ? 1 : 0;
                double oldest = now - 38 * Every;
                drawn.RemoveAll(d => d.Key < oldest);
                foreach (KeyValuePair<double, double> d in drawn)
                    // The scene has a ship from the tick after its launch on.
                    if (!d.Value.Equals(Told(d.Key)) && d.Key != Told(d.Key))
                        Assert.True(false, "seed " + seed + " day " + day + " now " + now + ": at " + d.Key + " drawn " + d.Value + " told " + Told(d.Key) + "\n" + string.Join(" ", rows.Select(r => r.FromUT + ".." + r.UntilUT + "[" + string.Join(",", r.Launches.Select(l => l.UT)) + "]")));
            }
            output.WriteLine("held=" + held + " pauses=" + pauses + " deletes=" + deletes + " waits=" + waits + " standings=" + texts + " rows=" + rows.Count);
            Assert.True(held > 100 && pauses > 20 && deletes > 5 && waits > 50, "too little happened");
        }

        [Fact]
        public void ALaunchThatStayedHome_IsTakenBack_AndNoneIsToldUntilOneLeaves()
        {
            Create();
            Tick(1000.0);
            Share();
            Assert.Equal(12, Ahead);
            // Full: the ship of 2000 stays home.
            Tick(1350.0);
            world[B] = 1000.0;
            Tick(1500.0);
            Share();
            Assert.Equal(new[] { 1000.0 }, rows.Single().Launches.Select(l => l.UT));
            Assert.Null(rows[0].UntilUT);
            string text = StandingCodec.LoopsText(rows);
            foreach (double ut in new[] { 1700.0, 2000.0, 2300.0, 2500.0 })
            {
                Tick(ut);
                Share();
                Assert.Equal(text, StandingCodec.LoopsText(rows));
            }
            world[B] = 0.0;
            Tick(3000.0);
            Share();
            Assert.Equal(new[] { 1000.0, 3000.0, 3500.0 }, rows.Single().Launches.Take(3).Select(l => l.UT));
            Assert.Equal(12, Ahead);
        }

        [Fact]
        public void APausedRoute_EndsItsRow_AndASwitchedOnOneBeginsAnother()
        {
            Create();
            Tick(1000.0);
            Tick(1600.0);
            Share();
            Assert.True(RouteOrchestrator.TryPause(route, 1600.0));
            Share();
            Assert.Equal(1600.0, rows.Single().UntilUT);
            Assert.Equal(new[] { 1000.0, 1500.0 }, rows[0].Launches.Select(l => l.UT));
            now = 5000.0;
            Assert.True(RouteOrchestrator.TryActivate(route, now));
            sceneSince = now;
            Tick(5001.0);
            Share();
            Assert.Equal(2, rows.Count);
            Assert.Equal(5000.0, rows[1].FromUT);
            RouteStore.RemoveRoute(route.Id);
            route = null;
            now = 5100.0;
            Share();
            Assert.Equal(5100.0, rows[1].UntilUT);
        }

        /// <summary>"Send once", and a pause that waits for a run to end: the ship under way is the last one that is known.</summary>
        [Fact]
        public void BeforeAPause_NoShipToComeIsTold()
        {
            Create();
            Tick(1000.0);
            Share();
            route.PauseAfterCurrentCycle = true;
            Share();
            Assert.Equal(new[] { 1000.0 }, rows.Single().Launches.Select(l => l.UT));
            Assert.Null(rows[0].UntilUT);
        }

        /// <summary>A launch that stayed home in a time that was rewound can leave this time.</summary>
        [Fact]
        public void AfterARewind_TheLaunchIsJudgedAnew()
        {
            Create();
            Tick(1000.0);
            Tick(1350.0);
            world[B] = 1000.0;
            Tick(1500.0);
            Tick(1600.0);
            Assert.Contains(RouteDepartures.StayedHome(route, now), h => h.LaunchUT == 1500.0);
            Assert.DoesNotContain(RouteDepartures.StayedHome(route, 1400.0), h => h.LaunchUT == 1500.0);
            route.ClearLaunchChecks(1400.0);
            world[B] = 0.0;
            Tick(1500.0);
            Assert.Empty(RouteDepartures.StayedHome(route, now));
        }

        /// <summary>A jump over months at a full station: all launches that were told ahead stayed home, however many followed.</summary>
        [Theory]
        [InlineData(50)]
        [InlineData(130)]
        [InlineData(1000)]
        public void ALongJump_TakesBackEveryLaunchThatWasToldAhead(int launches)
        {
            Create();
            Tick(1000.0);
            Share();
            Assert.Equal(12, Ahead);
            world[B] = 1000.0;
            RouteOrchestrator.NoteTimeJump("test", now, 1000.0 + launches * Every);
            // A few ticks at one date, as many as the catch-up needs.
            for (int tick = 0; tick < 20; tick++)
                Tick(1000.0 + launches * Every);
            Share();
            Assert.Equal(new[] { 1000.0 }, rows.Single().Launches.Select(l => l.UT));
            Assert.Single(route.LaunchesHomeToTell);
        }

        /// <summary>Rewound into the middle of the launches that stayed home: the ones before it still did.</summary>
        [Fact]
        public void ARewindIntoLaunchesThatStayedHome_KeepsTheEarlierOnes()
        {
            Create();
            Tick(1000.0);
            Tick(1350.0);
            world[B] = 1000.0;
            Tick(4000.0);
            Assert.Equal((1500.0, 4000.0), (route.LaunchesHomeToTell.Single().LaunchUT, route.LaunchesHomeToTell.Single().LastLaunchUT));
            route.ClearLaunchChecks(2600.0);
            world[B] = 0.0;
            Tick(3000.0);
            LaunchAtHome before = route.LaunchesHomeToTell.Single();
            Assert.Equal(1500.0, before.LaunchUT);
            Assert.InRange(before.LastLaunchUT + before.WithinSeconds, 2500.0, 2999.0);
        }

        /// <summary>The flight was a loop before a route took it over: the loop is over, though the route's first ship stays home.</summary>
        [Fact]
        public void ALoopThatBecameARoute_EndsThere()
        {
            var loop = new StandingLoop { TreeId = "tree-1", FirstUT = 100.0, EverySeconds = 400.0, StartUT = 1000.0, FromUT = 100.0 };
            loop.Ships.Add(new StandingLoopShip { RecordingId = "rec-1", StartUT = 1000.0, EndUT = 1300.0 });
            rows.Add(loop);
            world[B] = 1000.0;
            Create();
            Tick(1000.0);
            Share();
            Assert.Equal(1000.0, rows.Single().UntilUT);
        }

        [Fact]
        public void OfThoseThatStayedHome_TheNewestAreKept()
        {
            Create();
            Tick(1000.0);
            // Every second one stays home.
            for (int n = 1; n < 2 * Route.MostLaunchesHomeToTell + 40; n++)
            {
                world[B] = n % 2 == 0 ? 0.0 : 1000.0;
                Tick(1000.0 + n * Every);
            }
            Assert.Equal(Route.MostLaunchesHomeToTell, route.LaunchesHomeToTell.Count);
            Assert.Equal(1000.0 + (2 * Route.MostLaunchesHomeToTell + 39) * Every, route.LaunchesHomeToTell.Last().LaunchUT);
        }
    }
}
