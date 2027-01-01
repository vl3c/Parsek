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
    /// A flight round the Sun that docks with a tilted or stretched station of its target and then comes down to the target's
    /// own ground (<see cref="GroundWaitArrivalAim"/>): the arrival is turned to the station alone, and the ship stays docked
    /// there until the ground has brought its landing place back under the station's orbit.
    /// </summary>
    [Collection("Sequential")]
    public class TiltedStationThenGroundTests : IDisposable
    {
        private const int Launches = 12;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public TiltedStationThenGroundTests(ITestOutputHelper output)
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

        private static readonly Stop Pad = Stop.Ground("Kerbin", -0.0972, -74.5577);

        private static Stop A(double tilt, double stretch = 0.0, string planet = "Duna", double height = 200e3)
            => Stop.Station("A", planet, height, tilt, stretch);

        private LoopFlight Played(bool route, params Stop[] stops)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            f.Name = "a tilted station, then the ground";
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            LoopFlight l = ForgedFlights.Play(world, f, route);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        private static GroundWaitArrivalAim AimOf(LoopFlight l) => l.Unit.ReaimPlan?.MoonAim as GroundWaitArrivalAim;

        private AuditResult Audit(LoopFlight l, int launches)
        {
            AuditResult audit = RuleAudit.Run(l, launches);
            foreach (string s in log.Where(s => s.Contains("comes down") || s.Contains("landing turn") || s.Contains("no turn over the ground")).Distinct().Take(8))
                output.WriteLine(s.Substring(0, Math.Min(500, s.Length)));
            output.WriteLine(audit.Table());
            return audit;
        }

        private void WaitsForTheGround(LoopFlight l)
        {
            foreach (string s in log.Where(s => s.Contains("comes down") || s.Contains("landing turn") || s.Contains("no turn over the ground")).Distinct().Take(8))
                output.WriteLine(s.Substring(0, Math.Min(500, s.Length)));
            Assert.NotNull(AimOf(l));
            Assert.True(l.Unit.ReaimPlan.Value.LandsFromUT.HasValue);
        }

        // With `edgeJumps`, the jump at the planet's edge of a station that no turn follows is let be.
        // Beside the ghost of a station that is not there the step to the way down shows, as after laps in an orbit.
        private static void Fits(LoopFlight l, AuditResult audit, bool edgeJumps = false, uint but = 0u)
        {
            if (!edgeJumps)
                Assert.InRange(audit.WorstEdgeFraction, 0.0, 0.001);
            foreach (LoopEventKind kind in new[] { LoopEventKind.Dock, LoopEventKind.Undock, LoopEventKind.Landing })
            {
                Assert.True(audit.Of(kind).Any(), "no " + kind);
                foreach (AuditRow r in audit.Of(kind).Where(r => but == 0u || r.Event.StationPid != but))
                    Assert.True(r.MissMeters < 5.0, r.Event.Name + " of launch " + r.Launch + " misses by " + r.MissMeters.ToString("F1", IC) + " m " + r.Reason);
            }
            Assert.InRange(audit.WorstJump, 0.0, but == 0u ? 100.0 : LandingWait.MaxGapShare * 520e3);
            Assert.All(audit.Launches, a => Assert.Empty(a.Unplaced));
            Assert.All(audit.Launches, a => Assert.Empty(a.Missing));
            for (int i = 1; i < audit.Launches.Count; i++)
                Assert.True(l.Unit.Launches.EndUT(i - 1) < audit.Launches[i].LaunchUT, "launch " + i + " goes before the one before is over");
        }

        // catches: a landing after a tilted station that the ship jumps to, and a dock beside the station.
        [Theory]
        [InlineData(5.0, 0.0, false)]
        [InlineData(5.0, 0.0, true)]
        [InlineData(20.0, 0.01, false)]
        [InlineData(20.0, 0.01, true)]
        [InlineData(150.0, 0.0, false)]
        public void EveryLaunchDocksAndLands(double tilt, double stretch, bool route)
        {
            LoopFlight l = route ? Played(true, Pad, A(tilt, stretch), Stop.AtBase("B", "Duna")) : Played(false, Pad, A(tilt, stretch), Stop.Ground("Duna"));
            WaitsForTheGround(l);
            AuditResult audit = Audit(l, Launches);
            Assert.Equal(Launches, audit.Launches.Count);
            Fits(l, audit);
        }

        // A steep station seldom has no turn that brings the launch in from where it comes, with the ground after it or
        // without: that launch jumps at the planet's edge.
        [Theory]
        [InlineData(60.0)]
        [InlineData(88.0)]
        public void AfterASteepStation_TheDockAndTheLandingFit(double tilt)
        {
            LoopFlight l = Played(false, Pad, A(tilt), Stop.Ground("Duna"));
            WaitsForTheGround(l);
            AuditResult audit = Audit(l, Launches);
            Fits(l, audit, edgeJumps: true);
            Assert.True(audit.Of(LoopEventKind.Edge).Count(r => r.SphereFraction > 0.001) <= 1);
        }

        // A station over the same ground after 16 laps alone, and a level one that needs nearly as long for a lap as the ground.
        // catches: a station that no turn, or none within a few laps, has in place together with the ground.
        [Theory]
        [InlineData(20.0, 1.0 / 16.0)]
        [InlineData(0.0, 0.9)]
        [InlineData(0.0, 1.1)]
        public void AStationInStepWithTheGround_IsWaitedForToo(double tilt, double lapInDays)
        {
            double lap = world.Bodies.RotationPeriod("Duna") * lapInDays / (2.0 * Math.PI);
            double height = Math.Pow(world.Bodies.GravParameter("Duna") * lap * lap, 1.0 / 3.0) - world.Bodies.Radius("Duna");
            LoopFlight l = Played(false, Pad, A(tilt, 0.0, "Duna", height), Stop.Ground("Duna"));
            WaitsForTheGround(l);
            Fits(l, Audit(l, 6));
        }

        // Down to the ground, and up again to where it was docked.
        [Fact]
        public void AndBackUpToTheStation()
        {
            LoopFlight l = Played(false, Pad, A(15.0), Stop.Ground("Duna"), Stop.Again("A"));
            WaitsForTheGround(l);
            Fits(l, Audit(l, 6));
        }

        // A probe let go on the way down is recorded for a minute and then drawn on to the end of the flight (LoopTails).
        // catches: that part turned with the way in and not with the ground, so that the probe leaves the ship by planet radii.
        [Theory]
        [InlineData(5.0)]
        [InlineData(45.0)]
        public void AProbeLeftOnTheWayDown_IsDrawnOnBesideTheShip_PastItsRecording(double tilt)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, Pad, A(tilt), Stop.Ground("Duna"));
            f.Name = "a probe left on the way down";
            f.AddStationsTo(world);
            f.PutInStore();
            OrbitSegment down = f.Committed.SelectMany(r => r.OrbitSegments).Where(o => o.bodyName == "Duna").OrderBy(o => o.startUT).Last();
            double partsUT = down.startUT + 0.3 * (down.endUT - down.startUT);
            ProbeLetGo.Add(world, f, partsUT, 10.0, (p, v, mu) => v * 1.0001, 60.0).Recording.TerminalStateValue = TerminalState.Orbiting;
            HashSet<string> excluded = f.AsLoopMission().ExcludedIntervalKeys;
            LoopFlight l = LoopFlight.FromStore(world, f.Name).Loop(m => m.ExcludedIntervalKeys.UnionWith(excluded));
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.NotNull(AimOf(l));
            int member = l.Committed.FindIndex(r => r.RecordingId == "probe");
            Assert.True(l.Unit.TryGetDrawnTail(member, out double untilUT, out _) && untilUT >= down.endUT);
            var probe = new ReplayProbe(l);
            RuleAudit.Film film = RuleAudit.Play(l, 4);
            foreach (AuditRow landing in film.Result.Of(LoopEventKind.Landing))
                foreach (double before in new[] { 0.5 * (down.endUT - partsUT), 60.0 })
                {
                    double live = landing.LiveUT - (landing.Event.UT - down.endUT) - before;
                    var at = new List<ProbeGhost>();
                    probe.Member(member, live, at, landing.Launch);
                    ProbeGhost left = Assert.Single(at.Where(g => g.Placed && g.Cycle == landing.Launch));
                    Assert.True(film.Where(landing.Launch, live, out ProbeGhost ship));
                    double apart = (left.Pos - ship.Pos).magnitude;
                    output.WriteLine("launch " + landing.Launch + ", " + before.ToString("F0", IC) + " s before the end of the coast: "
                        + apart.ToString("F0", IC) + " m apart");
                    Assert.True(left.ReplayUT > l.Committed[member].EndUT);
                    Assert.InRange(apart, 0.0, 1000.0);
                }
        }

        // catches: a stretched station read as one that no turn follows, so that the ship jumps at the planet's edge; and, on an orbit
        // so stretched that none does, launches that do not come in as recorded.
        [Theory]
        [InlineData(0.0, 0.05, false)]
        [InlineData(30.0, 0.05, false)]
        [InlineData(0.0, 0.6, true)]
        public void AfterAStretchedStation_TheDockAndTheLandingFit(double tilt, double stretch, bool onlyWaits)
        {
            LoopFlight l = Played(false, Pad, A(tilt, stretch), Stop.Ground("Duna"));
            // Level, it is turned to the station and the ground at once, as a round one is.
            if (tilt > 0.0 || onlyWaits)
            {
                WaitsForTheGround(l);
                Assert.Equal(onlyWaits, AimOf(l).OnlyWaits);
            }
            Fits(l, Audit(l, 6), edgeJumps: onlyWaits);
        }

        [Theory]
        [InlineData("Eve", 200e3)]
        [InlineData("Moho", 100e3)]
        [InlineData("Dres", 60e3)]
        public void AtOtherPlanetsToo(string planet, double height)
        {
            LoopFlight l = Played(false, Pad, A(15.0, 0.0, planet, height), Stop.Ground(planet));
            WaitsForTheGround(l);
            Fits(l, Audit(l, 6));
        }

        // A stay in samples has no orbit of its own to go on round.
        [Fact]
        public void AStayRecordedInSamples_WaitsToo()
        {
            LoopFlight l;
            ForgeWriter.SampledStays = 1;
            try { l = Played(false, Pad, A(15.0), Stop.Ground("Duna")); }
            finally { ForgeWriter.SampledStays = 0; }
            WaitsForTheGround(l);
            Assert.True(AimOf(l).StayOrbit.HasValue);
            Fits(l, Audit(l, 6));
        }

        // catches: a launch that leaves its station on the pass the other way (a place is passed northbound and southbound), one
        // with too little time before the next launch to wait for a good pass (Moho turns once in 56 days, so two ships share
        // its windows), and one too far from its way down to be led there.
        [Theory]
        [InlineData("Moho", 15.0, 100e3, false)]
        [InlineData("Moho", 45.0, 100e3, false)]
        [InlineData("Moho", 80.0, 100e3, true)]
        [InlineData("Dres", 85.0, 60e3, false)]
        [InlineData("Duna", 75.0, 1500e3, true)]
        [InlineData("Eve", 140.0, 3000e3, false)]
        public void TheShipLeavesTheStationOnItsRecordedCourse(string planet, double tilt, double height, bool route)
        {
            LoopFlight l = Played(route, Pad, A(tilt, 0.0, planet, height), route ? Stop.AtBase("B", planet) : Stop.Ground(planet));
            WaitsForTheGround(l);
            uint pid = l.Unit.ReaimPlan.Value.ArrivalStationPid;
            RuleAudit.Film film = RuleAudit.Play(l, 12);
            foreach (AuditRow u in film.Result.Of(LoopEventKind.Undock).Where(r => r.Event.StationPid == pid))
            {
                double at = u.LiveUT + 60.0;
                Assert.True(film.Where(u.Launch, at, out ProbeGhost a) & film.Where(u.Launch, at + 0.5, out ProbeGhost b));
                Vector3d around = world.BodyPos(planet, at + 0.5) - world.BodyPos(planet, at);
                double off = Vector3d.Angle(b.Pos - a.Pos - around, world.StationPos(pid, at + 0.5) - world.StationPos(pid, at) - around);
                output.WriteLine("launch " + u.Launch + " waits " + l.Unit.ArrivalTurnSource.SecondWait.Seconds(u.Launch).ToString("F0", IC)
                    + " s, " + off.ToString("F1", IC) + " degrees off the station's course");
                Assert.InRange(off, 0.0, 6.0);
            }
            Assert.InRange(film.Result.WorstJump, 0.0, 100.0);
            Assert.True(film.Result.Of(LoopEventKind.Landing).Concat(film.Result.Of(LoopEventKind.Dock)).All(r => r.MissMeters < 5.0));
        }

        // catches: a launch, one in many, that leaves its station far from its way down.
        [Theory]
        [InlineData(5.0, 200e3)]
        [InlineData(30.0, 120e3)]
        [InlineData(75.0, 400e3)]
        public void OverManyLaunches_TheShipLeavesNearItsWayDown_WithItsStationThere(double tilt, double height)
        {
            LoopFlight l = Played(false, Pad, A(tilt, 0.0, "Duna", height), Stop.Ground("Duna"));
            WaitsForTheGround(l);
            GroundWaitArrivalAim aim = AimOf(l);
            int far = 0;
            var days = new List<double>();
            for (long k = 0; k < 200; k++)
            {
                days.Add(l.Unit.ArrivalTurnSource.SecondWait.Seconds(k) / 65517.859375);
                Assert.True(l.Unit.Launches.EndUT(k) < l.Unit.Launches.LaunchUT(k + 1), "launch " + k + " is not over when the next one goes");
                Assert.InRange(l.Unit.ArrivalTurnSource.SecondWait.Seconds(k), 0.0, aim.LongestWaitSeconds);
            }
            var any = new Random(7);
            for (int i = 0; i < 2000; i++)
            {
                double shift = any.NextDouble() * 1e8, psi = any.NextDouble() * 360.0 - 180.0;
                Assert.InRange(aim.WaitSeconds(shift, psi), 0.0, aim.LongestWaitSeconds);
                if (aim.InWindow(shift).Describe(psi).Contains("no pass is near enough"))
                    far++;
            }
            days.Sort();
            output.WriteLine("days of Duna docked: half under " + days[100].ToString("F2", IC) + ", nine in ten under " + days[180].ToString("F2", IC)
                + ", most " + days[199].ToString("F2", IC));
            output.WriteLine("longest " + aim.LongestWaitSeconds.ToString("F0", IC) + " s, far " + far + " of 2000, " + aim);
            Assert.Equal(0, far);
        }

        // catches: a loop that stops, or launches at other times, because the station is not where it was.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AStationThatWasMovedOrLost_ALoopGoesOnWithAGhostOfIt(bool moved)
        {
            LoopFlight l = Played(false, Pad, A(15.0), Stop.Ground("Duna"));
            string there = LaunchesOf(l);
            uint pid = l.Unit.ReaimPlan.Value.ArrivalStationPid;
            Change(pid, moved);
            LoopFlight again = Again(l);
            Assert.Equal(there, LaunchesOf(again));
            WaitsForTheGround(again);
            Assert.True(again.Unit.ReaimPlan.Value.ArrivalStationAsRecorded);
            Fits(again, Audit(again, 6), but: pid);
        }

        // catches: a supply route that flies to a station that is not there, hands over its cargo without the wait there, or
        // never flies again when the station is back.
        [Fact]
        public void ARoute_HoldsWhileItsStationIsAway_AndGoesOnWhenItIsBack()
        {
            LoopFlight l = Played(true, Pad, A(15.0), Stop.AtBase("B", "Duna"));
            string there = LaunchesOf(l);
            double[] waits = WaitsOf(l);
            uint pid = l.Unit.ReaimPlan.Value.ArrivalStationPid;
            OrbitSegment orbit = world.StationOrbit(pid);
            Assert.False(RouteStationOrbitGate.TryGetHold(l.Route, l.Mission.Id, out _, out _, out _));
            Change(pid, true);
            LoopFlight held = Again(l);
            Assert.True(RouteStationOrbitGate.TryGetHold(l.Route, l.Mission.Id, out _, out _, out _));
            WaitsForTheGround(held);
            Assert.Equal(waits, WaitsOf(held));
            world.RemoveStation(pid);
            world.AddStation(pid, null, "back", orbit);
            Assert.Equal(there, LaunchesOf(Again(l)));
            Assert.False(RouteStationOrbitGate.TryGetHold(l.Route, l.Mission.Id, out _, out _, out _));
        }

        private static double[] WaitsOf(LoopFlight l)
            => Enumerable.Range(0, 5).Select(k => Math.Round(l.Unit.ArrivalTurnSource.SecondWait.Seconds(k), 1)).ToArray();

        // catches: the next run's length told without its wait at the station.
        [Fact]
        public void TheLengthOfTheNextRun_HoldsItsWaitAtTheStation()
        {
            LoopFlight l = Played(true, Pad, A(15.0), Stop.AtBase("B", "Duna"));
            AuditResult audit = Audit(l, 4);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => l.Unit;
            try
            {
                for (long k = 1; k < 4; k++)
                {
                    double launchUT = audit.Launches[(int)k].LaunchUT;
                    double dockUT = audit.Rows.Where(r => r.Launch == k && r.Event.Kind == LoopEventKind.Dock).Max(r => r.LiveUT);
                    Assert.InRange(launchUT + RouteOrchestrator.NextRunTransitSeconds(l.Route, launchUT - 100.0) - dockUT, -30.0, 30.0);
                }
            }
            finally { RouteOrchestrator.LoopUnitResolverForTesting = null; }
        }

        // catches: a level station that no longer has the ground in place with it by one turn, and waits docked for nothing.
        [Fact]
        public void AfterALevelStation_OneTurnStillHasBoth()
        {
            LoopFlight l = Played(false, Pad, A(0.0), Stop.Ground("Duna"));
            Assert.Null(AimOf(l));
            Assert.Null(l.Unit.ArrivalTurnSource?.SecondWait);
            Fits(l, Audit(l, 4));
        }

        // catches: a wait for a flight it does not fit, and one left out without a word.
        [Fact]
        public void WithAnotherStationInBetween_ItDoesNotWait_AndTheLogSaysWhy()
        {
            LoopFlight l = Played(false, Pad, A(15.0), Stop.Station("B", "Duna", 60e3), Stop.Ground("Duna"));
            Audit(l, 2);
            Assert.Null(AimOf(l));
            Assert.False(l.Unit.ReaimPlan?.LandsFromUT.HasValue);
            Assert.Contains(log, s => s.Contains("does not wait docked: it goes on to another station first"));
        }

        // catches: a run launched by an earlier version that starts to wait at the station halfway.
        [Fact]
        public void ARunLaunchedByAnEarlierVersion_KeepsItsClock()
        {
            LoopFlight l = Played(false, Pad, A(15.0), Stop.Ground("Duna"));
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                l.Mission, l.Trees, l.Committed, 30.0, world.Bodies, TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit earlier));
            Assert.Null(earlier.ArrivalTurnSource?.SecondWait);
            Assert.False(earlier.ReaimPlan?.LandsFromUT.HasValue == true);
        }

        private static string LaunchesOf(LoopFlight f) => string.Join(" ", LaunchTable.First(f.Unit, 5).Select(l => l.UT.ToString("F1", IC)));

        private void Change(uint pid, bool moved)
        {
            OrbitSegment orbit = world.StationOrbit(pid);
            world.RemoveStation(pid);
            orbit.semiMajorAxis *= 1.5;
            if (moved)
                world.AddStation(pid, null, "moved", orbit);
        }

        // The same flight, built again in the same session.
        private LoopFlight Again(LoopFlight f) => new LoopFlight
        {
            World = world, Name = f.Name, Tree = f.Tree, Trees = f.Trees, Committed = f.Committed, Mission = f.Mission,
            Route = f.Route, NowUT = f.NowUT,
        }.Build();
    }
}
