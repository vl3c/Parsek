using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    // Ships that wait docked for the next moon and its station, while the stations are pushed.
    public partial class StationsAtFarMoonsTests
    {
        // Each station where it is, on an orbit so much higher.
        private void Push(string body, double metres, double ut)
        {
            uint pid = Station(body);
            OrbitSegment o = world.StationOrbit(pid);
            double rate = Math.Sqrt(world[o.bodyName].gravParameter / Math.Pow(o.semiMajorAxis, 3));
            o.meanAnomalyAtEpoch = Math.IEEERemainder(o.meanAnomalyAtEpoch + rate * (ut - o.epoch), 2.0 * Math.PI);
            o.epoch = ut;
            o.semiMajorAxis += metres;
            world.AddStation(pid, null, "pushed", o);
        }

        private void LookAt(LoopFlight l, double ut)
        {
            world.ClockUT = ut;
            if (l.Route != null)
                l.Mission = RouteBackingMission.BuildMission(l.Route, ut);
            l.BuildAgain(ut);
            Assert.True(l.Refusal == null, l.Refusal);
        }

        // When every ship under way at `ut` comes to its stations, by the time it left at.
        private static Dictionary<double, double[]> DocksOfShipsUnderWay(LoopFlight l, double ut)
        {
            var found = new Dictionary<double, double[]>();
            for (int ship = 0; ship < l.Ships; ship++)
            {
                GhostPlaybackLogic.LoopUnit unit = l.EveryShip[ship].At(ut);
                if (!GhostPlaybackLogic.TryGetRunUnderWay(unit, ut, out double leftUT, out _) || !unit.Launches.TryGetActive(ut, out long launch))
                    continue;
                var docks = ((IMoonDocksInOrder)unit.ReaimPlan.Value.MoonAim).DockUTsAfterWaits;
                found[leftUT] = docks.Select(d => GhostPlaybackLogic.TryResolveLiveUTOfLaunch(unit, launch, d, out double at) ? at : double.NaN).ToArray();
            }
            return found;
        }

        // A moment at which a ship waits docked at stop `stop` for the next one (`part` of that wait done), or is on its way to it (1.x).
        private double WhileItWaits(LoopFlight l, int stop, double part)
        {
            if (l.Route != null)
                LookAt(l, l.NowUT);
            var aim = (MoonsArrivalAim)l.Unit.ReaimPlan.Value.MoonAim;
            for (long launch = 1; ; launch++)
            {
                Assert.True(launch < 12, "no launch waits there");
                GhostPlaybackLogic.LoopUnit u = l.Unit;
                Assert.True(GhostPlaybackLogic.TryResolveLiveUTOfLaunch(u, launch, aim.DockUTsAfterWaits[stop], out double docks)
                    & GhostPlaybackLogic.TryResolveLiveUTOfLaunch(u, launch, aim.DockUTsAfterWaits[stop + 1], out double next));
                double flies = aim.DockUTsAfterWaits[stop + 1] - aim.DockedStays[stop].LeaveUT, leaves = next - flies;
                if (leaves - docks > 2.0 * flies)
                    return part <= 1.0 ? docks + part * (leaves - docks) : leaves + (part - 1.0) * flies;
            }
        }

        // catches: a ship that leaves its dock at once, or is found somewhere else or gone, because a push of a station by a metre
        // makes another wait the shortest or another number of ships enough; and the same after a save and a load, for each ship of a loop.
        [Theory]
        [InlineData("three", true, 1, 0.5, 3.0)]
        [InlineData("three", true, 1, 1.5, -3.0)]
        [InlineData("three", false, 0, 0.7, 3.0)]
        [InlineData("from a station", false, 0, 0.5, 0.5)]
        [InlineData("tilted", false, 0, 0.5, 0.5)] // room for one more ship
        [InlineData("tilted", false, 0, 0.15, 0.5)] // loaded, a ship has new launches alone
        public void AShipThatWaitsDocked_KeepsItsWaitsWhenTheStationsArePushed(string flight, bool route, int stop, double part, double metres)
        {
            LoopFlight l = Played(route, Flights[flight]);
            double now = WhileItWaits(l, stop, part);
            LookAt(l, now);
            var uts = new List<double> { now + 1.0 };
            List<(double LeftUT, Vector3d Pos)> was = ShipsAt(l, uts)[uts[0]];
            Dictionary<double, double[]> docks = DocksOfShipsUnderWay(l, now);
            Assert.True(docks.Count > 1, "ships " + docks.Count);
            int ships = l.Ships;

            foreach (string body in world.StationPids.Select(p => world.StationBody(p)).Where(b => b != "Kerbin").ToList())
                Push(body, metres, now);
            void AssertAsBefore(LoopFlight f, string when)
            {
                Assert.True(f.Ships >= ships, when + " " + f.Ships + " ships of " + ships);
                List<(double LeftUT, Vector3d Pos)> are = ShipsAt(f, uts)[uts[0]];
                foreach ((double leftUT, Vector3d pos) in was)
                    Assert.True(are.Any(s => Math.Abs(s.LeftUT - leftUT) < 1000.0 && (s.Pos - pos).magnitude < 10.0), when + " the ship launched at " + leftUT.ToString("F0", IC) + " is not where it was: "
                        + string.Join(" ", are.Select(s => s.LeftUT.ToString("F0", IC) + ":" + (s.Pos - pos).magnitude.ToString("F0", IC))) + " at " + now.ToString("F0", IC)
                        + " before " + string.Join(" ", was.Select(s => s.LeftUT.ToString("F0", IC))));
                Dictionary<double, double[]> next = DocksOfShipsUnderWay(f, now);
                // Where it has docked, and where it waits to fly on to. What comes later may change: the stations go on drifting.
                foreach (KeyValuePair<double, double[]> ship in docks)
                {
                    double[] same = next.Single(n => Math.Abs(n.Key - ship.Key) < 1000.0).Value;
                    for (int d = 0; d < same.Length && (d == 0 ? ship.Value[0] : ship.Value[d - 1]) < now; d++)
                        Assert.InRange(same[d] - ship.Value[d], -60.0, 60.0);
                }
            }
            LookAt(l, now + 1.0);
            AssertAsBefore(l, "pushed");
            if (route)
            {
                LookAt(l, now + 2.0);
                AssertAsBefore(l, "a build later");
            }
            AssertAsBefore(l.Reload(now + 2.0, routeTicked: true), "loaded");
        }

        // The launches of every ship from `fromUT` on, up to `untilUT`: when it leaves, its number, and when it comes to its last station.
        private static List<(double UT, long Number, double DocksUT)> LaunchesOf(LoopFlight l, double fromUT, double untilUT)
        {
            var found = new List<(double UT, long Number, double DocksUT)>();
            for (int ship = 0; ship < l.Ships; ship++)
                for (double ut = GhostPlaybackLogic.NextLoopLaunchUT(l.EveryShip[ship], fromUT); ut < untilUT; ut = GhostPlaybackLogic.NextLoopLaunchUT(l.EveryShip[ship], ut + 1.0))
                {
                    GhostPlaybackLogic.LoopUnit unit = l.EveryShip[ship].At(ut + 1.0);
                    Assert.True(unit.Launches.TryGetActive(ut + 1.0, out long launch), "no ship leaves at " + ut.ToString("F0", IC));
                    Assert.True(GhostPlaybackLogic.TryResolveLiveUTOfLaunch(unit, launch, ((IMoonDocksInOrder)unit.ReaimPlan.Value.MoonAim).DockUTsAfterWaits.Last(), out double docks));
                    found.Add((ut, launch, docks));
                }
            return found.OrderBy(f => f.UT).ToList();
        }

        // catches: a launch that is lost, or flown twice, when a station's orbit changes by the 0.4 m that loading it alone can make. That
        // is some 80 km one launch later, so the launches are planned again, and those of a loop are counted from 0 again (lane FFL-180).
        // Not where the new plan needs more ships than the old one: todo SEVERAL-MOON-STATIONS-DOCKED-WAIT, "Left" (3).
        [Fact]
        public void AStationThatIsOnlyLoaded_CostsTheLoopNoLaunch()
        {
            LoopFlight l = Played(false, Flights["from a station"]);
            double now = WhileItWaits(l, 0, 0.5);
            LookAt(l, now);
            double window = l.Unit.CadenceSeconds / l.Ships, until = now + 4.5 * window;
            List<(double UT, long Number, double DocksUT)> was = LaunchesOf(l, now, until);
            Assert.True(was.Count >= 4 && was.All(x => x.Number > 0), "launches " + was.Count);

            Push(world.StationBody(l.Unit.StationApproach.StationPid), 0.4, now);
            void AssertNoneLost(LoopFlight f, string when)
            {
                List<(double UT, long Number, double DocksUT)> are = LaunchesOf(f, now + 1.0, until);
                string all = when + " " + string.Join(" ", are.Select(x => x.UT.ToString("F0", IC) + "/" + x.Number)) + " was " + string.Join(" ", was.Select(x => x.UT.ToString("F0", IC) + "/" + x.Number));
                Assert.True(are.Count == was.Count, all);
                for (int i = 0; i < was.Count; i++)
                    Assert.True(Math.Abs(are[i].UT - was[i].UT) < 0.1 * window && are[i].DocksUT > are[i].UT, all);
                Assert.True(are.Any(x => x.Number == 0), "counted on: " + all);
            }
            LookAt(l, now + 1.0);
            AssertNoneLost(l, "loaded beside it");
            AssertNoneLost(l.Reload(now + 2.0, routeTicked: true), "after a save and a load");
        }

        // catches: one more ship than before a push, which is on the very flight another one is ending: the tenth ship to stations on steep
        // orbits had its second launch under way then, and was moved on by one launch alone, onto it.
        [Theory]
        [InlineData(226029676.2, 125120867.3, 2)]
        [InlineData(125120900.0, 125120867.3, 1)]
        public void AShipMoreAfterAPush_LeavesAfterTheFlightThatIsUnderWay(double underWayUT, double firstUT, long turns)
            => Assert.Equal(turns, MissionLoopUnitBuilder.TurnsPast(underWayUT, firstUT, 10 * 10090901.688));

        // catches: cargo that is never paid, or half a year late. A ship that overtook an earlier one holds its cargo until that one docks; its own
        // run can be over by then, and at the next push or load the route read it as one that was never sent, or planned it anew.
        [Theory]
        [InlineData(false, true)]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public void AShipThatIsHome_KeepsItsDocksWhileAnEarlierOneIsUnderWay(bool firstIsHome, bool wasSent)
        {
            LoopFlight l = Played(true, Flights["from a station"]);
            double now = WhileItWaits(l, 0, 0.5);
            LookAt(l, now);
            List<MoonsArrivalAim.DockedFlight> ships = StationLaunchCommitment.DockedShipsOf(l.Mission.Id, now, out double room).OrderBy(s => s.ArrivesSeconds).ToList();
            Assert.Equal(3, ships.Count);
            MoonsArrivalAim.DockedFlight home = ships[1];
            now = home.UntilUT + 1000.0;
            ships[0].UntilUT = firstIsHome ? now - 1.0 : now + 1e6; // the first is told to be on its way for longer than it is
            ships.ForEach(s => s.Overtaken = false);
            home.Overtaken = !wasSent;
            var save = new ConfigNode("LOOP_RUNS");
            ConfigNode node = StationLaunchCommitment.WriteDockedShips(save, ships, room);
            node.AddValue("mission", l.Mission.Id);
            node.AddValue("savedUT", now.ToString("R", IC));
            StationLaunchCommitment.LoadDockedShips(save);
            world.DriftStation(Station("Laythe"), 90.0); // nothing can be aimed at where it was any more
            LookAt(l, now);

            bool isKept = !firstIsHome && wasSent;
            var was = Enumerable.Range(0, l.Ships).Select(s => ((IMoonDocksInOrder)l.EveryShip[s].ReaimPlan.Value.MoonAim).WasOvertaken(home.ArrivesSeconds)).FirstOrDefault(o => o.HasValue);
            Assert.Equal(isKept ? false : (bool?)null, was);
            double[] ends = Enumerable.Range(0, l.Ships).SelectMany(s => Enumerable.Range(0, 6).Select(c => l.EveryShip[s].Launches.EndUT(c))).ToArray();
            Assert.Equal(isKept, ends.Any(e => Math.Abs(e - home.UntilUT) < 1.0));
            // Its own plan for the first says it is home by now: what was known of it before is no more.
            Assert.DoesNotContain(StationLaunchCommitment.DockedShipsOf(l.Mission.Id, now, out _), f => f.Is(ships[0].ArrivesSeconds));
        }

        // catches: a ship on its way that keeps to the waits it left with, or to its first way in, at the price of half a year or a year docked,
        // where a station was pushed by two metres and a few more days would do.
        [Fact]
        public void APushOfAStation_LeavesNoShipDockedForMonthsMore()
        {
            LoopFlight l = Played(true, Pad, Stop.Station("L", "Laythe", 70e3), Stop.Station("T", "Tylo", 40e3, 5.0));
            LookAt(l, l.NowUT);
            var aim = (MoonsArrivalAim)l.Unit.ReaimPlan.Value.MoonAim;
            Assert.Equal(4, l.Ships);
            Assert.True(GhostPlaybackLogic.TryResolveLiveUTOfLaunch(l.EveryShip[3], 0, aim.DockUTsAfterWaits[0], out double docks));
            double now = docks + 160000.0;
            LookAt(l, now);
            Dictionary<double, double[]> before = DocksOfShipsUnderWay(l, now);
            Assert.Equal(3, before.Count);
            Push("Tylo", -2.0, now);
            LookAt(l, now + 1.0);
            Dictionary<double, double[]> after = DocksOfShipsUnderWay(l, now);
            foreach (KeyValuePair<double, double[]> ship in before)
                Assert.InRange(after.Single(a => Math.Abs(a.Key - ship.Key) < 1000.0).Value[1] - ship.Value[1], double.NegativeInfinity, 60.0 * 21600.0);
        }

        // catches: a route's ship that waits docked for a station which is then moved on along its orbit, and flies to where that one no
        // longer is, or is found in the middle of a later part of its flight. A loop's ship ends its flight as it left.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AShipThatWaitsForAStationThatIsMoved_WaitsUntilItIsInPlaceAgain(bool route)
        {
            LoopFlight l = Played(route, Flights["three"]);
            double now = WhileItWaits(l, 0, 0.5);
            LookAt(l, now);
            Dictionary<double, double[]> before = DocksOfShipsUnderWay(l, now);
            KeyValuePair<double, double[]> waits = before.Single(s => s.Value[0] < now && s.Value[1] > now);
            var uts = new List<double> { now + 1.0 };
            List<Vector3d> was = ShipsAt(l, uts)[uts[0]].Where(s => s.LeftUT == waits.Key).Select(s => s.Pos).ToList();
            world.DriftStation(Station("Vall"), 90.0);
            LookAt(l, now + 1.0);
            double[] docks = DocksOfShipsUnderWay(l, now).Single(s => Math.Abs(s.Key - waits.Key) < 1000.0).Value;
            Assert.InRange(docks[0] - waits.Value[0], -1.0, 1.0);
            Assert.True(docks[1] > now + 10000.0 && docks[2] > docks[1], string.Join(" ", docks.Select(d => (d - now).ToString("F0", IC))));
            Assert.Equal(route, Math.Abs(docks[1] - waits.Value[1]) > 1000.0);
            List<Vector3d> are = ShipsAt(l, uts)[uts[0]].Where(s => Math.Abs(s.LeftUT - waits.Key) < 1000.0).Select(s => s.Pos).ToList();
            Assert.All(was, p => Assert.Contains(are, q => (p - q).magnitude < 10.0));
        }

        // catches: a ship under way that vanishes, or cargo that is paid twice or never, because after a push a later launch would be at
        // a station first (such a launch is not sent).
        [Theory]
        [InlineData("steep", 0.5)]
        [InlineData("three", 0.5)]
        [InlineData("three", 40.0)]
        public void ARoutesShipsUnderWay_StaySent_AndEachDockIsPaidOnce(string flight, double metres)
        {
            LoopFlight l = Played(true, Flights[flight]);
            List<(int Stop, double UT)> got = HandOver();
            Launches(l, l.NowUT, l.NowUT, 1.0);
            GhostPlaybackLogic.LoopUnit u = l.Route.CachedLoopUnit.Value;
            double step = 0.05 * u.Launches.StepSeconds, now = u.Launches.LaunchUT(5) + 0.5 * u.Launches.StepSeconds;
            Launches(l, l.NowUT, now, step);
            u = l.Route.CachedLoopUnit.Value;
            long[] sent = Enumerable.Range(0, 6).Select(k => (long)k).Where(k => !u.Launches.LeavesOut(k)).ToArray();
            double[] left = sent.Select(k => u.Launches.LaunchUT(k)).ToArray();
            foreach (string body in world.StationPids.Select(p => world.StationBody(p)).Where(b => b != "Kerbin").ToList())
                Push(body, metres, now);
            Launches(l, now + 1.0, now + 2.0, 1.0);
            u = l.Route.CachedLoopUnit.Value;
            long[] flying = sent.Where(k => u.Launches.EndUT(k) > now).ToArray();
            Assert.True(flying.Length > 1);
            Assert.All(flying, k => Assert.False(u.Launches.LeavesOut(k), "launch " + k));
            // One that is still far from its first station may come in at another hour, and is drawn as it left until then.
            Assert.All(flying, k => Assert.InRange(u.Launches.LaunchUT(k) - left[Array.IndexOf(sent, k)], -600.0, 600.0));
            Launches(l, now + 3.0, flying.Max(k => u.Launches.EndUT(k)) + step, step);
            u = l.Route.CachedLoopUnit.Value;
            Assert.Equal(0, (int)l.Route.SkippedCycles);
            for (int stop = 0; stop < l.Route.Stops.Count; stop++)
            {
                double recorded = l.Route.Stops[stop].RecordedDockUT;
                double[] paid = got.Where(g => g.Stop == stop).Select(g => g.UT).Take(sent.Length).ToArray();
                Assert.Equal(sent.Length, paid.Length);
                double latest = double.NegativeInfinity;
                foreach (long k in flying)
                {
                    Assert.True(u.Ships.TryGetShip(k, out int ship, out long own)
                        & GhostPlaybackLogic.TryResolveLiveUTOfLaunch(u.Ships[ship], own, recorded, out double docks));
                    // Cargo is handed over in the order of the launches: a ship that now has to wait longer than the next holds that one's.
                    latest = Math.Max(latest, docks);
                    Assert.True(Math.Abs(paid[Array.IndexOf(sent, k)] - latest) <= 1.01 * step, "stop " + stop + " of launch " + k + " docks " + docks.ToString("F0", IC)
                        + " paid " + string.Join(" ", paid.Select(p => p.ToString("F0", IC))));
                }
            }
        }
    }
}
