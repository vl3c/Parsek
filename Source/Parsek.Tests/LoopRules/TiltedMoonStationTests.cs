using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Stations round a moon on a tilted orbit (rules file sections 6, 7 and 16): the part of the flight at the
    /// moon is turned into the station's orbit (<c>MoonTurn.Tilts</c>). A small tilt costs no launches; from some 30 degrees
    /// on the corner at the edge of the moon's space leaves some out.</summary>
    [Collection("Sequential")]
    public class TiltedMoonStationTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public TiltedMoonStationTests(ITestOutputHelper output)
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

        // The flight as the committed one, with every station round a moon low and on an orbit tilted by `tilt` degrees.
        private LoopFlight Play(string name, double tilt, bool route)
        {
            Stop[] stops = ForgedFlights.Get(name).Stops();
            foreach (Stop s in stops.Where(s => s.Kind == StopKind.Station && s.Body != null))
            {
                s.Altitude = s.Body == "Kerbin" ? 150e3 : 20e3;
                s.IncDeg = s.Body == "Kerbin" ? 0.0 : tilt;
            }
            LoopFlight l = ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT, stops), route);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        // catches: a launch every 299 h instead of 49 h because the station's orbit is tilted by 5 degrees, a ship that
        // docks beside its station, and a jump where the turned part of the flight begins, ends or leaves the live station.
        [Theory]
        [InlineData("kerbin-ground-mun-station", 1.0, false, 12.0)]
        [InlineData("kerbin-ground-mun-station", 1.0, true, 12.0)]
        [InlineData("kerbin-ground-mun-station", 3.0, false, 12.0)]
        [InlineData("kerbin-ground-mun-station", 3.0, true, 12.0)]
        [InlineData("kerbin-ground-mun-station", 5.0, false, 12.0)]
        [InlineData("kerbin-ground-mun-station", 5.0, true, 12.0)]
        [InlineData("kerbin-ground-mun-station", 10.0, false, 12.0)]
        [InlineData("kerbin-ground-mun-station", 10.0, true, 12.0)]
        [InlineData("kerbin-ground-minmus-station", 1.0, false, 55.0)]
        [InlineData("kerbin-ground-minmus-station", 1.0, true, 55.0)]
        [InlineData("kerbin-ground-minmus-station", 3.0, false, 55.0)]
        [InlineData("kerbin-ground-minmus-station", 3.0, true, 55.0)]
        [InlineData("kerbin-ground-minmus-station", 5.0, false, 55.0)]
        [InlineData("kerbin-ground-minmus-station", 5.0, true, 55.0)]
        [InlineData("kerbin-ground-minmus-station", 10.0, false, 55.0)]
        [InlineData("kerbin-ground-minmus-station", 10.0, true, 55.0)]
        [InlineData("kerbin-ground-mun-station", 60.0, false, 45.0)]
        [InlineData("kerbin-ground-minmus-station", 30.0, true, 80.0)]
        [InlineData("kerbin-ground-minmus-station", 89.0, true, 160.0)]
        [InlineData("kerbin-station-mun-station", 5.0, false, 15.0)]
        [InlineData("kerbin-station-mun-station", 5.0, true, 15.0)]
        [InlineData("kerbin-station-minmus-station", 5.0, false, 60.0)]
        [InlineData("kerbin-station-minmus-station", 5.0, true, 60.0)]
        [InlineData("mun-station-minmus-station", 5.0, false, 150.0)]
        [InlineData("mun-station-minmus-station", 5.0, true, 150.0)]
        public void ATiltedStation_IsReachedWithoutWaitingForItsPlane(string name, double tilt, bool route, double hours)
        {
            LoopFlight l = Play(name, tilt, route);
            List<LaunchTable.Launch> launches = LaunchTable.First(l.Unit, 13);
            double mean = (launches[12].UT - launches[0].UT) / 12.0 / 3600.0;
            output.WriteLine(string.Format(IC, "every {0:F1} h", mean));
            Assert.InRange(mean, 0.0, hours);
            AuditResult audit = RuleAudit.Run(l, 3);
            // What a loop hides once its ship has docked, and how long a ship stays docked, are other rules'.
            List<RuleBreak> broken = Situations.Judge(l, audit)
                .Where(b => b.Rule != LoopRule.Parts && b.Rule != LoopRule.Seen && b.Rule != LoopRule.Wait).ToList();
            Assert.True(broken.Count == 0, string.Join("; ", broken) + "\n" + audit.Table());
        }

        /// <summary>The map shows the ship where the flight scene draws it, on both sides of the moon's edge and beside
        /// the station.</summary>
        [Theory]
        [InlineData("kerbin-ground-mun-station", 10.0)]
        [InlineData("kerbin-ground-minmus-station", 5.0)]
        [InlineData("mun-station-minmus-station", 5.0)]
        public void TheMap_ShowsTheShipWhereItFlies(string name, double tilt)
        {
            LoopFlight l = Play(name, tilt, false);
            var probe = new ReplayProbe(l);
            var seen = new Dictionary<string, int>();
            foreach (LaunchTable.Launch launch in LaunchTable.First(l.Unit, 3))
                for (int k = 1; k < 300; k++)
                {
                    double live = launch.UT + (launch.EndUT - launch.UT) * k / 300.0;
                    foreach (ProbeGhost g in probe.Flight(live).Where(g => g.Placed && g.Beside == 0u && g.Approach == StationApproachStretch.None))
                    {
                        if (!probe.Map(g.Member, live, out ProbeGhost m) || !m.Placed || m.Body != g.Body)
                            continue;
                        double off = (m.Pos - g.Pos).magnitude;
                        Assert.True(off < 20.0, string.Format(IC, "'{0}' {1:F1} m off at {2}, recorded at {3:F1}, launch at {4:F1}",
                            l.Committed[g.Member].VesselName, off, g.Body, g.ReplayUT, launch.UT));
                        seen.TryGetValue(g.Body, out int n);
                        seen[g.Body] = n + 1;
                    }
                }
            output.WriteLine(string.Join(" ", seen));
            Assert.True(seen.Count >= 2 && seen.Values.Min() > 10, string.Join(" ", seen));
        }

        // catches: a map vessel made from the recorded point, 10.9 km beside the ship of a launch whose way from the moon is turned
        // after the tilted station, and put right at its first update.
        [Fact]
        public void AMapVesselOnStateVectors_IsMadeOnThePathTheLaunchFlies()
        {
            LoopFlight l = Play("kerbin-ground-mun-station", 10.0, false);
            RuleAudit.Film film = RuleAudit.Play(l, 3);
            double worst = 0.0, beside = 0.0;
            int seen = 0;
            foreach (LaunchTable.Launch launch in LaunchTable.First(l.Unit, 3))
                foreach (int member in l.Members)
                {
                    Recording rec = l.Committed[member];
                    foreach (TrajectoryPoint recorded in rec.Points.Where(p => p.bodyName == "Mun" && !TrajectoryMath.FindOrbitSegment(rec.OrbitSegments, p.ut).HasValue))
                    {
                        if (!film.When(launch.Cycle, recorded.ut, out double live, out _) || !film.Where(launch.Cycle, live, out ProbeGhost ship)
                            || ship.Member != member || ship.Beside != 0u || Math.Abs(ship.ReplayUT - recorded.ut) > 1e-3)
                            continue;
                        TrajectoryPoint point = recorded;
                        IPlaybackTrajectory path = GhostMapPresence.DrawnStateVectorPath(
                            l.Units, member, rec, GhostMapPresence.TrackingStationGhostSource.StateVector, live, recorded.ut + 1e-6, ref point);
                        Assert.Equal(rec.RecordingId, path.RecordingId);
                        double Off(TrajectoryPoint p) => (world.SurfacePos("Mun", p.latitude, p.longitude, p.altitude, live) - ship.Pos).magnitude;
                        worst = Math.Max(worst, Off(point));
                        beside = Math.Max(beside, Off(recorded));
                        seen++;
                        // From an orbit nothing is read here.
                        point = recorded;
                        Assert.Same(rec, GhostMapPresence.DrawnStateVectorPath(
                            l.Units, member, rec, GhostMapPresence.TrackingStationGhostSource.Segment, live, recorded.ut, ref point));
                        Assert.Equal(recorded.longitude, point.longitude);
                    }
                }
            string said = string.Format(IC, "{0} points, {1:F1} m off at most, as recorded {2:F0} m", seen, worst, beside);
            output.WriteLine(said);
            Assert.True(seen > 5 && worst < 50.0 && beside > 5000.0, said);
        }

        /// <summary>Only the launches that need it turn their part of the flight there: of a level station none does.</summary>
        [Theory]
        [InlineData(0.0, false)]
        [InlineData(5.0, true)]
        public void OnlyATiltedStation_NeedsTheTurnIntoItsOrbit(double tilt, bool turned)
        {
            LoopFlight l = Play("kerbin-ground-mun-station", tilt, false);
            MoonTurn moon = ((LowOrbitMeeting)l.Unit.RelaunchSchedule.LadderGrid).Moon;
            Assert.Equal(turned, LaunchTable.First(l.Unit, 8).Any(launch =>
                l.Unit.Launches.TryGetAimedLaunch(launch.Cycle, out _, out MoonLaunch flown) && moon.TiltsOf(flown) != null));
        }
    }
}
