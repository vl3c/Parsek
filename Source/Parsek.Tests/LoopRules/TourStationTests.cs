using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights that visit several moons of one planet and stop at a station or a base there
    /// (<c>MoonTour.StationClock</c>, rules file section 7), beyond the first launches the matrix rows look at.</summary>
    [Collection("Sequential")]
    public class TourStationTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();
        private readonly LoopWorld world;

        public TourStationTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            ParsekLog.TestSinkForTesting = line => lines.Add(line);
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
            LoopFlight f = ForgedFlights.Play(world, name, route);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        // catches: a route that waits centuries for all its stations to be back at their recorded places, and one that
        // launches when one of them is not where the ship comes to.
        [Theory]
        [InlineData("mun-station-minmus-station", 110.0)]
        [InlineData("minmus-station-mun-station", 200.0)]
        [InlineData("minmus-station-mun-base", 16.0)]
        [InlineData("laythe-base-vall-station", 11.0)]
        [InlineData("mun-minmus-stations-and-home", 420.0)]
        public void ARoute_LeavesOften_AndDocksWithEveryRealStationForDecades(string name, double longestDays)
        {
            LoopFlight f = Play(name, true);
            List<LaunchTable.Launch> launches = LaunchTable.First(f.Unit, 40);
            Assert.Equal(40, launches.Count);
            double longest = launches.Skip(1).Zip(launches, (b, a) => b.UT - a.UT).Max();
            output.WriteLine(string.Format(IC, "{0}: longest {1:F1} days, mean {2:F1}", name, longest / 21600.0,
                (launches[39].UT - launches[0].UT) / 39.0 / 21600.0));
            Assert.InRange(longest / 21600.0, 0.0, longestDays);
            Assert.False(GhostPlaybackLogic.OverlapsItself(f.Unit));
            foreach (double years in new[] { 0.0, 40.0 })
            {
                AuditResult audit = RuleAudit.Run(f, 4, f.NowUT + years * Situations.YearSeconds);
                Assert.Equal(4, audit.Launches.Count);
                // How long it stays docked at a stop on the way is another rule's.
                List<RuleBreak> broken = Situations.Judge(f, audit).Where(b => b.Rule != LoopRule.Wait).ToList();
                Assert.True(broken.Count == 0, name + " after " + years + " years: " + string.Join("; ", broken) + "\n" + audit.Table());
            }
        }

        // catches: a route that finds no launch any more because its stations have drifted along their orbits since the
        // recording, which every small push at a dock does to them.
        [Theory]
        [InlineData("mun-station-minmus-station", 8.0, 8.0)]
        [InlineData("mun-station-minmus-station", 30.0, 0.0)]
        [InlineData("mun-station-minmus-station", 0.0, -100.0)]
        [InlineData("minmus-station-mun-base", 170.0, 0.0)]
        [InlineData("laythe-base-vall-station", 45.0, 0.0)]
        [InlineData("mun-minmus-stations-and-home", -60.0, 130.0)]
        public void StationsThatDriftedAlongTheirOrbits_AreStillMet(string name, double first, double second)
        {
            ForgedFlight forged = ForgedFlights.Make(world, name);
            forged.AddStationsTo(world);
            uint[] pids = world.StationPids.Where(p => !world.StationOnSurface(p)).ToArray();
            world.DriftStation(pids[0], first);
            if (pids.Length > 1) world.DriftStation(pids[1], second);
            forged.PutInStore();
            LoopFlight f = LoopFlight.FromStore(world, forged.Name).AsRoute();
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.Contains(lines, l => l.Contains("method=turned-to-moon") || l.Contains("method=moon-station"));
            AuditResult audit = RuleAudit.Run(f, 4, f.NowUT);
            Assert.Equal(4, audit.Launches.Count);
            List<LaunchTable.Launch> next = LaunchTable.First(f.Unit, 4);
            Assert.InRange(next[3].UT - next[0].UT, 0.0, 3.0 * 420.0 * 21600.0);
            List<RuleBreak> broken = Situations.Judge(f, audit).Where(b => b.Rule != LoopRule.Wait).ToList();
            Assert.True(broken.Count == 0, string.Join("; ", broken) + "\n" + audit.Table());
        }

        // A push of a station moves the launches still to come and none that has left: the cycles are what the
        // route's deliveries are counted by. catches: a route from a station to a base had no chain to count on.
        [Theory]
        [InlineData("mun-station-minmus-station", 5.0)]
        [InlineData("minmus-station-mun-base", 5.0)]
        [InlineData("minmus-station-mun-base", -60.0)]
        [InlineData("laythe-base-vall-station", -60.0)]
        [InlineData("mun-minmus-stations-and-home", -60.0)]
        public void AStationPushedOnTheWay_MovesNoLaunchThatHasLeft(string name, double degrees)
        {
            const int left = 6;
            LoopFlight f = Play(name, true);
            // When it leaves, and how much longer it is on its way to the last moon.
            (double, double) Flown(LaunchTable.Launch l) => (Math.Round(l.UT, 3),
                f.Unit.Launches.TryGetAimedLaunch(l.Cycle, out _, out MoonLaunch flown) ? Math.Round(flown.Home.ExtraSeconds, 3) : 0.0);
            List<LaunchTable.Launch> before = LaunchTable.First(f.Unit, left + 4);
            (double, double) next = Flown(before[left]);
            double now = before[left - 1].UT + 100.0;
            world.DriftStation(world.StationPids.First(p => !world.StationOnSurface(p)), degrees);
            f.Mission = RouteBackingMission.BuildMission(f.Route, now);
            f.BuildAgain(now);
            Assert.True(f.Refusal == null, f.Refusal);
            List<LaunchTable.Launch> after = LaunchTable.First(f.Unit, left + 4);
            for (int i = 0; i < left; i++)
            {
                Assert.Equal(before[i].Cycle, after[i].Cycle);
                Assert.Equal(before[i].UT, after[i].UT, 3);
            }
            Assert.NotEqual(next, Flown(after[left]));
            Assert.True(after[left].UT > now);
        }

        // catches: a ship under way that jumps when a station round one of its moons is moved, because the part of the flight there
        // was turned by that station's orbit as it is read now. It flies on to the place it left for; the numbers of the launches
        // stay, and the next ones go where the station is.
        [Theory]
        [InlineData("mun-station-minmus-station", 0, 60.0, 0.4)]
        [InlineData("mun-station-minmus-station", 1, 60.0, 0.02)]
        [InlineData("mun-station-minmus-station", 1, 60.0, 0.4)]
        [InlineData("mun-station-minmus-station", 1, -100.0, 0.9)]
        [InlineData("minmus-station-mun-station", 1, 60.0, 0.4)]
        [InlineData("minmus-station-mun-base", 0, 60.0, 0.3)]
        [InlineData("laythe-base-vall-station", 0, 60.0, 0.5)]
        [InlineData("mun-minmus-stations-and-home", 1, 60.0, 0.4)]
        public void AStationPushedOnTheWay_LeavesTheShipOnItsPath(string name, int which, double degrees, double share)
        {
            LoopFlight f = Play(name, true);
            LaunchTable.Launch[] launches = LaunchTable.First(f.Unit, 4).ToArray();
            double now = Under(f, launches[1], share, out double endUT);
            BuildAt(f, now);
            double[] at = Enumerable.Range(0, 60).Select(i => now + i * (endUT - 1.0 - now) / 59.0).ToArray();
            List<ProbeGhost>[] was = at.Select(t => Shown(f, t)).ToArray();

            world.DriftStation(world.StationPids.Where(p => !world.StationOnSurface(p)).ElementAt(which), degrees);
            // Every build of the run keeps it, not only the first after the push.
            foreach (int built in new[] { 0, 20, 40 })
            {
                BuildAt(f, at[built]);
                Assert.Null(f.Unit.EarlierRun);
                LaunchTable.Launch[] now4 = LaunchTable.First(f.Unit, 4).ToArray();
                Assert.Equal(launches.Take(2).Select(l => (l.Cycle, Math.Round(l.UT, 3))), now4.Take(2).Select(l => (l.Cycle, Math.Round(l.UT, 3))));
                for (int i = built; i < at.Length; i++)
                    AssertStands(was[i], Shown(f, at[i]), 1.0, at[i] - launches[1].UT, endUT - launches[1].UT);
            }
            // The next one goes to where the station is.
            AuditResult audit = RuleAudit.Run(f, 2, endUT);
            Assert.Equal(2, audit.Launches.Count);
            List<RuleBreak> broken = Situations.Judge(f, audit).Where(b => b.Rule != LoopRule.Wait).ToList();
            Assert.True(broken.Count == 0, string.Join("; ", broken) + "\n" + audit.Table());
        }

        // catches: a ship on its way to another planet that jumps by up to 9,000 km when the station it left weeks before is moved.
        // The next ones leave from where the station is; no launch that has left changes its number.
        [Theory]
        [InlineData("kerbin-station-duna-station", 0.05)]
        [InlineData("kerbin-station-duna-station", 0.4)]
        [InlineData("kerbin-ground-station-duna-station", 0.4)]
        [InlineData("minmus-station-duna-station", 0.05)]
        [InlineData("mun-station-ike-station", 0.4)]
        [InlineData("kerbin-station-duna-base", 0.4)]
        [InlineData("kerbin-station-jool-station", 0.4)]
        public void AStationLeftForAnotherPlanet_TakesNoShipAlong(string name, double share)
        {
            LoopFlight f = Play(name, true);
            LaunchTable.Launch[] launches = LaunchTable.First(f.Unit, 3).ToArray();
            double now = Under(f, launches[1], share, out double endUT);
            BuildAt(f, now);
            double[] at = Enumerable.Range(0, 30).Select(i => now + i * (endUT - 1.0 - now) / 29.0).ToArray();
            List<ProbeGhost>[] was = at.Select(t => Shown(f, t)).ToArray();

            world.DriftStation(world.StationPids.First(p => !world.StationOnSurface(p)), 60.0);
            foreach (int built in new[] { 0, 10, 20 })
            {
                BuildAt(f, at[built]);
                Assert.NotNull(f.Unit.ShipOnItsWay);
                for (int i = built; i < at.Length; i++)
                    AssertStands(was[i], Shown(f, at[i]), 1.0, at[i] - launches[1].UT, endUT - launches[1].UT);
                Assert.Equal(launches[1].Cycle, LaunchTable.First(f.Unit, 3)[1].Cycle);
            }
            BuildAt(f, endUT + 1.0);
            Assert.Null(f.Unit.EarlierRunAt(endUT + 1.0));
            AuditResult audit = RuleAudit.Run(f, 1, endUT);
            List<RuleBreak> broken = Situations.Judge(f, audit).Where(b => b.Rule != LoopRule.Wait).ToList();
            Assert.True(broken.Count == 0, string.Join("; ", broken) + "\n" + audit.Table());
        }

        // catches: the next ship drawn from where the station was before a move that the ship before it was kept through.
        [Theory]
        [InlineData("kerbin-station-duna-station")]
        [InlineData("mun-station-ike-station")]
        [InlineData("kerbin-station-jool-station")]
        public void TheShipAfterTheOneKept_LeavesTheStationWhereItIs(string name)
        {
            LoopFlight f = Play(name, true);
            double now = Under(f, LaunchTable.First(f.Unit, 2)[1], 0.4, out double endUT);
            BuildAt(f, now);
            world.DriftStation(world.StationPids.First(p => !world.StationOnSurface(p)), 60.0);
            BuildAt(f, now);
            Assert.NotNull(f.Unit.ShipOnItsWay);

            LaunchTable.Launch next = LaunchTable.First(f.Unit, 4).First(l => l.UT > endUT);
            double then = Under(f, next, 0.4, out _);
            List<ProbeGhost> was = Shown(f, then);
            BuildAt(f, then);
            Assert.Null(f.Unit.ShipOnItsWay);
            AssertStands(was, Shown(f, then), 1.0, 0.0, 0.0);
        }

        // catches: a ship that misses the station it flies to, because it is kept on its way when that one is moved.
        [Fact]
        public void TheStationAheadAtAnotherPlanet_IsStillDockedWithWhenItIsMoved()
        {
            LoopFlight f = Play("kerbin-station-duna-station", true);
            double now = Under(f, LaunchTable.First(f.Unit, 2)[1], 0.4, out _);
            BuildAt(f, now);
            foreach (uint pid in world.StationPids.ToList())
                world.DriftStation(pid, 30.0);
            BuildAt(f, now);
            Assert.Null(f.Unit.ShipOnItsWay);
        }

        // catches: a station whose orbit reads a few metres otherwise from build to build taken for a moved one, a ship that stays on
        // its old path for a station that is back in its place, or one that is forgotten while the route is held and its ship hidden.
        [Fact]
        public void AStationReadAnewOrPutBack_IsStillDockedWith()
        {
            LoopFlight f = Play("mun-station-minmus-station", true);
            LaunchTable.Launch second = LaunchTable.First(f.Unit, 2)[1];
            double now = Under(f, second, 0.4, out double endUT);
            BuildAt(f, now);
            double[] at = Enumerable.Range(0, 20).Select(i => now + i * (endUT - 1.0 - now) / 19.0).ToArray();
            List<ProbeGhost>[] was = at.Select(t => Shown(f, t)).ToArray();
            uint pid = world.StationPids.ElementAt(1);
            OrbitSegment there = world.StationOrbit(pid);

            for (int i = 0; i < 6; i++)
            {
                world.DriftStation(pid, i % 2 == 0 ? 0.002 : -0.002);
                BuildAt(f, at[i]);
                Assert.Null(f.Unit.ShipOnItsWay);
                AssertStands(was[i], Shown(f, at[i]), 20.0, at[i] - second.UT, endUT - second.UT);
            }

            // Off its orbit: the route is held. Then on it again, elsewhere, and at last where it was.
            OrbitSegment higher = there;
            higher.semiMajorAxis += 40e3;
            world.AddStation(pid, null, "moved", higher);
            f.Mission = RouteBackingMission.BuildMission(f.Route, at[6]);
            f.BuildAgain(at[6]);
            Assert.True(f.Unit.ShipOnItsWay == null, "a ship is drawn while the route is held");
            world.AddStation(pid, null, "back", there);
            world.DriftStation(pid, 60.0);
            BuildAt(f, at[7]);
            Assert.NotNull(f.Unit.ShipOnItsWay);
            Assert.True(f.Unit.ShipOnItsWay.Unit.StationApproach.AsRecorded);
            AssertStands(was[7], Shown(f, at[7]), 1.0, at[7] - second.UT, endUT - second.UT);
            world.AddStation(pid, null, "back", there);
            BuildAt(f, at[8]);
            for (int i = 8; i < at.Length; i++)
                AssertStands(was[i], Shown(f, at[i]), 1.0, at[i] - second.UT, endUT - second.UT);
            Assert.False(f.Unit.At(at[8]).StationApproach.AsRecorded);
            Assert.Null(f.Unit.EarlierRunAt(endUT + 1.0));
        }

        private double Under(LoopFlight f, LaunchTable.Launch launch, double share, out double endUT)
        {
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(f.Unit, launch.UT + 1.0, out double launchUT, out endUT));
            Assert.Equal(launch.UT, launchUT, 2);
            return launchUT + share * (endUT - launchUT);
        }

        private void BuildAt(LoopFlight f, double ut)
        {
            f.Mission = RouteBackingMission.BuildMission(f.Route, ut);
            f.BuildAgain(ut);
            Assert.True(f.Refusal == null, f.Refusal);
        }

        private static List<ProbeGhost> Shown(LoopFlight f, double ut)
        {
            GhostPlaybackLogic.LoopUnit built = f.Unit;
            f.SetUnit(built.At(ut));
            List<ProbeGhost> shown = new ReplayProbe(f).Flight(ut).Where(g => g.Placed).ToList();
            f.SetUnit(built);
            return shown;
        }

        private void AssertStands(List<ProbeGhost> was, List<ProbeGhost> now, double limitMeters, double after, double of)
        {
            Assert.True(now.Count >= was.Count, was.Count + " -> " + now.Count + " ships at " + after.ToString("F0", IC) + " of " + of.ToString("F0", IC));
            foreach (ProbeGhost g in was)
            {
                double moved = now.Where(n => n.Body == g.Body).Select(n => (n.Pos - g.Pos).magnitude).DefaultIfEmpty(double.PositiveInfinity).Min();
                // Its last minutes were drawn towards the station as it stood, some seconds of its way from the path.
                Assert.True(moved < (g.Approach == StationApproachStretch.None ? limitMeters : 3000.0), string.Format(IC, "{0:F0} m off at {1:F0} s of {2:F0}, recorded {3:F1} at {4}", moved, after, of, g.ReplayUT, g.Body));
            }
        }

        // catches: a loop between stations of two moons that asks for more than its route does, and one that stops or
        // jumps to the live station when that was moved: it goes on by the recorded orbit.
        [Theory]
        [InlineData("mun-station-minmus-station")]
        [InlineData("minmus-station-mun-base")]
        [InlineData("laythe-base-vall-station")]
        public void ALoop_LeavesWhenItsStationsAndMoonsLineUp_AlsoWhenARealStationIsGoneFromItsOrbit(string name)
        {
            LoopFlight f = Play(name, false);
            Assert.Contains(lines, l => l.Contains("method=turned-to-moon") || l.Contains("method=moon-station"));
            List<LaunchTable.Launch> before = LaunchTable.First(f.Unit, 20);
            Assert.InRange((before[19].UT - before[0].UT) / 19.0 / 21600.0, 0.0, 60.0);
            world.RemoveStation(world.StationPids.First(p => !world.StationOnSurface(p)));
            f.BuildAgain(f.NowUT);
            Assert.True(f.Refusal == null, f.Refusal);
            List<LaunchTable.Launch> after = LaunchTable.First(f.Unit, 20);
            Assert.Equal(before.Select(l => Math.Round(l.UT, 3)), after.Select(l => Math.Round(l.UT, 3)));
        }

        /// <summary>The marker on the map stands where the flight scene draws the ship, at the moon whose part of the path
        /// turns with a station, at the other one and between them.</summary>
        [Theory]
        [InlineData("mun-station-minmus-station")]
        [InlineData("mun-minmus-stations-and-home")]
        public void TheMap_ShowsTheShipWhereItFlies(string name)
        {
            LoopFlight f = Play(name, true);
            var probe = new ReplayProbe(f);
            var seen = new Dictionary<string, int>();
            foreach (LaunchTable.Launch launch in LaunchTable.First(f.Unit, 2))
                for (int k = 1; k < 200; k++)
                {
                    double live = launch.UT + (f.Unit.SpanEndUT - f.Unit.SpanStartUT) * k / 200.0;
                    foreach (ProbeGhost g in probe.Flight(live).Where(g => g.Placed && g.Approach == StationApproachStretch.None))
                    {
                        if (!probe.Map(g.Member, live, out ProbeGhost m) || !m.Placed || m.Body != g.Body)
                            continue;
                        Assert.True((m.Pos - g.Pos).magnitude < 10.0, string.Format(
                            IC, "{0:F1} m off at {1}, recorded {2:F1}", (m.Pos - g.Pos).magnitude, g.Body, g.ReplayUT));
                        seen.TryGetValue(g.Body, out int n);
                        seen[g.Body] = n + 1;
                    }
                }
            output.WriteLine(string.Join(" ", seen));
            Assert.True(seen.Count == 3 && seen.Values.All(n => n >= 5), string.Join(" ", seen));
        }

        // catches: an aimed coast on the epoch of the recorded rest of it. The map check tells by the epoch which of two
        // orbits is drawn, and took the frame in which the ship passes from the one to the other for a wrong line (FFL-57).
        [Theory]
        [InlineData("mun-station-minmus-station")]
        [InlineData("mun-minmus-stations-and-home")]
        public void NoAimedCoast_SharesItsEpochWithTheOrbitBesideIt(string name)
        {
            LoopFlight f = Play(name, true);
            int aimed = 0;
            foreach (LaunchTable.Launch launch in LaunchTable.First(f.Unit, 3))
                foreach (Recording rec in f.Committed)
                {
                    if (!f.Unit.Launches.TryGetAimedLaunch(launch.Cycle, out MoonTurn moon, out MoonLaunch aim)
                        || !moon.TryGetAimedSegments(rec.RecordingId, rec.OrbitSegments, aim, out List<OrbitSegment> drawn, out _))
                        continue;
                    aimed += drawn.Count(s => s.isAimedCoast);
                    for (int i = 1; i < drawn.Count; i++)
                        if (drawn[i].isAimedCoast || drawn[i - 1].isAimedCoast)
                            Assert.True(Math.Abs(drawn[i].epoch - drawn[i - 1].epoch) > 60.0, string.Format(
                                IC, "launch {0}: two orbits that meet at {1:F1} on epoch {2:F1}", launch.Cycle, drawn[i].startUT, drawn[i].epoch));
                }
            Assert.True(aimed >= 6, aimed + " aimed coasts");
        }

        // ------------------------------------------------------------------ the station's clock

        private static MoonTour.StationStop StopAt(
            double inclination, double meetingUT, double eccentricity = 0.0, double leadSeconds = 0.0, int station = 0, double driftRadians = 0.0)
        {
            var orbit = new OrbitSegment
            {
                bodyName = "Mun", inclination = inclination, eccentricity = eccentricity, semiMajorAxis = 250e3,
                longitudeOfAscendingNode = 40.0, argumentOfPeriapsis = 25.0, meanAnomalyAtEpoch = 0.7, epoch = 1000.0,
            };
            const double Mu = 6.5138398e10;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit, Mu, out BallisticExtrapolator.TwoBodyOrbit o));
            o.GetStateAtUT(meetingUT, out Vector3d at, out Vector3d _);
            orbit.meanAnomalyAtEpoch += driftRadians;
            return MissionLoopUnitBuilder.TourStop(
                station, new StationMeetingPoint { BodyName = "Mun", UT = meetingUT, Inertial = at },
                new StationLiveOrbit { Found = true, Elements = orbit, BodyGravParameter = Mu },
                new TrajectoryMath.BoundaryFrame.BodyRotation { BodyName = "Mun", Rotates = true, RotationPeriod = 138984.376 },
                leadSeconds, 1.0, driftRadians / (2.0 * Math.PI) * o.Period);
        }

        // catches: answers kept by the numbers of a clock (MoonsArrivalAim) that are handed to a flight whose meetings differ.
        [Theory]
        [InlineData(5000.0, 2900.0, 9000.0)]
        [InlineData(5000.0, 0.0, 9900.0)]
        public void TheNumbersOfAClock_HoldEveryMeetingAndItsLead(double firstUT, double leadSeconds, double laterUT)
        {
            Assert.Equal(Numbers(5000.0, 0.0, 9000.0), Numbers(5000.0, 0.0, 9000.0));
            Assert.NotEqual(Numbers(5000.0, 0.0, 9000.0), Numbers(firstUT, leadSeconds, laterUT));

            double[] Numbers(double first, double lead, double later)
            {
                MoonTour.StationClock clock = MoonTour.StationClock.TryRead(StopAt(20.0, first, leadSeconds: lead), 0.0, out string reason);
                Assert.True(clock != null, reason);
                Assert.True(clock.TryAdd(StopAt(20.0, later)));
                return clock.Numbers().ToArray();
            }
        }

        private const double MunTurn = 2.0 * Math.PI / 138984.376;

        // catches: a clock that runs the wrong way for a station that goes round against the moon, and one that brings the
        // meeting point beside a tilted or stretched station by its mean lap only.
        [Theory]
        [InlineData(0.0, 0.0, 1000.0, true)]
        [InlineData(180.0, 0.0, 1000.0, true)]
        [InlineData(0.0, 0.01, 20000.0, true)]
        [InlineData(2.0, 0.0, 20000.0, true)]
        [InlineData(10.0, 0.0, 20000.0, false)]
        [InlineData(170.0, 0.0, 20000.0, false)]
        public void TheClock_BringsTheMeetingPointBesideTheStation(double inclination, double eccentricity, double farthest, bool always)
        {
            // A ship with a long approach may move across to the station; one without is beside it to begin with.
            MoonTour.StationStop stop = StopAt(inclination, 5000.0, eccentricity, farthest > 1000.0 ? 2900.0 : 0.0);
            MoonTour.StationClock clock = MoonTour.StationClock.TryRead(stop, MunTurn, out string why);
            Assert.True(clock != null, why);
            Assert.Equal(inclination < 90.0, clock.Rate > 0.0);
            Assert.Equal(0.0, clock.TurnAt(0.0), 9);
            Assert.True(clock.IsMet(0.0));
            BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                stop.Live.Elements, stop.Live.BodyGravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit);
            int met = 0;
            const int Steps = 400;
            for (int i = 1; i <= Steps; i++)
            {
                double offset = i * 7919.0, turn = clock.TurnAt(offset);
                Assert.InRange(turn - MunTurn * offset, -Math.PI - 1e-9, Math.PI + 1e-9);
                if (!clock.IsMet(offset))
                    continue;
                met++;
                orbit.GetStateAtUT(5000.0 + offset, out Vector3d at, out Vector3d _);
                // Never farther than the station may have moved and the ship still find it.
                Assert.InRange((MoonBend.Turn(stop.Meeting.Inertial, turn) - at).magnitude, 0.0, farthest);
            }
            output.WriteLine(met + " of " + Steps);
            Assert.True(always ? met == Steps : met > 5 && met < Steps / 2, met + " of " + Steps);
        }

        // catches: a station judged to fly another way than recorded because it is elsewhere on the same orbit.
        [Theory]
        [InlineData(0.2)]
        [InlineData(-1.5)]
        [InlineData(3.1)]
        public void AStationFurtherAlongItsOrbit_IsMetAsOften(double drift)
        {
            MoonTour.StationClock clock = MoonTour.StationClock.TryRead(StopAt(0.0, 5000.0, driftRadians: drift), MunTurn, out string why);
            Assert.True(clock != null, why);
            for (int i = 1; i <= 400; i++)
                Assert.True(clock.IsMet(i * 7919.0), "launch " + i);
        }

        // One turn at a moon fits one station, and no station where the ground has to keep its places.
        [Fact]
        public void AMoonWithTwoStations_OrAStationAndGround_IsNotTimed()
        {
            MoonTour Tour(params string[] touched)
            {
                var trip = new MoonTrip
                {
                    PlanetName = "Kerbin", MoonName = "Mun", Moons = new[] { "Mun", "Minmus" }, Touched = new HashSet<string>(touched),
                    CrossingUTs = new[] { 9000.0, 90000.0 },
                    ShipCrossings = new[]
                    {
                        new MoonTrip.Crossing { Ship = 1, UT = 9000.0, From = "Mun", To = "Kerbin" },
                        new MoonTrip.Crossing { Ship = 1, UT = 90000.0, From = "Kerbin", To = "Minmus" },
                    },
                };
                MoonTour tour = MoonTour.TryRead(
                    trip, (IMoonOrbitSource)world.Bodies, (IStationGeometrySource)world.Bodies, world.Bodies, out string unread);
                Assert.True(tour != null, unread);
                return tour;
            }
            MoonTour.StationStop first = StopAt(0.0, 5000.0), again = StopAt(0.0, 8000.0), other = StopAt(0.0, 6000.0, station: 1), far = StopAt(0.0, 6000.0);
            far.Moon = "Ike";

            MoonTour once = Tour();
            Assert.True(once.TryTimeTo(new[] { first, again }, out string why), why);
            Assert.True(once.MeetsStations);
            Assert.False(Tour().TryTimeTo(new[] { first, other }, out why));
            Assert.Equal("the flight meets two stations round Mun", why);
            Assert.False(Tour("Mun").TryTimeTo(new[] { first }, out why));
            Assert.Equal("the flight meets a station round Mun and stays over its ground", why);
            Assert.False(Tour().TryTimeTo(new[] { far }, out why));
            Assert.Equal("the station round Ike is not at a moon of the flight", why);
            Assert.True(Tour().TryTimeTo(new MoonTour.StationStop[0], out _));
        }

        private sealed class ChangedWorld : LaunchPlannerTests.ChangedStations, IMoonOrbitSource
        {
            private readonly IMoonOrbitSource moons;
            public ChangedWorld(IBodyInfo of) : base(of) { moons = (IMoonOrbitSource)of; }
            public StationLiveOrbit ReadBodyOrbit(string body) => moons.ReadBodyOrbit(body);
        }

        // catches: a route timed by the moons alone although one of its stations is gone.
        [Fact]
        public void AStationOutOfItsPlace_LeavesTheRouteToItsHold()
        {
            LaunchMethod method = MissionLoopUnitBuilder.LaunchMethods.Single(m => m.Name == "turned-to-moon");
            LaunchPlanRequest taken = LaunchPlannerTests.RequestOf(() => Play("mun-station-minmus-station", true));
            Assert.Null(method.Apply(taken, LaunchPlan.AsRecorded(1.0, 2.0, 3.0)));
            void Refuses(string token, LaunchPlannerTests.Change change) => LaunchPlannerTests.Refuses(method, taken, token, change);
            Refuses("station-not-locked", (ref LaunchPlanRequest r) => r.OriginLock.Match.Class = StationOrbitClass.Moved);
            Refuses("station-not-locked", (ref LaunchPlanRequest r) => r.StationLock.State = StationLockState.NotMatched);
            // Round the moon's poles it never comes back over the turned path.
            Refuses("moon-out-of-place", (ref LaunchPlanRequest r) =>
                r.Bodies = new ChangedWorld(r.Bodies) { Orbit = o => { o.Elements.inclination = 85.0; return o; } });
        }

        // catches: a route that holds for no station when the one it flies on to, round another moon, is gone.
        [Fact]
        public void TheStationItFliesOnTo_IsReadForTheHold()
        {
            LoopFlight f = Play("mun-minmus-stations-and-home", true);
            Assert.Contains(lines, l => l.Contains("method=moon-station"));
            Assert.True(StationLoopCancel.TryGetRouteBackingNextReading(f.Mission.Id, out StationLoopReading next));
            Assert.False(next.NotMatched);
            Assert.Equal(2710513000u, next.StationPid);
        }
    }
}
