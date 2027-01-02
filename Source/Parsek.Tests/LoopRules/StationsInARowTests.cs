using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights with two stations one after the other, near home or round another planet, that share an orbit, hardly ever
    /// line up, or go round on a stretched or tilted orbit (docs/dev/route-and-loop-rules.md section 12): the ship waits docked until
    /// the next one is in place. And the ship of a supply route whose station is pushed while it is on its way.</summary>
    [Collection("Sequential")]
    public class StationsInARowTests : IDisposable
    {
        private const double DaySeconds = 21600.0;
        private readonly LoopWorld world;

        public StationsInARowTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // "pad", "g:Ike" (its ground), "o:Ike:50" (two laps of an orbit there), or a station "D:Duna:100:3:0.05": its name, its body, its height in km, its tilt and its stretch.
        internal static Stop StopAt(string at)
        {
            string[] said = at.Split(':');
            double Number(int i) => said.Length > i ? double.Parse(said[i], CultureInfo.InvariantCulture) : 0.0;
            return at == "pad" ? Stop.Ground("Kerbin", -0.0972, -74.5577) : said[0] == "g" ? Stop.Ground(said[1]) : said[0] == "o" ? Stop.Orbit(said[1], Number(2) * 1e3, 2)
                : Stop.Station(said[0], said[1], Number(2) * 1e3, Number(3), Number(4));
        }

        private LoopFlight Fly(string stops, bool route)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, stops.Split(' ').Select(StopAt).ToArray());
            made.Name = stops;
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        // At Jool also: a ship that leaves a tilted station and steps 150 to 320 m out of its plane 10 s later, by what was left of its turn.
        // catches: a docked wait for the next stop that left out a station on the same orbit (1,200 to 1,500 km beside both), one that
        // waited for more than it could and launched never, and one that was read for a round and level first station alone (800 to
        // 1,030 km beside the next station, or Ike's ground).
        [Theory]
        [InlineData("pad K:Kerbin:200 L:Kerbin:200 D:Duna:100", false, 4, 950.0)]
        [InlineData("M:Mun:50 V:Mun:50:0.1 D:Duna:100", true, 4, 950.0)]
        [InlineData("pad K:Kerbin:150 M:Mun:120 D:Dres:50", false, 2, 15200.0)]
        [InlineData("pad D:Duna:100:0:0.05 E:Duna:200", false, 4, 950.0)]
        [InlineData("pad D:Duna:100:0:0.05 g:Ike", false, 4, 950.0)]
        [InlineData("pad D:Duna:100:3 I:Ike:50", true, 4, 950.0)]
        [InlineData("pad D:Duna:100:4:0.1 g:Ike", false, 4, 950.0)]
        [InlineData("pad D:Duna:100 E:Duna:200:3", false, 4, 950.0)]
        [InlineData("pad D:Duna:60 E:Duna:300:15", false, 4, 950.0)]
        [InlineData("pad D:Duna:60:15 E:Duna:300", false, 4, 950.0)]
        [InlineData("pad D:Duna:200 E:Duna:200", false, 4, 950.0)]
        [InlineData("pad o:Duna:60 D:Duna:60:15 o:Ike:50", false, 4, 950.0)]
        [InlineData("pad o:Jool:1000 D:Jool:1500:0:0.022 o:Laythe:80", false, 4, 1900.0)]
        [InlineData("pad J:Jool:300:7 L:Jool:2000", true, 4, 1900.0)]
        public void EveryStopIsMet(string stops, bool route, int launches, double mostDays)
        {
            AuditResult audit = RuleAudit.Run(Fly(stops, route), launches);
            Assert.Equal(launches, audit.Launches.Count);
            foreach (LoopEventKind kind in new[] { LoopEventKind.Liftoff, LoopEventKind.Landing, LoopEventKind.Dock, LoopEventKind.Undock })
                Assert.True(!audit.Of(kind).Any() || audit.Worst(kind) < 5.0, kind + "\n" + audit.Table());
            Assert.True(audit.WorstEdgeFraction < 0.1 && audit.WorstJump < 100.0, audit.Table());
            Assert.InRange(audit.LongestSpacing / DaySeconds, 0.0, mostDays);
        }

        // catches: the ship of a route put at another time of its flight at once, gone, or under way once more after its dock, because a station
        // it left long ago or comes to next was pushed: its launch was read off the new orbit. To Eve two ships are under way at once. On its
        // first way near home a ship has left no stop yet, and a save that looked for that one held no run.
        [Theory]
        [InlineData("M:Mun:30 K:Kerbin:200 D:Duna:60", 1, 3, -400.0, 0.1)]
        [InlineData("pad D:Duna:100:0:0.05 E:Duna:200", 1, 2, -200.0, 0.5)]
        [InlineData("pad D:Duna:100:3 I:Ike:50", 0, 2, -200.0, 0.5)]
        [InlineData("K:Kerbin:150 M:Mun:50 E:Eve:100", 1, 3, -200.0, 1.0)]
        [InlineData("K:Kerbin:150 M:Mun:50 E:Eve:100", 0, 1, 60.0, 1.0)]
        [InlineData("K:Kerbin:150 M:Mun:50 E:Eve:100", 1, 0, 60.0, 1.0)]
        [InlineData("pad K:Kerbin:150:5 E:Eve:100", 0, 2, -200.0, 0.1)]
        [InlineData("pad M:Mun:30 N:Minmus:20", 0, 0, -20000.0, 1.0)]
        public void AStationPushedWhileTheShipOfARouteIsOnItsWay_TheShipFliesOnAndEndsItsRun(
            string stops, int which, int docksOrUndocks, double after, double metersPerSecond)
        {
            LoopFlight f = Fly(stops, true);
            AuditResult audit = RuleAudit.Run(f, 2);
            AuditLaunch run = audit.Launches[1];
            double now = audit.Rows.Where(r => r.Launch == run.Cycle && (r.Event.Kind == LoopEventKind.Dock || r.Event.Kind == LoopEventKind.Undock))
                .Select(r => r.LiveUT).Where(ut => !double.IsNaN(ut)).OrderBy(ut => ut).ElementAt(docksOrUndocks) + after;
            world.ClockUT = now;
            PushedStationTests.Build(f, now);
            Vector3d was = PushedStationTests.ShipsDrawn(f, now).Values.Single();
            world.BurnStation(world.StationPids.OrderBy(pid => pid).ElementAt(which), now, metersPerSecond, 0.0, 0.0);
            PushedStationTests.Build(f, now);
            for (int loads = 0; loads < 3; loads++)
            {
                Assert.InRange((PushedStationTests.ShipsDrawn(f, now).Values.Single() - was).magnitude, 0.0, 10.0);
                Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(f.Unit.At(now), now, out double launchUT, out double endUT));
                Assert.InRange(Math.Abs(endUT - run.EndUT), 0.0, 120.0);
                // Over, and no ship of that launch is on its way again.
                Assert.False(GhostPlaybackLogic.TryGetRunUnderWay(f.Unit.At(endUT + 1.0), endUT + 1.0, out double againUT, out _) && againUT < endUT);
                f = f.Reload(now, routeTicked: true);
            }
        }

        // catches: a supply ship that is there and gone under way once more after a load, for up to 18 days: the pushed station's timing
        // ends that launch later, and the save held no run to tell that its ship had ended it.
        [Theory]
        [InlineData("pad D:Dres:30 E:Dres:50:3", 0, 2, -200.0, 1.0)]
        [InlineData("pad D:Dres:30 E:Dres:50:3", 0, 2, 60.0, 1.0)]
        [InlineData("pad D:Duna:60 E:Duna:100:3", 0, 2, 60.0, 5.0)]
        [InlineData("pad D:Duna:60 E:Duna:100:3", 0, 2, 60.0, -2.0)]
        public void AShipOfARouteThatHasEndedItsRun_StaysAwayAfterALoad(
            string stops, int which, int docksOrUndocks, double after, double metersPerSecond)
        {
            LoopFlight f = Fly(stops, true);
            AuditResult audit = RuleAudit.Run(f, 2);
            AuditLaunch run = audit.Launches[1];
            double now = audit.Rows.Where(r => r.Launch == run.Cycle && (r.Event.Kind == LoopEventKind.Dock || r.Event.Kind == LoopEventKind.Undock))
                .Select(r => r.LiveUT).Where(ut => !double.IsNaN(ut)).OrderBy(ut => ut).ElementAt(docksOrUndocks) + after;
            world.ClockUT = now;
            PushedStationTests.Build(f, now);
            world.BurnStation(world.StationPids.OrderBy(pid => pid).ElementAt(which), now, metersPerSecond, 0.0, 0.0);
            PushedStationTests.Build(f, now);
            now = Math.Max(now, run.EndUT + 30.0);
            world.ClockUT = now;
            PushedStationTests.Build(f, now);
            for (int loads = 0; loads < 3; loads++)
            {
                Assert.Empty(PushedStationTests.ShipsDrawn(f, now));
                f = f.Reload(now, routeTicked: true);
            }
        }
    }
}
