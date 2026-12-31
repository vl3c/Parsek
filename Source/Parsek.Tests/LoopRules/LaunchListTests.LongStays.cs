using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    // A pushed station is far from its recorded place when a ship leaves it after a long docked stay (docs/dev/route-and-loop-rules.md,
    // section 6). The ship goes back to its own path the way round it began, or circles beside it first.
    public partial class LaunchListTests
    {
        // catches: a rival's ship on the other side of the body at once where its station passes half a lap from its recorded place;
        // one that circles aside, shown circling on its own path.
        [Theory]
        [InlineData("mun-minmus-stations-and-home", false, 5.0)]
        [InlineData("mun-minmus-stations-and-home", false, -5.0)]
        [InlineData("mun-minmus-stations-and-home", true, 5.0)]
        [InlineData("mun-station-base-station-home", false, 5.0)]
        [InlineData("mun-station-base-station-home", false, -5.0)]
        [InlineData("kerbin-ground-two-stations-mun-station", false, 5.0)]
        [InlineData("kerbin-ground-minmus-station-base-station-home", true, -5.0)]
        [InlineData("kerbin-two-mun-stations", false, 5.0)]
        [InlineData("kerbin-two-mun-stations", true, -5.0)]
        [InlineData("kerbin-two-minmus-stations", true, 5.0)]
        [InlineData("kerbin-two-mun-stations-tilted", false, -5.0)]
        [InlineData("kerbin-mun-station-ground-station", true, 5.0)]
        [InlineData("kerbin-ground-two-stations-back", false, 5.0)]
        [InlineData("docked-tilted-kerbin-station-mun-station-same-station-and-another", false, -5.0)]
        public void AfterALongStayAtAPushedStation_ARivalSeesTheShipLeave_AsItsOwnerDoes(string name, bool route, double metersPerSecond)
            => InASave(name, () =>
            {
                asRoute = route;
                if (route)
                    FlyRoute(name);
                else
                    Fly(name);
                foreach (uint pid in world.StationPids.Where(p => !world.StationOnSurface(p)).ToList())
                {
                    OrbitSegment o = world.StationOrbit(pid);
                    double most = Math.Min(Math.Abs(metersPerSecond), Math.Abs(metersPerSecond) * 0.01 * Math.Sqrt(world[o.bodyName].gravParameter / o.semiMajorAxis));
                    world.BurnStation(pid, flight.NowUT, Math.Sign(metersPerSecond) * most, 0.0, 0.0);
                }
                LoopFlight.ForgetBuilds();
                if (route)
                    BuildAt(flight.NowUT);
                else
                    At(Set(), flight.NowUT);
                source = Source();
                Share(flight.NowUT);
                Assert.DoesNotContain(log, l => l.Contains("launch left out") || l.Contains("loop not shared"));
                StandingLoop loop = ThroughAFile(out _).First(r => !r.UntilUT.HasValue);
                // Each piece of its way that is not long, from one end to the other.
                foreach (StandingLoopLaunch launch in loop.Launches.Take(DrawnLaunches))
                    foreach (StandingLoopWayShip ship in loop.LoopWays[launch.Way].Ships)
                        foreach (StandingLoopPart part in ship.Parts.Where(p => (p.Beside > 0 || p.Seconds < 7200.0) && p.Seconds > 0.01))
                        {
                            int looks = part.Beside > 0 ? 12 : 3;
                            List<double> dates = Enumerable.Range(0, looks).Select(k => launch.WhenAt(ship, part.AfterSeconds + part.Seconds * (k + 0.5) / looks)).ToList();
                            alsoAt.AddRange(dates);
                            if (part.Seconds < 0.2)
                                inPassing.UnionWith(dates);
                        }
                var drawn = new Drawn();
                FlyBeside(name, loop, new Dictionary<string, RivalFlight>(), drawn);
                output.WriteLine(name + " " + route + " " + metersPerSecond + " places=" + drawn.Places + " worst=" + drawn.Worst + " in passing=" + drawn.WorstInPassing + " hanging=" + drawn.WorstHanging + " onMap=" + drawn.WorstOnMap + " (" + drawn.WhereOnMap + ") " + drawn.Where);
                Assert.True(drawn.Places >= DrawnLaunches * DrawnDates / 2, "only " + drawn.Places + " places compared");
                // From a sample to the orbit beside it the own game takes a tenth of a second, at some km/s.
                Assert.InRange(drawn.WorstInPassing, 0.0, 25.0);
                Assert.True(drawn.Worst <= 5.0 && drawn.WorstHanging <= 2.5 && drawn.WorstOnMap <= WithinOnMap(name), drawn.Worst + " m, on the map " + drawn.WorstOnMap);
            });
    }
}
