using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A flight that docks more than once round a moon and its planet, when the player pushes, moves or loses its stations:
    /// a ship that has left flies on as it left, and the launches to come meet the stations where they are then. A loop never
    /// stops for a station that is gone, a route waits for it.
    /// </summary>
    [Collection("Sequential")]
    public class MovedStationsOfAMoonTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public MovedStationsOfAMoonTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private LoopFlight Play(string name, bool route)
        {
            LoopFlight l = ForgedFlights.Play(world, name, route);
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.IsAssignableFrom<LowOrbitMeeting>(l.Unit.RelaunchSchedule?.LadderGrid);
            return l;
        }

        private static string LaunchesOf(LoopFlight f, int count = 4)
            => string.Join(" ", LaunchTable.First(f.Unit, count).Select(l => l.UT.ToString("F1", IC)));

        private static string WaitsOf(LoopFlight f, long cycle)
        {
            Assert.True(f.Unit.RelaunchSchedule.TryGetLadderLaunch(cycle, out LadderLaunch launch));
            return string.Format(IC, "{0:F3} circles {1:F3} then {2}", launch.LaunchUT, launch.Circling?.Seconds ?? 0.0,
                string.Join(" ", (launch.Later ?? new LadderWait[0]).Select(w => w.ToString())));
        }

        // catches: a ship that jumps or waits anew because a station was pushed while it was under way, and later launches still
        // aimed at where the station was.
        [Theory]
        [InlineData("kerbin-ground-minmus-station-base-station-home", 0.3, 900.0)]
        [InlineData("kerbin-ground-minmus-station-base-station-home", 0.8, -600.0)]
        [InlineData("kerbin-station-minmus-station-ground-and-back", 0.1, 900.0)]
        [InlineData("kerbin-station-minmus-station-ground-and-back", 0.6, 400.0)]
        [InlineData("kerbin-ground-mun-station-base-station-home", 0.5, 900.0)]
        [InlineData("mun-station-kerbin-station-and-back", 0.1, 600.0)]
        [InlineData("mun-station-kerbin-station-and-back", 0.7, -400.0)]
        [InlineData("minmus-station-kerbin-station-and-back", 0.4, 900.0)]
        [InlineData("kerbin-ground-two-stations-mun-station", 0.02, 700.0)]
        [InlineData("kerbin-ground-two-stations-mun-station", 0.6, -500.0)]
        [InlineData("mun-station-two-kerbin-stations", 0.5, 900.0)]
        public void AShipUnderWay_KeepsItsWaits_AndTheNextOnesMeetThePushedStations(string name, double share, double aheadSeconds)
        {
            LoopFlight l = Play(name, false);
            LaunchTable.Launch second = LaunchTable.First(l.Unit, 2)[1];
            string first = WaitsOf(l, 0), was = WaitsOf(l, 1);
            double now = second.UT + share * (l.Unit.SpanEndUT - l.Unit.SpanStartUT);
            l.BuildAgain(now - 10.0);
            Assert.Equal(was, WaitsOf(l, 1));

            world.PushStationsAlong(aheadSeconds);
            l.BuildAgain(now);
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.Equal(first, WaitsOf(l, 0));
            Assert.Equal(was, WaitsOf(l, 1));
            AuditResult audit = RuleAudit.Run(l, 2, LaunchTable.First(l.Unit, 3)[2].UT - 1.0);
            output.WriteLine(audit.Table());
            Assert.True(audit.Worst(LoopEventKind.Dock) < 5.0 && audit.Worst(LoopEventKind.Landing) < 5.0, audit.Table());
            Assert.True(audit.WorstEdgeFraction < 1e-3, audit.Table());
            Assert.True(audit.WorstJump < 5.0, audit.Table());
        }

        // Every ship of launch `cycle` that is drawn at that moment, by its row, on the clock that flies it then.
        private static Dictionary<string, Vector3d> ShipsOf(LoopFlight l, double liveUT, long cycle)
        {
            GhostPlaybackLogic.LoopUnit built = l.Unit;
            l.SetUnit(built.At(liveUT));
            var probe = new ReplayProbe(l);
            var at = new Dictionary<string, Vector3d>();
            var drawn = new List<ProbeGhost>();
            for (int i = 0; i < l.Committed.Count; i++)
            {
                drawn.Clear();
                probe.Member(i, liveUT, drawn, cycle);
                foreach (ProbeGhost ghost in drawn.Where(g => g.Cycle == cycle && g.Placed))
                    at[l.Committed[i].RecordingId + " round " + ghost.Body + " beside " + ghost.Beside] = ghost.Pos;
            }
            l.SetUnit(built);
            return at;
        }

        /// <summary>Built again as the game does it at that time: a route's own schedule keeps the launches that have left.</summary>
        private static void BuildAt(LoopFlight l, double ut)
        {
            if (l.Route != null) l.Mission = RouteBackingMission.BuildMission(l.Route, ut);
            l.BuildAgain(ut);
        }

        // Between the two stations of the planet the path is turned as the first one stood when the ship left it.
        // catches: a ship under way that is turned on by as much as the first station was pushed (48 to 52 km for 20 s).
        [Theory]
        [InlineData("kerbin-ground-two-stations-mun-station", false, 20.0)]
        [InlineData("kerbin-ground-two-stations-mun-station", true, -300.0)]
        [InlineData("kerbin-two-stations-mun-station", false, 20.0)]
        [InlineData("kerbin-two-stations-mun-station", true, 300.0)]
        [InlineData("mun-station-two-kerbin-stations", false, 20.0)]
        [InlineData("mun-station-two-kerbin-stations", true, -300.0)]
        public void AShipUnderWay_StaysWhereItIs_WhenTheFirstOfTwoStationsIsPushed(string name, bool route, double aheadSeconds)
        {
            LoopFlight l = Play(name, route);
            LaunchTable.Launch second = LaunchTable.First(l.Unit, 2)[1];
            double span = l.Unit.SpanEndUT - l.Unit.SpanStartUT, worst = 0.0;
            uint first = world.StationPids.First(p => world.StationBody(p) == "Kerbin");
            var seen = new HashSet<string>();
            // Closer at both ends: the way from one of the two stations to the other is short, and at home it comes after a wait.
            foreach (double share in Enumerable.Range(1, 120).Where(i => i < 10 || i >= 90 || i % 8 == 0).Select(i => 0.01 * i))
            {
                double now = second.UT + share * span;
                BuildAt(l, now - 1.0);
                Dictionary<string, Vector3d> before = ShipsOf(l, now, second.Cycle);
                world.PushStationsAlong(aheadSeconds, first);
                BuildAt(l, now);
                Dictionary<string, Vector3d> after = ShipsOf(l, now, second.Cycle);
                world.PushStationsAlong(-aheadSeconds, first);
                foreach (KeyValuePair<string, Vector3d> ship in before.Where(s => s.Key.EndsWith("beside 0", StringComparison.Ordinal)))
                {
                    double moved = after.TryGetValue(ship.Key, out Vector3d there) ? (there - ship.Value).magnitude : double.PositiveInfinity;
                    output.WriteLine(string.Format(IC, "{0:F2} {1} moved {2:F1} m", share, ship.Key, moved));
                    worst = Math.Max(worst, moved);
                    seen.Add(ship.Key);
                }
            }
            // The last kilometres to a station end at the real one, so a ship there moves a little with it.
            Assert.True(seen.Count > 2 && worst < 100.0, string.Format(IC, "{0} ships, worst {1:F1} m", seen.Count, worst));
        }

        // catches: a loop that stops, or launches at other times, when one of its stations is gone, and one drawn nowhere then.
        [Theory]
        [InlineData("kerbin-ground-minmus-station-base-station-home", "Minmus")]
        [InlineData("kerbin-station-minmus-station-ground-and-back", "Kerbin")]
        [InlineData("kerbin-station-minmus-station-ground-and-back", "Minmus")]
        [InlineData("kerbin-ground-mun-station-base-station-home", "Mun")]
        [InlineData("mun-station-kerbin-station-and-back", "Kerbin")]
        [InlineData("mun-station-kerbin-station-and-back", "Mun")]
        [InlineData("minmus-station-kerbin-station-and-back", "Kerbin")]
        [InlineData("kerbin-ground-two-stations-mun-station", "Kerbin")]
        [InlineData("kerbin-ground-two-stations-mun-station", "Mun")]
        [InlineData("mun-station-two-kerbin-stations", "Kerbin")]
        public void AStationThatIsGone_ALoopGoesOnWithout(string name, string body)
        {
            LoopFlight l = Play(name, false);
            string there = LaunchesOf(l);
            world.RemoveStation(world.StationPids.First(p => world.StationBody(p) == body));
            l.BuildAgain(l.NowUT);
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.Equal(there, LaunchesOf(l));
            AuditResult audit = RuleAudit.Run(l, 2);
            Assert.All(audit.Launches, a => Assert.Empty(a.Unplaced));
            Assert.True(audit.WorstEdgeFraction < 1e-3, audit.Table());
        }

        // catches: a supply route that sends a ship to a station that is not there, or never flies again when it is back.
        [Theory]
        [InlineData("kerbin-ground-minmus-station-base-station-home", "Minmus")]
        [InlineData("kerbin-ground-mun-station-base-station-home", "Mun")]
        [InlineData("mun-station-kerbin-station-and-back", "Kerbin")]
        [InlineData("minmus-station-kerbin-station-and-back", "Kerbin")]
        [InlineData("kerbin-ground-two-stations-mun-station", "Kerbin")]
        [InlineData("kerbin-ground-two-stations-mun-station", "Mun")]
        [InlineData("mun-station-two-kerbin-stations", "Kerbin")]
        public void ARoute_WaitsForAStationThatIsGone_AndGoesOnWhenItIsBack(string name, string body)
        {
            LoopFlight l = Play(name, true);
            string there = LaunchesOf(l);
            Assert.False(RouteStationOrbitGate.TryGetHold(l.Route, l.Mission.Id, out _, out _, out _));
            uint pid = world.StationPids.First(p => world.StationBody(p) == body);
            OrbitSegment orbit = world.StationOrbit(pid), away = orbit;
            away.semiMajorAxis *= 1.5;
            world.RemoveStation(pid);
            world.AddStation(pid, null, "moved", away);
            l.BuildAgain(l.NowUT);
            Assert.True(RouteStationOrbitGate.TryGetHold(l.Route, l.Mission.Id, out _, out _, out _));
            world.RemoveStation(pid);
            world.AddStation(pid, null, "back", orbit);
            l.BuildAgain(l.NowUT);
            Assert.False(RouteStationOrbitGate.TryGetHold(l.Route, l.Mission.Id, out _, out _, out _));
            Assert.Equal(there, LaunchesOf(l));
        }
    }
}
