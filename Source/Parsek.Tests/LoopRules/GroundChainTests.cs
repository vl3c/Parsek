using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Supply routes that take off from the ground and dock at one station after another: the launch
    /// waits for the first station's pass, every later dock waits at the station before it
    /// (docs/dev/route-and-loop-rules.md sections 2 and 4), the flight turned with the planet all the
    /// way. On made-up flights, played through the product and measured by <see cref="RuleAudit"/>.
    /// </summary>
    [Collection("Sequential")]
    public class GroundChainTests : IDisposable
    {
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public GroundChainTests()
        {
            ParsekLog.ResetTestOverrides(); // a class before this one may have used up a rate-limited line
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static Stop Pad() => Stop.Ground("Kerbin", -0.0972, -74.5577);

        // Station A at 150 km, B at 400, C at 700, D at 1000; every orbit tilted by `inc`.
        private static Stop[] Shape(string way, double inc)
            => way.Select((c, i) => c == 'g' ? Pad()
                : way.IndexOf(c) < i ? Stop.Again(c.ToString())
                : Stop.Station(c.ToString(), "Kerbin", c == 'a' ? 150e3 : c == 'b' ? 400e3 : c == 'c' ? 700e3 : 1000e3, inc)).ToArray();

        private LoopFlight Route(string way, double inc = double.NaN)
        {
            LoopFlight route = Loop(way, inc).AsRoute();
            Assert.Null(route.Refusal);
            return route;
        }

        private LoopFlight Loop(string way, double inc)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, Shape(way, inc));
            f.PutInStore();
            f.AddStationsTo(world);
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            return LoopFlight.FromStore(world, "ground chain");
        }

        private static List<uint> Stations(AuditResult r)
            => r.Events.Where(e => e.Kind == LoopEventKind.Dock).Select(e => e.StationPid).ToList();

        // catches: a run timed to its first two docks alone, the ship then docking at the next stations up to
        // 3,000 km from them; and one that comes back to a station it was at (gaba, abca, abcb, abac) flown
        // without a wait for the station between, or with one that leaves the first station behind.
        [Theory]
        [InlineData("gab", double.NaN)]
        [InlineData("gab", 180.0)]
        [InlineData("gab", 3.0)]
        [InlineData("gabc", double.NaN)]
        [InlineData("gabcd", 3.0)]
        [InlineData("abc", double.NaN)]
        [InlineData("abcd", double.NaN)]
        [InlineData("gaba", double.NaN)]
        [InlineData("gabca", double.NaN)]
        [InlineData("abca", double.NaN)]
        [InlineData("abcb", double.NaN)]
        [InlineData("abac", double.NaN)]
        [InlineData("abcda", double.NaN)]
        [InlineData("abcba", double.NaN)]
        [InlineData("abacba", double.NaN)]
        [InlineData("abab", double.NaN)]
        [InlineData("ababa", double.NaN)]
        [InlineData("gabab", double.NaN)]
        [InlineData("gabaca", double.NaN)]
        public void EveryDock_IsAtItsStation(string way, double inc)
        {
            LoopFlight f = Route(way, inc);
            List<uint> docks = AssertEveryDockIsMet(way.Length - 1, f);
            Assert.False(double.IsNaN(f.Mission.RouteNextDockUT));
            if (way[0] == 'g')
                Assert.Contains(log, l => l.Contains("turns with Kerbin")
                    && (l.Contains(" next=[" + docks[1] + " every=") || l.Contains(" from the ground and on from station to station")));
        }

        // The same flights as looped missions, which wait docked at every station too. One that starts in space
        // begins with its dock at the first station.
        [Theory]
        [InlineData("gabc")]
        [InlineData("abcd")]
        [InlineData("gaba")]
        [InlineData("abca")]
        [InlineData("abcb")]
        [InlineData("abac")]
        [InlineData("abcba")]
        [InlineData("abab")]
        [InlineData("ababa")]
        [InlineData("gabab")]
        [InlineData("gabaca")]
        public void EveryDockOfALoop_IsAtItsStation(string way) => AssertEveryDockIsMet(way.Count(c => c != 'g'), Loop(way, double.NaN).Loop());

        private static List<uint> AssertEveryDockIsMet(int count, LoopFlight f)
        {
            AuditResult audit = RuleAudit.Run(f, 4);
            List<uint> docks = Stations(audit);
            Assert.Equal(count, docks.Count);
            Assert.Equal(4, audit.Launches.Count);
            // Up to its tolerance too early a run ends before the dock (todo ROUTE-ENDS-BEFORE-ITS-DOCK).
            foreach (AuditRow row in audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Dock))
                Assert.True(row.ShortSeconds > 0.0 ? row.ShortSeconds < 30.0 && row.MissMeters < 1000.0 : row.MissMeters < 1.0, audit.Table());
            Assert.All(audit.Of(LoopEventKind.Liftoff), r => Assert.True(r.MissMeters < 1.0, audit.Table()));
            // A ship that docks early hides there and then: up to 30 s before the dock, and the docked time after it.
            Assert.All(audit.Launches, l => Assert.False(l.OutOfOrder || l.Unplaced.Count > 0
                || l.Missing.Any(m => m.To - m.From > (audit.Rows.Any(r => r.Launch == l.Cycle && r.ShortSeconds > 0.0
                    && r.Event.UT >= m.From && r.Event.UT <= m.To) ? 630.0 : 30.0)), audit.Table()));
            return docks;
        }

        // catches: a tilted station met half a turn of the planet on, where it crosses the very point of
        // the meeting the other way (north, the ship southward): in place and in time, with a step of
        // 199 m when the ship took on its way.
        [Theory]
        [InlineData(5.0)]
        [InlineData(30.0)]
        [InlineData(150.0)]
        public void ATiltedStation_IsNotMetOnItsOtherPass(double inc)
        {
            LoopFlight f = Route("ga", inc);
            AuditResult audit = RuleAudit.Run(f, 5);
            Assert.Equal(5, audit.Launches.Count);
            Assert.True(audit.Worst(LoopEventKind.Dock) < 1.0, audit.Table());
            Assert.True(audit.WorstJump < 25.0, audit.Table());
        }

        // catches: a next station that is gone left out, the ship then flying to where it was; and a
        // chain that does not find its launches again.
        [Fact]
        public void WithTheNextStationGone_NoRunLeaves()
        {
            // On nearly one lap, so the route keeps the turn of its launch.
            LoopFlight f = NextStationGone(new[] { Pad(), Stop.Station("a", "Kerbin", 417e3), Stop.Station("b", "Kerbin", 362e3) }, out ForgedFlight made);
            MissionRelaunchSchedule schedule = f.Unit.RelaunchSchedule;
            Assert.True(schedule.IsPendingNoLaunch);
            Assert.False(schedule.TryGetLadderLaunch(0, out _));
            Assert.Contains(log, l => l.Contains("no launch: the next station is not met"));
            Assert.Contains(log, l => l.Contains("turns with Kerbin") && l.Contains("not met: NotMatched"));

            made.AddStationsTo(world);
            Assert.False(LoopFlight.FromStore(world, "ground chain").AsRoute().Unit.RelaunchSchedule.IsPendingNoLaunch);
        }

        // catches: a route turned at each station that is timed another way while the next one is gone, or that does not wait for it.
        [Fact]
        public void WithTheNextStationGone_ARouteTurnedAtEach_HoldsAndKeepsItsLaunches()
        {
            LoopFlight f = NextStationGone(Shape("gab", double.NaN), out ForgedFlight made);
            Assert.True(RouteStationOrbitGate.TryGetBlock(f.Route, RouteBackingMission.MissionIdFor(f.Route), out _, out StationLoopReading held));
            Assert.Equal(made.Stations[1].Pid, held.StationPid);
            double[] away = LaunchTable.First(f.Unit, 4).Select(l => l.UT).ToArray();

            made.AddStationsTo(world);
            LoopFlight back = LoopFlight.FromStore(world, "ground chain").AsRoute();
            Assert.False(RouteStationOrbitGate.TryGetBlock(back.Route, RouteBackingMission.MissionIdFor(back.Route), out _, out _));
            Assert.Equal(LaunchTable.First(back.Unit, 4).Select(l => l.UT), away);
        }

        private LoopFlight NextStationGone(Stop[] stops, out ForgedFlight made)
        {
            made = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            made.PutInStore();
            made.AddStationsTo(world);
            world.RemoveStation(made.Stations[1].Pid);
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            return LoopFlight.FromStore(world, "ground chain").AsRoute();
        }

        // catches: a fourth or fifth place that is gone left unread, so that the route flies its cargo to nobody;
        // and one that comes back and still holds it.
        [Theory]
        [InlineData("gabc", 2)]
        [InlineData("abcd", 2)]
        [InlineData("abcd", 3)]
        [InlineData("abcda", 2)]
        [InlineData("abcba", 2)]
        public void WithAFurtherStationGone_TheRouteHolds(string way, int gone)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Shape(way, double.NaN));
            made.PutInStore();
            made.AddStationsTo(world);
            uint pid = made.Stations[gone].Pid;
            LoopFlight f = LoopFlight.FromStore(world, "ground chain").AsRoute();
            Assert.Null(f.Refusal);
            Assert.False(RouteStationOrbitGate.TryGetBlock(f.Route, RouteBackingMission.MissionIdFor(f.Route), out _, out _));
            string there = SignatureOf(f);

            world.RemoveStation(pid);
            Assert.NotEqual(there, SignatureOf(f));
            MissionLoopUnitBuilder.Build(new List<Mission> { f.Mission }, f.Trees, f.Committed, 30.0, world.Bodies);
            Assert.True(RouteStationOrbitGate.TryGetBlock(f.Route, RouteBackingMission.MissionIdFor(f.Route), out int stop, out StationLoopReading held));
            Assert.Equal(pid, held.StationPid);
            Assert.Equal(pid, f.Route.Stops[stop].Endpoint.VesselPersistentId);

            made.AddStationsTo(world);
            MissionLoopUnitBuilder.Build(new List<Mission> { f.Mission }, f.Trees, f.Committed, 30.0, world.Bodies);
            Assert.False(RouteStationOrbitGate.TryGetBlock(f.Route, RouteBackingMission.MissionIdFor(f.Route), out _, out _));
        }

        private string SignatureOf(LoopFlight f)
            => MissionLoopUnitBuilder.BuildSignature(new List<Mission> { f.Mission }, f.Trees, f.Committed, 30.0, world.Bodies);

        // catches: a save made while the run waits that forgets how long, or announces another next run.
        [Theory]
        [InlineData("gab")]
        [InlineData("gabc")]
        [InlineData("abcd")]
        [InlineData("abcda")]
        public void ASaveDuringARun_KeepsItsWaits_AndTheNextLaunch(string way)
        {
            LoopFlight f = Route(way);
            MissionRelaunchSchedule before = f.Unit.RelaunchSchedule;
            Assert.True(before.TryGetLadderLaunch(0, out LadderLaunch first));
            Assert.True(before.TryGetLadderLaunch(1, out LadderLaunch second));
            Assert.True(before.LadderExtraSeconds(0) > 0.0);
            double now = first.LaunchUT + 1500.0;
            Assert.True(RouteOrchestrator.RecordLadderBase(f.Route, before, now));
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(f.Route, node);
            Route loaded = RouteCodec.DeserializeFrom(node);

            StationLaunchCommitment.ResetForLoad();
            Mission mission;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
            try { mission = RouteBackingMission.BuildMission(loaded, now); }
            finally { RouteOrchestrator.LoopUnitBodyInfoForTesting = null; }
            GhostPlaybackLogic.LoopUnitSet units = MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, f.Trees, f.Committed, 30.0, world.Bodies, ParsekSettings.LandingBodyAlignmentMode);
            MissionRelaunchSchedule after = units.UnitsByOwner.Values.Single().RelaunchSchedule;
            string Say(LadderLaunch l) => l.Cycle + "@" + l.LaunchUT + " " + l.Source + " " + string.Join(",", (l.Later ?? new LadderWait[0]).Select(w => w.ToString()));
            string both = string.Join("\n", new[] { before, after }.Select(x => string.Join(" | ", new long[] { 0, 1 }.Select(c =>
                x.TryGetLadderLaunch(c, out LadderLaunch l) ? Say(l) + " +" + x.LadderExtraSeconds(c) : "none"))));
            Assert.True(after.TryGetLadderLaunch(0, out LadderLaunch firstAgain), both);
            Assert.Equal(first.LaunchUT, firstAgain.LaunchUT, 6);
            Assert.True(StationLadder.SameWaits(first.Later, firstAgain.Later), both);
            Assert.Equal(before.LadderExtraSeconds(0), after.LadderExtraSeconds(0), 6);
            Assert.True(after.TryGetLadderLaunch(1, out LadderLaunch secondAgain), both);
            Assert.Equal(second.LaunchUT, secondAgain.LaunchUT, 6);
            Assert.True(StationLadder.SameWaits(second.Later, secondAgain.Later), both);
            Assert.Equal(before.LadderExtraSeconds(1), after.LadderExtraSeconds(1), 6);
        }
    }
}
