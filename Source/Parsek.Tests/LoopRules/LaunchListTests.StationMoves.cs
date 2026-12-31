using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    // A station that is moved while a route's ship is on its way (docs/dev/route-and-loop-rules.md, section 6): in its owner's game
    // that ship flies on along the path it left on, to its next dock, and so does the one a friend sees.
    public partial class LaunchListTests
    {
        // catches: a friend told the new path of a ship that has left, which jumps there on his screen.
        [Theory]
        [InlineData("mun-station-minmus-station", 0, 60.0, 0.4)]
        [InlineData("mun-station-minmus-station", 1, 60.0, 0.02)]
        [InlineData("mun-station-minmus-station", 1, 60.0, 0.4)]
        [InlineData("mun-station-minmus-station", 1, -100.0, 0.9)]
        [InlineData("minmus-station-mun-station", 1, 60.0, 0.4)]
        [InlineData("minmus-station-mun-base", 0, 60.0, 0.3)]
        [InlineData("laythe-base-vall-station", 0, 60.0, 0.5)]
        [InlineData("mun-minmus-stations-and-home", 1, 60.0, 0.4)]
        public void WhenAStationMoves_AFriendSeesTheShipOnItsWayFlyOn_AsItsOwnerDoes(string name, int which, double degrees, double share)
            => InASave(name, () =>
            {
                FlyRoute(name);
                Share(flight.NowUT);
                double left = rows.Single().Launches[1].UT;
                Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(UnitOf(0), left + 1.0, out _, out double endUT));
                double now = left + share * (endUT - left);
                BuildAt(now);
                Share(now);

                world.DriftStation(world.StationPids.Where(p => !world.StationOnSurface(p)).ElementAt(which), degrees);
                BuildAt(now + 5.0);
                GhostPlaybackLogic.EarlierLoopRun onItsWay = UnitOf(0).ShipOnItsWay;
                Assert.NotNull(onItsWay);
                Share(now + 5.0);
                Assert.DoesNotContain(log, l => l.Contains("launch left out"));
                Drawn drawn = new Drawn();
                StandingLoop loop = ThroughAFile(out _).Single(r => !r.UntilUT.HasValue);
                loop.Launches.RemoveAll(l => l.UT < left - 1.0);
                Assert.Equal(left, loop.Launches[0].UT, 3);
                FlyBeside(name, loop, new Dictionary<string, RivalFlight>(), drawn);
                output.WriteLine(name + " places=" + drawn.Places + " worst=" + drawn.Worst + " onMap=" + drawn.WorstOnMap + " until=" + (onItsWay.UntilUT - left) + " of " + (endUT - left) + " " + drawn.Where);
                Assert.True(drawn.Places >= DrawnLaunches * DrawnDates / 2, "only " + drawn.Places + " places compared");
                Assert.True(drawn.Worst <= Within(name) && drawn.WorstOnMap <= WithinOnMap(name), drawn.Worst + " m, on the map " + drawn.WorstOnMap + " m (" + drawn.WhereOnMap + "): " + drawn.Where);

                // Built again on the way, it is told the same.
                List<string> was = PartsOf(left);
                BuildAt(now + 10.0);
                Share(now + 10.0);
                Assert.Equal(was, PartsOf(left));
            });

        // catches: a friend told the way to a station as it was before a push, or the launches of before it where the route flies
        // others now. The ship under way flies on, as its owner's does.
        [Theory]
        [InlineData("kerbin-ground-two-stations", 0, 600.0)]
        [InlineData("kerbin-three-stations", 1, 600.0)]
        [InlineData("kerbin-three-stations", 2, -600.0)]
        [InlineData("mun-two-stations", 1, 600.0)]
        [InlineData("kerbin-two-stations-mun-station", 1, 200.0)]
        // By about 5 m/s, which a route always follows since 2026-12-30.
        [InlineData("kerbin-ground-two-stations", 0, 3000.0)]
        [InlineData("kerbin-three-stations", 1, 3000.0)]
        [InlineData("kerbin-three-stations", 2, -3000.0)]
        [InlineData("mun-two-stations", 1, 3000.0)]
        // Farther, as far as the ship's last coast reaches: aimed there at a later dock too, or slid over in the last minutes.
        [InlineData("kerbin-ground-two-stations", 0, 10000.0)]
        [InlineData("kerbin-ground-two-stations", 1, 15000.0)]
        [InlineData("kerbin-three-stations", 1, 15000.0)]
        [InlineData("kerbin-three-stations", 2, 28000.0)]
        [InlineData("kerbin-two-stations-mun-station", 1, 15000.0)]
        public void WhenAStationIsPushed_AFriendIsToldWhatItsOwnerSees(string name, int which, double metres)
            => InASave(name, () =>
            {
                FlyRoute(name);
                Share(flight.NowUT);
                double left = rows.Single().Launches[1].UT;
                Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(UnitOf(0), left + 1.0, out _, out double endUT));
                double now = left + 0.1 * (endUT - left);
                BuildAt(now);
                Share(now);

                PushStation(world.StationPids.Where(p => !world.StationOnSurface(p)).ElementAt(which), metres, now);
                BuildAt(now + 5.0);
                Share(now + 5.0);
                var planned = new HashSet<double>(LaunchTable.First(UnitOf(0), 40).Select(l => System.Math.Round(l.UT, 2)));
                Assert.All(rows.SelectMany(r => r.Launches).Where(l => l.UT > now + 5.0), l => Assert.Contains(System.Math.Round(l.UT, 2), planned));
                StandingLoop loop = ThroughAFile(out _).Single(r => !r.UntilUT.HasValue);
                loop.Launches.RemoveAll(l => l.UT < left - 1.0);
                Assert.InRange(System.Math.Abs(loop.Launches[0].UT - left), 0.0, 1.0);
                var drawn = new Drawn();
                FlyBeside(name, loop, new Dictionary<string, RivalFlight>(), drawn);
                List<StandingLoopBeside> slides = loop.Launches.SelectMany(l => loop.LoopWays[l.Way].Ships).SelectMany(x => x.Besides).Where(b => b.SlidesFromUT.HasValue).ToList();
                output.WriteLine(name + " slides over=" + slides.Count(b => !b.SlidesBack) + " back=" + slides.Count(b => b.SlidesBack));
                output.WriteLine(name + " places=" + drawn.Places + " worst=" + drawn.Worst + " onMap=" + drawn.WorstOnMap + " " + drawn.Where);
                Assert.True(drawn.Places >= DrawnLaunches * DrawnDates / 2, "only " + drawn.Places + " places compared");
                // One that has slid back to its own path waits there on an orbit, as far beside it as its last sample was (Within).
                Assert.True(drawn.Worst <= (slides.Count > 0 ? 1.5 : Within(name)) && drawn.WorstOnMap <= WithinOnMap(name), drawn.Worst + " m, on the map " + drawn.WorstOnMap + " m (" + drawn.WhereOnMap + "): " + drawn.Where);
            });

        // catches: a loop that is told no more while it finishes the run it was flying when its station was pushed: that ship was gone
        // from a rival's game until its trip was over, and so were the launches after it.
        [Theory]
        [InlineData("kerbin-ground-mun-station", 0.5)]
        [InlineData("kerbin-ground-two-stations", 0.1)]
        [InlineData("kerbin-ground-two-stations", 0.5)]
        [InlineData("kerbin-ground-station-mun-station", 0.5)]
        [InlineData("kerbin-ground-synchronous-station", 0.5)]
        [InlineData("kerbin-two-stations", 0.5)]
        public void WhenTheStationsOfALoopArePushed_ItsShipOnItsWayAndTheNextOnesAreTold(string name, double part)
            => InASave(name, () =>
            {
                asRoute = false;
                Fly(name);
                Share(flight.NowUT);
                double left = rows.Single().Launches[1].UT;
                Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(UnitOf(0), left + 1.0, out _, out double endUT));
                double now = world.ClockUT = left + part * (endUT - left);
                At(Set(), now);
                Share(now);
                Assert.True(rows.Single().Launches.Count > 1);

                foreach (uint pid in world.StationPids.Where(p => !world.StationOnSurface(p)).ToList())
                {
                    OrbitSegment o = world.StationOrbit(pid);
                    world.BurnStation(pid, now, System.Math.Min(4.5, 0.045 * System.Math.Sqrt(world[o.bodyName].gravParameter / o.semiMajorAxis)), 0.0, 0.0);
                }
                world.ClockUT = now + 5.0;
                At(Set(), now + 5.0);
                GhostPlaybackLogic.LoopUnit unit = UnitOf(0);
                output.WriteLine(name + " finishes until " + (unit.EarlierRun?.UntilUT - left) + " of " + (endUT - left));
                Share(now + 5.0);
                Assert.DoesNotContain(log, l => l.Contains("loop not shared"));
                StandingLoop loop = ThroughAFile(out _).Single(r => !r.UntilUT.HasValue);
                loop.Launches.RemoveAll(l => l.UT < left - 1.0);
                Assert.InRange(System.Math.Abs(loop.Launches[0].UT - left), 0.0, 0.1);
                var planned = new HashSet<double>(LaunchTable.First(unit, 40).Select(l => System.Math.Round(l.UT, 2)));
                Assert.All(loop.Launches.Skip(1), l => Assert.Contains(System.Math.Round(l.UT, 2), planned));
                Assert.True(loop.Launches.Count >= DrawnLaunches, "only " + loop.Launches.Count + " launches told");
                var drawn = new Drawn();
                FlyBeside(name, loop, new Dictionary<string, RivalFlight>(), drawn);
                output.WriteLine(name + " places=" + drawn.Places + " worst=" + drawn.Worst + " onMap=" + drawn.WorstOnMap + " " + drawn.Where);
                Assert.True(drawn.Places >= DrawnLaunches * DrawnDates / 2, "only " + drawn.Places + " places compared");
                // What the ship left on an orbit goes by the loop's new launches once the run is over: 1.9 m beside in one flight.
                Assert.True(drawn.Worst <= 2.5 && drawn.WorstOnMap <= WithinOnMap(name), drawn.Worst + " m, on the map " + drawn.WorstOnMap + " m (" + drawn.WhereOnMap + "): " + drawn.Where);

                // Looked at again on the way, and once the run is over, it stays the same.
                List<double> was = rows.Single(r => !r.UntilUT.HasValue).Launches.Select(l => l.UT).ToList();
                Share(now + 10.0);
                Share(endUT + 5.0);
                Assert.Equal(was, rows.Single(r => !r.UntilUT.HasValue).Launches.Select(l => l.UT).Take(was.Count));
            });

        // Its orbit is as much wider from ut on, and it is where it was then.
        private void PushStation(uint pid, double metres, double ut)
        {
            OrbitSegment orbit = world.StationOrbit(pid);
            orbit.meanAnomalyAtEpoch = (orbit.meanAnomalyAtEpoch
                + System.Math.Sqrt(world[orbit.bodyName].gravParameter / System.Math.Pow(orbit.semiMajorAxis, 3)) * (ut - orbit.epoch)) % (2.0 * System.Math.PI);
            orbit.epoch = ut;
            orbit.semiMajorAxis += metres;
            world.RemoveStation(pid);
            world.AddStation(pid, null, "pushed", orbit);
        }

        private void BuildAt(double ut)
        {
            flight.Mission = RouteBackingMission.BuildMission(flight.Route, ut);
            At(Set(), ut);
        }

        private List<string> PartsOf(double launchUT)
        {
            StandingLoop loop = rows.Single(r => !r.UntilUT.HasValue);
            return loop.LoopWays[loop.Launches.Single(l => System.Math.Abs(l.UT - launchUT) < 1.0).Way].Ships.SelectMany(s => s.Parts.Select(p => s.RecordingId + " " + p.AfterSeconds.ToString("F2") + " " + p.RecordedUT.ToString("F2") + " " + p.TurnDegrees.ToString("F5"))).ToList();
        }
    }
}
