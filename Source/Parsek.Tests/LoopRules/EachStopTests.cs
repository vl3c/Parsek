using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights near one planet that wait at each stop until the next one is in place (route-and-loop-rules.md, "Where a wait goes"), above all
    /// those to two stations round one moon.</summary>
    [Collection("Sequential")]
    public class EachStopTests : IDisposable
    {
        private const double DaySeconds = 21600.0;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public EachStopTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private LoopFlight Play(string name, bool route = false)
        {
            MissionLoopUnitBuilder.SuppressLogging = false;
            LoopFlight f = ForgedFlights.Play(world, name, route);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        // catches: one of the two stations met and the other passed up to 520 km beside, or a launch once a year.
        [Theory]
        [InlineData("kerbin-two-mun-stations", false, 5.0)]
        [InlineData("kerbin-two-mun-stations", true, 5.0)]
        [InlineData("kerbin-two-minmus-stations", true, 14.0)]
        [InlineData("kerbin-mun-station-ground-station", true, 14.0)]
        [InlineData("kerbin-minmus-ground-station", false, 14.0)]
        [InlineData("kerbin-two-mun-stations-mun-ground", false, 14.0)]
        [InlineData("kerbin-two-mun-stations-low-orbit-kerbin", false, 5.0)]
        [InlineData("kerbin-two-mun-stations-low-orbit-kerbin-station", false, 6.0)]
        [InlineData("kerbin-two-mun-stations-low-orbit-kerbin-station", true, 6.0)]
        public void EveryStopIsMet_AndAShipLeavesOften(string name, bool route, double mostDays)
        {
            LoopFlight f = Play(name, route);
            Assert.Contains(log, l => l.Contains("method=each-stop"));
            AuditResult audit = RuleAudit.Run(f, 8, f.NowUT);
            // Down to the ground from a station on another tilt than the pole it leaves up to 300 m beside it.
            List<RuleBreak> broken = Situations.Judge(f, audit).Where(b => !(name.EndsWith("mun-ground") && (b.Rule == LoopRule.Dock || b.Rule == LoopRule.Jump) && b.Size < 300.0)).ToList();
            Assert.True(broken.Count == 0, string.Join("; ", broken) + "\n" + audit.Table());
            Assert.InRange(audit.LongestSpacing / DaySeconds, 0.0, mostDays);
        }

        private static Stop Pad => Stop.Ground("Kerbin", -0.0972, -74.5577);
        private static Stop Low(double altitude, double laps = 1.0) => Stop.Orbit("Kerbin", altitude, laps);
        private static Stop Station(string name, string body, double altitude) => Stop.Station(name, body, altitude);

        private static readonly Dictionary<string, Func<Stop[]>> Flights = new Dictionary<string, Func<Stop[]>>
        {
            ["back at the first station, then a second one and back"] = () => new[] { Pad, Station("K", "Kerbin", 200e3), Stop.Ground("Mun"), Stop.Again("K"), Station("L", "Kerbin", 350e3), Stop.Again("K") },
            ["back at the first station, then a second one and home"] = () => new[] { Pad, Station("K", "Kerbin", 200e3), Stop.Ground("Mun"), Stop.Again("K"), Station("L", "Kerbin", 350e3), Pad },
            ["to the Mun twice, then a second station"] = () => new[] { Pad, Station("K", "Kerbin", 200e3), Stop.Ground("Mun"), Stop.Again("K"), Stop.Ground("Mun"), Stop.Again("K"), Station("L", "Kerbin", 350e3) },
            ["two Mun stations, a part of a lap and home"] = () => new[] { Pad, Low(100e3, 1.3), Station("M", "Mun", 30e3), Station("O", "Mun", 60e3), Low(100e3, 0.2), Stop.Ground("Kerbin", 0.0, -30.0, 600.0) },
            // Laps near the next station's own orbit: a ship that waits there for a turned path to it comes no nearer for weeks.
            ["two Mun stations, then laps beside the next one"] = () => new[] { Pad, Low(100e3), Station("M", "Mun", 30e3), Station("O", "Mun", 60e3), Low(199e3, 2.5), Station("K", "Kerbin", 200e3) },
            ["two Mun stations, a low orbit, then laps beside the next one"] = () => new[] { Pad, Low(100e3), Station("M", "Mun", 30e3), Station("O", "Mun", 60e3), Low(100e3, 2.5), Low(200e3, 1.5), Station("K", "Kerbin", 200e3) },
            // The station goes round nearly as the ship does, now faster and now slower: at the wrong moment the laps to it take weeks.
            ["two Mun stations, laps, then a stretched station near them"] = () => new[] { Pad, Low(100e3), Station("M", "Mun", 30e3), Station("O", "Mun", 60e3), Low(215e3, 1.5), Stop.Station("K", "Kerbin", 200e3, double.NaN, 0.005) },
            // The coast up to this station is so nearly round that it reads as a second orbit to wait in, with nothing to be in place between the two.
            ["two Mun stations, a tilted low orbit, then a station a little above it"] = () => new[] { Pad, Low(100e3, 1.3), Station("M", "Mun", 30e3), Station("O", "Mun", 60e3), Stop.Orbit("Kerbin", 219.6e3, 1.46, 0.63), Station("K", "Kerbin", 246.1e3) },
            // A burn into the station's plane, half a lap into the low orbit: a lap left out over it ends in another plane.
            ["two Mun stations, a low orbit with a plane change in it, then a station"] = () => new[] { Pad, Low(100e3, 1.3), Station("M", "Mun", 30e3), Station("O", "Mun", 60e3), Low(100e3, 0.5), Stop.Orbit("Kerbin", 100e3, 0.9, 0.3), Stop.Station("K", "Kerbin", 200e3, 0.3) },
            ["two Mun stations, a low orbit with a plane change in it, and home"] = () => new[] { Pad, Low(100e3, 1.3), Station("M", "Mun", 30e3), Station("O", "Mun", 60e3), Low(250e3, 0.5), Stop.Orbit("Kerbin", 100e3, 0.5, 1.5), Stop.Ground("Kerbin", 0.0, 60.0, 600.0) },
            // The first of these stations keeps step with the other two: they hardly ever all stand as recorded.
            ["two Mun stations, then one at 400 km"] = () => new[] { Pad, Stop.Orbit("Kerbin", 100e3), Station("M", "Mun", 30e3), Station("O", "Mun", 60e3), Station("K", "Kerbin", 400e3) },
            ["one at 1500 km, then two Mun stations"] = () => new[] { Pad, Stop.Orbit("Kerbin", 100e3), Station("K", "Kerbin", 1500e3), Station("M", "Mun", 30e3), Station("O", "Mun", 60e3) },
        };

        private LoopFlight Fly(string flight, bool route)
        {
            MissionLoopUnitBuilder.SuppressLogging = false;
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Flights[flight]());
            made.Name = "each-stop";
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.Contains(log, x => x.Contains("method=each-stop"));
            return f;
        }

        // catches: a flight that no one time suits as a whole flown past its second station; one that comes home by a low orbit and still waits for
        // months, or is not timed at all because of the laps in it.
        [Theory]
        [InlineData("back at the first station, then a second one and back", false, 10.0)]
        [InlineData("back at the first station, then a second one and back", true, 10.0)]
        [InlineData("back at the first station, then a second one and home", false, 10.0)]
        [InlineData("to the Mun twice, then a second station", false, 10.0)]
        [InlineData("two Mun stations, a part of a lap and home", false, 5.0)]
        [InlineData("two Mun stations, then laps beside the next one", false, 100.0)]
        [InlineData("two Mun stations, a low orbit, then laps beside the next one", false, 6.0)]
        [InlineData("two Mun stations, a low orbit, then laps beside the next one", true, 6.0)]
        [InlineData("two Mun stations, laps, then a stretched station near them", false, 10.0)]
        [InlineData("two Mun stations, laps, then a stretched station near them", true, 10.0)]
        [InlineData("two Mun stations, a tilted low orbit, then a station a little above it", false, 7.0)]
        [InlineData("two Mun stations, a tilted low orbit, then a station a little above it", true, 7.0)]
        [InlineData("two Mun stations, a low orbit with a plane change in it, then a station", false, 5.0)]
        [InlineData("two Mun stations, a low orbit with a plane change in it, then a station", true, 5.0)]
        [InlineData("two Mun stations, a low orbit with a plane change in it, and home", false, 5.0)]
        public void AFlightWithStopsAtHome_MeetsEveryDockAndLaunchesOften(string flight, bool route, double mostDays)
        {
            LoopFlight f = Fly(flight, route);
            AuditResult audit = RuleAudit.Run(f, 4, f.NowUT);
            List<RuleBreak> broken = Situations.Judge(f, audit);
            Assert.True(broken.Count == 0, string.Join("; ", broken) + "\n" + audit.Table());
            Assert.InRange(audit.LongestSpacing / DaySeconds, 0.0, mostDays);
            Assert.Equal(40, LaunchTable.First(f.Unit, 40).Count);
        }

        // catches: a probe let go on the way down from the moon that stands still in space while the ship waits in its low orbit.
        [Fact]
        public void AProbeThatFliesOnBesideTheLowOrbit_NeverStandsStill()
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Flights["two Mun stations, a part of a lap and home"]());
            made.Name = "each-stop";
            OrbitSegment low = made.Committed.SelectMany(r => r.OrbitSegments).Where(s => s.bodyName == "Kerbin" && s.eccentricity < 0.01).OrderBy(s => s.startUT).Last();
            double partUT = low.startUT - 600.0;
            Recording ship = made.Committed.First(r => r.OrbitSegments.Any(s => s.bodyName == "Kerbin" && s.startUT <= partUT && s.endUT > partUT));
            OrbitSegment away = ship.OrbitSegments.First(s => s.startUT <= partUT && s.endUT > partUT);
            away.semiMajorAxis *= 1.001;
            (away.startUT, away.endUT) = (partUT, low.startUT + 300.0);
            var probe = new Recording
            {
                RecordingId = "probe", TreeId = made.Tree.Id, VesselName = "Probe", VesselPersistentId = 777u, RecordedVesselGuid = Guid.NewGuid().ToString("N"),
                ParentAnchorRecordingId = ship.RecordingId, StartBodyName = "Kerbin", StartSituation = "Orbiting", ParentBranchPointId = "parts",
                ExplicitStartUT = away.startUT, ExplicitEndUT = away.endUT,
            };
            probe.OrbitSegments.Add(away);
            var parts = new BranchPoint { Id = "parts", UT = partUT, Type = BranchPointType.JointBreak };
            parts.ParentRecordingIds.Add(ship.RecordingId);
            parts.ChildRecordingIds.Add(probe.RecordingId);
            made.Tree.BranchPoints.Add(parts);
            made.Tree.Recordings[probe.RecordingId] = probe;
            made.Committed.Add(probe);

            LoopFlight f = ForgedFlights.Play(world, made, false);
            Assert.True(f.Refusal == null, f.Refusal);
            foreach (LaunchTable.Launch launch in LaunchTable.First(f.Unit, 3))
                Assert.InRange(ShownUT(f, launch, low.startUT + 1.0) - ShownUT(f, launch, low.startUT - 1.0), 0.0, 3.0);
        }

        // When a launch shows what was recorded at a time.
        private static double ShownUT(LoopFlight f, LaunchTable.Launch launch, double recordedUT)
        {
            double before = launch.UT + 1.0, after = launch.EndUT;
            while (after - before > 0.01)
            {
                double middle = 0.5 * (before + after);
                if (GhostPlaybackLogic.TryComputeUnitLoopUT(f.Unit, middle, out double shows, out _) && shows < recordedUT)
                    before = middle;
                else
                    after = middle;
            }
            return after;
        }

        // catches: a loop or route that never launches again once its stations have not come into line for some hundred days, or that
        // keeps a ship docked for years until they do.
        [Theory]
        [InlineData("two Mun stations, then one at 400 km", false)]
        [InlineData("two Mun stations, then one at 400 km", true)]
        [InlineData("one at 1500 km, then two Mun stations", false)]
        public void StationsThatKeepStep_GoOnBeingFlownTo(string flight, bool route)
        {
            List<LaunchTable.Launch> launches = LaunchTable.First(Fly(flight, route).Unit, 40);
            Assert.Equal(40, launches.Count);
            for (int i = 1; i < launches.Count; i++)
                Assert.InRange((launches[i].UT - launches[i - 1].UT) / DaySeconds, 0.0, 300.0);
        }

        // catches: the ship of a loop that ran at the update thrown onto the new timing in the middle of its flight, and a loop
        // that keeps the old timing after it, which passes beside the second station.
        [Theory]
        [InlineData("kerbin-two-mun-stations", 0.4)]
        [InlineData("kerbin-two-mun-stations", 0.7)]
        [InlineData("kerbin-two-mun-stations-kerbin-station", 0.7)]
        [InlineData("kerbin-two-mun-stations-low-orbit-kerbin", 0.9)]
        [InlineData("kerbin-mun-minmus-mun-stations-home", 0.4)]
        [InlineData("kerbin-mun-minmus-mun-stations-home", 0.7)]
        [InlineData("kerbin-station-minmus-ground-mun-station-home", 0.7)]
        public void TheShipUnderWayAtTheUpdate_FinishesAsItStarted(string name, double part)
        {
            LoopFlight l = Play(name);
            double onUT = l.Mission.LoopAnchorUT, lasts = l.Unit.SpanEndUT - l.Unit.SpanStartUT;
            LoopFlight At(double updateUT, double loadUT)
            {
                l.Mission.LoopRules107FromUT = updateUT;
                LoopFlight again = l.Reload(loadUT);
                Assert.True(again.Refusal == null, again.Refusal);
                return again;
            }
            LoopFlight before = At(onUT + 6.0 * lasts, onUT);
            double leftUT = GhostPlaybackLogic.NextLoopLaunchUT(before.Unit, onUT), updatedUT = leftUT + part * lasts;
            LoopFlight after = At(updatedUT, updatedUT);
            for (double ut = updatedUT + 1.0; ut < leftUT + 0.98 * lasts; ut += lasts / 23.0)
            {
                // The old timing sends the next ship while one is under way.
                List<double> was = FirstPassLandingTests.ShipsAt(before, ut).Values.Where(at => at - l.Unit.SpanStartUT > ut - updatedUT + 1.0).ToList(),
                    isNow = FirstPassLandingTests.ShipsAt(after, ut).Values.ToList();
                Assert.NotEmpty(was);
                Assert.All(was, at => Assert.Contains(isNow, now => Math.Abs(now - at) < 1.0));
            }
            LoopFlight later = At(updatedUT, updatedUT + 2.0 * lasts);
            AuditResult audit = RuleAudit.Run(later, 3, later.NowUT);
            List<RuleBreak> broken = Situations.Judge(later, audit);
            Assert.True(broken.Count == 0, string.Join("; ", broken) + "\n" + audit.Table());
        }
    }
}
