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
                // While it goes over to its new path.
                alsoAt.AddRange(Enumerable.Range(0, 60).Select(k => now + 5.1 + 20.0 * k));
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

        // catches: a rival told only the new path of a ship on its way: it is there at once, up to thousands of kilometres from where its
        // owner, whose ship goes over to it bit by bit (PathCrossOver), sees it. Also a supply ship that is gone while it finishes the
        // run whose launch the push took from its route.
        [Theory]
        [InlineData("kerbin-ground-station", false, 0.5, "goes over in")]
        [InlineData("kerbin-ground-duna-station", true, 0.5, "goes over in")]
        [InlineData("kerbin-ground-duna-station-base", true, 3890232.0, "goes over in")]
        // It waits at the edge of Duna's reach meanwhile.
        [InlineData("kerbin-ground-duna-station-base", true, 5557473.0, "goes over in")]
        [InlineData("kerbin-ground-mun-station", true, 0.5, "ends its run")]
        [InlineData("kerbin-ground-synchronous-station", true, 0.5, "ends its run")]
        [InlineData("kerbin-ground-minmus-station-base", true, 0.5, "ends its run")]
        [InlineData("kerbin-ground-mun-station-base-station-kerbin-station", true, 0.5, "ends its run")]
        // Its path stays, or the push asks nothing of it.
        [InlineData("mun-minmus-stations-and-home", true, 0.85, null)]
        [InlineData("kerbin-ground-station-mun-station", false, 0.85, null)]
        [InlineData("minmus-base-duna-station", true, 220.0, null)]
        // Past several stops, each with a time of its own.
        [InlineData("kerbin-two-mun-stations", false, 0.5, null)]
        [InlineData("kerbin-two-mun-stations", true, 0.5, null)]
        [InlineData("kerbin-two-minmus-stations", true, 0.3, null)]
        [InlineData("kerbin-two-mun-stations-tilted", true, 0.8, null)]
        [InlineData("kerbin-mun-station-ground-station", false, 0.6, null)]
        // It docks with one of them twice, before the push and after it.
        [InlineData("kerbin-ground-two-stations-back", false, 0.3, null)]
        [InlineData("kerbin-ground-two-stations-back", false, 0.5, null)]
        [InlineData("docked-kerbin-station-mun-station-same-station-and-another", false, 0.75, null)]
        [InlineData("kerbin-two-mun-stations-low-orbit-kerbin-station", true, 0.8, null)]
        public void WhenItsStationsArePushed_ARivalSeesTheShipGoOver_AsItsOwnerDoes(string name, bool route, double part, string says)
            => InASave(name, () =>
            {
                asRoute = route;
                if (route)
                    FlyRoute(name);
                else
                    Fly(name);
                Share(flight.NowUT);
                double left = rows.Single().Launches[1].UT;
                Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(UnitOf(0), left + 1.0, out _, out double endUT));
                double now = left + (part > 1.0 ? part : part * (endUT - left));
                Build(now);
                Share(now);
                foreach (uint pid in world.StationPids.Where(p => !world.StationOnSurface(p)).ToList())
                {
                    OrbitSegment o = world.StationOrbit(pid);
                    world.BurnStation(pid, now, System.Math.Min(4.5, 0.045 * System.Math.Sqrt(world[o.bodyName].gravParameter / o.semiMajorAxis)), 0.0, 0.0);
                }
                Build(now);
                Share(now + 1.0);
                if (says != null)
                    Assert.Contains(log, l => l.Contains(says));
                Assert.DoesNotContain(log, l => l.Contains("launch left out") || l.Contains("loop not shared"));
                StandingLoop loop = ThroughAFile(out _).Single(r => !r.UntilUT.HasValue);
                // Between planets the push may move the launch by seconds.
                loop.Launches.RemoveAll(l => l.UT < left - 60.0);
                alsoAt.AddRange(Enumerable.Range(0, 100).Select(k => now + 1.3 + 10.0 * k));
                alsoAt.AddRange(Enumerable.Range(0, 60).Select(k => now + 1001.3 + 200.0 * k));
                var drawn = new Drawn();
                FlyBeside(name, loop, new Dictionary<string, RivalFlight>(), drawn);
                output.WriteLine(name + " " + route + " " + part + " places=" + drawn.Places + " worst=" + drawn.Worst + " onMap=" + drawn.WorstOnMap + " (" + drawn.WhereOnMap + ") " + drawn.Where);
                Assert.True(drawn.Worst <= 2.5 && drawn.WorstOnMap <= WithinOnMap(name), drawn.Worst + " m, on the map " + drawn.WorstOnMap);

                // Built again on the way over, it is told the same.
                double launched = loop.Launches[0].UT;
                List<string> was = PartsOf(launched);
                Build(now + 20.0);
                Share(now + 21.0);
                Assert.Equal(was, PartsOf(launched));

                void Build(double ut)
                {
                    if (route)
                        BuildAt(ut);
                    else
                    {
                        world.ClockUT = ut;
                        At(Set(), ut);
                    }
                }
            });

        // catches: a loop or route with several ships under way at once told with one of them on its new waits or path while its owner
        // sees it keep the waits it left with (main's PR 4194), or gone from the list with the push.
        [Theory]
        [InlineData("kerbin-ground-laythe-tylo-stations", true, 0.5, 0.5)]
        [InlineData("kerbin-ground-laythe-tylo-stations", false, 0.7, 0.5)]
        // It has one ship more from then on.
        [InlineData("kerbin-ground-laythe-tylo-stations", true, 0.7, 2.0)]
        [InlineData("kerbin-ground-laythe-vall-tylo-stations", true, 0.7, 0.5)]
        public void WhenItsStationsArePushed_ARivalSeesEveryShipUnderWay_WhereItsOwnerDoes(string name, bool route, double part, double metersPerSecond)
            => InASave(name, () =>
            {
                // Each launch of these takes long to work out.
                LaunchList.BetweenPlanetsForTesting = 1;
                asRoute = route;
                if (route)
                    FlyRoute(name);
                else
                    Fly(name);
                // Late enough that each ship of it has left.
                Assert.True(PlannedLoops.Units.Ships.TryGet(UnitOf(0).OwnerIndex, out GhostPlaybackLogic.FlightShips before));
                double left = Enumerable.Range(0, before.Count).Max(n => before[n].Launches.NextLaunchUT(flight.NowUT)), endUT = double.NaN;
                Assert.True(Enumerable.Range(0, before.Count).Any(n => GhostPlaybackLogic.TryGetRunUnderWay(before[n], left + 1.0, out double at, out endUT) && System.Math.Abs(at - left) < 1.0));
                double now = left + part * (endUT - left);
                Build(now);
                Share(now);
                foreach (uint pid in world.StationPids.Where(p => !world.StationOnSurface(p)).ToList())
                    world.BurnStation(pid, now, metersPerSecond, 0.0, 0.0);
                Build(now);
                Share(now + 1.0);
                Assert.DoesNotContain(log, l => l.Contains("launch left out") || l.Contains("loop not shared"));
                List<StandingLoop> loops = ThroughAFile(out _).Where(r => !r.UntilUT.HasValue).ToList();
                PlannedLoops.Units.Ships.TryGet(UnitOf(0).OwnerIndex, out GhostPlaybackLogic.FlightShips several);
                Assert.Equal(Enumerable.Range(0, several.Count), loops.Select(l => l.Number).OrderBy(n => n));
                alsoAt.AddRange(Enumerable.Range(0, 20).Select(k => now + 1.3 + 50.0 * k));
                var flown = new Dictionary<string, RivalFlight>();
                int underWay = 0;
                foreach (StandingLoop loop in loops)
                {
                    if (GhostPlaybackLogic.TryGetRunUnderWay(UnitOf(loop.Number).At(now + 1.0), now + 1.0, out double at, out _))
                    {
                        underWay++;
                        Assert.Contains(loop.Launches, l => System.Math.Abs(l.UT - at) < 60.0);
                        loop.Launches.RemoveAll(l => l.UT < at - 60.0);
                    }
                    var drawn = new Drawn();
                    FlyBeside(name, loop, flown, drawn);
                    output.WriteLine(name + " " + route + " " + metersPerSecond + " ship " + loop.Number + " launches=" + loop.Launches.Count + " places=" + drawn.Places + " worst=" + drawn.Worst + " onMap=" + drawn.WorstOnMap + " (" + drawn.WhereOnMap + ") " + drawn.Where);
                    // Its owner's ship is on the straight line between two samples 2 s apart, round Tylo 2.5 m inside its orbit.
                    Assert.True(drawn.Worst <= 5.0 && drawn.WorstOnMap <= WithinOnMap(name), "ship " + loop.Number + ": " + drawn.Worst + " m at " + drawn.Where + ", on the map " + drawn.WorstOnMap);
                }
                Assert.True(underWay > 1, "only " + underWay + " under way");

                void Build(double ut)
                {
                    if (route)
                        BuildAt(ut);
                    else
                    {
                        world.ClockUT = ut;
                        At(Set(), ut);
                    }
                }
            });

        // catches: the same ship where it was recorded in samples, at normal speed: on its new path at once there and back on the way over.
        [Theory]
        [InlineData("kerbin-ground-station", false, 0.5)]
        [InlineData("kerbin-ground-station", false, 0.3)]
        [InlineData("kerbin-ground-duna-station", true, 0.5)]
        [InlineData("kerbin-ground-duna-station-base", true, 3890232.0)]
        [InlineData("kerbin-ground-station-tilted", true, 0.5)]
        [InlineData("kerbin-ground-orbit-tilted-station", true, 0.5)]
        [InlineData("kerbin-ground-minmus-station", true, 0.5)]
        [InlineData("minmus-station-mun-station", true, 0.5)]
        [InlineData("mun-station-minmus-station", true, 0.5)]
        [InlineData("mun-station-kerbin-station", true, 0.5)]
        [InlineData("minmus-station-kerbin-station-and-back", true, 0.3)]
        [InlineData("mun-tilted-station-duna-station", true, 0.5)]
        [InlineData("ike-tilted-station-kerbin-station", true, 0.5)]
        [InlineData("kerbin-ike-tilted-station-and-back", true, 0.5)]
        [InlineData("kerbin-duna-tilted-station-base", true, 0.5)]
        [InlineData("kerbin-ground-mun-station", false, 0.5)]
        [InlineData("kerbin-ground-mun-station", false, 0.8)]
        [InlineData("kerbin-ground-station-mun-station", false, 0.85)]
        [InlineData("kerbin-ground-duna-station", true, 0.8)]
        [InlineData("kerbin-duna-tilted-station-landing", true, 0.5)]
        [InlineData("kerbin-ground-minmus-station", false, 0.8)]
        [InlineData("kerbin-station-minmus-station", true, 0.5)]
        public void WhenItsStationsArePushed_WithCoastsFlownAtNormalSpeed_ARivalSeesTheSame(string name, bool route, double part)
        {
            AtNormalSpeed(() => WhenItsStationsArePushed_ARivalSeesTheShipGoOver_AsItsOwnerDoes(name, route, part, null));
        }

        private static void AtNormalSpeed(System.Action fly)
        {
            ForgeWriter.SamplesInCoasts = true;
            try { fly(); }
            finally { ForgeWriter.SamplesInCoasts = false; }
        }

        // catches: a coast that is aimed anew on each launch, told where it was recorded wherever it was flown without time warp: a rival's
        // ship jumped aside there, up to 5,000 km on the way to a moon.
        [Theory]
        [InlineData("kerbin-ground-station")]
        [InlineData("kerbin-ground-mun-station")]
        [InlineData("kerbin-ground-minmus-station")]
        [InlineData("mun-station-minmus-station")]
        [InlineData("minmus-station-kerbin-base")]
        [InlineData("minmus-refinery-run-and-back")]
        [InlineData("kerbin-ground-duna-station")]
        [InlineData("mun-tilted-station-duna-station")]
        [InlineData("kerbin-duna-orbit-ike-station")]
        [InlineData("kerbin-ground-station-duna-station-ike-base")]
        [InlineData("kerbin-duna-station-ike-base-duna-station")]
        [InlineData("kerbin-duna-station-ike-station")]
        [InlineData("laythe-base-vall-station")]
        [InlineData("kerbin-past-tylo-jool-station")]
        [InlineData("bop-station-duna-station")]
        public void ARouteWithCoastsFlownAtNormalSpeed_IsWhereItsOwnerSeesIt(string name)
            => AtNormalSpeed(() => AFriendSeesTheShipsOfEachRoute_WhereItsOwnerDoes(name));

        [Theory]
        [InlineData("kerbin-eve-orbit-duna-orbit-and-back", 3)]
        [InlineData("kerbin-past-eve-burn-duna", 3)]
        [InlineData("kerbin-past-ike-duna-ground-and-back", 6)]
        [InlineData("kerbin-station-minmus-station-duna-orbit", 3)]
        public void ALoopWithCoastsFlownAtNormalSpeed_IsWhereItsOwnerSeesIt(string name, int launches)
            => AtNormalSpeed(() => AFriendSeesTheShipsOfAMadeUpLoop_WhereItsOwnerDoes(name, launches));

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
            world.ClockUT = ut;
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
